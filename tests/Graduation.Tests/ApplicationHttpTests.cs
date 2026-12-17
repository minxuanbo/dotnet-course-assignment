using System.Net;
using System.Text.RegularExpressions;
using Graduation.Infrastructure.Authentication;
using Graduation.Application.Authentication;
using Graduation.Application.Batches;
using Graduation.Infrastructure.Batches;
using Graduation.Infrastructure.Topics;
using Graduation.Infrastructure.Applications;
using Graduation.Web.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using static AuthHttpClient;

internal static class ApplicationHttpTests
{
    public static async Task InvalidStatementAsync()
    {
        foreach (var draft in new[] { " \t　", new string('陈', 2001) })
        {
            var controller = new ApplicationsController(new SqlApplicationStore(null),
                new Graduation.Web.ApplicationPdfs(Path.Combine(Path.GetTempPath(), "graduation-test-pdfs")))
            {
                ControllerContext = new() { HttpContext = new DefaultHttpContext() }
            };
            var result = await controller.EditStatement(1, new byte[8], draft, default);
            Require(result is ViewResult view && controller.Response.StatusCode == 400
                && view.ViewData["Error"] is string && (string?)view.ViewData["Statement"] == draft,
                "空白或超长修改必须在访问数据库前拒绝并保留输入。");
        }
        Console.WriteLine("PASS 修改陈述拒绝空白、超长并保留草稿");
        var edit = new ApplicationsController(new SqlApplicationStore(null),
            new Graduation.Web.ApplicationPdfs(Path.Combine(Path.GetTempPath(), "graduation-test-pdfs")))
        {
            ControllerContext = new() { HttpContext = new DefaultHttpContext {
                User = Graduation.Web.Authentication.CookieSessionEvents.CreateTicket(new(1, 1))
            } }
        };
        var valid = new string('字', 2000);
        var unavailable = await edit.EditStatement(1, new byte[8], valid, default);
        Require(edit.Response.StatusCode == 503 && unavailable is ViewResult failure
            && (string?)failure.ViewData["Statement"] == valid,
            "2000 字合法修改在服务未配置时应保留草稿并返回 503。");
    }

    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var page = await client.GetAsync("/me/applications");
        Require(page.StatusCode == HttpStatusCode.Redirect && page.Headers.Location?.AbsolutePath == "/login",
            $"匿名访问我的报名应跳转登录，实际 {(int)page.StatusCode}。");
        using var post = await client.PostAsync("/topics/1/applications", null);
        Require(post.StatusCode == HttpStatusCode.Unauthorized, $"匿名报名应返回 401，实际 {(int)post.StatusCode}。");
        Console.WriteLine("PASS 匿名读取我的报名跳转登录，匿名提交返回 401");
        using var edit = await client.PostAsync("/me/applications/1/statement", null);
        Require(edit.StatusCode == HttpStatusCode.Unauthorized, $"匿名修改陈述应返回 401，实际 {(int)edit.StatusCode}。");
        Console.WriteLine("PASS 匿名修改陈述返回 401");
    }

    public static async Task RunSqlAsync(string path)
    {
        var config = GraduationSqlConnection.ForCourseDatabase(AuthSecrets.Read(path).ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "仅允许使用 Graduation_Test。");
        using var connection = new SqlConnection(config.ConnectionString);
        await connection.OpenAsync();
        await DeniedAsync(connection, "EXEC dbo.MyApplications -1, 0");
        await DeniedAsync(connection, "EXEC dbo.SubmitApplication -1, 0, -1, N'测试'");
        Console.WriteLine("PASS 两个过程拒绝无效会话");
        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        async Task<HttpClient> Login(string suffix)
        {
            var client = Create(address);
            using var login = await SignInAsync(client, "fixture12-" + suffix, password);
            Require(login.StatusCode == HttpStatusCode.SeeOther, $"独立 {suffix} 账号登录返回 {(int)login.StatusCode}。");
            return client;
        }
        using var student = await Login("student");
        await CheckHistoryAsync(student);
        var token = await CheckFormAsync(student);
        var batches = new SqlBatchStore(config.ConnectionString);
        var topics = new SqlTopicStore(config.ConnectionString);
        var auth = new SqlAccountAuthStore(config.ConnectionString);
        async Task<SessionKey> Key(string name)
        {
            var login = await auth.FindLoginAsync("fixture12-" + name, default);
            return new(login!.Account.Id, login.SessionVersion);
        }
        var adminKey = await Key("admin");
        var leadKey = await Key("lead");
        var options = await topics.OptionsAsync(leadKey, default);
        var major = options.Majors.Single(m => m.Name == "报名专业乙").Id;
        var year = checked((short)Enumerable.Range(2400, 100).First(y => !options.Batches.Any(b => b.Year == y)));
        var start = new DateTime(2020, 1, 1);
        var end = new DateTime(2099, 1, 1);
        var settings = new BatchSettings(year, start, end, end, end.AddDays(1), 2);
        await batches.SaveAsync(adminKey, null, null, settings, default);
        async Task<Batch> Current() => (await batches.ReadAsync(adminKey, null, year, 0, 1, default)).Batches.Single();
        var batch = await Current();
        async Task<long> Publish(string title) => await topics.PublishAsync(leadKey,
            batch.Id, new($"报名验收{year}{title}", "报名测试", "跨专业", 1, [major]), default);
        var a = await Publish("甲");
        Task<HttpResponseMessage> Apply(long id) => Post(student, $"/topics/{id}/applications", token,
            new() { ["Statement"] = "  跨专业申请" + id + "  ", ["id"] = "-1", ["StudentId"] = "-1", ["State"] = "Approved" });
        using var closed = await Apply(a);
        Require(closed.StatusCode == HttpStatusCode.Conflict, "关闭报名不能写入。");
        await batches.SetRegistrationAsync(adminKey, batch.Id, batch.Version, true, default);
        foreach (var (suffix, state) in new[] { ("approved", "已通过"), ("exited", "线下确认退出") })
        {
            using var former = await Login(suffix);
            using var historyPage = await former.GetAsync("/me/applications?year=2312");
            var personal = await HtmlAsync(historyPage);
            Require(personal.Contains("共 1 条") && personal.Contains(state) && personal.Contains(suffix == "approved" ? "剩余可报 0 份" : "剩余可报 2 份")
                && !personal.Contains("我的陈述"), "已通过和已退出各自仅见本人结果。");
            using var rejected = await Post(former, $"/topics/{a}/applications", await TokenAsync(historyPage),
                new() { ["Statement"] = "跨批次再报" });
            Require(rejected.StatusCode == (suffix == "approved" ? HttpStatusCode.Conflict : HttpStatusCode.SeeOther),
                "仅当前有效录取阻止跨批次报名。");
        }
        Console.WriteLine("PASS 当前录取阻止再报，退出后可报新题");
        var studentKey = await Key("student");
        await DeniedAsync(connection, $"EXEC dbo.SubmitApplication {studentKey.UserId}, 0, {a}, N'失效版本'");
        await DeniedAsync(connection, $"EXEC dbo.SubmitApplication {adminKey.UserId}, {adminKey.Version}, {a}, N'越权'");
        await CheckLockAsync(config.ConnectionString, connection, student, studentKey, batches, adminKey, await Current(), a, Apply);
        await batches.SaveAsync(adminKey, batch.Id, (await Current()).Version, settings, default);
        var responses = await Task.WhenAll(Apply(a), Apply(a));
        Require(responses.Count(r => r.StatusCode == HttpStatusCode.SeeOther && r.Headers.Location?.OriginalString == "/me/applications") == 1
            && responses.Count(r => r.StatusCode == HttpStatusCode.Conflict) == 1,
            $"双击仅写一份，实际 {string.Join('/', responses.Select(r => (int)r.StatusCode))}。");
        foreach (var response in responses) response.Dispose();
        using var first = await student.GetAsync($"/me/applications?year={year}");
        var one = await HtmlAsync(first);
        Require(one.Contains("共 1 条") && one.Contains($"跨专业申请{a}") && one.Contains("待审核 1 / 2")
            && one.Contains("剩余可报 1 份"), "按会话写入待审，双击不重复。");
        Console.WriteLine($"PASS {year} 学年关停、双击、跨专业报名、忽略伪造身份与状态");

        var b = await Publish("乙");
        var c = await Publish("丙");
        var race = await Task.WhenAll(Apply(b), Apply(c));
        using var winner = race.Single(r => r.StatusCode == HttpStatusCode.SeeOther);
        using var loser = race.Single(r => r.StatusCode == HttpStatusCode.Conflict);
        Require((await HtmlAsync(loser)).Contains("待审志愿已达上限"), "另一份必须因 L=2 被拒。");
        using var before = await student.GetAsync($"/me/applications?year={year}");
        var two = await HtmlAsync(before);
        Require(two.Contains("共 2 条") && two.Contains("剩余可报 0 份")
            && two.Contains($"跨专业申请{a}") && (two.Contains($"跨专业申请{b}<") ^ two.Contains($"跨专业申请{c}<")),
            "并行提交后应有且仅有两份待审。");

        using var admin = await Login("admin");
        using var forbidden = await admin.GetAsync("/me/applications");
        using var workspace = await admin.GetAsync("/workspace");
        using var noAccess = await Post(admin, $"/topics/{a}/applications", await TokenAsync(workspace), new() { ["Statement"] = "越权" });
        Require(forbidden.StatusCode == HttpStatusCode.Forbidden && noAccess.StatusCode == HttpStatusCode.Forbidden,
            "无权限的账号不能查看学生记录或提交报名。");
        using var edit = await admin.GetAsync($"/batches/{batch.Id}/edit");
        var original = await Current();
        using var reduced = await Post(admin, $"/batches/{batch.Id}/edit", await TokenAsync(edit), new()
        {
            ["Version"] = Convert.ToHexString(original.Version), ["SchoolYear"] = year.ToString(), ["WishLimit"] = "1",
            ["RegStart"] = "2020-01-01T08:00", ["RegEnd"] = "2099-01-01T08:00",
            ["ReviewStart"] = "2099-01-01T08:00", ["ReviewEnd"] = "2099-01-02T08:00"
        });
        Require(reduced.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(reduced)).Contains("有 1 名学生"),
            $"降 L 应拒绝并提示影响 1 名学生，实际 {(int)reduced.StatusCode}。");
        var unchanged = await Current();
        Require(unchanged.Settings == settings && unchanged.Version.SequenceEqual(original.Version) && unchanged.RegistrationEnabled,
            "降 L 失败不应改变原批次。");
        using var after = await student.GetAsync($"/me/applications?year={year}");
        var retained = await HtmlAsync(after);
        Require(retained.Contains("待审核 2 / 2") && retained.Contains($"跨专业申请{a}")
            && retained.Contains($"跨专业申请{(winner == race[0] ? b : c)}"), "降 L 失败后应完整保留两份原始待审。");
        await batches.SetRegistrationAsync(adminKey, batch.Id, unchanged.Version, false, default);
        using var stopped = await Apply(winner == race[0] ? c : b);
        Require(stopped.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(stopped)).Contains("未开放报名"),
            "管理员手动关闭后不得提交。");
        Console.WriteLine("PASS 乙丙竞争最后一份志愿、降 L 被拒、批次版本及两份待审不变、手动关停");
    }

    private static async Task CheckHistoryAsync(HttpClient student)
    {
        using var mine = await student.GetAsync("/me/applications?year=2312&studentId=-1");
        Require(mine.IsSuccessStatusCode, $"我的报名应返回 200，实际 {(int)mine.StatusCode}。");
        var history = await HtmlAsync(mine);
        foreach (var expected in new[] { "共 11 条", "已撤回", "失效", "课题已撤回", "我的陈述报名历史待审", "2020-02-01 08:00",
                                         "方向不符", "未填写理由", "剩余可报 1 份" })
            Require(history.Contains(expected), $"报名历史应包含 {expected}。");
        Require(!history.Contains("他人陈述"), "不得返回他人陈述。");
        using var result = await student.GetAsync("/me/applications?year=2312&state=Rejected&q=拒绝甲");
        var filtered = await HtmlAsync(result);
        Require(filtered.Contains("方向不符") && !filtered.Contains("我的陈述报名历史待审") && filtered.Contains("剩余可报 1 份"),
            "筛选不能改变本批次剩余额度。");
        Console.WriteLine("PASS 本人历史、原因、时间、学年与状态组合筛选");

        using var page = await student.GetAsync("/me/applications?year=2312&pageSize=10");
        var next = Regex.Match(await HtmlAsync(page), "href=\"([^\"]+)\">下一页").Groups[1].Value;
        Require(next.Length > 0, "11 条历史应显示下一页。");
        using var last = await student.GetAsync(next);
        var lastHtml = await HtmlAsync(last);
        Require(lastHtml.Contains("共 11 条") && lastHtml.Contains("第 2 页") && lastHtml.Contains("上一页")
            && Regex.Matches(lastHtml, "<article").Count == 1, "学年和每页 10 条应在翻页时保留。");
        using var empty = await student.GetAsync("/me/applications?year=2312&state=Exited");
        Require((await HtmlAsync(empty)).Contains("没有符合条件的记录"), "筛选空态应可见。");
    }

    private static async Task<string> CheckFormAsync(HttpClient student)
    {
        async Task<string> TopicPath(string title)
        {
            var list = await student.GetStringAsync("/topics?q=" + title);
            var link = Regex.Match(list, "href=\"(/topics/[0-9]+)");
            Require(link.Success, $"缺少验收课题 {title}。");
            return link.Groups[1].Value;
        }
        var topic = await TopicPath("报名已有退出");
        using var details = await student.GetAsync(topic);
        var form = await HtmlAsync(details);
        Require(form.Contains("专业不匹配") && form.Contains("提交报名") && form.Contains("个人陈述"),
            "跨专业学生可在详情提交陈述。");
        var token = await TokenAsync(details);
        using var blank = await Post(student, topic + "/applications", token, new() { ["Statement"] = " \t　" });
        Require(blank.StatusCode == HttpStatusCode.BadRequest && (await HtmlAsync(blank)).Contains("请填写个人陈述"),
            "空白陈述在字段下方提示。");

        using var tooLong = await Post(student, topic + "/applications", token, new() { ["Statement"] = new string('陈', 2001) });
        Require(tooLong.StatusCode == HttpStatusCode.BadRequest && (await HtmlAsync(tooLong)).Contains(new string('陈', 2001)),
            "超长陈述应保留原文。");
        Console.WriteLine("PASS 跨专业显示表单、空白拒绝、超长回显");
        using var noToken = await student.PostAsync(topic + "/applications", null);
        Require(noToken.StatusCode == HttpStatusCode.BadRequest, "写入必须带防伪令牌。");
        foreach (var (title, reason) in new[] { ("报名满额", "已满"), ("报名主动撤回", "不能重复报名"), ("报名拒绝甲", "不能重复报名"),
                                                 ("报名截止", "未开放报名") })
        {
            var detailPath = await TopicPath(title);
            using var conflict = await Post(student, detailPath + "/applications", token, new() { ["Statement"] = "保留陈述" });
            var body = await HtmlAsync(conflict);
            Require(conflict.StatusCode == HttpStatusCode.Conflict && body.Contains(reason) && body.Contains("保留陈述"),
                $"应提示{reason}并保留陈述。");
        }
        Console.WriteLine("PASS 满额、历史唯一、截止、分页、空态和防伪");
        return token;
    }

    private static async Task CheckLockAsync(string connectionString, SqlConnection connection, HttpClient student, SessionKey studentKey,
        SqlBatchStore batches, SessionKey adminKey, Batch batch, long topic, Func<long, Task<HttpResponseMessage>> apply)
    {
        var year = batch.Settings.SchoolYear;
        var url = $"/me/applications?year={year}";
        using (var transaction = connection.BeginTransaction())
        {
            using var submit = new SqlCommand("EXEC dbo.SubmitApplication @student,@version,@topic,N'尚未提交'", connection, transaction);
            submit.Parameters.AddWithValue("@student", studentKey.UserId);
            submit.Parameters.AddWithValue("@version", studentKey.Version);
            submit.Parameters.AddWithValue("@topic", topic);
            await submit.ExecuteNonQueryAsync();
            using var read = await student.GetAsync(url);
            var html = await HtmlAsync(read);
            Require(html.Contains("共 0 条") && !html.Contains("尚未提交"), "快照读不能看到未提交记录。");
            using var timeout = await apply(topic);
            Require(timeout.StatusCode == HttpStatusCode.ServiceUnavailable && (await HtmlAsync(timeout)).Contains("刷新"),
                $"等待写锁超时应为 503，实际 {(int)timeout.StatusCode}。");
            transaction.Rollback();
        }
        Console.WriteLine("PASS 并发快照无脏读、统一写锁超时 503、外层事务回滚");

        // Use server times on both connections. Prepare the batch before the short lock window.
        using var contender = new SqlConnection(connectionString);
        await contender.OpenAsync();
        using var clock = new SqlCommand("SELECT SYSUTCDATETIME()", connection);
        var end = ((DateTime)(await clock.ExecuteScalarAsync())!).AddSeconds(6);
        await batches.SaveAsync(adminKey, batch.Id, batch.Version, batch.Settings with { RegEnd = end }, default);
        using var acquire = new SqlCommand("""
            SET XACT_ABORT ON;
            WHILE SYSUTCDATETIME() < DATEADD(millisecond,-1800,@end) WAITFOR DELAY '00:00:00.025';
            BEGIN TRANSACTION;
            DECLARE @code int;
            EXEC @code = sys.sp_getapplock @Resource='Graduation.Write.v1', @LockMode='Exclusive',
                @LockOwner='Transaction', @DbPrincipal='public', @LockTimeout=3000;
            IF @code < 0 THROW 51001, 'Lock unavailable.', 1;
            WAITFOR DELAY '00:00:01.900';
            COMMIT TRANSACTION;
            """, connection);
        acquire.Parameters.Add("@end", System.Data.SqlDbType.DateTime2).Value = end;
        var release = acquire.ExecuteNonQueryAsync();
        using var attempt = new SqlCommand("""
            WHILE SYSUTCDATETIME() < DATEADD(millisecond,-350,@end) WAITFOR DELAY '00:00:00.025';
            IF APPLOCK_TEST('public','Graduation.Write.v1','Exclusive','Session') <> 0
                THROW 51524, 'Expected write lock before deadline.', 1;
            DECLARE @start datetime2(7) = SYSUTCDATETIME();
            BEGIN TRY
                EXEC dbo.SubmitApplication @student,@version,@topic,N'截止点排队';
            END TRY
            BEGIN CATCH
                IF ERROR_NUMBER() <> 51503 THROW;
                SELECT DATEDIFF(millisecond,@start,@end), DATEDIFF(millisecond,@end,SYSUTCDATETIME()), @@TRANCOUNT;
            END CATCH
            """, contender);
        attempt.Parameters.AddWithValue("@student", studentKey.UserId);
        attempt.Parameters.AddWithValue("@version", studentKey.Version);
        attempt.Parameters.AddWithValue("@topic", topic);
        attempt.Parameters.Add("@end", System.Data.SqlDbType.DateTime2).Value = end;
        var queued = attempt.ExecuteReaderAsync();
        await release;
        using var result = await queued;
        Require(await result.ReadAsync() && result.GetInt32(0) > 0 && result.GetInt32(1) >= 0 && result.GetInt32(2) == 0,
            "应在截止前进入过程，截止后以 51503 拒绝并完整回滚。");
        using var empty = await student.GetAsync(url);
        Require((await HtmlAsync(empty)).Contains("共 0 条"), "超时及截止后均不得留下记录。");
        Console.WriteLine($"PASS 截止前 {result.GetInt32(0)} ms 入队，截止后 {result.GetInt32(1)} ms 拒绝，事务及记录归零");
    }

    private static async Task<HttpResponseMessage> Post(HttpClient client, string url, string token, Dictionary<string, string> fields)
    {
        using var form = new FormUrlEncodedContent(fields.Append(new("__RequestVerificationToken", token)));
        return await client.PostAsync(url, form);
    }

    private static async Task DeniedAsync(SqlConnection connection, string sql)
    {
        using var command = new SqlCommand(sql, connection);
        try { await command.ExecuteNonQueryAsync(); }
        catch (SqlException e)
        {
            Require(e.Number == 51500, $"无效会话应先拒绝，实际 SQL {e.Number}。");
            return;
        }
        throw new InvalidOperationException("无效会话不应访问报名。");
    }
}
