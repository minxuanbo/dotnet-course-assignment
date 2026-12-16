-- Read-only checklist after first deployment or an authorized restore.
IF DB_NAME() <> N'Graduation_Demo' THROW 52903, 'Wrong demo database.', 1;

SELECT DB_NAME() AS Target, snapshot_isolation_state_desc AS SnapshotIsolation
FROM sys.databases WHERE database_id = DB_ID();

SELECT r.Name, COUNT(DISTINCT ur.UserId) AS Accounts, COUNT(DISTINCT rp.PermissionCode) AS Permissions
FROM dbo.Role AS r
LEFT JOIN dbo.UserRole AS ur ON ur.RoleId = r.Id
LEFT JOIN dbo.RolePermission AS rp ON rp.RoleId = r.Id
GROUP BY r.Name;

SELECT (SELECT COUNT(*) FROM dbo.Permission) AS Permissions,
       (SELECT COUNT(*) FROM dbo.Account) AS Accounts,
       (SELECT COUNT(*) FROM dbo.Teacher) AS Teachers,
       (SELECT COUNT(*) FROM dbo.Student) AS Students,
       (SELECT COUNT(*) FROM dbo.Batch) AS Batches,
       (SELECT COUNT(*) FROM dbo.Topic) AS Topics,
       (SELECT COUNT(*) FROM dbo.Application) AS Applications,
       (SELECT COUNT(*) FROM dbo.Invitation) AS Invitations;

SELECT b.SchoolYear, b.WishLimit, b.RegistrationEnabled, b.RegStart, b.RegEnd, b.ReviewStart, b.ReviewEnd,
       t.Title, t.State, a.Login AS Lead, t.Quota, m.Name AS Major
FROM dbo.Batch AS b
JOIN dbo.Topic AS t ON t.BatchId = b.Id
JOIN dbo.Account AS a ON a.Id = t.LeadId
JOIN dbo.TopicMajor AS tm ON tm.TopicId = t.Id
JOIN dbo.Major AS m ON m.Id = tm.MajorId
ORDER BY t.Id, m.Id;

SELECT name, filter_definition FROM sys.indexes
WHERE name IN ('UX_Application_EverApproved', 'UX_Invitation_Live')
  AND is_unique = 1 AND has_filter = 1 AND is_disabled = 0;
