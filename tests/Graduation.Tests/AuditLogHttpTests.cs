using System.Net;
using Microsoft.Data.SqlClient;
using Graduation.Application.Audit;
using Graduation.Application.Authentication;
using Graduation.Application.Users;
using Graduation.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static AuthHttpClient;
using WebProgram = Graduation.Web.Program;

internal static class AuditLogHttpTests
{
    public static async Task RunSqlAsync(string secretPath)
    {
        var secrets = AuthSecrets.Read(secretPath);
        var sql = Graduation.Infrastructure.Authentication.GraduationSqlConnection.ForCourseDatabase(secrets.ConnectionString);
        Require(sql.InitialCatalog == "Graduation_Test", "#41 SQL 验收只允许 Graduation_Test。");
        foreach (var login in new[] { "fixture41-reader", "fixture41-business", "fixture41-student" })
            Require(secrets.Passwords.ContainsKey(login), $"秘密文件缺少 {login} 密码。");

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name,
            EnvironmentName = "Production"
        });
        builder.Configuration["ConnectionStrings:Graduation"] = secrets.ConnectionString;
        builder.Logging.ClearProviders();
        await using var app = WebProgram.Build(builder);
        app.Urls.Add("https://127.0.0.1:0");
        await app.StartAsync();
        var address = new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri;

        using var reader = Create(address);
        using var readerLogin = await SignInAsync(reader, "fixture41-reader", secrets.Passwords["fixture41-reader"]);
        Require(readerLogin.StatusCode == HttpStatusCode.SeeOther, "fixture41-reader 登录失败。");
        using var page = await reader.GetAsync("/audit-log");
        var html = await HtmlAsync(page);
        Require(page.StatusCode == HttpStatusCode.OK && html.Contains("新建账号")
            && html.Contains("account#") && html.Contains("下一页"), "真实 SQL 日志查询/分页失败。");
        using var filtered = await reader.GetAsync("/audit-log?op=fixture41-reader&from=2026-12-15T00%3A00&to=2026-12-17T00%3A00&action=account.create&obj=account%23&page=2&pageSize=10");
        Require(filtered.StatusCode == HttpStatusCode.OK, "真实 SQL 组合筛选失败。");
        using var noMatch = await reader.GetAsync("/audit-log?op=no-such-fixture41-user");
        Require(noMatch.StatusCode == HttpStatusCode.OK && (await HtmlAsync(noMatch)).Contains("没有符合条件的记录"), "筛选空态失败。");

        foreach (var login in new[] { "fixture41-business", "fixture41-student" })
        {
            using var client = Create(address);
            using var signedIn = await SignInAsync(client, login, secrets.Passwords[login]);
            Require(signedIn.StatusCode == HttpStatusCode.SeeOther, $"{login} 登录失败。");
            using var denied = await client.GetAsync("/audit-log");
            Require(denied.StatusCode == HttpStatusCode.Forbidden, $"{login} 不应读取日志。");
        }

        await using (var connection = new SqlConnection(secrets.ConnectionString))
        {
            await connection.OpenAsync();
            await using var rollback = new SqlCommand("BEGIN TRAN; INSERT dbo.AuditLog(OperatorId,ActionCode,ObjectType,ObjectId) SELECT Id,'account.create','account',9223372036854770000 FROM dbo.Account WHERE Login='fixture41-reader'; ROLLBACK; SELECT COUNT(*) FROM dbo.AuditLog WHERE ObjectId=9223372036854770000;", connection);
            Require(Convert.ToInt32(await rollback.ExecuteScalarAsync()) == 0, "事务回滚后不应留下审计记录。");
            await using var badSession = new SqlCommand("EXEC dbo.AuditLogList @UserId,@Version", connection);
            badSession.Parameters.AddWithValue("@UserId", -1L);
            badSession.Parameters.AddWithValue("@Version", -1);
            try { await badSession.ExecuteNonQueryAsync(); throw new InvalidOperationException("坏会话未被 SQL 拒绝。"); }
            catch (SqlException error) when (error.Number == 51070) { }
            await using var metadata = new SqlCommand("SELECT COL_LENGTH('dbo.AuditLog','Password'),COL_LENGTH('dbo.AuditLog','Token'),COL_LENGTH('dbo.AuditLog','Statement'),COL_LENGTH('dbo.Application','ExitedAt'),COL_LENGTH('dbo.Topic','WithdrawnAt')", connection);
            await using var row = await metadata.ExecuteReaderAsync();
            Require(await row.ReadAsync() && row.IsDBNull(0) && row.IsDBNull(1) && row.IsDBNull(2)
                && !row.IsDBNull(3) && !row.IsDBNull(4), "日志敏感字段或原有退出/撤题字段检查失败。");
        }
        Console.WriteLine("PASS #41 TEST SQL 实际登录、授权、查询筛选分页、拒绝与回滚检查；业务写入动作须按部署票逐项执行验收。");
    }

    public static async Task RunOfflineAsync()
    {
        VerifySqlAuditWritesAreTransactional();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name,
            EnvironmentName = "Production"
        });
        builder.Logging.ClearProviders();
        builder.Configuration["ConnectionStrings:Graduation"] = null;
        var accounts = new Accounts();
        var store = new Store();
        builder.Host.ConfigureContainer<IServiceCollection>((_, services) => services
            .AddSingleton<IAccountAuthStore>(accounts).AddSingleton<IAuditLogStore>(store));
        await using var app = WebProgram.Build(builder);
        app.Urls.Add("https://127.0.0.1:0");
        await app.StartAsync();
        var address = new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri;

        using var reader = Create(address);
        using var login = await SignInAsync(reader, "reader", accounts.Password);
        Require(login.StatusCode == HttpStatusCode.SeeOther, "查询权限账号登录失败。");
        using var workspace = await reader.GetAsync("/workspace");
        var nav = await HtmlAsync(workspace);
        Require(nav.Contains("href=\"/audit-log\""), "audit.read 应显示操作日志入口。");
        Require(!nav.Contains("href=\"/users\""), "audit.read 不应带来用户管理权限。");
        using var page = await reader.GetAsync("/audit-log");
        var html = await HtmlAsync(page);
        Require(page.StatusCode == HttpStatusCode.OK && html.Contains("新建账号")
            && html.Contains("account#88") && html.Contains("共 25 条") && html.Contains("下一页"),
            "查询权限应打开带总数和分页的操作日志。");
        using var next = await reader.GetAsync("/audit-log?op=admin&from=2026-12-16T08%3A00&to=2026-12-16T09%3A00&action=review.approve&obj=application%2388&page=2&pageSize=10");
        Require(next.StatusCode == HttpStatusCode.OK && store.LastFilter is
            { Operator: "admin", From: { Hour: 8 }, To: { Hour: 9 }, Action: "review.approve", Object: "application#88", Page: 2, PageSize: 10 },
            "筛选项和分页应传到查询服务。");
        await RoleHttpTests.ExpectGetAsync(reader, "/users", HttpStatusCode.Forbidden);
        await RoleHttpTests.ExpectGetAsync(reader, "/users/new", HttpStatusCode.Forbidden);
        store.Empty = true;
        using var empty = await reader.GetAsync("/audit-log");
        Require((await HtmlAsync(empty)).Contains("暂无操作日志"), "空日志应显示空态。");

        using var noLogPermission = Create(address);
        using var secondLogin = await SignInAsync(noLogPermission, "business", accounts.Password);
        Require(secondLogin.StatusCode == HttpStatusCode.SeeOther, "业务账号登录失败。");
        using var denied = await noLogPermission.GetAsync("/audit-log");
        Require(denied.StatusCode == HttpStatusCode.Forbidden, "业务权限不应隐式允许查询日志。");
        Console.WriteLine("PASS #41 离线操作日志权限、查询筛选分页及空态；SQL 写入顺序检查通过");
    }

    private static void VerifySqlAuditWritesAreTransactional()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "database", "101-audit-log.sql")))
            root = root.Parent;
        Require(root is not null, "找不到 SQL 源目录。");
        var rootPath = root!.FullName;
        var schema = File.ReadAllText(Path.Combine(rootPath, "database", "001-auth-schema.sql"));
        var create = schema.IndexOf("CREATE TABLE dbo.AuditLog", StringComparison.Ordinal);
        Require(create > schema.IndexOf("END;", StringComparison.Ordinal)
            && schema.IndexOf("IX_AuditLog_OccurredAt", StringComparison.Ordinal) > create
            && schema.IndexOf("IX_AuditLog_Object", StringComparison.Ordinal) > create,
            "AuditLog 表及索引必须在 001 的 Account 建表块之外幂等创建。");
        var createPosition = create;
        foreach (var file in Directory.GetFiles(Path.Combine(rootPath, "database"), "*.sql")
                     .Where(path => File.ReadAllText(path).Contains("INSERT dbo.AuditLog", StringComparison.Ordinal)))
        {
            var name = Path.GetFileName(file);
            Require(name != "001-auth-schema.sql" && name != "101-audit-log.sql",
                $"审计表结构脚本不能同时写入日志：{name}。");
            Require(StringComparer.OrdinalIgnoreCase.Compare("001-auth-schema.sql", name) < 0,
                $"建表脚本必须早于审计写入脚本：{name}。");
        }
        var migration = File.ReadAllText(Path.Combine(rootPath, "database", "101-audit-log.sql"));
        Require(!migration.Contains("CREATE TABLE dbo.AuditLog", StringComparison.Ordinal)
            && !migration.Contains("CREATE INDEX IX_AuditLog_", StringComparison.Ordinal),
            "101 只能配置权限、查询过程和授权，不能重复创建审计表结构。");
        var finalSubmit = File.ReadAllText(Path.Combine(rootPath, "database", "098-t42-close-topic.sql"));
        var submit = finalSubmit[finalSubmit.IndexOf("CREATE OR ALTER PROCEDURE dbo.SubmitApplication", StringComparison.Ordinal)..];
        submit = submit[..submit.IndexOf("GO", StringComparison.Ordinal)];
        Require(submit.Contains("INSERT dbo.AuditLog", StringComparison.Ordinal),
            "最终部署的 SubmitApplication 覆盖定义必须保留真实报名审计。");
        var expected = new Dictionary<string, string[]>
        {
            ["015-user-management.sql"] = ["account.create", "CONCAT('account.'"],
            ["010-role-permissions.sql"] = ["role.create", "role.permissions"],
            ["025-user-roles.sql"] = ["user.roles"], ["050-applications.sql"] = ["application.submit"],
            ["055-withdraw-application.sql"] = ["application.withdraw"], ["060-roster-reject.sql"] = ["review.reject"],
            ["065-review-approve.sql"] = ["review.approve"], ["070-record-exit.sql"] = ["application.exit"],
            ["075-topic-change.sql"] = ["topic.edit", "topic.withdraw"]
        };
        foreach (var (file, codes) in expected)
        {
            var sql = File.ReadAllText(Path.Combine(rootPath, "database", file));
            foreach (var code in codes)
            {
                var write = sql.LastIndexOf(code, StringComparison.Ordinal);
                if (code == "COMMIT TRANSACTION;") continue;
                var insert = sql.LastIndexOf("INSERT dbo.AuditLog", write, StringComparison.Ordinal);
                var commit = sql.IndexOf("COMMIT TRANSACTION;", write, StringComparison.Ordinal);
                Require(insert >= 0 && commit > write, $"{file} 的 {code} 审计行必须在事务提交前写入。");
            }
        }
        var table = schema[createPosition..];
        Require(table.Contains("OperatorId") && table.Contains("OccurredAt") && table.Contains("ActionCode")
            && table.Contains("ObjectType") && table.Contains("ObjectId")
            && !table.Contains("Password") && !table.Contains("Statement") && !table.Contains("Token"),
            "审计日志应只含操作者、时间、动作和对象元数据。");
        var query = migration[migration.IndexOf("CREATE OR ALTER PROCEDURE dbo.AuditLogList", StringComparison.Ordinal)..];
        Require(!query.Contains("Password", StringComparison.OrdinalIgnoreCase)
            && !query.Contains("Statement", StringComparison.OrdinalIgnoreCase)
            && !query.Contains("Token", StringComparison.OrdinalIgnoreCase),
            "查询过程不得读取密码、陈述全文或令牌。");
    }

    private sealed class Accounts : IAccountAuthStore
    {
        public string Password { get; } = Guid.NewGuid().ToString("N");
        private readonly Account[] users = [new(1, "reader"), new(2, "business")];
        public Task<LoginAccount?> FindLoginAsync(string login, CancellationToken token)
        {
            var account = users.SingleOrDefault(user => user.Login == login);
            return Task.FromResult(account is null ? null : new LoginAccount(account,
                AccountPasswords.Hash(account, Password), true, false, 1));
        }
        public Task<AccountSession?> ReadSessionAsync(SessionKey key, CancellationToken token) =>
            Task.FromResult<AccountSession?>(key.UserId switch
            {
                1 => new("只读审计员", false, new HashSet<string>(["audit.read"])),
                2 => new("业务用户", false, new HashSet<string>(["application.submit"])),
                _ => null
            });
        public Task RevokeSessionsAsync(SessionKey key, CancellationToken token) => throw new NotSupportedException();
        public Task<LoginAccount?> GetOwnPasswordAsync(SessionKey key, CancellationToken token) => throw new NotSupportedException();
        public Task<bool> ChangeOwnPasswordAsync(SessionKey key, string hash, CancellationToken token) => throw new NotSupportedException();
    }

    private sealed class Store : IAuditLogStore
    {
        public bool Empty { get; set; }
        public AuditLogFilter? LastFilter { get; private set; }
        public Task<AuditLogPage> ListAsync(SessionKey actor, AuditLogFilter filter, CancellationToken token)
        {
            LastFilter = filter;
            List<AuditLogRow> rows = Empty ? [] : [new(new DateTime(2026, 12, 16, 1, 0, 0), "admin", "管理员", "account.create", "account", 88)];
            return Task.FromResult(new AuditLogPage(filter, Empty ? 0 : 25, rows));
        }
    }
}
