using LinguaCore.Application.DTOs.Request;
using LinguaCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace LinguaCore.Tests;

/// <summary>
/// Exam module: pass/fail, correction, deletion, certificates, ranking and the exam list.
/// Every test here fails on the code as it was before this change set.
/// </summary>
public class ExamLogicTests
{
    private const string PassedTemplate = "مبروك النجاح";
    private const string FailedTemplate = "لم تكن كافية للنجاح";

    // ── The marks message (finding P1) ────────────────────────────────────────

    [Fact]
    public async Task Marks_message_says_failed_when_the_stored_result_failed()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(totalMarks: 100m, passPercentage: 65m, isFinalExam: false);
        var student = world.AddStudent("Ali", "Hassan");

        var added = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 58m, false, null), world.UserId);
        Assert.True(added.Success, added.Message);

        await world.Notifications.SendExamMarksPublishedAsync(added.Data!.Id);

        var body = Assert.Single(world.Smtp.Sent).Body;
        Assert.Contains(FailedTemplate, body);
        Assert.DoesNotContain(PassedTemplate, body);
    }

    [Fact]
    public async Task Marks_message_says_passed_when_the_stored_result_passed()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(totalMarks: 100m, passPercentage: 40m, isFinalExam: false);
        var student = world.AddStudent("Ali", "Hassan");

        var added = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 55m, false, null), world.UserId);
        Assert.True(added.Success, added.Message);

        await world.Notifications.SendExamMarksPublishedAsync(added.Data!.Id);

        var body = Assert.Single(world.Smtp.Sent).Body;
        Assert.Contains(PassedTemplate, body);
        Assert.DoesNotContain(FailedTemplate, body);
    }

    // ── Correcting a mark (finding P2) ────────────────────────────────────────

    [Fact]
    public async Task Correcting_a_mark_recomputes_the_result_and_keeps_the_reason()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(totalMarks: 100m, passPercentage: 60m, isFinalExam: false);
        var student = world.AddStudent("Ali", "Hassan");

        var added = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 58m, false, null), world.UserId);
        Assert.False(added.Data!.Passed);

        var corrected = await world.Exams.CorrectResultAsync(
            new CorrectExamResultRequest(added.Data.Id, 70m, "Typed 58 instead of 70"), world.UserId);

        Assert.True(corrected.Success, corrected.Message);
        Assert.True(corrected.Data!.Passed);
        Assert.Equal(70m, corrected.Data.Percentage);

        var stored = world.FindResult(student, exam.Id)!;
        Assert.True(stored.Passed);
        Assert.Equal(70m, stored.MarksObtained);
        Assert.Equal("Typed 58 instead of 70", stored.CorrectionReason);
        Assert.NotNull(stored.CorrectedAt);
    }

    [Fact]
    public async Task A_correction_requires_a_reason()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(isFinalExam: false);
        var student = world.AddStudent("Ali", "Hassan");
        var added = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 58m, false, null), world.UserId);

        var corrected = await world.Exams.CorrectResultAsync(
            new CorrectExamResultRequest(added.Data!.Id, 70m, "   "), world.UserId);

        Assert.False(corrected.Success);
        Assert.Contains("reason", corrected.Message);
        Assert.Equal(58m, world.FindResult(student, exam.Id)!.MarksObtained);
    }

    [Fact]
    public async Task A_correction_that_would_fail_a_certified_student_is_refused()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(totalMarks: 100m, passPercentage: 60m, isFinalExam: true);
        var student = world.AddStudent("Ali", "Hassan");

        var added = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 70m, false, null), world.UserId);
        Assert.NotNull(added.Data!.CertificateId);

        var corrected = await world.Exams.CorrectResultAsync(
            new CorrectExamResultRequest(added.Data.Id, 50m, "Wrong paper"), world.UserId);

        Assert.False(corrected.Success);
        Assert.Contains("cannot be revoked", corrected.Message);
        Assert.Equal(70m, world.FindResult(student, exam.Id)!.MarksObtained);
        Assert.Single(world.CertificatesOf(student));
    }

    // ── Deleting a mark (finding P2) ──────────────────────────────────────────

    [Fact]
    public async Task Deleting_a_mark_hides_it_from_the_results_and_the_ranking()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(passPercentage: 60m, isFinalExam: false);
        var ali = world.AddStudent("Ali", "Hassan");
        var mona = world.AddStudent("Mona", "Adel");

        var aliResult = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, ali, 80m, false, null), world.UserId);
        await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, mona, 70m, false, null), world.UserId);

        var deleted = await world.Exams.VoidResultAsync(
            aliResult.Data!.Id, "Entered on the wrong exam", world.UserId);
        Assert.True(deleted.Success, deleted.Message);

        var results = await world.Exams.GetResultsByExamAsync(exam.Id);
        Assert.Single(results.Data!);

        var ranking = await world.Exams.GetRankingByExamAsync(exam.Id);
        var only = Assert.Single(ranking.Data!);
        Assert.Equal(mona, only.StudentId);
        Assert.Equal(1, only.Rank);

        // The row is kept, hidden, with the reason on it.
        var stored = world.Context.ExamResults.Single(r => r.Id == aliResult.Data.Id);
        Assert.True(stored.IsVoided);
        Assert.Equal("Entered on the wrong exam", stored.VoidReason);
    }

    [Fact]
    public async Task Deleting_a_mark_that_has_a_certificate_is_refused()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(passPercentage: 60m, isFinalExam: true);
        var student = world.AddStudent("Ali", "Hassan");
        var added = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 80m, false, null), world.UserId);

        var deleted = await world.Exams.VoidResultAsync(added.Data!.Id, "Mistake", world.UserId);

        Assert.False(deleted.Success);
        Assert.Contains("cannot be revoked", deleted.Message);
        Assert.False(world.FindResult(student, exam.Id)!.IsVoided);
    }

    // ── Editing an exam after results exist (findings P3, P15) ────────────────

    [Fact]
    public async Task Editing_the_exam_total_recomputes_every_stored_result()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(totalMarks: 100m, passPercentage: 60m, isFinalExam: false);
        var student = world.AddStudent("Ali", "Hassan");

        var added = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 55m, false, null), world.UserId);
        Assert.False(added.Data!.Passed);

        var updated = await world.Exams.UpdateAsync(new UpdateExamRequest(
            exam.Id, world.GroupId, false, "Final", 90m, 60m, exam.ExamDate, 60));

        Assert.True(updated.Success, updated.Message);
        var stored = world.FindResult(student, exam.Id)!;
        Assert.True(stored.Passed); // 55 of 90 is 61.11 percent
        Assert.Equal(61.11m, stored.Percentage(90m));
    }

    [Fact]
    public async Task Editing_the_pass_mark_is_refused_when_it_would_fail_a_certified_student()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(totalMarks: 100m, passPercentage: 60m, isFinalExam: true);
        var student = world.AddStudent("Ali", "Hassan");
        await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 70m, false, null), world.UserId);

        var updated = await world.Exams.UpdateAsync(new UpdateExamRequest(
            exam.Id, world.GroupId, true, "Final", 100m, 80m, exam.ExamDate, 60));

        Assert.False(updated.Success);
        Assert.Contains("certificate", updated.Message);
        Assert.Equal(60m, world.Context.Exams.Single(e => e.Id == exam.Id).PassPercentage);
        Assert.True(world.FindResult(student, exam.Id)!.Passed);
    }

    [Fact]
    public async Task An_exam_with_results_cannot_move_to_another_group()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(isFinalExam: false);
        var student = world.AddStudent("Ali", "Hassan");
        await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 70m, false, null), world.UserId);

        var otherGroup = world.AddGroup("A1 Morning");

        var updated = await world.Exams.UpdateAsync(new UpdateExamRequest(
            exam.Id, otherGroup, false, "Final", 100m, 60m, exam.ExamDate, 60));

        Assert.False(updated.Success);
        Assert.Contains("another group", updated.Message);
        Assert.Equal(world.GroupId, world.Context.Exams.Single(e => e.Id == exam.Id).GroupId);
    }

    [Fact]
    public async Task An_exam_with_results_cannot_flip_between_final_and_regular()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(isFinalExam: false);
        var student = world.AddStudent("Ali", "Hassan");
        await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 70m, false, null), world.UserId);

        var updated = await world.Exams.UpdateAsync(new UpdateExamRequest(
            exam.Id, world.GroupId, true, "Final", 100m, 60m, exam.ExamDate, 60));

        Assert.False(updated.Success);
        Assert.Contains("final and regular", updated.Message);
    }

    // ── Certificates (findings P4, P10, P14) ─────────────────────────────────

    [Fact]
    public async Task A_student_gets_one_certificate_per_level_across_two_final_exams()
    {
        using var world = new TestWorld().WithGroup();
        var finalA = world.AddExam(passPercentage: 60m, isFinalExam: true, title: "Final A");
        var secondRun = world.AddGroup("B1 second run");
        var finalB = world.AddExam(passPercentage: 60m, isFinalExam: true, groupId: secondRun, title: "Final B");
        var student = world.AddStudent("Ali", "Hassan");
        world.AddStudentEnrollment(student, secondRun, TestWorld.ActiveStatus,
            new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));

        var first = await world.Exams.AddResultAsync(
            new AddExamResultRequest(finalA.Id, student, 80m, false, null), world.UserId);
        var second = await world.Exams.AddResultAsync(
            new AddExamResultRequest(finalB.Id, student, 85m, false, null), world.UserId);

        Assert.NotNull(first.Data!.CertificateId);
        Assert.Single(world.CertificatesOf(student));

        // The second pass reuses the certificate the student already holds.
        Assert.Equal(first.Data.CertificateId, second.Data!.CertificateId);

        var manual = await world.Exams.IssueCertificateAsync(second.Data.Id);
        Assert.False(manual.Success);
        Assert.Contains("already holds a certificate", manual.Message);
    }

    [Fact]
    public async Task A_regular_exam_cannot_issue_a_level_certificate()
    {
        using var world = new TestWorld().WithGroup();
        var quiz = world.AddExam(passPercentage: 50m, isFinalExam: false, title: "Quiz");
        var student = world.AddStudent("Ali", "Hassan");
        var added = await world.Exams.AddResultAsync(
            new AddExamResultRequest(quiz.Id, student, 90m, false, null), world.UserId);

        var issued = await world.Exams.IssueCertificateAsync(added.Data!.Id);

        Assert.False(issued.Success);
        Assert.Contains("Only a final exam", issued.Message);
        Assert.Empty(world.CertificatesOf(student));
    }

    [Fact]
    public async Task The_result_response_carries_the_certificate_id()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(passPercentage: 60m, isFinalExam: true);
        var student = world.AddStudent("Ali", "Hassan");

        var added = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 80m, false, null), world.UserId);

        Assert.NotNull(added.Data!.CertificateId);
        Assert.False(string.IsNullOrWhiteSpace(added.Data.CertificateSerialNumber));

        var listed = await world.Exams.GetResultsByExamAsync(exam.Id);
        Assert.NotNull(Assert.Single(listed.Data!).CertificateId);
    }

    // ── Enrollment state (finding P5) ────────────────────────────────────────

    [Fact]
    public async Task Passing_a_final_completes_the_open_enrollment_and_leaves_the_dropped_one_alone()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(passPercentage: 60m, isFinalExam: true);
        var student = world.AddStudent(
            "Ali", "Hassan", enrollStatusId: TestWorld.DroppedStatus,
            enrollDate: new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));
        world.AddStudentEnrollment(student, world.GroupId, TestWorld.ActiveStatus,
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc));

        var added = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 80m, false, null), world.UserId);
        Assert.True(added.Success, added.Message);

        var statuses = world.Context.Enrollments
            .Where(e => e.StudentId == student)
            .Select(e => new { e.EnrollDate, Name = e.EnrollStatus.Name })
            .OrderBy(e => e.EnrollDate)
            .ToList();

        Assert.Equal(2, statuses.Count);
        Assert.Equal("DROPPED", statuses[0].Name);
        Assert.Equal("COMPLETED", statuses[1].Name);
    }

    [Fact]
    public async Task A_result_is_refused_for_a_student_who_is_not_enrolled_in_the_group()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(isFinalExam: false);
        var person = new Person { FirstName = "Sara", LastName = "Fouad" };
        world.Context.Persons.Add(person);
        var outsider = new Student { BranchId = world.BranchId, PersonId = person.Id };
        world.Context.Students.Add(outsider);
        world.Context.SaveChanges();

        var added = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, outsider.Id, 80m, false, null), world.UserId);

        Assert.False(added.Success);
        Assert.Contains("not enrolled", added.Message);
        Assert.Empty(world.Context.ExamResults);
    }

    // ── Validation (finding P12) ─────────────────────────────────────────────

    [Theory]
    [InlineData(120)]
    [InlineData(-1)]
    public async Task A_mark_outside_the_exam_total_is_refused(decimal marks)
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(totalMarks: 100m, isFinalExam: false);
        var student = world.AddStudent("Ali", "Hassan");

        var added = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, marks, false, null), world.UserId);

        Assert.False(added.Success);
        Assert.Contains("between 0 and 100", added.Message);
    }

    [Fact]
    public async Task Creating_an_exam_rejects_a_zero_total_and_a_pass_mark_over_100()
    {
        using var world = new TestWorld().WithGroup();

        var zeroTotal = await world.Exams.CreateAsync(
            new CreateExamRequest(world.GroupId, false, "Quiz", 0m, 50m, DateTime.UtcNow, 60, false),
            world.UserId);
        var badPass = await world.Exams.CreateAsync(
            new CreateExamRequest(world.GroupId, false, "Quiz", 100m, 120m, DateTime.UtcNow, 60, false),
            world.UserId);

        Assert.False(zeroTotal.Success);
        Assert.Contains("Total marks", zeroTotal.Message);
        Assert.False(badPass.Success);
        Assert.Contains("Pass percentage", badPass.Message);
        Assert.Empty(world.Context.Exams);
    }

    [Fact]
    public async Task A_new_exam_inherits_the_level_pass_mark_and_can_override_it()
    {
        using var world = new TestWorld().WithGroup();
        var level = world.Context.Levels.Single(l => l.Id == world.LevelId);
        level.PassPercentage = 70m;
        world.Context.SaveChanges();

        var inherited = await world.Exams.CreateAsync(
            new CreateExamRequest(world.GroupId, false, "Inherited", 100m, null, DateTime.UtcNow, 60, false),
            world.UserId);
        var overridden = await world.Exams.CreateAsync(
            new CreateExamRequest(world.GroupId, false, "Overridden", 100m, 85m, DateTime.UtcNow, 60, false),
            world.UserId);

        Assert.Equal(70m, inherited.Data!.PassPercentage);
        Assert.Equal(85m, overridden.Data!.PassPercentage);
    }

    [Fact]
    public async Task An_exam_date_without_a_kind_is_stored_as_utc()
    {
        using var world = new TestWorld().WithGroup();
        var wallClock = new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Unspecified);

        var created = await world.Exams.CreateAsync(
            new CreateExamRequest(world.GroupId, false, "Morning paper", 100m, 60m, wallClock, 60, false),
            world.UserId);

        var stored = world.Context.Exams.Single(e => e.Id == created.Data!.Id);
        Assert.Equal(DateTimeKind.Utc, stored.ExamDate.Kind);
        Assert.Equal(10, stored.ExamDate.Hour);
    }

    // ── Retakes and duplicates (finding P7) ──────────────────────────────────

    [Fact]
    public async Task A_second_first_attempt_is_refused_and_a_retake_becomes_attempt_two()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(passPercentage: 60m, isFinalExam: false);
        var student = world.AddStudent("Ali", "Hassan");

        var first = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 40m, false, null), world.UserId);
        Assert.Equal(1, first.Data!.AttemptNumber);

        var duplicate = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 45m, false, null), world.UserId);
        Assert.False(duplicate.Success);
        Assert.Contains("already has a result", duplicate.Message);

        var retake = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 70m, true, "Second sitting"), world.UserId);
        Assert.True(retake.Success, retake.Message);
        Assert.Equal(2, retake.Data!.AttemptNumber);
    }

    [Fact]
    public async Task A_retake_without_an_earlier_attempt_is_refused()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(isFinalExam: false);
        var student = world.AddStudent("Ali", "Hassan");

        var retake = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 70m, true, "Second sitting"), world.UserId);

        Assert.False(retake.Success);
        Assert.Contains("no earlier attempt", retake.Message);
    }

    // ── Branch scope (finding P13) ───────────────────────────────────────────

    [Fact]
    public async Task A_write_from_another_branch_is_refused()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(isFinalExam: false);
        var student = world.AddStudent("Ali", "Hassan");

        var added = await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 80m, false, null), world.UserId, Guid.NewGuid());

        Assert.False(added.Success);
        Assert.Contains("another branch", added.Message);
        Assert.Empty(world.Context.ExamResults);
    }

    // ── Ranking (findings P6, P7, P8) ────────────────────────────────────────

    [Fact]
    public async Task Ranking_compares_percentages_not_raw_marks()
    {
        using var world = new TestWorld().WithGroup();
        var quiz = world.AddExam(totalMarks: 20m, passPercentage: 50m, isFinalExam: false, title: "Quiz");
        var final = world.AddExam(totalMarks: 100m, passPercentage: 60m, isFinalExam: false, title: "Final");
        var ali = world.AddStudent("Ali", "Hassan");
        var mona = world.AddStudent("Mona", "Adel");

        await world.Exams.AddResultAsync(
            new AddExamResultRequest(quiz.Id, ali, 19m, false, null), world.UserId);   // 95 percent
        await world.Exams.AddResultAsync(
            new AddExamResultRequest(final.Id, mona, 60m, false, null), world.UserId); // 60 percent

        var ranking = await world.Exams.GetRankingByBranchAsync(
            world.BranchId, new RankingFilterRequest(Page: 1, PageSize: 20, GroupId: world.GroupId));

        var rows = ranking.Data!.Items.ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(ali, rows[0].StudentId);
        Assert.Equal(95m, rows[0].AveragePercent);
        Assert.Equal(1, rows[0].Rank);
        Assert.Equal(mona, rows[1].StudentId);
        Assert.Equal(60m, rows[1].AveragePercent);
        Assert.Equal(2, rows[1].Rank);
    }

    [Fact]
    public async Task Equal_marks_share_a_rank_and_the_next_rank_skips_a_number()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(passPercentage: 50m, isFinalExam: false);
        var ali = world.AddStudent("Ali", "Hassan");
        var mona = world.AddStudent("Mona", "Adel");
        var sara = world.AddStudent("Sara", "Fouad");

        await world.Exams.AddResultAsync(new AddExamResultRequest(exam.Id, ali, 80m, false, null), world.UserId);
        await world.Exams.AddResultAsync(new AddExamResultRequest(exam.Id, mona, 80m, false, null), world.UserId);
        await world.Exams.AddResultAsync(new AddExamResultRequest(exam.Id, sara, 70m, false, null), world.UserId);

        var ranking = (await world.Exams.GetRankingByExamAsync(exam.Id)).Data!.ToList();

        Assert.Equal(3, ranking.Count);
        Assert.Equal(new[] { 1, 1, 3 }, ranking.Select(r => r.Rank).ToArray());
        Assert.All(ranking.Take(2), r => Assert.Equal(80m, r.BestPercent));
    }

    [Fact]
    public async Task A_retake_counts_as_one_exam_in_the_aggregate_ranking()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(passPercentage: 60m, isFinalExam: false);
        var student = world.AddStudent("Ali", "Hassan");

        await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 40m, false, null), world.UserId);
        await world.Exams.AddResultAsync(
            new AddExamResultRequest(exam.Id, student, 70m, true, "Second sitting"), world.UserId);

        var ranking = await world.Exams.GetRankingByBranchAsync(
            world.BranchId, new RankingFilterRequest(Page: 1, PageSize: 20, GroupId: world.GroupId));

        var row = Assert.Single(ranking.Data!.Items);
        Assert.Equal(1, row.ExamsCount);
        Assert.Equal(2, row.Attempts);
        Assert.Equal(70m, row.AveragePercent);   // the best attempt, not the average of both
        Assert.True(row.Passed);
    }

    // ── Exam list filters (finding P11) ──────────────────────────────────────

    [Fact]
    public async Task The_passed_and_failed_filters_do_not_overlap()
    {
        using var world = new TestWorld().WithGroup();
        var allPassed = world.AddExam(isFinalExam: false, title: "All passed");
        var mixed = world.AddExam(isFinalExam: false, title: "Mixed");
        var ali = world.AddStudent("Ali", "Hassan");
        var mona = world.AddStudent("Mona", "Adel");

        await world.Exams.AddResultAsync(new AddExamResultRequest(allPassed.Id, ali, 90m, false, null), world.UserId);
        await world.Exams.AddResultAsync(new AddExamResultRequest(allPassed.Id, mona, 80m, false, null), world.UserId);
        await world.Exams.AddResultAsync(new AddExamResultRequest(mixed.Id, ali, 90m, false, null), world.UserId);
        await world.Exams.AddResultAsync(new AddExamResultRequest(mixed.Id, mona, 10m, false, null), world.UserId);

        var passed = await world.Exams.GetByBranchAsync(
            world.BranchId, new ExamFilterRequest(Page: 1, PageSize: 20, ResultFilter: "passed"));
        var failed = await world.Exams.GetByBranchAsync(
            world.BranchId, new ExamFilterRequest(Page: 1, PageSize: 20, ResultFilter: "failed"));

        Assert.Equal(allPassed.Id, Assert.Single(passed.Data!.Items).Id);
        Assert.Equal(mixed.Id, Assert.Single(failed.Data!.Items).Id);
    }

    // ── Group delete (finding P17) ───────────────────────────────────────────

    [Fact]
    public async Task Deleting_a_group_that_has_exams_is_refused_with_a_message()
    {
        using var world = new TestWorld().WithGroup();
        world.Context.Enrollments.Remove(world.EnrollmentOf(world.StudentId));
        world.Context.SaveChanges();
        world.AddExam();

        var deleted = await world.Groups.DeleteAsync(world.GroupId);

        Assert.False(deleted.Success);
        Assert.Contains("exams", deleted.Message);
        Assert.NotNull(world.Context.Groups.SingleOrDefault(g => g.Id == world.GroupId));
    }

    // ── Dashboard pass rate (finding P16) ────────────────────────────────────

    [Fact]
    public async Task The_dashboard_pass_rate_counts_students_not_attempts()
    {
        using var world = new TestWorld().WithGroup();
        var exam = world.AddExam(passPercentage: 60m, isFinalExam: false);
        var ali = world.AddStudent("Ali", "Hassan");
        var mona = world.AddStudent("Mona", "Adel");

        await world.Exams.AddResultAsync(new AddExamResultRequest(exam.Id, ali, 40m, false, null), world.UserId);
        await world.Exams.AddResultAsync(new AddExamResultRequest(exam.Id, ali, 80m, true, "Second sitting"), world.UserId);
        await world.Exams.AddResultAsync(new AddExamResultRequest(exam.Id, mona, 90m, false, null), world.UserId);

        var summary = await world.Dashboard.GetExamSummaryRichAsync(
            world.BranchId,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
            null, 1, 10);

        Assert.True(summary.Success, summary.Message);
        Assert.Equal(1d, summary.Data!.AvgPassRate!.Value, 3); // both students passed, retake ignored
    }
}
