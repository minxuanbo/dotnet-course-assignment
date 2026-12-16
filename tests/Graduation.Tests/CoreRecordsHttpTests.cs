using System.Data;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Graduation.Application.Authentication;
using Graduation.Application.Batches;
using Graduation.Domain;
using Graduation.Infrastructure.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static AuthHttpClient;
using WebProgram = Graduation.Web.Program;

internal static class CoreRecordsHttpTests
{
    public static async Task RunAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name,
            EnvironmentName = "Production"
        });
        builder.Logging.ClearProviders();
        builder.Configuration["ConnectionStrings:Graduation"] = null;
        var accounts = new FakeAccounts();
        var batches = new FakeBatches();
        builder.Host.ConfigureContainer<IServiceCollection>((_, services) =>
        {
            services.AddSingleton<IAccountAuthStore>(accounts);
            services.AddSingleton<IBatchStore>(batches);
        });

        await using var app = WebProgram.Build(builder);
        app.Urls.Add("https://127.0.0.1:0");
        await app.StartAsync();
        var address = new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri;

        using var admin = Create(address);
        using var signedIn = await SignInAsync(admin, "admin", accounts.Password);
        Require(signedIn.StatusCode == HttpStatusCode.SeeOther, "管理员登录失败。");

        using var list = await admin.GetAsync("/batches");
        list.EnsureSuccessStatusCode();
        var html = await HtmlAsync(list);
        var closedVersion = Convert.ToHexString(batches.Items.Single(batch => batch.Id == 10).Version);
        Require(html.Contains("action=\"/batches/10/delete\"") && html.Contains("data-confirm")
            && html.Contains("删除批次") && html.Contains($"value=\"{closedVersion}\""),
            "关闭批次应显示带确认和版本的删除入口。");
        Require(!html.Contains("action=\"/batches/11/delete\""), "开放批次不应显示删除入口。");
        var adminToken = await TokenAsync(list);

        using var student = Create(address);
        using var studentLogin = await SignInAsync(student, "student", accounts.Password);
        Require(studentLogin.StatusCode == HttpStatusCode.SeeOther, "学生登录失败。");
        using var deniedPage = await student.GetAsync("/batches");
        Require(deniedPage.StatusCode == HttpStatusCode.Forbidden, "学生不能访问批次管理。");
        using var workspace = await student.GetAsync("/workspace");
        using var deniedDelete = await PostAsync(student, "/batches/10/delete",
            new() { ["Version"] = closedVersion, ["Confirmed"] = "true" }, await TokenAsync(workspace));
        Require(deniedDelete.StatusCode == HttpStatusCode.Forbidden && batches.DeleteCalls == 0,
            "学生不能删除批次，存储过程不应被调用。");

        using var noToken = await PostAsync(admin, "/batches/10/delete",
            new() { ["Version"] = closedVersion, ["Confirmed"] = "true" });
        Require(noToken.StatusCode == HttpStatusCode.BadRequest && batches.DeleteCalls == 0,
            "删除批次缺少防伪令牌应返回 400。");
        using var noUserDelete = await PostAsync(admin, "/users/2/delete", new(), adminToken);
        Require(noUserDelete.StatusCode == HttpStatusCode.NotFound, "用户不应提供硬删除入口。");

        foreach (var fields in new[]
        {
            new Dictionary<string, string> { ["Version"] = closedVersion },
            new Dictionary<string, string> { ["Version"] = closedVersion, ["Confirmed"] = "false" },
            new Dictionary<string, string> { ["Version"] = "xx", ["Confirmed"] = "true" },
            new Dictionary<string, string> { ["Confirmed"] = "true" }
        })
        {
            using var invalid = await PostAsync(admin, "/batches/10/delete", fields, adminToken);
            Require(invalid.StatusCode == HttpStatusCode.BadRequest && batches.DeleteCalls == 0,
                "未确认、缺版本或畸形版本应返回 400 且不调用存储过程。");
        }

        foreach (var (failure, status, message) in new[]
        {
            (BatchFailure.Stale, HttpStatusCode.Conflict, "修改"),
            (BatchFailure.NotClosed, HttpStatusCode.Conflict, "关闭报名"),
            (BatchFailure.InUse, HttpStatusCode.Conflict, "课题或报名"),
            (BatchFailure.Forbidden, HttpStatusCode.Forbidden, ""),
            (BatchFailure.Missing, HttpStatusCode.NotFound, ""),
            (BatchFailure.Unavailable, HttpStatusCode.ServiceUnavailable, "")
        })
        {
            batches.NextFailure = failure;
            using var response = await PostAsync(admin, "/batches/10/delete",
                new() { ["Version"] = closedVersion, ["Confirmed"] = "true" }, adminToken);
            var body = await HtmlAsync(response);
            Require(response.StatusCode == status && (message.Length == 0 || body.Contains(message)),
                $"{failure} 应映射为 {(int)status} 和可读提示，实际 {(int)response.StatusCode}。");
        }
        batches.NextFailure = null;

        using var deleted = await PostAsync(admin, "/batches/10/delete",
            new() { ["Version"] = closedVersion, ["Confirmed"] = "true" }, adminToken);
        Require(deleted.StatusCode == HttpStatusCode.SeeOther && deleted.Headers.Location?.OriginalString == "/batches"
            && batches.Items.All(batch => batch.Id != 10), "关闭空批次应删除并返回 303 到批次列表。");
        using var after = await admin.GetAsync("/batches");
        var afterHtml = await HtmlAsync(after);
        Require(after.IsSuccessStatusCode && afterHtml.Contains("已删除批次。")
            && !afterHtml.Contains("2610–2611"), "删除成功后列表应显示反馈且不再包含该批次。");
        Console.WriteLine("PASS #39 无库 HTTP 删除入口、确认版本校验、权限冲突映射和成功后回读");
    }

    public static async Task RunSqlAsync(string path)
    {
        var secrets = AuthSecrets.Read(path);
        var config = GraduationSqlConnection.ForCourseDatabase(secrets.ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "#39 验收只允许使用 Graduation_Test。");

        using (var db = new SqlConnection(config.ConnectionString))
        {
            await db.OpenAsync();
            using var probe = new SqlCommand("EXEC dbo.BatchDelete -1,0,-1,0x0000000000000000", db);
            try
            {
                await probe.ExecuteNonQueryAsync();
                throw new InvalidOperationException("删除批次过程应拒绝无效会话。");
            }
            catch (SqlException error)
            {
                Require(error.Number == 51200, $"删除批次过程应拒绝无效会话，实际 SQL {error.Number}。");
            }

            var studentAccount = await new SqlAccountAuthStore(config.ConnectionString).FindLoginAsync("S01", default)
                ?? throw new InvalidOperationException("缺少 S01 测试账号。");
            Require(studentAccount.Enabled && !studentAccount.MustChangePassword, "需要已完成首次改密的 S01 测试账号。");
            using var denied = new SqlCommand(
                "EXEC dbo.BatchDelete @UserId, @SessionVersion, @Id, @RV", db);
            denied.Parameters.AddWithValue("@UserId", studentAccount.Account.Id);
            denied.Parameters.AddWithValue("@SessionVersion", studentAccount.SessionVersion);
            denied.Parameters.AddWithValue("@Id", -1L);
            denied.Parameters.Add("@RV", SqlDbType.VarBinary, 8).Value = new byte[8];
            try
            {
                await denied.ExecuteNonQueryAsync();
                throw new InvalidOperationException("删除批次过程应拒绝无权限账号。");
            }
            catch (SqlException error)
            {
                Require(error.Number == 51200, $"删除批次过程应拒绝无权限账号，实际 SQL {error.Number}。");
            }
        }
        Console.WriteLine("PASS #39 097 BatchDelete 拒绝无效会话与无权限账号");

        var (host, address, _) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        using var admin = await LoginAsync(address, "admin", secrets.Passwords["admin"]);
        using var teacher = await LoginAsync(address, "T01", secrets.Passwords["T01"]);
        using var student = await LoginAsync(address, "S01", secrets.Passwords["S01"]);
        var adminToken = await TokenForAsync(admin);
        var teacherToken = await TokenForAsync(teacher);
        var studentToken = await TokenForAsync(student);

        var years = await UnusedYearsAsync(admin, 4);
        var mainYear = years[0];
        var emptyYear = years[1];
        var marker = "t39-" + Guid.NewGuid().ToString("N");

        var mainBatchId = await CreateBatchAsync(admin, adminToken, mainYear);
        var created = await ReadBatchAsync(admin, mainYear);
        Require(created.Html.Contains($"{mainYear}–{mainYear + 1}") && created.Html.Contains("已关闭"),
            "新批次应可查询且初始关闭。");
        using (var edited = await PostAsync(admin, $"/batches/{mainBatchId}/edit",
            BatchFields(mainYear, 2, created.Version), adminToken))
            Require(edited.StatusCode == HttpStatusCode.SeeOther, "批次配置应可修改。");
        var afterEdit = await ReadBatchAsync(admin, mainYear);
        Require(afterEdit.Html.Contains("<td>2</td>") && afterEdit.Html.Contains("<td>1</td>"),
            "修改 L=2 后应显示实际可报 1 份。");
        Console.WriteLine($"PASS #39 {mainYear} 批次新增、查询和修改");

        using (var opened = await PostAsync(admin, $"/batches/{mainBatchId}/open",
            new() { ["Version"] = afterEdit.Version }, adminToken))
            Require(opened.StatusCode == HttpStatusCode.SeeOther, "批次应可打开报名。");
        var openedBatch = await ReadBatchAsync(admin, mainYear);
        Require(openedBatch.Html.Contains("开放中"), "打开后应显示开放中。");
        using (var openDelete = await PostAsync(admin, $"/batches/{mainBatchId}/delete",
            new() { ["Version"] = openedBatch.Version, ["Confirmed"] = "true" }, adminToken))
        {
            var body = await HtmlAsync(openDelete);
            Require(openDelete.StatusCode == HttpStatusCode.Conflict && body.Contains("关闭报名"),
                "开放批次即使无课题也不能删除。");
        }
        using (var closed = await PostAsync(admin, $"/batches/{mainBatchId}/close",
            new() { ["Version"] = openedBatch.Version }, adminToken))
            Require(closed.StatusCode == HttpStatusCode.SeeOther, "批次应可关闭报名。");
        var closedBatch = await ReadBatchAsync(admin, mainYear);
        Require(closedBatch.Html.Contains("已关闭"), "关闭后应显示已关闭。");
        using (var stale = await PostAsync(admin, $"/batches/{mainBatchId}/delete",
            new() { ["Version"] = afterEdit.Version, ["Confirmed"] = "true" }, adminToken))
            Require(stale.StatusCode == HttpStatusCode.Conflict, "旧版本删除应返回 409。");
        using (var unconfirmed = await PostAsync(admin, $"/batches/{mainBatchId}/delete",
            new() { ["Version"] = closedBatch.Version }, adminToken))
            Require(unconfirmed.StatusCode == HttpStatusCode.BadRequest, "未确认删除应返回 400。");
        using (var denied = await PostAsync(student, $"/batches/{mainBatchId}/delete",
            new() { ["Version"] = closedBatch.Version, ["Confirmed"] = "true" }, studentToken))
            Require(denied.StatusCode == HttpStatusCode.Forbidden, "无批次管理权限不能删除。");
        using (var reopened = await PostAsync(admin, $"/batches/{mainBatchId}/open",
            new() { ["Version"] = closedBatch.Version }, adminToken))
            Require(reopened.StatusCode == HttpStatusCode.SeeOther, "批次应可重新打开报名。");
        Console.WriteLine($"PASS #39 {mainYear} 开关、未关闭拒绝、旧版本与越权拒绝");

        var newTopic = await GetHtmlAsync(teacher, "/topics/new");
        var batchOption = TopicHttpTests.OptionId(newTopic, $"{mainYear}–{mainYear + 1} 学年");
        var softwareMajor = TopicHttpTests.OptionId(newTopic, "软件工程");
        var computerMajor = TopicHttpTests.OptionId(newTopic, "计算机科学与技术");
        var topicTitle = marker + "-topic";
        using var published = await PostAsync(teacher, "/topics", new()
        {
            ["BatchId"] = batchOption, ["Title"] = topicTitle, ["Summary"] = "初版简介",
            ["Requirements"] = "初版要求", ["Quota"] = "1", ["MajorIds"] = softwareMajor
        }, teacherToken);
        var topicLocation = published.Headers.Location?.OriginalString;
        var topicMatch = Regex.Match(topicLocation ?? "", "^/topics/([0-9]+)/publication$");
        Require(published.StatusCode == HttpStatusCode.SeeOther && topicMatch.Success,
            "教师应可在新批次发布课题。");
        var topicId = long.Parse(topicMatch.Groups[1].Value, CultureInfo.InvariantCulture);
        Require((await GetHtmlAsync(teacher, "/topics?q=" + Uri.EscapeDataString(topicTitle))).Contains(topicTitle),
            "新课题应可在目录中查询。");
        var topicDetails = await GetHtmlAsync(teacher, $"/topics/{topicId}");
        Require(topicDetails.Contains("初版简介") && topicDetails.Contains("初版要求")
            && topicDetails.Contains("已通过 0 / 1"), "新课题详情应完整。");
        var topicEdit = await GetHtmlAsync(teacher, $"/topics/{topicId}/edit");
        var topicVersion = Regex.Match(topicEdit, "name=\"Version\"[^>]*value=\"([0-9A-F]{16})\"").Groups[1].Value;
        Require(topicVersion.Length == 16, "编辑课题应带当前版本。");
        var editedTitle = marker + "-edited";
        using (var topicEdited = await PostAsync(teacher, $"/topics/{topicId}/edit", new()
        {
            ["Version"] = topicVersion, ["Title"] = editedTitle, ["Summary"] = "修改后简介",
            ["Requirements"] = "修改后要求", ["Quota"] = "2", ["MajorIds"] = computerMajor
        }, teacherToken))
            Require(topicEdited.StatusCode == HttpStatusCode.SeeOther, "课题应可编辑。");
        var editedDetails = await GetHtmlAsync(teacher, $"/topics/{topicId}");
        Require(editedDetails.Contains(editedTitle) && editedDetails.Contains("修改后简介")
            && editedDetails.Contains("修改后要求") && editedDetails.Contains("已通过 0 / 2")
            && editedDetails.Contains("计算机科学与技术") && !editedDetails.Contains("软件工程"),
            "课题编辑应更新五项并保留详情可查。");
        Console.WriteLine($"PASS #39 {mainYear} 课题发布、查询和修改");

        using (var submitted = await PostAsync(student, $"/topics/{topicId}/applications",
            new() { ["Statement"] = "初次陈述" }, studentToken))
            Require(submitted.StatusCode == HttpStatusCode.SeeOther, "学生应可提交报名。");
        var mine = await GetHtmlAsync(student, $"/me/applications?year={mainYear}");
        var statementAction = Regex.Match(mine,
            "action=\"(/me/applications/([0-9]+)/statement[^\"]*)\"");
        var statementVersion = Regex.Match(mine, "name=\"version\" value=\"([^\"]+)\"").Groups[1].Value;
        Require(statementAction.Success && statementVersion.Length > 0
            && mine.Contains("初次陈述") && mine.Contains("待审核"),
            "本人报名应可查询并显示待审陈述与修改入口。");
        var applicationId = long.Parse(statementAction.Groups[2].Value, CultureInfo.InvariantCulture);
        using (var editedStatement = await PostAsync(student, statementAction.Groups[1].Value, new()
        {
            ["version"] = statementVersion, ["Statement"] = "修订后的陈述"
        }, studentToken))
            Require(editedStatement.StatusCode == HttpStatusCode.SeeOther, "开放期待审陈述应可修改。");
        Require((await GetHtmlAsync(teacher, $"/topics/{topicId}/applications")).Contains("修订后的陈述"),
            "教师刷新名单应看到修订后的陈述。");
        var mineAfterEdit = await GetHtmlAsync(student, $"/me/applications?year={mainYear}");
        Require(mineAfterEdit.Contains("修订后的陈述"), "本人应看到修改后的陈述。");
        var withdrawForm = Regex.Match(mineAfterEdit,
            $"action=\"(/me/applications/{applicationId}/withdraw[^\"]*)\"[\\s\\S]*?name=\"version\" value=\"([^\"]+)\"");
        Require(withdrawForm.Success, "待审报名应显示撤回入口。");
        using (var withdrawn = await PostAsync(student, withdrawForm.Groups[1].Value, new()
        {
            ["version"] = withdrawForm.Groups[2].Value, ["confirmed"] = "true"
        }, studentToken))
            Require(withdrawn.StatusCode == HttpStatusCode.SeeOther, "学生应可撤回待审报名。");
        Require((await GetHtmlAsync(student, $"/me/applications?year={mainYear}")).Contains("已撤回")
            && (await GetHtmlAsync(teacher, $"/topics/{topicId}/applications")).Contains("已撤回"),
            "撤回后本人和教师历史均应保留已撤回记录。");
        using (var noTopicDelete = await PostAsync(teacher, $"/topics/{topicId}/delete", new(), teacherToken))
            Require(noTopicDelete.StatusCode == HttpStatusCode.NotFound, "课题不应提供硬删除入口。");
        using (var noApplicationDelete = await PostAsync(student, $"/me/applications/{applicationId}/delete",
            new(), studentToken))
            Require(noApplicationDelete.StatusCode == HttpStatusCode.NotFound, "报名不应提供硬删除入口。");
        Console.WriteLine($"PASS #39 {mainYear} 报名提交、查询、待审陈述修改和撤回，历史保留且无硬删除入口");

        var beforeHistoryDelete = await ReadBatchAsync(admin, mainYear);
        using (var closeWithHistory = await PostAsync(admin, $"/batches/{mainBatchId}/close",
            new() { ["Version"] = beforeHistoryDelete.Version }, adminToken))
            Require(closeWithHistory.StatusCode == HttpStatusCode.SeeOther, "关联批次应可关闭。");
        var closedWithHistory = await ReadBatchAsync(admin, mainYear);
        using (var usedDelete = await PostAsync(admin, $"/batches/{mainBatchId}/delete",
            new() { ["Version"] = closedWithHistory.Version, ["Confirmed"] = "true" }, adminToken))
        {
            var body = await HtmlAsync(usedDelete);
            Require(usedDelete.StatusCode == HttpStatusCode.Conflict && body.Contains("课题或报名"),
                "有关联课题或报名的关闭批次不能删除。");
        }
        Require((await GetHtmlAsync(student, $"/me/applications?year={mainYear}")).Contains("修订后的陈述"),
            "拒绝删除后历史报名仍应保留。");

        var beforeTopicWithdraw = await GetHtmlAsync(teacher, $"/topics/{topicId}");
        var withdrawTopicVersion = Regex.Match(beforeTopicWithdraw,
            "name=\"Version\"[^>]*value=\"([0-9A-F]{16})\"").Groups[1].Value;
        using (var topicWithdrawn = await PostAsync(teacher, $"/topics/{topicId}/withdraw", new()
        {
            ["Version"] = withdrawTopicVersion, ["Reason"] = "方向调整", ["Confirmed"] = "true"
        }, teacherToken))
            Require(topicWithdrawn.StatusCode == HttpStatusCode.SeeOther, "主指导应可业务撤回课题。");
        var withdrawnDetails = await GetHtmlAsync(teacher, $"/topics/{topicId}");
        Require(withdrawnDetails.Contains("已撤回") && withdrawnDetails.Contains(editedTitle)
            && withdrawnDetails.Contains("方向调整"), "课题撤回后应只读保留人、时间和原因。");
        var afterTopicWithdraw = await ReadBatchAsync(admin, mainYear);
        using (var historicalDelete = await PostAsync(admin, $"/batches/{mainBatchId}/delete",
            new() { ["Version"] = afterTopicWithdraw.Version, ["Confirmed"] = "true" }, adminToken))
        {
            var body = await HtmlAsync(historicalDelete);
            Require(historicalDelete.StatusCode == HttpStatusCode.Conflict && body.Contains("课题或报名"),
                "历史课题仍属于批次，批次不能删除。");
        }
        Require((await ReadBatchAsync(admin, mainYear)).Id == mainBatchId,
            "有关联历史时批次必须保留。");
        Console.WriteLine($"PASS #39 {mainYear} 关闭后有关联拒绝、课题业务撤回保留历史、批次不删除");

        var emptyBatchId = await CreateBatchAsync(admin, adminToken, emptyYear);
        var emptyBatch = await ReadBatchAsync(admin, emptyYear);
        using (var deleted = await PostAsync(admin, $"/batches/{emptyBatchId}/delete",
            new() { ["Version"] = emptyBatch.Version, ["Confirmed"] = "true" }, adminToken))
            Require(deleted.StatusCode == HttpStatusCode.SeeOther && deleted.Headers.Location?.OriginalString == "/batches",
                "关闭且无课题无报名的批次应可删除。");
        Require((await GetHtmlAsync(admin, $"/batches?year={emptyYear}&pageSize=10")).Contains("没有符合条件的记录"),
            "删除后查询不到该批次。");
        using (var replay = await PostAsync(admin, $"/batches/{emptyBatchId}/delete",
            new() { ["Version"] = emptyBatch.Version, ["Confirmed"] = "true" }, adminToken))
            Require(replay.StatusCode == HttpStatusCode.NotFound, "重复删除已移除批次应返回 404。");
        Console.WriteLine($"PASS #39 {emptyYear} 关闭空批次删除、查询消失及重放 404");

        foreach (var raceYear in years[2..])
        {
            var raceBatchId = await CreateBatchAsync(admin, adminToken, raceYear);
            var raceBatch = await ReadBatchAsync(admin, raceYear);
            var raceForm = await GetHtmlAsync(teacher, "/topics/new");
            var raceBatchOption = TopicHttpTests.OptionId(raceForm, $"{raceYear}–{raceYear + 1} 学年");
            var raceTitle = $"{marker}-race-{raceYear}";
            var deleteTask = PostAsync(admin, $"/batches/{raceBatchId}/delete",
                new() { ["Version"] = raceBatch.Version, ["Confirmed"] = "true" }, adminToken);
            var publishTask = PostAsync(teacher, "/topics", new()
            {
                ["BatchId"] = raceBatchOption, ["Title"] = raceTitle, ["Summary"] = "并发简介",
                ["Requirements"] = "并发要求", ["Quota"] = "1", ["MajorIds"] = softwareMajor
            }, teacherToken);
            await Task.WhenAll(deleteTask, publishTask);
            using var deleteResponse = await deleteTask;
            using var publishResponse = await publishTask;
            if (deleteResponse.StatusCode == HttpStatusCode.SeeOther)
            {
                var publishBody = await HtmlAsync(publishResponse);
                Require(publishResponse.StatusCode == HttpStatusCode.BadRequest && publishBody.Contains("批次不存在"),
                    $"删除先完成时并发发布应安全拒绝，实际 {(int)publishResponse.StatusCode}。");
                Require((await GetHtmlAsync(admin, $"/batches?year={raceYear}&pageSize=10"))
                    .Contains("没有符合条件的记录"), "并发删除成功后批次不应存在。");
            }
            else if (publishResponse.StatusCode == HttpStatusCode.SeeOther)
            {
                var deleteBody = await HtmlAsync(deleteResponse);
                Require(deleteResponse.StatusCode == HttpStatusCode.Conflict && deleteBody.Contains("课题或报名"),
                    $"发布先完成时并发删除应安全拒绝，实际 {(int)deleteResponse.StatusCode}。");
                Require((await ReadBatchAsync(admin, raceYear)).Id == raceBatchId,
                    "并发发布成功后批次必须保留。");
                Require(publishResponse.Headers.Location?.OriginalString?.StartsWith("/topics/") == true,
                    "并发发布成功应跳转课题确认页。");
            }
            else
            {
                throw new InvalidOperationException(
                    $"并发结果异常：删除 {(int)deleteResponse.StatusCode}，发布 {(int)publishResponse.StatusCode}。");
            }
        }
        Console.WriteLine($"PASS #39 {marker} 并发删除批次与新增课题恰一成功，另一方安全拒绝且无孤儿课题");
    }

    private static async Task<HttpClient> LoginAsync(Uri address, string login, string password)
    {
        var client = Create(address);
        using var response = await SignInAsync(client, login, password);
        if (response.StatusCode == HttpStatusCode.SeeOther
            && response.Headers.Location?.OriginalString == "/workspace")
            return client;
        client.Dispose();
        throw new InvalidOperationException($"{login} 登录失败，HTTP {(int)response.StatusCode}。");
    }

    private static async Task<string> TokenForAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/workspace");
        response.EnsureSuccessStatusCode();
        return await AuthHttpClient.TokenAsync(response);
    }

    private static async Task<string> GetHtmlAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        var html = await HtmlAsync(response);
        Require(response.IsSuccessStatusCode, $"GET {path} 应成功，实际 {(int)response.StatusCode}。");
        return html;
    }

    private static async Task<int[]> UnusedYearsAsync(HttpClient admin, int count)
    {
        var years = new List<int>();
        for (var year = 2699; year >= 2600 && years.Count < count; year--)
        {
            var html = await GetHtmlAsync(admin, $"/batches?year={year}&pageSize=10");
            if (html.Contains("没有符合条件的记录")) years.Add(year);
        }
        Require(years.Count == count, "2600–2699 验收学年不足，请清理历史测试批次。");
        return years.ToArray();
    }

    private static Dictionary<string, string> BatchFields(int year, int wishLimit, string? version = null)
    {
        var fields = new Dictionary<string, string>
        {
            ["SchoolYear"] = year.ToString(CultureInfo.InvariantCulture),
            ["WishLimit"] = wishLimit.ToString(CultureInfo.InvariantCulture),
            ["RegStart"] = "2000-01-02T08:30", ["RegEnd"] = "2099-01-02T08:30",
            ["ReviewStart"] = "2099-01-02T08:30", ["ReviewEnd"] = "2099-01-03T08:30"
        };
        if (version is not null) fields["Version"] = version;
        return fields;
    }

    private static async Task<long> CreateBatchAsync(HttpClient admin, string token, int year)
    {
        using var response = await PostAsync(admin, "/batches", BatchFields(year, 3), token);
        Require(response.StatusCode == HttpStatusCode.SeeOther,
            $"创建批次 {year} 应返回 303，实际 {(int)response.StatusCode}。");
        return (await ReadBatchAsync(admin, year)).Id;
    }

    private static async Task<(long Id, string Version, string Html)> ReadBatchAsync(HttpClient admin, int year)
    {
        var html = await GetHtmlAsync(admin, $"/batches?year={year}&pageSize=10");
        var id = Regex.Match(html, "href=\"/batches/([0-9]+)/edit\"");
        var version = Regex.Match(html, "name=\"Version\"[^>]*value=\"([0-9A-F]{16})\"");
        Require(id.Success && version.Success, $"批次 {year} 缺少编号或版本。");
        return (long.Parse(id.Groups[1].Value, CultureInfo.InvariantCulture), version.Groups[1].Value, html);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path,
        Dictionary<string, string> fields, string? token = null)
    {
        var values = new Dictionary<string, string>(fields);
        if (token is not null) values["__RequestVerificationToken"] = token;
        using var content = new FormUrlEncodedContent(values);
        return await client.PostAsync(path, content);
    }

    private sealed class FakeAccounts : IAccountAuthStore
    {
        private readonly Account[] accounts = [new(1, "admin"), new(2, "student")];
        public string Password { get; } = Guid.NewGuid().ToString("N");

        public Task<LoginAccount?> FindLoginAsync(string login, CancellationToken token)
        {
            var account = accounts.SingleOrDefault(item => item.Login == login);
            return Task.FromResult(account is null ? null :
                new LoginAccount(account, AccountPasswords.Hash(account, Password), true, false, 1));
        }

        public Task<AccountSession?> ReadSessionAsync(SessionKey key, CancellationToken token)
        {
            HashSet<string>? permissions = key switch
            {
                (1, 1) => ["account.self", "batch.manage"],
                (2, 1) => ["account.self", "application.mine"],
                _ => null
            };
            return Task.FromResult(permissions is null ? null :
                new AccountSession(accounts[key.UserId - 1].Login, false, permissions));
        }

        public Task RevokeSessionsAsync(SessionKey key, CancellationToken token) => throw new NotSupportedException();
        public Task<LoginAccount?> GetOwnPasswordAsync(SessionKey key, CancellationToken token) => throw new NotSupportedException();
        public Task<bool> ChangeOwnPasswordAsync(SessionKey key, string passwordHash, CancellationToken token) => throw new NotSupportedException();
    }

    private sealed class FakeBatches : IBatchStore
    {
        public List<Batch> Items { get; } =
        [
            Create(10, 2610, false, 0),
            Create(11, 2611, true, 32)
        ];

        public BatchFailure? NextFailure { get; set; }
        public int DeleteCalls { get; private set; }

        public Task<BatchPage> ReadAsync(SessionKey actor, long? id, short? schoolYear, long offset, int pageSize,
            CancellationToken cancellationToken)
        {
            var rows = Items.Where(batch => (id is null || batch.Id == id)
                && (schoolYear is null || batch.Settings.SchoolYear == schoolYear)).ToList();
            var page = rows.Skip(checked((int)offset)).Take(pageSize).ToList();
            return Task.FromResult(new BatchPage(rows.Count, page));
        }

        public Task<int> SaveAsync(SessionKey actor, long? id, byte[]? version, BatchSettings settings,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetRegistrationAsync(SessionKey actor, long id, byte[] version, bool open,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task DeleteAsync(SessionKey actor, long id, byte[] version, CancellationToken cancellationToken)
        {
            DeleteCalls++;
            if (NextFailure is { } failure) throw new BatchException(failure);
            if (Items.RemoveAll(batch => batch.Id == id && batch.Version.SequenceEqual(version)) == 0)
                throw new BatchException(BatchFailure.Missing);
            return Task.CompletedTask;
        }

        private static Batch Create(long id, short year, bool open, int seed)
        {
            var settings = new BatchSettings(year, new(2020, 1, 1), new(2099, 1, 1),
                new(2020, 1, 1), new(2099, 1, 1), 3, false);
            var version = Enumerable.Range(1, 8).Select(index => (byte)(seed + index)).ToArray();
            return new Batch(id, settings, open, version,
                open ? BatchWindowState.Active : BatchWindowState.Closed, BatchWindowState.Active);
        }
    }
}
