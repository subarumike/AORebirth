namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Quests;
using World = HalloweenActivationTests.World;

[TestClass]
public sealed class SidedImmortalTests
{
    const int Equipment = 242892;
    const int Immortal = 242890;
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly MethodInfo Evaluate = typeof(HashSpawnSystem).GetMethod("EvaluateCell", Hidden)!;
    static readonly MethodInfo Sleep = typeof(HashSpawnSystem).GetMethod("DespawnForSleep", Hidden)!;
    static readonly MethodInfo Spawn = typeof(HashSpawnSystem).GetMethod("TrySpawn", Hidden)!;

    static World Field(int id) => new(RequirementMaskTests.Data.RootPath, new GameplaySettings
        {
            StuckLocation = new GameplayLocation { Playfield = 566, X = 1, Y = 2, Z = 3 }
        }, id, RequirementMaskTests.Catalog,
        new ItemBuilder(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger()),
        RequirementMaskTests.Data);

    static NpcCharacter Wake(World world, HashSpawnPoint point)
    {
        Evaluate.Invoke(world.System, [new List<HashSpawnPoint> { point }]);
        return (NpcCharacter)point.MembersSnapshot().Single();
    }

    static Buff Protected(NpcCharacter npc, Player player)
    {
        Assert.IsNotNull(npc.Brain);
        Assert.AreEqual(1, npc.Equipment.Content.Values.Count(i => i.LowId == Equipment));
        var buff = npc.Buffs.Single(b => b.Id == Immortal);
        Assert.AreEqual(npc.Identity, buff.Source);
        Assert.AreEqual(38000, buff.DurationCentiseconds);
        Assert.IsTrue(npc.CombatRestricted);
        Assert.IsFalse(npc.Attackable);
        Assert.IsFalse(CombatRules.CanAttack(npc, player));
        Assert.IsFalse(CombatRules.CanAttack(player, npc));
        var spawn = npc.BuildSpawnMessage();
        Assert.IsTrue(spawn.CharacterFlags.HasFlag(CharacterFlags.HasBlueName));
        Assert.AreEqual(0, (int)spawn.CharacterFlags & (int)ItemFlags.CanBeAttacked);
        Assert.AreEqual(buff.NanoInstance, spawn.ActiveNanos.Single(row => row.NanoIdentity.Instance == Immortal).NanoInstance);
        int hp = npc.Stats.Get(CharacterStat.Health);
        Assert.IsFalse(npc.ApplyDamage(player, hp, HitType.Normal));
        Assert.AreEqual(hp, npc.Stats.Get(CharacterStat.Health));
        Assert.IsFalse(npc.IsInCombat);
        return buff;
    }

    static void Expire(NpcCharacter npc, Player player)
    {
        var buff = Protected(npc, player);
        npc.RebaseStats();
        Assert.AreSame(buff, Protected(npc, player));
        NanoRuntime.Tick(npc, buff.ExpiresAtUtc.AddMilliseconds(-1));
        Assert.IsFalse(npc.Attackable);
        npc.Stats.DrainDirty();
        NanoRuntime.Tick(npc, buff.ExpiresAtUtc);
        Assert.IsTrue(npc.Attackable);
        Assert.IsFalse(npc.CombatRestricted);
        var update = npc.Stats.DrainDirty().Single(stat => stat.Value1 == CharacterStat.Flags);
        npc.RebaseStats();
        var spawn = npc.BuildSpawnMessage();
        Assert.AreEqual((uint)spawn.CharacterFlags, update.Value2);
        Assert.IsFalse(spawn.CharacterFlags.HasFlag(CharacterFlags.HasBlueName));
        Assert.AreNotEqual(0, (int)spawn.CharacterFlags & (int)ItemFlags.CanBeAttacked);
        Assert.IsFalse(spawn.ActiveNanos.Any(row => row.NanoIdentity.Instance == Immortal));
    }

