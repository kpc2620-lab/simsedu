/* =====================================================================
   SIMS - SQL Server database (LocalDB): SimsDb
   Holds accounts & permissions, password-reset tokens, tuition payments,
   fee charges, online payment orders and the audit log.
   Academic data (students, lecturers, courses, sections, grades,
   attendance, materials, notifications...) stays in the App_Data CSV files and
   is linked by code (no cross-store foreign key):
     UserStudent.RelatedEntityId  -> students.csv StudentCode
     UserTeacher.RelatedEntityId  -> faculties.csv FacultyCode
     Payments/PaymentOrders.StudentCode -> students.csv StudentCode
     FeeCharges.TargetSectionCode -> classsections.csv SectionCode

   Run in SSMS on (localdb)\MSSQLLocalDB, or just start the web app:
   it runs this same script at startup.
   Safe to re-run: creates only what is missing, and each data snapshot
   is applied once per database, so it never duplicates live data.
   ===================================================================== */

IF DB_ID(N'SimsDb') IS NULL
    CREATE DATABASE SimsDb;
GO

USE SimsDb;
GO

/* ---------- 1. Accounts & permissions ---------- */

IF OBJECT_ID(N'dbo.Roles', N'U') IS NULL
CREATE TABLE dbo.Roles (
    Name            nvarchar(20)   NOT NULL CONSTRAINT PK_Roles PRIMARY KEY
);
GO

