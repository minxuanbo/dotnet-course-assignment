using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Domain;
using Graduation.Infrastructure.Applications;
using Graduation.Infrastructure.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static AuthHttpClient;
using WebProgram = Graduation.Web.Program;

internal static class ExitHistoryHttpTests
{
    public static async Task RunOfflineAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name,
            EnvironmentName = "Production"
        });
        builder.Logging.ClearProviders();
        builder.Configuration["ConnectionStrings:Graduation"] = null;
        var accounts = new HistoryAccounts();
        var store = new HistoryStore();
        builder.Host.ConfigureContainer<IServiceCollection>((_, services) =>
        {
            services.AddSingleton<IAccountAuthStore>(accounts);
            services.AddSingleton<IApplicationStore>(store);
        });

        await using var app = WebProgram.Build(builder);
        app.Urls.Add("https://127.0.0.1:0");
        await app.StartAsync();
        var address = new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri;

        using var anonymous = Create(address);
        using var login = await anonymous.GetAsync("/exit-history");
        Require(login.StatusCode == HttpStatusCode.Redirect && login.Headers.Location?.AbsolutePath == "/login",
            $"匿名访问退出记录应跳转登录，实际 {(int)login.StatusCode}。");

        using var reader = await SignInAsync(address, "reader", accounts.Password);
        using var workspace = await reader.GetAsync("/workspace");
        Require((await HtmlAsync(workspace)).Contains("href=\"/exit-history\""),
            "持有 exit.read 的账号应在主导航看到退出记录入口。");
        using var page = await reader.GetAsync("/exit-history");
        Require(page.StatusCode == HttpStatusCode.OK && page.Headers.CacheControl?.NoStore == true,
            $"持查询权账号应可打开禁止缓存的退出记录，实际 {(int)page.StatusCode}。");
        var rawPage = await page.Content.ReadAsStringAsync();
        var firstPage = WebUtility.HtmlDecode(rawPage);
        foreach (var heading in new[] { "学生", "课题", "办理人", "退出时间（北京时间）", "退出理由", "原通过时间（北京时间）" })
            Require(firstPage.Contains(heading), $"退出记录缺少列 {heading}。");
        foreach (var value in new[]
        {
            "学生甲", "S45-01", "校园能耗可视化", "陈岚", "T45-A", "2026-12-16 18:30",
            "用户提交的 <退出理由>", "2026-12-15 10:00", "共 25 条", "第 1 页"
        }) Require(firstPage.Contains(value), $"退出记录未显示 {value}。");
        Require(rawPage.Contains("&lt;") && rawPage.Contains("&gt;") && !rawPage.Contains("<退出理由>"),
            "退出理由必须按文本编码，不能作为 HTML 输出。");
        var section = Regex.Match(rawPage, @"<section\b[^>]*exit-history[^>]*>[\s\S]*?</section>").Value;
        Require(section.Length > 0 && !section.Contains("办理退出")
            && !Regex.IsMatch(section, @"<form[^>]+action=""[^""]*exit""")
            && !Regex.IsMatch(section, @"<form[^>]+method=""post""", RegexOptions.IgnoreCase),
            "退出记录页只能查询，不能提供办理退出入口。");
        using var historyPost = await reader.PostAsync("/exit-history", null);
        Require(historyPost.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.BadRequest,
            $"退出记录页不应接受写请求，实际 {(int)historyPost.StatusCode}。");
        using var record = await reader.PostAsync("/topics/1/applications/1/exit", null);
        Require(record.StatusCode == HttpStatusCode.Forbidden, "只有退出查询权不能办理退出。");
        Console.WriteLine("PASS #45 退出记录显示所需列、安全编码且只读，查询权不产生办理权");

        using var recorder = await SignInAsync(address, "recorder", accounts.Password);
        using var recorderWorkspace = await recorder.GetAsync("/workspace");
        Require(!(await HtmlAsync(recorderWorkspace)).Contains("href=\"/exit-history\""),
            "只有 exit.record 的教师不应看到全局退出记录入口。");
        using var recorderPage = await recorder.GetAsync("/exit-history");
        Require(recorderPage.StatusCode == HttpStatusCode.Forbidden, "只有办理权的教师不能查看全局退出记录。");
        using var student = await SignInAsync(address, "student", accounts.Password);
        using var studentWorkspace = await student.GetAsync("/workspace");
        Require(!(await HtmlAsync(studentWorkspace)).Contains("href=\"/exit-history\""),
            "学生不应看到全局退出记录入口。");
        using var studentPage = await student.GetAsync("/exit-history");
        Require(studentPage.StatusCode == HttpStatusCode.Forbidden, "学生不能查看全局退出记录。");
        Console.WriteLine("PASS #45 菜单按 exit.read 显示，教师与学生均被拒绝访问全局退出记录");

        using var filtered = await reader.GetAsync(
            "/exit-history?topic=%20能耗%20&handler=T45-A&from=2026-12-16T18%3A00&to=2026-12-16T18%3A30");
        var filteredHtml = await HtmlAsync(filtered);
        Require(filtered.StatusCode == HttpStatusCode.OK && store.LastFilter == new ExitHistoryFilter(
                "能耗", "T45-A", new DateTime(2026, 12, 16, 18, 0, 0), new DateTime(2026, 12, 16, 18, 30, 0)),
            "课题、办理人和北京时间范围应原样传给查询。");
        Require(filteredHtml.Contains("学生甲") && filteredHtml.Contains("共 1 条")
            && !filteredHtml.Contains("另一个课题") && !filteredHtml.Contains("分页课题"),
            "组合筛选应只返回匹配的退出记录。");

        using var paged = await reader.GetAsync(
            "/exit-history?topic=%E5%88%86%E9%A1%B5&handler=T45-P&from=2026-11-30T00%3A00&to=2026-12-01T12%3A00&pageSize=10");
        var pagedHtml = await HtmlAsync(paged);
        var next = Regex.Match(pagedHtml, """href="([^"]+)">下一页</a>""");
        Require(paged.StatusCode == HttpStatusCode.OK && pagedHtml.Contains("共 23 条") && next.Success
            && pagedHtml.Contains("学生25") && !pagedHtml.Contains("学生甲"), "筛选后第一页应显示总数和下一页。");
        var nextUrl = WebUtility.HtmlDecode(next.Groups[1].Value);
        Require(nextUrl.Contains("topic=%E5%88%86%E9%A1%B5", StringComparison.OrdinalIgnoreCase)
            && nextUrl.Contains("handler=T45-P") && nextUrl.Contains("from=2026-11-30T00%3A00", StringComparison.OrdinalIgnoreCase)
            && nextUrl.Contains("to=2026-12-01T12%3A00", StringComparison.OrdinalIgnoreCase)
            && nextUrl.Contains("pageSize=10"), $"分页链接未保留筛选条件：{nextUrl}");
        using var second = await reader.GetAsync(nextUrl);
        var secondHtml = await HtmlAsync(second);
        Require(second.StatusCode == HttpStatusCode.OK && secondHtml.Contains("上一页")
            && secondHtml.Contains("第 2 页") && secondHtml.Contains("学生15") && !secondHtml.Contains("学生25"),
            "下一页应沿用筛选并显示后续记录。");
        Require(store.LastFilter is { Page: 2, PageSize: 10, Topic: "分页", Handler: "T45-P" },
            "翻页后查询条件应保持不变。");
        Console.WriteLine("PASS #45 按课题、办理人、北京时间组合筛选；分页总数、翻页条件及顺序正确");

        store.Empty = true;
        using var empty = await reader.GetAsync("/exit-history");
        var emptyHtml = await HtmlAsync(empty);
        Require(emptyHtml.Contains("暂无退出记录") && emptyHtml.Contains("共 0 条"), "全局空态应明确提示暂无退出记录。");
        store.Empty = false;
        using var noMatch = await reader.GetAsync("/exit-history?topic=%E4%B8%8D%E5%AD%98%E5%9C%A8");
        var noMatchHtml = await HtmlAsync(noMatch);
        Require(noMatchHtml.Contains("没有符合条件的记录") && noMatchHtml.Contains("清空筛选")
            && noMatchHtml.Contains("共 0 条"), "筛选空态应提示无匹配并允许清空筛选。");

        foreach (var query in new[] { "page=0", "pageSize=15", "from=2026-12-17T10%3A00&to=2026-12-16T10%3A00", "from=bad" })
        {
            using var invalid = await reader.GetAsync("/exit-history?" + query);
            Require(invalid.StatusCode == HttpStatusCode.BadRequest, $"无效查询 {query} 应返回 400。");
        }
        using var tooLongTopic = await reader.GetAsync("/exit-history?topic=" + new string('题', 121));
        using var tooLongHandler = await reader.GetAsync("/exit-history?handler=" + new string('人', 81));
        using var early = await reader.GetAsync("/exit-history?from=0001-01-01T07%3A59");
        Require(new[] { tooLongTopic, tooLongHandler, early }.All(x => x.StatusCode == HttpStatusCode.BadRequest),
            "超长筛选词和超出北京时间下限的查询应返回 400。");
        foreach (var (failure, expected) in new[]
        {
            (ApplicationFailure.Forbidden, HttpStatusCode.Forbidden),
            (ApplicationFailure.Invalid, HttpStatusCode.BadRequest),
            (ApplicationFailure.Unavailable, HttpStatusCode.ServiceUnavailable)
        })
        {
            store.Failure = failure;
            using var failed = await reader.GetAsync("/exit-history");
            Require(failed.StatusCode == expected, $"存储层 {failure} 应映射为 {(int)expected}，实际 {(int)failed.StatusCode}。");
        }
        store.Failure = null;
        Console.WriteLine("PASS #45 全局空态、筛选空态及无效分页/时间参数 400");
    }

    public static async Task RunSqlAsync(string path)
    {
        var secrets = AuthSecrets.Read(path);
        var connection = GraduationSqlConnection.ForCourseDatabase(secrets.ConnectionString).ConnectionString;
        var (host, address, _) = await TopicHttpTests.StartAsync(path);
        await using var app = host;

        async Task<HttpClient> Login(string login)
        {
            var client = Create(address);
            using var response = await AuthHttpClient.SignInAsync(client, login, secrets.Passwords[login]);
            Require(response.StatusCode == HttpStatusCode.SeeOther
                && response.Headers.Location?.OriginalString == "/workspace",
                $"{login} 登录应到达工作区，实际 {(int)response.StatusCode}。");
            return client;
        }

        using var admin = await Login("admin");
        using var teacher = await Login("T01");
        using var student = await Login("S01");
        using var adminWorkspace = await admin.GetAsync("/workspace");
        using var teacherWorkspace = await teacher.GetAsync("/workspace");
        using var studentWorkspace = await student.GetAsync("/workspace");
        Require((await HtmlAsync(adminWorkspace)).Contains("href=\"/exit-history\""),
            "管理员应看到退出记录入口。");
        Require(!(await HtmlAsync(teacherWorkspace)).Contains("href=\"/exit-history\"")
            && !(await HtmlAsync(studentWorkspace)).Contains("href=\"/exit-history\""),
            "教师和学生不应看到退出记录入口。");
        using var teacherDenied = await teacher.GetAsync("/exit-history");
        using var studentDenied = await student.GetAsync("/exit-history");
        Require(teacherDenied.StatusCode == HttpStatusCode.Forbidden && studentDenied.StatusCode == HttpStatusCode.Forbidden,
            "教师和学生访问退出记录应返回 403。");

        async Task<HashSet<string>> GrantedAsync(string roleName)
        {
            var role = await RoleHttpTests.FindRoleAsync(admin, roleName);
            using var response = await admin.GetAsync(role + "/permissions");
            Require(response.StatusCode == HttpStatusCode.OK, $"读取 {roleName} 权限应返回 200。");
            var html = await response.Content.ReadAsStringAsync();
            return Regex.Matches(html, """<input[^>]+name="Permissions"[^>]+value="([^"]+)"[^>]+checked[^>]*>""")
                .Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        }

        var adminGrants = await GrantedAsync("管理员");
        var teacherGrants = await GrantedAsync("教师");
        var studentGrants = await GrantedAsync("学生");
        Require(adminGrants.Contains("exit.read") && !adminGrants.Contains("exit.record")
            && teacherGrants.Contains("exit.record") && !teacherGrants.Contains("exit.read")
            && !studentGrants.Contains("exit.read") && !studentGrants.Contains("exit.record"),
            "exit.read 应仅初始授予管理员，教师办理权 exit.record 保持不变。");
        Console.WriteLine("PASS #45 TEST 仅管理员获 exit.read，教师保留 exit.record 且无查询权");

        var auth = new SqlAccountAuthStore(connection);
        var store = new SqlApplicationStore(connection);
        async Task<SessionKey> ActorAsync(string login)
        {
            var account = (await auth.FindLoginAsync(login, default))
                ?? throw new InvalidOperationException($"找不到 {login}。");
            return new(account.Account.Id, account.SessionVersion);
        }

        var adminActor = await ActorAsync("admin");
        foreach (var login in new[] { "T01", "S01" })
        {
            var actor = await ActorAsync(login);
            try
            {
                await store.ExitHistoryAsync(actor, new(), default);
                throw new InvalidOperationException($"{login} 不应能调用退出记录过程。");
            }
            catch (RegistrationException error) when (error.Failure == ApplicationFailure.Forbidden) { }
        }
        try
        {
            await store.ExitHistoryAsync(new SessionKey(-1, 0), new(), default);
            throw new InvalidOperationException("无效会话不应能调用退出记录过程。");
        }
        catch (RegistrationException error) when (error.Failure == ApplicationFailure.Forbidden) { }

        foreach (var invalid in new[]
        {
            new ExitHistoryFilter(Page: 0, PageSize: 10),
            new ExitHistoryFilter(PageSize: 15),
            new ExitHistoryFilter(From: new DateTime(2026, 12, 17, 10, 0, 0),
                To: new DateTime(2026, 12, 16, 10, 0, 0))
        })
        {
            try
            {
                await store.ExitHistoryAsync(adminActor, invalid, default);
                throw new InvalidOperationException("无效退出记录查询应被过程拒绝。");
            }
            catch (RegistrationException error) when (error.Failure == ApplicationFailure.Invalid) { }
        }
        Console.WriteLine("PASS #45 TEST 过程拒绝教师、学生、无效会话及非法分页/时间范围");

        var latest = await store.ExitHistoryAsync(adminActor, new(PageSize: 10), default);
        Require(latest.Total > 0 && latest.Rows.Count > 0 && latest.Total >= latest.Rows.Count && latest.Rows.Count <= 10,
            "Graduation_Test 需要至少一条可读的已退出记录后才能验证筛选。");
        var header = latest.Rows[0];
        Require(!string.IsNullOrWhiteSpace(header.StudentNo) && !string.IsNullOrWhiteSpace(header.StudentName)
            && !string.IsNullOrWhiteSpace(header.TopicTitle) && !string.IsNullOrWhiteSpace(header.HandlerName)
            && !string.IsNullOrWhiteSpace(header.HandlerNo) && !string.IsNullOrWhiteSpace(header.Reason)
            && header.ExitedAt >= header.ApprovedAt,
            "退出记录应返回完整的办理字段且退出时间不早于原通过时间。");
        RequireOrder(latest.Rows);

        var byTopic = await store.ExitHistoryAsync(adminActor,
            new ExitHistoryFilter(Topic: header.TopicTitle, PageSize: 10), default);
        Require(byTopic.Rows.Any(row => row.ApplicationId == header.ApplicationId)
            && byTopic.Rows.All(row => row.TopicTitle.Contains(header.TopicTitle, StringComparison.OrdinalIgnoreCase)),
            "课题筛选应命中目标记录并仅返回题名包含关键词的记录。");
        var byHandler = await store.ExitHistoryAsync(adminActor,
            new ExitHistoryFilter(Handler: header.HandlerNo, PageSize: 10), default);
        Require(byHandler.Rows.Any(row => row.ApplicationId == header.ApplicationId)
            && byHandler.Rows.All(row => row.HandlerNo.Contains(header.HandlerNo, StringComparison.OrdinalIgnoreCase)
                || row.HandlerName.Contains(header.HandlerNo, StringComparison.OrdinalIgnoreCase)),
            "办理人筛选应同时支持工号与姓名关键词。");
        var local = header.ExitedAt.AddHours(8);
        var minute = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0);
        var byTime = await store.ExitHistoryAsync(adminActor,
            new ExitHistoryFilter(From: minute, To: minute, PageSize: 10), default);
        Require(byTime.Rows.Any(row => row.ApplicationId == header.ApplicationId)
            && byTime.Rows.All(row => row.ExitedAt.AddHours(8) >= minute
                && row.ExitedAt.AddHours(8) < minute.AddMinutes(1)),
            "北京时间范围应按分钟两端包含退出时间。");
        Console.WriteLine("PASS #45 TEST 过程返回学生、课题、办理人、退出时间、理由、原通过时间并支持三类筛选");

        var second = await store.ExitHistoryAsync(adminActor, new ExitHistoryFilter(Page: 2, PageSize: 10), default);
        Require(second.Total == latest.Total && second.Rows.Count <= 10,
            "分页查询的总数应保持一致。");
        if (latest.Total > 10)
            Require(second.Rows.Count > 0 && second.Rows.Select(row => row.ApplicationId)
                .Intersect(latest.Rows.Select(row => row.ApplicationId)).Any() == false,
                "第二页应返回有序且不重复的后续记录。");
        RequireOrder(second.Rows);
        var beyond = await store.ExitHistoryAsync(adminActor, new ExitHistoryFilter(Page: 1_000_000, PageSize: 20), default);
        Require(beyond.Total == latest.Total && beyond.Rows.Count == 0, "越界页应返回空列表并保留总数。");
        var missing = "T45-NONE-" + Guid.NewGuid().ToString("N");
        var empty = await store.ExitHistoryAsync(adminActor, new ExitHistoryFilter(Topic: missing), default);
        Require(empty.Total == 0 && empty.Rows.Count == 0, "无匹配筛选应返回总数 0 和空列表。");
        Console.WriteLine($"PASS #45 TEST 分页顺序、稳定总数、越界页与空结果正确（当前总数 {latest.Total}）");

        var localText = minute.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);
        var url = "/exit-history?topic=" + Uri.EscapeDataString(header.TopicTitle)
            + "&handler=" + Uri.EscapeDataString(header.HandlerNo)
            + "&from=" + Uri.EscapeDataString(localText) + "&to=" + Uri.EscapeDataString(localText)
            + "&pageSize=10";
        using var filtered = await admin.GetAsync(url);
        Require(filtered.StatusCode == HttpStatusCode.OK && filtered.Headers.CacheControl?.NoStore == true,
            $"管理员组合筛选应返回 200 且禁止缓存，实际 {(int)filtered.StatusCode}。");
        var raw = await filtered.Content.ReadAsStringAsync();
        var html = WebUtility.HtmlDecode(raw);
        foreach (var value in new[]
        {
            header.StudentName, header.StudentNo, header.TopicTitle, header.HandlerName, header.HandlerNo,
            header.Reason, minute.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            header.ApprovedAt.AddHours(8).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
        }) Require(html.Contains(value), $"真实退出记录页缺少 {value}。");
        var section = Regex.Match(raw, @"<section\b[^>]*exit-history[^>]*>[\s\S]*?</section>").Value;
        Require(section.Length > 0 && !section.Contains("办理退出")
            && !Regex.IsMatch(section, @"<form[^>]+action=""[^""]*exit""")
            && !Regex.IsMatch(section, @"<form[^>]+method=""post""", RegexOptions.IgnoreCase),
            "真实退出记录页不应出现办理退出入口。");
        using var noMatches = await admin.GetAsync("/exit-history?topic=" + Uri.EscapeDataString(missing));
        var noMatchesHtml = await HtmlAsync(noMatches);
        Require(noMatches.StatusCode == HttpStatusCode.OK && noMatchesHtml.Contains("没有符合条件的记录")
            && noMatchesHtml.Contains("清空筛选") && noMatchesHtml.Contains("共 0 条"),
            "真实查询无匹配时应显示筛选空态和总数 0。");
        Console.WriteLine("PASS #45 TEST HTTPS 页面回显办理详情，空态与只读入口正确");
    }

    private static void RequireOrder(IReadOnlyList<ExitHistoryRow> rows)
    {
        for (var index = 1; index < rows.Count; index++)
        {
            var previous = rows[index - 1];
            var current = rows[index];
            Require(previous.ExitedAt > current.ExitedAt
                || previous.ExitedAt == current.ExitedAt && previous.ApplicationId > current.ApplicationId,
                "退出记录应按退出时间及报名编号倒序排列。");
        }
    }

    private static async Task<HttpClient> SignInAsync(Uri address, string login, string password)
    {
        var client = Create(address);
        using var response = await AuthHttpClient.SignInAsync(client, login, password);
        Require(response.StatusCode == HttpStatusCode.SeeOther && response.Headers.Location?.OriginalString == "/workspace",
            $"{login} 登录应到达工作区，实际 {(int)response.StatusCode}。");
        return client;
    }

    private sealed class HistoryAccounts : IAccountAuthStore
    {
        private readonly Account[] accounts = [new(1, "reader"), new(2, "recorder"), new(3, "student")];
        public string Password { get; } = Guid.NewGuid().ToString("N");

        public Task<LoginAccount?> FindLoginAsync(string login, CancellationToken token)
        {
            var account = accounts.SingleOrDefault(a => a.Login == login);
            return Task.FromResult(account is null ? null :
                new LoginAccount(account, AccountPasswords.Hash(account, Password), true, false, 1));
        }

        public Task<AccountSession?> ReadSessionAsync(SessionKey key, CancellationToken token)
        {
            HashSet<string>? permissions = key switch
            {
                (1, 1) => ["exit.read"],
                (2, 1) => ["exit.record", "roster.read", "topic.participating"],
                (3, 1) => ["account.self", "topic.catalog", "application.mine", "result.mine"],
                _ => null
            };
            return Task.FromResult(permissions is null ? null :
                new AccountSession(accounts[key.UserId - 1].Login, false, permissions));
        }

        public Task RevokeSessionsAsync(SessionKey key, CancellationToken token) => throw new NotSupportedException();
        public Task<LoginAccount?> GetOwnPasswordAsync(SessionKey key, CancellationToken token) => throw new NotSupportedException();
        public Task<bool> ChangeOwnPasswordAsync(SessionKey key, string hash, CancellationToken token) => throw new NotSupportedException();
    }

    private sealed class HistoryStore : IApplicationStore
    {
        private readonly ExitHistoryRow[] rows = BuildRows();
        public bool Empty { get; set; }
        public ApplicationFailure? Failure { get; set; }
        public ExitHistoryFilter? LastFilter { get; private set; }

        public Task RecordExitAsync(SessionKey actor, long topicId, long applicationId, byte[] version, bool confirmed,
            string reason, CancellationToken token) => throw new NotSupportedException();
        public Task ApproveAsync(SessionKey actor, long topicId, long applicationId, byte[] version, CancellationToken token) => throw new NotSupportedException();
        public Task RejectAsync(SessionKey actor, long topicId, long applicationId, byte[] version, string? reason, CancellationToken token) => throw new NotSupportedException();
        public Task<Roster> RosterAsync(SessionKey actor, long topicId, ApplicationFilter filter, CancellationToken token) => throw new NotSupportedException();
        public Task SubmitAsync(SessionKey actor, long topicId, string statement, Guid? pdfKey, CancellationToken token) => throw new NotSupportedException();
        public Task<Guid?> EditStatementAsync(SessionKey actor, long applicationId, byte[] version, string statement, Guid? pdfKey, CancellationToken token) => throw new NotSupportedException();
        public Task<Guid?> PdfKeyAsync(SessionKey actor, long applicationId, CancellationToken token) => throw new NotSupportedException();
        public Task WithdrawAsync(SessionKey actor, long applicationId, byte[] version, CancellationToken token) => throw new NotSupportedException();
        public Task<MyResult?> ResultAsync(SessionKey actor, CancellationToken token) => throw new NotSupportedException();
        public Task<AdviseeList> AdviseesAsync(SessionKey actor, AdviseeFilter filter, CancellationToken token) => throw new NotSupportedException();
        public Task<ExitHistory> ExitHistoryAsync(SessionKey actor, ExitHistoryFilter filter, CancellationToken token) =>
            Task.FromResult(Query(filter));
        public Task<ApplicationList> MineAsync(SessionKey actor, ApplicationFilter filter, CancellationToken token) =>
            Task.FromResult(new ApplicationList(filter, [], 0, []));
        public Task<AdmissionCorrectionList> AdmissionCorrectionsAsync(SessionKey actor, AdmissionCorrectionFilter filter,
            CancellationToken token) => throw new NotSupportedException();
        public Task CorrectAdmissionAsync(SessionKey actor, long applicationId, byte[] version, bool confirmed,
            string reason, CancellationToken token) => throw new NotSupportedException();

        private ExitHistory Query(ExitHistoryFilter filter)
        {
            LastFilter = filter;
            if (Failure is { } failure) throw new RegistrationException(failure);
            if (Empty) return new(filter, 0, []);
            var matches = rows.Where(row =>
                    (filter.Topic is null || row.TopicTitle.Contains(filter.Topic, StringComparison.OrdinalIgnoreCase))
                    && (filter.Handler is null || row.HandlerName.Contains(filter.Handler, StringComparison.OrdinalIgnoreCase)
                        || row.HandlerNo.Contains(filter.Handler, StringComparison.OrdinalIgnoreCase))
                    && (filter.From is null || row.ExitedAt.AddHours(8) >= filter.From)
                    && (filter.To is null || row.ExitedAt.AddHours(8) < filter.To.Value.AddMinutes(1)))
                .OrderByDescending(row => row.ExitedAt).ThenByDescending(row => row.ApplicationId).ToArray();
            return new(filter, matches.Length,
                matches.Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToList());
        }

        private static ExitHistoryRow[] BuildRows()
        {
            var result = new List<ExitHistoryRow>
            {
                new(101, "S45-01", "学生甲", "校园能耗可视化", "陈岚", "T45-A",
                    new DateTime(2026, 12, 16, 10, 30, 45), "用户提交的 <退出理由>",
                    new DateTime(2026, 12, 15, 2, 0, 0)),
                new(102, "S45-02", "学生乙", "另一个课题", "黄明", "T45-B",
                    new DateTime(2026, 12, 15, 10, 0, 0), "线下确认",
                    new DateTime(2026, 12, 14, 1, 0, 0))
            };
            for (var i = 3; i <= 25; i++)
                result.Add(new(100 + i, $"S45-{i:D2}", $"学生{i}", "分页课题", "分页教师", "T45-P",
                    new DateTime(2026, 12, 1, 0, i, 0), "分页理由",
                    new DateTime(2026, 11, 30, 0, i, 0)));
            return [.. result];
        }
    }
}
