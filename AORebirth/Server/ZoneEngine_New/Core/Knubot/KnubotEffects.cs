namespace ZoneEngine_New.Core.Knubot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using AORebirth.Enums;
using AORebirth.Modules.Events;

using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Modules;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.World;
using ZoneEngine_New.Core.WorldSimulation;

using PlayfieldInstance = ZoneEngine_New.Core.Playfield.Playfield;
using ZoneEngine_New.Core.Playfield;

using PlayfieldManager = ZoneEngine_New.Core.Playfield.PlayfieldManager;
using Vector3 = AORebirth.Core.Vector.Vector3;
using Quaternion = AORebirth.Core.Vector.Quaternion;

/// <summary>Services a line's effects are applied through.</summary>
public sealed class KnubotEffectServices(QuestService quests, HashItemMinter minter, InventoryFlushService flush, TradeService trades,
    InventoryActionService inventoryActions, AuthoredQuestService? authoredQuests = null)
{
    public QuestService Quests { get; } = quests;
    public HashItemMinter Minter { get; } = minter;
    public InventoryFlushService Flush { get; } = flush;
    public TradeService Trades { get; } = trades;
    public InventoryActionService InventoryActions { get; } = inventoryActions;
    public AuthoredQuestService? AuthoredQuests { get; } = authoredQuests;
}

/// <summary>What a line's effects would do, built before anything is applied.</summary>
public sealed class KnubotPlan
{
    public Dictionary<string, QuestState?> Quests { get; } = new(StringComparer.Ordinal);
    public int SlotsNeeded { get; set; }

    public QuestState? QuestState(KnubotContext context, string hash)
    {
        if (Quests.TryGetValue(hash, out QuestState? planned))
            return planned;

        return context.Quests.GetLog(context.Player).Quests.TryGetValue(hash, out PlayerQuest? quest) ? quest.State : null;
    }
}

/// <summary>
/// A side effect written inline in a line's text. All of a line's effects are checked together against one
/// <see cref="KnubotPlan"/> before the line starts, so a line that cannot finish goes to its Fail line up front.
/// Each is then applied when the text reaches it, after one more check against the player's state at that moment.
/// </summary>
public abstract record KnubotEffect
{
    public abstract bool Check(KnubotContext context, KnubotPlan plan, KnubotEffectServices services);

    public abstract void Apply(KnubotContext context, KnubotEffectServices services);

    protected virtual bool ApplyChecked(KnubotContext context, KnubotEffectServices services)
    {
        Apply(context, services);
        return true;
    }

    public static bool CanApplyAll(KnubotEffect[] effects, KnubotContext context, KnubotEffectServices services)
    {
        if (effects.Length == 0)
            return true;

        Player player = context.Player;
        if (!player.Inventory.IsHydrated)
            return false;

        var plan = new KnubotPlan();
        foreach (KnubotEffect effect in effects)
        {
            if (!effect.Check(context, plan, services))
                return false;
        }

        return KnubotItems.FreeSlots(player) >= plan.SlotsNeeded;
    }

    /// <summary>Applies one effect if it can still be applied now.</summary>
    public static bool TryApply(KnubotEffect effect, KnubotContext context, KnubotEffectServices services)
    {
        if (!CanApplyAll([effect], context, services))
            return false;

        return effect.ApplyChecked(context, services);
    }
}

/// <summary>
/// <c>{givequest HASH}</c>: gives a Quests.json quest. A quest the player already holds active is skipped,
/// so the rest of the line still plays.
/// </summary>
public sealed record KnubotAcceptQuest(string Hash, bool SkipCompleted = false) : KnubotEffect
{
    public override bool Check(KnubotContext context, KnubotPlan plan, KnubotEffectServices services)
    {
        if (!SkipCompleted || plan.QuestState(context, Hash) != QuestState.Completed)
            plan.Quests[Hash] = QuestState.Active;
        return true;
    }

    public override void Apply(KnubotContext context, KnubotEffectServices services)
    {
        if (context.Quests.GetLog(context.Player).Quests.TryGetValue(Hash, out PlayerQuest? quest)
            && (quest.IsActive || SkipCompleted && quest.State == QuestState.Completed))
            return;

        services.Quests.TryAssignTemplate(context.Player, Hash, out _);
    }
}

