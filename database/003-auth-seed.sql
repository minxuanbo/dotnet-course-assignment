
-- Password hashes are bound by the deployment runner.
IF EXISTS (SELECT 1 FROM dbo.Account)
    RETURN;

INSERT dbo.Role (Name) VALUES (N'管理员'), (N'教师'), (N'学生');

DECLARE @Permissions table (Code varchar(64), Label nvarchar(80), Admin bit, Teacher bit, Student bit);
INSERT @Permissions VALUES
    ('account.self',       N'修改本人密码', 1, 1, 1),
    ('user.read',          N'查找用户', 1, 0, 0),
    ('user.create',        N'新建用户', 1, 0, 0),
    ('user.disable',       N'停用用户', 1, 0, 0),
    ('user.enable',        N'启用用户', 1, 0, 0),
    ('user.reset',         N'重置用户密码', 1, 0, 0),
    ('role.manage',        N'维护角色', 1, 0, 0),
    ('role.grant',         N'配置角色权限', 1, 0, 0),
    ('user.grant',         N'配置用户角色', 1, 0, 0),
    ('batch.manage',       N'维护批次', 1, 0, 0),
    ('topic.publish',      N'发布课题', 0, 1, 0),
    ('topic.edit',         N'编辑课题', 0, 1, 0),
    ('topic.withdraw',     N'撤回课题', 0, 1, 0),
    ('topic.catalog',      N'浏览课题目录', 1, 0, 1),
    ('topic.participating', N'查看参与课题', 0, 1, 0),
    ('application.submit', N'提交报名', 0, 0, 1),
    ('application.withdraw', N'撤回报名', 0, 0, 1),
    ('application.mine',   N'查看本人报名', 0, 0, 1),
    ('roster.read',        N'查看课题报名名单', 0, 1, 0),
    ('review.approve',     N'审核通过', 0, 1, 0),
    ('review.reject',      N'审核不通过', 0, 1, 0),
    ('exit.record',        N'办理退出', 0, 1, 0),
    ('invite.send',        N'邀请联合指导教师', 0, 1, 0),
    ('invite.respond',     N'接受或拒绝指导邀请', 0, 1, 0),
    ('result.mine',        N'查看我的毕设', 0, 0, 1),
    ('result.advisees',    N'查看指导的学生', 0, 1, 0);

INSERT dbo.Permission (Code, Label) SELECT Code, Label FROM @Permissions;
INSERT dbo.RolePermission (RoleId, PermissionCode)
SELECT r.Id, p.Code
FROM @Permissions AS p
CROSS APPLY (VALUES (N'管理员', p.Admin), (N'教师', p.Teacher), (N'学生', p.Student)) AS mapping(RoleName, Granted)
INNER JOIN dbo.Role AS r ON r.Name = mapping.RoleName
WHERE mapping.Granted = 1;

INSERT dbo.Major (Name) VALUES (N'软件工程'), (N'计算机科学与技术');

INSERT dbo.Account (Login, DisplayName, PasswordHash, MustChangePassword)
VALUES
    (N'admin', N'系统管理员', @admin, 1 - @ReadyTestAccounts),
    (N'T01', N'陈岚', @T01, 1 - @ReadyTestAccounts),
    (N'T02', N'黄明', @T02, 1 - @ReadyTestAccounts),
    (N'T03', N'许航', @T03, 1 - @ReadyTestAccounts),
    (N'S01', N'林晓', @S01, 1 - @ReadyTestAccounts),
    (N'S02', N'周宁', @S02, 1 - @ReadyTestAccounts),
    (N'S03', N'郑悦', @S03, 1 - @ReadyTestAccounts),
    (N'S04', N'彭然', @S04, 1 - @ReadyTestAccounts),
    (N'S05', N'吴晴', @S05, 1);

INSERT dbo.UserRole (UserId, RoleId)
SELECT a.Id, r.Id
FROM dbo.Account AS a
INNER JOIN dbo.Role AS r ON r.Name = CASE LEFT(a.Login, 1)
    WHEN N'T' THEN N'教师' WHEN N'S' THEN N'学生' ELSE N'管理员' END;

INSERT dbo.Teacher (UserId, EmployeeNo)
SELECT Id, Login FROM dbo.Account WHERE Login IN (N'T01', N'T02', N'T03');

INSERT dbo.Student (UserId, StudentNo, MajorId)
SELECT a.Id, a.Login, m.Id
FROM dbo.Account AS a
INNER JOIN dbo.Major AS m ON m.Name = CASE WHEN a.Login IN (N'S01', N'S02', N'S03')
    THEN N'软件工程' ELSE N'计算机科学与技术' END
WHERE a.Login IN (N'S01', N'S02', N'S03', N'S04', N'S05');
