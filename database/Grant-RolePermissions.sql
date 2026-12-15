-- @AppLogin is a bound sysname parameter for the existing application database user.
IF NOT EXISTS
(
    SELECT 1 FROM sys.database_principals
    WHERE name = @AppLogin AND principal_id > 4 AND type = 'S' AND sid = SUSER_SID(@AppLogin)
)
    THROW 51076, 'Run Grant-AppPermissions.sql for the dedicated application login first.', 1;

DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.RoleList TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.RoleRead TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.RoleSave TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.SaveRolePermissions TO ' + @UserName + N';');
