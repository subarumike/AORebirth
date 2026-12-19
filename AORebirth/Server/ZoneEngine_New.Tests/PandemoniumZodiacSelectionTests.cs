namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

using AORebirth.Enums;
using AORebirth.World.Contracts;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Teams;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
[DoNotParallelize]
public sealed class PandemoniumZodiacSelectionTests
{
    const int Entrance = 4328;
    const int Resource = 4389;
    const int SelectionCount = 100_000;
    const int InstanceCount = 1_000;

    static readonly string[] Locations = ["PNZO", "PAZO", "PNZD", "PAZD"];
    static readonly string[][] Candidates =
        [["Aries", "Leo", "Virgo"], ["Aquarius", "Cancer", "Gemini"],
         ["Libra", "Pisces", "Taurus"], ["Capricorn", "Sagittarius", "Scorpio"]];
    static readonly Dictionary<string, int[]> DedicatedLoot = new()
    {
        ["Aries"] = [244405, 244469, 244540, 244541, 244542], ["Leo"] = [244573, 244574, 244575, 244578],
        ["Virgo"] = [244662, 244663, 244664, 244665], ["Aquarius"] = [244223, 244357, 244358, 244376],
        ["Cancer"] = [244543, 244558, 244559, 244560], ["Gemini"] = [244565, 244566, 244567, 244572],
        ["Libra"] = [244579, 244581, 244635, 244637], ["Pisces"] = [244638, 244639, 244640, 244641],
        ["Taurus"] = [244658, 244659, 244660, 244661], ["Capricorn"] = [244561, 244562, 244563, 244564],
        ["Sagittarius"] = [244643, 244644, 244645, 244647], ["Scorpio"] = [244648, 244650, 244654, 244655]
    };

    static readonly MethodInfo EvaluateCell = typeof(HashSpawnSystem)
        .GetMethod("EvaluateCell", BindingFlags.Instance | BindingFlags.NonPublic)!;
    static readonly MethodInfo SleepCell = typeof(HashSpawnSystem)
        .GetMethod("OnCellSleep", BindingFlags.Instance | BindingFlags.NonPublic)!;

    static GameDataStore Data => RequirementMaskTests.Data;

    [TestMethod]
    public void SeededSelectionsCoverEachAuthoredZodiacPool()
    {
        var counts = Locations.ToDictionary(hash => hash, _ => new Dictionary<string, int>());
        var rolls = new Random(1404389);
        var spawns = new List<MobTemplate>(1);
        foreach (string hash in Locations)
        {
            var point = Data.GetPlayfieldSpawns(Resource).Spawns.Single(entry => entry.HashText == hash);
            for (int i = 0; i < SelectionCount; i++)
            {
                spawns.Clear();
                Data.LoadedNpcTemplates.CollectSpawns(point.NpcTemplateHash ?? hash, point.MinLevel, spawns, rolls);
                Assert.HasCount(1, spawns);
                Add(counts[hash], spawns[0].Name);
            }
        }
        VerifyCounts("seeded", counts, SelectionCount, tolerance: 0.012);
    }

