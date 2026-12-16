using System.Net;
using Graduation.Application.Authentication;
using Graduation.Infrastructure.Authentication;
using Microsoft.Extensions.Configuration;
using static AuthHttpClient;
using static AuthSqlHttpTests;
using static RoleHttpTests;

internal static partial class UserHttpTests
{
    private static async Task AccessAsync(HttpClient admin, Uri address, AuthSecrets secrets,
        AuthSqlHttpTests.PasswordTestLogs logs, IConfiguration configuration, string fixture)
    {
        var accounts = new SqlAccountAuthStore(secrets.ConnectionString);
        var password = secrets.Passwords["T01"];
        async Task<HttpClient> Login(int n)
        {
            var client = Create(address);
            using var response = await SignInAsync(client, $"{fixture}-{n}", password);
            Require(response.Headers.Location?.OriginalString == "/workspace", $"#24 身份 {n} 无法进入工作区。");
            return client;
        }

        using var lead = await Login(0);
        using var other = await Login(1);
        var a = await RosterHttpTests.FindAsync(lead, "边界甲");
        var b = await RosterHttpTests.FindAsync(other, "边界乙");
        var catalog = await ReadAsync(other, "/topics?pageSize=10");
        var advisees = await ReadAsync(other, "/me/advisees?pageSize=10");
        Require(catalog.Contains("共 1 条") && catalog.Contains("边界乙专业") && catalog.Contains("边界教师1")
            && advisees.Contains("共 1 条") && advisees.Contains("边界乙") && advisees.Contains($"{fixture}-6"),
            "乙主指导的目录、筛选和指导结果应各自仅有乙。");
        foreach (var marker in new[] { "边界甲", "边界教师0", "边界教师2", $"{fixture}-4", $"{fixture}-5", "边界学生5" })
            Require(!catalog.Contains(marker) && !advisees.Contains(marker), "目录或指导结果泄露甲记录。");

        foreach (var url in new[] { a, a + "/applications", a + "/candidates", a + "/invitations",
            a + "/edit", "/me/advisees?topicId=" + a.Split('/').Last() })
        {
            using var denied = await other.GetAsync(url);
            await DeniedAsync(denied, "乙主指导 GET " + url);
        }
        Console.WriteLine("PASS X09 乙主指导目录、筛选、指导结果仅乙，跨题读取均为 403 且无目标数据");

        using var joint = await Login(2);
        using var waiting = await Login(3);
        using var pending = await Login(4);
        using var admitted = await Login(5);
        var roster = a + "/applications";
        var before = await ReadAsync(lead, roster);
        var inbox = await ReadAsync(waiting, "/me/invitations");
        Require(before.Contains("共 2 条") && before.Contains("已通过 1 / 2") && before.Contains("边界甲陈述4")
            && before.Contains("边界甲陈述5") && inbox.Contains("边界甲") && inbox.Contains("待响应")
            && !inbox.Contains("边界学生") && !inbox.Contains("陈述"), "甲初始名单或本人邀请摘要不符。");
        using var noRoster = await waiting.GetAsync(roster);
        await DeniedAsync(noRoster, "待响应者查名单");
        var candidate = InvitationHttpTests.CandidateId(await ReadAsync(lead, a + $"/candidates?q={fixture}-1"));
        using var send = await InvitationHttpTests.SendAsync(joint, a, candidate, (await ReadFormAsync(joint, "/workspace")).Token);
        await DeniedAsync(send, "联指增派指导教师");

        var review = Row(before, $"{fixture}-4");
        var exit = Row(before, $"{fixture}-5");
        foreach (var (client, topic) in new[] { (other, a), (other, b), (waiting, a) })
        {
            var token = (await ReadFormAsync(client, "/workspace")).Token;
            foreach (var action in new[] { "approve", "reject", "exit" })
            {
                var row = action == "exit" ? exit : review;
                var url = $"{topic}/applications/{row.Id}/{action}";
                using var response = await SubmitAsync(client, url, new(token, row.Version),
                    ("Confirmed", "true"), ("Reason", "已线下确认"));
                await DeniedAsync(response, "跨题或待响应 POST " + url);
            }
        }
        var result = await ReadAsync(admitted, "/me/result");
        Require(result.Contains("边界甲") && !result.Contains("/exit"), "已通过学生应有归属且无退出入口。");
        var studentForm = await ReadFormAsync(admitted, "/me/applications");
        using var selfExit = await SubmitAsync(admitted, $"{roster}/{exit.Id}/exit", studentForm with { Version = exit.Version },
            ("Confirmed", "true"), ("Reason", "已线下确认"));
        await DeniedAsync(selfExit, "学生本人退出");
        var mine = await ReadAsync(pending, "/me/applications");
        var (withdraw, version) = WithdrawalHttpTests.WithdrawalForm(mine);
        using var cross = await WithdrawalHttpTests.Withdraw(admitted, withdraw, studentForm.Token, version);
        await DeniedAsync(cross, "学生代撤");
        var target = await accounts.FindLoginAsync($"{fixture}-5", default);
        var forged = $"?studentId={target!.Account.Id}&userId={target.Account.Id}&studentNo={fixture}-5";
        var history = await ReadAsync(pending, "/me/applications" + forged);
        var unmatched = await ReadAsync(pending, "/me/result" + forged);
        Require(history.Contains("边界甲陈述4") && !history.Contains("边界甲陈述5") && unmatched.Contains("尚未匹配")
            && !unmatched.Contains("边界甲"), "伪造学号不得改变本人报名和归属。");
        Console.WriteLine("PASS X09/X10 待响应仅见本人邀请，跨题、错配路径、联指增派、学生退出与代撤 403，冒名查询仅见本人");

        var approve = $"{roster}/{review.Id}/approve";
        using var noToken = await lead.PostAsync(approve, new FormUrlEncodedContent(new Dictionary<string,string>
            { ["Version"] = review.Version, ["Confirmed"] = "true" }));
        Require(noToken.StatusCode == HttpStatusCode.BadRequest && (await HtmlAsync(noToken)).Contains("请刷新页面"),
            "合法主指导缺令牌应返回 400 并提示刷新。");
        var member = await accounts.FindLoginAsync($"{fixture}-2", default);
        await RevokeReviewAsync(admin, joint, $"/users/{member!.Account.Id}/roles", roster, approve, review.Version);
        var after = await ReadAsync(lead, roster);
        Require(Row(after, $"{fixture}-4") == review && Row(after, $"{fixture}-5") == exit && after.Contains("共 2 条") && after.Contains("已通过 1 / 2")
            && (await ReadAsync(lead, a + "/invitations")).Contains("共 2 条")
            && TopicChangeHttpTests.Version(await ReadAsync(waiting, "/me/invitations")) == TopicChangeHttpTests.Version(inbox),
            "拒绝后甲的报名版本、人数或邀请变化。");
        Console.WriteLine("PASS N03 缺令牌 400，撤权后旧表单 403，恢复权限后原会话 200，报名 RV、名额、邀请数及待响应 RV 不变");

        await SessionsAsync(admin, address, accounts, password, logs, configuration, fixture);
    }

