namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;

[TestClass]
public sealed class ChristmasLootTests
{
    static readonly int[] Parts = [296603, 296604, 296605, 296606, 296607, 296608, 296609, 296610,
        284972, 284636, 284720, 284721, 284722, 284739, 284742, 284776, 284780];

    internal sealed class Draw(int chance, long ticket) : Random
    {
        public override int Next(int maxValue) => Math.Min(chance, maxValue - 1);
        public override int Next(int minValue, int maxValue) => minValue;
        public override long NextInt64(long maxValue) => ticket % maxValue;
    }

    [TestMethod]
    public void TunableWeightedDropsRejectInvalidProbabilitiesAndMissingReferences()
    {
        const string npc = """
            {"TEST":{"Templates":[{"Level":1,"Name":"Test","Stats":{"54":1,"1":100},
              "LootTable":[{"Hash":"POOL","WeightedPool":true,"Chance":2,"ChanceOutOf":3,"Repeats":1}]}]}}
            """;
        const string pools = """
            {"ONE":{"Templates":[1]},"POOL":{"Children":["ONE"],
             "EquipmentLoot":{"ONE":{"Weight":1,"MinCenter":1,"MaxCenter":1}}}}
            """;
        var catalog = NpcTemplateCatalog.Parse(npc);
        var items = new StubCatalog().Add(1, 1);
        catalog.ValidateWeightedLootReferences(HashItemCatalog.Parse(pools), items);
        Assert.ThrowsExactly<InvalidDataException>(() => catalog.ValidateWeightedLootReferences(HashItemCatalog.Parse("{}"), items));
        Assert.ThrowsExactly<InvalidDataException>(() => catalog.ValidateWeightedLootReferences(HashItemCatalog.Parse(pools), new StubCatalog()));
        Assert.ThrowsExactly<System.Text.Json.JsonException>(() => NpcTemplateCatalog.Parse(
            npc.Replace("\"Chance\":2", "\"Chance\":4", StringComparison.Ordinal)));
        var data = RequirementMaskTests.Data;
        data.LoadedNpcTemplates.ValidateWeightedLootReferences(data.LoadedHashItems, QuestDungeonDestinationTests.RuntimeItems.Value);
    }

    [TestMethod]
    public void BothWinterVariantsRespectChanceBoundariesAndEveryWeightedTicketAtAllWildLevels()
    {
        var data = RequirementMaskTests.Data;
        var templates = QuestDungeonDestinationTests.RuntimeItems.Value;
        var minter = new HashItemMinter(data, templates,
            new ItemBuilder(templates, new StubInstanceIdAllocator(), new StubLogger()));
        var drops = new List<LootableDynel.RolledLoot>();
        foreach (string key in new[] { "XMSANT", "XMSICE" })
        foreach (int level in Enumerable.Range(1, 15))
        {
            Assert.IsTrue(data.TryResolveMobTemplate(key, level, out var mob));
            Assert.AreEqual(key == "XMSICE" ? 2 : 1, mob.ItemTable.Count);
            foreach (var row in mob.ItemTable)
            {
                Assert.AreEqual((50, 100, 1, 1, true),
                    (row.Chance, row.ChanceOutOf, row.Repeats, row.FixedQuality ?? 0, row.WeightedPool));
                void Roll(int chance, int ticket)
                {
                    drops.Clear();
                    LootableDynel.RollLoot([row], null, null, false, level, minter, Corpse.LootCapacity,
                        25, drops, new Draw(chance, ticket));
                }
                Roll(50, 0);
                Assert.AreEqual(0, drops.Count);
                bool gift = row.Hash == "XMSGIFTS";
                Assert.IsTrue(gift || key == "XMSICE" && row.Hash == "XMSICEPARTS");
                int[] expected = gift ? Enumerable.Range(294532, 8)
                    .SelectMany(id => Enumerable.Repeat(id, id == 294535 ? 1 : 7)).ToArray() : Parts;
                Assert.AreEqual(expected.Length, minter.GetEquipmentLootMembers(row.Hash)!.Sum(x => x.Weight));
                for (int ticket = 0; ticket < expected.Length; ticket++)
                {
                    Roll(49, ticket);
                    var item = drops.Single();
                    Assert.AreEqual((expected[ticket], expected[ticket], 1), (item.LowId, item.HighId, item.Quality));
                }
            }
        }
    }

