namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AORebirth.World.Contracts;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Playfield;

public sealed partial class DeathTriggeredEncounterTests
{
    // XABO is a template test only. The encounter that creates this actor is a separate dependency.
    static NpcCharacter SpawnLootSource(Encounter world, string hash)
    {
        if (hash != "XABO")
            return world.Spawn(hash);
        Assert.IsTrue(Data.TryResolveMobTemplate(hash, 300, out var template));
        return world.Spawns.SpawnMob(template, world.World.First.Position, level: 300,
            spawnHash: hash, attachDefaultBrain: false);
    }

    static Encounter LootWorld(int resource)
        => new(resource, resource == 6015 ? null : RaidPlayfieldIds.Create(resource, 1));

    [TestMethod]
    [DataRow(6015, "XABO")]
    [DataRow(6061, "GHCM")]
    [DataRow(6017, "TCKA")]
    public void NerkoBossLootDistributionUsesIndependentSourceDraws(int resource, string hash)
    {
        using var world = LootWorld(resource);
        var npc = SpawnLootSource(world, hash);
        Assert.AreEqual(hash, npc.MobTemplate!.Hash);
        var table = npc.MobTemplate.ItemTable;
        // Source percentages and opportunity counts are independent of the observed inventories.
        var expected = hash switch
        {
            "XABO" => "HHUG:100x2 TGOR:100x2 Q7PX:100x2 SWEI:100x3 T2LE:30x3 4068:100x4",
            "GHCM" => "ARDIRV:100x1 JVYX:25x1 GCRQ:100x1 M51W:100x2 92V8:50x1 2R9L:100x3",
            "TCKA" => "ARDIRV:100x1 L6RL:50x1 H78O:100x2 RG6D:25x1 BJV3:100x1 2R9L:100x3",
            _ => throw new ArgumentException(nameof(hash))
        };
        Assert.AreEqual(expected, string.Join(" ", table.Select(t => $"{t.Hash}:{t.Chance}x{t.Repeats}")));
        Assert.IsTrue(table.All(t => t.ChanceOutOf == 100 && t.LevelMod == 25));
        var items = new ItemBuilder(Templates, new StubInstanceIdAllocator(), new StubLogger());
        var minter = new HashItemMinter(Data, Templates, items);
        var groups = new Dictionary<int, string>();
        foreach (var row in table)
        {
            if (!minter.TryGetChildHashes(row.Hash, out var children))
                continue;
            foreach (string key in children)
                if (Data.TryGetHashInstance(key, out var leaf))
                    foreach (int id in leaf.TemplateIds)
                        groups.Add(id, row.Hash);
        }

        const int samples = 12000;
        int seed = 6015000 + resource;
        var random = new Random(seed);
        var rolls = new List<LootableDynel.RolledLoot>(Corpse.LootCapacity);
        var equipment = npc.Equipment.Content.Values.ToArray();
        var tuples = new Dictionary<(int Low, int High, int Ql), int>();
        var sizes = new Dictionary<int, int>();
        var counts = new Dictionary<string, int>();
        var distinct = new HashSet<LootableDynel.RolledLoot>();
        int duplicateInventories = 0;
        Assert.IsTrue(npc.CarriedLoot is not { Count: > 0 });
        for (int trial = 0; trial < samples; trial++)
        {
            rolls.Clear();
            distinct.Clear();
            LootableDynel.RollLoot(table, npc.CarriedLoot, equipment, npc.SharesEquipmentLootQuality, 300,
                minter, Corpse.LootCapacity, 25, rolls, random);
            sizes[rolls.Count] = sizes.GetValueOrDefault(rolls.Count) + 1;
            foreach (var drop in rolls)
            {
                var key = (drop.LowId, drop.HighId, drop.Quality);
                tuples[key] = tuples.GetValueOrDefault(key) + 1;
                string group = groups[drop.LowId];
                Assert.AreEqual(group, groups[drop.HighId]);
                counts[group] = counts.GetValueOrDefault(group) + 1;
                distinct.Add(drop);
            }
            if (distinct.Count != rolls.Count)
                duplicateInventories++;
        }

        foreach (var tuple in tuples.Keys)
        {
            Assert.IsTrue(Templates.Require(tuple.Low).Quality <= tuple.Ql
                && Templates.Require(tuple.High).Quality >= tuple.Ql);
            Assert.AreEqual(1, items.CreateTemplate(tuple.Low, tuple.High, tuple.Ql).MintStackCount);
        }

        int cash = npc.Stats.GetOrZero(CharacterStat.Cash);
        world.Kill(npc, completeCorpse: false);
        Corpse corpse = world.Spawns.SpawnCorpse(npc, new Random(seed));
        var message = (CorpseFullUpdateMessage)corpse.BuildSpawnMessage();
        int published = (int)message.Stats.Single(s => s.Value1 == CharacterStat.Cash).Value2;
        Assert.AreEqual(cash, published);
        if (Environment.GetEnvironmentVariable("AO_REBIRTH_TEST_ARTIFACTS") is { Length: > 0 } directory)
            File.WriteAllText(Path.Combine(directory, $"boss-loot-{hash}.json"), JsonSerializer.Serialize(new
            {
                hash, seed, samples, sizes, duplicateInventories, counts, cash, published,
                tuples = tuples.Select(t => new[] { t.Key.Low, t.Key.High, t.Key.Ql, t.Value })
            }));

        Assert.AreEqual(11605, published);
        foreach (var row in table)
        {
            int trials = samples * row.Repeats;
            double probability = (double)row.Chance / row.ChanceOutOf;
            // Preserve the original denominators when a named outcome cannot be minted.
            if (row.Hash == "ARDIRV")
                probability *= 5d / 7;
            else if (row.Hash == "4068")
                probability *= 7d / 8;
            int actual = counts[row.Hash];
            double sigma = Math.Sqrt(trials * probability * (1 - probability));
            Assert.IsTrue(Math.Abs(actual - trials * probability) <= 6 * sigma, row.Hash);
            Assert.IsTrue(minter.TryGetChildHashes(row.Hash, out var children));
            var supported = children.Where(child => Data.TryGetHashInstance(child, out _)).ToArray();
            double mean = (double)actual / supported.Length;
            foreach (var key in supported)
            {
                Assert.IsTrue(Data.TryGetHashInstance(key, out var leaf));
                int selected = tuples.Where(t => leaf.TemplateIds.Contains(t.Key.Low)).Sum(t => t.Value);
                Assert.IsTrue(selected > 0 && Math.Abs(selected - mean) < 6 * Math.Sqrt(mean), key);
            }
        }
        // Replacement is legal, but running a second copy of the draw program would produce
        // more duplicates and breach the native opportunity limits.
        double rate = (double)duplicateInventories / samples;
        Assert.IsTrue(hash == "XABO" ? rate is > .5 and < .95 : rate is > .05 and < .25);
        Assert.IsTrue(sizes.Keys.All(n => n > 0 && n <= table.Sum(row => row.Repeats)));
    }

