namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Enums;
using AORebirth.World.Collision;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Pets;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.WorldSimulation;
using NumVector3 = System.Numerics.Vector3;

[TestClass]
public sealed class ChristmasInteractionTests
{
    internal sealed class Scene : IDisposable
    {
        public readonly QuestDungeonDestinationTests.Fixture Fixture;
        public readonly ItemBuilder Items;
        public readonly Playfield Field;
        public readonly DynelRegistry Registry;
        public Player Player => Fixture.Player;
        public Container Main => Player.Inventory.Inventory;
        public Scene()
        {
            var templates = QuestDungeonDestinationTests.RuntimeItems.Value;
            var ids = new StubInstanceIdAllocator();
            Items = new ItemBuilder(templates, ids, new StubLogger());
            var database = new MissionChestObjectiveIntegrationTests.ObjectiveInventory(new AuthoredMissionTestDao());
            Fixture = new QuestDungeonDestinationTests.Fixture(items: Items, templates: templates, inventory: database, ids: ids);
            Fixture.Persistence.BeforeMutation = _ => { };
            Field = Fixture.CreateWorld(25);
            Player.Playfield = Field;
            Player.Motor.PlaceOnGround(Player.Position);
            Registry = Field.GetRequiredService<DynelRegistry>();
            Registry.Register(Player);
            Player.Stats.Set(CharacterStat.Adventuring, 100);
            Player.Stats.Set(CharacterStat.PsychologicalModification, 100);
            Player.Stats.Set(CharacterStat.SensoryImprovement, 100);
            Player.Stats.Set(CharacterStat.MaxNanoEnergy, 500);
            Player.Stats.Set(CharacterStat.CurrentNano, 500);
            Player.Stats.Set(CharacterStat.MaxNCU, 100);
        }

        public Item Add(int id, int slot = 64)
        {
            var item = Items.CreateWithNewInstance(id, id, 1, ItemSource.Other);
            Assert.IsTrue(Main.Add(slot, item));
            return item;
        }

        public WorldItem Place(int id)
        {
            var prop = new WorldItem(Registry.AllocateStaticDynelIdentity(), Items.CreateTemplate(id, id, 1), id, id, 1)
            {
                Playfield = Field, Position = Player.Position, SpawnSource = SpawnSource.HashSpawn
            };
            Assert.IsTrue(Registry.TryRegister(prop));
            return prop;
        }

        public void ApplyTo(WorldItem target)
        {
            var handler = new GenericCmdMessageHandler(new StubInventoryRepository(), Items, Fixture.Manager.AuthoredQuests);
            handler.Handle(new GenericCmdMessage
            {
                Identity = Player.Identity, User = Player.Identity, Action = GenericCmdAction.UseItemOnItem,
                Count = 26, Temp4 = 1, Unknown = 1,
                Target = [new Identity { Type = IdentityType.Inventory, Instance = 64 }, target.Identity]
            }, Fixture.Session);
        }

        public void Use(Item item)
        {
            var uses = Field.GetRequiredService<ItemUseService>();
            var slot = new Identity { Type = IdentityType.Inventory, Instance = 64 };
            if (uses.TryBegin(Player, slot, item) == ItemUseStart.Started)
                uses.Tick(30);
        }

        public void SelectOutdoorRequirements()
        {
            // Keep the isolated instance, but use actual Old Athen entry data for the native
            // outdoor-only item predicates. Exercise the enclosing dungeon refusal first.
            Assert.AreNotEqual(0, Player.Stats.GetOrZero(CharacterStat.PlayfieldType) & PlayfieldEntryFlags.DungeonBit);
            var metadata = Fixture.GameData.GetPlayfieldMetaData(540);
            Assert.IsNotNull(metadata);
            int flags = PlayfieldEntryFlags.PlayfieldType(540, metadata);
            Assert.AreEqual(0, flags & PlayfieldEntryFlags.DungeonBit);
            Player.Stats.Set(CharacterStat.PlayfieldType, flags);
        }

        public void Dispose() => Fixture.Dispose();
    }