    [TestMethod]
    [DataRow("XMSANT", 294532, 0)]
    [DataRow("XMSICE", 294535, 21)]
    public void EarnedHuntCorpseKeepsLootRightsAndPublishesTheRolledGift(string key, int gift, int ticket)
    {
        static T Unused<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        var data = RequirementMaskTests.Data;
        var templates = QuestDungeonDestinationTests.RuntimeItems.Value;
        var logger = new StubLogger();
        var items = new ItemBuilder(templates, new StubInstanceIdAllocator(), logger);
        using var world = new TriggerTestWorld(items: items, data: data, templates: templates, playfieldId: 540);
        var field = world.Playfield;
        field.GetRequiredService<WorldSimulationAccess>().Instance = null;
        var spawns = new SpawnService(field.GetRequiredService<IServiceProvider>(), world.Registry, logger, field,
            Unused<PlayfieldManager>(), data, items, field.GetRequiredService<HashItemMinter>(),
            field.GetRequiredService<InventoryFlushService>(), Unused<TradeService>(), Unused<CharacterSnapshotService>());
        var position = data.GetPlayfieldSpawns(540).Spawns.First(p => p.HashText == "2CIE").Position;
        Assert.IsTrue(data.TryResolveMobTemplate(key, 8, out var template));
        var npc = spawns.SpawnMob(template, new(position[0], position[1], position[2]),
            level: 8, spawnHash: "2CIE", attachDefaultBrain: false);
        var player = world.First;
        player.Position = world.Second.Position = npc.Position;
        npc.WorldKillXpCaptured = true;
        Assert.IsTrue(npc.ApplyDamage(player, npc.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
        Assert.IsTrue(npc.PlayersEarnedSpoils());
        var corpse = spawns.SpawnCorpse(npc, new Draw(0, ticket));
        Assert.AreEqual(player.Identity, corpse.LootWinner);
        Assert.IsFalse(corpse.TryUse(world.Second));
        world.FirstSession.Sent.Clear();
        Assert.IsTrue(corpse.TryUse(player));
        var update = world.FirstSession.Sent.OfType<InventoryUpdateMessage>().Single();
        var slot = corpse.Loot.EnumerateSlots().Single(entry => entry.Value.LowId == gift);
        Assert.AreEqual(ItemSource.Loot, slot.Value.Source);
        var received = update.Entries.Single(row => row.Slotnumber == slot.Key);
        Assert.AreEqual((gift, gift, 1), (received.LowId, received.HighId, received.Quality));
        Assert.AreEqual(key == "XMSICE" ? 1 : 0, update.Entries.Count(row => Parts.Contains(row.LowId)));
        corpse.Close();
    }

    [TestMethod]
    public void PresentsResolveOnlyToReviewedCarryableQualityOneFamilies()
    {
        var data = RequirementMaskTests.Data;
        var templates = QuestDungeonDestinationTests.RuntimeItems.Value;
        var minter = new HashItemMinter(data, templates,
            new ItemBuilder(templates, new StubInstanceIdAllocator(), new StubLogger()));
        foreach (var (key, expected) in new Dictionary<string, int[]>
        {
            ["FIUN"] = [294534, 294535, 294536, 294537, 294538, 294539],
            ["M5VI"] = [205840, 274313, 284972, 300793],
            ["ZZFP"] = [259894, 274172, 245609, 294023],
            ["AAAA"] = [156762, 156763, 156764],
            ["CR20"] = [205839, 205840, 205841],
            ["D7EQ"] = [274116, 274118, 274120, 273999, 274002, 274003, 274144, 274261, 274172, 274174, 274175],
            ["M9GQ"] = [274116, 274118, 274120, 273999, 274002, 274003, 274144, 274261, 274172, 274174, 274175, 296559]
        })
        {
            Assert.IsFalse(data.IsSpawnAllItemHash(key));
            var leaves = new List<HashInstance>();
            data.CollectHashLeafInstances(key, leaves);
            int[] results = leaves.Select(x => x.TemplateIds.Single()).Where(id => templates.Require(id).Quality == 1).ToArray();
            CollectionAssert.AreEquivalent(expected, results, key);
            foreach (int id in results)
            {
                var item = templates.Require(id);
                Assert.IsTrue((UseTargetRules.CanOf(item) & CanFlags.Carry) != 0, $"{key} {id}");
            }
            // Force every family through the production tied-QL reservoir sampler.
            for (int i = 0; i < results.Length; i++)
            {
                Assert.IsTrue(minter.TryRollHighestUpTo(key, 1, new SelectFamily(i), out int low, out int high, out int quality));
                Assert.AreEqual((results[i], results[i], 1), (low, high, quality), key);
            }
        }
    }

    sealed class SelectFamily(int index) : Random
    {
        public override long NextInt64(long maxValue) => maxValue == index + 1 ? 0 : maxValue - 1;
    }

    [TestMethod]
    public void WrappedGiftRechecksCapacityCommitsBothDrawsAndCannotReplay()
    {
        var templates = QuestDungeonDestinationTests.RuntimeItems.Value;
        var ids = new StubInstanceIdAllocator();
        var items = new ItemBuilder(templates, ids, new StubLogger());
        var database = new MissionChestObjectiveIntegrationTests.ObjectiveInventory(new AuthoredMissionTestDao());
        using var scene = new QuestDungeonDestinationTests.Fixture(items: items, templates: templates, inventory: database, ids: ids);
        var field = scene.CreateWorld(25);
        var player = scene.Player;
        player.Playfield = field;
        field.GetRequiredService<DynelRegistry>().Register(player);
        var uses = field.GetRequiredService<ItemUseService>();
        var main = player.Inventory.Inventory;
        var slot = new Identity { Type = IdentityType.Inventory, Instance = 64 };
        var wrapper = items.CreateWithNewInstance(301742, 301742, 1, ItemSource.Other);
        Assert.IsTrue(wrapper.TryReadInventoryDraws(2, out string key, out int quality));
        Assert.AreEqual(("FIUN", 1), (key, quality));
        foreach (int unrelated in new[] { 286463, 286464, 286465, 295728 })
        {
            var package = items.CreateWithNewInstance(unrelated, unrelated, templates.Require(unrelated).Quality, ItemSource.Other);
            Assert.IsFalse(package.TryReadInventoryDraws(package.SpellList[EventType.OnUse].Count, out _, out _));
        }
        wrapper.IsPersisted = true;
        Assert.IsTrue(main.Add(64, wrapper));
        Assert.IsTrue(wrapper.CanBeginUse(player, activeSlot: slot));
        var filler = new List<int>();
        while (main.Capacity - main.Content.Count > 1)
        {
            int at = main.FindFreeSlot();
            Assert.IsTrue(main.Add(at, TestWorld.CreateItem()));
            filler.Add(at);
        }
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBegin(player, slot, wrapper));
        Assert.IsFalse(wrapper.ExecuteUse(player, slot, database, items));
        Assert.AreEqual(0, scene.Persistence.MutationCalls);
        Assert.AreSame(wrapper, main.Content[64]);
        Assert.AreEqual(0, player.Inventory.Overflow.Content.Count);
        foreach (int at in filler) main.Remove(at);

        void Open(Item item)
        {
            if (uses.TryBegin(player, slot, item) == ItemUseStart.Started)
                uses.Tick(10);
        }
        scene.Persistence.BeforeMutation = _ => throw new InvalidOperationException("Refuse the inventory transaction.");
        Open(wrapper);
        Assert.AreEqual(1, scene.Persistence.MutationCalls);
        Assert.AreSame(wrapper, main.Content.Values.Single());
        Assert.AreEqual(1, wrapper.StackCount);
        Assert.IsFalse(player.IsPersistenceQuarantined);
        int[] saved = [];
        scene.Persistence.BeforeMutation = batch =>
        {
            Assert.AreSame(wrapper, main.Content.Values.Single());
            Assert.AreEqual(1, batch.ExpectedSources.Count);
            saved = batch.Inserts.Select(row => row.LowId).ToArray();
        };
        Open(wrapper);
        Assert.AreEqual(2, scene.Persistence.MutationCalls);
        Assert.AreEqual(0, wrapper.StackCount);
        Assert.AreEqual(2, saved.Length);
        CollectionAssert.AreEquivalent(saved, main.Content.Values.Select(i => i.LowId).ToArray());
        Assert.AreEqual(2, main.Content.Values.Select(i => i.InstanceId).Distinct().Count());
        Assert.IsTrue(main.Content.Values.All(i => i.IsPersisted && i.LowId is >= 294534 and <= 294539));
        Assert.IsFalse(wrapper.ExecuteUse(player, slot, database, items));
        Assert.AreEqual(2, scene.Persistence.MutationCalls);
        foreach (int at in main.Content.Keys.ToArray()) main.Remove(at);

        Item Make(int id) => items.CreateWithNewInstance(id, id, 1, ItemSource.Other);
        var second = Make(301742);
        Assert.IsTrue(main.Add(64, second));
        Assert.IsFalse(scene.Actions.TryExchangeBundle(player, slot, second, [Make(284972), Make(284972)]));
        Assert.IsTrue(main.Add(65, Make(284972)));
        Assert.IsFalse(scene.Actions.TryExchangeBundle(player, slot, second, [Make(294534), Make(284972)]));
        Assert.AreSame(second, main.Content[64]);
        Assert.AreEqual(2, scene.Persistence.MutationCalls);
        main.Remove(65);
        scene.Persistence.BeforeMutation = batch => Assert.AreEqual(2, batch.Inserts.Count);
        Assert.IsTrue(scene.Actions.TryExchangeBundle(player, slot, second, [Make(294534), Make(294534)]));
        Assert.AreEqual(2, main.Content.Values.Count(i => i.LowId == 294534));
        Assert.AreEqual(2, main.Content.Values.Select(i => i.InstanceId).Distinct().Count());
        foreach (int at in main.Content.Keys.ToArray()) main.Remove(at);

        foreach (int id in Enumerable.Range(294532, 8))
        {
            var gift = items.CreateWithNewInstance(id, id, 1, ItemSource.Other);
            Assert.IsTrue(main.Add(64, gift));
            int free = main.FindFreeSlot();
            Assert.IsTrue(main.TryReserve(free));
            Assert.IsFalse(gift.ExecuteUse(player, slot, database, items));
            Assert.AreSame(gift, main.Content[64]);
            main.ReleaseReservation(free);
            Open(gift);
            Assert.AreEqual(0, gift.StackCount, $"Gift {id}");
            Assert.AreEqual(1, main.Content.Count);
            Assert.AreEqual(0, player.Inventory.Overflow.Content.Count);
            main.Remove(main.Content.Keys.Single());
        }
    }
}
