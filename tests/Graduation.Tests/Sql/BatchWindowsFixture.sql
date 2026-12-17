-- Run as deployer in Graduation_Test after 020 and before #10/#12 create Topic/Application.
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> N'Graduation_Test'
    THROW 51300, 'Run this fixture only in Graduation_Test.', 1;

DECLARE @Start datetime2(7) = '2030-06-01T00:00:00';
DECLARE @End datetime2(7) = '2030-06-01T01:00:00';
IF EXISTS
(
    SELECT 1
    FROM (VALUES (-1, 1), (0, 2), (3599, 2), (3600, 3)) AS e(Seconds, Expected)
    CROSS APPLY dbo.BatchWindowState(DATEADD(second, e.Seconds, @Start), 1, @Start, @End, @Start, @End) AS s
    WHERE s.RegistrationState <> e.Expected OR s.ReviewState <> e.Expected
)
    THROW 51301, 'Half-open interval boundary mismatch.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.BatchWindowState(@Start, 0, @Start, @End, @Start, @End)
    WHERE RegistrationState <> 0 OR ReviewState <> 2
)
    THROW 51302, 'The registration switch must not turn off review.', 1;

-- Invoke the public write procedure directly so MVC cannot mask a missing SQL check.
DECLARE @StudentId bigint, @StudentVersion int, @AdminId bigint, @StaleVersion int;
SELECT @StudentId = Id, @StudentVersion = SessionVersion FROM dbo.Account WHERE Login = N'S01' AND MustChangePassword = 0;
SELECT @AdminId = Id, @StaleVersion = SessionVersion - 1 FROM dbo.Account WHERE Login = N'admin' AND MustChangePassword = 0;
IF @StudentId IS NULL OR @AdminId IS NULL
    THROW 51307, 'Prepare the #03 ready test accounts first.', 1;

BEGIN TRY
    EXEC dbo.BatchSave @UserId = @StudentId, @SessionVersion = @StudentVersion;
    THROW 51308, 'A student must be rejected before validating a write.', 1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() <> 51200 THROW;
END CATCH;

BEGIN TRY
    EXEC dbo.BatchSave @UserId = @AdminId, @SessionVersion = @StaleVersion;
    THROW 51309, 'An administrator with an old session version must be rejected.', 1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() <> 51200 THROW;
END CATCH;

BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
    IF OBJECT_ID(N'dbo.Topic', N'U') IS NOT NULL OR OBJECT_ID(N'dbo.Application', N'U') IS NOT NULL
        THROW 51303, 'Topic or Application already exists. Recheck the guard through #12 fixtures.', 1;

    CREATE TABLE dbo.Topic (Id bigint PRIMARY KEY, BatchId bigint NOT NULL, State varchar(16) DEFAULT 'Published');
    CREATE TABLE dbo.Application (Id bigint IDENTITY, TriggerId bigint, CloseCode varchar(24), TopicId bigint NOT NULL, StudentId bigint NOT NULL, State varchar(16) NOT NULL);
    INSERT dbo.Topic (Id, BatchId) VALUES (1, 100), (2, 100), (3, 200);
    INSERT dbo.Application (TopicId, StudentId, State)
    VALUES (1, 10, 'Pending'), (2, 10, 'Pending'),
           (1, 11, 'Pending'), (2, 11, 'Pending'),
           (1, 12, 'Pending'), (2, 12, 'Rejected'), (3, 12, 'Pending'),
           (1, 13, 'Withdrawn');

    DECLARE @Affected int;
    EXEC dbo.BatchCountPendingConflicts 100, 3, @Affected OUTPUT;
    IF @Affected <> 0 THROW 51304, 'Two pending are permitted at L=3.', 1;
    EXEC dbo.BatchCountPendingConflicts 100, 2, @Affected OUTPUT;
    IF @Affected <> 0 THROW 51305, 'Two pending fit the configured limit of 2.', 1;
    EXEC dbo.BatchCountPendingConflicts 100, 1, @Affected OUTPUT;
    IF @Affected <> 2 THROW 51306, 'Only two students exceed the limit of 1.', 1;
    ROLLBACK TRANSACTION;
    PRINT N'PASS 两组区间边界、开关隔离、锁内权限和会话版本、降低 L 的受影响人数；fixture 已回滚。';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