    [TestMethod]
    [DataRow(294126)]
    [DataRow(294130)]
    public void AssemblyMaterialsAreUniquePickupsAndThePaperStaysInTheWorld(int id)
    {
        using var s = new Scene();
        bool Pickup(WorldItem prop) => WorldItemTransfers.TryPickup(s.Player, prop, s.Fixture.Actions, s.Items, null);
        var props = Enumerable.Range(0, 4).Select(_ => s.Place(id)).ToArray();
        Assert.IsFalse(Pickup(s.Place(294144)));
        Assert.IsTrue(Pickup(props[0]));
        Assert.IsFalse(Pickup(props[0]));
        Assert.IsFalse(s.Registry.TryGet(props[0].Identity, out _));
        foreach (var other in props.Skip(1))
        {
            Assert.IsFalse(Pickup(other));
            Assert.IsTrue(s.Registry.TryGet(other.Identity, out _));
        }
        Assert.AreEqual(id, s.Main.Content.Values.Single().LowId);
        Assert.AreEqual(1, s.Fixture.Persistence.MutationCalls);
    }

    [TestMethod]
    public void GiftWrappingReusesTheOccupiedSlotAndRejectsReplayOrDuplicatePresent()
    {
        using var s = new Scene();
        var paper = s.Place(294144);
        var gift = s.Add(294127);
        gift.IsPersisted = true;
        for (int i = 1; i < s.Main.Capacity; ++i)
            Assert.IsTrue(s.Main.Add(s.Main.Offset + i, TestWorld.CreateItem(instanceId: 5000 + i)));
        s.Fixture.Persistence.BeforeMutation = _ =>
        {
            Assert.AreSame(gift, s.Main.Content[64]);
            Assert.IsFalse(s.Fixture.Session.Sent.OfType<AddTemplateMessage>().Any());
        };
        s.ApplyTo(paper);
        Assert.AreEqual(0, gift.StackCount);
        var wrapped = s.Main.Content[64];
        Assert.AreEqual(294131, wrapped.LowId);
        Assert.AreEqual(1, wrapped.Quality);
        Assert.AreEqual(1, wrapped.StackCount);
        Assert.IsTrue(s.Registry.TryGet(paper.Identity, out _));
        s.ApplyTo(paper);
        Assert.AreSame(wrapped, s.Main.Content[64]);
        s.Main.Remove(65);
        s.Main.Remove(64);
        Assert.IsTrue(s.Main.Add(65, wrapped));
        var another = s.Add(294127);
        s.ApplyTo(paper);
        Assert.AreSame(another, s.Main.Content[64]);
        Assert.AreSame(wrapped, s.Main.Content[65]);
        Assert.AreEqual(1, s.Fixture.Persistence.MutationCalls);
        Assert.AreEqual(1, s.Fixture.Session.Sent.OfType<AddTemplateMessage>().Count());
    }

    [TestMethod]
    public void RejectedWrappingDoesNotSpendTheInputOrPublishTheReward()
    {
        using var s = new Scene();
        var paper = s.Place(294144);
        var gift = s.Add(294127);
        gift.IsPersisted = true;
        paper.Position = new AORebirth.Core.Vector.Vector3(s.Player.Position.x + 100, s.Player.Position.y, s.Player.Position.z);
        s.ApplyTo(paper);
        Assert.AreEqual(0, s.Fixture.Persistence.MutationCalls);
        paper.Position = s.Player.Position;
        s.Fixture.Persistence.BeforeMutation = _ => throw new InvalidOperationException("Reject before commit.");
        s.ApplyTo(paper);
        Assert.AreEqual(1, s.Fixture.Persistence.MutationCalls);
        Assert.AreSame(gift, s.Main.Content.Values.Single());
        Assert.AreEqual(1, gift.StackCount);
        Assert.IsFalse(s.Fixture.Session.Sent.OfType<AddTemplateMessage>().Any());
    }

    [TestMethod]
    [DataRow(274213)]
    [DataRow(285004)]
    public void HistoricalGiftSurvivesRejectedSaveWithoutPublishingAPrize(int id)
    {
        using var s = new Scene();
        var gift = s.Add(id);
        gift.IsPersisted = true;
        s.Fixture.Persistence.BeforeMutation = _ => throw new InvalidOperationException("Reject before commit.");
        s.Use(gift);
        Assert.AreEqual(1, s.Fixture.Persistence.MutationCalls);
        Assert.AreSame(gift, s.Main.Content.Values.Single());
        Assert.AreEqual(1, gift.StackCount);
        Assert.IsFalse(s.Fixture.Session.Sent.OfType<AddTemplateMessage>().Any());
    }

