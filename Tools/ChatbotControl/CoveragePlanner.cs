namespace AORebirth.ChatbotControl;

public enum CoveragePool
{
    Organization,
    Raid
}

public enum CoverageState
{
    Joining,
    Active,
    Grace,
    Releasing
}

public readonly record struct ResourceKey(CoveragePool Pool, uint Id);

public sealed record BotAvailability(string Id, CoveragePool Pool, int Capacity, bool Available);

public sealed record ResourcePresence(ResourceKey Resource, int HumanMembers);

public sealed record CoverageAssignment(
    ResourceKey Resource,
    string BotId,
    long Generation,
    CoverageState State,
    bool Joined,
    int ReservedLoad,
    DateTimeOffset? GraceStartedAt);

/// <summary>
/// In-memory planning only. A single owner must serialize calls and supply authoritative snapshots.
/// No result confirms a channel operation, and this planner is not a durable lease or fencing service.
/// </summary>
public sealed class CoveragePlanner
{
    private readonly Dictionary<ResourceKey, CoverageAssignment> assignments = new();
    private readonly TimeSpan gracePeriod;
    private long nextGeneration;
    private DateTimeOffset? lastReconcile;

    public CoveragePlanner(TimeSpan? gracePeriod = null)
    {
        this.gracePeriod = gracePeriod ?? TimeSpan.FromSeconds(60);
        if (this.gracePeriod < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(gracePeriod));
    }

    public IReadOnlyList<CoverageAssignment> Reconcile(
        IEnumerable<BotAvailability> bots,
        IEnumerable<ResourcePresence> presence,
        bool sourceFresh,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(bots);
        ArgumentNullException.ThrowIfNull(presence);
        if (this.lastReconcile.HasValue && now < this.lastReconcile.Value)
            throw new ArgumentOutOfRangeException(nameof(now), "Time must not move backwards.");

        var botList = bots.ToArray();
        var resourceList = presence.ToArray();
        if (botList.Any(bot => string.IsNullOrWhiteSpace(bot.Id) || bot.Capacity <= 0 || !Enum.IsDefined(bot.Pool)))
            throw new ArgumentException("Every bot requires a valid identity, pool and positive capacity.", nameof(bots));
        if (botList.Select(bot => bot.Id).Distinct(StringComparer.Ordinal).Count() != botList.Length)
            throw new ArgumentException("Bot identities must be unique.", nameof(bots));
        if (resourceList.Any(item => item.Resource.Id == 0 || !Enum.IsDefined(item.Resource.Pool) || item.HumanMembers < 0))
            throw new ArgumentException("Each resource requires a valid identity and non-negative human count.", nameof(presence));
        if (resourceList.Select(item => item.Resource).Distinct().Count() != resourceList.Length)
            throw new ArgumentException("Resource identities must be unique.", nameof(presence));

        var botById = botList.ToDictionary(bot => bot.Id, StringComparer.Ordinal);
        if (this.assignments.Values.Any(assignment =>
            botById.TryGetValue(assignment.BotId, out var bot) && bot.Pool != assignment.Resource.Pool))
            throw new ArgumentException("An assigned bot cannot change pools before release.", nameof(bots));
        var byResource = resourceList.ToDictionary(item => item.Resource);
        foreach (var existing in this.assignments.Values.ToArray())
        {
            if (!sourceFresh || !byResource.TryGetValue(existing.Resource, out var item))
            {
                // An unknown interval cannot count toward a continuous grace period.
                if (existing.State == CoverageState.Grace)
                    this.assignments[existing.Resource] = existing with { GraceStartedAt = null };
                continue;
            }

            bool eligible = IsEligible(item);
            if (existing.State == CoverageState.Releasing)
                continue;

            if (eligible)
            {
                var restoredState = existing.Joined ? CoverageState.Active : CoverageState.Joining;
                this.assignments[existing.Resource] = existing with
                {
                    State = restoredState,
                    GraceStartedAt = null,
                    ReservedLoad = Load(item)
                };
            }
            else
            {
                DateTimeOffset started = existing.GraceStartedAt ?? now;
                this.assignments[existing.Resource] = existing with
                {
                    State = now - started >= this.gracePeriod ? CoverageState.Releasing : CoverageState.Grace,
                    GraceStartedAt = started
                };
            }
        }

        var used = botList.ToDictionary(bot => bot.Id, _ => 0L, StringComparer.Ordinal);
        foreach (var assignment in this.assignments.Values)
        {
            if (used.ContainsKey(assignment.BotId))
                used[assignment.BotId] += assignment.ReservedLoad;
        }

        if (sourceFresh)
        {
            foreach (var item in resourceList.OrderBy(item => item.Resource.Pool).ThenBy(item => item.Resource.Id))
            {
                if (!IsEligible(item) || this.assignments.ContainsKey(item.Resource))
                    continue;

                int load = Load(item);
                var best = botList
                    .Where(bot => bot.Available && bot.Pool == item.Resource.Pool
                        && used[bot.Id] + load <= bot.Capacity)
                    .OrderBy(bot => (double)(used[bot.Id] + load) / bot.Capacity)
                    .ThenBy(bot => bot.Id, StringComparer.Ordinal)
                    .FirstOrDefault();
                if (best == null)
                    continue;

                long generation = checked(++this.nextGeneration);
                this.assignments.Add(item.Resource, new CoverageAssignment(
                    item.Resource, best.Id, generation, CoverageState.Joining, false, load, null));
                used[best.Id] += load;
            }
        }

        this.lastReconcile = now;
        return this.Snapshot();
    }

