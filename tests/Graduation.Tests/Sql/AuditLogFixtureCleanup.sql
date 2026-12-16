-- Run only in Graduation_Test after capturing the test evidence.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 51912, 'Graduation_Test only.', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @Lock int;
    EXEC @Lock=sys.sp_getapplock @Resource='Graduation.Write.v1',@LockMode='Exclusive',@LockOwner='Transaction',@DbPrincipal='public',@LockTimeout=3000;
    IF @Lock<0 THROW 51001,'Graduation write lock unavailable.',1;
    IF EXISTS (SELECT 1 FROM dbo.Account WHERE Login LIKE N'fixture41-%')
    BEGIN
        DECLARE @BatchId bigint = (SELECT Id FROM dbo.Batch WHERE SchoolYear=2441);
        DELETE l FROM dbo.AuditLog l JOIN dbo.Account a ON a.Id=l.OperatorId WHERE a.Login LIKE N'fixture41-%';
        DELETE ap FROM dbo.Application ap JOIN dbo.Topic t ON t.Id=ap.TopicId WHERE t.BatchId=@BatchId;
        DELETE tm FROM dbo.TopicMajor tm JOIN dbo.Topic t ON t.Id=tm.TopicId WHERE t.BatchId=@BatchId;
        DELETE FROM dbo.Invitation WHERE TopicId IN (SELECT Id FROM dbo.Topic WHERE BatchId=@BatchId);
        DELETE FROM dbo.Topic WHERE BatchId=@BatchId;
        DELETE FROM dbo.Batch WHERE Id=@BatchId;
        DELETE ur FROM dbo.UserRole ur JOIN dbo.Account a ON a.Id=ur.UserId WHERE a.Login LIKE N'fixture41-%';
        DELETE rp FROM dbo.RolePermission rp JOIN dbo.Role r ON r.Id=rp.RoleId WHERE r.Name LIKE N'fixture41-%';
        DELETE r FROM dbo.Role r WHERE r.Name LIKE N'fixture41-%';
        DELETE s FROM dbo.Student s JOIN dbo.Account a ON a.Id=s.UserId WHERE a.Login LIKE N'fixture41-%';
        DELETE t FROM dbo.Teacher t JOIN dbo.Account a ON a.Id=t.UserId WHERE a.Login LIKE N'fixture41-%';
        DELETE FROM dbo.Account WHERE Login LIKE N'fixture41-%';
        DELETE FROM dbo.Major WHERE Name=N'fixture41-验收专业';
    END;
    COMMIT TRANSACTION;
    PRINT N'PASS #41 fixture cleanup.';
END TRY
BEGIN CATCH
    IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
