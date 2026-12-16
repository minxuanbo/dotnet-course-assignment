using System.Data;
using System.Text.Json;
using Graduation.Application.Authentication;
using Graduation.Application.Roles;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;

namespace Graduation.Infrastructure.Roles;

public sealed class SqlRoleStore(string? configuration) : IRoleStore, IPermissionCatalog
{
    private readonly string? connectionString = string.IsNullOrWhiteSpace(configuration)
        ? null : GraduationSqlConnection.ForCourseDatabase(configuration).ConnectionString;

    public Task<RolePage> ListAsync(SessionKey actor, string search, int page, int pageSize, CancellationToken cancellationToken) =>
        ExecuteAsync("dbo.RoleList", actor, async command =>
        {
            command.Parameters.Add("@Search", SqlDbType.NVarChar, 64).Value = search;
            command.Parameters.Add("@Page", SqlDbType.Int).Value = page;
            command.Parameters.Add("@PageSize", SqlDbType.Int).Value = pageSize;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            var total = reader.GetInt32(0);
            var currentPage = reader.GetInt32(1);

            await reader.NextResultAsync(cancellationToken);
            var roles = new List<RoleEntry>();
            while (await reader.ReadAsync(cancellationToken))
                roles.Add(ReadRole(reader));

            return new RolePage(total, currentPage, roles);
        }, cancellationToken);

    public Task<RoleDetails> ReadAsync(SessionKey actor, long id, bool includePermissions, CancellationToken cancellationToken) =>
        ExecuteAsync("dbo.RoleRead", actor, async command =>
        {
            command.Parameters.Add("@RoleId", SqlDbType.BigInt).Value = id;
            command.Parameters.Add("@IncludePermissions", SqlDbType.Bit).Value = includePermissions;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            var role = ReadRole(reader);
            var version = reader.GetFieldValue<byte[]>(3);
            var accounts = reader.GetInt32(4);
            var permissions = new List<RolePermission>();
            if (includePermissions)
            {
                await reader.NextResultAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                    permissions.Add(new RolePermission(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2)));
            }

            return new RoleDetails(role, version, accounts, permissions);
        }, cancellationToken);

    public Task SaveAsync(SessionKey actor, string name, long? id, bool? enabled, byte[]? version, CancellationToken cancellationToken) =>
        ExecuteAsync("dbo.RoleSave", actor, command =>
        {
            command.Parameters.Add("@Name", SqlDbType.NVarChar, -1).Value = name;
            command.Parameters.Add("@RoleId", SqlDbType.BigInt).Value = (object?)id ?? DBNull.Value;
            command.Parameters.Add("@Enabled", SqlDbType.Bit).Value = (object?)enabled ?? DBNull.Value;
            command.Parameters.Add("@Version", SqlDbType.Binary, 8).Value = (object?)version ?? DBNull.Value;
            return command.ExecuteNonQueryAsync(cancellationToken);
        }, cancellationToken);

    public Task SavePermissionsAsync(SessionKey actor, long id, byte[] version, string[] permissions, CancellationToken cancellationToken) =>
        ExecuteAsync("dbo.SaveRolePermissions", actor, command =>
        {
            command.Parameters.Add("@RoleId", SqlDbType.BigInt).Value = id;
            command.Parameters.Add("@Version", SqlDbType.Binary, 8).Value = version;
            command.Parameters.Add("@Permissions", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(permissions);
            return command.ExecuteNonQueryAsync(cancellationToken);
        }, cancellationToken);

    public Task<IReadOnlyList<PermissionEntry>> ListAsync(SessionKey actor, CancellationToken cancellationToken) =>
        ExecuteAsync<IReadOnlyList<PermissionEntry>>("dbo.PermissionList", actor, async command =>
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var items = new List<PermissionEntry>();
            while (await reader.ReadAsync(cancellationToken))
                items.Add(new(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2),
                    reader.GetFieldValue<byte[]>(3), reader.GetInt32(4)));
            return items;
        }, cancellationToken);

    public Task SaveAsync(SessionKey actor, string code, string label, bool enabled, byte[]? version, CancellationToken cancellationToken) =>
        ExecuteAsync("dbo.PermissionSave", actor, command =>
        {
            command.Parameters.Add("@Code", SqlDbType.NVarChar, -1).Value = code;
            command.Parameters.Add("@Label", SqlDbType.NVarChar, -1).Value = label;
            command.Parameters.Add("@Enabled", SqlDbType.Bit).Value = enabled;
            command.Parameters.Add("@Version", SqlDbType.Binary, 8).Value = (object?)version ?? DBNull.Value;
            return command.ExecuteNonQueryAsync(cancellationToken);
        }, cancellationToken);

    private async Task<T> ExecuteAsync<T>(string procedure, SessionKey actor, Func<SqlCommand, Task<T>> execute,
        CancellationToken cancellationToken)
    {
        if (connectionString is null)
            throw new RoleOperationException(RoleFailure.Unavailable);

        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new SqlCommand(procedure, connection) { CommandType = CommandType.StoredProcedure };
            command.Parameters.Add("@UserId", SqlDbType.BigInt).Value = actor.UserId;
            command.Parameters.Add("@SessionVersion", SqlDbType.Int).Value = actor.Version;
            return await execute(command);
        }
        catch (SqlException error)
        {
            throw new RoleOperationException(error.Number switch
            {
                51070 => RoleFailure.Forbidden,
                51071 => RoleFailure.Missing,
                51072 => RoleFailure.Stale,
                51073 or 2601 or 2627 => RoleFailure.Duplicate,
                51074 => RoleFailure.LastGrantAccess,
                51075 => RoleFailure.Invalid,
                _ => RoleFailure.Unavailable
            });
        }
    }

    private static RoleEntry ReadRole(SqlDataReader reader) => new(reader.GetInt64(0), reader.GetString(1), reader.GetBoolean(2));
}
