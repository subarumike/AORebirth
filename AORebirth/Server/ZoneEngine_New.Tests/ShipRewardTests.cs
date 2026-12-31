namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Characters;
using AORebirth.Database.Domain.Shops;
using AORebirth.Tools.CharacterDaoValidation;
using AORebirth.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.Tradeskills;

[TestClass]
[DoNotParallelize]
public sealed class ShipRewardTests
{
    static GameDataStore Data => RequirementMaskTests.Data;
    static ItemTemplateCatalog Catalog => RequirementMaskTests.Catalog;
    const int Field = 6007;

    // All connected buyers write into the same disposable item_instances table.
    static readonly StubInstanceIdAllocator ConnectedIds = new();
    static DisposableMySql? database;
    static string connectionString = string.Empty;

    static void OpenWhenReady(MySqlConnection connection)
    {
        var deadline = DateTime.UtcNow.AddSeconds(90);
        while (true)
        {
            try { connection.Open(); return; }
            catch (MySqlException) when (DateTime.UtcNow < deadline) { System.Threading.Thread.Sleep(500); }
        }
    }

    [ClassInitialize]
    public static void StartDatabase(TestContext context)
    {
        if (Environment.GetEnvironmentVariable("AO_REBIRTH_ALLOW_DISPOSABLE_VP_VALIDATION") != "1") return;
        database = DisposableMySql.Create();
        connectionString = new MySqlConnectionStringBuilder(database.ApplicationConnectionString)
            { SslMode = MySqlSslMode.Required, Pooling = false }.ConnectionString;
        using (var setup = new MySqlConnection(connectionString))
        {
            OpenWhenReady(setup);
            using var command = setup.CreateCommand();
            // The complete stock seed includes over 20,000 individual statements.
            command.CommandTimeout = 300;
            string tables = Path.Combine(GameDataPaths.ResolveRuntimeRoot(), "..", "AORebirth", "Libraries", "Source",
                "AORebirth.Database", "SqlTables");
            foreach (string table in new[] { "characters", "stats", "item_instances", "charactersuploadednanos",
                "vendors", "vendortemplate", "shopinventorytemplates" })
            {
                command.CommandText = File.ReadAllText(Path.Combine(tables, table + ".sql"));
                command.ExecuteNonQuery();
            }
            command.CommandText = "INSERT INTO characters (Id, Username, Name, FirstName, LastName, playfield, X, Y, Z, "
                + "HeadingX, HeadingY, HeadingZ, HeadingW) VALUES (300, 'fixture', 'Buyer', '', '', 1, 0,0,0,0,0,0,1)";
            command.ExecuteNonQuery();
        }
    }

    [ClassCleanup(ClassCleanupBehavior.EndOfClass)]
    public static void StopDatabase() => database?.Dispose();

    static MySqlShopDao ShopDao()
    {
        if (database == null) Assert.Inconclusive("Requires disposable VP MySQL validation.");
        return new MySqlShopDao(() => new MySqlConnection(connectionString));
    }

    sealed class Fixture : IDisposable, IInventoryMutationPersistence, ITradePersistence, ICharacterCoalesceCommit
    {
        readonly TriggerTestWorld world;
        readonly InventoryFlushService flush;
        readonly ITradePersistence? purchases;
        readonly IInventoryMutationPersistence? awards;
        internal readonly ItemBuilder Items;
        internal readonly InventoryActionService Actions;
        internal readonly TradeService Trade;
        internal readonly ItemUseService Uses;
        internal readonly InventoryMoveService Moves;
        internal readonly IInventoryRepository Inventory;
        internal readonly Player Actor;
        internal readonly RecordingZoneSession Session = new() { State = SessionState.InPlay };
        internal VendingMachine[] Shops => world.Registry.Dynels().OfType<VendingMachine>().ToArray();
        internal bool Reject;
        internal int Writes;

