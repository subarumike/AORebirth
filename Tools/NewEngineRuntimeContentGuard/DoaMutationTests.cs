using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class DoaMutationTests
{
    private const string MissionPath = "AORebirth/Server/ZoneEngine_New/Core/Missions/GuardProbe.cs";
    private const string Generation = """
        {
          "FindItem": { "ItemHashes": ["FIND"] },
          "ReturnItem": { "ItemHashes": ["RETN"] },
          "RepairMachine": { "Source": { "ItemHashes": ["TOOL"] }, "Target": { "ItemHashes": ["FIXD"] } },
          "NpcObjectives": { "NpcHashes": ["BOSS"], "FindPersonNpcHashes": ["BOSS"] },
          "Population": { "RegularNpcHashes": ["BOSS"] },
          "ContentCoverage": {
            "FindItem": { "Status": "Provisional", "Gap": "More verified objective variants" },
            "ReturnItem": { "Status": "Provisional", "Gap": "More verified objective variants" },
            "RepairMachine": { "Status": "Provisional", "Gap": "More verified pairs" },
            "KillPerson": { "Status": "Provisional", "Gap": "More verified NPC families" },
            "FindPerson": { "Status": "Provisional", "Gap": "More verified NPC families" },
            "Population": { "Status": "Provisional", "Gap": "Verified family coverage by band" }
          }
        }
        """;

    internal static int Run(string root)
    {
        var cases = new (string Name, Action Check)[]
        {
            ("literal item identity", () => Block("class Test { const int KeyLowId = 3210; }", "DOA_LITERAL_CONTENT_IDENTITY")),
            ("direct content resolver", () => Block("class Test { bool Run() => data.TryResolveMobTemplate(\"F001\", ql, out _); }", "DOA_LITERAL_CONTENT_CALL")),
            ("inline objective pool", () => Block("class Test { string[] NpcHashes = [\"F001\"]; }", "DOA_FIXED_MISSION_POLICY")),
            ("content identity pattern", () => Block("class Test { bool Run(int itemLowId) => itemLowId is 3210; }", "DOA_LITERAL_CONTENT_BRANCH")),
            ("fixed floor parameter", () => Block("class Test { int FloorCount = 2; }", "DOA_FIXED_MISSION_POLICY")),
            ("silent objective fallback", () => Block("class Test { object Run() => row.NpcHash ?? \"F001\"; }", "DOA_FALLBACK_CONTENT")),
            ("recorded packet dependency", () => Block("class Test { object Run() => GeneratedMissionWire.CapturedBody(0); }", "DOA_RECORDED_PACKET_DEPENDENCY")),
            ("offer wire reader boundary", CheckOfferWireReader),
            ("offline packet files and fixture sources", CheckOfflinePacketSources),
            ("dungeon receives selected rewards from the mission reward module", CheckDungeonRewardSelection),
            ("team reward policy has no runtime fallback", CheckTeamRewardPolicyFallback),
            ("typed wire contract", () => Require(!Rules("enum WireCode { Quest = 0xDAC3 } class Test { int Read() => row.GetInt32(5); }").Any())),
            ("mission persistence boundary", () => Block("using MySqlConnector; class Test { object Open() => new MySqlConnection(); }", "DOA_MODULE_DEPENDENCY")),
            ("direct database access boundary", CheckDatabaseAccess),
            ("concrete DAO ownership", CheckConcreteDaoOwnership),
            ("gameplay dispatch boundary", CheckGameplayDispatch),
            ("mission acceptance and journal dispatch", CheckMissionDispatch),
            ("competing persistence contract", CheckCompetingPersistence),
            ("mission transaction service boundary", CheckTransactionBoundary),
            ("mission acceptance and objective transaction owners", CheckMissionTransactionOwners),
            ("team mission participant gates and roster version", CheckTeamMissionOwnership),
            ("cross-zone team commit requires an acknowledged seal and the original deadline", CheckCrossZoneTeamCommit),
            ("cross-zone team recovery stays within the planned operation or its recipient", CheckCrossZoneTeamRecovery),
            ("mission module access boundaries", CheckMissionModuleAccess),
            ("dungeon generation and reconstruction ownership", CheckDungeonModuleBoundaries),
            ("mission dungeon durable door ownership", CheckMissionDungeonDoorOwnership),
            ("versioned mission dungeon door identity", CheckMissionDungeonDoorIdentity),
            ("mission dungeon door policy authority", CheckMissionDungeonDoorPolicy),
            ("mission chest and trap durable state ownership", CheckMissionChestOwnership),
            ("versioned mission chest and trap snapshots", CheckMissionChestIdentity),
            ("mission chest lock and trap policy authority", CheckMissionChestPolicy),
            ("tradeskill policy stays in GameData", CheckTradeskillPolicy),
            ("tradeskill findings cannot inherit an exemption", CheckInheritedTradeskillPolicy),
            ("internal module dependencies", CheckModuleDependencies),
            ("project dependency boundary", CheckProjects),
            ("unchanged and introduced findings", CheckDiff),
            ("versioned layout exception", () => CheckHistoricalLayout(root)),
            ("direct catalog source dependencies", CheckDirectContentSources),
            ("single runtime content authority", CheckContentAuthority),
            ("unauthorized fallback catalogs", CheckCatalogFallback),
            ("required content validation boundary", CheckContentValidation),
            ("provisional catalog validation", CheckCoverage),
            ("recorded payload field", CheckRecordedPayload),
            ("key catalog validation", CheckKeyCatalog),
            ("authoritative references", CheckReferences)
        };
        int passed = 0;
        foreach (var test in cases)
        {
            try
            {
                test.Check();
                Console.WriteLine("PASS " + test.Name);
                passed++;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("FAIL " + test.Name + " " + exception.Message);
            }
        }
        Console.WriteLine($"DOA_MUTATION_TESTS={passed}/{cases.Length}");
        return passed == cases.Length ? 0 : 1;
    }

    private static void Block(string source, string rule) => Require(Rules(source).Contains(rule));
    private static IEnumerable<string> Rules(string source) => DoaRules.SourceIssues(MissionPath, Parse(source)).Select(issue => issue.Rule);
    private static SyntaxNode Parse(string source) => CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview)).GetRoot();
    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Expected architecture check did not hold.");
    }

    private static void CheckOfferWireReader()
    {
        const string rollService = "AORebirth/Server/ZoneEngine_New/Core/Missions/GeneratedMissionRollService.cs";
        const string offerCatalog = "AORebirth/Server/ZoneEngine_New/Core/Missions/Content/MissionOfferCatalog.cs";
        const string dao = "AORebirth/Libraries/Source/AORebirth.Database/Domain/Quests/MySqlCharacterQuestDao.cs";
        var read = Parse("class Test { object Run() => GeneratedMissionWire.Read(renamedInput); }");
        Require(DoaRules.SourceIssues(rollService, read).Any(issue => issue.Rule == "DOA_RECORDED_PACKET_DEPENDENCY"));
        Require(DoaRules.SourceIssues(offerCatalog, read).Any(issue => issue.Rule == "DOA_RECORDED_PACKET_DEPENDENCY"));
        Require(!DoaRules.SourceIssues(dao, read).Any());
        Require(!DoaRules.SourceIssues(rollService, Parse("class Test { object Run() => GeneratedMissionWire.Write(typedOffer); }")).Any());
    }

    private static void CheckOfflinePacketSources()
    {
        const string rule = "DOA_RECORDED_PACKET_DEPENDENCY";
        Block("""class Probe { object Read() => File.OpenRead(@"Recordings\Missions\raw-packets.csv"); }""", rule);
        Block("""class Probe { object Read() => File.OpenRead("capture/session.pcapng"); }""", rule);
        Require(HasIssue("Tests/Fixtures/Gameplay/Missions/Probe.cs", "class Probe {}", rule));
        Require(!HasIssue(MissionPath, "class Probe { object Read() => GeneratedMissionWire.Read(offer.FrozenWireBody); }", rule));
    }

    private static void CheckDungeonRewardSelection()
    {
        const string dungeon = "AORebirth/Server/ZoneEngine_New/Core/Quests/Dungeons/QuestDungeonService.cs";
        const string rule = "DOA_DUNGEON_REWARD_SELECTION";
        Require(HasIssue(dungeon, "class Probe { object Build(QuestRewardItem[]? teamChoices) => teamChoices[0]; }", rule));
        Require(HasIssue(dungeon, "class Probe { object Build(QuestRewardItem[] items) => items[Random.Next(items.Length)]; }", rule));
        Require(HasIssue(dungeon, "class Probe { object Build() => parameters.TeamRewardChoices?[0]; }", rule));
        Require(HasIssue(dungeon, "class Probe { object Build() => parameters.TeamRewardChoices.First(); }", rule));
        Require(HasIssue(dungeon, "class Probe { object Build() => Enumerable.First(parameters.TeamRewardChoices); }", rule));
        Require(!HasIssue(dungeon, "class Probe { object Build() => rewards.Select(offer, roster, parameters.TeamRewardChoices); }", rule));
        Require(!HasIssue(MissionPath, "class Probe { object Choose() => policy.Selection switch { FirstAdvertisedItem => teamChoices[0] }; }", rule));
        Require(HasIssue("AORebirth/Server/ZoneEngine_New/Core/MessageHandlers/GuardProbe.cs",
            "class Probe { void Handle() => rewards.TryFreezeTeamReward(offer, owner, out _, out _); }", "DOA_GAMEPLAY_IN_DISPATCH"));
    }

    private static void CheckTeamRewardPolicyFallback()
    {
        const string fallback = "DOA_FALLBACK_CONTENT";
        const string fixedPolicy = "DOA_FIXED_MISSION_POLICY";
        Block("class Probe { object Choose() => policy.TeamAcceptance ?? new TeamMissionRewardSelectionPolicy(); }", fallback);
        Block("class Probe { object Choose() => policy?.TeamAcceptance ?? fallbackPolicy; }", fallback);
        Block("class Probe { object Choose() => new Definition { Selection = Algorithm.FirstAdvertisedItem }; }", fixedPolicy);
        Require(!Rules("class Probe { object Choose() => policy.TeamAcceptance ?? throw new InvalidOperationException(); }").Any());
        Require(!Rules("class Probe { object Choose() => policy.Selection switch { Algorithm.FirstAdvertisedItem => choices[0] }; }").Any());
    }

    private static void CheckProjects()
    {
        Require(DoaRules.IsForbiddenRuntimeProjectReference("Tools/Probe/Probe.csproj"));
        Require(DoaRules.IsForbiddenRuntimeProjectReference("AORebirth/Server/ZoneEngine_New.Tests/ZoneEngine_New.Tests.csproj"));
        Require(DoaRules.IsForbiddenRuntimeProjectReference("AORebirth/Server/WorldEngine/WorldEngine.csproj"));
        Require(!DoaRules.IsForbiddenRuntimeProjectReference("AORebirth/Libraries/Source/AORebirth.Modules.Abstractions/AORebirth.Modules.Abstractions.csproj"));
    }

    private static void CheckDatabaseAccess()
    {
        Block("""class Probe { object Load() => storage.Execute("SELECT * FROM MissionOffers"); }""", "DOA_DIRECT_DATABASE_ACCESS");
        Block("""class Probe { string Write() => $"UPDATE MissionOffers SET Fee = {fee}"; }""", "DOA_DIRECT_DATABASE_ACCESS");
        Block("class Probe { object Open() => Connector.GetConnection(); }", "DOA_DIRECT_DATABASE_ACCESS");
        Block("class Probe { object Start() => connection.BeginTransaction(); }", "DOA_DIRECT_DATABASE_ACCESS");
        Block("using Connection = Npgsql.NpgsqlConnection; class Probe { object Open() => new Connection(cs); }", "DOA_DIRECT_DATABASE_ACCESS");

        const string dao = "AORebirth/Libraries/Source/AORebirth.Database/Domain/Missions/DaoProbe.cs";
        Require(!DoaRules.SourceIssues(dao,
            Parse("""using Dapper; class Probe { object Load() => connection.Query("SELECT * FROM MissionOffers"); }""")).Any());
        Require(!Rules("class Probe { object Read() => world.Query<Cell>(key); }").Any());
    }

    private static void CheckConcreteDaoOwnership()
    {
        Block("class Probe { object Data() => new MySqlMissionDao(factory); }", "DOA_CONCRETE_DAO");
        Block("class Probe(MySqlMissionDao dao) {}", "DOA_CONCRETE_DAO");
        Block("using Data = AORebirth.Database.Domain.Missions.MySqlMissionDao; class Probe { Data dao = new(factory); }", "DOA_CONCRETE_DAO");
        Require(!Rules("class Probe(IGeneratedMissionDao dao) { object Data() => dao.ReserveIdentities(sequence, count); }").Any());

        const string composition = "AORebirth/Server/ZoneEngine_New/Program.cs";
        Require(!DoaRules.SourceIssues(composition,
            Parse("class Program { void BuildRootServices() { services.AddSingleton<IGeneratedMissionDao>(_ => new MySqlMissionDao(() => new MySqlConnection(settings))); } }")).Any());
        Require(DoaRules.SourceIssues(composition,
            Parse("""class Program { void BuildRootServices() { services.AddSingleton(_ => connection.Execute("DELETE FROM MissionOffers")); } }"""))
            .Any(issue => issue.Rule == "DOA_DIRECT_DATABASE_ACCESS"));
    }

    private static void CheckGameplayDispatch()
    {
        const string handlers = "AORebirth/Server/ZoneEngine_New/Core/MessageHandlers/";
        const string dispatch = "class Probe(IMissionTerminalModule module) { public void Handle(QuestAlternativeMessage message, IZoneSession session) => module.Roll(message, session); }";
        Require(!DoaRules.SourceIssues(handlers + "QuestAlternativeMessageHandler.cs", Parse(dispatch)).Any());
        string withPolicy = dispatch.Replace("=> module.Roll(message, session);", "{ if (Flag()) module.Roll(message, session); }", StringComparison.Ordinal);
        Require(DoaRules.SourceIssues(handlers + "QuestAlternativeMessageHandler.cs", Parse(withPolicy))
            .Any(issue => issue.Rule == "DOA_GAMEPLAY_IN_DISPATCH"));
        Require(DoaRules.SourceIssues(handlers + "OtherHandler.cs", Parse("class Probe { void Handle() => player.ApplyDamage(amount); }"))
            .Any(issue => issue.Rule == "DOA_GAMEPLAY_IN_DISPATCH"));
        Require(DoaRules.SourceIssues("AORebirth/Server/ZoneEngine_New/Program.cs", Parse("class Program { void Run() => rewards.GrantReward(reward); }"))
            .Any(issue => issue.Rule == "DOA_GAMEPLAY_IN_DISPATCH"));
    }

    private static void CheckCompetingPersistence()
    {
        Block("interface IMissionRepository { void Save(); }", "DOA_COMPETING_PERSISTENCE");
        Block("interface ITerminalQuestSpareDao { void Save(); }", "DOA_COMPETING_PERSISTENCE");
        Block("class AddedDbContext : DbContext {}", "DOA_COMPETING_PERSISTENCE");
        Require(!Rules("interface IMissionTerminalModule { void Roll(); }").Any());

        const string account = DoaModuleBoundary.AccountContract;
        const string owner = "namespace AORebirth.Interfaces.Persistence.Accounts { public interface IAccountDao { void Save(); } }";
        Require(!DoaRules.SourceIssues(account, Parse(owner)).Any());
        foreach (string alternative in new[] { owner.Replace("IAccountDao", "IAccountSanctionDao"),
                     owner.Replace("Accounts", "Other"), owner.Replace("interface", "abstract class"),
                     owner.Replace("IAccountDao", "IAccountDao<T>") })
            Require(DoaRules.SourceIssues(account, Parse(alternative))
                .Any(issue => issue.Rule == "DOA_COMPETING_PERSISTENCE"));
        Require(DoaRules.SourceIssues(account.Replace("IAccountDao.cs", "Second.cs"), Parse(owner))
            .Any(issue => issue.Rule == "DOA_COMPETING_PERSISTENCE"));
        Require(DoaRules.SourceIssues(account, Parse("using MySqlConnector; " + owner))
            .Any(issue => issue.Rule == "DOA_DIRECT_DATABASE_ACCESS"));

        const string world = DoaModuleBoundary.WorldSpawnLifecycleContract;
        Require(!DoaRules.SourceIssues(world, Parse("interface IWorldSpawnLifecycleDao { void Load(); }")).Any());
        Require(DoaRules.SourceIssues(world, Parse("interface IAlternateWorldSpawnDao { void Save(); }"))
            .Any(issue => issue.Rule == "DOA_COMPETING_PERSISTENCE"));
        Block("interface IWorldSpawnLifecycleDao { void Load(); }", "DOA_COMPETING_PERSISTENCE");
        Require(DoaRules.SourceIssues(world, Parse("using MySqlConnector; interface IWorldSpawnLifecycleDao { void Load(); }"))
            .Any(issue => issue.Rule == "DOA_DIRECT_DATABASE_ACCESS"));

        const string character = DoaModuleBoundary.CharacterPersistenceContract;
        Require(!DoaRules.SourceIssues(character, Parse("interface ICharacterPersistenceDao { void Load(); }")).Any());
        Require(DoaRules.SourceIssues(character, Parse("interface IAlternateCharacterPersistenceDao { void Load(); }"))
            .Any(issue => issue.Rule == "DOA_COMPETING_PERSISTENCE"));
        Block("interface ICharacterPersistenceDao { void Load(); }", "DOA_COMPETING_PERSISTENCE");
        Require(DoaRules.SourceIssues(character, Parse("using MySqlConnector; interface ICharacterPersistenceDao { void Load(); }"))
            .Any(issue => issue.Rule == "DOA_DIRECT_DATABASE_ACCESS"));
    }

    private static void CheckDungeonModuleBoundaries()
    {
        const string service = "AORebirth/Server/ZoneEngine_New/Core/Quests/Dungeons/QuestDungeonService.cs";
        const string world = "AORebirth/Server/ZoneEngine_New/Core/Playfield/QuestDungeonPlayfield.cs";
        const string implementation = "AORebirth/Server/ZoneEngine_New/Core/Quests/Dungeons/DungeonLayoutGenerator.cs";
        Require(DoaRules.SourceIssues(service, Parse("using Builder = DungeonGenerator; class Probe { Builder Open() => new Builder(root); }"))
            .Any(issue => issue.Rule == "DOA_COMPETING_DUNGEON_GENERATION"));
        Require(DoaRules.SourceIssues(world, Parse("class Probe { object Restore() => DungeonCollisionBuilder.BuildLayout(currentRoot, generator); }"))
            .Any(issue => issue.Rule == "DOA_UNVERSIONED_DUNGEON_INPUT"));
        Require(DoaRules.SourceIssues(service, Parse("class DungeonLayoutGenerator {}"))
            .Any(issue => issue.Rule == "DOA_COMPETING_DUNGEON_GENERATION"));
        Require(!DoaRules.SourceIssues(implementation, Parse("class DungeonLayoutGenerator { object Open() => new DungeonGenerator(assets); }"))
            .Any(issue => issue.Rule == "DOA_COMPETING_DUNGEON_GENERATION"));
        Require(!DoaRules.SourceIssues(service, Parse("class Probe(IMissionDungeonGenerator generator) { bool Open() => generator.TryGenerate(accepted, out _); }"))
            .Any());
    }

    private static void CheckMissionDungeonDoorOwnership()
    {
        const string core = "AORebirth/Server/ZoneEngine_New/Core/";
        const string handler = core + "MessageHandlers/GenericCmdMessageHandler.cs";
        const string door = core + "Entities/Door.cs";
        const string contact = core + "WorldSimulation/DoorOcclusion.cs";
        const string playfield = core + "Playfield/QuestDungeonPlayfield.cs";
        const string transaction = "class Probe(IMissionDao dao) { bool Use() => dao.Execute(owner, tx => true); }";
        const string typedKey = "object Key() => MissionDungeonDoorFlag.Key(assigned);";
        const string rawKey = """class Probe { string Key() => "mission-doors:v1:" + assigned; }""";

        foreach (string path in new[] { handler, door, contact, playfield })
        {
            Require(HasIssue(path, transaction, "DOA_TRANSACTION_BYPASS"));
            Require(HasIssue(path, "class Probe { " + typedKey + " }", "DOA_TRANSACTION_BYPASS"));
            Require(HasIssue(path, "class Probe(MissionDungeonDoorModule doors) { }", "DOA_UNAUTHORIZED_MODULE_DEPENDENCY"));
            Require(!DoaRules.SourceIssues(path, Parse("class Probe(IMissionDungeonDoorModule doors) { }")).Any());
        }
        Require(HasIssue(contact, """class Probe { object Read() => db.Execute("SELECT * FROM missionflags"); }""",
            "DOA_DIRECT_DATABASE_ACCESS"));
        Require(HasIssue(contact, "using Tx = IMissionDaoTransaction; class Probe(Tx tx) { object Read() => tx.GetFlag(owner, key); }",
            "DOA_TRANSACTION_BYPASS"));
        Require(HasIssue(handler, "class Probe(Door door) { void Open() => door.ApplyFlags(flags); }", "DOA_GAMEPLAY_IN_DISPATCH"));
        Require(HasIssue(handler, "class Probe(Door door) { void Unlock() => door.ApplyPlayerUnlock(player); }", "DOA_GAMEPLAY_IN_DISPATCH"));
        Require(!DoaRules.SourceIssues(handler,
            Parse("class Probe(IBreakAndEnterTarget target) { object Pick() => target.TryBreakAndEnter(player, rating); }")).Any());
        Require(HasIssue(MissionPath, "interface IMissionDungeonDoorRepository { void Save(); }", "DOA_COMPETING_PERSISTENCE"));
        Require(HasIssue(handler, rawKey, DoaMissionDoorBoundary.UnversionedIdentity));
        Require(HasIssue(DoaMissionDoorBoundary.ModulePath, rawKey, DoaMissionDoorBoundary.UnversionedIdentity));
        Require(!DoaRules.SourceIssues(DoaMissionDoorBoundary.ModulePath,
            Parse("class MissionDungeonDoorModule { " + typedKey + " }")).Any());
        Require(!DoaRules.SourceIssues(DoaMissionDoorBoundary.CleanupDao,
            Parse("class MySqlCharacterQuestDao { " + typedKey + " }")).Any());
    }

    private static void CheckMissionDungeonDoorIdentity()
    {
        const string records = """
            sealed record MissionDungeonDoorBinding(int OwnerId, string QuestId, long AssignedAtUtcTicks,
                int DungeonPlayfield, string FrozenJson);
            sealed record MissionDungeonDoorSnapshot(int Version, string BindingSha256, string UnlockedDoors);
            """;
        const string key = """
            public static class MissionDungeonDoorFlag {
                public const int Version = 1;
                public const string Prefix = "mission-doors:v1:";
                public static string Key(long assignment) => Prefix + assignment.ToString();
            }
            """;
        string module = DoaMissionDoorBoundary.ModulePath;
        string flagContract = DoaMissionDoorBoundary.FlagContract;
        string rule = DoaMissionDoorBoundary.UnversionedIdentity;
        Require(!DoaRules.SourceIssues(module, Parse(records)).Any());
        Require(!DoaRules.SourceIssues(flagContract, Parse(key)).Any());
        Require(HasIssue(module, records.Replace("int Version, ", "", StringComparison.Ordinal), rule));
        Require(HasIssue(module, records.Replace("string FrozenJson", "string ClientDoorId", StringComparison.Ordinal), rule));
        Require(HasIssue(module, records.Replace("long AssignedAtUtcTicks", "int AssignedAtUtcTicks", StringComparison.Ordinal), rule));
        Require(HasIssue(flagContract, key.Replace("const int Version = 1", "const int Version = 0", StringComparison.Ordinal), rule));
        Require(HasIssue(flagContract, key.Replace("mission-doors:v1:", "mission-doors:", StringComparison.Ordinal), rule));
        Require(HasIssue(flagContract, key.Replace("Prefix + assignment.ToString()", "Prefix", StringComparison.Ordinal), rule));
        Require(HasIssue(module, key, rule));
    }

    private static void CheckMissionDungeonDoorPolicy()
    {
        string module = DoaMissionDoorBoundary.ModulePath;
        Require(HasIssue(module, "class Probe { int LockDifficulty = 42; }", "DOA_FIXED_MISSION_POLICY"));
        Require(HasIssue(module, "class Probe { float Range() => profile.UseRange ?? 12f; }", "DOA_FALLBACK_CONTENT"));
        Require(HasIssue(module, "class Probe { int DoorTemplateId = 4040; }", "DOA_LITERAL_CONTENT_IDENTITY"));
        Require(HasIssue(module, "class Probe { object Open() => new Door(id, 41557, flags, link, 99); }",
            "DOA_LITERAL_CONTENT_IDENTITY"));
        Require(HasIssue(module, "class Probe { object Open() => new Door(id, template, flags, link, lockDifficulty: 99); }",
            "DOA_FIXED_MISSION_POLICY"));
        Require(!DoaRules.SourceIssues(module,
            Parse("class Probe { int LockDifficulty(int quality) => Math.Max(1, quality); }")).Any());
    }

    private static void CheckMissionChestOwnership()
    {
        const string zone = "AORebirth/Server/ZoneEngine_New/Core/";
        const string handler = zone + "MessageHandlers/GenericCmdMessageHandler.cs";
        const string chest = zone + "Entities/Chest.cs";
        const string movement = zone + "WorldSimulation/PlayfieldWorldSimulation.cs";
        const string transaction = "class Probe(IMissionDao dao) { void Pick() => dao.Execute(owner, t => false); }";
        const string flag = "object Key() => MissionChestPopulationFlags.Chest(assigned, index);";
        foreach (var path in new[] { handler, chest, movement, DoaMissionChestBoundary.TrapPath })
        {
            Require(HasIssue(path, transaction, "DOA_TRANSACTION_BYPASS"));
            Require(HasIssue(path, "class Probe { " + flag + " }", "DOA_TRANSACTION_BYPASS"));
            Require(HasIssue(path, """class Probe { void Write() => db.Execute("UPDATE missionflags SET Value = ''"); }""",
                "DOA_DIRECT_DATABASE_ACCESS"));
        }
        Require(HasIssue(handler, "class Probe(IMissionContainerInteractionModule state) { void Handle() => state.TryTriggerTrap(run, index, snapshot); }",
            "DOA_GAMEPLAY_IN_DISPATCH"));
        Require(HasIssue(handler, "class Probe(Chest target) { void Handle() => target.TryBreakAndEnter(player, rating); }",
            "DOA_GAMEPLAY_IN_DISPATCH"));
        Require(HasIssue(handler, "class Probe(Chest target) { void Handle() => target.RestoreMissionUnlock(); }",
            "DOA_GAMEPLAY_IN_DISPATCH"));
        Require(!DoaRules.SourceIssues(handler,
            Parse("class Probe(IBreakAndEnterTarget target) { void Handle() => target.TryBreakAndEnter(player, rating); }")).Any());
        Require(HasIssue(handler, "class Probe(MissionContainerInteractionModule state) { }", "DOA_UNAUTHORIZED_MODULE_DEPENDENCY"));
        Require(HasIssue(chest, "class Probe(MissionDungeonTrapModule traps) { }", "DOA_UNAUTHORIZED_MODULE_DEPENDENCY"));
        Require(HasIssue(movement, "class Probe(IMissionContainerInteractionModule state) { void Change() => state.TryUnlock(run, index, snapshot); }",
            "DOA_TRANSACTION_BYPASS"));
        Require(HasIssue(DoaMissionChestBoundary.InteractionPath, "interface IMissionChestStateRepository { void Save(); }",
            "DOA_COMPETING_PERSISTENCE"));
        Require(HasIssue(DoaMissionChestBoundary.PopulationPath,
            "class MissionChestPopulation { void Replace(IMissionDaoTransaction t) => t.SaveFlag(owner, snapshot); }", "DOA_TRANSACTION_BYPASS"));
        Require(!DoaRules.SourceIssues(DoaMissionChestBoundary.PopulationPath,
            Parse("class MissionChestPopulation { " + flag + " }")).Any());
        Require(!DoaRules.SourceIssues(DoaMissionChestBoundary.InteractionPath,
            Parse("class MissionContainerInteractionModule { " + flag + " }")).Any());
    }

    private static void CheckMissionChestIdentity()
    {
        const string interaction = DoaMissionChestBoundary.InteractionPath;
        const string trap = DoaMissionChestBoundary.SnapshotPath;
        const string rule = DoaMissionChestBoundary.UnversionedIdentity;
        const string lockSnapshot = """
            sealed record MissionChestLockSnapshot([property: JsonRequired] int Version,
                [property: JsonRequired] int Difficulty, [property: JsonRequired] bool IsLocked)
            { public const int CurrentVersion = 1; }
            """;
        const string trapSnapshot = """
            sealed record MissionChestTrapSnapshot([property: JsonRequired] int Version,
                [property: JsonRequired] int Instance, [property: JsonRequired] MissionChestTrapResource Resource,
                [property: JsonRequired] bool Triggered = false)
            {
                public const int CurrentVersion = 2;
                [JsonPropertyName("a")] public Guid? TriggerOperation { get; init; }
            }
            """;
        const string binding = """
            sealed record MissionContainerBinding(int OwnerId, string QuestId, long AssignedAtUtcTicks,
                string FrozenJson, int DungeonPlayfield);
            """;
        Require(!DoaRules.SourceIssues(interaction, Parse(lockSnapshot + "\n" + binding)).Any());
        Require(!DoaRules.SourceIssues(trap, Parse(trapSnapshot)).Any());
        Require(HasIssue(interaction, lockSnapshot.Replace("CurrentVersion = 1", "CurrentVersion = 0", StringComparison.Ordinal), rule));
        Require(HasIssue(interaction, lockSnapshot.Replace("[property: JsonRequired] bool IsLocked", "bool IsLocked", StringComparison.Ordinal), rule));
        Require(HasIssue(trap, trapSnapshot.Replace("int Instance", "int ArbitraryId", StringComparison.Ordinal), rule));
        Require(HasIssue(trap, trapSnapshot.Replace("Guid? TriggerOperation", "int? TriggerOperation", StringComparison.Ordinal), rule));
        Require(HasIssue(trap, trapSnapshot.Replace("[JsonPropertyName(\"a\")]", "[JsonIgnore]", StringComparison.Ordinal), rule));
        Require(HasIssue(interaction, binding.Replace("long AssignedAtUtcTicks", "int AssignedAtUtcTicks", StringComparison.Ordinal), rule));
        Require(HasIssue(interaction, """class Probe { string Key() => "mission-chest:old:5"; }""", rule));
    }

    private static void CheckMissionChestPolicy()
    {
        const string population = DoaMissionChestBoundary.PopulationPath;
        const string trap = DoaMissionChestBoundary.TrapPath;
        Require(HasIssue(population, "class Probe { double LockChancePercent = 12; }", "DOA_FIXED_MISSION_POLICY"));
        Require(HasIssue(population, "class Probe { int Pick() => new MissionChestLockSnapshot(version, 200, true); }",
            "DOA_FIXED_MISSION_POLICY"));
        Require(HasIssue(trap, "class Probe { object Trap() => new MissionChestTrapResource(300, effect, duration); }",
            "DOA_LITERAL_CONTENT_IDENTITY"));
        Require(HasIssue(trap, "class Probe { object Trap() => new Game.MissionChestTrapResource(template, effect, duration, -10); }",
            "DOA_LITERAL_CONTENT_IDENTITY"));
        Require(HasIssue(trap, "class Probe { int EffectAmsModifier = -10; }", "DOA_FIXED_MISSION_POLICY"));
        Require(HasIssue(trap, "class Probe { int MinimumDisarmSkill = 120; }", "DOA_FIXED_MISSION_POLICY"));
        Require(HasIssue(trap, "class Probe { bool CanDisarmTrap(int skill) => skill >= 120; }", "DOA_FIXED_MISSION_POLICY"));
        Require(HasIssue(trap, "class Probe { int CalculateTrapDetectionDifficulty(int quality) => quality * 3; }", "DOA_FIXED_MISSION_POLICY"));
        Require(!DoaRules.SourceIssues(trap,
            Parse("class Probe { bool CanDetectTrap(int skill) => skill >= policy.DetectionThreshold; }")).Any());
        Require(HasIssue(trap, "class Probe { float Effect() => policy.TrapDamage ?? 55f; }", "DOA_FALLBACK_CONTENT"));
        Require(HasIssue(trap, """class Probe { object Read() => File.ReadAllText("TrapCatalog.json"); }""",
            DoaContentBoundary.DirectSourceRule));
        Require(!DoaRules.SourceIssues(population,
            Parse("class Probe { object Pick() => new MissionChestLockSnapshot(version, policy.LockDifficulty, true); }")).Any());
        Require(!DoaRules.SourceIssues(trap,
            Parse("class Probe { const int ActivateWireAction = 0x73; public object Select() => gameData.MissionTrapProfile; }")).Any());
    }

    private static bool HasIssue(string path, string source, string rule)
        => DoaRules.SourceIssues(path, Parse(source)).Any(issue => issue.Rule == rule);

    private static void CheckTradeskillPolicy()
    {
        const string runtime = DoaTradeskillBoundary.RuntimePath + "GuardProbe.cs";
        const string rule = DoaTradeskillBoundary.FixedPolicyRule;
        foreach (string prohibited in new[]
        {
            "class Probe { int Limit(int targetQl) => targetQl >= 250 ? 5 : targetQl >= 201 ? 4 : 0; }",
            "class Probe { int Limit(int quality) => quality switch { >= 50 => 1, _ => 0 }; }",
            "class Probe { int Limit() => policy.MaxBump ?? 5; }",
            "class Probe { int Units() => recipe.ResultQuantity ?? 2; }",
            "class Probe { object Limits() => new[] { new TradeskillBumpTier(50, 1) }; }",
            "class Probe { int Clamp(int sourceQl) => Math.Min(sourceQl, 150); }",
            "class Probe { int Calculate(int sourceQl) => sourceQl * 2; }",
            "class Probe { bool Bumps(TradeskillRecipe recipe) => recipe.Implant; }",
            "class Probe { bool Admits(TradeskillRecipe recipe) => recipe.QlRangePercent == 1; }",
            "class Probe { int Read(Player player) => player.Stats.GetOrZero((CharacterStat)160); }",
            "class Probe { bool Counts(Skill skill) => skill.Stat == 160; }",
            "class Probe { bool Counts(Skill skill) => skill.Stat is 160 or 125; }",
            "using Stat = Messaging.GameData.CharacterStat; class Probe { object Select() => Stat.NanoProgramming; }",
            "class Probe { bool ConsumeTarget { get; set; } = true; }",
            "class Probe { decimal Percent { get; set; } = 100; }",
            "class Probe { int FixedQl { get; set; } = 1; }",
            "class Probe { TradeskillInput QlBasis { get; set; } = TradeskillInput.Target; }",
            "class Probe { bool Allows(TradeskillRecipe recipe) => recipe.Key.StartsWith(\"Jobe\"); }"
        })
            Require(HasIssue(runtime, prohibited, rule));

        Require(HasIssue("AORebirth/Server/ZoneEngine_New/Core/Configuration/GameplaySettings.cs",
            "class Probe { int TradeskillXpPerQl { get; init; } = 5; }", rule));
        Require(HasIssue("AORebirth/Server/ZoneEngine_New/Core/Inventory/MovedPolicy.cs",
            "class Probe { bool Special(TradeskillRecipe recipe) => recipe.Implant; }", rule));
        Require(!HasIssue("AORebirth/Server/ZoneEngine_New.Tests/TradeskillTests.cs",
            "class Probe { int Read() => stats.GetOrZero((CharacterStat)160); }", rule));
        const string execution = """
            class Probe {
                const int OverflowNextFreeSlot = 0x6f;
                int Needed(Skill data, int sourceQl) => Round(data.Percent * sourceQl / 100m, data.Rounding);
                int Bound(int targetQl) => Math.Max(1, targetQl);
                int OrdinaryResult(TradeskillRecipe recipe) => recipe.ResultQuantity ?? 1;
                bool Meets(TradeskillRecipe recipe, int quality) => quality > 0 && quality >= recipe.MinResultQl;
                int Stat(Player player, Skill data) => player.Stats.GetOrZero((CharacterStat)data.Stat);
                bool Commit() => inventory.TryCommit(player, rows, condition, publish);
            }
            """;
        Require(!DoaRules.SourceIssues(runtime, Parse(execution)).Any());
    }

    private static void CheckInheritedTradeskillPolicy()
    {
        Finding tradeskill = DoaRules.DataFinding(DoaTradeskillBoundary.RuntimePath + "GuardProbe.cs",
            "Catalog", DoaContentBoundary.DirectSourceRule, "legacy", "read");
        Finding moved = DoaRules.DataFinding(MissionPath, "Moved", DoaTradeskillBoundary.FixedPolicyRule, "legacy", "read");
        Finding unrelated = DoaRules.DataFinding(MissionPath, "Catalog", DoaContentBoundary.DirectSourceRule, "legacy", "read");
        var classified = DoaEnforcement.Compare([tradeskill, moved, unrelated], [tradeskill, moved, unrelated]);
        Require(classified.Introduced.Length == 0);
        Require(DoaEnforcement.BlockingInheritedFindings(classified.Inherited).SequenceEqual([tradeskill, moved]));
    }

    private static void CheckMissionDispatch()
    {
        const string handlers = "AORebirth/Server/ZoneEngine_New/Core/MessageHandlers/";
        const string acceptance = handlers + "CreateQuestMessageHandler.cs";
        const string typed = """
            class Probe(IMissionAcceptanceModule missions) {
                void Handle(MessageBody body, IZoneSession session) => Handle((CreateQuestMessage)body, session);
                void Handle(CreateQuestMessage message, IZoneSession session) => missions.Accept(message, session);
            }
            """;
        Require(!DoaRules.SourceIssues(acceptance, Parse(typed)).Any());
        Require(DoaRules.SourceIssues(acceptance, Parse(typed.Replace("=> missions.Accept(message, session);",
            "{ if (player.Level > 9) missions.Accept(message, session); }", StringComparison.Ordinal)))
            .Any(issue => issue.Rule == "DOA_GAMEPLAY_IN_DISPATCH"));
        Require(DoaRules.SourceIssues(acceptance, Parse(typed.Replace("IMissionAcceptanceModule", "QuestDungeonService",
            StringComparison.Ordinal))).Any(issue => issue.Rule == "DOA_GAMEPLAY_IN_DISPATCH"));

        const string journalHandler = handlers + "QuestMessageHandler.cs";
        const string journal = """
            class Probe(IGeneratedMissionLifecycleModule lifecycle) {
                void Handle(QuestMessage message, IZoneSession session) {
                    var player = session.Player;
                    if (player == null) return;
                    lifecycle.TryAbandon(player, message.Mission.Instance);
                }
            }
            """;
        Require(!DoaRules.SourceIssues(journalHandler, Parse(journal)).Any());
        Require(DoaRules.SourceIssues(journalHandler, Parse(journal.Replace("IGeneratedMissionLifecycleModule", "QuestService",
            StringComparison.Ordinal))).Any(issue => issue.Rule == "DOA_GAMEPLAY_IN_DISPATCH"));
        Require(DoaRules.SourceIssues(journalHandler, Parse(journal.Replace("lifecycle.TryAbandon(player, message.Mission.Instance);",
            "return;", StringComparison.Ordinal))).Any(issue => issue.Rule == "DOA_GAMEPLAY_IN_DISPATCH"));
        Require(DoaRules.SourceIssues(handlers + "CharacterActionMessageHandler.cs",
            Parse("class Probe(QuestService quests) { void Handle() => quests.OnNpcInspected(player, npc); }"))
            .Any(issue => issue.Rule == "DOA_GAMEPLAY_IN_DISPATCH"));
    }

    private static void CheckMissionTransactionOwners()
    {
        Block("class Probe(IGeneratedMissionOfferReader offers) { object Run() => offers.ReadCurrentOffer(request); }",
            "DOA_TRANSACTION_BYPASS");
        Block("class Probe(ICharacterQuestStore quests) { void Run() => quests.TryAcceptOfferQuest(request); }",
            "DOA_TRANSACTION_BYPASS");
        Block("class Probe(ICharacterQuestCompletionTransaction tx) { void Run() => tx.TryEarnCharacterQuest(request); }",
            "DOA_TRANSACTION_BYPASS");
        Block("class Probe(QuestDungeonService dungeons) { void Run() => dungeons.AcceptOffer(player, offer); }",
            "DOA_TRANSACTION_BYPASS");

        const string owner = "AORebirth/Server/ZoneEngine_New/Core/Quests/Dungeons/QuestDungeonService.cs";
        const string gated = """
            class QuestDungeonService(IGeneratedMissionOfferReader offers, ICharacterQuestStore quests) {
                void AcceptOffer() {
                    lock (player.PersistenceGate) {
                        var offer = offers.ReadCurrentOffer(request);
                        quests.TryAcceptOfferQuest(offer);
                    }
                }
            }
            """;
        Require(!DoaRules.SourceIssues(owner, Parse(gated)).Any());
        Require(DoaRules.SourceIssues(owner, Parse(gated.Replace("lock (player.PersistenceGate)", "", StringComparison.Ordinal)))
            .Count(issue => issue.Rule == "DOA_TRANSACTION_BYPASS") == 2);
        Require(DoaRules.SourceIssues(owner, Parse(gated.Replace("ReadCurrentOffer", "ReadOffers", StringComparison.Ordinal)))
            .Any(issue => issue.Rule == "DOA_TRANSACTION_BYPASS"));

        const string completionOwner = "AORebirth/Server/ZoneEngine_New/Core/Quests/QuestService.Completion.cs";
        const string completion = """
            class QuestService(IMissionDao? dao) {
                void Complete() {
                    lock (player.PersistenceGate)
                        dao.Execute(owner, tx => completion.TryCompleteCharacterQuest(request));
                }
            }
            """;
        Require(!DoaRules.SourceIssues(completionOwner, Parse(completion)).Any());
        Require(DoaRules.SourceIssues(completionOwner, Parse(completion.Replace("IMissionDao?", "OtherService", StringComparison.Ordinal)))
            .Any(issue => issue.Rule == "DOA_TRANSACTION_BYPASS"));

        const string collection = """
            class QuestService(IMissionDao? dao) {
                void TryCommitObjectivePickup() {
                    if (!Monitor.IsEntered(player.PersistenceGate))
                        throw new InvalidOperationException();
                    dao!.Execute(owner, tx => collection.TryCollectCharacterQuestItem(request));
                }
            }
            """;
        Require(!DoaRules.SourceIssues(completionOwner, Parse(collection)).Any());
        Require(DoaRules.SourceIssues(completionOwner, Parse(collection.Replace("throw new InvalidOperationException();", "Skip();",
            StringComparison.Ordinal))).Any(issue => issue.Rule == "DOA_TRANSACTION_BYPASS"));
        string partialCollection = collection.Replace("class QuestService(IMissionDao? dao)", "partial class QuestService",
            StringComparison.Ordinal).Replace("dao!.Execute", "_completionDao!.Execute", StringComparison.Ordinal);
        Require(!DoaRules.SourceIssues(completionOwner, Parse(partialCollection)).Any());
        Require(DoaRules.SourceIssues(completionOwner, Parse(partialCollection.Replace("_completionDao", "_otherDao", StringComparison.Ordinal)))
            .Any(issue => issue.Rule == "DOA_TRANSACTION_BYPASS"));
        Require(DoaRules.SourceIssues(completionOwner, Parse(partialCollection.Replace("partial class QuestService",
            "partial class QuestService(OtherService _completionDao)", StringComparison.Ordinal)))
            .Any(issue => issue.Rule == "DOA_TRANSACTION_BYPASS"));
        Block("class Probe(QuestService quests) { void Run() => quests.TryCommitObjectivePickup(request); }", "DOA_TRANSACTION_BYPASS");
    }

    private static void CheckTeamMissionOwnership()
    {
        const string owner = "AORebirth/Server/ZoneEngine_New/Core/Quests/Dungeons/QuestDungeonService.TeamAcceptance.cs";
        const string valid = """
            partial class QuestDungeonService {
                void CommitTeamOffer() {
                    if (!Monitor.IsEntered(player.PersistenceGate)) throw new InvalidOperationException();
                    if (keys.Any(grant => !Monitor.IsEntered(grant.Member.PersistenceGate))) throw new InvalidOperationException();
                    _store.TryAcceptTeamOfferQuest(request);
                    _store.ReadTeamOfferAcceptance(request);
                }
            }
            """;
        Require(!DoaRules.SourceIssues(owner, Parse(valid)).Any());
        Require(HasIssue(owner, valid.Replace("grant.Member.PersistenceGate", "player.PersistenceGate",
            StringComparison.Ordinal), "DOA_TRANSACTION_BYPASS"));
        Require(HasIssue(owner, valid.Replace("if (!Monitor.IsEntered(player.PersistenceGate)) throw new InvalidOperationException();",
            string.Empty, StringComparison.Ordinal), "DOA_TRANSACTION_BYPASS"));
        Require(HasIssue(MissionPath, valid, "DOA_TRANSACTION_BYPASS"));
        Block("class Probe(ICharacterQuestStore quests) { void Run() => quests.EndTeamQuest(request); }", "DOA_TRANSACTION_BYPASS");
        const string roster = "record AcceptedMissionTeamRoster(int Version, int TeamId, int AcceptingCharacterId, int[] CharacterIds, int[] KeyInstanceIds);";
        Require(!DoaRules.SourceIssues(DoaModuleBoundary.TeamRoster, Parse(roster)).Any());
        Require(HasIssue(DoaModuleBoundary.TeamRoster, roster.Replace("int Version, ", string.Empty,
            StringComparison.Ordinal), "DOA_UNVERSIONED_TEAM_MISSION"));
    }

    private static void CheckCrossZoneTeamCommit()
    {
        const string owner = DoaModuleBoundary.CrossZoneTeamAcceptance;
        const string rule = "DOA_TRANSACTION_BYPASS";
        const string valid = """
            partial class QuestDungeonService {
                async Task CoordinateTeamAcceptanceAsync(WorldLink world) {
                    string operation = Guid.NewGuid().ToString("N");
                    long started = Stopwatch.GetTimestamp();
                    try {
                        MissionTeamOpened open = await world.OpenMissionAcceptanceAsync(operation, owner, roster.TeamId, members);
                        long deadline = TeamDeadline(started, open.CommitWindowMilliseconds);
                        Ack seal = await world.SealMissionAcceptanceAsync(operation);
                        if (!seal.Ok || Stopwatch.GetTimestamp() >= deadline)
                            return;
                        long commitStarted = Stopwatch.GetTimestamp();
                        try {
                            bool settled = false;
                            committed = _store.TryAcceptTeamOfferQuest(owner, offer.OfferType, offer.OfferInstance,
                                quest, assignments, plan.Tool, DateTime.UtcNow.Ticks, deadline);
                        } catch (Exception) { throw; }
                    } finally { }
                }
            }
            """;
        Require(!HasIssue(owner, valid, rule));
        foreach ((string before, string after) in new[]
        {
            ("await world.SealMissionAcceptanceAsync(operation)", "new Ack { Ok = true }"),
            ("await world.SealMissionAcceptanceAsync(operation)", "await world.SealMissionAcceptanceAsync(otherOperation)"),
            ("!seal.Ok || Stopwatch.GetTimestamp() >= deadline", "!seal.Ok"),
            ("!seal.Ok || Stopwatch.GetTimestamp() >= deadline", "!seal.Ok && Stopwatch.GetTimestamp() >= deadline"),
            ("!seal.Ok || Stopwatch.GetTimestamp() >= deadline", "!seal.Ok || Stopwatch.GetTimestamp() < deadline"),
            ("return;", "Warn();"),
            ("long commitStarted", "deadline = long.MaxValue; long commitStarted"),
            ("long commitStarted", "seal.Ok = true; long commitStarted"),
            ("TeamDeadline(started, open.CommitWindowMilliseconds)", "long.MaxValue"),
            ("DateTime.UtcNow.Ticks, deadline", "DateTime.UtcNow.Ticks"),
            ("DateTime.UtcNow.Ticks, deadline", "DateTime.UtcNow.Ticks, laterDeadline"),
            ("_store.", "_unrelatedStore."),
            ("CoordinateTeamAcceptanceAsync", "Bypass")
        })
            Require(HasIssue(owner, valid.Replace(before, after, StringComparison.Ordinal), rule));
        Require(HasIssue(MissionPath, valid, rule));
    }

    private static void CheckCrossZoneTeamRecovery()
    {
        const string owner = DoaModuleBoundary.CrossZoneTeamAcceptance;
        const string rule = "DOA_TRANSACTION_BYPASS";
        const string coordinator = """
            partial class QuestDungeonService {
                TeamMissionAcceptanceCommitState ReadTeamCommit(TeamCommitPlan plan)
                    => _store.ReadTeamOfferAcceptance(plan.Quest.OwnerId, plan.OfferType, plan.OfferInstance,
                        plan.Quest, plan.Assignments, plan.Tool);
            }
            """;
        const string participant = """
            partial class QuestDungeonService {
                async Task ResolveTeamGrantAsync(RemoteTeamGrant grant, bool abort) {
                    int character = grant.Request.CharacterId;
                    if (!_remoteTeamGrants.TryGetValue(character, out RemoteTeamGrant? current) || !ReferenceEquals(current, grant))
                        return TeamReply(true);
                    TeamCommitPlan? commit = grant.Commit;
                    try {
                        state = commit == null ? TeamMissionAcceptanceCommitState.NotCommitted
                            : await Task.Run(() => _store.ReadTeamOfferAcceptance(commit.Quest.OwnerId, commit.OfferType,
                                commit.OfferInstance, commit.Quest, commit.Assignments, commit.Tool, character));
                    } catch (Exception) { throw; }
                }
            }
            """;
        Require(!HasIssue(owner, coordinator, rule));
        Require(!HasIssue(owner, participant, rule));
        Require(HasIssue(MissionPath, coordinator, rule));
        Require(HasIssue(MissionPath, participant, rule));
        Require(HasIssue(owner, coordinator.Replace("plan.Assignments", "other.Assignments", StringComparison.Ordinal), rule));
        Require(HasIssue(owner, participant.Replace(", character)", ")", StringComparison.Ordinal), rule));
        Require(HasIssue(owner, participant.Replace("grant.Request.CharacterId", "otherCharacter", StringComparison.Ordinal), rule));
        Require(HasIssue(owner, participant.Replace("grant.Commit", "otherCommit", StringComparison.Ordinal), rule));
        Require(HasIssue(owner, participant.Replace("!ReferenceEquals(current, grant)", "false", StringComparison.Ordinal), rule));
    }

    private static void CheckMissionModuleAccess()
    {
        const string module = "AORebirth/Server/ZoneEngine_New/Core/Quests/MissionObjectiveModule.cs";
        foreach (var (source, rule) in new[]
        {
            ("class Probe { object Load() => File.ReadAllText(path); }", "DOA_DIRECT_CONTENT_SOURCE"),
            ("""class Probe { string Save() => "UPDATE characterquests SET Progress = 1"; }""", "DOA_DIRECT_DATABASE_ACCESS"),
            ("interface IAlternateMissionPersistence { void Save(); }", "DOA_COMPETING_PERSISTENCE"),
            ("class Probe(CombatModule combat) {}", "DOA_UNAUTHORIZED_MODULE_DEPENDENCY"),
            ("class Probe { const int ObjectiveItemLowId = 3210; }", "DOA_LITERAL_CONTENT_IDENTITY")
        })
            Require(DoaRules.SourceIssues(module, Parse(source)).Any(issue => issue.Rule == rule));
        Require(!DoaRules.SourceIssues(module, Parse("class Probe(IMissionAcceptanceModule missions) {}")).Any());
        Block("class Probe(MissionObjectiveModule objectives) {}", "DOA_UNAUTHORIZED_MODULE_DEPENDENCY");
    }

    private static void CheckTransactionBoundary()
    {
        Block("class Probe(IGeneratedMissionDao dao) { object Run() => dao.PublishOffers(batch); }", "DOA_TRANSACTION_BYPASS");
        Require(!Rules("class Probe(GeneratedMissionService missions) { object Run() => missions.PublishOffers(player, batch); }").Any());
        const string owner = "AORebirth/Server/ZoneEngine_New/Core/Missions/GeneratedMissionService.cs";
        Require(!DoaRules.SourceIssues(owner,
            Parse("class GeneratedMissionService(IGeneratedMissionDao dao) { object PublishOffers() => dao.PublishOffers(batch); }")).Any());
        Require(DoaRules.SourceIssues(owner,
            Parse("class GeneratedMissionService(IGeneratedMissionDao dao) { object Bypass() => dao.PublishOffers(batch); }"))
            .Any(issue => issue.Rule == "DOA_TRANSACTION_BYPASS"));
        Block("class Probe(IInventoryMutationPersistence inventory) { void Run() => inventory.Persist(batch); }", "DOA_TRANSACTION_BYPASS");
        Block("class Probe { void Run() => services.GetRequiredService<ITradePersistence>().Persist(batch); }", "DOA_TRANSACTION_BYPASS");
        Require(!DoaRules.SourceIssues("AORebirth/Server/ZoneEngine_New/Core/Inventory/InventoryActionService.cs",
            Parse("class InventoryActionService(IInventoryMutationPersistence persistence) { void TryCommit() => persistence.Persist(batch); }")).Any());
        Require(!DoaRules.SourceIssues("AORebirth/Server/ZoneEngine_New/Core/Trade/TradeService.cs",
            Parse("class TradeService { ITradePersistence persistence; void PersistPlan() => this.persistence.Persist(batch); }")).Any());
        Require(!Rules("class Probe { void Run() => cache.Persist(snapshot); }").Any());
    }

    private static void CheckModuleDependencies()
    {
        Block("class Probe(InventoryModule inventory) {}", "DOA_UNAUTHORIZED_MODULE_DEPENDENCY");
        Block("using InventoryOwner = ZoneEngine_New.Core.Inventory.InventoryModule; class Probe { object Run() => new InventoryOwner(); }",
            "DOA_UNAUTHORIZED_MODULE_DEPENDENCY");
        Block("using ZoneEngine_New.Core.Quests.Internal; class Probe {}", "DOA_UNAUTHORIZED_MODULE_DEPENDENCY");
        Block("class Probe(QuestDungeonService quest) {}", "DOA_UNAUTHORIZED_MODULE_DEPENDENCY");
        Block("class Probe(MissionRewardSelectionModule rewards) {}", "DOA_UNAUTHORIZED_MODULE_DEPENDENCY");
        Require(!Rules("class Probe(IMissionRewardSelectionModule rewards) {}").Any());
        Require(!Rules("class Probe(IInventoryModule inventory, MissionTerminalModule ownModule, InventoryFlushService shared, IZoneSession session) {}").Any());
    }

    private static void CheckDiff()
    {
        Finding old = DoaRules.DataFinding(MissionPath, "Probe", "EXAMPLE", "Open debt", "old");
        Finding changed = DoaRules.DataFinding(MissionPath, "Probe", "EXAMPLE", "Open debt", "changed");
        Finding resolved = DoaRules.DataFinding(MissionPath, "Probe", "EXAMPLE", "Open debt", "resolved");
        var result = DoaEnforcement.Compare([old, resolved], [old with { Line = 200 }, old, changed]);
        Require(result.Inherited.Length == 1 && result.Introduced.Length == 2);
        Require(result.Resolved.SequenceEqual([resolved]));
    }

    private static void CheckDirectContentSources()
    {
        Block("class Probe { string Read() => File.ReadAllText(path); }", "DOA_DIRECT_CONTENT_SOURCE");
        Block("class Probe { string Read() => GameDataPaths.ResolveRuntimeRoot(); }", "DOA_DIRECT_CONTENT_SOURCE");
        Block("using Paths = AORebirth.Core.GameData.GameDataPaths; class Probe { string Read() => Paths.ResolveFile(root, name); }",
            "DOA_DIRECT_CONTENT_SOURCE");
        Block("using static System.IO.File; class Probe { string Read() => ReadAllText(path); }", "DOA_DIRECT_CONTENT_SOURCE");
        Block("class Probe { object Scan() => Directory.EnumerateFiles(root); }", "DOA_DIRECT_CONTENT_SOURCE");
        Block("class Probe { object Read() => new StreamReader(path); }", "DOA_DIRECT_CONTENT_SOURCE");
        Block("""class Probe { string Read() => Environment.GetEnvironmentVariable("AO_REBIRTH_GAMEDATA_PATH"); }""",
            "DOA_DIRECT_CONTENT_SOURCE");

        const string otherGameplay = "AORebirth/Server/ZoneEngine_New/Core/Mobs/GuardProbe.cs";
        Require(DoaRules.SourceIssues(otherGameplay, Parse("""class Probe { object Read() => File.OpenRead("Mobs.json"); }"""))
            .Any(issue => issue.Rule == "DOA_DIRECT_CONTENT_SOURCE"));
        const string combatModule = "AORebirth/Server/ZoneEngine_New/Core/Combat/GuardProbe.cs";
        Require(DoaRules.SourceIssues(combatModule, Parse("class Probe { object Read(string path) => File.ReadAllText(path); }"))
            .Any(issue => issue.Rule == "DOA_DIRECT_CONTENT_SOURCE"));
        Require(!DoaRules.SourceIssues("AORebirth/Server/ZoneEngine_New/Core/Metrics/GuardProbe.cs",
            Parse("""class Probe { object Read() => File.OpenRead("spawn.log"); }""")).Any());
        Require(!Rules("class Probe { object Read() => new StreamReader(new MemoryStream(bytes)); }").Any());

        string Fingerprint(string body) => DoaRules.SourceFingerprint(DoaRules.SourceIssues(MissionPath, Parse(body)).Single().Node,
            DoaContentBoundary.DirectSourceRule);
        Require(Fingerprint("class Probe { object Read() => File.ReadAllText(path); }")
            == Fingerprint("class Probe { object Read() => Validate(File.ReadAllText(path)); }"));
        Require(Fingerprint("class Probe { object Read() => File.ReadAllText(path); }")
            != Fingerprint("class Probe { object Read() => File.ReadAllText(fallbackPath); }"));
    }

    private static void CheckContentAuthority()
    {
        Block("class Probe : IGameDataContentProvider {}", "DOA_DUPLICATE_CONTENT_AUTHORITY");
        Block("class Probe { GameDataContentProvider Source = new(root); }", "DOA_DUPLICATE_CONTENT_AUTHORITY");
        const string provider = "AORebirth/Server/ZoneEngine_New/Core/GameData/GameDataContentProvider.cs";
        Require(!DoaRules.SourceIssues(provider, Parse("class GameDataContentProvider { object Open() => File.ReadAllBytes(root); }")).Any());
        Require(DoaRules.SourceIssues(provider, Parse("class Other { object Build() => new GameDataContentProvider(root); }"))
            .Any(issue => issue.Rule == "DOA_DUPLICATE_CONTENT_AUTHORITY"));
    }

    private static void CheckCatalogFallback()
    {
        Block("""class Probe { string PathFor() => File.Exists(approved) ? approved : Path.Combine(packaged, "Offers.json"); }""",
            "DOA_UNAUTHORIZED_CATALOG_FALLBACK");
        Block("""class Probe { object Read() { if (File.Exists(approved)) return Read(approved); else return Read("Offers.json"); } }""",
            "DOA_UNAUTHORIZED_CATALOG_FALLBACK");
        Block("""class Probe { string PathFor() => Path.Combine(Environment.CurrentDirectory, "Offers.json"); }""",
            "DOA_UNAUTHORIZED_CATALOG_FALLBACK");
    }

    private static void CheckContentValidation()
    {
        Block("class Probe { object Build() => new ContentSnapshot<Offers>(data); }", "DOA_CONTENT_VALIDATION_BYPASS");
        Block("class Probe { object Build(ContentInputs input) { try { return Parse(input.Required(offerFile)); } catch { return new Offers(); } } }",
            "DOA_CONTENT_VALIDATION_BYPASS");
        Block("class Probe { object Build(ContentInputs input) { try { return input.RequireDependency<Keys>(keysId); } catch { return new Keys(); } } }",
            "DOA_CONTENT_VALIDATION_BYPASS");
        Require(!Rules("class Probe { object Build(ContentInputs input) => Validate(Parse(input.Required(offerFile))); }").Any());
        Require(!Rules("class Probe { object Current(ContentSlot<Offers> slot) => slot.Current; }").Any());
    }

    private static void CheckHistoricalLayout(string root)
    {
        string source = File.ReadAllText(Path.Combine(root, DoaRules.LayoutPath));
        Require(DoaRules.IsHistoricalLayoutContract(Parse(source)));
        Require(!DoaRules.SourceIssues(DoaRules.LayoutPath, Parse(source)).Any(issue => issue.Rule == "DOA_FIXED_MISSION_POLICY"));
        foreach (int otherVersion in new[] { 1, 3 })
        {
            string changed = source.Replace("version != 2 ||", $"(version != 2 && version != {otherVersion}) ||", StringComparison.Ordinal);
            Require(!DoaRules.IsHistoricalLayoutContract(Parse(changed)));
            Require(DoaRules.SourceIssues(DoaRules.LayoutPath, Parse(changed)).Any(issue => issue.Rule == "DOA_FIXED_MISSION_POLICY"));
        }
    }

    private static void CheckCoverage()
    {
        Require(!Catalog(Generation).Any(finding => finding.Path.EndsWith("DungeonGeneration.json", StringComparison.Ordinal)));
        string invalid = Generation.Replace("\"Provisional\"", "\"Complete\"", StringComparison.Ordinal);
        Require(Catalog(invalid).Any(finding => finding.Rule == "DOA_UNSUPPORTED_COMPLETENESS"));
        string noPool = Generation.Replace("[\"FIND\"]", "[]", StringComparison.Ordinal);
        Require(Catalog(noPool).Any(finding => finding.Rule == "DOA_INVALID_GAMEPLAY_POOL"));
    }

    private static void CheckRecordedPayload()
    {
        var typed = new
        {
            FormatVersion = 1, Provenance = new { InputSha256 = new string('a', 64), SourceRevision = new string('b', 40) },
            Responses = new[] { new { BodySha256 = new string('c', 64), Offers = Enumerable.Range(0, 5).Select(index => new { Index = index }) } }
        };
        string json = JsonSerializer.Serialize(typed);
        Require(!Catalog(Generation, offers: json).Any(finding => finding.Path.EndsWith("MissionOffers.json", StringComparison.Ordinal)));
        Require(Catalog(Generation, offers: json.Insert(1, "\"BodyHex\":\"abcd\",")).Any(finding => finding.Rule == "DOA_RECORDED_PACKET_CATALOG"));
    }

    private static void CheckKeyCatalog()
    {
        const string keys = """{"Version":1,"KeyTemplateId":100,"DuplicatorTemplateId":200,"KeyQuality":1,"MaxKeysPerQuest":2,"NamePrefix":"Key to "}""";
        Require(!Catalog(Generation, keys: keys).Any(finding => finding.Path.EndsWith("Keys.json", StringComparison.Ordinal)));
        Require(Catalog(Generation, keys: keys.Replace("200", "100", StringComparison.Ordinal)).Any(finding => finding.Rule == "DOA_INVALID_MISSION_KEYS"));
    }

    private static IEnumerable<Finding> Catalog(string generation, string? offers = null, string? keys = null)
        => DoaRules.CatalogIssues(path => path switch
        {
            "DungeonGeneration.json" => generation,
            "Missions/MissionOffers.json" => offers,
            "Missions/Keys.json" => keys,
            _ => null
        });

    private static void CheckReferences()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("aorebirth-doa-test-");
        string generation = Path.Combine(root.FullName, "DungeonGeneration.json");
        string items = Path.Combine(root.FullName, "ItemTemplates.json");
        string npcs = Path.Combine(root.FullName, "NpcTemplates.json");
        try
        {
            File.WriteAllText(generation, Generation);
            File.WriteAllText(items, """{"FIND":{"Templates":[1]},"RETN":{"Templates":[2]},"TOOL":{"Templates":[3]},"FIXD":{"Templates":[4]}}""");
            File.WriteAllText(npcs, """{"BOSS":{"Children":["LEAF"]},"LEAF":{"Templates":[{"Level":1}]}}""");
            Require(!DoaRules.AuthoritativeReferenceIssues(root.FullName).Any());
            File.WriteAllText(npcs, """{"BOSS":{"Children":["BOSS"]}}""");
            Require(DoaRules.AuthoritativeReferenceIssues(root.FullName).Any(finding => finding.Rule == "DOA_UNRESOLVED_REFERENCE"));
        }
        finally
        {
            File.Delete(generation);
            File.Delete(items);
            File.Delete(npcs);
            root.Delete();
        }
    }
}
