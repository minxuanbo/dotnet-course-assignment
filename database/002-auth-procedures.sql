
CREATE OR ALTER VIEW dbo.EffectivePermission
AS
    SELECT DISTINCT ur.UserId, rp.PermissionCode
    FROM dbo.UserRole AS ur
    INNER JOIN dbo.Role AS r ON r.Id = ur.RoleId AND r.Enabled = 1
    INNER JOIN dbo.RolePermission AS rp ON rp.RoleId = r.Id;
GO
CREATE OR ALTER PROCEDURE dbo.AuthFindLogin
    @Login nvarchar(64)
AS
BEGIN
    SET NOCOUNT ON;
    SELECT Id, Login, PasswordHash, Enabled, MustChangePassword, SessionVersion
    FROM dbo.Account
    WHERE Login = @Login;
END;
GO
CREATE OR ALTER PROCEDURE dbo.AuthReadSession
    @UserId bigint,
    @SessionVersion int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT a.DisplayName, a.MustChangePassword, p.PermissionCode
    FROM dbo.Account AS a
    LEFT JOIN dbo.EffectivePermission AS p ON p.UserId = a.Id
    WHERE a.Id = @UserId AND a.Enabled = 1 AND a.SessionVersion = @SessionVersion;
END;
GO
CREATE OR ALTER PROCEDURE dbo.AuthGetOwnPassword
    @UserId bigint,
    @SessionVersion int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT a.Id, a.Login, a.PasswordHash, a.Enabled, a.MustChangePassword, a.SessionVersion
    FROM dbo.Account AS a
    WHERE a.Id = @UserId AND a.Enabled = 1 AND a.SessionVersion = @SessionVersion
      AND EXISTS (SELECT 1 FROM dbo.EffectivePermission WHERE UserId = @UserId AND PermissionCode = 'account.self');
END;
GO
CREATE OR ALTER PROCEDURE dbo.AuthEndSession
    @UserId bigint,
    @SessionVersion int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL READ COMMITTED;

    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;

    UPDATE dbo.Account
    SET SessionVersion = SessionVersion + 1
    WHERE Id = @UserId AND Enabled = 1 AND SessionVersion = @SessionVersion;
    COMMIT TRANSACTION;
END;
GO
CREATE OR ALTER PROCEDURE dbo.AuthChangeOwnPassword
    @UserId bigint,
    @SessionVersion int,
    @PasswordHash nvarchar(512)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL READ COMMITTED;

    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;

    UPDATE dbo.Account
    SET PasswordHash = @PasswordHash, MustChangePassword = 0, SessionVersion = SessionVersion + 1
    WHERE Id = @UserId AND Enabled = 1 AND SessionVersion = @SessionVersion
      AND EXISTS (SELECT 1 FROM dbo.EffectivePermission WHERE UserId = @UserId AND PermissionCode = 'account.self');
    DECLARE @Changed bit = @@ROWCOUNT;
    COMMIT TRANSACTION;
    SELECT @Changed;
END;
