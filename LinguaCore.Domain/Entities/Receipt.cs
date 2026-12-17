namespace LinguaCore.Domain.Entities;

/// <summary>
/// One row per actual movement of money for a payment.
///
/// A <see cref="Payment"/> is the billing record (amount due, period, commission
/// split). A Receipt is the cash event: the moment money was collected or handed
/// back. A payment can produce several receipts — the first collection at
/// CreateAsync, then one more every time Settle Balance takes the remaining
/// balance — and a refund produces a negative receipt.
///
/// The closing and the cash drawer both read Receipts instead of Payment.PaymentDate,
/// so a balance collected in March after a February payment shows up in March.
///
/// Amount is signed: positive = money in, negative = money out (refund).
/// </summary>
public class Receipt : BaseEntity
{
    public Guid PaymentId { get; set; }
    public Guid? RefundRecordId { get; set; }

    // Denormalised so branch/date reporting never has to join through Enrollment → Group.
    public Guid BranchId { get; set; }
    public Guid StudentId { get; set; }
    public Guid GroupId { get; set; }
    public Guid PaymentMethodId { get; set; }
    public Guid RecordedBy { get; set; }

    /// <summary>Signed amount: positive is money received, negative is money refunded.</summary>
    public decimal Amount { get; set; }

    /// <summary>The date the money actually moved. This is the income recognition date.</summary>
    public DateTime CollectedAt { get; set; }

    /// <summary>See <see cref="ReceiptKinds"/>.</summary>
    public string Kind { get; set; } = ReceiptKinds.Collection;

    public string? Notes { get; set; }

    // Navigation
    public Payment Payment { get; set; } = null!;
    public PaymentMethod PaymentMethod { get; set; } = null!;
    public Branch Branch { get; set; } = null!;
}

public static class ReceiptKinds
{
    /// <summary>The first collection recorded together with the Payment row.</summary>
    public const string Collection = "COLLECTION";

    /// <summary>An additional collection against an existing payment (Settle Balance).</summary>
    public const string Settle = "SETTLE";

    /// <summary>Money paid back to the student (negative amount).</summary>
    public const string Refund = "REFUND";
}
