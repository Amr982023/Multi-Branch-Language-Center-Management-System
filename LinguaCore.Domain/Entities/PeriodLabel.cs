namespace LinguaCore.Domain.Entities;

/// <summary>
/// Lookup entity for period labels (e.g. "Month 1", "Level A1").
/// Replaces the plain string PeriodLabel on Payment and Session.
/// Managed exclusively from the Lookups settings page.
/// </summary>
public class PeriodLabel : BaseEntity
{
    /// <summary>
    /// The 12 fixed, system-defined period labels (First Month ... Twelfth Month).
    /// Same Ids on every branch/device (like Levels), seeded by DatabaseSeeder.
    /// The order of this array IS the display order.
    /// </summary>
    public static readonly (Guid Id, string Name)[] Defaults =
    {
        (Guid.Parse("20000005-0000-0000-0000-000000000001"), "First Month"),
        (Guid.Parse("20000005-0000-0000-0000-000000000002"), "Second Month"),
        (Guid.Parse("20000005-0000-0000-0000-000000000003"), "Third Month"),
        (Guid.Parse("20000005-0000-0000-0000-000000000004"), "Fourth Month"),
        (Guid.Parse("20000005-0000-0000-0000-000000000005"), "Fifth Month"),
        (Guid.Parse("20000005-0000-0000-0000-000000000006"), "Sixth Month"),
        (Guid.Parse("20000005-0000-0000-0000-000000000007"), "Seventh Month"),
        (Guid.Parse("20000005-0000-0000-0000-000000000008"), "Eighth Month"),
        (Guid.Parse("20000005-0000-0000-0000-000000000009"), "Ninth Month"),
        (Guid.Parse("20000005-0000-0000-0000-000000000010"), "Tenth Month"),
        (Guid.Parse("20000005-0000-0000-0000-000000000011"), "Eleventh Month"),
        (Guid.Parse("20000005-0000-0000-0000-000000000012"), "Twelfth Month"),
    };

    public Guid BranchId { get; set; }
    public string Name        { get; set; } = string.Empty;  // e.g. "Month 1", "Level A1"
    public string? Description { get; set; }

    // Navigation (reverse FKs — do NOT load these eagerly in general queries)
    public Branch Branch { get; set; } = null!;
    public ICollection<Payment> Payments  { get; set; } = new List<Payment>();
    public ICollection<Session> Sessions  { get; set; } = new List<Session>();
}
