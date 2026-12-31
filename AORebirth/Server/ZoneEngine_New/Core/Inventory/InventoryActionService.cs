namespace ZoneEngine_New.Core.Inventory
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using AORebirth.Enums;
    using AORebirth.Modules.Events;
    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Helpers;
    using ZoneEngine_New.Core.Logging;
    using ZoneEngine_New.Core.Modules;
    using ZoneEngine_New.Core.Network;

    /// <summary>Retires a timed item through the owning character's inventory transaction.</summary>
    public interface IInventoryItemRetirement
    {
        bool TryRetireOwnedTemplate(Player player, int templateId);
    }

    /// <summary>Plan first, commit all durable rows, then publish one inventory mutation.</summary>
    public sealed class InventoryActionService : IInventoryItemRetirement
    {
        readonly IInventoryMutationPersistence _persistence;
        readonly InventoryFlushService _flush;
        readonly IItemInstanceIdAllocator _ids;
        readonly IZoneLogger _logger;

        public InventoryActionService(IInventoryMutationPersistence persistence, InventoryFlushService flush,
            IItemInstanceIdAllocator ids, IZoneLogger logger)
        {
            _persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));
            _flush = flush ?? throw new ArgumentNullException(nameof(flush));
            _ids = ids ?? throw new ArgumentNullException(nameof(ids));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        /// <summary>Largest stack a join may produce: the client's 50000 (N3Msg_JoinItems).</summary>
        const int MaxStackCount = InventoryStacking.MaxStackCount;

        public void Handle(Player player, CharacterActionMessage message)
        {
            if (player.Session?.State != SessionState.InPlay || player.IsDead || player.IsPersistenceQuarantined)
                return;
            if (message.Action == CharacterActionType.DeleteItem)
            {
                // The client names the item's template in Parameter1/Parameter2 (live: 85366/85366); a slot holding
                // anything else is not the item the player chose, and a delete cannot be undone.
                if (!TryResolveDeleteSlot(player, message.Target, out _, out _, out Item item, out _)
                    || !IsTemplateOf(item, message.Parameter1) || !IsTemplateOf(item, message.Parameter2)
                    || !TryDelete(player, message.Target, item.InstanceId)) return;
                player.Session?.Send(new CharacterActionMessage
                {
                    Identity = player.Identity, Action = message.Action, Target = message.Target,
                    Unknown = message.Unknown, Unknown1 = message.Unknown1, Unknown2 = message.Unknown2,
                    Parameter1 = 0, Parameter2 = 0
                });
            }
            else if (message.Action == CharacterActionType.Split)
            {
                // The client already split locally; an echoed 0x34 would split it a second time.
                if (TryResolveStackSlot(player, message.Target, out _, out _, out Item item))
                    TrySplit(player, message.Target, item.InstanceId, message.Parameter2);
            }
            else if (message.Action == CharacterActionType.JoinItems)
            {
                var source = new Identity { Type = (IdentityType)message.Parameter1, Instance = message.Parameter2 };
                if (!TryJoin(player, message.Target, source)) return;
                // The client merges only on this echo; same Target/source layout as its request.
                player.Session?.Send(new CharacterActionMessage
                {
                    Identity = player.Identity, Action = message.Action, Target = message.Target,
                    Unknown = message.Unknown, Unknown1 = message.Unknown1, Unknown2 = message.Unknown2,
                    Parameter1 = message.Parameter1, Parameter2 = message.Parameter2
                });
            }
        }

        static bool IsTemplateOf(Item item, int templateId) => templateId == item.LowId || templateId == item.HighId;

        /// <param name="destination">Where the item goes, for module item moves: destroyed, or dropped into the world.</param>
        public bool TryDelete(Player player, Identity slot, int expectedInstanceId,
            ItemPlaceKind destination = ItemPlaceKind.Destroyed)
        {
            Chest? chest = InventoryMoveService.FindChestSource(player, slot);
            if (chest != null)
            {
                lock (player.PersistenceGate)
                    lock (chest.LootGate)
                        return chest.CanTransferLoot(player) && TryDeleteCore(player, slot, expectedInstanceId, destination);
            }
            return TryDeleteCore(player, slot, expectedInstanceId, destination);
        }

        public bool TryRetireOwnedTemplate(Player player, int templateId)
        {
            if (player.Playfield is not { } field)
                return false;

            var repository = field.GetRequiredService<IInventoryRepository>();
            var items = field.GetRequiredService<IItemBuilder>();
            lock (player.PersistenceGate)
            {
                var inventory = player.Inventory;
                inventory.EnsureBankHydrated(player.Identity.Instance, repository, items);
                if (!inventory.Bank.IsHydrated)
                    return false;

                Container[] pages = [inventory.Inventory, inventory.Equipment, inventory.Armor, inventory.Implant,
                    inventory.Social, inventory.Overflow, inventory.Bank];
                foreach (Container page in pages)
                {
                    if (!RetireFrom(page))
                        return false;
                    foreach (var (slot, bag) in page.EnumerateSlots())
                    {
                        if (!InventoryMoveService.IsBagItem(bag))
                            continue;
                        Identity parent = new() { Type = page.Identity.Type, Instance = slot };
                        Container contents = inventory.GetOrCreateBackpackPage(bag, bag.Identity, parent);
                        inventory.HydrateBackpack(contents, repository, items);
                        if (!contents.IsHydrated || !RetireFrom(contents, bagPage: true))
                            return false;
                    }
                }
                return true;

                bool RetireFrom(Container page, bool bagPage = false)
                {
                    foreach (var (slot, item) in page.EnumerateSlots().Where(x => x.Value.LowId == templateId).ToArray())
                    {
                        if (item.Locked || !item.IsPersisted || !TryDeleteResolved(player, page, slot, item, loot: null))
                            return false;
                        if (!bagPage)
                            Item.SendDeleteItem(player, page.Identity.Type, slot);
                        else if (page.IsOpen && page.InventoryHandle != 0)
                            Item.SendDeleteItem(player, IdentityType.Backpack, (page.InventoryHandle << 16) | slot);
                    }
                    return true;
                }
            }
        }

        bool TryDeleteCore(Player player, Identity slot, int expectedInstanceId, ItemPlaceKind destination)
        {
            if (!TryResolveDeleteSlot(player, slot, out Container page, out int placement, out Item item, out LootableDynel? loot)
                || item.InstanceId != expectedInstanceId) return false;
            if (InventoryMoveService.IsBagItem(item)
                && player.Inventory.TryGetBackpackPage(item.Identity, out Container bagPage)
                && bagPage.Content.Count != 0) return false;
            return TryDeleteResolved(player, page, placement, item, loot, destination, slot);
        }

        bool TryDeleteResolved(Player player, Container page, int placement, Item item, LootableDynel? loot,
            ItemPlaceKind destination = ItemPlaceKind.Destroyed, Identity? request = null)
        {
            int expectedInstanceId = item.InstanceId;
            var graveyard = new Identity { Type = IdentityType.None, Instance = player.Identity.Instance };
            ItemInstanceRecord[] expectedSources = loot != null && item.IsPersisted
                ? [item.ToRecord(page.Identity, placement, item.StackCount)] : [];
            bool result = TryCommit(player,
                [new InventoryRowChange(item, graveyard, item.InstanceId, item.StackCount, Retired: true)],
                () => IsCurrent(page, placement, item, expectedInstanceId)
                    && (request is not Identity slot || slot.Type is not (IdentityType.Backpack or IdentityType.Container)
                        || (TryResolveDeleteSlot(player, slot, out Container current, out int at, out Item occupant, out _)
                            && ReferenceEquals(current, page) && at == placement && ReferenceEquals(occupant, item)))
                    && (loot is not Chest sourceChest || sourceChest.CanDistribute(item)),
                () => page.Content.Remove(placement), expectedSources: expectedSources);
            if (result)
            {
                loot?.NotifyLootChanged();
                ModuleHooks.ItemMoved(player, item, ItemPlaces.Of(page, loot), ModuleHooks.Place(destination));
            }
            if (result && page.Identity.Type.IsWearPage())
            {
                player.Rebase();
                player.OnEquipmentChanged(new EquipSlot(page.Identity.Type, placement));
            }
            return result;
        }

        /// <summary>Commits a one-item reward and its consumed source together before publishing either.</summary>
        internal bool TryExchangeUsedItem(Player player, Identity slot, Item source, Item reward)
        {
            if (player.IsDead || !TryResolveStackSlot(player, slot, out Container sourcePage, out int sourceSlot, out Item current)
                || !ReferenceEquals(current, source) || source.StackCount != 1 || InventoryMoveService.IsBagItem(source))
                return false;

            Container main = player.Inventory.Inventory;
            Container destination = main;
            int rewardSlot = FindExchangeRewardSlot(main, sourcePage, sourceSlot);
            bool useOverflow = rewardSlot < 0;
            if (useOverflow)
            {
                destination = player.Inventory.Overflow;
                // Accept existing overflow capacity, but opening a package cannot evict another item.
                rewardSlot = FindRetainedOverflowSlot(player);
                if (rewardSlot < 0)
                {
                    ClientFeedback.Send(player, "Feedback_InventoryFull");
                    return false;
                }
            }

            bool isUnique = Trade.TradeRules.IsUnique(reward);
            if (isUnique && Trade.TradeRules.WouldDuplicateUnique(player, reward.LowId, reward.HighId))
            {
                ClientFeedback.SendFormatted(player, ClientFeedback.AlreadyHaveUniqueItem, reward.Name);
                return false;
            }

            var graveyard = new Identity { Type = IdentityType.None, Instance = player.Identity.Instance };
            ItemInstanceRecord[] expectedSources = source.IsPersisted ? [source.ToRecord(sourcePage.Identity, sourceSlot, 1)] : [];
            return TryCommit(player,
                [new InventoryRowChange(source, graveyard, source.InstanceId, 1, Retired: true),
                 new InventoryRowChange(reward, destination.Identity, rewardSlot, reward.StackCount)],
                () => !player.IsDead && source.StackCount == 1
                    && TryResolveStackSlot(player, slot, out Container stillOwned, out int stillAt, out Item occupant)
                    && ReferenceEquals(stillOwned, sourcePage) && stillAt == sourceSlot && ReferenceEquals(occupant, source)
                    && (useOverflow ? FindRetainedOverflowSlot(player) : FindExchangeRewardSlot(main, sourcePage, sourceSlot)) == rewardSlot
                    && (!isUnique || !Trade.TradeRules.WouldDuplicateUnique(player, reward.LowId, reward.HighId)),
                () =>
                {
                    if (!ReferenceEquals(sourcePage.Remove(sourceSlot), source) || !destination.Add(rewardSlot, reward))
                        throw new InvalidOperationException("Validated item exchange slots changed.");
                    source.StackCount = 0;
                    player.Session?.Send(new CharacterActionMessage
                    {
                        Identity = player.Identity,
                        Action = CharacterActionType.DeleteItem,
                        Target = slot
                    });
                    if (useOverflow)
                    {
                        player.Inventory.NoteOverflowArrival(reward);
                        OverflowGrants.Send(player, reward);
                        OverflowGrants.SendWindow(player);
                    }
                    else
                    {
                        player.Session?.Send(new AddTemplateMessage
                        {
                            Identity = player.Identity,
                            LowId = reward.LowId,
                            HighId = reward.HighId,
                            Quality = reward.Quality,
                            Count = reward.StackCount
                        });
                    }
                    ModuleHooks.ItemMoved(player, source, ItemPlaces.Of(sourcePage), ModuleHooks.Place(ItemPlaceKind.Destroyed), 1);
                    ModuleHooks.ItemMoved(player, reward, ModuleHooks.Place(ItemPlaceKind.None), ItemPlaces.Of(destination));
                }, expectedSources: expectedSources);
        }

        // Each grant requires its own free slot before consumption. Publish in that same order so
        // the client's first-free placement agrees even when the wrapper is in an earlier slot.
        internal bool TryExchangeBundle(Player player, Identity slot, Item source, IReadOnlyList<Item> rewards)
        {
            if (player.IsDead || rewards.Count < 2 || source.StackCount != 1 || InventoryMoveService.IsBagItem(source)
                || !TryResolveStackSlot(player, slot, out Container page, out int placement, out Item current)
                || !ReferenceEquals(source, current) || UniqueItems.HasRepeatedUnique(rewards, out _))
                return false;

            Container main = player.Inventory.Inventory;
            IEnumerable<int> Slots() => Enumerable.Range(main.Offset, main.Capacity)
                .Where(i => !main.Content.ContainsKey(i)).Take(rewards.Count);
            bool Duplicate(Item item) => Trade.TradeRules.IsUnique(item)
                && Trade.TradeRules.WouldDuplicateUnique(player, item.LowId, item.HighId);
            int[] targets = Slots().ToArray();
            if (main.HasReservations || targets.Length != rewards.Count || rewards.Any(Duplicate))
                return false;

            var graveyard = new Identity { Type = IdentityType.None, Instance = player.Identity.Instance };
            var changes = new List<InventoryRowChange> { new(source, graveyard, source.InstanceId, 1, Retired: true) };
            for (int i = 0; i < rewards.Count; i++)
                changes.Add(new InventoryRowChange(rewards[i], main.Identity, targets[i], rewards[i].StackCount));
            return TryCommit(player, changes,
                () => !player.IsDead && source.StackCount == 1
                    && TryResolveStackSlot(player, slot, out Container owned, out int at, out Item occupant)
                    && ReferenceEquals(owned, page) && at == placement && ReferenceEquals(occupant, source)
                    && !main.HasReservations && Slots().SequenceEqual(targets) && !rewards.Any(Duplicate),
                () =>
                {
                    for (int i = 0; i < rewards.Count; i++)
                    {
                        Item gift = rewards[i];
                        if (!main.Add(targets[i], gift))
                            throw new InvalidOperationException("Validated bundle slot changed.");
                        player.Session?.Send(new AddTemplateMessage
                        {
                            Identity = player.Identity, LowId = gift.LowId, HighId = gift.HighId,
                            Quality = gift.Quality, Count = gift.StackCount
                        });
                    }
                    if (!ReferenceEquals(page.Remove(placement), source))
                        throw new InvalidOperationException("Validated bundle source changed.");
                    source.StackCount = 0;
                    player.Session?.Send(new CharacterActionMessage
                    {
                        Identity = player.Identity, Action = CharacterActionType.DeleteItem, Target = slot
                    });
                    ModuleHooks.ItemMoved(player, source, ItemPlaces.Of(page), ModuleHooks.Place(ItemPlaceKind.Destroyed), 1);
                    foreach (Item gift in rewards)
                        ModuleHooks.ItemMoved(player, gift, ModuleHooks.Place(ItemPlaceKind.None), ItemPlaces.Of(main));
                }, expectedSources: source.IsPersisted ? [source.ToRecord(page.Identity, placement, 1)] : []);
        }

        static int FindRetainedOverflowSlot(Player player)
            => player.Inventory.Overflow.Content.Count < OverflowGrants.Capacity(player)
                ? player.Inventory.Overflow.FindFreeSlot() : -1;

        /// <summary>Consumes the validated source and any prepared currency award in one inventory mutation.</summary>
        internal bool TryConsumeUsedItem(Player player, Identity slot, Item source, Func<bool> canPublish, Action publish,
            IReadOnlyList<StatRecord>? award = null)
        {
            int count = source.StackCount;
            if (slot.Type is not (IdentityType.Inventory or IdentityType.Backpack) || count <= 0
                || (count != 1 && award == null)
                || !TryResolveStackSlot(player, slot, out Container page, out int placement, out Item current)
                || !ReferenceEquals(current, source))
                return false;

            int instance = source.InstanceId;
            var graveyard = new Identity { Type = IdentityType.None, Instance = player.Identity.Instance };
            ItemInstanceRecord[] expected = source.IsPersisted ? [source.ToRecord(page.Identity, placement, count)] : [];
            var change = count == 1
                ? new InventoryRowChange(source, graveyard, instance, 1, Retired: true)
                : new InventoryRowChange(source, page.Identity, placement, count - 1);
            return TryCommit(player, [change],
                () => IsCurrentStack(player, slot, page, placement, source, instance) && source.StackCount == count && canPublish(),
                () =>
                {
                    if (count == 1 && !ReferenceEquals(page.Remove(placement), source))
                        throw new InvalidOperationException("Validated activation item changed.");
                    source.StackCount = count - 1;
                    publish();
                    if (count == 1)
                        player.Session?.Send(new CharacterActionMessage
                        {
                            Identity = player.Identity, Action = CharacterActionType.DeleteItem, Target = slot
                        });
                    ModuleHooks.ItemMoved(player, source, ItemPlaces.Of(page), ModuleHooks.Place(ItemPlaceKind.Destroyed), 1);
                }, finalStats: award, expectedSources: expected);
        }

        static int FindExchangeRewardSlot(Container main, Container source, int sourceSlot)
        {
            // AddTemplate lands in the client's first free main slot. Removing the source can free that slot.
            for (int slot = main.Offset; slot < main.Offset + main.Capacity; slot++)
            {
                if ((ReferenceEquals(main, source) && slot == sourceSlot) || !main.Content.ContainsKey(slot))
                    return main.IsReserved(slot) ? -1 : slot;
            }
            return -1;
        }

        public bool TrySplit(Player player, Identity slot, int expectedInstanceId, int amount)
        {
            if (player.Session?.State != SessionState.InPlay || player.IsPersistenceQuarantined || player.IsDead
                || !TryResolveStackSlot(player, slot, out Container page, out int placement, out Item item)
                || item.InstanceId != expectedInstanceId || !IsStackPage(page)
                || !IsStackable(item) || item.Can(CanFlags.CantSplit)
                // Two instances of a unique item would bypass the one-per-character rule.
                || Trade.TradeRules.IsUnique(item)
                || amount <= 0 || amount >= item.StackCount) return false;
            // Same rule the client used for its local split: the page's first free slot.
            int destination = page.FindFreeSlot();
            if (destination < 0) return false;
            int originalCount = item.StackCount;
            int newId = _ids.Allocate();
            if (newId <= 0 || newId == item.InstanceId) throw new InvalidOperationException("Invalid split instance allocation.");
            var split = new Item
            {
                InstanceId = newId, Identity = item.Identity.Type == IdentityType.None ? Identity.None
                    : new Identity { Type = item.Identity.Type, Instance = newId },
                LowId = item.LowId, HighId = item.HighId, Quality = item.Quality,
                StackCount = amount, Source = item.Source, Definition = item.Definition
            };
            return TryCommit(player,
                [new InventoryRowChange(item, page.Identity, placement, originalCount - amount),
                 new InventoryRowChange(split, page.Identity, destination, amount)],
                () => IsCurrentStack(player, slot, page, placement, item, expectedInstanceId)
                    && item.StackCount == originalCount && !page.Content.ContainsKey(destination),
                () =>
                {
                    item.StackCount = originalCount - amount;
                    if (!page.Add(destination, split)) throw new InvalidOperationException("Reserved split slot changed.");
                });
        }

        /// <summary>
        /// Merges <paramref name="source"/> into <paramref name="target"/>. The client keeps the
        /// Target slot and drops the source slot (FUN_1002a40e), so the source row is retired.
        /// </summary>
        public bool TryJoin(Player player, Identity target, Identity source)
        {
            if (player.Session?.State != SessionState.InPlay || player.IsPersistenceQuarantined || player.IsDead
                || target.Type != source.Type || target.Instance == source.Instance
                || !TryResolveStackSlot(player, target, out Container page, out int targetSlot, out Item kept)
                || !TryResolveStackSlot(player, source, out Container sourcePage, out int sourceSlot, out Item merged)
                || !ReferenceEquals(page, sourcePage) || targetSlot == sourceSlot || ReferenceEquals(kept, merged)
                || !IsStackPage(page) || !IsStackable(kept) || !IsStackable(merged)
                || kept.LowId != merged.LowId || kept.HighId != merged.HighId || kept.Quality != merged.Quality)
                return false;
            int keptId = kept.InstanceId, mergedId = merged.InstanceId;
            int keptCount = kept.StackCount, mergedCount = merged.StackCount;
            if (keptCount <= 0 || mergedCount <= 0 || (long)keptCount + mergedCount > MaxStackCount) return false;
            int total = keptCount + mergedCount;
            var graveyard = new Identity { Type = IdentityType.None, Instance = player.Identity.Instance };
            return TryCommit(player,
                [new InventoryRowChange(kept, page.Identity, targetSlot, total),
                 new InventoryRowChange(merged, graveyard, mergedId, mergedCount, Retired: true)],
                () => IsCurrentStack(player, target, page, targetSlot, kept, keptId)
                    && IsCurrentStack(player, source, page, sourceSlot, merged, mergedId)
                    && kept.StackCount == keptCount && merged.StackCount == mergedCount,
                () =>
                {
                    page.Content.Remove(sourceSlot);
                    kept.StackCount = total;
                });
        }

        /// <summary>
        /// Stack slot for split/join: an owned page slot, or a carried bag's packed 0x6B
        /// handle/slot. Bags in the bank, loot, or mid-trade/move are not owned stack pages.
        /// </summary>
        static bool TryResolveStackSlot(Player player, Identity slot, out Container page, out int placement, out Item item)
        {
            if (slot.Type != IdentityType.Backpack)
            {
                placement = slot.Instance;
                return TryResolveOwnedSlot(player, slot, out page, out item);
            }

            page = null!; item = null!;
            placement = InventoryMoveService.DecodeBackpackSlot(slot);
            int handle = InventoryMoveService.DecodeBackpackHandle(slot);
            // Unhydrated bag pages have rows not yet loaded; a free slot there may be occupied.
            return player.Inventory.IsHydrated && handle != 0
                && player.Inventory.TryGetOwnedBackpackPageByHandle(handle, out page)
                && page.IsHydrated && page.LinkedItem is { Locked: false }
                && (page.Flags & ContainerFlags.CanRemove) != 0
                && placement >= page.Offset && placement < page.Offset + page.Capacity
                && page.Content.TryGetValue(placement, out item!) && !item.Locked && item.InstanceId > 0;
        }

        /// <summary>
        /// The slot a delete names: an owned page slot (inventory, wear pages, bank, overflow), or the packed
        /// Backpack/Container handle/slot the move path resolves (a carried bag, or loot the player has open), or a
        /// bag kept in the bank. In-memory loot items are retired without a database row.
        /// </summary>
        static bool TryResolveDeleteSlot(Player player, Identity slot, out Container page, out int placement, out Item item,
            out LootableDynel? loot)
        {
            loot = null;
            if (slot.Type != IdentityType.Backpack && slot.Type != IdentityType.Container)
            {
                placement = slot.Instance;
                return TryResolveOwnedSlot(player, slot, out page, out item);
            }

            if (player.Inventory.IsHydrated
                && InventoryMoveService.TryResolveSource(player, slot, out page, out placement, out item, out loot))
                return !item.Locked && item.InstanceId > 0;

            loot = null;
            page = null!; item = null!;
            int handle = InventoryMoveService.DecodeBackpackHandle(slot);
            placement = InventoryMoveService.DecodeBackpackSlot(slot);
            return slot.Type == IdentityType.Backpack && handle != 0 && player.Inventory.IsHydrated
                && player.Inventory.Bank.IsHydrated
                && player.Inventory.TryGetBackpackPageByHandle(handle, out page)
                && page.LinkedItem is { Locked: false } bag
                && player.Inventory.Bank.EnumerateSlots().Any(pair => ReferenceEquals(pair.Value, bag))
                && page.IsHydrated && (page.Flags & ContainerFlags.CanRemove) != 0
                && placement >= page.Offset && placement < page.Offset + page.Capacity
                && page.Content.TryGetValue(placement, out item!) && !item.Locked && item.InstanceId > 0;
        }

        /// <summary>Wear pages hold one item per slot; overflow items can only be deleted or moved into the inventory.</summary>
        static bool IsStackPage(Container page)
            => !page.Identity.Type.IsWearPage() && page.Identity.Type != IdentityType.OverflowWindow;

        static bool IsStackable(Item item)
            => item.Can(CanFlags.Stackable) && !InventoryMoveService.IsBagItem(item);

        public static bool TryResolveOwnedSlot(Player player, Identity slot, out Container page, out Item item)
        {
            page = null!; item = null!;
            if (!player.Inventory.IsHydrated) return false;
            page = slot.Type switch
            {
                IdentityType.Inventory => player.Inventory.Inventory,
                IdentityType.WeaponPage => player.Inventory.Equipment,
                IdentityType.ArmorPage => player.Inventory.Armor,
                IdentityType.ImplantPage => player.Inventory.Implant,
                IdentityType.SocialPage => player.Inventory.Social,
                IdentityType.BankByRef when player.Inventory.Bank.IsHydrated => player.Inventory.Bank,
                IdentityType.OverflowWindow => player.Inventory.Overflow,
                _ => null!
            };
            // Backpack actions have a separate packed handle/slot contract. Do not guess it here.
            return page != null && slot.Instance >= page.Offset && slot.Instance < page.Offset + page.Capacity
                && page.Content.TryGetValue(slot.Instance, out item!) && !item.Locked && item.InstanceId > 0;
        }

        // Resolve packed handles again under the persistence gate. The detached page can
        // still hold the very same stack after a trade or bank deposit.
        static bool IsCurrentStack(Player player, Identity slot, Container page, int placement, Item expected, int instance)
            => IsCurrent(page, placement, expected, instance)
                && (slot.Type != IdentityType.Backpack
                    || (TryResolveStackSlot(player, slot, out Container current, out int at, out Item occupant)
                        && ReferenceEquals(page, current) && placement == at && ReferenceEquals(expected, occupant)));

        static bool IsCurrent(Container page, int slot, Item expected, int instance)
            => !expected.Locked && expected.InstanceId == instance
                && page.Content.TryGetValue(slot, out Item? current) && ReferenceEquals(current, expected);

        internal bool TryCommit(Player player, IReadOnlyList<InventoryRowChange> changes,
            Func<bool> validate, Action publish, IReadOnlyList<StatRecord>? finalStats = null,
            IReadOnlyList<ItemInstanceRecord>? expectedSources = null,
            AORebirth.Interfaces.Persistence.Characters.WorldCorpseOpenClaim? worldCorpseOpen = null,
            Action? publishPreviouslyOpenedCorpse = null)
        {
            if (changes.Any(change => change.Item.InventoryExpiryUtc.HasValue && !change.Retired
                && (!change.Item.CanMoveTimedArmor(change.Container, player.Identity.Instance) || change.FinalCount != 1)))
                return false;
            bool committed = false;
            player.InvalidateOwnedItemCache();
            bool successful = false;
            try
            {
                _flush.WithExclusivePlayers(player, null, () =>
                {
                    if (player.Session?.State != SessionState.InPlay || player.IsPersistenceQuarantined || !validate()) return;
                    Container inventory = player.Inventory.Inventory;
                    if (inventory.HasReservations && changes.Any(change =>
                        change.Container == inventory.Identity && inventory.IsReserved(change.Placement)))
                        return;

                    PlayerInventory.InventoryDirtyFlush? pending = player.Inventory.TakeDirty();
                    int[] nanos = player.DrainDirtyUploadedNanos();
                    try
                    {
                        var inserts = (pending?.Inserts ?? []).ToDictionary(r => r.InstanceId);
                        var locations = (pending?.Updates ?? []).ToDictionary(r => r.InstanceId);
                        var stacks = new List<ItemStackUpdate>();
                        var qualities = new List<ItemQualityUpdate>();
                        if (changes.Select(c => c.Item.InstanceId).Distinct().Count() != changes.Count)
                            throw new InvalidOperationException("One mutation may write an instance only once.");
                        foreach (InventoryRowChange change in changes)
                        {
                            Item item = change.Item;
                            if (item.InstanceId <= 0 || change.FinalCount <= 0)
                                throw new InvalidOperationException("Invalid inventory mutation identity or count.");
                            inserts.Remove(item.InstanceId);
                            locations.Remove(item.InstanceId);
                            if (change.Retired && !item.IsPersisted) continue;
                            if (item.IsPersisted)
                            {
                                locations[item.InstanceId] = new ItemLocationUpdate(item.InstanceId,
                                    (int)change.Container.Type, change.Container.Instance, change.Placement);
                                if (change.FinalCount != item.StackCount)
                                    stacks.Add(new ItemStackUpdate(item.InstanceId, item.StackCount, change.FinalCount));
                                if (change.PreviousQuality > 0 && change.PreviousQuality != item.Quality)
                                    qualities.Add(new ItemQualityUpdate(item.InstanceId, change.PreviousQuality, item.Quality));
                            }
                            else inserts[item.InstanceId] = item.ToRecord(change.Container, change.Placement, change.FinalCount);
                        }
                        _persistence.Persist(new InventoryMutationBatch(player.Identity.Instance,
                            inserts.Values.ToArray(), locations.Values.ToArray(), stacks,
                            nanos)
                        {
                            ExpectedSources = expectedSources ?? [],
                            FinalStats = finalStats ?? [],
                            WorldCorpseOpen = worldCorpseOpen,
                            Qualities = qualities,
                            EmptyContainersBeforeRetire = changes.Where(change => change.Retired
                                && InventoryMoveService.IsBagItem(change.Item)).Select(change => change.Item.InstanceId).ToArray()
                        });
                        committed = true;
                        pending?.MarkNewlyPersisted();
                        if (finalStats is { Count: > 0 } && (worldCorpseOpen != null || finalStats.Any(s => s.StatId == (int)CharacterStat.VP)))
                        {
                            // A checkpoint already queued before this atomic currency award cannot overwrite it.
                            player.SaveState.MarkCommitted(player.SaveState.NextSequence(), finalStats, null);
                            player.SaveState.MarkDirty();
                        }
                        foreach (InventoryRowChange change in changes)
                            if (!change.Retired) change.Item.IsPersisted = true;
                        publish();
                        successful = true;
                    }
                    catch (DatabaseCommitOutcomeUnknownException)
                    {
                        player.QuarantinePersistence();
                        throw;
                    }
                    catch
                    {
                        if (!committed)
                        {
                            if (pending != null) player.Inventory.RestoreDirty(pending);
                            player.RestoreDirtyUploadedNanos(nanos);
                        }
                        throw;
                    }
                });
            }
            catch (AORebirth.Interfaces.Persistence.Characters.WorldCorpseAlreadyOpenedException)
                when (publishPreviouslyOpenedCorpse != null)
            {
                _flush.NotifyDirty(player);
                publishPreviouslyOpenedCorpse();
                return true;
            }
            catch (Exception exception)
            {
                if (committed || exception is DatabaseCommitOutcomeUnknownException || player.IsPersistenceQuarantined)
                {
                    player.QuarantinePersistence();
                    player.Session?.Close();
                }
                else _flush.NotifyDirty(player);
                _logger.Error(exception, "Inventory action failed; no success acknowledgement was sent.");
            }
            return successful;
        }
    }

    /// <param name="PreviousQuality">The stored QL of a persisted <paramref name="Item"/> that replaces it in place at a new QL; 0 otherwise.</param>
    internal sealed record InventoryRowChange(Item Item, Identity Container, int Placement, int FinalCount, bool Retired = false,
        int PreviousQuality = 0);
}
