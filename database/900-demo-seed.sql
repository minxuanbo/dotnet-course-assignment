-- Run last in the deployment transaction. Never reset an existing rehearsal.
IF DB_NAME() <> N'Graduation_Demo'
    THROW 52900, 'Demo seed requires Graduation_Demo.', 1;
IF EXISTS (SELECT 1 FROM dbo.Batch WHERE SchoolYear = 2026)
    RETURN;
IF EXISTS (SELECT 1 FROM dbo.Batch)
    THROW 52901, 'Unexpected data in demo database.', 1;

DECLARE @Now datetime2(7) = SYSUTCDATETIME();
INSERT dbo.Batch (SchoolYear, RegStart, RegEnd, ReviewStart, ReviewEnd, RegistrationEnabled, WishLimit)
VALUES (2026, DATEADD(day,-1,@Now), DATEADD(day,1,@Now), DATEADD(day,1,@Now), DATEADD(day,3,@Now), 1, 3);
DECLARE @BatchId bigint = SCOPE_IDENTITY();

INSERT dbo.Topic (BatchId, LeadId, Title, Summary, Requirements, Quota, State, PublishedAt)
VALUES
    (@BatchId, (SELECT UserId FROM dbo.Teacher WHERE EmployeeNo = N'T03'),
     N'实验室预约数据分析', N'分析实验室预约时段和设备使用率，提出排班建议。', N'掌握 SQL 查询和基础统计。', 2, 'Published', @Now),
    (@BatchId, (SELECT UserId FROM dbo.Teacher WHERE EmployeeNo = N'T02'),
     N'图书借阅趋势分析', N'分析图书借阅量的季节变化和分类趋势。', N'掌握数据清洗和图表制作。', 1, 'Published', @Now);

INSERT dbo.TopicMajor (TopicId, MajorId)
SELECT t.Id, m.Id FROM dbo.Topic AS t CROSS JOIN dbo.Major AS m
WHERE t.BatchId = @BatchId AND m.Name IN (N'软件工程', N'计算机科学与技术');
IF @@ROWCOUNT <> 4 THROW 52902, 'Expected two majors per topic.', 1;
