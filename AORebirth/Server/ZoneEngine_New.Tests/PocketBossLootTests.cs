namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualBasic.FileIO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;

[TestClass]
[DoNotParallelize]
public sealed class PocketBossLootTests
{
    const int SampleSize = 20_000;
    const int Seed = 20261217;
    static readonly Lazy<GameDataStore> Data = new(() => new GameDataStore(new StubLogger()));
    static readonly Lazy<ItemTemplateCatalog> Templates = new(() => new ItemTemplateCatalog(Data.Value, new StubLogger()));
    static readonly Lazy<string> HashRows = new(() => File.ReadAllText(Data.Value.HashItemsPath));

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(4310, "EXFE", 20, 242802, 239545, 239546, 239547)]
    [DataRow(4605, "RBUU", 249, 242781, 234253, 234254, 234255)]
    [DataRow(4605, "RBUU", 250, 242781, 234253, 234254, 234255)]
    [DataRow(4605, "ITHA", 250, 242781, 234253, 234254, 234255)]
    [DataRow(4605, "UOAN", 250, 242781, 234253, 234254, 234255)]
    [DataRow(4605, "HLOH", 230, 242781, 234253, 234254, 234255)]
    [DataRow(4005, "FASR", 215, 242786, 234302, 234303, 234304)]
    [DataRow(4005, "TDSR", 215, 242786, 234302, 234303, 234304)]
    [DataRow(4005, "BIHL", 250, 242786, 234302, 234303, 234304)]
    [DataRow(4005, "BILA", 250, 242786, 234302, 234303, 234304)]
    [DataRow(4005, "AIAR", 250, 242787, 234311, 234312, 234313)]
    [DataRow(4005, "ASDR", 250, 242787, 234311, 234312, 234313)]
    [DataRow(4005, "NYAB", 250, 242787, 234311, 234312, 234313)]
    [DataRow(4005, "ASCH", 235, 242787, 234311, 234312, 234313)]
    [DataRow(4005, "ASCH", 240, 242787, 234311, 234312, 234313)]
    [DataRow(4005, "ASGU", 222, 242787, 234311, 234312, 234313)]
    [DataRow(4005, "BZSI", 195, 242817, 239681, 239682, 239683)]
    [DataRow(4872, "CYGL", 195, 242750, 232099, 232100, 232101)]
    [DataRow(4873, "NPSL", 195, 242761, 232198, 232199, 232200)]
    [DataRow(4873, "NPSL", 195, 242762, 232207, 232208, 232209)]
    [DataRow(4873, "IDSL", 195, 242761, 232198, 232199, 232200)]
    [DataRow(4873, "BMSL", 195, 242762, 232207, 232208, 232209)]
    [DataRow(4873, "CYST", 195, 242761, 232198, 232199, 232200)]
    [DataRow(4873, "MXJJ", 195, 242762, 232207, 232208, 232209)]
    [DataRow(4873, "UNXE", 195, 242761, 232198, 232199, 232200)]
    [DataRow(4873, "UNXE", 195, 242762, 232207, 232208, 232209)]
    public void SeededCorpseTableReachesEachAuthoredFragment(
        int playfield, string hash, int level, int a, int b, int c, int d)
    {
        GameDataStore data = Data.Value;
        Assert.IsTrue(data.GetPlayfieldSpawns(playfield).Spawns.Any(point =>
            point.HashText == hash && point.MinLevel <= level && level <= point.MaxLevel), hash);
        Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var template), hash);

        var items = new ItemBuilder(Templates.Value, new StubInstanceIdAllocator(), new StubLogger());
        var minter = new HashItemMinter(data, Templates.Value, items);
        var random = new Random(Seed);
        var previous = data.LoadedHashItems;
        var drops = new List<(int LowId, int HighId, int Quality)>();
        var counts = new Dictionary<int, int>();
        int empty = 0;
        int nonPattern = 0;
        int missing = 0;
        try
        {
            data.InstallHashItems(HashItemCatalog.Parse(HashRows.Value, new Random(Seed + 1)));
            for (int i = 0; i < SampleSize; i++)
            {
                drops.Clear();
                LootableDynel.RollItemTable(template.ItemTable, level, minter, Corpse.LootCapacity, 25, drops, random);
                if (drops.Count == 0)
                    empty++;
                foreach (var (low, high, quality) in drops)
                {
                    counts[low] = counts.GetValueOrDefault(low) + 1;
                    if (!Templates.Value.TryGet(low, out var item) || !Templates.Value.TryGet(high, out _))
                    {
                        missing++;
                        continue;
                    }
                    if (!item.Name.Contains("Pattern", StringComparison.OrdinalIgnoreCase))
                        nonPattern++;
                }
            }
        }
        finally
        {
            data.InstallHashItems(previous);
        }

        int[] expected = [a, b, c, d];
        string observed = string.Join(" ", expected.Select(id => $"{id}={counts.GetValueOrDefault(id)}"));
        TestContext.WriteLine($"PB_LOOT {playfield}/{hash}/{level} n={SampleSize} empty={empty} nonPattern={nonPattern} missing={missing} {observed}");
        Assert.AreEqual(0, missing, hash);
        CollectionAssert.IsSubsetOf(expected, counts.Keys.ToArray(), $"{hash} L{level}: {observed}");
        if (hash == "RBUU")
            Assert.IsTrue(counts.Keys.Any(id => id is >= 246044 and <= 246052), "Spetses must still drop its Scimitar family.");
    }

    [TestMethod]
    public void MissingFamiliesCannotConsumeEligibleTicketsOrMintPhantomSlots()
    {
        const string media = """
            {
              "PICK": {"Children":["MISSING","A","A","B","PARTIAL"]},
              "ALL": {"Children":["MISSING","B","PARTIAL","A"],"SpawnAll":true},
              "MISSING": {"Templates":[232403]},
              "PARTIAL": {"Templates":[232403,242781]},
              "A": {"Templates":[242781]},
              "B": {"Templates":[234253]}
            }
            """;
        var data = Data.Value;
        var previous = data.LoadedHashItems;
        var tickets = new LootTickets();
        var minter = new HashItemMinter(data, Templates.Value, new StubItemBuilder());
        var drops = new List<(int LowId, int HighId, int Quality)>();

        try
        {
            data.InstallHashItems(HashItemCatalog.Parse(media, tickets));
            foreach (int ticket in new[] { 0, 1, 2 })
            {
                tickets.Ticket = ticket;
                drops.Clear();
                minter.RollSpawnIds("PICK", 1, 255, 220, drops);
                Assert.AreEqual(3, tickets.LastBound);
                int expected = ticket == 2 ? 234253 : 242781;
                CollectionAssert.AreEqual(new[] { (expected, expected, 220) }, drops);
            }

            drops.Clear();
            minter.RollSpawnIds("ALL", 1, 255, 220, drops);
            CollectionAssert.AreEqual(new[] { (234253, 234253, 220), (242781, 242781, 220) }, drops);

            drops.Clear();
            minter.RollSpawnIds("MISSING", 1, 1, 1, drops);
            Assert.AreEqual(0, drops.Count);
            minter.RollSpawnIds("PARTIAL", 220, 220, 220, drops);
            Assert.AreEqual(0, drops.Count);
        }
        finally
        {
            data.InstallHashItems(previous);
        }
    }

    [TestMethod]
    public void CorpusWitnessesMintTheExpectedFragmentsOnCorpses()
    {
        using Stream resource = typeof(PocketBossLootTests).Assembly.GetManifestResourceStream("PocketBossLootWitnesses.csv")!;
        using var csv = new TextFieldParser(resource);
        csv.SetDelimiters(",");
        var headers = csv.ReadFields()!;
        var column = headers.Select((name, index) => (name, index)).ToDictionary(field => field.name, field => field.index);
        var data = Data.Value;
        var previous = data.LoadedHashItems;
        var items = new ItemBuilder(Templates.Value, new StubInstanceIdAllocator(), new StubLogger());
        var minter = new HashItemMinter(data, Templates.Value, items);
        var draw = new WitnessDraw();
        var failures = new List<string>();
        int minted = 0;
        var seen = new HashSet<int>();

        try
        {
            data.InstallHashItems(HashItemCatalog.Parse(HashRows.Value, draw));
            while (!csv.EndOfData)
            {
                string[] record = csv.ReadFields()!;
                string Text(string key) => record[column[key]];
                int Number(string key) => int.Parse(Text(key), CultureInfo.InvariantCulture);
                int fragment = Number("FragmentId");
                int level = Number("SpawnedLevel");
                string hash = Text("NpcHash");
                string rowHash = Text("LootRowHash");
                try
                {
                    Assert.IsTrue(seen.Add(fragment));
                    Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var template));
                    Assert.AreEqual(hash, template.Hash);
                    var entry = template.ItemTable[Number("LootRowIndex0")];
                    Assert.AreEqual(rowHash, entry.Hash);
                    Assert.AreEqual(Number("Chance"), entry.Chance);
                    Assert.AreEqual(Number("Repeats"), entry.Repeats);
                    Assert.AreEqual(Number("VariancePercent"), entry.LevelMod > 0 ? entry.LevelMod : 25);
                    Assert.IsTrue(entry.Chance > 0 && entry.Repeats > 0);

                    int low = Number("ExpectedLowId");
                    int high = Number("ExpectedHighId");
                    int quality = Number("ExpectedQuality");
                    Assert.IsTrue(fragment == low || fragment == high);
                    Assert.IsTrue(Templates.Value.TryGet(fragment, out var pattern));
                    Assert.AreEqual(Number("TemplateQL"), pattern.Quality);

                    // Isolate the authored row. Whole-table death and publication use the separate placement tests.
                    template.ItemTable = [entry];
                    var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 1 }, items)
                    {
                        MobTemplate = template,
                        Name = template.Name
                    };
                    npc.Stats.Set(CharacterStat.Level, level);
                    var corpse = new Corpse(new Identity { Type = IdentityType.Corpse, Instance = 2 }, npc, data);
                    draw.Replay(Text("FilteredPickIndices0"), entry.Chance, Number("RequestedRoll"));
                    corpse.ResolveLoot(minter, 25, null, draw);

                    Assert.IsTrue(corpse.Loot.EnumerateSlots().Any(slot =>
                        slot.Value.LowId == low && slot.Value.HighId == high && slot.Value.Quality == quality
                        && slot.Value.InstanceId > 0 && slot.Value.Source == ItemSource.Loot));
                    minted++;
                }
                catch (Exception error) when (error is AssertFailedException or ArgumentException)
                {
                    failures.Add($"{fragment} via {hash}/{level}/{rowHash}: {error.Message}");
                }
            }
        }
        finally
        {
            data.InstallHashItems(previous);
        }

        TestContext.WriteLine($"PB_CORPUS_MINTED={minted}/{seen.Count}");
        Assert.AreEqual(0, failures.Count, string.Join(Environment.NewLine, failures.Take(20)));
        Assert.AreEqual(588, minted);
    }

    [TestMethod]
    [DataRow("JASL", 190, "RZTB", "Razor the Battletoad", 255)]
    [DataRow("BGOG", 28, "ARVDNU", "Canceroid Cupid", 40)]
    [DataRow("WLJY", 108, "SHIN", "Weary Empath Min-Ji Liu", 135)]
    [DataRow("FOMN", 140, "ADVA", "Infernal Demon", 160)]
    [DataRow("ANCE", 205, "ANCI", "Anansi'", 255)]
    public void FixedFragmentsRetainTheirTemplateQuality(string hash, int level, string group, string family, int quality)
    {
        var data = Data.Value;
        Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var template));
        var row = template.ItemTable.Single(q => q.Hash == group);
        var templates = Templates.Value;
        var minter = new HashItemMinter(data, templates, new ItemBuilder(templates, new StubInstanceIdAllocator(), new StubLogger()));
        var previous = data.LoadedHashItems;
        var choices = new LootTickets();
        var seen = new HashSet<int>();
        try
        {
            data.InstallHashItems(HashItemCatalog.Parse(HashRows.Value, choices));
            for (int ticket = 0; ticket == 0 || ticket < choices.LastBound; ticket++)
            {
                choices.Ticket = ticket;
                var drops = new List<(int LowId, int HighId, int Quality)>();
                LootableDynel.RollItemTable([row], level, minter, 30, 25, drops, new LowestRoll());
                var result = drops.Single();
                if (templates.Require(result.LowId).Name.Contains(family, StringComparison.Ordinal))
                {
                    Assert.AreEqual(result.LowId, result.HighId);
                    Assert.AreEqual(quality, result.Quality);
                    Assert.IsTrue(seen.Add(result.LowId));
                }
                else if (templates.Require(result.LowId).Name == "Unpolluted Crystal")
                    Assert.AreEqual(level * (100 - row.LevelMod) / 100, result.Quality);
            }
        }
        finally
        {
            data.InstallHashItems(previous);
        }
        Assert.AreEqual(4, seen.Count, hash);
    }

    sealed class LowestRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }

    sealed class WitnessDraw : Random
    {
        int[] tickets = [];
        int next;
        int quality;
        bool nextIsChance;

        public void Replay(string selections, int chance, int roll)
        {
            tickets = selections.Length == 0
                ? []
                : selections.Split(';').Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray();
            next = 0;
            quality = roll;
            nextIsChance = chance < 100;
        }

        public override int Next(int maxValue)
        {
            // The table draws chance with Next(denominator) before selecting a category.
            if (nextIsChance)
            {
                nextIsChance = false;
                return 0;
            }
            int ticket = next < tickets.Length ? tickets[next++] : 0;
            Assert.IsTrue(ticket < maxValue, $"Ticket {ticket} outside {maxValue} choices");
            return ticket;
        }

        public override int Next(int minValue, int maxValue)
        {
            int value = quality;
            Assert.IsTrue(minValue <= value && value < maxValue, $"Ticket {value} outside [{minValue}, {maxValue})");
            return value;
        }
    }

    sealed class LootTickets : Random
    {
        public int Ticket { get; set; }
        public int LastBound { get; private set; }

        public override int Next(int maxValue)
        {
            LastBound = maxValue;
            Assert.IsTrue(Ticket < maxValue);
            return Ticket;
        }
    }
}
