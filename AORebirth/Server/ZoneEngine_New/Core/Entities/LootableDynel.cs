namespace ZoneEngine_New.Core.Entities
{
    using System;
    using System.Collections.Generic;

    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Mobs;
    using ZoneEngine_New.Core.Playfield;

    /// <summary>
    /// Dynel with a loot container that players can open (corpses, chests).
    /// </summary>
    public abstract class LootableDynel : Dynel, IUsableDynel
    {
        public const float OpenRange = 5f;

        static readonly TimeSpan EmptyDespawnDelay = TimeSpan.FromSeconds(1);

        const int CloseActionIdentity = 0x66;

        int _inventoryHandle;
        bool _wasOpened;
        DateTime? _emptyDespawnAtUtc;
        // Everyone given a client handle for this loot, so despawn can hand the handles back to their pools.
        readonly HashSet<Identity> _handleHolders = new();

        protected LootableDynel(Identity identity, IdentityType lootContainerType, int lootCapacity, int? storageInstanceId = null)
            : base(identity)
        {
            if (lootCapacity < 1)
                throw new ArgumentOutOfRangeException(nameof(lootCapacity));

            Loot = new Container(lootContainerType, offset: 0, capacity: lootCapacity, instanceId: storageInstanceId ?? identity.Instance)
            {
                Flags = ContainerFlags.CanRemove
            };
        }

        /// <summary>Loot slots populated by <see cref="ResolveLoot"/>.</summary>
        public Container Loot { get; }

        public Identity OpenerIdentity { get; private set; } = Identity.None;

        public bool IsOpen => OpenerIdentity != Identity.None;

        /// <summary>True after the first successful open (survives close toggle).</summary>
        public bool WasOpened => _wasOpened;

        public int InventoryHandle => _inventoryHandle;

        /// <summary>
        /// Opened at least once, loot empty, and the 1s empty-despawn delay has elapsed.
        /// </summary>
        public bool ShouldDespawnEmpty
            => _wasOpened
                && Loot.Content.Count == 0
                && _emptyDespawnAtUtc.HasValue
                && DateTime.UtcNow >= _emptyDespawnAtUtc.Value;

        protected int LootLevel { get; set; } = 1;

        protected List<MobItemTableEntry>? ItemTable { get; set; }

        /// <summary>Items the owner already carried (SpawnItem on an NPC); placed ahead of the item table roll.</summary>
        protected IReadOnlyList<Item>? CarriedItems { get; set; }

        /// <summary>The owner's equipment, whose OnWear SpawnItem functions drop (<see cref="EquipmentLoot"/>).</summary>
        protected IReadOnlyList<Item>? LootEquipment { get; set; }

        protected bool ShareScalingEquipmentQuality { get; set; }

        internal readonly record struct RolledLoot(int LowId, int HighId, int Quality, Item? Carried = null);

        /// <summary>
        /// Resolves carried items, equipment and the authored item table into the loot container. Explicit distinct
        /// allocations reserve space before other rolls. Each rolled item gets a unique in-memory
        /// <see cref="Item.InstanceId"/> (no DB write). Persistence happens on loot via MarkDirty / flush.
        /// </summary>
        public void ResolveLoot(HashItemMinter minter, int qualityVariancePercent, Func<int, int, int, Item>? buildUnpersisted = null)
            => ResolveLoot(minter, qualityVariancePercent, buildUnpersisted, Random.Shared);

        internal void ResolveLoot(HashItemMinter minter, int qualityVariancePercent,
            Func<int, int, int, Item>? buildUnpersisted, Random random)
        {
            ArgumentNullException.ThrowIfNull(minter);
            var loot = new List<RolledLoot>(Loot.Capacity);
            RollLoot(ItemTable, CarriedItems, LootEquipment, ShareScalingEquipmentQuality, LootLevel,
                minter, Loot.Capacity, qualityVariancePercent, loot, random);
            for (int i = 0; i < loot.Count; i++)
            {
                RolledLoot drop = loot[i];
                Item item = drop.Carried ?? (buildUnpersisted?.Invoke(drop.LowId, drop.HighId, drop.Quality)
                    ?? minter.CreateWithNewInstance(drop.LowId, drop.HighId, drop.Quality, ItemSource.Loot));
                if (!Loot.Add(i, item))
                    return;
            }
        }

        internal static void RollLoot(List<MobItemTableEntry>? table, IReadOnlyList<Item>? carried,
            IEnumerable<Item>? equipment, bool shareEquipmentQuality, int level, HashItemMinter minter,
            int capacity, int qualityVariancePercent, List<RolledLoot> loot, Random random)
        {
            int limit = loot.Count + capacity;
            var rolled = new List<(int LowId, int HighId, int Quality)>();
            HashSet<int>? reserved = table?.Exists(row => row != null && !row.DistinctItems.IsDefault) == true ? new() : null;
            if (reserved != null)
            {
                // Opted-in tables take their configured allocation before carried and equipment drops.
                RollItemTable(table, level, minter, capacity, qualityVariancePercent, rolled, random, reserved);
                AppendRolls();
                rolled.Clear();
            }

            if (carried != null)
                foreach (Item item in carried)
                {
                    if (loot.Count >= limit)
                        break;
                    if (!IsReservedDrop(item.LowId, item.HighId, reserved))
                        loot.Add(new(item.LowId, item.HighId, item.Quality, item));
                }
            if (equipment != null)
                EquipmentLoot.Roll(equipment, minter, limit - loot.Count, qualityVariancePercent, rolled,
                    shareEquipmentQuality, random, reserved);
            if (reserved == null)
                RollItemTable(table, level, minter, limit - loot.Count - rolled.Count, qualityVariancePercent, rolled, random);
            AppendRolls();

            void AppendRolls()
            {
                foreach (var (lowId, highId, quality) in rolled)
                    loot.Add(new(lowId, highId, quality));
            }
        }

        internal static bool IsReservedDrop(int lowId, int highId, IReadOnlySet<int>? reserved)
            => lowId == highId && reserved?.Contains(lowId) == true;

        /// <summary>
        /// One corpse's loot roll: every item table row is tried Repeats times at its Chance, each hit rolls a quality
        /// within the row's own LevelMod percent of <paramref name="level"/> (or <paramref name="qualityVariancePercent"/>,
        /// Gameplay.json loot, when the row has none) and spawns its hash's items, until <paramref name="capacity"/> items.
        /// Appends template ids and quality to <paramref name="into"/>; builds no items (GM loot simulation uses it too).
        /// </summary>
        public static void RollItemTable(
            IReadOnlyList<MobItemTableEntry>? itemTable,
            int level,
            HashItemMinter minter,
            int capacity,
            int qualityVariancePercent,
            List<(int LowId, int HighId, int Quality)> into)
            => RollItemTable(itemTable, level, minter, capacity, qualityVariancePercent, into, Random.Shared);

        internal static void RollItemTable(
            IReadOnlyList<MobItemTableEntry>? itemTable,
            int level,
            HashItemMinter minter,
            int capacity,
            int qualityVariancePercent,
            List<(int LowId, int HighId, int Quality)> into,
            Random random,
            HashSet<int>? reserved = null)
        {
            ArgumentNullException.ThrowIfNull(minter);
            ArgumentNullException.ThrowIfNull(into);
            if (itemTable == null)
                return;

            int start = into.Count;
            int guaranteed = 0;
            foreach (MobItemTableEntry entry in itemTable)
                if (entry != null && !entry.DistinctItems.IsDefault)
                    guaranteed += entry.Repeats;
            if (guaranteed > capacity)
                throw new InvalidOperationException("The loot container cannot hold the required distinct drops.");

            if (guaranteed > 0)
            {
                reserved ??= new();
                foreach (MobItemTableEntry entry in itemTable)
                    if (entry != null && !entry.DistinctItems.IsDefault)
                        RollDistinctItems(entry, minter, into, random, reserved);
            }

            var spawned = new List<(int LowId, int HighId, int Quality)>();
            foreach (MobItemTableEntry entry in itemTable)
            {
                if (entry == null || !entry.DistinctItems.IsDefault || string.IsNullOrEmpty(entry.Hash) || entry.Repeats <= 0)
                    continue;

                if (entry.RollTogether && (entry.Repeats > capacity - (into.Count - start)
                    || entry.Chance <= 0 || entry.Chance < entry.ChanceOutOf && random.Next(entry.ChanceOutOf) >= entry.Chance))
                    continue;

                for (int repeat = 0; repeat < entry.Repeats; repeat++)
                {
                    if (into.Count - start >= capacity)
                        return;

                    if (!entry.RollTogether && (entry.Chance <= 0
                        || entry.Chance < entry.ChanceOutOf && random.Next(entry.ChanceOutOf) >= entry.Chance))
                        continue;

                    spawned.Clear();
                    (int minQuality, int maxQuality) = entry.FixedQuality is int fixedQuality
                        ? (fixedQuality, fixedQuality)
                        : entry.QualityRadius is int radius
                        ? (Math.Max(1, level - radius), Math.Max(1, level + radius))
                        : QualityWindow(level, entry.LevelMod > 0 ? entry.LevelMod : qualityVariancePercent);
                    int desired = random.Next(minQuality, maxQuality + 1);
                    if (entry.WeightedPool)
                    {
                        var members = minter.GetEquipmentLootMembers(entry.Hash);
                        if (members == null || !minter.TryRollEquipmentLoot(members, level, desired, random,
                                out int low, out int high, out int quality))
                            throw new InvalidOperationException($"Cannot resolve weighted loot {entry.Hash} at level {level}.");
                        spawned.Add((low, high, quality));
                    }
                    else
                    {
                        minter.RollSpawnIds(entry.Hash, minQuality, maxQuality, desired, spawned, random,
                            entry.UseExactTemplateAtQuality);
                    }
                    for (int i = 0; i < spawned.Count; i++)
                    {
                        if (into.Count - start >= capacity)
                            return;
                        var drop = spawned[i];
                        if (!IsReservedDrop(drop.LowId, drop.HighId, reserved))
                            into.Add(drop);
                    }
                }
            }
        }

        static void RollDistinctItems(MobItemTableEntry entry, HashItemMinter minter,
            List<(int LowId, int HighId, int Quality)> into, Random random, HashSet<int> reserved)
        {
            int remaining = entry.DistinctItems.Length;
            Span<DistinctLootItem> candidates = remaining <= 512
                ? stackalloc DistinctLootItem[remaining] : new DistinctLootItem[remaining];
            entry.DistinctItems.AsSpan().CopyTo(candidates);
            long totalWeight = 0;
            foreach (DistinctLootItem item in candidates)
                totalWeight += item.Weight;

            for (int draw = 0; draw < entry.Repeats; draw++)
            {
                long ticket = random.NextInt64(totalWeight);
                int index = 0;
                while (ticket >= candidates[index].Weight)
                    ticket -= candidates[index++].Weight;

                DistinctLootItem selected = candidates[index];
                candidates[index] = candidates[--remaining];
                totalWeight -= selected.Weight;
                if (!reserved.Add(selected.TemplateId))
                    throw new InvalidOperationException("Distinct loot pools have overlapping item identities.");
                into.Add((selected.TemplateId, selected.TemplateId, minter.FixedTemplateQuality(selected.TemplateId)));
            }
        }

        public virtual bool TryUse(Player player)
        {
            ArgumentNullException.ThrowIfNull(player);

            if (player.Session == null)
                return false;

            if (IsOpen)
            {
                if (OpenerIdentity == player.Identity)
                {
                    Close();
                    return true;
                }

                return false;
            }

            if (!CanOpenLoot(player))
                return false;

            // The handle comes from the opener's own pool, shared with their bags; another opener gets one from theirs.
            _inventoryHandle = player.Inventory.GetOrAllocateLootHandle(Identity);
            if (_inventoryHandle == 0)
                return false;
            if (!PrepareOpen(player))
            {
                player.Inventory.ReleaseLootHandle(Identity);
                _inventoryHandle = 0;
                return false;
            }
            _handleHolders.Add(player.Identity);

            OpenerIdentity = player.Identity;
            _wasOpened = true;
            OnOpened(player);
            player.Session.Send(Loot.BuildInventoryUpdateMessage(player.Identity, Identity, _inventoryHandle));
            NotifyLootChanged();
            return true;
        }

        /// <summary>Called when a player newly opens this lootable (not on close toggle).</summary>
        protected virtual void OnOpened(Player player)
        {
        }

        protected virtual bool CanOpenLoot(Player player)
            => true;

        protected virtual bool PrepareOpen(Player player)
            => true;

        /// <summary>
        /// Call after loot contents change (item taken/deleted). Schedules despawn 1s after empty
        /// once the lootable has been opened.
        /// </summary>
        public void NotifyLootChanged()
        {
            if (!_wasOpened)
                return;

            if (Loot.Content.Count > 0)
            {
                _emptyDespawnAtUtc = null;
                return;
            }

            _emptyDespawnAtUtc = DateTime.UtcNow.Add(EmptyDespawnDelay);
        }

        /// <summary>
        /// Hands every client handle for this loot back to its holder's pool. Called on despawn, while the playfield is
        /// still attached. A holder who already left the playfield had their pool reset on the way out.
        /// </summary>
        public void ReleaseClientHandles()
        {
            if (_handleHolders.Count == 0)
                return;

            DynelRegistry? registry = Playfield?.GetService<DynelRegistry>();
            if (registry != null)
            {
                foreach (Identity holder in _handleHolders)
                {
                    if (registry.TryGet(holder, out Dynel? dynel) && dynel is Player player)
                        player.Inventory.ReleaseLootHandle(Identity);
                }
            }

            _handleHolders.Clear();
            _inventoryHandle = 0;
        }

        public void Close()
        {
            if (!IsOpen)
                return;

            Identity opener = OpenerIdentity;
            OpenerIdentity = Identity.None;

            if (Playfield == null)
                return;

            if (!Playfield.GetRequiredService<DynelRegistry>().TryGet(opener, out Dynel? dynel)
                || dynel is not Player player
                || player.Session == null)
            {
                return;
            }

            player.Session.Send(
                new ActionMessage
                {
                    Identity = Identity,
                    Unknown = 1,
                    ActionCode = 1,
                    ActionIdentity = CloseActionIdentity,
                    Target = opener
                });
        }

        public override void Tick(double deltaTime)
        {
            base.Tick(deltaTime);

            if (!IsOpen || Playfield == null)
                return;

            // Closes past the client's use range: 5 m between the bodies (edge distance, Gamecode.dll 0x10059fc7).
            if (!Playfield.GetRequiredService<DynelRegistry>().TryGet(OpenerIdentity, out Dynel? dynel)
                || dynel is not Player opener
                || GetEdgeDistanceTo(opener) > OpenRange)
            {
                Close();
            }
        }


        /// <summary>The QL window a drop centred on <paramref name="level"/> rolls in: ± <paramref name="percent"/>.</summary>
        internal static (int Min, int Max) QualityWindow(int level, int percent)
        {
            int mod = Math.Max(0, percent);
            int min = Math.Max(1, level * (100 - mod) / 100);
            int max = Math.Max(min, level * (100 + mod) / 100);
            return (min, max);
        }
    }
}
