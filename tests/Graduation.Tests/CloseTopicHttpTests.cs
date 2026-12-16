using System.Net;
using System.Text.RegularExpressions;
using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Infrastructure.Applications;
using Graduation.Infrastructure.Authentication;
using Graduation.Infrastructure.Topics;
using Graduation.Web.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using static AuthHttpClient;

internal static class CloseTopicHttpTests
{
    public static async Task InvalidRequestAsync()
    {
        var controller = new TopicsController(new SqlTopicStore(null))
        {
            ControllerContext = new()
            {
                HttpContext = new DefaultHttpContext
                {
                    User = Graduation.Web.Authentication.CookieSessionEvents.CreateTicket(new(1, 1))
                }
            }
        };

        foreach (var (version, confirmed) in new[]
                 {
                     ((string?)null, true), ("xx", true), ("0000000000000000", false)
                 })
        {
            var result = await controller.Close(1, version, confirmed, default);
            Require(result is BadRequestObjectResult,
                "无效版本或未确认的提前关闭必须在访问数据库前返回 400。");
        }

        var unavailable = await controller.Close(1, "0000000000000000", true, default);
        Require(unavailable is ObjectResult { StatusCode: 503 },
            "有效关闭请求在服务未配置时应返回 503。");
        Console.WriteLine("PASS 提前停止本题报名的版本与确认校验");
    }

