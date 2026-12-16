-- Run only in Graduation_Test as the deployer after 030-topics.sql and #03 ready accounts.
-- Bind four independently salted Identity hashes (nvarchar(512)) for the #10 test accounts.
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> N'Graduation_Test'
    THROW 51410, 'Run the #10 fixture only in Graduation_Test.', 1;

BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;

    DECLARE @Publishers table (Login nvarchar(64) COLLATE Latin1_General_100_CI_AS PRIMARY KEY,
        DisplayName nvarchar(80), HasProfile bit, CanPublish bit,
        FixtureHash nvarchar(512) COLLATE Latin1_General_100_BIN2 NOT NULL);
    INSERT @Publishers VALUES
        (N'fixture10-lead', N'发布验收教师甲', 1, 1, @FixtureHashLead),
        (N'fixture10-other', N'发布验收教师乙', 1, 1, @FixtureHashOther),
        (N'fixture10-no-profile', N'发布验收无教师资料', 0, 1, @FixtureHashNoProfile),
        (N'fixture10-no-permission', N'发布验收无发布权限', 1, 0, @FixtureHashNoPermission);

    IF (SELECT COUNT(DISTINCT FixtureHash) FROM @Publishers) <> 4
        OR EXISTS (SELECT 1 FROM @Publishers AS f JOIN dbo.Account AS a
                   ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = f.FixtureHash AND a.Login <> f.Login)
        THROW 51411, 'Use independently salted hashes for each fixture account.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.Account WHERE Login = N'fixture10-lead')
    BEGIN
        IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear = 2210)
            THROW 51412, 'Batch year 2210 is reserved for #10 and already exists.', 1;

        INSERT dbo.Batch (SchoolYear, RegStart, RegEnd, ReviewStart, ReviewEnd, WishLimit)
        VALUES (2210, '2210-06-01', '2210-06-02', '2210-06-02', '2210-06-03', 3);

        INSERT dbo.Major (Name) VALUES (N'发布验收专业甲'), (N'发布验收专业乙');
        INSERT dbo.Role (Name) VALUES (N'课题发布验收');
        DECLARE @RoleId bigint = CONVERT(bigint, SCOPE_IDENTITY());
        INSERT dbo.RolePermission (RoleId, PermissionCode) VALUES (@RoleId, 'topic.publish');

        INSERT dbo.Account (Login, DisplayName, PasswordHash, MustChangePassword)
        SELECT Login, DisplayName, FixtureHash, 0 FROM @Publishers;
        INSERT dbo.Teacher (UserId, EmployeeNo)
        SELECT a.Id, a.Login FROM dbo.Account AS a
        INNER JOIN @Publishers AS fixture ON fixture.Login = a.Login AND fixture.HasProfile = 1;
        INSERT dbo.UserRole (UserId, RoleId)
        SELECT a.Id, @RoleId FROM dbo.Account AS a
        INNER JOIN @Publishers AS fixture ON fixture.Login = a.Login AND fixture.CanPublish = 1;
    END
    ELSE
        UPDATE a SET PasswordHash = fixture.FixtureHash, SessionVersion = SessionVersion + 1
        FROM dbo.Account AS a INNER JOIN @Publishers AS fixture ON fixture.Login = a.Login
        WHERE a.PasswordHash COLLATE Latin1_General_100_BIN2 <> fixture.FixtureHash;

    COMMIT TRANSACTION;
    PRINT N'PASS #10 fixture ready.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
