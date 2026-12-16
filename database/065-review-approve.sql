-- After 060. Deploy both GO batches in one transaction, binding @AppLogin only in the last batch.
CREATE OR ALTER PROCEDURE dbo.ReviewApprove
    @UserId bigint, @SessionVersion int, @TopicId bigint, @ApplicationId bigint, @Version varbinary(8)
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

        DECLARE @StudentId bigint, @Quota int, @Start datetime2(7), @End datetime2(7), @Ready bit;
        SELECT @StudentId = StudentId, @Quota = Quota, @Start = ReviewStart, @End = ReviewEnd,
               @Ready = IIF(TopicState = 'Published' AND State = 'Pending' AND RV = @Version, 1, 0)
        FROM dbo.ReviewTarget(@UserId, @SessionVersion, @TopicId, @ApplicationId, 'review.approve');
        IF @StudentId IS NULL THROW 51600, 'Review access denied.', 1;
        IF @Ready = 0 THROW 51601, 'Application changed.', 1;
        DECLARE @Now datetime2(7) = SYSUTCDATETIME();
        IF @Now < @Start OR @Now >= @End THROW 51602, 'Review window closed.', 1;
        IF EXISTS (SELECT 1 FROM dbo.Application WHERE StudentId = @StudentId AND ApprovedAt IS NOT NULL)
            THROW 51504, 'Student already admitted.', 1;
        IF @Quota <= 0 OR EXISTS (SELECT 1 FROM dbo.TopicCounts WHERE TopicId = @TopicId AND Approved >= @Quota)
            THROW 51507, 'Topic full.', 1;

        UPDATE dbo.Application
        SET State = 'Approved', ReviewedBy = @UserId, ReviewedAt = @Now, ApprovedAt = @Now
        WHERE Id = @ApplicationId AND TopicId = @TopicId AND State = 'Pending' AND RV = @Version;
        IF @@ROWCOUNT <> 1 THROW 51601, 'Application changed.', 1;

        -- The target is no longer pending. Close every remaining choice across all batches.
        UPDATE dbo.Application
        SET State = 'Invalidated', ClosedAt = @Now, CloseCode = 'OTHER_ACCEPTED',
            CloseReason = N'已被其他课题录取', TriggerId = @ApplicationId
        WHERE StudentId = @StudentId AND State = 'Pending';
        INSERT dbo.AuditLog (OperatorId, ActionCode, ObjectType, ObjectId)
        VALUES (@UserId, 'review.approve', 'application', @ApplicationId);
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
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.ReviewApprove TO ' + @UserName + N';');
