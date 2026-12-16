-- TEST only. Run these batches separately, on deployer identity, with no ambient transaction.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'Graduation_Test' OR @@TRANCOUNT <> 0 OR USER_ID(@AppLogin) IS NULL
    OR @AppLogin IN (N'dbo',N'guest',N'public')
    THROW 52800, 'Dedicated TEST and restricted user required.', 1;

DECLARE @Batch bigint, @BatchRv binary(8), @Lead bigint, @Session int, @Student bigint, @Major bigint,
        @ExpiredTopic bigint, @ExpiredApp bigint, @ExpiredRv binary(8), @ClosedCode int = 0,
        @OldTopic bigint, @OldApp bigint, @OldRv binary(8), @NonPendingCode int = 0;
SELECT @Batch=Id,@BatchRv=RV FROM dbo.Batch WHERE SchoolYear=8535;
SELECT @Lead=Id,@Session=SessionVersion FROM dbo.Account WHERE Login=N'A28-race-0';
SELECT @Student=Id FROM dbo.Account WHERE Login=N'A28-race-4';
SELECT @Major=Id FROM dbo.Major WHERE Name=N'竞态28验收专业';
SELECT @OldTopic=t.Id,@OldApp=a.Id,@OldRv=a.RV FROM dbo.Topic t JOIN dbo.Application a ON a.TopicId=t.Id
WHERE t.BatchId=@Batch AND t.Title=N'R28-0-F' AND a.State='Exited';
IF @Batch IS NULL OR @Major IS NULL OR @Lead IS NULL OR @Student IS NULL OR @OldApp IS NULL
    OR EXISTS (SELECT 1 FROM dbo.Topic WHERE BatchId=@Batch AND Title=N'R28-V15')
    OR EXISTS (SELECT 1 FROM dbo.Application WHERE StudentId=@Student AND ApprovedAt IS NOT NULL)
    THROW 52801, 'V15 isolated fixture or terminal row unavailable.', 1;

BEGIN TRANSACTION;
UPDATE dbo.Batch SET ReviewEnd=DATEADD(second,1,ReviewStart) WHERE Id=@Batch AND RV=@BatchRv;
IF @@ROWCOUNT <> 1 THROW 52802, 'V15 review window changed.', 1;
INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
VALUES (@Batch,@Lead,N'R28-V15',N'简介',N'要求',1,'Published','20200101');
SET @ExpiredTopic=SCOPE_IDENTITY();
INSERT dbo.TopicMajor(TopicId,MajorId) VALUES (@ExpiredTopic,@Major);
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
VALUES (@ExpiredTopic,@Student,N'审核窗口测试','Pending','20200102');
SET @ExpiredApp=SCOPE_IDENTITY();
SELECT @ExpiredRv=RV FROM dbo.Application WHERE Id=@ExpiredApp;
EXECUTE AS USER=@AppLogin;
BEGIN TRY
    EXEC dbo.ReviewApprove @Lead,@Session,@ExpiredTopic,@ExpiredApp,@ExpiredRv;
END TRY
BEGIN CATCH
    SET @ClosedCode=ERROR_NUMBER();
END CATCH;
REVERT;
IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;

BEGIN TRANSACTION;
EXECUTE AS USER=@AppLogin;
BEGIN TRY
    EXEC dbo.ReviewApprove @Lead,@Session,@OldTopic,@OldApp,@OldRv;
END TRY
BEGIN CATCH
    SET @NonPendingCode=ERROR_NUMBER();
END CATCH;
REVERT;
IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;

IF @ClosedCode <> 51602 OR @NonPendingCode <> 51601
    OR NOT EXISTS (SELECT 1 FROM dbo.Batch WHERE Id=@Batch AND RV=@BatchRv)
    OR EXISTS (SELECT 1 FROM dbo.Topic WHERE Id=@ExpiredTopic)
    OR NOT EXISTS (SELECT 1 FROM dbo.Application WHERE Id=@OldApp AND RV=@OldRv AND State='Exited')
    THROW 52803, 'V15 rule or rollback failed.', 1;
