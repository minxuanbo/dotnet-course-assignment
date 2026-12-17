using System.Net;
using System.Text.RegularExpressions;
using static AuthHttpClient;

internal static class DiscoveryHttpTests
{
    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        foreach (var url in new[] { "/topics", "/topics/1" })
        {
            using var page = await client.GetAsync(url);
            Require(page.StatusCode == HttpStatusCode.Redirect && page.Headers.Location?.AbsolutePath == "/login",
                $"匿名访问 {url} 应跳转登录，实际为 {(int)page.StatusCode}。");
        }
        Console.WriteLine("PASS 匿名访问目录及详情需登录");
    }

    internal static async Task<string> ReadAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Require(response.IsSuccessStatusCode, $"GET {url} 实际为 {(int)response.StatusCode}。");
        return await HtmlAsync(response);
    }

    internal static string Link(string html, string label)
    {
        var link = Regex.Match(html, $"<a\\b[^>]*href=\"([^\"]+)\"[^>]*>\\s*(?:<svg[^>]*>.*?</svg>)?{Regex.Escape(label)}\\s*</a>");
        Require(link.Success, $"缺少{label}链接。");
        return link.Groups[1].Value;
    }

    internal static string Option(string html, string name)
    {
        var option = Regex.Match(html, $"<option[^>]*value=\"([0-9]+)\"[^>]*>{name}");
        Require(option.Success, $"缺少{name}选项。");
        return option.Groups[1].Value;
    }

    private static async Task VerifyScopeAsync(Uri address, string password, HttpClient student, string publicUrl)
    {
        using var admin = Create(address);
        using var login = await SignInAsync(admin, "fixture11-admin", password);
        Require(login.StatusCode == HttpStatusCode.SeeOther, "管理账号未登录。");
        var withdrawn = await ReadAsync(admin, "/topics?year=2211&status=已撤回");
        Require(withdrawn.Contains("目录撤回") && withdrawn.Contains("共 1 条"), "批次管理员应可查撤回历史。");
        var history = Link(withdrawn, "详情");
        Require((await ReadAsync(admin, history)).Contains("已撤回"), "管理员应能查看撤回详情。");

        using var denied = await student.GetAsync(history);
        Require(denied.StatusCode == HttpStatusCode.Forbidden && !(await HtmlAsync(denied)).Contains("目录撤回"),
            "学生不得直访已撤回课题。");

        foreach (var (suffix, count) in new[] { ("lead", 14), ("joint", 3), ("waiting", 0), ("other", 1) })
        {
            using var teacher = Create(address);
            using var session = await SignInAsync(teacher, $"fixture11-{suffix}", password);
            Require(session.StatusCode == HttpStatusCode.SeeOther, $"教师 {suffix} 未登录。");
            var list = await ReadAsync(teacher, "/topics");
            var participant = suffix is "lead" or "joint";
            Require(list.Contains($"共 {count} 条") && Regex.Matches(list, ">详情</a>").Count == count
                && list.Contains("目录甲·待审") == participant && list.Contains("目录专业乙") == participant
                && list.Contains("目录联指") == participant && list.Contains("2211–2212") == participant
                && list.Contains("目录外专业") == (suffix == "other") && list.Contains("已截止") == (suffix == "other")
                && list.Contains("目录撤回") == (suffix == "lead"), $"{suffix} 可见范围、选项或总数不符。");
            using var detail = await teacher.GetAsync(publicUrl);
            Require(participant ? detail.IsSuccessStatusCode :
                detail.StatusCode == HttpStatusCode.Forbidden && !(await HtmlAsync(detail)).Contains("目录甲"),
                $"{suffix} 直接访问详情的权限不符。");
        }
        Console.WriteLine("PASS 管理员撤回历史、主指导、兼有目录权限的联指和待响应教师、跨题详情 403");
    }

    public static async Task RunSqlAsync(string secretPath)
    {
        var (server, address, password) = await TopicHttpTests.StartAsync(secretPath);
        await using var app = server;
        using var student = Create(address);
        using var login = await SignInAsync(student, "fixture11-student", password);
        Require(login.StatusCode == HttpStatusCode.SeeOther, $"目录学生登录实际为 {(int)login.StatusCode}。");
        using var response = await student.GetAsync("/topics?year=2211");
        var html = await HtmlAsync(response);
        Require(response.IsSuccessStatusCode && html.Contains("目录甲·待审") && html.Contains("共 13 条")
            && !html.Contains("目录撤回") && !html.Contains("保密陈述"),
            $"学生学年目录应仅见公开课题和聚合人数，实际为 {(int)response.StatusCode}。");
        Console.WriteLine("PASS 学生学年目录");

        Require((await ReadAsync(student, "/workspace")).Contains("href=\"/topics\""), "缺少课题目录入口。");
        var leadId = Option(html, "目录主指导");
        var jointId = Option(html, "目录联指");
        var majorId = Option(html, "目录专业乙");
        var combined = $"/topics?year=2211&teacherId={jointId}&majorId={majorId}&q=检索样例%25_%5B&status=已满";
        var result = await ReadAsync(student, combined);
        Require(result.Contains("共 1 条") && result.Contains("目录甲·通过")
            && result.Contains("已满") && !result.Contains("目录甲·退出"), "联指、专业、简介与满额组合应只命中通过样例。");
        foreach (var (query, count) in new[] { ($"teacherId={jointId}", 3), ($"teacherId={leadId}", 13),
                     ($"majorId={majorId}", 3), ("q=目录甲", 3), ("q=%25", 3), ("status=可报名", 12) })
            Require((await ReadAsync(student, "/topics?year=2211&" + query)).Contains($"共 {count} 条"),
                $"单项筛选 {query} 结果不符。");
        var first = await ReadAsync(student, $"/topics?year=2211&teacherId={leadId}&q=目录&pageSize=10");
        var second = await ReadAsync(student, Link(first, "下一页"));
        Require(Regex.Matches(first, ">详情</a>").Count == 10 && Regex.Matches(second, ">详情</a>").Count == 3
            && second.Contains("目录甲·待审") && !first.Contains("目录甲·待审") && Link(second, "重置") == "/topics",
            "筛选翻页应稳定，重置应清除条件。");
        var empty = await ReadAsync(student, "/topics?year=2211&q=不存在的目录");
        Require(empty.Contains("没有符合条件的记录") && Link(empty, "清空筛选") == "/topics", "无结果应可清空筛选。");
        var beyond = await ReadAsync(student, "/topics?year=2211&q=目录甲&page=2&pageSize=10");
        Require(beyond.Contains("共 3 条") && beyond.Contains("没有符合条件的记录")
            && beyond.Contains("2212–2213 学年") && Option(beyond, "目录联指") == jointId,
            "超出末页仍保留匹配总数、可见学年与指导教师选项。");
        Console.WriteLine("PASS 单项、组合、字面量、分页、重置和空态");

        foreach (var (title, registered, approved, remaining, status) in new[]
                 { ("待审", 2, 0, 1, "可报名"), ("通过", 2, 1, 0, "已满"), ("退出", 1, 0, 1, "可报名") })
        {
            var row = second.Split("<tr>").Single(part => part.Contains("目录甲·" + title));
            Require(row.Contains($"<td>{registered}</td><td>{approved} / 1</td><td>{remaining}</td>")
                && row.Contains($"<td>{status}</td>"), $"{title}的目录计数或状态不符。");
            var detail = await ReadAsync(student, Link(row, "详情"));
            Require(detail.Contains("目录甲·" + title) && detail.Contains($"已报名 {registered} 人")
                && detail.Contains($"已通过 {approved} / 1") && detail.Contains($"剩余 {remaining} 人")
                && detail.Contains(status) && detail.Contains("目录主指导") && detail.Contains("目录联指")
                && detail.Contains("目录专业甲") && detail.Contains("目录专业乙") && detail.Contains("检索样例%_[")
                && detail.Contains("熟悉数据库") && detail.Contains("北京时间") && detail.Contains("2020-01-01 08:00")
                && detail.Contains("专业不匹配") && !detail.Contains("保密") && !detail.Contains("目录候选"),
                $"{title}样例的详情字段、实时人数、专业或指导组不符。");
            var back = await ReadAsync(student, Link(detail, "返回列表"));
            Require(back.Contains("第 2 页") && back.Contains("共 13 条") && back.Contains("目录甲·待审")
                && Regex.Matches(back, ">详情</a>").Count == 3 && back.Contains("value=\"目录\""),
                "从详情返回应恢复原查询和页码。");
        }
        var closed = await ReadAsync(student, "/topics?year=2212");
        var zero = await ReadAsync(student, Link(closed, "详情"));
        Require(zero.Contains("已截止") && zero.Contains("已报名 0 人") && zero.Contains("剩余 1 人"),
            "零报名的截止课题应显示剩余名额。");
        Console.WriteLine("PASS 三个时点的报名与余量、截止、零记录、列表返回");

        await VerifyScopeAsync(address, password, student, Link(result, "详情"));
    }
}
