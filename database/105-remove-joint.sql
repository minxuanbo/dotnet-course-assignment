-- After 103. Deploy all GO batches in one transaction, binding @AppLogin only in the last batch.
CREATE OR ALTER FUNCTION dbo.InvitationTopic (@UserId bigint, @SessionVersion int, @TopicId bigint)
RETURNS TABLE
AS RETURN
(
    SELECT t.Title, t.State, t.RV
    FROM dbo.Topic t
    JOIN dbo.Account a ON a.Id = t.LeadId
    JOIN dbo.EffectivePermission p ON p.UserId = a.Id
    WHERE t.Id = @TopicId AND t.LeadId = @UserId AND p.PermissionCode = 'invite.send'
      AND a.Enabled = 1 AND a.MustChangePassword = 0 AND a.SessionVersion = @SessionVersion
);
GO
CREATE OR ALTER PROCEDURE dbo.InvitationList
    @UserId bigint, @SessionVersion int, @TopicId bigint,
    @Candidates bit, @Query nvarchar(80), @Page int, @PageSize int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @Title nvarchar(120), @State varchar(16), @TopicVersion binary(8);
        SELECT @Title = Title, @State = State, @TopicVersion = RV
        FROM dbo.InvitationTopic(@UserId, @SessionVersion, @TopicId);
        IF @Title IS NULL OR NOT EXISTS (SELECT 1 FROM dbo.TopicScope(@UserId) WHERE Id = @TopicId)
            THROW 51700, 'Invitation access denied.', 1;
        IF @State <> 'Published' THROW 51701, 'Topic withdrawn.', 1;

        DECLARE @Rows table (Id bigint, DisplayName nvarchar(80), EmployeeNo nvarchar(32),
            State varchar(16), SentAt datetime2(3), RV binary(8), CanRemove bit);
        IF @Candidates = 1
            INSERT @Rows (Id, DisplayName, EmployeeNo, CanRemove)
            SELECT Id, DisplayName, EmployeeNo, 0 FROM dbo.InvitationCandidates(@TopicId, @UserId)
            WHERE @Query <> N'' AND (CHARINDEX(@Query, EmployeeNo) > 0 OR CHARINDEX(@Query, DisplayName) > 0);
        ELSE
            INSERT @Rows
            SELECT i.Id, a.DisplayName, t.EmployeeNo, i.State, i.SentAt, i.RV,
                CONVERT(bit, IIF(i.State = 'Accepted' AND EXISTS
                    (SELECT 1 FROM dbo.Topic WHERE Id = @TopicId AND LeadId = @UserId)
                    AND i.InviteeId <> @UserId, 1, 0))
            FROM dbo.Invitation i
            JOIN dbo.Teacher t ON t.UserId = i.InviteeId
            JOIN dbo.Account a ON a.Id = t.UserId
            WHERE i.TopicId = @TopicId
                AND (@Query = N'' OR CHARINDEX(@Query, t.EmployeeNo) > 0 OR CHARINDEX(@Query, a.DisplayName) > 0);

        SELECT @Title, COUNT(*), @TopicVersion FROM @Rows;
        SELECT Id, DisplayName, EmployeeNo, State, SentAt, RV, CanRemove FROM @Rows
        ORDER BY SentAt DESC, EmployeeNo, Id DESC
        OFFSET (CONVERT(bigint, @Page) - 1) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.RemoveJoint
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
            JOIN dbo.Account a ON a.Id = t.LeadId
            JOIN dbo.EffectivePermission p ON p.UserId = a.Id
            WHERE i.Id = @InvitationId AND t.LeadId = @UserId AND i.InviteeId <> t.LeadId
              AND t.State = 'Published'
              AND a.Enabled = 1 AND a.MustChangePassword = 0 AND a.SessionVersion = @SessionVersion
              AND p.PermissionCode = 'invite.send'
              AND EXISTS (SELECT 1 FROM dbo.TopicScope(@UserId) s WHERE s.Id = t.Id)
        ) THROW 51700, 'Invitation access denied.', 1;

        IF EXISTS (SELECT 1 FROM dbo.Invitation WHERE Id = @InvitationId AND State = 'Ended'
            AND EndedBy = @UserId AND EndReason = N'主指导移除联合指导')
        BEGIN
            COMMIT TRANSACTION;
            RETURN;
        END;

        UPDATE i
        SET State = 'Ended', EndedAt = SYSUTCDATETIME(), EndedBy = @UserId,
            EndReason = N'主指导移除联合指导'
        FROM dbo.Invitation i
        JOIN dbo.Topic t ON t.Id = i.TopicId
        WHERE i.Id = @InvitationId AND i.State = 'Accepted' AND t.State = 'Published'
          AND DATALENGTH(@Version) = 8 AND i.RV = @Version;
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

EXEC(N'GRANT EXECUTE ON OBJECT::dbo.InvitationList TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.RemoveJoint TO ' + @UserName + N';');
