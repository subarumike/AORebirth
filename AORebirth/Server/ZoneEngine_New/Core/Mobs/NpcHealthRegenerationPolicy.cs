namespace ZoneEngine_New.Core.Mobs
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;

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
