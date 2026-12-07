# SIMS database (SQL Server LocalDB)

## What is stored where

| SQL Server database `SimsDb` | App_Data CSV files (unchanged) |
|---|---|
| `Users` (sign-in accounts, password hashes) | students, faculties (lecturer profiles) |
| `Roles`, `Permissions` (Permission Matrix) | courses, majors, curriculum, semesters |
| `PasswordResetTokens` | class sections, registration periods, enrollments |
| `Payments` (tuition payments), `FeeCharges` | grades, attendance, attendance sessions |
| `PaymentOrders` (online payment attempts) | assignments, submissions, course materials |
| `AuditLogs` (system log) | notifications |

Rows are linked to CSV data by code: `Users.RelatedEntityId` = StudentCode / FacultyCode,
`Payments.StudentCode`, `FeeCharges.TargetSectionCode` = SectionCode.

## First run (any machine)

Nothing to do by hand. On start the web app runs `Database/SimsDb.sql` against
`ConnectionStrings:SimsDb` (appsettings.json, default `(localdb)\MSSQLLocalDB`, database `SimsDb`):

- creates the database and any missing table;
- applies the **data snapshot** at the end of the script once per snapshot version (see below).

Running it again (every start) never duplicates data.
Needs SQL Server Express LocalDB (installed with Visual Studio's "ASP.NET and web development" workload).
If the app stops at start with "SQL Server LocalDB could not be reached", run `SqlLocalDB start MSSQLLocalDB`
in PowerShell (or `SqlLocalDB stop MSSQLLocalDB` first, then start) and press F5 again.

To look at the data: SSMS → connect to `(localdb)\MSSQLLocalDB` → Databases → `SimsDb`.

## Sharing data with the team

Each machine has its own LocalDB, so SQL data does not travel with git by itself. The snapshot does:

1. On the machine whose data is the reference, run (from the project folder):
   ```powershell
   powershell -ExecutionPolicy Bypass -File ".\Database\Export-Snapshot.ps1"
   ```
   It rewrites the data section of `Database/SimsDb.sql` with the current accounts, Permission Matrix,
   payments, fee charges and payment orders, under a new version number.
2. Commit and push `Database/SimsDb.sql` (plus `App_Data` if CSV data or uploads changed).
3. Teammates pull and press F5. Their database receives that version once:
   - accounts, payments, fees, payment orders are added or updated by Id; an account whose username is
     already used by another Id on that machine is skipped (never duplicated);
   - the Permission Matrix is replaced by the snapshot;
   - rows that exist only on their machine are kept;
   - if anything fails the snapshot is rolled back and the app still starts.

Not shared on purpose: the audit log and password-reset links (personal to each machine), and
`App_Data/DataProtectionKeys` (sign-in cookie keys of that machine).

Shared through git: `App_Data/*.csv` (academic data) and `App_Data/avatars`, `App_Data/uploads`
(profile pictures, assignment attachments, submissions, materials).

## Notes for the team

- Code: `Backend/Data/SqlDatabase.cs` (connection, error mapping, startup script runner) and
  `Backend/Repositories/SqlRepositories.cs` (one class per table group). Services and controllers use the
  same interfaces as before (`IUserRepository`, `IAuditLogRepository`, `IPermissionContext`, `IPaymentContext`, ...).
  CSV storage code is in `Backend/DataCSV`.
- Database errors reach the pages as the messages the app already shows: a duplicate or conflicting value
  becomes a validation message; an unreachable database becomes "could not save, try again".
