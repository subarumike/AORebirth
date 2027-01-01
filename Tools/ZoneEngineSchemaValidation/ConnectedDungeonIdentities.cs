#if MISSION_CHEST_CONNECTED_TESTS
using System.Text.Json;
using AORebirth.Database.Domain.Characters;
using AORebirth.Database.Domain.Missions;
using AORebirth.Database.Domain.Quests;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Quests.Dungeons;

static partial class ConnectedAcceptanceSmoke
{
    static readonly (int Lead, int Peer, string Difficulty)[] IdentityCrews =
        [(TeamLead, TeamPeer, "Easy"), (9966, 9967, "Medium"), (9968, 9969, "Hard")];

    static void ValidateDungeonIdentities(string zoneBinary, string loginBinary, string worldBinary, string chatBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection, string password, GameDataStore data,
        string gameDataRoot, string artifacts)
    {
        // Only the existing isolated, empty fixture may be initialized with these counters.
        const int firstItem = 2128876528;
        Require(connection.Database == DisposableSchemaDatabase.DatabaseName
            && FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM characters") == 0
            && FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM item_instances") == 0, "dungeon-identity-fixture");
        FixtureSql.Execute(connection, "INSERT INTO generatedmissionsequences (SequenceName,NextIdentity,MaximumIdentity) "
            + "VALUES ('offer',1431736320,1442840575),('quest',1342177280,1358954495),('playfield',1441792,1507327) "
            + "ON DUPLICATE KEY UPDATE SequenceName=VALUES(SequenceName)");
        FixtureSql.Execute(connection, $"UPDATE item_instance_id_sequence SET NextInstanceId={firstItem} WHERE Id=1");
        Require(FixtureSql.Scalar(connection, "SELECT NextInstanceId FROM item_instance_id_sequence WHERE Id=1") == firstItem,
            "dungeon-identity-initial-item-block");
        var terminal = SeedTeamPlayers(connection, password, data, assigned: false, dungeonIdentities: true);
        Require(FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM login WHERE GM<>0") == 0, "dungeon-identities-gm");
        using var evidence = new StreamWriter(Path.Combine(artifacts, "dungeon-identities.jsonl")) { AutoFlush = true };
        void Record(string phase, object detail)
        {
            string line = JsonSerializer.Serialize(new { phase, detail });
            evidence.WriteLine(line);
            Console.WriteLine("CONNECTED_DUNGEON_IDENTITY=" + line);
        }

        var quests = new MySqlCharacterQuestDao(() => fixture.Open());
        var missions = new MySqlMissionDao(() => fixture.Open());
        var inventory = new MySqlCharacterPersistenceDao(() => fixture.Open());
        var runs = new List<TeamAcceptedMission>();
        var assignedKeys = new Dictionary<int, int>();
        TeamMissionClient Login(int owner, int field)
        {
            var (ticket, port) = AuthorizeTeam(fixture, password, owner);
            return new TeamMissionClient(owner, ticket, port, field);
        }

        void Remember(TeamAcceptedMission run)
        {
            int field = run.Parameters.DungeonPlayfield;
            Require(field is >= 0x360000 and <= 0x36ffff && QuestDungeonIds.IsDungeonPlayfield(field)
                && runs.All(other => other.Parameters.DungeonPlayfield != field && other.Row.QuestId != run.Row.QuestId),
                "invalid-or-colliding-mission-playfield-" + field);
            runs.Add(run);
            Record("accepted", new { run.Row.QuestId, field, run.Row.OwnerId, journal = run.Journal.Instance });
        }

        // Pin both LE playfields to one Zone before B registers. The terminal clients then
        // start on B and issue their own requests against the same MySQL sequence.
        void Accept(ConnectedEngineProcess zoneA)
        {
            using var lead = Login(TeamLead, AssignedOrigin);
            using var peer = Login(TeamPeer, TeamRemotePlayfield);
            FormTeam(lead, peer, fixture);
            using var zoneB = new ConnectedEngineProcess(zoneBinary, false, fixture, gameDataRoot,
                zonePort: fixture.SecondZonePort, instanceName: TeamZoneB, artifactDirectory: artifacts);
            using var solo = Login(TeamOutsider, TeamOriginPlayfield);
            WaitForOwnedTeamLeases([lead, peer, solo], fixture);
            Require(lead.Port == peer.Port && lead.Port == zoneA.Port && solo.Port == zoneB.Port
                && zoneA.Id != zoneB.Id, "dungeon-identity-independent-zone-hosts");
            var soloOffer = SelectTeamOffer(RollTeamOffers(solo, terminal, missions, connection, 1, 1, Record, grouped: false));
            for (int i = 0; i < IdentityCrews.Length; ++i)
            {
                var crew = IdentityCrews[i];
                using var next = i == 0 ? null : Login(crew.Lead, AssignedOrigin);
                using var partner = i == 0 ? null : Login(crew.Peer, TeamRemotePlayfield);
                var puller = next ?? lead;
                var recipient = partner ?? peer;
                if (i != 0)
                    FormTeam(puller, recipient, fixture);
                var recruiter = puller.Wire.Received.OfType<SimpleCharFullUpdateMessage>().FirstOrDefault(n => n.Name == "Unicorn Recruiter")
                    ?? puller.Wire.Wait<SimpleCharFullUpdateMessage>(n => n.Name == "Unicorn Recruiter");
                puller.Wire.Send(new KnuBotOpenChatWindowMessage { Identity = puller.Character, Target = recruiter.Identity }, puller.Owner);
                void Choose(int index) => puller.Wire.Send(new KnuBotAnswerMessage
                    { Identity = puller.Character, Target = recruiter.Identity, Answer = index }, puller.Owner);
                puller.Wire.Wait<KnuBotAnswerListMessage>(m => m.Target == recruiter.Identity && m.DialogOptions.Length == 2);
                Choose(0);
                puller.Wire.Wait<KnuBotAnswerListMessage>(m => m.Target == recruiter.Identity && m.DialogOptions.Length == 4);
                int pullerMark = puller.Wire.Received.Count;
                int recipientMark = recipient.Wire.Received.Count;
                if (i == 0)
                {
                    Record("simultaneous", new { assignedZone = zoneA.Id, soloZone = zoneB.Id, firstItem, gm = 0 });
                    Parallel.Invoke(() => Choose(0), () => SendTeamAccept(solo, soloOffer));
                }
                else
                    Choose(i);

                var response = puller.Wire.Wait<MessageBody>(m => m is QuestFullUpdateMessage { Quests.Length: 1 }
                    || m is KnuBotCloseChatWindowMessage);
                if (response is KnuBotCloseChatWindowMessage refusal)
                    throw new FixtureFailure("dungeon-identity-recruiter-rejected-" + crew.Difficulty + "-" + refusal.Text);
                var announced = (QuestFullUpdateMessage)response;
                var journal = announced.Quests.Single().QuestId;
                var remote = recipient.Wire.Wait<QuestFullUpdateMessage>(m => m.Quests.Any(q => q.QuestId == journal));
                var row = quests.LoadGeneratedForCharacter(puller.Owner).Single();
                var selected = JsonSerializer.Deserialize<QuestTemplate>(row.DefinitionJson, QuestTemplate.JsonOptions)?.TeamSelection;
                if (selected?.Dungeon == null || selected.Offer.Difficulty != crew.Difficulty
                    || !selected.CharacterIds.Order().SequenceEqual(new[] { crew.Lead, crew.Peer }))
                    throw new FixtureFailure("dungeon-identity-assigned-binding");
                Require(puller.Playfield != recipient.Playfield, "assigned-key-split-playfields");
                assignedKeys.Add(puller.Owner, CheckAssignedKey(puller, row.QuestId, announced, quests, inventory, Record, pullerMark));
                assignedKeys.Add(recipient.Owner, CheckAssignedKey(recipient, row.QuestId, remote, quests, inventory, Record, recipientMark));
                Require(assignedKeys.Values.All(key => key >= firstItem)
                    && assignedKeys.Values.Distinct().Count() == assignedKeys.Count, "assigned-key-distinct-high-instances");
                Record("crew", new { crew.Difficulty, crew.Lead, crew.Peer, puller.Playfield, remote = recipient.Playfield });
                Remember(new TeamAcceptedMission(row, new QuestDungeonParameters
                {
                    EntranceInstance = unchecked((int)selected.Offer.EntranceInstance),
                    EntrancePlayfield = selected.Offer.Playfield, DungeonPlayfield = selected.Dungeon.Playfield
                }, journal));
            }

            var entry = solo.Wire.Wait<QuestFullUpdateMessage>(m => m.Quests.Any(q => q.Unknown28 == 1)).Quests.Single();
            var soloRow = quests.LoadGeneratedForCharacter(solo.Owner).Single();
            if (!QuestDungeonParameters.TryParse(soloRow.AcgBuildingGeneratorJson, out var parameters) || parameters.IsTeam)
                throw new FixtureFailure("dungeon-identity-solo-parameters");
            Remember(new TeamAcceptedMission(soloRow, parameters, entry.QuestId));
            using var leader = Login(TeamThird, TeamOriginPlayfield);
            using var teammate = Login(TeamFourth, TeamOriginPlayfield);
            FormTeam(leader, teammate, fixture);
            var offer = SelectTeamOffer(RollTeamOffers(leader, terminal, missions, connection, 2, 2, Record));
            var team = AcceptConnectedTeam([leader, teammate], offer, missions, quests, inventory, Record);
            Require(team.Parameters.TeamRoster!.KeyInstanceIds.All(key => key >= firstItem), "dungeon-identity-high-item-keys");
            Remember(team);
            zoneB.Stop();
        }

        void RunEngines(bool cold)
        {
            string output = Path.Combine(artifacts, cold ? "restored" : "initial");
            Directory.CreateDirectory(output);
            using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameDataRoot, world: true, artifactDirectory: output);
            using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameDataRoot, artifactDirectory: output);
            using var chat = new ConnectedEngineProcess(chatBinary, false, fixture, gameDataRoot, chat: true, artifactDirectory: output);
            using var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, gameDataRoot,
                zonePort: fixture.ZonePort, instanceName: TeamZoneA, artifactDirectory: output);
            Record("topology", new { cold, world = world.Id, login = login.Id, chat = chat.Id, zone = zone.Id });
            if (cold)
            {
                var generator = new DungeonLayoutGenerator(data, new SilentLogger());
                foreach (var run in runs)
                    CheckDungeonRestoration(fixture, run, quests, inventory, assignedKeys, Login, generator, world, Record);
            }
            else
                Accept(zone);
            zone.Stop();
            chat.Stop();
            login.Stop();
            world.Stop();
        }

