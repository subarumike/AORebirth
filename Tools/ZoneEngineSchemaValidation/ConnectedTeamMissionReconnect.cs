#if MISSION_CHEST_CONNECTED_TESTS
using System.Diagnostics;
using System.Text.Json;
using AORebirth.Database.Domain.Characters;
using AORebirth.Database.Domain.Missions;
using AORebirth.Database.Domain.Quests;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Quests.Dungeons;

static partial class ConnectedAcceptanceSmoke
{
    static void ValidateSoloDungeonReconnect(TeamMissionClient member, Identity terminal, DisposableSchemaDatabase fixture,
        MySqlConnection connection, string password, ConnectedEngineProcess world, ConnectedEngineProcess zoneA,
        ConnectedEngineProcess zoneB, MySqlMissionDao missions, MySqlCharacterQuestDao quests,
        MySqlCharacterPersistenceDao inventory, GameDataStore gameData, Action<string, object> record)
    {
        string[] previous = quests.LoadGeneratedForCharacter(member.Owner).Select(row => row.QuestId).ToArray();
        var offer = SelectTeamOffer(RollTeamOffers(member, terminal, missions, connection, 1, 1, record, grouped: false));
        SendTeamAccept(member, offer);
        var assignment = member.Wire.Wait<QuestFullUpdateMessage>(message =>
            message.Quests.Any(entry => (entry.Flags & 0x100) == 0 && entry.Unknown28 == 1));
        GeneratedQuestRow row = quests.LoadGeneratedForCharacter(member.Owner)
            .Single(candidate => !previous.Contains(candidate.QuestId));
        if (!QuestDungeonParameters.TryParse(row.AcgBuildingGeneratorJson, out var parameters) || parameters.IsTeam)
            throw new FixtureFailure("solo-reconnect-requires-accepted-solo-dungeon");
        int key = quests.LoadKeyQuests(inventory.LoadCarriedItems(member.Owner)
            .Where(item => item.ItemType == (int)IdentityType.MissionKey).Select(item => item.InstanceId).ToArray())
            .Single(link => link.Value == row.QuestId).Key;
        var accepted = new TeamAcceptedMission(row, parameters, assignment.Quests.Single().QuestId);
        var layout = ValidateSharedTeamEntry([member], accepted, fixture, world, zoneA, zoneB, gameData, record);
        ReconnectDungeonInPlace([member], accepted, layout, fixture, password, _ => key, "solo-entry-landing", record);

        member.Wire.Send(new QuestMessage { Identity = member.Character, Action = QuestAction.Delete,
            Mission = accepted.Journal }, member.Owner);
        member.Wire.Wait<QuestMessage>(message => message.Action == QuestAction.Delete && message.Mission == accepted.Journal);
        // Solo journal deletion precedes the dungeon end callback that retires its key.
        Until(() => quests.LoadForCharacter(member.Owner).Single(state => state.QuestId == row.QuestId).State == (int)QuestState.Abandoned
            && quests.LoadKeyQuests([key]).Count == 0
            && inventory.LoadCarriedItems(member.Owner).All(item => item.InstanceId != key),
            "solo-reconnect-fixture-retires-its-own-run");
        FollowTeamDungeonExit(member, fixture, parameters);
        var source = gameData.GetPlayfieldGeometry(TeamOriginPlayfield).Dynels!.Dynels.Single(dynel =>
            dynel.IdentityType == (int)terminal.Type && dynel.IdentityInstance == terminal.Instance);
        MoveTeamFixture(member, fixture, TeamOriginPlayfield, source.Position.X, source.Position.Y, source.Position.Z);
    }

    static void ReconnectDungeonInPlace(TeamMissionClient[] members, TeamAcceptedMission accepted, PlayfieldAnarchyFMessage layout,
        DisposableSchemaDatabase fixture, string password, Func<int, int> keyForOwner, string scenario, Action<string, object> record)
    {
        int dungeon = accepted.Parameters.DungeonPlayfield;
        var before = WaitForTeamDungeonRoute(fixture, dungeon);
        int port = members[0].Port;
        Require(members.All(member => member.Port == port && member.Playfield == dungeon),
            "dungeon-reconnect-requires-resident-participants-" + scenario);
        // Zone arrival can finish before its next presence update reaches World.
        WaitForOwnedTeamLeases(members, fixture);
        VerifyIdleDungeonLeases(members, fixture, dungeon);
        var timer = Stopwatch.StartNew();
        foreach (var member in members)
            member.Dispose();
        WaitForTeamWorldStatus(fixture, state => members.All(member => state.GetProperty("leases").EnumerateArray().Any(lease =>
                lease.GetProperty("character").GetInt32() == member.Owner && lease.GetProperty("linkDead").GetBoolean()
                && lease.GetProperty("playfield").GetInt32() == dungeon))
            ? "all-link-dead" : null, "dungeon-reconnect-did-not-find-all-prior-leases-" + scenario);
        SignInDungeonMembers(members, accepted, layout, fixture, password, keyForOwner);
        VerifyIdleDungeonLeases(members, fixture, dungeon);
        var after = WaitForTeamDungeonRoute(fixture, dungeon);
        Require(members.All(member => member.Port == port) && before.Host == after.Host && before.Generation == after.Generation,
            "resident-dungeon-reconnect-replaced-active-route-" + scenario);
        record("dungeon-reconnect", new
        {
            scenario, accepted.Row.QuestId, dungeon, participants = members.Select(member => member.Owner), port,
            after.Host, after.Generation, style = accepted.Parameters.LayoutPlan?.StyleId,
            floors = accepted.Parameters.LayoutPlan?.FloorCount,
            positions = members.Select(member => new
            {
                member.Owner, x = TeamWireLayout(member, dungeon).CharacterCoordinates.X,
                y = TeamWireLayout(member, dungeon).CharacterCoordinates.Y,
                z = TeamWireLayout(member, dungeon).CharacterCoordinates.Z
            }), elapsedMs = timer.Elapsed.TotalMilliseconds
        });
    }

