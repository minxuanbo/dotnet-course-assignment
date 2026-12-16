using System.Data;
using System.Net;
using System.Text.RegularExpressions;
using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Application.Topics;
using Graduation.Infrastructure.Applications;
using Graduation.Infrastructure.Authentication;
using Graduation.Infrastructure.Topics;
using Microsoft.Data.SqlClient;
using static AuthHttpClient;
using static DiscoveryHttpTests;

internal static class TransferLeadTests
{
    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var response = await client.PostAsync("/topics/1/invitations/1/transfer", null);
        Require(response.StatusCode == HttpStatusCode.Unauthorized,
            $"匿名移交主指导应返回 401，实际 {(int)response.StatusCode}。");
        Console.WriteLine("PASS 匿名移交主指导返回 401");
    }

    public static async Task RunSqlAsync(string path)
    {
        var secrets = AuthSecrets.Read(path);
        var config = GraduationSqlConnection.ForCourseDatabase(secrets.ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "主指导移交验收只允许 Graduation_Test。");
        var auth = new SqlAccountAuthStore(config.ConnectionString);
        var store = new SqlTopicStore(config.ConnectionString);
        var applications = new SqlApplicationStore(config.ConnectionString);

        var accounts = new LoginAccount[9];
        for (var index = 0; index < accounts.Length; index++)
            accounts[index] = (await auth.FindLoginAsync($"fixture48-{index}", default))
                ?? throw new InvalidOperationException($"缺少 fixture48-{index} 夹具账号。");
        Require(!accounts[7].Enabled, "fixture48-7 应为停用账号。");
        var keys = accounts.Select(account => new SessionKey(account.Account.Id, account.SessionVersion)).ToArray();
        var names = new string?[9];
        foreach (var index in new[] { 0, 1, 2, 3, 4, 5, 6, 8 })
            names[index] = (await auth.ReadSessionAsync(keys[index], default))?.DisplayName
                ?? throw new InvalidOperationException($"fixture48-{index} 无法读取启用会话。");

        var a = (await store.BrowseAsync(keys[0], new TopicFilter(Q: "移交验收甲题", PageSize: 20), default))
            .Rows.Single(row => row.Title == "移交验收甲题");
        var b = (await store.BrowseAsync(keys[3], new TopicFilter(Q: "移交验收乙题", PageSize: 20), default))
            .Rows.Single(row => row.Title == "移交验收乙题");
        var c = (await store.BrowseAsync(keys[0], new TopicFilter(Q: "移交验收自邀题", PageSize: 20), default))
            .Rows.Single(row => row.Title == "移交验收自邀题");
        var aList = await store.InvitationsAsync(keys[0], new(a.Id, false, "", 1, 50), default);
        var bList = await store.InvitationsAsync(keys[3], new(b.Id, false, "", 1, 50), default);
        var cList = await store.InvitationsAsync(keys[0], new(c.Id, false, "", 1, 50), default);
        var aJ1 = aList.Rows.Single(row => row.EmployeeNo == "fixture48-1");
        var aJ2 = aList.Rows.Single(row => row.EmployeeNo == "fixture48-2");
        var aWaiting = aList.Rows.Single(row => row.EmployeeNo == "fixture48-4");
        var bJ1 = bList.Rows.Single(row => row.EmployeeNo == "fixture48-1");
        var bL0 = bList.Rows.Single(row => row.EmployeeNo == "fixture48-0");
        var cSelf = cList.Rows.Single(row => row.EmployeeNo == "fixture48-0");
        var cDisabled = cList.Rows.Single(row => row.EmployeeNo == "fixture48-7");
        var cNoRespond = cList.Rows.Single(row => row.EmployeeNo == "fixture48-8");
        Require(aJ1.State == "Accepted" && aJ1.CanRemove && aJ2.State == "Accepted" && aJ2.CanRemove
            && aWaiting.State == "Waiting" && !aWaiting.CanRemove
            && bJ1.State == "Accepted" && bJ1.CanRemove && bL0.State == "Accepted" && bL0.CanRemove
            && cSelf.State == "Accepted" && !cSelf.CanRemove
            && cDisabled.State == "Accepted" && cDisabled.CanRemove
            && cNoRespond.State == "Accepted" && cNoRespond.CanRemove
            && aList.TopicVersion.Length == 8 && bList.TopicVersion.Length == 8 && cList.TopicVersion.Length == 8,
            "#48 夹具邀请状态、版本或 CanRemove 与预期不符。");
        var j1Original = await ReadInvitationAsync(store, keys[1], a.Title, aJ1.Id);
        var j2Original = await ReadInvitationAsync(store, keys[2], a.Title, aJ2.Id);
        var waitingOriginal = await ReadInvitationAsync(store, keys[4], a.Title, aWaiting.Id);
        var bJ1Original = await ReadInvitationAsync(store, keys[1], b.Title, bJ1.Id);
        var bL0Original = await ReadInvitationAsync(store, keys[0], b.Title, bL0.Id);
        var cSelfOriginal = await ReadInvitationAsync(store, keys[0], c.Title, cSelf.Id);

        var rosterBefore = await applications.RosterAsync(keys[0], a.Id, new ApplicationFilter(PageSize: 20), default);
        var approvedBefore = rosterBefore.Rows.Single(row => row.StudentNo == "fixture48-6");
        var resultBefore = await applications.ResultAsync(keys[6], default);
        Require(resultBefore is { State: "Approved", Title: "移交验收甲题" }
            && resultBefore.Lead == names[0] && resultBefore.Joint?.Contains(names[1]!) == true
            && resultBefore.Joint?.Contains(names[2]!) == true, "移交前学生录取记录或指导组不符。");
        var leadAdviseesBefore = await applications.AdviseesAsync(keys[0], new AdviseeFilter(Year: 2648, PageSize: 20), default);
        var j1AdviseesBefore = await applications.AdviseesAsync(keys[1], new AdviseeFilter(Year: 2648, PageSize: 20), default);
        Require(leadAdviseesBefore.Rows.Any(row => row.Title == a.Title && row.IsLead && row.StudentNo == "fixture48-6")
            && j1AdviseesBefore.Rows.Any(row => row.Title == a.Title && !row.IsLead && row.StudentNo == "fixture48-6"),
            "移交前主指导与联指的指导名单不符。");
        Require((await ReadTransfersAsync(config.ConnectionString, keys[0], a.Id)).Count == 0
            && (await ReadTransfersAsync(config.ConnectionString, keys[3], b.Id)).Count == 0
            && (await ReadTransfersAsync(config.ConnectionString, keys[0], c.Id)).Count == 0,
            "夹具初始不应含移交历史。");

        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        using var leadClient = await LoginAsync(address, "fixture48-0", password);
        using var joint1Client = await LoginAsync(address, "fixture48-1", password);
        using var joint2Client = await LoginAsync(address, "fixture48-2", password);
        using var leadBClient = await LoginAsync(address, "fixture48-3", password);
        using var leadBSecond = await LoginAsync(address, "fixture48-3", password);
        using var noSendClient = await LoginAsync(address, "fixture48-5", password);
        using var studentClient = await LoginAsync(address, "fixture48-6", password);
        var leadToken = await WorkspaceTokenAsync(leadClient);
        var joint1Token = await WorkspaceTokenAsync(joint1Client);
        var joint2Token = await WorkspaceTokenAsync(joint2Client);
        var leadBToken = await WorkspaceTokenAsync(leadBClient);
        var leadBSecondToken = await WorkspaceTokenAsync(leadBSecond);
        var noSendToken = await WorkspaceTokenAsync(noSendClient);

        var aHtml = await ReadAsync(leadClient, $"/topics/{a.Id}/invitations");
        var aJ1Form = TransferForm(aHtml, a.Id, aJ1.Id);
        var aJ2Form = TransferForm(aHtml, a.Id, aJ2.Id);
        Require(aJ1Form.InvitationVersion == Convert.ToHexString(aJ1.Version!)
            && aJ1Form.TopicVersion == Convert.ToHexString(aList.TopicVersion)
            && aJ2Form.InvitationVersion == Convert.ToHexString(aJ2.Version!)
            && aJ2Form.TopicVersion == aJ1Form.TopicVersion
            && RemoveVersion(aHtml, a.Id, aJ1.Id) == Convert.ToHexString(aJ1.Version!)
            && aHtml.Contains("<th scope=\"col\">操作</th>"),
            "邀请进度页的移交/移除表单或表头操作列不完整。");
        RequireNoAction(aHtml, a.Id, aWaiting, "等待中邀请不得显示移交或移除表单。");
        var cHtml = await ReadAsync(leadClient, $"/topics/{c.Id}/invitations");
        var cDisabledForm = TransferForm(cHtml, c.Id, cDisabled.Id);
        var cNoRespondForm = TransferForm(cHtml, c.Id, cNoRespond.Id);
        Require(cDisabledForm.TopicVersion == Convert.ToHexString(cList.TopicVersion)
            && cNoRespondForm.TopicVersion == cDisabledForm.TopicVersion,
            "自邀题移交表单版本不符。");
        RequireNoAction(cHtml, c.Id, cSelf, "主指导本人异常 Accepted 记录不得显示移交或移除表单。");

        using (var noSendPage = await noSendClient.GetAsync($"/topics/{a.Id}/invitations"))
        using (var noSendPost = await PostTransferAsync(noSendClient, a.Id, aJ1.Id,
            aJ1Form.InvitationVersion, aJ1Form.TopicVersion, noSendToken))
        using (var joint1Post = await PostTransferAsync(joint1Client, a.Id, aJ1.Id,
            aJ1Form.InvitationVersion, aJ1Form.TopicVersion, joint1Token))
        using (var joint2Post = await PostTransferAsync(joint2Client, a.Id, aJ1.Id,
            aJ1Form.InvitationVersion, aJ1Form.TopicVersion, joint2Token))
            Require(noSendPage.StatusCode == HttpStatusCode.Forbidden
                && noSendPost.StatusCode == HttpStatusCode.Forbidden
                && joint1Post.StatusCode == HttpStatusCode.Forbidden
                && joint2Post.StatusCode == HttpStatusCode.Forbidden,
                "无 invite.send 教师或非主指导不得移交。");
        Console.WriteLine("PASS 页面仅对有效联指显示操作，主指导本人/等待中无表单；无权限与非主指导被拒");

        var invalid = new
        {
            NoToken = await PostTransferStatusAsync(leadClient, a.Id, aJ1.Id,
                aJ1Form.InvitationVersion, aJ1Form.TopicVersion, null),
            Unconfirmed = await PostTransferStatusAsync(leadClient, a.Id, aJ1.Id,
                aJ1Form.InvitationVersion, aJ1Form.TopicVersion, leadToken, confirmed: false),
            BadInvitation = await PostTransferStatusAsync(leadClient, a.Id, aJ1.Id,
                "bad", aJ1Form.TopicVersion, leadToken),
            NonHexInvitation = await PostTransferStatusAsync(leadClient, a.Id, aJ1.Id,
                "000000000000000G", aJ1Form.TopicVersion, leadToken),
            BadTopic = await PostTransferStatusAsync(leadClient, a.Id, aJ1.Id,
                aJ1Form.InvitationVersion, "bad", leadToken),
            BadRemove = await PostRemoveStatusAsync(leadClient, a.Id, aJ1.Id, "000000000000000G", leadToken)
        };
        Require(invalid is { NoToken: HttpStatusCode.BadRequest, Unconfirmed: HttpStatusCode.BadRequest,
            BadInvitation: HttpStatusCode.BadRequest, NonHexInvitation: HttpStatusCode.BadRequest,
            BadTopic: HttpStatusCode.BadRequest, BadRemove: HttpStatusCode.BadRequest },
            $"非法版本、缺少确认或防伪令牌应返回 400：{invalid}。");

        using (var staleInvitation = await PostTransferAsync(leadClient, a.Id, aJ1.Id,
            "0000000000000000", aJ1Form.TopicVersion, leadToken))
        using (var staleTopic = await PostTransferAsync(leadClient, a.Id, aJ1.Id,
            aJ1Form.InvitationVersion, "0000000000000000", leadToken))
            Require(staleInvitation.StatusCode == HttpStatusCode.Conflict
                && staleTopic.StatusCode == HttpStatusCode.Conflict
                && (await HtmlAsync(staleInvitation)).Contains("课题或联指状态已变化")
                && (await HtmlAsync(staleTopic)).Contains("课题或联指状态已变化"),
                "陈旧邀请或课题 RV 应返回 409 和刷新提示。");
        await RequireLeadTransferChangedAsync(() => store.TransferLeadAsync(keys[0], a.Id, aJ1.Id,
            new byte[8], aList.TopicVersion, default), "SQL Store 陈旧邀请 RV 应映射为 LeadTransferChanged。");
        await RequireLeadTransferChangedAsync(() => store.TransferLeadAsync(keys[0], a.Id, aJ1.Id,
            aJ1.Version!, new byte[8], default), "SQL Store 陈旧课题 RV 应映射为 LeadTransferChanged。");
        var aAfterStale = await store.InvitationsAsync(keys[0], new(a.Id, false, "", 1, 50), default);
        RequireSameList(aList, aAfterStale, "陈旧 RV 失败必须完整回滚邀请列表和课题 RV。");
        Require((await ReadInvitationAsync(store, keys[1], a.Title, aJ1.Id)).Equals(j1Original)
            && (await ReadTransfersAsync(config.ConnectionString, keys[0], a.Id)).Count == 0,
            "陈旧 RV 失败不得改写邀请历史或写移交历史。");

        await using var db = new SqlConnection(config.ConnectionString);
        await db.OpenAsync();
        var codes = new
        {
            StaleInvitation = await CallTransferAsync(db, keys[0].UserId, keys[0].Version, a.Id, aJ1.Id, new byte[8], aList.TopicVersion),
            StaleTopic = await CallTransferAsync(db, keys[0].UserId, keys[0].Version, a.Id, aJ1.Id, aJ1.Version!, new byte[8]),
            ShortVersion = await CallTransferAsync(db, keys[0].UserId, keys[0].Version, a.Id, aJ1.Id, new byte[7], aList.TopicVersion),
            Waiting = await CallTransferAsync(db, keys[0].UserId, keys[0].Version, a.Id, aWaiting.Id, aWaiting.Version!, aList.TopicVersion),
            NonLead = await CallTransferAsync(db, keys[2].UserId, keys[2].Version, a.Id, aJ1.Id, aJ1.Version!, aList.TopicVersion),
            NoSend = await CallTransferAsync(db, keys[5].UserId, keys[5].Version, a.Id, aJ1.Id, aJ1.Version!, aList.TopicVersion),
            BadSession = await CallTransferAsync(db, keys[0].UserId, keys[0].Version + 1, a.Id, aJ1.Id, aJ1.Version!, aList.TopicVersion),
            Self = await CallTransferAsync(db, keys[0].UserId, keys[0].Version, c.Id, cSelf.Id, cSelf.Version!, cList.TopicVersion),
            Disabled = await CallTransferAsync(db, keys[0].UserId, keys[0].Version, c.Id, cDisabled.Id, cDisabled.Version!, cList.TopicVersion),
            NoRespond = await CallTransferAsync(db, keys[0].UserId, keys[0].Version, c.Id, cNoRespond.Id, cNoRespond.Version!, cList.TopicVersion)
        };
        Require(codes is { StaleInvitation: 51803, StaleTopic: 51803, ShortVersion: 51803, Waiting: 51803,
            NonLead: 51700, NoSend: 51700, BadSession: 51700, Self: 51803, Disabled: 51803, NoRespond: 51803 },
            $"过程错误号不符合访问 51700、目标/邀请/版本 51803：{codes}。");

        using (var disabled = await PostTransferAsync(leadClient, c.Id, cDisabled.Id,
            cDisabledForm.InvitationVersion, cDisabledForm.TopicVersion, leadToken))
        using (var noRespond = await PostTransferAsync(leadClient, c.Id, cNoRespond.Id,
            cNoRespondForm.InvitationVersion, cNoRespondForm.TopicVersion, leadToken))
        using (var self = await PostTransferAsync(leadClient, c.Id, cSelf.Id,
            Convert.ToHexString(cSelf.Version!), Convert.ToHexString(cList.TopicVersion), leadToken))
            Require(disabled.StatusCode == HttpStatusCode.Conflict
                && noRespond.StatusCode == HttpStatusCode.Conflict
                && self.StatusCode == HttpStatusCode.Conflict
                && (await HtmlAsync(disabled)).Contains("课题或联指状态已变化"),
                "停用、撤销 invite.respond 或现任主指导自邀目标应返回 409。");
        var cAfter = await store.InvitationsAsync(keys[0], new(c.Id, false, "", 1, 50), default);
        RequireSameList(cList, cAfter, "资格失败与自邀目标不得改变邀请或课题版本。");
        Require((await ReadInvitationAsync(store, keys[0], c.Title, cSelf.Id)).Equals(cSelfOriginal)
            && (await ReadTransfersAsync(config.ConnectionString, keys[0], c.Id)).Count == 0,
            "失败移交不得写历史或改写异常自邀记录。");
        var lockCode = await HoldWriteLockAndTransferAsync(config.ConnectionString, keys[0], c.Id,
            cDisabled.Id, cDisabled.Version!, cList.TopicVersion);
        Require(lockCode == 51001, $"写锁占用时移交应返回 51001，实际 {lockCode}。");
        Console.WriteLine("PASS 非法输入 400；陈旧双 RV 完整回滚 51803；停用/无响应权/自邀 409；写锁失败 51001");

        using var transfer = await PostTransferAsync(leadClient, a.Id, aJ1.Id,
            aJ1Form.InvitationVersion, aJ1Form.TopicVersion, leadToken);
        Require(transfer.StatusCode == HttpStatusCode.SeeOther
            && transfer.Headers.Location?.OriginalString == $"/topics/{a.Id}",
            $"主指导移交应返回 303 到课题详情，实际 {(int)transfer.StatusCode}。");
        var j1Ended = await ReadInvitationAsync(store, keys[1], a.Title, aJ1.Id);
        Require(j1Ended.State == "Ended" && j1Ended.SentAt == j1Original.SentAt
            && j1Ended.HandledAt == j1Original.HandledAt && j1Ended.EndedAt is not null
            && j1Ended.EndedBy == names[0] && j1Ended.EndReason == "移交主指导"
            && !j1Ended.Version.SequenceEqual(j1Original.Version),
            "移交须保留 SentAt/原 HandledAt，并写入 EndedAt/EndedBy/EndReason。");
        Require((await ReadInvitationAsync(store, keys[2], a.Title, aJ2.Id)).Equals(j2Original)
            && (await ReadInvitationAsync(store, keys[4], a.Title, aWaiting.Id)).Equals(waitingOriginal),
            "移交不得改写其他联指或等待中邀请。");
        var aAfterList = await store.InvitationsAsync(keys[1], new(a.Id, false, "", 1, 50), default);
        var aAfterTopic = (await store.BrowseAsync(keys[1], new TopicFilter(Q: a.Title, PageSize: 20), default)).Rows.Single();
        Require(!aAfterList.TopicVersion.SequenceEqual(aList.TopicVersion)
            && aAfterList.Rows.Single(row => row.Id == aJ1.Id).State == "Ended"
            && !aAfterList.Rows.Single(row => row.Id == aJ1.Id).CanRemove
            && aAfterList.Rows.Single(row => row.Id == aJ2.Id).State == "Accepted"
            && aAfterList.Rows.Single(row => row.Id == aJ2.Id).CanRemove
            && aAfterList.Rows.Single(row => row.Id == aWaiting.Id).State == "Waiting"
            && aAfterTopic.Lead == names[1] && aAfterTopic.Quota == a.Quota
            && aAfterTopic.Approved == a.Approved && aAfterTopic.Registered == a.Registered
            && aAfterTopic.Status == a.Status,
            "移交后新主指导、邀请状态或名额/录取计数不符。");

        var historyA = await ReadTransfersAsync(config.ConnectionString, keys[1], a.Id);
        Require(historyA.Count == 1, $"甲题移交历史应恰有 1 条，实际 {historyA.Count}。");
        var transferRow = historyA[0];
        var transferredUtc = DateTime.SpecifyKind(transferRow.TransferredAt, DateTimeKind.Utc);
        Require(transferRow.PreviousLeadId == keys[0].UserId && transferRow.PreviousLead == names[0]
            && transferRow.NewLeadId == keys[1].UserId && transferRow.NewLead == names[1]
            && transferRow.TransferredAt == j1Ended.EndedAt!.Value
            && Math.Abs((DateTime.UtcNow - transferredUtc).TotalMinutes) < 2,
            "LeadTransferHistory 前后人员或 UTC 时间不符。");

        using (var oldPage = await leadClient.GetAsync($"/topics/{a.Id}/invitations"))
        using (var oldTransfer = await PostTransferAsync(leadClient, a.Id, aJ1.Id,
            aJ1Form.InvitationVersion, aJ1Form.TopicVersion, leadToken))
        using (var oldRemove = await PostRemoveAsync(leadClient, a.Id, aJ2.Id,
            Convert.ToHexString(aJ2.Version!), leadToken))
            Require(oldPage.StatusCode == HttpStatusCode.Forbidden
                && oldTransfer.StatusCode == HttpStatusCode.Forbidden
                && oldRemove.StatusCode == HttpStatusCode.Forbidden,
                "旧主指导页面、旧移交表单和旧移除表单必须重验拒绝。");
        await RequireTopicForbiddenAsync(() => store.InvitationsAsync(keys[0], new(a.Id, false, "", 1, 20), default),
            "旧主指导不得再读取邀请进度。");
        await RequireTopicForbiddenAsync(() => store.DetailsAsync(keys[0], a.Id, default),
            "旧主指导不得再访问课题详情。");
        await RequireApplicationForbiddenAsync(() => applications.RosterAsync(keys[0], a.Id,
            new ApplicationFilter(PageSize: 20), default), "旧主指导不得再读取报名名单。");
        var oldBrowse = await store.BrowseAsync(keys[0], new TopicFilter(Q: a.Title, PageSize: 20), default);
        var oldAdvisees = await applications.AdviseesAsync(keys[0], new AdviseeFilter(Year: 2648, PageSize: 20), default);
        Require(oldBrowse.Total == 0 && !oldAdvisees.Topics.Any(topic => topic.Id == a.Id)
            && !oldAdvisees.Rows.Any(row => row.Title == a.Title),
            "旧主指导失去专属权后不得自动成为联指。");

        var newPage = await ReadAsync(joint1Client, $"/topics/{a.Id}/invitations");
        Require(TransferForm(newPage, a.Id, aJ2.Id).InvitationVersion == Convert.ToHexString(aJ2.Version!)
            && RemoveVersion(newPage, a.Id, aJ2.Id) == Convert.ToHexString(aJ2.Version!)
            && !newPage.Contains($"/topics/{a.Id}/invitations/{aJ1.Id}/transfer")
            && !newPage.Contains($"/topics/{a.Id}/invitations/{aJ1.Id}/remove"),
            "新主指导应可管理剩余联指，已结束邀请不再显示操作。");
        var newAdvisees = await applications.AdviseesAsync(keys[1], new AdviseeFilter(Year: 2648, PageSize: 20), default);
        Require(newAdvisees.Rows.Any(row => row.Title == a.Title && row.IsLead && row.StudentNo == "fixture48-6"),
            "新主指导应获得本题指导名单。");

        var rosterAfter = await applications.RosterAsync(keys[1], a.Id, new ApplicationFilter(PageSize: 20), default);
        var approvedAfter = rosterAfter.Rows.Single(row => row.StudentNo == "fixture48-6");
        Require(rosterAfter.Quota == rosterBefore.Quota && rosterAfter.Approved == rosterBefore.Approved
            && rosterAfter.Total == rosterBefore.Total
            && approvedAfter.State == approvedBefore.State && approvedAfter.Statement == approvedBefore.Statement
            && approvedAfter.SubmittedAt == approvedBefore.SubmittedAt
            && approvedAfter.Reviewer == approvedBefore.Reviewer
            && approvedAfter.ReviewedAt == approvedBefore.ReviewedAt
            && approvedAfter.Version.SequenceEqual(approvedBefore.Version),
            "移交不得改变名额、录取记录、审核人或历史办理人字段。");
        var resultAfter = await applications.ResultAsync(keys[6], default);
        Require(resultBefore is not null && resultAfter is not null && resultAfter.State == resultBefore.State
            && resultAfter.Title == resultBefore.Title && resultAfter.Lead == names[1]
            && resultAfter.Joint?.Contains(names[2]!) == true && resultAfter.Joint?.Contains(names[0]!) != true,
            "学生录取结果应显示新主指导且不把旧主指导列为联指。");
        var studentResultHtml = await ReadAsync(studentClient, "/me/result");
        Require(studentResultHtml.Contains($"<dt>主指导</dt><dd>{names[1]}</dd>")
            && studentResultHtml.Contains(names[2]!) && !studentResultHtml.Contains(names[0]!),
            "学生结果页指导组未同步更新。");
        Console.WriteLine("PASS 甲题移交成功；历史字段、UTC 历史、旧权收回、名额/录取/办理人及学生指导组正确");

        var bAfterA = await store.InvitationsAsync(keys[3], new(b.Id, false, "", 1, 50), default);
        RequireSameList(bList, bAfterA, "甲题移交不得改变乙题邀请关系或课题 RV。");
        var bAfterATopic = (await store.BrowseAsync(keys[3], new TopicFilter(Q: b.Title, PageSize: 20), default)).Rows.Single();
        Require(bAfterATopic.Lead == names[3] && bAfterATopic.Quota == b.Quota
            && bAfterATopic.Approved == b.Approved && bAfterATopic.Registered == b.Registered
            && (await ReadTransfersAsync(config.ConnectionString, keys[3], b.Id)).Count == 0,
            "乙题主指导、计数、邀请或历史受甲题移交影响。");
        await store.DetailsAsync(keys[1], b.Id, default);
        Console.WriteLine("PASS 甲题移交后乙题主指导、跨题关系和版本完全不受影响");

        var bHtml1 = await ReadAsync(leadBClient, $"/topics/{b.Id}/invitations");
        var bHtml2 = await ReadAsync(leadBSecond, $"/topics/{b.Id}/invitations");
        var bFormJ1 = TransferForm(bHtml1, b.Id, bJ1.Id);
        var bFormL0 = TransferForm(bHtml1, b.Id, bL0.Id);
        Require(bFormJ1 == TransferForm(bHtml2, b.Id, bJ1.Id)
            && bFormJ1.TopicVersion == bFormL0.TopicVersion,
            "乙题两个主指导会话应读取相同移交版本。");
        var race = await Task.WhenAll(
            PostTransferAsync(leadBClient, b.Id, bJ1.Id, bFormJ1.InvitationVersion, bFormJ1.TopicVersion, leadBToken),
            PostTransferAsync(leadBSecond, b.Id, bL0.Id, bFormL0.InvitationVersion, bFormL0.TopicVersion, leadBSecondToken));
        using var first = race[0];
        using var second = race[1];
        var successes = new[] { first, second }.Count(response => response.StatusCode == HttpStatusCode.SeeOther);
        var failures = new[] { first, second }.Count(response =>
            response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Conflict);
        Require(successes == 1 && failures == 1,
            $"并发移交给两个接任者应恰一方成功，实际 {(int)first.StatusCode} / {(int)second.StatusCode}。");
        var j1Won = first.StatusCode == HttpStatusCode.SeeOther;
        var winnerIndex = j1Won ? 1 : 0;
        var winnerInvitationId = j1Won ? bJ1.Id : bL0.Id;
        var loserInvitationId = j1Won ? bL0.Id : bJ1.Id;
        var winnerOriginal = j1Won ? bJ1Original : bL0Original;
        var winnerKey = keys[winnerIndex];
        var winnerTopic = (await store.BrowseAsync(winnerKey, new TopicFilter(Q: b.Title, PageSize: 20), default)).Rows.Single();
        var bAfterRace = await store.InvitationsAsync(winnerKey, new(b.Id, false, "", 1, 50), default);
        var winnerRow = bAfterRace.Rows.Single(row => row.Id == winnerInvitationId);
        var loserRow = bAfterRace.Rows.Single(row => row.Id == loserInvitationId);
        Require(winnerTopic.Lead == names[winnerIndex]
            && winnerRow.State == "Ended" && !winnerRow.CanRemove
            && loserRow.State == "Accepted" && loserRow.CanRemove,
            "并发移交后应只有胜出者为唯一主指导，另一接任者保留联指关系。");
        var winnerInbox = await ReadInvitationAsync(store, winnerKey, b.Title, winnerInvitationId);
        Require(winnerInbox.State == "Ended" && winnerInbox.SentAt == winnerOriginal.SentAt
            && winnerInbox.HandledAt == winnerOriginal.HandledAt && winnerInbox.EndedAt is not null
            && winnerInbox.EndedBy == names[3] && winnerInbox.EndReason == "移交主指导",
            "并发胜出邀请须保留原历史并记录结束办理人。");
        var historyB = await ReadTransfersAsync(config.ConnectionString, winnerKey, b.Id);
        Require(historyB.Count == 1 && historyB[0].PreviousLeadId == keys[3].UserId
            && historyB[0].PreviousLead == names[3] && historyB[0].NewLeadId == winnerKey.UserId
            && historyB[0].NewLead == names[winnerIndex] && historyB[0].TransferredAt == winnerInbox.EndedAt!.Value
            && Math.Abs((DateTime.UtcNow - DateTime.SpecifyKind(historyB[0].TransferredAt, DateTimeKind.Utc)).TotalMinutes) < 2,
            "并发移交历史的前后人员或 UTC 时间不符。");
        using (var oldBPage = await leadBClient.GetAsync($"/topics/{b.Id}/invitations"))
        using (var oldBPost = await PostTransferAsync(leadBClient, b.Id, loserInvitationId,
            j1Won ? bFormL0.InvitationVersion : bFormJ1.InvitationVersion, bFormJ1.TopicVersion, leadBToken))
            Require(oldBPage.StatusCode == HttpStatusCode.Forbidden && oldBPost.StatusCode == HttpStatusCode.Forbidden,
                "并发落败的旧主指导页面与旧表单应被重验拒绝。");
        await RequireTopicForbiddenAsync(() => store.DetailsAsync(keys[3], b.Id, default),
            "并发移交后旧主指导不得继续访问乙题。");
        var winnerClient = j1Won ? joint1Client : leadClient;
        var winnerPage = await ReadAsync(winnerClient, $"/topics/{b.Id}/invitations");
        Require(winnerPage.Contains(loserRow.EmployeeNo),
            "并发胜出的新主指导应可继续管理乙题剩余联指。");
        Console.WriteLine("PASS 乙题双接任者并发移交恰一方成功，始终唯一主指导，历史与旧表单重验正确");
    }

    private sealed record TransferInput(long InvitationId, string InvitationVersion, string TopicVersion);

    private sealed record LeadTransferRow(long Id, long PreviousLeadId, string PreviousLead,
        long NewLeadId, string NewLead, DateTime TransferredAt);

    private sealed record InvitationSnapshot(string State, DateTime SentAt, DateTime? HandledAt,
        DateTime? EndedAt, string? EndedBy, string? EndReason, byte[] Version)
    {
        public bool Equals(InvitationSnapshot? other) => other is not null && State == other.State
            && SentAt == other.SentAt && HandledAt == other.HandledAt && EndedAt == other.EndedAt
            && EndedBy == other.EndedBy && EndReason == other.EndReason && Version.SequenceEqual(other.Version);
        public override int GetHashCode() => HashCode.Combine(State, SentAt, HandledAt, EndedAt, EndedBy, EndReason);
    }

    private static async Task<InvitationSnapshot> ReadInvitationAsync(SqlTopicStore store, SessionKey actor,
        string title, long id)
    {
        var inbox = await store.InboxAsync(actor, new(title, 1, 50), default);
        var invitation = inbox.Rows.SingleOrDefault(row => row.Id == id)
            ?? throw new InvalidOperationException("邀请夹具行不存在于受邀人的邀请历史中。");
        return new(invitation.State, invitation.SentAt, invitation.HandledAt, invitation.EndedAt,
            invitation.EndedBy, invitation.EndReason, invitation.Version);
    }

    private static void RequireSameList(InvitationList before, InvitationList after, string message)
    {
        Require(before.Total == after.Total && before.TopicVersion.SequenceEqual(after.TopicVersion)
            && before.Rows.Count == after.Rows.Count, message);
        foreach (var old in before.Rows)
        {
            var current = after.Rows.SingleOrDefault(row => row.Id == old.Id);
            Require(current is not null && current.State == old.State && current.SentAt == old.SentAt
                && current.CanRemove == old.CanRemove && SameBytes(current.Version, old.Version), message);
        }
    }

    private static bool SameBytes(byte[]? left, byte[]? right) =>
        left is null ? right is null : right is not null && left.SequenceEqual(right);

    private static async Task<List<LeadTransferRow>> ReadTransfersAsync(string connection, SessionKey actor, long topicId)
    {
        await using var db = new SqlConnection(connection);
        await db.OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "dbo.TopicLeadTransfers";
        command.CommandType = CommandType.StoredProcedure;
        command.Parameters.Add("@UserId", SqlDbType.BigInt).Value = actor.UserId;
        command.Parameters.Add("@SessionVersion", SqlDbType.Int).Value = actor.Version;
        command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = topicId;
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<LeadTransferRow>();
        while (await reader.ReadAsync())
            rows.Add(new(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2),
                reader.GetInt64(3), reader.GetString(4), reader.GetDateTime(5)));
        return rows;
    }

    private static async Task<int> CallTransferAsync(SqlConnection db, long user, int sessionVersion,
        long topicId, long invitationId, byte[] invitationVersion, byte[] topicVersion)
    {
        await using var command = db.CreateCommand();
        command.CommandText = "dbo.TransferLead";
        command.CommandType = CommandType.StoredProcedure;
        command.Parameters.Add("@UserId", SqlDbType.BigInt).Value = user;
        command.Parameters.Add("@SessionVersion", SqlDbType.Int).Value = sessionVersion;
        command.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = topicId;
        command.Parameters.Add("@InvitationId", SqlDbType.BigInt).Value = invitationId;
        command.Parameters.Add("@InvitationVersion", SqlDbType.VarBinary, -1).Value = invitationVersion;
        command.Parameters.Add("@TopicVersion", SqlDbType.VarBinary, -1).Value = topicVersion;
        try
        {
            await command.ExecuteNonQueryAsync();
            return 0;
        }
        catch (SqlException error)
        {
            return error.Number;
        }
    }

    private static async Task<int> CallTransferAsync(string connection, long user, int sessionVersion,
        long topicId, long invitationId, byte[] invitationVersion, byte[] topicVersion)
    {
        await using var db = new SqlConnection(connection);
        await db.OpenAsync();
        return await CallTransferAsync(db, user, sessionVersion, topicId, invitationId,
            invitationVersion, topicVersion);
    }

    private static async Task<int> HoldWriteLockAndTransferAsync(string connection, SessionKey actor,
        long topicId, long invitationId, byte[] invitationVersion, byte[] topicVersion)
    {
        await using var holder = new SqlConnection(connection);
        await holder.OpenAsync();
        await using var transaction = (SqlTransaction)await holder.BeginTransactionAsync();
        await using (var command = new SqlCommand("""
            DECLARE @Result int;
            EXEC @Result = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
                @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
            SELECT @Result;
            """, holder, transaction))
        {
            var result = (int)(await command.ExecuteScalarAsync())!;
            Require(result >= 0, "测试连接未取得系统写锁。");
        }
        var code = await CallTransferAsync(connection, actor.UserId, actor.Version, topicId,
            invitationId, invitationVersion, topicVersion);
        await transaction.RollbackAsync();
        return code;
    }

    private static async Task<HttpClient> LoginAsync(Uri address, string login, string password)
    {
        var client = Create(address);
        using var response = await SignInAsync(client, login, password);
        Require(response.StatusCode == HttpStatusCode.SeeOther,
            $"{login} 登录失败，HTTP {(int)response.StatusCode}。");
        return client;
    }

    private static async Task<string> WorkspaceTokenAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/workspace");
        Require(response.IsSuccessStatusCode, "读取防伪令牌失败。");
        return await TokenAsync(response);
    }

    private static TransferInput TransferForm(string html, long topic, long invitation)
    {
        var pattern = $@"action=""/topics/{topic}/invitations/{invitation}/transfer""[^>]*>\s*"
            + @"<input[^>]*name=""InvitationVersion"" value=""([0-9A-F]{16})""[^>]*>\s*"
            + @"<input[^>]*name=""TopicVersion"" value=""([0-9A-F]{16})""";
        var match = Regex.Match(html, pattern);
        Require(match.Success, "邀请进度缺少该联指的移交确认表单。");
        return new(invitation, match.Groups[1].Value, match.Groups[2].Value);
    }

    private static string RemoveVersion(string html, long topic, long invitation)
    {
        var pattern = $"action=\"/topics/{topic}/invitations/{invitation}/remove\"[^>]*>\\s*"
            + "<input[^>]*name=\"Version\" value=\"([0-9A-F]{16})\"";
        var match = Regex.Match(html, pattern);
        Require(match.Success, "邀请进度缺少该联指的移除确认表单。");
        return match.Groups[1].Value;
    }

    private static void RequireNoAction(string html, long topic, InvitationRow row, string message)
    {
        var pattern = $@"<tr>\s*<th scope=""row"">[^<]*</th>\s*<td>{Regex.Escape(row.EmployeeNo)}</td>[\s\S]*?</tr>";
        var rowHtml = Regex.Match(html, pattern);
        Require(rowHtml.Success && !rowHtml.Value.Contains($"/topics/{topic}/invitations/{row.Id}/transfer")
            && !rowHtml.Value.Contains($"/topics/{topic}/invitations/{row.Id}/remove"), message);
    }

    private static async Task<HttpResponseMessage> PostTransferAsync(HttpClient client, long topic,
        long invitation, string invitationVersion, string topicVersion, string? token, bool confirmed = true)
    {
        var fields = new Dictionary<string, string>
        {
            ["InvitationVersion"] = invitationVersion,
            ["TopicVersion"] = topicVersion,
            ["Confirmed"] = confirmed ? "true" : "false"
        };
        if (token is not null) fields["__RequestVerificationToken"] = token;
        using var form = new FormUrlEncodedContent(fields);
        return await client.PostAsync($"/topics/{topic}/invitations/{invitation}/transfer", form);
    }

    private static async Task<HttpStatusCode> PostTransferStatusAsync(HttpClient client, long topic,
        long invitation, string invitationVersion, string topicVersion, string? token, bool confirmed = true)
    {
        using var response = await PostTransferAsync(client, topic, invitation, invitationVersion,
            topicVersion, token, confirmed);
        return response.StatusCode;
    }

    private static async Task<HttpResponseMessage> PostRemoveAsync(HttpClient client, long topic,
        long invitation, string version, string token)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Version"] = version, ["Confirmed"] = "true", ["__RequestVerificationToken"] = token
        });
        return await client.PostAsync($"/topics/{topic}/invitations/{invitation}/remove", form);
    }

    private static async Task<HttpStatusCode> PostRemoveStatusAsync(HttpClient client, long topic,
        long invitation, string version, string token)
    {
        using var response = await PostRemoveAsync(client, topic, invitation, version, token);
        return response.StatusCode;
    }

    private static async Task RequireTopicForbiddenAsync(Func<Task> action, string message)
    {
        try
        {
            await action();
        }
        catch (TopicException error) when (error.Failure == TopicFailure.Forbidden)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }

    private static async Task RequireLeadTransferChangedAsync(Func<Task> action, string message)
    {
        try
        {
            await action();
        }
        catch (TopicException error) when (error.Failure == TopicFailure.LeadTransferChanged)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }

    private static async Task RequireApplicationForbiddenAsync(Func<Task> action, string message)
    {
        try
        {
            await action();
        }
        catch (RegistrationException error) when (error.Failure == ApplicationFailure.Forbidden)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }
}
