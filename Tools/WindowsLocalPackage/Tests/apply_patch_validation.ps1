[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Harness,
    [Parameter(Mandatory = $true)][string]$BaselineLauncher,
    [Parameter(Mandatory = $true)][string]$Launcher,
    [Parameter(Mandatory = $true)][string]$BrokerService,
    [Parameter(Mandatory = $true)][string]$BrokerLibrary,
    [Parameter(Mandatory = $true)][string]$ValidationReceipt,
    [Parameter(Mandatory = $true)][string]$QaRoot
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$env:PSModulePath = [IO.Path]::Combine($PSHOME, 'Modules') + [IO.Path]::PathSeparator + $env:PSModulePath
Import-Module Microsoft.PowerShell.Utility -ErrorAction Stop
Import-Module Microsoft.PowerShell.Security -ErrorAction Stop
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
$QaRoot = [IO.Path]::GetFullPath($QaRoot)
if (-not (Test-Path -LiteralPath $QaRoot -PathType Container)) { throw 'QaRoot must be registered by the parent monitored operation.' }
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
$fixture = $null
$checks = [ordered]@{}
$fixtureRoot = $null
$failed = $null
$inputHashes = @()

function Get-Hash([string]$Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Write-Json($Value, [string]$Path) { [IO.File]::WriteAllText($Path, ($Value | ConvertTo-Json -Depth 40) + "`n", (New-Object Text.UTF8Encoding($false))) }
function Assert([bool]$Value, [string]$Message) { if (-not $Value) { throw $Message } }
function Quote([string]$Value) {
    if ($Value.IndexOfAny([char[]]@('"', "`r", "`n", '%')) -ge 0) { throw 'An unsafe command argument was supplied.' }
    return '"' + $Value + '"'
}
function Run([string]$File, [string]$Arguments, [string]$Name, [int]$ExpectedExit = 0, [int]$TimeoutSeconds = 180) {
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = $File
    $start.Arguments = $Arguments
    $start.WorkingDirectory = $repo
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Kill()
            [void]$process.WaitForExit(10000)
            throw ($Name + ' exceeded its declared ' + $TimeoutSeconds + '-second timeout.')
        }
        $process.WaitForExit()
        $output = $stdout.Result + "`n" + $stderr.Result
        if ($output.Length -gt 65536) { $output = $output.Substring(0, 65536) }
        [IO.File]::WriteAllText((Join-Path $QaRoot ($Name + '.log')), $output, [Text.Encoding]::UTF8)
        Assert ($process.ExitCode -eq $ExpectedExit) ($Name + ' returned ' + $process.ExitCode + ': ' + $output)
        return $output
    }
    finally { $process.Dispose() }
}
function Run-Update([string]$Name, [bool]$Undo = $false, [int]$ExpectedExit = 0) {
    $arguments = '-NoLogo -NoProfile -ExecutionPolicy Bypass -File ' + (Quote (Join-Path $fixtureRoot 'standalone-update/apply-patch.ps1')) + ' -Quiet'
    if ($Undo) { $arguments += ' -Rollback' }
    return Run (Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe') $arguments $Name $ExpectedExit 180
}
function Snapshot-Preserved {
    $snapshot = [ordered]@{}
    foreach ($folder in @('data', 'config')) {
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $fixtureRoot $folder) -File -Recurse -Force | Sort-Object FullName) {
            $relative = $file.FullName.Substring($fixtureRoot.Length + 1).Replace('\', '/')
            $snapshot[$relative] = Get-Hash $file.FullName
        }
    }
    return $snapshot | ConvertTo-Json -Compress
}
function Assert-BaseFiles($Patch) {
    foreach ($row in $Patch.files) {
        Assert ((Get-Hash (Join-Path $fixtureRoot $row.path)) -ceq $row.beforeSha256) ('Baseline file not restored: ' + $row.path)
    }
}

