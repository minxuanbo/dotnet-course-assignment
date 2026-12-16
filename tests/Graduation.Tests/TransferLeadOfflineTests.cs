using System.Text.RegularExpressions;

internal static class TransferLeadOfflineTests
{
    public static void Run(string migrationPath)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        var sqlPath = Path.IsPathRooted(migrationPath) ? migrationPath : Path.Combine(root, migrationPath);
        if (!File.Exists(sqlPath)) sqlPath = Path.GetFullPath(migrationPath);
        var sql = File.ReadAllText(sqlPath);
        var removeSql = File.ReadAllText(Path.Combine(root, "database/105-remove-joint.sql"));
        var contract = File.ReadAllText(Path.Combine(root, "src/Graduation.Application/Topics/ITopicStore.cs"));
        var store = File.ReadAllText(Path.Combine(root, "src/Graduation.Infrastructure/Topics/SqlTopicStore.cs"));
        var controller = File.ReadAllText(Path.Combine(root, "src/Graduation.Web/Controllers/InvitationsController.cs"));
        var rowVersion = File.ReadAllText(Path.Combine(root, "src/Graduation.Web/RowVersion.cs"));
        var view = File.ReadAllText(Path.Combine(root, "src/Graduation.Web/Views/Invitations/Index.cshtml"));
        var fixture = File.ReadAllText(Path.Combine(root, "tests/Graduation.Tests/Sql/TransferLeadFixture.sql"));
        var cleanup = File.ReadAllText(Path.Combine(root, "tests/Graduation.Tests/Sql/TransferLeadFixtureCleanup.sql"));
        var tests = File.ReadAllText(Path.Combine(root, "tests/Graduation.Tests/TransferLeadTests.cs"));
        var login = File.ReadAllText(Path.Combine(root, "tests/Graduation.Tests/LoginTests.cs"));

        Require(sql.Contains("CREATE TABLE dbo.LeadTransferHistory", StringComparison.OrdinalIgnoreCase),
            "缺少持久化移交历史表。");
        Require(Regex.IsMatch(sql,
            @"CREATE TABLE dbo\.LeadTransferHistory[\s\S]*?PreviousLeadId[\s\S]*?NewLeadId[\s\S]*?TransferredAt[\s\S]*?CK_LeadTransferHistory_Different",
            RegexOptions.IgnoreCase), "历史缺少移交前后人员、UTC 时间或非同一人约束。");

        var transfer = Block(sql, @"CREATE OR ALTER PROCEDURE dbo\.TransferLead\b");
        Require(!string.IsNullOrEmpty(transfer), "缺少移交事务过程。");
        Require(transfer.Contains("Graduation.Write.v1", StringComparison.Ordinal)
            && transfer.Contains("@LockTimeout = 3000", StringComparison.Ordinal)
            && transfer.Contains("IF @LockResult < 0 THROW 51001", StringComparison.Ordinal),
            "移交未加入系统写锁或锁失败错误号不符。");
        Require(transfer.Contains("p.PermissionCode = 'invite.send'", StringComparison.Ordinal)
            && transfer.Contains("dbo.InvitationTopic(@UserId, @SessionVersion, @TopicId)", StringComparison.Ordinal)
            && transfer.Contains("WHERE State = 'Published'", StringComparison.Ordinal)
            && Regex.IsMatch(transfer, @"WHERE State = 'Published'[\s\S]*?THROW 51700"),
            "现任主指导会话、invite.send 或 Published 权限复核缺失。");
        Require(Regex.IsMatch(transfer,
            @"SELECT @SuccessorId = i\.InviteeId[\s\S]*?i\.State = 'Accepted'[\s\S]*?i\.InviteeId <> @UserId[\s\S]*?IF @SuccessorId IS NULL THROW 51803"),
            "接任者选择必须排除现任主指导且仅接受 Accepted 邀请。");
        Require(Regex.IsMatch(transfer,
            @"p\.PermissionCode = 'invite\.respond'[\s\S]*?a\.Enabled = 1[\s\S]*?a\.MustChangePassword = 0[\s\S]*?THROW 51803"),
            "接任者启用状态、首次改密或 invite.respond 资格复核缺失。");
        Require(transfer.Contains("dbo.TopicScope(@SuccessorId)", StringComparison.Ordinal)
            && Regex.IsMatch(transfer, @"TopicScope\(@SuccessorId\)[\s\S]*?THROW 51803"),
            "接任者 TopicScope 复核缺失。");
        Require(transfer.Contains("DATALENGTH(@InvitationVersion) <> 8", StringComparison.Ordinal)
            && transfer.Contains("DATALENGTH(@TopicVersion) <> 8", StringComparison.Ordinal)
            && Regex.IsMatch(transfer, @"DATALENGTH\(@TopicVersion\) <> 8[\s\S]*?THROW 51803"),
            "过程未校验邀请和课题双版本或版本错误号不符。");

