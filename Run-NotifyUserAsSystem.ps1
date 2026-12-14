<#
.SYNOPSIS
    Runs NotifyUser.exe as SYSTEM and returns its exit code.

.DESCRIPTION
    Start from an elevated PowerShell (or as SYSTEM).

    Mode ScheduledTask (default): a temporary task is created with
    "schtasks /Create ... /RU SYSTEM /RL HIGHEST" and started with "schtasks /Run".
    The task runs a generated wrapper (task-<id>.ps1, UTF-8 with BOM) that calls
    NotifyUser.exe, checks $LASTEXITCODE and writes the code to result-<id>.txt.
    This script waits for the result, deletes the task, the wrapper and the result
    file and exits with the notification code.

    Mode PsExec: the same wrapper is started with "PsExec -accepteula -s -nobanner".

    Mode User: no elevation needed. NotifyUser.exe runs directly as the current
    user and shows the window in the current session; nothing is written to
    %ProgramData% and no task is created. When the script is started without
    administrator rights and -Mode is not given, this mode is chosen automatically.

    Security: the wrapper is executed by SYSTEM, so it lives in
    %ProgramData%\Company\NotifyUser with an explicit, non-inherited ACL
    (SYSTEM and Administrators: Full control; Users: Read & execute). The script
    refuses to use that directory (or %ProgramData%\Company) when it is a
    junction/symlink, is owned by a non-administrator, or lets non-administrators
    change its permissions, delete it or its entries. The wrapper contains a copy
    of this script taken from memory, so the original .ps1 file is never re-read
    by SYSTEM. The result file is written atomically (temporary file + rename)
    and read with retries, so an empty or partial file is never parsed.

.PARAMETER Session
    auto (default) or current. "current" is for running directly in a user
    session (-Mode User or -Worker) and is rejected for the SYSTEM launch modes.

.PARAMETER SessionId
    Explicit session id (1..65535). 0 = not set. Takes priority over -Session.

.EXAMPLE
    .\Run-NotifyUserAsSystem.ps1
    .\Run-NotifyUserAsSystem.ps1 -ConfigPath D:\notify\NotifyUser.json -SessionId 2 -TimeoutMinutes 60
    .\Run-NotifyUserAsSystem.ps1 -Mode PsExec -PsExecPath C:\Tools\PsExec64.exe
    .\Run-NotifyUserAsSystem.ps1 -Mode User                    # ordinary user, own session, no admin rights
