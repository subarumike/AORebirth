namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

using AORebirth.Database.Domain.Quests;
using AORebirth.Interfaces.Persistence.Missions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Quests.Dungeons;

using Fixture = QuestDungeonDestinationTests.Fixture;
using ObjectiveRun = MissionChestObjectiveIntegrationTests.ObjectiveRun;

[TestClass]
[DoNotParallelize]
public sealed class MissionDungeonTrapProcessTests
{
    const int Owner = 111;
    const int Format = 2;
    const int MaximumBytes = 4 * 1024 * 1024;
    const string TestGameDataRoot = "AO_REBIRTH_PHASE5_TEST_GAMEDATA";
    const int TestLockDifficulty = 17;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [TestCategory("MissionDungeonTrapProcessCapture")]
    public void CaptureSpentTrapInOriginalMultiFloorDungeon() => CaptureSpentTrap(failureAfterCommit: false);

    [TestMethod]
    [TestCategory("MissionDungeonTrapProcessCapture")]
    public void CaptureDurableClaimWithEffectUnpublished() => CaptureSpentTrap(failureAfterCommit: true);

    [TestMethod]
    [TestCategory("MissionPhase5GameDataCapture")]
    public void CaptureConfiguredLockAndSmokeBomb() => CaptureSpentTrap(failureAfterCommit: false, privateGameData: true);

