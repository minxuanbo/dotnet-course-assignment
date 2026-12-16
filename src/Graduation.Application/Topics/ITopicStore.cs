using Graduation.Application.Authentication;

namespace Graduation.Application.Topics;

public sealed record TopicOptions(IReadOnlyList<(long Id, short Year)> Batches, IReadOnlyList<(long Id, string Name)> Majors);

public sealed record PublishTopic(long BatchId, string Title, string Summary, string Requirements, int Quota, long[] MajorIds);

public sealed record Publication(string Title, string Summary, string Requirements, int Quota,
    short SchoolYear, string Lead, IReadOnlyList<string> Majors);

public sealed record InvitationQuery(long TopicId, bool Candidates, string Search, int Page, int PageSize);

public sealed record InvitationRow(long Id, string Name, string EmployeeNo, string? State, DateTime? SentAt);

public sealed record InvitationList(InvitationQuery Query, string Title, int Total, IReadOnlyList<InvitationRow> Rows);

public sealed record InboxQuery(string Search, int Page, int PageSize);

public sealed record ReceivedInvitation(long Id, string Title, string Inviter, DateTime SentAt, string State,
    DateTime? HandledAt, byte[] Version);

public sealed record InvitationInbox(InboxQuery Query, int Total, IReadOnlyList<ReceivedInvitation> Rows);

public interface ITopicStore
{
    Task RespondAsync(SessionKey actor, long invitationId, byte[] version, bool accept, CancellationToken token);
    Task<InvitationInbox> InboxAsync(SessionKey actor, InboxQuery query, CancellationToken token);
    Task SendInvitationAsync(SessionKey actor, long topicId, long inviteeId, CancellationToken token);
    Task<InvitationList> InvitationsAsync(SessionKey actor, InvitationQuery query, CancellationToken token);
    Task<TopicOptions> OptionsAsync(SessionKey actor, CancellationToken token);
    Task<long> PublishAsync(SessionKey actor, PublishTopic topic, CancellationToken token);
    Task<Publication> ReadPublicationAsync(SessionKey actor, long id, CancellationToken token);
}

public enum TopicFailure { Forbidden, InvalidBatch, InvalidMajors, InvalidFields, Withdrawn, InviteeUnavailable, InvitationChanged, Unavailable }

public sealed class TopicException(TopicFailure failure) : Exception
{
    public TopicFailure Failure { get; } = failure;
}
