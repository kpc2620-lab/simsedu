<#
  Points this machine's SIMS at the team's shared SQL Server database (e.g. Azure SQL), so everyone reads and
  writes the same accounts, Permission Matrix, tuition payments and audit log.

  Ask the project owner for: server name, database name, user name and password (privately: they are secrets).
  Run from this folder:
      powershell -ExecutionPolicy Bypass -File ".\Setup-SharedDatabase.ps1"
  Go back to the local database (LocalDB) at any time:
      powershell -ExecutionPolicy Bypass -File ".\Setup-SharedDatabase.ps1" -UseLocal

  The connection string (with the password) is saved with "dotnet user-secrets" in your Windows profile,
  outside the project, so it is never committed. Press F5 afterwards.
#>
param([switch]$UseLocal)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

if ($UseLocal) {
    dotnet user-secrets remove "ConnectionStrings:SimsDb" | Out-Null
    'This machine now uses the local database again ((localdb)\MSSQLLocalDB, SimsDb from appsettings.json). Press F5.'
    return
}

$server = (Read-Host 'Server (e.g. sims-team.database.windows.net)').Trim()
$database = (Read-Host 'Database name (e.g. SimsDb)').Trim()
$user = (Read-Host 'SQL user name').Trim()
$secure = Read-Host 'SQL password' -AsSecureString
$password = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
if (-not $server -or -not $database -or -not $user -or -not $password) { throw 'Server, database, user and password are all required.' }
if ($server -notmatch ',\d+$' -and $server -notmatch '^tcp:') { $server = "tcp:$server,1433" }

$builder = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
$builder['Server'] = $server
$builder['Database'] = $database
$builder['User ID'] = $user
$builder['Password'] = $password
$builder['Encrypt'] = $true
$builder['TrustServerCertificate'] = $false
$builder['Connect Timeout'] = 30
$connectionString = $builder.ConnectionString
$password = $null

'Testing the connection...'
$connection = New-Object System.Data.SqlClient.SqlConnection $connectionString
try { $connection.Open(); $connection.Close(); 'Connection OK.' }
catch {
    $message = $_.Exception.Message
    if ($message -match 'not allowed to access the server|firewall') {
        throw "The server firewall blocks this computer. Ask the owner to add your IP address in Azure portal > SQL server > Networking. ($message)"
    }
    throw "Could not connect: $message"
}

dotnet user-secrets set "ConnectionStrings:SimsDb" $connectionString | Out-Null
$connectionString = $null
'Saved. This machine now uses the shared database. Press F5 to run the web app.'
