-- After 092. Deploy all GO batches in one transaction; bind @AppLogin only in the final batch.
CREATE OR ALTER PROCEDURE dbo.ExitHistory
    @UserId bigint,
    @SessionVersion int,
    @Topic nvarchar(max) = NULL,
    @Handler nvarchar(max) = NULL,
    @FromUtc datetime2 = NULL,
    @ToUtcExclusive datetime2 = NULL,
    @Offset bigint = 0,
    @PageSize int = 20
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        IF NOT EXISTS (
            SELECT 1 FROM dbo.Account a
            JOIN dbo.EffectivePermission p ON p.UserId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'exit.read'
        ) THROW 51700, 'Exit history access denied.', 1;

        SET @Topic = NULLIF(TRIM(@Topic), N'');
        SET @Handler = NULLIF(TRIM(@Handler), N'');
        IF @Offset IS NULL OR @Offset < 0 OR @PageSize IS NULL OR @PageSize NOT IN (10, 20, 50)
            OR (@Topic IS NOT NULL AND DATALENGTH(@Topic) > 240)
            OR (@Handler IS NOT NULL AND DATALENGTH(@Handler) > 160)
            OR (@FromUtc IS NOT NULL AND @ToUtcExclusive IS NOT NULL AND @FromUtc >= @ToUtcExclusive)
            THROW 51701, 'Invalid exit history query.', 1;

        SELECT COUNT(*)
        FROM dbo.Application a
        JOIN dbo.Topic t ON t.Id = a.TopicId
        JOIN dbo.Student s ON s.UserId = a.StudentId
        JOIN dbo.Account sa ON sa.Id = s.UserId
        JOIN dbo.Teacher ht ON ht.UserId = a.ExitedBy
        JOIN dbo.Account ha ON ha.Id = ht.UserId
        WHERE a.State = 'Exited'
          AND (@Topic IS NULL OR CHARINDEX(@Topic, t.Title) > 0)
          AND (@Handler IS NULL OR CHARINDEX(@Handler, ha.DisplayName) > 0
               OR CHARINDEX(@Handler, ht.EmployeeNo) > 0)
          AND (@FromUtc IS NULL OR a.ExitedAt >= @FromUtc)
          AND (@ToUtcExclusive IS NULL OR a.ExitedAt < @ToUtcExclusive);

        SELECT a.Id, s.StudentNo, sa.DisplayName, t.Title, ha.DisplayName, ht.EmployeeNo,
               a.ExitedAt, a.ExitReason, a.ApprovedAt
        FROM dbo.Application a
        JOIN dbo.Topic t ON t.Id = a.TopicId
        JOIN dbo.Student s ON s.UserId = a.StudentId
        JOIN dbo.Account sa ON sa.Id = s.UserId
        JOIN dbo.Teacher ht ON ht.UserId = a.ExitedBy
        JOIN dbo.Account ha ON ha.Id = ht.UserId
        WHERE a.State = 'Exited'
          AND (@Topic IS NULL OR CHARINDEX(@Topic, t.Title) > 0)
          AND (@Handler IS NULL OR CHARINDEX(@Handler, ha.DisplayName) > 0
               OR CHARINDEX(@Handler, ht.EmployeeNo) > 0)
          AND (@FromUtc IS NULL OR a.ExitedAt >= @FromUtc)
          AND (@ToUtcExclusive IS NULL OR a.ExitedAt < @ToUtcExclusive)
        ORDER BY a.ExitedAt DESC, a.Id DESC
        OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
SET XACT_ABORT ON;
IF @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL OR @AppLogin IN (N'dbo', N'guest', N'public')
    THROW 51702, 'Use the dedicated application database user from #03.', 1;

BEGIN TRANSACTION;
-- Bootstrap once. Redeployment must not undo later assignment removal or label changes.
IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE Code = 'exit.read')
BEGIN
    INSERT dbo.Permission (Code, Label) VALUES ('exit.read', N'查看退出记录');
    INSERT dbo.RolePermission (RoleId, PermissionCode)
    SELECT r.Id, 'exit.read' FROM dbo.Role r WHERE r.Name = N'管理员';
    IF @@ROWCOUNT <> 1 THROW 51703, 'Check the initial administrator role before deployment.', 1;
END;

DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.ExitHistory TO ' + @UserName + N';');
COMMIT TRANSACTION;
