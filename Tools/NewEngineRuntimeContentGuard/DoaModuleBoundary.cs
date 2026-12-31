using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static class DoaModuleBoundary
{
    private const string Zone = "AORebirth/Server/ZoneEngine_New/";
    private const string Core = Zone + "Core/";
    private const string Database = "AORebirth/Libraries/Source/AORebirth.Database/";
    private const string Persistence = "AORebirth/Libraries/Source/AORebirth.Interfaces/Persistence/";
    internal const string AccountContract = Persistence + "Accounts/IAccountDao.cs";
    internal const string CharacterPersistenceContract = Persistence + "Characters/ICharacterPersistenceDao.cs";
    internal const string WorldSpawnLifecycleContract = Persistence + "World/IWorldSpawnLifecycleDao.cs";
    private const string TerminalHandler = Core + "MessageHandlers/QuestAlternativeMessageHandler.cs";
    private const string AcceptanceHandler = Core + "MessageHandlers/CreateQuestMessageHandler.cs";
    private const string JournalHandler = Core + "MessageHandlers/QuestMessageHandler.cs";
    private const string DungeonService = Core + "Quests/Dungeons/QuestDungeonService.cs";
    private const string TeamAcceptance = Core + "Quests/Dungeons/QuestDungeonService.TeamAcceptance.cs";
    internal const string CrossZoneTeamAcceptance = Core + "Quests/Dungeons/QuestDungeonService.CrossZoneAcceptance.cs";
    internal const string TeamRoster = Core + "Quests/Dungeons/AcceptedMissionTeamRoster.cs";
    private const string DungeonGeneratorModule = Core + "Quests/Dungeons/DungeonLayoutGenerator.cs";
    private const string DungeonPlayfield = Core + "Playfield/QuestDungeonPlayfield.cs";
    private const string DoorEntity = Core + "Entities/Door.cs";
    private const string ChestEntity = Core + "Entities/Chest.cs";
    private const string DoorHandler = Core + "MessageHandlers/GenericCmdMessageHandler.cs";
    private const string AcceptanceModule = Core + "Quests/MissionAcceptanceModule.cs";
    private const string ObjectiveModule = Core + "Quests/MissionObjectiveModule.cs";

    private static readonly string[] ProviderNamespaces =
        ["Dapper", "MySqlConnector", "MySql.Data.MySqlClient", "Microsoft.Data.SqlClient", "System.Data.SqlClient",
         "Microsoft.Data.Sqlite", "System.Data.SQLite", "System.Data.Odbc", "Npgsql", "Microsoft.EntityFrameworkCore", "NHibernate"];

    private static readonly Regex Sql = new(
        @"^\s*(?:SELECT\s+(?:\d+\s*;?\s*$|[^;]*?\bFROM\b)|INSERT\s+INTO\b|UPDATE\s+[^.;]+?\s+SET\b|DELETE\s+FROM\b|MERGE\s+INTO\b|(?:CREATE|ALTER|DROP|TRUNCATE)\s+TABLE\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromMilliseconds(150));

    private static readonly string[] GameplayOperations =
        ["ReserveIdentities", "PublishOffers", "RollMission", "AcceptMission", "GenerateMission", "GrantReward", "AwardReward",
         "RollLoot", "GenerateLoot", "ApplyDamage", "ResolveAttack", "GrantItem", "MintItem", "SpawnNpc", "TryEquipItem",
         "OnNpcInspected", "TryUseGeneratedMissionItem", "TryEarnCharacterQuest", "TryCompleteCharacterQuest", "TryFreezeTeamReward"];

    private static readonly (string Module, string[] Prefixes)[] ModuleOwners =
    [
        ("Mission", ["Mission", "Missions"]),
        ("Quest", ["Quest", "Quests"]),
        ("Loot", ["Loot"]),
        ("Combat", ["Combat"]),
        ("Inventory", ["Inventory"]),
        ("Npc", ["Ai", "Npc", "Npcs", "Mob", "Mobs"]),
        ("Trade", ["Trade"]),
        ("Dialogue", ["Dialogue"]),
        ("Shop", ["Shop", "Shops"])
    ];
    private static readonly IReadOnlyDictionary<string, string> OwnedServices = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["GeneratedMissionService"] = "Mission",
        ["QuestDungeonService"] = "Quest",
        ["MissionAcceptanceModule"] = "Quest",
        ["MissionTeamAcceptanceModule"] = "Quest",
        ["MissionObjectiveModule"] = "Quest",
        ["MissionRewardSelectionModule"] = "Quest",
        ["GeneratedMissionLifecycleModule"] = "Quest",
        ["MissionDungeonPopulationModule"] = "Quest",
        [DoaMissionDoorBoundary.Module] = "Quest",
        [DoaMissionChestBoundary.InteractionModule] = "Quest",
        [DoaMissionChestBoundary.TrapModule] = "Quest",
        ["DungeonObjectivePlacement"] = "Quest",
        ["DungeonLayoutGenerator"] = "Quest",
        ["InventoryActionService"] = "Inventory",
        ["TradeService"] = "Trade"
    };

    internal static IEnumerable<(SyntaxNode Node, string Rule, string Basis)> SourceIssues(string path, SyntaxNode syntax)
    {
        bool zone = path.StartsWith(Zone, StringComparison.Ordinal);
        bool handlers = path.StartsWith(Core + "MessageHandlers/", StringComparison.Ordinal)
            || path.StartsWith(Core + "Network/", StringComparison.Ordinal);
        bool composition = path == Zone + "Program.cs";
        bool daoOwner = path.StartsWith(Database + "Dao/", StringComparison.Ordinal)
            || path.StartsWith(Database + "Domain/", StringComparison.Ordinal);
        bool enforcePersistence = zone || path.StartsWith("AORebirth/Libraries/Source/", StringComparison.Ordinal)
            && !path.Contains("/AOtomation/", StringComparison.Ordinal);
        if (!enforcePersistence) yield break;

        if (path == TeamRoster)
        {
            var roster = syntax.DescendantNodes().OfType<RecordDeclarationSyntax>().FirstOrDefault();
            if (roster?.ParameterList?.Parameters is not { } fields
                || !fields.Any(field => field.Identifier.ValueText == "Version" && field.Type?.ToString() == "int"))
                yield return (syntax, "DOA_UNVERSIONED_TEAM_MISSION", "Persist the frozen team roster as a versioned mission identity.");
        }

        var imports = syntax.DescendantNodes().OfType<UsingDirectiveSyntax>().ToArray();
        var aliases = imports.Where(import => import.Alias != null && import.Name != null)
            .GroupBy(import => import.Alias!.Name.Identifier.ValueText, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(import => Name(import.Name!)).ToArray(), StringComparer.Ordinal);

        if (!daoOwner)
        {
            foreach (var import in imports)
            {
                string imported = import.Name?.ToString().Replace("global::", "", StringComparison.Ordinal) ?? "";
                if (ProviderNamespaces.Any(provider => imported == provider || imported.StartsWith(provider + ".", StringComparison.Ordinal)))
                    yield return (import, "DOA_DIRECT_DATABASE_ACCESS", "Database providers and SQL mappers belong in DAO implementations.");
            }

            foreach (var literal in syntax.DescendantNodes().OfType<LiteralExpressionSyntax>())
            {
                if (literal.Token.Value is string value && Sql.IsMatch(value))
                    yield return (literal, "DOA_DIRECT_DATABASE_ACCESS", "SQL belongs in the DAO implementation.");
            }
            foreach (var interpolation in syntax.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>())
            {
                string text = string.Concat(interpolation.Contents.Select(piece =>
                    piece is InterpolatedStringTextSyntax literal ? literal.TextToken.ValueText : "?"));
                if (Sql.IsMatch(text))
                    yield return (interpolation, "DOA_DIRECT_DATABASE_ACCESS", "Build SQL only inside the DAO implementation.");
            }

            foreach (var creation in syntax.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>())
            {
                string type = CreatedType(creation);
                if (zone && !composition && path != DungeonGeneratorModule
                    && IsType(type, candidate => candidate is "DungeonGenerator" or "DungeonLayoutGenerator"))
                    yield return (creation, "DOA_COMPETING_DUNGEON_GENERATION", "Inject IMissionDungeonGenerator in mission consumers.");
                if (IsType(type, IsDatabaseObject) && !IsConnectorFactory(path, creation))
                    yield return (creation, "DOA_DIRECT_DATABASE_ACCESS", "Construct provider database objects only in their authorized persistence owner.");
                if (IsType(type, IsConcreteDao) && !IsCompositionWiring(path, creation))
                    yield return (creation, "DOA_CONCRETE_DAO", "Inject the existing DAO contract. Bound concrete DAO construction belongs to composition or the DAO implementation.");
            }
        }

        if (zone || path.StartsWith(Persistence, StringComparison.Ordinal))
        {
            foreach (var declaration in syntax.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                string type = declaration.Identifier.ValueText;
                if (zone && path != DungeonGeneratorModule && type is "DungeonGenerator" or "DungeonLayoutGenerator")
                    yield return (declaration, "DOA_COMPETING_DUNGEON_GENERATION", "Use the existing mission dungeon generation module and AO generator.");
                if (IsPersistenceContract(type)
                    && !(path == AccountContract && type == "IAccountDao"
                        && declaration is InterfaceDeclarationSyntax { TypeParameterList: null, Parent: BaseNamespaceDeclarationSyntax ns }
                        && ns.Parent is CompilationUnitSyntax && ns.Name.ToString() == "AORebirth.Interfaces.Persistence.Accounts")
                    && (path != CharacterPersistenceContract || type != "ICharacterPersistenceDao")
                    && (path != WorldSpawnLifecycleContract || type != "IWorldSpawnLifecycleDao"))
                    yield return (declaration, "DOA_COMPETING_PERSISTENCE", "Extend the existing persistence contract instead of adding a separate persistence abstraction.");
            }
        }

        string? owner = OwnerOfPath(path);
        bool doorRuntime = path is DoorEntity or DoorHandler or DungeonPlayfield
            || path.StartsWith(Core + "WorldSimulation/", StringComparison.Ordinal);
        bool chestRuntime = path is ChestEntity or DoaMissionChestBoundary.TrapPath || doorRuntime;
        bool gameplayConsumer = owner != null || handlers;
        if (gameplayConsumer || chestRuntime)
        {
            foreach (var type in syntax.DescendantNodes().OfType<TypeSyntax>()
                .Where(type => type.Parent is ParameterSyntax or VariableDeclarationSyntax or PropertyDeclarationSyntax or TypeArgumentListSyntax))
            {
                string name = Name(type);
                if (gameplayConsumer && IsType(name, IsConcreteDao))
                    yield return (type, "DOA_CONCRETE_DAO", "Gameplay and network consumers depend on DAO interfaces.");
                if (IsType(name, IsUnauthorizedDependency))
                    yield return (type, "DOA_UNAUTHORIZED_MODULE_DEPENDENCY", "Access another gameplay owner through its module contract.");
            }
            foreach (var creation in syntax.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
                if (IsType(Name(creation.Type), IsUnauthorizedDependency))
                    yield return (creation, "DOA_UNAUTHORIZED_MODULE_DEPENDENCY", "Gameplay modules receive other owners through their declared contracts.");

            foreach (var import in gameplayConsumer ? imports : [])
            {
                string[] parts = (import.Name?.ToString() ?? "").Split('.');
                int core = Array.IndexOf(parts, "Core");
                if (core < 0 || core + 2 >= parts.Length) continue;
                string? importedOwner = Owner(parts[core + 1], exact: true);
                if (importedOwner != null && importedOwner != owner && parts.Skip(core + 2).Any(part => part is "Internal" or "Implementation"))
                    yield return (import, "DOA_UNAUTHORIZED_MODULE_DEPENDENCY", "An implementation namespace is private to its gameplay module.");
            }
        }

        foreach (var call in syntax.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            string method = Name(call.Expression);
            if (!daoOwner && IsDatabaseCall(call, method))
                yield return (call, "DOA_DIRECT_DATABASE_ACCESS", "Execute database commands and open transactions in the DAO implementation.");
            if (doorRuntime && (method is "Execute" or "GetFlag" or "SaveFlag")
                && call.Expression is MemberAccessExpressionSyntax receiverOfDoorDao
                && IsType(ReceiverType(call, receiverOfDoorDao.Expression, unwrapNullable: true) ?? "",
                    type => type is "IMissionDao" or "IMissionDaoTransaction"))
                yield return (call, "DOA_TRANSACTION_BYPASS", "Use the mission door module for durable door interactions.");
            if (chestRuntime && (!doorRuntime || method == "ReadCharacterQuest")
                && (method is "Execute" or "GetFlag" or "SaveFlag" or "ReadCharacterQuest")
                && call.Expression is MemberAccessExpressionSyntax receiverOfChestDao
                && IsType(ReceiverType(call, receiverOfChestDao.Expression, unwrapNullable: true) ?? "",
                    type => type is "IMissionDao" or "IMissionDaoTransaction" or "ICharacterQuestCompletionTransaction"))
                yield return (call, "DOA_TRANSACTION_BYPASS", "Use the mission container interaction module for durable chest state.");

            if ((handlers || composition) && GameplayOperations.Contains(method, StringComparer.Ordinal))
                yield return (call, "DOA_GAMEPLAY_IN_DISPATCH", "Delegate gameplay operations to the owning module from a handler or composition root.");
            if (handlers && (method is "ApplyFlags" or "OpenByTouch" or "CloseAfterTouch" or "ApplyPlayerUnlock" or "RestoreUnlocked")
                && call.Expression is MemberAccessExpressionSyntax receiverOfDoor
                && IsType(ReceiverType(call, receiverOfDoor.Expression, unwrapNullable: true) ?? "", type => type == "Door"))
                yield return (call, "DOA_GAMEPLAY_IN_DISPATCH", "Dispatch door interactions through the existing target contracts.");
            if ((handlers || composition) && (method is "TryTriggerTrap" or "TryUnlock" or "CommitMissionUnlock" or "RestoreMissionUnlock"
                    || method == "TryBreakAndEnter" && call.Expression is MemberAccessExpressionSyntax pickTarget
                    && IsType(ReceiverType(call, pickTarget.Expression, unwrapNullable: true) ?? "", type => type == "Chest")))
                yield return (call, "DOA_GAMEPLAY_IN_DISPATCH", "Dispatch lockpicking through IBreakAndEnterTarget and leave mission trap state to its owning module.");
            if (zone && !handlers && !composition
                && path is not (DoaMissionChestBoundary.InteractionPath or DoaMissionChestBoundary.PopulationPath)
                && (method is "TryTriggerTrap" or "TryUnlock") && call.Expression is MemberAccessExpressionSyntax interaction
                && IsType(ReceiverType(call, interaction.Expression, unwrapNullable: true) ?? "",
                    type => type is "IMissionContainerInteractionModule" or DoaMissionChestBoundary.InteractionModule))
                yield return (call, "DOA_TRANSACTION_BYPASS", "Submit a durable chest transition through the owning sealed population.");

            if (path is DungeonService or DungeonPlayfield && method is "BuildLayout" or "LoadStyle"
                && call.Expression is MemberAccessExpressionSyntax receiverOfLayout
                && Name(receiverOfLayout.Expression) is "DungeonCollisionBuilder" or "DungeonStyleCatalog" or "DungeonGenerator")
                yield return (call, "DOA_UNVERSIONED_DUNGEON_INPUT", "Use the layout returned by the mission dungeon module.");

            if (zone && MissionWorkflowIssue(path, call, method) is string reason)
                yield return (call, "DOA_TRANSACTION_BYPASS", reason);

            if ((handlers || composition) && method == "TryAbandon"
                && (call.Expression is not MemberAccessExpressionSyntax journal
                    || !IsType(ReceiverType(call, journal.Expression) ?? "", type => type == "IGeneratedMissionLifecycleModule")))
                yield return (call, "DOA_GAMEPLAY_IN_DISPATCH", "Dispatch journal abandonment through IGeneratedMissionLifecycleModule.");

            // The single-argument DAO operation must pass through the service that coordinates
            // the player's persistence gate, commit outcome and in-memory cash update.
            if (zone && method == "PublishOffers" && call.ArgumentList.Arguments.Count == 1
                && !(path == Core + "Missions/GeneratedMissionService.cs" && IsMember(call, "GeneratedMissionService", "PublishOffers")))
                yield return (call, "DOA_TRANSACTION_BYPASS", "Publish mission offers through GeneratedMissionService.PublishOffers.");

            if (zone && method == "Persist" && call.Expression is MemberAccessExpressionSyntax receiver
                && ReceiverType(call, receiver.Expression) is string contract)
            {
                if (IsType(contract, type => type is "IInventoryMutationPersistence" or "MySqlInventoryMutationPersistence")
                    && !(path == Core + "Inventory/InventoryActionService.cs" && IsMember(call, "InventoryActionService", "TryCommit")))
                    yield return (call, "DOA_TRANSACTION_BYPASS", "Commit inventory mutations through InventoryActionService.TryCommit.");
                if (IsType(contract, type => type is "ITradePersistence" or "MySqlTradePersistence")
                    && !(path == Core + "Trade/TradeService.cs" && IsMember(call, "TradeService", "PersistPlan")))
                    yield return (call, "DOA_TRANSACTION_BYPASS", "Commit trade through TradeService so inventory and currency changes share its transaction.");
            }
        }

        if (path is TerminalHandler or AcceptanceHandler)
        {
            var (contract, action, packet) = path == TerminalHandler
                ? ("IMissionTerminalModule", "Roll", "QuestAlternativeMessage")
                : ("IMissionAcceptanceModule", "Accept", "CreateQuestMessage");
            foreach (var method in syntax.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(method => method.Identifier.ValueText == "Handle"))
                if (!IsPacketDispatch(method, contract, action, packet))
                    yield return (method, "DOA_GAMEPLAY_IN_DISPATCH", "Forward the decoded message and session to " + contract + ".");
        }

        if (path == JournalHandler)
        {
            foreach (var method in syntax.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(method => method.Identifier.ValueText == "Handle"
                    && method.ParameterList.Parameters.FirstOrDefault()?.Type is TypeSyntax packet && Name(packet) == "QuestMessage"))
                if (!method.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(call =>
                    call.Expression is MemberAccessExpressionSyntax receiver && Name(receiver) == "TryAbandon"
                    && IsType(ReceiverType(call, receiver.Expression) ?? "", type => type == "IGeneratedMissionLifecycleModule")))
                    yield return (method, "DOA_GAMEPLAY_IN_DISPATCH", "The journal handler must dispatch abandonment to its lifecycle module.");
        }

        bool IsType(string type, Func<string, bool> predicate) => predicate(type)
            || aliases.TryGetValue(type, out string[]? targets) && targets.Any(predicate);

        bool IsUnauthorizedDependency(string type) => gameplayConsumer
            ? ForeignModule(owner, type)
            : type is DoaMissionDoorBoundary.Module or DoaMissionChestBoundary.InteractionModule or DoaMissionChestBoundary.TrapModule;
    }

    private static string? MissionWorkflowIssue(string path, InvocationExpressionSyntax call, string method)
    {
        switch (method)
        {
            case "AcceptOffer":
                return path == AcceptanceModule && IsMember(call, "MissionAcceptanceModule", "Accept")
                    ? null : "Accept offers through IMissionAcceptanceModule and the established dungeon transaction owner.";
            case "ReadCurrentOffer":
                return path == DungeonService && IsMember(call, "QuestDungeonService", "AcceptOffer") && HoldsPlayerGate(call)
                    ? null : "Read the exact current offer within the gated acceptance workflow.";
            case "ReadOffers" when path == DungeonService && IsMember(call, "QuestDungeonService", "AcceptOffer"):
                return "Read the exact current offer instead of traversing offer history during acceptance.";
            case "TryAcceptOfferQuest":
                if (path == DungeonService && IsMember(call, "QuestDungeonService", "AcceptOffer") && HoldsPlayerGate(call)
                    || path == DungeonService && IsMember(call, "QuestDungeonService", "AcceptSelectedOffer") && RequiresHeldPlayerGate(call)
                    || IsQuestStoreForwarder(path, call, method))
                    return null;
                return "Persist accepted missions only through the existing character-quest store and gated acceptance workflow.";
            case "TryAcceptTeamOfferQuest":
            case "ReadTeamOfferAcceptance":
                return IsQuestStoreForwarder(path, call, method)
                    || path == TeamAcceptance && IsMember(call, "QuestDungeonService", "CommitTeamOffer") && RequiresHeldTeamGates(call)
                    || path == CrossZoneTeamAcceptance && IsGuardedCrossZoneTeamStoreCall(call, method)
                    ? null : "Commit or reconcile team acceptance through the quest store under the participant gates or the sealed cross-zone reservation.";
            case "EndTeamQuest":
                return IsQuestStoreForwarder(path, call, method)
                    || path == DungeonService && IsMember(call, "QuestDungeonService", "EndDungeon")
                    ? null : "Retire a team mission through its shared dungeon lifecycle and existing quest store.";
            case "TryEarnCharacterQuest":
                return path == Core + "Quests/QuestService.Tokens.cs" && IsMember(call, "QuestService", "EarnWithToken")
                    ? null : "Earn mission completion through the existing transaction and token-freeze owner.";
            case "TryEarnBoundObjective":
            case "TryCommitObjectivePickup":
                return path == ObjectiveModule
                    && call.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText == "MissionObjectiveModule"
                    ? null : "Only the mission objective module submits an authorized objective to QuestService for persistence.";
            case "TryCollectCharacterQuestItem":
            case "TryCompleteCharacterQuest":
                return path == Core + "Quests/QuestService.Completion.cs"
                    && (HoldsPlayerGate(call) || RequiresHeldPlayerGate(call))
                    && call.Ancestors().OfType<InvocationExpressionSyntax>().Any(IsMissionCompletionTransaction)
                    ? null : "Use the existing mission DAO transaction under the player persistence gate.";
            default:
                return null;
        }
    }

    private static bool IsQuestStoreForwarder(string path, InvocationExpressionSyntax call, string method)
        => path == Core + "Data/CharacterQuestStore.cs"
            && (IsMember(call, "MySqlCharacterQuestStore", method) || IsMember(call, "ICharacterQuestStore", method));

    private static bool RequiresHeldTeamGates(InvocationExpressionSyntax call)
        => RequiresHeldPlayerGate(call)
            && call.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Body?.Statements.Skip(1).FirstOrDefault()
                is IfStatementSyntax
                {
                    Condition: InvocationExpressionSyntax
                    {
                        Expression: MemberAccessExpressionSyntax list,
                        ArgumentList.Arguments: [ArgumentSyntax { Expression: SimpleLambdaExpressionSyntax lambda }]
                    },
                    Statement: ThrowStatementSyntax,
                    Else: null
                }
            && Name(list.Expression) == "keys" && Name(list) == "Any"
            && lambda.Body is PrefixUnaryExpressionSyntax { Operand: InvocationExpressionSyntax check } negation
            && negation.OperatorToken.ValueText == "!"
            && check.Expression is MemberAccessExpressionSyntax monitor && Name(monitor.Expression) == "Monitor"
            && Name(monitor) == "IsEntered"
            && check.ArgumentList.Arguments is [ArgumentSyntax { Expression: MemberAccessExpressionSyntax gate }]
            && Name(gate) == "PersistenceGate" && gate.Expression is MemberAccessExpressionSyntax receiver
            && Name(receiver) == "Member" && Name(receiver.Expression) == lambda.Parameter.Identifier.ValueText;

    private static bool IsGuardedCrossZoneTeamStoreCall(InvocationExpressionSyntax call, string operation)
    {
        if (call.Expression is not MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax receiver }
            || Name(receiver) != "_store"
            || call.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault() is not
                { Parent: ClassDeclarationSyntax owner } method || owner.Identifier.ValueText != "QuestDungeonService"
            || method.ParameterList.Parameters.Any(parameter => parameter.Identifier.ValueText == "_store")
            || method.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(local => local.Identifier.ValueText == "_store"))
            return false;

        return (operation, method.Identifier.ValueText) switch
        {
            ("TryAcceptTeamOfferQuest", "CoordinateTeamAcceptanceAsync") => IsSealedTeamCommit(call, method),
            ("ReadTeamOfferAcceptance", "ReadTeamCommit") =>
                method.ExpressionBody?.Expression.Span == call.Span
                && method.ParameterList.Parameters is [ParameterSyntax coordinator]
                && Matches(coordinator.Type, "TeamCommitPlan") && coordinator.Identifier.ValueText == "plan"
                && HasArguments(call, "plan.Quest.OwnerId", "plan.OfferType", "plan.OfferInstance", "plan.Quest", "plan.Assignments", "plan.Tool"),
            ("ReadTeamOfferAcceptance", "ResolveTeamGrantAsync") => IsRecipientTeamRecovery(call, method),
            _ => false
        };
    }

    private static bool IsSealedTeamCommit(InvocationExpressionSyntax call, MethodDeclarationSyntax method)
    {
        if (!HasArguments(call, "owner", "offer.OfferType", "offer.OfferInstance", "quest", "assignments", "plan.Tool",
                "DateTime.UtcNow.Ticks", "deadline")
            || !method.ParameterList.Parameters.Any(parameter =>
                parameter.Identifier.ValueText == "world" && Matches(parameter.Type, "WorldLink"))
            || call.Parent is not AssignmentExpressionSyntax assignment || !Matches(assignment.Left, "committed")
            || assignment.Parent is not ExpressionStatementSyntax { Parent: BlockSyntax commitBody }
            || commitBody.Parent is not TryStatementSyntax { Parent: BlockSyntax scope } commit
            || commit.Block.Span != commitBody.Span)
            return false;

        int commitIndex = scope.Statements.IndexOf(commit);
        var preceding = scope.Statements.Take(commitIndex).ToArray();
        int guardIndex = Array.FindLastIndex(preceding, statement => statement is IfStatementSyntax);
        if (guardIndex < 1 || preceding[guardIndex] is not IfStatementSyntax { Else: null } guard
            || guard.Statement is not (ReturnStatementSyntax { Expression: null }
                or BlockSyntax { Statements: [ReturnStatementSyntax { Expression: null }] })
            || !Matches(guard.Condition, "!seal.Ok || Stopwatch.GetTimestamp() >= deadline")
            || !Declares(preceding[guardIndex - 1], "seal", "await world.SealMissionAcceptanceAsync(operation)")
            || method.Body?.Statements.Any(statement => statement.SpanStart < scope.SpanStart
                && Declares(statement, "started", "Stopwatch.GetTimestamp()")) != true)
            return false;

        int deadlineIndex = Array.FindIndex(preceding, statement =>
            Declares(statement, "deadline", "TeamDeadline(started, open.CommitWindowMilliseconds)"));
        if (deadlineIndex <= 0 || deadlineIndex >= guardIndex - 1 || !preceding.Take(deadlineIndex).Any(statement =>
                Declares(statement, "open", "await world.OpenMissionAcceptanceAsync(operation, owner, roster.TeamId, members)")))
            return false;

        // The DAO repeats the deadline check after locking participant rows.
        return KeepsInputsStable(method, "seal", "deadline", "operation", "started", "open");
    }

    private static bool IsRecipientTeamRecovery(InvocationExpressionSyntax call, MethodDeclarationSyntax method)
    {
        if (!HasArguments(call, "commit.Quest.OwnerId", "commit.OfferType", "commit.OfferInstance", "commit.Quest",
                "commit.Assignments", "commit.Tool", "character")
            || !method.ParameterList.Parameters.Any(parameter =>
                parameter.Identifier.ValueText == "grant" && Matches(parameter.Type, "RemoteTeamGrant"))
            || call.Parent is not ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 0 } lambda
            || lambda.Parent is not ArgumentSyntax { Parent: ArgumentListSyntax { Arguments.Count: 1, Parent: InvocationExpressionSyntax task } }
            || !Matches(task.Expression, "Task.Run")
            || task.Parent is not AwaitExpressionSyntax { Parent: ConditionalExpressionSyntax branch } read
            || branch.WhenFalse.Span != read.Span
            || !Matches(branch.Condition, "commit == null") || !Matches(branch.WhenTrue, "TeamMissionAcceptanceCommitState.NotCommitted")
            || method.Body?.Statements is not { } statements)
            return false;

        return statements is
            [LocalDeclarationStatementSyntax recipient, IfStatementSyntax { Else: null } owns, LocalDeclarationStatementSyntax plan, ..]
            && plan.SpanStart < call.SpanStart && Declares(recipient, "character", "grant.Request.CharacterId")
            && Matches(owns.Condition, "!_remoteTeamGrants.TryGetValue(character, out RemoteTeamGrant? current) || !ReferenceEquals(current, grant)")
            && owns.Statement is ReturnStatementSyntax && Declares(plan, "commit", "grant.Commit")
            && KeepsInputsStable(method, "character", "commit", "grant");
    }

    private static bool KeepsInputsStable(MethodDeclarationSyntax method, params string[] names)
    {
        return !method.DescendantNodes().Any(node => node switch
        {
            GotoStatementSyntax => true,
            AssignmentExpressionSyntax write => WritesInput(write.Left),
            PrefixUnaryExpressionSyntax write when write.IsKind(SyntaxKind.PreIncrementExpression)
                || write.IsKind(SyntaxKind.PreDecrementExpression) => WritesInput(write.Operand),
            PostfixUnaryExpressionSyntax write when write.IsKind(SyntaxKind.PostIncrementExpression)
                || write.IsKind(SyntaxKind.PostDecrementExpression) => WritesInput(write.Operand),
            ArgumentSyntax write when write.RefKindKeyword.ValueText is "ref" or "out" => WritesInput(write.Expression),
            _ => false
        });

        bool WritesInput(SyntaxNode node) => node.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
            .Any(identifier => names.Contains(identifier.Identifier.ValueText, StringComparer.Ordinal));
    }

    private static bool HasArguments(InvocationExpressionSyntax call, params string[] expected)
    {
        var arguments = call.ArgumentList.Arguments;
        return arguments.Count == expected.Length && arguments.Zip(expected).All(pair =>
            pair.First.NameColon == null && pair.First.RefKindKeyword.RawKind == 0 && Matches(pair.First.Expression, pair.Second));
    }

    private static bool Declares(StatementSyntax statement, string local, string value)
        => statement is LocalDeclarationStatementSyntax { Declaration.Variables: [VariableDeclaratorSyntax declaration] }
            && declaration.Identifier.ValueText == local && Matches(declaration.Initializer?.Value, value);

    private static bool Matches(SyntaxNode? actual, string expression)
        => actual != null && SyntaxFactory.AreEquivalent(actual, SyntaxFactory.ParseExpression(expression));

    private static bool HoldsPlayerGate(SyntaxNode node)
        => node.Ancestors().OfType<LockStatementSyntax>().Any(scope => scope.Expression
            is MemberAccessExpressionSyntax access && Name(access) == "PersistenceGate");

    private static bool IsMissionCompletionTransaction(InvocationExpressionSyntax call)
    {
        if (call.Expression is not MemberAccessExpressionSyntax execute || Name(execute) != "Execute")
            return false;
        if (ReceiverType(call, execute.Expression, unwrapNullable: true) is string type)
            return type == "IMissionDao";

        // The other QuestService partial declares this field. The caller has already checked the completion file.
        ExpressionSyntax receiver = execute.Expression is PostfixUnaryExpressionSyntax suppression
            && suppression.OperatorToken.ValueText == "!" ? suppression.Operand : execute.Expression;
        return receiver is IdentifierNameSyntax name && name.Identifier.ValueText == "_completionDao"
            && call.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText == "QuestService";
    }

    private static bool RequiresHeldPlayerGate(InvocationExpressionSyntax call)
        => call.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Body?.Statements.FirstOrDefault() is
            IfStatementSyntax
            {
                Condition: PrefixUnaryExpressionSyntax { Operand: InvocationExpressionSyntax check } negation,
                Statement: ThrowStatementSyntax,
                Else: null
            }
        && negation.OperatorToken.ValueText == "!"
        && check.Expression is MemberAccessExpressionSyntax member && Name(member) == "IsEntered" && Name(member.Expression) == "Monitor"
        && check.ArgumentList.Arguments is [ArgumentSyntax { Expression: MemberAccessExpressionSyntax gate }]
        && Name(gate) == "PersistenceGate";

    private static bool IsPacketDispatch(MethodDeclarationSyntax method, string contract, string action, string packet)
    {
        var parameters = method.ParameterList.Parameters;
        ExpressionSyntax? expression = method.ExpressionBody?.Expression;
        if (method.Body?.Statements is [ExpressionStatementSyntax statement]) expression = statement.Expression;
        if (parameters.Count != 2 || expression is not InvocationExpressionSyntax call
            || call.ArgumentList.Arguments.Count != 2 || call.ArgumentList.Arguments[1].Expression is not IdentifierNameSyntax session
            || Name(session) != parameters[1].Identifier.ValueText)
            return false;

        string input = parameters[0].Identifier.ValueText;
        ExpressionSyntax message = call.ArgumentList.Arguments[0].Expression;
        if (parameters[0].Type != null && Name(parameters[0].Type!) == "MessageBody")
            return call.Expression is IdentifierNameSyntax target && Name(target) == "Handle"
                && message is CastExpressionSyntax cast && Name(cast.Type) == packet
                && cast.Expression is IdentifierNameSyntax argument && Name(argument) == input;

        if (call.Expression is not MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax receiver } member
            || Name(member) != action || message is not IdentifierNameSyntax request || Name(request) != input
            || method.Parent is not ClassDeclarationSyntax handler)
            return false;

        return handler.ParameterList?.Parameters.Any(parameter => parameter.Type != null
            && Name(parameter.Type) == contract && parameter.Identifier.ValueText == Name(receiver)) == true
            || handler.Members.OfType<FieldDeclarationSyntax>().Any(field => Name(field.Declaration.Type) == contract
                && field.Declaration.Variables.Any(variable => variable.Identifier.ValueText == Name(receiver)));
    }

    private static bool IsDatabaseCall(InvocationExpressionSyntax call, string method)
    {
        if (method is "BeginTransaction" or "BeginTransactionAsync" or "ExecuteNonQuery" or "ExecuteNonQueryAsync"
            or "ExecuteReader" or "ExecuteReaderAsync" or "ExecuteScalar" or "ExecuteScalarAsync" or "CreateCommand")
            return true;
        if (call.Expression is not MemberAccessExpressionSyntax member) return false;
        string receiver = Name(member.Expression);
        return (method is "GetConnection" or "OpenConnection" && (receiver is "Connector" or "DatabaseDaoFactory" || IsDatabaseObject(receiver)))
            || (method is "Query" or "QueryAsync" or "QuerySingle" or "QuerySingleOrDefault" or "Execute" or "ExecuteAsync"
                && (receiver.TrimStart('_').Equals("db", StringComparison.OrdinalIgnoreCase)
                    || receiver.Contains("connection", StringComparison.OrdinalIgnoreCase) || receiver == "SqlMapper"));
    }

    private static string? ReceiverType(InvocationExpressionSyntax call, ExpressionSyntax receiver, bool unwrapNullable = false)
    {
        string TypeName(TypeSyntax type) => Name(unwrapNullable && type is NullableTypeSyntax nullable ? nullable.ElementType : type);

        while (receiver is ParenthesizedExpressionSyntax parentheses) receiver = parentheses.Expression;
        if (unwrapNullable && receiver is PostfixUnaryExpressionSyntax suppression && suppression.OperatorToken.ValueText == "!")
            receiver = suppression.Operand;
        if (receiver is CastExpressionSyntax cast) return TypeName(cast.Type);
        if (receiver is InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax { Name: GenericNameSyntax resolver }
            } && resolver.Identifier.ValueText is "GetService" or "GetRequiredService"
            && resolver.TypeArgumentList.Arguments is [TypeSyntax type])
            return TypeName(type);

        if (receiver is not (IdentifierNameSyntax or MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax }))
            return null;

        string identifier = Name(receiver);
        var method = call.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
        var owner = call.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault();
        var parameter = method?.ParameterList.Parameters.FirstOrDefault(parameter => parameter.Identifier.ValueText == identifier)
            ?? owner?.ParameterList?.Parameters.FirstOrDefault(parameter => parameter.Identifier.ValueText == identifier);
        if (parameter?.Type is TypeSyntax declared) return TypeName(declared);
        var local = method?.DescendantNodes().OfType<VariableDeclarationSyntax>()
            .FirstOrDefault(declaration => declaration.Variables.Any(variable => variable.Identifier.ValueText == identifier)
                && declaration.Parent is LocalDeclarationStatementSyntax statement
                && statement.SpanStart < call.SpanStart && call.Ancestors().Contains(statement.Parent));
        if (local != null) return TypeName(local.Type);
        var field = owner?.Members.OfType<FieldDeclarationSyntax>().FirstOrDefault(declaration =>
            declaration.Declaration.Variables.Any(variable => variable.Identifier.ValueText == identifier));
        return field == null ? null : TypeName(field.Declaration.Type);
    }

    private static bool IsDatabaseObject(string type) => type is "DbConnection" or "DbCommand" or "DbContext" or "TransactionScope"
        || (type.StartsWith("MySql", StringComparison.Ordinal) || type.StartsWith("Sql", StringComparison.Ordinal)
            || type.StartsWith("SQLite", StringComparison.Ordinal) || type.StartsWith("Npgsql", StringComparison.Ordinal)
            || type.StartsWith("Odbc", StringComparison.Ordinal) || type.StartsWith("OleDb", StringComparison.Ordinal))
        && (type.EndsWith("Connection", StringComparison.Ordinal) || type.EndsWith("Command", StringComparison.Ordinal)
            || type.EndsWith("Transaction", StringComparison.Ordinal));

    private static bool IsConcreteDao(string type)
        => !IsInterfaceName(type) && (type == "Dao" || type.EndsWith("Dao", StringComparison.Ordinal)
            || (type.StartsWith("MySql", StringComparison.Ordinal) || type.StartsWith("Sql", StringComparison.Ordinal))
                && (type.EndsWith("Repository", StringComparison.Ordinal) || type.EndsWith("Persistence", StringComparison.Ordinal)));

    private static bool IsPersistenceContract(string type)
        => IsInterfaceName(type) && (type.EndsWith("Dao", StringComparison.Ordinal)
            || type.EndsWith("DaoTransaction", StringComparison.Ordinal) || type.EndsWith("Repository", StringComparison.Ordinal)
            || type.EndsWith("Persistence", StringComparison.Ordinal) || type.EndsWith("UnitOfWork", StringComparison.Ordinal)
            || type.EndsWith("DataAccess", StringComparison.Ordinal)
            || type.EndsWith("Store", StringComparison.Ordinal) && Owner(type[1..], exact: false) != null)
        || type.EndsWith("DbContext", StringComparison.Ordinal);

    private static bool IsInterfaceName(string type) => type.Length > 1 && type[0] == 'I' && char.IsUpper(type[1]);

    private static bool ForeignModule(string? owner, string candidate)
        => OwnedServices.TryGetValue(candidate, out string? serviceOwner) ? serviceOwner != owner
            : candidate.EndsWith("Module", StringComparison.Ordinal) && !IsInterfaceName(candidate)
                && Owner(candidate, exact: false) is string target && target != owner;

    internal static bool IsGameplayOwner(string path) => OwnerOfPath(path) != null;

    private static string? OwnerOfPath(string path)
        => path.StartsWith(Core, StringComparison.Ordinal) ? Owner(path[Core.Length..].Split('/')[0], exact: true) : null;

    private static string? Owner(string value, bool exact)
        => ModuleOwners.FirstOrDefault(owner => owner.Prefixes.Any(prefix => exact ? value == prefix
            : value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))).Module;

    private static bool IsCompositionWiring(string path, SyntaxNode node)
        => path == Zone + "Program.cs" && IsMember(node, "Program", "BuildRootServices")
            && node.Ancestors().OfType<InvocationExpressionSyntax>().Any(call => call.Expression is MemberAccessExpressionSyntax member
                && Name(member.Expression) == "services" && Name(member) is "AddSingleton" or "AddScoped" or "AddTransient");

    private static bool IsConnectorFactory(string path, BaseObjectCreationExpressionSyntax node)
        => IsCompositionWiring(path, node)
            && node.Ancestors().OfType<BaseObjectCreationExpressionSyntax>().Any(owner => IsConcreteDao(CreatedType(owner)));

    private static bool IsMember(SyntaxNode node, string type, string method)
        => node.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText == method
            && node.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText == type;

    private static string CreatedType(BaseObjectCreationExpressionSyntax creation) => creation switch
    {
        ObjectCreationExpressionSyntax explicitType => Name(explicitType.Type),
        _ when creation.Parent is EqualsValueClauseSyntax
            { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax declaration } } => Name(declaration.Type),
        _ when creation.Parent is EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax property } => Name(property.Type),
        _ => string.Empty
    };

    private static string Name(SyntaxNode node) => node switch
    {
        SimpleNameSyntax name => name.Identifier.ValueText,
        MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
        _ => string.Empty
    };
}
