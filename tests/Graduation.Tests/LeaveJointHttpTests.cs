using System.Data;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Graduation.Application.Authentication;
using Graduation.Application.Topics;
using Graduation.Infrastructure.Authentication;
using Graduation.Infrastructure.Topics;
using Microsoft.Data.SqlClient;
using static AuthHttpClient;
using static DiscoveryHttpTests;

internal static class LeaveJointHttpTests
{
    private const string Inbox = "/me/invitations";
    private const string AQuery = Inbox + "?q=退出验收甲题&pageSize=10";
    private const string BQuery = Inbox + "?q=退出验收乙题&pageSize=10";

    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var post = await client.PostAsync("/me/invitations/1/leave", null);
        Require(post.StatusCode == HttpStatusCode.Unauthorized, $"匿名退出联指应返回 401，实际 {(int)post.StatusCode}。");
        Console.WriteLine("PASS 匿名退出联指返回 401");
    }

    public static async Task RunSqlAsync(string path)
    {
        var config = GraduationSqlConnection.ForCourseDatabase(AuthSecrets.Read(path).ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "退出联指验收只允许 Graduation_Test。");
        var auth = new SqlAccountAuthStore(config.ConnectionString);
        var store = new SqlTopicStore(config.ConnectionString);
        var leadAccount = (await auth.FindLoginAsync("fixture46-0", default))!;
        var jointAccount = (await auth.FindLoginAsync("fixture46-1", default))!;
        var leadBAccount = (await auth.FindLoginAsync("fixture46-2", default))!;
        var disabled = (await auth.FindLoginAsync("fixture46-5", default))!;
        var mustChange = (await auth.FindLoginAsync("fixture46-6", default))!;
        var noPermission = (await auth.FindLoginAsync("fixture46-7", default))!;
        var leadKey = new SessionKey(leadAccount.Account.Id, leadAccount.SessionVersion);
        var jointKey = new SessionKey(jointAccount.Account.Id, jointAccount.SessionVersion);
        var a = (await FindTopicAsync(store, leadKey, "退出验收甲题")).Id;
        var b = (await FindTopicAsync(store, jointKey, "退出验收乙题")).Id;
        var aRow = (await store.InboxAsync(jointKey, new("退出验收甲题", 1, 20), default)).Rows.Single();
        var bRow = (await store.InboxAsync(jointKey, new("退出验收乙题", 1, 20), default)).Rows.Single();
        var cRow = (await store.InboxAsync(jointKey, new("退出验收待审题", 1, 20), default)).Rows.Single();
        var gRow = (await store.InboxAsync(leadKey, new("退出验收主指导", 1, 20), default)).Rows.Single();
        var d = (await FindTopicAsync(store, leadKey, "退出验收停用")).Id;
        var e = (await FindTopicAsync(store, leadKey, "退出验收改密")).Id;
        var f = (await FindTopicAsync(store, leadKey, "退出验收无权")).Id;
        var dRow = (await store.InvitationsAsync(leadKey, new(d, false, "", 1, 20), default)).Rows.Single();
        var eRow = (await store.InvitationsAsync(leadKey, new(e, false, "", 1, 20), default)).Rows.Single();
        var fRow = (await store.InvitationsAsync(leadKey, new(f, false, "", 1, 20), default)).Rows.Single();
        Require(aRow.State == "Accepted" && aRow.CanLeave && bRow.State == "Accepted" && bRow.CanLeave
            && cRow.State == "Waiting" && gRow.State == "Accepted" && !gRow.CanLeave,
            "夹具的接受、待响应及当前主指导状态不符。");

        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        using var lead = await LoginAsync(address, "fixture46-0", password);
        using var joint = await LoginAsync(address, "fixture46-1", password);
        using var leadB = await LoginAsync(address, "fixture46-2", password);
        using var student = await LoginAsync(address, "fixture46-3", password);
        using var jointSecond = await LoginAsync(address, "fixture46-1", password);
        var leadToken = await WorkspaceTokenAsync(lead);
        var jointToken = await WorkspaceTokenAsync(joint);
        var secondToken = await WorkspaceTokenAsync(jointSecond);
        var leadBToken = await WorkspaceTokenAsync(leadB);
        var studentToken = await WorkspaceTokenAsync(student);

        using var rosterResponse = await joint.GetAsync($"/topics/{a}/applications");
        var beforeRoster = await HtmlAsync(rosterResponse);
        Require(rosterResponse.IsSuccessStatusCode && beforeRoster.Contains(">待审核</span>")
            && beforeRoster.Contains(">已通过</span>"), "退出前联指应能读取本题名单。");
        var pending = ActionForm(beforeRoster, a, "approve");
        var approved = ActionForm(beforeRoster, a, "exit");
        var beforeResult = await ReadAsync(student, "/me/result");
        var beforeAdvisees = await ReadAsync(joint, "/me/advisees?year=2646");
        Require(beforeResult.Contains("退出验收甲题") && beforeResult.Contains("退出主指导甲")
            && beforeResult.Contains("联合退出教师") && beforeAdvisees.Contains("共 1 条")
            && beforeAdvisees.Contains("退出学生甲"), "退出前学生与联指指导组应包含本人。");

        var initialInbox = await ReadAsync(joint, AQuery);
        var form = LeaveForm(initialInbox);
        Require(form == (aRow.Id.ToString(), Convert.ToHexString(aRow.Version)), "收件箱退出表单的编号或版本不符。");
        var acceptedTime = Regex.Match(initialInbox, "接受于 <time datetime=\"([^\"]+)\">").Groups[1].Value;
        Require(acceptedTime == "2020-01-02 09:02:03.123+08:00", $"接受时间显示错误：{acceptedTime}。");
        var ownLeadInbox = await ReadAsync(lead, Inbox + "?q=退出验收主指导");
        Require(ownLeadInbox.Contains("已接受") && !ownLeadInbox.Contains("/leave"), "主指导不得看到联指退出入口。");

        var malformed = await PostLeaveStatusAsync(joint, aRow.Id, "bad", jointToken);
        var unconfirmed = await PostLeaveStatusAsync(joint, aRow.Id, Convert.ToHexString(aRow.Version), jointToken, confirmed: false);
        var forged = await PostLeaveStatusAsync(joint, aRow.Id, Convert.ToHexString(aRow.Version), null);
        var stale = await PostLeaveStatusAsync(joint, aRow.Id, "0000000000000000", jointToken);
        var notMineLead = await PostLeaveStatusAsync(lead, aRow.Id, Convert.ToHexString(aRow.Version), leadToken);
        var notMinePeer = await PostLeaveStatusAsync(leadB, aRow.Id, Convert.ToHexString(aRow.Version), leadBToken);
        var studentDenied = await PostLeaveStatusAsync(student, aRow.Id, Convert.ToHexString(aRow.Version), studentToken);
        var leadOwn = await PostLeaveStatusAsync(lead, gRow.Id, Convert.ToHexString(gRow.Version), leadToken);
        var waiting = await PostLeaveStatusAsync(joint, cRow.Id, Convert.ToHexString(cRow.Version), jointToken);
        Require(malformed == HttpStatusCode.BadRequest && unconfirmed == HttpStatusCode.BadRequest
            && forged == HttpStatusCode.BadRequest && stale == HttpStatusCode.Conflict
            && notMineLead == HttpStatusCode.Forbidden && notMinePeer == HttpStatusCode.Forbidden
            && studentDenied == HttpStatusCode.Forbidden && leadOwn == HttpStatusCode.Forbidden
            && waiting == HttpStatusCode.Conflict,
            $"退出拒绝结果异常：{malformed}/{unconfirmed}/{forged}/{stale}/{notMineLead}/{notMinePeer}/{studentDenied}/{leadOwn}/{waiting}。");

        await using var db = new SqlConnection(config.ConnectionString);
        await db.OpenAsync();
        var codes = new
        {
            Lead = await CallLeaveAsync(db, leadAccount.Account.Id, leadAccount.SessionVersion, gRow.Id, gRow.Version),
            WrongActor = await CallLeaveAsync(db, leadBAccount.Account.Id, leadBAccount.SessionVersion, aRow.Id, aRow.Version),
            Disabled = await CallLeaveAsync(db, disabled.Account.Id, disabled.SessionVersion, dRow.Id, new byte[8]),
            MustChange = await CallLeaveAsync(db, mustChange.Account.Id, mustChange.SessionVersion, eRow.Id, new byte[8]),
            NoPermission = await CallLeaveAsync(db, noPermission.Account.Id, noPermission.SessionVersion, fRow.Id, new byte[8]),
            StaleSession = await CallLeaveAsync(db, jointAccount.Account.Id, jointAccount.SessionVersion + 1, aRow.Id, aRow.Version),
            Waiting = await CallLeaveAsync(db, jointAccount.Account.Id, jointAccount.SessionVersion, cRow.Id, cRow.Version),
            StaleVersion = await CallLeaveAsync(db, jointAccount.Account.Id, jointAccount.SessionVersion, aRow.Id, new byte[8]),
            ShortVersion = await CallLeaveAsync(db, jointAccount.Account.Id, jointAccount.SessionVersion, aRow.Id, new byte[7])
        };
        Require(codes is { Lead: 51700, WrongActor: 51700, Disabled: 51700, MustChange: 51700, NoPermission: 51700,
            StaleSession: 51700, Waiting: 51801, StaleVersion: 51801, ShortVersion: 51801 },
            $"过程权限或版本保护异常：{codes}。");
        Console.WriteLine("PASS 非本人、无权限、停用、改密、旧会话和当前主指导均 51700，待审与非匹配 RV 均 51801");

        var secondInbox = await ReadAsync(jointSecond, AQuery);
        Require(LeaveForm(secondInbox) == form, "两个独立会话应读取相同退出版本。");
        var race = await Task.WhenAll(
            PostLeaveAsync(joint, aRow.Id, form.Version, jointToken),
            PostLeaveAsync(jointSecond, aRow.Id, form.Version, secondToken));
        using var first = race[0];
        using var second = race[1];
        var success = first.StatusCode == HttpStatusCode.SeeOther ? first : second;
        var conflict = first.StatusCode == HttpStatusCode.Conflict ? first : second;
        Require(success.StatusCode == HttpStatusCode.SeeOther && conflict.StatusCode == HttpStatusCode.Conflict
            && (first.StatusCode, second.StatusCode) is (HttpStatusCode.SeeOther, HttpStatusCode.Conflict)
                or (HttpStatusCode.Conflict, HttpStatusCode.SeeOther),
            $"并发退出应一成一败，实际 {(int)first.StatusCode} / {(int)second.StatusCode}。");
        var location = success.Headers.Location?.ToString();
        Require(location?.StartsWith(Inbox + "?") == true && location.Contains("pageSize=10", StringComparison.OrdinalIgnoreCase),
            $"退出成功应保留收件箱筛选：{location}。");
        var winnerToken = first.StatusCode == HttpStatusCode.SeeOther ? jointToken : secondToken;
        using var replay = await PostLeaveAsync(first.StatusCode == HttpStatusCode.SeeOther ? joint : jointSecond,
            aRow.Id, form.Version, winnerToken);
        Require(replay.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(replay)).Contains("刷新收件箱"),
            "旧退出表单重放应返回 409 且提供刷新入口。");
        Console.WriteLine("PASS 双会话并发退出 303 + 409，旧表单重放 409");

        var afterInbox = await ReadAsync(joint, AQuery);
        Require(afterInbox.Contains("已结束") && !afterInbox.Contains("/leave")
            && afterInbox.Contains("接受于") && afterInbox.Contains("结束于")
            && afterInbox.Contains("办理人：联合退出教师") && afterInbox.Contains("原因：本人退出联合指导"),
            "结束后收件箱应保留接受与结束历史并移除退出入口。");
        var afterAcceptedTime = Regex.Match(afterInbox, "接受于 <time datetime=\"([^\"]+)\">").Groups[1].Value;
        var endedTime = Regex.Match(afterInbox, "结束于 <time datetime=\"([^\"]+)\">").Groups[1].Value;
        Require(afterAcceptedTime == acceptedTime
            && DateTimeOffset.TryParse(endedTime, CultureInfo.InvariantCulture, DateTimeStyles.None, out var ended)
            && ended > DateTimeOffset.Parse(acceptedTime, CultureInfo.InvariantCulture),
            $"接受时间须保留原值且早于结束时间：{afterAcceptedTime} / {endedTime}。");
        var progress = await ReadAsync(lead, $"/topics/{a}/invitations");
        Require(progress.Contains("已结束") && progress.Contains("联合退出教师")
            && !progress.Contains("已接受") && !progress.Contains("已取消"), "主指导进度应显示已结束。");
        var candidates = await ReadAsync(lead, $"/topics/{a}/candidates?q=fixture46-1");
        Require(candidates.Contains("共 1 条") && candidates.Contains("联合退出教师"), "已结束记录不应永久占用重邀名额。");

        using var oldApprove = await PostReviewAsync(joint, a, pending.Id, "approve", pending.Version, jointToken, "");
        using var oldReject = await PostReviewAsync(joint, a, pending.Id, "reject", pending.Version, jointToken, "旧页面拒绝");
        using var oldExit = await PostReviewAsync(joint, a, approved.Id, "exit", approved.Version, jointToken, "旧页面退出");
        using var forbiddenDetails = await joint.GetAsync($"/topics/{a}");
        using var forbiddenRoster = await joint.GetAsync($"/topics/{a}/applications");
        Require(oldApprove.StatusCode == HttpStatusCode.Forbidden && oldReject.StatusCode == HttpStatusCode.Forbidden
            && oldExit.StatusCode == HttpStatusCode.Forbidden && forbiddenDetails.StatusCode == HttpStatusCode.Forbidden
            && forbiddenRoster.StatusCode == HttpStatusCode.Forbidden
            && !(await HtmlAsync(forbiddenDetails)).Contains("退出验收甲题")
            && !(await HtmlAsync(forbiddenRoster)).Contains("退出学生"),
            "退出后旧页面三项写入及刷新详情、名单均应 403 且不泄露数据。");
        var catalog = await ReadAsync(joint, "/topics?q=退出验收甲题");
        Require(catalog.Contains("共 0 条") && !Regex.IsMatch(catalog, $"""href="/topics/{a}(?:/|")"""),
            "退出后目录不得再展示甲题。");
        var afterResult = await ReadAsync(student, "/me/result");
        Require(afterResult.Contains("<dt>联合指导</dt><dd>—</dd>") && !afterResult.Contains("联合退出教师"),
            "学生指导组应同步移除退出联指。");
        var afterAdvisees = await ReadAsync(joint, "/me/advisees?year=2646");
        Require(!afterAdvisees.Contains("退出验收甲题") && !afterAdvisees.Contains("退出学生甲"), "联指指导名单应移除甲题学生。");
        var leadDetails = await ReadAsync(lead, $"/topics/{a}");
        Require(leadDetails.Contains("<dt>主指导</dt><dd>退出主指导甲</dd>")
            && leadDetails.Contains("<dt>联合指导</dt><dd>—</dd>") && !leadDetails.Contains("联合退出教师"),
            "主指导仍保留，学生可见指导组不再包含退出联指。");
        Console.WriteLine("PASS 刷新后失去权限及目录可见性，旧页三写入 403，学生指导组同步更新");

        var otherCatalog = await ReadAsync(joint, "/topics?q=退出验收乙题");
        var otherInbox = await ReadAsync(joint, BQuery);
        using var otherRosterResponse = await joint.GetAsync($"/topics/{b}/applications");
        var otherRoster = await HtmlAsync(otherRosterResponse);
        Require(otherCatalog.Contains("共 1 条") && otherCatalog.Contains("退出验收乙题")
            && otherInbox.Contains("已接受") && !otherInbox.Contains("已结束") && otherInbox.Contains("退出联合指导")
            && otherRosterResponse.IsSuccessStatusCode && otherRoster.Contains(">待审核</span>"),
            "退出甲题后乙题的目录、关系、退出入口和管理权限应保持。");
        var bPending = ActionForm(otherRoster, b, "reject");
        using (var rejected = await PostReviewAsync(joint, b, bPending.Id, "reject", bPending.Version, jointToken, "其他课题正常办理"))
        {
            Require(rejected.StatusCode == HttpStatusCode.SeeOther, $"乙题审核返回 {(int)rejected.StatusCode}。");
        }
        Require((await ReadAsync(joint, $"/topics/{b}/applications")).Contains("其他课题正常办理"), "乙题办理结果应保存。");
        Console.WriteLine("PASS 其他课题关系与管理不受影响，乙题仍可办理");

        await using (var withdraw = db.CreateCommand())
        {
            withdraw.CommandText = """
                UPDATE dbo.Topic SET State = 'Withdrawn', WithdrawnBy = @Lead, WithdrawnAt = SYSUTCDATETIME(),
                    WithdrawReason = N'撤回后拒绝退出验收'
                WHERE Id = @Topic AND State = 'Published';
                """;
            withdraw.Parameters.Add("@Lead", SqlDbType.BigInt).Value = leadBAccount.Account.Id;
            withdraw.Parameters.Add("@Topic", SqlDbType.BigInt).Value = b;
            Require(await withdraw.ExecuteNonQueryAsync() == 1, "撤回乙题夹具更新失败。");
        }
        var afterWithdrawInbox = await store.InboxAsync(jointKey, new("退出验收乙题", 1, 20), default);
        Require(!afterWithdrawInbox.Rows.Single().CanLeave && !(await ReadAsync(joint, BQuery)).Contains("/leave"),
            "已撤回课题的收件箱不得再提供联指退出入口。");
        var deniedSql = await CallLeaveAsync(db, jointAccount.Account.Id, jointAccount.SessionVersion,
            bRow.Id, bRow.Version);
        using var deniedHttp = await PostLeaveAsync(joint, bRow.Id, Convert.ToHexString(bRow.Version), jointToken);
        await using var stateCommand = db.CreateCommand();
        stateCommand.CommandText = "SELECT State FROM dbo.Invitation WHERE Id = @Id";
        stateCommand.Parameters.Add("@Id", SqlDbType.BigInt).Value = bRow.Id;
        var untouchedState = await stateCommand.ExecuteScalarAsync();
        Require(deniedSql == 51700 && deniedHttp.StatusCode == HttpStatusCode.Forbidden
            && Equals(untouchedState, "Accepted"),
            $"已撤回课题必须拒绝 LeaveJoint：SQL {deniedSql}，HTTP {(int)deniedHttp.StatusCode}。");
        Console.WriteLine("PASS 撤回课题后隐藏退出入口，LeaveJoint 直调与旧页面均拒绝且关系不变");
    }

    private record TopicRef(long Id, string Title);

    private static async Task<TopicRef> FindTopicAsync(SqlTopicStore store, SessionKey actor, string title)
    {
        var row = (await store.BrowseAsync(actor, new TopicFilter(Q: title, PageSize: 20), default)).Rows
            .Single(item => item.Title == title);
        return new(row.Id, row.Title);
    }

    private static async Task<HttpClient> LoginAsync(Uri address, string login, string password)
    {
        var client = Create(address);
        using var response = await SignInAsync(client, login, password);
        Require(response.StatusCode == HttpStatusCode.SeeOther, $"{login} 登录返回 {(int)response.StatusCode}。");
        return client;
    }

    private static async Task<string> WorkspaceTokenAsync(HttpClient client)
    {
        using var page = await client.GetAsync("/workspace");
        Require(page.IsSuccessStatusCode, "读取防伪令牌失败。");
        return await TokenAsync(page);
    }

    private static (string Id, string Version) LeaveForm(string html)
    {
        var id = Regex.Match(html, @"/me/invitations/(\d+)/leave");
        var version = Regex.Match(html, "name=\"Version\" value=\"([0-9A-F]{16})\"");
        Require(id.Success && version.Success, "已接受邀请缺少退出表单。");
        return (id.Groups[1].Value, version.Groups[1].Value);
    }

    private static (string Id, string Version) ActionForm(string html, long topic, string action)
    {
        var form = Regex.Match(html,
            $@"action=""/topics/{topic}/applications/(\d+)/{action}(?:\?[^""]*)?""[^>]*>\s*<input[^>]*name=""Version"" value=""([0-9A-F]+)""");
        Require(form.Success, $"名单缺少 {action} 表单。");
        return (form.Groups[1].Value, form.Groups[2].Value);
    }

    private static async Task<HttpResponseMessage> PostLeaveAsync(HttpClient client, long id, string version, string token) =>
        await PostLeaveAsync(client, id, version, token, confirmed: true);

    private static async Task<HttpResponseMessage> PostLeaveAsync(HttpClient client, long id, string version,
        string? token, bool confirmed)
    {
        var fields = new Dictionary<string, string> { ["Version"] = version, ["Confirmed"] = confirmed.ToString() };
        if (token is not null) fields["__RequestVerificationToken"] = token;
        using var form = new FormUrlEncodedContent(fields);
        return await client.PostAsync($"{Inbox}/{id}/leave?q=退出验收甲题&page=1&pageSize=10", form);
    }

    private static async Task<HttpStatusCode> PostLeaveStatusAsync(HttpClient client, long id, string version,
        string? token, bool confirmed = true)
    {
        using var response = await PostLeaveAsync(client, id, version, token, confirmed);
        return response.StatusCode;
    }

    private static async Task<HttpResponseMessage> PostReviewAsync(HttpClient client, long topic, string applicationId,
        string action, string version, string token, string reason)
    {
        var fields = new Dictionary<string, string>
        {
            ["Version"] = version, ["Confirmed"] = "true", ["__RequestVerificationToken"] = token
        };
        if (action is "exit" or "reject") fields["Reason"] = reason;
        using var form = new FormUrlEncodedContent(fields);
        return await client.PostAsync($"/topics/{topic}/applications/{applicationId}/{action}", form);
    }

    private static async Task<int> CallLeaveAsync(SqlConnection db, long userId, int sessionVersion,
        long invitationId, byte[] version)
    {
        await using var command = db.CreateCommand();
        command.CommandText = "dbo.LeaveJoint";
        command.CommandType = CommandType.StoredProcedure;
        command.Parameters.Add("@UserId", SqlDbType.BigInt).Value = userId;
        command.Parameters.Add("@SessionVersion", SqlDbType.Int).Value = sessionVersion;
        command.Parameters.Add("@InvitationId", SqlDbType.BigInt).Value = invitationId;
        command.Parameters.Add("@Version", SqlDbType.VarBinary, -1).Value = version;
        try
        {
            await command.ExecuteNonQueryAsync();
            return 0;
        }
        catch (SqlException error)
        {
            return error.Number;
        }
    }
}
