-- #06: run as one standalone batch after 010 and 015. No parameters.
-- A caller-owned transaction would be rolled back by dbo.UserChange on failure.
IF @@TRANCOUNT <> 0 OR (@@OPTIONS & 2) <> 0
BEGIN
    RAISERROR('Use a fresh connection with implicit transactions off and no outer transaction.', 16, 1);
    RETURN;
END;

SET NOCOUNT ON;
SET XACT_ABORT ON;
SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
IF DB_NAME() <> N'Graduation_Test'
    THROW 51460, 'The last-grant fixture requires Graduation_Test.', 1;

DECLARE @AdminId bigint, @SessionVersion int, @Version binary(8), @LockResult int,
        @GrantCount int, @GrantOwner bigint, @Failure int;

BEGIN TRY
    BEGIN TRANSACTION;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;

    SELECT @AdminId = Id, @SessionVersion = SessionVersion, @Version = RV
    FROM dbo.Account
    WHERE Login = N'admin' AND Enabled = 1 AND MustChangePassword = 0;
    IF @AdminId IS NULL THROW 51461, 'Expected an enabled, sign-in ready admin.', 1;

    -- Match RoleEnsureGrantAccess, including recoverable first-login accounts.
    SELECT @GrantCount = COUNT(*), @GrantOwner = MIN(a.Id)
    FROM dbo.Account AS a
    JOIN dbo.EffectivePermission AS p ON p.UserId = a.Id
    WHERE a.Enabled = 1 AND p.PermissionCode = 'role.grant'
      AND (a.MustChangePassword = 0 OR EXISTS
          (SELECT 1 FROM dbo.EffectivePermission WHERE UserId = a.Id AND PermissionCode = 'account.self'));
    IF @GrantCount <> 1 OR @GrantOwner <> @AdminId
        THROW 51462, 'Admin must be the only usable role.grant account.', 1;
    EXEC dbo.RoleRequireAccess @AdminId, @SessionVersion, 'user.disable';

    EXEC dbo.UserChange @UserId = @AdminId, @SessionVersion = @SessionVersion,
        @TargetId = @AdminId, @Version = @Version, @Action = 'disable';

    -- Unexpected success leaves our outer transaction open. Never persist it.
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW 51463, 'Disabling the last role.grant account unexpectedly succeeded.', 1;
END TRY
BEGIN CATCH
    SET @Failure = ERROR_NUMBER();
    -- UserChange normally rolls back the entire transaction before rethrowing.
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    IF @Failure <> 51074 OR ISNULL(PARSENAME(ERROR_PROCEDURE(), 1), N'') <> N'RoleEnsureGrantAccess'
        THROW;
END CATCH;

IF @@TRANCOUNT <> 0 OR XACT_STATE() <> 0
    THROW 51464, 'The fixture left a transaction open.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.Account
    WHERE Id = @AdminId AND Login = N'admin' AND Enabled = 1 AND MustChangePassword = 0
      AND SessionVersion = @SessionVersion AND RV = @Version
)
    THROW 51465, 'Admin state or version changed after rollback.', 1;

EXEC dbo.RoleRequireAccess @AdminId, @SessionVersion, 'role.grant';
EXEC dbo.RoleRequireAccess @AdminId, @SessionVersion, 'user.disable';
SELECT 'PASS' AS Result, @Failure AS ErrorNumber, @GrantCount AS GrantAccountsBefore,
       @@TRANCOUNT AS OpenTransactions, XACT_STATE() AS TransactionState;
