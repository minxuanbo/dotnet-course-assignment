-- After 092. Deploy all GO batches in one transaction; bind @AppLogin only in the last batch.
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;

IF COL_LENGTH(N'dbo.Topic', N'ClosedAt') IS NULL
    ALTER TABLE dbo.Topic ADD ClosedAt datetime2(3) NULL;
IF COL_LENGTH(N'dbo.Topic', N'ClosedBy') IS NULL
    ALTER TABLE dbo.Topic ADD ClosedBy bigint NULL;
GO
-- Constraints compile against columns added in the previous batch.
IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE parent_object_id = OBJECT_ID(N'dbo.Topic') AND name = N'FK_Topic_ClosedBy'
)
    ALTER TABLE dbo.Topic ADD CONSTRAINT FK_Topic_ClosedBy FOREIGN KEY (ClosedBy) REFERENCES dbo.Teacher(UserId);
IF NOT EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.Topic') AND name = N'CK_Topic_Closed'
)
    ALTER TABLE dbo.Topic WITH CHECK ADD CONSTRAINT CK_Topic_Closed CHECK
    (
        (ClosedAt IS NULL AND ClosedBy IS NULL)
        OR (ClosedAt IS NOT NULL AND ClosedBy IS NOT NULL AND ClosedAt >= PublishedAt)
    );
