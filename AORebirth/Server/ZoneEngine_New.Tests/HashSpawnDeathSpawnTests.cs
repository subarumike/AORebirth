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
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.NpcScripts;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Trade;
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

    sealed class EncounterPlayfield : IDisposable
    {
        static readonly MethodInfo CellTick = typeof(HashSpawnSystem).GetMethod("OnCellTick", BindingFlags.Instance | BindingFlags.NonPublic)!;
        static readonly MethodInfo CellSleep = typeof(HashSpawnSystem).GetMethod("OnCellSleep", BindingFlags.Instance | BindingFlags.NonPublic)!;

        readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "ao-rebirth-death-spawn-" + Guid.NewGuid().ToString("N"));
        readonly Lock _tick = new();
        readonly ServiceProvider _services;
        readonly Playfield _field = Blank<Playfield>();
        readonly PlayfieldLocality _locality = new(PlayfieldId, null);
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

        public EncounterPlayfield(MemoryLifecycleDao? saved = null)
        {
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
            Write(Path.Combine("Playfields", PlayfieldId.ToString(), "Spawns.json"), new PlayfieldSpawnsData
            {
                SchemaVersion = 1, PlayfieldId = PlayfieldId, Spawns = [PointAt(SourcePosition), PointAt(NeighborPosition)]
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

            SetField("<Identity>k__BackingField", new Identity { Type = IdentityType.Playfield2, Instance = PlayfieldId });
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
            var items = new StubItemBuilder().Add(terminationItem);
            var minter = new HashItemMinter(data, catalog, items);
            _services = new ServiceCollection()
                .AddSingleton(_field).AddSingleton(Registry).AddSingleton(_locality)
                .AddSingleton<IGameData>(data).AddSingleton<IZoneLogger>(logger)
                .AddSingleton<IItemBuilder>(items).AddSingleton<IItemTemplateCatalog>(catalog)
                .AddSingleton<IInventoryRepository>(new StubInventoryRepository())
                .AddSingleton(new InventoryMoveService(logger, Blank<InventoryFlushService>(), Blank<InventoryActionService>()))
                .AddSingleton<WorldSimulationAccess>()
                .AddSingleton(new NpcContentActivationService(_field, Registry, _locality, items, catalog, data))
                .AddSingleton(provider => new SpawnService(provider, Registry, logger, _field,
                    Blank<PlayfieldManager>(), data, items, minter, Blank<InventoryFlushService>(),
                    Blank<TradeService>(), Blank<CharacterSnapshotService>()))
                .AddSingleton(provider => new HashSpawnSystem(_field, provider.GetRequiredService<SpawnService>(),
                    data, logger, lifecycleDao: Lifecycle))
                .BuildServiceProvider();
            SetField("_serviceProvider", _services);
            _spawns = _services.GetRequiredService<HashSpawnSystem>();
            _spawns.Initialize(_locality);
            _spawns.LoadEncounterLifecyclesAsync().GetAwaiter().GetResult();
            Assert.IsTrue(_locality.Grid.TryGetCellId(SourcePosition, out _cellId));
            Assert.IsTrue(_locality.Grid.TryGetCellId(NeighborPosition, out _neighborCellId));
            First = AddPlayer(1);
            Second = AddPlayer(2);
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
