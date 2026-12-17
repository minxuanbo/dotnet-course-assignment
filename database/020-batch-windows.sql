-- After #03. Execute GO-separated batches as the deployer.
-- Bind @AppLogin (nvarchar(128)) in the last batch. The app user must already exist.
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.Batch', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Batch
    (
        Id bigint IDENTITY CONSTRAINT PK_Batch PRIMARY KEY,
        SchoolYear smallint NOT NULL CONSTRAINT UQ_Batch_SchoolYear UNIQUE,
        RegStart datetime2(7) NOT NULL,
        RegEnd datetime2(7) NOT NULL,
        ReviewStart datetime2(7) NOT NULL,
        ReviewEnd datetime2(7) NOT NULL,
        RegistrationEnabled bit NOT NULL CONSTRAINT DF_Batch_RegistrationEnabled DEFAULT 0,
        WishLimit int NOT NULL,
        ResultMode varchar(16) NOT NULL CONSTRAINT DF_Batch_ResultMode DEFAULT 'Immediate',
        ResultsPublishedAt datetime2(3) NULL,
        ResultsPublishedBy bigint NULL CONSTRAINT FK_Batch_ResultsPublishedBy REFERENCES dbo.Account(Id),
        RV rowversion NOT NULL,
        CONSTRAINT CK_Batch_SchoolYear CHECK (SchoolYear BETWEEN 1 AND 9998),
        CONSTRAINT CK_Batch_WishLimit CHECK (WishLimit > 0),
        CONSTRAINT CK_Batch_RegWindow CHECK (RegStart < RegEnd),
        CONSTRAINT CK_Batch_ReviewWindow CHECK (ReviewStart < ReviewEnd),
        CONSTRAINT CK_Batch_ResultPublication CHECK
            (ResultMode IN ('Immediate','AfterReview') AND
             ((ResultsPublishedAt IS NULL AND ResultsPublishedBy IS NULL) OR
              (ResultMode='AfterReview' AND ResultsPublishedAt IS NOT NULL AND ResultsPublishedBy IS NOT NULL)))
    );
END;
GO
CREATE OR ALTER FUNCTION dbo.BatchWindowState
(
    @Now datetime2(7),
    @RegistrationEnabled bit,
    @RegStart datetime2(7),
    @RegEnd datetime2(7),
    @ReviewStart datetime2(7),
    @ReviewEnd datetime2(7)
)
RETURNS TABLE
AS RETURN
(
    SELECT CASE WHEN @RegistrationEnabled = 0 THEN 0 WHEN @Now < @RegStart THEN 1
                WHEN @Now < @RegEnd THEN 2 ELSE 3 END AS RegistrationState,
           CASE WHEN @Now < @ReviewStart THEN 1 WHEN @Now < @ReviewEnd THEN 2
                ELSE 3 END AS ReviewState
);
GO
CREATE OR ALTER PROCEDURE dbo.BatchRead
    @UserId bigint,
    @SessionVersion int,
    @Id bigint = NULL,
    @SchoolYear smallint = NULL,
    @Offset bigint = 0,
    @PageSize int = 20
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;

    BEGIN TRY
        BEGIN TRANSACTION;
        IF NOT EXISTS
        (
            SELECT 1 FROM dbo.Account AS a
            INNER JOIN dbo.EffectivePermission AS p ON p.UserId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
                AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'batch.manage'
        )
            THROW 51200, 'Batch permission or session unavailable.', 1;

        DECLARE @Now datetime2(7) = SYSUTCDATETIME();
        SELECT COUNT(*) FROM dbo.Batch
        WHERE (@Id IS NULL OR Id = @Id) AND (@SchoolYear IS NULL OR SchoolYear = @SchoolYear);

        SELECT b.Id, b.SchoolYear, b.RegStart, b.RegEnd, b.ReviewStart, b.ReviewEnd,
               b.RegistrationEnabled, b.WishLimit, b.RV, s.RegistrationState, s.ReviewState
        FROM dbo.Batch AS b
        CROSS APPLY dbo.BatchWindowState(@Now, b.RegistrationEnabled, b.RegStart, b.RegEnd,
                                        b.ReviewStart, b.ReviewEnd) AS s
        WHERE (@Id IS NULL OR b.Id = @Id) AND (@SchoolYear IS NULL OR b.SchoolYear = @SchoolYear)
        ORDER BY b.SchoolYear DESC
        OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
