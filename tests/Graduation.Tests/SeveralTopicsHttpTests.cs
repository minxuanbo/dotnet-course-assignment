using System.Net;
using System.Text.RegularExpressions;
using static AuthHttpClient;
using static DiscoveryHttpTests;
using static TopicChangeHttpTests;

internal static class SeveralTopicsHttpTests
{
    public static async Task RunSqlAsync(string path)
    {
        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        using var lead = Create(address);
        using var login = await SignInAsync(lead, "fixture20-0", password);
        Require(login.StatusCode == HttpStatusCode.SeeOther, "主指导登录失败。");

        const string year = "2220–2221 学年";
        const string major = "改题专业甲";
        var marker = $"fixture20-S34-{Guid.NewGuid():N}"[..26];
        var a = await InvitationHttpTests.PublishAsync(lead, marker + "甲", year, major);
        var b = await InvitationHttpTests.PublishAsync(lead, marker + "乙", year, major, quota: 2);
        var catalog = await ReadAsync(lead, "/topics?year=2220&q=" + marker);
        Require(a != b && catalog.Contains("共 2 条"), "同一教师的两题须同时出现在本学年目录。");
        foreach (var (topic, suffix) in new[] { (a, "甲"), (b, "乙") })
        {
            var detail = await ReadAsync(lead, topic);
            Require(detail.Contains(marker + suffix) && detail.Contains(year)
                && Regex.Count(detail, "<dt>主指导</dt>") == 1 && detail.Contains("<dt>主指导</dt><dd>改题教师0</dd>"),
                $"{suffix}题须由发布教师唯一主导。");
        }
        Console.WriteLine($"PASS #34 {marker} 同学年两题 {a}、{b} 唯一主指导相同");

        // 通过历史跨批次唯一，每轮用新学生，避免复用其他用例的报名。
        using var admin = Create(address);
        using var adminLogin = await SignInAsync(admin, "admin", AuthSecrets.Read(path).Passwords["admin"]);
        Require(adminLogin.StatusCode == HttpStatusCode.SeeOther, "测试管理员登录失败。");
        using var first = Create(address);
        using var second = Create(address);
        await NewStudentAsync(admin, first, marker + "-A", major);
        await NewStudentAsync(admin, second, marker + "-B", major);
        var rosterA = a + "/applications";
        var rosterB = b + "/applications";
        await Post(first, rosterA, new() { ["Statement"] = "甲第一份" }, 303);
        var pending = await ReadAsync(lead, rosterA);
        var approve = Regex.Match(pending, $@"{rosterA}/\d+/approve");
        Require(approve.Success && pending.Contains("甲第一份"), "甲题缺少首份报名审核入口。");
        await Post(second, rosterA, new() { ["Statement"] = "甲第二份" }, 303);
        await Post(second, rosterB, new() { ["Statement"] = "乙独立报名" }, 303);
        async Task<string> PendingB()
        {
            var page = await ReadAsync(lead, rosterB);
            Require(page.Contains("已通过 0 / 2 · 剩余 2 人") && page.Contains("共 1 条")
                && page.Contains("乙独立报名") && page.Contains(">待审核</span>"), "乙题应仅有一份待审，剩余两席。");
            return Version(page);
        }

        var before = await PendingB();
        await Post(lead, approve.Value, new() { ["Version"] = Version(pending), ["Confirmed"] = "true" }, 303);
        Require(await PendingB() == before, "甲题录取不得改写乙题待审记录。");
        await CheckFullA();
        Console.WriteLine("PASS #34 甲录取后乙仍有 2 席，唯一待审记录版本不变");

        await Post(lead, b + "/withdraw", new() { ["Version"] = Version(await ReadAsync(lead, b)),
            ["Reason"] = "研究方向调整", ["Confirmed"] = "true" }, 303);
        var withdrawn = await ReadAsync(lead, rosterB);
        Require(withdrawn.Contains("课题已撤回") && withdrawn.Contains(">失效</span>")
            && withdrawn.Contains("乙独立报名"), "撤题须关闭乙题报名并保留陈述。");
        await CheckFullA();
        Console.WriteLine("PASS #34 乙撤题后甲仍为 1/1，原录取与待审均保留");

        async Task CheckFullA()
        {
            var page = await ReadAsync(lead, rosterA);
            Require(page.Contains("已通过 1 / 1 · 剩余 0 人") && page.Contains("共 2 条")
                && page.Contains(marker + "-A <span class=\"Approved\">已通过</span>")
                && page.Contains(marker + "-B <span class=\"Pending\">待审核</span>")
                && page.Contains("甲第一份") && page.Contains("甲第二份"), "甲题应满额，首份通过，第二份仍待审核。");
        }
    }

    internal static async Task NewStudentAsync(HttpClient admin, HttpClient student, string id, string major)
    {
        using var editor = await admin.GetAsync("/users/new");
        var html = await HtmlAsync(editor);
        using var created = await RoleHttpTests.SubmitAsync(admin, "/users", new(await TokenAsync(editor), null),
            ("Login", id), ("DisplayName", id), ("StudentNo", id),
            ("MajorId", TopicHttpTests.OptionId(html, major)), ("RoleId", TopicHttpTests.OptionId(html, "学生")));
        var temporary = await UserHttpTests.ReadPasswordAsync(created);
        using var first = await SignInAsync(student, id, temporary);
        var password = await UserHttpTests.ChangePasswordAsync(student, temporary);
        using var login = await SignInAsync(student, id, password);
        Require(login.Headers.Location?.OriginalString == "/workspace", "新学生登录失败。");
    }
}
