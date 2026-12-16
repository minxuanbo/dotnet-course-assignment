using System.Data;
using Graduation.Application.Authentication;
using Graduation.Application.Statistics;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;

namespace Graduation.Infrastructure.Statistics;

public sealed class SqlStatisticsStore(string? configuration) : IStatisticsStore
{
    private readonly string? connectionString = string.IsNullOrWhiteSpace(configuration)
        ? null : GraduationSqlConnection.ForCourseDatabase(configuration).ConnectionString;

    public Task<StatisticsPage> ReadAsync(SessionKey actor, short? schoolYear, CancellationToken cancellationToken)
    {
        if (connectionString is null)
            throw new StatisticsException(StatisticsFailure.Unavailable);

        return ExecuteAsync("dbo.GlobalStatistics", actor, async command =>
        {
            command.Parameters.Add("@Year", SqlDbType.SmallInt).Value = (object?)schoolYear ?? DBNull.Value;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var years = new List<short>();
            while (await reader.ReadAsync(cancellationToken))
                years.Add(reader.GetInt16(0));

            BatchStatistics? result = null;
            if (schoolYear.HasValue)
            {
                await reader.NextResultAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                    throw new StatisticsException(StatisticsFailure.Missing);
                var topics = reader.GetInt64(0);
                var applications = reader.GetInt64(1);
                var participating = reader.GetInt64(2);
                var admitted = reader.GetInt64(3);
                await reader.NextResultAsync(cancellationToken);
                var unmatched = new List<UnmatchedStudent>();
                while (await reader.ReadAsync(cancellationToken))
                    unmatched.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
                result = new(schoolYear.Value, topics, applications, participating, admitted, unmatched);
            }

            return new StatisticsPage(schoolYear, years, result);
        }, cancellationToken);
    }

    private async Task<T> ExecuteAsync<T>(string procedure, SessionKey actor, Func<SqlCommand, Task<T>> execute,
        CancellationToken cancellationToken)
    {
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
            throw new StatisticsException(error.Number switch
            {
                52000 => StatisticsFailure.Forbidden,
                52001 => StatisticsFailure.Missing,
                52002 => StatisticsFailure.Invalid,
                _ => StatisticsFailure.Unavailable
            });
        }
    }
}