/// <summary><c>{completequest HASH}</c>: completes an active quest, granting its reward and next step.</summary>
public sealed record KnubotCompleteQuest(string Hash) : KnubotEffect
{
    public override bool Check(KnubotContext context, KnubotPlan plan, KnubotEffectServices services)
    {
        if (plan.QuestState(context, Hash) != QuestState.Active)
            return false;

        // No inventory space is reserved: the quest service delivers a reward that does not fit into overflow, so a
        // full inventory never stops the dialog that completes it.
        plan.Quests[Hash] = QuestState.Completed;
        return true;
    }

    public override void Apply(KnubotContext context, KnubotEffectServices services)
        => services.Quests.TryComplete(context.Player, Hash, out _);
}

/// <summary>Starts an authored encounter through the owning playfield's spawn service.</summary>
public sealed record KnubotStartEncounter(int Resource, QuestEncounterDefinition Encounter) : KnubotEffect
{
    SpawnService? Spawns(KnubotContext context)
        => context.Player.Playfield is { } world && world.ResourceId == Resource
            ? world.GetService<SpawnService>() : null;

    public override bool Check(KnubotContext context, KnubotPlan plan, KnubotEffectServices services)
        => Spawns(context)?.CanStartQuestEncounter(context.Player, context.Npc, Encounter) == true;

    public override void Apply(KnubotContext context, KnubotEffectServices services)
        => ApplyChecked(context, services);

    protected override bool ApplyChecked(KnubotContext context, KnubotEffectServices services)
        => Spawns(context)?.StartQuestEncounter(context.Player, context.Npc, Encounter) == true;
}

public sealed record KnubotActivity(QuestTemplate Root, string Operation, string Key, string Owner) : KnubotEffect
{
    public override bool Check(KnubotContext context, KnubotPlan plan, KnubotEffectServices services)
        => context.Player.Playfield?.ResourceId == Root.Objective.Playfield && context.Npc.SpawnHash == Owner
            && context.Npc.Playfield == context.Player.Playfield && !context.Npc.IsDead && !context.Player.IsDead;

    public override void Apply(KnubotContext context, KnubotEffectServices services) => TryApply(this, context, services);

    protected override bool ApplyChecked(KnubotContext context, KnubotEffectServices services)
        => context.Player.Playfield?.GetService<SpawnService>()?.Act(context.Player, context.Npc, this) == true;
}

/// <summary>Starts an accepted, data-bound NPC encounter from dialogue.</summary>
public sealed record KnubotConversationObjective(string Hash) : KnubotEffect
{
    public override bool Check(KnubotContext context, KnubotPlan plan, KnubotEffectServices services)
        => !context.Player.IsDead && plan.QuestState(context, Hash) == QuestState.Active;

    public override void Apply(KnubotContext context, KnubotEffectServices services)
        => ApplyChecked(context, services);

    protected override bool ApplyChecked(KnubotContext context, KnubotEffectServices services)
        => services.Quests.TryConversationObjective(context.Player, context.Npc, Hash);
}

/// <summary>Grant one fixed item while absent, without changing its flags or the ordinary spawn and trade rules.</summary>
public sealed record KnubotClaimItem(string Hash, int TemplateId, int Quality) : KnubotEffect
{
    public override bool Check(KnubotContext context, KnubotPlan plan, KnubotEffectServices services)
    {
        plan.SlotsNeeded++;
        return !context.Player.IsDead && !context.Player.IsPersistenceQuarantined
            && context.Player.Inventory.Inventory.FindFreeSlot() >= 0;
    }

    public override void Apply(KnubotContext context, KnubotEffectServices services) => TryApply(this, context, services);

