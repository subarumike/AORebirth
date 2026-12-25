namespace ZoneEngine_New.Tests;

using System;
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
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;

[TestClass]
[DoNotParallelize]
public sealed class RazorXarkQuestLootTests
{
    static readonly Lazy<GameDataStore> Data = new(() => new GameDataStore(new StubLogger()));
    static readonly Lazy<ItemTemplateCatalog> Templates = new(() => new ItemTemplateCatalog(Data.Value, new StubLogger()));

    [TestMethod]
    [DataRow("RATE", 245117, 246874, 2)]
    [DataRow("XATH", 245121, 246875, 1)]
    public void EveryPlayerEarnedCorpsePublishesThreeQuestItemsAndKeepsRandomizedLoot(
        string hash, int questItem, int mortarItem, int optionalDrops)
    {
        var data = Data.Value;
        var templates = Templates.Value;
        var logger = new StubLogger();
        var items = new ItemBuilder(templates, new StubInstanceIdAllocator(), logger);
        using var world = new TriggerTestWorld(items: items, data: data, templates: templates, playfieldId: 4605);
        var spawns = CreateSpawnService(world, logger, data, items);
        int missItems = CheckKill(hit: false);
        int hitItems = CheckKill(hit: true);
        Assert.AreEqual(optionalDrops, hitItems - missItems,
            "Every other configured chance row can still co-occur with the guaranteed quest loot.");

        int CheckKill(bool hit)
        {
            using var winnerInventory = new InventoryActionTests.World();
            var player = winnerInventory.Player;
            player.Playfield = world.Playfield;
            world.Registry.Register(player);
            try
            {
                var corpse = Kill(spawns, SpawnDragon(spawns, data, hash), player, new LootTicket(hit));
                int slots = corpse.Loot.Content.Count;
                VerifyQuestLoot(world, winnerInventory, corpse, questItem, mortarItem);
                return slots;
            }
            finally
            {
                world.Registry.Unregister(player.Identity);
            }
        }
    }

