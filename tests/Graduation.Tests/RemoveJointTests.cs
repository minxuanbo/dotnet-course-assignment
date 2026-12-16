using System.Data;
using System.Net;
using System.Text.RegularExpressions;
using Graduation.Application.Authentication;
using Graduation.Application.Topics;
using Graduation.Infrastructure.Authentication;
using Graduation.Infrastructure.Topics;
using Microsoft.Data.SqlClient;
using static AuthHttpClient;
using static DiscoveryHttpTests;

internal static class RemoveJointTests
{
    public static void OfflineContract()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        var sql = File.ReadAllText(Path.Combine(root, "database/105-remove-joint.sql"));
        var store = File.ReadAllText(Path.Combine(root, "src/Graduation.Infrastructure/Topics/SqlTopicStore.cs"));
        var test = File.ReadAllText(Path.Combine(root, "tests/Graduation.Tests/RemoveJointTests.cs"));
        var view = File.ReadAllText(Path.Combine(root, "src/Graduation.Web/Views/Invitations/Index.cshtml"));
        var fixture = File.ReadAllText(Path.Combine(root, "tests/Graduation.Tests/Sql/RemoveJointFixture.sql"));
        var cleanup = File.ReadAllText(Path.Combine(root, "tests/Graduation.Tests/Sql/RemoveJointFixtureCleanup.sql"));
        if (!(sql.Contains("CREATE OR ALTER PROCEDURE dbo.RemoveJoint", StringComparison.Ordinal)
            && sql.Contains("t.LeadId = @UserId", StringComparison.Ordinal)
            && sql.Contains("i.InviteeId <> t.LeadId", StringComparison.Ordinal)
            && sql.Contains("dbo.TopicScope(@UserId)", StringComparison.Ordinal)
            && sql.Contains("State = 'Accepted'", StringComparison.Ordinal)
            && sql.Contains("RV = @Version", StringComparison.Ordinal)
            && sql.Contains("EndedAt = SYSUTCDATETIME()", StringComparison.Ordinal)
            && sql.Contains("EndReason = N'主指导移除联合指导'", StringComparison.Ordinal)
            && sql.Contains("EndedBy = @UserId", StringComparison.Ordinal)
            && !sql.Contains("HandledAt =", StringComparison.Ordinal)
            && sql.Contains("SELECT Id, DisplayName, EmployeeNo, 0 FROM dbo.InvitationCandidates", StringComparison.Ordinal)
            && store.Contains("ExecuteAsync(\"dbo.RemoveJoint\"", StringComparison.Ordinal)
            && test.Contains("store.InboxAsync(actor, new(title, 1, 50), default)", StringComparison.Ordinal)
            && !test.Contains("FROM dbo." + "Invitation WHERE", StringComparison.Ordinal)
            && view.Contains("name=\"Confirmed\" value=\"true\" required", StringComparison.Ordinal)
            && fixture.Contains("DB_NAME() <> N'Graduation_Test'", StringComparison.Ordinal)
            && cleanup.Contains("DB_NAME() <> N'Graduation_Test'", StringComparison.Ordinal)))
            throw new InvalidOperationException("移除过程授权、状态/RV、确认表单或 TEST 夹具/清理契约缺失。");
        Console.WriteLine("PASS #47 离线移除 SQL、TopicScope、确认表单及 TEST 夹具/清理契约");
    }

    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var response = await client.PostAsync("/topics/1/invitations/1/remove", null);
        Require(response.StatusCode == HttpStatusCode.Unauthorized,
            $"匿名移除联指应返回 401，实际 {(int)response.StatusCode}。");
        Console.WriteLine("PASS 匿名移除联指返回 401");
    }

    public static async Task RunSqlAsync(string path)
    {
        var secrets = AuthSecrets.Read(path);
        var config = GraduationSqlConnection.ForCourseDatabase(secrets.ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "主指导移除联指验收只允许 Graduation_Test。");
        var auth = new SqlAccountAuthStore(config.ConnectionString);
        var store = new SqlTopicStore(config.ConnectionString);
        var leadAccount = (await auth.FindLoginAsync("fixture47-0", default))!;
        var jointAccount = (await auth.FindLoginAsync("fixture47-1", default))!;
        var otherJointAccount = (await auth.FindLoginAsync("fixture47-2", default))!;
        var unrelatedAccount = (await auth.FindLoginAsync("fixture47-3", default))!;
        var noPermissionAccount = (await auth.FindLoginAsync("fixture47-4", default))!;
        var studentAccount = (await auth.FindLoginAsync("fixture47-5", default))!;
        var lead = new SessionKey(leadAccount.Account.Id, leadAccount.SessionVersion);
        var topicA = await FindTopicAsync(store, lead, "移除联指验收甲题");
        var topicB = await FindTopicAsync(store,
            new SessionKey(otherJointAccount.Account.Id, otherJointAccount.SessionVersion), "移除联指验收乙题");
        var aRows = (await store.InvitationsAsync(lead, new(topicA.Id, false, "", 1, 20), default)).Rows;
        var bRows = (await store.InvitationsAsync(new(otherJointAccount.Account.Id, otherJointAccount.SessionVersion),
            new(topicB.Id, false, "", 1, 20), default)).Rows;
        var target = aRows.Single(row => row.EmployeeNo == "fixture47-1");
        var pending = aRows.Single(row => row.EmployeeNo == "fixture47-2");
        var leadAsJoint = aRows.Single(row => row.EmployeeNo == "fixture47-0");
        var otherTopicJoint = bRows.Single(row => row.EmployeeNo == "fixture47-1");
        var otherTopicLeadAsJoint = bRows.Single(row => row.EmployeeNo == "fixture47-0");
        Require(target.State == "Accepted" && target.CanRemove && pending.State == "Waiting"
            && leadAsJoint.State == "Accepted" && !leadAsJoint.CanRemove && otherTopicJoint.State == "Accepted",
            "#47 夹具邀请状态或可移除权限与预期不符。");
        var joint = new SessionKey(jointAccount.Account.Id, jointAccount.SessionVersion);
        var leadSession = (await auth.ReadSessionAsync(lead, default))!;
        var original = await ReadInvitationAsync(store, joint, topicA.Title, target.Id);

        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        using var leadClient = await LoginAsync(address, "fixture47-0", password);
        using var jointClient = await LoginAsync(address, "fixture47-1", password);
        using var otherJointClient = await LoginAsync(address, "fixture47-2", password);
        using var unrelatedClient = await LoginAsync(address, "fixture47-3", password);
        using var noPermissionClient = await LoginAsync(address, "fixture47-4", password);
        using var studentClient = await LoginAsync(address, "fixture47-5", password);

        var progress = await ReadAsync(leadClient, $"/topics/{topicA.Id}/invitations");
        var form = RemoveForm(progress, topicA.Id, target.Id);
        Require(form.Version == Convert.ToHexString(target.Version!), "移除表单 RV 不匹配。");
        var token = await WorkspaceTokenAsync(leadClient);
        var unauthorized = await PostAsync(jointClient, topicA.Id, target.Id, form.Version, await WorkspaceTokenAsync(jointClient));
        var unrelated = await PostAsync(unrelatedClient, topicA.Id, target.Id, form.Version, await WorkspaceTokenAsync(unrelatedClient));
        var noPermission = await PostAsync(noPermissionClient, topicA.Id, target.Id, form.Version, await WorkspaceTokenAsync(noPermissionClient));
        var student = await PostAsync(studentClient, topicA.Id, target.Id, form.Version, await WorkspaceTokenAsync(studentClient));
        var self = await PostAsync(leadClient, topicA.Id, leadAsJoint.Id, Convert.ToHexString(leadAsJoint.Version!), token);
        Require(unauthorized.StatusCode == HttpStatusCode.Forbidden && unrelated.StatusCode == HttpStatusCode.Forbidden
            && noPermission.StatusCode == HttpStatusCode.Forbidden && student.StatusCode == HttpStatusCode.Forbidden
            && self.StatusCode == HttpStatusCode.Forbidden,
            "联指、无关教师、学生或本人主指导关系不得移除。");
        unauthorized.Dispose(); unrelated.Dispose(); noPermission.Dispose(); student.Dispose(); self.Dispose();
        Console.WriteLine("PASS 联指、无关教师、学生及主指导本人均被拒绝");

        using (var stale = await PostAsync(leadClient, topicA.Id, target.Id, "0000000000000000", token))
            Require(stale.StatusCode == HttpStatusCode.Conflict, "陈旧 RV 应返回 409。");
        using (var waiting = await PostAsync(leadClient, topicA.Id, pending.Id, Convert.ToHexString(pending.Version!), token))
            Require(waiting.StatusCode == HttpStatusCode.Conflict, "非 Accepted 关系应返回 409。");
        var sqlCodes = new
        {
            BadSession = await CallRemoveAsync(config.ConnectionString, leadAccount.Account.Id, leadAccount.SessionVersion + 1, target.Id, target.Version!),
            NoPermission = await CallRemoveAsync(config.ConnectionString, noPermissionAccount.Account.Id, noPermissionAccount.SessionVersion, target.Id, target.Version!),
            Stale = await CallRemoveAsync(config.ConnectionString, leadAccount.Account.Id, leadAccount.SessionVersion, target.Id, new byte[8]),
            Waiting = await CallRemoveAsync(config.ConnectionString, leadAccount.Account.Id, leadAccount.SessionVersion, pending.Id, pending.Version!)
        };
        Require(sqlCodes is { BadSession: 51700, NoPermission: 51700, Stale: 51801, Waiting: 51801 },
            $"过程应拒绝失效会话/无权限/陈旧 RV/非 Accepted：{sqlCodes}。");
        Console.WriteLine("PASS HTTPS 陈旧 RV/非 Accepted 为 409；SQL 错误会话/无权限为 51700");

        using var beforeResult = await ReadPageAsync(studentClient, "/me/result");
        using var beforeAdvisees = await ReadPageAsync(jointClient, "/me/advisees?year=2647");
        Require((await HtmlAsync(beforeResult)).Contains("移除验收联合教师")
            && (await HtmlAsync(beforeAdvisees)).Contains("移除联指验收甲题"), "移除前学生指导组和联指指导名单缺少甲题关系。");
        using (var remove = await PostAsync(leadClient, topicA.Id, target.Id, form.Version, token))
            Require(remove.StatusCode == HttpStatusCode.SeeOther, $"主指导移除返回 {(int)remove.StatusCode}。");

        var ended = await ReadInvitationAsync(store, joint, topicA.Title, target.Id);
        Require(ended.State == "Ended" && ended.SentAt == original.SentAt && ended.HandledAt == original.HandledAt
            && ended.EndedAt is not null && ended.EndedBy == leadSession.DisplayName
            && ended.EndReason == "主指导移除联合指导", "移除须保留邀请历史并写入结束人、原因和时间。");
        using (var replay = await PostAsync(leadClient, topicA.Id, target.Id, form.Version, token))
            Require(replay.StatusCode == HttpStatusCode.SeeOther, "同一主指导重放移除应幂等成功。");
        var replayed = await ReadInvitationAsync(store, joint, topicA.Title, target.Id);
        Require(replayed == ended, "重复移除产生了新的邀请副作用。");
        Console.WriteLine("PASS 主指导移除成功，SentAt/HandledAt 保留；EndedAt/EndedBy/EndReason 正确；重放无副作用");

        using var afterResult = await ReadPageAsync(studentClient, "/me/result");
        using var afterAdvisees = await ReadPageAsync(jointClient, "/me/advisees?year=2647");
        using var catalog = await ReadPageAsync(jointClient, "/topics?q=移除联指验收甲题");
        Require(!(await HtmlAsync(afterResult)).Contains("移除验收联合教师")
            && (await HtmlAsync(afterResult)).Contains("<dt>联合指导</dt><dd>—</dd>")
            && !(await HtmlAsync(afterAdvisees)).Contains("移除联指验收甲题")
            && (await HtmlAsync(catalog)).Contains("共 0 条"), "学生结果、指导名单或教师目录未同步撤权。");
        var bAfter = await store.InvitationsAsync(new(otherJointAccount.Account.Id, otherJointAccount.SessionVersion),
            new(topicB.Id, false, "", 1, 20), default);
        Require(bAfter.Rows.Single(row => row.Id == otherTopicJoint.Id).State == "Accepted"
            && bAfter.Rows.Single(row => row.Id == otherTopicLeadAsJoint.Id).State == "Accepted",
            "移除甲题联指不得影响乙题中联指或主指导本人的其他关系。");
        using var otherRoster = await ReadPageAsync(otherJointClient, $"/topics/{topicB.Id}/applications");
        Require(otherRoster.IsSuccessStatusCode, "其他题的有效参与范围应继续允许联指读取名单。");
        Console.WriteLine("PASS 学生结果/指导组、教师目录/参与范围更新，乙题两条关系保持 Accepted");

        await using var db = new SqlConnection(config.ConnectionString);
        await db.OpenAsync();
        await using (var withdraw = db.CreateCommand())
        {
            withdraw.CommandText = """
                UPDATE dbo.Topic SET State = 'Withdrawn', WithdrawnBy = @Lead, WithdrawnAt = SYSUTCDATETIME(),
                    WithdrawReason = N'撤回后拒绝移除验收'
                WHERE Id = @Topic AND State = 'Published';
                """;
            withdraw.Parameters.Add("@Lead", SqlDbType.BigInt).Value = otherJointAccount.Account.Id;
            withdraw.Parameters.Add("@Topic", SqlDbType.BigInt).Value = topicB.Id;
            Require(await withdraw.ExecuteNonQueryAsync() == 1, "撤回乙题夹具更新失败。");
        }
        var deniedSql = await CallRemoveAsync(config.ConnectionString, otherJointAccount.Account.Id,
            otherJointAccount.SessionVersion, otherTopicJoint.Id, otherTopicJoint.Version!);
        using var deniedHttp = await PostAsync(otherJointClient, topicB.Id, otherTopicJoint.Id,
            Convert.ToHexString(otherTopicJoint.Version!), await WorkspaceTokenAsync(otherJointClient));
        var untouched = await ReadInvitationAsync(store, joint, topicB.Title, otherTopicJoint.Id);
        Require(deniedSql == 51700 && deniedHttp.StatusCode == HttpStatusCode.Forbidden
            && untouched.State == "Accepted" && untouched.Version.SequenceEqual(otherTopicJoint.Version!),
            $"已撤回课题必须拒绝 RemoveJoint：SQL {deniedSql}，HTTP {(int)deniedHttp.StatusCode}。");
        Console.WriteLine("PASS 撤回课题后 RemoveJoint 直调与旧页面均拒绝且关系不变");
    }

    private sealed record InvitationSnapshot(string State, DateTime SentAt, DateTime? HandledAt,
        DateTime? EndedAt, string? EndedBy, string? EndReason, byte[] Version)
    {
        public bool Equals(InvitationSnapshot? other) => other is not null && State == other.State
            && SentAt == other.SentAt && HandledAt == other.HandledAt && EndedAt == other.EndedAt
            && EndedBy == other.EndedBy && EndReason == other.EndReason && Version.SequenceEqual(other.Version);
        public override int GetHashCode() => HashCode.Combine(State, SentAt, HandledAt, EndedAt, EndedBy, EndReason);
    }

    private static async Task<InvitationSnapshot> ReadInvitationAsync(SqlTopicStore store, SessionKey actor, string title, long id)
    {
        var inbox = await store.InboxAsync(actor, new(title, 1, 50), default);
        var invitation = inbox.Rows.SingleOrDefault(row => row.Id == id)
            ?? throw new InvalidOperationException("邀请夹具行不存在于联指收到的邀请历史中。");
        return new(invitation.State, invitation.SentAt, invitation.HandledAt, invitation.EndedAt,
            invitation.EndedBy, invitation.EndReason, invitation.Version);
    }

    private static async Task<int> CallRemoveAsync(string connection, long user, int session, long invitation, byte[] version)
    {
        await using var db = new SqlConnection(connection);
        await db.OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "dbo.RemoveJoint";
        command.CommandType = CommandType.StoredProcedure;
        command.Parameters.Add("@UserId", SqlDbType.BigInt).Value = user;
        command.Parameters.Add("@SessionVersion", SqlDbType.Int).Value = session;
        command.Parameters.Add("@InvitationId", SqlDbType.BigInt).Value = invitation;
        command.Parameters.Add("@Version", SqlDbType.VarBinary, -1).Value = version;
        try { await command.ExecuteNonQueryAsync(); return 0; }
        catch (SqlException error) { return error.Number; }
    }

    private static async Task<(long Id, string Title)> FindTopicAsync(SqlTopicStore store, SessionKey actor, string title)
    {
        var row = (await store.BrowseAsync(actor, new TopicFilter(Q: title, PageSize: 20), default)).Rows
            .Single(item => item.Title == title);
        return (row.Id, row.Title);
    }

    private static async Task<HttpClient> LoginAsync(Uri address, string login, string password)
    {
        var client = Create(address);
        using var response = await SignInAsync(client, login, password);
        Require(response.StatusCode == HttpStatusCode.SeeOther, $"{login} 登录失败，HTTP {(int)response.StatusCode}。");
        return client;
    }

    private static async Task<string> WorkspaceTokenAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/workspace");
        Require(response.IsSuccessStatusCode, "读取防伪令牌失败。");
        return await TokenAsync(response);
    }

    private static async Task<HttpResponseMessage> ReadPageAsync(HttpClient client, string path) => await client.GetAsync(path);

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, long topic, long invitation, string version, string token)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Version"] = version, ["Confirmed"] = "true", ["__RequestVerificationToken"] = token
        });
        return await client.PostAsync($"/topics/{topic}/invitations/{invitation}/remove", form);
    }

    private static (string Id, string Version) RemoveForm(string html, long topic, long invitation)
    {
        var pattern = $"action=\\\"/topics/{topic}/invitations/{invitation}/remove\\\"[^>]*>\\s*<input[^>]*name=\\\"Version\\\" value=\\\"([0-9A-F]{{16}})\\\"";
        var match = Regex.Match(html, pattern);
        Require(match.Success, "主指导进度缺少该联指的移除确认表单。");
        return (invitation.ToString(), match.Groups[1].Value);
    }
}
