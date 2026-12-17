param(
    [switch]$WithWeb,
    [switch]$WebOnly,
    [switch]$Visible,
    [switch]$NewZoneEngine,
    [switch]$LegacyZoneEngine,
    [switch]$PrintEngineSelection,
    [switch]$ValidateEngineSelectionOnly,
    [switch]$ValidateSchemaOnly,
    [int]$StartupTimeoutSeconds = 60,
    [string]$ReleaseBuildAttempt = ""
)

$ErrorActionPreference = "Stop"
$sourceRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = $sourceRoot
if (-not [string]::IsNullOrWhiteSpace($env:AO_REBIRTH_STARTUP_REPOSITORY_ROOT)) {
    $root = [IO.Path]::GetFullPath($env:AO_REBIRTH_STARTUP_REPOSITORY_ROOT)
    if ([string]::IsNullOrWhiteSpace($ReleaseBuildAttempt)) {
        throw "An alternate engine repository root requires an exact governed release attempt."
    }
    $commonSource = & git -C $sourceRoot rev-parse --path-format=absolute --git-common-dir
    if ($LASTEXITCODE -ne 0) { throw "Startup source is not a linked product checkout." }
    $commonRuntime = & git -C $root rev-parse --path-format=absolute --git-common-dir
    if ($LASTEXITCODE -ne 0 -or $commonSource -ne $commonRuntime) {
        throw "Startup source and retained runtime must belong to the same product repository."
    }
}

if ($LegacyZoneEngine) {
    throw "Legacy ZoneEngine has been retired. ZoneEngine_New is the only supported zone backend; no engine was started or stopped."
}
if ($WithWeb -and $WebOnly) {
    throw "WithWeb and WebOnly cannot be combined."
}
if ($NewZoneEngine -and $WebOnly) {
    throw "NewZoneEngine and WebOnly cannot be combined."
}
$zoneEngineSelection = @{ Name = "ZoneEngine_New"; File = "ZoneEngine_New\ZoneEngine_New.exe" }
if ($PrintEngineSelection) {
    $zoneEngineSelection | ConvertTo-Json -Compress
    return
}
if ($ValidateEngineSelectionOnly) {
    return
}

$processPath = [System.Environment]::GetEnvironmentVariable("Path", "Process")
if ([string]::IsNullOrEmpty($processPath)) {
    $processPath = [System.Environment]::GetEnvironmentVariable("PATH", "Process")
}

[System.Environment]::SetEnvironmentVariable("PATH", $null, "Process")
if (-not [string]::IsNullOrEmpty($processPath)) {
    [System.Environment]::SetEnvironmentVariable("Path", $processPath, "Process")
}

