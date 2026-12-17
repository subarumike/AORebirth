namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.WorldSimulation;
using Vector3 = AORebirth.Core.Vector.Vector3;
using Quaternion = AORebirth.Core.Vector.Quaternion;

[TestClass]
public sealed class RequirementMaskUseTests
{
    readonly ItemBuilder items = new(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());

    TriggerTestWorld World(int field = 1, bool manager = false) =>
        new(items: items, data: RequirementMaskTests.Data, templates: RequirementMaskTests.Catalog,
            trackPlayers: manager, playfieldId: field);

    ItemUseService Uses(TriggerTestWorld world) => new(world.Playfield, new StubLogger(),
        world.Playfield.GetRequiredService<InventoryMoveService>(), new StubInventoryRepository(), items);

    [TestMethod]
    [DataRow(229885, 229884, 6)]
    [DataRow(230387, 230386, 3)]
    [DataRow(231024, 231011, 3)]
    public void CrystalRequiresCompleteSpecializationBeforeUploadAndConsumption(int id, int nano, int mask)
    {
        using var world = World();
        var uses = Uses(world);
        var player = world.First;
        var template = RequirementMaskTests.Catalog.Require(id);
        var crystal = items.CreateWithNewInstance(id, id, template.Quality, ItemSource.Command);
        var bag = player.Inventory.Inventory;
        var slot = new Identity { Type = IdentityType.Inventory, Instance = bag.Offset };
        Assert.IsTrue(bag.Add(slot.Instance, crystal));
        var program = template.Actions.Single(a => a.ActionType == (int)ActionType.ToUse).Requirements;
        foreach (var row in program)
        {
            if (row.Operator == (int)Operator.GreaterThan)
                player.Stats.Set((CharacterStat)row.StatNumber, row.Value + 1);
            if (row.Operator == (int)Operator.EqualTo)
                player.Stats.Set((CharacterStat)row.StatNumber, row.Value);
        }
        player.Stats.Set(CharacterStat.Expansion, 2);
        player.Stats.Set(CharacterStat.CurrentNano, 900);
        player.Stats.Set(CharacterStat.Health, 750);
        int charges = crystal.StackCount;
        int low = mask & -mask;
        foreach (int missing in new[] { 0, low, mask ^ low })
        {
            player.Stats.Set(CharacterStat.Specialization, missing);
            Assert.AreEqual(ItemUseStart.Rejected, uses.TryBegin(player, slot, crystal), $"specialization={missing}");
            Assert.IsFalse(uses.HasPending(player.Identity.Instance));
            Assert.IsFalse(crystal.Locked);
            Assert.AreSame(crystal, bag.Content[slot.Instance]);
            Assert.AreEqual(charges, crystal.StackCount);
            Assert.IsFalse(player.UploadedNanoIds.Contains(nano));
            Assert.AreEqual(900, player.Stats.Get(CharacterStat.CurrentNano));
            Assert.AreEqual(750, player.Stats.Get(CharacterStat.Health));
            Assert.AreEqual(0, Uploads());
        }

        player.Stats.Set(CharacterStat.Specialization, mask);
        Assert.AreNotEqual(ItemUseStart.Rejected, uses.TryBegin(player, slot, crystal));
        uses.Tick(61);
        Assert.IsFalse(uses.HasPending(player.Identity.Instance));
        Assert.IsTrue(player.UploadedNanoIds.Contains(nano));
        Assert.AreEqual(1, Uploads());
        Assert.IsFalse(bag.Content.ContainsKey(slot.Instance));

        int Uploads() => world.FirstSession.Sent.OfType<CharacterActionMessage>()
            .Count(m => m.Action == CharacterActionType.UploadNano && m.Parameter2 == nano);
    }

    [TestMethod]
    [DataRow(1405, 1, 1)]
    [DataRow(1405, 2000, 2000)]
    [DataRow(1405, 2001, 2000)]
    [DataRow(1405, 2003, 2002)]
    [DataRow(1406, 1, 1)]
    [DataRow(1406, 2001, 2000)]
    [DataRow(1407, 1, 1)]
    [DataRow(1407, 2001, 2000)]
    public void VicinityResetClearsOnlyBitZeroAfterFullMask(int field, int before, int after)
    {
        using var world = World(field);
        using var simulation = LoadWorld(world, field);
        var pos = RequirementMaskTests.Data.GetPlayfieldGeometry(field).Dynels!.Dynels
            .Single(d => d.TemplateId == 121525).Position;
        var actor = world.First;
        actor.MarkClientInPlay(DateTime.UnixEpoch);
        actor.Stats.Set(CharacterStat.MinMembers, before);
        world.Second.Stats.Set(CharacterStat.MinMembers, 2001);
        actor.Position = new Vector3(pos.X - 25, pos.Y, pos.Z);
        simulation.TickSoftTriggers(world.Playfield, 0.1);
        Assert.AreEqual(before, actor.Stats.Get(CharacterStat.MinMembers));
        actor.Position = new Vector3(pos.X, pos.Y, pos.Z);
        simulation.TickSoftTriggers(world.Playfield, 0.1);
        Assert.AreEqual(after, actor.Stats.Get(CharacterStat.MinMembers));
        Assert.AreEqual(2001, world.Second.Stats.Get(CharacterStat.MinMembers));
    }

    static PlayfieldWorldSimulation LoadWorld(TriggerTestWorld world, int field)
    {
        var data = RequirementMaskTests.Data;
        DestinationsCatalog.Instance.ConfigureRoot(data.RootPath);
        var simulation = PlayfieldWorldSimulation.Create(field, data.GetPlayfieldGeometry(field), null,
            DestinationsCatalog.Instance, data, new StubLogger(), RequirementMaskTests.Catalog);
        world.Playfield.WorldAccess.Instance = simulation;
        return simulation;
    }

