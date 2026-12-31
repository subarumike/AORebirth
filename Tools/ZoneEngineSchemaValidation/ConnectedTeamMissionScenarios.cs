#if MISSION_CHEST_CONNECTED_TESTS
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using AORebirth.Database.Domain.Characters;
using AORebirth.Database.Domain.Missions;
using AORebirth.Database.Domain.Quests;
using AORebirth.Interfaces.Persistence.Characters;
using AORebirth.Interfaces.Persistence.Missions;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Quests.Dungeons;

static partial class ConnectedAcceptanceSmoke
{
    sealed class TeamMissionClient(int owner, ZoneLoginMessage ticket, int port, int playfield) : IDisposable
    {
        public int Owner { get; } = owner;
        public Identity Character => ChestCharacter(Owner);
        public ConnectedWireClient Wire { get; private set; } = EnterTeamTicket(ticket, port);
        public int Port { get; private set; } = port;
        public int Playfield { get; private set; } = playfield;

        public void Follow(ZoneRedirectionMessage redirect, DisposableSchemaDatabase fixture, int playfield,
            bool checkWrongTarget = false, int? expectedEarlyDungeon = null)
        {
            Require(redirect.ServerIpAddress.Equals(IPAddress.Loopback)
                && (redirect.ServerPort == fixture.ZonePort || redirect.ServerPort == fixture.SecondZonePort),
                "team-mission-unowned-redirect");
            Wire.Dispose();
            if (checkWrongTarget)
            {
                Require(Port != redirect.ServerPort, "team-mission-wrong-target-test-requires-cross-zone-route");
                using var wrongEndpoint = new ConnectedWireClient(Port);
                wrongEndpoint.Send(ticket);
                Require(wrongEndpoint.AdmissionRejected(Owner), "team-mission-wrong-target-handoff-must-fail");
                Console.WriteLine($"TEAM_MISSION_WRONG_ZONE_HANDOFF=REFUSED CHARACTER={Owner} WRONG_PORT={Port} ADMITTED_PORT={redirect.ServerPort}");
            }
            Port = redirect.ServerPort;
            Playfield = playfield;
            if (expectedEarlyDungeon is not int dungeon)
            {
                Wire = EnterTeamTicket(ticket, Port);
                return;
            }
            var (stagedWire, early) = EnterTeamStagingTicket(ticket, Port, dungeon);
            Wire = stagedWire;
            if (early != null)
                Follow(early, fixture, dungeon);
        }

        public void Reconnect(DisposableSchemaDatabase fixture, string password)
        {
            Wire.Dispose();
            WaitForTeamWorldStatus(fixture, state => state.GetProperty("leases").EnumerateArray().Any(lease =>
                lease.GetProperty("character").GetInt32() == Owner && lease.GetProperty("linkDead").GetBoolean())
                ? "link-dead" : null, "team-mission-disconnected-before-reconnect");
            int previousPort = Port;
            SignIn(fixture, password, awaitLoginOnlineClear: false);
            Require(Port == previousPort, "team-mission-ordinary-reconnect-owner-changed");
        }

        public void SignIn(DisposableSchemaDatabase fixture, string password, bool awaitLoginOnlineClear = true)
        {
            (ticket, Port) = AuthorizeTeam(fixture, password, Owner, awaitLoginOnlineClear);
            Wire = EnterTeamTicket(ticket, Port);
            var layout = Wire.Received.OfType<PlayfieldAnarchyFMessage>().LastOrDefault()
                ?? throw new FixtureFailure("team-mission-sign-in-playfield-not-observed");
            Playfield = layout.PlayfieldId2.Instance;
        }

        public bool ClaimRetiredDungeonHandoff(ZoneRedirectionMessage redirect, DisposableSchemaDatabase fixture,
            MySqlConnection connection, string password, QuestDungeonParameters parameters)
        {
            int entrancePort = TeamPlayfieldPort(fixture, parameters.EntrancePlayfield);
            if (redirect.ServerPort == entrancePort)
            {
                Follow(redirect, fixture, parameters.EntrancePlayfield);
                return false;
            }

            // The old World ticket still belongs to the exact dungeon host. That host claims
            // it, reads the retired mission and persists the actual outdoor login location.
            Wire.Dispose();
            Require(FixtureSql.Scalar(connection, $"SELECT Playfield FROM characters WHERE Id={Owner}")
                == parameters.DungeonPlayfield, "team-mission-held-handoff-destination-not-persisted");
            using var retiredDestination = new ConnectedWireClient(redirect.ServerPort);
            retiredDestination.Send(ticket);
            Require(retiredDestination.AdmissionRejected(Owner), "team-mission-retired-handoff-must-relocate");
            Until(() => FixtureSql.Scalar(connection, $"SELECT Playfield FROM characters WHERE Id={Owner}")
                == parameters.EntrancePlayfield, "team-mission-valid-retired-handoff-did-not-persist-exterior");
            SignIn(fixture, password);
            Require(Port == entrancePort && Playfield == parameters.EntrancePlayfield,
                "team-mission-retired-handoff-returned-to-wrong-zone");
            return true;
        }

        public void Dispose() => Wire.Dispose();
    }

    sealed record TeamAcceptedMission(GeneratedQuestRow Row, QuestDungeonParameters Parameters, Identity Journal);
    delegate ConnectedEngineProcess RestartTeamZone(int port, Action? afterStop = null);