    void CaptureSpentTrap(bool failureAfterCommit, bool privateGameData = false)
    {
        string baseline = RequiredDirectory(privateGameData ? TestGameDataRoot : "AO_REBIRTH_DUNGEON_TEST_ROOT");
        using var measure = new DungeonColdPathPerformanceTests.Measurement { Phase = "trap_initial_generation" };
        var generator = measure.Measure("generator_startup", () => MissionChestObjectiveIntegrationTests.CreateRetainedGenerator(baseline));
        using var run = new ObjectiveRun(2, retainedLayouts: generator, performance: measure, seed: 42, quality: 22,
            useMultiFloorProfile: true, overrideChestPolicy: privateGameData ? null : input =>
            {
                MissionChestPolicy policy = input?.Clone() ?? throw new InvalidOperationException("The retained layout requires a chest policy.");
                policy.AttachedTrap = new MissionChestTrapPolicy(MissionChestTrapPolicy.CurrentVersion, 0,
                    MissionDungeonTrapTests.CapturedLowResource());
                return policy;
            });
        QuestDungeonPlayfield world = run.World;
        Assert.AreEqual(341, run.Fixture.Parameters().LayoutPlan!.StyleId);
        Assert.AreEqual(2, run.Fixture.Parameters().LayoutPlan!.FloorCount);
        DynelRegistry registry = world.GetRequiredService<DynelRegistry>();
        FrozenTrap[] population = TrapPopulation(run.Dao);
        FrozenTrap target = population.Single();
        Chest[] chests = registry.Dynels().OfType<Chest>().ToArray();
        Chest chest = chests.Single(chest => chest.Identity.Instance == target.Chest);
        Assert.IsFalse(target.Triggered);
        Assert.AreEqual<Guid?>(Guid.Empty, target.TriggerOperation);
        if (privateGameData)
        {
            Assert.IsTrue(chest.IsLocked);
            Assert.AreEqual(TestLockDifficulty, chest.LockDifficulty);
            Assert.AreEqual(83957, generator.ChestPolicy?.AttachedTrap?.Resource.EffectNanoId);
        }
        Identity trapIdentity = TrapIdentity(target.Trap);
        LootEntry[] contents = Contents(chest);
        Assert.IsTrue(contents.Length > 0);
        int calls = run.Dao.Calls;
        int reads = run.Dao.CharacterReads;
        int attempts = 0;
        if (failureAfterCommit)
        {
            run.Dao.BeforeCommit = _ =>
            {
                if (++attempts == 1)
                {
                    // The existing test DAO publishes the row, then hides the commit acknowledgement.
                    run.Dao.UnknownCommit = true;
                    return;
                }

                throw new InvalidOperationException("Injected failure before authoritative trap readback returns.");
            };
        }

        string interactionStage = failureAfterCommit ? "open_to_unconfirmed_durable_trap" : "open_to_durable_trap_and_effect";
        measure.Measure(interactionStage, () =>
        {
            OnWorld(world, () =>
            {
                Attach(run.Fixture, world, registry, chest);
                if (privateGameData)
                    UnlockConfiguredChest(run, chest);
                run.Fixture.Session.Sent.Clear();
                Use(run.Fixture, world, chest);
                Assert.AreEqual(1, run.Fixture.Session.Sent.OfType<InventoryUpdateMessage>().Count(packet => packet.BagIdentity == chest.Identity));
                Assert.AreEqual(0, run.Fixture.Session.Sent.OfType<CastNanoSpellMessage>().Count(packet => packet.Caster == trapIdentity));
            });
            OnWorld(world, () =>
            {
                int expectedEffects = failureAfterCommit ? 0 : 1;
                Assert.AreEqual(expectedEffects, run.Fixture.Session.Sent.OfType<CastNanoSpellMessage>()
                    .Count(packet => packet.Caster == trapIdentity));
                Assert.AreEqual(expectedEffects, run.Fixture.Session.Sent.OfType<ActionMessage>()
                    .Count(packet => packet.Identity == trapIdentity));
                Assert.AreEqual(expectedEffects, run.Fixture.Player.Buffs.Count(buff => buff.Source == trapIdentity));
                Assert.AreEqual(!failureAfterCommit, run.Fixture.Player.HasDirtyActiveNanos,
                    "The live effect queues character persistence separately from the durable trap claim.");
                Assert.AreEqual(0, run.Fixture.Persistence.MutationCalls);
                FrozenTrap[] persisted = TrapPopulation(run.Dao);
                Guid? operation = persisted.Single().TriggerOperation;
                Assert.IsTrue(operation.HasValue && operation.Value != Guid.Empty);
                CollectionAssert.AreEqual(population.Select(entry => entry.Chest == target.Chest
                    ? entry with { Triggered = true, TriggerOperation = operation } : entry).ToArray(), persisted);
                if (failureAfterCommit)
                {
                    Assert.AreEqual(2, attempts);
                    run.Dao.BeforeCommit = null;
                    run.Dao.UnknownCommit = false;
                }

                Leave(run.Fixture, world, registry);
            });
            return true;
        });

        Assert.AreEqual(failureAfterCommit || privateGameData ? 2 : 1, run.Dao.Calls - calls);
        Assert.AreEqual(0, run.Dao.CharacterReads - reads);
        var store = run.Fixture.Store;
        var snapshot = new ReplaySnapshot(Format, Environment.ProcessId, failureAfterCommit, store.Generated!, store.Character!,
            store.Keys.ToArray(), store.Links, AuthoredMissionTestDao.CloneCharacterQuest(run.Dao.CharacterQuest)!,
            run.Dao.Flags.Values.ToArray(), run.Dao.Objectives.Values.ToArray(), run.Dao.Observations.ToArray(),
            run.Dao.Items.Values.OrderBy(item => item.InstanceId).ToArray(), world.Layout.GeneratorPayload,
            chest.Identity.Instance, target.Trap, contents, DisabledTrapWire(registry, trapIdentity, failureAfterCommit));
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot);
        Assert.IsTrue(bytes.Length is > 0 and <= MaximumBytes);
        using var output = new FileStream(SnapshotPath(failureAfterCommit, privateGameData), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Write(bytes);
        string measurePrefix = privateGameData ? "MISSION_PHASE5_GAMEDATA_CAPTURE"
            : failureAfterCommit ? "MISSION_DUNGEON_TRAP_FAILURE_BOUNDARY_CAPTURE" : "MISSION_DUNGEON_TRAP_PROCESS_CAPTURE";
        TestContext.WriteLine(measurePrefix + " " + JsonSerializer.Serialize(new
        {
            snapshot.HostPid, snapshot.Chest, snapshot.Trap, snapshot.FailureAfterCommit,
            Items = contents.Length, Chests = chests.Length, Traps = population.Length,
            Size = bytes.Length, Sha256 = Digest(bytes), TriggerDaoTransactions = run.Dao.Calls - calls,
            TriggerCharacterReads = run.Dao.CharacterReads - reads, run.Dao.Calls, run.Dao.CharacterReads, Samples = measure.Samples
        }));
    }

