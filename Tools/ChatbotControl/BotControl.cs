using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MySqlConnector;

namespace AORebirth.ChatbotControl;

/// <summary>
/// Local-only controller: bots post their joined channels to /sync and receive the channels they should cover.
/// </summary>
internal sealed class BotControl
{
    private static readonly TimeSpan BotTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan RaidInterval = TimeSpan.FromSeconds(5);
    // Leaves bots time to register before a resource is reported as uncovered.
    private static readonly TimeSpan UncoveredDelay = TimeSpan.FromSeconds(15);
    private readonly Dictionary<ResourceKey, (DateTimeOffset Since, bool Warned)> uncovered = new();
    private readonly Dictionary<ResourceKey, (long Generation, DateTimeOffset Since, bool Warned)> pendingJoins = new();

    private readonly object gate = new();
    // Bots being removed by the supervisor receive no work.
    private readonly HashSet<string> retired = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<CoveragePool> startingPools = new();
    private IReadOnlyList<ResourcePresence> unassigned = [];
    private readonly Dictionary<string, (BotAvailability Bot, DateTimeOffset Seen)> bots = new(StringComparer.Ordinal);
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly DateTimeOffset started = DateTimeOffset.UtcNow;
    private readonly CoveragePlanner planner;
    private readonly byte[] authorization;

    // Null means the source is unknown, which keeps current assignments.
    private IReadOnlyDictionary<uint, int>? organizations;
    private IReadOnlyDictionary<uint, int>? raids;
    private IReadOnlyDictionary<uint, int> raidLeaders = new Dictionary<uint, int>();

    private BotControl(CoveragePlanner planner, string token)
    {
        this.planner = planner;
        this.authorization = Encoding.UTF8.GetBytes("Bearer " + token);
    }

    private sealed record SyncRequest(string? Bot, string? Pool, int Capacity, uint[]? Joined);

    private DateTimeOffset Now => this.started + this.clock.Elapsed;