    static void RunTeamMissionScenarios(DisposableSchemaDatabase fixture, MySqlConnection connection,
        ConnectedEngineProcess world, ConnectedEngineProcess zoneA, ConnectedEngineProcess zoneB,
        string password, Identity terminal, string artifactDirectory, RestartTeamZone restartZone, GameDataStore gameData,
        string scope)
    {
        string evidencePath = Path.Combine(artifactDirectory, "team-mission-scenarios.jsonl");
        using var evidence = new StreamWriter(evidencePath) { AutoFlush = true };
        void Record(string phase, object detail)
        {
            string record = JsonSerializer.Serialize(new { phase, detail });
            evidence.WriteLine(record);
            Console.WriteLine("TEAM_MISSION_EVIDENCE=" + record);
        }

        MySqlMissionDao missions = new(() => fixture.Open());
        MySqlCharacterQuestDao quests = new(() => fixture.Open());
        MySqlCharacterPersistenceDao inventory = new(() => fixture.Open());
        if (scope == "assigned")
        {
            ValidateAssignedRestart(fixture, password, restartZone, quests, Record);
            return;
        }

        TeamMissionClient Authenticate(int id)
        {
            var (ticket, port) = AuthorizeTeam(fixture, password, id);
            int field = TeamInitialPlayfield(id);
            Require(port == (field == TeamRemotePlayfield ? fixture.SecondZonePort : fixture.ZonePort),
                $"team-mission-initial-world-assignment-{id}-{field}-{port}");
            return new TeamMissionClient(id, ticket, port, field);
        }

        var terminalPlacement = gameData.GetPlayfieldGeometry(TeamOriginPlayfield).Dynels!.Dynels.Single(dynel =>
            dynel.IdentityType == (int)terminal.Type && dynel.IdentityInstance == terminal.Instance);
        var origin = (terminalPlacement.Position.X, terminalPlacement.Position.Y, terminalPlacement.Position.Z);
        using var lead = Authenticate(TeamLead);
        using var peer = Authenticate(TeamPeer);
        if (scope == "full")
        {
            ValidateSoloDungeonReconnect(lead, terminal, fixture, connection, password, world, zoneA, zoneB,
                missions, quests, inventory, gameData, Record);
            MoveTeamFixture(lead, fixture, TeamOriginPlayfield, origin.X, origin.Y, origin.Z);
        }
        FormTeam(lead, peer, fixture);
        RecordSplitTeamAcceptanceHosts([lead, peer], fixture, zoneA, zoneB, Record);
        if (scope == "world-loss")
        {
            ValidateTeamAcceptanceAfterWorldLoss(lead, peer, terminal, fixture, connection, world, missions, quests, inventory, Record);
            peer.Dispose();
            lead.Dispose();
            Record("team-connections-closed", new { authenticatedCharacters = 2, maximumSimultaneous = 2 });
            return;
        }

        if (scope == "full")
        {
            RollTeamOffers(lead, terminal, missions, connection, 1, 1, Record);
            TeamAcceptedMission pair = AcceptConnectedTeam([lead, peer],
                SelectTeamOffer(RollTeamOffers(lead, terminal, missions, connection, 2, 2, Record)), missions, quests, inventory, Record);
            PlayfieldAnarchyFMessage pairLayout = ValidateSharedTeamEntry([lead, peer], pair, fixture, world, zoneA, zoneB, gameData, Record);
            ReconnectDungeonInPlace([lead, peer], pair, pairLayout, fixture, password,
                owner => pair.Parameters.TeamRoster!.KeyFor(owner), "pair-entry-landing", Record);
            ZoneRedirectionMessage heldDungeonTicket = HoldReturningTeamHandoff(peer, lead, pair, fixture, gameData, origin);
            TeamDungeonRoute pairRoute = ObserveTeamPlayfieldHandoff(peer, pair.Parameters.DungeonPlayfield,
                heldDungeonTicket.ServerPort, fixture);
            ConnectedEngineProcess pairHost = pairRoute.Host == TeamZoneA ? zoneA : zoneB;
            var releaseObservation = Stopwatch.StartNew();
            AbandonConnectedTeam(lead, [lead, peer], pair, quests, inventory, Record, transferringOwner: peer.Owner);
            FollowTeamDungeonExit(lead, fixture, pair.Parameters);
            double physicalReleaseMs = ObserveTeamReleaseWithHeldHandoff(fixture, pair, pairRoute, pairHost, peer,
                heldDungeonTicket.ServerPort, releaseObservation, Record);
            bool freshPeerLease = peer.ClaimRetiredDungeonHandoff(heldDungeonTicket, fixture, connection, password, pair.Parameters);
            WaitForOwnedTeamLeases([lead, peer], fixture);
            Require(!peer.Wire.Received.OfType<PlayfieldAnarchyFMessage>().Any(
                message => message.PlayfieldId2.Instance == pair.Parameters.DungeonPlayfield),
                "team-mission-held-handoff-resurrected-retired-dungeon");
            Record("team-dungeon-claimed-held-handoff-relocated", new { pair.Row.QuestId, peer.Owner, peer.Port, peer.Playfield });
            // Wait out the routing guard at the terminal; the random entrance can have hostile spawns.
            foreach (TeamMissionClient participant in new[] { lead, peer })
                MoveTeamFixture(participant, fixture, TeamOriginPlayfield, origin.X, origin.Y, origin.Z);
            WaitForOwnedTeamLeases([lead, peer], fixture);
            VerifyTeamDungeonRouteReleased(fixture, pair, pairRoute, pairHost, earlyUnload: true, Record,
                earlierPhysicalReleaseMs: physicalReleaseMs, releaseObservation: releaseObservation);
            var (retiredEntrance, _, _) = TeamEntranceApproach(gameData, pair.Parameters);
            foreach (TeamMissionClient participant in new[] { lead, peer })
            {
                MoveTeamFixture(participant, fixture, pair.Parameters.EntrancePlayfield,
                    retiredEntrance.xf, retiredEntrance.yf, retiredEntrance.zf);
                VerifyEndedTeamEntrance(participant, pair, fixture, Record);
            }
            MoveTeamFixture(lead, fixture, TeamOriginPlayfield, origin.X, origin.Y, origin.Z);
            MoveTeamFixture(peer, fixture, TeamRemotePlayfield, TeamRemoteLanding.X, TeamRemoteLanding.Y, TeamRemoteLanding.Z);
            // A failed dungeon login that relocated to another instance released the old World
            // lease. World removes the departed member, as on logout, before this next roll.
            if (freshPeerLease)
                FormTeam(lead, peer, fixture);

            using (var full = Authenticate(TeamOutsider))
            {
                GeneratedMissionOffer blocked = SelectTeamOffer(RollTeamOffers(lead, terminal, missions, connection, 2, 2, Record));
                FormTeam(lead, full, fixture);
                Require(full.Port == fixture.SecondZonePort && lead.Port == fixture.ZonePort,
                    "team-mission-inventory-capacity-negative-must-use-remote-member");
                VerifyConnectedTeamRefusal(lead, [lead, peer, full], blocked, missions, quests, inventory,
                    "A teammate has no room for the mission items.", "roster-changed-to-full-inventory-member-acceptance-refused", Record);
                full.Wire.Send(new CharacterActionMessage { Identity = full.Character, Action = CharacterActionType.LeaveTeam }, full.Owner);
                lead.Wire.Wait<CharacterActionMessage>(message => message.Action == CharacterActionType.TeamMemberLeft
                    && message.Target == full.Character);
                ChestLogout(full.Wire, connection, full.Owner);
                TeamAcceptedMission retried = AcceptConnectedTeam([lead, peer], blocked, missions, quests, inventory, Record);
                Record("remote-capacity-refusal-same-offer-retry", new { offer = blocked.OfferInstance, retried.Row.QuestId });
                AbandonConnectedTeam(lead, [lead, peer], retried, quests, inventory, Record);
            }

            using var third = Authenticate(TeamThird);
            using var fourth = Authenticate(TeamFourth);
            FormTeam(lead, third, fixture);
            FormTeam(lead, fourth, fixture);

            var secondHostExterior = (Field: TeamRemotePlayfield, TeamRemoteLanding.X, TeamRemoteLanding.Y, TeamRemoteLanding.Z);
            MoveTeamFixture(peer, fixture, secondHostExterior.Field, secondHostExterior.X, secondHostExterior.Y, secondHostExterior.Z);
            WaitForOwnedTeamLeases([lead, peer, third, fourth], fixture);

            GeneratedMissionOffer cross = SelectTeamOffer(RollTeamOffers(lead, terminal, missions, connection, 2, 4, Record, repairProfile: true));
            ZoneRedirectionMessage? transfer = BeginTeamFixtureMovement(fourth, secondHostExterior.Field, secondHostExterior.X,
                secondHostExterior.Y, secondHostExterior.Z);
            if (transfer == null || transfer.ServerPort != fixture.SecondZonePort)
                throw new FixtureFailure("team-mission-preaccept-transfer-did-not-target-second-zone");
            ObserveTeamPlayfieldHandoff(fourth, secondHostExterior.Field, transfer.ServerPort, fixture);
            VerifyConnectedTeamRefusal(lead, [lead, peer, third, fourth], cross, missions, quests, inventory,
                "a teammate is no longer eligible", "transferring-member-acceptance-refused", Record);
            fourth.Follow(transfer, fixture, secondHostExterior.Field, checkWrongTarget: true);
            WaitForOwnedTeamLeases([lead, peer, third, fourth], fixture);
            fourth.Wire.Dispose();
            WaitForTeamWorldStatus(fixture, state => state.GetProperty("leases").EnumerateArray().Any(lease =>
                    lease.GetProperty("character").GetInt32() == fourth.Owner && lease.GetProperty("linkDead").GetBoolean())
                ? "link-dead" : null, "team-mission-preaccept-disconnect-did-not-reach-world");
            VerifyConnectedTeamRefusal(lead, [lead, peer, third, fourth], cross, missions, quests, inventory,
                "a teammate is no longer eligible", "disconnected-remote-member-acceptance-refused", Record);
            fourth.Reconnect(fixture, password);
            RecordSplitTeamAcceptanceHosts([lead, peer, third, fourth], fixture, zoneA, zoneB, Record);
            TeamAcceptedMission group = AcceptConnectedTeam([lead, peer, third, fourth], cross, missions, quests, inventory, Record);
            PlayfieldAnarchyFMessage groupLayout = ValidateSharedTeamEntry([lead, peer, third, fourth], group, fixture, world, zoneA, zoneB, gameData, Record);
            ReconnectDungeonInPlace([lead, peer, third, fourth], group, groupLayout, fixture, password,
                owner => group.Parameters.TeamRoster!.KeyFor(owner), "four-entry-landing", Record);
            if (group.Parameters.MissionType == 3 && group.Parameters.ObjectiveTool != null && group.Parameters.ObjectiveItem != null)
            {
                // Exercise the same accepted roster's cleanup while one companion remains
                // connected to the other Zone and is outside the mission.
                if (lead.Port == fixture.SecondZonePort)
                    MoveTeamFixture(fourth, fixture, TeamOriginPlayfield, origin.X, origin.Y, origin.Z);
                else
                    MoveTeamFixture(fourth, fixture, secondHostExterior.Field, secondHostExterior.X,
                        secondHostExterior.Y, secondHostExterior.Z);
                Require(fourth.Port != lead.Port && fourth.Playfield != group.Parameters.DungeonPlayfield,
                    "team-mission-remote-companion-repair-cleanup-fixture");
                Record("team-completion-companion-outside", new { fourth.Owner, fourth.Port, fourth.Playfield, dungeonPort = lead.Port });
            }
            if (!TryCompleteConnectedTeam(lead, [lead, peer, third, fourth], group, quests, inventory, Record))
            {
                AbandonConnectedTeam(lead, [lead, peer, third, fourth], group, quests, inventory, Record);
                foreach (TeamMissionClient participant in new[] { lead, peer, third, fourth })
                    FollowTeamDungeonExit(participant, fixture, group.Parameters);
            }
            else
            {
                // A completed dungeon remains accessible to its existing occupants until they leave.
                foreach (TeamMissionClient participant in new[] { lead, peer, third, fourth })
                    MoveTeamFixture(participant, fixture, group.Parameters.EntrancePlayfield, group.Parameters.EntranceX,
                        group.Parameters.EntranceY, group.Parameters.EntranceZ);
            }
            VerifyEndedTeamEntrance(lead, group, fixture, Record);
            foreach (TeamMissionClient participant in new[] { fourth, third })
                ChestLogout(participant.Wire, connection, participant.Owner);

            WaitForTeamMemberCount(lead, 2);
            foreach (TeamMissionClient participant in new[] { lead, peer })
                MoveTeamFixture(participant, fixture, TeamOriginPlayfield, origin.X, origin.Y, origin.Z);
            ValidateConnectedSecondaryObjectives(lead, peer, terminal, fixture, connection, world, zoneA, zoneB, gameData,
                missions, quests, inventory, Record);
            TeamAcceptedMission expiry = AcceptConnectedTeam([lead, peer],
                SelectTeamOffer(RollTeamOffers(lead, terminal, missions, connection, 2, 2, Record)), missions, quests, inventory, Record);
            ValidateSharedTeamEntry([lead, peer], expiry, fixture, world, zoneA, zoneB, gameData, Record);
            ExpireConnectedTeam([lead, peer], expiry, connection, quests, inventory, Record);
            foreach (TeamMissionClient participant in new[] { lead, peer })
            {
                FollowTeamDungeonExit(participant, fixture, expiry.Parameters);
                MoveTeamFixture(participant, fixture, TeamOriginPlayfield, origin.X, origin.Y, origin.Z);
            }
            ValidateConnectedTeamKills(lead, peer, terminal, fixture, connection, password, world, zoneA, zoneB, gameData,
                missions, quests, inventory, Record);
        }
        TeamAcceptedMission recovery = AcceptConnectedTeam([lead, peer],
            SelectTeamOffer(RollTeamOffers(lead, terminal, missions, connection, 2, 2, Record)), missions, quests, inventory, Record);
        var door = SelectTeamInteriorDoor(recovery, gameData);
        PlayfieldAnarchyFMessage beforeHostLoss = ValidateSharedTeamEntry([lead, peer], recovery, fixture, world, zoneA, zoneB, gameData, Record);
        VerifySharedTeamChest(lead, peer, recovery, missions, inventory, Record);
        foreach (TeamMissionClient member in new[] { lead, peer })
            MoveToTeamObjective(member, door.Standing.xf, door.Standing.yf, door.Standing.zf);
        ObserveTeamInteriorDoor([lead, peer], recovery, door, "before-restart", Record);
        ReconnectDungeonInPlace([lead, peer], recovery, beforeHostLoss, fixture, password,
            owner => recovery.Parameters.TeamRoster!.KeyFor(owner), "pair-interior", Record);
        VerifyTeamInteriorPositions([lead, peer], recovery, door, "warm-reconnect", Record);
        ConnectedEngineProcess recoveredHost = RecoverConnectedDungeon([lead, peer], recovery, beforeHostLoss, fixture, connection, password, restartZone,
            zoneA, zoneB, missions, quests, inventory, Record);
        VerifyTeamInteriorPositions([lead, peer], recovery, door, "cold-reconstruction", Record);
        ObserveTeamInteriorDoor([lead, peer], recovery, door, "after-restart", Record);
        TeamDungeonRoute lateRoute = WaitForTeamDungeonRoute(fixture, recovery.Parameters.DungeonPlayfield,
            minimumAgeMs: TeamWorldHandoffSeconds * 1000L);
        WaitForOwnedTeamLeases([lead, peer], fixture);
        AbandonConnectedTeam(lead, [lead, peer], recovery, quests, inventory, Record);
        foreach (TeamMissionClient participant in new[] { peer, lead })
            FollowTeamDungeonExit(participant, fixture, recovery.Parameters);
        VerifyTeamDungeonRouteReleased(fixture, recovery, lateRoute, recoveredHost, earlyUnload: false, Record);
        foreach (TeamMissionClient participant in new[] { peer, lead })
        {
            VerifyEndedTeamEntrance(participant, recovery, fixture, Record);
        }
        MoveTeamFixture(lead, fixture, TeamOriginPlayfield, origin.X, origin.Y, origin.Z);
        MoveTeamFixture(peer, fixture, TeamRemotePlayfield, TeamRemoteLanding.X, TeamRemoteLanding.Y, TeamRemoteLanding.Z);
        FormTeam(lead, peer, fixture);
        ValidateTeamCrashBeforePublication(lead, peer, terminal, fixture, connection, password, restartZone, missions, quests,
            inventory, Record);
        FormTeam(lead, peer, fixture);
        ValidateTeamAcceptanceAfterWorldLoss(lead, peer, terminal, fixture, connection, world, missions, quests, inventory, Record);
        peer.Dispose();
        lead.Dispose();
        Record("team-connections-closed", new
        {
            authenticatedCharacters = scope == "full" ? 5 : 2,
            maximumSimultaneous = scope == "full" ? 4 : 2
        });
    }