try {
    $env:TEMP = Join-Path $QaRoot 'fixtures'
    $env:TMP = $env:TEMP
    [void][IO.Directory]::CreateDirectory($env:TEMP)
    $harnessAssembly = [Reflection.Assembly]::LoadFrom([IO.Path]::GetFullPath($Harness))
    $fixtureType = $harnessAssembly.GetType('AORebirth.WindowsLocalLauncher.OfflineTests+PackageFixture', $true)
    $fixture = [Activator]::CreateInstance($fixtureType, $true)
    $binding = [Reflection.BindingFlags]'Instance,NonPublic'
    $fixtureRoot = $fixtureType.GetProperty('Root', $binding).GetValue($fixture, $null)
    Assert ($fixtureRoot.StartsWith([IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) 'Fixture escaped the owned QA root.'
    $add = $fixtureType.GetMethod('Add', $binding)
    [void]$add.Invoke($fixture, @('tools/AccountBroker/AORebirth.AccountBroker.dll', 'Synthetic old broker DLL; no broker is executed in this fixture.'))
    [void]$add.Invoke($fixture, @('provenance.json', '{"schemaVersion":2,"syntheticOfflineFixture":true,"validation":"NO_GAME_ENGINES_DATABASE_OR_PHP_STARTED"}'))
    [IO.File]::Copy([IO.Path]::GetFullPath($BaselineLauncher), (Join-Path $fixtureRoot 'AORebirth.exe'), $true)
    $fixtureType.GetMethod('WriteInventory', $binding).Invoke($fixture, @($false, 2)) | Out-Null

    [void][IO.Directory]::CreateDirectory((Join-Path $fixtureRoot 'data/mysql'))
    [IO.File]::WriteAllText((Join-Path $fixtureRoot 'data/launcher.xml'), '<Launcher clientFolder="C:\Existing AO Client" setupComplete="false" ownsDataDirectory="false" databasePort="3308" />')
    [IO.File]::WriteAllBytes((Join-Path $fixtureRoot 'data/mysql/customer-characters.sentinel'), [byte[]]@(0, 1, 127, 255, 18, 93))
    $preserved = Snapshot-Preserved
    $receipt = Get-Content -LiteralPath $ValidationReceipt -Raw | ConvertFrom-Json
    Assert ($receipt.status -ceq 'PASS') 'The real focused validation receipt is not successful.'
    $receipt | Add-Member -NotePropertyName basePackage -NotePropertyValue ([ordered]@{ manifestSha256 = Get-Hash (Join-Path $fixtureRoot 'package-manifest.json') }) -Force
    $receipt | Add-Member -NotePropertyName testFixture -NotePropertyValue ([ordered]@{
        syntheticPackage = $true; realFocusedValidationReceiptSha256 = Get-Hash $ValidationReceipt
        scope = 'UPDATER_APPLY_REPEAT_UNDO_REFUSAL_AUTOMATIC_ROLLBACK_ONLY; NO_RUNTIME_STARTUP'
    }) -Force
    $fixtureReceipt = Join-Path $QaRoot 'test-only-producer-validation.json'
    Write-Json $receipt $fixtureReceipt
    $outputRoot = Join-Path $QaRoot ('fixture-patch-' + [Guid]::NewGuid().ToString('N'))
    $command = Quote (Join-Path $repo 'Tools/WindowsLocalPackage/build-patch.cmd')
    foreach ($pair in @(@('-BasePackageRoot', $fixtureRoot), @('-Launcher', $Launcher), @('-BrokerService', $BrokerService),
        @('-BrokerLibrary', $BrokerLibrary), @('-ValidationReceipt', $fixtureReceipt), @('-OutputRoot', $outputRoot))) {
        $command += ' ' + $pair[0] + ' ' + (Quote $pair[1])
    }
    [void](Run $env:ComSpec ('/d /s /c "' + $command + '"') 'producer-fixture' 0 180)
    $distribution = Join-Path $outputRoot 'AORebirth-Local-Update'
    foreach ($file in Get-ChildItem -LiteralPath $distribution -File -Recurse -Force) {
        $relative = $file.FullName.Substring($distribution.Length + 1)
        $destination = Join-Path $fixtureRoot $relative
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination))
        [IO.File]::Copy($file.FullName, $destination, $false)
    }
    $patchPath = Join-Path $fixtureRoot 'standalone-update/patch.json'
    $patch = Get-Content -LiteralPath $patchPath -Raw | ConvertFrom-Json
    $payloadRoot = Join-Path $fixtureRoot 'standalone-update/payload'
    [void](Run-Update 'apply')
    Assert ((Get-Hash (Join-Path $fixtureRoot 'package-manifest.json')) -ceq $patch.targetPackageManifestSha256) 'Apply did not install the exact target manifest.'
    $checks.APPLY_WITH_REAL_VERIFIER = 'PASS'
    Assert ((Run-Update 'repeat') -match 'already installed') 'Repeated application did not report a verified no-op.'
    $checks.REPEAT_VERIFIED_NO_OP = 'PASS'
    [void](Run-Update 'undo' $true)
    Assert-BaseFiles $patch
    $checks.UNDO_EXACT_SIX_FILES = 'PASS'
    Assert ((Snapshot-Preserved) -ceq $preserved) 'Apply/undo changed local user data or configuration.'

    $manifestPath = Join-Path $fixtureRoot 'package-manifest.json'
    $baseManifestBytes = [IO.File]::ReadAllBytes($manifestPath)
    [IO.File]::AppendAllText($manifestPath, ' ')
    $wrongBaseHash = Get-Hash $manifestPath
    [void](Run-Update 'wrong-base' $false 1)
    Assert ((Get-Hash $manifestPath) -ceq $wrongBaseHash) 'Wrong-base refusal changed the installation.'
    [IO.File]::WriteAllBytes($manifestPath, $baseManifestBytes)
    Assert-BaseFiles $patch
    $checks.WRONG_BASE_REFUSED = 'PASS'

    $brokerPayload = Join-Path $payloadRoot 'tools/AccountBroker/AORebirth.AccountBroker.dll'
    $brokerPayloadBytes = [IO.File]::ReadAllBytes($brokerPayload)
    [IO.File]::AppendAllText($brokerPayload, 'tampered offline QA')
    [void](Run-Update 'tampered-payload' $false 1)
    Assert-BaseFiles $patch
    [IO.File]::WriteAllBytes($brokerPayload, $brokerPayloadBytes)
    $checks.TAMPERED_PAYLOAD_REFUSED = 'PASS'

    $targetManifestPath = Join-Path $payloadRoot 'package-manifest.json'
    $targetManifestBytes = [IO.File]::ReadAllBytes($targetManifestPath)
    $descriptorBytes = [IO.File]::ReadAllBytes($patchPath)
    $targetManifest = Get-Content -LiteralPath $targetManifestPath -Raw | ConvertFrom-Json
    @($targetManifest.files | Where-Object { $_.path -ceq 'runtime/dotnet.exe' })[0].sha256 = ('0' * 64)
    Write-Json $targetManifest $targetManifestPath
    $injectedHash = Get-Hash $targetManifestPath
    $patch.targetPackageManifestSha256 = $injectedHash
    $targetRow = @($patch.files | Where-Object { $_.path -ceq 'package-manifest.json' })[0]
    $targetRow.sha256 = $injectedHash
    $targetRow.length = (Get-Item -LiteralPath $targetManifestPath).Length
    Write-Json $patch $patchPath
    $failedOutput = Run-Update 'injected-target-verification-failure' $false 1
    Assert ($failedOutput -match 'restored automatically') 'Injected target failure did not prove automatic restoration.'
    $patch = [Text.Encoding]::UTF8.GetString($descriptorBytes) | ConvertFrom-Json
    Assert-BaseFiles $patch
    Assert ((Snapshot-Preserved) -ceq $preserved) 'Automatic restoration changed local user data or configuration.'
    [IO.File]::WriteAllBytes($targetManifestPath, $targetManifestBytes)
    [IO.File]::WriteAllBytes($patchPath, $descriptorBytes)
    $checks.TARGET_VERIFICATION_FAILURE_AUTOMATIC_ROLLBACK = 'PASS'
    [void](Run-Update 'reapply-after-rollback')
    [void](Run-Update 'final-undo' $true)
    Assert-BaseFiles $patch
    $checks.REAPPLY_AFTER_UNDO_AND_AUTOMATIC_ROLLBACK = 'PASS'
    Assert ((Snapshot-Preserved) -ceq $preserved) 'Updater changed local user data or configuration.'
    $checks.USER_DATA_AND_CONFIGURATION_PRESERVED = 'PASS'
    $backupFiles = @(Get-ChildItem -LiteralPath (Join-Path $fixtureRoot ('standalone-update/backup-' + $patch.patchId)) -File -Recurse -Force)
    Assert ($backupFiles.Count -eq 6) 'Rollback retained more or fewer than the six replaced files.'
    $checks.BOUNDED_SIX_FILE_BACKUP = 'PASS'
    foreach ($inputPath in @($Launcher, $BrokerService, $BrokerLibrary, $BaselineLauncher, $Harness)) {
        $inputHashes += [ordered]@{ path = [IO.Path]::GetFullPath($inputPath); size = (Get-Item -LiteralPath $inputPath).Length; sha256 = Get-Hash $inputPath }
    }
}
catch { $failed = $_.Exception.Message }
finally {
    if ($null -ne $fixture) {
        try { $fixture.Dispose() }
        catch { $failed = ($failed + ' Fixture cleanup failed: ' + $_.Exception.Message).Trim() }
    }
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
    Write-Json ([ordered]@{
        schemaVersion = 1; status = $(if ($null -eq $failed) { 'PASS' } else { 'FAIL' })
        scope = 'ACTUAL_INSTALLER_AND_CURRENT_PACKAGE_VERIFIER_ON_SYNTHETIC_MINIMAL_PACKAGE'
        enginesStarted = $false; databaseStarted = $false; phpStarted = $false
        originalHistoricalPackageModified = $false; fullHistoricalInstalledPackageTested = $false
        realValidationReceiptSha256 = Get-Hash $ValidationReceipt
        checks = $checks; inputs = $inputHashes; failure = $failed
    }) (Join-Path $QaRoot 'standalone-update-qa.json')
}
if ($null -ne $failed) { Write-Error $failed; exit 1 }
Write-Host ('STANDALONE_UPDATE_QA=PASS; RECEIPT=' + (Join-Path $QaRoot 'standalone-update-qa.json'))
exit 0
