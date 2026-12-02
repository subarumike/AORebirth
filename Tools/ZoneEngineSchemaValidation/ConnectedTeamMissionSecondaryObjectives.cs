#if MISSION_CHEST_CONNECTED_TESTS
using System.Security.Cryptography;
using System.Text.Json;
using AORebirth.Database.Domain.Characters;
using AORebirth.Database.Domain.Missions;
using AORebirth.Database.Domain.Quests;
using AORebirth.Interfaces.Persistence.Missions;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Movement;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Quests.Dungeons;

static partial class ConnectedAcceptanceSmoke
{
    // Call from the terminal with the original pair formed, after the four-player repair
    // and before creating the independent host-loss mission. Returns both clients to the terminal.
    static void ValidateConnectedSecondaryObjectives(TeamMissionClient lead, TeamMissionClient peer,
        Identity terminal, DisposableSchemaDatabase fixture, MySqlConnection connection,
        ConnectedEngineProcess world, ConnectedEngineProcess zoneA, ConnectedEngineProcess zoneB, GameDataStore gameData,
        MySqlMissionDao missions, MySqlCharacterQuestDao quests, MySqlCharacterPersistenceDao inventory,
        Action<string, object> record)
    {
        TeamMissionClient[] members = [lead, peer];
        foreach ((int type, string objective) in new[] { (2, "find-item"), (4, "return-item"), (1, "find-person") })
        {
            // Every nearest neutral level-60 cohort includes Find Item. Return Item appears
            // in three of five neutral cohorts. The already exercised detent-1 mission
            // profile with three -100 sliders contains a fixed Find Person choice.
            const int maxRolls = 12;
            GeneratedMissionOffer? offer = null;
            int roll = 0;
            while (offer == null && ++roll <= maxRolls)
            {
                offer = RollTeamOffers(lead, terminal, missions, connection, 2, members.Length, record,
                    repairProfile: type == 1).FirstOrDefault(candidate => candidate.MissionType == type);
            }
            if (offer == null)
                throw new FixtureFailure($"team-mission-{objective}-not-offered-in-{maxRolls}-real-rolls");

            TeamAcceptedMission accepted = AcceptConnectedTeam(members, offer, missions, quests, inventory, record);
            ValidateSharedTeamEntry(members, accepted, fixture, world, zoneA, zoneB, gameData, record);
            RunConnectedSecondaryObjective(lead, peer, accepted, fixture, quests, inventory, record, objective, roll);
        }
    }