    static void WaitForOwnedTeamLeases(TeamMissionClient[] participants, DisposableSchemaDatabase fixture)
    {
        // Login claims precede the hydrated character card. World rejects invitations whose target
        // has no level yet. Its lease gets the real name and level in the same presence update.
        WaitForTeamWorldStatus(fixture, state => participants.All(member => state.GetProperty("leases").EnumerateArray()
            .Any(lease => lease.GetProperty("character").GetInt32() == member.Owner
                && lease.GetProperty("name").GetString() == $"TeamF{member.Owner}"
                && lease.GetProperty("owner").GetString() == (member.Port == fixture.ZonePort ? TeamZoneA : TeamZoneB)
                && lease.GetProperty("state").GetString() == "InPlay"
                && !lease.GetProperty("linkDead").GetBoolean()
                && lease.GetProperty("playfield").GetInt32() == member.Playfield))
            ? "hydrated-world-cards" : null, "team-mission-world-presence-not-ready");
    }

    static void RecordSplitTeamAcceptanceHosts(TeamMissionClient[] participants, DisposableSchemaDatabase fixture,
        ConnectedEngineProcess zoneA, ConnectedEngineProcess zoneB, Action<string, object> record)
    {
        WaitForOwnedTeamLeases(participants, fixture);
        Require(zoneA.Id != zoneB.Id && participants.Count(member => member.Port == fixture.ZonePort) == participants.Length / 2
            && participants.Count(member => member.Port == fixture.SecondZonePort) == participants.Length / 2,
            "team-mission-acceptance-not-split-evenly-between-two-live-zone-processes");
        record("split-team-acceptance-hosts", new
        {
            count = participants.Length,
            participants = participants.Select(member => new
            {
                member.Owner, member.Port, member.Playfield,
                zonePid = member.Port == fixture.ZonePort ? zoneA.Id : zoneB.Id,
                worldOwner = member.Port == fixture.ZonePort ? TeamZoneA : TeamZoneB
            })
        });
    }

    static void ValidateAssignedRestart(DisposableSchemaDatabase fixture, string password, RestartTeamZone restartZone,
        MySqlCharacterQuestDao quests, Action<string, object> record)
    {
        TeamMissionClient Login(int id)
        {
            var (ticket, port) = AuthorizeTeam(fixture, password, id);
            return new TeamMissionClient(id, ticket, port, AssignedOrigin);
        }
        using var lead = Login(TeamLead);
        using var peer = Login(TeamPeer);
        FormTeam(lead, peer, fixture);
        record("assigned-team", new { lead.Port, gm = 0 });
        var recruiter = lead.Wire.Received.OfType<SimpleCharFullUpdateMessage>().FirstOrDefault(n => n.Name == "Unicorn Recruiter")
            ?? lead.Wire.Wait<SimpleCharFullUpdateMessage>(n => n.Name == "Unicorn Recruiter");
        lead.Wire.Send(new KnuBotOpenChatWindowMessage { Identity = lead.Character, Target = recruiter.Identity }, lead.Owner);
        foreach (int count in new[] { 2, 4 })
        {
            lead.Wire.Wait<KnuBotAnswerListMessage>(m => m.Target == recruiter.Identity && m.DialogOptions.Length == count);
            lead.Wire.Send(new KnuBotAnswerMessage { Identity = lead.Character, Target = recruiter.Identity, Answer = 0 }, lead.Owner);
        }
        var journal = lead.Wire.Wait<QuestFullUpdateMessage>(m => m.Quests.Length == 1).Quests.Single().QuestId;
        bool Same(QuestFullUpdateMessage m) => m.Quests.Any(q => q.QuestId == journal);
        peer.Wire.Wait<QuestFullUpdateMessage>(Same);
        var row = quests.LoadGeneratedForCharacter(TeamLead).Single();
        var selected = JsonSerializer.Deserialize<QuestTemplate>(row.DefinitionJson, QuestTemplate.JsonOptions)?.TeamSelection;
        Require(selected?.Dungeon != null && selected.CharacterIds.Order().SequenceEqual(new[] { TeamLead, TeamPeer }),
            "assigned-team-journal-binding");
        record("assigned-accepted", new { row.QuestId, selected!.Dungeon!.Playfield, selected.Dungeon.Seed });
        var replacement = restartZone(lead.Port);
        WaitForTeamWorldStatus(fixture, state => state.GetProperty("leases").EnumerateArray().Any(lease =>
            lease.GetProperty("character").GetInt32() is TeamLead or TeamPeer)
            ? null : "released", "assigned-stale-team-lease");
        foreach (var member in new[] { lead, peer })
        {
            member.Dispose();
            member.SignIn(fixture, password, awaitLoginOnlineClear: false);
            if (!member.Wire.Received.OfType<QuestFullUpdateMessage>().Any(Same))
                member.Wire.Wait<QuestFullUpdateMessage>(Same);
            var restored = quests.LoadGeneratedForCharacter(member.Owner).Single();
            Require(row.QuestId == restored.QuestId && row.DefinitionJson == restored.DefinitionJson,
                "assigned-restart-changed-definition");
        }
        record("assigned-restart", new { replacement.Id, row.QuestId });
        lead.Wire.Send(new QuestMessage { Identity = lead.Character, Action = QuestAction.Delete, Mission = journal }, lead.Owner);
        foreach (var member in new[] { lead, peer })
        {
            member.Wire.Wait<QuestMessage>(m => m.Action == QuestAction.Delete && m.Mission == journal);
            Require(quests.LoadForCharacter(member.Owner).Single(q => q.QuestId == row.QuestId).State == (int)QuestState.Abandoned,
                "assigned-journal-retirement");
        }
        record("assigned-closed", new { row.QuestId });
    }

