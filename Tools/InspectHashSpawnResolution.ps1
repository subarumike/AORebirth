#requires -Version 7.6
<#
.SYNOPSIS
Inspects a local ZoneEngine package's hash-spawn point registrations and template resolution.
.DESCRIPTION
The reader starts a separate PowerShell process, runs the production GameData and
HashSpawnSystem initializer, and writes a JSON report. It does not tick or start a
playfield, spawn actors, connect to the game database, or contact any live service.
Point detail is included for explicitly requested playfields.
Static points delegated to a standalone shop report the existing owner and its authored identity.
Identity-only points report confirmed identity and independent evidence coverage without a spawn profile.
Set AO_REBIRTH_PWSH_EXE when the CMD wrapper needs a specific PowerShell host.
.EXAMPLE
Tools\InspectHashSpawnResolution.cmd -EngineDll AORebirth\Built\Debug\ZoneEngine_New\ZoneEngine_New.dll -GameData GameData -Playfield 6553,655 -Output .local\spawn-scan.json
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$EngineDll,

    [Parameter(Mandatory)]
    [string]$GameData,

    [string]$Overlay,

    [string[]]$Playfield,

    [string]$ConfigPath,

    [Parameter(Mandatory)]
    [string]$Output,

    [ValidateRange(1, 3600)]
    [int]$TimeoutSeconds = 180,

    [Parameter(DontShow)]
    [switch]$Worker
)

$ErrorActionPreference = 'Stop'

if (-not $Worker) {
    $start = [System.Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($argument in @('-NoLogo', '-NoProfile', '-File', $PSCommandPath, '-Worker',
            '-EngineDll', $EngineDll, '-GameData', $GameData, '-Output', $Output)) {
        $start.ArgumentList.Add($argument)
    }
    foreach ($option in @{ Overlay = $Overlay; Playfield = $Playfield -join ','; ConfigPath = $ConfigPath }.GetEnumerator()) {
        if ($option.Value) {
            $start.ArgumentList.Add('-' + $option.Key)
            $start.ArgumentList.Add($option.Value)
        }
    }
    $process = [System.Diagnostics.Process]::Start($start)
    try {
        $outputTask = $process.StandardOutput.ReadToEndAsync()
        $errorTask = $process.StandardError.ReadToEndAsync()
        Write-Output "Hash-spawn resolver inspection timeout is $TimeoutSeconds seconds."
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Kill($true)
            throw "Hash-spawn resolver inspection timed out after $TimeoutSeconds seconds."
        }
        [Console]::Out.Write($outputTask.GetAwaiter().GetResult())
        [Console]::Error.Write($errorTask.GetAwaiter().GetResult())
        exit $process.ExitCode
    } finally {
        $process.Dispose()
    }
}

function Get-InternalProperty($Target, [string]$Name) {
    $flags = [System.Reflection.BindingFlags]'Instance, Public, NonPublic'
    $property = $Target.GetType().GetProperty($Name, $flags)
    if (-not $property) { throw "Missing $Name on $($Target.GetType().FullName)." }
    return ,$property.GetValue($Target)
}

