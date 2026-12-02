namespace ZoneEngine_New.Core.Quests.Dungeons;

using System;
using System.Linq;
using System.Text.Json.Serialization;

/// <summary>Versioned frozen team authority stored with one generated mission.</summary>
public sealed record AcceptedMissionTeamRoster(int Version, int TeamId, int AcceptingCharacterId,
    int[] CharacterIds, int[] KeyInstanceIds)
{
    public const int CurrentVersion = 1;

    [JsonIgnore]
    public bool IsValid => Version == CurrentVersion && TeamId > 0 && AcceptingCharacterId > 0
        && CharacterIds is { Length: > 1 } characters && KeyInstanceIds is { } keys
        && keys.Length == characters.Length && characters.Contains(AcceptingCharacterId)
        && characters.All(id => id > 0) && keys.All(id => id > 0)
        && characters.Distinct().Count() == characters.Length && keys.Distinct().Count() == keys.Length;

    public bool Includes(int characterId) => Array.IndexOf(CharacterIds, characterId) >= 0;

    public int KeyFor(int characterId) => KeyInstanceIds[Array.IndexOf(CharacterIds, characterId)];
}