    private static async Task SessionsAsync(HttpClient admin, Uri address, IAccountAuthStore accounts, string password,
        PasswordTestLogs logs, IConfiguration configuration, string fixture)
    {
        using var first = Create(address);
        using var second = Create(address);
        async Task<string[]> Tickets(string login, string secret, string destination = "/workspace")
        {
            var tickets = new List<string>();
            foreach (var client in new[] { first, second })
            {
                using var signedIn = await SignInAsync(client, login, secret);
                Require(signedIn.Headers.Location?.OriginalString == destination, "登录后去向不符。");
                tickets.Add(AuthCookie(signedIn));
            }
            Require(tickets[0] != tickets[1], "两台客户端须持有独立票据。");
            return tickets.ToArray();
        }

        async Task Rejected(string action, params string[] tickets)
        {
            foreach (var ticket in tickets)
            {
                using var replay = await ReplayAsync(address, ticket);
                Require(replay.StatusCode == HttpStatusCode.Redirect && replay.Headers.Location?.AbsolutePath == "/login",
                    $"{action}后旧票据仍有效。");
            }
        }

        var student = $"{fixture}-6";
        var one = await accounts.FindLoginAsync(student, default);
        var two = await accounts.FindLoginAsync($"{fixture}-5", default);
        Require(one != null && two != null && one.PasswordHash != two.PasswordHash
            && AccountPasswords.Verify(one, password) && AccountPasswords.Verify(two, password)
            && !one.PasswordHash.Contains(password) && !two.PasswordHash.Contains(password), "同口令须分别加盐并可验证。");
        var active = await Tickets(student, password);
        await LogoutAndReplayAsync(first, address, "/workspace", active[0]);
        await Rejected("登出", active[1]);
        var enabled = await Tickets(student, password);
        using var editor = await admin.GetAsync("/users/new");
        var token = await TokenAsync(editor);
        async Task<HttpResponseMessage> Change(string name, long id, string action)
        {
            var row = await ReadAsync(admin, $"/users?q={name}&enabled={(action == "enable" ? "false" : "true")}");
            Require(row.Contains($"/users/{id}/{action}"), "管理动作未定位到本轮账号。");
            return await ChangeAsync(admin, $"/users/{id}/{action}", token, Version(row));
        }

        using var disabled = await Change(student, one!.Account.Id, "disable");
        Require(disabled.StatusCode == HttpStatusCode.SeeOther, "停用失败。");
        try
        {
            await Rejected("停用", enabled);
            using var denied = await SignInAsync(first, student, password);
            Require(denied.StatusCode == HttpStatusCode.Unauthorized, "停用后仍可登录。");
        }
        finally
        {
            using var restore = await Change(student, one.Account.Id, "enable");
            Require(restore.StatusCode == HttpStatusCode.SeeOther, "恢复测试学生失败。");
        }
        await Rejected("恢复启用", enabled);
        Console.WriteLine("PASS N04 同密码不同哈希，登出、停用及恢复后双票据均 302 转登录，停用登录 401");

        var login = $"T24-{Guid.NewGuid():N}"[..18];
        var teacher = DiscoveryHttpTests.Option(await HtmlAsync(editor), "教师");
        using var created = await SubmitAsync(admin, "/users", new(token, null),
            ("Login", login), ("DisplayName", login), ("EmployeeNo", login), ("RoleId", teacher));
        var initial = await ReadPasswordAsync(created);
        var account = await accounts.FindLoginAsync(login, default);
        var id = account!.Account.Id;
        try
        {
            var temporary = await Tickets(login, initial, "/account/password");
            using var blocked = await first.GetAsync("/workspace");
            Require(blocked.Headers.Location?.OriginalString == "/account/password", "临时口令只允许改密或登出。");
            using var write = await first.PostAsync("/topics", null);
            Require(write.StatusCode == HttpStatusCode.Forbidden && (await HtmlAsync(write)).Contains("修改密码"),
                "临时会话的写请求应返回 403 并提示修改密码。");
            var permanent = await ChangePasswordAsync(first, initial);
            await Rejected("改密", temporary);
            var current = await Tickets(login, permanent);
            using var reset = await Change(login, id, "reset");
            var replacement = await ReadPasswordAsync(reset);
            await Rejected("重置", current);
            using var forced = await SignInAsync(first, login, replacement);
            Require(forced.Headers.Location?.OriginalString == "/account/password", "重置后须首登改密。");
            await LogoutAndReplayAsync(first, address, "/account/password", AuthCookie(forced));
            var latest = await accounts.FindLoginAsync(login, default);
            var values = logs.Messages.Concat(configuration.AsEnumerable().Select(e => e.Value ?? ""))
                .Append(account.PasswordHash).Append(latest!.PasswordHash);
            Require(!logs.Messages.IsEmpty && AccountPasswords.Verify(latest, replacement)
                && !AccountPasswords.Verify(latest, permanent) && !AccountPasswords.Verify(latest, initial)
                && new[] { initial, permanent, replacement, password }.All(secret => !values.Any(v => v.Contains(secret))),
                "重置口令校验或口令保密性检查失败。");
            Console.WriteLine("PASS N04 临时口令限改密与登出，改密和重置均拒绝双旧票据，抽查哈希、应用配置及日志无口令明文");
        }
        finally
        {
            using var cleanup = await Change(login, id, "disable");
            Require(cleanup.StatusCode == HttpStatusCode.SeeOther, "停用本轮新账号失败。");
        }
    }

