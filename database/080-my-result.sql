-- After 070. Deploy both batches in one transaction, binding @AppLogin only in the last.
CREATE OR ALTER PROCEDURE dbo.MyResult
    @UserId bigint, @SessionVersion int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        IF NOT EXISTS (
            SELECT 1 FROM dbo.Account a JOIN dbo.Student s ON s.UserId = a.Id
            JOIN dbo.EffectivePermission p ON p.UserId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'result.mine'
        ) THROW 51500, 'Student access denied.', 1;

        -- UX_Application_EverApproved guarantees at most one row. Exited has no current topic.
        SELECT a.State, t.Title, l.DisplayName AS LeadName,
               (SELECT STRING_AGG(CONVERT(nvarchar(max),g.DisplayName), N'、')
                       WITHIN GROUP (ORDER BY g.DisplayName,g.Id)
                FROM dbo.Invitation i JOIN dbo.Account g ON g.Id = i.InviteeId
                WHERE i.TopicId = t.Id AND i.State = 'Accepted') AS Joint
        FROM dbo.Application a
        LEFT JOIN dbo.Topic t ON t.Id = a.TopicId AND a.State = 'Approved'
        LEFT JOIN dbo.Account l ON l.Id = t.LeadId
        WHERE a.StudentId = @UserId AND a.ApprovedAt IS NOT NULL;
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
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.MyResult TO ' + @UserName + N';');
