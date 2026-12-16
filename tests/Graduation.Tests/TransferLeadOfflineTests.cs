using System.Text.RegularExpressions;

internal static class TransferLeadOfflineTests
{
    public static void Run(string migrationPath)
    {
        var sql = File.ReadAllText(migrationPath);
        Require(sql.Contains("CREATE TABLE dbo.LeadTransferHistory", StringComparison.OrdinalIgnoreCase), "缺少持久化移交历史表。");
        Require(sql.Contains("CREATE OR ALTER PROCEDURE dbo.TransferLead", StringComparison.OrdinalIgnoreCase), "缺少移交事务过程。");
        Require(sql.Contains("Graduation.Write.v1", StringComparison.Ordinal), "移交未加入系统写锁协议。");
        Require(sql.Contains("dbo.TopicScope(@SuccessorId)", StringComparison.Ordinal), "移交未用 TopicScope 复核目标参与关系。");
        Require(sql.Contains("State = 'Accepted'", StringComparison.Ordinal), "目标必须仍是已接受联指。");
        Require(sql.Contains("DATALENGTH(@InvitationVersion) <> 8", StringComparison.Ordinal)
            && sql.Contains("DATALENGTH(@TopicVersion) <> 8", StringComparison.Ordinal), "过程未验证邀请和课题版本。");
        Require(sql.IndexOf("UPDATE dbo.Invitation", StringComparison.OrdinalIgnoreCase)
            < sql.IndexOf("UPDATE dbo.Topic", StringComparison.OrdinalIgnoreCase)
            && sql.IndexOf("UPDATE dbo.Topic", StringComparison.OrdinalIgnoreCase)
            < sql.IndexOf("INSERT dbo.LeadTransferHistory", StringComparison.OrdinalIgnoreCase), "移交、替换及历史必须在同一过程顺序提交。");
        Require(Regex.IsMatch(sql, @"CREATE TABLE dbo\.LeadTransferHistory[\s\S]*?PreviousLeadId[\s\S]*?NewLeadId[\s\S]*?TransferredAt", RegexOptions.IgnoreCase), "历史缺少移交前后人员或时间。");
        Console.WriteLine("PASS #48 离线 SQL 契约：锁、身份/资格/版本复核、原子更新与持久化历史");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
