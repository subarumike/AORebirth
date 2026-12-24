namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using AORebirth.Core.GameData;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Playfield;
using Content = HalloweenActivationTests.Content;
using World = HalloweenActivationTests.World;

[TestClass]
public sealed class ChristmasActivationTests
{
    const string Master = "christmas_all";
    static readonly string[] Categories = ["christmas_leets", "christmas_decor", "christmas_quests", "christmas_fc_shop"];

    sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = new(2030, 12, 12, 11, 59, 59, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    static string Write(Content content, string mode, int mask, string start = "12-12 12:00", string end = "01-05 10:00")
    {
        string path = Path.Combine(content.Root, "Gameplay.json");
        var settings = new GameplaySettings
        {
            StuckLocation = new GameplayLocation { Playfield = 566, X = 1, Y = 2, Z = 3 },
            Events = new GameplayEvents
            {
                Halloween = new GameplayHalloween { Enabled = true },
                Seasonal = new Dictionary<string, SeasonalEvent>
                {
                    [Master] = new()
                    {
                        Mode = mode, StartUtc = start, EndUtc = end,
                        Categories = Categories.ToDictionary(key => key, key => (mask & (1 << Array.IndexOf(Categories, key))) != 0)
                    }
                }
            }
        };
        File.WriteAllText(path, JsonSerializer.Serialize(settings));
        return path;
    }

    static PlayfieldSpawnEntry Entry(string? category) => new()
    {
        HashText = "TEST", Position = [4, 5, 6], MinLevel = 1, MaxLevel = 1,
        RespawnChance = 100, RespawnTime = 900, NpcTemplateHash = "TEST",
        Extensions = category == null ? null : new()
        {
            SeasonalMaster = Master,
            Events = [new() { Name = category, Active = true }, new() { Name = Master, Active = true }]
        }
    };

    [TestMethod]
    public void MissingConfigurationAndUnknownCategoriesFailClosed()
    {
        using var content = new Content(Entry(Categories[2]), Entry("unlisted"));
        using var world = new World(content.Root, false);
        foreach (var point in world.Points)
            world.Tick(point);
        Assert.AreEqual(2, world.Points.Count);
        Assert.IsTrue(world.Points.All(point => point.SeasonClosed && point.MemberCount == 0));

        var enabled = GameplaySettings.Load(Write(content, "manual", 15));
        using var other = new World(content.Root, enabled);
        other.Tick(other.Points.First());
        Assert.AreEqual(1, other.Points.First().MemberCount);
        Assert.IsTrue(other.Points.Last().SeasonClosed);
        Assert.AreEqual(0, other.Points.Last().MemberCount);
    }

    [TestMethod]
    public void EveryMaskAndMasterModeReconcilesLoadedPointsWithoutAffectingOtherPopulations()
    {
        var halloween = Entry(null);
        halloween.Extensions = new() { Events = [new() { Name = "halloween_all", Active = true }] };
        var inactive = Entry(Categories[0]);
        inactive.Extensions.Events[0].Active = false;
        var unbound = Entry(Categories[0]);
        unbound.NpcTemplateHash = null;
        using var content = new Content([.. Categories.Select(Entry), Entry(null), halloween, inactive, unbound]);
        var settings = GameplaySettings.Load(Write(content, "off", 15));
        using var world = new World(content.Root, settings);
        Assert.AreEqual(6, world.Points.Count);
        void Tick()
        {
            world.OnTick(world.System.RefreshSeasonalEvents);
            foreach (var point in world.Points)
                world.Tick(point);
        }
        Tick();
        var ordinary = world.Points.Skip(4).Select(p => p.MembersSnapshot().Single()).ToArray();
        foreach (string mode in new[] { "manual", "off" })
        {
            for (int mask = 0; mask < 16; mask++)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    settings.Events.ReloadSeasonal(Write(content, mode, mask));
                    Tick();
                    for (int i = 0; i < 4; i++)
                        Assert.AreEqual(mode == "manual" && (mask & (1 << i)) != 0 ? 1 : 0, world.Points[i].MemberCount);
                    CollectionAssert.AreEqual(ordinary, world.Points.Skip(4).Select(p => p.MembersSnapshot().Single()).ToArray());
                    Assert.AreEqual(world.Points.Sum(p => p.MemberCount), world.Registry.Dynels().OfType<NpcCharacter>().Count());
                }
            }
        }
    }

    [TestMethod]
    public void AnnualUtcBoundariesSleepDeathCooldownAndFreshPlayfieldsUseTheSameGate()
    {
        using var content = new Content(Entry(Categories[0]));
        var clock = new Clock();
        string path = Write(content, "automatic", 1);
        var settings = GameplaySettings.Load(path);
        using var world = new World(content.Root, settings, clock: clock);
        var point = world.Points.Single();
        void Check(int count)
        {
            world.OnTick(world.System.RefreshSeasonalEvents);
            world.Tick(point);
            Assert.AreEqual(count, point.MemberCount);
        }
        Check(0);
        clock.Now = clock.Now.AddSeconds(1);
        Check(1);
        typeof(HashSpawnSystem).GetMethod("OnCellSleep", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(world.System, [point.CellId]);
        Assert.AreEqual(0, point.MemberCount);
        Check(1);
        ((NpcCharacter)point.MembersSnapshot().Single()).DespawnAsDeath();
        settings.Events.ReloadSeasonal(Write(content, "off", 1));
        Check(0);
        settings.Events.ReloadSeasonal(Write(content, "automatic", 1));
        clock.Now = clock.Now.AddSeconds(899);
        Check(0);
        clock.Now = clock.Now.AddSeconds(1);
        Check(1);
        clock.Now = new DateTimeOffset(2031, 1, 5, 9, 59, 59, TimeSpan.Zero);
        Check(1);
        using (var restart = new World(content.Root, GameplaySettings.Load(path), clock: clock))
        {
            restart.Tick(restart.Points.Single());
            Assert.AreEqual(1, restart.Points.Single().MemberCount);
        }
        clock.Now = clock.Now.AddSeconds(1);
        Check(0);
        using (var closed = new World(content.Root, GameplaySettings.Load(path), clock: clock))
        {
            closed.Tick(closed.Points.Single());
            Assert.AreEqual(0, closed.Points.Single().MemberCount);
        }
        clock.Now = new DateTimeOffset(2031, 12, 12, 12, 0, 0, TimeSpan.Zero);
        Check(1);
    }

    [TestMethod]
    public void ClosingOneStaticCategoryPreservesSameTemplateElsewhereAndItsPickupTimer()
    {
        const int id = 1200;
        var decor = Entry(Categories[1]);
        var ordinary = Entry(null);
        foreach (var entry in new[] { decor, ordinary })
        {
            entry.NpcTemplateHash = null;
            entry.StaticTemplateId = id;
            entry.RespawnTime = 1;
        }
        using var content = new Content(decor, ordinary);
        var clock = new Clock();
        var settings = GameplaySettings.Load(Write(content, "manual", 2));
        var items = new StubItemBuilder().Add(new ItemTemplate { Id = id, Name = "Static fixture", Quality = 1 });
        using var world = new World(content.Root, settings, itemCatalog: new StubCatalog().Add(id, 1),
            itemBuilder: items, clock: clock);
        var point = world.Points.First();
        world.Points.Last().NextSpawnTime = clock.Now.UtcDateTime;
        world.Tick(point);
        world.Tick(point);
        var original = (WorldItem)point.MembersSnapshot().Single();
        var unrelated = world.Points.Last().MembersSnapshot().Single();
        Assert.IsTrue(world.System.TryDespawnStaticAsDeath(original));
        Assert.IsNull(original.Playfield);

        void Switch(int mask)
        {
            settings.Events.ReloadSeasonal(Write(content, "manual", mask));
            world.OnTick(world.System.RefreshSeasonalEvents);
            world.Tick(point);
            Assert.AreSame(unrelated, world.Points.Last().MembersSnapshot().Single());
        }
        Switch(0);
        Switch(2);
        Assert.AreEqual(0, point.MemberCount);
        clock.Now = clock.Now.AddSeconds(1);
        Switch(2);
        var replacement = point.MembersSnapshot().Single();
        Assert.AreNotEqual(original.Identity, replacement.Identity);
        Switch(0);
        Assert.IsNull(replacement.Playfield);
        Assert.IsFalse(world.Registry.TryGet(replacement.Identity, out _));
    }

    [TestMethod]
    public void InvalidReloadRetainsThePreviousSchedule()
    {
        using var content = new Content();
        var events = GameplaySettings.Load(Write(content, "automatic", 1, "03-01 00:00", "04-01 00:00")).Events;
        var original = events.Seasonal;
        Assert.IsTrue(original[Master].IsActive(Categories[0], new DateTime(2032, 3, 1)));
        Assert.IsFalse(original[Master].IsActive(Categories[0], new DateTime(2032, 4, 1)));
        foreach (var path in new Func<string>[]
        {
            () => Write(content, "unknown", 1),
            () => Write(content, "automatic", 1, "02-29 00:00"),
            () => Write(content, "automatic", 1, "12-31 24:00"),
            () => Write(content, "automatic", 1, "01-05 10:00")
        })
        {
            Assert.ThrowsExactly<InvalidDataException>(() => events.ReloadSeasonal(path()));
            Assert.AreSame(original, events.Seasonal);
        }
    }

    [TestMethod]
    public void CanonicalPlacementsAndRealSpawnsStayWithinTheReviewedInventory()
    {
        string? root = Environment.GetEnvironmentVariable("AO_REBIRTH_CHRISTMAS_GAMEDATA_PATH");
        if (string.IsNullOrWhiteSpace(root))
            Assert.Inconclusive("Set AO_REBIRTH_CHRISTMAS_GAMEDATA_PATH to the prepared GameData directory.");
        var logger = new StubLogger();
        var data = new GameDataStore(logger, null, root!);
        var catalog = new ItemTemplateCatalog(new StubGameData(HashItemCatalog.Parse("{}"), rootPath: root!), logger);
        var items = new ItemBuilder(catalog, new StubInstanceIdAllocator(), logger);
        var rows = new List<PlayfieldSpawnEntry>();
        using var config = new Content();
        int active = 0;
        foreach (int id in new[] { 540, 545, 655, 710, 730, 790, 800, 9041 })
        {
            rows.AddRange(data.GetPlayfieldSpawns(id).Spawns.Where(e => e.Extensions?.Events?.Any(tag => tag.Name == Master) == true));
            var settings = GameplaySettings.Load(Write(config, "off", 15));
            using var world = new World(root!, settings, id, catalog, items, data);
            var points = world.Points.Where(p => p.Source.Extensions?.SeasonalMaster == Master && p.PendingIdentity == null).ToArray();
            Assert.IsFalse(world.Points.Any(p => p.HashText is "GTBX" or "GBBO"));
            Assert.IsTrue(points.All(p => p.SeasonClosed));
            settings.Events.ReloadSeasonal(Write(config, "manual", 15));
            world.OnTick(world.System.RefreshSeasonalEvents);
            foreach (var point in points)
            {
                Assert.IsFalse(point.SeasonClosed);
                Assert.IsTrue((bool)typeof(HashSpawnSystem).GetMethod("TrySpawn", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(world.System, [point, false])!, point.HashText + " " + world.SpawnLogger.LastError);
                var member = point.MembersSnapshot().Single();
                var npc = (NpcCharacter)member;
                Assert.IsTrue(point.HashText is "SALE" or "GERL" or "PNCM");
                Assert.IsTrue(npc.MobTemplate!.Has(NpcFeature.NoCombat));
                Assert.AreEqual(point.MinLevel, npc.Stats.GetOrZero(SmokeLounge.AOtomation.Messaging.GameData.CharacterStat.Level));
                Assert.AreSame(world.Playfield, member.Playfield);
                active++;
            }
            settings.Events.ReloadSeasonal(Write(config, "off", 15));
            world.OnTick(world.System.RefreshSeasonalEvents);
            Assert.IsTrue(points.All(p => p.MemberCount == 0));
        }
        Assert.AreEqual(810, rows.Count);
        Assert.AreEqual(29, rows.Select(e => e.HashText).Distinct().Count());
        Assert.AreEqual(12, rows.Count(e => e.Extensions.SeasonalMaster == Master));
        Assert.AreEqual(5, active);
        foreach (string hash in new[] { "GTBX", "GBBO" })
        {
            var boxes = rows.Where(e => e.HashText == hash).ToArray();
            Assert.AreEqual(3, boxes.Length);
            Assert.IsTrue(boxes.All(e => e.StaticTemplateId == 259914 && e.RespawnTime == 1
                && e.RespawnChance == 100 && !e.Extensions.Events.Single(tag => tag.Name == "christmas_decor").Active));
        }
        Assert.IsTrue(((IGameData)data).TryGetIdentityOnlyNpc("GFLE", out var identity));
        Assert.AreEqual(289492, identity.MonsterData!.Value);
        Assert.AreEqual(644, rows.Count(e => e.HashText == "2CIE" && e.MinLevel == 1 && e.MaxLevel == 15
            && e.RespawnTime == 900 && e.RespawnChance == 100 && e.Extensions.Events.All(tag => !tag.Active)));
    }
}