if (-not [string]::IsNullOrWhiteSpace($ReleaseBuildAttempt)) {
    $env:AO_REBIRTH_GAMEDATA_PATH = Join-Path $root "GameData"
    $env:AO_REBIRTH_GAMEDATA_OVERRIDE_PATH = $null
} elseif ([string]::IsNullOrWhiteSpace($env:AO_REBIRTH_GAMEDATA_PATH)) {
    $env:AO_REBIRTH_GAMEDATA_PATH = Join-Path $root "GameData"
}
if (-not $WebOnly -and -not $ValidateSchemaOnly -and
    [IO.Path]::GetFullPath($env:AO_REBIRTH_GAMEDATA_PATH) -eq (Join-Path $root "GameData")) {
    & python -B (Join-Path $sourceRoot "Tools\canonical_gamedata.py") prepare --root $root
    if ($LASTEXITCODE -ne 0) {
        throw "The repository navigation meshes could not be verified or restored."
    }
}
$releaseAttemptInfo = $null
$releaseAttemptPath = $null
$releaseAttemptHash = $null
if (-not [string]::IsNullOrWhiteSpace($ReleaseBuildAttempt)) {
    & (Join-Path $sourceRoot "tools\windows_release_contract.cmd") verify-startup-attempt --repository-root $root --build-attempt $ReleaseBuildAttempt
    if ($LASTEXITCODE -ne 0) {
        throw "Release startup requires a successful current source/content/build attempt."
    }
    $releaseAttemptPath = [IO.Path]::GetFullPath((Join-Path $root $ReleaseBuildAttempt))
    $releaseAttemptHash = (Get-FileHash -LiteralPath $releaseAttemptPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $releaseAttemptInfo = Get-Content -LiteralPath $releaseAttemptPath -Raw | ConvertFrom-Json
}
$engineDir = Join-Path $root "AORebirth\Built\Debug"
$configPath = $env:AO_REBIRTH_CONFIG_PATH
$useDefaultConfigPath = [string]::IsNullOrWhiteSpace($configPath)
if ($useDefaultConfigPath) {
    $configPath = Join-Path $root "AORebirth\Config\Config.xml"
}
$configPath = [System.IO.Path]::GetFullPath($configPath)
$env:AO_REBIRTH_CONFIG_PATH = $configPath
$logDir = Join-Path $root "logs\engines"
$statusProbe = Join-Path $root "Tools\engine_status_probe.js"
$cscript = Join-Path $env:SystemRoot "System32\cscript.exe"

if (-not (Test-Path $engineDir)) {
    throw "Engine build folder not found: $engineDir"
}

if (-not (Test-Path $logDir)) {
    New-Item -Path $logDir -ItemType Directory | Out-Null
}

if (-not (Test-Path $statusProbe)) {
    throw "Engine ownership probe not found: $statusProbe"
}

if (-not (Test-Path $cscript)) {
    throw "Windows Script Host was not found: $cscript"
}

function Invoke-EngineStatusProbe {
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments,

        [switch]$Quiet
    )

    $probeArguments = @("--config", $configPath, "--engine-dir", $engineDir) + $Arguments
    if ($Quiet) {
        & $cscript //nologo $statusProbe @probeArguments *> $null
        $probeExit = $LASTEXITCODE
    }
    else {
        $probeOutput = @(& $cscript //nologo $statusProbe @probeArguments)
        $probeExit = $LASTEXITCODE
        foreach ($line in $probeOutput) {
            Write-Host $line
        }
    }

    return $probeExit
}

function Wait-EngineOwnership {
    param(
        [Parameter(Mandatory = $true)]
        [string]$EngineName,

        [Parameter(Mandatory = $true)]
        [int]$TimeoutSeconds,

        [Parameter(Mandatory = $true)]
        [System.Diagnostics.Process]$Process,

        [Parameter(Mandatory = $true)]
        [int[]]$Ports
    )

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)

    while ((Get-Date) -lt $deadline) {
        $Process.Refresh()
        if ($Process.HasExited) {
            return $false
        }

        if ($EngineName -eq "ZoneEngine_New") {
            $ownsEveryPort = $true
            foreach ($port in $Ports) {
                $ownedListeners = @(
                    Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue |
                        Where-Object { $_.OwningProcess -eq $Process.Id }
                )
                if ($ownedListeners.Count -eq 0) {
                    $ownsEveryPort = $false
                    break
                }
            }

            if ($ownsEveryPort) {
                return $true
            }
        }
        else {
            $probeExit = Invoke-EngineStatusProbe -Arguments @(
                "--engine-required",
                $EngineName,
                "--expect-pid",
                "$EngineName=$($Process.Id)"
            ) -Quiet
            if ($probeExit -eq 0) {
                return $true
            }
        }

        Start-Sleep -Milliseconds 500
    }

    return $false
}

function Wait-ProcessExit {
    param(
        [Parameter(Mandatory = $true)]
        [System.Diagnostics.Process]$Process,

        [Parameter(Mandatory = $true)]
        [int]$TimeoutSeconds
    )

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        $Process.Refresh()
        if ($Process.HasExited) {
            return $true
        }

        Start-Sleep -Milliseconds 500
    }

    $Process.Refresh()
    return $Process.HasExited
}