    [TestMethod]
    public void SupplementalGridPlacementUsesItsOwnExpansionMask()
    {
        using var world = World(4604);
        var placement = RequirementMaskTests.Data.GetPlayfieldGeometry(4604).Dynels!.Dynels
            .Single(d => unchecked((uint)d.IdentityInstance) == 3221426684u);
        Assert.AreEqual(95351, placement.TemplateId);
        var owner = DynelEventSpells.WithOnUseFromDynel(RequirementMaskTests.Catalog.Require(placement.TemplateId),
            placement);
        var row = owner.SpellList[EventType.OnTargetInVicinity].Single();
        Assert.AreEqual(53142, row.FunctionType);
        var requirement = row.Requirements.Single();
        Assert.AreEqual((22, (int)CharacterStat.Expansion, 3),
            (requirement.Operator, requirement.StatNumber, requirement.Value));
        var actor = world.First;
        foreach (int expansion in new[] { 0, 1, 2, 3, 7 })
        {
            actor.Stats.Set(CharacterStat.Expansion, expansion);
            Assert.AreEqual(expansion is 3 or 7, row.MeetsRequirements(actor.Stats));
            // A passing predicate cannot assign a destination to an unhandled function.
            Assert.IsFalse(owner.ExecuteSpells(EventType.OnTargetInVicinity, actor,
                new StubInventoryRepository(), items, source: actor));
            Assert.AreSame(world.Playfield, actor.Playfield);
        }
    }

    [TestMethod]
    [DataRow(295085, 0, 655, 3440, 10, 1270)]
    [DataRow(295086, 0, 4107, 0, 0, 0)]
    [DataRow(295090, 0, 570, 2106, 1, 2765)]
    [DataRow(295093, 0, 120, 110, 10, 273)]
    [DataRow(295085, 5000, 4107, 0, 0, 0)]
    [DataRow(295086, 5000, 4001, 850, 35, 900)]
    [DataRow(295090, 5000, 4107, 0, 0, 0)]
    [DataRow(295093, 5000, 4107, 0, 0, 0)]
    public void TestliveObjectStillNeedsLevelAndTeamAndSelectsItsOwnTransfer(
        int id, int family, int field, int x, int y, int z)
    {
        using var source = World(manager: true);
        using var destination = World(field);
        using var simulation = LoadWorld(destination, field);
        Assert.IsTrue(destination.Playfield.HasCollision);
        var manager = source.Playfield.GetRequiredService<PlayfieldManager>();
        typeof(PlayfieldManager).GetField("_playfields", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(manager, new Dictionary<int, Playfield> { [field] = destination.Playfield });
        var player = source.First;
        var session = new TransferRecorder();
        session.BindPlayer(player);
        player.Session = session;
        player.Position = new Vector3(100, 0, 100);
        var terminal = source.Add(700, IdentityType.Terminal, RequirementMaskTests.Catalog.Require(id), player.Position);
        var uses = Uses(source);
        player.Stats.Set(CharacterStat.NPCFamily, family);
        player.Stats.Set(CharacterStat.Expansion, 0);
        player.Stats.Set(CharacterStat.Team, 0);
        player.Stats.Set(CharacterStat.Level, 0);
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBegin(player, terminal));
        player.Stats.Set(CharacterStat.Level, 1);
        player.Stats.Set(CharacterStat.Team, -1);
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBegin(player, terminal));
        Assert.IsFalse(uses.HasPending(player.Identity.Instance));
        Assert.IsNull(session.Destination);
        Assert.AreSame(source.Playfield, player.Playfield);

        player.Stats.Set(CharacterStat.Team, 0);
        Assert.AreNotEqual(ItemUseStart.Rejected, uses.TryBegin(player, terminal));
        uses.Tick(61);
        Assert.AreSame(destination.Playfield, session.Destination);
        Assert.AreEqual(1, session.Transfers);
        var expected = destination.Playfield.SnapFeetToFloor(new Vector3(x, y, z));
        if (field == 4107)
        {
            Assert.IsTrue(PortalDoorLandingResolver.TryResolveMidpointLanding(
                DestinationsCatalog.Instance, field, 6, out expected, out _));
            Assert.IsTrue(session.HasHeading);
        }
        Assert.AreEqual(expected.xf, session.Landing.xf, 0.01f);
        Assert.AreEqual(expected.yf, session.Landing.yf, 0.01f);
        Assert.AreEqual(expected.zf, session.Landing.zf, 0.01f);
    }

    sealed class TransferRecorder : IZoneSession
    {
        public SessionState State { get; set; } = SessionState.InPlay;
        public Player? Player { get; private set; }
        public Playfield? Destination { get; private set; }
        public Vector3 Landing { get; private set; } = new(0, 0, 0);
        public int Transfers { get; private set; }
        public bool HasHeading { get; private set; }
        public void BindPlayer(Player player) => Player = player;
        public void UnbindPlayer() => Player = null;

        public bool TransferToPlayfield(Playfield destination, Vector3 landing, Quaternion heading)
        {
            HasHeading = true;
            return TransferToPlayfield(destination, landing);
        }

        public bool TransferToPlayfield(Playfield destination, Vector3 landing)
        {
            Destination = destination;
            Landing = landing;
            Transfers++;
            return true;
        }

        public void Send(byte[] packet) { }
        public void Send(Message message) { }
        public void Send(MessageBody body) { }
        public void Send(MessageBody body, int sender, int receiver) { }
        public void SendInitiateCompression() { }
        public void Close() => State = SessionState.Closed;
    }
}
