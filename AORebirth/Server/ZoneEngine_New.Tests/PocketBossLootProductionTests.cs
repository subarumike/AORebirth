namespace ZoneEngine_New.Tests;

using System;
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
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;

[TestClass]
[DoNotParallelize]
public sealed class PocketBossLootProductionTests
{
    static readonly Lazy<GameDataStore> Data = new(() => new GameDataStore(new StubLogger()));
    static readonly Lazy<ItemTemplateCatalog> Templates = new(() => new ItemTemplateCatalog(Data.Value, new StubLogger()));
    static readonly Lazy<string> HashRows = new(() => File.ReadAllText(Data.Value.HashItemsPath));

    [TestMethod]
    [DataRow(4605, "RBUU", 250, 220, 4, 0, 1, 242781, 234253, 234254, 234255)]
    [DataRow(4605, "UOAN", 250, 220, 4, 0, 1, 242781, 234253, 234254, 234255)]
    [DataRow(4005, "FASR", 215, 255, 8, 4, 5, 242786, 234302, 234303, 234304)]
    [DataRow(4005, "ASDR", 250, 255, 4, 0, 1, 242787, 234311, 234312, 234313)]
    [DataRow(4005, "ASCH", 240, 255, 4, 0, 1, 242787, 234311, 234312, 234313)]
    [DataRow(4873, "IDSL", 195, 192, 9, 4, 5, 242761, 232198, 232199, 232200)]
    [DataRow(4873, "BMSL", 195, 192, 9, 8, 0, 242762, 232207, 232208, 232209)]
    public void AuthoredNpcKillsMintAndPublishEachPatternFragment(
        int playfield, string hash, int level, int quality, int choices, int aTicket, int bTicket,
        int a, int b, int c, int d)
    {
        GameDataStore data = Data.Value;
        ItemTemplateCatalog templates = Templates.Value;
        var logger = new StubLogger();
        var items = new ItemBuilder(templates, new StubInstanceIdAllocator(), logger);
        var oldCatalog = data.LoadedHashItems;
        try
        {
            var categoryRandom = new PatternTicket(choices);
            data.InstallHashItems(HashItemCatalog.Parse(HashRows.Value, categoryRandom));
            using var world = new TriggerTestWorld(items: items, data: data, templates: templates, playfieldId: playfield);
            // Authored point coordinates, with no terrain loader required in this fixture.
            world.Playfield.GetRequiredService<WorldSimulationAccess>().Instance = null;
            var spawns = new SpawnService(world.Playfield.GetRequiredService<IServiceProvider>(), world.Registry, logger,
                world.Playfield, Unused<PlayfieldManager>(), data, items,
                world.Playfield.GetRequiredService<HashItemMinter>(),
                world.Playfield.GetRequiredService<InventoryFlushService>(), Unused<TradeService>(),
                Unused<CharacterSnapshotService>());

            var placement = data.GetPlayfieldSpawns(playfield).Spawns.First(point =>
                point.HashText == hash && point.MinLevel <= level && level <= point.MaxLevel);
            Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var template), hash);

            foreach (var (templateId, ticket) in new[] { (a, aTicket), (b, bTicket), (c, bTicket + 1), (d, bTicket + 2) })
            {
                categoryRandom.Index = ticket;
                NpcCharacter npc = spawns.SpawnMob(template,
                    new(placement.Position[0], placement.Position[1], placement.Position[2]),
                    level: level, spawnHash: hash, attachDefaultBrain: false);
                Assert.AreEqual(level, npc.Stats.GetOrZero(CharacterStat.Level));
                VerifyCorpsePublication(world, spawns, npc, templateId, quality);
            }
        }
        finally
        {
            data.InstallHashItems(oldCatalog);
        }
    }

    static void VerifyCorpsePublication(TriggerTestWorld world, SpawnService spawns, NpcCharacter npc,
        int templateId, int quality)
    {
        Player winner = world.First;
        winner.Position = npc.Position;

        // This fixture exercises damage credit and loot rights without a progression service.
        npc.WorldKillXpCaptured = true;
        int health = npc.Stats.GetOrZero(CharacterStat.Health);
        Assert.IsTrue(health > 0);
        Assert.IsTrue(npc.ApplyDamage(winner, health, HitType.Normal));
        Assert.IsTrue(npc.IsDead);
        Assert.IsTrue(npc.PlayersEarnedSpoils());

        Corpse corpse = spawns.SpawnCorpse(npc, new FirstLootTicket());
        Assert.AreEqual(npc.Identity, corpse.Owner);
        Assert.AreEqual(winner.Identity, corpse.LootWinner);
        Assert.IsTrue(world.Registry.TryGet(corpse.Identity, out Dynel? registered));
        Assert.AreSame(corpse, registered);
        Assert.IsFalse(corpse.TryUse(world.Second));

        var slot = corpse.Loot.EnumerateSlots().Single(entry => entry.Value.LowId == templateId);
        Item item = slot.Value;
        Assert.AreEqual(templateId, item.HighId);
        Assert.AreEqual(quality, item.Quality);
        Assert.AreEqual(ItemSource.Loot, item.Source);
        Assert.IsTrue(item.InstanceId > 0);
        if (npc.SpawnHash == "RBUU")
            Assert.IsTrue(corpse.Loot.EnumerateSlots().Any(entry => entry.Value.LowId == 246044
                && entry.Value.HighId == 246045 && entry.Value.Quality == 240));

        world.FirstSession.Sent.Clear();
        Assert.IsTrue(corpse.TryUse(winner));
        InventoryUpdateMessage packet = world.FirstSession.Sent.OfType<InventoryUpdateMessage>().Single();
        Assert.AreEqual(corpse.Identity, packet.BagIdentity);
        Assert.AreEqual(corpse.InventoryHandle, packet.SlotnumberInMainInventory);
        Assert.AreEqual(corpse.Loot.Content.Count, packet.Entries.Length);
        var entry = packet.Entries.Single(row => row.Slotnumber == slot.Key);
        Assert.AreEqual((item.LowId, item.HighId, item.Quality, item.StackCount),
            (entry.LowId, entry.HighId, entry.Quality, entry.Unknown1));
        corpse.Close();
    }

    static T Unused<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    // Category and chance tickets are independent. The first valid QL also tests endpoint clamping.
    sealed class PatternTicket(int count) : Random
    {
        public int Index { private get; set; }

        public override int Next(int maxValue) => maxValue == count ? Index : 0;
    }

    sealed class FirstLootTicket : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }
}
