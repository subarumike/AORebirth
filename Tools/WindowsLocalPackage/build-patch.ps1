[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$BasePackageRoot,
    [Parameter(Mandatory = $true)][string]$Launcher,
    [Parameter(Mandatory = $true)][string]$BrokerService,
    [Parameter(Mandatory = $true)][string]$BrokerLibrary,
    [Parameter(Mandatory = $true)][string]$ValidationReceipt,
    [string]$BaseArchive,
    [string]$OutputRoot = $(if ($env:AO_REBIRTH_TEST_ARTIFACTS) { Join-Path $env:AO_REBIRTH_TEST_ARTIFACTS 'standalone-patch' })
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
if (-not $OutputRoot) { throw 'Provide an owned OutputRoot or AO_REBIRTH_TEST_ARTIFACTS from the monitored operation.' }

function Get-SafePath([string]$Root, [string]$Relative) {
    if ([IO.Path]::IsPathRooted($Relative) -or $Relative -match '(^|[\\/])\.\.?([\\/]|$)' -or $Relative.Contains(':')) {
        throw 'A package path is not relative and canonical.'
    }
    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    $path = [IO.Path]::GetFullPath((Join-Path $rootPath $Relative))
    if (-not $path.StartsWith($rootPath + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'A package path escaped its root.' }
    $cursor = $path
    while ($cursor.Length -ge $rootPath.Length) {
        if (Test-Path -LiteralPath $cursor) {
            if ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Package paths cannot contain reparse points.' }
        }
        if ($cursor -eq $rootPath) { break }
        $cursor = [IO.Path]::GetDirectoryName($cursor)
    }
    return $path
}

function Get-Record([string]$Path, [string]$Relative) {
    $file = Get-Item -LiteralPath $Path -Force
    if ($file.PSIsContainer -or $file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'A regular input file is required.' }
    return [PSCustomObject][ordered]@{ path = $Relative; length = $file.Length; sha256 = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
}

function Write-Json($Value, [string]$Path) {
    [IO.File]::WriteAllText($Path, ($Value | ConvertTo-Json -Depth 40) + "`n", (New-Object Text.UTF8Encoding($false)))
}

function Read-Git([string[]]$Arguments) {
    $result = & git -C $repositoryRoot @Arguments
    if ($LASTEXITCODE -ne 0) { throw 'Cannot identify the patch source.' }
    return $result
}

function Get-TextHash([string]$Value) {
    $algorithm = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($algorithm.ComputeHash([Text.Encoding]::UTF8.GetBytes($Value))).Replace('-', '').ToLowerInvariant() }
    finally { $algorithm.Dispose() }
}

function Verify-Archive([string]$Path, $Manifest, $ManifestRecord, [string]$ExpectedArchiveHash, [string]$BaselineInputs) {
    if ($ExpectedArchiveHash -notmatch '^[0-9a-f]{64}$') { throw 'The validation receipt must identify the exact original archive.' }
    $archiveRecord = Get-Record $Path 'base-archive.zip'
    if ($archiveRecord.sha256 -cne $ExpectedArchiveHash) { throw 'The original archive differs from the validated baseline archive.' }
    $expected = @{}
    foreach ($row in @($Manifest.files) + @($ManifestRecord)) {
        $relative = $row.path.Replace('\', '/')
        [void](Get-SafePath $BasePackageRoot $relative)
        if ($expected.ContainsKey($relative) -or $row.sha256 -notmatch '^[0-9a-f]{64}$' -or $row.length -lt 0) { throw 'The baseline inventory is invalid.' }
        $expected.Add($relative, $row)
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $seen = New-Object 'Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
        $entries = @{}
        foreach ($entry in $archive.Entries) {
            # The original Windows producer stored backslashes in ZIP names.
            $entryName = $entry.FullName.Replace('\', '/')
            if ($entryName -ceq 'AORebirth/') { continue }
            if (-not $entryName.StartsWith('AORebirth/', [StringComparison]::Ordinal)) { throw 'The original archive has an unexpected entry.' }
            $relative = $entryName.Substring('AORebirth/'.Length)
            if ($relative.EndsWith('/')) {
                [void](Get-SafePath $BasePackageRoot $relative.TrimEnd('/'))
                if ($entry.Length -ne 0) { throw 'An original archive directory contains unexpected data.' }
                continue
            }
            [void](Get-SafePath $BasePackageRoot $relative)
            if (-not $seen.Add($relative) -or -not $expected.ContainsKey($relative)) { throw 'The original archive inventory is incomplete or ambiguous.' }
            $row = $expected[$relative]
            if ($entry.Length -ne $row.length) { throw "Original archive length differs: $relative" }
            $algorithm = [Security.Cryptography.SHA256]::Create()
            $stream = $entry.Open()
            try { $hash = [BitConverter]::ToString($algorithm.ComputeHash($stream)).Replace('-', '').ToLowerInvariant() }
            finally { $stream.Dispose(); $algorithm.Dispose() }
            if ($hash -cne $row.sha256) { throw "Original archive payload differs: $relative" }
            $entries.Add($relative, $entry)
        }
        if ($seen.Count -ne $expected.Count) { throw 'The original archive omits an inventoried file.' }
        foreach ($relative in $changedPaths) {
            $destination = Get-SafePath $BaselineInputs $relative
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination))
            $inputStream = $entries[$relative].Open()
            $outputStream = [IO.File]::Open($destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
            try { $inputStream.CopyTo($outputStream) }
            finally { $inputStream.Dispose(); $outputStream.Dispose() }
            $actual = Get-Record $destination $relative
            if ($actual.sha256 -cne $expected[$relative].sha256 -or $actual.length -ne $expected[$relative].length) { throw 'A retained baseline patch input changed.' }
        }
    }
    finally { $archive.Dispose() }
    if ((Get-Item -LiteralPath $Path).Length -ne $archiveRecord.length) { throw 'The original archive changed during verification.' }
    return $archiveRecord
}

$BasePackageRoot = [IO.Path]::GetFullPath($BasePackageRoot).TrimEnd('\')
$baseManifestPath = Get-SafePath $BasePackageRoot 'package-manifest.json'
$baseRecord = Get-Record $baseManifestPath 'package-manifest.json'
$baseManifest = Get-Content -LiteralPath $baseManifestPath -Raw | ConvertFrom-Json
if ($baseManifest.schemaVersion -ne 2 -or $baseManifest.architecture -cne 'win-x64') { throw 'The baseline must be a current supported Windows package.' }
$Launcher = [IO.Path]::GetFullPath($Launcher)
$BrokerService = [IO.Path]::GetFullPath($BrokerService)
$BrokerLibrary = [IO.Path]::GetFullPath($BrokerLibrary)
$receiptRecord = Get-Record $ValidationReceipt 'validation-receipt.json'
$receipt = Get-Content -LiteralPath $ValidationReceipt -Raw | ConvertFrom-Json
if ($receipt.schemaVersion -ne 1 -or $receipt.status -cne 'PASS' -or
    $receipt.checks.STARTUP_LIFECYCLE -cne 'PASS' -or $receipt.checks.LOCAL_REGISTRATION -cne 'PASS' -or
    $receipt.checks.OFFLINE_PACKAGE -cne 'PASS') { throw 'Successful focused startup, registration and offline-package evidence is required.' }
if ($receipt.basePackage.manifestSha256 -cne $baseRecord.sha256) { throw 'The baseline manifest differs from its validation receipt.' }
foreach ($inputPath in @($Launcher, $BrokerService, $BrokerLibrary)) {
    $actual = Get-Record $inputPath 'input'
    $matches = @($receipt.outputs | Where-Object { [IO.Path]::GetFullPath($_.path).Equals($inputPath, [StringComparison]::OrdinalIgnoreCase) })
    if ($matches.Count -ne 1 -or $matches[0].sha256 -cne $actual.sha256 -or $matches[0].size -ne $actual.length) {
        throw 'A patch binary does not match its successful focused-validation receipt.'
    }
}
$assembly = [Reflection.Assembly]::LoadFrom($Launcher)
$verifier = $assembly.GetType('AORebirth.WindowsLocalLauncher.PackageController', $true).GetMethod('VerifyPackage', [Reflection.BindingFlags]'Static,NonPublic')
if ($null -eq $verifier) { throw 'The measured launcher does not contain its package verifier.' }
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
if (Test-Path -LiteralPath $OutputRoot) { throw 'OutputRoot must be a fresh owned directory; existing artifacts were preserved.' }
[void][IO.Directory]::CreateDirectory($OutputRoot)
$changedPaths = @('AORebirth.exe', 'tools/AccountBroker/AORebirth.AccountBroker.Service.exe',
    'tools/AccountBroker/AORebirth.AccountBroker.dll', 'provenance.json', 'inventory.csv', 'package-manifest.json')
$baselineFiles = @{}
$baseArchiveRecord = $null
if ($BaseArchive) {
    $baselineInputs = Join-Path $OutputRoot 'baseline-inputs'
    $baseArchiveRecord = Verify-Archive $BaseArchive $baseManifest $baseRecord $receipt.basePackage.archiveSha256 $baselineInputs
    foreach ($relative in $changedPaths) {
        $baselineFiles[$relative] = Get-SafePath $baselineInputs $relative
        $remaining = Get-SafePath $BasePackageRoot $relative
        if (Test-Path -LiteralPath $remaining -PathType Leaf) {
            $remainingRecord = Get-Record $remaining $relative
            $originalRecord = Get-Record $baselineFiles[$relative] $relative
            if ($remainingRecord.sha256 -cne $originalRecord.sha256 -or $remainingRecord.length -ne $originalRecord.length) { throw 'A retained baseline file differs from the original archive.' }
        }
    }
    $baseVerification = 'STREAMED_EXACT_ORIGINAL_ZIP; SIX_SMALL_BASELINE_FILES_EXTRACTED_ONLY'
}
else {
    [void]$verifier.Invoke($null, @($BasePackageRoot))
    foreach ($relative in $changedPaths) { $baselineFiles[$relative] = Get-SafePath $BasePackageRoot $relative }
    $baseVerification = 'CURRENT_LAUNCHER_FULL_INSTALLED_PACKAGE_VERIFIER'
}

$sourcePaths = @(
    'Tools/WindowsLocalPackage/Launcher',
    'AORebirth/Libraries/Source/AORebirth.AccountBroker',
    'AORebirth/Server/AccountBrokerService',
    'Tools/WindowsLocalPackage/build-patch.cmd',
    'Tools/WindowsLocalPackage/build-patch.ps1',
    'Tools/WindowsLocalPackage/apply-patch.ps1'
)
$sourceFiles = @(Read-Git (@('ls-files', '--cached', '--others', '--exclude-standard', '--') + $sourcePaths) | Sort-Object -Unique)
$sourceInventory = @($sourceFiles | ForEach-Object { Get-Record (Get-SafePath $repositoryRoot $_) $_ })
$sourceSha = ([string](Read-Git @('rev-parse', 'HEAD'))).Trim()
$sourceBranch = ([string](Read-Git @('rev-parse', '--abbrev-ref', 'HEAD'))).Trim()
$sourceDirty = @(Read-Git (@('status', '--porcelain', '--untracked-files=all', '--') + $sourcePaths)).Count -gt 0
$trackedSourceDiff = (Read-Git (@('diff', '--binary', 'HEAD', '--') + $sourcePaths)) -join "`n"
$untrackedSourceInventory = @(Read-Git (@('ls-files', '--others', '--exclude-standard', '--') + $sourcePaths) | Sort-Object -Unique | ForEach-Object { Get-Record (Get-SafePath $repositoryRoot $_) $_ })
$patchId = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
$distribution = Join-Path $OutputRoot 'AORebirth-Local-Update'
$updateRoot = Join-Path $distribution 'standalone-update'
$payloadRoot = Join-Path $updateRoot 'payload'
[void][IO.Directory]::CreateDirectory($payloadRoot)
$replacements = [ordered]@{
    'AORebirth.exe' = $Launcher
    'tools/AccountBroker/AORebirth.AccountBroker.Service.exe' = $BrokerService
    'tools/AccountBroker/AORebirth.AccountBroker.dll' = $BrokerLibrary
}
$targetFiles = @{}
foreach ($row in $baseManifest.files) {
    $key = $row.path.Replace('\', '/')
    if ($targetFiles.ContainsKey($key)) { throw 'Duplicate baseline inventory path.' }
    $targetFiles.Add($key, $row)
}
foreach ($relative in $replacements.Keys) {
    if (-not $targetFiles.ContainsKey($relative)) { throw "The baseline does not contain $relative." }
    $target = Get-SafePath $payloadRoot $relative
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    [IO.File]::Copy($replacements[$relative], $target, $false)
    $targetFiles[$relative] = Get-Record $target $relative
    $expectedOutput = @($receipt.outputs | Where-Object { [IO.Path]::GetFullPath($_.path).Equals($replacements[$relative], [StringComparison]::OrdinalIgnoreCase) })[0]
    if ($targetFiles[$relative].sha256 -cne $expectedOutput.sha256 -or $targetFiles[$relative].length -ne $expectedOutput.size) { throw 'A measured binary changed while staging the patch.' }
}

$patchProvenance = [ordered]@{
    patchId = $patchId
    generatedUtc = (Get-Date).ToUniversalTime().ToString('o')
    basePackageManifestSha256 = $baseRecord.sha256
    basePayloadVerification = $baseVerification
    baseArchiveSha256 = $(if ($null -ne $baseArchiveRecord) { $baseArchiveRecord.sha256 } else { $null })
    sourceHead = $sourceSha
    sourceBranch = $sourceBranch
    sourceDirty = $sourceDirty
    sourceFiles = $sourceInventory
    trackedSourceDiffUtf8LfSha256 = Get-TextHash $trackedSourceDiff
    untrackedSourceFiles = $untrackedSourceInventory
    validationReceiptSha256 = $receiptRecord.sha256
    validationReceiptBytes = $receiptRecord.length
    files = @($replacements.Keys | ForEach-Object { $targetFiles[$_] })
    retainedEngineAndGameDataProvenance = $true
    targetInstallationValidation = 'REQUIRES_APPLY_AND_VERIFY; NOT_ATTESTED_BY_PRODUCER'
}
$provenance = Get-Content -LiteralPath $baselineFiles['provenance.json'] -Raw | ConvertFrom-Json
$provenance | Add-Member -NotePropertyName standalonePatch -NotePropertyValue $patchProvenance -Force
Write-Json $provenance (Join-Path $payloadRoot 'provenance.json')
$targetFiles['provenance.json'] = Get-Record (Join-Path $payloadRoot 'provenance.json') 'provenance.json'
$inventory = @($targetFiles.Values | Where-Object { $_.path -cne 'inventory.csv' } | Sort-Object path)
$inventory | Select-Object path,length,sha256 | Export-Csv -LiteralPath (Join-Path $payloadRoot 'inventory.csv') -NoTypeInformation -Encoding UTF8
$targetFiles['inventory.csv'] = Get-Record (Join-Path $payloadRoot 'inventory.csv') 'inventory.csv'
$targetManifest = $baseManifest
$targetManifest | Add-Member -NotePropertyName standalonePatch -NotePropertyValue ([ordered]@{
    patchId = $patchId; sourceHead = $sourceSha; sourceDirty = $sourceDirty; basePackageManifestSha256 = $baseRecord.sha256
}) -Force
$targetManifest.files = @($targetFiles.Values | Sort-Object path)
Write-Json $targetManifest (Join-Path $payloadRoot 'package-manifest.json')
$patchFiles = @($changedPaths | ForEach-Object {
    $before = Get-Record $baselineFiles[$_] $_
    $after = Get-Record (Get-SafePath $payloadRoot $_) $_
    [ordered]@{ path = $_; beforeLength = $before.length; beforeSha256 = $before.sha256; length = $after.length; sha256 = $after.sha256 }
})
Write-Json ([ordered]@{
    schemaVersion = 1; patchId = $patchId; sourceHead = $sourceSha
    basePackageManifestSha256 = $baseRecord.sha256
    targetPackageManifestSha256 = (Get-Record (Join-Path $payloadRoot 'package-manifest.json') 'package-manifest.json').sha256
    files = $patchFiles
}) (Join-Path $updateRoot 'patch.json')
[IO.File]::Copy((Join-Path $PSScriptRoot 'apply-patch.ps1'), (Join-Path $updateRoot 'apply-patch.ps1'), $false)
foreach ($item in @(@('Update AORebirth.cmd', ''), @('Undo AORebirth update.cmd', ' -Rollback'))) {
    $command = '@echo off' + "`r`n" + 'setlocal' + "`r`n" + 'set "PSModulePath=%SystemRoot%\System32\WindowsPowerShell\v1.0\Modules;%ProgramFiles%\WindowsPowerShell\Modules"' + "`r`n" +
        '"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0standalone-update\apply-patch.ps1"' + $item[1] + "`r`n" + 'exit /b %errorlevel%' + "`r`n"
    [IO.File]::WriteAllText((Join-Path $distribution $item[0]), $command, [Text.Encoding]::ASCII)
}
[IO.File]::WriteAllText((Join-Path $distribution 'READ ME - Local update.txt'), "Close AORebirth. Extract these files into your existing AORebirth folder, beside AORebirth.exe. Double-click Update AORebirth.cmd, then open AORebirth.exe normally.`r`nYour accounts, characters, client selection and settings are preserved. Undo AORebirth update.cmd restores the previous files if needed.`r`n", [Text.Encoding]::UTF8)
$finalSourceInventory = @($sourceFiles | ForEach-Object { Get-Record (Get-SafePath $repositoryRoot $_) $_ })
if (($sourceInventory | ConvertTo-Json -Depth 5 -Compress) -cne ($finalSourceInventory | ConvertTo-Json -Depth 5 -Compress) -or
    (Get-Record $baseManifestPath 'package-manifest.json').sha256 -cne $baseRecord.sha256 -or
    (Get-Record $ValidationReceipt 'validation-receipt.json').sha256 -cne $receiptRecord.sha256) { throw 'Source, baseline or validation evidence changed during patch production.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $OutputRoot ('AORebirth-Local-Update-' + $patchId + '.zip')
[IO.Compression.ZipFile]::CreateFromDirectory($distribution, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$zipHash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText(($zip + '.sha256'), $zipHash + '  ' + [IO.Path]::GetFileName($zip) + "`n", [Text.Encoding]::ASCII)
Write-Host "PATCH_ZIP=$zip"
Write-Host "PATCH_ZIP_SHA256=$zipHash"
Write-Host "PATCH_SOURCE_HEAD=$sourceSha"
Write-Host "PATCH_SOURCE_DIRTY=$sourceDirty"
Write-Host 'UNCHANGED_ENGINES_AND_GAMEDATA=REUSED_WITH_ORIGINAL_PROVENANCE'
Write-Host 'TARGET_INSTALLATION_VALIDATION=PENDING'
