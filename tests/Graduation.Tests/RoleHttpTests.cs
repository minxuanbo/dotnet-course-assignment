using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using Graduation.Infrastructure.Authentication;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using static AuthHttpClient;
using WebProgram = Graduation.Web.Program;

internal static class RoleHttpTests
{
    private const string FixtureLogin = "t07-role-probe";
    private const string FixtureRole = "T07-Fixture";
    private const string BatchProbe = "/test/roles/batch";

    public static async Task RunAsync(string? secretPath)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name,
            EnvironmentName = "Production"
        });
        builder.Logging.ClearProviders();

        var secrets = secretPath is null ? null : AuthSecrets.Read(secretPath);
        if (secrets is not null)
        {
            var database = GraduationSqlConnection.ForCourseDatabase(secrets.ConnectionString);
            Require(database.InitialCatalog == "Graduation_Test", "#07 SQL 验收只接受 Graduation_Test。");
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Graduation"] = secrets.ConnectionString
            });
        }

        await using var app = WebProgram.Build(builder);
        app.MapGet(BatchProbe, () => "已授权").RequireAuthorization().WithMetadata(new RequiresPermissionAttribute("batch.manage"));
        app.Urls.Add(secrets is null ? "http://127.0.0.1:0" : "https://127.0.0.1:0");
        await app.StartAsync();

        var address = new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri;
        await AnonymousIsRejectedAsync(address);
        if (secrets is not null)
        {
            try
            {
                await RoleSqlTests.CheckDeploymentAsync(secrets.ConnectionString);
                await SqlHttpAsync(address, secrets);
            }
            catch (Microsoft.Data.SqlClient.SqlException error)
            {
                throw new InvalidOperationException($"角色 SQL 验收收到数据库错误 {error.Number}。");
            }
        }
    }

    private static async Task AnonymousIsRejectedAsync(Uri address)
    {
        using var client = Create(address);
        using var list = await client.GetAsync("/roles");
        Require(list.StatusCode == HttpStatusCode.Redirect && list.Headers.Location?.AbsolutePath == "/login",
            $"匿名不能查看角色列表，预期跳转到登录页，实际 {(int)list.StatusCode}。");
        using var change = await client.PostAsync("/roles/1/permissions", null);
        Require(change.StatusCode == HttpStatusCode.Unauthorized, "匿名不能更新角色权限。");
        Console.WriteLine("PASS #07 匿名角色列表跳转登录，授权写入返回 401");
    }

    private static async Task SqlHttpAsync(Uri address, AuthSecrets secrets)
    {
        using var admin = await SignInAsync(address, "admin", secrets.Passwords["admin"]);
        using var student = await SignInAsync(address, "S01", secrets.Passwords["S01"]);
        var prefix = $"T07-{Guid.NewGuid():N}"[..20];
        var name = $"{prefix}-批次助理";
        var stopwatch = Stopwatch.StartNew();

        var workspace = await ReadAsync(admin, "/workspace");
        Require(workspace.Contains("href=\"/roles\""), "管理员工作区应显示角色入口。");
        workspace = await ReadAsync(student, "/workspace");
        Require(!workspace.Contains("href=\"/roles\""), "学生工作区应隐藏角色入口。");
        await ExpectGetAsync(student, "/roles", HttpStatusCode.Forbidden);

        var builtIns = new[] { "管理员", "教师", "学生" };
        foreach (var builtIn in builtIns)
        {
            var existing = await FindRoleAsync(admin, builtIn);
            await ReadAsync(admin, existing + "/edit");
            await ReadAsync(admin, existing + "/permissions");
        }

        await CreateRoleAsync(admin, name);
        var role = await FindRoleAsync(admin, name);
        var editUrl = role + "/edit";
        var permissionsUrl = role + "/permissions";
        var create = await ReadFormAsync(admin, "/roles/new");
        using var duplicate = await SubmitAsync(admin, "/roles", create, ("Name", name));
        Require(duplicate.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(duplicate)).Contains("角色名称已存在"),
            "重复角色名称应返回 409 和字段错误。");
        await ExpectGetAsync(student, permissionsUrl, HttpStatusCode.Forbidden);

        using var accountPage = await student.GetAsync("/account/password");
        accountPage.EnsureSuccessStatusCode();
        var studentForm = new RoleForm(await TokenAsync(accountPage), null);
        using var denied = await SubmitAsync(student, permissionsUrl, studentForm, ("Permissions", "batch.manage"));
        Require(denied.StatusCode == HttpStatusCode.Forbidden, "学生带有效防伪令牌也不能提交角色权限。");

        var firstEditor = await ReadFormAsync(admin, editUrl);
        var renamed = name + "-改名";
        await SetRoleAsync(admin, editUrl, firstEditor, renamed, enabled: true);
        var staleEdit = await SubmitAsync(admin, editUrl, firstEditor, ("Name", name), ("Enabled", "false"));
        using (staleEdit)
        {
            Require(staleEdit.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(staleEdit)).Contains("已被其他操作修改"),
                "旧表单的改名或停用应返回 409。");
        }
        Require(await FindRoleAsync(admin, renamed) == role, "角色改名后编号应保持不变。");

        using var withoutToken = await admin.PostAsync(permissionsUrl, null);
        Require(withoutToken.StatusCode == HttpStatusCode.BadRequest, "管理员缺少防伪令牌时不能改权。");
        var oldGrant = await ReadFormAsync(admin, permissionsUrl);
        await SavePermissionsAsync(admin, permissionsUrl, oldGrant, "account.self", "batch.manage");
        await AssertSelectedAsync(admin, permissionsUrl, "account.self", "batch.manage");
        using var staleGrant = await SubmitAsync(admin, permissionsUrl, oldGrant);
        Require(staleGrant.StatusCode == HttpStatusCode.Conflict, "旧授权表单不能清空已保存的新集合。");
        var currentGrant = await ReadFormAsync(admin, permissionsUrl);
        using var invalidGrant = await SubmitAsync(admin, permissionsUrl, currentGrant,
            ("Permissions", "account.self"), ("Permissions", "batch.manage "));
        Require(invalidGrant.StatusCode == HttpStatusCode.BadRequest, "带不存在权限码的整组授权应返回 400。");
        await AssertSelectedAsync(admin, permissionsUrl, "account.self", "batch.manage");

        var beforeDisable = await ReadFormAsync(admin, editUrl);
        await SetRoleAsync(admin, editUrl, beforeDisable, renamed, enabled: false);
        using var grantAfterEdit = await SubmitAsync(admin, permissionsUrl, currentGrant, ("Permissions", "account.self"));
        Require(grantAfterEdit.StatusCode == HttpStatusCode.Conflict, "角色启停和角色授权必须共享同一版号。");
        var disabledList = await ReadAsync(admin, $"/roles?q={Uri.EscapeDataString(renamed)}");
        Require(disabledList.Contains("<td>停用</td>"), "停用后角色列表应显示停用。");
        await AssertSelectedAsync(admin, permissionsUrl, "account.self", "batch.manage");

        await SetRoleAsync(admin, editUrl, await ReadFormAsync(admin, editUrl), renamed, enabled: true);
        await SavePermissionsAsync(admin, permissionsUrl, await ReadFormAsync(admin, permissionsUrl));
        await AssertSelectedAsync(admin, permissionsUrl);
        await ConcurrentGrantAsync(admin, permissionsUrl);
        Console.WriteLine($"PASS #07 新增、改名、启停、重名、三类角色入口、权限原子保存及清空、旧表单冲突和学生拒绝（{stopwatch.Elapsed.TotalSeconds:F1} 秒，同一应用进程）");

        await PaginationAsync(admin, prefix, renamed);
        var adminRole = await FindRoleAsync(admin, "管理员");
        var adminEditor = await ReadFormAsync(admin, adminRole + "/edit");
        await RoleSqlTests.LastEntryAsync(secrets.ConnectionString, RoleId(adminRole), adminEditor.Version!);
        var afterGuard = await ReadFormAsync(admin, adminRole + "/edit");
        Require(afterGuard.Version == adminEditor.Version, "最后入口保护回滚后角色版本应保持不变。");
        if (secrets.Passwords.TryGetValue(FixtureLogin, out var password))
            await ActiveSessionAsync(admin, address, secrets.ConnectionString, role, password);
        else
            Console.WriteLine("SKIP #07 即时停用、撤权和锁内权限复核缺少独立应用测试账号。");
    }

    private static async Task ConcurrentGrantAsync(HttpClient admin, string url)
    {
        var baseline = await ReadFormAsync(admin, url);
        var responses = await Task.WhenAll(
            SubmitAsync(admin, url, baseline, ("Permissions", "account.self")),
            SubmitAsync(admin, url, baseline, ("Permissions", "batch.manage")));
        using var first = responses[0];
        using var second = responses[1];
        var firstWon = first.StatusCode == HttpStatusCode.SeeOther;
        Require((firstWon && second.StatusCode == HttpStatusCode.Conflict)
            || (first.StatusCode == HttpStatusCode.Conflict && second.StatusCode == HttpStatusCode.SeeOther),
            "同一角色版本的两个并发授权请求只能有一个成功，另一方应收到 409。");
        await AssertSelectedAsync(admin, url, firstWon ? "account.self" : "batch.manage");
        await SavePermissionsAsync(admin, url, await ReadFormAsync(admin, url));
        Console.WriteLine("PASS #07 同版本的两个并发授权请求恰一成功，最终集合与胜方一致");
    }

    private static async Task PaginationAsync(HttpClient admin, string prefix, string renamed)
    {
        for (var i = 1; i <= 10; i++)
            await CreateRoleAsync(admin, $"{prefix}-{i:D2}");
        var first = await ReadAsync(admin, $"/roles?q={prefix}&pageSize=10");
        var next = Regex.Match(first, """href="([^"]+)">下一页</a>""");
        Require(next.Success, "角色列表首页应给出可跟随的下一页链接。");
        var second = await ReadAsync(admin, next.Groups[1].Value);
        Require(first.Contains("共 11 条") && first.Contains("下一页") && !first.Contains(renamed),
            "每页 10 条时第一页应显示正确总数和下一页。");
        Require(second.Contains("上一页") && second.Contains(renamed) && !second.Contains("下一页"),
            "末页应保留搜索词并显示剩余角色。");
        var noMatches = await ReadAsync(admin, $"/roles?q={prefix}%25");
        Require(noMatches.Contains("没有符合条件的记录") && noMatches.Contains("共 0 条"),
            "搜索按字面值匹配，空结果显示提示和总数。");
        Console.WriteLine("PASS #07 角色搜索、总数、分页和无结果空态");
    }

    private static async Task ActiveSessionAsync(HttpClient admin, Uri address, string connectionString, string targetRole, string password)
    {
        var fixture = await FindRoleAsync(admin, FixtureRole);
        var edit = fixture + "/edit";
        var grant = fixture + "/permissions";
        await AssertSelectedAsync(admin, grant);
        using var user = await SignInAsync(address, FixtureLogin, password);
        try
        {
            await SavePermissionsAsync(admin, grant, await ReadFormAsync(admin, grant), "batch.manage");
            await ExpectGetAsync(user, BatchProbe, HttpStatusCode.OK);
            await SetRoleAsync(admin, edit, await ReadFormAsync(admin, edit), FixtureRole, enabled: false);
            await ExpectGetAsync(user, BatchProbe, HttpStatusCode.Forbidden);
            await SetRoleAsync(admin, edit, await ReadFormAsync(admin, edit), FixtureRole, enabled: true);
            await ExpectGetAsync(user, BatchProbe, HttpStatusCode.OK);

            await SavePermissionsAsync(admin, grant, await ReadFormAsync(admin, grant), "role.grant");
            await ExpectGetAsync(user, BatchProbe, HttpStatusCode.Forbidden);
            await ExpectGetAsync(user, targetRole + "/permissions", HttpStatusCode.OK);
            await ExpectGetAsync(user, targetRole + "/edit", HttpStatusCode.Forbidden);
            await RoleSqlTests.RecheckAfterLockAsync(connectionString, FixtureLogin,
                RoleId(fixture), (await ReadFormAsync(admin, grant)).Version!,
                RoleId(targetRole), (await ReadFormAsync(admin, targetRole + "/permissions")).Version!);
            await ExpectGetAsync(user, targetRole + "/permissions", HttpStatusCode.Forbidden);
            await AssertSelectedAsync(admin, targetRole + "/permissions");
            Console.WriteLine("PASS #07 同一已登录会话即时停启和撤权，排队写入在锁内复核");
        }
        finally
        {
            await SavePermissionsAsync(admin, grant, await ReadFormAsync(admin, grant));
            await SetRoleAsync(admin, edit, await ReadFormAsync(admin, edit), FixtureRole, enabled: true);
        }
    }

    internal static async Task<HttpClient> SignInAsync(Uri address, string login, string password)
    {
        var client = Create(address);
        using var response = await AuthHttpClient.SignInAsync(client, login, password);
        Require(response.StatusCode == HttpStatusCode.SeeOther && response.Headers.Location?.OriginalString == "/workspace",
            $"测试账号登录应到达工作区，实际 {(int)response.StatusCode}。");
        return client;
    }

    internal static async Task CreateRoleAsync(HttpClient client, string name)
    {
        var form = await ReadFormAsync(client, "/roles/new");
        using var response = await SubmitAsync(client, "/roles", form, ("Name", name));
        SeeOther(response, "/roles", "新建角色");
    }

    internal static async Task SetRoleAsync(HttpClient client, string edit, RoleForm form, string name, bool enabled)
    {
        using var response = await SubmitAsync(client, edit, form, ("Name", name), ("Enabled", enabled ? "true" : "false"));
        SeeOther(response, "/roles", "修改角色");
    }

    internal static async Task SavePermissionsAsync(HttpClient client, string url, RoleForm form, params string[] selected)
    {
        using var response = await SubmitAsync(client, url, form, selected.Select(code => ("Permissions", code)).ToArray());
        SeeOther(response, url, "保存角色权限");
    }

    internal static async Task AssertSelectedAsync(HttpClient client, string url, params string[] expected)
    {
        var html = await ReadAsync(client, url);
        var selected = Regex.Matches(html, """<input[^>]+name="Permissions"[^>]+value="([^"]+)"[^>]+checked[^>]*>""")
            .Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        Require(selected.SetEquals(expected), "刷新后勾选的权限必须与保存的集合完全一致。");
    }

    internal static async Task<string> FindRoleAsync(HttpClient client, string name)
    {
        var list = await ReadAsync(client, $"/roles?q={Uri.EscapeDataString(name)}");
        var match = Regex.Match(list, $"""<th scope="row">{Regex.Escape(name)}</th>\s*<td>[^<]*</td>\s*<td>\s*<a href="(/roles/\d+)/edit" """.TrimEnd());
        Require(match.Success, "角色列表中应有精确匹配的名称和编辑入口。");
        return match.Groups[1].Value;
    }

    private static long RoleId(string roleUrl) => long.Parse(roleUrl.AsSpan("/roles/".Length));

    private static async Task<string> ReadAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Require(response.StatusCode == HttpStatusCode.OK, $"角色验收 GET {url} 预期 200，实际 {(int)response.StatusCode}。");
        return await HtmlAsync(response);
    }

    internal static async Task ExpectGetAsync(HttpClient client, string url, HttpStatusCode expected)
    {
        using var response = await client.GetAsync(url);
        Require(response.StatusCode == expected, $"角色验收 GET {url} 预期 {(int)expected}，实际 {(int)response.StatusCode}。");
    }

    internal static async Task<RoleForm> ReadFormAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Require(response.StatusCode == HttpStatusCode.OK, $"角色表单 {url} 预期 200，实际 {(int)response.StatusCode}。");
        var token = await TokenAsync(response);
        var version = Regex.Match(await HtmlAsync(response), """name="Version"[^>]*value="([0-9A-F]{16})"[^>]*>""");
        return new RoleForm(token, version.Success ? version.Groups[1].Value : null);
    }

    internal static async Task<HttpResponseMessage> SubmitAsync(HttpClient client, string url, RoleForm form,
        params (string Name, string Value)[] values)
    {
        var fields = values.Select(pair => KeyValuePair.Create(pair.Name, pair.Value)).ToList();
        fields.Add(KeyValuePair.Create("__RequestVerificationToken", form.Token));
        if (form.Version is not null)
            fields.Add(KeyValuePair.Create("Version", form.Version));
        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync(url, content);
    }

    private static void SeeOther(HttpResponseMessage response, string url, string operation) =>
        Require(response.StatusCode == HttpStatusCode.SeeOther && response.Headers.Location?.OriginalString == url,
            $"{operation}应返回 303，实际 {(int)response.StatusCode}。");

    internal sealed record RoleForm(string Token, string? Version);
}
