using System.Net;
using Graduation.Application.Authentication;
using Graduation.Application.Roles;
using Graduation.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using static AuthHttpClient;
using static RoleHttpTests;
using WebProgram = Graduation.Web.Program;

internal static class PermissionCatalogTests
{
    public static async Task OfflineAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name,
            EnvironmentName = "Production"
        });
        builder.Logging.ClearProviders();
        builder.Configuration["ConnectionStrings:Graduation"] = null;
        var accounts = new TestAccounts();
        var catalog = new TestCatalog();
        builder.Host.ConfigureContainer<IServiceCollection>(services => services
            .AddSingleton<IAccountAuthStore>(accounts).AddSingleton<IPermissionCatalog>(catalog));
        await using var app = WebProgram.Build(builder);
        app.Urls.Add("https://127.0.0.1:0");
        await app.StartAsync();
        using var client = Create(new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri);
        using var anonymous = await client.GetAsync("/permissions/new");
        Require(anonymous.StatusCode == HttpStatusCode.Redirect && anonymous.Headers.Location?.AbsolutePath == "/login",
            $"匿名访问新增权限点须登录，实际 {(int)anonymous.StatusCode}。");

        using var login = await SignInAsync(client, "catalog", accounts.Password);
        Require(login.StatusCode == HttpStatusCode.SeeOther, "离线账号登录失败。");
        Require((await client.GetStringAsync("/workspace")).Contains("href=\"/permissions\""), "缺少权限点维护入口。");
        var form = await ReadFormAsync(client, "/permissions/new");
        using var invalid = await SubmitAsync(client, "/permissions", form, ("Code", "bad code"), ("Label", "保留说明"), ("Enabled", "true"));
        Require(invalid.StatusCode == HttpStatusCode.BadRequest && (await HtmlAsync(invalid)).Contains("保留说明"),
            $"无效权限码应返回 400 并保留输入，实际 {(int)invalid.StatusCode}。");
        using var noToken = await client.PostAsync("/permissions", null);
        Require(noToken.StatusCode == HttpStatusCode.BadRequest, "缺防伪令牌应拒绝写入。");

        await ExpectGetAsync(client, "/permissions?pageSize=11", HttpStatusCode.BadRequest);
        await ExpectGetAsync(client, "/permissions", HttpStatusCode.ServiceUnavailable);
        await ExpectGetAsync(client, "/permissions/batch.manage/edit", HttpStatusCode.ServiceUnavailable);
        catalog.Available = true;
        using var result = await client.GetAsync("/permissions?q=batch");
        var html = await HtmlAsync(result);
        Require(html.Contains("共 1 条") && html.Contains("href=\"/permissions/batch.manage/edit\""), "列表应可筛选并进入编辑页。");
        using var editor = await client.GetAsync("/permissions/batch.manage/edit");
        var page = await HtmlAsync(editor);
        Require(page.Contains("action=\"/permissions/batch.manage/edit\"") && page.Contains("维护批次"), "编辑应提交到原权限码。");
        var before = await ReadFormAsync(client, "/permissions/batch.manage/edit");
        Require(before.Version == "0000000000000001", "编辑页未带回版本。");
        using var save = await SubmitAsync(client, "/permissions/batch.manage/edit", before,
            ("Code", "batch.manage"), ("Label", "管理学年"), ("Enabled", "false"));
        Require(save.StatusCode == HttpStatusCode.SeeOther && save.Headers.Location?.OriginalString == "/permissions?q=batch.manage",
            $"编辑应跳转回对应记录，实际 {(int)save.StatusCode}。");
        using var after = await client.GetAsync(save.Headers.Location);
        var updated = await HtmlAsync(after);
        Require(updated.Contains("管理学年") && updated.Contains("<td>停用</td>"), "编辑表单未提交说明和状态。");
        Console.WriteLine("PASS #40 离线目录筛选、编辑表单、说明和停用状态回显");
        using var stale = await SubmitAsync(client, "/permissions/batch.manage/edit", form,
            ("Code", "batch.manage"), ("Label", "说明"), ("Enabled", "false"));
        Require(stale.StatusCode == HttpStatusCode.BadRequest, "编辑缺少版本时不能作为新增提交。");
        accounts.Permissions = ["role.grant", "permission.manage.extra"];
        Require(!(await client.GetStringAsync("/workspace")).Contains("href=\"/permissions\""), "撤权后应隐藏入口。");
        await ExpectGetAsync(client, "/permissions/new", HttpStatusCode.Forbidden);
        await ExpectGetAsync(client, "/permissions", HttpStatusCode.Forbidden);
        await ExpectGetAsync(client, "/permissions/batch.manage/edit", HttpStatusCode.Forbidden);
        using var edit = await SubmitAsync(client, "/permissions/batch.manage/edit", form);
        Require(edit.StatusCode == HttpStatusCode.Forbidden, "不能绕过入口直接编辑权限点。");
        using var denied = await SubmitAsync(client, "/permissions", form, ("Code", "extra"), ("Label", "越权"), ("Enabled", "true"));
        Require(denied.StatusCode == HttpStatusCode.Forbidden, "撤权前打开的新增表单应被拒绝。");
        Console.WriteLine("PASS #40 匿名保护、同一 Cookie 按最新授权显示入口和拒绝访问");
    }

    public static async Task SqlAsync(string secretPath)
    {
        var (host, address, _) = await TopicHttpTests.StartAsync(secretPath);
        await using var app = host;
        var secrets = AuthSecrets.Read(secretPath);
        using var admin = Create(address);
        using var login = await SignInAsync(admin, "admin", secrets.Passwords["admin"]);
        Require(login.StatusCode == HttpStatusCode.SeeOther, "管理员登录失败。");
        using var student = Create(address);
        using var studentLogin = await SignInAsync(student, "S01", secrets.Passwords["S01"]);
        Require(studentLogin.StatusCode == HttpStatusCode.SeeOther, "学生登录失败。");
        await ExpectGetAsync(student, "/permissions", HttpStatusCode.Forbidden);
        var code = $"extra.{Guid.NewGuid():N}";
        Console.WriteLine($"#40 隔离测试权限码 {code}");
        var create = await ReadFormAsync(admin, "/permissions/new");
        using var saved = await SubmitAsync(admin, "/permissions", create,
            ("Code", code), ("Label", "目录测试"), ("Enabled", "true"));
        Require(saved.StatusCode == HttpStatusCode.SeeOther, $"新增权限应返回 303，实际 {(int)saved.StatusCode}。");
        await ExpectGetAsync(admin, "/" + code, HttpStatusCode.NotFound);
        using var newEntry = await admin.GetAsync($"/permissions/{code}/edit");
        Require((await HtmlAsync(newEntry)).Contains("已绑定 0 个角色"), "新增权限码应无角色绑定。");
        using var duplicate = await SubmitAsync(admin, "/permissions", create,
            ("Code", code), ("Label", "重复"), ("Enabled", "false"));
        Require(duplicate.StatusCode == HttpStatusCode.Conflict, "重复权限码不能覆盖已有记录。");
        var editUrl = $"/permissions/{code}/edit";
        var edit = await ReadFormAsync(admin, editUrl);
        using var changed = await SubmitAsync(admin, editUrl, edit, ("Code", code), ("Label", "更新后的说明"), ("Enabled", "false"));
        Require(changed.StatusCode == HttpStatusCode.SeeOther, $"说明与启停保存失败，实际 {(int)changed.StatusCode}。");
        using var replay = await SubmitAsync(admin, editUrl, edit, ("Code", code), ("Label", "旧值"), ("Enabled", "true"));
        Require(replay.StatusCode == HttpStatusCode.Conflict, "旧版本不能覆盖最新状态。");
        using var list = await admin.GetAsync("/permissions?q=" + code);
        var html = await HtmlAsync(list);
        Require(html.Contains("更新后的说明") && html.Contains("<td>停用</td>") && html.Contains("共 1 条"), "搜索未返回最新说明和状态。");
        Console.WriteLine("PASS #40 新增、重复码拒绝、修改后重新查询和旧版本冲突");

        foreach (var guard in new[] { "role.grant", "permission.manage" })
        {
            var url = $"/permissions/{guard}/edit";
            var before = await ReadFormAsync(admin, url);
            using var rejected = await SubmitAsync(admin, url, before, ("Code", guard), ("Label", "禁止提交"), ("Enabled", "false"));
            Require(rejected.StatusCode == HttpStatusCode.Conflict && before.Version == (await ReadFormAsync(admin, url)).Version,
                "不得关闭授权或目录维护入口，且必须回滚说明和版本。");
        }

        const string batch = "/permissions/batch.manage/edit";
        var grant = await FindRoleAsync(admin, "管理员") + "/permissions";
        await ExpectGetAsync(admin, "/batches", HttpStatusCode.OK);
        var oldForm = await ReadFormAsync(admin, "/batches/new");
        var original = await ReadFormAsync(admin, batch);
        using var baseline = await admin.GetAsync(batch);
        Require((await HtmlAsync(baseline)).Contains("value=\"维护批次\""), "批次说明已修改，不覆盖现有数据。");
        try
        {
            using var off = await SubmitAsync(admin, batch, original, ("Code", "batch.manage"), ("Label", "批次权限测试"), ("Enabled", "false"));
            Require(off.StatusCode == HttpStatusCode.SeeOther, "停用失败。");
            await ExpectGetAsync(admin, "/batches", HttpStatusCode.Forbidden);
            using var oldPost = await SubmitAsync(admin, "/batches", oldForm);
            Require(oldPost.StatusCode == HttpStatusCode.Forbidden, "停用后旧表单仍可提交。");
            using var bindings = await admin.GetAsync(grant);
            Require((await HtmlAsync(bindings)).Contains("批次权限测试（已停用）"), "角色配置未标记已停用权限。");
        }
        finally
        {
            var current = await ReadFormAsync(admin, batch);
            if (current.Version != original.Version)
            {
                using var on = await SubmitAsync(admin, batch, current, ("Code", "batch.manage"), ("Label", "维护批次"), ("Enabled", "true"));
                Require(on.StatusCode == HttpStatusCode.SeeOther, "批次权限恢复失败。");
            }
        }
        await ExpectGetAsync(admin, "/batches", HttpStatusCode.OK);
        Console.WriteLine("PASS #40 保护两处维护入口、旧会话批次读写撤权和重新启用");
    }

    private sealed class TestCatalog : IPermissionCatalog
    {
        public bool Available { get; set; }
        private PermissionEntry item = new("batch.manage", "维护批次", true, Convert.FromHexString("0000000000000001"), 1);

        public Task<IReadOnlyList<PermissionEntry>> ListAsync(SessionKey actor, CancellationToken cancellationToken) =>
            Available ? Task.FromResult<IReadOnlyList<PermissionEntry>>([item, new("role.grant", "配置角色权限", true, new byte[8], 1)])
                : throw new RoleOperationException(RoleFailure.Unavailable);

        public Task SaveAsync(SessionKey actor, string code, string label, bool enabled, byte[]? version, CancellationToken cancellationToken)
        {
            item = item with { Code = code, Label = label, Enabled = enabled };
            return Task.CompletedTask;
        }
    }

    private sealed class TestAccounts : IAccountAuthStore
    {
        public string Password { get; } = Guid.NewGuid().ToString();
        public HashSet<string> Permissions { get; set; } = ["permission.manage"];

        public Task<LoginAccount?> FindLoginAsync(string login, CancellationToken cancellationToken)
        {
            var account = new Account(1, login);
            return Task.FromResult<LoginAccount?>(new(account, AccountPasswords.Hash(account, Password), true, false, 1));
        }

        public Task<AccountSession?> ReadSessionAsync(SessionKey key, CancellationToken cancellationToken) =>
            Task.FromResult<AccountSession?>(new("目录测试", false, Permissions));

        public Task RevokeSessionsAsync(SessionKey key, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<LoginAccount?> GetOwnPasswordAsync(SessionKey key, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ChangeOwnPasswordAsync(SessionKey key, string passwordHash, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
