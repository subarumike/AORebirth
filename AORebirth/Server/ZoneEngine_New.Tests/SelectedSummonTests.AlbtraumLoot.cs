namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using AORebirth.Enums;
using AORebirth.World.Contracts;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;

public sealed partial class SelectedSummonTests
{
    const int LootSeed = 170250;
    const int LootSampleSize = 250_000;
    static readonly int[] XanCrystals = [267799, 267800, 267880, 267892, 267904];
    static readonly int[] MinibossDeviceItems = [267735, 267748, 267709, 267725];

    [TestMethod]
    [DataRow("VOHR", 260)]
    [DataRow("VNSI", 260)]
    [DataRow("ABME", 280)]
    [DataRow("ABWD", 285)]
    [DataRow("ABOH", 290)]
    public void AlbtraumLootDistributionsUseTheProductionGenerator(string hash, int level)
    {
        using var world = new World();
        var data = RequirementMaskTests.Data;
        var field = world.CreateField(4337);
        NpcCharacter npc = PlaceLootActor(world, field, hash, level);
        var items = field.GetRequiredService<IItemBuilder>();
        var minter = new HashItemMinter(data, RequirementMaskTests.Catalog, items);
        var equipment = npc.Equipment.Content.Values.ToArray();
        var prior = data.LoadedHashItems;
        var rolls = new Random(LootSeed);
        var drops = new List<LootableDynel.RolledLoot>(Corpse.LootCapacity);
        var countByItem = new SortedDictionary<(int, int, int), (int Kills, int Copies, int MaxPerKill)>();
        var copiesOnKill = new Dictionary<(int, int, int), int>();
        var corpseSizes = new int[Corpse.LootCapacity + 1];
        int crystalKills = 0, maximumCrystals = 0;
        try
        {
            data.InstallHashItems(HashItemCatalog.Parse(File.ReadAllText(data.HashItemsPath), new Random(LootSeed + 1)));
            Assert.IsTrue(npc.CarriedLoot is not { Count: > 0 }, "Only table and equipment loot were found for these actors.");
            for (int i = 0; i < LootSampleSize; i++)
            {
                drops.Clear();
                copiesOnKill.Clear();
                LootableDynel.RollLoot(npc.MobTemplate!.ItemTable, npc.CarriedLoot, equipment, npc.SharesEquipmentLootQuality,
                    level, minter, Corpse.LootCapacity, 25, drops, rolls);

                corpseSizes[drops.Count]++;
                int crystals = 0;
                foreach (var drop in drops)
                {
                    var item = (drop.LowId, drop.HighId, drop.Quality);
                    copiesOnKill[item] = copiesOnKill.GetValueOrDefault(item) + 1;
                    if (Array.IndexOf(XanCrystals, item.LowId) >= 0)
                        crystals++;
                }
                if (crystals > 0)
                    crystalKills++;
                maximumCrystals = Math.Max(maximumCrystals, crystals);

                foreach (var (item, copies) in copiesOnKill)
                {
                    var old = countByItem.GetValueOrDefault(item);
                    countByItem[item] = (old.Kills + 1, old.Copies + copies, Math.Max(old.MaxPerKill, copies));
                }
            }
        }
        finally
        {
            data.InstallHashItems(prior);
        }

        Console.WriteLine($"ALBTRAUM_ROLL {hash}/{level} kills={LootSampleSize} crystals={crystalKills} "
            + $"maxCrystals={maximumCrystals} sizes={string.Join(",", corpseSizes)}");
        foreach (var (item, result) in countByItem)
            Console.WriteLine($"ALBTRAUM_ITEM {hash} id={item.Item1}/{item.Item2}/{item.Item3} "
                + $"kills={result.Kills} copies={result.Copies} max={result.MaxPerKill}");

        switch (hash)
        {
            case "VNSI":
                Assert.AreEqual(1, maximumCrystals);
                CheckRate(crystalKills, 0.01, "combined crystals");
                foreach (int id in XanCrystals)
                    Check(id, 0.002);
                break;
            case "VOHR":
                Check(267746, 0.01);
                break;
            case "ABME":
                Component(260525);
                Check(267800, 0.08);
                Check(267904, 0.09);
                Check(267701, 0.04);
                Check(267713, 0.04);
                Check(267737, 0.02);
                CheckDevices(0.02);
                break;
            case "ABWD":
                Component(260526);
                Check(267799, 0.09);
                Check(267880, 0.08);
                Check(267704, 0.04);
                Check(267710, 0.04);
                Check(267794, 0.002);
                CheckDevices(0.002);
                break;
            case "ABOH":
                Component(260527);
                Check(267892, 0.11);
                Check(267880, 0.08);
                Check(267728, 0.04);
                Check(267794, 0.002);
                CheckDevices(0.002);
                break;
        }

        void Check(int id, double rate)
        {
            var row = countByItem.GetValueOrDefault((id, id, 250));
            CheckRate(row.Kills, rate, $"{hash}/{id}");
            Assert.AreEqual((row.Kills, 1), (row.Copies, row.MaxPerKill), $"duplicate {hash}/{id}");
        }

        void Component(int id)
        {
            Assert.AreEqual((LootSampleSize, 4 * LootSampleSize, 4), countByItem.GetValueOrDefault((id, id, 1)));
            Assert.AreEqual(0, corpseSizes[0]);
        }

        void CheckDevices(double rate)
        {
            foreach (int id in MinibossDeviceItems)
                Check(id, rate);
        }
    }

