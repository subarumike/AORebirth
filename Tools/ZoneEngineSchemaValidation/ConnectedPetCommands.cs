#if MISSION_CHEST_CONNECTED_TESTS
using System.Security.Cryptography;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Characters;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Pets;
using ZoneEngine_New.Core.WorldSimulation;

static partial class ConnectedAcceptanceSmoke
{
    // Real zone feedback is observable over the existing fixture transport. A registered
    // ChatEngine has no authenticated chat subscriber here, so it cannot prove text delivery.
    public static void ValidatePetCommands(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        const int headquarters = 4347, nano = 273300, shell = 273301;
        string chatBinary = Path.Combine(Path.GetDirectoryName(loginBinary)!, "ChatEngine.dll");
        VerifyTeamEnginePaths(zoneBinary, loginBinary, worldBinary, chatBinary);
        var endpoint = new MySqlConnectionStringBuilder(connection.ConnectionString);
        Require(endpoint.Server == "127.0.0.1" && endpoint.Database == DisposableSchemaDatabase.DatabaseName
            && endpoint.Port == new MySqlConnectionStringBuilder(fixture.ConnectionString).Port, "pet-disposable-only");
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
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        var point = data.GetPlayfieldSpawns(headquarters).Spawns.Single(row => row.HashText == "DRJE").Position;
        PortalActor Actor(int id) => new(id, headquarters, new(point[0], point[1], point[2]),
            Side: 2, Level: 220, Expansions: 2047);
        var owner = Actor(32640);
        var other = Actor(32641);
        foreach (var actor in new[] { owner, other })
        {
            SeedPortalActor(connection, password, actor, inventory, items);
            Require(FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM login l JOIN stats s ON s.Instance=l.Id WHERE l.Id={actor.Id} AND l.GM=0 AND s.Type=50000 AND s.StatId={(int)CharacterStat.GmLevel} AND s.StatValue=0") == 1,
                "pet-ordinary-character");
        }
        foreach (var (stat, value) in new Dictionary<CharacterStat, int>
        {
            [CharacterStat.Profession] = (int)Profession.Bureaucrat, [CharacterStat.TitleLevel] = 7,
            [CharacterStat.NanoPool] = 1800, [CharacterStat.CurrentNano] = 8000, [CharacterStat.MaxNanoEnergy] = 8000,
            [CharacterStat.Specialization] = 15, [CharacterStat.NanoFocusLevel] = 64,
            [CharacterStat.MaterialCreation] = 2000, [CharacterStat.SpaceTime] = 2000,
            [CharacterStat.NanoCInit] = 1500, [CharacterStat.Intelligence] = 780, [CharacterStat.Psychic] = 780
        })
            FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{owner.Id},{(int)stat},{value}) ON DUPLICATE KEY UPDATE StatValue={value}");
        FixtureSql.Execute(connection, $"INSERT INTO charactersuploadednanos (CharacterId,NanoId) VALUES ({owner.Id},{nano})");
        data.ReleasePlayfieldCache(headquarters);

