namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;

[TestClass]
public sealed class TrainingConformanceCatalogTests
{
    static SkillCatalog Catalog => SkillCatalog.Default;

    // Independent 031 tables in numeric stat order. Hash little-endian int32 observations only.
    // The report gives the input identity, ordering, reference arithmetic and domain.
    [TestMethod]
    public void AllAbilityFloorsLimitsAndOnePointCostsMatchTheOriginalTables()
    {
        using var data = new MemoryStream();
        using var cells = new BinaryWriter(data);
        for (var ability = CharacterStat.Strength; ability <= CharacterStat.Psychic; ability++)
        {
            foreach (var breed in new[] { Breed.Solitus, Breed.Opifex, Breed.Nanomage, Breed.Atrox })
            {
                Assert.IsTrue(Catalog.TryGetAbilityFloor(breed, ability, out int floor));
                cells.Write(floor);
                RecordLimitsAndCosts(cells, breed, Profession.Soldier, ability, floor);
            }
        }
        Assert.AreEqual(23713L * 4, data.Length);
        Assert.AreEqual("aab3d2a0299710962be2905778d61d9d2c0db575ef2b178891fd2ec934820273",
            Convert.ToHexStringLower(SHA256.HashData(data.ToArray())));
    }

    [TestMethod]
    public void AllWeightsAndProfessionCurvesMatchTheOriginalTables()
    {
        using var data = new MemoryStream();
        using var cells = new BinaryWriter(data);
        for (var skill = CharacterStat.MartialArts; skill <= CharacterStat.NanoAC; skill++)
        {
            for (var ability = CharacterStat.Strength; ability <= CharacterStat.Psychic; ability++)
            {
                // Each unit of weight contributes exactly one point at 400.
                var stats = new StatCollection();
                stats.Set(ability, 400);
                cells.Write(Catalog.Trickle(stats, skill));
            }
            foreach (var profession in Enum.GetValues<Profession>())
                if (profession is not (Profession.None or Profession.Monster))
                    RecordLimitsAndCosts(cells, Breed.Solitus, profession, skill, SkillCatalog.SkillFloor);
        }
        Assert.AreEqual(1064784L * 4, data.Length);
        Assert.AreEqual("637295e3c89a4554f2ae88bd1af8b4d37b18e0a59448812c455334c340c9db3b",
            Convert.ToHexStringLower(SHA256.HashData(data.ToArray())));
    }

    static void RecordLimitsAndCosts(BinaryWriter cells, Breed breed, Profession profession, CharacterStat stat, int floor)
    {
        int cap = 0;
        for (int level = 1; level <= 220; level++)
        {
            cap = Catalog.LevelCap(breed, profession, stat, level);
            cells.Write(cap);
        }
        for (int point = floor; point < cap; point++)
        {
            Assert.IsTrue(Catalog.TryGetRaiseCost(breed, profession, stat, point, point + 1, out long cost));
            cells.Write(checked((int)cost));
        }
    }

    [TestMethod]
    public void EveryProfessionAndSkillUsesOnlyStoredAndPendingAbilitiesAtTheTierBoundary()
    {
        var stats = new StatCollection();
        var raises = new Dictionary<CharacterStat, int>();
        for (var a = CharacterStat.Strength; a <= CharacterStat.Psychic; a++)
        {
            stats.Set(a, 10);
            raises[a] = 5;
        }
        int wrong = 0, checks = 0;
        foreach (var profession in Enum.GetValues<Profession>().Where(p => p is not (Profession.None or Profession.Monster)))
        {
            for (var skill = CharacterStat.MartialArts; skill <= CharacterStat.NanoAC; skill++)
            {
                int step = Catalog.LevelCap(Breed.Solitus, profession, skill, 201)
                    - Catalog.LevelCap(Breed.Solitus, profession, skill, 200);
                foreach (int bonus in new[] { -5, 0, 5 })
                {
                    for (var a = CharacterStat.Strength; a <= CharacterStat.Psychic; a++)
                        stats.Set(a, bonus, StatDetail.Bonus);
                    foreach (int level in new[] { 10, 200, 201, 220 })
                    {
                        foreach (bool pending in new[] { false, true })
                        {
                            int expected = (pending ? 30 : 20) + (skill == CharacterStat.RunSpeed ? pending ? 3 : 2 : 0);
                            expected += Math.Max(0, level - 200) * step;
                            int actual = Catalog.AbilityCap(stats, profession, skill, level, pending ? raises : null);
                            if (expected != actual) wrong++;
                            checks++;
                        }
                    }
                }
            }
        }
        Assert.AreEqual(23184, checks);
        Assert.AreEqual(0, wrong);
    }

