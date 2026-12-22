[CmdletBinding()]
param(
    [string]$PackageRoot,
    [switch]$Rollback,
    [switch]$Quiet
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($PackageRoot)) { $PackageRoot = [IO.Path]::GetDirectoryName($PSScriptRoot) }
$PackageRoot = [IO.Path]::GetFullPath($PackageRoot).TrimEnd('\')
$allowed = @('AORebirth.exe', 'tools/AccountBroker/AORebirth.AccountBroker.Service.exe',
    'tools/AccountBroker/AORebirth.AccountBroker.dll', 'provenance.json', 'inventory.csv', 'package-manifest.json')
$locks = New-Object 'Collections.Generic.List[Threading.Mutex]'
$operation = $null
$backupRoot = $null
$mutationStarted = $false
$rollbackStarted = $false

function Get-SafePath([string]$Root, [string]$Relative) {
    if ([IO.Path]::IsPathRooted($Relative) -or $Relative -match '(^|[\\/])\.\.?([\\/]|$)' -or $Relative.Contains(':')) {
        throw 'An update path is invalid. Download the update again.'
    }
    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    $path = [IO.Path]::GetFullPath((Join-Path $rootPath $Relative))
    if (-not $path.StartsWith($rootPath + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'An update path escaped its folder.' }
    $cursor = $path
    while ($cursor.Length -ge $rootPath.Length) {
        if (Test-Path -LiteralPath $cursor) {
            if ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw 'The update cannot use linked folders. Use the original extracted AORebirth folder.'
            }
        }
        if ($cursor -eq $rootPath) { break }
        $cursor = [IO.Path]::GetDirectoryName($cursor)
    }
    return $path
}

function Assert-File([string]$Path, [long]$Length, [string]$Hash) {
    if ($Hash -notmatch '^[0-9a-f]{64}$' -or $Length -lt 0 -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw 'An update file is missing or invalid. Download the update again.'
    }
    $file = Get-Item -LiteralPath $Path -Force
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint -or $file.Length -ne $Length -or
        (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ine $Hash) {
        throw ('An expected file differs: ' + [IO.Path]::GetFileName($Path) + '. No account or character data was changed.')
    }
}

function Invoke-Launcher([string]$Argument, [int]$TimeoutSeconds) {
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = Get-SafePath $PackageRoot 'AORebirth.exe'
    $start.Arguments = $Argument
    $start.WorkingDirectory = $PackageRoot
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $process = [Diagnostics.Process]::Start($start)
    try {
        $output = $process.StandardOutput.ReadToEndAsync()
        $errorOutput = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            # Only this update's verifier/stop helper is terminated; backend ownership
            # remains with the launcher and is never inferred from a process name.
            $process.Kill()
            [void]$process.WaitForExit(10000)
            throw 'AORebirth did not finish the update check in time. Your previous files and local data were preserved.'
        }
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) {
            $detail = ($errorOutput.Result + ' ' + $output.Result).Trim()
            if ($detail.Length -gt 1200) { $detail = $detail.Substring(0, 1200) }
            throw ('AORebirth could not complete the update check. Close the AORebirth launcher and try again. ' + $detail)
        }
    }
    finally { $process.Dispose() }
}

function Replace-File([string]$Source, [string]$Relative, [long]$Length, [string]$Hash) {
    $destination = Get-SafePath $PackageRoot $Relative
    $temporary = $destination + '.update-' + [Guid]::NewGuid().ToString('N') + '.tmp'
    try {
        [IO.File]::Copy($Source, $temporary, $false)
        Assert-File $temporary $Length $Hash
        # Replace the directory entry rather than writing through any hardlink.
        # Windows PowerShell otherwise converts $null to an invalid empty filename.
        [IO.File]::Replace($temporary, $destination, [System.Management.Automation.Language.NullString]::Value)
    }
    finally {
        if (Test-Path -LiteralPath $temporary -PathType Leaf) { Remove-Item -LiteralPath $temporary -Force }
    }
}

function Restore-Backup($Patch) {
    foreach ($row in $Patch.files) {
        Assert-File (Get-SafePath $backupRoot $row.path) $row.beforeLength $row.beforeSha256
    }
    foreach ($row in $Patch.files | Sort-Object @{ Expression = { $_.path -ceq 'package-manifest.json' } },path) {
        Replace-File (Get-SafePath $backupRoot $row.path) $row.path $row.beforeLength $row.beforeSha256
    }
    Invoke-Launcher '--verify-package' 300
}

function Install-Payload($Patch) {
    foreach ($row in $Patch.files | Sort-Object @{ Expression = { $_.path -ceq 'package-manifest.json' } },path) {
        Replace-File (Get-SafePath $payloadRoot $row.path) $row.path $row.length $row.sha256
    }
    Invoke-Launcher '--verify-package' 300
}

function Show-Result([string]$Message, [bool]$Failed) {
    if ($Quiet) { Write-Host $Message; return }
    Add-Type -AssemblyName System.Windows.Forms
    $icon = if ($Failed) { [Windows.Forms.MessageBoxIcon]::Error } else { [Windows.Forms.MessageBoxIcon]::Information }
    [void][Windows.Forms.MessageBox]::Show($Message, 'AORebirth local update', [Windows.Forms.MessageBoxButtons]::OK, $icon)
}