        public Fixture(MySqlCharacterPersistenceDao? dao = null, MySqlShopDao? shops = null, int buyer = 300, bool withCorpses = false)
        {
            var log = new StubLogger();
            var ids = dao == null ? new StubInstanceIdAllocator() : ConnectedIds;
            Items = new ItemBuilder(Catalog, ids, log);
            var minter = new HashItemMinter(Data, Catalog, Items);
            if (dao != null)
            {
                var repository = new MySqlInventoryRepository(log, dao);
                Inventory = repository;
                var nanos = new MySqlUploadedNanoRepository(log, dao);
                purchases = new MySqlTradePersistence(repository, nanos);
                awards = new MySqlInventoryMutationPersistence(repository, nanos);
            }
            else Inventory = new StubInventoryRepository();
            PlayfieldManager? manager = null;
            flush = new InventoryFlushService(new(() => manager!), this, log);
            Actions = new InventoryActionService(this, flush, ids, log);
            Trade = new TradeService(log, Data, Catalog, minter, ids, flush, this);
            world = new TriggerTestWorld(playfieldId: Field, data: Data, templates: Catalog, items: Items, trackPlayers: true,
                configure: services => services.AddSingleton(Trade).AddSingleton(flush)
                    .AddSingleton(Actions)
                    .AddSingleton(sp => new NpcContentActivationService(sp.GetRequiredService<Playfield>(),
                        sp.GetRequiredService<DynelRegistry>(), sp.GetRequiredService<PlayfieldLocality>(), Items, Catalog, Data, shops))
                    .AddSingleton(sp =>
                    {
                        var store = new PlayfieldTransferTests.SnapshotStore();
                        return new SpawnService(sp, sp.GetRequiredService<DynelRegistry>(), log,
                            sp.GetRequiredService<Playfield>(), sp.GetRequiredService<PlayfieldManager>(), Data,
                            Items, minter, flush, Trade, new CharacterSnapshotService(store, store, log));
                    }));
            var field = world.Playfield;
            manager = field.GetRequiredService<PlayfieldManager>();
            Uses = new ItemUseService(field, log,
                Moves = new InventoryMoveService(log, flush, field.GetRequiredService<InventoryActionService>()), Inventory, Items);
            typeof(Playfield).GetField("<Geometry>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(field, Data.GetPlayfieldGeometry(Field));
            if (withCorpses)
                world.World.GetType().GetField("_geometry", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .SetValue(world.World, Data.GetPlayfieldGeometry(Field));
            field.GetRequiredService<SpawnService>().LoadStaticDynels();
            field.GetRequiredService<NpcContentActivationService>().Activate();
            Actor = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = buyer }, log, Items)
                { Playfield = field, FirstName = "Shopper", Session = Session };
            Session.BindPlayer(Actor);
            Actor.Inventory.Apply(new CharacterHydrationResult(), buyer, Items);
            world.Registry.Register(Actor);
            world.Locality.RegisterDynel(Actor);
            Actor.Stats.Set(CharacterStat.Health, 100);
            Actor.Stats.Set(CharacterStat.Level, 220);
            Actor.Stats.Set(CharacterStat.Profession, 11);
            Actor.Stats.Set(CharacterStat.Expansion, 32);
            Actor.Stats.Set(CharacterStat.Cash, 123);
            Actor.Stats.Set(CharacterStat.VP, 0);
        }

        internal (Item Item, Identity Slot) Put(int low, int high, int quality, int count = 1)
        {
            var item = Items.CreateWithNewInstance(low, high, quality, ItemSource.Command);
            item.StackCount = count;
            var page = Actor.Inventory.Inventory;
            int index = page.FindFreeSlot();
            Assert.IsTrue(page.Add(index, item));
            if (awards != null)
            {
                Inventory.Insert(item.ToRecord(page.Identity, index, count));
                item.IsPersisted = true;
            }
            return (item, new Identity { Type = page.Identity.Type, Instance = index });
        }

        internal bool Redeem((Item Item, Identity Slot) input)
            => input.Item.Use(Actor, input.Slot, Inventory, Items);

        internal VendingMachine Open()
        {
            var machine = Shops.Single(s => s.Template.Id == 266572);
            Actor.Position = machine.Position;
            Assert.IsTrue(machine.TryUse(Actor));
            return machine;
        }

        internal void Select(VendingMachine machine, int index, IdentityType type = IdentityType.ShopInventory)
            => Trade.Handle(Actor, new TradeMessage { Action = TradeAction.AddItem, Target = machine.Identity,
                Identity = Actor.Identity, Container = new Identity { Type = type, Instance = index } });

        internal void Accept() => Trade.Handle(Actor, new TradeMessage { Action = TradeAction.Accept, Identity = Actor.Identity });
        public void Persist(TradePersistenceBatch batch)
        {
            Assert.AreEqual((int)CharacterStat.VP, batch.Characters.Single().CurrencyStat);
            if (Reject) throw new InvalidOperationException("trade rollback");
            purchases?.Persist(batch);
            Writes++;
        }
        public void Persist(InventoryMutationBatch batch)
        {
            if (Reject) throw new InvalidOperationException("use rollback");
            awards?.Persist(batch);
            Writes++;
        }
        public void Persist(IReadOnlyList<ItemInstanceRecord> inserts, IReadOnlyList<ItemLocationUpdate> updates,
            int characterId, IReadOnlyList<int> nanos, IReadOnlyList<ActiveNanoRecord>? activeNanos,
            IReadOnlyList<SkillLockRecord>? skillLocks) { }
        public void Dispose() { flush.Dispose(); world.Dispose(); }
    }