    public static async Task RunSqlAsync(string path)
    {
        var config = GraduationSqlConnection.ForCourseDatabase(AuthSecrets.Read(path).ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "仅限独立测试库。");
        using var db = new SqlConnection(config.ConnectionString);
        await db.OpenAsync();
        using var invalid = new SqlCommand("EXEC dbo.CloseTopic -1,0,-1,0x0000000000000000", db);
        try
        {
            await invalid.ExecuteNonQueryAsync();
            throw new InvalidOperationException("无效会话不应关闭报名。");
        }
        catch (SqlException error)
        {
            Require(error.Number == 51400, $"无效会话应返回 51400，实际 SQL {error.Number}。");
        }
        Console.WriteLine("PASS 098 提前停止报名拒绝无效会话");

        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        async Task<HttpClient> Login(int number)
        {
            var client = Create(address);
            using var login = await SignInAsync(client, $"fixture42-{number}", password);
            Require(login.StatusCode == HttpStatusCode.SeeOther,
                $"fixture42-{number} 登录失败，HTTP {(int)login.StatusCode}。");
            return client;
        }

        using var lead = await Login(0);
        using var joint = await Login(1);
        using var outsider = await Login(2);
        using var approveStudent = await Login(3);
        using var fresh = await Login(8);
        var topics = new SqlTopicStore(config.ConnectionString);
        var applications = new SqlApplicationStore(config.ConnectionString);
        var accounts = new SqlAccountAuthStore(config.ConnectionString);
        async Task<SessionKey> Key(int number)
        {
            var login = await accounts.FindLoginAsync($"fixture42-{number}", default);
            return new(login!.Account.Id, login.SessionVersion);
        }

        var leadKey = await Key(0);
        var jointKey = await Key(1);
        var freshKey = await Key(8);
        async Task<string> Find(string title)
        {
            var html = await Page(lead, "/topics?q=" + Uri.EscapeDataString(title));
            var link = Regex.Match(html, $"<td>{Regex.Escape(title)}</td>.*?href=\"(/topics/[0-9]+)", RegexOptions.Singleline);
            Require(link.Success, $"未找到课题 {title}。");
            return link.Groups[1].Value;
        }

        var topic = await Find("关闭验收本题");
        var otherTopic = await Find("关闭验收其他题");
        var withdrawnTopic = await Find("关闭验收已撤回");
        var topicId = long.Parse(topic.Split('/')[2]);
        var otherTopicId = long.Parse(otherTopic.Split('/')[2]);
        Console.WriteLine($"#42 本题 {topic} 其他题 {otherTopic} 已撤回 {withdrawnTopic}");

        var before = await topics.DetailsAsync(leadKey, topicId, default);
        var otherBefore = await topics.DetailsAsync(leadKey, otherTopicId, default);
        Require(otherBefore is { ClosedAt: null, LeadVersion: not null }
            && otherBefore.Topic.Status == "可报名" && otherBefore.Topic.Registered == 0
            && otherBefore.Topic.Approved == 0 && otherBefore.Topic.Quota == 2,
            "关闭前其他课题应保持开放且无人报名。");
        Require(before is { ClosedAt: null, ClosedBy: null, LeadVersion: not null }
            && before.Topic.Status == "可报名" && before.Topic.Registered == 3 && before.Topic.Approved == 1
            && before.Topic.Quota == 2 && before.Topic.Remaining == 1, "关闭前课题计数或状态不符。");
        var beforeVersion = Convert.ToHexString(before.LeadVersion!);
        var beforeRoster = await applications.RosterAsync(leadKey, topicId, new(), default);
        Require(beforeRoster.Total == 5
            && beforeRoster.Rows.Count(row => row.State == "Pending") == 2
            && beforeRoster.Rows.Any(row => row.State == "Approved")
            && beforeRoster.Rows.Any(row => row.State == "Rejected")
            && beforeRoster.Rows.Any(row => row.State == "Withdrawn"), "关闭前名单或历史状态不符。");
        var history = beforeRoster.Rows.Where(row => row.State is "Rejected" or "Withdrawn")
            .Select(row => (row.Id, row.State, row.Reviewer, row.ReviewedAt, row.RejectReason, row.WithdrawnAt,
                Convert.ToHexString(row.Version))).OrderBy(row => row.Id).ToArray();

        var leadDetail = await Page(lead, topic);
        Require(leadDetail.Contains("可报名") && leadDetail.Contains($"action=\"{topic}/close\"")
            && leadDetail.Contains("data-confirm") && leadDetail.Contains("已有待审报名仍可审核")
            && leadDetail.Contains($"name=\"Version\" value=\"{beforeVersion}\""),
            "主指导详情应展示提前停止入口、确认和当前版本。");
        var jointDetail = await Page(joint, topic);
        Require(jointDetail.Contains("可报名") && !jointDetail.Contains($"{topic}/close"),
            "联指可看详情，但不得出现提前停止入口。");
        Console.WriteLine("PASS 主指导详情可见确认入口，联指无入口");

        using var forged = await PostAsync(lead, topic + "/close",
            CloseFields(beforeVersion), includeToken: false);
        using var invalidVersion = await PostAsync(lead, topic + "/close", CloseFields("xx"));
        using var unconfirmed = await PostAsync(lead, topic + "/close", CloseFields(beforeVersion, confirmed: false));
        using var byStudent = await PostAsync(approveStudent, topic + "/close", CloseFields(beforeVersion));
        using var byJoint = await PostAsync(joint, topic + "/close", CloseFields(beforeVersion));
        using var byOutsider = await PostAsync(outsider, topic + "/close", CloseFields(beforeVersion));
        using var stale = await PostAsync(lead, topic + "/close", CloseFields(new string('0', 16)));
        using var withdrawn = await PostAsync(lead, withdrawnTopic + "/close", CloseFields(new string('0', 16)));
        Require(forged.StatusCode == HttpStatusCode.BadRequest
            && invalidVersion.StatusCode == HttpStatusCode.BadRequest
            && unconfirmed.StatusCode == HttpStatusCode.BadRequest
            && byStudent.StatusCode == HttpStatusCode.Forbidden
            && byJoint.StatusCode == HttpStatusCode.Forbidden
            && byOutsider.StatusCode == HttpStatusCode.Forbidden
            && stale.StatusCode == HttpStatusCode.Conflict
            && withdrawn.StatusCode == HttpStatusCode.Conflict,
            "未确认/无效版本/缺防伪应 400，非主指导应 403，旧版或已撤回应 409。");
        var unchanged = await topics.DetailsAsync(leadKey, topicId, default);
        Require(unchanged.ClosedAt is null && unchanged.LeadVersion is not null
            && Convert.ToHexString(unchanged.LeadVersion) == beforeVersion,
            "被拒绝的提前停止请求不得改变课题版本或关闭状态。");
        Console.WriteLine("PASS 确认、版本、防伪、联指/无关教师/学生拒绝且状态不变");

        using var closed = await PostAsync(lead, topic + "/close", CloseFields(beforeVersion));
        Require(closed.StatusCode == HttpStatusCode.SeeOther && closed.Headers.Location?.OriginalString == topic,
            $"主指导确认关闭应 303 返回详情，实际 HTTP {(int)closed.StatusCode}。");
        var afterClose = await topics.DetailsAsync(leadKey, topicId, default);
        Require(afterClose.ClosedAt is not null && afterClose.ClosedBy == "关闭教师0"
            && afterClose.Topic.Status == "提前停止受理" && afterClose.Topic.Registered == 3
            && afterClose.Topic.Approved == 1 && afterClose.Topic.Quota == 2 && afterClose.Topic.Remaining == 1
            && afterClose.LeadVersion is not null && Convert.ToHexString(afterClose.LeadVersion) != beforeVersion,
            "关闭应只写本题关闭留痕，不改人数、名额或批次。");
        using var replayOld = await PostAsync(lead, topic + "/close", CloseFields(beforeVersion));
        using var replayNew = await PostAsync(lead, topic + "/close", CloseFields(Convert.ToHexString(afterClose.LeadVersion!)));
        var afterReplay = await topics.DetailsAsync(leadKey, topicId, default);
        Require(replayOld.StatusCode == HttpStatusCode.Conflict && replayNew.StatusCode == HttpStatusCode.Conflict
            && afterReplay.ClosedAt == afterClose.ClosedAt && afterReplay.ClosedBy == afterClose.ClosedBy
            && afterReplay.LeadVersion!.SequenceEqual(afterClose.LeadVersion),
            "重复关闭应 409，且不得改写原关闭时间和版本。");
        var otherAfterClose = await topics.DetailsAsync(leadKey, otherTopicId, default);
        Require(otherAfterClose is { ClosedAt: null, LeadVersion: not null }
            && otherAfterClose.LeadVersion.SequenceEqual(otherBefore.LeadVersion!)
            && otherAfterClose.Topic.Status == "可报名" && otherAfterClose.Topic.Registered == 0
            && otherAfterClose.Topic.Approved == 0 && otherAfterClose.Topic.Quota == 2,
            "关闭只作用本题，不得改变其他课题状态或版本。");
        var afterRoster = await applications.RosterAsync(leadKey, topicId, new(), default);
        var afterHistory = afterRoster.Rows.Where(row => row.State is "Rejected" or "Withdrawn")
            .Select(row => (row.Id, row.State, row.Reviewer, row.ReviewedAt, row.RejectReason, row.WithdrawnAt,
                Convert.ToHexString(row.Version))).OrderBy(row => row.Id).ToArray();
        var unchangedRows = afterRoster.Rows.All(row =>
        {
            var previous = beforeRoster.Rows.Single(old => old.Id == row.Id);
            return previous.State == row.State && previous.Version.SequenceEqual(row.Version);
        });
        Require(afterRoster.Rows.Count == beforeRoster.Rows.Count
            && unchangedRows
            && afterHistory.SequenceEqual(history), "关闭不得改写已有报名和历史状态。");

        var closedDetail = await Page(lead, topic);
        Require(closedDetail.Contains("提前停止受理") && closedDetail.Contains("关闭教师0")
            && closedDetail.Contains("提前停止受理时间") && !closedDetail.Contains($"action=\"{topic}/close\"")
            && closedDetail.Contains($"href=\"/topics/{topicId}/applications\""),
            "关闭后详情应展示状态、关闭人和时间，保留名单入口并移除关闭表单。");
        var closedJoint = await Page(joint, topic);
        Require(closedJoint.Contains("提前停止受理") && !closedJoint.Contains($"{topic}/close"),
            "联指详情应看到提前停止受理，但仍无操作入口。");
        var closedStudent = await Page(fresh, topic);
        Require(closedStudent.Contains("提前停止受理") && !closedStudent.Contains("提交报名"),
            "学生详情应展示提前停止受理且不再显示报名表单。");
        var catalog = await Page(lead, "/topics?year=2242");
        Require(RowHtml(catalog, "关闭验收本题").Contains("提前停止受理")
            && RowHtml(catalog, "关闭验收其他题").Contains("可报名")
            && RowHtml(catalog, "关闭验收已撤回").Contains("已撤回"), "列表状态应区分关闭、其他题和已撤回。");
        var filtered = await Page(fresh, "/topics?year=2242&status=" + Uri.EscapeDataString("提前停止受理"));
        Require(filtered.Contains("共 1 条") && filtered.Contains("关闭验收本题")
            && !filtered.Contains("关闭验收其他题"), "状态筛选应可检索提前停止受理。");
        Console.WriteLine("PASS 关闭留痕、计数/历史/名额不变，详情与列表展示提前停止受理");

        using var deniedSubmit = await PostAsync(fresh, topic + "/applications",
            new() { ["Statement"] = "关闭后直接提交" });
        var deniedHtml = await HtmlAsync(deniedSubmit);
        Require(deniedSubmit.StatusCode == HttpStatusCode.Conflict
            && deniedHtml.Contains("本题已提前停止受理") && deniedHtml.Contains("关闭后直接提交"),
            "关闭后直接提交应 409、提示提前停止受理并保留草稿。");
        try
        {
            await applications.SubmitAsync(freshKey, topicId, "服务端直调", null, default);
            throw new InvalidOperationException("关闭后的课题不应允许新报名。");
        }
        catch (RegistrationException error)
        {
            Require(error.Failure == ApplicationFailure.TopicClosed,
                $"关闭课题应映射 TopicClosed，实际 {error.Failure}。");
        }
        using var otherSubmit = await PostAsync(fresh, otherTopic + "/applications",
            new() { ["Statement"] = "其他题仍开放" });
        Require(otherSubmit.StatusCode == HttpStatusCode.SeeOther,
            $"同批次其他课题仍应允许提交，实际 HTTP {(int)otherSubmit.StatusCode}。");
        var otherAfter = await topics.DetailsAsync(leadKey, otherTopicId, default);
        Require(otherAfter.Topic.Status == "可报名" && otherAfter.Topic.Registered == 1
            && otherAfter.Topic.Approved == 0 && otherAfter.Topic.Remaining == 2,
            "同批次其他课题应继续受理新报名，证明批次未关闭。");
        Console.WriteLine("PASS 关闭后直报 409 且无写入，同批次其他题仍可报名");

        var jointRoster = await Page(joint, topic + "/applications");
        Require(jointRoster.Contains("/approve") && jointRoster.Contains("/reject")
            && jointRoster.Contains("关闭验收待审3") && jointRoster.Contains("关闭验收待审6"),
            "关闭后已有待审仍应显示审核入口。");
        var pendingOne = afterRoster.Rows.Single(row => row.StudentNo == "fixture42-3");
        var pendingTwo = afterRoster.Rows.Single(row => row.StudentNo == "fixture42-6");
        using var approved = await PostAsync(joint, $"{topic}/applications/{pendingOne.Id}/approve",
            new() { ["Version"] = Convert.ToHexString(pendingOne.Version), ["Confirmed"] = "true" });
        using var rejected = await PostAsync(joint, $"{topic}/applications/{pendingTwo.Id}/reject",
            new() { ["Version"] = Convert.ToHexString(pendingTwo.Version), ["Reason"] = "关闭后审核不通过" });
        Require(approved.StatusCode == HttpStatusCode.SeeOther && rejected.StatusCode == HttpStatusCode.SeeOther,
            $"关闭后联指仍应可审核已有待审，实际 {(int)approved.StatusCode}/{(int)rejected.StatusCode}。");
        var reviewed = await applications.RosterAsync(leadKey, topicId, new(), default);
        Require(reviewed.Rows.Single(row => row.Id == pendingOne.Id).State == "Approved"
            && reviewed.Rows.Single(row => row.Id == pendingTwo.Id) is { State: "Rejected", RejectReason: "关闭后审核不通过" },
            "关闭后审核结果应正常保存。");
        var full = await topics.DetailsAsync(leadKey, topicId, default);
        Require(full.Topic.Status == "提前停止受理" && full.Topic.Approved == 2
            && full.Topic.Remaining == 0 && full.ClosedAt == afterClose.ClosedAt,
            "关闭后审核通过应正常占用名额，状态仍为提前停止受理。");
        Console.WriteLine("PASS 关闭后已有待审仍可审核通过/不通过，状态保持提前停止受理");

        var exiting = reviewed.Rows.Single(row => row.StudentNo == "fixture42-4");
        using var exited = await PostAsync(lead, $"{topic}/applications/{exiting.Id}/exit",
            new()
            {
                ["Version"] = Convert.ToHexString(exiting.Version), ["Confirmed"] = "true",
                ["Reason"] = "关闭后线下确认退出"
            });
        Require(exited.StatusCode == HttpStatusCode.SeeOther, $"关闭后办理退出应成功，实际 {(int)exited.StatusCode}。");
        var released = await topics.DetailsAsync(leadKey, topicId, default);
        Require(released.Topic.Status == "提前停止受理" && released.Topic.Approved == 1
            && released.Topic.Remaining == 1 && released.ClosedAt == afterClose.ClosedAt
            && released.ClosedBy == "关闭教师0", "释放名额后仍应保持关闭。");
        using var stillDenied = await PostAsync(fresh, topic + "/applications",
            new() { ["Statement"] = "释放名额后仍直接提交" });
        Require(stillDenied.StatusCode == HttpStatusCode.Conflict
            && (await HtmlAsync(stillDenied)).Contains("本题已提前停止受理"),
            "释放名额后直接提交仍应被拒。");
        var finalRoster = await applications.RosterAsync(leadKey, topicId, new(), default);
        Require(finalRoster.Total == 5 && !finalRoster.Rows.Any(row => row.StudentNo == "fixture42-8")
            && (await Page(fresh, "/topics?year=2242&status=" + Uri.EscapeDataString("提前停止受理")))
                .Contains("关闭验收本题"), "释放名额后不得恢复受理或新增记录。");
        Console.WriteLine("PASS 释放名额后仍保持关闭，直接提交仍 409");
    }

    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var post = await client.PostAsync("/topics/1/close", null);
        Require(post.StatusCode == HttpStatusCode.Unauthorized,
            $"匿名提前停止本题报名应返回 401，实际 {(int)post.StatusCode}。");
        Console.WriteLine("PASS 匿名提前停止本题报名返回 401");
    }

    private static Dictionary<string, string> CloseFields(string version, bool confirmed = true) => new()
    {
        ["Version"] = version, ["Confirmed"] = confirmed.ToString(),
        ["LeadId"] = "-1", ["ClosedBy"] = "-1", ["ClosedAt"] = "2000-01-01", ["State"] = "Withdrawn"
    };

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string url,
        Dictionary<string, string> fields, bool includeToken = true)
    {
        using var page = await client.GetAsync("/workspace");
        var values = new Dictionary<string, string>(fields);
        if (includeToken)
            values["__RequestVerificationToken"] = await TokenAsync(page);
        using var form = new FormUrlEncodedContent(values);
        return await client.PostAsync(url, form);
    }

    private static async Task<string> Page(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Require(response.IsSuccessStatusCode, $"GET {url} 返回 {(int)response.StatusCode}。");
        return await HtmlAsync(response);
    }

    private static string RowHtml(string html, string title)
    {
        var row = html.Split("<tr>").SingleOrDefault(part => part.Contains($"<td>{title}</td>"));
        Require(row is not null, $"列表缺少课题行 {title}。");
        return row!;
    }
}
