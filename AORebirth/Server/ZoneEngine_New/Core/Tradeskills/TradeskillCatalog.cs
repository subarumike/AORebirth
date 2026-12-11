namespace ZoneEngine_New.Core.Tradeskills
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Tradeskill recipes: an item (Source) combined with another (Target) makes a Result. Live keeps recipes on the
    /// server only (the RDB says nothing about what two items make), so they come from <c>Tradeskills.json</c> in the
    /// GameData root (the CellAO tradeskill table, then captured and hand-checked recipes). An item matches a recipe id
    /// by its low or its high template id. Recipes carry no XP: Gameplay.json xp.tradeskillGrantsXp decides it.
    /// </summary>
    public sealed class TradeskillCatalog
    {
        public const string FileName = "Tradeskills.json";

        static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            Converters = { new JsonStringEnumConverter() }
        };

        public static readonly TradeskillCatalog Empty = new(Array.Empty<TradeskillRecipe>());

        readonly TradeskillRecipe[] _recipes;
        readonly Dictionary<int, List<TradeskillRecipe>> _bySource = new();
        readonly HashSet<int> _sourceIds = new();
        readonly HashSet<int> _targetIds = new();
        readonly bool _hasPriorities;

        public TradeskillCatalog(IEnumerable<TradeskillRecipe> recipes, Func<int, bool>? templateExists = null)
        {
            ArgumentNullException.ThrowIfNull(recipes);
            var accepted = new List<TradeskillRecipe>();
            foreach (TradeskillRecipe recipe in recipes)
            {
                if (recipe == null)
                    throw new InvalidDataException("Tradeskills.json contains a null recipe.");
                if (recipe.Source == null || recipe.Target == null || recipe.Result == null)
                    throw new InvalidDataException($"Tradeskills.json recipe '{recipe.Key}': item roles cannot be null.");
                if (recipe.UsesExtendedRules)
                    recipe.Validate(templateExists);
                if (recipe.Source.Length == 0 || recipe.Target.Length == 0 || recipe.Result.LowId <= 0)
                    continue;
                recipe.Order = accepted.Count;
                recipe.Origin = FileName;
                accepted.Add(recipe);
            }

            _recipes = accepted.ToArray();
            _hasPriorities = _recipes.Any(recipe => recipe.Priority.HasValue);
            foreach (TradeskillRecipe recipe in _recipes)
            {
                foreach (int id in recipe.Source.Distinct())
                {
                    if (!_bySource.TryGetValue(id, out List<TradeskillRecipe>? list))
                        _bySource[id] = list = new List<TradeskillRecipe>();
                    list.Add(recipe);
                    _sourceIds.Add(id);
                    if (recipe.AnyOrder) _targetIds.Add(id);
                }
                foreach (int id in recipe.Target)
                {
                    _targetIds.Add(id);
                    if (recipe.AnyOrder) _sourceIds.Add(id);
                }
            }
        }

        public int Count => _recipes.Length;

        public IReadOnlyList<TradeskillRecipe> Recipes => _recipes;

        /// <summary>
        /// The recipe for <paramref name="source"/> used on <paramref name="target"/> (each given as low and high id).
        /// <paramref name="swapped"/> is true when the items match the recipe's Target and Source the other way round
        /// (allowed only for <see cref="TradeskillRecipe.AnyOrder"/> recipes). Checks identities only.
        /// </summary>
        public bool TryMatch(int sourceLow, int sourceHigh, int targetLow, int targetHigh, out TradeskillRecipe recipe, out bool swapped)
        {
            if (!_hasPriorities)
                return TryMatchLegacy(sourceLow, sourceHigh, targetLow, targetHigh, out recipe, out swapped);

            (recipe, swapped) = Candidates(sourceLow, sourceHigh, targetLow, targetHigh).FirstOrDefault();
            return recipe != null;
        }

        internal IEnumerable<(TradeskillRecipe Recipe, bool Swapped)> Candidates(int sourceLow, int sourceHigh, int targetLow, int targetHigh)
        {
            if (_hasPriorities)
            {
                var candidates = new HashSet<(TradeskillRecipe Recipe, bool Swapped)>();
                AddPrioritized(candidates, sourceLow, sourceHigh, targetLow, targetHigh, swapped: false);
                AddPrioritized(candidates, targetLow, targetHigh, sourceLow, sourceHigh, swapped: true);
                foreach (var candidate in candidates.OrderByDescending(x => x.Recipe.Priority)
                    .ThenBy(x => x.Recipe.Order).ThenBy(x => x.Swapped))
                    yield return candidate;
            }

            // The original first matching unprioritized row remains the only legacy candidate.
            if (TryMatchLegacy(sourceLow, sourceHigh, targetLow, targetHigh, out TradeskillRecipe recipe, out bool swapped))
                yield return (recipe, swapped);
        }

        void AddPrioritized(HashSet<(TradeskillRecipe Recipe, bool Swapped)> candidates,
            int sourceLow, int sourceHigh, int targetLow, int targetHigh, bool swapped)
        {
            Add(sourceLow);
            if (sourceHigh != sourceLow)
                Add(sourceHigh);

            void Add(int id)
            {
                if (!_bySource.TryGetValue(id, out List<TradeskillRecipe>? recipes))
                    return;
                foreach (TradeskillRecipe recipe in recipes)
                {
                    if (recipe.Priority.HasValue && (!swapped || recipe.AnyOrder)
                        && (recipe.Target.Contains(targetLow) || recipe.Target.Contains(targetHigh)))
                        candidates.Add((recipe, swapped));
                }
            }
        }

        bool TryMatchLegacy(int sourceLow, int sourceHigh, int targetLow, int targetHigh,
            out TradeskillRecipe recipe, out bool swapped)
        {
            TradeskillRecipe? forward = First(sourceLow, sourceHigh, targetLow, targetHigh, anyOrderOnly: false);
            TradeskillRecipe? reverse = First(targetLow, targetHigh, sourceLow, sourceHigh, anyOrderOnly: true);
            if (forward != null && (reverse == null || forward.Order <= reverse.Order))
            {
                recipe = forward;
                swapped = false;
                return true;
            }

            recipe = reverse!;
            swapped = reverse != null;
            return swapped;
        }

        /// <summary>Whether some recipe takes an item with these ids as its source / target (the window's counters).</summary>
        public bool CanBeSource(int low, int high) => _sourceIds.Contains(low) || _sourceIds.Contains(high);

        public bool CanBeTarget(int low, int high) => _targetIds.Contains(low) || _targetIds.Contains(high);

        TradeskillRecipe? First(int sourceLow, int sourceHigh, int targetLow, int targetHigh, bool anyOrderOnly)
        {
            TradeskillRecipe? best = null;
            foreach (int id in sourceLow == sourceHigh ? new[] { sourceLow } : new[] { sourceLow, sourceHigh })
            {
                if (!_bySource.TryGetValue(id, out List<TradeskillRecipe>? list))
                    continue;
                foreach (TradeskillRecipe recipe in list)
                {
                    if (recipe.Priority.HasValue || (anyOrderOnly && !recipe.AnyOrder))
                        continue;
                    if (!recipe.Target.Contains(targetLow) && !recipe.Target.Contains(targetHigh))
                        continue;
                    if (best == null || recipe.Order < best.Order)
                        best = recipe;
                    break;
                }
            }

            return best;
        }

        public const string ReloadName = "Tradeskills";

        /// <summary>
        /// Reads <see cref="FileName"/> from the GameData root, through the GameData override folder; a missing file is
        /// empty. A file that does not parse throws.
        /// </summary>
        public static TradeskillCatalog Load(string gameDataRoot, Action<string>? log = null, Func<int, bool>? templateExists = null)
        {
            string path = AORebirth.Core.GameData.GameDataPaths.ResolveFile(gameDataRoot, FileName);
            if (!File.Exists(path))
            {
                log?.Invoke(FileName + " not found at " + path);
                return Empty;
            }

            TradeskillCatalog catalog = Parse(File.ReadAllText(path), templateExists);
            log?.Invoke(FileName + ": " + catalog.Count + " recipes from " + path);
            return catalog;
        }

        public static TradeskillCatalog Parse(string json, Func<int, bool>? templateExists = null)
        {
            TradeskillFile? file = JsonSerializer.Deserialize<TradeskillFile>(json, JsonOptions);
            return new TradeskillCatalog(file?.Recipes ?? [], templateExists);
        }

        sealed class TradeskillFile
        {
            public List<TradeskillRecipe> Recipes { get; set; } = new();
        }
    }

    /// <summary>How the result's quality is chosen.</summary>
    public enum TradeskillResultQl
    {
        /// <summary>The target's QL, plus bumps from skill above the requirement (CellAO: the implant's QL).</summary>
        Target,

        /// <summary>The source's QL.</summary>
        Source,

        /// <summary><see cref="TradeskillRecipe.FixedQl"/> (live Arete combines grant QL 1).</summary>
        Fixed
    }

    public sealed partial class TradeskillRecipe
    {
        /// <summary>"&lt;source&gt;&gt;&lt;target&gt;"; the capture tool replaces only the keys it made.</summary>
        public string Key { get; set; } = string.Empty;

        public string? Name { get; set; }

        /// <summary>Template ids (low or high) any of which makes an item this recipe's Source.</summary>
        public int[] Source { get; set; } = Array.Empty<int>();

        public int[] Target { get; set; } = Array.Empty<int>();

        /// <summary>The items may go in either order (live Arete combines accept both drags).</summary>
        public bool AnyOrder { get; set; }

        public TradeskillResult Result { get; set; } = new();

        public TradeskillResultQl ResultQl { get; set; } = TradeskillResultQl.Target;

        public int FixedQl { get; set; } = 1;

        public bool ConsumeSource { get; set; }

        public bool ConsumeTarget { get; set; }

        /// <summary>The target must be at least this QL (CellAO MinTarget, tier armour); 0 = any.</summary>
        public int MinTargetQl { get; set; }
        public int MinSourceQl { get; set; }
        public int MaxSourceQl { get; set; }
        public int MaxTargetQl { get; set; }

        /// <summary>Explicit alternatives compete by descending priority, then file order.</summary>
        public int? Priority { get; set; }

        /// <summary>Required counts. The existing ConsumeSource and ConsumeTarget flags control deduction.</summary>
        public int? SourceQuantity { get; set; }
        public int? TargetQuantity { get; set; }
        public int? ResultQuantity { get; set; }
        public List<TradeskillRelativeQl> RelativeQl { get; set; } = new();
        public TradeskillQualityFormula? QualityFormula { get; set; }
        public Dictionary<string, TradeskillEvidence> FieldEvidence { get; set; } = new();

        /// <summary>
        /// The result must reach at least this QL, bumps included, or the combine is refused (AOU: a Jobe cluster goes into a
        /// QL 99 implant only when the result bumps to QL 100); results below it cannot be picked. 0 = no check.
        /// </summary>
        public int MinResultQl { get; set; }

        /// <summary>
        /// How far below the target's QL the source may be, in percent of the target's QL (CellAO QlRangePercent;
        /// 1 means the source must be at least the target's QL); 0 = no check.
        /// </summary>
        public int QlRangePercent { get; set; }

        public List<TradeskillSkill> Skills { get; set; } = new();

        /// <summary>Most QL bumps; implant recipes are also capped by the implant's QL tier.</summary>
        public int MaxBump { get; set; }

        public bool Implant { get; set; }

        public string? Provenance { get; set; }

        public string? Evidence { get; set; }

        /// <summary>Position in the load order: lower wins when two recipes match.</summary>
        [JsonIgnore]
        public int Order { get; set; }

        [JsonIgnore]
        public string Origin { get; set; } = string.Empty;
    }

    public sealed class TradeskillResult
    {
        public int LowId { get; set; }

        public int HighId { get; set; }
    }

    public sealed class TradeskillSkill
    {
        /// <summary>Skill stat id: ME 125, EE 126, Tutoring 141, QFT 157, WS 158, PT 159, NP 160, CL 161, Psy 162, Chem 163, B&amp;E 165.</summary>
        public int Stat { get; set; }

        /// <summary>Skill needed as a percentage of the target's QL (250 = 2.5 x QL; decimals allowed, 322.5 = 3.225 x QL).</summary>
        public decimal Percent { get; set; }
        public TradeskillInput QlBasis { get; set; } = TradeskillInput.Target;
        public TradeskillRounding Rounding { get; set; }

        /// <summary>Skill points above the requirement per extra result QL; 0 = no bumps.</summary>
        public int PerBump { get; set; }

        /// <summary>
        /// Fixed skill needed whatever the target's QL ("Requires 325 Mechanical Engineering"); when above 0 it replaces
        /// Percent, and the entry gives no bumps. 0 = use Percent.
        /// </summary>
        public int Value { get; set; }
    }
}
