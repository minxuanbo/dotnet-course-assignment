using Graduation.Application.Authentication;

namespace Graduation.Application.Applications;

public sealed record ApplicationFilter(short? Year = null, string? State = null, string? Q = null,
    int Page = 1, int PageSize = 20)
{
    public bool IsValid => Year is not (< 1 or > 9998) && Q?.Length is not > 120
        && (State is null || ApplicationList.States.ContainsKey(State))
        && Page > 0 && PageSize is 10 or 20 or 50;
}

public sealed record BatchAllowance(short Year, int Pending, int Maximum, bool Open,
    bool ReapplyBlocked, bool ResultPending)
{
    public int Remaining => !Open || ReapplyBlocked ? 0 : Maximum - Pending;
}

public sealed record MyResult(string State, string? Title, string? Lead, string? Joint);

public sealed record MyApplication(short Year, string Title, string Statement, string State,
    DateTime SubmittedAt, DateTime? HandledAt, string? Reason, long Id, byte[] Version, bool HasPdf);

public sealed record ApplicationList(ApplicationFilter Filter, List<BatchAllowance> Batches,
    int Total, List<MyApplication> Rows)
{
    public static readonly IReadOnlyDictionary<string, string> States = new Dictionary<string, string>
    {
        ["Pending"] = "待审核", ["Approved"] = "已通过", ["Rejected"] = "不通过",
        ["Withdrawn"] = "已撤回", ["Invalidated"] = "失效", ["Exited"] = "已退出",
        ["Unpublished"] = "结果尚未公布", ["Corrected"] = "已更正"
    };
}

public sealed record RosterRow(long Id, byte[] Version, string StudentNo, string Name, string Major,
    string Statement, string State, DateTime SubmittedAt, string? Reviewer, DateTime? ReviewedAt,
    string? RejectReason, DateTime? WithdrawnAt, DateTime? ClosedAt, string? CloseReason,
    string? ExitTeacher, DateTime? ExitedAt, string? ExitReason, bool IsSelf, bool HasPdf,
    string? CorrectionAdmin, DateTime? CorrectedAt, string? CorrectionReason);

public sealed record Roster(long TopicId, ApplicationFilter Filter, string Title, int Quota, int Approved,
    string TopicState, int ReviewState, int Total, List<RosterRow> Rows)
{
    public bool CanReview => TopicState == "Published" && ReviewState == 2;
}

public sealed record AdmissionCorrectionFilter(string? Status = "Current", string? Q = null,
    int Page = 1, int PageSize = 20)
{
    public static readonly IReadOnlyDictionary<string, string> Statuses = new Dictionary<string, string>
    {
        ["Current"] = "当前有效录取", ["Corrected"] = "已更正记录", ["All"] = "全部"
    };

    public bool IsValid => Status is not null && Statuses.ContainsKey(Status)
        && Q?.Length is not > 120 && Page > 0 && PageSize is 10 or 20 or 50;
}

public sealed record AdmissionCorrectionRow(long Id, byte[] Version, string State, short Year,
    string TopicTitle, string StudentNo, string StudentName, string Major, string? Reviewer,
    DateTime? ReviewedAt, DateTime ApprovedAt, string? CorrectedBy, DateTime? CorrectedAt, string? CorrectionReason);

public sealed record AdmissionCorrectionList(AdmissionCorrectionFilter Filter, int Total,
    List<AdmissionCorrectionRow> Rows);

public sealed record AdviseeFilter(short? Year = null, long? TopicId = null, bool? IsLead = null,
    string? Q = null, int Page = 1, int PageSize = 20)
{
    public bool IsValid => Year is not (< 1 or > 9998) && Q?.Length is not > 120
        && Page > 0 && PageSize is 10 or 20 or 50;
}

public sealed record AdviseeTopic(long Id, string Title, short Year);

public sealed record AdviseeRow(short Year, string Title, bool IsLead, string StudentNo, string Name,
    string Major, DateTime ApprovedAt);

public sealed record AdviseeList(AdviseeFilter Filter, List<AdviseeTopic> Topics, int Total, List<AdviseeRow> Rows);

public sealed record ExitHistoryFilter(
    string? Topic = null, string? Handler = null, DateTime? From = null, DateTime? To = null,
    int Page = 1, int PageSize = 20)
{
    private static readonly DateTime BeijingMinimum = new(1, 1, 1, 8, 0, 0);

    public bool IsValid => Topic?.Length is not > 120 && Handler?.Length is not > 80
        && Page > 0 && PageSize is 10 or 20 or 50
        && (From is null || From >= BeijingMinimum)
        && (To is null || To >= BeijingMinimum)
        && (From is null || To is null || From <= To);
}

public sealed record ExitHistoryRow(long ApplicationId, string StudentNo, string StudentName,
    string TopicTitle, string HandlerName, string HandlerNo, DateTime ExitedAt, string Reason,
    DateTime ApprovedAt);

public sealed record ExitHistory(ExitHistoryFilter Filter, int Total, List<ExitHistoryRow> Rows);

public interface IApplicationStore
{
    Task RecordExitAsync(SessionKey actor, long topicId, long applicationId, byte[] version, bool confirmed, string reason,
        CancellationToken token);
    Task ApproveAsync(SessionKey actor, long topicId, long applicationId, byte[] version, CancellationToken token);
    Task RejectAsync(SessionKey actor, long topicId, long applicationId, byte[] version, string? reason, CancellationToken token);
    Task<Roster> RosterAsync(SessionKey actor, long topicId, ApplicationFilter filter, CancellationToken token);
    Task SubmitAsync(SessionKey actor, long topicId, string statement, Guid? pdfKey, CancellationToken token);
    Task<Guid?> EditStatementAsync(SessionKey actor, long applicationId, byte[] version, string statement,
        Guid? pdfKey, CancellationToken token);
    Task<Guid?> PdfKeyAsync(SessionKey actor, long applicationId, CancellationToken token);
    Task WithdrawAsync(SessionKey actor, long applicationId, byte[] version, CancellationToken token);
    Task<MyResult?> ResultAsync(SessionKey actor, CancellationToken token);
    Task<AdviseeList> AdviseesAsync(SessionKey actor, AdviseeFilter filter, CancellationToken token);
    Task<ExitHistory> ExitHistoryAsync(SessionKey actor, ExitHistoryFilter filter, CancellationToken token);
    Task<ApplicationList> MineAsync(SessionKey actor, ApplicationFilter filter, CancellationToken token);
    Task<AdmissionCorrectionList> AdmissionCorrectionsAsync(SessionKey actor, AdmissionCorrectionFilter filter,
        CancellationToken token);
    Task CorrectAdmissionAsync(SessionKey actor, long applicationId, byte[] version, bool confirmed, string reason,
        CancellationToken token);
}

public enum ApplicationFailure { Forbidden, Invalid, Topic, Closed, Admitted, Duplicate, Limit, Full, Changed, ReviewClosed, Unpublished, Unavailable, TopicClosed }

public sealed class RegistrationException(ApplicationFailure failure) : Exception
{
    public ApplicationFailure Failure { get; } = failure;
}
