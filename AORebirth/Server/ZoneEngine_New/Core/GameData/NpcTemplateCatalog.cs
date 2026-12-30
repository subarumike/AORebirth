namespace ZoneEngine_New.Core.GameData
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.IO;
    using System.Linq;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Mobs;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Inventory;

    /// <summary>
    /// NpcTemplates.json can define a spawnable NPC, a family, or an established identity awaiting a spawn profile.
    /// Optional <c>SpawnAll</c> on a parent spawns every child branch instead of one random child.
    /// </summary>
    public sealed class NpcTemplateCatalog
    {
        static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        };

        readonly Dictionary<string, string[]> _families;
        readonly Dictionary<string, NpcLeaf> _leaves;
        readonly Dictionary<string, NpcIdentity> _identityOnly;
        readonly HashSet<string> _spawnAll;
        readonly Random _random;

        public NpcTemplateCatalog(
            Dictionary<string, string[]> families,
            Dictionary<string, NpcLeaf> leaves,
            Random? random = null,
            HashSet<string>? spawnAll = null)
            : this(families, leaves, new Dictionary<string, NpcIdentity>(StringComparer.Ordinal), random, spawnAll)
        {
        }

        NpcTemplateCatalog(Dictionary<string, string[]> families, Dictionary<string, NpcLeaf> leaves,
            Dictionary<string, NpcIdentity> identityOnly, Random? random, HashSet<string>? spawnAll)
        {
            ArgumentNullException.ThrowIfNull(families);
            ArgumentNullException.ThrowIfNull(leaves);
            _families = families;
            _leaves = leaves;
            _identityOnly = identityOnly;
            _spawnAll = spawnAll ?? new HashSet<string>(StringComparer.Ordinal);
            _random = random ?? Random.Shared;
        }

        /// <summary>
        /// A leaf hash's rules from the current or retained MonsterCombatRules catalog.
        /// </summary>
        internal Func<string, MonsterCombatRules?>? CombatRules { get; set; }

        public int FamilyCount => _families.Count;

        public int LeafCount => _leaves.Count;

        internal IEnumerable<int> EquipmentTemplateIds(string? hash = null)
            => EquipmentBands(hash).SelectMany(band => EquipmentTemplateIds(band.Equipment));

        internal IEnumerable<NpcLevelBand> EquipmentBands(string? hash)
            => hash == null ? _leaves.Values.SelectMany(leaf => leaf.Bands)
                : _leaves.TryGetValue(hash, out NpcLeaf? leaf) ? leaf.Bands : [];

        static IEnumerable<int> EquipmentTemplateIds(IEnumerable<List<int>> equipment)
        {
            foreach (List<int> pair in equipment)
            {
                if (pair == null || pair.Count == 0 || pair[0] <= 0)
                    continue;
                yield return pair[0];
                if (pair.Count >= 2 && pair[1] > 0 && pair[1] != pair[0])
                    yield return pair[1];
            }
        }

        public static NpcTemplateCatalog Parse(string? json, Random? random = null)
            => Create(string.IsNullOrWhiteSpace(json) ? null
                : JsonSerializer.Deserialize<Dictionary<string, NpcHashDto>>(json, JsonOptions), random);

        internal static NpcTemplateCatalog ParseUtf8(ReadOnlySpan<byte> json)
            => Create(JsonSerializer.Deserialize<Dictionary<string, NpcHashDto>>(json, JsonOptions), random: null);

        static NpcTemplateCatalog Create(Dictionary<string, NpcHashDto>? records, Random? random)
        {
            var families = new Dictionary<string, string[]>(StringComparer.Ordinal);
            var leaves = new Dictionary<string, NpcLeaf>(StringComparer.Ordinal);
            var identityOnly = new Dictionary<string, NpcIdentity>(StringComparer.Ordinal);
            var spawnAll = new HashSet<string>(StringComparer.Ordinal);
            if (records == null)
                return new NpcTemplateCatalog(families, leaves, random, spawnAll);

            foreach (KeyValuePair<string, NpcHashDto> pair in records)
            {
                string hash = pair.Key;
                if (pair.Value == null)
                    continue;

                string[]? children = pair.Value.Children;
                NpcLevelBand[]? bands = pair.Value.Templates;
                if (pair.Value.ExactLevelStats != null && (bands is not { Length: > 0 } || children?.Length > 0))
                    throw new JsonException("Exact level stats require a template leaf: " + hash);
                if (pair.Value.ExactLevels != null && (bands is not { Length: > 0 } || children?.Length > 0))
                    throw new JsonException("Exact appearance requires a template leaf: " + hash);
                if (pair.Value.IdentityOnly is { } identity)
                {
                    if (string.IsNullOrWhiteSpace(hash) || hash == MobTemplate.FallbackHash
                        || children != null || bands != null || pair.Value.SpawnAll)
                        throw new JsonException("Identity-only NPC requires a non-fallback hash and cannot define templates or children: " + hash);
                    if (string.IsNullOrWhiteSpace(identity.Name) || !identity.HasValidMonsterData()
                        || string.IsNullOrWhiteSpace(identity.Provenance)
                        || !Enum.IsDefined(identity.Appearance) || !Enum.IsDefined(identity.Stats)
                        || !Enum.IsDefined(identity.Behavior) || !Enum.IsDefined(identity.Loot))
                        throw new JsonException("Invalid identity-only NPC: " + hash);
                    identityOnly.Add(hash, identity);
                    continue;
                }

                if (string.IsNullOrEmpty(hash))
                    continue;

                if (children != null && children.Length > 0)
                {
                    families[hash] = children;
                    if (pair.Value.SpawnAll)
                        spawnAll.Add(hash);
                    continue;
                }

                if (bands == null || bands.Length == 0)
                    continue;

                foreach (NpcLevelBand band in bands)
                    band?.FixedShop?.Validate(hash, band.Equipment);

                if (bands.Any(band => band == null || band.Meshes?.Any(mesh => mesh == null) == true))
                    throw new JsonException("Invalid level band or mesh in NPC template " + hash);
                foreach (NpcLevelBand band in bands)
                {
                    if (band.Equipment?.Any(entry => entry is { Count: > 3 }
                        || entry is { Count: 3 } && entry[2] is < 1 or > 500) == true)
                        throw new JsonException($"NPC '{hash}' at level {band.Level} has invalid equipment quality.");
                    ValidateDistinctLoot(hash, band);
                    if (band.IncarnatorStatOverrides is not { } overrides)
                        continue;
                    // One unambiguous donor for equipment, loot and non-scaling appearance.
                    if (bands.Length != 1 || overrides.Count == 0 || band.Stats == null)
                        throw new JsonException($"Invalid Incarnator base for {hash}.");
                    foreach (var (level, values) in overrides)
                    {
                        if (level <= 0 || values == null || values.Count == 0
                            || values.Keys.Any(key => !band.Stats.ContainsKey(key)
                                || key is (int)CharacterStat.Level or (int)CharacterStat.MonsterData)
                            || level != band.Level && (!values.TryGetValue((int)CharacterStat.MaxHealth, out int hp)
                                || hp <= 0 || values.GetValueOrDefault((int)CharacterStat.Health) != hp))
                            throw new JsonException($"Invalid Incarnator stats for {hash} at {level}.");
                    }
                }
                Array.Sort(bands, static (left, right) => left.Level.CompareTo(right.Level));
                var leaf = new NpcLeaf(hash, bands);
                if (pair.Value.ExactLevelStats is { } points)
                {
                    foreach (var (level, stats) in points)
                        if (level < leaf.MinLevel || level > leaf.MaxLevel || stats is not { Count: > 0 }
                            || stats.ContainsKey((int)CharacterStat.Level))
                            throw new JsonException($"Invalid exact stats for {hash} at {level}.");
                    leaf.ExactLevelStats = points.ToImmutableDictionary(p => p.Key, p => p.Value.ToImmutableDictionary());
                }
                if (pair.Value.ExactLevels is { } appearances)
                {
                    foreach ((int level, NpcLevelAppearance point) in appearances)
                    {
                        if (level < leaf.MinLevel || level > leaf.MaxLevel || point == null
                            || point.RightHandLayer is not (null or 2 or 4)
                            || point.LeftHandLayer is not (null or 2 or 4)
                            || (point.LeftHand == null) != (point.LeftHandLayer == null)
                            || point.AppearanceFlags is { } flags && (flags & ~(SimpleCharFullUpdateFlags.UnknownFlag6
                                | SimpleCharFullUpdateFlags.IsPet)) != 0
                            || point.Meshes?.Any(m => m == null || m.Id == 0 || m.OverrideTextureId < 0) == true
                            || point.PublishedWeaponTags is { } tags && (point.RightHand == null || tags.Count is 0 or > 15
                                || tags.Distinct(StringComparer.Ordinal).Count() != tags.Count
                                || tags.Any(tag => tag == null || tag.Length != 4 || !tag.All(char.IsAsciiLetterOrDigit)))
                            || point.Textures?.Any(slot => slot.Key < 0 || slot.Value < 0) == true
                            || point.TextureOverrides?.Any(t => t == null || string.IsNullOrWhiteSpace(t.Material)
                                || t.Material.Length > TextureOverride.MaterialNameLength || t.Texture <= 0) == true)
                            throw new JsonException($"Invalid exact appearance for {hash} at {level}.");
                        if (point.RightHand is { } hand)
                        {
                            SelectBands(bands, level, out var low, out var high, out double t);
                            var equipment = (t <= 0.5 ? low : high).Equipment;
                            int matches = equipment.Count(pair => pair is { Count: > 0 } && hand.Matches(pair[0],
                                pair.Count > 1 ? pair[1] : pair[0]));
                            if (hand.LowId <= 0 || hand.HighId <= 0 || hand.AttackDelay <= 0 || hand.RechargeDelay <= 0
                                || hand.Meshless != (point.RightHandLayer == null)
                                || hand.Meshless && (hand.AttachmentQuality == null || hand.LowId != hand.HighId)
                                || hand.AttachmentQuality is <= 0 or > 500
                                || matches != (hand.AttachmentQuality.HasValue ? 0 : 1))
                                throw new JsonException($"Invalid visible hand for '{hash}' at level {level}.");
                        }
                        // Independent left-hand attachments have no combat slot or timing fields.
                        if (point.LeftHand is { } left)
                        {
                            SelectBands(bands, level, out var low, out var high, out double t);
                            var equipment = (t <= 0.5 ? low : high).Equipment;
                            if (left.LowId <= 0 || left.HighId != left.LowId || left.Meshless
                                || left.AttachmentQuality is null or <= 0 or > 500
                                || left.AttackDelay != 0 || left.RechargeDelay != 0
                                || equipment.Any(pair => pair is { Count: > 0 } && left.Matches(pair[0],
                                    pair.Count > 1 ? pair[1] : pair[0])))
                                throw new JsonException($"Invalid left attachment for '{hash}' at level {level}.");
                        }
                    }
                    leaf.ExactLevels = appearances.ToImmutableDictionary();
                }
                leaves[hash] = leaf;
            }

            if (identityOnly.Count > 0)
            {
                foreach (string family in families.Keys)
                    if (HasBranch(family, identityOnly.ContainsKey, new HashSet<string>(StringComparer.Ordinal))
                        && HasBranch(family, static hash => hash == MobTemplate.FallbackHash, new HashSet<string>(StringComparer.Ordinal)))
                        throw new JsonException("NPC family cannot combine identity-only entries and the unresolved fallback: " + family);
            }

            return new NpcTemplateCatalog(families, leaves, identityOnly, random, spawnAll);

            bool HasBranch(string hash, Predicate<string> matches, HashSet<string> seen)
                => !string.IsNullOrEmpty(hash) && seen.Add(hash)
                    && (matches(hash) || (families.TryGetValue(hash, out string[]? children)
                        && children.Any(child => HasBranch(child, matches, seen))));
        }

        public bool CanResolve(string hash)
        {
            if (string.IsNullOrEmpty(hash))
                return false;
            if (CanResolveCore(hash, new HashSet<string>(StringComparer.Ordinal)))
                return true;

            return CanUseFallback(hash);
        }

        static void ValidateDistinctLoot(string hash, NpcLevelBand band)
        {
            int remaining = Corpse.LootCapacity;
            HashSet<int>? identities = null;
            foreach (MobItemTableEntry row in band.LootTable ?? [])
            {
                if (row == null)
                    continue;
                if (row.ChanceOutOf <= 0 || row.FixedQuality is <= 0
                    || row.RollTogether && (!row.DistinctItems.IsDefault || row.WeightedPool || row.FixedQuality == null
                        || row.Repeats < 1 || row.Repeats > remaining || row.Chance <= 0 || row.Chance > row.ChanceOutOf
                        || string.IsNullOrWhiteSpace(row.Hash))
                    || row.QualityRadius is < 0 or > 400
                    || row.UseExactTemplateAtQuality && (row.WeightedPool || !row.DistinctItems.IsDefault)
                    || row.QualityRadius.HasValue && (row.FixedQuality.HasValue || row.LevelMod != 0 || !row.DistinctItems.IsDefault)
                    || row.WeightedPool && (string.IsNullOrWhiteSpace(row.Hash) || row.Chance < 0
                        || row.Chance > row.ChanceOutOf || row.Repeats <= 0))
                    throw new JsonException($"NPC '{hash}' at level {band.Level} has invalid loot roll parameters.");
                if (row.RollTogether)
                    remaining -= row.Repeats;
                if (row.DistinctItems.IsDefault)
                    continue;
                if (!string.IsNullOrEmpty(row.Hash) || row.LevelMod != 0 || row.Chance != 100
                    || row.ChanceOutOf != 100 || row.FixedQuality.HasValue || row.WeightedPool
                    || row.Repeats < 1 || row.Repeats > row.DistinctItems.Length || row.Repeats > remaining)
                    throw new JsonException($"NPC '{hash}' at level {band.Level} has an invalid distinct loot quantity or selection policy.");
                remaining -= row.Repeats;
                identities ??= new HashSet<int>();
                foreach (DistinctLootItem item in row.DistinctItems)
                    if (item.TemplateId <= 0 || item.Weight <= 0 || !identities.Add(item.TemplateId))
                        throw new JsonException($"NPC '{hash}' at level {band.Level} has an invalid or overlapping distinct loot item {item.TemplateId}.");
            }
        }

        internal void ValidateWeightedLootReferences(HashItemCatalog pools, IItemTemplateCatalog items)
        {
            var checkedPools = new HashSet<string>(StringComparer.Ordinal);
            foreach (NpcLeaf leaf in _leaves.Values)
                foreach (NpcLevelBand band in leaf.Bands)
                    foreach (MobItemTableEntry row in band.LootTable ?? [])
                    {
                        if (row is { RollTogether: true } && (!pools.TryGetInstance(row.Hash, out var leafItem)
                            || leafItem.TemplateIds.Length != 1 || !items.TryGet(leafItem.TemplateIds[0], out var template)
                            || template.Quality != row.FixedQuality))
                            throw new InvalidDataException($"NPC '{leaf.Hash}' needs a fixed template and QL for '{row.Hash}'.");
                        if (row is not { WeightedPool: true } || !checkedPools.Add(row.Hash))
                            continue;
                        var members = pools.GetEquipmentLootMembers(row.Hash);
                        if (members is not { Count: > 0 })
                            throw new InvalidDataException($"NPC '{leaf.Hash}' has an unknown weighted loot pool '{row.Hash}'.");
                        foreach (var member in members)
                            foreach (int id in member.Family.TemplateIds)
                                if (!items.TryGet(id, out _))
                                    throw new InvalidDataException($"Weighted loot pool '{row.Hash}' has an unknown item {id}.");
                    }
        }

        internal void ValidateHandReferences(IItemTemplateCatalog items)
        {
            foreach (NpcLeaf leaf in _leaves.Values)
                foreach (var (level, point) in leaf.ExactLevels)
                {
                    if (point.LeftHand is { } left
                        && (!items.TryGet(left.LowId, out var attachment) || attachment.Quality != left.AttachmentQuality
                            || !attachment.Stats.TryGetValue(CharacterStat.WeaponMesh, out int leftMesh) || leftMesh <= 0))
                        throw new InvalidDataException($"NPC '{leaf.Hash}' at level {level} has invalid left attachment.");
                    if (point.RightHand is not { } hand)
                        continue;
                    if (!items.TryGet(hand.LowId, out var low) || !items.TryGet(hand.HighId, out var high)
                        || (hand.Meshless
                            ? low.Stats.GetValueOrDefault(CharacterStat.ItemClass) != (int)AORebirth.Enums.ItemClass.Weapon
                                || low.Stats.GetValueOrDefault(CharacterStat.WeaponMesh) > 0
                                || low.Stats.GetValueOrDefault(CharacterStat.WeaponMeshRight) > 0
                            : !low.Stats.TryGetValue(CharacterStat.WeaponMesh, out int mesh) || mesh <= 0)
                        || hand.AttachmentQuality is int ql && (ql < low.Quality || ql > high.Quality))
                        throw new InvalidDataException($"NPC '{leaf.Hash}' at level {level} has invalid visible hand items.");

                    SelectBands(leaf.Bands, level, out var lower, out var upper, out double t);
                    var equipment = (t <= 0.5 ? lower : upper).Equipment;
                    if (hand.LowId == hand.HighId && hand.AttachmentQuality == null)
                    {
                        foreach (var pair in equipment)
                            if (pair is { Count: >= 2 } && pair[1] == hand.HighId && pair[0] != hand.LowId
                                && (pair.Count == 3 ? pair[2] : level) < high.Quality)
                                throw new InvalidDataException($"NPC '{leaf.Hash}' at level {level} cannot publish the high endpoint.");
                    }

                    if (point.PublishedWeaponTags is not { } tags)
                        continue;
                    var sources = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var pair in equipment)
                    {
                        if (pair is { Count: > 0 } && items.TryGet(pair[0], out var item)
                            && NpcCharacter.TryFindEquipMonsterWeaponHash(item, out string tag) && !sources.Add(tag))
                            throw new InvalidDataException($"NPC '{leaf.Hash}' at level {level} has a duplicate weapon tag.");
                    }
                    // A separate attachment can occupy the hand without an unlisted attack.
                    // A wielded hand still needs the original one unlisted swing.
                    int unlisted = hand.AttachmentQuality.HasValue ? 0 : 1;
                    if (sources.Count != tags.Count + unlisted || !sources.IsSupersetOf(tags))
                        throw new InvalidDataException($"NPC '{leaf.Hash}' at level {level} has inconsistent weapon tags.");
                }
        }

        internal void ValidateDistinctLootReferences(IItemTemplateCatalog items)
        {
            foreach (NpcLeaf leaf in _leaves.Values)
                foreach (NpcLevelBand band in leaf.Bands)
                    foreach (MobItemTableEntry row in band.LootTable ?? [])
                    {
                        if (row == null || row.DistinctItems.IsDefault)
                            continue;
                        foreach (DistinctLootItem candidate in row.DistinctItems)
                            if (!items.TryGet(candidate.TemplateId, out var item) || item.Quality <= 0)
                                throw new InvalidDataException($"NPC '{leaf.Hash}' at level {band.Level} has an unknown distinct loot template {candidate.TemplateId}.");
                    }
        }

        /// <summary>True when <paramref name="hash"/> resolves to an authored template, ignoring the placeholder fallback.</summary>
        public bool HasTemplate(string hash)
            => !string.IsNullOrEmpty(hash) && CanResolveCore(hash, new HashSet<string>(StringComparer.Ordinal));

        public bool TryGetIdentityOnlyNpc(string hash, out NpcIdentity identity)
        {
            identity = null!;
            return !string.IsNullOrEmpty(hash) && _identityOnly.TryGetValue(hash, out identity!);
        }

        internal bool CanBindSpawn(string hash)
            => CanBindSpawn(hash, new HashSet<string>(StringComparer.Ordinal));

        bool CanBindSpawn(string hash, HashSet<string> trail)
        {
            if (string.IsNullOrWhiteSpace(hash) || hash == MobTemplate.FallbackHash || !trail.Add(hash))
                return false;
            try
            {
                if (_leaves.TryGetValue(hash, out NpcLeaf? leaf))
                    return leaf.Bands.All(band => !string.IsNullOrWhiteSpace(band.Name));
                return _families.TryGetValue(hash, out string[]? children)
                    && children.All(child => CanBindSpawn(child, trail));
            }
            finally
            {
                trail.Remove(hash);
            }
        }

        public bool TryGetLeaf(string hash, out NpcLeaf leaf)
        {
            if (string.IsNullOrEmpty(hash) || !_leaves.TryGetValue(hash, out NpcLeaf? found))
            {
                leaf = null!;
                return false;
            }

            leaf = found;
            return true;
        }

        public bool TryResolve(string hash, int? level, out MobTemplate template)
        {
            template = null!;
            if (string.IsNullOrEmpty(hash))
                return false;
            if (TryResolveLeaf(hash, level, out NpcLeaf leaf))
            {
                template = Materialize(leaf, level);
                return true;
            }

            if (!CanUseFallback(hash) || !_leaves.TryGetValue(MobTemplate.FallbackHash, out NpcLeaf fallback))
                return false;

            template = Materialize(fallback, level);
            return true;
        }

        bool CanUseFallback(string hash)
        {
            if (string.Equals(hash, MobTemplate.FallbackHash, StringComparison.Ordinal))
                return false;
            if (_leaves.ContainsKey(hash) || _families.ContainsKey(hash) || _identityOnly.ContainsKey(hash))
                return false;

            return _leaves.ContainsKey(MobTemplate.FallbackHash);
        }

        bool CanResolveCore(string hash, HashSet<string> seen)
        {
            if (!seen.Add(hash))
                return false;
            if (_leaves.ContainsKey(hash))
                return true;
            if (!_families.TryGetValue(hash, out string[]? children) || children.Length == 0)
                return false;

            for (int i = 0; i < children.Length; i++)
            {
                string child = children[i];
                if (string.IsNullOrEmpty(child))
                    continue;
                if (CanResolveCore(child, seen))
                    return true;
            }

            return false;
        }

        bool TryResolveLeaf(string hash, int? level, out NpcLeaf leaf)
        {
            leaf = null!;
            if (string.IsNullOrEmpty(hash))
                return false;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            string current = hash;
            while (_families.TryGetValue(current, out string[]? children) && children.Length > 0)
            {
                if (!seen.Add(current))
                    return false;

                string? pick = PickChild(children, level);
                if (string.IsNullOrEmpty(pick))
                    return false;

                current = pick;
            }

            return _leaves.TryGetValue(current, out leaf!);
        }

        /// <summary>
        /// Appends the NPCs one spawn of <paramref name="hash"/> should create.
        /// A parent with <c>SpawnAll</c> contributes every child branch. Any other parent contributes one random child.
        /// An unknown hash contributes the placeholder fallback when that leaf exists.
        /// </summary>
        public void CollectSpawns(string hash, int? level, List<MobTemplate> into)
            => CollectSpawns(hash, level, into, random: null);

        internal void CollectSpawns(string hash, int? level, List<MobTemplate> into, Random? random)
        {
            ArgumentNullException.ThrowIfNull(into);
            if (string.IsNullOrEmpty(hash))
                return;

            int start = into.Count;
            CollectSpawns(hash, level, into, new HashSet<string>(StringComparer.Ordinal), random ?? _random);
            if (into.Count != start)
                return;

            if (CanUseFallback(hash) && _leaves.TryGetValue(MobTemplate.FallbackHash, out NpcLeaf fallback))
                into.Add(Materialize(fallback, level));
        }

        void CollectSpawns(string hash, int? level, List<MobTemplate> into, HashSet<string> trail, Random random)
        {
            if (string.IsNullOrEmpty(hash) || !trail.Add(hash))
                return;

            try
            {
                if (_families.TryGetValue(hash, out string[]? children) && children.Length > 0)
                {
                    if (_spawnAll.Contains(hash))
                    {
                        for (int i = 0; i < children.Length; i++)
                            CollectSpawns(children[i], level, into, trail, random);
                        return;
                    }

                    string? pick = PickChild(children, level, random);
                    if (!string.IsNullOrEmpty(pick))
                        CollectSpawns(pick, level, into, trail, random);
                    return;
                }

                if (_leaves.TryGetValue(hash, out NpcLeaf? leaf))
                    into.Add(Materialize(leaf, level));
            }
            finally
            {
                trail.Remove(hash);
            }
        }

        /// <summary>
        /// Random child. With a requested level, only children whose template range covers it are
        /// eligible; when none do, the children whose range lies closest to the level are used instead.
        /// </summary>
        string? PickChild(string[] children, int? level, Random? random = null)
        {
            random ??= _random;
            if (level is not > 0)
                return PickAny(children, random);

            var eligible = new List<string>(children.Length);
            int bestDistance = int.MaxValue;
            for (int i = 0; i < children.Length; i++)
            {
                string child = children[i];
                if (string.IsNullOrEmpty(child))
                    continue;
                if (!TryGetLevelRange(child, new HashSet<string>(StringComparer.Ordinal), out int min, out int max))
                    continue;

                int distance = level.Value < min ? min - level.Value
                    : level.Value > max ? level.Value - max
                    : 0;
                if (distance > bestDistance)
                    continue;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    eligible.Clear();
                }

                eligible.Add(child);
            }

            if (eligible.Count == 0)
                return PickAny(children, random);

            return eligible[random.Next(eligible.Count)];
        }

        static string? PickAny(string[] children, Random random)
        {
            int viable = 0;
            for (int i = 0; i < children.Length; i++)
            {
                if (!string.IsNullOrEmpty(children[i]))
                    viable++;
            }

            if (viable == 0)
                return null;

            int index = random.Next(viable);
            for (int i = 0; i < children.Length; i++)
            {
                if (string.IsNullOrEmpty(children[i]))
                    continue;
                if (index == 0)
                    return children[i];
                index--;
            }

            return null;
        }

        /// <summary>Union of the template level ranges of every leaf reachable from <paramref name="hash"/>.</summary>
        bool TryGetLevelRange(string hash, HashSet<string> seen, out int min, out int max)
        {
            min = int.MaxValue;
            max = int.MinValue;
            if (string.IsNullOrEmpty(hash) || !seen.Add(hash))
                return false;

            if (_leaves.TryGetValue(hash, out NpcLeaf? leaf))
            {
                seen.Remove(hash);
                min = Math.Min(leaf.MinLevel, leaf.MaxLevel);
                max = Math.Max(leaf.MinLevel, leaf.MaxLevel);
                return true;
            }

            if (!_families.TryGetValue(hash, out string[]? children))
            {
                seen.Remove(hash);
                return false;
            }

            bool found = false;
            for (int i = 0; i < children.Length; i++)
            {
                if (!TryGetLevelRange(children[i], seen, out int childMin, out int childMax))
                    continue;

                min = Math.Min(min, childMin);
                max = Math.Max(max, childMax);
                found = true;
            }

            seen.Remove(hash);
            return found;
        }

        internal bool TryResolveIncarnator(string hash, int level, out MobTemplate template)
        {
            template = null!;
            if (level <= 0 || !TryGetLeaf(hash, out var leaf))
                return false;

            // An exact crystal variant must never extend a world spawn's range or
            // contribute an interpolation endpoint to any other requested level.
            var variants = leaf.Bands[0].IncarnatorStatOverrides;
            if (variants != null && variants.TryGetValue(level, out var stats))
                template = Materialize(leaf, level, stats);
            else
                template = Materialize(leaf, level);
            return true;
        }

        internal MobTemplate Materialize(NpcLeaf leaf, int? desiredLevel)
            => Materialize(leaf, desiredLevel, null);

        MobTemplate Materialize(NpcLeaf leaf, int? desiredLevel, Dictionary<int, int>? overrides)
        {
            ArgumentNullException.ThrowIfNull(leaf);

            NpcLevelBand[] bands = leaf.Bands;
            int min = bands[0].Level;
            int max = bands[^1].Level;
            if (max < min)
                (min, max) = (max, min);

            int level = desiredLevel is > 0 ? desiredLevel.Value : min;
            if (level < min)
                level = min;
            else if (level > max)
                level = max;

            SelectBands(bands, level, out NpcLevelBand low, out NpcLevelBand high, out double t);
            NpcLevelBand nearest = t <= 0.5 ? low : high;
            Dictionary<int, int> stats = InterpolateStats(low, high, t);
            // A movement mode is a posture choice, so an in-between level must not synthesize a different mode.
            if (nearest.Stats?.TryGetValue((int)CharacterStat.CurrentMovementMode, out int movementMode) == true)
                stats[(int)CharacterStat.CurrentMovementMode] = movementMode;
            else
                stats.Remove((int)CharacterStat.CurrentMovementMode);
            if (nearest.CharacterFlags.HasValue)
                stats[(int)CharacterStat.Flags] = nearest.CharacterFlags.Value;

            if (overrides != null)
            {
                min = max = level = desiredLevel!.Value;
                foreach (var (stat, value) in overrides)
                    stats[stat] = value;
            }
            // An observation is exact at one level. It never changes interpolation on either side.
            if (leaf.ExactLevelStats.TryGetValue(level, out var measured))
                foreach (var (stat, value) in measured)
                    stats[stat] = value;
            leaf.ExactLevels.TryGetValue(level, out var point);
            stats[(int)CharacterStat.Level] = level;
            bool isFallback = string.Equals(leaf.Hash, MobTemplate.FallbackHash, StringComparison.Ordinal);
            MonsterCombatRules? rules = CombatRules?.Invoke(leaf.Hash);
            var equipment = CopyPairs(nearest.Equipment);
            // Keep captured bindings in their original slots. Supply only missing pairs on the materialized copy.
            if (rules?.SpawnProtection is { } protection && !equipment.Any(pair => pair.Contains(protection.EquipmentId)))
                equipment.Add([protection.EquipmentId, protection.EquipmentId]);

            return new MobTemplate
            {
                Hash = leaf.Hash,
                Name = nearest.Name ?? string.Empty,
                TemplateId = nearest.TemplateId,
                HasHeadMesh = nearest.HasHeadMesh,
                Stats = stats,
                Features = ResolveFeatures(rules, stats, isFallback),
                SpawnProtection = rules?.SpawnProtection,
                HealthRegeneration = rules?.HealthRegeneration ?? NpcHealthRegenerationPolicy.Compatibility,
                TeamWeaponNano = rules?.TeamWeaponNano,
                FlatHitFactor = rules?.FlatHitCurve?.Factor(level) ?? 1,
                Reinforcement = rules?.Reinforcement,
                MinLevel = min,
                MaxLevel = max,
                UnresolvedPlaceholder = isFallback,
                Equipment = equipment,
                FixedShop = nearest.FixedShop,
                Textures = CopyStats(point?.Textures ?? nearest.Textures),
                PreserveEmptyTextureSlots = point?.Textures != null,
                FullUpdateUnknownFlag2 = point?.FullUpdateUnknownFlag2 == true,
                AppearanceFlags = point?.AppearanceFlags,
                PublishedCharacterFlags = point?.PublishedCharacterFlags,
                UseOwnerExpansions = point?.UseOwnerExpansions == true,
                RightHand = point?.RightHand,
                RightHandLayer = point?.RightHandLayer,
                LeftHand = point?.LeftHand,
                LeftHandLayer = point?.LeftHandLayer,
                PublishedWeaponTags = point?.PublishedWeaponTags?.ToImmutableArray() ?? [],
                Meshes = (point?.Meshes ?? nearest.Meshes ?? []).Select(mesh => new Mesh
                {
                    Position = mesh.Position,
                    Id = mesh.Id,
                    OverrideTextureId = mesh.OverrideTextureId,
                    Layer = mesh.Layer
                }).ToList(),
                TextureOverrides = new List<TextureOverride>(point?.TextureOverrides ?? nearest.TextureOverrides),
                CorpseFullUpdateTemplate = CopyCorpseFullUpdateTemplate(nearest.CorpseFullUpdateTemplate),
                KnuBotId = nearest.KnuBotId,
                ItemTable = CopyLoot(nearest.LootTable)
            };
        }

        /// <summary>
        /// A timed protection rule supersedes only the inferred blue-name restriction.
        /// Explicit NoCombat and the unresolved placeholder remain non-combat.
        /// </summary>
        static HashSet<NpcFeature> ResolveFeatures(MonsterCombatRules? rules, Dictionary<int, int> stats, bool isFallback)
        {
            var features = new HashSet<NpcFeature>(rules?.Features ?? []);
            bool hasFlags = stats.TryGetValue((int)CharacterStat.Flags, out int flags) && !Entities.StatCollection.IsUnset(flags);
            if (isFallback || (rules?.SpawnProtection == null && hasFlags && Helpers.CombatRules.IsBlueNameNpc(flags)))
                features.Add(NpcFeature.NoCombat);
            if (!isFallback && hasFlags && (flags & BossTemplateFlag) != 0)
                features.Add(NpcFeature.Boss);
            return features;
        }

        /// <summary>
        /// Flags (stat 0) bit set on the named and boss mobs' templates: Abmouth Supremus, The Beast, Aztur and Hezak the
        /// Immortal, Anansi, Tarasque, the Kyr'Ozch Fleet Admirals; never on ordinary mobs (ICC Peacekeeper, Cultist,
        /// Barking Chimera). 1025 of the NpcTemplates.json hashes have it.
        /// </summary>
        const int BossTemplateFlag = 0x2;

        static void SelectBands(
            NpcLevelBand[] bands,
            int level,
            out NpcLevelBand low,
            out NpcLevelBand high,
            out double t)
        {
            for (int i = 0; i < bands.Length; i++)
            {
                if (bands[i].Level != level)
                    continue;

                low = bands[i];
                high = bands[i];
                t = 0;
                return;
            }

            int upper = bands.Length - 1;
            for (int i = 0; i < bands.Length; i++)
            {
                if (bands[i].Level >= level)
                {
                    upper = i;
                    break;
                }
            }

            if (upper <= 0)
            {
                low = bands[0];
                high = bands[0];
                t = 0;
                return;
            }

            low = bands[upper - 1];
            high = bands[upper];
            int span = high.Level - low.Level;
            t = span <= 0 ? 0 : (level - low.Level) / (double)span;
        }

        static Dictionary<int, int> InterpolateStats(NpcLevelBand low, NpcLevelBand high, double t)
        {
            if (ReferenceEquals(low, high) || t <= 0)
                return CopyStats(low.Stats);
            if (t >= 1)
                return CopyStats(high.Stats);

            var stats = new Dictionary<int, int>();
            Dictionary<int, int> lowStats = low.Stats ?? new Dictionary<int, int>();
            Dictionary<int, int> highStats = high.Stats ?? new Dictionary<int, int>();

            foreach (KeyValuePair<int, int> pair in lowStats)
            {
                int highValue = highStats.TryGetValue(pair.Key, out int found) ? found : pair.Value;
                stats[pair.Key] = Lerp(pair.Value, highValue, t);
            }

            foreach (KeyValuePair<int, int> pair in highStats)
            {
                if (stats.ContainsKey(pair.Key))
                    continue;
                stats[pair.Key] = pair.Value;
            }

            return stats;
        }

        static int Lerp(int a, int b, double t)
            => (int)Math.Round(a + ((b - a) * t), MidpointRounding.AwayFromZero);

        static Dictionary<int, int> CopyStats(Dictionary<int, int>? source)
        {
            var copy = new Dictionary<int, int>();
            if (source == null)
                return copy;

            foreach (KeyValuePair<int, int> pair in source)
                copy[pair.Key] = pair.Value;

            return copy;
        }

        static List<List<int>> CopyPairs(List<List<int>>? source)
        {
            var copy = new List<List<int>>();
            if (source == null)
                return copy;

            for (int i = 0; i < source.Count; i++)
            {
                List<int>? pair = source[i];
                copy.Add(pair == null ? new List<int>() : new List<int>(pair));
            }

            return copy;
        }

        static List<MobItemTableEntry> CopyLoot(List<MobItemTableEntry>? source)
        {
            var copy = new List<MobItemTableEntry>();
            if (source == null)
                return copy;

            for (int i = 0; i < source.Count; i++)
            {
                MobItemTableEntry? entry = source[i];
                if (entry == null)
                    continue;

                copy.Add(
                    new MobItemTableEntry
                    {
                        Hash = entry.Hash,
                        Repeats = entry.Repeats,
                        Chance = entry.Chance,
                        ChanceOutOf = entry.ChanceOutOf,
                        FixedQuality = entry.FixedQuality,
                        QualityRadius = entry.QualityRadius,
                        WeightedPool = entry.WeightedPool,
                        RollTogether = entry.RollTogether,
                        UseExactTemplateAtQuality = entry.UseExactTemplateAtQuality,
                        LevelMod = entry.LevelMod,
                        DistinctItems = entry.DistinctItems
                    });
            }

            return copy;
        }

        static byte[] CopyBytes(byte[]? source)
        {
            if (source == null || source.Length == 0)
                return [];

            var copy = new byte[source.Length];
            Buffer.BlockCopy(source, 0, copy, 0, source.Length);
            return copy;
        }

        static MobCorpseFullUpdateTemplate? CopyCorpseFullUpdateTemplate(MobCorpseFullUpdateTemplate? source)
        {
            if (source == null || source.PacketTemplate.Length == 0)
                return null;

            return new MobCorpseFullUpdateTemplate
            {
                PacketTemplate = CopyBytes(source.PacketTemplate),
                MessageId = source.MessageId,
                MessageIdOffset = source.MessageIdOffset,
                PacketLengthOffset = source.PacketLengthOffset,
                SenderInstanceOffset = source.SenderInstanceOffset,
                ReceiverInstanceOffset = source.ReceiverInstanceOffset,
                CorpseInstanceOffset = source.CorpseInstanceOffset,
                PositionXOffset = source.PositionXOffset,
                PositionYOffset = source.PositionYOffset,
                PositionZOffset = source.PositionZOffset,
                PlayfieldIdOffset = source.PlayfieldIdOffset,
                DeadNpcInstanceOffset = source.DeadNpcInstanceOffset,
                CatMeshOffset = source.CatMeshOffset,
                CashOffset = source.CashOffset,
                MonsterDataOffset = source.MonsterDataOffset,
                TailDeadNpcInstanceOffset = source.TailDeadNpcInstanceOffset
            };
        }

        sealed class NpcHashDto
        {
            public string[]? Children { get; set; }

            public NpcLevelBand[]? Templates { get; set; }

            public Dictionary<int, Dictionary<int, int>>? ExactLevelStats { get; set; }

            public Dictionary<int, NpcLevelAppearance>? ExactLevels { get; set; }

            public NpcIdentity? IdentityOnly { get; set; }

            public bool SpawnAll { get; set; }
        }
    }

    public enum NpcEvidenceCompleteness { Unknown, Partial, Complete }

    /// <summary>Independent coverage for an established NPC identity awaiting a spawn profile.</summary>
    public sealed record NpcIdentity(
        string Name,
        int? MonsterData,
        string Provenance,
        NpcEvidenceCompleteness Appearance = NpcEvidenceCompleteness.Unknown,
        NpcEvidenceCompleteness Stats = NpcEvidenceCompleteness.Unknown,
        NpcEvidenceCompleteness Behavior = NpcEvidenceCompleteness.Unknown,
        NpcEvidenceCompleteness Loot = NpcEvidenceCompleteness.Unknown,
        ImmutableArray<int> ObservedMonsterData = default)
    {
        internal bool HasValidMonsterData()
        {
            if (ObservedMonsterData.IsDefault)
                return MonsterData is int id && IsValidId(id);

            return MonsterData == null && ObservedMonsterData.Length >= 2
                && ObservedMonsterData.All(IsValidId) && ObservedMonsterData.Distinct().Count() == ObservedMonsterData.Length;
        }

        static bool IsValidId(int id) => id > 0 && !Entities.StatCollection.IsUnset(id);
    }

    public sealed class NpcLevelBand
    {
        public string Name { get; set; } = string.Empty;

        public Dictionary<int, int> Stats { get; set; } = new();

        public Dictionary<int, Dictionary<int, int>>? IncarnatorStatOverrides { get; set; }

        public int? CharacterFlags { get; set; }

        public int Level { get; set; }

        public int TemplateId { get; set; }

        public bool HasHeadMesh { get; set; }


        public int KnuBotId { get; set; }

        public List<List<int>> Equipment { get; set; } = new();

        public FixedShopDefinition? FixedShop { get; set; }

        public Dictionary<int, int>? Textures { get; set; }

        public List<Mesh>? Meshes { get; set; }

        /// <summary>Material texture overrides sent on the spawn packet (SCFU extended textures).</summary>
        public List<TextureOverride> TextureOverrides { get; set; } = new();

        public MobCorpseFullUpdateTemplate? CorpseFullUpdateTemplate { get; set; }

        [JsonPropertyName("LootTable")]
        public List<MobItemTableEntry> LootTable { get; set; } = new();
    }

    // ExactLevels is presentation only. ExactLevelStats owns stats and the band owns loot.
    internal sealed class NpcLevelAppearance
    {
        // Omitted collections inherit the nearest band. An explicit list replaces it at this level only.
        public Dictionary<int, int>? Textures { get; set; }
        public List<TextureOverride>? TextureOverrides { get; set; }
        public bool FullUpdateUnknownFlag2 { get; set; }
        public SimpleCharFullUpdateFlags? AppearanceFlags { get; set; }
        public int? PublishedCharacterFlags { get; set; }
        public bool UseOwnerExpansions { get; set; }
        public List<Mesh>? Meshes { get; set; }
        public NpcHandPublication? RightHand { get; set; }
        public byte? RightHandLayer { get; set; }
        public NpcHandPublication? LeftHand { get; set; }
        public byte? LeftHandLayer { get; set; }
        public List<string>? PublishedWeaponTags { get; set; }
    }

    public sealed class NpcLeaf
    {
        public NpcLeaf(string hash, NpcLevelBand[] bands)
        {
            ArgumentException.ThrowIfNullOrEmpty(hash);
            ArgumentNullException.ThrowIfNull(bands);
            if (bands.Length == 0)
                throw new ArgumentException("A leaf requires at least one template band.", nameof(bands));

            Hash = hash;
            Bands = bands;
        }

        public string Hash { get; }

        public NpcLevelBand[] Bands { get; }

        internal ImmutableDictionary<int, ImmutableDictionary<int, int>> ExactLevelStats { get; set; }
            = ImmutableDictionary<int, ImmutableDictionary<int, int>>.Empty;

        internal ImmutableDictionary<int, NpcLevelAppearance> ExactLevels { get; set; }
            = ImmutableDictionary<int, NpcLevelAppearance>.Empty;

        public int MinLevel => Bands[0].Level;

        public int MaxLevel => Bands[^1].Level;
    }
}
