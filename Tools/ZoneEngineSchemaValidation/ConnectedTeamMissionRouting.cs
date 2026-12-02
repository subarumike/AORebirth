#if MISSION_CHEST_CONNECTED_TESTS
using System.Diagnostics;
using System.Text.Json;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Quests.Dungeons;

static partial class ConnectedAcceptanceSmoke
{
    sealed record TeamDungeonRoute(string Host, ulong Generation, long AgeMs, bool ReleasePending);

    static TeamDungeonRoute? ReadTeamDungeonRoute(JsonElement state, int dungeon)
    {
        JsonElement row = state.GetProperty("playfields").EnumerateArray()
            .SingleOrDefault(assignment => assignment.GetProperty("playfield").GetInt32() == dungeon);
        return row.ValueKind == JsonValueKind.Undefined ? null : new TeamDungeonRoute(
            row.GetProperty("instance").GetString()!, row.GetProperty("assignment").GetUInt64(),
            row.GetProperty("routedAgoMs").GetInt64(), row.GetProperty("releasePending").GetBoolean());
    }

    static TeamDungeonRoute WaitForTeamDungeonRoute(DisposableSchemaDatabase fixture, int dungeon, long minimumAgeMs = 0)
        => WaitForTeamWorldStatus(fixture, state =>
        {
            TeamDungeonRoute? route = ReadTeamDungeonRoute(state, dungeon);
            return route is { Generation: > 0, ReleasePending: false } && route.AgeMs >= minimumAgeMs ? route : null;
        }, $"team-mission-live-dungeon-route-unavailable-{dungeon}-{minimumAgeMs}",
            TimeSpan.FromSeconds(minimumAgeMs / 1000 + 15));

    static void VerifyTeamDungeonRouteReleased(DisposableSchemaDatabase fixture, TeamAcceptedMission accepted,
        TeamDungeonRoute before, ConnectedEngineProcess host, bool earlyUnload, Action<string, object> record,
        double? earlierPhysicalReleaseMs = null, Stopwatch? releaseObservation = null)
    {
        int dungeon = accepted.Parameters.DungeonPlayfield;
        Require(host.Name == before.Host, "team-mission-dungeon-release-wrong-host");
        bool sawDeferredRelease = earlierPhysicalReleaseMs.HasValue;
        double? physicalReleaseMs = earlierPhysicalReleaseMs;
        var timer = releaseObservation ?? Stopwatch.StartNew();
        var result = WaitForTeamWorldStatus(fixture, state =>
        {
            if (physicalReleaseMs == null && host.HasQuestDungeonRelease(dungeon, accepted.Row.QuestId))
                physicalReleaseMs = timer.Elapsed.TotalMilliseconds;
            TeamDungeonRoute? route = ReadTeamDungeonRoute(state, dungeon);
            if (route != null)
            {
                Require(route.Host == before.Host && route.Generation == before.Generation,
                    "team-mission-terminated-dungeon-got-a-new-route");
                if (route.ReleasePending && route.AgeMs < TeamWorldHandoffSeconds * 1000L)
                    sawDeferredRelease = true;
                return null;
            }
            if (physicalReleaseMs == null)
                return null;
            Require(!state.GetProperty("leases").EnumerateArray().Any(lease =>
                lease.GetProperty("playfield").GetInt32() == dungeon), "team-mission-released-route-had-active-players");
            return "removed";
        }, $"team-mission-physical-release-or-world-removal-timeout-{dungeon}-{before.Generation}",
            TimeSpan.FromSeconds(TeamWorldHandoffSeconds + 15));
        Require(sawDeferredRelease == earlyUnload, earlyUnload
            ? "team-mission-early-unload-did-not-stay-pending-during-handoff-guard"
            : "team-mission-late-unload-unexpectedly-pending-inside-handoff-guard");
        record("team-dungeon-exact-route-release", new
        {
            accepted.Row.QuestId, dungeon, host.Id, host.Port, before.Generation,
            guardSeconds = TeamWorldHandoffSeconds, ageAtAbandonmentMs = before.AgeMs, earlyUnload,
            sawDeferredRelease, physicalReleaseMs, worldRemovalMs = timer.Elapsed.TotalMilliseconds, world = result
        });
    }

    static TeamDungeonRoute ObserveTeamPlayfieldHandoff(TeamMissionClient member, int playfield, int targetPort,
        DisposableSchemaDatabase fixture)
        => WaitForTeamWorldStatus(fixture, state => ReadHeldTeamHandoff(state, member, playfield, targetPort, fixture),
            "team-mission-held-playfield-handoff-not-present-in-world");

