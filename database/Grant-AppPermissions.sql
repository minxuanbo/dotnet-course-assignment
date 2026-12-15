
-- @AppLogin is a bound sysname parameter for an existing, database-specific SQL login.
DECLARE @LoginSid varbinary(85) =
    (SELECT sid FROM sys.sql_logins WHERE name = @AppLogin AND is_disabled = 0 AND default_database_name = DB_NAME());
IF @LoginSid IS NULL OR @LoginSid = 0x01 OR IS_SRVROLEMEMBER(N'sysadmin', @AppLogin) <> 0
    THROW 51002, 'Use a dedicated enabled SQL login with this database as its default.', 1;

DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
IF USER_ID(@AppLogin) IS NULL
    EXEC(N'CREATE USER ' + @UserName + N' FOR LOGIN ' + @UserName);
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = @AppLogin AND sid = @LoginSid)
    THROW 51003, 'The existing database user does not match the application login.', 1;

EXEC(N'GRANT EXECUTE ON OBJECT::dbo.AuthFindLogin TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.AuthReadSession TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.AuthGetOwnPassword TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.AuthEndSession TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.AuthChangeOwnPassword TO ' + @UserName + N';');
