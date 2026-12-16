-- Deployer only, once after 098. @FixtureHashes is a JSON array of nine independent Identity hashes.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 51820, 'Test database only.', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear = 2242)
        THROW 51821, 'Reserved year already exists.', 1;
    IF ISNULL(ISJSON(@FixtureHashes, ARRAY), 0) <> 1
        OR (SELECT COUNT(*) FROM OPENJSON(@FixtureHashes)) <> 9
        OR (SELECT COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2) FROM OPENJSON(@FixtureHashes)) <> 9
        OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) j JOIN dbo.Account a
                   ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = j.value)
        THROW 51822, 'Use nine fresh, independent hashes.', 1;

    DECLARE @People TABLE (N int PRIMARY KEY, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS, Id bigint);
    INSERT @People(N,Login) SELECT CONVERT(int,[key]),CONCAT('fixture42-',[key]) FROM OPENJSON(@FixtureHashes);
    INSERT dbo.Account(Login,DisplayName,PasswordHash,MustChangePassword)
        SELECT p.Login,CONCAT(IIF(p.N < 3,N'关闭教师',N'关闭学生'),p.N),j.value,0
        FROM @People p JOIN OPENJSON(@FixtureHashes) j ON p.N = CONVERT(int,j.[key]);
    IF @@ROWCOUNT <> 9 THROW 51823, 'Missing fixture identity.', 1;
    UPDATE p SET Id = a.Id FROM @People p JOIN dbo.Account a ON a.Login = p.Login;

    INSERT dbo.Major(Name) VALUES(N'关闭验收专业');
    DECLARE @Major bigint = SCOPE_IDENTITY();
    INSERT dbo.Student(UserId,StudentNo,MajorId) SELECT Id,Login,@Major FROM @People WHERE N >= 3;
    INSERT dbo.Teacher(UserId,EmployeeNo) SELECT Id,Login FROM @People WHERE N < 3;
    INSERT dbo.Role(Name) VALUES (N'关闭验收教师'),(N'关闭验收学生');
    INSERT dbo.RolePermission(RoleId,PermissionCode)
        SELECT r.Id,p.Code FROM dbo.Role r JOIN dbo.Permission p ON
        (r.Name = N'关闭验收教师' AND p.Code IN ('topic.publish','topic.participating','topic.edit','topic.withdraw',
            'invite.send','invite.respond','roster.read','review.approve','review.reject','exit.record'))
        OR (r.Name = N'关闭验收学生' AND p.Code IN ('topic.catalog','application.mine','application.submit','application.withdraw'));
    INSERT dbo.UserRole(UserId,RoleId)
        SELECT p.Id,r.Id FROM @People p JOIN dbo.Role r ON r.Name = IIF(p.N < 3,N'关闭验收教师',N'关闭验收学生');

    INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
        VALUES (2242,'20200101','20990101','20200101','20990101',1,5);
    DECLARE @Batch bigint = SCOPE_IDENTITY(),
            @Lead bigint = (SELECT Id FROM @People WHERE N = 0),
            @Joint bigint = (SELECT Id FROM @People WHERE N = 1);
    DECLARE @Topics TABLE (N int PRIMARY KEY, Title nvarchar(120) COLLATE DATABASE_DEFAULT, Id bigint);
    INSERT @Topics(N,Title) VALUES (1,N'关闭验收本题'),(2,N'关闭验收其他题'),(3,N'关闭验收已撤回');
    INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt,WithdrawnAt,WithdrawnBy,WithdrawReason)
        SELECT @Batch,@Lead,f.Title,N'关闭验收简介',N'关闭验收要求',IIF(f.N = 3,1,2),
               IIF(f.N = 3,'Withdrawn','Published'),'20200101',
               IIF(f.N = 3,'20200301',NULL),IIF(f.N = 3,@Lead,NULL),IIF(f.N = 3,N'历史撤题',NULL)
        FROM @Topics f;
    UPDATE f SET Id = t.Id FROM @Topics f JOIN dbo.Topic t ON t.Title = f.Title
        WHERE t.BatchId = @Batch;
    INSERT dbo.TopicMajor(TopicId,MajorId) SELECT Id,@Major FROM @Topics;
    INSERT dbo.Invitation(TopicId,InviterId,InviteeId,State,SentAt,HandledAt)
        SELECT Id,@Lead,@Joint,'Accepted','20200102','20200103' FROM @Topics WHERE N = 1;

    DECLARE @A bigint = (SELECT Id FROM @Topics WHERE N = 1);
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
        SELECT @A,p.Id,N'关闭验收待审'+CONVERT(nvarchar(10),p.N),'Pending','20200201'
        FROM @People p WHERE p.N IN (3,6);
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt)
        SELECT @A,p.Id,N'关闭验收已通过','Approved','20200201',@Lead,'20200202','20200202'
        FROM @People p WHERE p.N = 4;
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,RejectReason)
        SELECT @A,p.Id,N'关闭验收不通过','Rejected','20200201',@Lead,'20200202',N'方向不符'
        FROM @People p WHERE p.N = 5;
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,WithdrawnAt)
        SELECT @A,p.Id,N'关闭验收已撤回','Withdrawn','20200201','20200202'
        FROM @People p WHERE p.N = 7;
    COMMIT TRANSACTION;
    PRINT N'PASS #42 fixture ready.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
