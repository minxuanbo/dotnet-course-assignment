using Graduation.Application.Authentication;

namespace Graduation.Application.Topics;

public sealed record TopicOptions(IReadOnlyList<(long Id, short Year)> Batches, IReadOnlyList<(long Id, string Name)> Majors);

public sealed record PublishTopic(long BatchId, string Title, string Summary, string Requirements, int Quota, long[] MajorIds);

public sealed record Publication(string Title, string Summary, string Requirements, int Quota,
    short SchoolYear, string Lead, IReadOnlyList<string> Majors);

public sealed record InvitationQuery(long TopicId, bool Candidates, string Search, int Page, int PageSize);

public sealed record InvitationRow(long Id, string Name, string EmployeeNo, string? State, DateTime? SentAt);

public sealed record InvitationList(InvitationQuery Query, string Title, int Total, IReadOnlyList<InvitationRow> Rows);

public interface ITopicStore
{
    Task SendInvitationAsync(SessionKey actor, long topicId, long inviteeId, CancellationToken token);
    Task<InvitationList> InvitationsAsync(SessionKey actor, InvitationQuery query, CancellationToken token);
    Task<TopicOptions> OptionsAsync(SessionKey actor, CancellationToken token);
    Task<long> PublishAsync(SessionKey actor, PublishTopic topic, CancellationToken token);
    Task<Publication> ReadPublicationAsync(SessionKey actor, long id, CancellationToken token);
}

public enum TopicFailure { Forbidden, InvalidBatch, InvalidMajors, InvalidFields, Withdrawn, InviteeUnavailable, Unavailable }

public sealed class TopicException(TopicFailure failure) : Exception
{
    public TopicFailure Failure { get; } = failure;
}