-- Accounts are kept in two tables managed separately:
--   dbo.UserTeacher : staff accounts - teachers and administrators (Role = Teacher or Admin)
--   dbo.UserStudent : student accounts (Role = Student)
-- Id is assigned by the app and is unique across both tables; so is Username (checked by the app in one transaction).
-- dbo.vw_AllUsers lists both tables together (used for sign-in, which does not know the role yet).
IF OBJECT_ID(N'dbo.UserTeacher', N'U') IS NULL
CREATE TABLE dbo.UserTeacher (
    Id              int            NOT NULL CONSTRAINT PK_UserTeacher PRIMARY KEY,
    Username        nvarchar(50)   NOT NULL,
    FullName        nvarchar(150)  NOT NULL CONSTRAINT DF_UserTeacher_FullName DEFAULT N'',
    Email           nvarchar(256)  NOT NULL CONSTRAINT DF_UserTeacher_Email DEFAULT N'',
    PasswordHash    nvarchar(512)  NOT NULL,
    Role            nvarchar(20)   NOT NULL CONSTRAINT FK_UserTeacher_Roles REFERENCES dbo.Roles(Name)
                                   CONSTRAINT CK_UserTeacher_Role CHECK (Role IN (N'Teacher', N'Admin')),
    DepartmentName  nvarchar(150)  NOT NULL CONSTRAINT DF_UserTeacher_Department DEFAULT N'',
    Status          nvarchar(20)   NOT NULL CONSTRAINT DF_UserTeacher_Status DEFAULT N'Active'
                                   CONSTRAINT CK_UserTeacher_Status CHECK (Status IN (N'Active', N'Inactive', N'Locked')),
    LastLogin       datetime2(7)   NULL,
    RelatedEntityId nvarchar(20)   NOT NULL CONSTRAINT DF_UserTeacher_Related DEFAULT N''   -- faculties.csv FacultyCode ('' for Admin)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_UserTeacher_Username' AND object_id = OBJECT_ID(N'dbo.UserTeacher'))
    CREATE UNIQUE INDEX UX_UserTeacher_Username ON dbo.UserTeacher(Username);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_UserTeacher_RelatedEntityId' AND object_id = OBJECT_ID(N'dbo.UserTeacher'))
    CREATE INDEX IX_UserTeacher_RelatedEntityId ON dbo.UserTeacher(RelatedEntityId);
GO

IF OBJECT_ID(N'dbo.UserStudent', N'U') IS NULL
CREATE TABLE dbo.UserStudent (
    Id              int            NOT NULL CONSTRAINT PK_UserStudent PRIMARY KEY,
    Username        nvarchar(50)   NOT NULL,
    FullName        nvarchar(150)  NOT NULL CONSTRAINT DF_UserStudent_FullName DEFAULT N'',
    Email           nvarchar(256)  NOT NULL CONSTRAINT DF_UserStudent_Email DEFAULT N'',
    PasswordHash    nvarchar(512)  NOT NULL,
    Role            nvarchar(20)   NOT NULL CONSTRAINT FK_UserStudent_Roles REFERENCES dbo.Roles(Name)
                                   CONSTRAINT CK_UserStudent_Role CHECK (Role = N'Student'),
    DepartmentName  nvarchar(150)  NOT NULL CONSTRAINT DF_UserStudent_Department DEFAULT N'',
    Status          nvarchar(20)   NOT NULL CONSTRAINT DF_UserStudent_Status DEFAULT N'Active'
                                   CONSTRAINT CK_UserStudent_Status CHECK (Status IN (N'Active', N'Inactive', N'Locked')),
    LastLogin       datetime2(7)   NULL,
    RelatedEntityId nvarchar(20)   NOT NULL CONSTRAINT DF_UserStudent_Related DEFAULT N''   -- students.csv StudentCode
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_UserStudent_Username' AND object_id = OBJECT_ID(N'dbo.UserStudent'))
    CREATE UNIQUE INDEX UX_UserStudent_Username ON dbo.UserStudent(Username);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_UserStudent_RelatedEntityId' AND object_id = OBJECT_ID(N'dbo.UserStudent'))
    CREATE INDEX IX_UserStudent_RelatedEntityId ON dbo.UserStudent(RelatedEntityId);
GO

CREATE OR ALTER VIEW dbo.vw_AllUsers AS
    SELECT Id, Username, FullName, Email, PasswordHash, Role, DepartmentName, Status, LastLogin, RelatedEntityId FROM dbo.UserTeacher
    UNION ALL
    SELECT Id, Username, FullName, Email, PasswordHash, Role, DepartmentName, Status, LastLogin, RelatedEntityId FROM dbo.UserStudent;
GO

IF OBJECT_ID(N'dbo.Permissions', N'U') IS NULL
CREATE TABLE dbo.Permissions (
    RoleName        nvarchar(20)   NOT NULL CONSTRAINT FK_Permissions_Roles REFERENCES dbo.Roles(Name) ON DELETE CASCADE,
    Module          nvarchar(100)  NOT NULL,
    Action          nvarchar(50)   NOT NULL,
    CONSTRAINT PK_Permissions PRIMARY KEY (RoleName, Module, Action)
);
GO

IF OBJECT_ID(N'dbo.PasswordResetTokens', N'U') IS NULL
CREATE TABLE dbo.PasswordResetTokens (
    Id              int            NOT NULL IDENTITY(1,1) CONSTRAINT PK_PasswordResetTokens PRIMARY KEY,
    UserId          int            NOT NULL,   -- Id in dbo.UserTeacher or dbo.UserStudent (the app deletes a user's tokens with the account)
    TokenHash       nvarchar(128)  NOT NULL,
    CreatedAt       datetime2(7)   NOT NULL,
    ExpiresAt       datetime2(7)   NOT NULL,
    UsedAt          datetime2(7)   NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PasswordResetTokens_TokenHash' AND object_id = OBJECT_ID(N'dbo.PasswordResetTokens'))
    CREATE INDEX IX_PasswordResetTokens_TokenHash ON dbo.PasswordResetTokens(TokenHash);
GO

/* ---------- 2. Tuition ---------- */

-- Id is assigned by the app (TuitionService), so no IDENTITY.
IF OBJECT_ID(N'dbo.Payments', N'U') IS NULL
CREATE TABLE dbo.Payments (
    Id              int            NOT NULL CONSTRAINT PK_Payments PRIMARY KEY,
    StudentCode     nvarchar(20)   NOT NULL,
    SemesterName    nvarchar(100)  NOT NULL,
    Amount          decimal(18,2)  NOT NULL,
    PaidAt          datetime2(7)   NOT NULL,
    Method          nvarchar(30)   NOT NULL CONSTRAINT DF_Payments_Method DEFAULT N'',
    Note            nvarchar(1000) NOT NULL CONSTRAINT DF_Payments_Note DEFAULT N'',
    RecordedBy      nvarchar(150)  NOT NULL CONSTRAINT DF_Payments_RecordedBy DEFAULT N''
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Payments_Student_Semester' AND object_id = OBJECT_ID(N'dbo.Payments'))
    CREATE INDEX IX_Payments_Student_Semester ON dbo.Payments(StudentCode, SemesterName);
GO

IF OBJECT_ID(N'dbo.FeeCharges', N'U') IS NULL
CREATE TABLE dbo.FeeCharges (
    Id                int            NOT NULL IDENTITY(1,1) CONSTRAINT PK_FeeCharges PRIMARY KEY,
    Name              nvarchar(150)  NOT NULL,
    Amount            decimal(18,2)  NOT NULL,
    DueDate           date           NOT NULL,
    SemesterName      nvarchar(100)  NOT NULL,
    TargetType        nvarchar(10)   NOT NULL CONSTRAINT DF_FeeCharges_Target DEFAULT N'All'
                                     CONSTRAINT CK_FeeCharges_Target CHECK (TargetType IN (N'All', N'Section')),
    TargetSectionCode nvarchar(20)   NOT NULL CONSTRAINT DF_FeeCharges_Section DEFAULT N'',
    CreatedBy         nvarchar(150)  NOT NULL CONSTRAINT DF_FeeCharges_CreatedBy DEFAULT N'',
    CreatedAt         datetime2(7)   NOT NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_FeeCharges_Semester' AND object_id = OBJECT_ID(N'dbo.FeeCharges'))
    CREATE INDEX IX_FeeCharges_Semester ON dbo.FeeCharges(SemesterName);
GO

IF OBJECT_ID(N'dbo.PaymentOrders', N'U') IS NULL
CREATE TABLE dbo.PaymentOrders (
    Id              int            NOT NULL IDENTITY(1,1) CONSTRAINT PK_PaymentOrders PRIMARY KEY,
    TxnRef          nvarchar(50)   NOT NULL,
    StudentCode     nvarchar(20)   NOT NULL,
    SemesterName    nvarchar(100)  NOT NULL,
    Amount          decimal(18,2)  NOT NULL,
    Status          nvarchar(20)   NOT NULL CONSTRAINT DF_PaymentOrders_Status DEFAULT N'Pending'
                                   CONSTRAINT CK_PaymentOrders_Status CHECK (Status IN (N'Pending', N'Paid', N'Failed', N'NeedsReview')),
    CreatedAt       datetime2(7)   NOT NULL,
    CompletedAt     datetime2(7)   NULL,
    ResponseCode    nvarchar(10)   NOT NULL CONSTRAINT DF_PaymentOrders_Response DEFAULT N'',
    TransactionNo   nvarchar(50)   NOT NULL CONSTRAINT DF_PaymentOrders_TransactionNo DEFAULT N'',
    BankCode        nvarchar(30)   NOT NULL CONSTRAINT DF_PaymentOrders_BankCode DEFAULT N'',
    PaymentId       int            NULL,
    Note            nvarchar(1000) NOT NULL CONSTRAINT DF_PaymentOrders_Note DEFAULT N''
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PaymentOrders_TxnRef' AND object_id = OBJECT_ID(N'dbo.PaymentOrders'))
    CREATE INDEX IX_PaymentOrders_TxnRef ON dbo.PaymentOrders(TxnRef);
GO

/* ---------- 3. Audit log ---------- */

IF OBJECT_ID(N'dbo.AuditLogs', N'U') IS NULL
CREATE TABLE dbo.AuditLogs (
    Seq             bigint         NOT NULL IDENTITY(1,1) CONSTRAINT PK_AuditLogs PRIMARY KEY,
    Id              nvarchar(64)   NOT NULL,
    Timestamp       datetime2(7)   NOT NULL,
    Username        nvarchar(150)  NOT NULL CONSTRAINT DF_AuditLogs_Username DEFAULT N'',
    Role            nvarchar(20)   NOT NULL CONSTRAINT DF_AuditLogs_Role DEFAULT N'',
    Action          nvarchar(100)  NOT NULL CONSTRAINT DF_AuditLogs_Action DEFAULT N'',
    EntityType      nvarchar(50)   NOT NULL CONSTRAINT DF_AuditLogs_EntityType DEFAULT N'',
    EntityId        nvarchar(150)  NOT NULL CONSTRAINT DF_AuditLogs_EntityId DEFAULT N'',
    Details         nvarchar(max)  NOT NULL CONSTRAINT DF_AuditLogs_Details DEFAULT N'',
    Severity        nvarchar(10)   NOT NULL CONSTRAINT DF_AuditLogs_Severity DEFAULT N'INFO',
    IpAddress       nvarchar(64)   NOT NULL CONSTRAINT DF_AuditLogs_Ip DEFAULT N''
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLogs_Timestamp' AND object_id = OBJECT_ID(N'dbo.AuditLogs'))
    CREATE INDEX IX_AuditLogs_Timestamp ON dbo.AuditLogs(Timestamp);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLogs_Id' AND object_id = OBJECT_ID(N'dbo.AuditLogs'))
    CREATE INDEX IX_AuditLogs_Id ON dbo.AuditLogs(Id);
GO

/* ---------- Fixed roles ---------- */
MERGE dbo.Roles AS t
USING (VALUES (N'Admin'), (N'Teacher'), (N'Student')) AS s(Name) ON t.Name = s.Name
WHEN NOT MATCHED THEN INSERT (Name) VALUES (s.Name);
GO

/* ---------- Move accounts out of the old single table dbo.Users (databases created before 25/11/2026) ----------
   Teachers and admins go to dbo.UserTeacher, students to dbo.UserStudent, with the same Id and password.
   dbo.Users is dropped only when every one of its accounts is found in the new tables; otherwise nothing changes
   and a warning is printed (the app keeps running on the new tables). */
IF OBJECT_ID(N'dbo.Users', N'U') IS NOT NULL
BEGIN
    SET NOCOUNT ON;
    BEGIN TRY
        BEGIN TRANSACTION;
        EXEC (N'
            INSERT dbo.UserTeacher (Id, Username, FullName, Email, PasswordHash, Role, DepartmentName, Status, LastLogin, RelatedEntityId)
            SELECT Id, Username, FullName, Email, PasswordHash, CASE WHEN Role = N''Admin'' THEN N''Admin'' ELSE N''Teacher'' END,
                   DepartmentName, Status, LastLogin, RelatedEntityId
            FROM dbo.Users u
            WHERE u.Role IN (N''Admin'', N''Teacher'', N''Faculty'')
              AND NOT EXISTS (SELECT 1 FROM dbo.vw_AllUsers a WHERE a.Id = u.Id OR a.Username = u.Username);
            INSERT dbo.UserStudent (Id, Username, FullName, Email, PasswordHash, Role, DepartmentName, Status, LastLogin, RelatedEntityId)
            SELECT Id, Username, FullName, Email, PasswordHash, N''Student'', DepartmentName, Status, LastLogin, RelatedEntityId
            FROM dbo.Users u
            WHERE u.Role = N''Student''
              AND NOT EXISTS (SELECT 1 FROM dbo.vw_AllUsers a WHERE a.Id = u.Id OR a.Username = u.Username);
            IF EXISTS (SELECT 1 FROM dbo.Users u
                       WHERE NOT EXISTS (SELECT 1 FROM dbo.vw_AllUsers a WHERE a.Id = u.Id AND a.Username = u.Username))
                THROW 50001, N''some accounts in dbo.Users clash with accounts already in the new tables'', 1;
            IF OBJECT_ID(N''dbo.FK_PasswordResetTokens_Users'', N''F'') IS NOT NULL
                ALTER TABLE dbo.PasswordResetTokens DROP CONSTRAINT FK_PasswordResetTokens_Users;
            DROP TABLE dbo.Users;');
        COMMIT TRANSACTION;
        PRINT N'Account split (snapshot step): dbo.Users moved to dbo.UserTeacher and dbo.UserStudent.';
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        PRINT N'Account split (snapshot step) was not applied, dbo.Users was kept: ' + ERROR_MESSAGE();
    END CATCH
END
GO


PRINT N'SimsDb ready.';
GO