        var invitationUpdate = Regex.Match(transfer,
            @"UPDATE dbo\.Invitation[\s\S]*?IF @@ROWCOUNT <> 1 THROW 51803").Value;
        Require(invitationUpdate.Contains("State = 'Ended'", StringComparison.Ordinal)
            && invitationUpdate.Contains("EndedAt = @Now", StringComparison.Ordinal)
            && invitationUpdate.Contains("EndedBy = @UserId", StringComparison.Ordinal)
            && invitationUpdate.Contains("EndReason = N'移交主指导'", StringComparison.Ordinal)
            && invitationUpdate.Contains("State = 'Accepted'", StringComparison.Ordinal)
            && invitationUpdate.Contains("RV = @InvitationVersion", StringComparison.Ordinal)
            && !invitationUpdate.Contains("HandledAt", StringComparison.OrdinalIgnoreCase)
            && !Regex.IsMatch(transfer, @"\bHandledAt\s*=", RegexOptions.IgnoreCase),
            "移交更新邀请必须保留原 HandledAt，并校验 Accepted/RV。");
        var topicUpdate = Regex.Match(transfer,
            @"UPDATE dbo\.Topic[\s\S]*?IF @@ROWCOUNT <> 1 THROW 51803").Value;
        Require(topicUpdate.Contains("LeadId = @SuccessorId", StringComparison.Ordinal)
            && topicUpdate.Contains("LeadId = @UserId", StringComparison.Ordinal)
            && topicUpdate.Contains("State = 'Published'", StringComparison.Ordinal)
            && topicUpdate.Contains("RV = @TopicVersion", StringComparison.Ordinal),
            "课题主指导替换未校验现任主指导、Published 与课题 RV。");
        Require(transfer.Contains("INSERT dbo.LeadTransferHistory(TopicId, PreviousLeadId, NewLeadId, TransferredAt)",
                StringComparison.Ordinal)
            && transfer.Contains("VALUES (@TopicId, @UserId, @SuccessorId, @Now)", StringComparison.Ordinal)
            && transfer.IndexOf("UPDATE dbo.Invitation", StringComparison.OrdinalIgnoreCase)
                < transfer.IndexOf("UPDATE dbo.Topic", StringComparison.OrdinalIgnoreCase)
            && transfer.IndexOf("UPDATE dbo.Topic", StringComparison.OrdinalIgnoreCase)
                < transfer.IndexOf("INSERT dbo.LeadTransferHistory", StringComparison.OrdinalIgnoreCase)
            && transfer.IndexOf("INSERT dbo.LeadTransferHistory", StringComparison.OrdinalIgnoreCase)
                < transfer.IndexOf("COMMIT TRANSACTION", StringComparison.OrdinalIgnoreCase),
            "邀请结束、课题替换和历史写入必须在同一事务按顺序提交。");
        var errors = Regex.Matches(transfer, @"THROW\s+(\d+)").Select(match => match.Groups[1].Value)
            .Distinct().Order().ToArray();
        Require(errors.SequenceEqual(["51001", "51700", "51803"]),
            $"移交错误号应仅为锁 51001、访问 51700、变化 51803：{string.Join(",", errors)}。");
        var historyRead = Block(sql, @"CREATE OR ALTER PROCEDURE dbo\.TopicLeadTransfers\b");
        Require(historyRead.Contains("dbo.InvitationTopic(@UserId, @SessionVersion, @TopicId)", StringComparison.Ordinal)
            && historyRead.Contains("h.PreviousLeadId", StringComparison.Ordinal)
            && historyRead.Contains("h.NewLeadId", StringComparison.Ordinal)
            && historyRead.Contains("h.TransferredAt", StringComparison.Ordinal),
            "移交历史读取过程未复核当前主指导或缺少前后人员/UTC 时间。");
        Require(Regex.IsMatch(sql, @"GRANT EXECUTE ON OBJECT::dbo\.TransferLead[\s\S]*?dbo\.TopicLeadTransfers"),
            "专用应用用户缺少移交或移交历史读取授权。");

