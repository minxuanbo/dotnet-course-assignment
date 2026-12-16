using Graduation.Application.Authentication;

namespace Graduation.Application.Applications;

public sealed record ApplicationFilter(short? Year = null, string? State = null, string? Q = null,
    int Page = 1, int PageSize = 20);

public sealed record BatchAllowance(short Year, int Pending, int Maximum, bool Open, bool Admitted)
{
    public int Remaining => !Open || Admitted ? 0 : Maximum - Pending;
}

public sealed record MyApplication(short Year, string Title, string Statement, string State,
    DateTime SubmittedAt, DateTime? HandledAt, string? Reason, long Id, byte[] Version);

public sealed record ApplicationList(ApplicationFilter Filter, List<BatchAllowance> Batches,
    int Total, List<MyApplication> Rows)
{
    public static readonly IReadOnlyDictionary<string, string> States = new Dictionary<string, string>
    {
        ["Pending"] = "待审核", ["Approved"] = "已通过", ["Rejected"] = "不通过",
        ["Withdrawn"] = "已撤回", ["Invalidated"] = "失效", ["Exited"] = "已退出"
    };
}

public interface IApplicationStore
{
    Task SubmitAsync(SessionKey actor, long topicId, string statement, CancellationToken token);
    Task WithdrawAsync(SessionKey actor, long applicationId, byte[] version, CancellationToken token);
    Task<ApplicationList> MineAsync(SessionKey actor, ApplicationFilter filter, CancellationToken token);
}

public enum ApplicationFailure { Forbidden, Invalid, Topic, Closed, Admitted, Duplicate, Limit, Full, Changed, Unavailable }

public sealed class RegistrationException(ApplicationFailure failure) : Exception
{
    public ApplicationFailure Failure { get; } = failure;
}
