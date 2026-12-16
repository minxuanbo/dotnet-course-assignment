using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using Graduation.Application.Users;
using Graduation.Infrastructure.Authentication;
using Graduation.Infrastructure.Users;
using static AuthHttpClient;
using static RoleHttpTests;

internal static partial class UserHttpTests
{
    private static async Task UserRolesAsync(HttpClient admin, Uri address, string connectionString)
    {
        var start = DateTimeOffset.Now;
        var timer = Stopwatch.StartNew();
        var login = $"T09-{Guid.NewGuid():N}"[..18];
        var name = login + "-批次助理";
        await CreateRoleAsync(admin, name);
        var role = await FindRoleAsync(admin, name);
        var assistant = role.Split('/').Last();
        var permissions = role + "/permissions";
        await SavePermissionsAsync(admin, permissions, await ReadFormAsync(admin, permissions), "account.self", "batch.manage");
        await AssertSelectedAsync(admin, permissions, "account.self", "batch.manage");

        using var editor = await admin.GetAsync("/users/new");
        var teacher = Capture(await HtmlAsync(editor), "value=\"([0-9]+)\">教师</option>");
        var token = await TokenAsync(editor);
        using var created = await SubmitAsync(admin, "/users", new RoleForm(token, null),
            ("Login", login), ("DisplayName", login), ("EmployeeNo", login), ("RoleId", teacher));
        var temporary = await ReadPasswordAsync(created);
        var query = "/users?q=" + login + "&enabled=true&pageSize=10";
        var row = await ReadAsync(admin, query);
        var endpoint = Capture(row, "(/users/[0-9]+/)disable");
        var url = endpoint + "roles";
        try
        {
            var link = Capture(row, "href=\"(/users/[0-9]+/roles[^\"]*)\"");
            var initial = await ReadAsync(admin, link);
            Require(initial.Contains(login) && initial.Contains(name) && initial.Contains("返回用户列表"),
                "从筛选结果进入授权页应显示目标账号与可选角色。");
            Selected(initial, teacher);
            var back = Capture(initial, "href=\"([^\"]+)\">返回用户列表");
            Require(back.Contains(login) && back.Contains("10") && back.Contains("true", StringComparison.OrdinalIgnoreCase),
                "返回用户列表应保留检索、状态和分页条件。");

            using var member = Create(address);
            using var first = await SignInAsync(member, login, temporary);
            var password = await ChangePasswordAsync(member, temporary);
            using var signedIn = await SignInAsync(member, login, password);
            Require(signedIn.Headers.Location?.OriginalString == "/workspace", "教师登录失败。");
            await ExpectGetAsync(member, "/batches", HttpStatusCode.Forbidden);
            await ExpectGetAsync(member, "/topics/new", HttpStatusCode.OK);

            using var grantPage = await admin.GetAsync(link);
            var before = Version(await HtmlAsync(grantPage));
            var grantForm = new RoleForm(await TokenAsync(grantPage), before);
            await ExpectGetAsync(member, url, HttpStatusCode.Forbidden);
            using var profile = await member.GetAsync("/account/password");
            var forged = new RoleForm(await TokenAsync(profile), before);
            using var denied = await SubmitAsync(member, url, forged,
                ("UserId", "1"), ("Actor", "admin"), ("roleIds", assistant));
            Require(denied.StatusCode == HttpStatusCode.Forbidden, "伪造操作者的授权请求应被拒绝。");
            using var noToken = await admin.PostAsync(url, null);
            Require(noToken.StatusCode == HttpStatusCode.BadRequest, "缺少防伪令牌应返回 400。");
            using var invalid = await SubmitAsync(admin, url, new RoleForm(token, before),
                ("roleIds", assistant), ("roleIds", long.MaxValue.ToString()));
            Require(invalid.StatusCode == HttpStatusCode.BadRequest, "无效角色应导致整组被拒。");

            var unchanged = await ReadAsync(admin, url);
            Selected(unchanged, teacher);
            Require(Version(unchanged) == before, "失败操作不能推进账号版本。");
            Console.WriteLine("PASS #09 越权读写、伪造管理员、缺令牌和未知角色均被拒，原集合与版本不变");
            using var granted = await SubmitAsync(admin, link, grantForm,
                ("roleIds", teacher), ("roleIds", assistant));
            Require(granted.StatusCode == HttpStatusCode.SeeOther && granted.Headers.Location?.OriginalString == link,
                $"分配角色应回到该用户授权页，实际 {(int)granted.StatusCode}。");
            Require((await ReadAsync(member, "/batches")).Contains("查询批次"), "原会话应能进入真实批次管理页。");
            await ExpectGetAsync(member, "/topics/new", HttpStatusCode.OK);
            var grantedPage = await ReadAsync(admin, link);
            Selected(grantedPage, teacher, assistant);
            using var stale = await SubmitAsync(admin, url, grantForm);
            Require(stale.StatusCode == HttpStatusCode.Conflict, "旧版本不能覆盖新授权。");
            var latest = await ReadAsync(admin, url);
            Selected(latest, teacher, assistant);
            Require(Version(latest) == Version(grantedPage), "旧版本写入冲突不能推进版本。");
            Console.WriteLine("PASS #09 旧版本覆盖返回 409，双角色集合与版本未变");
            using var oldBatchForm = await member.GetAsync("/batches/new");
            oldBatchForm.EnsureSuccessStatusCode();
            var oldToken = await TokenAsync(oldBatchForm);

            using var revoked = await SubmitAsync(admin, url, new RoleForm(token, Version(grantedPage)), ("roleIds", teacher));
            Require(revoked.StatusCode == HttpStatusCode.SeeOther, "移除第二角色应成功。");
            await ExpectGetAsync(member, "/batches", HttpStatusCode.Forbidden);
            using var oldPost = await SubmitAsync(member, "/batches", new RoleForm(oldToken, null),
                ("SchoolYear", "2399"), ("WishLimit", "3"), ("RegStart", "2399-01-01T08:30"),
                ("RegEnd", "2399-02-01T08:30"), ("ReviewStart", "2399-02-01T08:30"), ("ReviewEnd", "2399-03-01T08:30"));
            Require(oldPost.StatusCode == HttpStatusCode.Forbidden, "撤权后旧页面提交应被拒绝。");
            await ExpectGetAsync(member, "/topics/new", HttpStatusCode.OK);
            var final = await ReadAsync(admin, url);
            Selected(final, teacher);
            Require(timer.Elapsed < TimeSpan.FromMinutes(5), "页面授权验收超过五分钟。");
            Console.WriteLine($"PASS #09 {start:O} PID {Environment.ProcessId} {timer.Elapsed.TotalSeconds:F2}s 批次 403→200→403，旧 POST 403，教师发布页持续 200");

            var current = Version(final);
            var account = await new SqlAccountAuthStore(connectionString).FindLoginAsync(login, default);
            Require(account != null && endpoint == $"/users/{account.Account.Id}/", "仅验证本轮独立账号。");
            var id = account!.Account.Id;
            try
            {
                await new SqlUserStore(connectionString).SaveRolesAsync(new(id, account.SessionVersion),
                    id, Convert.FromHexString(current), [long.Parse(assistant)], default);
                throw new InvalidOperationException("无权用户不得直接调用过程给自己授权。");
            }
            catch (UserOperationException ex) when (ex.Failure == UserFailure.Forbidden) { }
            Require(Version(await ReadAsync(admin, url)) == current, "过程拒绝后版本应保持不变。");
            Console.WriteLine("PASS #09 受限数据库过程拒绝普通账号自行授权");
        }
        finally
        {
            using var disabled = await ChangeAsync(admin, endpoint + "disable", token, Version(await ReadAsync(admin, query)));
            Require(disabled.StatusCode == HttpStatusCode.SeeOther, "停用本轮独立账号失败。");
            await SavePermissionsAsync(admin, permissions, await ReadFormAsync(admin, permissions));
            await SetRoleAsync(admin, role + "/edit", await ReadFormAsync(admin, role + "/edit"), name, false);
            Console.WriteLine("PASS #09 已停用独立账号、清空并停用本轮角色");
        }
    }

    private static void Selected(string html, params string[] expected)
    {
        var selected = Regex.Matches(html, """name="roleIds" value="(\d+)"[^>]*checked""")
            .Select(match => match.Groups[1].Value).ToHashSet();
        Require(selected.SetEquals(expected), "授权页勾选的角色集合应与保存的集合一致。");
    }
}
