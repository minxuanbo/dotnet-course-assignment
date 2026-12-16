using System.Net;
using System.Text.RegularExpressions;
using Graduation.Infrastructure.Authentication;
using Graduation.Infrastructure.Applications;
using Graduation.Application.Applications;
using Microsoft.Data.SqlClient;
using static AuthHttpClient;

internal static class ApprovalHttpTests
{
    public static async Task RunSqlAsync(string path, bool exclusive)
    {
        var config = GraduationSqlConnection.ForCourseDatabase(AuthSecrets.Read(path).ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "仅限独立测试库。");
        using var db = new SqlConnection(config.ConnectionString);
        await db.OpenAsync();
        using var command = new SqlCommand("EXEC dbo.ReviewApprove -1,0,-1,-1,0x0000000000000000", db);
        try { await command.ExecuteNonQueryAsync(); throw new InvalidOperationException("无效会话不应通过。"); }
        catch (SqlException e) { Require(e.Number == 51600, $"应拒绝无效会话，实际 SQL {e.Number}。"); }
        Console.WriteLine("PASS 065 拒绝无效会话");

        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        async Task<HttpClient> Login(int n)
        {
            var client = Create(address);
            using var login = await SignInAsync(client, $"fixture15-{n}", password);
            Require(login.StatusCode == HttpStatusCode.SeeOther, $"fixture15-{n} 登录失败，HTTP {(int)login.StatusCode}。");
            return client;
        }
        using var lead = await Login(0);
        using var joint = await Login(1);
        using var other = await Login(2);
        var accounts = new SqlAccountAuthStore(config.ConnectionString);
        var store = new SqlApplicationStore(config.ConnectionString);
        async Task<RosterRow> Row(string url, int student, int teacher = 0)
        {
            var actor = (await accounts.FindLoginAsync($"fixture15-{teacher}", default))!;
            var roster = await store.RosterAsync(new(actor.Account.Id, actor.SessionVersion),
                long.Parse(url.Split('/')[2]), new(Q: $"fixture15-{student}"), default);
            return roster.Rows.Single();
        }
        var history = await Topic(lead, "曾通过");
        var before = await Page(lead, history + "/applications");
        Require(before.Contains("/approve") && before.Contains("其他待审报名将失效") && before.Contains("data-confirm"),
            "教师须可确认通过并看到联动后果。");
        Console.WriteLine("PASS 教师审核通过确认提示");
        var leadToken = await Token(lead);
        var jointToken = await Token(joint);
        using var previous = await Approve(lead, history, await Row(history, 7), token: leadToken);
        Require(previous.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(previous)).Contains("已有通过记录"),
            $"已退出仍须明确提示已有通过记录，实际 HTTP {(int)previous.StatusCode}。");
        Console.WriteLine("PASS 跨批次退出历史阻止通过 409");
        if (exclusive)
        {
            // One round per fresh fixture, only while Graduation_Test is reserved for this test.
            var otherToken = await Token(other);
            var a = await Topic(lead, "双审甲");
            var b = await Topic(other, "双审乙");
            var first = await Row(a, 8);
            var secondChoice = await Row(b, 8, 2);
            var last = await Topic(lead, "抢位");
            var s9 = await Row(last, 9);
            var s10 = await Row(last, 10);
            Require(new[] { first, secondChoice, s9, s10 }.All(r => r.State == "Pending"), "单轮夹具已使用。");
            await Race(Approve(lead, a, first, token: leadToken), Approve(other, b, secondChoice, token: otherToken));
            var pair = new[] { await Row(a, 8), await Row(b, 8, 2) };
            Require(pair.Count(x => x.State == "Approved") == 1
                && pair.Count(x => x.State == "Invalidated" && x.CloseReason == "已被其他课题录取") == 1, "同生双审结果异常。");
            Console.WriteLine("PASS X02 同生双审 303/409，一份通过，一份失效");

            await Race(Approve(lead, last, s9, token: leadToken), Approve(joint, last, s10, token: jointToken));
            var seats = new[] { await Row(last, 9), await Row(last, 10) };
            Require(seats.Count(x => x.State == "Approved") == 1 && seats.Count(x => x.State == "Pending") == 1
                && (await Page(lead, last)).Contains("剩余 0 人"), "抢位结果异常。");
            Console.WriteLine("PASS X03 抢最后一席 303/409，一份通过，一份待审");

            var target = await Topic(lead, "回滚");
            var skew = await Topic(lead, "时差");
            var pending = await Row(target, 6);
            var future = await Row(skew, 6);
            using var failure = await Approve(lead, target, pending, token: leadToken);
            Require(failure.StatusCode == HttpStatusCode.ServiceUnavailable, $"约束失败应回滚，实际 {(int)failure.StatusCode}。");
            Require((await Row(target, 6)).Version.SequenceEqual(pending.Version)
                && (await Row(skew, 6)).Version.SequenceEqual(future.Version), "联动失败不应改变任何版本。");
            Console.WriteLine("PASS X05 联动约束冲突 503，两份版本不变");
            using (var tx = db.BeginTransaction())
            {
                using var hold = new SqlCommand("""
                    DECLARE @result int;
                    EXEC @result = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
                        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 0;
                    SELECT @result;
                    """, db, tx);
                Require((int)(await hold.ExecuteScalarAsync())! >= 0, "测试连接未拿到写锁。");
                var timer = System.Diagnostics.Stopwatch.StartNew();
                using var busy = await Approve(lead, target, pending, token: leadToken);
                tx.Rollback();
                Require(busy.StatusCode == HttpStatusCode.ServiceUnavailable && timer.ElapsedMilliseconds >= 3000
                    && (await HtmlAsync(busy)).Contains("刷新名单"), "锁超时应返回 503 并提示刷新。");
                Console.WriteLine($"PASS X05 写锁超时 503，耗时 {timer.ElapsedMilliseconds} ms");
            }
            Require((await Row(target, 6)).Version.SequenceEqual(pending.Version)
                && (await Row(skew, 6)).Version.SequenceEqual(future.Version), "锁超时不应改变任何版本。");
            return;
        }

