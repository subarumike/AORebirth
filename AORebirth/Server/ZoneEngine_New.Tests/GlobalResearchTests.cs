namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using AORebirth.Core.GameData;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Serialization;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ArrivalWorld = ZoneEngine_New.Tests.HealthArrivalSynchronizationTests.ArrivalWorld;

[TestClass]
public sealed class GlobalResearchTests
{
    [TestMethod]
    public void CanonicalBranchesIncludeAllSharedBasesAndIntermediateRanks()
    {
        var catalog = ResearchCatalog.Default;
        using var file = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(GameDataPaths.ResolveRuntimeRoot(), GameDataPaths.ResearchFileName)));
        var ids = file.RootElement.GetProperty("GlobalResearch").EnumerateArray()
            .SelectMany(line => line.GetProperty("Tiers").EnumerateArray())
            .Select(tier => tier.GetProperty("Id").GetInt32()).ToArray();
        Assert.AreEqual(17, catalog.GlobalBranchCount);
        Assert.AreEqual(59, ids.Length);
        Assert.AreEqual(54, catalog.CompletedGlobalIds.Count);
        CollectionAssert.AreEqual(ids.Distinct().Order().ToArray(), catalog.CompletedGlobalIds.ToArray());
        Assert.AreEqual(990, catalog.Count);
        foreach (int id in ids)
        {
            Assert.IsTrue(catalog.IsGlobalComplete(id));
            Assert.AreNotEqual(0, PerkCatalog.Default.GetFlags(id) & 0x80);
            Assert.IsFalse(catalog.TryGet(id, out _));
        }
    }

    [TestMethod]
    public void DisablingCompletionClearsEveryClientKeyAndRetainsDefinitions()
    {
        var directory = Directory.CreateTempSubdirectory();
        string path = Path.Combine(directory.FullName, GameDataPaths.ResearchFileName);
        try
        {
            var file = JsonNode.Parse(File.ReadAllBytes(Path.Combine(GameDataPaths.ResolveRuntimeRoot(),
                GameDataPaths.ResearchFileName)))!;
            var goals = file["GlobalResearch"]!.AsArray().SelectMany(line => line!["Tiers"]!.AsArray())
                .DistinctBy(t => t!["Id"]!.GetValue<int>())
                .ToDictionary(t => t!["Id"]!.GetValue<int>(), t => t!["Goal"]!.GetValue<int>());
            file["CompleteAllGlobalResearch"] = false;
            File.WriteAllText(path, file.ToJsonString());
            var slot = ResearchCatalog.Register(new GameDataContentProvider(directory.FullName));
            var off = slot.Current.Value;
            Assert.AreEqual(0, off.CompletedGlobalIds.Count);
            Assert.AreEqual(990, off.Count);
            var entries = Player.BuildGlobalResearchUpdate(off).Entries;
            CollectionAssert.AreEqual(goals.Keys.Order().ToArray(), entries.Select(e => e.ResearchId).ToArray());
            foreach (var entry in entries)
            {
                int goal = goals[entry.ResearchId];
                Assert.AreEqual(goal, entry.Unknown1);
                Assert.AreEqual(goal, entry.Unknown2);
                Assert.AreEqual(goal, entry.Unknown3);
                Assert.IsFalse(off.HasPerk(entry.ResearchId, trained: true));
            }
            Assert.IsTrue(off.HasPerk(2020, trained: true));
            Assert.IsFalse(off.HasPerk(2020, trained: false));
            file.AsObject().Remove("CompleteAllGlobalResearch");
            File.WriteAllText(path, file.ToJsonString());
            slot.Reload();
            Assert.AreEqual(54, slot.Current.Value.CompletedGlobalIds.Count);
            Assert.IsTrue(Player.BuildGlobalResearchUpdate(slot.Current.Value).Entries
                .All(e => e.Unknown1 == 0 && e.Unknown2 == 0 && e.Unknown3 == 0));
        }
        finally
        {
            File.Delete(path);
            directory.Delete();
        }
    }

    [TestMethod]
    public void StaleGlobalRowsCannotEnterThePersonalMap()
    {
        var player = TestWorld.CreatePlayer(1);
        player.TrainedPerks.Restore([2020, 3000]);
        player.Research.Set(2021, 123);
        player.Research.Set(3010, 123);
        CollectionAssert.AreEqual(new[] { 2020, 2021 }, player.BuildPerkMap().Select(e => e.PerkId).ToArray());
        Assert.IsTrue(player.TrainedPerks.Contains(3000));
        Assert.IsTrue(player.Research.TryGetRemaining(3010, out _));
    }

    [TestMethod]
    public void ConflictingSharedRankDoesNotReplaceValidatedResearch()
    {
        var directory = Directory.CreateTempSubdirectory();
        string path = Path.Combine(directory.FullName, GameDataPaths.ResearchFileName);
        try
        {
            const string valid = """{"GlobalResearch":[{"Name":"A","Tiers":[{"Tier":1,"Id":5,"ItemId":8,"Goal":9}]},{"Name":"B","Tiers":[{"Tier":1,"Id":5,"ItemId":8,"Goal":9}]}]}""";
            File.WriteAllText(path, valid);
            var slot = ResearchCatalog.Register(new GameDataContentProvider(directory.FullName));
            var original = slot.Current;
            Assert.AreEqual(1, original.Value.CompletedGlobalIds.Count);
            File.WriteAllText(path, valid.Replace("9}]}]}", "8}]}]}"));
            Assert.ThrowsExactly<InvalidDataException>(() => slot.Reload());
            Assert.AreSame(original, slot.Current);
        }
        finally
        {
            File.Delete(path);
            directory.Delete();
        }
    }

    [TestMethod]
    public void RetailUpdateRoundTripsAllThreeCompleteSideMapsAndTerminator()
    {
        var codec = new MessageSerializer();
        using var buffer = new MemoryStream();
        codec.Serialize(buffer, new Message
        {
            Header = new Header { PacketType = PacketType.N3Message, Sender = 1, Receiver = 42 },
            Body = Player.BuildGlobalResearchUpdate()
        });
        byte[] wire = buffer.ToArray();
        Assert.AreEqual(898, wire.Length);
        Assert.AreEqual((int)N3MessageType.ResearchUpdate, Word(16));
        Assert.AreEqual(0, Word(20));
        Assert.AreEqual(0, Word(24));
        Assert.AreEqual((byte)1, wire[28]);
        Assert.AreEqual((byte)1, wire[29]);
        int offset = 30;
        foreach (int id in ResearchCatalog.Default.CompletedGlobalIds)
        {
            Assert.AreEqual(id, Word(offset));
            for (int side = 0; side < 3; side++)
                Assert.AreEqual(0, Word(offset + 4 + side * 4));
            offset += 16;
        }
        Assert.AreEqual(0, Word(offset));
        buffer.Position = 0;
        var update = (ResearchUpdateMessage)codec.Deserialize(buffer).Body;
        Assert.AreEqual(buffer.Length, buffer.Position);
        CollectionAssert.AreEqual(ResearchCatalog.Default.CompletedGlobalIds.ToArray(), update.Entries.Select(e => e.ResearchId).ToArray());

        int Word(int index) => BinaryPrimitives.ReadInt32BigEndian(wire.AsSpan(index, 4));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void GlobalResearchPrecedesOwnerAcknowledgementAndSurvivesReconnect(bool transfer)
    {
        using var world = new ArrivalWorld();
        var first = world.Arrive(transfer ? new() : null);
        var player = first.Player!;
        CheckEntry(first);

        first.UnbindPlayer();
        player.EnterLinkDead(TimeSpan.FromSeconds(60));
        var reconnect = new RecordingZoneSession { State = SessionState.Loading };
        world.OnOwner(() =>
        {
            world.Spawn.CompletePendingReconnect(reconnect, new PendingReconnectInboundItem
            {
                Session = reconnect, CharacterId = player.Identity.Instance
            });
            new CharInPlayMessageHandler().Handle(new CharInPlayMessage { Identity = player.Identity }, reconnect);
        });
        Assert.AreSame(player, reconnect.Player);
        CheckEntry(reconnect);
        Assert.IsFalse(world.ObservingSession.Sent.Any(body => body is ResearchUpdateMessage));

        void CheckEntry(RecordingZoneSession session)
        {
            var update = session.Sent.OfType<ResearchUpdateMessage>().Single();
            int index = session.Sent.IndexOf(update);
            int full = session.Sent.FindIndex(body => body is FullCharacterMessage);
            Assert.IsTrue(full >= 0 && index > full);
            Assert.IsTrue(session.Sent[index + 1] is CharInPlayMessage ack && ack.Identity == player.Identity);
            Assert.AreEqual(54, update.Entries.Length);
            int before = session.Sent.Count;
            var handler = new ResearchRequestMessageHandler();
            handler.Handle(new ResearchRequestMessage { Identity = default }, session);
            Assert.AreEqual(before, session.Sent.Count);
            handler.Handle(new ResearchRequestMessage { Identity = player.Identity, Unknown = 0 }, session);
            Assert.AreEqual(before + 1, session.Sent.Count);
            Assert.IsTrue(session.Sent.Last() is ResearchUpdateMessage reply && reply.Entries.Length == 54);
            Assert.IsFalse(player.TrainedPerks.Snapshot().Any(ResearchCatalog.Default.IsGlobalComplete));
            Assert.IsFalse(player.Research.IsDirty || player.TrainedPerks.IsDirty);
        }
    }

    [TestMethod]
    [DataRow(199, 200000)]
    [DataRow(200, 200)]
    public void FullGlobalAllocationLeavesOrdinaryAwardsIntact(int level, int amount)
    {
        using var world = new ShadowKnowledgeProgressionTests.ProgressionWorld();
        var player = world.Player(level);
        player.Stats.Set(CharacterStat.GlobalResearchLevel, 100);
        var unit = level == 200 ? ProgressionRewardUnit.ShadowKnowledge : ProgressionRewardUnit.Experience;
        var stat = level == 200 ? CharacterStat.SK : CharacterStat.XP;
        foreach (int id in ResearchCatalog.Default.CompletedGlobalIds)
        {
            player.Stats.Set(CharacterStat.GlobalResearchGoal, id);
            var plan = player.PlanProgressionReward(new(amount, XpSource.Quest, unit, ShadowEligible: true,
                Uncapped: true, SideBonus: false), world.Data, world.Rules);
            Assert.AreEqual(player.Stats.GetOrZero(stat) + amount, plan.Stats[stat]);
            Assert.AreEqual(0, plan.ResearchUpdates.Count);
        }
    }

    [TestMethod]
    public void GlobalAllocationCannotConsumeProgressionOrCreatePersonalProgress()
    {
        var player = TestWorld.CreatePlayer(1);
        player.Stats.Set(CharacterStat.GlobalResearchLevel, 100);
        player.Stats.Set(CharacterStat.PersonalResearchLevel, 100);
        foreach (int id in ResearchCatalog.Default.CompletedGlobalIds)
        {
            player.Stats.Set(CharacterStat.GlobalResearchGoal, id);
            Assert.IsFalse(player.TrySelectPersonalResearch(id));
            player.Stats.Set(CharacterStat.PersonalResearchGoal, id);
            Assert.AreEqual(0L, player.PlanResearchXp(1000));
            Assert.AreEqual(1000L, player.ApplyResearchXp(1000));
        }
        Assert.IsFalse(player.Research.IsDirty || player.TrainedPerks.IsDirty);
        Assert.AreEqual(0, player.BuildPerkMap().Length);
    }
}
