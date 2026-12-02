#if MISSION_CHEST_CONNECTED_TESTS
using System.Security.Cryptography;
using System.Text.Json;
using AORebirth.Database.Domain.Characters;
using AORebirth.Database.Domain.Quests;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Movement;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Quests.Dungeons;

static partial class ConnectedAcceptanceSmoke
{
    // Exercise the same repair command, owned tool and reward as the October 11 team recording.
    static bool TryCompleteConnectedTeam(TeamMissionClient lead, TeamMissionClient[] members, TeamAcceptedMission accepted,
        MySqlCharacterQuestDao quests, MySqlCharacterPersistenceDao inventory, Action<string, object> record)
    {
        QuestDungeonParameters parameters = accepted.Parameters;
        if (parameters.MissionType != 3 || parameters.ObjectiveTool is not { } tool || parameters.ObjectiveItem is not { } machine)
            return false;

        var roster = parameters.TeamRoster!;
        string questId = accepted.Row.QuestId;
        var reward = JsonSerializer.Deserialize<QuestTemplate>(accepted.Row.DefinitionJson, QuestTemplate.JsonOptions)?.Reward
            ?? throw new FixtureFailure("team-mission-accepted-reward-definition-missing");
        var openingCash = members.ToDictionary(member => member.Owner, member => ReadTeamMissionCash(inventory, member.Owner));
        var openingXp = members.ToDictionary(member => member.Owner, member => ReadTeamMissionXp(inventory, member.Owner));
        var companionItems = members.Skip(1).ToDictionary(member => member.Owner,
            member => TeamMissionItemIdsExceptKey(inventory, roster, member.Owner));
        var repairSlot = MoveTeamObjectiveToInventory(lead, tool, inventory);
        foreach (TeamMissionClient member in members.Take(2))
        {
            member.Wire.Send(new CharDCMoveMessage
            {
                Identity = member.Character, MoveType = (byte)MovementAction.Update,
                Heading = new Quaternion { W = 1 }, Coordinates = new Vector3(machine.X, machine.Y, machine.Z)
            }, member.Owner);
        }

        // A frozen participant can see the machine but cannot use the accepting player's tool.
        TeamMissionClient peer = members[1];
        SendTeamRepair(peer, repairSlot, machine.Identity);
        peer.Wire.Wait<GenericCmdMessage>(reply => TeamRepairReply(reply, 2, repairSlot, machine.Identity));
        Require(members.All(member => quests.LoadForCharacter(member.Owner).Single(row => row.QuestId == questId) is
                { State: (int)QuestState.Active, Progress: 0 })
            && inventory.LoadCarriedItems(lead.Owner).Any(item => item.InstanceId == tool.Instance)
            && members.All(member => ReadTeamMissionCash(inventory, member.Owner) == openingCash[member.Owner]),
            "team-mission-nonowner-repair-preserves-item-progress-and-reward");

        var marks = members.ToDictionary(member => member.Owner, member => member.Wire.Received.Count);
        SendTeamRepair(lead, repairSlot, machine.Identity);
        SendTeamRepair(lead, repairSlot, machine.Identity);
        lead.Wire.Wait<GenericCmdMessage>(reply => TeamRepairReply(reply, 1, repairSlot, machine.Identity));
        string replySha256 = Convert.ToHexStringLower(SHA256.HashData(lead.Wire.Packets[^1]));
        lead.Wire.Wait<CharacterActionMessage>(message => message.Action == CharacterActionType.MissionAccomplished
            && message.Target == accepted.Journal);
        foreach (TeamMissionClient member in members)
        {
            if (!member.Wire.Received.Skip(marks[member.Owner]).OfType<QuestMessage>()
                .Any(message => message.Action == QuestAction.Delete && message.Mission == accepted.Journal))
                member.Wire.Wait<QuestMessage>(message => message.Action == QuestAction.Delete && message.Mission == accepted.Journal);
            Require(quests.LoadForCharacter(member.Owner).Single(row => row.QuestId == questId).State == (int)QuestState.Completed
                && inventory.LoadCarriedItems(member.Owner).All(item => item.InstanceId != roster.KeyFor(member.Owner))
                && ReadTeamMissionCash(inventory, member.Owner) == openingCash[member.Owner] + (member == lead ? reward.Credits : 0),
                "team-mission-completion-closes-roster-and-rewards-only-acceptor-once");
            if (member != lead)
                Require(ReadTeamMissionXp(inventory, member.Owner) == openingXp[member.Owner]
                    && TeamMissionItemIdsExceptKey(inventory, roster, member.Owner).SequenceEqual(companionItems[member.Owner]),
                    "team-repair-companions-receive-no-experience-or-items");
        }
        Require(inventory.LoadCarriedItems(lead.Owner).All(item => item.InstanceId != tool.Instance)
            && quests.LoadKeyQuests(roster.KeyInstanceIds).Count == 0
            && lead.Wire.Received.Skip(marks[lead.Owner]).OfType<CharacterActionMessage>()
                .Count(message => message.Action == CharacterActionType.MissionAccomplished && message.Target == accepted.Journal) == 1,
            "team-mission-completion-retires-consumable-and-every-linked-key");
        record("team-repair-completion", new
        {
            questId, repairer = lead.Owner, deniedTeammate = peer.Owner, command = 5, replySha256,
            tool = tool.Instance, machine = machine.Instance, journal = accepted.Journal.Instance,
            creditedOnce = reward.Credits, acceptingCharacterXpDelta = ReadTeamMissionXp(inventory, lead.Owner) - openingXp[lead.Owner],
            retiredKeys = roster.KeyInstanceIds, bossAttackRequests = 0
        });
        return true;
    }

