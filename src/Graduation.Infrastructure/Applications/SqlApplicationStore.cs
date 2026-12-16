using System.Data;
using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;

namespace Graduation.Infrastructure.Applications;

public sealed class SqlApplicationStore(string? configuration) : IApplicationStore
{
    public Task SubmitAsync(SessionKey actor, long topicId, string statement, CancellationToken token) =>
        ExecuteAsync("dbo.SubmitApplication", actor, command =>
        {
            command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = topicId;
            command.Parameters.Add("@Statement", SqlDbType.NVarChar, -1).Value = statement;
            return command.ExecuteNonQueryAsync(token);
        }, token);

    public Task WithdrawAsync(SessionKey actor, long applicationId, byte[] version, CancellationToken token) =>
        ExecuteAsync("dbo.WithdrawApplication", actor, command =>
        {
            command.Parameters.Add("@ApplicationId", SqlDbType.BigInt).Value = applicationId;
            command.Parameters.Add("@Version", SqlDbType.Binary, 8).Value = version;
            return command.ExecuteNonQueryAsync(token);
        }, token);

    public Task<ApplicationList> MineAsync(SessionKey actor, ApplicationFilter filter, CancellationToken token) =>
        ExecuteAsync<ApplicationList>("dbo.MyApplications", actor, async command =>
        {
            command.Parameters.Add("@Year", SqlDbType.SmallInt).Value = (object?)filter.Year ?? DBNull.Value;
            command.Parameters.Add("@State", SqlDbType.VarChar, 16).Value = (object?)filter.State ?? DBNull.Value;
            command.Parameters.Add("@Q", SqlDbType.NVarChar, 120).Value = (object?)filter.Q?.Trim() ?? DBNull.Value;
            command.Parameters.Add("@Offset", SqlDbType.BigInt).Value = (long)(filter.Page - 1) * filter.PageSize;
            command.Parameters.Add("@PageSize", SqlDbType.Int).Value = filter.PageSize;
            using var reader = await command.ExecuteReaderAsync(token);
            var batches = new List<BatchAllowance>();
            while (await reader.ReadAsync(token))
                batches.Add(new(reader.GetInt16(0), reader.GetInt32(1), reader.GetInt32(2),
                    reader.GetInt32(3) == 2, reader.GetBoolean(4)));
            await reader.NextResultAsync(token);
            await reader.ReadAsync(token);
            var total = reader.GetInt32(0);
            await reader.NextResultAsync(token);
            var rows = new List<MyApplication>();
            while (await reader.ReadAsync(token))
                rows.Add(new(reader.GetInt16(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                    reader.GetDateTime(4), reader.IsDBNull(5) ? null : reader.GetDateTime(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetInt64(7), (byte[])reader[8]));
            return new(filter, batches, total, rows);
        }, token);

    private async Task<T> ExecuteAsync<T>(string procedure, SessionKey actor, Func<SqlCommand, Task<T>> execute,
        CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(configuration))
            throw new RegistrationException(ApplicationFailure.Unavailable);
        try
        {
            using var connection = new SqlConnection(GraduationSqlConnection.ForCourseDatabase(configuration).ConnectionString);
            await connection.OpenAsync(token);
            using var command = new SqlCommand(procedure, connection) { CommandType = CommandType.StoredProcedure };
            command.Parameters.Add("@UserId", SqlDbType.BigInt).Value = actor.UserId;
            command.Parameters.Add("@SessionVersion", SqlDbType.Int).Value = actor.Version;
            return await execute(command);
        }
        catch (SqlException e)
        {
            throw new RegistrationException(e.Number switch
            {
                51500 => ApplicationFailure.Forbidden,
                51501 => ApplicationFailure.Invalid,
                51502 => ApplicationFailure.Topic,
                51503 => ApplicationFailure.Closed,
                51504 => ApplicationFailure.Admitted,
                51505 or 2601 or 2627 => ApplicationFailure.Duplicate,
                51506 => ApplicationFailure.Limit,
                51507 => ApplicationFailure.Full,
                51509 => ApplicationFailure.Changed,
                _ => ApplicationFailure.Unavailable
            });
        }
    }
}
