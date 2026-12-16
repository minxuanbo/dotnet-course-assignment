-- Apply 104-result-release.sql first; for an existing database also redeploy 040, 050 and 080.
-- Deploy once in Graduation_Test. @FixtureHashes is eight fresh hashes for the configured test password.
-- @FixtureHashes is a JSON array of eight independently salted hashes for the configured test password.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 52200, 'Test database only.', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Account WHERE Login LIKE N'fixture44-%')
        THROW 52201, 'fixture44 accounts already exist. Reuse them.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE Code = 'result.publish')
        THROW 52202, 'Deploy database/104-result-release.sql before this fixture.', 1;
    IF (SELECT COUNT(DISTINCT value COLLATE Latin1_General_100_BIN2) FROM OPENJSON(@FixtureHashes)) <> 8
       OR EXISTS (SELECT 1 FROM OPENJSON(@FixtureHashes) AS j JOIN dbo.Account AS a
                  ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = j.value)
        THROW 52203, 'Use eight fresh, independent hashes.', 1;

    DECLARE @People TABLE (N int PRIMARY KEY, Suffix nvarchar(20) COLLATE Latin1_General_100_CI_AS,
        Name nvarchar(40), UserId bigint);
    INSERT @People (N, Suffix, Name) VALUES
        (0, N'admin', N'公布验收管理'),
        (1, N'clerk', N'公布验收批次助理'),
        (2, N'teacher', N'公布验收教师'),
        (3, N'a', N'公布验收学生甲'),
        (4, N'b', N'公布验收学生乙'),
        (5, N'c', N'公布验收学生丙'),
        (6, N'd', N'公布验收学生丁'),
        (7, N'e', N'公布验收学生戊');
    INSERT dbo.Account (Login, DisplayName, PasswordHash, MustChangePassword)
        SELECT N'fixture44-' + p.Suffix, p.Name, j.value, 0
        FROM @People AS p JOIN OPENJSON(@FixtureHashes) AS j ON p.N = CONVERT(int, j.[key]);
    UPDATE p SET UserId = a.Id
        FROM @People AS p JOIN dbo.Account AS a ON a.Login = N'fixture44-' + p.Suffix;
    INSERT dbo.Teacher (UserId, EmployeeNo)
        SELECT UserId, N'fixture44-' + Suffix FROM @People WHERE N = 2;
    INSERT dbo.Student (UserId, StudentNo, MajorId)
        SELECT p.UserId, N'fixture44-' + p.Suffix, (SELECT TOP (1) Id FROM dbo.Major ORDER BY Id)
        FROM @People AS p WHERE p.N >= 3;

    INSERT dbo.Role (Name) VALUES
        (N'公布44管理'), (N'公布44批次助理'), (N'公布44教师'), (N'公布44学生');
    INSERT dbo.RolePermission (RoleId, PermissionCode)
        SELECT r.Id, p.Code
        FROM dbo.Role AS r JOIN dbo.Permission AS p ON
            (r.Name = N'公布44管理' AND p.Code IN ('account.self', 'batch.manage', 'result.publish'))
            OR (r.Name = N'公布44批次助理' AND p.Code IN ('account.self', 'batch.manage'))
            OR (r.Name = N'公布44教师' AND p.Code IN
                ('account.self', 'topic.publish', 'topic.participating', 'topic.edit', 'topic.withdraw',
                 'roster.read', 'review.approve', 'review.reject', 'exit.record'))
            OR (r.Name = N'公布44学生' AND p.Code IN
                ('account.self', 'topic.catalog', 'application.mine', 'application.submit',
                 'application.withdraw', 'result.mine'));
    INSERT dbo.UserRole (UserId, RoleId)
        SELECT p.UserId, r.Id
        FROM @People AS p JOIN dbo.Role AS r ON
            (p.N = 0 AND r.Name = N'公布44管理')
            OR (p.N = 1 AND r.Name = N'公布44批次助理')
            OR (p.N = 2 AND r.Name = N'公布44教师')
            OR (p.N >= 3 AND r.Name = N'公布44学生');
    COMMIT TRANSACTION;
    PRINT N'PASS #44 fixture ready.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
