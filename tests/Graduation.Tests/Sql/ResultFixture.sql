-- Deploy once after 080. @FixtureHashes is a JSON array of nine independently salted hashes.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 52100, 'Test database only.', 1;
BEGIN TRANSACTION;
DECLARE @LockResult int;
EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear IN (2221,2321))
    THROW 52101, 'Reserved years already exist.', 1;
IF (SELECT COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2) FROM OPENJSON(@FixtureHashes)) <> 9
   OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) j JOIN dbo.Account a
              ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = j.value)
    THROW 52102, 'Use independent hashes.', 1;

DECLARE @People TABLE (N int PRIMARY KEY, Id bigint, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS);
INSERT dbo.Account(Login,DisplayName,PasswordHash,MustChangePassword)
    OUTPUT CONVERT(int,RIGHT(inserted.Login,1)), inserted.Id, inserted.Login INTO @People
    SELECT CONCAT('fixture21-', [key]), CONCAT(IIF([key] < 5,N'归属教师',N'归属学生'),[key]), value, 0
    FROM OPENJSON(@FixtureHashes);
INSERT dbo.Major(Name) VALUES(N'归属验收专业');
DECLARE @MajorId bigint = SCOPE_IDENTITY();
INSERT dbo.Student(UserId,StudentNo,MajorId) SELECT Id,Login,@MajorId FROM @People WHERE N >= 5;
INSERT dbo.Teacher(UserId,EmployeeNo) SELECT Id,Login FROM @People WHERE N < 5;
INSERT dbo.Role(Name) VALUES(N'归属验收指导'),(N'归属验收结果'),(N'归属验收报名');
INSERT dbo.RolePermission(RoleId,PermissionCode)
    SELECT r.Id,p.Code FROM dbo.Role r JOIN dbo.Permission p ON
        (r.Name=N'归属验收指导' AND p.Code IN ('topic.participating','roster.read','review.approve','exit.record'))
        OR (r.Name=N'归属验收结果' AND p.Code='result.mine')
        OR (r.Name=N'归属验收报名' AND p.Code IN ('application.mine','application.submit','topic.catalog'));
INSERT dbo.UserRole(UserId,RoleId)
    SELECT p.Id,r.Id FROM @People p JOIN dbo.Role r ON
        (p.N < 5 AND r.Name=N'归属验收指导') OR (p.N >= 4 AND r.Name=N'归属验收结果')
        OR (p.N=5 AND r.Name=N'归属验收报名');

INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
    VALUES (2221,'20200101','20990101','20200101','20990101',1,3),
           (2321,'20200101','20990101','20200101','20990101',1,3);
DECLARE @Lead bigint = (SELECT Id FROM @People WHERE N=0);
DECLARE @Topics TABLE (Id bigint, Title nvarchar(120));
INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
    OUTPUT inserted.Id, inserted.Title INTO @Topics
    SELECT b.Id,@Lead,v.Title,N'简介',N'要求',2,'Published','20200101'
    FROM (VALUES (2221,N'归属验收甲'),(2321,N'归属验收乙'),(2321,N'归属验收新题')) v(Y,Title)
    JOIN dbo.Batch b ON b.SchoolYear=v.Y;
INSERT dbo.TopicMajor(TopicId,MajorId) SELECT Id,@MajorId FROM @Topics;
DECLARE @A bigint = (SELECT Id FROM @Topics WHERE Title=N'归属验收甲');
DECLARE @B bigint = (SELECT Id FROM @Topics WHERE Title=N'归属验收乙');
INSERT dbo.Invitation(TopicId,InviterId,InviteeId,State,SentAt,HandledAt)
    SELECT @A,@Lead,Id,CASE N WHEN 3 THEN 'Waiting' WHEN 4 THEN 'Declined' ELSE 'Accepted' END,
           '20200101',IIF(N=3,NULL,'20200102') FROM @People WHERE N BETWEEN 1 AND 4;
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
    SELECT t.Id,p.Id,N'归属待审陈述','Pending','20200102' FROM @Topics t CROSS JOIN @People p
    WHERE t.Id IN (@A,@B) AND p.N=5;
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt)
    SELECT IIF(N=6,@B,@A),Id,N'归属已录取陈述','Approved','20200102',@Lead,'20200202','20200202'
    FROM @People WHERE N IN (6,7);
COMMIT TRANSACTION;
