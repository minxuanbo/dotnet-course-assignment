-- Once, deployer only. @FixtureHashes = JSON array of 15 independent Identity hashes.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 51610, 'Test database only.', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear IN (2214,2314))
        THROW 51611, 'Reserved years already exist.', 1;
    IF (SELECT COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2) FROM OPENJSON(@FixtureHashes)) <> 15
        OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) j JOIN dbo.Account a
                   ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = j.value)
        THROW 51612, 'Use independent hashes.', 1;

    DECLARE @People TABLE (N int PRIMARY KEY, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS, Id bigint);
    INSERT @People(N,Login) SELECT CONVERT(int,[key]),CONCAT('fixture14-', [key]) FROM OPENJSON(@FixtureHashes);
    INSERT dbo.Account(Login,DisplayName,PasswordHash,MustChangePassword)
        SELECT p.Login,CASE p.N WHEN 0 THEN N'名单甲' WHEN 1 THEN N'名单乙' WHEN 2 THEN N'名单丙'
               ELSE CONCAT(N'名单学生',p.N) END,j.value,0
        FROM @People p JOIN OPENJSON(@FixtureHashes) j ON p.N = CONVERT(int,j.[key]);
    UPDATE p SET Id = a.Id FROM @People p JOIN dbo.Account a ON a.Login = p.Login;
    INSERT dbo.Major(Name) VALUES(N'名单验收专业');
    DECLARE @Major bigint = SCOPE_IDENTITY();
    INSERT dbo.Student(UserId,StudentNo,MajorId) SELECT Id,Login,@Major FROM @People WHERE N >= 3;
    INSERT dbo.Teacher(UserId,EmployeeNo) SELECT Id,Login FROM @People WHERE N < 3;
    INSERT dbo.Role(Name) VALUES (N'名单教师验收'),(N'名单学生验收');
    INSERT dbo.RolePermission(RoleId,PermissionCode)
        SELECT r.Id,p.Code FROM dbo.Role r JOIN dbo.Permission p ON
        (r.Name = N'名单教师验收' AND p.Code IN ('topic.participating','topic.publish','invite.send',
            'invite.respond','roster.read','review.reject'))
        OR (r.Name = N'名单学生验收' AND p.Code IN ('topic.catalog','application.mine','application.submit'));
    INSERT dbo.UserRole(UserId,RoleId)
        SELECT p.Id,r.Id FROM @People p JOIN dbo.Role r ON r.Name = IIF(p.N < 3,N'名单教师验收',N'名单学生验收');

    INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
        VALUES (2214,'20200101','20990101','20200101','20990101',1,20),
               (2314,'20200101','20200201','20200201','20200301',0,3);
    DECLARE @Lead bigint = (SELECT Id FROM @People WHERE N=0), @Joint bigint = (SELECT Id FROM @People WHERE N=1),
            @Other bigint = (SELECT Id FROM @People WHERE N=2);
    INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
        SELECT Id,@Lead,IIF(SchoolYear=2214,N'名单满额甲',N'名单审核截止'),N'简介',N'要求',1,'Published','20200101'
        FROM dbo.Batch WHERE SchoolYear IN (2214,2314);
    INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
        SELECT Id,@Other,N'名单他题丙',N'简介',N'要求',1,'Published','20200101' FROM dbo.Batch WHERE SchoolYear=2214;
    DECLARE @Full bigint, @Closed bigint, @ForeignTopic bigint = SCOPE_IDENTITY();
    SELECT @Full=t.Id FROM dbo.Topic t JOIN dbo.Batch b ON t.BatchId=b.Id WHERE b.SchoolYear=2214 AND t.LeadId=@Lead;
    SELECT @Closed=t.Id FROM dbo.Topic t JOIN dbo.Batch b ON t.BatchId=b.Id WHERE b.SchoolYear=2314;
    INSERT dbo.TopicMajor(TopicId,MajorId) SELECT Id,@Major FROM dbo.Topic WHERE Id IN (@Full,@Closed,@ForeignTopic);
    INSERT dbo.Invitation(TopicId,InviterId,InviteeId,State,SentAt,HandledAt)
        VALUES (@Full,@Lead,@Joint,'Accepted','20200101','20200102');
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt)
        SELECT @ForeignTopic,Id,N'丙题私有陈述','Approved','20200102',@Other,'20200104','20200104' FROM @People WHERE N=4;
    DECLARE @Trigger bigint = SCOPE_IDENTITY();
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ClosedAt,CloseCode,CloseReason,TriggerId)
        SELECT @Full,Id,N'自动失效','Invalidated','20200102','20200104','OTHER_ACCEPTED',N'已被其他课题录取',@Trigger
        FROM @People WHERE N=4;
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt,ExitedBy,ExitedAt,ExitReason)
        SELECT @Full,Id,N'录取陈述',IIF(N=5,'Approved','Exited'),'20200102',@Lead,'20200104','20200104',
               IIF(N=6,@Joint,NULL),IIF(N=6,'20200105',NULL),IIF(N=6,N'线下退出',NULL) FROM @People WHERE N IN (5,6);
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,WithdrawnAt)
        SELECT @Full,Id,N'已撤回陈述','Withdrawn','20200102','20200103' FROM @People WHERE N=7;
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt)
        SELECT @Full,Id,N'审核陈述','Rejected','20200102',@Joint,'20200103' FROM @People WHERE N=8;
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
        SELECT @Full,Id,CONCAT(N'待审陈述',N),'Pending','20200102' FROM @People WHERE N>=9
        UNION ALL SELECT @Closed,Id,N'截止待审','Pending','20200102' FROM @People WHERE N=9;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
