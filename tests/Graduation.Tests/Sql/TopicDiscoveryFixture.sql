-- Deployer only, after 040. @FixtureHashes is a JSON array of nine independent Identity hashes.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 51420, 'Test database only.', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear IN (2211,2212))
        THROW 51421, 'Reserved years already exist. Reuse the fixture if installed.', 1;

    DECLARE @People TABLE (N int PRIMARY KEY, Suffix nvarchar(20) COLLATE Latin1_General_100_CI_AS, Name nvarchar(40), UserId bigint);
    INSERT @People (N,Suffix,Name) VALUES (0,'student',N'目录学生'),(1,'admin',N'目录管理'),
        (2,'lead',N'目录主指导'),(3,'joint',N'目录联指'),(4,'waiting',N'目录候选'),
        (5,'other',N'目录外教师'),(6,'approved',N'保密学生甲'),(7,'exited',N'保密学生乙'),(8,'pending',N'保密学生丙');
    IF (SELECT COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2) FROM OPENJSON(@FixtureHashes)) <> 9
        OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) j JOIN dbo.Account a
                   ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = j.value)
        THROW 51422, 'Use nine fresh, independent hashes.', 1;

    INSERT dbo.Account (Login,DisplayName,PasswordHash,MustChangePassword,Enabled)
        SELECT N'fixture11-'+p.Suffix,p.Name,j.value,0,IIF(p.N < 6,1,0)
        FROM @People p JOIN OPENJSON(@FixtureHashes) j ON p.N = CONVERT(int,j.[key]);
    IF @@ROWCOUNT <> 9 THROW 51423, 'Missing fixture identity.', 1;
    UPDATE p SET UserId = a.Id FROM @People p JOIN dbo.Account a ON a.Login = N'fixture11-'+p.Suffix;
    INSERT dbo.Teacher (UserId,EmployeeNo) SELECT UserId,N'fixture11-'+Suffix FROM @People WHERE N BETWEEN 2 AND 5;
    INSERT dbo.Major (Name) VALUES (N'目录专业甲'),(N'目录专业乙'),(N'目录外专业');
    DECLARE @A bigint = (SELECT Id FROM dbo.Major WHERE Name = N'目录专业甲'),
            @B bigint = (SELECT Id FROM dbo.Major WHERE Name = N'目录专业乙'),
            @C bigint = (SELECT Id FROM dbo.Major WHERE Name = N'目录外专业');
    INSERT dbo.Student (UserId,StudentNo,MajorId)
        SELECT UserId,N'fixture11-'+Suffix,IIF(N = 0,@C,@A) FROM @People WHERE N = 0 OR N >= 6;
    INSERT dbo.Role (Name) VALUES (N'目录浏览'),(N'目录管理'),(N'目录参与'),(N'目录报名');
    INSERT dbo.RolePermission (RoleId,PermissionCode)
        SELECT Id,CASE Name WHEN N'目录浏览' THEN 'topic.catalog' WHEN N'目录管理' THEN 'batch.manage'
                  WHEN N'目录参与' THEN 'topic.participating' ELSE 'application.submit' END
        FROM dbo.Role WHERE Name IN (N'目录浏览',N'目录管理',N'目录参与',N'目录报名');
    INSERT dbo.UserRole (UserId,RoleId)
        SELECT p.UserId,r.Id FROM @People p JOIN dbo.Role r ON
            (r.Name = N'目录浏览' AND p.N IN (0,1,3,4)) OR (r.Name = N'目录管理' AND p.N = 1)
            OR (r.Name = N'目录参与' AND p.N BETWEEN 2 AND 5) OR (r.Name = N'目录报名' AND p.N = 0);

    INSERT dbo.Batch (SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
        VALUES (2211,'2020-01-01','2211-06-01','2020-02-05','2211-06-30',1,4),
               (2212,'2020-01-01','2020-06-01','2020-06-01','2020-06-30',1,3);
    DECLARE @Lead bigint = (SELECT UserId FROM @People WHERE N = 2),
            @Other bigint = (SELECT UserId FROM @People WHERE N = 5),
            @Joint bigint = (SELECT UserId FROM @People WHERE N = 3);
    DECLARE @Titles TABLE (N int PRIMARY KEY, Title nvarchar(120) COLLATE DATABASE_DEFAULT, TopicId bigint);
    INSERT @Titles(N,Title) VALUES (1,N'目录甲·待审'),(2,N'目录甲·通过'),(3,N'目录甲·退出'),
        (4,N'目录撤回'),(5,N'目录外截止'),(6,N'目录分页01'),(7,N'目录分页02'),(8,N'目录分页03'),
        (9,N'目录分页04'),(10,N'目录分页05'),(11,N'目录分页06'),(12,N'目录分页07'),(13,N'目录分页08'),
        (14,N'目录分页09'),(15,N'目录分页10');
    INSERT dbo.Topic (BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt,WithdrawnAt,WithdrawnBy,WithdrawReason)
        SELECT b.Id,IIF(N=5,@Other,@Lead),Title,IIF(N<=3,N'检索样例%_[',N'目录说明'),N'熟悉数据库',1,
            IIF(N=4,'Withdrawn','Published'),'2020-02-01',IIF(N=4,'2020-03-01',NULL),
            IIF(N=4,@Lead,NULL),IIF(N=4,N'验收撤回',NULL)
        FROM @Titles JOIN dbo.Batch b ON b.SchoolYear = IIF(N=5,2212,2211);
    UPDATE f SET TopicId = t.Id FROM @Titles f JOIN dbo.Topic t ON f.Title = t.Title
        JOIN dbo.Batch b ON b.Id = t.BatchId WHERE b.SchoolYear IN (2211,2212);
    INSERT dbo.TopicMajor (TopicId,MajorId)
        SELECT TopicId,IIF(N=5,@C,@A) FROM @Titles UNION ALL SELECT TopicId,@B FROM @Titles WHERE N<=3;
    INSERT dbo.Invitation (TopicId,InviterId,InviteeId,State,SentAt,HandledAt)
        SELECT f.TopicId,@Lead,p.UserId,IIF(p.N=3,'Accepted','Waiting'),'2020-02-02',IIF(p.N=3,'2020-02-03',NULL)
        FROM @Titles f CROSS JOIN @People p WHERE f.N<=3 AND p.N IN (3,4);

    -- Three independent snapshots of the single-seat example, each with two applicants.
    INSERT dbo.Application (TopicId,StudentId,Statement,State,SubmittedAt)
        SELECT f.TopicId,p.UserId,N'保密陈述','Pending','2020-02-04'
        FROM @Titles f CROSS JOIN @People p WHERE f.N<=3 AND (p.N=8 OR (f.N=1 AND p.N=0));
    INSERT dbo.Application (TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt,
                            ExitedBy,ExitedAt,ExitReason)
        SELECT f.TopicId,p.UserId,N'保密陈述',IIF(f.N=2,'Approved','Exited'),'2020-02-04',@Joint,'2020-02-05','2020-02-05',
               IIF(f.N=3,@Joint,NULL),IIF(f.N=3,'2020-02-06',NULL),IIF(f.N=3,N'已线下确认',NULL)
        FROM @Titles f JOIN @People p ON p.N = f.N+4 WHERE f.N IN (2,3);
    COMMIT TRANSACTION;
    PRINT N'PASS #11 fixture ready.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
