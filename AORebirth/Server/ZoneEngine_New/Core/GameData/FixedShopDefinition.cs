namespace ZoneEngine_New.Core.GameData;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>A native vendor with an exhaustive list of fixed-quality items.
/// A zero-QL possession row names the access item and is never merchandise.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class FixedShopDefinition
{
    public required int TemplateId { get; init; }
    public required string StockHash { get; init; }
    public required int[] AllowedSides { get; init; }
    public string? KeyHash { get; init; }
    public required bool RequireKey { get; init; }

    internal void Validate(string hash, List<List<int>> equipment)
    {
        if (TemplateId <= 0 || string.IsNullOrWhiteSpace(StockHash)
            || AllowedSides is not { Length: > 0 }
            || AllowedSides.Distinct().Count() != AllowedSides.Length
            || (KeyHash != null && (string.IsNullOrWhiteSpace(KeyHash) || KeyHash == StockHash))
            || (RequireKey && KeyHash == null)
            || equipment == null || equipment.Count(row => row is [var low, var high]
                && low == TemplateId && high == TemplateId) != 1)
            throw new JsonException($"Invalid fixed shop in NPC template {hash}.");
    }
}
