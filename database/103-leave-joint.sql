-- After 045. Deploy all GO batches in one transaction, binding @AppLogin only in the last batch.
IF COL_LENGTH(N'dbo.Invitation', N'EndedAt') IS NULL
    ALTER TABLE dbo.Invitation ADD EndedAt datetime2(3) NULL;
IF COL_LENGTH(N'dbo.Invitation', N'EndedBy') IS NULL
    ALTER TABLE dbo.Invitation ADD EndedBy bigint NULL;
IF COL_LENGTH(N'dbo.Invitation', N'EndReason') IS NULL
    ALTER TABLE dbo.Invitation ADD EndReason nvarchar(500) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Invitation_EndedBy' AND parent_object_id = OBJECT_ID(N'dbo.Invitation'))
    ALTER TABLE dbo.Invitation ADD CONSTRAINT FK_Invitation_EndedBy FOREIGN KEY (EndedBy) REFERENCES dbo.Teacher(UserId);

IF OBJECT_ID(N'dbo.CK_Invitation_Handling', N'C') IS NOT NULL
    ALTER TABLE dbo.Invitation DROP CONSTRAINT CK_Invitation_Handling;
ALTER TABLE dbo.Invitation WITH CHECK ADD CONSTRAINT CK_Invitation_Handling CHECK
(
    (State = 'Waiting' AND HandledAt IS NULL)
    OR (State IN ('Accepted', 'Declined', 'Cancelled', 'Ended') AND HandledAt IS NOT NULL)
);
ALTER TABLE dbo.Invitation CHECK CONSTRAINT CK_Invitation_Handling;

IF OBJECT_ID(N'dbo.CK_Invitation_End', N'C') IS NOT NULL
    ALTER TABLE dbo.Invitation DROP CONSTRAINT CK_Invitation_End;
ALTER TABLE dbo.Invitation WITH CHECK ADD CONSTRAINT CK_Invitation_End CHECK
(
    (State = 'Ended' AND EndedAt IS NOT NULL AND EndedBy IS NOT NULL AND EndReason IS NOT NULL
        AND LEN(TRIM(EndReason)) > 0 AND HandledAt IS NOT NULL AND EndedAt >= HandledAt)
    OR (State <> 'Ended' AND EndedAt IS NULL AND EndedBy IS NULL AND EndReason IS NULL)
);
ALTER TABLE dbo.Invitation CHECK CONSTRAINT CK_Invitation_End;
GO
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

        SELECT i.Id, t.Title, a.DisplayName, i.SentAt, i.State, i.HandledAt, i.RV,
               e.DisplayName AS EndedBy, i.EndedAt, i.EndReason,
               CONVERT(bit, IIF(i.State = 'Accepted' AND t.State = 'Published' AND t.LeadId <> i.InviteeId, 1, 0)) AS CanLeave
        INTO #Inbox
        FROM dbo.Invitation i
        JOIN dbo.Topic t ON t.Id = i.TopicId
        JOIN dbo.Account a ON a.Id = i.InviterId
        LEFT JOIN dbo.Account e ON e.Id = i.EndedBy
        WHERE i.InviteeId = @UserId AND
            (@Query = N'' OR CHARINDEX(@Query, t.Title) > 0 OR CHARINDEX(@Query, a.DisplayName) > 0);

        SELECT COUNT(*) FROM #Inbox;
        SELECT Id, Title, DisplayName, SentAt, State, HandledAt, RV, EndedBy, EndedAt, EndReason, CanLeave
        FROM #Inbox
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
CREATE OR ALTER PROCEDURE dbo.LeaveJoint
    @UserId bigint, @SessionVersion int, @InvitationId bigint, @Version varbinary(max)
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
            JOIN dbo.Topic t ON t.Id = i.TopicId
            JOIN dbo.Account a ON a.Id = i.InviteeId
            JOIN dbo.EffectivePermission p ON p.UserId = a.Id
            WHERE i.Id = @InvitationId AND i.InviteeId = @UserId AND t.LeadId <> @UserId
              AND t.State = 'Published'
              AND a.Enabled = 1 AND a.MustChangePassword = 0 AND a.SessionVersion = @SessionVersion
              AND p.PermissionCode = 'invite.respond'
        ) THROW 51700, 'Invitation access denied.', 1;

        DECLARE @Now datetime2(3) = SYSUTCDATETIME();
        UPDATE i
        SET State = 'Ended', EndedAt = @Now, EndedBy = @UserId, EndReason = N'本人退出联合指导'
        FROM dbo.Invitation i
        JOIN dbo.Topic t ON t.Id = i.TopicId
        WHERE i.Id = @InvitationId AND i.InviteeId = @UserId AND i.State = 'Accepted'
          AND DATALENGTH(@Version) = 8 AND i.RV = @Version AND t.LeadId <> @UserId
          AND t.State = 'Published';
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

EXEC(N'GRANT EXECUTE ON OBJECT::dbo.LeaveJoint TO ' + @UserName + N';');