-- Deferred name resolution until #10/#12 create the two tables. Called within BatchSave's write lock.
CREATE OR ALTER PROCEDURE dbo.BatchCountPendingConflicts
    @Id bigint,
    @WishLimit int,
    @Affected int OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SELECT @Affected = COUNT(*)
    FROM
    (
        SELECT a.StudentId
        FROM dbo.Application AS a
        INNER JOIN dbo.Topic AS t ON t.Id = a.TopicId
        LEFT JOIN dbo.Application winner ON winner.Id = a.TriggerId
        WHERE t.BatchId = @Id AND (a.State = 'Pending'
            -- A later exit can reactivate these wishes without a fresh submission.
            OR (a.State = 'Invalidated' AND a.CloseCode = 'OTHER_ACCEPTED'
                AND winner.State = 'Approved' AND t.State = 'Published'))
        GROUP BY a.StudentId
        HAVING COUNT_BIG(*) > @WishLimit
    ) AS students;
END;
GO
CREATE OR ALTER PROCEDURE dbo.BatchSave
    @UserId bigint,
    @SessionVersion int,
    @Id bigint = NULL,
    @RV varbinary(8) = NULL,
    @SchoolYear smallint = NULL,
    @RegStart datetime2(7) = NULL,
    @RegEnd datetime2(7) = NULL,
    @ReviewStart datetime2(7) = NULL,
    @ReviewEnd datetime2(7) = NULL,
    @WishLimit int = NULL,
    @Open bit = NULL
WITH EXECUTE AS OWNER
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
            @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
        IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;

        IF NOT EXISTS
        (
            SELECT 1 FROM dbo.Account AS a
            INNER JOIN dbo.EffectivePermission AS p ON p.UserId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
                AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'batch.manage'
        )
            THROW 51200, 'Batch permission or session unavailable.', 1;

        DECLARE @PreviousLimit int;
        IF @Id IS NOT NULL
        BEGIN
            SELECT @PreviousLimit = WishLimit FROM dbo.Batch WHERE Id = @Id;
            IF @PreviousLimit IS NULL THROW 51201, 'Batch not found.', 1;
            IF NOT EXISTS (SELECT 1 FROM dbo.Batch WHERE Id = @Id AND RV = @RV)
                THROW 51202, 'Batch version conflict.', 1;
        END;

        IF @Open IS NOT NULL
        BEGIN
            UPDATE dbo.Batch SET RegistrationEnabled = @Open WHERE Id = @Id AND RV = @RV;
            IF @@ROWCOUNT <> 1 THROW 51202, 'Batch version conflict.', 1;
        END
        ELSE
        BEGIN
            IF @SchoolYear IS NULL OR @SchoolYear NOT BETWEEN 1 AND 9998
                OR @RegStart IS NULL OR @RegEnd IS NULL OR @RegStart >= @RegEnd
                OR @ReviewStart IS NULL OR @ReviewEnd IS NULL OR @ReviewStart >= @ReviewEnd
                OR @WishLimit IS NULL OR @WishLimit < 1
                THROW 51203, 'Invalid batch settings.', 1;

            IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear = @SchoolYear AND (@Id IS NULL OR Id <> @Id))
                THROW 51204, 'Batch school year already exists.', 1;

            DECLARE @Affected int = 0;
            -- No registrations exist before #12 creates dbo.Application; once present, count under the lock.
            IF @WishLimit < @PreviousLimit AND OBJECT_ID(N'dbo.Application', N'U') IS NOT NULL
                EXEC dbo.BatchCountPendingConflicts @Id, @WishLimit, @Affected OUTPUT;
            IF @Affected > 0
            BEGIN
                ROLLBACK TRANSACTION;
                SELECT @Affected;
                RETURN;
            END;

            IF @Id IS NULL
                INSERT dbo.Batch (SchoolYear, RegStart, RegEnd, ReviewStart, ReviewEnd, WishLimit)
                VALUES (@SchoolYear, @RegStart, @RegEnd, @ReviewStart, @ReviewEnd, @WishLimit);
            ELSE
            BEGIN
                UPDATE dbo.Batch
                SET SchoolYear = @SchoolYear, RegStart = @RegStart, RegEnd = @RegEnd,
                    ReviewStart = @ReviewStart, ReviewEnd = @ReviewEnd, WishLimit = @WishLimit
                WHERE Id = @Id AND RV = @RV;
                IF @@ROWCOUNT <> 1 THROW 51202, 'Batch version conflict.', 1;
            END;
        END;

        COMMIT TRANSACTION;
        SELECT 0;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
-- Bind @AppLogin. Grant only the public batch procedures to the existing app user.
DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
IF @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL OR @AppLogin IN (N'dbo', N'guest', N'public')
    THROW 51205, 'Use the dedicated application database user from #03.', 1;

EXEC(N'GRANT EXECUTE ON OBJECT::dbo.BatchRead TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.BatchSave TO ' + @UserName + N';');
