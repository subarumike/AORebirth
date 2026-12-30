namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AORebirth.Core.GameData;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Commands;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Quests.Dungeons;
using Content = HalloweenActivationTests.Content;
using World = HalloweenActivationTests.World;

[TestClass]
public sealed class SeasonalActivationTests
{
    sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = new(2030, 3, 2, 11, 59, 59, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    static string Write(Content content, string master, string mode, params string[] categories)
    {
        var settings = new GameplaySettings
        {
            StuckLocation = new GameplayLocation { Playfield = 566, X = 1, Y = 2, Z = 3 },
            Events = new GameplayEvents
            {
                Halloween = new GameplayHalloween { Enabled = master == "halloween_all" && mode == "off" },
                Seasonal = new Dictionary<string, SeasonalEvent>
                {
                    [master] = new()
                    {
                        Mode = mode, StartUtc = "03-02 12:00", EndUtc = "03-02 12:03",
                        Categories = categories.ToDictionary(name => name, _ => true)
                    }
                }
            }
        };
        string path = Path.Combine(content.Root, "Gameplay.json");
        File.WriteAllText(path, JsonSerializer.Serialize(settings));
        return path;
    }

    static PlayfieldSpawnEntry Entry(params string[] tags) => new()
    {
        HashText = "TEST", Position = [41, 8, 93], MinLevel = 1, MaxLevel = 1,
        RespawnChance = 100, RespawnTime = 30,
        Extensions = new()
        {
            Events = tags.Select(name => new PlayfieldHashSpawnExtensionEvent { Name = name, Active = true }).ToArray()
        }
    };

    [TestMethod]
    [DataRow("anniversary_all", "birthday_all", "birthday_fc_shop")]
    [DataRow("halloween_all", "halloween2019_all", "halloween_decor")]
    [DataRow("christmas_all", "christmas_all", "christmas_decor")]
    public void TwoObserversSeeOneInstanceAcrossModesExpiryAndRestart(string master, string tag, string category)
    {
        var entry = Entry(tag, category);
        entry.StaticTemplateId = 1200;
        if (master != "halloween_all")
            entry.Extensions.SeasonalMaster = tag;
        using var content = new Content(entry);
        var clock = new Clock();
        var catalog = new StubCatalog().Add(1200, 1);
        var items = new StubItemBuilder().Add(new ItemTemplate { Id = 1200, Name = "Test prop", Quality = 1 });
        string path = Write(content, master, "off", category);
        var settings = GameplaySettings.Load(path);
        using var world = new World(content.Root, settings, itemCatalog: catalog, itemBuilder: items, clock: clock);
        var point = world.Points.Single();
        var observers = new[] { HalloweenDecorationTests.Observe(world), HalloweenDecorationTests.Observe(world, id: 701) };
        void Check(int count, int created)
        {
            world.OnTick(world.System.RefreshSeasonalEvents);
            world.Tick(point);
            world.Tick(point);
            Assert.AreEqual(count, point.MemberCount);
            foreach (var observer in observers)
            {
                Assert.AreEqual(created, observer.Bodies.OfType<SimpleItemFullUpdateMessage>().Count());
                Assert.AreEqual(created - count, observer.Bodies.OfType<DespawnMessage>().Count());
            }
        }
        void Reload(string mode) => settings.Events.ReloadSeasonal(Write(content, master, mode, category));
        Check(0, 0);
        Reload("manual");
        Check(1, 1);
        File.WriteAllText(path, "{");
        Assert.ThrowsExactly<InvalidDataException>(() => settings.Events.ReloadSeasonal(path));
        Check(1, 1);
        Reload("off");
        Check(0, 1);
        Reload("automatic");
        Check(0, 1);
        clock.Now = clock.Now.AddSeconds(1);
        Check(1, 2);
        using (var restarted = new World(content.Root, GameplaySettings.Load(path), itemCatalog: catalog, itemBuilder: items, clock: clock))
        {
            var fresh = restarted.Points.Single();
            restarted.Tick(fresh);
            Assert.AreEqual(1, fresh.MemberCount);
        }
        clock.Now = clock.Now.AddMinutes(3);
        Check(0, 2);
        Reload("manual");
        Check(1, 3);
        Reload("manual");
        Check(1, 3);
    }

    [TestMethod]
    public void LegacyReloadMultiCategoryAndMissingNpcNeverUseDiagnosticFallback()
    {
        var missing = Entry("halloween_all");
        missing.HashText = "MISS";
        var paired = Entry("halloween_all", "halloween_decor", "halloween_pvp_uph");
        paired.Extensions.SeasonalMaster = "halloween_all";
        paired.NpcTemplateHash = paired.HashText;
        using var content = new Content(paired, missing, Entry());
        string path = Write(content, "halloween_all", "manual", "halloween_decor");
        var settings = GameplaySettings.Load(path);
        using var world = new World(content.Root, settings);
        Assert.IsTrue(world.Data.CanResolveMobHash("MISS"));
        Assert.IsFalse(world.Data.HasMobTemplate("MISS"));
        Assert.AreEqual(2, world.Points.Count);
        var point = world.Points[0];
        world.Tick(point);
        Assert.IsTrue(point.SeasonClosed);
        var ordinary = world.Points[1].MembersSnapshot().Single();
        settings.Events.ReloadSeasonal(Write(content, "halloween_all", "manual", "halloween_decor", "halloween_pvp_uph"));
        world.OnTick(world.System.RefreshSeasonalEvents);
        world.Tick(point);
        Assert.AreEqual(1, point.MemberCount);
        foreach (bool enabled in new[] { false, true })
        {
            File.WriteAllText(path, JsonSerializer.Serialize(new GameplaySettings
            {
                StuckLocation = settings.StuckLocation,
                Events = new GameplayEvents { Halloween = new GameplayHalloween { Enabled = enabled } }
            }));
            settings.Events.ReloadSeasonal(path);
            world.OnTick(world.System.RefreshSeasonalEvents);
            world.Tick(point);
            Assert.AreEqual(enabled ? 1 : 0, point.MemberCount);
            Assert.AreSame(ordinary, world.Points[1].MembersSnapshot().Single());
        }
    }

    [TestMethod]
    public void MissingHalloweenFamilyInvalidatesChestPolicyWithoutChangingTheInstalledCatalog()
    {
        var data = RequirementMaskTests.Data;
        var families = data.ItemFamilies;
        Assert.IsTrue(MissionChestRKAllowlist.Load(data.RootPath, families).Count > 0);
        var filtered = families.Where(f => f.Hash != "THII").ToArray();
        var invalid = MissionChestRKAllowlist.Load(data.RootPath, filtered);
        Assert.AreEqual(0, invalid.Count);
        StringAssert.Contains(invalid.UnavailableReason!, "Unknown excluded mission chest family: THII");
        Assert.IsTrue(data.TryGetHashInstance("THII", out var family) && family.TemplateIds.Contains(277441));
    }

    [TestMethod]
    public void OffSeasonGmSpawnRemainsIndependentOfPlacementSwitch()
    {
        var data = RequirementMaskTests.Data;
        var catalog = QuestDungeonDestinationTests.RuntimeItems.Value;
        var items = new ItemBuilder(catalog, new StubInstanceIdAllocator(), new StubLogger());
        using var config = new Content();
        var settings = GameplaySettings.Load(Write(config, "halloween_all", "off", "halloween_uph"));
        using var world = new World(data.RootPath, settings, 665, catalog, items, data);
        var session = HalloweenDecorationTests.Observe(world);
        var command = new SpawnCommand(world.Data);
        Assert.AreEqual(1, command.RequiredGmLevel);
        Assert.IsTrue(world.Points.Where(p => p.HashText == "UNPU").All(p => p.SeasonClosed));
        foreach (string hash in new[] { "UNPU", "FATM" })
        {
            world.OnTick(() => command.Execute(new GmCommandContext(session, session.Player!, [hash, "220"], command)));
            var actor = world.Registry.Dynels().OfType<NpcCharacter>().Single(npc => npc.SpawnHash == hash);
            Assert.AreEqual(SpawnSource.Command, actor.SpawnSource);
            settings.Events.ReloadSeasonal(Write(config, "christmas_all", "off"));
            world.OnTick(world.System.RefreshSeasonalEvents);
            Assert.AreSame(world.Playfield, actor.Playfield);
        }
    }

    [TestMethod]
    public void OriginalPhasefrontDisplaysOpenIndependently()
    {
        var data = RequirementMaskTests.Data;
        var catalog = QuestDungeonDestinationTests.RuntimeItems.Value;
        var items = new ItemBuilder(catalog, new StubInstanceIdAllocator(), new StubLogger());
        using var config = new Content();
        var settings = GameplaySettings.Load(Write(config, "anniversary_all", "off", "birthday_fc_shop"));
        using var world = new World(data.RootPath, settings, 9041, catalog, items, data);
        string[] autumn = ["PEBH", "PSWU", "PFWR", "PSGO"];
        string[] birthday = ["PESD"];
        var displays = world.Points.Where(p => autumn.Contains(p.HashText) || birthday.Contains(p.HashText)).ToArray();
        Assert.AreEqual(5, displays.Length);
        Assert.IsTrue(displays.All(p => p.SeasonClosed && !p.IsStatic && p.Source.NpcTemplateHash == p.HashText));
        foreach (var other in world.Points.Except(displays))
            other.NextSpawnTime = DateTime.MaxValue;
        void Check(string master, string category, string[] expected)
        {
            settings.Events.ReloadSeasonal(Write(config, master, "manual", category));
            world.OnTick(world.System.RefreshSeasonalEvents);
            foreach (var p in displays)
                world.Tick(p);
            var actors = displays.SelectMany(p => p.MembersSnapshot()).Cast<NpcCharacter>().ToArray();
            CollectionAssert.AreEquivalent(expected, actors.Select(npc => npc.SpawnHash).ToArray());
            Assert.IsTrue(actors.All(npc => npc.Name.StartsWith("Phasefront ", StringComparison.Ordinal)));
        }
        Check("anniversary_all", "birthday_raid", []);
        Check("anniversary_all", "birthday_fc_shop", birthday);
        Check("halloween_all", "halloween_fc_shop", autumn);
        Check("anniversary_all", "birthday_fc_shop", birthday);
    }
}