    [TestMethod]
    public void IndependentRaidAllocationsSpawnExactlyOneZodiacPerLocation()
    {
        DateTime now = DateTime.UnixEpoch;
        var registry = new RaidPlayfieldRegistry(() => now);
        var counts = Locations.ToDictionary(hash => hash, _ => new Dictionary<string, int>());
        var catalog = RequirementMaskTests.Catalog;
        var items = new ItemBuilder(catalog, new StubInstanceIdAllocator(), new StubLogger());
        var policy = Data.GetPlayfieldMetaData(Resource)!.RaidInstance!;
        int consecutiveMatches = 0;
        string? previousNorth = null;
        for (int i = 0; i < InstanceCount; i++)
        {
            if (i > 0 && i % 100 == 0)
            {
                now = now.AddMinutes(11);
                registry.PruneUnloaded(new HashSet<int>(), TimeSpan.FromMinutes(10));
            }
            TeamSnapshot raid = new(i + 1, i + 1, [i + 1], true);
            Assert.IsTrue(registry.TryEnter(Entrance, Entrance, Resource, policy, raid.LeaderId, raid, out int id));
            Assert.IsTrue(RaidPlayfieldIds.TryGetResource(id, out int resource));
            Assert.AreEqual(Resource, resource);
            using var world = new HalloweenActivationTests.World(Data.RootPath, new(), Resource, catalog, items,
                data: Data, runtimeId: id);
            foreach (string hash in Locations)
            {
                var point = world.Points.Single(p => p.HashText == hash);
                var npc = Spawn(world, point);
                Add(counts[hash], npc.Name);
                Assert.AreSame(world.Playfield, npc.Playfield);
                Assert.AreEqual(point.Sites[0].Centre, npc.Position);
                if (hash == "PAZD")
                {
                    if (npc.Name == previousNorth)
                        consecutiveMatches++;
                    previousNorth = npc.Name;
                }
            }
        }
        Console.WriteLine($"ZODIAC_REPETITIONS North={consecutiveMatches}");
        VerifyCounts("allocated", counts, InstanceCount, tolerance: 0.11);
        Assert.IsGreaterThan(0, consecutiveMatches);
    }

    [TestMethod]
    public void LockedRaidKeepsLivingSelectionAndNeverReplacesADefeatedZodiac()
    {
        var clock = new SpawnClock();
        var registry = new RaidPlayfieldRegistry(() => clock.GetUtcNow().UtcDateTime);
        var worlds = new Dictionary<int, Playfield>();
        var manager = (PlayfieldManager)RuntimeHelpers.GetUninitializedObject(typeof(PlayfieldManager));
        SetManager("_sync", new Lock());
        SetManager("_playfields", worlds);
        SetManager("_raidPlayfields", registry);
        var policy = Data.GetPlayfieldMetaData(Resource)!.RaidInstance!;
        TeamSnapshot firstRaid = new(1, 100, [100, 101], true);
        TeamSnapshot secondRaid = new(2, 200, [200, 201], true);
        using var first = Enter(firstRaid);
        using var second = Enter(secondRaid);
        int firstId = first.Playfield.Identity.Instance;
        int secondId = second.Playfield.Identity.Instance;
        Assert.AreNotEqual(firstId, secondId);

        HashSpawnPoint westPoint = Point(first, "PNZO");
        HashSpawnPoint northPoint = Point(first, "PAZD");
        HashSpawnPoint otherNorthPoint = Point(second, "PAZD");
        var defeated = Spawn(first, northPoint);
        var survivor = Spawn(first, westPoint);
        var otherNorth = Spawn(second, otherNorthPoint);
        var leader = PlayerAt(first, firstRaid.LeaderId, defeated.Position);
        var partner = PlayerAt(first, 101, survivor.Position);
        PlayerAt(second, secondRaid.LeaderId, otherNorth.Position);

        Corpse corpse = Kill(first, leader, defeated);
        Assert.AreEqual(defeated.Identity, corpse.Owner);
        Assert.IsTrue(registry.CanReenterSavedInstance(firstId, leader.Identity.Instance));
        Assert.IsTrue(registry.CanReenterSavedInstance(firstId, partner.Identity.Instance));
        Assert.IsFalse(registry.CanReenterSavedInstance(secondId, leader.Identity.Instance));
        var transferred = firstRaid with { LeaderId = partner.Identity.Instance };
        Assert.IsTrue(registry.TryEnter(Entrance, Entrance, Resource, policy, transferred.LeaderId, transferred, out int same));
        Assert.AreEqual(firstId, same);
        Assert.IsFalse(registry.CanTransfer(firstId, Entrance, Entrance, secondRaid.LeaderId, secondRaid));

        first.OnTick(() => SleepCell.Invoke(first.System, [westPoint.CellId]));
        Assert.IsEmpty(westPoint.MembersSnapshot());
        NpcCharacter returned = Spawn(first, westPoint);
        Assert.AreNotSame(survivor, returned);
        Assert.AreEqual(survivor.Name, returned.Name);
        Assert.AreEqual(survivor.Position, returned.Position);

        clock.Advance(TimeSpan.FromHours(6) + TimeSpan.FromSeconds(1));
        first.OnTick(() => EvaluateCell.Invoke(first.System, [new List<HashSpawnPoint> { northPoint }]));
        Console.WriteLine($"ZODIAC_LOCK first={firstId} second={secondId} retired={northPoint.Retired} "
            + $"replacements={northPoint.MembersSnapshot().Length} reawakened={returned.Name} other={otherNorth.Name}");
        Assert.IsTrue(northPoint.Retired);
        Assert.IsEmpty(northPoint.MembersSnapshot());
        Assert.AreSame(otherNorth, otherNorthPoint.MembersSnapshot().Single());

        HalloweenActivationTests.World Enter(TeamSnapshot raid)
        {
            Assert.IsTrue(registry.TryEnter(Entrance, Entrance, Resource, policy, raid.LeaderId, raid, out int id));
            var world = CreateWorld(id, manager, clock);
            worlds.Add(id, world.Playfield);
            foreach (int member in raid.MemberIds)
                registry.RecordArrival(id, member);
            return world;
        }

        void SetManager(string name, object value) => typeof(PlayfieldManager)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(manager, value);
    }

