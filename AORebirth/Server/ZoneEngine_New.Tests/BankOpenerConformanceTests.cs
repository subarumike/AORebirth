namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using AODB.Common.RDBObjects;
using AORebirth.Core.GameData;
using AORebirth.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;
using Session = InventoryActionTests.Session;
using Vector3 = AORebirth.Core.Vector.Vector3;

/// <summary>Real items.dat definitions and GenericCmd Use. Placements and ownership are fixtures.</summary>
[TestClass]
public sealed class BankOpenerConformanceTests
{
    static Identity Slot => new() { Type = IdentityType.Inventory, Instance = 64 };

    [TestMethod]
    public void CatalogOpenersAreCoveredByWorldAndCarriedRequests()
    {
        var ids = RequirementMaskTests.Catalog.Templates
            .Where(t => t.SpellList.TryGetValue(EventType.OnUse, out var rows)
                && rows.Any(row => row.Is(FunctionType.OpenBank)))
            .Select(t => t.Id).Order().ToArray();
        CollectionAssert.AreEqual(new[] { 116807, 205736, 224406, 227387, 287004, 288760, 288762 }, ids);
    }

    [TestMethod]
    public void AllPlacedBankTerminalsResolveTheirActualUseAndEmitOneCompleteFrame()
    {
        // Use the production factory including placement overrides, without starting
        // the rest of the playfield or bringing in unrelated doors, AI or persistence.
        var create = typeof(SpawnService).GetMethod("CreateStaticDynel", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Func<SpawnService, PlayfieldDynel, StaticDynel>>();
        var root = GameDataPaths.ResolveRuntimeRoot();
        int files = 0, objects = 0, terminals = 0;
        var codec = new ZoneMessageCodec();
        foreach (string path in Directory.EnumerateDirectories(Path.Combine(root, GameDataPaths.PlayfieldsFolderName)))
        {
            if (!int.TryParse(Path.GetFileName(path), out int pf))
                continue;
            string file = Path.Combine(root, GameDataPaths.PlayfieldDynelsRelativePath(pf));
            if (!File.Exists(file))
                continue;

            var records = new PlayfieldDynels();
            using var reader = new BinaryReader(File.OpenRead(file));
            records.Deserialize(reader);
            Assert.AreEqual(reader.BaseStream.Length, reader.BaseStream.Position);
            files++;
            objects += records.Dynels.Count;
            foreach (var record in records.Dynels.Where(r => r.TemplateId is 116807 or 224406 or 227387))
            {
                using var h = new Harness(pf);
                var terminal = create(h.Spawns, record);
                h.Registry.Register(terminal);
                h.Player.Position = terminal.Position;
                h.Player.Inventory.Bank.IsHydrated = true;
                var session = Use(h, terminal.Identity);
                AssertReply(session, terminal.Identity, accepted: true);
                h.Uses.Tick(ItemUseService.ResolveDelayCentiseconds(terminal) / 100.0 + 0.01);
                var message = session.Messages.OfType<BankMessage>().Single();
                Assert.AreEqual(h.Player.Identity, message.Identity);
                Assert.AreEqual(33, codec.Serialize(message, 0, message.Identity.Instance).Length);
                terminals++;
            }
        }
        Assert.AreEqual((630, 12627, 270), (files, objects, terminals));
    }

    [TestMethod]
    [DataRow(116807)]
    [DataRow(224406)]
    [DataRow(227387)]
    public void WorldTerminalOpensOnceAfterItsDelayAndPreservesSparseBank(int id)
    {
        using var h = new Harness(4582);
        var terminal = h.Select(id);
        var bank = h.Player.Inventory.Bank;
        bank.IsHydrated = true;
        var last = Stash(h, 207035, 101);
        var first = Stash(h, 288762, 0);
        var session = Use(h, terminal.Identity);
        AssertReply(session, terminal.Identity, accepted: true);
        h.Uses.Tick(0.005);
        Assert.IsFalse(session.Messages.OfType<BankMessage>().Any());
        h.Uses.Tick(0.006);
        h.Uses.Tick(1);
        var packet = session.Messages.OfType<BankMessage>().Single();
        Assert.AreEqual(h.Player.Identity, packet.Identity);
        CollectionAssert.AreEqual(new[] { 0, 101 }, packet.BankSlots.Select(s => s.Placement).ToArray());
        CollectionAssert.AreEqual(new[] { first.LowId, last.LowId }, packet.BankSlots.Select(s => s.ItemLowId).ToArray());
        Assert.AreSame(first, bank.Content[0]);
        Assert.AreSame(last, bank.Content[101]);
        Assert.IsTrue(h.Registry.TryGet(terminal.Identity, out var current));
        Assert.AreSame(terminal, current);
    }

    [TestMethod]
    [DataRow(288760)]
    [DataRow(288762)]
    public void PortableTerminalOpensEmptyBankImmediatelyWithoutSpendingSource(int id)
    {
        using var h = new Harness(4582);
        CheckCarried(h, id, accepted: true, opens: true);
    }

    [TestMethod]
    [DataRow(8, 300, 4, 0, true)]
    [DataRow(8, 299, 4, 0, false)]
    [DataRow(8, 300, 3, 0, false)]
    [DataRow(8, 300, 4, 1, false)]
    [DataRow(5, 300, 4, 0, false)]
    public void BriefcaseEnforcesAllUseRequirements(int profession, int psychology, int title, int opponents, bool allowed)
    {
        using var h = new Harness(4582);
        var stats = h.Player.Stats;
        stats.Set(CharacterStat.Profession, profession);
        stats.Set(CharacterStat.Psychology, psychology);
        stats.Set(CharacterStat.TitleLevel, title);
        if (opponents != 0)
        {
            var attacker = TestWorld.CreatePlayer(912);
            attacker.Playfield = h.Player.Playfield;
            h.Registry.Register(attacker);
            attacker.SetFightingTarget(h.Player.Identity);
        }
        Assert.AreEqual(opponents, stats.Get(CharacterStat.NumberOfFightingOpponents));
        CheckCarried(h, 205736, allowed, allowed, delayed: true);
    }

    [TestMethod]
    [DataRow(5, 220, 30, 0, 0, true)]
    [DataRow(5, 219, 30, 0, 0, false)]
    [DataRow(5, 220, 29, 0, 0, false)]
    [DataRow(5, 220, 30, 1, 0, false)]
    [DataRow(8, 220, 30, 0, 0, false)]
    [DataRow(8, 1, 0, 1, 1, true)]
    public void TestliveItemHonorsItsAlternativeGmRequirement(int profession, int level, int alien, int side, int gm, bool allowed)
    {
        using var h = new Harness(4582);
        var stats = h.Player.Stats;
        stats.Set(CharacterStat.Profession, profession);
        stats.Set(CharacterStat.Level, level);
        stats.Set(CharacterStat.AlienLevel, alien);
        stats.Set(CharacterStat.Side, side);
        stats.Set(CharacterStat.GmLevel, gm);
        CheckCarried(h, 287004, allowed, allowed);
    }

    [TestMethod]
    public void UsingAnOrdinaryLetterDoesNotOpenBank()
    {
        using var h = new Harness(4582);
        CheckCarried(h, 207035, accepted: true, opens: false);
    }

    [TestMethod]
    public void BankedOpenerCannotUseItselfFromStorage()
    {
        using var h = new Harness(4582);
        h.Player.Inventory.Bank.IsHydrated = true;
        var stored = Stash(h, 288762, 101);
        var target = new Identity { Type = IdentityType.BankByRef, Instance = 101 };
        var session = Use(h, target);
        AssertReply(session, target, accepted: false);
        h.Uses.Tick(1);
        Assert.IsFalse(session.Messages.OfType<BankMessage>().Any());
        Assert.AreSame(stored, h.Player.Inventory.Bank.Content[101]);
    }

    [TestMethod]
    public void TerminalOutOfRangeOrRemovedDuringDelayCannotOpenBank()
    {
        using var h = new Harness(4582);
        var terminal = h.Select(116807);
        var start = h.Player.Position;
        h.Player.Position = new Vector3(200, 10, 200);
        var session = Use(h, terminal.Identity);
        AssertReply(session, terminal.Identity, accepted: false);
        h.Uses.Tick(1);
        Assert.IsFalse(session.Messages.OfType<BankMessage>().Any());
        session.Messages.Clear();
        h.Player.Position = start;
        Use(h, terminal.Identity);
        AssertReply(session, terminal.Identity, accepted: true);
        h.Registry.Unregister(terminal.Identity);
        h.Uses.Tick(1);
        Assert.IsFalse(session.Messages.OfType<BankMessage>().Any());
        Assert.IsFalse(h.Player.Inventory.Bank.IsHydrated);
    }

    [TestMethod]
    public void ForeignIdentityAndClosedSessionCannotUseOwnedPortable()
    {
        using var h = new Harness(4582);
        var source = h.Give(288762);
        var session = Use(h, Slot, TestWorld.CreatePlayer(222).Identity);
        Assert.IsFalse(session.Messages.OfType<GenericCmdMessage>().Any());
        session.State = SessionState.Closed;
        Use(h, Slot);
        h.Uses.Tick(1);
        Assert.IsFalse(session.Messages.OfType<GenericCmdMessage>().Any());
        Assert.IsFalse(session.Messages.OfType<BankMessage>().Any());
        Assert.IsFalse(h.Player.Inventory.Bank.IsHydrated);
        Assert.AreSame(source, h.Player.Inventory.Inventory.Content[Slot.Instance]);
        Assert.IsFalse(source.Locked);
    }

    static Item Stash(Harness h, int id, int placement)
    {
        var item = h.Give(id);
        Assert.AreSame(item, h.Player.Inventory.Inventory.Remove(Slot.Instance));
        Assert.IsTrue(h.Player.Inventory.Bank.Add(placement, item));
        return item;
    }

    [TestMethod]
    [DataRow("death")]
    [DataRow("zone")]
    [DataRow("disconnect")]
    public void DelayedBriefcaseCannotPublishAfterItsOwnerLeaves(string reason)
    {
        using var h = new Harness(4582);
        h.Player.Stats.Set(CharacterStat.Profession, 8);
        h.Player.Stats.Set(CharacterStat.Psychology, 300);
        h.Player.Stats.Set(CharacterStat.TitleLevel, 4);
        var item = h.Give(205736);
        var session = Use(h, Slot);
        AssertReply(session, Slot, true);
        Assert.IsTrue(item.Locked);
        h.Uses.Tick(1);
        Assert.IsTrue(item.Locked);
        switch (reason)
        {
            case "death": h.Player.OnDeath(); break;
            case "zone": h.Player.Playfield = null; break;
            case "disconnect": session.Close(); break;
        }
        h.Uses.Tick(1);
        Assert.IsFalse(h.Uses.HasPending(h.Player.Identity.Instance));
        Assert.IsFalse(item.Locked);
        Assert.AreSame(item, h.Player.Inventory.Inventory.Content[Slot.Instance]);
        Assert.IsFalse(session.Messages.OfType<BankMessage>().Any());
        Assert.IsFalse(h.Player.Inventory.Bank.IsHydrated);
    }

    static void CheckCarried(Harness h, int id, bool accepted, bool opens, bool delayed = false)
    {
        var source = h.Give(id);
        var original = (source.InstanceId, source.Identity, source.LowId, source.HighId, source.Quality, source.StackCount);
        // The harness repository rejects every read. Refusals must leave a cold bank untouched.
        h.Player.Inventory.Bank.IsHydrated = opens;
        var session = Use(h, Slot);
        AssertReply(session, Slot, accepted);
        Assert.AreEqual(accepted && delayed, source.Locked);
        Assert.AreEqual(opens && !delayed ? 1 : 0, session.Messages.OfType<BankMessage>().Count());
        h.Uses.Tick(ItemUseService.ResolveDelayCentiseconds(source) / 100.0 + 0.01);
        Assert.AreEqual(opens ? 1 : 0, session.Messages.OfType<BankMessage>().Count());
        if (opens)
        {
            var packet = session.Messages.OfType<BankMessage>().Single();
            Assert.AreEqual(h.Player.Identity, packet.Identity);
            Assert.AreEqual(0, packet.BankSlots.Length);
        }
        Assert.AreEqual(opens, h.Player.Inventory.Bank.IsHydrated);
        Assert.AreSame(source, h.Player.Inventory.Inventory.Content[Slot.Instance]);
        Assert.AreEqual(original, (source.InstanceId, source.Identity, source.LowId, source.HighId, source.Quality, source.StackCount));
        Assert.IsFalse(source.Locked);
    }

    static Session Use(Harness h, Identity target, Identity? actor = null)
    {
        var session = (Session)h.Player.Session!;
        var request = new GenericCmdMessage
        {
            Identity = actor ?? h.Player.Identity, User = h.Player.Identity, Action = GenericCmdAction.Use,
            Count = 21, Temp4 = 1, Target = [target]
        };
        h.Router.Route(new Message { Body = request }, session);
        return session;
    }

    static void AssertReply(Session session, Identity target, bool accepted)
    {
        var reply = session.Messages.OfType<GenericCmdMessage>().Single();
        Assert.AreEqual(GenericCmdAction.Use, reply.Action);
        Assert.AreEqual(accepted ? 1 : 2, reply.Temp1);
        Assert.AreEqual(target, reply.Target.Single());
    }

    // Reuse the inventory fixture's player, recording session and persistence doubles.
    // Register just the playfield services used by GenericCmd, item use and terminal creation.
    sealed class Harness : IDisposable
    {
        readonly InventoryActionTests.World _world = new();
        readonly ServiceProvider _services;
        readonly ItemBuilder _items;
        readonly PlayfieldLocality _locality;
        public Player Player => _world.Player;
        public DynelRegistry Registry { get; } = new();
        public MessageRouter Router { get; }
        public ItemUseService Uses { get; }
        public SpawnService Spawns => _services.GetRequiredService<SpawnService>();

        public Harness(int pf)
        {
            var field = Player.Playfield!;
            void Set(string name, object value)
                => typeof(Playfield).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(field, value);
            Set("<Identity>k__BackingField", new Identity { Type = IdentityType.Playfield2, Instance = pf });
            Set("<ResourceId>k__BackingField", pf);
            Set("<FightModes>k__BackingField", DistrictFightModes.None);
            Set("_tickSync", new Lock());
            Set("_lifecycleSync", new Lock());
            Set("_pendingStatRebases", new ConcurrentDictionary<Character, byte>());
            _locality = new PlayfieldLocality(pf, null);
            var logger = new StubLogger();
            var catalog = RequirementMaskTests.Catalog;
            var data = RequirementMaskTests.Data;
            _items = new ItemBuilder(catalog, _world.Ids, logger);
            var moves = new InventoryMoveService(logger, _world.Flush, _world.Actions);
            var inventory = new StubInventoryRepository();
            var quests = new AuthoredQuestService(null!, _world.Flush, _items, catalog, _world.Ids,
                new AuthoredQuestCatalog(new InteractionContent()), logger);
            Router = new MessageRouter([new GenericCmdMessageHandler(inventory, _items, quests)], logger);
            Uses = new ItemUseService(field, logger, moves, inventory, _items);
            var minter = new HashItemMinter(data, catalog, _items);
            _services = new ServiceCollection()
                .AddSingleton(new QuestPropService(field, Registry, _locality, catalog, quests))
                .AddSingleton(new ZoneEngine_New.Core.Configuration.GameplaySettings())
                .AddSingleton(field).AddSingleton(Registry).AddSingleton(_locality)
                .AddSingleton<IGameData>(data).AddSingleton<IZoneLogger>(logger)
                .AddSingleton<IItemBuilder>(_items).AddSingleton<IItemTemplateCatalog>(catalog)
                .AddSingleton<IInventoryRepository>(inventory)
                .AddSingleton(moves).AddSingleton(Uses).AddSingleton(_world.Actions).AddSingleton(_world.Flush)
                .AddSingleton<WorldSimulationAccess>()
                .AddSingleton(provider => new SpawnService(provider, Registry, logger, field,
                    Unused<PlayfieldManager>(), data, _items, minter, _world.Flush,
                    Unused<TradeService>(), Unused<CharacterSnapshotService>()))
                .BuildServiceProvider();
            Set("_serviceProvider", _services);
            Player.Stats.Set(CharacterStat.MaxHealth, 100);
            Player.Stats.Set(CharacterStat.Health, 100);
            Player.Position = new Vector3(100, 10, 100);
            Registry.Register(Player);
        }

        // CreateStaticDynel does not enter the transfer, trade or persistence services.
        static T Unused<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

        public StaticDynel Select(int id)
        {
            var terminal = new PlayfieldStaticDynel(new Identity { Type = IdentityType.Terminal, Instance = id },
                RequirementMaskTests.Catalog.Require(id)) { Playfield = Player.Playfield, Position = Player.Position };
            Registry.Register(terminal);
            _locality.RegisterDynel(terminal);
            Player.SetTarget(terminal.Identity);
            return terminal;
        }

        public Item Give(int id)
        {
            var template = RequirementMaskTests.Catalog.Require(id);
            var item = _items.CreateWithNewInstance(id, id, template.Quality, ItemSource.Other);
            Assert.IsTrue(Player.Inventory.Inventory.Add(Slot.Instance, item));
            return item;
        }

        public void Dispose()
        {
            _services.Dispose();
            _world.Dispose();
        }
    }
}
