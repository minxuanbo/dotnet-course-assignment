using System.Net;
using System.Text.RegularExpressions;
using static AuthHttpClient;

internal static class InvitationHttpTests
{
    public static async Task RunSqlAsync(string secretPath)
    {
        var (host, address, password) = await TopicHttpTests.StartAsync(secretPath);
        await using var app = host;
        using var lead = Create(address);
        using var login = await SignInAsync(lead, "fixture17-lead", password);
        Require(login.StatusCode == HttpStatusCode.SeeOther, $"邀请验收主指导登录返回 {(int)login.StatusCode}。");
        var marker = "fixture17-" + Guid.NewGuid().ToString("N");
        var topic = await PublishAsync(lead, marker);
        using var candidates = await lead.GetAsync($"{topic}/candidates?q=F17-B");
        var html = await HtmlAsync(candidates);
        Require(candidates.IsSuccessStatusCode && html.Contains("邀请验收乙") && html.Contains("F17-B"),
            $"按工号查找合格教师失败，返回 {(int)candidates.StatusCode}。");
        Console.WriteLine($"PASS 主指导按工号检索，标记 {marker}");
        using var byName = await lead.GetAsync($"{topic}/candidates?q=邀请验收&pageSize=10");
        var names = await HtmlAsync(byName);
        Require(byName.IsSuccessStatusCode && names.Contains("共 1 条") && names.Contains("邀请验收乙")
            && !names.Contains("F17-A") && !names.Contains("邀请验收停用") && !names.Contains("邀请验收无")
            && !names.Contains("fixture17-peer"), "按姓名检索应只显示合格教师的姓名和工号。");
        using var literal = await lead.GetAsync($"{topic}/candidates?q=%25");
        Require((await HtmlAsync(literal)).Contains("没有符合条件的记录"), "百分号必须按字面量检索。");

        var peerId = CandidateId(html);
        var token = await TokenAsync(candidates);
        using var peer = Create(address);
        using var peerLogin = await SignInAsync(peer, "fixture17-peer", password);
        Require(peerLogin.StatusCode == HttpStatusCode.SeeOther, "第二位教师应可独立登录。");
        var otherTopic = await PublishAsync(peer, marker + "-peer");
        using var opposite = await peer.GetAsync($"{otherTopic}/candidates?q=F17-A");
        var selfId = CandidateId(await HtmlAsync(opposite));
        var peerToken = await TokenAsync(opposite);
        using var noPermission = Create(address);
        using var limitedLogin = await SignInAsync(noPermission, "fixture17-no-permission", password);
        using var workspace = await noPermission.GetAsync("/workspace");
        using var limitedRead = await noPermission.GetAsync($"{topic}/candidates?q=F17-B");
        using var limitedWrite = await SendAsync(noPermission, topic, peerId, await TokenAsync(workspace));
        Require(limitedRead.StatusCode == HttpStatusCode.Forbidden && limitedWrite.StatusCode == HttpStatusCode.Forbidden,
            "无邀请权限的教师不能读写邀请。");
        using var self = await SendAsync(lead, topic, selfId, token);
        using var badId = await SendAsync(lead, topic, long.MaxValue.ToString(), token);
        using var forgery = await SendAsync(lead, topic, peerId, "");
        Require(self.StatusCode == HttpStatusCode.Conflict && badId.StatusCode == HttpStatusCode.Conflict
            && forgery.StatusCode == HttpStatusCode.BadRequest, "自邀、无效教师和无防伪令牌请求必须被拒。");
        using var empty = await lead.GetAsync($"{topic}/invitations");
        Require((await HtmlAsync(empty)).Contains("暂无邀请"), "失败请求不应留下邀请。");
        Console.WriteLine("PASS 自邀、无效教师、防伪校验和空进度");

        using var second = Create(address);
        using var secondLogin = await SignInAsync(second, "fixture17-lead", password);
        using var secondPage = await second.GetAsync($"{topic}/candidates?q=F17-B");
        var secondToken = await TokenAsync(secondPage);
        Require(secondLogin.StatusCode == HttpStatusCode.SeeOther && secondPage.IsSuccessStatusCode, "第二份主指导会话应有独立的候选表单。");
        var pair = await Task.WhenAll(SendAsync(lead, topic, peerId, token), SendAsync(second, topic, peerId, secondToken));
        Array.Sort(pair, (a, b) => a.StatusCode.CompareTo(b.StatusCode));
        using var sent = pair[0];
        using var duplicate = pair[1];
        Require(duplicate.StatusCode == HttpStatusCode.Conflict, $"重复发送应返回 409，实际为 {(int)duplicate.StatusCode}。");
        Require(sent.StatusCode == HttpStatusCode.SeeOther && sent.Headers.Location?.ToString() == $"{topic}/invitations",
            $"发送邀请后应重定向到进度页，实际为 {(int)sent.StatusCode}。");
        using var progress = await lead.GetAsync(sent.Headers.Location);
        var history = await HtmlAsync(progress);
        Require(progress.IsSuccessStatusCode && history.Contains("邀请验收乙") && history.Contains("待响应")
            && history.Contains("北京时间") && Regex.IsMatch(history, @"\d{4}-\d{2}-\d{2} \d{2}:\d{2}"),
            "进度应显示被邀人、状态和发送时间。");
        Require(history.Contains("共 1 条") && Regex.Matches(history, "待响应").Count == 1, "并行发送只能产生一条待响应记录。");
        using var filtered = await lead.GetAsync($"{topic}/candidates?q=F17-B");
        Require(filtered.IsSuccessStatusCode && (await HtmlAsync(filtered)).Contains("共 0 条"), "待响应教师不能再出现在候选列表中。");
        Console.WriteLine("PASS 姓名过滤、双会话并发 303 + 409，进度仅一条待响应");

        foreach (var path in new[] { "invitations", "candidates?q=F17-B", "publication" })
        {
            using var outside = await peer.GetAsync($"{topic}/{path}");
            Require(outside.StatusCode == HttpStatusCode.Forbidden && !(await HtmlAsync(outside)).Contains(marker),
                $"待响应人不可读取本题 {path}，实际为 {(int)outside.StatusCode}。");
        }
        using var denied = await SendAsync(peer, topic, selfId, peerToken);
        Require(denied.StatusCode == HttpStatusCode.Forbidden, $"非主指导不得邀请，实际为 {(int)denied.StatusCode}。");
        using var mismatchedForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["id"] = otherTopic.Split('/').Last(), ["InviteeId"] = selfId, ["__RequestVerificationToken"] = peerToken
        });
        using var mismatched = await peer.PostAsync($"{topic}/invitations", mismatchedForm);
        Require(mismatched.StatusCode == HttpStatusCode.Forbidden,
            $"表单不能覆盖路径中的课题编号，实际为 {(int)mismatched.StatusCode}。");
        using var untouched = await peer.GetAsync($"{otherTopic}/invitations");
        Require((await HtmlAsync(untouched)).Contains("暂无邀请"), "跨题操作不得改变另一课题。");
        Console.WriteLine("PASS 待响应教师跨题读写被拒");

        using var repeated = await SendAsync(lead, topic, peerId, token);
        Console.WriteLine($"重发返回 {(int)repeated.StatusCode}。");
        Require(repeated.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(repeated)).Contains($"href=\"{topic}/invitations\""),
            "重发冲突应提供直接刷新本题邀请进度的链接。");
        Console.WriteLine("PASS 重发冲突可刷新本题进度");
    }

    internal static string CandidateId(string html)
    {
        var input = Regex.Match(html, "name=\"InviteeId\" value=\"([0-9]+)\"");
        Require(input.Success, "候选缺少发送邀请表单。");
        return input.Groups[1].Value;
    }

    internal static async Task<HttpResponseMessage> SendAsync(HttpClient client, string topic, string inviteeId, string token)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["InviteeId"] = inviteeId, ["InviterId"] = inviteeId, ["__RequestVerificationToken"] = token
        });
        return await client.PostAsync($"{topic}/invitations", form);
    }

    internal static async Task<string> PublishAsync(HttpClient client, string title,
        string year = "2217–2218 学年", string major = "邀请验收专业", int quota = 1)
    {
        using var page = await client.GetAsync("/topics/new");
        var html = await HtmlAsync(page);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["BatchId"] = TopicHttpTests.OptionId(html, year),
            ["MajorIds"] = TopicHttpTests.OptionId(html, major),
            ["Title"] = title, ["Summary"] = "联合指导", ["Requirements"] = "了解数据库", ["Quota"] = quota.ToString(),
            ["__RequestVerificationToken"] = await TokenAsync(page)
        });
        using var posted = await client.PostAsync("/topics", form);
        Require(posted.StatusCode == HttpStatusCode.SeeOther, "未能发布邀请测试课题。");
        using var confirmation = await client.GetAsync(posted.Headers.Location);
        var link = Regex.Match(await HtmlAsync(confirmation), "href=\"(/topics/[0-9]+)/invitations\"");
        Require(link.Success, "发布成功页缺少邀请入口。");
        return link.Groups[1].Value;
    }

    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        foreach (var route in new[] { "invitations", "candidates" })
        {
            using var response = await client.GetAsync($"/topics/1/{route}");
            Require(response.StatusCode == HttpStatusCode.Redirect && response.Headers.Location?.AbsolutePath == "/login",
                $"匿名访问 {route} 应跳转登录，实际为 {(int)response.StatusCode}。");
        }
        using var post = await client.PostAsync("/topics/1/invitations", null);
        Require(post.StatusCode == HttpStatusCode.Unauthorized, "匿名邀请应返回 401。");
        Console.WriteLine("PASS 匿名访问邀请进度及候选需登录，匿名发送返回 401");
    }
}
