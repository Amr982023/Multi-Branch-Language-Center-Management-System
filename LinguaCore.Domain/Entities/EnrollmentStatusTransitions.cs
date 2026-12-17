namespace LinguaCore.Domain.Entities;

/// <summary>
/// The only legal moves for an enrollment's status.
///
/// Before this existed, UpdateStatusAsync wrote whatever EnrollStatusId the caller
/// sent, so an EXITED_REFUNDED enrollment could be flipped back to ACTIVE (and start
/// counting as an expected payer again) with no money and no refund trail behind it.
///
/// Terminal states stay terminal. Re-enrolling a dropped student is allowed because
/// that is a real front-desk action; re-enrolling a refunded one is not — a new
/// enrollment is the correct record for that.
/// </summary>
public static class EnrollmentStatusTransitions
{
    public const string Pending = "PENDING";
    public const string Active = "ACTIVE";
    public const string Partial = "PARTIAL";
    public const string Suspended = "SUSPENDED";
    public const string Overdue = "OVERDUE";
    public const string Completed = "COMPLETED";
    public const string Dropped = "DROPPED";
    public const string ExitedRefunded = "EXITED_REFUNDED";
    public const string Cancelled = "CANCELLED";

    private static readonly Dictionary<string, string[]> _allowed =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [Pending] = [Active, Partial, Suspended, Cancelled, Dropped],
            [Active] = [Suspended, Overdue, Partial, Completed, Dropped, ExitedRefunded, Cancelled],
            [Partial] = [Active, Suspended, Overdue, Completed, Dropped, ExitedRefunded, Cancelled],
            [Suspended] = [Active, Partial, Overdue, Completed, Dropped, ExitedRefunded, Cancelled],
            [Overdue] = [Active, Partial, Suspended, Completed, Dropped, ExitedRefunded, Cancelled],
            [Completed] = [],
            [Dropped] = [Active, Pending],
            [ExitedRefunded] = [],
            [Cancelled] = [],
        };

    /// <summary>True when moving an enrollment from <paramref name="from"/> to <paramref name="to"/> is allowed.</summary>
    public static bool IsAllowed(string? from, string? to)
    {
        if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to)) return false;

        // Writing the same status back is a no-op edit (e.g. notes), never a transition.
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return true;

        return _allowed.TryGetValue(from, out var targets) &&
               targets.Contains(to, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The statuses <paramref name="from"/> may move to, for error messages and the UI.</summary>
    public static IReadOnlyList<string> AllowedFrom(string? from)
        => from is not null && _allowed.TryGetValue(from, out var targets)
            ? targets
            : Array.Empty<string>();
}