    // Exercise the production roll and materialization, including optional draws and duplicate
    // copies. The bound is per group: a surplus ticket in one pool cannot satisfy another pool.
    [TestMethod]
    [DataRow(6015, "XABO", 20, 13)]
    [DataRow(6061, "GHCM", 12, 9)]
    [DataRow(6017, "TCKA", 12, 9)]
    public void NerkoBossLootJointDrawBoundAndPublishedCopies(int resource, string hash, int observed, int bound)
    {
        using var world = LootWorld(resource);
        var npc = SpawnLootSource(world, hash);
        var table = npc.MobTemplate!.ItemTable;
        Assert.IsTrue(table.Sum(t => t.Repeats) < observed);
        (string Group, int Copies)[] demands = hash switch
        {
            "XABO" => [("HHUG", 4), ("TGOR", 3), ("Q7PX", 4), ("SWEI", 3), ("4068", 6)],
            "GHCM" => [("ARDIRV", 1), ("JVYX", 2), ("GCRQ", 2), ("M51W", 2), ("92V8", 2), ("2R9L", 3)],
            "TCKA" => [("ARDIRV", 1), ("L6RL", 2), ("H78O", 2), ("RG6D", 2), ("BJV3", 2), ("2R9L", 3)],
            _ => throw new ArgumentException(nameof(hash))
        };
        Assert.AreEqual(observed, demands.Sum(d => d.Copies));
        Assert.AreEqual(bound, demands.Sum(d => Math.Min(d.Copies, table.Single(t => t.Hash == d.Group).Repeats)));
        CollectionAssert.AreEqual(demands.Select(d => d.Group).ToArray(),
            table.Where(t => t.Hash != "T2LE").Select(t => t.Hash).ToArray());

        // Script only the random draws. Both the table and its eligible children come from the
        // production loaders. Every supplied draw must be consumed and in range.
        LootTickets tickets = hash switch
        {
            "XABO" => new([11, 0, 2, 1, 0, 0, 1, 1, 4, 99, 99, 99, 2, 1, 0, 2]),
            "GHCM" => new([1, 0, 2, 2, 7, 8, 0, 2, 26, 4, 24]),
            "TCKA" => new([1, 0, 5, 6, 2, 0, 0, 7, 24, 4, 0], [300, 300, 300, 300, 300, 300, 231, 300, 294]),
            _ => throw new ArgumentException(nameof(hash))
        };
        world.Kill(npc, completeCorpse: false);
        var corpse = world.Spawns.SpawnCorpse(npc, tickets);
        tickets.AssertComplete();
        var slots = corpse.Loot.EnumerateSlots().OrderBy(s => s.Key).Select(s => s.Value).ToArray();
        Assert.HasCount(bound, slots);
        Assert.AreEqual(bound, slots.Select(s => s.Identity).Distinct().Count());
        Assert.IsTrue(slots.All(s => s.StackCount == 1));
        int[] expected = hash switch
        {
            "XABO" => [281220, 281209, 279016, 279042, 278900, 278900, 279088, 279088, 279100,
                281098, 281095, 280786, 281098],
            "GHCM" => [280786, 279173, 279082, 279026, 279032, 279010, 277928, 277902, 277182],
            "TCKA" => [280786, 279053, 278892, 279012, 279083, 279078, 277179, 277902, 277830],
            _ => throw new ArgumentException(nameof(hash))
        };
        CollectionAssert.AreEqual(expected, slots.Select(s => s.LowId).ToArray());
        for (int i = 0; i < slots.Length; i++)
        {
            var drop = slots[i];
            var target = drop.LowId switch
            {
                277179 => (277182, 231),
                277830 => (277831, 294),
                _ => (drop.LowId, Templates.Require(drop.LowId).Quality)
            };
            Assert.AreEqual(target, (drop.HighId, drop.Quality));
        }
    }

