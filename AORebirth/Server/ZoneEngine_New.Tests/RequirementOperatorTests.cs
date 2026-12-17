namespace ZoneEngine_New.Tests;

using System;
using System.Reflection;
using AORebirth.Enums;
using AORebirth.World.Contracts.V1;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Movement;
using ZoneEngine_New.Core.Teams;

[TestClass]
public sealed class RequirementOperatorTests
{
    static ItemRequirement Row(int op, int a = 0, int b = 0) => new() { Operator = op, StatNumber = a, Value = b };

    static RequirementSubject Subject(Character actor) => new(stat => actor.Stats.Get(stat), actor.ResolveRequirement);

    [TestMethod]
    [DataRow(130, false, true, false)]
    [DataRow(131, true, false, false)]
    [DataRow(132, false, false, true)]
    [DataRow(133, true, false, true)]
    public void TwoStatComparisonsReadBothSignedWordsFromOneActor(int op, bool low, bool equal, bool high)
    {
        var test = Row(op, (int)CharacterStat.Intelligence, (int)CharacterStat.Sense);
        bool? Compare(int left, int right) => ItemTemplate.EvaluateProgram(
            [Row(18), test], new(new(_ => 17), null, new(key => key == CharacterStat.Intelligence ? left : right)));
        Assert.AreEqual<bool?>(low, Compare(int.MinValue, int.MaxValue));
        Assert.AreEqual<bool?>(equal, Compare(-1, -1));
        Assert.AreEqual<bool?>(high, Compare(int.MaxValue, int.MinValue));
        Assert.IsNull(Compare(0, (int)CharacterStat.Unset));
        Assert.IsNull(Compare((int)CharacterStat.Unset, 0));
        Assert.IsFalse(ItemTemplate.MeetsRequirements([test, Row(42)], _ => (int)CharacterStat.Unset));
    }

    [TestMethod]
    public void PackedPetLimitUsesStat251AndWrappedMagnitude()
    {
        bool Room(int pets, int limit) => ItemTemplate.MeetsRequirements([Row(66, 0, limit)],
            stat => stat == CharacterStat.Pets ? pets : -1);
        Assert.IsTrue(Room(0, 7001));
        Assert.IsFalse(Room(1 << 28, 7001));
        Assert.IsTrue(Room(1 << 28, -7001));
        Assert.IsFalse(Room(0, -7001));
        Assert.IsTrue(Room(0, 8001));
        Assert.IsFalse(Room(1, 8001));
        Assert.IsFalse(Room(0, int.MinValue));
        Assert.IsFalse(Room(0, 0));
    }

    [TestMethod]
    public void LearnedFormulaMustResolveAndZeroBypassesEitherPolarity()
    {
        var actor = TestWorld.CreatePlayer(1);
        foreach (var positive in new[] { true, false })
        {
            Operator op = positive ? Operator.HasFormula : Operator.HasNotFormula;
            var check = Row((int)op);
            Assert.AreEqual<bool?>(true, actor.ResolveRequirement(check));
            check.Value = 7;
            Assert.AreEqual<bool?>(!positive, actor.ResolveRequirement(check));
            actor.UploadedNanoIds.Add(7);
            Assert.IsNull(actor.ResolveRequirement(check));
            actor.UploadedNanoIds.Remove(7);
            Assert.AreEqual<bool?>(positive, RequirementPredicates.EvaluateFormula(op, 7, true, new Catalog()));
            Assert.AreEqual<bool?>(!positive, RequirementPredicates.EvaluateFormula(op, 8, true, new Catalog()));
        }
        Assert.IsFalse(ItemTemplate.MeetsRequirements([Row(36), Row(42)], _ => 0));
    }

    sealed class Catalog : IItemTemplateCatalog
    {
        public ItemTemplate Require(int id) => TryGet(id, out var item) ? item : throw new InvalidOperationException();
        public bool TryGet(int id, out ItemTemplate template)
        {
            template = new ItemTemplate { Id = id, IsNanoProgram = id == 7 };
            return id == 7;
        }
    }