    static IEnumerable<(string Hash, string Fields)> Placements =>
    [
        ("ECAB", "4312"),
        ("SUAA", "4676"),
        ("PRYU", "4311"),
        ("ECEE", "4542,4621"),
        ("DEEE", "4542,4621"),
        ("EWWN", "4542,4621"),
        ("SIEM", "4542,4621"),
        ("DOEL", "4505,4540"),
        ("DIEN", "4505,4540"),
        ("WTEL", "4543"),
        ("ACEN", "4504,4541"),
        ("FOEN", "4678"),
        ("SUEL", "4543"),
        ("DVEI", "4543"),
        ("WAEL", "4505,4540"),
        ("SIEE", "4505,4540"),
        ("WTEE", "4542,4621"),
        ("FOJO", "4544"),
        ("HYWO", "4544"),
        ("FOCH", "4544"),
        ("FRHE", "4543,4622"),
        ("HYIX", "4543,4622"),
        ("VIDO", "4543,4622,4630"),
        ("FLYI", "4543"),
        ("FOPI", "4544,4622"),
        ("FL1M", "4544,4622"),
        ("PPNS", "4544,4622"),
        ("VIJO", "4544"),
        ("XUSH", "4544"),
        ("ADPI", "4504,4541"),
        ("ECOC", "4623"),
        ("DIOC", "4623"),
        ("SIOA", "4682"),
        ("POEC", "4624"),
        ("HYUA", "4683"),
        ("POMN", "4626"),
        ("VIBT", "4686"),
        ("ECGI", "4625"),
        ("SIGI", "4625"),
        ("DNGL", "4684"),
        ("DECA", "4627"),
        ("SPPU", "4628"),
        ("FLYT", "4628"),
    ];

    public static IEnumerable<object[]> PlacementCases => Placements.Select(p => new object[] { p.Hash, p.Fields });

    [TestMethod]
    [DynamicData(nameof(PlacementCases), DynamicDataSourceType.Property)]
    public void AuthoredSpawnThroughCorpseAndRespawn(string hash, string fields)
    {
        foreach (int id in fields.Split(',').Select(int.Parse))
        {
            using var world = Field(id);
            var point = world.Points.Single(p => p.HashText == hash);
            var player = TestWorld.CreatePlayer(7310);
            var session = new RecordingZoneSession();
            session.BindPlayer(player);
            player.Session = session;
            player.Playfield = world.Playfield;
            player.Position = point.Sites[0].Centre;
            world.Registry.Register(player);
            world.Locality.RegisterDynel(player);

            var first = Wake(world, point);
            Assert.AreEqual(hash, first.MobTemplate!.Hash);
            var buff = Protected(first, player);
            first.StartFighting(player.Identity, 0);
            player.StartFighting(first.Identity, 0);
            Assert.IsFalse(first.IsInCombat);
            Assert.IsFalse(player.IsInCombat);
            buff.Shorten(TimeSpan.FromSeconds(100));
            DateTime deadline = buff.ExpiresAtUtc;
            Sleep.Invoke(world.System, [point]);
            Assert.AreEqual(0, point.MemberCount);
            var awake = Wake(world, point);
            Assert.AreNotEqual(first.Identity, awake.Identity);
            Assert.AreEqual(deadline, Protected(awake, player).ExpiresAtUtc);
            Expire(awake, player);

            Sleep.Invoke(world.System, [point]);
            var npc = Wake(world, point);
            Assert.IsTrue(npc.Attackable);
            Assert.IsFalse(npc.TryGetBuff(Immortal, out _));
            bool safe = CombatRules.IsInRestrictedGas(npc);
            if (id is 4676 or 4678 or 4682 or 4683 or 4684 or 4686)
                Assert.IsTrue(safe);
            if (safe)
            {
                Assert.IsFalse(CombatRules.CanAttack(player, npc));
                Assert.IsFalse(CombatRules.CanAttack(npc, player));
                // Isolate the actor's combat lifecycle from the protected district in this test world only.
                typeof(Playfield).GetField("<FightModes>k__BackingField", Hidden)!.SetValue(world.Playfield, DistrictFightModes.None);
            }
            Assert.IsTrue(CombatRules.CanAttack(player, npc));
            Assert.IsTrue(CombatRules.CanAttack(npc, player));
            Assert.IsTrue(npc.Weapons.Count > 0);
            npc.StartFighting(player.Identity, 0);
            Assert.AreEqual(player.Identity, npc.FightingTarget);
            int hp = npc.Stats.Get(CharacterStat.Health);
            Assert.IsFalse(npc.ApplyDamage(player, 1, HitType.Normal));
            Assert.AreEqual(hp - 1, npc.Stats.Get(CharacterStat.Health));
            npc.WorldKillXpCaptured = true;
            Assert.IsTrue(npc.ApplyDamage(player, hp, HitType.Normal));
            DateTime beforeSwap = DateTime.UtcNow;
            npc.Tick(Character.CorpseSwapDelayMilliseconds / 1000d);
            var corpse = world.Registry.Dynels().OfType<Corpse>().Single();
            Assert.AreEqual(npc.Identity, corpse.Owner);
            Assert.IsTrue(corpse.TryUse(player));
            Assert.IsTrue(corpse.IsOpen);
            Assert.IsFalse(corpse.Loot.Content.Values.Any(item => item.LowId == Equipment));
            Assert.AreEqual(HashSpawnState.Dead, point.State);
            Assert.IsTrue(point.NextSpawnTime >= beforeSwap.AddSeconds(point.RespawnTimeSeconds));
            Assert.IsTrue(point.NextSpawnTime <= DateTime.UtcNow.AddSeconds(point.RespawnTimeSeconds));
            Evaluate.Invoke(world.System, [new List<HashSpawnPoint> { point }]);
            Assert.AreEqual(0, point.MemberCount);
            point.NextSpawnTime = DateTime.UtcNow.AddMilliseconds(-1);
            // Simulate a successful chance roll at the deadline for probabilistic placements.
            Assert.IsTrue((bool)Spawn.Invoke(world.System, [point, point.RespawnChance < 100])!);
            var next = (NpcCharacter)point.MembersSnapshot().Single();
            Assert.AreNotEqual(npc.Identity, next.Identity);
            Assert.IsTrue(Protected(next, player).ExpiresAtUtc > deadline);
        }
    }

