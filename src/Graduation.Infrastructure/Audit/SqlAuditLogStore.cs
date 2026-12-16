using System.Data;
using Graduation.Application.Audit;
using Graduation.Application.Authentication;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;

namespace Graduation.Infrastructure.Audit;

public sealed class SqlAuditLogStore(string? configuration) : IAuditLogStore
{
    private readonly string? connectionString = string.IsNullOrWhiteSpace(configuration)
        ? null : GraduationSqlConnection.ForCourseDatabase(configuration).ConnectionString;

    public async Task<AuditLogPage> ListAsync(SessionKey actor, AuditLogFilter filter, CancellationToken token)
    {
        if (connectionString is null) throw new AuditLogException(AuditLogFailure.Unavailable);
        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(token);
            await using var command = new SqlCommand("dbo.AuditLogList", connection) { CommandType = CommandType.StoredProcedure };
            command.Parameters.Add("@UserId", SqlDbType.BigInt).Value = actor.UserId;
            command.Parameters.Add("@SessionVersion", SqlDbType.Int).Value = actor.Version;
            command.Parameters.Add("@Operator", SqlDbType.NVarChar, 80).Value = (object?)filter.Operator ?? DBNull.Value;
            command.Parameters.Add("@From", SqlDbType.DateTime2).Value = (object?)filter.From?.AddHours(-8) ?? DBNull.Value;
            command.Parameters.Add("@To", SqlDbType.DateTime2).Value = (object?)filter.To?.AddHours(-8) ?? DBNull.Value;
            command.Parameters.Add("@Action", SqlDbType.VarChar, 32).Value = (object?)filter.Action ?? DBNull.Value;
            command.Parameters.Add("@Object", SqlDbType.NVarChar, 80).Value = (object?)filter.Object ?? DBNull.Value;
            command.Parameters.Add("@Page", SqlDbType.Int).Value = filter.Page;
            command.Parameters.Add("@PageSize", SqlDbType.Int).Value = filter.PageSize;
            await using var reader = await command.ExecuteReaderAsync(token);
            await reader.ReadAsync(token);
            var total = reader.GetInt32(0);
            var page = reader.GetInt32(1);
            await reader.NextResultAsync(token);
            var rows = new List<AuditLogRow>();
            while (await reader.ReadAsync(token))
                rows.Add(new(reader.GetDateTime(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                    reader.GetString(4), reader.GetInt64(5)));
            return new(filter with { Page = page }, total, rows);
        }
        catch (SqlException error)
        {
            throw new AuditLogException(error.Number switch
            {
                51070 => AuditLogFailure.Forbidden,
                51901 => AuditLogFailure.Invalid,
                _ => AuditLogFailure.Unavailable
            });
        }
    }
}