#>
[CmdletBinding()]
param(
    # Default: NotifyUser.exe next to this script.
    [string]$ExePath = '',

    # Default: NotifyUser.json next to this script.
    [string]$ConfigPath = '',

    [ValidateSet('auto', 'current')]
    [string]$Session = 'auto',

    [ValidateRange(0, 65535)]
    [int]$SessionId = 0,

    [ValidateRange(1, 10080)]
    [int]$TimeoutMinutes = 1440,

    [ValidateSet('ScheduledTask', 'PsExec', 'User')]
    [string]$Mode = 'ScheduledTask',

    [string]$PsExecPath = 'psexec.exe',

    # Internal: run NotifyUser.exe directly in this process.
    [switch]$Worker,

    # Internal: where the worker writes the exit code.
    [string]$ResultFile = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# $PSScriptRoot is not reliable in param() defaults of Windows PowerShell 5.1.
$script:ScriptDirectory = $null
if ($MyInvocation.MyCommand.CommandType -eq 'ExternalScript') {
    $script:ScriptDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
}

if ([string]::IsNullOrWhiteSpace($ExePath) -and $null -ne $script:ScriptDirectory) {
    $ExePath = Join-Path $script:ScriptDirectory 'NotifyUser.exe'
}

if ([string]::IsNullOrWhiteSpace($ConfigPath) -and $null -ne $script:ScriptDirectory) {
    $ConfigPath = Join-Path $script:ScriptDirectory 'NotifyUser.json'
}

$script:ExitInvalidArguments = 11
$script:ExitTimeout = 13
$script:ExitFailure = 1

$script:TrustedSids = @(
    'S-1-5-18',                                                        # SYSTEM
    'S-1-5-32-544',                                                    # Administrators
    'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464', # TrustedInstaller
    'S-1-3-0'                                                          # CREATOR OWNER (inherit-only template)
)

function Resolve-FullPath([string]$Path, [string]$Name) {
    if ([string]::IsNullOrWhiteSpace($Path)) {
        throw "$Name is empty."
    }

    $expanded = [Environment]::ExpandEnvironmentVariables($Path)
    if (-not [IO.Path]::IsPathRooted($expanded)) {
        $expanded = Join-Path (Get-Location -PSProvider FileSystem).ProviderPath $expanded
    }

    return [IO.Path]::GetFullPath($expanded)
}

function Get-NotifyArguments {
    $list = @('--config', $ConfigPath, '--timeout-minutes', [string]$TimeoutMinutes)
    if ($SessionId -gt 0) {
        $list += @('--session', [string]$SessionId)
    }
    elseif ($Session -eq 'current') {
        $list += @('--session', 'current')
    }
    else {
        $list += @('--session', 'auto')
    }

    return , $list
}

function Write-ResultAtomic([string]$Path, [int]$Code) {
    $temp = '{0}.{1}.tmp' -f $Path, [guid]::NewGuid().ToString('N')
    [IO.File]::WriteAllText($temp, [string]$Code, (New-Object Text.ASCIIEncoding))
    if (Test-Path -LiteralPath $Path) {
        [IO.File]::Replace($temp, $Path, $null)
    }
    else {
        [IO.File]::Move($temp, $Path)
    }
}

function Read-Result([string]$Path, [int]$Attempts = 25) {
    for ($i = 0; $i -lt $Attempts; $i++) {
        if (Test-Path -LiteralPath $Path) {
            try {
                $text = [IO.File]::ReadAllText($Path).Trim()
                $value = 0
                if ([int]::TryParse($text, [ref]$value)) {
                    return $value
                }
            }
            catch {
                # Being replaced right now: retry.
            }
        }

        Start-Sleep -Milliseconds 200
    }

    return $null
}

# Runs NotifyUser.exe in this process and returns its exit code.
function Invoke-NotifyUserDirect {
    $code = $script:ExitFailure
    try {
        $ExePath = Resolve-FullPath $ExePath 'ExePath'
        $ConfigPath = Resolve-FullPath $ConfigPath 'ConfigPath'
        if (-not (Test-Path -LiteralPath $ExePath -PathType Leaf)) {
            throw "NotifyUser.exe not found: $ExePath"
        }

        $notifyArgs = Get-NotifyArguments
        & $ExePath @notifyArgs | Out-Host
        if ($null -eq $LASTEXITCODE) {
            throw 'NotifyUser.exe did not set $LASTEXITCODE.'
        }

        $code = [int]$LASTEXITCODE
        Write-Host "NotifyUser.exe exit code: $code"
    }
    catch {
        Write-Warning ("NotifyUser.exe could not be run: " + $_.Exception.Message)
        $code = $script:ExitFailure
    }

    return $code
}

# ------------------------------------------------------------------ worker

if ($Worker) {
    $code = Invoke-NotifyUserDirect

    if (-not [string]::IsNullOrWhiteSpace($ResultFile)) {
        try {
            Write-ResultAtomic $ResultFile $code
        }
        catch {
            Write-Warning ("Could not write the result file: " + $_.Exception.Message)
        }
    }

    exit $code
}

# ------------------------------------------------------------------ launcher

function Test-Elevated {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return ($identity.IsSystem -or $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator))
}

function Assert-Elevated {
    if (-not (Test-Elevated)) {
        throw 'Run this script from an elevated PowerShell (Administrator) or as SYSTEM, or use -Mode User.'
    }
}

function Test-TrustedSid([Security.Principal.SecurityIdentifier]$Sid) {
    return $script:TrustedSids -contains $Sid.Value
}

# Rights that let a principal replace, rename or re-permission a directory.
$script:DangerousDirectoryRights =
    [Security.AccessControl.FileSystemRights]::Delete -bor
    [Security.AccessControl.FileSystemRights]::DeleteSubdirectoriesAndFiles -bor
    [Security.AccessControl.FileSystemRights]::ChangePermissions -bor
    [Security.AccessControl.FileSystemRights]::TakeOwnership

