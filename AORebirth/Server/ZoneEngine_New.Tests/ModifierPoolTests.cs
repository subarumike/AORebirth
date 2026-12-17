namespace ZoneEngine_New.Tests;

using System;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;

[TestClass]
public sealed class ModifierPoolTests
{
    static readonly DateTime Now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    static TriggerTestWorld World() => new(
        items: new ItemBuilder(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger()),
        data: RequirementMaskTests.Data, templates: RequirementMaskTests.Catalog);

    static Buff Apply(Player player, int id)
    {
        var nano = NanoSpell.From(RequirementMaskTests.Catalog.Require(id));
        Assert.AreEqual(BuffApplyDecision.Apply, player.TryApplyBuff(nano, player.Identity, Now, out var buff, out _));
        player.RebaseStats();
        return buff!;
    }

    static void Remove(Player player, Buff buff, BuffRemovalReason reason)
    {
        Assert.AreEqual(BuffRemovalOutcome.Removed, player.TryRemoveBuff(buff.Id, reason, out var removed));
        Assert.AreSame(buff, removed);
        player.RebaseStats();
    }

    [TestMethod]
    [DataRow(161497, 165)]  // Cyclic Arctic Gale has one immediate and one repeating grant.
    [DataRow(152526, 1120)] // Fleshy Shielding repeats the same immediate Chemical grant.
    public void OneSourceOwnsOneChemicalPoolAcrossDamageAndRemoval(int id, int grant)
    {
        using var world = World();
        var player = world.First;
        player.Stats.Set(CharacterStat.MaxNCU, 1000);
        const CharacterStat pool = CharacterStat.AbsorbChemicalAC;
        var buff = Apply(player, id);
        Assert.AreEqual(grant, player.Stats.GetOrZero(pool));
        Assert.AreEqual(grant, buff.AbsorbLeft(pool));

        Assert.AreEqual(0, player.TakeOffShields(player, 40, (int)CharacterStat.ChemicalAC));
        player.RebaseStats();
        Assert.AreEqual(grant - 40, buff.AbsorbLeft(pool));
        Assert.AreEqual(grant - 40, player.Stats.GetOrZero(pool));
        player.ReconcileAbsorbs();
        Assert.AreEqual(grant - 40, buff.AbsorbLeft(pool));
        Remove(player, buff, BuffRemovalReason.Cancelled);
        Assert.AreEqual(0, player.Stats.GetOrZero(pool));
        Assert.AreEqual(0, buff.AbsorbLeft(pool));
    }

    [TestMethod]
    public void MarkOfAcrimonyCannotReduceLifeBelowOneOrLeaveAChargeAfterRemoval()
    {
        using var world = World();
        var player = world.First;
        var stats = player.Stats;
        stats.Set(CharacterStat.Level, 1);
        stats.Set(CharacterStat.BodyDevelopment, 5);
        stats.Set(CharacterStat.Stamina, 6);
        stats.Set(CharacterStat.MaxNCU, 1000);
        player.RebaseStats();
        int life = stats.Get(CharacterStat.MaxHealth);
        Assert.IsTrue(life is > 1 and < 350);
        stats.Set(CharacterStat.Health, life);

        var debuff = Apply(player, 241692);
        Assert.AreEqual(1, stats.Get(CharacterStat.MaxHealth));
        Assert.AreEqual(life, stats.Get(CharacterStat.MaxHealth, StatDetail.Base));
        player.RebaseStats();
        Assert.AreEqual(1, stats.Get(CharacterStat.MaxHealth));
        Remove(player, debuff, BuffRemovalReason.Stripped);
        Assert.AreEqual(life, stats.Get(CharacterStat.MaxHealth));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void PercentagesShareOneFactorBeforeTrickleAndLeaveIndependently(bool positiveFirst)
    {
        using var world = World();
        var player = world.First;
        var stats = player.Stats;
        stats.Set(CharacterStat.MaxNCU, 1000);
        for (var ability = CharacterStat.Strength; ability <= CharacterStat.Psychic; ability++)
            stats.Set(ability, 20);
        const CharacterStat skill = CharacterStat.EvadeClsC;
        stats.Set(skill, 10);
        var positive = Apply(player, 218062); // +10%
        Assert.AreEqual(16, stats.Get(skill));
        var negative = Apply(player, 30090); // -1% on a different line
        player.RebaseStats();
        Assert.AreEqual(15, stats.Get(skill)); // trunc(10 * 1.09) + 5
        Assert.AreEqual(10, stats.GetWithoutDerivedBonus(skill));
        Assert.AreEqual(10, stats.WireValue(skill));

        Remove(player, positiveFirst ? positive : negative, BuffRemovalReason.Stripped);
        Assert.AreEqual(positiveFirst ? 14 : 16, stats.Get(skill));
        Remove(player, positiveFirst ? negative : positive, BuffRemovalReason.Stripped);
        Assert.AreEqual(15, stats.Get(skill));
    }

    [TestMethod]
    public void ZeroPercentageFactorFallsBackToOneAndKeepsAdditiveBonuses()
    {
        const CharacterStat skill = CharacterStat.PsychologicalModification;
        var stats = new StatCollection();
        stats.Set(skill, 101);
        stats.AddBonus(skill, 7);
        ItemSpell Percent(int percent) => new()
        {
            FunctionType = (int)FunctionType.ModifyPercentage, Arguments = [(int)skill, percent]
        };
        StatModifierSpells.Apply([Percent(-25)], stats);
        Assert.AreEqual(82, stats.Get(skill));
        StatModifierSpells.Apply([Percent(-75)], stats);
        Assert.AreEqual(108, stats.Get(skill));
        stats.ClearBonuses();
        Assert.AreEqual(101, stats.Get(skill));
    }
}
