namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

using AORebirth.Database.Domain.Quests;
using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Missions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Quests.Dungeons;

using AoVector3 = AORebirth.Core.Vector.Vector3;
using Fixture = QuestDungeonDestinationTests.Fixture;
using ObjectiveRun = MissionChestObjectiveIntegrationTests.ObjectiveRun;
using Session = QuestDungeonDestinationTests.Session;

[TestClass]
[DoNotParallelize]
public sealed class MissionChestLockIntegrationTests
{
    const int Quality = 125;
    const int Difficulty = 17;
    const uint LockedFlag = 0x40;
    const int RetailUnlock = 0x73;
    const int RetailFailure = 0x65;
    const int ReplaySchema = 1;
    const int MaximumReplayBytes = 4 * 1024 * 1024;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void CommittedMissionChestPickAcknowledgesThenUnlocksAndPublishesExistingContents()
    {
        using var run = LockedRun();
        OnWorld(run.World, () =>
        {
            Player owner = run.Fixture.Player;
            Session session = run.Fixture.Session;
            Chest chest = Chests(run.World).First();
            Assert.IsTrue(chest.IsLocked);
            Assert.AreEqual(Difficulty, chest.LockDifficulty);
            Assert.AreEqual(LockedFlag, SpawnFlags(chest) & LockedFlag);
            Assert.IsFalse(((ChestItemFullUpdateMessage)chest.BuildSpawnMessage()).Stats
                .Any(stat => stat.Value1 == CharacterStat.LockDifficulty),
                "Verified retail locked chest spawns carry the Flags bit without common stat 299.");
            Attach(run.World, owner, session, chest.Position);
            session.Sent.Clear();
            Assert.IsFalse(chest.TryUse(owner));
            Assert.AreEqual(0, session.Sent.Count);

            GenericCmdMessage request = PickRequest(owner, chest, Difficulty);
            var handler = Handler(run);
            long version = Flag(run.Dao, chest.Identity.Instance).Version;
            Assert.AreEqual(new MissionChestLockSnapshot(MissionChestLockSnapshot.CurrentVersion, Difficulty, true),
                SavedLock(run.Dao, chest.Identity.Instance));
            ItemPlacement[] originalItems = Contents(chest);
            Assert.IsTrue(originalItems.Length > 0);
            int calls = run.Dao.Calls;
            int reads = run.Dao.CharacterReads;
            run.Dao.BeforeCommit = working =>
            {
                Assert.IsTrue(chest.IsLocked);
                Assert.IsTrue(SavedLock(run.Dao, chest.Identity.Instance).IsLocked);
                Assert.IsFalse(SavedLock(working, chest.Identity.Instance).IsLocked);
                Assert.AreEqual(0, session.Sent.Count, "No success, contents or acknowledgement may escape before commit.");
            };

            long started = Stopwatch.GetTimestamp();
            long initialAllocation = GC.GetAllocatedBytesForCurrentThread();
            handler.Handle(request, session);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - initialAllocation;
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            run.Dao.BeforeCommit = null;

            Assert.IsFalse(chest.IsLocked);
            Assert.IsTrue(chest.IsOpen);
            Assert.AreEqual(0u, SpawnFlags(chest) & LockedFlag);
            Assert.AreEqual(version + 1, Flag(run.Dao, chest.Identity.Instance).Version);
            Assert.AreEqual(calls + 1, run.Dao.Calls);
            CollectionAssert.AreEqual(originalItems, Contents(chest));
            AssertRetailActions(session, request, RetailUnlock, expectsContents: true);
            Assert.IsNotNull(owner.Inventory.Inventory.Content[request.Target[0].Instance]);

            session.Sent.Clear();
            handler.Handle(request, session);
            Assert.AreEqual(calls + 1, run.Dao.Calls, "A duplicate pick must not execute another assignment transaction.");
            Assert.IsFalse(session.Sent.OfType<ActionMessage>().Any(action => action.ActionIdentity == RetailUnlock));
            Assert.IsFalse(session.Sent.OfType<InventoryUpdateMessage>().Any(contents => contents.BagIdentity == chest.Identity));
            TestContext.WriteLine("MISSION_CHEST_LOCK_INTERACTION " + JsonSerializer.Serialize(new
            {
                WallMs = elapsed, ThreadAllocatedBytes = allocated, DaoTransactions = run.Dao.Calls - calls,
                DaoCharacterReads = run.Dao.CharacterReads - reads, SnapshotWrites = Flag(run.Dao, chest.Identity.Instance).Version - version,
                LootItems = originalItems.Length
            }));
            Leave(run.World, owner);
        });
    }

