using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Graduation.Application.Authentication;
using Graduation.Application.Users;
using Graduation.Application.Audit;
using Graduation.Application.Topics;
using Graduation.Application.Applications;
using Graduation.Infrastructure.Audit;
using Graduation.Infrastructure.Topics;
using Graduation.Infrastructure.Applications;
using Graduation.Infrastructure.Roles;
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
        foreach (var login in new[] { "fixture41-reader", "fixture41-business", "fixture41-admin", "fixture41-teacher", "fixture41-student" })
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
        using var filtered = await reader.GetAsync("/audit-log?op=fixture41-admin&from=2026-12-15T00%3A00&to=2026-12-17T00%3A00&action=account.create&obj=account%23&page=2&pageSize=10");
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

        var auth = new Graduation.Infrastructure.Authentication.SqlAccountAuthStore(secrets.ConnectionString);
        async Task<SessionKey> Actor(string login)
        {
            var account = await auth.FindLoginAsync(login, default) ?? throw new InvalidOperationException($"缺少 {login}。");
            return new(account.Account.Id, account.SessionVersion);
        }
        var admin = await Actor("fixture41-admin");
        var teacher = await Actor("fixture41-teacher");
        var student = await Actor("fixture41-student");
        var logStore = new SqlAuditLogStore(secrets.ConnectionString);
        async Task CheckLog(string action, string type, long id, string operatorLogin)
        {
            var result = await logStore.ListAsync(await Actor("fixture41-reader"),
                new AuditLogFilter(Operator: operatorLogin, Action: action, Object: $"{type}#", PageSize: 10), default);
            Require(result.Total >= 1 && result.Rows.Any(row => row.OperatorLogin == operatorLogin
                && row.Action == action && row.ObjectType == type && row.ObjectId == id),
                $"真实动作日志缺失或对象不符：{action} {type}#{id} by {operatorLogin}。");
        }
        var roles = new SqlRoleStore(secrets.ConnectionString);
        var createdRole = "fixture41-run-" + Guid.NewGuid().ToString("N");
        await roles.SaveAsync(admin, createdRole, id: null, enabled: true, version: null, cancellationToken: default);
        var rolePage = await roles.ListAsync(admin, createdRole, 1, 10, default);
        var role = rolePage.Roles.Single(item => item.Name == createdRole);
        await CheckLog("role.create", "role", role.Id, "fixture41-admin");
        var roleDetails = await roles.ReadAsync(admin, role.Id, true, default);
        await roles.SavePermissionsAsync(admin, role.Id, roleDetails.Version, ["topic.catalog"], default);
        await CheckLog("role.permissions", "role", role.Id, "fixture41-admin");

        var topicStore = new SqlTopicStore(secrets.ConnectionString);
        var options = await topicStore.OptionsAsync(teacher, default);
        var batchId = options.Batches.Single(item => item.Year == 2441).Id;
        var majorId = options.Majors.Single(item => item.Name == "fixture41-验收专业").Id;
        var marker = "fixture41-" + Guid.NewGuid().ToString("N");
        var editableId = await topicStore.PublishAsync(teacher, batchId,
            new(marker + "-withdraw", "fixture", "fixture", 3, [majorId]), default);
        var published = await topicStore.DetailsAsync(teacher, editableId, default);
        await topicStore.EditAsync(teacher, editableId, published.LeadVersion!,
            new(marker + "-edited", "fixture edited", "fixture", 3, [majorId]), default);
        await CheckLog("topic.edit", "topic", editableId, "fixture41-teacher");
        var edited = await topicStore.DetailsAsync(teacher, editableId, default);
        await topicStore.WithdrawAsync(teacher, editableId, edited.LeadVersion!, "fixture41", default);
        await CheckLog("topic.withdraw", "topic", editableId, "fixture41-teacher");

        var apps = new SqlApplicationStore(secrets.ConnectionString);
        async Task<(long Topic, long Application)> Submit(string suffix)
        {
            var topicId = await topicStore.PublishAsync(teacher, batchId,
            new(marker + suffix, "fixture", "fixture", 3, [majorId]), default);
            await apps.SubmitAsync(student, topicId, "fixture41 statement", null, default);
            var roster = await apps.RosterAsync(teacher, topicId, new(PageSize: 10), default);
            return (topicId, roster.Rows.Single().Id);
        }
        var withdrawal = await Submit("-withdrawal");
        var my = await apps.MineAsync(student, new Graduation.Application.Applications.ApplicationFilter(PageSize: 10), default);
        var withdrawalRow = my.Rows.Single(row => row.Id == withdrawal.Application);
        await apps.WithdrawAsync(student, withdrawal.Application, withdrawalRow.Version, default);
        await CheckLog("application.submit", "application", withdrawal.Application, "fixture41-student");
        await CheckLog("application.withdraw", "application", withdrawal.Application, "fixture41-student");
        var withdrawn = (await apps.MineAsync(student, new Graduation.Application.Applications.ApplicationFilter(PageSize: 10), default))
            .Rows.Single(row => row.Id == withdrawal.Application);
        Require(withdrawn.State == "Withdrawn" && withdrawn.HandledAt is not null,
            "原有撤回时间字段未保留。");
        var rollbackTopic = await topicStore.PublishAsync(teacher, batchId,
            new(marker + "-rollback", "fixture", "fixture", 3, [majorId]), default);
        var beforeRollback = await logStore.ListAsync(await Actor("fixture41-reader"),
            new AuditLogFilter(Operator: "fixture41-student", Action: "application.submit", PageSize: 10), default);
        await using (var rollbackConnection = new SqlConnection(secrets.ConnectionString))
        {
            await rollbackConnection.OpenAsync();
            await using var rollback = new SqlCommand("BEGIN TRAN; EXEC dbo.SubmitApplication @UserId,@SessionVersion,@TopicId,@Statement,NULL; ROLLBACK;", rollbackConnection);
            rollback.Parameters.AddWithValue("@UserId", student.UserId);
            rollback.Parameters.AddWithValue("@SessionVersion", student.Version);
            rollback.Parameters.AddWithValue("@TopicId", rollbackTopic);
            rollback.Parameters.AddWithValue("@Statement", "rollback fixture statement");
            await rollback.ExecuteNonQueryAsync();
        }
        var rolledBackApps = await apps.MineAsync(student, new Graduation.Application.Applications.ApplicationFilter(Q: marker + "-rollback", PageSize: 10), default);
        var rollbackLog = await logStore.ListAsync(await Actor("fixture41-reader"),
            new AuditLogFilter(Operator: "fixture41-student", Action: "application.submit", PageSize: 10), default);
        Require(rolledBackApps.Total == 0 && rollbackLog.Total == beforeRollback.Total,
            "真实 SubmitApplication 外层回滚后报名状态和成功日志均应未变。");
        var rejection = await Submit("-reject");
        var rejectedRow = (await apps.RosterAsync(teacher, rejection.Topic, new(PageSize: 10), default)).Rows.Single();
        await apps.RejectAsync(teacher, rejection.Topic, rejection.Application, rejectedRow.Version, "fixture41", default);
        await CheckLog("review.reject", "application", rejection.Application, "fixture41-teacher");
        var approval = await Submit("-approve");
        var approvalRow = (await apps.RosterAsync(teacher, approval.Topic, new(PageSize: 10), default)).Rows.Single();
        await apps.ApproveAsync(teacher, approval.Topic, approval.Application, approvalRow.Version, default);
        await CheckLog("review.approve", "application", approval.Application, "fixture41-teacher");
        var approved = (await apps.RosterAsync(teacher, approval.Topic, new(PageSize: 10), default)).Rows.Single();
        await apps.RecordExitAsync(teacher, approval.Topic, approval.Application, approved.Version, true, "fixture41", default);
        await CheckLog("application.exit", "application", approval.Application, "fixture41-teacher");
        var exited = (await apps.RosterAsync(teacher, approval.Topic, new(PageSize: 10), default)).Rows.Single();
        Require(exited.State == "Exited" && exited.ExitedAt is not null && exited.ExitReason == "fixture41",
            "原有退出时间或原因字段未保留。");

        await using (var connection = new SqlConnection(secrets.ConnectionString))
        {
            await connection.OpenAsync();
            await using var badSession = new SqlCommand("EXEC dbo.AuditLogList @UserId,@Version", connection);
            badSession.Parameters.AddWithValue("@UserId", -1L);
            badSession.Parameters.AddWithValue("@Version", -1);
            try { await badSession.ExecuteNonQueryAsync(); throw new InvalidOperationException("坏会话未被 SQL 拒绝。"); }
            catch (SqlException error) when (error.Number == 51070) { }
            var readerActor = await Actor("fixture41-reader");
            await using var metadata = new SqlCommand("dbo.AuditLogList", connection) { CommandType = System.Data.CommandType.StoredProcedure };
            metadata.Parameters.AddWithValue("@UserId", readerActor.UserId);
            metadata.Parameters.AddWithValue("@SessionVersion", readerActor.Version);
            metadata.Parameters.AddWithValue("@Page", 1);
            metadata.Parameters.AddWithValue("@PageSize", 10);
            await using var metadataReader = await metadata.ExecuteReaderAsync();
            Require(await metadataReader.ReadAsync() && await metadataReader.NextResultAsync(), "操作日志查询结果缺失。");
            var columns = Enumerable.Range(0, metadataReader.FieldCount).Select(metadataReader.GetName).ToArray();
            Require(columns.SequenceEqual(["OccurredAt", "Login", "DisplayName", "ActionCode", "ObjectType", "ObjectId"]),
                "操作日志返回字段包含意外敏感列。");
        }
        Console.WriteLine("PASS #41 TEST SQL 实际角色、课题、报名、审核、退出写入及日志对应；回滚、拒绝、返回字段和旧字段检查通过。");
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
        var auditWriters = Directory.GetFiles(Path.Combine(rootPath, "database"), "*.sql")
            .Where(path => File.ReadAllText(path).Contains("INSERT dbo.AuditLog", StringComparison.Ordinal))
            .ToArray();
        foreach (var file in auditWriters)
        {
            var name = Path.GetFileName(file);
            Require(name != "001-auth-schema.sql" && name != "101-audit-log.sql",
                $"审计表结构脚本不能同时写入日志：{name}。");
            Require(StringComparer.OrdinalIgnoreCase.Compare("001-auth-schema.sql", name) < 0,
                $"建表脚本必须早于审计写入脚本：{name}。");
            var sql = File.ReadAllText(file);
            foreach (Match match in Regex.Matches(sql,
                         @"CREATE OR ALTER PROCEDURE\s+dbo\.(?<name>\w+)[\s\S]*?\r?\nGO\b",
                         RegexOptions.IgnoreCase))
            {
                var procedure = match.Value;
                if (!procedure.Contains("INSERT dbo.AuditLog", StringComparison.Ordinal))
                    continue;
                var auditInsert = procedure.IndexOf("INSERT dbo.AuditLog", StringComparison.Ordinal);
                var lockMatch = Regex.Match(procedure,
                    @"sp_getapplock[\s\S]*?@Resource\s*=\s*'Graduation\.Write\.v1'[\s\S]*?@LockMode\s*=\s*'Exclusive'[\s\S]*?@LockOwner\s*=\s*'Transaction'[\s\S]*?@LockTimeout\s*=\s*3000\b",
                    RegexOptions.IgnoreCase);
                Require(lockMatch.Success && lockMatch.Index < auditInsert
                    && !Regex.IsMatch(procedure, @"@LockTimeout\s*=\s*(?!3000\b)\d+", RegexOptions.IgnoreCase),
                    $"{name} 的 {match.Groups["name"].Value} 写审计前必须用 3000 ms 超时取得统一写锁。");
            }
        }
        var migration = File.ReadAllText(Path.Combine(rootPath, "database", "101-audit-log.sql"));
        Require(!migration.Contains("CREATE TABLE dbo.AuditLog", StringComparison.Ordinal)
            && !migration.Contains("CREATE INDEX IX_AuditLog_", StringComparison.Ordinal),
            "101 只能配置权限、查询过程和授权，不能重复创建审计表结构。");
        foreach (var file in new[] { "050-applications.sql", "096-t36-application-pdf.sql", "098-t42-close-topic.sql" })
        {
            var sql = File.ReadAllText(Path.Combine(rootPath, "database", file));
            var submit = sql[sql.IndexOf("CREATE OR ALTER PROCEDURE dbo.SubmitApplication", StringComparison.Ordinal)..];
            submit = submit[..submit.IndexOf("GO", StringComparison.Ordinal)];
            var applicationInsert = submit.IndexOf("INSERT dbo.Application", StringComparison.Ordinal);
            var auditInsert = submit.IndexOf("INSERT dbo.AuditLog", StringComparison.Ordinal);
            var commit = submit.IndexOf("COMMIT TRANSACTION;", StringComparison.Ordinal);
            Require(applicationInsert >= 0 && auditInsert > applicationInsert && auditInsert < commit,
                $"{file} 的 SubmitApplication 必须在业务写入后、提交前保留真实报名审计。");
        }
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
