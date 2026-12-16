-- Deployer only. Removes only the isolated fixture48 marker rows from Graduation_Test.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' THROW 52830, 'Transfer-lead cleanup requires Graduation_Test.', 1;
BEGIN TRANSACTION;
DECLARE @LockResult int;
EXEC @LockResult = sys.sp_getapplock @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
DECLARE @Batch bigint = (SELECT Id FROM dbo.Batch WHERE SchoolYear = 2648),
        @TopicA bigint = (SELECT MIN(Id) FROM dbo.Topic WHERE Title = N'移交验收甲题'),
        @TopicB bigint = (SELECT MIN(Id) FROM dbo.Topic WHERE Title = N'移交验收乙题'),
        @TopicC bigint = (SELECT MIN(Id) FROM dbo.Topic WHERE Title = N'移交验收自邀题');
IF @Batch IS NULL AND (@TopicA IS NOT NULL OR @TopicB IS NOT NULL OR @TopicC IS NOT NULL)
    THROW 52831, 'Fixture topics exist without reserved year; cleanup stopped.', 1;
IF @Batch IS NOT NULL AND (@TopicA IS NULL OR @TopicB IS NULL OR @TopicC IS NULL)
    THROW 52832, 'Reserved year exists without all fixture topic markers; cleanup stopped.', 1;
IF @Batch IS NULL AND (EXISTS (SELECT 1 FROM dbo.Account WHERE Login LIKE N'fixture48-%')
    OR EXISTS (SELECT 1 FROM dbo.Role WHERE Name IN (N'移交验收无 invite.send', N'移交验收无 invite.respond'))
    OR EXISTS (SELECT 1 FROM dbo.Major WHERE Name = N'移交验收专业'))
    THROW 52833, 'fixture48 markers remain without reserved year; cleanup stopped.', 1;
IF @Batch IS NOT NULL
BEGIN
    IF (SELECT COUNT(*) FROM dbo.Topic WHERE BatchId = @Batch) <> 3
        OR (SELECT COUNT(*) FROM dbo.Topic WHERE Title IN (N'移交验收甲题', N'移交验收乙题', N'移交验收自邀题')) <> 3
        OR EXISTS (SELECT 1 FROM dbo.Topic WHERE Id IN (@TopicA, @TopicB, @TopicC) AND BatchId <> @Batch)
        THROW 52834, 'Reserved year contains non-fixture topics or duplicate markers; cleanup stopped.', 1;
    IF EXISTS (SELECT 1 FROM dbo.TopicMajor tm JOIN dbo.Major m ON m.Id = tm.MajorId
        WHERE m.Name = N'移交验收专业' AND tm.TopicId NOT IN (@TopicA, @TopicB, @TopicC))
        THROW 52835, 'Fixture major is referenced by another topic; cleanup stopped.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Student s JOIN dbo.Account a ON a.Id = s.UserId
        JOIN dbo.Major m ON m.Id = s.MajorId
        WHERE m.Name = N'移交验收专业' AND a.Login NOT LIKE N'fixture48-%')
        THROW 52836, 'Fixture major is referenced by another student; cleanup stopped.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Invitation i JOIN dbo.Account a ON a.Id IN (i.InviterId, i.InviteeId, i.EndedBy)
        WHERE a.Login LIKE N'fixture48-%' AND i.TopicId NOT IN (@TopicA, @TopicB, @TopicC))
        THROW 52837, 'Fixture account participates in another topic; cleanup stopped.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Topic t JOIN dbo.Account a ON a.Id IN (t.LeadId, t.WithdrawnBy)
        WHERE a.Login LIKE N'fixture48-%' AND t.Id NOT IN (@TopicA, @TopicB, @TopicC))
        THROW 52838, 'Fixture account owns or withdrew another topic; cleanup stopped.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Application ap JOIN dbo.Account a ON a.Id IN (ap.ReviewedBy, ap.ExitedBy)
        WHERE a.Login LIKE N'fixture48-%' AND ap.TopicId NOT IN (@TopicA, @TopicB, @TopicC))
        THROW 52839, 'Fixture account handled another topic application; cleanup stopped.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Application ap JOIN dbo.Student s ON s.UserId = ap.StudentId
        JOIN dbo.Account a ON a.Id = s.UserId
        WHERE a.Login LIKE N'fixture48-%' AND ap.TopicId NOT IN (@TopicA, @TopicB, @TopicC))
        THROW 52840, 'Fixture student applied to another topic; cleanup stopped.', 1;
    IF EXISTS (SELECT 1 FROM dbo.LeadTransferHistory h JOIN dbo.Account a ON a.Id IN (h.PreviousLeadId, h.NewLeadId)
        WHERE a.Login LIKE N'fixture48-%' AND h.TopicId NOT IN (@TopicA, @TopicB, @TopicC))
        THROW 52841, 'Fixture account appears in another topic transfer history; cleanup stopped.', 1;
    IF EXISTS (SELECT 1 FROM dbo.UserRole ur JOIN dbo.Role r ON r.Id = ur.RoleId JOIN dbo.Account a ON a.Id = ur.UserId
        WHERE r.Name IN (N'移交验收无 invite.send', N'移交验收无 invite.respond')
            AND a.Login NOT LIKE N'fixture48-%')
        THROW 52842, 'Fixture role is assigned to another account; cleanup stopped.', 1;
