namespace ZoneEngine.Core.Missions;

using AORebirth.Interfaces.Persistence.Missions;

// Identity schema contract: 20260908_generated_mission_state.sql owns the allocator bounds.
internal static class GeneratedMissionIdentitySpace
{
    internal const int MinimumLivePlayfield2 = GeneratedDungeonIdentity.MinimumSerial;
    internal const int MaximumLivePlayfield2 = GeneratedDungeonIdentity.MaximumSerial;
    // Historical shared-world identities must never be treated as a private DAO lease.
    internal const int LegacySharedPlayfield2 = 1419349;
}
