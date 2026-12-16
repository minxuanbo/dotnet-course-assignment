-- Apply after 001-003, Grant-AppPermissions and 010, with snapshot isolation enabled.
-- Bind @AppLogin (sysname) only in the final batch.
CREATE OR ALTER PROCEDURE dbo.UserList
    @UserId bigint, @SessionVersion int, @Search nvarchar(80), @Enabled bit,
    @Page int, @PageSize int
WITH EXECUTE AS OWNER -- metadata visibility for the optional #10 Topic table
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        EXEC dbo.RoleRequireAccess @UserId, @SessionVersion, 'user.read';
        IF @Page IS NULL OR @Page < 1 OR @PageSize IS NULL OR @PageSize NOT IN (10, 20, 50)
            THROW 51060, 'Invalid page.', 1;

        DECLARE @Matches table (Id bigint PRIMARY KEY);
        INSERT @Matches
        SELECT Id FROM dbo.Account
        WHERE (@Enabled IS NULL OR Enabled = @Enabled)
          AND (@Search = N'' OR CHARINDEX(@Search, Login) > 0 OR CHARINDEX(@Search, DisplayName) > 0);

        DECLARE @Total int = @@ROWCOUNT;
        DECLARE @Last int = 1 + (CASE WHEN @Total > 0 THEN @Total - 1 ELSE 0 END) / @PageSize;
        IF @Page > @Last SET @Page = @Last;
        SELECT @Total AS Total, @Page AS Page;

        DECLARE @Rows table (Id bigint PRIMARY KEY, Titles nvarchar(max));
        INSERT @Rows (Id)
        SELECT Id FROM @Matches ORDER BY Id DESC
        OFFSET (@Page - 1) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY;

        IF OBJECT_ID(N'dbo.Topic', N'U') IS NOT NULL
           AND EXISTS (SELECT 1 FROM dbo.EffectivePermission WHERE UserId = @UserId AND PermissionCode = 'user.disable')
            UPDATE r SET Titles = (SELECT STRING_AGG(CONVERT(nvarchar(max), t.Title), N'、')
                                   FROM dbo.Topic AS t WHERE t.LeadId = r.Id AND t.State = 'Published')
            FROM @Rows AS r;

        SELECT a.Id, a.Login, a.DisplayName, a.Enabled, a.RV, s.StudentNo, m.Name, t.EmployeeNo, r.Titles
        FROM @Rows AS r
        JOIN dbo.Account AS a ON a.Id = r.Id
        LEFT JOIN dbo.Student AS s ON s.UserId = a.Id
        LEFT JOIN dbo.Major AS m ON m.Id = s.MajorId
        LEFT JOIN dbo.Teacher AS t ON t.UserId = a.Id
        ORDER BY a.Id DESC;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.UserCreateOptions
    @UserId bigint, @SessionVersion int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        EXEC dbo.RoleRequireAccess @UserId, @SessionVersion, 'user.create';
        SELECT Id, Name FROM dbo.Major ORDER BY Name;
        SELECT r.Id, r.Name FROM dbo.Role AS r
        JOIN dbo.RolePermission AS p ON p.RoleId = r.Id AND p.PermissionCode = 'account.self'
        WHERE r.Enabled = 1 AND EXISTS
            (SELECT 1 FROM dbo.EffectivePermission WHERE UserId = @UserId AND PermissionCode = 'user.grant')
        ORDER BY r.Name;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.UserCreate
    @UserId bigint, @SessionVersion int,
    @Login nvarchar(max), @DisplayName nvarchar(max), @PasswordHash nvarchar(max),
    @StudentNo nvarchar(max), @MajorId bigint, @EmployeeNo nvarchar(max), @RoleId bigint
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
        EXEC dbo.RoleRequireAccess @UserId, @SessionVersion, 'user.create';
        IF @RoleId IS NOT NULL
        BEGIN
            EXEC dbo.RoleRequireAccess @UserId, @SessionVersion, 'user.grant';
            IF NOT EXISTS (SELECT 1 FROM dbo.Role AS r JOIN dbo.RolePermission AS p ON p.RoleId = r.Id
                           WHERE r.Id = @RoleId AND r.Enabled = 1 AND p.PermissionCode = 'account.self')
                THROW 51065, 'Role unavailable for first login.', 1;
        END;

        SELECT @Login = TRIM(@Login), @DisplayName = TRIM(@DisplayName),
               @StudentNo = TRIM(@StudentNo), @EmployeeNo = TRIM(@EmployeeNo);
        IF NULLIF(@Login, N'') IS NULL OR DATALENGTH(@Login) > 128
           OR NULLIF(@DisplayName, N'') IS NULL OR DATALENGTH(@DisplayName) > 160
           OR NULLIF(@PasswordHash, N'') IS NULL OR DATALENGTH(@PasswordHash) > 1024
           OR (@StudentNo IS NULL AND @MajorId IS NOT NULL)
           OR (@StudentNo IS NOT NULL AND (@StudentNo = N'' OR DATALENGTH(@StudentNo) > 64
               OR NOT EXISTS (SELECT 1 FROM dbo.Major WHERE Id = @MajorId)))
           OR @EmployeeNo = N'' OR DATALENGTH(@EmployeeNo) > 64
            THROW 51060, 'Invalid account details.', 1;

        IF EXISTS (SELECT 1 FROM dbo.Account WHERE Login = @Login)
            THROW 51061, 'Duplicate login.', 1;
        IF EXISTS (SELECT 1 FROM dbo.Student WHERE StudentNo = @StudentNo)
            THROW 51062, 'Duplicate student number.', 1;
        IF EXISTS (SELECT 1 FROM dbo.Teacher WHERE EmployeeNo = @EmployeeNo)
            THROW 51063, 'Duplicate employee number.', 1;

        INSERT dbo.Account (Login, DisplayName, PasswordHash) VALUES (@Login, @DisplayName, @PasswordHash);
        DECLARE @Id bigint = SCOPE_IDENTITY();
        IF @StudentNo IS NOT NULL INSERT dbo.Student (UserId, StudentNo, MajorId) VALUES (@Id, @StudentNo, @MajorId);
        IF @EmployeeNo IS NOT NULL INSERT dbo.Teacher (UserId, EmployeeNo) VALUES (@Id, @EmployeeNo);
        IF @RoleId IS NOT NULL INSERT dbo.UserRole (UserId, RoleId) VALUES (@Id, @RoleId);
        INSERT dbo.AuditLog (OperatorId, ActionCode, ObjectType, ObjectId)
        VALUES (@UserId, 'account.create', 'account', @Id);
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.UserChange
    @UserId bigint, @SessionVersion int, @TargetId bigint, @Version binary(8),
    @Action varchar(16), @PasswordHash nvarchar(max) = NULL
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

        DECLARE @Permission varchar(64) = CASE @Action WHEN 'disable' THEN 'user.disable'
            WHEN 'enable' THEN 'user.enable' WHEN 'reset' THEN 'user.reset' END;
        IF @Permission IS NULL THROW 51060, 'Invalid action.', 1;
        EXEC dbo.RoleRequireAccess @UserId, @SessionVersion, @Permission;
        IF @Action = 'reset'
        BEGIN
            IF NULLIF(@PasswordHash, N'') IS NULL OR DATALENGTH(@PasswordHash) > 1024
                THROW 51060, 'Invalid password hash.', 1;
            IF NOT EXISTS (SELECT 1 FROM dbo.EffectivePermission WHERE UserId = @TargetId AND PermissionCode = 'account.self')
                THROW 51065, 'First password change unavailable.', 1;
        END;

        UPDATE dbo.Account SET
            Enabled = CASE WHEN @Action = 'disable' THEN 0 ELSE 1 END,
            SessionVersion = SessionVersion + 1,
            PasswordHash = CASE WHEN @Action = 'reset' THEN @PasswordHash ELSE PasswordHash END,
            MustChangePassword = CASE WHEN @Action = 'reset' THEN 1 ELSE MustChangePassword END
        WHERE Id = @TargetId AND RV = @Version AND Enabled = CASE WHEN @Action = 'enable' THEN 0 ELSE 1 END;
        IF @@ROWCOUNT <> 1 THROW 51064, 'Account version or state conflict.', 1;
        IF @Action = 'disable' EXEC dbo.RoleEnsureGrantAccess;
        INSERT dbo.AuditLog (OperatorId, ActionCode, ObjectType, ObjectId)
        VALUES (@UserId, CONCAT('account.', @Action), 'account', @TargetId);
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
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.UserList TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.UserCreateOptions TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.UserCreate TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.UserChange TO ' + @UserName + N';');
