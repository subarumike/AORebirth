#if MISSION_CHEST_CONNECTED_TESTS
using System.Security.Cryptography;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Characters;
using AORebirth.Database.Domain.Missions;
using AORebirth.Database.Domain.Quests;
using AORebirth.Interfaces.Persistence.Missions;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.WorldSimulation;

static partial class ConnectedAcceptanceSmoke
{
    // The fixture seeds two existing journals and two independent organizations. Saved
    // positions exercise the shared HQ model, without claiming city or raid admission.
    public static void ValidateInteractions(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        const int headquarters = 4347;
        const int cash = 27_000_000;
        var endpoint = new MySqlConnectionStringBuilder(connection.ConnectionString);
        Require(endpoint.Server == "127.0.0.1" && endpoint.Database == DisposableSchemaDatabase.DatabaseName
            && endpoint.Port == new MySqlConnectionStringBuilder(fixture.ConnectionString).Port, "interactions-disposable-only");
        fixture.ConfigureOwnedWorld(multiplayer: true);
        EnsureChestFixtureTable(connection, "charactersperks", wholeFile: true);
        foreach (string table in new[] { "organizations", "vendors", "vendortemplate", "shopinventorytemplates" })
            EnsureChestFixtureTable(connection, table);

        string gameData = GameDataPaths.ResolveRuntimeRoot();
        DestinationsCatalog.Instance.ConfigureRoot(gameData);
        var logger = new SilentLogger();
        var data = new GameDataStore(logger, TeleportDestinationCatalog.Load(gameData, logger));
        var items = new ItemTemplateCatalog(data, logger);
        var persistence = new MySqlCharacterPersistenceDao(fixture.Open);
        var inventory = new MySqlInventoryRepository(logger, persistence);
        IMissionDao missions = new MySqlMissionDao(() => fixture.Open());
        var quests = new MySqlCharacterQuestDao(() => fixture.Open());
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        var point = data.GetPlayfieldSpawns(headquarters).Spawns.Single(row => row.HashText == "DRJE").Position;
        PortalActor Actor(int id) => new(id, headquarters, new(point[0], point[1], point[2]),
            Side: 2, Level: 220, Expansions: 2047);
        var first = Actor(32610);
        var second = Actor(32611);
        var actors = new[] { first, second };
        foreach (var actor in actors)
        {
            SeedPortalActor(connection, password, actor, inventory, items);
            FixtureSql.Execute(connection, $"INSERT INTO organizations (Id,Creation,Name,LeaderId,GovernmentForm,CityID) VALUES ({Org(actor)},UTC_TIMESTAMP(),'DemoOrg{actor.Id}',{actor.Id},1,{City(actor)})");
            foreach (var (stat, value) in new[] { (CharacterStat.Clan, Org(actor)), (CharacterStat.ClanLevel, 0), (CharacterStat.Cash, cash) })
                FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{actor.Id},{(int)stat},{value}) ON DUPLICATE KEY UPDATE StatValue={value}");
            Require(FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM login l JOIN stats s ON s.Instance=l.Id WHERE l.Id={actor.Id} AND l.GM=0 AND s.Type=50000 AND s.StatId={(int)CharacterStat.GmLevel} AND s.StatValue=0") == 1,
                "interactions-ordinary-character");

            long now = DateTime.UtcNow.Ticks;
            string key = actor == first ? "QAS:104867" : "QAS:105269";
            missions.Execute(actor.Id, actor.Account, tx =>
            {
                tx.SaveMission(new MissionKeyData(actor.Id, key), new MissionStateData
                {
                    CharacterId = actor.Id, QuestId = key, State = MissionLifecycleState.Active, CurrentStepId = "active",
                    OfferedAtUtcTicks = now, AcceptedAtUtcTicks = now, CreatedAtUtcTicks = now, UpdatedAtUtcTicks = now
                });
                return true;
            });
            quests.SaveCharacterQuest(new CharacterQuestRow
            {
                CharacterId = actor.Id, QuestId = actor == first ? "NVMW" : "CGOO", State = 1, Source = 0,
                RequiredCount = 1, AssignedAtUtcTicks = now, UpdatedAtUtcTicks = now
            });
        }
        data.ReleasePlayfieldCache(headquarters);

