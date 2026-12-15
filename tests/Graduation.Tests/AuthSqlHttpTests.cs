
using System.Net;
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

    public static async Task RunAsync(string secretPath)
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

    private static async Task IdleExpiryAsync(Uri address, string password, TestClock clock)
    {
        using var client = Create(address);
        using var signIn = await SignInAsync(client, "S02", password);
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

    private static async Task LogoutAndReplayAsync(HttpClient client, Uri address, string allowed, string ticket)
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

    private static async Task<HttpResponseMessage> ReplayAsync(Uri address, string ticket)
    {
        using var client = Create(address, useCookies: false);
        using var request = new HttpRequestMessage(HttpMethod.Get, Workspace);
        request.Headers.Add("Cookie", ticket.Split(';', 2)[0]);
        return await client.SendAsync(request);
    }

    private static string AuthCookie(HttpResponseMessage response)
    {
        Require(response.Headers.TryGetValues("Set-Cookie", out var cookies), "响应缺少认证 Cookie。");
        return cookies!.Single(header => header.StartsWith(CookieName + "=", StringComparison.Ordinal));
    }

    private static void IsSeeOther(HttpResponseMessage response, string path, string action) =>
        Require(response.StatusCode == HttpStatusCode.SeeOther && response.Headers.Location?.OriginalString == path,
            $"{action}应返回 303 并前往 {path}，实际状态 {(int)response.StatusCode}。");

    private static void RequireLoginRedirect(HttpResponseMessage response, string message) =>
        Require(response.StatusCode == HttpStatusCode.Redirect && response.Headers.Location?.AbsolutePath == "/login", message);

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan elapsed) => now += elapsed;
    }
}