    static TeamDungeonRoute? ReadHeldTeamHandoff(JsonElement state, TeamMissionClient member, int playfield,
        int targetPort, DisposableSchemaDatabase fixture)
    {
        string source = member.Port == fixture.ZonePort ? TeamZoneA : TeamZoneB;
        string target = targetPort == fixture.ZonePort ? TeamZoneA : TeamZoneB;
        bool transfer = state.GetProperty("leases").EnumerateArray().Any(lease =>
            lease.GetProperty("character").GetInt32() == member.Owner
            && lease.GetProperty("owner").GetString() == source
            && lease.GetProperty("state").GetString() == "Transferring"
            && lease.GetProperty("target").GetString() == target
            && lease.GetProperty("playfield").GetInt32() == playfield);
        bool ticket = state.GetProperty("tickets").EnumerateArray().Any(entry =>
            entry.GetProperty("character").GetInt32() == member.Owner
            && entry.GetProperty("target").GetString() == target
            && entry.GetProperty("kind").GetString() == "Transfer"
            && entry.GetProperty("expiresInMs").GetInt64() > 0);
        TeamDungeonRoute? route = ReadTeamDungeonRoute(state, playfield);
        return transfer && ticket && route?.Host == target ? route : null;
    }

    static ZoneRedirectionMessage HoldReturningTeamHandoff(TeamMissionClient peer, TeamMissionClient lead,
        TeamAcceptedMission accepted, DisposableSchemaDatabase fixture, GameDataStore gameData, (float X, float Y, float Z) origin)
    {
        var parameters = accepted.Parameters;
        if (TeamPlayfieldPort(fixture, parameters.EntrancePlayfield) != lead.Port)
        {
            var (landing, _, _) = TeamEntranceApproach(gameData, parameters);
            MoveTeamFixture(peer, fixture, parameters.EntrancePlayfield, landing.xf, landing.yf, landing.zf);
            SendChestUse(peer.Wire, new Identity { Type = IdentityType.MissionEntrance, Instance = parameters.EntranceInstance }, peer.Owner);
        }
        else
        {
            var (field, landing) = lead.Port == fixture.ZonePort
                ? (TeamRemotePlayfield, TeamRemoteLanding) : (TeamOriginPlayfield, origin);
            MoveTeamFixture(peer, fixture, field, landing.X, landing.Y, landing.Z);
            peer.Wire.Send(new TextMessage { Message = new ChatMessage { Text = $".tp to TeamF{lead.Owner}" } }, peer.Owner);
        }
        Require(peer.Port != lead.Port, "team-mission-held-reentry-requires-different-zone");
        peer.Wire.Wait<N3TeleportMessage>(message => message.Playfield.Instance == parameters.DungeonPlayfield);
        ZoneRedirectionMessage handoff = peer.Wire.Wait<ZoneRedirectionMessage>();
        Require(handoff.ServerIpAddress.Equals(System.Net.IPAddress.Loopback) && handoff.ServerPort == lead.Port,
            "team-mission-return-issued-wrong-endpoint");
        return handoff;
    }

    static double ObserveTeamReleaseWithHeldHandoff(DisposableSchemaDatabase fixture, TeamAcceptedMission accepted,
        TeamDungeonRoute before, ConnectedEngineProcess host, TeamMissionClient peer, int targetPort,
        Stopwatch releaseObservation, Action<string, object> record)
    {
        int dungeon = accepted.Parameters.DungeonPlayfield;
        TeamDungeonRoute pending = WaitForTeamWorldStatus(fixture, state =>
        {
            TeamDungeonRoute? route = ReadHeldTeamHandoff(state, peer, dungeon, targetPort, fixture);
            return route is { ReleasePending: true } && route.Generation == before.Generation
                && route.AgeMs < TeamWorldHandoffSeconds * 1000L
                && host.HasQuestDungeonRelease(dungeon, accepted.Row.QuestId) ? route : null;
        }, "team-mission-physical-release-did-not-preserve-active-destination-ticket",
            TimeSpan.FromSeconds(TeamWorldHandoffSeconds - 5));
        double physicalReleaseMs = releaseObservation.Elapsed.TotalMilliseconds;
        record("team-dungeon-physical-release-with-active-handoff", new
        {
            accepted.Row.QuestId, dungeon, host.Id, peer.Owner, pending.Host, pending.Generation, pending.AgeMs,
            sourcePort = peer.Port, targetPort, physicalReleaseMs
        });
        return physicalReleaseMs;
    }
}
#endif
