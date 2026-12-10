<#
.SYNOPSIS
  Deploys the Teams chat forwarder (Power Automate) and the Outlook rule that files its mail.

.DESCRIPTION
  1. Checks prerequisites (pac CLI, pac auth profile, Teams + Office 365 Outlook connections).
  2. Renders the flow templates in .\src into .\out\build (recipient, limits, backfill schedule).
  3. Packs the solution with `pac solution pack` and imports it with `pac solution import`.
  4. Creates the Outlook folder (if missing) and a server-side rule that moves "*[Teams]" mail into it.

  Flows in the solution:
    - Teams chat forwarder        : emails every new chat message (chats with <= MaxMembers members).
    - Teams chat backfill (run once): emails the last BackfillDays days of history. Deployed switched
                                     OFF unless -Backfill is given; with -Backfill it fires once,
                                     a few minutes after import, and any later trigger does nothing.

  Re-running the script is safe: the import overwrites the flows and an existing rule is left alone.
  Do NOT pass -Backfill a second time unless you want the history copied again (duplicates).

.EXAMPLE
  .\Deploy-TeamsChatForwarder.ps1
  Deploy/update the forwarder and create the Outlook rule.

.EXAMPLE
  .\Deploy-TeamsChatForwarder.ps1 -Backfill -BackfillDays 90
  Same, and copy the last 90 days of chat history once.

.EXAMPLE
  .\Deploy-TeamsChatForwarder.ps1 -PackOnly
  Validate and build out\TeamsChatForwarder.zip without importing or touching Outlook.
#>
[CmdletBinding()]
param(
  # Address the flows mail to. Default: primary SMTP address of the Outlook profile.
  [string]$Recipient,
  # Chats with more members than this are skipped.
  [ValidateRange(1, 10000)][int]$MaxMembers = 25,
  # Copy chat history once, a few minutes after import.
  [switch]$Backfill,
  # How many days of history the backfill copies.
  [ValidateRange(1, 3650)][int]$BackfillDays = 90,
  # Windows time zone used for the "Sent" time in backfilled mail.
  [string]$TimeZone = 'Pacific Standard Time',
  # Outlook folder (top level of the mailbox) the rule moves mail into.
  [string]$FolderName = 'Teams',
  # Power Platform environment (URL or ID). Default: the pac auth profile's environment.
  [string]$Environment,
  # Build and validate only: no import, no Outlook changes.
  [switch]$PackOnly,
  # Skip creating the Outlook folder/rule.
  [switch]$SkipOutlookRule
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$Root        = $PSScriptRoot
$OutDir      = Join-Path $Root 'out'
$BuildDir    = Join-Path $OutDir 'build'
$ZipPath     = Join-Path $OutDir 'TeamsChatForwarder.zip'
$Settings    = Join-Path $OutDir 'settings.json'
$SubjectTag  = '[Teams]'
$RuleName    = 'Teams chats -> Teams folder'
$TeamsRef    = 'dp_sharedteams_chatforwarder'
$OutlookRef  = 'dp_sharedoffice365_chatforwarder'

function Write-Step([string]$msg) { Write-Host "`n==> $msg" -ForegroundColor Cyan }
function Write-Ok([string]$msg)   { Write-Host "    $msg" -ForegroundColor Green }
function Write-Note([string]$msg) { Write-Host "    $msg" -ForegroundColor Yellow }

function Invoke-Pac {
  param([Parameter(ValueFromRemainingArguments)][string[]]$PacArgs)
  # pac may write progress to stderr; in Windows PowerShell 5.1 that must not abort the script.
  $ErrorActionPreference = 'Continue'
  $output = & pac @PacArgs 2>&1 | ForEach-Object { "$_" }
  if ($LASTEXITCODE -ne 0) { throw "pac $($PacArgs -join ' ') failed:`n$($output -join "`n")" }
  return $output
}

# First connection ID in `pac connection list` output matching the prefix and in state Connected.
function Find-ConnectionId([string[]]$Lines, [string]$Prefix) {
  foreach ($line in $Lines) {
    if ($line -match "^($Prefix-[0-9a-f-]+)\s.*\sConnected\s*$") { return $Matches[1] }
  }
  return $null
}

# Attach to a running classic Outlook only; never start it (same rule as Clippy, SPEC 1.7).
function Get-OutlookApp {
  try { return [Runtime.InteropServices.Marshal]::GetActiveObject('Outlook.Application') } catch { return $null }
}

# Assigning COM object/array properties on Outlook rule objects needs InvokeMember in PowerShell.
function Set-ComProperty($Object, [string]$Name, $Value) {
  [void]$Object.GetType().InvokeMember($Name, [Reflection.BindingFlags]::SetProperty, $null, $Object, @(, $Value))
}

# ---------------------------------------------------------------------------------------------
Write-Step 'Checking prerequisites'

if (-not (Get-Command pac -ErrorAction SilentlyContinue)) {
  throw 'Power Platform CLI (pac) not found. Install it: https://aka.ms/PowerPlatformCLI'
}
$envArgs = @()
if ($Environment) { $envArgs = @('--environment', $Environment) }

if (-not $PackOnly) {
  $who = Invoke-Pac env who @envArgs
  $envLine = $who | Where-Object { $_ -match 'Friendly Name:' } | Select-Object -First 1
  Write-Ok ("pac: " + ($who | Where-Object { $_ -match '^Connected as' } | Select-Object -First 1) + " | " + ($envLine -replace '^\s*Friendly Name:\s*', 'environment: '))
}

$outlook = $null
if (-not $Recipient -or (-not $PackOnly -and -not $SkipOutlookRule)) {
  $outlook = Get-OutlookApp
  if (-not $outlook -and -not $SkipOutlookRule -and -not $PackOnly) {
    throw 'Classic Outlook (desktop) must be running to create the rule. Start it, or use -SkipOutlookRule and create the rule by hand (see README).'
  }
}
if (-not $Recipient) {
  if (-not $outlook) { throw 'Cannot detect your address: start classic Outlook, or pass -Recipient you@example.org' }
  $Recipient = $outlook.Session.CurrentUser.AddressEntry.GetExchangeUser().PrimarySmtpAddress
}
Write-Ok "Recipient: $Recipient | max members: $MaxMembers"

# ---------------------------------------------------------------------------------------------
Write-Step 'Finding Power Automate connections'

$teamsConn = 'PACK-ONLY'; $outlookConn = 'PACK-ONLY'
if (-not $PackOnly) {
  $connections = Invoke-Pac connection list @envArgs
  $teamsConn   = Find-ConnectionId $connections 'shared-teams'
  $outlookConn = Find-ConnectionId $connections 'shared-office365'   # not shared-office365users
  $missing = @()
  if (-not $teamsConn)   { $missing += 'Microsoft Teams' }
  if (-not $outlookConn) { $missing += 'Office 365 Outlook' }
  if ($missing) {
    throw ("Missing connection(s): $($missing -join ', ').`n" +
           "Create them at https://make.powerautomate.com > Connections > + New connection (same environment), then re-run.")
  }
  Write-Ok "Teams:   $teamsConn"
  Write-Ok "Outlook: $outlookConn"
}

