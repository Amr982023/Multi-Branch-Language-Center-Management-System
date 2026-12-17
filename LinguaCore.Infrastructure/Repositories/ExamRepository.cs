using LinguaCore.Domain.Entities;
using LinguaCore.Domain.Interfaces.Repositories;
using LinguaCore.Domain.Projections;
using LinguaCore.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LinguaCore.Infrastructure.Repositories;

public class ExamRepository : GenericRepository<Exam>, IExamRepository
{
    public ExamRepository(AppDbContext context) : base(context) { }

    public async Task<IEnumerable<Exam>> GetByGroupAsync(Guid groupId)
        => await _dbSet
            .AsNoTracking()
            .Include(e => e.ExamResults)
            .Where(e => e.GroupId == groupId)
            .OrderBy(e => e.ExamDate)
            .ToListAsync();

    public async Task<IEnumerable<ExamResult>> GetResultsByExamAsync(Guid examId)
        => await _context.ExamResults
            .AsNoTracking()
            .Include(r => r.Student).ThenInclude(s => s.Person)
            .Include(r => r.Certificate)
            .Where(r => r.ExamId == examId && !r.IsVoided)
            .OrderByDescending(r => r.MarksObtained)
            .ThenBy(r => r.AttemptNumber)
            .ToListAsync();

    public async Task<IEnumerable<ExamResult>> GetResultsByStudentAsync(Guid studentId)
        => await _context.ExamResults
            .AsNoTracking()
            .AsSplitQuery()
            .Include(r => r.Exam).ThenInclude(e => e.Group).ThenInclude(g => g.LanguageLevel).ThenInclude(ll => ll.Language)
            .Include(r => r.Exam).ThenInclude(e => e.Group).ThenInclude(g => g.LanguageLevel).ThenInclude(ll => ll.Level)
            .Include(r => r.Certificate)
            .Where(r => r.StudentId == studentId && !r.IsVoided)
            .OrderByDescending(r => r.RecordedAt)
            .ToListAsync();

    public async Task<IEnumerable<ExamResult>> GetRankingByGroupAsync(Guid groupId, string? periodLabel = null)
        => await _context.ExamResults
            .AsNoTracking()
            .AsSplitQuery()
            .Include(r => r.Student).ThenInclude(s => s.Person)
            .Include(r => r.Exam)
            .Where(r => !r.IsVoided && r.Exam.GroupId == groupId)
            .OrderByDescending(r => r.MarksObtained)
            .ToListAsync();

    public async Task<IEnumerable<ExamResult>> GetRankingByExamAsync(Guid examId)
    => await _context.ExamResults
        .AsNoTracking()
        .Include(r => r.Student).ThenInclude(s => s.Person)
        .Include(r => r.Exam)
        .Where(r => r.ExamId == examId && !r.IsVoided)
        .OrderByDescending(r => r.MarksObtained)
        .ToListAsync();