    [TestMethod]
    public void HistoricalGiftsDoNotReassignTheRobeOrChangeModernPoolMembership()
    {
        using var s = new Scene();
        var data = RequirementMaskTests.Data;
        Assert.IsTrue(data.LoadedHashItems.TryGetAssignedHash(156763, 156763, out var assigned));
        Assert.AreEqual("XMSPFM", assigned);
        var robe = s.Add(285004);
        s.Use(robe);
        Assert.AreEqual(0, robe.StackCount);
        Assert.AreEqual(156763, s.Main.Content.Values.Single().LowId);
        s.Main.Remove(s.Main.Content.Keys.Single());
        var old = s.Add(274213);
        s.Use(old);
        Assert.AreEqual(0, old.StackCount);
        var id = s.Main.Content.Values.Single().LowId;
        Assert.IsTrue(id is 274116 or 274118 or 274120 or 273999 or 274002 or 274003 or 274144 or 274261 or 274172 or 274174 or 274175);
    }

    [TestMethod]
    [DataRow(289572, 1)]
    [DataRow(289572, 4)]
    [DataRow(289240, 1)]
    [DataRow(303442, 1)]
    public void FixedSetsRequireRoomAndPublishOnlyAfterOneSuccessfulCommit(int sourceId, int breed)
    {
        using var s = new Scene();
        int[] expected = sourceId == 303442 ? [303467,303473,303468,303469,303470]
            : sourceId == 289240 ? [206001,257560] : breed == 4 ? [289570,289571] : [289565,289566];
        s.Player.Stats.Set(CharacterStat.Breed, breed);
        var package = s.Add(sourceId);
        package.IsPersisted = true;
        while (s.Main.Capacity - s.Main.Content.Count >= expected.Length)
            Assert.IsTrue(s.Main.Add(s.Main.FindFreeSlot(), TestWorld.CreateItem()));
        s.Use(package);
        Assert.AreSame(package, s.Main.Content[64]);
        Assert.AreEqual(0, s.Fixture.Persistence.MutationCalls);
        foreach (int at in s.Main.Content.Keys.Where(slot => slot != 64).ToArray()) s.Main.Remove(at);
        if (sourceId == 289572)
        {
            s.Add(expected[1], 65);
            s.Use(package);
            Assert.AreEqual(2, s.Main.Content.Count);
            Assert.AreEqual(0, s.Fixture.Persistence.MutationCalls);
            s.Main.Remove(65);
        }
        s.Fixture.Persistence.BeforeMutation = _ => throw new InvalidOperationException("Reject before commit.");
        s.Use(package);
        Assert.AreEqual(1, s.Fixture.Persistence.MutationCalls);
        Assert.AreSame(package, s.Main.Content.Values.Single());
        s.Fixture.Persistence.BeforeMutation = batch =>
        {
            Assert.AreSame(package, s.Main.Content.Values.Single());
            CollectionAssert.AreEquivalent(expected, batch.Inserts.Select(x => x.LowId).ToArray());
        };
        s.Use(package);
        Assert.AreEqual(2, s.Fixture.Persistence.MutationCalls);
        Assert.AreEqual(0, package.StackCount);
        CollectionAssert.AreEquivalent(expected, s.Main.Content.Values.Select(x => x.LowId).ToArray());
        if (sourceId == 289240)
            CollectionAssert.AreEquivalent(new[] { 301761, 301762 }, s.Main.Content.Values.Select(x => x.HighId).ToArray());
        Assert.AreEqual(0, s.Player.Inventory.Overflow.Content.Count);
    }

    [TestMethod]
    public void SnowmanMasksExchangeInBothDirectionsWithoutGrantingAnotherCopy()
    {
        using var s = new Scene();
        s.Add(294035);
        foreach (int next in new[] { 294036, 294035 })
        {
            var old = s.Main.Content[64];
            s.Use(old);
            Assert.AreEqual(0, old.StackCount);
            Assert.AreEqual(next, s.Main.Content.Values.Single().LowId);
        }
        Assert.AreEqual(2, s.Fixture.Persistence.MutationCalls);
    }

