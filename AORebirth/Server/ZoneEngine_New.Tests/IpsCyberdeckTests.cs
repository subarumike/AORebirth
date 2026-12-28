namespace ZoneEngine_New.Tests;

using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Inventory;

[TestClass]
[DoNotParallelize]
public sealed class IpsCyberdeckTests
{
    [TestMethod]
    [DataRow(301623, 1, 50, 1)]
    [DataRow(301624, 2, 100, 2)]
    [DataRow(301626, 3, 150, 4)]
    [DataRow(301627, 4, 200, 8)]
    public void HarbourShopSellsNativeDeckAndEachEligibleBodyCanAttune(int id, int quality, int level, int specialization)
    {
        using var world = new ShadowlandsVendorAmmoTests.MerchantWorld(4575, 0);
        var vendor = world.Vendor("Nano-Technician of IPS");
        Assert.AreEqual(301625, vendor.Shop!.Template.Id);
        world.Player.Stats.Set(CharacterStat.Cash, 10_000_000);
        world.Open(vendor);
        Assert.AreEqual(quality, world.Slots.Single(slot => slot.ItemLowId == id).Quality);
        Assert.AreEqual(quality * 1_000_000, world.Templates.Require(id).Stats[CharacterStat.Value]);
        world.Purchase(vendor, id);
        var bought = world.Player.Inventory.Inventory.Content.Values.Single(item => item.LowId == id);
        Assert.AreEqual(quality, bought.Quality);
        Assert.AreEqual(bought.InstanceId, world.Receipts.Single().Inserts.Single().InstanceId);
        var deck = bought.Definition;
        var minter = new HashItemMinter(RequirementMaskTests.Data, world.Templates, world.Items);
        int profession = 11, expansion = 2, rank = specialization, currentLevel = level;
        int breed = 1, sex = 2;
        int Stat(CharacterStat stat) => stat switch
        {
            CharacterStat.Expansion => expansion,
            CharacterStat.Specialization => rank,
            CharacterStat.Profession => profession,
            CharacterStat.Level => currentLevel,
            CharacterStat.Breed => breed,
            CharacterStat.Sex => sex,
            _ => 0
        };

        currentLevel--;
        Assert.IsFalse(deck.MeetsActionRequirements(Stat, ActionType.ToUse));
        currentLevel++;
        rank = specialization - 1;
        Assert.IsFalse(deck.MeetsActionRequirements(Stat, ActionType.ToUse));
        rank = specialization;
        profession = 1;
        Assert.IsFalse(deck.MeetsActionRequirements(Stat, ActionType.ToUse));
        profession = 11;
        expansion = 0;
        Assert.IsFalse(deck.MeetsActionRequirements(Stat, ActionType.ToUse));
        expansion = 2;
        foreach (var body in new[] { (1, 2), (1, 3), (2, 2), (2, 3), (3, 2), (3, 3), (4, 1) })
        {
            (breed, sex) = body;
            Assert.IsTrue(deck.MeetsActionRequirements(Stat, ActionType.ToUse));
            var effect = deck.SpellList[EventType.OnUse].Single(spell =>
                spell.Is(FunctionType.SpawnItem) && ItemTemplate.MeetsRequirements(spell.Requirements, Stat));
            Assert.IsTrue(effect.TryReadString(0, out string hash));
            Assert.IsTrue(effect.TryReadInt(1, out int desiredQuality));
            var outputs = new System.Collections.Generic.List<Item>();
            minter.MintHighestUpToSpawns(hash, desiredQuality, ItemSource.Other, outputs);
            var result = outputs.Single().Definition;
            Assert.AreEqual(deck.Name.Replace("Unattuned ", ""), result.Name);
            Assert.IsTrue(result.MeetsActionRequirements(Stat, ActionType.ToWield), hash);
        }

        // Exercise an actual purchase through the inventory use queue as well as each native branch.
        var player = world.Player;
        var inventory = player.Inventory.Inventory.Content;
        var slot = new Identity { Type = IdentityType.Inventory, Instance = inventory.Single(p => p.Value == bought).Key };
        var uses = player.Playfield!.GetRequiredService<ItemUseService>();
        player.Stats.Set(CharacterStat.Profession, profession);
        player.Stats.Set(CharacterStat.Breed, breed);
        player.Stats.Set(CharacterStat.Sex, sex);
        player.Stats.Set(CharacterStat.Level, level);
        player.Stats.Set(CharacterStat.Expansion, expansion);
        player.Stats.Set(CharacterStat.Specialization, 0);
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBegin(player, slot, bought));
        Assert.IsTrue(inventory.Values.Contains(bought));
        player.Stats.Set(CharacterStat.Specialization, specialization);
        var start = uses.TryBegin(player, slot, bought);
        Assert.AreNotEqual(ItemUseStart.Rejected, start);
        if (start == ItemUseStart.Started)
            uses.Tick(10);
        Assert.IsFalse(inventory.Values.Contains(bought));
        var attuned = inventory.Values.Single(item => item.Definition.Name == deck.Name.Replace("Unattuned ", ""));
        Assert.IsTrue(attuned.Definition.MeetsActionRequirements(Stat, ActionType.ToWield));
    }
}
