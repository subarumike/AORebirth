namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;

[TestClass]
[DoNotParallelize]
public sealed class MerlinArmorLootTests
{
    static readonly Lazy<GameDataStore> Data = new(() => new GameDataStore(new StubLogger()));
    static readonly Lazy<ItemTemplateCatalog> Templates = new(() => new ItemTemplateCatalog(Data.Value, new StubLogger()));

    [TestMethod]
    [DataRow(245854, "Vest of Torpid Sunrays", false)]
    [DataRow(245855, "Armplates of Meteorite Assembly", false)]
    [DataRow(245856, "Gauntlets of Star Confabulation", false)]
    [DataRow(245857, "Boots of Stolen Comet Speed", false)]
    [DataRow(245858, "Shoulderpads of Asteroid Calling", false)]
    [DataRow(245859, "Moon Watcher Helmet", false)]
    [DataRow(245860, "Overcoat of the Firmament", false)]
    [DataRow(260684, "Overcoat of the Firmament", true)]
    [DataRow(260685, "Shoulderpads of Asteroid Calling", true)]
    public void OriginalMerlinTemplatesPreserveTradeAndGroundDropFlags(int id, string name, bool noDrop)
    {
        ItemTemplate template = Templates.Value.Require(id);
        Assert.AreEqual(name, template.Name);
        Assert.AreEqual(250, template.Quality);
        Assert.AreEqual(unchecked((int)(noDrop ? 0xC4000021 : 0xC0000021)), template.Flags);

        using var world = new TriggerTestWorld();
        using var inventory = new InventoryActionTests.World();
        var builder = new ItemBuilder(Templates.Value, inventory.Ids, new StubLogger());
        Item item = builder.CreateWithNewInstance(id, id, 250, ItemSource.Loot);
        Assert.IsTrue(world.First.Inventory.Inventory.Add(64, item));

        var trades = CreateTrade(inventory, builder, new TradeWrites());
        IssueTrade(trades, world.First, TradeAction.Open, world.Second.Identity);
        IssueTrade(trades, world.First, TradeAction.AddItem, world.First.Identity, Slot(64));
        if (noDrop)
        {
            Assert.AreSame(item, world.First.Inventory.Inventory.Content[64]);
            AssertFeedback(world, "Feedback_NoDropItemCantBeTraded");
        }
        else
        {
            Assert.IsFalse(world.First.Inventory.Inventory.Content.ContainsKey(64));
        }
        IssueTrade(trades, world.First, TradeAction.Decline, world.Second.Identity);

        // Ground placement is a separate flag in the original client and these pieces lack it.
        Assert.AreSame(item, world.First.Inventory.Inventory.Content[64]);
        Assert.IsFalse(WorldItemTransfers.TryDrop(world.First, Slot(64), world.First.Position, inventory.Actions, null));
        AssertFeedback(world, "Feedback_ItemCantBeDroppedAtThatLocation");
        Assert.AreSame(item, world.First.Inventory.Inventory.Content[64]);
        Assert.AreEqual(0, inventory.Persistence.Calls);
    }