    static void FormTeam(TeamMissionClient lead, TeamMissionClient joining, DisposableSchemaDatabase fixture)
    {
        WaitForOwnedTeamLeases([lead, joining], fixture);
        lead.Wire.Send(new CharacterActionMessage
        {
            Identity = lead.Character,
            Action = CharacterActionType.TeamRequestInvite,
            Target = joining.Character
        }, lead.Owner);
        try
        {
            joining.Wire.Wait<CharacterActionMessage>(message => message.Action == CharacterActionType.TeamRequestInvite
                && message.Target == lead.Character);
        }
        catch (FixtureFailure failure)
        {
            try
            {
                ChatTextMessage refusal = lead.Wire.Wait<ChatTextMessage>(message =>
                    message.Text.Contains("team", StringComparison.OrdinalIgnoreCase)
                    || message.Text.Contains("level", StringComparison.OrdinalIgnoreCase));
                Console.WriteLine($"TEAM_MISSION_FORMATION_REFUSAL INVITER={lead.Owner} INVITEE={joining.Owner} TEXT={refusal.Text}");
            }
            catch (FixtureFailure)
            {
                Console.WriteLine($"TEAM_MISSION_FORMATION_REFUSAL INVITER={lead.Owner} INVITEE={joining.Owner} TEXT=unobserved");
            }
            throw new FixtureFailure($"team-mission-invite-unobserved-{lead.Owner}-{joining.Owner}-{failure.Message}");
        }
        joining.Wire.Send(new CharacterActionMessage
        {
            Identity = joining.Character,
            Action = CharacterActionType.TeamRequestReply,
            Target = lead.Character,
            Parameter2 = 1
        }, joining.Owner);
        lead.Wire.Wait<TeamMemberMessage>(message => message.Member == joining.Character);
        joining.Wire.Wait<TeamMemberMessage>(message => message.Member == lead.Character);
    }

    static GeneratedMissionOffer[] RollTeamOffers(TeamMissionClient lead, Identity terminal, MySqlMissionDao missions,
        MySqlConnection connection,
        byte requestedMode, int rewardChoices, Action<string, object> record, bool repairProfile = false, bool grouped = true)
    {
        const int capturedModeOffset = 41;
        const int capturedTeamFlag = 0x100;
        // The existing level-60 evidence cohort at detent 1 and semantic slider -100 for
        // Good/Bad, Order/Chaos and Money/Experience includes three Repair Machine offers.
        byte opposedSlider = repairProfile ? unchecked((byte)-100) : (byte)0;
        int expectedMissionQuality = repairProfile ? 42 : 60;
        var request = new QuestAlternativeMessage
        {
            Identity = lead.Character, VersionId = 4, MissionTerminalIdentity = terminal,
            LevelSlider = repairProfile ? (byte)1 : (byte)6,
            GoodBadSlider = opposedSlider, OrderChaosSlider = opposedSlider, OpenHiddenSlider = 0,
            PhysicalMysticalSlider = 0, HeadOnStealthSlider = 0, MoneyExperienceSlider = opposedSlider,
            Unknown5 = requestedMode, QuestInfos = []
        };
        lead.Wire.Send(request, lead.Owner);
        MessageBody reply = lead.Wire.Wait<MessageBody>(message => message is QuestAlternativeMessage
            || message is ChatTextMessage feedback && (feedback.Text.Contains("No credits were deducted", StringComparison.Ordinal)
                || feedback.Text.Contains("mission roll was not committed", StringComparison.Ordinal)
                || feedback.Text.Contains("mission terminal could not issue", StringComparison.Ordinal)));
        if (reply is ChatTextMessage refusal)
            throw new FixtureFailure("team-mission-terminal-roll-refused-" + refusal.Text);
        var response = (QuestAlternativeMessage)reply;
        byte[] sent = lead.Wire.LastMissionRollRequest;
        byte[] raw = lead.Wire.Packets[^1];
        byte expectedResponseMode = requestedMode == 2 ? (byte)2 : (byte)3;
        Require(sent.Length > capturedModeOffset && sent[capturedModeOffset] == requestedMode
            && raw.Length > capturedModeOffset && raw[capturedModeOffset] == expectedResponseMode
            && response.Unknown5 == expectedResponseMode, "team-mission-captured-selector-byte-41");
        Require(response.Identity == lead.Character && response.MissionTerminalIdentity == terminal
            && response.QuestInfos.Length == 5 && response.QuestInfos.All(info =>
                (info.Unknown4 & capturedTeamFlag) == (requestedMode == 2 ? capturedTeamFlag : 0)
                && info.Quality == expectedMissionQuality && info.ItemRewards.Length == rewardChoices),
            "team-mission-offer-count-flags-quality-rewards");
        // The October 11 (51/54) and October 28 (58/62) raw responses echo the level
        // detent. Bytes 31 through 36 are response metadata, not request slider echoes.
        if (requestedMode == 2)
            Require(response.LevelSlider == request.LevelSlider && raw[30] == sent[30],
                "team-mission-captured-level-detent-echo");
        GeneratedMissionOffer[] rows = missions.ReadOffers(lead.Owner)
            .Where(value => value.State == GeneratedMissionState.Offered).OrderBy(value => value.OfferIndex).ToArray();
        Require(rows.Length == 5 && rows.Select(value => value.OfferInstance)
            .SequenceEqual(response.QuestInfos.Select(value => value.QuestIdentity.Instance)),
            "team-mission-offers-on-wire-match-current-dao");
        using (var command = new MySqlCommand(
            "SELECT LevelSlider,GoodBadSlider,OrderChaosSlider,OpenHiddenSlider,PhysicalMysticalSlider,HeadOnStealthSlider,MoneyExperienceSlider "
            + "FROM generatedmissionbatches WHERE OwnerId=@owner AND BatchIdentity=@batch", connection))
        {
            command.Parameters.AddWithValue("@owner", lead.Owner);
            command.Parameters.AddWithValue("@batch", rows[0].BatchIdentity);
            using var sliders = command.ExecuteReader();
            int expectedOpposed = unchecked((sbyte)opposedSlider);
            Require(sliders.Read() && sliders.GetInt32(0) == request.LevelSlider
                && sliders.GetInt32(1) == expectedOpposed && sliders.GetInt32(2) == expectedOpposed
                && sliders.GetInt32(3) == 0 && sliders.GetInt32(4) == 0 && sliders.GetInt32(5) == 0
                && sliders.GetInt32(6) == expectedOpposed && !sliders.Read(),
                "team-mission-durable-request-slider-projection");
        }
        record(requestedMode == 2 ? "team-roll" : grouped ? "grouped-solo-roll" : "solo-roll", new
        {
            requestSha256 = Convert.ToHexStringLower(SHA256.HashData(sent)),
            responseSha256 = Convert.ToHexStringLower(SHA256.HashData(raw)),
            requestByte41 = sent[capturedModeOffset], responseByte41 = raw[capturedModeOffset],
            requestLevelDetent = sent[30], responseLevelDetent = raw[30],
            requestSliderBytes = Convert.ToHexString(sent.AsSpan(31, 6)),
            responseMetadataBytes = Convert.ToHexString(raw.AsSpan(31, 6)),
            offers = response.QuestInfos.Select(info => new
            {
                id = info.QuestIdentity.Instance, flags = info.Unknown4, info.Quality, rewards = info.ItemRewards.Length
            })
        });
        return rows;
    }

    static GeneratedMissionOffer SelectTeamOffer(IEnumerable<GeneratedMissionOffer> offers)
        => offers.OrderBy(offer => offer.MissionType == 3 ? 0 : offer.MissionType == 2 ? 1 : 2).First();

    static void SendTeamAccept(TeamMissionClient client, GeneratedMissionOffer offer)
        => client.Wire.Send(new CreateQuestMessage { Identity = client.Character,
            QuestIdentity = new Identity { Type = (IdentityType)offer.OfferType, Instance = offer.OfferInstance } }, client.Owner);

