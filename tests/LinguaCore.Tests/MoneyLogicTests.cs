using LinguaCore.Application.DTOs.Request;
using LinguaCore.Application.Services.Money;
using LinguaCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace LinguaCore.Tests;

public class MoneyLogicTests
{
    private static readonly DateTime WindowStart = DateTime.UtcNow.AddDays(-2);
    private static readonly DateTime WindowEnd = DateTime.UtcNow.AddDays(2);

    // ── Item 6: amount validation ─────────────────────────────────────────────

    [Fact]
    public async Task Payment_rejects_a_paid_amount_above_the_amount_due()
    {
        using var world = new TestWorld().WithGroup();

        var result = await world.Payments.CreateAsync(
            new CreatePaymentRequest(world.EnrollmentId, world.PaymentMethodId, world.PeriodLabelId,
                1000m, 1500m, DateTime.UtcNow, null),
            world.UserId);

        Assert.False(result.Success);
        Assert.Contains("cannot exceed", result.Message);
    }

    [Fact]
    public async Task Payment_rejects_a_negative_amount()
    {
        using var world = new TestWorld().WithGroup();

        var result = await world.Payments.CreateAsync(
            new CreatePaymentRequest(world.EnrollmentId, world.PaymentMethodId, world.PeriodLabelId,
                1000m, -50m, DateTime.UtcNow, null),
            world.UserId);

        Assert.False(result.Success);
        Assert.Contains("negative", result.Message);
    }

    [Fact]
    public async Task Payment_refuses_a_period_with_no_expected_session_count()
    {
        using var world = new TestWorld().WithGroup(sessionsPerMonth: 0, expectedSessions: 0);

        var result = await world.Payments.CreateAsync(
            new CreatePaymentRequest(world.EnrollmentId, world.PaymentMethodId, world.PeriodLabelId,
                1000m, 1000m, DateTime.UtcNow, null),
            world.UserId);

        Assert.False(result.Success);
        Assert.Contains("expected session count", result.Message);
    }

    // ── Item 7: one payment per enrollment + period ───────────────────────────

    [Fact]
    public void The_payment_table_carries_a_unique_index_on_enrollment_and_period()
    {
        using var world = new TestWorld();

        var index = world.Context.Model
            .FindEntityType(typeof(Payment))!
            .GetIndexes()
            .Single(i => i.Properties.Select(p => p.Name)
                .SequenceEqual(new[] { nameof(Payment.EnrollmentId), nameof(Payment.PeriodLabelId) }));

        Assert.True(index.IsUnique);
    }

    [Fact]
    public async Task A_second_payment_for_the_same_period_is_refused()
    {
        using var world = new TestWorld().WithGroup();
        await world.TakePaymentAsync(1200m);

        var second = await world.Payments.CreateAsync(
            new CreatePaymentRequest(world.EnrollmentId, world.PaymentMethodId, world.PeriodLabelId,
                2400m, 1200m, DateTime.UtcNow, null),
            world.UserId);

        Assert.False(second.Success);
        Assert.Contains("Settle Balance", second.Message);
    }

    // ── Item 8: catch-up only covers sessions that actually happened ──────────

    [Fact]
    public async Task Paying_for_a_month_does_not_book_commission_on_sessions_that_have_not_happened()
    {
        using var world = new TestWorld().WithGroup(expectedSessions: 8);
        for (var i = 1; i <= 8; i++) world.AddSession(i);   // scheduled, none held

        var paymentId = await world.TakePaymentAsync(2400m);

        var ledgers = world.Context.CommissionLedgers.Where(l => l.PaymentId == paymentId).ToList();

        Assert.Empty(ledgers);
        Assert.Equal(0, world.Context.Payments.Single(p => p.Id == paymentId).ProcessedSessionsCount);
    }

    [Fact]
    public async Task Paying_late_books_commission_for_the_sessions_already_held()
    {
        using var world = new TestWorld().WithGroup(expectedSessions: 8);
        world.AddSession(1, "COMPLETED");
        world.AddSession(2, "COMPLETED");
        for (var i = 3; i <= 8; i++) world.AddSession(i);

        var paymentId = await world.TakePaymentAsync(2400m);

        var ledgers = world.Context.CommissionLedgers
            .Where(l => l.PaymentId == paymentId && !l.IsAdjustment)
            .ToList();

        Assert.Equal(2, ledgers.Count);
        Assert.All(ledgers, l => Assert.Equal(300m, l.GrossPayment));
        Assert.All(ledgers, l => Assert.Equal(150m, l.CommissionAmount));
    }

