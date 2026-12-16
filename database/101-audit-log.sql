-- dbo.AuditLog and its indexes are created by 001-auth-schema.sql before any audit-writing procedure.
IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE Code = 'audit.read')
    INSERT dbo.Permission (Code, Label) VALUES ('audit.read', N'查询操作日志');
INSERT dbo.RolePermission (RoleId, PermissionCode)
SELECT r.Id, 'audit.read' FROM dbo.Role AS r
WHERE r.Name = N'管理员'
  AND NOT EXISTS (SELECT 1 FROM dbo.RolePermission AS rp WHERE rp.RoleId = r.Id AND rp.PermissionCode = 'audit.read');
GO
CREATE OR ALTER PROCEDURE dbo.AuditLogList
    @UserId bigint, @SessionVersion int, @Operator nvarchar(80) = NULL,
    @From datetime2(3) = NULL, @To datetime2(3) = NULL,
    @Action varchar(32) = NULL, @Object nvarchar(80) = NULL,
    @Page int = 1, @PageSize int = 20
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRY
        BEGIN TRANSACTION;
        EXEC dbo.RoleRequireAccess @UserId, @SessionVersion, 'audit.read';
        IF @Page IS NULL OR @Page < 1 OR @PageSize IS NULL OR @PageSize NOT IN (10, 20, 50)
            THROW 51901, 'Invalid audit page.', 1;

        DECLARE @Matches table (Id bigint PRIMARY KEY);
        INSERT @Matches
        SELECT l.Id FROM dbo.AuditLog AS l
        JOIN dbo.Account AS a ON a.Id = l.OperatorId
        WHERE (@Operator IS NULL OR CHARINDEX(@Operator, a.Login) > 0 OR CHARINDEX(@Operator, a.DisplayName) > 0)
          AND (@From IS NULL OR l.OccurredAt >= @From)
          AND (@To IS NULL OR l.OccurredAt < DATEADD(minute, 1, @To))
          AND (@Action IS NULL OR l.ActionCode = @Action)
          AND (@Object IS NULL OR CHARINDEX(@Object, CONCAT(l.ObjectType, N'#', l.ObjectId)) > 0);
        DECLARE @Total int = @@ROWCOUNT;
        DECLARE @LastPage int = CASE WHEN @Total = 0 THEN 1 ELSE 1 + (@Total - 1) / @PageSize END;
        IF @Page > @LastPage SET @Page = @LastPage;
        SELECT @Total AS Total, @Page AS Page;
        SELECT l.OccurredAt, a.Login, a.DisplayName, l.ActionCode, l.ObjectType, l.ObjectId
        FROM @Matches AS m JOIN dbo.AuditLog AS l ON l.Id = m.Id
        JOIN dbo.Account AS a ON a.Id = l.OperatorId
        ORDER BY l.OccurredAt DESC, l.Id DESC
        OFFSET (CONVERT(bigint, @Page) - 1) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY;
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
IF @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL OR @AppLogin IN (N'dbo', N'guest', N'public')
    THROW 51902, 'Use the dedicated application database user.', 1;
DECLARE @UserName nvarchar(258) = QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.AuditLogList TO ' + @UserName + N';');
