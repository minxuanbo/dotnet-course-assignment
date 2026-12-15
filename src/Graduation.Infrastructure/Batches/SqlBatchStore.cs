using System.Data;
using Graduation.Application.Authentication;
using Graduation.Application.Batches;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;

namespace Graduation.Infrastructure.Batches;

public sealed class SqlBatchStore(string? sql) : IBatchStore
{
    private readonly string? connectionString = string.IsNullOrWhiteSpace(sql)
        ? null : GraduationSqlConnection.ForCourseDatabase(sql).ConnectionString;

    public Task<BatchPage> ReadAsync(SessionKey actor, long? id, short? schoolYear, long offset, int pageSize,
        CancellationToken cancellationToken) =>
        ExecuteAsync("dbo.BatchRead", actor, async command =>
        {
            command.Parameters.Add("@Id", SqlDbType.BigInt).Value = (object?)id ?? DBNull.Value;
            command.Parameters.Add("@SchoolYear", SqlDbType.SmallInt).Value = (object?)schoolYear ?? DBNull.Value;
            command.Parameters.Add("@Offset", SqlDbType.BigInt).Value = offset;
            command.Parameters.Add("@PageSize", SqlDbType.Int).Value = pageSize;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            var total = reader.GetInt32(0);
            await reader.NextResultAsync(cancellationToken);
            var batches = new List<Batch>();
            while (await reader.ReadAsync(cancellationToken))
            {
                var settings = new BatchSettings(reader.GetInt16(1), reader.GetDateTime(2), reader.GetDateTime(3),
                    reader.GetDateTime(4), reader.GetDateTime(5), reader.GetInt32(7), false);
                batches.Add(new Batch(reader.GetInt64(0), settings, reader.GetBoolean(6),
                    reader.GetFieldValue<byte[]>(8), (BatchWindowState)reader.GetInt32(9), (BatchWindowState)reader.GetInt32(10)));
            }

            return new BatchPage(total, batches);
        }, cancellationToken);

    public Task<int> SaveAsync(SessionKey actor, long? id, byte[]? version, BatchSettings settings,
        CancellationToken cancellationToken) =>
        WriteAsync(actor, id, version, command =>
        {
            command.Parameters.Add("@SchoolYear", SqlDbType.SmallInt).Value = settings.SchoolYear;
            command.Parameters.Add("@RegStart", SqlDbType.DateTime2).Value = settings.RegStart;
            command.Parameters.Add("@RegEnd", SqlDbType.DateTime2).Value = settings.RegEnd;
            command.Parameters.Add("@ReviewStart", SqlDbType.DateTime2).Value = settings.ReviewStart;
            command.Parameters.Add("@ReviewEnd", SqlDbType.DateTime2).Value = settings.ReviewEnd;
            command.Parameters.Add("@WishLimit", SqlDbType.Int).Value = settings.WishLimit;
            command.Parameters.Add("@ConfirmZero", SqlDbType.Bit).Value = settings.ConfirmZero;
        }, cancellationToken);

    public Task SetRegistrationAsync(SessionKey actor, long id, byte[] version, bool open,
        CancellationToken cancellationToken) =>
        WriteAsync(actor, id, version, command => command.Parameters.Add("@Open", SqlDbType.Bit).Value = open,
            cancellationToken);

    private Task<int> WriteAsync(SessionKey actor, long? id, byte[]? version, Action<SqlCommand> bind,
        CancellationToken cancellationToken) =>
        ExecuteAsync("dbo.BatchSave", actor, async command =>
        {
            command.Parameters.Add("@Id", SqlDbType.BigInt).Value = (object?)id ?? DBNull.Value;
            command.Parameters.Add("@RV", SqlDbType.VarBinary, 8).Value = (object?)version ?? DBNull.Value;
            bind(command);
            return (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        }, cancellationToken);

    private async Task<T> ExecuteAsync<T>(string procedure, SessionKey actor, Func<SqlCommand, Task<T>> execute,
        CancellationToken cancellationToken)
    {
        if (connectionString is null)
            throw new BatchException(BatchFailure.Unavailable);

        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new SqlCommand(procedure, connection) { CommandType = CommandType.StoredProcedure };
            command.Parameters.Add("@UserId", SqlDbType.BigInt).Value = actor.UserId;
            command.Parameters.Add("@SessionVersion", SqlDbType.Int).Value = actor.Version;
            return await execute(command);
        }
        catch (SqlException error)
        {
            throw new BatchException(error.Number switch
            {
                51200 => BatchFailure.Forbidden,
                51201 => BatchFailure.Missing,
                51202 => BatchFailure.Stale,
                51203 => BatchFailure.Invalid,
                51204 => BatchFailure.DuplicateYear,
                _ => BatchFailure.Unavailable
            });
        }
    }
}