    static void CheckRate(int hits, double expected, string label)
    {
        double rate = (double)hits / LootSampleSize;
        double tolerance = 6 * Math.Sqrt(expected * (1 - expected) / LootSampleSize);
        Assert.IsTrue(Math.Abs(rate - expected) <= tolerance, $"{label}: {rate:P3}, expected {expected:P3}.");
    }

    [TestMethod]
    public void AlbtraumRewardsReachPublishedCorpsesAndTheWinnersInventory()
    {
        using var world = new World();
        Playfield field = world.CreateField(RaidPlayfieldIds.Create(4337, 0));
        var (winner, _) = world.EnterTeam(field, 500);
        (string Hash, int Level, int Choices, int Ticket, int Item)[] cases =
        [
            ("VOHR", 260, 24, 10, 267746),
            ("ABME", 280, 2, 0, 267701),
            ("ABME", 280, 2, 1, 267713),
            ("ABME", 280, 2, 0, 267737),
            ("ABME", 280, 2, 0, 267800),
            ("ABME", 280, 2, 0, 267904),
            ("ABWD", 285, 2, 0, 267704),
            ("ABWD", 285, 2, 1, 267710),
            ("ABWD", 285, 5, 1, 267794),
            ("ABWD", 285, 5, 0, 267799),
            ("ABWD", 285, 5, 0, 267880),
            ("ABOH", 290, 5, 0, 267728),
            ("ABOH", 290, 5, 1, 267794),
            ("ABOH", 290, 5, 0, 267880),
            ("ABOH", 290, 5, 0, 267892)
        ];
        foreach (var (hash, level, choices, ticket, itemId) in cases)
        {
            var corpse = KillForLoot(world, field, winner, hash, level, new LootCategoryTicket(choices, ticket));
            Identity slot = world.Loot(field, winner, corpse, itemId);
            Assert.IsTrue(winner.Inventory.TryGetUseItem(slot, out Item item));
            Assert.AreEqual((itemId, itemId, 250, 1, ItemSource.Loot),
                (item.LowId, item.HighId, item.Quality, item.StackCount, item.Source));
            Console.WriteLine($"ALBTRAUM_CORPSE {hash}/{level} published and transferred {itemId}/250 to {winner.Identity.Instance}.");
        }
    }

    [TestMethod]
    public void AllFourMinibossDevicesReachCorpsesAndTheWinnersInventory()
    {
        using var world = new World();
        Playfield field = world.CreateField(RaidPlayfieldIds.Create(4337, 0));
        var (winner, _) = world.EnterTeam(field, 550);
        (string Hash, int Level, int Component, int Choices, int[] Tickets)[] sources =
        [
            ("ABME", 280, 260525, 4, [0, 1, 2, 3]),
            ("ABWD", 285, 260526, 5, [0, 2, 3, 4]),
            ("ABOH", 290, 260527, 5, [0, 2, 3, 4])
        ];
        foreach (var (hash, level, component, choices, tickets) in sources)
        {
            foreach (var (id, ticket) in MinibossDeviceItems.Zip(tickets))
            {
                Corpse corpse = KillForLoot(world, field, winner, hash, level, new LootCategoryTicket(choices, ticket));
                Assert.HasCount(4, corpse.Loot.EnumerateSlots().Where(entry => entry.Value.LowId == component));
                Assert.HasCount(1, corpse.Loot.EnumerateSlots().Where(entry => MinibossDeviceItems.Contains(entry.Value.LowId)));
                Identity slot = world.Loot(field, winner, corpse, id);
                Assert.IsTrue(winner.Inventory.TryGetUseItem(slot, out Item reward));
                Assert.AreEqual((id, id, 250, 1, ItemSource.Loot),
                    (reward.LowId, reward.HighId, reward.Quality, reward.StackCount, reward.Source));
                Console.WriteLine($"ALBTRAUM015_CORPSE {hash}/{level} id={id} ql=250 component={component} quantity=4");
            }
        }
    }

