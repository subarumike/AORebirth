namespace ZoneEngine_New.Core.Quests;

using System.Diagnostics.CodeAnalysis;
using System.Linq;
using AORebirth.Interfaces.Persistence.Missions;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Missions;

public interface IMissionRewardSelectionModule
{
    bool TryFreezeTeamReward(GeneratedMissionOffer offer, int characterId, out QuestRewardItem[] advertised,
        [NotNullWhen(true)] out QuestRewardItem? reward);
}

internal sealed class MissionRewardSelectionModule(TeamMissionRewardSelectionPolicy? policy) : IMissionRewardSelectionModule
{
    public MissionRewardSelectionModule(ContentSnapshot<MissionContent> content) : this(content.Value.Policy.Rewards.TeamAcceptance) { }

    public bool TryFreezeTeamReward(GeneratedMissionOffer offer, int characterId, out QuestRewardItem[] advertised,
        [NotNullWhen(true)] out QuestRewardItem? reward)
    {
        advertised = [];
        reward = null;
        if (policy is not { Recipient: TeamMissionRewardRecipient.AcceptingCharacter }
            || characterId <= 0 || offer.OwnerId != characterId
            || !policy.MissionTypes.Contains((MissionRollType)offer.MissionType)
            || !GeneratedMissionWire.TryReadTeamRewardChoices(offer, out var choices))
            return false;

        advertised = choices.Select(choice => new QuestRewardItem
        {
            Id = choice.LowId, HighId = choice.HighId, Quality = choice.Quality
        }).ToArray();
        reward = policy.Selection switch
        {
            TeamMissionRewardSelection.FirstAdvertisedItem => advertised.First(),
            _ => null
        };
        return reward != null;
    }
}
