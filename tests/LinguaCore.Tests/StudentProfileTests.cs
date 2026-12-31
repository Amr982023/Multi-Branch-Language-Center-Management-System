using LinguaCore.Domain.Entities;

namespace LinguaCore.Tests;

// The student profile's two new reads: the attendance history (present / absent /
// reverted records dropped) and the printed card data for a group.
public class StudentProfileTests
{
    private static AttendanceRecord AddAttendance(
        TestWorld world, Guid sessionId, string status, bool reverted = false)
    {
        var record = new AttendanceRecord
        {
            SessionId = sessionId,
            StudentId = world.StudentId,
            RecordedBy = world.UserId,
            Status = status,
            Method = "MANUAL",
            RecordedAt = new DateTime(2026, 1, 1, 9, 5, 0, DateTimeKind.Utc),
            Reverted = reverted,
        };
        world.Context.AttendanceRecords.Add(record);
        world.Context.SaveChanges();
        return record;
    }

    [Fact]
    public async Task Attendance_counts_present_and_absent_and_leaves_out_reverted_records()
    {
        using var world = new TestWorld().WithGroup();
        var first = world.AddSession(1);
        var second = world.AddSession(2);
        var reverted = world.AddSession(3);

        AddAttendance(world, first.Id, "PRESENT");
        AddAttendance(world, second.Id, "ABSENT");
        AddAttendance(world, reverted.Id, "PRESENT", reverted: true);

        var result = await world.Students.GetAttendanceAsync(world.StudentId);

        Assert.True(result.Success, result.Message);
        var data = result.Data!;
        Assert.Equal(1, data.Summary.Present);
        Assert.Equal(1, data.Summary.Absent);
        Assert.Equal(2, data.Summary.Total);

        var rows = data.Rows.ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(second.Id, rows[0].SessionId);        // newest session first
        Assert.Equal("First Month", rows[0].PeriodLabel);
        Assert.Equal("A1 Evening", rows[0].GroupName);
        Assert.Equal("English", rows[0].LanguageName);
        Assert.Equal("A1", rows[0].LevelCode);
        Assert.DoesNotContain(rows, r => r.SessionId == reverted.Id);
    }

    [Fact]
    public async Task A_row_stored_as_excused_counts_as_absent_and_is_left_untouched()
    {
        using var world = new TestWorld().WithGroup();
        var session = world.AddSession(1);
        AddAttendance(world, session.Id, "EXCUSED");

        var result = await world.Students.GetAttendanceAsync(world.StudentId);
        var data = result.Data!;

        Assert.Equal(0, data.Summary.Present);
        Assert.Equal(1, data.Summary.Absent);
        Assert.Equal(1, data.Summary.Total);

        // the stored value is history: the read reports it, it does not rewrite it
        var stored = world.Context.AttendanceRecords.First(a => a.SessionId == session.Id);
        Assert.Equal("EXCUSED", stored.Status);
    }