function Stop-LaunchedEngineProcess {
    param(
        [Parameter(Mandatory = $true)]
        [System.Diagnostics.Process]$Process,

        [Parameter(Mandatory = $true)]
        [string]$EngineName,

        [Parameter(Mandatory = $true)]
        [string]$ShutdownFile
    )

    if ($Process.HasExited) {
        return
    }

    "stop requested $(Get-Date -Format o)" | Set-Content -Path $ShutdownFile -Encoding UTF8
    if (Wait-ProcessExit -Process $Process -TimeoutSeconds 15) {
        return
    }

    Write-Warning "$EngineName pid=$($Process.Id) did not stop after its private shutdown request; stopping that exact launched PID."
    Stop-Process -Id $Process.Id -Force
    if (-not (Wait-ProcessExit -Process $Process -TimeoutSeconds 5)) {
        throw "Could not stop launched $EngineName pid=$($Process.Id)."
    }
}

function Start-HiddenEngineProcess {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ExePath,

        [Parameter(Mandatory = $true)]
        [string[]]$Arguments,

        [Parameter(Mandatory = $true)]
        [string]$WorkingDirectory
    )

    $process = Start-Process `
        -FilePath $ExePath `
        -ArgumentList $Arguments `
        -WorkingDirectory $WorkingDirectory `
        -WindowStyle Hidden `
        -PassThru `
        -ErrorAction Stop

    Start-Sleep -Milliseconds 250
    $process.Refresh()
    if ($process.HasExited) {
        throw "Started $ExePath as pid=$($process.Id), but the process exited immediately."
    }

    return $process
}

function Get-ProcessesByExecutablePath {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ExpectedPath
    )

    $normalizedExpectedPath = [System.IO.Path]::GetFullPath($ExpectedPath)
    @(
        foreach ($candidate in @(Get-Process -ErrorAction SilentlyContinue)) {
            try {
                $candidatePath = [System.IO.Path]::GetFullPath($candidate.Path)
                if ($candidatePath -ieq $normalizedExpectedPath) {
                    $candidate
                }
            }
            catch {
            }
        }
    )
}

$configuration = New-Object System.Xml.XmlDocument
$configuration.XmlResolver = $null
$configuration.Load($configPath)
function Get-ConfiguredPort([string]$Name) {
    $nodes = $configuration.SelectNodes("/*/$Name")
    $port = 0
    if ($nodes.Count -ne 1 -or -not [int]::TryParse($nodes[0].InnerText, [ref]$port) -or $port -lt 1 -or $port -gt 65535) {
        throw "Configuration must contain one valid $Name port."
    }
    return $port
}
$zonePort = Get-ConfiguredPort "ZonePort"
$zoneEngine = $zoneEngineSelection
$zoneEngine.Ports = @($zonePort)

function Get-WorldPort([string]$Name, [int]$Default) {
    $nodes = $configuration.SelectNodes("/*/World/$Name")
    $port = 0
    if ($nodes.Count -eq 0 -or [string]::IsNullOrWhiteSpace($nodes[0].InnerText) -or $nodes[0].InnerText.Trim() -eq "0") {
        return $Default
    }
    if ($nodes[0].InnerText.Trim() -eq "-1") {
        return 0
    }
    if (-not [int]::TryParse($nodes[0].InnerText, [ref]$port) -or $port -lt 1 -or $port -gt 65535) {
        throw "Configuration World/$Name must be a valid port."
    }
    return $port
}
$worldPorts = @(@((Get-WorldPort "Port" 7600), (Get-WorldPort "StatusPort" 7601)) | Where-Object { $_ -gt 0 })

# World first: every other engine registers with it before serving.
$coreEngines = @(
    @{ Name = "WorldEngine"; File = "WorldEngine\WorldEngine.exe"; Ports = $worldPorts },
    @{ Name = "ChatEngine"; File = "ChatEngine.exe"; Ports = @((Get-ConfiguredPort "ChatPort")) },
    @{ Name = "LoginEngine"; File = "LoginEngine.exe"; Ports = @((Get-ConfiguredPort "LoginPort")) },
    $zoneEngine
)
$webEngine = @{ Name = "WebEngine"; File = "WebEngine.exe"; Ports = @((Get-ConfiguredPort "WebHostPort")) }