# Rights that let a principal modify a file or put files into a directory.
$script:WriteRights =
    [Security.AccessControl.FileSystemRights]::WriteData -bor
    [Security.AccessControl.FileSystemRights]::AppendData -bor
    [Security.AccessControl.FileSystemRights]::Delete -bor
    [Security.AccessControl.FileSystemRights]::DeleteSubdirectoriesAndFiles -bor
    [Security.AccessControl.FileSystemRights]::ChangePermissions -bor
    [Security.AccessControl.FileSystemRights]::TakeOwnership

# Returns descriptions of non-administrator principals holding any of $Rights on the object itself.
function Get-UntrustedGrants([string]$Path, $Rights) {
    $acl = Get-Acl -LiteralPath $Path
    $found = @()
    $owner = $acl.GetOwner([Security.Principal.SecurityIdentifier])
    if (-not (Test-TrustedSid $owner) -or $owner.Value -eq 'S-1-3-0') {
        $found += "owner $($acl.Owner)"
    }

    foreach ($rule in $acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])) {
        if ($rule.AccessControlType -ne 'Allow') { continue }
        if ($rule.PropagationFlags -band [Security.AccessControl.PropagationFlags]::InheritOnly) { continue }
        if (Test-TrustedSid $rule.IdentityReference) { continue }
        if (($rule.FileSystemRights -band $Rights) -ne 0) {
            $found += "$($rule.IdentityReference.Value): $($rule.FileSystemRights)"
        }
    }

    return , $found
}

function New-ProtectedDirectorySecurity {
    $security = New-Object Security.AccessControl.DirectorySecurity
    $security.SetAccessRuleProtection($true, $false)
    $inherit = [Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
    $none = [Security.AccessControl.PropagationFlags]::None
    foreach ($entry in @(
            @('S-1-5-18', 'FullControl'),
            @('S-1-5-32-544', 'FullControl'),
            @('S-1-5-32-545', 'ReadAndExecute'))) {
        $sid = New-Object Security.Principal.SecurityIdentifier($entry[0])
        $rule = New-Object Security.AccessControl.FileSystemAccessRule($sid, [Security.AccessControl.FileSystemRights]$entry[1], $inherit, $none, 'Allow')
        $security.AddAccessRule($rule)
    }

    return $security
}

function Assert-NotReparsePoint([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force
    if (-not $item.PSIsContainer) {
        throw "$Path exists but is not a directory."
    }

    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "$Path is a junction/symbolic link. Remove it as an administrator and run again."
    }
}

# Creates %ProgramData%\Company\NotifyUser or verifies it, and applies the protected ACL.
function Initialize-WorkDirectory {
    $programData = [Environment]::GetFolderPath('CommonApplicationData')
    $company = Join-Path $programData 'Company'
    $product = Join-Path $company 'NotifyUser'

    if (Test-Path -LiteralPath $company) {
        Assert-NotReparsePoint $company
        $bad = Get-UntrustedGrants $company $script:DangerousDirectoryRights
        if ($bad.Count -gt 0) {
            throw "$company is controlled by non-administrators ($($bad -join '; ')). Fix its owner/ACL or remove it as an administrator."
        }
    }
    else {
        New-Item -ItemType Directory -Path $company | Out-Null
    }

    if (Test-Path -LiteralPath $product) {
        Assert-NotReparsePoint $product
        $bad = Get-UntrustedGrants $product $script:DangerousDirectoryRights
        if ($bad.Count -gt 0) {
            throw "$product is controlled by non-administrators ($($bad -join '; ')). Remove it as an administrator and run again."
        }
    }
    else {
        New-Item -ItemType Directory -Path $product | Out-Null
    }

    # Writes the DACL only (Set-Acl may also try to write the SACL and fail).
    $directoryInfo = Get-Item -LiteralPath $product -Force
    $security = New-ProtectedDirectorySecurity
    if ($null -ne $directoryInfo.PSObject.Methods['SetAccessControl']) {
        $directoryInfo.SetAccessControl($security)
    }
    else {
        [IO.FileSystemAclExtensions]::SetAccessControl($directoryInfo, $security)
    }

    $bad = Get-UntrustedGrants $product $script:WriteRights
    if ($bad.Count -gt 0) {
        throw "Could not protect $product ($($bad -join '; '))."
    }

    return $product
}

function Write-NewFile([string]$Path, [string]$Text, [Text.Encoding]$Encoding) {
    # CreateNew: never opens an object that already exists at this path.
    $stream = New-Object IO.FileStream($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $writer = New-Object IO.StreamWriter($stream, $Encoding)
        $writer.Write($Text)
        $writer.Flush()
    }
    finally {
        $stream.Dispose()
    }
}

function Format-Literal([string]$Value) {
    return "'" + $Value.Replace("'", "''") + "'"
}

function New-WrapperText([string]$ScriptText, [string]$Result) {
    $sessionValue = $Session
    $lines = @(
        '# Generated by Run-NotifyUserAsSystem.ps1. Runs as SYSTEM; deleted after the run.',
        '$ErrorActionPreference = ''Stop''',
        '$workerArgs = @{',
        "    Worker = `$true",
        "    ExePath = $(Format-Literal $ExePath)",
        "    ConfigPath = $(Format-Literal $ConfigPath)",
        "    Session = $(Format-Literal $sessionValue)",
        "    SessionId = $SessionId",
        "    TimeoutMinutes = $TimeoutMinutes",
        "    ResultFile = $(Format-Literal $Result)",
        '}',
        '& {',
        $ScriptText,
        '} @workerArgs',
        'exit $LASTEXITCODE'
    )
    return ($lines -join "`r`n")
}

function Warn-IfUserWritable([string]$Path, [string]$What) {
    try {
        foreach ($target in @($Path, (Split-Path -Parent $Path))) {
            $bad = Get-UntrustedGrants $target $script:WriteRights
            if ($bad.Count -gt 0) {
                Write-Warning "$What ($target) can be modified by non-administrators ($($bad -join '; ')). Code run by SYSTEM from there allows privilege escalation: keep it in an administrators-only folder."
                return
            }
        }
    }
    catch {
        Write-Warning "Could not check permissions of ${target}: $($_.Exception.Message)"
    }
}

function Invoke-Native([string]$File, [string[]]$Arguments, [string]$What) {
    $output = & $File @Arguments 2>&1
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        throw "$What failed with exit code $code. $($output -join ' ')"
    }
}