    public void ConfirmJoined(ResourceKey resource, string botId, long generation)
    {
        var assignment = this.RequireAssignment(resource, botId, generation);
        if (assignment.Joined || assignment.State is not (CoverageState.Joining or CoverageState.Grace))
            throw new InvalidOperationException("Only a pending join may be confirmed.");
        this.assignments[resource] = assignment with
        {
            Joined = true,
            State = assignment.State == CoverageState.Grace ? CoverageState.Grace : CoverageState.Active
        };
    }

    public void MarkUnjoined(ResourceKey resource, string botId, long generation)
    {
        var assignment = this.RequireAssignment(resource, botId, generation);
        if (!assignment.Joined || assignment.State is not (CoverageState.Active or CoverageState.Grace))
            throw new InvalidOperationException("Only a joined assignment can lose its join.");
        this.assignments[resource] = assignment with
        {
            Joined = false,
            State = assignment.State == CoverageState.Grace ? CoverageState.Grace : CoverageState.Joining
        };
    }

    public void ConfirmReleased(ResourceKey resource, string botId, long generation)
    {
        var assignment = this.RequireAssignment(resource, botId, generation);
        if (assignment.State != CoverageState.Releasing)
            throw new InvalidOperationException("Only a pending release may be confirmed.");
        this.assignments.Remove(resource);
    }

    /// <summary>Forgets a lost bot's assignments so the next reconcile can reassign them.</summary>
    public IReadOnlyList<CoverageAssignment> RemoveBot(string botId)
    {
        var removed = this.assignments.Values.Where(item => item.BotId == botId).ToArray();
        foreach (var assignment in removed)
            this.assignments.Remove(assignment.Resource);
        return removed;
    }

    public IReadOnlyList<CoverageAssignment> Snapshot() => this.assignments.Values
        .OrderBy(item => item.Resource.Pool)
        .ThenBy(item => item.Resource.Id)
        .ToArray();

    private CoverageAssignment RequireAssignment(ResourceKey resource, string botId, long generation)
    {
        if (!this.assignments.TryGetValue(resource, out var assignment)
            || !string.Equals(assignment.BotId, botId, StringComparison.Ordinal)
            || assignment.Generation != generation)
            throw new InvalidOperationException("Assignment identity or generation does not match.");
        return assignment;
    }

    internal static bool IsEligible(ResourcePresence item) =>
        item.HumanMembers >= (item.Resource.Pool == CoveragePool.Organization ? 1 : 2);

    private static int Load(ResourcePresence item) =>
        item.Resource.Pool == CoveragePool.Organization ? item.HumanMembers : 1;
}
