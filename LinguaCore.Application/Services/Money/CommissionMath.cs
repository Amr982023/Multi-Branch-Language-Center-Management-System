namespace LinguaCore.Application.Services.Money;

/// <summary>
/// The arithmetic of splitting one payment across the sessions it covers.
///
/// Kept as pure functions so the rounding rules can be tested directly instead of
/// only through a database round trip.
/// </summary>
public static class CommissionMath
{
    /// <summary>
    /// The flat gross amount one session gets. Never the remainder — the final
    /// session of the period absorbs that, so SUM(gross) == AmountPaid exactly.
    /// </summary>
    public static decimal FlatPerSessionGross(decimal amountPaid, int expectedSessions)
    {
        if (expectedSessions <= 0) return 0m;
        return Math.Round(amountPaid / expectedSessions, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// What the last session of the period must carry so the split adds up to the
    /// amount actually collected. Can legitimately be negative when rounding has
    /// already overshot.
    /// </summary>
    public static decimal RemainderGross(decimal amountPaid, decimal alreadyDistributed)
        => amountPaid - alreadyDistributed;

    public static decimal CommissionFor(decimal gross, decimal commissionPct)
        => Math.Round(gross * commissionPct / 100m, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Percentage to use for a payment.
    ///
    /// A payment whose split was frozen (ExpectedSessionsCountAtPayment > 0) uses its own
    /// percentage even when that percentage is zero — a 0% arrangement is a real
    /// arrangement, not a missing value. Only rows taken before the split was frozen fall
    /// back to the group's current rate.
    /// </summary>
    public static decimal ResolveCommissionPct(
        decimal paymentSnapshot, int expectedSessionsAtPayment, decimal groupCurrent)
        => expectedSessionsAtPayment > 0 ? paymentSnapshot : groupCurrent;

    /// <summary>
    /// Session count to use for a payment: the frozen one, falling back to the group period
    /// for payments taken before the split was frozen.
    /// </summary>
    public static int ResolveExpectedSessions(int paymentSnapshot, int groupPeriodCount)
        => paymentSnapshot > 0 ? paymentSnapshot : groupPeriodCount;
}
