-- After 050. Execute all batches in one transaction, binding @AppLogin only in the final batch.
SET XACT_ABORT ON;
GO
CREATE OR ALTER PROCEDURE dbo.WithdrawApplication
    @UserId bigint, @SessionVersion int, @ApplicationId bigint, @Version binary(8)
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
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'application.withdraw'
        ) THROW 51500, 'Student access denied.', 1;
        IF NOT EXISTS (SELECT 1 FROM dbo.Application WHERE Id = @ApplicationId AND StudentId = @UserId)
            THROW 51500, 'Student access denied.', 1;

        UPDATE dbo.Application SET State = 'Withdrawn', WithdrawnAt = SYSUTCDATETIME()
        WHERE Id = @ApplicationId AND StudentId = @UserId AND State = 'Pending' AND RV = @Version;
        IF @@ROWCOUNT <> 1 THROW 51509, 'Application changed.', 1;
        INSERT dbo.AuditLog (OperatorId, ActionCode, ObjectType, ObjectId)
        VALUES (@UserId, 'application.withdraw', 'application', @ApplicationId);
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
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.WithdrawApplication TO ' + @UserName + N';');
