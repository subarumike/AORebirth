namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;

[TestClass]
public sealed class ModifierConformanceTests
{
    static readonly DateTime Start = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    readonly ItemBuilder items = new(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());
    readonly StubInventoryRepository inventory = new();

    TriggerTestWorld World()
    {
        var world = new TriggerTestWorld(items: items, data: RequirementMaskTests.Data, templates: RequirementMaskTests.Catalog);
        var actor = world.First;
        actor.Motor.Vehicle.LandNow(actor.Position.yf);
        actor.Stats.Set(CharacterStat.Breed, (int)Breed.Solitus);
        actor.Stats.Set(CharacterStat.Profession, (int)Profession.Agent);
        actor.Stats.Set(CharacterStat.Level, 100);
        actor.Stats.Set(CharacterStat.TitleLevel, 4);
        actor.Stats.Set(CharacterStat.MaxNCU, 1500);
        actor.Stats.Set(CharacterStat.NPCFamily, 1);
        actor.Stats.Set(CharacterStat.MaxHealth, 500);
        actor.Stats.Set(CharacterStat.Health, 500);
        for (var a = CharacterStat.Strength; a <= CharacterStat.Psychic; a++) actor.Stats.Set(a, 8);
        for (int id = 100; id <= 168; id++) actor.Stats.Set((CharacterStat)id, 201);
        actor.Stats.Set(CharacterStat.CritialResistance, 13);
        actor.RebaseStats();
        actor.Stats.Set(CharacterStat.MaxNanoEnergy, 8000);
        actor.Stats.Set(CharacterStat.CurrentNano, 8000);
        return world;
    }

