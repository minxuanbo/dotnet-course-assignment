-- Deployer only, once after 107 in Graduation_Test.
-- Inject nine fresh, independently salted Identity hashes for the local T01 password:
--   inspect fixture 9 <appSecret> <this file>
-- Keeping the nine REPLACE-HASH-* placeholders in a JSON array also supports the T01 test pattern directly.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 52820, 'Transfer-lead fixture requires Graduation_Test.', 1;
DECLARE @FixtureHashes nvarchar(max) = N'["REPLACE-HASH-0","REPLACE-HASH-1","REPLACE-HASH-2","REPLACE-HASH-3","REPLACE-HASH-4","REPLACE-HASH-5","REPLACE-HASH-6","REPLACE-HASH-7","REPLACE-HASH-8"]';
IF ISNULL(ISJSON(@FixtureHashes, ARRAY), 0) <> 1
    OR (SELECT COUNT(*) FROM OPENJSON(@FixtureHashes)) <> 9
    OR (SELECT COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2) FROM OPENJSON(@FixtureHashes)) <> 9
    OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) j
        WHERE j.[type] <> 1 OR j.value NOT LIKE N'AQAAAA%'
            OR DATALENGTH(j.value) NOT BETWEEN 80 AND 1024)
    OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) j JOIN dbo.Account a
        ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = j.value)
    THROW 52821, 'Replace all nine placeholders with fresh independent Identity hashes.', 1;
BEGIN TRANSACTION;
DECLARE @LockResult int;
EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear = 2648)
    THROW 52822, 'Reserved fixture year already exists; clean it first.', 1;
IF EXISTS (SELECT 1 FROM dbo.Account WHERE Login LIKE N'fixture48-%')
    OR EXISTS (SELECT 1 FROM dbo.Role WHERE Name IN (N'移交验收无 invite.send', N'移交验收无 invite.respond'))
    OR EXISTS (SELECT 1 FROM dbo.Major WHERE Name = N'移交验收专业')
    THROW 52823, 'fixture48 markers already exist; run cleanup first.', 1;

DECLARE @People TABLE (N int PRIMARY KEY, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS, Id bigint NULL);
INSERT @People (N, Login)
    SELECT CONVERT(int, [key]), CONCAT(N'fixture48-', [key]) FROM OPENJSON(@FixtureHashes);
INSERT dbo.Account (Login, DisplayName, PasswordHash, MustChangePassword, Enabled)
    SELECT p.Login, CASE p.N
        WHEN 0 THEN N'移交验收主指导' WHEN 1 THEN N'移交验收接任甲' WHEN 2 THEN N'移交验收接任乙'
        WHEN 3 THEN N'移交验收乙题主指导' WHEN 4 THEN N'移交验收等待教师'
        WHEN 5 THEN N'移交验收无邀请权教师' WHEN 6 THEN N'移交验收学生'
        WHEN 7 THEN N'移交验收停用教师' ELSE N'移交验收无响应权教师' END,
        j.value, 0, CASE WHEN p.N = 7 THEN 0 ELSE 1 END
    FROM @People p JOIN OPENJSON(@FixtureHashes) j ON CONVERT(int, j.[key]) = p.N;
UPDATE p SET Id = a.Id FROM @People p JOIN dbo.Account a ON a.Login = p.Login;

INSERT dbo.Role (Name) VALUES (N'移交验收无 invite.send'), (N'移交验收无 invite.respond');
INSERT dbo.RolePermission (RoleId, PermissionCode)
    SELECT r.Id, p.Code
    FROM dbo.Role r JOIN dbo.Permission p ON p.Code IN ('account.self', 'topic.participating')
    WHERE r.Name IN (N'移交验收无 invite.send', N'移交验收无 invite.respond');
INSERT dbo.UserRole (UserId, RoleId)
    SELECT p.Id, r.Id
    FROM @People p JOIN dbo.Role r ON r.Name = CASE p.N
        WHEN 6 THEN N'学生' WHEN 5 THEN N'移交验收无 invite.send'
        WHEN 8 THEN N'移交验收无 invite.respond' ELSE N'教师' END;
