-- After 050. Deploy both batches in one transaction, binding @AppLogin only in the last batch.
CREATE OR ALTER PROCEDURE dbo.EditApplicationStatement
    @UserId bigint, @SessionVersion int, @ApplicationId bigint, @Version varbinary(max), @Statement nvarchar(max)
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

        DECLARE @Now datetime2(7) = SYSUTCDATETIME(), @Window int;
        SELECT @Window = w.RegistrationState
        FROM dbo.Application a JOIN dbo.Topic t ON t.Id = a.TopicId JOIN dbo.Batch b ON b.Id = t.BatchId
        CROSS APPLY dbo.BatchWindowState(@Now,b.RegistrationEnabled,b.RegStart,b.RegEnd,b.ReviewStart,b.ReviewEnd) w
        WHERE a.Id = @ApplicationId AND a.StudentId = @UserId AND a.State = 'Pending'
          AND DATALENGTH(@Version) = 8 AND a.RV = @Version;
        IF @Window IS NULL THROW 51509, 'Application changed.', 1;
        IF @Window <> 2 THROW 51503, 'Registration closed.', 1;

        UPDATE dbo.Application SET Statement = @Statement
        WHERE Id = @ApplicationId AND StudentId = @UserId AND State = 'Pending' AND RV = @Version;
        IF @@ROWCOUNT <> 1 THROW 51509, 'Application changed.', 1;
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
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.EditApplicationStatement TO ' + @UserName + N';');
