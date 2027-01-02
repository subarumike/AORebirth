using System.Diagnostics;
using System.Globalization;
using AORebirth.Database.Domain.Characters;
using MySqlConnector;

namespace AORebirth.ChatbotControl;

internal sealed record OrgSource(MySqlCharacterDao Dao, IReadOnlyCollection<int> ExcludedIds, int IntervalSeconds);

internal static class OrgWatch
{
    public static OrgSource? Configure()
    {
        string? connectionString = Settings.Get("CHATBOT_CONTROL_DB");
        string? excludedText = Settings.Get("CHATBOT_CONTROL_BOT_IDS");
        string? intervalText = Settings.Get("CHATBOT_CONTROL_ORG_INTERVAL_SECONDS");
        string[] poolBots = $"{Settings.Get("POOL_ORG_BOTS")},{Settings.Get("POOL_RAID_BOTS")}"
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (string.IsNullOrWhiteSpace(connectionString) || (string.IsNullOrWhiteSpace(excludedText) && poolBots.Length == 0))
        {
            Console.Error.WriteLine("Set CHATBOT_CONTROL_DB and the pool bots or CHATBOT_CONTROL_BOT_IDS; see env.dist.");
            return null;
        }

        MySqlConnectionStringBuilder connection;
        try
        {
            connection = new MySqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException)
        {
            Console.Error.WriteLine("CHATBOT_CONTROL_DB is not a valid MySQL connection string.");
            return null;
        }

        if (string.IsNullOrWhiteSpace(connection.Database))
        {
            Console.Error.WriteLine("CHATBOT_CONTROL_DB must specify a MySQL database.");
            return null;
        }

        int interval = 60;
        if (!string.IsNullOrWhiteSpace(intervalText)
            && (!int.TryParse(intervalText, NumberStyles.None, CultureInfo.InvariantCulture, out interval)
                || interval < 1 || interval > 86400))
        {
            Console.Error.WriteLine("CHATBOT_CONTROL_ORG_INTERVAL_SECONDS must be an integer from 1 to 86400.");
            return null;
        }

        var excluded = new HashSet<int>();
        if (!string.IsNullOrWhiteSpace(excludedText)
            && !string.Equals(excludedText.Trim(), "none", StringComparison.OrdinalIgnoreCase))
        {
            foreach (string value in excludedText.Split(','))
            {
                if (!int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id <= 0)
                {
                    Console.Error.WriteLine("CHATBOT_CONTROL_BOT_IDS must be 'none' or comma-separated positive character IDs.");
                    return null;
                }
                excluded.Add(id);
            }
        }

        connection.ConnectionTimeout = 5;
        connection.DefaultCommandTimeout = 5;
        var dao = new MySqlCharacterDao(() => new MySqlConnection(connection.ConnectionString));
        try
        {
            foreach (string name in poolBots)
            {
                var character = dao.LoadByName(name);
                if (character == null)
                {
                    Console.Error.WriteLine($"Pool bot {name} has no character in the database.");
                    return null;
                }
                excluded.Add(character.CharacterId);
            }
        }
        catch (MySqlException exception)
        {
            Console.Error.WriteLine($"Cannot look up the pool bot characters: database error {exception.Number}.");
            return null;
        }
        return new OrgSource(dao, excluded, interval);
    }

    public static async Task<int> RunAsync()
    {
        OrgSource? source = Configure();
        if (source == null)
            return 2;

        var (dao, excluded, interval) = source;
        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += onCancel;
        Console.WriteLine($"Read-only organization monitor; reconciliation every {interval}s. Press Ctrl+C to stop.");
        Console.WriteLine("Counts exclude configured bot IDs only; no event notifications or bot operations are active.");
        IReadOnlyDictionary<int, long>? previous = null;
        try
        {
            while (true)
            {
                try
                {
                    var timer = Stopwatch.StartNew();
                    IReadOnlyDictionary<int, long> current = dao.CountOnlineByOrganization(excluded);
                    timer.Stop();
                    string time = DateTimeOffset.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                    if (previous == null)
                    {
                        Console.WriteLine($"[{time}] Organization baseline: {current.Count} active, query={timer.ElapsedMilliseconds}ms.");
                        foreach (var item in current.OrderBy(item => item.Key))
                            Console.WriteLine($"  org={item.Key} online={item.Value}");
                    }
                    else
                    {
                        foreach (int id in previous.Keys.Union(current.Keys).OrderBy(id => id))
                        {
                            long before = previous.TryGetValue(id, out long oldCount) ? oldCount : 0;
                            long after = current.TryGetValue(id, out long count) ? count : 0;
                            if (before != after)
                                Console.WriteLine($"[{time}] Org {id}: online {before} -> {after} (query={timer.ElapsedMilliseconds}ms).");
                        }
                    }
                    previous = current;
                }
                catch (MySqlException exception)
                {
                    previous = null;
                    Console.Error.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Organization state unknown: database error {exception.Number}.");
                }
                await Task.Delay(TimeSpan.FromSeconds(interval), stop.Token);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }
}
