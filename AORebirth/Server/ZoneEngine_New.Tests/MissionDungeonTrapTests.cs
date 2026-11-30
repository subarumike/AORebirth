namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

using AORebirth.Interfaces.Persistence.Missions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Serialization;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Quests.Dungeons;

using Session = QuestDungeonDestinationTests.Session;

[TestClass]
[DoNotParallelize]
public sealed class MissionDungeonTrapTests
{
    const string PrivateFixtureRoot = "AO_REBIRTH_MISSION_TRAP_FIXTURE_ROOT";

    [TestMethod]
    public void AnExplicitSnapshotMustCarryItsVersionBindingAndTriggerState()
    {
        var snapshot = new MissionChestTrapSnapshot(1, 7001, CapturedLowResource());
        Assert.IsTrue(snapshot.IsValid);
        string json = JsonSerializer.Serialize(snapshot);
        Assert.AreEqual(json, JsonSerializer.Serialize(JsonSerializer.Deserialize<MissionChestTrapSnapshot>(json)));
        Assert.IsFalse((snapshot with { Version = 0 }).IsValid);
        Assert.IsTrue((snapshot with { Triggered = true }).IsValid);
        Assert.IsFalse((snapshot with { TriggerOperation = Guid.Empty }).IsValid);

        var armed = snapshot with { Version = MissionChestTrapSnapshot.CurrentVersion, TriggerOperation = Guid.Empty };
        var spent = armed with { Triggered = true, TriggerOperation = Guid.NewGuid() };
        Assert.IsTrue(armed.IsValid);
        Assert.IsTrue(spent.IsValid);
        Assert.AreEqual(spent.TriggerOperation, JsonSerializer.Deserialize<MissionChestTrapSnapshot>(JsonSerializer.Serialize(spent))!.TriggerOperation);
        Assert.IsTrue(JsonSerializer.Serialize(spent).Length <= JsonSerializer.Serialize(armed).Length);
        Assert.IsFalse((armed with { TriggerOperation = null }).IsValid);
        Assert.IsFalse((armed with { TriggerOperation = spent.TriggerOperation }).IsValid);
        Assert.IsFalse((spent with { TriggerOperation = Guid.Empty }).IsValid);
        Assert.IsFalse((snapshot with { Resource = snapshot.Resource with { Identity78Instance = 0 } }).IsValid);
        Assert.ThrowsExactly<JsonException>(() =>
            JsonSerializer.Deserialize<MissionChestTrapSnapshot>(json.Replace(",\"t\":false", "", StringComparison.Ordinal)));
        Assert.IsNull(new MissionDungeonTrapModule().Freeze(null, () => throw new AssertFailedException("Unexpected allocation."),
            new StubItemBuilder()));
    }

    [TestMethod]
    [TestCategory("MissionTrapPrivateEvidence")]
    public void All48RetainedTrapItemsAnd13TriggerActionsRoundTripExactly()
    {
        using JsonDocument selected = Fixture("decoder/trap-packets.decoded.json");
        int attached = 0;
        int chestParents = 0;
        foreach (JsonElement record in selected.RootElement.GetProperty("Records").EnumerateArray())
        {
            JsonElement fields = record.GetProperty("Packet");
            if (fields.GetProperty("PacketKey").GetInt32() != (int)N3MessageType.TrapItemFullUpdate)
                continue;

            byte[] bytes = ReadPacket(record, "RawHex", "PacketSha256");
            var trap = (TrapItemFullUpdateMessage)RoundTrip(bytes);
            Assert.AreEqual(IdentityType.Trap, trap.Identity.Type);
            JsonElement expectedParent = fields.GetProperty("Parent");
            Assert.AreEqual(expectedParent.GetProperty("Type").GetInt32(), (int)trap.Parent.Type);
            Assert.AreEqual(expectedParent.GetProperty("Instance").GetInt32(), trap.Parent.Instance);
            Assert.IsTrue(trap.Parent.Type is IdentityType.Container or IdentityType.Door);
            if (trap.Parent.Type == IdentityType.Container)
                chestParents++;
            attached++;
        }
        Assert.AreEqual(48, attached);
        Assert.AreEqual(45, chestParents);

        using JsonDocument historical = Fixture("historical-trap-fixtures.json");
        int triggers = 0;
        foreach (JsonElement record in historical.RootElement.GetProperty("Packets").EnumerateArray())
        {
            byte[] bytes = Convert.FromHexString(record.GetProperty("raw_hex").GetString()!);
            if (BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)) != (int)N3MessageType.Action)
                continue;

