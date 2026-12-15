#:project ../src/Graduation.Infrastructure/Graduation.Infrastructure.csproj
#:property PublishAot=false

using System.Text.Json;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;

const string Database = "Graduation_Test";
const string DataSource = "tcp:l.kpoier.com,1344";

if (args.Length != 1)
{
    Console.Error.WriteLine("请传入本机只读配置文件路径，也可用 - 从标准输入读取。");
    return 2;
}

SqlConnectionStringBuilder settings;
try
{
    using var config = JsonDocument.Parse(args[0] == "-" ? Console.In.ReadToEnd() : File.ReadAllText(args[0]));
    var connectionString = config.RootElement.GetProperty("ConnectionString").GetString();
    settings = GraduationSqlConnection.ForCourseDatabase(connectionString ?? "");
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
    or InvalidOperationException or KeyNotFoundException or ArgumentException or NotSupportedException)
{
    Console.Error.WriteLine("配置缺失或无效。请检查本机只读连接配置。");
    return 2;
}

if (!string.Equals(settings.DataSource, DataSource, StringComparison.OrdinalIgnoreCase)
    || settings.InitialCatalog != Database
    || settings.Encrypt != SqlConnectionEncryptOption.Mandatory
    || settings.IntegratedSecurity
    || settings.Authentication is not (SqlAuthenticationMethod.NotSpecified or SqlAuthenticationMethod.SqlPassword)
    || !string.IsNullOrEmpty(settings.AttachDBFilename)
    || string.IsNullOrWhiteSpace(settings.UserID)
    || string.IsNullOrEmpty(settings.Password)
    || !string.IsNullOrEmpty(settings.FailoverPartner)
    || !File.Exists(settings.ServerCertificate))
{
    Console.Error.WriteLine("请检查批准的目标、只读 SQL 凭据和本机叶证书固定配置。");
    return 2;
}

settings.Pooling = false;
settings.ConnectRetryCount = 0;
settings.ConnectTimeout = 10;
using var connection = new SqlConnection(settings.ConnectionString);
try
{
    connection.Open();
    using var session = connection.CreateCommand();
    session.CommandText = """
        SELECT CONVERT(int, SERVERPROPERTY('ProductMajorVersion')),
               CONVERT(nvarchar(128), SERVERPROPERTY('ProductVersion')),
               CONVERT(nvarchar(128), SERVERPROPERTY('Edition')),
               DB_NAME(), ORIGINAL_LOGIN(), USER_NAME(),
               CASE WHEN @@VERSION LIKE N'%Linux%' THEN 'Linux' ELSE '未识别' END,
               CASE WHEN HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'CREATE TABLE') = 0
                         AND HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'EXECUTE') = 0
                         AND IS_ROLEMEMBER('db_owner') = 0
                         AND IS_ROLEMEMBER('db_datawriter') = 0
                         AND IS_ROLEMEMBER('db_ddladmin') = 0
                         AND COALESCE(HAS_PERMS_BY_NAME('dbo.Account', 'OBJECT', 'SELECT'), 0) = 0
                         AND NOT EXISTS (
                             SELECT 1 FROM sys.fn_my_permissions('dbo.Role', 'OBJECT')
                             WHERE permission_name <> 'SELECT'
                         )
                         AND NOT EXISTS (
                             SELECT 1 FROM sys.fn_my_permissions('dbo.Permission', 'OBJECT')
                             WHERE permission_name <> 'SELECT'
                         )
                    THEN 1 ELSE 0 END;
        """;
    using (var row = session.ExecuteReader())
    {
        if (!row.Read() || row.GetString(3) != Database
            || row.GetString(4) != settings.UserID || row.GetString(5) != settings.UserID
            || row.GetInt32(7) != 1)
        {
            Console.Error.WriteLine("库、登录主体、数据库用户或只读权限边界不符合预期。");
            return 1;
        }

        Console.WriteLine($"SQL Server {row.GetString(1)} · {row.GetString(2)} · {row.GetString(6)}");
        Console.WriteLine("Graduation_Test 的登录主体与数据库用户匹配。已核对 Role、Permission 权限及 Account 读取、建表和数据库级执行权限。");
        if (row.GetInt32(0) != 16)
        {
            Console.Error.WriteLine("实际引擎版本与 SQL Server 2022 基线不符。");
            return 1;
        }
    }

    using var counts = connection.CreateCommand();
    counts.CommandText = """
        SELECT (SELECT COUNT(*) FROM dbo.Role), (SELECT COUNT(*) FROM dbo.Permission);
        """;
    using (var row = counts.ExecuteReader())
    {
        if (!row.Read())
        {
            Console.Error.WriteLine("只读计数查询未返回结果。");
            return 1;
        }

        Console.WriteLine($"Role SELECT 行数 {row.GetInt32(0)}，Permission SELECT 行数 {row.GetInt32(1)}。");
    }

    using var encryption = connection.CreateCommand();
    encryption.CommandText = "SELECT encrypt_option FROM sys.dm_exec_connections WHERE session_id = @@SPID;";
    try
    {
        if (encryption.ExecuteScalar() is not "TRUE")
        {
            Console.Error.WriteLine("当前会话未返回预期的服务端加密状态。");
            return 1;
        }

        Console.WriteLine("当前会话 encrypt_option=TRUE，已通过精确叶证书固定。");
    }
    catch (SqlException error) when (error.Number is 229 or 297 or 300)
    {
        Console.WriteLine($"会话加密 DMV 权限不足（SQL {error.Number}）。已按 Mandatory 和精确叶证书固定建立连接并完成查询。");
    }

    return 0;
}
catch (SqlException error) when (error.Number is 18452 or 18456 or 18470 or 18487 or 18488)
{
    Console.Error.WriteLine("数据库登录未通过。请核对本机只读账号、口令和数据库映射。");
    return 3;
}
catch (SqlException error)
{
    Console.Error.WriteLine($"数据库检查失败（SQL {error.Number}）。请检查网络、固定证书与只读授权。");
    return 1;
}