    [TestMethod]
    [DataRow(245858)]
    [DataRow(245860)]
    public void IshamLootPublishesOneTradableIdentityAndTransfersTheSameItem(int templateId)
    {
        const int playfield = 4605;
        const int level = 215;
        const string spawnHash = "GAHS";
        const string armorLoot = "LBOI";
        var data = Data.Value;
        var logger = new StubLogger();
        using var inventory = new InventoryActionTests.World();
        var builder = new ItemBuilder(Templates.Value, inventory.Ids, logger);
        var oldCatalog = data.LoadedHashItems;
        var tickets = new LootCategoryTicket();
        data.InstallHashItems(HashItemCatalog.Parse(File.ReadAllText(data.HashItemsPath), tickets));
        try
        {
            using var world = new TriggerTestWorld(items: builder, data: data, templates: Templates.Value, playfieldId: playfield);
            world.Playfield.GetRequiredService<WorldSimulationAccess>().Instance = null;
            var minter = world.Playfield.GetRequiredService<HashItemMinter>();
            var spawns = new SpawnService(world.Playfield.GetRequiredService<IServiceProvider>(), world.Registry, logger,
                world.Playfield, Unused<PlayfieldManager>(), data, builder, minter, inventory.Flush,
                Unused<TradeService>(), Unused<CharacterSnapshotService>());

            var placement = data.GetPlayfieldSpawns(playfield).Spawns.First(point =>
                point.HashText == spawnHash && point.MinLevel <= level && level <= point.MaxLevel);
            Assert.IsTrue(data.TryResolveMobTemplate(spawnHash, level, out var template));
            int variance = template.ItemTable.Single(row => row.Hash == armorLoot).LevelMod;
            var (min, max) = LootableDynel.QualityWindow(level, variance);
            var rolled = new List<(int LowId, int HighId, int Quality)>();
            Assert.IsTrue(minter.TryGetChildHashes(armorLoot, out var children));
            for (int i = 0; i < children.Count; i++)
            {
                tickets.Index = i;
                rolled.Clear();
                minter.RollSpawnIds(armorLoot, min, max, min, rolled);
                if (rolled.Any(drop => drop.LowId == templateId))
                    break;
            }
            Assert.IsTrue(rolled.Any(drop => drop.LowId == templateId));

            NpcCharacter npc = spawns.SpawnMob(template,
                new(placement.Position[0], placement.Position[1], placement.Position[2]),
                level: level, spawnHash: spawnHash, attachDefaultBrain: false);
            Player owner = world.First;
            owner.Position = world.Second.Position = npc.Position;
            npc.WorldKillXpCaptured = true;
            Assert.IsTrue(npc.ApplyDamage(owner, npc.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
            Assert.IsTrue(npc.PlayersEarnedSpoils());
            Corpse corpse = spawns.SpawnCorpse(npc, new FirstLootTicket());
            Assert.AreEqual(owner.Identity, corpse.LootWinner);
            Assert.IsFalse(corpse.TryUse(world.Second));
            Assert.IsTrue(corpse.TryUse(owner));

            var slot = corpse.Loot.EnumerateSlots().Single(entry => entry.Value.LowId == templateId);
            Item armor = slot.Value;
            var packet = world.FirstSession.Sent.OfType<InventoryUpdateMessage>().Single();
            ReadInventoryTemplatePair(packet, owner.Identity.Instance, slot.Key, templateId);

            var moves = new InventoryMoveService(logger, inventory.Flush, inventory.Actions);
            moves.Handle(owner, new ClientMoveItemToInventoryMessage
            {
                SourceContainer = EncodedSlot(corpse.InventoryHandle, slot.Key),
                TargetPlacement = 64
            });
            Assert.IsFalse(corpse.Loot.Content.ContainsKey(slot.Key));
            Assert.AreSame(armor, owner.Inventory.Inventory.Content[64]);
            ItemInstanceRecord carried = inventory.Persistence.Rows[armor.InstanceId];
            Assert.AreEqual((templateId, templateId, owner.Identity.Instance), (carried.LowId, carried.HighId, carried.ContainerInstance));
            Assert.IsTrue(builder.TryFromInstanceRecord(carried, out var reloaded));
            Assert.AreEqual((armor.InstanceId, armor.LowId, armor.HighId), (reloaded.InstanceId, reloaded.LowId, reloaded.HighId));
            corpse.Close();

            var backpack = TestWorld.CreateItem(instanceId: 900);
            backpack.Identity = new Identity { Type = IdentityType.Container, Instance = backpack.InstanceId };
            Assert.IsTrue(owner.Inventory.Inventory.Add(65, backpack));
            inventory.Persistence.Rows[backpack.InstanceId] = backpack.ToRecord(owner.Inventory.Inventory.Identity, 65, 1);
            Container bag = owner.Inventory.GetOrCreateBackpackPage(backpack, backpack.Identity, Slot(65));
            bag.IsHydrated = true;
            bag.InventoryHandle = owner.Inventory.AllocateClientContainerHandle();
            owner.Inventory.RegisterBackpackHandle(bag.InventoryHandle, bag.Identity);
            moves.Handle(owner, new ClientContainerAddItemMessage { Source = Slot(64), Target = backpack.Identity });
            Assert.AreSame(armor, bag.Content[0]);
            Assert.AreEqual(backpack.InstanceId, inventory.Persistence.Rows[armor.InstanceId].ContainerInstance);
            moves.Handle(owner, new ClientMoveItemToInventoryMessage
            {
                SourceContainer = EncodedSlot(bag.InventoryHandle, 0),
                TargetPlacement = 64
            });
            Assert.AreSame(armor, owner.Inventory.Inventory.Content[64]);
            Assert.AreEqual(owner.Identity.Instance, inventory.Persistence.Rows[armor.InstanceId].ContainerInstance);

            var writes = new TradeWrites();
            var trades = CreateTrade(inventory, builder, writes);
            IssueTrade(trades, owner, TradeAction.Open, world.Second.Identity);
            IssueTrade(trades, owner, TradeAction.AddItem, owner.Identity, Slot(64));
            CompleteTrade(trades, owner, world.Second);
            Assert.AreSame(armor, world.Second.Inventory.Inventory.Content[64]);
            Assert.IsFalse(owner.Inventory.Inventory.Content.ContainsKey(64));
            ItemLocationUpdate transfer = writes.Batches.Single().Updates.Single(row => row.InstanceId == armor.InstanceId);
            Assert.AreEqual(((int)IdentityType.Inventory, world.Second.Identity.Instance, 64),
                (transfer.ContainerType, transfer.ContainerInstance, transfer.ContainerPlacement));
            Assert.IsTrue(world.SecondSession.Sent.OfType<TradeMessage>().Any(message => message.Action == TradeAction.Complete));
        }
        finally
        {
            data.InstallHashItems(oldCatalog);
        }
    }

    [TestMethod]
    [DataRow(245858, 260685)]
    [DataRow(245860, 260684)]
    public void PreviouslyLootedMixedPairHydratesAndTradesWithTheOriginalDurableIdentity(int tradableId, int noDropId)
    {
        using var world = new TriggerTestWorld();
        using var inventory = new InventoryActionTests.World();
        var builder = new ItemBuilder(Templates.Value, inventory.Ids, new StubLogger());
        Player owner = world.First;
        Player partner = world.Second;
        Item original = builder.Create(tradableId, noDropId, 250, ItemSource.Loot, instanceId: 701);
        ItemInstanceRecord stored = original.ToRecord(owner.Inventory.Inventory.Identity, 64, 1);
        owner.Inventory.Apply(new CharacterHydrationResult { Items = [stored] }, owner.Identity.Instance, builder);

        Item repaired = owner.Inventory.Inventory.Content[64];
        Assert.IsTrue(repaired.IsPersisted);
        Assert.AreEqual((original.InstanceId, original.Identity, original.Quality, original.StackCount, original.Source),
            (repaired.InstanceId, repaired.Identity, repaired.Quality, repaired.StackCount, repaired.Source));
        ReadInventoryTemplatePair(owner.Inventory.BuildCarriedInventoryUpdate(owner.Identity), owner.Identity.Instance, 64, tradableId);
        ItemInstanceRecord before = repaired.ToRecord(owner.Inventory.Inventory.Identity, 64, repaired.StackCount);
        Assert.AreEqual((stored.InstanceId, stored.ContainerInstance, stored.LowId, stored.HighId),
            (before.InstanceId, before.ContainerInstance, before.LowId, before.HighId));

        var writes = new TradeWrites();
        var trade = CreateTrade(inventory, builder, writes);
        IssueTrade(trade, owner, TradeAction.Open, partner.Identity);
        IssueTrade(trade, owner, TradeAction.AddItem, owner.Identity, Slot(64));
        TemplateActionMessage render = world.SecondSession.Sent.OfType<TemplateActionMessage>()
            .Single(message => message.Action == TemplateActionType.TradeRender);
        Assert.AreEqual((tradableId, tradableId), (render.ItemLowId, render.ItemHighId));
        CompleteTrade(trade, owner, partner);
        Assert.IsFalse(owner.Inventory.Inventory.Content.ContainsKey(64));
        Assert.AreSame(repaired, partner.Inventory.Inventory.Content[64]);
        var batch = writes.Batches.Single();
        Assert.AreEqual(0, batch.Inserts.Count);
        ItemLocationUpdate update = batch.Updates.Single();
        Assert.AreEqual((stored.InstanceId, partner.Identity.Instance, 64),
            (update.InstanceId, update.ContainerInstance, update.ContainerPlacement));

        ItemInstanceRecord after = repaired.ToRecord(partner.Inventory.Inventory.Identity, 64, repaired.StackCount);
        Assert.AreEqual((stored.InstanceId, partner.Identity.Instance, stored.LowId, stored.HighId),
            (after.InstanceId, after.ContainerInstance, after.LowId, after.HighId));
        partner.Inventory.Apply(new CharacterHydrationResult { Items = [after] }, partner.Identity.Instance, builder);
        ReadInventoryTemplatePair(partner.Inventory.BuildCarriedInventoryUpdate(partner.Identity), partner.Identity.Instance, 64, tradableId);
    }

    [TestMethod]
    [DataRow(245858, 260685, 250, ItemSource.Other)]
    [DataRow(245860, 260684, 249, ItemSource.Loot)]
    [DataRow(260684, 245860, 250, ItemSource.Loot)]
    [DataRow(260685, 260685, 250, ItemSource.Loot)]
    [DataRow(260684, 260684, 250, ItemSource.Loot)]
    public void PersistedNormalizationOnlyMatchesTheAuthoredLootPairAtItsOriginalQuality(
        int lowId, int highId, int quality, ItemSource source)
    {
        var builder = new ItemBuilder(Templates.Value, new StubLogger());
        var row = new ItemInstanceRecord
        {
            InstanceId = 702,
            LowId = lowId,
            HighId = highId,
            Quality = quality,
            StackCount = 1,
            Source = source
        };
        Assert.IsTrue(builder.TryFromInstanceRecord(row, out Item item));
        Assert.AreEqual((lowId, highId), (item.LowId, item.HighId));
        Assert.AreEqual(Templates.Value.Require(lowId).Flags, item.Flags);
    }

    static void ReadInventoryTemplatePair(InventoryUpdateMessage packet, int receiver, int slot, int templateId)
    {
        byte[] frame = new ZoneMessageCodec().Serialize(packet, sender: 0, receiver: receiver);
        int Word(int offset) => BinaryPrimitives.ReadInt32BigEndian(frame.AsSpan(offset, 4));
        Assert.AreEqual((int)N3MessageType.InventoryUpdate, Word(16));
        int count = Word(37) / 1009 - 1;
        Assert.AreEqual(packet.Entries.Length, count);
        int entry = Enumerable.Range(0, count).Select(index => 41 + 32 * index).Single(offset => Word(offset) == slot);
        Assert.AreEqual((templateId, templateId, 250), (Word(entry + 16), Word(entry + 20), Word(entry + 24)));
    }

    static TradeService CreateTrade(InventoryActionTests.World inventory, IItemBuilder items, TradeWrites writes)
    {
        var logger = new StubLogger();
        return new TradeService(logger, Data.Value, Templates.Value, new HashItemMinter(Data.Value, Templates.Value, items),
            inventory.Ids, inventory.Flush, writes);
    }

    static void CompleteTrade(TradeService trade, Player first, Player second)
    {
        IssueTrade(trade, first, TradeAction.Confirm, second.Identity);
        IssueTrade(trade, second, TradeAction.Confirm, first.Identity);
        IssueTrade(trade, first, TradeAction.Accept, second.Identity);
        IssueTrade(trade, second, TradeAction.Accept, first.Identity);
    }

    static void IssueTrade(TradeService trades, Player player, TradeAction action, Identity target, Identity container = default)
        => trades.Handle(player, new TradeMessage { Identity = player.Identity, Action = action, Target = target, Container = container });

    static void AssertFeedback(TriggerTestWorld world, string key)
        => Assert.IsTrue(world.FirstSession.Sent.OfType<FeedbackMessage>().Any(message =>
            message.CategoryId == ClientFeedback.CategoryId && message.MessageId == (int)ClientFeedback.ElfHash(key)), key);

    static Identity Slot(int index) => new() { Type = IdentityType.Inventory, Instance = index };
    static Identity EncodedSlot(int handle, int index) => new() { Type = IdentityType.Backpack, Instance = handle << 16 | index };
    static T Unused<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    sealed class LootCategoryTicket : Random
    {
        public int Index { get; set; }

        public override int Next(int maxValue) => Math.Min(Index, maxValue - 1);
    }

    sealed class FirstLootTicket : Random
    {
        // Chance uses Next(denominator), while the independent QL roll uses two bounds.
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }

    sealed class TradeWrites : ITradePersistence
    {
        public List<TradePersistenceBatch> Batches { get; } = new();

        public void Persist(TradePersistenceBatch batch) => Batches.Add(batch);
    }
}