function Get-Hash([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Assert-OutputOutsideInputs([string]$Destination, [string]$InputRoot) {
    if (-not $InputRoot) { return }
    $relative = [IO.Path]::GetRelativePath($InputRoot, $Destination)
    if (-not [IO.Path]::IsPathRooted($relative) -and $relative -ne '..' -and
        -not $relative.StartsWith('..' + [IO.Path]::DirectorySeparatorChar)) {
        throw "Choose an output path outside the input directory $InputRoot."
    }
}

$EngineDll = (Resolve-Path -LiteralPath $EngineDll).Path
$engineRoot = Split-Path -Parent $EngineDll
$GameData = (Resolve-Path -LiteralPath $GameData).Path
if ($Overlay) { $Overlay = (Resolve-Path -LiteralPath $Overlay).Path }
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
Assert-OutputOutsideInputs $Output $GameData
Assert-OutputOutsideInputs $Output $Overlay
Assert-OutputOutsideInputs $Output $engineRoot

$playfieldIds = [System.Collections.Generic.SortedSet[int]]::new()
if ($Playfield) {
    foreach ($text in ($Playfield -join ',').Split(',')) {
        $id = 0
        if (-not [int]::TryParse($text, [ref]$id) -or $id -le 0) {
            throw "Expected a positive playfield ID, found $text."
        }
        [void]$playfieldIds.Add($id)
    }
} else {
    foreach ($path in @($GameData, $Overlay) | Where-Object { $_ }) {
        $root = Join-Path $path 'Playfields'
        if (-not (Test-Path -LiteralPath $root -PathType Container)) { continue }
        foreach ($directory in Get-ChildItem -LiteralPath $root -Directory) {
            $id = 0
            if ([int]::TryParse($directory.Name, [ref]$id) -and $id -gt 0) {
                [void]$playfieldIds.Add($id)
            }
        }
    }
}

$env:AO_REBIRTH_GAMEDATA_PATH = $GameData
$env:AO_REBIRTH_GAMEDATA_OVERRIDE_PATH = $Overlay
if ($ConfigPath) {
    $env:AO_REBIRTH_CONFIG_PATH = (Resolve-Path -LiteralPath $ConfigPath).Path
} elseif (-not $env:AO_REBIRTH_CONFIG_PATH) {
    $env:AO_REBIRTH_CONFIG_PATH = Join-Path $engineRoot 'Config.xml'
}

$searchPaths = @($engineRoot)
$aspnetCore = Join-Path $env:ProgramFiles 'dotnet/shared/Microsoft.AspNetCore.App'
if (Test-Path -LiteralPath $aspnetCore -PathType Container) {
    $searchPaths += @(Get-ChildItem -LiteralPath $aspnetCore -Directory |
        Where-Object { ($_.Name -as [version]) -and ([version]$_.Name).Major -eq [Environment]::Version.Major } |
        Sort-Object -Property { [version]$_.Name } -Descending | Select-Object -ExpandProperty FullName)
}

$loadContext = [System.Runtime.Loader.AssemblyLoadContext]::Default
[System.Func[System.Runtime.Loader.AssemblyLoadContext, System.Reflection.AssemblyName, System.Reflection.Assembly]]$resolve = {
    param($Context, $AssemblyName)
    foreach ($directory in $searchPaths) {
        $path = Join-Path $directory ($AssemblyName.Name + '.dll')
        if (Test-Path -LiteralPath $path -PathType Leaf) { return $Context.LoadFromAssemblyPath($path) }
    }
    return $null
}.GetNewClosure()
$loadContext.add_Resolving($resolve)
$private = [System.Reflection.BindingFlags]'Instance, NonPublic'

try {
    [void]$loadContext.LoadFromAssemblyPath($EngineDll)
    foreach ($dependency in @('NLog', 'Microsoft.Extensions.DependencyInjection.Abstractions', 'Microsoft.Extensions.DependencyInjection')) {
        [void]$loadContext.LoadFromAssemblyName([System.Reflection.AssemblyName]::new($dependency))
    }

    $logging = [NLog.Config.LoggingConfiguration]::new()
    $console = [NLog.Targets.ConsoleTarget]::new('hash-spawn-inspection')
    $console.Layout = '${message}'
    $logging.AddRule([NLog.LogLevel]::Error, [NLog.LogLevel]::Fatal, $console)
    [NLog.LogManager]::Configuration = $logging
    $logger = [ZoneEngine_New.Core.Logging.NLogZoneLogger]::new()
    $data = [ZoneEngine_New.Core.GameData.GameDataStore]::new($logger, $null)
    $items = [ZoneEngine_New.Core.Inventory.ItemTemplateCatalog]::new($data, $logger)
    $builder = [ZoneEngine_New.Core.Inventory.ItemBuilder]::new($items, $logger)
    $minter = [ZoneEngine_New.Core.Inventory.HashItemMinter]::new($data, $items, $builder)

    $gameplayPath = Join-Path (Split-Path -Parent $GameData) 'Config/Gameplay.json'
    if (-not (Test-Path -LiteralPath $gameplayPath -PathType Leaf)) {
        $gameplayPath = Join-Path $engineRoot 'Config/Gameplay.json'
    }
    $gameplay = [ZoneEngine_New.Core.Configuration.GameplaySettings]::Load($gameplayPath)
    $services = [Microsoft.Extensions.DependencyInjection.ServiceCollection]::new()
    [void][Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions]::AddSingleton(
        $services, [ZoneEngine_New.Core.Inventory.IItemTemplateCatalog], $items)
    $provider = [Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions]::BuildServiceProvider($services)

    $playfieldType = [ZoneEngine_New.Core.Playfield.Playfield]
    $identityField = $playfieldType.GetField('<Identity>k__BackingField', $private)
    $resourceField = $playfieldType.GetField('<ResourceId>k__BackingField', $private)
    $serviceField = $playfieldType.GetField('_serviceProvider', $private)
    $systemType = [ZoneEngine_New.Core.Playfield.HashSpawnSystem]
    $pointsField = $systemType.GetField('_allPoints', $private)
    $pendingProperty = $pointsField.FieldType.GenericTypeArguments[0].GetProperty('PendingIdentity', $private)
    $spawnConstructor = [ZoneEngine_New.Core.Playfield.SpawnService].GetConstructors()[0]
    $parameters = $spawnConstructor.GetParameters()
    # Only the spawn service's read-only static-template lookup is used during registration.
    $manager = [System.Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($parameters[4].ParameterType)
    $flush = [System.Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($parameters[8].ParameterType)
    $trade = [System.Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($parameters[9].ParameterType)
    $snapshot = [System.Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($parameters[10].ParameterType)
    $templateBuffer = [System.Collections.Generic.List[ZoneEngine_New.Core.Mobs.MobTemplate]]::new()
    $catalog = Get-InternalProperty $data 'LoadedNpcTemplates'
    $familyField = $catalog.GetType().GetField('_families', $private)
    $families = $familyField.GetValue($catalog)
    $fallbackHash = [ZoneEngine_New.Core.Mobs.MobTemplate]::FallbackHash
    $monsterDataStat = [int][SmokeLounge.AOtomation.Messaging.GameData.CharacterStat]::MonsterData
    $possibleFallbackFamilies = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    [void]$possibleFallbackFamilies.Add($fallbackHash)
    do {
        $changed = $false
        foreach ($entry in $families.GetEnumerator()) {
            foreach ($child in $entry.Value) {
                if ($possibleFallbackFamilies.Contains($child) -and $possibleFallbackFamilies.Add($entry.Key)) {
                    $changed = $true
                    break
                }
            }
        }
    } while ($changed)
    [void]$possibleFallbackFamilies.Remove($fallbackHash)

    $resolved = [System.Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
    $playfields = [System.Collections.Generic.List[object]]::new()
    $failures = [System.Collections.Generic.List[object]]::new()
    foreach ($playfieldId in $playfieldIds) {
        try {
            $hosted = [System.Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($playfieldType)
            $identity = [Activator]::CreateInstance($identityField.FieldType)
            $identity.Type = 'Playfield2'
            $identity.Instance = $playfieldId
            $identityField.SetValue($hosted, $identity)
            $resourceField.SetValue($hosted, $playfieldId)
            $serviceField.SetValue($hosted, $provider)
            $registry = [ZoneEngine_New.Core.Playfield.DynelRegistry]::new()
            $locality = [ZoneEngine_New.Core.Playfield.Locality.PlayfieldLocality]::new(
                $playfieldId, $data.GetPlayfieldMetaData($playfieldId))
            $spawn = $spawnConstructor.Invoke(@(
                $provider, $registry, $logger, $hosted, $manager, $data, $builder, $minter, $flush, $trade, $snapshot
            ))
            $system = $systemType::new($hosted, $spawn, $data, $logger, $gameplay)
            $system.Initialize($locality)
            $points = $pointsField.GetValue($system)
            $counts = [ordered]@{ npc = 0; static = 0; fallback = 0; fallback_disabled = 0; possible_family_fallback = 0; unspawnable = 0 }
            $fallbackHashes = [System.Collections.Generic.Dictionary[string, int]]::new([StringComparer]::Ordinal)
            $details = [System.Collections.Generic.List[object]]::new()
            $standaloneShopCount = 0
            foreach ($point in $points) {
                $key = Get-InternalProperty $point 'HashText'
                $source = Get-InternalProperty $point 'Source'
                $isStatic = Get-InternalProperty $point 'IsStatic'
                $binding = $source.PSObject.Properties['NpcTemplateHash']
                $effective = if (-not $isStatic -and $binding -and $binding.Value) { $binding.Value } else { $key }
                $pendingIdentity = if ($pendingProperty) { $pendingProperty.GetValue($point) }
                $observedBranches = @()
                $shopOwner = $null
                $chance = Get-InternalProperty $point 'RespawnChance'
                if ($pendingIdentity) {
                    $classification = 'identity_only'
                } elseif ($isStatic) {
                    $classification = 'static'
                    $shopBinding = $source.PSObject.Properties['StandaloneShopKey']
                    if ($shopBinding -and $shopBinding.Value) {
                        $shopKey = $shopBinding.Value
                        $shops = @($data.GetPlayfieldNpcs($playfieldId).StandaloneShops |
                            Where-Object { $_.Key -ceq $shopKey })
                        if ($shops.Count -ne 1) { throw "Expected one authored standalone shop for $shopKey." }
                        $shop = $shops[0]
                        $shopOwner = [ordered]@{
                            key = $shop.Key
                            instance_id = $shop.Vendor.InstanceId
                            template_id = $shop.Vendor.TemplateId
                            position = $shop.Position
                            rotation = $shop.Rotation
                            provenance = $shop.Provenance
                        }
                        $standaloneShopCount++
                    }
                } else {
                    $level = [Math]::Max(1, $source.MinLevel)
                    $cacheKey = "$effective/$level"
                    if (-not $resolved.ContainsKey($cacheKey)) {
                        $templateBuffer.Clear()
                        $data.CollectMobSpawns($effective, $level, $templateBuffer)
                        $branches = @($templateBuffer | Where-Object { [ZoneEngine_New.Core.Mobs.NpcTemplateValidation]::CanSpawn($_) })
                        $classification = if ($possibleFallbackFamilies.Contains($effective)) {
                            'possible_family_fallback'
                        } elseif (@($branches | Where-Object UnresolvedPlaceholder).Count -gt 0) {
                            'fallback'
                        } elseif ($branches.Count -gt 0) {
                            'npc'
                        } else {
                            'unspawnable'
                        }
                        $resolved[$cacheKey] = [ordered]@{
                            classification = $classification
                            branches = @($branches | ForEach-Object {
                                [ordered]@{ hash = $_.Hash; name = $_.Name; template_id = $_.TemplateId; monster_data = $_.Stats[$monsterDataStat] }
                            })
                        }
                    }
                    $classification = $resolved[$cacheKey].classification
                    $observedBranches = $resolved[$cacheKey].branches
                    if ($classification -eq 'fallback') {
                        if ($chance -gt 0) {
                            $count = 0
                            [void]$fallbackHashes.TryGetValue($key, [ref]$count)
                            $fallbackHashes[$key] = $count + 1
                        } else {
                            $classification = 'fallback_disabled'
                        }
                    }
                }
                if (-not $counts.Contains($classification)) { $counts[$classification] = 0 }
                $counts[$classification]++
                if ($Playfield) {
                    $detail = [ordered]@{
                        spawn_hash = $key
                        manifest_hash = $source.ManifestHash
                        effective_hash = $effective
                        key = Get-InternalProperty $point 'Key'
                        district = $source.DistrictIndex
                        cell = Get-InternalProperty $point 'CellId'
                        position = $source.Position
                        additional_points = $source.AdditionalPoints
                        radius = $source.Radius
                        min_level = $source.MinLevel
                        max_level = $source.MaxLevel
                        respawn_seconds = Get-InternalProperty $point 'RespawnTimeSeconds'
                        chance_percent = $chance
                        static_template_id = $source.StaticTemplateId
                        classification = $classification
                        npc_family_children = if ($families.ContainsKey($effective)) { @($families[$effective]) }
                        observed_resolver_branches_at_min_level = $observedBranches
                    }
                    if ($shopOwner) { $detail.standalone_shop_owner = $shopOwner }
                    if ($pendingIdentity) {
                        $catMesh = 0
                        $detail.identity = [ordered]@{
                            name = $pendingIdentity.Name
                            monster_data = $pendingIdentity.MonsterData
                            inherited_cat_mesh = if ($null -ne $pendingIdentity.MonsterData -and $data.TryGetCatMesh($pendingIdentity.MonsterData, [ref]$catMesh)) { $catMesh }
                            appearance = $pendingIdentity.Appearance.ToString().ToLowerInvariant()
                            stats = $pendingIdentity.Stats.ToString().ToLowerInvariant()
                            behavior = $pendingIdentity.Behavior.ToString().ToLowerInvariant()
                            loot = $pendingIdentity.Loot.ToString().ToLowerInvariant()
                            provenance = $pendingIdentity.Provenance
                        }
                        $variants = $pendingIdentity.PSObject.Properties['ObservedMonsterData']
                        if ($variants -and -not $variants.Value.IsDefault) {
                            $detail.identity.observed_monster_data = @($variants.Value)
                        }
                    }
                    $details.Add($detail)
                }
            }
            $row = [ordered]@{
                playfield = $playfieldId
                registered_points = $points.Count
                counts = $counts
                standalone_shop_owned_points = $standaloneShopCount
                fallback_hashes = @($fallbackHashes.GetEnumerator() | Sort-Object Key | ForEach-Object {
                    [ordered]@{ hash = $_.Key; placements = $_.Value }
                })
            }
            if ($counts.Contains('identity_only')) { $row.spawn_enabled_points = $points.Count - $counts.identity_only }
            if ($Playfield) { $row.placements = $details }
            $playfields.Add($row)
        } catch {
            $failures.Add([ordered]@{ playfield = $playfieldId; error = $_.Exception.Message })
        }
    }

    $npcPath = Join-Path $GameData 'NpcTemplates.json'
    $itemPath = Join-Path $GameData 'ItemTemplates.json'
    if ($Overlay) {
        $npcOverride = Join-Path $Overlay 'NpcTemplates.json'
        $itemOverride = Join-Path $Overlay 'ItemTemplates.json'
        if (Test-Path -LiteralPath $npcOverride -PathType Leaf) { $npcPath = $npcOverride }
        if (Test-Path -LiteralPath $itemOverride -PathType Leaf) { $itemPath = $itemOverride }
    }
    $report = [ordered]@{
        schema_version = 1
        inspection = 'Production hash-spawn registration replay. Explicit fallback family references are reported separately from deterministic missing-template fallback.'
        engine_dll = $EngineDll
        engine_sha256 = Get-Hash $EngineDll
        game_data = $GameData
        override_directory = $Overlay
        npc_catalog_sha256 = Get-Hash $npcPath
        item_catalog_sha256 = Get-Hash $itemPath
        gameplay_config = $gameplayPath
        halloween_enabled = $gameplay.Events.Halloween.Enabled
        scanned_playfields = $playfields.Count
        playfields = $playfields
        failures = $failures
    }
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $Output))
    $report | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $Output -Encoding utf8
    Write-Output "HASH_SPAWN_PLAYFIELDS=$($playfields.Count) SCAN_FAILURES=$($failures.Count)"
    if ($failures.Count) { throw "Some playfields could not be inspected. See $Output." }
} finally {
    if ($provider) { $provider.Dispose() }
    $loadContext.remove_Resolving($resolve)
}
