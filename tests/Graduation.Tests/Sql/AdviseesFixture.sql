-- Once after 085, deployer only. @FixtureHashes = JSON array of 20 independent Identity hashes.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 51610, 'Test database only.', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear IN (2222,2322,2422))
        THROW 51611, 'Reserved years already exist.', 1;
    IF (SELECT COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2) FROM OPENJSON(@FixtureHashes)) <> 20
        OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) j JOIN dbo.Account a
                   ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = j.value)
        THROW 51612, 'Use independent hashes.', 1;

    DECLARE @People TABLE (N int PRIMARY KEY, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS, Id bigint);
    INSERT @People(N,Login) SELECT CONVERT(int,[key]),CONCAT('fixture22-', [key]) FROM OPENJSON(@FixtureHashes);
    INSERT dbo.Account(Login,DisplayName,PasswordHash,MustChangePassword)
        SELECT p.Login,CONCAT(IIF(p.N < 3,N'指导教师',N'指导学生'),p.N),j.value,0
        FROM @People p JOIN OPENJSON(@FixtureHashes) j ON p.N = CONVERT(int,j.[key]);
    UPDATE p SET Id = a.Id FROM @People p JOIN dbo.Account a ON a.Login = p.Login;
    INSERT dbo.Teacher(UserId,EmployeeNo) SELECT Id,Login FROM @People WHERE N < 3;
    INSERT dbo.Major(Name) VALUES(N'指导验收专业');
    DECLARE @Major bigint = SCOPE_IDENTITY();
    INSERT dbo.Student(UserId,StudentNo,MajorId) SELECT Id,Login,@Major FROM @People WHERE N >= 3;

    INSERT dbo.Role(Name) VALUES (N'指导名单验收'),(N'指导名单学生验收');
    INSERT dbo.RolePermission(RoleId,PermissionCode)
        SELECT r.Id,p.Code FROM dbo.Role r JOIN dbo.Permission p ON
        (r.Name = N'指导名单验收' AND p.Code IN ('result.advisees','roster.read','exit.record'))
        OR (r.Name = N'指导名单学生验收' AND p.Code = 'application.mine');
    INSERT dbo.UserRole(UserId,RoleId)
        SELECT p.Id,r.Id FROM @People p JOIN dbo.Role r ON r.Name = IIF(p.N < 3,N'指导名单验收',N'指导名单学生验收');

    INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
        VALUES (2222,'20200101','20200201','20200201','20200301',1,3),
               (2322,'20200101','20200201','20200201','20200301',1,3),
               (2422,'20200101','20200201','20200201','20200301',1,3);
    DECLARE @Topics TABLE (Id bigint, Title nvarchar(120), LeadId bigint);
    INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
        OUTPUT inserted.Id, inserted.Title, inserted.LeadId INTO @Topics
        SELECT b.Id,p.Id,N'指导验收'+v.Label,N'简介',N'要求',12,'Published','20200101'
        FROM (VALUES (2222,N'甲',0),(2222,N'丙',1),(2222,N'待邀',0),(2222,N'无关',0),
                     (2322,N'分页',1),(2422,N'退出',1)) v(Y,Label,N)
        JOIN dbo.Batch b ON b.SchoolYear=v.Y JOIN @People p ON p.N=v.N;
    INSERT dbo.TopicMajor(TopicId,MajorId) SELECT Id,@Major FROM @Topics;
    INSERT dbo.Major(Name) VALUES(N'指导验收第二专业');
    DECLARE @Second bigint = SCOPE_IDENTITY();
    INSERT dbo.TopicMajor(TopicId,MajorId) SELECT Id,@Second FROM @Topics WHERE Title=N'指导验收甲';
    INSERT dbo.Invitation(TopicId,InviterId,InviteeId,State,SentAt,HandledAt)
        SELECT t.Id,t.LeadId,p.Id,v.State,'20200101',v.HandledAt
        FROM (VALUES (N'甲','Accepted','20200102'),(N'待邀','Waiting',NULL)) v(Label,State,HandledAt)
        JOIN @Topics t ON t.Title=N'指导验收'+v.Label JOIN @People p ON p.N=1;

    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
        SELECT t.Id,p.Id,N'待审陈述','Pending','20200103'
        FROM @Topics t JOIN @People p ON p.N=7 WHERE t.Title=N'指导验收甲';
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt)
        SELECT t.Id,p.Id,N'非公开陈述','Approved','20200103',t.LeadId,'20200202 17:05','20200202 17:05'
        FROM @People p JOIN @Topics t ON t.Title=N'指导验收'+CASE p.N
            WHEN 3 THEN N'甲' WHEN 4 THEN N'丙' WHEN 5 THEN N'待邀' WHEN 6 THEN N'无关'
            WHEN 19 THEN N'退出' ELSE N'分页' END
        WHERE p.N >= 3 AND p.N <> 7;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
