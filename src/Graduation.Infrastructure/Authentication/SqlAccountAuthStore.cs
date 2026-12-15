
using System.Data;
using Graduation.Application.Authentication;
using Graduation.Domain;
using Microsoft.Data.SqlClient;

namespace Graduation.Infrastructure.Authentication;

public sealed class SqlAccountAuthStore : IAccountAuthStore
{
    private readonly string? connectionString;

    public SqlAccountAuthStore(string? configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration))
            return;

        var builder = GraduationSqlConnection.ForCourseDatabase(configuration);
        if (string.Equals(builder.UserID, "sa", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("应用必须使用专用 SQL 登录。");
        connectionString = builder.ConnectionString;
    }

    public Task<LoginAccount?> FindLoginAsync(string login, CancellationToken cancellationToken) =>
        ExecuteAsync("dbo.AuthFindLogin", async command =>
        {
            command.Parameters.Add("@Login", SqlDbType.NVarChar, 64).Value = login;
            return await ReadLoginAsync(command, cancellationToken);
        }, cancellationToken);

    public Task<AccountSession?> ReadSessionAsync(SessionKey key, CancellationToken cancellationToken) =>
        ExecuteAsync<AccountSession?>("dbo.AuthReadSession", async command =>
        {
            BindSession(command, key);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                return null;

            var name = reader.GetString(0);
            var mustChangePassword = reader.GetBoolean(1);
            var permissions = new HashSet<string>(StringComparer.Ordinal);
            do
            {
                if (!reader.IsDBNull(2))
                    permissions.Add(reader.GetString(2));
            }
            while (await reader.ReadAsync(cancellationToken));

            return new AccountSession(name, mustChangePassword, permissions);
        }, cancellationToken);

    public Task RevokeSessionsAsync(SessionKey key, CancellationToken cancellationToken) =>
        ExecuteAsync("dbo.AuthEndSession", command =>
        {
            BindSession(command, key);
            return command.ExecuteNonQueryAsync(cancellationToken);
        }, cancellationToken);

    public Task<LoginAccount?> GetOwnPasswordAsync(SessionKey key, CancellationToken cancellationToken) =>
        ExecuteAsync("dbo.AuthGetOwnPassword", async command =>
        {
            BindSession(command, key);
            return await ReadLoginAsync(command, cancellationToken);
        }, cancellationToken);

    public Task<bool> ChangeOwnPasswordAsync(SessionKey key, string passwordHash, CancellationToken cancellationToken) =>
        ExecuteAsync("dbo.AuthChangeOwnPassword", async command =>
        {
            BindSession(command, key);
            command.Parameters.Add("@PasswordHash", SqlDbType.NVarChar, 512).Value = passwordHash;
            return await command.ExecuteScalarAsync(cancellationToken) is true;
        }, cancellationToken);

    private async Task<T> ExecuteAsync<T>(string procedure, Func<SqlCommand, Task<T>> execute, CancellationToken cancellationToken)
    {
        if (connectionString is null)
            throw new AuthenticationUnavailableException();

        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new SqlCommand(procedure, connection) { CommandType = CommandType.StoredProcedure };
            return await execute(command);
        }
        catch (SqlException)
        {
            throw new AuthenticationUnavailableException();
        }
    }

    private static async Task<LoginAccount?> ReadLoginAsync(SqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        var account = new Account(reader.GetInt64(0), reader.GetString(1));
        return new LoginAccount(account, reader.GetString(2), reader.GetBoolean(3), reader.GetBoolean(4), reader.GetInt32(5));
    }

    private static void BindSession(SqlCommand command, SessionKey key)
    {
        command.Parameters.Add("@UserId", SqlDbType.BigInt).Value = key.UserId;
        command.Parameters.Add("@SessionVersion", SqlDbType.Int).Value = key.Version;
    }
}
