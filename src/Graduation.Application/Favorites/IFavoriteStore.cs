using Graduation.Application.Authentication;

namespace Graduation.Application.Favorites;

public sealed record FavoriteFilter(string? Q = null, int Page = 1, int PageSize = 20)
{
    public string Search => Q?.Trim() ?? "";
    public bool IsValid => (Q is null || Q.Length <= 120) && Page > 0 && PageSize is 10 or 20 or 50;
}

public sealed record FavoriteRow(long TopicId, string Title, string Lead, short Year, string Status,
    DateTime CreatedAt, bool Withdrawn);

public sealed record FavoriteList(FavoriteFilter Filter, int Total, IReadOnlyList<FavoriteRow> Rows);

public interface IFavoriteStore
{
    Task<bool> IsFavoriteAsync(SessionKey actor, long topicId, CancellationToken token);
    Task AddAsync(SessionKey actor, long topicId, CancellationToken token);
    Task RemoveAsync(SessionKey actor, long topicId, CancellationToken token);
    Task<FavoriteList> MineAsync(SessionKey actor, FavoriteFilter filter, CancellationToken token);
}

public enum FavoriteFailure { Forbidden, Invalid, TopicUnavailable, Unavailable }

public sealed class FavoriteException(FavoriteFailure failure) : Exception
{
    public FavoriteFailure Failure { get; } = failure;
}