function Get-GlobalLifecycleMutexName {
    $canonical = [IO.Path]::GetFullPath($PackageRoot).TrimEnd('\').ToUpperInvariant()
    $algorithm = [Security.Cryptography.SHA256]::Create()
    try { $digest = [BitConverter]::ToString($algorithm.ComputeHash([Text.Encoding]::UTF8.GetBytes($canonical))).Replace('-', '').ToLowerInvariant() }
    finally { $algorithm.Dispose() }
    return 'Global\AORebirthWindowsLocalLauncher-' + $digest
}

$exitCode = 0
try {
    $updateRoot = Get-SafePath $PackageRoot 'standalone-update'
    if (-not [IO.Path]::GetFullPath($PSScriptRoot).Equals($updateRoot, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Extract the update into your existing AORebirth folder, beside AORebirth.exe, then double-click Update AORebirth.cmd.'
    }
    $patch = Get-Content -LiteralPath (Get-SafePath $updateRoot 'patch.json') -Raw | ConvertFrom-Json
    if ($patch.schemaVersion -ne 1 -or $patch.patchId -notmatch '^\d{8}-\d{6}-[0-9a-f]{8}$' -or
        $patch.basePackageManifestSha256 -notmatch '^[0-9a-f]{64}$' -or $patch.targetPackageManifestSha256 -notmatch '^[0-9a-f]{64}$') {
        throw 'The update descriptor is invalid. Download the update again.'
    }
    $paths = @($patch.files | ForEach-Object { $_.path })
    if ($paths.Count -ne $allowed.Count -or @($paths | Sort-Object -Unique).Count -ne $allowed.Count -or
        @(Compare-Object ($paths | Sort-Object) ($allowed | Sort-Object)).Count -ne 0) {
        throw 'The update contains unexpected files. No installed files were changed.'
    }
    $payloadRoot = Get-SafePath $updateRoot 'payload'
    foreach ($row in $patch.files) {
        if ($row.beforeSha256 -notmatch '^[0-9a-f]{64}$' -or $row.beforeLength -lt 0) { throw 'The update baseline record is invalid.' }
        Assert-File (Get-SafePath $payloadRoot $row.path) $row.length $row.sha256
    }
    $manifestRecord = @($patch.files | Where-Object { $_.path -ceq 'package-manifest.json' })[0]
    if ($manifestRecord.beforeSha256 -cne $patch.basePackageManifestSha256 -or $manifestRecord.sha256 -cne $patch.targetPackageManifestSha256) {
        throw 'The update manifest identity is inconsistent. Download the update again.'
    }
    $manifest = Get-SafePath $PackageRoot 'package-manifest.json'
    $installedHash = (Get-FileHash -LiteralPath $manifest -Algorithm SHA256).Hash.ToLowerInvariant()
    $expectedInstalledHash = if ($Rollback) { $patch.targetPackageManifestSha256 } else { $patch.basePackageManifestSha256 }
    $alreadyInstalledHash = if ($Rollback) { $patch.basePackageManifestSha256 } else { $patch.targetPackageManifestSha256 }
    if ($installedHash -cne $expectedInstalledHash -and $installedHash -cne $alreadyInstalledHash) {
        throw 'This update is for a different AORebirth version. Your installation was left unchanged.'
    }
    $operation = [IO.File]::Open((Get-SafePath $updateRoot 'update.lock'), [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    if ($installedHash -ceq $alreadyInstalledHash) {
        Invoke-Launcher '--verify-package' 300
        Show-Result $(if ($Rollback) { 'The previous version is already installed.' } else { 'This AORebirth update is already installed.' }) $false
    }
    else {
        # The old launcher refuses this while its window owns the lifecycle.
        Invoke-Launcher '--stop-owned' 360
        foreach ($name in @('Local\AORebirthWindowsLocalLauncher', (Get-GlobalLifecycleMutexName))) {
            $mutex = New-Object Threading.Mutex($false, $name)
            $held = $false
            try { $held = $mutex.WaitOne(0) }
            catch [Threading.AbandonedMutexException] { $held = $true }
            if (-not $held) { $mutex.Dispose(); throw 'Close the AORebirth launcher before applying or undoing the update.' }
            $locks.Add($mutex)
        }
        Invoke-Launcher '--verify-package' 300
        $backupRoot = Get-SafePath $updateRoot ('backup-' + $patch.patchId)
        if ($Rollback) {
            $rollbackStarted = $true
            Restore-Backup $patch
            $rollbackStarted = $false
            Show-Result 'The previous AORebirth files were restored. Your accounts, characters and settings were preserved.' $false
        }
        else {
            foreach ($row in $patch.files) {
                Assert-File (Get-SafePath $PackageRoot $row.path) $row.beforeLength $row.beforeSha256
                $backup = Get-SafePath $backupRoot $row.path
                if (-not (Test-Path -LiteralPath $backup -PathType Leaf)) {
                    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($backup))
                    [IO.File]::Copy((Get-SafePath $PackageRoot $row.path), $backup, $false)
                }
                Assert-File $backup $row.beforeLength $row.beforeSha256
            }
            $mutationStarted = $true
            Install-Payload $patch
            $mutationStarted = $false
            Show-Result 'AORebirth was updated. Open AORebirth.exe and press Start server. Your accounts, characters and settings were preserved.' $false
        }
    }
}
catch {
    $message = $_.Exception.Message
    if ($mutationStarted) {
        try { Restore-Backup $patch; $message += "`r`nThe previous AORebirth files were restored automatically." }
        catch { $message += "`r`nAutomatic file restoration could not finish. Keep the standalone-update folder and its backup; your account and character data was not modified." }
    }
    elseif ($rollbackStarted) {
        try { Install-Payload $patch; $message += "`r`nThe updated AORebirth files remain installed because undo could not finish." }
        catch { $message += "`r`nKeep the standalone-update folder and its backup. No account or character data was modified." }
    }
    Show-Result $message $true
    $exitCode = 1
}
finally {
    for ($i = $locks.Count - 1; $i -ge 0; $i--) { $locks[$i].ReleaseMutex(); $locks[$i].Dispose() }
    if ($null -ne $operation) { $operation.Dispose() }
}
exit $exitCode
