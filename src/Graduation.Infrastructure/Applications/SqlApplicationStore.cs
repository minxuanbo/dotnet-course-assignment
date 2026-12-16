using System.Data;
using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;

namespace Graduation.Infrastructure.Applications;

public sealed class SqlApplicationStore(string? configuration) : IApplicationStore
{
    public Task SubmitAsync(SessionKey actor, long topicId, string statement, Guid? pdfKey, CancellationToken token) =>
        ExecuteAsync("dbo.SubmitApplication", actor, command =>
        {
            command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = topicId;
            command.Parameters.Add("@Statement", SqlDbType.NVarChar, -1).Value = statement;
            AddPdfKey(command, pdfKey);
            return command.ExecuteNonQueryAsync(token);
        }, token);

    public Task<Guid?> EditStatementAsync(SessionKey actor, long applicationId, byte[] version, string statement, Guid? pdfKey,
        CancellationToken token) =>
        ExecuteAsync<Guid?>("dbo.EditApplicationStatement", actor, async command =>
        {
            command.Parameters.Add("@ApplicationId", SqlDbType.BigInt).Value = applicationId;
            command.Parameters.Add("@Version", SqlDbType.VarBinary, -1).Value = version;
            command.Parameters.Add("@Statement", SqlDbType.NVarChar, -1).Value = statement;
            AddPdfKey(command, pdfKey);
            var previous = await command.ExecuteScalarAsync(token);
            return previous is Guid key ? key : null;
        }, token);

    public Task<Guid?> PdfKeyAsync(SessionKey actor, long applicationId, CancellationToken token) =>
        ExecuteAsync<Guid?>("dbo.ReadApplicationPdf", actor, async command =>
        {
            command.Parameters.Add("@ApplicationId", SqlDbType.BigInt).Value = applicationId;
            var key = await command.ExecuteScalarAsync(token);
            return key is Guid value ? value : null;
        }, token);

    private static void AddPdfKey(SqlCommand command, Guid? pdfKey) =>
        command.Parameters.Add("@PdfKey", SqlDbType.UniqueIdentifier).Value = (object?)pdfKey ?? DBNull.Value;

    public Task WithdrawAsync(SessionKey actor, long applicationId, byte[] version, CancellationToken token) =>
        ExecuteAsync("dbo.WithdrawApplication", actor, command =>
        {
            command.Parameters.Add("@ApplicationId", SqlDbType.BigInt).Value = applicationId;
            command.Parameters.Add("@Version", SqlDbType.Binary, 8).Value = version;
            return command.ExecuteNonQueryAsync(token);
        }, token);

    public Task<MyResult?> ResultAsync(SessionKey actor, CancellationToken token) =>
        ExecuteAsync<MyResult?>("dbo.MyResult", actor, async command =>
        {
            using var reader = await command.ExecuteReaderAsync(token);
            if (!await reader.ReadAsync(token)) return null;
            string? Text(int i) => reader.IsDBNull(i) ? null : reader.GetString(i);
            return new(reader.GetString(0), Text(1), Text(2), Text(3));
        }, token);

