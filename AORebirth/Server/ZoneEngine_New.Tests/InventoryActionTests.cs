namespace ZoneEngine_New.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.CompilerServices;
    using System.Threading;
    using AORebirth.Core.GameData;
    using AORebirth.Enums;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Microsoft.Extensions.DependencyInjection;
    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Network;
    using ZoneEngine_New.Core.Playfield;
    using ZoneEngine_New.Core.Playfield.Locality;
    using ZoneEngine_New.Core.Trade;
    using Vector3 = AORebirth.Core.Vector.Vector3;

    [TestClass]
    public sealed class InventoryActionTests
    {
        static Identity Slot(int placement = 64) => new() { Type = IdentityType.Inventory, Instance = placement };

        [TestMethod]
        public void NucleusBasalisUsesTheOriginalTreatmentGatesAndUpgradesOneQualityAtATime()
        {
            const int low = 202717;
            const int high = 202718;
            string root = GameDataPaths.ResolveRuntimeRoot();
            var hashes = HashItemCatalog.Parse(File.ReadAllText(Path.Combine(root, "ItemTemplates.json")));
            var data = new StubGameData(hashes, rootPath: root);
            var logger = new StubLogger();
            var catalog = new ItemTemplateCatalog(data, logger);
            var ids = new Ids();
            var items = new ItemBuilder(catalog, ids, logger);
            var minter = new HashItemMinter(data, catalog, items);
            using var world = new World(minter);
            var inventory = world.Player.Inventory.Inventory;
            var repository = new RejectingInventory();

            // Loot remains QL 1 even on a high roll. Only right-click uses the scaling family.
            Assert.IsTrue(hashes.TryGetCategory("ARVSZJ", out var drops));
            Assert.IsTrue(drops.Contains("TWWC"));
            Assert.IsFalse(drops.Contains("RFOT"));
            Assert.IsTrue(minter.TryMintHighestUpTo("TWWC", 200, ItemSource.Loot, out Item original));
            Assert.AreEqual(low, original.LowId);
            Assert.AreEqual(low, original.HighId);
            Assert.AreEqual(1, original.Quality);
            Assert.IsTrue(inventory.Add(inventory.Offset, original));
            for (int quality = 1; quality <= 200; quality++)
            {
                var (placement, ring) = inventory.Content.Single();
                Assert.AreEqual(quality, ring.Quality);
                Assert.AreEqual(1, ring.StackCount);
                ItemSpell spawn = ring.SpellList[EventType.OnUse].Single(s => s.Is(FunctionType.SpawnItem));
                Assert.IsTrue(spawn.TryReadString(0, out string hash));
                Assert.AreEqual("RFOT", hash);
                Assert.IsTrue(spawn.TryReadInt(1, out int requested));
                Assert.AreEqual(quality + 1, requested);
                ItemRequirement gate = spawn.Requirements.Single();
                Assert.AreEqual(CharacterStat.Treatment, (CharacterStat)gate.StatNumber);
                Assert.AreEqual(Operator.GreaterThan, (Operator)gate.Operator);
                if (quality is 1 or 200)
                {
                    Assert.AreEqual(quality == 1 ? 11 : 1056, gate.Value);
                    ItemSpell wear = ring.SpellList[EventType.OnWear].Single();
                    Assert.IsTrue(wear.TryReadInt(0, out int stat));
                    Assert.AreEqual(CharacterStat.MaxNCU, (CharacterStat)stat);
                    Assert.IsTrue(wear.TryReadInt(1, out int ncu));
                    Assert.AreEqual(quality == 1 ? 1 : 50, ncu);
                }

                world.Player.Stats.Set(CharacterStat.Treatment, gate.Value);
                Assert.IsFalse(ring.Use(world.Player, Slot(placement), repository, items));
                Assert.AreSame(ring, inventory.Content.Single().Value);
                Assert.AreEqual(quality, ids.Calls);

                world.Player.Stats.Set(CharacterStat.Treatment, gate.Value + 1);
                Assert.IsTrue(ring.Use(world.Player, Slot(placement), repository, items));
                Item result = inventory.Content.Single().Value;
                Assert.AreEqual(low, result.LowId);
                Assert.AreEqual(high, result.HighId);
                Assert.AreEqual(Math.Min(200, requested), result.Quality);
                Assert.AreEqual(1, result.StackCount);
                Assert.AreEqual(0, ring.StackCount);
            }
        }

        [TestMethod]
        public void ExplosionOfLightUsesBothActualSummonEffectsAndConsumesTheItem()
        {
            string root = GameDataPaths.ResolveRuntimeRoot();
            var hashes = HashItemCatalog.Parse("""{"GYCO":{"Templates":[274647]},"HVWM":{"Templates":[274649]}}""");
            var data = new StubGameData(hashes, rootPath: root);
            var logger = new StubLogger();
            var catalog = new ItemTemplateCatalog(data, logger);
            var items = new ItemBuilder(catalog, new Ids(), logger);
            var minter = new HashItemMinter(data, catalog, items);
            using var world = new World(minter);
            Item explosion = items.CreateWithNewInstance(274728, 274728, 1, ItemSource.Other);
            var effects = explosion.SpellList[EventType.OnUse].Where(s => s.Is(FunctionType.SpawnItem)).ToArray();
            Assert.AreEqual(2, effects.Length);
            CollectionAssert.AreEquivalent(new[] { "GYCO", "HVWM" }, effects.Select(s => (string)s.Arguments[0]).ToArray());
            Assert.IsTrue(world.Player.Inventory.Inventory.Add(64, explosion));

            Assert.IsTrue(explosion.Use(world.Player, Slot(), new RejectingInventory(), items));
            Item[] results = world.Player.Inventory.Inventory.Content.Values.ToArray();
            Assert.AreEqual(2, results.Length);
            Assert.IsTrue(results.Any(i => i.LowId == 274647 && i.HighId == 274647 && i.Quality == 100));
            Assert.IsTrue(results.Any(i => i.LowId == 274649 && i.HighId == 274649 && i.Quality == 1));
            Assert.AreEqual(0, explosion.StackCount);
        }

        [TestMethod]
        public void SpawnFixedSingleLeafCanExceedRequestedQlWithoutChangingPoolSelection()
        {
            var hashes = HashItemCatalog.Parse("""
                {"FIXD":{"Templates":[1]},"SCAL":{"Templates":[2,3]},
                 "POOL":{"Children":["FIXD","OTHR"]},"OTHR":{"Templates":[4]}}
                """);
            var catalog = new StubCatalog().Add(1, 100).Add(2, 100).Add(3, 200).Add(4, 150);
            var minter = new HashItemMinter(new StubGameData(hashes), catalog, new StubItemBuilder());
            var results = new List<Item>();
            minter.MintHighestUpToSpawns("FIXD", 1, ItemSource.Other, results);
            Assert.AreEqual(1, results.Count);
            Assert.AreEqual((1, 1, 100), (results[0].LowId, results[0].HighId, results[0].Quality));
            results.Clear();
            minter.MintHighestUpToSpawns("SCAL", 1, ItemSource.Other, results);
            minter.MintHighestUpToSpawns("POOL", 1, ItemSource.Other, results);
            minter.MintHighestUpToSpawns("NONE", 1, ItemSource.Other, results);
            Assert.AreEqual(0, results.Count);
            Assert.IsFalse(minter.TryRollHighestUpTo("FIXD", 1, out _, out _, out _));
        }

        [TestMethod]
        public void DetachedQuarantinedShopperDoesNotPinStockOrCloseAnotherShopper()
        {
            using var world = new World();
            Playfield playfield = world.Player.Playfield!;
            world.Player.Stats.Set(CharacterStat.Health, 100);
            var other = TestWorld.CreatePlayer(222);
            other.Playfield = playfield;
            var otherSession = new Session();
            other.Session = otherSession;
            otherSession.BindPlayer(other);
            other.Stats.Set(CharacterStat.Health, 100);

            var (trades, machine) = CreateNativeShop(world);
            Assert.IsTrue(trades.TryOpenShop(world.Player, machine));
            Assert.IsTrue(trades.TryGetSession(world.Player, out TradeSession detachedTrade));
            Assert.IsTrue(trades.TryOpenShop(other, machine));
            Assert.IsTrue(trades.TryGetSession(other, out TradeSession otherTrade));
            Assert.AreEqual(2, machine.Stock.OpenTrades);
            Assert.AreEqual(1000, machine.Stock.Slots.Single().LowId);

            // Logout intentionally skips normal cancellation for quarantined state.
            world.Player.QuarantinePersistence();
            world.Player.Session = null;
            world.Player.Playfield = null;
            var unrelated = (Playfield)RuntimeHelpers.GetUninitializedObject(typeof(Playfield));
            trades.Tick(unrelated, 0);
            Assert.AreEqual(2, machine.Stock.OpenTrades);

            trades.Tick(playfield, 0);
            Assert.IsFalse(trades.TryGetSession(world.Player, out _));
            Assert.IsTrue(trades.TryGetSession(other, out TradeSession active));
            Assert.AreSame(otherTrade, active);
            Assert.AreEqual(1, machine.Stock.OpenTrades);
            trades.Tick(playfield, 0);
            trades.Decline(world.Player, detachedTrade);
            Assert.AreEqual(1, machine.Stock.OpenTrades);
            Assert.AreEqual(1000, machine.Stock.Slots.Single().LowId);

            trades.Cancel(other, "fixture complete");
            Assert.AreEqual(0, machine.Stock.OpenTrades);
        }

        static (TradeService Trades, VendingMachine Machine) CreateNativeShop(World world, ITradePersistence? persistence = null)
        {
            var data = new StubGameData(HashItemCatalog.Parse("""{"TOOL":{"Templates":[1000]}}"""));
            var catalog = new StubCatalog().Add(1000, 1);
            var minter = new HashItemMinter(data, catalog, new StubItemBuilder());
            var trades = new TradeService(new StubLogger(), data, catalog, minter,
                world.Ids, world.Flush, persistence ?? new RejectingTradePersistence());
            var machine = new VendingMachine(new Identity { Type = IdentityType.VendingMachine, Instance = 7 },
                new ItemTemplate
                {
                    Id = 2000,
                    Quality = 1,
                    ShopInventory = [new ShopInventoryEntry { Hash = "TOOL", MinQl = 1, MaxQl = 1, Amount = 1, Chance = 100 }]
                }) { Playfield = world.Player.Playfield };
            return (trades, machine);
        }

        [TestMethod]
        [DataRow(false, "move")]
        [DataRow(true, "move")]
        [DataRow(true, "disconnect")]
        [DataRow(true, "replacement")]
        [DataRow(true, "despawn")]
        public void NativeShopInvalidatesBeforeAcceptOrNextTick(bool merchant, string cause)
        {
            using var world = new World();
            var player = world.Player;
            var field = player.Playfield!;
            player.Stats.Set(CharacterStat.Cash, 10000);
            var persistence = new ShopRecorder();
            var (trades, machine) = CreateNativeShop(world, persistence);
            var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 8 }, new StubItemBuilder())
                { Playfield = field, Position = new Vector3(10, 0, 0) };
            if (merchant)
            {
                npc.AttachShop(machine);
                field.GetRequiredService<DynelRegistry>().Register(npc);
            }
            Dynel anchor = merchant ? npc : machine;
            player.Position = new Vector3(anchor.Position.x + 5 + player.GetCollisionRadius() + anchor.GetCollisionRadius(), 0, 0);
            Assert.AreEqual(5d, player.GetEdgeDistanceTo(anchor), .00001);
            Assert.IsTrue(trades.TryOpenShop(player, machine));
            trades.Tick(field, .05);
            Assert.IsTrue(trades.TryGetSession(player, out var session));
            session.AddShopPick(0);
            var replacement = new Session();
            world.Session.Messages.Clear();
            switch (cause)
            {
                case "move":
                    player.Position = new Vector3(player.Position.x + .1, 0, 0);
                    trades.Handle(player, new TradeMessage { Identity = player.Identity, Action = TradeAction.Accept });
                    break;
                case "disconnect":
                    world.Session.Close();
                    break;
                case "replacement":
                    player.Session = replacement;
                    replacement.BindPlayer(player);
                    break;
                case "despawn":
                    field.GetRequiredService<DynelRegistry>().Unregister(npc.Identity);
                    break;
            }
            Assert.AreEqual(0, persistence.Writes);
            Assert.AreEqual(10000, player.Stats.GetOrZero(CharacterStat.Cash));
            if (cause != "move")
                trades.Tick(field, .05);
            Assert.IsFalse(trades.TryGetSession(player, out _));
            Assert.AreEqual(0, machine.Stock.OpenTrades);
            Assert.IsEmpty(replacement.Messages);
            Assert.AreEqual(cause is "disconnect" or "replacement" ? 0 : 1,
                world.Session.Messages.OfType<TradeMessage>().Count(m => m.Action == TradeAction.Decline));
            Assert.IsFalse(world.Session.Messages.OfType<TradeMessage>().Any(m => m.Action == TradeAction.Complete));
            Assert.IsEmpty(player.Inventory.Inventory.Content);
            if (cause == "move")
            {
                player.Position = anchor.Position;
                Assert.IsTrue(trades.TryOpenShop(player, machine));
                trades.Cancel(player, "fixture complete");
            }
        }

        [TestMethod]
        public void NativeShopWalkAwayReturnsOnlyTheDepartingPlayersOfferOnce()
        {
            using var world = new World();
            var player = world.Player;
            var field = player.Playfield!;
            var (trades, machine) = CreateNativeShop(world);
            var other = TestWorld.CreatePlayer(222);
            var second = new Session();
            other.Playfield = field;
            other.Session = second;
            second.BindPlayer(other);
            Assert.IsTrue(trades.TryOpenShop(player, machine));
            Assert.IsTrue(trades.TryOpenShop(other, machine));
            second.Messages.Clear();
            var item = world.Add(800, 1, 64);
            trades.Handle(player, new TradeMessage { Action = TradeAction.AddItem, Target = player.Identity, Container = Slot() });
            Assert.IsFalse(player.Inventory.Inventory.Content.ContainsKey(64));

            player.Position = new Vector3(20, 0, 0);
            trades.Tick(field, .05);
            trades.Tick(field, .05);
            Assert.IsFalse(trades.TryGetSession(player, out _));
            Assert.AreSame(item, player.Inventory.Inventory.Content.Values.Single());
            Assert.AreEqual(1, world.Session.Messages.OfType<TradeMessage>().Count(m => m.Action == TradeAction.Decline));
            Assert.IsTrue(trades.TryGetSession(other, out _));
            Assert.AreEqual(1, machine.Stock.OpenTrades);
            Assert.IsEmpty(second.Messages);
            trades.Cancel(other, "fixture complete");
        }

        [TestMethod]
        public void SplitPreservesQuantityAndOriginalInstanceAndPublishesOnlyAfterCommit()
        {
            using var w = new World();
            Item original = w.Add(11, 10);
            w.Persistence.BeforeCommit = batch =>
            {
                Assert.AreEqual(10, original.StackCount);
                Assert.AreEqual(1, w.Player.Inventory.Inventory.Content.Count);
                Assert.AreEqual(0, w.Session.Messages.Count);
                Assert.AreEqual(11, batch.Stacks.Single().InstanceId);
                Assert.AreEqual(10, batch.Stacks.Single().ExpectedCount);
                Assert.AreEqual(7, batch.Stacks.Single().FinalCount);
                Assert.AreEqual(3, batch.Inserts.Single().StackCount);
            };
            Assert.IsTrue(w.Actions.TrySplit(w.Player, Slot(), 11, 3));
            Assert.AreSame(original, w.Player.Inventory.Inventory.Content[64]);
            Assert.AreEqual(7, original.StackCount);
            Item split = w.Player.Inventory.Inventory.Content[65];
            Assert.AreNotEqual(original.InstanceId, split.InstanceId);
            Assert.AreEqual(3, split.StackCount);
            Assert.IsTrue(split.IsPersisted);
            Assert.AreEqual(10, w.Player.Inventory.Inventory.Content.Values.Sum(i => i.StackCount));
            Assert.AreEqual(10, w.Persistence.Rows.Values.Sum(r => r.StackCount));
        }

        [DataTestMethod]
        [DataRow(0)] [DataRow(-1)] [DataRow(10)] [DataRow(11)] [DataRow(int.MaxValue)]
        public void SplitRejectsInvalidAmountsWithoutAllocatingOrWriting(int amount)
        {
            using var w = new World(); w.Add(11, 10);
            Assert.IsFalse(w.Actions.TrySplit(w.Player, Slot(), 11, amount));
            Assert.AreEqual(0, w.Persistence.Calls);
            Assert.AreEqual(0, w.Ids.Calls);
        }

        [TestMethod]
        public void SplitRejectsFullDestinationCantSplitLockedAndStaleInstances()
        {
            using var w = new World(); Item item = w.Add(11, 10);
            Assert.IsFalse(w.Actions.TrySplit(w.Player, Slot(), 999, 1));
            Assert.IsFalse(w.Actions.TrySplit(w.Player, Slot(999), 11, 1));
            Assert.IsFalse(w.Actions.TrySplit(w.Player, new Identity { Type = IdentityType.Container, Instance = 11 }, 11, 1));
            item.Locked = true;
            Assert.IsFalse(w.Actions.TrySplit(w.Player, Slot(), 11, 1));
            item.Locked = false;
            item.Definition.Stats[CharacterStat.Can] |= (int)CanFlags.CantSplit;
            Assert.IsFalse(w.Actions.TrySplit(w.Player, Slot(), 11, 1));
            item.Definition.Stats[CharacterStat.Can] = (int)CanFlags.Stackable;
            TestWorld.FillInventory(w.Player);
            Assert.IsFalse(w.Actions.TrySplit(w.Player, Slot(), 11, 1));
            Assert.AreEqual(0, w.Persistence.Calls);
        }

        [TestMethod]
        public void RepeatedValidSlotAddressedSplitNeverCreatesQuantity()
        {
            using var w = new World(); w.Add(11, 10);
            Assert.IsTrue(w.Actions.TrySplit(w.Player, Slot(), 11, 3));
            Assert.IsTrue(w.Actions.TrySplit(w.Player, Slot(), 11, 3));
            Assert.AreEqual(10, w.Player.Inventory.Inventory.Content.Values.Sum(i => i.StackCount));
            Assert.AreEqual(10, w.Persistence.Rows.Values.Sum(r => r.StackCount));
            Assert.IsFalse(w.Actions.TrySplit(w.Player, Slot(), 11, 5));
        }

        [TestMethod]
        public void FailedSplitLeavesBothMemoryAndDurableStateUntouched()
        {
            using var w = new World(); Item item = w.Add(11, 10);
            w.Persistence.Failure = new InvalidOperationException("late statement failure");
            Assert.IsFalse(w.Actions.TrySplit(w.Player, Slot(), 11, 3));
            Assert.AreEqual(10, item.StackCount);
            Assert.AreEqual(1, w.Player.Inventory.Inventory.Content.Count);
            Assert.AreEqual(1, w.Persistence.Rows.Count);
            Assert.AreEqual(10, w.Persistence.Rows[11].StackCount);
            Assert.AreEqual(0, w.Session.Messages.Count);
            w.Flush.HardFlush(w.Player);
        }

        [TestMethod]
        public void UnknownMutationCommitQuarantinesAndNeverRetries()
        {
            using var w = new World(); w.Add(11, 10);
            w.Persistence.Failure = new DatabaseCommitOutcomeUnknownException(new Exception("lost commit reply"));
            Assert.IsFalse(w.Actions.TrySplit(w.Player, Slot(), 11, 3));
            Assert.IsTrue(w.Player.IsPersistenceQuarantined);
            Assert.AreEqual(SessionState.Closed, w.Session.State);
            Assert.IsFalse(w.Actions.TrySplit(w.Player, Slot(), 11, 3));
            Assert.AreEqual(1, w.Persistence.Calls);
            Assert.AreEqual(0, w.Session.Messages.Count);
        }

        [TestMethod]
        public void DeleteRetiresCorrectInstanceBeforeAcknowledgingAndDuplicateIsNoOp()
        {
            using var w = new World(); Item original = w.Add(11, 10);
            w.Add(12, 4, 65);
            var request = new CharacterActionMessage
            {
                Identity = w.Player.Identity, Action = CharacterActionType.DeleteItem, Target = Slot(),
                Parameter1 = original.LowId, Parameter2 = original.HighId
            };
            w.Persistence.BeforeCommit = _ =>
            {
                Assert.AreSame(original, w.Player.Inventory.Inventory.Content[64]);
                Assert.AreEqual(0, w.Session.Messages.Count);
            };
            w.Actions.Handle(w.Player, request);
            Assert.IsFalse(w.Player.Inventory.Inventory.Content.ContainsKey(64));
            Assert.AreEqual((int)IdentityType.None, w.Persistence.Rows[11].ContainerType);
            Assert.AreEqual(11, w.Persistence.Rows[11].ContainerPlacement);
            Assert.AreEqual(12, w.Player.Inventory.Inventory.Content[65].InstanceId);
            var ack = w.Session.Messages.OfType<CharacterActionMessage>().Single();
            Assert.AreEqual(0, ack.Parameter1); Assert.AreEqual(0, ack.Parameter2);
            Assert.AreEqual(request.Target, ack.Target);
            w.Actions.Handle(w.Player, request);
            Assert.AreEqual(1, w.Persistence.Calls);
            Assert.AreEqual(1, w.Session.Messages.Count);
        }

        [TestMethod]
        [DataRow(123, 4)]
        [DataRow(1000, 4)]
        [DataRow(123, 1000)]
        public void DeleteRejectsMismatchedTemplateBeforeCommitOrAcknowledgement(int first, int second)
        {
            using var w = new World();
            Item original = w.Add(11, 10, lowId: 1000);
            var stored = w.Persistence.Rows[11];
            w.Actions.Handle(w.Player, new CharacterActionMessage
            {
                Identity = w.Player.Identity, Action = CharacterActionType.DeleteItem, Target = Slot(),
                Parameter1 = first, Parameter2 = second
            });

            Assert.AreSame(original, w.Player.Inventory.Inventory.Content[64]);
            Assert.AreSame(stored, w.Persistence.Rows[11]);
            Assert.AreEqual(0, w.Persistence.Calls);
            Assert.AreEqual(0, w.Session.Messages.Count);
        }

        [TestMethod]
        public void DeleteRejectsOtherOwnerStaleInstanceAndFailure()
        {
            using var w = new World(); Item item = w.Add(11, 1);
            Player other = TestWorld.CreatePlayer(222); other.Session = new Session();
            Assert.IsFalse(w.Actions.TryDelete(other, Slot(), 11));
            Assert.IsFalse(w.Actions.TryDelete(w.Player, Slot(), 12));
            w.Persistence.Failure = new InvalidOperationException();
            Assert.IsFalse(w.Actions.TryDelete(w.Player, Slot(), 11));
            Assert.AreSame(item, w.Player.Inventory.Inventory.Content[64]);
            w.Flush.HardFlush(w.Player);
        }

        [TestMethod]
        public void NonemptyUnhydratedBagDeleteRollsBackParentAndPreservesChildren()
        {
            using var w = new World(); Item bag = w.Add(11, 1);
            bag.Identity = new Identity { Type = IdentityType.Container, Instance = 11 };
            var child = TestWorld.CreateItem(instanceId: 12);
            w.Persistence.Rows[12] = child.ToRecord(bag.Identity, 0, 1);
            // No backpack page has been hydrated: the durable transaction must reject it.
            Assert.IsFalse(w.Actions.TryDelete(w.Player, Slot(), 11));
            Assert.AreSame(bag, w.Player.Inventory.Inventory.Content[64]);
            Assert.AreEqual((int)IdentityType.Inventory, w.Persistence.Rows[11].ContainerType);
            Assert.AreEqual(11, w.Persistence.Rows[12].ContainerInstance);
            Assert.AreEqual(0, w.Session.Messages.Count);
            w.Flush.HardFlush(w.Player);
        }

        [TestMethod]
        public void EmptyBagDeleteSucceedsButKnownNonemptyBagNeverWrites()
        {
            using var w = new World(); Item bag = w.Add(11, 1);
            bag.Identity = new Identity { Type = IdentityType.Container, Instance = 11 };
            Container content = w.Player.Inventory.GetOrCreateBackpackPage(bag, bag.Identity, Slot());
            content.Add(0, TestWorld.CreateItem(instanceId: 12));
            Assert.IsFalse(w.Actions.TryDelete(w.Player, Slot(), 11));
            Assert.AreEqual(0, w.Persistence.Calls);
            content.Content.Clear();
            Assert.IsTrue(w.Actions.TryDelete(w.Player, Slot(), 11));
            Assert.AreEqual((int)IdentityType.None, w.Persistence.Rows[11].ContainerType);
            Assert.AreEqual(0, w.Player.Inventory.Inventory.Content.Count);
        }

        [TestMethod]
        public void MovePacketCommitsBeforeAckAndRejectsDuplicateSource()
        {
            using var w = new World(); Item item = w.Add(11, 5);
            var moves = new InventoryMoveService(new StubLogger(), w.Flush, w.Actions);
            var message = new ClientMoveItemToInventoryMessage { SourceContainer = Slot(), TargetPlacement = 65 };
            w.Persistence.BeforeCommit = _ => Assert.AreSame(item, w.Player.Inventory.Inventory.Content[64]);
            moves.Handle(w.Player, message);
            Assert.AreSame(item, w.Player.Inventory.Inventory.Content[65]);
            Assert.AreEqual(65, w.Persistence.Rows[11].ContainerPlacement);
            Assert.AreEqual(65, w.Session.Messages.OfType<ContainerAddItemMessage>().Single().TargetPlacement);
            moves.Handle(w.Player, message);
            Assert.AreEqual(1, w.Persistence.Calls);
        }

        [TestMethod]
        public void FailedMoveDoesNotPublishOrLoseOriginalSlot()
        {
            using var w = new World(); Item item = w.Add(11, 5);
            w.Persistence.Failure = new InvalidOperationException();
            new InventoryMoveService(new StubLogger(), w.Flush, w.Actions).Handle(w.Player,
                new ClientMoveItemToInventoryMessage { SourceContainer = Slot(), TargetPlacement = 65 });
            Assert.AreSame(item, w.Player.Inventory.Inventory.Content[64]);
            Assert.IsFalse(w.Player.Inventory.Inventory.Content.ContainsKey(65));
            Assert.AreEqual(0, w.Session.Messages.Count);
            w.Flush.HardFlush(w.Player);
        }

        [TestMethod]
        public void BankToOwnedBackpackKeepsInstanceAndRejectsUnownedDestination()
        {
            using var w = new World(); Item bag = w.Add(21, 1);
            bag.Identity = new Identity { Type = IdentityType.Container, Instance = bag.InstanceId };
            Container backpack = w.Player.Inventory.GetOrCreateBackpackPage(bag, bag.Identity, Slot());
            backpack.IsHydrated = true;
            Item stored = TestWorld.CreateItem(instanceId: 22);
            Container bank = w.Player.Inventory.Bank; bank.IsHydrated = true;
            bank.Add(bank.Offset, stored);
            w.Persistence.Rows[22] = stored.ToRecord(bank.Identity, bank.Offset, 1);
            var moves = new InventoryMoveService(new StubLogger(), w.Flush, w.Actions);
            moves.Handle(w.Player, new ClientContainerAddItemMessage
            {
                Source = new Identity { Type = IdentityType.BankByRef, Instance = bank.Offset },
                Target = new Identity { Type = IdentityType.Container, Instance = 999 }
            });
            Assert.AreEqual(0, w.Persistence.Calls);
            moves.Handle(w.Player, new ClientContainerAddItemMessage
            {
                Source = new Identity { Type = IdentityType.BankByRef, Instance = bank.Offset }, Target = bag.Identity
            });
            Assert.AreSame(stored, backpack.Content[0]);
            Assert.AreEqual(22, w.Persistence.Rows[22].InstanceId);
            Assert.AreEqual(21, w.Persistence.Rows[22].ContainerInstance);
            Assert.AreEqual((int)IdentityType.Container, w.Persistence.Rows[22].ContainerType);
            Assert.AreEqual(0, bank.Content.Count);
            Assert.AreEqual(1, w.Session.Messages.OfType<ContainerAddItemMessage>().Count());
        }

        [TestMethod]
        public void StoredStackCountSurvivesHydrationInsteadOfTemplateDefault()
        {
            var catalog = new StubCatalog().Add(1000, 1);
            catalog.Require(1000).Stats[CharacterStat.MultipleCount] = 50;
            var builder = new ItemBuilder(catalog, new StubLogger());
            var row = new ItemInstanceRecord { InstanceId = 31, ItemType = (int)IdentityType.WeaponInstance, LowId = 1000, HighId = 1000, Quality = 1, StackCount = 7 };
            Assert.IsTrue(builder.TryFromInstanceRecord(row, out Item item));
            Assert.AreEqual(7, item.StackCount);
            Assert.AreEqual(31, item.InstanceId);
            Assert.IsTrue(item.IsPersisted);
            Assert.IsFalse(builder.TryFromInstanceRecord(new ItemInstanceRecord { InstanceId = 32, LowId = 1000, HighId = 1000, Quality = 1, StackCount = 0 }, out _));
        }

        [TestMethod]
        public void DisconnectRejectsMutationAndReconnectRetainsAuthoritativeStack()
        {
            using var w = new World(); w.Add(11, 10);
            w.Session.Close();
            Assert.IsFalse(w.Actions.TrySplit(w.Player, Slot(), 11, 3));
            Assert.AreEqual(0, w.Persistence.Calls);
            w.Session.State = SessionState.InPlay;
            Assert.IsTrue(w.Actions.TrySplit(w.Player, Slot(), 11, 3));
            var builder = new ItemBuilder(new StubCatalog().Add(1000, 1), new StubLogger());
            var reloaded = TestWorld.CreatePlayer(111);
            reloaded.Inventory.Apply(new ZoneEngine_New.Core.Characters.CharacterHydrationResult { Items = w.Persistence.Rows.Values.ToArray() }, 111, builder);
            Assert.AreEqual(10, reloaded.Inventory.Inventory.Content.Values.Sum(i => i.StackCount));
            Assert.AreEqual(7, reloaded.Inventory.Inventory.Content[64].StackCount);
        }

        [TestMethod]
        public void ConsumableUseRunsOnUseSpellsThenSpendsOneCharge()
        {
            using var w = new World();
            Item item = w.Add(11, 2);
            item.Definition.Stats[CharacterStat.Can] |= (int)(CanFlags.Consume | CanFlags.Use);
            w.Player.Stats.Set(CharacterStat.Health, 20);
            w.Player.Stats.Set(CharacterStat.MaxHealth, 100);
            item.SpellList[EventType.OnUse] = new List<ItemSpell>
            {
                new() { FunctionType = (int)FunctionType.Hit, Target = (int)ItemTarget.User,
                    Arguments = new List<object> { (int)CharacterStat.Health, 30 } }
            };
            Assert.IsTrue(w.Use(item));
            Assert.AreEqual(50, w.Player.Stats.GetOrZero(CharacterStat.Health));
            Assert.AreEqual(1, item.StackCount);
            Assert.AreSame(item, w.Player.Inventory.Inventory.Content[64]);
        }

        [TestMethod]
        public void EmptyOnUseSpellListStillAllowsSuccessfulUse()
        {
            using var w = new World();
            Item item = w.Add(11, 2);
            item.Definition.Stats[CharacterStat.Can] |= (int)(CanFlags.Consume | CanFlags.Use);
            item.SpellList.Remove(EventType.OnUse);
            Assert.IsTrue(w.Use(item));
            Assert.AreEqual(1, item.StackCount);
            Assert.AreSame(item, w.Player.Inventory.Inventory.Content[64]);
        }

        [TestMethod]
        public void UnsupportedOnUseAloneDoesNotCountAsExecuted()
        {
            using var w = new World(); Item item = w.Add(11, 1);
            item.SpellList[EventType.OnUse] = new List<ItemSpell>
            {
                new() { FunctionType = int.MaxValue, Target = (int)ItemTarget.User }
            };
            Assert.IsFalse(item.Definition.ExecuteOnUseSpells(w.Player, new RejectingInventory(), new StubItemBuilder()));
            Assert.AreEqual(0, w.Session.Messages.Count);
        }

        [TestMethod]
        public void UnsupportedOperatorAndStandaloneLogicalLinkFailClosedButEmptyBitMaskMatches()
        {
            Assert.IsFalse(ItemTemplate.EvaluateRequirement(100, new ItemRequirement { Operator = int.MaxValue, Value = 1 }));
            Assert.IsFalse(ItemTemplate.EvaluateRequirement(528961, new ItemRequirement { StatNumber = 0, Operator = (int)Operator.And, Value = 0 }));
            Assert.IsTrue(ItemTemplate.EvaluateRequirement(528961, new ItemRequirement { StatNumber = 0, Operator = (int)Operator.BitAnd, Value = 0 }));
        }

        [TestMethod]
        public void SupportedOnUseStillRunsWhenLaterFunctionIsUnhandled()
        {
            using var w = new World(); Item item = w.Add(11, 1);
            item.SpellList[EventType.OnUse] = new List<ItemSpell>
            {
                new() { FunctionType = (int)FunctionType.Set, Target = (int)ItemTarget.User, Arguments = new List<object> { (int)CharacterStat.Cash, 999 } },
                new() { FunctionType = int.MaxValue, Target = (int)ItemTarget.User }
            };
            w.Player.Stats.Set(CharacterStat.Cash, 100);
            Assert.IsTrue(item.Definition.ExecuteOnUseSpells(w.Player, new RejectingInventory(), new StubItemBuilder()));
            Assert.AreEqual(999, w.Player.Stats.GetOrZero(CharacterStat.Cash));
        }

        [TestMethod]
        public void MissionGrantPlanIsPureCapacityCheckedAndPublishedOnce()
        {
            using var w = new World(); Item reward = TestWorld.CreateItem(instanceId: 88, persisted: false);
            Assert.ThrowsExactly<InvalidOperationException>(() => InventoryGrantPlan.TryCreate(w.Player, new[] { reward }, out _));
            lock (w.Player.PersistenceGate)
            {
                Assert.IsTrue(InventoryGrantPlan.TryCreate(w.Player, new[] { reward }, out var plan));
                Assert.AreEqual(0, w.Persistence.Calls);
                Assert.AreEqual(0, w.Player.Inventory.Inventory.Content.Count);
                Assert.AreEqual(88, plan.Rows.Single().InstanceId);
                Assert.AreEqual(w.Player.Identity.Instance, plan.Rows.Single().ContainerInstance);
                // The mission transaction is intentionally owned by the mission DAO, not this planner.
                Assert.IsTrue(plan.PublishAfterCommit());
                Assert.IsFalse(plan.PublishAfterCommit());
            }
            Assert.AreEqual(1, w.Session.Messages.OfType<AddTemplateMessage>().Count());
            TestWorld.FillInventory(w.Player);
            lock (w.Player.PersistenceGate)
                Assert.IsFalse(InventoryGrantPlan.TryCreate(w.Player, new[] { TestWorld.CreateItem(instanceId: 89, persisted: false) }, out _));
        }

        [TestMethod]
        public void MissionGrantCanPublishSilentlyForItsOwnCapturedPacketContract()
        {
            using var w = new World(); Item reward = TestWorld.CreateItem(instanceId: 88, persisted: false);
            lock (w.Player.PersistenceGate)
            {
                Assert.IsTrue(InventoryGrantPlan.TryCreate(w.Player, new[] { reward }, out var plan));
                Assert.IsTrue(plan.PublishAfterCommit(notify: false));
                Assert.IsFalse(plan.PublishAfterCommit());
            }
            Assert.AreSame(reward, w.Player.Inventory.Inventory.Content[64]);
            Assert.IsTrue(reward.IsPersisted);
            Assert.AreEqual(0, w.Session.Messages.Count);
        }

        [TestMethod]
        public void MissionGrantReservationProtectsFirstFreeSlotUntilAbortOrPublication()
        {
            using var w = new World();
            PlayerInventory inventory = w.Player.Inventory;
            Item key = TestWorld.CreateItem(instanceId: 88, persisted: false);
            Item other = TestWorld.CreateItem(instanceId: 89, persisted: false);
            lock (w.Player.PersistenceGate)
            {
                Assert.IsTrue(InventoryGrantPlan.TryCreate(w.Player, [key], out var abandoned));
                Assert.IsTrue(abandoned.TryReserve());
                int slot = abandoned.Rows.Single().ContainerPlacement;
                Assert.AreEqual(-1, inventory.Inventory.FindFreeSlot());
                Assert.IsFalse(inventory.TryResolveTargetSlot(slot, out _, out _, out _));
                Assert.IsFalse(inventory.Inventory.Add(slot, other));
                Assert.IsFalse(InventoryGrantPlan.TryCreate(w.Player, [other], out _));
                Assert.IsFalse(w.Actions.TryCommit(w.Player,
                    [new InventoryRowChange(other, inventory.Inventory.Identity, slot, other.StackCount)],
                    () => true, () => Assert.Fail("The ordinary mutation must not publish into a reserved slot.")));
                Assert.AreEqual(0, w.Persistence.Calls);

                abandoned.ReleaseReservation();
                Assert.AreEqual(slot, inventory.Inventory.FindFreeSlot());
                Assert.IsTrue(InventoryGrantPlan.TryCreate(w.Player, [key], out var accepted));
                Assert.IsTrue(accepted.TryReserve());
                Assert.IsTrue(accepted.ReservationIsValid());
                Assert.IsTrue(accepted.PublishAfterCommit(notify: false));
                Assert.IsFalse(accepted.PublishAfterCommit(notify: false));
                Assert.IsFalse(inventory.Inventory.IsReserved(slot));
                Assert.AreSame(key, inventory.Inventory.Content[slot]);
            }
        }

        [TestMethod]
        public void ResearchCompletionDuringFlushCannotDropProgressBeforePerkIsStored()
        {
            const int researchId = 101;
            var research = new RecordingResearch();
            Player player = TestWorld.CreatePlayer(111);
            using var flush = new InventoryFlushService(new Lazy<PlayfieldManager>(() => throw new InvalidOperationException()),
                research, new StubLogger(), trainedPerks: research, research: research);
            player.TrainedPerks.Add(100);
            player.Research.Set(researchId, 10);
            var item = TestWorld.CreateItem(instanceId: 37, persisted: false);
            player.Inventory.MarkDirty(item, player.Inventory.Inventory, 64);

            // Hold the progress lock to pause the writer at the precise snapshot boundary.
            object progressGate = typeof(ResearchProgress).GetField("_gate", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(player.Research)!;
            Exception? flushFailure = null;
            var writer = new Thread(() =>
            {
                try { flush.HardFlush(player); }
                catch (Exception error) { flushFailure = error; }
            }) { IsBackground = true };
            try
            {
                lock (progressGate)
                {
                    writer.Start();
                    Assert.IsTrue(SpinWait.SpinUntil(
                        () => (writer.ThreadState & ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(5)));
                    player.TrainedPerks.Add(researchId);
                    player.Research.Set(researchId, 0);
                }
            }
            finally
            {
                Assert.IsTrue(writer.Join(TimeSpan.FromSeconds(5)));
            }

            Assert.IsNull(flushFailure);
            Assert.IsNotNull(research.SavedRows);
            Assert.AreEqual(0, research.SavedRows.Count);
            Assert.IsTrue(research.PerksWhenRowsSaved.Contains(researchId),
                "The completed tier must be stored before its research progress row is removed.");
        }

        sealed class RecordingResearch : ITrainedPerkRepository, IResearchRepository, ICharacterCoalesceCommit
        {
            int[] _storedPerks = [];
            public int[] PerksWhenRowsSaved { get; private set; } = [];
            public IReadOnlyList<ResearchProgressRecord>? SavedRows { get; private set; }
            IReadOnlyList<int> ITrainedPerkRepository.GetForCharacter(int characterId) => _storedPerks;
            IReadOnlyList<ResearchProgressRecord> IResearchRepository.GetForCharacter(int characterId) => [];
            public void Persist(IReadOnlyList<ItemInstanceRecord> inserts, IReadOnlyList<ItemLocationUpdate> updates,
                int characterId, IReadOnlyList<int> uploadedNanoIds, IReadOnlyList<ActiveNanoRecord>? activeNanos,
                IReadOnlyList<SkillLockRecord>? skillLocks) { }
            public void Save(int characterId, IReadOnlyList<int> perkIds) => _storedPerks = perkIds.ToArray();
            public void Save(int characterId, IReadOnlyList<ResearchProgressRecord> research)
            {
                PerksWhenRowsSaved = _storedPerks;
                SavedRows = research;
            }
        }
        internal sealed class World : IDisposable
        {
            public readonly Player Player = TestWorld.CreatePlayer(111);
            public readonly Session Session = new();
            public readonly Persistence Persistence = new();
            public readonly Ids Ids = new();
            public readonly InventoryFlushService Flush;
            public readonly InventoryActionService Actions;
            readonly ServiceProvider _services;
            public World(HashItemMinter? minter = null)
            {
                Player.Session = Session; Session.BindPlayer(Player);
                Player.Playfield = (Playfield)RuntimeHelpers.GetUninitializedObject(typeof(Playfield));
                var manager = (PlayfieldManager)RuntimeHelpers.GetUninitializedObject(typeof(PlayfieldManager));
                typeof(PlayfieldManager).GetField("_sync", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(manager, new Lock());
                typeof(PlayfieldManager).GetField("_playersByCharacterId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(manager, new Dictionary<int, Player>());
                Flush = new InventoryFlushService(new Lazy<PlayfieldManager>(() => manager), new Coalesce(), new StubLogger());
                var services = new ServiceCollection()
                    .AddSingleton(new DynelRegistry())
                    .AddSingleton(new PlayfieldLocality(4582, null))
                    .AddSingleton(Flush);
                if (minter != null)
                {
                    services.AddSingleton(minter);
                }
                _services = services.BuildServiceProvider();
                typeof(Playfield).GetField("_serviceProvider", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Player.Playfield, _services);
                Actions = new InventoryActionService(Persistence, Flush, Ids, new StubLogger());
            }
            public bool Use(Item item, int placement = 64)
                => item.Use(Player, Slot(placement), new RejectingInventory(), new StubItemBuilder());
            public Item Add(int id, int count, int slot = 64, int lowId = 1000)
            {
                Item item = TestWorld.CreateItem(instanceId: id, lowId: lowId, highId: lowId);
                item.StackCount = count;
                item.Definition.Stats[CharacterStat.Can] = (int)CanFlags.Stackable;
                Player.Inventory.Inventory.Add(slot, item);
                Persistence.Rows[id] = item.ToRecord(Player.Inventory.Inventory.Identity, slot, count);
                return item;
            }
            public void Dispose() { Flush.Dispose(); _services.Dispose(); }
        }
        internal sealed class Ids : IItemInstanceIdAllocator { int _next = 100; public int Calls; public int Allocate() { Calls++; return _next++; } }
        sealed class Coalesce : ICharacterCoalesceCommit
        {
            public void Persist(IReadOnlyList<ItemInstanceRecord> inserts, IReadOnlyList<ItemLocationUpdate> updates, int characterId, IReadOnlyList<int> uploadedNanoIds, IReadOnlyList<ActiveNanoRecord>? activeNanos, IReadOnlyList<SkillLockRecord>? skillLocks) => throw new InvalidOperationException("No unexpected independent flush.");
        }
        sealed class ShopRecorder : ITradePersistence
        {
            public int Writes { get; private set; }
            public void Persist(TradePersistenceBatch batch) => Writes++;
        }
        sealed class RejectingTradePersistence : ITradePersistence
        {
            public void Persist(TradePersistenceBatch batch) => throw new InvalidOperationException("No shop transaction is expected.");
        }
        internal sealed class Persistence : IInventoryMutationPersistence
        {
            public Dictionary<int, ItemInstanceRecord> Rows = new();
            public Dictionary<int, int> Stats = new();
            public int Calls;
            public Exception? Failure;
            public Exception? AfterCommitFailure;
            public Action<InventoryMutationBatch>? BeforeCommit;
            public void Persist(InventoryMutationBatch batch)
            {
                Calls++; BeforeCommit?.Invoke(batch);
                var next = new Dictionary<int, ItemInstanceRecord>(Rows);
                var nextStats = new Dictionary<int, int>(Stats);
                foreach (ItemInstanceRecord expected in batch.ExpectedSources)
                    if (!next.TryGetValue(expected.InstanceId, out ItemInstanceRecord? actual)
                        || actual.ContainerType != expected.ContainerType || actual.ContainerInstance != expected.ContainerInstance
                        || actual.ContainerPlacement != expected.ContainerPlacement || actual.ItemType != expected.ItemType
                        || actual.LowId != expected.LowId || actual.HighId != expected.HighId || actual.Quality != expected.Quality
                        || actual.StackCount != expected.StackCount || actual.Source != expected.Source)
                        throw new InvalidOperationException("stale shared container source");
                foreach (var row in batch.Inserts) next.Add(row.InstanceId, row);
                foreach (var location in batch.Locations)
                {
                    var row = next[location.InstanceId];
                    next[location.InstanceId] = Copy(row, location.ContainerType, location.ContainerInstance, location.ContainerPlacement, row.StackCount);
                }
                foreach (var stack in batch.Stacks)
                {
                    var row = next[stack.InstanceId];
                    if (row.StackCount != stack.ExpectedCount) throw new InvalidOperationException("stale stack");
                    next[stack.InstanceId] = Copy(row, row.ContainerType, row.ContainerInstance, row.ContainerPlacement, stack.FinalCount);
                }
                foreach (int container in batch.EmptyContainersBeforeRetire)
                    if (next.Values.Any(row => row.ContainerType == (int)IdentityType.Container && row.ContainerInstance == container))
                        throw new InvalidOperationException("nonempty container");
                foreach (StatRecord stat in batch.FinalStats) nextStats[stat.StatId] = stat.StatValue;
                if (Failure != null) throw Failure;
                Rows = next;
                Stats = nextStats;
                if (AfterCommitFailure != null) throw AfterCommitFailure;
            }
            static ItemInstanceRecord Copy(ItemInstanceRecord r, int type, int owner, int placement, int count) => new()
            {
                InstanceId = r.InstanceId, ContainerType = type, ContainerInstance = owner, ContainerPlacement = placement,
                ItemType = r.ItemType, LowId = r.LowId, HighId = r.HighId, Quality = r.Quality, StackCount = count, Source = r.Source
            };
        }
        internal sealed class Session : IZoneSession
        {
            public readonly List<MessageBody> Messages = new();
            public SessionState State { get; set; } = SessionState.InPlay;
            public Player? Player { get; private set; }
            public void BindPlayer(Player player) => Player = player;
            public void UnbindPlayer() => Player = null;
            public bool TransferToPlayfield(Playfield destination, Vector3 landing) => throw new NotSupportedException();
            public void Send(byte[] packet) => throw new NotSupportedException();
            public void Send(Message message) => throw new NotSupportedException();
            public void Send(MessageBody message) => Messages.Add(message);
            public void Send(MessageBody message, int sender, int receiver) => Messages.Add(message);
            public void SendInitiateCompression() => throw new NotSupportedException();
            public void Close() => State = SessionState.Closed;
        }
        sealed class RejectingInventory : IInventoryRepository
        {
            public IReadOnlyList<ItemInstanceRecord> GetCarriedItems(int id) => throw new NotSupportedException();
            public IReadOnlyList<ItemInstanceRecord> GetBankItems(int id) => throw new NotSupportedException();
            public IReadOnlyList<ItemInstanceRecord> GetContainerItems(int id) => throw new NotSupportedException();
            public int LeaseInstanceIdBlock(int count) => throw new NotSupportedException();
            public ItemInstanceRecord Insert(ItemInstanceRecord item) => throw new NotSupportedException();
            public void UpdateLocation(int id, int type, int owner, int placement) => throw new NotSupportedException();
            public void UpdateLocations(IReadOnlyList<ItemLocationUpdate> updates) => throw new NotSupportedException();
            public void PersistNewAndUpdateLocations(IReadOnlyList<ItemInstanceRecord> inserts, IReadOnlyList<ItemLocationUpdate> updates) => throw new NotSupportedException();
        }
    }
}
