-- After 070. Two batches in one deployment transaction. Bind @AppLogin in the last batch only.
CREATE OR ALTER PROCEDURE dbo.MyAdvisees
    @UserId bigint, @SessionVersion int, @Year smallint = NULL, @TopicId bigint = NULL,
    @IsLead bit = NULL, @Q nvarchar(120) = NULL, @Offset bigint = 0, @PageSize int = 20
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        IF NOT EXISTS (
            SELECT 1 FROM dbo.Account a JOIN dbo.Teacher t ON t.UserId = a.Id
            JOIN dbo.EffectivePermission p ON p.UserId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'result.advisees'
        ) THROW 51600, 'Advisees access denied.', 1;

        SELECT t.Id, t.Title, b.SchoolYear, CONVERT(bit, IIF(t.LeadId = @UserId, 1, 0)) AS IsLead
        INTO #Topics
        FROM dbo.TopicScope(@UserId) s JOIN dbo.Topic t ON t.Id = s.Id
        JOIN dbo.Batch b ON b.Id = t.BatchId;

        IF @TopicId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM #Topics WHERE Id = @TopicId)
            THROW 51600, 'Advisees access denied.', 1;

        SELECT t.Id, t.Title, t.SchoolYear FROM #Topics t
        WHERE EXISTS (SELECT 1 FROM dbo.Application a WHERE a.TopicId = t.Id AND a.State = 'Approved')
        ORDER BY t.SchoolYear DESC, t.Title, t.Id;

        SELECT a.Id, t.SchoolYear, t.Title, t.IsLead, s.StudentNo, u.DisplayName, m.Name AS Major, a.ApprovedAt
        INTO #Matches
        FROM #Topics t JOIN dbo.Application a ON a.TopicId = t.Id
        JOIN dbo.Student s ON s.UserId = a.StudentId JOIN dbo.Account u ON u.Id = s.UserId
        JOIN dbo.Major m ON m.Id = s.MajorId
        WHERE a.State = 'Approved' AND (@Year IS NULL OR t.SchoolYear = @Year)
          AND (@TopicId IS NULL OR t.Id = @TopicId) AND (@IsLead IS NULL OR t.IsLead = @IsLead)
          AND (@Q IS NULL OR CHARINDEX(@Q, s.StudentNo) > 0 OR CHARINDEX(@Q, u.DisplayName) > 0);

        SELECT COUNT(*) FROM #Matches;
        SELECT SchoolYear, Title, IsLead, StudentNo, DisplayName, Major, ApprovedAt FROM #Matches
        ORDER BY SchoolYear DESC, ApprovedAt DESC, Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
IF @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL OR @AppLogin IN (N'dbo', N'guest', N'public')
    THROW 51604, 'Use the dedicated application database user from #03.', 1;
DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.MyAdvisees TO ' + @UserName + N';');
