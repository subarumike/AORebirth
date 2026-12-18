namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using System.Runtime.CompilerServices;

using AORebirth.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Pets;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;
using Quaternion = AORebirth.Core.Vector.Quaternion;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed class InfernoDeathPortalTests
{
    const int Inferno = 4605;
    const int OriginalVortexLifetimeSeconds = 61200;
    static GameDataStore Data => RequirementMaskTests.Data;
    static ItemTemplateCatalog Templates => RequirementMaskTests.Catalog;

    [TestMethod]
    [DataRow("RATE", 262159, 245117, 246874, 1898, 122, 2605, 121.26)]
    [DataRow("XATH", 256636, 245121, 246875, 2866, 97, 2003, 96.73)]
    public void APlayerKillPublishesOneVortexThatBothPlayersCanUseUntilExpiry(string hash, int portalId,
        int questItem, int mortarItem, int x, int y, int z, double roadY)
    {
        using var encounter = new Encounter();
        TriggerTestWorld world = encounter.World;
        NpcCharacter dragon = encounter.Spawn(hash);
        Vector3 death = dragon.Position;
        Quaternion facing = dragon.Rotation;
        foreach (Player player in new[] { world.First, world.Second })
        {
            player.Position = death;
            world.Locality.ActivatePlayerVisibility(player);
        }
        world.FirstSession.Sent.Clear();
        world.SecondSession.Sent.Clear();

        dragon.WorldKillXpCaptured = true;
        Assert.IsTrue(dragon.ApplyDamage(world.First, dragon.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
        Assert.IsTrue(dragon.PlayersEarnedSpoils());
        dragon.OnDeath(world.First);
        dragon.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0);
        dragon.OnDeath(world.First);

        var vortex = world.Registry.Dynels().OfType<WorldItem>().Single();
        Assert.AreEqual(portalId, vortex.LowId);
        Assert.AreEqual(portalId, vortex.HighId);
        Assert.AreEqual(1, vortex.Quality);
        Assert.AreEqual("Vortex", vortex.Template.Name);
        Assert.AreEqual(206808, vortex.Stats.GetOrZero(CharacterStat.Mesh));
        Assert.AreEqual((int)CanFlags.Use, vortex.Stats.GetOrZero(CharacterStat.Can));
        Assert.AreEqual(dragon.Identity, vortex.Owner);
        Assert.AreEqual(death.x + 1, vortex.Position.x, 0.001);
        Assert.AreEqual(death.y + 1, vortex.Position.y, 0.001);
        Assert.AreEqual(death.z - 3, vortex.Position.z, 0.001);
        AssertOrientation(facing, vortex.Rotation);
        Assert.AreEqual(encounter.Clock.GetUtcNow().UtcDateTime.AddSeconds(OriginalVortexLifetimeSeconds),
            vortex.ExpiresAtUtc);

        Corpse corpse = world.Registry.Dynels().OfType<Corpse>().Single();
        Assert.AreEqual(world.First.Identity, corpse.LootWinner);
        Assert.AreEqual(3, corpse.Loot.Content.Values.Count(item => item.LowId == questItem));
        Assert.AreEqual(1, corpse.Loot.Content.Values.Count(item => item.LowId == mortarItem));

        VerifyPublication(world.FirstSession);
        VerifyPublication(world.SecondSession);
        world.Second.Position = new Vector3(vortex.Position.x + 100, vortex.Position.y, vortex.Position.z);
        Assert.IsFalse(vortex.TryUse(world.Second));
        var firstFacing = new Quaternion(0, 0.6, 0, 0.8);
        var secondFacing = new Quaternion(0, 0.8, 0, 0.6);
        VerifyReturn(world.First, world.FirstSession, firstFacing);

        encounter.Clock.Advance(TimeSpan.FromSeconds(OriginalVortexLifetimeSeconds - 1));
        encounter.Spawns.Tick();
        Assert.IsTrue(world.Registry.TryGet(vortex.Identity, out _));
        VerifyReturn(world.Second, world.SecondSession, secondFacing);

        encounter.Clock.Advance(TimeSpan.FromSeconds(1));
        encounter.Spawns.Tick();
        Assert.IsFalse(world.Registry.TryGet(vortex.Identity, out _));
        Assert.IsFalse(vortex.TryUse(world.First));

        void VerifyPublication(RecordingZoneSession session)
        {
            var spawn = session.Sent.OfType<SimpleItemFullUpdateMessage>().Single(message => message.Identity == vortex.Identity);
            Assert.AreEqual(0, spawn.Instance);
            Assert.AreEqual(0, spawn.Identitytype);
            Assert.AreEqual(Inferno, spawn.Playfield);
            Assert.AreEqual(vortex.Position.xf, spawn.Coordinate.X, 0.001f);
            Assert.AreEqual(vortex.Position.yf, spawn.Coordinate.Y, 0.001f);
            Assert.AreEqual(vortex.Position.zf, spawn.Coordinate.Z, 0.001f);
        }

        void VerifyReturn(Player player, RecordingZoneSession session, Quaternion heading)
        {
            session.Sent.Clear();
            player.Position = vortex.Position;
            player.Rotation = heading;
            Assert.IsFalse(vortex.CanBePickedUpBy(player));
            Assert.IsTrue(vortex.TryUse(player));
            Assert.AreSame(world.Playfield, player.Playfield);
            Assert.AreEqual(x, player.Position.x, 0.001);
            Assert.AreEqual(roadY, player.Position.y, 0.08, $"Road over authored landing Y {y}");
            Assert.AreEqual(z, player.Position.z, 0.001);
            AssertOrientation(heading, player.Rotation);

            var sent = session.Sent.OfType<N3TeleportMessage>().Single();
            var codec = new ZoneMessageCodec();
            byte[] bytes = codec.Serialize(sent, Inferno, player.Identity.Instance);
            var packet = codec.Deserialize(bytes)?.Body as N3TeleportMessage;
            Assert.IsNotNull(packet);
            Assert.AreEqual(player.Identity, packet.Identity);
            Assert.AreEqual(Identity.None, packet.ChangePlayfield);
            Assert.AreEqual(Inferno, packet.Playfield2.Instance);
            Assert.AreEqual(player.Position.xf, packet.Destination.X, 0.001f);
            Assert.AreEqual(player.Position.yf, packet.Destination.Y, 0.001f);
            Assert.AreEqual(player.Position.zf, packet.Destination.Z, 0.001f);
            Assert.AreEqual(heading.yf, packet.Heading.Y, 0.001f);
            Assert.AreEqual(heading.wf, packet.Heading.W, 0.001f);
        }
    }

    [TestMethod]
    public void RemovalWithoutAcceptedCombatPublishesNeitherTreasureNorPortal()
    {
        using var encounter = new Encounter();
        NpcCharacter dragon = encounter.Spawn("RATE");

        dragon.DespawnAsDeath();
        dragon.DespawnAsDeath();

        Assert.IsFalse(encounter.World.Registry.TryGet(dragon.Identity, out _));
        Assert.IsFalse(encounter.World.Registry.Dynels().Any(dynel => dynel is WorldItem or Corpse));
    }

    static void AssertOrientation(Quaternion expected, Quaternion actual)
    {
        Assert.AreEqual(expected.xf, actual.xf, 0.001f);
        Assert.AreEqual(expected.yf, actual.yf, 0.001f);
        Assert.AreEqual(expected.zf, actual.zf, 0.001f);
        Assert.AreEqual(expected.wf, actual.wf, 0.001f);
    }

    sealed class ManualTime : TimeProvider
    {
        DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration) => _now += duration;
    }

    sealed class Encounter : IDisposable
    {
        readonly PlayfieldWorldSimulation _geometry;

        public ManualTime Clock { get; } = new();
        public TriggerTestWorld World { get; }
        public SpawnService Spawns { get; }

        public Encounter()
        {
            var logger = new StubLogger();
            var items = new ItemBuilder(Templates, new StubInstanceIdAllocator(), logger);
            World = new TriggerTestWorld(items: items, data: Data, templates: Templates, playfieldId: Inferno,
                configure: services => services
                    .AddSingleton(provider => new PetService(provider.GetRequiredService<Playfield>(), Data, logger))
                    .AddSingleton(provider => new NpcContentActivationService(provider.GetRequiredService<Playfield>(),
                        provider.GetRequiredService<DynelRegistry>(), provider.GetRequiredService<PlayfieldLocality>(),
                        items, Templates, Data))
                    .AddSingleton(provider => new SpawnService(provider,
                        provider.GetRequiredService<DynelRegistry>(), logger, provider.GetRequiredService<Playfield>(),
                        Unused<PlayfieldManager>(), Data, items, provider.GetRequiredService<HashItemMinter>(),
                        provider.GetRequiredService<InventoryFlushService>(), Unused<TradeService>(),
                        Unused<CharacterSnapshotService>(), deathEventClock: Clock)));
            var destinations = new DestinationsCatalog();
            destinations.ConfigureRoot(Data.RootPath);
            _geometry = PlayfieldWorldSimulation.Create(Inferno, Data.GetPlayfieldGeometry(Inferno),
                Data.GetPlayfieldMetaData(Inferno), destinations, Data, logger, Templates);
            World.Playfield.GetRequiredService<WorldSimulationAccess>().Instance = _geometry;
            Spawns = World.Playfield.GetRequiredService<SpawnService>();
        }

        public NpcCharacter Spawn(string hash)
        {
            var point = Data.GetPlayfieldSpawns(Inferno).Spawns.Single(p => p.HashText == hash);
            Assert.IsTrue(Data.TryResolveMobTemplate(hash, point.MinLevel, out var template));
            return Spawns.SpawnMob(template, new Vector3(point.Position[0], point.Position[1], point.Position[2]),
                heading: new Quaternion(0, 1, 0, 0), level: point.MinLevel, spawnSource: SpawnSource.HashSpawn,
                spawnHash: hash, attachDefaultBrain: false);
        }

        static T Unused<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

        public void Dispose()
        {
            _geometry.Dispose();
            World.Dispose();
        }
    }
}