    sealed class LootTickets(int[] tickets, int[]? qualities = null) : Random
    {
        int index, quality;
        public override int Next(int maxValue)
        {
            int ticket = tickets[index++];
            Assert.IsTrue(ticket >= 0 && ticket < maxValue, $"Ticket {ticket} exceeds {maxValue} at {index}.");
            return ticket;
        }
        public override int Next(int minValue, int maxValue)
        {
            int value = qualities == null ? 300 : qualities[quality++];
            Assert.IsTrue(minValue <= value && value < maxValue);
            return value;
        }
        public void AssertComplete()
        {
            Assert.AreEqual(tickets.Length, index);
            Assert.AreEqual(qualities?.Length ?? 0, quality);
        }
    }

    [TestMethod]
    public void NerkoBossLootEndpointIsScopedToTheOptedInCorpseRow()
    {
        var minter = new HashItemMinter(Data, Templates,
            new ItemBuilder(Templates, new StubInstanceIdAllocator(), new StubLogger()));
        Assert.IsTrue(Data.TryResolveMobTemplate("GHCM", 300, out var template));
        var row = template.ItemTable.Single(t => t.Hash == "2R9L");
        var drops = new List<(int Low, int High, int Quality)>();
        LootableDynel.RollItemTable([row], 300, minter, 3, 25, drops,
            new LootTickets([4, 4, 4], [299, 300, 375]));
        CollectionAssert.AreEqual(new[] { (277901, 277902, 299), (277902, 277902, 300), (277902, 277902, 300) }, drops);
        drops.Clear();
        minter.RollSpawnIds("MTAO", 300, drops);
        Assert.AreEqual((277901, 277902, 300), drops.Single());
        Assert.IsTrue(Data.TryResolveMobTemplate("AAXA", 300, out var awakened));
        Assert.HasCount(0, awakened.ItemTable);
        Assert.IsTrue(Data.TryResolveMobTemplate("AWXA", 300, out var other));
        Assert.HasCount(0, other.ItemTable);
    }

    [TestMethod]
    public void NerkoBossLootIncompletePoolPreservesEveryTicket()
    {
        var minter = new HashItemMinter(Data, Templates,
            new ItemBuilder(Templates, new StubInstanceIdAllocator(), new StubLogger()));
        Assert.IsTrue(Data.TryResolveMobTemplate("TCKA", 300, out var template));
        var row = template.ItemTable.Single(t => t.Hash == "ARDIRV");
        Assert.AreEqual((1, 100, 100), (row.Repeats, row.Chance, row.ChanceOutOf));
        int[] ids = [277436, 280786, 279439, 279440, 281157, 0, 0];
        for (int i = 0; i < ids.Length; i++)
        {
            var picks = new LootTickets([i]);
            var result = new List<(int Low, int High, int Quality)>();
            LootableDynel.RollItemTable([row], 300, minter, 1, 25, result, picks);
            picks.AssertComplete();
            if (ids[i] == 0)
                Assert.HasCount(0, result);
            else
                Assert.AreEqual((ids[i], ids[i], Templates.Require(ids[i]).Quality), result.Single());
        }
        Assert.IsTrue(Data.TryResolveMobTemplate("XABO", 300, out var xan));
        var withheld = new LootTickets([7, 7, 7, 7]);
        var missing = new List<(int Low, int High, int Quality)>();
        LootableDynel.RollItemTable([xan.ItemTable.Single(t => t.Hash == "4068")], 300, minter, 4, 25, missing, withheld);
        withheld.AssertComplete();
        Assert.HasCount(0, missing);

        Assert.ThrowsExactly<FormatException>(() => ZoneEngine_New.Core.GameData.HashItemCatalog.Parse(
            """{"POOL":{"Children":["MISSING"],"UnresolvedChildren":["Unknown"]}}"""));
    }
}
