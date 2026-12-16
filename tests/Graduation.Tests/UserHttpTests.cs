using System.Net;
using Graduation.Application.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Data.SqlClient;
using Graduation.Application.Users;
using Graduation.Infrastructure.Users;
using Graduation.Infrastructure.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using static AuthHttpClient;
using WebProgram = Graduation.Web.Program;

internal static partial class UserHttpTests
{
    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var list = await client.GetAsync("/users");
        Require(list.StatusCode == HttpStatusCode.Redirect && list.Headers.Location?.AbsolutePath == "/login",
            "匿名用户查看列表应跳转登录。");
        using var write = await client.PostAsync("/users", null);
        Require(write.StatusCode == HttpStatusCode.Unauthorized, "匿名用户新建账号应返回 401。");
        Console.WriteLine("PASS #06 匿名检索和新建用户均被拒");
        using var roles = await client.GetAsync("/users/1/roles");
        Require(roles.StatusCode == HttpStatusCode.Redirect && roles.Headers.Location?.AbsolutePath == "/login",
            $"匿名查看用户授权应跳转登录，实际 {(int)roles.StatusCode}。");
        using var save = await client.PostAsync("/users/1/roles", null);
        Require(save.StatusCode == HttpStatusCode.Unauthorized, "匿名保存用户授权应返回 401。");
        Console.WriteLine("PASS #09 匿名用户授权读写均被拒");
    }

    public static async Task RunAsync(string path, string command)
    {
        var secrets = AuthSecrets.Read(path);
        Require(GraduationSqlConnection.ForCourseDatabase(secrets.ConnectionString).InitialCatalog == "Graduation_Test",
            "用户管理验收仅允许使用 Graduation_Test。");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name,
            EnvironmentName = "Production"
        });
        builder.Logging.ClearProviders();
        var logs = new AuthSqlHttpTests.PasswordTestLogs();
        builder.Logging.AddProvider(logs);
        builder.Configuration["ConnectionStrings:Graduation"] = secrets.ConnectionString;
        await using var app = WebProgram.Build(builder);
        app.Urls.Add("https://127.0.0.1:0");
        await app.StartAsync();
        var address = new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri;
        using var admin = Create(address);
        using var signedIn = await SignInAsync(admin, "admin", secrets.Passwords["admin"]);
        Require(signedIn.StatusCode == HttpStatusCode.SeeOther, "管理员登录失败。");
        if (command is "--access-sql" or "--access28-sql")
        {
            var fixture = command == "--access28-sql" ? "A28-access" : "fixture24";
            await AccessAsync(admin, address, secrets, logs, app.Configuration, fixture);
            await UserRolesAsync(admin, address, secrets.ConnectionString);
            return;
        }
        var testRoles = command == "--user-roles-sql";
        try
        {
            await using var connection = new SqlConnection(secrets.ConnectionString);
            await connection.OpenAsync();
            await using var check = new SqlCommand(testRoles ? """
                SELECT COUNT(*) FROM sys.procedures
                WHERE name IN ('UserRoles','SaveUserRoles')
                  AND HAS_PERMS_BY_NAME('dbo.' + name,'OBJECT','EXECUTE') = 1
                """ : """
                SELECT COUNT(*) FROM sys.procedures
                WHERE name IN ('UserList','UserCreateOptions','UserCreate','UserChange')
                  AND HAS_PERMS_BY_NAME('dbo.' + name,'OBJECT','EXECUTE') = 1
                """, connection);
            var count = (int)(await check.ExecuteScalarAsync())!;
            if (testRoles)
                Require(count == 2, $"025 的过程执行权已就绪 {count}/2，请核对部署。");
            else
                Require(count == 4, $"015 的过程执行权已就绪 {count}/4，请核对部署。");
        }
        catch (SqlException error) { throw new InvalidOperationException($"用户管理验收 SQL 错误 {error.Number}。"); }
        if (testRoles)
        {
            await UserRolesAsync(admin, address, secrets.ConnectionString);
            return;
        }
        using var list = await admin.GetAsync("/users?q=admin&enabled=true&pageSize=10");
        Require(list.StatusCode == HttpStatusCode.OK, $"管理员检索用户应返回 200，实际 {(int)list.StatusCode}。");
        var html = await HtmlAsync(list);
        Require(html.Contains("系统管理员") && !html.Contains("陈岚"), "检索应只返回匹配的账号。");
        Console.WriteLine("PASS #06 管理员按登录名和状态检索");

        Require((await ReadAsync(admin, "/workspace")).Contains("href=\"/users\""), "缺少用户管理入口。");
        var pageOne = await ReadAsync(admin, "/users?pageSize=10");
        var next = Capture(pageOne, "<a href=\"([^\"]+)\">下一页</a>");
        var pageTwo = await ReadAsync(admin, next);
        Require(pageTwo.Contains("第 2 页") && pageOne.Split("<tr>").Length == 12, "分页应能跳转第二页，且每页 10 条。");
        var empty = await ReadAsync(admin, "/users?q=%25%5B_%5D");
        Require(empty.Contains("没有符合条件的记录") && empty.Contains("清空筛选"), "通配符应按字面检索。");
        Console.WriteLine("PASS #06 分页、字面搜索和空态");
        using var student = Create(address);
        using var studentLogin = await SignInAsync(student, "S01", secrets.Passwords["S01"]);
        Require(studentLogin.StatusCode == HttpStatusCode.SeeOther, "学生登录失败。");
        using var profile = await student.GetAsync("/account/password");
        var token = await TokenAsync(profile);
        foreach (var route in new[] { "/users", "/users/new" })
        {
            using var denied = await student.GetAsync(route);
            Require(denied.StatusCode == HttpStatusCode.Forbidden, $"学生读取 {route} 应返回 403，实际 {(int)denied.StatusCode}。");
        }
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token });
        using var createDenied = await student.PostAsync("/users", form);
        Require(createDenied.StatusCode == HttpStatusCode.Forbidden, "学生不得创建用户。");
        using var noToken = await admin.PostAsync("/users", null);
        Require(noToken.StatusCode == HttpStatusCode.BadRequest, "无防伪令牌不得创建用户。");
        Console.WriteLine("PASS #06 学生不能查看和创建用户，管理员缺令牌被拒");
        using var editor = await admin.GetAsync("/users/new");
        editor.EnsureSuccessStatusCode();
        var options = await HtmlAsync(editor);
        var major = Capture(options, "value=\"([0-9]+)\">软件工程</option>");
        var role = Capture(options, "value=\"([0-9]+)\">学生</option>");
        var login = $"T06-{Guid.NewGuid():N}"[..18];
        var name = "测试" + login[4..];
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = await TokenAsync(editor),
            ["Login"] = " " + login + " ", ["DisplayName"] = name,
            ["StudentNo"] = "S" + login, ["MajorId"] = major,
            ["EmployeeNo"] = "E" + login, ["RoleId"] = role
        };
        using var created = await admin.PostAsync("/users", new FormUrlEncodedContent(fields));
        var initial = await ReadPasswordAsync(created);
        var found = await ReadAsync(admin, "/users?q=" + name);
        Require(found.Contains("S" + login) && found.Contains("E" + login) && found.Contains("软件工程")
            && !found.Contains(initial), "新建用户应能按姓名检索，显示身份资料且不含临时密码。");
        Console.WriteLine("PASS #06 新建用户、姓名检索、学号专业和工号");

        foreach (var (key, value, message) in new[]
        {
            ("Login", login.ToLowerInvariant(), "登录名已存在"),
            ("StudentNo", "S" + login, "学号已存在"),
            ("EmployeeNo", "E" + login, "工号已存在"),
            ("MajorId", "", "请为学生选择专业")
        })
        {
            var attempt = new Dictionary<string, string>(fields)
            {
                ["Login"] = login + "extra", ["StudentNo"] = "S2" + login, ["EmployeeNo"] = "E2" + login, [key] = value
            };
            using var conflict = await admin.PostAsync("/users", new FormUrlEncodedContent(attempt));
            var body = await HtmlAsync(conflict);
            Require((int)conflict.StatusCode == (key == "MajorId" ? 400 : 409)
                && body.Contains(message) && body.Contains(name) && !body.Contains("<code>"), message + "应在原表单提示。");
        }
        Require((await ReadAsync(admin, "/users?q=" + login + "extra")).Contains("没有符合条件的记录"), "失败不能留下账号。");
        Console.WriteLine("PASS #06 登录名大小写、学号、工号冲突和缺专业均拒绝且无残留");

        using var member = Create(address);
        using var first = await SignInAsync(member, login, initial);
        Require(first.Headers.Location?.OriginalString == "/account/password", "新账号须首登改密。");
        using var blocked = await member.GetAsync("/workspace");
        Require(blocked.Headers.Location?.OriginalString == "/account/password", "首次改密前不可进入工作区。");
        var password = await ChangePasswordAsync(member, initial);
        using var active = await SignInAsync(member, login, password);
        Require(active.Headers.Location?.OriginalString == "/workspace", "改密后应可正常登录。");

        var query = "/users?q=" + login;
        var row = await ReadAsync(admin, query);
        var id = Capture(row, "/users/([0-9]+)/disable");
        var endpoint = $"/users/{id}/";
        var version = Version(row);
        foreach (var action in new[] { "disable", "enable" })
        {
            using var denied = await ChangeAsync(student, endpoint + action, token, version);
            Require(denied.StatusCode == HttpStatusCode.Forbidden, "越权执行 " + action + " 应拒绝。");
        }
        var account = await new SqlAccountAuthStore(secrets.ConnectionString).FindLoginAsync(login, default);
        Require(account?.Account.Id == long.Parse(id), "仅对本轮账号检查存储过程越权。");
        try
        {
            var users = new SqlUserStore(secrets.ConnectionString);
            await users.ChangeAsync(new SessionKey(account!.Account.Id, account.SessionVersion),
                account.Account.Id, Convert.FromHexString(version), "disable", null, default);
            throw new InvalidOperationException("普通账号直接调用停用过程必须被拒。");
        }
        catch (UserOperationException ex) when (ex.Failure == UserFailure.Forbidden) { }
        var adminToken = fields["__RequestVerificationToken"];
        using var unconfirmed = await ChangeAsync(admin, endpoint + "disable", adminToken, version, false);
        Require(unconfirmed.StatusCode == HttpStatusCode.BadRequest, "未确认不能停用。");
        using var off = await ChangeAsync(admin, endpoint + "disable", adminToken, version);
        Require(off.StatusCode == HttpStatusCode.SeeOther, $"停用失败 {(int)off.StatusCode}。");
        using var revoked = await member.GetAsync("/workspace");
        Require(revoked.Headers.Location?.AbsolutePath == "/login", "停用须使旧会话失效。");
        using var rejected = await SignInAsync(member, login, password);
        Require(rejected.StatusCode == HttpStatusCode.Unauthorized, "停用后仍能登录。");
        var disabled = await ReadAsync(admin, query + "&enabled=false");
        Require(disabled.Contains("S" + login) && disabled.Contains("E" + login) && disabled.Contains("软件工程"),
            "停用须保留身份资料。");
        using var on = await ChangeAsync(admin, endpoint + "enable", adminToken, Version(disabled));
        Require(on.StatusCode == HttpStatusCode.SeeOther, "恢复失败。");
        using var restored = await SignInAsync(member, login, password);
        Require(restored.Headers.Location?.OriginalString == "/workspace", "恢复后应能登录。");
        Console.WriteLine("PASS #06 越权拒绝、停用确认、票据失效、禁登、身份保留、恢复登录");

        var currentVersion = Version(await ReadAsync(admin, query));
        using var forbiddenReset = await ChangeAsync(student, endpoint + "reset", token, currentVersion);
        Require(forbiddenReset.StatusCode == HttpStatusCode.Forbidden, "学生不得重置密码。");
        using var stale = await ChangeAsync(admin, endpoint + "reset", adminToken, version);
        Require(stale.StatusCode == HttpStatusCode.Conflict, "旧版本重置应返回 409。");
        using var incomplete = await ChangeAsync(admin, endpoint + "reset", adminToken, currentVersion, false);
        Require(incomplete.StatusCode == HttpStatusCode.BadRequest, "未确认不能重置。");
        using var reset = await ChangeAsync(admin, endpoint + "reset", adminToken, currentVersion);
        var temporary = await ReadPasswordAsync(reset);
        var auth = new PasswordSignIn(new SqlAccountAuthStore(secrets.ConnectionString));
        Require(await auth.SignInAsync(login, password, default) == null, "重置后旧口令不能复用。");
        using var oldSession = await member.GetAsync("/workspace");
        Require(oldSession.Headers.Location?.AbsolutePath == "/login", "重置后旧会话应失效。");
        using var fresh = Create(address);
        using var tempLogin = await SignInAsync(fresh, login, temporary);
        Require(tempLogin.Headers.Location?.OriginalString == "/account/password", "重置后须首登改密。");
        var replacement = await ChangePasswordAsync(fresh, temporary);
        Require(await auth.SignInAsync(login, temporary, default) == null, "改密后临时密码不能复用。");
        var settings = app.Configuration.AsEnumerable().Select(entry => entry.Value ?? "");
        Require(!logs.Messages.IsEmpty && new[] { initial, password, temporary, replacement }.All(secret =>
            !logs.Messages.Concat(settings).Any(value => value.Contains(secret, StringComparison.Ordinal))),
            "应用日志与配置不得包含本轮用户口令。");
        Console.WriteLine("PASS #06 存储过程拒绝越权、重置前口令失效、临时口令改密后失效、配置和服务日志无本轮口令");
        var after = await ReadAsync(admin, query);
        Require(!after.Contains(temporary), "密码只可展示一次。");
        using var cleanup = await ChangeAsync(admin, endpoint + "disable", adminToken, Version(after));
        Require(cleanup.StatusCode == HttpStatusCode.SeeOther, "验收结束应停用本轮独立测试账号。");
        Console.WriteLine("PASS #06 旧版本重置冲突、确认、重置撤销会话、临时密码强制改密与停用收尾");
    }

    private static string Version(string row) => Capture(row, "name=\"version\" value=\"([0-9A-F]{16})\"");

    private static async Task<HttpResponseMessage> ChangeAsync(HttpClient client, string route, string token,
        string version, bool confirmed = true)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token, ["version"] = version, ["confirmed"] = confirmed.ToString()
        });
        return await client.PostAsync(route, form);
    }

    internal static async Task<string> ChangePasswordAsync(HttpClient client, string current)
    {
        var password = Guid.NewGuid().ToString("N");
        using var page = await client.GetAsync("/account/password");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = await TokenAsync(page), ["CurrentPassword"] = current,
            ["NewPassword"] = password, ["ConfirmPassword"] = password
        });
        using var changed = await client.PostAsync("/account/password", form);
        Require(changed.StatusCode == HttpStatusCode.SeeOther, "首次改密失败。");
        return password;
    }

    private static async Task<string> ReadAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return await HtmlAsync(response);
    }

    private static string Capture(string html, string pattern)
    {
        var match = System.Text.RegularExpressions.Regex.Match(html, pattern);
        Require(match.Success, "页面缺少预期内容 " + pattern);
        return match.Groups[1].Value;
    }

    internal static async Task<string> ReadPasswordAsync(HttpResponseMessage response)
    {
        Require(response.StatusCode == HttpStatusCode.OK && response.Headers.CacheControl?.NoStore == true,
            $"一次性口令应通过禁止缓存的 200 响应下发，实际 {(int)response.StatusCode}。");
        return Capture(await HtmlAsync(response), "<code>([^<]+)</code>");
    }
}
