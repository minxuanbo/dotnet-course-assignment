-- Deploy after 001–003, Grant-AppPermissions and 020. Requires SQL Server 2022 and compatibility level >= 130.
-- Execute the GO-separated batches in order as the deployer, atomically. Bind @AppLogin in the last batch.
IF OBJECT_ID(N'dbo.Topic', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Topic
    (
        Id bigint IDENTITY CONSTRAINT PK_Topic PRIMARY KEY,
        BatchId bigint NOT NULL CONSTRAINT FK_Topic_Batch REFERENCES dbo.Batch(Id),
        LeadId bigint NOT NULL CONSTRAINT FK_Topic_Lead REFERENCES dbo.Teacher(UserId),
        Title nvarchar(120) NOT NULL,
        Summary nvarchar(2000) NOT NULL,
        Requirements nvarchar(1000) NOT NULL,
        Quota int NOT NULL CONSTRAINT CK_Topic_Quota CHECK (Quota > 0),
        State varchar(16) COLLATE Latin1_General_100_BIN2 NOT NULL,
        PublishedAt datetime2(3) NOT NULL,
        WithdrawnAt datetime2(3) NULL,
        WithdrawnBy bigint NULL CONSTRAINT FK_Topic_WithdrawnBy REFERENCES dbo.Teacher(UserId),
        WithdrawReason nvarchar(500) NULL,
        RV rowversion NOT NULL,
        CONSTRAINT CK_Topic_Text CHECK
            (LEN(TRIM(Title)) > 0 AND LEN(TRIM(Summary)) > 0 AND LEN(TRIM(Requirements)) > 0),
        CONSTRAINT CK_Topic_Withdrawal CHECK
        (
            (State = 'Published' AND WithdrawnAt IS NULL AND WithdrawnBy IS NULL AND WithdrawReason IS NULL)
            OR (State = 'Withdrawn' AND WithdrawnAt IS NOT NULL AND WithdrawnBy IS NOT NULL
                AND WithdrawReason IS NOT NULL AND LEN(TRIM(WithdrawReason)) > 0)
        )
    );

    CREATE INDEX IX_Topic_Batch ON dbo.Topic (BatchId, State, Id);
    CREATE INDEX IX_Topic_Lead ON dbo.Topic (LeadId, State, Id);

    CREATE TABLE dbo.TopicMajor
    (
        TopicId bigint NOT NULL CONSTRAINT FK_TopicMajor_Topic REFERENCES dbo.Topic(Id),
        MajorId bigint NOT NULL CONSTRAINT FK_TopicMajor_Major REFERENCES dbo.Major(Id),
        CONSTRAINT PK_TopicMajor PRIMARY KEY (TopicId, MajorId)
    );
    CREATE INDEX IX_TopicMajor_Major ON dbo.TopicMajor (MajorId, TopicId);
END;
GO
CREATE OR ALTER FUNCTION dbo.TopicPublisher (@UserId bigint, @SessionVersion int)
RETURNS TABLE
AS RETURN
(
    SELECT a.Id, a.DisplayName
    FROM dbo.Account AS a
    INNER JOIN dbo.Teacher AS t ON t.UserId = a.Id
    INNER JOIN dbo.EffectivePermission AS p ON p.UserId = a.Id
    WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
        AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'topic.publish'
);
GO
CREATE OR ALTER PROCEDURE dbo.TopicPublishOptions
    @UserId bigint,
    @SessionVersion int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;

    BEGIN TRY
        BEGIN TRANSACTION;
        IF NOT EXISTS (SELECT 1 FROM dbo.TopicPublisher(@UserId, @SessionVersion))
            THROW 51400, 'Topic publisher or session unavailable.', 1;

        -- Batch windows govern enrollment and review, not publication.
        SELECT Id, SchoolYear FROM dbo.Batch ORDER BY SchoolYear DESC;
        SELECT Id, Name FROM dbo.Major ORDER BY Name, Id;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.PublishTopic
    @UserId bigint,
    @SessionVersion int,
    @BatchId bigint,
    @Title nvarchar(max),
    @Summary nvarchar(max),
    @Requirements nvarchar(max),
    @Quota int,
    @MajorIds nvarchar(max)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL READ COMMITTED;

    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @LockResult int;
        EXEC @LockResult = sys.sp_getapplock
            @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
            @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 30000;
        IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;

        IF NOT EXISTS (SELECT 1 FROM dbo.TopicPublisher(@UserId, @SessionVersion))
            THROW 51400, 'Topic publisher or session unavailable.', 1;
        IF NOT EXISTS (SELECT 1 FROM dbo.Batch WHERE Id = @BatchId)
            THROW 51401, 'Publication batch not found.', 1;

        DECLARE @Whitespace nvarchar(25) =
            NCHAR(9) + NCHAR(10) + NCHAR(11) + NCHAR(12) + NCHAR(13) + NCHAR(32) + NCHAR(133)
            + NCHAR(160) + NCHAR(5760) + NCHAR(8192) + NCHAR(8193) + NCHAR(8194) + NCHAR(8195)
            + NCHAR(8196) + NCHAR(8197) + NCHAR(8198) + NCHAR(8199) + NCHAR(8200) + NCHAR(8201)
            + NCHAR(8202) + NCHAR(8232) + NCHAR(8233) + NCHAR(8239) + NCHAR(8287) + NCHAR(12288);
        SELECT @Title = TRIM(@Whitespace FROM @Title),
               @Summary = TRIM(@Whitespace FROM @Summary),
               @Requirements = TRIM(@Whitespace FROM @Requirements);
        IF @Title IS NULL OR DATALENGTH(@Title) NOT BETWEEN 2 AND 240
            OR @Summary IS NULL OR DATALENGTH(@Summary) NOT BETWEEN 2 AND 4000
            OR @Requirements IS NULL OR DATALENGTH(@Requirements) NOT BETWEEN 2 AND 2000
            OR @Quota IS NULL OR @Quota <= 0
            THROW 51403, 'Invalid topic fields.', 1;

        IF ISNULL(ISJSON(@MajorIds, ARRAY), 0) <> 1
            THROW 51402, 'Invalid topic majors.', 1;

        DECLARE @Majors table (Id bigint NULL);
        INSERT @Majors (Id)
        SELECT DISTINCT CASE WHEN [type] = 2 THEN TRY_CONVERT(bigint, [value]) END
        FROM OPENJSON(@MajorIds);
        IF NOT EXISTS (SELECT 1 FROM @Majors)
            OR EXISTS (SELECT 1 FROM @Majors AS picked LEFT JOIN dbo.Major AS m ON m.Id = picked.Id WHERE m.Id IS NULL)
            THROW 51402, 'Invalid topic majors.', 1;

        INSERT dbo.Topic (BatchId, LeadId, Title, Summary, Requirements, Quota, State, PublishedAt)
        VALUES (@BatchId, @UserId, @Title, @Summary, @Requirements, @Quota, 'Published', SYSUTCDATETIME());
        DECLARE @TopicId bigint = CONVERT(bigint, SCOPE_IDENTITY());
        INSERT dbo.TopicMajor (TopicId, MajorId)
        SELECT @TopicId, Id FROM @Majors;

        COMMIT TRANSACTION;
        SELECT @TopicId;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.TopicReadPublication
    @UserId bigint,
    @SessionVersion int,
    @Id bigint
AS
BEGIN
    SET NOCOUNT ON;

    SELECT t.Title, t.Summary, t.Requirements, t.Quota, b.SchoolYear, p.DisplayName, m.Name
    FROM dbo.TopicPublisher(@UserId, @SessionVersion) AS p
    INNER JOIN dbo.Topic AS t ON t.LeadId = p.Id
    INNER JOIN dbo.Batch AS b ON b.Id = t.BatchId
    INNER JOIN dbo.TopicMajor AS tm ON tm.TopicId = t.Id
    INNER JOIN dbo.Major AS m ON m.Id = tm.MajorId
    WHERE t.Id = @Id AND t.State = 'Published'
    ORDER BY m.Name, m.Id;

    IF @@ROWCOUNT = 0 THROW 51400, 'Publication unavailable.', 1;
END;
GO
-- Grant only the public procedure entry points to the existing #03 application user.
DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
IF @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL OR @AppLogin IN (N'dbo', N'guest', N'public')
    THROW 51404, 'Use the dedicated application database user from #03.', 1;

EXEC(N'GRANT EXECUTE ON OBJECT::dbo.TopicPublishOptions TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.PublishTopic TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.TopicReadPublication TO ' + @UserName + N';');