    [TestMethod]
    [DataRow(259922)]
    [DataRow(289461)]
    [DataRow(289501)]
    [DataRow(289527)]
    [DataRow(289588)]
    [DataRow(289268)]
    [DataRow(259939)]
    [DataRow(289271)]
    [DataRow(284715)]
    [DataRow(284716)]
    [DataRow(289272)]
    [DataRow(259897)]
    public void ClientVisualUsesHaveAnOwnerAnnouncementAndRespectNativeCharges(int id)
    {
        using var s = new Scene();
        var item = s.Add(id);
        s.Use(item);
        Assert.IsTrue(s.Fixture.Session.Sent.OfType<TemplateActionMessage>()
            .Any(m => m.ItemLowId == id && m.Action == TemplateActionType.Use));
        Assert.AreEqual(id == 259922 ? 0 : 1, item.StackCount);
    }

    [TestMethod]
    [DataRow(259894)]
    [DataRow(274313)]
    [DataRow(274320)]
    [DataRow(289274)]
    [DataRow(289275)]
    [DataRow(289276)]
    public void ToyIsTemporaryNoncombatAndCannotBypassItsSkillLock(int id)
    {
        using var s = new Scene();
        var item = s.Add(id);
        s.Use(item);
        Assert.IsFalse(s.Registry.Dynels().OfType<NpcCharacter>().Any(n => n.ExpiresAtUtc != null));
        s.SelectOutdoorRequirements();
        var now = DateTime.UtcNow;
        s.Use(item);
        var toy = s.Registry.Dynels().OfType<NpcCharacter>().Single(n => n.ExpiresAtUtc >= now.AddSeconds(30));
        Assert.IsFalse(toy.Attackable);
        Assert.IsTrue(toy.ExpiresAtUtc <= DateTime.UtcNow.AddSeconds(30));
        s.Use(item);
        Assert.AreEqual(1, s.Registry.Dynels().OfType<NpcCharacter>().Count(n => n.ExpiresAtUtc >= now.AddSeconds(30)));
        Assert.AreSame(item, s.Main.Content[64]);
    }

    [TestMethod]
    public void PackAwayTreeKeepsTheToolAndCreatesOneFiveMinuteWorldItem()
    {
        using var s = new Scene();
        var tree = s.Add(301770);
        s.Use(tree);
        Assert.IsFalse(s.Registry.Dynels().OfType<WorldItem>().Any(item => item.LowId == 301781));
        s.SelectOutdoorRequirements();
        var now = DateTime.UtcNow;
        s.Use(tree);
        s.Use(tree);
        var placed = s.Registry.Dynels().OfType<WorldItem>().Single(item => item.LowId == 301781);
        Assert.AreSame(tree, s.Main.Content.Values.Single());
        Assert.IsTrue(placed.ExpiresAtUtc >= now.AddSeconds(300) && placed.ExpiresAtUtc <= DateTime.UtcNow.AddSeconds(300));
    }

    [TestMethod]
    [DataRow(284980,284636)]
    [DataRow(284981,284720)]
    [DataRow(284982,284721)]
    [DataRow(284983,284722)]
    [DataRow(284999,284739)]
    [DataRow(285000,284742)]
    [DataRow(284985,284776)]
    [DataRow(284986,284780)]
    public void EtchingRequiresRoomBeforeLockingAndGrantsOneMatchingSpray(int machine, int spray)
    {
        using var scene = new Scene();
        var tool = scene.Add(machine);
        var overflow = scene.Player.Inventory.Overflow;
        for (int i = 1; i < scene.Main.Capacity; ++i)
            Assert.IsTrue(scene.Main.Add(scene.Main.Offset + i, TestWorld.CreateItem(instanceId: 5000 + i)));
        for (int i = 0; i < OverflowGrants.Capacity(scene.Player); ++i)
            Assert.IsTrue(overflow.Add(overflow.Offset + i, TestWorld.CreateItem(instanceId: 6000 + i)));
        var retained = overflow.Content.Values.ToArray();
        scene.Use(tool);
        CollectionAssert.AreEquivalent(retained, overflow.Content.Values.ToArray());
        Assert.IsFalse(scene.Main.Content.Values.Any(item => item.LowId == spray));
        scene.Main.Remove(scene.Main.Offset + 1);
        scene.Main.Remove(scene.Main.Offset + 2);
        scene.Use(tool);
        scene.Use(tool);
        Assert.AreEqual(1, scene.Main.Content.Values.Single(item => item.LowId == spray).Quality);
        Assert.AreSame(tool, scene.Main.Content[scene.Main.Offset]);
        CollectionAssert.AreEquivalent(retained, overflow.Content.Values.ToArray());
    }

