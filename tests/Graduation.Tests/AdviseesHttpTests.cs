using System.Net;
using System.Text.RegularExpressions;
using static AuthHttpClient;

internal static class AdviseesHttpTests
{
    public static async Task RunSqlAsync(string path, bool readOnly)
    {
        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        async Task<HttpClient> Login(int n)
        {
            var client = Create(address);
            using var response = await SignInAsync(client, $"fixture22-{n}", password);
            Require(response.StatusCode == HttpStatusCode.SeeOther, $"#22 登录失败，HTTP {(int)response.StatusCode}。");
            return client;
        }

        using var teacher = await Login(1);
        var list = await Page(teacher, "/me/advisees?year=2222");
        CheckRows(list);
        Require((await Page(teacher, "/workspace")).Contains("href=\"/me/advisees\""), "教师缺少指导名单入口。");
        Require(!list.Contains("指导验收待邀") && !list.Contains("指导验收无关") && !list.Contains("指导学生7")
            && !list.Contains("非公开陈述"), "越界课题、待审学生或陈述不应进入名单及选项。");
        using var owner = await Login(0);
        var other = await Page(owner, "/me/advisees");
        foreach (var id in new[] { TopicId(other, "待邀"), TopicId(other, "无关"), long.MaxValue.ToString() })
        {
            using var denied = await teacher.GetAsync($"/me/advisees?topicId={id}");
            Require(denied.StatusCode == HttpStatusCode.Forbidden && !(await HtmlAsync(denied)).Contains("指导学生"),
                "未接受、无关和不存在的课题须统一拒绝。");
        }
        using var empty = await Login(2);
        var forged = await Page(empty, "/me/advisees?teacherId=1");
        Require(forged.Contains("暂无指导的学生") && forged.Contains("共 0 条") && !forged.Contains("指导验收"),
            "无参与范围的教师不能伪造身份或看到他人筛选项。");
        using var student = await Login(3);
        using var forbidden = await student.GetAsync("/me/advisees");
        Require(forbidden.StatusCode == HttpStatusCode.Forbidden
            && !(await Page(student, "/workspace")).Contains("/me/advisees"), "无权限账号不可进入指导名单。");
        using var invalid = await teacher.GetAsync("/me/advisees?pageSize=1000");
        Require(invalid.StatusCode == HttpStatusCode.BadRequest, "不支持的分页大小须拒绝。");
        Console.WriteLine("PASS 工作区、待审、未接受、无关、空范围与越权 403");
        var topic = TopicId(list, "甲");
        foreach (var query in new[] { "q=指导学生3", "q=fixture22-3", $"topicId={topic}", "isLead=false" })
        {
            var match = await Page(teacher, "/me/advisees?year=2222&" + query);
            Require(match.Contains("共 1 条") && match.Contains("<td>fixture22-3</td>") && !match.Contains("指导学生4"),
                "按姓名、学号、课题或联指筛选均应仅得到甲的学生。");
        }
        var none = await Page(teacher, $"/me/advisees?topicId={topic}&isLead=true");
        Require(none.Contains("共 0 条") && none.Contains("没有符合条件的记录") && none.Contains("清空筛选"),
            "组合筛选无结果需允许清空。");
        Console.WriteLine("PASS 姓名、学号、课题、身份与组合筛选");

        var first = await Page(teacher, "/me/advisees?year=2322&isLead=true&q=fixture22&pageSize=10");
        var second = await Page(teacher, NextPage(first));
        Require(Regex.Matches(first, "<tr>").Count == 11 && Regex.Matches(second, "<tr>").Count == 2
            && second.Contains("共 11 条") && second.Contains("上一页") && !second.Contains("下一页")
            && Regex.Matches(first + second, @"<td>fixture22-\d+</td>").Select(m => m.Value).Distinct().Count() == 11,
            "分页需返回 10 + 1 行，无重复。");
        Console.WriteLine("PASS 2322 学年保留条件翻页，11 条无重复");

        using var leaving = await Login(19);
        const string exitQuery = "/me/advisees?year=2422&q=fixture22-19";
        var before = await Page(teacher, exitQuery);
        if (before.Contains("共 1 条"))
        {
            Require(!readOnly, "只读复查要求退出样本已结束，未执行退出。");
            Require(before.Contains("<td>fixture22-19</td>"), "只允许操作 #22 独立退出样本。");
            var id = TopicId(before, "退出");
            using var roster = await teacher.GetAsync($"/topics/{id}/applications?q=fixture22-19");
            var html = await HtmlAsync(roster);
            var action = Regex.Match(html, $@"action=""(/topics/{id}/applications/\d+/exit[^""]*)""");
            var version = Regex.Match(html, @"name=""Version"" value=""([0-9A-F]+)""");
            Require(action.Success && version.Success && html.Contains("指导学生19"), "未找到独立样本的退出表单。");
            using var form = new FormUrlEncodedContent(new Dictionary<string,string>
            {
                ["Version"] = version.Groups[1].Value, ["Confirmed"] = "true", ["Reason"] = "指导名单验收已线下确认",
                ["__RequestVerificationToken"] = await TokenAsync(roster)
            });
            using var exit = await teacher.PostAsync(action.Groups[1].Value, form);
            Require(exit.StatusCode == HttpStatusCode.SeeOther, $"办理退出失败，HTTP {(int)exit.StatusCode}。");
            Console.WriteLine("PASS 独立样本由教师办理退出，303");
        }
        var history = await Page(leaving, "/me/applications");
        var after = await Page(teacher, exitQuery);
        Require(history.Contains("已退出") && history.Contains("指导名单验收已线下确认")
            && after.Contains("共 0 条") && !after.Contains("指导学生19") && !after.Contains("指导验收退出")
            && !(await Page(teacher, "/me/advisees")).Contains("fixture22-19"),
            "学生应保留退出历史，教师刷新后名单、选项和总数均应排除退出者。");
        Console.WriteLine("PASS 退出历史保留，指导名单刷新后排除退出者");
    }