        // Check the captured shop publications separately from stock and purchases.
        var observers = new[]
        {
            new PortalActor(32613, 655, new(3239, 35.91f, 787), Side: 2, Level: 220, Expansions: 2047),
            new PortalActor(32614, 4364, new(145, 100.9f, 154), Side: 2, Level: 220, Expansions: 2047),
            new PortalActor(32615, 6013, new(613, 310, 523), Side: 2, Level: 220, Expansions: 2047)
        };
        foreach (var observer in observers)
            SeedPortalActor(connection, password, observer, inventory, items);

        // Multi-playfield sessions use the fixture's bounded initial and recent engine logs.
        string artifacts = Path.Combine(ArtifactRoot(), Path.GetFileName(fixture.DirectoryPath));
        int previous = 0;
        foreach (bool cold in new[] { false, true })
        {
            using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameData, world: true);
            using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameData);
            using var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, gameData, artifactDirectory: artifacts);
            Require(zone.Id != previous, "interactions-distinct-zone-process");
            previous = zone.Id;
            using (var peer = EnterPortalActor(fixture, password, out _, second))
            {
                using (var lead = EnterPortalActor(fixture, password, out _, first))
                {
                    var npc = Check(lead, first);
                    var otherNpc = Check(peer, second);
                    if (!cold)
                    {
                        Open(lead, first, npc);
                        Open(peer, second, otherNpc);
                        Quote(lead, first, npc);
                        Close(lead, first, npc, 0);
                        _ = peer.ObserveFor(TimeSpan.FromMilliseconds(300)).Count();
                        Require(!peer.Received.OfType<KnuBotCloseChatWindowMessage>().Any(), "interactions-owner-close");
                        Quote(peer, second, otherNpc);
                        Close(peer, second, otherNpc, 2);
                    }
                    else
                        ChestLogout(lead, connection, first.Id);
                }
                if (!cold)
                {
                    WaitForTeamWorldStatus(fixture, state => state.GetProperty("leases").EnumerateArray().Any(lease =>
                        lease.GetProperty("character").GetInt32() == first.Id && lease.GetProperty("linkDead").GetBoolean()
                        && lease.GetProperty("playfield").GetInt32() == headquarters) ? "link-dead" : null, "interactions-link-dead");
                    var ticket = Authorize(fixture, password, first.Account, first.Id, awaitLoginOnlineClear: false);
                    using var reconnect = EnterChestTicket(ticket, fixture.ZonePort);
                    _ = Check(reconnect, first);
                    ChestLogout(reconnect, connection, first.Id);
                }
                ChestLogout(peer, connection, second.Id);
            }
            if (!cold)
            {
                CheckMachines(observers[0], [297426, 297427, 297428, 297429, 297430, 297431]);
                CheckMachines(observers[1], [256457, 287037]);
                CheckMachines(observers[2], [275511], supplier: true);
            }
            zone.Stop();
            login.Stop();
            world.Stop();
            foreach (var actor in actors)
            {
                Require(FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM organizations WHERE Id={Org(actor)} AND CityID={City(actor)} AND LeaderId={actor.Id}") == 1,
                    "interactions-org-owner");
                Require(FixtureSql.Scalar(connection, $"SELECT StatValue FROM stats WHERE Type=50000 AND Instance={actor.Id} AND StatId={(int)CharacterStat.Cash}") == cash,
                    "interactions-no-debit");
                Require(missions.GetMissions(actor.Id).Count(m => m.State == MissionLifecycleState.Active
                    && m.QuestId == (actor == first ? "QAS:104867" : "QAS:105269")) == 1
                    && !persistence.LoadCarriedItems(actor.Id).Any(item => item.LowId is 285612 or 301647),
                    "interactions-no-reward");
            }
        }
        Console.WriteLine("CONNECTED_INTERACTIONS=PASS GM=0 SAVED_HQ=4347 ORGS=2 QAS=4 RECONNECT=YES COLD=YES DEBIT=0 GRANTS=0");

        void CheckMachines(PortalActor observer, int[] expected, bool supplier = false)
        {
            using var client = EnterPortalActor(fixture, password, out _, observer);
            client.ReceiveWhileMoving();
            Require(ReadPortalSelf(client, observer).PlayfieldId == observer.Playfield, "interactions-shop-playfield");
            _ = client.ObserveFor(TimeSpan.FromMilliseconds(550)).Count();
            foreach (int template in expected)
            {
                bool Match(VendingMachineFullUpdateMessage message) => message.PlayfieldId == observer.Playfield
                    && message.Stats.Any(s => s.Value1 == CharacterStat.ACGItemTemplateID && s.Value2 == template);
                var machine = client.Received.OfType<VendingMachineFullUpdateMessage>().FirstOrDefault(Match)
                    ?? client.Wait<VendingMachineFullUpdateMessage>(Match, trace: false);
                Require(supplier ? client.Received.OfType<SimpleCharFullUpdateMessage>().Any(m =>
                        m.Identity == machine.NpcIdentity && m.Name == "Outzone Supplier")
                    : machine.NpcIdentity == Identity.None, $"interactions-shop-owner-{template}");
            }
            Require(!client.Received.OfType<ShopUpdateMessage>().Any(), "interactions-unsolicited-stock");
            Console.WriteLine($"INTERACTION_VENDING={observer.Playfield} TEMPLATES={string.Join(",", expected)}");
            ChestLogout(client, connection, observer.Id);
        }

        static int Org(PortalActor actor) => 70_000 + actor.Id;
        static int City(PortalActor actor) => 80_000 + actor.Id;

        Identity Check(ConnectedWireClient client, PortalActor actor)
        {
            client.ReceiveWhileMoving();
            Require(ReadPortalSelf(client, actor).PlayfieldId == headquarters, "interactions-saved-hq");
            client.Send(new LookAtMessage { Identity = actor.Character, Target = actor.Character, ReturnInfo = 0 }, actor.Id);
            var info = client.Wait<InfoPacketMessage>(m => m.Identity == actor.Character, trace: false);
            Console.WriteLine($"INTERACTION_INSPECT={actor.Id} TYPE={info.Type} ORG={(info.Info as CharacterInfoPacket)?.OrganizationId} RANK={(info.Info as CharacterInfoPacket)?.OrganizationRank}");
            Require(info.Type == InfoPacketType.CharacterOrg && info.Info is CharacterInfoPacket org
                && org.OrganizationId == Org(actor) && org.CityPlayfieldId == City(actor) && org.OrganizationRank == "President", "interactions-inspect-org");
            bool Jefferson(SimpleCharFullUpdateMessage actorUpdate) => actorUpdate.Name == "Dr. Jefferson"
                && actorUpdate.MonsterData == 256393 && actorUpdate.Level == 215;
            var npc = client.Received.OfType<SimpleCharFullUpdateMessage>().FirstOrDefault(Jefferson)
                ?? client.Wait<SimpleCharFullUpdateMessage>(Jefferson, trace: false);
            _ = client.ObserveFor(TimeSpan.FromMilliseconds(400)).Count();
            var updates = client.Received.OfType<QuestFullUpdateMessage>().ToArray();
            var entries = updates.SelectMany(message => message.Quests).ToArray();
            int qas = actor == first ? 104867 : 105269;
            Console.WriteLine($"INTERACTION_RESTORE={actor.Id} JOURNALS={string.Join(",", entries.Select(q => q.Unknown24))} NOTIFY={string.Join(",", updates.Select(m => m.Announcement))}");
            Require(entries.Length == 2 && updates.All(m => m.Identity == actor.Character && m.Announcement == 0)
                && entries.All(q => q.UnknownId2 == actor.Character && q.Unknown20 == 0 && q.Unknown21 == 0),
                "interactions-exclusive-journal");
            Require(entries.All(q => (q.QuestActions.Single().UnknownId7.Instance ^ q.UnknownArray1.Single())
                == (actor == first ? 0x48000000 : 0x18000000)), "interactions-action-slot");
            var display = entries.Single(q => q.Unknown24 == qas);
            var action = display.QuestActions.Single();
            var icon = display.MissionItemData.Single();
            Require(display.UnknownHash1 == (actor == first ? "6FBN" : "6X6L") && icon.LowId == (actor == first ? 285612 : 301647)
                && icon.HighId == icon.LowId && icon.Ql == 1 && action.Version == (actor == first ? 24 : 1)
                && action.PlayfieldId.Instance == (actor == first ? 4001 : 4605)
                && action.UnknownId2.Instance == (actor == first ? 104867 : 0x45513033), "interactions-journal-display");
            var template = entries.Single(q => q.Unknown24 == (actor == first ? 102586 : 102693));
            Require(template.ShortInfo == (actor == first ? "Return complete necklace" : "Convince Tapiolainen")
                && template.QuestActions.Single().Version == (actor == first ? 6 : 1), "interactions-journal-template");
            Console.WriteLine($"INTERACTION_OWNER={actor.Id} ORG={Org(actor)} MEMBER_PACKET=YES JOURNALS={template.Unknown24},{qas}");
            return npc.Identity;
        }

        static void Open(ConnectedWireClient client, PortalActor actor, Identity target)
        {
            client.Send(new KnuBotOpenChatWindowMessage { Identity = actor.Character, Target = target }, actor.Id);
            var open = client.Wait<KnuBotOpenChatWindowMessage>(m => m.Target == target, trace: false);
            var text = client.Wait<KnuBotAppendTextMessage>(m => m.Target == target, trace: false);
            var list = client.Wait<KnuBotAnswerListMessage>(m => m.Target == target, trace: false);
            Require(open.Unknown2 == 0 && open.Unknown3 == 0 && text.Text == "Yes? "
                && list.DialogOptions.Select(option => option.Text).SequenceEqual(
                    new[] { "Who are you?", "How can I get into the Clinique Plastique?", "Goodbye" }), "interactions-opening");
        }

        static void Quote(ConnectedWireClient client, PortalActor actor, Identity target)
        {
            client.Send(new KnuBotAnswerMessage { Identity = actor.Character, Target = target, Answer = 1 }, actor.Id);
            var quote = client.Wait<KnuBotAppendTextMessage>(m => m.Target == target, trace: false);
            var list = client.Wait<KnuBotAnswerListMessage>(m => m.Target == target, trace: false);
            Require(quote.Text.EndsWith("25,000,000 credits to be exact. ", StringComparison.Ordinal)
                && list.DialogOptions.Select(option => option.Text).SequenceEqual(
                    new[] { "That's fine, I would like to get access!", "Who are you?", "Goodbye" }), "interactions-quote");
        }

        static void Close(ConnectedWireClient client, PortalActor actor, Identity target, int answer)
        {
            client.Send(new KnuBotAnswerMessage { Identity = actor.Character, Target = target, Answer = answer }, actor.Id);
            _ = client.Wait<KnuBotCloseChatWindowMessage>(m => m.Target == target, trace: false);
            client.Send(new KnuBotCloseChatWindowMessage { Identity = actor.Character, Target = target }, actor.Id);
            _ = client.ObserveFor(TimeSpan.FromMilliseconds(300)).Count();
            Require(client.Received.OfType<KnuBotCloseChatWindowMessage>().Count(m => m.Target == target) == 1
                && !client.Received.OfType<N3TeleportMessage>().Any(), "interactions-close-once");
        }
    }
}
#endif
