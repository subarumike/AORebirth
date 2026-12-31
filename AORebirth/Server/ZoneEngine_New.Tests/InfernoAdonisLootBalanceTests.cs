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
[DoNotParallelize]
public sealed class InfernoAdonisLootBalanceTests
{
    const int Seed = 516301;
    static readonly Lazy<GameDataStore> Data = new(() => new GameDataStore(new StubLogger()));
    static readonly Lazy<ItemTemplateCatalog> Templates = new(() => new ItemTemplateCatalog(Data.Value, new StubLogger()));
    static readonly Lazy<string> HashRows = new(() => File.ReadAllText(Data.Value.HashItemsPath));

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void NippyStilettoReachesTheRequestedRateWithoutChangingOtherLootTickets()
    {
        const int kills = 250_000;
        int stiletto = 0;
        int stilettoCopies = 0;
        int smuggler = 0;
        int patterns = 0;
        int empty = 0;
        Sample(4873, "NPSL", 195, kills, drops =>
        {
            int count = drops.Count(drop => drop.LowId is 245605 or 245606 or 245607);
            if (count > 0)
                stiletto++;
            stilettoCopies += count;
            if (drops.Any(drop => Templates.Value.TryGet(drop.LowId, out ItemTemplate item)
                && item.Name.StartsWith("Smuggler's ", StringComparison.Ordinal)))
                smuggler++;
            if (drops.Any(drop => drop.LowId is 242761 or 242762 or 232198 or 232199 or 232200 or 232207 or 232208 or 232209))
                patterns++;
            if (drops.Count == 0)
                empty++;
        });

        double rate = (double)stiletto / kills;
        TestContext.WriteLine($"NIPPY_LOOT kills={kills} stiletto={stiletto} copies={stilettoCopies} smuggler={smuggler} fragments={patterns} empty={empty}");
        Assert.AreEqual(stiletto, stilettoCopies, "The table grants at most one Stiletto on a kill.");
        Assert.IsTrue(Math.Abs((double)smuggler / kills - 0.2 * 5 / 7) < 0.004);
        Assert.IsTrue(Math.Abs((double)patterns / kills - 0.6 * 8 / 9) < 0.004);
        Assert.IsTrue(rate is >= 0.0045 and <= 0.0055, $"Observed Stiletto rate {rate:P3}");
    }

    [TestMethod]
    [DataRow(4005, "BIHL", 250, 187, 189)]
    [DataRow(4872, "AXIS", 155, 160, 189)]
    public void ViciousNovictumVariesAcrossTheIntersectingLevelAndTemplateRanges(
        int playfield, string hash, int level, int expectedMin, int expectedMax)
    {
        const int kills = 24_000;
        var histogram = new SortedDictionary<int, int>();
        Sample(playfield, hash, level, kills, drops =>
        {
            foreach (var drop in drops)
            {
                if (drop.LowId != 214974)
                    continue;
                Assert.AreEqual(229947, drop.HighId);
                histogram[drop.Quality] = histogram.GetValueOrDefault(drop.Quality) + 1;
            }
        });

        int count = histogram.Values.Sum();
        TestContext.WriteLine($"NOVICTUM_LOOT {playfield}/{hash}/{level} kills={kills} samples={count} "
            + string.Join(" ", histogram.Select(entry => $"{entry.Key}={entry.Value}")));
        Assert.IsTrue(count > 1000);
        Assert.AreEqual(expectedMax - expectedMin + 1, histogram.Count);
        Assert.AreEqual(expectedMin, histogram.Keys.Min());
        Assert.AreEqual(expectedMax, histogram.Keys.Max());
        double mean = count / (double)histogram.Count;
        Assert.IsTrue(histogram.Values.All(n => Math.Abs(n - mean) <= mean * 0.6), "The sample should not pile up at either endpoint.");
    }

