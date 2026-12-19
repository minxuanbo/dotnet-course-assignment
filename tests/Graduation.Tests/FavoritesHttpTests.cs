using System.Net;
using System.Text.RegularExpressions;
using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Application.Batches;
using Graduation.Application.Favorites;
using Graduation.Application.Topics;
using Graduation.Infrastructure.Applications;
using Graduation.Infrastructure.Authentication;
using Graduation.Infrastructure.Batches;
using Graduation.Infrastructure.Favorites;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static AuthHttpClient;
using static DiscoveryHttpTests;
using WebProgram = Graduation.Web.Program;

internal static class FavoritesHttpTests
{
    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var page = await client.GetAsync("/me/favorites");
        Require(page.StatusCode == HttpStatusCode.Redirect && page.Headers.Location?.AbsolutePath == "/login",
            $"匿名访问我的收藏应跳转登录，实际为 {(int)page.StatusCode}。");
        foreach (var action in new[] { "favorite", "unfavorite" })
        {
            using var post = await client.PostAsync($"/topics/1/{action}", null);
            Require(post.StatusCode == HttpStatusCode.Unauthorized,
                $"匿名{action}应返回 401，实际 {(int)post.StatusCode}。");
        }
        Console.WriteLine("PASS 匿名读取收藏列表跳转登录，匿名收藏或取消收藏返回 401");
    }

    public static async Task OfflineAsync()
    {
        CheckMigrationPlan();
        var accounts = new MenuHttpTests.MenuAccounts();
        var topics = new FakeTopicStore();
        topics.Add(101, "先收藏再取消");
        for (var i = 1; i <= 12; i++)
            topics.Add(200 + i, $"分页收藏 {i:D2}");
        topics.Add(301, "不能收藏的撤回题", withdrawn: true);
        topics.Add(302, "收藏后撤回题");
        topics.Add(999, "他人秘密收藏");
        var favorites = new FakeFavoriteStore(topics);
        favorites.Seed(2, 999);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name,
            EnvironmentName = "Production"
        });
        builder.Configuration["ConnectionStrings:Graduation"] = null;
        builder.Logging.ClearProviders();
        builder.Host.ConfigureContainer<IServiceCollection>((_, services) => services
            .AddSingleton<IAccountAuthStore>(accounts)
            .AddSingleton<ITopicStore>(topics)
            .AddSingleton<IFavoriteStore>(favorites));
        await using var app = WebProgram.Build(builder);
        app.Urls.Add("https://127.0.0.1:0");
        await app.StartAsync();
        var address = new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri;

        using var student = Create(address);
        using var studentLogin = await SignInAsync(student, "student", accounts.Password);
        Require(studentLogin.Headers.Location?.OriginalString == "/workspace", "学生未正常登录。");
        var workspace = await ReadAsync(student, "/workspace");
        Require(workspace.Contains("href=\"/me/favorites\""), "学生导航缺少我的收藏入口。");
        var empty = await ReadAsync(student, "/me/favorites");
        Require(empty.Contains("暂无收藏") && empty.Contains("共 0 条") && empty.Contains("action=\"/me/favorites\""),
            "初始收藏清单应显示检索、分页总数和空态。");
        Console.WriteLine("PASS #38 学生导航显示我的收藏入口，空清单显示检索与空态");

        using var detailResponse = await student.GetAsync("/topics/101");
        var detail = await HtmlAsync(detailResponse);
        var token = await TokenAsync(detailResponse);
        Require(detailResponse.StatusCode == HttpStatusCode.OK && detail.Contains("收藏课题")
            && detail.Contains("action=\"/topics/101/favorite\"") && detail.Contains("已报名 0 人 · 已通过 0 / 1 · 剩余 1 人"),
            "课题详情应提供收藏入口且初始报名人数不变。");
        Require(!detail.Contains("id=\"apply\"") && !detail.Contains("form=\"apply\""),
            "没有报名权限时不应渲染报名表单或对应的提交按钮。");
        using var noToken = await student.PostAsync("/topics/101/favorite", null);
        Require(noToken.StatusCode == HttpStatusCode.BadRequest && favorites.Count(1, 101) == 0,
            "缺少防伪令牌不能写入收藏。");
        using var added = await PostFavoriteAsync(student, 101, true, token, "https://example.invalid");
        Require(added.StatusCode == HttpStatusCode.SeeOther && added.Headers.Location?.OriginalString == "/topics/101",
            "外部 returnTo 不得作为收藏后跳转地址。");
        using var duplicateToFavorites = await PostFavoriteAsync(student, 101, true, token, "favorites");
        using var duplicateAgain = await PostFavoriteAsync(student, 101, true, token);
        Require(duplicateToFavorites.StatusCode == HttpStatusCode.SeeOther
            && duplicateToFavorites.Headers.Location?.OriginalString == "/me/favorites"
            && duplicateAgain.StatusCode == HttpStatusCode.SeeOther && favorites.Count(1, 101) == 1,
            "重复收藏应幂等并保持一行。");
        var favoritedDetail = await ReadAsync(student, "/topics/101");
        Require(favoritedDetail.Contains("action=\"/topics/101/unfavorite\"") && favoritedDetail.Contains("取消收藏"),
            "已收藏课题的详情应显示取消收藏入口。");
        var oneFavorite = await ReadAsync(student, "/me/favorites");
        Require(oneFavorite.Contains("先收藏再取消") && oneFavorite.Contains("共 1 条")
            && oneFavorite.Contains("name=\"returnTo\" value=\"favorites\""), "个人清单未显示已收藏课题或取消后的返回目标。");
        using var cancelled = await PostFavoriteAsync(student, 101, false, token, "favorites");
        Require(cancelled.StatusCode == HttpStatusCode.SeeOther
            && cancelled.Headers.Location?.OriginalString == "/me/favorites" && favorites.Count(1, 101) == 0,
            "从个人清单取消收藏后应回到清单且删除记录。");
        Console.WriteLine("PASS #38 详情收藏、取消收藏、防伪、重复幂等及站内跳转");

        foreach (var id in Enumerable.Range(1, 12).Select(i => 200L + i))
        {
            using var response = await PostFavoriteAsync(student, id, true, token);
            Require(response.StatusCode == HttpStatusCode.SeeOther && response.Headers.Location?.OriginalString == $"/topics/{id}",
                $"收藏课题 {id} 失败，实际 {(int)response.StatusCode}。");
        }
        var counts = await ReadAsync(student, "/topics/201");
        Require(counts.Contains("已报名 0 人 · 已通过 0 / 1 · 剩余 1 人"),
            "收藏 12 题不得占用报名人数、通过人数或课题名额。");
        var firstPage = await ReadAsync(student, "/me/favorites?q=" + Uri.EscapeDataString("分页收藏") + "&pageSize=10");
        var next = Link(firstPage, "下一页");
        Require(firstPage.Contains("共 12 条") && RowCount(firstPage) == 10
            && next.Contains("pageSize=10", StringComparison.OrdinalIgnoreCase),
            "收藏清单每页 10 条时应显示总数、10 条记录和保留筛选的下一页。");
        var secondPage = await ReadAsync(student, next);
        Require(secondPage.Contains("共 12 条") && secondPage.Contains("第 2 页") && secondPage.Contains("上一页")
            && !secondPage.Contains("下一页") && RowCount(secondPage) == 2,
            "收藏清单末页应显示剩余 2 条并保留总数。");
        var searched = await ReadAsync(student, "/me/favorites?q=" + Uri.EscapeDataString("分页收藏 12"));
        Require(searched.Contains("共 1 条") && searched.Contains("分页收藏 12"), "收藏检索未按题名筛选。");
        var noMatch = await ReadAsync(student, "/me/favorites?q=" + Uri.EscapeDataString("不存在收藏"));
        Require(noMatch.Contains("共 0 条") && noMatch.Contains("没有符合条件的记录") && noMatch.Contains("清空筛选"),
            "收藏检索无结果时应显示空态与清空筛选。");
        var beyond = await ReadAsync(student, "/me/favorites?q=" + Uri.EscapeDataString("分页收藏") + "&page=3&pageSize=10");
        Require(beyond.Contains("共 12 条") && beyond.Contains("没有符合条件的记录"), "超出末页应保留匹配总数并显示空态。");
        foreach (var invalid in new[]
                 {
                     "/me/favorites?pageSize=11", "/me/favorites?page=0", "/me/favorites?page=abc",
                     "/me/favorites?q=" + new string('字', 121)
                 })
        {
            using var response = await student.GetAsync(invalid);
            Require(response.StatusCode == HttpStatusCode.BadRequest, $"无效收藏查询 {invalid} 应返回 400。");
        }
        Console.WriteLine("PASS #38 收藏检索、10+2 分页、末页空态、总数及非法分页拒绝");

        using var publishBeforeWithdraw = await PostFavoriteAsync(student, 302, true, token);
        Require(publishBeforeWithdraw.StatusCode == HttpStatusCode.SeeOther && favorites.Count(1, 302) == 1,
            "撤回前应可收藏课题。");
        topics.Withdraw(302);
        var withdrawnList = await ReadAsync(student, "/me/favorites?q=" + Uri.EscapeDataString("收藏后撤回题"));
        Require(withdrawnList.Contains("<span class=\"Withdrawn\">已撤回</span>") && withdrawnList.Contains("不能报名")
            && !withdrawnList.Contains("href=\"/topics/302\"") && withdrawnList.Contains("action=\"/topics/302/unfavorite\""),
            "收藏中的撤回题须保留并标明已撤回、不能报名且不提供详情入口。");
        using var withdrawnDetail = await student.GetAsync("/topics/302");
        Require(withdrawnDetail.StatusCode == HttpStatusCode.Forbidden, "学生不得直访已撤回课题详情。");
        using var withdrawnAdd = await PostFavoriteAsync(student, 301, true, token);
        Require(withdrawnAdd.StatusCode == HttpStatusCode.Conflict, "未收藏的已撤回课题不能新增收藏。");
        Console.WriteLine("PASS #38 已撤回收藏题标明状态、不能报名且不能新增收藏");

        var forged = await ReadAsync(student, "/me/favorites?studentId=2&userId=2&pageSize=50");
        Require(!forged.Contains("他人秘密收藏"), "收藏清单不得通过伪造身份参数查看他人记录。");
        using var admin = Create(address);
        using var teacher = Create(address);
        using var adminLogin = await SignInAsync(admin, "admin", accounts.Password);
        using var teacherLogin = await SignInAsync(teacher, "teacher", accounts.Password);
        foreach (var client in new[] { admin, teacher })
        {
            using var deniedRead = await client.GetAsync("/me/favorites");
            using var workspacePage = await client.GetAsync("/workspace");
            var staffToken = await TokenAsync(workspacePage);
            using var deniedWrite = await PostFavoriteAsync(client, 201, true, staffToken);
            Require(deniedRead.StatusCode == HttpStatusCode.Forbidden && deniedWrite.StatusCode == HttpStatusCode.Forbidden,
                "无收藏权限的管理员和教师不得读取或写入收藏。");
        }
        favorites.Forbidden = true;
        using var expired = await student.GetAsync("/me/favorites");
        Require(expired.StatusCode == HttpStatusCode.Forbidden, "收藏存储过程拒绝失效会话时页面应返回 403。");
        favorites.Forbidden = false;
        Console.WriteLine("PASS #38 禁止查询他人收藏，无权限账号读写 403，失效会话 403");
    }

    public static async Task RunSqlAsync(string secretPath)
    {
        var secrets = AuthSecrets.Read(secretPath);
        var config = GraduationSqlConnection.ForCourseDatabase(secrets.ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "收藏验收只使用 Graduation_Test。");
        var (host, address, _) = await TopicHttpTests.StartAsync(secretPath);
        await using var app = host;

        using var admin = Create(address);
        using var lead = Create(address);
        using var adminLogin = await SignInAsync(admin, "admin", secrets.Passwords["admin"]);
        using var leadLogin = await SignInAsync(lead, "T01", secrets.Passwords["T01"]);
        Require(adminLogin.StatusCode == HttpStatusCode.SeeOther && adminLogin.Headers.Location?.OriginalString == "/workspace"
            && leadLogin.StatusCode == HttpStatusCode.SeeOther && leadLogin.Headers.Location?.OriginalString == "/workspace",
            "收藏 TEST 验收前置：admin、T01 已启用且 MustChangePassword=0。");

        var auth = new SqlAccountAuthStore(config.ConnectionString);
        var adminAccount = (await auth.FindLoginAsync("admin", default))!;
        var leadAccount = (await auth.FindLoginAsync("T01", default))!;
        var adminKey = new SessionKey(adminAccount.Account.Id, adminAccount.SessionVersion);
        var leadKey = new SessionKey(leadAccount.Account.Id, leadAccount.SessionVersion);

        var batches = new SqlBatchStore(config.ConnectionString);
        short year = 0;
        for (short candidate = 3838; candidate <= 3937; candidate++)
        {
            if ((await batches.ReadAsync(adminKey, null, candidate, 0, 10, default)).Total == 0)
            {
                year = candidate;
                break;
            }
        }
        Require(year != 0, "3838–3937 学年均已占用，无法创建收藏验收批次。");
        var start = new DateTime(2020, 1, 1);
        var regEnd = new DateTime(2099, 1, 1);
        await batches.SaveAsync(adminKey, null, null,
            new BatchSettings(year, start, regEnd, regEnd, new DateTime(2099, 12, 31), 1), default);
        var batch = (await batches.ReadAsync(adminKey, null, year, 0, 10, default)).Batches.Single();
        await batches.SetRegistrationAsync(adminKey, batch.Id, batch.Version, true, default);
        Console.WriteLine($"#38 独立学年 {year}，批次 {batch.Id}，WishLimit=1，报名已开启。");

        var marker = "fixture38-" + Guid.NewGuid().ToString("N")[..12];
        var yearLabel = $"{year}–{year + 1} 学年";
        var topics = new List<string>();
        for (var i = 1; i <= 13; i++)
            topics.Add(await InvitationHttpTests.PublishAsync(lead, $"{marker}-{i:D2}", yearLabel, "软件工程", quota: 1));
        Require(topics.Distinct().Count() == 13, "13 道收藏验收课题编号必须独立。");

        using var studentA = Create(address);
        using var studentB = Create(address);
        var loginA = marker + "-A";
        var loginB = marker + "-B";
        await SeveralTopicsHttpTests.NewStudentAsync(admin, studentA, loginA, "软件工程");
        await SeveralTopicsHttpTests.NewStudentAsync(admin, studentB, loginB, "软件工程");
        var accountA = (await auth.FindLoginAsync(loginA, default))!;
        var accountB = (await auth.FindLoginAsync(loginB, default))!;
        var keyA = new SessionKey(accountA.Account.Id, accountA.SessionVersion);
        var keyB = new SessionKey(accountB.Account.Id, accountB.SessionVersion);
        var favorites = new SqlFavoriteStore(config.ConnectionString);
        var applications = new SqlApplicationStore(config.ConnectionString);
        Console.WriteLine($"#38 标记 {marker}，独立学生 {loginA}/{loginB}，课题 {string.Join(",", topics.Select(Id))}。");

        var emptyB = await ReadAsync(studentB, "/me/favorites");
        Require(emptyB.Contains("暂无收藏") && emptyB.Contains("共 0 条"), "新学生的收藏清单应为空。");

        using var firstDetailResponse = await studentA.GetAsync(topics[0]);
        var firstDetail = await HtmlAsync(firstDetailResponse);
        var tokenA = await TokenAsync(firstDetailResponse);
        Require(firstDetailResponse.StatusCode == HttpStatusCode.OK && firstDetail.Contains("收藏课题")
            && firstDetail.Contains("已报名 0 人 · 已通过 0 / 1 · 剩余 1 人"), "课题详情缺少收藏入口或初始计数异常。");
        using var noToken = await studentA.PostAsync(topics[0] + "/favorite", null);
        Require(noToken.StatusCode == HttpStatusCode.BadRequest, "收藏写入必须携带防伪令牌。");
        using var added = await PostFavoriteAsync(studentA, Id(topics[0]), true, tokenA, "https://example.invalid");
        Require(added.StatusCode == HttpStatusCode.SeeOther && added.Headers.Location?.OriginalString == topics[0],
            "收藏成功应忽略外部 returnTo 并回到原详情。");
        var duplicates = await Task.WhenAll(
            PostFavoriteAsync(studentA, Id(topics[0]), true, tokenA),
            PostFavoriteAsync(studentA, Id(topics[0]), true, tokenA));
        foreach (var duplicate in duplicates) duplicate.Dispose();
        Require(duplicates.All(r => r.StatusCode == HttpStatusCode.SeeOther), "并发重复收藏应全部幂等成功。");
        var one = await favorites.MineAsync(keyA, new FavoriteFilter(Q: $"{marker}-01"), default);
        Require(one.Total == 1 && one.Rows.Single().TopicId == Id(topics[0]), "并发重复收藏只能保留一行。");
        var favoritedDetail = await ReadAsync(studentA, topics[0]);
        Require(favoritedDetail.Contains("取消收藏") && favoritedDetail.Contains($"/topics/{Id(topics[0])}/unfavorite"),
            "已收藏详情应显示取消收藏。");

        for (var i = 1; i < 12; i++)
        {
            using var response = await PostFavoriteAsync(studentA, Id(topics[i]), true, tokenA);
            Require(response.StatusCode == HttpStatusCode.SeeOther, $"收藏课题 {i + 1} 失败。");
        }
        var firstPage = await ReadAsync(studentA, $"/me/favorites?q={Uri.EscapeDataString(marker)}&pageSize=10");
        var next = Link(firstPage, "下一页");
        Require(firstPage.Contains("共 12 条") && RowCount(firstPage) == 10
            && next.Contains("pageSize=10", StringComparison.OrdinalIgnoreCase), "收藏 12 题后首页应为 10 条并保留分页。");
        var secondPage = await ReadAsync(studentA, next);
        Require(secondPage.Contains("共 12 条") && secondPage.Contains("第 2 页") && RowCount(secondPage) == 2,
            "收藏第二页应为 2 条。");
        var search = await ReadAsync(studentA, $"/me/favorites?q={Uri.EscapeDataString(marker + "-12")}");
        Require(search.Contains("共 1 条") && search.Contains(marker + "-12"), "收藏题名检索未命中。");
        var noMatch = await ReadAsync(studentA, $"/me/favorites?q={Uri.EscapeDataString(marker + "-missing")}");
        Require(noMatch.Contains("共 0 条") && noMatch.Contains("没有符合条件的记录"), "收藏检索无结果应显示空态。");
        var beforeApply = await ReadAsync(studentA, topics[0]);
        Require(beforeApply.Contains("已报名 0 人 · 已通过 0 / 1 · 剩余 1 人"),
            "收藏不得改变课题报名、通过人数和剩余名额。");
        Console.WriteLine("PASS #38 同生同题唯一且幂等，12 题分页 10+2、检索、空态与人数不变");

        using var apply = await PostFormAsync(studentA, topics[0] + "/applications", tokenA,
            ("Statement", "收藏不占志愿"));
        Require(apply.StatusCode == HttpStatusCode.SeeOther && apply.Headers.Location?.OriginalString == "/me/applications",
            "收藏 12 题后仍可提交首份报名。");
        using var secondApply = await PostFormAsync(studentA, topics[1] + "/applications", tokenA,
            ("Statement", "第二份应受 L=1 限制"));
        Require(secondApply.StatusCode == HttpStatusCode.Conflict
            && (await HtmlAsync(secondApply)).Contains("待审志愿已达上限"),
            "L=1 时第二份报名仍应被志愿上限拒绝，证明收藏不占志愿。");
        var beforeCancel = (await applications.MineAsync(keyA,
            new ApplicationFilter(Year: year, Q: $"{marker}-01"), default)).Rows.Single();
        var countsBefore = await ReadAsync(studentA, topics[0]);
        Require(countsBefore.Contains("已报名 1 人 · 已通过 0 / 1 · 剩余 1 人"), "报名后课题计数不符。");
        using var cancelled = await PostFavoriteAsync(studentA, Id(topics[0]), false, tokenA, "favorites");
        using var cancelAgain = await PostFavoriteAsync(studentA, Id(topics[0]), false, tokenA, "favorites");
        Require(cancelled.StatusCode == HttpStatusCode.SeeOther
            && cancelled.Headers.Location?.OriginalString == "/me/favorites"
            && cancelAgain.StatusCode == HttpStatusCode.SeeOther, "取消收藏应幂等并回到个人清单。");
        var afterCancel = (await applications.MineAsync(keyA,
            new ApplicationFilter(Year: year, Q: $"{marker}-01"), default)).Rows.Single();
        Require(afterCancel.Id == beforeCancel.Id && afterCancel.Version.SequenceEqual(beforeCancel.Version)
            && afterCancel.State == beforeCancel.State && afterCancel.SubmittedAt == beforeCancel.SubmittedAt
            && afterCancel.Statement == beforeCancel.Statement, "取消收藏不得改变报名记录或其版本。");
        var countsAfter = await ReadAsync(studentA, topics[0]);
        Require(countsAfter.Contains("已报名 1 人 · 已通过 0 / 1 · 剩余 1 人"), "取消收藏不得改变报名计数或名额。");
        var afterCancelList = await ReadAsync(studentA, $"/me/favorites?q={Uri.EscapeDataString(marker)}&pageSize=20");
        Require(afterCancelList.Contains("共 11 条") && !afterCancelList.Contains($"/topics/{Id(topics[0])}/unfavorite"),
            "取消后收藏总数应减一。");
        Console.WriteLine("PASS #38 收藏不占志愿或名额，取消收藏不改报名编号、版本、状态和计数");

        using var detailB = await studentB.GetAsync(topics[12]);
        var tokenB = await TokenAsync(detailB);
        using var favoriteB = await PostFavoriteAsync(studentB, Id(topics[12]), true, tokenB);
        Require(favoriteB.StatusCode == HttpStatusCode.SeeOther, "学生 B 收藏独立课题失败。");
        var listA = await ReadAsync(studentA,
            $"/me/favorites?studentId={keyB.UserId}&userId={keyB.UserId}&q={Uri.EscapeDataString(marker)}&pageSize=20");
        var listB = await ReadAsync(studentB,
            $"/me/favorites?studentId={keyA.UserId}&userId={keyA.UserId}&q={Uri.EscapeDataString(marker)}&pageSize=20");
        Require(listA.Contains("共 11 条") && !listA.Contains(marker + "-13")
            && listB.Contains("共 1 条") && listB.Contains(marker + "-13") && !listB.Contains(marker + "-02"),
            "两名学生只能看到各自收藏，伪造身份参数不得越权。");
        Console.WriteLine("PASS #38 学生 A/B 收藏清单相互隔离，伪造 studentId 无效");

        using var leadDetail = await lead.GetAsync(topics[11]);
        var leadHtml = await HtmlAsync(leadDetail);
        var tokenLead = await TokenAsync(leadDetail);
        using var withdrawn = await PostFormAsync(lead, topics[11] + "/withdraw", tokenLead,
            ("Version", TopicChangeHttpTests.Version(leadHtml)), ("Reason", "收藏验收撤题"), ("Confirmed", "true"));
        Require(withdrawn.StatusCode == HttpStatusCode.SeeOther, "教师撤回收藏课题失败。");
        var withdrawnList = await ReadAsync(studentA,
            $"/me/favorites?q={Uri.EscapeDataString(marker + "-12")}");
        Require(withdrawnList.Contains("已撤回") && withdrawnList.Contains("不能报名")
            && !withdrawnList.Contains($"href=\"{topics[11]}\"")
            && withdrawnList.Contains($"/topics/{Id(topics[11])}/unfavorite"),
            "撤回题应保留在收藏中，标明已撤回且不能报名，不提供详情入口。");
        using var withdrawnDetail = await studentA.GetAsync(topics[11]);
        using var withdrawApply = await PostFormAsync(studentA, topics[11] + "/applications", tokenA,
            ("Statement", "撤回题不可报名"));
        using var withdrawnFavorite = await PostFavoriteAsync(studentB, Id(topics[11]), true, tokenB);
        Require(withdrawnDetail.StatusCode == HttpStatusCode.Forbidden
            && withdrawApply.StatusCode == HttpStatusCode.Conflict
            && (await HtmlAsync(withdrawApply)).Contains("课题未发布或已撤回")
            && withdrawnFavorite.StatusCode == HttpStatusCode.Conflict,
            "已撤回题不能查看详情、不能报名、也不能首次收藏。");
        Console.WriteLine("PASS #38 已撤回收藏题标明状态、禁止详情与报名、首次收藏 409");

        using var teacherFavorites = await lead.GetAsync("/me/favorites");
        using var leadWorkspace = await lead.GetAsync("/workspace");
        var teacherToken = await TokenAsync(leadWorkspace);
        using var teacherWrite = await PostFavoriteAsync(lead, Id(topics[12]), true, teacherToken);
        Require(teacherFavorites.StatusCode == HttpStatusCode.Forbidden && teacherWrite.StatusCode == HttpStatusCode.Forbidden,
            "无 favorite.manage 的教师读写收藏均应返回 403。");
        await ExpectForbiddenAsync(() => favorites.AddAsync(leadKey, Id(topics[12]), default));
        await ExpectForbiddenAsync(() => favorites.MineAsync(leadKey, new FavoriteFilter(), default));
        var stale = new SessionKey(keyA.UserId, keyA.Version - 1);
        await ExpectForbiddenAsync(() => favorites.IsFavoriteAsync(stale, Id(topics[12]), default));
        await ExpectForbiddenAsync(() => favorites.AddAsync(stale, Id(topics[12]), default));
        await ExpectForbiddenAsync(() => favorites.RemoveAsync(stale, Id(topics[12]), default));
        await ExpectForbiddenAsync(() => favorites.MineAsync(stale, new FavoriteFilter(), default));
        Console.WriteLine("PASS #38 教师页面 403，无权限和过期会话直调四个存储过程均返回 Forbidden");
    }

    private static void CheckMigrationPlan()
    {
        var plan = AuthDatabaseDeployment.Plan(Path.Combine(RepositoryRoot(), "database"), "Graduation_Test");
        var script = plan.Single(item => item.Name == "093-t38-favorites.sql");
        var sql = string.Join('\n', script.Batches.Select(batch => batch.Sql));
        Require(script.Batches.Length > 1 && script.Batches.Count(batch => batch.BindLogin) == 1
            && script.Batches[^1].BindLogin, "093 必须按 GO 分批且只在末批绑定 @AppLogin。");
        Require(sql.Contains("PRIMARY KEY (StudentId, TopicId)") && sql.Contains("REFERENCES dbo.Student(UserId)")
            && sql.Contains("REFERENCES dbo.Topic(Id)"), "Favorite 必须以学生和课题联合主键并分别引用两张基表。");
        Console.WriteLine("PASS #38 093 仅有末批绑定 @AppLogin，Favorite 联合主键及双外键完整");
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Graduation.sln")))
            directory = directory.Parent;
        Require(directory is not null, "找不到仓库根目录 Graduation.sln。");
        return directory!.FullName;
    }

    private static long Id(string topic) => long.Parse(topic.AsSpan("/topics/".Length));
    private static int RowCount(string html) =>
        Regex.Matches(html, "action=\"/topics/[0-9]+/unfavorite\"").Count;

    private static async Task<HttpResponseMessage> PostFavoriteAsync(HttpClient client, long topicId, bool favorite,
        string token, string? returnTo = null) =>
        await PostFormAsync(client, $"/topics/{topicId}/{(favorite ? "favorite" : "unfavorite")}", token,
            returnTo is null ? [] : [("returnTo", returnTo)]);

    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string url, string token,
        params (string Name, string Value)[] fields)
    {
        var pairs = fields.Select(field => KeyValuePair.Create(field.Name, field.Value))
            .Append(KeyValuePair.Create("__RequestVerificationToken", token));
        using var content = new FormUrlEncodedContent(pairs);
        return await client.PostAsync(url, content);
    }

    private static async Task ExpectForbiddenAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (FavoriteException error) when (error.Failure == FavoriteFailure.Forbidden)
        {
            return;
        }
        throw new InvalidOperationException("收藏存储过程应拒绝无权限或已过期的会话。");
    }

    private sealed class FakeFavoriteStore(FakeTopicStore topics) : IFavoriteStore
    {
        private readonly Lock gate = new();
        private readonly Dictionary<long, Dictionary<long, DateTime>> byStudent = [];
        private long ticks;
        public bool Forbidden { get; set; }

        public void Seed(long studentId, long topicId)
        {
            lock (gate) Entries(studentId)[topicId] = new DateTime(2026, 1, 1).AddTicks(++ticks);
        }

        public int Count(long studentId, long topicId)
        {
            lock (gate) return Entries(studentId).ContainsKey(topicId) ? 1 : 0;
        }

        public Task<bool> IsFavoriteAsync(SessionKey actor, long topicId, CancellationToken token)
        {
            Check();
            lock (gate) return Task.FromResult(Entries(actor.UserId).ContainsKey(topicId));
        }

        public Task AddAsync(SessionKey actor, long topicId, CancellationToken token)
        {
            Check();
            lock (gate)
            {
                var favorites = Entries(actor.UserId);
                if (favorites.ContainsKey(topicId)) return Task.CompletedTask;
                if (!topics.TryGet(topicId, out var details) || details.WithdrawnAt is not null)
                    throw new FavoriteException(FavoriteFailure.TopicUnavailable);
                favorites[topicId] = new DateTime(2026, 1, 1).AddTicks(++ticks);
            }
            return Task.CompletedTask;
        }

        public Task RemoveAsync(SessionKey actor, long topicId, CancellationToken token)
        {
            Check();
            lock (gate) Entries(actor.UserId).Remove(topicId);
            return Task.CompletedTask;
        }

        public Task<FavoriteList> MineAsync(SessionKey actor, FavoriteFilter filter, CancellationToken token)
        {
            Check();
            lock (gate)
            {
                var matches = Entries(actor.UserId)
                    .Select(pair => (TopicId: pair.Key, CreatedAt: pair.Value, Details: topics.Get(pair.Key)))
                    .Where(item => filter.Search.Length == 0
                        || item.Details.Topic.Title.Contains(filter.Search, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(item => item.CreatedAt).ThenByDescending(item => item.TopicId)
                    .Select(item => new FavoriteRow(item.TopicId, item.Details.Topic.Title, item.Details.Topic.Lead,
                        item.Details.Topic.Year, item.Details.WithdrawnAt is null ? "可报名" : "已撤回",
                        item.CreatedAt, item.Details.WithdrawnAt is not null))
                    .ToList();
                var rows = matches.Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToList();
                return Task.FromResult(new FavoriteList(filter, matches.Count, rows));
            }
        }

        private Dictionary<long, DateTime> Entries(long studentId)
        {
            if (!byStudent.TryGetValue(studentId, out var entries))
                byStudent[studentId] = entries = [];
            return entries;
        }

        private void Check()
        {
            if (Forbidden) throw new FavoriteException(FavoriteFailure.Forbidden);
        }
    }

    internal sealed class FakeTopicStore : ITopicStore
    {
        private readonly Dictionary<long, TopicDetails> topics = [];
        public long? LastSentInvitee { get; private set; }
        public long? LastRemovedInvitation { get; private set; }
        public byte[]? LastRemovedVersion { get; private set; }

        public void Add(long id, string title, bool withdrawn = false)
        {
            var start = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var end = new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            topics[id] = new TopicDetails(
                new TopicRow(id, title, "陈岚", "软件工程", 0, 0, 1, withdrawn ? "已撤回" : "可报名", 3838),
                "收藏测试简介", "收藏测试要求", start, end, start, end, null, false, null, null,
                withdrawn ? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) : null,
                withdrawn ? "陈岚" : null, withdrawn ? "方向调整" : null, null, null);
        }

        public void Withdraw(long id) =>
            topics[id] = topics[id] with
            {
                Topic = topics[id].Topic with { Status = "已撤回" },
                WithdrawnAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                WithdrawnBy = "陈岚", WithdrawReason = "方向调整"
            };

        public bool TryGet(long id, out TopicDetails details) => topics.TryGetValue(id, out details!);

        public TopicDetails Get(long id) => topics[id];

        public Task<TopicDetails> DetailsAsync(SessionKey actor, long id, CancellationToken token)
        {
            if (!topics.TryGetValue(id, out var details) || details.WithdrawnAt is not null)
                throw new TopicException(TopicFailure.Forbidden);
            return Task.FromResult(details);
        }

        public Task RespondAsync(SessionKey actor, long invitationId, byte[] version, bool accept, CancellationToken token) => throw new NotSupportedException();
        public Task LeaveJointAsync(SessionKey actor, long invitationId, byte[] version, CancellationToken token) => throw new NotSupportedException();
        public Task TransferLeadAsync(SessionKey actor, long topicId, long invitationId, byte[] invitationVersion, byte[] topicVersion, CancellationToken token) => throw new NotSupportedException();
        public Task RemoveJointAsync(SessionKey actor, long invitationId, byte[] version, CancellationToken token)
        {
            LastRemovedInvitation = invitationId;
            LastRemovedVersion = version.ToArray();
            return Task.CompletedTask;
        }
        public Task<InvitationInbox> InboxAsync(SessionKey actor, InboxQuery query, CancellationToken token) =>
            Task.FromResult(new InvitationInbox(query, 0, []));
        public Task SendInvitationAsync(SessionKey actor, long topicId, long inviteeId, CancellationToken token)
        {
            LastSentInvitee = inviteeId;
            return Task.CompletedTask;
        }
        public Task<InvitationList> InvitationsAsync(SessionKey actor, InvitationQuery query, CancellationToken token) => throw new NotSupportedException();
        public Task<TopicCatalog> BrowseAsync(SessionKey actor, TopicFilter filter, CancellationToken token)
        {
            var visible = topics.Values.Where(item => item.WithdrawnAt is null).Select(item => item.Topic).ToList();
            return Task.FromResult(new TopicCatalog(filter, [], [], [], [], visible.Count, visible.Take(filter.PageSize).ToList()));
        }
        public Task<EditableTopic> ReadEditAsync(SessionKey actor, long id, CancellationToken token) => throw new NotSupportedException();
        public Task<TopicOptions> OptionsAsync(SessionKey actor, CancellationToken token) => throw new NotSupportedException();
        public Task CloseAsync(SessionKey actor, long id, byte[] version, CancellationToken token) => throw new NotSupportedException();
        public Task WithdrawAsync(SessionKey actor, long id, byte[] version, string reason, CancellationToken token) => throw new NotSupportedException();
        public Task EditAsync(SessionKey actor, long id, byte[] version, TopicInput topic, CancellationToken token) => throw new NotSupportedException();
        public Task<long> PublishAsync(SessionKey actor, long batchId, TopicInput topic, CancellationToken token) => throw new NotSupportedException();
        public Task<Publication> ReadPublicationAsync(SessionKey actor, long id, CancellationToken token) => throw new NotSupportedException();
    }
}
