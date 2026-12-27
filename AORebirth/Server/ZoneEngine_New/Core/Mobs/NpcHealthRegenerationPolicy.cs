namespace ZoneEngine_New.Core.Mobs
{
    using System;
    using System.Collections.Frozen;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    // A few non-Shadowlands resources share the expansion bit. Compare the map resource,
    // never an instance number or a mob hash shared by two different maps.
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed class NpcCombatRegenerationScope
    {
        public required bool DisableInShadowlands { get; init; }
        public required int[] ExcludedPlayfields { get; init; }

        internal FrozenSet<int>? Validate()
        {
            if (ExcludedPlayfields == null || Array.Exists(ExcludedPlayfields, id => id <= 0))
                throw new JsonException("Health regeneration exclusions require positive playfield IDs.");
            var excluded = ExcludedPlayfields.ToFrozenSet();
            if (excluded.Count != ExcludedPlayfields.Length)
                throw new JsonException("Duplicate health regeneration playfield exclusion.");
            return DisableInShadowlands ? excluded : null;
        }
    }

    /// <summary>Authored passive health recovery. The captured HealInterval is a separate native stat.</summary>
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class NpcHealthRegenerationPolicy
    {
        internal static NpcHealthRegenerationPolicy Compatibility { get; } = new()
        {
            UsesLegacyStats = true,
            Idle = new() { Enabled = false },
            InCombat = new() { Enabled = false }
        };

        internal bool UsesLegacyStats { get; private init; }

        public required NpcHealthRegenerationRate Idle { get; init; }

        public required NpcHealthRegenerationRate InCombat { get; init; }

        internal void Validate(string context)
        {
            Idle.Validate($"{context}.Idle");
            InCombat.Validate($"{context}.InCombat");
        }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public readonly record struct NpcHealthRegenerationRate
    {
        public required bool Enabled { get; init; }

        public int HealthPerTick { get; init; }

        public double IntervalSeconds { get; init; }

        internal void Validate(string context)
        {
            bool valid = Enabled
                ? HealthPerTick > 0 && double.IsFinite(IntervalSeconds) && IntervalSeconds > 0
                : HealthPerTick == 0 && IntervalSeconds == 0;
            if (!valid)
                throw new JsonException($"{context} requires positive HealthPerTick and finite positive IntervalSeconds when enabled, or zero recovery when disabled.");
        }
    }
}