    static readonly Lazy<TradeskillCatalog> Recipes = new(() =>
        TradeskillCatalog.Load(GameDataPaths.ResolveRuntimeRoot(), templateExists: id => Catalog.TryGet(id, out _)));

    static TradeskillService Crafting(Fixture f) =>
        new(Recipes.Value, f.Actions, f.Items, Catalog, new StubLogger());

    static Identity At(int slot) => new() { Type = IdentityType.Inventory, Instance = slot };

    static void Purchase(Fixture f, int lowId, int quality, bool useBalance = false)
    {
        var shop = f.Shops.Single(s => s.Stock.Slots.Any(line => line.LowId == lowId && line.Quality == quality));
        f.Actor.Position = shop.Position;
        int profession = shop.Template.Actions.SelectMany(a => a.Requirements)
            .SingleOrDefault(r => r.StatNumber == (int)CharacterStat.Profession)?.Value ?? 1;
        f.Actor.Stats.Set(CharacterStat.Profession, profession);
        Assert.IsTrue(shop.TryUse(f.Actor));
        var visible = f.Session.Sent.OfType<ShopUpdateMessage>().Last().VendingMachineSlots;
        int slot = Array.FindIndex(visible, s => s.ItemLowId == lowId && s.Quality == quality);
        Assert.IsTrue(slot >= 0);
        var offered = visible[slot];
        Assert.AreEqual((lowId, quality), (offered.ItemLowId, offered.Quality));
        int price = TradeRules.ItemValue(Catalog, offered.ItemLowId, offered.ItemHighId, quality);
        if (!useBalance) f.Actor.Stats.Set(CharacterStat.VP, price);
        int start = f.Actor.Stats.GetOrZero(CharacterStat.VP);
        f.Select(shop, slot);
        f.Accept();
        Assert.AreEqual(start - price, f.Actor.Stats.GetOrZero(CharacterStat.VP));
    }

    [TestMethod]
    public void ShipCorpseClaimsRejectOutsidersFullInventoryFailureAndReplay()
    {
        using var f = new Fixture(withCorpses: true);
        var player = f.Actor;
        var field = player.Playfield!;
        var service = field.GetRequiredService<SpawnService>();
        player.MarkClientInPlay(DateTime.UnixEpoch);
        Assert.IsTrue(Data.TryResolveMobTemplate("MOOB", 224, out var mob));
        var boss = service.SpawnMob(mob, player.Position, level: 224, spawnHash: "MOOB", attachDefaultBrain: false);
        Assert.IsTrue(boss.ApplyDamage(player, boss.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
        var corpse = service.SpawnCorpse(boss, new Random(829));
        var outsider = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 802 }, new StubLogger(), f.Items)
            { Playfield = field, Session = new RecordingZoneSession { State = SessionState.InPlay } };
        Assert.IsFalse(corpse.TryUse(outsider));
        Assert.IsTrue(corpse.TryUse(player));
        var page = player.Inventory.Inventory;
        var drop = corpse.Loot.Content.First();
        var packet = new ClientMoveItemToInventoryMessage
        {
            Identity = player.Identity, TargetPlacement = page.Offset,
            SourceContainer = new Identity { Type = IdentityType.Backpack, Instance = (corpse.InventoryHandle << 16) | drop.Key }
        };
        for (int i = 0; i < page.Capacity; i++)
            Assert.IsTrue(page.Add(page.Offset + i, f.Items.CreateWithNewInstance(264413, 264414, 25, ItemSource.Command)));
        int before = f.Writes;
        f.Moves.Handle(player, packet);
        Assert.AreSame(drop.Value, corpse.Loot.Content[drop.Key]);
        page.Content.Remove(page.Offset);
        f.Reject = true;
        f.Moves.Handle(player, packet);
        Assert.AreEqual(before, f.Writes);
        Assert.AreSame(drop.Value, corpse.Loot.Content[drop.Key]);
        Assert.IsFalse(page.Content.ContainsKey(page.Offset));
        f.Reject = false;
        System.Threading.Tasks.Parallel.Invoke(() => f.Moves.Handle(player, packet), () => f.Moves.Handle(player, packet));
        Assert.AreEqual(before + 1, f.Writes);
        Assert.AreSame(drop.Value, page.Content[page.Offset]);
        Assert.IsFalse(corpse.Loot.Content.ContainsKey(drop.Key));
        corpse.Close();
    }