    [TestMethod]
    [DataRow(4005, "BIHL", 250, 8, 5, 214974, 229947, 188, true)]
    [DataRow(4873, "NPSL", 195, 7, 5, 245605, 245606, 146, true)]
    [DataRow(4873, "NPSL", 195, 7, 5, 245605, 245606, 146, false)]
    public void PlayerEarnedCorpsePublishesTheSelectedQualityAndRespectsTheAcceptanceGate(
        int playfield, string hash, int level, int choices, int ticket,
        int low, int high, int quality, bool accept)
    {
        WithPlayerEarnedCorpse(playfield, hash, level, new CategoryDraw(choices, ticket), new CorpseDraw(accept),
            (corpse, actual) =>
            {
                if (accept)
                {
                    var slot = corpse.Loot.EnumerateSlots().Single(entry => entry.Value.LowId == low);
                    Assert.AreEqual((high, quality, ItemSource.Loot), (slot.Value.HighId, slot.Value.Quality, slot.Value.Source));
                    var row = actual.Entries.Single(entry => entry.Slotnumber == slot.Key);
                    Assert.AreEqual((low, high, quality), (row.LowId, row.HighId, row.Quality));
                }
                else
                {
                    Assert.IsFalse(actual.Entries.Any(entry => entry.LowId is 245605 or 245606 or 245607));
                    Assert.IsTrue(actual.Entries.Any(entry => Templates.Value.TryGet(entry.LowId, out ItemTemplate item)
                        && item.Name.Contains("Pattern", StringComparison.OrdinalIgnoreCase)));
                }
            });
    }

    [TestMethod]
    [DataRow("PIAE", 160)]
    [DataRow("PIAM", 170)]
    public void AdonisEremitesReplaceOnlyTheShadesTicketWithContainers(string hash, int level)
    {
        const int kills = 100_000;
        int shades = 0;
        int empty = 0;
        var containers = new int[3];
        var armor = new Dictionary<string, int>(StringComparer.Ordinal);
        Sample(4873, hash, level, kills, drops =>
        {
            if (drops.Count == 0)
                empty++;
            foreach (var drop in drops)
            {
                switch (drop.LowId)
                {
                    case 245593:
                        shades++;
                        break;
                    case 245594:
                        containers[0]++;
                        break;
                    case 245596:
                        containers[1]++;
                        break;
                    case 245658:
                        containers[2]++;
                        break;
                    default:
                        if (Templates.Value.TryGet(drop.LowId, out ItemTemplate item)
                            && (item.Name.Contains("Zealot", StringComparison.Ordinal)
                                || item.Name.Contains("Entophagous", StringComparison.Ordinal)))
                            armor[item.Name] = armor.GetValueOrDefault(item.Name) + 1;
                        break;
                }
            }
        });

        TestContext.WriteLine($"EREMITE_LOOT {hash}/{level} kills={kills} directShades={shades} "
            + $"containers={string.Join("/", containers)} armor={armor.Count}/{armor.Values.Sum()} empty={empty}");
        Assert.AreEqual(0, shades);
        Assert.IsTrue(containers.All(count => count is >= 500 and <= 720));
        Assert.IsTrue(containers.Sum() is >= 1670 and <= 1960);
        Assert.AreEqual(10, armor.Count);
        Assert.IsTrue(armor.Values.All(count => count is >= 1630 and <= 2010));
    }

    [TestMethod]
    [DataRow("PIAE", 160, 0, 245594)]
    [DataRow("PIAE", 160, 1, 245596)]
    [DataRow("PIAE", 160, 2, 245658)]
    [DataRow("PIAM", 170, 0, 245594)]
    [DataRow("PIAM", 170, 1, 245596)]
    [DataRow("PIAM", 170, 2, 245658)]
    public void EveryPerenniumContainerVariantReachesAPlayerEarnedCorpse(
        string hash, int level, int variantTicket, int expectedId)
    {
        WithPlayerEarnedCorpse(4873, hash, level, new EremiteDraw(variantTicket), new CorpseDraw(true),
            (corpse, update) =>
            {
                Assert.IsFalse(update.Entries.Any(entry => entry.LowId == 245593));
                var slot = corpse.Loot.EnumerateSlots().Single(entry => entry.Value.LowId == expectedId);
                Assert.AreEqual(ItemSource.Loot, slot.Value.Source);
                var row = update.Entries.Single(entry => entry.Slotnumber == slot.Key);
                Assert.AreEqual((expectedId, expectedId, 150), (row.LowId, row.HighId, row.Quality));
            });
    }

    sealed class EremiteDraw(int variantTicket) : Random
    {
        public override int Next(int maxValue) => maxValue switch
        {
            11 => 10,
            3 => variantTicket,
            _ => 0
        };
    }