    [TestMethod]
    public void AllBandsResolveOneNativeCastAndExpire()
    {
        var data = RequirementMaskTests.Data;
        var rules = MonsterCombatRulesCatalog.For(data.RootPath);
        rules.ValidateEncounterReferences(RequirementMaskTests.Catalog, data);
        using var world = Field(4312);
        var player = TestWorld.CreatePlayer(7320);
        int total = 0;
        foreach (var (hash, _) in Placements)
        {
            foreach (var band in data.LoadedNpcTemplates.EquipmentBands(hash))
            {
                Assert.IsTrue(data.TryResolveMobTemplate(hash, band.Level, out var template), hash);
                var npc = world.Spawns.SpawnMob(template, new(10, 10, 10), level: band.Level, spawnHash: hash);
                Expire(npc, player);
                Assert.IsTrue(CombatRules.CanAttack(player, npc), hash);
                Assert.IsTrue(CombatRules.CanAttack(npc, player), hash);
                total++;
            }
        }
        Assert.AreEqual(53, total);
    }

    [TestMethod]
    [DataRow(4312, "ECAB")]
    [DataRow(4543, "SUEL")]
    public void ExistingObserverReceivesExpiryWithoutReentering(int field, string hash)
    {
        using var world = Field(field);
        var npc = Wake(world, world.Points.Single(p => p.HashText == hash));
        var player = TestWorld.CreatePlayer(7410);
        var session = new RecordingZoneSession();
        session.BindPlayer(player);
        player.Session = session;
        player.Playfield = world.Playfield;
        player.Position = npc.Position;
        world.Registry.Register(player);
        world.Locality.RegisterDynel(player);
        world.Locality.ActivatePlayerVisibility(player);
        var initial = session.Sent.OfType<SimpleCharFullUpdateMessage>().Single(x => x.Identity == npc.Identity);
        Assert.IsTrue(initial.CharacterFlags.HasFlag(CharacterFlags.HasBlueName));
        Assert.AreEqual(0, (int)initial.CharacterFlags & (int)ItemFlags.CanBeAttacked);
        npc.FlushDirtyStats();
        session.Sent.Clear();
        NanoRuntime.Tick(npc, npc.Buffs.Single(b => b.Id == Immortal).ExpiresAtUtc);
        npc.FlushDirtyStats();
        var flags = session.Sent.OfType<StatMessage>().Where(x => x.Identity == npc.Identity)
            .SelectMany(x => x.Stats).Single(s => s.Value1 == CharacterStat.Flags);
        Assert.AreEqual((uint)npc.BuildSpawnMessage().CharacterFlags, flags.Value2);
        Assert.AreNotEqual(0u, flags.Value2 & (uint)ItemFlags.CanBeAttacked);
        Assert.AreEqual(0u, flags.Value2 & (uint)CharacterFlags.HasBlueName);
        Assert.IsFalse(session.Sent.OfType<SimpleCharFullUpdateMessage>().Any());
    }

