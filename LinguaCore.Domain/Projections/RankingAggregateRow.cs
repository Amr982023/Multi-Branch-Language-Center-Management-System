namespace LinguaCore.Domain.Projections;

/// <summary>
/// One row per student for the branch-wide ranking. Every number is a percentage of
/// the paper's own total, so a quiz out of 20 and a final out of 100 compare fairly.
/// </summary>
public record RankingAggregateRow(
    Guid StudentId,
    string StudentName,
    decimal AveragePercent,
    decimal BestPercent,
    int ExamsCount,
    int Attempts,
    bool Passed);
