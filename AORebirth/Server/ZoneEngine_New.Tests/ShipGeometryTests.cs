namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.DungeonGenerator;
using AORebirth.World.Collision;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.WorldSimulation;
using Point = AORebirth.Core.Vector.Vector3;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Quests.Dungeons;

[TestClass]
[DoNotParallelize]
public sealed class ShipGeometryTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void AssignedLootUsesDistinctCellFamiliesAndNativeClumps()
    {
        using var f = new QuestDungeonDestinationTests.Fixture();
        var minter = new HashItemMinter(f.GameData, QuestDungeonDestinationTests.RuntimeItems.Value, f.Items);
        var expected = new[] { 265321, 265323, 265325, 265327, 265329, 265331, 265333, 265335,
            266354, 266356, 266358, 266360, 266363 };
        foreach (var (hash, level) in new[] { ("MOOB", 224), ("MOOB", 247), ("EBOT", 255) })
        {
            Assert.IsTrue(f.GameData.TryResolveMobTemplate(hash, level, out var template));
            var seen = new HashSet<int>();
            for (int seed = 0; seed < 200; seed++)
            {
                var loot = new List<LootableDynel.RolledLoot>();
                LootableDynel.RollLoot(template.ItemTable, null, null, false, level, minter, 30, 25, loot, new Random(seed));
                Assert.IsNotEmpty(loot);
                foreach (var drop in loot)
                {
                    Assert.AreEqual(drop.LowId + 1, drop.HighId);
                    Assert.IsTrue(drop.Quality is >= 1 and <= 300);
                    seen.Add(drop.LowId);
                }
            }
            CollectionAssert.AreEquivalent(expected, seen.ToArray(), hash);
        }
    }

    [TestMethod]
    public void ShipRewardDistribution()
    {
        using var f = new QuestDungeonDestinationTests.Fixture();
        var minter = new HashItemMinter(f.GameData, QuestDungeonDestinationTests.RuntimeItems.Value, f.Items);
        string[] keys = ["CAEX", "CEEX", "JAES", "JXES", "RMEO", "RMES", "AKCR", "CUCT", "JACO", "RACN",
            "CCCY", "CHCY", "JACY", "JXCA", "DASY", "SYAT", "ANOE", "ANON", "MDKN", "SHIPCO", "SHIPADS",
            "ATDE", "AOCO", "ACCN", "ANOV", "VOID", "NOVO", "HAQY", "CCAT", "CCAC", "MOOB", "EBOT", "MLOS", "MYOS", "MEOO",
            .. Enumerable.Range(1, 14).Select(i => $"SHIP{i:00}")];
        var report = new List<string> { "Hash,Model,Level,Corpses,Empty,Low,High,Count,MinQL,MaxQL" };
        foreach (string key in keys)
        {
            Assert.IsTrue(f.GameData.TryResolveMobTemplate(key, 1, out var source), key);
            bool rewards = source.ItemTable?.Any(t => t.QualityRadius != null) == true;
            foreach (int level in rewards ? new[] { 1, 150, 224, 247, 255, 300 } : new[] { 220 })
            {
                Assert.IsTrue(f.GameData.TryResolveMobTemplate(key, level, out var mob), key);
                foreach (bool prior in rewards ? new[] { true, false } : new[] { false })
                {
                    var table = (mob.ItemTable ?? []).Select(row => new ZoneEngine_New.Core.Mobs.MobItemTableEntry
                    {
                        Hash = row.Hash, Repeats = prior && key == "EBOT" && row.Hash == "C4LB" ? 1 : row.Repeats,
                        Chance = row.Chance, ChanceOutOf = row.ChanceOutOf,
                        QualityRadius = prior ? null : row.QualityRadius,
                        LevelMod = prior && row.QualityRadius != null ? 25 : row.LevelMod
                    }).ToList();
                    int trials = table.Count == 0 ? 1 : level is 1 or 150 or 300 ? 1000 : 10000;
                    int empty = 0, twice = 0;
                    var results = new Dictionary<(int Low, int High), (int Count, int Min, int Max)>();
                    var random = new Random(829 + level);
                    var rolls = new List<LootableDynel.RolledLoot>();
                    for (int i = 0; i < trials; i++)
                    {
                        rolls.Clear();
                        LootableDynel.RollLoot(table, null, null, false, level, minter, 20, 25, rolls, random);
                        if (rolls.Count == 0) empty++;
                        if (key == "EBOT" && rolls.Count(r => r.LowId is 266363 or 266364) == 2) twice++;
                        Assert.IsTrue(rolls.Count <= table.Sum(t => t.Repeats));
                        foreach (var drop in rolls)
                        {
                            var id = (drop.LowId, drop.HighId);
                            var prev = results.GetValueOrDefault(id, (0, 301, 0));
                            Assert.IsTrue(drop.Quality is >= 1 and <= 300);
                            if (drop.LowId is >= 265321 and <= 265335)
                            {
                                Assert.IsTrue(rewards);
                                Assert.AreEqual(drop.LowId + 1, drop.HighId);
                                if (!prior) Assert.IsTrue(Math.Abs(drop.Quality - level) <= 2);
                            }
                            results[id] = (prev.Item1 + 1, Math.Min(prev.Item2, drop.Quality), Math.Max(prev.Item3, drop.Quality));
                        }
                    }
                    if (key == "EBOT" && level == 255)
                        Assert.AreEqual(!prior, twice > 0, "Two low-range Cell Templates in one inventory");
                    if (rewards && level >= 150)
                        Assert.AreEqual(8, results.Keys.Count(k => k.Low is >= 265321 and <= 265335), key);
                    if (results.Count == 0) results.Add((0, 0), default);
                    string model = prior ? "D" : "E";
                    foreach (var (id, row) in results.OrderBy(x => x.Key.Low))
                        report.Add($"{key},{model},{level},{trials},{empty},{id.Low},{id.High},{row.Count},{row.Min},{row.Max}");
                }
            }
        }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(AppContext.BaseDirectory, "ship-rewards.csv"), report);
    }

    [TestMethod]
    public void UniversalFloors()
    {
        using var f = new QuestDungeonDestinationTests.Fixture();
        var data = new List<string> { "difficulty,puller,seed,floors,rooms,ordinary,ensigns,low,high,boss,level,hp,ac,evade" };
        int[] levels = [1, 10, 24, 25, 50, 75, 99, 100, 125, 150, 175, 179, 180, 199, 200, 201, 210, 219, 220];
        int field = QuestDungeonIds.FirstPlayfield + 1;
        foreach (string difficulty in new[] { "Easy", "Medium", "Hard" })
        {
            var raw = new TeamMissionOffer("829N", difficulty, 4364, 3221229836, 386);
            Assert.IsNull(f.Layouts.PlanAssignment(raw, 0, 0));
            int seed = 0;
            foreach (int level in levels)
            {
                var offer = f.Layouts.PlanAssignment(raw, level, difficulty == "Hard" ? 1 : 0)!;
                Assert.IsNull(offer.PartnerLevel);
                var plan = offer.Scale!;
                int floors = level < 25 ? 1 : level < 100 ? 2 : level < 180 ? 3 : 4;
                Assert.AreEqual(floors + 1, plan.Floors);
                Assert.IsTrue(plan.Low <= plan.High && plan.High <= plan.ObjectiveLevel);
                var layouts = new HashSet<string>();
                var totals = new HashSet<int>();
                for (int run = 0; run < 10; ++run)
                {
                    var layout = f.Layouts.GenerateAssigned(offer, field, ++seed, level);
                    f.AssertNoErrors();
                    Assert.IsNotNull(layout, $"{difficulty} L{level} seed {seed}");
                    layouts.Add(layout.Assignment!.GeneratorHash);
                    Assert.AreEqual(floors, layout.FloorTransitions.Count);
                    var rooms = layout.Generator.Rooms;
                    int chamber = layout.BossRoomIndex!.Value;
                    Assert.AreEqual(floors, (int)rooms[chamber].Floor);
                    Assert.IsTrue(DungeonObjectivePlacement.RoomDistances(layout.Geometry!, layout).All(d => d >= 0));
                    var actors = layout.AssignedEnemies.Where(a => a.RoomIndex != chamber).ToArray();
                    totals.Add(actors.Length);
                    for (int floor = 0; floor < floors; ++floor)
                        Assert.IsTrue(actors.Count(a => rooms[a.RoomIndex].Floor == floor) >= 4);
                    Assert.IsTrue(actors.All(a => a.Level >= plan.Low && a.Level <= plan.High));
                    var point = layout.SpawnPoints.Single(p => p.Objective);
                    var boss = layout.AssignedEnemies.Single(a => a.RoomIndex == chamber && a.PointIndex == point.PointIndex);
                    Assert.AreEqual(plan.ObjectiveLevel, boss.Level);
                    Assert.AreEqual(difficulty == "Hard" ? "EBOT" : "MOOB", boss.Hash);
                    Assert.IsTrue(f.GameData.TryResolveMobTemplate(boss.Hash, boss.Level, out var mob));
                    Assert.AreEqual(boss.Level, mob.Stats[54]);
                    int ensigns = actors.Count(a => a.Hash.StartsWith("SHIP", StringComparison.Ordinal));
                    data.Add($"{difficulty},{level},{seed},{floors},{rooms.Count(r => r.Floor < floors)},{actors.Length}," +
                        $"{ensigns},{actors.Min(a => a.Level)},{actors.Max(a => a.Level)},{boss.Hash},{boss.Level},{mob.Stats[1]},{mob.Stats[90]},{mob.Stats[154]}");
                    if (level == 220)
                    {
                        var prior = f.Layouts.GenerateAssigned(raw with { PartnerLevel = 200 }, field, seed, level)!;
                        CollectionAssert.AreEqual(prior.GeneratorPayload, layout.GeneratorPayload);
                        CollectionAssert.AreEqual(prior.AssignedEnemies.ToArray(), layout.AssignedEnemies.ToArray());
                    }
                }
                Assert.IsTrue(layouts.Count > 1 && totals.Count > 1, $"{difficulty} L{level}");
            }
        }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(AppContext.BaseDirectory, "universal-floors.csv"), data);
    }

    [TestMethod]
    public void EncounterMatrix()
    {
        using var f = new QuestDungeonDestinationTests.Fixture();
        var results = new List<string> { "Boss,Difficulty,Puller,Level,HP,ChamberSlots,ReleaseSlots" };
        int field = QuestDungeonIds.FirstPlayfield + 1;
        string[] bosses = ["MOOB", "EBOT", "MLOS", "MYOS", "MEOO", "CCAT"];
        foreach (string difficulty in new[] { "Easy", "Medium", "Hard" })
        for (int roll = 0; roll < bosses.Length; roll++)
        {
            int previous = 0;
            for (int level = 1; level <= 220; ++level)
            {
                var raw = new TeamMissionOffer("829N", difficulty, 4364, 3221229836, 386);
                var offer = f.Layouts.PlanAssignment(raw, level, roll + level * bosses.Length)!;
                var layout = f.Layouts.GenerateAssigned(offer, field, level * 101 + roll, level);
                f.AssertNoErrors();
                Assert.IsNotNull(layout, $"{difficulty} {level} {roll}");
                var chamber = layout.AssignedEnemies.Where(a => a.RoomIndex == layout.BossRoomIndex).ToArray();
                var objective = layout.SpawnPoints.Single(p => p.Objective);
                var boss = chamber.Single(a => a.PointIndex == objective.PointIndex);
                Assert.AreEqual(bosses[roll], boss.Hash);
                Assert.AreEqual(boss.Hash, offer.Scale!.Encounter);
                Assert.AreEqual(offer.Scale.ObjectiveLevel, boss.Level);
                Assert.IsTrue(f.GameData.TryResolveMobTemplate(boss.Hash, boss.Level, out var mob));
                Assert.AreEqual(boss.Level, mob.Stats[54]);
                Assert.IsTrue(mob.Stats[1] >= previous && mob.Stats[1] > 0);
                previous = mob.Stats[1];
                if (boss.Hash is "CCAT" or "MLOS")
                {
                    int expected = 1 + (int)Math.Round((boss.Level - 1) * 249d / 299);
                    Assert.IsTrue(chamber.Where(a => a != boss).All(a => a.Level == expected));
                }
                if (boss.Hash == "CCAT")
                {
                    Assert.AreEqual(42, chamber.Count(a => a.Hash == "AOCO"));
                    Assert.AreEqual(1, chamber.Count(a => a.Hash == "ACCN"));
                    Assert.AreEqual(42, chamber.Count(a => a.Hash == "HAQY"));
                    Assert.AreEqual(chamber.Single(a => a.Hash == "ACCN").PointIndex,
                        chamber.Single(a => a.Hash == "CCAC").Parent!.Value);
                }
                if (boss.Hash == "MLOS")
                {
                    Assert.AreEqual(7, chamber.Count(a => a.Hash == "ANOV"));
                    Assert.AreEqual(1, chamber.Count(a => a.Hash == "VOID"));
                    Assert.AreEqual(12, chamber.Count(a => a.Hash == "NOVO"));
                }
                results.Add($"{boss.Hash},{difficulty},{level},{boss.Level},{previous},{chamber.Length},{chamber.Count(a => a.Parent != null)}");
            }
        }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(AppContext.BaseDirectory, "encounter-levels.csv"), results);
    }

    [TestMethod]
    public void TeamFloors()
    {
        using var f = new QuestDungeonDestinationTests.Fixture();
        var data = new List<string>();
        foreach (string difficulty in new[] { "Easy", "Medium", "Hard" })
        {
            var offer = new TeamMissionOffer("829N", difficulty, 4364, 3221229836, 386) { PartnerLevel = 200 };
            for (int seed = 1; seed <= 100; seed++)
            {
                var layout = f.Layouts.GenerateAssigned(offer, QuestDungeonIds.FirstPlayfield + 1, seed, 220);
                f.AssertNoErrors();
                Assert.IsNotNull(layout, $"seed {seed}");
                Assert.AreEqual(4, layout.FloorTransitions.Count);
                Assert.IsNotNull(layout.BossRoomIndex);
                Assert.AreEqual(14, layout.Geometry!.Placements[layout.BossRoomIndex.Value].Template.InstanceId);
                var chamber = layout.Geometry.Placements[layout.BossRoomIndex.Value];
                var offset = DungeonRoomPlacer.RotateY(new(0.9f, 0.01f, difficulty == "Medium" ? -32.9f : -33.7f),
                    (chamber.Facing - chamber.Template.TemplateFacing) & 3);
                Assert.AreEqual(chamber.Placed + offset, layout.FloorTransitions.Last().To.Position);
                var rooms = layout.Generator.Rooms;
                Assert.AreEqual(5, rooms.Select(r => r.Floor).Distinct().Count());
                Assert.IsTrue(DungeonObjectivePlacement.RoomDistances(layout.Geometry, layout).All(d => d >= 0));
                for (int floor = 0; floor < 4; floor++)
                {
                    var actors = layout.AssignedEnemies.Where(a => rooms[a.RoomIndex].Floor == floor).ToArray();
                    Assert.IsTrue(actors.Length >= 4);
                    data.Add($"{difficulty},{seed},{floor},{rooms.Count(r => r.Floor == floor)},{actors.Length}," +
                        $"{actors.Count(a => a.Hash.StartsWith("SHIP", StringComparison.Ordinal))},{actors.Min(a => a.Level)},{actors.Max(a => a.Level)}");
                }
            }
        }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(AppContext.BaseDirectory, "team-floors.csv"), data);
    }

    [TestMethod]
    public void IndependentFloorTargets()
    {
        using var f = new QuestDungeonDestinationTests.Fixture();
        var profile = AssignedPopulation.Load(GameDataContentProvider.ForBaseRoot(f.GameData.RootPath), 386)!;
        Assert.AreEqual(new AssignedFloorTarget(4, 10), profile.FloorTarget);
        foreach (var invalid in new[] { new AssignedFloorTarget(0, 4), new AssignedFloorTarget(5, 4) })
            Assert.ThrowsExactly<System.IO.InvalidDataException>(() => (profile with { FloorTarget = invalid }).Validate());
        var offer = new TeamMissionOffer("829N", "Easy", 4364, 3221229836, 386);
        var sample = f.Layouts.GenerateAssigned(offer, QuestDungeonIds.FirstPlayfield + 1, 1, 150)!
            .SpawnPoints.First(p => !p.Reserved);
        // Synthetic second floor checks budgeting only. It is not a ship transition.
        var points = Enumerable.Range(0, 8).Select(i => sample with
        {
            RoomIndex = i / 4, Floor = i / 4, PointIndex = i % 4, Position = new(i % 4 * 5, i / 4 * 64, 0)
        }).ToArray();
        var roster = DungeonLayoutGenerator.RollPopulation(points, profile, offer, 150, 1);
        Assert.AreEqual(8, roster.Count);
        Assert.AreEqual(4, roster.Count(e => e.RoomIndex == 0));
        var lower = profile with { FloorTarget = new AssignedFloorTarget(2, 2) };
        Assert.AreEqual(4, DungeonLayoutGenerator.RollPopulation(points, lower, offer, 150, 1).Count);
        foreach (var blocked in new[] { points[7] with { Reserved = true }, points[7] with { Position = points[6].Position } })
        {
            points[7] = blocked;
            var error = Assert.ThrowsExactly<System.IO.InvalidDataException>(() =>
                DungeonLayoutGenerator.RollPopulation(points, profile, offer, 150, 1));
            StringAssert.Contains(error.Message, "Floor 1");
        }
    }

    [TestMethod]
    public void PopulationMatrix()
    {
        using var f = new QuestDungeonDestinationTests.Fixture();
        var profile = AssignedPopulation.Load(GameDataContentProvider.ForBaseRoot(f.GameData.RootPath), 386)!;
        Assert.ThrowsExactly<System.IO.InvalidDataException>(() =>
            (profile with { Areas = profile.Areas.Add(profile.Areas[0]) }).Validate());
        Assert.ThrowsExactly<System.IO.InvalidDataException>(() =>
            (profile with { Groups = profile.Groups.Add(profile.Groups[0]) }).Validate());
        Assert.ThrowsExactly<System.IO.InvalidDataException>(() =>
            (profile with { Levels = profile.Levels.SetItem(0, profile.Levels[0] with { LowPercent = 0 }) }).Validate());
        var families = profile.Groups.SelectMany(g => g.Hashes.Select(h => (h, g.Name))).ToDictionary(x => x.h, x => x.Name);
        Assert.AreEqual(18, families.Count);
        var seen = new HashSet<string>();
        var facings = new HashSet<int>();
        var offer = new TeamMissionOffer("829N", "Easy", 4364, 3221229836, 386);
        int[] levels = [1, 25, 60, 100, 150, 200, 220];
        var samples = new List<(int Puller, string Difficulty, string Family, int Level, int HP, int AC)>();
        var report = new List<string>();
        for (int seed = 1; seed <= 128; seed++)
        {
            var layout = f.Layouts.GenerateAssigned(offer, QuestDungeonIds.FirstPlayfield + 1, seed, 150)!;
            var markers = layout.SpawnPoints.ToDictionary(p => (p.RoomIndex, p.PointIndex));
            var dungeon = layout.Geometry!;
            var eligible = layout.SpawnPoints.Where(p => !p.Reserved).ToArray();
            var closest = eligible.SelectMany((a, i) => eligible.Skip(i + 1)
                .Select(b => System.Numerics.Vector3.Distance(a.Position, b.Position))).Min();
            Assert.AreEqual(1, layout.Generator.Rooms.Select(r => r.Floor).Distinct().Count());
            Assert.IsTrue(closest > eligible.Max(m => m.Radius) * 2);
            var old = DungeonLayoutGenerator.RollPopulation(layout.SpawnPoints, profile with { FloorTarget = null }, offer, 150, seed);
            report.Add($"DECK,{seed},{dungeon.Placements.Count()},{dungeon.Placements.Count(p => p.Template.InstanceId < 8)}," +
                $"{dungeon.Placements.Count(p => p.Template.InstanceId >= 15)},{dungeon.Doors.Count(d => !d.IsExit)}," +
                $"{eligible.Length},{old.Count},{layout.AssignedEnemies.Count},{(int)(closest * 1000)},{layout.Assignment!.GeneratorHash}");
            foreach (int level in levels)
            foreach (var difficulty in new[] { "Easy", "Medium", "Hard" })
            {
                var roll = offer with { Difficulty = difficulty };
                var enemies = DungeonLayoutGenerator.RollPopulation(layout.SpawnPoints, profile, roll, level, seed);
                Assert.IsTrue(enemies.Count is >= 4 and <= 10);
                CollectionAssert.AreEqual(layout.AssignedEnemies.Select(e => (e.RoomIndex, e.PointIndex)).ToArray(),
                    enemies.Select(e => (e.RoomIndex, e.PointIndex)).ToArray());
                CollectionAssert.AreEqual(enemies.ToArray(),
                    DungeonLayoutGenerator.RollPopulation(layout.SpawnPoints, profile, roll, level, seed).ToArray());
                Assert.AreEqual(enemies.Count, enemies.DistinctBy(e => (e.RoomIndex, e.PointIndex)).Count());
                Assert.AreEqual(layout.SpawnPoints.Where(p => !p.Reserved).Select(p => p.RoomIndex).Distinct().Count(),
                    enemies.Select(e => e.RoomIndex).Distinct().Count());
                foreach (var enemy in enemies)
                {
                    var marker = markers[(enemy.RoomIndex, enemy.PointIndex)];
                    Assert.IsFalse(marker.Reserved);
                    facings.Add(marker.Rotation);
                    Assert.IsTrue(difficulty == "Hard" ? enemy.Level > level :
                        difficulty == "Easy" ? enemy.Level <= level : enemy.Level >= level);
                    Assert.IsTrue(f.GameData.TryResolveMobTemplate(enemy.Hash, enemy.Level, out var mob), enemy.Hash);
                    Assert.AreEqual(enemy.Hash, mob.Hash);
                    Assert.AreEqual(enemy.Level, mob.Stats[54]);
                    Assert.IsTrue(mob.Stats[1] > 0 && mob.Stats[90] >= 0 && mob.Stats[455] == 220);
                    seen.Add(enemy.Hash);
                    samples.Add((level, difficulty, families[enemy.Hash], enemy.Level, mob.Stats[1], mob.Stats[90]));
                }
            }
        }
        Assert.AreEqual(4, facings.Count);
        CollectionAssert.AreEquivalent(families.Keys.ToArray(), seen.ToArray());
        foreach (var group in samples.GroupBy(s => (s.Puller, s.Difficulty)))
            report.Add($"SHIP,{group.Key.Puller},{group.Key.Difficulty},{group.Count()}," +
                string.Join(",", profile.Groups.Select(family => group.Count(s => s.Family == family.Name))) +
                $",{group.Min(s => s.Level)},{group.Max(s => s.Level)},{group.Min(s => s.HP)},{group.Max(s => s.HP)}" +
                $",{group.Min(s => s.AC)},{group.Max(s => s.AC)}");
        // Keep one bounded report with the registered test outputs. The default
        // runner retires its attachment directory after a successful fixture.
        var file = System.IO.Path.Combine(AppContext.BaseDirectory, "ship-population.csv");
        System.IO.File.WriteAllLines(file, report);
        TestContext.AddResultFile(file);
    }

    [TestMethod]
    public void RoomSockets()
    {
        using var f = new QuestDungeonDestinationTests.Fixture();
        var style = DungeonStyleCatalog.Load(f.GameData.RootPath, 386);
        var set = StyleRoomSet.Load(style, DungeonEntranceMap.Load(f.GameData.RootPath, 386));
        Assert.AreEqual(29, set.All.Count);
        Assert.AreEqual(59, set.All.Sum(r => r.Doors.Count));
        Assert.AreEqual(8, set.MainHalls.Count);
        Assert.AreEqual(13, set.Entrances.Single().RoomId);
        Assert.AreEqual(0, set.Entrances.Single().ExitDoor);
        Assert.AreEqual(0, set.All[14].Doors.Count);
        Assert.IsFalse(set.Hubs.Any(r => r.RoomId is >= 8 and <= 14));
        Assert.IsTrue(set.All.All(r => r.FootprintBlocks > 0 && style.SurfacePayloads.ContainsKey(r.RoomId)));
        var offer = new TeamMissionOffer("829N", "Easy", 4364, 3221229836, 386);
        bool testedDepression = false;
        int reserved = 0, ordinary = 0;
        var hashes = new HashSet<string>();
        var facings = new HashSet<int>();
        for (int seed = 1; seed <= 128; seed++)
        {
            var field = QuestDungeonIds.FirstPlayfield + 1;
            var layout = f.Layouts.GenerateAssigned(offer, field, seed, 150);
            Assert.IsNotNull(layout, $"seed {seed}");
            var dungeon = layout.Geometry!;
            Assert.IsTrue(dungeon.Collision.HasCollision);
            Assert.AreEqual(1, dungeon.Doors.Count(d => d.IsExit));
            Assert.IsTrue(dungeon.Doors.Where(d => !d.IsExit).All(d => d.Room > d.LinkedRoom));
            Assert.IsTrue(DungeonObjectivePlacement.RoomDistances(dungeon, layout).All(x => x >= 0));
            Assert.IsTrue(dungeon.Placements.Any(p => p.Template.InstanceId >= 15));
            Assert.AreEqual(149, layout.Districts!.Districts!.Sum(d => d.SpawnPoints?.Length ?? 0));
            Assert.IsTrue(layout.SpawnPoints.Count > 0);
            foreach (var point in layout.SpawnPoints)
            {
                var room = dungeon.Placements[point.RoomIndex];
                Assert.AreEqual(room.Template.InstanceId, point.Template);
                var pos = layout.Districts.Districts.Single(d => d.DistrictIndex == point.District).SpawnPoints![point.PointIndex].Position!;
                Assert.AreEqual(room.TransformTemplatePoint(new(pos[0], pos[1], pos[2])), point.Position);
            }
            using var sim = PlayfieldWorldSimulation.Create(field,
                new PlayfieldGeometryData { Collision = dungeon.Collision }, null, DestinationsCatalog.Instance, f.GameData, new StubLogger());
            Assert.IsTrue(layout.AssignedEnemies.Count > 0);
            Assert.IsEmpty(layout.FloorTransitions);
            CollectionAssert.AreEqual(layout.AssignedEnemies.ToArray(),
                f.Layouts.GenerateAssigned(offer, field, seed, 150)!.AssignedEnemies.ToArray());
            var test = layout.SpawnPoints.First(p => !p.Reserved);
            var rule = new AssignedEnemyRule(offer.Quest, offer.Difficulty, 150, test.Template, test.PointIndex, "CAEX", 150);
            Assert.IsEmpty(DungeonLayoutGenerator.ResolveEnemies(layout.SpawnPoints, [rule], offer, 149));
            Assert.IsEmpty(DungeonLayoutGenerator.ResolveEnemies(layout.SpawnPoints, [rule], offer with { Difficulty = "Hard" }, 150));
            Assert.IsTrue(DungeonLayoutGenerator.ResolveEnemies(layout.SpawnPoints, [rule], offer, 150).Count > 0);
            Assert.ThrowsExactly<System.IO.InvalidDataException>(() =>
                DungeonLayoutGenerator.ResolveEnemies([test with { Reserved = true }], [rule], offer, 150));
            foreach (var marker in layout.SpawnPoints)
            {
                var raw = marker.Position;
                var at = new Point(raw.X, raw.Y, raw.Z);
                var floor = sim.TrySnapToFloor(at, out var ground);
                var radius = f.GameData.PlayerCollisionSphere!.Radius;
                var clear = floor && !sim.TrySphereCast(new Point(ground.x, ground.y + radius * 2, ground.z),
                    new Point(ground.x, ground.y + radius * 4, ground.z), radius, out _, out _);
                var nearest = dungeon.Doors.Min(door => System.Numerics.Vector3.Distance(door.Position, raw));
                Assert.IsTrue(floor && clear && nearest > marker.Radius);
                Assert.AreEqual(1f, marker.Radius);
                Assert.AreEqual(dungeon.Placements[marker.RoomIndex].Facing, marker.Rotation);
                if (marker.Reserved) reserved++;
                else ordinary++;
            }
            foreach (var socket in dungeon.Doors.Where(d => !d.IsExit))
            {
                var pos = socket.Position;
                var x = socket.YawDegrees % 180 == 0 ? 0 : 1;
                var z = 1 - x;
                Point At(double step, double lift = 0) => new(pos.X + x * step, pos.Y + lift, pos.Z + z * step);
                var probes = new[] { -1.0, -0.25, -0.05, 0, 0.05, 0.25, 1.0 };
                int owner = dungeon.Placements[socket.Room].Template.InstanceId;
                var label = $"seed {seed}, room {owner}, doorway {pos}";
                if (owner == 17)
                {
                    testedDepression = true;
                    Assert.AreEqual(8f, pos.Y, 0.001f, label);
                }
                foreach (double distance in probes)
                {
                    Assert.IsTrue(sim.TrySnapToFloor(At(distance), out var ground), label);
                    Assert.IsTrue(Math.Abs(ground.y - pos.Y) <= f.GameData.PlayerCollisionSphere!.Radius, label);
                }
                Assert.IsFalse(sim.TrySphereCast(At(-1, 1), At(1, 1), f.GameData.PlayerCollisionSphere!.Radius,
                    out _, out _), label);
            }
            hashes.Add(layout.Assignment!.GeneratorHash);
            foreach (var room in layout.Generator.Rooms)
                facings.Add(room.Facing);
            CollectionAssert.AreEqual(layout.GeneratorPayload, f.Layouts.GenerateAssigned(offer, field, seed, 150)!.GeneratorPayload);
        }
        TestContext.WriteLine($"MARKERS,{ordinary},{reserved}");
        Assert.IsTrue(testedDepression);
        Assert.IsTrue(hashes.Count > 1);
        Assert.AreEqual(4, facings.Count);
        Assert.IsNull(f.Layouts.GenerateAssigned(offer with { Style = 382 }, QuestDungeonIds.FirstPlayfield + 1, 1));
    }
}
