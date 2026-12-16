-- After 030-topics.sql. Execute GO batches in one deployment transaction, @AppLogin in last batch only.
IF OBJECT_ID(N'dbo.Invitation', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Invitation
    (
        Id bigint IDENTITY CONSTRAINT PK_Invitation PRIMARY KEY,
        TopicId bigint NOT NULL CONSTRAINT FK_Invitation_Topic REFERENCES dbo.Topic(Id),
        InviterId bigint NOT NULL CONSTRAINT FK_Invitation_Inviter REFERENCES dbo.Teacher(UserId),
        InviteeId bigint NOT NULL CONSTRAINT FK_Invitation_Invitee REFERENCES dbo.Teacher(UserId),
        State varchar(16) COLLATE Latin1_General_100_BIN2 NOT NULL,
        SentAt datetime2(3) NOT NULL,
        HandledAt datetime2(3) NULL,
        RV rowversion NOT NULL,
        CONSTRAINT CK_Invitation_DifferentTeachers CHECK (InviterId <> InviteeId),
        CONSTRAINT CK_Invitation_Handling CHECK
        (
            (State = 'Waiting' AND HandledAt IS NULL)
            OR (State IN ('Accepted', 'Declined', 'Cancelled') AND HandledAt IS NOT NULL)
        )
    );

    CREATE UNIQUE INDEX UX_Invitation_Live ON dbo.Invitation (TopicId, InviteeId)
        WHERE State IN ('Waiting', 'Accepted');
    CREATE INDEX IX_Invitation_Inbox ON dbo.Invitation (InviteeId, State, TopicId);
END;
GO
CREATE OR ALTER FUNCTION dbo.InvitationTopic (@UserId bigint, @SessionVersion int, @TopicId bigint)
RETURNS TABLE
AS RETURN
(
    SELECT t.Title, t.State
    FROM dbo.Topic AS t
    JOIN dbo.Account AS a ON a.Id = t.LeadId
    JOIN dbo.EffectivePermission AS p ON p.UserId = a.Id
    WHERE t.Id = @TopicId AND t.LeadId = @UserId AND p.PermissionCode = 'invite.send'
        AND a.Enabled = 1 AND a.MustChangePassword = 0 AND a.SessionVersion = @SessionVersion
);
GO
CREATE OR ALTER FUNCTION dbo.InvitationCandidates (@TopicId bigint, @UserId bigint)
RETURNS TABLE
AS RETURN
(
    SELECT a.Id, a.DisplayName, t.EmployeeNo
    FROM dbo.Teacher AS t
    JOIN dbo.Account AS a ON a.Id = t.UserId
    JOIN dbo.EffectivePermission AS p ON p.UserId = a.Id
    WHERE p.PermissionCode = 'invite.respond' AND a.Enabled = 1 AND a.MustChangePassword = 0
        AND a.Id <> @UserId AND NOT EXISTS
        (SELECT 1 FROM dbo.Invitation AS i WHERE i.TopicId = @TopicId AND i.InviteeId = a.Id
            AND i.State IN ('Waiting', 'Accepted'))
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
        DECLARE @Title nvarchar(120), @State varchar(16);
        SELECT @Title = Title, @State = State FROM dbo.InvitationTopic(@UserId, @SessionVersion, @TopicId);
        IF @Title IS NULL THROW 51700, 'Invitation access denied.', 1;
        IF @State <> 'Published' THROW 51701, 'Topic withdrawn.', 1;

        DECLARE @Rows table (Id bigint, DisplayName nvarchar(80), EmployeeNo nvarchar(32),
            State varchar(16), SentAt datetime2(3));
        IF @Candidates = 1
            INSERT @Rows (Id, DisplayName, EmployeeNo)
            SELECT Id, DisplayName, EmployeeNo FROM dbo.InvitationCandidates(@TopicId, @UserId)
            WHERE @Query <> N'' AND (CHARINDEX(@Query, EmployeeNo) > 0 OR CHARINDEX(@Query, DisplayName) > 0);
        ELSE
            INSERT @Rows
            SELECT i.Id, a.DisplayName, t.EmployeeNo, i.State, i.SentAt
            FROM dbo.Invitation AS i
            JOIN dbo.Teacher AS t ON t.UserId = i.InviteeId
            JOIN dbo.Account AS a ON a.Id = t.UserId
            WHERE i.TopicId = @TopicId
                AND (@Query = N'' OR CHARINDEX(@Query, t.EmployeeNo) > 0 OR CHARINDEX(@Query, a.DisplayName) > 0);

        SELECT @Title, COUNT(*) FROM @Rows;
        SELECT Id, DisplayName, EmployeeNo, State, SentAt FROM @Rows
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
CREATE OR ALTER PROCEDURE dbo.SendInvitation
    @UserId bigint, @SessionVersion int, @TopicId bigint, @InviteeId bigint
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

        DECLARE @State varchar(16);
        SELECT @State = State FROM dbo.InvitationTopic(@UserId, @SessionVersion, @TopicId);
        IF @State IS NULL THROW 51700, 'Invitation access denied.', 1;
        IF @State <> 'Published' THROW 51701, 'Topic withdrawn.', 1;

        INSERT dbo.Invitation (TopicId, InviterId, InviteeId, State, SentAt)
        SELECT @TopicId, @UserId, Id, 'Waiting', SYSUTCDATETIME()
        FROM dbo.InvitationCandidates(@TopicId, @UserId) WHERE Id = @InviteeId;
        IF @@ROWCOUNT <> 1 THROW 51702, 'Teacher unavailable or already invited.', 1;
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
    THROW 51703, 'Use the dedicated application user from #03.', 1;

EXEC(N'GRANT EXECUTE ON OBJECT::dbo.InvitationList TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.SendInvitation TO ' + @UserName + N';');
