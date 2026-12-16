-- Once after 070, deployer only. @FixtureHashes = JSON array of 10 independent Identity hashes.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 51610, 'Test database only.', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear IN (2216,2316,2416))
        THROW 51611, 'Reserved years already exist.', 1;
    IF (SELECT COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2) FROM OPENJSON(@FixtureHashes)) <> 10
        OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) j JOIN dbo.Account a
                   ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = j.value)
        THROW 51612, 'Use independent hashes.', 1;

    DECLARE @People TABLE (N int PRIMARY KEY, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS, Id bigint);
    INSERT @People(N,Login) SELECT CONVERT(int,[key]),CONCAT('fixture16-', [key]) FROM OPENJSON(@FixtureHashes);
    INSERT dbo.Account(Login,DisplayName,PasswordHash,MustChangePassword)
        SELECT p.Login,CONCAT(IIF(p.N < 3,N'退出教师',N'退出学生'),p.N),j.value,0
        FROM @People p JOIN OPENJSON(@FixtureHashes) j ON p.N = CONVERT(int,j.[key]);
    UPDATE p SET Id = a.Id FROM @People p JOIN dbo.Account a ON a.Login = p.Login;
    INSERT dbo.Major(Name) VALUES(N'退出验收专业');
    DECLARE @Major bigint = SCOPE_IDENTITY();
    INSERT dbo.Student(UserId,StudentNo,MajorId) SELECT Id,Login,@Major FROM @People WHERE N >= 3;
    INSERT dbo.Teacher(UserId,EmployeeNo) SELECT Id,Login FROM @People WHERE N < 3 OR N = 8;
    INSERT dbo.Role(Name) VALUES (N'退出教师验收'),(N'退出学生验收');
    INSERT dbo.RolePermission(RoleId,PermissionCode)
        SELECT r.Id,p.Code FROM dbo.Role r JOIN dbo.Permission p ON
        (r.Name = N'退出教师验收' AND p.Code IN ('topic.participating','roster.read','review.approve','exit.record'))
        OR (r.Name = N'退出学生验收' AND p.Code IN ('topic.catalog','application.mine','application.submit'));
    INSERT dbo.UserRole(UserId,RoleId)
        SELECT p.Id,r.Id FROM @People p JOIN dbo.Role r ON r.Name = IIF(p.N < 3,N'退出教师验收',N'退出学生验收');

    INSERT dbo.UserRole(UserId,RoleId)
        SELECT p.Id,r.Id FROM @People p CROSS JOIN dbo.Role r WHERE p.N=8 AND r.Name=N'退出教师验收';
    INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
        VALUES (2216,'20200101','20990101','20200101','20990101',1,3),
               (2316,'20200101','20990101','20200101','20990101',1,3),
               (2416,'20200101','20200201','20200201','20200301',1,3);
    DECLARE @Topics TABLE (Id bigint, Title nvarchar(120));
    DECLARE @Lead bigint = (SELECT Id FROM @People WHERE N=0);
    INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
        OUTPUT inserted.Id, inserted.Title INTO @Topics
        SELECT b.Id,@Lead,N'退出验收'+v.Label,N'简介',N'要求',1,'Published','20200101'
        FROM (VALUES (2216,N'甲'),(2316,N'乙'),(2316,N'新题'),(2416,N'截止'),
                     (2216,N'浏览器'),(2216,N'本人'),(2216,N'校验')) v(Y,Label)
        JOIN dbo.Batch b ON b.SchoolYear=v.Y;
    INSERT dbo.TopicMajor(TopicId,MajorId) SELECT Id,@Major FROM @Topics;
    INSERT dbo.Major(Name) VALUES(N'退出验收第二专业');
    DECLARE @Second bigint = SCOPE_IDENTITY();
    INSERT dbo.TopicMajor(TopicId,MajorId) SELECT Id,@Second FROM @Topics WHERE Title=N'退出验收甲';
    INSERT dbo.Invitation(TopicId,InviterId,InviteeId,State,SentAt,HandledAt)
        SELECT t.Id,@Lead,p.Id,'Accepted','20200101','20200102'
        FROM @Topics t CROSS JOIN @People p
        WHERE (p.N=1 AND t.Title IN (N'退出验收甲',N'退出验收浏览器',N'退出验收校验'))
           OR (p.N=8 AND t.Title=N'退出验收本人');
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
        SELECT t.Id,p.Id,N'测试陈述','Pending','20200102'
        FROM @Topics t CROSS JOIN @People p
        WHERE (t.Title=N'退出验收甲' AND p.N IN (3,4)) OR (t.Title=N'退出验收乙' AND p.N=3);
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt)
        SELECT t.Id,p.Id,N'测试陈述','Approved','20200102',@Lead,'20200202','20200202'
        FROM (VALUES (N'截止',6),(N'浏览器',7),(N'本人',8),(N'校验',9)) v(Label,N)
        JOIN @Topics t ON t.Title=N'退出验收'+v.Label JOIN @People p ON p.N=v.N;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