function Wait-TaskResult([string]$TaskName, [string]$Result) {
    $started = Get-Date
    $deadline = $started.AddMinutes($TimeoutMinutes + 5)
    $canQuery = $null -ne (Get-Command Get-ScheduledTask -ErrorAction SilentlyContinue)

    while ((Get-Date) -lt $deadline) {
        if (Test-Path -LiteralPath $Result) {
            $value = Read-Result $Result
            if ($null -ne $value) {
                return $value
            }

            throw "The result file $Result does not contain a number."
        }

        Start-Sleep -Milliseconds 500

        if ($canQuery -and ((Get-Date) - $started).TotalSeconds -gt 15) {
            $task = Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
            if ($null -ne $task -and @('Running', 'Queued') -notcontains $task.State.ToString()) {
                # The worker renames the result into place before it exits.
                $value = Read-Result $Result 10
                if ($null -ne $value) {
                    return $value
                }

                $info = Get-ScheduledTaskInfo -TaskName $TaskName -ErrorAction SilentlyContinue
                $last = 'unknown'
                if ($null -ne $info) { $last = $info.LastTaskResult }
                throw "The scheduled task finished without a result file (LastTaskResult=$last)."
            }
        }
    }

    Write-Warning "No result after $($TimeoutMinutes + 5) minutes."
    return $script:ExitTimeout
}

# ------------------------------------------------------------------ user mode

if (-not $PSBoundParameters.ContainsKey('Mode') -and -not (Test-Elevated)) {
    Write-Host 'No administrator rights: NotifyUser.exe runs as the current user in this session (-Mode User).'
    $Mode = 'User'
}

if ($Mode -eq 'User') {
    $code = Invoke-NotifyUserDirect
    Write-Host "NotifyUser result: $code"
    exit $code
}

# ------------------------------------------------------------------ SYSTEM launch

$exitCode = $script:ExitFailure
$taskName = $null
$wrapperPath = $null
$resultPath = $null