    [TestMethod]
    [TestCategory("MissionDungeonTrapProcessReplay")]
    public void RebuildSpentTrapAndUnchangedLootInSeparateTestHost() => RebuildSpentTrap(failureAfterCommit: false);

    [TestMethod]
    [TestCategory("MissionDungeonTrapProcessReplay")]
    public void RebuildDurableClaimWithoutReplayingUnpublishedEffect() => RebuildSpentTrap(failureAfterCommit: true);

    [TestMethod]
    [TestCategory("MissionPhase5GameDataReplay")]
    public void RebuildConfiguredUnlockAndSpentSmokeBomb() => RebuildSpentTrap(failureAfterCommit: false, privateGameData: true);

    void RebuildSpentTrap(bool failureAfterCommit, bool privateGameData = false)
    {
        string path = SnapshotPath(failureAfterCommit, privateGameData);
        Assert.IsTrue(new FileInfo(path).Length is > 0 and <= MaximumBytes);
        byte[] bytes = File.ReadAllBytes(path);
        ReplaySnapshot? snapshot = JsonSerializer.Deserialize<ReplaySnapshot>(bytes);
        Assert.IsNotNull(snapshot);
        Assert.AreEqual(Format, snapshot.Schema);
        Assert.AreEqual(failureAfterCommit, snapshot.FailureAfterCommit);
        Assert.AreNotEqual(snapshot.HostPid, Environment.ProcessId);
        Assert.AreEqual(Owner, snapshot.Assignment.CharacterId);
        Assert.IsTrue(QuestDungeonParameters.TryParse(snapshot.Generated.AcgBuildingGeneratorJson, out var accepted));
        Assert.IsNotNull(accepted.Content);
        Assert.AreEqual(341, accepted.LayoutPlan!.StyleId);
        Assert.AreEqual(2, accepted.LayoutPlan.FloorCount);
        Assert.IsTrue(snapshot.Generated.ExpiresAtUtcTicks > DateTime.UtcNow.Ticks);
        var dao = new AuthoredMissionTestDao
        {
            CharacterQuest = snapshot.Completion,
            Flags = snapshot.Flags.ToDictionary(row => new MissionKeyData(row.CharacterId, row.QuestId) + "|" + row.FlagKey),
            Objectives = snapshot.Objectives.ToDictionary(row => new MissionObjectiveKeyData(
                new MissionKeyData(row.CharacterId, row.QuestId), row.ObjectiveId)),
            Observations = new HashSet<string>(snapshot.Observations, StringComparer.Ordinal),
            Items = snapshot.Inventory.ToDictionary(item => item.InstanceId)
        };
        FrozenTrap[] initial = TrapPopulation(dao);
        FrozenTrap spent = initial.Single();
        Assert.AreEqual(snapshot.Chest, spent.Chest);
        Assert.AreEqual(snapshot.Trap, spent.Trap);
        Assert.IsTrue(spent.Triggered);
        Assert.IsTrue(spent.TriggerOperation.HasValue && spent.TriggerOperation.Value != Guid.Empty);
        string flags = FlagLedger(dao);
        Identity trapIdentity = TrapIdentity(snapshot.Trap);

        using var measure = new DungeonColdPathPerformanceTests.Measurement { Phase = "spent_trap_reconstruction" };
        string replacement = RequiredDirectory(privateGameData ? TestGameDataRoot : "AO_REBIRTH_DUNGEON_TEST_RESTART_ROOT");
        var generator = measure.Measure("generator_startup", () => MissionChestObjectiveIntegrationTests.CreateRetainedGenerator(replacement));
        var ids = new StubInstanceIdAllocator();
        var templates = MissionChestPlacementTests.Templates.Value;
        using var fixture = new Fixture(dao, new ItemBuilder(templates, ids, new StubLogger()), templates: templates,
            inventory: new MissionChestObjectiveIntegrationTests.ObjectiveInventory(dao), ids: ids, playerId: Owner,
            enableMissionPopulationPersistence: true, layouts: generator, performance: measure);
        if (!privateGameData)
        {
            fixture.OverrideChestPolicy = policy =>
            {
                MissionChestPolicy current = policy?.Clone() ?? throw new InvalidOperationException("The replacement layout requires a chest policy.");
                current.AttachedTrap = null;
                return current;
            };
        }
        fixture.Store.Generated = snapshot.Generated;
        fixture.Store.Character = snapshot.Assignment;
        fixture.Store.Keys.AddRange(snapshot.Keys);
        foreach (var link in snapshot.Links)
            fixture.Store.Links.Add(link.Key, link.Value);
        var result = measure.Measure("full_reconstruction", () => fixture.Service.ResolveLogin(accepted.DungeonPlayfield));
        var world = (QuestDungeonPlayfield)result.Playfield;
        Assert.AreEqual(accepted.Content, world.Layout.Content);
        CollectionAssert.AreEqual(snapshot.Layout, world.Layout.GeneratorPayload);
        DynelRegistry registry = world.GetRequiredService<DynelRegistry>();
        Chest chest = registry.Dynels().OfType<Chest>().Single(candidate => candidate.Identity.Instance == snapshot.Chest);
        CollectionAssert.AreEqual(snapshot.Contents, Contents(chest));
        if (privateGameData)
        {
            Assert.IsFalse(chest.IsLocked);
            Assert.AreEqual(TestLockDifficulty, chest.LockDifficulty);
        }
        CollectionAssert.AreEqual(snapshot.DisabledWire, DisabledTrapWire(registry, trapIdentity));
        CollectionAssert.AreEquivalent(initial.Select(entry => entry.Trap).ToArray(), registry.Dynels()
            .Where(entity => entity.Identity.Type == IdentityType.Trap).Select(entity => entity.Identity.Instance).ToArray());

        OnWorld(world, () =>
        {
            Attach(fixture, world, registry, chest);
            TrapItemFullUpdateMessage child = fixture.Session.Sent.OfType<TrapItemFullUpdateMessage>()
                .Single(packet => packet.Identity == trapIdentity);
            Assert.AreEqual(chest.Identity, child.Parent);
            Assert.AreEqual(0, child.TrapFlags & MissionChestTrapResource.Enabled);
            fixture.Session.Sent.Clear();
            Use(fixture, world, chest);
            Assert.AreEqual(snapshot.Contents.Length, fixture.Session.Sent.OfType<InventoryUpdateMessage>()
                .Single(packet => packet.BagIdentity == chest.Identity).Entries.Length);
        });
        OnWorld(world, () =>
        {
            Assert.IsFalse(fixture.Session.Sent.OfType<CastNanoSpellMessage>().Any(packet => packet.Caster == trapIdentity));
            Assert.IsFalse(fixture.Session.Sent.OfType<ActionMessage>().Any(packet => packet.Identity == trapIdentity));
            Assert.IsFalse(fixture.Player.Buffs.Any(buff => buff.Source == trapIdentity));
            Leave(fixture, world, registry);
        });
        Assert.AreEqual(flags, FlagLedger(dao));
        Assert.AreEqual(JsonSerializer.Serialize(snapshot.Inventory), JsonSerializer.Serialize(dao.Items.Values.OrderBy(item => item.InstanceId)));
        Assert.AreEqual(0, fixture.Store.AcceptCalls);
        Assert.AreEqual(0, fixture.Persistence.MutationCalls);

        var newAdmission = new QuestDungeonParameters
        {
            Seed = accepted.Seed, Quality = accepted.Quality, DungeonPlayfield = accepted.DungeonPlayfield,
            EntranceInstance = accepted.EntranceInstance
        };
        Assert.IsTrue(generator.ConfigureNewDungeon(newAdmission, accepted.IsTeam));
        if (privateGameData)
            Assert.AreEqual(accepted.Content, newAdmission.Content);
        else
            Assert.AreNotEqual(accepted.Content, newAdmission.Content, "The active replacement revision must differ.");
        string measurePrefix = privateGameData ? "MISSION_PHASE5_GAMEDATA_REPLAY"
            : failureAfterCommit ? "MISSION_DUNGEON_TRAP_FAILURE_BOUNDARY_REPLAY" : "MISSION_DUNGEON_TRAP_PROCESS_REPLAY";
        TestContext.WriteLine(measurePrefix + " " + JsonSerializer.Serialize(new
        {
            snapshot.HostPid, ReplayPid = Environment.ProcessId, snapshot.Chest, snapshot.Trap, snapshot.FailureAfterCommit,
            Items = snapshot.Contents.Length, Sha256 = Digest(bytes), dao.Calls, dao.CharacterReads, Samples = measure.Samples
        }));
    }

