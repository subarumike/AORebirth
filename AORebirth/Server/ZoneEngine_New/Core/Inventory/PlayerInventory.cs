namespace ZoneEngine_New.Core.Inventory
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Characters;
    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Helpers;

    public sealed class PlayerInventory
    {
        public const int BackpackCapacity = 21;

        // The client allocates 102 positions. Two more positions were previously
        // writable by this server. Keep those rows for ownership and recovery only.
        public const int BankCapacity = 102;
        const int PreviousBankCapacity = 104;

        /// <summary>Matches the legacy OverflowInventoryPage geometry (64 slots starting at 0).</summary>
        public const int OverflowCapacity = 0x40;

        private readonly Dictionary<int, Container> _backpackPages = new();
        private readonly Dictionary<int, Identity> _handleToContainer = new();
        // Loot (corpses, chests) this player was given a handle for. Bags and loot share one handle pool per player,
        // as on live: a bag opened on handle 0x69 makes the next corpse looted 0x6A.
        private readonly Dictionary<int, Identity> _handleToLoot = new();
        private int _nextClientHandle = 1;
        private readonly Dictionary<int, DirtyEntry> _dirty = new();
        private readonly object _dirtyGate = new();

        /// <summary>Pending durable write for an item keyed by unique InstanceId.</summary>
        internal readonly struct DirtyEntry
        {
            public DirtyEntry(Item item, int containerType, int containerInstance, int containerPlacement)
            {
                Item = item;
                ContainerType = containerType;
                ContainerInstance = containerInstance;
                ContainerPlacement = containerPlacement;
            }

            public Item Item { get; }

            public int InstanceId => Item.InstanceId;

            public int ContainerType { get; }

            public int ContainerInstance { get; }

            public int ContainerPlacement { get; }
        }

        public Container Inventory { get; private set; } = null!;

        public Container Equipment { get; private set; } = null!;

        public Container Armor { get; private set; } = null!;

        public Container Implant { get; private set; } = null!;

        public Container Social { get; private set; } = null!;

        public Container Bank { get; private set; } = null!;

        /// <summary>
        /// Landing page for anything given or returned that does not fit in <see cref="Inventory"/>. Saved with the
        /// character like any page (rows under OverflowWindow, placement = slot) and loaded back at login. The player
        /// can only delete an item here or move it into <see cref="Inventory"/>. It keeps the Gameplay.json
        /// inventory.overflowCapacity newest items (<see cref="TrimOverflow"/>). Slots fill first-free, as the
        /// client's overflow window does, so both number its items the same.
        /// </summary>
        public Container Overflow { get; private set; } = null!;

        // When each item entered overflow, so the oldest is the one a full window gives up.
        private readonly Dictionary<Item, long> _overflowArrival = new(ReferenceEqualityComparer.Instance);
        private long _overflowSequence;
        private DateTime? _nextTemporaryExpiryUtc;

        public bool IsHydrated =>
            Inventory != null
            && Equipment != null
            && Armor != null
            && Implant != null
            && Social != null
            && Bank != null
            && Overflow != null;

        public void Apply(CharacterHydrationResult hydration, int characterId, IItemBuilder items,
            Action<ItemInstanceRecord, Item>? onArmorLoaded = null)
        {
            ArgumentNullException.ThrowIfNull(hydration);
            ArgumentNullException.ThrowIfNull(items);

            CreatePages(characterId);
            _backpackPages.Clear();
            _handleToContainer.Clear();
            _handleToLoot.Clear();
            _nextClientHandle = 1;
            lock (_dirtyGate)
                _dirty.Clear();
            _overflowArrival.Clear();
            _overflowSequence = 0;
            _nextTemporaryExpiryUtc = null;

            var overflow = new List<(Item Item, int Placement)>();
            foreach (ItemInstanceRecord row in hydration.Items)
            {
                if (!items.TryFromInstanceRecord(row, out Item item))
                    continue;

                if (item.InventoryExpiryUtc is DateTime expires)
                {
                    if (expires <= DateTime.UtcNow)
                    {
                        MarkOrphaned(item, new Identity { Type = IdentityType.None, Instance = characterId });
                        continue;
                    }
                    TrackExpiry(expires);
                }

                if ((IdentityType)row.ContainerType == IdentityType.OverflowWindow)
                {
                    overflow.Add((item, row.ContainerPlacement));
                    continue;
                }

                // ContainerType = page IdentityType; ContainerInstance = characterId
                // Bank is intentionally not loaded at login — OpenBank hydrates it.
                switch ((IdentityType)row.ContainerType)
                {
                    case IdentityType.Inventory:
                        Inventory.Add(row.ContainerPlacement, item);
                        break;
                    case IdentityType.WeaponPage:
                        Equipment.Add(row.ContainerPlacement, item);
                        break;
                    case IdentityType.ArmorPage:
                        if (Armor.Add(row.ContainerPlacement, item))
                        {
                            onArmorLoaded?.Invoke(row, item);
                        }
                        break;
                    case IdentityType.ImplantPage:
                        Implant.Add(row.ContainerPlacement, item);
                        break;
                    case IdentityType.SocialPage:
                        Social.Add(row.ContainerPlacement, item);
                        break;
                }
            }

            // Overflow loads packed from slot 0 in its saved order, the order the client lists it in when it is sent
            // again (OverflowGrants.Resend): saved slots first, then rows parked by a trade that never finished
            // (placement = instance id). Earlier slots count as older. A row whose slot changed is rewritten.
            int next = Overflow.Offset;
            foreach ((Item item, int placement) in overflow
                .OrderBy(entry => entry.Placement < Overflow.Offset + Overflow.Capacity ? 0 : 1)
                .ThenBy(entry => entry.Placement))
            {
                if (next >= Overflow.Offset + Overflow.Capacity || !Overflow.Add(next, item))
                    continue;

                NoteOverflowArrival(item);
                if (placement != next)
                    MarkDirty(item, Overflow, next);
                next++;
            }
        }

        public bool TryGetItem(IdentityType pageType, int placement, out Item item)
        {
            item = null!;
            Container? page = pageType switch
            {
                IdentityType.Inventory => Inventory,
                IdentityType.WeaponPage => Equipment,
                IdentityType.ArmorPage => Armor,
                IdentityType.ImplantPage => Implant,
                IdentityType.SocialPage => Social,
                IdentityType.OverflowWindow => Overflow,
                IdentityType.BankByRef => Bank.IsHydrated && (uint)placement < BankCapacity ? Bank : null,
                _ => null
            };

            if (page == null)
                return false;

            return page.Content.TryGetValue(placement, out item!);
        }

        /// <summary>
        /// Item Use slot: a carried or wear page slot, or a slot in a bag the player carries (Backpack identity,
        /// instance = bag handle << 16 | slot). The bag must be hydrated, removable from and not locked
        /// (mid-move/trade); bags in the bank or on the ground are not usable.
        /// </summary>
        public bool TryGetUseItem(Identity slot, out Item item)
        {
            // Overflow items can only be deleted or moved into the inventory, never used where they are.
            if (slot.Type == IdentityType.OverflowWindow)
            {
                item = null!;
                return false;
            }

            // Bank items can only be moved, split, joined or deleted; nothing is used from or on the bank.
            if (slot.Type == IdentityType.BankByRef)
            {
                item = null!;
                return false;
            }

            if (slot.Type != IdentityType.Backpack)
                return TryGetItem(slot.Type, slot.Instance, out item) && !item.IsExpiredInInventory(DateTime.UtcNow);

            return TryGetCarriedBackpackItem(slot, out _, out _, out item);
        }

        /// <summary>The page, placement and item a carried bag's packed Backpack slot names.</summary>
        public bool TryGetCarriedBackpackItem(Identity slot, out Container page, out int placement, out Item item)
        {
            item = null!;
            placement = (int)((uint)slot.Instance & 0xffff);
            int handle = (int)(((uint)slot.Instance >> 16) & 0xffff);
            if (slot.Type != IdentityType.Backpack || !IsHydrated || handle == 0
                || !TryGetOwnedBackpackPageByHandle(handle, out page))
            {
                page = null!;
                return false;
            }

            return page.IsHydrated && page.LinkedItem is { Locked: false }
                && (page.Flags & ContainerFlags.CanRemove) != 0
                && placement >= page.Offset && placement < page.Offset + page.Capacity
                && page.Content.TryGetValue(placement, out item!);
        }

        /// <summary>
        /// Resolves a carried/wear page from placement range. Ignores client IdentityType.
        /// </summary>
        public bool TryResolvePageByPlacement(int placement, out Container page, out bool isWearPage)
        {
            page = null!;
            isWearPage = false;

            if (!IsHydrated)
                return false;

            if (placement >= Equipment.Offset && placement < Equipment.Offset + Equipment.Capacity)
            {
                page = Equipment;
                isWearPage = true;
                return true;
            }

            if (placement >= Armor.Offset && placement < Armor.Offset + Armor.Capacity)
            {
                page = Armor;
                isWearPage = true;
                return true;
            }

            if (placement >= Implant.Offset && placement < Implant.Offset + Implant.Capacity)
            {
                page = Implant;
                isWearPage = true;
                return true;
            }

            if (placement >= Social.Offset && placement < Social.Offset + Social.Capacity)
            {
                page = Social;
                isWearPage = true;
                return true;
            }

            if (placement >= Inventory.Offset && placement < Inventory.Offset + Inventory.Capacity)
            {
                page = Inventory;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Single funnel for handing an item to a player: main inventory first, overflow when it is full.
        /// Returns false when the item cannot be placed anywhere, which callers must treat as
        /// "the grant did not happen" — no packet, no state change.
        /// </summary>
        /// <summary>
        /// Gives <paramref name="item"/> a place: the first free <see cref="Inventory"/> slot, else the first free
        /// <see cref="Overflow"/> slot. The caller marks it dirty, tells the client (an overflow grant for overflow) and
        /// then trims overflow to its capacity (<see cref="OverflowGrants.Trim"/>).
        /// </summary>
        public bool TryPlace(Item item, out Container page, out int slot)
        {
            ArgumentNullException.ThrowIfNull(item);

            page = null!;
            slot = -1;
            if (!IsHydrated)
                return false;

            slot = Inventory.FindFreeSlot();
            if (slot >= 0)
            {
                page = Inventory;
                return Inventory.Add(slot, item);
            }

            return TryAddToOverflow(item, out page, out slot);
        }

        internal bool TryPlaceTemporary(Item item, DateTime expiresAtUtc)
        {
            if (!IsHydrated || item.IsPersisted || item.InventoryExpiryUtc.HasValue)
                return false;

            int slot = Inventory.FindFreeSlot();
            if (slot < 0 || !Inventory.Add(slot, item))
                return false;

            item.InventoryExpiryUtc = expiresAtUtc;
            TrackExpiry(expiresAtUtc);
            if (item.IsTimedArmor)
                MarkDirty(item, Inventory, slot);
            return true;
        }

        void TrackExpiry(DateTime expiresAtUtc)
        {
            if (!_nextTemporaryExpiryUtc.HasValue || expiresAtUtc < _nextTemporaryExpiryUtc.Value)
                _nextTemporaryExpiryUtc = expiresAtUtc;
        }

        internal void ExpireTemporaryItems(Player player, DateTime nowUtc)
        {
            if (_nextTemporaryExpiryUtc is not DateTime next || next > nowUtc)
                return;

            _nextTemporaryExpiryUtc = null;
            ExpirePage(player, Inventory, nowUtc);
            ExpirePage(player, Armor, nowUtc);
        }

        void ExpirePage(Player player, Container page, DateTime nowUtc)
        {
            foreach ((int slot, Item item) in page.Content.ToArray())
            {
                if (item.InventoryExpiryUtc is not DateTime deadline)
                    continue;
                if (deadline <= nowUtc && item.TakeFromStack(player, page, slot, item.StackCount))
                {
                    player.InvalidateOwnedItemCache();
                    if (ReferenceEquals(page, Armor))
                        InventoryMoveService.OnArmorExpired(player, item, slot);
                    Item.SendDeleteItem(player, page.Identity.Type, slot);
                    continue;
                }
                TrackExpiry(deadline);
            }
        }

        /// <summary>Puts <paramref name="item"/> in the first free overflow slot, as the newest overflow item.</summary>
        public bool TryAddToOverflow(Item item, out Container page, out int slot)
        {
            ArgumentNullException.ThrowIfNull(item);
            page = Overflow;
            slot = Overflow.FindFreeSlot();
            if (slot < 0 || !Overflow.Add(slot, item))
                return false;

            NoteOverflowArrival(item);
            return true;
        }

        /// <summary>The first <paramref name="count"/> free overflow slots, in the order the client fills them.</summary>
        public int[] FreeOverflowSlots(int count)
            => Enumerable.Range(Overflow.Offset, Overflow.Capacity).Where(slot => !Overflow.Content.ContainsKey(slot)).Take(count).ToArray();

        /// <summary>Records <paramref name="item"/> as the newest overflow item (it was just put there).</summary>
        public void NoteOverflowArrival(Item item)
        {
            ArgumentNullException.ThrowIfNull(item);
            _overflowArrival[item] = ++_overflowSequence;
        }

        /// <summary>
        /// Removes the oldest overflow items until at most <paramref name="capacity"/> remain, retiring their rows, and
        /// returns each with the slot it left (the caller tells the client). An item with no recorded arrival counts as
        /// oldest.
        /// </summary>
        public List<(Item Item, int Slot)> TrimOverflow(int capacity, Identity graveyard)
        {
            var removed = new List<(Item, int)>();
            if (!IsHydrated)
                return removed;

            foreach (Item gone in _overflowArrival.Keys.Where(item => !Overflow.Content.ContainsValue(item)).ToArray())
                _overflowArrival.Remove(gone);

            while (Overflow.Content.Count > Math.Max(0, capacity))
            {
                KeyValuePair<int, Item> oldest = Overflow.Content
                    .OrderBy(entry => _overflowArrival.GetValueOrDefault(entry.Value, 0))
                    .ThenBy(entry => entry.Key)
                    .First();
                Overflow.Content.Remove(oldest.Key);
                _overflowArrival.Remove(oldest.Value);
                Discard(oldest.Value, graveyard);
                removed.Add((oldest.Value, oldest.Key));
            }

            return removed;
        }

        /// <summary>
        /// Moves overflow items down to slots 0..n-1, keeping their order, and rewrites the rows that moved: the numbering
        /// a client gets when the window is sent to it item by item.
        /// </summary>
        public void PackOverflow()
        {
            if (!IsHydrated)
                return;

            KeyValuePair<int, Item>[] held = [.. Overflow.EnumerateSlots()];
            int next = Overflow.Offset;
            foreach ((int slot, Item item) in held)
            {
                if (slot != next)
                {
                    Overflow.Content.Remove(slot);
                    Overflow.Content[next] = item;
                    MarkDirty(item, Overflow, next);
                }

                next++;
            }
        }

        /// <summary>
        /// An item leaves its slot for a trade table. Its row moves off that slot to a parking place under overflow
        /// (placement = instance id, which no slot uses), so the player can fill the slot while the item is offered. A
        /// trade that commits re-homes the row; one that is declined puts the item back (<see cref="TryPlace"/>); a crash
        /// in between finds it in overflow at the next login.
        /// </summary>
        public void ParkOffered(Item item, int characterId)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (item.InstanceId <= 0 || !item.IsPersisted)
                return;

            var entry = new DirtyEntry(item, (int)IdentityType.OverflowWindow, characterId, item.InstanceId);
            lock (_dirtyGate)
                _dirty[item.InstanceId] = entry;
        }

        /// <summary>
        /// True when <paramref name="count"/> more items have somewhere to go: empty inventory slots, then empty overflow
        /// slots (overflow keeps only its newest items afterwards, <see cref="TrimOverflow"/>).
        /// </summary>
        public bool HasRoomFor(int count)
        {
            if (count <= 0)
                return true;

            if (!IsHydrated)
                return false;

            int needed = count - (Overflow.Capacity - Overflow.Content.Count);
            return needed <= 0 || HasFreeInventorySlots(needed);
        }

        /// <summary>True when main inventory has at least <paramref name="count"/> empty slots.</summary>
        public bool HasFreeInventorySlots(int count)
        {
            if (count <= 0)
                return true;

            if (!IsHydrated)
                return false;

            return Inventory.HasReservations ? FreeInventorySlots(count).Length >= count
                : Inventory.Capacity - Inventory.Content.Count >= count;
        }

        // Grants that use the client's first-free placement must stop at a reserved slot.
        internal int[] FreeInventorySlots(int count) => Enumerable.Range(Inventory.Offset, Inventory.Capacity)
            .Where(slot => !Inventory.Content.ContainsKey(slot)).TakeWhile(slot => !Inventory.IsReserved(slot))
            .Take(Math.Max(0, count)).ToArray();

        public bool IsBagMarkerTarget(int targetPlacement)
        {
            return targetPlacement == (int)IdentityType.TradeWindow
                || targetPlacement == (int)IdentityType.Inventory
                || targetPlacement == (int)IdentityType.OverflowWindow
                || targetPlacement == 0x6F;
        }

        public bool TryResolveTargetSlot(int targetPlacement, out Container page, out int slot, out bool isWearPage)
        {
            page = null!;
            slot = -1;
            isWearPage = false;

            if (!IsHydrated)
                return false;

            if (IsBagMarkerTarget(targetPlacement))
            {
                page = Inventory;
                slot = Inventory.FindFreeSlot();
                return slot >= 0;
            }

            if (!TryResolvePageByPlacement(targetPlacement, out page, out isWearPage))
                return false;

            slot = targetPlacement;
            return !page.IsReserved(slot);
        }

        /// <summary>
        /// The item may not change hands or move: it is locked, or it is a bag holding a locked item (an item use
        /// waiting on its AttackDelay). Moving such a bag would carry the pending use away with it.
        /// </summary>
        public bool IsLockedForTransfer(Item item)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (item.Locked || item.InventoryExpiryUtc.HasValue)
                return true;
            if (!InventoryMoveService.IsBagItem(item) || !TryGetBackpackPage(item.Identity, out Container page))
                return false;

            foreach (Item content in page.Content.Values)
            {
                if (content.Locked)
                    return true;
            }

            return false;
        }

        public bool TryGetBackpackPage(Identity containerIdentity, out Container page)
        {
            page = null!;
            if (containerIdentity.Type != IdentityType.Container || containerIdentity.Instance == 0)
                return false;

            return _backpackPages.TryGetValue(containerIdentity.Instance, out page!);
        }

        public bool TryGetOwnedBackpackPage(Identity containerIdentity, out Container page)
        {
            page = null!;
            if (!TryGetBackpackPage(containerIdentity, out page))
                return false;

            Item? bag = page.LinkedItem;
            if (bag == null)
                return false;

            return ContainsCarriedItem(bag);
        }

        /// <summary>
        /// Every item the character is holding: carried pages, overflow, and the interior of any bag
        /// whose page has been hydrated. Bank is excluded — unique rules only cover carried items.
        /// </summary>
        public IEnumerable<Item> EnumerateHeldItems()
        {
            if (!IsHydrated)
                yield break;

            Container[] pages = [Inventory, Equipment, Armor, Implant, Social, Overflow];
            foreach (Container page in pages)
            {
                foreach (Item item in page.Content.Values)
                    yield return item;
            }

            foreach (Container page in _backpackPages.Values)
            {
                Item? bag = page.LinkedItem;
                if (bag == null || !(ContainsCarriedItem(bag) || ContainsItem(Overflow, bag)))
                    continue;

                foreach (Item item in page.Content.Values)
                    yield return item;
            }
        }

        /// <summary>The bag's page is loaded (opened this session), so its contents are in <see cref="EnumerateHeldItems"/>.</summary>
        public bool IsBagHydrated(Item bag)
            => TryGetBackpackPage(bag.Identity, out Container page) && page.IsHydrated;

        /// <summary>A page whose items the character carries: inventory, wear pages, overflow, or a carried bag.</summary>
        public bool IsCarriedPage(Container page)
        {
            ArgumentNullException.ThrowIfNull(page);
            if (ReferenceEquals(page, Inventory) || ReferenceEquals(page, Equipment) || ReferenceEquals(page, Armor)
                || ReferenceEquals(page, Implant) || ReferenceEquals(page, Social) || ReferenceEquals(page, Overflow))
                return true;
            return page.LinkedItem is Item bag && (ContainsCarriedItem(bag) || ContainsItem(Overflow, bag));
        }

        public bool ContainsCarriedItem(Item item)
        {
            ArgumentNullException.ThrowIfNull(item);
            return ContainsItem(Inventory, item)
                || ContainsItem(Equipment, item)
                || ContainsItem(Armor, item)
                || ContainsItem(Implant, item)
                || ContainsItem(Social, item);
        }

        static bool ContainsItem(Container page, Item item)
        {
            foreach (Item occupant in page.Content.Values)
            {
                if (ReferenceEquals(occupant, item))
                    return true;
            }

            return false;
        }

        public bool TryGetLinkedItem(Identity containerIdentity, out Item item)
        {
            item = null!;
            if (!TryGetBackpackPage(containerIdentity, out Container page) || page.LinkedItem == null)
                return false;

            item = page.LinkedItem;
            return true;
        }

        public Container GetOrCreateBackpackPage(Item bagItem, Identity containerIdentity, Identity parentSlot)
        {
            ArgumentNullException.ThrowIfNull(bagItem);

            if (_backpackPages.TryGetValue(containerIdentity.Instance, out Container? existing))
            {
                existing.LinkedItem = bagItem;
                existing.ParentSlot = parentSlot;
                return existing;
            }

            var page = new Container(IdentityType.Container, offset: 0, capacity: BackpackCapacity, instanceId: containerIdentity.Instance)
            {
                Flags = ContainerFlags.Backpack | ContainerFlags.CanAdd | ContainerFlags.CanRemove,
                LinkedItem = bagItem,
                ParentSlot = parentSlot,
                IsHydrated = false
            };

            _backpackPages[containerIdentity.Instance] = page;
            return page;
        }

        public void HydrateBackpack(Container page, IInventoryRepository repository, IItemBuilder items)
        {
            ArgumentNullException.ThrowIfNull(page);
            ArgumentNullException.ThrowIfNull(repository);
            ArgumentNullException.ThrowIfNull(items);

            if (page.IsHydrated)
                return;

            int containerInstance = page.Identity.Instance;
            if (containerInstance <= 0 || page.LinkedItem?.InstanceId != containerInstance
                || !TryGetBackpackPage(page.Identity, out Container current) || !ReferenceEquals(page, current))
                return;

            // A partial snapshot can make an occupied slot look free. Leave the bag unpublished
            // and retryable if any row cannot be associated with exactly one child and slot.
            var loaded = new Dictionary<int, Item>();
            var instances = new HashSet<int> { containerInstance };
            foreach (ItemInstanceRecord row in repository.GetContainerItems(containerInstance))
            {
                if (row.ContainerType != (int)IdentityType.Container || row.ContainerInstance != containerInstance
                    || (uint)row.ContainerPlacement >= page.Capacity
                    || row.InstanceId <= 0 || !instances.Add(row.InstanceId)
                    || !items.TryFromInstanceRecord(row, out Item content) || content.InstanceId != row.InstanceId
                    || !loaded.TryAdd(row.ContainerPlacement, content))
                    return;
            }

            page.Content.Clear();
            foreach (var entry in loaded)
                page.Content.Add(entry.Key, entry.Value);
            page.IsHydrated = true;
        }

        /// <summary>Lazy-load bank contents (OpenBank). Safe to call when already hydrated.</summary>
        public void EnsureBankHydrated(int characterId, IInventoryRepository repository, IItemBuilder items)
        {
            ArgumentNullException.ThrowIfNull(repository);
            ArgumentNullException.ThrowIfNull(items);

            if (!IsHydrated)
                CreatePages(characterId);

            if (Bank.IsHydrated || Bank.Identity.Instance != characterId)
                return;

            // Validate the whole snapshot before exposing any free slot. A skipped
            // occupied position could otherwise be reused by the next deposit.
            var loaded = new Dictionary<int, Item>();
            var instances = new HashSet<int>();
            foreach (ItemInstanceRecord row in repository.GetBankItems(characterId))
            {
                if (row.ContainerType != (int)IdentityType.BankByRef || row.ContainerInstance != characterId
                    || (uint)row.ContainerPlacement >= PreviousBankCapacity
                    || row.InstanceId <= 0 || !instances.Add(row.InstanceId)
                    || !items.TryFromInstanceRecord(row, out Item content)
                    || !loaded.TryAdd(row.ContainerPlacement, content))
                    return;
            }

            // Keep saved positions 102 and 103 in the owner's existing collection.
            // Only hydration may restore them. Container.Add and FindFreeSlot remain bounded.
            Bank.Content.Clear();
            foreach (var pair in loaded)
                Bank.Content.Add(pair.Key, pair.Value);
            Bank.IsHydrated = true;
        }

        public BankMessage BuildBankMessage(Identity owner)
        {
            if (owner.Instance != Bank.Identity.Instance)
                throw new ArgumentException("Bank owner does not match the inventory.", nameof(owner));

            BankSlot[] slots = Bank.EnumerateSlots()
                .Select(pair =>
                {
                    Item item = pair.Value;
                    item.ClientWeaponBinding = null;
                    return new BankSlot
                    {
                        Placement = pair.Key,
                        Flags = GetInventoryViewFlags(item),
                        Count = InventoryStacking.WireCount(item.StackCount),
                        Identity = item.Identity.Instance != 0
                            ? item.Identity
                            : new Identity { Type = IdentityType.BankByRef, Instance = pair.Key },
                        ItemLowId = item.LowId,
                        ItemHighId = item.HighId,
                        Quality = item.Quality,
                        Unknown = 0
                    };
                })
                .ToArray();

            return new BankMessage
            {
                Identity = owner,
                BankSlots = slots
            };
        }

        /// <summary>
        /// Replaces the client's combined inventory view. The native 0x68 InventoryUpdate uses the same
        /// absolute placements for carried, worn, implant and social slots as FullCharacter.
        /// </summary>
        internal InventoryUpdateMessage BuildCarriedInventoryUpdate(Identity owner)
            => new()
            {
                Identity = owner,
                Unknown = 1,
                NumberOfSlots = Inventory.Offset + Inventory.Capacity,
                Unknown1 = 3,
                Entries = BuildInventorySlots(preserveClientWeaponBindings: true).Select(static slot => new InventoryEntry
                {
                    Slotnumber = slot.Placement,
                    UnknownFlags = slot.Flags,
                    Unknown1 = slot.Count,
                    Identity = slot.Identity,
                    LowId = slot.ItemLowId,
                    HighId = slot.ItemHighId,
                    Quality = slot.Quality,
                    Unknown2 = slot.Unknown
                }).ToArray(),
                BagIdentity = owner,
                SlotnumberInMainInventory = (int)IdentityType.Inventory,
                Unknown2 = 0
            };

        internal void ResetClientWeaponBindings(IReadOnlyList<InventorySlot> initialSlots)
        {
            foreach (Item item in EnumerateHeldItems())
                item.ClientWeaponBinding = null;

            foreach (InventorySlot slot in initialSlots)
            {
                if (slot.Identity.Type == IdentityType.WeaponInstance && (slot.Flags & AnnouncedInstanceFlag) != 0
                    && Equipment.Content.TryGetValue(slot.Placement, out Item? item) && item.Identity == slot.Identity)
                    item.ClientWeaponBinding = (slot.Identity, slot.Flags);
            }
        }

        /// <summary>
        /// The client drops every bag window and bag inventory when it changes playfield, and handles
        /// belong to the playfield that allocated them. Server-side contents stay; the next use of
        /// each bag introduces it again on the new playfield.
        /// </summary>
        /// <summary>
        /// Drops the page of a bag that changed hands (a traded bag), and its handles. Its contents stay on their rows
        /// under the bag, and the next holder loads them on first use instead of keeping a page that may be stale.
        /// </summary>
        public void ForgetBackpackPage(Identity containerIdentity)
        {
            if (containerIdentity.Type != IdentityType.Container || containerIdentity.Instance == 0)
                return;

            InvalidateBackpackHandles(containerIdentity);
            _backpackPages.Remove(containerIdentity.Instance);
        }

        internal void InvalidateBackpackHandles(Identity containerIdentity)
        {
            if (TryGetBackpackPage(containerIdentity, out Container page))
            {
                page.IsOpen = false;
                page.InventoryHandle = 0;
            }
            foreach (int handle in _handleToContainer.Where(pair => pair.Value == containerIdentity).Select(pair => pair.Key).ToList())
                _handleToContainer.Remove(handle);
        }

        public void ResetBackpackClientState()
        {
            foreach (Container page in _backpackPages.Values)
            {
                page.IsOpen = false;
                page.InventoryHandle = 0;
            }

            _handleToContainer.Clear();
            _handleToLoot.Clear();
        }

        /// <summary>
        /// The next client inventory handle (1..0xFFFF) for a bag or loot this player opens. Skips handles still bound to
        /// a bag or loot, so one handle never names two containers for this client.
        /// </summary>
        public int AllocateClientContainerHandle()
        {
            for (int attempt = 0; attempt < ushort.MaxValue; attempt++)
            {
                int handle = _nextClientHandle;
                _nextClientHandle = handle == ushort.MaxValue ? 1 : handle + 1;
                if (IsClientHandleFree(handle))
                    return handle;
            }

            // Every handle names a live container. Callers refuse the open; nothing is sent with handle 0.
            return 0;
        }

        /// <summary>Pins the next handle this player is given; tests replay captured handle numbers with it.</summary>
        internal void SeedClientContainerHandle(int next)
        {
            if (next <= 0 || next > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(next));
            _nextClientHandle = next;
        }

        /// <summary>
        /// A handle is taken while it names loot or a bag the player still owns (carried or banked). A bag that left the
        /// player (dropped, sold, deleted, on the trade table) gives its handles back here and is re-introduced on its
        /// next use, the same as after a zone change.
        /// </summary>
        bool IsClientHandleFree(int handle)
        {
            if (_handleToLoot.ContainsKey(handle))
                return false;
            if (!_handleToContainer.TryGetValue(handle, out Identity container))
                return true;

            _backpackPages.TryGetValue(container.Instance, out Container? page);
            if (page?.LinkedItem is Item bag && IsOwnedBag(bag))
                return false;

            InvalidateBackpackHandles(container);
            return true;
        }

        bool IsOwnedBag(Item bag)
            => IsHydrated && (ContainsCarriedItem(bag) || (Bank.IsHydrated && Bank.Content.ContainsValue(bag)));

        public void RegisterBackpackHandle(int handle, Identity containerIdentity)
        {
            if (handle <= 0 || containerIdentity.Type != IdentityType.Container || containerIdentity.Instance == 0)
                return;

            _handleToContainer[handle] = containerIdentity;
        }

        /// <summary>The handle this client knows the loot by, allocating one from the shared pool on first open.</summary>
        public int GetOrAllocateLootHandle(Identity lootIdentity)
        {
            foreach (KeyValuePair<int, Identity> pair in _handleToLoot)
            {
                if (pair.Value == lootIdentity)
                    return pair.Key;
            }

            int handle = AllocateClientContainerHandle();
            if (handle != 0)
                _handleToLoot[handle] = lootIdentity;
            return handle;
        }

        public bool TryGetLootByHandle(int handle, out Identity lootIdentity)
            => _handleToLoot.TryGetValue(handle, out lootIdentity);

        /// <summary>
        /// Frees the handle given for loot that left the world, so a later dynel on the same identity gets a fresh one and
        /// the pool does not fill with despawned corpses.
        /// </summary>
        public void ReleaseLootHandle(Identity lootIdentity)
        {
            foreach (int handle in _handleToLoot.Where(pair => pair.Value == lootIdentity).Select(pair => pair.Key).ToList())
                _handleToLoot.Remove(handle);
        }

        /// <summary>Loot this client holds a handle for (it may since have closed or despawned).</summary>
        public List<Identity> KnownLootIdentities() => _handleToLoot.Values.ToList();

        public bool TryGetContainerByHandle(int handle, out Identity containerIdentity)
        {
            return _handleToContainer.TryGetValue(handle, out containerIdentity);
        }

        public bool TryGetBackpackPageByHandle(int handle, out Container page)
        {
            page = null!;
            if (handle <= 0)
                return false;

            if (TryGetContainerByHandle(handle, out Identity containerIdentity)
                && TryGetBackpackPage(containerIdentity, out page))
                return true;

            foreach (Container candidate in _backpackPages.Values)
            {
                if (candidate.InventoryHandle != handle)
                    continue;

                page = candidate;
                return true;
            }

            return false;
        }

        public bool TryGetOwnedBackpackPageByHandle(int handle, out Container page)
        {
            page = null!;
            if (!TryGetBackpackPageByHandle(handle, out page))
                return false;

            Item? bag = page.LinkedItem;
            if (bag == null)
                return false;

            return ContainsCarriedItem(bag);
        }

        public void MarkDirty(Item item, Container page, int placement)
        {
            ArgumentNullException.ThrowIfNull(item);
            ArgumentNullException.ThrowIfNull(page);

            // Dirty set is keyed by unique InstanceId. Skip unkeyed stubs.
            if (item.InstanceId <= 0 || item.InventoryExpiryUtc.HasValue && !item.IsTimedArmor)
                return;

            var entry = new DirtyEntry(
                item,
                (int)page.Identity.Type,
                page.Identity.Instance,
                placement);

            lock (_dirtyGate)
                _dirty[item.InstanceId] = entry;
        }

        /// <summary>
        /// Retires a durable item by re-homing its row under <paramref name="graveyard"/>. The item
        /// instance repository has no delete, and simply forgetting the item in memory would let the
        /// row resurrect it at next login. Placement is the instance id so the location unique index
        /// can never collide.
        /// </summary>
        public void MarkOrphaned(Item item, Identity graveyard)
        {
            ArgumentNullException.ThrowIfNull(item);

            if (item.InstanceId <= 0 || !item.IsPersisted)
                return;

            var entry = new DirtyEntry(
                item,
                (int)graveyard.Type,
                graveyard.Instance,
                item.InstanceId);

            lock (_dirtyGate)
                _dirty[item.InstanceId] = entry;
        }

        /// <summary>
        /// Retires an item that no longer exists anywhere. A persisted item is re-homed under
        /// <paramref name="graveyard"/>; an item that was never written is dropped from the pending
        /// set instead, so no row is ever created for it.
        /// </summary>
        public void Discard(Item item, Identity graveyard)
        {
            ArgumentNullException.ThrowIfNull(item);

            if (item.InstanceId <= 0)
                return;

            if (item.IsPersisted)
            {
                MarkOrphaned(item, graveyard);
                return;
            }

            lock (_dirtyGate)
                _dirty.Remove(item.InstanceId);
        }

        public bool HasDirtyEntries
        {
            get
            {
                lock (_dirtyGate)
                    return _dirty.Count > 0;
            }
        }

        /// <summary>
        /// Hard-flush dirty inventory. Inserts newly looted (unpersisted) rows and updates
        /// existing locations in one repository transaction.
        /// </summary>
        public void FlushDirty(IInventoryRepository repository)
        {
            ArgumentNullException.ThrowIfNull(repository);

            InventoryDirtyFlush? taken = TakeDirty();
            if (taken == null)
                return;

            try
            {
                repository.PersistNewAndUpdateLocations(taken.Inserts, taken.Updates);
                taken.MarkNewlyPersisted();
            }
            catch
            {
                RestoreDirty(taken);
                throw;
            }
        }

        public InventoryDirtyFlush? TakeDirty()
        {
            DirtyEntry[] pending;
            lock (_dirtyGate)
            {
                if (_dirty.Count == 0)
                    return null;

                pending = new DirtyEntry[_dirty.Count];
                _dirty.Values.CopyTo(pending, 0);
                _dirty.Clear();
            }

            var inserts = new List<ItemInstanceRecord>();
            var updates = new List<ItemLocationUpdate>();
            var newlyPersisted = new List<Item>();

            for (int i = 0; i < pending.Length; i++)
            {
                DirtyEntry entry = pending[i];
                Item item = entry.Item;
                if (item.InstanceId <= 0)
                    continue;

                if (!item.IsPersisted)
                {
                    inserts.Add(
                        new ItemInstanceRecord
                        {
                            InstanceId = item.InstanceId,
                            ContainerType = entry.ContainerType,
                            ContainerInstance = entry.ContainerInstance,
                            ContainerPlacement = entry.ContainerPlacement,
                            ItemType = item.ResolvedItemType,
                            LowId = item.LowId,
                            HighId = item.HighId,
                            Quality = item.Quality,
                            StackCount = item.StackCount,
                            Source = item.Source,
                            ExpiresAtUtcTicks = item.InventoryExpiryUtc?.Ticks
                        });
                    newlyPersisted.Add(item);
                }
                else
                {
                    updates.Add(
                        new ItemLocationUpdate(
                            item.InstanceId,
                            entry.ContainerType,
                            entry.ContainerInstance,
                            entry.ContainerPlacement,
                            item.StackCount));
                }
            }

            return new InventoryDirtyFlush(pending, inserts, updates, newlyPersisted);
        }

        public void RestoreDirty(InventoryDirtyFlush flush)
        {
            ArgumentNullException.ThrowIfNull(flush);

            lock (_dirtyGate)
            {
                foreach (DirtyEntry entry in flush.Pending)
                {
                    if (!_dirty.ContainsKey(entry.InstanceId))
                        _dirty[entry.InstanceId] = entry;
                }
            }
        }

        public sealed class InventoryDirtyFlush
        {
            internal InventoryDirtyFlush(
                DirtyEntry[] pending,
                List<ItemInstanceRecord> inserts,
                List<ItemLocationUpdate> updates,
                List<Item> newlyPersisted)
            {
                Pending = pending;
                Inserts = inserts;
                Updates = updates;
                NewlyPersisted = newlyPersisted;
            }

            internal DirtyEntry[] Pending { get; }

            public IReadOnlyList<ItemInstanceRecord> Inserts { get; }

            public IReadOnlyList<ItemLocationUpdate> Updates { get; }

            List<Item> NewlyPersisted { get; }

            public void MarkNewlyPersisted()
            {
                for (int i = 0; i < NewlyPersisted.Count; i++)
                    NewlyPersisted[i].IsPersisted = true;
            }
        }

        /// <summary>
        /// Clears character Bonus, then reapplies wear/wield <c>Modify</c> and <c>ScalingModify</c>
        /// from equipped items. Weapons use OnWear+OnWield; armor and implants use OnWear. Social clothing is
        /// cosmetic (meshes and textures only) and adds nothing.
        /// </summary>
        public void ApplyWearBonuses(StatCollection stats)
        {
            ArgumentNullException.ThrowIfNull(stats);
            stats.ClearBonuses(dirty: true);
            if (!IsHydrated)
                return;

            WearBonusApplier.ApplyContainer(Equipment, includeWield: true, stats);
            WearBonusApplier.ApplyContainer(Armor, includeWield: false, stats);
            WearBonusApplier.ApplyContainer(Implant, includeWield: false, stats);
        }

        /// <summary>Clears every worn item's over-equipped level (before the unpenalised bonus pass).</summary>
        public void ResetOverEquip()
        {
            foreach (Container page in WornPages())
                foreach (Item item in page.Content.Values)
                    item.OverEquipLevel = 0;
        }

        /// <summary>
        /// Sets each worn item's over-equipped level from <paramref name="stats"/>, the current values carrying
        /// the other items' penalties. True when any item's level changed.
        /// </summary>
        public bool ApplyOverEquip(StatCollection stats)
        {
            ArgumentNullException.ThrowIfNull(stats);
            bool changed = false;
            foreach (Container page in WornPages())
            {
                foreach (KeyValuePair<int, Item> slot in page.Content)
                {
                    int level = OverEquip.ComputeLevel(slot.Value, page.Identity.Type, slot.Key, stats);
                    changed |= level != slot.Value.OverEquipLevel;
                    slot.Value.OverEquipLevel = level;
                }
            }

            return changed;
        }

        /// <summary>Social page slot (1-15) of the right hand: placement 0x3D (client drop, 2026-10-06).</summary>
        public const int SocialRightHandSlot = 13;

        /// <summary>Social page slot (1-15) of the left hand: placement 0x3F.</summary>
        public const int SocialLeftHandSlot = 15;

        /// <summary>
        /// The weapon-page hand a social hand placement stands for: the social right and left hands are weapon slots
        /// (fitted by the weapon's Righthand / LeftHand Slot bits). False for other social slots.
        /// </summary>
        public static bool TryGetSocialHand(Container socialPage, int slot, out WeaponSlots hand)
        {
            ArgumentNullException.ThrowIfNull(socialPage);
            hand = default;
            if (socialPage.Identity.Type != IdentityType.SocialPage)
                return false;

            int relative = slot - socialPage.Offset + 1;
            if (relative == SocialRightHandSlot)
                hand = WeaponSlots.Righthand;
            else if (relative == SocialLeftHandSlot)
                hand = WeaponSlots.LeftHand;
            else
                return false;
            return true;
        }

        /// <summary>
        /// Tests the occupied armor or weapon slots for the low ID published in the inventory row.
        /// Exclude both participants while validating a move. Unknown inventory cannot prove absence.
        /// </summary>
        public bool? IsEquipped(int itemId, bool wieldedOnly, Item? ignore = null, Item? ignoreToo = null)
        {
            if (!IsHydrated)
                return null;

            Container page = wieldedOnly ? Equipment : Armor;
            if (!page.IsHydrated)
                return null;

            foreach (var (slot, item) in page.Content)
            {
                if (ReferenceEquals(item, ignore) || ReferenceEquals(item, ignoreToo))
                    continue;
                if (MatchesEquipment(page.Identity.Type, slot, item, itemId, wieldedOnly))
                    return true;
            }

            return false;
        }

        // Gamecode +47390 compares the first ACG word and checks the global placement class.
        internal static bool MatchesEquipment(IdentityType page, int slot, Item item, int itemId, bool wieldedOnly) =>
            item.LowId == itemId && (wieldedOnly
                ? page == IdentityType.WeaponPage && slot is >= 0 and < 16
                : page == IdentityType.ArmorPage && slot is >= 16 and < 32);

        /// <summary>Every equipped item: weapons, armor and implants (not social clothing).</summary>
        /// <summary>Equipped items that take effect; <paramref name="includeIneffective"/> adds those a playshift requirement holds off.</summary>
        public IEnumerable<Item> WornItems(bool includeIneffective = false)
        {
            foreach (Container page in WornPages())
                foreach (Item item in page.Content.Values)
                    if (includeIneffective || !item.PlayshiftSuppressed)
                        yield return item;
        }

        /// <summary>Pages whose items count as equipped (stats, over-equipping, worn checks); social clothing is cosmetic.</summary>
        IEnumerable<Container> WornPages()
        {
            if (!IsHydrated)
                yield break;

            yield return Equipment;
            yield return Armor;
            yield return Implant;
        }

        public IEnumerable<InventorySlot> BuildInventorySlots() => BuildInventorySlots(preserveClientWeaponBindings: false);

        IEnumerable<InventorySlot> BuildInventorySlots(bool preserveClientWeaponBindings)
        {
            foreach (InventorySlot slot in BuildPageSlots(IdentityType.Inventory, Inventory, preserveClientWeaponBindings))
                yield return slot;
            foreach (InventorySlot slot in BuildPageSlots(IdentityType.WeaponPage, Equipment, preserveClientWeaponBindings))
                yield return slot;
            foreach (InventorySlot slot in BuildPageSlots(IdentityType.ArmorPage, Armor, preserveClientWeaponBindings))
                yield return slot;
            foreach (InventorySlot slot in BuildPageSlots(IdentityType.ImplantPage, Implant, preserveClientWeaponBindings))
                yield return slot;
            foreach (InventorySlot slot in BuildPageSlots(IdentityType.SocialPage, Social, preserveClientWeaponBindings))
                yield return slot;
        }

        private void CreatePages(int characterId)
        {
            Inventory = new Container(IdentityType.Inventory, 0x40, 30, characterId)
            {
                Flags = ContainerFlags.Inventory | ContainerFlags.CanAdd | ContainerFlags.CanRemove
            };
            Equipment = new Container(IdentityType.WeaponPage, 0x01, 15, characterId)
            {
                Flags = ContainerFlags.CanAdd | ContainerFlags.CanRemove
            };
            Armor = new Container(IdentityType.ArmorPage, 0x11, 15, characterId)
            {
                Flags = ContainerFlags.CanAdd | ContainerFlags.CanRemove
            };
            Implant = new Container(IdentityType.ImplantPage, 0x21, 15, characterId)
            {
                Flags = ContainerFlags.CanAdd | ContainerFlags.CanRemove
            };
            Social = new Container(IdentityType.SocialPage, 0x31, 15, characterId)
            {
                Flags = ContainerFlags.CanAdd | ContainerFlags.CanRemove
            };
            Bank = new Container(IdentityType.BankByRef, offset: 0, capacity: BankCapacity, instanceId: characterId)
            {
                Flags = ContainerFlags.Bank | ContainerFlags.CanAdd | ContainerFlags.CanRemove,
                IsHydrated = false
            };
            // No CanAdd: the client may only drag items out of overflow, never into it.
            Overflow = new Container(
                IdentityType.OverflowWindow,
                offset: 0,
                capacity: OverflowCapacity,
                instanceId: characterId)
            {
                Flags = ContainerFlags.CanRemove
            };
        }

        /// <summary>Lets the client resolve a slot to its instance identity, including for locally named backpacks.</summary>
        internal const short AnnouncedInstanceFlag = 0x0002;

        static short GetInventoryViewFlags(Item item)
        {
            const short templateSlotFlag = 0x0001;
            short flags = item.ToInventoryPacketFlags();
            // Retail FullCharacter and Bank carry the instance bit for stable Container identities.
            // TemplateIDToDynelID requires it before the client can load its local name for the bag.
            if (item.Identity.Type == IdentityType.Container && item.InstanceId > 0
                && item.Identity.Instance == item.InstanceId)
                return (short)((flags & ~templateSlotFlag) | AnnouncedInstanceFlag);

            return flags;
        }

        static IEnumerable<InventorySlot> BuildPageSlots(IdentityType pageType, Container page, bool preserveClientWeaponBindings)
        {
            foreach (KeyValuePair<int, Item> slotEntry in page.Content)
            {
                Item item = slotEntry.Value;
                short flags = GetInventoryViewFlags(item);
                // A hand weapon already announced under its own identity (WeaponItemFullUpdate, before FullCharacter)
                // carries 0x02: the client then binds the slot to that weapon object and its Energy (the clip) instead of
                // building one from the template with the slot count as its ammo ("1/30"). Retail zone-in 2026-10-23:
                // the Bolter Cannon slot is flags 0x0002 with C74A:25ED9085, as is every entry announced on its own.
                // Same test as the hand WeaponItemFullUpdate (Character.TryBuildWeaponItemFullUpdate), which is built after
                // FullCharacter at login, so this cannot wait for it to have run.
                if (pageType == IdentityType.WeaponPage
                    && slotEntry.Key is (int)WeaponSlots.Righthand or (int)WeaponSlots.LeftHand
                    && item.Identity.Type == IdentityType.WeaponInstance && item.Identity.Instance > 0
                    && AttackInfoRules.HasVisibleWeaponMesh(item, slotEntry.Key)
                    && AttackInfoRules.ShouldAnnounceWeaponItemFullUpdate(item))
                    flags |= AnnouncedInstanceFlag;

                Identity identity = item.Identity.Instance != 0
                    ? item.Identity
                    : new Identity { Type = pageType, Instance = slotEntry.Key };
                if (preserveClientWeaponBindings && item.ClientWeaponBinding is { } binding)
                {
                    // Native moves carry the bound weapon identity with the row, even after unequipping.
                    const short disabledFlag = (short)AORebirth.Enums.ItemFlags.Disabled;
                    identity = binding.Identity;
                    flags = (short)((binding.Flags & ~disabledFlag) | (flags & disabledFlag));
                }

                yield return new InventorySlot
                {
                    Placement = slotEntry.Key,
                    Flags = flags,
                    Count = InventoryStacking.WireCount(item.StackCount),
                    Identity = identity,
                    ItemLowId = item.LowId,
                    ItemHighId = item.HighId,
                    Quality = item.Quality,
                    Unknown = 0
                };
            }
        }
    }
}
