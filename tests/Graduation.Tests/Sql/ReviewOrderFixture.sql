-- #37. One TEST-only batch, no ambient transaction. No fixture rows persist.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'Graduation_Test' OR @@TRANCOUNT <> 0
    THROW 53700, 'Dedicated TEST without an ambient transaction required.', 1;

DECLARE @Admin bigint, @Session int, @Year smallint = 9998, @Id bigint, @RV binary(8);
SELECT @Admin = Id, @Session = SessionVersion FROM dbo.Account
WHERE Login = N'admin' AND Enabled = 1 AND MustChangePassword = 0;
IF @Admin IS NULL OR EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear = @Year)
    THROW 53701, 'Ready admin and unused year 9998 required.', 1;

BEGIN TRY
    BEGIN TRANSACTION;
    EXEC dbo.BatchSave @Admin, @Session, @SchoolYear = @Year, @WishLimit = 3,
        @RegStart = '20300601', @RegEnd = '20300602', @ReviewStart = '20300601',
        @ReviewEnd = '20300603', @RequireSequentialWindows = 1;
    THROW 53702, 'Early review must fail even on direct create.', 1;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51206 THROW;
END CATCH;

SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
BEGIN TRANSACTION;
-- Default remains permissive. Even a filtered, empty page must report the newest conflict.
EXEC dbo.BatchSave @Admin, @Session, @SchoolYear = @Year, @WishLimit = 3,
    @RegStart = '20300601', @RegEnd = '20300602', @ReviewStart = '20300601', @ReviewEnd = '20300603';
SELECT @Id = Id, @RV = RV FROM dbo.Batch WHERE SchoolYear = @Year;
DECLARE @ConflictYear smallint;
EXEC dbo.BatchRead @Admin, @Session, @SchoolYear = 0, @RequireSequentialWindows = 1,
    @ConflictYear = @ConflictYear OUTPUT;
IF ISNULL(@ConflictYear, 0) <> @Year OR NOT EXISTS
    (SELECT 1 FROM dbo.Batch WHERE Id = @Id AND RV = @RV AND ReviewStart = '20300601')
    THROW 53703, 'Historical conflict missing or changed.', 1;
EXEC dbo.BatchSave @Admin, @Session, @Id, @RV, @Year, '20300601', '20300602', '20300602',
    '20300604', 3, @RequireSequentialWindows = 1;
SELECT @RV = RV FROM dbo.Batch WHERE Id = @Id AND ReviewStart = RegEnd;
EXEC dbo.BatchSave @Admin, @Session, @Id, @RV, @Year, '20300601', '20300602', '20300603',
    '20300604', 3, @RequireSequentialWindows = 1;
IF NOT EXISTS (SELECT 1 FROM dbo.Batch WHERE Id = @Id AND ReviewStart = '20300603')
    THROW 53704, 'A gap must be accepted.', 1;
ROLLBACK TRANSACTION;

DECLARE @Start datetime2(7) = '20300601', @Switch datetime2(7) = '20300602', @End datetime2(7) = '20300603';
IF EXISTS (
    SELECT 1 FROM (VALUES
        (DATEADD(nanosecond,-100,@Start), 1,1), (@Start,2,1),
        (DATEADD(nanosecond,-100,@Switch),2,1), (@Switch,3,2),
        (DATEADD(nanosecond,-100,@End),3,2), (@End,3,3)
    ) e(Instant, Registration, Review)
    CROSS APPLY dbo.BatchWindowState(e.Instant,1,@Start,@Switch,@Switch,@End) w
    WHERE w.RegistrationState <> e.Registration OR w.ReviewState <> e.Review
) OR EXISTS (
    SELECT 1 FROM dbo.BatchWindowState(@Start,0,@Start,@Switch,@Switch,@End)
    WHERE RegistrationState <> 0
) OR EXISTS (
    SELECT 1 FROM dbo.BatchWindowState(@Switch,1,@Start,@Switch,DATEADD(minute,1,@Switch),@End)
    WHERE RegistrationState <> 3 OR ReviewState <> 1
) THROW 53705, 'Half-open windows, gap or manual switch failed.', 1;

SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
DECLARE @Student bigint, @StudentSession int, @Lead bigint, @LeadSession int,
        @Topic bigint, @Application bigint, @Second bigint;
SELECT @Student = Id, @StudentSession = SessionVersion FROM dbo.Account WHERE Login = N'S01';
SELECT @Lead = Id, @LeadSession = SessionVersion FROM dbo.Account WHERE Login = N'T01';
BEGIN TRANSACTION;
EXEC dbo.BatchSave @Admin, @Session, @SchoolYear = @Year, @WishLimit = 3,
    @RegStart = '20000101', @RegEnd = '20000102', @ReviewStart = '20000102',
    @ReviewEnd = '99990101', @RequireSequentialWindows = 1;
SELECT @Id = Id FROM dbo.Batch WHERE SchoolYear = @Year;
INSERT dbo.Topic(BatchId, LeadId, Title, Summary, Requirements, Quota, State, PublishedAt)
VALUES (@Id,@Lead,N'T37-A',N'简介',N'要求',1,'Published','20000101'),
       (@Id,@Lead,N'T37-B',N'简介',N'要求',1,'Published','20000101');
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
SELECT Id,@Student,N'测试','Pending','20000101' FROM dbo.Topic WHERE BatchId = @Id;
SELECT @Topic = MIN(Id) FROM dbo.Topic WHERE BatchId = @Id;
SELECT @Application = Id, @RV = RV FROM dbo.Application WHERE TopicId = @Topic;
EXEC dbo.WithdrawApplication @Student,@StudentSession,@Application,@RV;
SELECT @Second = a.Id, @RV = a.RV, @Topic = a.TopicId FROM dbo.Application a
JOIN dbo.Topic t ON a.TopicId = t.Id WHERE t.BatchId = @Id AND a.State = 'Pending';
EXEC dbo.ReviewReject @Lead,@LeadSession,@Topic,@Second,@RV;
IF NOT EXISTS (SELECT 1 FROM dbo.Application WHERE Id = @Application AND State = 'Withdrawn')
    OR NOT EXISTS (SELECT 1 FROM dbo.Application WHERE Id = @Second AND State = 'Rejected')
    THROW 53706, 'Withdrawal and review after registration end failed.', 1;
ROLLBACK TRANSACTION;
PRINT N'PASS #37 批次校验、历史提示、无缝衔接、间隔、报名开关、截止后撤回和审核。';