    [TestMethod]
    public void ShipPurchaseUsesOnlyLootedPointsAndMaterial()
    {
        var shops = ShopDao();
        const int buyer = 302;
        using (var setup = new MySqlConnection(connectionString))
        {
            OpenWhenReady(setup);
            using var command = setup.CreateCommand();
            command.CommandText = """
                INSERT INTO characters (Id, Username, Name, FirstName, LastName, playfield, X, Y, Z,
                HeadingX, HeadingY, HeadingZ, HeadingW)
                VALUES (302, 'fixture', 'Salvager', '', '', 1, 0,0,0,0,0,0,1)
                """;
            command.ExecuteNonQuery();
        }
        MySqlCharacterPersistenceDao Connect() => new(() => new MySqlConnection(connectionString));
        int balance = 0, result = 0;
        using (var f = new Fixture(Connect(), shops, buyer, withCorpses: true))
        {
            var player = f.Actor;
            var field = player.Playfield!;
            var service = field.GetRequiredService<SpawnService>();
            player.Position = f.Shops.First().Position;
            player.MarkClientInPlay(DateTime.UnixEpoch);
            var page = player.Inventory.Inventory;
            Assert.IsTrue(Data.TryResolveMobTemplate("MOOB", 224, out var mob));
            // Type 295 and the first two QL 25 Adventurer body armor endpoints.
            var stock = f.Shops.SelectMany(s => s.Stock.Slots).Single(x => x.LowId == 264202 && x.Quality == 25);
            int cost = TradeRules.ItemValue(Catalog, stock.LowId, stock.HighId, 25);
            Assert.IsTrue(cost > 0);
            var samples = new HashSet<int>();
            var random = new Random(829);
            int materialSlot = -1;
            for (int run = 0; run < 100 && (materialSlot < 0 || balance < cost || samples.Count < 5); run++)
            {
                var boss = service.SpawnMob(mob, player.Position, level: 224, spawnHash: "MOOB", attachDefaultBrain: false);
                Assert.IsTrue(boss.ApplyDamage(player, boss.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
                var corpse = service.SpawnCorpse(boss, random);
                Assert.AreEqual(player.Identity, corpse.LootWinner);
                Assert.IsTrue(corpse.TryUse(player));
                foreach (var (index, item) in corpse.Loot.Content.ToArray())
                {
                    bool material = item.LowId == 265329 && materialSlot < 0;
                    if (!material && item.LowId is not (266354 or 266356 or 266358 or 266360 or 266363))
                        continue;
                    int slot = page.FindFreeSlot();
                    var request = new ClientMoveItemToInventoryMessage
                    {
                        Identity = player.Identity, TargetPlacement = slot,
                        SourceContainer = new Identity { Type = IdentityType.Backpack, Instance = (corpse.InventoryHandle << 16) | index }
                    };
                    f.Moves.Handle(player, request);
                    Assert.AreSame(item, page.Content.GetValueOrDefault(slot));
                    Assert.IsFalse(corpse.Loot.Content.ContainsKey(index));
                    f.Moves.Handle(player, request);
                    Assert.AreEqual(1, page.Content.Values.Count(x => x.InstanceId == item.InstanceId));
                    if (material)
                    {
                        materialSlot = slot;
                        Assert.IsTrue(item.Quality >= 20);
                        continue;
                    }
                    samples.Add(item.LowId);
                    Assert.IsTrue(item.SpellList[EventType.OnUse].Single(Item.IsVictoryPointHit).TryReadInt(1, out int amount));
                    Assert.IsTrue(f.Redeem((item, At(slot))));
                    Assert.IsFalse(page.Content.ContainsKey(slot));
                    balance += amount;
                    Assert.AreEqual(balance, player.Stats.GetOrZero(CharacterStat.VP));
                    Assert.AreEqual((uint)balance, f.Session.Sent.OfType<StatMessage>()
                        .SelectMany(m => m.Stats).Last(x => x.Value1 == CharacterStat.VP).Value2);
                }
                corpse.Close();
                service.DespawnCorpse(corpse);
            }
            Assert.AreEqual(5, samples.Count);
            Assert.IsTrue(balance >= cost && materialSlot >= 0);
            Purchase(f, stock.LowId, 25, useBalance: true);
            balance -= cost;
            var purchased = page.Content.Single(p => p.Value.LowId == stock.LowId);
            Assert.AreEqual(ZoneEngine_New.Core.Tradeskills.TradeskillService.CombineOutcome.Combined,
                Crafting(f).TryCombineDrag(player, At(materialSlot), At(purchased.Key)));
            result = 264190;
            Assert.AreEqual(result, page.Content.Single().Value.LowId);
        }
        database!.Restart();
        using (var check = new MySqlConnection(connectionString)) OpenWhenReady(check);
        var fresh = Connect();
        var log = new StubLogger();
        Assert.AreEqual(balance, new MySqlStatRepository(log, fresh).GetForCharacter(buyer)
            .Single(s => s.StatId == (int)CharacterStat.VP).StatValue);
        var restored = new MySqlInventoryRepository(log, fresh).GetCarriedItems(buyer).Single();
        Assert.AreEqual((result, 25), (restored.LowId, restored.Quality));
    }
}
