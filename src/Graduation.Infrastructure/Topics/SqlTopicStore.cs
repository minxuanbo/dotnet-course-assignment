using System.Data;
using System.Text.Json;
using Graduation.Application.Authentication;
using Graduation.Application.Topics;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;

namespace Graduation.Infrastructure.Topics;

public sealed class SqlTopicStore(string? sql) : ITopicStore
{
    private readonly string? connectionString = string.IsNullOrWhiteSpace(sql)
        ? null : GraduationSqlConnection.ForCourseDatabase(sql).ConnectionString;

    public Task<TopicOptions> OptionsAsync(SessionKey actor, CancellationToken token) =>
        ExecuteAsync("dbo.TopicPublishOptions", actor, async command =>
        {
            await using var reader = await command.ExecuteReaderAsync(token);
            var batches = new List<(long, short)>();
            while (await reader.ReadAsync(token))
                batches.Add((reader.GetInt64(0), reader.GetInt16(1)));

            await reader.NextResultAsync(token);
            var majors = new List<(long, string)>();
            while (await reader.ReadAsync(token))
                majors.Add((reader.GetInt64(0), reader.GetString(1)));
            return new TopicOptions(batches, majors);
        }, token);

    public Task<long> PublishAsync(SessionKey actor, PublishTopic topic, CancellationToken token) =>
        ExecuteAsync("dbo.PublishTopic", actor, async command =>
        {
            command.Parameters.Add("@BatchId", SqlDbType.BigInt).Value = topic.BatchId;
            command.Parameters.Add("@Title", SqlDbType.NVarChar, -1).Value = topic.Title;
            command.Parameters.Add("@Summary", SqlDbType.NVarChar, -1).Value = topic.Summary;
            command.Parameters.Add("@Requirements", SqlDbType.NVarChar, -1).Value = topic.Requirements;
            command.Parameters.Add("@Quota", SqlDbType.Int).Value = topic.Quota;
            command.Parameters.Add("@MajorIds", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(topic.MajorIds);
            return (long)(await command.ExecuteScalarAsync(token))!;
        }, token);

    public Task<Publication> ReadPublicationAsync(SessionKey actor, long id, CancellationToken token) =>
        ExecuteAsync("dbo.TopicReadPublication", actor, async command =>
        {
            command.Parameters.Add("@Id", SqlDbType.BigInt).Value = id;
            await using var reader = await command.ExecuteReaderAsync(token);
            if (!await reader.ReadAsync(token))
                throw new TopicException(TopicFailure.Forbidden);

            var majors = new List<string>();
            var publication = new Publication(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.GetInt32(3), reader.GetInt16(4), reader.GetString(5), majors);
            do { majors.Add(reader.GetString(6)); } while (await reader.ReadAsync(token));
            return publication;
        }, token);

    private async Task<T> ExecuteAsync<T>(string procedure, SessionKey actor, Func<SqlCommand, Task<T>> execute,
        CancellationToken token)
    {
        if (connectionString is null)
            throw new TopicException(TopicFailure.Unavailable);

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
            throw new TopicException(error.Number switch
            {
                51400 => TopicFailure.Forbidden,
                51401 => TopicFailure.InvalidBatch,
                51402 => TopicFailure.InvalidMajors,
                51403 => TopicFailure.InvalidFields,
                _ => TopicFailure.Unavailable
            });
        }
    }
}