SELECT @ClosedCode AS closedReviewCode, @NonPendingCode AS nonPendingCode,
       CAST(1 AS bit) AS batchVersionUnchanged, CAST(1 AS bit) AS probeRolledBack,
       CAST(1 AS bit) AS exitedVersionUnchanged, @OldTopic AS exitedTopic, @OldApp AS exitedApplication
FOR JSON PATH, WITHOUT_ARRAY_WRAPPER;
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'Graduation_Test' OR @@TRANCOUNT <> 0
    THROW 52800, 'Dedicated TEST and no ambient transaction required.', 1;
BEGIN TRANSACTION;
DECLARE @LockResult int;
EXEC @LockResult=sys.sp_getapplock @Resource='Graduation.Write.v1',@LockMode='Exclusive',
    @LockOwner='Transaction',@DbPrincipal='public',@LockTimeout=3000;
IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
DECLARE @People TABLE (N int PRIMARY KEY, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS,
    Hash nvarchar(512) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE);
INSERT @People(N,Login,Hash)
SELECT CONVERT(int,[key]),CONCAT(N'A28-race-',513+CONVERT(int,[key])),value FROM OPENJSON(@FixtureHashes);
IF @@ROWCOUNT <> 2 OR EXISTS (SELECT 1 FROM @People WHERE N NOT BETWEEN 0 AND 1)
    OR EXISTS (SELECT 1 FROM @People p JOIN dbo.Account a ON a.Login=p.Login
        OR a.PasswordHash COLLATE Latin1_General_100_BIN2=p.Hash)
    THROW 52804, 'Two unused V20 accounts and independent hashes required.', 1;
DECLARE @B bigint=(SELECT Id FROM dbo.Batch WHERE SchoolYear=8534),
    @M bigint=(SELECT Id FROM dbo.Major WHERE Name=N'竞态28验收专业'),
    @L bigint=(SELECT Id FROM dbo.Account WHERE Login=N'A28-race-0'),
    @J bigint=(SELECT Id FROM dbo.Account WHERE Login=N'A28-race-1');
IF @B IS NULL OR @M IS NULL OR @L IS NULL OR @J IS NULL
    OR EXISTS (SELECT 1 FROM dbo.Topic WHERE BatchId=@B AND Title=N'R28-V20')
    THROW 52805, 'V20 launch data unavailable or group consumed.', 1;
INSERT dbo.Account(Login,DisplayName,PasswordHash,MustChangePassword)
SELECT Login,Login,Hash,0 FROM @People;
INSERT dbo.Student(UserId,StudentNo,MajorId)
SELECT a.Id,p.Login,@M FROM @People p JOIN dbo.Account a ON a.Login=p.Login;
INSERT dbo.UserRole(UserId,RoleId)
SELECT a.Id,r.Id FROM @People p JOIN dbo.Account a ON a.Login=p.Login
JOIN dbo.Role r ON r.Name=N'学生';
IF @@ROWCOUNT<>2 THROW 52806, 'Missing student role.', 1;
INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
VALUES (@B,@L,N'R28-V20',N'简介',N'要求',1,'Published','20200101');
DECLARE @T bigint=SCOPE_IDENTITY();
INSERT dbo.TopicMajor(TopicId,MajorId) VALUES (@T,@M);
INSERT dbo.Invitation(TopicId,InviterId,InviteeId,State,SentAt,HandledAt)
VALUES (@T,@L,@J,'Accepted','20200101','20200102');
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
SELECT @T,a.Id,N'联指续验','Pending','20200102' FROM @People p JOIN dbo.Account a ON a.Login=p.Login;
COMMIT TRANSACTION;
SELECT @T AS topic, @L AS lead, @J AS joint, CAST(2 AS int) AS pending FOR JSON PATH, WITHOUT_ARRAY_WRAPPER;
