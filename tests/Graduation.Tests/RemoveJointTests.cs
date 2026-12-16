internal static class RemoveJointTests
{
    public static void OfflineContract()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        var sql = File.ReadAllText(Path.Combine(root, "database/105-remove-joint.sql"));
        var store = File.ReadAllText(Path.Combine(root, "src/Graduation.Infrastructure/Topics/SqlTopicStore.cs"));
        var view = File.ReadAllText(Path.Combine(root, "src/Graduation.Web/Views/Invitations/Index.cshtml"));
        if (!(sql.Contains("CREATE OR ALTER PROCEDURE dbo.RemoveJoint", StringComparison.Ordinal)
            && sql.Contains("t.LeadId = @UserId", StringComparison.Ordinal)
            && sql.Contains("i.InviteeId <> t.LeadId", StringComparison.Ordinal)
            && sql.Contains("dbo.TopicScope(@UserId)", StringComparison.Ordinal)
            && sql.Contains("State = 'Accepted'", StringComparison.Ordinal)
            && sql.Contains("RV = @Version", StringComparison.Ordinal)
            && sql.Contains("EndedAt = SYSUTCDATETIME()", StringComparison.Ordinal)
            && sql.Contains("EndReason = N'主指导移除联合指导'", StringComparison.Ordinal)
            && sql.Contains("EndedBy = @UserId", StringComparison.Ordinal)
            && sql.Contains("SELECT Id, DisplayName, EmployeeNo, 0 FROM dbo.InvitationCandidates", StringComparison.Ordinal)
            && !sql.Contains("HandledAt =", StringComparison.Ordinal)))
            throw new InvalidOperationException("移除过程未满足授权、单行状态/RV 或历史保留契约。");
        if (!(store.Contains("ExecuteAsync(\"dbo.RemoveJoint\"", StringComparison.Ordinal)
            && view.Contains("name=\"Confirmed\" value=\"true\" required", StringComparison.Ordinal)))
            throw new InvalidOperationException("移除动作未从 MVC 表单传递到数据库过程或未要求明确确认。");
        Console.WriteLine("PASS #47 离线移除 SQL、TopicScope、确认表单及历史留存契约");
    }
}
