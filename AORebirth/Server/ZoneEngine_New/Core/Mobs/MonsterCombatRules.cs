namespace ZoneEngine_New.Core.Mobs
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Collections.Frozen;
    using System.IO;
    using System.Linq;
    using System.Text.Json;

    using AORebirth.Enums;
    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Nanos;

    /// <summary>
    /// GameData/MonsterCombatRules.json: combat behaviour keyed by mob hash.
    /// Keys are NpcTemplates.json leaf hashes except the reserved $HealthRegeneration policy. Loaded once per GameData root (through the GameData override folder) and
    /// swapped whole by <see cref="Reload"/>: a lookup sees the old rules or the new, never a mix. NPCs already spawned
    /// keep what they read at spawn until they respawn.
    /// </summary>
    public sealed class MonsterCombatRulesCatalog
    {
        public const string FileName = "MonsterCombatRules.json";
        public const string PetSummonsFileName = NpcPetSummonProfile.FileName;

        /// <summary>The name <see cref="Reload"/> is registered under.</summary>
        public const string ReloadName = "MonsterCombatRules";

        static readonly ConcurrentDictionary<string, Holder> ByRoot = new(StringComparer.OrdinalIgnoreCase);

        static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            AllowDuplicateProperties = false,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        };

        readonly Dictionary<string, MonsterCombatRules> _rules;
        readonly NpcPetSummonProfile? _petSummons;
        readonly HashSet<int> _creationItemIds;

        readonly FrozenSet<int>? _combatRegenExclusions;

        internal bool SuppressShadowlandsCombatRegen(int resourceId)
            => _combatRegenExclusions != null && !_combatRegenExclusions.Contains(resourceId);

        MonsterCombatRulesCatalog(Dictionary<string, MonsterCombatRules> rules, NpcPetSummonProfile? petSummons,
            FrozenSet<int>? combatRegenExclusions)
        {
            _rules = rules;
            _combatRegenExclusions = combatRegenExclusions;
            _petSummons = petSummons;
            _creationItemIds = petSummons == null ? [] : new HashSet<int>(petSummons.CreationItemTemplateIds);
        }

        public int Count => _rules.Count;

        internal IEnumerable<(string Hash, MonsterWorldEvent Event)> WorldEvents
            => _rules.Where(pair => pair.Value.WorldEvent != null).Select(pair => (pair.Key, pair.Value.WorldEvent!));

        /// <summary>The current rules for <paramref name="gameDataRoot"/>; take it once per lookup.</summary>
        public static MonsterCombatRulesCatalog For(string gameDataRoot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameDataRoot);
            return ByRoot.GetOrAdd(gameDataRoot, root => new Holder(Load(root))).Current;
        }

        /// <summary>
        /// Reads the file again and swaps it in for <paramref name="gameDataRoot"/>. A file that fails to read or parse
        /// keeps the current rules and reports why. Call off the playfield tick: it reads the file.
        /// </summary>
        public static AORebirth.Modules.Content.GameDataReloadResult Reload(string gameDataRoot,
            IItemTemplateCatalog? items = null, IGameData? gameData = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameDataRoot);
            MonsterCombatRulesCatalog loaded;
            try
            {
                loaded = Load(gameDataRoot);
                if (items != null && gameData != null)
                    loaded.ValidateEncounterReferences(items, gameData);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or JsonException
                or NotSupportedException)
            {
                int kept = ByRoot.TryGetValue(gameDataRoot, out Holder? old) ? old.Current.Count : 0;
                return new AORebirth.Modules.Content.GameDataReloadResult(ReloadName, false, kept,
                    [FileName + ": " + exception.Message]);
            }

            Holder holder = ByRoot.GetOrAdd(gameDataRoot, _ => new Holder(loaded));
            holder.Current = loaded;
            return new AORebirth.Modules.Content.GameDataReloadResult(ReloadName, true, loaded.Count, []);
        }

        public bool TryGet(string? hash, out MonsterCombatRules rules)
        {
            if (!string.IsNullOrWhiteSpace(hash) && _rules.TryGetValue(hash.Trim(), out MonsterCombatRules? found))
            {
                rules = found;
                return true;
            }

            rules = null!;
            return false;
        }

        internal bool IsPetCreationItem(int templateId) => _creationItemIds.Contains(templateId);

        NpcPetSummonPolicy? PetOverride(string? spawnHash, string? templateHash)
        {
            if (TryGet(spawnHash, out MonsterCombatRules spawnRule) && spawnRule.Pets != null)
                return spawnRule.Pets;
            return TryGet(templateHash, out MonsterCombatRules templateRule) ? templateRule.Pets : null;
        }

        internal NpcPetSummonPolicy? PetRule(string? spawnHash, string? templateHash)
            => PetOverride(spawnHash, templateHash) ?? _petSummons?.Policy;

        internal bool RequiresPetCreator(string? spawnHash, string? templateHash)
            => PetOverride(spawnHash, templateHash) is { MaxPets: > 0 };

        public void ValidateEncounterReferences(IItemTemplateCatalog items, IGameData gameData)
            => ValidateEncounterReferences(items, gameData, (gameData as GameDataStore)?.LoadedNpcTemplates);

        internal void ValidateEncounterReferences(IItemTemplateCatalog items, IGameData gameData, NpcTemplateCatalog? templates)
        {
            if (_petSummons == null)
                throw new FileNotFoundException($"Mandatory NPC pet policy {PetSummonsFileName} is missing.");
            if (!File.Exists(AORebirth.Core.GameData.GameDataPaths.ResolveFile(gameData.RootPath, FileName)))
                throw new FileNotFoundException($"Mandatory NPC combat catalog {FileName} is missing.");

            _petSummons.ValidateReferences(items, gameData, templates);
            if (_combatRegenExclusions != null)
                foreach (int resource in _combatRegenExclusions)
                    if (PlayfieldEntryFlags.ExpansionPlayfield(gameData.GetPlayfieldMetaData(resource)) != 1)
                        throw new InvalidDataException($"{FileName}: regeneration exclusion {resource} requires an expansion-flagged playfield.");

            foreach ((string hash, MonsterCombatRules rule) in _rules)
            {
                if (rule.Pets == null && rule.HealthRegeneration == null && rule.SpawnProtection == null
                    && rule.TriggeredSelfNanos is not { Count: > 0 } && rule.Reinforcement == null && rule.AttackNano == null
                    && rule.FlatHitCurve == null && rule.TeamWeaponNano == null)
                    continue;
                if (!(templates?.HasTemplate(hash) ?? gameData.HasMobTemplate(hash)))
                    throw new InvalidDataException($"{FileName}: encounter rule refers to unknown NPC template '{hash}'.");
                NpcLevelBand[]? bands = templates?.EquipmentBands(hash).ToArray();
                if (bands is { Length: 0 })
                    throw new InvalidDataException($"{FileName}: encounter rule requires an NPC leaf template for '{hash}'.");
                rule.SpawnProtection?.ValidateReferences(hash, items, bands);
                if (rule.WorldEvent is { } encounter)
                    encounter.Validate(hash, rule, items, gameData);
                if (rule.Pets is { MaxPets: > 0 } && bands != null
                    && bands.Any(band => band.Equipment.Count(pair => HasEquipmentBinding(pair, IsPetCreationItem)) != 1))
                    throw new InvalidDataException($"{FileName}: NPC '{hash}' needs one bound pet creation item in each level band.");
                if (rule.TeamWeaponNano is int proc && !items.TryGet(proc, out _))
                    throw new InvalidDataException($"{FileName}: unresolved team weapon proc for '{hash}'.");
                if (rule.AttackNano is { } attack && !items.TryGet(attack.NanoId, out _))
                    throw new InvalidDataException($"{FileName}: missing triggered attack nano for '{hash}'.");
                if (rule.Reinforcement is { } reinforcement
                    && (!gameData.TryResolveMobTemplate(reinforcement.Hash, reinforcement.Level, out MobTemplate template)
                        || template.Hash != reinforcement.Hash || !NpcTemplateValidation.CanSpawn(template)
                        || reinforcement.OwnerReferenceLevel != null && (template.MinLevel > 1 || template.MaxLevel < reinforcement.Level)
                        || template.Has(NpcFeature.NoCombat)))
                    throw new InvalidDataException($"{FileName}: NPC '{hash}' requires a spawnable reinforcement template.");
                if (rule.Reinforcement?.Wave is { } wave &&
                    (!items.TryGet(wave.Pulse, out _) || !(templates?.HasTemplate(wave.ChildHash) ?? gameData.HasMobTemplate(wave.ChildHash))))
                    throw new InvalidDataException($"{FileName}: unresolved timed summon child for '{hash}'.");
                foreach (MonsterTriggeredSelfNano trigger in rule.TriggeredSelfNanos ?? [])
                {
                    if (!items.TryGet(trigger.NanoId, out ItemTemplate item) || NanoSpell.From(item).IsHostile)
                        throw new InvalidDataException($"{FileName}: NPC '{hash}' references invalid self nano {trigger.NanoId}.");
                    bool UploadsNano(int id) => items.TryGet(id, out ItemTemplate equipment)
                        && equipment.UploadedNanoIds().Contains(trigger.NanoId);
                    if (bands != null && bands.Any(band => !band.Equipment.Any(pair => HasEquipmentBinding(pair, UploadsNano))))
                        throw new InvalidDataException($"{FileName}: NPC '{hash}' has no equipment uploading nano {trigger.NanoId} in one or more level bands.");
                }
            }
        }

        static bool HasEquipmentBinding(List<int> pair, Func<int, bool> hasBinding)
            => pair is { Count: > 0 } && pair[0] > 0 && hasBinding(pair[0])
                && (pair.Count < 2 || pair[1] <= 0 || pair[1] == pair[0] || hasBinding(pair[1]));

        static MonsterCombatRulesCatalog Load(string root)
        {
            string path = AORebirth.Core.GameData.GameDataPaths.ResolveFile(root, FileName);
            FrozenSet<int>? exclusions = null;
            var rules = File.Exists(path)
                ? ParseRules(JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(path), JsonOptions), path, out exclusions)
                : new Dictionary<string, MonsterCombatRules>(StringComparer.OrdinalIgnoreCase);
            return new MonsterCombatRulesCatalog(rules, NpcPetSummonProfile.LoadOptional(root), exclusions);
        }

        // Retained missions keep their individual NPC stats. The current playfield owns combat suppression.
        internal static Dictionary<string, MonsterCombatRules> ParseRetainedRules(ReadOnlySpan<byte> bytes)
        {
            if (bytes.StartsWith(System.Text.Encoding.UTF8.Preamble))
                bytes = bytes[System.Text.Encoding.UTF8.Preamble.Length..];
            return ParseRules(JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(bytes, JsonOptions), FileName, out _);
        }

        static Dictionary<string, MonsterCombatRules> ParseRules(Dictionary<string, JsonElement>? file, string path,
            out FrozenSet<int>? exclusions)
        {
            exclusions = null;
            if (file == null)
                throw new InvalidDataException($"{path}: expected a combat rule object.");
            if (file.Remove("$HealthRegeneration", out var scope))
            {
                var policy = scope.Deserialize<NpcCombatRegenerationScope>(JsonOptions)
                    ?? throw new JsonException($"{FileName}: missing health regeneration scope.");
                exclusions = policy.Validate();
            }

            var rules = new Dictionary<string, MonsterCombatRules>();
            foreach (var (hash, entry) in file)
            {
                if (hash.TrimStart().StartsWith('$'))
                    throw new JsonException($"{FileName}: unknown policy '{hash}'.");
                rules.Add(hash, entry.Deserialize<MonsterCombatRules>(JsonOptions)
                    ?? throw new InvalidDataException($"{FileName}: invalid NPC rule '{hash}'."));
            }
            return ValidateRules(rules, path);
        }

        static Dictionary<string, MonsterCombatRules> ValidateRules(Dictionary<string, MonsterCombatRules>? file, string path)
        {
            var rules = new Dictionary<string, MonsterCombatRules>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, MonsterCombatRules> entry in file ?? new())
            {
                if (string.IsNullOrWhiteSpace(entry.Key) || entry.Value == null || !rules.TryAdd(entry.Key.Trim(), entry.Value))
                    throw new InvalidDataException($"{FileName}: empty, invalid or duplicate NPC rule '{entry.Key}'.");

                if (entry.Value.ExcludedProximityAggroTargetGender is { } gender
                    && (gender == Gender.None || !Enum.IsDefined(gender)))
                    throw new JsonException($"{FileName}: NPC '{entry.Key}' needs a valid ExcludedProximityAggroTargetGender.");

                if (entry.Value.WorldEvent is { } encounter && (encounter.Playfield <= 0
                    || entry.Value.SpawnProtection == null || entry.Value.AttackNano == null
                    || entry.Value.Features?.Contains(NpcFeature.Boss) != true
                    || encounter.ControlNano <= 0 || !double.IsFinite(encounter.ControlIntervalSeconds)
                    || encounter.ControlIntervalSeconds is <= 0 or > 86400 || string.IsNullOrWhiteSpace(encounter.Evidence)))
                    throw new JsonException($"{path}: '{entry.Key}' needs a protected boss, playfield, attacks and sourcing.");

                if (entry.Value.SpawnProtection is { } protection
                    && (protection.EquipmentId <= 0 || protection.NanoId <= 0
                        || entry.Key.Trim().Equals(MobTemplate.FallbackHash, StringComparison.OrdinalIgnoreCase)
                        || entry.Value.Features?.Contains(NpcFeature.NoCombat) == true))
                    throw new JsonException($"{path}: '{entry.Key}' needs positive spawn protection IDs and a combat-capable template.");
                entry.Value.Pets?.Validate($"{FileName}: NPC '{entry.Key}'");
                entry.Value.HealthRegeneration?.Validate($"{path}: {entry.Key}.HealthRegeneration");
                if (entry.Value.FlatHitCurve is { IsValid: false } || entry.Value.Reinforcement?.Wave?.ChildHitCurve is { IsValid: false })
                    throw new JsonException($"{path}: invalid flat hit scaling for '{entry.Key}'.");
                if (entry.Value.AttackNano is { } attack
                    && (attack.MinimumLevel < 1 || attack.NanoId <= 0 || !double.IsFinite(attack.IntervalSeconds) || attack.IntervalSeconds <= 0))
                    throw new JsonException($"{path}: invalid attack nano for '{entry.Key}'.");
                if (entry.Value.Reinforcement?.Wave is { } wave
                    && (wave.Positions is not { Length: > 0 } || wave.Maximum < 1 || wave.Maximum > wave.Positions.Length
                        || wave.Positions.Any(p => p == null || !float.IsFinite(p.X) || !float.IsFinite(p.Z))
                        || !double.IsFinite(wave.LifetimeSeconds) || wave.LifetimeSeconds <= 0
                        || string.IsNullOrWhiteSpace(wave.ChildHash) || wave.Pulse <= 0
                        || !double.IsFinite(wave.PulseSeconds) || wave.PulseSeconds <= 0
                        || !double.IsFinite(wave.ChildLifetimeSeconds) || wave.ChildLifetimeSeconds <= wave.PulseSeconds))
                    throw new JsonException($"{path}: invalid timed summon wave for '{entry.Key}'.");
                if (entry.Value.Reinforcement is { } timed
                    && (string.IsNullOrWhiteSpace(timed.Hash) || timed.Hash.Equals(entry.Key, StringComparison.OrdinalIgnoreCase)
                        || timed.Level <= 0 || timed.OwnerReferenceLevel is <= 0 || !double.IsFinite(timed.DelaySeconds) || timed.DelaySeconds <= 0
                        || timed.HealthBelowPercent is < 1 or > 100 || string.IsNullOrWhiteSpace(timed.Evidence)))
                    throw new JsonException($"{path}: invalid timed reinforcement for '{entry.Key}'.");
                if (entry.Value.TriggeredSelfNanos is { } triggers)
                {
                    var seen = new HashSet<int>();
                    for (int i = 0; i < triggers.Count; i++)
                    {
                        MonsterTriggeredSelfNano? trigger = triggers[i];
                        if (trigger == null || trigger.NanoId <= 0 || !seen.Add(trigger.NanoId)
                            || trigger.HealthBelowPercent is < 1 or > 100
                            || trigger.ChancePercent is < 0 or > 100
                            || trigger.MaxCastsPerFight is < 1 || trigger.CooldownSeconds < 0)
                            throw new JsonException($"{path}: {entry.Key}.TriggeredSelfNanos[{i}] needs a unique positive NanoId, "
                                + "HealthBelowPercent 1..100, ChancePercent 0..100, MaxCastsPerFight positive or null, "
                                + "and CooldownSeconds >= 0.");
                    }
                }
            }

            return rules;
        }

        /// <summary>One root's current rules; the reference is swapped whole.</summary>
        sealed class Holder(MonsterCombatRulesCatalog current)
        {
            volatile MonsterCombatRulesCatalog _current = current;

            public MonsterCombatRulesCatalog Current
            {
                get => _current;
                set => _current = value;
            }
        }
    }

    /// <summary>One mob hash's combat rules.</summary>
    public sealed class MonsterCombatRules
    {
        HashSet<int>? _hatedFamilies;

        public NpcPetSummonPolicy? Pets { get; set; }

        public NpcHealthRegenerationPolicy? HealthRegeneration { get; init; }

        public NpcSpawnProtection? SpawnProtection { get; init; }

        public MonsterWorldEvent? WorldEvent { get; init; }

        public int? TeamWeaponNano { get; init; }
        public TimedAttackNano? AttackNano { get; init; }

        public FlatHitCurve? FlatHitCurve { get; init; }
        public MonsterTimedReinforcement? Reinforcement { get; init; }

        /// <summary>Health-triggered self casts with per-fight limits; excluded from ordinary casting.</summary>
        public List<MonsterTriggeredSelfNano>? TriggeredSelfNanos { get; set; }

        /// <summary>Behaviour switches: NoCombat, NoMove, Wander, Guard, Boss (<see cref="NpcFeature"/>).</summary>
        public List<NpcFeature>? Features { get; set; }

        /// <summary>Base character gender skipped when the NPC looks for a player to attack on sight.</summary>
        public Gender? ExcludedProximityAggroTargetGender { get; set; }

        /// <summary>
        /// NPCFamily (stat 455) values this NPC attacks on sight: an NPC of one of these families that comes within
        /// its aggro range (ProximityRangeOutdoors/Indoors) is attacked as a player would be. Players' pets never are.
        /// </summary>
        public int[]? Hates { get; set; }

        /// <summary><see cref="Hates"/> as a set; null when the NPC hates no family. Not part of the file.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public IReadOnlySet<int>? HatedFamilies
            => Hates is not { Length: > 0 } ? null : _hatedFamilies ??= new HashSet<int>(Hates);
    }

    /// <summary>A single timed self cast on wear. Its native duration owns the protection deadline.</summary>
    public sealed record NpcSpawnProtection(int EquipmentId, int NanoId)
    {
        public bool CastOnUse { get; init; }

        internal void ValidateReferences(string hash, IItemTemplateCatalog items, NpcLevelBand[]? bands)
        {
            if (!items.TryGet(EquipmentId, out ItemTemplate item)
                || !item.SpellList.TryGetValue(CastOnUse ? EventType.OnUse : EventType.OnWear, out var wear)
                || CastOnUse && (wear.Count != 1 || wear[0].TickCount != 1 || wear[0].TickInterval != 0
                    || item.SpellList.ContainsKey(EventType.OnWear) || item.SpellList.ContainsKey(EventType.OnWield))
                || wear.Count(spell => spell.Is(FunctionType.CastNano) && spell.Target == (int)ItemTarget.Wearer
                    && spell.Requirements.Count == 0 && spell.TryReadInt(0, out int id) && id == NanoId) != 1
                || !items.TryGet(NanoId, out ItemTemplate nano)
                || NanoSpell.From(nano) is not { IsBuff: true, IsHostile: false, DurationCentiseconds: > 0 }
                || !nano.SpellList.TryGetValue(EventType.OnUse, out var effects)
                || !effects.Any(spell => spell.Is(FunctionType.RestrictAction) && spell.Target == (int)ItemTarget.Wearer
                    && spell.Requirements.Count == 0 && Character.RestrictsFighting(spell)))
                throw new InvalidDataException($"NPC '{hash}' requires a timed fighting restriction from its spawn protection item.");

            foreach (NpcLevelBand band in bands ?? [])
            {
                var bindings = band.Equipment.Where(pair => pair.Contains(EquipmentId)).ToArray();
                if (bindings.Length > 1 || bindings.Any(pair => pair.Any(id => id != EquipmentId)))
                    throw new InvalidDataException($"NPC '{hash}' has duplicate or interpolated spawn protection equipment.");
            }
        }
    }

    public sealed record MonsterTimedReinforcement(string Hash, int Level, double DelaySeconds,
        int HealthBelowPercent, string Evidence, MonsterWave? Wave = null, int? OwnerReferenceLevel = null)
    {
        internal int AtLevel(int ownerLevel) => OwnerReferenceLevel is int reference
            ? Math.Clamp((int)Math.Round(Level * (double)Math.Min(reference, ownerLevel) / reference), 1, Level)
            : Level;
    }

    // Only a configured actor's flat hit effects scale. Percentage effects already follow their target.
    public sealed record FlatHitCurve(int ReferenceLevel, double Exponent)
    {
        internal bool IsValid => ReferenceLevel > 0 && double.IsFinite(Exponent) && Exponent > 0;
        internal double Factor(int level) => Math.Pow(Math.Clamp(level / (double)ReferenceLevel, 0, 1), Exponent);
    }

    public sealed record SummonOffset(float X, float Z);
    public sealed record MonsterWave(int Maximum, double LifetimeSeconds, SummonOffset[] Positions,
        string ChildHash, int Pulse, double PulseSeconds, double ChildLifetimeSeconds, FlatHitCurve? ChildHitCurve = null);

    /// <summary>One scheduled, durable open-world encounter with notices from its native wear nano.</summary>
    public sealed record MonsterWorldEvent(int Playfield, int ControlNano, double ControlIntervalSeconds, string Evidence)
    {
        internal static string Notice(ItemTemplate shield, EventType phase)
        {
            if (shield.SpellList.TryGetValue(phase, out var effects))
            {
                var rows = effects.Where(row => row.Is(FunctionType.GlobalNotice)).ToArray();
                if (rows.Length == 1 && rows[0].Requirements.Count == 0 && rows[0].TryReadString(0, out string text)
                    && !string.IsNullOrWhiteSpace(text))
                    return text;
            }
            throw new InvalidDataException($"World encounter requires one unconditional global notice for {phase}.");
        }

        internal void Validate(string hash, MonsterCombatRules rule, IItemTemplateCatalog items, IGameData gameData)
        {
            var points = gameData.GetPlayfieldSpawns(Playfield).Spawns?.Where(point => point.HashText == hash).ToArray();
            if (points is not { Length: 1 } || points[0].Extensions?.SeasonalMaster == null
                || points[0].Extensions.Events is not { Length: 1 } || points[0].RespawnTime <= 0 || points[0].RespawnChance != 100
                || points[0].MinLevel != points[0].MaxLevel || points[0].NpcTemplateHash != hash
                || !items.TryGet(rule.SpawnProtection!.NanoId, out var shield)
                || !items.TryGet(ControlNano, out var control) || NanoSpell.From(control) is not { IsBuff: true, IsHostile: true }
                || !control.SpellList.TryGetValue(EventType.OnUse, out var actions)
                || actions.Count != 1 || !actions[0].Is(FunctionType.MindControl) || actions[0].Requirements.Count != 0
                || !items.TryGet(rule.AttackNano!.NanoId, out var attack)
                || !attack.SpellList.TryGetValue(EventType.OnUse, out var attacks)
                || !attacks.Any(row => row.Is(FunctionType.AreaCastNano) && row.TryReadInt(0, out int id)
                    && row.TryReadInt(1, out int radius) && radius > 0
                    && items.TryGet(id, out var child) && NanoSpell.From(child).IsHostile
                    && child.SpellList.TryGetValue(EventType.OnUse, out var effects)
                    && effects.Any(effect => effect.Is(FunctionType.Hit) && effect.TryReadInt(0, out int stat)
                        && stat == (int)CharacterStat.Health && effect.TryReadInt(1, out int minimum) && minimum < 0)))
                throw new InvalidDataException($"Invalid scheduled world encounter '{hash}' in playfield {Playfield}.");
            Notice(shield, EventType.OnUse);
            Notice(shield, EventType.OnTerminate);
        }
    }

    public sealed record TimedAttackNano(int NanoId, double IntervalSeconds, int MinimumLevel = 1);

    /// <summary>A health threshold rolls once per fight; selected casts use their own count and cooldown.</summary>
    public sealed class MonsterTriggeredSelfNano
    {
        public required int NanoId { get; set; }

        public required int HealthBelowPercent { get; set; }

        public required int ChancePercent { get; set; }

        /// <summary>Successful executions allowed after the roll; null means unlimited. Reset restores the allowance.</summary>
        public required int? MaxCastsPerFight { get; set; }

        /// <summary>Additional delay after successful execution; normal casting cadence and recharge still apply.</summary>
        public required int CooldownSeconds { get; set; }
    }
}
