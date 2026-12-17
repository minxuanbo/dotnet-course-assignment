-- After 092. Deploy all GO batches in one transaction; bind @AppLogin only in the final batch.
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;

IF COL_LENGTH(N'dbo.Application', N'CorrectedBy') IS NULL
    ALTER TABLE dbo.Application ADD CorrectedBy bigint NULL
        CONSTRAINT FK_App_CorrectedBy REFERENCES dbo.Account(Id);
IF COL_LENGTH(N'dbo.Application', N'CorrectedAt') IS NULL
    ALTER TABLE dbo.Application ADD CorrectedAt datetime2(3) NULL;
IF COL_LENGTH(N'dbo.Application', N'CorrectionReason') IS NULL
    ALTER TABLE dbo.Application ADD CorrectionReason nvarchar(500) NULL;

IF OBJECT_ID(N'dbo.AdmissionCorrection', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AdmissionCorrection
    (
        Id bigint IDENTITY CONSTRAINT PK_AdmissionCorrection PRIMARY KEY,
        ApplicationId bigint NOT NULL
            CONSTRAINT FK_AdmissionCorrection_Application REFERENCES dbo.Application(Id),
        OriginalState varchar(16) COLLATE Latin1_General_100_BIN2 NOT NULL,
        OriginalApprovedAt datetime2(3) NOT NULL,
        CorrectedBy bigint NOT NULL
            CONSTRAINT FK_AdmissionCorrection_Account REFERENCES dbo.Account(Id),
        CorrectedAt datetime2(3) NOT NULL,
        Reason nvarchar(500) NOT NULL,
        CONSTRAINT UQ_AdmissionCorrection_Application UNIQUE (ApplicationId),
        CONSTRAINT CK_AdmissionCorrection_Original CHECK (OriginalState = 'Approved'),
        CONSTRAINT CK_AdmissionCorrection_Time CHECK (CorrectedAt >= OriginalApprovedAt),
        CONSTRAINT CK_AdmissionCorrection_Reason CHECK
            (LEN(TRIM(NCHAR(9)+NCHAR(10)+NCHAR(11)+NCHAR(12)+NCHAR(13)+NCHAR(32)+NCHAR(133)
                      +NCHAR(160)+NCHAR(5760)+NCHAR(8192)+NCHAR(8193)+NCHAR(8194)+NCHAR(8195)
                      +NCHAR(8196)+NCHAR(8197)+NCHAR(8198)+NCHAR(8199)+NCHAR(8200)+NCHAR(8201)
                      +NCHAR(8202)+NCHAR(8232)+NCHAR(8233)+NCHAR(8239)+NCHAR(8287)+NCHAR(12288)
                      FROM Reason)) > 0)
    );
END;
GO
-- Recreate the state checks because they are part of the published transition contract.
IF EXISTS (SELECT 1 FROM sys.check_constraints
           WHERE parent_object_id = OBJECT_ID(N'dbo.Application') AND name = N'CK_App_State')
    ALTER TABLE dbo.Application DROP CONSTRAINT CK_App_State;
IF EXISTS (SELECT 1 FROM sys.check_constraints
           WHERE parent_object_id = OBJECT_ID(N'dbo.Application') AND name = N'CK_App_Review')
    ALTER TABLE dbo.Application DROP CONSTRAINT CK_App_Review;
IF EXISTS (SELECT 1 FROM sys.check_constraints
           WHERE parent_object_id = OBJECT_ID(N'dbo.Application') AND name = N'CK_App_Approval')
    ALTER TABLE dbo.Application DROP CONSTRAINT CK_App_Approval;
IF EXISTS (SELECT 1 FROM sys.check_constraints
           WHERE parent_object_id = OBJECT_ID(N'dbo.Application') AND name = N'CK_App_Correction')
    ALTER TABLE dbo.Application DROP CONSTRAINT CK_App_Correction;

ALTER TABLE dbo.Application ADD
    CONSTRAINT CK_App_State CHECK
        (State IN ('Pending','Withdrawn','Rejected','Invalidated','Approved','Exited','Corrected')),
    CONSTRAINT CK_App_Review CHECK
        ((State IN ('Rejected','Approved','Exited','Corrected') AND ReviewedBy IS NOT NULL
          AND ReviewedAt IS NOT NULL AND ReviewedAt >= SubmittedAt)
         OR (State NOT IN ('Rejected','Approved','Exited','Corrected')
             AND ReviewedBy IS NULL AND ReviewedAt IS NULL)),
    CONSTRAINT CK_App_Approval CHECK
        ((State IN ('Approved','Exited','Corrected') AND ApprovedAt IS NOT NULL AND ApprovedAt = ReviewedAt)
         OR (State NOT IN ('Approved','Exited','Corrected') AND ApprovedAt IS NULL)),
    CONSTRAINT CK_App_Correction CHECK
        ((State = 'Corrected' AND CorrectedBy IS NOT NULL AND CorrectedAt IS NOT NULL
          AND CorrectionReason IS NOT NULL AND CorrectedAt >= ApprovedAt
          AND LEN(TRIM(NCHAR(9)+NCHAR(10)+NCHAR(11)+NCHAR(12)+NCHAR(13)+NCHAR(32)+NCHAR(133)
                      +NCHAR(160)+NCHAR(5760)+NCHAR(8192)+NCHAR(8193)+NCHAR(8194)+NCHAR(8195)
                      +NCHAR(8196)+NCHAR(8197)+NCHAR(8198)+NCHAR(8199)+NCHAR(8200)+NCHAR(8201)
                      +NCHAR(8202)+NCHAR(8232)+NCHAR(8233)+NCHAR(8239)+NCHAR(8287)+NCHAR(12288)
                      FROM CorrectionReason)) > 0)
         OR (State <> 'Corrected' AND CorrectedBy IS NULL AND CorrectedAt IS NULL
             AND CorrectionReason IS NULL));
GO
CREATE OR ALTER PROCEDURE dbo.AdmissionCorrectionList
    @UserId bigint, @SessionVersion int, @Status varchar(16) = 'Current',
    @Q nvarchar(120) = NULL, @Offset bigint = 0, @PageSize int = 20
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
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'admission.correct'
        ) THROW 51600, 'Admission correction access denied.', 1;

        SET @Status = LTRIM(RTRIM(@Status));
        SET @Q = NULLIF(TRIM(@Q), N'');
        IF @Status IS NULL OR @Status NOT IN ('Current','Corrected','All')
           OR @Offset IS NULL OR @Offset < 0
           OR @PageSize IS NULL OR @PageSize NOT IN (10,20,50)
           OR (@Q IS NOT NULL AND DATALENGTH(@Q) > 240)
            THROW 51603, 'Invalid admission correction query.', 1;

        SELECT COUNT(*)
        FROM dbo.Application a
        JOIN dbo.Topic t ON t.Id = a.TopicId
        JOIN dbo.Student s ON s.UserId = a.StudentId
        JOIN dbo.Account u ON u.Id = s.UserId
        WHERE ((@Status = 'Current' AND a.State = 'Approved')
            OR (@Status = 'Corrected' AND a.State = 'Corrected')
            OR (@Status = 'All' AND a.State IN ('Approved','Corrected')))
          AND (@Q IS NULL OR CHARINDEX(@Q, s.StudentNo) > 0
               OR CHARINDEX(@Q, u.DisplayName) > 0 OR CHARINDEX(@Q, t.Title) > 0);

        SELECT a.Id, a.RV, a.State, b.SchoolYear, t.Title, s.StudentNo, u.DisplayName, m.Name,
               r.DisplayName, a.ReviewedAt,
               CASE WHEN a.State = 'Corrected' THEN ac.OriginalApprovedAt ELSE a.ApprovedAt END,
               c.DisplayName, ac.CorrectedAt, ac.Reason
        FROM dbo.Application a
        JOIN dbo.Topic t ON t.Id = a.TopicId
        JOIN dbo.Batch b ON b.Id = t.BatchId
        JOIN dbo.Student s ON s.UserId = a.StudentId
        JOIN dbo.Account u ON u.Id = s.UserId
        JOIN dbo.Major m ON m.Id = s.MajorId
        LEFT JOIN dbo.Account r ON r.Id = a.ReviewedBy
        LEFT JOIN dbo.AdmissionCorrection ac ON ac.ApplicationId = a.Id
        LEFT JOIN dbo.Account c ON c.Id = ac.CorrectedBy
        WHERE ((@Status = 'Current' AND a.State = 'Approved')
            OR (@Status = 'Corrected' AND a.State = 'Corrected')
            OR (@Status = 'All' AND a.State IN ('Approved','Corrected')))
          AND (@Q IS NULL OR CHARINDEX(@Q, s.StudentNo) > 0
               OR CHARINDEX(@Q, u.DisplayName) > 0 OR CHARINDEX(@Q, t.Title) > 0)
        ORDER BY CASE a.State WHEN 'Approved' THEN 0 ELSE 1 END,
                 COALESCE(ac.CorrectedAt, a.ApprovedAt) DESC, a.Id DESC
        OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.CorrectAdmission
    @UserId bigint, @SessionVersion int, @ApplicationId bigint,
    @Version varbinary(8), @Confirmed bit, @Reason nvarchar(max)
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
            SELECT 1 FROM dbo.Account a
            JOIN dbo.EffectivePermission p ON p.UserId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'admission.correct'
        ) THROW 51600, 'Admission correction access denied.', 1;

        DECLARE @Whitespace nvarchar(25) =
            NCHAR(9) + NCHAR(10) + NCHAR(11) + NCHAR(12) + NCHAR(13) + NCHAR(32) + NCHAR(133)
            + NCHAR(160) + NCHAR(5760) + NCHAR(8192) + NCHAR(8193) + NCHAR(8194) + NCHAR(8195)
            + NCHAR(8196) + NCHAR(8197) + NCHAR(8198) + NCHAR(8199) + NCHAR(8200) + NCHAR(8201)
            + NCHAR(8202) + NCHAR(8232) + NCHAR(8233) + NCHAR(8239) + NCHAR(8287) + NCHAR(12288);
        SET @Reason = TRIM(@Whitespace FROM @Reason);
        IF ISNULL(@Confirmed, 0) = 0 OR @Reason IS NULL OR DATALENGTH(@Reason) NOT BETWEEN 2 AND 1000
            THROW 51603, 'Confirmation and correction reason required.', 1;

        DECLARE @OriginalState varchar(16), @ApprovedAt datetime2(3), @CurrentVersion binary(8);
        SELECT @OriginalState = a.State, @ApprovedAt = a.ApprovedAt, @CurrentVersion = a.RV
        FROM dbo.Application a WHERE a.Id = @ApplicationId;
        IF @OriginalState IS NULL OR @OriginalState <> 'Approved' OR @ApprovedAt IS NULL
           OR DATALENGTH(@Version) <> 8 OR @CurrentVersion <> @Version
            THROW 51601, 'Application changed.', 1;

        DECLARE @Now datetime2(3) = SYSUTCDATETIME();
        UPDATE dbo.Application
        SET State = 'Corrected', CorrectedBy = @UserId, CorrectedAt = @Now, CorrectionReason = @Reason
        WHERE Id = @ApplicationId AND State = 'Approved' AND RV = @Version;
        IF @@ROWCOUNT <> 1 THROW 51601, 'Application changed.', 1;

        EXEC dbo.RestoreInvalidatedWishes @ApplicationId;
        INSERT dbo.AdmissionCorrection
            (ApplicationId, OriginalState, OriginalApprovedAt, CorrectedBy, CorrectedAt, Reason)
        VALUES (@ApplicationId, @OriginalState, @ApprovedAt, @UserId, @Now, @Reason);
        IF @@ROWCOUNT <> 1 THROW 51601, 'Admission correction not recorded.', 1;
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
        IF EXISTS (SELECT 1 FROM dbo.Application WHERE StudentId = @UserId AND State = 'Approved')
            SET @Admitted = 1;

        SELECT b.SchoolYear, COUNT(CASE WHEN a.State = 'Pending' THEN 1 END) AS Pending,
               b.WishLimit AS MaxPending, w.RegistrationState,
               CONVERT(bit, CASE WHEN @Admitted=1 AND NOT EXISTS (SELECT 1 FROM dbo.Application x JOIN dbo.Topic xt ON xt.Id=x.TopicId JOIN dbo.Batch xb ON xb.Id=xt.BatchId
                   WHERE x.StudentId=@UserId AND x.State='Approved' AND xb.ResultMode='AfterReview' AND xb.ResultsPublishedAt IS NULL) THEN 1 ELSE 0 END) AS ReapplyBlocked,
               CONVERT(bit, CASE WHEN EXISTS (SELECT 1 FROM dbo.Application x JOIN dbo.Topic xt ON xt.Id=x.TopicId
                   WHERE x.StudentId=@UserId AND xt.BatchId=b.Id AND
                     (x.State IN ('Approved','Rejected','Exited','Corrected') OR (x.State='Invalidated' AND x.CloseCode='OTHER_ACCEPTED')) AND EXISTS
                     (SELECT 1 FROM dbo.Batch xb WHERE xb.Id=b.Id AND xb.ResultMode='AfterReview' AND xb.ResultsPublishedAt IS NULL)) THEN 1 ELSE 0 END) AS ResultPending
        FROM dbo.Batch b JOIN dbo.Topic t ON t.BatchId = b.Id
        LEFT JOIN dbo.Application a ON a.TopicId = t.Id AND a.StudentId = @UserId
        CROSS APPLY dbo.BatchWindowState(@Now,b.RegistrationEnabled,b.RegStart,b.RegEnd,b.ReviewStart,b.ReviewEnd) w
        WHERE a.Id IS NOT NULL OR (t.State = 'Published' AND w.RegistrationState = 2)
        GROUP BY b.Id, b.SchoolYear, b.WishLimit, w.RegistrationState
        ORDER BY b.SchoolYear DESC;

        SELECT a.Id, b.SchoolYear, t.Title,
               CASE WHEN b.ResultMode='AfterReview' AND b.ResultsPublishedAt IS NULL AND
                         (a.State IN ('Approved','Rejected','Exited','Corrected') OR (a.State='Invalidated' AND a.CloseCode='OTHER_ACCEPTED'))
                    THEN 'Unpublished' ELSE a.State END AS VisibleState
        INTO #Mine
        FROM dbo.Application a JOIN dbo.Topic t ON t.Id = a.TopicId JOIN dbo.Batch b ON b.Id = t.BatchId
        WHERE a.StudentId = @UserId AND (@Year IS NULL OR b.SchoolYear = @Year)
          AND (@State IS NULL OR CASE WHEN b.ResultMode='AfterReview' AND b.ResultsPublishedAt IS NULL AND
                         (a.State IN ('Approved','Rejected','Exited','Corrected') OR (a.State='Invalidated' AND a.CloseCode='OTHER_ACCEPTED'))
                    THEN 'Unpublished' ELSE a.State END = @State)
          AND (@Q IS NULL OR CHARINDEX(@Q, t.Title) > 0);
        SELECT COUNT(*) FROM #Mine;
        SELECT m.SchoolYear, m.Title, a.Statement, m.VisibleState, a.SubmittedAt,
               CASE WHEN m.VisibleState='Unpublished' THEN NULL ELSE COALESCE(a.ExitedAt,a.ClosedAt,a.WithdrawnAt,a.CorrectedAt,a.ReviewedAt) END AS HandledAt,
               CASE WHEN m.VisibleState='Unpublished' THEN NULL ELSE COALESCE(a.ExitReason,a.CloseReason,a.CorrectionReason,a.RejectReason) END AS Reason, a.Id, a.RV,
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
               CONVERT(bit, IIF(a.PdfKey IS NOT NULL, 1, 0)) AS HasPdf,
               c.DisplayName, a.CorrectedAt, a.CorrectionReason
        FROM #Matches f JOIN dbo.Application a ON a.Id = f.Id
        JOIN dbo.Student s ON s.UserId = a.StudentId JOIN dbo.Account u ON u.Id = s.UserId
        JOIN dbo.Major m ON m.Id = s.MajorId
        LEFT JOIN dbo.Account r ON r.Id = a.ReviewedBy LEFT JOIN dbo.Account e ON e.Id = a.ExitedBy
        LEFT JOIN dbo.Account c ON c.Id = a.CorrectedBy
        ORDER BY a.SubmittedAt DESC, a.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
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
    THROW 51604, 'Use the dedicated application database user from #03.', 1;

BEGIN TRANSACTION;
-- Bootstrap once. Redeployment must not undo a later grant removal or label change.
IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE Code = 'admission.correct')
BEGIN
    INSERT dbo.Permission (Code, Label) VALUES ('admission.correct', N'更正异常录取');
    INSERT dbo.RolePermission (RoleId, PermissionCode)
    SELECT r.Id, 'admission.correct' FROM dbo.Role r WHERE r.Name = N'管理员';
    IF @@ROWCOUNT <> 1 THROW 51613, 'Check the initial administrator role before deployment.', 1;
END;

DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.AdmissionCorrectionList TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.CorrectAdmission TO ' + @UserName + N';');
COMMIT TRANSACTION;
