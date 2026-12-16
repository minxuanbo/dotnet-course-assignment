-- Deployer only, once after 105 in Graduation_Test. Replace the six JSON values
-- with distinct ASP.NET Identity password hashes; keep the same password in T01.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 52700, 'Remove-joint fixture requires Graduation_Test.', 1;
DECLARE @FixtureHashes nvarchar(max) = N'["REPLACE-HASH-0","REPLACE-HASH-1","REPLACE-HASH-2","REPLACE-HASH-3","REPLACE-HASH-4","REPLACE-HASH-5"]';
IF ISJSON(@FixtureHashes, ARRAY) <> 1 OR (SELECT COUNT(*) FROM OPENJSON(@FixtureHashes)) <> 6
    OR (SELECT COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2) FROM OPENJSON(@FixtureHashes)) <> 6
    OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) j JOIN dbo.Account a
        ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = j.value)
    THROW 52701, 'Replace with six independent Identity hashes not already in Account.', 1;
BEGIN TRANSACTION;
DECLARE @LockResult int;
EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear = 2647)
    THROW 52702, 'Reserved fixture year already exists; clean it or choose another reserved year.', 1;

DECLARE @People TABLE (N int PRIMARY KEY, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS, Id bigint NULL);
INSERT @People(N,Login) SELECT CONVERT(int,[key]), CONCAT('fixture47-', [key]) FROM OPENJSON(@FixtureHashes);
IF EXISTS (SELECT 1 FROM @People p JOIN dbo.Account a ON a.Login = p.Login)
    THROW 52703, 'fixture47 accounts already exist; run the fixture cleanup first.', 1;
INSERT dbo.Account(Login,DisplayName,PasswordHash,MustChangePassword)
    SELECT p.Login, CASE p.N WHEN 0 THEN N'移除验收主指导' WHEN 1 THEN N'移除验收联合教师'
        WHEN 2 THEN N'移除验收乙题主指导' WHEN 3 THEN N'移除验收无关教师'
        WHEN 4 THEN N'移除验收无权限教师' ELSE N'移除验收学生' END,
        j.value, 0
    FROM @People p JOIN OPENJSON(@FixtureHashes) j ON CONVERT(int,j.[key])=p.N;
UPDATE p SET Id=a.Id FROM @People p JOIN dbo.Account a ON a.Login=p.Login;
INSERT dbo.Teacher(UserId,EmployeeNo) SELECT Id,Login FROM @People WHERE N < 5;
INSERT dbo.Major(Name) VALUES(N'移除联指验收专业');
DECLARE @Major bigint=SCOPE_IDENTITY();
INSERT dbo.Student(UserId,StudentNo,MajorId) SELECT Id,Login,@Major FROM @People WHERE N=5;
INSERT dbo.Role(Name) VALUES(N'移除联指验收无 invite.send');
INSERT dbo.RolePermission(RoleId,PermissionCode)
    SELECT r.Id,'topic.participating' FROM dbo.Role r WHERE r.Name=N'移除联指验收无 invite.send';
INSERT dbo.UserRole(UserId,RoleId)
    SELECT p.Id,r.Id FROM @People p JOIN dbo.Role r ON r.Name=
        CASE WHEN p.N=5 THEN N'学生' WHEN p.N=4 THEN N'移除联指验收无 invite.send' ELSE N'教师' END;

INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
    VALUES(2647,'20200101','20990101','20200101','20990101',1,3);
DECLARE @Batch bigint=SCOPE_IDENTITY(), @Lead bigint=(SELECT Id FROM @People WHERE N=0),
    @Joint bigint=(SELECT Id FROM @People WHERE N=1), @LeadB bigint=(SELECT Id FROM @People WHERE N=2);
INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
    VALUES(@Batch,@Lead,N'移除联指验收甲题',N'简介',N'要求',1,'Published','20200101'),
          (@Batch,@LeadB,N'移除联指验收乙题',N'简介',N'要求',1,'Published','20200101');
DECLARE @A bigint=(SELECT Id FROM dbo.Topic WHERE BatchId=@Batch AND Title=N'移除联指验收甲题'),
    @B bigint=(SELECT Id FROM dbo.Topic WHERE BatchId=@Batch AND Title=N'移除联指验收乙题');
INSERT dbo.TopicMajor(TopicId,MajorId) VALUES(@A,@Major),(@B,@Major);
INSERT dbo.Invitation(TopicId,InviterId,InviteeId,State,SentAt,HandledAt)
    VALUES(@A,@Lead,@Joint,'Accepted','2020-01-01','2020-01-02'),
          (@A,@Lead,@LeadB,'Waiting','2020-01-01',NULL),
          (@A,@Joint,@Lead,'Accepted','2020-01-01','2020-01-02'),
          (@B,@LeadB,@Joint,'Accepted','2020-01-01','2020-01-02'),
          (@B,@LeadB,@Lead,'Accepted','2020-01-01','2020-01-02');
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt)
    VALUES(@A,(SELECT Id FROM @People WHERE N=5),N'移除联指验收学生陈述','Approved','2020-01-03',@Lead,'2020-02-02','2020-02-02');
COMMIT TRANSACTION;
PRINT 'fixture47 ready; logins fixture47-0..5, common password is T01 in the local secrets file.';
