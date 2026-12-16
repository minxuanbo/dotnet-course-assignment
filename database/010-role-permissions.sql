-- Requires 001-auth-schema.sql, 002-auth-procedures.sql and ALLOW_SNAPSHOT_ISOLATION ON.
-- Permission lists use OPENJSON (database compatibility level 130 or later).
CREATE OR ALTER PROCEDURE dbo.RoleRequireAccess
    @UserId bigint,
    @SessionVersion int,
    @PermissionCode varchar(64)
AS
BEGIN
    SET NOCOUNT ON;
    IF NOT EXISTS
    (
        SELECT 1
        FROM dbo.Account AS a
        INNER JOIN dbo.EffectivePermission AS p ON p.UserId = a.Id
        WHERE a.Id = @UserId AND a.SessionVersion = @SessionVersion
          AND a.Enabled = 1 AND a.MustChangePassword = 0
          AND (p.PermissionCode = @PermissionCode
               OR (@PermissionCode IS NULL AND p.PermissionCode IN ('role.manage', 'role.grant')))
    )
        THROW 51070, 'Role operation forbidden.', 1;
END;
GO
CREATE OR ALTER PROCEDURE dbo.RoleEnsureGrantAccess
AS
BEGIN
    SET NOCOUNT ON;
    -- Call under Graduation.Write.v1 after applying the proposed change.
    IF NOT EXISTS
    (
        SELECT 1
        FROM dbo.Account AS a
        INNER JOIN dbo.EffectivePermission AS p ON p.UserId = a.Id
        WHERE a.Enabled = 1 AND p.PermissionCode = 'role.grant'
          AND (a.MustChangePassword = 0 OR EXISTS
              (SELECT 1 FROM dbo.EffectivePermission WHERE UserId = a.Id AND PermissionCode = 'account.self'))
    )
        THROW 51074, 'The last usable role grant entry must remain available.', 1;
