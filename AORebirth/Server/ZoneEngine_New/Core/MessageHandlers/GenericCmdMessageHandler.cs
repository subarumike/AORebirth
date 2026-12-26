namespace ZoneEngine_New.Core.MessageHandlers
{
    using System;
    using System.Globalization;
    using System.Text;

    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using Utility;

    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Helpers;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Missions;
    using ZoneEngine_New.Core.Network;
    using ZoneEngine_New.Core.Playfield;
    using ZoneEngine_New.Core.Quests;

    public sealed class GenericCmdMessageHandler : IMessageHandler<GenericCmdMessage>
    {
        private readonly IInventoryRepository _inventoryRepository;
        private readonly IItemBuilder _items;
        private readonly AuthoredQuestService _quests;
        private readonly IGeneratedMissionLifecycleModule? _missions;
        private readonly IMissionObjectiveModule? _missionObjectives;
        private readonly Tradeskills.TradeskillService? _tradeskills;

        public GenericCmdMessageHandler(IInventoryRepository inventoryRepository, IItemBuilder items,
            AuthoredQuestService quests, IGeneratedMissionLifecycleModule? missions = null,
            Tradeskills.TradeskillService? tradeskills = null, IMissionObjectiveModule? missionObjectives = null)
        {
            _missions = missions;
            _missionObjectives = missionObjectives;
            _tradeskills = tradeskills;
            ArgumentNullException.ThrowIfNull(inventoryRepository);
            ArgumentNullException.ThrowIfNull(items);
            _inventoryRepository = inventoryRepository;
            _items = items;
            _quests = quests ?? throw new ArgumentNullException(nameof(quests));
        }

        public Type MessageBodyType => typeof(GenericCmdMessage);

        public void Handle(MessageBody body, IZoneSession session)
        {
            Handle((GenericCmdMessage)body, session);
        }

        public void Handle(GenericCmdMessage message, IZoneSession session)
        {
            ArgumentNullException.ThrowIfNull(message);
            ArgumentNullException.ThrowIfNull(session);

            Player? player = session.Player;
            if (session.State != SessionState.InPlay)
            {
                player?.Logger.Warn(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "GenericCmd ignored: session not InPlay state={0} action={1}({2}) target={3}",
                        session.State,
                        message.Action,
                        (int)message.Action,
                        FormatTargets(message)));
                return;
            }

            if (player == null || player.IsDead || player.IsPersistenceQuarantined
                || !ReferenceEquals(player.Session, session) || message.Identity != player.Identity)
            {
                player?.Logger.Warn(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "GenericCmd ignored: player={0} dead={1} action={2}({3}) target={4}",
                        player == null ? "null" : player.Identity.Instance.ToString(CultureInfo.InvariantCulture),
                        player?.IsDead,
                        message.Action,
                        (int)message.Action,
                        FormatTargets(message)));
                return;
            }

            Playfield? playfield = player.Playfield;
            if (playfield == null)
            {
                Deny(session, message, player, "playfield is null");
                return;
            }

            player.Logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "GenericCmd recv char={0} n3={1} action={2}({3}) temp1={4} count={5} temp4={6} user={7} targets={8}",
                    player.Identity.Instance,
                    message.Identity,
                    message.Action,
                    (int)message.Action,
                    message.Temp1,
                    message.Count,
                    message.Temp4,
                    message.User,
                    FormatTargets(message)));

            LogUtil.Debug(
                DebugInfoDetail.Network,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "GenericCmd action={0}({1}) target={2} character={3}",
                    message.Action,
                    (int)message.Action,
                    FormatTargets(message),
                    player.Identity.Instance));

            switch (message.Action)
            {
                case GenericCmdAction.Use:
                    HandleUse(message, session, player, playfield);
                    break;

                case GenericCmdAction.UseItemOnItem:
                    // An item is never used on itself.
                    if (message.Target is { Length: >= 2 } && message.Target[0] == message.Target[1])
                    {
                        Deny(session, message, player, "item used on itself");
                        break;
                    }
                    if (message.Target is { Length: >= 2 } && _missionObjectives != null)
                    {
                        bool committed = _missionObjectives.TryUseItem(player, message.Target[0], message.Target[1], out bool handled);
                        if (handled)
                        {
                            // Retail action 5 acknowledges the original source slot and exact target unchanged.
                            if (committed)
                                Acknowledge(session, message, Identity.None);
                            else if (!player.IsPersistenceQuarantined && session.State == SessionState.InPlay)
                                Deny(session, message, player, "accepted mission item/target is not eligible");
                            break;
                        }
                    }
                    if (message.Target is { Length: >= 2 }
                        && playfield.GetService<QuestService>()?.TryUseTemplateObjective(player, message.Target[0], message.Target[1]) is bool completed)
                    {
                        if (completed)
                            Acknowledge(session, message, Identity.None);
                        else if (!player.IsPersistenceQuarantined)
                            Deny(session, message, player, "mission interaction is not eligible");
                        break;
                    }
                    if (message.Target is { Length: >= 2 } && playfield.GetRequiredService<QuestPropService>().ClaimsTarget(message.Target[1]))
                    {
                        if (!playfield.GetRequiredService<QuestPropService>().TryUseItemOnProp(session, message.Target[0], message.Target[1],
                            () => Acknowledge(session, message, message.Target[1])))
                            Deny(session, message, player, "accepted quest prop item or target is not eligible");
                    }
                    else if (message.Target is { Length: >= 2 }
                        && TryGetBreakAndEnter(player, playfield, message.Target[0], message.Target[1], out IBreakAndEnterTarget lockable,
                            out Item pick))
                    {
                        // A pick that opens the lock gets "Lockpicking successful." from the server (the client has no
                        // success text of its own) and the ack; a failed pick (0x65, "Lockpicking failed.") is refused.
                        switch (lockable.TryBreakAndEnter(player, PickRating(player, pick),
                            () => Acknowledge(session, message, Identity.None)))
                        {
                            case BreakAndEnterResult.Acknowledged:
                                break;
                            case BreakAndEnterResult.Unlocked:
                                ClientFeedback.Send(player, ClientFeedback.LockpickingSuccessful);
                                Acknowledge(session, message, message.Target[1]);
                                break;
                            case BreakAndEnterResult.Failed:
                                Deny(session, message);
                                break;
                            default:
                                Deny(session, message, player, "break and enter target is not locked or out of reach");
                                break;
                        }
                    }
                    else if (message.Target is { Length: >= 2 }
                        && _missions?.TryDuplicateKey(player, message.Target[0], message.Target[1]) == true)
                        Acknowledge(session, message, message.Target[1]);
                    else if (message.Target is { Length: >= 2 }
                        && TryReloadFromDrop(player, message.Target[0], message.Target[1], out bool reloaded))
                    {
                        // Ammo dropped on a worn gun (N3Msg_UseItemOnItem, client checks 1006940f): Reload answers it.
                        if (reloaded)
                            Acknowledge(session, message, message.Target[1]);
                        else
                            Deny(session, message);
                    }
                    else if (message.Target is { Length: >= 2 }
                        && TryUseItemOnItem(player, playfield, message.Target[0], message.Target[1]) is bool used)
                    {
                        if (used)
                            Acknowledge(session, message, message.Target[1]);
                        else
                            Deny(session, message);
                    }
                    else if (message.Target is { Length: >= 2 } && _tradeskills != null
                        && _tradeskills.TryCombineDrag(player, message.Target[0], message.Target[1]) is var combine
                        && combine != Tradeskills.TradeskillService.CombineOutcome.NoRecipe)
                    {
                        // A tradeskill recipe: combined, or refused with its own feedback.
                        if (combine == Tradeskills.TradeskillService.CombineOutcome.Combined)
                            Acknowledge(session, message, message.Target[1]);
                        else
                            Deny(session, message);
                    }
                    else Deny(session, message, player, "no accepted item-on-target interaction");
                    break;

                default:
                    player.Logger.Warn(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Deserialized but unhandled GenericCmd action={0}({1}) character={2} targets={3}",
                            message.Action,
                            (int)message.Action,
                            player.Identity.Instance,
                            FormatTargets(message)));
                    Deny(session, message, player, "unhandled action " + message.Action);
                    break;
            }
        }

        void HandleUse(GenericCmdMessage message, IZoneSession session, Player player, Playfield playfield)
        {
            Identity target = message.Target != null && message.Target.Length > 0
                ? message.Target[0]
                : Identity.None;

            player.Logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "GenericCmd Use route char={0} targetType={1}({2}/0x{2:X}) inst={3} targetCount={4}",
                    player.Identity.Instance,
                    target.Type,
                    (int)target.Type,
                    target.Instance,
                    message.Target?.Length ?? 0));

            switch (target.Type)
            {
                case IdentityType.Inventory:
                case IdentityType.WeaponPage:
                case IdentityType.ArmorPage:
                case IdentityType.ImplantPage:
                case IdentityType.SocialPage:
                case IdentityType.Backpack:
                    HandleUseInventoryItem(message, session, player, playfield, target);
                    break;

                // Picking up an open bag: the client asks to close it with a Use on the bag's own container, and opens it
                // again only once the close has been confirmed (without it, it took a close and a second open).
                case IdentityType.Container when player.Inventory.TryGetBackpackPage(target, out Container bag):
                    Item.CloseBackpack(player, bag, target);
                    Acknowledge(session, message, target);
                    break;

                default:
                    player.Logger.Info(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "GenericCmd Use treating {0} as world dynel (not Inventory or a wear page)",
                            target.Type));
                    HandleUseWorldDynel(message, session, player, playfield, target);
                    break;
            }
        }

        void HandleUseInventoryItem(
            GenericCmdMessage message,
            IZoneSession session,
            Player player,
            Playfield playfield,
            Identity target)
        {
            if (!player.Inventory.IsHydrated)
            {
                Deny(session, message, player, "inventory not hydrated");
                return;
            }

            if (!player.Inventory.TryGetUseItem(target, out Item item))
            {
                Deny(
                    session,
                    message,
                    player,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "item not found on page {0} slot={1}. {2}",
                        target.Type,
                        target.Instance,
                        FormatPageSlots(player, target.Type)));
                return;
            }

            if (item.IsTimedArmor && !item.Can(CanFlags.Use))
            {
                playfield.GetRequiredService<InventoryMoveService>().ToggleTimedArmor(player, target, item);
                return;
            }

            player.Logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "GenericCmd Use inventory item char={0} slot={1}:{2} name={3} low={4} high={5} ql={6} instanceId={7} itemIdentity={8} locked={9} can=0x{10:X} canUse={11} itemClass={12}({13})",
                    player.Identity.Instance,
                    target.Type,
                    target.Instance,
                    item.Name,
                    item.LowId,
                    item.HighId,
                    item.Quality,
                    item.InstanceId,
                    item.Identity,
                    item.Locked,
                    item.GetStat(CharacterStat.Can),
                    item.Can(CanFlags.Use),
                    (ItemClass)item.GetStat(CharacterStat.ItemClass),
                    item.GetStat(CharacterStat.ItemClass)));

            // Equipped items may be used unless the use would spend or destroy them.
            if (target.Type.IsWearPage() && item.DestroysOnUse)
            {
                Modules.ModuleHooks.ActionAttempted(player, AORebirth.Modules.Events.PlayerActionKind.ItemUse, item.LowId,
                    AORebirth.Modules.Events.PlayerActionOutcome.Refused, AORebirth.Modules.Events.ActionRefusal.State, item,
                    detail: "equipped item consumed on use");
                Deny(session, message, player, "equipped item is consumed or destroyed on use; unequip it first");
                return;
            }

            if (playfield.GetService<QuestService>()?.TryUseTemplateObjective(player, target, player.Target, selected: true) is bool completed)
            {
                if (completed)
                    Acknowledge(session, message, target);
                else if (!player.IsPersistenceQuarantined)
                    Deny(session, message, player, "mission interaction is not eligible");
                return;
            }

            if (_quests.IsAuthoredItem(item))
            {
                // Module API 1.6: an authored quest item runs at once, outside ItemUseService.
                bool used;
                using (Modules.ModuleCooldowns.During(AORebirth.Modules.Events.PlayerActionKind.ItemUse, item.LowId))
                    used = _quests.TryUseItem(player, target, item);
                if (used)
                {
                    Modules.ModuleHooks.ActionAttempted(player, AORebirth.Modules.Events.PlayerActionKind.ItemUse, item.LowId,
                        AORebirth.Modules.Events.PlayerActionOutcome.Started, item: item);
                    Modules.ModuleHooks.ActionResolved(player, AORebirth.Modules.Events.PlayerActionKind.ItemUse, item.LowId,
                        AORebirth.Modules.Events.PlayerActionOutcome.Executed, item: item);
                    Acknowledge(session, message, target);
                }
                else
                {
                    Modules.ModuleHooks.ActionAttempted(player, AORebirth.Modules.Events.PlayerActionKind.ItemUse, item.LowId,
                        AORebirth.Modules.Events.PlayerActionOutcome.Refused, AORebirth.Modules.Events.ActionRefusal.Other, item,
                        detail: "authored item use not committed");
                    if (!player.IsPersistenceQuarantined && session.State == SessionState.InPlay)
                        Deny(session, message, player, "authored item use was not committed");
                }
                return;
            }

            ItemUseService uses = playfield.GetRequiredService<ItemUseService>();
            ItemUseStart start = uses.TryBegin(player, target, item);
            if (start == ItemUseStart.Rejected)
            {
                Deny(session, message, player, uses.IsQueueFull(player.Identity.Instance)
                    ? "Use failed: action queue is full"
                    : DescribeInventoryUseFailure(player, item));
                return;
            }

            player.Logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "GenericCmd Use inventory item {5} char={0} name={1} itemIdentity={2} slot={3}:{4}",
                    player.Identity.Instance,
                    item.Name,
                    item.Identity,
                    target.Type,
                    target.Instance,
                    start == ItemUseStart.Started ? "delayed" : "succeeded"));
            Acknowledge(session, message, target);
        }

        void HandleUseWorldDynel(
            GenericCmdMessage message,
            IZoneSession session,
            Player player,
            Playfield playfield,
            Identity target)
        {
            if (target.Instance == 0)
            {
                Deny(session, message, player, "use target instance=0");
                return;
            }

            if (playfield.GetService<QuestService>()?.TryUseTemplateObjective(player, Identity.None, target) is bool completed)
            {
                if (completed)
                    Acknowledge(session, message, target);
                else if (!player.IsPersistenceQuarantined)
                    Deny(session, message, player, "mission interaction is not eligible");
                return;
            }

            if (playfield.GetRequiredService<QuestPropService>().ClaimsTarget(target))
            {
                if (!playfield.GetRequiredService<QuestPropService>().TryUseProp(session, target,
                    () => Acknowledge(session, message, target)))
                    Deny(session, message, player, "accepted quest prop is not eligible");
                return;
            }

            // A carried mission key for a quest dungeon behind this entrance takes the use.
            if (_missions?.TryEnter(player, target) == true)
            {
                Acknowledge(session, message, target);
                return;
            }

            if (!playfield.GetRequiredService<DynelRegistry>().TryGet(target, out Dynel? dynel))
            {
                Deny(session, message, player, "dynel not in registry: " + target);
                return;
            }

            if (dynel is not IUsableDynel usable)
            {
                Deny(
                    session,
                    message,
                    player,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "dynel {0} is {1}, not IUsableDynel",
                        target,
                        dynel?.GetType().Name ?? "null"));
                return;
            }

            if (!usable.TryUse(player))
            {
                Deny(
                    session,
                    message,
                    player,
                    "TryUse failed on " + target);
                return;
            }

            Acknowledge(session, message, dynel.Identity);

            // Live shows a corpse opener's Use to everyone nearby (capture 2026-10-27T14:09:34Z: another player's two
            // Use acks, Temp1 1 and Temp4 1, on corpse C76A:01045812, and nothing else about it until it despawned). Each
            // client adds a corpse's Cash itself when it opens it, so that ack is what tells the others the credits are gone.
            if (dynel is Corpse)
                playfield.GetRequiredService<ZoneEngine_New.Core.Playfield.Locality.PlayfieldLocality>()
                    .Announce(player, Reply(message, dynel.Identity, temp1: 1, corpseUse: true), includeSelf: false);
        }

        /// <summary>
        /// True when <paramref name="target"/> is one of the player's worn guns and <paramref name="sourceSlot"/> a main
        /// inventory or carried-bag slot: the drop is a reload from that stack. <paramref name="reloaded"/> says whether it happened.
        /// </summary>
        static bool TryReloadFromDrop(Player player, Identity sourceSlot, Identity target, out bool reloaded)
        {
            reloaded = false;
            if (sourceSlot.Type is not (IdentityType.Inventory or IdentityType.Backpack) || !player.Inventory.IsHydrated
                || !WeaponAmmo.TryGetArmedWeapon(player, target, out CharacterWeapon weapon)
                || !WeaponAmmo.UsesAmmo(weapon.Item))
                return false;

            WeaponAmmo.ReloadResult result = WeaponAmmo.TryReload(player, weapon, sourceSlot);
            switch (result)
            {
                case WeaponAmmo.ReloadResult.AlreadyReloading:
                    ClientFeedback.Send(player, "Feedback_AlreadyReloading");
                    break;
                case WeaponAmmo.ReloadResult.AmmoMismatch:
                    ClientFeedback.Send(player, "Feedback_AmmoMismatch");
                    break;
                case WeaponAmmo.ReloadResult.AlreadyFull:
                    ClientFeedback.Send(player, "Feedback_WeaponIsAlreadyFullyLoaded");
                    break;
            }

            reloaded = result == WeaponAmmo.ReloadResult.Reloaded;
            return true;
        }

        /// <summary>
        /// Target's OnUseItemOn functions. Criteria stat 273 is the used item's low id, so a
        /// statue can teleport for the right key and reject everything else.
        /// </summary>
        // Null leaves an unclaimed pair for the recipe path. A rejected interaction is final.
        bool? TryUseItemOnItem(Player player, Playfield playfield, Identity sourceSlot, Identity target)
        {
            // The used item comes from the inventory or a carried bag (packed Backpack handle/slot), as a plain use does.
            if (!player.Inventory.IsHydrated
                || sourceSlot.Type is not (IdentityType.Inventory or IdentityType.Backpack))
                return null;
            if (!player.Inventory.TryGetUseItem(sourceSlot, out Item source) || source.Locked)
                return null;

            ItemTemplate? template = null;
            if (playfield.GetRequiredService<DynelRegistry>().TryGet(target, out Dynel? dynel) && dynel is StaticDynel staticDynel)
            {
                if (!ReferenceEquals(staticDynel.Playfield, playfield)
                    || !ReferenceEquals(player.Playfield, playfield)
                    || staticDynel.GetEdgeDistanceTo(player) > LootableDynel.OpenRange)
                    return null;

                template = staticDynel.Template;
            }
            else if (player.Inventory.TryGetUseItem(target, out Item targetItem))
            {
                // Same reach as a plain use: carried pages and bags, never the bank or overflow; a locked item is never used on.
                if (targetItem.Locked || ReferenceEquals(targetItem, source))
                    return null;
                template = targetItem.Definition;
            }

            if (template == null)
                return null;
            if (!template.SpellList.ContainsKey(EventType.OnUseItemOn))
                return null;
            if (!PairAllowed(template))
                return false;

            bool PairAllowed(ItemTemplate destination)
                => source.Definition.MeetsItemPairRequirements(destination,
                    new RequirementSubject(stat => player.Stats.Get(stat), Resolve: player.ResolveRequirement));

            return template.ExecuteSpells(
                EventType.OnUseItemOn,
                player,
                _inventoryRepository,
                _items,
                new SpellCriteria
                {
                    SecondaryItemTemplate = source.LowId,
                    Subject = source,
                    SubjectSlot = sourceSlot
                }, source: player);
        }

        static string FormatTargets(GenericCmdMessage message)
        {
            if (message.Target == null || message.Target.Length == 0)
                return "(none)";

            var text = new StringBuilder();
            for (int i = 0; i < message.Target.Length; i++)
            {
                if (i > 0)
                    text.Append("; ");

                Identity id = message.Target[i];
                text.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "[{0}] {1}({2}/0x{2:X}) inst={3}",
                    i,
                    id.Type,
                    (int)id.Type,
                    id.Instance);
            }

            return text.ToString();
        }

        static string FormatPageSlots(Player player, IdentityType pageType)
        {
            Container? page = pageType switch
            {
                IdentityType.Inventory => player.Inventory.Inventory,
                IdentityType.WeaponPage => player.Inventory.Equipment,
                IdentityType.ArmorPage => player.Inventory.Armor,
                IdentityType.ImplantPage => player.Inventory.Implant,
                IdentityType.SocialPage => player.Inventory.Social,
                IdentityType.BankByRef => player.Inventory.Bank,
                _ => null
            };

            if (page == null)
                return "no page for type " + pageType;

            if (page.Content.Count == 0)
                return "page empty";

            var text = new StringBuilder("occupied=");
            bool first = true;
            foreach (var slot in page.Content)
            {
                if (!first)
                    text.Append(", ");
                first = false;
                text.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{0}:{1}[{2}]",
                    slot.Key,
                    slot.Value.Name,
                    slot.Value.Identity);
            }

            return text.ToString();
        }

        static string DescribeInventoryUseFailure(Player player, Item item)
        {
            if (player.Session == null)
                return "Use failed: player.Session is null";

            if (player.Playfield == null)
                return "Use failed: player.Playfield is null";

            if (!player.Inventory.IsHydrated)
                return "Use failed: inventory not hydrated";

            if (item.Locked)
                return "Use failed: item is locked";

            bool isContainer = item.Identity.Type == IdentityType.Container && item.Identity.Instance != 0;
            bool canUse = item.Can(CanFlags.Use);
            int can = item.GetStat(CharacterStat.Can);

            if (!isContainer && !canUse)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "Use failed: not a container identity ({0}) and Can lacks Use (Can=0x{1:X})",
                    item.Identity,
                    can);
            }

            if (isContainer && !canUse)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "Use failed: container identity {0} but Can lacks Use (Can=0x{1:X})",
                    item.Identity,
                    can);
            }

            if (!canUse)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "Use failed: Can lacks Use (Identity={0} Can=0x{1:X})",
                    item.Identity,
                    can);
            }

            return string.Format(
                CultureInfo.InvariantCulture,
                "Use failed: OnUse spells returned false (Identity={0} canUse={1} isContainer={2})",
                item.Identity,
                canUse,
                isContainer);
        }

        /// <summary>
        /// Break and Enter: an item with CanFlags.BreakAndEnter (a lock pick) from the player's inventory or a carried bag, used on a
        /// lockable door or chest on the player's playfield. The item is not used up.
        /// </summary>
        static bool TryGetBreakAndEnter(Player player, Playfield playfield, Identity slot, Identity target, out IBreakAndEnterTarget lockable,
            out Item pick)
        {
            lockable = null!;
            pick = null!;
            // The pick comes from the inventory or a carried bag, and is not locked (mid-move or trade).
            if (slot.Type is not (IdentityType.Inventory or IdentityType.Backpack) || !player.Inventory.IsHydrated
                || !player.Inventory.TryGetUseItem(slot, out Item item) || item.Locked || !item.Can(CanFlags.BreakAndEnter))
                return false;

            if (!playfield.GetRequiredService<DynelRegistry>().TryGet(target, out Dynel? dynel) || dynel is not IBreakAndEnterTarget found)
                return false;

            lockable = found;
            pick = item;
            return true;
        }

        /// <summary>
        /// The pick's rating against a lock: the lock pick's Attack skills weighted against the player (Lock Pick 95577:
        /// 100% of skill 135), or Break and Entry when the item lists none. It must reach the lock's LockDifficulty.
        /// </summary>
        static int PickRating(Player player, Item pick)
        {
            var attack = pick.Definition.Attack;
            if (attack.Count == 0)
                return player.Stats.GetOrZero(CharacterStat.BreakingEntry);

            long total = 0;
            foreach ((CharacterStat stat, int percent) in attack)
                total += (long)player.Stats.GetOrZero(stat) * percent;
            return (int)Math.Clamp(total / 100, 0, int.MaxValue);
        }

        static void Acknowledge(IZoneSession session, GenericCmdMessage message, Identity target, bool corpseUse = false)
        {
            session.Player?.Logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "GenericCmd ack temp1=1 action={0} target={1}",
                    message.Action,
                    target));
            session.Send(Reply(message, target, temp1: 1, corpseUse));
        }

        static void Deny(IZoneSession session, GenericCmdMessage message)
        {
            session.Send(Reply(message, Identity.None, temp1: 2));
        }

        static void Deny(IZoneSession session, GenericCmdMessage message, Player player, string reason)
        {
            player.Logger.Warn(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "GenericCmd Use denied char={0} action={1} target={2}: {3}",
                    player.Identity.Instance,
                    message.Action,
                    FormatTargets(message),
                    reason));
            Deny(session, message);
        }

        internal static GenericCmdMessage Reply(GenericCmdMessage message, Identity targetOverride, int temp1, bool corpseUse = false)
        {
            Identity[] targets = message.Target != null
                ? (Identity[])message.Target.Clone()
                : [];

            if (targetOverride != Identity.None && targets.Length > 0)
                targets[0] = targetOverride;

            return new GenericCmdMessage
            {
                Identity = message.Identity,
                Temp1 = temp1,
                Count = message.Count,
                Action = message.Action,
                Temp4 = corpseUse ? 1 : message.Temp4,
                User = message.User,
                Target = targets,
                Unknown = 0
            };
        }
    }
}
