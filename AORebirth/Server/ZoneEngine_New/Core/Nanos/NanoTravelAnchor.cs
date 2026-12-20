namespace ZoneEngine_New.Core.Nanos;

using System;
using System.Linq;
using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Teams;
using Quaternion = AORebirth.Core.Vector.Quaternion;
using Vector3 = AORebirth.Core.Vector.Vector3;

/// <summary>One team's recorded pose in a particular running playfield.</summary>
internal sealed class NanoTravelAnchor
{
    private readonly Playfield _playfield;
    private readonly Vector3 _position;
    private readonly Quaternion _heading;
    private readonly TeamService _teams;
    private readonly int _teamId;

    private NanoTravelAnchor(Player caster, Playfield playfield, TeamService teams, int teamId)
    {
        _playfield = playfield;
        _position = new Vector3(caster.Position.x, caster.Position.y, caster.Position.z);
        _heading = new Quaternion(caster.Rotation.x, caster.Rotation.y, caster.Rotation.z, caster.Rotation.w);
        _teams = teams;
        _teamId = teamId;
    }

    internal static Character? ResolveRecallTarget(Character caster, Identity target)
    {
        if (target.Type != IdentityType.CanbeAffected || target.Instance == caster.Identity.Instance)
            return null;

        return caster.Playfield?.GetService<PlayfieldManager>() is { } manager
            && manager.FindPlayer(target.Instance, out Player recipient) && recipient.Identity == target
            ? recipient : null;
    }

    internal static int TeamId(Character caster)
        => caster is Player user ? user.Playfield?.GetService<TeamService>()?.GetTeam(user)?.TeamId ?? 0 : 0;

    internal static bool CanExecute(Character caster, Character? recipient, NanoSpell spell)
    {
        if (caster is not Player user || user.Playfield is not { IsDisposed: false } playfield
            || !IsPlayable(user) || playfield.GetService<TeamService>() is not { } teams
            || teams.GetTeam(user) is not { IsRaid: false } team)
            return false;

        if (!spell.IsRecall)
            return ReferenceEquals(caster, recipient);

        return recipient is Player other && !ReferenceEquals(user, other) && IsPlayable(other)
            && user.RecallAnchor is { } anchor && ReferenceEquals(other.RecallAnchor, anchor)
            && ReferenceEquals(playfield, anchor._playfield) && ReferenceEquals(teams, anchor._teams)
            && team.TeamId == anchor._teamId && team.MemberIds.Contains(other.Identity.Instance)
            && other.Stats.GetOrZero(CharacterStat.MechData) == 0
            && Near(user.Position, anchor._position, NanoRuntime.NanoRange(user, spell));
    }

    internal static bool Execute(Character caster, Character recipient, NanoSpell spell)
    {
        if (!CanExecute(caster, recipient, spell))
            return false;

        var user = (Player)caster;
        if (!spell.IsRecall)
        {
            Playfield field = user.Playfield!;
            TeamService teams = field.GetRequiredService<TeamService>();
            if (teams.GetTeam(user) is not { IsRaid: false } team)
                return false;
            var anchor = new NanoTravelAnchor(user, field, teams, team.TeamId);
            user.RecallAnchor = anchor;
            var registry = field.GetRequiredService<DynelRegistry>();
            int range = NanoRuntime.NanoRange(user, spell);
            foreach (int memberId in team.MemberIds)
            {
                var identity = new Identity { Type = IdentityType.CanbeAffected, Instance = memberId };
                if (registry.TryGet(identity, out var actor) && actor is Player member
                    && ReferenceEquals(member.Playfield, field) && IsPlayable(member)
                    && Math.Floor(user.GetEdgeDistanceTo(member)) <= range)
                    member.RecallAnchor = anchor;
            }
            return true;
        }

        var target = (Player)recipient;
        var destination = user.RecallAnchor!;
        if (ReferenceEquals(target.Playfield, destination._playfield))
        {
            ItemUseFunctions.FinishSamePlayfieldMove(target, destination._playfield, destination._position,
                destination._heading, destination._playfield.ClientPlayfieldId);
            return true;
        }

        // The existing transfer owns source departure, destination admission and redirect. Keep the
        // team and anchor check attached to it while the recipient crosses between owning ticks.
        if (target.Session is not ZoneSession session)
            return false;
        try
        {
            return session.TransferToPlayfield(destination._playfield, destination._position, destination._heading,
                () => ReferenceEquals(user.RecallAnchor, destination) && ReferenceEquals(target.RecallAnchor, destination)
                    && ReferenceEquals(user.Playfield, destination._playfield) && IsPlayable(user)
                    && destination._teams.GetTeam(user) is { IsRaid: false } active
                    && active.TeamId == destination._teamId && active.MemberIds.Contains(target.Identity.Instance)
                    && Near(user.Position, destination._position, NanoRuntime.NanoRange(user, spell)));
        }
        catch (InvalidOperationException) when (destination._playfield.IsDisposed || !IsPlayable(target)
            || ReferenceEquals(target.Playfield, destination._playfield))
        {
            return false;
        }
    }

    private static bool IsPlayable(Player player)
        => !player.IsDead && !player.IsPersistenceQuarantined
            && player.Session is { State: SessionState.InPlay, IsTransferring: false } session
            && ReferenceEquals(session.Player, player)
            && player.Playfield is { IsDisposed: false }
            && player.Stats.GetOrZero(CharacterStat.ExpansionPlayfield) == 1;

    private static bool Near(Vector3 a, Vector3 b, int range)
    {
        double x = a.x - b.x, y = a.y - b.y, z = a.z - b.z;
        return range >= 0 && x * x + y * y + z * z <= range * range;
    }
}
