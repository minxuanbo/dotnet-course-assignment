using System.Net;
using System.Text.RegularExpressions;
using Graduation.Infrastructure.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using static AuthHttpClient;
using WebProgram = Graduation.Web.Program;

internal static class BatchHttpTests
{
    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/batches");
        Require(response.StatusCode == HttpStatusCode.Redirect
            && response.Headers.Location?.AbsolutePath == "/login",
            $"匿名访问批次管理应跳转登录，实际为 {(int)response.StatusCode}。");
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
            ["RegEnd"] = "2099-01-02T08:30",
            ["ReviewStart"] = "2000-01-01T08:30",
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
        var edit = Regex.Match(listing, "href=\"(/batches/([0-9]+)/edit)\"");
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
        Require(openHtml.Contains("开放中") && openHtml.Contains("可审核"), "当前时间内打开报名生效，审核保持开放。");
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
}