    protected override bool ApplyChecked(KnubotContext context, KnubotEffectServices services)
    {
        var player = context.Player;
        var inventory = player.Inventory.Inventory;
        int slot = inventory.FindFreeSlot();
        if (slot < 0 || !services.Minter.TryMint(Hash, Quality, ItemSource.Quest, out Item item)
            || item.LowId != TemplateId || item.HighId != TemplateId || item.Quality != Quality || item.StackCount != 1
            || item.Definition.UploadedNanoIds().Any(id => player.UploadedNanoIds.Contains(id)))
            return false;

        return services.InventoryActions.TryCommit(player, [new InventoryRowChange(item, inventory.Identity, slot, 1)],
            () => !player.IsDead && inventory.FindFreeSlot() == slot && CanClaim(player, services.Trades),
            () =>
            {
                if (!inventory.Add(slot, item))
                    throw new InvalidOperationException("Validated dialogue reward slot changed.");
                ModuleHooks.ItemMoved(player, item, ModuleHooks.Place(ItemPlaceKind.None), ModuleHooks.Place(ItemPlaceKind.Inventory));
                player.Session?.Send(new AddTemplateMessage
                {
                    Identity = player.Identity, LowId = item.LowId, HighId = item.HighId, Quality = item.Quality, Count = 1
                });
            });
    }

    // Unlike ordinary Unique, a possession-limited claim must also account for banked items.
    bool CanClaim(Player player, TradeService trades)
    {
        var inventory = player.Inventory;
        if (player.Playfield?.GetService<IInventoryRepository>() is not { } repository
            || UniqueItems.Holds(player, TemplateId, TemplateId))
            return false;

        var bags = new HashSet<int>();
        bool CheckRows(IReadOnlyList<ItemInstanceRecord> rows)
        {
            foreach (var row in rows)
            {
                if (row.LowId == TemplateId || row.HighId == TemplateId)
                    return false;
                if ((IdentityType)row.ItemType is IdentityType.Container or IdentityType.Backpack)
                    bags.Add(row.InstanceId);
            }
            return true;
        }

        if (!inventory.Bank.IsHydrated && !CheckRows(repository.GetBankItems(player.Identity.Instance)))
            return false;
        var roots = inventory.EnumerateHeldItems().Concat(inventory.Bank.Content.Values);
        // An offer is removed from its carried page but remains owned until settlement.
        if (trades.TryGetSession(player, out var session))
            roots = roots.Concat(session.OfferFor(player).Items.Values);
        foreach (var held in roots)
        {
            if (held.LowId == TemplateId || held.HighId == TemplateId)
                return false;
            if (InventoryMoveService.IsBagItem(held))
                bags.Add(held.InstanceId);
        }
        // Read descendants of unopened bags in batches. An open page supersedes its possibly stale saved rows.
        var visited = new HashSet<int>();
        while (bags.Count > 0)
        {
            var pending = new List<int>();
            int[] level = bags.ToArray();
            bags.Clear();
            foreach (int id in level)
            {
                if (id <= 0)
                    return false;
                if (!visited.Add(id))
                    continue;
                if (!inventory.TryGetBackpackPage(new Identity { Type = IdentityType.Container, Instance = id }, out var page)
                    || !page.IsHydrated)
                {
                    pending.Add(id);
                    continue;
                }
                foreach (var held in page.Content.Values)
                {
                    if (held.LowId == TemplateId || held.HighId == TemplateId)
                        return false;
                    if (InventoryMoveService.IsBagItem(held))
                        bags.Add(held.InstanceId);
                }
            }
            if (pending.Count > 0 && !CheckRows(repository.GetContainerItems(pending)))
                return false;
        }
        return true;
    }
}

/// <summary><c>{spawn ITEMHASH QL [count]}</c>: mints the item into the player's inventory.</summary>
public sealed record KnubotSpawnItem(string Hash, int? Quality, int Count) : KnubotEffect
{
    /// <summary>The written QL, or the player's level when <see cref="Quality"/> is null (<c>level</c>).</summary>
    int QualityFor(KnubotContext context) => Quality ?? context.Player.Stats.GetOrOne(CharacterStat.Level);

    public override bool Check(KnubotContext context, KnubotPlan plan, KnubotEffectServices services)
    {
        if (!services.Minter.TryRollIds(Hash, QualityFor(context), out _, out _, out _))
            return false;

        plan.SlotsNeeded += Count;
        return true;
    }

