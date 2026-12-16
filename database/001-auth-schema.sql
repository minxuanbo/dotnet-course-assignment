
IF OBJECT_ID(N'dbo.Account', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Account
    (
        Id bigint IDENTITY CONSTRAINT PK_Account PRIMARY KEY,
        Login nvarchar(64) COLLATE Latin1_General_100_CI_AS NOT NULL CONSTRAINT UQ_Account_Login UNIQUE,
        DisplayName nvarchar(80) NOT NULL,
        PasswordHash nvarchar(512) NOT NULL,
        Enabled bit NOT NULL CONSTRAINT DF_Account_Enabled DEFAULT 1,
        MustChangePassword bit NOT NULL CONSTRAINT DF_Account_MustChangePassword DEFAULT 1,
        SessionVersion int NOT NULL CONSTRAINT DF_Account_SessionVersion DEFAULT 1,
        RV rowversion NOT NULL,
        CONSTRAINT CK_Account_Login CHECK (LEN(TRIM(Login)) > 0 AND DATALENGTH(Login) = DATALENGTH(TRIM(Login))),
        CONSTRAINT CK_Account_DisplayName CHECK (LEN(TRIM(DisplayName)) > 0),
        CONSTRAINT CK_Account_PasswordHash CHECK (LEN(TRIM(PasswordHash)) > 0),
        CONSTRAINT CK_Account_SessionVersion CHECK (SessionVersion > 0)
    );

    CREATE TABLE dbo.Role
    (
        Id bigint IDENTITY CONSTRAINT PK_Role PRIMARY KEY,
        Name nvarchar(64) NOT NULL CONSTRAINT UQ_Role_Name UNIQUE,
        Enabled bit NOT NULL CONSTRAINT DF_Role_Enabled DEFAULT 1,
        RV rowversion NOT NULL,
        CONSTRAINT CK_Role_Name CHECK (LEN(TRIM(Name)) > 0)
    );

    CREATE TABLE dbo.Permission
    (
        Code varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT PK_Permission PRIMARY KEY,
        Label nvarchar(80) NOT NULL,
        CONSTRAINT CK_Permission_Label CHECK (LEN(TRIM(Label)) > 0)
    );

    CREATE TABLE dbo.UserRole
    (
        UserId bigint NOT NULL CONSTRAINT FK_UserRole_Account REFERENCES dbo.Account(Id),
        RoleId bigint NOT NULL CONSTRAINT FK_UserRole_Role REFERENCES dbo.Role(Id),
        CONSTRAINT PK_UserRole PRIMARY KEY (UserId, RoleId)
    );
    CREATE INDEX IX_UserRole_RoleId_UserId ON dbo.UserRole (RoleId, UserId);

    CREATE TABLE dbo.RolePermission
    (
        RoleId bigint NOT NULL CONSTRAINT FK_RolePermission_Role REFERENCES dbo.Role(Id),
        PermissionCode varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL
            CONSTRAINT FK_RolePermission_Permission REFERENCES dbo.Permission(Code),
        CONSTRAINT PK_RolePermission PRIMARY KEY (RoleId, PermissionCode)
    );

    CREATE TABLE dbo.Major
    (
        Id bigint IDENTITY CONSTRAINT PK_Major PRIMARY KEY,
        Name nvarchar(80) NOT NULL CONSTRAINT UQ_Major_Name UNIQUE,
        CONSTRAINT CK_Major_Name CHECK (LEN(TRIM(Name)) > 0)
    );

    CREATE TABLE dbo.Teacher
    (
        UserId bigint NOT NULL CONSTRAINT PK_Teacher PRIMARY KEY
            CONSTRAINT FK_Teacher_Account REFERENCES dbo.Account(Id),
        EmployeeNo nvarchar(32) NOT NULL CONSTRAINT UQ_Teacher_EmployeeNo UNIQUE,
        CONSTRAINT CK_Teacher_EmployeeNo CHECK (LEN(TRIM(EmployeeNo)) > 0)
    );

    CREATE TABLE dbo.Student
    (
        UserId bigint NOT NULL CONSTRAINT PK_Student PRIMARY KEY
            CONSTRAINT FK_Student_Account REFERENCES dbo.Account(Id),
        StudentNo nvarchar(32) NOT NULL CONSTRAINT UQ_Student_StudentNo UNIQUE,
        MajorId bigint NOT NULL CONSTRAINT FK_Student_Major REFERENCES dbo.Major(Id),
        CONSTRAINT CK_Student_StudentNo CHECK (LEN(TRIM(StudentNo)) > 0)
    );
END;

IF OBJECT_ID(N'dbo.AuditLog', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AuditLog
    (
        Id bigint IDENTITY CONSTRAINT PK_AuditLog PRIMARY KEY,
        OperatorId bigint NOT NULL CONSTRAINT FK_AuditLog_Operator REFERENCES dbo.Account(Id),
        OccurredAt datetime2(3) NOT NULL CONSTRAINT DF_AuditLog_OccurredAt DEFAULT SYSUTCDATETIME(),
        ActionCode varchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL,
        ObjectType varchar(24) COLLATE Latin1_General_100_BIN2 NOT NULL,
        ObjectId bigint NOT NULL
    );
    CREATE INDEX IX_AuditLog_OccurredAt ON dbo.AuditLog (OccurredAt DESC, Id DESC)
        INCLUDE (OperatorId, ActionCode, ObjectType, ObjectId);
    CREATE INDEX IX_AuditLog_Object ON dbo.AuditLog (ObjectType, ObjectId, OccurredAt DESC, Id DESC);
END;
