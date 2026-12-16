using System.Net;
using System.Text.RegularExpressions;
using Graduation.Application.Authentication;
using Graduation.Application.Batches;
using Graduation.Infrastructure.Authentication;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static AuthHttpClient;
using WebProgram = Graduation.Web.Program;

internal static class BatchHttpTests
{
    private sealed class TestAdmin : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, run) =>
            {
                context.User = CookieSessionEvents.CreateTicket(new(1, 1));
                context.Features.Set(new AccountSession("测试管理员", false, new HashSet<string> { "batch.manage" }));
                return run(context);
            });
            next(app);
        };
    }

    private sealed class BatchFixture : IBatchStore
    {
        public bool RejectOpen { get; set; } = true;

        public Task<BatchPage> ReadAsync(SessionKey actor, long? id, short? schoolYear, long offset, int pageSize,
            CancellationToken cancellationToken)
        {
            var start = new DateTime(2030, 6, 1);
            var settings = new BatchSettings(2030, start, start.AddHours(1), start.AddMinutes(59), start.AddHours(2), 3, false);
            var batch = new Batch(1, settings, false, BitConverter.GetBytes(1L), BatchWindowState.Closed, BatchWindowState.NotStarted);
            return Task.FromResult(schoolYear is 2031 ? new BatchPage(0, [], 2030) : new BatchPage(1, [batch], 2030));
        }

        public Task<int> SaveAsync(SessionKey actor, long? id, byte[]? version, BatchSettings settings,
            CancellationToken cancellationToken) => Task.FromResult(0);

        public Task SetRegistrationAsync(SessionKey actor, long id, byte[] version, bool open,
            CancellationToken cancellationToken) => open && RejectOpen
            ? throw new BatchException(BatchFailure.ReviewOrder)
            : Task.CompletedTask;

        public Task DeleteAsync(SessionKey actor, long id, byte[] version,
            CancellationToken cancellationToken) => Task.CompletedTask;
    }

    public static async Task ReviewOrderAsync()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        var migration = File.ReadAllText(Path.Combine(root, "database/091-t37-review-order.sql"));
        Require(!migration.Contains("@RequireSequentialWindows", StringComparison.Ordinal)
            && migration.Contains("IF @Id IS NULL", StringComparison.Ordinal)
            && migration.Contains("IF @Open = 1 AND EXISTS (SELECT 1 FROM dbo.Batch WHERE Id = @Id AND ReviewStart < RegEnd)",
                StringComparison.Ordinal)
            && Regex.Matches(migration, "THROW 51206").Count == 2,
            "SQL 契约必须默认强制顺序窗口，重开与保存均返回稳定错误码 51206。");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name, EnvironmentName = "Production"
        });
        builder.Configuration["ConnectionStrings:Graduation"] = null;
        builder.Configuration["Batches:RequireSequentialWindows"] = "false";
        builder.Services.AddSingleton<IStartupFilter, TestAdmin>();
        var batchStore = new BatchFixture();
        builder.Host.ConfigureContainer<IServiceCollection>((_, services) => services.AddSingleton<IBatchStore>(batchStore));
        builder.Logging.ClearProviders();
        await using var app = WebProgram.Build(builder);
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        using var client = Create(new Uri(app.Urls.Single()));
        using var page = await client.GetAsync("/batches/new");
        page.EnsureSuccessStatusCode();
        Require((await HtmlAsync(page)).Contains("审核开始不得早于报名结束"),
            "新增页应说明审核开始时间限制。");
        var token = await TokenAsync(page);
        var fields = new Dictionary<string, string>
        {
            ["SchoolYear"] = "2030", ["WishLimit"] = "3", ["Version"] = "0000000000000001",
            ["RegStart"] = "2030-06-01T08:00", ["RegEnd"] = "2030-06-01T09:00",
            ["ReviewStart"] = "2030-06-01T08:59", ["ReviewEnd"] = "2030-06-01T10:00",
            ["RequireSequentialWindows"] = "false"
        };
        foreach (var path in new[] { "/batches", "/batches/1/edit" })
        {
            using var response = await PostAsync(client, path, token, fields);
            Require(response.StatusCode == HttpStatusCode.BadRequest
                && Regex.IsMatch(await HtmlAsync(response), "data-valmsg-for=\"ReviewStart\"[^>]*>审核开始不得早于报名结束")
                , $"{path} 应拒绝重叠时间并定位审核开始，实际 {(int)response.StatusCode}。");
        }
        foreach (var time in new[] { "09:00", "09:01" })
        {
            fields["ReviewStart"] = "2030-06-01T" + time;
            using var saved = await PostAsync(client, "/batches/1/edit?year=2030&page=2&pageSize=10", token, fields);
            Require(saved.StatusCode == HttpStatusCode.SeeOther && KeepsBatchQuery(saved),
                $"审核从 {time} 开始应允许保存并保留筛选分页。");
        }
        using (var created = await PostAsync(client, "/batches?year=2030&page=2&pageSize=10", token, fields))
            Require(created.StatusCode == HttpStatusCode.SeeOther && KeepsBatchQuery(created),
                "新增成功后的 303 应保留筛选分页。");
        using var edit = await client.GetAsync("/batches/1/edit");
        var html = await HtmlAsync(edit);
        Require(html.Contains("2030-06-01T08:59") && html.Contains("2030-06-01T09:00")
            && html.Contains("当前审核开始时间早于报名结束"), "编辑应提示历史冲突并保留原始时间。");
        using var filteredEdit = await client.GetAsync("/batches/1/edit?year=2030&page=2&pageSize=10");
        filteredEdit.EnsureSuccessStatusCode();
        Require(WebUtility.HtmlDecode(await HtmlAsync(filteredEdit))
                .Contains("action=\"/batches/1/edit?year=2030&page=2&pageSize=10\""),
            "从筛选列表进入编辑后，表单提交地址应保留筛选分页。");
        using var list = await client.GetAsync("/batches");
        var listing = await HtmlAsync(list);
        Require(listing.Contains("请先调整审核时间") && !listing.Contains("打开报名"),
            "列表应提示历史冲突并阻止重新开放。");
        using var filtered = await client.GetAsync("/batches?year=2031");
        Require((await HtmlAsync(filtered)).Contains("查看 2030"),
            "筛选后仍应能定位其他学年的冲突。");
        using var reopen = await PostAsync(client, "/batches/1/open", token,
            new Dictionary<string, string> { ["version"] = "0000000000000001" });
        Require(reopen.StatusCode == HttpStatusCode.BadRequest
            && (await HtmlAsync(reopen)).Contains("审核开始不得早于报名结束"),
            "冲突批次即使直接提交重开请求也必须返回稳定错误。");
        batchStore.RejectOpen = false;
        using (var opened = await PostAsync(client, "/batches/1/open?year=2030&page=2&pageSize=10", token,
                   new Dictionary<string, string> { ["version"] = "0000000000000001" }))
            Require(opened.StatusCode == HttpStatusCode.SeeOther && KeepsBatchQuery(opened),
                "打开报名的 303 应保留筛选分页。");
        using (var closed = await PostAsync(client, "/batches/1/close?year=2030&page=2&pageSize=10", token,
                   new Dictionary<string, string> { ["version"] = "0000000000000001" }))
            Require(closed.StatusCode == HttpStatusCode.SeeOther && KeepsBatchQuery(closed),
                "关闭报名的 303 应保留筛选分页。");
        using (var deleted = await PostAsync(client, "/batches/1/delete?year=2030&page=2&pageSize=10", token,
                   new Dictionary<string, string> { ["version"] = "0000000000000001", ["confirmed"] = "true" }))
            Require(deleted.StatusCode == HttpStatusCode.SeeOther && KeepsBatchQuery(deleted),
                "删除批次的 303 应保留筛选分页。");
        Console.WriteLine("PASS #37 默认强制顺序窗口：新增、编辑、重开、历史冲突与伪造配置均被拒绝；成功 303 保留筛选分页");
    }

    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/batches");
        Require(response.StatusCode == HttpStatusCode.Redirect
            && response.Headers.Location?.AbsolutePath == "/login",
            $"匿名访问批次管理应跳转登录，实际为 {(int)response.StatusCode}。");
        using var delete = await client.PostAsync("/batches/1/delete", null);
        Require(delete.StatusCode == HttpStatusCode.Unauthorized,
            $"匿名删除批次应返回 401，实际为 {(int)delete.StatusCode}。");
        Console.WriteLine("PASS GET /batches 匿名访问需登录");
    }

    public static async Task RunSqlAsync(string secretPath)
    {
        var secrets = AuthSecrets.Read(secretPath);
        Require(GraduationSqlConnection.ForCourseDatabase(secrets.ConnectionString).InitialCatalog == "Graduation_Test",
            "批次验收仅允许使用 Graduation_Test。");

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name,
            EnvironmentName = "Production"
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Graduation"] = secrets.ConnectionString
        });
        builder.Logging.ClearProviders();
        await using var app = WebProgram.Build(builder);
        app.Urls.Add("https://127.0.0.1:0");
        await app.StartAsync();

        var address = new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri;
        using var admin = Create(address);
        using var student = Create(address);
        using var adminLogin = await SignInAsync(admin, "admin", secrets.Passwords["admin"]);
        using var studentLogin = await SignInAsync(student, "S01", secrets.Passwords["S01"]);
        Require(adminLogin.StatusCode == HttpStatusCode.SeeOther && studentLogin.StatusCode == HttpStatusCode.SeeOther,
            "请准备 #03 已完成改密的验收账号。");

        using var denied = await student.GetAsync("/batches");
        Require(denied.StatusCode == HttpStatusCode.Forbidden, "学生无法打开批次管理。");
        using var workspace = await student.GetAsync("/workspace");
        using var deniedWrite = await PostAsync(student, "/batches", await TokenAsync(workspace), []);
        Require(deniedWrite.StatusCode == HttpStatusCode.Forbidden, "未授权写请求应被拒绝。");

        using var newPage = await admin.GetAsync("/batches/new");
        newPage.EnsureSuccessStatusCode();
        var formToken = await TokenAsync(newPage);
        var year = await FindUnusedYearAsync(admin);
        var values = new Dictionary<string, string>
        {
            ["SchoolYear"] = year.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["WishLimit"] = "1",
            ["RegStart"] = "2000-01-02T08:30",
            ["RegEnd"] = "2000-01-03T08:30",
            ["ReviewStart"] = "2000-01-03T08:30",
            ["ReviewEnd"] = "2099-01-01T08:30"
        };
        using var confirm = await PostAsync(admin, "/batches", formToken, values);
        Require(confirm.StatusCode == HttpStatusCode.BadRequest && (await HtmlAsync(confirm)).Contains("可报 0 份"),
            "L=1 需明确确认。");

        values["WishLimit"] = "0";
        using var invalidLimit = await PostAsync(admin, "/batches", formToken, values);
        Require(invalidLimit.StatusCode == HttpStatusCode.BadRequest, "必须拒绝非正 L。");
        values["WishLimit"] = "1";
        values["ConfirmZero"] = "true";
        var reviewStart = values["ReviewStart"];
        values["ReviewStart"] = "2000-01-01T08:30";
        using var overlap = await PostAsync(admin, "/batches", formToken, values);
        Require(overlap.StatusCode == HttpStatusCode.BadRequest
            && (await HtmlAsync(overlap)).Contains("审核开始不得早于报名结束"),
            "SQL 与 UI 均必须默认拒绝审核早于报名结束的批次。");
        values["ReviewStart"] = reviewStart;
        var regEnd = values["RegEnd"];
        values["RegEnd"] = values["RegStart"];
        using var invalidWindow = await PostAsync(admin, "/batches", formToken, values);
        Require(invalidWindow.StatusCode == HttpStatusCode.BadRequest, "必须拒绝等长报名区间。");
        values["RegEnd"] = regEnd;
        var reviewEnd = values["ReviewEnd"];
        values["ReviewEnd"] = "1999-01-01T08:30";
        using var invalidReview = await PostAsync(admin, "/batches", formToken, values);
        Require(invalidReview.StatusCode == HttpStatusCode.BadRequest, "必须拒绝倒置的审核区间。");
        values["ReviewEnd"] = reviewEnd;
        using var created = await PostAsync(admin, "/batches", formToken, values);
        Require(created.StatusCode == HttpStatusCode.SeeOther, "明确确认后可创建重叠窗口的 L=1 批次。");
        using var duplicate = await PostAsync(admin, "/batches", formToken, values);
        Require(duplicate.StatusCode == HttpStatusCode.Conflict, "重复学年应返回冲突。");

        using var listed = await admin.GetAsync($"/batches?year={year}&pageSize=10");
        var listing = await HtmlAsync(listed);
        Require(listed.IsSuccessStatusCode && listing.Contains("北京时间") && listing.Contains("2000-01-02 08:30")
            && listing.Contains("已关闭") && listing.Contains("可审核"), "新批次关闭报名，审核独立，并显示北京时间。");
        var edit = Regex.Match(listing, "href=\"(/batches/([0-9]+)/edit)(?:\\?[^\"]*)?\"");
        Require(edit.Success, "列表必须提供编辑入口。");
        var basePath = "/batches/" + edit.Groups[2].Value;
        using var editPage = await admin.GetAsync(edit.Groups[1].Value);
        editPage.EnsureSuccessStatusCode();
        var stale = Version(await HtmlAsync(editPage));
        values["Version"] = stale;
        values["WishLimit"] = "3";
        using var edited = await PostAsync(admin, basePath + "/edit", await TokenAsync(editPage), values);
        Require(edited.StatusCode == HttpStatusCode.SeeOther, "批次配置应可编辑。");

        using var afterEdit = await admin.GetAsync($"/batches?year={year}");
        var updated = await HtmlAsync(afterEdit);
        Require(updated.Contains("<td>2</td>"), "L=3 在列表显示实际可报 2 份。");

        using var staleOpen = await PostAsync(admin, basePath + "/open", formToken, new() { ["Version"] = stale });
        Require(staleOpen.StatusCode == HttpStatusCode.Conflict, "旧版本不能打开报名。");
        using var opened = await PostAsync(admin, basePath + "/open", formToken, new() { ["Version"] = Version(updated) });
        Require(opened.StatusCode == HttpStatusCode.SeeOther, "当前版本可以打开报名。");
        using var openPage = await admin.GetAsync($"/batches?year={year}");
        var openHtml = await HtmlAsync(openPage);
        Require(openHtml.Contains("已截止") && openHtml.Contains("可审核"), "历史报名窗打开开关后显示已截止，审核保持可审核。");
        using var closed = await PostAsync(admin, basePath + "/close", formToken, new() { ["Version"] = Version(openHtml) });
        Require(closed.StatusCode == HttpStatusCode.SeeOther, "当前版本可以关闭报名。");
        using var closedPage = await admin.GetAsync($"/batches?year={year}");
        var closedHtml = await HtmlAsync(closedPage);
        Require(closedHtml.Contains("已关闭") && closedHtml.Contains("可审核"), "关闭报名不关闭审核。");
        Console.WriteLine("PASS 批次 HTTP 授权、创建编辑、筛选、北京时间、L=1 确认、版本冲突和报名开关");
    }

    private static async Task<int> FindUnusedYearAsync(HttpClient client)
    {
        for (var year = 2199; year >= 2100; year--)
        {
            using var page = await client.GetAsync($"/batches?year={year}");
            page.EnsureSuccessStatusCode();
            if ((await HtmlAsync(page)).Contains("没有符合条件的记录"))
                return year;
        }

        throw new InvalidOperationException("批次验收预留测试学年已用完。");
    }

    private static string Version(string html)
    {
        var match = Regex.Match(html, "name=\"Version\"[^>]*value=\"([0-9A-F]{16})\"");
        Require(match.Success, "批次表单缺少当前版本。");
        return match.Groups[1].Value;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string token,
        Dictionary<string, string> fields)
    {
        using var content = new FormUrlEncodedContent(fields.Append(new("__RequestVerificationToken", token)));
        return await client.PostAsync(path, content);
    }

    private static bool KeepsBatchQuery(HttpResponseMessage response)
    {
        var location = response.Headers.Location?.OriginalString;
        return location?.StartsWith("/batches?", StringComparison.Ordinal) == true
            && location.Contains("year=2030", StringComparison.Ordinal)
            && location.Contains("page=2", StringComparison.Ordinal)
            && location.Contains("pageSize=10", StringComparison.Ordinal);
    }
}
