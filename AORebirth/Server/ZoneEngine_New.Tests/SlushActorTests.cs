namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;

[TestClass]
public sealed class SlushActorTests
{
    static readonly int[] Social = [284613, 274313, 304218, 289447, 284717, 289532,
        273999, 274003, 274002, 285057, 259929, 294047];
    static readonly int[] Special = [296545, 259931, 304222, 304221, 259897, 259939, 284715];

    [TestMethod]
    [DataRow("S7DB", "Dust Brigade Excavator", 26090, "DIBP", 294062, 294058, 60071, 105, 955)]
    [DataRow("S7DO", "Dust Brigade Trooper", 26092, "DTBC", 304360, 294058, 60071, 105, 955)]
    [DataRow("S7GS", "Gelid Spinetooth", 226557, "DIBP", 294062, 294058, 69313, 76, 1242)]
    [DataRow("S7IS", "Bleeding Shadow", 209125, "DTBC", 294062, 294058, 73934, 127, 955)]
    [DataRow("S7ME", "Malah-Efewel", 209245, "DTBC", 294062, 294058, 73934, 127, 955)]
    [DataRow("S7LS", "Lethargic Spinetooth", 226557, "W6GR", 304340, 294059, 138626, 200, 478)]
    [DataRow("S7IG", "Ice Golem", 95384, "W6GR", 304340, 294059, 184834, 200, 955)]
    [DataRow("S7AD", "Afreet Deavello", 209448, "W6GR", 294065, 294059, 184834, 200, 955)]
    public void CombatantsUseSoloHealthAndTheirOwnWeaponAndIdentity(
        string hash, string name, int body, string health, int weapon, int onHit, int measuredHealth, int scale, int speed)
    {
        var data = RequirementMaskTests.Data;
        var catalog = RequirementMaskTests.Catalog;
        var builder = new ItemBuilder(catalog, new StubInstanceIdAllocator(), new StubLogger());
        using var world = new HalloweenActivationTests.World(data.RootPath, new GameplaySettings(),
            8070, catalog, builder, data);
        foreach (int level in new[] { 1, 100, 220, 230, 231, 232 })
        {
            Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var actor));
            // The source donors can acquire their own new observed points independently.
            var anchors = health switch
            {
                "W6GR" => (125, 26738, 173334),
                "DIBP" => (25, 13369, 86667),
                _ => (20, 10695, 69333)
            };
            double scaled = level <= 150
                ? anchors.Item1 + (anchors.Item2 - anchors.Item1) * ((level - 1) / 149.0)
                : anchors.Item2 + (anchors.Item3 - anchors.Item2) * ((level - 150) / 150.0);
            Assert.AreEqual(name, actor.Name);
            Assert.AreEqual(body, actor.Stats[(int)CharacterStat.MonsterData]);
            Assert.AreEqual(level, actor.Stats[(int)CharacterStat.Level]);
            int hp = level == 231 ? measuredHealth : (int)Math.Round(scaled, MidpointRounding.AwayFromZero);
            Assert.AreEqual(135, actor.Stats[(int)CharacterStat.NPCFamily]);
            if (level == 231)
            {
                Assert.AreEqual(scale, actor.Stats[(int)CharacterStat.Scale]);
                Assert.AreEqual(speed, actor.Stats[(int)CharacterStat.RunSpeed]);
                Assert.AreEqual(0, actor.Stats[(int)CharacterStat.AggDef]);
            }
            Assert.AreEqual(hp, actor.Stats[(int)CharacterStat.MaxHealth]);
            Assert.AreEqual(hp, actor.Stats[(int)CharacterStat.Health]);
            Assert.AreEqual(0, actor.Stats[(int)CharacterStat.Cash]);
            Assert.AreEqual(0, actor.Stats[(int)CharacterStat.XP]);
            Assert.AreEqual(health == "W6GR", actor.Has(NpcFeature.Boss));
            Assert.AreEqual(onHit != 0, actor.Has(NpcFeature.UseOnHitWeaponRatings));
            var npc = world.Spawns.SpawnMob(actor, new(225, 7, 177), level: level,
                spawnHash: hash, attachDefaultBrain: false);
            Assert.IsTrue(npc.Attackable);
            if (hash == "S7DO")
            {
                Assert.AreEqual(304252, npc.VisualRightHand!.LowId);
                Assert.AreEqual(1, npc.VisualRightHand.Quality);
            }
            var armed = npc.Weapons.Values.Single(w => w.Item?.LowId == weapon).Item!;
            Assert.AreEqual(100, armed.Definition.Attack[CharacterStat.MartialArts]);
            if (onHit != 0)
                Assert.IsTrue(armed.SpellList[EventType.OnHit].Any(row => row.Is(FunctionType.CastChance)
                    && row.TryReadInt(0, out int id) && id == onHit && row.TryReadInt(1, out int chance) && chance == 100));
        }
    }

    [TestMethod]
    public void MarkersArePassiveAndNeverEquipSecondaryDamageOrLoot()
    {
        var data = RequirementMaskTests.Data;
        foreach (var (hash, model) in new[] { ("S7CR", 302651), ("S7FF", 302651), ("S7UI", 269727) })
        foreach (int level in new[] { 1, 100, 220, 230, 231, 232 })
        {
            Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var actor));
            Assert.AreEqual(model, actor.Stats[(int)CharacterStat.MonsterData]);
            Assert.IsTrue(actor.Has(NpcFeature.NoCombat) && actor.Has(NpcFeature.NoMove));
            Assert.AreEqual(0, actor.Stats[(int)CharacterStat.BreedHostility]);
            Assert.AreEqual(0, actor.Equipment.Count);
            Assert.AreEqual(0, actor.ItemTable.Count);
        }
    }

    [TestMethod]
    public void EveryLootTicketUsesTheCorrectSourceQualityAndItemRestrictions()
    {
        var data = RequirementMaskTests.Data;
        var items = QuestDungeonDestinationTests.RuntimeItems.Value;
        var minter = new HashItemMinter(data, items, new ItemBuilder(items, new StubInstanceIdAllocator(), new StubLogger()));
        var drops = new List<LootableDynel.RolledLoot>();
        foreach (string hash in new[] { "S7GS", "S7IS", "S7ME", "S7DO", "S7DB", "S7LS", "S7IG", "S7AD" })
        foreach (int level in new[] { 1, 100, 220, 300 })
        {
            Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var actor));
            bool boss = hash is "S7LS" or "S7IG" or "S7AD";
            bool gear = boss || hash is "S7DB" or "S7DO";
            int[] extra = hash switch
            {
                "S7GS" => new[] { 289552, 296558, 294040 },
                "S7IS" => [284658, 294669],
                "S7ME" => [294443, 296557, 289461],
                "S7DO" => [274174, 294530, 284718],
                "S7DB" => [296544, 205839, 304220],
                "S7LS" => [284651, 289461, 296544],
                "S7IG" => [294034, 296955, 296581],
                "S7AD" => [259904, 284657, 284658, 274174],
                _ => throw new InvalidOperationException(hash)
            };
            Assert.AreEqual(boss ? (hash == "S7LS" ? 4 : 5) : gear ? 3 : 2, actor.ItemTable.Count);
            bool merged = hash is "S7LS" or "S7AD";
            Assert.AreEqual(merged ? hash + "MAIN" : boss ? "S7FEST" : "S7SOC", actor.ItemTable[0].Hash);
            if (gear) Assert.AreEqual("S7GEAR", actor.ItemTable[1].Hash);
            int side = merged ? 1 : 0;
            foreach (var row in actor.ItemTable)
            {
                bool equipment = row.Hash == "S7GEAR";
                bool supplemental = row.Hash.StartsWith(hash + "SIDE", StringComparison.Ordinal);
                int[] expected = equipment ? [304238, 304240, 304242, 304244, 304246, 304248, 304250, 304252]
                    : supplemental ? (boss ? [extra[side++]] : extra)
                    : merged ? [.. Social, .. Special, extra[0]]
                    : boss ? [.. Social, .. Special] : Social;
                Assert.AreEqual(equipment ? (boss ? (50, 100) : (1, 8))
                    : (boss ? (supplemental ? 50 : 100, 100) : (25, 100)), (row.Chance, row.ChanceOutOf));
                Assert.IsTrue(row.WeightedPool && row.Repeats == 1);
                Assert.AreEqual(equipment ? (int?)0 : null, row.QualityRadius);
                var members = minter.GetEquipmentLootMembers(row.Hash)!;
                Assert.AreEqual(expected.Length, members.Count(m => m.MinCenter <= level && m.MaxCenter >= level));
                Assert.IsTrue(members.All(member => member.Weight == 1));
                void Roll(int chance, int ticket)
                {
                    drops.Clear();
                    LootableDynel.RollLoot([row], null, null, false, level, minter, Corpse.LootCapacity,
                        0, drops, new ChristmasLootTests.Draw(chance, ticket));
                }
                if (row.Chance < row.ChanceOutOf)
                {
                    Roll(row.Chance, 0);
                    Assert.AreEqual(0, drops.Count);
                }
                for (int ticket = 0; ticket < expected.Length; ticket++)
                {
                    Roll(row.Chance - 1, ticket);
                    // The capped pool keeps the fixed weapon first at and above QL220.
                    int id = equipment && level >= 220 ? (ticket == 0 ? 304252 : expected[ticket - 1] + 1) : expected[ticket];
                    bool armor = id is >= 304238 and <= 304251;
                    var drop = drops.Single();
                    Assert.AreEqual((id, armor && level < 220 ? id + 1 : id, armor ? Math.Min(level, 220) : 1),
                        (drop.LowId, drop.HighId, drop.Quality), hash);
                    foreach (int endpoint in new[] { drop.LowId, drop.HighId }.Distinct())
                    {
                        var item = items.Require(endpoint);
                        if (extra.Contains(id))
                        {
                            Assert.IsTrue((UseTargetRules.CanOf(item) & CanFlags.Carry) != 0, item.Name);
                            continue;
                        }
                        Assert.AreEqual(id is 259897 or 259929 or 259931 or 259939 or 274313 or 284715 or 304218,
                            (item.Flags & (int)ItemFlags.Unique) != 0, item.Name);
                        Assert.AreEqual(id is not (284613 or 285057 or 289447 or 289532),
                            (item.Flags & (int)ItemFlags.NoDrop) != 0, item.Name);
                        Assert.AreEqual(CanFlags.Carry, UseTargetRules.CanOf(item) & (CanFlags.Carry | CanFlags.Stackable));
                    }
                }
            }
        }
    }
}