    [TestMethod]
    [DataRow(301751,301772,284637)]
    [DataRow(303467,288774,17655)]
    public void TransformationCrystalChangesTheModelOnlyWhileTheBuffRuns(int crystal, int nano, int model)
    {
        using var scene = new Scene();
        WithGroundedCaster(scene, () =>
        {
            var actor = scene.Player;
            int original = actor.Stats.GetOrZero(CharacterStat.MonsterData);
            scene.Use(scene.Add(crystal));
            Assert.IsTrue(actor.UploadedNanoIds.Contains(nano));
            var now = DateTime.UtcNow;
            Assert.AreEqual(NanoCastRefusal.None, NanoRuntime.TryStartCast(actor, nano, actor.Identity, now));
            NanoRuntime.Tick(actor, now.AddSeconds(10));
            actor.RebaseStats();
            Assert.IsTrue(actor.TryGetBuff(nano, out _));
            Assert.AreEqual(model, actor.Stats.GetOrZero(CharacterStat.MonsterData));
            Assert.AreEqual(BuffRemovalOutcome.Removed, NanoRuntime.TryCancelBuff(actor, nano, now.AddSeconds(11)));
            actor.RebaseStats();
            Assert.IsFalse(actor.TryGetBuff(nano, out _));
            Assert.AreEqual(original, actor.Stats.GetOrZero(CharacterStat.MonsterData));
        });
    }

    [TestMethod]
    [DataRow(300851,300850,"HFLC")]
    [DataRow(303470,285056,"4P1D")]
    public void SocialPetCrystalUploadsOnceAndSummonsTheTimedCompanion(int crystal, int nano, string hash)
    {
        using var s = new Scene();
        WithGroundedCaster(s, () => CheckPet(s, crystal, nano, hash));
    }

    static void WithGroundedCaster(Scene s, Action run)
    {
        var floor = new CollisionTriangleMesh(
            [new NumVector3(0,0,0), new NumVector3(32,0,0), new NumVector3(0,0,32), new NumVector3(32,0,32)],
            [new CollisionTriangle(0,2,1), new CollisionTriangle(1,2,3)]);
        int pf = s.Field.Identity.Instance;
        var geometry = new PlayfieldGeometryData { Collision = new PlayfieldCollisionSet(pf, [floor], null) };
        using var world = PlayfieldWorldSimulation.Create(pf, geometry, null, new DestinationsCatalog(), s.Fixture.GameData, new StubLogger());
        var access = s.Field.GetRequiredService<WorldSimulationAccess>();
        var previous = access.Instance;
        try
        {
            access.Instance = world;
            s.Player.Motor.PlaceOnGround(new AORebirth.Core.Vector.Vector3(16,0,16));
            s.Player.Rotation = new AORebirth.Core.Vector.Quaternion(0,0,0,1);
            run();
        }
        finally { access.Instance = previous; }
    }

    static void CheckPet(Scene s, int crystal, int nano, string hash)
    {
        var first = s.Add(crystal);
        s.Use(first);
        Assert.AreEqual(0, first.StackCount);
        Assert.IsTrue(s.Player.UploadedNanoIds.Contains(nano));
        var duplicate = s.Add(crystal);
        s.Use(duplicate);
        Assert.AreSame(duplicate, s.Main.Content[64]);
        var now = DateTime.UtcNow;
        Assert.AreEqual(NanoCastRefusal.None, NanoRuntime.TryStartCast(s.Player, nano, s.Player.Identity, now));
        NanoRuntime.Tick(s.Player, now.AddSeconds(10));
        var pet = s.Player.OwnedPets.InSlotOf(4001);
        Assert.IsNotNull(pet);
        Assert.AreEqual(hash, pet.Pet!.Hash);
        Assert.AreSame(s.Player, pet.PetOwner);
        Assert.IsTrue(pet.Pet.ExpiresUtc >= now.AddSeconds(1800) && pet.Pet.ExpiresUtc <= DateTime.UtcNow.AddSeconds(1800));
        s.Field.GetRequiredService<PetService>().Dismiss(pet, "test dismissal");
        Assert.AreEqual(0, s.Player.OwnedPets.Count);
    }
}