    [Fact]
    public async Task Marking_attendance_accepts_present_and_absent_only()
    {
        using var world = new TestWorld().WithGroup();
        var session = world.AddSession(1);

        var bad = await world.Sessions.MarkAttendanceAsync(
            new LinguaCore.Application.DTOs.Request.MarkAttendanceRequest(
                session.Id, world.StudentId, "EXCUSED", "MANUAL", world.UserId));
        Assert.False(bad.Success);

        var ok = await world.Sessions.MarkAttendanceAsync(
            new LinguaCore.Application.DTOs.Request.MarkAttendanceRequest(
                session.Id, world.StudentId, "ABSENT", "MANUAL", world.UserId));
        Assert.True(ok.Success, ok.Message);
        Assert.Equal("ABSENT", ok.Data!.Status);

        // a second mark corrects the same row instead of failing or inserting
        var corrected = await world.Sessions.MarkAttendanceAsync(
            new LinguaCore.Application.DTOs.Request.MarkAttendanceRequest(
                session.Id, world.StudentId, "PRESENT", "MANUAL", world.UserId));
        Assert.True(corrected.Success, corrected.Message);
        Assert.Equal("PRESENT", corrected.Data!.Status);
        Assert.Single(world.Context.AttendanceRecords.Where(a => a.SessionId == session.Id));

        // PRESENT -> ABSENT writes the status itself; it does not just clear the row
        var backToAbsent = await world.Sessions.MarkAttendanceAsync(
            new LinguaCore.Application.DTOs.Request.MarkAttendanceRequest(
                session.Id, world.StudentId, "ABSENT", "MANUAL", world.UserId));
        Assert.True(backToAbsent.Success, backToAbsent.Message);
        Assert.Equal("ABSENT", backToAbsent.Data!.Status);
        Assert.Single(world.Context.AttendanceRecords.Where(a => a.SessionId == session.Id));

        // and it survives the revert path: the reverted row is reused, not duplicated,
        // and the revert flags are cleared by the write
        var reverted = await world.Sessions.RevertAttendanceAsync(
            new LinguaCore.Application.DTOs.Request.RevertAttendanceRequest(
                backToAbsent.Data.Id, "scanned the wrong card", world.UserId));
        Assert.True(reverted.Success, reverted.Message);

        var afterRevert = await world.Sessions.MarkAttendanceAsync(
            new LinguaCore.Application.DTOs.Request.MarkAttendanceRequest(
                session.Id, world.StudentId, "ABSENT", "MANUAL", world.UserId));
        Assert.True(afterRevert.Success, afterRevert.Message);
        Assert.Equal("ABSENT", afterRevert.Data!.Status);
        Assert.False(afterRevert.Data.Reverted);
        Assert.Single(world.Context.AttendanceRecords.Where(a => a.SessionId == session.Id));
    }

    [Fact]
    public async Task Attendance_for_an_unknown_student_is_a_failure()
    {
        using var world = new TestWorld().WithGroup();
        var result = await world.Students.GetAttendanceAsync(Guid.NewGuid());
        Assert.False(result.Success);
    }

    [Fact]
    public async Task Cards_carry_name_group_language_level_phone_and_qr()
    {
        using var world = new TestWorld().WithGroup();
        var student = world.Context.Students.First(s => s.Id == world.StudentId);
        var person = world.Context.Persons.First(p => p.Id == student.PersonId);
        person.Phone = "01000000001";
        world.Context.SaveChanges();

        var cards = (await world.Groups.GetCardsAsync(world.GroupId)).Data!.ToList();

        var card = Assert.Single(cards);
        Assert.Equal("Mariam Adel", card.StudentName);
        Assert.Equal("A1 Evening", card.GroupName);
        Assert.Equal("English", card.LanguageName);
        Assert.Equal("A1", card.LevelCode);
        Assert.Equal("01000000001", card.Phone);
        Assert.False(string.IsNullOrWhiteSpace(card.QrCode));
        Assert.Equal("Main", card.BranchName);   // the centre that hands the card out
    }

    [Fact]
    public async Task Cards_leave_out_students_who_left_and_print_one_per_student()
    {
        using var world = new TestWorld().WithGroup();

        var person = new Person { FirstName = "Omar", LastName = "Said" };
        world.Context.Persons.Add(person);
        var cancelled = new Student { BranchId = world.BranchId, PersonId = person.Id };
        world.Context.Students.Add(cancelled);
        world.Context.Enrollments.Add(new Enrollment
        {
            StudentId = cancelled.Id,
            GroupId = world.GroupId,
            EnrollStatusId = TestWorld.CancelledStatus,
            EnrollDate = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            EffectiveFee = 2400m,
        });

        // A second enrollment in the same group must not print a second card.
        world.Context.Enrollments.Add(new Enrollment
        {
            StudentId = world.StudentId,
            GroupId = world.GroupId,
            EnrollStatusId = TestWorld.ActiveStatus,
            EnrollDate = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
            EffectiveFee = 2400m,
        });
        world.Context.SaveChanges();

        var cards = (await world.Groups.GetCardsAsync(world.GroupId)).Data!.ToList();
        Assert.Single(cards);
        Assert.Equal(world.StudentId, cards[0].StudentId);

        var single = (await world.Groups.GetCardsAsync(world.GroupId, world.StudentId)).Data!.ToList();
        Assert.Single(single);

        var gone = (await world.Groups.GetCardsAsync(world.GroupId, cancelled.Id)).Data!.ToList();
        Assert.Empty(gone);
    }

