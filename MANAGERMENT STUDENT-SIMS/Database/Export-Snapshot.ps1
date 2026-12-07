<#
  Refreshes the data snapshot at the end of Database/SimsDb.sql from the current SimsDb database,
  so teammates get the same accounts, Permission Matrix and tuition data after they pull.

  Run it on the machine whose data is the reference, then commit and push SimsDb.sql:
      powershell -ExecutionPolicy Bypass -File ".\Database\Export-Snapshot.ps1"

  How teammates receive it: the web app runs SimsDb.sql on every start. The snapshot carries a version
  number; a database that has not applied this version yet gets it once:
    - UserTeacher, UserStudent, Payments, FeeCharges, PaymentOrders: rows are added or updated by Id (a row whose username
      is already used by another Id on that machine is skipped, never duplicated);
    - Permissions: the whole matrix is replaced by the snapshot (it is shared configuration);
    - rows that exist only on that machine are kept.
  Audit logs and password-reset links are personal to each machine and are not exported.
  If anything fails the snapshot is rolled back and the app still starts (a warning is printed).
#>
param(
    [string]$ConnectionString = 'Server=(localdb)\MSSQLLocalDB;Database=SimsDb;Integrated Security=True',
    [string]$ScriptPath = (Join-Path $PSScriptRoot 'SimsDb.sql')
)
$ErrorActionPreference = 'Stop'
$inv = [Globalization.CultureInfo]::InvariantCulture

function Q($v) { if ($v -is [DBNull] -or $null -eq $v) { return "N''" } return "N'" + ([string]$v).Replace("'", "''") + "'" }
function D($v) { if ($v -is [DBNull] -or $null -eq $v) { return 'NULL' } return "'" + ([datetime]$v).ToString('yyyy-MM-ddTHH:mm:ss.fffffff', $inv) + "'" }
function N($v) { if ($v -is [DBNull] -or $null -eq $v) { return 'NULL' } return ([decimal]$v).ToString($inv) }
function I($v) { if ($v -is [DBNull] -or $null -eq $v) { return 'NULL' } return [string][int]$v }

$connection = New-Object System.Data.SqlClient.SqlConnection $ConnectionString
$connection.Open()
function Rows([string]$sql) {
    $command = $connection.CreateCommand(); $command.CommandText = $sql
    $table = New-Object System.Data.DataTable
    $table.Load($command.ExecuteReader())
    return ,$table
}

$version = (Get-Date).ToString('yyyyMMddHHmm')
$sb = New-Object System.Text.StringBuilder
function L([string]$s) { [void]$sb.AppendLine($s) }

L "/* ---------- Data snapshot version $version (exported $((Get-Date).ToString('yyyy-MM-dd HH:mm')) by Database/Export-Snapshot.ps1) ----------"
L "   Applied once per database: new or older databases receive these accounts, the Permission Matrix and"
L "   tuition data; rows that exist only on that machine are kept. Audit logs and password-reset links are"
L "   personal to each machine and are not part of the snapshot. Do not edit by hand: re-run the script. */"
L "IF OBJECT_ID(N'dbo.SnapshotInfo', N'U') IS NULL"
L "    CREATE TABLE dbo.SnapshotInfo (Version bigint NOT NULL CONSTRAINT PK_SnapshotInfo PRIMARY KEY, AppliedAt datetime2(0) NOT NULL);"
L "GO"
L "IF NOT EXISTS (SELECT 1 FROM dbo.SnapshotInfo WHERE Version >= $version)"
L "BEGIN"
L "    SET NOCOUNT ON;"
L "    BEGIN TRY"
L "        BEGIN TRANSACTION;"

