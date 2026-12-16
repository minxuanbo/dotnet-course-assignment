-- Read-only, for the deployment coordinator before and after --access-sql.
IF DB_NAME() <> N'Graduation_Test' THROW 52400, 'Test database only.', 1;
WITH Topics AS (
    SELECT t.Id,t.RV FROM dbo.Topic t JOIN dbo.Batch b ON b.Id=t.BatchId WHERE b.SchoolYear=2224
), Records AS (
    SELECT 'Topic' AS Kind,Id,RV FROM Topics
    UNION ALL SELECT 'Invitation',i.Id,i.RV FROM dbo.Invitation i JOIN Topics t ON t.Id=i.TopicId
    UNION ALL SELECT 'Application',a.Id,a.RV FROM dbo.Application a JOIN Topics t ON t.Id=a.TopicId
)
SELECT Kind,COUNT(*) AS RowsFound,
       CONVERT(varchar(64),HASHBYTES('SHA2_256',STRING_AGG(CONVERT(varchar(16),RV,2),'') WITHIN GROUP (ORDER BY Id)),2) AS Digest
FROM Records GROUP BY Kind ORDER BY Kind;