# ---------------------------------------------------------------------------------------------
Write-Step 'Rendering flow templates'

$now = (Get-Date).ToUniversalTime()
if ($Backfill) {
  $start = $now.AddMinutes(5)
  $tokens = @{
    '__BACKFILL_START__'  = $start.ToString('yyyy-MM-ddTHH:mm:00Z')
    '__BACKFILL_GUARD__'  = $start.AddHours(2).ToString('yyyy-MM-ddTHH:mm:00Z')
    '__BACKFILL_STATE__'  = '1'
    '__BACKFILL_STATUS__' = '2'
  }
  Write-Ok ("Backfill of $BackfillDays days scheduled for {0:HH:mm} local time" -f $start.ToLocalTime())
} else {
  # Deployed switched off; the guard is in the past so even a manual enable does nothing.
  $tokens = @{
    '__BACKFILL_START__'  = $now.AddYears(1).ToString('yyyy-MM-ddT00:00:00Z')
    '__BACKFILL_GUARD__'  = $now.AddDays(-1).ToString('yyyy-MM-ddT00:00:00Z')
    '__BACKFILL_STATE__'  = '0'
    '__BACKFILL_STATUS__' = '1'
  }
  Write-Ok 'Backfill flow deployed switched off (use -Backfill to copy history)'
}
$tokens['__RECIPIENT__']   = $Recipient
$tokens['__MAX_MEMBERS__'] = "$MaxMembers"
$tokens['__DAYS__']        = "$BackfillDays"
$tokens['__TIMEZONE__']    = $TimeZone

if (Test-Path $BuildDir) { Remove-Item $BuildDir -Recurse -Force }
New-Item -ItemType Directory -Force $BuildDir | Out-Null
Copy-Item (Join-Path $Root 'src\*') $BuildDir -Recurse

