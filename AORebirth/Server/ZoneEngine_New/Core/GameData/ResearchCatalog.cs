namespace ZoneEngine_New.Core.GameData
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.IO;
    using System.Linq;
    using System.Text.Json;

    using AORebirth.Core.GameData;

    /// <summary>
    /// Global completion is a single policy for all three sides, independent of character progression.
    /// Personal research tiers from Research.json (the client's perk records with flag 0x40): per research id, the research
    /// XP the tier needs (the client's progress is (needed - remaining) / needed, Gamecode.dll N3Msg_GetPerkProgress), the
    /// tier before and after it in its line, the professions that may research it (ProfessionMask, 1 &lt;&lt; profession; 0 is
    /// every profession, as the client's FUN_10052d48 reads the tier item's Profession criteria) and its minimum level.
    /// </summary>
    public sealed class ResearchCatalog
    {
        static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

        static readonly Lazy<ContentSlot<ResearchCatalog>> Runtime = new(() => Register(GameDataContentProvider.Runtime));

        readonly Dictionary<int, ResearchTier> _tiers;

        ResearchCatalog(Dictionary<int, ResearchTier> tiers, int branches, ImmutableSortedDictionary<int, GlobalRank> globalRanks)
        {
            _tiers = tiers;
            GlobalBranchCount = branches;
            GlobalRanks = globalRanks;
            CompletedGlobalIds = globalRanks.Where(pair => pair.Value.Remaining == 0).Select(pair => pair.Key).ToImmutableSortedSet();
        }

        public static ResearchCatalog Empty { get; } = new([], 0, ImmutableSortedDictionary<int, GlobalRank>.Empty);

        public static ResearchCatalog Default => Runtime.Value.Current.Value;

        internal int GlobalBranchCount { get; }
        internal readonly record struct GlobalRank(int BaseId, int ItemId, bool LandControlOnly, int Remaining);
        internal ImmutableSortedDictionary<int, GlobalRank> GlobalRanks { get; }
        internal ImmutableSortedSet<int> CompletedGlobalIds { get; }
        internal bool IsGlobalComplete(int id) => CompletedGlobalIds.Contains(id);
        internal bool HasPerk(int id, bool trained) => GlobalRanks.TryGetValue(id, out var rank) ? rank.Remaining == 0 : trained;

        public int Count => _tiers.Count;

        public bool TryGet(int researchId, out ResearchTier tier) => _tiers.TryGetValue(researchId, out tier);

        // Standalone progression fixtures can provide just the personal catalog.
        public static ResearchCatalog Load(string root)
            => Register(GameDataContentProvider.ForValidationRoot(root), requireGlobal: false).Current.Value;

        internal static ContentSlot<ResearchCatalog> Register(GameDataContentProvider provider, bool requireGlobal = true)
            => provider.Register(new ContentModule<ResearchCatalog>("Research", 1, [new(GameDataPaths.ResearchFileName)], [],
                inputs => Parse(GameDataContentProvider.DecodeText(inputs.Required(GameDataPaths.ResearchFileName)), requireGlobal)));

        static ResearchCatalog Parse(string json, bool requireGlobal)
        {
            ResearchFile file = JsonSerializer.Deserialize<ResearchFile>(json, JsonOptions)
                ?? throw Invalid("empty file");

            var tiers = new Dictionary<int, ResearchTier>();
            foreach (LineRow? line in file.PersonalResearch ?? [])
            {
                if (line == null || line.ProfessionMask < 0)
                    throw Invalid("line");

                TierRow[] rows = (line.Tiers ?? []).Where(t => t != null).Select(t => t!).OrderBy(t => t.Tier).ToArray();
                for (int i = 0; i < rows.Length; i++)
                {
                    TierRow row = rows[i];
                    if (row.Id <= 0 || row.Xp <= 0 || row.MinLevel < 0)
                        throw Invalid("tier " + row.Id);

                    int previous = i > 0 ? rows[i - 1].Id : 0;
                    int next = i + 1 < rows.Length ? rows[i + 1].Id : 0;
                    if (!tiers.TryAdd(row.Id, new ResearchTier(row.Id, line.Name ?? string.Empty, row.Tier, row.Xp,
                            Math.Max(1, row.MinLevel), line.ProfessionMask, previous, next)))
                        throw Invalid("duplicate tier " + row.Id);
                }
            }

            var branches = file.GlobalResearch ?? [];
            if (requireGlobal && branches.Length == 0)
                throw Invalid("missing global research");

            // Armor and weapon upgrades share the same base rank. Keep both branches, but publish each ID once.
            var definitions = new Dictionary<int, GlobalTier>();
            var globalRanks = ImmutableSortedDictionary.CreateBuilder<int, GlobalRank>();
            foreach (var line in branches)
            {
                if (line?.Tiers is not { Length: > 0 } ranks || string.IsNullOrWhiteSpace(line.Name))
                    throw Invalid("global branch");

                int expected = 1;
                foreach (var rank in ranks)
                {
                    if (rank == null || rank.Tier != expected++ || rank.Id <= 0 || rank.ItemId <= 0 || rank.Goal <= 0
                        || tiers.ContainsKey(rank.Id))
                        throw Invalid("global tier in " + line.Name);

                    if (!definitions.TryAdd(rank.Id, rank) && (rank.Tier != 1 || definitions[rank.Id] != rank))
                        throw Invalid("conflicting global tier " + rank.Id);
                    globalRanks[rank.Id] = new GlobalRank(ranks[0]!.Id, rank.ItemId, rank.LandControlOnly,
                        file.CompleteAllGlobalResearch ? 0 : rank.Goal);
                }
            }

            return new ResearchCatalog(tiers, branches.Length, globalRanks.ToImmutable());
        }

        static InvalidDataException Invalid(string detail) => new(GameDataPaths.ResearchFileName + ": invalid " + detail);

        sealed class ResearchFile
        {
            public LineRow?[]? PersonalResearch { get; set; }
            public bool CompleteAllGlobalResearch { get; set; } = true;
            public GlobalLine?[]? GlobalResearch { get; set; }
        }

        sealed record GlobalLine(string? Name, GlobalTier?[]? Tiers);
        sealed record GlobalTier(int Tier, int Id, int ItemId, int Goal, bool LandControlOnly);

        sealed class LineRow
        {
            public string? Name { get; set; }

            public int ProfessionMask { get; set; }

            public TierRow?[]? Tiers { get; set; }
        }

        sealed class TierRow
        {
            public int Tier { get; set; }

            public int Id { get; set; }

            public int Xp { get; set; }

            public int MinLevel { get; set; }
        }
    }

    /// <summary>One personal research tier.</summary>
    public readonly record struct ResearchTier(
        int Id, string LineName, int Tier, int Xp, int MinLevel, int ProfessionMask, int PreviousId, int NextId)
    {
        /// <summary>A character of <paramref name="profession"/> may research this line (mask 0: everyone).</summary>
        public bool AllowsProfession(int profession)
            => ProfessionMask == 0 || (profession is > 0 and < 31 && (ProfessionMask & (1 << profession)) != 0);
    }
}
