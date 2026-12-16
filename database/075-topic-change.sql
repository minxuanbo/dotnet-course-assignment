-- After 065. Deploy in one transaction, binding @AppLogin only in the last batch.
CREATE OR ALTER FUNCTION dbo.LeadTopic(@UserId bigint, @SessionVersion int, @TopicId bigint, @Withdraw bit)
RETURNS TABLE AS RETURN
(
    SELECT t.Id, t.Title, t.Summary, t.Requirements, t.Quota, b.SchoolYear, a.DisplayName, t.RV,
        IIF(t.State = 'Published' AND ISNULL(c.Approved, 0) = 0, 1, 0) AS CanChange
    FROM dbo.Topic t JOIN dbo.Batch b ON b.Id = t.BatchId
    JOIN dbo.Account a ON a.Id = t.LeadId
    LEFT JOIN dbo.TopicCounts c ON c.TopicId = t.Id
    WHERE t.Id = @TopicId AND t.LeadId = @UserId AND a.SessionVersion = @SessionVersion
      AND a.Enabled = 1 AND a.MustChangePassword = 0
      AND EXISTS (SELECT 1 FROM dbo.EffectivePermission WHERE UserId = @UserId
          AND PermissionCode = CASE @Withdraw WHEN 1 THEN 'topic.withdraw' WHEN 0 THEN 'topic.edit' END)
);
GO
CREATE OR ALTER PROCEDURE dbo.TopicEditOptions
    @UserId bigint, @SessionVersion int, @TopicId bigint
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        SELECT * INTO #Target FROM dbo.LeadTopic(@UserId, @SessionVersion, @TopicId, 0);
        IF @@ROWCOUNT = 0 THROW 51400, 'Topic access denied.', 1;
        IF EXISTS (SELECT 1 FROM #Target WHERE CanChange = 0) THROW 51405, 'Topic no longer editable.', 1;

        SELECT Title, Summary, Requirements, Quota, SchoolYear, DisplayName, RV FROM #Target;
        SELECT m.Id, m.Name, IIF(tm.TopicId IS NULL, 0, 1) AS Selected
        FROM dbo.Major m LEFT JOIN dbo.TopicMajor tm ON tm.MajorId = m.Id AND tm.TopicId = @TopicId
        ORDER BY m.Name, m.Id;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.ChangeTopic
    @UserId bigint, @SessionVersion int, @TopicId bigint, @Version varbinary(max), @Withdraw bit,
    @Title nvarchar(max) = NULL, @Summary nvarchar(max) = NULL, @Requirements nvarchar(max) = NULL,
    @Quota int = NULL, @MajorIds nvarchar(max) = NULL, @Reason nvarchar(max) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @LockResult int;
        EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
            @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
        IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;

        DECLARE @Ready bit;
        SELECT @Ready = IIF(CanChange = 1 AND DATALENGTH(@Version) = 8 AND RV = @Version, 1, 0)
        FROM dbo.LeadTopic(@UserId, @SessionVersion, @TopicId, @Withdraw);
        IF @Ready IS NULL THROW 51400, 'Topic access denied.', 1;
        IF @Ready = 0 THROW 51405, 'Topic changed or has admissions.', 1;

        DECLARE @Whitespace nvarchar(25) =
            NCHAR(9)+NCHAR(10)+NCHAR(11)+NCHAR(12)+NCHAR(13)+NCHAR(32)+NCHAR(133)+NCHAR(160)+NCHAR(5760)
            +NCHAR(8192)+NCHAR(8193)+NCHAR(8194)+NCHAR(8195)+NCHAR(8196)+NCHAR(8197)+NCHAR(8198)
            +NCHAR(8199)+NCHAR(8200)+NCHAR(8201)+NCHAR(8202)+NCHAR(8232)+NCHAR(8233)+NCHAR(8239)+NCHAR(8287)+NCHAR(12288);
        IF @Withdraw = 1
        BEGIN
            SET @Reason = TRIM(@Whitespace FROM @Reason);
            IF @Reason IS NULL OR DATALENGTH(@Reason) NOT BETWEEN 2 AND 1000
                THROW 51403, 'Withdrawal reason required.', 1;

            DECLARE @Now datetime2(3) = SYSUTCDATETIME();
            UPDATE dbo.Topic SET State = 'Withdrawn', WithdrawnBy = @UserId, WithdrawnAt = @Now, WithdrawReason = @Reason
            WHERE Id = @TopicId;
            UPDATE dbo.Application SET State = 'Invalidated', ClosedAt = @Now,
                CloseCode = 'TOPIC_WITHDRAWN', CloseReason = N'课题已撤回'
            WHERE TopicId = @TopicId AND State = 'Pending';
            UPDATE dbo.Invitation SET State = 'Cancelled', HandledAt = @Now
            WHERE TopicId = @TopicId AND State = 'Waiting';
            INSERT dbo.AuditLog (OperatorId, ActionCode, ObjectType, ObjectId)
            VALUES (@UserId, 'topic.withdraw', 'topic', @TopicId);
        END
        ELSE
        BEGIN
            SELECT @Title = TRIM(@Whitespace FROM @Title), @Summary = TRIM(@Whitespace FROM @Summary),
                   @Requirements = TRIM(@Whitespace FROM @Requirements);
            IF @Title IS NULL OR DATALENGTH(@Title) NOT BETWEEN 2 AND 240
                OR @Summary IS NULL OR DATALENGTH(@Summary) NOT BETWEEN 2 AND 4000
                OR @Requirements IS NULL OR DATALENGTH(@Requirements) NOT BETWEEN 2 AND 2000
                OR @Quota IS NULL OR @Quota <= 0 THROW 51403, 'Invalid topic fields.', 1;
            IF ISNULL(ISJSON(@MajorIds, ARRAY), 0) <> 1 THROW 51402, 'Invalid majors.', 1;
            DECLARE @Picked table (Id bigint);
            INSERT @Picked SELECT DISTINCT CASE WHEN [type] = 2 THEN TRY_CONVERT(bigint, [value]) END FROM OPENJSON(@MajorIds);
            IF NOT EXISTS (SELECT 1 FROM @Picked)
                OR EXISTS (SELECT 1 FROM @Picked p WHERE NOT EXISTS (SELECT 1 FROM dbo.Major WHERE Id = p.Id))
                THROW 51402, 'Unknown or missing major.', 1;

            UPDATE dbo.Topic SET Title = @Title, Summary = @Summary, Requirements = @Requirements, Quota = @Quota
            WHERE Id = @TopicId;
            DELETE dbo.TopicMajor WHERE TopicId = @TopicId;
            INSERT dbo.TopicMajor(TopicId, MajorId) SELECT @TopicId, Id FROM @Picked;
            INSERT dbo.AuditLog (OperatorId, ActionCode, ObjectType, ObjectId)
            VALUES (@UserId, 'topic.edit', 'topic', @TopicId);
        END;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
IF @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL OR @AppLogin IN (N'dbo', N'guest', N'public')
    THROW 51404, 'Use the dedicated application user from #03.', 1;
DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.TopicEditOptions TO ' + @UserName
    + N'; GRANT EXECUTE ON OBJECT::dbo.ChangeTopic TO ' + @UserName + N';');
