-- Apply after the baseline, including the auth seed and 010. Bind @AppLogin in the final batch.
IF COL_LENGTH('dbo.Permission', 'Enabled') IS NULL
    ALTER TABLE dbo.Permission ADD Enabled bit NOT NULL CONSTRAINT DF_Permission_Enabled DEFAULT 1;
IF COL_LENGTH('dbo.Permission', 'RV') IS NULL
    ALTER TABLE dbo.Permission ADD RV rowversion NOT NULL;
GO
CREATE OR ALTER VIEW dbo.EffectivePermission
AS
    SELECT DISTINCT ur.UserId, rp.PermissionCode
    FROM dbo.UserRole AS ur
    JOIN dbo.Role AS r ON r.Id = ur.RoleId AND r.Enabled = 1
    JOIN dbo.RolePermission AS rp ON rp.RoleId = r.Id
    JOIN dbo.Permission AS p ON p.Code = rp.PermissionCode AND p.Enabled = 1;
GO
-- Preserve the A5 result shape and all bindings, including temporarily inactive ones.
CREATE OR ALTER PROCEDURE dbo.RoleRead
    @UserId bigint, @SessionVersion int, @RoleId bigint, @IncludePermissions bit
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @Required varchar(64) = CASE WHEN @IncludePermissions = 1 THEN 'role.grant' ELSE 'role.manage' END;
        EXEC dbo.RoleRequireAccess @UserId, @SessionVersion, @Required;
        IF NOT EXISTS (SELECT 1 FROM dbo.Role WHERE Id = @RoleId)
            THROW 51071, 'Role not found.', 1;

        SELECT Id, Name, Enabled, RV, (SELECT COUNT(*) FROM dbo.UserRole WHERE RoleId = @RoleId) AS AssignedAccounts
        FROM dbo.Role WHERE Id = @RoleId;
        IF @IncludePermissions = 1
            SELECT p.Code, p.Label + CASE WHEN p.Enabled = 0 THEN N'（已停用）' ELSE N'' END AS Label,
                   CONVERT(bit, CASE WHEN rp.RoleId IS NULL THEN 0 ELSE 1 END) AS Selected
            FROM dbo.Permission AS p
            LEFT JOIN dbo.RolePermission AS rp ON rp.PermissionCode = p.Code AND rp.RoleId = @RoleId
            ORDER BY p.Code;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.PermissionList
    @UserId bigint, @SessionVersion int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        EXEC dbo.RoleRequireAccess @UserId, @SessionVersion, 'permission.manage';
        SELECT p.Code, p.Label, p.Enabled, p.RV,
               (SELECT COUNT(*) FROM dbo.RolePermission WHERE PermissionCode = p.Code) AS RoleCount
        FROM dbo.Permission AS p ORDER BY p.Code;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.PermissionSave
    @UserId bigint, @SessionVersion int, @Code nvarchar(max), @Label nvarchar(max),
    @Enabled bit, @Version binary(8) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @LockResult int;
        EXEC @LockResult = sys.sp_getapplock
            @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive', @LockOwner = 'Transaction',
            @DbPrincipal = 'public', @LockTimeout = 3000;
        IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
        EXEC dbo.RoleRequireAccess @UserId, @SessionVersion, 'permission.manage';

        SET @Label = TRIM(@Label);
        IF @Code IS NULL OR DATALENGTH(@Code) NOT BETWEEN 2 AND 128
           OR @Code COLLATE Latin1_General_100_BIN2 NOT LIKE N'[a-z]%'
           OR @Code COLLATE Latin1_General_100_BIN2 LIKE N'%[^a-z0-9._-]%'
           OR DATALENGTH(@Code) <> DATALENGTH(RTRIM(@Code))
           OR NULLIF(@Label, N'') IS NULL OR DATALENGTH(@Label) > 160 OR @Enabled IS NULL
            THROW 51075, 'Invalid permission.', 1;

        IF @Version IS NULL
            INSERT dbo.Permission (Code, Label, Enabled) VALUES (@Code, @Label, @Enabled);
        ELSE
        BEGIN
            UPDATE dbo.Permission SET Label = @Label, Enabled = @Enabled
            WHERE Code = CONVERT(varchar(64), @Code) AND RV = @Version;
            IF @@ROWCOUNT <> 1 THROW 51072, 'Permission version conflict.', 1;
            IF @Enabled = 0
            BEGIN
                EXEC dbo.RoleEnsureGrantAccess;
                IF NOT EXISTS (SELECT 1 FROM dbo.EffectivePermission
                               WHERE UserId = @UserId AND PermissionCode = 'permission.manage')
                    THROW 51074, 'Permission maintenance must remain available.', 1;
            END;
        END;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
SET XACT_ABORT ON;
IF NOT EXISTS (SELECT 1 FROM sys.database_principals
               WHERE name = @AppLogin AND principal_id > 4 AND type = 'S' AND sid = SUSER_SID(@AppLogin))
    THROW 51066, 'Missing application database user.', 1;

BEGIN TRANSACTION;
-- Bootstrap once. Redeployment must not undo a later grant removal or a label change.
IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE Code = 'permission.manage')
BEGIN
    INSERT dbo.Permission (Code, Label) VALUES ('permission.manage', N'维护权限点');
    INSERT dbo.RolePermission (RoleId, PermissionCode)
    SELECT r.Id, 'permission.manage'
    FROM dbo.Role AS r JOIN dbo.RolePermission AS rp ON rp.RoleId = r.Id
    WHERE r.Name = N'管理员' AND rp.PermissionCode = 'role.grant';
    IF @@ROWCOUNT <> 1 THROW 51074, 'Check the initial administrator role before deployment.', 1;
END;
DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.PermissionList TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.PermissionSave TO ' + @UserName + N';');
COMMIT TRANSACTION;