    // ── Item 10: the split is frozen at payment time ──────────────────────────

    [Fact]
    public async Task Changing_the_group_rate_later_does_not_restate_commission_already_taken()
    {
        using var world = new TestWorld().WithGroup(commissionPct: 50m, expectedSessions: 8);
        var paymentId = await world.TakePaymentAsync(2400m);

        var group = world.Context.Groups.Single(g => g.Id == world.GroupId);
        group.InstructorCommissionPct = 20m;
        group.SessionsPerMonth = 4;
        world.Context.SaveChanges();

        var session = world.AddSession(1);
        await world.CompleteSessionAsync(session);

        var ledger = world.Context.CommissionLedgers.Single(l => l.PaymentId == paymentId);

        Assert.Equal(50m, ledger.CommissionPct);
        Assert.Equal(300m, ledger.GrossPayment);
        Assert.Equal(150m, ledger.CommissionAmount);
    }

    // ── Item 9: the adjustment path ───────────────────────────────────────────

    [Fact]
    public async Task Cancelling_a_paid_session_posts_a_reversal_instead_of_being_refused()
    {
        using var world = new TestWorld().WithGroup(commissionPct: 50m, expectedSessions: 8);
        var paymentId = await world.TakePaymentAsync(2400m);

        var session = world.AddSession(1);
        await world.CompleteSessionAsync(session);

        var cancel = await world.Sessions.UpdateAsync(new UpdateSessionRequest(
            session.Id, session.ScheduledDate, session.InstructorId, session.Topic,
            session.HallId, session.ZoomAccountId, "CANCELLED", "teacher sick"));

        Assert.True(cancel.Success);

        var adjustment = world.Context.CommissionLedgers
            .Single(l => l.PaymentId == paymentId && l.IsAdjustment);

        Assert.Equal(-300m, adjustment.GrossPayment);
        Assert.Equal(-150m, adjustment.CommissionAmount);
        Assert.Equal(CommissionAdjustmentWriter.ReasonSessionCancelled, adjustment.AdjustmentReason);
    }

    [Fact]
    public async Task A_manual_adjustment_cannot_take_back_more_than_was_booked()
    {
        using var world = new TestWorld().WithGroup(expectedSessions: 8);
        var paymentId = await world.TakePaymentAsync(2400m);
        var session = world.AddSession(1);
        await world.CompleteSessionAsync(session);

        var result = await world.Payments.AdjustCommissionAsync(
            new AdjustCommissionRequest(paymentId, 900m, "too much"), world.UserId);

        Assert.False(result.Success);
        Assert.Contains("still booked", result.Message);
    }

    // ── Item 1: receipts carry their own collection date ──────────────────────

    [Fact]
    public async Task Settling_a_balance_records_a_new_receipt_dated_today()
    {
        using var world = new TestWorld().WithGroup();
        var paymentId = await world.TakePaymentAsync(1200m);

        var settle = await world.Payments.SettleBalanceAsync(new SettleOutstandingBalanceRequest(
            world.EnrollmentId, world.PeriodLabelId, 1200m, "rest of the month"));
        Assert.True(settle.Success);

        var receipts = world.Context.Receipts.Where(r => r.PaymentId == paymentId).OrderBy(r => r.CreatedAt).ToList();

        Assert.Equal(2, receipts.Count);
        Assert.Equal(ReceiptKinds.Collection, receipts[0].Kind);
        Assert.Equal(1200m, receipts[0].Amount);
        Assert.Equal(ReceiptKinds.Settle, receipts[1].Kind);
        Assert.Equal(1200m, receipts[1].Amount);
        Assert.True(receipts[1].CollectedAt >= receipts[0].CollectedAt);
    }

    // ── Item 2: Center Net Earned is measured on money received ───────────────

