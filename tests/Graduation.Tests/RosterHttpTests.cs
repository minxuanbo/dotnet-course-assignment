using System.Net;
using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Infrastructure.Applications;
using Graduation.Infrastructure.Topics;
using System.Text.RegularExpressions;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;
using static AuthHttpClient;

internal static class RosterHttpTests
{
    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var page = await client.GetAsync("/topics/1/applications");
        Require(page.StatusCode == HttpStatusCode.Redirect && page.Headers.Location?.AbsolutePath == "/login",
            $"匿名查看名单应跳转登录，实际 {(int)page.StatusCode}。");
        using var post = await client.PostAsync("/topics/1/applications/1/reject", null);
        Require(post.StatusCode == HttpStatusCode.Unauthorized, $"匿名审核应返回 401，实际 {(int)post.StatusCode}。");
        using var approve = await client.PostAsync("/topics/1/applications/1/approve", null);
        Require(approve.StatusCode == HttpStatusCode.Unauthorized, $"匿名通过应返回 401，实际 {(int)approve.StatusCode}。");
        Console.WriteLine("PASS 匿名查看名单跳转登录，匿名通过和不通过均返回 401");
    }

    public static async Task RunSqlAsync(string path)
    {
        var config = GraduationSqlConnection.ForCourseDatabase(AuthSecrets.Read(path).ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "只允许独立测试库。");
        using var db = new SqlConnection(config.ConnectionString);
        await db.OpenAsync();
        await DeniedAsync(db, "EXEC dbo.ReviewReject -1, 0, -1, -1, 0x0000000000000000");
        await DeniedAsync(db, "EXEC dbo.ApplicationRoster -1, 0, -1");
        Console.WriteLine("PASS 060 两个过程拒绝无效会话");
        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        async Task<HttpClient> Login(int number)
        {
            var client = Create(address);
            using var login = await SignInAsync(client, $"fixture14-{number}", password);
            Require(login.StatusCode == HttpStatusCode.SeeOther, $"独立身份 {number} 登录失败，实际 {(int)login.StatusCode}。");
            return client;
        }
        using var lead = await Login(0);
        using var joint = await Login(1);
        using var other = await Login(2);
        using var student = await Login(3);
        var full = await FindAsync(lead, "名单满额甲");
        using var detail = await lead.GetAsync(full);
        Require((await HtmlAsync(detail)).Contains($"href=\"{full}/applications\""), "详情应可进入本题报名名单。");
        foreach (var teacher in new[] { lead, joint })
        {
            using var page = await teacher.GetAsync(full + "/applications");
            Require(page.IsSuccessStatusCode, $"指导教师查名单应成功，实际 {(int)page.StatusCode}。");
            var html = await HtmlAsync(page);
            foreach (var value in new[] { "共 11 条", "fixture14-9", "名单学生9", "名单验收专业", "待审陈述9",
                "2020-01-02 08:00", "未填写理由", "已被其他课题录取", "线下退出", "名单甲", "名单乙",
                ">待审核</span>", ">已通过</span>", ">已退出</span>", ">已撤回</span>", ">不通过</span>", ">失效</span>" })
                Require(html.Contains(value), $"名单缺少 {value}。");
            Require(!html.Contains("丙题私有陈述") && !html.Contains("名单他题丙"), "失效不能泄漏录取方。");
        }
        foreach (var denied in new[] { other, student })
            await ForbiddenAsync(denied, full + "/applications?q=名单&pageSize=10");
        await ForbiddenAsync(lead, "/topics/-1/applications");
        Console.WriteLine("PASS 主指导与联指同见 11 条六态记录，学生、第三人和未知课题均 403");
        var url = full + "/applications";
        using var first = await joint.GetAsync(url + "?q=名单验收专业&pageSize=10");
        var next = Regex.Match(await HtmlAsync(first), "href=\"([^\"]+)\">下一页").Groups[1].Value;
        Require(next.Length > 0, "11 条应有下一页。");
        using var last = await joint.GetAsync(next);
        var second = await HtmlAsync(last);
        Require(second.Contains("共 11 条") && second.Contains("上一页") && second.Contains("第 2 页")
            && Regex.Matches(second, "<article").Count == 1, "下一页应只显示 1 份。");
        using var one = await lead.GetAsync(url + "?q=名单学生9&state=Pending");
        var result = await HtmlAsync(one);
        Require(result.Contains("共 1 条") && result.Contains("待审陈述9") && !result.Contains("待审陈述10"),
            "姓名和状态联合检索。");
        using var none = await lead.GetAsync(url + "?q=fixture14-9&state=Exited");
        var empty = await HtmlAsync(none);
        Require(empty.Contains("没有符合条件的记录") && empty.Contains("清空筛选"), "无匹配须可清空。");
        using var invalid = await lead.GetAsync(url + "?state=bogus");
        Require(invalid.StatusCode == HttpStatusCode.BadRequest, "未知状态应拒绝。");
        Console.WriteLine("PASS 组合查询、10+1 分页、空态与非法筛选");
        var auth = new SqlAccountAuthStore(config.ConnectionString);
        async Task<SessionKey> Key(int n)
        {
            var login = await auth.FindLoginAsync($"fixture14-{n}", default);
            return new(login!.Account.Id, login.SessionVersion);
        }
        var leadKey = await Key(0);
        var applications = new SqlApplicationStore(config.ConnectionString);
        var closed = await FindAsync(lead, "名单审核截止");
        var fullId = long.Parse(full.Split('/')[2]);
        var closedId = long.Parse(closed.Split('/')[2]);
        var late = (await applications.RosterAsync(leadKey, closedId, new(), default)).Rows.Single();
        var pending = (await applications.RosterAsync(leadKey, fullId, new(Q:"fixture14-9"), default)).Rows.Single();
        using var latePage = await lead.GetAsync(closed + "/applications");
        var lateHtml = await HtmlAsync(latePage);
        Require(lateHtml.Contains("审核已结束") && !lateHtml.Contains("/reject"), "审核期外名单只读。");
        var token = await TokenAsync(one);
        using var outside = await RejectAsync(lead, closedId, late, token);
        Require(outside.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(outside)).Contains("审核期"),
            $"审核期外应拒绝，实际 {(int)outside.StatusCode}。");
        using var wrongPath = await RejectAsync(lead, closedId, pending, token);
        using var wrongRow = await RejectAsync(lead, fullId, late, token);
        using var unknown = await RejectAsync(lead, fullId, pending with { Id = -1 }, token);
        Require(new[] { wrongPath, wrongRow, unknown }.All(r => r.StatusCode == HttpStatusCode.Forbidden),
            "即使同一主指导也不能混用两题的路径及报名号。");
        using var stale = await RejectAsync(lead, fullId, pending with { Version = new byte[8] }, token);
        Require(stale.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(stale)).Contains("刷新名单"), "冲突应提示刷新。");
        Require(result.Contains($"action=\"{full}/applications/{pending.Id}/reject") && result.Contains(Convert.ToHexString(pending.Version)),
            "满额待审仍须可办理不通过。");
        using var rollback = new SqlCommand("""
            BEGIN TRANSACTION;
            EXEC dbo.ReviewReject @teacher,@session,@topic,@id,@version;
            ROLLBACK TRANSACTION;
            """, db);
        rollback.Parameters.AddWithValue("@teacher", leadKey.UserId);
        rollback.Parameters.AddWithValue("@session", leadKey.Version);
        rollback.Parameters.AddWithValue("@topic", fullId);
        rollback.Parameters.AddWithValue("@id", pending.Id);
        rollback.Parameters.AddWithValue("@version", pending.Version);
        await rollback.ExecuteNonQueryAsync();
        Console.WriteLine("PASS 已满仍可拒绝，审核期外 409，替换课题号或报名号 403，旧版本 409");

        var topics = new SqlTopicStore(config.ConnectionString);
        var studentKey = await Key(3);
        var jointKey = await Key(1);
        var marker = "fixture14-" + Guid.NewGuid().ToString("N");
        Console.WriteLine("本轮标记 " + marker);
        var options = await topics.OptionsAsync(leadKey, default);
        async Task<long> CreateChoice(string suffix)
        {
            var id = await topics.PublishAsync(leadKey, options.Batches.Single(b => b.Year == 2214).Id,
                new(marker + suffix, "名单测试", "方向", 1, [options.Majors.Single(m => m.Name == "名单验收专业").Id]), default);
            await applications.SubmitAsync(studentKey, id, "陈述" + suffix, null, default);
            return id;
        }
        var a = await CreateChoice("甲");
        var b = await CreateChoice("乙");
        var route = $"/topics/{a}/applications";
        var target = (await applications.RosterAsync(leadKey, a, new(), default)).Rows.Single();
        await topics.SendInvitationAsync(leadKey, a, jointKey.UserId, default);
        using var inbox = await joint.GetAsync("/me/invitations?q=" + marker);
        var invitation = await HtmlAsync(inbox);
        var accept = Regex.Match(invitation, @"/me/invitations/(\d+)/accept").Value;
        var version = Regex.Match(invitation, "name=\"Version\" value=\"([0-9A-F]{16})\"").Groups[1].Value;
        Require(accept.Length > 0 && version.Length == 16 && invitation.Contains("待响应"), "应收到待响应邀请。");
        var jointToken = await TokenAsync(inbox);
        await ForbiddenAsync(joint, route);
        using var early = await RejectAsync(joint, a, target, jointToken);
        Require(early.StatusCode == HttpStatusCode.Forbidden, "待响应教师即使持有真实报名号和版本也不得审核。");
        using var reply = new FormUrlEncodedContent(new Dictionary<string,string>
            { ["Version"] = version, ["__RequestVerificationToken"] = jointToken });
        using var accepted = await joint.PostAsync(accept, reply);
        using var roster = await joint.GetAsync(route + "?q=fixture14&pageSize=10");
        var rosterHtml = await HtmlAsync(roster);
        Require(accepted.StatusCode == HttpStatusCode.SeeOther && roster.IsSuccessStatusCode
            && rosterHtml.Contains("陈述甲") && rosterHtml.Contains("/reject"), "同一会话接受后应立即可审核。");
        await ForbiddenAsync(joint, $"/topics/{b}/applications");
        using var swap = await RejectAsync(joint, b, target, jointToken);
        Require(swap.StatusCode == HttpStatusCode.Forbidden, "接受甲不能访问乙。");
        Console.WriteLine("PASS #18 待响应 GET/POST 403，接受后本题可读，他题仍拒绝");
        using var tooLong = await RejectAsync(joint, a, target, jointToken, new string('甲', 501));
        using var noToken = await RejectAsync(joint, a, target, "");
        Require(tooLong.StatusCode == HttpStatusCode.BadRequest && noToken.StatusCode == HttpStatusCode.BadRequest,
            "超长理由和缺防伪令牌应拒绝。");
        const string reason = "方向暂不匹配";
        using var rejected = await RejectAsync(joint, a, target, jointToken, "  " + reason + "  ");
        var location = rejected.Headers.Location?.OriginalString;
        Require(rejected.StatusCode == HttpStatusCode.SeeOther && location?.StartsWith(route + "?") == true
            && location.Contains("fixture14") && location.Contains("pagesize=10", StringComparison.OrdinalIgnoreCase),
            $"审核成功应 303 并保留名单筛选，实际 {(int)rejected.StatusCode}，路径 {location}。");
        using var replay = await RejectAsync(lead, a, target, token, "覆盖");
        Require(replay.StatusCode == HttpStatusCode.Conflict, "已审核不可重放。");
        using var after = await joint.GetAsync(location);
        var history = await HtmlAsync(after);
        Require(history.Contains("名单乙 · 20") && history.Contains(reason) && !history.Contains("/reject")
            && history.Contains("已通过 0 / 1") && history.Contains("剩余 1 人"), "保留联指、时间与理由且不扣名额。");
        using var mine = await student.GetAsync("/me/applications?q=" + marker);
        var mineHtml = await HtmlAsync(mine);
        Require(mineHtml.Contains(reason) && mineHtml.Contains("处理时间") && mineHtml.Contains(">待审核</span>"),
            "学生本人见理由，另一个志愿仍待审。");
        var secondChoice = (await applications.RosterAsync(leadKey, b, new(), default)).Rows.Single();
        using var blank = await RejectAsync(lead, b, secondChoice, token, " \t　");
        using var both = await student.GetAsync("/me/applications?q=" + marker + "&state=Rejected");
        var completed = await HtmlAsync(both);
        Require(blank.StatusCode == HttpStatusCode.SeeOther && completed.Contains("共 2 条")
            && completed.Contains(reason) && completed.Contains("未填写理由"), "主指导留空理由后学生可见两份结果。");
        Console.WriteLine("PASS 联指拒绝、主指导留空、双端时间和原因、余量不减且他题未变、重放 409");
    }

    private static async Task<HttpResponseMessage> RejectAsync(HttpClient client, long topicId,
        RosterRow row, string token, string reason = "")
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Version"] = Convert.ToHexString(row.Version), ["Reason"] = reason, ["__RequestVerificationToken"] = token,
            ["topicId"] = "-1", ["applicationId"] = "-1", ["ReviewedBy"] = "-1"
        });
        return await client.PostAsync($"/topics/{topicId}/applications/{row.Id}/reject?q=fixture14&pageSize=10", form);
    }

    internal static async Task<string> FindAsync(HttpClient client, string title)
    {
        using var list = await client.GetAsync("/topics?q=" + title);
        var match = Regex.Match(await HtmlAsync(list), "href=\"(/topics/[0-9]+)");
        Require(match.Success, "未找到验收课题 " + title);
        return match.Groups[1].Value;
    }

    private static async Task ForbiddenAsync(HttpClient client, string url)
    {
        using var page = await client.GetAsync(url);
        var body = await HtmlAsync(page);
        Require(page.StatusCode == HttpStatusCode.Forbidden && !body.Contains("名单学生")
            && !body.Contains("陈述") && !body.Contains("共 "), $"越界应无数据，实际 {(int)page.StatusCode}。");
    }

    private static async Task DeniedAsync(SqlConnection db, string sql)
    {
        using var command = new SqlCommand(sql, db);
        try { await command.ExecuteNonQueryAsync(); }
        catch (SqlException e)
        {
            Require(e.Number == 51600, $"无权访问应拒绝，实际 SQL {e.Number}。");
            return;
        }
        throw new InvalidOperationException("无效会话不应访问名单或办理审核。");
    }
}