        var invitationTopic105 = Block(removeSql, @"CREATE OR ALTER FUNCTION dbo\.InvitationTopic\b");
        var invitationTopic107 = Block(sql, @"CREATE OR ALTER FUNCTION dbo\.InvitationTopic\b");
        Require(invitationTopic105.Length > 0 && Normalize(invitationTopic105) == Normalize(invitationTopic107),
            "105 与 107 的 InvitationTopic 契约不一致。");
        Require(invitationTopic105.Contains("t.Title, t.State, t.RV", StringComparison.Ordinal),
            "InvitationTopic 必须返回 Title、State、RV。");
        var invitationList105 = Block(removeSql, @"CREATE OR ALTER PROCEDURE dbo\.InvitationList\b");
        var invitationList107 = Block(sql, @"CREATE OR ALTER PROCEDURE dbo\.InvitationList\b");
        Require(invitationList105.Length > 0 && Normalize(invitationList105) == Normalize(invitationList107),
            "105 与 107 的 InvitationList 契约不一致，按顺序部署会回退 #47 或 #48。");
        Require(invitationList105.Contains("RV binary(8), CanRemove bit", StringComparison.Ordinal)
            && invitationList105.Contains("SELECT @Title, COUNT(*), @TopicVersion FROM @Rows", StringComparison.Ordinal)
            && invitationList105.Contains("SELECT Id, DisplayName, EmployeeNo, State, SentAt, RV, CanRemove FROM @Rows",
                StringComparison.Ordinal)
            && Regex.IsMatch(invitationList105,
                @"i\.State = 'Accepted'[\s\S]*?LeadId = @UserId[\s\S]*?i\.InviteeId <> @UserId"),
            "InvitationList 首结果集、行结果集或 #47 CanRemove 语义不完整。");
        Require(invitationList105.Contains("dbo.TopicScope(@UserId)", StringComparison.Ordinal)
            && removeSql.Contains("CREATE OR ALTER PROCEDURE dbo.RemoveJoint", StringComparison.Ordinal)
            && removeSql.Contains("dbo.InvitationList", StringComparison.Ordinal)
            && removeSql.Contains("dbo.RemoveJoint", StringComparison.Ordinal),
            "105 的移除联指与 InvitationList 授权契约缺失。");

        Require(contract.Contains("Task TransferLeadAsync(", StringComparison.Ordinal)
            && contract.Contains("Task RemoveJointAsync(", StringComparison.Ordinal)
            && contract.Contains("byte[] TopicVersion", StringComparison.Ordinal)
            && contract.Contains("byte[]? Version, bool CanRemove", StringComparison.Ordinal),
            "ITopicStore 未同时保留移交、移除及版本/CanRemove 契约。");
        Require(store.Contains("ExecuteAsync(\"dbo.TransferLead\"", StringComparison.Ordinal)
            && store.Contains("ExecuteAsync(\"dbo.RemoveJoint\"", StringComparison.Ordinal)
            && store.Contains("51803 => TopicFailure.LeadTransferChanged", StringComparison.Ordinal)
            && store.Contains("reader.GetFieldValue<byte[]>(2)", StringComparison.Ordinal)
            && store.Contains("reader.GetBoolean(6)", StringComparison.Ordinal),
            "SqlTopicStore 未同时接通移交、移除或结果列。");

        Require(controller.Contains("[HttpPost(\"invitations/{invitationId:long}/transfer\")]", StringComparison.Ordinal)
            && controller.Contains("[HttpPost(\"invitations/{invitationId:long}/remove\")]", StringComparison.Ordinal)
            && controller.Contains("ReadVersion(invitationVersion)", StringComparison.Ordinal)
            && controller.Contains("ReadVersion(topicVersion)", StringComparison.Ordinal)
            && controller.Contains("ReadVersion(version)", StringComparison.Ordinal)
            && controller.Contains("RowVersion.ParseHex(value)", StringComparison.Ordinal)
            && rowVersion.Contains("value?.Length != 16", StringComparison.Ordinal)
            && rowVersion.Contains("new byte[8]", StringComparison.Ordinal)
            && rowVersion.Contains("OperationStatus.Done", StringComparison.Ordinal)
            && Regex.IsMatch(controller,
                @"catch \(TopicException error\) when \(error\.Failure == TopicFailure\.LeadTransferChanged\)[\s\S]*?return Conflict\(")
            && Regex.IsMatch(controller, @"RemoveJoint[\s\S]*?catch \(TopicException error\)[\s\S]*?return Failure\(error\);"),
            "InvitationsController 的双动作、共享版本校验或错误映射不完整。");
        Require(view.Contains("Model.Rows.Any(row => row.CanRemove)", StringComparison.Ordinal)
            && view.Contains("row.CanRemove && row.Version is not null", StringComparison.Ordinal)
            && view.Contains("asp-action=\"Transfer\"", StringComparison.Ordinal)
            && view.Contains("name=\"Confirmed\" value=\"true\" required", StringComparison.Ordinal)
            && Regex.IsMatch(view,
                @"<form[^>]*asp-action=""RemoveJoint""[^>]*>\s*<input type=""hidden"" name=""Version"" value=""@Convert\.ToHexString\(row\.Version\)"">")
            && Regex.IsMatch(view,
                @"asp-action=""Transfer""[\s\S]*?name=""InvitationVersion""[\s\S]*?name=""TopicVersion"""),
            "邀请视图未同时渲染移交/移除，或破坏 #47 精确确认表单契约。");

