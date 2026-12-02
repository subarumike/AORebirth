namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Quests.Dungeons;

[TestClass]
public sealed class TeamMissionJournalTests
{
    [TestMethod]
    [DataRow(2)]
    [DataRow(4)]
    public void TeamJournalSendsFrozenRosterOwnedKeysAndSharedModelToEveryRecipient(int count)
    {
        var participants = new[] { 32, 31, 34, 33 }.Take(count).ToArray();
        int[] keyInstances = Enumerable.Range(101, count).ToArray();
        var team = new AcceptedMissionTeamRoster(AcceptedMissionTeamRoster.CurrentVersion, 16, 31, participants, keyInstances);
        PlayerQuest quest = CreateQuest(team);

        for (int i = 0; i < participants.Length; i++)
        {
            var player = TestWorld.CreatePlayer(participants[i]);
            var session = new RecordingZoneSession();
            player.Session = session;
            bool announce = i == 1;

            QuestJournal.Send(player, quest, announce);

            QuestFullUpdateMessage update = session.Sent.OfType<QuestFullUpdateMessage>().Single();
            Quest entry = update.Quests.Single();
            Assert.AreEqual(player.Identity, update.Identity);
            Assert.AreEqual(player.Identity, entry.UnknownId2);
            Assert.AreEqual(QuestJournal.JournalInstance(quest.QuestId), entry.QuestId.Instance);
            Assert.AreEqual(0x102, entry.Flags);
            Assert.AreEqual((byte)(announce ? 1 : 0), entry.Unknown28);
            Assert.AreEqual(2, entry.Unknown27);
            Assert.AreEqual(IdentityType.AcgBuildingGenerator, entry.UnknownId3.Type);
            Assert.AreEqual(QuestDungeonIds.FirstPlayfield + 35, entry.UnknownId3.Instance);
            CollectionAssert.AreEqual(participants, entry.PlayerIds.Select(id => id.Instance).ToArray());
            CollectionAssert.AreEqual(entry.PlayerIds, entry.PlayerIds2);
            Assert.IsTrue(entry.PlayerIds.All(id => id.Type == IdentityType.CanbeAffected));
            CollectionAssert.AreEqual(new[] { 903, 902, 901 }, entry.MissionItemData.Select(mark => mark.LowId).ToArray());

            int[] grantOrder = [team.KeyFor(team.AcceptingCharacterId), .. participants.Where(id => id != 31).Select(team.KeyFor)];
            CollectionAssert.AreEqual(grantOrder, entry.QuestIdentities.Where(row => row.Unknown1.Type == IdentityType.MissionKey)
                .Select(row => row.Unknown1.Instance).Distinct().ToArray());
            foreach (int key in grantOrder)
            {
                AssertReferenceFlags(entry, IdentityType.MissionKey, key, [8, 4, 2]);
            }
            AssertReferenceFlags(entry, IdentityType.Terminal, 222, [8, 4, 2, 1]);
            AssertReferenceFlags(entry, IdentityType.Terminal, 221, [8, 4, 2, 1]);
        }
    }

    [TestMethod]
    public void TeamJournalRejectsActorOutsideFrozenRosterAndInvalidRoster()
    {
        var outsider = TestWorld.CreatePlayer(33);
        var session = new RecordingZoneSession();
        outsider.Session = session;
        var team = new AcceptedMissionTeamRoster(AcceptedMissionTeamRoster.CurrentVersion, 16, 31, [31, 32], [101, 102]);

        QuestJournal.Send(outsider, CreateQuest(team), announce: true);
        QuestJournal.Send(outsider, CreateQuest(team with { CharacterIds = [31, 33], KeyInstanceIds = [101, 101] }), announce: true);

        Assert.IsEmpty(session.Sent);
    }

    [TestMethod]
    public void SoloJournalRetainsOnlyTheReceivingCharacterAndNoSharedModel()
    {
        var player = TestWorld.CreatePlayer(31);
        var session = new RecordingZoneSession();
        player.Session = session;
        var quest = new PlayerQuest
        {
            Source = QuestSource.Generated,
            QuestId = "D35",
            AssignedAtUtc = DateTime.UtcNow,
            Template = new QuestTemplate { Scope = "Solo", Name = "Solo objective", Action = QuestTemplate.KillOneAction }
        };

        QuestJournal.Send(player, quest, announce: true);

        Quest entry = session.Sent.OfType<QuestFullUpdateMessage>().Single().Quests.Single();
        Assert.AreEqual(2, entry.Flags);
        Assert.AreEqual(7, entry.Unknown27);
        Assert.AreEqual(Identity.None, entry.UnknownId3);
        CollectionAssert.AreEqual(new[] { player.Identity }, entry.PlayerIds);
        CollectionAssert.AreEqual(entry.PlayerIds, entry.PlayerIds2);
        Assert.IsEmpty(entry.QuestIdentities);
    }

    static PlayerQuest CreateQuest(AcceptedMissionTeamRoster team)
    {
        var parameters = new QuestDungeonParameters
        {
            GeneratorVersion = DungeonLayoutGenerator.CurrentVersion, IsTeam = true, TeamRoster = team,
            DungeonPlayfield = QuestDungeonIds.FirstPlayfield + 35, EntranceInstance = 12, MissionType = 3, Quality = 25,
            LayoutPlan = new DungeonLayoutPlan { FloorCount = 2, FloorSize = 6, FloorHeight = 64, StyleId = 324, BossFloor = true },
            ObjectiveItem = Binding(221, 1, isTool: false), ObjectiveTool = Binding(222, 0, isTool: true),
            TeamRewardChoices = [Reward(903), Reward(902), Reward(901)]
        };
        return new PlayerQuest
        {
            Source = QuestSource.Generated, QuestId = "D35", AssignedAtUtc = DateTime.UtcNow,
            AcgBuildingGeneratorJson = parameters.ToJson(),
            Template = new QuestTemplate
            {
                Scope = "Team", Name = "Repair the machine", Action = QuestTemplate.RepairAction,
                Reward = new QuestReward { Records = [[Reward(902)]] }
            }
        };
    }

    static MissionItemObjectiveBinding Binding(int instance, int room, bool isTool)
        => new()
        {
            QuestId = "D35", OwnerId = 31, MissionType = 3, IdentityType = (int)IdentityType.Terminal,
            Instance = instance, LowId = instance, HighId = instance, Quality = 25, RoomIndex = room, IsSourceItem = isTool
        };

    static QuestRewardItem Reward(int id) => new() { Id = id, HighId = id, Quality = 25 };

    static void AssertReferenceFlags(Quest entry, IdentityType type, int instance, int[] expected)
        => CollectionAssert.AreEqual(expected, entry.QuestIdentities
            .Where(row => row.Unknown1.Type == type && row.Unknown1.Instance == instance)
            .Select(row => row.Unknown2).ToArray());
}