    [TestMethod]
    public void FailedPickAndPrecommitFailureLeaveChestAndDurableSnapshotLocked()
    {
        using var run = LockedRun();
        OnWorld(run.World, () =>
        {
            Player owner = run.Fixture.Player;
            Session session = run.Fixture.Session;
            Chest chest = Chests(run.World).First();
            Attach(run.World, owner, session, chest.Position);
            var handler = Handler(run);
            GenericCmdMessage request = PickRequest(owner, chest, Difficulty - 1);
            MissionFlagData original = Flag(run.Dao, chest.Identity.Instance);
            ItemPlacement[] contents = Contents(chest);

            session.Sent.Clear();
            handler.Handle(request, session);
            AssertRetailActions(session, request, RetailFailure, expectsContents: false);
            Assert.IsTrue(chest.IsLocked);
            Assert.AreEqual(original.Value, Flag(run.Dao, chest.Identity.Instance).Value);

            owner.Stats.Set(CharacterStat.BreakingEntry, Difficulty);
            session.Sent.Clear();
            run.Dao.Failure = new InvalidOperationException("Test failure before durable commit.");
            handler.Handle(request, session);
            run.Dao.Failure = null;
            Assert.IsTrue(chest.IsLocked);
            Assert.IsFalse(chest.IsOpen);
            Assert.AreEqual(original.Version, Flag(run.Dao, chest.Identity.Instance).Version);
            Assert.AreEqual(original.Value, Flag(run.Dao, chest.Identity.Instance).Value);
            CollectionAssert.AreEqual(contents, Contents(chest));
            Assert.IsFalse(session.Sent.OfType<GenericCmdMessage>().Any(ack => ack.Temp1 == 1));
            Assert.IsFalse(session.Sent.OfType<ActionMessage>().Any(action => action.ActionIdentity == RetailUnlock));
            Assert.IsFalse(session.Sent.OfType<InventoryUpdateMessage>().Any(message => message.BagIdentity == chest.Identity));
            Leave(run.World, owner);
        });
    }

    [TestMethod]
    public void LostCommitAcknowledgementReadsDurableUnlockWithoutRepeatingActorEffects()
    {
        using var run = LockedRun();
        OnWorld(run.World, () =>
        {
            Player owner = run.Fixture.Player;
            Session session = run.Fixture.Session;
            Chest chest = Chests(run.World).First();
            Attach(run.World, owner, session, chest.Position);
            GenericCmdMessage request = PickRequest(owner, chest, Difficulty);
            long version = Flag(run.Dao, chest.Identity.Instance).Version;
            int attempt = 0;
            run.Dao.BeforeCommit = _ =>
            {
                run.Dao.UnknownCommit = ++attempt == 1;
                if (attempt == 1)
                    Assert.IsTrue(chest.IsLocked);
                else
                    Assert.IsFalse(SavedLock(run.Dao, chest.Identity.Instance).IsLocked, "Authoritative read sees the first commit.");
            };
            session.Sent.Clear();
            Handler(run).Handle(request, session);
            run.Dao.BeforeCommit = null;
            run.Dao.UnknownCommit = false;
            Assert.IsFalse(SavedLock(run.Dao, chest.Identity.Instance).IsLocked);
            Assert.IsFalse(chest.IsLocked);
            Assert.IsFalse(chest.IsOpen, "An uncertain commit cannot reopen the actor's loot session.");
            Assert.AreEqual(version + 1, Flag(run.Dao, chest.Identity.Instance).Version);
            Assert.IsFalse(session.Sent.OfType<GenericCmdMessage>().Any(ack => ack.Temp1 == 1));
            Assert.IsFalse(session.Sent.OfType<InventoryUpdateMessage>().Any(message => message.BagIdentity == chest.Identity));
            Assert.AreEqual(BreakAndEnterResult.Refused, chest.TryBreakAndEnter(owner, Difficulty));
            Assert.AreEqual(version + 1, Flag(run.Dao, chest.Identity.Instance).Version);
            Leave(run.World, owner);
        });
    }

