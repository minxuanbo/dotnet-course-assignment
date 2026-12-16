-- Run once after 035 in Graduation_Test. Bind five independently salted Identity hashes.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 51710, 'Use Graduation_Test only.', 1;

BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
    IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;

    DECLARE @People table (
        Login nvarchar(64) COLLATE Latin1_General_100_CI_AS PRIMARY KEY, DisplayName nvarchar(80),
        EmployeeNo nvarchar(32), Enabled bit, CanRespond bit,
        FixtureHash nvarchar(512) COLLATE Latin1_General_100_BIN2 NOT NULL
    );
    INSERT @People VALUES
        (N'fixture17-lead', N'邀请验收甲', N'F17-A', 1, 1, @FixtureHashLead),
        (N'fixture17-peer', N'邀请验收乙', N'F17-B', 1, 1, @FixtureHashPeer),
        (N'fixture17-disabled', N'邀请验收停用', N'F17-C', 0, 1, @FixtureHashDisabled),
        (N'fixture17-no-profile', N'邀请验收无资料', NULL, 1, 1, @FixtureHashNoProfile),
        (N'fixture17-no-permission', N'邀请验收无权限', N'F17-D', 1, 0, @FixtureHashNoPermission);

    IF (SELECT COUNT(DISTINCT FixtureHash) FROM @People) <> 5
        OR EXISTS (SELECT 1 FROM @People AS f JOIN dbo.Account AS a
                   ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = f.FixtureHash)
        THROW 51711, 'Use fresh independent hashes for #17.', 1;

    INSERT dbo.Batch (SchoolYear, RegStart, RegEnd, ReviewStart, ReviewEnd, WishLimit)
    VALUES (2217, '2217-06-01', '2217-06-02', '2217-06-02', '2217-06-03', 3);
    INSERT dbo.Major (Name) VALUES (N'邀请验收专业');
    INSERT dbo.Role (Name) VALUES (N'邀请验收教师');
    DECLARE @RoleId bigint = CONVERT(bigint, SCOPE_IDENTITY());
    INSERT dbo.RolePermission (RoleId, PermissionCode) VALUES
        (@RoleId, 'topic.publish'), (@RoleId, 'topic.participating'),
        (@RoleId, 'invite.send'), (@RoleId, 'invite.respond');
    INSERT dbo.Account (Login, DisplayName, Enabled, PasswordHash, MustChangePassword)
    SELECT Login, DisplayName, Enabled, FixtureHash, 0 FROM @People;
    INSERT dbo.Teacher (UserId, EmployeeNo)
    SELECT a.Id, f.EmployeeNo FROM @People AS f JOIN dbo.Account AS a ON a.Login = f.Login
    WHERE f.EmployeeNo IS NOT NULL;
    INSERT dbo.UserRole (UserId, RoleId)
    SELECT a.Id, @RoleId FROM @People AS f JOIN dbo.Account AS a ON a.Login = f.Login
    WHERE f.CanRespond = 1;
    COMMIT TRANSACTION;
    PRINT N'PASS #17 fixture ready.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