    public override void Apply(KnubotContext context, KnubotEffectServices services)
    {
        for (int i = 0; i < Count; i++)
        {
            if (!services.Minter.TryMint(Hash, QualityFor(context), ItemSource.Quest, out Item item))
                continue;
            if (UniqueItems.WouldDuplicate(context.Player, item, out string uniqueName))
            {
                Helpers.ClientFeedback.SendFormatted(context.Player, Helpers.ClientFeedback.AlreadyHaveUniqueItem, uniqueName);
                continue;
            }

            KnubotItems.Give(context.Player, item, services.Flush);
        }
    }
}

/// <summary>
/// <c>{take ITEMHASH [count]}</c>: takes carried main-inventory items minted from the hash, any QL (Windcaller Karrec's
/// "Give it to me!" takes the Bronto Burger and Maddy's Credit Card without a Give Item window). The line fails up
/// front when the player does not carry enough.
/// </summary>
public sealed record KnubotTakeItem(HashSet<int> TemplateIds, int Count) : KnubotEffect
{
    public override bool Check(KnubotContext context, KnubotPlan plan, KnubotEffectServices services)
        => KnubotItems.CountCarried(context.Player, TemplateIds) >= Count;

    public override void Apply(KnubotContext context, KnubotEffectServices services)
    {
        Player player = context.Player;
        Container page = player.Inventory.Inventory;
        int remaining = Count;
        foreach (var (placement, item) in page.Content.ToArray())
        {
            if (remaining <= 0)
                break;
            if (item == null || item.Locked || (!TemplateIds.Contains(item.LowId) && !TemplateIds.Contains(item.HighId)))
                continue;

            int stack = Math.Max(1, item.StackCount);
            if (stack > remaining)
            {
                if (item.TakeFromStack(player, page, placement, remaining))
                    remaining = 0;
                continue;
            }

            var slot = new Identity { Type = page.Identity.Type, Instance = placement };
            if (!services.InventoryActions.TryDelete(player, slot, item.InstanceId))
                continue;

            remaining -= stack;
            player.Session?.Send(new CharacterActionMessage
            {
                Identity = player.Identity, Action = CharacterActionType.DeleteItem, Target = slot
            });
        }
    }
}

/// <summary><c>{shop}</c> or <c>{shop CATEGORY}</c>: opens the NPC's native vendor window.</summary>
public sealed record KnubotOpenShop(string? Category = null) : KnubotEffect
{
    VendingMachine? FindShop(KnubotContext context)
        => Category == null ? context.Npc.Shop : context.Npc.FindNanoServiceShop(Category);

    public override bool Check(KnubotContext context, KnubotPlan plan, KnubotEffectServices services)
        => FindShop(context) != null;

    public override void Apply(KnubotContext context, KnubotEffectServices services)
    {
        if (FindShop(context) is { } shop)
            services.Trades.TryOpenShop(context.Player, shop);
    }
}

/// <summary>Runs an existing authored action from the currently bound conversation.</summary>
public sealed record KnubotInteraction(string Key) : KnubotEffect
{
    public override bool Check(KnubotContext context, KnubotPlan plan, KnubotEffectServices services)
        => context.AuthoredQuests?.CanUseConversationAction(context.Player, Key) == true;

    public override void Apply(KnubotContext context, KnubotEffectServices services)
        => ApplyChecked(context, services);

    protected override bool ApplyChecked(KnubotContext context, KnubotEffectServices services)
        => context.AuthoredQuests?.TryExecuteAction(context.Player, Key) == true;
}

/// <summary><c>{opentrade}</c>: opens the NPC's Give Item window for the script's Trades.</summary>
public sealed record KnubotOpenTrade : KnubotEffect
{
    public override bool Check(KnubotContext context, KnubotPlan plan, KnubotEffectServices services)
    {
        if (context.Script.TimedTrade == null)
            return context.Script.Trades.Length != 0;

        return services.AuthoredQuests?.CanOpenTimedTrade(context.Player, context.Npc, context.Script) == true;
    }

    public override void Apply(KnubotContext context, KnubotEffectServices services)
        => services.Trades.TryOpenKnubot(context.Player, context.Npc,
            context.Script.TimedTrade?.Prompt ?? KnubotService.TradeText(context.Npc), context.Script.TradeSlots,
            usesAuthoredTurnIn: context.Script.UsesAuthoredTurnIn, allowMultipleItems: context.Script.HasQuestTurnIn);
}

