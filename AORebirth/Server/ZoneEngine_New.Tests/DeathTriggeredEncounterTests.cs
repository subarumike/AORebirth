namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utility.Config;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Pets;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;

[TestClass]
[DoNotParallelize]
public sealed class DeathTriggeredEncounterTests
{
    static GameDataStore Data => RequirementMaskTests.Data;
    static ItemTemplateCatalog Templates => RequirementMaskTests.Catalog;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow("KGBP", "VNSI", "Vengeful Spirit", 260524, 267904)]
    [DataRow("VAHO", "VOHR", "Vengeful Anima", 260513, 267735)]
    public void AlbtraumDeathSpawnsOneVisibleAttackableSpiritWithItsOwnLoot(
        string parent, string child, string name, int model, int lootId)
    {
        using var encounter = new Encounter(4337, random: new Roll(0));
        NpcCharacter source = encounter.Spawn(parent);
        encounter.PlaceObservers(source);
        var deathPosition = source.Position;
        encounter.Kill(source);
        Assert.HasCount(1, encounter.CorpsesOf(source));
        source.OnDeath(encounter.World.First);
        Assert.HasCount(0, encounter.Children(child));
        encounter.Advance(TimeSpan.FromSeconds(8).Subtract(TimeSpan.FromTicks(1)));
        Assert.HasCount(0, encounter.Children(child));
        encounter.Advance(TimeSpan.FromTicks(1));

        NpcCharacter secondary = encounter.Children(child).Single();
        Assert.AreEqual(SpawnSource.DeathEvent, secondary.SpawnSource);
        Assert.AreEqual(name, secondary.Name);
        Assert.AreEqual(260, secondary.Stats.GetOrZero(CharacterStat.Level));
        Assert.AreEqual(model, secondary.Stats.GetOrZero(CharacterStat.MonsterData));
        Assert.AreEqual(11, secondary.Stats.GetOrZero(CharacterStat.Scale));
        AssertPosition(secondary, deathPosition.x, deathPosition.y, deathPosition.z);
        Assert.IsTrue(CombatRules.CanAttack(encounter.World.First, secondary));
        Assert.IsTrue(CombatRules.CanAttack(secondary, encounter.World.First));
        foreach (Player observer in new[] { encounter.World.First, encounter.World.Second })
        {
            Assert.IsTrue(encounter.World.Locality.IsVisibleTo(secondary, observer));
            var session = (RecordingZoneSession)observer.Session!;
            Assert.IsTrue(session.Sent.OfType<SimpleCharFullUpdateMessage>().Any(p => p.Identity == secondary.Identity));
        }

        KillAndTakeLoot(encounter, secondary, lootId);
        encounter.Spawns.DespawnNpc(secondary);
        encounter.Advance(TimeSpan.FromSeconds(30));
        Assert.HasCount(0, encounter.Children(child), "Death-spawned creatures cannot recursively start a death program.");
    }

    [TestMethod]
    [DataRow("KGBP", 68105)]
    [DataRow("VAHO", 79607)]
    public void AuthoredAlbtraumChanceUsesTheProductionDraw(string source, int seed)
    {
        const int draws = 100_000;
        int chance = Data.GetPlayfieldNpcs(4337).EquipmentDeathActions.Single(rule => rule.SourceHash == source).ChancePercent;
        Assert.AreEqual(25, chance);
        var random = new Random(seed);
        int successes = 0;
        for (int i = 0; i < draws; i++)
            if (SpawnService.RollEquipmentDeathAction(chance, random))
                successes++;

        TestContext.WriteLine($"{source}: {successes}/{draws} with seed {seed}");
        Assert.IsTrue(successes is >= 24_300 and <= 25_700, $"{source}: {successes}/{draws}");
        Assert.IsTrue(SpawnService.RollEquipmentDeathAction(chance, new Roll(24)));
        Assert.IsFalse(SpawnService.RollEquipmentDeathAction(chance, new Roll(25)));
    }

    [TestMethod]
    public void SimultaneousDeathsStayInTheirInstanceAndSurvivePlayerDeparture()
    {
        using var first = new Encounter(4337, 70501, new Roll(0));
        using var second = new Encounter(4337, 70502, new Roll(99));
        Assert.AreNotEqual(first.World.Playfield.Identity, second.World.Playfield.Identity);
        NpcCharacter horror = first.Spawn("VAHO");
        first.World.OnTick(() =>
        {
            first.Kill(first.Spawn("KGBP"));
            first.Kill(horror);
        });
        second.Kill(second.Spawn("KGBP"));

        Player observer = first.World.Second;
        observer.Position = horror.Position;
        first.RemovePlayer(first.World.First);
        first.RemovePlayer(observer);
        first.Advance(TimeSpan.FromSeconds(8));
        second.Advance(TimeSpan.FromSeconds(8));
        Assert.HasCount(1, first.Children("VNSI"));
        NpcCharacter anima = first.Children("VOHR").Single();
        Assert.HasCount(0, second.Children("VNSI"));
        Assert.HasCount(0, second.Children("VOHR"));

        first.ReturnObserver(observer);
        Assert.IsTrue(first.World.Locality.IsVisibleTo(anima, observer));
        first.Kill(anima, attacker: observer);
        Assert.HasCount(1, first.CorpsesOf(anima));
        first.Advance(TimeSpan.FromSeconds(8));
        Assert.HasCount(0, first.Children("VOHR"));
        Assert.HasCount(1, first.Children("VNSI"));
    }

    [TestMethod]
    public void ReturningToAnAsleepAlbtraumCellRevealsItsPendingSpawnOnce()
    {
        using var encounter = new Encounter(4337, random: new Roll(0), withOutdoorCells: true);
        NpcCharacter parent = encounter.Spawn("KGBP");
        Player observer = encounter.World.Second;
        encounter.RemovePlayer(observer);
        observer.Position = parent.Position;
        encounter.ReturnObserver(observer);
        int cell = observer.Cell!.Id;
        var heat = new CellHeatScheduler(4337, encounter.World.Locality.Grid,
            LocalityPolicy.FromConfig(new LocalitySettings { EnableCellHeatScheduling = true, CellSleepTime = 1 }));
        heat.ConfigureSpawnHooks([cell], _ => { }, _ => { }, () => { });
        encounter.World.OnTick(() => heat.Tick([observer, parent], 0));
        Assert.IsFalse(heat.IsCellAsleep(cell));

        encounter.Kill(parent);
        encounter.RemovePlayer(encounter.World.First);
        encounter.RemovePlayer(observer);
        encounter.World.OnTick(() => heat.Tick([], 0));
        var coldSince = (Dictionary<int, DateTime>)typeof(CellHeatScheduler)
            .GetField("_coldSinceUtcByCell", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(heat)!;
        coldSince[cell] = DateTime.UtcNow.AddMinutes(-1);
        encounter.World.OnTick(() => heat.Tick([], 0));
        Assert.IsTrue(heat.IsCellAsleep(cell));

        encounter.Advance(TimeSpan.FromSeconds(8));
        NpcCharacter spirit = encounter.Children("VNSI").Single();
        encounter.ReturnObserver(observer);
        encounter.World.OnTick(() => heat.Tick([observer, spirit], 0));
        Assert.IsFalse(heat.IsCellAsleep(cell));
        Assert.IsTrue(encounter.World.Locality.IsVisibleTo(spirit, observer));
        encounter.Advance(TimeSpan.FromSeconds(8));
        Assert.HasCount(1, encounter.Children("VNSI"));
    }

    [TestMethod]
    public void PlayfieldShutdownCancelsPendingSpiritWithoutAffectingAnotherInstance()
    {
        using var retiring = new Encounter(4337, 70503, new Roll(0));
        using var survivor = new Encounter(4337, 70504, new Roll(0));
        retiring.Kill(retiring.Spawn("KGBP"));
        survivor.Kill(survivor.Spawn("KGBP"));

        retiring.Shutdown();
        retiring.Advance(TimeSpan.FromSeconds(8), deathOnly: true);
        survivor.Advance(TimeSpan.FromSeconds(8));
        Assert.HasCount(0, retiring.Children("VNSI"));
        Assert.HasCount(1, survivor.Children("VNSI"));
    }

    [TestMethod]
    public void NpcCreditedCombatDeathRunsWearableWithoutGrantingPlayerLoot()
    {
        using var encounter = new Encounter(4337, random: new Roll(0));
        NpcCharacter removed = encounter.Spawn("KGBP");
        encounter.World.OnTick(removed.DespawnAsDeath);
        NpcCharacter npcKiller = encounter.Spawn("KGBP", SpawnSource.Command);
        NpcCharacter horror = encounter.Spawn("VAHO");
        encounter.Kill(horror, attacker: npcKiller);
        Corpse corpse = encounter.CorpsesOf(horror).Single();
        Assert.AreEqual(Identity.None, corpse.LootWinner);
        Assert.HasCount(0, corpse.Loot.Content.Values.ToArray());
        encounter.Advance(TimeSpan.FromSeconds(8));
        Assert.HasCount(0, encounter.Children("VNSI"), "Administrative removal is not combat death.");
        Assert.HasCount(1, encounter.Children("VOHR"));
    }

    [TestMethod]
    public void LordGhasapDeathRunsBothAuthoredWavesInOrder()
    {
        using var encounter = new Encounter(120, random: new Roll(99));
        NpcCharacter source = encounter.Spawn("LRGS");
        var at = source.Position;
        encounter.Kill(source);
        encounter.Advance(TimeSpan.FromSeconds(10).Subtract(TimeSpan.FromTicks(1)));
        Assert.HasCount(0, encounter.Children("LRGP"));
        encounter.Advance(TimeSpan.FromTicks(1));

        var elite = encounter.Children("LRGP").OrderBy(n => n.Identity.Instance).ToArray();
        (int X, int Z)[] offsets = [(1, -1), (-1, 1), (-1, -1), (1, 1)];
        Assert.HasCount(offsets.Length, elite);
        for (int i = 0; i < offsets.Length; i++)
        {
            Assert.AreEqual(150, elite[i].Stats.GetOrZero(CharacterStat.Level));
            AssertPosition(elite[i], at.x + offsets[i].X, at.y, at.z + offsets[i].Z);
        }
        Assert.HasCount(0, encounter.Children("RBLO"));
        encounter.Advance(TimeSpan.FromSeconds(5));
        NpcCharacter reborn = encounter.Children("RBLO").Single();
        Assert.AreEqual(200, reborn.Stats.GetOrZero(CharacterStat.Level));
        AssertPosition(reborn, at.x, at.y, at.z);
        KillAndTakeLoot(encounter, reborn, 255552);
    }

    static void KillAndTakeLoot(Encounter encounter, NpcCharacter secondary, int lootId)
    {
        using var inventory = new InventoryActionTests.World();
        Player winner = inventory.Player;
        winner.Playfield = encounter.World.Playfield;
        encounter.World.Registry.Register(winner);
        HashItemCatalog previous = Data.LoadedHashItems;
        try
        {
            encounter.Kill(secondary, completeCorpse: false, attacker: winner);
            Data.InstallHashItems(HashItemCatalog.Parse(File.ReadAllText(Data.HashItemsPath), new Roll(0)));
            Corpse corpse = encounter.Spawns.SpawnCorpse(secondary, new Roll(0));
            Assert.AreEqual(secondary.Identity, corpse.Owner);
            Assert.AreEqual(winner.Identity, corpse.LootWinner);
            var loot = corpse.Loot.EnumerateSlots().First(slot => slot.Value.LowId == lootId);
            Assert.IsFalse(corpse.TryUse(encounter.World.Second));
            Assert.IsTrue(corpse.TryUse(winner));
            Assert.IsTrue(inventory.Session.Messages.OfType<InventoryUpdateMessage>()
                .Any(update => update.BagIdentity == corpse.Identity && update.Entries.Any(entry => entry.LowId == lootId)));

            var move = new ClientMoveItemToInventoryMessageHandler(
                new InventoryMoveService(new StubLogger(), inventory.Flush, inventory.Actions));
            int destination = winner.Inventory.Inventory.Offset;
            var take = new ClientMoveItemToInventoryMessage
            {
                Identity = winner.Identity,
                SourceContainer = new Identity
                {
                    Type = IdentityType.Backpack,
                    Instance = (corpse.InventoryHandle << 16) | loot.Key
                },
                TargetPlacement = destination
            };
            move.Handle(take, inventory.Session);
            Assert.AreSame(loot.Value, winner.Inventory.Inventory.Content[destination]);
            Assert.IsTrue(loot.Value.IsPersisted);
            Assert.IsFalse(corpse.Loot.EnumerateSlots().Any(slot => slot.Key == loot.Key));
            move.Handle(take, inventory.Session);
            Assert.AreEqual(1, inventory.Persistence.Calls);
            corpse.Close();
        }
        finally
        {
            Data.InstallHashItems(previous);
            encounter.World.Registry.Unregister(winner.Identity);
            winner.Playfield = null;
        }
    }

    static void AssertPosition(Dynel actor, double x, double y, double z)
    {
        Assert.AreEqual(x, actor.Position.x, 0.001);
        Assert.AreEqual(y, actor.Position.y, 0.001);
        Assert.AreEqual(z, actor.Position.z, 0.001);
    }

    sealed class Roll(int value) : Random
    {
        public override int Next(int maxValue) => Math.Min(value, maxValue - 1);
        public override int Next(int minValue, int maxValue) => Math.Min(minValue + value, maxValue - 1);
    }

    sealed class EncounterClock : TimeProvider
    {
        DateTimeOffset _utc = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _utc;
        public void Advance(TimeSpan step) => _utc += step;
    }

    sealed class Encounter : IDisposable
    {
        readonly EncounterClock _clock = new();
        readonly int _resource;
        public TriggerTestWorld World { get; }
        public SpawnService Spawns { get; }

        public Encounter(int resource, int? runtimeId = null, Random? random = null, bool withOutdoorCells = false)
        {
            _resource = resource;
            var logger = new StubLogger();
            var items = new ItemBuilder(Templates, new StubInstanceIdAllocator(), logger);
            var manager = Unused<PlayfieldManager>();
            World = new TriggerTestWorld(items: items, data: Data, templates: Templates, playfieldId: resource,
                runtimeInstanceId: runtimeId, localityMetadata: withOutdoorCells ? Data.GetPlayfieldMetaData(resource) : null,
                configure: services => services
                    .AddSingleton(provider => new PetService(provider.GetRequiredService<Playfield>(), Data, logger))
                    .AddSingleton(provider => new NpcContentActivationService(provider.GetRequiredService<Playfield>(),
                        provider.GetRequiredService<DynelRegistry>(), provider.GetRequiredService<PlayfieldLocality>(),
                        items, Templates, Data))
                    .AddSingleton(provider => new QuestPropService(provider.GetRequiredService<Playfield>(),
                        provider.GetRequiredService<DynelRegistry>(), provider.GetRequiredService<PlayfieldLocality>(),
                        Templates, null!))
                    .AddSingleton(provider => new SpawnService(provider,
                        provider.GetRequiredService<DynelRegistry>(), logger, provider.GetRequiredService<Playfield>(),
                        manager, Data, items, provider.GetRequiredService<HashItemMinter>(),
                        provider.GetRequiredService<InventoryFlushService>(), Unused<TradeService>(),
                        Unused<CharacterSnapshotService>(), deathEventClock: _clock, deathEventRandom: random)));
            World.Playfield.GetRequiredService<WorldSimulationAccess>().Instance = null;
            Set("_playfieldManager", manager);
            Set("_dynelRegistry", World.Registry);
            Set("_logger", logger);
            Set("_incomingTransfers", new ConcurrentDictionary<PlayfieldTransfer, byte>());
            Set("_outgoingTransfers", new ConcurrentDictionary<PlayfieldTransfer, byte>());
            World.First.Stats.Set(CharacterStat.Level, 220);
            World.Second.Stats.Set(CharacterStat.Level, 220);
            Spawns = World.Playfield.GetRequiredService<SpawnService>();
        }

        public NpcCharacter Spawn(string hash, SpawnSource source = SpawnSource.HashSpawn)
        {
            var point = Data.GetPlayfieldSpawns(_resource).Spawns.First(p => p.HashText == hash);
            Assert.IsTrue(Data.TryResolveMobTemplate(hash, point.MinLevel, out var template));
            return Spawns.SpawnMob(template, new(point.Position[0], point.Position[1], point.Position[2]),
                level: point.MinLevel, spawnSource: source, spawnHash: hash, attachDefaultBrain: false);
        }

        public NpcCharacter[] Children(string hash) => World.Registry.Dynels().OfType<NpcCharacter>()
            .Where(n => n.MobTemplate?.Hash == hash).ToArray();

        public Corpse[] CorpsesOf(NpcCharacter npc) => World.Registry.Dynels().OfType<Corpse>()
            .Where(corpse => corpse.Owner == npc.Identity).ToArray();

        public void Kill(NpcCharacter npc, bool completeCorpse = true, Character? attacker = null)
        {
            attacker ??= World.First;
            World.OnTick(() =>
            {
                attacker.Position = npc.Position;
                npc.WorldKillXpCaptured = true;
                Assert.IsTrue(npc.ApplyDamage(attacker, npc.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
                Assert.AreEqual(attacker is Player, npc.PlayersEarnedSpoils());
                if (completeCorpse)
                    npc.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0);
            });
        }

        public void Advance(TimeSpan step, bool deathOnly = false)
        {
            _clock.Advance(step);
            if (deathOnly)
                World.OnTick(Spawns.TickEquipmentDeathSpawns);
            else
                World.OnTick(Spawns.Tick);
        }

        public void PlaceObservers(NpcCharacter actor)
        {
            foreach (Player player in new[] { World.First, World.Second })
            {
                player.Position = actor.Position;
                World.Locality.ActivatePlayerVisibility(player);
            }
        }

        public void RemovePlayer(Player player)
        {
            World.Locality.UnregisterDynel(player);
            World.Registry.Unregister(player.Identity);
            player.Playfield = null;
        }

        public void ReturnObserver(Player player)
        {
            player.Playfield = World.Playfield;
            World.Registry.Register(player);
            World.Locality.RegisterDynel(player);
            World.Locality.ActivatePlayerVisibility(player);
        }

        public void Shutdown()
        {
            RemovePlayer(World.First);
            RemovePlayer(World.Second);
            World.Playfield.Dispose();
        }

        void Set(string name, object value) => typeof(Playfield)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(World.Playfield, value);

        static T Unused<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        public void Dispose() => World.Dispose();
    }
}