    private static string NextPage(string html)
    {
        var next = Regex.Match(html, "href=\"([^\"]+)\">下一页</a>").Groups[1].Value;
        Require(html.Contains("共 11 条") && !html.Contains("上一页") && next.StartsWith("/me/advisees?")
            && next.Contains("2322") && next.Contains("fixture22"), "分页需保留筛选条件和总数。");
        return next;
    }

    private static void CheckRows(string list)
    {
        Require(list.Contains("共 2 条") && Regex.Matches(list, "<tr>").Count == 3
            && Regex.IsMatch(list, "<tr>[^<]*<td>指导验收甲</td>\\s*<td>联合指导</td>\\s*<td>指导学生3</td>")
            && Regex.IsMatch(list, "<tr>[^<]*<td>指导验收丙</td>\\s*<td>主指导</td>\\s*<td>指导学生4</td>")
            && list.Contains("2020-02-03 01:05") && list.Contains("北京时间"),
            "主指导和联指应各一行，多专业不重复，按北京时间显示通过时刻。");
        Require(list.Contains("name=\"year\"") && list.Contains("name=\"topicId\"") && list.Contains("name=\"q\"")
            && list.Contains("name=\"isLead\"") && list.Contains("name=\"pageSize\"") && list.Contains("正在加载"),
            "缺少名单筛选项或加载提示。");
        Console.WriteLine("PASS 2222 学年双身份、多专业去重及北京时间");
    }

    private static string TopicId(string html, string label)
    {
        var match = Regex.Match(html, $"<option value=\"([0-9]+)\"[^>]*>[^<]*指导验收{label}</option>");
        Require(match.Success, $"筛选项缺少指导验收{label}。");
        return match.Groups[1].Value;
    }

    private static async Task<string> Page(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Require(response.StatusCode == HttpStatusCode.OK, $"查询指导名单失败，HTTP {(int)response.StatusCode}。");
        return await HtmlAsync(response);
    }
}
