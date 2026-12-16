-- After 050. Deploy all GO batches in one transaction, @AppLogin only in the final batch.
CREATE OR ALTER PROCEDURE dbo.ApplicationRoster
    @UserId bigint, @SessionVersion int, @TopicId bigint, @State varchar(16) = NULL,
    @Q nvarchar(120) = NULL, @Offset bigint = 0, @PageSize int = 20
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        IF NOT EXISTS (
            SELECT 1 FROM dbo.Account a JOIN dbo.Teacher t ON t.UserId = a.Id
            JOIN dbo.EffectivePermission p ON p.UserId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'roster.read'
              AND EXISTS (SELECT 1 FROM dbo.TopicScope(a.Id) s WHERE s.Id = @TopicId)
        ) THROW 51600, 'Roster access denied.', 1;

        SELECT a.Id INTO #Matches
        FROM dbo.Application a JOIN dbo.Student s ON s.UserId = a.StudentId
        JOIN dbo.Account u ON u.Id = s.UserId JOIN dbo.Major m ON m.Id = s.MajorId
        WHERE a.TopicId = @TopicId AND (@State IS NULL OR a.State = @State)
          AND (@Q IS NULL OR CHARINDEX(@Q, s.StudentNo) > 0 OR CHARINDEX(@Q, u.DisplayName) > 0
               OR CHARINDEX(@Q, m.Name) > 0);

        SELECT t.Title, t.Quota, ISNULL(c.Approved,0), t.State, w.ReviewState, (SELECT COUNT(*) FROM #Matches)
        FROM dbo.Topic t JOIN dbo.Batch b ON b.Id = t.BatchId
        LEFT JOIN dbo.TopicCounts c ON c.TopicId = t.Id
        CROSS APPLY dbo.BatchWindowState(SYSUTCDATETIME(),b.RegistrationEnabled,b.RegStart,b.RegEnd,b.ReviewStart,b.ReviewEnd) w
        WHERE t.Id = @TopicId;

        SELECT a.Id, a.RV, s.StudentNo, u.DisplayName, m.Name, a.Statement, a.State, a.SubmittedAt,
               r.DisplayName, a.ReviewedAt, a.RejectReason, a.WithdrawnAt, a.ClosedAt, a.CloseReason,
               e.DisplayName, a.ExitedAt, a.ExitReason, CONVERT(bit, IIF(a.StudentId = @UserId, 1, 0)) AS IsSelf
        FROM #Matches f JOIN dbo.Application a ON a.Id = f.Id
        JOIN dbo.Student s ON s.UserId = a.StudentId JOIN dbo.Account u ON u.Id = s.UserId
        JOIN dbo.Major m ON m.Id = s.MajorId
        LEFT JOIN dbo.Account r ON r.Id = a.ReviewedBy LEFT JOIN dbo.Account e ON e.Id = a.ExitedBy
        ORDER BY a.SubmittedAt DESC, a.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
-- Shared by ReviewReject and ReviewApprove. Call only after acquiring Graduation.Write.v1.
CREATE OR ALTER FUNCTION dbo.ReviewTarget
    (@UserId bigint, @SessionVersion int, @TopicId bigint, @ApplicationId bigint, @PermissionCode varchar(64))
RETURNS TABLE AS RETURN
(
    SELECT a.StudentId, a.State, a.RV, t.State AS TopicState, t.Quota, b.ReviewStart, b.ReviewEnd
    FROM dbo.Application a JOIN dbo.Topic t ON t.Id = a.TopicId JOIN dbo.Batch b ON b.Id = t.BatchId
    JOIN dbo.TopicScope(@UserId) s ON s.Id = a.TopicId
    WHERE a.Id = @ApplicationId AND a.TopicId = @TopicId AND EXISTS (
        SELECT 1 FROM dbo.Account u JOIN dbo.Teacher teacher ON teacher.UserId = u.Id
        JOIN dbo.EffectivePermission p ON p.UserId = u.Id
        WHERE u.Id = @UserId AND u.Enabled = 1 AND u.MustChangePassword = 0
          AND u.SessionVersion = @SessionVersion AND p.PermissionCode = @PermissionCode)
);
GO
CREATE OR ALTER PROCEDURE dbo.ReviewReject
    @UserId bigint, @SessionVersion int, @TopicId bigint, @ApplicationId bigint,
    @Version varbinary(8), @Reason nvarchar(max) = NULL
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

        DECLARE @Start datetime2(7), @End datetime2(7), @Ready bit;
        SELECT @Start = ReviewStart, @End = ReviewEnd,
               @Ready = IIF(TopicState = 'Published' AND State = 'Pending' AND RV = @Version, 1, 0)
        FROM dbo.ReviewTarget(@UserId, @SessionVersion, @TopicId, @ApplicationId, 'review.reject');
        IF @Start IS NULL THROW 51600, 'Review access denied.', 1;
        IF @Ready = 0 THROW 51601, 'Application changed.', 1;
        DECLARE @Now datetime2(7) = SYSUTCDATETIME();
        IF @Now < @Start OR @Now >= @End THROW 51602, 'Review window closed.', 1;
        SET @Reason = NULLIF(TRIM(NCHAR(9)+NCHAR(10)+NCHAR(13)+NCHAR(32)+NCHAR(160)+NCHAR(12288) FROM @Reason), N'');
        IF DATALENGTH(@Reason) > 1000 THROW 51603, 'Invalid reason.', 1;

        UPDATE dbo.Application SET State = 'Rejected', ReviewedBy = @UserId, ReviewedAt = @Now, RejectReason = @Reason
        WHERE Id = @ApplicationId AND TopicId = @TopicId AND State = 'Pending' AND RV = @Version;
        IF @@ROWCOUNT <> 1 THROW 51601, 'Application changed.', 1;
        INSERT dbo.AuditLog (OperatorId, ActionCode, ObjectType, ObjectId)
        VALUES (@UserId, 'review.reject', 'application', @ApplicationId);
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
IF @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL OR @AppLogin IN (N'dbo', N'guest', N'public')
    THROW 51604, 'Use the dedicated application database user from #03.', 1;
DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.ApplicationRoster TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.ReviewReject TO ' + @UserName + N';');
