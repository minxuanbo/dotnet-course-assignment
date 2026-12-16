using Graduation.Application.Authentication;

namespace Graduation.Application.Topics;

public sealed record TopicOptions(IReadOnlyList<(long Id, short Year)> Batches, IReadOnlyList<(long Id, string Name)> Majors);

public sealed record TopicInput(string Title, string Summary, string Requirements, int Quota, long[] MajorIds);

public sealed record EditableTopic(string Title, string Summary, string Requirements, int Quota, short Year,
    string Lead, byte[] Version, IReadOnlyList<(long Id, string Name)> Majors, long[] Selected);

public sealed record Publication(string Title, string Summary, string Requirements, int Quota,
    short SchoolYear, string Lead, IReadOnlyList<string> Majors);

public sealed record InvitationQuery(long TopicId, bool Candidates, string Search, int Page, int PageSize);

public sealed record InvitationRow(long Id, string Name, string EmployeeNo, string? State, DateTime? SentAt,
    byte[]? Version, bool CanRemove);

public sealed record InvitationList(InvitationQuery Query, string Title, int Total, byte[] TopicVersion, IReadOnlyList<InvitationRow> Rows);

public sealed record InboxQuery(string? Q = null, int Page = 1, int PageSize = 20)
{
    public string Search => Q?.Trim() ?? "";
    public bool IsValid => Search.Length <= 120 && Page > 0 && PageSize is 10 or 20 or 50;
}

public sealed record ReceivedInvitation(long Id, string Title, string Inviter, DateTime SentAt, string State,
    DateTime? HandledAt, byte[] Version, string? EndedBy, DateTime? EndedAt, string? EndReason, bool CanLeave);

public sealed record InvitationInbox(InboxQuery Query, int Total, IReadOnlyList<ReceivedInvitation> Rows);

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
    DateTime RegEnd, DateTime ReviewStart, DateTime ReviewEnd, string? Joint, bool Mismatch, string? Restriction,
    byte[]? LeadVersion, DateTime? WithdrawnAt, string? WithdrawnBy, string? WithdrawReason,
    DateTime? ClosedAt, string? ClosedBy, bool IsFavorite = false);


public interface ITopicStore
{
    Task RespondAsync(SessionKey actor, long invitationId, byte[] version, bool accept, CancellationToken token);
    Task LeaveJointAsync(SessionKey actor, long invitationId, byte[] version, CancellationToken token);
    Task TransferLeadAsync(SessionKey actor, long topicId, long invitationId, byte[] invitationVersion, byte[] topicVersion, CancellationToken token);
    Task RemoveJointAsync(SessionKey actor, long invitationId, byte[] version, CancellationToken token);
    Task<InvitationInbox> InboxAsync(SessionKey actor, InboxQuery query, CancellationToken token);
    Task SendInvitationAsync(SessionKey actor, long topicId, long inviteeId, CancellationToken token);
    Task<InvitationList> InvitationsAsync(SessionKey actor, InvitationQuery query, CancellationToken token);
    Task<TopicDetails> DetailsAsync(SessionKey actor, long id, CancellationToken token);
    Task<TopicCatalog> BrowseAsync(SessionKey actor, TopicFilter filter, CancellationToken token);
    Task<EditableTopic> ReadEditAsync(SessionKey actor, long id, CancellationToken token);
    Task<TopicOptions> OptionsAsync(SessionKey actor, CancellationToken token);
    Task CloseAsync(SessionKey actor, long id, byte[] version, CancellationToken token);
    Task WithdrawAsync(SessionKey actor, long id, byte[] version, string reason, CancellationToken token);
    Task EditAsync(SessionKey actor, long id, byte[] version, TopicInput topic, CancellationToken token);
    Task<long> PublishAsync(SessionKey actor, long batchId, TopicInput topic, CancellationToken token);
    Task<Publication> ReadPublicationAsync(SessionKey actor, long id, CancellationToken token);
}

public enum TopicFailure { Forbidden, InvalidBatch, InvalidMajors, InvalidFields, Changed, Withdrawn, InviteeUnavailable, InvitationChanged, LeadTransferChanged, Unavailable }

public sealed class TopicException(TopicFailure failure) : Exception
{
    public TopicFailure Failure { get; } = failure;
}
