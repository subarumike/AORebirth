namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.Core.GameData;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;

[TestClass]
public sealed class TrainedEffectCatalogTests
{
    static readonly Lazy<PerkCatalog> Ranks = new(() => PerkCatalog.Load(GameDataPaths.ResolveRuntimeRoot()));
    readonly ItemBuilder items = new(RequirementMaskTests.Catalog, new StubLogger());

    Player Actor(int profession, int level = 220)
    {
        var player = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 187 }, new StubLogger(), items)
        {
            PerkCatalog = Ranks.Value
        };
        player.Inventory.Apply(new CharacterHydrationResult(), player.Identity.Instance, items);
        player.Stats.Set(CharacterStat.Profession, profession);
        player.Stats.Set(CharacterStat.Level, level);
        player.Stats.Set(CharacterStat.Expansion, 2);
        player.Stats.Set(CharacterStat.MaxNCU, 1000);
        player.Stats.Set(CharacterStat.MaxNanoEnergy, 5000);
        player.Stats.Set(CharacterStat.CurrentNano, 100);
        return player;
    }

    [TestMethod]
    public void EveryTrainedResistancePrefixAgreesWithTheAuthoredPairsAtItsWearBoundary()
    {
        // Independent input from 031 rank ordering and the original ToWear thresholds.
        var lines = new (int Start, int Profession, int[] Minimum)[]
        {
            (440, 6, [70, 90, 130, 160, 180, 200, 201, 204, 207, 212]),
            (580, 1, [30, 60, 90, 110, 130, 200, 203, 207]),
            (610, 6, [80, 140, 200]),
            (830, 2, [150, 170, 200, 204]),
            (840, 4, [50, 70, 90, 110, 140, 160, 190, 201, 209, 215])
        };
        var all = RequirementMaskTests.Catalog.Templates.SelectMany(t => t.SpellList.Values)
            .SelectMany(s => s).Where(s => s.Is(FunctionType.ResistNanoStrain)).ToArray();
        Assert.AreEqual(12065, all.Length);
        Assert.AreEqual(6, all.Count(r => r.Requirements.Count != 0));
        var strains = all.Select(r => Convert.ToInt32(r.Arguments[0])).Distinct().Order().ToArray();
        Assert.AreEqual(112, strains.Length);

        int rows = 0, wrongBefore = 0, wrongAt = 0, wrongAgain = 0, positive = 0;
        var rankItems = new HashSet<int>();
        foreach (var (start, profession, minimum) in lines)
        {
            var actor = Actor(profession);
            var expected = new Dictionary<int, int>();
            int Differences() => strains.Count(s => actor.NanoStrainResistPercent(s) != Math.Min(expected.GetValueOrDefault(s), 100));
            for (int i = 0; i < minimum.Length; i++)
            {
                Assert.IsTrue(Ranks.Value.TryGetItemId(start + i, out int item));
                Assert.IsTrue(rankItems.Add(item));
                var wear = RequirementMaskTests.Catalog.Require(item).SpellList[EventType.OnWear];
                actor.LoadTrainedPerks(Enumerable.Range(start, i + 1).Reverse().Append(start + i));
                actor.Stats.Set(CharacterStat.Level, minimum[i] - 1);
                wrongBefore += Differences();
                foreach (var row in wear.Where(s => s.Is(FunctionType.ResistNanoStrain)))
                {
                    Assert.AreEqual(((int)ItemTarget.Wearer, 1, 0u, 9, 0),
                        (row.Target, row.TickCount, row.TickInterval, row.Metadata35, row.Requirements.Count));
                    Assert.IsTrue(row.TryReadInt(0, out int strain));
                    Assert.IsTrue(row.TryReadInt(1, out int amount));
                    expected[strain] = expected.GetValueOrDefault(strain) + amount;
                    if (amount > 0) positive++;
                    rows++;
                }
                actor.Stats.Set(CharacterStat.Level, minimum[i]);
                wrongAt += Differences();
                actor.RebasePerkTemplates();
                actor.RebaseStats();
                wrongAgain += Differences();
            }
            actor.LoadTrainedPerks([]);
            Assert.IsTrue(strains.All(s => actor.NanoStrainResistPercent(s) == 0));
        }
        Assert.AreEqual((35, 214, 139), (rankItems.Count, rows, positive));
        Assert.AreEqual((0, 0, 0), (wrongBefore, wrongAt, wrongAgain));
    }

    [TestMethod]
    [DataRow(149, 0)]
    [DataRow(150, 25)]
    [DataRow(199, 25)]
    [DataRow(200, 50)]
    [DataRow(219, 50)]
    [DataRow(220, 100)]
    public void ProfessionRingOnlyAddsItsAdmittedResistanceToTrainedSources(int level, int tier)
    {
        var actor = Actor(6, level);
        actor.LoadTrainedPerks([440]);
        var nano = NanoSpell.From(RequirementMaskTests.Catalog.Require(267628));
        Assert.AreEqual(BuffApplyDecision.Apply, actor.TryApplyBuff(nano, actor.Identity, DateTime.UtcNow, out var active, out _));
        foreach (int strain in new[] { 145, 146 })
            Assert.AreEqual(Math.Min(100, tier + 2), actor.NanoStrainResistPercent(strain));
        Assert.AreEqual(0, actor.NanoStrainResistPercent(147));
        Assert.AreEqual(1, actor.DrainExpiredBuffs(active!.ExpiresAtUtc).Count);
        Assert.AreEqual(2, actor.NanoStrainResistPercent(145));
    }

    [TestMethod]
    public void DuplicateAndSuppressedSourcesNeverContributeASecondTime()
    {
        var actor = Actor(6, 200);
        actor.Stats.Set(CharacterStat.ShadowBreedTemplate, 212123);
        actor.LoadTrainedPerks([440, 440, 610, 611, 612]);
        Assert.AreEqual(8, actor.NanoStrainResistPercent(146));
        actor.Stats.Set(CharacterStat.Profession, 11);
        Assert.AreEqual(0, actor.NanoStrainResistPercent(145));
        actor.LoadTrainedPerks([441]); // no 440, including when a shadow template names the item
        actor.Stats.Set(CharacterStat.Profession, 6);
        Assert.AreEqual(0, actor.NanoStrainResistPercent(146));
        Assert.AreEqual(0, actor.NanoStrainResistPercent(0));
        Assert.AreEqual(0, actor.NanoStrainResistPercent(-1));
    }

    [TestMethod]
    [DataRow(590, 50, 1000)]
    [DataRow(591, 90, 1000)]
    [DataRow(592, 130, 900)]
    [DataRow(593, 190, 900)]
    [DataRow(594, 200, 800)]
    [DataRow(595, 215, 800)]
    [DataRow(596, 240, 700)]
    [DataRow(597, 260, 700)]
    [DataRow(598, 300, 700)]
    [DataRow(599, 417, 500)]
    public void AllSiphonTiersGiveOneCurrentNanoHit(int last, int amount, int interval)
    {
        using var world = new TriggerTestWorld(items: items, data: RequirementMaskTests.Data);
        var actor = Actor(11);
        actor.Playfield = world.Playfield;
        actor.LoadTrainedPerks(Enumerable.Range(590, last - 589));
        var wear = actor.PerkTemplates.Single(t => t.Id == 223600).SpellList[EventType.OnWear];
        var hit = wear.Single(s => s.Is(FunctionType.Hit)
            && ItemTemplate.MeetsRequirements(s.Requirements, stat => actor.Stats.Get(stat), actor.ResolvePerkRequirement));
        Assert.AreEqual((-1, (uint)interval, (int)ItemTarget.Wearer), (hit.TickCount, hit.TickInterval, hit.Target));
        CollectionAssert.AreEqual(new[] { 214, amount, amount, 0 }, hit.Arguments.Select(x => Convert.ToInt32(x)).ToArray());
        var due = actor.NextPerkPulseUtc;
        Assert.AreNotEqual(DateTime.MaxValue, due);
        var period = TimeSpan.FromMilliseconds(interval * 10);
        actor.TickPerkPulses(due.AddTicks(-1));
        Assert.AreEqual(100, actor.Stats.Get(CharacterStat.CurrentNano));
        actor.TickPerkPulses(due);
        actor.TickPerkPulses(due);
        actor.RebasePerkTemplates();
        Assert.AreEqual(due + period, actor.NextPerkPulseUtc);
        Assert.AreEqual(100 + amount, actor.Stats.Get(CharacterStat.CurrentNano));
        var late = due + period * 20;
        actor.TickPerkPulses(late);
        actor.TickPerkPulses(late);
        Assert.AreEqual(100 + 2 * amount, actor.Stats.Get(CharacterStat.CurrentNano));
        Assert.AreEqual(late + period, actor.NextPerkPulseUtc);
    }

    [TestMethod]
    public void RestoreNeedsALiveOwnerAnAdmittedTierAndAValidPool()
    {
        using var world = new TriggerTestWorld(items: items, data: RequirementMaskTests.Data);
        var actor = Actor(11);
        actor.LoadTrainedPerks([591]);
        Assert.AreEqual(DateTime.MaxValue, actor.NextPerkPulseUtc);
        actor.LoadTrainedPerks([590, 592]); // inconsistent save would admit two tiers
        Assert.AreEqual(DateTime.MaxValue, actor.NextPerkPulseUtc);
        actor.LoadTrainedPerks([590, 590]);
        void Advance() => actor.TickPerkPulses(actor.NextPerkPulseUtc);
        Advance();
        Assert.AreEqual(100, actor.Stats.Get(CharacterStat.CurrentNano));
        actor.Playfield = world.Playfield;
        actor.Stats.Remove(CharacterStat.Level);
        Advance();
        actor.Stats.Set(CharacterStat.Level, 29);
        Advance();
        actor.Stats.Set(CharacterStat.Level, 30);
        actor.Stats.Set(CharacterStat.Profession, 1);
        Advance();
        Assert.AreEqual(100, actor.Stats.Get(CharacterStat.CurrentNano));
        actor.Stats.Set(CharacterStat.Profession, 11);
        Advance();
        Assert.AreEqual(150, actor.Stats.Get(CharacterStat.CurrentNano));

        actor.Stats.Remove(CharacterStat.MaxNanoEnergy);
        Advance();
        Assert.AreEqual(150, actor.Stats.Get(CharacterStat.CurrentNano));
        actor.Stats.Set(CharacterStat.MaxNanoEnergy, 150);
        actor.Stats.Remove(CharacterStat.CurrentNano);
        Advance();
        Assert.IsTrue(StatCollection.IsUnset(actor.Stats.Get(CharacterStat.CurrentNano)));
        actor.Stats.Set(CharacterStat.CurrentNano, 0);
        Advance();
        Assert.AreEqual(50, actor.Stats.Get(CharacterStat.CurrentNano));
        actor.Stats.Set(CharacterStat.CurrentNano, 150);
        Advance();
        Assert.AreEqual(150, actor.Stats.Get(CharacterStat.CurrentNano));
    }

    [TestMethod]
    public void ChangingTierReplacesOnlyTheSelectedHitAndExistingCastsKeepTheirFirstTick()
    {
        using var world = new TriggerTestWorld(items: items, data: RequirementMaskTests.Data);
        var actor = Actor(11);
        actor.Playfield = world.Playfield;
        foreach (int cast in new[] { 160, 260, 280, 290, 620, 621, 622, 623, 624 })
        {
            actor.LoadTrainedPerks([cast]);
            Assert.AreEqual(DateTime.MinValue, actor.NextPerkPulseUtc);
        }
        foreach (var (tier, gain, seconds) in new[] { (590, 50, 10), (599, 417, 5), (591, 90, 10), (590, 50, 10) })
        {
            var start = DateTime.UtcNow;
            var nano = actor.Stats.Get(CharacterStat.CurrentNano);
            actor.LoadTrainedPerks(Enumerable.Range(590, tier - 589));
            var due = actor.NextPerkPulseUtc;
            Assert.IsTrue(due >= start.AddSeconds(seconds) && due <= DateTime.UtcNow.AddSeconds(seconds));
            actor.TickPerkPulses(due);
            Assert.AreEqual(nano + gain, actor.Stats.Get(CharacterStat.CurrentNano));
            Assert.AreEqual(due.AddSeconds(seconds), actor.NextPerkPulseUtc);
        }
        actor.LoadTrainedPerks([]);
        Assert.AreEqual(DateTime.MaxValue, actor.NextPerkPulseUtc);
    }
}