    [TestMethod]
    public void OnlyExplicitRolesCanSupplyNpcAndFamilyPredicates()
    {
        var actor = TestWorld.CreatePlayer(1);
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 10 }, new StubItemBuilder());
        var context = new ItemTemplate.RequirementContext(Subject(actor), Subject(npc), Subject(actor));
        bool? Read(int op, int b) => ItemTemplate.EvaluateProgram([Row(op, 0, b)], context);
        Assert.AreEqual<bool?>(false, Read(44, 1));
        Assert.AreEqual<bool?>(true, Read(44, 2));
        Assert.AreEqual<bool?>(false, Read(44, 3));
        Assert.IsNull(Read(44, 14));
        npc.Stats.Set(CharacterStat.NPCFamily, 89);
        Assert.AreEqual<bool?>(false, Read(122, 2));
        npc.Stats.Set(CharacterStat.NPCFamily, 90);
        Assert.AreEqual<bool?>(true, Read(122, 2));
        npc.Stats.Set(CharacterStat.NPCFamily, 91);
        npc.Stats.Set(CharacterStat.NPCFlags, 2);
        Assert.AreEqual<bool?>(true, Read(122, 2));
        npc.Stats.Set(CharacterStat.NPCFlags, 1);
        Assert.AreEqual<bool?>(false, Read(122, 2));
        actor.Stats.Set(CharacterStat.NPCFamily, 90);
        Assert.AreEqual<bool?>(false, Read(122, 1));
        foreach (int id in new[] { 44, 70, 122, 124, 125 })
            Assert.IsNull(ItemTemplate.EvaluateProgram([Row(id, 0, 2), Row(42)], context with { User = null }));
    }

    [TestMethod]
    public void PairChecksSourceFirstAndKeepsTheDestinationFrameIndependent()
    {
        static ItemTemplate ItemWith(params ItemRequirement[] rows) => new()
        {
            Actions = [new ItemAction { ActionType = (int)ActionType.UseItemOnItem, Requirements = [.. rows] }]
        };
        var source = ItemWith(Row(0, (int)CharacterStat.Side, 1));
        var destination = ItemWith(Row(0, (int)CharacterStat.Team, 2));
        var reads = new System.Collections.Generic.List<CharacterStat>();
        int side = 1;
        var actor = new RequirementSubject(stat =>
        {
            reads.Add(stat);
            return stat == CharacterStat.Side ? side : 2;
        });
        Assert.IsTrue(source.MeetsItemPairRequirements(destination, actor));
        CollectionAssert.AreEqual(new[] { CharacterStat.Side, CharacterStat.Team }, reads);
        reads.Clear();
        side = 0;
        Assert.IsFalse(source.MeetsItemPairRequirements(destination, actor));
        CollectionAssert.AreEqual(new[] { CharacterStat.Side }, reads);
        Assert.IsFalse(destination.MeetsItemPairRequirements(source, actor));
        Assert.IsFalse(ItemWith(Row(117), Row(42)).MeetsItemPairRequirements(destination, actor));
        Assert.IsFalse(destination.MeetsItemPairRequirements(ItemWith(Row(18)), actor));
    }

    [TestMethod]
    public void TeamRequiresAResolvedTargetAndMatchingNonzeroTeamStat()
    {
        var row = Row(138, 0, 3);
        bool? Read(int user, int other) => ItemTemplate.EvaluateProgram([Row(26), row],
            new(new(_ => 7), new(_ => user), new(_ => other)));
        Assert.AreEqual<bool?>(false, Read(0, 0));
        Assert.AreEqual<bool?>(false, Read(7, 8));
        Assert.AreEqual<bool?>(true, Read(7, 7));
        Assert.IsNull(Read((int)CharacterStat.Unset, 7));
        var user = new RequirementSubject(_ => 9, StoredStat: _ => 8);
        var target = new RequirementSubject(_ => 9, StoredStat: _ => 7);
        Assert.IsFalse(ItemTemplate.MeetsRequirements([Row(26), row], user, user, target));
        Assert.IsFalse(ItemTemplate.MeetsRequirements([row, Row(42)], _ => 7));
    }

    [TestMethod]
    public void ActiveInventoryLocationUsesMaskAndActualSlotType()
    {
        var item = new ItemTemplate { Actions = [new ItemAction {
            ActionType = (int)ActionType.ToUse, Requirements = [Row(88, 0, 2)] }] };
        Assert.IsFalse(item.MeetsActionRequirements(_ => 0, ActionType.ToUse));
        foreach (int type in new[] { 100, 101, 102, 103, 104, 107, 250, 251 })
        {
            var slot = new Identity { Type = (IdentityType)type, Instance = 64 };
            Assert.AreEqual(type == 104, item.MeetsActionRequirements(_ => 0, ActionType.ToUse, activeSlot: slot));
            Assert.AreEqual<bool?>(type is >= 101 and <= 103, RequirementPredicates.Location(slot, 1));
            Assert.AreEqual<bool?>(type > 250, RequirementPredicates.Location(slot, 4));
            Assert.AreEqual<bool?>(false, RequirementPredicates.Location(slot, 256));
        }
    }

    [TestMethod]
    public void ClientLiteralsCannotAuthorizeAnUnobservedServerDecision()
    {
        foreach (int id in new[] { 45, 104, 109, 115, 116, 117, 123, 127, 134 })
        {
            var gate = Row(id);
            Assert.AreEqual<bool?>(id != 123, RequirementPredicates.ClientLiteral((Operator)id));
            Assert.IsFalse(ItemTemplate.MeetsRequirements([gate], _ => 1));
            Assert.IsFalse(ItemTemplate.MeetsRequirements([gate, Row(42)], _ => 1));
            Assert.IsFalse(ItemTemplate.MeetsRequirements([Row(98), gate, Row(3)], _ => 1));
        }
        foreach (int b in new[] { 0, 1 })
            Assert.IsFalse(ItemTemplate.MeetsRequirements([Row(86, 0, b)], _ => 0, _ => true));
        foreach (int id in new[] { 80, 83, 129 })
            Assert.IsFalse(ItemTemplate.MeetsRequirements([Row(id), Row(42)], _ => 1));
    }

    [TestMethod]
    public void AuxiliarySideComesFromTriggerOwnerNotTheUserOrEventTarget()
    {
        var actor = TestWorld.CreatePlayer(1);
        var check = Row(114);
        var owner = new ItemTemplate { Actions = [new ItemAction
        {
            ActionType = (int)ActionType.ToTriggerTargetInVicinity, Requirements = [check]
        }] };
        actor.Stats.Set(CharacterStat.Side, 2);
        Assert.IsFalse(owner.MeetsVicinityRequirements(actor));
        owner.Stats[CharacterStat.Side] = 2;
        Assert.IsFalse(owner.MeetsVicinityRequirements(actor));
        owner.Stats[CharacterStat.Side] = 1;
        Assert.IsTrue(owner.MeetsVicinityRequirements(actor));
        Assert.IsFalse(ItemTemplate.MeetsRequirements([check, Row(42)], _ => 2));
    }

    [TestMethod]
    public void EntryChecksLiveAuxiliarySideWithoutGatingEarlierVicinityEvent()
    {
        using var world = new TriggerTestWorld();
        var actor = world.First;
        var owner = world.Add(1_000, 0, 0, 0);
        owner.Template.Actions.Add(new ItemAction
        {
            ActionType = (int)ActionType.ToTriggerTargetInVicinity, Requirements = [Row(114)]
        });
        foreach (EventType kind in new[] { EventType.OnTargetInVicinity, EventType.OnEnter })
            owner.Template.SpellList[kind] = [new ItemSpell { FunctionType = (int)FunctionType.Set, TickCount = 1,
                Target = 2, Arguments = [(int)CharacterStat.Strength, 9] }];
        actor.Stats.Set(CharacterStat.Side, 2);
        owner.Stats.Set(CharacterStat.Side, 2);
        Assert.IsFalse(world.Triggers.BeginEvent(owner, actor, EventType.OnEnter));
        Assert.IsTrue(world.Triggers.BeginEvent(owner, actor, EventType.OnTargetInVicinity));
        actor.Stats.Set(CharacterStat.Strength, 1);
        owner.Stats.Set(CharacterStat.Side, 1);
        Assert.IsTrue(world.Triggers.BeginEvent(owner, actor, EventType.OnEnter));
        Assert.AreEqual(9, actor.Stats.Get(CharacterStat.Strength));
    }

    [TestMethod]
    public void FlightRequiresRoleTwoAndTheCommandedMode()
    {
        var actor = TestWorld.CreatePlayer(1);
        var user = Subject(actor);
        var check = Row(70, 0, 2);
        Assert.IsFalse(ItemTemplate.MeetsRequirements([check], user, user, null));
        var vehicle = typeof(CharacterMotor).GetField("_sim", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(actor.Motor)!;
        vehicle.GetType().GetMethod("BeginFalling")!.Invoke(vehicle, null);
        Assert.AreEqual<bool?>(true, actor.ResolveRequirement(Row(89)));
        actor.Stats.Set(CharacterStat.IsVehicle, 1);
        actor.Motor.RefreshFlightAuthority();
        Assert.IsTrue(ItemTemplate.MeetsRequirements([check], user, user, null));
        Assert.IsFalse(ItemTemplate.MeetsRequirements([check], user, null, user));
        Assert.AreEqual<bool?>(false, actor.ResolveRequirement(Row(89)));
        Assert.IsFalse(ItemTemplate.MeetsRequirements([Row(89), Row(42)], _ => 0));
    }

    [TestMethod]
    public void GraceAndDisgraceAreIndependent()
    {
        var isolated = TestWorld.CreatePlayer(1);
        Assert.IsNull(isolated.ResolveRequirement(Row(119)));
        using var world = new TriggerTestWorld();
        var player = world.First;
        var gas = player.SuppressionGas;
        void SetFlag(string field) => gas.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(gas, true);
        Assert.AreEqual<bool?>(false, player.ResolveRequirement(Row(119)));
        SetFlag("_disgrace");
        Assert.AreEqual<bool?>(false, player.ResolveRequirement(Row(119)));
        SetFlag("_grace");
        Assert.AreEqual<bool?>(true, player.ResolveRequirement(Row(119)));
    }

    [TestMethod]
    public void TeleportInspectsTheRequestedActor()
    {
        using var world = new TriggerTestWorld();
        var caster = world.First;
        var patient = world.Second;
        var row = Row(124, 0, 2);
        patient.Stats.Set(CharacterStat.InPlay, 1);
        Assert.IsFalse(ItemTemplate.MeetsRequirements([row], Subject(patient), Subject(caster), Subject(patient)));
        caster.MarkClientInPlay(DateTime.UnixEpoch);
        Assert.IsTrue(ItemTemplate.MeetsRequirements([row], Subject(patient), Subject(caster), null));
        caster.Stats.Set(CharacterStat.InPlay, 1);
        caster.MarkServerInPlay(DateTime.UnixEpoch.AddMinutes(1));
        Assert.IsFalse(ItemTemplate.MeetsRequirements([row], Subject(patient), Subject(caster), null));
        Assert.IsFalse(ItemTemplate.MeetsRequirements([row], Subject(patient), null, Subject(patient)));
    }
}

