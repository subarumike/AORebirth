namespace ZoneEngine_New.Tests;

using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Playfield.Locality;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed class AcceptedQuestPropTests
{
    static Identity Slot => new() { Type = IdentityType.Inventory, Instance = 64 };
    static Identity Target(int instance) => new() { Type = IdentityType.Terminal, Instance = instance };
    // The authored placement path supplies the eight captured stats when no native binding exists.
    // Keep that contract separate from PF6553's current geometry-owned terminals.
    static AuthoredQuestTests.World World(bool native)
        => native ? new() : new(gameData: new StubGameData(new HashItemCatalog([], []),
            rootPath: Path.Combine(AppContext.BaseDirectory, "Content")));

    static Identity PlaceTarget(AuthoredQuestTests.World w, int authored, bool native)
    {
        if (!native) return Target(authored);
        var field = w.Player.Playfield!;
        var data = field.GetRequiredService<IGameData>();
        var bindings = data.GetPlayfieldNpcs(field.ResourceId).NativeQuestProps;
        var records = data.GetPlayfieldGeometry(field.ResourceId).Dynels!.Dynels;
        foreach (var definition in w.Catalog.Content.Props)
        {
            var identity = Target(bindings[definition.Instance]);
            var record = records.Single(row => row.IdentityInstance == identity.Instance);
            Assert.AreEqual((int)identity.Type, (int)record.IdentityType);
            Assert.AreEqual(definition.TemplateId, record.TemplateId);
            var placement = new PlayfieldStaticDynel(identity, new StubItemBuilder().CreateTemplate(record.TemplateId, record.TemplateId, 1))
            {
                Playfield = field, SpawnSource = SpawnSource.StaticDynel,
                Position = new Vector3(record.Position.X, record.Position.Y, record.Position.Z),
                Rotation = new AORebirth.Core.Vector.Quaternion(record.Heading.X, record.Heading.Y, record.Heading.Z, record.Heading.W)
            };
            w.Registry.Register(placement);
            field.GetRequiredService<PlayfieldLocality>().RegisterDynel(placement);
        }
        return Target(bindings[authored]);
    }

    static QuestPropService Create(AuthoredQuestTests.World w, bool complete = true)
    {
        var catalog = new StubCatalog();
        if (complete) catalog.Add(295604, 1).Add(295620, 1);
        return new(w.Player.Playfield!, w.Registry, w.Player.Playfield!.GetRequiredService<PlayfieldLocality>(), catalog, w.Service);
    }

    [TestMethod]
    public void BothAcceptedPropsMaterializeExactIdentityTemplatePositionAndEightCapturedStatsOnce()
    {
        using var w = World(native: false); var service = Create(w); service.Activate(); service.Activate();
        Assert.AreEqual(3, w.Registry.Dynels().Count()); // two props and the actual player
        foreach (var definition in w.Catalog.Content.Props)
        {
            Assert.IsTrue(w.Registry.TryGet(Target(definition.Instance), out var prop));
            var wire = (SimpleItemFullUpdateMessage)prop!.BuildSpawnMessage();
            Assert.AreEqual(Target(definition.Instance), wire.Identity);
            Assert.AreEqual(definition.Position[0], wire.Coordinate.X); Assert.AreEqual(definition.Position[1], wire.Coordinate.Y);
            Assert.AreEqual(definition.Position[2], wire.Coordinate.Z); Assert.AreEqual(6553, wire.Playfield);
            Assert.AreEqual(8, wire.Stats.Length);
            Assert.AreEqual(0x80003201u, wire.Stats.Single(stat => stat.Value1 == CharacterStat.Flags).Value2);
            Assert.AreEqual((uint)definition.TemplateId, wire.Stats.Single(stat => stat.Value1 == CharacterStat.ACGItemTemplateID).Value2);
        }
    }

    [TestMethod]
    public void MissingCatalogOrConflictingExistingIdentityCannotMintAQuestCapability()
    {
        using var w = World(native: false); var missing = Create(w, false); missing.Activate();
        Assert.AreEqual(2, missing.Unavailable.Count); Assert.AreEqual(1, w.Registry.Dynels().Count());
        var impostor = new Dynel(Target(QuestPropFixture.RemainsInstance)) { Playfield = w.Player.Playfield };
        w.Registry.Register(impostor); var conflict = Create(w); conflict.Activate();
        Assert.AreEqual(1, conflict.Unavailable.Count);
        Assert.IsTrue(w.Registry.TryGet(impostor.Identity, out var still)); Assert.AreSame(impostor, still);
        Assert.IsFalse(conflict.TryUseProp(w.Session, impostor.Identity, () => Assert.Fail("Unaccepted target emitted success.")));
        Assert.AreEqual(0, w.Dao.Calls);
    }

    [TestMethod]
    public void AbsentMappedNativeTerminalsCannotCreateReplacementPropsOrGrantItems()
    {
        using var w = World(native: true);
        var service = Create(w);
        service.Activate();
        Assert.AreEqual(1, w.Registry.Dynels().Count());
        Assert.AreEqual(2, service.Unavailable.Count);
        var data = w.Player.Playfield!.GetRequiredService<IGameData>();
        foreach (var definition in w.Catalog.Content.Props)
        {
            int native = data.GetPlayfieldNpcs(definition.Playfield).NativeQuestProps[definition.Instance];
            Assert.IsTrue(service.Unavailable.ContainsKey(native));
            Assert.IsFalse(service.ClaimsTarget(Target(definition.Instance)));
            Assert.IsTrue(service.ClaimsTarget(Target(native)));
            Assert.IsFalse(service.TryUseProp(w.Session, Target(native), () => Assert.Fail("Missing native terminal acknowledged.")));
            Assert.IsFalse(service.TryUseItemOnProp(w.Session, Slot, Target(native), () => Assert.Fail("Missing native terminal acknowledged.")));
        }
        Assert.AreEqual(0, w.Dao.Calls);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void StrongboxRequiresExactLiveTargetAndDurableOwnedLockpickThenAcknowledgesAfterCommit(bool native)
    {
        using var w = World(native);
        var target = PlaceTarget(w, QuestPropFixture.StrongboxInstance, native);
        var service = Create(w);
        service.Activate();
        Assert.AreEqual(0, service.Unavailable.Count, string.Join(", ", service.Unavailable.Values));
        var pick = w.Add(95577); w.Activate(AuthoredQuestFixture.Strongbox);
        w.Player.Position = new Vector3(3409.956f, 9.01f, 893.5452f);
        int acknowledgements = 0;
        w.Dao.BeforeCommit = _ => Assert.AreEqual(0, acknowledgements);
        Assert.IsTrue(service.TryUseItemOnProp(w.Session, Slot, target, () => acknowledgements++));
        Assert.AreEqual(1, acknowledgements); Assert.AreSame(pick, w.Player.Inventory.Inventory.Content[64]);
        Assert.AreEqual(1, w.Player.Inventory.Inventory.Content.Values.Count(item => item.LowId == 248306));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RangeWrongSourceSlotReplacedTargetAndShutdownCannotProgressStrongbox(bool native)
    {
        using var w = World(native);
        var target = PlaceTarget(w, QuestPropFixture.StrongboxInstance, native);
        var service = Create(w);
        service.Activate();
        Assert.AreEqual(0, service.Unavailable.Count, string.Join(", ", service.Unavailable.Values));
        w.Add(95577); w.Activate(AuthoredQuestFixture.Strongbox);
        Action noAck = () => Assert.Fail("Rejected target emitted success.");
        Assert.IsFalse(service.TryUseItemOnProp(w.Session, Slot, target, noAck));
        w.Player.Position = new Vector3(3409.956f, 9.01f, 893.5452f);
        Assert.IsFalse(service.TryUseItemOnProp(w.Session, new() { Type = IdentityType.Inventory, Instance = 65 }, target, noAck));
        w.Registry.Register(new Dynel(target) { Playfield = w.Player.Playfield, Position = w.Player.Position });
        Assert.IsFalse(service.TryUseItemOnProp(w.Session, Slot, target, noAck));
        service.Shutdown(); Assert.IsFalse(service.TryUseItemOnProp(w.Session, Slot, target, noAck));
        Assert.AreEqual(0, w.Dao.Calls);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RemainsRejectForeignSessionAndPreserveQuestOnRolledBackItemGrant(bool native)
    {
        using var w = World(native);
        var target = PlaceTarget(w, QuestPropFixture.RemainsInstance, native);
        var service = Create(w);
        service.Activate();
        Assert.AreEqual(0, service.Unavailable.Count, string.Join(", ", service.Unavailable.Values));
        w.Activate(AuthoredQuestFixture.FindThief);
        w.Player.Position = new Vector3(3424.016f, 0.01011355f, 887.8564f);
        int acks = 0;
        using var foreign = new AuthoredQuestTests.World();
        Assert.IsFalse(service.TryUseProp(foreign.Session, target, () => acks++));
        w.Dao.BeforeCommit = _ => throw new InvalidOperationException("injected rollback after planning");
        Assert.IsFalse(service.TryUseProp(w.Session, target, () => acks++));
        Assert.AreEqual(0, acks); Assert.IsFalse(w.Player.Inventory.Inventory.Content.Values.Any(item => item.LowId == 295618));
        w.Dao.BeforeCommit = null;
        Assert.IsTrue(service.TryUseProp(w.Session, target, () => acks++));
        Assert.AreEqual(1, acks);
        Assert.AreEqual(200, w.Player.Inventory.Inventory.Content.Values.Single(item => item.LowId == 295618).Quality);
    }
}
