using System.Net;
using System.Text.RegularExpressions;
using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Application.Batches;
using Graduation.Infrastructure.Applications;
using Graduation.Infrastructure.Authentication;
using Graduation.Infrastructure.Batches;
using Graduation.Infrastructure.Topics;
using Microsoft.Data.SqlClient;
using static AuthHttpClient;

internal static class WithdrawalHttpTests
{
    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var response = await client.PostAsync("/me/applications/1/withdraw", null);
        Require(response.StatusCode == HttpStatusCode.Unauthorized, $"匿名撤回应返回 401，实际 {(int)response.StatusCode}。");
        Console.WriteLine("PASS 匿名撤回返回 401");
    }

    public static async Task RunSqlAsync(string path)
    {
        var secrets = AuthSecrets.Read(path);
        var config = GraduationSqlConnection.ForCourseDatabase(secrets.ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "仅允许使用 Graduation_Test。");
        var (host, address, fixturePassword) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        var auth = new SqlAccountAuthStore(config.ConnectionString);
        async Task<SessionKey> Key(string name)
        {
            var login = await auth.FindLoginAsync(name, default);
            return new(login!.Account.Id, login.SessionVersion);
        }
        async Task<HttpClient> Login(string name)
        {
            var client = Create(address);
            using var login = await SignInAsync(client, name, name.StartsWith("fixture12-") ? fixturePassword : secrets.Passwords[name]);
            Require(login.StatusCode == HttpStatusCode.SeeOther, $"验收账号登录失败，实际 {(int)login.StatusCode}。");
            return client;
        }
        using var student = await Login("S03");
        using var other = await Login("S02");
        var batches = new SqlBatchStore(config.ConnectionString);
        var topics = new SqlTopicStore(config.ConnectionString);
        var admin = await Key("fixture12-admin");
        var lead = await Key("fixture12-lead");
        var options = await topics.OptionsAsync(lead, default);
        var major = options.Majors.Single(m => m.Name == "报名专业甲").Id;
        var year = checked((short)Enumerable.Range(2500, 100).First(y => !options.Batches.Any(b => b.Year == y)));
        var start = new DateTime(2020, 1, 1);
        var end = new DateTime(2099, 1, 1);
        var settings = new BatchSettings(year, start, end, end, end.AddDays(1), 2);
        await batches.SaveAsync(admin, null, null, settings, default);
        async Task<Batch> Current() => (await batches.ReadAsync(admin, null, year, 0, 1, default)).Batches.Single();
        var batch = await Current();
        async Task<long> Publish(string title) => await topics.PublishAsync(lead,
            batch.Id, new($"撤回验收{year}{title}", "撤回测试", "独立报名", 1, [major]), default);
        var a = await Publish("甲");
        var b = await Publish("乙");
        var c = await Publish("丙");
        await batches.SetRegistrationAsync(admin, batch.Id, batch.Version, true, default);
        var applications = new SqlApplicationStore(config.ConnectionString);
        var owner = await Key("S03");
        await applications.SubmitAsync(owner, a, "甲的个人陈述", null, default);
        await applications.SubmitAsync(owner, b, "乙的个人陈述", null, default);
        var list = $"/me/applications?year={year}";
        var filtered = list + "&q=甲&pageSize=10";
        using var mine = await student.GetAsync(filtered);
        var html = await HtmlAsync(mine);
        Require(html.Contains("剩余可报 0 份") && html.Contains("甲的个人陈述") && html.Contains("撤回报名") && html.Contains("不能再次报名"),
            $"{year} 本人待审应显示撤回和同题不可重报的确认提示。");
        Console.WriteLine($"PASS {year} 本人待审显示撤回确认");
        var (url, version) = WithdrawalForm(html);
        var token = await TokenAsync(mine);
        using var otherPage = await other.GetAsync(list);
        using var forbidden = await Withdraw(other, url, await TokenAsync(otherPage), version);
        Require(forbidden.StatusCode == HttpStatusCode.Forbidden && !(await HtmlAsync(forbidden)).Contains("甲的个人陈述"),
            "其他有权学生不得代撤或看到陈述。");
        using var noToken = await Withdraw(student, url, null, version);
        using var unconfirmed = await Withdraw(student, url, token, version, confirmed: false);
        using var malformed = await Withdraw(student, url, token, "AQ==");
        using var stale = await Withdraw(student, url, token, "AAAAAAAAAAA=");
        Require(noToken.StatusCode == HttpStatusCode.BadRequest && unconfirmed.StatusCode == HttpStatusCode.BadRequest
            && malformed.StatusCode == HttpStatusCode.BadRequest && stale.StatusCode == HttpStatusCode.Conflict
            && (await HtmlAsync(stale)).Contains("刷新"), "防伪、确认、版本格式或过期版本校验失败。");
        Require((await HtmlAsync(stale)).Contains("href=\"/me/applications?year="), "冲突后应能直接刷新报名列表。");
        Console.WriteLine("PASS 他人 403，缺防伪、未确认和错误版本长度 400，过期版本 409");

        using var withdrawn = await Withdraw(student, url, token, version);
        Require(withdrawn.StatusCode == HttpStatusCode.SeeOther, $"确认后应返回 303，实际 {(int)withdrawn.StatusCode}。");
        Require(Uri.UnescapeDataString(withdrawn.Headers.Location!.OriginalString) == filtered, "撤回后应保留学年、题名和每页条数。");
        using var history = await student.GetAsync(withdrawn.Headers.Location);
        var result = await HtmlAsync(history);
        Require(result.Contains("甲的个人陈述") && result.Contains("已撤回") && result.Contains("处理时间")
            && !result.Contains("撤回报名") && result.Contains("剩余可报 1 份"), "撤回后应保留陈述、时间并释放额度。");
        Console.WriteLine("PASS 本人确认撤回、保留筛选与历史、释放额度");
        async Task<MyApplication> FirstChoice() =>
            (await applications.MineAsync(owner, new(year, Q: "甲"), default)).Rows.Single();
        var closed = await FirstChoice();
        Require(closed.State == "Withdrawn" && closed.HandledAt >= closed.SubmittedAt
            && result.Contains(closed.HandledAt.Value.AddHours(8).ToString("yyyy-MM-dd HH:mm") + "（北京时间）"),
            "应显示数据库记录的撤回时间，忽略伪造时间。");
        using var replay = await Withdraw(student, url, token, version);
        using var processed = await Withdraw(student, url, token, Convert.ToBase64String(closed.Version));
        var unchanged = await FirstChoice();
        Require(replay.StatusCode == HttpStatusCode.Conflict && processed.StatusCode == HttpStatusCode.Conflict
            && closed.Version.SequenceEqual(unchanged.Version), "重放及用最新版本再撤已处理记录均不应写入。");
        Console.WriteLine("PASS 已撤回后旧版本重放、当前版本再撤均为 409，记录版本不变");

        async Task<HttpResponseMessage> Apply(long topic)
        {
            using var form = new FormUrlEncodedContent([new("statement", "改报申请"), new("__RequestVerificationToken", token)]);
            return await student.PostAsync($"/topics/{topic}/applications", form);
        }
        using var duplicate = await Apply(a);
        using var replacement = await Apply(c);
        Require(duplicate.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(duplicate)).Contains("不能重复报名")
            && replacement.StatusCode == HttpStatusCode.SeeOther, "撤回后原题禁报，应可改报丙。");
        var current = await Current();
        var past = new DateTime(2021, 1, 1);
        await batches.SaveAsync(admin, batch.Id, current.Version, settings with { RegEnd = past, ReviewStart = past, ReviewEnd = past.AddDays(1) }, default);
        Require((await Current()).RegistrationState == BatchWindowState.Ended, "批次应已截止。");
        using var expiredPage = await student.GetAsync(list + "&q=乙");
        var expired = await HtmlAsync(expiredPage);
        var (lateUrl, lateVersion) = WithdrawalForm(expired);
        using var late = await Withdraw(student, lateUrl, await TokenAsync(expiredPage), lateVersion);
        var final = await applications.MineAsync(owner, new(year), default);
        Require(late.StatusCode == HttpStatusCode.SeeOther && final.Total == 3
            && final.Rows.Count(r => r.State == "Withdrawn") == 2
            && final.Rows.Single(r => r.State == "Pending").Title.EndsWith("丙"), "截止后乙仍可撤回，丙应保留待审。");
        Console.WriteLine("PASS L=2 满额后撤甲，拒绝重报甲、允许改报丙，报名与审核截止后撤乙，最终仅丙待审");

        using var approved = await Login("fixture12-approved");
        using var page = await approved.GetAsync("/me/applications?year=2312");
        var admitted = await HtmlAsync(page);
        Require(admitted.Contains("class=\"Approved\"") && !admitted.Contains("撤回报名") && !admitted.Contains("办理退出")
            && !admitted.Contains("/exit"), "已通过记录不可由学生撤回或办理退出。");
        using var denied = await Withdraw(approved, url, await TokenAsync(page), version);
        Require(denied.StatusCode == HttpStatusCode.Forbidden, "无撤回权限应返回 403。");
        Console.WriteLine("PASS 已通过无撤回、退出操作，无撤回权限 403");

        using var connection = new SqlConnection(config.ConnectionString);
        await connection.OpenAsync();
        using var command = new SqlCommand("EXEC dbo.WithdrawApplication -1, 0, -1, 0x0000000000000000", connection);
        try
        {
            await command.ExecuteNonQueryAsync();
            throw new InvalidOperationException("撤回过程应拒绝无效会话。");
        }
        catch (SqlException e)
        {
            Require(e.Number == 51500, $"应先拒绝无效会话，实际 SQL {e.Number}。");
        }
        Console.WriteLine("PASS 撤回过程拒绝无效会话");
    }

    internal static (string Url, string Version) WithdrawalForm(string html)
    {
        var url = Regex.Match(html, "action=\"(/me/applications/[0-9]+/withdraw[^\"]*)\"").Groups[1].Value;
        var version = Regex.Match(html, "name=\"version\" value=\"([^\"]+)\"").Groups[1].Value;
        Require(url.Length > 0 && version.Length > 0, "缺少撤回表单或版本。");
        return (url, version);
    }

    internal static async Task<HttpResponseMessage> Withdraw(HttpClient client, string url, string? token, string version,
        bool confirmed = true)
    {
        var fields = new Dictionary<string, string> { ["version"] = version,
            ["id"] = "-1", ["StudentId"] = "-1", ["State"] = "Approved", ["WithdrawnAt"] = "2000-01-01" };
        if (confirmed) fields["confirmed"] = "true";
        if (token != null) fields["__RequestVerificationToken"] = token;
        using var form = new FormUrlEncodedContent(fields);
        return await client.PostAsync(url, form);
    }
}
