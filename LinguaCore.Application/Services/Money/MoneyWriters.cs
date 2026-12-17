using LinguaCore.Domain.Entities;
using LinguaCore.Domain.Interfaces;

namespace LinguaCore.Application.Services.Money;

/// <summary>
/// Writes the two money rows that every financial action must leave behind:
/// a Receipt (money actually moved, on a real date) and, when commission has to be
/// corrected, a reversing CommissionLedger row.
///
/// Both live here rather than in one service because payments, settlements, refunds and
/// session cancellations all need them, and a second copy of the arithmetic is how the
/// two sides drift apart.
/// </summary>
public static class ReceiptWriter
{
    /// <summary>
    /// Records one movement of money. Amount is signed: positive for money in,
    /// negative for money paid back.
    /// </summary>
    public static async Task<Receipt> RecordAsync(
        IUnitOfWork uow,
        Payment payment,
        decimal amount,
        DateTime collectedAt,
        string kind,
        Guid recordedBy,
        Guid? refundRecordId = null,
        string? notes = null,
        Guid? paymentMethodId = null)
    {
        var enrollment = payment.Enrollment
            ?? throw new InvalidOperationException("Receipt needs the payment's enrollment loaded.");

        var receipt = new Receipt
        {
            PaymentId = payment.Id,
            RefundRecordId = refundRecordId,
            BranchId = enrollment.Group?.BranchId ?? Guid.Empty,
            StudentId = enrollment.StudentId,
            GroupId = enrollment.GroupId,
            // A refund can be paid back through a different method than it arrived
            // on, and the drawer's per-method split has to show where the money
            // actually moved.
            PaymentMethodId = paymentMethodId ?? payment.PaymentMethodId,
            RecordedBy = recordedBy == Guid.Empty ? payment.RecordedBy : recordedBy,
            Amount = amount,
            CollectedAt = AsUtc(collectedAt),
            Kind = kind,
            Notes = notes,
        };

        await uow.Repository<Receipt>().AddAsync(receipt);
        return receipt;
    }

    internal static DateTime AsUtc(DateTime d)
        => d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);
}

/// <summary>
/// The one date income and commission are recognised on.
///
/// Money is recognised on the date it was collected. Commission on that money is
/// recognised on the same date, so a closing's income total and its commission total
/// describe the same money over the same window.
///
/// The exception is money whose collection date already sits inside a confirmed or paid
/// closing: that closing is frozen, so the commission can only be recognised now,
/// in the closing that is still open. The row is still flagged as cross-period, exactly
/// as it was before.
/// </summary>
public static class RecognitionDateResolver
{
    public static async Task<DateTime> ResolveAsync(IUnitOfWork uow, Guid branchId, DateTime preferred)
    {
        var date = ReceiptWriter.AsUtc(preferred);

        var covering = await uow.GenericClosings.FindAsync(c =>
            c.BranchId == branchId &&
            c.Status != "DRAFT" &&
            c.PeriodStart <= date &&
            c.PeriodEnd >= date);

        return covering.Any() ? DateTime.UtcNow : date;
    }
}

/// <summary>
/// The adjustment path: corrections are new ledger rows, never edits to existing ones.
///
/// Before this existed the only way to fix commission was to block it — a refund set
/// IsCommissionDistributionBlocked and left already-booked commission in place, and a
/// session could not be cancelled at all once it had ledger rows. Now the original rows
/// stay exactly as they were booked and a reversing row records the correction, with a
/// reason, so the audit trail reads in order.
/// </summary>
public static class CommissionAdjustmentWriter
{
    public const string ReasonRefund = "REFUND";
    public const string ReasonSessionCancelled = "SESSION_CANCELLED";
    public const string ReasonManual = "MANUAL";

    /// <summary>
    /// Posts a reversing row for <paramref name="grossToReverse"/> of already-distributed gross.
    /// Pass a negative value to add commission back.
    /// </summary>
    public static async Task<CommissionLedger> ReverseAsync(
        IUnitOfWork uow,
        Payment payment,
        decimal grossToReverse,
        string reason,
        Guid recordedBy,
        Guid? sessionId = null,
        Guid? instructorId = null,
        DateTime? recognizedAt = null)
    {
        var enrollment = payment.Enrollment
            ?? throw new InvalidOperationException("Adjustment needs the payment's enrollment loaded.");

        var pct = CommissionMath.ResolveCommissionPct(
            payment.CommissionPct,
            payment.ExpectedSessionsCountAtPayment,
            enrollment.Group?.InstructorCommissionPct ?? 0m);

        var gross = -grossToReverse;
        var commission = -CommissionMath.CommissionFor(grossToReverse, pct);

        var resolvedInstructor = instructorId
            ?? (sessionId.HasValue
                ? (await uow.Sessions.FindAsync(s => s.Id == sessionId.Value))
                    .Select(s => s.InstructorId).FirstOrDefault()
                : Guid.Empty);

        if (resolvedInstructor == Guid.Empty)
            resolvedInstructor = enrollment.Group?.InstructorId ?? Guid.Empty;

        var branchId = enrollment.Group?.BranchId ?? Guid.Empty;
        var recognition = recognizedAt.HasValue
            ? ReceiptWriter.AsUtc(recognizedAt.Value)
            : await RecognitionDateResolver.ResolveAsync(uow, branchId, payment.PaymentDate);

        var row = new CommissionLedger
        {
            PaymentId = payment.Id,
            SessionId = sessionId,
            InstructorId = resolvedInstructor,
            GroupId = enrollment.GroupId,
            CommissionPct = pct,
            GrossPayment = gross,
            CommissionAmount = commission,
            CentreAmount = gross - commission,
            PeriodLabel = payment.PeriodLabel?.Name ?? string.Empty,
            IsAdjustment = true,
            AdjustmentReason = reason,
            RecognizedAt = recognition,
        };

        await uow.CommissionLedgers.AddAsync(row);
        return row;
    }

    /// <summary>
    /// Reverses everything booked against one session, once. Returns 0 when the session
    /// has nothing booked or has already been reversed.
    /// </summary>
    public static async Task<decimal> ReverseSessionAsync(
        IUnitOfWork uow,
        Payment payment,
        Session session,
        string reason,
        Guid recordedBy)
    {
        var rows = (await uow.CommissionLedgers.FindAsync(l => l.SessionId == session.Id))
            .ToList();

        var booked = rows.Where(l => !l.IsAdjustment).Sum(l => l.GrossPayment);
        if (booked == 0m) return 0m;

        var alreadyReversed = rows.Where(l => l.IsAdjustment).Sum(l => l.GrossPayment);
        var outstanding = booked + alreadyReversed;
        if (outstanding == 0m) return 0m;

        await ReverseAsync(uow, payment, outstanding, reason, recordedBy,
            sessionId: session.Id, instructorId: session.InstructorId);

        return outstanding;
    }
}
