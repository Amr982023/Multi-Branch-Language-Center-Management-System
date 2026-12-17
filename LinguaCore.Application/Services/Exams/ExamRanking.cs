namespace LinguaCore.Application.Services.Exams;

/// <summary>
/// The one place a rank is decided.
///
/// Before this existed the module had three ranking rules: sequential numbering on the
/// exam screen, sequential numbering on the group screen, and competition numbering on
/// the branch screen. Two students on the same mark could swap places on a refresh, and
/// the same student could be #1 on one screen and #2 on another.
///
/// The rule now: equal scores share a rank number (1, 1, 3), and the order rows are
/// listed in is fixed by name then id, so the list never shuffles between refreshes.
/// </summary>
public static class ExamRanking
{
    public readonly record struct RankedRow<T>(T Row, int Rank);

    public static IReadOnlyList<RankedRow<T>> Rank<T>(
        IEnumerable<T> rows,
        Func<T, decimal> score,
        Func<T, string> name,
        Func<T, Guid> id)
    {
        var ordered = rows
            .OrderByDescending(score)
            .ThenBy(name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(id)
            .ToList();

        var ranked = new List<RankedRow<T>>(ordered.Count);
        var rank = 0;
        decimal? previous = null;

        for (var i = 0; i < ordered.Count; i++)
        {
            var value = score(ordered[i]);
            if (previous is null || value != previous.Value) rank = i + 1;
            previous = value;
            ranked.Add(new RankedRow<T>(ordered[i], rank));
        }

        return ranked;
    }
}
