-- Apply after 092. For an existing database, run this migration first, then redeploy the changed
-- 040-topic-discovery.sql, 050-applications.sql and 080-my-result.sql procedures. On a clean install
-- the ordered scripts already consume the columns added by 020. Bind @AppLogin in the final batch.
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF COL_LENGTH('dbo.Batch', 'ResultMode') IS NULL
    ALTER TABLE dbo.Batch ADD ResultMode varchar(16) NOT NULL
        CONSTRAINT DF_Batch_ResultMode DEFAULT 'Immediate';
IF COL_LENGTH('dbo.Batch', 'ResultsPublishedAt') IS NULL
    ALTER TABLE dbo.Batch ADD ResultsPublishedAt datetime2(3) NULL;
IF COL_LENGTH('dbo.Batch', 'ResultsPublishedBy') IS NULL
    ALTER TABLE dbo.Batch ADD ResultsPublishedBy bigint NULL;
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Batch_ResultsPublishedBy')
    ALTER TABLE dbo.Batch ADD CONSTRAINT FK_Batch_ResultsPublishedBy
        FOREIGN KEY (ResultsPublishedBy) REFERENCES dbo.Account(Id);
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_Batch_ResultPublication')
    ALTER TABLE dbo.Batch ADD CONSTRAINT CK_Batch_ResultPublication CHECK
        (ResultMode IN ('Immediate','AfterReview') AND
         ((ResultsPublishedAt IS NULL AND ResultsPublishedBy IS NULL) OR
          (ResultMode = 'AfterReview' AND ResultsPublishedAt IS NOT NULL AND ResultsPublishedBy IS NOT NULL)));

IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE Code = 'result.publish')
    INSERT dbo.Permission (Code, Label) VALUES ('result.publish', N'公布批次结果');
INSERT dbo.RolePermission (RoleId, PermissionCode)
    SELECT r.Id, 'result.publish' FROM dbo.Role r
    WHERE r.Name = N'管理员' AND NOT EXISTS
        (SELECT 1 FROM dbo.RolePermission rp WHERE rp.RoleId = r.Id AND rp.PermissionCode = 'result.publish');
