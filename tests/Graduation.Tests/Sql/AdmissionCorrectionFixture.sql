-- Once after 099, deployer only. @FixtureHashes = JSON array of five independent Identity hashes.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 52610, 'Test database only.', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear IN (2243,2343))
        THROW 52611, 'Reserved years already exist.', 1;
    IF (SELECT COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2) FROM OPENJSON(@FixtureHashes)) <> 5
       OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) j JOIN dbo.Account a
                  ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = j.value)
        THROW 52612, 'Use five independent hashes.', 1;

    DECLARE @People TABLE (N int PRIMARY KEY, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS, Id bigint);
    INSERT @People (N, Login)
    SELECT CONVERT(int,[key]), CONCAT('fixture43-', CASE CONVERT(int,[key])
        WHEN 0 THEN N'admin' WHEN 1 THEN N'teacher' WHEN 2 THEN N'student'
        WHEN 3 THEN N'exited' ELSE N'pending' END)
    FROM OPENJSON(@FixtureHashes);
    INSERT dbo.Account (Login, DisplayName, PasswordHash, MustChangePassword)
    SELECT p.Login,
           CASE p.N WHEN 0 THEN N'更正管理员' WHEN 1 THEN N'更正指导教师'
                    WHEN 2 THEN N'更正学生甲' WHEN 3 THEN N'退出对照学生' ELSE N'待补录学生' END,
           j.value, 0
    FROM @People p JOIN OPENJSON(@FixtureHashes) j ON p.N = CONVERT(int,j.[key]);
    UPDATE p SET Id = a.Id FROM @People p JOIN dbo.Account a ON a.Login = p.Login;

    INSERT dbo.Major (Name) VALUES (N'更正验收专业');
    DECLARE @Major bigint = SCOPE_IDENTITY();
    INSERT dbo.Student (UserId, StudentNo, MajorId) SELECT Id, Login, @Major FROM @People WHERE N >= 2;
    INSERT dbo.Teacher (UserId, EmployeeNo) SELECT Id, Login FROM @People WHERE N = 1;
    INSERT dbo.Role (Name) VALUES (N'更正教师验收'), (N'更正学生验收');
    INSERT dbo.RolePermission (RoleId, PermissionCode)
        SELECT r.Id, p.Code FROM dbo.Role r JOIN dbo.Permission p ON
        (r.Name = N'更正教师验收' AND p.Code IN ('topic.participating','roster.read','review.approve','review.reject','exit.record','result.advisees'))
        OR (r.Name = N'更正学生验收' AND p.Code IN ('topic.catalog','application.submit','application.mine','application.withdraw','result.mine'));
    INSERT dbo.UserRole (UserId, RoleId)
        SELECT p.Id, r.Id FROM @People p JOIN dbo.Role r ON
            (p.N = 0 AND r.Name = N'管理员')
            OR (p.N = 1 AND r.Name = N'更正教师验收')
            OR (p.N >= 2 AND r.Name = N'更正学生验收');

    INSERT dbo.Batch (SchoolYear, RegStart, RegEnd, ReviewStart, ReviewEnd, RegistrationEnabled, WishLimit)
    VALUES (2243,'20200101','20990101','20200101','20990101',1,3),
           (2343,'20200101','20990101','20200101','20990101',1,3);
    DECLARE @Topics TABLE (Id bigint, Title nvarchar(120));
    INSERT dbo.Topic (BatchId, LeadId, Title, Summary, Requirements, Quota, State, PublishedAt)
        OUTPUT inserted.Id, inserted.Title INTO @Topics
        SELECT b.Id, p.Id, v.Title, N'更正验收简介', N'更正验收要求', v.Quota, 'Published', '20200101'
        FROM (VALUES (2243,N'更正验收甲',1),(2343,N'更正验收乙',2),(2343,N'更正验收新题',2)) v(Year,Title,Quota)
        JOIN dbo.Batch b ON b.SchoolYear = v.Year
        JOIN @People p ON p.N = 1;
    INSERT dbo.TopicMajor (TopicId, MajorId) SELECT Id, @Major FROM @Topics;

    DECLARE @Teacher bigint = (SELECT Id FROM @People WHERE N = 1),
            @StudentA bigint = (SELECT Id FROM @People WHERE N = 2),
            @ExitedStudent bigint = (SELECT Id FROM @People WHERE N = 3),
            @PendingStudent bigint = (SELECT Id FROM @People WHERE N = 4),
            @A bigint = (SELECT Id FROM @Topics WHERE Title = N'更正验收甲'),
            @B bigint = (SELECT Id FROM @Topics WHERE Title = N'更正验收乙');

    INSERT dbo.Application (TopicId, StudentId, Statement, State, SubmittedAt, ReviewedBy, ReviewedAt, ApprovedAt)
    VALUES (@A, @StudentA, N'fixture43 原陈述', 'Approved', '20200102', @Teacher, '20200202', '20200202');
    DECLARE @ApprovedApp bigint = SCOPE_IDENTITY();
    INSERT dbo.Application (TopicId, StudentId, Statement, State, SubmittedAt, ClosedAt, CloseCode, CloseReason, TriggerId)
    VALUES (@B, @StudentA, N'fixture43 已失效志愿', 'Invalidated', '20200103', '20200202',
            'OTHER_ACCEPTED', N'已被其他课题录取', @ApprovedApp);
    INSERT dbo.Application
        (TopicId, StudentId, Statement, State, SubmittedAt, ReviewedBy, ReviewedAt, ApprovedAt,
         ExitedBy, ExitedAt, ExitReason)
    VALUES (@A, @ExitedStudent, N'fixture43 正常退出', 'Exited', '20200102', @Teacher, '20200202', '20200202',
            @Teacher, '20200203', N'线下确认退出');
    INSERT dbo.Application (TopicId, StudentId, Statement, State, SubmittedAt)
    VALUES (@A, @PendingStudent, N'fixture43 待补录', 'Pending', '20200104');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