    static string TeamMissionDbSnapshot(IEnumerable<TeamMissionClient> members, MySqlCharacterQuestDao quests,
        MySqlCharacterPersistenceDao inventory)
        => JsonSerializer.Serialize(members.Select(member => new
        {
            member.Owner,
            Quests = quests.LoadForCharacter(member.Owner),
            Generated = quests.LoadGeneratedForCharacter(member.Owner),
            Items = inventory.LoadCarriedItems(member.Owner).OrderBy(item => item.InstanceId)
        }));

    static void VerifyConnectedTeamRefusal(TeamMissionClient lead, TeamMissionClient[] members, GeneratedMissionOffer offer,
        MySqlMissionDao missions, MySqlCharacterQuestDao quests, MySqlCharacterPersistenceDao inventory, string reason,
        string phase, Action<string, object> record)
    {
        string before = TeamMissionDbSnapshot(members, quests, inventory);
        SendTeamAccept(lead, offer);
        ChatTextMessage refusal = lead.Wire.Wait<ChatTextMessage>(message =>
            message.Text.Contains(reason, StringComparison.Ordinal));
        Require(before == TeamMissionDbSnapshot(members, quests, inventory)
            && missions.ReadCurrentOffer(lead.Owner, offer.OfferType, offer.OfferInstance, DateTime.UtcNow.Ticks) != null,
            "team-mission-cross-zone-stable-dao-and-available-offer");
        record(phase, new { offer = offer.OfferInstance, refusal.Text,
            ports = members.Select(member => member.Port), unchangedDao = true });
    }

    static TeamAcceptedMission AcceptConnectedTeam(TeamMissionClient[] members, GeneratedMissionOffer offer,
        MySqlMissionDao missions, MySqlCharacterQuestDao quests, MySqlCharacterPersistenceDao inventory, Action<string, object> record)
    {
        var lead = members[0];
        var marks = members.ToDictionary(member => member.Owner, member => member.Wire.Received.Count);
        string[] prior = quests.LoadGeneratedForCharacter(lead.Owner).Select(row => row.QuestId).ToArray();
        long allocatedBefore = GC.GetTotalAllocatedBytes();
        var timer = Stopwatch.StartNew();
        SendTeamAccept(lead, offer);
        SendTeamAccept(lead, offer);
        SendTeamAccept(members[1], offer);
        var deliveries = Task.WhenAll(members.Select(member => Task.Run(() =>
        {
            var keys = new Dictionary<int, double>();
            MessageBody journal = member.Wire.Wait<MessageBody>(message =>
            {
                if (message is SimpleItemFullUpdateMessage key && key.Identity.Type == IdentityType.MissionKey)
                    keys.TryAdd(key.Identity.Instance, timer.Elapsed.TotalMilliseconds);
                return message is QuestFullUpdateMessage update && update.Quests.Any(quest =>
                    (quest.Flags & 0x100) != 0 && quest.Unknown28 == 1);
            });
            return (member.Owner, Journal: (QuestFullUpdateMessage)journal, Keys: keys, JournalMs: timer.Elapsed.TotalMilliseconds);
        }))).GetAwaiter().GetResult().ToDictionary(delivery => delivery.Owner);
        timer.Stop();
        long testClientAllocatedBytes = GC.GetTotalAllocatedBytes() - allocatedBefore;
        string[] newQuestIds = quests.LoadGeneratedForCharacter(lead.Owner).Select(row => row.QuestId).Except(prior).ToArray();
        Require(newQuestIds.Length == 1, "team-mission-single-shared-generated-row");
        GeneratedQuestRow? row = quests.LoadGenerated(newQuestIds[0]);
        if (row == null || !QuestDungeonParameters.TryParse(row.AcgBuildingGeneratorJson, out QuestDungeonParameters parameters)
            || parameters.TeamRoster is not { IsValid: true } roster)
            throw new FixtureFailure("team-mission-valid-frozen-roster");
        Require(row.OwnerId == lead.Owner && parameters.IsTeam
            && roster.AcceptingCharacterId == lead.Owner && roster.CharacterIds.Order().SequenceEqual(members.Select(m => m.Owner).Order())
            && parameters.Quality == offer.Quality && parameters.MissionType == offer.MissionType && parameters.LayoutPlan != null,
            "team-mission-frozen-accepting-participants-offer-policy-and-layout");
        Require(missions.ReadCurrentOffer(lead.Owner, offer.OfferType, offer.OfferInstance, DateTime.UtcNow.Ticks) == null,
            "team-mission-offer-still-available-after-commit");
        if (!GeneratedMissionWire.TryReadTeamRewardChoices(offer, out QuestItemShort[] offeredItems))
            throw new FixtureFailure("team-mission-server-generated-reward-choices");
        var expectedRewards = offeredItems.Select(item => (item.LowId, item.HighId, item.Quality)).ToArray();
        var frozenReward = JsonSerializer.Deserialize<QuestTemplate>(row.DefinitionJson, QuestTemplate.JsonOptions)
            ?.Reward?.Records?.SingleOrDefault()?.SingleOrDefault();
        Require(frozenReward?.HighId is int highId && (frozenReward.Id, highId, frozenReward.Quality) == expectedRewards[0],
            "team-mission-configured-reward-frozen-in-dao");

        IDictionary<int, string> links = quests.LoadKeyQuests(roster.KeyInstanceIds);
        Identity journal = deliveries[lead.Owner].Journal.Quests.Single().QuestId;
        foreach (TeamMissionClient member in members)
        {
            int keyId = roster.KeyFor(member.Owner);
            CharacterQuestRow assignment = quests.LoadForCharacter(member.Owner).Single(value => value.QuestId == row.QuestId);
            PersistedItemData item = inventory.LoadCarriedItems(member.Owner).Single(value => value.InstanceId == keyId);
            Require(assignment.State == (int)QuestState.Active && assignment.Progress == 0
                && links.TryGetValue(keyId, out string? keyLink) && keyLink == row.QuestId
                && item.ContainerInstance == member.Owner && item.ItemType == (int)IdentityType.MissionKey
                && item.LowId == 28577 && item.HighId == 28577 && item.Quality == 1
                && quests.LoadGeneratedForCharacter(member.Owner).Count(value => value.QuestId == row.QuestId) == 1,
                "team-mission-individual-durable-assignment-and-key-ownership");
            var delivery = deliveries[member.Owner];
            Quest entry = delivery.Journal.Quests.Single();
            Require(entry.MissionItemData.Select(item => (item.LowId, item.HighId, item.Ql)).SequenceEqual(expectedRewards),
                "team-mission-journal-preserves-server-generated-reward-order");
            Require(entry.QuestId == journal && entry.Flags == 0x102 && entry.Unknown27 == 2
                && entry.PlayerIds.All(id => id.Type == IdentityType.CanbeAffected)
                && entry.PlayerIds.Select(id => id.Instance).SequenceEqual(roster.CharacterIds)
                && entry.PlayerIds2.SequenceEqual(entry.PlayerIds)
                && entry.UnknownId3.Type == IdentityType.AcgBuildingGenerator
                && entry.UnknownId3.Instance == parameters.DungeonPlayfield,
                "team-mission-captured-journal-roster-version");
            var packets = member.Wire.Received.Skip(marks[member.Owner]).ToList();
            int localKey = packets.FindIndex(message => message is SimpleItemFullUpdateMessage update && update.Identity.Instance == keyId);
            int moved = packets.FindIndex(localKey < 0 ? 0 : localKey + 1, message => message is ContainerAddItemMessage add
                && add.Identity == member.Character && add.SourceContainer.Type == IdentityType.OverflowWindow
                && add.Target.Type == IdentityType.OverflowWindow && add.Target.Instance == member.Owner && add.TargetPlacement == 0x6F);
            int journalIndex = packets.IndexOf(delivery.Journal);
            Require(localKey >= 0 && moved == localKey + 1 && moved < journalIndex,
                "team-mission-captured-owned-key-before-overflow-add-and-journal");
            foreach (int participant in roster.CharacterIds)
            {
                int instance = roster.KeyFor(participant);
                int keyIndex = packets.FindIndex(message => message is SimpleItemFullUpdateMessage update && update.Identity.Instance == instance);
                Require(keyIndex >= 0 && keyIndex < journalIndex && (participant == member.Owner || moved < keyIndex)
                    && packets[keyIndex] is SimpleItemFullUpdateMessage named && named.Instance == participant
                    && named.Identity.Type == IdentityType.MissionKey && named.MsgVersion == 0x0B && named.Unknown3 == 0x6F
                    && named.Identitytype == (int)IdentityType.CanbeAffected
                    && named.Stats.Any(stat => stat.Value1 == CharacterStat.ACGItemTemplateID && stat.Value2 == (uint)item.LowId)
                    && packets.OfType<SimpleItemFullUpdateMessage>().Count(update => update.Identity.Instance == instance) == 1,
                    "team-mission-captured-distinct-key-owner-order-and-single-publication");
            }
            int[] expectedKeyOrder = roster.CharacterIds.Where(id => id != member.Owner).Prepend(member.Owner)
                .Select(roster.KeyFor).ToArray();
            int[] actualKeyOrder = packets.OfType<SimpleItemFullUpdateMessage>().Where(item => roster.KeyInstanceIds.Contains(item.Identity.Instance))
                .Select(item => item.Identity.Instance).ToArray();
            Require(actualKeyOrder.SequenceEqual(expectedKeyOrder), "team-mission-runtime-peer-key-order");
            if (member == lead && parameters.ObjectiveTool is { } tool)
            {
                int toolIndex = packets.FindIndex(message => message is SimpleItemFullUpdateMessage update
                    && update.Identity.Instance == tool.Instance && update.Instance == member.Owner);
                Require(toolIndex >= 0 && toolIndex + 1 < localKey && packets[toolIndex + 1] is ContainerAddItemMessage,
                    "team-mission-captured-repair-tool-before-keys");
            }
            record("accepted-participant-wire", new { member.Owner, keyId, localKey, moved, journalIndex, entry.Flags,
                member.Port, member.Playfield, keyDeliveryMs = delivery.Keys[keyId], journalDeliveryMs = delivery.JournalMs,
                playerIds = entry.PlayerIds.Select(id => id.Instance), model = entry.UnknownId3.Instance,
                keyPublications = packets.OfType<SimpleItemFullUpdateMessage>().Count(message => roster.KeyInstanceIds.Contains(message.Identity.Instance)) });
        }
        foreach (TeamMissionClient challenger in members.Take(2))
        {
            bool Refused(ChatTextMessage message) => message.Text.Contains("That mission is no longer offered", StringComparison.Ordinal)
                || (challenger == lead && message.Text.Contains("A team mission acceptance is already in progress", StringComparison.Ordinal));
            ChatTextMessage refusal = challenger.Wire.Received.Skip(marks[challenger.Owner]).OfType<ChatTextMessage>()
                .FirstOrDefault(Refused) ?? challenger.Wire.Wait<ChatTextMessage>(Refused);
            record("team-acceptance-contender-refused", new { challenger.Owner, challenger.Port, refusal.Text, offer = offer.OfferInstance });
        }
        Require(quests.LoadGeneratedForCharacter(lead.Owner).Count(value => !prior.Contains(value.QuestId)) == 1,
            "team-mission-no-duplicate-commit-after-contending-requests");
        record("team-acceptance", new { count = members.Length, row.QuestId, offer = offer.OfferInstance, roster.TeamId,
            parameters.MissionType, parameters.Quality, parameters.DungeonPlayfield, participants = roster.CharacterIds,
            keys = roster.KeyInstanceIds, ports = members.Select(member => member.Port).Distinct(),
            wireAndCommitMs = timer.Elapsed.TotalMilliseconds, testClientAllocatedBytes });
        return new TeamAcceptedMission(row, parameters, journal);
    }