    [Fact]
    public async Task Center_net_earned_uses_income_received_not_the_part_already_distributed()
    {
        using var world = new TestWorld().WithGroup(commissionPct: 50m, expectedSessions: 8);
        for (var i = 1; i <= 8; i++) world.AddSession(i);

        var paymentId = await world.TakePaymentAsync(2400m);

        // Four of eight sessions held, then the student exits and 1,200 goes back.
        for (var i = 1; i <= 4; i++)
        {
            var s = world.Context.Sessions.Single(x => x.SessionNumber == i);
            await world.CompleteSessionAsync(s);
        }

        world.Context.RefundRecords.Add(new RefundRecord
        {
            StudentId = world.StudentId,
            PaymentId = paymentId,
            PaymentMethodId = world.PaymentMethodId,
            ProcessedBy = world.UserId,
            SessionsAttended = 4,
            SessionsTotal = 8,
            AmountPaid = 2400m,
            RefundAmount = 1200m,
            CalculatedRefundAmount = 1200m,
            ActualRefundAmount = 1200m,
            RefundDate = DateTime.UtcNow,
        });
        world.Context.SaveChanges();

        var closing = await world.Closings.CreateGenericClosingAsync(new CreateGenericClosingRequest(
            world.BranchId, world.UserId, WindowStart, WindowEnd, "month end"));

        Assert.True(closing.Success);
        Assert.Equal(2400m, closing.Data!.TotalIncomeReceived);
        Assert.Equal(1200m, closing.Data.TotalRefunded);
        Assert.Equal(600m, closing.Data.CenterNetEarned);
    }

    // ── Item 3: a swept deduction is frozen ───────────────────────────────────

    [Fact]
    public async Task A_center_deduction_cannot_be_edited_once_it_was_swept_into_a_closing()
    {
        using var world = new TestWorld().WithGroup();

        var deduction = await world.Deductions.CreateAsync(new CreateCenterDeductionRequest(
            world.BranchId, "Electricity", 300m, DateTime.UtcNow, world.UserId, null));
        Assert.True(deduction.Success);

        var closing = new GenericClosing
        {
            BranchId = world.BranchId,
            CreatedBy = world.UserId,
            PeriodStart = WindowStart,
            PeriodEnd = WindowEnd,
            Status = "CONFIRMED",
        };
        world.Context.GenericClosings.Add(closing);
        world.Context.SaveChanges();

        world.Context.GenericClosingCenterDeductions.Add(new GenericClosingCenterDeduction
        {
            GenericClosingId = closing.Id,
            CenterDeductionId = deduction.Data!.Id,
            Name = "Electricity",
            Amount = 300m,
            DeductionDate = DateTime.UtcNow,
        });
        world.Context.SaveChanges();

        var update = await world.Deductions.UpdateAsync(new UpdateCenterDeductionRequest(
            deduction.Data.Id, "Electricity", 900m, DateTime.UtcNow, null));

        Assert.False(update.Success);
        Assert.Contains("can't be edited", update.Message);
    }

    // ── Item 15: a refund counts sessions held, not rows created ──────────────

    [Fact]
    public async Task A_refund_preview_does_not_treat_scheduled_sessions_as_consumed()
    {
        using var world = new TestWorld().WithGroup(expectedSessions: 8);
        for (var i = 1; i <= 8; i++) world.AddSession(i);   // the whole month is on the calendar
        await world.TakePaymentAsync(2400m);

        var preview = await world.Enrollments.GetRefundPreviewAsync(world.EnrollmentId);

        Assert.True(preview.Success);
        Assert.Equal(0, preview.Data!.AttendedSessions);
        Assert.True(preview.Data.CanRefund);
        Assert.Equal(2400m, preview.Data.CalculatedRefundAmount);
    }

    // ── Item 16: status transitions ───────────────────────────────────────────

    [Fact]
    public async Task A_refunded_enrollment_cannot_be_flipped_back_to_active()
    {
        using var world = new TestWorld().WithGroup();

        var enrollment = world.Context.Enrollments.Single(e => e.Id == world.EnrollmentId);
        enrollment.EnrollStatusId = TestWorld.ExitedRefundedStatus;
        world.Context.SaveChanges();

        var result = await world.Enrollments.UpdateStatusAsync(
            new UpdateEnrollmentStatusRequest(world.EnrollmentId, TestWorld.ActiveStatus));

        Assert.False(result.Success);
        Assert.Contains("EXITED_REFUNDED", result.Message);
    }

    [Fact]
    public async Task A_pending_enrollment_can_be_activated()
    {
        using var world = new TestWorld().WithGroup();

        var enrollment = world.Context.Enrollments.Single(e => e.Id == world.EnrollmentId);
        enrollment.EnrollStatusId = TestWorld.PendingStatus;
        world.Context.SaveChanges();

        var result = await world.Enrollments.UpdateStatusAsync(
            new UpdateEnrollmentStatusRequest(world.EnrollmentId, TestWorld.ActiveStatus));

        Assert.True(result.Success);
    }

