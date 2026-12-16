
using System.Collections.Concurrent;
using System.Net;
using Graduation.Application.Authentication;
using Graduation.Infrastructure.Authentication;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static AuthHttpClient;
using WebProgram = Graduation.Web.Program;

internal static class AuthSqlHttpTests
{
    private const string CookieName = "__Host-Graduation";
    private const string Workspace = "/workspace";

    public static async Task RunAsync(string secretPath, string command)
    {
        var secrets = AuthSecrets.Read(secretPath);
        var sql = GraduationSqlConnection.ForCourseDatabase(secrets.ConnectionString);
        Require(sql.InitialCatalog == "Graduation_Test", "SQL 验收入口只接受 Graduation_Test。");

        var clock = new TestClock();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name,
            EnvironmentName = "Production"
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Graduation"] = secrets.ConnectionString });
        builder.Services.PostConfigure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme,
            options => options.TimeProvider = clock);
        builder.Logging.ClearProviders();
        var logs = new PasswordTestLogs();
        if (command != "--sql")
            builder.Logging.AddProvider(logs);

        await using var app = WebProgram.Build(builder);
        var permissions = new[] { "batch.manage", "topic.publish", "application.submit", "account.self", "unknown.permission" };
        foreach (var permission in permissions)
        {
            app.MapGet("/test/permission/" + permission, () => "已授权")
                .RequireAuthorization()
                .WithMetadata(new RequiresPermissionAttribute(permission));
        }

        app.Urls.Add("https://127.0.0.1:0");
        await app.StartAsync();

        var address = new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri;
        if (command == "--auth28-sql")
        {
            await VerifyRolesPasswordAsync(address, secrets, clock);
            return;
        }

        if (command != "--sql")
        {
            var account = command == "--first-password-sql" ? "S05" : "S04";
            var passwords = await PasswordChangeAsync(
                address, app.Services.GetRequiredService<IAccountAuthStore>(), account, secrets.Passwords[account]);
            CheckIndependentSalts();
            var settings = app.Configuration.AsEnumerable().Select(entry => entry.Value ?? "");
            Require(!logs.Messages.IsEmpty && passwords.All(password =>
                !logs.Messages.Concat(settings).Any(value => value.Contains(password, StringComparison.Ordinal))),
                "采集的服务日志及应用配置不应包含口令。");
            Console.WriteLine("PASS 已采集服务日志，日志和应用配置均无本次表单密码。");
            return;
        }

        foreach (var (login, name, grantedPermission) in new[]
        {
            ("admin", "系统管理员", "batch.manage"),
            ("T01", "陈岚", "topic.publish"),
            ("S01", "林晓", "application.submit")
        })
        {
            using var client = Create(address);
            using var result = await SignInAsync(client, login, secrets.Passwords[login], "//example.invalid");
            IsSeeOther(result, Workspace, $"{login} 登录");
            var ticket = AuthCookie(result);
            Require(ticket.Contains("; secure", StringComparison.OrdinalIgnoreCase)
                && ticket.Contains("; httponly", StringComparison.OrdinalIgnoreCase)
                && ticket.Contains("; samesite=lax", StringComparison.OrdinalIgnoreCase)
                && !ticket.Contains("; domain=", StringComparison.OrdinalIgnoreCase),
                "会话 Cookie 应限制为当前主机并符合 HTTPS、HttpOnly、SameSite=Lax。");

            for (var visit = 0; visit < 2; visit++)
            {
                using var response = await client.GetAsync(Workspace);
                Require(response.StatusCode == HttpStatusCode.OK && (await HtmlAsync(response)).Contains(name),
                    $"{login} 应在工作区看到自己的姓名并可刷新。");
                Require(response.Headers.CacheControl?.NoStore == true, "工作区禁止共享缓存。");
            }

            foreach (var permission in permissions)
            {
                using var response = await client.GetAsync("/test/permission/" + permission);
                var granted = permission == grantedPermission || permission == "account.self";
                Require(response.StatusCode == (granted ? HttpStatusCode.OK : HttpStatusCode.Forbidden),
                    $"{login} 的服务端权限 {permission} 与矩阵不一致。");
            }

            using var otherDevice = Create(address);
            using var otherSignIn = await SignInAsync(otherDevice, login, secrets.Passwords[login]);
            IsSeeOther(otherSignIn, Workspace, $"{login} 在另一会话登录");
            await LogoutAndReplayAsync(client, address, Workspace, ticket);
            using var otherDeviceAfterLogout = await otherDevice.GetAsync(Workspace);
            RequireLoginRedirect(otherDeviceAfterLogout, "同一账号的另一会话在登出后也应失效。");
            Console.WriteLine($"PASS {login} 真实 SQL 登录、刷新、权限隔离、登出及旧票据重放");
        }

