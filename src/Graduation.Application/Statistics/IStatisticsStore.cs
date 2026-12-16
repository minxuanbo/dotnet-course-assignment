using Graduation.Application.Authentication;

namespace Graduation.Application.Statistics;

public sealed record UnmatchedStudent(string StudentNo, string DisplayName, string Major);

public sealed record BatchStatistics(short SchoolYear, long TopicCount, long ApplicationCount,
    long ParticipatingCount, long AdmittedCount, IReadOnlyList<UnmatchedStudent> Unmatched)
{
    public decimal? AdmissionRate =>
        ParticipatingCount == 0 ? null : (decimal)AdmittedCount / ParticipatingCount;
}

public sealed record StatisticsPage(short? SchoolYear, IReadOnlyList<short> Years, BatchStatistics? Result);

public interface IStatisticsStore
{
    Task<StatisticsPage> ReadAsync(SessionKey actor, short? schoolYear, CancellationToken cancellationToken);
}

public enum StatisticsFailure { Forbidden, Missing, Invalid, Unavailable }

public sealed class StatisticsException(StatisticsFailure failure) : Exception
{
    public StatisticsFailure Failure { get; } = failure;
}