    [TestMethod]
    public void EveryDocumentedDedicatedRewardHasAProductionLootPath()
    {
        var catalog = RequirementMaskTests.Catalog;
        var minter = new HashItemMinter(Data, catalog, new ItemBuilder(catalog, new StubInstanceIdAllocator(), new StubLogger()));
        var original = Data.LoadedHashItems;
        var random = new Random(140240);
        var loot = new List<(int LowId, int HighId, int Quality)>();
        var spawned = new List<MobTemplate>();
        try
        {
            Data.InstallHashItems(HashItemCatalog.Parse(File.ReadAllText(Data.HashItemsPath), new Random(140250)));
            foreach (string location in Locations)
            {
                spawned.Clear();
                var seen = new Dictionary<string, HashSet<int>>();
                for (int pick = 0; pick < 100; pick++)
                {
                    spawned.Clear();
                    Data.LoadedNpcTemplates.CollectSpawns(location, 240, spawned, random);
                    MobTemplate npc = spawned.Single();
                    if (!seen.TryAdd(npc.Name, []))
                        continue;
                    for (int roll = 0; roll < 1000; roll++)
                    {
                        loot.Clear();
                        LootableDynel.RollItemTable(npc.ItemTable, 240, minter, Corpse.LootCapacity, 25, loot, random);
                        foreach (var item in loot)
                            if (item.Quality == 250 && DedicatedLoot[npc.Name].Contains(item.LowId))
                                seen[npc.Name].Add(item.LowId);
                    }
                    CollectionAssert.AreEquivalent(DedicatedLoot[npc.Name], seen[npc.Name].ToArray(), npc.Name);
                }
                Assert.HasCount(3, seen, location);
            }
        }
        finally
        {
            Data.InstallHashItems(original);
        }
    }

    [TestMethod]
    public void EveryZodiacCanFightAndProducesItsDocumentedLoot()
    {
        var witnessed = new HashSet<string>();
        var raids = new RaidPlayfieldRegistry(() => DateTime.UnixEpoch);
        var policy = Data.GetPlayfieldMetaData(Resource)!.RaidInstance!;
        for (int attempt = 0; attempt < 64 && witnessed.Count < DedicatedLoot.Count; attempt++)
        {
            TeamSnapshot raid = new(attempt + 1, attempt + 1, [attempt + 1], true);
            Assert.IsTrue(raids.TryEnter(Entrance, Entrance, Resource, policy, raid.LeaderId, raid, out int id));
            using var world = CreateWorld(id);
            Player? player = null;
            foreach (string location in Locations)
            {
                NpcCharacter npc = Spawn(world, Point(world, location));
                if (witnessed.Contains(npc.Name))
                    continue;

                player ??= PlayerAt(world, raid.LeaderId, npc.Position);
                player.Position = npc.Position;
                Assert.IsTrue(npc.IsImmobile);
                Assert.IsTrue(CombatRules.CanAttack(npc, player));
                Assert.IsTrue(npc.Brain!.CanAttackNow(player));
                Assert.AreEqual(240, npc.Stats.GetOrZero(CharacterStat.Level));

                var corpse = Kill(world, player, npc);
                Assert.AreEqual(player.Identity, corpse.LootWinner);
                int[] drops = corpse.Loot.EnumerateSlots().Select(row => row.Value.LowId).ToArray();
                int[] named = drops.Intersect(DedicatedLoot[npc.Name]).ToArray();
                if (named.Length > 0)
                {
                    witnessed.Add(npc.Name);
                    Console.WriteLine($"ZODIAC_CORPSE {location}/{npc.Name} items={string.Join(",", named)}");
                }
            }
        }
        CollectionAssert.AreEquivalent(DedicatedLoot.Keys.ToArray(), witnessed.ToArray(),
            $"Missing dedicated corpse loot for {string.Join(", ", DedicatedLoot.Keys.Except(witnessed))}.");
    }

