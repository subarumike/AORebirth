namespace ZoneEngine_New.Core.Playfield;

using System;
using System.Linq;
using AORebirth.Core.GameData;

/// <summary>Structural validation only. Editable placements do not require evidence approval.</summary>
internal static class SpawnContentValidation
{
    internal static bool IsValid(PlayfieldSpawnEntry? entry)
        => entry != null && !string.IsNullOrWhiteSpace(entry.HashText)
            && entry.MinLevel > 0 && entry.MaxLevel >= entry.MinLevel
            && entry.RespawnChance >= 0 && entry.RespawnChance <= 100 && entry.RespawnTime >= 0
            && (!entry.StaticTemplateId.HasValue || entry.StaticTemplateId.Value > 0)
            && (entry.UseQuestHash == null || (entry.StaticTemplateId.HasValue && entry.UseQuestHash.Length == 4
                && entry.UseQuestHash.All(char.IsAsciiLetterOrDigit)))
            && (!entry.SuppressRespawnAfterEncounterProgress
                || (!entry.StaticTemplateId.HasValue && entry.StandaloneShopKey == null))
            && (entry.NpcTemplateHash == null || (!entry.StaticTemplateId.HasValue && !string.IsNullOrWhiteSpace(entry.NpcTemplateHash)))
            && (entry.StandaloneShopKey == null || (!entry.StaticTemplateId.HasValue && entry.NpcTemplateHash == null
                && !string.IsNullOrWhiteSpace(entry.StandaloneShopKey)))
            && ValidSeasonalBinding(entry)
            && ValidSite(entry.Position, entry.Radius)
            && (entry.AdditionalPoints == null || entry.AdditionalPoints.All(p => p != null && ValidSite(p.Position, p.Radius)));

    static bool ValidSeasonalBinding(PlayfieldSpawnEntry entry)
    {
        if (entry.Extensions?.SeasonalMaster is not string master)
            return true;

        // A family match alone never approves a seasonal placement.
        return !string.IsNullOrWhiteSpace(master) && (entry.StaticTemplateId.HasValue || entry.NpcTemplateHash != null)
            && !entry.SuppressRespawnAfterEncounterProgress
            && entry.Extensions.Events is { Length: > 0 } events
            && events.Length <= (master == "halloween_all" ? 3 : 2)
            && events.All(tag => !string.IsNullOrWhiteSpace(tag?.Name)
                && HashSpawnSystem.IsHalloweenEvent(tag.Name) == (master == "halloween_all"))
            && events.Count(tag => tag.Name == master) == 1;
    }

    static bool ValidSite(float[]? position, float radius)
        => position is { Length: 3 } && position.All(float.IsFinite) && float.IsFinite(radius) && radius >= 0;
}
