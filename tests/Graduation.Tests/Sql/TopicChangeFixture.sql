-- Once after 075. JSON array of six independently salted Identity password hashes.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 51420, 'Test database only.', 1;
BEGIN TRANSACTION;
DECLARE @LockResult int;
EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
IF ISNULL(ISJSON(@FixtureHashes, ARRAY),0) <> 1 OR (SELECT COUNT(*) FROM OPENJSON(@FixtureHashes)) <> 6
    OR (SELECT COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2) FROM OPENJSON(@FixtureHashes)) <> 6
    OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) j JOIN dbo.Account a
               ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = j.value)
    THROW 51421, 'Use six independent hashes.', 1;

INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
    VALUES (2220,'20200101','20990101','20200101','20990101',1,10);
DECLARE @Batch bigint = SCOPE_IDENTITY();
INSERT dbo.Major(Name) VALUES(N'改题专业甲');
DECLARE @Major bigint = SCOPE_IDENTITY();
INSERT dbo.Major(Name) VALUES(N'改题专业乙');
DECLARE @People TABLE (N int PRIMARY KEY, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS, Id bigint);
INSERT @People(N,Login) SELECT CONVERT(int,[key]),CONCAT('fixture20-', [key]) FROM OPENJSON(@FixtureHashes);
INSERT dbo.Account(Login,DisplayName,PasswordHash,MustChangePassword)
    SELECT p.Login,CONCAT(IIF(p.N < 3,N'改题教师',N'改题学生'),p.N),j.value,0
    FROM @People p JOIN OPENJSON(@FixtureHashes) j ON p.N = CONVERT(int,j.[key]);
UPDATE p SET Id = a.Id FROM @People p JOIN dbo.Account a ON a.Login = p.Login;
INSERT dbo.Student(UserId,StudentNo,MajorId) SELECT Id,Login,@Major FROM @People WHERE N >= 3;
INSERT dbo.Teacher(UserId,EmployeeNo) SELECT Id,Login FROM @People WHERE N < 3;
INSERT dbo.Role(Name) VALUES (N'改题教师验收'),(N'改题学生验收');
INSERT dbo.RolePermission(RoleId,PermissionCode)
    SELECT r.Id,p.Code FROM dbo.Role r JOIN dbo.Permission p ON
    (r.Name = N'改题教师验收' AND p.Code IN ('topic.publish','topic.participating','topic.edit','topic.withdraw',
        'invite.send','invite.respond','roster.read','review.reject','review.approve'))
    OR (r.Name = N'改题学生验收' AND p.Code IN ('topic.catalog','application.mine','application.submit'));
INSERT dbo.UserRole(UserId,RoleId)
    SELECT p.Id,r.Id FROM @People p JOIN dbo.Role r ON r.Name = IIF(p.N < 3,N'改题教师验收',N'改题学生验收');

DECLARE @Lead bigint = (SELECT Id FROM @People WHERE N=0);
INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
    VALUES (@Batch,@Lead,N'改题已有录取',N'简介',N'要求',2,'Published','20200101');
DECLARE @Topic bigint = SCOPE_IDENTITY();
INSERT dbo.TopicMajor(TopicId,MajorId) VALUES (@Topic,@Major);
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt)
    SELECT @Topic,Id,N'已录取','Approved','20200102',@Lead,'20200103','20200103' FROM @People WHERE N=4;
INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
    VALUES (@Batch,@Lead,N'改题全部退出',N'简介',N'要求',1,'Published','20200101');
SET @Topic = SCOPE_IDENTITY();
INSERT dbo.TopicMajor(TopicId,MajorId) VALUES (@Topic,@Major);
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt,ExitedBy,ExitedAt,ExitReason)
    SELECT @Topic,Id,N'退出历史','Exited','20200102',@Lead,'20200103','20200103',@Lead,'20200104',N'线下退出'
    FROM @People WHERE N=5;
COMMIT TRANSACTION;
