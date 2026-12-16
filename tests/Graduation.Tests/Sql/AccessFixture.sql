-- Deployer only, once after 085. @FixtureHashes is a JSON array of seven independent Identity hashes.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 52400, 'Test database only.', 1;
BEGIN TRANSACTION;
DECLARE @LockResult int;
EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear = 2224)
    THROW 52401, 'Reserved year already exists.', 1;

DECLARE @People TABLE (N int PRIMARY KEY CHECK (N BETWEEN 0 AND 6), Id bigint,
    Login nvarchar(64) COLLATE Latin1_General_100_CI_AS, Hash nvarchar(512) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE);
INSERT @People(N, Login, Hash)
    SELECT CONVERT(int,[key]), CONCAT('fixture24-', [key]), value FROM OPENJSON(@FixtureHashes);
IF @@ROWCOUNT <> 7 OR EXISTS (SELECT 1 FROM @People p JOIN dbo.Account a ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = p.Hash)
    THROW 52402, 'Use seven independent hashes.', 1;

INSERT dbo.Account(Login, DisplayName, PasswordHash, MustChangePassword)
    SELECT Login, CONCAT(IIF(N < 4,N'边界教师',N'边界学生'),N), Hash, 0 FROM @People;
UPDATE p SET Id = a.Id FROM @People p JOIN dbo.Account a ON a.Login = p.Login;
INSERT dbo.UserRole(UserId, RoleId)
    SELECT p.Id,r.Id FROM @People p JOIN dbo.Role r ON r.Name = IIF(p.N < 4,N'教师',N'学生');
INSERT dbo.Teacher(UserId,EmployeeNo) SELECT Id,Login FROM @People WHERE N < 4;
INSERT dbo.Major(Name) VALUES(N'边界甲专业'),(N'边界乙专业');
INSERT dbo.Student(UserId,StudentNo,MajorId)
    SELECT p.Id,p.Login,m.Id FROM @People p JOIN dbo.Major m ON m.Name = IIF(p.N=6,N'边界乙专业',N'边界甲专业')
    WHERE p.N >= 4;

INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
    VALUES (2224,'20200101','20990101','20200101','20990101',1,3);
DECLARE @Batch bigint = SCOPE_IDENTITY();
INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
    SELECT @Batch,Id,IIF(N=0,N'边界甲',N'边界乙'),N'边界简介',N'边界要求',2,'Published','20200101'
    FROM @People WHERE N IN (0,1);
INSERT dbo.TopicMajor(TopicId,MajorId)
    SELECT t.Id,m.Id FROM dbo.Topic t JOIN dbo.Major m ON m.Name=t.Title+N'专业' WHERE t.BatchId=@Batch;
INSERT dbo.Invitation(TopicId,InviterId,InviteeId,State,SentAt,HandledAt)
    SELECT t.Id,t.LeadId,p.Id,IIF(p.N=2,'Accepted','Waiting'),'20200101',IIF(p.N=2,'20200102',NULL)
    FROM dbo.Topic t CROSS JOIN @People p WHERE t.BatchId=@Batch AND t.Title=N'边界甲' AND p.N IN (2,3);
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt)
    SELECT t.Id,p.Id,CONCAT(t.Title,N'陈述',p.N),IIF(p.N=4,'Pending','Approved'),'20200103',
        IIF(p.N=4,NULL,t.LeadId),IIF(p.N=4,NULL,'20200104'),IIF(p.N=4,NULL,'20200104')
    FROM @People p JOIN dbo.Topic t ON t.BatchId=@Batch AND t.Title=IIF(p.N=6,N'边界乙',N'边界甲')
    WHERE p.N >= 4;
COMMIT TRANSACTION;
