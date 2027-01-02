namespace ZoneEngine_New.Core.Inventory
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;

    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Logging;
    using ZoneEngine_New.Core.Network;
    using ZoneEngine_New.Core.Playfield;

    /// <summary>
    /// Authoritative ClientMoveItemToInventory, ClientContainerAddItem, and delayed equip/unequip.
    /// </summary>
    public sealed class InventoryMoveService
    {
        const int DefaultEquipDelay = 20;

        const int TemplateActionCount = 1;

        private readonly object _gate = new();
        private readonly Dictionary<int, PendingEquip> _pending = new();
        private readonly IZoneLogger _logger;
        private readonly InventoryActionService _actions;

        public InventoryMoveService(IZoneLogger logger, InventoryFlushService flush, InventoryActionService actions)
        {
            ArgumentNullException.ThrowIfNull(logger);
            ArgumentNullException.ThrowIfNull(flush);
            _logger = logger;
            _actions = actions ?? throw new ArgumentNullException(nameof(actions));
        }

        public void CancelPending(int characterId)
        {
            PendingEquip? pending;
            lock (_gate)
            {
                if (!_pending.Remove(characterId, out pending))
                    return;
            }

            SetMoveLock(pending, false);
        }

        public bool HasPending(int characterId)
        {
            lock (_gate)
                return _pending.ContainsKey(characterId);
        }

        public void Tick(Playfield playfield, double deltaTime)
        {
            ArgumentNullException.ThrowIfNull(playfield);
            if (deltaTime <= 0)
                return;

            // Lists only when something is pending: this runs every tick on every playfield.
            List<PendingEquip>? due = null;
            List<PendingEquip>? stale = null;
            lock (_gate)
            {
                if (_pending.Count == 0)
                    return;

                List<int>? remove = null;
                foreach (KeyValuePair<int, PendingEquip> pair in _pending)
                {
                    PendingEquip pending = pair.Value;
                    if (!ReferenceEquals(pending.OriginPlayfield, playfield))
                        continue;

                    if (!ReferenceEquals(pending.Player.Playfield, playfield))
                    {
                        (stale ??= []).Add(pending);
                        (remove ??= []).Add(pair.Key);
                        continue;
                    }

                    pending.RemainingSeconds -= deltaTime;
                    if (pending.RemainingSeconds > 0 || pending.Player.SaveState.ProgressionPending)
                        continue;

                    (due ??= []).Add(pending);
                    (remove ??= []).Add(pair.Key);
                }

                if (remove != null)
                    foreach (int id in remove)
                        _pending.Remove(id);
            }

            if (stale != null)
                foreach (PendingEquip pending in stale)
                    SetMoveLock(pending, false);

            if (due != null)
                foreach (PendingEquip pending in due)
                    CompletePending(pending);
        }

        internal void ToggleTimedArmor(Player player, Identity source, Item item)
        {
            if (!item.IsTimedArmor || source.Type is not (IdentityType.Inventory or IdentityType.ArmorPage))
                return;
            Container armor = player.Inventory.Armor;
            int destination = source.Type == IdentityType.ArmorPage
                ? player.Inventory.Inventory.FindFreeSlot()
                : Enumerable.Range(armor.Offset, armor.Capacity)
                    .FirstOrDefault(slot => FitsWearSlot(item, armor, slot) && !armor.IsReserved(slot), -1);
            if (destination >= 0)
                Handle(player, new ClientMoveItemToInventoryMessage { SourceContainer = source, TargetPlacement = destination });
        }

        internal static void OnArmorExpired(Player player, Item item, int slot)
        {
            SendUnequipCharacterAction(player, slot);
            AnnounceWearTemplateAction(player, item, IdentityType.ArmorPage, slot, TemplateActionType.Remove);
            player.RebaseDeferringAppearance();
            player.OnEquipmentChanged(new EquipSlot(IdentityType.ArmorPage, slot));
            player.AnnounceDeferredAppearance();
        }

        public void Handle(Player player, ClientMoveItemToInventoryMessage message)
        {
            ArgumentNullException.ThrowIfNull(player);
            ArgumentNullException.ThrowIfNull(message);
            Chest? chest = FindChestSource(player, message.SourceContainer);
            if (chest != null)
            {
                lock (player.PersistenceGate)
                    lock (chest.LootGate) HandleMove(player, message);
                return;
            }
            HandleMove(player, message);
        }

        void HandleMove(Player player, ClientMoveItemToInventoryMessage message)
        {
            if (!player.Inventory.IsHydrated || player.Session == null || player.Playfield == null)
                return;

            if (IsBlockedByPending(player, message))
            {
                _logger.Warn(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "ClientMoveItemToInventory rejected during pending equip char={0} source={1} target={2}",
                        player.Identity.Instance,
                        message.SourceContainer,
                        message.TargetPlacement));
                return;
            }

            if (!TryResolveSource(
                    player,
                    message.SourceContainer,
                    out Container sourcePage,
                    out int sourceSlot,
                    out Item item,
                    out LootableDynel? lootSource, allowTimedArmor: true))
            {
                return;
            }

            bool sourceIsWear = sourcePage.Identity.Type.IsWearPage();
            if (!player.Inventory.TryResolveTargetSlot(
                    message.TargetPlacement,
                    out Container destPage,
                    out int destSlot,
                    out bool destIsWear))
            {
                _logger.Warn(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "ClientMoveItemToInventory unresolved target char={0} target={1}",
                        player.Identity.Instance,
                        message.TargetPlacement));
                return;
            }

            // From overflow an item can only go into the inventory: no equipping, banking or bagging it straight from there.
            if (sourcePage.Identity.Type == IdentityType.OverflowWindow && !ReferenceEquals(destPage, player.Inventory.Inventory))
                return;

            destPage.Content.TryGetValue(destSlot, out Item? destOccupant);
            if (destOccupant != null && destOccupant.Locked)
                return;
            // Loot never swaps: the occupant would be put into the corpse or chest.
            if (lootSource != null && destOccupant != null)
                return;

            // Occupied wear or unequip-onto-occupied bag is a swap. Bag-to-bag stays empty-only.
            if (destOccupant != null && !destIsWear && !sourceIsWear)
                return;

            // Equipping from inside a bag swaps the worn item into that bag slot; a worn bag may not go there.
            if (WouldNestBag(sourcePage, sourceSlot, destPage, destSlot, item, destOccupant))
                return;

            bool touchesEquipment = sourceIsWear || destIsWear;
            if (touchesEquipment)
            {
                TryBeginEquipmentMove(
                    player,
                    message.SourceContainer,
                    player.Identity,
                    sourcePage,
                    sourceSlot,
                    destPage,
                    destSlot,
                    item,
                    destOccupant,
                    lootSource);
                return;
            }

            if (!ApplyMove(player, sourcePage, sourceSlot, destPage, destSlot, item, lootSource))
                return;

            // Original chest takes 1105/1106 and 1141/1142 echo the automatic bag marker (0x6F).
            // Ownership still uses the resolved physical slot, committed by ApplyMove above.
            int acknowledgementPlacement = lootSource is Chest && message.TargetPlacement == 0x6F
                ? message.TargetPlacement : destSlot;
            SendAck(player, message.SourceContainer, player.Identity, acknowledgementPlacement);
        }

        public void Handle(Player player, ClientContainerAddItemMessage message)
        {
            ArgumentNullException.ThrowIfNull(player);
            ArgumentNullException.ThrowIfNull(message);

            if (!player.Inventory.IsHydrated || player.Session == null || player.Playfield == null)
                return;

            if (!TryResolveAddSource(
                    player,
                    message.Source,
                    out Container sourcePage,
                    out int sourceSlot,
                    out Item item))
                return;

            if (player.Inventory.IsLockedForTransfer(item))
                return;

            if (!TryResolveAddTarget(player, message.Target, out Container destPage))
                return;

            // A bag goes into the bank but never into another bag.
            if (IsBagItem(item) && !ReferenceEquals(destPage, player.Inventory.Bank))
                return;

            if (ReferenceEquals(sourcePage, destPage))
                return;

            if ((destPage.Flags & ContainerFlags.CanAdd) == 0)
                return;

            int destSlot = destPage.FindFreeSlot();
            if (destSlot < 0)
                return;

            if (sourcePage.Identity.Type.IsWearPage())
            {
                TryBeginEquipmentMove(
                    player,
                    message.Source,
                    message.Target,
                    sourcePage,
                    sourceSlot,
                    destPage,
                    destSlot,
                    item,
                    destOccupant: null,
                    lootSource: null);
                return;
            }

            if (!ApplyMove(player, sourcePage, sourceSlot, destPage, destSlot, item, lootSource: null))
                return;

            SendAck(player, message.Source, message.Target, destSlot);
        }

        void TryBeginEquipmentMove(
            Player player,
            Identity ackSource,
            Identity ackTarget,
            Container sourcePage,
            int sourceSlot,
            Container destPage,
            int destSlot,
            Item item,
            Item? destOccupant,
            LootableDynel? lootSource)
        {
            if (HasPending(player.Identity.Instance)
                || player.Playfield?.GetService<ItemUseService>()?.HasPending(player.Identity.Instance) == true)
                return;

            bool destIsWear = destPage.Identity.Type.IsWearPage();
            bool sourceIsWear = sourcePage.Identity.Type.IsWearPage();
            if (destIsWear && !MeetsEquipRequirements(player, item, destPage, destSlot, destOccupant))
            {
                LogEquipRefused(player, item, destPage, destSlot);
                return;
            }

            if (sourceIsWear
                && destOccupant != null
                && !MeetsEquipRequirements(player, destOccupant, sourcePage, sourceSlot, item))
            {
                LogEquipRefused(player, destOccupant, sourcePage, sourceSlot);
                return;
            }

            if (!MeetsWeaponHandPairing(player, item, destPage, destSlot, sourcePage, sourceSlot))
                return;

            // Social clothing takes the default delay going on and coming off; an item going onto another wear page
            // always takes its own.
            double delaySeconds = ResolveEquipDelaySeconds(item, IsSocialMove(sourcePage, destPage));
            if (destOccupant != null)
                delaySeconds += ResolveEquipDelaySeconds(destOccupant, IsSocialMove(destPage, sourcePage));

            var pending = new PendingEquip(
                player,
                ackSource,
                ackTarget,
                sourcePage,
                sourceSlot,
                destPage,
                destSlot,
                item,
                destOccupant,
                lootSource,
                delaySeconds,
                destSlot);

            if (delaySeconds <= 0)
            {
                CompletePending(pending);
                return;
            }

            SetMoveLock(pending, true);
            lock (_gate)
            {
                if (_pending.TryAdd(player.Identity.Instance, pending))
                    return;
            }

            SetMoveLock(pending, false);
        }

        static bool TryResolveAddSource(
            Player player,
            Identity source,
            out Container page,
            out int slot,
            out Item item)
        {
            page = null!;
            slot = -1;
            item = null!;

            if (source.Type == IdentityType.Backpack || source.Type == IdentityType.Container)
                return TryResolveOwnedBackpackSource(player, source, out page, out slot, out item);

            if (!player.Inventory.TryGetItem(source.Type, source.Instance, out item))
                return false;

            if (player.Inventory.IsLockedForTransfer(item))
                return false;

            slot = source.Instance;
            page = source.Type switch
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

            return page != null && (page.Flags & ContainerFlags.CanRemove) != 0;
        }

        static bool TryResolveOwnedBackpackSource(
            Player player,
            Identity source,
            out Container page,
            out int slot,
            out Item item)
        {
            page = null!;
            slot = DecodeBackpackSlot(source);
            item = null!;

            // A bag is only ever named by the handle the server gave the client for it. A packet without one is refused.
            int handle = DecodeBackpackHandle(source);
            if (handle != 0 && player.Inventory.TryGetOwnedBackpackPageByHandle(handle, out page))
                return TryReadRemovableSlot(page, slot, out item);

            return false;
        }

        static bool TryReadRemovableSlot(Container page, int slot, out Item item)
        {
            item = null!;
            if ((page.Flags & ContainerFlags.CanRemove) == 0)
                return false;

            return page.Content.TryGetValue(slot, out item!) && !item.Locked;
        }

        static bool TryResolveAddTarget(Player player, Identity target, out Container destPage)
        {
            destPage = null!;

            if (target.Type == IdentityType.Container)
                return player.Inventory.TryGetOwnedBackpackPage(target, out destPage);

            if (target.Type != IdentityType.Bank && target.Type != IdentityType.BankByRef)
                return false;

            if (target.Instance != player.Identity.Instance)
                return false;

            if (!player.Inventory.Bank.IsHydrated)
                return false;

            destPage = player.Inventory.Bank;
            return true;
        }

        /// <summary>
        /// A bag would land inside a bag: the moved item into a bag page, or the swapped-out occupant back into the
        /// bag page the moved item came from.
        /// </summary>
        static bool WouldNestBag(Container sourcePage, int sourceSlot, Container destPage, int destSlot, Item item,
            Item? destOccupant)
        {
            if (ReferenceEquals(sourcePage, destPage) && sourceSlot == destSlot)
                return false;
            return (IsBagPage(destPage) && IsBagItem(item))
                || (destOccupant != null && IsBagPage(sourcePage) && IsBagItem(destOccupant));
        }

        static bool IsBagPage(Container page) => (page.Flags & ContainerFlags.Backpack) != 0;

        public static bool IsBagItem(Item item)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (item.Identity.Type == IdentityType.Container)
                return true;

            return item.Definition != null && item.Definition.ItemType == (int)IdentityType.Backpack;
        }

        bool IsBlockedByPending(Player player, ClientMoveItemToInventoryMessage message)
        {
            lock (_gate)
            {
                if (!_pending.TryGetValue(player.Identity.Instance, out PendingEquip? pending))
                    return false;

                if (message.SourceContainer.Type == IdentityType.Backpack
                    || message.SourceContainer.Type == IdentityType.Container)
                {
                    int handle = DecodeBackpackHandle(message.SourceContainer);
                    int slot = DecodeBackpackSlot(message.SourceContainer);
                    if (pending.SourcePage.InventoryHandle == handle && pending.SourceSlot == slot)
                        return true;
                }
                else if (message.SourceContainer.Type == pending.SourcePage.Identity.Type
                    && message.SourceContainer.Instance == pending.SourceSlot)
                {
                    return true;
                }

                if (pending.LockedInstanceId > 0
                    && TryPeekSourceInstance(player, message.SourceContainer, out int instanceId)
                    && instanceId == pending.LockedInstanceId)
                {
                    return true;
                }

                if (player.Inventory.TryResolveTargetSlot(
                        message.TargetPlacement,
                        out Container destPage,
                        out int destSlot,
                        out _))
                {
                    if (ReferenceEquals(destPage, pending.DestPage) && destSlot == pending.DestSlot)
                        return true;
                    if (ReferenceEquals(destPage, pending.SourcePage) && destSlot == pending.SourceSlot)
                        return true;
                }

                return false;
            }
        }

        static bool TryPeekSourceInstance(Player player, Identity source, out int instanceId)
        {
            instanceId = 0;
            if (!TryResolveSource(player, source, out _, out _, out Item item, out _))
                return false;

            instanceId = item.InstanceId;
            return instanceId > 0;
        }

        internal static bool TryResolveSource(
            Player player,
            Identity source,
            out Container page,
            out int slot,
            out Item item,
            out LootableDynel? lootSource,
            bool allowTimedArmor = false)
        {
            page = null!;
            slot = -1;
            item = null!;
            lootSource = null;

            if (source.Type == IdentityType.Backpack || source.Type == IdentityType.Container)
            {
                if (TryResolveOwnedBackpackSource(player, source, out page, out slot, out item))
                    return true;

                if (source.Type != IdentityType.Backpack)
                    return false;

                int handle = DecodeBackpackHandle(source);
                slot = DecodeBackpackSlot(source);

                LootableDynel? lootable = FindOpenLootByHandle(player, handle);
                if (lootable == null || (lootable.Loot.Flags & ContainerFlags.CanRemove) == 0)
                    return false;

                page = lootable.Loot;
                lootSource = lootable;
                return page.Content.TryGetValue(slot, out item!) && !item.Locked
                    && (lootable is not Chest chest || chest.CanDistribute(item));
            }

            if (!player.Inventory.TryGetItem(source.Type, source.Instance, out item))
                return false;

            if (player.Inventory.IsLockedForTransfer(item)
                && (!allowTimedArmor || item.Locked || !item.IsTimedArmor || item.IsExpiredInInventory(DateTime.UtcNow)))
                return false;

            slot = source.Instance;
            page = source.Type switch
            {
                IdentityType.Inventory => player.Inventory.Inventory,
                IdentityType.WeaponPage => player.Inventory.Equipment,
                IdentityType.ArmorPage => player.Inventory.Armor,
                IdentityType.ImplantPage => player.Inventory.Implant,
                IdentityType.SocialPage => player.Inventory.Social,
                IdentityType.OverflowWindow => player.Inventory.Overflow,
                IdentityType.BankByRef => player.Inventory.Bank,
                _ => null!
            };

            return page != null && (page.Flags & ContainerFlags.CanRemove) != 0;
        }

        internal static Chest? FindChestSource(Player player, Identity source)
        {
            if (source.Type != IdentityType.Backpack || player.Playfield == null)
                return null;
            int handle = DecodeBackpackHandle(source);
            if (handle == 0)
                return null;
            return FindOpenLootByHandle(player, handle) as Chest;
        }

        /// <summary>
        /// The loot this player has open under <paramref name="handle"/>, a handle from their own pool (shared with their
        /// bags, so it cannot also name a bag). Loot they closed, that despawned, or that someone else now has open is null.
        /// </summary>
        internal static LootableDynel? FindOpenLootByHandle(Player player, int handle)
        {
            if (handle == 0 || player.Playfield == null
                || !player.Inventory.TryGetLootByHandle(handle, out Identity lootIdentity))
                return null;
            DynelRegistry? registry = player.Playfield.GetService<DynelRegistry>();
            if (registry == null || !registry.TryGet(lootIdentity, out Dynel? dynel)
                || dynel is not LootableDynel lootable
                || lootable is Corpse { DurableId: > 0, IsExpired: true }
                || lootable.OpenerIdentity != player.Identity
                || lootable.InventoryHandle != handle)
                return null;
            return lootable;
        }

        void CompletePending(PendingEquip pending)
        {
            if (pending.LootSource is Chest chest)
            {
                lock (pending.Player.PersistenceGate)
                    lock (chest.LootGate) CompletePendingCore(pending);
                return;
            }
            CompletePendingCore(pending);
        }

        void CompletePendingCore(PendingEquip pending)
        {
            SetMoveLock(pending, false);

            Player player = pending.Player;
            if (!player.Inventory.IsHydrated
                || player.IsDead
                || player.Session == null
                || !ReferenceEquals(player.Playfield, pending.OriginPlayfield))
                return;

            if (!pending.SourcePage.Content.TryGetValue(pending.SourceSlot, out Item? current)
                || !ReferenceEquals(current, pending.Item))
            {
                _logger.Warn(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Pending equip aborted; source changed char={0} slot={1}",
                        player.Identity.Instance,
                        pending.SourceSlot));
                return;
            }

            // The occupant of the destination was requirement-checked when the move began, and an
            // empty destination carries no lock. Anything that arrived since (trade return, trade
            // delivery, shop purchase, loot) would otherwise be swapped onto a wear page unchecked.
            Item? occupant = pending.DestPage.Content.GetValueOrDefault(pending.DestSlot);
            if (!ReferenceEquals(occupant, pending.SwappedItem))
            {
                _logger.Warn(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Pending equip aborted; destination changed char={0} slot={1}",
                        player.Identity.Instance,
                        pending.DestSlot));
                return;
            }

            if (!ApplyMove(
                    player,
                    pending.SourcePage,
                    pending.SourceSlot,
                    pending.DestPage,
                    pending.DestSlot,
                    pending.Item,
                    pending.LootSource))
            {
                return;
            }

            // Equipping passed its ToWield/ToWear checks here, so a held-off item works again.
            pending.Item.PlayshiftSuppressed = false;

            // Live finish order (surgery-clinic + pants captures):
            // unequip CharacterAction/TemplateAction → ContainerAddItem → equip CharacterAction/TemplateAction.
            // TemplateAction Unequip/Equip; Placement=(WearPage:absoluteSlot); cell-announced. A changed look follows
            // as AppearanceUpdate after the item has moved (social capture 2026-10-06T18:12:50Z): sent before the
            // ContainerAddItem, the client rebuilt the look from the old slots and the meshes did not change.
            SendUnequipActions(player, pending);
            player.RebaseDeferringAppearance();
            ApplyWearCastNanos(player, pending);
            SendAck(player, pending.AckSource, pending.AckTarget, pending.AckTargetPlacement);
            SendEquipActions(player, pending);
            NotifyEquipmentChanged(player, pending);
            player.AnnounceDeferredAppearance();

            if (pending.DestPage.Identity.Type == IdentityType.ArmorPage && IsLevelingItem(pending.Item)
                && RescaleLevelingArmor(player))
                player.Rebase();
        }

        /// <summary>
        /// Weapon, armor and implant moves carry the equip / unequip CharacterAction and the wear TemplateAction. A social
        /// move carries neither: live answers it with ContainerAddItem alone, then AppearanceUpdate (capture
        /// 2026-10-06T18:12:48Z). The client applies an item's modifiers on those actions, so sending them for social
        /// clothing made its stats come and go client-side.
        /// </summary>
        static bool SendsWearActions(Container page)
            => page.Identity.Type.IsWearPage() && page.Identity.Type != IdentityType.SocialPage;

        /// <summary>
        /// A social right / left hand weapon: live sends the Equip / unequip CharacterAction with the social placement and
        /// nothing else (no TemplateAction, no AppearanceUpdate); the client mounts the weapon and its stance itself.
        /// Equipping one is preceded by StopFight (capture 2026-10-06T20:20:27Z).
        /// </summary>
        static bool IsSocialHand(Container page, int slot) => PlayerInventory.TryGetSocialHand(page, slot, out _);

        /// <summary>
        /// Social hand equip: a WeaponItemFullUpdate under a fresh weapon-instance id, StopFight (live), then the Equip
        /// action naming that instance with the social placement, so the client mounts the weapon and its stance.
        /// </summary>
        static void SendSocialWeaponEquip(Player player, Item item, Container page, int slot, bool stopFight)
        {
            if (!PlayerInventory.TryGetSocialHand(page, slot, out _))
                return;

            WeaponItemFullUpdateMessage? wifu = player.BuildSocialWeaponItemFullUpdate(item, slot);
            if (wifu != null)
                player.SendOwnWeaponInstance(item, wifu);
            if (stopFight)
                SendSocialWeaponStopFight(player);
            SendEquipCharacterAction(player, wifu?.Identity ?? ResolveEquipTarget(item), slot);
        }

        static void SendSocialWeaponStopFight(Player player)
        {
            // Live: N3 flag byte 0, Unknown1 1 (capture 2026-10-06T20:20:27Z).
            var stop = new StopFightMessage { Identity = player.Identity, Unknown = 0, Unknown1 = 1 };
            if (player.FightingTarget.Instance != 0)
            {
                player.Cell?.Announce(stop);
                player.SetFightingTarget(Identity.None);
            }
            else
            {
                player.Session?.Send(stop);
            }
        }

        static void SendUnequipActions(Player player, PendingEquip pending)
        {
            if (SendsWearActions(pending.SourcePage))
            {
                SendUnequipCharacterAction(player, pending.SourceSlot);
                AnnounceWearTemplateAction(
                    player,
                    pending.Item,
                    pending.SourcePage.Identity.Type,
                    pending.SourceSlot,
                    TemplateActionType.Remove);
            }
            else if (IsSocialHand(pending.SourcePage, pending.SourceSlot))
            {
                SendUnequipCharacterAction(player, pending.SourceSlot);
            }

            if (pending.SwappedItem != null && IsSocialHand(pending.DestPage, pending.DestSlot))
                SendUnequipCharacterAction(player, pending.DestSlot);

            if (pending.SwappedItem != null && SendsWearActions(pending.DestPage))
            {
                SendUnequipCharacterAction(player, pending.DestSlot);
                AnnounceWearTemplateAction(
                    player,
                    pending.SwappedItem,
                    pending.DestPage.Identity.Type,
                    pending.DestSlot,
                    TemplateActionType.Remove);
            }
        }

        static void SendEquipActions(Player player, PendingEquip pending)
        {
            if (IsSocialHand(pending.DestPage, pending.DestSlot))
                SendSocialWeaponEquip(player, pending.Item, pending.DestPage, pending.DestSlot, stopFight: true);

            if (pending.SwappedItem != null && IsSocialHand(pending.SourcePage, pending.SourceSlot))
                SendSocialWeaponEquip(player, pending.SwappedItem, pending.SourcePage, pending.SourceSlot, stopFight: false);

            if (SendsWearActions(pending.DestPage))
            {
                SendEquipCharacterAction(player, pending.Item, pending.DestSlot);
                AnnounceWearTemplateAction(
                    player,
                    pending.Item,
                    pending.DestPage.Identity.Type,
                    pending.DestSlot,
                    TemplateActionType.Wear);
            }

            // Wear→wear swap: the vacated source slot now holds the swapped item.
            if (pending.SwappedItem != null && SendsWearActions(pending.SourcePage))
            {
                SendEquipCharacterAction(player, pending.SwappedItem, pending.SourceSlot);
                AnnounceWearTemplateAction(
                    player,
                    pending.SwappedItem,
                    pending.SourcePage.Identity.Type,
                    pending.SourceSlot,
                    TemplateActionType.Wear);
            }
        }

        static void SendUnequipCharacterAction(Player player, int slot)
        {
            player.Session?.Send(
                new CharacterActionMessage
                {
                    Identity = player.Identity,
                    Unknown = 0,
                    Action = CharacterActionType.Unknown3,
                    Unknown1 = 0,
                    Target = Identity.None,
                    Parameter1 = 0,
                    Parameter2 = slot,
                    Unknown2 = 0
                });
        }

        static void SendEquipCharacterAction(Player player, Item item, int slot)
            => SendEquipCharacterAction(player, ResolveEquipTarget(item), slot);

        static void SendEquipCharacterAction(Player player, Identity target, int slot)
        {
            player.Session?.Send(
                new CharacterActionMessage
                {
                    Identity = player.Identity,
                    Unknown = 0,
                    Action = CharacterActionType.Equip,
                    Unknown1 = 0,
                    Target = target,
                    Parameter1 = 0,
                    Parameter2 = slot,
                    Unknown2 = 0
                });
        }

        static void AnnounceWearTemplateAction(
            Player player,
            Item item,
            IdentityType wearPage,
            int slot,
            TemplateActionType action)
        {
            player.Cell?.Announce(
                new TemplateActionMessage
                {
                    Identity = player.Identity,
                    Unknown = 0,
                    ItemLowId = item.LowId,
                    ItemHighId = item.HighId,
                    Quality = item.Quality,
                    Count = TemplateActionCount,
                    Action = action,
                    Placement = new Identity { Type = wearPage, Instance = slot },
                    Unknown3 = 0,
                    Unknown4 = 0
                });
        }

        /// <summary>
        /// Live Equip Target is the item wire identity (e.g. armor instance type 51022 / 0xC74E).
        /// Prefer the assigned occupancy identity; fall back to catalog type + InstanceId.
        /// </summary>
        static Identity ResolveEquipTarget(Item item)
        {
            if (item.Identity.Type != IdentityType.None && item.Identity.Instance != 0)
                return item.Identity;

            int type = item.ResolvedItemType;
            if (type != 0 && item.InstanceId > 0)
                return new Identity { Type = (IdentityType)type, Instance = item.InstanceId };

            return item.Identity;
        }

        static void ApplyWearCastNanos(Player player, PendingEquip pending)
        {
            Playfield? playfield = player.Playfield;
            if (playfield == null)
                return;

            IItemBuilder? items = playfield.GetService<IItemBuilder>();
            IInventoryRepository? inventory = playfield.GetService<IInventoryRepository>();
            if (items == null || inventory == null)
                return;

            // Social clothing is cosmetic and runs no wear effects.
            if (pending.DestPage.Identity.Type.IsWearPage() && pending.DestPage.Identity.Type != IdentityType.SocialPage)
                WearCastNano.ApplyItem(
                    player,
                    pending.Item,
                    includeWield: pending.DestPage.Identity.Type == IdentityType.WeaponPage,
                    items,
                    inventory);

            if (pending.SwappedItem != null && pending.SourcePage.Identity.Type.IsWearPage()
                && pending.SourcePage.Identity.Type != IdentityType.SocialPage)
                WearCastNano.ApplyItem(
                    player,
                    pending.SwappedItem,
                    includeWield: pending.SourcePage.Identity.Type == IdentityType.WeaponPage,
                    items,
                    inventory);
        }

        static void NotifyEquipmentChanged(Player player, PendingEquip pending)
        {
            if (pending.SourcePage.Identity.Type.IsWearPage())
                player.OnEquipmentChanged(new EquipSlot(pending.SourcePage.Identity.Type, pending.SourceSlot));

            if (pending.DestPage.Identity.Type.IsWearPage()
                && (pending.SourcePage.Identity.Type != pending.DestPage.Identity.Type
                    || pending.SourceSlot != pending.DestSlot))
                player.OnEquipmentChanged(new EquipSlot(pending.DestPage.Identity.Type, pending.DestSlot));
        }

        /// <summary>
        /// MoreFlags bit 11: a leveling item. Every item carrying it is a QL1/QL200 armor pair (Living Cyber Armor, Zenith
        /// Commando, Captain Anarchy Turbo, ...); Living Cyber Armor's description says it levels up with its wearer.
        /// </summary>
        const int LevelingItemMoreFlag = 0x800;

        internal static bool IsLevelingItem(Item item) => (item.GetStat(CharacterStat.MoreFlags) & LevelingItemMoreFlag) != 0;

        /// <summary>
        /// Brings worn leveling armor to the wearer's level, within its template's QL range (after an equip and on
        /// level-up). The instance keeps its id and slot; only its QL changes, and the client sees an unequip at the old
        /// QL followed by an equip at the new one. True when any piece changed; the caller rebases.
        /// </summary>
        public bool RescaleLevelingArmor(Player player)
        {
            ArgumentNullException.ThrowIfNull(player);
            if (player.Session == null)
                return false;

            Container page = player.Inventory.Armor;
            bool changed = false;
            foreach (LevelingArmorChange change in PlanLevelingArmor(player, player.Stats.GetOrOne(CharacterStat.Level)))
            {
                bool committed = _actions.TryCommit(player,
                    [new InventoryRowChange(change.Rescaled, page.Identity, change.Slot, change.Rescaled.StackCount,
                        PreviousQuality: change.Current.Quality)],
                    () => !change.Current.Locked && ReferenceEquals(page.Content.GetValueOrDefault(change.Slot), change.Current),
                    () => ReplaceLevelingArmor(page, change));
                if (!committed)
                    continue;

                AnnounceLevelingArmor(player, change);
                changed = true;
            }

            return changed;
        }

        internal readonly record struct LevelingArmorChange(int Slot, Item Current, Item Rescaled);

        internal static LevelingArmorChange[] PlanLevelingArmor(Player player, int level, IItemBuilder? items = null)
        {
            items ??= player.Playfield?.GetService<IItemBuilder>();
            if (items == null || !player.Inventory.IsHydrated)
                return [];

            return PlanLevelingArmor(player.Inventory.Armor.Content.Where(slot => !slot.Value.Locked), level, items);
        }

        internal static LevelingArmorChange[] PlanLevelingArmor(IEnumerable<KeyValuePair<int, Item>> slots, int level,
            IItemBuilder items)
        {
            var changes = new List<LevelingArmorChange>();
            foreach ((int slot, Item current) in slots)
            {
                if (!IsLevelingItem(current) || current.InstanceId <= 0 || current.Quality == level)
                    continue;

                Item rescaled = items.Create(current.LowId, current.HighId, level, current.Source, current.StackCount,
                    current.InstanceId, current.Identity);
                if (rescaled.Quality == current.Quality)
                    continue;
                rescaled.IsPersisted = current.IsPersisted;
                rescaled.PlayshiftSuppressed = current.PlayshiftSuppressed;
                changes.Add(new LevelingArmorChange(slot, current, rescaled));
            }
            return changes.ToArray();
        }

        internal static void PublishLevelingArmor(Player player, IReadOnlyList<LevelingArmorChange> changes, bool recovering)
        {
            Container page = player.Inventory.Armor;
            if (changes.Count > 0)
                player.InvalidateOwnedItemCache();
            foreach (LevelingArmorChange change in changes)
            {
                ReplaceLevelingArmor(page, change);
                if (!recovering)
                    AnnounceLevelingArmor(player, change);
            }
        }

        static void ReplaceLevelingArmor(Container page, LevelingArmorChange change)
        {
            if (!ReferenceEquals(page.Content.GetValueOrDefault(change.Slot), change.Current))
                throw new InvalidOperationException("Leveling armor slot changed.");
            page.Content.Remove(change.Slot);
            if (!page.Add(change.Slot, change.Rescaled))
                throw new InvalidOperationException("Leveling armor slot changed.");
        }

        static void AnnounceLevelingArmor(Player player, LevelingArmorChange change)
        {
            SendUnequipCharacterAction(player, change.Slot);
            AnnounceWearTemplateAction(player, change.Current, player.Inventory.Armor.Identity.Type, change.Slot, TemplateActionType.Remove);
            SendEquipCharacterAction(player, change.Rescaled, change.Slot);
            AnnounceWearTemplateAction(player, change.Rescaled, player.Inventory.Armor.Identity.Type, change.Slot, TemplateActionType.Wear);
            player.Logger.Info(string.Format(CultureInfo.InvariantCulture,
                "Leveling armor char={0} instance={1} {2} ql{3} -> ql{4}",
                player.Identity.Instance, change.Current.InstanceId, change.Current.Name, change.Current.Quality, change.Rescaled.Quality));
        }

        bool ApplyMove(
            Player player,
            Container sourcePage,
            int sourceSlot,
            Container destPage,
            int destSlot,
            Item item,
            LootableDynel? lootSource)
        {
            if (lootSource is Chest chest)
            {
                lock (player.PersistenceGate)
                    lock (chest.LootGate)
                        return chest.CanTransferLoot(player) && chest.CanDistribute(item)
                            && ApplyMoveCore(player, sourcePage, sourceSlot, destPage, destSlot, item, lootSource);
            }
            return ApplyMoveCore(player, sourcePage, sourceSlot, destPage, destSlot, item, lootSource);
        }

        bool ApplyMoveCore(Player player, Container sourcePage, int sourceSlot, Container destPage, int destSlot,
            Item item, LootableDynel? lootSource)
        {
            Item? existingDest = destPage.Content.GetValueOrDefault(destSlot);
            // Both directions of a swap stay within the same character and retain the original instance.
            bool Disallowed(Item? moving) => moving?.InventoryExpiryUtc.HasValue == true
                && (!moving.CanMoveTimedArmor(sourcePage.Identity, player.Identity.Instance)
                    || !moving.CanMoveTimedArmor(destPage.Identity, player.Identity.Instance));
            if (Disallowed(item) || Disallowed(existingDest))
                return false;
            if (lootSource != null && existingDest != null)
                return false;
            if (ReferenceEquals(sourcePage, destPage) && sourceSlot == destSlot)
                return true;
            if (WouldNestBag(sourcePage, sourceSlot, destPage, destSlot, item, existingDest))
                return false;
            player.InvalidateOwnedItemCache();
            if (sourceSlot < sourcePage.Offset || sourceSlot >= sourcePage.Offset + sourcePage.Capacity
                || destSlot < destPage.Offset || destSlot >= destPage.Offset + destPage.Capacity
                || destPage.Identity.Type == IdentityType.OverflowWindow)
                return false;
            // Overflow items only move into the inventory, never swap with what is there.
            if (sourcePage.Identity.Type == IdentityType.OverflowWindow
                && (!ReferenceEquals(destPage, player.Inventory.Inventory) || existingDest != null))
                return false;
            // A Unique (or a bag holding one) that enters the carried pages from the bank or loot, or a bank item swapped
            // out in exchange, may not duplicate one held. The item leaving the carried pages in the same move does not
            // count against what comes in.
            bool destCarried = player.Inventory.IsCarriedPage(destPage);
            bool sourceCarried = lootSource == null && player.Inventory.IsCarriedPage(sourcePage);
            if (destCarried && !sourceCarried
                && UniqueItems.WouldDuplicate(player, item, out string incomingName, except: held => ReferenceEquals(held, existingDest)))
            {
                Helpers.ClientFeedback.SendFormatted(player, Helpers.ClientFeedback.AlreadyHaveUniqueItem, incomingName);
                return false;
            }
            if (existingDest != null && sourceCarried && !destCarried
                && UniqueItems.WouldDuplicate(player, existingDest, out string swappedName, except: held => ReferenceEquals(held, item)))
            {
                Helpers.ClientFeedback.SendFormatted(player, Helpers.ClientFeedback.AlreadyHaveUniqueItem, swappedName);
                return false;
            }
            var changes = new List<InventoryRowChange>
            {
                new(item, destPage.Identity, destSlot, item.StackCount)
            };
            if (existingDest != null)
                changes.Add(new InventoryRowChange(existingDest, sourcePage.Identity, sourceSlot, existingDest.StackCount));
            ItemInstanceRecord[] expectedSources = lootSource != null && item.IsPersisted
                ? [item.ToRecord(sourcePage.Identity, sourceSlot, item.StackCount)] : [];
            // A trade can detach a previously resolved page before we acquire the persistence gate.
            bool Current(Container page) => !IsBagPage(page)
                || (page.IsHydrated && player.Inventory.TryGetOwnedBackpackPage(page.Identity, out Container live)
                    && ReferenceEquals(page, live));
            Container? close = null;
            bool committed = _actions.TryCommit(player, changes,
                () => !item.Locked && existingDest?.Locked != true
                    && Current(sourcePage) && Current(destPage)
                    && (lootSource is not Chest sourceChest || sourceChest.CanDistribute(item))
                    // A delayed equip may outlive the loot window, even for an unsaved corpse.
                    && (lootSource is not Corpse sourceCorpse
                        || (ReferenceEquals(sourceCorpse.Playfield, player.Playfield)
                            && ReferenceEquals(FindOpenLootByHandle(player, sourceCorpse.InventoryHandle), sourceCorpse)))
                    && sourcePage.Content.TryGetValue(sourceSlot, out Item? current) && ReferenceEquals(current, item)
                    && ReferenceEquals(destPage.Content.GetValueOrDefault(destSlot), existingDest),
                () =>
                {
                    sourcePage.Content.Remove(sourceSlot);
                    if (existingDest != null)
                    {
                        destPage.Content.Remove(destSlot);
                        if (!sourcePage.Add(sourceSlot, existingDest))
                            throw new InvalidOperationException("Reserved inventory swap source changed.");
                    }
                    if (!destPage.Add(destSlot, item))
                        throw new InvalidOperationException("Reserved inventory move destination changed.");
                    Item? deposited = ReferenceEquals(destPage, player.Inventory.Bank) ? item
                        : ReferenceEquals(sourcePage, player.Inventory.Bank) ? existingDest : null;
                    if (deposited != null && IsBagItem(deposited))
                    {
                        if (player.Inventory.TryGetBackpackPage(deposited.Identity, out Container bagPage) && bagPage.IsOpen)
                            close = bagPage;
                        // The committed rows remain under this bag. Detach the page as well as its
                        // handles so a pending move cannot become valid again after withdrawal.
                        player.Inventory.ForgetBackpackPage(deposited.Identity);
                    }
                }, expectedSources: expectedSources);
            if (committed)
            {
                // A refused or failed deposit must leave the carried backpack open.
                if (close != null)
                    Item.CloseBackpack(player, close, close.Identity);

                lootSource?.NotifyLootChanged();
                if (lootSource is Corpse corpse)
                    player.Playfield?.GetService<Chat.VicinityChatRelay>()?.AnnounceLoot(player, corpse, item);
                if (Modules.ModuleHooks.WantsItemMoves(player.Playfield))
                {
                    ItemPlaces.Moved(player, item, ItemPlaces.Of(sourcePage, lootSource), ItemPlaces.Of(destPage));
                    if (existingDest != null)
                        ItemPlaces.Moved(player, existingDest, ItemPlaces.Of(destPage), ItemPlaces.Of(sourcePage, lootSource));
                }
            }
            return committed;
        }

        static void SetMoveLock(PendingEquip pending, bool locked)
        {
            pending.Item.Locked = locked;
            if (pending.SwappedItem != null)
                pending.SwappedItem.Locked = locked;
        }

        static void SendAck(Player player, Identity sourceContainer, Identity target, int targetPlacement)
        {
            player.Session?.Send(
                new ContainerAddItemMessage
                {
                    Identity = player.Identity,
                    SourceContainer = sourceContainer,
                    Target = target,
                    TargetPlacement = targetPlacement,
                    Unknown = 0
                });
        }

        /// <summary>
        /// Page, slot and the item's wear or wield requirements. Worn / wielded item requirements (one-only sets such as
        /// 231234's HasNotWornItem list or 85908's HasNotWieldedItem pair) leave out <paramref name="item"/> and
        /// <paramref name="swappedWith"/>, which are the items changing place.
        /// </summary>
        static bool MeetsEquipRequirements(Player player, Item item, Container wearPage, int destSlot, Item? swappedWith)
        {
            // Slot bits are page-local. ItemClass must match the wear page first so a crafted
            // ClientMoveItemToInventory cannot land a weapon on armor/implant/social slots.
            // Can.Wear is not required; some legal weapons (e.g. 121564) omit it.
            if (!FitsWearPage(item, wearPage, destSlot))
                return false;
            if (!FitsWearSlot(item, wearPage, destSlot))
                return false;

            // Social clothing is cosmetic: it only changes meshes and textures, so the slot is its only requirement.
            if (wearPage.Identity.Type == IdentityType.SocialPage)
                return true;

            ActionType needed = wearPage.Identity.Type == IdentityType.WeaponPage
                ? ActionType.ToWield
                : ActionType.ToWear;

            PlayerInventory inventory = player.Inventory;
            bool? Resolve(ItemRequirement requirement) => (Operator)requirement.Operator switch
            {
                Operator.HasWornItem => inventory.IsEquipped(requirement.Value, wieldedOnly: false, item, swappedWith),
                Operator.HasNotWornItem => !inventory.IsEquipped(requirement.Value, wieldedOnly: false, item, swappedWith),
                Operator.HasWieldedItem => inventory.IsEquipped(requirement.Value, wieldedOnly: true, item, swappedWith),
                Operator.HasNotWieldedItem => !inventory.IsEquipped(requirement.Value, wieldedOnly: true, item, swappedWith),
                _ => player.ResolvePerkRequirement(requirement)
            };

            return item.Definition.MeetsActionRequirements(stat => player.Stats.Get(stat), needed, Resolve);
        }

        void LogEquipRefused(Player player, Item item, Container page, int slot)
            => _logger.Info(string.Format(CultureInfo.InvariantCulture,
                "Equip refused char={0} item={1} ({2}) class={3} slotMask=0x{4:X} page={5} slot=0x{6:X} relative={7} pageFit={8} slotFit={9}",
                player.Identity.Instance, item.LowId, item.Name, (ItemClass)item.GetStat(CharacterStat.ItemClass),
                unchecked((uint)item.GetStat(CharacterStat.Slot)), page.Identity.Type, slot, slot - page.Offset + 1,
                FitsWearPage(item, page, slot), FitsWearSlot(item, page, slot)));

        static bool FitsWearPage(Item item, Container wearPage, int destSlot)
        {
            var itemClass = (ItemClass)item.GetStat(CharacterStat.ItemClass);
            return wearPage.Identity.Type switch
            {
                IdentityType.WeaponPage => itemClass is ItemClass.Weapon or ItemClass.Utility,
                IdentityType.ArmorPage => itemClass == ItemClass.Armor,
                IdentityType.ImplantPage => itemClass is ItemClass.Implant or ItemClass.Spirit,
                // Social clothing, plus a weapon in the social right or left hand (cosmetic: it is shown in the hand
                // while social is, and is never armed).
                IdentityType.SocialPage => itemClass == ItemClass.Armor
                    || (itemClass == ItemClass.Weapon && PlayerInventory.TryGetSocialHand(wearPage, destSlot, out _)),
                _ => false
            };
        }

        static bool MeetsWeaponHandPairing(
            Player player,
            Item incoming,
            Container destPage,
            int destSlot,
            Container sourcePage,
            int sourceSlot)
        {
            if (!IsWeaponHand(destPage, destSlot) && !IsWeaponHand(sourcePage, sourceSlot))
                return true;

            Item? right = ResolveHandAfterMove(
                player,
                (int)WeaponSlots.Righthand,
                incoming,
                destPage,
                destSlot,
                sourcePage,
                sourceSlot);
            Item? left = ResolveHandAfterMove(
                player,
                (int)WeaponSlots.LeftHand,
                incoming,
                destPage,
                destSlot,
                sourcePage,
                sourceSlot);
            return AreHandsCompatible(right, left);
        }

        static bool IsWeaponHand(Container page, int slot)
            => page.Identity.Type == IdentityType.WeaponPage
                && (slot == (int)WeaponSlots.Righthand || slot == (int)WeaponSlots.LeftHand);

        static Item? ResolveHandAfterMove(
            Player player,
            int handSlot,
            Item incoming,
            Container destPage,
            int destSlot,
            Container sourcePage,
            int sourceSlot)
        {
            if (destPage.Identity.Type == IdentityType.WeaponPage && destSlot == handSlot)
                return incoming;

            if (sourcePage.Identity.Type == IdentityType.WeaponPage && sourceSlot == handSlot)
            {
                if (destPage.Content.TryGetValue(destSlot, out Item? swapped))
                    return swapped;
                return null;
            }

            return player.Inventory.Equipment.Content.GetValueOrDefault(handSlot);
        }

        static bool AreHandsCompatible(Item? right, Item? left)
        {
            if (right == null || left == null)
                return true;

            WeaponFlags rightFlags = right.GetWeaponFlags();
            WeaponFlags leftFlags = left.GetWeaponFlags();
            const WeaponFlags styleMask = WeaponFlags.Melee | WeaponFlags.Ranged | WeaponFlags.Unarmed;
            if ((rightFlags & styleMask) == 0 || (leftFlags & styleMask) == 0)
                return true;

            bool rightTwoHanded = (rightFlags & WeaponFlags.TwoHanded) != 0;
            bool leftTwoHanded = (leftFlags & WeaponFlags.TwoHanded) != 0;
            bool rightOneHanded = (rightFlags & WeaponFlags.OneHanded) != 0;
            bool leftOneHanded = (leftFlags & WeaponFlags.OneHanded) != 0;
            if (rightTwoHanded || leftTwoHanded)
            {
                if (rightTwoHanded && leftTwoHanded)
                    return false;
                if (rightTwoHanded && leftOneHanded)
                    return false;
                if (leftTwoHanded && rightOneHanded)
                    return false;
            }

            bool rightRanged = (rightFlags & WeaponFlags.Ranged) != 0;
            bool leftRanged = (leftFlags & WeaponFlags.Ranged) != 0;
            bool rightMelee = (rightFlags & (WeaponFlags.Melee | WeaponFlags.Unarmed)) != 0;
            bool leftMelee = (leftFlags & (WeaponFlags.Melee | WeaponFlags.Unarmed)) != 0;
            if ((rightRanged && leftMelee) || (leftRanged && rightMelee))
                return false;

            return true;
        }

        /// <summary>
        /// AO Placement/Slot (298) bitfield: allowed when (slotMask &amp; (1 &lt;&lt; relativeSlot)) != 0.
        /// Relative slot is page-local (WeaponSlots / ArmorSlots / ImplantSlots), 1-based.
        /// </summary>
        static bool FitsWearSlot(Item item, Container wearPage, int destSlot)
        {
            int relativeSlot = destSlot - wearPage.Offset + 1;
            // A weapon in a social hand fits by its weapon-page hand bit (Righthand 6 / LeftHand 8).
            if ((ItemClass)item.GetStat(CharacterStat.ItemClass) == ItemClass.Weapon
                && PlayerInventory.TryGetSocialHand(wearPage, destSlot, out WeaponSlots hand))
                relativeSlot = (int)hand;
            if (relativeSlot < 1 || relativeSlot > wearPage.Capacity)
                return false;

            // Unsigned: some masks carry bit 31 (Morphing Memory 290619 = 0x80000201), which is negative as int.
            uint slotMask = unchecked((uint)item.GetStat(CharacterStat.Slot));
            if (slotMask == 0)
                return false;

            return (slotMask & (1u << relativeSlot)) != 0;
        }

        /// <summary>An item moving from <paramref name="from"/> to <paramref name="to"/> is put on or taken off as social clothing.</summary>
        static bool IsSocialMove(Container from, Container to)
            => to.Identity.Type == IdentityType.SocialPage
                || (from.Identity.Type == IdentityType.SocialPage && !to.Identity.Type.IsWearPage());

        static double ResolveEquipDelaySeconds(Item item, bool isSocial)
        {
            // Social clothing always takes the default delay: it keeps cosmetic swaps from being spammed (each one is
            // announced to observers and saved). An item leaving the social page for the armor page is timed by the
            // armor page's own call, so this cannot shortcut real equip delays.
            if (isSocial)
                return DefaultEquipDelay * 0.01;

            int delay = StatCollection.Normalize(item.GetStat(CharacterStat.EquipDelay));
            if (delay <= 0)
                delay = DefaultEquipDelay;

            return delay * 0.01;
        }

        internal static int DecodeBackpackHandle(Identity sourceContainer)
            => (int)(((uint)sourceContainer.Instance >> 16) & 0xffff);

        internal static int DecodeBackpackSlot(Identity sourceContainer)
            => (int)((uint)sourceContainer.Instance & 0xffff);

        sealed class PendingEquip
        {
            public PendingEquip(
                Player player,
                Identity ackSource,
                Identity ackTarget,
                Container sourcePage,
                int sourceSlot,
                Container destPage,
                int destSlot,
                Item item,
                Item? swappedItem,
                LootableDynel? lootSource,
                double remainingSeconds,
                int ackTargetPlacement)
            {
                Player = player;
                AckSource = ackSource;
                AckTarget = ackTarget;
                SourcePage = sourcePage;
                SourceSlot = sourceSlot;
                DestPage = destPage;
                DestSlot = destSlot;
                Item = item;
                SwappedItem = swappedItem;
                LootSource = lootSource;
                RemainingSeconds = remainingSeconds;
                AckTargetPlacement = ackTargetPlacement;
                LockedInstanceId = item.InstanceId;
                OriginPlayfield = player.Playfield!;
            }

            public Player Player { get; }

            public Identity AckSource { get; }

            public Identity AckTarget { get; }

            public Container SourcePage { get; }

            public int SourceSlot { get; }

            public Container DestPage { get; }

            public int DestSlot { get; }

            public Item Item { get; }

            public Item? SwappedItem { get; }

            public LootableDynel? LootSource { get; }

            public double RemainingSeconds { get; set; }

            public int AckTargetPlacement { get; }

            public int LockedInstanceId { get; }

            public Playfield OriginPlayfield { get; }
        }
    }
}