    [Fact]
    public void Terminal_statuses_are_terminal()
    {
        Assert.False(EnrollmentStatusTransitions.IsAllowed(
            EnrollmentStatusTransitions.Completed, EnrollmentStatusTransitions.Active));
        Assert.False(EnrollmentStatusTransitions.IsAllowed(
            EnrollmentStatusTransitions.Cancelled, EnrollmentStatusTransitions.Pending));
        Assert.True(EnrollmentStatusTransitions.IsAllowed(
            EnrollmentStatusTransitions.Active, EnrollmentStatusTransitions.Suspended));
    }

    // ── Item 12: one overdue definition ───────────────────────────────────────

    [Fact]
    public async Task Overdue_is_decided_by_the_due_date()
    {
        using var world = new TestWorld().WithGroup();
        await world.TakePaymentAsync(1000m, amountDue: 2400m, dueDate: DateTime.UtcNow.AddDays(-10));

        var debts = await world.Payments.GetDebtsByBranchAsync(world.BranchId);
        var row = Assert.Single(debts.Data!);

        Assert.True(row.IsOverdue);
        Assert.NotNull(row.DueDate);
    }

    [Fact]
    public async Task A_balance_that_is_not_due_yet_is_not_overdue()
    {
        using var world = new TestWorld().WithGroup();
        await world.TakePaymentAsync(1000m, amountDue: 2400m, dueDate: DateTime.UtcNow.AddDays(10));

        var debts = await world.Payments.GetDebtsByBranchAsync(world.BranchId);
        var row = Assert.Single(debts.Data!);

        Assert.False(row.IsOverdue);
    }

    // ── The configured overdue threshold is applied ───────────────────────────

    [Fact]
    public async Task A_payment_past_its_due_date_and_the_threshold_is_overdue()
    {
        using var world = new TestWorld().WithGroup();
        // The seeded payment.overdue_days value is 6.
        await world.TakePaymentAsync(1000m, amountDue: 2400m, dueDate: DateTime.UtcNow.AddDays(-10));

        var row = Assert.Single((await world.Payments.GetDebtsByBranchAsync(world.BranchId)).Data!);

        Assert.True(row.IsOverdue);
    }

    [Fact]
    public async Task A_payment_past_its_due_date_but_inside_the_threshold_is_not_overdue()
    {
        using var world = new TestWorld().WithGroup();
        await world.TakePaymentAsync(1000m, amountDue: 2400m, dueDate: DateTime.UtcNow.AddDays(-2));

        var row = Assert.Single((await world.Payments.GetDebtsByBranchAsync(world.BranchId)).Data!);

        Assert.False(row.IsOverdue);
    }

    // ── Fallback rule when a payment has no due date of its own ───────────────

    [Fact]
    public async Task A_payment_with_no_due_date_falls_back_to_the_later_of_enrollment_and_first_session()
    {
        using var world = new TestWorld().WithGroup();
        world.AddSession(1, scheduled: new DateTime(2026, 1, 5, 9, 0, 0, DateTimeKind.Utc));
        await world.TakePaymentAsync(1000m, amountDue: 2400m, dueDate: default(DateTime));

        var debts = await world.Payments.GetDebtsByBranchAsync(world.BranchId);
        var row = Assert.Single(debts.Data!);

        // Enrollment was 2026-01-01, first session 2026-01-05: the later one wins.
        Assert.Equal(new DateTime(2026, 1, 5, 9, 0, 0, DateTimeKind.Utc), row.DueDate);
        Assert.True(row.IsOverdue);
    }

    [Fact]
    public async Task A_payment_with_no_due_date_and_a_future_first_session_is_not_overdue()
    {
        using var world = new TestWorld().WithGroup();
        world.AddSession(1, scheduled: DateTime.UtcNow.AddDays(30));
        await world.TakePaymentAsync(1000m, amountDue: 2400m, dueDate: default(DateTime));

        var debts = await world.Payments.GetDebtsByBranchAsync(world.BranchId);
        var row = Assert.Single(debts.Data!);

        Assert.False(row.IsOverdue);
    }

    // ── Item 14: null means every branch ──────────────────────────────────────

