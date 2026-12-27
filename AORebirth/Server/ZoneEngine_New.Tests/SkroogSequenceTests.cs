namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Quests;

[TestClass]
public sealed class SkroogSequenceTests
{
    [TestMethod]
    public void NativePlacementProgramsAndAllFourTeleportsRemainAligned()
    {
        using var f = new QuestDungeonDestinationTests.Fixture();
        var root = f.Quests.InstanceFor(8080)!;
        var seq = root.Instance!.Sequence!;
        var policy = f.GameData.GetPlayfieldMetaData(8080)!.RaidInstance!;
        Assert.IsTrue(policy.SoloOnly && policy.IsValid(8080));
        Assert.AreEqual(791, policy.ReturnPlayfield);
        Assert.AreEqual("1YRS", root.Hash);
        Assert.AreEqual("FACG", root.Objective.Npc);
        Assert.AreEqual(105451, root.QasInstance);
        Assert.AreEqual("S8CD", root.NextStep);
        Assert.AreEqual(1 << 20, root.RequiredCount);
        Assert.IsTrue(root.IsNoDelete);
        var actor = seq.Stages.SelectMany(s => s.Actors).OrderBy(m => m.Slot).ToArray();
        var items = new ItemBuilder(QuestDungeonDestinationTests.RuntimeItems.Value, new StubInstanceIdAllocator(), new StubLogger());
        foreach (int id in new[] { 304805, 304806 })
        {
            var rows = items.CreateTemplate(id, id, id == 304805 ? 1 : 300).SpellList[EventType.OnTerminate];
            Assert.AreEqual(18, rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                Assert.IsTrue(row.TryReadString(0, out string key) && key == actor[i].Source);
                for (int axis = 0; axis < 3; axis++)
                    Assert.IsTrue(row.TryReadInt(axis + 2, out int v) && v == actor[i].Position[axis]);
                Assert.IsTrue(row.TryReadInt(5, out int angle) && angle == actor[i].Facing);
            }
        }

        CollectionAssert.AreEqual(new[] { 16, -1, 17, 0 }, seq.Stages.Select(s => s.BossSlot).ToArray());
        CollectionAssert.AreEqual(new[] { "ELEP", "LEPO", "EPOR", "KLNL" }, seq.Stages.Select(s => s.GateSource).ToArray());
        Assert.IsTrue(seq.Stages[1].Cleared(0));
        Assert.IsTrue(actor[19].AfterBoss);
        Assert.AreEqual(21.455f, actor[0].GroundY!.Value);
        Assert.AreEqual(21.445f, seq.Stages[3].GatePosition[1]);
        Assert.AreEqual(5, actor[18].LevelFor(10, 10));
        Assert.AreEqual(215, actor[18].LevelFor(219, 219));
        Assert.AreEqual(230, actor[18].LevelFor(220, 220));
        Assert.AreEqual(228, seq.ActorLevel(220));
        int mask = (1 << 16) | (1 << 17);
        Assert.IsFalse(seq.AllBossesDefeated(mask));
        Assert.IsTrue(seq.AllBossesDefeated(mask | 1));
        for (int i = 0; i < seq.Stages.Length; i++)
        {
            int id = seq.Stages[i].Portal;
            Assert.AreEqual(304811 + i, id);
            var door = items.CreateTemplate(id, id, 1).SpellList[EventType.OnUse].Single();
            Assert.IsTrue(door.Is(FunctionType.Teleport));
            Assert.IsTrue(door.TryReadInt(3, out int field) && field == (i == 3 ? 791 : 0));
        }
        var bad = new QuestSequence { Stages = [seq.Stages[1]] };
        Assert.ThrowsExactly<InvalidDataException>(() => bad.Validate("TEST"));
    }

