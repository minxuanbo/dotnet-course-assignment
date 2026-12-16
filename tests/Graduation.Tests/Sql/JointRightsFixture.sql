-- Deployer only, once after 070. @FixtureHashes contains six independent Identity hashes.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 51910, 'Test database only.', 1;
BEGIN TRANSACTION;
DECLARE @LockResult int;
EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear = 2219)
    THROW 51911, 'Reserved year already exists.', 1;

DECLARE @People TABLE (N int PRIMARY KEY, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS,
    Id bigint, Hash nvarchar(512) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE);
INSERT @People(N,Login,Hash)
    SELECT CONVERT(int,[key]),CONCAT('fixture19-', [key]),value FROM OPENJSON(@FixtureHashes) WHERE [key] IN ('0','1','2','3','4','5');
IF @@ROWCOUNT <> 6 OR EXISTS (SELECT 1 FROM @People p JOIN dbo.Account a ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = p.Hash)
    THROW 51912, 'Use six independent hashes.', 1;

INSERT dbo.Account(Login,DisplayName,PasswordHash,MustChangePassword)
    SELECT Login,CONCAT(IIF(N < 3,N'协同教师',N'协同学生'),RIGHT(Login,1)),Hash,0 FROM @People;
UPDATE p SET Id = a.Id FROM @People p JOIN dbo.Account a ON a.Login = p.Login;
INSERT dbo.UserRole(UserId,RoleId)
    SELECT p.Id,r.Id FROM @People p JOIN dbo.Role r ON r.Name = IIF(p.N < 3,N'教师',N'学生');
INSERT dbo.Teacher(UserId,EmployeeNo) SELECT Id,Login FROM @People WHERE N < 3;
INSERT dbo.Major(Name) VALUES(N'协同甲专业'),(N'协同乙专业');
INSERT dbo.Student(UserId,StudentNo,MajorId)
    SELECT p.Id,p.Login,m.Id FROM @People p JOIN dbo.Major m ON m.Name = IIF(p.N=5,N'协同乙专业',N'协同甲专业')
    WHERE p.N >= 3;

INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
    VALUES (2219,'20200101','20990101','20200101','20990101',1,3);
DECLARE @Batch bigint = SCOPE_IDENTITY(), @Lead bigint = (SELECT Id FROM @People WHERE N=0);
INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
    VALUES (@Batch,@Lead,N'协同甲',N'简介',N'要求',1,'Published','20200101'),
           (@Batch,@Lead,N'协同乙',N'简介',N'要求',2,'Published','20200101');
INSERT dbo.TopicMajor(TopicId,MajorId)
    SELECT t.Id,m.Id FROM dbo.Topic t JOIN dbo.Major m ON m.Name=t.Title+N'专业' WHERE t.BatchId=@Batch;
DECLARE @A bigint = (SELECT Id FROM dbo.Topic WHERE BatchId=@Batch AND Title=N'协同甲'),
        @B bigint = (SELECT Id FROM dbo.Topic WHERE BatchId=@Batch AND Title=N'协同乙');
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
    SELECT v.TopicId,p.Id,v.Statement,'Pending','20200102' FROM @People p JOIN
    (VALUES (@A,3,N'甲陈述三'),(@A,4,N'甲陈述四'),(@B,4,N'乙陈述四'))
    v(TopicId,N,Statement) ON p.N=v.N;
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt)
    SELECT @B,Id,N'乙陈述五','Approved','20200102',@Lead,'20200103','20200103' FROM @People WHERE N=5;
COMMIT TRANSACTION;
