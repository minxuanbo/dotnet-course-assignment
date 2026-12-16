using Graduation.Application.Authentication;

namespace Graduation.Application.Topics;

public sealed record TopicOptions(IReadOnlyList<(long Id, short Year)> Batches, IReadOnlyList<(long Id, string Name)> Majors);

public sealed record PublishTopic(long BatchId, string Title, string Summary, string Requirements, int Quota, long[] MajorIds);

public sealed record Publication(string Title, string Summary, string Requirements, int Quota,
    short SchoolYear, string Lead, IReadOnlyList<string> Majors);

public sealed record TopicFilter(short? Year = null, long? MajorId = null, long? TeacherId = null,
    string? Q = null, string? Status = null, int Page = 1, int PageSize = 20);

public sealed record TopicRow(long Id, string Title, string Lead, string Majors, int Registered,
    int Approved, int Quota, string Status, short Year)
{
    public int Remaining => Quota - Approved;
}

public sealed record TopicCatalog(TopicFilter Filter, List<short> Years, List<(long Id, string Name)> Majors,
    List<(long Id, string Name)> Teachers, List<string> Statuses, int Total, List<TopicRow> Rows);

public sealed record TopicDetails(TopicRow Topic, string Summary, string Requirements, DateTime RegStart,
    DateTime RegEnd, DateTime ReviewStart, DateTime ReviewEnd, string? Joint, bool Mismatch, string? Restriction);

public interface ITopicStore
{
    Task<TopicDetails> DetailsAsync(SessionKey actor, long id, CancellationToken token);
    Task<TopicCatalog> BrowseAsync(SessionKey actor, TopicFilter filter, CancellationToken token);
    Task<TopicOptions> OptionsAsync(SessionKey actor, CancellationToken token);
    Task<long> PublishAsync(SessionKey actor, PublishTopic topic, CancellationToken token);
    Task<Publication> ReadPublicationAsync(SessionKey actor, long id, CancellationToken token);
}

public enum TopicFailure { Forbidden, InvalidBatch, InvalidMajors, InvalidFields, Unavailable }

public sealed class TopicException(TopicFailure failure) : Exception
{
    public TopicFailure Failure { get; } = failure;
}
