using System.Net;
using System.Text.RegularExpressions;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;
using static AuthHttpClient;

internal static class TopicChangeHttpTests
{
    public static async Task RunSqlAsync(string path)
    {
        var config = GraduationSqlConnection.ForCourseDatabase(AuthSecrets.Read(path).ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "仅限独立测试库。");
        using var db = new SqlConnection(config.ConnectionString);
        await db.OpenAsync();
        using var command = new SqlCommand("EXEC dbo.ChangeTopic -1,0,-1,0x0000000000000000,0", db);
        try { await command.ExecuteNonQueryAsync(); throw new InvalidOperationException("无效会话不应通过。"); }
        catch (SqlException e) { Require(e.Number == 51400, $"应拒绝无效会话，实际 SQL {e.Number}。"); }
        Console.WriteLine("PASS 075 拒绝无效会话");
        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        async Task<HttpClient> Login(int n)
        {
            var client = Create(address);
            using var login = await SignInAsync(client, $"fixture20-{n}", password);
            Require(login.StatusCode == HttpStatusCode.SeeOther, $"fixture20-{n} 登录失败，HTTP {(int)login.StatusCode}。");
            return client;
        }

        using var lead = await Login(0);
        var marker = "fixture20-" + Guid.NewGuid().ToString("N");
        var topic = await InvitationHttpTests.PublishAsync(lead, marker, "2220–2221 学年", "改题专业甲");
        Console.WriteLine($"#20 {marker} {topic}");
        var before = await Page(lead, topic);
        Require(before.Contains($"href=\"{topic}/edit\""), "主指导详情缺少编辑入口。");
        var edit = await Page(lead, topic + "/edit");
        Require(edit.Contains(marker) && edit.Contains("改题教师0") && edit.Contains("2220–2221")
            && !edit.Contains("name=\"BatchId\"") && edit.Contains("selected=\"selected\""), "回填课题、固定学年和主指导。");
        var original = Version(edit);
        var major = TopicHttpTests.OptionId(edit, "改题专业乙");
        Dictionary<string,string> Fields(string version) => new()
        {
            ["Version"] = version, ["Id"] = "-1", ["BatchId"] = "-1", ["LeadId"] = "-1",
            ["Title"] = marker + "新题", ["Summary"] = "修改后简介", ["Requirements"] = "修改后要求",
            ["Quota"] = "3", ["MajorIds"] = major
        };
        async Task<string> Find(string title)
        {
            var list = await Page(lead, "/topics?q=" + title);
            var link = Regex.Match(list, @"href=""(/topics/\d+)");
            Require(link.Success, $"缺少 {title}。");
            return link.Groups[1].Value;
        }
        var occupied = await Find("改题已有录取");
        var admitted = await Page(lead, occupied);
        Require(admitted.Contains("已通过 1 / 2") && !admitted.Contains("/edit") && !admitted.Contains("/withdraw"),
            "有录取时禁用入口。");
        await Page(lead, occupied + "/edit", 409);
        var account = (await new SqlAccountAuthStore(config.ConnectionString).FindLoginAsync("fixture20-0", default))!;
        var occupiedDetail = await new Graduation.Infrastructure.Topics.SqlTopicStore(config.ConnectionString)
            .DetailsAsync(new(account.Account.Id, account.SessionVersion), long.Parse(occupied.Split('/')[2]), default);
        var occupiedVersion = Convert.ToHexString(occupiedDetail.LeadVersion!);
        await Post(lead, occupied + "/edit", Fields(occupiedVersion), 409);
        await Post(lead, occupied + "/withdraw", Withdrawal(occupiedVersion), 409);
        var exited = await Find("改题全部退出");
        var exitEdit = Fields(Version(await Page(lead, exited + "/edit")));
        exitEdit["Title"] = "改题全部退出";
        await Post(lead, exited + "/edit", exitEdit, 303);
        Require((await Page(lead, exited + "/applications")).Contains("已退出"), "退出历史须保留。");
        Console.WriteLine("PASS 已录取时同版本编辑撤题拒绝，全部退出后可改且保留历史");
        var save = topic + "/edit";
        foreach (var (field, value) in new[] { ("Quota","0"), ("Quota","1.5"), ("MajorIds",""), ("MajorIds","999999999"), ("Version","xx") })
        {
            var fields = Fields(original);
            fields[field] = value;
            var error = await Post(lead, save, fields, 400);
            Require(field == "Version" || error.Contains("修改后简介") && error.Contains("field-validation-error"),
                $"无效 {field} 应保留填写并提示字段错误。");
        }
        await Post(lead, save, Fields(original), 303);
        var changed = await Page(lead, topic);
        Require(changed.Contains(marker + "新题") && changed.Contains("2220–2221") && changed.Contains("改题教师0")
            && changed.Contains("修改后简介") && changed.Contains("修改后要求") && changed.Contains("已通过 0 / 3")
            && changed.Contains("改题专业乙") && !changed.Contains("改题专业甲"), "编辑后只更新五项。");
        await Post(lead, save, Fields(original), 409);
        Console.WriteLine("PASS 五项编辑、回显、批次和主指导固定、旧版拒绝");

        var withdraw = topic + "/withdraw";
        Require(changed.Contains($"action=\"{withdraw}\"") && changed.Contains("data-confirm")
            && changed.Contains("待审报名") && changed.Contains("待响应邀请"), "详情需提示撤题后果。");
        var current = Version(changed);
        Dictionary<string,string> Withdrawal(string version, string reason = "方向调整", bool confirmed = true) => new()
            { ["Version"] = version, ["Reason"] = reason, ["Confirmed"] = confirmed.ToString(), ["Id"] = "-1" };
        await Post(lead, withdraw, Withdrawal(original), 409);
        await Post(lead, withdraw, Withdrawal(current, "　 "), 400);
        await Post(lead, withdraw, Withdrawal(current, new string('退',501)), 400);
        var invalid = await Post(lead, withdraw, Withdrawal(current, confirmed: false), 400);
        Require(invalid.Contains("请确认撤回") && invalid.Contains("方向调整"), "未确认不得撤题，保留理由。");
        using var missing = await lead.PostAsync(withdraw, new FormUrlEncodedContent(Withdrawal(current)));
        Require(missing.StatusCode == HttpStatusCode.BadRequest, "撤题须防伪。");

        using var joint = await Login(1);
        using var peer = await Login(2);
        using var student = await Login(3);
        async Task<(string Id, string Version)> Invite(HttpClient client, int n)
        {
            using var candidates = await lead.GetAsync($"{topic}/candidates?q=fixture20-{n}");
            using var sent = await InvitationHttpTests.SendAsync(lead, topic,
                InvitationHttpTests.CandidateId(await HtmlAsync(candidates)), await TokenAsync(candidates));
            Require(sent.StatusCode == HttpStatusCode.SeeOther, "发送邀请失败。");
            return ReplyHttpTests.ReplyForm(await Page(client, $"/me/invitations?q={marker}"));
        }
        var accepted = await Invite(joint, 1);
        await Post(joint, $"/me/invitations/{accepted.Id}/accept", new() { ["Version"] = accepted.Version }, 303);
        await Page(peer, topic, 403);
        var waiting = await Invite(peer, 2);
        foreach (var actor in new[] { joint, peer })
        {
            await Page(actor, save, 403);
            await Post(actor, save, Fields(current), 403);
            await Post(actor, withdraw, Withdrawal(current), 403);
        }
        var jointDetail = await Page(joint, topic);
        Require(!jointDetail.Contains("/edit") && !jointDetail.Contains("/withdraw"), "联指没有改题或撤题入口。");
        Console.WriteLine("PASS 撤回原因、确认、版本、防伪、联指及未参与教师拒绝");

        var roster = topic + "/applications";
        await Post(student, roster, new() { ["Statement"] = "独立报名" }, 303);
        var pending = await Page(lead, roster);
        var approve = Regex.Match(pending, @"/topics/\d+/applications/\d+/approve").Value;
        Require(approve.Length > 0, "撤题前应能审核。");
        var pendingVersion = Version(pending);
        await Post(lead, withdraw, Withdrawal(current), 303);
        var history = await Page(joint, topic);
        var time = Regex.Match(history, @"\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3}").Value;
        Require(time.Length > 0 && history.Contains("已撤回") && history.Contains("方向调整")
            && history.Contains("<dt>撤回人</dt><dd>改题教师0</dd>") && history.Contains("改题教师1")
            && history.Contains("已报名 0 人"), "撤题后应保留指导关系、办理信息并释放待审。");
        var mine = await Page(student, "/me/applications?q=" + marker);
        Require(mine.Contains("失效") && mine.Contains("课题已撤回") && !mine.Contains("方向调整"), "学生仅见失效和固定原因。");
        Require((await Page(joint, roster)).Contains("课题已撤回"), "联指历史名单应保留失效原因。");
        await Page(student, topic, 403);
        await Post(student, roster, new() { ["Statement"] = "撤题后重试" }, 409);
        await Post(lead, approve, new() { ["Version"] = pendingVersion, ["Confirmed"] = "true" }, 409);
        await Page(lead, save, 409);
        await Post(lead, save, Fields(current), 409);
        await Post(lead, withdraw, Withdrawal(current), 409);
        Require(!(await Page(lead, topic)).Contains("/withdraw"), "撤题后不得再显示入口。");
        Console.WriteLine($"PASS 撤回 {time}、失效、历史、禁止报名和审核");

        var inbox = "/me/invitations?q=" + marker;
        foreach (var action in new[] { "accept", "decline" })
        {
            await Post(peer, $"/me/invitations/{waiting.Id}/{action}", new() { ["Version"] = waiting.Version }, 409);
            var cancelled = await Page(peer, inbox);
            Require(cancelled.Contains("已取消") && cancelled.Contains(time) && !cancelled.Contains("/accept"),
                "取消后重放须保持原取消时间和状态。");
        }
        await Page(peer, topic, 403);
        Require((await Page(joint, inbox)).Contains("已接受"), "已接受关系保留。");
        Console.WriteLine("PASS #18 取消邀请接受与拒绝重放均 409，时间一致，权限未变");
    }

    internal static string Version(string html)
    {
        var value = Regex.Match(html, "name=\"Version\"[^>]*value=\"([0-9A-F]{16})\"");
        Require(value.Success, "缺少版本。");
        return value.Groups[1].Value;
    }

    private static async Task<string> Page(HttpClient client, string url, int status = 200)
    {
        using var response = await client.GetAsync(url);
        Require((int)response.StatusCode == status, $"GET {url} 应为 {status}，实际 {(int)response.StatusCode}。");
        return await HtmlAsync(response);
    }

    internal static async Task<string> Post(HttpClient client, string url, Dictionary<string,string> fields, int status)
    {
        using var page = await client.GetAsync("/workspace");
        using var content = new FormUrlEncodedContent(fields.Append(new("__RequestVerificationToken", await TokenAsync(page))));
        using var response = await client.PostAsync(url, content);
        Require((int)response.StatusCode == status, $"POST {url} 应为 {status}，实际 {(int)response.StatusCode}。");
        return await HtmlAsync(response);
    }
}
