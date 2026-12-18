using LinguaCore.Domain.Entities;
using LinguaCore.Domain.Interfaces;

namespace LinguaCore.Application.Services.Money;

/// <summary>
/// The one rule for when a period's money becomes late.
///
/// It counts from the later of the period's first non-cancelled session and the
/// student's enrolment date - a student who joined mid-period cannot be late before he
/// joined - plus the configured grace days. When the period already has an invoice, the
/// invoice's own due date is the starting point instead.
///
/// The debts list and the attendance screen both call this, so a row can never be red on
/// one screen and amber on the other.
/// </summary>
public static class PeriodDueDate
{
    public const string GraceDaysSettingKey = "payment.overdue_days";
    public const int DefaultGraceDays = 30;

    public static int ResolveGraceDays(string? configured)
        => int.TryParse(configured, out var days) && days >= 0 ? days : DefaultGraceDays;

    /// <summary>
    /// Reads the grace days once per request. One small lookup, no per-student query.
    /// </summary>
    public static async Task<int> ReadGraceDaysAsync(IUnitOfWork uow)
    {
        var setting = await uow.Repository<AppSetting>()
            .FirstOrDefaultAsync(s => s.Key == GraceDaysSettingKey);
        return ResolveGraceDays(setting?.Value);
    }

    /// <summary>
    /// The date the money is due, before any grace: the invoice's own due date when the
    /// period has one, otherwise the later of the period's first session and the
    /// student's enrolment. Null when the period has nothing to count from.
    /// </summary>
    public static DateTime? Base(
        DateTime? invoiceDueDate, DateTime? firstSessionDate, DateTime enrollDate)
    {
        if (invoiceDueDate.HasValue && invoiceDueDate.Value != default)
            return invoiceDueDate;

        if (!firstSessionDate.HasValue) return null;

        return enrollDate > firstSessionDate.Value ? enrollDate : firstSessionDate.Value;
    }

    /// <summary>
    /// The date the money becomes late: the base date plus the grace days. This is the
    /// one both screens compare against, so neither can call a student late on its own.
    /// </summary>
    public static DateTime? LateAfter(
        DateTime? invoiceDueDate, DateTime? firstSessionDate, DateTime enrollDate, int graceDays)
        => Base(invoiceDueDate, firstSessionDate, enrollDate)?.AddDays(graceDays);
}
