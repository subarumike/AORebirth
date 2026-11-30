namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using AORebirth.Interfaces.Persistence.Missions;
using AORebirth.World.Collision;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using N3Lite;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Quests.Dungeons;

using AoVector3 = AORebirth.Core.Vector.Vector3;
using Fixture = QuestDungeonDestinationTests.Fixture;
using Session = QuestDungeonDestinationTests.Session;

[TestClass]
[DoNotParallelize]
public sealed class MissionDungeonDoorPersistenceTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void SharedUnlockCommitsOnceAndRestoresBeforeAnySpawn()
    {
        using var run = new DoorRun();
        var (holder, holderSession) = run.JoinWithDuplicatedKey(222);
        QuestDungeonPlayfield firstWorld = run.World;
        Identity firstDoor = default;
        Identity secondDoor = default;
        DoorFullUpdateMessage initial = null!;
        run.OnWorld(() =>
        {
            Door door = run.Doors[1];
            Door other = run.Doors[2];
            firstDoor = door.Identity;
            secondDoor = other.Identity;
            initial = Spawn(door);
            Assert.AreEqual(0x10000002, firstDoor.Instance);
            Assert.AreEqual(0x10000003, secondDoor.Instance);
            Assert.IsTrue(run.Doors[0].IsOpen);
            Assert.IsTrue(run.Doors.Skip(1).All(item => item.IsLocked));
            run.Place(run.Owner, door);
            run.Place(holder, door);
            Assert.IsTrue(run.Locality.IsVisibleTo(door, run.Owner));
            Assert.IsTrue(run.Locality.IsVisibleTo(door, holder));
            run.OwnerSession.Sent.Clear();
            holderSession.Sent.Clear();
            int before = run.Dao.Calls;
            run.Dao.BeforeCommit = working =>
            {
                Assert.IsTrue(door.IsLocked);
                Assert.IsFalse(door.IsOpen);
                Assert.AreEqual(0, DoorActions(run.OwnerSession, door).Length);
                Assert.AreEqual(0, DoorActions(holderSession, door).Length);
                Assert.IsNull(run.Saved());
                Assert.IsNotNull(run.Saved(working));
            };
            run.OwnerSession.BeforeSend = body =>
            {
                if (body is ActionMessage action && action.Identity == firstDoor)
                    Assert.IsNotNull(run.Saved(), "The result must follow commit.");
            };

            long started = Stopwatch.GetTimestamp();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            Assert.AreEqual(BreakAndEnterResult.Unlocked, door.TryBreakAndEnter(holder, door.LockDifficulty));
            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            run.Dao.BeforeCommit = null;
            run.OwnerSession.BeforeSend = null;
            Assert.AreEqual(BreakAndEnterResult.Refused, door.TryBreakAndEnter(run.Owner, door.LockDifficulty));
            Assert.AreEqual(before + 1, run.Dao.Calls, "Two requests for the same lock should perform one transaction.");
            foreach (Session viewer in new[] { run.OwnerSession, holderSession })
            {
                ActionMessage result = DoorActions(viewer, door).Single();
                Assert.AreEqual(1, result.ActionCode);
                Assert.AreEqual(BreakAndEnterActions.Unlocked, result.ActionIdentity);
                Assert.AreEqual(holder.Identity, result.Target);
            }
            Assert.IsTrue(door.IsOpen);
            Assert.IsFalse(door.CloseInhibited);
            TestContext.WriteLine(JsonSerializer.Serialize(new
            {
                Phase = "door_unlock_in_memory_transaction_and_publication", Transactions = 1, WallMs = elapsed, ThreadAllocatedBytes = bytes
            }));

            run.Owner.Position = other.Position;
            Assert.AreEqual(BreakAndEnterResult.Unlocked, other.TryBreakAndEnter(run.Owner, other.LockDifficulty));
            Assert.AreEqual(2L, run.Saved()!.Version);
            Assert.IsTrue(other.IsOpen);
            run.Leave(holder);
            run.Leave(run.Owner);
        });

        int callsAfterUnlocks = run.Dao.Calls;
        run.Release();
        int callsBeforeRestore = run.Dao.Calls;
        long allocatedBeforeRestore = GC.GetAllocatedBytesForCurrentThread();
        long startedRestore = Stopwatch.GetTimestamp();
        var login = run.Fixture.Service.ResolveLogin(run.Parameters.DungeonPlayfield);
        run.World = (QuestDungeonPlayfield)login.Playfield!;
        double restoreElapsed = Stopwatch.GetElapsedTime(startedRestore).TotalMilliseconds;
        long restoreAllocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBeforeRestore;
        Assert.AreNotSame(firstWorld, run.World);
        Assert.IsTrue(firstWorld.IsDisposed);
        Assert.AreEqual(callsAfterUnlocks, callsBeforeRestore);
        Assert.AreEqual(1, run.Dao.Calls - callsBeforeRestore, "Reconstruction reads the door snapshot once.");
        var initialMeasurement = run.Measurement.MeasureInitialDoors(run.World);
        TestContext.WriteLine(JsonSerializer.Serialize(new { Phase = "door_dungeon_reconstruction",
            WallMs = restoreElapsed, ThreadAllocatedBytes = restoreAllocated, SnapshotReadTransactions = 1,
            DoorInitializationMs = run.Measurement.LastMilliseconds, DoorInitializationBytes = run.Measurement.LastAllocations,
            InitialDoorsOnlyMs = initialMeasurement.Milliseconds, InitialDoorsOnlyBytes = initialMeasurement.Allocations }));
        run.OnWorld(() =>
        {
            var restored = run.Doors[1];
            DoorFullUpdateMessage rebuilt = Spawn(restored);
            Assert.AreEqual(secondDoor, run.Doors[2].Identity);
            Assert.AreEqual(firstDoor, restored.Identity);
            Assert.AreEqual(initial.Unknown7, rebuilt.Unknown7);
            Assert.AreEqual((initial.Coordinate.X, initial.Coordinate.Y, initial.Coordinate.Z),
                (rebuilt.Coordinate.X, rebuilt.Coordinate.Y, rebuilt.Coordinate.Z));
            Assert.AreEqual(initial.Stats.Single(stat => stat.Value1 == CharacterStat.StaticInstance).Value2,
                rebuilt.Stats.Single(stat => stat.Value1 == CharacterStat.StaticInstance).Value2);
            Assert.IsFalse(restored.IsOpen);
            Assert.IsFalse(run.Doors[2].IsOpen);
            Assert.IsFalse(restored.IsLocked);
            Assert.IsFalse(run.Doors[2].IsLocked);
            Assert.IsTrue(run.Doors[3].IsLocked);

            var reconnect = new Session();
            run.OwnerSession.Close();
            run.Attach(run.Owner, reconnect, restored.Position);
            DoorFullUpdateMessage firstView = reconnect.Sent.OfType<DoorFullUpdateMessage>().Single(body => body.Identity == firstDoor);
            Assert.AreEqual(0U, Flags(firstView) & ((uint)Door.LockedFlag | (uint)Door.OpenFlag));
            Assert.IsFalse(firstView.Stats.Any(stat => stat.Value1 == CharacterStat.LockDifficulty));
            Assert.AreEqual(0, reconnect.Sent.OfType<DoorStatusUpdateMessage>().Count(body => body.Identity == firstDoor));
            run.Leave(run.Owner);
        });
    }

    [TestMethod]
    public void TwoQueuedLockpickRequestsProduceOneCommittedTransition()
    {
        using var run = new DoorRun();
        var (holder, holderSession) = run.JoinWithDuplicatedKey(222);
        Door door = null!;
        run.OnWorld(() =>
        {
            door = run.Doors[1];
            run.Place(run.Owner, door);
            run.Place(holder, door);
            run.OwnerSession.Sent.Clear();
            holderSession.Sent.Clear();
        });

        int before = run.Dao.Calls;
        Task<BreakAndEnterResult> first = Task.Run(() => run.QueuePick(door, run.Owner));
        Task<BreakAndEnterResult> second = Task.Run(() => run.QueuePick(door, holder));
        BreakAndEnterResult[] results = Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
        CollectionAssert.AreEquivalent(new[] { BreakAndEnterResult.Unlocked, BreakAndEnterResult.Refused }, results);
        run.OnWorld(() =>
        {
            Assert.AreEqual(before + 1, run.Dao.Calls);
            Assert.AreEqual(1L, run.Saved()!.Version);
            Assert.AreEqual(BreakAndEnterActions.Unlocked, DoorActions(run.OwnerSession, door).Single().ActionIdentity);
            Assert.AreEqual(BreakAndEnterActions.Unlocked, DoorActions(holderSession, door).Single().ActionIdentity);
            run.Leave(holder);
            run.Leave(run.Owner);
        });
    }

    [TestMethod]
    public void ExplicitUseAndLastContactChangeSimulationWithoutSaving()
    {
        using var run = new DoorRun();
        var (holder, holderSession) = run.JoinWithDuplicatedKey(222);
        run.OnWorld(() =>
        {
            Door door = run.Doors[1];
            run.Place(run.Owner, door);
            run.Place(holder, door);
            var doors = run.World.WorldAccess.Instance!.Doors;
            Assert.IsTrue(run.Fixture.GameData.TryGetDynelCollisionSphere(door.TemplateId, out _, out float centerY));
            float heading = 2 * MathF.Atan2(door.Rotation.yf, door.Rotation.wf);
            float dx = MathF.Sin(heading) * 0.2f;
            float dz = MathF.Cos(heading) * 0.2f;
            var from = new Vec3(door.Position.xf - dx, door.Position.yf + centerY, door.Position.zf - dz);
            var to = new Vec3(door.Position.xf + dx, door.Position.yf + centerY, door.Position.zf + dz);
            int before = run.Dao.Calls;
            Assert.IsTrue(doors.Blocks(from, to));
            Assert.IsFalse(door.TryUse(run.Owner));
            doors.Tick(run.World, 0.1);
            Assert.IsTrue(door.IsLocked);
            Assert.IsFalse(door.IsOpen);
            Assert.AreEqual(before, run.Dao.Calls);
            Assert.AreEqual(BreakAndEnterResult.Unlocked, door.TryBreakAndEnter(run.Owner, door.LockDifficulty));
            Assert.IsFalse(doors.Blocks(from, to));

            string durable = run.Saved()!.Value;
            run.OwnerSession.Sent.Clear();
            holderSession.Sent.Clear();
            Assert.IsTrue(door.TryUse(run.Owner));
            Assert.IsTrue(doors.Blocks(from, to));
            Assert.IsTrue(door.TryUse(holder));
            Assert.IsFalse(doors.Blocks(from, to));
            foreach (Session viewer in new[] { run.OwnerSession, holderSession })
            {
                CollectionAssert.AreEqual(new byte[] { 0, 1 }, viewer.Sent.OfType<DoorStatusUpdateMessage>()
                    .Where(body => body.Identity == door.Identity).Select(body => body.Unknown3).ToArray());
            }
            Assert.IsTrue(door.TryUse(run.Owner));
            doors.Tick(run.World, 0.1);
            Assert.IsTrue(door.IsOpen);
            Assert.IsFalse(doors.Blocks(from, to));
            run.Owner.Position = new AoVector3(10000, 10000, 10000);
            doors.Tick(run.World, 0.1);
            Assert.IsTrue(door.IsOpen, "The second player still holds the door open.");
            holder.Position = run.Owner.Position;
            doors.Tick(run.World, 0.1);
            Assert.IsFalse(door.IsOpen);
            Assert.IsTrue(doors.Blocks(from, to));
            Assert.IsFalse(door.CloseInhibited);
            Assert.AreEqual(before + 1, run.Dao.Calls);
            Assert.AreEqual(durable, run.Saved()!.Value);
            run.Leave(holder);
            run.Leave(run.Owner);
        });
    }

    [TestMethod]
    public void FailedPickAndRollbackLeaveTheLockIntactAndDoNotPublishSuccess()
    {
        using var run = new DoorRun();
        run.OnWorld(() =>
        {
            Door door = run.Doors[1];
            run.Place(run.Owner, door);
            run.OwnerSession.Sent.Clear();
            int before = run.Dao.Calls;
            Assert.AreEqual(BreakAndEnterResult.Failed, door.TryBreakAndEnter(run.Owner, door.LockDifficulty - 1));
            Assert.AreEqual(BreakAndEnterActions.Failed, DoorActions(run.OwnerSession, door).Single().ActionIdentity);
            Assert.AreEqual(before, run.Dao.Calls);
            Assert.IsTrue(door.IsLocked);
            Assert.IsFalse(door.IsOpen);
            run.Owner.Position = new AoVector3(10000, 10000, 10000);
            Assert.AreEqual(BreakAndEnterResult.Refused, door.TryBreakAndEnter(run.Owner, door.LockDifficulty));
            Assert.AreEqual(before, run.Dao.Calls);
            run.Owner.Position = door.Position;
            run.OwnerSession.Sent.Clear();

            run.Dao.Failure = new InvalidOperationException("Fixture rollback before commit.");
            Assert.AreEqual(BreakAndEnterResult.Refused, door.TryBreakAndEnter(run.Owner, door.LockDifficulty));
            run.Dao.Failure = null;
            Assert.AreEqual(before + 1, run.Dao.Calls);
            Assert.IsNull(run.Saved());
            Assert.IsTrue(door.IsLocked);
            Assert.IsFalse(door.IsOpen);
            Assert.AreEqual(0, DoorActions(run.OwnerSession, door).Length);
            Assert.AreEqual(BreakAndEnterResult.Unlocked, door.TryBreakAndEnter(run.Owner, door.LockDifficulty));
            Assert.IsNotNull(run.Saved());
            run.Leave(run.Owner);
        });
    }

    [TestMethod]
    public void LostAcknowledgementAfterDisconnectReconcilesBeforeAnyOtherMutation()
    {
        using var run = new DoorRun();
        var (holder, holderSession) = run.JoinWithDuplicatedKey(222);
        run.OnWorld(() =>
        {
            Door door = run.Doors[1];
            run.Place(run.Owner, door);
            run.Place(holder, door);
            holderSession.Sent.Clear();
            run.OwnerSession.Sent.Clear();
            int calls = run.Dao.Calls;
            int transaction = 0;
            run.Dao.BeforeCommit = _ =>
            {
                run.Dao.UnknownCommit = ++transaction == 1;
                if (transaction == 1)
                {
                    run.OwnerSession.Close();
                    run.OwnerSession.UnbindPlayer();
                }
                else
                {
                    Assert.AreEqual(2, transaction);
                    Assert.IsTrue(door.IsLocked, "Do not change live state before an authoritative readback.");
                    Assert.IsNotNull(run.Saved(), "The original transaction committed despite loss of acknowledgement.");
                }
            };
            Assert.AreEqual(BreakAndEnterResult.Refused, door.TryBreakAndEnter(run.Owner, door.LockDifficulty));
            run.Dao.BeforeCommit = null;
            Assert.AreEqual(calls + 2, run.Dao.Calls);
            Assert.IsFalse(door.IsLocked);
            Assert.IsFalse(door.IsOpen);
            Assert.AreEqual(0, DoorActions(holderSession, door).Length);
            Assert.AreEqual(0, DoorActions(run.OwnerSession, door).Length);
            Assert.AreEqual((byte)0, holderSession.Sent.OfType<DoorStatusUpdateMessage>().Single(body => body.Identity == door.Identity).Unknown2);
            Assert.AreEqual(BreakAndEnterResult.Refused, door.TryBreakAndEnter(holder, door.LockDifficulty));
            Assert.AreEqual(calls + 2, run.Dao.Calls);
            Assert.AreEqual(1L, run.Saved()!.Version);
            run.Leave(holder);
            run.Leave(run.Owner);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void InvalidSnapshotRejectsReconstructionBeforeRegistration(bool hashMismatch)
    {
        using var run = new DoorRun();
        run.OnWorld(() =>
        {
            Door door = run.Doors[1];
            run.Place(run.Owner, door);
            Assert.AreEqual(BreakAndEnterResult.Unlocked, door.TryBreakAndEnter(run.Owner, door.LockDifficulty));
            run.Leave(run.Owner);
        });
        var stored = run.Dao.Flags.Values.Single();
        stored.Value = hashMismatch
            ? JsonSerializer.Serialize(JsonSerializer.Deserialize<MissionDungeonDoorSnapshot>(stored.Value)! with { BindingSha256 = new string('0', 64) })
            : "{";
        int playfield = run.Parameters.DungeonPlayfield;
        run.Release();
        Assert.IsTrue(run.Fixture.Layouts.TryGenerate(run.Parameters, out DungeonLayout layout));
        var binding = new MissionDungeonDoorBinding(111, run.World.QuestId, run.Fixture.Store.Character!.AssignedAtUtcTicks,
            playfield, run.Fixture.Store.Generated!.AcgBuildingGeneratorJson);
        Assert.ThrowsExactly<InvalidDataException>(() => run.Fixture.Manager.GetOrCreateQuestDungeon(
            playfield, run.World.QuestId, layout, run.Fixture.Entrance, quality: run.Parameters.Quality, doorBinding: binding));
        Assert.IsFalse(run.Fixture.Manager.TryGetQuestDungeon(playfield, out _));
    }

    [TestMethod]
    [DataRow(QuestState.Abandoned)]
    [DataRow(QuestState.Expired)]
    [DataRow(QuestState.Completed)]
    public void EndedAssignmentCannotSaveAStaleDoorTransition(QuestState state)
    {
        using var run = new DoorRun();
        run.OnWorld(() =>
        {
            Door door = run.Doors[1];
            run.Place(run.Owner, door);
            run.OwnerSession.Sent.Clear();
            run.Dao.CharacterQuest!.State = (int)state;
            Assert.AreEqual(BreakAndEnterResult.Refused, door.TryBreakAndEnter(run.Owner, door.LockDifficulty));
            Assert.IsTrue(door.IsLocked);
            Assert.IsFalse(door.IsOpen);
            Assert.IsNull(run.Saved());
            Assert.AreEqual(0, DoorActions(run.OwnerSession, door).Length);
            run.Leave(run.Owner);
        });
    }

    static DoorFullUpdateMessage Spawn(Door door) => (DoorFullUpdateMessage)door.BuildSpawnMessage();

    static uint Flags(DoorFullUpdateMessage body) => body.Stats.Single(stat => stat.Value1 == CharacterStat.Flags).Value2;

    static ActionMessage[] DoorActions(Session session, Door door)
        => session.Sent.OfType<ActionMessage>().Where(body => body.Identity == door.Identity).ToArray();

    sealed class DoorRun : IDisposable
    {
        internal AuthoredMissionTestDao Dao { get; } = new();
        internal TimedDoorModule Measurement { get; }
        internal Fixture Fixture { get; }
        internal QuestDungeonPlayfield World { get; set; }
        internal QuestDungeonParameters Parameters { get; }
        internal Player Owner => Fixture.Player;
        internal Session OwnerSession => Fixture.Session;
        internal PlayfieldLocality Locality => World.GetRequiredService<PlayfieldLocality>();
        internal Door[] Doors => Registry.Dynels().OfType<Door>().OrderBy(door => door.Identity.Instance).ToArray();
        DynelRegistry Registry => World.GetRequiredService<DynelRegistry>();
        readonly Playfield _exterior;

        internal DoorRun()
        {
            Measurement = new TimedDoorModule(new MissionDungeonDoorModule(Dao));
            Fixture = new Fixture(Dao, playerId: 111, dungeonDoors: Measurement);
            try
            {
                // Capture-backed geometry and exact production initialization with a test-only frozen lock policy.
                Fixture.ConfigureTestPlan = plan => plan.LockedDoorChancePercent = 100;
                Fixture.TestSeed = 42;
                Assert.IsNull(Fixture.Accept());
                Parameters = Fixture.Parameters();
                var character = Fixture.Store.Character!;
                var generated = Fixture.Store.Generated!;
                Dao.CharacterQuest = new CharacterQuestCompletionSnapshotData
                {
                    CharacterId = character.CharacterId,
                    QuestId = character.QuestId,
                    Source = character.Source,
                    State = character.State,
                    Progress = character.Progress,
                    RequiredCount = character.RequiredCount,
                    AssignedAtUtcTicks = character.AssignedAtUtcTicks,
                    UpdatedAtUtcTicks = character.UpdatedAtUtcTicks,
                    OwnerType = generated.OwnerType,
                    OwnerId = generated.OwnerId,
                    ExpiresAtUtcTicks = generated.ExpiresAtUtcTicks,
                    DefinitionJson = generated.DefinitionJson,
                    AcgBuildingGeneratorJson = generated.AcgBuildingGeneratorJson
                };
                _exterior = Owner.Playfield!;
                Assert.IsTrue(Fixture.Lifecycle.TryEnter(Owner, Fixture.Target));
                World = (QuestDungeonPlayfield)OwnerSession.Transfers.Single().World;
                Assert.IsNotNull(World.WorldAccess.Instance);
                Assert.IsTrue(Doors.Length >= 4);
            }
            catch
            {
                Fixture.Dispose();
                throw;
            }
        }

        internal MissionFlagData? Saved(AuthoredMissionTestDao? storage = null)
        {
            var accepted = Fixture.Store.Character!;
            return (storage ?? Dao).GetFlag(new MissionKeyData(accepted.CharacterId, accepted.QuestId),
                MissionDungeonDoorFlag.Key(accepted.AssignedAtUtcTicks));
        }

        internal (Player, Session) JoinWithDuplicatedKey(int instance)
        {
            // Entry and key duplication share a request cooldown. Reopen the fixture service over the same accepted
            // rows so the next independent request does not depend on machine speed or sleeping.
            Fixture.RestartService();
            var key = Owner.Inventory.Inventory.Content.Single();
            int source = key.Key;
            int duplicatorSlot = Owner.Inventory.Inventory.FindFreeSlot();
            Assert.IsTrue(Owner.Inventory.Inventory.Add(duplicatorSlot,
                TestWorld.CreateItem(lowId: Fixture.Keys.DuplicatorTemplateId, instanceId: 700000)));
            Assert.IsTrue(Fixture.Lifecycle.TryDuplicateKey(Owner, new Identity { Type = IdentityType.Inventory, Instance = source },
                new Identity { Type = IdentityType.Inventory, Instance = duplicatorSlot }));
            int copySlot = Owner.Inventory.Inventory.Content.Single(row => row.Key != source && row.Value.LowId == Fixture.Keys.KeyTemplateId).Key;
            var copy = Owner.Inventory.Inventory.Remove(copySlot)!;
            Assert.AreEqual(Fixture.Store.Generated!.QuestId, Fixture.Store.Links[copy.InstanceId]);

            var holder = TestWorld.CreatePlayer(instance, "Key holder");
            var session = new Session();
            holder.Session = session;
            session.BindPlayer(holder);
            holder.Playfield = _exterior;
            holder.Position = new AoVector3(Fixture.Entrance.LocalX, Fixture.Entrance.LocalY, Fixture.Entrance.LocalZ);
            holder.Stats.Set(CharacterStat.Health, 100);
            holder.Stats.Set(CharacterStat.MaxHealth, 100);
            Assert.IsTrue(holder.Inventory.Inventory.Add(holder.Inventory.Inventory.FindFreeSlot(), copy));
            Assert.IsTrue(Fixture.Lifecycle.TryEnter(holder, Fixture.Target));
            Assert.AreSame(World, session.Transfers.Single().World);
            return (holder, session);
        }

        internal void OnWorld(Action action)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Assert.IsTrue(World.Dispatch(() =>
            {
                try
                {
                    action();
                    completion.SetResult();
                }
                catch (Exception exception) { completion.SetException(exception); }
            }));
            completion.Task.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
        }

        internal void Place(Player player, Door door) => Attach(player, (Session)player.Session!, door.Position);

        internal Task<BreakAndEnterResult> QueuePick(Door door, Player player)
        {
            var completion = new TaskCompletionSource<BreakAndEnterResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            Assert.IsTrue(World.PostAction(() =>
            {
                try { completion.SetResult(door.TryBreakAndEnter(player, door.LockDifficulty)); }
                catch (Exception exception) { completion.SetException(exception); }
            }));
            return completion.Task;
        }

        internal void Attach(Player player, Session session, AoVector3 position)
        {
            player.Session = session;
            session.BindPlayer(player);
            player.Playfield = World;
            player.Position = position;
            Assert.IsTrue(Registry.TryRegister(player));
            Locality.RegisterDynel(player);
            Locality.ActivatePlayerVisibility(player);
        }

        internal void Leave(Player player)
        {
            Locality.UnregisterDynel(player);
            Assert.IsTrue(Registry.UnregisterExact(player));
            player.Playfield = _exterior;
        }

        internal void Release()
        {
            Assert.IsTrue(Fixture.Manager.TryReleaseQuestDungeon(Parameters.DungeonPlayfield, World.QuestId));
            Fixture.RestartService();
        }

        public void Dispose() => Fixture.Dispose();
    }

    sealed class TimedDoorModule(IMissionDungeonDoorModule inner) : IMissionDungeonDoorModule
    {
        IReadOnlyList<DungeonDoorPlacement> _placements = [];
        IReadOnlyList<Door?> _doors = [];
        internal double LastMilliseconds { get; private set; }
        internal long LastAllocations { get; private set; }

        public IReadOnlyList<Door?> CreateDoors(QuestDungeonPlayfield playfield, IReadOnlyList<DungeonDoorPlacement> placements,
            MissionDungeonDoorBinding? binding)
        {
            long started = Stopwatch.GetTimestamp();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            IReadOnlyList<Door?> doors = inner.CreateDoors(playfield, placements, binding);
            LastAllocations = GC.GetAllocatedBytesForCurrentThread() - allocated;
            LastMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            _placements = placements;
            _doors = doors;
            return doors;
        }

        internal (double Milliseconds, long Allocations) MeasureInitialDoors(QuestDungeonPlayfield playfield)
        {
            // Same geometry and templates without snapshot lookup or application, outside the reconstruction timer.
            long started = Stopwatch.GetTimestamp();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            Door?[] initial = MissionDungeonDoorModule.CreateInitialDoors(playfield, _placements);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            CollectionAssert.AreEqual(initial.Select(door => door?.Identity).ToArray(), _doors.Select(door => door?.Identity).ToArray());
            return (elapsed, bytes);
        }
    }
}