    static void AbandonConnectedTeam(TeamMissionClient lead, TeamMissionClient[] members, TeamAcceptedMission accepted,
        MySqlCharacterQuestDao quests, MySqlCharacterPersistenceDao inventory, Action<string, object> record,
        int? transferringOwner = null)
    {
        var roster = accepted.Parameters.TeamRoster!;
        int removedJournals = 0;
        var marks = members.ToDictionary(member => member.Owner, member => member.Wire.Received.Count);
        lead.Wire.Send(new QuestMessage { Identity = lead.Character, Action = QuestAction.Delete, Mission = accepted.Journal }, lead.Owner);
        foreach (TeamMissionClient member in members)
        {
            QuestMessage? deletion = member.Wire.Received.Skip(marks[member.Owner]).OfType<QuestMessage>()
                .FirstOrDefault(message => message.Action == QuestAction.Delete && message.Mission == accepted.Journal);
            if (member.Owner != transferringOwner)
            {
                if (deletion == null)
                    member.Wire.Wait<QuestMessage>(message => message.Action == QuestAction.Delete && message.Mission == accepted.Journal);
                removedJournals++;
            }
            Require(quests.LoadForCharacter(member.Owner).Single(value => value.QuestId == accepted.Row.QuestId).State != (int)QuestState.Active
                && inventory.LoadCarriedItems(member.Owner).All(item => item.InstanceId != roster.KeyFor(member.Owner)),
                "team-mission-abandonment-durable-members-and-items");
        }
        Require(quests.LoadKeyQuests(roster.KeyInstanceIds).Count == 0, "team-mission-abandonment-retires-all-links");
        record("team-abandonment", new { accepted.Row.QuestId, retiredKeys = roster.KeyInstanceIds, removedJournals, transferringOwner });
    }

    static void MoveTeamFixture(TeamMissionClient member, DisposableSchemaDatabase fixture, int field,
        float x, float y, float z, bool checkWrongTarget = false, int? expectedEarlyDungeon = null)
    {
        ZoneRedirectionMessage? redirect = BeginTeamFixtureMovement(member, field, x, y, z);
        if (redirect != null)
            member.Follow(redirect, fixture, field, checkWrongTarget, expectedEarlyDungeon);
    }

    static ZoneRedirectionMessage? BeginTeamFixtureMovement(TeamMissionClient member, int field, float x, float y, float z)
    {
        member.Wire.Send(new TextMessage { Message = new ChatMessage { Text = FormattableString.Invariant(
            $".tp {x:R} {y:R} {z:R} {field}") } }, member.Owner);
        N3TeleportMessage teleport = member.Wire.Wait<N3TeleportMessage>();
        if (member.Playfield != field)
        {
            Require(teleport.Playfield.Instance == field,
                $"team-staging-teleport-destination-mismatch-{member.Owner}-{teleport.Playfield.Instance}-{field}");
            return member.Wire.Wait<ZoneRedirectionMessage>();
        }
        Require(teleport.GameServerId == 0, $"team-staging-intrazone-teleport-left-playfield-{member.Owner}");
        return null;
    }

