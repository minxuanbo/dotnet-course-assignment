using System.Net;
using System.Text.RegularExpressions;
using Graduation.Infrastructure.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using static AuthHttpClient;
using WebProgram = Graduation.Web.Program;

internal static class TopicHttpTests
{
    private const string MajorA = "发布验收专业甲";
    private const string MajorB = "发布验收专业乙";

    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var withdraw = await client.PostAsync("/topics/1/withdraw", null);
        Require(withdraw.StatusCode == HttpStatusCode.Unauthorized, $"匿名撤题应返回 401，实际 {(int)withdraw.StatusCode}。");
        using var save = await client.PostAsync("/topics/1/edit", null);
        Require(save.StatusCode == HttpStatusCode.Unauthorized, $"匿名保存应返回 401，实际 {(int)save.StatusCode}。");
        using var edit = await client.GetAsync("/topics/1/edit");
        Require(edit.StatusCode == HttpStatusCode.Redirect && edit.Headers.Location?.AbsolutePath == "/login",
            $"匿名编辑须先登录，实际为 {(int)edit.StatusCode}。");
        using var page = await client.GetAsync("/topics/new");
        Require(page.StatusCode == HttpStatusCode.Redirect && page.Headers.Location?.AbsolutePath == "/login",
            $"匿名打开发布页应跳转到登录，实际为 {(int)page.StatusCode}。");
        using var confirmation = await client.GetAsync("/topics/1/publication");
        Require(confirmation.StatusCode == HttpStatusCode.Redirect && confirmation.Headers.Location?.AbsolutePath == "/login",
            $"匿名读取发布确认应跳转到登录，实际为 {(int)confirmation.StatusCode}。");
        using var post = await client.PostAsync("/topics", null);
        Require(post.StatusCode == HttpStatusCode.Unauthorized, "匿名发布应返回 401。");
        Console.WriteLine("PASS 匿名访问发布、确认、编辑需登录，发布、保存和撤题均返回 401");
    }

    public static async Task<(WebApplication, Uri, string)> StartAsync(string secretPath, string? applicationName = null,
        string? pdfDirectory = null)
    {
        var secrets = AuthSecrets.Read(secretPath);
        var config = GraduationSqlConnection.ForCourseDatabase(secrets.ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "课题 HTTP 验收只使用 Graduation_Test。");
        if (applicationName != null) config.ApplicationName = applicationName;

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name,
            EnvironmentName = "Production"
        });
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Graduation"] = config.ConnectionString
        };
        if (pdfDirectory is not null) settings["Applications:PdfDirectory"] = pdfDirectory;
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Logging.ClearProviders();
        var app = WebProgram.Build(builder);
        app.Urls.Add("https://127.0.0.1:0");
        await app.StartAsync();

        var address = new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri;
        var password = secrets.Passwords["T01"];
        return (app, address, password);
    }

    public static async Task RunSqlAsync(string secretPath)
    {
        var (host, address, password) = await StartAsync(secretPath);
        await using var app = host;
        using var lead = Create(address);
        using var other = Create(address);
        await SignInFixtureAsync(lead, "lead", password);
        await SignInFixtureAsync(other, "other", password);
        using var workspace = await lead.GetAsync("/workspace");
        Require((await HtmlAsync(workspace)).Contains("href=\"/topics/new\""), "授权教师应有发布入口。");
        using var page = await lead.GetAsync("/topics/new");
        Require(page.IsSuccessStatusCode, $"发布表单应返回 200，实际为 {(int)page.StatusCode}。");
        var token = await TokenAsync(page);
        var html = await HtmlAsync(page);
        var batch = OptionId(html, "2210–2211 学年");
        var majorA = OptionId(html, MajorA);
        var majorB = OptionId(html, MajorB);
        var marker = "fixture10-" + Guid.NewGuid().ToString("N");
        var fields = new KeyValuePair<string, string>[]
        {
            new("BatchId", batch), new("Title", marker + "-lead"),
            new("Summary", "保留的简介"), new("Requirements", "了解 C#"),
            new("Quota", "2"), new("MajorIds", majorA), new("MajorIds", majorB)
        };

        // The two identities deliberately isolate the profile check from the RBAC check.
        foreach (var suffix in new[] { "no-profile", "no-permission" })
        {
            using var denied = Create(address);
            await SignInFixtureAsync(denied, suffix, password);
            using var deniedPage = await denied.GetAsync("/topics/new");
            using var deniedWorkspace = await denied.GetAsync("/workspace");
            using var deniedPost = await PostAsync(denied, await TokenAsync(deniedWorkspace), fields);
            Require(deniedPage.StatusCode == HttpStatusCode.Forbidden && deniedPost.StatusCode == HttpStatusCode.Forbidden,
                $"{suffix} 账号应同时被发布页和发布请求拒绝，实际为 {(int)deniedPage.StatusCode} 和 {(int)deniedPost.StatusCode}。");
        }

        using var forgery = await PostAsync(lead, null, fields);
        Require(forgery.StatusCode == HttpStatusCode.BadRequest, "发布需要防伪令牌。");

        foreach (var field in new[] { "BatchId", "Title", "Summary", "Requirements", "Quota", "MajorIds" })
            await RejectFieldAsync(lead, token, fields.Where(value => value.Key != field), field);

        foreach (var field in new[] { "Title", "Summary", "Requirements" })
            await RejectFieldAsync(lead, token, ReplaceField(fields, field, " \t\u00A0\u3000 "), field);

        foreach (var quota in new[] { "0", "-1", "1.5", "2147483648", "abc" })
            await RejectFieldAsync(lead, token, ReplaceField(fields, "Quota", quota), "Quota", quota);

        await RejectFieldAsync(lead, token, ReplaceField(fields, "BatchId", long.MaxValue.ToString()), "BatchId");
        await RejectFieldAsync(lead, token, fields.Append(new("MajorIds", long.MaxValue.ToString())), "MajorIds", selected: majorA);

        await RejectFieldAsync(lead, token, ReplaceField(fields, "MajorIds", ""), "MajorIds");
        foreach (var (field, length) in new[] { ("Title", 121), ("Summary", 2001), ("Requirements", 1001) })
            await RejectFieldAsync(lead, token, ReplaceField(fields, field, new string('字', length)), field);

        using var otherPage = await other.GetAsync("/topics/new");
        var otherToken = await TokenAsync(otherPage);
        var leadFields = fields.Append(new("LeadId", long.MaxValue.ToString())).Append(new("MajorIds", majorA));
        var otherFields = ReplaceField(ReplaceField(fields, "Title", marker + "-other"), "MajorIds", majorB);
        var invalidFields = ReplaceField(ReplaceField(fields, "Title", marker + "-invalid"), "MajorIds", long.MaxValue.ToString());

        var responses = await Task.WhenAll(PostAsync(lead, token, leadFields), PostAsync(other, otherToken, otherFields),
            PostAsync(lead, token, invalidFields));
        using var published = responses[0];
        using var alsoPublished = responses[1];
        using var invalid = responses[2];
        Require(invalid.StatusCode == HttpStatusCode.BadRequest, "并行提交中的无效专业必须拒绝。");

        var leadLocation = await VerifyPublicationAsync(lead, published, marker + "-lead", "发布验收教师甲", [MajorA, MajorB]);
        var otherLocation = await VerifyPublicationAsync(other, alsoPublished, marker + "-other", "发布验收教师乙", [MajorB]);
        Require(leadLocation != otherLocation, "并行发布应得到各自的课题。");
        using var outside = await other.GetAsync(leadLocation);
        Require(outside.StatusCode == HttpStatusCode.Forbidden && !(await HtmlAsync(outside)).Contains(marker),
            "其他有发布权限的教师不可读该课题的发布确认。");

        Console.WriteLine($"PASS 发布 HTTP 校验、回显、权限、防伪、主指导、专业关联及并发。验收批次标记 {marker}");
    }

    private static async Task SignInFixtureAsync(HttpClient client, string suffix, string password)
    {
        using var login = await SignInAsync(client, $"fixture10-{suffix}", password);
        Require(login.StatusCode == HttpStatusCode.SeeOther, $"验收账号 {suffix} 登录返回 {(int)login.StatusCode}，预期 303。");
    }

    public static string OptionId(string html, string label)
    {
        var option = Regex.Match(html, $"<option[^>]*value=\"([0-9]+)\"[^>]*>{Regex.Escape(label)}</option>");
        Require(option.Success, $"发布表单缺少验收选项 {label}。");
        return option.Groups[1].Value;
    }

    private static IEnumerable<KeyValuePair<string, string>> ReplaceField(
        IEnumerable<KeyValuePair<string, string>> fields, string field, string value) =>
        fields.Where(pair => pair.Key != field).Append(new(field, value));

    private static async Task RejectFieldAsync(HttpClient client, string token,
        IEnumerable<KeyValuePair<string, string>> fields, string field, string? value = null, string? selected = null)
    {
        using var response = await PostAsync(client, token, fields);
        var html = await HtmlAsync(response);
        Require(response.StatusCode == HttpStatusCode.BadRequest && response.Headers.Location is null
            && Regex.IsMatch(html, $"<span[^>]*data-valmsg-for=\"{field}\"[^>]*>[^<]+</span>"),
            $"{field} 无效时应返回 400 和字段错误，实际为 {(int)response.StatusCode}。");
        if (field != "Summary")
            Require(html.Contains("保留的简介"), $"{field} 无效时应保留简介。");
        if (value is not null)
            Require(Regex.IsMatch(html, $"<input[^>]*name=\"{field}\"[^>]*value=\"{Regex.Escape(value)}\""),
                $"{field} 无效时应回显原输入。");
        if (selected is not null)
            Require(Regex.IsMatch(html, $"<option[^>]*selected=\"selected\"[^>]*value=\"{selected}\"|<option[^>]*value=\"{selected}\"[^>]*selected=\"selected\""),
                "无效专业应与先前有效的选择一起反馈。");
    }

    private static async Task<Uri> VerifyPublicationAsync(HttpClient client, HttpResponseMessage post,
        string title, string lead, string[] majors)
    {
        var location = post.Headers.Location;
        if (post.StatusCode != HttpStatusCode.SeeOther || location is null)
            throw new InvalidOperationException($"发布成功应 303 跳转至确认页，实际为 {(int)post.StatusCode}。");

        using var confirmation = await client.GetAsync(location);
        var html = await HtmlAsync(confirmation);
        Require(confirmation.IsSuccessStatusCode && html.Contains("发布成功") && html.Contains(title)
            && html.Contains("保留的简介") && html.Contains("了解 C#") && html.Contains("2210–2211 学年")
            && Regex.IsMatch(html, $@"<dt>主指导</dt>\s*<dd>{lead}</dd>")
            && Regex.IsMatch(html, @"<dt>名额</dt>\s*<dd>2</dd>")
            && Regex.IsMatch(html, @"<dt>发布时已报名人数</dt>\s*<dd>0</dd>"), "确认页应展示已提交的课题及初始人数。");
        foreach (var major in new[] { MajorA, MajorB })
            Require(Regex.Matches(html, major).Count == (majors.Contains(major) ? 1 : 0), "发布专业必须完整且不重复。");
        return location;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string? token,
        IEnumerable<KeyValuePair<string, string>> fields)
    {
        using var content = new FormUrlEncodedContent(token is null ? fields : fields.Append(new("__RequestVerificationToken", token)));
        return await client.PostAsync("/topics", content);
    }
}
