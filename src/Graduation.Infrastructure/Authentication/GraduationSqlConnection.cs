
using Microsoft.Data.SqlClient;

namespace Graduation.Infrastructure.Authentication;

public static class GraduationSqlConnection
{
    public static SqlConnectionStringBuilder ForCourseDatabase(string connectionString)
    {
        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException("SQL Server 连接配置格式无效。");
        }

        if (builder.InitialCatalog is not ("Graduation_Dev" or "Graduation_Demo" or "Graduation_Test")
            || builder.TrustServerCertificate
            || builder.Encrypt == SqlConnectionEncryptOption.Optional)
            throw new InvalidOperationException("SQL Server 连接必须选择已授权的作业库并验证加密连接。");

        return builder;
    }
}
