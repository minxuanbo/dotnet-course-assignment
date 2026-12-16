-- After 092. Deploy all GO batches atomically. Bind @AppLogin only in the last batch.
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'dbo.Application', N'PdfKey') IS NULL
    ALTER TABLE dbo.Application ADD PdfKey uniqueidentifier NULL;
GO
CREATE OR ALTER PROCEDURE dbo.SubmitApplication
    @UserId bigint, @SessionVersion int, @TopicId bigint, @Statement nvarchar(max),
    @PdfKey uniqueidentifier = NULL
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
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'application.submit'
        ) THROW 51500, 'Student access denied.', 1;

        DECLARE @Whitespace nvarchar(25) =
            NCHAR(9) + NCHAR(10) + NCHAR(11) + NCHAR(12) + NCHAR(13) + NCHAR(32) + NCHAR(133)
            + NCHAR(160) + NCHAR(5760) + NCHAR(8192) + NCHAR(8193) + NCHAR(8194) + NCHAR(8195)
            + NCHAR(8196) + NCHAR(8197) + NCHAR(8198) + NCHAR(8199) + NCHAR(8200) + NCHAR(8201)
            + NCHAR(8202) + NCHAR(8232) + NCHAR(8233) + NCHAR(8239) + NCHAR(8287) + NCHAR(12288);
        SET @Statement = TRIM(@Whitespace FROM @Statement);
        IF @Statement IS NULL OR DATALENGTH(@Statement) NOT BETWEEN 2 AND 4000
            THROW 51501, 'Invalid statement.', 1;

        DECLARE @Now datetime2(7) = SYSUTCDATETIME(), @BatchId bigint, @Limit int, @Quota int, @Window int;
        SELECT @BatchId = b.Id, @Limit = b.WishLimit, @Quota = t.Quota, @Window = w.RegistrationState
        FROM dbo.Topic t JOIN dbo.Batch b ON b.Id = t.BatchId
        CROSS APPLY dbo.BatchWindowState(@Now,b.RegistrationEnabled,b.RegStart,b.RegEnd,b.ReviewStart,b.ReviewEnd) w
        WHERE t.Id = @TopicId AND t.State = 'Published';
        IF @BatchId IS NULL THROW 51502, 'Topic unavailable.', 1;
        IF @Window <> 2 THROW 51503, 'Registration closed.', 1;
        IF EXISTS (SELECT 1 FROM dbo.Application a JOIN dbo.Topic t ON t.Id=a.TopicId JOIN dbo.Batch b ON b.Id=t.BatchId
                   WHERE a.StudentId=@UserId AND a.ApprovedAt IS NOT NULL AND b.ResultMode='AfterReview'
                     AND b.ResultsPublishedAt IS NULL)
            THROW 51510, 'Result not published.', 1;
        IF EXISTS (SELECT 1 FROM dbo.Application WHERE StudentId = @UserId AND ApprovedAt IS NOT NULL)
            THROW 51504, 'Already admitted.', 1;
        IF EXISTS (SELECT 1 FROM dbo.Application WHERE StudentId = @UserId AND TopicId = @TopicId)
            THROW 51505, 'Duplicate application.', 1;
        IF (SELECT COUNT_BIG(*) FROM dbo.Application a JOIN dbo.Topic t ON t.Id = a.TopicId
            WHERE a.StudentId = @UserId AND t.BatchId = @BatchId AND a.State = 'Pending') >= @Limit - 1
            THROW 51506, 'Wish limit reached.', 1;
        IF EXISTS (SELECT 1 FROM dbo.TopicCounts WHERE TopicId = @TopicId AND Approved >= @Quota)
            THROW 51507, 'Topic full.', 1;

        INSERT dbo.Application (TopicId, StudentId, Statement, State, SubmittedAt, PdfKey)
        VALUES (@TopicId, @UserId, @Statement, 'Pending', @Now, @PdfKey);
        IF @@ROWCOUNT <> 1 THROW 51505, 'Application not inserted.', 1;
        INSERT dbo.AuditLog (OperatorId, ActionCode, ObjectType, ObjectId)
        VALUES (@UserId, 'application.submit', 'application', SCOPE_IDENTITY());
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.MyApplications
    @UserId bigint, @SessionVersion int, @Year smallint = NULL, @State varchar(16) = NULL,
    @Q nvarchar(120) = NULL, @Offset bigint = 0, @PageSize int = 20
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
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'application.mine'
        ) THROW 51500, 'Student access denied.', 1;

        DECLARE @Now datetime2(7) = SYSUTCDATETIME(), @Admitted bit = 0;
        IF EXISTS (SELECT 1 FROM dbo.Application WHERE StudentId = @UserId AND ApprovedAt IS NOT NULL)
            SET @Admitted = 1;

        -- Quotas count all pending choices in each batch, independent of the page and filters.
        SELECT b.SchoolYear, COUNT(CASE WHEN a.State = 'Pending' THEN 1 END) AS Pending,
               b.WishLimit - 1 AS MaxPending, w.RegistrationState,
               CONVERT(bit, CASE WHEN @Admitted=1 AND NOT EXISTS (SELECT 1 FROM dbo.Application x JOIN dbo.Topic xt ON xt.Id=x.TopicId JOIN dbo.Batch xb ON xb.Id=xt.BatchId
                   WHERE x.StudentId=@UserId AND x.ApprovedAt IS NOT NULL AND xb.ResultMode='AfterReview' AND xb.ResultsPublishedAt IS NULL) THEN 1 ELSE 0 END) AS ReapplyBlocked,
               CONVERT(bit, CASE WHEN EXISTS (SELECT 1 FROM dbo.Application x JOIN dbo.Topic xt ON xt.Id=x.TopicId
                   WHERE x.StudentId=@UserId AND xt.BatchId=b.Id AND
                     (x.State IN ('Approved','Rejected','Exited') OR (x.State='Invalidated' AND x.CloseCode='OTHER_ACCEPTED')) AND EXISTS
                     (SELECT 1 FROM dbo.Batch xb WHERE xb.Id=b.Id AND xb.ResultMode='AfterReview' AND xb.ResultsPublishedAt IS NULL)) THEN 1 ELSE 0 END) AS ResultPending
        FROM dbo.Batch b JOIN dbo.Topic t ON t.BatchId = b.Id
        LEFT JOIN dbo.Application a ON a.TopicId = t.Id AND a.StudentId = @UserId
        CROSS APPLY dbo.BatchWindowState(@Now,b.RegistrationEnabled,b.RegStart,b.RegEnd,b.ReviewStart,b.ReviewEnd) w
        WHERE a.Id IS NOT NULL OR (t.State = 'Published' AND w.RegistrationState = 2)
        GROUP BY b.Id, b.SchoolYear, b.WishLimit, w.RegistrationState
        ORDER BY b.SchoolYear DESC;

        SELECT a.Id, b.SchoolYear, t.Title,
               CASE WHEN b.ResultMode='AfterReview' AND b.ResultsPublishedAt IS NULL AND
                         (a.State IN ('Approved','Rejected','Exited') OR (a.State='Invalidated' AND a.CloseCode='OTHER_ACCEPTED'))
                    THEN 'Unpublished' ELSE a.State END AS VisibleState
        INTO #Mine
        FROM dbo.Application a JOIN dbo.Topic t ON t.Id = a.TopicId JOIN dbo.Batch b ON b.Id = t.BatchId
        WHERE a.StudentId = @UserId AND (@Year IS NULL OR b.SchoolYear = @Year)
          AND (@State IS NULL OR CASE WHEN b.ResultMode='AfterReview' AND b.ResultsPublishedAt IS NULL AND
                         (a.State IN ('Approved','Rejected','Exited') OR (a.State='Invalidated' AND a.CloseCode='OTHER_ACCEPTED'))
                    THEN 'Unpublished' ELSE a.State END = @State)
          AND (@Q IS NULL OR CHARINDEX(@Q, t.Title) > 0);
        SELECT COUNT(*) FROM #Mine;
        SELECT m.SchoolYear, m.Title, a.Statement, m.VisibleState, a.SubmittedAt,
               CASE WHEN m.VisibleState='Unpublished' THEN NULL ELSE COALESCE(a.ExitedAt,a.ClosedAt,a.WithdrawnAt,a.ReviewedAt) END AS HandledAt,
               CASE WHEN m.VisibleState='Unpublished' THEN NULL ELSE COALESCE(a.ExitReason,a.CloseReason,a.RejectReason) END AS Reason, a.Id, a.RV,
               CONVERT(bit, IIF(a.PdfKey IS NOT NULL, 1, 0)) AS HasPdf
        FROM #Mine m JOIN dbo.Application a ON a.Id = m.Id
        ORDER BY a.SubmittedAt DESC, a.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.EditApplicationStatement
    @UserId bigint, @SessionVersion int, @ApplicationId bigint, @Version varbinary(max),
    @Statement nvarchar(max), @PdfKey uniqueidentifier = NULL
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
            JOIN dbo.Application x ON x.StudentId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'application.submit'
              AND x.Id = @ApplicationId
        ) THROW 51500, 'Student access denied.', 1;

        DECLARE @Whitespace nvarchar(25) =
            NCHAR(9) + NCHAR(10) + NCHAR(11) + NCHAR(12) + NCHAR(13) + NCHAR(32) + NCHAR(133)
            + NCHAR(160) + NCHAR(5760) + NCHAR(8192) + NCHAR(8193) + NCHAR(8194) + NCHAR(8195)
            + NCHAR(8196) + NCHAR(8197) + NCHAR(8198) + NCHAR(8199) + NCHAR(8200) + NCHAR(8201)
            + NCHAR(8202) + NCHAR(8232) + NCHAR(8233) + NCHAR(8239) + NCHAR(8287) + NCHAR(12288);
        SET @Statement = TRIM(@Whitespace FROM @Statement);
        IF @Statement IS NULL OR DATALENGTH(@Statement) NOT BETWEEN 2 AND 4000
            THROW 51501, 'Invalid statement.', 1;

        DECLARE @Now datetime2(7) = SYSUTCDATETIME(), @Window int, @PreviousPdfKey uniqueidentifier;
        SELECT @Window = w.RegistrationState, @PreviousPdfKey = a.PdfKey
        FROM dbo.Application a JOIN dbo.Topic t ON t.Id = a.TopicId JOIN dbo.Batch b ON b.Id = t.BatchId
        CROSS APPLY dbo.BatchWindowState(@Now,b.RegistrationEnabled,b.RegStart,b.RegEnd,b.ReviewStart,b.ReviewEnd) w
        WHERE a.Id = @ApplicationId AND a.StudentId = @UserId AND a.State = 'Pending'
          AND DATALENGTH(@Version) = 8 AND a.RV = @Version;
        IF @Window IS NULL THROW 51509, 'Application changed.', 1;
        IF @Window <> 2 THROW 51503, 'Registration closed.', 1;

        UPDATE dbo.Application SET Statement = @Statement, PdfKey = COALESCE(@PdfKey, PdfKey)
        WHERE Id = @ApplicationId AND StudentId = @UserId AND State = 'Pending' AND RV = @Version;
        IF @@ROWCOUNT <> 1 THROW 51509, 'Application changed.', 1;
        SELECT CASE WHEN @PdfKey IS NOT NULL THEN @PreviousPdfKey END AS PreviousPdfKey;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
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
               e.DisplayName, a.ExitedAt, a.ExitReason, CONVERT(bit, IIF(a.StudentId = @UserId, 1, 0)) AS IsSelf,
               CONVERT(bit, IIF(a.PdfKey IS NOT NULL, 1, 0)) AS HasPdf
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
CREATE OR ALTER PROCEDURE dbo.ReadApplicationPdf
    @UserId bigint, @SessionVersion int, @ApplicationId bigint
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
    BEGIN TRY
        BEGIN TRANSACTION;
        IF NOT EXISTS (
            SELECT 1 FROM dbo.Account a
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion
        ) THROW 51500, 'Application PDF access denied.', 1;

        DECLARE @Allowed bit = 0, @PdfKey uniqueidentifier;
        SELECT @Allowed = 1, @PdfKey = a.PdfKey
        FROM dbo.Application a
        WHERE a.Id = @ApplicationId AND (
            (a.StudentId = @UserId AND EXISTS (
                SELECT 1 FROM dbo.EffectivePermission p
                WHERE p.UserId = @UserId AND p.PermissionCode = 'application.mine'
            ))
            OR EXISTS (
                SELECT 1 FROM dbo.EffectivePermission p
                WHERE p.UserId = @UserId AND p.PermissionCode = 'roster.read'
                  AND EXISTS (SELECT 1 FROM dbo.TopicScope(@UserId) s WHERE s.Id = a.TopicId)
            )
        );
        IF @Allowed = 0 THROW 51600, 'Application PDF access denied.', 1;
        SELECT @PdfKey AS PdfKey;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
IF @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL OR @AppLogin IN (N'dbo', N'guest', N'public')
    THROW 51508, 'Use the dedicated application database user from #03.', 1;
DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.SubmitApplication TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.MyApplications TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.EditApplicationStatement TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.ApplicationRoster TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.ReadApplicationPdf TO ' + @UserName + N';');