    static HalloweenActivationTests.World CreateWorld(int id, PlayfieldManager? manager = null, TimeProvider? clock = null)
    {
        var catalog = RequirementMaskTests.Catalog;
        var items = new ItemBuilder(catalog, new StubInstanceIdAllocator(), new StubLogger());
        return new HalloweenActivationTests.World(Data.RootPath, new(), Resource, catalog, items,
            data: Data, runtimeId: id, manager: manager, clock: clock);
    }

    static HashSpawnPoint Point(HalloweenActivationTests.World world, string hash)
        => world.Points.Single(point => point.HashText == hash);

    static Player PlayerAt(HalloweenActivationTests.World world, int id, Vector3 position)
    {
        var player = TestWorld.CreatePlayer(id);
        player.Playfield = world.Playfield;
        player.Position = position;
        var session = new RecordingZoneSession { State = SessionState.InPlay };
        session.BindPlayer(player);
        player.Session = session;
        world.Registry.Register(player);
        world.Locality.RegisterDynel(player);
        return player;
    }

    static Corpse Kill(HalloweenActivationTests.World world, Player player, NpcCharacter npc)
    {
        world.OnTick(() =>
        {
            player.Position = npc.Position;
            Assert.IsTrue(CombatRules.CanAttack(player, npc));
            npc.WorldKillXpCaptured = true;
            Assert.IsTrue(npc.ApplyDamage(player, npc.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
            Assert.IsTrue(npc.PlayersEarnedSpoils());
            npc.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0);
        });
        return world.Registry.Dynels().OfType<Corpse>().Single(corpse => corpse.Owner == npc.Identity);
    }

    sealed class SpawnClock : TimeProvider
    {
        DateTimeOffset _now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan amount) => _now += amount;
    }

    static NpcCharacter Spawn(HalloweenActivationTests.World world, HashSpawnPoint point)
    {
        world.OnTick(() => EvaluateCell.Invoke(world.System, [new List<HashSpawnPoint> { point }]));
        return (NpcCharacter)point.MembersSnapshot().Single();
    }

    static void Add(Dictionary<string, int> counts, string name)
        => counts[name] = counts.GetValueOrDefault(name) + 1;

    static void VerifyCounts(string stage, Dictionary<string, Dictionary<string, int>> counts, int samples,
        double tolerance)
    {
        foreach (string location in Locations)
            Console.WriteLine($"ZODIAC_SELECTION {stage} {location} total={samples} "
                + string.Join(" ", counts[location].OrderBy(row => row.Key).Select(row => $"{row.Key}={row.Value}")));
        for (int i = 0; i < Locations.Length; i++)
        {
            var countsAtLocation = counts[Locations[i]];
            CollectionAssert.AreEquivalent(Candidates[i], countsAtLocation.Keys.ToArray(), Locations[i]);
            foreach (var (name, count) in countsAtLocation)
                Assert.IsTrue(Math.Abs((double)count / samples - 1.0 / 3) < tolerance, $"{Locations[i]}/{name}: {count}");
        }
    }
}
