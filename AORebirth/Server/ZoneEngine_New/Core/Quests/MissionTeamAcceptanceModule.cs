namespace ZoneEngine_New.Core.Quests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Teams;

public interface IMissionTeamAcceptanceModule
{
    string? Accept(Player accepting, Func<MissionTeamAcceptance, string?> accept);
}

public sealed record MissionTeamAcceptance(TeamSnapshot Team, IReadOnlyList<Player> Participants,
    Func<bool> CanCommit);

internal sealed class MissionTeamAcceptanceModule(TeamService teams, Lazy<PlayfieldManager> playfields)
    : IMissionTeamAcceptanceModule
{
    public string? Accept(Player accepting, Func<MissionTeamAcceptance, string?> accept)
    {
        int acceptor = accepting.Identity.Instance;
        TeamSnapshot? snapshot = teams.GetMissionTeam(accepting);
        if (snapshot is not { TeamId: > 0 }
            || !snapshot.MemberIds.Contains(acceptor)
            || snapshot.MemberIds.Any(id => id <= 0)
            || snapshot.MemberIds.Distinct().Count() != snapshot.MemberIds.Count)
            return "That mission requires an eligible team.";

        var members = new List<Player>(snapshot.MemberIds.Count);
        foreach (int id in snapshot.MemberIds)
        {
            if (!playfields.Value.FindPlayer(id, out Player member) || !CanParticipate(member))
                return "Each teammate must be available to receive the mission on this zone server.";
            members.Add(member);
        }

        // Inventory planning, commit, and publication use the same persistence gates as normal character writes.
        // A request that cannot acquire all gates leaves every inventory and the offer untouched.
        Player[] ordered = members.OrderBy(member => member.Identity.Instance).ToArray();
        int acquired = 0;
        try
        {
            foreach (Player member in ordered)
            {
                if (!Monitor.TryEnter(member.PersistenceGate))
                    return "A teammate is busy. Try accepting the mission again.";
                acquired++;
            }

            if (EligibilityFailure() is { } failure)
                return failure;
            return accept(new MissionTeamAcceptance(snapshot, members.AsReadOnly(), () => EligibilityFailure() == null));
        }
        finally
        {
            while (acquired > 0)
                Monitor.Exit(ordered[--acquired].PersistenceGate);
        }

        string? EligibilityFailure()
        {
            TeamSnapshot? current = teams.GetMissionTeam(accepting);
            if (current == null || current.TeamId != snapshot.TeamId || current.LeaderId != snapshot.LeaderId
                || !current.MemberIds.SequenceEqual(snapshot.MemberIds))
                return "Your team changed. Try accepting the mission again.";
            foreach (Player member in members)
            {
                if (!CanParticipate(member) || !playfields.Value.FindPlayer(member.Identity.Instance, out Player live)
                    || !ReferenceEquals(live, member))
                    return "A teammate is no longer available to receive the mission.";
            }
            return LevelsCanShareExperience(members) ? null : "Your team members must be within XP sharing range.";
        }
    }

    internal static bool CanParticipate(Player member) => member.Identity.Type == IdentityType.CanbeAffected
        && !member.IsDead && !member.IsPersistenceQuarantined && member.Inventory.IsHydrated
        && member.Playfield != null && member.Session is { State: SessionState.InPlay } session
        && ReferenceEquals(session.Player, member);

    static bool LevelsCanShareExperience(IReadOnlyList<Player> members)
        => LevelsCanShareExperience(members.Select(member => member.Stats.GetOrZero(CharacterStat.Level)).ToArray());

    internal static bool LevelsCanShareExperience(IReadOnlyList<int> levels)
    {
        if (levels.Any(level => level <= 0))
            return false;
        int lowest = levels.Min();
        int highest = levels.Max();
        TeamLevelEligibility eligibility = TeamLevelEligibility.Current;
        return !eligibility.IsTooHighForMember(lowest, highest) && !eligibility.IsTooLowForMember(highest, lowest);
    }
}