# ---- Accounts: staff (Teacher, Admin) in dbo.UserTeacher, students in dbo.UserStudent.
#      Update by Id in its own table, else insert when neither the Id nor the username is used in either table. ----
$userCount = 0
foreach ($source in @('dbo.UserTeacher', 'dbo.UserStudent')) {
    foreach ($u in (Rows "SELECT Id, Username, FullName, Email, PasswordHash, Role, DepartmentName, Status, LastLogin, RelatedEntityId FROM $source ORDER BY Id").Rows) {
        $userCount++
        $set = "Username = $(Q $u.Username), FullName = $(Q $u.FullName), Email = $(Q $u.Email), PasswordHash = $(Q $u.PasswordHash), Role = $(Q $u.Role), DepartmentName = $(Q $u.DepartmentName), Status = $(Q $u.Status), RelatedEntityId = $(Q $u.RelatedEntityId)"
        L "        IF EXISTS (SELECT 1 FROM $source WHERE Id = $($u.Id))"
        L "            UPDATE $source SET $set WHERE Id = $($u.Id) AND NOT EXISTS (SELECT 1 FROM dbo.vw_AllUsers WHERE Username = $(Q $u.Username) AND Id <> $($u.Id));"
        L "        ELSE IF NOT EXISTS (SELECT 1 FROM dbo.vw_AllUsers WHERE Id = $($u.Id) OR Username = $(Q $u.Username))"
        L "            INSERT $source (Id, Username, FullName, Email, PasswordHash, Role, DepartmentName, Status, LastLogin, RelatedEntityId) VALUES ($($u.Id), $(Q $u.Username), $(Q $u.FullName), $(Q $u.Email), $(Q $u.PasswordHash), $(Q $u.Role), $(Q $u.DepartmentName), $(Q $u.Status), $(D $u.LastLogin), $(Q $u.RelatedEntityId));"
    }
}

# ---- Permission Matrix: replaced as a whole ----
$permissions = (Rows 'SELECT RoleName, Module, Action FROM dbo.Permissions ORDER BY RoleName, Module, Action').Rows
if ($permissions.Count -gt 0) {
    L "        DELETE dbo.Permissions;"
    foreach ($p in $permissions) { L "        INSERT dbo.Permissions (RoleName, Module, Action) VALUES ($(Q $p.RoleName), $(Q $p.Module), $(Q $p.Action));" }
}

# ---- Payments (Id from the app) ----
foreach ($p in (Rows 'SELECT Id, StudentCode, SemesterName, Amount, PaidAt, Method, Note, RecordedBy FROM dbo.Payments ORDER BY Id').Rows) {
    L "        IF EXISTS (SELECT 1 FROM dbo.Payments WHERE Id = $($p.Id))"
    L "            UPDATE dbo.Payments SET StudentCode = $(Q $p.StudentCode), SemesterName = $(Q $p.SemesterName), Amount = $(N $p.Amount), PaidAt = $(D $p.PaidAt), Method = $(Q $p.Method), Note = $(Q $p.Note), RecordedBy = $(Q $p.RecordedBy) WHERE Id = $($p.Id);"
    L "        ELSE INSERT dbo.Payments (Id, StudentCode, SemesterName, Amount, PaidAt, Method, Note, RecordedBy) VALUES ($($p.Id), $(Q $p.StudentCode), $(Q $p.SemesterName), $(N $p.Amount), $(D $p.PaidAt), $(Q $p.Method), $(Q $p.Note), $(Q $p.RecordedBy));"
}

