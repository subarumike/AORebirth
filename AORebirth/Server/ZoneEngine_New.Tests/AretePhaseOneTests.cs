namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using AORebirth.Core.GameData;
using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Characters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.NpcScripts;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed class AretePhaseOneTests
{
    const int PlayfieldId = 6553;
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    static readonly Lazy<Catalogs> Content = new(() => new Catalogs());

    sealed record Witness(string Hash, int Level, int Body, int Health, int Credits,
                          bool Hostile, string[] Weapons, int[] Drops, int[] ObservedLowIds);

    sealed class Catalogs
    {
        public readonly GameDataStore Data;
        public readonly ItemTemplateCatalog Items;
        public readonly GameplaySettings Settings;
        public readonly Witness[] Expected;

        public Catalogs()
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "AORebirth", "Server",
                    "ZoneEngine_New.Tests", "ZoneEngine_New.Tests.csproj")))
                root = root.Parent;
            Assert.IsNotNull(root);
            var logger = new StubLogger();
            string contentRoot = Path.Combine(root.FullName, "GameData");
            Data = new GameDataStore(logger, TeleportDestinationCatalog.Load(contentRoot, logger), contentRoot);
            Items = new ItemTemplateCatalog(Data, logger);
            Settings = GameplaySettings.Load(Path.Combine(root.FullName, "AORebirth", "Config", "Gameplay.json"));
            static int[] Ids(string field) => field.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
            Expected = File.ReadLines(Path.Combine(root.FullName, "AORebirth", "Server",
                    "ZoneEngine_New.Tests", "AretePhaseOne.csv")).Skip(1)
                .Select(line => line.Split(','))
                .Select(r => new Witness(r[0], int.Parse(r[1]), int.Parse(r[2]), int.Parse(r[3]), int.Parse(r[4]),
                    r[5] == "1", r[6].Split(' '), Ids(r[7]), Ids(r[8])))
                .ToArray();
        }
    }

    [TestMethod]
    public void EstablishedPointsStillBindAndEveryRequestedLevelResolves()
    {
        var data = Content.Value.Data;
        using var world = new World();
        lock (world.Tick)
        {
            Assert.AreEqual(377, world.Points.Count);
            Assert.IsFalse(data.CanBindNpcSpawn(world.Points.Single(point => point.HashText == "REGD").HashText),
                "Promote a final placement identity only with an authenticated binding.");
            var established = world.Points.Where(p => p.HashText != "REGD").ToArray();
            Assert.AreEqual(376, established.Length);
            foreach (var p in established)
            {
                Assert.IsNull(p.PendingIdentity, p.Key);
                var members = world.Spawn(p);
                Assert.IsTrue(members.Length > 0, p.Key);
                foreach (var npc in members.OfType<NpcCharacter>())
                    Assert.IsFalse(npc.MobTemplate!.UnresolvedPlaceholder, p.Key);
            }

            int covered = 0;
            int combinations = 0;
            foreach (var p in established)
            {
                var rows = Content.Value.Expected.Where(e => e.Hash == p.HashText).ToArray();
                if (rows.Length == 0)
                    continue;
                covered++;
                var actor = p.MembersSnapshot().OfType<NpcCharacter>().Single();
                var resolved = rows.Single(e => e.Level == actor.Stats.GetOrZero(CharacterStat.Level));
                Assert.AreEqual(resolved.Health, actor.Stats.GetOrZero(CharacterStat.Health), p.Key);
                CollectionAssert.AreEquivalent(resolved.Weapons, actor.Weapons.Values.Select(w => w.SawTagName).ToArray(), p.Key);
                for (int level = p.MinLevel; level <= p.MaxLevel; level++)
                {
                    combinations++;
                    var expected = rows.Single(e => e.Level == level);
                    Assert.IsTrue(data.TryResolveMobTemplate(p.Source.NpcTemplateHash ?? p.HashText, level, out var template));
                    var stats = data.ComposeNpcStats(template, level);
                    Assert.AreEqual(level, stats[(int)CharacterStat.Level], p.Key);
                    Assert.AreEqual(expected.Health, stats[(int)CharacterStat.MaxHealth], p.Key);
                    Assert.AreEqual(expected.Body, stats[(int)CharacterStat.MonsterData], p.Key);
                }
            }
            Assert.AreEqual(180, covered);
            Assert.AreEqual(463, combinations);
        }
    }

    [TestMethod]
    public void ProtectedAreteActorsRejectCombatInBothDirections()
    {
        using var world = new World();
        lock (world.Tick)
        {
            var npcs = world.Points.Where(point => point.HashText != "REGD")
                .SelectMany(world.Spawn).OfType<NpcCharacter>().ToArray();
            var rex = npcs.Single(npc => npc.Name == "Rex Larsson");
            var protectedNpcs = npcs.Where(npc => !npc.Attackable).ToArray();
            Assert.IsTrue(protectedNpcs.Contains(rex), "The mandatory introduction must have a protected mission giver.");
            var player = world.AddPlayer(301, rex);
            foreach (NpcCharacter npc in protectedNpcs)
            {
                player.Position = npc.Position;
                int health = npc.Stats.GetOrZero(CharacterStat.Health);
                Assert.IsFalse(CombatRules.CanAttack(player, npc), npc.Name);
                Assert.IsFalse(CombatRules.CanAttack(npc, player), npc.Name);
                Assert.IsFalse(npc.ApplyDamage(player, 1, HitType.Normal), npc.Name);
                Assert.AreEqual(health, npc.Stats.GetOrZero(CharacterStat.Health), npc.Name);
                Assert.AreEqual(0, npc.FightingTarget.Instance, npc.Name);
            }
        }
    }

    [TestMethod]
    public void EveryBandSupportsCombatRewardsAndTimedReturn()
    {
        Assert.AreEqual(27, Content.Value.Expected.Length);
        using var index = new World();
        int tested = 0;
        foreach (var row in Content.Value.Expected)
        {
            foreach (var placement in index.Points.Where(p => p.HashText == row.Hash))
            {
                if (row.Level < placement.MinLevel || row.Level > placement.MaxLevel)
                    continue;

                // A clean registry per fight prevents nearby actors from contributing threat or XP.
                using var world = new World();
                lock (world.Tick)
                {
                    var point = world.Points.Single(p => p.Key == placement.Key);
                    // Pin just the level roll. The regular spawn path still resolves and equips this actor.
                    point.HoldsRoll = true;
                    point.RolledLevel = row.Level;
                    try
                    {
                        var npc = (NpcCharacter)world.Spawn(point).Single();
                        CheckBand(world, point, npc, row);
                        tested++;
                    }
                    catch (Exception e)
                    {
                        Assert.Fail($"{point.Key} at level {row.Level} failed. {e}");
                    }
                }
            }
        }
        Assert.AreEqual(463, tested);
    }

    static void CheckBand(World world, HashSpawnPoint point, NpcCharacter npc, Witness row)
    {
        Assert.AreEqual(row.Level, npc.Stats.GetOrZero(CharacterStat.Level));
        Assert.AreEqual(row.Health, npc.Stats.GetOrZero(CharacterStat.Health));
        Assert.AreEqual(row.Health, npc.Stats.GetOrZero(CharacterStat.MaxHealth));
        Assert.IsTrue(npc.Attackable);
        Assert.IsNotNull(npc.Brain);
        CollectionAssert.AreEquivalent(row.Weapons, npc.Weapons.Values.Select(w => w.SawTagName).ToArray());
        Assert.AreEqual(row.Weapons.Length, npc.BuildSpecialAttackWeaponMessage().Specials.Length);
        Assert.IsTrue(npc.Weapons.Values.All(w => w.Item != null && !w.IsSyntheticFist));

        var player = world.AddPlayer(1, npc);
        npc.Brain.TryProximityAggro(player);
        Assert.AreEqual(row.Hostile, npc.Brain.Hate.Contains(player.Identity), "Unprovoked aggression");
        npc.Brain.ClearHate();
        Assert.IsFalse(npc.ApplyDamage(player, 1, HitType.Normal));
        Assert.AreEqual(row.Health - 1, npc.Stats.GetOrZero(CharacterStat.Health));
        Assert.IsTrue(npc.Brain.Hate.Contains(player.Identity), "Threat after taking damage");
        int health = player.Stats.GetOrZero(CharacterStat.Health);
        for (int step = 0; step < 160 && player.Stats.GetOrZero(CharacterStat.Health) == health; step++)
            npc.Tick(0.25);
        Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.Health) < health, $"No retaliation against {npc.FightingTarget}");

        Assert.IsTrue(Content.Value.Data.TryGetXpLevel(row.Level, out var xp));
        Assert.IsTrue(xp.KillAward > 0);
        int initial = player.Stats.GetOrZero(CharacterStat.XP);
        var before = DateTime.UtcNow;
        Assert.IsTrue(npc.ApplyDamage(player, row.Health, HitType.Normal));
        npc.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0);
        int expectedXp = player.ApplySideXpBonus(player.ApplyXpRateModifier(xp.KillAward));
        Assert.AreEqual(expectedXp, player.Stats.GetOrZero(CharacterStat.XP) - initial, "Equal-level solo kill XP");
        var corpse = world.Registry.Dynels().OfType<Corpse>().Single(c => c.Owner == npc.Identity);
        Assert.AreEqual(player.Identity, corpse.LootWinner);
        var other = world.AddPlayer(2, npc);
        Assert.IsFalse(corpse.TryUse(other));
        int credits = player.Stats.GetOrZero(CharacterStat.Cash);
        Assert.IsTrue(corpse.TryUse(player));
        Assert.AreEqual(credits + row.Credits, player.Stats.GetOrZero(CharacterStat.Cash));
        corpse.Close();
        Assert.IsTrue(corpse.TryUse(player));
        Assert.AreEqual(credits + row.Credits, player.Stats.GetOrZero(CharacterStat.Cash));
        Assert.AreEqual(HashSpawnState.Dead, point.State);
        Assert.IsTrue(point.NextSpawnTime >= before.AddSeconds(point.RespawnTimeSeconds));
        Assert.IsTrue(point.NextSpawnTime <= DateTime.UtcNow.AddSeconds(point.RespawnTimeSeconds));
        Assert.IsFalse(world.Due(point, point.NextSpawnTime.AddTicks(-1)));
        Assert.IsTrue(world.Due(point, point.NextSpawnTime));
        // Simulate elapsed windows, allowing ordinary chance rolls without wall-clock sleeps.
        point.NextSpawnTime = DateTime.UtcNow.AddSeconds(-100 * point.RespawnTimeSeconds);
        var replacement = (NpcCharacter)world.Spawn(point).Single();
        Assert.AreNotEqual(npc.Identity, replacement.Identity);
        Assert.AreEqual(row.Hash, replacement.SpawnHash);
        Assert.AreEqual(HashSpawnState.Alive, point.State);
    }

    [TestMethod]
    public void EveryTableRollsAndProgressionItemsMintAtUsableQuality()
    {
        using var world = new World();
        var data = Content.Value.Data;
        foreach (var row in Content.Value.Expected)
        {
            var point = world.Points.First(p => p.HashText == row.Hash);
            Assert.IsTrue(data.TryResolveMobTemplate(point.Source.NpcTemplateHash ?? row.Hash, row.Level, out var template));
            var results = new List<(int LowId, int HighId, int Quality)>();
            var eligible = new HashSet<int>();
            foreach (var entry in template.ItemTable)
            {
                if (entry.Chance < entry.ChanceOutOf)
                {
                    var rejected = new List<(int, int, int)>();
                    LootableDynel.RollItemTable([entry], row.Level, world.Minter, Corpse.LootCapacity, 25, rejected, new LastRoll());
                    Assert.AreEqual(0, rejected.Count, entry.Hash);
                }
                int start = results.Count;
                LootableDynel.RollItemTable([entry], row.Level, world.Minter, Corpse.LootCapacity, 25, results, new FirstRoll());
                Assert.AreEqual(entry.Repeats, results.Count - start, $"{row.Hash}/{row.Level} repeats for {entry.Hash}");
                if (entry.FixedQuality is int fixedQuality)
                    Assert.AreEqual(fixedQuality, results[start].Quality, entry.Hash);

                // A chance hit only selects one category member. Exercise every authored leaf separately.
                var leaves = new List<HashInstance>();
                data.CollectHashLeafInstances(entry.Hash, leaves);
                var (min, max) = entry.FixedQuality is int fixedQl
                    ? (fixedQl, fixedQl) : LootableDynel.QualityWindow(row.Level, entry.LevelMod);
                foreach (var leaf in leaves)
                {
                    var family = new List<(int LowId, int HighId, int Quality)>();
                    world.Minter.RollSpawnIds(leaf.Hash, min, max, row.Level, family);
                    Assert.AreEqual(1, family.Count, $"{row.Hash}/{row.Level} ineligible leaf {leaf.Hash}");
                    eligible.Add(family[0].LowId);
                    world.Minter.CreateWithNewInstance(family[0].LowId, family[0].HighId, family[0].Quality, ItemSource.Loot);
                }
            }
            foreach (int id in row.ObservedLowIds)
                Assert.IsTrue(eligible.Contains(id), $"{row.Hash}/{row.Level} cannot produce observed family {id}");
            foreach (int id in row.Drops)
                Assert.IsTrue(results.Any(x => x.LowId == id), $"{row.Hash}/{row.Level} missing {id}");
            foreach (var item in results)
            {
                Assert.IsTrue(Content.Value.Items.TryGet(item.LowId, out _));
                Assert.IsTrue(Content.Value.Items.TryGet(item.HighId, out _));
                Assert.IsTrue(item.Quality > 0);
                var minted = world.Minter.CreateWithNewInstance(item.LowId, item.HighId, item.Quality, ItemSource.Loot);
                Assert.AreEqual(item.Quality, minted.Quality);
                Assert.AreEqual(item.LowId, minted.LowId);
            }
        }
    }

    sealed class LastRoll : Random
    {
        public override int Next(int maxValue) => maxValue - 1;
    }

    sealed class FirstRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }

    internal sealed class World : IDisposable
    {
        static readonly MethodInfo ShouldSpawn = typeof(HashSpawnSystem).GetMethod("ShouldSpawn", Private)!;
        static readonly MethodInfo TrySpawn = typeof(HashSpawnSystem).GetMethod("TrySpawn", Private)!;
        readonly ServiceProvider services;
        readonly Playfield field = Blank<Playfield>();
        readonly PlayfieldLocality locality;
        readonly HashSpawnSystem system;
        readonly AuthoredQuestTests.ErrorLogger logger = new();
        public readonly Lock Tick = new();
        public readonly DynelRegistry Registry = new();
        public readonly HashItemMinter Minter;
        public readonly List<HashSpawnPoint> Points;

        internal Playfield Field => this.field;
        internal T Service<T>() where T : notnull => services.GetRequiredService<T>();

        public World(Action<IServiceCollection, HashItemMinter>? configure = null, bool native = false,
            RkDynaPrivateLootIntegrationTests.CountingIds? allocator = null, int playfieldId = PlayfieldId)
        {
            var data = Content.Value.Data;
            var catalog = Content.Value.Items;
            var metadata = data.GetPlayfieldMetaData(playfieldId);
            Assert.IsNotNull(metadata);
            locality = new PlayfieldLocality(playfieldId, metadata);
            Set("<Identity>k__BackingField", new Identity { Type = IdentityType.Playfield2, Instance = playfieldId });
            Set("<ResourceId>k__BackingField", playfieldId);
            Set("<MetaData>k__BackingField", metadata);
            Set("_tickSync", Tick);
            Set("_lifecycleSync", new Lock());
            Set("_pendingStatRebases", new ConcurrentDictionary<Character, byte>());
            Set("<FightModes>k__BackingField", DistrictFightModes.None);
            var ids = allocator ?? new RkDynaPrivateLootIntegrationTests.CountingIds();
            var items = new ItemBuilder(catalog, ids, logger);
            Minter = new HashItemMinter(data, catalog, items);
            var collection = new ServiceCollection()
                .AddSingleton(field).AddSingleton(Registry).AddSingleton(locality)
                .AddSingleton<IGameData>(data).AddSingleton<IZoneLogger>(logger)
                .AddSingleton<IItemBuilder>(items).AddSingleton<IItemTemplateCatalog>(catalog)
                .AddSingleton<IInventoryRepository>(new StubInventoryRepository())
                .AddSingleton(new InventoryMoveService(logger, Blank<InventoryFlushService>(), Blank<InventoryActionService>()))
                .AddSingleton<WorldSimulationAccess>().AddSingleton(Content.Value.Settings)
                .AddSingleton(new NpcContentActivationService(field, Registry, locality, items, catalog, data))
                .AddSingleton(provider => new SpawnService(provider, Registry, logger, field,
                    Blank<PlayfieldManager>(), data, items, Minter, Blank<InventoryFlushService>(),
                    Blank<TradeService>(), Blank<CharacterSnapshotService>()))
                .AddSingleton(provider => new HashSpawnSystem(field, provider.GetRequiredService<SpawnService>(), data, logger, Content.Value.Settings))
                .AddSingleton(ids).AddSingleton(Minter);
            configure?.Invoke(collection, Minter);
            services = collection.BuildServiceProvider();
            Set("_serviceProvider", services);
            system = services.GetRequiredService<HashSpawnSystem>();
            lock (Tick)
            {
                if (native)
                {
                    var create = typeof(SpawnService).GetMethod("CreateStaticDynel", Private)!;
                    var spawner = Service<SpawnService>();
                    foreach (var record in data.GetPlayfieldGeometry(playfieldId).Dynels!.Dynels)
                    {
                        var dynel = (StaticDynel)create.Invoke(spawner, [record])!;
                        Registry.Register(dynel);
                        locality.RegisterDynel(dynel);
                    }
                }
                services.GetRequiredService<NpcContentActivationService>().Activate();
                system.Initialize(locality);
            }
            Points = (List<HashSpawnPoint>)typeof(HashSpawnSystem).GetField("_allPoints", Private)!.GetValue(system)!;
        }

        public bool Due(HashSpawnPoint point, DateTime time) => (bool)ShouldSpawn.Invoke(system, [point, time])!;

        public Dynel[] Spawn(HashSpawnPoint point)
        {
            Assert.IsTrue((bool)TrySpawn.Invoke(system, [point, false])!, point.Key + " " + logger.LastError);
            return point.MembersSnapshot();
        }

        public Player AddPlayer(int id, Dynel npc)
        {
            var player = TestWorld.CreatePlayer(id);
            player.Playfield = field;
            player.Position = new Vector3(npc.Position.x + 1, npc.Position.y, npc.Position.z);
            player.Stats.Set(CharacterStat.Level, npc is NpcCharacter actor ? actor.Stats.GetOrOne(CharacterStat.Level) : 1);
            player.Stats.Set(CharacterStat.PercentRemainingHealth, 100);
            player.Rebase();
            player.Stats.Set(CharacterStat.MaxHealth, 10000);
            player.Stats.Set(CharacterStat.Health, 10000);
            var session = new RecordingZoneSession { State = SessionState.InPlay };
            session.BindPlayer(player);
            player.Session = session;
            Registry.Register(player);
            locality.RegisterDynel(player);
            return player;
        }

        void Set(string name, object value) => typeof(Playfield).GetField(name, Private)!.SetValue(field, value);
        static T Blank<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        public void Dispose() => services.Dispose();
    }
}