        var topic = await Topic(joint, "甲");
        var primary = await Row(topic, 3);
        var waiting = await Row(topic, 4);
        var closed = await Topic(lead, "过期");
        using var forbidden = await Approve(other, topic, waiting);
        using var wrong = await Approve(lead, closed, waiting, token: leadToken);
        Require(forbidden.StatusCode == HttpStatusCode.Forbidden && wrong.StatusCode == HttpStatusCode.Forbidden,
            "第三方和同主指导错配路径均须 403。");
        using var expired = await Approve(lead, closed, await Row(closed, 4), token: leadToken);
        using var stale = await Approve(lead, topic, waiting with { Version = new byte[8] }, token: leadToken);
        Require(expired.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(expired)).Contains("审核期")
            && stale.StatusCode == HttpStatusCode.Conflict, "审核过期、版本陈旧均须 409。");
        using var cancel = await Approve(lead, topic, waiting, false, leadToken);
        using var missing = await Approve(lead, topic, waiting, token: "");
        Require(cancel.StatusCode == HttpStatusCode.BadRequest && missing.StatusCode == HttpStatusCode.BadRequest,
            "未确认或无防伪令牌均须 400。");
        Console.WriteLine("PASS 越权及错配 403，过期及旧版本 409，未确认及无令牌 400");

        using var student = await Login(3);
        if (primary.State == "Pending")
        {
            Require((await Page(student, topic)).Contains("已报名 2 人 · 已通过 0 / 1 · 剩余 1 人"), "初始人数异常。");
            using var accepted = await Approve(joint, topic, primary, token: jointToken);
            var location = accepted.Headers.Location?.OriginalString;
            Require(accepted.StatusCode == HttpStatusCode.SeeOther && location?.StartsWith(topic + "/applications?") == true
                && location.Contains("fixture15") && location.Contains("pagesize=10", StringComparison.OrdinalIgnoreCase),
                $"通过应保留筛选并跳转，实际 HTTP {(int)accepted.StatusCode}。");
            Console.WriteLine("PASS 联指提交 303，保留筛选");
        }
        using var replay = await Approve(lead, topic, await Row(topic, 3), token: leadToken);
        using var full = await Approve(lead, topic, waiting, token: leadToken);
        Require(replay.StatusCode == HttpStatusCode.Conflict && full.StatusCode == HttpStatusCode.Conflict
            && (await HtmlAsync(full)).Contains("名额已满"), "已通过和已满应返回 409。");
        var after = await Page(joint, topic + "/applications");
        Require(after.Contains("录取教师1 · 20") && after.Contains(">待审核</span>") && after.Contains("/reject")
            && !after.Contains("/approve") && (await Page(student, topic)).Contains("已报名 2 人 · 已通过 1 / 1 · 剩余 0 人"),
            "满额后保留待审、拒绝入口及真实审核人。");
        using var fresh = await Login(5);
        using var submit = new FormUrlEncodedContent(new Dictionary<string,string>
            { ["Statement"] = "满额验证", ["__RequestVerificationToken"] = await Token(fresh) });
        using var denied = await fresh.PostAsync(topic + "/applications", submit);
        Require(denied.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(denied)).Contains("名额已满"), "满额禁报。");
        var mine = await Page(student, "/me/applications?q=录取验收");
        Require(mine.Contains(">已通过</span>") && mine.Contains(">已撤回</span>") && mine.Contains(">不通过</span>")
            && Regex.Matches(mine, "已被其他课题录取").Count == 2 && mine.Contains("已有通过记录"),
            "学生应见一份通过、两份失效、撤回与不通过历史。");
        var second = await Page(other, await Topic(other, "乙") + "/applications");
        Require(second.Contains("已被其他课题录取") && !second.Contains("录取验收甲") && !second.Contains("甲陈述3")
            && !second.Contains("TriggerId"), "他题教师仅见失效原因。");
        Console.WriteLine("PASS 跨批次两份失效、历史不变、双端可见范围、满额禁报禁通过、待审保留");
    }

    private static async Task Race(Task<HttpResponseMessage> a, Task<HttpResponseMessage> b)
    {
        var results = await Task.WhenAll(a, b);
        using var first = results[0];
        using var second = results[1];
        Require(results.Select(r => (int)r.StatusCode).Order().SequenceEqual([303, 409]),
            $"应一成一败，实际 {(int)first.StatusCode}/{(int)second.StatusCode}。");
    }

    private static async Task<HttpResponseMessage> Approve(HttpClient client, string topic, RosterRow row,
        bool confirmed = true, string? token = null)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string,string>
        {
            ["Version"] = Convert.ToHexString(row.Version), ["Confirmed"] = confirmed.ToString(),
            ["__RequestVerificationToken"] = token ?? await Token(client),
            ["TopicId"] = "-1", ["StudentId"] = "-1", ["ReviewedBy"] = "-1", ["Quota"] = "100"
        });
        return await client.PostAsync($"{topic}/applications/{row.Id}/approve?q=fixture15&pageSize=10", form);
    }

    private static async Task<string> Token(HttpClient client)
    {
        using var page = await client.GetAsync("/workspace");
        return await TokenAsync(page);
    }

    private static async Task<string> Page(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Require(response.IsSuccessStatusCode, $"GET {url} 返回 {(int)response.StatusCode}。");
        return await HtmlAsync(response);
    }

    private static async Task<string> Topic(HttpClient client, string name)
    {
        var list = await Page(client, "/topics?q=录取验收" + name);
        var match = Regex.Match(list, $"<td>录取验收{name}</td>.*?href=\"(/topics/[0-9]+)", RegexOptions.Singleline);
        Require(match.Success, $"未找到验收课题{name}。");
        return match.Groups[1].Value;
    }
}