    // ?? NEW: paginated + filtered branch-wide exam list ????????????????????????
    public async Task<(IEnumerable<Exam> Items, int TotalCount)> GetByBranchAsync(
        Guid branchId,
        int page,
        int pageSize,
        Guid? groupId = null,
        bool? isFinalExam = null,
        int? month = null,
        int? year = null,
        string? resultFilter = null)
    {
        var query = _dbSet
            .AsNoTracking()
            .Where(e => e.Group.BranchId == branchId);

        if (groupId.HasValue) query = query.Where(e => e.GroupId == groupId.Value);
        if (isFinalExam.HasValue) query = query.Where(e => e.IsFinalExam == isFinalExam.Value);
        if (month.HasValue) query = query.Where(e => e.ExamDate.Month == month.Value);
        if (year.HasValue) query = query.Where(e => e.ExamDate.Year == year.Value);

        // The two filters are disjoint on purpose: an exam is "all passed" only when no
        // student failed it, and "has a failure" as soon as one did. Mixed exams used to
        // match both, so the two counts added up to more than the list they filter.
        if (resultFilter == "passed")
            query = query.Where(e =>
                e.ExamResults.Any(r => !r.IsVoided && r.Passed) &&
                !e.ExamResults.Any(r => !r.IsVoided && !r.Passed));
        if (resultFilter == "failed")
            query = query.Where(e => e.ExamResults.Any(r => !r.IsVoided && !r.Passed));

        var total = await query.CountAsync();

        var items = await query
            .AsSplitQuery()
            .Include(e => e.ExamResults)
            .Include(e => e.Group).ThenInclude(g => g.LanguageLevel).ThenInclude(ll => ll.Language)
            .Include(e => e.Group).ThenInclude(g => g.LanguageLevel).ThenInclude(ll => ll.Level)
            .OrderByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, total);
    }

    // ?? NEW: lightweight, capped dropdown-source list ??????????????????????????
    public async Task<IEnumerable<Exam>> GetExamOptionsAsync(
        Guid branchId,
        Guid? groupId = null,
        Guid? languageId = null,
        Guid? levelId = null)
    {
        var query = _dbSet
            .AsNoTracking()
            .Include(e => e.Group)
            .Where(e => e.Group.BranchId == branchId);

        if (groupId.HasValue) query = query.Where(e => e.GroupId == groupId.Value);
        if (languageId.HasValue) query = query.Where(e => e.Group.LanguageLevel.LanguageId == languageId.Value);
        if (levelId.HasValue) query = query.Where(e => e.Group.LanguageLevel.LevelId == levelId.Value);

        return await query
            .OrderByDescending(e => e.CreatedAt)
            .Take(300)
            .ToListAsync();
    }

    // ?? NEW: server-side aggregated branch-wide ranking � full list, unpaginated.
    // See interface doc comment for why pagination/ranking live in the service. ??
    //
    // Two levels of grouping on purpose: the inner one takes each student's best
    // attempt on each exam (so a retake never counts as a second exam), the outer one
    // averages those bests. Every number is a percentage of that exam's own total, so a
    // quiz out of 20 and a final out of 100 finally compare fairly.
    public async Task<IEnumerable<RankingAggregateRow>> GetRankingAsync(
     Guid branchId,
     Guid? examId = null,
     Guid? groupId = null,
     Guid? languageId = null,
     Guid? levelId = null)
    {
        var query = _context.ExamResults
            .AsNoTracking()
            .Where(r => !r.IsVoided && r.Exam.Group.BranchId == branchId);

        if (examId.HasValue)
        {
            query = query.Where(r => r.ExamId == examId.Value);
        }
        else if (groupId.HasValue)
        {
            query = query.Where(r => r.Exam.GroupId == groupId.Value);
        }
        else
        {
            if (languageId.HasValue)
                query = query.Where(r => r.Exam.Group.LanguageLevel.LanguageId == languageId.Value);
            if (levelId.HasValue)
                query = query.Where(r => r.Exam.Group.LanguageLevel.LevelId == levelId.Value);
        }

        // Step 1: let SQL do the grouping/aggregation into a plain anonymous type
        var perExam = await query
            .GroupBy(r => new { r.StudentId, r.Student.Person.FirstName, r.Student.Person.LastName, r.ExamId })
            .Select(g => new
            {
                g.Key.StudentId,
                g.Key.FirstName,
                g.Key.LastName,
                g.Key.ExamId,
                BestPercent = g.Max(x => x.Exam.TotalMarks > 0
                    ? x.MarksObtained / x.Exam.TotalMarks * 100m
                    : 0m),
                Attempts = g.Count(),
                AnyPassed = g.Max(x => x.Passed ? 1 : 0)
            })
            .ToListAsync();

        // Step 2: build the record in memory � cheap, no translation involved
        return perExam
            .GroupBy(x => new { x.StudentId, x.FirstName, x.LastName })
            .Select(g => new RankingAggregateRow(
                g.Key.StudentId,
                g.Key.FirstName + " " + g.Key.LastName,
                decimal.Round(
                    g.Average(x => decimal.Round(x.BestPercent, 2, MidpointRounding.AwayFromZero)),
                    2, MidpointRounding.AwayFromZero),
                decimal.Round(g.Max(x => x.BestPercent), 2, MidpointRounding.AwayFromZero),
                g.Count(),
                g.Sum(x => x.Attempts),
                g.Any(x => x.AnyPassed == 1)));
    }
}
