using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static class DoaMissionChestBoundary
{
    private const string Zone = "AORebirth/Server/ZoneEngine_New/";
    private const string Dungeons = Zone + "Core/Quests/Dungeons/";
    private const string Libraries = "AORebirth/Libraries/Source/";
    internal const string InteractionModule = "MissionContainerInteractionModule";
    internal const string TrapModule = "MissionDungeonTrapModule";
    internal const string InteractionPath = Dungeons + InteractionModule + ".cs";
    internal const string TrapPath = Dungeons + TrapModule + ".cs";
    internal const string PopulationPath = Dungeons + "MissionChestPopulation.cs";
    internal const string SnapshotPath = Dungeons + "MissionChestTrapSnapshot.cs";
    internal const string FlagContract = Libraries + "AORebirth.Interfaces/Persistence/Missions/IMissionChestPopulationTransaction.cs";
    internal const string UnversionedIdentity = "DOA_UNVERSIONED_MISSION_CHEST_IDENTITY";
    private const string ChestDao = Libraries + "AORebirth.Database/Domain/Missions/MySqlMissionDao.Chests.cs";
    private const string CleanupDao = Libraries + "AORebirth.Database/Domain/Quests/MySqlCharacterQuestDao.cs";
    private const string Flags = "MissionChestPopulationFlags";

    internal static bool IsMissionChestRuntime(string path)
        => path.StartsWith(Dungeons, StringComparison.Ordinal)
            && (path[Dungeons.Length..].StartsWith("MissionChest", StringComparison.Ordinal)
                || path is InteractionPath or TrapPath);

    internal static IEnumerable<(SyntaxNode Node, string Rule, string Basis)> SourceIssues(string path, SyntaxNode syntax)
    {
        if (!path.StartsWith(Zone, StringComparison.Ordinal) && !path.StartsWith(Libraries, StringComparison.Ordinal))
            yield break;

        foreach (var node in syntax.DescendantNodes())
        {
            if (node is TypeDeclarationSyntax type && !HasVersionedIdentity(path, type))
                yield return (type, UnversionedIdentity, "Preserve the exact accepted assignment and versioned sealed chest state.");

            if (node is LiteralExpressionSyntax literal && literal.Token.Value is string key
                && key.StartsWith("mission-chest:", StringComparison.Ordinal) && !(path == FlagContract && IsInside(literal, Flags)))
                yield return (literal, UnversionedIdentity, "Use the existing typed, versioned mission chest flag contract.");

            if (node is IdentifierNameSyntax flag && flag.Identifier.ValueText == Flags
                && !OwnsFlags(path, flag))
                yield return (flag, "DOA_TRANSACTION_BYPASS",
                    "Only the mission chest modules and the existing DAO may access sealed chest flags.");

            if (path is PopulationPath or TrapPath && node is InvocationExpressionSyntax call
                && call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "SaveFlag" })
                yield return (call, "DOA_TRANSACTION_BYPASS", "Use the mission container interaction module for durable chest transitions.");

            if (IsMissionChestRuntime(path) && node is ObjectCreationExpressionSyntax creation
                && Name(creation.Type) is "MissionChestTrapResource" or "MissionChestTrapStat"
                && creation.ArgumentList?.Arguments.Any(argument => IsFixedDefinitionValue(argument.Expression)) == true)
                yield return (creation, "DOA_LITERAL_CONTENT_IDENTITY", "Resolve trap definitions from validated GameData.");

            if (IsMissionChestRuntime(path) && node is ObjectCreationExpressionSyntax lockCreation
                && Name(lockCreation.Type) == "MissionChestLockSnapshot"
                && lockCreation.ArgumentList is { } list
                && list.Arguments.Where((argument, index) => argument.NameColon?.Name.Identifier.ValueText == "Difficulty"
                        || argument.NameColon == null && index == 1)
                    .Any(argument => IsFixedDefinitionValue(argument.Expression)))
                yield return (lockCreation, "DOA_FIXED_MISSION_POLICY", "Freeze the validated GameData lock difficulty.");
        }
    }

    private static bool OwnsFlags(string path, SyntaxNode node)
        => path is FlagContract or ChestDao or CleanupDao
            || (path == InteractionPath && IsInside(node, InteractionModule))
            || (path == PopulationPath && IsInside(node, "MissionChestPopulation"));

    private static bool HasVersionedIdentity(string path, TypeDeclarationSyntax type)
        => type.Identifier.ValueText switch
        {
            "MissionContainerBinding" => path == InteractionPath && MatchesRecord(type, requireJsonFields: false,
                ("int", "OwnerId"), ("string", "QuestId"), ("long", "AssignedAtUtcTicks"),
                ("string", "FrozenJson"), ("int", "DungeonPlayfield")),
            "MissionChestLockSnapshot" => path == InteractionPath && HasSchemaVersion(type) && MatchesRecord(type, requireJsonFields: true,
                ("int", "Version"), ("int", "Difficulty"), ("bool", "IsLocked")),
            "MissionChestTrapSnapshot" => path == SnapshotPath && HasSchemaVersion(type) && MatchesRecord(type, requireJsonFields: true,
                ("int", "Version"), ("int", "Instance"), ("MissionChestTrapResource", "Resource"), ("bool", "Triggered"))
                && HasTrapTriggerOperation(type),
            _ => true
        };

    private static bool MatchesRecord(TypeDeclarationSyntax type, bool requireJsonFields, params (string Type, string Name)[] fields)
        => type is RecordDeclarationSyntax { ParameterList.Parameters: var parameters }
            && parameters.Count == fields.Length
            && parameters.Zip(fields).All(pair => pair.First.Type?.ToString() == pair.Second.Type
                && pair.First.Identifier.ValueText == pair.Second.Name
                && (!requireJsonFields || pair.First.AttributeLists.Any(attributes =>
                    attributes.Target?.Identifier.ValueText == "property" && attributes.Attributes.Any(attribute =>
                        attribute.Name is IdentifierNameSyntax { Identifier.ValueText: "JsonRequired" }))));

    private static bool HasTrapTriggerOperation(TypeDeclarationSyntax type)
        => type.Members.OfType<PropertyDeclarationSyntax>().Any(property =>
            property.Identifier.ValueText == "TriggerOperation" && property.Type.ToString() == "Guid?"
            && property.AttributeLists.SelectMany(list => list.Attributes).Any(attribute =>
                attribute.Name.ToString() == "JsonPropertyName" && attribute.ArgumentList?.Arguments.Count == 1
                && attribute.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax { Token.ValueText: "a" }));

    private static bool HasSchemaVersion(TypeDeclarationSyntax type)
        => type.Members.OfType<FieldDeclarationSyntax>().Where(field => field.Modifiers.Any(SyntaxKind.ConstKeyword))
            .SelectMany(field => field.Declaration.Variables).Any(field => field.Identifier.ValueText == "CurrentVersion"
                && field.Initializer?.Value is LiteralExpressionSyntax { Token.Value: int version } && version > 0);

    private static bool IsInside(SyntaxNode node, string type)
        => node.Ancestors().OfType<TypeDeclarationSyntax>().Any(owner => owner.Identifier.ValueText == type);

    private static string? Name(TypeSyntax type) => type switch
    {
        SimpleNameSyntax name => name.Identifier.ValueText,
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
        _ => null
    };

    private static bool IsFixedDefinitionValue(ExpressionSyntax value)
        => value is LiteralExpressionSyntax { Token.Value: not null }
            || (value is PrefixUnaryExpressionSyntax signed
                && signed.Kind() is SyntaxKind.UnaryMinusExpression or SyntaxKind.UnaryPlusExpression
                && IsFixedDefinitionValue(signed.Operand))
            || (value is ParenthesizedExpressionSyntax parenthesized && IsFixedDefinitionValue(parenthesized.Expression))
            || (value is CastExpressionSyntax cast && IsFixedDefinitionValue(cast.Expression));
}
