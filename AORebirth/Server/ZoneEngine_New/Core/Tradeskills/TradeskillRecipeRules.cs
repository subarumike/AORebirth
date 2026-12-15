namespace ZoneEngine_New.Core.Tradeskills
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.Json.Serialization;

    public enum TradeskillInput { Source, Target }

    public enum TradeskillRounding { Ceiling, Floor, Nearest }

    public enum TradeskillBumpAggregation { Minimum, Maximum, Sum }

    public enum TradeskillEvidence { ORIGINAL_PROVEN, ORIGINAL_DOCUMENTED, LEGACY_COMPATIBLE, REBIRTH_POLICY, UNRESOLVED }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class TradeskillRelativeQl
    {
        /// <summary>This input must reach Percent of the other input's QL.</summary>
        public required TradeskillInput Input { get; init; }
        public required decimal Percent { get; init; }
        public required TradeskillRounding Rounding { get; init; }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class TradeskillBumpTier
    {
        public required int MinQl { get; init; }
        public required int MaxBump { get; init; }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class TradeskillBumpProfile
    {
        public required TradeskillInput Basis { get; init; }
        public required TradeskillBumpTier[] Tiers { get; init; }

        internal void Validate(string name)
        {
            if (!Enum.IsDefined(Basis) || Tiers is not { Length: > 0 })
                throw new InvalidDataException($"Tradeskills.json bump profile '{name}' needs an input and ordered tiers.");
            int previous = 0;
            foreach (TradeskillBumpTier tier in Tiers)
            {
                if (tier == null || tier.MinQl <= previous || tier.MaxBump < 0)
                    throw new InvalidDataException($"Tradeskills.json bump profile '{name}' has invalid QL tiers.");
                previous = tier.MinQl;
            }
        }

        internal int Limit(int sourceQl, int targetQl)
        {
            int quality = Basis == TradeskillInput.Source ? sourceQl : targetQl;
            for (int index = Tiers.Length - 1; index >= 0; index--)
            {
                TradeskillBumpTier tier = Tiers[index];
                if (quality >= tier.MinQl)
                    return tier.MaxBump;
            }

            return 0;
        }
    }

    public sealed partial class TradeskillRecipe
    {
        TradeskillBumpProfile? _resolvedBumpProfile;

        internal int LimitBumps(int value, int sourceQl, int targetQl)
        {
            if (_resolvedBumpProfile != null)
                value = Math.Min(value, _resolvedBumpProfile.Limit(sourceQl, targetQl));
            return MaxBump is int cap ? Math.Min(value, cap) : value;
        }

        internal void Validate(Func<int, bool>? templateExists, IReadOnlyDictionary<string, TradeskillBumpProfile>? bumpProfiles)
        {
            if (Source is not { Length: > 0 } || Target is not { Length: > 0 } || Result is not { LowId: > 0, HighId: >= 0 })
                throw Invalid("source, target and result template IDs are required.");
            if (ResultQlTiers == null)
                throw Invalid("result QL tiers cannot be null.");
            int previousTierQl = 0;
            foreach (TradeskillResultQlTier tier in ResultQlTiers)
            {
                if (tier == null || tier.MinQl <= previousTierQl || tier.LowId <= 0 || tier.HighId <= 0)
                    throw Invalid("result QL tiers must have increasing positive QLs and positive template IDs.");
                previousTierQl = tier.MinQl;
            }
            var ids = Source.Concat(Target).Append(Result.LowId);
            if (Result.HighId > 0)
                ids = ids.Append(Result.HighId);
            ids = ids.Concat(ResultQlTiers.SelectMany(tier => new[] { tier.LowId, tier.HighId }));
            foreach (int id in ids.Distinct())
            {
                if (id <= 0 || (templateExists != null && !templateExists(id)))
                    throw Invalid($"unresolved item template {id}.");
            }

            ValidateRules();
            _resolvedBumpProfile = null;
            if (BumpProfile != null && (bumpProfiles == null || !bumpProfiles.TryGetValue(BumpProfile, out _resolvedBumpProfile)))
                throw Invalid($"unknown bump profile '{BumpProfile}'.");
        }

        InvalidDataException Invalid(string detail) => new($"Tradeskills.json recipe '{Key}': {detail}");

        void ValidateRules()
        {
            if (!ValidInterval(MinSourceQl, MaxSourceQl) || !ValidInterval(MinTargetQl, MaxTargetQl) || MinResultQl < 0)
                throw Invalid("invalid QL bounds.");
            if (!ValidQuantity(SourceQuantity) || !ValidQuantity(TargetQuantity) || !ValidQuantity(ResultQuantity))
                throw Invalid($"quantities must be between 1 and {Inventory.InventoryStacking.MaxStackCount}.");
            if (!Enum.IsDefined(ResultQl) || (ResultQl == TradeskillResultQl.Fixed && (FixedQl is null or <= 0 || !ClampFixedQl.HasValue)))
                throw Invalid("invalid result QL selection.");
            if (RelativeQl == null || Skills == null || FieldEvidence == null || ResultQlTiers == null)
                throw Invalid("rule sets cannot be null.");
            if (RelativeQl.Any(r => r == null || !Enum.IsDefined(r.Input) || !ValidPercent(r.Percent) || !Enum.IsDefined(r.Rounding)))
                throw Invalid("invalid relative QL rule.");
            if (Skills.Any(s => s == null || s.Stat <= 0 || !ValidPercent(s.Percent) || s.Value < 0 || s.PerBump < 0
                || !Enum.IsDefined(s.QlBasis) || !Enum.IsDefined(s.Rounding)))
                throw Invalid("invalid skill rule.");
            if (MaxBump is < 0 || (BumpAggregation is { } aggregation && !Enum.IsDefined(aggregation)))
                throw Invalid("invalid QL bump settings.");
            if (Skills.Any(s => s.PerBump > 0) && (!BumpAggregation.HasValue || (MaxBump == null && BumpProfile == null)))
                throw Invalid("contributing skills need a bump aggregation and a limit.");
            if (QualityFormula is { } formula && (!Enum.IsDefined(formula.Basis) || !ValidPercent(formula.Percent)
                || !Enum.IsDefined(formula.Rounding) || !ValidInterval(formula.MinQl, formula.MaxQl)))
                throw Invalid("invalid result QL formula.");
            if (FieldEvidence.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || !Enum.IsDefined(pair.Value)))
                throw Invalid("invalid field evidence.");
        }

        static bool ValidInterval(int min, int max) => min >= 0 && max >= 0 && (max == 0 || min <= max);
        static bool ValidPercent(decimal value) => value is >= 0 and <= int.MaxValue;
        static bool ValidQuantity(int? value) => value is null or (> 0 and <= Inventory.InventoryStacking.MaxStackCount);
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class TradeskillQualityFormula
    {
        public required TradeskillInput Basis { get; init; }
        public required decimal Percent { get; init; }
        public int Offset { get; set; }
        public required TradeskillRounding Rounding { get; init; }
        public int MinQl { get; set; }
        public int MaxQl { get; set; }
    }
}
