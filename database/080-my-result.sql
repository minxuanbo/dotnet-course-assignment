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

        -- A current published match takes priority over earlier, still hidden outcomes.
        IF NOT EXISTS (SELECT 1 FROM dbo.Application a JOIN dbo.Topic t ON t.Id=a.TopicId JOIN dbo.Batch b ON b.Id=t.BatchId
                       WHERE a.StudentId=@UserId AND a.State='Approved'
                         AND (b.ResultMode='Immediate' OR b.ResultsPublishedAt IS NOT NULL))
           AND EXISTS (SELECT 1 FROM dbo.Application a JOIN dbo.Topic t ON t.Id=a.TopicId JOIN dbo.Batch b ON b.Id=t.BatchId
                   WHERE a.StudentId=@UserId AND
                     (a.ApprovedAt IS NOT NULL OR a.State='Rejected' OR (a.State='Invalidated' AND a.CloseCode='OTHER_ACCEPTED'))
                     AND b.ResultMode='AfterReview'
                     AND b.ResultsPublishedAt IS NULL)
        BEGIN
            SELECT 'Unpublished', NULL, NULL, NULL;
            COMMIT TRANSACTION;
            RETURN;
        END;
        SELECT TOP (1) a.State, t.Title, l.DisplayName AS LeadName,
               (SELECT STRING_AGG(CONVERT(nvarchar(max),g.DisplayName), N'、')
                       WITHIN GROUP (ORDER BY g.DisplayName,g.Id)
                FROM dbo.Invitation i JOIN dbo.Account g ON g.Id = i.InviteeId
                WHERE i.TopicId = t.Id AND i.State = 'Accepted' AND i.InviteeId <> t.LeadId) AS Joint
        FROM dbo.Application a
        LEFT JOIN dbo.Topic t ON t.Id = a.TopicId AND a.State = 'Approved'
        LEFT JOIN dbo.Account l ON l.Id = t.LeadId
        WHERE a.StudentId = @UserId AND a.ApprovedAt IS NOT NULL
        ORDER BY CASE WHEN a.State = 'Approved' THEN 0 ELSE 1 END, a.ApprovedAt DESC, a.Id DESC;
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