        await TemporaryPasswordAsync(address, secrets.Passwords["S05"]);
        await IdleExpiryAsync(address, secrets.Passwords["S02"], clock);
        await LoginFailuresAsync(address, secrets.Passwords["S04"]);
    }

    private static async Task VerifyRolesPasswordAsync(Uri address, AuthSecrets secrets, TestClock clock)
    {
        using var admin = Create(address);
        foreach (var (role, permission) in new[]
        {
            ("学生", "application.submit"), ("教师", "topic.publish"), ("管理员", "batch.manage")
        })
        {
            using var adminLogin = await SignInAsync(admin, "admin", secrets.Passwords["admin"]);
            IsSeeOther(adminLogin, Workspace, "验收账号管理者登录");
            var login = $"A28-auth-{Guid.NewGuid():N}"[..23];
            using var editor = await admin.GetAsync("/users/new");
            editor.EnsureSuccessStatusCode();
            var options = await HtmlAsync(editor);
            var fields = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = await TokenAsync(editor),
                ["Login"] = login, ["DisplayName"] = login,
                ["RoleId"] = TopicHttpTests.OptionId(options, role)
            };
            if (role == "学生")
            {
                fields["StudentNo"] = login;
                fields["MajorId"] = TopicHttpTests.OptionId(options, "软件工程");
            }
            if (role == "教师")
                fields["EmployeeNo"] = login;

            using var created = await admin.PostAsync("/users", new FormUrlEncodedContent(fields));
            var temporary = await UserHttpTests.ReadPasswordAsync(created);
            using var member = Create(address);
            using var original = await SignInAsync(member, login, temporary);
            const string changePath = "/account/password";
            IsSeeOther(original, changePath, $"{role} 临时密码登录");
            using var forced = await member.GetAsync(Workspace);
            Require(forced.Headers.Location?.OriginalString == changePath, "首次改密前不能进入工作区。");
            var password = Guid.NewGuid().ToString("N");
            using var changed = await SubmitPasswordChangeAsync(member, temporary, password, password);
            IsSeeOther(changed, "/login", $"{role} 改密");
            using var priorTicket = await ReplayAsync(address, AuthCookie(original));
            RequireLoginRedirect(priorTicket, "改密应使旧票据失效。");
            using var priorPassword = await SignInAsync(member, login, temporary);
            Require(priorPassword.StatusCode == HttpStatusCode.Unauthorized, "原密码须失效。");
            using var current = await SignInAsync(member, login, password);
            IsSeeOther(current, Workspace, $"{role} 新密码登录");
            using var refresh = await member.GetAsync(Workspace);
            using var access = await member.GetAsync("/test/permission/" + permission);
            Require(refresh.StatusCode == HttpStatusCode.OK && access.StatusCode == HttpStatusCode.OK, "刷新及角色权限应生效。");
            await LogoutAndReplayAsync(member, address, Workspace, AuthCookie(current));
            await IdleExpiryAsync(address, password, clock, login);
            Console.WriteLine($"PASS V01 {role} {login} 首登、改密、原口令 401、旧会话、刷新、登出和空闲过期");
        }
    }

    private static async Task TemporaryPasswordAsync(Uri address, string password)
    {
        const string change = "/account/password";
        using var client = Create(address);
        using var signIn = await SignInAsync(client, "S05", password);
        IsSeeOther(signIn, change, "临时密码登录");
        using var workspace = await client.GetAsync(Workspace);
        Require(workspace.StatusCode == HttpStatusCode.Redirect && workspace.Headers.Location?.OriginalString == change,
            "持临时密码的会话不得进入工作区。");
        using var restricted = await client.PostAsync(Workspace, null);
        Require(restricted.StatusCode == HttpStatusCode.Forbidden, "临时会话的其他写入应被拒绝。");
        await LogoutAndReplayAsync(client, address, change, AuthCookie(signIn));
        Console.WriteLine("PASS S05 临时密码仅进入改密入口或登出");
    }

    private static async Task IdleExpiryAsync(Uri address, string password, TestClock clock, string login = "S02")
    {
        using var client = Create(address);
        using var signIn = await SignInAsync(client, login, password);
        IsSeeOther(signIn, Workspace, "空闲验证账号登录");
        clock.Advance(TimeSpan.FromMinutes(10));
        using var activity = await client.GetAsync(Workspace);
        Require(activity.StatusCode == HttpStatusCode.OK, "登录 10 分钟后的活动应成功。");
        clock.Advance(TimeSpan.FromMinutes(29));
        using var refreshed = await client.GetAsync(Workspace);
        Require(refreshed.StatusCode == HttpStatusCode.OK, "距最后一次活跃仅 29 分钟时，不能因初次登录已超过 30 分钟而退出。");
        var refreshedTicket = AuthCookie(refreshed);
        clock.Advance(TimeSpan.FromMinutes(30) + TimeSpan.FromSeconds(1));
        using var expired = await ReplayAsync(address, refreshedTicket);
        RequireLoginRedirect(expired, "最后活跃超过 30 分钟的票据应失效。");
        Console.WriteLine("PASS 活跃请求续期，续期后空闲超过 30 分钟的旧票据被拒绝");
    }

    private static async Task<string[]> PasswordChangeAsync(Uri address, IAccountAuthStore store, string account, string original)
    {
        const string changePath = "/account/password";
        var start = await store.FindLoginAsync(account, default);
        var first = account == "S05";
        Require(start is { Enabled: true } && start.MustChangePassword == first && AccountPasswords.Verify(start, original),
            $"{account} 口令或首次改密状态与测试前提不符。");
        var landing = first ? changePath : Workspace;
        using var client = Create(address);
        using var device = Create(address);
        using var login = await SignInAsync(client, account, original);
        IsSeeOther(login, landing, $"{account} 登录");
        using var deviceLogin = await SignInAsync(device, account, original);
        IsSeeOther(deviceLogin, landing, $"{account} 第二会话登录");

        using var form = await client.GetAsync(changePath);
        var markup = await HtmlAsync(form);
        Require(form.StatusCode == HttpStatusCode.OK && markup.Contains("data-val-length-min=\"10\"")
            && markup.Contains("data-val-length-max=\"128\"") && markup.Contains("data-val-equalto-other=\"*.NewPassword\"")
            && markup.Contains("/js/change-password.js"), "改密表单应将长度、确认密码及即时校验脚本交给浏览器。");

        using var shortResult = await SubmitPasswordChangeAsync(client, original, "short-123", "short-123");
        await CheckFieldErrorAsync(shortResult, "新密码长度应为 10–128 个字符。", original, "short-123");

        var longPassword = new string('z', 129);
        using var longResult = await SubmitPasswordChangeAsync(client, original, longPassword, longPassword);
        await CheckFieldErrorAsync(longResult, "新密码长度应为 10–128 个字符。", original, longPassword);

        var candidate = Guid.NewGuid().ToString("N");
        using var mismatch = await SubmitPasswordChangeAsync(client, original, candidate, "mismatch-confirmation");
        await CheckFieldErrorAsync(mismatch, "两次输入的新密码不一致。", original, candidate, "mismatch-confirmation");

        var wrong = Guid.NewGuid().ToString("N");
        using var badCurrentPassword = await SubmitPasswordChangeAsync(client, wrong, candidate, candidate);
        await CheckFieldErrorAsync(badCurrentPassword, "旧密码不正确。", wrong, candidate);

        using var reuse = await SubmitPasswordChangeAsync(client, original, original, original);
        await CheckFieldErrorAsync(reuse, "新密码须与旧密码不同。", original);

        using var missingToken = await client.PostAsync(changePath, null);
        Require(missingToken.StatusCode == HttpStatusCode.BadRequest, "改密提交缺少防伪令牌应返回 400。");
        using var deviceAfterInvalid = await device.GetAsync(landing);
        Require(deviceAfterInvalid.StatusCode == HttpStatusCode.OK, "改密失败应保留原会话。");

        var next = candidate[..10];
        var maximum = string.Concat(Enumerable.Range(0, 4).Select(_ => Guid.NewGuid().ToString("N")));
        var activePassword = original;
        var canRestoreFromClient = false;
        try
        {
            using var changed = await SubmitPasswordChangeAsync(client, activePassword, next, next);
            if (changed.StatusCode == HttpStatusCode.SeeOther)
                activePassword = next;
            IsSeeOther(changed, "/login", "改密");
            Require(AuthCookie(changed).StartsWith(CookieName + "=;", StringComparison.Ordinal), "改密应清除提交端的 Cookie。");

            using var replayed = await ReplayAsync(address, AuthCookie(login));
            RequireLoginRedirect(replayed, "改密提交端签发的旧票据应失效。");
            using var remote = await device.GetAsync(Workspace);
            RequireLoginRedirect(remote, "改密前的另一会话应失效。");

            using var oldLogin = await SignInAsync(client, account, original);
            Require(oldLogin.StatusCode == HttpStatusCode.Unauthorized, "原密码应无法重新登录。");
            using var newLogin = await SignInAsync(client, account, activePassword);
            IsSeeOther(newLogin, Workspace, "以 10 字符新密码登录");
            canRestoreFromClient = true;
            using var workspace = await client.GetAsync(Workspace);
            Require(workspace.StatusCode == HttpStatusCode.OK, "以新密码重新登录后能访问工作区。");

            using var changedAgain = await SubmitPasswordChangeAsync(client, activePassword, maximum, maximum);
            if (changedAgain.StatusCode == HttpStatusCode.SeeOther)
            {
                activePassword = maximum;
                canRestoreFromClient = false;
            }
            IsSeeOther(changedAgain, "/login", "设置 128 字符新密码");
            using var maximumLogin = await SignInAsync(client, account, activePassword);
            IsSeeOther(maximumLogin, Workspace, "以 128 字符新密码登录");
            canRestoreFromClient = true;
        }
        finally
        {
            if (activePassword != original)
            {
                using var restoreClient = Create(address);
                if (!canRestoreFromClient)
                {
                    using var restoreLogin = await SignInAsync(restoreClient, account, activePassword);
                    IsSeeOther(restoreLogin, Workspace, $"{account} 恢复前登录");
                }

                using var restored = await SubmitPasswordChangeAsync(
                    canRestoreFromClient ? client : restoreClient, activePassword, original, original);
                IsSeeOther(restored, "/login", $"{account} 恢复原密码");
                var restoredAccount = await store.FindLoginAsync(account, default);
                Require(restoredAccount is { MustChangePassword: false }
                    && restoredAccount.SessionVersion > start!.SessionVersion
                    && restoredAccount.PasswordHash != start.PasswordHash
                    && AccountPasswords.Verify(restoredAccount, original),
                    "恢复相同口令应生成不同散列并提升安全版本。");
                if (first)
                    Console.WriteLine($"S05 原口令已验证。请由部署代理按安全版本 {restoredAccount!.SessionVersion} 恢复首次改密标记。");
            }
        }

        Console.WriteLine($"PASS {account} 拒绝 9/129 字符及错误提交，接受 10/128 字符，双客户端旧会话失效，原口令散列已恢复验证。");
        return [original, "short-123", longPassword, candidate, "mismatch-confirmation", wrong, next, maximum];
    }

    private static void CheckIndependentSalts()
    {
        var testPassword = Guid.NewGuid().ToString("N");
        var accounts = new[] { new Graduation.Domain.Account(1, "salt-test-one"), new Graduation.Domain.Account(2, "salt-test-two") };
        var credentials = accounts.Select(account =>
            new LoginAccount(account, AccountPasswords.Hash(account, testPassword), true, false, 1)).ToArray();
        Require(credentials[0].PasswordHash != credentials[1].PasswordHash
            && credentials.All(account => AccountPasswords.Verify(account, testPassword)),
            "两个测试身份使用相同口令时应有不同且均有效的散列。");
    }

    private static async Task CheckFieldErrorAsync(HttpResponseMessage response, string message, params string[] passwords)
    {
        var html = await HtmlAsync(response);
        Require(response.StatusCode == HttpStatusCode.BadRequest && html.Contains(message)
            && passwords.All(password => !html.Contains(password, StringComparison.Ordinal)),
            $"无效的改密应返回字段错误并清空密码。期望提示为 {message}");
    }

    private static async Task<HttpResponseMessage> SubmitPasswordChangeAsync(
        HttpClient client, string currentPassword, string newPassword, string confirmation)
    {
        using var page = await client.GetAsync("/account/password");
        page.EnsureSuccessStatusCode();
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["CurrentPassword"] = currentPassword,
            ["NewPassword"] = newPassword,
            ["ConfirmPassword"] = confirmation,
            ["__RequestVerificationToken"] = await TokenAsync(page)
        });
        return await client.PostAsync("/account/password", form);
    }

    private static async Task LoginFailuresAsync(Uri address, string correctPassword)
    {
        const string invalid = "账号或密码不正确。";
        var wrongPassword = Guid.NewGuid().ToString("N");
        using var client = Create(address);
        using var unknown = await SignInAsync(client, "not-a-seeded-account", wrongPassword);
        Require(unknown.StatusCode == HttpStatusCode.Unauthorized && (await HtmlAsync(unknown)).Contains(invalid),
            "未知账号应返回统一错误。");
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var wrong = await SignInAsync(client, "S04", wrongPassword);
            var body = await HtmlAsync(wrong);
            Require(wrong.StatusCode == HttpStatusCode.Unauthorized && body.Contains(invalid) && !body.Contains(wrongPassword)
                && !wrong.Headers.Contains("Set-Cookie"), "错误密码应返回统一提示且不回显口令或创建会话。");
        }
        using var throttled = await SignInAsync(client, "s04", correctPassword);
        Require(throttled.StatusCode == HttpStatusCode.TooManyRequests && (await HtmlAsync(throttled)).Contains(invalid),
            "同账号切换字母大小写后仍应受登录限流。");
        Console.WriteLine("PASS 账号和密码错误同提示，连续五次尝试后限流");
    }

    internal static async Task LogoutAndReplayAsync(HttpClient client, Uri address, string allowed, string ticket)
    {
        using var missingToken = await client.PostAsync("/logout", null);
        Require(missingToken.StatusCode == HttpStatusCode.BadRequest, "缺防伪令牌的登出应返回 400。");
        using var page = await client.GetAsync(allowed);
        Require(page.StatusCode == HttpStatusCode.OK, "缺防伪令牌的登出不得使有效会话失效。");

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = await TokenAsync(page)
        });
        using var logout = await client.PostAsync("/logout", form);
        IsSeeOther(logout, "/login", "登出");
        Require(AuthCookie(logout).StartsWith(CookieName + "=;", StringComparison.Ordinal),
            "登出应清除会话 Cookie。");
        using var replayed = await ReplayAsync(address, ticket);
        RequireLoginRedirect(replayed, "登出前发放的票据重放应被拒绝。");
    }

    internal static async Task<HttpResponseMessage> ReplayAsync(Uri address, string ticket)
    {
        using var client = Create(address, useCookies: false);
        using var request = new HttpRequestMessage(HttpMethod.Get, Workspace);
        request.Headers.Add("Cookie", ticket.Split(';', 2)[0]);
        return await client.SendAsync(request);
    }

    internal static string AuthCookie(HttpResponseMessage response)
    {
        Require(response.Headers.TryGetValues("Set-Cookie", out var cookies), "响应缺少认证 Cookie。");
        return cookies!.Single(header => header.StartsWith(CookieName + "=", StringComparison.Ordinal));
    }

    private static void IsSeeOther(HttpResponseMessage response, string path, string action) =>
        Require(response.StatusCode == HttpStatusCode.SeeOther && response.Headers.Location?.OriginalString == path,
            $"{action}应返回 303 并前往 {path}，实际状态 {(int)response.StatusCode}。");

    private static void RequireLoginRedirect(HttpResponseMessage response, string message) =>
        Require(response.StatusCode == HttpStatusCode.Redirect && response.Headers.Location?.AbsolutePath == "/login", message);

    internal sealed class PasswordTestLogs : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Enqueue(formatter(state, exception));

        public void Dispose() { }
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan elapsed) => now += elapsed;
    }
}
