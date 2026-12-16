using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Application.Batches;
using Graduation.Infrastructure.Applications;
using Graduation.Infrastructure.Authentication;
using Graduation.Infrastructure.Batches;
using Graduation.Infrastructure.Topics;
using static AuthHttpClient;

internal static class StatementHttpTests
{
    public static async Task RunSqlAsync(string path)
    {
        // StartAsync checks Graduation_Test before starting the HTTPS host.
        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        var connection = AuthSecrets.Read(path).ConnectionString;
        var auth = new SqlAccountAuthStore(connection);
        async Task<SessionKey> Key(string name)
        {
            var login = await auth.FindLoginAsync(name, default);
            return new(login!.Account.Id, login.SessionVersion);
        }
        async Task<HttpClient> Login(string name)
        {
            var client = Create(address);
            using var response = await SignInAsync(client, name, password);
            Require((int)response.StatusCode == 303, "陈述验收账号登录失败。");
            return client;
        }

        var admin = await Key("fixture12-admin");
        var lead = await Key("fixture14-0");
        var owner = await Key("fixture12-student");
        using var student = await Login("fixture12-student");
        using var teacher = await Login("fixture14-0");
        var batches = new SqlBatchStore(connection);
        var topics = new SqlTopicStore(connection);
        var applications = new SqlApplicationStore(connection);
        var options = await topics.OptionsAsync(lead, default);
        var year = (short)Enumerable.Range(3535, 15).First(y => !options.Batches.Any(b => b.Year == y));
        var settings = new BatchSettings(year, new(2020, 1, 1), new(2099, 1, 1), new(2020, 1, 1), new(2099, 1, 1), 2, false);
        await batches.SaveAsync(admin, null, null, settings, default);
        async Task<Batch> Batch() => (await batches.ReadAsync(admin, null, year, 0, 1, default)).Batches.Single();
        var batch = await Batch();
        var topic = await topics.PublishAsync(lead, batch.Id,
            new($"陈述验收{year}", "简介", "要求", 1, [options.Majors.First().Id]), default);
        await batches.SetRegistrationAsync(admin, batch.Id, batch.Version, true, default);
        await TopicChangeHttpTests.Post(student, $"/topics/{topic}/applications", new() { ["Statement"] = "首次陈述" }, 303);
        Task<ApplicationList> Mine() => applications.MineAsync(owner, new(year), default);
        var before = await Mine();
        var original = before.Rows.Single();
        Require(original is { State: "Pending", Statement: "首次陈述" }, "报名提交后应有一份待审核记录。");
        Console.WriteLine($"PASS #29 TEST 学年 {year} HTTPS 登录与提交报名 303，核对一份待审核");
        var list = $"/me/applications?year={year}&state=Pending";
        var action = $"/me/applications/{original.Id}/statement?year={year}&state=Pending";
        using var page = await student.GetAsync(list);
        var html = await HtmlAsync(page);
        var rv = Convert.ToBase64String(original.Version);
        Require(html.Contains($"action=\"{action}\"") && html.Contains($"value=\"{rv}\"")
            && html.Contains(">首次陈述</textarea>"), "开放期本人待审核行应预填陈述并携带原版本。");
        var token = await TokenAsync(page);
        async Task<int> Edit(string version, string draft)
        {
            using var form = new FormUrlEncodedContent(new Dictionary<string, string> {
                ["version"] = version, ["Statement"] = draft, ["StudentId"] = "-1", ["State"] = "Approved",
                ["__RequestVerificationToken"] = token });
            using var response = await student.PostAsync(action, form);
            if ((int)response.StatusCode == 303)
                Require(response.Headers.Location?.OriginalString == list, "修改后应保留筛选。");
            return (int)response.StatusCode;
        }
        using var other = await Login("fixture12-approved");
        foreach (var denied in new[] { other, teacher })
        {
            var body = await TopicChangeHttpTests.Post(denied, action,
                new() { ["Statement"] = "代改", ["version"] = rv }, 403);
            Require(!body.Contains("首次陈述"), "越权不得回显他人陈述。");
        }
        using var noToken = await student.PostAsync(action, null);
        Require((int)noToken.StatusCode == 400 && await Edit(rv, "　\t") == 400
            && await Edit(rv, new string('字', 2001)) == 400 && await Edit("", "空版本") == 400
            && await Edit("AQ==", "短版本") == 400 && await Edit("?", "无效版本") == 400,
            "防伪、陈述、版本格式校验失败。");
        Console.WriteLine($"PASS {year} 他人和无权限 403，防伪、空白、超长、缺失或畸形版本 400");
        var status = await Edit(rv, "  修订陈述  ");
        Require(status == 303, $"本人修改应返回 303，实际 {status}。");
        var after = await Mine();
        var revised = after.Rows.Single();
        Require(revised is { State: "Pending", Statement: "修订陈述" } && revised.Id == original.Id
            && revised.SubmittedAt == original.SubmittedAt && !revised.Version.SequenceEqual(original.Version)
            && after.Batches.Single(b => b.Year == year) == before.Batches.Single(b => b.Year == year),
            "只更新陈述和版本，保留首次时间、编号和已占满的志愿。");
        var roster = $"/topics/{topic}/applications";
        using var refresh = await teacher.GetAsync(roster);
        Require((await HtmlAsync(refresh)).Contains("修订陈述"), "教师刷新后应看到新陈述。");
        Console.WriteLine($"PASS {year} 修改、版本推进、编号/时间/志愿不变、教师刷新");
        var teacherToken = await TokenAsync(refresh);
        async Task<int> Reject(byte[] version)
        {
            using var form = new FormUrlEncodedContent(new Dictionary<string, string> {
                ["Version"] = Convert.ToHexString(version), ["__RequestVerificationToken"] = teacherToken });
            using var response = await teacher.PostAsync($"{roster}/{original.Id}/reject", form);
            return (int)response.StatusCode;
        }
        Require(await Edit(rv, "旧页面") == 409 && await Reject(original.Version) == 409,
            "修改后学生和教师的旧版本都必须失效。");
        var current = Convert.ToBase64String(revised.Version);
        async Task CheckClosed()
        {
            using var closed = await student.GetAsync(list);
            var body = await HtmlAsync(closed);
            Require(body.Contains("修订陈述") && !body.Contains("/statement?") && await Edit(current, "关窗后") == 409,
                "非开放期不显示编辑入口，旧页强行修改应拒绝。");
        }
        await batches.SetRegistrationAsync(admin, batch.Id, (await Batch()).Version, false, default);
        await CheckClosed();
        await batches.SaveAsync(admin, batch.Id, (await Batch()).Version, settings with { RegEnd = new(2021, 1, 1) }, default);
        await batches.SetRegistrationAsync(admin, batch.Id, (await Batch()).Version, true, default);
        await CheckClosed();
        await batches.SaveAsync(admin, batch.Id, (await Batch()).Version, settings, default);
        Console.WriteLine("PASS 旧编辑与旧审核、开关关闭和自然截止均 409");

        var race = await Task.WhenAll(Edit(current, "并发修订"), Reject(revised.Version));
        Require(race is [303, 409] or [409, 303], $"同版本只能成功一次，实际 {race[0]}/{race[1]}。");
        if (race[0] == 303)
            Require(await Reject((await Mine()).Rows.Single().Version) == 303, "教师刷新后应能审核。");
        var final = (await Mine()).Rows.Single();
        Require(final.State == "Rejected" && final.Statement == (race[0] == 303 ? "并发修订" : "修订陈述")
            && await Edit(current, "旧页面") == 409 && await Edit(Convert.ToBase64String(final.Version), "已处理") == 409
            && (await Mine()).Rows.Single().Version.SequenceEqual(final.Version), "审核后旧版和最新版本均不得覆盖结果。");
        using var history = await student.GetAsync($"/me/applications?year={year}");
        var result = await HtmlAsync(history);
        Require(result.Contains("不通过") && !result.Contains("/statement?"), "已审核不显示编辑入口。");
        await batches.SetRegistrationAsync(admin, batch.Id, (await Batch()).Version, false, default);
        Console.WriteLine($"PASS 修改/审核并发 {race[0]}/{race[1]}，审核后两种版本均拒绝，最终版本不变，批次已关闭");
    }
}
