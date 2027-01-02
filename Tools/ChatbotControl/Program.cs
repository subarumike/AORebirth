using System.Net;
using System.Text.Json;

namespace AORebirth.ChatbotControl;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || (args.Length == 1 && args[0] is "--help" or "-h"))
        {
            Console.WriteLine("ChatbotControl: read-only monitors, and local chatbot channel assignment.");
            Console.WriteLine("Usage: ChatbotControl world-status|world-watch|raid-watch [http://127.0.0.1:7601/status]");
            Console.WriteLine("       ChatbotControl org-watch|bot-control");
            return 0;
        }

        if (args.Length == 1 && args[0] == "org-watch")
            return await OrgWatch.RunAsync();

        if (args.Length == 1 && args[0] == "bot-control")
            return await BotControl.RunAsync();

        if (args.Length is < 1 or > 2 || args[0] is not ("world-status" or "world-watch" or "raid-watch"))
        {
            Console.Error.WriteLine("Unknown command. Use --help for usage.");
            return 2;
        }

        string address = args.Length == 2 ? args[1] : "http://127.0.0.1:7601/status";
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri)
            || uri.Scheme != Uri.UriSchemeHttp
            || !IPAddress.TryParse(uri.Host, out IPAddress? host)
            || !IPAddress.IsLoopback(host)
            || uri.AbsolutePath != "/status"
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            Console.Error.WriteLine("World status must be an HTTP loopback IP URL ending in /status.");
            return 2;
        }

        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false };
        using var http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(5),
            MaxResponseContentBufferSize = 4 * 1024 * 1024
        };
        bool raidWatch = args[0] == "raid-watch";
        bool watch = args[0] != "world-status";
        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; stop.Cancel(); };
        if (watch)
        {
            Console.CancelKeyPress += onCancel;
            Console.WriteLine("Read-only World monitor; refresh every 5 seconds. Press Ctrl+C to stop.");
        }

        WorldSnapshot? previous = null;
        try
        {
            while (true)
            {
                try
                {
                    WorldSnapshot snapshot = await ReadStatus(http, uri, stop.Token);
                    if (raidWatch)
                        previous = PrintRaidChanges(snapshot, previous);
                    else
                        PrintStatus(snapshot);
                }
                catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException
                    or JsonException or KeyNotFoundException or InvalidOperationException or InvalidDataException
                    or IOException or FormatException or OverflowException)
                {
                    if (stop.IsCancellationRequested)
                        return 0;
                    previous = null;
                    Console.Error.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] World status unavailable or invalid: {exception.Message}");
                    if (!watch)
                        return 1;
                }

                if (!watch)
                    return 0;
                await Task.Delay(TimeSpan.FromSeconds(5), stop.Token);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return 0;
        }
        finally
        {
            if (watch)
                Console.CancelKeyPress -= onCancel;
        }
    }

    internal sealed record TeamSnapshot(int Id, bool Raid, int Members, int Leader);
    internal sealed record WorldSnapshot(long Epoch, bool Recovering, IReadOnlyList<TeamSnapshot> Teams);

    internal static async Task<WorldSnapshot> ReadStatus(HttpClient http, Uri uri, CancellationToken cancellation)
    {
        using var response = await http.GetAsync(uri, cancellation);
        response.EnsureSuccessStatusCode();
        using var body = await response.Content.ReadAsStreamAsync(cancellation);
        using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellation);
        var world = json.RootElement.GetProperty("world");
        bool recovering = world.GetProperty("recovering").GetBoolean();
        long epoch = world.GetProperty("epoch").GetInt64();
        var teams = json.RootElement.GetProperty("teams").GetProperty("teams");
        var rows = new List<TeamSnapshot>();
        var teamIds = new HashSet<int>();
        foreach (var team in teams.EnumerateArray())
        {
            int id = team.GetProperty("id").GetInt32();
            bool raid = team.GetProperty("raid").GetBoolean();
            var members = team.GetProperty("members");
            if (id <= 0 || !teamIds.Add(id) || members.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Invalid or duplicate team identity, or invalid member list.");
            var memberIds = new HashSet<int>();
            foreach (var member in members.EnumerateArray())
            {
                int memberId = member.GetInt32();
                if (memberId <= 0 || !memberIds.Add(memberId))
                    throw new InvalidDataException("Invalid or duplicate team member identity.");
            }
            rows.Add(new TeamSnapshot(id, raid, memberIds.Count, team.GetProperty("leader").GetInt32()));
        }

        return new WorldSnapshot(epoch, recovering, rows);
    }

    private static void PrintStatus(WorldSnapshot snapshot)
    {
        Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] World epoch={snapshot.Epoch} recovering={snapshot.Recovering} teams={snapshot.Teams.Count}");
        if (snapshot.Recovering)
            Console.WriteLine("World is recovering; its team snapshot is not yet authoritative.");
        Console.WriteLine("TYPE  ID          MEMBERS");
        foreach (var row in snapshot.Teams.OrderBy(row => row.Id))
            Console.WriteLine($"{(row.Raid ? "raid" : "team"),-5} {row.Id,-11} {row.Members}");
        Console.WriteLine("Read-only snapshot: no bot assignments or channel operations were performed.");
    }

    private static WorldSnapshot? PrintRaidChanges(WorldSnapshot snapshot, WorldSnapshot? previous)
    {
        string time = DateTimeOffset.Now.ToString("HH:mm:ss");
        if (snapshot.Recovering)
        {
            Console.WriteLine($"[{time}] World recovering; raid state unknown, waiting for a new baseline.");
            return null;
        }

        var raids = snapshot.Teams.Where(team => team.Raid).ToDictionary(team => team.Id);
        if (previous == null || previous.Epoch != snapshot.Epoch)
        {
            Console.WriteLine($"[{time}] Raid baseline: World epoch={snapshot.Epoch}, raids={raids.Count}.");
            foreach (var raid in raids.Values.OrderBy(raid => raid.Id))
                Console.WriteLine($"  raid={raid.Id} members={raid.Members}");
            Console.WriteLine("Read-only observations only; no bot assignments or channel operations.");
            return snapshot;
        }

        var oldRaids = previous.Teams.Where(team => team.Raid).ToDictionary(team => team.Id);
        foreach (var raid in raids.Values.OrderBy(raid => raid.Id))
        {
            if (!oldRaids.TryGetValue(raid.Id, out var old))
                Console.WriteLine($"[{time}] Raid observed: id={raid.Id} members={raid.Members}.");
            else if (old.Members != raid.Members)
                Console.WriteLine($"[{time}] Raid member count changed: id={raid.Id} {old.Members} -> {raid.Members}.");
        }
        foreach (var raid in oldRaids.Values.Where(raid => !raids.ContainsKey(raid.Id)).OrderBy(raid => raid.Id))
            Console.WriteLine($"[{time}] Raid no longer in snapshot: id={raid.Id}.");
        return snapshot;
    }
}