    [TestMethod]
    [DataRow(QuestState.Abandoned)]
    [DataRow(QuestState.Expired)]
    [DataRow(QuestState.Completed)]
    public void EndedAssignmentRejectsDurablePickEvenWhenOldWorldIsStillRegistered(QuestState ended)
    {
        using var run = LockedRun();
        OnWorld(run.World, () =>
        {
            Player owner = run.Fixture.Player;
            Session session = run.Fixture.Session;
            Chest chest = Chests(run.World).First();
            Attach(run.World, owner, session, chest.Position);
            MissionFlagData snapshot = Flag(run.Dao, chest.Identity.Instance);
            run.Dao.CharacterQuest!.State = (int)ended;
            session.Sent.Clear();
            Assert.AreEqual(BreakAndEnterResult.Refused, chest.TryBreakAndEnter(owner, Difficulty));
            Assert.IsTrue(chest.IsLocked);
            Assert.AreEqual(snapshot.Value, Flag(run.Dao, chest.Identity.Instance).Value);
            Assert.AreEqual(0, session.Sent.OfType<ActionMessage>().Count());
            Leave(run.World, owner);
        });
    }

    [TestMethod]
    public async Task TwoQueuedPlayersObserveExactlyOneDurableUnlock()
    {
        using var run = LockedRun();
        Chest chest = Chests(run.World).First();
        Player owner = run.Fixture.Player;
        Player other = run.OtherPlayer();
        var otherSession = (Session)other.Session!;
        OnWorld(run.World, () =>
        {
            Attach(run.World, owner, run.Fixture.Session, chest.Position);
            Attach(run.World, other, otherSession, chest.Position);
            Assert.IsTrue(run.World.GetRequiredService<PlayfieldLocality>().IsVisibleTo(chest, other));
            run.Fixture.Session.Sent.Clear();
            otherSession.Sent.Clear();
        });

        int calls = run.Dao.Calls;
        BreakAndEnterResult[] results = await Task.WhenAll(QueuePick(owner), QueuePick(other)).WaitAsync(TimeSpan.FromSeconds(15));
        CollectionAssert.AreEquivalent(new[] { BreakAndEnterResult.Unlocked, BreakAndEnterResult.Refused }, results);
        Assert.AreEqual(calls + 1, run.Dao.Calls);
        OnWorld(run.World, () =>
        {
            Assert.IsFalse(chest.IsLocked);
            Assert.IsFalse(SavedLock(run.Dao, chest.Identity.Instance).IsLocked);
            ActionMessage first = run.Fixture.Session.Sent.OfType<ActionMessage>()
                .Single(action => action.Identity == chest.Identity && action.ActionIdentity == RetailUnlock);
            ActionMessage second = otherSession.Sent.OfType<ActionMessage>()
                .Single(action => action.Identity == chest.Identity && action.ActionIdentity == RetailUnlock);
            Assert.AreEqual(first.Target, second.Target);
            Leave(run.World, other);
            Leave(run.World, owner);
        });

        Task<BreakAndEnterResult> QueuePick(Player player)
        {
            var completion = new TaskCompletionSource<BreakAndEnterResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            Assert.IsTrue(run.World.PostAction(() =>
            {
                try { completion.SetResult(chest.TryBreakAndEnter(player, Difficulty)); }
                catch (Exception exception) { completion.SetException(exception); }
            }));
            return completion.Task;
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ReconnectUsesTheSavedUnlockAndRemainingLootAfterPolicyChanges(bool removeContents)
    {
        using var run = LockedRun();
        Chest chest = Chests(run.World).First();
        int instance = chest.Identity.Instance;
        ItemPlacement[] initial = Contents(chest);
        OnWorld(run.World, () =>
        {
            Player player = run.Fixture.Player;
            Attach(run.World, player, run.Fixture.Session, chest.Position);
            Assert.AreEqual(BreakAndEnterResult.Unlocked, chest.TryBreakAndEnter(player, Difficulty));
            Leave(run.World, player);
        });
        if (removeContents)
            MarkTaken(run.Dao, run.Fixture.Player.Identity.Instance, initial);
        run.Fixture.OverrideChestPolicy = policy => WithLock(policy, Quality, Difficulty + 1);
        QuestDungeonPlayfield world = Rebuild(run);
        Chest restored = Chests(world).Single(candidate => candidate.Identity.Instance == instance);
        Assert.AreEqual(chest.Identity, restored.Identity);
        Assert.AreEqual(chest.Position, restored.Position);
        Assert.AreEqual(Difficulty, restored.LockDifficulty);
        Assert.IsFalse(restored.IsLocked);
        Assert.IsFalse(restored.IsOpen);
        CollectionAssert.AreEqual(removeContents ? Array.Empty<ItemPlacement>() : initial, Contents(restored));
        if (removeContents)
            Assert.IsTrue(initial.All(item => run.Dao.Items[item.Instance].ContainerType == (int)IdentityType.Inventory));
        OnWorld(world, () =>
        {
            var reconnect = new Session();
            Player player = run.Fixture.Player;
            Attach(world, player, reconnect, restored.Position);
            ChestItemFullUpdateMessage first = reconnect.Sent.OfType<ChestItemFullUpdateMessage>()
                .Single(message => message.Identity == restored.Identity);
            Assert.AreEqual(0u, first.Stats.Single(stat => stat.Value1 == CharacterStat.Flags).Value2 & LockedFlag);
            Assert.IsTrue(restored.TryUse(player));
            Assert.AreEqual(removeContents ? 0 : initial.Length, reconnect.Sent.OfType<InventoryUpdateMessage>()
                .Single(message => message.BagIdentity == restored.Identity).Entries.Length);
            Leave(world, player);
        });
    }

    [TestMethod]
    public void ExistingSnapshotWithoutLockRemainsUnlockedAfterAnOptInPolicyAppears()
    {
        using var run = new ObjectiveRun(2, quality: Quality);
        Chest first = Chests(run.World).First();
        Assert.IsFalse(first.IsLocked);
        ItemPlacement[] initial = Contents(first);
        run.Fixture.OverrideChestPolicy = policy => WithLock(policy, Quality, Difficulty);
        QuestDungeonPlayfield world = Rebuild(run);
        Chest restored = Chests(world).Single(candidate => candidate.Identity == first.Identity);
        Assert.IsFalse(restored.IsLocked);
        Assert.AreEqual(0, restored.LockDifficulty);
        CollectionAssert.AreEqual(initial, Contents(restored));
    }

    [TestMethod]
    public void AnUnconfiguredMissionQualityDoesNotCreateALock()
    {
        using var run = new ObjectiveRun(2, quality: Quality,
            overrideChestPolicy: policy => WithLock(policy, Quality - 1, Difficulty));
        Assert.IsTrue(Chests(run.World).All(chest => !chest.IsLocked && chest.LockDifficulty == 0));
    }

    [TestMethod]
    [TestCategory("MissionDungeonChestLockProcessCapture")]
    public void CaptureUnlockedChestStateForSeparateTestHost()
    {
        var generator = MissionChestObjectiveIntegrationTests.CreateRetainedGenerator(
            RequiredDirectory("AO_REBIRTH_DUNGEON_TEST_ROOT"));
        const int retainedQuality = 22;
        using var run = new ObjectiveRun(2, retainedLayouts: generator, seed: 42, quality: retainedQuality, useMultiFloorProfile: true,
            overrideChestPolicy: policy => WithLock(policy, retainedQuality, Difficulty));
        Chest chest = Chests(run.World).First();
        var inventory = Contents(chest);
        Assert.IsTrue(inventory.Length > 0);
        OnWorld(run.World, () =>
        {
            Player player = run.Fixture.Player;
            Attach(run.World, player, run.Fixture.Session, chest.Position);
            Assert.AreEqual(BreakAndEnterResult.Unlocked, chest.TryBreakAndEnter(player, Difficulty));
            Leave(run.World, player);
        });
        var store = run.Fixture.Store;
        var snapshot = new ChestReplaySnapshot(ReplaySchema, Environment.ProcessId, store.Generated!, store.Character!,
            store.Keys.ToArray(), store.Links, AuthoredMissionTestDao.CloneCharacterQuest(run.Dao.CharacterQuest)!,
            run.Dao.Flags.Values.ToArray(), run.Dao.Objectives.Values.ToArray(), run.Dao.Observations.ToArray(),
            run.Dao.Items.Values.ToArray(), run.World.Layout.GeneratorPayload, chest.Identity.Instance, inventory);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot);
        Assert.IsTrue(bytes.Length is > 0 and <= MaximumReplayBytes);
        using var output = new FileStream(SnapshotPath(), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Write(bytes);
        TestContext.WriteLine("MISSION_DUNGEON_CHEST_LOCK_PROCESS_CAPTURE " + JsonSerializer.Serialize(new
        {
            snapshot.CapturePid, snapshot.UnlockedChest, Items = inventory.Length, sha256 = Digest(bytes)
        }));
    }

    [TestMethod]
    [TestCategory("MissionDungeonChestLockProcessReplay")]
    public void RestoreUnlockedChestAndContentsInSeparateTestHost()
    {
        string path = SnapshotPath();
        Assert.IsTrue(new FileInfo(path).Length is > 0 and <= MaximumReplayBytes);
        byte[] bytes = File.ReadAllBytes(path);
        var snapshot = JsonSerializer.Deserialize<ChestReplaySnapshot>(bytes);
        Assert.IsNotNull(snapshot);
        Assert.AreEqual(ReplaySchema, snapshot.Schema);
        Assert.AreNotEqual(snapshot.CapturePid, Environment.ProcessId);
        Assert.IsTrue(QuestDungeonParameters.TryParse(snapshot.Generated.AcgBuildingGeneratorJson, out var accepted));
        Assert.IsNotNull(accepted.Content);
        var dao = new AuthoredMissionTestDao
        {
            CharacterQuest = snapshot.Completion,
            Flags = snapshot.Flags.ToDictionary(flag => new MissionKeyData(flag.CharacterId, flag.QuestId) + "|" + flag.FlagKey),
            Objectives = snapshot.Objectives.ToDictionary(row => new MissionObjectiveKeyData(
                new MissionKeyData(row.CharacterId, row.QuestId), row.ObjectiveId)),
            Observations = new(snapshot.Observations),
            Items = snapshot.Inventory.ToDictionary(item => item.InstanceId)
        };
        var generator = MissionChestObjectiveIntegrationTests.CreateRetainedGenerator(
            RequiredDirectory("AO_REBIRTH_DUNGEON_TEST_RESTART_ROOT"));
        var ids = new StubInstanceIdAllocator();
        var templates = MissionChestPlacementTests.Templates.Value;
        using var fixture = new Fixture(dao, new ItemBuilder(templates, ids, new StubLogger()), templates: templates,
            inventory: new MissionChestObjectiveIntegrationTests.ObjectiveInventory(dao), ids: ids, playerId: 111,
            enableMissionPopulationPersistence: true, layouts: generator);
        fixture.OverrideChestPolicy = policy => WithLock(policy, accepted.Quality, Difficulty + 1);
        fixture.Store.Generated = snapshot.Generated;
        fixture.Store.Character = snapshot.Assignment;
        fixture.Store.Keys.AddRange(snapshot.Keys);
        foreach (var link in snapshot.Links)
            fixture.Store.Links.Add(link.Key, link.Value);
        var world = (QuestDungeonPlayfield)fixture.Service.ResolveLogin(accepted.DungeonPlayfield).Playfield;
        Assert.AreEqual(accepted.Content, world.Layout.Content);
        CollectionAssert.AreEqual(snapshot.Layout, world.Layout.GeneratorPayload);
        Chest chest = Chests(world).Single(item => item.Identity.Instance == snapshot.UnlockedChest);
        Assert.IsFalse(chest.IsLocked);
        Assert.IsFalse(chest.IsOpen);
        Assert.AreEqual(Difficulty, chest.LockDifficulty);
        CollectionAssert.AreEqual(snapshot.Contents, Contents(chest));
        Assert.AreEqual(snapshot.Inventory.Length, dao.Items.Count);
        OnWorld(world, () =>
        {
            Attach(world, fixture.Player, fixture.Session, chest.Position);
            ChestItemFullUpdateMessage first = fixture.Session.Sent.OfType<ChestItemFullUpdateMessage>()
                .Single(message => message.Identity == chest.Identity);
            Assert.AreEqual(0u, first.Stats.Single(stat => stat.Value1 == CharacterStat.Flags).Value2 & LockedFlag);
            Leave(world, fixture.Player);
        });
        var admission = new QuestDungeonParameters
        {
            Seed = accepted.Seed, Quality = accepted.Quality, DungeonPlayfield = accepted.DungeonPlayfield,
            EntranceInstance = accepted.EntranceInstance
        };
        Assert.IsTrue(generator.ConfigureNewDungeon(admission, accepted.IsTeam));
        Assert.AreNotEqual(accepted.Content, admission.Content, "The active content revision actually changed.");
        TestContext.WriteLine("MISSION_DUNGEON_CHEST_LOCK_PROCESS_REPLAY " + JsonSerializer.Serialize(new
        {
            snapshot.CapturePid, ReplayPid = Environment.ProcessId, snapshot.UnlockedChest, Items = snapshot.Contents.Length,
            sha256 = Digest(bytes), dao.Calls
        }));
    }

    static ObjectiveRun LockedRun() => new(2, quality: Quality, overrideChestPolicy: policy => WithLock(policy, Quality, Difficulty));

    static MissionChestPolicy WithLock(MissionChestPolicy? input, int quality, int difficulty)
    {
        MissionChestPolicy policy = input?.Clone() ?? throw new InvalidOperationException("A test lock requires the existing production chest policy.");
        policy.Locking = new MissionChestLockPolicy(1, new() { [quality] = difficulty });
        return policy;
    }

    static Chest[] Chests(QuestDungeonPlayfield world)
    {
        Chest[] chests = world.GetRequiredService<DynelRegistry>().Dynels().OfType<Chest>()
            .OrderBy(chest => chest.Identity.Instance).ToArray();
        Assert.IsTrue(chests.Length > 0, "The representative real layout must produce a nonempty chest population.");
        return chests;
    }

    QuestDungeonPlayfield Rebuild(ObjectiveRun run)
    {
        int playfield = run.Fixture.Parameters().DungeonPlayfield;
        Assert.IsTrue(run.Fixture.Manager.TryReleaseQuestDungeon(playfield, run.World.QuestId));
        run.Fixture.RestartService();
        using var process = Process.GetCurrentProcess();
        TimeSpan cpu = process.TotalProcessorTime;
        long start = Stopwatch.GetTimestamp();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        int calls = run.Dao.Calls;
        int reads = run.Dao.CharacterReads;
        var world = (QuestDungeonPlayfield)run.Fixture.Service.ResolveLogin(playfield).Playfield;
        Assert.AreNotSame(run.World, world);
        TestContext.WriteLine("MISSION_CHEST_LOCK_RECONSTRUCTION " + JsonSerializer.Serialize(new
        {
            WallMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds,
            ProcessCpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds,
            ThreadAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated,
            DaoTransactions = run.Dao.Calls - calls, DaoCharacterReads = run.Dao.CharacterReads - reads
        }));
        return world;
    }

    static GenericCmdMessageHandler Handler(ObjectiveRun run) =>
        new(run.World.GetRequiredService<IInventoryRepository>(), run.Fixture.Items, run.Fixture.Manager.AuthoredQuests);

    internal static GenericCmdMessage PickRequest(Player player, Chest chest, int skill)
    {
        player.Stats.Set(CharacterStat.BreakingEntry, skill);
        int slot = player.Inventory.Inventory.FindFreeSlot();
        Assert.IsTrue(slot >= 0);
        Assert.IsTrue(player.Inventory.Inventory.Add(slot, TestWorld.CreateItem(
            lowId: 95577, highId: 95577, instanceId: 719999, can: CanFlags.BreakAndEnter)));
        return new GenericCmdMessage
        {
            Identity = player.Identity, User = player.Identity, Action = GenericCmdAction.UseItemOnItem, Unknown = 1, Count = 26,
            Target = [new Identity { Type = IdentityType.Inventory, Instance = slot }, chest.Identity]
        };
    }

    internal static void AssertRetailActions(Session session, GenericCmdMessage request, int result, bool expectsContents)
    {
        var ack = session.Sent.OfType<GenericCmdMessage>().Single();
        Assert.AreEqual(1, ack.Temp1);
        Assert.AreEqual(0, Convert.ToInt32(ack.Unknown));
        Assert.AreEqual(request.Count, ack.Count);
        Assert.AreEqual(request.Action, ack.Action);
        CollectionAssert.AreEqual(request.Target, ack.Target);
        var callback = session.Sent.OfType<ActionMessage>().Single(action => action.Identity == request.Target[1]);
        Assert.AreEqual(result, callback.ActionIdentity);
        Assert.AreEqual(1, callback.ActionCode);
        Assert.AreEqual(0, Convert.ToInt32(callback.Unknown));
        Assert.AreEqual(request.Identity, callback.Target);
        Assert.IsTrue(session.Sent.IndexOf(ack) < session.Sent.IndexOf(callback));
        // Original client body grammar from the positive and failed retained exchanges.
        // Recorded runtime identities and sequence count are replaced with those of this generated test world.
        byte[] expectedAck = Convert.FromHexString("525268580000C3500000000000000000010000000000000005000000000000C3500000000000000068000000000000C74900000000");
        PutIdentity(expectedAck, 4, request.Identity);
        BinaryPrimitives.WriteInt32BigEndian(expectedAck.AsSpan(17, 4), request.Count);
        PutIdentity(expectedAck, 29, request.User);
        PutIdentity(expectedAck, 37, request.Target[0]);
        PutIdentity(expectedAck, 45, request.Target[1]);
        CollectionAssert.AreEqual(expectedAck, MissionChestProtocolTests.Serialize(ack));
        byte[] expectedCallback = Convert.FromHexString("2049527C0000C749000000000000000001000000000000C35000000000");
        PutIdentity(expectedCallback, 4, request.Target[1]);
        BinaryPrimitives.WriteInt32BigEndian(expectedCallback.AsSpan(17, 4), result);
        PutIdentity(expectedCallback, 21, request.Identity);
        CollectionAssert.AreEqual(expectedCallback, MissionChestProtocolTests.Serialize(callback));
        var updates = session.Sent.OfType<InventoryUpdateMessage>().Where(message => message.BagIdentity == request.Target[1]).ToArray();
        Assert.AreEqual(expectsContents ? 1 : 0, updates.Length);
        if (expectsContents)
        {
            Assert.AreEqual(1, updates[0].Unknown2);
            Assert.IsTrue(session.Sent.IndexOf(callback) < session.Sent.IndexOf(updates[0]));
        }
    }

    static void PutIdentity(byte[] body, int offset, Identity identity)
    {
        BinaryPrimitives.WriteInt32BigEndian(body.AsSpan(offset, 4), (int)identity.Type);
        BinaryPrimitives.WriteInt32BigEndian(body.AsSpan(offset + 4, 4), identity.Instance);
    }

    static uint SpawnFlags(Chest chest) => ((ChestItemFullUpdateMessage)chest.BuildSpawnMessage()).Stats
        .Single(stat => stat.Value1 == CharacterStat.Flags).Value2;

    static MissionFlagData Flag(AuthoredMissionTestDao dao, int instance)
        => dao.Flags.Values.Single(flag => flag.FlagKey.Contains(":chest:", StringComparison.Ordinal)
            && JsonSerializer.Deserialize<MissionChestSnapshot>(flag.Value)!.ContainerInstance == instance);

    static MissionChestLockSnapshot SavedLock(AuthoredMissionTestDao dao, int instance)
        => JsonSerializer.Deserialize<MissionChestSnapshot>(Flag(dao, instance).Value)?.Lock
            ?? throw new InvalidDataException("The sealed chest fixture requires its lock snapshot.");

    static ItemPlacement[] Contents(Chest chest) => chest.Loot.Content.OrderBy(entry => entry.Key)
        .Select(entry => new ItemPlacement(entry.Key, entry.Value.InstanceId, entry.Value.LowId, entry.Value.HighId,
            entry.Value.Quality, entry.Value.StackCount)).ToArray();

    static void MarkTaken(AuthoredMissionTestDao dao, int player, ItemPlacement[] contents)
    {
        foreach (ItemPlacement item in contents)
        {
            var row = dao.Items[item.Instance];
            row.ContainerType = (int)IdentityType.Inventory;
            row.ContainerInstance = player;
            row.ContainerPlacement = 80 + item.Slot;
        }
    }

    static void Attach(QuestDungeonPlayfield world, Player player, Session session, AoVector3 position)
    {
        player.Session = session;
        session.BindPlayer(player);
        player.Playfield = world;
        player.Position = position;
        Assert.IsTrue(world.GetRequiredService<DynelRegistry>().TryRegister(player));
        var locality = world.GetRequiredService<PlayfieldLocality>();
        locality.RegisterDynel(player);
        locality.ActivatePlayerVisibility(player);
    }

    static void Leave(QuestDungeonPlayfield world, Player player)
    {
        world.GetRequiredService<PlayfieldLocality>().UnregisterDynel(player);
        Assert.IsTrue(world.GetRequiredService<DynelRegistry>().UnregisterExact(player));
    }

    static void OnWorld(QuestDungeonPlayfield world, Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.IsTrue(world.Dispatch(() =>
        {
            try { action(); completion.SetResult(); }
            catch (Exception exception) { completion.SetException(exception); }
        }));
        completion.Task.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
    }

    static string RequiredDirectory(string setting)
    {
        string? path = Environment.GetEnvironmentVariable(setting);
        Assert.IsFalse(string.IsNullOrWhiteSpace(path), "Set " + setting + " to an owned, existing test directory.");
        Assert.IsTrue(Directory.Exists(path));
        return path!;
    }

    static string SnapshotPath()
        => Path.Combine(RequiredDirectory("AO_REBIRTH_DUNGEON_CHEST_LOCK_REPLAY_SNAPSHOT_ROOT"), "replay-chest-lock.json");

    static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public sealed record ItemPlacement(int Slot, int Instance, int Low, int High, int Quality, int Count);

    public sealed record ChestReplaySnapshot(int Schema, int CapturePid, GeneratedQuestRow Generated, CharacterQuestRow Assignment,
        QuestDungeonKeyItemRow[] Keys, System.Collections.Generic.Dictionary<int, string> Links, CharacterQuestCompletionSnapshotData Completion,
        MissionFlagData[] Flags, MissionObjectiveProgressData[] Objectives, string[] Observations, MissionItemInstanceData[] Inventory,
        byte[] Layout, int UnlockedChest, ItemPlacement[] Contents);
}
