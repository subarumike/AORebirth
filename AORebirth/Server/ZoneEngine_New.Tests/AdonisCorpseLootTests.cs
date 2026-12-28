namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using ItemSource = AORebirth.Enums.ItemSource;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed partial class AdonisCorpseLootTests
{
    static readonly Lazy<GameDataStore> Before = new(() => Load("AO_REBIRTH_ADONIS_ACCEPTANCE_GAMEDATA"));
    static readonly Lazy<GameDataStore> After = new(() => Load("AO_REBIRTH_ADONIS_CANDIDATE_GAMEDATA"));
    static readonly Lazy<ItemTemplateCatalog> Items = new(() => new(Before.Value, new StubLogger()));

    static GameDataStore Load(string variable)
    {
        string? root = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
            Assert.Inconclusive("Select canonical and candidate Adonis catalogs explicitly.");
        return new(new StubLogger(), null, root!);
    }

    [TestMethod]
    [TestCategory("AdonisHecklerAssignments")]
    public void ActualHecklerLootCatalogSeparatesMissingPoolsFromQualityEligibility()
    {
        foreach (var data in new[] { Before.Value, After.Value })
        {
            var minter = new HashItemMinter(data, Items.Value, new StubItemBuilder());
            foreach (string hash in new[] { "MSOR", "MLOE", "MSOD" })
            {
                Assert.IsTrue(data.TryResolveMobTemplate(hash, 210, out var template));
                int expected = hash == "MSOD" ? 5 : ReferenceEquals(data, Before.Value) ? 0 : hash == "MSOR" ? 4 : 2;
                Assert.AreEqual(expected, template.ItemTable.Count);
                foreach (var row in template.ItemTable)
                {
                    var leaves = new List<HashInstance>();
                    minter.CollectLeafInstances(row.Hash, leaves);
                    Assert.IsTrue(leaves.Count > 0, row.Hash);
                    Assert.IsTrue(leaves.All(leaf => leaf.TemplateIds.All(id => Items.Value.TryGet(id, out _))), row.Hash);
                    var window = LootableDynel.QualityWindow(210, row.LevelMod);
                    bool eligible = leaves.Any(leaf => Enumerable.Range(window.Min, window.Max - window.Min + 1)
                        .Any(quality => minter.LeafCoversQuality(leaf, quality)));
                    Assert.AreEqual(!ReferenceEquals(data, Before.Value) || row.Hash != "AOAY", eligible, row.Hash);
                }
            }
        }
    }

    [TestMethod]
    [DataRow(4686, "PYTH", 244981, 244623, 1991, 116, 283, 4872)]
    [DataRow(4686, "PYTR", 244984, 244623, 1591, 132, 1484, 4872)]
    [DataRow(4686, "PLTN", 244982, 244623, 1657, 37, 1930, 4873)]
    [DataRow(4686, "PGTP", 244980, 244623, 1891, 116, 200, 4872)]
    [DataRow(4687, "PPTE", 245005, 244615, 1337, 149, 2813, 4872)]
    [DataRow(4687, "RNBO", 245006, 244615, 2026, 6, 3029, 4873)]
    public void OmniGardenExitsSpawnTheirOriginalFactionVariant(int pf, string hash, int template, int mesh,
        int x, int y, int z, int destination)
    {
        var point = After.Value.GetPlayfieldSpawns(pf).Spawns.Single(p => p.HashText == hash);
        using var world = new World(After.Value, Items.Value, pf);
        StaticDynel dynel = world.Static(point);
        Assert.AreEqual(template, dynel.Template.Id);
        Assert.AreEqual(mesh, dynel.Template.Stats[(CharacterStat)12]);
        var teleport = dynel.Template.SpellList.Values.SelectMany(row => row).Single(s => s.FunctionType == 53016);
        CollectionAssert.AreEqual(new[] { x, y, z, destination }, teleport.Arguments.TakeLast(4).Select(Convert.ToInt32).ToArray());
    }

    [TestMethod]
    [DataRow("JZLK", 214748)] [DataRow("OLOK", 214623)]
    public void OriginalBodyRadiusKeepsLootOpenAndPreservesOwnershipAndTransfers(string hash, int body)
    {
        using (var before = new World(Before.Value, Items.Value))
        {
            var corpse = before.Corpse(hash, body);
            Assert.AreEqual(1d, corpse.GetCollisionRadius());
            Assert.IsTrue(corpse.TryUse(before.Player));
            corpse.Tick(0.1);
            Assert.IsFalse(corpse.IsOpen, "Reproduce immediate range closure with missing body defaults.");
        }

        using var after = new World(After.Value, Items.Value);
        var fixedCorpse = after.Corpse(hash, body);
        Assert.AreEqual(10d, fixedCorpse.GetCollisionRadius());
        Assert.AreEqual(18000, fixedCorpse.TimeExist);
        Assert.IsFalse(fixedCorpse.TryUse(after.Other), "An outsider cannot take reserved loot.");
        Assert.IsTrue(fixedCorpse.TryUse(after.Player));
        fixedCorpse.Tick(0.1);
        Assert.IsTrue(fixedCorpse.IsOpen);
        Assert.IsFalse(fixedCorpse.TryUse(after.Other));
        after.Take(after.Player, fixedCorpse, 0);
        Assert.AreEqual(1, after.Inventory.Persistence.Calls);
        Assert.AreEqual(901, after.Player.Inventory.Inventory.Content[64].InstanceId);
        Assert.IsTrue(after.Player.Inventory.Inventory.Content[64].IsPersisted);
        Assert.AreEqual(1, fixedCorpse.Loot.Content.Count);
        after.Take(after.Player, fixedCorpse, 0);
        Assert.AreEqual(1, after.Inventory.Persistence.Calls, "Retrying a taken slot awards nothing twice.");
        fixedCorpse.Close();
        Assert.IsTrue(fixedCorpse.TryUse(after.Player));
        fixedCorpse.Tick(0.1);
        Assert.IsTrue(fixedCorpse.IsOpen);
        Assert.AreEqual(902, fixedCorpse.Loot.Content[1].InstanceId);
        after.Player.Position = new(1050, 0, 1000);
        fixedCorpse.Tick(0.1);
        Assert.IsFalse(fixedCorpse.IsOpen, "Real out-of-range movement still closes loot.");
        fixedCorpse.ReservedUntilUtc = DateTime.UtcNow.AddSeconds(-1);
        Assert.IsTrue(fixedCorpse.TryUse(after.Other));
        fixedCorpse.Tick(0.1);
        Assert.IsTrue(fixedCorpse.IsOpen);
        after.Take(after.Other, fixedCorpse, 1);
        Assert.AreEqual(2, after.Inventory.Persistence.Calls);
        Assert.AreEqual(902, after.Other.Inventory.Inventory.Content[64].InstanceId);
        Assert.AreEqual(0, fixedCorpse.Loot.Content.Count);
    }

    [TestMethod]
    public void ChiefDrillSurgeonReopeningCannotAwardOneArmorInstanceTwice()
    {
        var data = RequirementMaskTests.Data;
        var catalog = RequirementMaskTests.Catalog;
        using var world = new World(data, catalog, playfield: 625);
        var player = world.Player;
        var npc = world.Spawn("CEDR", 90);
        player.Position = npc.Position;
        var corpse = new Corpse(new Identity { Type = IdentityType.Corpse, Instance = 900 }, npc, data);
        player.Playfield!.GetRequiredService<DynelRegistry>().Register(corpse);
        var builder = new ItemBuilder(catalog, world.Inventory.Ids, new StubLogger());
        var first = builder.CreateWithNewInstance(268886, 268887, 87, ItemSource.Loot);
        var second = builder.CreateWithNewInstance(268886, 268887, 87, ItemSource.Loot);
        Assert.AreNotEqual(first.InstanceId, second.InstanceId);
        Assert.IsTrue(corpse.Loot.Add(0, first));
        Assert.IsTrue(corpse.Loot.Add(1, second));
        for (int i = 0; i < 4; i++)
        {
            Assert.IsTrue(corpse.TryUse(player));
            world.Take(player, corpse, 0, 64 + i);
            Assert.AreEqual(1, world.Inventory.Persistence.Calls);
            Assert.AreSame(first, player.Inventory.Inventory.Content[64]);
            Assert.IsTrue(first.IsPersisted);
            Assert.IsFalse(corpse.Loot.Content.ContainsKey(0));
            Assert.AreSame(second, corpse.Loot.Content[1]);
            corpse.Close();
        }
        Assert.IsTrue(corpse.TryUse(player));
        world.Take(player, corpse, 1, 65);
        Assert.AreEqual(2, world.Inventory.Persistence.Calls);
        Assert.AreSame(second, player.Inventory.Inventory.Content[65]);
        Assert.IsTrue(second.IsPersisted);
        Assert.AreEqual(0, corpse.Loot.Content.Count);
    }

    sealed class World : IDisposable
    {
        public readonly InventoryActionTests.World Inventory = new();
        public Player Player => Inventory.Player;
        public readonly Player Other = TestWorld.CreatePlayer(222);
        readonly DynelRegistry registry = new();
        readonly ServiceProvider services;
        readonly GameDataStore data;
        readonly SpawnService spawns;

        public World(GameDataStore data, ItemTemplateCatalog catalog, int playfield = 4872)
        {
            this.data = data;
            Playfield field = Player.Playfield!;
            var items = new ItemBuilder(catalog, Inventory.Ids, new StubLogger());
            var minter = new HashItemMinter(data, catalog, items);
            services = new ServiceCollection().AddSingleton(field).AddSingleton(registry).AddSingleton<IGameData>(data)
                .AddSingleton<IItemBuilder>(items).AddSingleton<IItemTemplateCatalog>(catalog)
                .AddSingleton<IInventoryRepository>(new StubInventoryRepository())
                .AddSingleton(new InventoryMoveService(new StubLogger(), Inventory.Flush, Inventory.Actions))
                .AddSingleton(Blank<QuestPropService>()).AddSingleton(new WorldSimulationAccess())
                .AddSingleton(new PlayfieldLocality(playfield, data.GetPlayfieldMetaData(playfield)))
                .AddSingleton<NpcContentActivationService>()
                .AddSingleton(Inventory.Flush).BuildServiceProvider();
            void Set(string name, object value) => typeof(Playfield).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(field, value);
            Set("_serviceProvider", services);
            Set("_lifecycleSync", new Lock()); Set("_tickSync", new Lock());
            Set("_pendingStatRebases", new ConcurrentDictionary<Character, byte>());
            Set("<ResourceId>k__BackingField", playfield);
            Set("<MetaData>k__BackingField", data.GetPlayfieldMetaData(playfield)!);
            Set("<Identity>k__BackingField", new Identity { Type = IdentityType.Playfield2, Instance = playfield });
            Set("<FightModes>k__BackingField", DistrictFightModes.None);
            Other.Playfield = field;
            var otherSession = new RecordingZoneSession { State = ZoneEngine_New.Core.Network.SessionState.InPlay };
            otherSession.BindPlayer(Other);
            Other.Session = otherSession;
            Player.Position = Other.Position = new(1012, 0, 1000);
            registry.Register(Player); registry.Register(Other);
            spawns = new(services, registry, new StubLogger(), field, Blank<PlayfieldManager>(), data,
                items, minter, Inventory.Flush, Blank<TradeService>(), Blank<CharacterSnapshotService>());
        }

        public Corpse Corpse(string hash, int body)
        {
            Assert.IsTrue(data.TryResolveMobTemplate(hash, 140, out var template));
            NpcCharacter npc = spawns.SpawnMob(template, new(1000, 0, 1000), level: 140, attachDefaultBrain: false);
            Assert.AreEqual(body, npc.Stats.GetOrZero(CharacterStat.MonsterData));
            var corpse = new Corpse(new Identity { Type = IdentityType.Corpse, Instance = 900 }, npc, data)
            { LootWinner = Player.Identity, ReservedUntilUtc = DateTime.UtcNow.AddSeconds(60) };
            corpse.Loot.Add(0, TestWorld.CreateItem(instanceId: 901, persisted: false));
            corpse.Loot.Add(1, TestWorld.CreateItem(instanceId: 902, persisted: false));
            registry.Register(corpse);
            return corpse;
        }

        public NpcCharacter Spawn(string hash, int level, bool brain = false)
        {
            Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var template), hash);
            return spawns.SpawnMob(template, new(1000, 0, 1000), level: level, attachDefaultBrain: brain);
        }

        public HashSpawnSystem HashSpawns()
        {
            var system = new HashSpawnSystem(Player.Playfield!, spawns, data, new StubLogger());
            system.Initialize(services.GetRequiredService<PlayfieldLocality>());
            return system;
        }

        public void Take(Player player, Corpse corpse, int slot, int destination = 64)
            => new InventoryMoveService(new StubLogger(), Inventory.Flush, Inventory.Actions).Handle(player,
                new ClientMoveItemToInventoryMessage
                {
                    SourceContainer = new Identity { Type = IdentityType.Backpack, Instance = corpse.InventoryHandle << 16 | slot },
                    TargetPlacement = destination
                });

        public StaticDynel Static(AORebirth.Core.GameData.PlayfieldSpawnEntry point)
        {
            HashInstance instance;
            if (point.StaticTemplateId is int id)
                instance = new(point.HashText, [id]);
            else
                Assert.IsTrue(data.TryGetHashInstance(point.HashText, out instance!));
            return spawns.SpawnStaticInstance(instance, new(point.Position[0], point.Position[1], point.Position[2]), level: 1)!;
        }

        static T Blank<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        public void Dispose() { services.Dispose(); Inventory.Dispose(); }
    }
}
