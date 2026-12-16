using Graduation.Application.Authentication;
using Graduation.Application.Batches;

namespace Graduation.Application.Results;

public static class ResultModes
{
    public const string Immediate = "Immediate";
    public const string AfterReview = "AfterReview";

    public static bool IsValid(string? value) => value is Immediate or AfterReview;
}

public sealed record ResultReleaseBatch(long Id, short SchoolYear, DateTime ReviewStart, DateTime ReviewEnd,
    BatchWindowState ReviewState, string ResultMode, DateTime? PublishedAt, string? PublishedBy, byte[] Version)
{
    public bool IsPublished => PublishedAt is not null;

    public bool CanPublish => ReviewState == BatchWindowState.Ended
        && ResultMode == ResultModes.AfterReview && !IsPublished;
}

public sealed record ResultReleasePage(short? Year, int Total, IReadOnlyList<ResultReleaseBatch> Batches,
    int Page = 1, int PageSize = 20);

public interface IResultReleaseStore
{
    Task<ResultReleasePage> ReadAsync(SessionKey actor, short? year, long offset, int pageSize,
        CancellationToken cancellationToken);
    Task SetModeAsync(SessionKey actor, long id, byte[] version, string mode, CancellationToken cancellationToken);
    Task PublishAsync(SessionKey actor, long id, byte[] version, CancellationToken cancellationToken);
}

public enum ResultReleaseFailure
{
    Forbidden, Missing, InvalidMode, Stale, TooEarly, NotEligible, Published, Unavailable
}

public sealed class ResultReleaseException(ResultReleaseFailure failure) : Exception
{
    public ResultReleaseFailure Failure { get; } = failure;
}