        RunEngines(false);
        Require(runs.Count == 5, "dungeon-identity-missing-acceptances");
        long highWater = FixtureSql.Scalar(connection, "SELECT NextIdentity FROM generatedmissionsequences WHERE SequenceName='playfield'");
        connection.Close();
        fixture.RestartOwnedMysql();
        Environment.SetEnvironmentVariable("AO_REBIRTH_MYSQL_CONNECTION", fixture.ConnectionString);
        using (var restored = fixture.Open())
        {
            Require(highWater == FixtureSql.Scalar(restored, "SELECT NextIdentity FROM generatedmissionsequences WHERE SequenceName='playfield'")
                && runs.All(run => run.Parameters.DungeonPlayfield - 0x200000 < highWater), "dungeon-sequence-restart");
            // Stage offline, unprivileged actors outside the real rolled entrances. Leave
            // the mission, journal, keys, team selection and generated layout untouched.
            foreach (var run in runs)
            {
                var (landing, _, _) = TeamEntranceApproach(data, run.Parameters);
                using var place = new MySqlCommand(
                    "UPDATE characters SET Playfield=@field,X=@x,Y=@y,Z=@z WHERE Id=@id AND Online=0", restored);
                place.Parameters.AddWithValue("@id", run.Row.OwnerId);
                place.Parameters.AddWithValue("@field", run.Parameters.EntrancePlayfield);
                place.Parameters.AddWithValue("@x", landing.xf);
                place.Parameters.AddWithValue("@y", landing.yf);
                place.Parameters.AddWithValue("@z", landing.zf);
                Require(place.ExecuteNonQuery() == 1, "offline-dungeon-entrance-stage-" + run.Row.OwnerId);
            }
        }
        RunEngines(true);
        Record("verified", new { count = runs.Count, highWater });
    }

    static int CheckAssignedKey(TeamMissionClient member, string questId, QuestFullUpdateMessage journal,
        MySqlCharacterQuestDao quests, MySqlCharacterPersistenceDao inventory, Action<string, object> record,
        int mark, int? previous = null)
    {
        int owner = member.Owner;
        var keys = inventory.LoadCarriedItems(owner).Where(item => item.ItemType == (int)IdentityType.MissionKey).ToArray();
        Require(keys.Length == 1, "assigned-key-count-" + owner);
        var item = keys[0];
        int keyId = item.InstanceId;
        Require(item.ContainerInstance == owner && item.LowId == 28577 && item.HighId == 28577
            && item.Quality == 1 && item.StackCount == 1 && (previous == null || previous == keyId)
            && quests.LoadKeyQuests([keyId]).TryGetValue(keyId, out string? link) && link == questId
            && quests.LoadForCharacter(owner).Single(q => q.QuestId == questId).State == (int)QuestState.Active
            && quests.LoadGeneratedForCharacter(owner).Single().QuestId == questId, "assigned-key-ownership-" + owner);

        Quest entry = journal.Quests.Single();
        Require(journal.Identity == member.Character && entry.Unknown28 == (previous == null ? 1 : 0)
            && entry.QuestIdentities.All(refId => refId.Unknown1.Type == IdentityType.MissionKey && refId.Unknown1.Instance == keyId)
            && entry.QuestIdentities.Select(refId => refId.Unknown2).SequenceEqual(new[] { 8, 4, 2 }),
            "assigned-key-personal-journal-" + owner);

        bool Named(SimpleItemFullUpdateMessage update) => update.Identity.Type == IdentityType.MissionKey
            && update.Identity.Instance == keyId && update.Instance == owner && update.Identitytype == (int)IdentityType.CanbeAffected
            && update.Name.TrimEnd('\0') == "Mission key to Alien Mothership"
            && update.Stats.Any(stat => stat.Value1 == CharacterStat.ACGItemTemplateID && stat.Value2 == item.LowId)
            && update.Stats.Any(stat => stat.Value1 == CharacterStat.ACGItemTemplateID2 && stat.Value2 == item.HighId)
            && update.Stats.Any(stat => stat.Value1 == CharacterStat.ACGItemLevel && stat.Value2 == item.Quality);

        if (previous == null)
        {
            var packets = member.Wire.Received.Skip(mark).ToList();
            int named = packets.FindIndex(m => m is SimpleItemFullUpdateMessage update && Named(update) && update.Unknown3 == 0x6F);
            int published = packets.IndexOf(journal);
            Require(named >= 0 && named + 1 < published && packets[named + 1] is ContainerAddItemMessage add
                && add.Identity == member.Character && add.SourceContainer.Type == IdentityType.OverflowWindow
                && add.Target.Type == IdentityType.OverflowWindow && add.Target.Instance == owner && add.TargetPlacement == 0x6F
                && packets.OfType<SimpleItemFullUpdateMessage>().Count(m => m.Identity.Type == IdentityType.MissionKey) == 1,
                "assigned-key-grant-before-journal-" + owner);
            record("assigned-key", new { owner, questId, keyId, member.Playfield, named, published });
        }
        else
        {
            var restored = member.Wire.Received.OfType<SimpleItemFullUpdateMessage>().FirstOrDefault(Named)
                ?? member.Wire.Wait<SimpleItemFullUpdateMessage>(Named);
            Require(restored.Unknown3 == item.ContainerPlacement, "assigned-key-restored-slot-" + owner);
            record("assigned-key-restored", new { owner, questId, keyId, item.ContainerPlacement });
        }
        return keyId;
    }

    static void CheckDungeonRestoration(DisposableSchemaDatabase fixture, TeamAcceptedMission run,
        MySqlCharacterQuestDao quests, MySqlCharacterPersistenceDao inventory, IReadOnlyDictionary<int, int> assignedKeys,
        Func<int, int, TeamMissionClient> login, DungeonLayoutGenerator generator,
        ConnectedEngineProcess world, Action<string, object> record)
    {
        int owner = run.Row.OwnerId;
        int field = run.Parameters.DungeonPlayfield;
        var saved = quests.LoadGeneratedForCharacter(owner).Single();
        Require(saved.QuestId == run.Row.QuestId && saved.DefinitionJson == run.Row.DefinitionJson
            && saved.AcgBuildingGeneratorJson == run.Row.AcgBuildingGeneratorJson, "dungeon-identity-changed-definition");
        var selected = JsonSerializer.Deserialize<QuestTemplate>(saved.DefinitionJson, QuestTemplate.JsonOptions)?.TeamSelection;
        DungeonLayout? layout = selected?.Dungeon is { } binding
            ? generator.GenerateAssigned(selected.Offer, field, binding.Seed, selected.PullerLevel)
            : generator.TryGenerate(run.Parameters, out var ordinary) ? ordinary : null;
        var exit = layout?.Geometry?.Doors.FirstOrDefault(d => d.IsExit)
            ?? throw new FixtureFailure("dungeon-identity-missing-exit");
        using var member = login(owner, run.Parameters.EntrancePlayfield);
        bool Restored(QuestFullUpdateMessage update) => update.Quests.Any(q => q.QuestId == run.Journal && q.Unknown28 == 0);
        QuestFullUpdateMessage Journal(TeamMissionClient client)
            => client.Wire.Received.OfType<QuestFullUpdateMessage>().FirstOrDefault(Restored)
                ?? client.Wire.Wait<QuestFullUpdateMessage>(Restored);
        var journal = Journal(member);
        if (selected != null)
        {
            CheckAssignedKey(member, saved.QuestId, journal, quests, inventory, record, 0, assignedKeys[owner]);
            foreach (int peer in selected.CharacterIds.Where(id => id != owner))
            {
                using var recipient = login(peer, TeamRemotePlayfield);
                CheckAssignedKey(recipient, saved.QuestId, Journal(recipient), quests, inventory, record, 0, assignedKeys[peer]);
            }
        }
        var entrance = new Identity { Type = IdentityType.MissionEntrance, Instance = run.Parameters.EntranceInstance };
        byte[] Enter()
        {
            int mark = member.Wire.Received.Count;
            if (selected == null)
                EnterChestEntrance(member.Wire, run.Parameters, world, owner);
            else
            {
                SendChestUse(member.Wire, entrance, owner);
                member.Wire.Wait<N3TeleportMessage>(m => m.Playfield.Instance == field);
                member.Wire.Wait<ZoneRedirectionMessage>();
            }
            var transfer = member.Wire.Received.Skip(mark).ToArray();
            Require(transfer.OfType<N3TeleportMessage>().Any(m => m.Playfield.Instance == field), "wrong-dungeon-entry-" + field);
            member.Follow(transfer.OfType<ZoneRedirectionMessage>().Single(), fixture, field);
            var entered = TeamWireLayout(member, field);
            Require(entered.GeneratorPayload is { Length: > 0 } && entered.PlayfieldId2.Instance == field,
                "dungeon-identity-entry-" + field);
            WaitForOwnedTeamLeases([member], fixture);
            return entered.GeneratorPayload;
        }
        record("restored", new { saved.QuestId, owner, field });
        var first = Enter();
        record("entry", new { saved.QuestId, field });
        // World presence can precede the first trigger sample. Stay at the landing through
        // the initial 500 ms zone grace so the exit is a crossing, not a spawn overlap.
        Thread.Sleep(1000);
        MoveToTeamObjective(member, exit.Position.X, exit.Position.Y, exit.Position.Z);
        FollowTeamDungeonExit(member, fixture, run.Parameters);
        WaitForOwnedTeamLeases([member], fixture);
        record("exit", new { saved.QuestId, member.Playfield });
        // Wait past the 750 ms entrance cooldown before making a new request.
        Thread.Sleep(800);
        Require(Enter().SequenceEqual(first), "dungeon-identity-reentry-layout-changed");
        record("reentry", new { saved.QuestId, field });
    }
}
#endif
