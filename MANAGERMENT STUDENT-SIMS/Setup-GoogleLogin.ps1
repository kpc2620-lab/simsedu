<#
  Turns on "Sign in with Google" on this machine.

  The Google ClientId / ClientSecret are secrets: they are NOT in the repository. Ask the project owner for them
  (privately, e.g. in a direct message), then run from this folder:
      powershell -ExecutionPolicy Bypass -File ".\Setup-GoogleLogin.ps1"
  The values are stored with "dotnet user-secrets" (in your Windows profile, outside the project), so they are never
  committed. Restart the web app (F5) afterwards.

  Google side (done once by the project owner in Google Cloud Console → APIs & Services → Credentials / OAuth consent screen):
    - Authorized redirect URI: https://localhost:7100/signin-google
    - While the consent screen is in "Testing", add every teammate's Gmail address under "Test users".
  SIMS side: a Google sign-in only works when that Gmail address is the e-mail of an active SIMS account.
#>
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$clientId = (Read-Host 'Google ClientId').Trim()
$secure = Read-Host 'Google ClientSecret' -AsSecureString
$clientSecret = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
if (-not $clientId -or -not $clientSecret) { throw 'Both ClientId and ClientSecret are required.' }

dotnet user-secrets set "Authentication:Google:ClientId" $clientId | Out-Null
dotnet user-secrets set "Authentication:Google:ClientSecret" $clientSecret | Out-Null
$clientSecret = $null

$names = dotnet user-secrets list | ForEach-Object { ($_ -split ' = ')[0] }
if ($names -contains 'Authentication:Google:ClientId' -and $names -contains 'Authentication:Google:ClientSecret') {
    'Google sign-in is configured on this machine. Press F5 to restart the web app.'
} else {
    throw 'The values were not saved. Run the script from the MANAGERMENT STUDENT-SIMS project folder.'
}
