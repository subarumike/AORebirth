namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Playfield;

public sealed partial class SelectedSummonTests
{
    [TestMethod]
    [DataRow(224403, 224390)]
    [DataRow(224405, 224392)]
    [DataRow(224408, 224393)]
    [DataRow(224410, 224394)]
    [DataRow(224412, 224395)]
    [DataRow(224414, 224396)]
    [DataRow(224416, 224397)]
    [DataRow(224418, 224398)]
    [DataRow(224420, 224399)]
    [DataRow(224422, 224400)]
    [DataRow(273349, 273350)]
    public void ShadowwebSpinnerCastWearMoveAndExpire(int nano, int expected)
    {
        using var world = new World();
        var start = DateTime.UtcNow;
        var (field, player, slot) = CastInventoryNano(world, nano, Profession.Fixer, fixer =>
        {
            var stats = fixer.Stats;
            stats.Set(CharacterStat.BiologicalMetamorphosis, 2000);
            stats.Set(CharacterStat.MaterialMetamorphosis, 2000);
            stats.Set(CharacterStat.Agility, 1200);
            stats.Set(CharacterStat.Sense, 1200);
        });
        var inv = player.Inventory;
        Assert.IsTrue(inv.TryGetUseItem(slot, out Item item), world.LastError);
        Assert.AreEqual(expected, item.HighId);
        Assert.AreEqual(1, item.Quality);
        Assert.IsTrue(item.InstanceId > 0);
        Assert.IsTrue(item.IsTimedArmor);
        Assert.IsTrue(inv.IsLockedForTransfer(item));
        DateTime deadline = item.InventoryExpiryUtc!.Value;
        Assert.IsTrue(deadline >= start.AddHours(6) && deadline <= DateTime.UtcNow.AddHours(6));
        var moves = field.GetRequiredService<InventoryMoveService>();
        int back = inv.Armor.Offset + (int)ArmorSlots.Back - 1;
        void Finish() => world.Fixture.Owner(field, () => moves.Tick(field, 60));
        void CheckMods(bool worn)
        {
            Assert.AreEqual(20, item.WearSpells.Count);
            foreach (var modifier in item.WearSpells)
            {
                Assert.IsTrue(modifier.TryReadInt(0, out int stat));
                Assert.IsTrue(modifier.TryReadInt(1, out int amount));
                Assert.AreEqual(worn ? amount : 0, player.Stats.GetOrZero((CharacterStat)stat, StatDetail.Bonus),
                    $"{item.Name} stat {(CharacterStat)stat}");
            }
        }

        player.Stats.Set(CharacterStat.Agility, 1);
        world.Use(field, player, slot, player.Identity);
        Finish();
        Assert.AreSame(item, inv.Inventory.Content[slot.Instance]);
        Assert.IsFalse(inv.Armor.Content.ContainsKey(back));
        player.Stats.Set(CharacterStat.Agility, 1200);
        world.Inventory.Refuse = true;
        world.Use(field, player, slot, player.Identity);
        Finish();
        Assert.AreSame(item, inv.Inventory.Content[slot.Instance]);
        Assert.IsFalse(inv.Armor.Content.ContainsKey(back));
        Assert.AreEqual(deadline, item.InventoryExpiryUtc);
        world.Inventory.Refuse = false;
        world.Use(field, player, slot, player.Identity);
        Finish();
        Assert.IsTrue(inv.Armor.Content.TryGetValue(back, out var equipped), $"Equip {item.Name} {world.LastError}");
        Assert.AreSame(item, equipped);
        Assert.IsFalse(inv.Inventory.Content.ContainsKey(slot.Instance));
        Assert.AreEqual(IdentityType.ArmorPage, world.Inventory.Items[item.InstanceId].Type);
        CheckMods(true);

        world.Use(field, player, new Identity { Type = IdentityType.ArmorPage, Instance = back }, player.Identity);
        Finish();
        Assert.AreSame(item, inv.Inventory.Content[slot.Instance]);
        CheckMods(false);
        world.Fixture.Owner(field, () => new ClientMoveItemToInventoryMessageHandler(moves).Handle(
            new ClientMoveItemToInventoryMessage { Identity = player.Identity, SourceContainer = slot, TargetPlacement = back },
            player.Session!));
        Finish();
        Assert.AreSame(item, inv.Armor.Content[back]);
        Assert.AreEqual(deadline, item.InventoryExpiryUtc);
        CheckMods(true);
        world.Fixture.Owner(field, () =>
        {
            inv.ExpireTemporaryItems(player, deadline.AddTicks(-1));
            Assert.AreSame(item, inv.Armor.Content[back]);
            inv.ExpireTemporaryItems(player, deadline);
            inv.ExpireTemporaryItems(player, deadline.AddSeconds(1));
        });
        Assert.IsFalse(inv.Armor.Content.ContainsKey(back));
        Assert.IsFalse(inv.Inventory.Content.ContainsKey(slot.Instance));
        CheckMods(false);
    }
}
