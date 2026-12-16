using System.Net;
using System.Text.RegularExpressions;
using static AuthHttpClient;
using static InvitationHttpTests;

internal static class ReplyHttpTests
{
    private const string Inbox = "/me/invitations";

    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        foreach (var action in new[] { "accept", "decline" })
        {
            using var post = await client.PostAsync($"{Inbox}/1/{action}", null);
            Require(post.StatusCode == HttpStatusCode.Unauthorized, $"匿名响应应返回 401，实际 {(int)post.StatusCode}。");
        }
        using var get = await client.GetAsync(Inbox);
        Require(get.StatusCode == HttpStatusCode.Redirect && get.Headers.Location?.AbsolutePath == "/login",
            "匿名收件箱应跳转登录。");
        Console.WriteLine("PASS 匿名收件箱跳转登录，接受与拒绝均返回 401");
    }

    public static async Task RunSqlAsync(string secretPath)
    {
        var (host, address, password) = await TopicHttpTests.StartAsync(secretPath);
        await using var app = host;
        using var lead = Create(address);
        using var peer = Create(address);
        using var leadLogin = await SignInAsync(lead, "fixture17-lead", password);
        using var peerLogin = await SignInAsync(peer, "fixture17-peer", password);
        Require(leadLogin.StatusCode == HttpStatusCode.SeeOther && peerLogin.StatusCode == HttpStatusCode.SeeOther,
            "两名独立教师应可登录。");
        var marker = "fixture18-" + Guid.NewGuid().ToString("N");
        var topic = await PublishAsync(lead, marker);
        await InviteAsync(lead, topic);
        var path = $"{Inbox}?q={marker}&pageSize=10";
        using var received = await peer.GetAsync(path);
        var html = await HtmlAsync(received);
        Require(received.IsSuccessStatusCode && html.Contains(marker) && html.Contains("邀请验收甲")
            && html.Contains("待响应") && html.Contains("共 1 条") && html.Contains("北京时间")
            && Regex.IsMatch(html, @"\d{4}-\d{2}-\d{2} \d{2}:\d{2}") && !html.Contains("了解数据库")
            && !html.Contains(topic + "/"), $"收件箱应仅显示本人邀请摘要，实际 {(int)received.StatusCode}。");
        using var outside = await lead.GetAsync(path);
        var other = await HtmlAsync(outside);
        Require(outside.IsSuccessStatusCode && other.Contains("共 0 条") && other.Contains("清空筛选")
            && !other.Contains("待响应"), "发起人不能从收件箱看到发给他人的邀请。");
        Console.WriteLine($"PASS 本人摘要、发起人收件箱隔离，标记 {marker}");

        await VerifyScopeAsync(peer, topic, marker, false);
        var first = ReplyForm(html);
        var token = await TokenAsync(received);
        using var notMine = await ReplyAsync(lead, first, "accept", await TokenAsync(outside));
        Require(notMine.StatusCode == HttpStatusCode.Forbidden, "知道编号与版本的发起人不能代答。");
        using var invalid = await ReplyAsync(peer, (first.Id, "bad"), "decline", token);
        using var stale = await ReplyAsync(peer, (first.Id, "0000000000000000"), "accept", token);
        using var forged = await ReplyAsync(peer, first, "decline", "");
        Require(invalid.StatusCode == HttpStatusCode.BadRequest && stale.StatusCode == HttpStatusCode.Conflict
            && forged.StatusCode == HttpStatusCode.BadRequest, "非法版本、过期版本和无防伪令牌均须拒绝。");
        using var decline = await ReplyAsync(peer, first, "decline", token, marker);
        var location = decline.Headers.Location?.ToString();
        Require(decline.StatusCode == HttpStatusCode.SeeOther && location?.StartsWith(Inbox + "?") == true
            && location.Contains(marker) && location.Contains("pageSize=10"), "拒绝成功应保留收件箱筛选。");
        using var history = await peer.GetAsync(location);
        var declined = await HtmlAsync(history);
        Require(declined.Contains("已拒绝") && !declined.Contains("/accept") && !declined.Contains("/decline"),
            "拒绝后只保留历史。");
        using var replay = await ReplyAsync(peer, first, "accept", token);
        Require(replay.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(replay)).Contains("刷新收件箱"),
            "已拒绝邀请不能再接受。");
        Console.WriteLine("PASS 非本人 403，非法版本与防伪 400，过期冲突 409，拒绝后重放 409");

        await VerifyScopeAsync(peer, topic, marker, false);
        await InviteAsync(lead, topic);
        using var again = await peer.GetAsync(path);
        var next = ReplyForm(await HtmlAsync(again));
        Require(first.Id != next.Id, "重邀必须使用新编号。");
        using var accept = await ReplyAsync(peer, next, "accept", await TokenAsync(again));
        Require(accept.StatusCode == HttpStatusCode.SeeOther, "本人应能接受新邀请。");
        await VerifyScopeAsync(peer, topic, marker, true);
        using var progress = await lead.GetAsync($"{topic}/invitations");
        var states = await HtmlAsync(progress);
        Require(states.Contains("共 2 条") && states.Contains("已拒绝") && states.Contains("已接受"),
            "发起人应看到拒绝与接受两次记录。");
        using var forbidden = await peer.GetAsync($"{topic}/invitations");
        using var candidates = await lead.GetAsync($"{topic}/candidates?q=F17-B");
        Require(forbidden.StatusCode == HttpStatusCode.Forbidden && (await HtmlAsync(candidates)).Contains("共 0 条"),
            "已接受者不能代替主指导或被重复邀请。");
        Console.WriteLine("PASS 待响应和拒绝均无权，重邀后接受即见本题，保留主指导与历史");
    }

    private static async Task VerifyScopeAsync(HttpClient peer, string topic, string marker, bool accepted)
    {
        using var catalog = await peer.GetAsync($"/topics?q={marker}");
        using var detail = await peer.GetAsync(topic);
        var html = await HtmlAsync(detail);
        Require(catalog.IsSuccessStatusCode && (await HtmlAsync(catalog)).Contains(accepted ? "共 1 条" : "共 0 条"),
            $"参与范围总数不符，目录返回 {(int)catalog.StatusCode}。");
        if (accepted)
            Require(detail.IsSuccessStatusCode && html.Contains(marker)
                && html.Contains("<dt>主指导</dt><dd>邀请验收甲</dd>")
                && html.Contains("<dt>联合指导</dt><dd>邀请验收乙</dd>"), "接受后应可见本题及正确指导组。");
        else
            Require(detail.StatusCode == HttpStatusCode.Forbidden && !html.Contains(marker), "未接受时不得读取详情。");
    }

    private static (string Id, string Version) ReplyForm(string html)
    {
        var id = Regex.Match(html, @"/me/invitations/(\d+)/accept");
        var version = Regex.Match(html, "name=\"Version\" value=\"([0-9A-F]{16})\"");
        Require(id.Success && version.Success && html.Contains($"{Inbox}/{id.Groups[1].Value}/decline"),
            "待响应邀请需要带版本的接受与拒绝表单。");
        return (id.Groups[1].Value, version.Groups[1].Value);
    }

    private static async Task<HttpResponseMessage> ReplyAsync(HttpClient client, (string Id, string Version) reply,
        string action, string token, string q = "")
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Version"] = reply.Version, ["__RequestVerificationToken"] = token,
            ["id"] = "0", ["Accept"] = action == "accept" ? "false" : "true"
        });
        return await client.PostAsync($"{Inbox}/{reply.Id}/{action}?q={q}&pageSize=10", form);
    }

    private static async Task InviteAsync(HttpClient lead, string topic)
    {
        using var candidates = await lead.GetAsync($"{topic}/candidates?q=F17-B");
        using var sent = await SendAsync(lead, topic, CandidateId(await HtmlAsync(candidates)), await TokenAsync(candidates));
        Require(sent.StatusCode == HttpStatusCode.SeeOther, $"发送新邀请失败，返回 {(int)sent.StatusCode}。");
    }
}