$utf8 = New-Object System.Text.UTF8Encoding($false)
foreach ($file in Get-ChildItem (Join-Path $BuildDir 'Workflows') -File) {
  $text = [IO.File]::ReadAllText($file.FullName)
  foreach ($k in $tokens.Keys) { $text = $text.Replace($k, $tokens[$k]) }
  if ($text -match '__[A-Z_]+__') { throw "Unreplaced token $($Matches[0]) in $($file.Name)" }
  if ($file.Extension -eq '.json') { $null = $text | ConvertFrom-Json }   # throws on invalid JSON
  [IO.File]::WriteAllText($file.FullName, $text, $utf8)
}
Write-Ok 'Templates rendered and validated'

# ---------------------------------------------------------------------------------------------
Write-Step 'Packing solution'
$null = Invoke-Pac solution pack --zipfile $ZipPath --folder $BuildDir --packagetype Unmanaged
Write-Ok $ZipPath

if ($PackOnly) { Write-Step 'PackOnly: done (nothing imported, Outlook untouched)'; return }

# ---------------------------------------------------------------------------------------------
Write-Step 'Importing solution'

$settingsObj = [ordered]@{
  EnvironmentVariables = @()
  ConnectionReferences = @(
    [ordered]@{ LogicalName = $TeamsRef;   ConnectionId = $teamsConn;   ConnectorId = '/providers/Microsoft.PowerApps/apis/shared_teams' },
    [ordered]@{ LogicalName = $OutlookRef; ConnectionId = $outlookConn; ConnectorId = '/providers/Microsoft.PowerApps/apis/shared_office365' }
  )
}
[IO.File]::WriteAllText($Settings, ($settingsObj | ConvertTo-Json -Depth 5), $utf8)

$importOut = Invoke-Pac solution import --path $ZipPath --settings-file $Settings --activate-plugins --force-overwrite @envArgs
$flowErr = $importOut | Where-Object { $_ -match 'error|BadRequest' }
if ($flowErr) { throw "Import reported a flow error:`n$($flowErr -join "`n")" }
Write-Ok 'Solution TeamsChatForwarder imported'

# The import can leave the forwarder switched off (Draft) without reporting an error, for example when its
# Teams trigger can't be registered. Check its real state and say how to switch it on.
$fetch = "<fetch><entity name='workflow'><attribute name='statecode'/><filter>" +
         "<condition attribute='workflowid' operator='eq' value='fe0138de-5621-476b-9664-786507bd3061'/>" +
         "</filter></entity></fetch>"
$stateOut = Invoke-Pac env fetch --xml $fetch @envArgs
if ($stateOut -match '\bActivated\b') {
  Write-Ok 'Teams chat forwarder is on'
} else {
  Write-Note 'The Teams chat forwarder is still OFF (Draft): Power Automate did not switch it on during import.'
  Write-Note 'Switch it on by hand: https://make.powerautomate.com > Solutions > TeamsChatForwarder >'
  Write-Note "'Teams chat forwarder' > Turn on. If that fails, the message there says why (often the Teams connection)."
}

# ---------------------------------------------------------------------------------------------
if ($SkipOutlookRule) {
  Write-Note "Skipped Outlook rule. Create it by hand: subject includes '$SubjectTag' -> move to '$FolderName'."
} else {
  Write-Step 'Creating Outlook folder and rule'

  $store  = $outlook.Session.DefaultStore
  $root   = $store.GetRootFolder()
  $folder = $null
  foreach ($f in $root.Folders) { if ($f.Name -eq $FolderName) { $folder = $f } }
  if (-not $folder) {
    $folder = $root.Folders.Add($FolderName)
    Write-Ok "Created folder $($folder.FolderPath)"
  } else {
    Write-Ok "Folder exists: $($folder.FolderPath)"
  }

  $rules = $store.GetRules()
  $existing = $null
  foreach ($r in $rules) { if ($r.Name -eq $RuleName) { $existing = $r } }
  if ($existing) {
    Write-Ok "Rule '$RuleName' already exists (enabled: $($existing.Enabled)); left unchanged"
  } else {
    $rule = $rules.Create($RuleName, 0)                       # 0 = olRuleReceive
    Set-ComProperty $rule.Conditions.Subject 'Text' ([object[]]@($SubjectTag))
    $rule.Conditions.Subject.Enabled = $true
    Set-ComProperty $rule.Actions.MoveToFolder 'Folder' $folder
    $rule.Actions.MoveToFolder.Enabled = $true
    $rule.Actions.Stop.Enabled = $true
    $rule.Enabled = $true
    $rules.Save($false)
    Write-Ok "Created server-side rule '$RuleName': subject contains '$SubjectTag' -> $($folder.FolderPath)"
  }
}

Write-Step 'Done'
Write-Host @"
    Next: post a message in any small Teams chat; within a minute or two
    '<sender> $SubjectTag' should appear in the '$FolderName' folder.
    Flows: https://make.powerautomate.com > Solutions > TeamsChatForwarder
"@
