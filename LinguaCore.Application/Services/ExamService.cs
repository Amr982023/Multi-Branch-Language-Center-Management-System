using LinguaCore.Application.DTOs.Request;
using LinguaCore.Application.DTOs.Response;
using LinguaCore.Application.Interfaces.Services;
using LinguaCore.Application.Services.Exams;
using LinguaCore.Domain.Entities;
using LinguaCore.Domain.Interfaces;
using LinguaCore.Domain.Projections;

namespace LinguaCore.Application.Services;

public class ExamService : IExamService
{
    private const decimal DefaultPassPercentage = 50m;
    private const decimal MaxTotalMarks = 10000m;
    private const int MaxDurationMins = 600;

    private readonly IUnitOfWork _uow;
    public ExamService(IUnitOfWork uow) => _uow = uow;

    // ── Create ────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<ExamResponse>> CreateAsync(
        CreateExamRequest req, Guid userId, Guid? branchId = null)
    {
        var title = (req.Title ?? string.Empty).Trim();
        var inputError = ValidateExamInput(title, req.TotalMarks, req.PassPercentage, req.DurationMins);
        if (inputError is not null) return ApiResponse<ExamResponse>.Fail(inputError);

        var group = await _uow.Groups.GetWithDetailsAsync(req.GroupId);
        if (group is null) return ApiResponse<ExamResponse>.Fail("Group not found.");

        var scopeError = CheckBranch(group.BranchId, branchId);
        if (scopeError is not null) return ApiResponse<ExamResponse>.Fail(scopeError);

        // A new exam inherits the level's pass mark; typing one on the exam overrides it.
        var passPercentage = req.PassPercentage
            ?? group.LanguageLevel?.Level?.PassPercentage
            ?? DefaultPassPercentage;

        var exam = new Exam
        {
            GroupId = req.GroupId,
            CreatedBy = userId,
            IsFinalExam = req.IsFinalExam,
            Title = title,
            TotalMarks = req.TotalMarks,
            PassPercentage = passPercentage,
            ExamDate = AsUtc(req.ExamDate),
            DurationMins = req.DurationMins,
            IsCustom = !req.IsFinalExam,
        };
        await _uow.Exams.AddAsync(exam);
        await _uow.SaveChangesAsync();

        return ApiResponse<ExamResponse>.Ok(MapExam(exam, group, 0, 0));
    }

    // ── Update ────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<ExamResponse>> UpdateAsync(UpdateExamRequest req, Guid? branchId = null)
    {
        var exam = await _uow.Exams.GetByIdAsync(req.Id);
        if (exam is null) return ApiResponse<ExamResponse>.Fail("Exam not found.");

        var currentGroup = await _uow.Groups.GetWithDetailsAsync(exam.GroupId);
        if (currentGroup is null)
            return ApiResponse<ExamResponse>.Fail("The exam's group no longer exists.");

        var scopeError = CheckBranch(currentGroup.BranchId, branchId);
        if (scopeError is not null) return ApiResponse<ExamResponse>.Fail(scopeError);

        var title = (req.Title ?? string.Empty).Trim();
        var inputError = ValidateExamInput(title, req.TotalMarks, req.PassPercentage, req.DurationMins);
        if (inputError is not null) return ApiResponse<ExamResponse>.Fail(inputError);

        var group = req.GroupId == exam.GroupId
            ? currentGroup
            : await _uow.Groups.GetWithDetailsAsync(req.GroupId);
        if (group is null) return ApiResponse<ExamResponse>.Fail("Group not found.");

        var targetScopeError = CheckBranch(group.BranchId, branchId);
        if (targetScopeError is not null) return ApiResponse<ExamResponse>.Fail(targetScopeError);

        var results = (await _uow.Repository<ExamResult>()
            .FindAsync(r => r.ExamId == exam.Id && !r.IsVoided)).ToList();

        if (results.Count > 0)
        {
            if (req.GroupId != exam.GroupId)
                return ApiResponse<ExamResponse>.Fail(
                    "This exam already has results, so it cannot be moved to another group.");

            if (req.IsFinalExam != exam.IsFinalExam)
                return ApiResponse<ExamResponse>.Fail(
                    "This exam already has results, so it cannot be switched between final and regular.");
        }

        // A mark that already produced a certificate cannot be turned into a failure:
        // certificates are not revocable, so the student would keep a certificate for a
        // level the system now says they failed.
        var certified = await CertificatesForResultsAsync(results.Select(r => r.Id).ToList());
        var wouldFailCertified = results
            .Where(r => r.Passed
                        && certified.ContainsKey(r.Id)
                        && !WouldPass(r.MarksObtained, req.TotalMarks, req.PassPercentage))
            .ToList();

        if (wouldFailCertified.Count > 0)
        {
            var serial = certified[wouldFailCertified[0].Id].SerialNumber;
            return ApiResponse<ExamResponse>.Fail(
                $"This change would fail {wouldFailCertified.Count} student(s) who already hold a certificate " +
                $"(for example serial {serial}). A certificate cannot be revoked, so the change is not allowed.");
        }

        exam.GroupId = req.GroupId;
        exam.IsFinalExam = req.IsFinalExam;
        exam.Title = title;
        exam.TotalMarks = req.TotalMarks;
        exam.PassPercentage = req.PassPercentage;
        exam.ExamDate = AsUtc(req.ExamDate);
        exam.DurationMins = req.DurationMins;
        exam.IsCustom = !req.IsFinalExam;

        // Every stored result follows the exam it belongs to.
        foreach (var result in results)
        {
            result.Passed = WouldPass(result.MarksObtained, exam.TotalMarks, exam.PassPercentage);
            _uow.Repository<ExamResult>().Update(result);
        }

        _uow.Exams.Update(exam);
        await _uow.SaveChangesAsync();

        return ApiResponse<ExamResponse>.Ok(MapExam(
            exam, group,
            results.Count(r => r.Passed),
            results.Count(r => !r.Passed)));
    }

    // ── Reads ─────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<IEnumerable<ExamResponse>>> GetByGroupAsync(Guid groupId)
    {
        var exams = await _uow.Exams.GetByGroupAsync(groupId);
        var group = await _uow.Groups.GetWithDetailsAsync(groupId);
        return ApiResponse<IEnumerable<ExamResponse>>.Ok(exams.Select(e => MapExam(
            e, group,
            e.ExamResults?.Count(r => !r.IsVoided && r.Passed) ?? 0,
            e.ExamResults?.Count(r => !r.IsVoided && !r.Passed) ?? 0)));
    }

    public async Task<ApiResponse<IEnumerable<ExamResultResponse>>> GetResultsByExamAsync(Guid examId)
    {
        var exam = await _uow.Exams.GetByIdAsync(examId);
        var results = await _uow.Exams.GetResultsByExamAsync(examId);
        var totalMarks = exam?.TotalMarks ?? 0m;
        return ApiResponse<IEnumerable<ExamResultResponse>>.Ok(
            results.Select(r => MapResult(r, totalMarks, r.Certificate)));
    }

    public async Task<ApiResponse<IEnumerable<ExamResultResponse>>> GetResultsByStudentAsync(Guid studentId)
    {
        var results = await _uow.Exams.GetResultsByStudentAsync(studentId);
        return ApiResponse<IEnumerable<ExamResultResponse>>.Ok(
            results.Select(r => MapResult(r, r.Exam?.TotalMarks ?? 0m, r.Certificate)));
    }

    // ── Marks ─────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<ExamResultResponse>> AddResultAsync(
        AddExamResultRequest req, Guid userId, Guid? branchId = null)
    {
        var exam = await _uow.Exams.GetByIdAsync(req.ExamId);
        if (exam is null) return ApiResponse<ExamResultResponse>.Fail("Exam not found.");

        var group = await _uow.Groups.GetWithDetailsAsync(exam.GroupId);
        if (group is null)
            return ApiResponse<ExamResultResponse>.Fail("The exam's group no longer exists.");

        var scopeError = CheckBranch(group.BranchId, branchId);
        if (scopeError is not null) return ApiResponse<ExamResultResponse>.Fail(scopeError);

        if (exam.TotalMarks <= 0)
            return ApiResponse<ExamResultResponse>.Fail(
                "This exam has no total marks, so no result can be recorded on it.");

        if (req.MarksObtained < 0m || req.MarksObtained > exam.TotalMarks)
            return ApiResponse<ExamResultResponse>.Fail(
                $"Marks must be between 0 and {exam.TotalMarks:0.##}.");

        var student = await _uow.Students.GetWithDetailsAsync(req.StudentId);
        if (student is null) return ApiResponse<ExamResultResponse>.Fail("Student not found.");

        if (student.BranchId != group.BranchId)
            return ApiResponse<ExamResultResponse>.Fail(
                "This student belongs to another branch.");

        var enrollment = await FindOpenEnrollmentAsync(req.StudentId, exam.GroupId);
        if (enrollment is null)
            return ApiResponse<ExamResultResponse>.Fail(
                "This student is not enrolled in the exam's group.");

        var attempts = (await _uow.Repository<ExamResult>()
            .FindAsync(r => r.ExamId == exam.Id && r.StudentId == req.StudentId)).ToList();
        var live = attempts.Where(r => !r.IsVoided).ToList();

        if (req.IsRetake && live.Count == 0)
            return ApiResponse<ExamResultResponse>.Fail(
                "There is no earlier attempt on this exam to retake.");

        if (!req.IsRetake && live.Count > 0)
            return ApiResponse<ExamResultResponse>.Fail(
                "This student already has a result on this exam. Correct that mark, or record a retake.");

        var result = new ExamResult
        {
            ExamId = exam.Id,
            StudentId = req.StudentId,
            RecordedBy = userId,
            MarksObtained = req.MarksObtained,
            AttemptNumber = attempts.Count == 0 ? 1 : attempts.Max(r => r.AttemptNumber) + 1,
            IsRetake = req.IsRetake,
            RetakeReason = Clean(req.RetakeReason),
            RecordedAt = DateTime.UtcNow,
        };
        result.ComputePassed(exam.TotalMarks, exam.PassPercentage);
        await _uow.Repository<ExamResult>().AddAsync(result);

        Certificate? certificate = null;
        if (result.Passed && exam.IsFinalExam)
        {
            certificate = await EnsureCertificateAsync(result, group);
            await CompleteEnrollmentAsync(enrollment);
        }

        await _uow.SaveChangesAsync();

        return ApiResponse<ExamResultResponse>.Ok(
            MapResult(result, exam.TotalMarks, certificate, exam, student));
    }

    public async Task<ApiResponse<ExamResultResponse>> CorrectResultAsync(
        CorrectExamResultRequest req, Guid userId, Guid? branchId = null)
    {
        var result = await _uow.Repository<ExamResult>().GetByIdAsync(req.Id);
        if (result is null) return ApiResponse<ExamResultResponse>.Fail("Exam result not found.");

        if (result.IsVoided)
            return ApiResponse<ExamResultResponse>.Fail("This result was deleted and cannot be corrected.");

        var exam = await _uow.Exams.GetByIdAsync(result.ExamId);
        if (exam is null) return ApiResponse<ExamResultResponse>.Fail("Exam not found.");

        var group = await _uow.Groups.GetWithDetailsAsync(exam.GroupId);
        if (group is null)
            return ApiResponse<ExamResultResponse>.Fail("The exam's group no longer exists.");

        var scopeError = CheckBranch(group.BranchId, branchId);
        if (scopeError is not null) return ApiResponse<ExamResultResponse>.Fail(scopeError);

        var reason = Clean(req.Reason);
        if (reason is null)
            return ApiResponse<ExamResultResponse>.Fail(
                "A reason is required when correcting a mark.");

        if (req.MarksObtained < 0m || req.MarksObtained > exam.TotalMarks)
            return ApiResponse<ExamResultResponse>.Fail(
                $"Marks must be between 0 and {exam.TotalMarks:0.##}.");

        var certificate = await _uow.Certificates
            .FirstOrDefaultAsync(c => c.ExamResultId == result.Id);

        var newPassed = WouldPass(req.MarksObtained, exam.TotalMarks, exam.PassPercentage);

        if (certificate is not null && !newPassed)
            return ApiResponse<ExamResultResponse>.Fail(
                $"This result already has certificate {certificate.SerialNumber}, and a certificate cannot be " +
                "revoked. A correction that fails the student is not allowed.");

        result.MarksObtained = req.MarksObtained;
        result.Passed = newPassed;
        result.CorrectedAt = DateTime.UtcNow;
        result.CorrectedBy = userId;
        result.CorrectionReason = reason;
        _uow.Repository<ExamResult>().Update(result);

        if (result.Passed && exam.IsFinalExam)
        {
            certificate ??= await EnsureCertificateAsync(result, group);
            var enrollment = await FindOpenEnrollmentAsync(result.StudentId, exam.GroupId);
            if (enrollment is not null) await CompleteEnrollmentAsync(enrollment);
        }

        await _uow.SaveChangesAsync();

        var student = await _uow.Students.GetWithDetailsAsync(result.StudentId);
        return ApiResponse<ExamResultResponse>.Ok(
            MapResult(result, exam.TotalMarks, certificate, exam, student));
    }

    public async Task<ApiResponse<bool>> VoidResultAsync(
        Guid examResultId, string? reason, Guid userId, Guid? branchId = null)
    {
        var result = await _uow.Repository<ExamResult>().GetByIdAsync(examResultId);
        if (result is null) return ApiResponse<bool>.Fail("Exam result not found.");

        if (result.IsVoided) return ApiResponse<bool>.Fail("This result was already deleted.");

        var exam = await _uow.Exams.GetByIdAsync(result.ExamId);
        if (exam is null) return ApiResponse<bool>.Fail("Exam not found.");

        var group = await _uow.Groups.GetWithDetailsAsync(exam.GroupId);
        if (group is null) return ApiResponse<bool>.Fail("The exam's group no longer exists.");

        var scopeError = CheckBranch(group.BranchId, branchId);
        if (scopeError is not null) return ApiResponse<bool>.Fail(scopeError);

        var cleanReason = Clean(reason);
        if (cleanReason is null)
            return ApiResponse<bool>.Fail("A reason is required when deleting a mark.");

        var certificate = await _uow.Certificates
            .FirstOrDefaultAsync(c => c.ExamResultId == result.Id);

        if (certificate is not null)
            return ApiResponse<bool>.Fail(
                $"This result already has certificate {certificate.SerialNumber}. A certificate cannot be " +
                "revoked, so the result cannot be deleted.");

        result.IsVoided = true;
        result.VoidedAt = DateTime.UtcNow;
        result.VoidedBy = userId;
        result.VoidReason = cleanReason;
        _uow.Repository<ExamResult>().Update(result);

        await _uow.SaveChangesAsync();
        return ApiResponse<bool>.Ok(true);
    }

    // ── Certificates ──────────────────────────────────────────────────────────

    public async Task<ApiResponse<CertificateResponse>> IssueCertificateAsync(
        Guid examResultId, Guid? branchId = null)
    {
        var result = await _uow.Repository<ExamResult>().GetByIdAsync(examResultId);
        if (result is null) return ApiResponse<CertificateResponse>.Fail("Exam result not found.");

        if (result.IsVoided)
            return ApiResponse<CertificateResponse>.Fail("This result was deleted.");

        if (!result.Passed)
            return ApiResponse<CertificateResponse>.Fail("Student has not passed this exam.");

        var exam = await _uow.Exams.GetByIdAsync(result.ExamId);
        if (exam is null) return ApiResponse<CertificateResponse>.Fail("Exam not found.");

        if (!exam.IsFinalExam)
            return ApiResponse<CertificateResponse>.Fail(
                "Only a final exam can issue a level certificate.");

        var group = await _uow.Groups.GetWithDetailsAsync(exam.GroupId);
        if (group is null)
            return ApiResponse<CertificateResponse>.Fail("The exam's group no longer exists.");

        var scopeError = CheckBranch(group.BranchId, branchId);
        if (scopeError is not null) return ApiResponse<CertificateResponse>.Fail(scopeError);

        var existing = await _uow.Certificates.FirstOrDefaultAsync(
            c => c.StudentId == result.StudentId && c.LanguageLevelId == group.LanguageLevelId);

        if (existing is not null)
            return ApiResponse<CertificateResponse>.Fail(
                $"This student already holds a certificate for this level (serial {existing.SerialNumber}).");

        var alreadyIssued = await _uow.Certificates
            .FirstOrDefaultAsync(c => c.ExamResultId == result.Id);

        if (alreadyIssued is not null)
            return ApiResponse<CertificateResponse>.Fail(
                "A certificate has already been issued for this exam result.");

        var cert = new Certificate
        {
            StudentId = result.StudentId,
            LanguageLevelId = group.LanguageLevelId,
            ExamResultId = result.Id,
            IssuedAt = DateTime.UtcNow,
        };

        await _uow.Certificates.AddAsync(cert);
        await _uow.SaveChangesAsync();

        var student = await _uow.Students.GetWithDetailsAsync(result.StudentId);
        return ApiResponse<CertificateResponse>.Ok(new CertificateResponse(
            cert.Id, cert.StudentId,
            student is null ? "" : $"{student.Person.FirstName} {student.Person.LastName}",
            group.LanguageLevel?.Language?.Name ?? "",
            group.LanguageLevel?.Level?.Code ?? "",
            cert.SerialNumber, cert.IssuedAt, cert.CreatedAt, cert.ModifiedAt));
    }

    // ── Ranking ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Ranking inside one exam: each student's best attempt, as a percentage of the paper.
    /// A retake never creates a second row, and it never drags the student's score down.
    /// </summary>
    public async Task<ApiResponse<IEnumerable<RankingResponse>>> GetRankingByExamAsync(Guid examId)
    {
        var results = (await _uow.Exams.GetRankingByExamAsync(examId)).ToList();

        var perStudent = results
            .GroupBy(r => r.StudentId)
            .Select(g => new RankingResponse(
                0,
                g.Key,
                StudentName(g.First().Student),
                g.Max(r => r.Percentage(r.Exam?.TotalMarks ?? 0m)),
                g.Average(r => r.Percentage(r.Exam?.TotalMarks ?? 0m)),
                g.Count(),
                g.Any(r => r.Passed)))
            .ToList();

        var ranked = ExamRanking.Rank(
            perStudent,
            r => r.BestPercent,
            r => r.StudentName,
            r => r.StudentId);

        return ApiResponse<IEnumerable<RankingResponse>>.Ok(
            ranked.Select(r => r.Row with { Rank = r.Rank }).ToList());
    }

    /// <summary>Group ranking: the average of each student's best percentage on each exam of the group.</summary>
    public async Task<ApiResponse<IEnumerable<RankingResponse>>> GetRankingByGroupAsync(Guid groupId)
    {
        var results = (await _uow.Exams.GetRankingByGroupAsync(groupId)).ToList();

        var perStudent = results
            .GroupBy(r => r.StudentId)
            .Select(g =>
            {
                var bestPerExam = g
                    .GroupBy(r => r.ExamId)
                    .Select(e => e.Max(r => r.Percentage(r.Exam?.TotalMarks ?? 0m)))
                    .ToList();

                return new RankingResponse(
                    0,
                    g.Key,
                    StudentName(g.First().Student),
                    bestPerExam.Max(),
                    decimal.Round(bestPerExam.Average(), 2, MidpointRounding.AwayFromZero),
                    bestPerExam.Count,
                    g.Any(r => r.Passed));
            })
            .ToList();

        var ranked = ExamRanking.Rank(
            perStudent,
            r => r.AveragePercent,
            r => r.StudentName,
            r => r.StudentId);

        return ApiResponse<IEnumerable<RankingResponse>>.Ok(
            ranked.Select(r => r.Row with { Rank = r.Rank }).ToList());
    }

    // ?? NEW: branch-wide aggregated ranking, with ties sharing a rank number ????
    // The repo returns one row per student (already collapsed from raw results), so
    // pagination happens here, after ranks are assigned, and a tie is never split
    // across a page boundary.
    public async Task<ApiResponse<PagedResponse<RankingAggregateResponse>>> GetRankingByBranchAsync(
        Guid branchId, RankingFilterRequest filter)
    {
        var rows = (await _uow.Exams.GetRankingAsync(
            branchId, filter.ExamId, filter.GroupId, filter.LanguageId, filter.LevelId)).ToList();

        var ranked = ExamRanking.Rank(
            rows,
            r => r.AveragePercent,
            r => r.StudentName,
            r => r.StudentId);

        var rankedRows = ranked
            .Select(r => new RankingAggregateResponse(
                r.Rank, r.Row.StudentId, r.Row.StudentName,
                r.Row.AveragePercent, r.Row.BestPercent,
                r.Row.ExamsCount, r.Row.Attempts, r.Row.Passed))
            .ToList();

        var total = rankedRows.Count;
        var pageSize = filter.PageSize > 0 ? filter.PageSize : 20;
        var page = filter.Page > 0 ? filter.Page : 1;
        var totalPages = (int)Math.Ceiling(total / (double)pageSize);

        var response = new PagedResponse<RankingAggregateResponse>(
            rankedRows.Skip((page - 1) * pageSize).Take(pageSize),
            total, page, pageSize, totalPages);

        return ApiResponse<PagedResponse<RankingAggregateResponse>>.Ok(response);
    }

    // ── Branch-wide exam list ─────────────────────────────────────────────────

    public async Task<ApiResponse<PagedResponse<ExamResponse>>> GetByBranchAsync(
        Guid branchId, ExamFilterRequest filter)
    {
        var (items, total) = await _uow.Exams.GetByBranchAsync(
            branchId,
            filter.Page, filter.PageSize,
            filter.GroupId, filter.IsFinalExam, filter.Month, filter.Year, filter.ResultFilter);

        var totalPages = filter.PageSize > 0
            ? (int)Math.Ceiling(total / (double)filter.PageSize)
            : 0;

        var response = new PagedResponse<ExamResponse>(
            items.Select(e => MapExam(
                e, e.Group,
                e.ExamResults?.Count(r => !r.IsVoided && r.Passed) ?? 0,
                e.ExamResults?.Count(r => !r.IsVoided && !r.Passed) ?? 0)),
            total, filter.Page, filter.PageSize, totalPages);

        return ApiResponse<PagedResponse<ExamResponse>>.Ok(response);
    }

    public async Task<ApiResponse<IEnumerable<ExamOptionResponse>>> GetExamOptionsAsync(
        Guid branchId, Guid? groupId, Guid? languageId, Guid? levelId)
    {
        var exams = await _uow.Exams.GetExamOptionsAsync(branchId, groupId, languageId, levelId);
        return ApiResponse<IEnumerable<ExamOptionResponse>>.Ok(
            exams.Select(e => new ExamOptionResponse(e.Id, e.Title, e.GroupId, e.Group?.Name ?? "")));
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string? ValidateExamInput(
        string title, decimal totalMarks, decimal? passPercentage, int durationMins)
    {
        if (title.Length < 3) return "Exam title must be at least 3 characters.";
        if (title.Length > 150) return "Exam title must be 150 characters or fewer.";
        if (totalMarks <= 0m) return "Total marks must be greater than zero.";
        if (totalMarks > MaxTotalMarks) return $"Total marks cannot exceed {MaxTotalMarks:0}.";
        if (passPercentage.HasValue && (passPercentage.Value < 0m || passPercentage.Value > 100m))
            return "Pass percentage must be between 0 and 100.";
        if (durationMins < 0 || durationMins > MaxDurationMins)
            return $"Duration must be between 0 and {MaxDurationMins} minutes.";
        return null;
    }

    private static bool WouldPass(decimal marksObtained, decimal totalMarks, decimal passPercentage)
        => totalMarks > 0m && ExamResult.PercentageOf(marksObtained, totalMarks) >= passPercentage;

    /// <summary>
    /// The caller's branch, when the token carries one. A write that would land on
    /// another branch's group is refused instead of silently accepted.
    /// </summary>
    private static string? CheckBranch(Guid recordBranchId, Guid? callerBranchId)
        => callerBranchId.HasValue && callerBranchId.Value != Guid.Empty && recordBranchId != callerBranchId.Value
            ? "This record belongs to another branch."
            : null;

    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        // The forms send a local wall-clock time with no offset. Treating it as UTC
        // keeps the stored value the same on every host instead of shifting by the
        // server's own offset.
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    private static string? Clean(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string StudentName(Student? student)
        => student?.Person is null ? "" : $"{student.Person.FirstName} {student.Person.LastName}";

    private async Task<Dictionary<Guid, Certificate>> CertificatesForResultsAsync(List<Guid> resultIds)
    {
        if (resultIds.Count == 0) return new Dictionary<Guid, Certificate>();

        var certificates = await _uow.Certificates
            .FindAsync(c => c.ExamResultId != null && resultIds.Contains(c.ExamResultId.Value));

        return certificates
            .Where(c => c.ExamResultId.HasValue)
            .GroupBy(c => c.ExamResultId!.Value)
            .ToDictionary(g => g.Key, g => g.First());
    }

    /// <summary>
    /// The enrollment a result may belong to: the student's open enrollment in the group,
    /// newest first. Terminal states (completed, dropped, refunded, cancelled) are skipped,
    /// so a result can never resurrect a dropped enrollment.
    /// </summary>
    private async Task<Enrollment?> FindOpenEnrollmentAsync(Guid studentId, Guid groupId)
    {
        var statuses = (await _uow.Repository<EnrollStatus>().GetAllAsync())
            .ToDictionary(s => s.Id, s => s.Name);

        string[] terminal =
        [
            EnrollmentStatusTransitions.Completed,
            EnrollmentStatusTransitions.Dropped,
            EnrollmentStatusTransitions.ExitedRefunded,
            EnrollmentStatusTransitions.Cancelled,
        ];

        return (await _uow.Enrollments.FindAsync(e => e.StudentId == studentId && e.GroupId == groupId))
            .Where(e => statuses.TryGetValue(e.EnrollStatusId, out var name)
                        && !terminal.Contains(name, StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(e => e.EnrollDate)
            .ThenBy(e => e.Id)
            .FirstOrDefault();
    }

    /// <summary>
    /// Marks the enrollment completed, but only along a legal move from the status
    /// machine, so a dropped or refunded enrollment is never rewritten.
    /// </summary>
    private async Task CompleteEnrollmentAsync(Enrollment enrollment)
    {
        var statuses = (await _uow.Repository<EnrollStatus>().GetAllAsync()).ToList();

        var completed = statuses.FirstOrDefault(
            s => string.Equals(s.Name, EnrollmentStatusTransitions.Completed, StringComparison.OrdinalIgnoreCase));
        if (completed is null) return;

        var current = statuses.FirstOrDefault(s => s.Id == enrollment.EnrollStatusId)?.Name;

        if (!EnrollmentStatusTransitions.IsAllowed(current, EnrollmentStatusTransitions.Completed)) return;

        enrollment.EnrollStatusId = completed.Id;
        enrollment.EnrollStatus = completed;
        _uow.Enrollments.Update(enrollment);
    }

    /// <summary>
    /// One certificate per student per level. Reuses the certificate the student already
    /// holds instead of minting a second one for the same level.
    /// </summary>
    private async Task<Certificate> EnsureCertificateAsync(ExamResult result, Group group)
    {
        var existing = await _uow.Certificates.FirstOrDefaultAsync(
            c => c.StudentId == result.StudentId && c.LanguageLevelId == group.LanguageLevelId);

        if (existing is not null) return existing;

        var certificate = new Certificate
        {
            StudentId = result.StudentId,
            LanguageLevelId = group.LanguageLevelId,
            ExamResultId = result.Id,
            IssuedAt = DateTime.UtcNow,
        };

        await _uow.Certificates.AddAsync(certificate);
        return certificate;
    }

    private static ExamResponse MapExam(Exam exam, Group? group, int passedCount, int failedCount)
        => new(
            exam.Id, exam.GroupId, group?.Name ?? "",
            group?.LanguageLevel?.Language?.Name ?? "",
            group?.LanguageLevel?.Level?.Code ?? "",
            exam.IsFinalExam, exam.Title, exam.TotalMarks, exam.PassPercentage,
            exam.ExamDate, exam.DurationMins, exam.IsCustom,
            exam.CreatedAt, exam.ModifiedAt, passedCount, failedCount);

    private static ExamResultResponse MapResult(
        ExamResult r, decimal totalMarks, Certificate? certificate, Exam? exam = null, Student? student = null)
        => new(
            r.Id, r.ExamId, exam?.Title ?? r.Exam?.Title ?? "",
            r.StudentId, StudentName(student ?? r.Student),
            r.MarksObtained, r.Percentage(totalMarks), r.Passed,
            r.AttemptNumber, r.IsRetake, r.RetakeReason, r.RecordedAt,
            certificate?.Id, certificate?.SerialNumber,
            r.CorrectedAt, r.CorrectionReason);
}