GO
CREATE OR ALTER FUNCTION dbo.CatalogTopics
(
    @UserId bigint, @Teacher bit, @History bit, @Now datetime2(7),
    @Year smallint, @MajorId bigint, @TeacherId bigint, @Q nvarchar(2000), @Status nvarchar(8)
)
RETURNS TABLE AS RETURN
(
    SELECT t.Id, t.LeadId, b.SchoolYear, t.PublishedAt, t.Title, t.Quota,
           CASE WHEN @Teacher=0 AND @History=0 AND b.ResultMode='AfterReview' AND b.ResultsPublishedAt IS NULL THEN 0 ELSE ISNULL(c.Registered,0) END AS Registered,
           CASE WHEN @Teacher=0 AND @History=0 AND b.ResultMode='AfterReview' AND b.ResultsPublishedAt IS NULL THEN 0 ELSE ISNULL(c.Approved,0) END AS Approved, st.Status
    FROM dbo.Topic t JOIN dbo.Batch b ON b.Id = t.BatchId
    LEFT JOIN dbo.TopicCounts c ON c.TopicId = t.Id
    CROSS APPLY dbo.BatchWindowState(@Now,b.RegistrationEnabled,b.RegStart,b.RegEnd,b.ReviewStart,b.ReviewEnd) w
    CROSS APPLY (VALUES (CASE WHEN @Teacher=0 AND @History=0 AND b.ResultMode='AfterReview' AND b.ResultsPublishedAt IS NULL
                                  THEN CASE WHEN t.State='Withdrawn' THEN N'已撤回'
                                            WHEN t.ClosedAt IS NOT NULL THEN N'提前停止受理'
                                            WHEN w.RegistrationState=0 THEN N'已关闭'
                                            WHEN w.RegistrationState=1 THEN N'未开始'
                                            WHEN w.RegistrationState=3 THEN N'已截止' ELSE N'可报名' END
                 WHEN t.State = 'Withdrawn' THEN N'已撤回'
                 WHEN t.ClosedAt IS NOT NULL THEN N'提前停止受理'
                 WHEN ISNULL(c.Approved,0) >= t.Quota THEN N'已满'
                 WHEN w.RegistrationState = 0 THEN N'已关闭'
                 WHEN w.RegistrationState = 1 THEN N'未开始'
                 WHEN w.RegistrationState = 3 THEN N'已截止'
                 ELSE N'可报名' END)) st(Status)
    WHERE ((@Teacher = 1 AND EXISTS (SELECT 1 FROM dbo.TopicScope(@UserId) s WHERE s.Id = t.Id))
        OR (@Teacher = 0 AND (t.State = 'Published' OR @History = 1)))
      AND (@Year IS NULL OR b.SchoolYear = @Year)
      AND (@Status IS NULL OR st.Status = @Status)
      AND (@Q IS NULL OR CHARINDEX(@Q,t.Title) > 0 OR CHARINDEX(@Q,t.Summary) > 0)
      AND (@MajorId IS NULL OR EXISTS
           (SELECT 1 FROM dbo.TopicMajor m WHERE m.TopicId = t.Id AND m.MajorId = @MajorId))
      AND (@TeacherId IS NULL OR EXISTS (SELECT 1 FROM dbo.TopicScope(@TeacherId) g WHERE g.Id = t.Id))
);
GO
CREATE OR ALTER PROCEDURE dbo.TopicDiscovery
    @UserId bigint, @SessionVersion int, @Id bigint = NULL,
    @Year smallint = NULL, @MajorId bigint = NULL, @TeacherId bigint = NULL,
    @Q nvarchar(2000) = NULL, @Status nvarchar(8) = NULL,
    @Offset bigint = 0, @PageSize int = 20
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @Now datetime2(7) = SYSUTCDATETIME(), @Teacher bit = 0, @History bit = 0;
        IF EXISTS (SELECT 1 FROM dbo.Teacher WHERE UserId = @UserId) SET @Teacher = 1;
        IF NOT EXISTS (
            SELECT 1 FROM dbo.Account a JOIN dbo.EffectivePermission p ON p.UserId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion
              AND p.PermissionCode = CASE WHEN @Teacher = 1 THEN 'topic.participating' ELSE 'topic.catalog' END
        ) THROW 51400, 'Topic access denied.', 1;
        IF EXISTS (SELECT 1 FROM dbo.EffectivePermission WHERE UserId = @UserId AND PermissionCode = 'batch.manage')
            SET @History = 1;

        IF @Id IS NULL
        BEGIN
            -- Filter options always span the actor's full visible scope.
            SELECT DISTINCT SchoolYear
            FROM dbo.CatalogTopics(@UserId,@Teacher,@History,@Now,NULL,NULL,NULL,NULL,NULL)
            ORDER BY SchoolYear DESC;

            SELECT DISTINCT m.Id, m.Name
            FROM dbo.CatalogTopics(@UserId,@Teacher,@History,@Now,NULL,NULL,NULL,NULL,NULL) v
            JOIN dbo.TopicMajor tm ON tm.TopicId = v.Id JOIN dbo.Major m ON m.Id = tm.MajorId
            ORDER BY m.Name, m.Id;

            SELECT DISTINCT a.Id, a.DisplayName, t.EmployeeNo
            FROM dbo.CatalogTopics(@UserId,@Teacher,@History,@Now,NULL,NULL,NULL,NULL,NULL) v
            CROSS APPLY (
                SELECT v.LeadId AS TeacherId
                UNION ALL
                SELECT i.InviteeId FROM dbo.Invitation i WHERE i.TopicId = v.Id AND i.State = 'Accepted'
            ) g
            JOIN dbo.Teacher t ON t.UserId = g.TeacherId JOIN dbo.Account a ON a.Id = t.UserId
            ORDER BY a.DisplayName, a.Id;

            SELECT DISTINCT Status
            FROM dbo.CatalogTopics(@UserId,@Teacher,@History,@Now,NULL,NULL,NULL,NULL,NULL)
            ORDER BY Status;

            SELECT COUNT(*)
            FROM dbo.CatalogTopics(@UserId,@Teacher,@History,@Now,@Year,@MajorId,@TeacherId,@Q,@Status);
        END
        ELSE
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM dbo.CatalogTopics(@UserId,@Teacher,@History,@Now,NULL,NULL,NULL,NULL,NULL)
                           WHERE Id = @Id)
                THROW 51400, 'Topic access denied.', 1;
            SELECT @Year = NULL, @MajorId = NULL, @TeacherId = NULL, @Q = NULL, @Status = NULL;
        END;

        ;WITH PageRows AS (
            SELECT * FROM dbo.CatalogTopics(@UserId,@Teacher,@History,@Now,@Year,@MajorId,@TeacherId,@Q,@Status)
            WHERE @Id IS NULL OR Id = @Id
            ORDER BY SchoolYear DESC, PublishedAt DESC, Id DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
        )
        SELECT v.Id, v.Title, a.DisplayName, majors.Names, v.Registered, v.Approved, v.Quota, v.Status, v.SchoolYear
        FROM PageRows v JOIN dbo.Account a ON a.Id = v.LeadId
        CROSS APPLY (SELECT STRING_AGG(CONVERT(nvarchar(max),m.Name), N'、') WITHIN GROUP (ORDER BY m.Name,m.Id) AS Names
                     FROM dbo.TopicMajor tm JOIN dbo.Major m ON m.Id = tm.MajorId WHERE tm.TopicId = v.Id) majors
        ORDER BY v.SchoolYear DESC, v.PublishedAt DESC, v.Id DESC;

        IF @Id IS NOT NULL
            SELECT t.Summary, t.Requirements, b.RegStart, b.RegEnd, b.ReviewStart, b.ReviewEnd,
                (SELECT STRING_AGG(CONVERT(nvarchar(max),a.DisplayName), N'、') WITHIN GROUP (ORDER BY a.DisplayName,a.Id)
                 FROM dbo.Invitation i JOIN dbo.Account a ON a.Id = i.InviteeId
                 WHERE i.TopicId = t.Id AND i.State = 'Accepted' AND i.InviteeId <> t.LeadId) AS Joint,
                CASE WHEN s.UserId IS NOT NULL AND NOT EXISTS
                    (SELECT 1 FROM dbo.TopicMajor WHERE TopicId = t.Id AND MajorId = s.MajorId) THEN 1 ELSE 0 END AS Mismatch,
                CASE WHEN s.UserId IS NULL THEN NULL
                     WHEN NOT EXISTS (SELECT 1 FROM dbo.EffectivePermission WHERE UserId = @UserId
                                      AND PermissionCode = 'application.submit') THEN N'没有报名权限'
                     WHEN EXISTS (SELECT 1 FROM dbo.Application x JOIN dbo.Topic xt ON xt.Id=x.TopicId JOIN dbo.Batch xb ON xb.Id=xt.BatchId
                                  WHERE x.StudentId=@UserId AND x.ApprovedAt IS NOT NULL AND xb.ResultMode='AfterReview' AND xb.ResultsPublishedAt IS NULL)
                        THEN N'结果尚未公布，暂不能再次报名'
                     WHEN EXISTS (SELECT 1 FROM dbo.Application WHERE StudentId = @UserId AND ApprovedAt IS NOT NULL)
                        THEN N'已有通过记录，不能再次报名'
                     WHEN EXISTS (SELECT 1 FROM dbo.Application WHERE StudentId = @UserId AND TopicId = t.Id)
                        THEN N'已报过该课题，不能重复报名'
                     WHEN (SELECT COUNT(*) FROM dbo.Application x JOIN dbo.Topic y ON y.Id = x.TopicId
                           WHERE x.StudentId = @UserId AND x.State = 'Pending' AND y.BatchId = b.Id) >= b.WishLimit - 1
                        THEN N'本批次待审志愿已达上限' END AS Restriction,
                CASE WHEN t.LeadId = @UserId AND t.State = 'Published' THEN t.RV END AS LeadVersion,
                CASE WHEN @Teacher = 1 THEN t.WithdrawnAt END AS WithdrawnAt,
                CASE WHEN @Teacher = 1 THEN (SELECT DisplayName FROM dbo.Account WHERE Id = t.WithdrawnBy) END AS WithdrawnBy,
                CASE WHEN @Teacher = 1 THEN t.WithdrawReason END AS WithdrawReason,
                t.ClosedAt,
                CASE WHEN t.ClosedAt IS NOT NULL THEN (SELECT DisplayName FROM dbo.Account WHERE Id = t.ClosedBy) END AS ClosedBy
            FROM dbo.Topic t JOIN dbo.Batch b ON b.Id = t.BatchId
            LEFT JOIN dbo.Student s ON s.UserId = @UserId WHERE t.Id = @Id;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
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

        DECLARE @Now datetime2(7) = SYSUTCDATETIME(), @BatchId bigint, @Limit int, @Quota int, @Window int,
                @ClosedAt datetime2(3);
        SELECT @BatchId = b.Id, @Limit = b.WishLimit, @Quota = t.Quota, @Window = w.RegistrationState,
               @ClosedAt = t.ClosedAt
        FROM dbo.Topic t JOIN dbo.Batch b ON b.Id = t.BatchId
        CROSS APPLY dbo.BatchWindowState(@Now,b.RegistrationEnabled,b.RegStart,b.RegEnd,b.ReviewStart,b.ReviewEnd) w
        WHERE t.Id = @TopicId AND t.State = 'Published';
        IF @BatchId IS NULL THROW 51502, 'Topic unavailable.', 1;
        IF @ClosedAt IS NOT NULL THROW 51511, 'Topic registration closed early.', 1;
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
CREATE OR ALTER PROCEDURE dbo.CloseTopic
    @UserId bigint, @SessionVersion int, @TopicId bigint, @Version varbinary(max)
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

        DECLARE @State varchar(16), @Ready bit;
        SELECT @State = t.State,
               @Ready = CASE WHEN t.State = 'Published' AND t.ClosedAt IS NULL
                              AND @Version IS NOT NULL AND DATALENGTH(@Version) = 8 AND t.RV = @Version
                             THEN 1 ELSE 0 END
        FROM dbo.Topic t
        JOIN dbo.Account a ON a.Id = @UserId
        WHERE t.Id = @TopicId AND t.LeadId = @UserId
          AND a.Enabled = 1 AND a.MustChangePassword = 0 AND a.SessionVersion = @SessionVersion
          AND EXISTS (SELECT 1 FROM dbo.EffectivePermission p
                      WHERE p.UserId = a.Id AND p.PermissionCode = 'topic.edit');
        IF @State IS NULL THROW 51400, 'Topic access denied.', 1;
        IF @Ready = 0 THROW 51405, 'Topic changed or already closed.', 1;

        UPDATE dbo.Topic SET ClosedAt = SYSUTCDATETIME(), ClosedBy = @UserId
        WHERE Id = @TopicId AND State = 'Published' AND ClosedAt IS NULL AND RV = @Version;
        IF @@ROWCOUNT <> 1 THROW 51405, 'Topic changed or already closed.', 1;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
IF @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL OR @AppLogin IN (N'dbo', N'guest', N'public')
    THROW 51404, 'Use the dedicated application database user from #03.', 1;
DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.CloseTopic TO ' + @UserName + N';');