    public Task<ApplicationList> MineAsync(SessionKey actor, ApplicationFilter filter, CancellationToken token) =>
        ExecuteAsync<ApplicationList>("dbo.MyApplications", actor, async command =>
        {
            command.Parameters.Add("@Year", SqlDbType.SmallInt).Value = (object?)filter.Year ?? DBNull.Value;
            AddFilter(command, filter);
            using var reader = await command.ExecuteReaderAsync(token);
            var batches = new List<BatchAllowance>();
            while (await reader.ReadAsync(token))
                batches.Add(new(reader.GetInt16(0), reader.GetInt32(1), reader.GetInt32(2),
                    reader.GetInt32(3) == 2, reader.GetBoolean(4), reader.GetBoolean(5)));
            await reader.NextResultAsync(token);
            await reader.ReadAsync(token);
            var total = reader.GetInt32(0);
            await reader.NextResultAsync(token);
            var rows = new List<MyApplication>();
            while (await reader.ReadAsync(token))
                rows.Add(new(reader.GetInt16(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                    reader.GetDateTime(4), reader.IsDBNull(5) ? null : reader.GetDateTime(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetInt64(7), (byte[])reader[8],
                    reader.GetBoolean(9)));
            return new(filter, batches, total, rows);
        }, token);

    private static void AddFilter(SqlCommand command, ApplicationFilter filter)
    {
        command.Parameters.Add("@State", SqlDbType.VarChar, 16).Value = (object?)filter.State ?? DBNull.Value;
        AddSearch(command, filter.Q, filter.Page, filter.PageSize);
    }

    private static void AddSearch(SqlCommand command, string? query, int page, int size)
    {
        command.Parameters.Add("@Q", SqlDbType.NVarChar, 120).Value = (object?)query?.Trim() ?? DBNull.Value;
        command.Parameters.Add("@Offset", SqlDbType.BigInt).Value = (long)(page - 1) * size;
        command.Parameters.Add("@PageSize", SqlDbType.Int).Value = size;
    }

    public Task<AdviseeList> AdviseesAsync(SessionKey actor, AdviseeFilter filter, CancellationToken token) =>
        ExecuteAsync<AdviseeList>("dbo.MyAdvisees", actor, async command =>
        {
            command.Parameters.Add("@Year", SqlDbType.SmallInt).Value = (object?)filter.Year ?? DBNull.Value;
            command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = (object?)filter.TopicId ?? DBNull.Value;
            command.Parameters.Add("@IsLead", SqlDbType.Bit).Value = (object?)filter.IsLead ?? DBNull.Value;
            AddSearch(command, filter.Q, filter.Page, filter.PageSize);
            using var reader = await command.ExecuteReaderAsync(token);
            var topics = new List<AdviseeTopic>();
            while (await reader.ReadAsync(token))
                topics.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetInt16(2)));
            await reader.NextResultAsync(token);
            await reader.ReadAsync(token);
            var total = reader.GetInt32(0);
            await reader.NextResultAsync(token);
            var rows = new List<AdviseeRow>();
            while (await reader.ReadAsync(token))
                rows.Add(new(reader.GetInt16(0), reader.GetString(1), reader.GetBoolean(2), reader.GetString(3),
                    reader.GetString(4), reader.GetString(5), reader.GetDateTime(6)));
            return new(filter, topics, total, rows);
        }, token);

    public Task<AdmissionCorrectionList> AdmissionCorrectionsAsync(SessionKey actor,
        AdmissionCorrectionFilter filter, CancellationToken token) =>
        ExecuteAsync<AdmissionCorrectionList>("dbo.AdmissionCorrectionList", actor, async command =>
        {
            command.Parameters.Add("@Status", SqlDbType.VarChar, 16).Value = filter.Status;
            AddSearch(command, filter.Q, filter.Page, filter.PageSize);
            using var reader = await command.ExecuteReaderAsync(token);
            await reader.ReadAsync(token);
            var total = reader.GetInt32(0);
            await reader.NextResultAsync(token);
            string? Text(int i) => reader.IsDBNull(i) ? null : reader.GetString(i);
            DateTime? Time(int i) => reader.IsDBNull(i) ? null : reader.GetDateTime(i);
            var rows = new List<AdmissionCorrectionRow>();
            while (await reader.ReadAsync(token))
                rows.Add(new(reader.GetInt64(0), (byte[])reader[1], reader.GetString(2), reader.GetInt16(3),
                    reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetString(7),
                    Text(8), Time(9), reader.GetDateTime(10), Text(11), Time(12), Text(13)));
            return new(filter, total, rows);
        }, token);

    public Task CorrectAdmissionAsync(SessionKey actor, long applicationId, byte[] version, bool confirmed,
        string reason, CancellationToken token) =>
        ExecuteAsync("dbo.CorrectAdmission", actor, command =>
        {
            command.Parameters.Add("@ApplicationId", SqlDbType.BigInt).Value = applicationId;
            command.Parameters.Add("@Version", SqlDbType.VarBinary, 8).Value = version;
            command.Parameters.Add("@Confirmed", SqlDbType.Bit).Value = confirmed;
            command.Parameters.Add("@Reason", SqlDbType.NVarChar, -1).Value = reason;
            return command.ExecuteNonQueryAsync(token);
        }, token);

