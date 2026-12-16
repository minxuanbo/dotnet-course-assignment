using System.Net;
using System.Text.RegularExpressions;
using static AuthHttpClient;
using static DiscoveryHttpTests;
using static InvitationHttpTests;
using static ReplyHttpTests;
using static System.Net.HttpStatusCode;

internal static class JointRightsHttpTests
{
    public static async Task RunSqlAsync(string path)
    {
        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        using var lead = Create(address);
        using var joint = Create(address);
        using var other = Create(address);
        using var student = Create(address);
        foreach (var (client, n) in new[] { (lead, 0), (joint, 1), (other, 2), (student, 3) })
        {
            using var login = await SignInAsync(client, $"fixture19-{n}", password);
            Require(login.StatusCode == SeeOther, $"协同账号 {n} 登录失败。");
        }

        var a = await RosterHttpTests.FindAsync(lead, "协同甲");
        var b = await RosterHttpTests.FindAsync(lead, "协同乙");
        var roster = a + "/applications";
        var original = await ReadAsync(lead, roster);
        var history = await ReadAsync(joint, "/me/invitations?q=协同甲");
        if (!history.Contains("已接受"))
        {
            var pending = Form(original, 3);
            foreach (var action in new[] { "decline", "accept" })
            {
                if (action == "decline" && history.Contains("已拒绝")) continue;
                if (!history.Contains("待响应")) await InviteAsync(lead, a, "fixture19-1");
                using var inbox = await joint.GetAsync("/me/invitations?q=协同甲");
                var invite = ReplyForm(await HtmlAsync(inbox));
                await NoAccess(joint, a, pending);
                using var reply = await ReplyAsync(joint, invite, action, await TokenAsync(inbox));
                Require(reply.StatusCode == SeeOther, $"响应 {action} 返回 {(int)reply.StatusCode}。");
                if (action == "decline") await NoAccess(joint, a, pending);
                history = await ReadAsync(joint, "/me/invitations?q=协同甲");
            }
            Console.WriteLine("PASS 待响应和拒绝后目录为空、详情及名单与三项写入均 403，重邀接受成功");
        }
        Require(history.Contains("已拒绝") && history.Contains("已接受"), "拒绝与接受历史应同时保留。");
    }

    private static async Task NoAccess(HttpClient client, string topic, (string Id, string Version) row)
    {
        var list = await ReadAsync(client, "/topics");
        Require(list.Contains("共 0 条") && !list.Contains("协同甲") && !list.Contains("协同教师0"),
            "未参与教师的目录、总数、筛选项不得泄漏。");
        await ForbiddenPage(client, topic);
        await ForbiddenPage(client, topic + "/applications");
        foreach (var action in new[] { "approve", "reject", "exit" })
            await Post(client, topic, row, action, Forbidden);
    }

    private static async Task ForbiddenPage(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        var body = await HtmlAsync(response);
        Require(response.StatusCode == Forbidden && !body.Contains("协同学生") && !body.Contains("陈述")
            && !body.Contains("协同甲") && !body.Contains("协同乙"), $"{path} 应拒绝且不返回课题数据。");
    }

    private static string Article(string page, int n) =>
        page.Split("<article").Single(part => part.Contains($"协同学生{n} ")).Split("</article>")[0];

    private static (string Id, string Version) Form(string page, int n)
    {
        var row = Article(page, n);
        var id = Regex.Match(row, @"/applications/(\d+)/");
        var version = Regex.Match(row, "name=\"Version\" value=\"([A-F0-9]{16})\"");
        Require(id.Success && version.Success, $"学生 {n} 缺少带版本的操作表单。");
        return (id.Groups[1].Value, version.Groups[1].Value);
    }

    private static async Task Post(HttpClient client, string topic, (string Id, string Version) row,
        string action, HttpStatusCode expected, bool confirmed = true)
    {
        using var workspace = await client.GetAsync("/workspace");
        using var fields = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Version"] = row.Version, ["Confirmed"] = confirmed.ToString(),
            ["Reason"] = action == "exit" ? "协同线下确认退出" : "协同审核未通过",
            ["__RequestVerificationToken"] = await TokenAsync(workspace)
        });
        using var response = await client.PostAsync($"{topic}/applications/{row.Id}/{action}", fields);
        Require(response.StatusCode == expected, $"{action} 应为 {(int)expected}，实际 {(int)response.StatusCode}。");
        if (expected == Forbidden)
        {
            var body = await HtmlAsync(response);
            Require(!body.Contains("陈述") && !body.Contains("协同学生"), "越权写入响应泄漏学生信息。");
        }
    }
}
