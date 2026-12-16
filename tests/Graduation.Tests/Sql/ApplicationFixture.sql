-- Deployer only, once after 050. @FixtureHashes contains five fresh Identity hashes in a JSON array.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 51520, 'Test database only.', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear IN (2312,2313))
        THROW 51521, 'Reserved years already exist.', 1;
    IF (SELECT COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2) FROM OPENJSON(@FixtureHashes)) <> 5
       OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) j JOIN dbo.Account a
                  ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = j.value)
        THROW 51522, 'Supply five independent hashes.', 1;

    DECLARE @People TABLE (N int PRIMARY KEY, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS,
                           Name nvarchar(40), UserId bigint);
    INSERT @People(N,Login,Name) VALUES (0,'fixture12-admin',N'报名批次管理员'),(1,'fixture12-lead',N'报名指导'),
        (2,'fixture12-student',N'报名学生'),(3,'fixture12-approved',N'录取学生'),(4,'fixture12-exited',N'退出学生');
    INSERT dbo.Account (Login,DisplayName,PasswordHash,MustChangePassword)
        SELECT p.Login,p.Name,j.value,0 FROM @People p JOIN OPENJSON(@FixtureHashes) j ON p.N = CONVERT(int,j.[key]);
    IF @@ROWCOUNT <> 5 THROW 51523, 'Missing fixture identity.', 1;
    UPDATE p SET UserId = a.Id FROM @People p JOIN dbo.Account a ON a.Login = p.Login;
    INSERT dbo.Major (Name) VALUES (N'报名专业甲'),(N'报名专业乙');
    INSERT dbo.Student (UserId,StudentNo,MajorId)
        SELECT UserId,Login,(SELECT Id FROM dbo.Major WHERE Name = N'报名专业甲') FROM @People WHERE N >= 2;
    INSERT dbo.Teacher (UserId,EmployeeNo) SELECT UserId,Login FROM @People WHERE N = 1;
    INSERT dbo.Role (Name) VALUES (N'报名批次验收'),(N'报名发布验收'),(N'报名学生验收');
    INSERT dbo.RolePermission (RoleId,PermissionCode)
        SELECT r.Id,p.Code FROM dbo.Role r JOIN dbo.Permission p ON
            (r.Name = N'报名批次验收' AND p.Code = 'batch.manage')
            OR (r.Name = N'报名发布验收' AND p.Code = 'topic.publish')
            OR (r.Name = N'报名学生验收' AND p.Code IN ('topic.catalog','application.submit','application.mine'));
    INSERT dbo.UserRole (UserId,RoleId)
        SELECT p.UserId,r.Id FROM @People p JOIN dbo.Role r ON
            r.Name = CASE p.N WHEN 0 THEN N'报名批次验收' WHEN 1 THEN N'报名发布验收' ELSE N'报名学生验收' END;

    INSERT dbo.Batch (SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
        VALUES (2312,'20200101','20990101','20200101','20990201',1,3),
               (2313,'20200101','20200501','20200501','20200601',1,3);
    DECLARE @Lead bigint = (SELECT UserId FROM @People WHERE N = 1),
            @Student bigint = (SELECT UserId FROM @People WHERE N = 2);
    DECLARE @Topics TABLE (N int PRIMARY KEY, Title nvarchar(120) COLLATE DATABASE_DEFAULT, Id bigint);
    INSERT @Topics(N,Title) VALUES (1,N'报名主动撤回'),(2,N'报名原题撤销'),(3,N'报名历史待审'),(4,N'报名满额'),
        (5,N'报名已有退出'),(6,N'报名截止'),(7,N'报名拒绝甲'),(8,N'报名拒绝乙'),(9,N'报名拒绝丙'),
        (10,N'报名拒绝丁'),(11,N'报名拒绝戊'),(12,N'报名拒绝己'),(13,N'报名拒绝庚'),(14,N'报名拒绝辛');
    INSERT dbo.Topic (BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt,WithdrawnAt,WithdrawnBy,WithdrawReason)
        SELECT b.Id,@Lead,f.Title,N'报名简介',N'报名要求',1,IIF(f.N=2,'Withdrawn','Published'),'20200101',
               IIF(f.N=2,'20200301',NULL),IIF(f.N=2,@Lead,NULL),IIF(f.N=2,N'课题撤回验收',NULL)
        FROM @Topics f JOIN dbo.Batch b ON b.SchoolYear = IIF(f.N=6,2313,2312);
    UPDATE f SET Id = t.Id FROM @Topics f JOIN dbo.Topic t ON t.Title = f.Title
        JOIN dbo.Batch b ON b.Id = t.BatchId WHERE b.SchoolYear IN (2312,2313);
    INSERT dbo.TopicMajor (TopicId,MajorId)
        SELECT Id,(SELECT Id FROM dbo.Major WHERE Name = N'报名专业乙') FROM @Topics;
    INSERT dbo.Application (StudentId,TopicId,Statement,State,SubmittedAt,WithdrawnAt,ClosedAt,CloseCode,CloseReason)
        SELECT @Student,Id,N'我的陈述'+Title,CASE N WHEN 1 THEN 'Withdrawn' WHEN 2 THEN 'Invalidated' ELSE 'Pending' END,
            '20200201',IIF(N=1,'20200202',NULL),IIF(N=2,'20200301',NULL),IIF(N=2,'TOPIC_WITHDRAWN',NULL),
            IIF(N=2,N'课题已撤回',NULL) FROM @Topics WHERE N <= 3;
    INSERT dbo.Application (StudentId,TopicId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,RejectReason)
        SELECT @Student,Id,N'我的陈述'+Title,'Rejected','20200201',@Lead,'20200202',IIF(N=7,N'方向不符',NULL)
        FROM @Topics WHERE N >= 7;
    INSERT dbo.Application (StudentId,TopicId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt,ExitedBy,ExitedAt,ExitReason)
        SELECT p.UserId,f.Id,N'他人陈述',IIF(f.N=4,'Approved','Exited'),'20200201',@Lead,'20200202','20200202',
            IIF(f.N=5,@Lead,NULL),IIF(f.N=5,'20200203',NULL),IIF(f.N=5,N'线下确认退出',NULL)
        FROM @Topics f JOIN @People p ON p.N = f.N-1 WHERE f.N IN (4,5);
    COMMIT TRANSACTION;
    PRINT N'PASS #12 fixture ready.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
