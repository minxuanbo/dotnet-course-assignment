-- After 092. Deploy all GO batches in one transaction; bind @AppLogin in the final batch.
SET XACT_ABORT ON;
GO
IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE Code = 'statistics.read')
BEGIN
    INSERT dbo.Permission (Code, Label) VALUES ('statistics.read', N'查看全局统计');
    INSERT dbo.RolePermission (RoleId, PermissionCode)
    SELECT r.Id, 'statistics.read'
    FROM dbo.Role AS r
    WHERE r.Name = N'管理员'
      AND EXISTS (SELECT 1 FROM dbo.RolePermission AS rp
                  WHERE rp.RoleId = r.Id AND rp.PermissionCode = 'role.grant');
    IF @@ROWCOUNT <> 1 THROW 52003, 'Check the built-in administrator role before deployment.', 1;
END;
GO
CREATE OR ALTER PROCEDURE dbo.GlobalStatistics
    @UserId bigint,
    @SessionVersion int,
    @Year smallint = NULL,
    @Query nvarchar(120) = N'',
    @Offset bigint = 0,
    @PageSize int = 20
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;

    BEGIN TRY
        BEGIN TRANSACTION;
        IF NOT EXISTS
        (
            SELECT 1
            FROM dbo.Account AS a
            INNER JOIN dbo.EffectivePermission AS p ON p.UserId = a.Id
            WHERE a.Id = @UserId AND a.Enabled = 1 AND a.MustChangePassword = 0
              AND a.SessionVersion = @SessionVersion AND p.PermissionCode = 'statistics.read'
        )
            THROW 52000, 'Statistics access denied.', 1;

        IF @Year IS NOT NULL AND @Year NOT BETWEEN 1 AND 9998
            THROW 52002, 'Invalid school year.', 1;
        IF @Query IS NULL OR LEN(@Query) > 120 OR @Offset < 0 OR @PageSize < 1
            THROW 52002, 'Invalid statistics query.', 1;

        SELECT b.SchoolYear
        FROM dbo.Batch AS b
        ORDER BY b.SchoolYear DESC;

        IF @Year IS NULL
        BEGIN
            COMMIT TRANSACTION;
            RETURN;
        END;

        DECLARE @BatchId bigint = (SELECT Id FROM dbo.Batch WHERE SchoolYear = @Year);
        IF @BatchId IS NULL THROW 52001, 'Batch not found.', 1;

        -- No per-batch enrollment roster exists: use the same Student participation scope for every year.
        SELECT s.UserId
        INTO #Participants
        FROM dbo.Account AS a
        INNER JOIN dbo.Student AS s ON s.UserId = a.Id
        WHERE a.Enabled = 1
          AND EXISTS
          (
              SELECT 1 FROM dbo.EffectivePermission AS p
              WHERE p.UserId = a.Id AND p.PermissionCode = 'application.mine'
          );

        SELECT s.StudentNo, u.DisplayName, m.Name AS Major, p.UserId
        INTO #Unmatched
        FROM #Participants AS p
        INNER JOIN dbo.Student AS s ON s.UserId = p.UserId
        INNER JOIN dbo.Account AS u ON u.Id = p.UserId
        INNER JOIN dbo.Major AS m ON m.Id = s.MajorId
        WHERE NOT EXISTS
        (
            SELECT 1
            FROM dbo.Application AS a
            INNER JOIN dbo.Topic AS t ON t.Id = a.TopicId
            WHERE a.StudentId = p.UserId AND t.BatchId = @BatchId AND a.State = 'Approved'
        )
          AND (@Query = N'' OR CHARINDEX(@Query, s.StudentNo) > 0
               OR CHARINDEX(@Query, u.DisplayName) > 0 OR CHARINDEX(@Query, m.Name) > 0);

        SELECT
            (SELECT COUNT_BIG(*) FROM dbo.Topic AS t WHERE t.BatchId = @BatchId) AS TopicCount,
            (SELECT COUNT_BIG(*)
             FROM dbo.Application AS a
             INNER JOIN dbo.Topic AS t ON t.Id = a.TopicId
             WHERE t.BatchId = @BatchId) AS ApplicationCount,
            (SELECT COUNT_BIG(*) FROM #Participants) AS ParticipatingCount,
            (SELECT COUNT_BIG(DISTINCT a.StudentId)
             FROM dbo.Application AS a
             INNER JOIN dbo.Topic AS t ON t.Id = a.TopicId
             WHERE t.BatchId = @BatchId AND a.State = 'Approved') AS AdmittedCount,
            (SELECT COUNT_BIG(*) FROM #Unmatched) AS UnmatchedTotal;

        SELECT StudentNo, DisplayName, Major
        FROM #Unmatched
        ORDER BY StudentNo, UserId
        OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
IF @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL OR @AppLogin IN (N'dbo', N'guest', N'public')
    THROW 52004, 'Use the dedicated application database user from #03.', 1;
DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.GlobalStatistics TO ' + @UserName + N';');