    static FrozenTrap[] TrapPopulation(AuthoredMissionTestDao dao) =>
        dao.Flags.Values.Where(row => row.FlagKey.Contains(":chest:", StringComparison.Ordinal))
            .Select(row => JsonSerializer.Deserialize<MissionChestSnapshot>(row.Value)!)
            .Where(row => row.Trap != null)
            .Select(row => new FrozenTrap(row.ContainerInstance, row.Trap!.Instance, row.Trap.Triggered, row.Trap.TriggerOperation))
            .OrderBy(row => row.Chest).ToArray();

    static string FlagLedger(AuthoredMissionTestDao dao) => JsonSerializer.Serialize(dao.Flags.OrderBy(row => row.Key, StringComparer.Ordinal));

    static LootEntry[] Contents(Chest chest) => chest.Loot.Content.OrderBy(row => row.Key)
        .Select(row => new LootEntry(row.Key, row.Value.InstanceId, row.Value.LowId, row.Value.HighId, row.Value.Quality, row.Value.StackCount))
        .ToArray();

    static byte[] DisabledTrapWire(DynelRegistry registry, Identity trap, bool liveStateUnconfirmed = false)
    {
        Assert.IsTrue(registry.TryGet(trap, out Dynel? entity));
        var message = (TrapItemFullUpdateMessage)entity.BuildSpawnMessage();
        Assert.AreEqual(liveStateUnconfirmed ? MissionChestTrapResource.Enabled : 0,
            message.TrapFlags & MissionChestTrapResource.Enabled);
        // Reconstruction must preserve the packet with only the enabled bit cleared.
        message.TrapFlags = (byte)(message.TrapFlags & ~MissionChestTrapResource.Enabled);
        return MissionChestProtocolTests.Serialize(message);
    }