    Buff Land(Player actor, int nanoId)
    {
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(actor, actor, nanoId, items, inventory, Start));
        Assert.IsTrue(actor.TryGetBuff(nanoId, out var buff));
        Assert.IsNotNull(buff);
        return buff;
    }

    [TestMethod]
    [DataRow(267311, 1)]
    [DataRow(301838, 1)]
    [DataRow(303326, 1)]
    [DataRow(303327, 6)]
    [DataRow(303328, 4)]
    [DataRow(303329, 15)]
    public void EveryScaledTemplateLandsOnceThenExpires(int id, int count)
    {
        using var world = World();
        var actor = world.First;
        var stats = actor.Stats;
        var rows = items.CreateTemplate(id, id, 1).SpellList[EventType.OnUse].Where(r => r.FunctionType == 53237)
            .Select(r => ((CharacterStat)Convert.ToInt32(r.Arguments[0]), Convert.ToInt32(r.Arguments[1]))).ToArray();
        Assert.AreEqual(count, rows.Length);
        var before = rows.Select(r => (Stat: r.Item1, Percent: r.Item2, Stored: stats.Get(r.Item1, StatDetail.Base),
            Effective: stats.Get(r.Item1))).ToArray();
        var buff = Land(actor, id);
        world.PublishPendingStats(actor);
        actor.RebaseStats();
        foreach (var point in before)
        {
            int delta = (int)((double)point.Effective * (float)(point.Percent / 100d));
            Assert.AreEqual(point.Effective + delta, stats.Get(point.Stat), point.Stat.ToString());
            Assert.AreEqual(point.Stored, stats.Get(point.Stat, StatDetail.Base));
        }
        if (id == 267311) Assert.AreEqual(100, stats.Get(CharacterStat.SkillLockModifier, StatDetail.Bonus));
        if (id == 301838) Assert.AreEqual(-250, stats.Get(CharacterStat.RunSpeed, StatDetail.Bonus) - 2);
        Assert.IsTrue(world.FirstSession.Sent.OfType<CharacterActionMessage>().Any(m =>
            m.Action == CharacterActionType.SetNanoDuration && m.Target.Instance == id));
        NanoRuntime.Tick(actor, buff.ExpiresAtUtc);
        world.PublishPendingStats(actor);
        Assert.IsFalse(actor.TryGetBuff(id, out _));
        foreach (var point in before) Assert.AreEqual(point.Effective, stats.Get(point.Stat));
        Assert.IsTrue(world.FirstSession.Sent.OfType<BuffMessage>().Any(m => m.Action == 0 && m.NanoProgram.Instance == id));
    }

    [TestMethod]
    [DataRow(48, -2)]
    [DataRow(-52, 2)]
    [DataRow(-2, 0)]
    [DataRow(99, -6)]
    public void ImprovedRedTapeTruncatesTheFloatFactorAndCachesZero(int stored, int delta)
    {
        using var world = World();
        var actor = world.First;
        var stat = CharacterStat.EvadeClsC;
        actor.Stats.Set(stat, stored);
        actor.RebaseStats();
        Assert.AreEqual(stored + 2, actor.Stats.Get(stat));
        Land(actor, 267311);
        actor.RebaseStats();
        Assert.AreEqual(stored + 2 + delta, actor.Stats.Get(stat));
        actor.Stats.Set(stat, 501);
        actor.RebaseStats();
        Assert.AreEqual(503 + delta, actor.Stats.Get(stat));
        Assert.IsTrue(NanoRuntime.StripBuff(actor, 267311));
        actor.RebaseStats();
        Assert.AreEqual(503, actor.Stats.Get(stat));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void TwoSourcesKeepIndependentContributionsAcrossQueuedChangesAndRefresh(bool removeFirst)
    {
        using var world = World();
        var actor = world.First;
        var stat = CharacterStat.RunSpeed;
        int before = actor.Stats.Get(stat);
        // Leave both changes pending on the same playfield tick.
        Land(actor, 301838);
        var first = Land(actor, 303326);
        world.PublishPendingStats(actor);
        int adjusted = before - 250;
        Assert.AreEqual(adjusted - adjusted / 2, actor.Stats.Get(stat));
        var second = Land(actor, 303326);
        Assert.AreNotSame(first, second);
        world.PublishPendingStats(actor);
        Assert.AreEqual(adjusted - adjusted / 2, actor.Stats.Get(stat));
        Assert.IsTrue(NanoRuntime.StripBuff(actor, removeFirst ? 301838 : 303326));
        world.PublishPendingStats(actor);
        Assert.AreEqual(removeFirst ? before - adjusted / 2 : adjusted, actor.Stats.Get(stat));
        Assert.IsTrue(NanoRuntime.StripBuff(actor, removeFirst ? 303326 : 301838));
        world.PublishPendingStats(actor);
        Assert.AreEqual(before, actor.Stats.Get(stat));
    }

    [TestMethod]
    public void MissingScaledStatRejectsBeforeAConditionalSiblingOrCastCanSpend()
    {
        using var world = World();
        var actor = world.First;
        actor.Stats.Remove(CharacterStat.EvadeClsC);
        world.FirstSession.Sent.Clear();
        Assert.IsFalse(NanoRuntime.TryApplyImmediate(actor, actor, 267311, items, inventory, Start));
        Assert.AreEqual(0, actor.Stats.GetOrZero(CharacterStat.SkillLockModifier, StatDetail.Bonus));
        Assert.AreEqual(0, actor.Buffs.Count);
        Assert.IsFalse(world.FirstSession.Sent.OfType<CastNanoSpellMessage>().Any());
        actor.Stats.Remove(CharacterStat.RunSpeed);
        Assert.IsTrue(actor.TryAddUploadedNano(303326));
        int nano = actor.Stats.Get(CharacterStat.CurrentNano);
        Assert.AreEqual(NanoCastRefusal.RequirementsNotMet, NanoRuntime.TryStartCast(actor, 303326, actor.Identity, Start));
        Assert.IsNull(actor.PendingCast);
        Assert.AreEqual(nano, actor.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsFalse(actor.IsInNanoRecharge(Start));
        Assert.AreEqual(0, actor.UsedNcu);
        Assert.AreEqual(0, actor.NanoLineLocks.Active(Start).Count);
    }

    [TestMethod]
    public void CripplingAnguishUsesTheRealCastGateAndCompletion()
    {
        using var world = World();
        var actor = world.First;
        const int nano = 303326;
        Assert.IsTrue(actor.TryAddUploadedNano(nano));
        int funds = actor.Stats.Get(CharacterStat.CurrentNano);
        int speed = actor.Stats.Get(CharacterStat.RunSpeed);
        actor.Stats.Set(CharacterStat.NPCFamily, 0);
        Assert.AreEqual(NanoCastRefusal.RequirementsNotMet, NanoRuntime.TryStartCast(actor, nano, actor.Identity, Start));
        Assert.AreEqual(funds, actor.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsNull(actor.PendingCast);
        actor.Stats.Set(CharacterStat.NPCFamily, 1);
        Assert.AreEqual(NanoCastRefusal.None, NanoRuntime.TryStartCast(actor, nano, actor.Identity, Start));
        var cast = actor.PendingCast;
        Assert.IsNotNull(cast);
        Assert.AreEqual(funds - cast.NanoCost, actor.Stats.Get(CharacterStat.CurrentNano));
        Assert.AreEqual(speed, actor.Stats.Get(CharacterStat.RunSpeed));
        NanoRuntime.Tick(actor, cast.CompletesAtUtc);
        world.PublishPendingStats(actor);
        Assert.IsTrue(actor.IsInNanoRecharge(cast.CompletesAtUtc));
        Assert.AreEqual(speed - speed / 2, actor.Stats.Get(CharacterStat.RunSpeed));
        Assert.IsTrue(world.FirstSession.Sent.OfType<CharacterActionMessage>().Any(m =>
            m.Action == CharacterActionType.FinishNanoCasting && m.Parameter1 == 1 && m.Parameter2 == nano));
    }

    [TestMethod]
    public void TwoLeftFeetUsesStoredLevelAndOneAdmittedBranch()
    {
        using var world = World();
        var actor = world.First;
        actor.Stats.Set(CharacterStat.NPCFamily, 0);
        actor.Stats.AddBonus(CharacterStat.Level, 10);
        int before = actor.Stats.Get(CharacterStat.RunSpeed);
        Land(actor, 301838);
        actor.RebaseStats();
        Assert.AreEqual(before - 1000, actor.Stats.Get(CharacterStat.RunSpeed));
        actor.Stats.Set(CharacterStat.Level, 120);
        actor.RebaseStats();
        Assert.AreEqual(before - 1000, actor.Stats.Get(CharacterStat.RunSpeed));
    }

    [TestMethod]
    [DataRow(false, -100)]
    [DataRow(true, -250)]
    public void BreachDefensesChecksTheRunningMarker(bool marker, int amount)
    {
        using var world = World();
        var actor = world.First;
        if (marker)
            Assert.AreEqual(BuffApplyDecision.Apply, actor.TryApplyBuff(TestNanos.Create(209903), actor.Identity, Start, out _, out _));
        int before = actor.Stats.Get(CharacterStat.NanoAC);
        Land(actor, 211396);
        actor.RebaseStats();
        Assert.AreEqual(before + amount, actor.Stats.Get(CharacterStat.NanoAC));
    }

    [TestMethod]
    public void RestoringTwoLinesUsesApplicationOrderAndRebuildsThePriorValue()
    {
        Player Restore(params int[] ids)
        {
            var actor = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 12 }, new StubLogger(), items);
            var stats = CharacterHydrationValidator.RequiredSpawnStats.ToDictionary(stat => stat, _ => 100);
            for (var a = CharacterStat.Strength; a <= CharacterStat.Psychic; a++) stats[a] = 8;
            stats[CharacterStat.Sex] = 1;
            stats[CharacterStat.Fatness] = 1;
            stats[CharacterStat.TitleLevel] = 4;
            stats[CharacterStat.Side] = 0;
            stats[CharacterStat.Profession] = (int)Profession.Agent;
            stats[CharacterStat.Breed] = (int)Breed.Solitus;
            stats[CharacterStat.RunSpeed] = 201;
            stats[CharacterStat.CritialResistance] = 13;
            stats[CharacterStat.NPCFamily] = 1;
            new PlayerHydrator(items, RequirementMaskTests.Data).Apply(actor, new CharacterHydrationResult
            {
                Character = new CharacterRecord { Id = 12, Name = "Modifier", Playfield = 4582, HeadingW = 1 },
                Stats = stats.Select(p => new StatRecord { StatId = (int)p.Key, StatValue = p.Value }).ToArray(),
                ActiveNanos = ids.Select((id, i) =>
                {
                    var nano = NanoSpell.From(RequirementMaskTests.Catalog.Require(id));
                    return new ActiveNanoRecord
                    {
                        NanoId = id, NanoInstance = i + 1, Strain = nano.NanoStrain,
                        DurationCentiseconds = nano.DurationCentiseconds,
                        ExpiresAtUtcTicks = ActiveNanoRecord.Paused(TimeSpan.FromSeconds(1))
                    };
                }).OrderBy(row => row.Strain).ToArray()
            });
            actor.RebaseStats();
            return actor;
        }

        var single = Restore(303326);
        Assert.AreEqual(102, single.Stats.Get(CharacterStat.RunSpeed));
        var both = Restore(301838, 303326);
        CollectionAssert.AreEqual(new[] { 301838, 303326 }, both.Buffs.Select(b => b.Id).ToArray());
        Assert.AreEqual(-24, both.Stats.Get(CharacterStat.RunSpeed));
    }

    [TestMethod]
    [DataRow(117680, 266820)]
    [DataRow(266820, 117680)]
    public void ReconcileKeepsTheRemainingPoolWithTheUnspentSource(int first, int second)
    {
        using var world = World();
        var actor = world.First;
        var earlier = Land(actor, first);
        var later = Land(actor, second);
        Assert.AreEqual(0, actor.TakeOffShields(actor, 380, (int)CharacterStat.MeleeAC));
        const CharacterStat layer = CharacterStat.AbsorbMeleeAC;
        Assert.AreEqual(180, later.AbsorbLeft(layer));
        actor.ReconcileAbsorbs();
        Assert.AreEqual(0, earlier.AbsorbLeft(layer));
        Assert.AreEqual(180, later.AbsorbLeft(layer));
        Assert.IsTrue(NanoRuntime.StripBuff(actor, first));
        Assert.AreEqual(180, actor.Stats.Get(layer));
        Assert.IsTrue(NanoRuntime.StripBuff(actor, second));
        Assert.AreEqual(0, actor.Stats.Get(layer));
    }

    [TestMethod]
    public void AConditionalSiblingSeesTheEarlierAdmittedChange()
    {
        using var world = World();
        var actor = world.First;
        var energy = (CharacterStat)207;
        var returned = (CharacterStat)225;
        actor.Stats.Set(energy, 20);
        actor.Stats.Set(returned, 20);
        Land(actor, 260282);
        world.PublishPendingStats(actor);
        Assert.AreEqual(-80, actor.Stats.Get(energy));
        Assert.AreEqual(20, actor.Stats.Get(returned));
    }

    [TestMethod]
    public void StandaloneExecutionCannotApplyTheSiblingWithoutTheScaledOwner()
    {
        using var world = World();
        var actor = world.First;
        var spell = NanoSpell.From(RequirementMaskTests.Catalog.Require(267311));
        Assert.IsFalse(spell.ExecuteOnUseSpells(actor, inventory, items, source: actor));
        Assert.AreEqual(0, actor.Stats.GetOrZero(CharacterStat.SkillLockModifier, StatDetail.Bonus));
        Assert.AreEqual(0, actor.Buffs.Count);
    }

    [TestMethod]
    public void CatalogRetainsTargetListMetadataAcrossSpellsAndCopies()
    {
        var rows = RequirementMaskTests.Catalog.Templates.SelectMany(t => t.SpellList.Values).SelectMany(s => s).ToList();
        // Bugfix 016 retired five crystal skill-lock rows, all with metadata 9.
        // The Widowmaker build and restriction programs add three effects with metadata 9.
        Assert.AreEqual(425866, rows.Count);
        Assert.AreEqual(425856, rows.Count(r => r.Metadata35 == 9));
        foreach (var row in rows.Where(r => r.FunctionType == 53237))
            Assert.AreEqual(9, row.Copy().Metadata35);
    }

    [TestMethod]
    public void ASelectedLevelBranchRequiresAStoredLevel()
    {
        using var world = World();
        var actor = world.First;
        actor.Stats.Set(CharacterStat.NPCFamily, 0);
        actor.Stats.Remove(CharacterStat.Level);
        Assert.IsFalse(NanoRuntime.TryApplyImmediate(actor, actor, 301838, items, inventory, Start));
        Assert.AreEqual(13, actor.Stats.Get(CharacterStat.CritialResistance));
        Assert.AreEqual(0, actor.Buffs.Count);
    }

    [TestMethod]
    public void CyclicGrantRefreshesSpentCapacityOncePerDueInterval()
    {
        using var world = World();
        var actor = world.First;
        var shield = Land(actor, 161497);
        const CharacterStat pool = CharacterStat.AbsorbChemicalAC;
        Assert.AreEqual(0, actor.TakeOffShields(actor, 40, (int)CharacterStat.ChemicalAC));
        NanoRuntime.Tick(actor, Start.AddSeconds(120).AddTicks(-1));
        Assert.AreEqual(125, shield.AbsorbLeft(pool));
        NanoRuntime.Tick(actor, Start.AddSeconds(120));
        Assert.AreEqual(165, shield.AbsorbLeft(pool));
        Assert.AreEqual(165, actor.Stats.Get(pool));
        Assert.AreEqual(0, actor.TakeOffShields(actor, 8, (int)CharacterStat.ChemicalAC));
        NanoRuntime.Tick(actor, Start.AddSeconds(120));
        Assert.AreEqual(157, actor.Stats.Get(pool));
        Assert.IsTrue(NanoRuntime.StripBuff(actor, shield.Id));
        NanoRuntime.Tick(actor, Start.AddSeconds(240));
        Assert.AreEqual(0, actor.Stats.Get(pool));
    }

    [TestMethod]
    public void FalseProfessionKeepsItsServerCastGateDuringTheDisplayInterval()
    {
        using var world = World();
        var actor = world.First;
        var nano = Land(actor, 32030);
        world.PublishPendingStats(actor);
        Assert.AreEqual(6, actor.Stats.Get(CharacterStat.VisualProfession));
        NanoRuntime.Tick(actor, Start.AddSeconds(1));
        world.PublishPendingStats(actor);
        Assert.AreEqual(6, actor.Stats.Get(CharacterStat.VisualProfession));
        Assert.IsTrue(NanoRuntime.StripBuff(actor, nano.Id));
        world.PublishPendingStats(actor);
        Assert.AreEqual((int)Profession.Agent, actor.Stats.Get(CharacterStat.VisualProfession));
    }

    [TestMethod]
    public void MissingRecipientRefusesTheCastBeforeResourceOrLockChanges()
    {
        using var world = World();
        var actor = world.First;
        Assert.IsTrue(actor.TryAddUploadedNano(303326));
        var missing = new Identity { Type = IdentityType.CanbeAffected, Instance = 987654 };
        var nano = actor.Stats.Get(CharacterStat.CurrentNano);
        Assert.AreEqual(NanoCastRefusal.InvalidTarget, NanoRuntime.TryStartCast(actor, 303326, missing, Start));
        Assert.AreEqual(nano, actor.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsNull(actor.PendingCast);
        Assert.IsFalse(actor.IsInNanoRecharge(Start));
        Assert.AreEqual(0, actor.NanoLineLocks.Active(Start).Count);
        Assert.AreEqual(0, actor.Buffs.Count);
    }

    [TestMethod]
    public void ScaledOwnerIsTheRecipientAndUnknownRolesCannotAttach()
    {
        using var world = World();
        var actor = world.First;
        var source = world.Second;
        source.Stats.Set(CharacterStat.RunSpeed, 600);
        var nano = NanoSpell.From(RequirementMaskTests.Catalog.Require(303326));
        var unknown = nano.SpellList[EventType.OnUse].Single().Copy();
        unknown.Target = 8;
        var invalid = TestNanos.Create(1, modifiers: [unknown]);
        Assert.AreEqual(BuffApplyDecision.RefusedInvalidModifier,
            actor.TryApplyBuff(invalid, source.Identity, Start, out _, out _));
        Assert.AreEqual(0, actor.Buffs.Count);
        Assert.AreEqual(203, actor.Stats.Get(CharacterStat.RunSpeed));
        Assert.AreEqual(BuffApplyDecision.Apply, actor.TryApplyBuff(nano, source.Identity, Start, out _, out _));
        world.PublishPendingStats(actor);
        Assert.AreEqual(102, actor.Stats.Get(CharacterStat.RunSpeed));
        Assert.AreEqual(600, source.Stats.Get(CharacterStat.RunSpeed));
        Assert.AreEqual(0, source.Buffs.Count);
    }

    [TestMethod]
    public void ChangingBaseReusesTheCombinedPercentageAndResetRemovesIt()
    {
        var stats = new StatCollection();
        const CharacterStat stat = CharacterStat.EvadeClsC;
        stats.Set(stat, 1);
        stats.AddPercentage(stat, -1);
        Assert.AreEqual(0, stats.Get(stat));
        stats.Set(stat, 101);
        Assert.AreEqual(99, stats.Get(stat));
        Assert.AreEqual(101, stats.GetWithoutDerivedBonus(stat));
        stats.ClearBonuses();
        stats.Set(stat, 203);
        Assert.AreEqual(203, stats.Get(stat));
    }

    [TestMethod]
    public void AllAuthoredModifierAmountsAgreeWithTheIndependentReadModes()
    {
        int modify = 0, skill = 0, scaled = 0, percentage = 0, timed = 0;
        int wrongDirect = 0, wrongLevel = 0, wrongPercentage = 0;
        const int stored = 101;
        var stats = new StatCollection();
        var catalog = RequirementMaskTests.Catalog;
        foreach (var template in catalog.Templates)
        {
            foreach (var list in template.SpellList.Values)
            {
                foreach (var spell in list)
                {
                    if (spell.FunctionType is not (53045 or 53012 or 53175 or 53184 or 53237)) continue;
                    Assert.IsTrue(spell.TryReadInt(0, out int key));
                    Assert.IsTrue(spell.TryReadInt(1, out int amount));
                    var stat = (CharacterStat)key;
                    if (spell.FunctionType == 53237)
                    {
                        Assert.IsTrue(template.IsNanoProgram);
                        Assert.AreEqual((3, 1, 0u), (spell.Target, spell.TickCount, spell.TickInterval));
                        timed++;
                        continue; // Applied through the owner in EveryScaledTemplateLandsOnceThenExpires.
                    }

                    // The caller has already selected the subject and admitted this row.
                    // Probe arithmetic independently of OE, routing and conditional siblings.
                    stats.Set(stat, stored);
                    stats.Set(stat, 0, StatDetail.Bonus);
                    if (spell.FunctionType == 53175)
                    {
                        stats.Set(CharacterStat.Level, 137);
                        stats.Set(CharacterStat.Level, 20, StatDetail.Bonus);
                    }
                    StatModifierSpells.ApplyEvaluated(spell, stats);
                    int actual = stats.GetOrZero(stat, StatDetail.Bonus);
                    switch (spell.FunctionType)
                    {
                        case 53175:
                            scaled++;
                            if (actual != (int)(amount * 137d / 200)) wrongLevel++;
                            break;
                        case 53184:
                            percentage++;
                            float ratio = (float)((100d + amount) / 100);
                            if (actual != (int)(stored * (double)(ratio == 0 ? 1 : ratio)) - stored) wrongPercentage++;
                            break;
                        default:
                            if (spell.FunctionType == 53045) modify++;
                            else skill++;
                            int expected = stat switch
                            {
                                CharacterStat.Health or CharacterStat.Cash => 0,
                                CharacterStat.MaxHealth => Math.Max(1 - stored, amount),
                                _ => amount
                            };
                            if (actual != expected) wrongDirect++;
                            break;
                    }
                }
            }
        }
        Assert.AreEqual((264263, 2322, 627, 234, 28), (modify, skill, scaled, percentage, timed));
        Assert.AreEqual((0, 0, 0), (wrongDirect, wrongLevel, wrongPercentage));
    }
}
