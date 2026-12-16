using Graduation.Application.Authentication;

namespace Graduation.Application.Topics;

public sealed record TopicOptions(IReadOnlyList<(long Id, short Year)> Batches, IReadOnlyList<(long Id, string Name)> Majors);

public sealed record PublishTopic(long BatchId, string Title, string Summary, string Requirements, int Quota, long[] MajorIds);

public sealed record Publication(string Title, string Summary, string Requirements, int Quota,
    short SchoolYear, string Lead, IReadOnlyList<string> Majors);

public interface ITopicStore
{
    Task<TopicOptions> OptionsAsync(SessionKey actor, CancellationToken token);
    Task<long> PublishAsync(SessionKey actor, PublishTopic topic, CancellationToken token);
    Task<Publication> ReadPublicationAsync(SessionKey actor, long id, CancellationToken token);
}

public enum TopicFailure { Forbidden, InvalidBatch, InvalidMajors, InvalidFields, Unavailable }

public sealed class TopicException(TopicFailure failure) : Exception
{
    public TopicFailure Failure { get; } = failure;
}
