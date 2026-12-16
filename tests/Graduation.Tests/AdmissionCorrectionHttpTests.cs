using System.Net;
using System.Text.RegularExpressions;
using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Domain;
using Graduation.Infrastructure.Applications;
using Graduation.Infrastructure.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using static AuthHttpClient;
using WebProgram = Graduation.Web.Program;

internal static class AdmissionCorrectionHttpTests
{
    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var page = await client.GetAsync("/admissions");
        Require(page.StatusCode == HttpStatusCode.Redirect && page.Headers.Location?.AbsolutePath == "/login",
            $"匿名查看录取更正应跳转登录，实际 {(int)page.StatusCode}。");
        using var post = await client.PostAsync("/admissions/1/correct", null);
        Require(post.StatusCode == HttpStatusCode.Unauthorized,
            $"匿名提交录取更正应返回 401，实际 {(int)post.StatusCode}。");
        Console.WriteLine("PASS #43 匿名查看录取更正跳转登录，提交更正返回 401");
    }

    public static async Task OfflineAsync(WebApplicationBuilder builder)
    {
        builder.Configuration["ConnectionStrings:Graduation"] = null;
        var accounts = new CorrectionAccounts();
        var store = new CorrectionStore();
        builder.Host.ConfigureContainer<IServiceCollection>((_, services) => services
            .AddSingleton<IAccountAuthStore>(accounts).AddSingleton<IApplicationStore>(store));
        await using var app = WebProgram.Build(builder);
        app.Urls.Add("https://127.0.0.1:0");
        await app.StartAsync();
        var address = new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri;

        using var admin = Create(address);
        using var student = Create(address);
        using var teacher = Create(address);
        using var adminLogin = await SignInAsync(admin, "admin", accounts.Password);
        using var studentLogin = await SignInAsync(student, "student", accounts.Password);
        using var teacherLogin = await SignInAsync(teacher, "teacher", accounts.Password);
        Require(adminLogin.StatusCode == HttpStatusCode.SeeOther && studentLogin.StatusCode == HttpStatusCode.SeeOther
            && teacherLogin.StatusCode == HttpStatusCode.SeeOther, "离线账号登录失败。");

        Require((await DiscoveryHttpTests.ReadAsync(admin, "/workspace")).Contains("href=\"/admissions\""),
            "持有 admission.correct 的管理员缺少录取更正入口。");
        Require(!(await DiscoveryHttpTests.ReadAsync(student, "/workspace")).Contains("/admissions")
            && !(await DiscoveryHttpTests.ReadAsync(teacher, "/workspace")).Contains("/admissions"),
            "无 admission.correct 的账号不应看到录取更正入口。");
        using var studentPage = await student.GetAsync("/admissions");
        using var studentPost = await student.PostAsync("/admissions/42/correct", null);
        using var teacherPage = await teacher.GetAsync("/admissions");
        Require(studentPage.StatusCode == HttpStatusCode.Forbidden && studentPost.StatusCode == HttpStatusCode.Forbidden
            && teacherPage.StatusCode == HttpStatusCode.Forbidden,
            $"非授权账号应被拒绝，实际 {(int)studentPage.StatusCode}/{(int)studentPost.StatusCode}/{(int)teacherPage.StatusCode}。");
        Console.WriteLine("PASS #43 仅 admission.correct 显示录取更正入口，学生和教师直调 403");

        using var listResponse = await admin.GetAsync("/admissions?status=Current&q=43验收&pageSize=10");
        var list = await HtmlAsync(listResponse);
        Require(listResponse.StatusCode == HttpStatusCode.OK && list.Contains("当前有效录取")
            && list.Contains("43验收课题") && list.Contains("43学生") && list.Contains("43-001")
            && list.Contains("action=\"/admissions/42/correct") && list.Contains("更正理由")
            && list.Contains("确认更正") && list.Contains("原通过记录保留"),
            "管理员页应列出当前有效录取并提供确认后的更正表单。");
        Console.WriteLine("PASS #43 管理员可发现当前有效录取，页面显示更正理由、后果和二次确认");

        var token = await TokenAsync(listResponse);
        string[] invalidReasons = ["", " \t\u3000", new string('改', 501)];
        foreach (var reason in invalidReasons)
        {
            using var invalid = await PostCorrection(admin, 42, "000000000000002A", token, reason: reason);
            Require(invalid.StatusCode == HttpStatusCode.BadRequest, "空白或超长更正理由应返回 400。");
        }
        using var unconfirmed = await PostCorrection(admin, 42, "000000000000002A", token, confirmed: false);
        using var badVersion = await PostCorrection(admin, 42, "xyz", token);
        Require(unconfirmed.StatusCode == HttpStatusCode.BadRequest && badVersion.StatusCode == HttpStatusCode.BadRequest
            && store.CorrectionCalls == 0, "未确认或版本无效时不得调用更正。");
        Console.WriteLine("PASS #43 空白、超长、未确认和无效版本均 400，不写入更正");

        store.RemoveAfterCorrection = true;
        using var corrected = await PostCorrection(admin, 42, "000000000000002A", token, reason: "  异常更正  ");
        var location = corrected.Headers.Location?.OriginalString;
        Require(corrected.StatusCode == HttpStatusCode.SeeOther && location?.StartsWith("/admissions?") == true
            && location.Contains("status=Current") && location.Contains("q=43", StringComparison.OrdinalIgnoreCase)
            && location.Contains("pageSize=10", StringComparison.OrdinalIgnoreCase)
            && store.CorrectionCalls == 1 && store.LastActor == new SessionKey(1, 1)
            && store.LastApplicationId == 42 && store.LastConfirmed == true && store.LastReason == "异常更正"
            && store.LastVersion!.SequenceEqual(Convert.FromHexString("000000000000002A")),
            $"确认更正应 303 并只提交会话操作者和正确参数，实际 {(int)corrected.StatusCode}，位置 {location}。");
        using var after = await admin.GetAsync(location);
        Require((await HtmlAsync(after)).Contains("录取已更正") && !(await HtmlAsync(after)).Contains("43学生"),
            "更正成功后应提示结果，刷新列表不再把该记录列为当前有效录取。");
        Console.WriteLine("PASS #43 确认更正 303 保留筛选，只提交登录管理员、版本、确认和理由");

        store.NextFailure = ApplicationFailure.Changed;
        using var changed = await PostCorrection(admin, 42, "000000000000002A", token);
        Require(changed.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(changed)).Contains("已变化"),
            "重复或并发更正冲突应返回 409 并提示刷新。");
        store.NextFailure = ApplicationFailure.Unavailable;
        using var unavailable = await admin.GetAsync("/admissions");
        Require(unavailable.StatusCode == HttpStatusCode.ServiceUnavailable,
            $"数据库暂不可用应返回 503，实际 {(int)unavailable.StatusCode}。");
        store.NextFailure = null;
        accounts.Permissions[1].Remove("admission.correct");
        Require(!(await DiscoveryHttpTests.ReadAsync(admin, "/workspace")).Contains("/admissions")
            && (await admin.GetAsync("/admissions")).StatusCode == HttpStatusCode.Forbidden,
            "同一会话撤权后应立即隐藏入口并拒绝直调。");
        Console.WriteLine("PASS #43 冲突 409、服务不可用 503，撤权后隐藏入口并拒绝访问");

        var submittedAt = new DateTime(2026, 12, 15, 1, 0, 0);
        var correctedAt = new DateTime(2026, 12, 16, 3, 0, 0);
        store.Result = new MyResult("Corrected", null, null, null);
        store.Mine = new ApplicationList(new ApplicationFilter(), [], 1,
        [
            new MyApplication((short)2043, "43已更正课题", "原陈述", "Corrected", submittedAt,
                correctedAt, "管理员核实误录", 42, Convert.FromHexString("000000000000002A"), false)
        ]);
        var version = Convert.FromHexString("000000000000002B");
        store.Roster = new Roster(7, new ApplicationFilter(), "43教师名单", 2, 0, "Published", 2, 2,
        [
            new RosterRow(42, version, "43-001", "更正学生", "软件工程", "更正陈述", "Corrected",
                submittedAt, "43审核教师", new DateTime(2026, 12, 15, 2, 0, 0), null, null, null, null,
                null, null, null, true, false, "43信息管理员", correctedAt, "管理员核实误录"),
            new RosterRow(43, version, "43-002", "退出学生", "计算机科学与技术", "退出陈述", "Exited",
                submittedAt, "43审核教师", new DateTime(2026, 12, 15, 2, 0, 0), null, null, null, null,
                "43指导老师", new DateTime(2026, 12, 15, 5, 0, 0), "线下确认退出", false, false, null, null, null)
        ]);
        await ViewsDistinguishAsync(student, teacher);
    }

    public static async Task RunSqlAsync(string secretPath)
    {
        var config = GraduationSqlConnection.ForCourseDatabase(AuthSecrets.Read(secretPath).ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "仅限独立 Graduation_Test。");
        using (var database = new SqlConnection(config.ConnectionString))
        {
            await database.OpenAsync();
            await ExpectSqlAsync(database,
                "EXEC dbo.AdmissionCorrectionList -1,0", 51600);
            await ExpectSqlAsync(database,
                "EXEC dbo.CorrectAdmission -1,0,-1,0x0000000000000000,1,N'测试'", 51600);
        }
        Console.WriteLine("PASS #43 无效会话读取和更正均被数据库过程拒绝");

        var (host, address, password) = await TopicHttpTests.StartAsync(secretPath);
        await using var app = host;
        var accounts = new SqlAccountAuthStore(config.ConnectionString);
        var store = new SqlApplicationStore(config.ConnectionString);
        async Task<SessionKey> KeyAsync(string login)
        {
            var account = await accounts.FindLoginAsync(login, default)
                ?? throw new InvalidOperationException($"缺少夹具账号 {login}。");
            return new(account.Account.Id, account.SessionVersion);
        }
        var adminKey = await KeyAsync("fixture43-admin");
        var teacherKey = await KeyAsync("fixture43-teacher");

        async Task<HttpClient> LoginAsync(string login)
        {
            var client = Create(address);
            using var loginResponse = await SignInAsync(client, login, password);
            Require(loginResponse.StatusCode == HttpStatusCode.SeeOther,
                $"{login} 登录失败，HTTP {(int)loginResponse.StatusCode}。");
            return client;
        }
        using var admin = await LoginAsync("fixture43-admin");
        using var teacher = await LoginAsync("fixture43-teacher");
        using var student = await LoginAsync("fixture43-student");

        Require((await DiscoveryHttpTests.ReadAsync(admin, "/workspace")).Contains("href=\"/admissions\""),
            "管理员缺少录取更正入口。");
        Require(!(await DiscoveryHttpTests.ReadAsync(teacher, "/workspace")).Contains("/admissions")
            && !(await DiscoveryHttpTests.ReadAsync(student, "/workspace")).Contains("/admissions"),
            "教师或学生不应看到管理员录取更正入口。");
        using var teacherDenied = await teacher.GetAsync("/admissions");
        using var studentDenied = await student.GetAsync("/admissions");
        using var studentPostDenied = await student.PostAsync("/admissions/1/correct", null);
        Require(teacherDenied.StatusCode == HttpStatusCode.Forbidden
            && studentDenied.StatusCode == HttpStatusCode.Forbidden
            && studentPostDenied.StatusCode == HttpStatusCode.Forbidden,
            "无 admission.correct 的教师和学生必须返回 403。");

        var currentFilter = new AdmissionCorrectionFilter("Current", "fixture43", 1, 10);
        var before = await store.AdmissionCorrectionsAsync(adminKey, currentFilter, default);
        var target = before.Rows.SingleOrDefault(row => row.StudentNo == "fixture43-student"
            && row.State == "Approved")
            ?? throw new InvalidOperationException(
                "需要先部署 099 与新的 AdmissionCorrectionFixture.sql；该夹具仅执行一轮。");
        Require(before.Total == 1 && target.Reviewer == "更正指导教师"
            && target.ApprovedAt == new DateTime(2020, 2, 2),
            "当前有效录取应保留夹具中的原审核人与首次通过时间。");
        var adviseeFilter = new AdviseeFilter(Year: (short)2243, Q: "更正学生甲");
        var adviseesBefore = await store.AdviseesAsync(teacherKey, adviseeFilter, default);

        using var page = await admin.GetAsync("/admissions?status=Current&q=fixture43&pageSize=10");
        var pageHtml = await HtmlAsync(page);
        Require(page.StatusCode == HttpStatusCode.OK && pageHtml.Contains("更正验收甲")
            && pageHtml.Contains("更正学生甲") && pageHtml.Contains("fixture43-student")
            && pageHtml.Contains("更正理由") && pageHtml.Contains("确认更正")
            && pageHtml.Contains("原通过记录保留"), "真实管理员页缺少当前有效录取、理由或确认信息。");
        var token = await TokenAsync(page);
        var query = "status=Current&q=fixture43&pageSize=10";
        string version = Convert.ToHexString(target.Version);
        using var blank = await PostCorrection(admin, target.Id, version, token, " \t\u3000", query: query);
        using var unconfirmed = await PostCorrection(admin, target.Id, version, token, confirmed: false, query: query);
        using var tooLong = await PostCorrection(admin, target.Id, version, token, new string('改', 501), query: query);
        Require(blank.StatusCode == HttpStatusCode.BadRequest
            && unconfirmed.StatusCode == HttpStatusCode.BadRequest
            && tooLong.StatusCode == HttpStatusCode.BadRequest
            && (await store.AdmissionCorrectionsAsync(adminKey, currentFilter, default)).Rows.Single().Version
                .SequenceEqual(target.Version),
            "空白、超长或未确认的更正请求不得写入或推进版本。");
        Console.WriteLine("PASS #43 真实管理员可发现当前录取，非法更正 400 且记录版本不变");

        var responses = await Task.WhenAll(
            PostCorrection(admin, target.Id, version, token, "fixture43 异常更正", query: query),
            PostCorrection(admin, target.Id, version, token, "fixture43 异常更正", query: query));
        using var first = responses[0];
        using var second = responses[1];
        Require(responses.Select(r => (int)r.StatusCode).Order().SequenceEqual([303, 409]),
            $"并发更正必须恰一成功，实际 {(int)first.StatusCode}/{(int)second.StatusCode}。");
        var winner = responses.Single(r => r.StatusCode == HttpStatusCode.SeeOther);
        var conflict = responses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
        Require(winner.Headers.Location?.OriginalString.Contains("status=Current") == true
            && winner.Headers.Location?.OriginalString.Contains("fixture43") == true
            && (await HtmlAsync(conflict)).Contains("已变化"),
            "成功更正应保留筛选，冲突方应提示刷新。");

        var current = await store.AdmissionCorrectionsAsync(adminKey, currentFilter, default);
        var correctedFilter = new AdmissionCorrectionFilter("Corrected", "fixture43", 1, 10);
        var corrected = await store.AdmissionCorrectionsAsync(adminKey, correctedFilter, default);
        var recorded = corrected.Rows.Single();
        Require(current.Total == 0 && corrected.Total == 1 && recorded.Id == target.Id
            && recorded.State == "Corrected" && recorded.Reviewer == target.Reviewer
            && recorded.ReviewedAt == target.ReviewedAt && recorded.ApprovedAt == target.ApprovedAt
            && recorded.CorrectedBy == "更正管理员" && recorded.CorrectionReason == "fixture43 异常更正"
            && recorded.CorrectedAt >= target.ApprovedAt,
            "更正后应离开当前录取，同时保留原审核、首次通过和管理员更正记录。");
        var adviseesAfter = await store.AdviseesAsync(teacherKey, adviseeFilter, default);
        Require(adviseesBefore.Total == 1 && adviseesAfter.Total == 0,
            "已更正录取应同时离开教师当前指导学生名单。");

        using var repeat = await PostCorrection(admin, recorded.Id, Convert.ToHexString(recorded.Version), token,
            "重复更正", query: "status=Corrected&q=fixture43&pageSize=10");
        var afterRepeat = await store.AdmissionCorrectionsAsync(adminKey, correctedFilter, default);
        Require(repeat.StatusCode == HttpStatusCode.Conflict
            && afterRepeat.Total == 1 && afterRepeat.Rows.Single().CorrectedAt == recorded.CorrectedAt,
            "即使持最新版本，再次更正也必须 409 且不改变原更正记录。");
        Console.WriteLine("PASS #43 并发更正 303/409；原结果、首次通过及唯一更正记录保留，重复更正被拒");

        var topicUrl = await FindTopicAsync(teacher, "更正验收甲");
        var topicId = long.Parse(topicUrl.Split('/')[2]);
        var roster = await store.RosterAsync(teacherKey, topicId, new(Q: "fixture43"), default);
        var rosterCorrected = roster.Rows.Single(row => row.StudentNo == "fixture43-student");
        var pending = roster.Rows.Single(row => row.StudentNo == "fixture43-pending");
        Require(roster.Approved == 0 && rosterCorrected.State == "Corrected"
            && rosterCorrected.Reviewer == "更正指导教师" && rosterCorrected.ReviewedAt == target.ReviewedAt
            && rosterCorrected.CorrectionAdmin == "更正管理员"
            && rosterCorrected.CorrectionReason == "fixture43 异常更正"
            && pending.State == "Pending",
            "更正后本题只释放一个名额，原审核保留，其他待审不自动录取。");

        using var result = await student.GetAsync("/me/result");
        var resultHtml = await HtmlAsync(result);
        Require(resultHtml.Contains("已更正，管理员已撤销该异常录取")
            && resultHtml.Contains("当前没有归属课题") && !resultHtml.Contains("已退出，当前没有归属课题"),
            "真实学生毕设页必须把管理员更正与正常退出区分。");
        using var mine = await student.GetAsync("/me/applications?q=%E6%9B%B4%E6%AD%A3%E9%AA%8C%E6%94%B6");
        Require(mine.StatusCode == HttpStatusCode.OK,
            $"真实学生我的报名应返回 200，实际状态：{(int)mine.StatusCode} {mine.StatusCode}。");
        var mineHtml = await HtmlAsync(mine);
        Require(mineHtml.Contains(">已更正</span>") && mineHtml.Contains("fixture43 异常更正")
            && mineHtml.Contains("已被其他课题录取") && !mineHtml.Contains(">已退出</span>")
            && !mineHtml.Contains("/exit") && !mineHtml.Contains("撤回报名"),
            "学生历史应保留更正理由及原失效志愿，且没有自行退出入口。");

        using var rosterPage = await teacher.GetAsync(topicUrl + "/applications?q=fixture43&pageSize=10");
        var rosterHtml = await HtmlAsync(rosterPage);
        Require(rosterPage.StatusCode == HttpStatusCode.OK && rosterHtml.Contains("已通过 0 / 1"),
            "真实教师名单应显示释放后的名额。");
        var correctedBlock = ApplicationBlock(rosterHtml, "更正学生甲");
        var exitedBlock = ApplicationBlock(rosterHtml, "退出对照学生");
        Require(correctedBlock.Contains(">已更正</span>") && correctedBlock.Contains("更正记录")
            && correctedBlock.Contains("更正管理员") && correctedBlock.Contains("fixture43 异常更正")
            && !correctedBlock.Contains("退出记录") && !correctedBlock.Contains("/exit")
            && exitedBlock.Contains(">已退出</span>") && exitedBlock.Contains("退出记录")
            && exitedBlock.Contains("线下确认退出") && !exitedBlock.Contains("更正记录"),
            "真实教师名单必须区分管理员更正与正常退出。");

        var newTopicUrl = await FindTopicAsync(teacher, "更正验收新题");
        var studentDetails = await DiscoveryHttpTests.ReadAsync(student, newTopicUrl);
        Require(studentDetails.Contains("已有通过记录，不能再次报名") && !studentDetails.Contains("提交报名"),
            "曾通过但已更正的学生跨批次仍不得再报名。");
        using var workspace = await student.GetAsync("/workspace");
        var studentToken = await TokenAsync(workspace);
        using var crossBatch = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Statement"] = "更正后禁报", ["__RequestVerificationToken"] = studentToken
        });
        using var blocked = await student.PostAsync(newTopicUrl + "/applications", crossBatch);
        Require(blocked.StatusCode == HttpStatusCode.Conflict
            && (await HtmlAsync(blocked)).Contains("已有通过记录"),
            "已更正学生跨批次直接提交报名必须 409。");

        using var teacherWorkspace = await teacher.GetAsync("/workspace");
        var teacherToken = await TokenAsync(teacherWorkspace);
        using var approveForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Version"] = Convert.ToHexString(pending.Version),
            ["Confirmed"] = "true",
            ["__RequestVerificationToken"] = teacherToken
        });
        using var approved = await teacher.PostAsync(
            $"{topicUrl}/applications/{pending.Id}/approve?q=fixture43&pageSize=10", approveForm);
        var finalRoster = await store.RosterAsync(teacherKey, topicId, new(Q: "fixture43"), default);
        Require(approved.StatusCode == HttpStatusCode.SeeOther && finalRoster.Approved == 1
            && finalRoster.Rows.Single(row => row.StudentNo == "fixture43-pending").State == "Approved"
            && finalRoster.Rows.Single(row => row.StudentNo == "fixture43-student").State == "Corrected",
            "更正释放的名额应允许教师补录原待审学生，且已更正历史保持已更正。");
        Console.WriteLine("PASS #43 学生与教师页面区分更正/退出；R5 跨批次禁报、R7 仅释放一次并可补录");
    }

    private static async Task ViewsDistinguishAsync(HttpClient student, HttpClient teacher)
    {
        using var result = await student.GetAsync("/me/result");
        var resultHtml = await HtmlAsync(result);
        Require(result.StatusCode == HttpStatusCode.OK && resultHtml.Contains("已更正，管理员已撤销该异常录取")
            && resultHtml.Contains("当前没有归属课题") && !resultHtml.Contains("已退出，当前没有归属课题")
            && !resultHtml.Contains("尚未匹配"), "学生毕设页必须把已更正与已退出、未匹配区分展示。");

        using var mine = await student.GetAsync("/me/applications");
        var mineHtml = await HtmlAsync(mine);
        Require(mine.StatusCode == HttpStatusCode.OK && mineHtml.Contains(">已更正</span>")
            && mineHtml.Contains("管理员核实误录") && mineHtml.Contains("处理原因")
            && !mineHtml.Contains(">已退出</span>") && !mineHtml.Contains("/exit")
            && !mineHtml.Contains("撤回报名"), "我的报名应显示已更正、时间和理由，不提供学生退出或撤回入口。");

        using var roster = await teacher.GetAsync("/topics/7/applications");
        var rosterHtml = await HtmlAsync(roster);
        Require(roster.StatusCode == HttpStatusCode.OK,
            "教师名单缺少更正与退出两条对照记录。");
        var corrected = ApplicationBlock(rosterHtml, "更正学生");
        var exited = ApplicationBlock(rosterHtml, "退出学生");
        Require(corrected.Contains(">已更正</span>") && corrected.Contains("更正记录")
            && corrected.Contains("43信息管理员") && corrected.Contains("管理员核实误录")
            && !corrected.Contains("退出记录") && !corrected.Contains("/exit"),
            "教师名单应明确标注管理员更正且不能当作正常退出或再次办理退出。");
        Require(exited.Contains(">已退出</span>") && exited.Contains("退出记录")
            && exited.Contains("43指导老师") && exited.Contains("线下确认退出")
            && !exited.Contains("更正记录"), "正常退出仍应显示教师办理记录并与更正区分。");
        Console.WriteLine("PASS #43 学生毕设/我的报名与教师名单区分已更正和已退出，保留原审核与理由");
    }

    private static async Task<HttpResponseMessage> PostCorrection(HttpClient client, long id, string version,
        string token, string reason = "异常更正", bool confirmed = true,
        string query = "status=Current&q=43验收&pageSize=10")
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Version"] = version, ["Confirmed"] = confirmed.ToString(), ["Reason"] = reason,
            ["__RequestVerificationToken"] = token, ["ApplicationId"] = "-1", ["State"] = "Exited",
            ["CorrectedBy"] = "-1", ["TopicId"] = "-1"
        });
        return await client.PostAsync($"/admissions/{id}/correct?{query}", form);
    }

    private static string ApplicationBlock(string html, string studentName)
    {
        var marker = html.IndexOf(studentName, StringComparison.Ordinal);
        Require(marker >= 0, $"名单缺少学生 {studentName}。");
        var start = html.LastIndexOf("<article", marker, StringComparison.Ordinal);
        var end = html.IndexOf("</article>", marker, StringComparison.Ordinal);
        Require(start >= 0 && end > marker, $"学生 {studentName} 的记录结构不完整。");
        return html[start..end];
    }

    private static async Task<string> FindTopicAsync(HttpClient teacher, string title)
    {
        var list = await DiscoveryHttpTests.ReadAsync(teacher, "/topics?q=" + Uri.EscapeDataString(title));
        var match = Regex.Match(list, $@"<td>{Regex.Escape(title)}</td>.*?href=""(/topics/[0-9]+)(?:\?[^""]*)?""",
            RegexOptions.Singleline);
        Require(match.Success, $"未找到验收课题 {title}。");
        return match.Groups[1].Value;
    }

    private static async Task ExpectSqlAsync(SqlConnection database, string sql, int number)
    {
        using var command = new SqlCommand(sql, database);
        try
        {
            await command.ExecuteNonQueryAsync();
        }
        catch (SqlException error) when (error.Number == number)
        {
            return;
        }
        throw new InvalidOperationException($"SQL 应返回 {number}。");
    }

    internal sealed class CorrectionAccounts : IAccountAuthStore
    {
        private readonly Account[] accounts = [new(1, "admin"), new(2, "student"), new(3, "teacher")];
        public string Password { get; } = Guid.NewGuid().ToString("N");
        public Dictionary<long, HashSet<string>> Permissions { get; } = new()
        {
            [1] = ["account.self", "batch.manage", "admission.correct"],
            [2] = ["account.self", "application.mine", "result.mine"],
            [3] = ["account.self", "topic.participating", "roster.read"]
        };

        public Task<LoginAccount?> FindLoginAsync(string login, CancellationToken token)
        {
            var account = accounts.SingleOrDefault(a => a.Login == login);
            return Task.FromResult(account is null ? null :
                new LoginAccount(account, AccountPasswords.Hash(account, Password), true, false, 1));
        }

        public Task<AccountSession?> ReadSessionAsync(SessionKey key, CancellationToken token)
        {
            if (key.Version != 1 || key.UserId is < 1 or > 3) return Task.FromResult<AccountSession?>(null);
            return Task.FromResult<AccountSession?>(new(accounts[key.UserId - 1].Login, false, Permissions[key.UserId]));
        }

        public Task RevokeSessionsAsync(SessionKey key, CancellationToken token) => throw new NotSupportedException();
        public Task<LoginAccount?> GetOwnPasswordAsync(SessionKey key, CancellationToken token) => throw new NotSupportedException();
        public Task<bool> ChangeOwnPasswordAsync(SessionKey key, string hash, CancellationToken token) => throw new NotSupportedException();
    }

    internal sealed class CorrectionStore : IApplicationStore
    {
        public int CorrectionCalls { get; private set; }
        public SessionKey? LastActor { get; private set; }
        public long LastApplicationId { get; private set; }
        public byte[]? LastVersion { get; private set; }
        public bool? LastConfirmed { get; private set; }
        public string? LastReason { get; private set; }
        public bool RemoveAfterCorrection { get; set; }
        public ApplicationFailure? NextFailure { get; set; }
        public MyResult? Result { get; set; }
        public ApplicationList? Mine { get; set; }
        public Roster? Roster { get; set; }

        public Task<AdmissionCorrectionList> AdmissionCorrectionsAsync(SessionKey actor, AdmissionCorrectionFilter filter,
            CancellationToken token)
        {
            if (NextFailure is { } failure) throw new RegistrationException(failure);
            var rows = new List<AdmissionCorrectionRow>
            {
                new(42, Convert.FromHexString("000000000000002A"), "Approved", (short)2043, "43验收课题",
                    "43-001", "43学生", "软件工程", "43审核教师", new DateTime(2026, 12, 15, 2, 0, 0),
                    new DateTime(2026, 12, 15, 2, 0, 0), null, null, null)
            };
            if (RemoveAfterCorrection && CorrectionCalls > 0) rows.Clear();
            return Task.FromResult(new AdmissionCorrectionList(filter, rows.Count, rows));
        }

        public Task CorrectAdmissionAsync(SessionKey actor, long applicationId, byte[] version, bool confirmed,
            string reason, CancellationToken token)
        {
            if (NextFailure is { } failure) throw new RegistrationException(failure);
            CorrectionCalls++;
            LastActor = actor;
            LastApplicationId = applicationId;
            LastVersion = version;
            LastConfirmed = confirmed;
            LastReason = reason;
            return Task.CompletedTask;
        }

        public Task RecordExitAsync(SessionKey actor, long topicId, long applicationId, byte[] version, bool confirmed,
            string reason, CancellationToken token) => throw new NotSupportedException();
        public Task ApproveAsync(SessionKey actor, long topicId, long applicationId, byte[] version, CancellationToken token) =>
            throw new NotSupportedException();
        public Task RejectAsync(SessionKey actor, long topicId, long applicationId, byte[] version, string? reason,
            CancellationToken token) => throw new NotSupportedException();
        public Task<Roster> RosterAsync(SessionKey actor, long topicId, ApplicationFilter filter, CancellationToken token) =>
            Roster is { } roster ? Task.FromResult(roster) : throw new NotSupportedException();
        public Task SubmitAsync(SessionKey actor, long topicId, string statement, Guid? pdfKey, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<Guid?> EditStatementAsync(SessionKey actor, long applicationId, byte[] version, string statement,
            Guid? pdfKey, CancellationToken token) => throw new NotSupportedException();
        public Task<Guid?> PdfKeyAsync(SessionKey actor, long applicationId, CancellationToken token) =>
            throw new NotSupportedException();
        public Task WithdrawAsync(SessionKey actor, long applicationId, byte[] version, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<MyResult?> ResultAsync(SessionKey actor, CancellationToken token) => Task.FromResult(Result);
        public Task<AdviseeList> AdviseesAsync(SessionKey actor, AdviseeFilter filter, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ExitHistory> ExitHistoryAsync(SessionKey actor, ExitHistoryFilter filter, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ApplicationList> MineAsync(SessionKey actor, ApplicationFilter filter, CancellationToken token) =>
            Mine is { } mine ? Task.FromResult(mine with { Filter = filter }) : throw new NotSupportedException();
    }
}