END;

IF OBJECT_ID(N'dbo.AuditLog', N'U') IS NOT NULL
BEGIN
    EXEC(N'
        DELETE l
        FROM dbo.AuditLog AS l
        JOIN dbo.Account AS a ON a.Id = l.OperatorId
        WHERE a.Login LIKE N''fixture48-%''
           OR (l.ObjectType = N''topic'' AND l.ObjectId IN
               (SELECT Id FROM dbo.Topic WHERE Title IN (N''移交验收甲题'', N''移交验收乙题'', N''移交验收自邀题'')))
           OR (l.ObjectType = N''invitation'' AND l.ObjectId IN
               (SELECT i.Id FROM dbo.Invitation i JOIN dbo.Topic t ON t.Id = i.TopicId
                WHERE t.Title IN (N''移交验收甲题'', N''移交验收乙题'', N''移交验收自邀题'')))
           OR (l.ObjectType = N''application'' AND l.ObjectId IN
               (SELECT ap.Id FROM dbo.Application ap JOIN dbo.Topic t ON t.Id = ap.TopicId
                WHERE t.Title IN (N''移交验收甲题'', N''移交验收乙题'', N''移交验收自邀题'')));
    ');
END;
DELETE h FROM dbo.LeadTransferHistory h WHERE h.TopicId IN (@TopicA, @TopicB, @TopicC);
DELETE ap FROM dbo.Application ap WHERE ap.TopicId IN (@TopicA, @TopicB, @TopicC);
DELETE i FROM dbo.Invitation i WHERE i.TopicId IN (@TopicA, @TopicB, @TopicC);
DELETE tm FROM dbo.TopicMajor tm WHERE tm.TopicId IN (@TopicA, @TopicB, @TopicC);
DELETE t FROM dbo.Topic t WHERE t.Id IN (@TopicA, @TopicB, @TopicC);
DELETE dbo.Batch WHERE Id = @Batch;
DELETE s FROM dbo.Student s JOIN dbo.Account a ON a.Id = s.UserId WHERE a.Login LIKE N'fixture48-%';
DELETE ur FROM dbo.UserRole ur JOIN dbo.Account a ON a.Id = ur.UserId WHERE a.Login LIKE N'fixture48-%';
DELETE t FROM dbo.Teacher t JOIN dbo.Account a ON a.Id = t.UserId WHERE a.Login LIKE N'fixture48-%';
DELETE dbo.Account WHERE Login LIKE N'fixture48-%';
DELETE rp FROM dbo.RolePermission rp JOIN dbo.Role r ON r.Id = rp.RoleId
    WHERE r.Name IN (N'移交验收无 invite.send', N'移交验收无 invite.respond');
DELETE dbo.Role WHERE Name IN (N'移交验收无 invite.send', N'移交验收无 invite.respond');
DELETE dbo.Major WHERE Name = N'移交验收专业';
COMMIT TRANSACTION;
PRINT 'fixture48 rows removed.';