    [Fact]
    public async Task Cards_for_an_unknown_group_is_a_failure()
    {
        using var world = new TestWorld().WithGroup();
        var result = await world.Groups.GetCardsAsync(Guid.NewGuid());
        Assert.False(result.Success);
    }

    // ── What one student owes ────────────────────────────────────────────────

    [Fact]
    public async Task Student_debts_are_the_branch_rule_narrowed_to_one_student()
    {
        using var world = new TestWorld().WithGroup();
        world.AddSession(1);

        // a second student in the same group, also owing
        var person = new Person { FirstName = "Omar", LastName = "Said" };
        world.Context.Persons.Add(person);
        var other = new Student { BranchId = world.BranchId, PersonId = person.Id };
        world.Context.Students.Add(other);
        world.Context.Enrollments.Add(new Enrollment
        {
            StudentId = other.Id,
            GroupId = world.GroupId,
            EnrollStatusId = TestWorld.ActiveStatus,
            EnrollDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            EffectiveFee = 2400m,
        });
        world.Context.SaveChanges();

        var debts = (await world.Payments.GetDebtsByStudentAsync(world.StudentId)).Data!.ToList();

        Assert.NotEmpty(debts);
        Assert.All(debts, d => Assert.Equal(world.StudentId, d.StudentId));
        Assert.DoesNotContain(debts, d => d.StudentId == other.Id);
        Assert.Equal(2400m, debts.Sum(d => d.Balance));
    }

    [Fact]
    public async Task Student_debts_are_empty_once_the_period_is_paid()
    {
        using var world = new TestWorld().WithGroup();
        world.AddSession(1);
        await world.TakePaymentAsync(2400m);

        var debts = (await world.Payments.GetDebtsByStudentAsync(world.StudentId)).Data!.ToList();

        Assert.Empty(debts);
    }

    [Fact]
    public async Task A_part_payment_past_its_due_date_reads_as_late_on_the_student_view()
    {
        using var world = new TestWorld().WithGroup();
        world.AddSession(1);
        await world.TakePaymentAsync(
            1000m, 2400m, new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc));

        var row = Assert.Single(
            (await world.Payments.GetDebtsByStudentAsync(world.StudentId)).Data!.ToList());

        Assert.Equal(2400m, row.EffectiveFee);
        Assert.Equal(1000m, row.AmountPaid);
        Assert.Equal(1400m, row.Balance);
        Assert.True(row.IsOverdue);
    }

    // ── The queue scan: clean students are marked, debtors are not ───────────

    [Fact]
    public async Task A_scan_does_not_mark_a_student_who_owes()
    {
        using var world = new TestWorld().WithGroup();
        var session = world.AddSession(1);
        var qr = world.Context.Students.First(s => s.Id == world.StudentId).QrCode;

        var result = await world.Sessions.QrAttendanceAsync(
            new LinguaCore.Application.DTOs.Request.QrAttendanceRequest(qr, session.Id, world.UserId));

        Assert.True(result.Success, result.Message);
        Assert.False(result.Data!.Marked);
        Assert.Equal(2400m, result.Data.Balance);
        Assert.Empty(world.Context.AttendanceRecords.Where(a => a.SessionId == session.Id));
    }

    [Fact]
    public async Task A_scan_marks_a_student_who_owes_nothing()
    {
        using var world = new TestWorld().WithGroup();
        var session = world.AddSession(1);
        await world.TakePaymentAsync(2400m);
        var qr = world.Context.Students.First(s => s.Id == world.StudentId).QrCode;

        var result = await world.Sessions.QrAttendanceAsync(
            new LinguaCore.Application.DTOs.Request.QrAttendanceRequest(qr, session.Id, world.UserId));

        Assert.True(result.Success, result.Message);
        Assert.True(result.Data!.Marked);

        var record = Assert.Single(
            world.Context.AttendanceRecords.Where(a => a.SessionId == session.Id));
        Assert.Equal("PRESENT", record.Status);
        Assert.Equal("QR_SCAN", record.Method);
    }
}
