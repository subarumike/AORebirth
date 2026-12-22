#if MISSION_CHEST_CONNECTED_TESTS
using AORebirth.World.Pathfinding;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;

static partial class ConnectedAcceptanceSmoke
{
    static void VerifyConnectedAreteTeam(DisposableSchemaDatabase fixture, string password,
        IReadOnlyList<AreteCharacter> players, NavMeshPathfinder navigation, MySqlConnection connection,
        MySqlInventoryRepository inventory, string zoneName)
    {
        var lead = players[0];
        var peer = players[1];
        var outsider = players.Count == 3 ? players[2] : null;
        using var leader = EnterChest(fixture, password, out _, lead.Account, lead.Id, observeCorpsePrefixes: true);
        using var teammate = EnterChest(fixture, password, out _, peer.Account, peer.Id, observeCorpsePrefixes: true);
        using var observer = outsider == null ? null : EnterChest(fixture, password, out _, outsider.Account, outsider.Id, observeCorpsePrefixes: true);
        var leaderPosition = PlayerCoordinates(leader, lead.Id);
        var memberPosition = PlayerCoordinates(teammate, peer.Id);
        WaitForAreteTeamPresence(fixture, players, zoneName);
        FormWorldKillXpTeam(leader, teammate, lead.Id, peer.Id);
        long leadXp = StoredXp(lead.Id);
        long peerXp = StoredXp(peer.Id);
        long outsiderXp = outsider == null ? 0 : StoredXp(outsider.Id);
        // The nearest dock robot is reachable from Rex's landing in the individual journey as well.
        bool IsLiveRobot(SimpleCharFullUpdateMessage npc) =>
            npc.Name == "Malfunctioning Cleaning Robot" && npc.Health > npc.HealthDamage;
        var target = leader.Received.OfType<SimpleCharFullUpdateMessage>().Where(IsLiveRobot)
            .MinBy(npc => DistanceSquared(npc.Coordinates, leaderPosition))
            ?? leader.Wait<SimpleCharFullUpdateMessage>(IsLiveRobot);
        WalkArete(leader, lead.Id, navigation, leaderPosition, target.Coordinates);
        WalkArete(teammate, peer.Id, navigation, memberPosition, target.Coordinates);
        if (outsider != null && observer != null)
            WalkArete(observer, outsider.Id, navigation, PlayerCoordinates(observer, outsider.Id), target.Coordinates);
        leader.Send(new AttackMessage { Identity = ChestCharacter(lead.Id), Target = target.Identity, Action = 1 }, lead.Id);
        teammate.Send(new AttackMessage { Identity = ChestCharacter(peer.Id), Target = target.Identity, Action = 1 }, peer.Id);
        var corpse = leader.Wait<ConnectedCorpseObservation>(message => message.DeadNpc == target.Identity,
            TimeSpan.FromSeconds(60), trace: false);
        teammate.Wait<ConnectedCorpseObservation>(message => message.Identity == corpse.Identity,
            TimeSpan.FromSeconds(15), trace: false);
        if (outsider != null && observer != null)
        {
            observer.Wait<ConnectedCorpseObservation>(message => message.Identity == corpse.Identity,
                TimeSpan.FromSeconds(15), trace: false);
            SendChestUse(observer, corpse.Identity, outsider.Id);
            observer.Wait<GenericCmdMessage>(message => message.Action == GenericCmdAction.Use && message.Temp1 == 2
                && message.Target.Length == 1 && message.Target[0] == corpse.Identity);
            Require(!observer.Received.OfType<InventoryUpdateMessage>().Any(message => message.BagIdentity == corpse.Identity),
                "arete-live-team-corpse-rejected-outsider");
            ChestLogout(observer, connection, outsider.Id);
            Require(Progress(outsider.Id) == 0 && StoredXp(outsider.Id) == outsiderXp,
                "arete-live-team-no-quest-credit-or-xp-for-outsider");
            Console.WriteLine("CONNECTED_ARETE_TEAM_OUTSIDER=PASS CORPSE_REJECTED=PASS QUEST_AND_XP_UNCHANGED=PASS");
        }
        SendChestUse(teammate, corpse.Identity, peer.Id);
        teammate.Wait<InventoryUpdateMessage>(message => message.BagIdentity == corpse.Identity, trace: false);
        SendChestUse(teammate, corpse.Identity, peer.Id);
        teammate.Wait<ActionMessage>(message => message.Identity == corpse.Identity && message.ActionIdentity == 0x66, trace: false);
        using (var restored = RestoreAreteCheckpoint(teammate, peer, fixture, password, connection, inventory,
            RexObjective, disconnect: true, out _))
        {
            var full = restored.Received.OfType<FullCharacterMessage>().Last(message => message.Identity == ChestCharacter(peer.Id));
            Require((full.Unknown10 & 1) != 0 && full.TeamData.Length > 0, "arete-live-team-reconnect-roster");
            Console.WriteLine("CONNECTED_ARETE_TEAM_RECONNECT=PASS ROSTER=RETAINED INVENTORY_AND_JOURNAL=PASS");
            ChestLogout(restored, connection, peer.Id);
        }
        ChestLogout(leader, connection, lead.Id);
        Require(StoredXp(lead.Id) > leadXp && StoredXp(peer.Id) > peerXp, "arete-connected-team-kill-xp");
        Require(Progress(lead.Id) == 1 && Progress(peer.Id) == 1, "arete-connected-team-rex-objective-credit");
        Console.WriteLine("CONNECTED_ARETE_TEAM=PASS CLIENTS=2 SHARED_XP=2 QUALIFYING_QUEST_COUNTERS=2 CORPSE_SHARED=PASS");

        long StoredXp(int owner) => FixtureSql.Scalar(connection,
            $"SELECT StatValue FROM stats WHERE Type=50000 AND Instance={owner} AND StatId={(int)CharacterStat.XP}");
        long Progress(int owner) => FixtureSql.Scalar(connection,
            $"SELECT Progress FROM characterquests WHERE CharacterId={owner} AND QuestId='B18C'");
    }