    public static async Task<int> RunAsync()
    {
        OrgSource? source = OrgWatch.Configure();
        if (source == null)
            return 2;

        string? token = Settings.Get("CHATBOT_CONTROL_TOKEN");
        if (token == null || token.Length < 16)
        {
            Console.Error.WriteLine("Set CHATBOT_CONTROL_TOKEN to a shared secret of at least 16 characters.");
            return 2;
        }

        if (!TryReadNumber("CHATBOT_CONTROL_PORT", 7610, 1, 65535, out int port)
            || !TryReadNumber("CHATBOT_CONTROL_GRACE_SECONDS", 60, 0, 86400, out int grace)
            || !SupervisorConfig.TryRead(out SupervisorConfig? pools))
            return 2;

        var control = new BotControl(new CoveragePlanner(TimeSpan.FromSeconds(grace)), token);
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        try
        {
            listener.Start();
        }
        catch (HttpListenerException exception)
        {
            Console.Error.WriteLine($"Cannot listen on localhost:{port}: {exception.Message}");
            return 1;
        }

        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += onCancel;
        // A service stop must also remove the bots.
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            stop.Cancel();
        });
        Console.WriteLine($"Bot control on http://localhost:{port}/; organizations every {source.IntervalSeconds}s, "
            + $"raids every {RaidInterval.TotalSeconds}s, release grace {grace}s. Press Ctrl+C to stop.");

        var loops = new List<Task>
        {
            control.PollOrganizations(source, stop.Token),
            control.PollRaids(stop.Token),
            control.Serve(listener, stop.Token)
        };
        if (pools != null)
        {
            loops.Add(new BotSupervisor(pools, control, $"http://localhost:{port}", token).RunAsync(stop.Token));
            Console.WriteLine($"Supervising BeBot pools in {pools.BeBotPath}.");
        }
        else
        {
            Console.WriteLine("BEBOT_PATH is not set: bots must be started by hand.");
        }
        try
        {
            Task first = await Task.WhenAny(loops);
            bool requested = stop.IsCancellationRequested;
            stop.Cancel();
            listener.Stop();
            try
            {
                await Task.WhenAll(loops);
            }
            catch (OperationCanceledException)
            {
            }
            if (!requested)
                await first;
            return requested ? 0 : 1;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }

    private static bool TryReadNumber(string name, int fallback, int minimum, int maximum, out int value)
    {
        value = fallback;
        string? text = Settings.Get(name);
        if (string.IsNullOrWhiteSpace(text))
            return true;
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
            && value >= minimum && value <= maximum)
            return true;
        Console.Error.WriteLine($"{name} must be an integer from {minimum} to {maximum}.");
        return false;
    }

    private async Task PollOrganizations(OrgSource source, CancellationToken cancellation)
    {
        while (true)
        {
            IReadOnlyDictionary<uint, int>? current = null;
            try
            {
                current = await Task.Run(() => source.Dao.CountOnlineByOrganization(source.ExcludedIds)
                    .Where(item => item.Key > 0 && item.Value > 0)
                    .ToDictionary(item => (uint)item.Key, item => checked((int)item.Value)), cancellation);
            }
            catch (MySqlException exception)
            {
                Log($"Organization state unknown: database error {exception.Number}.");
            }

            lock (this.gate)
            {
                this.organizations = current;
                this.Reconcile();
            }
            await Task.Delay(TimeSpan.FromSeconds(source.IntervalSeconds), cancellation);
        }
    }

    private async Task PollRaids(CancellationToken cancellation)
    {
        var uri = new Uri("http://127.0.0.1:7601/status");
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false };
        using var http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(5),
            MaxResponseContentBufferSize = 4 * 1024 * 1024
        };
        bool reportedUnknown = false;
        while (true)
        {
            IReadOnlyDictionary<uint, int>? current = null;
            var leaders = new Dictionary<uint, int>();
            try
            {
                Program.WorldSnapshot snapshot = await Program.ReadStatus(http, uri, cancellation);
                if (!snapshot.Recovering)
                {
                    current = snapshot.Teams.Where(team => team.Raid)
                        .ToDictionary(team => (uint)team.Id, team => team.Members);
                    leaders = snapshot.Teams.Where(team => team.Raid)
                        .ToDictionary(team => (uint)team.Id, team => team.Leader);
                }
            }
            catch (Exception exception) when (!cancellation.IsCancellationRequested
                && exception is HttpRequestException or TaskCanceledException or JsonException
                    or KeyNotFoundException or InvalidOperationException or InvalidDataException
                    or IOException or FormatException or OverflowException)
            {
            }

            if ((current == null) != reportedUnknown)
            {
                reportedUnknown = current == null;
                Log(reportedUnknown ? "Raid state unknown: World unavailable or recovering." : "Raid state available.");
            }

            lock (this.gate)
            {
                this.raids = current;
                this.raidLeaders = leaders;
                this.Reconcile();
            }
            await Task.Delay(RaidInterval, cancellation);
        }
    }

    private async Task Serve(HttpListener listener, CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception exception) when (cancellation.IsCancellationRequested
                && exception is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            try
            {
                await this.Handle(context, cancellation);
            }
            catch (Exception exception) when (exception is HttpListenerException or IOException)
            {
                Log($"Bot connection failed: {exception.Message}");
            }
        }
    }

    private async Task Handle(HttpListenerContext context, CancellationToken cancellation)
    {
        using HttpListenerResponse response = context.Response;
        HttpListenerRequest request = context.Request;
        byte[] supplied = Encoding.UTF8.GetBytes(request.Headers["Authorization"] ?? string.Empty);
        if (!request.IsLocal || !CryptographicOperations.FixedTimeEquals(supplied, this.authorization))
        {
            response.StatusCode = 401;
            return;
        }
        if (request.HttpMethod != "POST" || request.Url?.AbsolutePath != "/sync"
            || request.ContentLength64 is <= 0 or > 65536)
        {
            response.StatusCode = 400;
            return;
        }

        SyncRequest? sync;
        try
        {
            sync = await JsonSerializer.DeserializeAsync<SyncRequest>(
                request.InputStream, JsonSerializerOptions.Web, cancellation);
        }
        catch (JsonException)
        {
            response.StatusCode = 400;
            return;
        }

        if (sync?.Bot is not { Length: > 0 and <= 32 } bot || !bot.All(char.IsAsciiLetterOrDigit)
            || sync.Pool is not ("org" or "raid") || sync.Capacity is <= 0 or > 100000 || sync.Joined == null)
        {
            response.StatusCode = 400;
            return;
        }

        CoveragePool pool = sync.Pool == "org" ? CoveragePool.Organization : CoveragePool.Raid;
        uint[] channels = this.Sync(new BotAvailability(bot, pool, sync.Capacity, true), sync.Joined.ToHashSet());
        Dictionary<uint, int> leaders;
        lock (this.gate)
            leaders = pool == CoveragePool.Raid
                ? channels.Where(this.raidLeaders.ContainsKey).ToDictionary(id => id, id => this.raidLeaders[id])
                : new Dictionary<uint, int>();
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(new { channels, leaders });
        response.ContentType = "application/json";
        response.ContentLength64 = body.Length;
        await response.OutputStream.WriteAsync(body, cancellation);
    }

    private uint[] Sync(BotAvailability bot, IReadOnlySet<uint> joined)
    {
        lock (this.gate)
        {
            if (this.retired.Contains(bot.Id))
                return [];
            if (!this.bots.TryGetValue(bot.Id, out var known))
                Log($"Bot {bot.Id} registered: pool={bot.Pool} capacity={bot.Capacity}.");
            else if (known.Bot.Pool != bot.Pool)
            {
                Log($"WARNING: Bot {bot.Id} reported a different pool; retaining its existing assignments.");
                return [];
            }
            else if (!known.Bot.Available)
                Log($"Bot {bot.Id} resumed synchronization.");
            this.bots[bot.Id] = (bot, this.Now);
            this.Reconcile();

            foreach (var item in this.planner.Snapshot().Where(item => item.BotId == bot.Id))
            {
                bool present = joined.Contains(item.Resource.Id);
                if (item.State == CoverageState.Releasing && !present)
                {
                    this.planner.ConfirmReleased(item.Resource, bot.Id, item.Generation);
                    Log($"{Describe(item.Resource)} released by {bot.Id}.");
                }
                else if (!item.Joined && present && item.State is CoverageState.Joining or CoverageState.Grace)
                {
                    this.planner.ConfirmJoined(item.Resource, bot.Id, item.Generation);
                    Log($"{Describe(item.Resource)} joined by {bot.Id}.");
                }
                else if (item.Joined && !present && item.State is CoverageState.Active or CoverageState.Grace)
                {
                    this.planner.MarkUnjoined(item.Resource, bot.Id, item.Generation);
                    Log($"WARNING: {Describe(item.Resource)} is no longer reported joined by {bot.Id}.");
                }
            }

            this.Reconcile();
            return this.planner.Snapshot()
                .Where(item => item.BotId == bot.Id && item.State != CoverageState.Releasing)
                .Select(item => item.Resource.Id)
                .ToArray();
        }
    }

    internal PoolView Observe()
    {
        lock (this.gate)
        {
            var assignments = this.planner.Snapshot().ToLookup(item => item.BotId);
            var views = this.bots.Values
                .Select(value => new BotView(value.Bot.Id, value.Bot.Pool, value.Bot.Capacity,
                    assignments[value.Bot.Id].Sum(item => item.ReservedLoad), assignments[value.Bot.Id].Count(),
                    value.Bot.Available && !this.retired.Contains(value.Bot.Id) && this.Now - value.Seen <= BotTimeout))
                .ToArray();
            return new PoolView(views, this.unassigned);
        }
    }

    /// <summary>Retires an idle bot without releasing its identity before process exit.</summary>
    internal bool TryRetire(string name)
    {
        lock (this.gate)
        {
            if (this.planner.Snapshot().Any(item => string.Equals(item.BotId, name, StringComparison.OrdinalIgnoreCase)))
                return false;
            this.retired.Add(name);
            return true;
        }
    }

    internal bool TryStopStale(string name)
    {
        lock (this.gate)
        {
            var known = this.bots.Values.FirstOrDefault(value =>
                string.Equals(value.Bot.Id, name, StringComparison.OrdinalIgnoreCase));
            if (known.Bot == null || this.Now - known.Seen <= BotTimeout)
                return false;
            this.retired.Add(name);
            return true;
        }
    }

    internal void BeginStop(string name)
    {
        lock (this.gate)
            this.retired.Add(name);
    }

    /// <summary>Drops assignments only after the supervised process has exited.</summary>
    internal void Forget(string name)
    {
        lock (this.gate)
        {
            this.retired.Remove(name);
            this.Drop(name);
        }
    }

    // Callers hold the gate.
    private void Drop(string name)
    {
        foreach (string id in this.bots.Keys.Where(id => string.Equals(id, name, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            this.bots.Remove(id);
            this.planner.RemoveBot(id);
        }
    }

    internal void SetStarting(CoveragePool pool, bool starting)
    {
        lock (this.gate)
        {
            if (starting)
                this.startingPools.Add(pool);
            else
                this.startingPools.Remove(pool);
        }
    }

    // Callers hold the gate.
    private void Reconcile()
    {
        DateTimeOffset now = this.Now;
        foreach (string id in this.bots.Where(item => item.Value.Bot.Available && now - item.Value.Seen > BotTimeout)
                     .Select(item => item.Key).ToArray())
        {
            var known = this.bots[id];
            this.bots[id] = (known.Bot with { Available = false }, known.Seen);
            Log($"WARNING: Bot {id} has not synced for {BotTimeout.TotalSeconds}s; assignments retained pending confirmed exit or recovery.");
        }

        var before = this.planner.Snapshot().ToDictionary(item => item.Resource);
        var presence = new List<ResourcePresence>();
        this.AddPresence(presence, CoveragePool.Organization, this.organizations);
        this.AddPresence(presence, CoveragePool.Raid, this.raids);
        foreach (var item in this.planner.Reconcile(this.bots.Values.Select(value =>
                     value.Bot with { Available = value.Bot.Available && !this.retired.Contains(value.Bot.Id) }), presence, true, now))
        {
            if (!before.TryGetValue(item.Resource, out var old))
                Log($"{Describe(item.Resource)} assigned to {item.BotId} (load {item.ReservedLoad}).");
            else if (old.State != item.State)
                Log($"{Describe(item.Resource)} on {item.BotId}: {old.State} -> {item.State}.");
        }
        this.WarnUncovered(presence, now);
        this.WarnPendingJoins(now);
    }

    private void WarnPendingJoins(DateTimeOffset now)
    {
        var pending = this.planner.Snapshot().Where(item => !item.Joined && item.State == CoverageState.Joining).ToArray();
        var keys = pending.Select(item => item.Resource).ToHashSet();
        foreach (var key in this.pendingJoins.Keys.Where(key => !keys.Contains(key)).ToArray())
            this.pendingJoins.Remove(key);
        foreach (var item in pending)
        {
            if (!this.pendingJoins.TryGetValue(item.Resource, out var state) || state.Generation != item.Generation)
                this.pendingJoins[item.Resource] = state = (item.Generation, now, false);
            if (!state.Warned && now - state.Since >= UncoveredDelay)
            {
                Log($"WARNING: {Describe(item.Resource)} assigned to {item.BotId} but join remains unconfirmed.");
                this.pendingJoins[item.Resource] = (state.Generation, state.Since, true);
            }
        }
    }

    private void WarnUncovered(List<ResourcePresence> presence, DateTimeOffset now)
    {
        var covered = this.planner.Snapshot().Select(item => item.Resource).ToHashSet();
        this.unassigned = presence
            .Where(item => !covered.Contains(item.Resource) && CoveragePlanner.IsEligible(item))
            .ToArray();
        foreach (var item in presence)
        {
            if (covered.Contains(item.Resource) || !CoveragePlanner.IsEligible(item)
                || this.startingPools.Contains(item.Resource.Pool))
            {
                this.uncovered.Remove(item.Resource);
                continue;
            }
            if (!this.uncovered.TryGetValue(item.Resource, out var state))
                this.uncovered[item.Resource] = state = (now, false);
            if (state.Warned || now - state.Since < UncoveredDelay)
                continue;

            string pool = item.Resource.Pool == CoveragePool.Organization ? "Org" : "Raid";
            string members = item.Resource.Pool == CoveragePool.Organization ? $" ({item.HumanMembers} online)" : string.Empty;
            Log($"WARNING: {Describe(item.Resource)}{members} not covered by {pool} pool; "
                + "raise max coverage value, or increase pooled chatbots number.");
            this.uncovered[item.Resource] = (state.Since, true);
        }
    }

    private void AddPresence(List<ResourcePresence> presence, CoveragePool pool, IReadOnlyDictionary<uint, int>? counts)
    {
        // Omitted resources are unknown to the planner; a known source must report vanished ones as empty.
        if (counts == null)
            return;
        presence.AddRange(counts.Select(item => new ResourcePresence(new ResourceKey(pool, item.Key), item.Value)));
        presence.AddRange(this.planner.Snapshot()
            .Where(item => item.Resource.Pool == pool && !counts.ContainsKey(item.Resource.Id))
            .Select(item => new ResourcePresence(item.Resource, 0)));
    }

    private static string Describe(ResourceKey resource) =>
        $"{(resource.Pool == CoveragePool.Organization ? "Org" : "Raid")} {resource.Id}";

    private static void Log(string message) =>
        Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] {message}");
}