    private static (string Id, string Version) Row(string html, string student)
    {
        var row = html.Split("<article").Single(part => part.Contains($"{student} ·")).Split("</article>")[0];
        return (Capture(row, @"/applications/(\d+)/"), TopicChangeHttpTests.Version(row));
    }

    private static async Task RevokeReviewAsync(HttpClient admin, HttpClient joint, string roles, string roster, string approve, string version)
    {
        using var opened = await joint.GetAsync(roster);
        var page = await HtmlAsync(opened);
        Require(page.Contains(approve), "撤权前联指须能打开通过表单。");
        var form = new RoleForm(await TokenAsync(opened), version);
        using var editor = await admin.GetAsync(roles);
        var selected = await HtmlAsync(editor);
        var teacher = Capture(selected, """name="roleIds" value="(\d+)"[^>]*checked""");
        Selected(selected, teacher);
        var token = await TokenAsync(editor);
        using var revoke = await SubmitAsync(admin, roles, new(token, Version(selected)));
        Require(revoke.StatusCode == HttpStatusCode.SeeOther, "撤销联指角色失败。");
        try
        {
            using var stale = await SubmitAsync(joint, approve, form, ("Confirmed", "true"));
            await DeniedAsync(stale, "撤权后原联指提交已打开的审核页");
            using var denied = await joint.GetAsync(roster);
            await DeniedAsync(denied, "撤权后重查名单");
        }
        finally
        {
            using var restore = await SubmitAsync(admin, roles, new(token, Version(await ReadAsync(admin, roles))), ("roleIds", teacher));
            Require(restore.StatusCode == HttpStatusCode.SeeOther, "恢复本票联指原角色失败。");
        }
        Require((await ReadAsync(joint, roster)).Contains(approve), "恢复后旧会话应能再次审核。");
    }

    private static async Task DeniedAsync(HttpResponseMessage response, string action)
    {
        Require(response.StatusCode == HttpStatusCode.Forbidden, $"{action} 预期 403，实际 {(int)response.StatusCode}。");
        Require((await HtmlAsync(response)).Trim() == "当前账号无权访问该资源。", $"{action} 拒绝提示不明确或含目标数据。");
    }
}
