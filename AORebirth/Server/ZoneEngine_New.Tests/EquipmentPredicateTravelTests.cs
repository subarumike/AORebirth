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
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.WorldSimulation;
using Quaternion = AORebirth.Core.Vector.Quaternion;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed class EquipmentPredicateTravelTests
{
    const int Aban = 226824, Thrak = 226994, Ring = 283498;
    const int Nascence = 234073, Fountain = 302907, Beacon = 259103, Transporter = 283496;
    const int StartingNano = 4000;
    readonly ItemBuilder items = new(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());

    [TestMethod]
    [DataRow(Aban, 4676, 297, 79, 208)]
    [DataRow(Thrak, 4677, 625, 18, 308)]
    public void TapNotumVeinRequiresAHudKeyAndSendsOnlyItsGarden(int id, int field, int x, int y, int z)
    {
        using var source = World();
        using var destination = World(field);
        using var simulation = LoadDestination(destination);
        var session = Track(source, destination);
        Player player = Prepare(source, Nascence);
        // A projected ACG pair deliberately makes the other garden a high-only match.
        var key = items.CreateWithNewInstance(id, id == Aban ? Thrak : Aban, 1, ItemSource.Command);
        var armor = player.Inventory.Armor;
        Assert.IsTrue(armor.Add(armor.Offset, key));
        AssertRejected(player, Nascence);
        Assert.AreEqual(0, session.Transfers);
        Assert.AreSame(key, armor.Remove(armor.Offset));

        var hud = player.Inventory.Equipment;
        var highOnly = items.CreateWithNewInstance(121567, id, 1, ItemSource.Command);
        Assert.IsTrue(hud.Add((int)WeaponSlots.Righthand, highOnly));
        AssertRejected(player, Nascence);
        Assert.AreSame(highOnly, hud.Remove((int)WeaponSlots.Righthand));
        Assert.IsTrue(hud.Add((int)WeaponSlots.Hud1, key));
        var completion = Begin(player, Nascence, 150);
        Assert.AreEqual(0, session.Transfers);
        NanoRuntime.Tick(player, completion);
        Assert.IsNull(player.PendingCast);
        Assert.AreEqual(StartingNano - 150, player.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsTrue(player.IsInNanoRecharge(completion));
        Assert.AreEqual(0, player.UsedNcu);
        Assert.AreSame(key, hud.Content[(int)WeaponSlots.Hud1]);
        AssertTransfer(player, session, destination, destination.Playfield.SnapFeetToFloor(new Vector3(x, y, z)));
    }

    [TestMethod]
    public void LosingTheGardenKeyDuringCastDoesNotMoveOrChargeTwice()
    {
        using var source = World();
        using var destination = World(4676);
        var session = Track(source, destination);
        Player player = Prepare(source, Nascence);
        var hud = player.Inventory.Equipment;
        var key = Mint(Aban);
        Assert.IsTrue(hud.Add((int)WeaponSlots.Hud1, key));
        var completion = Begin(player, Nascence, 150);
        Assert.AreSame(key, hud.Remove((int)WeaponSlots.Hud1));
        Assert.IsTrue(player.Inventory.Inventory.Add(player.Inventory.Inventory.Offset, key));
        NanoRuntime.Tick(player, completion);
        Assert.IsNull(player.PendingCast);
        Assert.AreEqual(StartingNano - 150, player.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsFalse(player.IsInNanoRecharge(completion));
        Assert.AreEqual(0, player.UsedNcu);
        Assert.AreEqual(0, session.Transfers);
        AssertReturnDoor(player, 123, 45);
    }

    [TestMethod]
    [DataRow(302723, 7)]
    [DataRow(302724, 9)]
    public void FountainOfLifeRequiresTheWholeArmorSetWithEitherSleeve(int sleeve, int sleeveSlot)
    {
        using var world = World();
        Player player = Prepare(world, Fountain);
        var armor = player.Inventory.Armor;
        foreach (var (id, slot) in new[] { (sleeve, sleeveSlot), (302730, 3), (302725, 4), (302726, 14),
                     (302727, 11), (302729, 5), (302722, 8) })
            Assert.IsTrue(armor.Add(armor.Offset + slot - 1, Mint(id)));
        var helmet = Mint(302728);
        var hud = player.Inventory.Equipment;
        Assert.IsTrue(hud.Add((int)WeaponSlots.Hud1, helmet));
        AssertRejected(player, Fountain);
        Assert.IsFalse(world.FirstSession.Sent.OfType<CastNanoSpellMessage>().Any());
        Assert.AreEqual(40, player.Stats.Get(CharacterStat.Health));
        Assert.AreSame(helmet, hud.Remove((int)WeaponSlots.Hud1));
        Assert.IsTrue(armor.Add(armor.Offset + 1, helmet));
        var completion = Begin(player, Fountain, 1000);
        NanoRuntime.Tick(player, completion);
        Assert.IsNull(player.PendingCast);
        Assert.AreEqual(StartingNano - 1000, player.Stats.Get(CharacterStat.CurrentNano));
        Assert.AreEqual(100, player.Stats.Get(CharacterStat.Health));
        Assert.IsTrue(world.FirstSession.Sent.OfType<CharacterActionMessage>().Any(m =>
            m.Action == CharacterActionType.FinishNanoCasting && m.Parameter1 == 1 && m.Parameter2 == Fountain));
        Assert.IsTrue(player.IsInNanoRecharge(completion));
        Assert.AreEqual(0, player.UsedNcu);
    }

    [TestMethod]
    public void RecallBeaconStillNeedsAnAuthoritativeDuelDecisionWithTheCorrectKey()
    {
        using var source = World();
        using var destination = World(4676);
        var session = Track(source, destination);
        var player = Prepare(source);
        var beacon = Mint(Beacon);
        var slot = Carry(player, beacon);
        var uses = Uses(source);
        var gate = beacon.Definition.Actions.Single(a => a.ActionType == (int)ActionType.ToUse).Requirements;
        Assert.IsTrue(gate.Any(row => row.Operator == 33 && row.Value == Aban));
        Assert.IsTrue(gate.Zip(gate.Skip(1)).Any(pair => pair.First.Operator == 123 && pair.Second.Operator == 42));
        Assert.IsTrue(player.Inventory.Equipment.Add((int)WeaponSlots.Hud1, Mint(Aban)));
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBegin(player, slot, beacon));
        Assert.IsFalse(uses.HasPending(player.Identity.Instance));
        Assert.IsFalse(beacon.Locked);
        Assert.AreSame(beacon, player.Inventory.Inventory.Content[slot.Instance]);
        Assert.AreEqual(1, beacon.StackCount);
        Assert.IsFalse(player.SkillLocks.IsLocked((int)CharacterStat.GOS, DateTime.UtcNow));
        Assert.AreEqual(0, session.Transfers);
        AssertReturnDoor(player, 123, 45);
        Assert.AreEqual(StartingNano, player.Stats.Get(CharacterStat.CurrentNano));
    }

    [TestMethod]
    [DataRow(true, true, 4676)]
    [DataRow(false, true, 4328)]
    [DataRow(false, false, 4107)]
    public void TransporterChecksTheLiveKeyAndRingPagesAtExecution(bool hudKey, bool wornRing, int field)
    {
        using var source = World();
        using var destination = World(field);
        using var simulation = LoadDestination(destination);
        var session = Track(source, destination);
        var player = Prepare(source);
        var transporter = Mint(Transporter);
        var slot = Carry(player, transporter);
        var uses = Uses(source);
        var armor = player.Inventory.Armor;
        var equipment = player.Inventory.Equipment;
        var ring = Mint(Ring);
        var key = Mint(Aban);
        Assert.IsTrue(armor.Add(armor.Offset + 12, ring));
        Assert.IsTrue(equipment.Add((int)WeaponSlots.Hud1, key));
        Assert.AreNotEqual(ItemUseStart.Rejected, uses.TryBegin(player, slot, transporter));
        Assert.IsTrue(uses.HasPending(player.Identity.Instance));
        Assert.IsTrue(transporter.Locked);
        Assert.AreEqual(0, session.Transfers);

        // Keep each item occupied on the opposite page when it should not match.
        if (!hudKey)
        {
            Assert.AreSame(key, equipment.Remove((int)WeaponSlots.Hud1));
            Assert.IsTrue(armor.Add(armor.Offset, key));
            var highOnly = items.CreateWithNewInstance(121567, Aban, 1, ItemSource.Command);
            Assert.IsTrue(equipment.Add((int)WeaponSlots.Righthand, highOnly));
        }
        if (!wornRing)
        {
            Assert.AreSame(ring, armor.Remove(armor.Offset + 12));
            Assert.IsTrue(equipment.Add((int)WeaponSlots.Util1, ring));
        }
        uses.Tick(61);
        Assert.IsFalse(uses.HasPending(player.Identity.Instance));
        Assert.IsFalse(transporter.Locked);
        Assert.AreSame(transporter, player.Inventory.Inventory.Content[slot.Instance]);
        Assert.AreEqual(1, transporter.StackCount);
        Assert.AreEqual(StartingNano, player.Stats.Get(CharacterStat.CurrentNano));
        Vector3 expected = field == 4676 ? new(354, 120, 398) : new(122, 46, 36);
        if (field == 4107)
            Assert.IsTrue(PortalDoorLandingResolver.TryResolveMidpointLanding(
                DestinationsCatalog.Instance, field, 6, out expected, out _));
        else
            expected = destination.Playfield.SnapFeetToFloor(expected);
        Assert.AreEqual(field == 4107, session.HasHeading);
        AssertTransfer(player, session, destination, expected);
    }

    TriggerTestWorld World(int field = 1) => new(items: items, data: RequirementMaskTests.Data,
        templates: RequirementMaskTests.Catalog, trackPlayers: true, playfieldId: field);

    ItemUseService Uses(TriggerTestWorld source) => new(source.Playfield, new StubLogger(),
        source.Playfield.GetRequiredService<InventoryMoveService>(), new StubInventoryRepository(), items);

    Item Mint(int id) => items.CreateWithNewInstance(id, id, RequirementMaskTests.Catalog.Require(id).Quality, ItemSource.Command);

    static Identity Carry(Player player, Item item)
    {
        var bag = player.Inventory.Inventory;
        Assert.IsTrue(bag.Add(bag.Offset, item));
        return new Identity { Type = IdentityType.Inventory, Instance = bag.Offset };
    }

    static Player Prepare(TriggerTestWorld world, int nano = 0)
    {
        var player = world.First;
        player.MarkClientInPlay(DateTime.UnixEpoch);
        player.Motor.Vehicle.LandNow(player.Position.yf);
        var stats = player.Stats;
        stats.Set(CharacterStat.MaxHealth, 100);
        stats.Set(CharacterStat.Health, 40);
        stats.Set(CharacterStat.MaxNanoEnergy, StartingNano);
        stats.Set(CharacterStat.CurrentNano, StartingNano);
        stats.Set(CharacterStat.Profession, (int)Profession.Fixer);
        stats.Set(CharacterStat.Level, 100);
        stats.Set(CharacterStat.PsychologicalModification, 200);
        stats.Set(CharacterStat.SensoryImprovement, 200);
        stats.Set(CharacterStat.MaterialMetamorphosis, 200);
        stats.Set(CharacterStat.ExpansionPlayfield, 1);
        stats.Set(CharacterStat.PlayfieldType, 0);
        stats.Set(CharacterStat.Expansion, 2);
        stats.Set(CharacterStat.GOS, 30001);
        stats.Set(CharacterStat.Side, 1);
        stats.Set(CharacterStat.ExternalPlayfieldInstance, 123);
        stats.Set(CharacterStat.ExternalDoorInstance, 45);
        if (nano != 0)
            Assert.IsTrue(player.TryAddUploadedNano(nano));
        return player;
    }

    static void AssertRejected(Player player, int nano)
    {
        var now = DateTime.UtcNow;
        Assert.AreEqual(NanoCastRefusal.RequirementsNotMet, NanoRuntime.TryStartCast(player, nano, player.Identity, now));
        Assert.IsNull(player.PendingCast);
        Assert.AreEqual(StartingNano, player.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsFalse(player.IsInNanoRecharge(now));
        Assert.AreEqual(0, player.UsedNcu);
        AssertReturnDoor(player, 123, 45);
    }

    static DateTime Begin(Player player, int nano, int cost)
    {
        Assert.AreEqual(NanoCastRefusal.None, NanoRuntime.TryStartCast(player, nano, player.Identity, DateTime.UtcNow));
        var pending = player.PendingCast;
        Assert.IsNotNull(pending);
        Assert.AreEqual(StartingNano - cost, player.Stats.Get(CharacterStat.CurrentNano));
        AssertReturnDoor(player, 123, 45);
        return pending.CompletesAtUtc;
    }

    static void AssertReturnDoor(Player player, int field, int door)
    {
        Assert.AreEqual(field, player.Stats.Get(CharacterStat.ExternalPlayfieldInstance));
        Assert.AreEqual(door, player.Stats.Get(CharacterStat.ExternalDoorInstance));
    }

    static PlayfieldWorldSimulation LoadDestination(TriggerTestWorld destination)
    {
        DestinationsCatalog.Instance.ConfigureRoot(RequirementMaskTests.Data.RootPath);
        var data = RequirementMaskTests.Data;
        int field = destination.Playfield.ResourceId;
        destination.Playfield.WorldAccess.Instance = PlayfieldWorldSimulation.Create(field,
            data.GetPlayfieldGeometry(field), null, DestinationsCatalog.Instance, data, new StubLogger(),
            RequirementMaskTests.Catalog);
        Assert.IsTrue(destination.Playfield.HasCollision);
        return destination.Playfield.WorldAccess.Instance;
    }

    static TransferRecorder Track(TriggerTestWorld source, TriggerTestWorld destination)
    {
        var manager = source.Playfield.GetRequiredService<PlayfieldManager>();
        typeof(PlayfieldManager).GetField("_playfields", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(manager, new Dictionary<int, Playfield> { [destination.Playfield.ResourceId] = destination.Playfield });
        var session = new TransferRecorder();
        session.BindPlayer(source.First);
        source.First.Session = session;
        return session;
    }

    static void AssertTransfer(Player player, TransferRecorder session, TriggerTestWorld destination, Vector3 expected)
    {
        Assert.AreEqual(1, session.Transfers);
        Assert.AreSame(destination.Playfield, session.Destination);
        Assert.AreEqual(expected.xf, session.Landing.xf, 0.01f);
        Assert.AreEqual(expected.yf, session.Landing.yf, 0.01f);
        Assert.AreEqual(expected.zf, session.Landing.zf, 0.01f);
        AssertReturnDoor(player, 0, 0);
    }

    sealed class TransferRecorder : IZoneSession
    {
        public SessionState State { get; set; } = SessionState.InPlay;
        public Player? Player { get; private set; }
        public int Transfers { get; private set; }
        public Playfield? Destination { get; private set; }
        public Vector3 Landing { get; private set; } = new(0, 0, 0);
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
            Transfers++;
            Destination = destination;
            Landing = landing;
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