    static void Attach(Fixture fixture, QuestDungeonPlayfield world, DynelRegistry registry, Chest chest)
    {
        Player actor = fixture.Player;
        actor.Session = fixture.Session;
        fixture.Session.BindPlayer(actor);
        actor.Position = chest.Position;
        actor.Playfield = world;
        Assert.IsTrue(registry.TryRegister(actor));
        PlayfieldLocality locality = world.GetRequiredService<PlayfieldLocality>();
        locality.RegisterDynel(actor);
        locality.ActivatePlayerVisibility(actor);
    }

    static void Leave(Fixture fixture, QuestDungeonPlayfield world, DynelRegistry registry)
    {
        world.GetRequiredService<PlayfieldLocality>().UnregisterDynel(fixture.Player);
        Assert.IsTrue(registry.UnregisterExact(fixture.Player));
    }

    static void UnlockConfiguredChest(ObjectiveRun run, Chest chest)
    {
        var fixture = run.Fixture;
        var handler = new GenericCmdMessageHandler(run.World.GetRequiredService<IInventoryRepository>(),
            fixture.Items, fixture.Manager.AuthoredQuests);
        var request = MissionChestLockIntegrationTests.PickRequest(fixture.Player, chest, TestLockDifficulty - 1);
        fixture.Session.Sent.Clear();
        handler.Handle(request, fixture.Session);
        MissionChestLockIntegrationTests.AssertRetailActions(fixture.Session, request, 0x65, expectsContents: false);
        Assert.IsTrue(chest.IsLocked);

        fixture.Player.Stats.Set(CharacterStat.BreakingEntry, TestLockDifficulty);
        fixture.Session.Sent.Clear();
        handler.Handle(request, fixture.Session);
        MissionChestLockIntegrationTests.AssertRetailActions(fixture.Session, request, 0x73, expectsContents: true);
        Assert.IsFalse(chest.IsLocked);
        Assert.IsTrue(chest.IsOpen);
        Use(fixture, run.World, chest);
        Assert.IsFalse(chest.IsOpen, "The trap activates on ordinary opening after the lockpick-granted contents window closes.");
    }

