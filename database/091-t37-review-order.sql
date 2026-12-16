-- #37 after 020. Deploy all GO batches atomically. Bind @AppLogin only in the last batch.
CREATE OR ALTER PROCEDURE dbo.BatchRead
    @UserId bigint,
    @SessionVersion int,
    @Id bigint = NULL,
    @SchoolYear smallint = NULL,
    @Offset bigint = 0,
    @PageSize int = 20,
    @RequireSequentialWindows bit = 0,
    @ConflictYear smallint = NULL OUTPUT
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
        -- Report a conflict outside the current page/filter without changing either result set.
        SET @ConflictYear = NULL;
        IF @RequireSequentialWindows = 1 AND @Id IS NULL
            SELECT @ConflictYear = MAX(SchoolYear) FROM dbo.Batch WHERE ReviewStart < RegEnd;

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
    @ConfirmZero bit = 0,
    @Open bit = NULL,
    @RequireSequentialWindows bit = 0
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
            IF @RequireSequentialWindows = 1 AND @Open = 1
                AND EXISTS (SELECT 1 FROM dbo.Batch WHERE Id = @Id AND ReviewStart < RegEnd)
                THROW 51206, 'Review cannot start before registration ends.', 1;
            UPDATE dbo.Batch SET RegistrationEnabled = @Open WHERE Id = @Id AND RV = @RV;
            IF @@ROWCOUNT <> 1 THROW 51202, 'Batch version conflict.', 1;
        END
        ELSE
        BEGIN
            IF @SchoolYear IS NULL OR @SchoolYear NOT BETWEEN 1 AND 9998
                OR @RegStart IS NULL OR @RegEnd IS NULL OR @RegStart >= @RegEnd
                OR @ReviewStart IS NULL OR @ReviewEnd IS NULL OR @ReviewStart >= @ReviewEnd
                OR @WishLimit IS NULL OR @WishLimit < 1
                OR (@WishLimit = 1 AND ISNULL(@ConfirmZero, 0) = 0)
                THROW 51203, 'Invalid batch settings.', 1;

            IF @RequireSequentialWindows = 1 AND @ReviewStart < @RegEnd
                THROW 51206, 'Review cannot start before registration ends.', 1;

            IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear = @SchoolYear AND (@Id IS NULL OR Id <> @Id))
                THROW 51204, 'Batch school year already exists.', 1;

            DECLARE @Affected int = 0;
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
