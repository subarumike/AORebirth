namespace ZoneEngine_New.Core.Quests.Dungeons;

using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using SmokeLounge.AOtomation.Messaging.GameData;

/// <summary>Explicit authored references for a chest-attached trap. Neutral wire identities are never synthesized.</summary>
public sealed record MissionChestTrapResource(
    [property: JsonPropertyName("r"), JsonRequired] int TemplateId,
    [property: JsonPropertyName("e"), JsonRequired] int EffectSourceTemplateId,
    [property: JsonPropertyName("n"), JsonRequired] int EffectNanoId,
    [property: JsonPropertyName("d"), JsonRequired] int EffectDurationCentiseconds,
    [property: JsonPropertyName("m"), JsonRequired] int EffectAmsModifier,
    [property: JsonPropertyName("p"), JsonRequired] byte PassOn,
    [property: JsonPropertyName("nt"), JsonRequired] int NeutralType,
    [property: JsonPropertyName("ni"), JsonRequired] int NeutralInstance,
    [property: JsonPropertyName("h"), JsonRequired] short HeaderStatBytes,
    [property: JsonPropertyName("s"), JsonRequired] ImmutableArray<MissionChestTrapStat> Stats,
    [property: JsonPropertyName("u"), JsonRequired] int Raw74,
    [property: JsonPropertyName("bt"), JsonRequired] int Identity78Type,
    [property: JsonPropertyName("bi"), JsonRequired] int Identity78Instance,
    [property: JsonPropertyName("ot"), JsonRequired] int Identity80Type,
    [property: JsonPropertyName("oi"), JsonRequired] int Identity80Instance,
    [property: JsonPropertyName("f"), JsonRequired] byte TrapFlags)
{
    public const byte Enabled = 0x02;

    [JsonIgnore]
    public bool IsValid => TemplateId > 0 && EffectSourceTemplateId > 0 && EffectNanoId > 0
        && EffectDurationCentiseconds > 0 && EffectAmsModifier < 0
        && PassOn <= 1
        && NeutralType > 0 && NeutralInstance >= 0 && HeaderStatBytes >= 0
        && Identity78Type > 0 && Identity78Instance > 0
        && Identity80Type >= 0 && Identity80Instance >= 0 && (Identity80Type != 0 || Identity80Instance == 0)
        && (TrapFlags & Enabled) != 0
        && !Stats.IsDefaultOrEmpty && Stats.Length <= 16
        && Stats.All(stat => stat.StatId >= 0)
        && Stats.Select(stat => stat.StatId).Distinct().Count() == Stats.Length
        && Stats.Any(stat => stat.StatId == (int)CharacterStat.StaticInstance && stat.Value == (uint)TemplateId)
        && (EffectSourceTemplateId == TemplateId || Stats.Any(stat =>
            ((CharacterStat)stat.StatId is CharacterStat.ACGItemTemplateID or CharacterStat.ACGItemTemplateID2)
            && stat.Value == (uint)EffectSourceTemplateId));
}

public readonly record struct MissionChestTrapStat(
    [property: JsonPropertyName("s"), JsonRequired] int StatId,
    [property: JsonPropertyName("v"), JsonRequired] uint Value);

/// <summary>Frozen in the owning chest's sealed mission snapshot. The chest row binds its exact parent.</summary>
public sealed record MissionChestTrapSnapshot(
    [property: JsonPropertyName("v"), JsonRequired] int Version,
    [property: JsonPropertyName("i"), JsonRequired] int Instance,
    [property: JsonPropertyName("r"), JsonRequired] MissionChestTrapResource Resource,
    [property: JsonPropertyName("t"), JsonRequired] bool Triggered = false)
{
    const int LegacyVersion = 1;
    public const int CurrentVersion = 2;

    // Keep a fixed-width slot in new armed rows so consuming a trap cannot outgrow the flag.
    [JsonPropertyName("a")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? TriggerOperation { get; init; }

    [JsonIgnore]
    public bool IsValid => Instance > 0 && Resource?.IsValid == true && (Version switch
    {
        LegacyVersion => TriggerOperation == null,
        CurrentVersion => TriggerOperation is Guid operation && (Triggered == (operation != Guid.Empty)),
        _ => false
    });
}