    [Fact]
    public async Task The_debt_list_with_no_branch_returns_every_branch()
    {
        using var world = new TestWorld().WithGroup();
        await world.TakePaymentAsync(1000m, amountDue: 2400m);

        var all = await world.Payments.GetDebtsByBranchAsync(null);

        Assert.True(all.Success);
        Assert.NotEmpty(all.Data!);
    }

    // ── Item 5: the drawer keeps every method and splits them out ─────────────

    [Fact]
    public async Task The_cash_drawer_totals_every_method_and_shows_the_split()
    {
        using var world = new TestWorld().WithGroup();
        var paymentId = await world.TakePaymentAsync(1000m, amountDue: 1000m);

        // A second collection on a different method, same day.
        await world.Payments.SettleBalanceAsync(new SettleOutstandingBalanceRequest(
            world.EnrollmentId, world.PeriodLabelId, 0m, null));

        world.Context.Receipts.Add(new Receipt
        {
            PaymentId = paymentId,
            BranchId = world.BranchId,
            StudentId = world.StudentId,
            GroupId = world.GroupId,
            PaymentMethodId = world.VisaMethodId,
            RecordedBy = world.UserId,
            Amount = 500m,
            CollectedAt = DateTime.UtcNow,
            Kind = ReceiptKinds.Collection,
        });
        world.Context.SaveChanges();

        var drawer = await world.Dashboard.GetCashDrawerAsync(world.BranchId, null, null, 1400m);

        Assert.True(drawer.Success);
        var data = drawer.Data!;

        Assert.Equal(1500m, data.CollectedInRange);
        Assert.Equal(2, data.ByMethod.Count);
        Assert.Equal(500m, data.ByMethod.Single(m => m.MethodName == "Visa").Collected);
        Assert.Equal(-100m, data.Variance);
        Assert.Equal(1500m, data.ExpectedClosingBalance);
    }

    // ── Pure arithmetic ───────────────────────────────────────────────────────

    [Fact]
    public void The_split_adds_up_to_the_amount_collected()
    {
        const decimal amount = 1000m;
        const int sessions = 3;

        var flat = CommissionMath.FlatPerSessionGross(amount, sessions);
        var remainder = CommissionMath.RemainderGross(amount, flat * 2);

        Assert.Equal(333.33m, flat);
        Assert.Equal(333.34m, remainder);
        Assert.Equal(amount, flat * 2 + remainder);
    }

    [Fact]
    public void A_frozen_percentage_wins_over_the_group_value()
    {
        Assert.Equal(50m, CommissionMath.ResolveCommissionPct(50m, 8, 20m));
        // Frozen at 0% is a real arrangement and must stay at 0%.
        Assert.Equal(0m, CommissionMath.ResolveCommissionPct(0m, 8, 20m));
        // A row taken before the split was frozen has no snapshot to trust.
        Assert.Equal(20m, CommissionMath.ResolveCommissionPct(0m, 0, 20m));
        Assert.Equal(8, CommissionMath.ResolveExpectedSessions(8, 4));
        Assert.Equal(4, CommissionMath.ResolveExpectedSessions(0, 4));
    }

    // ── Collected means money received, not billed ────────────────────────────

    [Fact]
    public async Task A_partial_payment_counts_its_paid_amount_in_the_period_collected_total()
    {
        using var world = new TestWorld().WithGroup();
        // Billed 1000, paid 400: the student still owes 600.
        await world.TakePaymentAsync(400m, amountDue: 1000m);

        var (totalCount, fullyPaidCount, collectedTotal) =
            await world.Uow.Payments.GetPeriodTotalsAsync(world.BranchId, WindowStart, WindowEnd);

        Assert.Equal(1, totalCount);
        Assert.Equal(0, fullyPaidCount);     // it is not a fully paid row…
        Assert.Equal(400m, collectedTotal);  // …but the 400 is money received
    }

    [Fact]
    public async Task Collected_plus_outstanding_adds_up_to_what_was_billed()
    {
        using var world = new TestWorld().WithGroup();
        await world.TakePaymentAsync(400m, amountDue: 1000m);

        var (_, _, collectedTotal) =
            await world.Uow.Payments.GetPeriodTotalsAsync(world.BranchId, WindowStart, WindowEnd);
        var debt = Assert.Single((await world.Payments.GetDebtsByBranchAsync(world.BranchId)).Data!);

        Assert.Equal(400m, collectedTotal);
        Assert.Equal(600m, debt.Balance);
        Assert.Equal(1000m, collectedTotal + debt.Balance);
    }
}
