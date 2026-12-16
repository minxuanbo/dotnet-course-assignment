using System.Net;
using Graduation.Application.Applications;
using Graduation.Infrastructure.Applications;
using System.Text.RegularExpressions;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;
using static AuthHttpClient;

internal static class ExitHttpTests
{
    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var post = await client.PostAsync("/topics/1/applications/1/exit", null);
        Require(post.StatusCode == HttpStatusCode.Unauthorized, $"匿名办理退出应返回 401，实际 {(int)post.StatusCode}。");
        Console.WriteLine("PASS 匿名办理退出 401");
    }

    public static async Task RunSqlAsync(string path, bool race)
    {
        var config = GraduationSqlConnection.ForCourseDatabase(AuthSecrets.Read(path).ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "仅限独立测试库。");
        using var db = new SqlConnection(config.ConnectionString);
        await db.OpenAsync();
        using var command = new SqlCommand("EXEC dbo.RecordExit -1,0,-1,-1,0x0000000000000000,1,N'测试'", db);
        try { await command.ExecuteNonQueryAsync(); throw new InvalidOperationException("无效会话不应办理退出。"); }
        catch (SqlException e) { Require(e.Number == 51600, $"无效会话应拒绝，实际 SQL {e.Number}。"); }
        Console.WriteLine("PASS 070 拒绝无效会话");
        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        async Task<HttpClient> Login(int n)
        {
            var client = Create(address);
            using var login = await SignInAsync(client, $"fixture16-{n}", password);
            Require(login.StatusCode == HttpStatusCode.SeeOther, $"fixture16-{n} 登录失败，HTTP {(int)login.StatusCode}。");
            return client;
        }

        using var lead = await Login(0);
        var check = await Topic(lead, "校验");
        var account = (await new SqlAccountAuthStore(config.ConnectionString).FindLoginAsync("fixture16-0", default))!;
        var form = await Page(lead, check + "/applications");
        Require(form.Contains("/exit") && form.Contains("退出理由") && form.Contains("确认办理退出")
            && form.Contains("退出学生9（fixture16-9）") && form.Contains("《退出验收校验》")
            && form.Contains("线下沟通") && form.Contains("释放 1 个名额"), "缺少退出理由或二次确认信息。");
        Console.WriteLine("PASS 名单核对学号、姓名、课题、线下沟通和名额后果");

        using var dual = await Login(8);
        var self = await Topic(lead, "本人");
        Require(!(await Page(dual, self + "/applications")).Contains("/exit"), "兼任指导教师不应看到本人退出按钮。");

        var store = new SqlApplicationStore(config.ConnectionString);
        async Task<RosterRow> Row(string url, int n)
        {
            var roster = await store.RosterAsync(new(account.Account.Id, account.SessionVersion),
                long.Parse(url.Split('/')[2]), new(Q: $"fixture16-{n}"), default);
            return roster.Rows.Single();
        }
        var target = await Row(check, 9);
        using var other = await Login(2);
        using var student = await Login(3);
        using var foreign = await Post(other, check, target);
        using var mismatch = await Post(lead, self, target);
        using var personal = await Post(dual, self, await Row(self, 8));
        using var direct = await Post(student, check, target);
        Require(new[] { foreign, mismatch, personal, direct }.All(x => x.StatusCode == HttpStatusCode.Forbidden),
            $"非指导、错配、本人、学生须 403，实际 {(int)foreign.StatusCode}/{(int)mismatch.StatusCode}/{(int)personal.StatusCode}/{(int)direct.StatusCode}。");
        Console.WriteLine("PASS 非指导、错配路径、兼任联指本人、学生直调均 403");

        var token = await Token(lead);
        using var blank = await Post(lead, check, target, token, "　\n\t\u2003");
        using var over = await Post(lead, check, target, token, new string('退', 501));
        using var cancel = await Post(lead, check, target, token, confirmed: false);
        using var missing = await Post(lead, check, target, "");
        using var stale = await Post(lead, check, target with { Version = new byte[8] }, token);
        Require(new[] { blank, over, cancel, missing }.All(x => x.StatusCode == HttpStatusCode.BadRequest)
            && stale.StatusCode == HttpStatusCode.Conflict && (await Row(check, 9)).Version.SequenceEqual(target.Version),
            "无效理由、未确认、缺防伪、旧版本不得写入。");
        Console.WriteLine("PASS 空白、超长、未确认、缺防伪 400，旧版本 409，版本不变");

        var closed = await Topic(lead, "截止");
        var late = await Row(closed, 6);
        if (late.State == "Approved")
        {
            Require((await Page(lead, closed + "/applications")).Contains("/exit"), "审核期后仍须显示退出入口。");
            using var result = await Post(lead, closed, late, token);
            Require(result.StatusCode == HttpStatusCode.SeeOther, $"截止后退出应成功，实际 {(int)result.StatusCode}。");
        }
        var history = await Row(closed, 6);
        var details = await Page(lead, closed);
        using var fresh = await Login(5);
        using var blocked = await Submit(fresh, closed);
        Require(history is { State: "Exited", ExitTeacher: "退出教师0", ExitReason: "线下确认退出", ExitedAt: not null }
            && history.ReviewedAt == new DateTime(2020, 2, 2)
            && details.Contains("已截止") && details.Contains("剩余 1 人")
            && blocked.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(blocked)).Contains("当前未开放报名"),
            "截止后退出应保留原通过时间、恢复余量且拒绝新报。");
        Console.WriteLine("PASS X07 双窗口结束后退出，余量 1，截止禁报 409");

        var topic = await Topic(lead, "甲");
        var first = await Row(topic, 3);
        var waiting = await Row(topic, 4);
        if (race)
        {
            Require(first.State == "Pending" && waiting.State == "Pending", "X06 仅在新夹具上运行一次。");
            using var pending = await Post(lead, topic, first, token);
            Require(pending.StatusCode == HttpStatusCode.Conflict
                && (await Page(student, topic)).Contains("已报名 2 人 · 已通过 0 / 1 · 剩余 1 人"), "待审不可退出，初始计数应为 2/0/1。");
            using var accepted = await Post(lead, topic, first, token, action: "approve");
            Require(accepted.StatusCode == HttpStatusCode.SeeOther, "主指导通过失败。");
            first = await Row(topic, 3);
            using var full = await Submit(fresh, topic);
            var mine = await Page(student, "/me/applications");
            Require(first.State == "Approved" && first.ReviewedAt != null && !mine.Contains("/exit")
                && mine.Contains("已被其他课题录取") && mine.Contains(">已通过</span>")
                && full.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(full)).Contains("名额已满")
                && (await Page(student, topic)).Contains("已报名 2 人 · 已通过 1 / 1 · 剩余 0 人"), "满额、跨学年失效或学生入口异常。");
            Console.WriteLine("PASS V10 多专业联指 2/0/1 → 2/1/0，满额新报 409，跨年失效");

            using var joint = await Login(1);
            var jointToken = await Token(joint);
            var pair = await Task.WhenAll(Post(lead, topic, first, token), Post(joint, topic, first, jointToken));
            using var a = pair[0];
            using var b = pair[1];
            Require(pair.Select(r => (int)r.StatusCode).Order().SequenceEqual([303, 409]),
                $"X06 应一成一败，实际 {(int)a.StatusCode}/{(int)b.StatusCode}。");
            var location = pair.Single(r => r.StatusCode == HttpStatusCode.SeeOther).Headers.Location!.OriginalString;
            var exited = await Row(topic, 3);
            Require(location.Contains("fixture16") && location.Contains("pageSize=10", StringComparison.OrdinalIgnoreCase)
                && exited.ExitTeacher == (a.StatusCode == HttpStatusCode.SeeOther ? "退出教师0" : "退出教师1")
                && exited.ReviewedAt == first.ReviewedAt && exited.ExitedAt >= first.ReviewedAt
                && (await Page(student, topic)).Contains("已报名 1 人 · 已通过 0 / 1 · 剩余 1 人"), "原审核、办理人、筛选或余量异常。");
            Console.WriteLine($"PASS X06 主指导/联指 {(int)a.StatusCode}/{(int)b.StatusCode}，保留审核，退出后 1/0/1");
        }
        var saved = await Row(topic, 3);
        Require(saved is { State: "Exited", Reviewer: "退出教师0", ExitTeacher: not null, ExitedAt: not null,
            ExitReason: "线下确认退出" }, "需要先用新夹具运行 --x06。");
        using var repeat = await Post(lead, topic, saved, token, reason: "重放");
        Require(repeat.StatusCode == HttpStatusCode.Conflict && (await Row(topic, 3)).Version.SequenceEqual(saved.Version),
            "最新版本重放也须拒绝。");
        var list = await Page(student, "/me/applications");
        var next = await Topic(lead, "新题");
        var nextPage = await Page(student, next);
        using var retry = await Submit(student, next);
        Require(list.Contains(">已退出</span>") && list.Contains("线下确认退出") && !list.Contains("/exit")
            && !list.Contains(">已通过</span>") && !list.Contains(">待审核</span>") && list.Contains("已被其他课题录取")
            && nextPage.Contains("已有通过记录") && !nextPage.Contains("提交报名")
            && retry.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(retry)).Contains("已有通过记录"),
            "学生退出后必须保留失效历史及跨学年禁报。");
        Console.WriteLine("PASS 重放 409，学生已退出、原志愿失效、跨年新题无入口且直报 409");

        if (waiting.State == "Pending")
        {
            Require((await Page(fresh, topic)).Contains("提交报名"), "开放期退出后须允许新报。");
            using var added = await Submit(fresh, topic);
            Require(added.StatusCode == HttpStatusCode.SeeOther, "新生应能报名。");
            using var replace = await Post(lead, topic, waiting, token, action: "approve");
            Require(replace.StatusCode == HttpStatusCode.SeeOther, "应允许补录原待审学生。");
        }
        Require((await Row(topic, 4)).State == "Approved" && (await Row(topic, 5)).State == "Pending"
            && (await Page(student, topic)).Contains("已报名 2 人 · 已通过 1 / 1 · 剩余 0 人"), "补录后只占一席。");
        Console.WriteLine("PASS 开放后新生可报，主指导补录原待审生，余量 0");
    }

    private static async Task<string> Token(HttpClient client)
    {
        using var page = await client.GetAsync("/workspace");
        return await TokenAsync(page);
    }

    private static async Task<HttpResponseMessage> Post(HttpClient client, string topic, RosterRow row,
        string? token = null, string reason = "  线下确认退出  ", bool confirmed = true, string action = "exit")
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Version"] = Convert.ToHexString(row.Version), ["Confirmed"] = confirmed.ToString(),
            ["Reason"] = reason, ["__RequestVerificationToken"] = token ?? await Token(client),
            ["TopicId"] = "-1", ["StudentId"] = "-1", ["ExitedBy"] = "-1"
        });
        return await client.PostAsync($"{topic}/applications/{row.Id}/{action}?q=fixture16&pageSize=10", form);
    }

    private static async Task<HttpResponseMessage> Submit(HttpClient client, string topic)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string,string>
            { ["Statement"] = "独立测试", ["__RequestVerificationToken"] = await Token(client) });
        return await client.PostAsync(topic + "/applications", form);
    }

    private static async Task<string> Page(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Require(response.IsSuccessStatusCode, $"GET {url} 返回 {(int)response.StatusCode}。");
        return await HtmlAsync(response);
    }

    private static async Task<string> Topic(HttpClient client, string label)
    {
        var list = await Page(client, "/topics?q=退出验收" + label);
        var match = Regex.Match(list, $"<td>退出验收{label}</td>.*?href=\"(/topics/[0-9]+)", RegexOptions.Singleline);
        Require(match.Success, $"未找到退出验收{label}。");
        return match.Groups[1].Value;
    }
}
