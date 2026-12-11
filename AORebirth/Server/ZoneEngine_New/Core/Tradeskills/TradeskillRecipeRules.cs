namespace ZoneEngine_New.Core.Tradeskills
{
    using System;
    using System.IO;
    using System.Linq;

    public enum TradeskillInput { Source, Target }

    public enum TradeskillRounding { Ceiling, Floor, Nearest }

    public enum TradeskillEvidence { ORIGINAL_PROVEN, ORIGINAL_DOCUMENTED, LEGACY_COMPATIBLE, REBIRTH_POLICY, UNRESOLVED }

    public sealed class TradeskillRelativeQl
    {
        /// <summary>This input must reach Percent of the other input's QL.</summary>
        public TradeskillInput Input { get; set; }
        public decimal Percent { get; set; }
        public TradeskillRounding Rounding { get; set; }
    }

    public sealed partial class TradeskillRecipe
    {
        internal bool UsesExtendedRules => Priority.HasValue || MinSourceQl != 0 || MaxSourceQl != 0 || MaxTargetQl != 0
            || SourceQuantity.HasValue || TargetQuantity.HasValue || ResultQuantity.HasValue
            || RelativeQl?.Count != 0 || QualityFormula != null || FieldEvidence?.Count != 0
            || Skills?.Any(s => s == null || s.QlBasis != TradeskillInput.Target
                || s.Rounding != TradeskillRounding.Ceiling) != false;

        internal void Validate(Func<int, bool>? templateExists)
        {
            if (Source is not { Length: > 0 } || Target is not { Length: > 0 } || Result is not { LowId: > 0, HighId: >= 0 })
                throw Invalid("source, target and result template IDs are required.");
            var ids = Source.Concat(Target).Append(Result.LowId);
            if (Result.HighId > 0)
                ids = ids.Append(Result.HighId);
            foreach (int id in ids.Distinct())
            {
                if (id <= 0 || (templateExists != null && !templateExists(id)))
                    throw Invalid($"unresolved item template {id}.");
            }

            ValidateRules();
        }

        InvalidDataException Invalid(string detail) => new($"Tradeskills.json recipe '{Key}': {detail}");

        void ValidateRules()
        {
            if (!ValidInterval(MinSourceQl, MaxSourceQl) || !ValidInterval(MinTargetQl, MaxTargetQl) || MinResultQl < 0)
                throw Invalid("invalid QL bounds.");
            if (QlRangePercent is < 0 or > 100)
                throw Invalid("invalid legacy QL range percentage.");
            if (!ValidQuantity(SourceQuantity) || !ValidQuantity(TargetQuantity) || !ValidQuantity(ResultQuantity))
                throw Invalid($"quantities must be between 1 and {Inventory.InventoryStacking.MaxStackCount}.");
            if (!Enum.IsDefined(ResultQl) || FixedQl <= 0)
                throw Invalid("invalid result QL selection.");
            if (RelativeQl == null || Skills == null || FieldEvidence == null)
                throw Invalid("rule sets cannot be null.");
            if (RelativeQl.Any(r => r == null || !Enum.IsDefined(r.Input) || !ValidPercent(r.Percent) || !Enum.IsDefined(r.Rounding)))
                throw Invalid("invalid relative QL rule.");
            if (Skills.Any(s => s == null || s.Stat <= 0 || !ValidPercent(s.Percent) || s.Value < 0 || s.PerBump < 0
                || !Enum.IsDefined(s.QlBasis) || !Enum.IsDefined(s.Rounding)))
                throw Invalid("invalid skill rule.");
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

    public sealed class TradeskillQualityFormula
    {
        public TradeskillInput Basis { get; set; } = TradeskillInput.Target;
        public decimal Percent { get; set; } = 100;
        public int Offset { get; set; }
        public TradeskillRounding Rounding { get; set; }
        public int MinQl { get; set; }
        public int MaxQl { get; set; }
    }
}
