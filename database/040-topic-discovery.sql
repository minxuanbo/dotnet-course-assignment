-- Deploy in one transaction after 035. Bind @AppLogin only in the last batch.
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.Application', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Application
    (
        Id bigint IDENTITY CONSTRAINT PK_Application PRIMARY KEY,
        TopicId bigint NOT NULL CONSTRAINT FK_App_Topic REFERENCES dbo.Topic(Id),
        StudentId bigint NOT NULL CONSTRAINT FK_App_Student REFERENCES dbo.Student(UserId),
        Statement nvarchar(2000) NOT NULL,
        PdfKey uniqueidentifier NULL,
        State varchar(16) COLLATE Latin1_General_100_BIN2 NOT NULL,
        SubmittedAt datetime2(3) NOT NULL,
        WithdrawnAt datetime2(3) NULL,
        ReviewedBy bigint NULL CONSTRAINT FK_App_Reviewer REFERENCES dbo.Teacher(UserId),
        ReviewedAt datetime2(3) NULL,
        RejectReason nvarchar(500) NULL,
        ClosedAt datetime2(3) NULL,
        CloseCode varchar(24) COLLATE Latin1_General_100_BIN2 NULL,
        CloseReason nvarchar(80) NULL,
        TriggerId bigint NULL CONSTRAINT FK_App_Trigger REFERENCES dbo.Application(Id),
        ApprovedAt datetime2(3) NULL,
        ExitedBy bigint NULL CONSTRAINT FK_App_ExitTeacher REFERENCES dbo.Teacher(UserId),
        ExitedAt datetime2(3) NULL,
        ExitReason nvarchar(500) NULL,
        RV rowversion NOT NULL,
        CONSTRAINT UQ_App_StudentTopic UNIQUE (StudentId, TopicId),
        CONSTRAINT CK_App_Statement CHECK
            (LEN(TRIM(NCHAR(9)+NCHAR(10)+NCHAR(13)+NCHAR(32)+NCHAR(160)+NCHAR(12288) FROM Statement)) > 0),
        CONSTRAINT CK_App_State CHECK
            (State IN ('Pending','Withdrawn','Rejected','Invalidated','Approved','Exited')),
        CONSTRAINT CK_App_Withdraw CHECK
            ((State = 'Withdrawn' AND WithdrawnAt IS NOT NULL AND WithdrawnAt >= SubmittedAt)
             OR (State <> 'Withdrawn' AND WithdrawnAt IS NULL)),
        CONSTRAINT CK_App_Review CHECK
            ((State IN ('Rejected','Approved','Exited') AND ReviewedBy IS NOT NULL
              AND ReviewedAt IS NOT NULL AND ReviewedAt >= SubmittedAt)
             OR (State NOT IN ('Rejected','Approved','Exited') AND ReviewedBy IS NULL AND ReviewedAt IS NULL)),
        CONSTRAINT CK_App_RejectReason CHECK (State = 'Rejected' OR RejectReason IS NULL),
        CONSTRAINT CK_App_Approval CHECK
            ((State IN ('Approved','Exited') AND ApprovedAt IS NOT NULL AND ApprovedAt = ReviewedAt)
             OR (State NOT IN ('Approved','Exited') AND ApprovedAt IS NULL)),
        CONSTRAINT CK_App_Close CHECK
            ((State = 'Invalidated' AND ClosedAt IS NOT NULL AND ClosedAt >= SubmittedAt
              AND CloseCode IS NOT NULL AND CloseReason IS NOT NULL AND
                 ((CloseCode = 'OTHER_ACCEPTED' AND CloseReason = N'已被其他课题录取'
                   AND TriggerId IS NOT NULL AND TriggerId <> Id)
                  OR (CloseCode = 'TOPIC_WITHDRAWN' AND CloseReason = N'课题已撤回' AND TriggerId IS NULL)))
             OR (State <> 'Invalidated' AND ClosedAt IS NULL AND CloseCode IS NULL
                 AND CloseReason IS NULL AND TriggerId IS NULL)),
        CONSTRAINT CK_App_Exit CHECK
            ((State = 'Exited' AND ExitedBy IS NOT NULL AND ExitedAt IS NOT NULL AND ExitedAt >= ApprovedAt
              AND ExitReason IS NOT NULL
              AND LEN(TRIM(NCHAR(9)+NCHAR(10)+NCHAR(13)+NCHAR(32)+NCHAR(160)+NCHAR(12288) FROM ExitReason)) > 0)
             OR (State <> 'Exited' AND ExitedBy IS NULL AND ExitedAt IS NULL AND ExitReason IS NULL))
    );
    CREATE INDEX IX_App_TopicState ON dbo.Application (TopicId, State, SubmittedAt, Id) INCLUDE (StudentId);
    CREATE INDEX IX_App_StudentState ON dbo.Application (StudentId, State, TopicId) INCLUDE (SubmittedAt);
