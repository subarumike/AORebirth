namespace ZoneEngine_New.Tests;

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Playfield;
using ItemSource = AORebirth.Enums.ItemSource;

public sealed partial class AdonisCorpseLootTests
{
    static Corpse SurgeonArmor(World world, bool durable)
    {
        var npc = world.Spawn("CEDR", 90);
        world.Player.Position = world.Other.Position = npc.Position;
        var corpse = new Corpse(new Identity { Type = IdentityType.Corpse, Instance = 901 }, npc, RequirementMaskTests.Data);
        var builder = new ItemBuilder(RequirementMaskTests.Catalog, world.Inventory.Ids, new StubLogger());
        if (durable)
        {
            Assert.IsTrue(corpse.Loot.Add(0, builder.Create(268886, 268887, 87, ItemSource.Loot)));
            var saved = corpse.Freeze("CEDR", DateTime.UtcNow) with { Id = 501, Opened = true };
            saved.Items[0].InstanceId = 702;
            saved.Items[0].ContainerInstance = saved.Id;
            corpse = new Corpse(corpse.Identity, saved, RequirementMaskTests.Data, world.Player.Playfield!, builder);
            var armor = corpse.Loot.Content[0];
            world.Inventory.Persistence.Rows.Add(armor.InstanceId, armor.ToRecord(corpse.Loot.Identity, 0, armor.StackCount));
        }
        else
        {
            Assert.IsTrue(corpse.Loot.Add(0, builder.CreateWithNewInstance(268886, 268887, 87, ItemSource.Loot)));
        }
        world.Player.Playfield!.GetRequiredService<DynelRegistry>().Register(corpse);
        Assert.IsTrue(corpse.TryUse(world.Player));
        return corpse;
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void SurgeonArmorFailedTakeAndFourReopensKeepOneInstance(bool durable)
    {
        using var world = new World(RequirementMaskTests.Data, RequirementMaskTests.Catalog, playfield: 625);
        Corpse corpse = SurgeonArmor(world, durable);
        var item = corpse.Loot.Content[0];
        var storage = world.Inventory.Persistence;
        storage.Failure = new InvalidOperationException("rollback");
        world.Take(world.Player, corpse, 0);
        Assert.AreSame(item, corpse.Loot.Content[0]);
        if (durable)
            Assert.AreEqual(corpse.DurableId, storage.Rows[item.InstanceId].ContainerInstance);
        else
            Assert.IsFalse(storage.Rows.ContainsKey(item.InstanceId));
        Assert.IsFalse(world.Player.Inventory.Inventory.Content.ContainsKey(64));
        storage.Failure = null;
        for (int i = 0; i < 4; ++i)
        {
            corpse.Close();
            Assert.IsTrue(corpse.TryUse(world.Player));
            world.Take(world.Player, corpse, 0, 64 + i);
        }
        Assert.AreEqual(2, storage.Calls);
        Assert.AreEqual(1, storage.Rows.Count);
        Assert.AreEqual(world.Player.Identity.Instance, storage.Rows[item.InstanceId].ContainerInstance);
        Assert.AreSame(item, world.Player.Inventory.Inventory.Content[64]);
        Assert.AreEqual(0, corpse.Loot.Content.Count);
    }

    [TestMethod]
    [DataRow("closed", false)]
    [DataRow("closed", true)]
    [DataRow("another", false)]
    [DataRow("another", true)]
    [DataRow("released", false)]
    [DataRow("released", true)]
    [DataRow("open", false)]
    [DataRow("open", true)]
    public void SurgeonArmorPendingEquipRequiresCurrentLootWindow(string window, bool durable)
    {
        using var world = new World(RequirementMaskTests.Data, RequirementMaskTests.Catalog, playfield: 625);
        var player = world.Player;
        Corpse corpse = SurgeonArmor(world, durable);
        var item = corpse.Loot.Content[0];
        var moves = player.Playfield!.GetRequiredService<InventoryMoveService>();
        int slot = player.Inventory.Social.Offset + (int)AORebirth.Enums.ArmorSlots.Chest - 1;
        moves.Handle(player, new ClientMoveItemToInventoryMessage
        {
            SourceContainer = new Identity { Type = IdentityType.Backpack, Instance = corpse.InventoryHandle << 16 },
            TargetPlacement = slot
        });
        Assert.IsTrue(moves.HasPending(player.Identity.Instance));
        if (window is "closed" or "another")
            corpse.Close();
        if (window == "another")
            Assert.IsTrue(corpse.TryUse(world.Other));
        if (window == "released")
            corpse.ReleaseClientHandles();

        moves.Tick(player.Playfield!, deltaTime: 60);
        Assert.IsFalse(moves.HasPending(player.Identity.Instance));
        Assert.IsFalse(item.Locked);
        if (window == "open")
        {
            Assert.AreEqual(1, world.Inventory.Persistence.Calls);
            Assert.AreSame(item, player.Inventory.Social.Content[slot]);
            Assert.AreEqual(0, corpse.Loot.Content.Count);
            return;
        }
        Assert.AreEqual(0, world.Inventory.Persistence.Calls);
        Assert.AreSame(item, corpse.Loot.Content[0]);
        Assert.IsFalse(player.Inventory.Social.Content.ContainsKey(slot));
        if (window == "another")
        {
            world.Take(world.Other, corpse, 0);
            Assert.AreSame(item, world.Other.Inventory.Inventory.Content[64]);
            Assert.AreEqual(world.Other.Identity.Instance, world.Inventory.Persistence.Rows[item.InstanceId].ContainerInstance);
        }
    }
}