    [TestMethod]
    [DataRow("S8SP", 247879, 22016, 1015, 50)]
    [DataRow("S8CO", 260280, 35225, 1015, 100)]
    [DataRow("S8HG", 294110, 8146, 1014, 130)]
    [DataRow("S8GE", 251784, 128031, 1015, 200)]
    [DataRow("S8SE", 304794, 192047, 1015, 400)]
    [DataRow("S8FA", 304718, 230456, 1015, 200)]
    [DataRow("S8DE", 251781, 441, 1015, 75)]
    [DataRow("S8SL", 40059, 45483, 8, 127)]
    public void MeasuredAnchorsRetainFamiliesAppearanceAttacksAndAlienCredit(
        string hash, int model, int hp, int family, int scale)
    {
        var data = RequirementMaskTests.Data;
        var items = RequirementMaskTests.Catalog;
        var builder = new ItemBuilder(items, new StubInstanceIdAllocator(), new StubLogger());
        using var world = new HalloweenActivationTests.World(data.RootPath, new GameplaySettings(),
            8080, items, builder, data);
        int level = hash == "S8SL" ? 230 : 228;
        Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var template));
        int Stat(CharacterStat stat) => template.Stats[(int)stat];
        Assert.AreEqual(hp, Stat(CharacterStat.MaxHealth));
        Assert.AreEqual(hp, Stat(CharacterStat.Health));
        Assert.AreEqual(model, Stat(CharacterStat.MonsterData));
        Assert.AreEqual(scale, Stat(CharacterStat.Scale));
        Assert.AreEqual(family, Stat(CharacterStat.NPCFamily));
        Assert.AreEqual(family == 1015, template.Has(NpcFeature.Invader));
        Assert.AreEqual(hash is "S8GE" or "S8SE" or "S8FA", template.Has(NpcFeature.Boss));
        if (hash == "S8FA")
            Assert.AreEqual(3, template.TextureOverrides.Count);
        if (hash == "S8SL")
            return;
        var npc = world.Spawns.SpawnMob(template, new(17, 2, 38), level: level, spawnHash: hash, attachDefaultBrain: false);
        Assert.IsTrue(npc.Attackable);
        int attack = hash == "S8SE" ? 304815 : 294062;
        var armed = npc.Weapons.Values.Single(w => w.Item?.LowId == attack).Item!;
        Assert.IsTrue(armed.SpellList[EventType.OnHit].Any(row => row.Is(FunctionType.CastChance)
            && row.TryReadInt(0, out int id) && id == 294058));
    }

    [TestMethod]
    public void DecoyUsesItsFixedDamageSpellOnlyFromTheDonorSkillThreshold()
    {
        var data = RequirementMaskTests.Data;
        Assert.IsTrue(MonsterCombatRulesCatalog.For(data.RootPath).TryGet("S8DE", out var rules));
        var spell = rules.AttackNano!;
        Assert.AreEqual(125763, spell.NanoId);
        Assert.IsTrue(spell.MinimumLevel > 26 && spell.MinimumLevel <= 228);
        bool Qualifies(int level)
        {
            Assert.IsTrue(data.TryResolveMobTemplate("S8DE", level, out var actor));
            return actor.Stats[130] > 750 && actor.Stats[129] > 679;
        }
        Assert.IsFalse(Qualifies(spell.MinimumLevel - 1));
        Assert.IsTrue(Qualifies(spell.MinimumLevel));
    }

    [TestMethod]
    public void OfficerLootHasSeparateSlotPoliciesAndOnlyTheAdmiralDropsTheList()
    {
        var data = RequirementMaskTests.Data;
        var items = QuestDungeonDestinationTests.RuntimeItems.Value;
        var minter = new HashItemMinter(data, items, new ItemBuilder(items, new StubInstanceIdAllocator(), new StubLogger()));
        var drops = new List<LootableDynel.RolledLoot>();
        int[] common = [304818, 304819, 284690, 304820, 304821, 259929, 274174, 259904, 296544];
        foreach (var (hash, extra, minimum) in new[]
        {
            ("S8GE", new[] { 294521 }, 1),
            ("S8SE", new[] { 205840, 294040, 304790 }, 2),
            ("S8FA", new[] { 304788, 274002, 300837, 304822 }, 5)
        })
        {
            Assert.IsTrue(data.TryResolveMobTemplate(hash, 228, out var actor));
            var seen = new HashSet<int>();
            foreach (int chance in new[] { 0, 99 })
            for (int ticket = 0; ticket < common.Length + extra.Length; ticket++)
            {
                drops.Clear();
                LootableDynel.RollLoot(actor.ItemTable, null, null, false, 228, minter, Corpse.LootCapacity,
                    0, drops, new ChristmasLootTests.Draw(chance, ticket));
                int noses = hash == "S8SE" && chance == 0 ? 2 : 0;
                int lists = hash == "S8FA" && chance == 0 ? 1 : 0;
                Assert.AreEqual(minimum + noses + lists, drops.Count);
                Assert.AreEqual(noses, drops.Count(d => d.LowId == 304790 && d.Quality == 100));
                Assert.AreEqual(lists, drops.Count(d => d.LowId == 304822));
                Assert.AreEqual(minimum + lists, drops.Where(d => d.Quality == 1).Select(d => d.LowId).Distinct().Count());
                seen.UnionWith(drops.Select(drop => drop.LowId));
            }
            CollectionAssert.AreEquivalent(common.Concat(extra).ToArray(), seen.ToArray());
        }
    }

    [TestMethod]
    public void EntranceRequiresAnUnexpiredSeasonalAssignment()
    {
        var clock = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
        using var f = new QuestDungeonDestinationTests.Fixture(now: () => clock);
        var settings = new GameplaySettings { Events = new GameplayEvents {
            Seasonal = new Dictionary<string, SeasonalEvent> { ["christmas_all"] = new()
            { Mode = "manual", Categories = new Dictionary<string, bool> { ["christmas_quests"] = true } } } } };
        bool Enter() => f.Quests.CanEnterInstance(f.Player, 8080, settings);
        Assert.IsFalse(Enter());
        Assert.IsTrue(f.Quests.TryAssignTemplate(f.Player, "1YRS", out _));
        Assert.IsTrue(Enter());
        Assert.IsFalse(f.Quests.CanEnterInstance(f.Player, 8080, new GameplaySettings()));
        Assert.IsFalse(f.Quests.TryComplete(f.Player, "1YRS", out _));
        clock = clock.AddHours(24);
        Assert.IsFalse(Enter());
        Assert.IsTrue(f.Quests.TryAssignTemplate(f.Player, "1YRS", out _));
        var entry = f.Quests.GetLog(f.Player).Quests["1YRS"];
        var journal = QuestJournal.Build(f.Player, entry, false)!.Quests.Single();
        Assert.AreEqual(1026, journal.Flags);
        Assert.AreEqual(QuestJournal.FourCc("FACG"), journal.QuestActions.Single().UnknownId2.Instance);
        entry.Progress = entry.RequiredCount;
        entry.State = QuestState.Completed;
        entry.LastSavedUtc = clock;
        clock = clock.AddMinutes(3);
        f.Quests.Restore(f.Player);
        var wait = f.Quests.GetLog(f.Player).Quests["S8CD"];
        Assert.AreEqual(105452, wait.Template.QasInstance);
        Assert.AreEqual(entry.LastSavedUtc.AddMinutes(20), wait.ExpiresAtUtc!.Value);
        clock = entry.LastSavedUtc.AddMinutes(20).AddTicks(-1);
        Assert.IsFalse(f.Quests.TryAssignTemplate(f.Player, "1YRS", out _));
        clock = clock.AddTicks(1);
        Assert.IsTrue(f.Quests.TryAssignTemplate(f.Player, "1YRS", out _));
        Assert.IsTrue(Enter());
    }
}