    static void VerifyConnectedAreteStoryTeam(DisposableSchemaDatabase fixture, string password,
        IReadOnlyList<AreteCharacter> players, NavMeshPathfinder navigation, MySqlConnection connection,
        MySqlInventoryRepository inventory, string gameDataRoot, string zoneName,
        int? advanceProfession, int? linkDeadProfession, Action<ConnectedWireClient, AreteCharacter> advance)
    {
        var leaderPlayer = players[0];
        var memberPlayer = players[1];
        using var leader = Join(leaderPlayer);
        using var member = Join(memberPlayer);
        RequireBillRestore(leader, leaderPlayer);
        RequireBillRestore(member, memberPlayer);
        leader.ReceiveWhileMoving();
        member.ReceiveWhileMoving();
        ConfirmPlayfieldReady(leader, leaderPlayer);
        ConfirmPlayfieldReady(member, memberPlayer);
        WaitForAreteTeamPresence(fixture, players, zoneName);
        try { FormAreteStoryTeam(); }
        catch (FixtureFailure)
        {
            ShowTeamReply(leader, leaderPlayer);
            ShowTeamReply(member, memberPlayer);
            throw;
        }
        // Path queries mutate their streaming state. Give each real client its own pathfinder
        // so both can approach and fight without leaving the first character tanking alone.
        Require(NavMeshPathfinder.TryLoad(gameDataRoot, AretePlayfield, out var memberNavigation, out _),
            "arete-team-member-navigation");
        using var memberPathfinder = memberNavigation!;
        var journeys = new[]
        {
            new ConnectedAreteJourney(leader, leaderPlayer, navigation, connection, inventory, gameDataRoot),
            new ConnectedAreteJourney(member, memberPlayer, memberPathfinder, connection, inventory, gameDataRoot)
        };
        journeys[0].RegroupAtBill();
        journeys[1].RegroupAtBill();
        var fight = Task.WhenAll(Task.Run(() => Engage(journeys[0], leader, leaderPlayer, 16f)),
            Task.Run(() => Engage(journeys[1], member, memberPlayer, 16f))).GetAwaiter().GetResult();
        Require(!IsStoryParticipant(leaderPlayer) || fight[0] != null, "arete-live-team-alfonzo-corpse-not-observed-" + leaderPlayer.Profession);
        Require(!IsStoryParticipant(memberPlayer) || fight[1] != null, "arete-live-team-alfonzo-corpse-not-observed-" + memberPlayer.Profession);
        if (fight[0] != null && fight[1] != null)
            Require(fight[0]!.Identity == fight[1]!.Identity, "arete-live-team-same-alfonzo-corpse");
        if (IsStoryParticipant(leaderPlayer)) journeys[0].ReportKneebreakerKill();
        if (IsStoryParticipant(memberPlayer)) journeys[1].ReportKneebreakerKill();
        Console.WriteLine($"CONNECTED_ARETE_STORY_TEAM=PASS NAMED_CORPSE={(fight.All(corpse => corpse != null) ? "SHARED" : "OBSERVED")} STAN_REFERRALS={(advanceProfession == null ? 2 : 1)}");
        var failures = new List<int>();
        Replay(leader, leaderPlayer);
        Replay(member, memberPlayer);
        Require(failures.Count == 0, "arete-story-team-failed-professions-" + string.Join(",", failures));

        bool IsStoryParticipant(AreteCharacter player) => advanceProfession == null || advanceProfession == player.Profession;

        void RequireBillRestore(ConnectedWireClient wire, AreteCharacter player)
        {
            if (!IsStoryParticipant(player)) return;
            RequireJournal(wire, "Kneecapping a Kneebreaker");
            Console.WriteLine($"CONNECTED_ARETE_BILL_RECONNECT=PASS PROFESSION={player.Profession}");
        }

        ConnectedWireClient Join(AreteCharacter player)
        {
            if (IsStoryParticipant(player) || player.Profession == linkDeadProfession)
            {
                var ticket = Authorize(fixture, password, player.Account, player.Id, awaitLoginOnlineClear: false);
                return EnterChestTicket(ticket, fixture.ZonePort, observeCorpsePrefixes: true);
            }
            return EnterChest(fixture, password, out _, player.Account, player.Id, observeCorpsePrefixes: true);
        }

        void FormAreteStoryTeam()
        {
            int beforeInvite = member.Received.Count;
            try { FormWorldKillXpTeam(leader, member, leaderPlayer.Id, memberPlayer.Id); }
            catch (FixtureFailure failure) when (failure.Message == "connected-packet-timeout-TeamMemberMessage")
            {
                _ = member.ObserveFor(TimeSpan.FromSeconds(1)).ToArray();
                if (!member.Received.Skip(beforeInvite).OfType<ChatTextMessage>()
                    .Any(message => message.Text == "No pending team invite.")) throw;
                // World refused the original reply, so a fresh ordinary invite can be sent once.
                Console.WriteLine("CONNECTED_ARETE_TEAM_INVITE_RETRY=NO_PENDING_INVITE");
                FormWorldKillXpTeam(leader, member, leaderPlayer.Id, memberPlayer.Id);
            }
        }

        void Replay(ConnectedWireClient wire, AreteCharacter player)
        {
            try { advance(wire, player); }
            catch (FixtureFailure failure)
            {
                failures.Add(player.Profession);
                Console.WriteLine($"CONNECTED_ARETE_STORY_STAGE=FAIL PROFESSION={player.Profession} FAILURE={failure.Message}");
                Console.WriteLine(failure.StackTrace);
            }
        }

        ConnectedCorpseObservation? Engage(ConnectedAreteJourney journey, ConnectedWireClient wire, AreteCharacter player, float range)
        {
            journey.PrepareKneebreakerFight(range);
            var target = FindAreteActor(wire, "Kneebreaker Alfonzo Rizzolo");
            wire.Send(new AttackMessage { Identity = ChestCharacter(player.Id), Target = target.Identity, Action = 1 }, player.Id);
            var corpse = wire.Received.OfType<ConnectedCorpseObservation>().FirstOrDefault(message => message.DeadNpc == target.Identity)
                ?? journey.ObserveForCorpse(target.Identity, TimeSpan.FromSeconds(65));
            if (corpse != null) return corpse;
            var hits = wire.Received.OfType<AttackInfoMessage>();
            var self = ChestCharacter(player.Id);
            int dealt = hits.Where(hit => hit.Identity == self && hit.Target == target.Identity).Sum(hit => Math.Max(0, hit.Unknown1));
            int received = hits.Where(hit => hit.Identity == target.Identity && hit.Target == self).Sum(hit => Math.Max(0, hit.Unknown1));
            Console.WriteLine($"CONNECTED_ARETE_ALFONZO_COMBAT PROFESSION={player.Profession} DAMAGE_DEALT={dealt} DAMAGE_RECEIVED={received}");
            return null;
        }

        static void ConfirmPlayfieldReady(ConnectedWireClient wire, AreteCharacter player)
        {
            var identity = ChestCharacter(player.Id);
            wire.Send(new LookAtMessage { Identity = identity, Target = identity }, player.Id);
            wire.Wait<InfoPacketMessage>(packet => packet.Identity == identity && packet.Info is CharacterInfoPacket);
        }

        static void ShowTeamReply(ConnectedWireClient wire, AreteCharacter player)
        {
            _ = wire.ObserveFor(TimeSpan.FromSeconds(1)).ToArray();
            foreach (var text in wire.Received.OfType<ChatTextMessage>().TakeLast(2))
                Console.WriteLine($"CONNECTED_ARETE_TEAM_REPLY PROFESSION={player.Profession} TEXT={text.Text}");
            foreach (var feedback in wire.Received.OfType<FeedbackMessage>().TakeLast(2))
                Console.WriteLine($"CONNECTED_ARETE_TEAM_REPLY PROFESSION={player.Profession} ID={feedback.MessageId}");
        }
    }

    static void WaitForAreteTeamPresence(DisposableSchemaDatabase fixture, IReadOnlyList<AreteCharacter> players, string zoneName)
        // Admission alone precedes the World presence card used by team invitation eligibility.
        => WaitForTeamWorldStatus(fixture, state => players.All(player => state.GetProperty("leases").EnumerateArray()
            .Any(lease => lease.GetProperty("character").GetInt32() == player.Id
                && lease.GetProperty("name").GetString() == player.Name
                && lease.GetProperty("owner").GetString() == zoneName
                && lease.GetProperty("state").GetString() == "InPlay"
                && lease.GetProperty("playfield").GetInt32() == AretePlayfield
                && !lease.GetProperty("linkDead").GetBoolean()))
            ? "hydrated-arete-world-cards" : null, "arete-team-world-presence-not-ready");
}
#endif