/// <summary>
/// <c>{givebuff NANOID}</c>: the NPC lands the nano on the player at once, as a service (no cast bar, nano cost or
/// recharge; the Portal Technician's Shadowlands charge 239825).
/// </summary>
public sealed record KnubotGiveBuff(int NanoId) : KnubotEffect
{
    public override bool Check(KnubotContext context, KnubotPlan plan, KnubotEffectServices services)
        => !context.Player.IsDead && context.Player.Playfield != null;

    public override void Apply(KnubotContext context, KnubotEffectServices services)
    {
        PlayfieldInstance playfield = context.Player.Playfield!;
        Nanos.NanoRuntime.TryApplyImmediate(
            context.Npc,
            context.Player,
            NanoId,
            playfield.GetRequiredService<IItemBuilder>(),
            playfield.GetRequiredService<Data.IInventoryRepository>(),
            DateTime.UtcNow);
    }
}

/// <summary>
/// <c>{useitem ITEMHASH}</c> or <c>{useitem ITEMID}</c>: the item's OnUse runs on the player, nothing goes to the inventory. For live's virtual
/// items (Null flag) that apply a service: Specialization Item - First..Fourth Spec 229611-229613/229614 set
/// Specialization for Professor Dedlock.
/// </summary>
public sealed record KnubotUseItem(int ItemId) : KnubotEffect
{
    public override bool Check(KnubotContext context, KnubotPlan plan, KnubotEffectServices services)
        => !context.Player.IsDead && context.Player.Playfield != null;

    public override void Apply(KnubotContext context, KnubotEffectServices services)
    {
        PlayfieldInstance playfield = context.Player.Playfield!;
        IItemBuilder items = playfield.GetRequiredService<IItemBuilder>();
        Item item = items.Create(ItemId, ItemId, 1, ItemSource.Quest);
        item.Definition.ExecuteOnUseSpells(context.Player, playfield.GetRequiredService<Data.IInventoryRepository>(), items, source: context.Player);
        context.Player.FlushDirtyStats();
    }
}