    static int ReadTeamMissionCash(MySqlCharacterPersistenceDao inventory, int owner)
        => inventory.LoadStats(owner).Single(stat => stat.StatId == (int)CharacterStat.Cash).StatValue;

    static int ReadTeamMissionXp(MySqlCharacterPersistenceDao inventory, int owner)
        => inventory.LoadStats(owner).SingleOrDefault(stat => stat.StatId == (int)CharacterStat.XP)?.StatValue ?? 0;

    static int[] TeamMissionItemIdsExceptKey(MySqlCharacterPersistenceDao inventory, AcceptedMissionTeamRoster roster, int owner)
        => inventory.LoadCarriedItems(owner).Where(item => item.InstanceId != roster.KeyFor(owner))
            .Select(item => item.InstanceId).Order().ToArray();

    static Identity MoveTeamObjectiveToInventory(TeamMissionClient owner, MissionItemObjectiveBinding objective,
        MySqlCharacterPersistenceDao inventory)
    {
        var carried = inventory.LoadCarriedItems(owner.Owner);
        var item = carried.Single(row => row.InstanceId == objective.Instance);
        if (item.ContainerType == (int)IdentityType.Inventory)
            return new Identity { Type = IdentityType.Inventory, Instance = item.ContainerPlacement };
        Require(item.ContainerType == (int)IdentityType.OverflowWindow, "team-mission-objective-source-overflow-or-carried");
        var source = new Identity { Type = IdentityType.OverflowWindow, Instance = item.ContainerPlacement };
        var occupied = carried.Where(row => row.ContainerType == (int)IdentityType.Inventory)
            .Select(row => row.ContainerPlacement).ToHashSet();
        int free = Enumerable.Range(0x40, 30).First(slot => !occupied.Contains(slot));
        owner.Wire.Send(new ClientMoveItemToInventoryMessage
        {
            Identity = owner.Character, SourceContainer = source, TargetPlacement = free
        }, owner.Owner);
        owner.Wire.Wait<ContainerAddItemMessage>(message => message.SourceContainer == source && message.TargetPlacement == free);
        return new Identity { Type = IdentityType.Inventory, Instance = free };
    }

    static void SendTeamRepair(TeamMissionClient client, Identity source, Identity target)
        => client.Wire.Send(new GenericCmdMessage
        {
            Identity = client.Character, User = client.Character, Count = 26, Temp4 = 1,
            Action = GenericCmdAction.UseItemOnItem, Target = [source, target]
        }, client.Owner);

    static bool TeamRepairReply(GenericCmdMessage reply, int status, Identity source, Identity target)
        => reply.Action == GenericCmdAction.UseItemOnItem && reply.Temp1 == status
            && reply.Target.SequenceEqual(new[] { source, target });
}
#endif