    static void WithPlayerEarnedCorpse(int playfield, string hash, int level, Random categoryDraw, Random corpseDraw,
        Action<Corpse, InventoryUpdateMessage> verify)
    {
        GameDataStore data = Data.Value;
        var logger = new StubLogger();
        var items = new ItemBuilder(Templates.Value, new StubInstanceIdAllocator(), logger);
        HashItemCatalog previous = data.LoadedHashItems;
        try
        {
            data.InstallHashItems(HashItemCatalog.Parse(HashRows.Value, categoryDraw));
            using var world = new TriggerTestWorld(items: items, data: data, templates: Templates.Value, playfieldId: playfield);
            Playfield field = world.Playfield;
            field.GetRequiredService<WorldSimulationAccess>().Instance = null;
            var spawns = new SpawnService(field.GetRequiredService<IServiceProvider>(), world.Registry, logger, field,
                Unused<PlayfieldManager>(), data, items, field.GetRequiredService<HashItemMinter>(),
                field.GetRequiredService<InventoryFlushService>(), Unused<TradeService>(), Unused<CharacterSnapshotService>());
            var placement = data.GetPlayfieldSpawns(playfield).Spawns.First(p =>
                p.HashText == hash && p.MinLevel <= level && level <= p.MaxLevel);
            Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out MobTemplate template));
            NpcCharacter npc = spawns.SpawnMob(template,
                new(placement.Position[0], placement.Position[1], placement.Position[2]),
                level: level, spawnHash: hash, attachDefaultBrain: false);
            Player winner = world.First;
            winner.Position = npc.Position;
            npc.WorldKillXpCaptured = true;
            Assert.IsTrue(npc.ApplyDamage(winner, npc.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
            Assert.IsTrue(npc.PlayersEarnedSpoils());

            Corpse corpse = spawns.SpawnCorpse(npc, corpseDraw);
            Assert.AreEqual(winner.Identity, corpse.LootWinner);
            Assert.IsTrue(world.Registry.TryGet(corpse.Identity, out Dynel? registered));
            Assert.AreSame(corpse, registered);
            Assert.IsFalse(corpse.TryUse(world.Second));
            world.FirstSession.Sent.Clear();
            Assert.IsTrue(corpse.TryUse(winner));
            var actual = world.FirstSession.Sent.OfType<InventoryUpdateMessage>().Single();
            Assert.AreEqual(corpse.Identity, actual.BagIdentity);
            try
            {
                verify(corpse, actual);
            }
            finally
            {
                corpse.Close();
            }
        }
        finally
        {
            data.InstallHashItems(previous);
        }
    }

    static T Unused<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    sealed class CategoryDraw(int choices, int ticket) : Random
    {
        public override int Next(int maxValue) => maxValue == choices ? ticket : 0;
    }

    sealed class CorpseDraw(bool accept) : Random
    {
        // NPSL has separate 60/100 pattern and 20/100 stiletto rolls. The
        // last accepted pattern ticket must still reject the stiletto.
        public override int Next(int maxValue) => accept ? 0 : Math.Min(59, maxValue - 1);
        public override int Next(int minValue, int maxValue)
            => minValue == 187 && maxValue == 190 ? 188 : minValue;
    }


    static void Sample(int playfield, string hash, int level, int count,
        Action<List<(int LowId, int HighId, int Quality)>> record)
    {
        var data = Data.Value;
        Assert.IsTrue(data.GetPlayfieldSpawns(playfield).Spawns.Any(p =>
            p.HashText == hash && p.MinLevel <= level && level <= p.MaxLevel), hash);
        Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out MobTemplate template), hash);

        var minter = new HashItemMinter(data, Templates.Value, new StubItemBuilder());
        var drops = new List<(int LowId, int HighId, int Quality)>();
        var random = new Random(Seed);
        var previous = data.LoadedHashItems;
        try
        {
            data.InstallHashItems(HashItemCatalog.Parse(HashRows.Value, new Random(Seed + 1)));
            for (int i = 0; i < count; i++)
            {
                drops.Clear();
                LootableDynel.RollItemTable(template.ItemTable, level, minter, Corpse.LootCapacity, 25, drops, random);
                record(drops);
            }
        }
        finally
        {
            data.InstallHashItems(previous);
        }
    }
}