    static PlayfieldAnarchyFMessage ValidateSharedTeamEntry(TeamMissionClient[] members, TeamAcceptedMission accepted, DisposableSchemaDatabase fixture,
        ConnectedEngineProcess world, ConnectedEngineProcess zoneA, ConnectedEngineProcess zoneB, GameDataStore gameData,
        Action<string, object> record)
    {
        QuestDungeonParameters parameters = accepted.Parameters;
        var (landing, distance, triggerRadius) = TeamEntranceApproach(gameData, parameters);
        foreach (TeamMissionClient member in members)
            MoveTeamFixture(member, fixture, parameters.EntrancePlayfield, landing.xf, landing.yf, landing.zf,
                expectedEarlyDungeon: parameters.DungeonPlayfield);
        record("team-dungeon-entrance-approach", new
        {
            accepted.Row.QuestId, parameters.EntrancePlayfield, parameters.EntranceInstance, distance, triggerRadius
        });
        int entrancePort = TeamPlayfieldPort(fixture, parameters.EntrancePlayfield);
        int[] entrancePorts = members.Select(_ => entrancePort).ToArray();
        int[] automatic = members.Where(member => member.Playfield == parameters.DungeonPlayfield)
            .Select(member => member.Owner).ToArray();
        TeamMissionClient[] staged = members.Where(member => !automatic.Contains(member.Owner)).ToArray();
        var timer = Stopwatch.StartNew();
        var entrance = new Identity { Type = IdentityType.MissionEntrance, Instance = parameters.EntranceInstance };
        bool IsEntranceAck(GenericCmdMessage message)
            => message.Action == GenericCmdAction.Use && message.Target.Contains(entrance);
        bool IsDungeonTeleport(N3TeleportMessage message) => message.Playfield.Instance == parameters.DungeonPlayfield;
        var marks = staged.ToDictionary(member => member.Owner, member => member.Wire.Received.Count);
        foreach (TeamMissionClient member in staged)
            SendChestUse(member.Wire, entrance, member.Owner);
        world.WaitForPlayfieldAssignment(parameters.DungeonPlayfield);
        foreach (TeamMissionClient member in staged)
        {
            MessageBody reply = member.Wire.Wait<MessageBody>(packet => (packet is GenericCmdMessage ack && IsEntranceAck(ack))
                || (packet is N3TeleportMessage teleport && teleport.GameServerId != 0));
            if (reply is N3TeleportMessage teleport)
                Require(IsDungeonTeleport(teleport),
                    $"team-entry-unexpected-first-destination-{member.Owner}-{teleport.Playfield.Instance}");
        }

        // A World assignment may outlast the first local Use cooldown. For a session
        // that has not yet sent the real dynamic teleport, allow one repeat Use.
        if (staged.Any(member => !member.Wire.Received.Skip(marks[member.Owner]).OfType<N3TeleportMessage>().Any(IsDungeonTeleport)))
            Thread.Sleep(800);
        foreach (TeamMissionClient member in staged)
        {
            if (!member.Wire.Received.Skip(marks[member.Owner]).OfType<N3TeleportMessage>().Any(IsDungeonTeleport))
                SendChestUse(member.Wire, entrance, member.Owner);
        }

        var observedAcks = new Dictionary<int, int[]>();
        foreach (TeamMissionClient member in staged)
        {
            if (!member.Wire.Received.Skip(marks[member.Owner]).OfType<N3TeleportMessage>().Any(IsDungeonTeleport))
            {
                N3TeleportMessage teleport = member.Wire.Wait<N3TeleportMessage>(message => message.GameServerId != 0);
                Require(IsDungeonTeleport(teleport),
                    $"team-entry-unexpected-destination-{member.Owner}-{teleport.Playfield.Instance}");
            }
            ZoneRedirectionMessage redirect = member.Wire.Received.Skip(marks[member.Owner]).OfType<ZoneRedirectionMessage>()
                .FirstOrDefault() ?? member.Wire.Wait<ZoneRedirectionMessage>();
            observedAcks.Add(member.Owner, member.Wire.Received.Skip(marks[member.Owner]).OfType<GenericCmdMessage>()
                .Where(IsEntranceAck).Select(message => message.Temp1).ToArray());
            int sourcePort = member.Port;
            TeamDungeonRoute? heldRoute = sourcePort != redirect.ServerPort
                ? ObserveTeamPlayfieldHandoff(member, parameters.DungeonPlayfield, redirect.ServerPort, fixture) : null;
            member.Follow(redirect, fixture, parameters.DungeonPlayfield);
            if (heldRoute != null)
            {
                TeamDungeonRoute routed = WaitForTeamDungeonRoute(fixture, parameters.DungeonPlayfield);
                Require(routed.Host == heldRoute.Host && routed.Generation == heldRoute.Generation,
                    "team-mission-held-handoff-lost-dungeon-route");
                record("team-dungeon-held-handoff-admitted", new { accepted.Row.QuestId, member.Owner, sourcePort,
                    targetPort = member.Port, member.Playfield, heldRoute.Host, heldRoute.Generation });
            }
        }
        PlayfieldAnarchyFMessage[] entries = members.Select(member => TeamWireLayout(member, parameters.DungeonPlayfield)).ToArray();
        timer.Stop();
        var first = entries[0];
        Identity expectedModel = new() { Type = IdentityType.AcgBuildingGenerator, Instance = parameters.DungeonPlayfield };
        byte[]? expectedSoloPayload = null;
        if (!parameters.IsTeam)
        {
            var generator = new DungeonLayoutGenerator(gameData, new SilentLogger());
            if (!generator.TryGenerate(parameters, out DungeonLayout retained))
                throw new FixtureFailure("solo-dungeon-frozen-layout-replay-failed");
            expectedModel = retained.Generator.Identity;
            expectedSoloPayload = retained.GeneratorPayload;
        }
        bool exactLayout = first.GeneratorPayload is { Length: > 0 } && first.PlayfieldId1 == expectedModel
            && first.PlayfieldId2.Instance == parameters.DungeonPlayfield
            && entries.All(layout => layout.PlayfieldId1 == first.PlayfieldId1 && layout.PlayfieldId2 == first.PlayfieldId2
                && layout.GeneratorPayload.SequenceEqual(first.GeneratorPayload))
            && members.Select(member => member.Port).Distinct().Count() == 1
            && (expectedSoloPayload == null || first.GeneratorPayload.SequenceEqual(expectedSoloPayload));
        if (!exactLayout)
        {
            static string Hash(byte[]? payload) => payload == null ? "none" : Convert.ToHexStringLower(SHA256.HashData(payload));
            throw new FixtureFailure($"mission-shared-host-model-and-exact-layout expectedModel={expectedModel} expectedPlayfield={parameters.DungeonPlayfield} "
                + $"expectedSoloSha256={Hash(expectedSoloPayload)} wireModels={string.Join(",", entries.Select(entry => entry.PlayfieldId1))} "
                + $"wirePlayfields={string.Join(",", entries.Select(entry => entry.PlayfieldId2))} wireSha256={string.Join(",", entries.Select(entry => Hash(entry.GeneratorPayload)))}");
        }
        int port = members[0].Port;
        Require(TeamPlayfieldPort(fixture, parameters.DungeonPlayfield) == port,
            "team-mission-world-owner-matches-real-dungeon-endpoint");
        record("shared-dungeon-entry", new { accepted.Row.QuestId, count = members.Length, parameters.DungeonPlayfield,
            model = first.PlayfieldId1.Instance, zonePid = port == fixture.ZonePort ? zoneA.Id : zoneB.Id, port, entrancePorts,
            crossedHost = entrancePorts.Any(source => source != port), explicitlyUsed = staged.Select(member => member.Owner),
            automaticallyAdmitted = automatic, entranceUseAcknowledgements = observedAcks,
            generatorSha256 = Convert.ToHexStringLower(SHA256.HashData(first.GeneratorPayload)), entryMs = timer.Elapsed.TotalMilliseconds });
        return first;
    }

