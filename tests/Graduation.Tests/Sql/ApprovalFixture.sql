-- Once after 065, deployer only. @FixtureHashes = JSON array of 12 independent Identity hashes.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 51610, 'Test database only.', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear IN (2215,2315,2415))
        THROW 51611, 'Reserved years already exist.', 1;
    IF (SELECT COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2) FROM OPENJSON(@FixtureHashes)) <> 12
        OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) j JOIN dbo.Account a
                   ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = j.value)
        THROW 51612, 'Use independent hashes.', 1;

    DECLARE @People TABLE (N int PRIMARY KEY, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS, Id bigint);
    INSERT @People(N,Login) SELECT CONVERT(int,[key]),CONCAT('fixture15-', [key]) FROM OPENJSON(@FixtureHashes);
    INSERT dbo.Account(Login,DisplayName,PasswordHash,MustChangePassword)
        SELECT p.Login,CONCAT(IIF(p.N < 3,N'录取教师',N'录取学生'),p.N),j.value,0
        FROM @People p JOIN OPENJSON(@FixtureHashes) j ON p.N = CONVERT(int,j.[key]);
    UPDATE p SET Id = a.Id FROM @People p JOIN dbo.Account a ON a.Login = p.Login;
    INSERT dbo.Major(Name) VALUES(N'录取验收专业');
    DECLARE @Major bigint = SCOPE_IDENTITY();
    INSERT dbo.Student(UserId,StudentNo,MajorId) SELECT Id,Login,@Major FROM @People WHERE N >= 3;
    INSERT dbo.Teacher(UserId,EmployeeNo) SELECT Id,Login FROM @People WHERE N < 3;
    INSERT dbo.Role(Name) VALUES (N'录取教师验收'),(N'录取学生验收');
    INSERT dbo.RolePermission(RoleId,PermissionCode)
        SELECT r.Id,p.Code FROM dbo.Role r JOIN dbo.Permission p ON
        (r.Name = N'录取教师验收' AND p.Code IN ('topic.participating','roster.read','review.reject','review.approve'))
        OR (r.Name = N'录取学生验收' AND p.Code IN ('topic.catalog','application.mine','application.submit'));
    INSERT dbo.UserRole(UserId,RoleId)
        SELECT p.Id,r.Id FROM @People p JOIN dbo.Role r ON r.Name = IIF(p.N < 3,N'录取教师验收',N'录取学生验收');

    INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
        VALUES (2215,'20200101','20990101','20200101','20990101',1,10),
               (2315,'20200101','20990101','20200101','20990101',1,10),
               (2415,'20200101','20200201','20200201','20200301',0,10);
    DECLARE @Topics TABLE (Id bigint, Title nvarchar(120));
    INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
        OUTPUT inserted.Id, inserted.Title INTO @Topics
        SELECT b.Id,p.Id,N'录取验收'+v.Label,N'简介',N'要求',1,'Published','20200101'
        FROM (VALUES (2215,0,N'甲'),(2315,2,N'乙'),(2215,2,N'丙'),(2415,0,N'过期'),
              (2215,0,N'回滚'),(2315,0,N'时差'),(2215,0,N'曾通过'),(2315,0,N'退出'),
              (2215,0,N'双审甲'),(2315,2,N'双审乙'),(2215,0,N'抢位'),(2215,0,N'浏览器'),
              (2315,2,N'浏览器乙'),(2215,0,N'撤回'),(2215,0,N'拒绝')) v(Y,N,Label)
        JOIN dbo.Batch b ON b.SchoolYear=v.Y JOIN @People p ON p.N=v.N;
    INSERT dbo.TopicMajor(TopicId,MajorId) SELECT Id,@Major FROM @Topics;
    DECLARE @Lead bigint = (SELECT Id FROM @People WHERE N=0);
    INSERT dbo.Invitation(TopicId,InviterId,InviteeId,State,SentAt,HandledAt)
        SELECT t.Id,@Lead,p.Id,'Accepted','20200101','20200102'
        FROM @Topics t CROSS JOIN @People p WHERE p.N=1 AND t.Title IN (N'录取验收甲',N'录取验收抢位',N'录取验收浏览器');
    -- Student 6's second submission forces CK_App_Close to fail during invalidation, after approval.
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
        SELECT t.Id,p.Id,CONCAT(v.Label,N'陈述',p.N),'Pending',IIF(v.Label=N'时差','20980101','20200102')
        FROM (VALUES (N'甲',3),(N'甲',4),(N'乙',3),(N'丙',3),(N'过期',4),(N'回滚',6),(N'时差',6),
              (N'曾通过',7),(N'双审甲',8),(N'双审乙',8),(N'抢位',9),(N'抢位',10),(N'浏览器',11),(N'浏览器乙',11)) v(Label,N)
        JOIN @Topics t ON t.Title=N'录取验收'+v.Label JOIN @People p ON p.N=v.N;
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt,ExitedBy,ExitedAt,ExitReason)
        SELECT t.Id,p.Id,N'历史','Exited','20200102',@Lead,'20200103','20200103',@Lead,'20200104',N'线下退出'
        FROM @Topics t CROSS JOIN @People p WHERE t.Title=N'录取验收退出' AND p.N=7;
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,WithdrawnAt)
        SELECT t.Id,p.Id,N'历史','Withdrawn','20200102','20200103'
        FROM @Topics t CROSS JOIN @People p WHERE t.Title=N'录取验收撤回' AND p.N=3;
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt)
        SELECT t.Id,p.Id,N'历史','Rejected','20200102',@Lead,'20200103'
        FROM @Topics t CROSS JOIN @People p WHERE t.Title=N'录取验收拒绝' AND p.N=3;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
