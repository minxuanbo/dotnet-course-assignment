using System.Net;
using System.Text.RegularExpressions;
using Graduation.Application.Applications;
using Graduation.Infrastructure.Applications;
using Graduation.Infrastructure.Authentication;
using static AuthHttpClient;

internal static class ResultHttpTests
{
    public static async Task RunSqlAsync(string path)
    {
        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        var connection = AuthSecrets.Read(path).ConnectionString;
        var account = (await new SqlAccountAuthStore(connection).FindLoginAsync("fixture21-7", default))!;
        try
        {
            await new SqlApplicationStore(connection).ResultAsync(new(account.Account.Id, account.SessionVersion + 1), default);
            throw new InvalidOperationException("失效会话不能读取归属。");
        }
        catch (RegistrationException e) when (e.Failure == ApplicationFailure.Forbidden) { }
        Console.WriteLine("PASS 080 拒绝错误会话版本");

        async Task<HttpClient> Login(int n)
        {
            var client = Create(address);
            using var login = await SignInAsync(client, $"fixture21-{n}", password);
            Require(login.StatusCode == HttpStatusCode.SeeOther, $"夹具 {n} 登录失败，HTTP {(int)login.StatusCode}。");
            return client;
        }

        using var lead = await Login(0);
        using var noProfile = await Login(4);
        using var denied = await lead.GetAsync("/me/result");
        using var missing = await noProfile.GetAsync("/me/result");
        Require(denied.StatusCode == HttpStatusCode.Forbidden && missing.StatusCode == HttpStatusCode.Forbidden
            && !(await Page(lead, "/workspace")).Contains("/me/result"), "无权限或无学生资料应拒绝查询。");
        Console.WriteLine("PASS 无权限及无学生资料均 403，无权限时无入口");

        using var unmatched = await Login(8);
        Require((await Page(unmatched, "/workspace")).Contains("href=\"/me/result\""), "缺少我的毕设入口。");
        CheckUnmatched(await Page(unmatched, "/me/result"));
        Console.WriteLine("PASS 工作区授权入口和未匹配提示");

        using var matched = await Login(7);
        var result = await Page(matched, "/me/result");
        CheckGroup(result);
        Require(!result.Contains("/me/applications"), "仅有结果权限不能显示报名入口。");
        Console.WriteLine("PASS 唯一课题、主指导和两位已接受的联指，无待响应及拒绝者");

        using var other = await Login(6);
        var id = account.Account.Id;
        var forged = $"/me/result?studentId={id}&userId={id}&studentNo=fixture21-7";
        var own = await Page(other, forged);
        Require(own.Contains("归属验收乙") && own.Contains("归属教师0") && own.Contains("—")
            && !own.Contains("归属验收甲") && !own.Contains("归属教师1"), "查询参数不可切换归属。");
        CheckUnmatched(await Page(unmatched, forged));
        Console.WriteLine("PASS 伪造他人编号仍仅见本人乙题，无联指显示破折号，未匹配者仍无结果");

        using var student = await Login(5);
        var history = await Page(student, "/me/applications");
        var topic = await Topic(lead, "甲");
        if (history.Contains(">待审核</span>"))
        {
            CheckUnmatched(await Page(student, "/me/result"));
            await Review(lead, topic, "approve");
            history = await Page(student, "/me/applications");
            Console.WriteLine("PASS 通过前无归属，审核通过 303");
        }
        if (history.Contains(">已通过</span>"))
        {
            CheckGroup(await Page(student, "/me/result"));
            Require(history.Contains("已被其他课题录取"), "跨批次待审志愿应失效。");
            await Review(lead, topic, "exit");
            history = await Page(student, "/me/applications");
            Console.WriteLine("PASS 同一会话立即展示甲题指导组，跨学年乙题失效，教师办理退出 303");
        }
        var exited = await Page(student, forged);
        Require(exited.Contains("已退出") && exited.Contains("当前没有归属课题")
            && exited.Contains("href=\"/me/applications\"") && !exited.Contains("归属验收")
            && !exited.Contains("归属教师") && !exited.Contains("尚未匹配") && !exited.Contains("/exit")
            && !exited.Contains("已线下确认"), "退出后只能提示无当前归属并提供历史入口。");
        Require(history.Contains(">已退出</span>") && history.Contains("已线下确认")
            && history.Contains("已被其他课题录取") && !history.Contains(">待审核</span>")
            && !history.Contains(">已通过</span>"), "退出历史和失效记录应保留。");
        var next = await Topic(student, "新题");
        using var page = await student.GetAsync(next);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            { ["Statement"] = "退出后禁报", ["__RequestVerificationToken"] = await TokenAsync(page) });
        using var retry = await student.PostAsync(next + "/applications", form);
        Require(retry.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(retry)).Contains("已有通过记录"),
            "退出后不能跨批次重新报名。");
        Console.WriteLine("PASS 退出后仅显示无归属和历史入口，失效不恢复，新题直报 409");
    }

    private static async Task<string> Topic(HttpClient client, string label)
    {
        var list = await Page(client, "/topics?q=归属验收" + label);
        var match = Regex.Match(list, $"<td>归属验收{label}</td>.*?href=\"(/topics/[0-9]+)", RegexOptions.Singleline);
        Require(match.Success, $"未找到归属验收{label}。");
        return match.Groups[1].Value;
    }

    private static async Task Review(HttpClient lead, string topic, string action)
    {
        using var roster = await lead.GetAsync(topic + "/applications?q=fixture21-5");
        var html = await HtmlAsync(roster);
        var target = Regex.Match(html, $"action=\"({topic}/applications/[0-9]+/{action})[^\"]*\"[^>]*>\\s*<input[^>]*name=\"Version\" value=\"([0-9A-F]+)\"");
        Require(target.Success && html.Contains("归属学生5"), $"未找到学生 5 的 {action} 表单。");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Version"] = target.Groups[2].Value, ["Confirmed"] = "true", ["Reason"] = "已线下确认",
            ["__RequestVerificationToken"] = await TokenAsync(roster)
        });
        using var response = await lead.PostAsync(target.Groups[1].Value, form);
        Require(response.StatusCode == HttpStatusCode.SeeOther, $"{action} 失败，HTTP {(int)response.StatusCode}。");
    }

    private static async Task<string> Page(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Require(response.StatusCode == HttpStatusCode.OK && response.Headers.CacheControl?.NoStore == true,
            $"GET {url} 应为 200 且禁止缓存，实际 {(int)response.StatusCode}。");
        return await HtmlAsync(response);
    }

    private static void CheckUnmatched(string page) =>
        Require(page.Contains("尚未匹配") && !page.Contains("已退出") && !page.Contains("归属验收")
            && !page.Contains("归属教师"), "通过前不能显示归属或退出记录。");

    private static void CheckGroup(string page) =>
        Require(page.Contains("已通过") && page.Contains("归属验收甲") && !page.Contains("归属验收乙")
            && page.Contains("主指导") && page.Contains("归属教师0") && page.Contains("联合指导")
            && page.Contains("归属教师1、归属教师2") && !page.Contains("归属教师3") && !page.Contains("归属教师4")
            && !page.Contains("陈述") && !page.Contains("/exit"), "应仅展示甲题及主指导和两位已接受联指。");

    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var page = await client.GetAsync("/me/result");
        Require(page.StatusCode == HttpStatusCode.Redirect && page.Headers.Location?.AbsolutePath == "/login",
            $"匿名查看我的毕设应跳转到登录，实际 {(int)page.StatusCode}。");
        Console.WriteLine("PASS 匿名访问我的毕设需登录");
    }
}