    static void Use(Fixture fixture, QuestDungeonPlayfield world, Chest chest)
    {
        var handler = new GenericCmdMessageHandler(world.GetRequiredService<IInventoryRepository>(), fixture.Items, fixture.Manager.AuthoredQuests);
        Identity actor = fixture.Player.Identity;
        handler.Handle(new GenericCmdMessage
        {
            Identity = actor, User = actor, Unknown = 1, Count = 43, Temp4 = 1,
            Action = GenericCmdAction.Use, Target = [chest.Identity]
        }, fixture.Session);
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

    static Identity TrapIdentity(int instance) => new() { Type = IdentityType.Trap, Instance = instance };

    static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    static string SnapshotPath(bool failureAfterCommit, bool privateGameData) => Path.Combine(
        RequiredDirectory("AO_REBIRTH_DUNGEON_TRAP_REPLAY_SNAPSHOT_ROOT"),
        privateGameData ? "replay-phase5-gamedata.json"
            : failureAfterCommit ? "replay-chest-trap-unpublished.json" : "replay-chest-trap.json");

    static string RequiredDirectory(string setting)
    {
        string? path = Environment.GetEnvironmentVariable(setting);
        Assert.IsFalse(string.IsNullOrWhiteSpace(path), "Set " + setting + " to an owned, existing test directory.");
        Assert.IsTrue(Directory.Exists(path));
        return path!;
    }

    readonly record struct FrozenTrap(int Chest, int Trap, bool Triggered, Guid? TriggerOperation);

    public sealed record LootEntry(int Slot, int Instance, int Low, int High, int Quality, int Count);

    public sealed record ReplaySnapshot(int Schema, int HostPid, bool FailureAfterCommit, GeneratedQuestRow Generated, CharacterQuestRow Assignment,
        QuestDungeonKeyItemRow[] Keys, Dictionary<int, string> Links, CharacterQuestCompletionSnapshotData Completion,
        MissionFlagData[] Flags, MissionObjectiveProgressData[] Objectives, string[] Observations, MissionItemInstanceData[] Inventory,
        byte[] Layout, int Chest, int Trap, LootEntry[] Contents, byte[] DisabledWire);
}
