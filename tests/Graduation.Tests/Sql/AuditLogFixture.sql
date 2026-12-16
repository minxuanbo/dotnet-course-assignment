-- Run once in Graduation_Test after 001, 101 and the scripts listed in #41.
-- Supply @FixtureHashes as a JSON array of five fresh, independently salted ASP.NET Identity hashes.
-- The accounts, roles, batch, topic and applications use only the fixture41- namespace.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 51910, 'Graduation_Test only.', 1;
IF ISNULL(ISJSON(@FixtureHashes, ARRAY),0) <> 1
 OR (SELECT COUNT(*) FROM OPENJSON(@FixtureHashes)) <> 5
 OR (SELECT COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2) FROM OPENJSON(@FixtureHashes)) <> 5
 OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) j JOIN dbo.Account a
            ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = j.value)
 OR EXISTS (SELECT 1 FROM dbo.Account WHERE Login LIKE N'fixture41-%')
 THROW 51911, 'Use five fresh hashes and a clean fixture41 namespace.', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @Lock int;
    EXEC @Lock=sys.sp_getapplock @Resource='Graduation.Write.v1',@LockMode='Exclusive',@LockOwner='Transaction',@DbPrincipal='public',@LockTimeout=3000;
    IF @Lock<0 THROW 51001,'Graduation write lock unavailable.',1;
    DECLARE @People table(N int PRIMARY KEY,Login nvarchar(64) COLLATE Latin1_General_100_CI_AS,Id bigint);
    INSERT @People(N,Login) SELECT CONVERT(int,[key]),CONCAT(N'fixture41-',CHOOSE(CONVERT(int,[key])+1,N'reader',N'business',N'admin',N'teacher',N'student')) FROM OPENJSON(@FixtureHashes);
    INSERT dbo.Account(Login,DisplayName,PasswordHash,MustChangePassword)
      SELECT p.Login,CHOOSE(p.N+1,N'审计只读验收',N'审计业务权限验收',N'审计管理员验收',N'审计教师验收',N'审计学生验收'),j.value,0
      FROM @People p JOIN OPENJSON(@FixtureHashes) j ON p.N=CONVERT(int,j.[key]);
    UPDATE p SET Id=a.Id FROM @People p JOIN dbo.Account a ON a.Login=p.Login;
    INSERT dbo.Major(Name) VALUES(N'fixture41-验收专业');
    DECLARE @Major bigint=SCOPE_IDENTITY();
    INSERT dbo.Teacher(UserId,EmployeeNo) SELECT Id,N'fixture41-teacher' FROM @People WHERE N=3;
    INSERT dbo.Student(UserId,StudentNo,MajorId) SELECT Id,N'fixture41-student',@Major FROM @People WHERE N=4;
    INSERT dbo.Role(Name) VALUES(N'fixture41-reader'),(N'fixture41-business'),(N'fixture41-teacher'),(N'fixture41-student');
    INSERT dbo.RolePermission(RoleId,PermissionCode)
      SELECT r.Id,p.Code FROM dbo.Role r JOIN dbo.Permission p ON
       (r.Name=N'fixture41-reader' AND p.Code='audit.read') OR
       (r.Name=N'fixture41-business' AND p.Code='topic.catalog') OR
       (r.Name=N'fixture41-teacher' AND p.Code IN ('topic.publish','topic.participating','topic.edit','topic.withdraw','roster.read','review.reject','review.approve','exit.record')) OR
       (r.Name=N'fixture41-student' AND p.Code IN ('topic.catalog','application.mine','application.submit','application.withdraw'));
    INSERT dbo.UserRole(UserId,RoleId)
      SELECT x.Id,r.Id FROM @People x JOIN dbo.Role r
        ON r.Name COLLATE Latin1_General_100_CI_AS=x.Login WHERE x.N<>2;
    INSERT dbo.UserRole(UserId,RoleId)
      SELECT p.Id,r.Id FROM @People p CROSS JOIN dbo.Role r WHERE p.N=2 AND r.Name=N'管理员';
    INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
      VALUES(2441,'20200101','20990101','20200101','20990101',1,3);
    DECLARE @Batch bigint=SCOPE_IDENTITY();
    INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
      SELECT @Batch,Id,N'fixture41-独立课题',N'隔离夹具',N'隔离夹具',3,'Published',SYSUTCDATETIME() FROM @People WHERE N=3;
    DECLARE @Topic bigint=SCOPE_IDENTITY();
    INSERT dbo.TopicMajor(TopicId,MajorId) VALUES(@Topic,@Major);
    INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
      SELECT @Topic,Id,N'fixture41-陈述夹具','Pending',SYSUTCDATETIME() FROM @People WHERE N=4;
    -- Fixture seed rows exercise actual AuditLogList filtering and paging; business action evidence is produced by HTTP writes.
    INSERT dbo.AuditLog(OperatorId,ActionCode,ObjectType,ObjectId)
      SELECT Id,'account.create','account',900000000000000000+v.N FROM @People CROSS JOIN (VALUES(1),(2),(3),(4),(5),(6),(7),(8),(9),(10),(11),(12),(13),(14),(15),(16),(17),(18),(19),(20),(21),(22),(23),(24),(25)) v(N)
      WHERE Login=N'fixture41-admin';
    COMMIT TRANSACTION;
    PRINT N'PASS #41 fixture seeded.';
END TRY
BEGIN CATCH
    IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
