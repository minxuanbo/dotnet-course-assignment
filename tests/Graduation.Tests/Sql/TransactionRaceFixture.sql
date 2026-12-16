-- Test deployer only, after 080. Run all three batches in one transaction.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'Graduation_Test' OR @@TRANCOUNT = 0 THROW 52300, 'Test deployment transaction required.', 1;
DECLARE @LockResult int;
EXEC @LockResult = sys.sp_getapplock @Resource='Graduation.Write.v1', @LockMode='Exclusive',
    @LockOwner='Transaction', @DbPrincipal='public', @LockTimeout=3000;
IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear IN (2223,2323,2423))
    THROW 52301, 'Reserved years already in use.', 1;

-- Two teachers, ten boundary students and five different students per round.
DECLARE @People TABLE (N int PRIMARY KEY, Login nvarchar(64) COLLATE Latin1_General_100_CI_AS,
    Id bigint, Hash nvarchar(512) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE);
INSERT @People(N,Login,Hash)
    SELECT CONVERT(int,[key]),CONCAT('fixture23-', [key]),value FROM OPENJSON(@FixtureHashes);
IF @@ROWCOUNT <> 512 OR EXISTS (SELECT 1 FROM @People WHERE N NOT BETWEEN 0 AND 511)
    OR EXISTS (SELECT 1 FROM @People p JOIN dbo.Account a ON a.PasswordHash COLLATE Latin1_General_100_BIN2 = p.Hash)
    THROW 52302, 'Expected 512 independent Identity hashes.', 1;

INSERT dbo.Account(Login,DisplayName,PasswordHash,MustChangePassword)
    SELECT Login,CONCAT(IIF(N<2,N'竞态教师',N'竞态学生'),N),Hash,0 FROM @People;
UPDATE p SET Id=a.Id FROM @People p JOIN dbo.Account a ON a.Login=p.Login;
INSERT dbo.UserRole(UserId,RoleId)
    SELECT p.Id,r.Id FROM @People p JOIN dbo.Role r ON r.Name=IIF(p.N<2,N'教师',N'学生');
IF @@ROWCOUNT <> 512 THROW 52303, 'Missing roles.', 1;
INSERT dbo.Teacher(UserId,EmployeeNo) SELECT Id,Login FROM @People WHERE N<2;
INSERT dbo.Major(Name) VALUES(N'竞态验收专业');
DECLARE @Major bigint=SCOPE_IDENTITY(), @Lead bigint=(SELECT Id FROM @People WHERE N=0),
        @Joint bigint=(SELECT Id FROM @People WHERE N=1);
INSERT dbo.Student(UserId,StudentNo,MajorId) SELECT Id,Login,@Major FROM @People WHERE N>=2;
INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
    VALUES (2223,'20200101','20990101','20200101','20990101',1,3),
           (2323,'20200101','20990101','20200101','20990101',1,3),
           (2423,'20200101','20200201','20200101','20990101',1,3);

DECLARE @Topics TABLE (R int, Label char(1), Id bigint, PRIMARY KEY(R,Label));
INSERT @Topics(R,Label)
    SELECT p.N,v.Label FROM @People p CROSS JOIN (VALUES ('A'),('B'),('C'),('D'),('E'),('F'),('G')) v(Label)
    WHERE p.N BETWEEN 1 AND 100;
INSERT @Topics(R,Label) VALUES (0,'A'),(0,'B'),(0,'C'),(0,'D'),(0,'E'),(0,'F'),
    (0,'G'),(0,'H'),(0,'I'),(0,'J'),(0,'K'),(0,'L');
INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
    SELECT b.Id,IIF(t.R>0 AND t.Label='B',@Joint,@Lead),CONCAT(N'R23-',t.R,'-',t.Label),
           N'简介',N'要求',IIF(t.R=0 AND t.Label='I',2,1),'Published','20200101'
    FROM @Topics t JOIN dbo.Batch b ON b.SchoolYear=CASE
        WHEN t.R=0 AND t.Label IN ('D','E') THEN 2323 WHEN t.R=0 AND t.Label='F' THEN 2423 ELSE 2223 END;
UPDATE x SET Id=t.Id FROM @Topics x JOIN dbo.Topic t ON t.Title=CONCAT(N'R23-',x.R,'-',x.Label)
    JOIN dbo.Batch b ON b.Id=t.BatchId AND b.SchoolYear IN (2223,2323,2423);
INSERT dbo.TopicMajor(TopicId,MajorId) SELECT Id,@Major FROM @Topics;
INSERT dbo.Invitation(TopicId,InviterId,InviteeId,State,SentAt,HandledAt)
    SELECT Id,@Lead,@Joint,'Accepted','20200101','20200102' FROM @Topics WHERE Label IN ('C','L');

-- A/B dual approval, C last seat, D double click, E + F/G wish limit.
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
    SELECT t.Id,p.Id,N'竞态验收','Pending','20200102'
    FROM @Topics t JOIN (VALUES ('A',0),('B',0),('C',1),('C',2),('E',4)) v(Label,S) ON v.Label=t.Label
    JOIN @People p ON p.N=12+5*(t.R-1)+v.S WHERE t.R>0;