    [TestMethod]
    public void AllFiveCrystalsLootedFromVengefulSpiritActivateTheMatchingPocketBoss()
    {
        using var world = new World();
        Playfield field = world.CreateField(RaidPlayfieldIds.Create(4337, 0));
        var (winner, partner) = world.EnterTeam(field, 600);
        (int Crystal, string Boss)[] cases =
        [
            (267904, "GRMS"), (267799, "SSME"), (267800, "DILO"), (267880, "SEPI"), (267892, "SNTE")
        ];
        for (int ticket = 0; ticket < cases.Length; ticket++)
        {
            var (crystalId, hash) = cases[ticket];
            Corpse corpse = KillForLoot(world, field, winner, "VNSI", 260, new LootCategoryTicket(cases.Length, ticket));
            Assert.HasCount(1, corpse.Loot.EnumerateSlots().Where(entry => Array.IndexOf(XanCrystals, entry.Value.LowId) >= 0));
            Identity slot = world.Loot(field, winner, corpse, crystalId);
            Assert.IsTrue(winner.Inventory.TryGetUseItem(slot, out Item crystal));
            Assert.AreEqual((250, ItemSource.Loot), (crystal.Quality, crystal.Source));
            StayAtAltar(world, field, winner, out StaticDynel altar);
            StayAtAltar(world, field, partner, out _);
            world.Fixture.Packets((ZoneSession)partner.Session!);
            world.Use(field, winner, slot, altar.Identity);
            NpcCharacter boss = Npcs(field, hash).Single();
            Assert.AreEqual(300, boss.Stats.GetOrZero(CharacterStat.Level));
            Assert.AreEqual(1, SpawnPackets(world, partner, boss.Identity));
            Assert.IsFalse(winner.Inventory.TryGetUseItem(slot, out _));
            Assert.AreEqual(IdentityType.None, world.Inventory.Items[crystal.InstanceId].Type);
            Assert.IsFalse(Locked(winner), hash);
            Console.WriteLine($"ALBTRAUM_ACTIVATION VNSI corpse supplied {crystalId}/250, which summoned {hash} without a skill lock.");
        }
    }

    static Corpse KillForLoot(World world, Playfield field, Player winner, string hash, int level, Random categoryRoll)
    {
        NpcCharacter npc = PlaceLootActor(world, field, hash, level);
        var data = RequirementMaskTests.Data;
        var previous = data.LoadedHashItems;
        Corpse? corpse = null;
        try
        {
            data.InstallHashItems(HashItemCatalog.Parse(File.ReadAllText(data.HashItemsPath), categoryRoll));
            world.Fixture.Owner(field, () =>
            {
                winner.Position = npc.Position;
                var locality = field.GetRequiredService<PlayfieldLocality>();
                locality.ActivatePlayerVisibility(winner);
                locality.Tick(1);
                Assert.IsTrue(CombatRules.CanAttack(winner, npc));
                Assert.IsTrue(npc.ApplyDamage(winner, npc.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
                Assert.IsTrue(npc.IsDead);
                Assert.IsTrue(npc.PlayersEarnedSpoils());
                var spawns = field.GetRequiredService<SpawnService>();
                corpse = spawns.SpawnCorpse(npc, new MinimumLootRoll());
                spawns.DespawnNpc(npc);
                Assert.IsTrue(locality.IsVisibleTo(corpse, winner));
            });
        }
        finally
        {
            data.InstallHashItems(previous);
        }
        Assert.IsNotNull(corpse);
        Assert.AreEqual(winner.Identity, corpse.LootWinner);
        Assert.AreEqual(npc.Identity, corpse.Owner);
        return corpse;
    }

    sealed class LootCategoryTicket(int choices, int ticket) : Random
    {
        public override int Next(int maxValue) => maxValue == choices ? ticket : 0;
    }

    sealed class MinimumLootRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }

    static NpcCharacter PlaceLootActor(World world, Playfield field, string hash, int level)
    {
        Assert.IsTrue(world.Data.TryResolveMobTemplate(hash, level, out var template), hash);
        NpcCharacter? actor = null;
        world.Fixture.Owner(field, () => actor = field.GetRequiredService<SpawnService>()
            .SpawnMob(template, new(405, 31, 589), level: level, spawnHash: hash, attachDefaultBrain: false));
        Assert.IsNotNull(actor);
        Assert.AreEqual(level, actor.Stats.GetOrZero(CharacterStat.Level));
        return actor;
    }
}
