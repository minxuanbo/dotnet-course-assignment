using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Application.Batches;
using Graduation.Application.Results;
using Graduation.Application.Topics;
using Graduation.Infrastructure.Applications;
using Graduation.Infrastructure.Authentication;
using Graduation.Infrastructure.Batches;
using Graduation.Infrastructure.Results;
using Graduation.Infrastructure.Topics;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static AuthHttpClient;
using WebProgram = Graduation.Web.Program;

internal static class ResultReleaseHttpTests
{
    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var page = await client.GetAsync("/results");
        Require(page.StatusCode == HttpStatusCode.Redirect && page.Headers.Location?.AbsolutePath == "/login",
            $"匿名访问结果公布应跳转登录，实际 {(int)page.StatusCode}。");
        using var post = await client.PostAsync("/results/1/publish", null);
        Require(post.StatusCode == HttpStatusCode.Unauthorized,
            $"匿名公布结果应返回 401，实际 {(int)post.StatusCode}。");
        Console.WriteLine("PASS 匿名访问及公布结果需登录");
    }

    public static async Task OfflineAsync()
    {
        var permissions = new HashSet<string> { "result.publish" };
        var store = new FakeReleaseStore();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name, EnvironmentName = "Production"
        });
        builder.Configuration["ConnectionStrings:Graduation"] = null;
        builder.Services.AddSingleton<IStartupFilter>(new TestActor(permissions));
        builder.Host.ConfigureContainer<IServiceCollection>((_, services) =>
            services.AddSingleton<IResultReleaseStore>(store));
        builder.Logging.ClearProviders();
        await using var app = WebProgram.Build(builder);
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        using var client = Create(new Uri(app.Urls.Single()));

        var workspace = await GetOkAsync(client, "/workspace");
        Require(workspace.Contains("href=\"/results\">结果公布</a>"), "有公布权限时应显示结果公布入口。");
        using var listResponse = await client.GetAsync("/results?year=2030");
        Require(listResponse.StatusCode == HttpStatusCode.OK, $"结果公布列表应返回 200，实际 {(int)listResponse.StatusCode}。");
        var token = await TokenAsync(listResponse);
        var html = await HtmlAsync(listResponse);
        Require(html.Contains("action=\"/results/1/mode") && html.Contains("action=\"/results/1/publish")
            && html.Contains("待公布，可立即统一公布") && html.Contains("审核结束后公布")
            && html.Contains("即时显示"), "结果公布页应区分可公布、未结束和即时显示批次。");
        Require(html.Contains("未公布（审核结束后可公布）") && !html.Contains("action=\"/results/2/publish\"")
            && !html.Contains("action=\"/results/3/publish\"") && html.Contains("即时可见")
            && html.Contains("结果已公布，显示模式已锁定。") && html.Contains("已公布")
            && html.Contains("测试管理员") && !html.Contains("action=\"/results/4/mode\"")
            && html.Contains("公布时间（北京时间）：2030-06-03 08:00")
            && html.Contains("共 4 个批次 · 第 1 页（每页 20 条，时间均为北京时间）"),
            "即时、审核未结束和已公布批次不应提供错误的公布或改模式入口。");
        using (var secondPage = await client.GetAsync("/results?year=2040&page=2&pageSize=10"))
        {
            secondPage.EnsureSuccessStatusCode();
            var decoded = WebUtility.HtmlDecode(await HtmlAsync(secondPage));
            Require(decoded.Contains("第 2 页（每页 10 条") && decoded.Contains("上一页") && decoded.Contains("下一页")
                && decoded.Contains("action=\"/results/11/mode?year=2040&page=2&pageSize=10\"")
                && decoded.Contains("href=\"/results?year=2040&page=1&pageSize=10\"")
                && decoded.Contains("href=\"/results?year=2040&page=3&pageSize=10\"")
                && decoded.Contains("<a href=\"/results\">重置</a>")
                && !decoded.Contains("action=\"/results/1/mode")
                && decoded.Contains("<option value=\"10\" selected=\"selected\">10</option>"),
                "超过 20 个批次应可翻页，链接保留学年和每页条数并提供重置。");
        }
        using (var defaultPage = await client.GetAsync("/results?year=2040"))
        {
            var decoded = WebUtility.HtmlDecode(await HtmlAsync(defaultPage));
            Require(decoded.Contains("第 1 页（每页 20 条") && decoded.Contains("下一页")
                && decoded.Contains("action=\"/results/20/mode")
                && !decoded.Contains("action=\"/results/21/mode"),
                "默认每页 20 条时，25 个批次应只显示第一页并提供下一页。");
        }
        using (var yearForm = await client.GetAsync("/results?year=2040"))
        {
            var decoded = WebUtility.HtmlDecode(await HtmlAsync(yearForm));
            Require(decoded.Contains("<form method=\"get\" action=\"/results\">")
                && !decoded.Contains("name=\"page\""), "提交学年筛选不应携带旧页码，应回到第 1 页。");
        }
        Console.WriteLine("PASS #44 离线结果公布页授权入口、模式表单、公布表单与状态区分");

        foreach (var url in new[] { "/results?year=0", "/results?pageSize=11", "/results?page=0",
                     "/results?year=abc", "/results?pageSize=abc" })
        {
            using var invalid = await client.GetAsync(url);
            Require(invalid.StatusCode == HttpStatusCode.BadRequest, $"{url} 应返回 400。");
        }
        using var version1 = await PostAsync(client, "/results/1/mode", token,
            new Dictionary<string, string> { ["Version"] = Convert.ToHexString(Version(1)), ["ResultMode"] = ResultModes.AfterReview });
        Require(version1.StatusCode == HttpStatusCode.SeeOther && store.LastMode == (1, ResultModes.AfterReview),
            "保存结果显示模式应成功并调用独立存储。");
        using var filteredMode = await PostAsync(client, "/results/1/mode?year=2030&page=2&pageSize=10", token,
            new Dictionary<string, string> { ["Version"] = Convert.ToHexString(Version(1)), ["ResultMode"] = ResultModes.Immediate });
        Require(filteredMode.StatusCode == HttpStatusCode.SeeOther
            && filteredMode.Headers.Location?.OriginalString.StartsWith("/results?", StringComparison.Ordinal) == true
            && filteredMode.Headers.Location?.OriginalString.Contains("year=2030") == true
            && filteredMode.Headers.Location?.OriginalString.Contains("page=2") == true
            && filteredMode.Headers.Location?.OriginalString.Contains("pageSize=10") == true,
            "保存模式后的 303 应保留经校验的 year/page/pageSize。");
        var previousMode = store.LastMode;
        using var invalidMode = await PostAsync(client, "/results/1/mode", token,
            new Dictionary<string, string> { ["Version"] = Convert.ToHexString(Version(1)), ["ResultMode"] = "Visible" });
        Require(invalidMode.StatusCode == HttpStatusCode.BadRequest && store.LastMode == previousMode,
            "未知结果显示模式必须在访问存储前拒绝。");
        using var noVersion = await PostAsync(client, "/results/1/mode", token,
            new Dictionary<string, string> { ["ResultMode"] = ResultModes.Immediate });
        Require(noVersion.StatusCode == HttpStatusCode.BadRequest, "改模式缺少有效版本应返回 400。");
        using var noToken = await client.PostAsync("/results/1/mode", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["Version"] = Convert.ToHexString(Version(1)), ["ResultMode"] = ResultModes.Immediate }));
        Require(noToken.StatusCode == HttpStatusCode.BadRequest, "改模式缺防伪令牌应拒绝。");

        foreach (var (failure, status, message) in new[]
                 {
                     (ResultReleaseFailure.Published, HttpStatusCode.Conflict, "不能再修改显示模式"),
                     (ResultReleaseFailure.Stale, HttpStatusCode.Conflict, "已被修改"),
                     (ResultReleaseFailure.Missing, HttpStatusCode.NotFound, null),
                     (ResultReleaseFailure.Unavailable, HttpStatusCode.ServiceUnavailable, "暂不可用")
                 })
        {
            store.Failure = failure;
            using var response = await PostAsync(client, "/results/1/mode", token,
                new Dictionary<string, string> { ["Version"] = Convert.ToHexString(Version(1)), ["ResultMode"] = ResultModes.Immediate });
            var body = await HtmlAsync(response);
            Require(response.StatusCode == status && (message is null || body.Contains(message)),
                $"改模式失败 {failure} 的响应不符，实际 {(int)response.StatusCode}。");
        }

        store.Failure = null;
        using var published = await PostAsync(client, "/results/1/publish", token,
            new Dictionary<string, string> { ["Version"] = Convert.ToHexString(Version(1)) });
        Require(published.StatusCode == HttpStatusCode.SeeOther && store.LastPublish == 1,
            "审核结束后公布应成功并调用独立存储。");
        using var filteredPublish = await PostAsync(client, "/results/1/publish?year=2030&page=2&pageSize=10", token,
            new Dictionary<string, string> { ["Version"] = Convert.ToHexString(Version(1)) });
        Require(filteredPublish.StatusCode == HttpStatusCode.SeeOther
            && filteredPublish.Headers.Location?.OriginalString.StartsWith("/results?", StringComparison.Ordinal) == true
            && filteredPublish.Headers.Location?.OriginalString.Contains("year=2030") == true
            && filteredPublish.Headers.Location?.OriginalString.Contains("page=2") == true
            && filteredPublish.Headers.Location?.OriginalString.Contains("pageSize=10") == true,
            "公布后的 303 应保留经校验的 year/page/pageSize。");
        foreach (var invalidPost in new[] { "/results/1/publish?page=0", "/results/1/publish?pageSize=11",
                     "/results/1/mode?year=9999" })
        {
            using var badQuery = await PostAsync(client, invalidPost, token,
                new Dictionary<string, string> { ["Version"] = Convert.ToHexString(Version(1)),
                    ["ResultMode"] = ResultModes.Immediate });
            Require(badQuery.StatusCode == HttpStatusCode.BadRequest,
                $"无效筛选 {invalidPost} 的写请求应在访问存储前返回 400。");
        }
        store.Failure = null;
        foreach (var (failure, status, message) in new[]
                 {
                     (ResultReleaseFailure.TooEarly, HttpStatusCode.Conflict, "审核尚未结束"),
                     (ResultReleaseFailure.NotEligible, HttpStatusCode.Conflict, "仅“审核结束后公布”模式"),
                     (ResultReleaseFailure.Published, HttpStatusCode.Conflict, "不能重复公布"),
                     (ResultReleaseFailure.Stale, HttpStatusCode.Conflict, "已被修改"),
                     (ResultReleaseFailure.Forbidden, HttpStatusCode.Forbidden, null),
                     (ResultReleaseFailure.Unavailable, HttpStatusCode.ServiceUnavailable, "暂不可用")
                 })
        {
            store.Failure = failure;
            using var response = await PostAsync(client, "/results/1/publish", token,
                new Dictionary<string, string> { ["Version"] = Convert.ToHexString(Version(1)) });
            var body = await HtmlAsync(response);
            Require(response.StatusCode == status && (message is null || body.Contains(message)),
                $"公布失败 {failure} 的响应不符，实际 {(int)response.StatusCode}。");
        }
        store.Failure = null;
        using var badPublish = await PostAsync(client, "/results/1/publish", token, new Dictionary<string, string>());
        Require(badPublish.StatusCode == HttpStatusCode.BadRequest, "公布缺少有效版本应返回 400。");

        permissions.Remove("result.publish");
        Require(!(await GetOkAsync(client, "/workspace")).Contains("href=\"/results\""), "撤权后应隐藏结果公布入口。");
        using var deniedPage = await client.GetAsync("/results");
        using var deniedPost = await PostAsync(client, "/results/1/publish", token,
            new Dictionary<string, string> { ["Version"] = Convert.ToHexString(Version(1)) });
        Require(deniedPage.StatusCode == HttpStatusCode.Forbidden && deniedPost.StatusCode == HttpStatusCode.Forbidden,
            "仅有批次管理权限不能读取或公布结果。");
        Console.WriteLine("PASS #44 离线改模式、公布、错误映射、防伪及 result.publish 独立授权");
    }

    public static async Task OfflineDisplaysAsync()
    {
        var permissions = new HashSet<string> { "application.mine", "application.submit", "result.mine", "topic.catalog" };
        var store = new FakeApplicationStore();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name, EnvironmentName = "Production"
        });
        builder.Configuration["ConnectionStrings:Graduation"] = null;
        builder.Services.AddSingleton<IStartupFilter>(new TestActor(permissions));
        builder.Host.ConfigureContainer<IServiceCollection>((_, services) =>
            services.AddSingleton<IApplicationStore>(store));
        builder.Logging.ClearProviders();
        await using var app = WebProgram.Build(builder);
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        using var client = Create(new Uri(app.Urls.Single()));

        using var minePage = await client.GetAsync("/me/applications?year=2030");
        var mineToken = await TokenAsync(minePage);
        var mine = await HtmlAsync(minePage);
        Require(mine.Contains("结果尚未公布，暂不能再次报名。") && !mine.Contains("已有通过记录")
            && mine.Contains("已撤回") && mine.Contains("课题已撤回") && !mine.Contains("已被其他课题录取"),
            "待公布报名页应给出中性限制，并保留主动撤回和课题撤回事实。");
        var hidden = Article(mine, "待公布题目甲");
        Require(hidden.Contains("结果尚未公布") && !hidden.Contains("处理时间") && !hidden.Contains("处理原因")
            && !hidden.Contains("撤回报名") && !hidden.Contains("修改个人陈述"),
            "待公布记录不能显示处理时间、原因或任何办理入口。");
        Console.WriteLine("PASS #44 离线报名页待公布中性状态、限制提示与独立事实");

        var result = await GetOkAsync(client, "/me/result");
        Require(result.Contains("结果尚未公布") && !result.Contains("已通过") && !result.Contains("已退出")
            && !result.Contains("尚未匹配") && !result.Contains("归属") && !result.Contains("主指导")
            && !result.Contains("待公布题目甲") && !result.Contains("公布教师"),
            "待公布时我的毕设不得泄露归属、指导组或结论。");
        using var denied = await PostAsync(client, "/topics/1/applications", mineToken,
            new Dictionary<string, string> { ["Statement"] = "待公布期间再次报名" });
        var deniedHtml = await HtmlAsync(denied);
        Require(denied.StatusCode == HttpStatusCode.Conflict && deniedHtml.Contains("结果尚未公布，暂不能再次报名")
            && !deniedHtml.Contains("已有通过记录"),
            "待公布期间报名拒绝提示不得写已有通过记录。");
        Console.WriteLine("PASS #44 离线我的毕设无差异提示与报名拒绝中性文案");

        store.Visible = true;
        var visibleMine = await GetOkAsync(client, "/me/applications?year=2030");
        Require(visibleMine.Contains(">已通过</span>") && visibleMine.Contains(">不通过</span>")
            && visibleMine.Contains("方向不符") && visibleMine.Contains("已有通过记录")
            && !visibleMine.Contains("结果尚未公布"),
            "即时或已公布时应恢复真实状态、原因与已有通过记录提示。");
        var visibleResult = await GetOkAsync(client, "/me/result");
        Require(visibleResult.Contains("已通过") && visibleResult.Contains("公开题目甲")
            && visibleResult.Contains("公开导师") && visibleResult.Contains("联合导师")
            && !visibleResult.Contains("结果尚未公布"),
            "即时或已公布时我的毕设应恢复归属及完整指导组。");
        Console.WriteLine("PASS #44 离线恢复真实结果与基线提示");
    }

    public static async Task RunSqlAsync(string path)
    {
        var secrets = AuthSecrets.Read(path);
        var config = GraduationSqlConnection.ForCourseDatabase(secrets.ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "结果公布验收只允许使用 Graduation_Test。");
        var (host, address, fixturePassword) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        using var db = new SqlConnection(config.ConnectionString);
        await db.OpenAsync();
        var release = new SqlResultReleaseStore(config.ConnectionString);
        await ExpectReleaseFailureAsync(
            () => release.ReadAsync(new SessionKey(-1, 0), null, 0, 20, default),
            ResultReleaseFailure.Forbidden, "结果公布过程应拒绝无效会话。");

        var auth = new SqlAccountAuthStore(config.ConnectionString);
        async Task<SessionKey> Key(string suffix)
        {
            var login = await auth.FindLoginAsync("fixture44-" + suffix, default);
            if (login is null) throw new InvalidOperationException($"缺少 fixture44-{suffix}，请先部署 ResultReleaseFixture.sql。");
            return new(login.Account.Id, login.SessionVersion);
        }
        async Task<HttpClient> Login(string suffix)
        {
            var client = Create(address);
            using var login = await SignInAsync(client, "fixture44-" + suffix, fixturePassword);
            Require(login.StatusCode == HttpStatusCode.SeeOther,
                $"fixture44-{suffix} 登录失败，HTTP {(int)login.StatusCode}。");
            return client;
        }

        var admin = await Key("admin");
        var clerk = await Key("clerk");
        var teacher = await Key("teacher");
        var studentA = await Key("a");
        var studentB = await Key("b");
        var studentC = await Key("c");
        var studentD = await Key("d");
        var studentE = await Key("e");
        using var adminHttp = await Login("admin");
        using var adminHttp2 = await Login("admin");
        using var clerkHttp = await Login("clerk");
        using var teacherHttp = await Login("teacher");
        using var httpA = await Login("a");
        using var httpB = await Login("b");
        using var httpC = await Login("c");
        using var httpD = await Login("d");
        using var httpE = await Login("e");

        var batches = new SqlBatchStore(config.ConnectionString);
        var topics = new SqlTopicStore(config.ConnectionString);
        var applications = new SqlApplicationStore(config.ConnectionString);
        var options = await topics.OptionsAsync(teacher, default);
        var majorId = options.Majors.First().Id;
        var usedYears = options.Batches.Select(batch => batch.Year).ToHashSet();
        var nextYear = 2600;
        short NewYear()
        {
            while (usedYears.Contains((short)nextYear)) nextYear++;
            var year = (short)nextYear++;
            usedYears.Add(year);
            return year;
        }
        var marker = "公布验收" + Guid.NewGuid().ToString("N")[..8];
        var now = await ServerNowAsync(db);
        async Task<Batch> CurrentBatchAsync(short year) =>
            (await batches.ReadAsync(admin, null, year, 0, 1, default)).Batches.Single();
        async Task<Batch> CreateBatchAsync(short year, BatchSettings settings)
        {
            await batches.SaveAsync(admin, null, null, settings, default);
            var created = await CurrentBatchAsync(year);
            await batches.SetRegistrationAsync(admin, created.Id, created.Version, true, default);
            return await CurrentBatchAsync(year);
        }
        async Task<Batch> UpdateBatchAsync(Batch current, BatchSettings settings)
        {
            await batches.SaveAsync(admin, current.Id, current.Version, settings, default);
            return await CurrentBatchAsync(current.Settings.SchoolYear);
        }
        async Task<long> PublishAsync(Batch batch, string suffix, int quota = 1) =>
            await topics.PublishAsync(teacher, batch.Id,
                new($"{marker}-{suffix}", "结果公布测试简介", "结果公布测试要求", quota, [majorId]), default);
        async Task<RosterRow> RowAsync(long topicId, string student)
        {
            var studentKey = student switch
            {
                "a" => studentA, "b" => studentB, "c" => studentC, "d" => studentD, "e" => studentE,
                _ => throw new ArgumentException(student)
            };
            var actor = await auth.FindLoginAsync("fixture44-" + student, default);
            Require(actor!.Account.Id == studentKey.UserId, "夹具学生身份不一致。");
            return (await applications.RosterAsync(teacher, topicId, new(Q: "fixture44-" + student), default)).Rows.Single();
        }
        static string Title(string marker, string suffix) => $"{marker}-{suffix}";

        var afterReviewYear = NewYear();
        var submitSettings = new BatchSettings(afterReviewYear, now.AddHours(-3), now.AddHours(2),
            now.AddHours(2), now.AddHours(4), 3, false);
        var afterReviewBatch = await CreateBatchAsync(afterReviewYear, submitSettings);
        var defaultMode = (await release.ReadAsync(admin, afterReviewYear, 0, 20, default)).Batches.Single();
        Require(defaultMode.ResultMode == ResultModes.Immediate && !defaultMode.IsPublished,
            "新批次必须默认即时显示且未公布。");
        await ExpectReleaseFailureAsync(
            () => release.SetModeAsync(teacher, afterReviewBatch.Id, afterReviewBatch.Version, ResultModes.AfterReview, default),
            ResultReleaseFailure.Forbidden, "无公布权限的教师不能修改结果显示模式。");
        await ExpectReleaseFailureAsync(
            () => release.SetModeAsync(clerk, afterReviewBatch.Id, afterReviewBatch.Version, ResultModes.AfterReview, default),
            ResultReleaseFailure.Forbidden, "仅有批次管理权限的账号不能修改结果显示模式。");
        await release.SetModeAsync(admin, afterReviewBatch.Id, afterReviewBatch.Version, ResultModes.AfterReview, default);
        afterReviewBatch = await CurrentBatchAsync(afterReviewYear);
        var afterReviewMode = (await release.ReadAsync(admin, afterReviewYear, 0, 20, default)).Batches.Single();
        Require(afterReviewMode.ResultMode == ResultModes.AfterReview && !afterReviewMode.IsPublished
            && !afterReviewMode.CanPublish, "审核未结束时不应允许公布。");
        Console.WriteLine($"PASS #44 批次 {afterReviewYear} 默认即时显示，可独立选择审核结束后公布并拒绝无权限账号");

        var immediateYear = NewYear();
        var immediateBatch = await CreateBatchAsync(immediateYear, new BatchSettings(immediateYear,
            now.AddHours(-1), now.AddHours(2), now.AddHours(2), now.AddHours(4), 3, false));
        var immediateMode = (await release.ReadAsync(admin, immediateYear, 0, 20, default)).Batches.Single();
        Require(immediateMode.ResultMode == ResultModes.Immediate && !immediateMode.IsPublished
            && !immediateMode.CanPublish, "即时显示批次不得提供公布动作。");

        var tA1 = await PublishAsync(afterReviewBatch, "甲一");
        var tA2 = await PublishAsync(afterReviewBatch, "甲二");
        var tB = await PublishAsync(afterReviewBatch, "乙");
        var tD1 = await PublishAsync(afterReviewBatch, "主动撤回");
        var tD2 = await PublishAsync(afterReviewBatch, "课题撤回");
        var tE = await PublishAsync(afterReviewBatch, "曾录取");
        foreach (var (actor, topic, statement) in new[]
                 {
                     (studentA, tA1, "甲报甲一"), (studentA, tA2, "甲报甲二"),
                     (studentB, tA1, "乙报甲一"), (studentB, tB, "乙报乙"),
                     (studentD, tD1, "丁报主动撤回"), (studentD, tD2, "丁报课题撤回"),
                     (studentE, tE, "戊报曾录取")
                 })
            await applications.SubmitAsync(actor, topic, statement, null, default);

        var tOpen = await PublishAsync(immediateBatch, "公开报名");
        var tC1 = await PublishAsync(immediateBatch, "即时甲");
        var tC2 = await PublishAsync(immediateBatch, "即时乙");
        await applications.SubmitAsync(studentC, tC1, "丙报即时甲", null, default);
        await applications.SubmitAsync(studentC, tC2, "丙报即时乙", null, default);

        var dWithdraw = await RowAsync(tD1, "d");
        await applications.WithdrawAsync(studentD, dWithdraw.Id, dWithdraw.Version, default);
        var tD2Edit = await topics.ReadEditAsync(teacher, tD2, default);
        await topics.WithdrawAsync(teacher, tD2, tD2Edit.Version, "公布验收撤题", default);

        var reviewStart = now.AddHours(-2);
        afterReviewBatch = await UpdateBatchAsync(afterReviewBatch, new BatchSettings(afterReviewYear,
            now.AddHours(-3), reviewStart, reviewStart, now.AddHours(2), 3, false));
        var approvedA = await RowAsync(tA1, "a");
        await applications.ApproveAsync(teacher, tA1, approvedA.Id, approvedA.Version, default);
        var approvedE = await RowAsync(tE, "e");
        await applications.ApproveAsync(teacher, tE, approvedE.Id, approvedE.Version, default);
        var exitedRow = await RowAsync(tE, "e");
        await applications.RecordExitAsync(teacher, tE, exitedRow.Id, exitedRow.Version, true, "公布前退出理由", default);
        var rejectedB = await RowAsync(tB, "b");
        await applications.RejectAsync(teacher, tB, rejectedB.Id, rejectedB.Version, "公布前隐藏理由", default);
        var waitingB = await RowAsync(tA1, "b");
        await ExpectRegistrationFailureAsync(
            () => applications.ApproveAsync(teacher, tA1, waitingB.Id, waitingB.Version, default),
            ApplicationFailure.Full, "满额后仍须保留其他学生待审并拒绝新增通过。");
        var rosterA1 = await applications.RosterAsync(teacher, tA1, new(), default);
        var rosterA2 = await applications.RosterAsync(teacher, tA2, new(), default);
        Require(rosterA1.Rows.Single(row => row.StudentNo == "fixture44-a").State == "Approved"
            && rosterA2.Rows.Single(row => row.StudentNo == "fixture44-a").State == "Invalidated"
            && rosterA2.Rows.Single(row => row.StudentNo == "fixture44-a").CloseReason == "已被其他课题录取"
            && rosterA1.Rows.Single(row => row.StudentNo == "fixture44-b").State == "Pending",
            "教师审核事实应在公布前保持不变。");
        Console.WriteLine("PASS #44 公布前教师通过、退出、拒绝、课题撤回及满额待审事实");

        var hiddenResultA = await GetOkAsync(httpA, "/me/result");
        var hiddenResultB = await GetOkAsync(httpB, "/me/result");
        var hiddenResultE = await GetOkAsync(httpE, "/me/result");
        var sectionA = Section(hiddenResultA);
        Require(sectionA == Section(hiddenResultB) && sectionA == Section(hiddenResultE)
            && sectionA.Contains("结果尚未公布") && !sectionA.Contains("已通过") && !sectionA.Contains("已退出")
            && !sectionA.Contains("尚未匹配") && !sectionA.Contains("归属") && !sectionA.Contains("主指导")
            && !sectionA.Contains(marker) && !sectionA.Contains("公布验收教师"),
            "未公布时我的毕设不得因是否录取或退出而泄露差异、归属和指导组。");
        var hiddenMineA = await GetOkAsync(httpA, $"/me/applications?year={afterReviewYear}");
        Require(hiddenMineA.Contains("结果尚未公布，暂不能再次报名。") && !hiddenMineA.Contains("已有通过记录")
            && !hiddenMineA.Contains("已被其他课题录取"),
            "待公布学生的我的报名不得返回失效原因或已有通过提示。");
        foreach (var suffix in new[] { "甲一", "甲二" })
        {
            var row = Article(hiddenMineA, Title(marker, suffix));
            Require(row.Contains("结果尚未公布") && !row.Contains("处理时间") && !row.Contains("处理原因")
                && !row.Contains("已通过") && !row.Contains("失效"),
                $"待公布报名 {suffix} 不得暴露审核结论、处理时间或原因。");
        }
        var hiddenMineB = await GetOkAsync(httpB, $"/me/applications?year={afterReviewYear}");
        var hiddenRejected = Article(hiddenMineB, Title(marker, "乙"));
        Require(hiddenRejected.Contains("结果尚未公布") && !hiddenRejected.Contains("公布前隐藏理由")
            && !hiddenRejected.Contains("处理原因") && !hiddenRejected.Contains("处理时间")
            && Article(hiddenMineB, Title(marker, "甲一")).Contains("待审核"),
            "待公布不通过及保留待审记录不得泄露拒绝结论和理由。");
        var hiddenMineE = await GetOkAsync(httpE, $"/me/applications?year={afterReviewYear}");
        var hiddenExit = Article(hiddenMineE, Title(marker, "曾录取"));
        Require(hiddenExit.Contains("结果尚未公布") && !hiddenExit.Contains("已退出")
            && !hiddenExit.Contains("公布前退出理由") && !hiddenExit.Contains("处理时间"),
            "待公布已退出记录不得泄露退出事实或理由。");
        var independentD = await GetOkAsync(httpD, $"/me/applications?year={afterReviewYear}");
        Require(independentD.Contains(">已撤回</span>") && independentD.Contains("失效")
            && independentD.Contains("课题已撤回") && !independentD.Contains("结果尚未公布")
            && independentD.Contains(Title(marker, "主动撤回")) && independentD.Contains(Title(marker, "课题撤回")),
            "学生主动撤回和课题撤回事实在待公布期间应保留。");
        var pendingResult = await GetOkAsync(httpD, "/me/result");
        Require(pendingResult.Contains("尚未匹配") && !pendingResult.Contains("结果尚未公布"),
            "只有主动撤回和课题撤回的学生仍显示尚未匹配。");
        Console.WriteLine("PASS #44 未公布时我的毕设无录取差异，报名统一中性且独立撤回事实保留");

        var filteredApproved = await GetOkAsync(httpA, $"/me/applications?year={afterReviewYear}&state=Approved");
        var filteredUnpublished = await GetOkAsync(httpA, $"/me/applications?year={afterReviewYear}&state=Unpublished");
        var filteredBRejected = await GetOkAsync(httpB, $"/me/applications?year={afterReviewYear}&state=Rejected");
        Require(filteredApproved.Contains("共 0 条") && filteredApproved.Contains("没有符合条件的记录")
            && filteredUnpublished.Contains("共 2 条") && filteredBRejected.Contains("共 0 条"),
            "待公布期间状态筛选不得用真实审核结论命中或泄露数量。");
        Console.WriteLine("PASS #44 待公布期间状态筛选不泄露真实状态");

        var hiddenCatalog = await topics.BrowseAsync(studentA, new(Year: afterReviewYear), default);
        var hiddenTopic = hiddenCatalog.Rows.Single(row => row.Id == tA1);
        Require(hiddenTopic.Registered == 0 && hiddenTopic.Approved == 0 && hiddenTopic.Status != "已满",
            "TopicDiscovery 列表不得在公布前显示报名数、通过数或由录取推导的满额状态。");
        Console.WriteLine("PASS #44 待公布课题目录隐藏报名数、通过数及派生状态");

        var openDetailA = await GetOkAsync(httpA, $"/topics/{tOpen}");
        Require(openDetailA.Contains("结果尚未公布，暂不能再次报名") && !openDetailA.Contains("已有通过记录")
            && !openDetailA.Contains("id=\"apply\""),
            "待公布时课题详情的限制提示应中性且不提供报名表单。");
        using var aTokenPage = await httpA.GetAsync($"/me/applications?year={afterReviewYear}");
        var aToken = await TokenAsync(aTokenPage);
        using var blockedByHidden = await PostAsync(httpA, $"/topics/{tOpen}/applications", aToken,
            new Dictionary<string, string> { ["Statement"] = "隐藏期间跨批次再报" });
        var blockedHtml = await HtmlAsync(blockedByHidden);
        Require(blockedByHidden.StatusCode == HttpStatusCode.Conflict
            && blockedHtml.Contains("结果尚未公布，暂不能再次报名") && !blockedHtml.Contains("已有通过记录"),
            "待公布期间报名拒绝信息不得泄露已有通过记录。");
        await ExpectRegistrationFailureAsync(
            () => applications.SubmitAsync(studentA, tOpen, "隐藏期间再报", null, default),
            ApplicationFailure.Unpublished, "R5 禁报在待公布期间仍须由数据库拒绝并映射为中性错误。");
        await ExpectRegistrationFailureAsync(
            () => applications.SubmitAsync(studentE, tOpen, "退出后隐藏再报", null, default),
            ApplicationFailure.Unpublished, "退出后仍保留的历史禁报在待公布期间不得泄露结论。");
        var openRoster = await applications.RosterAsync(teacher, tOpen, new(PageSize: 50), default);
        Require(openRoster.Total == 0 && openRoster.Rows.Count == 0, "待公布期间被拒报名不应写入。");
        Console.WriteLine("PASS #44 待公布期间 R5 保持禁报，详情与拒绝文案均不泄露通过结论");

        using var earlyPage = await adminHttp.GetAsync("/results");
        var adminToken = await TokenAsync(earlyPage);
        using var earlyPublish = await PostAsync(adminHttp, $"/results/{afterReviewBatch.Id}/publish", adminToken,
            new Dictionary<string, string> { ["Version"] = Convert.ToHexString(afterReviewBatch.Version) });
        Require(earlyPublish.StatusCode == HttpStatusCode.Conflict
            && (await HtmlAsync(earlyPublish)).Contains("审核尚未结束"),
            "审核结束前即使管理员也不能公布。");
        await ExpectReleaseFailureAsync(
            () => release.PublishAsync(admin, afterReviewBatch.Id, afterReviewBatch.Version, default),
            ResultReleaseFailure.TooEarly, "数据库过程必须独立拒绝审核结束前公布。");
        using var clerkDenied = await clerkHttp.GetAsync("/results");
        using var teacherDenied = await teacherHttp.GetAsync("/results");
        Require(clerkDenied.StatusCode == HttpStatusCode.Forbidden && teacherDenied.StatusCode == HttpStatusCode.Forbidden,
            "批次助理和无公布权限教师均不能进入结果公布页。");
        Console.WriteLine("PASS #44 审核结束前拒绝公布，权限边界正确");

        afterReviewBatch = await UpdateBatchAsync(afterReviewBatch, new BatchSettings(afterReviewYear,
            now.AddHours(-3), reviewStart, reviewStart, now.AddMinutes(-5), 3, false));
        var endedInfo = (await release.ReadAsync(admin, afterReviewYear, 0, 20, default)).Batches.Single();
        Require(endedInfo.ReviewState == BatchWindowState.Ended && endedInfo.CanPublish && !endedInfo.IsPublished
            && Section(await GetOkAsync(httpA, "/me/result")) == sectionA,
            "审核结束但尚未公布时结果仍必须保持隐藏。");
        long[] afterReviewTopics = [tA1, tA2, tB, tD1, tD2, tE];
        var beforeApplications = await SnapshotRostersAsync(teacher, applications, afterReviewTopics);
        var beforeCounts = await SnapshotTopicCountsAsync(topics, teacher, afterReviewYear);
        using var resultPage = await adminHttp.GetAsync("/results");
        var resultToken = await TokenAsync(resultPage);
        var resultHtml = await HtmlAsync(resultPage);
        Require(Regex.IsMatch(resultHtml, $"action=\"/results/{afterReviewBatch.Id}/publish(?:\\?[^\"]*)?\"")
            && resultHtml.Contains("待公布，可立即统一公布"), "审核结束后应出现统一公布入口。");
        using var tokenPage2 = await adminHttp2.GetAsync("/results");
        var resultToken2 = await TokenAsync(tokenPage2);
        var versionHex = Convert.ToHexString(endedInfo.Version);
        async Task<HttpResponseMessage> PublishHttp(HttpClient client, string token)
        {
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Version"] = versionHex, ["__RequestVerificationToken"] = token
            });
            return await client.PostAsync($"/results/{afterReviewBatch.Id}/publish", form);
        }
        var publishes = await Task.WhenAll(PublishHttp(adminHttp, resultToken), PublishHttp(adminHttp2, resultToken2));
        try
        {
            Require(publishes.Select(response => (int)response.StatusCode).Order().SequenceEqual([303, 409]),
                $"并发公布应仅成功一次，实际 {string.Join('/', publishes.Select(response => (int)response.StatusCode))}。");
        }
        finally
        {
            foreach (var response in publishes) response.Dispose();
        }
        var publishedInfo = (await release.ReadAsync(admin, afterReviewYear, 0, 20, default)).Batches.Single();
        Require(publishedInfo.IsPublished && publishedInfo.ResultMode == ResultModes.AfterReview
            && !publishedInfo.CanPublish && publishedInfo.PublishedAt is not null
            && publishedInfo.PublishedBy == "公布验收管理",
            "公布应写入审核结束后公布模式及公布人、时间。");
        var afterApplications = await SnapshotRostersAsync(teacher, applications, afterReviewTopics);
        var afterCounts = await SnapshotTopicCountsAsync(topics, teacher, afterReviewYear);
        Require(beforeApplications.SequenceEqual(afterApplications) && beforeCounts.SequenceEqual(afterCounts),
            "公布动作不得改变任何 Application 审核事实、ApprovedAt、版本或名额计数。");
        var firstPublishedAt = publishedInfo.PublishedAt;
        using var publishAgain = await PostAsync(adminHttp, $"/results/{afterReviewBatch.Id}/publish", resultToken,
            new Dictionary<string, string> { ["Version"] = Convert.ToHexString(publishedInfo.Version) });
        var replayApplications = await SnapshotRostersAsync(teacher, applications, afterReviewTopics);
        var replayInfo = (await release.ReadAsync(admin, afterReviewYear, 0, 20, default)).Batches.Single();
        Require(publishAgain.StatusCode == HttpStatusCode.Conflict
            && (await HtmlAsync(publishAgain)).Contains("不能重复公布")
            && replayApplications.SequenceEqual(beforeApplications)
            && replayInfo.PublishedAt == firstPublishedAt,
            "重复公布必须失败且不得再次写入。");
        Console.WriteLine("PASS #44 并发公布仅一次，只写批次公布信息，Application/ApprovedAt/名额完全不变");

        var visibleResultA = await GetOkAsync(httpA, "/me/result");
        Require(visibleResultA.Contains("已通过") && visibleResultA.Contains(Title(marker, "甲一"))
            && visibleResultA.Contains("公布验收教师") && visibleResultA.Contains("主指导")
            && !visibleResultA.Contains("结果尚未公布"),
            "公布后学生应恢复真实归属和主指导。");
        var visibleMineA = await GetOkAsync(httpA, $"/me/applications?year={afterReviewYear}");
        Require(Article(visibleMineA, Title(marker, "甲一")).Contains("已通过")
            && Article(visibleMineA, Title(marker, "甲二")).Contains("已被其他课题录取")
            && visibleMineA.Contains("已有通过记录")
            && (await GetOkAsync(httpA, $"/me/applications?year={afterReviewYear}&state=Approved")).Contains("共 1 条"),
            "公布后学生应恢复通过及跨题失效的真实结果与原因。");
        var visibleResultB = await GetOkAsync(httpB, "/me/result");
        var visibleMineB = await GetOkAsync(httpB, $"/me/applications?year={afterReviewYear}");
        Require(visibleResultB.Contains("尚未匹配") && !visibleResultB.Contains("结果尚未公布")
            && Article(visibleMineB, Title(marker, "乙")).Contains("不通过")
            && visibleMineB.Contains("公布前隐藏理由")
            && Article(visibleMineB, Title(marker, "甲一")).Contains("待审核"),
            "公布后不通过理由与保留待审记录应恢复。");
        var visibleResultE = await GetOkAsync(httpE, "/me/result");
        var visibleMineE = await GetOkAsync(httpE, $"/me/applications?year={afterReviewYear}");
        Require(visibleResultE.Contains("已退出") && visibleResultE.Contains("当前没有归属课题")
            && !visibleResultE.Contains(Title(marker, "曾录取")) && !visibleResultE.Contains("公布验收教师")
            && Article(visibleMineE, Title(marker, "曾录取")).Contains("已退出")
            && visibleMineE.Contains("公布前退出理由"),
            "公布后已退出历史应可见且当前仍无归属。");
        Require(Article(await GetOkAsync(httpD, $"/me/applications?year={afterReviewYear}"),
                Title(marker, "课题撤回")).Contains("课题已撤回"),
            "公布后独立课题撤回事实保持。");
        Console.WriteLine("PASS #44 公布后恢复通过、不通过、退出、指导组、失效原因与保留待审");

        var visibleOpenDetail = await GetOkAsync(httpA, $"/topics/{tOpen}");
        Require(visibleOpenDetail.Contains("已有通过记录，不能再次报名"),
            "公布后课题详情应恢复已有通过记录限制提示。");
        var visibleCatalog = await topics.BrowseAsync(studentA, new(Year: afterReviewYear), default);
        var visibleTopic = visibleCatalog.Rows.Single(row => row.Id == tA1);
        Require(visibleTopic.Registered == 2 && visibleTopic.Approved == 1,
            "公布后 TopicDiscovery 应恢复真实报名数和通过数。");
        using var blockedVisible = await PostAsync(httpA, $"/topics/{tOpen}/applications", aToken,
            new Dictionary<string, string> { ["Statement"] = "公布后跨批次再报" });
        Require(blockedVisible.StatusCode == HttpStatusCode.Conflict
            && (await HtmlAsync(blockedVisible)).Contains("已有通过记录"),
            "公布后 R5 仍禁报且提示恢复真实结论。");
        await ExpectRegistrationFailureAsync(
            () => applications.ApproveAsync(teacher, tA1, waitingB.Id, waitingB.Version, default),
            ApplicationFailure.ReviewClosed, "审核结束并公布后不得再新增通过。");
        var waitingAfterPublish = await RowAsync(tA1, "b");
        Require(waitingAfterPublish.State == "Pending"
            && waitingAfterPublish.Version.SequenceEqual(waitingB.Version),
            "公布不得改变满额课题下的待审报名。");
        Require((await SnapshotTopicCountsAsync(topics, teacher, afterReviewYear)).SequenceEqual(beforeCounts),
            "公布后名额与报名计数仍保持一致。");
        Console.WriteLine("PASS #44 公布后 R5 禁报与 R7 满额事实不变");

        var immediateReviewNow = await ServerNowAsync(db);
        immediateBatch = await UpdateBatchAsync(immediateBatch, new BatchSettings(immediateYear,
            immediateReviewNow.AddHours(-2), immediateReviewNow.AddMinutes(-1),
            immediateReviewNow.AddMinutes(-1), immediateReviewNow.AddHours(2), 3, false));
        var cRow = await RowAsync(tC1, "c");
        await applications.ApproveAsync(teacher, tC1, cRow.Id, cRow.Version, default);
        var immediateResult = await GetOkAsync(httpC, "/me/result");
        var immediateMine = await GetOkAsync(httpC, $"/me/applications?year={immediateYear}");
        Require(immediateResult.Contains("已通过") && immediateResult.Contains(Title(marker, "即时甲"))
            && immediateResult.Contains("公布验收教师")
            && Article(immediateMine, Title(marker, "即时甲")).Contains("已通过")
            && Article(immediateMine, Title(marker, "即时乙")).Contains("已被其他课题录取")
            && immediateMine.Contains("已有通过记录"),
            "Immediate 模式应在审核结束前即时显示真实结果。");
        var immediateInfo = (await release.ReadAsync(admin, immediateYear, 0, 20, default)).Batches.Single();
        using var immediatePublish = await PostAsync(adminHttp, $"/results/{immediateBatch.Id}/publish", resultToken,
            new Dictionary<string, string> { ["Version"] = Convert.ToHexString(immediateInfo.Version) });
        Require(immediatePublish.StatusCode == HttpStatusCode.Conflict
            && (await HtmlAsync(immediatePublish)).Contains("仅“审核结束后公布”模式"),
            "Immediate 模式不得执行统一公布。");
        await ExpectReleaseFailureAsync(
            () => release.PublishAsync(admin, immediateBatch.Id, immediateInfo.Version, default),
            ResultReleaseFailure.NotEligible, "数据库过程必须拒绝即时显示批次的公布动作。");
        var immediateAfterPublish = (await release.ReadAsync(admin, immediateYear, 0, 20, default)).Batches.Single();
        Require(immediateAfterPublish.ResultMode == ResultModes.Immediate
            && immediateAfterPublish.PublishedAt is null && immediateAfterPublish.PublishedBy is null,
            "即时显示批次不得写入公布时间和公布人。");
        var immediateCounts = await SnapshotTopicCountsAsync(topics, teacher, immediateYear);
        Require(immediateCounts.Any(row => row.StartsWith($"{tC1}|1|1|1"))
            && immediateCounts.Any(row => row.StartsWith($"{tC2}|1|0|0"))
            && immediateCounts.Any(row => row.StartsWith($"{tOpen}|1|0|0")),
            "Immediate 模式通过后名额和报名计数应保持准确。");
        Console.WriteLine("PASS #44 Immediate 即时可见与公布拒绝分别验证");
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string token,
        Dictionary<string, string> fields)
    {
        using var content = new FormUrlEncodedContent(fields.Append(new("__RequestVerificationToken", token)));
        return await client.PostAsync(path, content);
    }

    private static async Task<string> GetOkAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Require(response.StatusCode == HttpStatusCode.OK,
            $"GET {url} 实际为 {(int)response.StatusCode}。");
        return await HtmlAsync(response);
    }

    private static string Section(string html)
    {
        var match = Regex.Match(html, @"<section\b[^>]*>.*?</section>", RegexOptions.Singleline);
        Require(match.Success, "页面缺少主体区域。");
        return match.Value;
    }

    private static string Article(string html, string title)
    {
        var match = Regex.Matches(html, @"<article class=""application"">.*?</article>", RegexOptions.Singleline)
            .Select(item => item.Value).Single(item => item.Contains(title));
        return match;
    }

    private static byte[] Version(byte value) => new byte[] { 0, 0, 0, 0, 0, 0, 0, value };

    private static async Task ExpectReleaseFailureAsync(Func<Task> action, ResultReleaseFailure expected, string message)
    {
        try
        {
            await action();
        }
        catch (ResultReleaseException error) when (error.Failure == expected)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }

    private static async Task ExpectRegistrationFailureAsync(Func<Task> action, ApplicationFailure expected, string message)
    {
        try
        {
            await action();
        }
        catch (RegistrationException error) when (error.Failure == expected)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }

    private static async Task<DateTime> ServerNowAsync(SqlConnection connection)
    {
        using var command = new SqlCommand("SELECT SYSUTCDATETIME()", connection);
        return (DateTime)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<List<string>> SnapshotRostersAsync(SessionKey teacher,
        IApplicationStore applications, IEnumerable<long> topicIds)
    {
        var rows = new List<string>();
        foreach (var topicId in topicIds.Order())
        {
            var roster = await applications.RosterAsync(teacher, topicId, new(PageSize: 50), default);
            rows.Add($"roster|{roster.TopicId}|{roster.Quota}|{roster.Approved}|{roster.TopicState}|{roster.ReviewState}|{roster.Total}");
            foreach (var row in roster.Rows.OrderBy(item => item.Id))
                rows.Add(string.Join("|", new object?[]
                {
                    row.Id, Convert.ToHexString(row.Version), row.StudentNo, row.Name, row.Major, row.Statement,
                    row.State, row.SubmittedAt, row.Reviewer, row.ReviewedAt, row.RejectReason, row.WithdrawnAt,
                    row.ClosedAt, row.CloseReason, row.ExitTeacher, row.ExitedAt, row.ExitReason, row.IsSelf,
                    row.HasPdf, row.CorrectionAdmin, row.CorrectedAt, row.CorrectionReason
                }.Select(value => value is null
                    ? "<null>"
                    : Convert.ToString(value, CultureInfo.InvariantCulture))));
        }
        return rows;
    }

    private static async Task<List<string>> SnapshotTopicCountsAsync(ITopicStore topics, SessionKey teacher,
        short year)
    {
        var catalog = await topics.BrowseAsync(teacher, new TopicFilter(Year: year, PageSize: 50), default);
        return catalog.Rows.OrderBy(row => row.Id)
            .Select(row => $"{row.Id}|{row.Quota}|{row.Registered}|{row.Approved}")
            .ToList();
    }

    private sealed class TestActor(HashSet<string> permissions) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, run) =>
            {
                context.User = CookieSessionEvents.CreateTicket(new(1, 1));
                context.Features.Set(new AccountSession("测试管理员", false, permissions));
                return run(context);
            });
            next(app);
        };
    }

    private sealed class FakeReleaseStore : IResultReleaseStore
    {
        public ResultReleaseFailure? Failure { get; set; }
        public (long Id, string Mode)? LastMode { get; private set; }
        public long? LastPublish { get; private set; }

        public Task<ResultReleasePage> ReadAsync(SessionKey actor, short? year, long offset, int pageSize,
            CancellationToken cancellationToken)
        {
            ThrowIfFailed();
            var start = new DateTime(2030, 6, 1);
            if (year == 2040)
            {
                var many = Enumerable.Range(1, 25).Select(i =>
                    new ResultReleaseBatch(i, (short)(2040 + i), start, start.AddDays(1),
                        i % 2 == 1 ? BatchWindowState.Ended : BatchWindowState.Active, ResultModes.AfterReview,
                        null, null, Version((byte)i))).ToArray();
                return Task.FromResult(new ResultReleasePage(year, many.Length,
                    many.Skip((int)Math.Min(offset, int.MaxValue)).Take(pageSize).ToArray()));
            }
            var page = new ResultReleasePage(year, 4,
            [
                new(1, 2030, start, start.AddDays(1), BatchWindowState.Ended, ResultModes.AfterReview,
                    null, null, Version(1)),
                new(2, 2031, start, start.AddDays(5), BatchWindowState.Active, ResultModes.AfterReview,
                    null, null, Version(2)),
                new(3, 2032, start, start.AddDays(1), BatchWindowState.Ended, ResultModes.Immediate,
                    null, null, Version(3)),
                new(4, 2033, start, start.AddDays(1), BatchWindowState.Ended, ResultModes.AfterReview,
                    start.AddDays(2), "测试管理员", Version(4))
            ]);
            return Task.FromResult(page);
        }

        public Task SetModeAsync(SessionKey actor, long id, byte[] version, string mode,
            CancellationToken cancellationToken)
        {
            ThrowIfFailed();
            LastMode = (id, mode);
            return Task.CompletedTask;
        }

        public Task PublishAsync(SessionKey actor, long id, byte[] version, CancellationToken cancellationToken)
        {
            ThrowIfFailed();
            LastPublish = id;
            return Task.CompletedTask;
        }

        private void ThrowIfFailed()
        {
            if (Failure is { } failure)
                throw new ResultReleaseException(failure);
        }
    }

    private sealed class FakeApplicationStore : IApplicationStore
    {
        public bool Visible { get; set; }

        public Task<MyResult?> ResultAsync(SessionKey actor, CancellationToken token) =>
            Task.FromResult<MyResult?>(Visible
                ? new("Approved", "公开题目甲", "公开导师", "联合导师")
                : new("Unpublished", null, null, null));

        public Task<ApplicationList> MineAsync(SessionKey actor, ApplicationFilter filter, CancellationToken token)
        {
            var submitted = new DateTime(2030, 6, 1, 1, 0, 0);
            var handled = new DateTime(2030, 6, 2, 1, 0, 0);
            if (Visible)
                return Task.FromResult(new ApplicationList(filter,
                    [new(2030, 0, 2, true, true, false)], 2,
                    [
                        new(2030, "公开题目甲", "陈述甲", "Approved", submitted, handled, null, 1, Version(1), false),
                        new(2030, "公开题目乙", "陈述乙", "Rejected", submitted, handled, "方向不符", 2, Version(2), false)
                    ]));
            return Task.FromResult(new ApplicationList(filter,
                [new(2030, 1, 2, true, true, true)], 4,
                [
                    new(2030, "待公布题目甲", "陈述甲", "Unpublished", submitted, null, null, 1, Version(1), false),
                    new(2030, "已撤回题目", "陈述乙", "Withdrawn", submitted, handled, null, 2, Version(2), false),
                    new(2030, "撤题题目", "陈述丙", "Invalidated", submitted, handled, "课题已撤回", 3, Version(3), false),
                    new(2030, "待审题目", "陈述丁", "Pending", submitted, null, null, 4, Version(4), false)
                ]));
        }

        public Task SubmitAsync(SessionKey actor, long topicId, string statement, Guid? pdfKey, CancellationToken token) =>
            Visible ? Task.CompletedTask : throw new RegistrationException(ApplicationFailure.Unpublished);

        public Task<Guid?> EditStatementAsync(SessionKey actor, long applicationId, byte[] version, string statement,
            Guid? pdfKey, CancellationToken token) => throw new NotSupportedException();
        public Task<Guid?> PdfKeyAsync(SessionKey actor, long applicationId, CancellationToken token) =>
            throw new NotSupportedException();
        public Task WithdrawAsync(SessionKey actor, long applicationId, byte[] version, CancellationToken token) =>
            throw new NotSupportedException();
        public Task RecordExitAsync(SessionKey actor, long topicId, long applicationId, byte[] version, bool confirmed,
            string reason, CancellationToken token) => throw new NotSupportedException();
        public Task ApproveAsync(SessionKey actor, long topicId, long applicationId, byte[] version,
            CancellationToken token) => throw new NotSupportedException();
        public Task RejectAsync(SessionKey actor, long topicId, long applicationId, byte[] version, string? reason,
            CancellationToken token) => throw new NotSupportedException();
        public Task<Roster> RosterAsync(SessionKey actor, long topicId, ApplicationFilter filter,
            CancellationToken token) => throw new NotSupportedException();
        public Task<AdviseeList> AdviseesAsync(SessionKey actor, AdviseeFilter filter, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ExitHistory> ExitHistoryAsync(SessionKey actor, ExitHistoryFilter filter, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<AdmissionCorrectionList> AdmissionCorrectionsAsync(SessionKey actor,
            AdmissionCorrectionFilter filter, CancellationToken token) => throw new NotSupportedException();
        public Task CorrectAdmissionAsync(SessionKey actor, long applicationId, byte[] version, bool confirmed,
            string reason, CancellationToken token) => throw new NotSupportedException();
    }
}