END;
-- Install the replacement before dropping the historical constraint, under the deployment lock.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Application')
               AND name = N'UX_Application_CurrentApproval')
    CREATE UNIQUE INDEX UX_Application_CurrentApproval ON dbo.Application (StudentId) WHERE State = 'Approved';
DROP INDEX IF EXISTS UX_Application_EverApproved ON dbo.Application;
GO
-- Management scope only. Callers also check the relevant action permission.
CREATE OR ALTER FUNCTION dbo.TopicScope (@TeacherId bigint)
RETURNS TABLE AS RETURN
(
    SELECT t.Id FROM dbo.Topic AS t
    WHERE t.LeadId = @TeacherId OR EXISTS
        (SELECT 1 FROM dbo.Invitation AS i WHERE i.TopicId = t.Id
            AND i.InviteeId = @TeacherId AND i.State = 'Accepted')
);
GO
CREATE OR ALTER VIEW dbo.TopicCounts AS
    SELECT TopicId, COUNT(*) AS Registered,
           SUM(CASE WHEN State = 'Approved' THEN 1 ELSE 0 END) AS Approved
    FROM dbo.Application WHERE State IN ('Pending','Approved')
    GROUP BY TopicId;
GO
-- Inline the same visibility and filters for options, totals and the requested page.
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
                                  THEN CASE WHEN t.State='Withdrawn' THEN N'已撤回' WHEN w.RegistrationState=0 THEN N'已关闭'
                                            WHEN w.RegistrationState=1 THEN N'未开始' WHEN w.RegistrationState=3 THEN N'已截止' ELSE N'可报名' END
                 WHEN t.State = 'Withdrawn' THEN N'已撤回'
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
                                  WHERE x.StudentId=@UserId AND x.State='Approved' AND xb.ResultMode='AfterReview' AND xb.ResultsPublishedAt IS NULL)
                        THEN N'结果尚未公布，暂不能再次报名'
                     WHEN EXISTS (SELECT 1 FROM dbo.Application WHERE StudentId = @UserId AND State = 'Approved')
                        THEN N'已有有效录取，不能再次报名'
                     WHEN EXISTS (SELECT 1 FROM dbo.Application WHERE StudentId = @UserId AND TopicId = t.Id)
                        THEN N'已报过该课题，不能重复报名'
                     WHEN (SELECT COUNT(*) FROM dbo.Application x JOIN dbo.Topic y ON y.Id = x.TopicId
                           WHERE x.StudentId = @UserId AND x.State = 'Pending' AND y.BatchId = b.Id) >= b.WishLimit
                        THEN N'本批次待审志愿已达上限' END AS Restriction,
                CASE WHEN t.LeadId = @UserId AND t.State = 'Published' THEN t.RV END AS LeadVersion,
                CASE WHEN @Teacher = 1 THEN t.WithdrawnAt END AS WithdrawnAt,
                CASE WHEN @Teacher = 1 THEN (SELECT DisplayName FROM dbo.Account WHERE Id = t.WithdrawnBy) END AS WithdrawnBy,
                CASE WHEN @Teacher = 1 THEN t.WithdrawReason END AS WithdrawReason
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
IF @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL OR @AppLogin IN (N'dbo', N'guest', N'public')
    THROW 51404, 'Use the dedicated application database user from #03.', 1;
DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.TopicDiscovery TO ' + @UserName + N';');
