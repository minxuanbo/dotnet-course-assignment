using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Xml.Linq;
using System.Text.RegularExpressions;
using Graduation.Application.Authentication;
using Graduation.Application.Statistics;
using Graduation.Infrastructure.Authentication;
using Graduation.Infrastructure.Statistics;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static AuthHttpClient;
using WebProgram = Graduation.Web.Program;

internal static class StatisticsHttpTests
{
    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/statistics");
        Require(response.StatusCode == HttpStatusCode.Redirect
            && response.Headers.Location?.AbsolutePath == "/login",
            $"匿名访问全局统计应跳转登录，实际 {(int)response.StatusCode}。");
        Console.WriteLine("PASS 匿名访问全局统计需登录");
    }

    public static async Task OfflineAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name,
            EnvironmentName = "Production"
        });
        builder.Logging.ClearProviders();
        builder.Configuration["ConnectionStrings:Graduation"] = null;
        var accounts = new MenuHttpTests.MenuAccounts { ExtraPermissions = ["statistics.read"] };
        var store = new FakeStore();
        builder.Host.ConfigureContainer<IServiceCollection>((_, services) => services
            .AddSingleton<IAccountAuthStore>(accounts)
            .AddSingleton<IStatisticsStore>(store));

        await using var app = WebProgram.Build(builder);
        app.Urls.Add("https://127.0.0.1:0");
        await app.StartAsync();
        var address = new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri;

        using var student = Create(address);
        using var studentLogin = await SignInAsync(student, "student", accounts.Password);
        Require(studentLogin.StatusCode == HttpStatusCode.SeeOther, "离线学生登录失败。");
        Require(!(await student.GetStringAsync("/workspace")).Contains("href=\"/statistics\""),
            "未获 statistics.read 时不应显示统计入口。");
        using (var denied = await student.GetAsync("/statistics?year=2026"))
        {
            Require(denied.StatusCode == HttpStatusCode.Forbidden,
                $"非授权学生直访统计应返回 403，实际 {(int)denied.StatusCode}。");
        }
        Console.WriteLine("PASS 非管理员默认不可见且直访 /statistics 返回 403");

        using var admin = Create(address);
        using var adminLogin = await SignInAsync(admin, "admin", accounts.Password);
        Require(adminLogin.StatusCode == HttpStatusCode.SeeOther, "离线管理员登录失败。");
        Require((await admin.GetStringAsync("/workspace")).Contains("href=\"/statistics\""),
            "获 statistics.read 的管理员应看到统计入口。");

        using (var selectPage = await admin.GetAsync("/statistics"))
        {
            selectPage.EnsureSuccessStatusCode();
            Require(selectPage.Headers.CacheControl?.NoStore == true, "统计页必须禁止缓存。");
            var html = await HtmlAsync(selectPage);
            Require(html.Contains("全局统计") && html.Contains("2026–2027 学年")
                && html.Contains("2025–2026 学年") && html.Contains("请选择学年查看统计"),
                "统计空选页应列出学年选项和选择提示。");
        }

        using (var page = await admin.GetAsync("/statistics?year=2026"))
        {
            page.EnsureSuccessStatusCode();
            var html = await HtmlAsync(page);
            Require(html.Contains("href=\"/statistics\" aria-current=\"page\"") || html.Contains("aria-current=\"page\" href=\"/statistics\""),
                "统计页应标记当前导航。");
            Require(Regex.IsMatch(html, """<dd id="stat-topics">3</dd>""")
                && Regex.IsMatch(html, """<dd id="stat-applications">7</dd>""")
                && Regex.IsMatch(html, """<dd id="stat-admitted">2</dd>""")
                && Regex.IsMatch(html, """<dd id="stat-participants">4</dd>""")
                && Regex.IsMatch(html, """<dd id="stat-rate">50%</dd>"""),
                "统计页应显示课题数、累计报名、当前录取、参与人数和录取率。");
            Require(html.Contains("002026") && html.Contains("李宁") && html.Contains("软件工程")
                && html.Contains("2026004") && html.Contains("王晴") && html.Contains("计算机科学与技术")
                && html.Contains("未匹配学生"), "未匹配名单应显示学号、姓名和专业。");
            Require(html.Contains("共 3 条未匹配学生") && html.Contains("第 1 页（每页 20 条）")
                && html.Contains("上一页") == false && html.Contains("下一页") == false,
                "未匹配名单应显示总数、默认每页 20 条和分页状态。");
            Require(html.Contains("application.mine") && html.Contains("Application.State = Approved")
                && html.Contains("退出"),
                "页面应说明参与范围和录取口径。");
            Require(store.LastActor == new SessionKey(2, 1), "统计查询应使用当前登录会话。");
        }

        using (var searched = await admin.GetAsync("/statistics?year=2026&q=软件工程"))
        {
            searched.EnsureSuccessStatusCode();
            var html = await HtmlAsync(searched);
            Require(html.Contains("李宁") && !html.Contains("王晴")
                && html.Contains("""<dd id="stat-participants">4</dd>""")
                && html.Contains("共 1 条未匹配学生"), "专业搜索只筛未匹配子集，汇总仍按完整批次计算。");
        }
        using (var searched = await admin.GetAsync("/statistics?year=2026&q=2026004"))
        {
            searched.EnsureSuccessStatusCode();
            Require((await HtmlAsync(searched)).Contains("王晴"), "应按学号搜索未匹配学生。");
        }
        using (var searched = await admin.GetAsync("/statistics?year=2026&q=%E6%9D%8E%E5%AE%81"))
        {
            searched.EnsureSuccessStatusCode();
            Require((await HtmlAsync(searched)).Contains("002026"), "应按姓名搜索未匹配学生。");
        }
        using (var emptySearch = await admin.GetAsync("/statistics?year=2026&q=不存在"))
        {
            emptySearch.EnsureSuccessStatusCode();
            var html = await HtmlAsync(emptySearch);
            Require(html.Contains("没有符合条件的未匹配学生") && html.Contains("清空搜索")
                && html.Contains("""<dd id="stat-participants">4</dd>"""), "空搜索应显示空态并保留完整统计。");
        }
        using (var paged = await admin.GetAsync("/statistics?year=2027&q=分页&page=2&pageSize=10"))
        {
            paged.EnsureSuccessStatusCode();
            var html = await HtmlAsync(paged);
            Require(html.Contains("共 12 条未匹配学生") && html.Contains("第 2 页（每页 10 条）")
                && html.Contains("上一页") && html.Contains("page=1") && html.Contains("重置")
                && html.Contains("筛选分页11") && html.Contains("筛选分页12")
                && !html.Contains("筛选分页01"), "未匹配名单应支持搜索后的分页、上一页、下一页与重置。");
        }
        using (var firstPage = await admin.GetAsync("/statistics?year=2027&q=分页&page=1&pageSize=10"))
        {
            firstPage.EnsureSuccessStatusCode();
            var html = await HtmlAsync(firstPage);
            Require(html.Contains("第 1 页（每页 10 条）") && html.Contains("下一页")
                && html.Contains("page=2") && !html.Contains(">上一页</a>")
                && html.Contains("筛选分页01") && !html.Contains("筛选分页11"),
                "未匹配名单第一页应提供下一页并只显示当前页记录。");
        }
        using (var fifty = await admin.GetAsync("/statistics?year=2027&q=分页&pageSize=50"))
        {
            fifty.EnsureSuccessStatusCode();
            var html = await HtmlAsync(fifty);
            Require(html.Contains("第 1 页（每页 50 条）") && html.Contains("筛选分页12")
                && !html.Contains(">上一页</a>") && !html.Contains(">下一页</a>"),
                "未匹配名单应支持每页 50 条并在结果完整时隐藏翻页链接。");
        }

        using (var zero = await admin.GetAsync("/statistics?year=2025"))
        {
            zero.EnsureSuccessStatusCode();
            var html = await HtmlAsync(zero);
            Require(Regex.IsMatch(html, """<dd id="stat-participants">0</dd>""")
                && Regex.IsMatch(html, """<dd id="stat-admitted">0</dd>""")
                && Regex.IsMatch(html, """<dd id="stat-rate">—</dd>""")
                && html.Contains("没有未匹配学生"), "参与人数为零时录取率应显示破折号。");
        }
        Console.WriteLine("PASS 管理员按学年查看四项统计、零分母破折号、搜索分页和未匹配名单");

        using (var export = await admin.GetAsync("/statistics/export?year=2026"))
        {
            export.EnsureSuccessStatusCode();
            Require(export.Content.Headers.ContentType?.MediaType == "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
                && export.Content.Headers.ContentDisposition?.FileNameStar?.Contains("2026", StringComparison.Ordinal) == true,
                "导出应返回带所选学年的 xlsx 下载。");
            await using var stream = await export.Content.ReadAsStreamAsync();
            var rows = ReadExportRows(stream);
            Require(rows.SelectMany(row => row).SequenceEqual(["学号", "姓名", "专业", "002026", "李宁", "软件工程",
                    "2026004", "王晴", "计算机科学与技术", "2026005", "=1+1", "=HYPERLINK(\"https://example.invalid\")"]),
                "导出内容应仅包含当前未匹配名单且保留前导零与中文。");
            Require(store.LastActor == new SessionKey(2, 1) && store.LastYear == 2026,
                "导出必须按请求时的当前会话和所选学年重新查询。");
        }
        using (var filteredExport = await admin.GetAsync("/statistics/export?year=2027&q=%E5%88%86%E9%A1%B5&page=2&pageSize=10"))
        {
            filteredExport.EnsureSuccessStatusCode();
            await using var stream = await filteredExport.Content.ReadAsStreamAsync();
            var rows = ReadExportRows(stream);
            Require(rows.Length == 13 && rows.Skip(1).All(row => row[1].StartsWith("筛选分页", StringComparison.Ordinal))
                && rows[1][1] == "筛选分页01" && rows[^1][1] == "筛选分页12"
                && store.LastSearch == "分页" && store.LastYear == 2027 && store.LastPageSize == int.MaxValue,
                "带搜索的导出应重新查询完整匹配集，不局限于当前页。");
        }
        using (var emptyExport = await admin.GetAsync("/statistics/export?year=2025"))
        {
            emptyExport.EnsureSuccessStatusCode();
            await using var stream = await emptyExport.Content.ReadAsStreamAsync();
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            var sheet = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            Require(sheet.Descendants(ns + "row").Count() == 1, "空名单也应导出只含表头的有效 xlsx。");
        }
        Console.WriteLine("PASS #50 xlsx 结构、文本单元格、中文、前导零、空名单和导出时重新查询");

        foreach (var invalid in new[] { "/statistics/export", "/statistics/export?year=9999", "/statistics/export?year=abc",
                     "/statistics/export?year=2026&q=" + new string('学', 81) })
            Require((await admin.GetAsync(invalid)).StatusCode == HttpStatusCode.BadRequest,
                $"无效导出筛选 {invalid} 应返回 400。");
        accounts.ExtraPermissions = [];
        Require((await admin.GetAsync("/statistics/export?year=2026")).StatusCode == HttpStatusCode.Forbidden,
            "撤权后导出应重新拒绝当前会话。");
        accounts.ExtraPermissions = ["statistics.read"];
        store.Failure = StatisticsFailure.Missing;
        Require((await admin.GetAsync("/statistics/export?year=2098")).StatusCode == HttpStatusCode.NotFound,
            "已不存在的批次不得被导出。");
        store.Failure = StatisticsFailure.Forbidden;
        Require((await admin.GetAsync("/statistics/export?year=2026")).StatusCode == HttpStatusCode.Forbidden,
            "存储层会话或权限复核失败时不得导出。");
        store.Failure = null;

        foreach (var invalid in new[] { "/statistics?year=9999", "/statistics?year=abc",
                     "/statistics?year=2026&page=0", "/statistics?year=2026&pageSize=15",
                     "/statistics?year=2026&q=" + new string('学', 81) })
        {
            using var bad = await admin.GetAsync(invalid);
            Require(bad.StatusCode == HttpStatusCode.BadRequest, $"{invalid} 应返回 400。");
        }

        store.Failure = StatisticsFailure.Missing;
        using (var missing = await admin.GetAsync("/statistics?year=2098"))
        {
            Require(missing.StatusCode == HttpStatusCode.NotFound
                && (await HtmlAsync(missing)).Contains("找不到该学年批次"),
                "存储找不到学年时应返回 404。");
        }
        store.Failure = StatisticsFailure.Invalid;
        Require((await admin.GetAsync("/statistics?year=2026")).StatusCode == HttpStatusCode.BadRequest,
            "存储报告无效条件时应返回 400。");
        store.Failure = StatisticsFailure.Forbidden;
        Require((await admin.GetAsync("/statistics?year=2026")).StatusCode == HttpStatusCode.Forbidden,
            "数据库复核会话或权限失败时应返回 403。");
        store.Failure = StatisticsFailure.Unavailable;
        using (var down = await admin.GetAsync("/statistics?year=2026"))
        {
            Require(down.StatusCode == HttpStatusCode.ServiceUnavailable
                && down.Headers.CacheControl?.NoStore == true
                && (await HtmlAsync(down)).Contains("统计服务暂不可用"),
                "统计存储不可用时应返回 503 且设置 no-store。");
        }
        store.Failure = null;
        Console.WriteLine("PASS 非法学年、批次缺失、会话权限复核和存储不可用分别处理");

        accounts.ExtraPermissions = [];
        Require(!(await admin.GetStringAsync("/workspace")).Contains("href=\"/statistics\""),
            "撤去 statistics.read 后应隐藏导航入口。");
        using var revoked = await admin.GetAsync("/statistics?year=2026");
        Require(revoked.StatusCode == HttpStatusCode.Forbidden, "同一会话撤权后直访应返回 403。");
        Console.WriteLine("PASS 同一 Cookie 撤权后入口隐藏且统计请求被拒");
    }

    public static async Task RunSqlAsync(string secretPath)
    {
        var secrets = AuthSecrets.Read(secretPath);
        var database = GraduationSqlConnection.ForCourseDatabase(secrets.ConnectionString);
        Require(database.InitialCatalog == "Graduation_Test", "全局统计验收只使用 Graduation_Test。");
        var (host, address, _) = await TopicHttpTests.StartAsync(secretPath);
        await using var app = host;

        using var admin = Create(address);
        using var student = Create(address);
        using var adminLogin = await SignInAsync(admin, "admin", secrets.Passwords["admin"]);
        using var studentLogin = await SignInAsync(student, "S01", secrets.Passwords["S01"]);
        Require(adminLogin.StatusCode == HttpStatusCode.SeeOther
            && studentLogin.StatusCode == HttpStatusCode.SeeOther,
            "请准备已改密的 TEST 管理员和 S01 账号。");

        Require((await admin.GetStringAsync("/workspace")).Contains("href=\"/statistics\""),
            "管理员应看到全局统计入口。");
        Require(!(await student.GetStringAsync("/workspace")).Contains("href=\"/statistics\""),
            "学生不应看到全局统计入口。");
        using (var denied = await student.GetAsync("/statistics"))
        {
            Require(denied.StatusCode == HttpStatusCode.Forbidden, "学生直访全局统计应返回 403。");
        }

        var auth = new SqlAccountAuthStore(database.ConnectionString);
        var administrator = await auth.FindLoginAsync("admin", default);
        if (administrator is not { Enabled: true, MustChangePassword: false } adminAccount)
            throw new InvalidOperationException("TEST 管理员账号未就绪。");
        var actor = new SessionKey(adminAccount.Account.Id, adminAccount.SessionVersion);
        var store = new SqlStatisticsStore(database.ConnectionString);
        var options = await store.ReadAsync(actor, null, "", 1, 20, default);
        Require(options.Years.Count > 0, "TEST 需要至少一个批次后才能核对全局统计。");

        var year = options.Years[0];
        var selected = await store.ReadAsync(actor, year, "", 1, 20, default);
        if (selected.Result is not { } result || result.SchoolYear != year)
            throw new InvalidOperationException("统计存储未返回所选学年结果。");
        using var page = await admin.GetAsync($"/statistics?year={year}");
        page.EnsureSuccessStatusCode();
        var html = await HtmlAsync(page);
        var rate = result.AdmissionRate is decimal value
            ? value.ToString("0.##%", CultureInfo.InvariantCulture) : "—";
        Require(html.Contains($"""<dd id="stat-topics">{result.TopicCount}</dd>""")
            && html.Contains($"""<dd id="stat-applications">{result.ApplicationCount}</dd>""")
            && html.Contains($"""<dd id="stat-admitted">{result.AdmittedCount}</dd>""")
            && html.Contains($"""<dd id="stat-participants">{result.ParticipatingCount}</dd>""")
            && html.Contains($"""<dd id="stat-rate">{rate}</dd>"""),
            "真实 TEST 页面与 GlobalStatistics 快照结果不一致。");
        Console.WriteLine($"PASS #49 管理员按学年读取全局统计（{year}：课题 {result.TopicCount}，"
            + $"报名 {result.ApplicationCount}，录取 {result.AdmittedCount}，参与 {result.ParticipatingCount}）");

        var all = await store.ReadAsync(actor, year, "", 1, int.MaxValue, default);
        if (all.Result is null) throw new InvalidOperationException("统计存储未返回完整未匹配名单。");
        using (var export = await admin.GetAsync($"/statistics/export?year={year}"))
        {
            Require(export.StatusCode == HttpStatusCode.OK
                && export.Content.Headers.ContentType?.MediaType == "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"TEST 管理员导出应返回 xlsx 200，实际 {(int)export.StatusCode}。");
            var filename = export.Content.Headers.ContentDisposition?.FileNameStar
                ?? export.Content.Headers.ContentDisposition?.FileName;
            Require(filename?.Contains(year.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) == true,
                "TEST 导出文件名应包含所选学年。");
            await using var stream = await export.Content.ReadAsStreamAsync();
            var rows = ReadExportRows(stream);
            var unmatched = all.Result.Unmatched;
            Require(rows.Length == unmatched.Count + 1,
                "TEST 导出数据行数应与 GlobalStatistics 未匹配名单一致。");
            Require(rows[0].SequenceEqual(["学号", "姓名", "专业"]), "TEST 导出表头必须恰好为学号、姓名、专业。");
            for (var i = 0; i < unmatched.Count; i++)
            {
                var expected = unmatched[i];
                Require(rows[i + 1].SequenceEqual([expected.StudentNo, expected.DisplayName, expected.Major]),
                    $"TEST 导出第 {i + 1} 行应逐列等于数据库未匹配名单，且仅含必要字段。");
            }
        }
        if (all.Result.Unmatched.FirstOrDefault() is { } probe)
        {
            var filteredAll = await store.ReadAsync(actor, year, probe.Major, 1, int.MaxValue, default);
            if (filteredAll.Result is not { } filtered)
                throw new InvalidOperationException("统计存储未返回搜索后的完整未匹配名单。");
            var expected = filtered.Unmatched;
            Require(expected.Count > 0 && expected.All(row => row.Major == probe.Major)
                && filtered.UnmatchedTotal == expected.Count,
                "TEST 未匹配名单搜索总数或匹配范围不符。");
            var firstPage = await store.ReadAsync(actor, year, probe.Major, 1, 10, default);
            Require(firstPage.Result is { } first && first.UnmatchedTotal == expected.Count
                && first.Unmatched.SequenceEqual(expected.Take(10)),
                "TEST 未匹配名单搜索第一页或总数不符。");
            if (expected.Count > 10)
            {
                var secondPage = await store.ReadAsync(actor, year, probe.Major, 2, 10, default);
                Require(secondPage.Result is { } second && second.UnmatchedTotal == expected.Count
                    && second.Unmatched.SequenceEqual(expected.Skip(10).Take(10)),
                    "TEST 未匹配名单搜索第二页未按完整筛选集分页。");
            }
            using var filteredExport = await admin.GetAsync(
                $"/statistics/export?year={year}&q={Uri.EscapeDataString(probe.Major)}&page=2&pageSize=10");
            Require(filteredExport.StatusCode == HttpStatusCode.OK,
                "TEST 带搜索的完整名单导出应返回 200。");
            await using var filteredStream = await filteredExport.Content.ReadAsStreamAsync();
            var filteredRows = ReadExportRows(filteredStream);
            Require(filteredRows.Length == expected.Count + 1
                && filteredRows.Skip(1).Select(row => row[0]).SequenceEqual(expected.Select(row => row.StudentNo)),
                "TEST 带搜索的导出必须包含完整匹配集而非当前页。");
            Console.WriteLine($"PASS #49/#50 TEST 搜索总数、第一页、第二页和完整导出一致（{probe.Major}，{expected.Count} 行）");
        }
        Require((await student.GetAsync($"/statistics/export?year={year}")).StatusCode == HttpStatusCode.Forbidden,
            "TEST S01 请求导出应返回 403。");
        foreach (var invalid in new[] { "/statistics/export", "/statistics/export?year=9999", "/statistics/export?year=abc" })
            Require((await admin.GetAsync(invalid)).StatusCode == HttpStatusCode.BadRequest,
                $"TEST 非法或缺少学年 {invalid} 应返回 400。");
        Console.WriteLine($"PASS #50 TEST XLSX 与数据库未匹配名单逐行逐列一致（{year}，{result.Unmatched.Count} 行），S01 403，非法或缺少学年 400");

        var studentAccount = await auth.FindLoginAsync("S01", default);
        if (studentAccount is null)
            throw new InvalidOperationException("TEST 缺少 S01。");
        try
        {
            await store.ReadAsync(new SessionKey(studentAccount.Account.Id, studentAccount.SessionVersion), year, "", 1, 20, default);
            throw new InvalidOperationException("无 statistics.read 的 S01 不应通过数据库统计校验。");
        }
        catch (StatisticsException error) when (error.Failure == StatisticsFailure.Forbidden) { }

        try
        {
            await store.ReadAsync(actor with { Version = actor.Version + 1 }, year, "", 1, 20, default);
            throw new InvalidOperationException("错误会话版本不应通过数据库统计校验。");
        }
        catch (StatisticsException error) when (error.Failure == StatisticsFailure.Forbidden) { }
        Console.WriteLine("PASS #49 GlobalStatistics 独立拒绝无权限学生和错误会话版本");
    }

    private static string[][] ReadExportRows(Stream stream)
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var files = archive.Entries.Select(entry => entry.FullName).ToHashSet();
        Require(files.SetEquals(["[Content_Types].xml", "_rels/.rels", "xl/workbook.xml",
            "xl/_rels/workbook.xml.rels", "xl/worksheets/sheet1.xml"]), "xlsx 应包含最小有效工作簿部件。");
        var contentTypes = XDocument.Load(archive.GetEntry("[Content_Types].xml")!.Open());
        Require(contentTypes.Root!.Elements().Any(element => (string?)element.Attribute("PartName") == "/xl/worksheets/sheet1.xml"),
            "xlsx 内容类型必须声明工作表。");
        var sheet = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var rows = sheet.Descendants(ns + "row").ToArray();
        Require(rows.All(row => row.Elements(ns + "c").Count() == 3
                && row.Elements(ns + "c").All(cell =>
                    (string?)cell.Attribute("t") == "inlineStr" && !cell.Elements(ns + "f").Any()
                    && cell.Element(ns + "is")?.Element(ns + "t") is not null)),
            "每行必须恰好三列，所有单元格必须为 inlineStr 且不含公式。");
        var values = rows.Select(row => row.Elements(ns + "c")
            .Select(cell => (string)cell.Element(ns + "is")!.Element(ns + "t")!).ToArray()).ToArray();
        Require(values.Length > 0 && values[0].SequenceEqual(["学号", "姓名", "专业"]),
            "工作表表头必须恰好为学号、姓名、专业。");
        return values;
    }

    private sealed class FakeStore : IStatisticsStore
    {
        public StatisticsFailure? Failure { get; set; }
        public SessionKey? LastActor { get; private set; }
        public short? LastYear { get; private set; }
        public string? LastSearch { get; private set; }
        public int LastPageSize { get; private set; }

        public Task<StatisticsPage> ReadAsync(SessionKey actor, short? schoolYear, string search, int page, int pageSize,
            CancellationToken token)
        {
            LastActor = actor;
            LastYear = schoolYear;
            LastSearch = search;
            LastPageSize = pageSize;
            if (Failure is { } failure)
                throw new StatisticsException(failure);

            short[] years = [2027, 2026, 2025];
            if (schoolYear is null)
                return Task.FromResult(new StatisticsPage(null, years, null));
            if (schoolYear == 2026)
            {
                UnmatchedStudent[] all =
                [
                    new UnmatchedStudent("002026", "李宁", "软件工程"),
                    new UnmatchedStudent("2026004", "王晴", "计算机科学与技术"),
                    new UnmatchedStudent("2026005", "=1+1", "=HYPERLINK(\"https://example.invalid\")")
                ];
                return Task.FromResult(new StatisticsPage(2026, years,
                    Page(2026, 3, 7, 4, 2, all, search, page, pageSize)));
            }
            if (schoolYear == 2027)
            {
                var all = Enumerable.Range(1, 12)
                    .Select(i => new UnmatchedStudent($"{i:000}", $"筛选分页{i:00}", "分页验收专业"))
                    .ToArray();
                return Task.FromResult(new StatisticsPage(2027, years,
                    Page(2027, 5, 9, 12, 3, all, search, page, pageSize)));
            }
            if (schoolYear == 2025)
                return Task.FromResult(new StatisticsPage(2025, years,
                    Page(2025, 0, 0, 0, 0, [], search, page, pageSize)));
            throw new StatisticsException(StatisticsFailure.Missing);
        }

        private static BatchStatistics Page(short year, long topics, long applications, long participants, long admitted,
            IReadOnlyList<UnmatchedStudent> all, string search, int page, int pageSize)
        {
            var matches = all.Where(student =>
                student.StudentNo.Contains(search, StringComparison.OrdinalIgnoreCase)
                || student.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase)
                || student.Major.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray();
            var rows = pageSize == int.MaxValue
                ? matches
                : matches.Skip((page - 1) * pageSize).Take(pageSize).ToArray();
            return new BatchStatistics(year, topics, applications, participants, admitted, rows,
                matches.Length, page, pageSize, search);
        }
    }
}
