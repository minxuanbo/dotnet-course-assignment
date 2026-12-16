using Graduation.Application.Authentication;

namespace Graduation.Application.Batches;

public enum BatchWindowState { Closed, NotStarted, Active, Ended }

public sealed record BatchSettings(short SchoolYear, DateTime RegStart, DateTime RegEnd,
    DateTime ReviewStart, DateTime ReviewEnd, int WishLimit, bool ConfirmZero);

public sealed record Batch(long Id, BatchSettings Settings, bool RegistrationEnabled, byte[] Version,
    BatchWindowState RegistrationState, BatchWindowState ReviewState);

public sealed record BatchPage(int Total, IReadOnlyList<Batch> Batches, short? ConflictYear = null);

public interface IBatchStore
{
    Task<BatchPage> ReadAsync(SessionKey actor, long? id, short? schoolYear, long offset, int pageSize,
        CancellationToken cancellationToken);
    Task<int> SaveAsync(SessionKey actor, long? id, byte[]? version, BatchSettings settings, CancellationToken cancellationToken);
    Task SetRegistrationAsync(SessionKey actor, long id, byte[] version, bool open, CancellationToken cancellationToken);
    Task DeleteAsync(SessionKey actor, long id, byte[] version, CancellationToken cancellationToken);
}

public enum BatchFailure { Forbidden, Missing, Stale, Invalid, DuplicateYear, ReviewOrder, NotClosed, InUse, Unavailable }

public sealed class BatchException(BatchFailure failure) : Exception
{
    public BatchFailure Failure { get; } = failure;
}