try {
    if ($Session -eq 'current' -and $SessionId -eq 0) {
        Write-Error '-Session current is only for running directly in a user session (-Mode User). Use -Session auto or -SessionId.' -ErrorAction Continue
        exit $script:ExitInvalidArguments
    }

    Assert-Elevated

    $ExePath = Resolve-FullPath $ExePath 'ExePath'
    $ConfigPath = Resolve-FullPath $ConfigPath 'ConfigPath'
    if (-not (Test-Path -LiteralPath $ExePath -PathType Leaf)) {
        throw "NotifyUser.exe not found: $ExePath"
    }

    if (-not (Test-Path -LiteralPath $ConfigPath -PathType Leaf)) {
        Write-Warning "Config not found: $ConfigPath (NotifyUser.exe will return 11)."
    }

    Warn-IfUserWritable $ExePath 'NotifyUser.exe'

    $workDirectory = Initialize-WorkDirectory
    $id = [guid]::NewGuid().ToString('N')
    $wrapperPath = Join-Path $workDirectory "task-$id.ps1"
    $resultPath = Join-Path $workDirectory "result-$id.txt"

    $scriptText = $MyInvocation.MyCommand.ScriptContents
    if ([string]::IsNullOrEmpty($scriptText)) {
        throw 'Cannot read the script text from memory.'
    }

    Write-NewFile $wrapperPath (New-WrapperText $scriptText $resultPath) (New-Object Text.UTF8Encoding($true))

    $bad = Get-UntrustedGrants $wrapperPath $script:WriteRights
    if ($bad.Count -gt 0) {
        throw "The wrapper $wrapperPath is writable by non-administrators ($($bad -join '; '))."
    }

    $powershell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'

    if ($Mode -eq 'PsExec') {
        $psexec = Get-Command $PsExecPath -ErrorAction SilentlyContinue
        if ($null -eq $psexec) {
            throw "PsExec not found: $PsExecPath. Pass -PsExecPath or use -Mode ScheduledTask."
        }

        & $psexec.Source -accepteula -s -nobanner $powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File $wrapperPath
        $launcherCode = $LASTEXITCODE
        $value = Read-Result $resultPath
        if ($null -ne $value) {
            $exitCode = $value
        }
        else {
            Write-Warning "PsExec returned $launcherCode without a result file."
            if ($launcherCode -ne 0 -and $null -ne $launcherCode) { $exitCode = $launcherCode } else { $exitCode = $script:ExitFailure }
        }
    }
    else {
        $taskName = "NotifyUser-$id"
        $taskCommand = '"{0}" -NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File "{1}"' -f $powershell, $wrapperPath
        if ($taskCommand.Length -gt 261) {
            throw "The task command is longer than 261 characters: $taskCommand"
        }

        # /ST 00:00 lies in the past: the task never starts by itself, only via /Run.
        Invoke-Native 'schtasks.exe' @('/Create', '/TN', $taskName, '/TR', $taskCommand, '/SC', 'ONCE', '/ST', '00:00', '/RU', 'SYSTEM', '/RL', 'HIGHEST', '/F') 'schtasks /Create'
        Invoke-Native 'schtasks.exe' @('/Run', '/TN', $taskName) 'schtasks /Run'
        $exitCode = Wait-TaskResult $taskName $resultPath
    }
}
catch {
    Write-Error $_.Exception.Message -ErrorAction Continue
    $exitCode = $script:ExitFailure
}
finally {
    if ($null -ne $taskName) {
        & schtasks.exe /End /TN $taskName 2>&1 | Out-Null
        & schtasks.exe /Delete /TN $taskName /F 2>&1 | Out-Null
        if ($LASTEXITCODE -ne 0) {
            Write-Warning "Could not delete the scheduled task $taskName."
        }
    }

    foreach ($file in @($wrapperPath, $resultPath)) {
        if (-not [string]::IsNullOrEmpty($file)) {
            Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue
            Get-ChildItem -LiteralPath (Split-Path -Parent $file) -Filter ((Split-Path -Leaf $file) + '.*.tmp') -ErrorAction SilentlyContinue |
                Remove-Item -Force -ErrorAction SilentlyContinue
        }
    }
}

Write-Host "NotifyUser result: $exitCode"
exit $exitCode
