namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Linq;
using System.Text;
using AORebirth.Core.GameData;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Tradeskills;

[TestClass]
public sealed class ActionMetadataTests
{
    static ItemTemplateCatalog Catalog => RequirementMaskTests.Catalog;
    readonly ItemBuilder items = new(Catalog, new StubInstanceIdAllocator(), new StubLogger());
    readonly StubInventoryRepository inventory = new();

    TriggerTestWorld World() => new(items: items, data: RequirementMaskTests.Data, templates: Catalog, trackPlayers: true);

    static void Prepare(Player player)
    {
        player.Stats.Set(CharacterStat.Level, 220);
        player.Stats.Set(CharacterStat.MaxNCU, 2000);
        player.Stats.Set(CharacterStat.MaxHealth, 100);
        player.Stats.Set(CharacterStat.Health, 50);
        player.Stats.Set(CharacterStat.MaxNanoEnergy, 100);
        player.Stats.Set(CharacterStat.CurrentNano, 40);
    }

    [TestMethod]
    public void FirstAidInitRetainsPairButDoesNotHealOrLock()
    {
        using var world = World();
        var kit = Catalog.Require(23314);
        var actor = world.First;
        Prepare(actor);
        Assert.IsFalse(kit.ExecuteSpells(EventType.OnActivate, actor, inventory, items, source: actor));
        Assert.AreEqual(50, actor.Stats.Get(CharacterStat.Health));
        Assert.IsFalse(actor.SkillLocks.IsDirty);
        CollectionAssert.AreEqual(new object[] { 3, 123, 1 }, kit.SpellList[EventType.OnActivate].Single().Arguments);
    }

    [TestMethod]
    public void IneligibleLockDoesNotRefuseAnUnrelatedBranch()
    {
        using var world = World();
        var actor = world.First;
        var booster = Catalog.Require(267167);
        var now = DateTime.UtcNow;
        actor.Stats.Set(CharacterStat.Breed, 1);
        actor.SkillLocks.Lock(16, 360, now);
        Assert.IsFalse(booster.TryFindActiveSkillLock(EventType.OnUse, actor, actor, now, out _, out _));
        actor.Stats.Set(CharacterStat.Breed, 3);
        Assert.IsTrue(booster.TryFindActiveSkillLock(EventType.OnUse, actor, actor, now, out int stat, out _));
        Assert.AreEqual(16, stat);
    }

    [TestMethod]
    public void WearTextPublishesOnlyToTheWearer()
    {
        using var world = World();
        var cloak = items.CreateWithNewInstance(245170, 245170, 1, ItemSource.Command);
        WearCastNano.ApplyItem(world.First, cloak, false, items, inventory);
        world.PublishPendingStats(world.First);
        var notice = world.FirstSession.Sent.OfType<FormatFeedbackMessage>().Single();
        var bytes = new ZoneMessageCodec().Serialize(notice, 0, world.First.Identity.Instance);
        StringAssert.Contains(Encoding.ASCII.GetString(bytes), "The cloak feels cold to the touch");
        Assert.IsFalse(world.SecondSession.Sent.OfType<FormatFeedbackMessage>().Any());
    }

