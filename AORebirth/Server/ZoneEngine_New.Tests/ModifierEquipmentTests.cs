namespace ZoneEngine_New.Tests;

using System;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using World = ZoneEngine_New.Tests.InventoryActionTests.World;

[TestClass]
public sealed class ModifierEquipmentTests
{
    static readonly Lazy<ItemBuilder> Items = new(() => new ItemBuilder(RequirementMaskTests.Catalog, new StubLogger()));

    [TestMethod]
    [DataRow(85603, 200, 270, 218, 109)]
    [DataRow(85604, 1, 5, 1, 1)]
    public void LinksGlovesStackOnEquipButReplaceTheSameColdAcCellWhenOverEquipped(
        int id, int quality, int reducedPsychic, int amount, int scaled)
    {
        using var world = new World();
        var player = world.Player;
        var armor = player.Inventory.Armor;
        int hands = armor.Offset + (int)ArmorSlots.Hands - 1;
        var gloves = Items.Value.Create(id, id, quality, ItemSource.Command, instanceId: 101);
        player.Stats.Set(CharacterStat.Stamina, 600);
        player.Stats.Set(CharacterStat.Psychic, 600);
        Assert.IsTrue(armor.Add(hands, gloves));
        Check(0, amount * 2, amount);

        // Both ColdAC and the single MeleeAC row have the same magnitude.
        // At QL 1 the 50% deduction truncates to zero on each authored +1.
        player.Stats.Set(CharacterStat.Psychic, reducedPsychic);
        Check(2, scaled, scaled);
        Check(2, scaled, scaled);

        Assert.AreSame(gloves, armor.Remove(hands));
        player.RebaseStats();
        Assert.AreEqual(0, Bonus(CharacterStat.ColdAC));
        Assert.AreEqual(0, Bonus(CharacterStat.MeleeAC));

        player.Stats.Set(CharacterStat.Psychic, 600);
        Assert.IsTrue(armor.Add(hands, gloves));
        Check(0, amount * 2, amount);

        int Bonus(CharacterStat stat) => player.Stats.GetOrZero(stat, StatDetail.Bonus);

        void Check(int tier, int cold, int melee)
        {
            player.RebaseStats();
            Assert.AreEqual(tier, gloves.OverEquipLevel);
            Assert.AreEqual(cold, Bonus(CharacterStat.ColdAC));
            Assert.AreEqual(melee, Bonus(CharacterStat.MeleeAC));
        }
    }

    [TestMethod]
    public void LastAuthoredReplacementWinsWithinOneSourceOnly()
    {
        var shirt = Items.Value.Create(305963, 305963, 1, ItemSource.Command);
        var gloves = Items.Value.Create(85603, 85603, 200, ItemSource.Command);
        var stats = new StatCollection();
        WearBonusApplier.ApplyItem(shirt, false, stats, overEquipLevel: 0);
        Assert.AreEqual(4000, stats.GetOrZero(CharacterStat.FireAC)); // +2500 then +1500

        stats.ClearBonuses();
        WearBonusApplier.ApplyItem(gloves, false, stats, overEquipLevel: 2);
        WearBonusApplier.ApplyItem(shirt, false, stats, overEquipLevel: 2);
        Assert.AreEqual(750, stats.GetOrZero(CharacterStat.FireAC));
        Assert.AreEqual(109 + 1250, stats.GetOrZero(CharacterStat.ColdAC));
    }

    [TestMethod]
    [DataRow(200, 100)]
    [DataRow(201, 250)]
    public void MutuallyExclusiveRowsKeepTheAdmittedNanoResistBonus(int level, int expected)
    {
        var ring = Items.Value.Create(231234, 231234, 1, ItemSource.Command);
        var stats = new StatCollection();
        stats.Set(CharacterStat.Level, level);
        WearBonusApplier.ApplyItem(ring, false, stats, overEquipLevel: 2);
        Assert.AreEqual(expected, stats.GetOrZero(CharacterStat.NanoAC));
        Assert.AreEqual(100, stats.GetOrZero(CharacterStat.RunSpeed)); // not penalised
    }
}
