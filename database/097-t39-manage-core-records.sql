-- After 030 and 050. Execute all GO batches in one transaction as the deployer.
-- Bind @AppLogin (nvarchar(128)) only in the last batch. The app user must already exist.
SET XACT_ABORT ON;
GO
CREATE OR ALTER PROCEDURE dbo.BatchDelete
    @UserId bigint,
    @SessionVersion int,
    @Id bigint,
    @RV varbinary(8)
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

        DECLARE @RegistrationEnabled bit, @CurrentRV binary(8);
        SELECT @RegistrationEnabled = RegistrationEnabled, @CurrentRV = RV
        FROM dbo.Batch WHERE Id = @Id;
        IF @RegistrationEnabled IS NULL THROW 51201, 'Batch not found.', 1;
        IF @RV IS NULL OR DATALENGTH(@RV) <> 8 OR @CurrentRV <> @RV
            THROW 51202, 'Batch version conflict.', 1;
        IF @RegistrationEnabled = 1
            THROW 51207, 'Close the batch before deletion.', 1;
        IF EXISTS (SELECT 1 FROM dbo.Topic WHERE BatchId = @Id)
            OR EXISTS
            (
                SELECT 1 FROM dbo.Application AS a
                INNER JOIN dbo.Topic AS t ON t.Id = a.TopicId
                WHERE t.BatchId = @Id
            )
            THROW 51208, 'Batch already has topics or applications.', 1;

        DELETE dbo.Batch WHERE Id = @Id AND RV = @RV AND RegistrationEnabled = 0;
        IF @@ROWCOUNT <> 1 THROW 51202, 'Batch version conflict.', 1;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
IF @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL OR @AppLogin IN (N'dbo', N'guest', N'public')
    THROW 51205, 'Use the dedicated application database user from #03.', 1;

EXEC(N'GRANT EXECUTE ON OBJECT::dbo.BatchDelete TO ' + @UserName + N';');