COMMIT TRANSACTION;
GO
CREATE OR ALTER PROCEDURE dbo.ResultReleaseRead
    @UserId bigint, @SessionVersion int, @SchoolYear smallint = NULL, @Offset bigint = 0, @PageSize int = 20
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON; SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        IF NOT EXISTS (SELECT 1 FROM dbo.Account a JOIN dbo.EffectivePermission p ON p.UserId=a.Id
            WHERE a.Id=@UserId AND a.Enabled=1 AND a.MustChangePassword=0 AND a.SessionVersion=@SessionVersion
              AND p.PermissionCode='result.publish') THROW 52440, 'Result release access denied.', 1;
        DECLARE @Now datetime2(7)=SYSUTCDATETIME();
        SELECT COUNT(*) FROM dbo.Batch WHERE @SchoolYear IS NULL OR SchoolYear=@SchoolYear;
        SELECT b.Id,b.SchoolYear,b.ReviewStart,b.ReviewEnd,w.ReviewState,b.ResultMode,
               b.ResultsPublishedAt,p.DisplayName,b.RV
        FROM dbo.Batch b CROSS APPLY dbo.BatchWindowState(@Now,b.RegistrationEnabled,b.RegStart,b.RegEnd,b.ReviewStart,b.ReviewEnd) w
        LEFT JOIN dbo.Account p ON p.Id=b.ResultsPublishedBy
        WHERE @SchoolYear IS NULL OR b.SchoolYear=@SchoolYear
        ORDER BY b.SchoolYear DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
        COMMIT TRANSACTION;
    END TRY BEGIN CATCH IF XACT_STATE()<>0 ROLLBACK TRANSACTION; THROW; END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.ResultReleaseSetMode
    @UserId bigint,@SessionVersion int,@BatchId bigint,@Version binary(8),@ResultMode varchar(16)
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON; SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @Lock int;
        EXEC @Lock=sys.sp_getapplock @Resource='Graduation.Write.v1',@LockMode='Exclusive',@LockOwner='Transaction',@DbPrincipal='public',@LockTimeout=3000;
        IF @Lock<0 THROW 51001,'Graduation write lock unavailable.',1;
        IF NOT EXISTS (SELECT 1 FROM dbo.Account a JOIN dbo.EffectivePermission p ON p.UserId=a.Id
            WHERE a.Id=@UserId AND a.Enabled=1 AND a.MustChangePassword=0 AND a.SessionVersion=@SessionVersion
              AND p.PermissionCode='result.publish') THROW 52440,'Result release access denied.',1;
        IF @ResultMode NOT IN ('Immediate','AfterReview') THROW 52443,'Invalid result mode.',1;
        UPDATE dbo.Batch SET ResultMode=@ResultMode
        WHERE Id=@BatchId AND RV=@Version AND ResultsPublishedAt IS NULL;
        IF @@ROWCOUNT=0
        BEGIN
            IF NOT EXISTS(SELECT 1 FROM dbo.Batch WHERE Id=@BatchId) THROW 52441,'Batch not found.',1;
            IF EXISTS(SELECT 1 FROM dbo.Batch WHERE Id=@BatchId AND ResultsPublishedAt IS NOT NULL) THROW 52446,'Results already published.',1;
            THROW 52442,'Batch version changed.',1;
        END;
        COMMIT TRANSACTION;
    END TRY BEGIN CATCH IF XACT_STATE()<>0 ROLLBACK TRANSACTION; THROW; END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.ResultReleasePublish
    @UserId bigint,@SessionVersion int,@BatchId bigint,@Version binary(8)
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON; SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @Lock int;
        EXEC @Lock=sys.sp_getapplock @Resource='Graduation.Write.v1',@LockMode='Exclusive',@LockOwner='Transaction',@DbPrincipal='public',@LockTimeout=3000;
        IF @Lock<0 THROW 51001,'Graduation write lock unavailable.',1;
        IF NOT EXISTS (SELECT 1 FROM dbo.Account a JOIN dbo.EffectivePermission p ON p.UserId=a.Id
            WHERE a.Id=@UserId AND a.Enabled=1 AND a.MustChangePassword=0 AND a.SessionVersion=@SessionVersion
              AND p.PermissionCode='result.publish') THROW 52440,'Result release access denied.',1;
        DECLARE @Now datetime2(7)=SYSUTCDATETIME(),@Mode varchar(16),@End datetime2(7),@Published datetime2(3);
        SELECT @Mode=ResultMode,@End=ReviewEnd,@Published=ResultsPublishedAt FROM dbo.Batch WHERE Id=@BatchId AND RV=@Version;
        IF @Mode IS NULL
        BEGIN
            IF NOT EXISTS(SELECT 1 FROM dbo.Batch WHERE Id=@BatchId) THROW 52441,'Batch not found.',1;
            IF EXISTS(SELECT 1 FROM dbo.Batch WHERE Id=@BatchId AND ResultsPublishedAt IS NOT NULL) THROW 52446,'Results already published.',1;
            THROW 52442,'Batch version changed.',1;
        END;
        IF @Published IS NOT NULL THROW 52446,'Results already published.',1;
        IF @Mode<>'AfterReview' THROW 52445,'Batch is not configured for release.',1;
        IF @Now<@End THROW 52444,'Review has not ended.',1;
        UPDATE dbo.Batch SET ResultsPublishedAt=CONVERT(datetime2(3),@Now),ResultsPublishedBy=@UserId
        WHERE Id=@BatchId AND RV=@Version AND ResultsPublishedAt IS NULL;
        IF @@ROWCOUNT<>1 THROW 52442,'Batch version changed.',1;
        COMMIT TRANSACTION;
    END TRY BEGIN CATCH IF XACT_STATE()<>0 ROLLBACK TRANSACTION; THROW; END CATCH;
END;
GO
IF @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL OR @AppLogin IN (N'dbo',N'guest',N'public')
    THROW 52447,'Use the dedicated application database user.',1;
DECLARE @UserName nvarchar(258)=QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.ResultReleaseRead TO '+@UserName+
 N'; GRANT EXECUTE ON OBJECT::dbo.ResultReleaseSetMode TO '+@UserName+
 N'; GRANT EXECUTE ON OBJECT::dbo.ResultReleasePublish TO '+@UserName+N';');
