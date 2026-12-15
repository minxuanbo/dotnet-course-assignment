using System.Data;
using Microsoft.Data.SqlClient;
using static AuthHttpClient;

internal static class RoleSqlTests
{
    public static async Task CheckDeploymentAsync(string connectionString)
    {
        const string query = """
            SELECT
                ISNULL(HAS_PERMS_BY_NAME('dbo.RoleList', 'OBJECT', 'EXECUTE'), 0),
                ISNULL(HAS_PERMS_BY_NAME('dbo.RoleRead', 'OBJECT', 'EXECUTE'), 0),
                ISNULL(HAS_PERMS_BY_NAME('dbo.RoleSave', 'OBJECT', 'EXECUTE'), 0),
                ISNULL(HAS_PERMS_BY_NAME('dbo.SaveRolePermissions', 'OBJECT', 'EXECUTE'), 0),
                snapshot_isolation_state
            FROM sys.databases WHERE database_id = DB_ID();
            """;

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(query, connection);
        await using var reader = await command.ExecuteReaderAsync();
        Require(await reader.ReadAsync(), "无法读取角色验收库的部署状态。");
        Require(reader.GetByte(4) == 1, "验收库需要 ALLOW_SNAPSHOT_ISOLATION ON。");
        Require(Enumerable.Range(0, 4).All(index => reader.GetInt32(index) == 1),
            "验收应用账号缺少角色存储过程执行权，请核对 #07 部署和授权脚本。");
    }

    public static async Task LastEntryAsync(string connectionString, long roleId, string roleVersion)
    {
        var version = Convert.FromHexString(roleVersion);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        var admin = await ReadActorAsync(connection, "admin");

        // The outer transaction protects the seed role even if a broken procedure allows the change.
        await AssertLastEntryAsync("dbo.RoleSave", command =>
        {
            command.Parameters.Add("@Name", SqlDbType.NVarChar, -1).Value = "T07-guard-probe";
            command.Parameters.Add("@Enabled", SqlDbType.Bit).Value = false;
        });
        await AssertLastEntryAsync("dbo.SaveRolePermissions", command =>
            command.Parameters.Add("@Permissions", SqlDbType.NVarChar, -1).Value = "[]");

        Console.WriteLine("PASS #07 最后授权入口拒绝停用和清空，事务结束后保留原授权");
        return;

        async Task AssertLastEntryAsync(string procedure, Action<SqlCommand> bind)
        {
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            await using var command = RoleCommand(connection, transaction, procedure, admin, roleId, version);
            bind(command);
            await ExpectErrorAsync(command, 51074);
        }
    }

    public static async Task RecheckAfterLockAsync(string connectionString, string fixtureLogin,
        long fixtureRole, string fixtureVersion, long targetRole, string targetVersion)
    {
        await using var writer = new SqlConnection(connectionString);
        await using var queued = new SqlConnection(connectionString);
        await writer.OpenAsync();
        await queued.OpenAsync();
        var admin = await ReadActorAsync(writer, "admin");
        var fixture = await ReadActorAsync(queued, fixtureLogin);

        await using var transaction = (SqlTransaction)await writer.BeginTransactionAsync();
        await using var revoke = RoleCommand(writer, transaction, "dbo.SaveRolePermissions", admin,
            fixtureRole, Convert.FromHexString(fixtureVersion));
        revoke.Parameters.Add("@Permissions", SqlDbType.NVarChar, -1).Value = "[]";
        await revoke.ExecuteNonQueryAsync();

        await using var attempt = RoleCommand(queued, null, "dbo.SaveRolePermissions", fixture,
            targetRole, Convert.FromHexString(targetVersion));
        attempt.Parameters.Add("@Permissions", SqlDbType.NVarChar, -1).Value = "[\"batch.manage\"]";
        var pendingResult = ExpectErrorAsync(attempt, 51070);
        try
        {
            await Task.Delay(200);
            Require(!pendingResult.IsCompleted, "第二个授权写入应等待共享事务锁。");
        }
        finally
        {
            await transaction.CommitAsync();
            await pendingResult;
        }
    }

    private static async Task<(long Id, int Version)> ReadActorAsync(SqlConnection connection, string login)
    {
        await using var command = new SqlCommand("dbo.AuthFindLogin", connection) { CommandType = CommandType.StoredProcedure };
        command.Parameters.Add("@Login", SqlDbType.NVarChar, 64).Value = login;
        await using var reader = await command.ExecuteReaderAsync();
        Require(await reader.ReadAsync(), "无法读取角色 SQL 测试的账号身份。");
        return (reader.GetInt64(0), reader.GetInt32(5));
    }

    private static SqlCommand RoleCommand(SqlConnection connection, SqlTransaction? transaction, string procedure,
        (long Id, int Version) actor, long role, byte[] version)
    {
        var command = new SqlCommand(procedure, connection, transaction) { CommandType = CommandType.StoredProcedure };
        command.Parameters.Add("@UserId", SqlDbType.BigInt).Value = actor.Id;
        command.Parameters.Add("@SessionVersion", SqlDbType.Int).Value = actor.Version;
        command.Parameters.Add("@RoleId", SqlDbType.BigInt).Value = role;
        command.Parameters.Add("@Version", SqlDbType.Binary, 8).Value = version;
        return command;
    }

    private static async Task ExpectErrorAsync(SqlCommand command, int expected)
    {
        try
        {
            await command.ExecuteNonQueryAsync();
        }
        catch (SqlException error)
        {
            Require(error.Number == expected, $"预期角色 SQL 错误 {expected}，实际 {error.Number}。");
            return;
        }

        throw new InvalidOperationException($"角色 SQL 调用应拒绝并返回 {expected}。");
    }
}