            var captured = (ActionMessage)RoundTrip(bytes);
            Assert.AreEqual(IdentityType.Trap, captured.Identity.Type);
            Assert.AreEqual(IdentityType.CanbeAffected, captured.Target.Type);
            ActionMessage outbound = ActionMessage.TrapTriggered(captured.Identity, captured.Target);
            Assert.AreEqual(captured.Unknown, outbound.Unknown);
            Assert.AreEqual(captured.ActionCode, outbound.ActionCode);
            Assert.AreEqual(captured.ActionIdentity, outbound.ActionIdentity);
            triggers++;
        }
        Assert.AreEqual(13, triggers);
    }

    [TestMethod]
    [TestCategory("MissionTrapPrivateEvidence")]
    public void RecoveredEndpointPairsResolveInCanonicalGameDataWithoutInventingSelection()
    {
        var items = new ItemBuilder(MissionChestPlacementTests.Templates.Value, new StubLogger());
        var module = new MissionDungeonTrapModule();
        MissionChestTrapResource low = CapturedLowResource();
        MissionChestTrapResource high = low with
        {
            EffectSourceTemplateId = 152937, EffectNanoId = 83955,
            EffectDurationCentiseconds = 1600, EffectAmsModifier = -118
        };
        Assert.IsNotNull(module.Freeze(low, () => 7001, items));
        Assert.IsNotNull(module.Freeze(high, () => 7002, items));
        Assert.ThrowsExactly<InvalidDataException>(() => module.Freeze(high with { EffectSourceTemplateId = low.TemplateId }, () => 7002, items));
        Assert.ThrowsExactly<InvalidDataException>(() => module.Freeze(low with { EffectAmsModifier = -1 }, () => 7001, items));
    }

    [TestMethod]
    [TestCategory("MissionTrapPrivateEvidence")]
    public void AttachedTrapClaimsAfterUseAckAndOnlyPublishesOneCommittedEffect()
    {
        using var run = new MissionChestObjectiveIntegrationTests.ObjectiveRun(2);
        var fixture = run.Fixture;
        QuestDungeonPlayfield world = run.World;
        Player actor = fixture.Player;
        Player observer = TestWorld.CreatePlayer(actor.Identity.Instance + 1);
        var observerSession = new Session();
        DynelRegistry registry = world.GetRequiredService<DynelRegistry>();
        PlayfieldLocality locality = world.GetRequiredService<PlayfieldLocality>();
        IItemBuilder items = world.GetRequiredService<IItemBuilder>();
        var module = new MissionDungeonTrapModule();
        var trap = module.Freeze(CapturedLowResource(), () => 7001, items)!;
        var trapId = new Identity { Type = IdentityType.Trap, Instance = trap.Instance };
        var handler = new GenericCmdMessageHandler(world.GetRequiredService<IInventoryRepository>(), items, fixture.Manager.AuthoredQuests);
        Chest parent = registry.Dynels().OfType<Chest>().First();
        int claims = 0;

        OnWorld(world, () =>
        {
            actor.Position = parent.Position;
            if (!registry.TryGet(actor.Identity, out _))
                Assert.IsTrue(registry.TryRegister(actor));
            locality.RegisterDynel(actor);
            parent.MissionOpened = module.Register(world, parent, trap, () =>
                ++claims == 1 ? MissionContainerTransition.Uncertain : MissionContainerTransition.Applied);
            locality.ActivatePlayerVisibility(actor);
            MessageBody[] spawn = fixture.Session.Sent.ToArray();
            int parentIndex = Array.FindIndex(spawn, body => body is ChestItemFullUpdateMessage p && p.Identity == parent.Identity);
            int trapIndex = Array.FindIndex(spawn, body => body is TrapItemFullUpdateMessage t && t.Identity == trapId);
            Assert.IsTrue(parentIndex >= 0 && trapIndex > parentIndex);
            var chestSpawn = (ChestItemFullUpdateMessage)spawn[parentIndex];
            Assert.IsEmpty(chestSpawn.UnknownArray);
            Assert.AreEqual(parent.Identity, ((TrapItemFullUpdateMessage)spawn[trapIndex]).Parent);
            Assert.IsTrue(registry.TryGet(trapId, out Dynel? trapDynel));
            Assert.AreEqual(0D, trapDynel.GetCollisionRadius());
            Attach(world, observer, observerSession, parent);
            Assert.IsTrue(observerSession.Sent.OfType<TrapItemFullUpdateMessage>().Any(message => message.Identity == trapId));

            fixture.Session.Sent.Clear();
            Use(actor, fixture.Session);
            Assert.AreEqual(0, claims, "The outbound Use acknowledgement precedes the durable trap claim.");
        });

        OnWorld(world, () =>
        {
            Assert.AreEqual(1, claims);
            Assert.IsFalse(actor.Buffs.Any(buff => buff.Id == trap.Resource.EffectNanoId));
            Assert.IsTrue(registry.TryGet(trapId, out Dynel? trapDynel));
            Assert.AreEqual(MissionChestTrapResource.Enabled,
                (byte)(((TrapItemFullUpdateMessage)trapDynel.BuildSpawnMessage()).TrapFlags & MissionChestTrapResource.Enabled));
            Use(actor, fixture.Session); // Close: never a trap activation.
            fixture.Session.Sent.Clear();
            observerSession.Sent.Clear();
            Use(actor, fixture.Session); // Reopen and retry the uncertain claim.
            Assert.AreEqual(1, claims);
        });

        OnWorld(world, () =>
        {
            Assert.AreEqual(2, claims);
            Buff buff = actor.Buffs.Single(entry => entry.Id == trap.Resource.EffectNanoId);
            Assert.AreEqual(trapId, buff.Source);
            MessageBody[] sent = fixture.Session.Sent.ToArray();
            int contents = Array.FindIndex(sent, body => body is InventoryUpdateMessage);
            int ack = Array.FindIndex(sent, body => body is GenericCmdMessage command && command.Action == GenericCmdAction.Use);
            int cast = Array.FindIndex(sent, body => body is CastNanoSpellMessage nano && nano.Caster == trapId);
            int action = Array.FindIndex(sent, body => body is ActionMessage trigger && trigger.Identity == trapId && trigger.ActionIdentity == 109);
            int finished = Array.FindIndex(sent, body => body is CharacterActionMessage finish && finish.Action == CharacterActionType.FinishNanoCasting);
            int duration = Array.FindIndex(sent, body => body is CharacterActionMessage apply && apply.Action == CharacterActionType.SetNanoDuration
                && apply.Parameter1 == trapId.Instance);
            Assert.IsTrue(contents >= 0 && contents < ack && ack < cast && cast < action && action < finished && finished < duration);
            Assert.AreEqual(actor.Identity, ((ActionMessage)sent[action]).Target);
            ActionMessage seen = observerSession.Sent.OfType<ActionMessage>()
                .Single(message => message.Identity == trapId && message.ActionIdentity == 109);
            Assert.AreEqual(actor.Identity, seen.Target);
            Assert.IsFalse(observer.Buffs.Any(entry => entry.Source == trapId));

            Use(actor, fixture.Session);
            observerSession.Sent.Clear();
            Use(observer, observerSession);
            Assert.IsTrue(observerSession.Sent.OfType<InventoryUpdateMessage>().Any(message => message.BagIdentity == parent.Identity));
        });

        OnWorld(world, () =>
        {
            Assert.AreEqual(2, claims);
            Assert.IsFalse(observerSession.Sent.OfType<ActionMessage>().Any(message => message.Identity == trapId));
            Assert.IsFalse(observerSession.Sent.OfType<CastNanoSpellMessage>().Any(message => message.Caster == trapId));
            Assert.IsFalse(observer.Buffs.Any(entry => entry.Source == trapId));
        });

        void Use(Player user, Session session) => handler.Handle(new GenericCmdMessage
        {
            Identity = user.Identity, Action = GenericCmdAction.Use, Target = [parent.Identity]
        }, session);
    }

    [TestMethod]
    [TestCategory("MissionTrapPrivateEvidence")]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void GeneratedChestPreservesItsSpentTrapAndContentsAcrossWorldReconstruction(bool loseAcknowledgement,
        bool loseReadAcknowledgement)
    {
        using var run = new MissionChestObjectiveIntegrationTests.ObjectiveRun(2, overrideChestPolicy: input =>
        {
            MissionChestPolicy policy = input?.Clone() ?? throw new InvalidDataException("The generated layout requires a chest policy.");
            policy.AttachedTrap = new MissionChestTrapPolicy(MissionChestTrapPolicy.CurrentVersion, 0, CapturedLowResource());
            return policy;
        });
        var fixture = run.Fixture;
        QuestDungeonPlayfield world = run.World;
        DynelRegistry registry = world.GetRequiredService<DynelRegistry>();
        Chest chest = registry.Dynels().OfType<Chest>().First();
        int[] contents = chest.Loot.Content.Values.Select(item => item.InstanceId).Order().ToArray();
        MissionChestTrapSnapshot initial = SavedTrap(run, chest);
        var identity = new Identity { Type = IdentityType.Trap, Instance = initial.Instance };
        Assert.AreEqual(1, registry.Dynels().Count(entity => entity.Identity.Type == IdentityType.Trap));
        Assert.IsFalse(initial.Triggered);
        Assert.AreEqual((Guid?)Guid.Empty, initial.TriggerOperation);
        Player actor = fixture.Player;
        int transactions = run.Dao.Calls;
        int attempts = 0;

        OnWorld(world, () =>
        {
            Attach(world, actor, fixture.Session, chest);
            if (loseAcknowledgement)
                run.Dao.BeforeCommit = _ => run.Dao.UnknownCommit = ++attempts == 1 || loseReadAcknowledgement;
            Assert.IsTrue(chest.TryUse(actor));
        });
        OnWorld(world, () =>
        {
            run.Dao.BeforeCommit = null;
            run.Dao.UnknownCommit = false;
            MissionChestTrapSnapshot saved = SavedTrap(run, chest);
            Assert.IsTrue(saved.IsValid);
            Assert.IsTrue(saved.Triggered);
            Assert.AreNotEqual((Guid?)Guid.Empty, saved.TriggerOperation);
            Assert.AreEqual(JsonSerializer.Serialize(initial),
                JsonSerializer.Serialize(saved with { Triggered = false, TriggerOperation = Guid.Empty }));
            Assert.AreEqual(loseAcknowledgement ? 2 : 1, run.Dao.Calls - transactions);
            Assert.AreEqual(1, fixture.Session.Sent.OfType<CastNanoSpellMessage>().Count(nano => nano.Caster == identity));
            Assert.AreEqual(1, fixture.Session.Sent.OfType<ActionMessage>().Count(action => action.Identity == identity && action.ActionIdentity == 109));
            world.GetRequiredService<PlayfieldLocality>().UnregisterDynel(actor);
            Assert.IsTrue(registry.UnregisterExact(actor));
        });

        int localPlayfield = fixture.Parameters().DungeonPlayfield;
        Assert.IsTrue(fixture.Manager.TryReleaseQuestDungeon(localPlayfield, world.QuestId));
        fixture.RestartService();
        var reconstructed = (QuestDungeonPlayfield)fixture.Service.ResolveLogin(localPlayfield).Playfield;
        Assert.AreNotSame(world, reconstructed);
        DynelRegistry restoredRegistry = reconstructed.GetRequiredService<DynelRegistry>();
        Assert.IsTrue(restoredRegistry.TryGet(chest.Identity, out Dynel? restored));
        var restoredChest = (Chest)restored;
        Assert.AreEqual(chest.Position, restoredChest.Position);
        CollectionAssert.AreEqual(contents, restoredChest.Loot.Content.Values.Select(item => item.InstanceId).Order().ToArray());

        OnWorld(reconstructed, () =>
        {
            var reconnect = new Session();
            Attach(reconstructed, actor, reconnect, restoredChest);
            TrapItemFullUpdateMessage spent = reconnect.Sent.OfType<TrapItemFullUpdateMessage>().Single(update => update.Identity == identity);
            Assert.AreEqual(restoredChest.Identity, spent.Parent);
            Assert.AreEqual(0, spent.TrapFlags & MissionChestTrapResource.Enabled);
            Assert.IsTrue(restoredChest.TryUse(actor));
            Assert.AreEqual(contents.Length, reconnect.Sent.OfType<InventoryUpdateMessage>()
                .Single(update => update.BagIdentity == restoredChest.Identity).Entries.Length);
            Assert.IsFalse(reconnect.Sent.OfType<CastNanoSpellMessage>().Any(nano => nano.Caster == identity));
            reconstructed.GetRequiredService<PlayfieldLocality>().UnregisterDynel(actor);
            Assert.IsTrue(restoredRegistry.UnregisterExact(actor));
        });
    }

    [TestMethod]
    [TestCategory("MissionTrapPrivateEvidence")]
    [DataRow(false)]
    [DataRow(true)]
    public void TrapReadbackDistinguishesRollbackFromAnotherWinningOperation(bool competingCommit)
    {
        using var run = new MissionChestObjectiveIntegrationTests.ObjectiveRun(2, overrideChestPolicy: input =>
        {
            MissionChestPolicy policy = input?.Clone() ?? throw new InvalidDataException("The generated layout requires a chest policy.");
            policy.AttachedTrap = new MissionChestTrapPolicy(MissionChestTrapPolicy.CurrentVersion, 0, CapturedLowResource());
            return policy;
        });
        CharacterQuestCompletionSnapshotData quest = run.Dao.CharacterQuest!;
        var binding = new MissionContainerBinding(quest.OwnerId, quest.QuestId, quest.AssignedAtUtcTicks,
            quest.AcgBuildingGeneratorJson, run.Fixture.Parameters().DungeonPlayfield);
        var key = new MissionKeyData(quest.OwnerId, quest.QuestId);
        string flag = MissionChestPopulationFlags.Chest(quest.AssignedAtUtcTicks, 0);
        MissionFlagData original = run.Dao.GetFlag(key, flag);
        var expected = JsonSerializer.Deserialize<MissionChestSnapshot>(original.Value)!;
        var interactions = new MissionContainerInteractionModule(run.Dao, new StubLogger());

        run.Dao.BeforeCommit = _ =>
        {
            run.Dao.BeforeCommit = null;
            if (competingCommit)
                Assert.AreEqual(MissionContainerTransition.Applied, interactions.TryTriggerTrap(binding, 0, expected));
            throw new MissionCommitOutcomeUnknownException(new IOException("Test failure before durable commit."));
        };

        Assert.AreEqual(competingCommit ? MissionContainerTransition.AlreadyApplied : MissionContainerTransition.Rejected,
            interactions.TryTriggerTrap(binding, 0, expected));
        MissionFlagData stored = run.Dao.GetFlag(key, flag);
        Assert.AreEqual(original.Version + (competingCommit ? 1 : 0), stored.Version);
        if (!competingCommit)
            Assert.AreEqual(original.Value, stored.Value);
        Assert.AreEqual(competingCommit ? MissionContainerTransition.AlreadyApplied : MissionContainerTransition.Applied,
            interactions.TryTriggerTrap(binding, 0, expected));
        Assert.AreEqual(original.Version + 1, run.Dao.GetFlag(key, flag).Version);
    }

    static MissionChestTrapSnapshot SavedTrap(MissionChestObjectiveIntegrationTests.ObjectiveRun run, Chest chest)
        => run.Dao.Flags.Values.Where(row => row.FlagKey.Contains(":chest:", StringComparison.Ordinal))
            .Select(row => JsonSerializer.Deserialize<MissionChestSnapshot>(row.Value)!)
            .Single(snapshot => snapshot.ContainerInstance == chest.Identity.Instance).Trap
            ?? throw new InvalidDataException("The saved chest is missing its attached trap.");

    static void Attach(QuestDungeonPlayfield world, Player actor, Session session, Chest parent)
    {
        actor.Session = session;
        session.BindPlayer(actor);
        actor.Playfield = world;
        actor.Position = parent.Position;
        Assert.IsTrue(world.GetRequiredService<DynelRegistry>().TryRegister(actor));
        PlayfieldLocality locality = world.GetRequiredService<PlayfieldLocality>();
        locality.RegisterDynel(actor);
        locality.ActivatePlayerVisibility(actor);
    }

    internal static MissionChestTrapResource CapturedLowResource() => new(
        TemplateId: 152936, EffectSourceTemplateId: 152936, EffectNanoId: 83957, EffectDurationCentiseconds: 1400,
        EffectAmsModifier: -88, PassOn: 0, NeutralType: 1000015, NeutralInstance: 0, HeaderStatBytes: 111,
        Stats: [new((int)CharacterStat.StaticInstance, 152936), new((int)CharacterStat.ACGItemTemplateID, 152936),
            new((int)CharacterStat.ACGItemTemplateID2, 152937)],
        // This fixture explicitly supplies a synthetic binding. No original instance is transplanted to a new run.
        Raw74: 23, Identity78Type: 54002, Identity78Instance: 117, Identity80Type: 0, Identity80Instance: 0,
        TrapFlags: MissionChestTrapResource.Enabled);

    static void OnWorld(QuestDungeonPlayfield world, Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.IsTrue(world.Dispatch(() =>
        {
            try { action(); completion.SetResult(); }
            catch (Exception exception) { completion.SetException(exception); }
        }));
        completion.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
    }

    static JsonDocument Fixture(string path)
    {
        string? root = Environment.GetEnvironmentVariable(PrivateFixtureRoot);
        if (string.IsNullOrWhiteSpace(root))
            Assert.Inconclusive("Set " + PrivateFixtureRoot + " to the retained private mission-trap evidence.");
        using FileStream stream = File.OpenRead(Path.Combine(root!, path));
        return JsonDocument.Parse(stream);
    }

    static byte[] ReadPacket(JsonElement record, string bytesProperty, string hashProperty)
    {
        byte[] bytes = Convert.FromHexString(record.GetProperty(bytesProperty).GetString()!);
        Assert.AreEqual(record.GetProperty(hashProperty).GetString(), Convert.ToHexStringLower(SHA256.HashData(bytes)));
        return bytes;
    }

    static MessageBody RoundTrip(byte[] bytes)
    {
        using var input = new MemoryStream(bytes, writable: false);
        var serializer = new MessageSerializer();
        Message message = serializer.Deserialize(input);
        Assert.AreEqual(input.Length, input.Position);
        using var output = new MemoryStream();
        serializer.Serialize(output, message);
        CollectionAssert.AreEqual(bytes, output.ToArray());
        return message.Body;
    }
}