    static void RunConnectedSecondaryObjective(TeamMissionClient lead, TeamMissionClient peer,
        TeamAcceptedMission accepted, DisposableSchemaDatabase fixture, MySqlCharacterQuestDao quests,
        MySqlCharacterPersistenceDao inventory, Action<string, object> record, string objective, int roll)
    {
        QuestDungeonParameters parameters = accepted.Parameters;
        AcceptedMissionTeamRoster roster = parameters.TeamRoster!;
        string id = accepted.Row.QuestId;
        TeamMissionClient[] members = [lead, peer];
        var openingCash = members.ToDictionary(member => member.Owner, member => ReadTeamMissionCash(inventory, member.Owner));
        int openingXp = ReadTeamMissionXp(inventory, lead.Owner);
        int openingPeerXp = ReadTeamMissionXp(inventory, peer.Owner);
        int[] openingPeerItems = TeamMissionItemIdsExceptKey(inventory, roster, peer.Owner);
        var reward = JsonSerializer.Deserialize<QuestTemplate>(accepted.Row.DefinitionJson, QuestTemplate.JsonOptions)?.Reward
            ?? throw new FixtureFailure("team-mission-secondary-objective-reward-unavailable");
        void RequireNoCompletion()
        {
            Require(members.All(member => quests.LoadForCharacter(member.Owner).Single(row => row.QuestId == id)
                    is { State: (int)QuestState.Active, Progress: 0 })
                && members.All(member => ReadTeamMissionCash(inventory, member.Owner) == openingCash[member.Owner]),
                "team-mission-companion-secondary-objective-must-remain-uncredited");
        }

        if (parameters.MissionType == 1 && parameters.ObjectiveNpc is { IsValid: true } npc)
        {
            foreach (TeamMissionClient member in members)
            {
                MoveToTeamObjective(member, npc.X, npc.Y, npc.Z);
                if (!member.Wire.Received.OfType<SimpleCharFullUpdateMessage>().Any(message => message.Identity == npc.Identity))
                    member.Wire.Wait<SimpleCharFullUpdateMessage>(message => message.Identity == npc.Identity);
            }
            SendTeamObjectiveInspect(peer, npc.Identity);
            RequireNoCompletion();
            SendTeamObjectiveInspect(lead, npc.Identity);
        }
        else if (parameters.MissionType is 2 or 4 && parameters.ObjectiveItem is { IsValid: true } item)
        {
            foreach (TeamMissionClient member in members)
            {
                MoveToTeamObjective(member, item.X, item.Y, item.Z);
                if (!member.Wire.Received.OfType<SimpleItemFullUpdateMessage>().Any(message => message.Identity == item.Identity))
                    member.Wire.Wait<SimpleItemFullUpdateMessage>(message => message.Identity == item.Identity);
            }
            peer.Wire.Send(new ClientGetItemMessage { Identity = peer.Character, Identity1 = item.Identity }, peer.Owner);
            // A failed ownership check has no pickup packet. A subsequent InfoRequest
            // on the same TCP connection fences the earlier inbound command.
            SendTeamObjectiveInspect(peer, peer.Character);
            RequireNoCompletion();
            Require(inventory.LoadCarriedItems(peer.Owner).All(row => row.InstanceId != item.Instance),
                "team-mission-companion-must-not-acquire-bound-item");

            lead.Wire.Send(new ClientGetItemMessage { Identity = lead.Character, Identity1 = item.Identity }, lead.Owner);
            lead.Wire.Wait<ContainerAddItemMessage>(message => message.SourceContainer == item.Identity
                && message.Target == Identity.None && message.TargetPlacement == 0);
            lead.Wire.Wait<SimpleItemFullUpdateMessage>(message => message.Identity == item.Identity
                && message.Instance == lead.Owner && message.Identitytype == (int)IdentityType.CanbeAffected);
            Require(inventory.LoadCarriedItems(lead.Owner).Count(row => row.InstanceId == item.Instance
                && row.LowId == item.LowId && row.HighId == item.HighId && row.Quality == item.Quality) == 1,
                "team-mission-owner-carries-exact-picked-up-item");

            if (parameters.MissionType == 4)
            {
                Require(quests.LoadForCharacter(lead.Owner).Single(row => row.QuestId == id)
                        is { State: (int)QuestState.Active, Progress: 1, RequiredCount: 2 }
                    && ReadTeamMissionCash(inventory, lead.Owner) == openingCash[lead.Owner],
                    "team-mission-return-pickup-must-not-complete-or-reward");
                record("team-return-item-picked-up-awaiting-terminal", new { id, item.Instance, progress = 1 });
                Identity returnSlot = MoveTeamObjectiveToInventory(lead, item, inventory);
                MoveTeamPairToOrigin(members, fixture, parameters);
                SendTeamRepair(lead, returnSlot, parameters.OriginTerminal);
                lead.Wire.Wait<GenericCmdMessage>(message => TeamRepairReply(message, 1, returnSlot, parameters.OriginTerminal));
            }
        }
        else
            throw new FixtureFailure("team-mission-native-secondary-objective-missing-exact-binding");

        lead.Wire.Wait<CharacterActionMessage>(message => message.Action == CharacterActionType.MissionAccomplished
            && message.Target == accepted.Journal);
        foreach (TeamMissionClient member in members)
        {
            if (!member.Wire.Received.OfType<QuestMessage>().Any(message => message.Action == QuestAction.Delete
                    && message.Mission == accepted.Journal))
                member.Wire.Wait<QuestMessage>(message => message.Action == QuestAction.Delete && message.Mission == accepted.Journal);
            Require(quests.LoadForCharacter(member.Owner).Single(row => row.QuestId == id).State == (int)QuestState.Completed
                && inventory.LoadCarriedItems(member.Owner).All(row => row.InstanceId != roster.KeyFor(member.Owner))
                && ReadTeamMissionCash(inventory, member.Owner) == openingCash[member.Owner] + (member == lead ? reward.Credits : 0),
                "team-mission-secondary-objective-roster-closure-and-owner-only-reward");
        }
        Require(quests.LoadKeyQuests(roster.KeyInstanceIds).Count == 0,
            "team-mission-secondary-objective-all-key-links-retired");
        int committedXp = ReadTeamMissionXp(inventory, lead.Owner);
        int xpDelta = committedXp - openingXp;
        Require((reward.Xp > 0 ? xpDelta > 0 : xpDelta == 0)
            && ReadTeamMissionXp(inventory, peer.Owner) == openingPeerXp
            && TeamMissionItemIdsExceptKey(inventory, roster, peer.Owner).SequenceEqual(openingPeerItems),
            "team-mission-secondary-objective-acceptor-only-xp-and-items");
        // Quest XP passes through the active rate, side bonus, caps and research plan.
        // Compare the actual projected XP stat with the committed value instead of the advertised base.
        if (xpDelta > 0)
        {
            bool MatchesXp(StatMessage message) => message.Identity == lead.Character
                && message.Stats.Any(stat => stat.Value1 == CharacterStat.XP && stat.Value2 == (uint)committedXp);
            if (!lead.Wire.Received.OfType<StatMessage>().Any(MatchesXp))
                lead.Wire.Wait<StatMessage>(MatchesXp);
        }
        if (parameters.MissionType == 4 && parameters.ObjectiveItem is { } returned)
            Require(inventory.LoadCarriedItems(lead.Owner).All(row => row.InstanceId != returned.Instance),
                "team-mission-return-consumed-exact-item");

        record("team-native-secondary-objective-completion", new { id, objective, roll,
            roster.CharacterIds, retiredKeys = roster.KeyInstanceIds, reward.Credits, advertisedXp = reward.Xp, xpDelta });
        if (parameters.MissionType != 4)
            MoveTeamPairToOrigin(members, fixture, parameters);
    }

    static void MoveToTeamObjective(TeamMissionClient member, float x, float y, float z)
        => member.Wire.Send(new CharDCMoveMessage
        {
            Identity = member.Character, MoveType = (byte)MovementAction.Update,
            Heading = new Quaternion { W = 1 }, Coordinates = new Vector3(x, y, z)
        }, member.Owner);

    static InfoPacketMessage SendTeamObjectiveInspect(TeamMissionClient member, Identity target)
    {
        member.Wire.Send(new CharacterActionMessage
        {
            Identity = member.Character, Action = CharacterActionType.InfoRequest, Target = target
        }, member.Owner);
        return member.Wire.Wait<InfoPacketMessage>(message => message.Identity == target);
    }

    static void MoveTeamPairToOrigin(TeamMissionClient[] members, DisposableSchemaDatabase fixture, QuestDungeonParameters parameters)
    {
        foreach (TeamMissionClient member in members)
            MoveTeamFixture(member, fixture, parameters.OriginPlayfield, parameters.OriginX, parameters.OriginY, parameters.OriginZ);
    }
}
#endif
