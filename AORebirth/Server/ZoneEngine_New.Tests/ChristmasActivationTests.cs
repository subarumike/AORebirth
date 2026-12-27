namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Trade;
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
            Pvp = new GameplayPvp { AttackerFlagNano = 214879 },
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
        var minter = new HashItemMinter(data, catalog, items);
        var rows = new List<PlayfieldSpawnEntry>();
        using var config = new Content();
        var results = new List<object>();
        foreach (int id in new[] { 540, 545, 655, 710, 730, 790, 800, 9041 })
        {
            var entries = data.GetPlayfieldSpawns(id).Spawns;
            var winter = entries.Where(e => e.Extensions?.Events?.Any(tag => tag.Name == Master) == true).ToArray();
            rows.AddRange(winter);
            var clock = new Clock();
            var settings = GameplaySettings.Load(Write(config, "off", 15));
            using var world = new World(root!, settings, id, catalog, items, data, clock: clock);
            var points = world.Points.Where(p => p.Source.Extensions?.SeasonalMaster == Master).ToArray();
            Assert.AreEqual(winter.Length, points.Length, $"PF{id} registered points");
            Assert.IsTrue(points.All(p => p.SeasonClosed && p.PendingIdentity == null));
            // Tick the real cells, isolating this test from unrelated NPC scripts and shops.
            foreach (var other in world.Points.Except(points))
                other.NextSpawnTime = DateTime.MaxValue;
            void Tick()
            {
                world.OnTick(world.System.RefreshSeasonalEvents);
                foreach (var point in points)
                    world.Tick(point);
            }
            Tick();
            Assert.IsTrue(points.All(p => p.MemberCount == 0));
            settings.Events.ReloadSeasonal(Write(config, "manual", 15));
            Tick();
            var first = points.Select(p => p.MembersSnapshot().SingleOrDefault()?.Identity).ToArray();
            Tick();
            foreach (var point in points)
            {
                int index = Array.IndexOf(entries, point.Source);
                string label = $"PF{id} [{index}] {point.HashText}";
                Assert.IsTrue(index >= 0, label);
                Assert.AreEqual(1, point.MemberCount, label + " " + world.SpawnLogger.LastError);
                var member = point.MembersSnapshot().Single();
                Assert.AreEqual(first[Array.IndexOf(points, point)], member.Identity, label);
                Assert.AreSame(world.Playfield, member.Playfield, label);
                Assert.IsTrue(world.Registry.TryGet(member.Identity, out var registered) && registered == member, label);
                int model, level, scale;
                string name;
                if (member is WorldItem item)
                {
                    Assert.AreEqual(point.Source.StaticTemplateId, item.LowId, label);
                    Assert.AreEqual(item.LowId, item.HighId, label);
                    Assert.AreNotEqual(259914, item.LowId, label);
                    Assert.AreEqual(0, item.Template.Stats.GetValueOrDefault(CharacterStat.Can) & (int)CanFlags.Carry, label);
                    var wire = (SimpleItemFullUpdateMessage)item.BuildSpawnMessage();
                    Assert.AreEqual(0, wire.Instance);
                    Assert.AreEqual(0, wire.Identitytype);
                    Assert.IsTrue(wire.Stats.Any(s => s.Value1 == CharacterStat.ACGItemTemplateID && s.Value2 == item.LowId), label);
                    Assert.AreEqual(point.Source.Position[0], wire.Coordinate.X, 0.02f, label);
                    Assert.AreEqual(point.Source.Position[2], wire.Coordinate.Z, 0.02f, label);
                    if (point.Source.Extensions.Events.Any(tag => tag.Name == Categories[2]))
                    {
                        Assert.AreEqual("NB35", item.UseQuestHash);
                        Assert.IsTrue(QuestService.TryReadInspectionGrant(item.Template, item.UseQuestHash!, out _, out string hash),
                            label + " " + JsonSerializer.Serialize(item.Template.SpellList[EventType.OnUse]));
                        Assert.IsTrue(data.TryGetHashInstance(hash, out var reward) && reward.TemplateIds.Length == 1, label);
                    }
                    model = item.LowId;
                    level = item.Quality;
                    name = item.Template.Name;
                    scale = 0;
                    Assert.IsTrue(world.System.TryDespawnStaticAsDeath(item), label);
                }
                else
                {
                    var npc = (NpcCharacter)member;
                    var wire = npc.BuildSpawnMessage();
                    Assert.AreEqual(point.HashText != "2CIE", npc.MobTemplate!.Has(NpcFeature.NoCombat), label);
                    Assert.IsTrue(wire.MonsterData > 0 && wire.MonsterScale > 0 && wire.CharacterInfo is SimpleNpcInfo, label);
                    Assert.IsTrue(wire.Level >= point.MinLevel && wire.Level <= point.MaxLevel, label);
                    Assert.AreEqual(point.Source.Position[0], wire.Coordinates.X, 0.02f, label);
                    Assert.AreEqual(point.Source.Position[2], wire.Coordinates.Z, 0.02f, label);
                    name = wire.Name.TrimEnd('\0');
                    model = (int)wire.MonsterData;
                    level = wire.Level;
                    scale = wire.MonsterScale;
                    if (point.HashText == "2CIE")
                    {
                        Assert.IsTrue((name, model) is ("Antleet", 284637) or ("Iceleet", 17655), label);
                        var rolls = new List<LootableDynel.RolledLoot>();
                        LootableDynel.RollLoot(npc.MobTemplate.ItemTable, npc.CarriedLoot, npc.Equipment.Content.Values,
                            npc.SharesEquipmentLootQuality, wire.Level, minter, Corpse.LootCapacity, 25, rolls,
                            new ChristmasLootTests.Draw(49, 0));
                        Assert.AreEqual(1, rolls.Count(r => r.LowId == 294532 && r.Quality == 1), label);
                        Assert.AreEqual(name == "Iceleet" ? 1 : 0, rolls.Count(r => r.LowId == 296603), label);
                    }
                    npc.DespawnAsDeath();
                }
                Assert.AreEqual(0, point.MemberCount, label);
                Assert.AreEqual(clock.Now.UtcDateTime.AddSeconds(point.Source.RespawnTime), point.NextSpawnTime, label);
                results.Add(new { id, index, point.HashText, model, name, level, scale, instance = member.Identity.Instance });
            }
            Tick();
            Assert.IsTrue(points.All(p => p.MemberCount == 0));
            clock.Now = clock.Now.AddSeconds(1);
            Tick();
            foreach (var point in points)
                Assert.AreEqual(point.Source.RespawnTime == 1 ? 1 : 0, point.MemberCount, point.HashText);
            clock.Now = clock.Now.AddSeconds(898);
            Tick();
            Assert.IsTrue(points.Where(p => p.HashText == "2CIE").All(p => p.MemberCount == 0));
            clock.Now = clock.Now.AddSeconds(1);
            Tick();
            for (int i = 0; i < points.Length; i++)
                Assert.AreNotEqual(first[i], points[i].MembersSnapshot().Single().Identity);
            settings.Events.ReloadSeasonal(Write(config, "off", 15));
            Tick();
            Assert.IsTrue(points.All(p => p.MemberCount == 0 && p.SeasonClosed));
        }
        Assert.AreEqual(810, rows.Count);
        Assert.AreEqual(29, rows.Select(e => e.HashText).Distinct().Count());
        Assert.AreEqual(810, results.Count);
        foreach (string pet in new[] { "HFLC", "4P1D" })
        {
            Assert.AreEqual(4001, ZoneEngine_New.Core.Pets.PetTypeCatalog.For(root!).TypeOf(pet));
            Assert.IsTrue(data.TryResolveMobTemplate(pet, 1, out var companion)
                && NpcTemplateValidation.CanSpawn(companion) && !companion.UnresolvedPlaceholder);
        }
        foreach (var (hash, id) in new (string, int)[]
        {
            ("CANY", 284636), ("CSNR", 284720), ("CMNS", 284721), ("CINY", 284722),
            ("HLNN", 284739), ("HLNO", 284742), ("HLNS", 284776), ("HINS", 284780),
            ("NRZP", 300851), ("WRPR", 294131), ("XMSLAN", 279551), ("XMSTNT", 279539)
        })
            Assert.IsTrue(data.TryGetHashInstance(hash, out var leaf) && leaf.TemplateIds.SequenceEqual(new[] { id })
                && catalog.TryGet(id, out _), hash);
        using (var workshop = new World(root!, GameplaySettings.Load(Write(config, "manual", 4)), 6028, catalog, items, data))
        {
            var props = workshop.Points.Where(p => p.Source.Extensions?.SeasonalMaster == Master).ToArray();
            Assert.AreEqual(9, props.Length);
            foreach (var cell in workshop.Points.GroupBy(point => point.CellId))
                foreach (var point in cell)
                    workshop.Tick(point);
            foreach (var point in props)
            {
                Assert.AreEqual(1, point.MemberCount, $"{point.HashText} closed={point.SeasonClosed} {workshop.SpawnLogger.LastError}");
                var item = (WorldItem)point.MembersSnapshot().Single();
                Assert.AreEqual(point.HashText != "GGWP",
                    (item.Template.Stats.GetValueOrDefault(CharacterStat.Can) & (int)CanFlags.Carry) != 0);
            }
        }
        using (var hills = new World(root!, GameplaySettings.Load(Write(config, "manual", 0)), 615, catalog, items, data))
        {
            var point = hills.Points.Single(p => p.HashText == "FATM");
            foreach (var other in hills.Points.Where(p => p != point)) other.NextSpawnTime = DateTime.MaxValue;
            hills.Tick(point);
            Assert.AreEqual(1, point.MemberCount, $"FATM {hills.SpawnLogger.LastError}");
            var boss = (NpcCharacter)point.MembersSnapshot().Single();
            Assert.AreEqual(296486u, boss.BuildSpawnMessage().MonsterData);
            // Assert the native roll at spawn, before any potential world movement or ground projection.
            var dx = boss.Position.x - point.Source.Position[0];
            var dz = boss.Position.z - point.Source.Position[2];
            Assert.IsTrue(dx * dx + dz * dz <= point.Source.Radius * point.Source.Radius + 0.001,
                $"Initial actor outside the original spawn circle by offset {dx}, {dz}");
            Assert.AreEqual(220, boss.Stats.GetOrZero(CharacterStat.Level));
            Assert.IsTrue(boss.MobTemplate!.Has(NpcFeature.FlagAttackers));
            Assert.IsFalse(boss.Attackable);
            var hunter = TestWorld.CreatePlayer(30201);
            hunter.Playfield = hills.Playfield;
            hunter.Stats.Set(CharacterStat.Health, 100);
            hunter.Stats.Set(CharacterStat.MaxNCU, 60);
            hills.Registry.Register(hunter);
            ZoneEngine_New.Core.Helpers.PvpAttackerFlag.OnHostileAction(hunter, boss);
            Assert.IsFalse(hunter.TryGetBuff(214879, out _));
            var pet = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 30202 }, items)
                { Playfield = hills.Playfield };
            pet.BindPet(new ZoneEngine_New.Core.Pets.PetController(hunter, ZoneEngine_New.Core.Pets.PetTypes.Attack, "Attack pet", 1, null));
            int protectedHp = boss.Stats.GetOrZero(CharacterStat.Health);
            foreach (Character attacker in new Character[] { hunter, pet })
            {
                Assert.IsFalse(ZoneEngine_New.Core.Helpers.CombatRules.CanAttack(attacker, boss));
                Assert.IsFalse(ZoneEngine_New.Core.Nanos.NanoCastFunctions.IsCaughtByHostileArea(attacker, boss));
                ZoneEngine_New.Core.Helpers.PvpAttackerFlag.OnEncounterAttack(attacker, boss);
                Assert.IsFalse(boss.ApplyDamage(attacker, 100, HitType.Normal));
                Assert.AreEqual(protectedHp, boss.Stats.GetOrZero(CharacterStat.Health));
                Assert.IsFalse(hunter.TryGetBuff(214879, out _));
            }
            var immunity = boss.Buffs.Single(buff => buff.Id == 306203);
            Assert.AreEqual(90000, immunity.DurationCentiseconds);
            ZoneEngine_New.Core.Nanos.NanoRuntime.Tick(boss, immunity.ExpiresAtUtc);
            Assert.IsTrue(boss.Attackable);
            ZoneEngine_New.Core.Helpers.PvpAttackerFlag.OnEncounterAttack(pet, boss);
            Assert.IsTrue(hunter.TryGetBuff(214879, out var flag));
            ZoneEngine_New.Core.Helpers.PvpAttackerFlag.OnHostileAction(hunter, boss);
            Assert.IsTrue(hunter.TryGetBuff(214879, out var repeated));
            Assert.AreSame(flag, repeated);
            boss.DespawnAsDeath();
            Assert.IsTrue(point.NextSpawnTime > DateTime.UtcNow.AddSeconds(32390)
                && point.NextSpawnTime <= DateTime.UtcNow.AddSeconds(32400));
        }
        Assert.AreEqual(157, rows.Count(e => e.StaticTemplateId.HasValue));
        foreach (var (machineId, fieldId, expected) in new (int, int, int[])[]
        {
            (155530, 790, [274124,274123,274122]), (156004, 565, [274126,274130])
        })
        {
            Assert.IsTrue(data.TryGetVendingMachine(machineId, out var vendor));
            var supplement = vendor.NativeStockSupplement!;
            CollectionAssert.AreEqual(new[] { fieldId }, supplement.Playfields.ToArray());
            var stock = new ShopStock();
            var machine = catalog.Require(machineId);
            var extra = supplement.Items.Select(i => new ShopStockSlot(i.TemplateId, i.TemplateId, i.Quality)).ToArray();
            stock.EnsureFreshFromShopInventory(machine.ShopInventory, minter, new Random(1),
                (low, high) => catalog.TryGet(low, out _) && catalog.TryGet(high, out _), extra);
            foreach (int product in expected)
                Assert.AreEqual(1, stock.Slots.Count(row => row.LowId == product && row.HighId == product && row.Quality == 1));
        }
        foreach (var (hash, count) in new[] { ("D1FL", 2), ("VYZR", 9), ("JBX9", 15) })
        {
            var leaves = new List<HashInstance>();
            data.CollectHashLeafInstances(hash, leaves);
            Assert.AreEqual(count, leaves.Select(row => row.TemplateIds.Single()).Distinct().Count());
        }
        using (var scene = new InventoryActionTests.World(minter))
        {
            var printer = items.CreateWithNewInstance(301824, 301824, 1, ItemSource.Other);
            Assert.IsTrue(scene.Player.Inventory.Inventory.Add(64, printer));
            Assert.IsTrue(scene.Use(printer));
            Assert.IsTrue(scene.Player.Inventory.Inventory.Content.Values.Single().LowId is >= 301782 and <= 301806 or 301823);
            Assert.AreEqual(0, printer.StackCount);
        }
        Assert.AreEqual(6, rows.Count(e => e.UseQuestHash == "NB35"));
        Assert.AreEqual(644, rows.Count(e => e.HashText == "2CIE" && e.MinLevel == 1 && e.MaxLevel == 15
            && e.RespawnTime == 900 && e.RespawnChance == 100 && e.Extensions.Events.All(tag => tag.Active)));
        if (Environment.GetEnvironmentVariable("AO_REBIRTH_CHRISTMAS_RESULTS") is { Length: > 0 } output)
            File.WriteAllText(output, JsonSerializer.Serialize(results));
    }

    [TestMethod]
    public void ChristmasAllSealedEditionsUseRealInventoryCapacityAndNativeUniqueRules()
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
        var inventory = player.Inventory.Inventory;
        bool Open(Item box, int placement = 64)
        {
            var slot = new Identity { Type = IdentityType.Inventory, Instance = placement };
            var status = uses.TryBegin(player, slot, box);
            if (status == ItemUseStart.Started)
                uses.Tick(10);
            return status != ItemUseStart.Rejected;
        }
        foreach (var (sealedId, outputId) in new (int, int)[]
        {
            (301782,301749), (301783,294472), (301784,301750), (301785,301751),
            (301786,289442), (301787,301758), (301788,301759), (301789,301760),
            (301790,301767), (301791,301766), (301792,301764), (301793,289521),
            (301794,289527), (301795,301761), (301796,301762), (301800,289420), (301801,294431),
            (301797,301763), (301798,301779), (301799,301765),
            (301802,301770), (301803,301771), (301804,300851), (301805,300847), (301806,284980),
            (301823,301673)
        })
        {
            int before = scene.Persistence.MutationCalls;
            scene.Persistence.BeforeMutation = batch =>
            {
                var row = batch.Inserts.Single();
                Assert.AreEqual((outputId, outputId, 1), (row.LowId, row.HighId, row.Quality));
                Assert.AreEqual((int)IdentityType.Inventory, row.ContainerType);
                Assert.AreEqual(player.Identity.Instance, row.ContainerInstance);
            };
            var box = items.CreateWithNewInstance(sealedId, sealedId, 1, ItemSource.Other);
            Assert.IsTrue(inventory.Add(64, box));
            var filler = new List<int>();
            for (int i = inventory.FindFreeSlot(); i >= 0; i = inventory.FindFreeSlot())
            {
                filler.Add(i);
                Assert.IsTrue(inventory.Add(i, TestWorld.CreateItem()));
            }
            Assert.IsFalse(Open(box), $"Full inventory {sealedId}");
            Assert.AreEqual(before, scene.Persistence.MutationCalls);
            Assert.AreSame(box, inventory.Content[64]);
            Assert.AreEqual(1, box.StackCount);
            foreach (int i in filler) inventory.Remove(i);
            Assert.IsTrue(Open(box), $"Open {sealedId}");
            Assert.AreEqual(before + 1, scene.Persistence.MutationCalls);
            var first = inventory.Content.Values.Single();
            Assert.AreEqual((outputId, outputId, 1), (first.LowId, first.HighId, first.Quality));
            Assert.IsTrue((first.Definition.Flags & (int)ItemFlags.NoDrop) != 0, $"NoDrop {sealedId}");
            Assert.AreEqual(0, box.StackCount);
            var repeat = items.CreateWithNewInstance(sealedId, sealedId, 1, ItemSource.Other);
            // The atomic exchange can reuse the consumed box's slot for its reward.
            int repeatSlot = inventory.FindFreeSlot();
            Assert.IsTrue(inventory.Add(repeatSlot, repeat));
            bool unique = UniqueItems.IsUnique(first.Definition);
            Assert.AreEqual(!unique, Open(repeat, repeatSlot), $"Repeat {sealedId}");
            Assert.AreEqual(before + (unique ? 1 : 2), scene.Persistence.MutationCalls);
            Assert.AreEqual(unique ? 1 : 0, repeat.StackCount);
            Assert.AreEqual(unique ? 1 : 2, inventory.Content.Values.Count(item => item.LowId == outputId));
            Assert.IsTrue(inventory.Content.Values.Contains(first));
            foreach (int i in inventory.Content.Keys.ToArray()) inventory.Remove(i);
        }
    }
}
