namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Playfield;
using World = HalloweenActivationTests.World;

[TestClass]
public sealed class SpecializationTwoLootTests
{
    static readonly int[] Chapters = [226256, 226257, 226258, 226259];
    const string Outside = "DOOC DNOC SIOR WCOC DTOC WTOR SPOR COOC DIOR FOBH VSNA FODM HYNA FRDM FOZU HYEC";
    const string Redeemed = "WAOR HCEI DEOC DVOC WAOC WTOC SIOC DIOC ECOC";
    const string Unredeemed = "FONR SRPH FOJR FODO FTGU FOSH HYZU VICI POEC";
    const string Shunpike = "WAEE WTEE WAEN DEEE DVEL SIEM ECEE EWWN";

    sealed class Tickets : Random
    {
        internal int Gate;
        internal int Pick;
        public override int Next(int maxValue) => maxValue == 100 ? Gate : maxValue == 0 ? 0 : Pick % maxValue;
        public override int Next(int minValue, int maxValue) =>
            minValue == maxValue ? minValue : minValue + Gate % (maxValue - minValue);
    }

    static int Chance(string hash) => hash is "FONA" or "FOPI" or "WAEE" or "WTEE" ? 100 : 12;

    [TestMethod]
    [DataRow(4880, Outside)]
    [DataRow(4623, Redeemed)]
    [DataRow(4624, Unredeemed)]
    [DataRow(4544, "FONA FOPI")]
    [DataRow(4542, Shunpike)]
    [DataRow(4621, "WAEE WTEE")]
    [DataRow(4622, "FONA FOPI")]
    public void PlacedNpcDeathProducesLootableChapter(int field, string hashes)
    {
        var data = RequirementMaskTests.Data;
        var items = new ItemBuilder(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());
        using var world = new World(data.RootPath, new GameplaySettings
        {
            StuckLocation = new GameplayLocation { Playfield = 566, X = 1, Y = 2, Z = 3 }
        }, field, RequirementMaskTests.Catalog, items, data, bindRooms: true);
        var evaluate = typeof(HashSpawnSystem).GetMethod("EvaluateCell", BindingFlags.Instance | BindingFlags.NonPublic)!;
        int number = 0;
        foreach (string hash in hashes.Split(' '))
        {
            var point = world.Points.Single(p => p.HashText == hash);
            evaluate.Invoke(world.System, [new List<HashSpawnPoint> { point }]);
            var npc = (NpcCharacter)point.MembersSnapshot().Single();
            Assert.AreEqual(hash, npc.MobTemplate!.Hash);
            Assert.IsTrue(world.System.TryGetSpawnPoint(npc, out var actual) && actual == point, hash);
            int level = npc.Stats.Get(CharacterStat.Level);
            Assert.IsTrue(level >= point.MinLevel && level <= point.MaxLevel, hash);
            var player = TestWorld.CreatePlayer(7600 + ++number);
            var session = new RecordingZoneSession();
            session.BindPlayer(player);
            player.Session = session;
            player.Playfield = world.Playfield;
            player.Position = npc.Position;
            world.Registry.Register(player);
            world.Locality.RegisterDynel(player);
            foreach (var buff in npc.Buffs.ToArray())
                if (npc.CombatRestricted)
                    NanoRuntime.Tick(npc, buff.ExpiresAtUtc);
            // The temple libraries are NoFight. VICI also has permanent noncombat status.
            Assert.AreEqual(hash != "VICI", npc.Attackable, hash);
            bool restricted = CombatRules.IsInRestrictedGas(npc);
            if (field is 4880 or 4623 or 4624 or 4542 or 4544)
                Assert.AreEqual(hash is "SIOC" or "DIOC" or "ECOC" or "HYZU" or "VICI" or "POEC", restricted, hash);
            if (restricted)
            {
                Assert.IsFalse(CombatRules.CanAttack(player, npc), hash);
                continue;
            }
            Assert.IsTrue(CombatRules.CanAttack(player, npc), hash);
            npc.WorldKillXpCaptured = true;
            Assert.IsTrue(npc.ApplyDamage(player, npc.Stats.Get(CharacterStat.Health), HitType.Normal), hash);
            Assert.IsTrue(npc.PlayersEarnedSpoils(), hash);
            // Highest winning ticket, through the normal carried, equipment and table allocation.
            var corpse = world.Spawns.SpawnCorpse(npc, new Tickets { Gate = Chance(hash) - 1 });
            Assert.AreEqual(player.Identity, corpse.LootWinner, hash);
            session.Sent.Clear();
            Assert.IsTrue(corpse.TryUse(player), hash);
            var chapter = corpse.Loot.Content.Values.Single(item => Chapters.Contains(item.LowId));
            Assert.AreEqual(1, chapter.Quality, hash);
            var inventory = session.Sent.OfType<InventoryUpdateMessage>().Single();
            Assert.AreEqual(corpse.Identity, inventory.BagIdentity);
            Assert.AreEqual(1, inventory.Entries.Count(item => item.LowId == chapter.LowId && item.Quality == 1), hash);
        }
    }

    [TestMethod]
    public void AllPlacementLevelsResolveEachChapterAtTheEffectiveRate()
    {
        var data = new GameDataStore(new StubLogger());
        var items = new ItemTemplateCatalog(data, new StubLogger());
        var minter = new HashItemMinter(data, items, new StubItemBuilder());
        var tickets = new Tickets();
        data.InstallHashItems(HashItemCatalog.Parse(File.ReadAllText(data.HashItemsPath), tickets));
        var drops = new List<(int LowId, int HighId, int Quality)>();
        int cases = 0;
        foreach (var (field, group) in new[] { (4880, Outside), (4623, Redeemed), (4624, Unredeemed),
            (4542, Shunpike), (4544, "FONA FOPI") })
        {
            var points = data.GetPlayfieldSpawns(field).Spawns;
            foreach (string hash in group.Split(' '))
            {
                var point = points.Single(p => p.HashText == hash);
                for (int level = point.MinLevel; level <= point.MaxLevel; level++)
                {
                    Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out MobTemplate mob), hash);
                    int[] counts = new int[Chapters.Length];
                    for (int gate = 0; gate < 100; gate++)
                    for (int pick = 0; pick < 4; pick++)
                    {
                        tickets.Gate = gate;
                        tickets.Pick = pick;
                        drops.Clear();
                        LootableDynel.RollItemTable(mob.ItemTable, level, minter, Corpse.LootCapacity, 25, drops, tickets);
                        int hit = 0;
                        foreach (var drop in drops)
                        {
                            int index = Array.IndexOf(Chapters, drop.LowId);
                            if (index < 0)
                                continue;
                            Assert.AreEqual((drop.LowId, 1), (drop.HighId, drop.Quality), hash);
                            counts[index]++;
                            hit++;
                        }
                        Assert.AreEqual(gate < Chance(hash) ? 1 : 0, hit, $"{hash} level {level}, ticket {gate}");
                    }
                    Assert.IsTrue(counts.All(count => count == Chance(hash)), $"{hash} level {level}");
                    cases++;
                }
            }
        }
        Assert.AreEqual(184, cases);
    }
}