$engines = if ($WebOnly) { @($webEngine) } else { @($coreEngines) }

if (-not $WebOnly) {
    $newZoneExecutable = Join-Path $engineDir $zoneEngine.File
    if (-not (Test-Path -LiteralPath $newZoneExecutable)) {
        throw "ZoneEngine_New is missing; run tools\build_aorebirth_debug.cmd."
    }
    & $newZoneExecutable --validate-startup
    if ($LASTEXITCODE -ne 0) {
        throw "ZoneEngine_New package/configuration readiness failed; no engine was started or stopped."
    }
    & $newZoneExecutable --validate-database
    if ($LASTEXITCODE -ne 0) {
        throw "ZoneEngine_New schema readiness failed; no engine was started. Use the explicit migration tool status/plan commands."
    }
}
if ($ValidateSchemaOnly) {
    return
}

if ($null -ne $releaseAttemptInfo -and ($null -ne $releaseAttemptInfo.WINDOWS_SCOPED_DATA_ONLY -or $null -ne $releaseAttemptInfo.WINDOWS_RUNTIME_PROJECTION)) {
    Write-Host "[SCOPED] Preserving other checkouts' engines; conflicting ownership fails the normal pre-start check."
} else {
    Write-Host "[ACTIVE_CHECKOUT_WINS] Removing positively identified AORebirth core engines from stale checkouts before startup..."
    & (Join-Path $root "stop-engines.ps1") -CoreOnly -StaleCheckoutsOnly
}

$windowStyle = if ($Visible) { "Normal" } else { "Hidden" }

if ($WithWeb) {
    $engines += $webEngine
}

$failures = New-Object System.Collections.Generic.List[string]
$launched = New-Object System.Collections.Generic.List[object]

