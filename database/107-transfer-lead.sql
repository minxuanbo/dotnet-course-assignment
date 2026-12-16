-- Deploy after 105-remove-joint.sql. Bind @AppLogin only in the last batch.
IF OBJECT_ID(N'dbo.LeadTransferHistory', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.LeadTransferHistory
    (
        Id bigint IDENTITY CONSTRAINT PK_LeadTransferHistory PRIMARY KEY,
        TopicId bigint NOT NULL CONSTRAINT FK_LeadTransferHistory_Topic REFERENCES dbo.Topic(Id),
        PreviousLeadId bigint NOT NULL CONSTRAINT FK_LeadTransferHistory_Previous REFERENCES dbo.Teacher(UserId),
        NewLeadId bigint NOT NULL CONSTRAINT FK_LeadTransferHistory_New REFERENCES dbo.Teacher(UserId),
        TransferredAt datetime2(3) NOT NULL,
        CONSTRAINT CK_LeadTransferHistory_Different CHECK (PreviousLeadId <> NewLeadId)
    );
    CREATE INDEX IX_LeadTransferHistory_Topic ON dbo.LeadTransferHistory(TopicId, TransferredAt DESC, Id DESC);
END;
GO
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
CREATE OR ALTER PROCEDURE dbo.TransferLead
    @UserId bigint, @SessionVersion int, @TopicId bigint, @InvitationId bigint,
    @InvitationVersion varbinary(max), @TopicVersion varbinary(max)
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
            SELECT 1 FROM dbo.Account a
            JOIN dbo.Teacher t ON t.UserId = a.Id
            JOIN dbo.EffectivePermission p ON p.UserId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'invite.send'
        ) THROW 51700, 'Lead transfer access denied.', 1;

        IF NOT EXISTS (
            SELECT 1 FROM dbo.InvitationTopic(@UserId, @SessionVersion, @TopicId)
            WHERE State = 'Published'
        ) THROW 51700, 'Lead transfer access denied.', 1;

        DECLARE @SuccessorId bigint, @Now datetime2(3) = SYSUTCDATETIME();
        SELECT @SuccessorId = i.InviteeId
        FROM dbo.Invitation i
        WHERE i.Id = @InvitationId AND i.TopicId = @TopicId AND i.State = 'Accepted'
          AND i.InviteeId <> @UserId;
        IF @SuccessorId IS NULL THROW 51803, 'Lead transfer invitation is no longer available.', 1;
        IF NOT EXISTS (
            SELECT 1 FROM dbo.Teacher t
            JOIN dbo.Account a ON a.Id = t.UserId
            JOIN dbo.EffectivePermission p ON p.UserId = a.Id AND p.PermissionCode = 'invite.respond'
            WHERE t.UserId = @SuccessorId AND a.Enabled = 1 AND a.MustChangePassword = 0
        ) THROW 51803, 'Lead transfer target is no longer eligible.', 1;

        IF DATALENGTH(@InvitationVersion) <> 8 OR DATALENGTH(@TopicVersion) <> 8
            THROW 51803, 'Lead transfer version is invalid.', 1;
        IF NOT EXISTS (SELECT 1 FROM dbo.TopicScope(@SuccessorId) s WHERE s.Id = @TopicId)
            THROW 51803, 'Lead transfer target is no longer a joint advisor.', 1;

        UPDATE dbo.Invitation
        SET State = 'Ended', EndedAt = @Now, EndedBy = @UserId,
            EndReason = N'移交主指导'
        WHERE Id = @InvitationId AND TopicId = @TopicId AND InviteeId = @SuccessorId
          AND State = 'Accepted' AND RV = @InvitationVersion;
        IF @@ROWCOUNT <> 1 THROW 51803, 'Lead transfer invitation changed.', 1;

        UPDATE dbo.Topic SET LeadId = @SuccessorId
        WHERE Id = @TopicId AND LeadId = @UserId AND State = 'Published' AND RV = @TopicVersion;
        IF @@ROWCOUNT <> 1 THROW 51803, 'Lead transfer topic changed.', 1;

        INSERT dbo.LeadTransferHistory(TopicId, PreviousLeadId, NewLeadId, TransferredAt)
        VALUES (@TopicId, @UserId, @SuccessorId, @Now);
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.TopicLeadTransfers
    @UserId bigint, @SessionVersion int, @TopicId bigint
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        IF NOT EXISTS (SELECT 1 FROM dbo.InvitationTopic(@UserId, @SessionVersion, @TopicId))
            THROW 51700, 'Lead transfer history access denied.', 1;

        SELECT h.Id, h.PreviousLeadId, p.DisplayName AS PreviousLead,
               h.NewLeadId, n.DisplayName AS NewLead, h.TransferredAt
        FROM dbo.LeadTransferHistory h
        JOIN dbo.Account p ON p.Id = h.PreviousLeadId
        JOIN dbo.Account n ON n.Id = h.NewLeadId
        WHERE h.TopicId = @TopicId
        ORDER BY h.TransferredAt, h.Id;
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
    THROW 51804, 'Use the dedicated application user from #03.', 1;
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.TransferLead TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.TopicLeadTransfers TO ' + @UserName + N';');
