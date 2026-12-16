-- Deployer only. Removes only the isolated fixture47 marker rows from Graduation_Test.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 52710, 'Remove-joint cleanup requires Graduation_Test.', 1;
BEGIN TRANSACTION;
DECLARE @LockResult int;
EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
DECLARE @Batch bigint=(SELECT Id FROM dbo.Batch WHERE SchoolYear=2647),
    @TopicA bigint, @TopicB bigint;
SELECT @TopicA=Id FROM dbo.Topic WHERE BatchId=@Batch AND Title=N'移除联指验收甲题';
SELECT @TopicB=Id FROM dbo.Topic WHERE BatchId=@Batch AND Title=N'移除联指验收乙题';
IF @Batch IS NOT NULL AND (@TopicA IS NULL OR @TopicB IS NULL)
    THROW 52711, 'Reserved year exists without both fixture topic markers; cleanup stopped.', 1;
IF EXISTS (SELECT 1 FROM dbo.Topic WHERE BatchId=@Batch AND Id NOT IN (@TopicA,@TopicB))
    THROW 52712, 'Reserved year contains non-fixture topics; cleanup stopped.', 1;
IF EXISTS (SELECT 1 FROM dbo.TopicMajor tm JOIN dbo.Major m ON m.Id=tm.MajorId
    WHERE m.Name=N'移除联指验收专业' AND tm.TopicId NOT IN (@TopicA,@TopicB))
    THROW 52713, 'Fixture major is referenced by another topic; cleanup stopped.', 1;
IF EXISTS (SELECT 1 FROM dbo.Invitation i JOIN dbo.Account a ON a.Id IN (i.InviterId,i.InviteeId)
    WHERE a.Login LIKE N'fixture47-%' AND i.TopicId NOT IN (@TopicA,@TopicB))
    THROW 52714, 'Fixture account participates in another topic; cleanup stopped.', 1;
IF EXISTS (SELECT 1 FROM dbo.Topic t JOIN dbo.Account a ON a.Id=t.LeadId
    WHERE a.Login LIKE N'fixture47-%' AND t.Id NOT IN (@TopicA,@TopicB))
    THROW 52715, 'Fixture account owns another topic; cleanup stopped.', 1;
DELETE dbo.Application WHERE TopicId IN (@TopicA,@TopicB);
DELETE dbo.Invitation WHERE TopicId IN (@TopicA,@TopicB);
DELETE dbo.TopicMajor WHERE TopicId IN (@TopicA,@TopicB);
DELETE dbo.Topic WHERE Id IN (@TopicA,@TopicB);
DELETE dbo.Batch WHERE Id=@Batch;
DELETE l FROM dbo.AuditLog l JOIN dbo.Account a ON a.Id=l.OperatorId WHERE a.Login LIKE N'fixture47-%';
DELETE s FROM dbo.Student s JOIN dbo.Account a ON a.Id=s.UserId WHERE a.Login LIKE N'fixture47-%';
DELETE ur FROM dbo.UserRole ur JOIN dbo.Account a ON a.Id=ur.UserId WHERE a.Login LIKE N'fixture47-%';
DELETE t FROM dbo.Teacher t JOIN dbo.Account a ON a.Id=t.UserId WHERE a.Login LIKE N'fixture47-%';
DELETE dbo.Account WHERE Login LIKE N'fixture47-%';
DELETE dbo.RolePermission WHERE RoleId=(SELECT Id FROM dbo.Role WHERE Name=N'移除联指验收无 invite.send');
DELETE dbo.Role WHERE Name=N'移除联指验收无 invite.send';
DELETE dbo.Major WHERE Name=N'移除联指验收专业';
COMMIT TRANSACTION;
PRINT 'fixture47 rows removed.';
