#if MISSION_CHEST_CONNECTED_TESTS
using AORebirth.Database.Domain.Characters;
using AORebirth.Database.Domain.Missions;
using AORebirth.Database.Domain.Quests;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Quests.Dungeons;

static partial class ConnectedAcceptanceSmoke
{
    static void ValidateConnectedTeamKills(TeamMissionClient lead, TeamMissionClient peer,
        Identity terminal, DisposableSchemaDatabase fixture,
        MySqlConnection connection, string password, ConnectedEngineProcess world, ConnectedEngineProcess zoneA,
        ConnectedEngineProcess zoneB, GameDataStore gameData,
        MySqlMissionDao missions, MySqlCharacterQuestDao quests, MySqlCharacterPersistenceDao inventory,
        Action<string, object> record)
    {
        foreach (bool companionOnly in new[] { true, false })
        {
            TeamMissionClient attacker = companionOnly ? peer : lead;
            TeamMissionClient outside = companionOnly ? lead : peer;
            PrepareConnectedMeleeFixture(attacker);
            var offer = RollTeamOffers(lead, terminal, missions, connection, 2, 2, record, repairProfile: true)
                .Single(candidate => candidate.MissionType == 0);
            TeamAcceptedMission accepted = AcceptConnectedTeam([lead, peer], offer, missions, quests, inventory, record);
            QuestDungeonParameters parameters = accepted.Parameters;
            var roster = parameters.TeamRoster ?? throw new FixtureFailure("team-mission-kill-roster-missing");
            if (parameters.ObjectiveNpc is not { IsValid: true } npc)
                throw new FixtureFailure("team-mission-kill-exact-npc-binding-missing");
            ValidateSharedTeamEntry([lead, peer], accepted, fixture, world, zoneA, zoneB, gameData, record);
            MoveTeamFixture(outside, fixture, parameters.OriginPlayfield, parameters.OriginX, parameters.OriginY, parameters.OriginZ);
            if (!companionOnly)
            {
                outside.Wire.Dispose();
                WaitForTeamWorldStatus(fixture, state => state.GetProperty("leases").EnumerateArray().Any(lease =>
                        lease.GetProperty("character").GetInt32() == outside.Owner && lease.GetProperty("linkDead").GetBoolean())
                    ? "link-dead" : null, "team-mission-completion-peer-disconnect-did-not-reach-world");
            }
            int leadCash = ReadTeamMissionCash(inventory, lead.Owner);
            int peerCash = ReadTeamMissionCash(inventory, peer.Owner);

            MoveToTeamObjective(attacker, npc.X, npc.Y, npc.Z);
            SimpleCharFullUpdateMessage visible = attacker.Wire.Received.OfType<SimpleCharFullUpdateMessage>()
                .LastOrDefault(message => message.Identity == npc.Identity)
                ?? attacker.Wire.Wait<SimpleCharFullUpdateMessage>(message => message.Identity == npc.Identity);
            MoveToTeamObjective(attacker, visible.Coordinates.X + 0.75f, visible.Coordinates.Y, visible.Coordinates.Z);
            attacker.Wire.Send(new AttackMessage { Identity = attacker.Character, Target = npc.Identity, Action = 1 }, attacker.Owner);
            MessageBody attackReply = attacker.Wire.Wait<MessageBody>(packet =>
                packet is AttackMessage attack && attack.Identity == attacker.Character && attack.Target == npc.Identity
                || packet is CharacterActionMessage refusal && refusal.Identity == attacker.Character
                    && refusal.Action == CharacterActionType.StartingAttackFailed);
            record("team-kill-person-combat-request", new { accepted.Row.QuestId, attacker.Owner, npc.Instance,
                outsideOwner = outside.Owner, reply = attackReply.GetType().Name, parameters.DungeonPlayfield });
            Require(attackReply is AttackMessage, "team-mission-exact-objective-npc-attack-refused");

            string questId = accepted.Row.QuestId;
            if (companionOnly)
            {
                // This is a peer-only action: the acceptor is in a different playfield, outside XP share range.
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                while (!ReadKillMarker("dead:objective:0")
                    && System.Diagnostics.Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(40))
                    Thread.Sleep(100);
                record("team-kill-person-census-readback", new
                {
                    questId, sharedDeath = ReadKillMarker("dead:objective:0"),
                    acceptingKill = ReadKillMarker("accepting-objective-kill")
                });
                Require(ReadKillMarker("dead:objective:0") && !ReadKillMarker("accepting-objective-kill")
                    && quests.LoadForCharacter(lead.Owner).Single(row => row.QuestId == questId) is
                        { State: (int)QuestState.Active, Progress: 0 }
                    && ReadTeamMissionCash(inventory, lead.Owner) == leadCash
                    && ReadTeamMissionCash(inventory, peer.Owner) == peerCash,
                    "team-mission-companion-kill-records-shared-death-without-completion");
                AbandonConnectedTeam(lead, [lead, peer], accepted, quests, inventory, record);
                FollowTeamDungeonExit(peer, fixture, parameters);
            }
            else
            {
                lead.Wire.Wait<CharacterActionMessage>(message => message.Action == CharacterActionType.MissionAccomplished
                    && message.Target == accepted.Journal);
                lead.Wire.Wait<QuestMessage>(message => message.Action == QuestAction.Delete && message.Mission == accepted.Journal);
                Require(ReadKillMarker("accepting-objective-kill")
                    && quests.LoadForCharacter(lead.Owner).Single(row => row.QuestId == questId).State == (int)QuestState.Completed
                    && quests.LoadForCharacter(peer.Owner).Single(row => row.QuestId == questId).State == (int)QuestState.Completed
                    && quests.LoadKeyQuests(roster.KeyInstanceIds).Count == 0
                    && new[] { lead, peer }.All(member => inventory.LoadCarriedItems(member.Owner)
                        .All(item => item.InstanceId != roster.KeyFor(member.Owner)))
                    && ReadTeamMissionCash(inventory, lead.Owner) > leadCash
                    && ReadTeamMissionCash(inventory, peer.Owner) == peerCash,
                    "team-mission-acceptor-kill-completes-and-retires-shared-keys");
                peer.Reconnect(fixture, password);
                Require(peer.Wire.Received.OfType<QuestFullUpdateMessage>()
                        .All(message => message.Quests.All(quest => quest.QuestId != accepted.Journal)),
                    "team-mission-ended-journal-must-not-return-on-fresh-login");
                int retiredKey = roster.KeyFor(peer.Owner);
                Require(peer.Wire.Received.OfType<SimpleItemFullUpdateMessage>().All(item => item.Identity.Instance != retiredKey),
                    "team-mission-ended-key-must-not-return-on-fresh-login");
            }
            record("team-kill-person", new { questId, actor = attacker.Owner, outside = outside.Owner,
                target = npc.Instance, sharedNpcDeath = true, acceptingMissionReward = !companionOnly,
                companionDisconnectedDuringCompletion = !companionOnly });
            foreach (TeamMissionClient member in new[] { lead, peer })
                MoveTeamFixture(member, fixture, parameters.OriginPlayfield, parameters.OriginX, parameters.OriginY, parameters.OriginZ);

            bool ReadKillMarker(string suffix) => missions.ReadCharacter(lead.Owner).Flags.Any(flag => flag.QuestId == questId
                && flag.FlagKey.StartsWith("mission-token:", StringComparison.Ordinal)
                && flag.FlagKey.EndsWith(":" + suffix, StringComparison.Ordinal) && flag.Value == "1");
        }
    }

    static void PrepareConnectedMeleeFixture(TeamMissionClient actor)
    {
        actor.Wire.Send(new LookAtMessage { Identity = actor.Character, Target = actor.Character }, actor.Owner);
        // The fixture's ordinary unarmed weapon can be low QL. Add damage through the
        // normal melee stat so an ordinary swing is enough to exercise kill credit.
        foreach ((string stat, int value) in new[] { ("MartialArts", 1500), ("PhysicalInit", 1000),
                     ("MeleeDamageModifier", 2000), ("Health", 1000000) })
        {
            actor.Wire.Send(new TextMessage { Message = new ChatMessage { Text = FormattableString.Invariant(
                $".set {stat} {value}") } }, actor.Owner);
            actor.Wire.Wait<ChatTextMessage>(message => message.Text.StartsWith("Set " + stat + " (", StringComparison.Ordinal));
        }
    }
}
#endif
