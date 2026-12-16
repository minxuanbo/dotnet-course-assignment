-- #38 课题收藏。部署方在一个事务内按 GO 分批执行；仅末批绑定 @AppLogin。
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'dbo.Favorite', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Favorite
    (
        StudentId bigint NOT NULL CONSTRAINT FK_Favorite_Student REFERENCES dbo.Student(UserId),
        TopicId bigint NOT NULL CONSTRAINT FK_Favorite_Topic REFERENCES dbo.Topic(Id),
        CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_Favorite_CreatedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_Favorite PRIMARY KEY (StudentId, TopicId)
    );
    CREATE INDEX IX_Favorite_StudentCreated ON dbo.Favorite (StudentId, CreatedAt DESC, TopicId DESC);
END;
GO
CREATE OR ALTER PROCEDURE dbo.AddFavorite
    @UserId bigint, @SessionVersion int, @TopicId bigint
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @LockResult int;
        EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
            @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
        IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;

        IF NOT EXISTS (
            SELECT 1 FROM dbo.Account a JOIN dbo.Student s ON s.UserId = a.Id
            JOIN dbo.EffectivePermission p ON p.UserId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'favorite.manage'
        ) THROW 52000, 'Favorite access denied.', 1;

        IF @TopicId IS NULL OR @TopicId <= 0
            THROW 52001, 'Topic unavailable.', 1;

        -- 重复收藏保持幂等，即使该题此后已撤回也不再改写或新增。
        IF NOT EXISTS (SELECT 1 FROM dbo.Favorite WHERE StudentId = @UserId AND TopicId = @TopicId)
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM dbo.Topic WHERE Id = @TopicId AND State = 'Published')
                THROW 52001, 'Topic unavailable.', 1;
            INSERT dbo.Favorite (StudentId, TopicId, CreatedAt)
            VALUES (@UserId, @TopicId, SYSUTCDATETIME());
        END;

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.RemoveFavorite
    @UserId bigint, @SessionVersion int, @TopicId bigint
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @LockResult int;
        EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
            @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
        IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;

        IF NOT EXISTS (
            SELECT 1 FROM dbo.Account a JOIN dbo.Student s ON s.UserId = a.Id
            JOIN dbo.EffectivePermission p ON p.UserId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'favorite.manage'
        ) THROW 52000, 'Favorite access denied.', 1;

        IF @TopicId IS NULL OR @TopicId <= 0
            THROW 52001, 'Topic unavailable.', 1;

        -- 取消收藏只删除本人的收藏行，不触碰报名记录或名额。
        DELETE dbo.Favorite WHERE StudentId = @UserId AND TopicId = @TopicId;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.FavoriteStatus
    @UserId bigint, @SessionVersion int, @TopicId bigint
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        IF NOT EXISTS (
            SELECT 1 FROM dbo.Account a JOIN dbo.Student s ON s.UserId = a.Id
            JOIN dbo.EffectivePermission p ON p.UserId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'favorite.manage'
        ) THROW 52000, 'Favorite access denied.', 1;

        SELECT CONVERT(bit, CASE WHEN EXISTS
            (SELECT 1 FROM dbo.Favorite WHERE StudentId = @UserId AND TopicId = @TopicId)
            THEN 1 ELSE 0 END);
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.MyFavorites
    @UserId bigint, @SessionVersion int, @Q nvarchar(120) = NULL,
    @Offset bigint = 0, @PageSize int = 20
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        IF NOT EXISTS (
            SELECT 1 FROM dbo.Account a JOIN dbo.Student s ON s.UserId = a.Id
            JOIN dbo.EffectivePermission p ON p.UserId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'favorite.manage'
        ) THROW 52000, 'Favorite access denied.', 1;
        IF @Offset < 0 OR @PageSize NOT IN (10, 20, 50)
            THROW 52002, 'Invalid favorites page.', 1;

        SET @Q = NULLIF(TRIM(@Q), N'');
        DECLARE @Now datetime2(7) = SYSUTCDATETIME();
        SELECT f.TopicId, t.Title, a.DisplayName AS Lead, b.SchoolYear, f.CreatedAt, t.State,
               ISNULL(c.Approved, 0) AS Approved, t.Quota, w.RegistrationState
        INTO #Matches
        FROM dbo.Favorite f
        JOIN dbo.Topic t ON t.Id = f.TopicId
        JOIN dbo.Batch b ON b.Id = t.BatchId
        JOIN dbo.Account a ON a.Id = t.LeadId
        LEFT JOIN dbo.TopicCounts c ON c.TopicId = t.Id
        CROSS APPLY dbo.BatchWindowState(@Now, b.RegistrationEnabled, b.RegStart, b.RegEnd, b.ReviewStart, b.ReviewEnd) w
        WHERE f.StudentId = @UserId
          AND (@Q IS NULL OR CHARINDEX(@Q, t.Title) > 0);

        SELECT COUNT(*) FROM #Matches;
        SELECT TopicId, Title, Lead, SchoolYear,
               CASE WHEN State = 'Withdrawn' THEN N'已撤回'
                    WHEN Approved >= Quota THEN N'已满'
                    WHEN RegistrationState = 0 THEN N'已关闭'
                    WHEN RegistrationState = 1 THEN N'未开始'
                    WHEN RegistrationState = 3 THEN N'已截止'
                    ELSE N'可报名' END AS Status,
               CreatedAt,
               CONVERT(bit, CASE WHEN State = 'Withdrawn' THEN 1 ELSE 0 END) AS Withdrawn
        FROM #Matches
        ORDER BY CreatedAt DESC, TopicId DESC
        OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
-- 权限种子与应用身份授权。重复部署不覆盖后续改过的说明、启停或角色分配。
SET XACT_ABORT ON;
IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE Code = 'favorite.manage')
BEGIN
    INSERT dbo.Permission (Code, Label) VALUES ('favorite.manage', N'收藏课题');
    DECLARE @StudentRole bigint = (SELECT TOP (1) Id FROM dbo.Role WHERE Name = N'学生');
    IF @StudentRole IS NULL THROW 52009, 'Student role is missing.', 1;
    INSERT dbo.RolePermission (RoleId, PermissionCode) VALUES (@StudentRole, 'favorite.manage');
END;
IF @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL OR @AppLogin IN (N'dbo', N'guest', N'public')
    THROW 52010, 'Use the dedicated application database user from #03.', 1;
DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.AddFavorite TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.RemoveFavorite TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.FavoriteStatus TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.MyFavorites TO ' + @UserName + N';');