-- Round 0: B forces CK_App_Close after A changes. F is already full after the deadline.
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
    SELECT t.Id,p.Id,N'边界验收','Pending',IIF(t.Label='B','20980101','20200102')
    FROM @Topics t JOIN (VALUES ('A',2),('B',2),('C',3),('D',3),('G',7),('H',8),('I',9),('L',10),('L',11))
        v(Label,N) ON v.Label=t.Label JOIN @People p ON p.N=v.N WHERE t.R=0;
INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt)
    SELECT t.Id,p.Id,N'截止验收','Approved','20200102',@Lead,'20200103','20200103'
    FROM @Topics t CROSS JOIN @People p WHERE t.R=0 AND t.Label='F' AND p.N=5;
GO
-- Restricted observation only. No statements, credentials or unrelated row details.
CREATE PROCEDURE dbo.Race23Snapshot @Round int
AS
BEGIN
    SET NOCOUNT ON;
    IF DB_NAME() <> N'Graduation_Test' OR @Round NOT BETWEEN 0 AND 100 THROW 52300, 'Invalid test scope.', 1;
    DECLARE @Prefix nvarchar(20)=CONCAT(N'R23-',@Round,'-'),
            @First int=IIF(@Round=0,2,12+5*(@Round-1));
    SELECT (SELECT
        (SELECT Id FROM dbo.Account WHERE Login='fixture23-0') AS Lead,
        (SELECT Id FROM dbo.Account WHERE Login='fixture23-1') AS Joint,
        (SELECT Id FROM dbo.Major WHERE Name=N'竞态验收专业') AS Major,
        (SELECT a.Id,(SELECT COUNT(*) FROM dbo.Application app JOIN dbo.Topic t ON t.Id=app.TopicId
            JOIN dbo.Batch b ON b.Id=t.BatchId WHERE app.StudentId=a.Id AND b.SchoolYear=2223 AND app.State='Pending') AS Pending
            FROM dbo.Account a WHERE a.Login LIKE 'fixture23-%'
            AND TRY_CONVERT(int,SUBSTRING(a.Login,11,10)) BETWEEN @First AND @First+IIF(@Round=0,9,4)
            ORDER BY TRY_CONVERT(int,SUBSTRING(a.Login,11,10)) FOR JSON PATH) AS Students,
        (SELECT t.Id,RIGHT(t.Title,1) AS Label,b.SchoolYear,b.WishLimit,t.State,t.Quota,t.LeadId,
            CONVERT(varchar(16),t.RV,2) AS RV,ISNULL(c.Approved,0) AS Approved,
            (SELECT a.Id,a.StudentId,a.State,CONVERT(varchar(16),a.RV,2) AS RV,
                a.ReviewedBy,a.ApprovedAt,a.ClosedAt,a.CloseReason,a.TriggerId,a.ExitedBy,a.ExitedAt,
                (SELECT COUNT(*) FROM dbo.Application h WHERE h.StudentId=a.StudentId AND h.ApprovedAt IS NOT NULL) AS History
             FROM dbo.Application a JOIN dbo.Account s ON s.Id=a.StudentId AND s.Login LIKE 'fixture23-%'
             WHERE a.TopicId=t.Id ORDER BY a.Id FOR JSON PATH) AS Apps,
            (SELECT i.Id,i.State,CONVERT(varchar(16),i.RV,2) AS RV
             FROM dbo.Invitation i WHERE i.TopicId=t.Id AND i.InviteeId=(SELECT Id FROM dbo.Account WHERE Login='fixture23-1')
             ORDER BY i.Id FOR JSON PATH) AS Invites
         FROM dbo.Topic t JOIN dbo.Batch b ON b.Id=t.BatchId LEFT JOIN dbo.TopicCounts c ON c.TopicId=t.Id
         WHERE b.SchoolYear IN (2223,2323,2423) AND t.Title LIKE @Prefix+N'_'
         ORDER BY t.Title FOR JSON PATH) AS Topics,
        (SELECT COUNT(*) FROM dbo.Topic t LEFT JOIN dbo.Teacher x ON x.UserId=t.LeadId
         LEFT JOIN dbo.TopicCounts c ON c.TopicId=t.Id
         WHERE x.UserId IS NULL OR c.Approved>t.Quota OR (t.State='Withdrawn' AND c.Approved>0)
            OR EXISTS (SELECT 1 FROM dbo.Invitation i WHERE i.TopicId=t.Id AND i.InviteeId=t.LeadId AND i.State='Accepted'))
            AS Violations
        FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
END;
GO
IF DB_NAME() <> N'Graduation_Test' OR @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL
    OR @AppLogin IN (N'dbo',N'guest',N'public') THROW 52304, 'Dedicated test application user required.', 1;
DECLARE @Name nvarchar(258)=QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.Race23Snapshot TO '+@Name+N';');