END;
GO
CREATE OR ALTER PROCEDURE dbo.RoleList
    @UserId bigint,
    @SessionVersion int,
    @Search nvarchar(64),
    @Page int,
    @PageSize int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;

    BEGIN TRY
        BEGIN TRANSACTION;
        EXEC dbo.RoleRequireAccess @UserId, @SessionVersion, NULL;

        IF @Page IS NULL OR @Page < 1 OR @PageSize IS NULL OR @PageSize NOT IN (10, 20, 50)
            THROW 51075, 'Invalid role list page.', 1;

        DECLARE @Total int =
            (SELECT COUNT(*) FROM dbo.Role WHERE @Search = N'' OR CHARINDEX(@Search, Name) > 0);
        DECLARE @LastPage int = CASE WHEN @Total = 0 THEN 1 ELSE 1 + (@Total - 1) / @PageSize END;
        IF @Page > @LastPage SET @Page = @LastPage;

        SELECT @Total AS Total, @Page AS Page;
        SELECT Id, Name, Enabled
        FROM dbo.Role
        WHERE @Search = N'' OR CHARINDEX(@Search, Name) > 0
        ORDER BY Name, Id
        OFFSET (CONVERT(bigint, @Page) - 1) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY;

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.RoleRead
    @UserId bigint,
    @SessionVersion int,
    @RoleId bigint,
    @IncludePermissions bit
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;

    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @PermissionCode varchar(64) =
            CASE WHEN @IncludePermissions = 1 THEN 'role.grant' ELSE 'role.manage' END;
        EXEC dbo.RoleRequireAccess @UserId, @SessionVersion, @PermissionCode;

        IF NOT EXISTS (SELECT 1 FROM dbo.Role WHERE Id = @RoleId)
            THROW 51071, 'Role not found.', 1;

        SELECT Id, Name, Enabled, RV, (SELECT COUNT(*) FROM dbo.UserRole WHERE RoleId = @RoleId) AS AssignedAccounts
        FROM dbo.Role
        WHERE Id = @RoleId;

        IF @IncludePermissions = 1
            SELECT p.Code, p.Label, CONVERT(bit, CASE WHEN rp.RoleId IS NULL THEN 0 ELSE 1 END) AS Selected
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
CREATE OR ALTER PROCEDURE dbo.RoleSave
    @UserId bigint,
    @SessionVersion int,
    @Name nvarchar(max),
    @RoleId bigint = NULL,
    @Enabled bit = NULL,
    @Version binary(8) = NULL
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

        EXEC dbo.RoleRequireAccess @UserId, @SessionVersion, 'role.manage';

        SET @Name = TRIM(@Name);
        IF @Name IS NULL OR @Name = N'' OR DATALENGTH(@Name) > 128
            THROW 51075, 'Invalid role name.', 1;

        IF @RoleId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.Role WHERE Id = @RoleId AND RV = @Version)
            THROW 51072, 'Role version conflict.', 1;

        IF EXISTS (SELECT 1 FROM dbo.Role WHERE Name = @Name AND (@RoleId IS NULL OR Id <> @RoleId))
            THROW 51073, 'Role name already exists.', 1;

        DECLARE @AuditRoleId bigint = @RoleId;
        IF @RoleId IS NULL
        BEGIN
            INSERT dbo.Role (Name) VALUES (@Name);
            SET @AuditRoleId = SCOPE_IDENTITY();
        END
        ELSE
        BEGIN
            IF @Enabled IS NULL THROW 51075, 'Invalid role state.', 1;
            UPDATE dbo.Role SET Name = @Name, Enabled = @Enabled WHERE Id = @RoleId AND RV = @Version;
            IF @@ROWCOUNT <> 1 THROW 51072, 'Role version conflict.', 1;
            IF @Enabled = 0 EXEC dbo.RoleEnsureGrantAccess;
        END;

        INSERT dbo.AuditLog (OperatorId, ActionCode, ObjectType, ObjectId)
        VALUES (@UserId, IIF(@RoleId IS NULL, 'role.create', 'role.update'), 'role', @AuditRoleId);

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.SaveRolePermissions
    @UserId bigint,
    @SessionVersion int,
    @RoleId bigint,
    @Version binary(8),
    @Permissions nvarchar(max)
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

        EXEC dbo.RoleRequireAccess @UserId, @SessionVersion, 'role.grant';

        IF NOT EXISTS (SELECT 1 FROM dbo.Role WHERE Id = @RoleId AND RV = @Version)
            THROW 51072, 'Role version conflict.', 1;
        IF ISNULL(ISJSON(@Permissions, ARRAY), 0) <> 1
            THROW 51075, 'Invalid permission set.', 1;

        DECLARE @Selected table (Code varchar(64) COLLATE Latin1_General_100_BIN2 NULL);
        INSERT @Selected (Code)
        SELECT p.Code
        FROM OPENJSON(@Permissions) AS j
        LEFT JOIN dbo.Permission AS p
          ON j.[type] = 1
         AND j.value COLLATE Latin1_General_100_BIN2 = CONVERT(nvarchar(64), p.Code)
         AND DATALENGTH(j.value) = DATALENGTH(CONVERT(nvarchar(64), p.Code));

        IF EXISTS (SELECT 1 FROM @Selected WHERE Code IS NULL)
            THROW 51075, 'Unknown permission code.', 1;

        DELETE dbo.RolePermission WHERE RoleId = @RoleId;
        INSERT dbo.RolePermission (RoleId, PermissionCode)
        SELECT @RoleId, Code FROM @Selected GROUP BY Code;

        UPDATE dbo.Role SET Enabled = Enabled WHERE Id = @RoleId AND RV = @Version;
        IF @@ROWCOUNT <> 1 THROW 51072, 'Role version conflict.', 1;
        EXEC dbo.RoleEnsureGrantAccess;
        INSERT dbo.AuditLog (OperatorId, ActionCode, ObjectType, ObjectId)
        VALUES (@UserId, 'role.permissions', 'role', @RoleId);

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
