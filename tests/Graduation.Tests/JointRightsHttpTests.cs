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
        await AcceptAfterDecline(lead, joint, a, original);
        var catalog = await ReadAsync(joint, Link(await ReadAsync(joint, "/workspace"), "课题目录"));
        Require(catalog.Contains("共 1 条") && !catalog.Contains("协同乙"), "目录及专业筛选不得出现乙。");
        var major = Option(catalog, "协同甲专业");
        var teacher = Option(catalog, "协同教师1");
        var filtered = await ReadAsync(joint, $"/topics?year=2219&q=协同&teacherId={teacher}&majorId={major}");
        Require(filtered.Contains("共 1 条") && filtered.Contains("<td>协同甲</td>"), "联指组合筛选应仅见甲。");
        var details = await ReadAsync(joint, Link(filtered, "详情"));
        Require(details.Contains("<dt>主指导</dt><dd>协同教师0</dd>") && details.Contains("<dt>联合指导</dt><dd>协同教师1</dd>")
            && !details.Contains("/edit") && !details.Contains("/withdraw") && Link(details, "报名名单") == roster,
            "主指导唯一，联指仅可进入甲的名单。");
        await ReviewAndExit(lead, joint, other, student, a, original);
        await LeadOnly(lead, joint, a, major);
        await ForeignTopic(lead, joint, a, b);
    }

    private static async Task AcceptAfterDecline(HttpClient lead, HttpClient joint, string a, string original)
    {
        const string inboxUrl = "/me/invitations?q=协同甲";
        var history = await ReadAsync(joint, inboxUrl);
        if (!history.Contains("已接受"))
        {
            var pending = Form(original, 3);
            foreach (var action in new[] { "decline", "accept" })
            {
                if (action == "decline" && history.Contains("已拒绝")) continue;
                if (!history.Contains("待响应")) await InviteAsync(lead, a, "fixture19-1");
                using var inbox = await joint.GetAsync(inboxUrl);
                var invite = ReplyForm(await HtmlAsync(inbox));
                await NoAccess(joint, a, pending);
                using var reply = await ReplyAsync(joint, invite, action, await TokenAsync(inbox));
                Require(reply.StatusCode == SeeOther, $"响应 {action} 返回 {(int)reply.StatusCode}。");
                if (action == "decline") await NoAccess(joint, a, pending);
                history = await ReadAsync(joint, inboxUrl);
            }
            Console.WriteLine("PASS 待响应和拒绝后目录为空、详情及名单与三项写入均 403，重邀接受成功");
        }
        Require(history.Contains("已拒绝") && history.Contains("已接受"), "拒绝与接受历史应同时保留。");
    }

    private static async Task ReviewAndExit(HttpClient lead, HttpClient joint, HttpClient other,
        HttpClient student, string a, string original)
    {
        var roster = a + "/applications";
        var page = await ReadAsync(joint, roster);
        Require(page.Contains("共 2 条") && Article(page, 3).Contains("fixture19-3 · 协同甲专业")
            && Article(page, 3).Contains("甲陈述三") && Article(page, 4).Contains("fixture19-4 · 协同甲专业")
            && Article(page, 4).Contains("甲陈述四") && !page.Contains("乙陈述"), "联指名单不完整或跨题。");
        Console.WriteLine("PASS 同一会话组合筛选唯一甲，详情主指导和联指正确，名单两份含姓名、学号、专业与陈述");

        if (Article(page, 3).Contains(">待审核</span>"))
        {
            var first = Form(page, 3);
            Require(Form(original, 3) == first && Form(original, 4) == Form(page, 4)
                && Article(page, 3).Contains("其他待审报名将失效"), "双方应读取相同版本，且通过前须提示联动失效。");
            await NoAccess(other, a, first);
            await ForbiddenPage(student, roster);
            foreach (var action in new[] { "approve", "reject" })
            {
                await Post(student, a, first, action, Forbidden);
                await Post(joint, a, (first.Id, "0000000000000000"), action, Conflict);
            }
            await Post(joint, a, first, "approve", BadRequest, confirmed: false);
            await Post(joint, a, first, "approve", SeeOther);
            page = await ReadAsync(joint, roster);
            await Post(lead, a, first, "reject", Conflict);
            Console.WriteLine("PASS 无关教师及学生越权 403，联指旧版本 409，未确认 400，通过 303，主指导旧表单 409");
        }
        if (Article(page, 3).Contains(">已通过</span>"))
        {
            var approved = Form(page, 3);
            var full = await ReadAsync(lead, roster);
            Require(Article(full, 3).Contains("审核记录</dt><dd>协同教师1") && Form(full, 3) == approved
                && page.Contains("已通过 1 / 1 · 剩余 0 人") && !page.Contains("/approve")
                && page.Contains("线下沟通") && page.Contains("将释放 1 个名额"), "主指导应见联指审核，满额仅保留拒绝与退出。");
            if (Article(page, 4).Contains(">待审核</span>"))
            {
                var second = Form(page, 4);
                await Post(joint, a, second, "approve", Conflict);
                await Post(joint, a, second, "reject", SeeOther);
                Console.WriteLine("PASS 联指满额通过 409，仍可用同版本不通过 303");
            }
            await Post(other, a, approved, "exit", Forbidden);
            await Post(student, a, approved, "exit", Forbidden);
            await Post(joint, a, (approved.Id, "0000000000000000"), "exit", Conflict);
            await Post(joint, a, approved, "exit", BadRequest, confirmed: false);
            await Post(joint, a, approved, "exit", SeeOther);
            await Post(lead, a, approved, "exit", Conflict);
            Console.WriteLine("PASS 退出越权 403，旧版本 409，未确认 400，联指退出 303，主指导重放 409");
        }
        foreach (var actor in new[] { lead, joint })
        {
            var final = await ReadAsync(actor, roster);
            var exited = Article(final, 3);
            var rejected = Article(final, 4);
            Require(final.Contains("已通过 0 / 1 · 剩余 1 人") && final.Contains("共 2 条")
                && exited.Contains(">已退出</span>") && exited.Contains("审核记录</dt><dd>协同教师1")
                && exited.Contains("退出记录</dt><dd>协同教师1") && exited.Contains("协同线下确认退出")
                && rejected.Contains(">不通过</span>") && rejected.Contains("审核记录</dt><dd>协同教师1")
                && rejected.Contains("协同审核未通过"), "主指导和联指应看到相同的审核人、退出人、理由和余量。");
        }
        Require((await ReadAsync(joint, "/topics?status=可报名")).Contains("共 1 条"), "释放名额后应重新可报名。");
        Console.WriteLine("PASS 双方刷新均见一人已退出、一人不通过，审核与退出均由联指办理，余量恢复 1");
    }

    private static async Task LeadOnly(HttpClient lead, HttpClient joint, string a, string major)
    {
        foreach (var route in new[] { "/invitations", "/candidates?q=fixture19-2", "/edit" })
            await ForbiddenPage(joint, a + route);
        var candidate = CandidateId(await ReadAsync(lead, a + "/candidates?q=fixture19-2"));
        using var workspace = await joint.GetAsync("/workspace");
        using var sent = await SendAsync(joint, a, candidate, await TokenAsync(workspace));
        Require(sent.StatusCode == Forbidden && (await ReadAsync(lead, a + "/invitations")).Contains("共 2 条"),
            "联指不可增派指导教师。");
        var version = TopicChangeHttpTests.Version(await ReadAsync(lead, a));
        await TopicChangeHttpTests.Post(joint, a + "/edit", new()
        {
            ["Version"] = version, ["Title"] = "越权编辑", ["Summary"] = "简介", ["Requirements"] = "要求",
            ["Quota"] = "2", ["MajorIds"] = major
        }, 403);
        await TopicChangeHttpTests.Post(joint, a + "/withdraw", new()
            { ["Version"] = version, ["Reason"] = "越权撤题", ["Confirmed"] = "true" }, 403);
        Require(TopicChangeHttpTests.Version(await ReadAsync(lead, a)) == version, "越权编辑或撤题改变了甲版本。");
        Console.WriteLine("PASS 联指直查候选和邀请进度、增派、编辑与撤题 403，邀请数和课题版本不变");
    }

    private static async Task ForeignTopic(HttpClient lead, HttpClient joint, string a, string b)
    {
        await ForbiddenPage(joint, b);
        await ForbiddenPage(joint, b + "/applications");
        var foreign = await ReadAsync(lead, b + "/applications");
        foreach (var topic in new[] { b, a })
        {
            await Post(joint, topic, Form(foreign, 4), "approve", Forbidden);
            await Post(joint, topic, Form(foreign, 4), "reject", Forbidden);
            await Post(joint, topic, Form(foreign, 5), "exit", Forbidden);
        }
        var after = await ReadAsync(lead, b + "/applications");
        Require(Form(foreign, 4) == Form(after, 4) && Form(foreign, 5) == Form(after, 5),
            "乙的待审和已通过记录版本均应不变。");
        Console.WriteLine("PASS 乙详情、名单及三项操作和改拼甲路径均 403，乙两份报名版本不变");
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
        Require(id.Success, $"学生 {n} 缺少报名操作表单。");
        return (id.Groups[1].Value, TopicChangeHttpTests.Version(row));
    }

    private static async Task Post(HttpClient client, string topic, (string Id, string Version) row,
        string action, HttpStatusCode expected, bool confirmed = true)
    {
        var body = await TopicChangeHttpTests.Post(client, $"{topic}/applications/{row.Id}/{action}", new()
        {
            ["Version"] = row.Version, ["Confirmed"] = confirmed.ToString(),
            ["Reason"] = action == "exit" ? "协同线下确认退出" : "协同审核未通过"
        }, (int)expected);
        if (expected == Forbidden)
            Require(!body.Contains("陈述") && !body.Contains("协同学生"), "越权写入响应泄漏学生信息。");
    }
}
