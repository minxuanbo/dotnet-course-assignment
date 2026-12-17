-- Run with sqlcmd -b -I as deployer on Graduation_Test after --ready-test-accounts.
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ARITHABORT ON;
-- MyResult reads under snapshot isolation and joins this outer transaction.
SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
IF DB_NAME() <> N'Graduation_Test' OR @@TRANCOUNT <> 0
    THROW 52910, 'Use an isolated Graduation_Test session.', 1;

BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @Teacher bigint, @Admin bigint, @TS int, @ASession int, @Student bigint,
            @Batch bigint, @Next bigint, @Now datetime2(7) = SYSUTCDATETIME(),
            @A bigint, @B bigint, @C bigint, @D bigint, @RV binary(8), @Conflicts int;
    SELECT @Teacher=Id, @TS=SessionVersion FROM dbo.Account WHERE Login='T01';
    SELECT @Admin=Id, @ASession=SessionVersion FROM dbo.Account WHERE Login='admin';
    INSERT dbo.Account(Login, DisplayName, PasswordHash, MustChangePassword)
        VALUES ('wish-test-student',N'志愿回归测试',CONVERT(varchar(128),CRYPT_GEN_RANDOM(64),2),0);
    SET @Student=SCOPE_IDENTITY();
    INSERT dbo.Student(UserId, StudentNo, MajorId)
        SELECT TOP(1) @Student,'wish-test-student',Id FROM dbo.Major ORDER BY Id;
    INSERT dbo.UserRole(UserId,RoleId) SELECT @Student,Id FROM dbo.Role WHERE Name=N'学生';
    INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
        VALUES (8711, DATEADD(day,-1,@Now), DATEADD(day,1,@Now), DATEADD(day,1,@Now), DATEADD(day,2,@Now),1,3);
    SET @Batch=SCOPE_IDENTITY();
    INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
        VALUES (8712, DATEADD(day,-1,@Now), DATEADD(day,1,@Now), DATEADD(day,1,@Now), DATEADD(day,2,@Now),1,1);
    SET @Next=SCOPE_IDENTITY();
    INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
        SELECT batch,@Teacher,title,N'简介',N'要求',1,'Published',@Now
        FROM (VALUES (@Batch,'A'),(@Batch,'B'),(@Batch,'C'),(@Next,'D')) t(batch,title);
    INSERT dbo.TopicMajor(TopicId,MajorId)
        SELECT t.Id,s.MajorId FROM dbo.Topic t CROSS JOIN dbo.Student s
        WHERE t.BatchId IN (@Batch,@Next) AND s.UserId=@Student;
    SELECT @A=Id FROM dbo.Topic WHERE BatchId=@Batch AND Title='A';
    SELECT @B=Id FROM dbo.Topic WHERE BatchId=@Batch AND Title='B';
    SELECT @C=Id FROM dbo.Topic WHERE BatchId=@Batch AND Title='C';
    SELECT @D=Id FROM dbo.Topic WHERE BatchId=@Next;
    EXEC dbo.SubmitApplication @Student,1,@A,N'第一志愿';
    EXEC dbo.SubmitApplication @Student,1,@B,N'第二志愿';
    EXEC dbo.SubmitApplication @Student,1,@C,N'第三志愿';
    EXEC dbo.BatchCountPendingConflicts @Batch,3,@Conflicts OUTPUT;
    IF @Conflicts <> 0 THROW 52911, 'Three choices must fit at limit three.', 1;
    EXEC dbo.BatchCountPendingConflicts @Batch,2,@Conflicts OUTPUT;
    IF @Conflicts <> 1 THROW 52912, 'Lowering below three must be refused.', 1;

    UPDATE dbo.Batch SET RegEnd=@Now,ReviewStart=@Now WHERE Id=@Batch;
    DECLARE @First bigint, @Second bigint;
    SELECT @First=Id,@RV=RV FROM dbo.Application WHERE StudentId=@Student AND TopicId=@A;
    EXEC dbo.ReviewApprove @Teacher,@TS,@A,@First,@RV;
    IF (SELECT COUNT(*) FROM dbo.Application WHERE TriggerId=@First AND CloseCode='OTHER_ACCEPTED') <> 2
        THROW 52913, 'The other two applications must be linked.', 1;
    EXEC dbo.BatchCountPendingConflicts @Batch,1,@Conflicts OUTPUT;
    IF @Conflicts <> 1 THROW 52914, 'A lower limit must protect recoverable applications.', 1;
    -- The third topic is withdrawn while its application is inactive.
    UPDATE dbo.Topic SET State='Withdrawn',WithdrawnAt=SYSUTCDATETIME(),WithdrawnBy=@Teacher,WithdrawReason=N'撤题'
        WHERE Id=@C;
    SELECT @RV=RV FROM dbo.Application WHERE Id=@First;
    EXEC dbo.RecordExit @Teacher,@TS,@A,@First,@RV,1,N'已沟通';
    IF NOT EXISTS (SELECT 1 FROM dbo.Application WHERE StudentId=@Student AND TopicId=@B
                   AND State='Pending' AND CloseCode IS NULL AND TriggerId IS NULL AND ClosedAt IS NULL)
       OR EXISTS (SELECT 1 FROM dbo.Application WHERE TopicId=@C AND State='Pending')
        THROW 52915, 'Restore only eligible applications.', 1;
    EXEC dbo.SubmitApplication @Student,1,@D,N'上限为一的跨批次报名';
    SELECT @Second=Id,@RV=RV FROM dbo.Application WHERE StudentId=@Student AND TopicId=@B;
    EXEC dbo.ReviewApprove @Teacher,@TS,@B,@Second,@RV;
    IF (SELECT COUNT(*) FROM dbo.Application WHERE StudentId=@Student AND ApprovedAt IS NOT NULL) <> 2
       OR (SELECT COUNT(*) FROM dbo.Application WHERE StudentId=@Student AND State='Approved') <> 1
        THROW 52916, 'Keep history but only one active approval.', 1;
    DECLARE @Result TABLE(State varchar(16),Title nvarchar(120),LeadName nvarchar(80),Joint nvarchar(max));
    INSERT @Result EXEC dbo.MyResult @Student,1;
    IF (SELECT COUNT(*) FROM @Result) <> 1 OR NOT EXISTS (SELECT 1 FROM @Result WHERE State='Approved' AND Title='B')
        THROW 52917, 'The current assignment must take precedence.', 1;
    SELECT @RV=RV FROM dbo.Application WHERE Id=@Second;
    EXEC dbo.CorrectAdmission @Admin,@ASession,@Second,@RV,1,N'更正测试';
    IF NOT EXISTS (SELECT 1 FROM dbo.Application WHERE StudentId=@Student AND TopicId=@D AND State='Pending')
       OR NOT EXISTS (SELECT 1 FROM dbo.Application WHERE Id=@First AND State='Exited' AND ExitReason=N'已沟通')
        THROW 52918, 'Correction must restore D while preserving exit history.', 1;
    ROLLBACK TRANSACTION;
    PRINT 'PASS limits 1/3, exit, selective restoration, readmission, current result, correction (rolled back)';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
