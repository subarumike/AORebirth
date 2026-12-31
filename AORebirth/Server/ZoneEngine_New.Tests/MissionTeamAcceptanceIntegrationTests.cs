namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using AORebirth.Interfaces.Persistence.Missions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Quests.Dungeons;
using ZoneEngine_New.Core.Teams;
using Fixture = QuestDungeonDestinationTests.Fixture;
using Session = QuestDungeonDestinationTests.Session;

[TestClass]
[DoNotParallelize]
public sealed class MissionTeamAcceptanceIntegrationTests
{
    [TestMethod]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(4)]
    public void AcceptancePublishesOneOwnedKeyPerMemberAndOneSharedDungeon(int count)
    {
        using var f = new Fixture(teamTest: true);
        var participants = AttachTeam(f, count);
        f.FreezeFixtureOffer(GeneratedMissionMode.Team, count);
        var frozen = GeneratedMissionWire.Read(f.Offer.FrozenWireBody!);
        var items = Enumerable.Range(0, count).Select(index => new QuestItemShort
        {
            LowId = 100347 - index * 2, HighId = 100348 - index * 2, Quality = 18 + index
        }).ToArray();
        frozen.QuestInfos[f.Offer.OfferIndex].ItemRewards = items;
        f.Offer.FrozenWireBody = GeneratedMissionWire.Write(frozen);
        f.Offer.FrozenWireSha256 = Convert.ToHexStringLower(SHA256.HashData(f.Offer.FrozenWireBody));
        var advertised = items.Select(item => (item.LowId, item.HighId, item.Quality)).ToArray();
        f.Store.BeforeTeamCommit = () =>
        {
            foreach (var (player, session) in participants)
            {
                Assert.IsEmpty(player.Inventory.Inventory.Content);
                Assert.IsEmpty(session.Sent);
            }
        };

        Assert.IsNull(f.Accept());
        Assert.AreEqual(1, f.Store.AcceptCalls);
        Assert.AreEqual(0, f.Persistence.MutationCalls);
        var parameters = f.Parameters();
        CollectionAssert.AreEqual(participants.Select(pair => pair.Player.Identity.Instance).ToArray(),
            parameters.TeamRoster!.CharacterIds);
        CollectionAssert.AreEqual(advertised,
            parameters.TeamRewardChoices!.Select(item => (item.Id, item.HighId!.Value, item.Quality)).ToArray());
        Assert.AreEqual(count, f.Store.Keys.Select(key => key.InstanceId).Distinct().Count());
        string questId = f.Store.Generated!.QuestId;
        var definition = JsonSerializer.Deserialize<QuestTemplate>(f.Store.Generated.DefinitionJson, QuestTemplate.JsonOptions)!;
        var award = definition.Reward!.Records!.Single().Single();
        Assert.AreEqual(advertised[0], (award.Id, award.HighId!.Value, award.Quality));
        Assert.IsTrue(f.Store.Links.Values.All(link => link == questId));

        Playfield? shared = null;
        foreach (var (player, session) in participants)
        {
            var key = player.Inventory.Inventory.Content.Values.Single();
            Assert.AreEqual(IdentityType.MissionKey, key.Identity.Type);
            Assert.AreEqual(f.Keys.KeyTemplateId, key.LowId);
            Assert.AreEqual(parameters.TeamRoster.KeyFor(player.Identity.Instance), key.InstanceId);
            Assert.AreEqual(player.Identity.Instance, f.Store.Keys.Single(row => row.InstanceId == key.InstanceId).ContainerInstance);
            Assert.AreEqual(questId, f.Quests.GetLog(player).Quests.Keys.Single());

            var updates = session.Sent.OfType<SimpleItemFullUpdateMessage>()
                .Where(message => message.Identity.Type == IdentityType.MissionKey).ToArray();
            CollectionAssert.AreEquivalent(parameters.TeamRoster.CharacterIds,
                updates.Select(message => message.Owner.Instance).ToArray());
            var journalMessage = session.Sent.OfType<QuestFullUpdateMessage>().Single();
            int publishedJournal = session.Sent.IndexOf(journalMessage);
            Assert.IsTrue(updates.All(message => session.Sent.IndexOf(message) < publishedJournal));
            Assert.AreEqual(1, session.Sent.OfType<ContainerAddItemMessage>().Count());
            var journal = journalMessage.Quests.Single();
            Assert.AreEqual(QuestInfo.TeamMissionFlag, journal.Flags & QuestInfo.TeamMissionFlag);
            CollectionAssert.AreEqual(advertised,
                journal.MissionItemData.Select(item => (item.LowId, item.HighId, item.Ql)).ToArray());
            CollectionAssert.AreEqual(parameters.TeamRoster.CharacterIds,
                journal.PlayerIds.Select(identity => identity.Instance).ToArray());
            Assert.IsTrue(f.Service.TryEnter(player, f.Target));
            var dungeon = session.Transfers.Single().World;
            Assert.IsInstanceOfType<QuestDungeonPlayfield>(dungeon);
            Assert.AreEqual(parameters.DungeonPlayfield, dungeon.Identity.Instance);
            if (shared == null)
                shared = dungeon;
            else
                Assert.AreSame(shared, dungeon);
        }

        Assert.IsNotNull(f.Accept());
        Assert.AreEqual(1, f.Store.AcceptCalls);
        Assert.AreEqual(count, f.Store.Keys.Count);

        f.RestartService(rewardSelection: WithoutPolicy());
        f.Player.QuestLog = null;
        var restoredQuest = f.Quests.GetLog(f.Player).Quests[questId];
        var restoredAward = f.Quests.RewardItemsFor(f.Player, restoredQuest).Single();
        Assert.AreEqual(advertised[0], (restoredAward.Id, restoredAward.HighId!.Value, restoredAward.Quality));
        f.AssertNoErrors();
    }

    [TestMethod]
    public void MissingTeamRewardPolicyLeavesTheOfferUncommitted()
    {
        using var f = new Fixture(teamTest: true);
        var participants = AttachTeam(f, 2);
        f.FreezeFixtureOffer(GeneratedMissionMode.Team, 2);
        f.RestartService(rewardSelection: WithoutPolicy());

        StringAssert.Contains(f.Accept(), "team mission reward could not be frozen");
        Assert.AreEqual(GeneratedMissionState.Offered, f.Offer.State);
        Assert.AreEqual(0, f.Store.AcceptCalls);
        Assert.IsNull(f.Store.Generated);
        Assert.IsEmpty(f.Store.Keys);
        Assert.IsTrue(participants.All(pair => pair.Session.Sent.Count == 0));
    }

    static IMissionRewardSelectionModule WithoutPolicy() =>
        new MissionRewardSelectionModule((TeamMissionRewardSelectionPolicy?)null);

    [TestMethod]
    public void FreshLoginCannotReenterTheStillHostedTeamDungeonAfterDurableCompletion()
    {
        using var f = new Fixture(teamTest: true);
        AttachTeam(f, 2);
        f.FreezeFixtureOffer(GeneratedMissionMode.Team, 2);
        Assert.IsNull(f.Accept());
        Assert.IsTrue(f.Service.TryEnter(f.Player, f.Target));
        var live = f.Session.Transfers.Single().World;
        Assert.AreSame(live, f.Service.ResolveLogin(live.Identity.Instance).Playfield);

        f.Store.Load(f.Player.Identity.Instance).Single().State = (int)QuestState.Completed;
        var login = f.Service.ResolveLogin(live.Identity.Instance);
        using var admission = login.Admission;
        Assert.AreNotSame(live, login.Playfield);
        Assert.AreEqual(f.Entrance.PlayfieldId, login.Playfield.Identity.Instance);
    }

    [TestMethod]
    public void TeamOfferWithNoCurrentTeamCannotClaimTheOffer()
    {
        using var f = new Fixture(teamTest: true);
        f.FreezeFixtureOffer(GeneratedMissionMode.Team, 2);

        Assert.AreEqual("That mission requires an eligible team.", f.Accept());
        Assert.AreEqual(GeneratedMissionState.Offered, f.Offer.State);
        Assert.AreEqual(0, f.Store.AcceptCalls);
        Assert.IsEmpty(f.Store.Keys);
        Assert.IsEmpty(f.Player.Inventory.Inventory.Content);
    }

    [TestMethod]
    public void AcceptanceUsesTheCurrentTeamAndFreezesItIndependentlyOfLaterMembership()
    {
        using var f = new Fixture(teamTest: true);
        var participants = AttachTeam(f, 4);
        f.FreezeFixtureOffer(GeneratedMissionMode.Team, 4);
        Player exitedBeforeAcceptance = participants[3].Player;
        Assert.IsTrue(f.Manager.Teams.TryHandle(exitedBeforeAcceptance, new CharacterActionMessage
        {
            Identity = exitedBeforeAcceptance.Identity, Action = CharacterActionType.LeaveTeam
        }));
        Assert.IsNull(f.Accept());

        var roster = f.Parameters().TeamRoster!;
        CollectionAssert.AreEqual(participants.Take(3).Select(pair => pair.Player.Identity.Instance).ToArray(), roster.CharacterIds);
        Assert.IsEmpty(exitedBeforeAcceptance.Inventory.Inventory.Content);

        Player exitedAfterAcceptance = participants[2].Player;
        Assert.IsTrue(f.Manager.Teams.TryHandle(exitedAfterAcceptance, new CharacterActionMessage
        {
            Identity = exitedAfterAcceptance.Identity, Action = CharacterActionType.LeaveTeam
        }));
        Assert.IsTrue(f.Parameters().TeamRoster!.Includes(exitedAfterAcceptance.Identity.Instance));
        Assert.AreEqual(3, f.Store.Keys.Count);
    }

    [TestMethod]
    public void AFullTeammateInventoryLeavesTheWholeOfferUncommitted()
    {
        using var f = new Fixture(teamTest: true);
        var participants = AttachTeam(f, 2);
        f.FreezeFixtureOffer(GeneratedMissionMode.Team, 2);
        TestWorld.FillInventory(participants[1].Player);

        Assert.AreEqual("A teammate has no room for the mission items.", f.Accept());
        Assert.AreEqual(GeneratedMissionState.Offered, f.Offer.State);
        Assert.AreEqual(0, f.Store.AcceptCalls);
        Assert.IsEmpty(f.Store.Keys);
        Assert.IsEmpty(f.Player.Inventory.Inventory.Content);
        Assert.IsTrue(participants.All(pair => pair.Session.Sent.Count == 0));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void LostTeamCommitAcknowledgementPublishesOnlyTheReconciledOutcome(bool committed)
    {
        using var f = new Fixture(teamTest: true);
        var participants = AttachTeam(f, 2);
        f.FreezeFixtureOffer(GeneratedMissionMode.Team, 2);
        void Disconnected() => throw new MissionCommitOutcomeUnknownException(new InvalidOperationException("Fixture lost acknowledgement."));
        if (committed)
            f.Store.AfterTeamCommit = Disconnected;
        else
            f.Store.BeforeTeamCommit = Disconnected;

        string? result = f.Accept();
        Assert.AreEqual(committed, result == null);
        Assert.AreEqual(1, f.Store.AcceptCalls);
        Assert.AreEqual(1, f.Store.TeamReconciliationReads);
        Assert.AreEqual(committed ? GeneratedMissionState.Active : GeneratedMissionState.Offered, f.Offer.State);
        Assert.AreEqual(committed ? 2 : 0, f.Store.Keys.Count);
        foreach (var (player, session) in participants)
        {
            Assert.IsFalse(player.IsPersistenceQuarantined);
            Assert.AreEqual(SessionState.InPlay, session.State);
            Assert.AreEqual(committed ? 1 : 0, player.Inventory.Inventory.Content.Count);
            Assert.AreEqual(committed ? 1 : 0, session.Sent.OfType<QuestFullUpdateMessage>().Count());
        }
    }

    [TestMethod]
    public void NewlyEarnedTeamRewardRequiresTheAcceptingCharacterInTheSameTeam()
    {
        var accepted = new AcceptedMissionTeamRoster(AcceptedMissionTeamRoster.CurrentVersion,
            75, 77, [78, 77], [20001, 20002]);
        var current = new TeamSnapshot(75, 78, [78, 77, 79], false);
        Assert.IsTrue(QuestService.IsSupportedTeamRewardRecipient(accepted, 77, current));
        Assert.IsFalse(QuestService.IsSupportedTeamRewardRecipient(accepted, 78, current));
        Assert.IsFalse(QuestService.IsSupportedTeamRewardRecipient(accepted, 79, current));
        Assert.IsFalse(QuestService.IsSupportedTeamRewardRecipient(accepted, 77, null));
        Assert.IsFalse(QuestService.IsSupportedTeamRewardRecipient(accepted, 77, current with { MemberIds = [78, 79] }));
        Assert.IsFalse(QuestService.IsSupportedTeamRewardRecipient(accepted, 77, current with { TeamId = 76 }));
    }

    internal static IReadOnlyList<(Player Player, Session Session)> AttachTeam(Fixture f, int count, int? leaderId = null)
    {
        var participants = new List<(Player Player, Session Session)>();
        if (!leaderId.HasValue) participants.Add((f.Player, f.Session));
        for (int index = participants.Count; index < count; index++)
        {
            var player = TestWorld.CreatePlayer((leaderId ?? f.Player.Identity.Instance) + index);
            var session = new Session();
            session.BindPlayer(player);
            player.Session = session;
            player.QuestLog = new QuestLog();
            player.Playfield = f.Player.Playfield;
            player.Position = f.Player.Position;
            participants.Add((player, session));
        }

        foreach (var (player, _) in participants)
        {
            player.Stats.Set(CharacterStat.Level, 60);
            player.Stats.Set(CharacterStat.Health, 100);
            player.Stats.Set(CharacterStat.MaxHealth, 100);
            f.Manager.RegisterPlayer(player);
            f.Manager.Teams.AttachPlayer(player);
        }

        foreach (var (teammate, _) in participants.Skip(1))
        {
            Assert.IsTrue(f.Manager.Teams.TryHandle(participants[0].Player, new CharacterActionMessage
            {
                Identity = participants[0].Player.Identity, Action = CharacterActionType.TeamRequestInvite, Target = teammate.Identity
            }));
            Assert.IsTrue(f.Manager.Teams.TryHandle(teammate, new CharacterActionMessage
            {
                Identity = teammate.Identity, Action = CharacterActionType.TeamRequestReply,
                Target = participants[0].Player.Identity, Parameter2 = 1
            }));
            Assert.IsTrue(f.Manager.Teams.AreTeammates(participants[0].Player, teammate));
        }

        foreach (var (_, session) in participants)
            session.Sent.Clear();
        return participants;
    }
}
