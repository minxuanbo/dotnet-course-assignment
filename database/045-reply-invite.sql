-- After 035 and 040. Run GO batches in one transaction, binding @AppLogin in the last batch.
CREATE OR ALTER PROCEDURE dbo.InvitationInbox
    @UserId bigint, @SessionVersion int, @Query nvarchar(120), @Page int, @PageSize int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        IF NOT EXISTS (
            SELECT 1 FROM dbo.Account a
            JOIN dbo.Teacher t ON t.UserId = a.Id
            JOIN dbo.EffectivePermission p ON p.UserId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'invite.respond'
        ) THROW 51700, 'Invitation access denied.', 1;

        SELECT i.Id, t.Title, a.DisplayName, i.SentAt, i.State, i.HandledAt, i.RV
        INTO #Inbox
        FROM dbo.Invitation i
        JOIN dbo.Topic t ON t.Id = i.TopicId
        JOIN dbo.Account a ON a.Id = i.InviterId
        WHERE i.InviteeId = @UserId AND
            (@Query = N'' OR CHARINDEX(@Query, t.Title) > 0 OR CHARINDEX(@Query, a.DisplayName) > 0);

        SELECT COUNT(*) FROM #Inbox;
        SELECT Id, Title, DisplayName, SentAt, State, HandledAt, RV FROM #Inbox
        ORDER BY SentAt DESC, Id DESC
        OFFSET (CONVERT(bigint, @Page) - 1) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.RespondInvite
    @UserId bigint, @SessionVersion int, @InvitationId bigint, @Version binary(8), @Accept bit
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

        IF NOT EXISTS (
            SELECT 1 FROM dbo.Invitation i
            JOIN dbo.Account a ON a.Id = i.InviteeId
            JOIN dbo.EffectivePermission p ON p.UserId = a.Id
            WHERE i.Id = @InvitationId AND a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'invite.respond'
        ) THROW 51700, 'Invitation access denied.', 1;

        UPDATE i
        SET State = CASE WHEN @Accept = 1 THEN 'Accepted' ELSE 'Declined' END,
            HandledAt = SYSUTCDATETIME()
        FROM dbo.Invitation i
        JOIN dbo.Topic t ON t.Id = i.TopicId
        WHERE i.Id = @InvitationId AND i.InviteeId = @UserId AND i.State = 'Waiting' AND i.RV = @Version
          AND t.State = 'Published' AND t.LeadId = i.InviterId
          AND (@Accept = 0 OR (@Accept = 1 AND EXISTS (
              SELECT 1 FROM dbo.Account a
              JOIN dbo.EffectivePermission p ON p.UserId = a.Id
              WHERE a.Id = i.InviterId AND a.Enabled = 1 AND a.MustChangePassword = 0
                AND p.PermissionCode = 'invite.send'
          )));
        IF @@ROWCOUNT <> 1 THROW 51801, 'Invitation no longer available.', 1;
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
    THROW 51802, 'Use the dedicated application user from #03.', 1;

EXEC(N'GRANT EXECUTE ON OBJECT::dbo.InvitationInbox TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.RespondInvite TO ' + @UserName + N';');
