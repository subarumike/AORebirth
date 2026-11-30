using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static class DoaMissionDoorBoundary
{
    private const string Zone = "AORebirth/Server/ZoneEngine_New/";
    private const string Dungeons = Zone + "Core/Quests/Dungeons/";
    private const string Libraries = "AORebirth/Libraries/Source/";
    internal const string Module = "MissionDungeonDoorModule";
    internal const string ModulePath = Dungeons + Module + ".cs";
    internal const string FlagContract = Libraries + "AORebirth.Interfaces/Persistence/Missions/IMissionDao.cs";
    internal const string CleanupDao = Libraries + "AORebirth.Database/Domain/Quests/MySqlCharacterQuestDao.cs";
    internal const string UnversionedIdentity = "DOA_UNVERSIONED_MISSION_DOOR_IDENTITY";
    private const string Flag = "MissionDungeonDoorFlag";
    private const string PrefixStem = "mission-doors:";

    internal static IEnumerable<(SyntaxNode Node, string Rule, string Basis)> SourceIssues(string path, SyntaxNode syntax)
    {
        if (!path.StartsWith(Zone, StringComparison.Ordinal)
            && !path.StartsWith(Libraries, StringComparison.Ordinal))
            yield break;

        foreach (var node in syntax.DescendantNodes())
        {
            if (node is TypeDeclarationSyntax type && !HasVersionedIdentity(path, type))
                yield return (type, UnversionedIdentity,
                    "Use the existing DAO flag contract and retain the versioned mission, dungeon and placement binding.");
            if (node is LiteralExpressionSyntax literal && literal.Token.Value is string value
                && value.StartsWith(PrefixStem, StringComparison.Ordinal)
                && !(path == FlagContract && IsInside(literal, Flag)))
                yield return (literal, UnversionedIdentity, "Use the typed versioned mission door flag key.");
            if (node is IdentifierNameSyntax name && name.Identifier.ValueText == Flag
                && path != CleanupDao && path != FlagContract && !(path == ModulePath && IsInside(name, Module)))
                yield return (name, "DOA_TRANSACTION_BYPASS",
                    "Use the mission door module for durable door state and the existing DAO for assignment cleanup.");
            if (path == ModulePath && node is ObjectCreationExpressionSyntax creation
                && (creation.Type is IdentifierNameSyntax { Identifier.ValueText: "Door" }
                    || creation.Type is QualifiedNameSyntax { Right.Identifier.ValueText: "Door" })
                && creation.ArgumentList != null)
            {
                var arguments = creation.ArgumentList.Arguments;
                for (int index = 0; index < arguments.Count; index++)
                {
                    var argument = arguments[index];
                    string? parameter = argument.NameColon?.Name.Identifier.ValueText;
                    if (argument.Expression is not LiteralExpressionSyntax { Token.Value: int valueLiteral } || valueLiteral <= 0)
                        continue;
                    if (parameter == "templateId" || (parameter == null && index == 1))
                        yield return (argument, "DOA_LITERAL_CONTENT_IDENTITY", "Resolve the mission door template from GameData.");
                    if (parameter == "lockDifficulty" || (parameter == null && index == 4))
                        yield return (argument, "DOA_FIXED_MISSION_POLICY", "Use the accepted mission's existing lock difficulty policy.");
                }
            }
        }
    }

    private static bool HasVersionedIdentity(string path, TypeDeclarationSyntax type)
        => type.Identifier.ValueText switch
        {
            Flag => path == FlagContract && HasVersionedFlagKey(type),
            "MissionDungeonDoorBinding" => path.StartsWith(Dungeons, StringComparison.Ordinal)
                && HasParameters(type, ("int", "OwnerId"), ("string", "QuestId"), ("long", "AssignedAtUtcTicks"),
                    ("int", "DungeonPlayfield"), ("string", "FrozenJson")),
            "MissionDungeonDoorSnapshot" => path.StartsWith(Dungeons, StringComparison.Ordinal)
                && HasParameters(type, ("int", "Version"), ("string", "BindingSha256"), ("string", "UnlockedDoors")),
            _ => true
        };

    private static bool HasParameters(TypeDeclarationSyntax type, params (string Type, string Name)[] fields)
        => type is RecordDeclarationSyntax { ParameterList.Parameters: var parameters }
            && parameters.Count == fields.Length
            && parameters.Zip(fields).All(pair => pair.First.Default == null
                && pair.First.Type is PredefinedTypeSyntax declared && declared.Keyword.ValueText == pair.Second.Type
                && pair.First.Identifier.ValueText == pair.Second.Name);

    private static bool HasVersionedFlagKey(TypeDeclarationSyntax type)
    {
        var constants = type.Members.OfType<FieldDeclarationSyntax>()
            .Where(field => field.Modifiers.Any(SyntaxKind.ConstKeyword)).SelectMany(field => field.Declaration.Variables);
        if (constants.FirstOrDefault(field => field.Identifier.ValueText == "Version")?.Initializer?.Value
                is not LiteralExpressionSyntax { Token.Value: int version } || version <= 0
            || constants.FirstOrDefault(field => field.Identifier.ValueText == "Prefix")?.Initializer?.Value
                is not LiteralExpressionSyntax { Token.Value: string prefix }
            || prefix != PrefixStem + "v" + version.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":")
            return false;

        return type.Members.OfType<MethodDeclarationSyntax>().Any(method => method.Identifier.ValueText == "Key"
            && method.Modifiers.Any(SyntaxKind.StaticKeyword)
            && method.ReturnType is PredefinedTypeSyntax { Keyword.ValueText: "string" }
            && method.ParameterList.Parameters is [ParameterSyntax
                {
                    Type: PredefinedTypeSyntax { Keyword.ValueText: "long" },
                    Default: null
                } assignment]
            && method.DescendantNodes().OfType<IdentifierNameSyntax>().Any(name => name.Identifier.ValueText == "Prefix")
            && method.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(name => name.Identifier.ValueText == assignment.Identifier.ValueText));
    }

    private static bool IsInside(SyntaxNode node, string type)
        => node.Ancestors().OfType<TypeDeclarationSyntax>().Any(owner => owner.Identifier.ValueText == type);
}
