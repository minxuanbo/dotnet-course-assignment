-- After 065. Deploy both GO batches in one transaction, @AppLogin only in the last batch.
CREATE OR ALTER PROCEDURE dbo.RecordExit
    @UserId bigint, @SessionVersion int, @TopicId bigint, @ApplicationId bigint,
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
            SELECT 1 FROM dbo.ReviewTarget(@UserId, @SessionVersion, @TopicId, @ApplicationId, 'exit.record')
            WHERE StudentId <> @UserId
        ) THROW 51600, 'Exit access denied.', 1;

        DECLARE @Whitespace nvarchar(25) =
            NCHAR(9) + NCHAR(10) + NCHAR(11) + NCHAR(12) + NCHAR(13) + NCHAR(32) + NCHAR(133)
            + NCHAR(160) + NCHAR(5760) + NCHAR(8192) + NCHAR(8193) + NCHAR(8194) + NCHAR(8195)
            + NCHAR(8196) + NCHAR(8197) + NCHAR(8198) + NCHAR(8199) + NCHAR(8200) + NCHAR(8201)
            + NCHAR(8202) + NCHAR(8232) + NCHAR(8233) + NCHAR(8239) + NCHAR(8287) + NCHAR(12288);
        SET @Reason = TRIM(@Whitespace FROM @Reason);
        IF ISNULL(@Confirmed, 0) = 0 OR @Reason IS NULL OR DATALENGTH(@Reason) NOT BETWEEN 2 AND 1000
            THROW 51603, 'Confirmation and reason required.', 1;

        -- Exit is independent of both windows. ApprovedAt remains the permanent admission marker.
        UPDATE dbo.Application
        SET State = 'Exited', ExitedBy = @UserId, ExitedAt = SYSUTCDATETIME(), ExitReason = @Reason
        WHERE Id = @ApplicationId AND TopicId = @TopicId AND State = 'Approved' AND RV = @Version;
        IF @@ROWCOUNT <> 1 THROW 51601, 'Application changed.', 1;
        INSERT dbo.AuditLog (OperatorId, ActionCode, ObjectType, ObjectId)
        VALUES (@UserId, 'application.exit', 'application', @ApplicationId);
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
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.RecordExit TO ' + @UserName + N';');