    [TestMethod]
    public void ProtectedQuestTargetAdvancesFollowTheTrail()
    {
        var dao = new FindItemRewardTests.CompletionDao();
        using var snapshots = new CharacterSnapshotService(dao, dao, new StubLogger());
        using var f = new QuestDungeonDestinationTests.Fixture(dao, snapshots: snapshots);
        dao.Fixture = f;
        using var world = Field(4543);
        var npc = Wake(world, world.Points.Single(p => p.HashText == "WTEL"));
        f.Player.Playfield = world.Playfield;
        f.Player.Position = npc.Position;
        f.Player.Stats.Set(CharacterStat.Level, 70);
        Assert.IsTrue(f.GameData.TryGetXpLevel(70, out var level));
        f.Player.Stats.Set(CharacterStat.XP, level.FloorXp);
        var quests = f.CreateTemplateQuestService(dao, snapshots);
        Assert.IsTrue(quests.TryAssignTemplate(f.Player, "3UGW", out string result), result);
        var buff = Protected(npc, f.Player);
        quests.OnNpcTargeted(f.Player, npc);
        Assert.AreEqual(QuestState.Completed, quests.GetLog(f.Player).Quests["3UGW"].State);
        Assert.AreSame(buff, Protected(npc, f.Player));
    }

    [TestMethod]
    public void RejectHostileNanoAndPetUntilExpiry()
    {
        using var world = Field(4312);
        var npc = Wake(world, world.Points.Single(p => p.HashText == "ECAB"));
        var player = TestWorld.CreatePlayer(7400);
        player.Playfield = world.Playfield;
        player.Position = npc.Position;
        world.Registry.Register(player);
        world.Locality.RegisterDynel(player);
        var items = new StubItemBuilder();
        var pet = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 7401 }, items);
        pet.BindPet(new Core.Pets.PetController(player, 1, "PET1", 40, null));
        var hostile = TestNanos.Create(930011, can: CanFlags.ApplyOnHostile);
        bool Cast() => NanoRuntime.ApplyChild(player, npc, hostile, items, new StubInventoryRepository(), DateTime.UtcNow);
        Assert.IsFalse(CombatRules.CanAttack(pet, npc));
        Assert.IsFalse(Cast());
        Expire(npc, player);
        Assert.IsTrue(CombatRules.CanAttack(pet, npc));
        Assert.IsTrue(Cast());
    }

    static HashSpawnPoint KillFirst(World world)
    {
        var point = world.Points.Single(p => p.HashText == "ECAB");
        var npc = Wake(world, point);
        var player = TestWorld.CreatePlayer(7351);
        Expire(npc, player);
        npc.WorldKillXpCaptured = true;
        Assert.IsTrue(npc.ApplyDamage(player, npc.Stats.Get(CharacterStat.Health), HitType.Normal));
        npc.Tick(Character.CorpseSwapDelayMilliseconds / 1000d);
        Assert.AreEqual(HashSpawnState.Dead, point.State);
        Evaluate.Invoke(world.System, [new List<HashSpawnPoint> { point }]);
        Assert.AreEqual(0, point.MemberCount);
        return point;
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(120)]
    [DataRow(380)]
    [DataRow(600)]
    public void RespawnProtectionAgesFromDeadlineWhileCellSleeps(int elapsed)
    {
        using var world = Field(4312);
        var point = KillFirst(world);
        DateTime due = DateTime.UtcNow.AddSeconds(-elapsed);
        point.NextSpawnTime = due;
        for (int pass = 0; pass < 3; pass++)
        {
            var npc = Wake(world, point);
            npc.RebaseStats();
            if (elapsed < 380)
            {
                var buff = Protected(npc, TestWorld.CreatePlayer(7352));
                Assert.AreEqual(due.AddSeconds(380), buff.ExpiresAtUtc);
                var visible = npc.BuildSpawnMessage().ActiveNanos.Single(row => row.NanoIdentity.Instance == Immortal);
                Assert.AreEqual(visible.Time1, visible.Time2);
                Assert.IsTrue(visible.Time1 > 0 && visible.Time1 <= (380 - elapsed) * 100);
                NanoRuntime.Tick(npc, due.AddSeconds(380).AddTicks(-1));
                Assert.IsFalse(npc.Attackable);
            }
            else
            {
                Assert.IsTrue(npc.Attackable);
                Assert.IsFalse(npc.CombatRestricted);
                Assert.IsFalse(npc.TryGetBuff(Immortal, out _));
                Assert.IsFalse(npc.BuildSpawnMessage().CharacterFlags.HasFlag(CharacterFlags.HasBlueName));
                Assert.AreNotEqual(0, (int)npc.BuildSpawnMessage().CharacterFlags & (int)ItemFlags.CanBeAttacked);
            }
            Sleep.Invoke(world.System, [point]);
        }
    }

    [TestMethod]
    [DataRow(130)]
    [DataRow(620)]
    public void IdleRetirementKeepsDeadAndLivingProtectionClocks(int elapsed)
    {
        Dictionary<string, HashSpawnSystem.ProtectedSpawn> saved;
        DateTime due;
        using (var before = Field(4312))
        {
            var point = KillFirst(before);
            due = point.NextSpawnTime;
            saved = before.System.CaptureProtectedSpawns();
            Assert.AreEqual(1, saved.Count);
        }

        using (var reentered = Field(4312))
        {
            reentered.System.RestoreProtectedSpawns(saved);
            var point = reentered.Points.Single(p => p.HashText == "ECAB");
            Assert.AreEqual(due, point.NextSpawnTime);
            Evaluate.Invoke(reentered.System, [new List<HashSpawnPoint> { point }]);
            Assert.AreEqual(0, point.MemberCount);
            due = DateTime.UtcNow.AddSeconds(-elapsed);
            point.NextSpawnTime = due;
            saved = reentered.System.CaptureProtectedSpawns();
        }

        for (int pass = 0; pass < 3; pass++)
        {
            using var reentered = Field(4312);
            reentered.System.RestoreProtectedSpawns(saved);
            var point = reentered.Points.Single(p => p.HashText == "ECAB");
            var npc = Wake(reentered, point);
            var player = TestWorld.CreatePlayer(7353);
            if (elapsed < 380)
                Assert.AreEqual(due.AddSeconds(380), Protected(npc, player).ExpiresAtUtc);
            else
            {
                Assert.IsTrue(npc.Attackable);
                Assert.IsFalse(npc.CombatRestricted);
                Assert.IsFalse(npc.TryGetBuff(Immortal, out _));
                if (pass == 2)
                {
                    npc.WorldKillXpCaptured = true;
                    Assert.IsTrue(npc.ApplyDamage(player, npc.Stats.Get(CharacterStat.Health), HitType.Normal));
                    npc.Tick(Character.CorpseSwapDelayMilliseconds / 1000d);
                    Assert.AreEqual(HashSpawnState.Dead, point.State);
                    Assert.IsTrue(point.NextSpawnTime > DateTime.UtcNow);
                    point.NextSpawnTime = DateTime.UtcNow;
                    Assert.AreEqual(point.NextSpawnTime.AddSeconds(380), Protected(Wake(reentered, point), player).ExpiresAtUtc);
                }
            }
            if (pass == 0)
                Sleep.Invoke(reentered.System, [point]);
            saved = reentered.System.CaptureProtectedSpawns();
        }
    }

    [TestMethod]
    public void ManagerRetiresAndRebuildsAnEmptyProtectedPlayfield()
    {
        var ids = new StubInstanceIdAllocator();
        var catalog = RequirementMaskTests.Catalog;
        using var fixture = new QuestDungeonDestinationTests.Fixture(
            items: new ItemBuilder(catalog, ids, new StubLogger()), templates: catalog, ids: ids);
        var manager = fixture.Manager;
        var field = manager.GetOrCreate(4312);
        DateTime deadline = default;
        OnField(field, system =>
        {
            var point = Point(system);
            Evaluate.Invoke(system, [new List<HashSpawnPoint> { point }]);
            var npc = (NpcCharacter)point.MembersSnapshot().Single();
            deadline = npc.Buffs.Single(b => b.Id == Immortal).ExpiresAtUtc;
            Sleep.Invoke(system, [point]);
        });
        DateTime now = DateTime.UtcNow;
        manager.SweepEmptyPlayfields(now);
        manager.SweepEmptyPlayfields(now + PlayfieldManager.EmptyPlayfieldLifetime);
        Assert.IsFalse(manager.TryGet(4312, out _));
        var reopened = manager.GetOrCreate(4312);
        Assert.AreNotSame(field, reopened);
        OnField(reopened, system =>
        {
            var point = Point(system);
            Assert.IsTrue(point.HasSpawned);
            Evaluate.Invoke(system, [new List<HashSpawnPoint> { point }]);
            var npc = (NpcCharacter)point.MembersSnapshot().Single();
            Assert.AreEqual(deadline, npc.Buffs.Single(b => b.Id == Immortal).ExpiresAtUtc);
        });

        static HashSpawnPoint Point(HashSpawnSystem system) =>
            ((List<HashSpawnPoint>)typeof(HashSpawnSystem).GetField("_allPoints", Hidden)!.GetValue(system)!)
                .Single(p => p.HashText == "ECAB");

        static void OnField(ZoneEngine_New.Core.Playfield.Playfield field, Action<HashSpawnSystem> work)
        {
            var completion = new System.Threading.Tasks.TaskCompletionSource(
                System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
            Assert.IsTrue(field.PostAction(() =>
            {
                try
                {
                    work(field.GetRequiredService<HashSpawnSystem>());
                    completion.SetResult();
                }
                catch (Exception error)
                {
                    completion.SetException(error);
                }
            }));
            completion.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        }
    }

    [TestMethod]
    public void ElapsedDuringSleepDoesNotRecast()
    {
        using var world = Field(4312);
        var point = world.Points.Single(p => p.HashText == "ECAB");
        var first = Wake(world, point);
        Protected(first, TestWorld.CreatePlayer(7231)).Shorten(TimeSpan.FromSeconds(381));
        Sleep.Invoke(world.System, [point]);
        var npc = Wake(world, point);
        Assert.IsTrue(npc.Attackable);
        Assert.IsFalse(npc.TryGetBuff(Immortal, out _));
        Assert.IsFalse(npc.BuildSpawnMessage().CharacterFlags.HasFlag(CharacterFlags.HasBlueName));
    }

    [TestMethod]
    public void UnselectedBlueNameAndSharedProphetEquipmentDoNotOptIn()
    {
        var data = RequirementMaskTests.Data;
        Assert.IsTrue(data.TryResolveMobTemplate("DVCM", 170, out var blue));
        Assert.IsTrue(blue.Has(NpcFeature.NoCombat));
        Assert.IsNull(blue.SpawnProtection);
        Assert.IsTrue(data.TryResolveMobTemplate("PRUR", 185, out var prophet));
        Assert.IsNull(prophet.SpawnProtection);
        Assert.IsFalse(prophet.Equipment.Any(pair => pair.Contains(Equipment)));
        using var world = Field(4312);
        var npc = world.Spawns.SpawnMob(blue, new(10, 10, 10), level: 170);
        Assert.IsFalse(npc.Attackable);
        Assert.IsNull(npc.Brain);
        Assert.IsTrue(npc.BuildSpawnMessage().CharacterFlags.HasFlag(CharacterFlags.HasBlueName));
    }

    [TestMethod]
    public void PolicyRejectsInvalidOrConflictingBindings()
    {
        var valid = new NpcSpawnProtection(Equipment, Immortal);
        Assert.ThrowsExactly<InvalidDataException>(() =>
            new NpcSpawnProtection(Equipment, Equipment).ValidateReferences("TEST", RequirementMaskTests.Catalog, []));
        Assert.ThrowsExactly<InvalidDataException>(() =>
            valid.ValidateReferences("TEST", RequirementMaskTests.Catalog,
                [new() { Equipment = [[Equipment, Equipment], [Equipment, Equipment]] }]));
        Assert.ThrowsExactly<JsonException>(() => MonsterCombatRulesCatalog.ParseRetainedRules(
            """{"TEST":{"Features":["NoCombat"],"SpawnProtection":{"EquipmentId":242892,"NanoId":242890}}}"""u8));
    }

    [TestMethod]
    public void SleepDuringCorpseDelayMustNotRestoreTheDeadSpawn()
    {
        using var world = Field(4312);
        var point = world.Points.Single(p => p.HashText == "ECAB");
        var npc = Wake(world, point);
        var player = TestWorld.CreatePlayer(7300);
        Expire(npc, player);
        Assert.IsTrue(npc.ApplyDamage(player, npc.Stats.Get(CharacterStat.Health), HitType.Normal));
        Sleep.Invoke(world.System, [point]);
        Assert.AreEqual(1, point.MemberCount);
        npc.Tick(Character.CorpseSwapDelayMilliseconds / 1000d);
        Assert.AreEqual(HashSpawnState.Dead, point.State);
        Assert.AreEqual(0, point.MemberCount);
        Assert.IsTrue(point.NextSpawnTime > DateTime.UtcNow);
    }
}