public sealed partial class TeamServiceTests
{
    [TestMethod]
    public void RequirementRaidUsesTheWorldRosterEvenWithAnOrdinaryTeamStat()
    {
        using var fixture = new Fixture(withLocality: true);
        Player actor = fixture.Player(1);
        var row = new ItemRequirement { Operator = 121 };
        bool Check()
        {
            bool result = ItemTemplate.MeetsRequirements([row], stat => actor.Stats.Get(stat), actor.ResolveRequirement);
            Assert.AreEqual(fixture.Teams.GetTeam(actor)?.IsRaid == true, result);
            return result;
        }
        Assert.IsFalse(Check());
        var roster = new TeamState { TeamId = 0x2800100, Leader = actor.Identity.Instance };
        roster.Members.Add(new TeamMember { CharacterId = actor.Identity.Instance, RaidTeam = -1 });
        var receiver = typeof(TeamService).GetMethod("OnWorldMessage", BindingFlags.Instance | BindingFlags.NonPublic)!;
        void Publish(bool initial) => receiver.Invoke(fixture.Teams, [new WorldToService
        {
            Team = new TeamEvent { Update = new TeamUpdate { Team = roster, Sync = initial } }
        }]);
        Publish(true);
        Assert.IsFalse(Check());
        roster.Raid = true;
        Publish(false);
        Assert.IsTrue(Check());
        Assert.IsFalse(ItemTemplate.MeetsRequirements([row, new ItemRequirement { Operator = 42 }], _ => 0));
    }
}
