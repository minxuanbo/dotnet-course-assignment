using System.Data;
using Graduation.Application.Authentication;
using Graduation.Application.Batches;
using Graduation.Application.Results;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;

namespace Graduation.Infrastructure.Results;

public sealed class SqlResultReleaseStore(string? sql) : IResultReleaseStore
{
    private readonly string? connectionString = string.IsNullOrWhiteSpace(sql)
        ? null : GraduationSqlConnection.ForCourseDatabase(sql).ConnectionString;

    public Task<ResultReleasePage> ReadAsync(SessionKey actor, short? year, long offset, int pageSize, CancellationToken token) =>
        ExecuteAsync("dbo.ResultReleaseRead", actor, async command =>
        {
            command.Parameters.Add("@SchoolYear", SqlDbType.SmallInt).Value = (object?)year ?? DBNull.Value;
            command.Parameters.Add("@Offset", SqlDbType.BigInt).Value = offset;
            command.Parameters.Add("@PageSize", SqlDbType.Int).Value = pageSize;
            await using var reader = await command.ExecuteReaderAsync(token);
            await reader.ReadAsync(token);
            var total = reader.GetInt32(0);
            await reader.NextResultAsync(token);
            var rows = new List<ResultReleaseBatch>();
            while (await reader.ReadAsync(token))
                rows.Add(new(reader.GetInt64(0), reader.GetInt16(1), reader.GetDateTime(2), reader.GetDateTime(3),
                    (BatchWindowState)reader.GetInt32(4), reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetDateTime(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7), reader.GetFieldValue<byte[]>(8)));
            return new ResultReleasePage(year, total, rows);
        }, token);

    public Task SetModeAsync(SessionKey actor, long id, byte[] version, string mode, CancellationToken token) =>
        WriteAsync("dbo.ResultReleaseSetMode", actor, id, version, command =>
            command.Parameters.Add("@ResultMode", SqlDbType.VarChar, 16).Value = mode, token);

    public Task PublishAsync(SessionKey actor, long id, byte[] version, CancellationToken token) =>
        WriteAsync("dbo.ResultReleasePublish", actor, id, version, _ => { }, token);

    private Task WriteAsync(string procedure, SessionKey actor, long id, byte[] version, Action<SqlCommand> bind, CancellationToken token) =>
        ExecuteAsync(procedure, actor, async command =>
        {
            command.Parameters.Add("@BatchId", SqlDbType.BigInt).Value = id;
            command.Parameters.Add("@Version", SqlDbType.Binary, 8).Value = version;
            bind(command);
            await command.ExecuteNonQueryAsync(token);
            return true;
        }, token);

    private async Task<T> ExecuteAsync<T>(string procedure, SessionKey actor, Func<SqlCommand, Task<T>> execute, CancellationToken token)
    {
        if (connectionString is null) throw new ResultReleaseException(ResultReleaseFailure.Unavailable);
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
            throw new ResultReleaseException(error.Number switch
            {
                52440 => ResultReleaseFailure.Forbidden,
                52441 => ResultReleaseFailure.Missing,
                52442 => ResultReleaseFailure.Stale,
                52443 => ResultReleaseFailure.InvalidMode,
                52444 => ResultReleaseFailure.TooEarly,
                52445 => ResultReleaseFailure.NotEligible,
                52446 => ResultReleaseFailure.Published,
                _ => ResultReleaseFailure.Unavailable
            });
        }
    }
}
