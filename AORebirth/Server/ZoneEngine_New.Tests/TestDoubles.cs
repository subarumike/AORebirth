namespace ZoneEngine_New.Tests
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Threading;
    using System.IO;

    using AORebirth.Core.GameData;
    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages;

    using ZoneEngine_New.Core.Characters;
    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Logging;
    using ZoneEngine_New.Core.Mobs;
    using ZoneEngine_New.Core.Nanos;
    using ZoneEngine_New.Core.Network;
    using ZoneEngine_New.Core.Playfield;

    using Vector3 = AORebirth.Core.Vector.Vector3;

    /// <summary>
    /// Serves a fixed <see cref="HashItemCatalog"/> and vending machine table. Everything a hash roll
    /// does not touch throws, so a test that starts depending on playfield data fails loudly.
    /// </summary>
    internal sealed class StubGameData : IGameData
    {
        readonly HashItemCatalog _hashItems;
        readonly Dictionary<int, VendingMachineDefinition> _machines;
        readonly bool _allowMissingCatMesh;
        readonly Dictionary<string, int[]> _monsterWeapons;
        readonly Dictionary<string, MobTemplate>? _mobs;
        readonly string _rootPath;

        public StubGameData(
            HashItemCatalog hashItems,
            Dictionary<int, VendingMachineDefinition>? machines = null,
            bool allowMissingCatMesh = false,
            Dictionary<string, int[]>? monsterWeapons = null,
            string? rootPath = null,
            Dictionary<string, MobTemplate>? mobs = null)
        {
            _hashItems = hashItems;
            _machines = machines ?? new Dictionary<int, VendingMachineDefinition>();
            _allowMissingCatMesh = allowMissingCatMesh;
            _monsterWeapons = monsterWeapons ?? new Dictionary<string, int[]>(StringComparer.Ordinal);
            _mobs = mobs;
            _rootPath = rootPath ?? string.Empty;
            RootPath = _rootPath;
        }

        public string RootPath { get; init; } = string.Empty;

        public CollisionSphereData? DynelCollisionSphere { get; set; }
        public bool AllowMissingXpLevels { get; set; }
        public GoverningFormCatalog GoverningForms { get; init; } = GoverningFormCatalog.Empty;

        public bool TryGetDynelCollisionSphere(int templateId, out float radius, out float centerY)
        {
            radius = DynelCollisionSphere?.Radius ?? 0;
            centerY = DynelCollisionSphere?.CenterY ?? 0;
            return DynelCollisionSphere != null;
        }

        string DataRoot => string.IsNullOrEmpty(RootPath) ? GameDataPaths.ResolveRuntimeRoot() : RootPath;

        public int MobTemplateCount => 0;

        public int HashTemplateCount => _hashItems.CategoryCount;

        public int HashInstanceCount => _hashItems.InstanceCount;

        public IReadOnlyCollection<HashInstance> ItemFamilies => _hashItems.Instances;

        public int MonsterDataCount => 0;

        public int XpLevelCount => 0;

        public bool TryGetHashTemplate(string hash, out IReadOnlyList<string> childHashes)
            => _hashItems.TryGetCategory(hash, out childHashes);

        public bool TryGetHashInstance(string hash, out HashInstance instance)
            => _hashItems.TryGetInstance(hash, out instance);

        public bool TryGetAssignedItemHash(int lowId, int highId, out string hash)
            => _hashItems.TryGetAssignedHash(lowId, highId, out hash);

        public bool TryResolveHashInstance(string hash, out HashInstance instance)
            => _hashItems.TryResolveInstance(hash, out instance);

        public bool CanResolveItemHash(string hash)
            => _hashItems.CanResolveItem(hash);

        public void CollectHashSpawns(string hash, List<HashInstance> into)
            => _hashItems.CollectSpawns(hash, into);

        public void CollectMobSpawns(string hash, int? level, List<MobTemplate> into)
        {
            ArgumentNullException.ThrowIfNull(into);
            if (TryResolveMobTemplate(hash, level, out MobTemplate template))
                into.Add(template);
        }

        public void CollectHashLeafInstances(string hash, List<HashInstance> into)
            => _hashItems.CollectLeafInstances(hash, into);

        public IReadOnlyList<EquipmentLootMember>? GetEquipmentLootMembers(string hash)
            => _hashItems.GetEquipmentLootMembers(hash);

        public bool TryGetVendingMachine(int templateId, out VendingMachineDefinition definition)
            => _machines.TryGetValue(templateId, out definition!);

        public bool TryGetXpLevel(int level, out XpLevelEntry entry)
        {
            if (!AllowMissingXpLevels) throw new NotSupportedException();
            entry = null!;
            return false;
        }

        public bool CanResolveMobHash(string hash)
            => _mobs != null ? TryGetMobTemplate(hash, out _) : throw new NotSupportedException();

        public bool TryGetMobTemplate(string hash, out MobTemplate template)
        {
            if (_mobs != null)
                return _mobs.TryGetValue(hash, out template!);
            throw new NotSupportedException();
        }

        public bool TryResolveMobTemplate(string hash, int? level, out MobTemplate template)
            => TryGetMobTemplate(hash, out template);

        public MobTemplate RequireMobTemplate(string hash) => throw new NotSupportedException();

        public bool TryGetCatMesh(int monsterData, out int catMesh)
        {
            if (!_allowMissingCatMesh) throw new NotSupportedException();
            catMesh = 0;
            return false;
        }

        public bool TryGetPlayfieldCharacterAppearanceOverride(int playfieldId, out uint monsterData)
        {
            monsterData = 0;
            return false;
        }

        public bool TryGetMonsterWeapon(string hash, out int[] ids)
        {
            if (string.IsNullOrEmpty(hash) || !_monsterWeapons.TryGetValue(hash, out int[]? found))
            {
                ids = [];
                return false;
            }

            ids = found;
            return ids.Length > 0;
        }

        public PlayfieldNpcContentCatalog GetPlayfieldNpcs(int playfieldId)
            => PlayfieldNpcContentCatalog.Load(DataRoot, playfieldId);


        public IReadOnlyDictionary<int, PlayfieldMetaData>? AuthoredPlayfieldMetadata { get; init; }

        public PlayfieldMetaData? GetPlayfieldMetaData(int playfieldId)
            => AuthoredPlayfieldMetadata is { } metadata ? metadata.GetValueOrDefault(playfieldId) : throw new NotSupportedException();

        public PlayfieldSpawnsData GetPlayfieldSpawns(int playfieldId) => throw new NotSupportedException();

        public PlayfieldGeometryData GetPlayfieldGeometry(int playfieldId) => throw new NotSupportedException();

        public IReadOnlyList<int> GetExitProxyDoorInstances(int playfieldId) => throw new NotSupportedException();

        public IReadOnlyCollection<int>? ConfiguredExitProxyDoorInstances { get; init; }

        public IReadOnlyCollection<int>? GetConfiguredExitProxyDoorInstances(int playfieldId) => ConfiguredExitProxyDoorInstances;
    }

    /// <summary>Only templates added through <see cref="Add"/> resolve; everything else misses.</summary>
    internal sealed class StubCatalog : IItemTemplateCatalog
    {
        readonly Dictionary<int, ItemTemplate> _templates = new();

        public IReadOnlyCollection<ItemTemplate> Templates => _templates.Values;

        public StubCatalog Add(int id, int quality, int price = 0, int flags = 0, int multipleCount = 0)
        {
            var stats = new Dictionary<CharacterStat, int> { [CharacterStat.Value] = price };
            if (multipleCount > 0)
                stats[CharacterStat.MultipleCount] = multipleCount;

            _templates[id] = new ItemTemplate
            {
                Id = id,
                Quality = quality,
                Flags = flags,
                MultipleCount = multipleCount,
                Stats = stats
            };
            return this;
        }

        public bool TryGet(int aoid, out ItemTemplate template)
            => _templates.TryGetValue(aoid, out template!);

        public ItemTemplate Require(int aoid) => _templates[aoid];
    }

    internal sealed class StubLogger : IZoneLogger
    {
        internal Exception? LastError { get; private set; }

        public void Debug(string message)
        {
        }

        public void Info(string message)
        {
        }

        public void Warn(string message)
        {
        }

        public void Error(string message)
        {
        }

        public void Error(Exception exception, string message)
        {
            LastError = exception;
        }

        public IZoneLogger CreateForPlayfield(int playfieldId) => this;
    }

    internal static class TestWorld
    {
        // Uninitialized playfields bypass the constructor and its field initializers.
        internal static void InitializePlayfieldState(Playfield field)
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(Playfield).GetField("_lifecycleSync", fields)!.SetValue(field, new Lock());
            typeof(Playfield).GetField("_pendingStatRebases", fields)!.SetValue(field, new ConcurrentDictionary<Character, byte>());
            typeof(Playfield).GetField("<FightModes>k__BackingField", fields)!.SetValue(field, DistrictFightModes.None);
        }

        /// <summary>A hydrated, playfield-less player. Enough for inventory and trade-offer rules.</summary>
        public static Player CreatePlayer(int instance, string firstName = "Test")
        {
            var player = new Player(
                new Identity { Type = IdentityType.CanbeAffected, Instance = instance },
                new StubLogger(),
                new StubItemBuilder())
            {
                FirstName = firstName
            };

            player.Inventory.Apply(new CharacterHydrationResult(), instance, new StubItemBuilder());
            return player;
        }

        /// <summary>
        /// Builds an item without touching the catalog so tests can set flags and durability directly.
        /// </summary>
        public static Item CreateItem(
            int lowId = 1000,
            int highId = 1000,
            int quality = 1,
            ItemFlags flags = 0,
            int instanceId = 1,
            bool persisted = true,
            string name = "Item",
            CanFlags can = 0,
            int stackCount = 1,
            IEnumerable<ItemSpell>? onUse = null)
        {
            var spellList = new Dictionary<EventType, List<ItemSpell>>();
            if (onUse != null)
                spellList[EventType.OnUse] = new List<ItemSpell>(onUse);

            return new Item
            {
                InstanceId = instanceId,
                IsPersisted = persisted,
                LowId = lowId,
                HighId = highId,
                Quality = quality,
                StackCount = stackCount,
                Source = ItemSource.Command,
                Definition = new ItemTemplate
                {
                    Id = lowId,
                    Name = name,
                    Quality = quality,
                    Flags = (int)flags,
                    Stats = new Dictionary<CharacterStat, int> { [CharacterStat.Can] = unchecked((int)can) },
                    SpellList = spellList
                }
            };
        }

        /// <summary>Fills main inventory so the next placement has to fall through to overflow.</summary>
        public static void FillInventory(Player player)
        {
            int slot;
            int id = 5000;
            while ((slot = player.Inventory.Inventory.FindFreeSlot()) >= 0)
            {
                player.Inventory.Inventory.Add(slot, CreateItem(lowId: id, highId: id, instanceId: id));
                id++;
            }
        }
    }

    /// <summary>Builds nano definitions from the item attribute ids a real nano template uses.</summary>
    internal static class TestNanos
    {
        public static NanoSpell Create(
            int nanoId,
            int durationCentiseconds = 6000,
            int ncuCost = 10,
            int strain = 0,
            int stackingOrder = 0,
            int nanoPointCost = 0,
            int attackDelay = 0,
            int attackDelayCap = 0,
            int rechargeDelay = 0,
            int rechargeDelayCap = 0,
            CanFlags can = CanFlags.ApplyOnFriendly,
            NanoFlags flags = 0,
            bool canCancel = true,
            IEnumerable<ItemSpell>? modifiers = null,
            IEnumerable<ItemSpell>? terminate = null)
        {
            var stats = new Dictionary<CharacterStat, int>
            {
                [CharacterStat.TimeExist] = durationCentiseconds,
                [CharacterStat.Level] = ncuCost,
                [CharacterStat.MetaType] = strain,
                [CharacterStat.StackingOrder] = stackingOrder,
                [CharacterStat.NanoPoints] = nanoPointCost,
                [CharacterStat.AttackDelay] = attackDelay,
                [CharacterStat.AttackDelayCap] = attackDelayCap,
                [CharacterStat.RechargeDelay] = rechargeDelay,
                [CharacterStat.RechargeDelayCap] = rechargeDelayCap,
                [CharacterStat.Can] = unchecked((int)can)
            };

            var spellList = new Dictionary<EventType, List<ItemSpell>>();
            if (modifiers != null)
                spellList[EventType.OnUse] = new List<ItemSpell>(modifiers);
            if (terminate != null)
                spellList[EventType.OnTerminate] = new List<ItemSpell>(terminate);

            return NanoSpell.From(
                new ItemTemplate
                {
                    Id = nanoId,
                    Name = "Nano " + nanoId,
                    Quality = 1,
                    Flags = (int)flags,
                    Stats = stats,
                    SpellList = spellList,
                    CanCancel = canCancel
                });
        }

        /// <summary>A Modify function, the same shape worn equipment uses for stat bonuses.</summary>
        public static ItemSpell Modify(CharacterStat stat, int delta)
            => new()
            {
                FunctionType = (int)FunctionType.Modify,
                Arguments = new List<object> { (int)stat, delta },
                Requirements = new List<ItemRequirement>()
            };

        /// <summary>A SetFlag function: OR bit <paramref name="bitIndex"/> into <paramref name="stat"/>.</summary>
        public static ItemSpell SetFlag(CharacterStat stat, int bitIndex)
            => new()
            {
                FunctionType = (int)FunctionType.SetFlag,
                Arguments = new List<object> { (int)stat, bitIndex },
                Requirements = new List<ItemRequirement>()
            };

        /// <summary>Catalog SpawnMonster2: hash, level, lifetime centiseconds.</summary>
        public static ItemSpell SpawnMonster2(string hash, int level, int lifetimeCentiseconds = 3600)
            => new()
            {
                FunctionType = (int)FunctionType.SpawnMonster2,
                Target = (int)ItemTarget.Wearer,
                Arguments = new List<object> { hash, level, lifetimeCentiseconds },
                Requirements = new List<ItemRequirement>()
            };
    }

    internal sealed class StubItemBuilder : IItemBuilder
    {
        int _nextInstanceId = 90000;
        readonly Dictionary<int, ItemTemplate> _templates = new();

        public StubItemBuilder Add(ItemTemplate template)
        {
            ArgumentNullException.ThrowIfNull(template);
            _templates[template.Id] = template;
            return this;
        }

        public Item Create(
            int lowId,
            int highId,
            int quality,
            ItemSource source,
            int stackCount = 1,
            int instanceId = 0,
            Identity? identity = null,
            byte[]? statsBlob = null)
            => new()
            {
                LowId = lowId,
                HighId = highId,
                Quality = quality,
                Source = source,
                StackCount = stackCount,
                InstanceId = instanceId,
                Identity = identity ?? Identity.None,
                Definition = CreateTemplate(lowId, highId, quality)
            };

        public Item CreateWithNewInstance(
            int lowId,
            int highId,
            int quality,
            ItemSource source,
            int stackCount = 1)
        {
            Item item = Create(lowId, highId, quality, source, stackCount);
            item.AssignInstanceId(++_nextInstanceId);
            return item;
        }

        public ItemTemplate CreateTemplate(int lowId, int highId, int quality)
            => _templates.TryGetValue(lowId, out ItemTemplate? template)
                ? template
                : new()
                {
                    Id = lowId,
                    Quality = quality
                };

        public bool TryFromInstanceRecord(ItemInstanceRecord row, out Item item)
        {
            item = Create(row.LowId, row.HighId, row.Quality, row.Source, row.StackCount, row.InstanceId,
                new Identity { Type = (IdentityType)row.ItemType, Instance = row.InstanceId });
            item.IsPersisted = true;
            return true;
        }
    }

    /// <summary>Every call throws: item use paths must not reach the database.</summary>
    internal sealed class StubInventoryRepository : IInventoryRepository
    {
        public IReadOnlyList<ItemInstanceRecord> GetCarriedItems(int characterId)
            => throw new NotSupportedException();

        public IReadOnlyList<ItemInstanceRecord> GetBankItems(int characterId)
            => throw new NotSupportedException();

        public IReadOnlyList<ItemInstanceRecord> GetContainerItems(int containerInstanceId)
            => throw new NotSupportedException();

        public int LeaseInstanceIdBlock(int count) => throw new NotSupportedException();

        public ItemInstanceRecord Insert(ItemInstanceRecord item) => throw new NotSupportedException();

        public void UpdateLocation(int instanceId, int containerType, int containerInstance, int containerPlacement)
            => throw new NotSupportedException();

        public void UpdateLocations(IReadOnlyList<ItemLocationUpdate> locations)
            => throw new NotSupportedException();

        public void PersistNewAndUpdateLocations(
            IReadOnlyList<ItemInstanceRecord> inserts,
            IReadOnlyList<ItemLocationUpdate> updates)
            => throw new NotSupportedException();
    }

    internal sealed class StubInstanceIdAllocator : IItemInstanceIdAllocator
    {
        int _next = 500000;

        public int Allocate() => ++_next;
    }

    internal sealed class RecordingZoneSession : IZoneSession
    {
        public SessionState State { get; set; } = SessionState.Connected;

        public Player? Player { get; private set; }

        public bool IsClosed { get; private set; }

        public List<MessageBody> Sent { get; } = new();

        public void BindPlayer(Player player) => Player = player;

        public void UnbindPlayer() => Player = null;

        public bool TransferToPlayfield(Playfield destination, Vector3 landing)
            => throw new NotSupportedException();

        public Vector3? SamePlayfieldRespawn { get; private set; }

        public void SendSamePlayfieldRespawnTeleport(Vector3 landing) => SamePlayfieldRespawn = landing;

        public void SendIntrazoneTeleport(Vector3 landing, AORebirth.Core.Vector.Quaternion heading, int destinationKey)
            => Send(ZoneSession.BuildIntrazoneTeleport(
                Player ?? throw new InvalidOperationException("Test session has no bound player."),
                landing, heading, destinationKey));

        public void Send(byte[] packet)
        {
        }

        public void Send(Message message)
        {
            if (message?.Body != null)
                Sent.Add(message.Body);
        }

        public void Send(MessageBody body)
        {
            if (body != null)
                Sent.Add(body);
        }

        public void Send(MessageBody body, int sender, int receiver) => Send(body);

        public void SendInitiateCompression()
        {
        }

        public void Close() => IsClosed = true;
    }
}


