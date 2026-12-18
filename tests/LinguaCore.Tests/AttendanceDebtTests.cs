using LinguaCore.Application.DTOs.Request;
using LinguaCore.Application.DTOs.Response;
using LinguaCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace LinguaCore.Tests;

// A student who is enrolled but has paid nothing is a debtor: the enrollment is the
// promise to pay, and it stays owing until the first payment. The attendance screen
// shows the same thing in place, for the session's own period.
public class AttendanceDebtTests
{
    /// <summary>Adds a student to the group with the given enrollment status and fee.</summary>
    private static Enrollment AddEnrollment(
        TestWorld world, string firstName, string lastName, Guid statusId, decimal fee)
    {
        var person = new Person { FirstName = firstName, LastName = lastName };
        world.Context.Persons.Add(person);
        var student = new Student { BranchId = world.BranchId, PersonId = person.Id };
        world.Context.Students.Add(student);
        var enrollment = new Enrollment
        {
            StudentId = student.Id,
            GroupId = world.GroupId,
            EnrollStatusId = statusId,
            EnrollDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            EffectiveFee = fee,
        };
        world.Context.Enrollments.Add(enrollment);
        world.Context.SaveChanges();
        return enrollment;
    }

    private static async Task TakePaymentAsync(
        TestWorld world, Guid enrollmentId, decimal amountDue, decimal amountPaid)
    {
        var result = await world.Payments.CreateAsync(
            new CreatePaymentRequest(
                enrollmentId, world.PaymentMethodId, world.PeriodLabelId,
                amountDue, amountPaid,
                new DateTime(2026, 1, 31, 0, 0, 0, DateTimeKind.Utc), null),
            world.UserId);

        Assert.True(result.Success, result.Message);
    }

    // ── The debts list ────────────────────────────────────────────────────────

    [Fact]
    public async Task A_pending_enrollment_that_paid_nothing_appears_as_a_debt()
    {
        using var world = new TestWorld().WithGroup();
        var pending = AddEnrollment(world, "Mona", "Fathy", TestWorld.PendingStatus, 2400m);

        var debts = (await world.Payments.GetDebtsByBranchAsync(world.BranchId)).Data!.ToList();

        var row = Assert.Single(debts, d => d.EnrollmentId == pending.Id);
        Assert.Equal(2400m, row.EffectiveFee);
        Assert.Equal(0m, row.AmountPaid);
        Assert.Equal(2400m, row.Balance);
        // No invoice means no due date to be late against.
        Assert.False(row.IsOverdue);
    }

    [Fact]
    public async Task A_pending_enrollment_with_no_fee_is_not_a_debt()
    {
        using var world = new TestWorld().WithGroup();
        AddEnrollment(world, "Nada", "Sabry", TestWorld.PendingStatus, 0m);

        var debts = (await world.Payments.GetDebtsByBranchAsync(world.BranchId)).Data!.ToList();

        // The world's own student still owes their fee; the zero-fee one owes nothing.
        Assert.DoesNotContain(debts, d => d.EffectiveFee == 0m);
    }

    // ── The attendance screen ─────────────────────────────────────────────────

    [Fact]
    public async Task Attendance_marks_exactly_the_students_who_owe_for_the_period()
    {
        using var world = new TestWorld().WithGroup();
        var session = world.AddSession(1);

        // The world's own student pays in full.
        await TakePaymentAsync(world, world.EnrollmentId, 2400m, 2400m);

        // A second student pays part of it, a third has paid nothing, a fourth left.
        var partial = AddEnrollment(world, "Hany", "Adel", TestWorld.ActiveStatus, 2400m);
        await TakePaymentAsync(world, partial.Id, 2400m, 1000m);
        var unpaid = AddEnrollment(world, "Sara", "Kamal", TestWorld.PendingStatus, 2400m);
        AddEnrollment(world, "Tarek", "Nabil", TestWorld.DroppedStatus, 2400m);

        var rows = (await world.Sessions.GetAttendanceBySessionAsync(session.Id)).Data!.ToList();

        // The student who left is not on the list at all.
        Assert.Equal(3, rows.Count);
        Assert.DoesNotContain(rows, r => r.StudentName == "Tarek Nabil");

        // Paid in full: nothing owed.
        var paidRow = Assert.Single(rows, r => r.StudentId == world.StudentId);
        Assert.Equal(2400m, paidRow.PeriodDue);
        Assert.Equal(2400m, paidRow.PeriodPaid);

        // Part payment: owes the rest.
        var partialRow = Assert.Single(rows, r => r.StudentId == partial.StudentId);
        Assert.Equal(2400m, partialRow.PeriodDue);
        Assert.Equal(1000m, partialRow.PeriodPaid);

        // Nothing paid: owes the whole effective fee.
        var unpaidRow = Assert.Single(rows, r => r.StudentId == unpaid.StudentId);
        Assert.Equal(2400m, unpaidRow.PeriodDue);
        Assert.Equal(0m, unpaidRow.PeriodPaid);

        var owing = rows.Where(r => r.PeriodDue - r.PeriodPaid > 0).Select(r => r.StudentId).ToList();
        Assert.Equal(2, owing.Count);
        Assert.Contains(partial.StudentId, owing);
        Assert.Contains(unpaid.StudentId, owing);
    }

    [Fact]
    public async Task Attendance_owes_nothing_when_the_group_has_no_fee()
    {
        using var world = new TestWorld().WithGroup();
        var session = world.AddSession(1);

        // An exams-only style group: no fee, nobody billed.
        var group = await world.Context.Groups.FirstAsync(g => g.Id == world.GroupId);
        group.FeeAmount = 0m;
        foreach (var enrollment in await world.Context.Enrollments.ToListAsync())
            enrollment.EffectiveFee = 0m;
        world.Context.SaveChanges();

        var rows = (await world.Sessions.GetAttendanceBySessionAsync(session.Id)).Data!.ToList();

        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Equal(0m, r.PeriodDue - r.PeriodPaid));
    }

    [Fact]
    public async Task Attendance_owes_nothing_when_the_session_has_no_period()
    {
        using var world = new TestWorld().WithGroup();
        var session = world.AddSession(1);

        // A legacy row with no period: the screen must not flag the whole group.
        var stored = await world.Context.Sessions.FirstAsync(s => s.Id == session.Id);
        stored.PeriodLabelId = Guid.Empty;
        world.Context.SaveChanges();

        var rows = (await world.Sessions.GetAttendanceBySessionAsync(session.Id)).Data!.ToList();

        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Equal(0m, r.PeriodDue - r.PeriodPaid));
    }
}