        using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameData, world: true);
        using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameData);
        using var chat = new ConnectedEngineProcess(chatBinary, false, fixture, gameData, chat: true);
        using var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, gameData);
        CheckChat();
        using (var peer = EnterPortalActor(fixture, password, out _, other))
        using (var client = EnterPortalActor(fixture, password, out _, owner))
        {
            peer.ReceiveWhileMoving();
            client.ReceiveWhileMoving();
            Require(ReadPortalSelf(client, owner).PlayfieldId == headquarters && ReadPortalSelf(peer, other).PlayfieldId == headquarters
                && !persistence.LoadCarriedItems(owner.Id).Any(row => row.HighId == shell), "pet-source");
            client.Send(new CharacterActionMessage { Identity = owner.Character, Target = owner.Character,
                Action = CharacterActionType.CastNano, Parameter2 = nano }, owner.Id);
            var cast = client.Wait<CharacterActionMessage>(m => m.Identity == owner.Character
                && m.Action == CharacterActionType.FinishNanoCasting && m.Parameter2 == nano, trace: false);
            Require(cast.Parameter1 == 1, "pet-shell-cast");
            Until(() => persistence.LoadCarriedItems(owner.Id).Any(row => row.HighId == shell), "pet-shell-created");
            var item = persistence.LoadCarriedItems(owner.Id).Single(row => row.HighId == shell);
            Require(item.ContainerType == (int)IdentityType.Inventory && item.Quality == 215 && item.StackCount == 1,
                "pet-single-ql215-shell");
            var slot = new Identity { Type = IdentityType.Inventory, Instance = item.ContainerPlacement };
            client.Send(new LookAtMessage { Identity = owner.Character, Target = owner.Character, ReturnInfo = 1 }, owner.Id);
            client.Send(new GenericCmdMessage { Identity = owner.Character, User = owner.Character, Count = 21,
                Action = GenericCmdAction.Use, Target = [slot] }, owner.Id);
            Identity pet = client.Wait<AddPetMessage>(m => m.Identity == owner.Character, trace: false).PetIdentity;
            bool Guardian(SimpleCharFullUpdateMessage m) => m.Identity == pet && m.Name == "CEO Guardian"
                && m.MonsterData == 227701 && m.Level == 215 && m.OwnerInstance == owner.Id;
            var update = peer.Received.OfType<SimpleCharFullUpdateMessage>().FirstOrDefault(m => m.Identity == pet)
                ?? peer.Wait<SimpleCharFullUpdateMessage>(m => m.Identity == pet, trace: false);
            Console.WriteLine($"INTERACTION_PET={update.Name} BODY={update.MonsterData} LEVEL={update.Level} OWNER={update.OwnerInstance}");
            Require(Guardian(update), "pet-summon-body-owner");
            Until(() => !persistence.LoadCarriedItems(owner.Id).Any(row => row.HighId == shell), "pet-shell-consumed");

            void Order(ConnectedWireClient sender, PortalActor actor, PetCommandCode command)
                => sender.Send(new PetCommandMessage { Identity = actor.Character, Unknown2 = (int)command,
                    Identities = [pet], Name = string.Empty }, actor.Id);
            bool Report(FormatFeedbackMessage m) => m.FormattedMessage.Contains("CEO Guardian: Health:", StringComparison.Ordinal);
            Order(peer, other, PetCommandCode.Report);
            Order(peer, other, PetCommandCode.Terminate);
            peer.Send(new LookAtMessage { Identity = other.Character, Target = other.Character, ReturnInfo = 0 }, other.Id);
            peer.Wait<InfoPacketMessage>(m => m.Identity == other.Character, trace: false);
            Order(client, owner, PetCommandCode.Wait);
            Order(client, owner, PetCommandCode.Follow);
            Order(client, owner, PetCommandCode.Report);
            client.Wait<FormatFeedbackMessage>(m => m.Identity == owner.Character && Report(m), trace: false);
            Order(client, owner, PetCommandCode.Terminate);
            client.Wait<RemovePetMessage>(m => m.Identity == owner.Character && m.PetIdentity == pet, trace: false);
            Order(client, owner, PetCommandCode.Terminate);
            _ = client.ObserveFor(TimeSpan.FromMilliseconds(500)).Count();
            _ = peer.ObserveFor(TimeSpan.FromMilliseconds(500)).Count();
            Require(client.Received.OfType<AddPetMessage>().Count(m => m.PetIdentity == pet) == 1
                && client.Received.OfType<RemovePetMessage>().Count(m => m.PetIdentity == pet) == 1
                && !peer.Received.OfType<AddPetMessage>().Any() && !peer.Received.OfType<RemovePetMessage>().Any()
                && !peer.Received.OfType<FormatFeedbackMessage>().Any(Report), "pet-exclusive-owner");
            CheckChat();
            ChestLogout(client, connection, owner.Id);
            ChestLogout(peer, connection, other.Id);
        }
        zone.Stop();
        chat.Stop();
        login.Stop();
        world.Stop();
        Require(!persistence.LoadCarriedItems(owner.Id).Any(row => row.HighId == shell), "pet-no-restored-shell");
        Console.WriteLine("CONNECTED_PET_COMMANDS=PASS GM=0 CEGU=215 CAST=YES SHELL=CONSUMED OWNER_REPORT=YES OTHER=REFUSED TERMINATE=ONCE CHAT_REGISTERED=YES CHAT_DELIVERY=UNVERIFIED");

        void CheckChat() => WaitForTeamWorldStatus(fixture, state =>
            state.GetProperty("instances").EnumerateArray().Any(instance => instance.GetProperty("connected").GetBoolean()
                && instance.GetProperty("role").GetString() == "RoleChat") ? "chat" : null, "pet-chat-registration");
    }
}
#endif