INSERT dbo.Teacher (UserId, EmployeeNo)
    SELECT Id, Login FROM @People WHERE N <> 6;
INSERT dbo.Major (Name) VALUES (N'移交验收专业');
DECLARE @Major bigint = SCOPE_IDENTITY();
INSERT dbo.Student (UserId, StudentNo, MajorId)
    SELECT Id, Login, @Major FROM @People WHERE N = 6;

INSERT dbo.Batch (SchoolYear, RegStart, RegEnd, ReviewStart, ReviewEnd, RegistrationEnabled, WishLimit)
    VALUES (2648, '20200101', '20990101', '20200101', '20990101', 1, 3);
DECLARE @Batch bigint = SCOPE_IDENTITY(),
    @Lead bigint = (SELECT Id FROM @People WHERE N = 0),
    @Joint1 bigint = (SELECT Id FROM @People WHERE N = 1),
    @Joint2 bigint = (SELECT Id FROM @People WHERE N = 2),
    @LeadB bigint = (SELECT Id FROM @People WHERE N = 3),
    @Waiting bigint = (SELECT Id FROM @People WHERE N = 4),
    @Disabled bigint = (SELECT Id FROM @People WHERE N = 7),
    @NoRespond bigint = (SELECT Id FROM @People WHERE N = 8);
INSERT dbo.Topic (BatchId, LeadId, Title, Summary, Requirements, Quota, State, PublishedAt)
    VALUES (@Batch, @Lead, N'移交验收甲题', N'简介', N'要求', 2, 'Published', '20200101'),
           (@Batch, @LeadB, N'移交验收乙题', N'简介', N'要求', 1, 'Published', '20200101'),
           (@Batch, @Lead, N'移交验收自邀题', N'简介', N'要求', 1, 'Published', '20200101');
DECLARE @A bigint = (SELECT Id FROM dbo.Topic WHERE BatchId = @Batch AND Title = N'移交验收甲题'),
        @B bigint = (SELECT Id FROM dbo.Topic WHERE BatchId = @Batch AND Title = N'移交验收乙题'),
        @C bigint = (SELECT Id FROM dbo.Topic WHERE BatchId = @Batch AND Title = N'移交验收自邀题');
INSERT dbo.TopicMajor (TopicId, MajorId) VALUES (@A, @Major), (@B, @Major), (@C, @Major);

INSERT dbo.Invitation (TopicId, InviterId, InviteeId, State, SentAt, HandledAt)
    VALUES (@A, @Lead, @Joint1, 'Accepted', '2020-01-01T00:00:00.000', '2020-01-02T01:02:03.123'),
           (@A, @Lead, @Joint2, 'Accepted', '2020-01-01T00:00:00.000', '2020-01-02T02:00:00.000'),
           (@A, @Lead, @Waiting, 'Waiting', '2020-01-01T00:00:00.000', NULL),
           (@B, @LeadB, @Joint1, 'Accepted', '2020-01-01T00:00:00.000', '2020-01-02T03:00:00.000'),
           (@B, @LeadB, @Lead, 'Accepted', '2020-01-01T00:00:00.000', '2020-01-02T04:00:00.000'),
           (@C, @Joint1, @Lead, 'Accepted', '2020-01-01T00:00:00.000', '2020-01-02T05:00:00.000'),
           (@C, @Lead, @Disabled, 'Accepted', '2020-01-01T00:00:00.000', '2020-01-02T06:00:00.000'),
           (@C, @Lead, @NoRespond, 'Accepted', '2020-01-01T00:00:00.000', '2020-01-02T07:00:00.000');
INSERT dbo.Application (TopicId, StudentId, Statement, State, SubmittedAt, ReviewedBy, ReviewedAt, ApprovedAt)
    VALUES (@A, (SELECT Id FROM @People WHERE N = 6), N'移交验收已录取陈述', 'Approved',
        '2020-01-03T00:00:00.000', @Lead, '2020-02-02T00:00:00.000', '2020-02-02T00:00:00.000');
COMMIT TRANSACTION;
PRINT 'fixture48 ready; logins fixture48-0..8, common password is T01 in the local secrets file.';