    [TestMethod]
    [DataRow("RATE")]
    [DataRow("XATH")]
    public void NpcCreditedKillDoesNotGrantTheGuaranteedQuestItems(string hash)
    {
        var data = Data.Value;
        var templates = Templates.Value;
        var logger = new StubLogger();
        var items = new ItemBuilder(templates, new StubInstanceIdAllocator(), logger);
        using var world = new TriggerTestWorld(items: items, data: data, templates: templates, playfieldId: 4605);
        var spawns = CreateSpawnService(world, logger, data, items);
        var dragon = SpawnDragon(spawns, data, hash);
        var attacker = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 87654 }, items)
        {
            Playfield = world.Playfield,
            Position = dragon.Position
        };
        world.Registry.Register(attacker);

        var corpse = Kill(spawns, dragon, attacker, new LootTicket(hit: true));
        Assert.IsFalse(dragon.PlayersEarnedSpoils());
        Assert.AreEqual(Identity.None, corpse.LootWinner);
        Assert.AreEqual(0, corpse.Loot.Content.Count);
    }

    static NpcCharacter SpawnDragon(SpawnService spawns, GameDataStore data, string hash)
    {
        var point = data.GetPlayfieldSpawns(4605).Spawns.Single(row => row.HashText == hash);
        Assert.AreEqual(point.MinLevel, point.MaxLevel);
        Assert.IsTrue(data.TryResolveMobTemplate(hash, point.MinLevel, out var template), hash);
        return spawns.SpawnMob(template,
            new(point.Position[0], point.Position[1], point.Position[2]),
            level: point.MinLevel, spawnHash: hash, attachDefaultBrain: false);
    }

    static Corpse Kill(SpawnService spawns, NpcCharacter dragon, Character attacker, Random random)
    {
        attacker.Position = dragon.Position;
        dragon.WorldKillXpCaptured = true;
        int health = dragon.Stats.GetOrZero(CharacterStat.Health);
        Assert.IsTrue(health > 0);
        Assert.IsTrue(dragon.ApplyDamage(attacker, health, HitType.Normal));
        Assert.IsTrue(dragon.IsDead);
        Corpse corpse = spawns.SpawnCorpse(dragon, random);
        Assert.AreEqual(dragon.Identity, corpse.Owner);
        return corpse;
    }

    static void VerifyQuestLoot(TriggerTestWorld world, InventoryActionTests.World inventory,
        Corpse corpse, int questItem, int mortarItem)
    {
        var questSlots = corpse.Loot.EnumerateSlots().Where(slot => slot.Value.LowId == questItem).ToArray();
        Assert.AreEqual(3, questSlots.Length, "Three independent quest items must be visible on the corpse.");
        Assert.IsTrue(questSlots.All(slot => slot.Value.HighId == questItem && slot.Value.Quality == 1
            && slot.Value.StackCount == 1 && slot.Value.InstanceId > 0 && slot.Value.Source == ItemSource.Loot));
        Assert.AreEqual(3, questSlots.Select(slot => slot.Value.InstanceId).Distinct().Count());
        Assert.AreEqual(1, corpse.Loot.EnumerateSlots().Count(slot => slot.Value.LowId == mortarItem
            && slot.Value.HighId == mortarItem && slot.Value.Quality == 250));

        var player = inventory.Player;
        player.Position = corpse.Position;
        world.Second.Position = corpse.Position;
        Assert.AreEqual(player.Identity, corpse.LootWinner);
        Assert.IsFalse(corpse.TryUse(world.Second));
        inventory.Session.Messages.Clear();

        Assert.IsTrue(corpse.TryUse(player));
        var update = inventory.Session.Messages.OfType<InventoryUpdateMessage>().Single();
        Assert.AreEqual(corpse.Identity, update.BagIdentity);
        Assert.AreEqual(3, update.Entries.Count(entry => entry.LowId == questItem && entry.HighId == questItem
            && entry.Quality == 1 && entry.Unknown1 == 1));

        // The components are Unique. First take moves the existing item; the second copy stays on the corpse.
        var take = new ClientMoveItemToInventoryMessageHandler(new InventoryMoveService(new StubLogger(), inventory.Flush, inventory.Actions));
        int target = player.Inventory.Inventory.Offset;
        int before = inventory.Persistence.Calls;
        void Take(int corpseSlot, int placement) => take.Handle(new ClientMoveItemToInventoryMessage
        {
            Identity = player.Identity,
            SourceContainer = new Identity { Type = IdentityType.Backpack, Instance = (corpse.InventoryHandle << 16) | corpseSlot },
            TargetPlacement = placement
        }, inventory.Session);

        Take(questSlots[0].Key, target);
        Assert.AreSame(questSlots[0].Value, player.Inventory.Inventory.Content[target]);
        Assert.IsTrue(questSlots[0].Value.IsPersisted);
        Take(questSlots[1].Key, target + 1);
        Assert.AreEqual(before + 1, inventory.Persistence.Calls);
        Assert.AreEqual(2, corpse.Loot.EnumerateSlots().Count(slot => slot.Value.LowId == questItem));
        Assert.IsFalse(player.Inventory.Inventory.Content.ContainsKey(target + 1));
        corpse.Close();
    }

    static SpawnService CreateSpawnService(TriggerTestWorld world, StubLogger logger, GameDataStore data, ItemBuilder items)
    {
        world.Playfield.GetRequiredService<WorldSimulationAccess>().Instance = null;
        return new SpawnService(world.Playfield.GetRequiredService<IServiceProvider>(), world.Registry, logger,
            world.Playfield, Unused<PlayfieldManager>(), data, items,
            world.Playfield.GetRequiredService<HashItemMinter>(),
            world.Playfield.GetRequiredService<InventoryFlushService>(), Unused<TradeService>(),
            Unused<CharacterSnapshotService>());
    }

    static T Unused<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    sealed class LootTicket(bool hit) : Random
    {
        // LootableDynel rolls Chance with Next(ChanceOutOf), separately from QL.
        public override int Next(int maxValue) => hit || maxValue == 0 ? 0 : maxValue - 1;

        public override int Next(int minValue, int maxValue)
            => minValue == 1 && maxValue == 101 && !hit ? maxValue - 1 : minValue;
    }
}
