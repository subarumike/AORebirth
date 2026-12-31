namespace ZoneEngine_New.Core.Playfield
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text.Json;

    using AORebirth.Core.GameData;
    using AORebirth.Core.Vector;
    using AORebirth.Enums;
    using AORebirth.Interfaces.Persistence.World;
    using AORebirth.World.Contracts;

    using Utility;

    using ZoneEngine_New.Core.Configuration;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Logging;
    using ZoneEngine_New.Core.Mobs;
    using ZoneEngine_New.Core.Nanos;
    using ZoneEngine_New.Core.Playfield.Locality;

    using CharacterStat = SmokeLounge.AOtomation.Messaging.GameData.CharacterStat;

    internal enum HashSpawnState
    {
        Alive = 0,
        Dead = 1
    }

    /// <summary>
    /// Rotation spawn shorts are degrees. The client stores
    /// rotationMid = angle * 2 * pi / 360 and rotationWidth = width * 2 * pi / 360.
    /// </summary>
    internal static class SpawnHeading
    {
        internal static float ToRadians(int degrees)
        {
            return degrees * (MathF.PI * 2f / 360f);
        }

        /// <summary>Cone centre. Yaw around Y, matching the heading <c>CharacterMotor</c> writes.</summary>
        internal static Quaternion FromFacingDegrees(int angleDegrees)
        {
            return FromYawRadians(ToRadians(angleDegrees));
        }

        /// <summary>
        /// Uniform sample inside the facing cone. <paramref name="unitRandom"/> is [0, 1]:
        /// 0 is mid - width/2, 1 is mid + width/2.
        /// </summary>
        internal static Quaternion Sample(int angleDegrees, int widthDegrees, double unitRandom)
        {
            float mid = ToRadians(angleDegrees);
            float width = ToRadians(widthDegrees);
            float yaw = mid + (((float)unitRandom - 0.5f) * width);
            return FromYawRadians(yaw);
        }

        static Quaternion FromYawRadians(float yawRadians)
        {
            float half = yawRadians * 0.5f;
            return new Quaternion(0, MathF.Sin(half), 0, MathF.Cos(half));
        }
    }

    /// <summary>One candidate centre, facing cone, and radius for a hash spawn point.</summary>
    internal readonly struct SpawnSite
    {
        internal SpawnSite(Vector3 centre, int facingDegrees, int widthDegrees, float radius)
        {
            Centre = centre;
            FacingDegrees = facingDegrees;
            WidthDegrees = widthDegrees;
            Heading = SpawnHeading.FromFacingDegrees(facingDegrees);
            Radius = Math.Max(0f, radius);
        }

        internal Vector3 Centre { get; }

        internal int FacingDegrees { get; }

        internal int WidthDegrees { get; }

        /// <summary>Cone centre. A live spawn samples uniformly inside the width.</summary>
        internal Quaternion Heading { get; }

        internal float Radius { get; }
    }

    internal sealed record HashSpawnFollowUp(
        string Hash, int Level, Vector3 Position, Vector3 Offset, int FacingDegrees,
        int DelaySeconds, int ItemLowId, int ItemHighId)
    {
        internal bool Matches(ItemTemplate item)
            => item.SpellList.TryGetValue(EventType.OnTerminate, out List<ItemSpell>? spells)
                && spells.Any(Matches);

        // Argument 6 is the native TimeExist. Post-expiry reset behavior is unverified.
        private bool Matches(ItemSpell spell)
            => spell.Is(FunctionType.DelayedSpawnNpc) && spell.Target == (int)ItemTarget.Wearer
                && spell.Requirements.Count == 0 && spell.ArgumentCount == 9
                && spell.TryReadString(0, out string hash) && hash == Hash
                && ReadMatches(spell, 1, Level)
                && ReadMatches(spell, 2, Offset.xf) && ReadMatches(spell, 3, Offset.yf) && ReadMatches(spell, 4, Offset.zf)
                && ReadMatches(spell, 5, FacingDegrees) && ReadMatches(spell, 7, DelaySeconds) && ReadMatches(spell, 8, 0);

        private static bool ReadMatches(ItemSpell spell, int index, double expected)
            => spell.TryReadInt(index, out int actual) && actual == expected;
    }

    /// <summary>
    /// Runtime HashSpawnPoint: district spawn entry plus Alive/Dead state and the dynels it owns.
    /// A SpawnAll parent owns one dynel per branch.
    /// </summary>
    internal sealed class HashSpawnPoint
    {
        internal HashSpawnPoint(
            string hashText,
            SpawnSite[] sites,
            int respawnTimeSeconds,
            int respawnChance,
            int minLevel,
            int maxLevel,
            int cellId,
            PlayfieldSpawnEntry source,
            bool isStatic)
        {
            ArgumentNullException.ThrowIfNull(sites);
            ArgumentNullException.ThrowIfNull(source);
            if (sites.Length == 0)
                throw new ArgumentException("At least one spawn site is required.", nameof(sites));

            HashText = hashText;
            Sites = sites;
            RespawnTimeSeconds = respawnTimeSeconds;
            RespawnChance = Math.Clamp(respawnChance, 0, 100);
            MinLevel = minLevel;
            MaxLevel = maxLevel;
            CellId = cellId;
            Source = source;
            IsStatic = isStatic;
            State = HashSpawnState.Dead;
            NextSpawnTime = DateTime.UtcNow;
            _members = new List<Dynel>();
        }

        readonly List<Dynel> _members;

        internal string HashText { get; }

        internal PlayfieldSpawnEntry Source { get; }

        internal SpawnSite[] Sites { get; }

        internal int RespawnTimeSeconds { get; }

        /// <summary>Percent chance (0-100) to spawn when state is Dead and the timer has elapsed.</summary>
        internal int RespawnChance { get; }

        internal int MinLevel { get; }

        internal int MaxLevel { get; }

        internal int CellId { get; }

        /// <summary>Hash resolved to an item template, not an NPC template; spawns a static dynel.</summary>
        internal bool IsStatic { get; }
        /// <summary>An established identity kept in the placement inventory until a spawn profile is authored.</summary>
        internal NpcIdentity? PendingIdentity { get; init; }

        internal HashSpawnState State { get; set; }

        internal DateTime NextSpawnTime { get; set; }

        // Set only by a template with an authored spawn restriction. An elapsed deadline is meaningful.
        internal DateTime? ProtectionExpiresUtc { get; set; }

        /// <summary>
        /// The point has spawned since the playfield loaded. Its first spawn skips the respawn chance, so a fresh
        /// playfield starts populated; later respawns roll as usual.
        /// </summary>
        internal bool HasSpawned { get; set; }

        /// <summary>False for one-shot points (quest dungeons): once its NPC is killed the point never spawns again.</summary>
        internal bool RespawnsAfterDeath { get; init; } = true;

        /// <summary>
        /// A Districts.json point: its NPCs are scattered over the navmesh around the point when they spawn and wander
        /// there (Gameplay.json wander).
        /// </summary>
        internal bool Wanders { get; init; }

        /// <summary>NpcScripts binding key (<see cref="NpcScripts.SpawnPointKey"/>): hash, position and stack ordinal.</summary>
        internal string? Key { get; set; }

        internal HashSpawnFollowUp? FollowUp { get; set; }
        internal NanoSpell? WorldShield { get; set; }
        internal bool Durable => FollowUp != null || WorldShield != null;
        internal WorldSpawnLifecycleState? Lifecycle { get; set; }
        internal WorldSpawnPhase Phase => Lifecycle?.Phase ?? WorldSpawnPhase.Ready;
        internal bool LifecycleWritePending { get; set; }
        internal bool LifecycleFaulted { get; set; }
        internal bool ProgressQueued { get; set; }
        internal bool ProgressDirty { get; set; }
        internal bool SleepDeferred { get; set; }
        internal Action<bool>? DeferredTermination { get; set; }
        internal Action<CharacterStat, int, int, bool>? ObserveHealth { get; set; }

        /// <summary>Accepted mission branches; keep their ordinals through sleep and reconstruction.</summary>
        internal MobTemplate[]? FrozenTemplates { get; init; }

        internal Action<NpcCharacter, int>? OnBranchSpawned { get; init; }

        internal Func<int, bool>? IsBranchKilled { get; init; }
        internal Func<DateTime, bool>? ActivationReady { get; init; }

        /// <summary>Optional mission seed for repeatable radius and heading rolls, independent of surviving branches.</summary>
        internal int? InitialTransformSeed { get; init; }

        /// <summary>A one-shot point whose NPC was killed.</summary>
        internal bool Retired { get; set; }

        internal bool SeasonClosed { get; set; }

        /// <summary>The level the current spawn rolled, and the statics it picked.</summary>
        internal int? RolledLevel { get; set; }

        internal HashInstance[]? RolledStatics { get; set; }

        /// <summary>
        /// A sleep-despawned roll: the point wakes with these NPCs (or statics) at this level instead of rolling again, so
        /// leaving and returning cannot re-roll a category point for its rare. Only a kill frees the point to roll anew.
        /// </summary>
        internal bool HoldsRoll { get; set; }

        internal readonly record struct HeldMob(MobTemplate Template, IReadOnlyDictionary<int, Buff?>? WearRestrictions);

        internal HeldMob[]? HeldMobs { get; set; }

        internal int MemberCount => _members.Count;

        internal void AddMember(Dynel member)
        {
            ArgumentNullException.ThrowIfNull(member);
            _members.Add(member);
        }

        internal bool RemoveMember(Dynel member)
            => _members.Remove(member);

        internal Dynel[] MembersSnapshot()
            => _members.ToArray();
    }

    /// <summary>
    /// Loads Spawns.json and the district spawn tables in Districts.json, assigns points to cells,
    /// and drives spawn/despawn from cell heat.
    /// </summary>
    public sealed partial class HashSpawnSystem
    {
        /// <summary>Cap catch-up chance rolls so long sleep cannot explode roll count.</summary>
        private const int MaxCatchUpRolls = 64;

        private readonly Playfield _playfield;
        private readonly SpawnService _spawnService;
        private readonly IGameData _gameData;
        private readonly IZoneLogger _logger;
        private readonly GameplayEvents? _events;
        private readonly List<HashSpawnPoint> _seasonalPoints = new();
        private GameplayEvents.Schedule? _lastSchedule;
        private long _lastMinute = -1;
        private readonly IWorldSpawnLifecycleDao? _lifecycleDao;
        private readonly TimeProvider _clock;
        private readonly Dictionary<int, List<HashSpawnPoint>> _pointsByCell = new();
        private readonly List<HashSpawnPoint> _allPoints = new();
        private readonly Dictionary<string, List<HashSpawnPoint>> _pointsByHash = new(StringComparer.Ordinal);
        private readonly Dictionary<Dynel, HashSpawnPoint> _pointBySpawned = new();
        private int _spawnRate = 1;
        private bool _initialized;
        private bool _encounterRespawnsDisabled;
        private CellGrid? _grid;

        public HashSpawnSystem(
            Playfield playfield,
            SpawnService spawnService,
            IGameData gameData,
            IZoneLogger logger,
            GameplaySettings? gameplay = null,
            IWorldSpawnLifecycleDao? lifecycleDao = null,
            TimeProvider? clock = null)
        {
            ArgumentNullException.ThrowIfNull(playfield);
            ArgumentNullException.ThrowIfNull(spawnService);
            ArgumentNullException.ThrowIfNull(gameData);
            ArgumentNullException.ThrowIfNull(logger);

            _playfield = playfield;
            _spawnService = spawnService;
            _gameData = gameData;
            _logger = logger;
            _events = gameplay?.Events;
            _lifecycleDao = lifecycleDao;
            _clock = clock ?? TimeProvider.System;
        }

        private DateTime Now => _clock.GetUtcNow().UtcDateTime;

        /// <summary>Cancels pending respawns in this instance. Surviving and never-activated placements are retained.</summary>
        internal void DisableEncounterRespawns()
        {
            _playfield.RequireTick();
            if (_encounterRespawnsDisabled)
                return;

            _encounterRespawnsDisabled = true;
            foreach (HashSpawnPoint point in _allPoints)
            {
                if (point.State == HashSpawnState.Dead && point.HasSpawned && EncounterRespawnSuppressed(point))
                    RetireEncounterPoint(point);
            }
        }

        /// <summary>Retires ordinary placements in this playfield without completing defeat or corpse callbacks.</summary>
        internal void RetireQuestPopulation(IReadOnlyList<string> hashes)
        {
            _playfield.RequireTick();
            foreach (string hash in hashes)
            {
                if (!_pointsByHash.TryGetValue(hash, out List<HashSpawnPoint>? points))
                    continue;

                foreach (HashSpawnPoint point in points)
                {
                    if (point.Retired || point.IsStatic || point.Durable || point.Source.StandaloneShopKey != null)
                        continue;

                    RetireEncounterPoint(point);
                    point.HeldMobs = null;
                    point.HoldsRoll = false;
                    point.SleepDeferred = false;
                    foreach (Dynel member in point.MembersSnapshot())
                    {
                        // A confirmed death can still be waiting to publish its corpse.
                        if (member is not NpcCharacter { IsDead: false } npc)
                            continue;

                        StopTrackingMob(point, npc);
                        _pointBySpawned.Remove(npc);
                        point.RemoveMember(npc);
                        _spawnService.DespawnNpc(npc);
                    }
                }
            }
        }

        private bool EncounterRespawnSuppressed(HashSpawnPoint point)
            => _encounterRespawnsDisabled && point.Source.SuppressRespawnAfterEncounterProgress;

        private static void RetireEncounterPoint(HashSpawnPoint point)
        {
            point.Retired = true;
            point.NextSpawnTime = DateTime.MaxValue;
        }

        internal int PointCount => _allPoints.Count;

        internal bool TryGetSpawnPoint(Dynel dynel, out HashSpawnPoint point)
        {
            ArgumentNullException.ThrowIfNull(dynel);
            return _pointBySpawned.TryGetValue(dynel, out point!);
        }

        /// <summary>Called once after playfield DI is ready.</summary>
        public void Initialize(PlayfieldLocality locality)
        {
            ArgumentNullException.ThrowIfNull(locality);
            if (_initialized)
                return;

            _initialized = true;
            _spawnRate = locality.Policy.SpawnRate;
            _grid = locality.Grid;
            LoadSpawns(locality.Grid);
            RefreshSeasonalEvents();
            LoadDistrictSpawns(locality.Grid);
            AssignSpawnPointKeys();
            BindFollowUps(locality.Grid);
            locality.AttachHashSpawns(
                _pointsByCell.Keys,
                ScriptedSpawnCells(),
                OnCellSleep,
                OnCellTick,
                OnIndoorSpawnTick);

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "HashSpawnSystem ready playfield={0} points={1} spawnCells={2} spawnRate={3}",
                    _playfield.Identity.Instance,
                    _allPoints.Count,
                    _pointsByCell.Count,
                    _spawnRate));
        }

        private void LoadSpawns(CellGrid grid)
        {
            PlayfieldSpawnsData data = _gameData.GetPlayfieldSpawns(_playfield.ResourceId);
            PlayfieldSpawnEntry[] entries = data.Spawns ?? [];
            SpawnExclusionCatalog exclusions = _gameData.SpawnExclusions;
            var boundShops = new HashSet<string>(StringComparer.Ordinal);
            int skipped = 0;
            int excluded = 0;

            foreach (PlayfieldSpawnEntry entry in entries)
            {
                if (!SpawnContentValidation.IsValid(entry))
                {
                    skipped++;
                    continue;
                }
                string spawnHash = entry.HashText ?? string.Empty;
                if (HasInactiveEvent(entry))
                {
                    skipped++;
                    continue;
                }

                string? hashText = entry.HashText;
                if (string.IsNullOrEmpty(hashText))
                {
                    skipped++;
                    continue;
                }

                // SpawnExclusions.json: points left out on purpose, before any template lookup or warning.
                if (exclusions.Excludes(hashText, _playfield.ResourceId))
                {
                    excluded++;
                    continue;
                }

                if (entry.StaticTemplateId is int templateId && !_spawnService.HasStaticTemplate(templateId))
                {
                    _logger.Warn($"Skipping static placement hash={spawnHash}: template={templateId} not found");
                    skipped++;
                    continue;
                }

                if (entry.StandaloneShopKey is string shopKey
                    && (!MatchesStandaloneShop(entry, shopKey) || !boundShops.Add(shopKey)))
                {
                    _logger.Warn($"Skipping invalid standalone shop binding hash={spawnHash}, shop={shopKey}");
                    skipped++;
                    continue;
                }

                bool seasonal = EventMaster(entry) != null;
                string? npcBinding = entry.NpcTemplateHash;
                bool staticBinding = entry.StaticTemplateId.HasValue || entry.StandaloneShopKey != null;
                var pendingIdentity = !staticBinding && _gameData.TryGetIdentityOnlyNpc(npcBinding ?? spawnHash, out var identity)
                    ? identity : null;
                bool isStatic = staticBinding
                    || (npcBinding == null && pendingIdentity == null && _gameData.IsStaticSpawnHash(spawnHash));
                if (entry.SuppressRespawnAfterEncounterProgress && isStatic)
                {
                    _logger.Warn($"Skipping invalid NPC encounter respawn policy on static placement hash={spawnHash}");
                    skipped++;
                    continue;
                }
                bool isMob = !isStatic && pendingIdentity == null && (npcBinding == null
                    ? (!seasonal || _gameData.CanBindNpcSpawn(spawnHash)) && HasSpawnableMob(spawnHash, entry.MinLevel)
                    : _gameData.CanBindNpcSpawn(npcBinding));
                if (!isMob && !isStatic && pendingIdentity == null)
                {
                    _logger.Warn(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Hash spawn skipped: unresolved or invalid template={0}, playfield={1}",
                            npcBinding ?? spawnHash,
                            _playfield.Identity.Instance));
                    skipped++;
                    continue;
                }

                if (entry.Position == null || entry.Position.Length < 3)
                {
                    skipped++;
                    continue;
                }

                Vector3 primaryPosition = new Vector3(entry.Position[0], entry.Position[1], entry.Position[2]);
                if (!grid.TryResolveCell(primaryPosition, out Cell cell))
                {
                    _logger.Warn(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Hash spawn skipped OOB hash={0} pos=({1},{2},{3}) playfield={4}",
                            hashText,
                            primaryPosition.xf,
                            primaryPosition.yf,
                            primaryPosition.zf,
                            _playfield.Identity.Instance));
                    skipped++;
                    continue;
                }

                SpawnSite[] sites = BuildSites(entry, primaryPosition);
                if (sites.Length == 0)
                {
                    skipped++;
                    continue;
                }

                HashSpawnPoint point = new HashSpawnPoint(
                    spawnHash,
                    sites,
                    Math.Max(0, entry.RespawnTime),
                    entry.RespawnChance,
                    entry.MinLevel,
                    entry.MaxLevel,
                    cell.Id,
                    entry,
                    isStatic) { PendingIdentity = pendingIdentity };

                // Keep the placement key for evidence review while excluding it from actor scheduling and lookup.
                if (pendingIdentity != null)
                {
                    _allPoints.Add(point);
                    continue;
                }

                if (!_pointsByCell.TryGetValue(cell.Id, out List<HashSpawnPoint>? list))
                {
                    list = new List<HashSpawnPoint>();
                    _pointsByCell[cell.Id] = list;
                }

                if (seasonal)
                {
                    point.SeasonClosed = true;
                    point.NextSpawnTime = Now;
                    _seasonalPoints.Add(point);
                }

                list.Add(point);
                AddPoint(point);
            }

            if (skipped > 0)
            {
                _logger.Warn(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "HashSpawnSystem skipped {0} spawn entries playfield={1}",
                        skipped,
                        _playfield.Identity.Instance));
            }

            if (excluded > 0)
            {
                _logger.Info(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "HashSpawnSystem excluded {0} spawn entries playfield={1} (SpawnExclusions.json)",
                        excluded,
                        _playfield.Identity.Instance));
            }
        }

        bool MatchesStandaloneShop(PlayfieldSpawnEntry entry, string shopKey)
        {
            WorldStandaloneShopDefinition? shop = _gameData.GetPlayfieldNpcs(_playfield.ResourceId)
                .StandaloneShops.FirstOrDefault(definition => string.Equals(definition.Key, shopKey, StringComparison.Ordinal));
            if (shop == null)
                return false;

            float x = shop.Position[0] - entry.Position[0];
            float y = shop.Position[1] - entry.Position[1];
            float z = shop.Position[2] - entry.Position[2];
            float radius = entry.Radius + .001f;
            return (x * x) + (y * y) + (z * z) <= radius * radius;
        }

        /// <summary>
        /// Every point gets its NpcScripts key, derived from the fields Spawns.json already has; points stacked at one
        /// position are numbered in load order. Bindings that match no point are reported once per playfield.
        /// </summary>
        /// <summary>
        /// Cells holding a spawn point whose NPC runs a script. They stay Cold from load (CellHeatScheduler), so the NPC
        /// spawns at once, runs its script with no player near, and respawns on its own timer after a death.
        /// </summary>
        private List<int> ScriptedSpawnCells()
        {
            var cells = new List<int>();
            if (_playfield.GetService<NpcScripts.NpcScriptCatalog>() is not { } scripts)
                return cells;

            foreach (KeyValuePair<int, List<HashSpawnPoint>> pair in _pointsByCell)
            {
                if (pair.Value.Exists(point => scripts.BindsProgram(point.HashText, _playfield.ResourceId, point.Key)))
                    cells.Add(pair.Key);
            }

            return cells;
        }

        private void AssignSpawnPointKeys()
        {
            var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
            var keys = new List<string>(_allPoints.Count);
            foreach (HashSpawnPoint point in _allPoints)
            {
                Vector3 centre = point.Sites[0].Centre;
                string baseKey = NpcScripts.SpawnPointKey.Build(point.HashText, centre.xf, centre.yf, centre.zf, 1);
                ordinals[baseKey] = ordinals.TryGetValue(baseKey, out int seen) ? seen + 1 : 1;
                point.Key = NpcScripts.SpawnPointKey.Build(point.HashText, centre.xf, centre.yf, centre.zf, ordinals[baseKey]);
                if (point.PendingIdentity == null)
                    keys.Add(point.Key);
            }

            _playfield.GetService<NpcScripts.NpcScriptCatalog>()?.ReportUnmatchedSpawnPoints(_playfield.ResourceId, keys);
        }

        private void BindFollowUps(CellGrid grid)
        {
            HashSpawnDeathSpawnDefinition[] definitions = _gameData.GetPlayfieldNpcs(_playfield.ResourceId).DeathSpawns;
            if (definitions.Length == 0)
                return;

            IItemTemplateCatalog items = _playfield.GetRequiredService<IItemTemplateCatalog>();
            foreach (HashSpawnDeathSpawnDefinition definition in definitions)
            {
                HashSpawnPoint? point = _allPoints.Find(candidate => candidate.Key == definition.SpawnPoint);
                if (point == null || point.IsStatic || EventMaster(point.Source) != null
                    || point.Wanders || point.Sites.Length != 1
                    || point.Source.SuppressRespawnAfterEncounterProgress
                    || point.MinLevel != point.MaxLevel || point.FollowUp != null || !point.RespawnsAfterDeath
                    || !_gameData.TryResolveMobTemplate(point.HashText, point.MinLevel, out MobTemplate source)
                    || source.Hash != point.HashText || !NpcTemplateValidation.CanSpawn(source)
                    || !source.Equipment.Any(pair => pair.SequenceEqual(definition.TerminationItemIds)))
                    throw new InvalidDataException($"Invalid death spawn source {definition.SpawnPoint} in playfield {_playfield.ResourceId}.");

                Vector3 centre = point.Sites[0].Centre;
                float[] offset = definition.PositionOffset;
                var position = new Vector3(centre.xf + offset[0], centre.yf + offset[1], centre.zf + offset[2]);
                var followUp = new HashSpawnFollowUp(definition.SuccessorHash, definition.SuccessorLevel,
                    position, new Vector3(offset[0], offset[1], offset[2]), definition.FacingDegrees,
                    definition.DelaySeconds, definition.TerminationItemIds[0], definition.TerminationItemIds[1]);
                if (followUp.Hash == point.HashText || !grid.TryResolveCell(position, out _)
                    || !TryResolveFollowUp(followUp, out _)
                    || !items.TryGet(followUp.ItemLowId, out ItemTemplate low) || !followUp.Matches(low)
                    || !items.TryGet(followUp.ItemHighId, out ItemTemplate high) || !followUp.Matches(high))
                    throw new InvalidDataException($"Invalid death spawn successor or source item for {definition.SpawnPoint} in playfield {_playfield.ResourceId}.");

                point.FollowUp = followUp;
                _encounters.Add(point);
            }
        }

        private bool TryResolveFollowUp(HashSpawnFollowUp followUp, out MobTemplate template)
            => _gameData.TryResolveMobTemplate(followUp.Hash, followUp.Level, out template)
                && template.Hash == followUp.Hash && NpcTemplateValidation.CanSpawn(template)
                && followUp.Level >= template.MinLevel && followUp.Level <= template.MaxLevel;

        /// <summary>A district's respawn time in seconds: Districts.json stores minutes. Zero or negative means no timer.</summary>
        private static int DistrictRespawnSeconds(PlayfieldDistrictEntry district)
            => district.RespawnTime <= 0 ? 0 : (int)Math.Min(int.MaxValue, district.RespawnTime * 60L);

        /// <summary>Full circle: district wildlife faces any way.</summary>
        private const int DistrictFacingWidthDegrees = 360;

        private static readonly JsonSerializerOptions DistrictJsonOptions = new() { PropertyNameCaseInsensitive = true };

        /// <summary>
        /// District wildlife (Districts.json): each spawn table entry keeps <c>count</c> of its hash alive. Every one
        /// of those is a normal hash spawn point pinned to one of the district's spawn locations, so cell heat,
        /// respawn chance and timer, and level rolls work the same as Spawns.json. Locations are shuffled and
        /// shared round-robin across the district's entries. District RespawnTime is minutes (Spawns.json uses seconds).
        /// </summary>
        private void LoadDistrictSpawns(CellGrid grid)
        {
            int playfieldId = _playfield.ResourceId;
            string path = Path.Combine(_gameData.RootPath, GameDataPaths.PlayfieldDistrictsRelativePath(playfieldId));
            if (!File.Exists(path))
                return;

            PlayfieldDistrictsData? data;
            try
            {
                data = JsonSerializer.Deserialize<PlayfieldDistrictsData>(File.ReadAllText(path), DistrictJsonOptions);
            }
            catch (Exception exception)
            {
                _logger.Error(exception, "Failed to read district spawns from " + path);
                return;
            }

            int added = 0;
            int skipped = 0;
            foreach (PlayfieldDistrictEntry district in data?.Districts ?? [])
            {
                if (district?.SpawnInfos is not { Length: > 0 } infos)
                    continue;

                List<PlayfieldDistrictSpawnPoint> locations = new();
                foreach (PlayfieldDistrictSpawnPoint location in district.SpawnPoints ?? [])
                {
                    if (location?.Position is { Length: >= 3 })
                        locations.Add(location);
                }

                if (locations.Count == 0)
                {
                    skipped += infos.Length;
                    continue;
                }

                Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(locations));
                int next = 0;
                foreach (PlayfieldDistrictSpawnInfo info in infos)
                {
                    string hash = info?.HashText ?? string.Empty;
                    if (info == null || info.Count <= 0 || string.IsNullOrEmpty(hash))
                        continue;

                    bool isStatic = _gameData.IsStaticSpawnHash(hash);
                    if (!isStatic && !HasSpawnableMob(hash, Math.Max(1, district.NpcMinLevel)))
                    {
                        _logger.Warn(
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "District spawn skipped: unresolved template={0} district={1} playfield={2}",
                                hash,
                                district.DistrictIndex,
                                playfieldId));
                        skipped++;
                        continue;
                    }

                    for (int i = 0; i < info.Count; i++)
                    {
                        PlayfieldDistrictSpawnPoint location = locations[next++ % locations.Count];
                        var centre = new Vector3(location.Position[0], location.Position[1], location.Position[2]);
                        if (!grid.TryResolveCell(centre, out Cell cell))
                        {
                            skipped++;
                            continue;
                        }

                        var entry = new PlayfieldSpawnEntry
                        {
                            DistrictIndex = district.DistrictIndex,
                            Hash = info.Hash,
                            HashText = hash,
                            MinLevel = district.NpcMinLevel,
                            MaxLevel = district.NpcMaxLevel,
                            RespawnChance = district.RespawnChance,
                            RespawnTime = DistrictRespawnSeconds(district),
                            AngleW = DistrictFacingWidthDegrees,
                            Position = location.Position,
                            Radius = location.Radius
                        };
                        var point = new HashSpawnPoint(
                            hash,
                            [new SpawnSite(centre, 0, DistrictFacingWidthDegrees, location.Radius)],
                            DistrictRespawnSeconds(district),
                            district.RespawnChance,
                            district.NpcMinLevel,
                            district.NpcMaxLevel,
                            cell.Id,
                            entry,
                            isStatic)
                        {
                            Wanders = !isStatic
                        };

                        if (!_pointsByCell.TryGetValue(cell.Id, out List<HashSpawnPoint>? list))
                        {
                            list = new List<HashSpawnPoint>();
                            _pointsByCell[cell.Id] = list;
                        }

                        list.Add(point);
                        AddPoint(point);
                        added++;
                    }
                }
            }

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "District spawns playfield={0} points={1} skipped={2}",
                    playfieldId,
                    added,
                    skipped));
        }

        /// <summary>
        /// Adds one district spawn point that was placed after the playfield loaded (a generated dungeon's rooms move
        /// their style's district points into place). It behaves like a Districts.json point of
        /// <paramref name="district"/>: same respawn chance and timer, unless <paramref name="respawns"/> is false, when its
        /// NPC spawns once and never again after it is killed. An explicit requested level overrides district levels;
        /// otherwise, without district levels the template's level is kept. Optional frozen mission branches retain
        /// their supplied ordinals; killed branches still reserve this point without spawning replacements.
        /// </summary>
        internal bool AddPlacedDistrictPoint(string hash, PlayfieldDistrictEntry district, Vector3 centre, float radius,
            bool useDistrictLevels, bool respawns, int? requestedLevel = null, MobTemplate[]? frozenTemplates = null,
            Action<NpcCharacter, int>? onBranchSpawned = null, Func<int, bool>? isBranchKilled = null,
            int? initialTransformSeed = null, bool useRetainedTemplates = false, int facingDegrees = 0, int assistanceRadius = 0,
            Func<DateTime, bool>? activationReady = null, int repeatSeconds = 0)
        {
            ArgumentNullException.ThrowIfNull(district);
            if (requestedLevel is <= 0)
                throw new ArgumentOutOfRangeException(nameof(requestedLevel));
            if (frozenTemplates != null && respawns && (repeatSeconds <= 0 || activationReady == null))
                throw new ArgumentException("Repeating frozen branches require a timed activation condition.", nameof(respawns));
            if (frozenTemplates == null && (onBranchSpawned != null || isBranchKilled != null || useRetainedTemplates))
                throw new ArgumentException("Mission branch callbacks require frozen templates.", nameof(frozenTemplates));
            if (string.IsNullOrEmpty(hash))
                return false;

            if (_grid == null)
                return false;

            int minLevel = requestedLevel ?? (useDistrictLevels ? district.NpcMinLevel : 0);
            int maxLevel = requestedLevel ?? (useDistrictLevels ? district.NpcMaxLevel : 0);
            bool isStatic = !useRetainedTemplates && _gameData.IsStaticSpawnHash(hash);
            if (frozenTemplates != null)
            {
                if (isStatic || frozenTemplates.Length == 0)
                    return false;
                foreach (MobTemplate template in frozenTemplates)
                {
                    if (template == null || !NpcTemplateValidation.CanSpawn(template))
                        return false;
                }
            }
            else if (!isStatic && !HasSpawnableMob(hash, Math.Max(1, minLevel)))
                return false;
            if (!_grid.TryResolveCell(centre, out Cell cell))
                return false;

            var entry = new PlayfieldSpawnEntry
            {
                AssistanceRadius = assistanceRadius,
                DistrictIndex = district.DistrictIndex,
                HashText = hash,
                MinLevel = minLevel,
                MaxLevel = maxLevel,
                RespawnChance = district.RespawnChance,
                RespawnTime = DistrictRespawnSeconds(district),
                AngleW = DistrictFacingWidthDegrees,
                Position = [centre.xf, centre.yf, centre.zf],
                Radius = radius
            };
            var point = new HashSpawnPoint(
                hash,
                [new SpawnSite(centre, facingDegrees, DistrictFacingWidthDegrees, radius)],
                repeatSeconds > 0 ? repeatSeconds : DistrictRespawnSeconds(district),
                district.RespawnChance,
                minLevel,
                maxLevel,
                cell.Id,
                entry,
                isStatic)
            {
                RespawnsAfterDeath = respawns,
                FrozenTemplates = frozenTemplates == null ? null : (MobTemplate[])frozenTemplates.Clone(),
                ActivationReady = activationReady,
                OnBranchSpawned = onBranchSpawned,
                IsBranchKilled = isBranchKilled,
                InitialTransformSeed = initialTransformSeed
            };
            if (AllFrozenBranchesKilled(point))
            {
                point.Retired = true;
            }

            if (!_pointsByCell.TryGetValue(cell.Id, out List<HashSpawnPoint>? list))
            {
                list = new List<HashSpawnPoint>();
                _pointsByCell[cell.Id] = list;
            }

            list.Add(point);
            AddPoint(point);
            return true;
        }

        void AddPoint(HashSpawnPoint point)
        {
            point.NextSpawnTime = Now;
            _allPoints.Add(point);
            if (!_pointsByHash.TryGetValue(point.HashText, out List<HashSpawnPoint>? byHash))
                _pointsByHash[point.HashText] = byHash = new List<HashSpawnPoint>();
            byHash.Add(point);
        }

        /// <summary>
        /// Where <paramref name="hash"/> is on this playfield, nearest <paramref name="from"/>: a living NPC of a spawn point
        /// with that spawn hash, else such a point's first site (nothing alive there now); when no point has the hash, a
        /// living spawned NPC whose template hash it is. False when none. Playfield thread.
        /// </summary>
        public bool TryFindNearest(string hash, Vector3 from, out Vector3 at)
        {
            at = default;
            if (string.IsNullOrEmpty(hash))
                return false;

            double best = double.MaxValue;
            Vector3 found = default;
            void Consider(Vector3 position)
            {
                double dx = position.x - from.x, dz = position.z - from.z, distance = (dx * dx) + (dz * dz);
                if (distance < best)
                    (best, found) = (distance, position);
            }

            if (_pointsByHash.TryGetValue(hash, out List<HashSpawnPoint>? points))
            {
                foreach (HashSpawnPoint point in points)
                    foreach (Dynel member in point.MembersSnapshot())
                        if (member is NpcCharacter { IsDead: false } npc)
                            Consider(npc.Position);

                if (best == double.MaxValue)
                    foreach (HashSpawnPoint point in points)
                        if (!point.SeasonClosed)
                            Consider(point.Sites[0].Centre);
            }
            else
            {
                foreach (Dynel spawned in _pointBySpawned.Keys)
                    if (spawned is NpcCharacter { IsDead: false } npc && string.Equals(npc.MobTemplate?.Hash, hash, StringComparison.Ordinal))
                        Consider(npc.Position);
            }

            at = found;
            return best < double.MaxValue;
        }

        internal void RefreshSeasonalEvents()
        {
            if (_seasonalPoints.Count == 0 || _events == null)
                return;

            DateTime now = Now;
            var schedule = _events.Current;
            long minute = now.Ticks / TimeSpan.TicksPerMinute;
            if (_lastMinute == minute && ReferenceEquals(schedule, _lastSchedule))
                return;

            foreach (HashSpawnPoint point in _seasonalPoints)
            {
                point.SeasonClosed = !IsSeasonOpen(point.Source, schedule, now);
                if (point.SeasonClosed && point.MemberCount != 0)
                    RemoveMembers(point, point.MembersSnapshot(), "season-end");
            }

            _lastMinute = minute;
            _lastSchedule = schedule;
        }

        // Placement eligibility and the calendar are independent. Old Halloween rows
        // carry only event tags. Original Anniversary placements also use birthday_all.
        private static string? EventMaster(PlayfieldSpawnEntry entry)
        {
            if (entry.Extensions?.SeasonalMaster is string master)
                return master == "birthday_all" ? "anniversary_all" : master;

            if (entry.Extensions?.Events is { } tags)
                foreach (var tag in tags)
                {
                    if (tag?.Name is not string name)
                        continue;
                    if (IsHalloweenEvent(name))
                        return "halloween_all";
                    if (name is "anniversary_all" or "birthday_all")
                        return "anniversary_all";
                }
            return null;
        }

        internal static bool IsSeasonOpen(PlayfieldSpawnEntry entry, GameplayEvents.Schedule schedule, DateTime now)
        {
            if (EventMaster(entry) is not string master || HasInactiveEvent(entry))
                return false;
            if (!schedule.Seasonal.TryGetValue(master, out var season))
                return master == "halloween_all" && schedule.Halloween.Enabled;

            if (!season.IsActive(null, now))
                return false;
            foreach (var tag in entry.Extensions.Events)
            {
                string? category = tag?.Name;
                if (string.IsNullOrEmpty(category) || category == master)
                    continue;
                if (master == "halloween_all" && (category == "halloween2019_all" || !IsHalloweenEvent(category)))
                    continue;
                if (master == "anniversary_all" && category == "birthday_all")
                    continue;
                // Multi-tag placements (e.g. Halloween PvP decorations) require every category.
                if (!season.IsActive(category, now))
                    return false;
            }
            return true;
        }

        private static bool HasInactiveEvent(PlayfieldSpawnEntry entry)
        {
            PlayfieldHashSpawnExtensionEvent[]? events = entry.Extensions?.Events;
            if (events == null)
                return false;

            for (int i = 0; i < events.Length; i++)
            {
                string? name = events[i]?.Name;
                if (string.IsNullOrEmpty(name))
                    continue;
                if (!events[i].Active)
                    return true;
            }

            return false;
        }

        // Exact event identities from Spawns.json; do not classify unrelated events by a name prefix.
        internal static bool IsHalloweenEvent(string name) => name is
            "halloween_all" or "halloween2019_all" or "halloween_uph" or
            "halloween_decor" or "halloween_pvp_uph" or "halloween_pvp_uph_boss" or
            "halloween_quests" or "halloween_fc_shop" or "halloween_buttons";

        private static SpawnSite[] BuildSites(PlayfieldSpawnEntry entry, Vector3 primaryPosition)
        {
            List<SpawnSite> sites = new()
            {
                new SpawnSite(
                    primaryPosition,
                    entry.Angle,
                    entry.AngleW,
                    entry.Radius)
            };

            PlayfieldRotationSpawnPoint[]? additional = entry.AdditionalPoints;
            if (additional == null)
                return sites.ToArray();

            foreach (PlayfieldRotationSpawnPoint extra in additional)
            {
                if (extra?.Position == null || extra.Position.Length < 3)
                    continue;

                sites.Add(
                    new SpawnSite(
                        new Vector3(extra.Position[0], extra.Position[1], extra.Position[2]),
                        extra.Angle,
                        extra.AngleW,
                        extra.Radius));
            }

            return sites.ToArray();
        }

        private void OnCellSleep(int cellId)
        {
            if (!_pointsByCell.TryGetValue(cellId, out List<HashSpawnPoint>? points))
                return;

            foreach (HashSpawnPoint point in points)
                DespawnForSleep(point);
        }

        private void OnCellTick(int cellId)
        {
            if (!_pointsByCell.TryGetValue(cellId, out List<HashSpawnPoint>? points))
                return;

            EvaluateCell(points);
        }

        private void OnIndoorSpawnTick()
        {
            foreach (KeyValuePair<int, List<HashSpawnPoint>> pair in _pointsByCell)
                EvaluateCell(pair.Value);
        }

        private void EvaluateCell(List<HashSpawnPoint> points)
        {
            int budget = _spawnRate;
            if (budget <= 0)
                return;

            DateTime now = Now;
            foreach (HashSpawnPoint point in points)
            {
                if (budget <= 0)
                    return;

                if (!ShouldSpawn(point, now))
                    continue;

                if (!TrySpawn(point))
                    continue;

                budget--;
            }
        }

        private bool ShouldSpawn(HashSpawnPoint point, DateTime now)
        {
            if (point.SeasonClosed || point.Retired || point.LifecycleWritePending || point.LifecycleFaulted
                || point.ActivationReady?.Invoke(now) == false)
                return false;

            RecoverOrphanedSpawn(point);

            if (point.Retired || point.MemberCount > 0)
                return false;

            if (AllFrozenBranchesKilled(point))
            {
                point.Retired = true;
                return false;
            }

            if (point.State == HashSpawnState.Alive)
                return true;

            return now >= point.NextSpawnTime;
        }

        private static bool AllFrozenBranchesKilled(HashSpawnPoint point)
        {
            if (point.FrozenTemplates == null || point.IsBranchKilled == null)
                return false;
            for (int i = 0; i < point.FrozenTemplates.Length; i++)
            {
                if (!point.IsBranchKilled(i))
                    return false;
            }
            return true;
        }

        internal readonly record struct ProtectedSpawn(HashSpawnState State, DateTime NextSpawnTime,
            int? RolledLevel, DateTime ProtectionExpiresUtc);

        // Idle retirement is serialized with ticks and admissions. Retain only clocks and the rolled level,
        // never NPCs, catalog objects, callbacks or cells. A dead point still has to pass its normal roll.
        internal Dictionary<string, ProtectedSpawn> CaptureProtectedSpawns()
        {
            var saved = new Dictionary<string, ProtectedSpawn>(StringComparer.Ordinal);
            foreach (HashSpawnPoint point in _allPoints)
            {
                if (point.Retired || point.Durable || point.Key == null
                    || point.ProtectionExpiresUtc is not DateTime expiry)
                    continue;

                saved.Add(point.Key, new(point.State, point.NextSpawnTime, point.RolledLevel, expiry));
            }
            return saved;
        }

        internal void RestoreProtectedSpawns(IReadOnlyDictionary<string, ProtectedSpawn> saved)
        {
            foreach (HashSpawnPoint point in _allPoints)
            {
                if (point.Key == null || point.Durable || !saved.TryGetValue(point.Key, out var prior))
                    continue;

                point.HasSpawned = true;
                point.State = prior.State;
                point.NextSpawnTime = prior.NextSpawnTime;
                point.ProtectionExpiresUtc = prior.ProtectionExpiresUtc;
                point.HoldsRoll = prior.State == HashSpawnState.Alive;
                point.RolledLevel = prior.RolledLevel;
            }
        }

        private bool TrySpawn(HashSpawnPoint point, bool skipRespawnChance = false)
        {
            RecoverOrphanedSpawn(point);

            if (point.SeasonClosed)
                return false;

            if (point.Durable && (point.LifecycleWritePending
                || point.LifecycleFaulted || !PrepareEncounterSpawn(point)))
                return false;

            // A 0% point never spawns, first time included.
            DateTime? respawnUtc = null;
            bool firstSpawn = !point.HasSpawned && point.RespawnChance > 0;
            if (!point.Durable && point.State == HashSpawnState.Dead
                && !skipRespawnChance && !firstSpawn && !TryConsumeRespawnChance(point, out respawnUtc))
                return false;

            try
            {
                int? level = point.HoldsRoll ? point.RolledLevel : RollLevel(point);
                int spawned = point.FollowUp != null && point.Phase == WorldSpawnPhase.ActiveSuccessor ? SpawnFollowUp(point)
                    : point.IsStatic ? SpawnStaticBranches(point, level) : SpawnMobBranches(point, level, respawnUtc);
                point.HoldsRoll = false;
                point.HeldMobs = null;
                if (spawned == 0)
                    return false;

                point.RolledLevel = level;
                point.State = HashSpawnState.Alive;
                point.HasSpawned = true;
                return true;
            }
            catch (Exception exception)
            {
                _logger.Error(
                    exception,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Hash spawn failed hash={0} cell={1} playfield={2}",
                        point.HashText,
                        point.CellId,
                        _playfield.Identity.Instance));
                return false;
            }
        }

        /// <summary>
        /// Dead points roll once per elapsed respawn window (catch-up while asleep).
        /// Stops at the first success so at most one spawn is created.
        /// </summary>
        private bool TryConsumeRespawnChance(HashSpawnPoint point, out DateTime? respawnUtc)
        {
            respawnUtc = null;
            DateTime now = Now;
            int windowSeconds = point.RespawnTimeSeconds;
            int rolls = 1;
            if (windowSeconds > 0 && now > point.NextSpawnTime)
            {
                double elapsedSeconds = (now - point.NextSpawnTime).TotalSeconds;
                rolls = 1 + (int)(elapsedSeconds / windowSeconds);
                if (rolls > MaxCatchUpRolls)
                    rolls = MaxCatchUpRolls;
                else if (rolls < 1)
                    rolls = 1;
            }

            for (int i = 0; i < rolls; i++)
            {
                if (PassesRespawnChance(point))
                {
                    // The first successful window owns this life, even if several elapsed while cold.
                    respawnUtc = point.NextSpawnTime.AddSeconds((long)i * windowSeconds);
                    return true;
                }
            }

            point.NextSpawnTime = windowSeconds > 0
                ? now.AddSeconds(windowSeconds)
                : now;
            return false;
        }

        private static bool PassesRespawnChance(HashSpawnPoint point)
        {
            if (point.RespawnChance >= 100)
                return true;
            if (point.RespawnChance <= 0)
                return false;

            return Random.Shared.Next(100) < point.RespawnChance;
        }

        /// <summary>
        /// Inclusive random level from the spawn entry range. Returns null when the range is unset/invalid
        /// so <see cref="SpawnService"/> keeps the template level.
        /// </summary>
        private static int? RollLevel(HashSpawnPoint point)
        {
            int min = point.MinLevel;
            int max = point.MaxLevel;
            if (max < min)
                (min, max) = (max, min);
            if (max < 1)
                return null;
            if (min < 1)
                min = 1;

            if (min == max)
                return min;

            return Random.Shared.Next(min, max + 1);
        }

        private static void PickSpawnTransform(
            HashSpawnPoint point,
            out Vector3 position,
            out Quaternion heading,
            Random? random = null,
            bool fixedPosition = false)
        {
            random ??= Random.Shared;
            SpawnSite site = point.Sites[fixedPosition ? 0 : random.Next(point.Sites.Length)];
            heading = SpawnHeading.Sample(
                site.FacingDegrees,
                site.WidthDegrees,
                random.NextDouble());
            position = site.Centre;
            if (fixedPosition || site.Radius <= 0f)
                return;

            // Uniform disk on XZ; Y stays at the site centre.
            double angle = random.NextDouble() * (Math.PI * 2.0);
            double distance = Math.Sqrt(random.NextDouble()) * site.Radius;
            position = new Vector3(
                site.Centre.xf + (float)(Math.Cos(angle) * distance),
                site.Centre.yf,
                site.Centre.zf + (float)(Math.Sin(angle) * distance));
        }

        /// <summary>A random navmesh point within <paramref name="radius"/> of <paramref name="anchor"/>, reachable from it.</summary>
        private bool TryScatter(Vector3 anchor, float radius, out Vector3 scattered)
        {
            scattered = anchor;
            if (_playfield.Pathfinder is not { } finder)
                return false;

            var centre = new System.Numerics.Vector3((float)anchor.x, (float)anchor.y, (float)anchor.z);
            if (!finder.TryFindRandomPointWithin(centre, radius, Random.Shared, out System.Numerics.Vector3 point))
                return false;

            scattered = new Vector3(point.X, point.Y, point.Z);
            return true;
        }

        private int SpawnMobBranches(HashSpawnPoint point, int? level, DateTime? respawnUtc)
        {
            using Metrics.TickStallWatch.StageScope stageScope = Metrics.TickStallWatch.Enter("spawn.templates", point.CellId);
            IReadOnlyList<MobTemplate> templates;
            HashSpawnPoint.HeldMob[]? held = point.HoldsRoll ? point.HeldMobs : null;
            if (point.FrozenTemplates != null)
            {
                templates = point.FrozenTemplates;
            }
            else if (held != null)
            {
                templates = held.Select(mob => mob.Template).ToArray();
            }
            else
            {
                var resolved = new List<MobTemplate>();
                _gameData.CollectMobSpawns(point.Source.NpcTemplateHash ?? point.HashText, level, resolved);
                templates = resolved;
            }
            int spawned = 0;
            for (int i = 0; i < templates.Count; i++)
            {
                if (point.IsBranchKilled?.Invoke(i) == true || !NpcTemplateValidation.CanSpawn(templates[i])
                    || (point.Source.NpcTemplateHash != null && templates[i].UnresolvedPlaceholder))
                    continue;

                Metrics.TickStallWatch.Stage("spawn.place", point.CellId);
                Random? transformRoll = point.InitialTransformSeed is int seed ? new Random(unchecked((seed * 397) ^ i)) : null;
                bool fixedPosition = templates[i].Has(NpcFeature.NoMove);
                PickSpawnTransform(point, out Vector3 position, out Quaternion heading, transformRoll, fixedPosition);
                Action<NpcCharacter>? configure = null;
                GameplayWander? wander = point.Wanders ? _playfield.GetService<GameplaySettings>()?.Wander : null;
                // A body that cannot move (plants, towers, turrets) stays exactly on its point.
                bool immobile = fixedPosition
                    || (templates[i].Stats.TryGetValue((int)CharacterStat.MonsterData, out int monsterData)
                        && _gameData.TryGetMonsterFeatures(monsterData, out int features)
                        && MonsterBodyFeatures.IsImmobile(features));
                if (wander is { Radius: > 0f } && !immobile)
                {
                    // Scattered over the walkable area around the point, so a district's NPCs are spread out from the
                    // start; the point itself stays their home to wander around and leash to.
                    Vector3 anchor = point.Sites[0].Centre;
                    if (TryScatter(anchor, wander.Radius, out Vector3 scattered))
                        position = scattered;
                    configure = npc => npc.Brain?.EnableWander(anchor, wander.Radius, wander.MinPauseSeconds,
                        wander.MaxPauseSeconds);
                }

                if (templates[i].SpawnProtection != null)
                {
                    DateTime? retained = point.State == HashSpawnState.Alive ? point.ProtectionExpiresUtc : null;
                    configure += npc => point.ProtectionExpiresUtc = npc.AlignSpawnProtection(respawnUtc, retained, Now);
                    if (point.WorldShield != null && point.Phase == WorldSpawnPhase.ActiveSuccessor)
                        configure += npc => RestoreEncounterCombat(npc, point.Lifecycle!);
                }

                NpcCharacter character = _spawnService.SpawnMob(
                    templates[i],
                    position,
                    heading,
                    level,
                    SpawnSource.HashSpawn,
                    spawnHash: point.HashText,
                    configure: configure,
                    spawnPointKey: point.Key,
                    heldWearRestrictions: held?[i].WearRestrictions);
                TrackMob(point, character);
                point.OnBranchSpawned?.Invoke(character, i);
                LogSpawn("spawn", point, character.Identity.Instance, character.Name, position);
                spawned++;
            }

            return spawned;
        }

        private int SpawnFollowUp(HashSpawnPoint point)
        {
            HashSpawnFollowUp followUp = point.FollowUp!;
            if (!TryResolveFollowUp(followUp, out MobTemplate template))
                throw new InvalidDataException($"Unresolved death spawn successor {followUp.Hash} at {point.Key}.");

            NpcCharacter successor = _spawnService.SpawnMob(template, followUp.Position,
                SpawnHeading.FromFacingDegrees(followUp.FacingDegrees), followUp.Level,
                SpawnSource.HashSpawn, spawnHash: followUp.Hash,
                configure: npc => RestoreEncounterCombat(npc, point.Lifecycle!));
            TrackMob(point, successor);
            LogSpawn("death-spawn", point, successor.Identity.Instance, successor.Name, successor.Position);
            return 1;
        }

        private void TrackMob(HashSpawnPoint point, NpcCharacter npc)
        {
            point.AddMember(npc);
            _pointBySpawned.Add(npc, point);
            if (RaidPlayfieldIds.TryGetResource(_playfield.Identity.Instance, out _))
                npc.CombatDeathConfirmed += OnCombatDeathConfirmed;
            npc.Died += OnSpawnedDied;
            if (point.Durable)
            {
                TrackEncounterMember(point, npc);
            }
        }

        private void StopTrackingMob(HashSpawnPoint point, NpcCharacter npc)
        {
            npc.CombatDeathConfirmed -= OnCombatDeathConfirmed;
            npc.Died -= OnSpawnedDied;
            npc.CommitSpawnTermination = null;
            npc.SpawnCombatReset = null;
            if (point.ObserveHealth is { } handler)
            {
                npc.Stats.StatChanged -= handler;
                point.ObserveHealth = null;
            }
        }

        private int SpawnStaticBranches(HashSpawnPoint point, int? level)
        {
            if (point.Source.StandaloneShopKey is string shopKey)
            {
                if (_playfield.GetService<NpcContentActivationService>()?.TryGetStandaloneShop(shopKey, out var shop) != true)
                    return 0;

                point.AddMember(shop);
                return 1;
            }

            var instances = new List<HashInstance>();
            if (point.HoldsRoll && point.RolledStatics != null)
                instances.AddRange(point.RolledStatics);
            else if (point.Source.StaticTemplateId is int templateId)
                instances.Add(new HashInstance(point.HashText, new[] { templateId }));
            else
                _gameData.CollectHashSpawns(point.HashText, instances);
            point.RolledStatics = instances.ToArray();
            int spawned = 0;
            for (int i = 0; i < instances.Count; i++)
            {
                PickSpawnTransform(point, out Vector3 position, out Quaternion heading);
                StaticDynel? dynel = _spawnService.SpawnStaticInstance(
                    instances[i],
                    position,
                    heading,
                    level,
                    SpawnSource.HashSpawn,
                    instances[i].Hash);
                if (dynel == null)
                    continue;

                if (dynel is WorldItem item)
                    item.UseQuestHash = point.Source.UseQuestHash;
                point.AddMember(dynel);
                _pointBySpawned[dynel] = point;
                LogSpawn("spawn", point, dynel.Identity.Instance, dynel.Template.Name, position);
                spawned++;
            }

            return spawned;
        }

        private bool HasSpawnableMob(string hash, int level)
        {
            if (!_gameData.CanResolveMobHash(hash))
                return false;

            var templates = new List<MobTemplate>();
            _gameData.CollectMobSpawns(hash, level, templates);
            for (int i = 0; i < templates.Count; i++)
            {
                if (NpcTemplateValidation.CanSpawn(templates[i]))
                    return true;
            }

            return false;
        }

        private void DespawnForSleep(HashSpawnPoint point)
        {
            if (point.WorldShield != null && !point.LifecycleFaulted)
                return;

            if (point.Retired)
                return;

            if (point.LifecycleWritePending || point.ProgressQueued)
            {
                point.SleepDeferred = true;
                return;
            }

            point.SleepDeferred = false;

            // Standalone shop activation owns this member, including its lifetime and stock.
            if (point.Source.StandaloneShopKey != null)
                return;

            Dynel[] members = point.MembersSnapshot();
            if (members.Length == 0)
                return;

            // A corpse swap can still be pending during sleep. Finish it before capturing the surviving group.
            if (members.Any(member => member is NpcCharacter { IsDead: true } dead
                && (point.Source.SuppressRespawnAfterEncounterProgress || dead.MobTemplate?.SpawnProtection != null)))
            {
                point.SleepDeferred = true;
                return;
            }

            // The point sleeps with its own cell, wherever its members are. A member serving a player as a charmed pet
            // is out with its owner, not idle here: the point stays awake until the charm ends and it comes home.
            // Nor is a living scripted NPC: its script keeps running with no player near (its own cell stays Cold, see
            // CellHeatScheduler), so it stays even when it has wandered out of the point's cell.
            for (int i = 0; i < members.Length; i++)
            {
                if (!point.LifecycleFaulted
                    && members[i] is (NpcCharacter { Pet: not null } or NpcCharacter { Scripts: not null, IsDead: false }))
                    return;
            }

            // Stay Alive — sleep-despawned; respawn on next awake tick with the same roll (its survivors only), not a new one.
            if (!point.Durable)
                point.State = HashSpawnState.Alive;
            if (point.FrozenTemplates == null && point.State == HashSpawnState.Alive)
            {
                HashSpawnPoint.HeldMob[] survivors = members.OfType<NpcCharacter>()
                    .Where(npc => npc.MobTemplate != null)
                    .Select(npc => new HashSpawnPoint.HeldMob(npc.MobTemplate!, npc.HoldSpawnWearRestrictions()))
                    .ToArray();
                point.HeldMobs = survivors.Length > 0 ? survivors : null;
                point.HoldsRoll = point.IsStatic ? point.RolledStatics != null : point.HeldMobs != null;
            }

            RemoveMembers(point, members, "sleep-despawn");
        }

        private void RemoveMembers(HashSpawnPoint point, Dynel[] members, string reason)
        {
            foreach (Dynel spawned in members)
            {
                // Leave a confirmed death to its existing corpse/loot callbacks.
                if (point.SeasonClosed && spawned is NpcCharacter { IsDead: true })
                    continue;

                _pointBySpawned.Remove(spawned);
                point.RemoveMember(spawned);
                int instance = spawned.Identity.Instance;
                string? name = spawned switch
                {
                    NpcCharacter npc => npc.Name,
                    StaticDynel staticDynel => staticDynel.Template.Name,
                    _ => null
                };
                Vector3 position = spawned.Position;
                if (spawned is NpcCharacter character)
                {
                    StopTrackingMob(point, character);
                    _spawnService.DespawnNpc(character);
                }
                else if (spawned is StaticDynel dynel)
                {
                    _spawnService.DespawnStatic(dynel);
                }

                LogSpawn(reason, point, instance, name, position);
            }
        }

        private void OnCombatDeathConfirmed(NpcCharacter npc)
        {
            if (npc.MobTemplate is not { } template
                || _playfield.GetService<PlayfieldManager>() is not { } manager)
                return;

            if (manager.RecordRaidEncounterDeath(_playfield.Identity.Instance, template.Hash, npc.HasPlayerKillCredit))
                DisableEncounterRespawns();
        }

        private void OnSpawnedDied(Character character)
        {
            if (character is not NpcCharacter npc)
                return;
            if (!_pointBySpawned.TryGetValue(npc, out HashSpawnPoint? point))
                return;

            StopTrackingMob(point, npc);
            _pointBySpawned.Remove(npc);
            point.RemoveMember(npc);
            int instance = npc.Identity.Instance;
            string? name = npc.Name;

            // Death removes the live dynel from the world; sleep path uses DespawnNpc explicitly.
            if (npc.Playfield != null)
                _spawnService.DespawnNpc(npc);

            if (point.Durable && point.State == HashSpawnState.Dead)
            {
                LogSpawnDeath(point, instance, name);
                return;
            }

            // A completed private encounter keeps its exit and successor until instance cleanup.
            // Only retire the placement whose death actually committed that pair.
            if (_spawnService.HasCompletedExit(point.HashText))
                point.Retired = true;
            MarkMemberDead(point, instance, name);
            if (point.SleepDeferred)
                CompleteDeferredSleep(point);
        }

        /// <summary>
        /// Removes a spawn point's static member as if it had died (GM <c>.despawn</c>): the point respawns on its
        /// normal timer once every member is gone, or retires when it does not respawn after death. False when this
        /// static is not owned by a spawn point.
        /// </summary>
        public bool TryDespawnStaticAsDeath(StaticDynel dynel)
        {
            ArgumentNullException.ThrowIfNull(dynel);
            if (!_pointBySpawned.TryGetValue(dynel, out HashSpawnPoint? point))
                return false;

            _pointBySpawned.Remove(dynel);
            point.RemoveMember(dynel);
            int instance = dynel.Identity.Instance;
            string? name = dynel.Template.Name;
            if (dynel.Playfield != null)
                _spawnService.DespawnStatic(dynel);

            MarkMemberDead(point, instance, name);
            return true;
        }

        /// <summary>
        /// Removes <paramref name="npc"/>'s spawn point members as if they died (no corpse, loot or XP, as GM
        /// <c>.despawn</c>) and spawns the point again now, skipping its respawn timer and chance: GM <c>.npc respawn</c>
        /// and the module RespawnNpc action. The new NPCs are built from the current catalogs. False, with the NPC left
        /// in place, when it is dead or has no spawn point that respawns (GM-spawned, pets, content placements, quest
        /// objectives, one-shot points). Tick thread only.
        /// </summary>
        public bool TryRespawnNow(NpcCharacter npc)
        {
            ArgumentNullException.ThrowIfNull(npc);
            _playfield.RequireTick();
            if (npc.IsDead
                || !_pointBySpawned.TryGetValue(npc, out HashSpawnPoint? point)
                || point.SeasonClosed || !point.RespawnsAfterDeath
                || EncounterRespawnSuppressed(point)
                || point.Durable
                || point.Retired)
                return false;

            foreach (Dynel member in point.MembersSnapshot())
            {
                switch (member)
                {
                    case NpcCharacter other when !other.IsDead:
                        other.DespawnAsDeath();
                        break;
                    case StaticDynel staticMember:
                        TryDespawnStaticAsDeath(staticMember);
                        break;
                }
            }

            if (TrySpawn(point, skipRespawnChance: true))
                return true;

            _logger.Warn(string.Format(
                CultureInfo.InvariantCulture,
                "Respawn now failed hash={0} cell={1} playfield={2}; the point waits out its respawn time",
                point.HashText,
                point.CellId,
                _playfield.Identity.Instance));
            return false;
        }

        /// <summary>A member died or was despawned as dead: once the point is empty it waits out its respawn time.</summary>
        void MarkMemberDead(HashSpawnPoint point, int instance, string? name)
        {
            if (point.MemberCount > 0)
                return;

            ScheduleRespawn(point);
            if (!point.RespawnsAfterDeath)
                point.Retired = true;
            LogSpawnDeath(point, instance, name);
        }

        /// <summary>
        /// Clears ownership when a member was removed without raising <see cref="Character.Died"/>.
        /// The point respawns only after every member is gone.
        /// </summary>
        private void RecoverOrphanedSpawn(HashSpawnPoint point)
        {
            if (point.MemberCount == 0)
                return;

            Dynel[] members = point.MembersSnapshot();
            bool removed = false;
            for (int i = 0; i < members.Length; i++)
            {
                Dynel spawned = members[i];
                if (spawned.Playfield != null)
                    continue;

                if (spawned is NpcCharacter character)
                    StopTrackingMob(point, character);
                _pointBySpawned.Remove(spawned);
                point.RemoveMember(spawned);
                removed = true;
            }

            if (!removed || point.MemberCount > 0 || (point.Durable && point.State == HashSpawnState.Dead))
                return;

            if (point.Durable)
            {
                if (!point.LifecycleWritePending && !point.LifecycleFaulted)
                    CommitCooldown(point, Now, null);
                return;
            }
            ScheduleRespawn(point);
        }

        private void ScheduleRespawn(HashSpawnPoint point)
        {
            point.State = HashSpawnState.Dead;
            if (point.Retired || EncounterRespawnSuppressed(point))
                RetireEncounterPoint(point);
            else
                point.NextSpawnTime = Now.AddSeconds(point.RespawnTimeSeconds);
        }

        private void LogSpawn(
            string action,
            HashSpawnPoint point,
            int identityInstance,
            string? name,
            Vector3 position)
        {
            if (!LogUtil.HasDetail(DebugInfoDetail.Locality))
                return;

            LogUtil.Debug(
                DebugInfoDetail.Locality,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Playfield {0} hash-spawn {1} hash={2} cell={3} id={4} name={5} state={6} pos=({7:F1},{8:F1},{9:F1})",
                    _playfield.Identity.Instance,
                    action,
                    point.HashText,
                    point.CellId,
                    identityInstance,
                    name ?? string.Empty,
                    point.State,
                    position.xf,
                    position.yf,
                    position.zf));
        }

        private void LogSpawnDeath(HashSpawnPoint point, int identityInstance, string? name)
        {
            if (!LogUtil.HasDetail(DebugInfoDetail.Locality))
                return;

            LogUtil.Debug(
                DebugInfoDetail.Locality,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Playfield {0} hash-spawn death hash={1} cell={2} id={3} name={4} nextSpawn={5:o} respawnSec={6}",
                    _playfield.Identity.Instance,
                    point.HashText,
                    point.CellId,
                    identityInstance,
                    name ?? string.Empty,
                    point.NextSpawnTime,
                    point.RespawnTimeSeconds));
        }

    }
}