try {
foreach ($engine in $engines) {
    $exePath = Join-Path $engineDir $engine.File
    $processName = $engine.Name
    $stdoutLog = Join-Path $logDir "$processName.out.log"
    $stderrLog = Join-Path $logDir "$processName.err.log"
    $pidFile = Join-Path $logDir "$processName.pid.json"
    $shutdownFile = Join-Path $logDir "$processName.shutdown"

    if (-not (Test-Path $exePath)) {
        $failures.Add("Missing $($engine.File); build the solution first.")
        break
    }

    $prestartExit = Invoke-EngineStatusProbe -Arguments @("--prestart", $processName)
    if ($prestartExit -eq 3) {
        Write-Host "$($engine.File) is already running with verified executable and port ownership."
        continue
    }
    if ($prestartExit -ne 0) {
        $failures.Add("$processName pre-start ownership check failed with exit code $prestartExit.")
        break
    }

    if (Test-Path $shutdownFile) {
        Remove-Item -LiteralPath $shutdownFile -Force
    }

    $arguments = if ($Visible) {
        @("/autostart", "/shutdown-file", $shutdownFile)
    }
    else {
        @("/headless", "/shutdown-file", $shutdownFile, "/stdout-log", $stdoutLog, "/stderr-log", $stderrLog)
    }

    $workingDirectory = Split-Path -Parent $exePath
    $inheritedConfigPath = $env:AO_REBIRTH_CONFIG_PATH
    try {
        if ($useDefaultConfigPath -and $processName -eq "ChatEngine") {
            $env:AO_REBIRTH_CONFIG_PATH = Join-Path $root "AORebirth\Config\ChatEngine.Config.xml"
        }

        # Start-Process inherits these exact process values. Keep selection evidence beside the existing PID metadata.
        $launchGameData = [Environment]::GetEnvironmentVariable("AO_REBIRTH_GAMEDATA_PATH", "Process")
        $launchGameDataOverride = [Environment]::GetEnvironmentVariable("AO_REBIRTH_GAMEDATA_OVERRIDE_PATH", "Process")
        if ($Visible) {
            $process = Start-Process -FilePath $exePath -ArgumentList $arguments -WorkingDirectory $workingDirectory -WindowStyle $windowStyle -PassThru
        }
        else {
            $process = Start-HiddenEngineProcess -ExePath $exePath -Arguments $arguments -WorkingDirectory $workingDirectory
        }
    }
    finally {
        $env:AO_REBIRTH_CONFIG_PATH = $inheritedConfigPath
    }

    $metadata = [ordered]@{
        Engine = $processName
        Pid = $process.Id
        Path = $exePath
        StartedAt = (Get-Date).ToString("o")
        Visible = [bool]$Visible
        Arguments = $arguments
        Ports = $engine.Ports
        StandardOutput = if ($Visible) { $null } else { $stdoutLog }
        StandardError = if ($Visible) { $null } else { $stderrLog }
        ShutdownFile = $shutdownFile
    }

    $metadata | ConvertTo-Json -Depth 4 | Set-Content -Path $pidFile -Encoding UTF8

    $launched.Add(
        [pscustomobject]@{
            Engine = $processName
            Process = $process
            PidFile = $pidFile
            ShutdownFile = $shutdownFile
        })

    if ($null -ne $releaseAttemptInfo) {
        try {
            if ((Get-FileHash -LiteralPath $releaseAttemptPath -Algorithm SHA256).Hash.ToLowerInvariant() -ne $releaseAttemptHash) {
                throw "Build attempt changed during release startup."
            }
            $resolvedGameData = if ([string]::IsNullOrWhiteSpace($launchGameData)) {
                Join-Path (Split-Path -Parent $exePath) "GameData"
            } elseif ([IO.Path]::IsPathRooted($launchGameData.Trim())) {
                [IO.Path]::GetFullPath($launchGameData.Trim())
            } else {
                [IO.Path]::GetFullPath((Join-Path $workingDirectory $launchGameData.Trim()))
            }
            $selection = [ordered]@{
                Engine = $processName
                Pid = $process.Id
                Path = $exePath
                ProcessStartUtc = $process.StartTime.ToUniversalTime().ToString("o")
                CapturedUtc = [DateTime]::UtcNow.ToString("o")
                InheritedGameData = $launchGameData
                InheritedOverride = $launchGameDataOverride
                ResolvedGameDataRoot = [IO.Path]::GetFullPath($resolvedGameData)
                BuildAttemptSha256 = $releaseAttemptHash
                PublicMasterSha = $releaseAttemptInfo.PUBLIC_MASTER_SHA
                GameDataManifest = $releaseAttemptInfo.WINDOWS_GAMEDATA_MANIFEST
                LauncherSha256 = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash.ToLowerInvariant()
            }
            $metadata.ReleaseSelection = $selection
            $metadata | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $pidFile -Encoding UTF8
            $selectionDir = Join-Path (Split-Path -Parent $releaseAttemptPath) "startup-selection"
            [IO.Directory]::CreateDirectory($selectionDir) | Out-Null
            $selectionFile = Join-Path $selectionDir ("{0}-{1}-{2}.json" -f $processName, $process.Id, $process.StartTime.ToUniversalTime().Ticks)
            $selectionStream = [IO.File]::Open($selectionFile, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
            try {
                $selectionBytes = [Text.Encoding]::UTF8.GetBytes(($selection | ConvertTo-Json -Depth 6))
                $selectionStream.Write($selectionBytes, 0, $selectionBytes.Length)
            } finally {
                $selectionStream.Dispose()
            }
        } catch {
            $failures.Add("Release process/data selection could not be recorded: $($_.Exception.Message)")
            break
        }
    }
    Write-Host "Started $($engine.File) pid=$($process.Id)"

    if (-not (Wait-EngineOwnership -EngineName $processName -TimeoutSeconds $StartupTimeoutSeconds -Process $process -Ports $engine.Ports)) {
        $failures.Add("$processName did not establish exact PID ownership of every configured port within $StartupTimeoutSeconds seconds.")
        break
    }

    if ($processName -eq "ZoneEngine_New") {
        Write-Host "[AORebirth Status] engine=ZoneEngine_New processPid=$($process.Id) port=$zonePort ownership=PASS"
    }
    else {
        [void](Invoke-EngineStatusProbe -Arguments @(
            "--engine-required",
            $processName,
            "--expect-pid",
            "$processName=$($process.Id)"
        ))
    }
}

if ($failures.Count -eq 0) {
    if ($WebOnly) {
        $finalStatus = Invoke-EngineStatusProbe -Arguments @("--web-required")
    }
    else {
        $finalStatus = Invoke-EngineStatusProbe -Arguments @("--engine-required", "ChatEngine")
        if ($finalStatus -eq 0) {
            $finalStatus = Invoke-EngineStatusProbe -Arguments @("--engine-required", "LoginEngine")
        }

        $newZoneExePath = Join-Path $engineDir "ZoneEngine_New\ZoneEngine_New.exe"
        $newZoneProcesses = @(Get-ProcessesByExecutablePath -ExpectedPath $newZoneExePath)
        $newZoneListeners = @(Get-NetTCPConnection -State Listen -LocalPort $zonePort -ErrorAction SilentlyContinue)
        if (($newZoneProcesses.Count -ne 1) -or
            ($newZoneListeners.Count -ne 1) -or
            ($newZoneListeners[0].OwningProcess -ne $newZoneProcesses[0].Id)) {
            $finalStatus = 1
        }
        if ($finalStatus -eq 0 -and $WithWeb) {
            $finalStatus = Invoke-EngineStatusProbe -Arguments @("--web-required")
        }
    }
    if ($finalStatus -ne 0) {
        $failures.Add("Final PID-to-port ownership verification failed with exit code $finalStatus.")
    }
}
}
catch {
    $failures.Add("An unexpected engine startup operation failed.")
}

if ($failures.Count -gt 0) {
    for ($index = $launched.Count - 1; $index -ge 0; $index--) {
        $entry = $launched[$index]
        $rollbackStopped = $false
        try {
            Stop-LaunchedEngineProcess -Process $entry.Process -EngineName $entry.Engine -ShutdownFile $entry.ShutdownFile
            $rollbackStopped = $true
        }
        catch {
            $failures.Add("Could not stop exact launched $($entry.Engine) pid=$($entry.Process.Id) during rollback.")
        }
        finally {
            if ($rollbackStopped -and (Test-Path $entry.PidFile)) {
                Remove-Item -LiteralPath $entry.PidFile -Force
            }
            if ($rollbackStopped -and (Test-Path $entry.ShutdownFile)) {
                Remove-Item -LiteralPath $entry.ShutdownFile -Force
            }
        }

        try {
            if ($entry.Engine -eq "ZoneEngine_New") {
                $entry.Process.Refresh()
                if (-not $entry.Process.HasExited) {
                    $failures.Add("ZoneEngine_New cleanup did not stop its managed process.")
                }
                if (Get-NetTCPConnection -State Listen -LocalPort $zonePort -ErrorAction SilentlyContinue) {
                    $failures.Add("ZoneEngine_New cleanup did not release port $zonePort.")
                }
            }
            else {
                $releasedExit = Invoke-EngineStatusProbe -Arguments @("--prestart", $entry.Engine)
                if ($releasedExit -ne 0) {
                    $failures.Add("$($entry.Engine) cleanup did not release its managed process and ports.")
                }
            }
        }
        catch {
            $failures.Add("$($entry.Engine) cleanup ownership verification could not run.")
        }
    }

    Write-Error ("AO Rebirth engine startup failed: " + ($failures -join " "))
}

Write-Host "AO Rebirth engine startup complete."
