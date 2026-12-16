using Graduation.Application.Authentication;

namespace Graduation.Application.Audit;

public sealed record AuditLogFilter(string? Operator = null, DateTime? From = null, DateTime? To = null,
    string? Action = null, string? Object = null, int Page = 1, int PageSize = 20)
{
    private static readonly DateTime MinimumTime = new(1, 1, 1, 8, 0, 0);

    public bool IsValid => Operator?.Length is not > 80 && Action?.Length is not > 32
        && Object?.Length is not > 80 && Page > 0 && PageSize is 10 or 20 or 50
        && (From is null || From >= MinimumTime) && (To is null || To >= MinimumTime)
        && (From is null || To is null || From <= To);
}

public sealed record AuditLogRow(DateTime OccurredAt, string OperatorLogin, string OperatorName,
    string Action, string ObjectType, long ObjectId);

public sealed record AuditLogPage(AuditLogFilter Filter, int Total, List<AuditLogRow> Rows);

public interface IAuditLogStore
{
    Task<AuditLogPage> ListAsync(SessionKey actor, AuditLogFilter filter, CancellationToken token);
}

public enum AuditLogFailure { Forbidden, Invalid, Unavailable }

public sealed class AuditLogException(AuditLogFailure failure) : Exception
{
    public AuditLogFailure Failure { get; } = failure;
}