    static (ConnectedWireClient Wire, ZoneRedirectionMessage? EarlyRedirect) EnterTeamStagingTicket(
        ZoneLoginMessage ticket, int port, int expectedDungeon)
    {
        var client = new ConnectedWireClient(port);
        try
        {
            Identity character = ChestCharacter(ticket.CharacterId);
            client.Send(ticket);
            client.Wait<FullCharacterMessage>(message => message.Identity == character);
            client.Wait<SpecialAttackWeaponMessage>(message => message.Identity == character);
            MessageBody? ready = client.Received.OfType<N3TeleportMessage>().FirstOrDefault(message => message.Identity == character
                && message.GameServerId != 0);
            if (ready == null)
            {
                client.Send(new CharInPlayMessage { Identity = character }, ticket.CharacterId);
                ready = client.Wait<MessageBody>(message => (message is CharInPlayMessage spawn && spawn.Identity == character)
                    || (message is N3TeleportMessage teleport && teleport.Identity == character && teleport.GameServerId != 0));
            }
            if (ready is not N3TeleportMessage redirectTo)
                return (client, null);
            Require(redirectTo.Playfield.Instance == expectedDungeon,
                $"team-staging-unexpected-early-destination-{ticket.CharacterId}-{redirectTo.Playfield.Instance}");
            ZoneRedirectionMessage redirect = client.Received.OfType<ZoneRedirectionMessage>().FirstOrDefault()
                ?? client.Wait<ZoneRedirectionMessage>();
            return (client, redirect);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    static PlayfieldAnarchyFMessage TeamWireLayout(TeamMissionClient member, int dungeon)
        => member.Wire.Received.OfType<PlayfieldAnarchyFMessage>().FirstOrDefault(message => message.PlayfieldId2.Instance == dungeon)
            ?? member.Wire.Wait<PlayfieldAnarchyFMessage>(message => message.PlayfieldId2.Instance == dungeon);

    static void FollowTeamDungeonExit(TeamMissionClient member, DisposableSchemaDatabase fixture,
        QuestDungeonParameters parameters)
    {
        member.Wire.Wait<N3TeleportMessage>(message => message.Playfield.Instance == parameters.EntrancePlayfield);
        member.Follow(member.Wire.Wait<ZoneRedirectionMessage>(), fixture, parameters.EntrancePlayfield);
    }

    static void ExpireConnectedTeam(TeamMissionClient[] members, TeamAcceptedMission accepted, MySqlConnection fixtureConnection,
        MySqlCharacterQuestDao quests, MySqlCharacterPersistenceDao inventory, Action<string, object> record)
    {
        // Alter only the expiry of this fixture's accepted quest. The running production
        // scheduler must discover it and carry out its normal multi-character cleanup.
        using (var command = new MySqlCommand("UPDATE generatedquests SET ExpiresAtUtcTicks=@expired "
            + "WHERE QuestId=@quest AND OwnerId=@owner AND ExpiresAtUtcTicks=@expected", fixtureConnection))
        {
            command.Parameters.AddWithValue("@expired", DateTime.UtcNow.AddSeconds(-1).Ticks);
            command.Parameters.AddWithValue("@quest", accepted.Row.QuestId);
            command.Parameters.AddWithValue("@owner", accepted.Row.OwnerId);
            command.Parameters.AddWithValue("@expected", accepted.Row.ExpiresAtUtcTicks);
            Require(command.ExecuteNonQuery() == 1, "team-fixture-expired-only-its-accepted-generated-quest");
        }
        var timer = Stopwatch.StartNew();
        bool Expired() => members.All(member => quests.LoadForCharacter(member.Owner)
            .Single(row => row.QuestId == accepted.Row.QuestId).State == (int)QuestState.Expired);
        // The production dungeon sweep runs once per minute, so cover a complete cycle.
        while (!Expired() && timer.Elapsed < TimeSpan.FromSeconds(75))
            Thread.Sleep(150);
        Require(Expired(), "team-mission-periodic-expiration-did-not-close-frozen-roster");
        var roster = accepted.Parameters.TeamRoster!;
        foreach (TeamMissionClient member in members)
        {
            member.Wire.Wait<QuestMessage>(message => message.Action == QuestAction.Delete && message.Mission == accepted.Journal);
            Require(inventory.LoadCarriedItems(member.Owner).All(item => item.InstanceId != roster.KeyFor(member.Owner)),
                "team-mission-expired-keys-not-retired");
        }
        Require(quests.LoadKeyQuests(roster.KeyInstanceIds).Count == 0, "team-mission-expiry-retires-all-designated-links");
        record("team-expiration", new { accepted.Row.QuestId, keys = roster.KeyInstanceIds, expiredRows = members.Length,
            elapsedMs = timer.Elapsed.TotalMilliseconds });
    }

    static void VerifyEndedTeamEntrance(TeamMissionClient member, TeamAcceptedMission accepted,
        DisposableSchemaDatabase fixture, Action<string, object> record)
    {
        QuestDungeonParameters parameters = accepted.Parameters;
        var entrance = new Identity { Type = IdentityType.MissionEntrance, Instance = parameters.EntranceInstance };
        int mark = member.Wire.Received.Count;
        SendChestUse(member.Wire, entrance, member.Owner);
        GenericCmdMessage response = member.Wire.Wait<GenericCmdMessage>(message =>
            message.Action == GenericCmdAction.Use && message.Target.Contains(entrance));

        // The exterior dynel can acknowledge its interaction even when mission admission
        // refused it. Check the actual session location and allow pending World work to settle.
        var observation = Stopwatch.StartNew();
        string reservation = WaitForTeamWorldStatus(fixture, state => observation.ElapsedMilliseconds >= 1000
            && state.GetProperty("leases").EnumerateArray().Any(lease =>
                lease.GetProperty("character").GetInt32() == member.Owner
                && lease.GetProperty("state").GetString() == "InPlay"
                && lease.GetProperty("playfield").GetInt32() == parameters.EntrancePlayfield
                && lease.GetProperty("owner").GetString() == (member.Port == fixture.ZonePort ? TeamZoneA : TeamZoneB))
            ? state.GetProperty("playfields").EnumerateArray().Where(assignment =>
                    assignment.GetProperty("playfield").GetInt32() == parameters.DungeonPlayfield)
                .Select(assignment => assignment.GetRawText()).SingleOrDefault() ?? "null"
            : null, "team-mission-ended-dungeon-world-reentry");
        MoveTeamFixture(member, fixture, parameters.EntrancePlayfield, parameters.EntranceX, parameters.EntranceY, parameters.EntranceZ);
        N3TeleportMessage fence = member.Wire.Received.Skip(mark).OfType<N3TeleportMessage>().Single();
        Require(fence.Identity == member.Character && fence.GameServerId == 0 && fence.ChangePlayfield == Identity.None
            && !member.Wire.Received.Skip(mark).Any(message => message is ZoneRedirectionMessage),
            "team-mission-ended-dungeon-remains-outside-on-same-tcp-connection");
        record("terminated-team-dungeon-entry-refused", new
        {
            member.Owner, accepted.Row.QuestId, genericUseStatus = response.Temp1,
            parameters.EntrancePlayfield, dungeonAdmission = false, observedMs = observation.Elapsed.TotalMilliseconds,
            observedWorldReservation = JsonSerializer.Deserialize<JsonElement>(reservation)
        });
    }

    static void WaitForTeamMemberCount(TeamMissionClient member, int count)
        => member.Wire.Wait<StatMessage>(message => message.Identity == member.Character
            && message.Stats.Any(stat => stat.Value1 == CharacterStat.NumberOfTeamMembers && stat.Value2 == count));

    static ConnectedEngineProcess RecoverConnectedDungeon(TeamMissionClient[] members, TeamAcceptedMission accepted, PlayfieldAnarchyFMessage layout,
        DisposableSchemaDatabase fixture, MySqlConnection connection, string password, RestartTeamZone restartZone,
        ConnectedEngineProcess zoneA, ConnectedEngineProcess zoneB, MySqlMissionDao missions, MySqlCharacterQuestDao quests,
        MySqlCharacterPersistenceDao inventory, Action<string, object> record)
    {
        int dungeon = accepted.Parameters.DungeonPlayfield;
        int port = TeamPlayfieldPort(fixture, dungeon);
        int oldHostPid = port == fixture.ZonePort ? zoneA.Id : zoneB.Id;
        ConnectedEngineProcess otherHost = port == fixture.ZonePort ? zoneB : zoneA;
        TeamDungeonRoute priorRoute = WaitForTeamDungeonRoute(fixture, dungeon);
        var roster = accepted.Parameters.TeamRoster!;
        foreach (TeamMissionClient member in members)
        {
            Until(() => FixtureSql.Scalar(connection, $"SELECT Playfield FROM characters WHERE Id={member.Owner}") == dungeon,
                "team-dungeon-entry-durable-before-host-loss");
        }
        string before = TeamMissionDbSnapshot(members, quests, inventory);
        var populationBefore = ReadTeamPopulation(accepted, missions, inventory);

        var timer = Stopwatch.StartNew();
        ConnectedEngineProcess replacement = restartZone(port);
        WaitForTeamWorldStatus(fixture, state => state.GetProperty("leases").EnumerateArray().Any(lease =>
            roster.CharacterIds.Contains(lease.GetProperty("character").GetInt32()))
            ? null : "prior-leases-released", "team-dungeon-world-released-prior-host-leases");
        foreach (TeamMissionClient member in members)
            member.Dispose();
        SignInDungeonMembers(members, accepted, layout, fixture, password, roster.KeyFor);
        // Fresh ClaimLogin can deliver the exact layout before World publishes the admission playfield.
        WaitForOwnedTeamLeases(members, fixture);
        VerifyIdleDungeonLeases(members, fixture, dungeon);
        int rebuiltPort = TeamPlayfieldPort(fixture, dungeon);
        TeamDungeonRoute rebuiltRoute = WaitForTeamDungeonRoute(fixture, dungeon);
        ConnectedEngineProcess rebuiltHost = rebuiltPort == port ? replacement : otherHost;
        Require(members.All(member => member.Port == rebuiltPort) && replacement.Id != oldHostPid
            && rebuiltRoute.Generation != priorRoute.Generation && rebuiltRoute.Host == rebuiltHost.Name
            && before == TeamMissionDbSnapshot(members, quests, inventory)
            && populationBefore == ReadTeamPopulation(accepted, missions, inventory)
            && quests.LoadKeyQuests(roster.KeyInstanceIds).Count == roster.KeyInstanceIds.Length,
            "team-dungeon-host-loss-preserves-one-host-durable-roster-individual-keys-and-persistent-population");
        record("shared-dungeon-host-loss-reconstruction", new
        {
            accepted.Row.QuestId, dungeon, oldHostPid, replacementPid = replacement.Id,
            reconstructedHostPid = rebuiltHost.Id, priorRouteGeneration = priorRoute.Generation,
            reconstructedRouteGeneration = rebuiltRoute.Generation,
            participants = roster.CharacterIds, keys = roster.KeyInstanceIds,
            populationBefore.Chests, populationBefore.ChestRows, populationBefore.DoorFlags,
            populationSha256 = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(populationBefore.Snapshot))),
            generatorSha256 = Convert.ToHexStringLower(SHA256.HashData(layout.GeneratorPayload)),
            reconstructionMs = timer.Elapsed.TotalMilliseconds
        });
        return rebuiltHost;
    }

    static (string Snapshot, int Chests, int ChestRows, int DoorFlags) ReadTeamPopulation(TeamAcceptedMission accepted,
        MySqlMissionDao missions, MySqlCharacterPersistenceDao inventory)
    {
        var flags = missions.ReadCharacter(accepted.Row.OwnerId).Flags
            .Where(flag => flag.QuestId == accepted.Row.QuestId && (flag.FlagKey.StartsWith("mission-chest:1:", StringComparison.Ordinal)
                || flag.FlagKey.StartsWith(MissionDungeonDoorFlag.Prefix, StringComparison.Ordinal)))
            .OrderBy(flag => flag.FlagKey, StringComparer.Ordinal).ToArray();
        var contents = flags.Where(flag => flag.FlagKey.StartsWith("mission-chest:1:", StringComparison.Ordinal)
                && flag.FlagKey.Contains(":chest:", StringComparison.Ordinal))
            .Select(flag => JsonSerializer.Deserialize<MissionChestSnapshot>(flag.Value)
                ?? throw new FixtureFailure("team-mission-persisted-chest-snapshot-unreadable"))
            .Select(chest => new
            {
                chest.ContainerInstance,
                Items = inventory.LoadContainerItems(chest.ContainerInstance).OrderBy(item => item.InstanceId).ToArray()
            }).ToArray();
        return (JsonSerializer.Serialize(new { flags, contents }), contents.Length,
            contents.Sum(chest => chest.Items.Length), flags.Count(flag => flag.FlagKey.StartsWith(MissionDungeonDoorFlag.Prefix, StringComparison.Ordinal)));
    }
}
#endif