        Require(fixture.Contains("DB_NAME() <> N'Graduation_Test'", StringComparison.Ordinal)
            && fixture.Contains("SchoolYear = 2648", StringComparison.Ordinal)
            && fixture.Contains("fixture48-", StringComparison.Ordinal)
            && fixture.Contains("@FixtureHashes", StringComparison.Ordinal)
            && fixture.Contains("OPENJSON(@FixtureHashes)", StringComparison.Ordinal)
            && !fixture.Contains("REPLACE-HASH-", StringComparison.Ordinal)
            && fixture.Contains("COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2)", StringComparison.Ordinal)
            && fixture.Contains("Graduation.Write.v1", StringComparison.Ordinal)
            && fixture.Contains("移交验收甲题", StringComparison.Ordinal)
            && fixture.Contains("移交验收乙题", StringComparison.Ordinal)
            && fixture.Contains("移交验收自邀题", StringComparison.Ordinal)
            && fixture.Contains("'Waiting'", StringComparison.Ordinal)
            && fixture.Contains("'Accepted'", StringComparison.Ordinal)
            && fixture.Contains("'Approved'", StringComparison.Ordinal)
            && fixture.Contains("移交验收无 invite.send", StringComparison.Ordinal)
            && fixture.Contains("移交验收无 invite.respond", StringComparison.Ordinal),
            "TEST 夹具未隔离 Graduation_Test/2648/9 个独立哈希或缺少必需场景。");
        Require(cleanup.Contains("DB_NAME() <> N'Graduation_Test'", StringComparison.Ordinal)
            && cleanup.Contains("SchoolYear = 2648", StringComparison.Ordinal)
            && cleanup.Contains("fixture48-%", StringComparison.Ordinal)
            && cleanup.Contains("DELETE h FROM dbo.LeadTransferHistory", StringComparison.Ordinal)
            && cleanup.Contains("OBJECT_ID(N'dbo.AuditLog', N'U')", StringComparison.Ordinal)
            && cleanup.Contains("DELETE ap FROM dbo.Application", StringComparison.Ordinal)
            && cleanup.Contains("DELETE i FROM dbo.Invitation", StringComparison.Ordinal)
            && cleanup.Contains("DELETE t FROM dbo.Topic", StringComparison.Ordinal)
            && cleanup.Contains("DELETE dbo.Account", StringComparison.Ordinal)
            && cleanup.Contains("DELETE dbo.Role", StringComparison.Ordinal)
            && cleanup.Contains("DELETE dbo.Major", StringComparison.Ordinal)
            && cleanup.Contains("NOT IN (@TopicA, @TopicB, @TopicC)", StringComparison.Ordinal)
            && cleanup.Contains("NOT LIKE N'fixture48-%'", StringComparison.Ordinal),
            "清理脚本未严格校验标记范围或未覆盖 #48 新增行。");
        Require(tests.Contains("store.TransferLeadAsync", StringComparison.Ordinal)
            && tests.Contains("TopicLeadTransfers", StringComparison.Ordinal)
            && tests.Contains("LeadTransferHistory", StringComparison.Ordinal)
            && login.Contains("--transfer-lead-sql", StringComparison.Ordinal)
            && login.Contains("TransferLeadTests.RunSqlAsync", StringComparison.Ordinal),
            "真实 TEST 入口、历史读取或移交端到端测试缺失。");
        Require(!Regex.IsMatch(tests, @"Console\.WriteLine\([^\r\n]*(password|ConnectionString)", RegexOptions.IgnoreCase),
            "真实 TEST 测试不得打印密码或连接串。");
        Console.WriteLine("PASS #48 离线 SQL、双脚本兼容、视图/控制器及 TEST 夹具/清理契约");
    }

    private static string Block(string sql, string start) =>
        Regex.Match(sql, start + @"[\s\S]*?\r?\nGO\b", RegexOptions.IgnoreCase).Value;

    private static string Normalize(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