    [TestMethod]
    public void MissingWeightedAbilityCannotTurnIntoUnlimitedTraining()
    {
        var player = TestWorld.CreatePlayer(7);
        player.Stats.Set(CharacterStat.Level, 10);
        player.Stats.Set(CharacterStat.Breed, (int)Breed.Solitus);
        player.Stats.Set(CharacterStat.Profession, (int)Profession.Soldier);
        player.Stats.Set(CharacterStat.IP, 1000);
        player.Stats.Set(CharacterStat.BodyDevelopment, 5);
        player.Stats.Set(CharacterStat.Strength, 10);
        foreach (bool missing in new[] { true, false })
        {
            if (missing)
                player.Stats.Remove(CharacterStat.Stamina);
            else
                player.Stats.Set(CharacterStat.Stamina, (int)CharacterStat.Unset);
            Assert.IsFalse(SkillTraining.TryTrain(player, [
                new() { Value1 = CharacterStat.Strength, Value2 = 11 },
                new() { Value1 = CharacterStat.BodyDevelopment, Value2 = 6 }
            ], Catalog));
            Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.UsedIP));
            Assert.AreEqual(5, player.Stats.Get(CharacterStat.BodyDevelopment, StatDetail.Base));
            Assert.AreEqual(10, player.Stats.Get(CharacterStat.Strength, StatDetail.Base));
        }

        // G+65923 omits a nonpositive dependency bound when the input is known.
        player.Stats.Set(CharacterStat.Stamina, 0);
        Assert.AreEqual(int.MaxValue, Catalog.AbilityCap(player.Stats, Profession.Soldier, CharacterStat.BodyDevelopment, 10));
    }

    [TestMethod]
    public void DebitsImmediatelyBelowAtAndAboveTenAreAtomic()
    {
        foreach (int cost in new[] { 9, 10, 11 })
        {
            var actor = TestWorld.CreatePlayer(cost);
            actor.Stats.Set(CharacterStat.Breed, (int)Breed.Solitus);
            actor.Stats.Set(CharacterStat.Profession, (int)Profession.Soldier);
            actor.Stats.Set(CharacterStat.Level, 10);
            actor.Stats.Set(CharacterStat.IP, 10);
            actor.Stats.Set(CharacterStat.Pistol, cost);
            for (var a = CharacterStat.Strength; a <= CharacterStat.Psychic; a++)
                actor.Stats.Set(a, 10);
            Assert.AreEqual(cost <= 10, SkillTraining.TryTrain(actor,
                [new() { Value1 = CharacterStat.Pistol, Value2 = (uint)cost + 1 }], Catalog));
            Assert.AreEqual(cost <= 10 ? cost : 0, actor.Stats.GetOrZero(CharacterStat.UsedIP));
            Assert.AreEqual(cost <= 10 ? cost + 1 : cost, actor.Stats.Get(CharacterStat.Pistol, StatDetail.Base));
        }
    }

    [TestMethod]
    public void SignedTrickleAndCapAgreeWithBothFloatStoresAcrossOrdinaryInputs()
    {
        // Up to 110 percent total weight (Run Speed). Check every intermediate
        // numerator, including exact integer boundaries and both signs.
        const int limit = SkillTraining.MaxBase * 110;
        for (int weighted = -limit; weighted <= limit; weighted++)
        {
            float dependency = (float)(weighted / 100d) * 0.25f;
            if ((int)dependency != SkillCatalog.TruncateTrickle(weighted) || (int)(dependency * 8) != weighted / 50)
                Assert.Fail($"Unexpected truncation for {weighted}");
        }
    }

    [TestMethod]
    public void MissingCharacterInputsCannotBePurchasedAsDefaultPoints()
    {
        foreach (var missing in new[] { CharacterStat.Level, CharacterStat.Strength, CharacterStat.BodyDevelopment })
        {
            var actor = TestWorld.CreatePlayer(7);
            actor.Stats.Set(CharacterStat.Breed, (int)Breed.Solitus);
            actor.Stats.Set(CharacterStat.Profession, (int)Profession.Soldier);
            actor.Stats.Set(CharacterStat.Level, 10);
            actor.Stats.Set(CharacterStat.Strength, 6);
            actor.Stats.Set(CharacterStat.Stamina, 10);
            actor.Stats.Set(CharacterStat.BodyDevelopment, 5);
            actor.Stats.Set(CharacterStat.IP, 1000);
            actor.Stats.Remove(missing);
            Assert.IsFalse(SkillTraining.TryTrain(actor, [
                new() { Value1 = CharacterStat.Strength, Value2 = 7 },
                new() { Value1 = CharacterStat.BodyDevelopment, Value2 = 6 }
            ], Catalog));
            Assert.AreEqual(0, actor.Stats.GetOrZero(CharacterStat.UsedIP));
            Assert.IsFalse(actor.Stats.TryGetValue(missing, out _));
        }
    }
}