/// <summary>An authored one-way destination, dispatched through the existing playfield transfer path.</summary>
public sealed record KnubotTeleport(int PlayfieldId, float X, float Y, float Z,
    int? SourceId = null, Quaternion? Heading = null) : KnubotEffect
{
    internal static bool AuthoredPlayfieldExists(IGameData gameData, int playfieldId)
    {
        if (playfieldId <= 0)
            return false;

        try
        {
            return gameData.GetPlayfieldMetaData(playfieldId) != null;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    public override bool Check(KnubotContext context, KnubotPlan plan, KnubotEffectServices services)
        => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Z)
            && context.Player.Playfield is PlayfieldInstance source && context.Player.Session is IZoneSession session
            && Current(context.Player, source, session) && AtGuide(context, source)
            && AuthoredPlayfieldExists(source.GetRequiredService<IGameData>(), PlayfieldId);

    public override void Apply(KnubotContext context, KnubotEffectServices services)
        => TryApply(this, context, services);

    protected override bool ApplyChecked(KnubotContext context, KnubotEffectServices services)
    {
        Player player = context.Player;
        if (player.Playfield is not PlayfieldInstance source || player.Session is not IZoneSession session
            || !Current(player, source, session))
            return false;

        bool StillAtGuide() => Current(player, source, session) && AtGuide(context, source);
        var landing = new Vector3(X, Y, Z);
        if (source.Identity.Instance == PlayfieldId)
        {
            player.TeleportWithinPlayfield(source.SnapFeetToFloor(landing));
            ForgetReturn(source, player);
            return true;
        }

        // Prepare runs before World admits a remote transfer and therefore must leave the player's state intact.
        var remote = new RemoteArrival(landing, Heading, Kind: AORebirth.World.Contracts.V1.ArrivalKind.ArrivalTeleport,
            Prepare: StillAtGuide);
        bool called = false;
        bool accepted = false;
        bool queued = source.GetRequiredService<PlayfieldManager>().WithPlayfield(PlayfieldId, player, destination =>
        {
            called = true;
            if (!StillAtGuide())
                return;

            Vector3 snapped = destination.SnapFeetToFloor(landing);
            accepted = session is ZoneSession zone
                ? zone.TransferToPlayfield(destination, snapped, Heading ?? player.Rotation,
                    () => !player.IsDead && player.Inventory.IsHydrated && AtGuide(context, source))
                : Heading == null ? session.TransferToPlayfield(destination, snapped)
                    : session.TransferToPlayfield(destination, snapped, Heading);
            if (accepted)
                ForgetReturn(source, player);
        }, remote);

        // A queued load/resolve is an accepted request, not a successful arrival. Existing transfer recovery owns failures.
        return queued && (!called || accepted);
    }

    // A source-bound dialogue can outlive its NPC while the destination is loading.
    bool AtGuide(KnubotContext context, PlayfieldInstance source)
        => SourceId == null || (source.Identity.Instance == SourceId && !context.Npc.IsDead
            && ReferenceEquals(context.Npc.Playfield, source)
            && source.GetRequiredService<DynelRegistry>().TryGet(context.Npc.Identity, out var guide)
            && ReferenceEquals(guide, context.Npc)
            && context.Player.GetEdgeDistanceTo(context.Npc) <= LootableDynel.OpenRange);

    static bool Current(Player player, PlayfieldInstance source, IZoneSession session)
        => !source.IsDisposed && ReferenceEquals(player.Playfield, source) && ReferenceEquals(player.Session, session)
            && ReferenceEquals(session.Player, player) && session.State == SessionState.InPlay
            && !session.IsClosed && !session.IsTransferring
            && !player.IsDead && !player.IsPersistenceQuarantined && player.Inventory.IsHydrated
            && source.IsAuthoritativePlayer(player);

    static void ForgetReturn(PlayfieldInstance source, Player player)
    {
        player.Stats.Set(CharacterStat.ExternalPlayfieldInstance, 0, StatDetail.Base, dirty: true);
        player.Stats.Set(CharacterStat.ExternalDoorInstance, 0, StatDetail.Base, dirty: true);
        source.GetService<WorldSimulationAccess>()?.Instance?.ForgetCharacterTriggers(player.Identity.Instance);
    }
}

/// <summary>Main-inventory item helpers shared by conditions and effects.</summary>
public static class KnubotItems
{
    public static int CountCarried(Player player, HashSet<int> templateIds)
    {
        if (!player.Inventory.IsHydrated)
            return 0;

        int count = 0;
        foreach (Item item in player.Inventory.Inventory.Content.Values)
        {
            if (item != null && (templateIds.Contains(item.LowId) || templateIds.Contains(item.HighId)))
                count += Math.Max(1, item.StackCount);
        }

        return count;
    }

    public static int FreeSlots(Player player)
    {
        Container page = player.Inventory.Inventory;
        int used = 0;
        foreach (int slot in page.Content.Keys)
        {
            if (slot >= page.Offset && slot < page.Offset + page.Capacity)
                used++;
        }

        return page.Capacity - used;
    }

    public static void Give(Player player, Item item, InventoryFlushService flush)
    {
        if (InventoryStacking.TryGrantOntoStack(player, item, flush))
            return;

        // The first free inventory slot, else overflow (which keeps only its newest items).
        if (!player.Inventory.TryPlace(item, out Container page, out int slot))
            return;

        player.Inventory.MarkDirty(item, page, slot);
        flush.NotifyDirty(player);
        ModuleHooks.ItemMoved(player, item, ModuleHooks.Place(ItemPlaceKind.None), ModuleHooks.Place(ItemPlaceKind.Inventory));
        if (ReferenceEquals(page, player.Inventory.Overflow))
        {
            OverflowGrants.Send(player, item);
            OverflowGrants.Trim(player);
            return;
        }

        player.Session?.Send(new AddTemplateMessage
        {
            Identity = player.Identity,
            HighId = item.HighId,
            LowId = item.LowId,
            Quality = item.Quality,
            Count = item.StackCount
        });
    }
}