    public Task<ExitHistory> ExitHistoryAsync(SessionKey actor, ExitHistoryFilter filter, CancellationToken token) =>
        ExecuteAsync<ExitHistory>("dbo.ExitHistory", actor, async command =>
        {
            command.Parameters.Add("@Topic", SqlDbType.NVarChar, 120).Value = (object?)filter.Topic ?? DBNull.Value;
            command.Parameters.Add("@Handler", SqlDbType.NVarChar, 80).Value = (object?)filter.Handler ?? DBNull.Value;
            command.Parameters.Add("@FromUtc", SqlDbType.DateTime2).Value =
                filter.From.HasValue ? filter.From.Value.AddHours(-8) : DBNull.Value;
            command.Parameters.Add("@ToUtcExclusive", SqlDbType.DateTime2).Value =
                filter.To.HasValue ? filter.To.Value.AddHours(-8).AddMinutes(1) : DBNull.Value;
            command.Parameters.Add("@Offset", SqlDbType.BigInt).Value = (long)(filter.Page - 1) * filter.PageSize;
            command.Parameters.Add("@PageSize", SqlDbType.Int).Value = filter.PageSize;
            using var reader = await command.ExecuteReaderAsync(token);
            await reader.ReadAsync(token);
            var total = reader.GetInt32(0);
            await reader.NextResultAsync(token);
            var rows = new List<ExitHistoryRow>();
            while (await reader.ReadAsync(token))
                rows.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                    reader.GetString(4), reader.GetString(5), reader.GetDateTime(6), reader.GetString(7),
                    reader.GetDateTime(8)));
            return new(filter, total, rows);
        }, token);

    public Task RecordExitAsync(SessionKey actor, long topicId, long applicationId, byte[] version, bool confirmed,
        string reason, CancellationToken token) =>
        ReviewAsync("dbo.RecordExit", actor, topicId, applicationId, version, reason, token, confirmed);

    public Task ApproveAsync(SessionKey actor, long topicId, long applicationId, byte[] version, CancellationToken token) =>
        ReviewAsync("dbo.ReviewApprove", actor, topicId, applicationId, version, null, token);

    public Task RejectAsync(SessionKey actor, long topicId, long applicationId, byte[] version, string? reason,
        CancellationToken token) =>
        ReviewAsync("dbo.ReviewReject", actor, topicId, applicationId, version, reason, token);

    private Task ReviewAsync(string procedure, SessionKey actor, long topicId, long applicationId, byte[] version,
        string? reason, CancellationToken token, bool? confirmed = null) =>
        ExecuteAsync(procedure, actor, command =>
        {
            command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = topicId;
            command.Parameters.Add("@ApplicationId", SqlDbType.BigInt).Value = applicationId;
            command.Parameters.Add("@Version", SqlDbType.VarBinary, 8).Value = version;
            if (confirmed.HasValue) command.Parameters.Add("@Confirmed", SqlDbType.Bit).Value = confirmed.Value;
            if (reason != null) command.Parameters.Add("@Reason", SqlDbType.NVarChar, -1).Value = reason;
            return command.ExecuteNonQueryAsync(token);
        }, token);

    public Task<Roster> RosterAsync(SessionKey actor, long topicId, ApplicationFilter filter, CancellationToken token) =>
        ExecuteAsync<Roster>("dbo.ApplicationRoster", actor, async command =>
        {
            command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = topicId;
            AddFilter(command, filter);
            using var reader = await command.ExecuteReaderAsync(token);
            await reader.ReadAsync(token);
            var roster = new Roster(topicId, filter, reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2),
                reader.GetString(3), reader.GetInt32(4), reader.GetInt32(5), []);
            await reader.NextResultAsync(token);
            string? Text(int i) => reader.IsDBNull(i) ? null : reader.GetString(i);
            DateTime? Time(int i) => reader.IsDBNull(i) ? null : reader.GetDateTime(i);
            while (await reader.ReadAsync(token))
                roster.Rows.Add(new(reader.GetInt64(0), (byte[])reader[1], reader.GetString(2), reader.GetString(3),
                    reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetDateTime(7),
                    Text(8), Time(9), Text(10), Time(11), Time(12), Text(13), Text(14), Time(15), Text(16),
                    reader.GetBoolean(17), reader.GetBoolean(18), Text(19), Time(20), Text(21)));
            return roster;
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
                51500 or 51600 => ApplicationFailure.Forbidden,
                51501 or 51603 or 51701 => ApplicationFailure.Invalid,
                51700 => ApplicationFailure.Forbidden,
                51602 => ApplicationFailure.ReviewClosed,
                51502 => ApplicationFailure.Topic,
                51503 => ApplicationFailure.Closed,
                51504 => ApplicationFailure.Admitted,
                51505 or 2601 or 2627 => ApplicationFailure.Duplicate,
                51506 => ApplicationFailure.Limit,
                51507 => ApplicationFailure.Full,
                51509 or 51601 => ApplicationFailure.Changed,
                51510 => ApplicationFailure.Unpublished,
                51511 => ApplicationFailure.TopicClosed,
                _ => ApplicationFailure.Unavailable
            });
        }
    }
}
