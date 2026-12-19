namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using AORebirth.Core.GameData;
using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Characters;
using AORebirth.Interfaces.Persistence.World;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.NpcScripts;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.Teams;
using ZoneEngine_New.Core.WorldSimulation;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed class HashSpawnDeathSpawnTests
{
    const int PlayfieldId = 592;
    const int SourceLevel = 10;
    const int SuccessorLevel = 20;
    const int TerminationItemId = 930120;
    const int LootItemId = 930121;
    const int HostileNanoId = 930122;
    const int DelaySeconds = 30;
    const int RespawnSeconds = 300;
    const string SourceHash = "SRC1";
    const string SuccessorHash = "NEXT";
    const string LootHash = "L000";
    static readonly Vector3 SourcePosition = new(60, 0, 60);
    static readonly Vector3 NeighborPosition = new(70, 0, 60);

    [TestMethod]
    public void TwoLethalInputsOnThePlayfieldTickYieldOneSuccessorAndTwoCompleteCycles()
    {
        using var world = new EncounterPlayfield();
        for (int cycle = 0; cycle < 2; cycle++)
        {
            NpcCharacter source = world.Source;
            NpcCharacter neighbor = world.Neighbor;
            HashSpawnPoint point = world.GetPoint(source);
            DateTime beforeDeath = DateTime.UtcNow;
            bool firstKilled = false;
            bool secondKilled = false;
            Parallel.Invoke(
                () => world.OnTick(() => firstKilled = source.ApplyDamage(world.First, 1000, HitType.Normal)),
                () => world.OnTick(() => secondKilled = source.ApplyDamage(world.Second, 1000, HitType.Normal)));
            Assert.AreNotEqual(firstKilled, secondKilled);
            Assert.IsTrue(source.IsDead);
            Assert.AreEqual(0, world.Successors.Length);

            world.OnTick(() =>
            {
                source.OnDeath(world.Second);
                source.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0);
                source.OnDeath(world.First);
            });
            Assert.IsFalse(world.Registry.TryGet(source.Identity, out _));
            Assert.AreEqual(0, world.Successors.Length);
            Assert.IsTrue(point.NextSpawnTime >= beforeDeath.AddSeconds(DelaySeconds));

            world.SleepCell();
            world.TickCell();
            Assert.AreEqual(0, world.Successors.Length, "The successor must wait for the authored delay.");

            world.MakeDueAndTick(point);
            world.TickCell();
            NpcCharacter successor = world.Successors.Single();
            Assert.AreEqual(SuccessorHash, successor.MobTemplate?.Hash);
            Assert.AreEqual(SuccessorLevel, successor.Stats.GetOrZero(CharacterStat.Level));
            Assert.AreEqual(125, successor.Stats.GetOrZero(CharacterStat.MaxHealth));
            Assert.AreEqual(SourcePosition.x + 5, successor.Position.x);
            Assert.AreEqual(SourcePosition.z, successor.Position.z);
            Assert.AreEqual(0, world.LinkedSources.Length);
            Assert.AreNotEqual(neighbor.Identity, successor.Identity);

            beforeDeath = DateTime.UtcNow;
            world.OnTick(() => Assert.IsTrue(successor.ApplyDamage(world.First, 1000, HitType.Normal)));
            world.OnTick(() => successor.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0));
            Assert.AreEqual(0, world.Successors.Length);
            Corpse corpse = world.Registry.Dynels().OfType<Corpse>().Single(candidate => candidate.Owner == successor.Identity);
            Assert.AreEqual(LootItemId, corpse.Loot.Content.Values.Single().LowId);
            Assert.IsTrue(point.NextSpawnTime >= beforeDeath.AddSeconds(RespawnSeconds));
            Assert.IsTrue(point.NextSpawnTime <= DateTime.UtcNow.AddSeconds(RespawnSeconds));

            world.TickCell();
            Assert.AreEqual(0, world.LinkedSources.Length, "The linked source must wait for its ordinary respawn.");
            world.MakeDueAndTick(point);
            Assert.AreNotEqual(source.Identity, world.Source.Identity);
            Assert.AreEqual(1, world.LinkedSources.Length);
            Assert.AreEqual(1, world.Neighbors.Length);
        }
    }

    [TestMethod]
    public void DespawnAndUnboundPlacementKeepTheirOrdinaryRespawns()
    {
        using var world = new EncounterPlayfield();
        NpcCharacter linkedSource = world.Source;
        HashSpawnPoint linkedPoint = world.GetPoint(linkedSource);
        NpcCharacter neighbor = world.Neighbor;
        HashSpawnPoint neighborPoint = world.GetPoint(neighbor);

        DateTime beforeDeaths = DateTime.UtcNow;
        world.OnTick(() =>
        {
            linkedSource.DespawnAsDeath();
            Assert.IsTrue(neighbor.ApplyDamage(world.First, 1000, HitType.Normal));
            neighbor.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0);
        });

        Assert.IsTrue(linkedPoint.NextSpawnTime >= beforeDeaths.AddSeconds(RespawnSeconds));
        Assert.IsTrue(neighborPoint.NextSpawnTime >= beforeDeaths.AddSeconds(RespawnSeconds));
        world.MakeDueAndTick(linkedPoint);
        world.MakeDueAndTick(neighborPoint);
        Assert.AreEqual(0, world.Successors.Length);
        Assert.AreNotEqual(linkedSource.Identity, world.Source.Identity);
        Assert.AreNotEqual(neighbor.Identity, world.Neighbor.Identity);
    }

    [TestMethod]
    public void RehydratedPlayfieldKeepsThePendingSuccessorAndThenTheResetDeadline()
    {
        using var original = new EncounterPlayfield();
        NpcCharacter source = original.Source;
        original.OnTick(() =>
        {
            Assert.IsTrue(source.ApplyDamage(original.First, 1000, HitType.Normal));
            source.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0);
        });

        MemoryLifecycleDao saved = original.Lifecycle;
        (string spawnKey, WorldSpawnLifecycleState pending) = saved.States.Single();
        Assert.AreEqual(WorldSpawnPhase.PendingSuccessor, pending.Phase);
        using var beforeDue = new EncounterPlayfield(saved);
        Assert.AreEqual(0, beforeDue.LinkedSources.Length);
        Assert.AreEqual(0, beforeDue.Successors.Length);

        saved.States[spawnKey] = pending with { DeadlineUtc = DateTime.UtcNow.AddSeconds(-1) };
        using var afterDue = new EncounterPlayfield(saved);
        NpcCharacter successor = afterDue.Successors.Single();
        afterDue.TickCell();
        Assert.AreEqual(1, afterDue.Successors.Length);
        Assert.AreEqual(0, afterDue.LinkedSources.Length);
        Assert.AreEqual(WorldSpawnPhase.ActiveSuccessor, saved.States[spawnKey].Phase);
        Assert.AreEqual(pending.Cycle, saved.States[spawnKey].Cycle);

        afterDue.OnTick(() =>
        {
            Assert.IsTrue(successor.ApplyDamage(afterDue.First, 1000, HitType.Normal));
            successor.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0);
        });
        WorldSpawnLifecycleState resetting = saved.States[spawnKey];
        Assert.AreEqual(WorldSpawnPhase.Cooldown, resetting.Phase);
        using var coolingDown = new EncounterPlayfield(saved);
        Assert.AreEqual(0, coolingDown.LinkedSources.Length);
        Assert.AreEqual(0, coolingDown.Successors.Length);
        Assert.AreEqual(resetting.DeadlineUtc, saved.States[spawnKey].DeadlineUtc);

        saved.States[spawnKey] = resetting with { DeadlineUtc = DateTime.UtcNow.AddSeconds(-1) };
        using var reset = new EncounterPlayfield(saved);
        Assert.AreEqual(1, reset.LinkedSources.Length);
        Assert.AreEqual(0, reset.Successors.Length);
    }

    [TestMethod]
    public void EncounterProgressCancelsPendingRespawnsAfterTheAuthoredInterval()
    {
        var clock = new SpawnClock();
        using var world = new EncounterPlayfield(suppressNeighborRespawn: true, clock: clock);
        NpcCharacter first = world.Neighbor;
        HashSpawnPoint point = world.GetPoint(first);

        world.Kill(first);
        Assert.AreEqual(clock.GetUtcNow().UtcDateTime.AddSeconds(RespawnSeconds), point.NextSpawnTime);
        clock.Advance(TimeSpan.FromSeconds(RespawnSeconds - 1));
        world.TickCell();
        Assert.AreEqual(0, world.Neighbors.Length);
        clock.Advance(TimeSpan.FromSeconds(1));
        world.TickCell();
        Assert.AreNotSame(first, world.Neighbor);

        world.Kill(world.Neighbor);
        world.DisableEncounterRespawns();
        Assert.IsTrue(point.Retired);
        Assert.AreEqual(DateTime.MaxValue, point.NextSpawnTime);
        clock.Advance(TimeSpan.FromSeconds(RespawnSeconds * 10));
        world.SleepCell();
        world.TickCell();
        world.TickCell();

        Assert.AreEqual(0, world.Neighbors.Length);
        Assert.IsFalse(world.Source.IsDead, "The surviving encounter source wakes normally.");
        using var fresh = new EncounterPlayfield(suppressNeighborRespawn: true, clock: clock);
        Assert.IsFalse(fresh.Neighbor.IsDead, "A newly constructed instance spawns normally.");
    }

    [TestMethod]
    public void LockedSpawnKeepsItsSurvivorsAndRetiresOnlyItsMarkedPlacements()
    {
        var clock = new SpawnClock();
        using var world = new EncounterPlayfield(suppressNeighborRespawn: true, clock: clock);
        NpcCharacter neighbor = world.Neighbor;
        HashSpawnPoint point = world.GetPoint(neighbor);

        world.DisableEncounterRespawns();
        Assert.IsFalse(point.Retired);
        Assert.AreSame(neighbor, world.Neighbor);
        Assert.IsFalse(world.ForceRespawn(neighbor));
        Assert.AreSame(neighbor, world.Neighbor);

        world.SleepNeighborCell();
        Assert.AreEqual(0, world.Neighbors.Length);
        world.TickCell();
        world.TickCell();
        NpcCharacter awake = world.Neighbor;
        Assert.IsFalse(awake.IsDead);
        world.OnTick(() => Assert.IsTrue(awake.ApplyDamage(world.First, 1000, HitType.Normal)));
        world.SleepNeighborCell();
        Assert.AreSame(awake, world.Neighbor, "Sleep must not capture a dead NPC as a living survivor.");
        world.OnTick(() => awake.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0));
        Assert.IsTrue(point.Retired);

        // This fixture's two points share a cell. Wake the unmarked survivor before exercising its follow-up.
        world.TickCell();
        Assert.AreEqual(0, world.Neighbors.Length);
        world.Kill(world.Source);
        clock.Advance(TimeSpan.FromSeconds(DelaySeconds));
        world.TickCell();
        world.TickCell();
        Assert.AreEqual(1, world.Successors.Length, "An unmarked authored follow-up is unaffected.");
        clock.Advance(TimeSpan.FromSeconds(RespawnSeconds));
        world.TickCell();
        Assert.AreEqual(0, world.Neighbors.Length);
    }

    [TestMethod]
    public void AcceptedBossDeathLocksOnlyItsRaidAndCancelsPendingNormalRespawnBeforeCorpseSwap()
    {
        const int exterior = 591;
        var clock = new SpawnClock();
        var raids = new RaidPlayfieldRegistry(() => clock.GetUtcNow().UtcDateTime);
        var worlds = new Dictionary<int, Playfield>();
        var manager = (PlayfieldManager)RuntimeHelpers.GetUninitializedObject(typeof(PlayfieldManager));
        SetManagerField("_sync", new Lock());
        SetManagerField("_playfields", worlds);
        SetManagerField("_raidPlayfields", raids);
        var policy = new RaidInstancePolicy
        {
            EntryPlayfields = [exterior], ReturnPlayfield = exterior, ReturnPosition = [1, 2, 3],
            Progression = new() { [SuccessorHash] = new RaidProgressionRule(2400, true) }
        };
        using var first = CreateRaid(new TeamSnapshot(10, 1, [1, 2], true), out int firstId);
        using var second = CreateRaid(new TeamSnapshot(20, 3, [3, 4], true), out int secondId);
        Assert.AreNotEqual(firstId, secondId);
        NpcCharacter firstNormal = first.Neighbor;
        NpcCharacter secondNormal = second.Neighbor;
        HashSpawnPoint firstPoint = first.GetPoint(firstNormal);
        first.Kill(firstNormal);
        second.Kill(secondNormal);

        first.Kill(first.Source);
        Assert.IsFalse(firstPoint.Retired, "The source leaf is not the progression trigger.");
        Assert.IsFalse(raids.CanReenterSavedInstance(firstId, first.First.Identity.Instance));
        clock.Advance(TimeSpan.FromSeconds(DelaySeconds));
        first.TickCell();
        first.TickCell();
        first.Kill(first.Successors.Single(), beforeCorpseSwap: () =>
        {
            Assert.IsTrue(firstPoint.Retired);
            Assert.AreEqual(DateTime.MaxValue, firstPoint.NextSpawnTime);
            Assert.IsTrue(raids.CanReenterSavedInstance(firstId, first.First.Identity.Instance));
            Assert.IsTrue(raids.CanReenterSavedInstance(firstId, first.Second.Identity.Instance));
            Assert.IsFalse(raids.CanReenterSavedInstance(secondId, second.First.Identity.Instance));
        });

        clock.Advance(TimeSpan.FromSeconds(RespawnSeconds - DelaySeconds));
        first.TickCell();
        second.TickCell();
        Assert.AreEqual(0, first.Neighbors.Length);
        Assert.AreNotSame(secondNormal, second.Neighbor);

        EncounterPlayfield CreateRaid(TeamSnapshot team, out int id)
        {
            Assert.IsTrue(raids.TryEnter(exterior, exterior, PlayfieldId, policy, team.LeaderId, team, out id));
            var world = new EncounterPlayfield(suppressNeighborRespawn: true, clock: clock,
                raid: new RaidSpawnWorld(manager, worlds, id, team));
            foreach (int member in team.MemberIds)
                raids.RecordArrival(id, member);
            return world;
        }

        void SetManagerField(string name, object value) => typeof(PlayfieldManager)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(manager, value);
    }

    [TestMethod]
    public void AuthoredNoMoveNpcUsesOnlyItsPrimaryAnchorAndCanBeKilled()
    {
        using var world = new EncounterPlayfield(fixedPosition: true);
        NpcCharacter npc = world.Neighbor;
        Assert.IsTrue(npc.IsImmobile);
        Assert.AreEqual(NeighborPosition.x, npc.Position.x);
        Assert.AreEqual(NeighborPosition.z, npc.Position.z);

        world.OnTick(() =>
        {
            npc.Brain!.EnableWander(NeighborPosition, 15, 0, 0);
            Assert.IsFalse(npc.Brain.WanderEnabled);
            Assert.IsFalse(npc.Brain.CanPathTo(world.First));
            Assert.IsFalse(npc.Brain.CanAttackNow(world.First));
            Assert.IsFalse(npc.Brain.HasChance(world.First));

            npc.UploadedNanoIds.Add(HostileNanoId);
            Assert.IsTrue(npc.Brain.HasChance(world.First), "An attackable nano target must not require a path.");

            var destination = new Vector3(NeighborPosition.x + 20, NeighborPosition.y + 16, NeighborPosition.z);
            npc.Motor.SetPath([destination]);
            npc.Motor.ReplacePath([destination]);
            npc.Motor.NavigateTo(destination);
            npc.Brain.WarpTo(destination);
            npc.Motor.Vehicle.SetForwardDrive(1f);
            npc.Motor.Tick(3);
            Assert.IsFalse(npc.Motor.HasPath);
            Assert.AreEqual(NeighborPosition.x, npc.Position.x);
            Assert.AreEqual(NeighborPosition.y, npc.Position.y);
            Assert.AreEqual(NeighborPosition.z, npc.Position.z);
        });

        world.Kill(npc);
        Assert.AreEqual(0, world.Neighbors.Length);
    }

    [TestMethod]
    [DataRow("PAZD", "Scorpio,Capricorn,Sagittarius")]
    [DataRow("PAZO", "Cancer,Aquarius,Gemini")]
    [DataRow("PNZD", "Taurus,Pisces,Libra")]
    [DataRow("PNZO", "Aries,Leo,Virgo")]
    public void CanonicalZodiacKeepsItsAnchorAndCanAttackAndTakeDamage(string spawnHash, string expectedNames)
    {
        const int pandemoniumInstance = 4389;
        var catalog = RequirementMaskTests.Catalog;
        var items = new ItemBuilder(catalog, new StubInstanceIdAllocator(), new StubLogger());
        using var world = new HalloweenActivationTests.World(RequirementMaskTests.Data.RootPath,
            false, pandemoniumInstance, catalog, items);
        HashSpawnPoint point = world.Points.Single(p => p.HashText == spawnHash);
        // Run the production eligibility, category selection and materialization path for the exact canonical point.
        typeof(HashSpawnSystem).GetMethod("EvaluateCell", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(world.System, [new List<HashSpawnPoint> { point }]);
        var zodiac = (NpcCharacter)point.MembersSnapshot().Single();
        Assert.IsTrue(expectedNames.Split(',').Contains(zodiac.Name), zodiac.Name);
        Assert.IsTrue(zodiac.IsImmobile, zodiac.Name);

        Vector3 anchor = point.Sites[0].Centre;
        var player = TestWorld.CreatePlayer(7130);
        player.Playfield = world.Playfield;
        player.Position = new Vector3(anchor.x + 2, anchor.y, anchor.z);
        world.Registry.Register(player);
        world.Locality.RegisterDynel(player);
        Assert.IsTrue(CombatRules.CanAttack(zodiac, player));
        Assert.IsTrue(CombatRules.CanAttack(player, zodiac));
        Assert.IsTrue(zodiac.Brain!.CanAttackNow(player));

        var heading = SpawnHeading.FromFacingDegrees(135);
        zodiac.Rotation = heading;
        zodiac.Brain.PathTo(new Vector3(anchor.x + 10, anchor.y, anchor.z + 10));
        zodiac.Motor.Tick(1);
        Assert.AreEqual(anchor.x, zodiac.Position.x);
        Assert.AreEqual(anchor.y, zodiac.Position.y);
        Assert.AreEqual(anchor.z, zodiac.Position.z);
        Assert.AreEqual(heading.xf, zodiac.Rotation.xf);
        Assert.AreEqual(heading.yf, zodiac.Rotation.yf);
        Assert.AreEqual(heading.zf, zodiac.Rotation.zf);
        Assert.AreEqual(heading.wf, zodiac.Rotation.wf);
        Assert.IsFalse(zodiac.Motor.HasPath);

        int health = zodiac.Stats.GetOrZero(CharacterStat.Health);
        Assert.IsTrue(health > 25);
        Assert.IsFalse(zodiac.HasPlayerKillCredit());
        Assert.IsFalse(zodiac.ApplyDamage(player, 25, HitType.Normal));
        Assert.AreEqual(health - 25, zodiac.Stats.GetOrZero(CharacterStat.Health));
        Assert.IsTrue(zodiac.HasPlayerKillCredit());
        Assert.IsTrue(zodiac.Brain.TrySelectHighestThreat());
        Assert.AreEqual(player.Identity, zodiac.Brain.CurrentTarget);
        Assert.AreEqual(anchor.x, zodiac.Position.x);
        Assert.AreEqual(anchor.z, zodiac.Position.z);
    }

    sealed class SpawnClock : TimeProvider
    {
        private DateTimeOffset _now = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan amount) => _now += amount;
    }

    sealed class MemoryLifecycleDao : IWorldSpawnLifecycleDao
    {
        private int _nextItemId;

        public Dictionary<string, WorldSpawnLifecycleState> States { get; } = new(StringComparer.Ordinal);

        public Task<IReadOnlyDictionary<string, WorldSpawnLifecycleState>> LoadAsync(
            WorldSpawnScope scope, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyDictionary<string, WorldSpawnLifecycleState>>(States);

        public Task<bool> TryCommitAsync(WorldSpawnScope scope, string placement, long expectedVersion,
            WorldSpawnLifecycleState next, CancellationToken cancellationToken)
        {
            if (States.TryGetValue(placement, out WorldSpawnLifecycleState? current)
                && current.Operation == next.Operation)
                return Task.FromResult(true);
            if ((current?.Version ?? 0) != expectedVersion)
                return Task.FromResult(false);
            States[placement] = next;
            return Task.FromResult(true);
        }

        public async Task<WorldSpawnCommitResult> CommitDeathAsync(WorldSpawnScope scope, string placement,
            long expectedVersion, WorldSpawnLifecycleState next, WorldSpawnCorpse corpse,
            IReadOnlyList<WorldQuestKillCredit> questCredits, IReadOnlyList<WorldKillXpAward> experience,
            CancellationToken cancellationToken)
            => new(await TryCommitAsync(scope, placement, expectedVersion, next, cancellationToken), []);

        public Task<WorldSpawnCorpse> AllocateCorpseAsync(WorldSpawnCorpse draft, CancellationToken cancellationToken)
        {
            int id = ++_nextItemId;
            foreach (var item in draft.Items)
            {
                item.ContainerInstance = id;
                item.InstanceId = ++_nextItemId;
            }
            return Task.FromResult(draft with { Id = id });
        }

        public Task<IReadOnlyList<WorldSpawnCorpse>> LoadCorpsesAsync(WorldSpawnScope scope, DateTime nowUtc,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<WorldSpawnCorpse>>([]);

        public Task ExpireCorpseAsync(WorldSpawnScope scope, int corpseId, DateTime nowUtc,
            CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<int> SweepExpiredCorpsesAsync(DateTime nowUtc, CancellationToken cancellationToken)
            => Task.FromResult(0);
    }

    sealed record RaidSpawnWorld(PlayfieldManager Manager, Dictionary<int, Playfield> Worlds, int InstanceId,
        TeamSnapshot Team);

    sealed class EncounterPlayfield : IDisposable
    {
        static readonly MethodInfo CellTick = typeof(HashSpawnSystem).GetMethod("OnCellTick", BindingFlags.Instance | BindingFlags.NonPublic)!;
        static readonly MethodInfo CellSleep = typeof(HashSpawnSystem).GetMethod("OnCellSleep", BindingFlags.Instance | BindingFlags.NonPublic)!;

        readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "ao-rebirth-death-spawn-" + Guid.NewGuid().ToString("N"));
        readonly Lock _tick = new();
        readonly ServiceProvider _services;
        readonly Playfield _field = Blank<Playfield>();
        readonly PlayfieldLocality _locality;
        readonly HashSpawnSystem _spawns;
        readonly int _cellId;
        readonly int _neighborCellId;

        public DynelRegistry Registry { get; } = new();
        public MemoryLifecycleDao Lifecycle { get; }
        public Player First { get; }
        public Player Second { get; }
        public NpcCharacter[] LinkedSources => Registry.Dynels().OfType<NpcCharacter>()
            .Where(npc => npc.SpawnHash == SourceHash && npc.Position.x == SourcePosition.x).ToArray();
        public NpcCharacter[] Neighbors => Registry.Dynels().OfType<NpcCharacter>()
            .Where(npc => npc.SpawnHash == SourceHash && npc.Position.x == NeighborPosition.x).ToArray();
        public NpcCharacter[] Successors => Registry.Dynels().OfType<NpcCharacter>()
            .Where(npc => npc.MobTemplate?.Hash == SuccessorHash).ToArray();
        public NpcCharacter Source => LinkedSources.Single();
        public NpcCharacter Neighbor => Neighbors.Single();

        public EncounterPlayfield(MemoryLifecycleDao? saved = null, bool suppressNeighborRespawn = false,
            bool fixedPosition = false, TimeProvider? clock = null, RaidSpawnWorld? raid = null)
        {
            int instanceId = raid?.InstanceId ?? PlayfieldId;
            _locality = new PlayfieldLocality(instanceId, null);
            Lifecycle = saved ?? new MemoryLifecycleDao();
            string spawnKey = SpawnPointKey.Build(SourceHash, SourcePosition.xf, SourcePosition.yf, SourcePosition.zf, 1);
            var sourceBand = Band("Source", SourceLevel, 90);
            sourceBand.Equipment.Add([TerminationItemId, TerminationItemId]);
            var successorBand = Band("Follow-up", SuccessorLevel, 125);
            successorBand.LootTable.Add(new MobItemTableEntry { Hash = LootHash, Chance = 100, Repeats = 1 });

            Write("NpcTemplates.json", new Dictionary<string, object>
            {
                [SourceHash] = new { Templates = new[] { sourceBand } },
                [SuccessorHash] = new { Templates = new[] { successorBand } }
            });
            Write("ItemTemplates.json", new Dictionary<string, object>
            {
                [LootHash] = new { Templates = new[] { LootItemId } }
            });
            var neighborPoint = PointAt(NeighborPosition);
            neighborPoint.SuppressRespawnAfterEncounterProgress = suppressNeighborRespawn;
            if (fixedPosition)
            {
                Write("MonsterCombatRules.json", new Dictionary<string, object>
                {
                    [SourceHash] = new { Features = new[] { "NoMove" } }
                });
                neighborPoint.Radius = 15;
                neighborPoint.AdditionalPoints =
                [
                    new() { Position = [90, 0, 60], Radius = 10 }
                ];
            }
            Write(Path.Combine("Playfields", PlayfieldId.ToString(), "Spawns.json"), new PlayfieldSpawnsData
            {
                SchemaVersion = 1, PlayfieldId = PlayfieldId, Spawns = [PointAt(SourcePosition), neighborPoint]
            });
            Write(GameDataPaths.PlayfieldNpcsRelativePath(PlayfieldId), new PlayfieldNpcContentCatalog
            {
                PlayfieldId = PlayfieldId,
                DeathSpawns =
                [
                    new()
                    {
                        SpawnPoint = spawnKey, SuccessorHash = SuccessorHash, SuccessorLevel = SuccessorLevel,
                        PositionOffset = [5, 0, 0], FacingDegrees = 0, DelaySeconds = DelaySeconds,
                        TerminationItemIds = [TerminationItemId, TerminationItemId], Provenance = "Fixture"
                    }
                ]
            });

            SetField("<Identity>k__BackingField", new Identity { Type = IdentityType.Playfield2, Instance = instanceId });
            SetField("<ResourceId>k__BackingField", PlayfieldId);
            SetField("_tickSync", _tick);
            SetField("_lifecycleSync", new Lock());
            SetField("_pendingStatRebases", new ConcurrentDictionary<Character, byte>());
            SetField("<FightModes>k__BackingField", DistrictFightModes.None);
            var logger = new StubLogger();
            var data = new GameDataStore(logger, null, _dataRoot);
            var terminationItem = new ItemTemplate
            {
                Id = TerminationItemId,
                Quality = SourceLevel,
                SpellList = new()
                {
                    [EventType.OnTerminate] =
                    [
                        new ItemSpell
                        {
                            FunctionType = (int)FunctionType.DelayedSpawnNpc,
                            Target = (int)ItemTarget.Wearer,
                            Arguments = [SuccessorHash, SuccessorLevel, 5, 0, 0, 0, 2000, DelaySeconds, 0]
                        }
                    ]
                }
            };
            var catalog = new StubCatalog().Add(TerminationItemId, SourceLevel).Add(LootItemId, SuccessorLevel);
            catalog.Require(TerminationItemId).SpellList.Add(EventType.OnTerminate, terminationItem.SpellList[EventType.OnTerminate]);
            var items = new StubItemBuilder().Add(terminationItem).Add(new ItemTemplate
            {
                Id = HostileNanoId,
                Stats = new()
                {
                    [CharacterStat.Can] = (int)CanFlags.ApplyOnHostile,
                    [CharacterStat.AttackRange] = 30
                },
                SpellList = new()
                {
                    [EventType.OnUse] = [
                        new ItemSpell { FunctionType = (int)FunctionType.Hit, Target = (int)ItemTarget.Target }
                    ]
                }
            });
            var minter = new HashItemMinter(data, catalog, items);
            PlayfieldManager manager = raid?.Manager ?? Blank<PlayfieldManager>();
            var services = new ServiceCollection();
            if (raid != null)
            {
                services.AddSingleton(manager);
                raid.Worlds.Add(instanceId, _field);
            }
            _services = services
                .AddSingleton(_field).AddSingleton(Registry).AddSingleton(_locality)
                .AddSingleton<IGameData>(data).AddSingleton<IZoneLogger>(logger)
                .AddSingleton<IItemBuilder>(items).AddSingleton<IItemTemplateCatalog>(catalog)
                .AddSingleton<IInventoryRepository>(new StubInventoryRepository())
                .AddSingleton(new InventoryMoveService(logger, Blank<InventoryFlushService>(), Blank<InventoryActionService>()))
                .AddSingleton<WorldSimulationAccess>()
                .AddSingleton(new NpcContentActivationService(_field, Registry, _locality, items, catalog, data))
                .AddSingleton(provider => new SpawnService(provider, Registry, logger, _field,
                    manager, data, items, minter, Blank<InventoryFlushService>(),
                    Blank<TradeService>(), Blank<CharacterSnapshotService>()))
                .AddSingleton(provider => new HashSpawnSystem(_field, provider.GetRequiredService<SpawnService>(),
                    data, logger, lifecycleDao: Lifecycle, clock: clock))
                .BuildServiceProvider();
            SetField("_serviceProvider", _services);
            _spawns = _services.GetRequiredService<HashSpawnSystem>();
            _spawns.Initialize(_locality);
            _spawns.LoadEncounterLifecyclesAsync().GetAwaiter().GetResult();
            Assert.IsTrue(_locality.Grid.TryGetCellId(SourcePosition, out _cellId));
            Assert.IsTrue(_locality.Grid.TryGetCellId(NeighborPosition, out _neighborCellId));
            First = AddPlayer(raid?.Team.MemberIds[0] ?? 1);
            Second = AddPlayer(raid?.Team.MemberIds[1] ?? 2);
            // A locality tick fills at most one point per cell with the default spawn budget.
            TickCell();
            TickCell();
        }

        static NpcLevelBand Band(string name, int level, int health) => new()
        {
            Name = name,
            Level = level,
            Stats = new()
            {
                [(int)CharacterStat.Level] = level,
                [(int)CharacterStat.MaxHealth] = health,
                [(int)CharacterStat.Health] = health
            }
        };

        static PlayfieldSpawnEntry PointAt(Vector3 position) => new()
        {
            HashText = SourceHash, MinLevel = SourceLevel, MaxLevel = SourceLevel,
            RespawnChance = 100, RespawnTime = RespawnSeconds, Position = [position.xf, position.yf, position.zf]
        };

        Player AddPlayer(int id)
        {
            var player = TestWorld.CreatePlayer(id);
            player.Playfield = _field;
            player.Position = new Vector3(SourcePosition.x + 1, SourcePosition.y, SourcePosition.z);
            var session = new RecordingZoneSession { State = SessionState.InPlay };
            session.BindPlayer(player);
            player.Session = session;
            Registry.Register(player);
            _locality.RegisterDynel(player);
            return player;
        }

        public HashSpawnPoint GetPoint(NpcCharacter npc)
        {
            Assert.IsTrue(_spawns.TryGetSpawnPoint(npc, out HashSpawnPoint point));
            return point;
        }

        public void OnTick(Action action)
        {
            lock (_tick)
                action();
        }

        public void SleepCell() => OnTick(() => CellSleep.Invoke(_spawns, [_cellId]));

        public void SleepNeighborCell() => OnTick(() => CellSleep.Invoke(_spawns, [_neighborCellId]));

        public void DisableEncounterRespawns() => OnTick(_spawns.DisableEncounterRespawns);

        public bool ForceRespawn(NpcCharacter npc)
        {
            lock (_tick)
                return _spawns.TryRespawnNow(npc);
        }

        public void Kill(NpcCharacter npc, Action? beforeCorpseSwap = null) => OnTick(() =>
        {
            Assert.IsTrue(npc.ApplyDamage(First, 1000, HitType.Normal));
            beforeCorpseSwap?.Invoke();
            npc.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0);
        });

        public void TickCell() => OnTick(() =>
        {
            CellTick.Invoke(_spawns, [_cellId]);
            if (_neighborCellId != _cellId)
                CellTick.Invoke(_spawns, [_neighborCellId]);
        });

        public void MakeDueAndTick(HashSpawnPoint point) => OnTick(() =>
        {
            point.NextSpawnTime = DateTime.UtcNow.AddSeconds(-1);
            CellTick.Invoke(_spawns, [point.CellId]);
            CellTick.Invoke(_spawns, [point.CellId]);
        });

        void Write(string relativePath, object content)
        {
            string path = Path.Combine(_dataRoot, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(content));
        }

        void SetField(string name, object value) => typeof(Playfield)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_field, value);

        public void Dispose()
        {
            _services.Dispose();
            Directory.Delete(_dataRoot, recursive: true);
        }

        static T Blank<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    }
}
