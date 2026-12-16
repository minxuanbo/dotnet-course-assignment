using System.Data;
using Graduation.Application.Authentication;
using Graduation.Application.Favorites;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;

namespace Graduation.Infrastructure.Favorites;

public sealed class SqlFavoriteStore(string? configuration) : IFavoriteStore
{
    private readonly string? connectionString = string.IsNullOrWhiteSpace(configuration)
        ? null : GraduationSqlConnection.ForCourseDatabase(configuration).ConnectionString;

    public Task<bool> IsFavoriteAsync(SessionKey actor, long topicId, CancellationToken token) =>
        ExecuteAsync("dbo.FavoriteStatus", actor, async command =>
        {
            command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = topicId;
            return await command.ExecuteScalarAsync(token) is true;
        }, token);

    public Task AddAsync(SessionKey actor, long topicId, CancellationToken token) =>
        ExecuteAsync("dbo.AddFavorite", actor, async command =>
        {
            command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = topicId;
            await command.ExecuteNonQueryAsync(token);
            return true;
        }, token);

    public Task RemoveAsync(SessionKey actor, long topicId, CancellationToken token) =>
        ExecuteAsync("dbo.RemoveFavorite", actor, async command =>
        {
            command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = topicId;
            await command.ExecuteNonQueryAsync(token);
            return true;
        }, token);

    public Task<FavoriteList> MineAsync(SessionKey actor, FavoriteFilter filter, CancellationToken token) =>
        ExecuteAsync("dbo.MyFavorites", actor, async command =>
        {
            command.Parameters.Add("@Q", SqlDbType.NVarChar, 120).Value =
                filter.Search.Length == 0 ? DBNull.Value : filter.Search;
            command.Parameters.Add("@Offset", SqlDbType.BigInt).Value = (long)(filter.Page - 1) * filter.PageSize;
            command.Parameters.Add("@PageSize", SqlDbType.Int).Value = filter.PageSize;
            await using var reader = await command.ExecuteReaderAsync(token);
            await reader.ReadAsync(token);
            var total = reader.GetInt32(0);
            await reader.NextResultAsync(token);
            var rows = new List<FavoriteRow>();
            while (await reader.ReadAsync(token))
                rows.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetInt16(3),
                    reader.GetString(4), reader.GetDateTime(5), reader.GetBoolean(6)));
            return new FavoriteList(filter, total, rows);
        }, token);

    private async Task<T> ExecuteAsync<T>(string procedure, SessionKey actor, Func<SqlCommand, Task<T>> execute,
        CancellationToken token)
    {
        if (connectionString is null)
            throw new FavoriteException(FavoriteFailure.Unavailable);
        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(token);
            await using var command = new SqlCommand(procedure, connection) { CommandType = CommandType.StoredProcedure };
            command.Parameters.Add("@UserId", SqlDbType.BigInt).Value = actor.UserId;
            command.Parameters.Add("@SessionVersion", SqlDbType.Int).Value = actor.Version;
            return await execute(command);
        }
        catch (SqlException error)
        {
            throw new FavoriteException(error.Number switch
            {
                52000 => FavoriteFailure.Forbidden,
                52001 => FavoriteFailure.TopicUnavailable,
                52002 => FavoriteFailure.Invalid,
                _ => FavoriteFailure.Unavailable
            });
        }
    }
}