    [TestMethod]
    public void TextWithoutAPlayerIsNotSuccessfulItemUse()
    {
        using var world = World();
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 9 }, items)
            { Playfield = world.Playfield };
        var row = Catalog.Require(245170).SpellList[EventType.OnWear].Single(s => s.Is(FunctionType.SystemText));
        Assert.IsFalse(ItemUseFunctions.TryExecute(245170, npc, world.First, row, inventory, items));
    }

    [TestMethod]
    public void CombinePublishesCreationTextOnlyAfterCommit()
    {
        using var world = new InventoryActionTests.World();
        var player = world.Player;
        var service = new TradeskillService(TradeskillCatalog.Load(GameDataPaths.ResolveRuntimeRoot()),
            world.Actions, new ItemBuilder(Catalog, world.Ids, new StubLogger()), Catalog, new StubLogger());
        var bag = player.Inventory.Inventory;
        var tool = new Identity { Type = IdentityType.Inventory, Instance = bag.Offset };
        var input = new Identity { Type = IdentityType.Inventory, Instance = bag.Offset + 1 };
        Assert.IsTrue(bag.Add(tool.Instance, items.CreateWithNewInstance(87814, 87814, 100, ItemSource.Command)));
        Assert.IsTrue(bag.Add(input.Instance, items.CreateWithNewInstance(157222, 157222, 100, ItemSource.Command)));
        int Notices() => world.Session.Messages.OfType<FormatFeedbackMessage>().Count(m =>
            Encoding.ASCII.GetString(new ZoneMessageCodec().Serialize(m, 0, player.Identity.Instance))
                .Contains("You did not manage to disarm", StringComparison.Ordinal));
        player.Stats.Set(CharacterStat.TrapDisarm, 200);
        player.Stats.Set(CharacterStat.BreakingEntry, 299);
        Assert.AreEqual(TradeskillService.CombineOutcome.Refused, service.TryCombineDrag(player, tool, input));
        Assert.AreEqual(0, Notices());
        player.Stats.Set(CharacterStat.BreakingEntry, 300);
        player.Stats.Set(CharacterStat.TrapDisarm, 199);
        Assert.AreEqual(TradeskillService.CombineOutcome.Refused, service.TryCombineDrag(player, tool, input));
        Assert.AreEqual(0, Notices());
        Assert.AreEqual(0, world.Persistence.Calls);
        player.Stats.Set(CharacterStat.TrapDisarm, 200);
        world.Persistence.BeforeCommit = _ => Assert.AreEqual(0, Notices());
        Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(player, tool, input));
        Assert.AreEqual(1, world.Persistence.Calls);
        Assert.AreEqual(1, bag.Content.Values.Count(item => item.LowId == 157341));
        Assert.AreEqual(1, Notices());
        service.TryCombineDrag(player, tool, input);
        Assert.AreEqual(1, Notices());
    }

    [TestMethod]
    [DataRow(0, 20009, "SCWR", 272383)]
    [DataRow(1, 20008, "RIWR", 272375)]
    [DataRow(2, 20010, "UNWR", 272391)]
    public void WrathPublishesAndRevokesOnlyTheMatchedAction(int side, int key, string code, int id)
    {
        using var world = World();
        var actor = world.First;
        Prepare(actor);
        actor.Stats.Set(CharacterStat.Side, side);
        var spell = NanoSpell.From(Catalog.Require(272374));
        Assert.AreEqual(BuffApplyDecision.Apply, actor.TryApplyBuff(spell, actor.Identity, DateTime.UtcNow, out _, out _));
        int hash = PerkActionCatalog.PackHash(code);
        Assert.AreEqual(new Player.PerkAction(id, key, hash), actor.PerkActions.Single());
        Assert.AreEqual(0, world.Second.PerkActions.Count);
        CheckAction(world.FirstSession, CharacterActionType.AddPerkAction, id, key, hash);
        Assert.AreEqual(BuffRemovalOutcome.Removed, NanoRuntime.TryCancelBuff(actor, spell.Id));
        Assert.AreEqual(0, actor.PerkActions.Count);
        Assert.AreEqual(BuffRemovalOutcome.NotFound, NanoRuntime.TryCancelBuff(actor, spell.Id));
        CheckAction(world.FirstSession, CharacterActionType.RemovePerkAction, id, key, hash);
        Assert.IsFalse(world.SecondSession.Sent.OfType<CharacterActionMessage>()
            .Any(m => m.Action is CharacterActionType.AddPerkAction or CharacterActionType.RemovePerkAction));
    }

    [TestMethod]
    public void InitReplacesOnlyFirstPairAndNeverChangesUseOrWearRequirements()
    {
        var kit = Catalog.Require(23314);
        var row = kit.SpellList[EventType.OnActivate].Single();
        var pairs = new System.Collections.Generic.List<ItemTemplate.ActionSkill>
            { new(123, -11), new(42, 9), new(123, -7) };
        ItemTemplate.ApplyActionSkill(pairs, row);
        CollectionAssert.AreEqual(new ItemTemplate.ActionSkill[] { new(123, 1), new(42, 9), new(123, -7) }, pairs);
        Assert.AreEqual(new ItemTemplate.ActionSkill(123, 1), kit.GetActionSkills(3).Single());
        Assert.AreEqual(new ItemTemplate.ActionSkill(27, 100), Catalog.Require(297805).GetActionSkills(3).Single());
        Assert.IsTrue(kit.Actions.Any(a => a.ActionType == (int)ActionType.ToUse && a.Requirements.Count > 0));
        foreach (var (id, trigger, action, key, value) in new[]
        {
            (152031, EventType.OnUse, 3, 162, 1),
            (248209, EventType.OnWear, 6, 156, 500)
        })
        {
            var template = items.CreateTemplate(id, id, 1);
            Assert.AreEqual(0, template.GetActionSkills(action).Count);
            var descriptor = template.SpellList[trigger].Single(s => s.Is(FunctionType.AddSkill));
            CollectionAssert.AreEqual(new object[] { action, key, value }, descriptor.Arguments);
            ItemTemplate.ApplyActionSkill(pairs, descriptor);
            Assert.AreEqual(new ItemTemplate.ActionSkill(key, value), pairs.Last());
        }
        Assert.AreEqual(5, pairs.Count);
    }

    [TestMethod]
    [DataRow(55695, true)]
    [DataRow(248798, false)]
    [DataRow(248799, false)]
    [DataRow(248807, false)]
    [DataRow(248808, false)]
    [DataRow(248811, false)]
    [DataRow(248812, false)]
    public void PreparedLockUsesOnlyTheIntendedRoleAndExpiresExactly(int id, bool patient)
    {
        using var world = World();
        var template = Catalog.Require(id);
        var row = template.SpellList[EventType.OnUse].Single(s => s.Is(FunctionType.LockSkill));
        Assert.IsTrue(ItemUseFunctions.TryReadSkillLock(row, out int stat, out int duration));
        var source = world.First;
        var target = world.Second;
        Prepare(source);
        Prepare(target);
        var correct = patient ? target : source;
        var wrong = patient ? source : target;
        Assert.AreSame(correct, template.ResolveApplyOn(target, source, row));
        var now = DateTime.UtcNow;
        wrong.SkillLocks.Lock(stat, duration * 2, now);
        Assert.IsFalse(template.TryFindActiveSkillLock(EventType.OnUse, target, source, now, out _, out _));
        Assert.IsTrue(template.ExecuteOnUseSpells(target, inventory, items, source: source));
        Assert.IsTrue(correct.SkillLocks.IsLocked(stat, DateTime.UtcNow));
        correct.SkillLocks.Lock(stat, duration, now);
        var end = now.AddSeconds(duration);
        Assert.IsTrue(template.TryFindActiveSkillLock(EventType.OnUse, target, source, end.AddTicks(-1), out _, out _));
        Assert.IsFalse(template.TryFindActiveSkillLock(EventType.OnUse, target, source, end, out _, out _));
    }

    [TestMethod]
    public void SuccessfulFirstAidSpendsOneChargeAndLockedRetrySpendsNothing()
    {
        using var world = World();
        var player = world.First;
        Prepare(player);
        player.Stats.Set(CharacterStat.FirstAid, 100);
        var kit = items.CreateWithNewInstance(23314, 23314, 1, ItemSource.Command);
        var slot = new Identity { Type = IdentityType.Inventory, Instance = player.Inventory.Inventory.Offset };
        kit.StackCount = 3;
        Assert.IsTrue(player.Inventory.Inventory.Add(slot.Instance, kit));
        var uses = new ItemUseService(world.Playfield, new StubLogger(),
            world.Playfield.GetRequiredService<InventoryMoveService>(), inventory, items);
        Assert.AreNotEqual(ItemUseStart.Rejected, uses.TryBegin(player, slot, kit));
        uses.Tick(10);
        Assert.AreEqual(2, kit.StackCount);
        int hp = player.Stats.Get(CharacterStat.Health);
        Assert.IsTrue(hp is >= 60 and <= 62);
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBegin(player, slot, kit));
        Assert.AreEqual(hp, player.Stats.Get(CharacterStat.Health));
        Assert.AreEqual(2, kit.StackCount);
        Assert.AreEqual(1, world.FirstSession.Sent.OfType<TemplateActionMessage>().Count(m => m.ItemLowId == 23314));
    }

    [TestMethod]
    public void CancellationTextDoesNotFireOnExpiryOrReplay()
    {
        using var world = World();
        var owner = world.First;
        Prepare(owner);
        var spell = NanoSpell.From(Catalog.Require(287559));
        var now = DateTime.UtcNow;
        int Notices() => world.FirstSession.Sent.OfType<FormatFeedbackMessage>().Count(m =>
            Encoding.ASCII.GetString(new ZoneMessageCodec().Serialize(m, 0, owner.Identity.Instance))
                .Contains("Cancelling the Zazen Stance", StringComparison.Ordinal));
        Assert.AreEqual(BuffApplyDecision.Apply, owner.TryApplyBuff(spell, owner.Identity, now, out var active, out _));
        NanoRuntime.Tick(owner, active!.ExpiresAtUtc);
        Assert.AreEqual(0, Notices());
        Assert.AreEqual(BuffApplyDecision.Apply, owner.TryApplyBuff(spell, owner.Identity, now, out _, out _));
        Assert.AreEqual(BuffRemovalOutcome.Removed, NanoRuntime.TryCancelBuff(owner, spell.Id));
        Assert.AreEqual(BuffRemovalOutcome.NotFound, NanoRuntime.TryCancelBuff(owner, spell.Id));
        Assert.AreEqual(1, Notices());
    }

    [TestMethod]
    public void TimedSpecialRequiresBothWireKeysAndAValidFightingTarget()
    {
        using var world = World();
        var session = new RecordingZoneSession { State = SessionState.InPlay };
        var actor = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 10 }, new StubLogger(), items)
        {
            Playfield = world.Playfield, Session = session, PerkActionCatalog = PerkActionCatalog.Load(GameDataPaths.ResolveRuntimeRoot())
        };
        session.BindPlayer(actor);
        actor.Inventory.Apply(new CharacterHydrationResult(), actor.Identity.Instance, items);
        world.Registry.Register(actor);
        world.Locality.RegisterDynel(actor);
        Prepare(actor);
        actor.Stats.Set(CharacterStat.Side, 1);
        actor.Stats.Set(CharacterStat.AMSModifier, 10000);
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 11 }, items)
        {
            Playfield = world.Playfield, Attackable = true
        };
        npc.Stats.Set(CharacterStat.MaxHealth, 100000);
        npc.Stats.Set(CharacterStat.Health, 100000);
        world.Registry.Register(npc);
        world.Locality.RegisterDynel(npc);
        actor.SetTarget(npc.Identity);
        var uses = new ItemUseService(world.Playfield, new StubLogger(),
            world.Playfield.GetRequiredService<InventoryMoveService>(), inventory, items);
        int hash = PerkActionCatalog.PackHash("RIWR");
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(actor, actor, 272374, items, inventory, DateTime.UtcNow));
        Assert.AreEqual(1, actor.PerkActions.Count);
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBeginPerkAction(actor, hash, 20008));
        actor.SetFightingTarget(npc.Identity);
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBeginPerkAction(actor, hash, 20009));
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBeginPerkAction(actor, PerkActionCatalog.PackHash("SCWR"), 20008));
        Assert.IsFalse(actor.SkillLocks.IsDirty);
        Assert.AreNotEqual(ItemUseStart.Rejected, uses.TryBeginPerkAction(actor, hash, 20008));
        uses.Tick(5);
        Assert.IsTrue(npc.Stats.Get(CharacterStat.Health) < 100000);
        Assert.IsTrue(actor.SkillLocks.IsLocked(105, DateTime.UtcNow));
        Assert.IsFalse(npc.SkillLocks.IsDirty);
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBeginPerkAction(actor, hash, 20008));
        Assert.AreEqual(1, session.Sent.OfType<TemplateActionMessage>().Count(m => m.Action == TemplateActionType.PerkAction));
    }

    [TestMethod]
    public void HydratedBaneExpiresAndCannotBeReused()
    {
        using var world = World();
        var owner = world.First;
        Prepare(owner);
        var until = DateTime.UtcNow.AddMinutes(4);
        var spell = NanoSpell.From(Catalog.Require(230405));
        Assert.IsNotNull(owner.TryRestoreBuff(spell, owner.Identity, 33, until));
        owner.SendPerkActions();
        int hash = PerkActionCatalog.PackHash("BNOE");
        CheckAction(world.FirstSession, CharacterActionType.AddPerkAction, 230400, 20002, hash);
        NanoRuntime.Tick(owner, until);
        Assert.AreEqual(0, owner.PerkActions.Count);
        CheckAction(world.FirstSession, CharacterActionType.RemovePerkAction, 230400, 20002, hash);
        Assert.IsFalse(owner.TryPreparePerkAction(hash, out _, 20002));
    }

    [TestMethod]
    public void UnownedGrantNeverTurnsAnItemIntoASuccessfulUse()
    {
        using var world = World();
        var doll = Catalog.Require(211296);
        Assert.IsFalse(doll.CanBindUseRequirements(world.First, world.First));
        Assert.IsFalse(doll.ExecuteOnUseSpells(world.First, inventory, items, source: world.First));
        Assert.AreEqual(0, world.First.PerkActions.Count);
    }

    [TestMethod]
    [DataRow(1019, 10019, 248164, 1314149459)]
    [DataRow(1039, 11039, 248244, 1347766341)]
    public void RankGrantAndRemovalUseTheAuthoredKey(int rank, int key, int id, int hash)
    {
        using var world = World();
        var session = new RecordingZoneSession { State = SessionState.InPlay };
        var player = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 10 }, new StubLogger(), items)
        {
            Playfield = world.Playfield, Session = session, PerkCatalog = PerkCatalog.Load(GameDataPaths.ResolveRuntimeRoot())
        };
        session.BindPlayer(player);
        player.Inventory.Apply(new CharacterHydrationResult(), player.Identity.Instance, items);
        world.Registry.Register(player);
        world.Locality.RegisterDynel(player);
        Prepare(player);
        player.LoadTrainedPerks([rank]);
        player.SendPerkActions();
        CheckAction(session, CharacterActionType.AddPerkAction, id, key, hash);
        Assert.IsTrue(player.TryUntrainPerk(rank));
        CheckAction(session, CharacterActionType.RemovePerkAction, id, key, hash);
        Assert.IsFalse(player.TryPreparePerkAction(hash, out _, key));
    }

    [TestMethod]
    public void DuplicateKeyRemovalKeepsTheOtherOwnersGrant()
    {
        using var world = World();
        var player = world.First;
        Prepare(player);
        player.Stats.Set(CharacterStat.Side, 1);
        var now = DateTime.UtcNow;
        foreach (int nano in new[] { 210730, 285164 })
            Assert.IsNotNull(player.TryRestoreBuff(NanoSpell.From(Catalog.Require(nano)), player.Identity, nano, now.AddMinutes(2)));
        player.SendPerkActions();
        Assert.AreEqual(2, player.PerkActions.Count(a => a.Slot == 20000));
        Assert.AreEqual(BuffRemovalOutcome.Removed, player.TryRemoveBuff(285164, BuffRemovalReason.Expired, out _));
        var view = new System.Collections.Generic.List<int>();
        foreach (var notice in world.FirstSession.Sent.OfType<CharacterActionMessage>())
        {
            if (notice.Parameter1 != 20000)
                continue;
            if (notice.Action == CharacterActionType.RemovePerkAction)
                view.RemoveAt(0);
            if (notice.Action == CharacterActionType.AddPerkAction)
                view.Add(notice.Target.Instance);
        }
        Assert.AreEqual(210894, view.Single());
        Assert.AreEqual(210894, player.PerkActions.Single().ActionTemplateId);
    }

    [TestMethod]
    public void CanonicalPairsLocksAndGrantsPreserveTheirTypedOperands()
    {
        int pairs = 0, locks = 0, grants = 0;
        foreach (var template in Catalog.Templates)
        foreach (var row in template.SpellList.Values.SelectMany(x => x))
        {
            if (row.Is(FunctionType.AddSkill))
            {
                Assert.AreEqual(3, row.ArgumentCount);
                Assert.IsTrue(row.TryReadInt(2, out _));
                pairs++;
            }
            if (row.Is(FunctionType.LockSkill))
            {
                Assert.AreEqual(template.Stats.TryGetValue(CharacterStat.SkillTimeOnSelectedTarget, out int flag)
                    && flag != 0 ? 3 : 2, row.Target);
                Assert.IsTrue(ItemUseFunctions.TryReadSkillLock(row, out _, out _));
                locks++;
            }
            if (row.Is(FunctionType.AddAction))
            {
                Assert.IsTrue(row.TryReadInt(3, out int id) && Catalog.TryGet(id, out _));
                grants++;
            }
        }
        Assert.AreEqual(5764, pairs);
        Assert.AreEqual(5748, locks);
        Assert.AreEqual(530, grants);
    }

    static void CheckAction(RecordingZoneSession session, CharacterActionType type, int id, int key, int hash)
    {
        var message = session.Sent.OfType<CharacterActionMessage>().Single(m => m.Action == type);
        var bytes = new ZoneMessageCodec().Serialize(message, 0, session.Player!.Identity.Instance);
        int Word(int offset) => BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(offset + 16, 4));
        Assert.AreEqual(0x5e477770, Word(0));
        Assert.AreEqual(session.Player.Identity.Instance, Word(8));
        Assert.AreEqual((int)type, Word(13));
        Assert.AreEqual(id, Word(25));
        Assert.AreEqual(key, Word(29));
        Assert.AreEqual(hash, Word(33));
    }
}
