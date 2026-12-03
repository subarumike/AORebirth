namespace ZoneEngine_New.Core.Missions;

using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;

internal enum TeamMissionRewardRecipient { AcceptingCharacter = 1 }
internal enum TeamMissionRewardSelection { FirstAdvertisedItem = 1 }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class TeamMissionRewardSelectionPolicy
{
    public required TeamMissionRewardRecipient Recipient { get; init; }
    public required TeamMissionRewardSelection Selection { get; init; }
    public required ImmutableArray<MissionRollType> MissionTypes { get; init; }
    public required PolicyProvenance Provenance { get; init; }

    // The terminal can issue any of these objectives in a team roll. Every offered type needs a policy.
    internal void Validate(MissionRollType[] generatedTypes)
    {
        if (Recipient != TeamMissionRewardRecipient.AcceptingCharacter
            || Selection != TeamMissionRewardSelection.FirstAdvertisedItem
            || MissionTypes.IsDefaultOrEmpty || !MissionTypes.Order().SequenceEqual(generatedTypes)
            || Provenance == null || string.IsNullOrWhiteSpace(Provenance.SourceRevision)
            || string.IsNullOrWhiteSpace(Provenance.Basis) || Provenance.SourcePaths.IsDefaultOrEmpty
            || Provenance.SourcePaths.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Invalid mission reward policy at Rewards.TeamAcceptance.");
    }
}
