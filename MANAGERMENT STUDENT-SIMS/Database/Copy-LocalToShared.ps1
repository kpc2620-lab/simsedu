<#
  One-time move of the data in this machine's local SimsDb (LocalDB) into the team's shared database.

  Order:
    1. Setup-SharedDatabase.ps1 (this machine now points at the shared database);
    2. press F5 once: the app creates the tables in the shared database;
    3. run this script from the project folder:
         powershell -ExecutionPolicy Bypass -File ".\Database\Copy-LocalToShared.ps1"

  It copies accounts, the Permission Matrix, password-reset links, tuition payments, fee charges, payment orders
  and the whole audit log. Rows whose key already exists in the shared database are left as they are, so running
  it twice copies nothing twice. Nothing in the local database is changed.
#>
param(
    [string]$Source = 'Server=(localdb)\MSSQLLocalDB;Database=SimsDb;Integrated Security=True',
    [string]$Target
)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
if (-not $Target) {
    $line = dotnet user-secrets list | Where-Object { $_ -like 'ConnectionStrings:SimsDb = *' } | Select-Object -First 1
    if (-not $line) { throw 'No shared database is configured. Run Setup-SharedDatabase.ps1 first.' }
    $Target = $line.Substring('ConnectionStrings:SimsDb = '.Length)
}

$src = New-Object System.Data.SqlClient.SqlConnection $Source
$dst = New-Object System.Data.SqlClient.SqlConnection $Target
$src.Open(); $dst.Open()

# Table, key columns, identity column (or $null). Order respects the foreign keys (Users before PasswordResetTokens).
$tables = @(
    @{ Name = 'UserTeacher';         Key = @('Id');                          Identity = $null },
    @{ Name = 'UserStudent';         Key = @('Id');                          Identity = $null },
    @{ Name = 'Permissions';         Key = @('RoleName','Module','Action');  Identity = $null },
    @{ Name = 'PasswordResetTokens'; Key = @('Id');                          Identity = 'Id' },
    @{ Name = 'Payments';            Key = @('Id');                          Identity = $null },
    @{ Name = 'FeeCharges';          Key = @('Id');                          Identity = 'Id' },
    @{ Name = 'PaymentOrders';       Key = @('Id');                          Identity = 'Id' },
    @{ Name = 'AuditLogs';           Key = @('Id');                          Identity = 'Seq' }
)

foreach ($t in $tables) {
    $read = $src.CreateCommand(); $read.CommandText = "SELECT * FROM dbo.$($t.Name)"
    $rows = New-Object System.Data.DataTable; $rows.Load($read.ExecuteReader())
    $columns = @($rows.Columns | ForEach-Object { $_.ColumnName } | Where-Object { $_ -ne $t.Identity -or $t.Name -ne 'AuditLogs' })
    $copied = 0; $skipped = 0
    $tx = $dst.BeginTransaction()
    try {
        if ($t.Identity -and $t.Name -ne 'AuditLogs') {
            $on = $dst.CreateCommand(); $on.Transaction = $tx; $on.CommandText = "SET IDENTITY_INSERT dbo.$($t.Name) ON"; [void]$on.ExecuteNonQuery()
        }
        foreach ($row in $rows.Rows) {
            $cmd = $dst.CreateCommand(); $cmd.Transaction = $tx
            $where = ($t.Key | ForEach-Object { "[$_] = @k_$_" }) -join ' AND '
            # Accounts: Id and username must be free in BOTH account tables of the shared database.
            $lookIn = "dbo.$($t.Name)"
            if ($t.Name -like 'User*') { $where = "($where) OR Username = @c_Username"; $lookIn = 'dbo.vw_AllUsers' }
            $cols = ($columns | ForEach-Object { "[$_]" }) -join ', '
            $vals = ($columns | ForEach-Object { "@c_$_" }) -join ', '
            $cmd.CommandText = "IF NOT EXISTS (SELECT 1 FROM $lookIn WHERE $where) INSERT dbo.$($t.Name) ($cols) VALUES ($vals)"
            foreach ($k in $t.Key) { [void]$cmd.Parameters.AddWithValue("@k_$k", $row[$k]) }
            foreach ($c in $columns) { [void]$cmd.Parameters.AddWithValue("@c_$c", $row[$c]) }
            if ($cmd.ExecuteNonQuery() -gt 0) { $copied++ } else { $skipped++ }
        }
        if ($t.Identity -and $t.Name -ne 'AuditLogs') {
            $off = $dst.CreateCommand(); $off.Transaction = $tx; $off.CommandText = "SET IDENTITY_INSERT dbo.$($t.Name) OFF"; [void]$off.ExecuteNonQuery()
        }
        $tx.Commit()
    }
    catch { $tx.Rollback(); throw "Copying $($t.Name) failed, nothing of that table was copied: $($_.Exception.Message)" }
    "{0,-20} copied {1,5}, already there {2,5}" -f $t.Name, $copied, $skipped
}
$src.Close(); $dst.Close()
'Done. Everyone using the shared database now sees this data.'
