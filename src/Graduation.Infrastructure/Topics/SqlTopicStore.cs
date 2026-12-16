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

    public Task RespondAsync(SessionKey actor, long invitationId, byte[] version, bool accept, CancellationToken token) =>
        ExecuteAsync("dbo.RespondInvite", actor, command =>
        {
            command.Parameters.Add("@InvitationId", SqlDbType.BigInt).Value = invitationId;
            command.Parameters.Add("@Version", SqlDbType.Binary, 8).Value = version;
            command.Parameters.Add("@Accept", SqlDbType.Bit).Value = accept;
            return command.ExecuteNonQueryAsync(token);
        }, token);

    public Task<InvitationInbox> InboxAsync(SessionKey actor, InboxQuery query, CancellationToken token) =>
        ExecuteAsync("dbo.InvitationInbox", actor, async command =>
        {
            command.Parameters.Add("@Query", SqlDbType.NVarChar, 120).Value = query.Search;
            command.Parameters.Add("@Page", SqlDbType.Int).Value = query.Page;
            command.Parameters.Add("@PageSize", SqlDbType.Int).Value = query.PageSize;
            await using var reader = await command.ExecuteReaderAsync(token);
            await reader.ReadAsync(token);
            var rows = new List<ReceivedInvitation>();
            var inbox = new InvitationInbox(query, reader.GetInt32(0), rows);
            await reader.NextResultAsync(token);
            while (await reader.ReadAsync(token))
                rows.Add(new ReceivedInvitation(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                    reader.GetDateTime(3), reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetDateTime(5),
                    reader.GetFieldValue<byte[]>(6)));
            return inbox;
        }, token);

    public Task SendInvitationAsync(SessionKey actor, long topicId, long inviteeId, CancellationToken token) =>
        ExecuteAsync("dbo.SendInvitation", actor, command =>
        {
            command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = topicId;
            command.Parameters.Add("@InviteeId", SqlDbType.BigInt).Value = inviteeId;
            return command.ExecuteNonQueryAsync(token);
        }, token);

    public Task<InvitationList> InvitationsAsync(SessionKey actor, InvitationQuery query, CancellationToken token) =>
        ExecuteAsync("dbo.InvitationList", actor, async command =>
        {
            command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = query.TopicId;
            command.Parameters.Add("@Candidates", SqlDbType.Bit).Value = query.Candidates;
            command.Parameters.Add("@Query", SqlDbType.NVarChar, 80).Value = query.Search;
            command.Parameters.Add("@Page", SqlDbType.Int).Value = query.Page;
            command.Parameters.Add("@PageSize", SqlDbType.Int).Value = query.PageSize;
            await using var reader = await command.ExecuteReaderAsync(token);
            await reader.ReadAsync(token);
            var rows = new List<InvitationRow>();
            var list = new InvitationList(query, reader.GetString(0), reader.GetInt32(1), rows);
            await reader.NextResultAsync(token);
            while (await reader.ReadAsync(token))
                rows.Add(new InvitationRow(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetDateTime(4)));
            return list;
        }, token);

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
                51400 or 51700 => TopicFailure.Forbidden,
                51701 => TopicFailure.Withdrawn,
                51702 => TopicFailure.InviteeUnavailable,
                51801 => TopicFailure.InvitationChanged,
                51401 => TopicFailure.InvalidBatch,
                51402 => TopicFailure.InvalidMajors,
                51403 => TopicFailure.InvalidFields,
                _ => TopicFailure.Unavailable
            });
        }
    }
}
