using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static class DoaTradeskillBoundary
{
    private const string Zone = "AORebirth/Server/ZoneEngine_New/";
    internal const string RuntimePath = Zone + "Core/Tradeskills/";
    private const string SettingsPath = Zone + "Core/Configuration/GameplaySettings.cs";
    internal const string FixedPolicyRule = "DOA_FIXED_TRADESKILL_POLICY";
    private const string PolicyBasis = "Tradeskill eligibility, skill contribution and result QL must use validated GameData.";

    internal static bool IsRuntimePath(string path) => path.StartsWith(RuntimePath, StringComparison.Ordinal);

    internal static IEnumerable<(SyntaxNode Node, string Rule, string Basis)> SourceIssues(string path, SyntaxNode syntax)
    {
        if (!path.StartsWith(Zone, StringComparison.Ordinal))
            yield break;

        bool gameplay = IsRuntimePath(path) || syntax.DescendantTokens().Any(token => token.IsKind(SyntaxKind.IdentifierToken)
            && token.ValueText == "TradeskillRecipe");
        if (!gameplay && path != SettingsPath)
            yield break;

        var statTypes = syntax.DescendantNodes().OfType<UsingDirectiveSyntax>()
            .Where(import => import.Alias != null && Name(import.Name) == "CharacterStat")
            .Select(import => import.Alias!.Name.Identifier.ValueText).Append("CharacterStat").ToHashSet(StringComparer.Ordinal);

        foreach (SyntaxNode node in syntax.DescendantNodes())
        {
            if (node is LiteralExpressionSyntax literal && DoaRules.DirectTarget(literal) is { } target
                && (target is "TradeskillXpPerQl" or "TradeskillGrantsXp"
                    || gameplay && IsTuningField(target)) && (Number(literal) is not (null or 0)
                    || literal.Kind() is SyntaxKind.TrueLiteralExpression or SyntaxKind.FalseLiteralExpression))
                yield return (node, FixedPolicyRule, PolicyBasis);
            if (gameplay && IsCompiledPolicy(node, statTypes))
                yield return (node, FixedPolicyRule, PolicyBasis);
        }
    }

    private static bool IsCompiledPolicy(SyntaxNode node, HashSet<string> statTypes) => node switch
    {
        SimpleNameSyntax name => IsLegacyPolicy(name.Identifier.ValueText),
        PropertyDeclarationSyntax property => IsLegacyPolicy(property.Identifier.ValueText),
        VariableDeclaratorSyntax variable => IsLegacyPolicy(variable.Identifier.ValueText),
        MemberAccessExpressionSyntax member => statTypes.Contains(Name(member.Expression))
            || Name(member.Expression).StartsWith("Tradeskill", StringComparison.Ordinal)
                && DoaRules.DirectTarget(member) is "ResultQl" or "QlBasis" or "Basis" or "Rounding" or "BumpAggregation",
        CastExpressionSyntax cast => statTypes.Contains(Name(cast.Type)) && Number(cast.Expression) is > 0,
        BinaryExpressionSyntax comparison => IsPolicyComparison(comparison.Left, comparison.Right, comparison.Kind())
            || IsPolicyComparison(comparison.Right, comparison.Left, comparison.Kind()),
        IsPatternExpressionSyntax test => test.Pattern.DescendantNodesAndSelf().Any(pattern => IsPolicyPattern(test.Expression, pattern)),
        SwitchExpressionSyntax selection => selection.Arms.Any(arm =>
            arm.Pattern.DescendantNodesAndSelf().Any(pattern => IsPolicyPattern(selection.GoverningExpression, pattern))),
        InvocationExpressionSyntax call => IsPolicyCall(call),
        ObjectCreationExpressionSyntax creation => Name(creation.Type) is { } type
            && type.Contains("Bump", StringComparison.Ordinal) && type.Contains("Tier", StringComparison.Ordinal)
            && creation.ArgumentList?.Arguments.Any(argument => Number(argument.Expression) is > 0) == true,
        _ => false
    };

    private static bool IsLegacyPolicy(string identifier) => identifier is
        "Implant" or "IsImplant" or "ImplantRecipe" or "NanoProgrammingStat" or "QlRangePercent";

    private static bool IsTuningField(string identifier) => identifier is
        "FixedQl" or "MinQl" or "MaxQl" or "MinSourceQl" or "MaxSourceQl" or "MinTargetQl" or "MaxTargetQl" or "MinResultQl"
        or "MaxBump" or "MaximumBump" or "MinimumQl" or "MaximumQl" or "BumpLimit" or "PerBump" or "PointsPerBump"
        or "Percent" or "SourceQuantity" or "TargetQuantity" or "ResultQuantity" or "ConsumeSource" or "ConsumeTarget"
        or "AnyOrder" or "ClampFixedQl";

    private static bool IsPolicyComparison(ExpressionSyntax value, ExpressionSyntax operand, SyntaxKind kind)
    {
        if (kind == SyntaxKind.CoalesceExpression && IsTuningField(Name(value)) && Number(operand) is double fallback && fallback != 0)
        {
            // An absent explicit quantity means one ordinary item instance, not a stack recipe.
            return fallback != 1 || Name(value) is not ("SourceQuantity" or "TargetQuantity" or "ResultQuantity");
        }
        if (kind is SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression)
        {
            if (IsSkillSelector(value) && Number(operand) is > 0 || IsRecipeSelector(value) && IsNonemptyString(operand))
                return true;
            if (IsQuality(value) && Number(operand) is >= 1)
                return true;
        }
        if (!IsQuality(value))
            return false;
        return kind switch
        {
            SyntaxKind.LessThanExpression or SyntaxKind.GreaterThanExpression
                or SyntaxKind.LessThanOrEqualExpression or SyntaxKind.GreaterThanOrEqualExpression
                or SyntaxKind.MultiplyExpression => Number(operand) is > 1 or < -1,
            SyntaxKind.AddExpression or SyntaxKind.SubtractExpression => Number(operand) is not (null or 0),
            _ => false
        };
    }

    private static bool IsPolicyPattern(ExpressionSyntax value, SyntaxNode pattern) => pattern switch
    {
        RelationalPatternSyntax relational => IsQuality(value) && Number(relational.Expression) is > 1,
        ConstantPatternSyntax constant => IsPolicyComparison(value, constant.Expression, SyntaxKind.EqualsExpression),
        _ => false
    };

    private static bool IsPolicyCall(InvocationExpressionSyntax call)
    {
        string name = Name(call.Expression);
        var arguments = call.ArgumentList.Arguments;
        if ((name is "GetOrZero" or "GetStat") && arguments.FirstOrDefault() is { } stat && Number(stat.Expression) is > 0)
            return true;
        if ((name is "Min" or "Max" or "Clamp") && arguments.Any(argument => IsQuality(argument.Expression))
            && arguments.Any(argument => Number(argument.Expression) is > 1))
            return true;
        return (name is "Equals" or "StartsWith" or "EndsWith" or "Contains") && arguments.Any(argument => IsNonemptyString(argument.Expression))
            && (call.Expression is MemberAccessExpressionSyntax member && IsRecipeSelector(member.Expression)
                || arguments.Any(argument => IsRecipeSelector(argument.Expression)));
    }

    private static bool IsQuality(ExpressionSyntax value)
        => Name(value).EndsWith("Ql", StringComparison.OrdinalIgnoreCase) || Name(value).EndsWith("Quality", StringComparison.OrdinalIgnoreCase);

    private static bool IsSkillSelector(ExpressionSyntax value)
        => Name(value) is "Stat" or "StatId" or "SkillStat" or "SkillId" or "stat" or "statId" or "skillId";

    private static bool IsRecipeSelector(ExpressionSyntax value)
        => Name(value) is "RecipeName" or "RecipeKey"
            || value is MemberAccessExpressionSyntax member && (Name(member) is "Name" or "Key")
                && Name(member.Expression).EndsWith("Recipe", StringComparison.OrdinalIgnoreCase);

    private static bool IsNonemptyString(ExpressionSyntax value)
        => value is LiteralExpressionSyntax { Token.Value: string { Length: > 0 } };

    private static double? Number(ExpressionSyntax value) => value switch
    {
        ParenthesizedExpressionSyntax group => Number(group.Expression),
        CastExpressionSyntax cast => Number(cast.Expression),
        PrefixUnaryExpressionSyntax signed when signed.IsKind(SyntaxKind.UnaryMinusExpression) => -Number(signed.Operand),
        PrefixUnaryExpressionSyntax signed when signed.IsKind(SyntaxKind.UnaryPlusExpression) => Number(signed.Operand),
        LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.NumericLiteralExpression) && literal.Token.Value is { } number
            => Convert.ToDouble(number, System.Globalization.CultureInfo.InvariantCulture),
        _ => null
    };

    private static string Name(SyntaxNode? node) => node switch
    {
        SimpleNameSyntax name => name.Identifier.ValueText,
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
        _ => string.Empty
    };
}
