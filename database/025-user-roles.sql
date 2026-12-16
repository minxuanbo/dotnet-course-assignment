-- SQL Server 2022, compatibility >= 130, snapshot isolation ON. Apply after 010 and 015.
-- Bind @AppLogin (sysname) only in the final batch.
CREATE OR ALTER PROCEDURE dbo.UserRoles
    @UserId bigint, @SessionVersion int, @TargetId bigint
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        EXEC dbo.RoleRequireAccess @UserId, @SessionVersion, 'user.grant';
        IF NOT EXISTS (SELECT 1 FROM dbo.Account WHERE Id = @TargetId)
            THROW 51064, 'Account unavailable.', 1;

        SELECT Login, DisplayName, Enabled, RV FROM dbo.Account WHERE Id = @TargetId;
        SELECT r.Id, r.Name, r.Enabled, CONVERT(bit, CASE WHEN ur.RoleId IS NULL THEN 0 ELSE 1 END) AS Selected
        FROM dbo.Role AS r
        LEFT JOIN dbo.UserRole AS ur ON ur.RoleId = r.Id AND ur.UserId = @TargetId
        WHERE r.Enabled = 1 OR ur.RoleId IS NOT NULL
        ORDER BY Selected DESC, r.Name;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.SaveUserRoles
    @UserId bigint, @SessionVersion int, @TargetId bigint, @Version binary(8), @RoleIds nvarchar(max)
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
        EXEC dbo.RoleRequireAccess @UserId, @SessionVersion, 'user.grant';

        -- Advance RV without ending active sessions. AuthReadSession resolves the new union.
        UPDATE dbo.Account SET Enabled = Enabled WHERE Id = @TargetId AND RV = @Version;
        IF @@ROWCOUNT <> 1 THROW 51064, 'Account version conflict.', 1;
        IF ISNULL(ISJSON(@RoleIds, ARRAY), 0) <> 1 THROW 51060, 'Invalid role set.', 1;

        DECLARE @Selected table (Id bigint NULL);
        INSERT @Selected (Id)
        SELECT DISTINCT r.Id
        FROM OPENJSON(@RoleIds) AS j
        LEFT JOIN dbo.Role AS r ON j.[type] = 2 AND r.Id = TRY_CONVERT(bigint, j.value)
            AND (r.Enabled = 1 OR EXISTS
                (SELECT 1 FROM dbo.UserRole WHERE UserId = @TargetId AND RoleId = r.Id));
        IF EXISTS (SELECT 1 FROM @Selected WHERE Id IS NULL)
            THROW 51060, 'Unknown or disabled role.', 1;

        DELETE dbo.UserRole WHERE UserId = @TargetId;
        INSERT dbo.UserRole (UserId, RoleId) SELECT @TargetId, Id FROM @Selected;
        EXEC dbo.RoleEnsureGrantAccess;
        INSERT dbo.AuditLog (OperatorId, ActionCode, ObjectType, ObjectId)
        VALUES (@UserId, 'user.roles', 'account', @TargetId);
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
IF NOT EXISTS (SELECT 1 FROM sys.database_principals
               WHERE name = @AppLogin AND principal_id > 4 AND type = 'S' AND sid = SUSER_SID(@AppLogin))
    THROW 51066, 'Missing application database user.', 1;
DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.UserRoles TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.SaveUserRoles TO ' + @UserName + N';');