    static void SignInDungeonMembers(TeamMissionClient[] members, TeamAcceptedMission accepted, PlayfieldAnarchyFMessage layout,
        DisposableSchemaDatabase fixture, string password, Func<int, int> keyForOwner)
    {
        int dungeon = accepted.Parameters.DungeonPlayfield;
        Task.WhenAll(members.Select(member => Task.Run(() =>
        {
            member.SignIn(fixture, password, awaitLoginOnlineClear: false);
            PlayfieldAnarchyFMessage restored = TeamWireLayout(member, dungeon);
            Require(restored.PlayfieldId1 == layout.PlayfieldId1 && restored.PlayfieldId2 == layout.PlayfieldId2
                && restored.GeneratorPayload.SequenceEqual(layout.GeneratorPayload),
                "dungeon-reconnect-preserves-exact-layout-" + member.Owner);
            bool RestoredJournal(QuestFullUpdateMessage update) => update.Quests.Any(entry =>
                entry.QuestId == accepted.Journal && entry.Unknown28 == 0);
            if (!member.Wire.Received.OfType<QuestFullUpdateMessage>().Any(RestoredJournal))
                member.Wire.Wait<QuestFullUpdateMessage>(RestoredJournal);
            FullCharacterMessage player = member.Wire.Received.OfType<FullCharacterMessage>()
                .First(message => message.Identity == member.Character);
            Require(player.InventorySlots.Count(slot => slot.Identity.Instance == keyForOwner(member.Owner)) == 1,
                "dungeon-reconnect-preserves-individual-key-" + member.Owner);
        }))).GetAwaiter().GetResult();
    }

    static void VerifyIdleDungeonLeases(TeamMissionClient[] members, DisposableSchemaDatabase fixture, int dungeon)
    {
        // Send no motion or interaction. A non-local exit changes the World lease to Transferring
        // even though this unattended protocol client does not claim its new ticket.
        Stopwatch? stable = null;
        WaitForTeamWorldStatus(fixture, state =>
        {
            var leases = state.GetProperty("leases").EnumerateArray().ToArray();
            foreach (var member in members)
            {
                JsonElement lease = leases.SingleOrDefault(row => row.GetProperty("character").GetInt32() == member.Owner);
                if (lease.ValueKind == JsonValueKind.Undefined)
                {
                    Require(stable == null, "idle-dungeon-reconnect-lost-resident-lease-" + member.Owner);
                    return null;
                }
                string? leaseState = lease.GetProperty("state").GetString();
                int leasedPlayfield = lease.GetProperty("playfield").GetInt32();
                string? leaseOwner = lease.GetProperty("owner").GetString();
                string expectedOwner = member.Port == fixture.ZonePort ? TeamZoneA : TeamZoneB;
                Require(leasedPlayfield == dungeon && leaseState != "Transferring" && leaseOwner == expectedOwner,
                    $"idle-dungeon-reconnect-left-dungeon-{member.Owner} expectedPlayfield={dungeon} playfield={leasedPlayfield} "
                    + $"expectedOwner={expectedOwner} owner={leaseOwner} state={leaseState}");
                if (leaseState != "InPlay" || lease.GetProperty("linkDead").GetBoolean())
                {
                    Require(stable == null, "idle-dungeon-reconnect-lost-in-play-lease-" + member.Owner);
                    return null;
                }
            }
            stable ??= Stopwatch.StartNew();
            return stable.Elapsed >= TimeSpan.FromSeconds(1) ? "still-resident" : null;
        }, "idle-dungeon-reconnect-did-not-stabilize");
        Require(members.All(member => !member.Wire.Received.OfType<N3TeleportMessage>()
            .Any(message => message.Identity == member.Character && message.GameServerId != 0
                && message.Playfield.Instance != dungeon)), "idle-dungeon-reconnect-issued-exterior-teleport");
    }
}
#endif
