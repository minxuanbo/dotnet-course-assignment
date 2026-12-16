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

    public Task LeaveJointAsync(SessionKey actor, long invitationId, byte[] version, CancellationToken token) =>
        ExecuteAsync("dbo.LeaveJoint", actor, command =>
        {
            command.Parameters.Add("@InvitationId", SqlDbType.BigInt).Value = invitationId;
            command.Parameters.Add("@Version", SqlDbType.Binary, 8).Value = version;
            return command.ExecuteNonQueryAsync(token);
        }, token);

    public Task TransferLeadAsync(SessionKey actor, long topicId, long invitationId, byte[] invitationVersion,
        byte[] topicVersion, CancellationToken token) => ExecuteAsync("dbo.TransferLead", actor, command =>
        {
            command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = topicId;
            command.Parameters.Add("@InvitationId", SqlDbType.BigInt).Value = invitationId;
            command.Parameters.Add("@InvitationVersion", SqlDbType.VarBinary, -1).Value = invitationVersion;
            command.Parameters.Add("@TopicVersion", SqlDbType.VarBinary, -1).Value = topicVersion;
            return command.ExecuteNonQueryAsync(token);
        }, token);

    public Task RemoveJointAsync(SessionKey actor, long invitationId, byte[] version, CancellationToken token) =>
        ExecuteAsync("dbo.RemoveJoint", actor, command =>
        {
            command.Parameters.Add("@InvitationId", SqlDbType.BigInt).Value = invitationId;
            command.Parameters.Add("@Version", SqlDbType.Binary, 8).Value = version;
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
                    reader.GetFieldValue<byte[]>(6), reader.IsDBNull(7) ? null : reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetDateTime(8), reader.IsDBNull(9) ? null : reader.GetString(9),
                    reader.GetBoolean(10)));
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
            var list = new InvitationList(query, reader.GetString(0), reader.GetInt32(1), reader.GetFieldValue<byte[]>(2), rows);
            await reader.NextResultAsync(token);
            while (await reader.ReadAsync(token))
                rows.Add(new InvitationRow(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetDateTime(4),
                    reader.IsDBNull(5) ? null : reader.GetFieldValue<byte[]>(5), reader.GetBoolean(6)));
            return list;
        }, token);

    public Task<TopicCatalog> BrowseAsync(SessionKey actor, TopicFilter filter, CancellationToken token) =>
        ExecuteAsync("dbo.TopicDiscovery", actor, async command =>
        {
            command.Parameters.Add("@Year", SqlDbType.SmallInt).Value = (object?)filter.Year ?? DBNull.Value;
            command.Parameters.Add("@MajorId", SqlDbType.BigInt).Value = (object?)filter.MajorId ?? DBNull.Value;
            command.Parameters.Add("@TeacherId", SqlDbType.BigInt).Value = (object?)filter.TeacherId ?? DBNull.Value;
            command.Parameters.Add("@Q", SqlDbType.NVarChar, 2000).Value = (object?)filter.Q ?? DBNull.Value;
            command.Parameters.Add("@Status", SqlDbType.NVarChar, 8).Value = (object?)filter.Status ?? DBNull.Value;
            command.Parameters.Add("@Offset", SqlDbType.BigInt).Value = (long)(filter.Page - 1) * filter.PageSize;
            command.Parameters.Add("@PageSize", SqlDbType.Int).Value = filter.PageSize;

            await using var reader = await command.ExecuteReaderAsync(token);
            var years = new List<short>();
            while (await reader.ReadAsync(token)) years.Add(reader.GetInt16(0));
            await reader.NextResultAsync(token);
            var majors = new List<(long, string)>();
            while (await reader.ReadAsync(token)) majors.Add((reader.GetInt64(0), reader.GetString(1)));
            await reader.NextResultAsync(token);
            var teachers = new List<(long, string)>();
            while (await reader.ReadAsync(token))
                teachers.Add((reader.GetInt64(0), $"{reader.GetString(1)}（{reader.GetString(2)}）"));
            await reader.NextResultAsync(token);
            var statuses = new List<string>();
            while (await reader.ReadAsync(token)) statuses.Add(reader.GetString(0));
            await reader.NextResultAsync(token);
            await reader.ReadAsync(token);
            var total = reader.GetInt32(0);
            await reader.NextResultAsync(token);
            var rows = new List<TopicRow>();
            while (await reader.ReadAsync(token)) rows.Add(ReadRow(reader));
            return new TopicCatalog(filter, years, majors, teachers, statuses, total, rows);
        }, token);

    public Task<TopicDetails> DetailsAsync(SessionKey actor, long id, CancellationToken token) =>
        ExecuteAsync("dbo.TopicDiscovery", actor, async command =>
        {
            command.Parameters.Add("@Id", SqlDbType.BigInt).Value = id;
            await using var reader = await command.ExecuteReaderAsync(token);
            if (!await reader.ReadAsync(token))
                throw new TopicException(TopicFailure.Forbidden);
            var row = ReadRow(reader);
            await reader.NextResultAsync(token);
            await reader.ReadAsync(token);
            return new TopicDetails(row, reader.GetString(0), reader.GetString(1), reader.GetDateTime(2),
                reader.GetDateTime(3), reader.GetDateTime(4), reader.GetDateTime(5),
                reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetInt32(7) == 1,
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetFieldValue<byte[]>(9),
                reader.IsDBNull(10) ? null : reader.GetDateTime(10),
                reader.IsDBNull(11) ? null : reader.GetString(11),
                reader.IsDBNull(12) ? null : reader.GetString(12),
                reader.IsDBNull(13) ? null : reader.GetDateTime(13),
                reader.IsDBNull(14) ? null : reader.GetString(14));
        }, token);

    private static TopicRow ReadRow(SqlDataReader reader) =>
        new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
            reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6), reader.GetString(7), reader.GetInt16(8));

    public Task<EditableTopic> ReadEditAsync(SessionKey actor, long id, CancellationToken token) =>
        ExecuteAsync("dbo.TopicEditOptions", actor, async command =>
        {
            command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = id;
            await using var reader = await command.ExecuteReaderAsync(token);
            await reader.ReadAsync(token);
            var title = reader.GetString(0);
            var summary = reader.GetString(1);
            var requirements = reader.GetString(2);
            var quota = reader.GetInt32(3);
            var year = reader.GetInt16(4);
            var lead = reader.GetString(5);
            var version = reader.GetFieldValue<byte[]>(6);
            await reader.NextResultAsync(token);
            var majors = new List<(long, string)>();
            var selected = new List<long>();
            while (await reader.ReadAsync(token))
            {
                majors.Add((reader.GetInt64(0), reader.GetString(1)));
                if (reader.GetInt32(2) == 1) selected.Add(reader.GetInt64(0));
            }
            return new EditableTopic(title, summary, requirements, quota, year, lead, version, majors, selected.ToArray());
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

    public Task EditAsync(SessionKey actor, long id, byte[] version, TopicInput topic, CancellationToken token) =>
        ChangeAsync(actor, id, version, topic, null, token);

    public Task CloseAsync(SessionKey actor, long id, byte[] version, CancellationToken token) =>
        ExecuteAsync("dbo.CloseTopic", actor, command =>
        {
            command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = id;
            command.Parameters.Add("@Version", SqlDbType.Binary, 8).Value = version;
            return command.ExecuteNonQueryAsync(token);
        }, token);

    public Task WithdrawAsync(SessionKey actor, long id, byte[] version, string reason, CancellationToken token) =>
        ChangeAsync(actor, id, version, null, reason, token);

    private Task ChangeAsync(SessionKey actor, long id, byte[] version, TopicInput? topic, string? reason, CancellationToken token) =>
        ExecuteAsync("dbo.ChangeTopic", actor, command =>
        {
            command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = id;
            command.Parameters.Add("@Version", SqlDbType.Binary, 8).Value = version;
            command.Parameters.Add("@Withdraw", SqlDbType.Bit).Value = topic is null;
            if (topic is null)
                command.Parameters.Add("@Reason", SqlDbType.NVarChar, -1).Value = reason;
            else
                AddFields(command, topic);
            return command.ExecuteNonQueryAsync(token);
        }, token);

    public Task<long> PublishAsync(SessionKey actor, long batchId, TopicInput topic, CancellationToken token) =>
        ExecuteAsync("dbo.PublishTopic", actor, async command =>
        {
            command.Parameters.Add("@BatchId", SqlDbType.BigInt).Value = batchId;
            AddFields(command, topic);
            return (long)(await command.ExecuteScalarAsync(token))!;
        }, token);

    private static void AddFields(SqlCommand command, TopicInput topic)
    {
        command.Parameters.Add("@Title", SqlDbType.NVarChar, -1).Value = topic.Title;
        command.Parameters.Add("@Summary", SqlDbType.NVarChar, -1).Value = topic.Summary;
        command.Parameters.Add("@Requirements", SqlDbType.NVarChar, -1).Value = topic.Requirements;
        command.Parameters.Add("@Quota", SqlDbType.Int).Value = topic.Quota;
        command.Parameters.Add("@MajorIds", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(topic.MajorIds);
    }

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
                51803 => TopicFailure.LeadTransferChanged,
                51401 => TopicFailure.InvalidBatch,
                51402 => TopicFailure.InvalidMajors,
                51403 => TopicFailure.InvalidFields,
                51405 => TopicFailure.Changed,
                _ => TopicFailure.Unavailable
            });
        }
    }
}