# ---- Fee charges (identity column) ----
$fees = (Rows 'SELECT Id, Name, Amount, DueDate, SemesterName, TargetType, TargetSectionCode, CreatedBy, CreatedAt FROM dbo.FeeCharges ORDER BY Id').Rows
if ($fees.Count -gt 0) {
    L "        SET IDENTITY_INSERT dbo.FeeCharges ON;"
    foreach ($f in $fees) {
        $due = "'" + ([datetime]$f.DueDate).ToString('yyyy-MM-dd', $inv) + "'"
        L "        IF EXISTS (SELECT 1 FROM dbo.FeeCharges WHERE Id = $($f.Id))"
        L "            UPDATE dbo.FeeCharges SET Name = $(Q $f.Name), Amount = $(N $f.Amount), DueDate = $due, SemesterName = $(Q $f.SemesterName), TargetType = $(Q $f.TargetType), TargetSectionCode = $(Q $f.TargetSectionCode), CreatedBy = $(Q $f.CreatedBy), CreatedAt = $(D $f.CreatedAt) WHERE Id = $($f.Id);"
        L "        ELSE INSERT dbo.FeeCharges (Id, Name, Amount, DueDate, SemesterName, TargetType, TargetSectionCode, CreatedBy, CreatedAt) VALUES ($($f.Id), $(Q $f.Name), $(N $f.Amount), $due, $(Q $f.SemesterName), $(Q $f.TargetType), $(Q $f.TargetSectionCode), $(Q $f.CreatedBy), $(D $f.CreatedAt));"
    }
    L "        SET IDENTITY_INSERT dbo.FeeCharges OFF;"
}

# ---- Online payment orders (identity column) ----
$orders = (Rows 'SELECT Id, TxnRef, StudentCode, SemesterName, Amount, Status, CreatedAt, CompletedAt, ResponseCode, TransactionNo, BankCode, PaymentId, Note FROM dbo.PaymentOrders ORDER BY Id').Rows
if ($orders.Count -gt 0) {
    L "        SET IDENTITY_INSERT dbo.PaymentOrders ON;"
    foreach ($o in $orders) {
        L "        IF NOT EXISTS (SELECT 1 FROM dbo.PaymentOrders WHERE Id = $($o.Id))"
        L "            INSERT dbo.PaymentOrders (Id, TxnRef, StudentCode, SemesterName, Amount, Status, CreatedAt, CompletedAt, ResponseCode, TransactionNo, BankCode, PaymentId, Note) VALUES ($($o.Id), $(Q $o.TxnRef), $(Q $o.StudentCode), $(Q $o.SemesterName), $(N $o.Amount), $(Q $o.Status), $(D $o.CreatedAt), $(D $o.CompletedAt), $(Q $o.ResponseCode), $(Q $o.TransactionNo), $(Q $o.BankCode), $(I $o.PaymentId), $(Q $o.Note));"
    }
    L "        SET IDENTITY_INSERT dbo.PaymentOrders OFF;"
}

L "        IF NOT EXISTS (SELECT 1 FROM dbo.AuditLogs WHERE Id = N'SNAPSHOT$version')"
L "            INSERT dbo.AuditLogs (Id, Timestamp, Username, Role, Action, EntityType, EntityId, Details, Severity, IpAddress) VALUES (N'SNAPSHOT$version', SYSDATETIME(), N'system', N'System', N'Seed', N'System', N'', N'Data snapshot $version applied', N'INFO', N'127.0.0.1');"
L "        INSERT dbo.SnapshotInfo (Version, AppliedAt) VALUES ($version, SYSDATETIME());"
L "        COMMIT TRANSACTION;"
L "        PRINT N'Data snapshot $version applied.';"
L "    END TRY"
L "    BEGIN CATCH"
L "        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;"
L "        PRINT N'Data snapshot $version was not applied: ' + ERROR_MESSAGE();"
L "    END CATCH"
L "END"
L "GO"
L ""
L "PRINT N'SimsDb ready.';"
L "GO"
$connection.Close()

# Keep everything above the data section (database + tables), replace the data section.
$existing = [IO.File]::ReadAllText($ScriptPath)
$marker = $existing.IndexOf('/* ---------- Data', [StringComparison]::Ordinal)
if ($marker -lt 0) { throw "Data section marker '/* ---------- Data' not found in $ScriptPath" }
$text = ($existing.Substring(0, $marker) + $sb.ToString()).Replace("`r`n", "`n")
[IO.File]::WriteAllText($ScriptPath, $text, (New-Object System.Text.UTF8Encoding($true)))
"Snapshot $version written: $userCount accounts, $($permissions.Count) permissions, $($fees.Count) fee charges, $($orders.Count) payment orders."
