-- Deployer only, after 065. One fresh decade per run. Never reuse or reset a cohort.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() COLLATE Latin1_General_100_BIN2 <> N'Graduation_Test'
    THROW 52500, 'Graduation_Test only.', 1;
IF @FirstYear IS NULL OR @FirstYear NOT BETWEEN 2500 AND 9980 OR @FirstYear % 10 <> 0
    THROW 52501, 'Choose an unused decade starting at 2500 or later.', 1;
IF @FixtureHashes IS NULL OR ISJSON(@FixtureHashes, ARRAY) <> 1
    THROW 52502, 'Expected an array of hashes.', 1;
IF (SELECT COUNT(*) FROM OPENJSON(@FixtureHashes)) <> 121
   OR (SELECT COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2)
       FROM OPENJSON(@FixtureHashes) WHERE type=1 AND LEN(value) BETWEEN 80 AND 512) <> 121
   OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) j JOIN dbo.Account a
              ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = j.value)
    THROW 52503, 'Supply 121 independent hashes.', 1;

DECLARE @Prefix nvarchar(24) = CONCAT(N'fixture25-',@FirstYear,N'-');
DECLARE @Digit TABLE (N int PRIMARY KEY);
INSERT @Digit VALUES (0),(1),(2),(3),(4),(5),(6),(7),(8),(9);
DECLARE @People TABLE (N int PRIMARY KEY, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS);
INSERT @People SELECT CONVERT(int,[key]),CONCAT(@Prefix,[key]) FROM OPENJSON(@FixtureHashes);

BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear BETWEEN @FirstYear AND @FirstYear+9)
        THROW 52504, 'Reserved years already in use.', 1;

    -- 0 teaches, 1..20 submit via HTTPS, 21..120 provide the initial population.
    INSERT dbo.Account(Login,DisplayName,PasswordHash,Enabled,MustChangePassword)
        SELECT p.Login,CONCAT(N'性能样本',p.N),j.value,IIF(p.N BETWEEN 1 AND 20,1,0),0
        FROM @People p JOIN OPENJSON(@FixtureHashes) j ON p.N=CONVERT(int,j.[key]);
    INSERT dbo.Major(Name) VALUES (CONCAT(N'性能样本专业',@FirstYear));
    DECLARE @Major bigint = SCOPE_IDENTITY();
    DECLARE @Lead bigint = (SELECT Id FROM dbo.Account WHERE Login=CONCAT(@Prefix,0));
    INSERT dbo.Teacher(UserId,EmployeeNo) VALUES (@Lead,CONCAT(@Prefix,0));
    INSERT dbo.Student(UserId,StudentNo,MajorId)
        SELECT a.Id,p.Login,@Major FROM @People p JOIN dbo.Account a ON a.Login=p.Login WHERE p.N>0;
    INSERT dbo.Role(Name) VALUES (CONCAT(N'性能样本学生',@FirstYear));
    DECLARE @Role bigint = SCOPE_IDENTITY();
    INSERT dbo.RolePermission(RoleId,PermissionCode)
        VALUES (@Role,'topic.catalog'),(@Role,'application.submit'),(@Role,'application.mine');
    INSERT dbo.UserRole(UserId,RoleId)
        SELECT a.Id,@Role FROM @People p JOIN dbo.Account a ON a.Login=p.Login WHERE p.N BETWEEN 1 AND 20;

    INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
        SELECT @FirstYear+N,'20200101','20990101','20200101','20990101',1,11 FROM @Digit;
    INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
        SELECT b.Id,@Lead,CONCAT(@Prefix,b.SchoolYear,N'-',x.N,y.N),N'性能验收',N'提交个人陈述',
               30,'Published','20200101'
        FROM dbo.Batch b CROSS JOIN @Digit x CROSS JOIN @Digit y
        WHERE b.SchoolYear BETWEEN @FirstYear AND @FirstYear+9;
    IF @@ROWCOUNT <> 1000 THROW 52505, 'Expected 1000 topics.', 1;
    INSERT dbo.TopicMajor(TopicId,MajorId) SELECT Id,@Major FROM dbo.Topic WHERE LeadId=@Lead;

    -- Ten pending students per topic, ten choices per background student per year (< 11).
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
        SELECT t.Id,a.Id,N'样本陈述','Pending','20200102'
        FROM dbo.Topic t CROSS JOIN @Digit d
        JOIN @People p ON p.N=21+(TRY_CONVERT(int,RIGHT(t.Title,2))+d.N)%100
        JOIN dbo.Account a ON a.Login=p.Login
        WHERE t.LeadId=@Lead;
    IF @@ROWCOUNT <> 10000 THROW 52506, 'Expected 10000 applications.', 1;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
