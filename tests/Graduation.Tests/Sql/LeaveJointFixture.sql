-- Deployer only, once after 103. @FixtureHashes is a JSON array of eight independent Identity hashes.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 52600, 'Test database only.', 1;
BEGIN TRANSACTION;
DECLARE @LockResult int;
EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear = 2646)
    THROW 52601, 'Reserved year already exists.', 1;

DECLARE @People TABLE (N int PRIMARY KEY, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS,
    Id bigint, Hash nvarchar(512) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE);
INSERT @People(N,Login,Hash)
    SELECT CONVERT(int,[key]),CONCAT('fixture46-',[key]),value FROM OPENJSON(@FixtureHashes);
IF @@ROWCOUNT <> 8 OR EXISTS (SELECT 1 FROM @People WHERE N NOT BETWEEN 0 AND 7)
    OR EXISTS (SELECT 1 FROM @People p JOIN dbo.Account a
        ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = p.Hash)
    THROW 52602, 'Use eight independent Identity hashes.', 1;

INSERT dbo.Account(Login,DisplayName,PasswordHash,MustChangePassword)
    SELECT Login, CASE N
        WHEN 0 THEN N'退出主指导甲' WHEN 1 THEN N'联合退出教师' WHEN 2 THEN N'退出主指导乙'
        WHEN 3 THEN N'退出学生甲' WHEN 4 THEN N'退出学生乙' WHEN 5 THEN N'退出停用教师'
        WHEN 6 THEN N'退出改密教师' ELSE N'退出无权教师' END, Hash, 0
    FROM @People;
UPDATE p SET Id = a.Id FROM @People p JOIN dbo.Account a ON a.Login = p.Login;
UPDATE dbo.Account SET Enabled = 0 WHERE Id = (SELECT Id FROM @People WHERE N = 5);
UPDATE dbo.Account SET MustChangePassword = 1 WHERE Id = (SELECT Id FROM @People WHERE N = 6);

INSERT dbo.Role(Name) VALUES(N'退出验收无响应权');
INSERT dbo.RolePermission(RoleId,PermissionCode)
    SELECT r.Id, N'topic.participating' FROM dbo.Role r WHERE r.Name = N'退出验收无响应权';
INSERT dbo.UserRole(UserId,RoleId)
    SELECT p.Id,r.Id FROM @People p JOIN dbo.Role r ON r.Name =
        CASE WHEN p.N IN (3,4) THEN N'学生' WHEN p.N = 7 THEN N'退出验收无响应权' ELSE N'教师' END;
INSERT dbo.Teacher(UserId,EmployeeNo)
    SELECT Id,Login FROM @People WHERE N IN (0,1,2,5,6,7);
DECLARE @MajorName nvarchar(80) = CONCAT(N'退出验收专业-', CONVERT(nvarchar(36), NEWID()));
INSERT dbo.Major(Name) VALUES(@MajorName);
DECLARE @Major bigint = SCOPE_IDENTITY();
INSERT dbo.Student(UserId,StudentNo,MajorId)
    SELECT Id,Login,@Major FROM @People WHERE N IN (3,4);

INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
    VALUES (2646,'20200101','20990101','20200101','20990101',1,3);
DECLARE @Batch bigint = SCOPE_IDENTITY(),
        @LeadA bigint = (SELECT Id FROM @People WHERE N = 0),
        @Joint bigint = (SELECT Id FROM @People WHERE N = 1),
        @LeadB bigint = (SELECT Id FROM @People WHERE N = 2),
        @Disabled bigint = (SELECT Id FROM @People WHERE N = 5),
        @MustChange bigint = (SELECT Id FROM @People WHERE N = 6),
        @NoPermission bigint = (SELECT Id FROM @People WHERE N = 7);
INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
    VALUES (@Batch,@LeadA,N'退出验收甲题',N'简介',N'要求',2,'Published','20200101'),
           (@Batch,@LeadB,N'退出验收乙题',N'简介',N'要求',1,'Published','20200101'),
           (@Batch,@LeadA,N'退出验收待审题',N'简介',N'要求',1,'Published','20200101'),
           (@Batch,@LeadA,N'退出验收停用',N'简介',N'要求',1,'Published','20200101'),
           (@Batch,@LeadA,N'退出验收改密',N'简介',N'要求',1,'Published','20200101'),
           (@Batch,@LeadA,N'退出验收无权',N'简介',N'要求',1,'Published','20200101'),
           (@Batch,@LeadA,N'退出验收主指导',N'简介',N'要求',1,'Published','20200101');
DECLARE @A bigint = (SELECT Id FROM dbo.Topic WHERE BatchId=@Batch AND Title=N'退出验收甲题'),
        @B bigint = (SELECT Id FROM dbo.Topic WHERE BatchId=@Batch AND Title=N'退出验收乙题'),
        @C bigint = (SELECT Id FROM dbo.Topic WHERE BatchId=@Batch AND Title=N'退出验收待审题'),
        @D bigint = (SELECT Id FROM dbo.Topic WHERE BatchId=@Batch AND Title=N'退出验收停用'),
        @E bigint = (SELECT Id FROM dbo.Topic WHERE BatchId=@Batch AND Title=N'退出验收改密'),
        @F bigint = (SELECT Id FROM dbo.Topic WHERE BatchId=@Batch AND Title=N'退出验收无权'),
        @G bigint = (SELECT Id FROM dbo.Topic WHERE BatchId=@Batch AND Title=N'退出验收主指导');
INSERT dbo.TopicMajor(TopicId,MajorId)
    SELECT Id,@Major FROM dbo.Topic WHERE BatchId = @Batch;

INSERT dbo.Invitation(TopicId,InviterId,InviteeId,State,SentAt,HandledAt)
    VALUES (@A,@LeadA,@Joint,'Accepted','2020-01-01T00:00:00.000','2020-01-02T01:02:03.123'),
           (@B,@LeadB,@Joint,'Accepted','2020-01-01T00:00:00.000','2020-01-02T02:00:00.000'),
           (@C,@LeadA,@Joint,'Waiting','2020-01-01T00:00:00.000',NULL),
           (@D,@LeadA,@Disabled,'Accepted','2020-01-01T00:00:00.000','2020-01-02T03:00:00.000'),
           (@E,@LeadA,@MustChange,'Accepted','2020-01-01T00:00:00.000','2020-01-02T04:00:00.000'),
           (@F,@LeadA,@NoPermission,'Accepted','2020-01-01T00:00:00.000','2020-01-02T05:00:00.000'),
           (@G,@LeadB,@LeadA,'Accepted','2020-01-01T00:00:00.000','2020-01-02T06:00:00.000');

INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt)
    SELECT @A,Id,N'退出验收已通过陈述','Approved','2020-01-03',@LeadA,'2020-02-02','2020-02-02'
    FROM @People WHERE N = 3;
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
    SELECT @A,Id,N'退出验收甲题待审陈述','Pending','2020-01-03' FROM @People WHERE N = 4;
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
    SELECT @B,Id,N'退出验收乙题待审陈述','Pending','2020-01-03' FROM @People WHERE N = 4;
COMMIT TRANSACTION;
