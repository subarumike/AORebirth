using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace AORebirth.ChatbotControl;

internal sealed record BotView(string Id, CoveragePool Pool, int Capacity, int Load, int Assignments);

internal sealed record PoolView(IReadOnlyList<BotView> Bots, IReadOnlyList<ResourcePresence> Uncovered);

/// <summary>
/// Provisions, launches, restarts and removes the disposable BeBot processes of both pools.
/// Only the bots listed in the configuration are ever started, stopped or deleted.
/// </summary>
internal sealed class BotSupervisor
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(2);
    // Bots that are already running register before anything is launched, which avoids duplicates.
    private static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ProvisionTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan StableDelay = TimeSpan.FromMinutes(5);
    private const long MaximumLogBytes = 5 * 1024 * 1024;

    private sealed class ManagedBot(string name, PoolConfig pool)
    {
        public string Name { get; } = name;
        public PoolConfig Pool { get; } = pool;
        public Process? Process { get; set; }
        public StreamWriter? Output { get; set; }
        public DateTimeOffset StartedAt { get; set; }
        public DateTimeOffset LastRegisteredAt { get; set; }
        public DateTimeOffset RetryAt { get; set; }
        public DateTimeOffset? IdleSince { get; set; }
        public int Failures { get; set; }
        public bool Ready { get; set; }
        public bool Held { get; set; }
        public volatile bool ShutdownRequested;
    }

    private readonly SupervisorConfig config;
    private readonly BotControl control;
    private readonly string coverageUrl;
    private readonly string token;
    private readonly List<ManagedBot> bots;

    public BotSupervisor(SupervisorConfig config, BotControl control, string coverageUrl, string token)
    {
        this.config = config;
        this.control = control;
        this.coverageUrl = coverageUrl;
        this.token = token;
        this.bots = config.Pools.SelectMany(pool => pool.Bots.Select(name => new ManagedBot(name, pool))).ToList();
    }

    public async Task RunAsync(CancellationToken cancellation)
    {
        try
        {
            await Task.Delay(InitialDelay, cancellation);
            while (true)
            {
                await this.Check();
                foreach (PoolConfig pool in this.config.Pools)
                    await this.Scale(pool, cancellation);
                await Task.Delay(Tick, cancellation);
            }
        }
        finally
        {
            foreach (ManagedBot bot in this.bots.Where(bot => bot.Process != null).ToArray())
                await this.Stop(bot, "controller stopping");
        }
    }

    private async Task Check()
    {
        var registered = this.control.Observe().Bots.Select(bot => bot.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        foreach (ManagedBot bot in this.bots.Where(bot => bot.Process != null).ToArray())
        {
            if (bot.Process!.HasExited)
            {
                await this.Stop(bot, $"process exited with code {bot.Process.ExitCode}");
                if (bot.ShutdownRequested)
                {
                    bot.Held = true;
                    Log($"Bot {bot.Name} was shut down on request; not restarted until the controller restarts.");
                }
                else
                {
                    Delay(bot);
                }
                continue;
            }

            if (registered.Contains(bot.Name))
            {
                bot.LastRegisteredAt = now;
                if (!bot.Ready)
                {
                    bot.Ready = true;
                    Log($"Bot {bot.Name} is ready.");
                }
                else if (now - bot.StartedAt >= StableDelay)
                {
                    bot.Failures = 0;
                }
            }
            else if (now - bot.LastRegisteredAt >= this.config.StartTimeout)
            {
                await this.Stop(bot, $"no sync for {this.config.StartTimeout.TotalSeconds}s");
                Delay(bot);
            }
        }
    }

    private async Task Scale(PoolConfig pool, CancellationToken cancellation)
    {
        PoolView view = this.control.Observe();
        BotView[] registered = view.Bots.Where(bot => bot.Pool == pool.Pool).ToArray();
        ManagedBot[] managed = this.bots.Where(bot => bot.Pool == pool).ToArray();
        int running = managed.Count(bot => bot.Process != null);
        int external = registered.Count(view => !managed.Any(bot => bot.Process != null && Same(bot.Name, view.Id)));
        bool starting = managed.Any(bot => bot.Process != null && !bot.Ready);

        long load = registered.Sum(bot => (long)bot.Load);
        long capacity = registered.Sum(bot => (long)bot.Capacity);
        // A resource larger than one bot cannot be covered by starting more of them.
        bool uncovered = view.Uncovered.Any(item => item.Resource.Pool == pool.Pool
            && (pool.Pool == CoveragePool.Raid || item.HumanMembers <= pool.CoverageMax));
        bool saturated = uncovered || (capacity > 0 && load * 100 >= capacity * this.config.ScaleUpPercent);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        ManagedBot? candidate = null;
        if (!starting && (running + external < pool.Minimum || saturated))
        {
            candidate = managed.FirstOrDefault(bot => bot.Process == null && !bot.Held && bot.RetryAt <= now
                && !registered.Any(view => Same(view.Id, bot.Name)));
        }
        this.control.SetStarting(pool.Pool, starting || candidate != null);
        if (candidate != null)
        {
            await this.Start(candidate, cancellation);
            return;
        }

        foreach (ManagedBot bot in managed.Where(bot => bot.Process != null && bot.Ready))
        {
            BotView? state = registered.FirstOrDefault(view => Same(view.Id, bot.Name));
            if (state == null || state.Assignments != 0)
                bot.IdleSince = null;
            else
                bot.IdleSince ??= now;
        }

        if (starting || uncovered || running + external <= pool.Minimum)
            return;
        ManagedBot? idle = managed.LastOrDefault(bot => bot.Process != null && bot.Ready
            && bot.IdleSince is { } since && now - since >= this.config.IdleDelay);
        if (idle == null)
            return;
        // Keep the bot if removing it would immediately saturate the pool again.
        long remaining = capacity - pool.CoverageMax;
        if (load > 0 && load * 100 >= remaining * this.config.ScaleUpPercent)
            return;
        if (this.control.TryRetire(idle.Name))
            await this.Stop(idle, $"idle for {this.config.IdleDelay.TotalSeconds}s");
    }

    private async Task Start(ManagedBot bot, CancellationToken cancellation)
    {
        try
        {
            this.DeleteFiles(bot.Name);
            bot.Output = this.OpenLog(bot.Name);
            if (!await this.Provision(bot, cancellation))
            {
                await this.Stop(bot, "provisioning failed; see its log");
                Delay(bot);
                return;
            }

            bot.ShutdownRequested = false;
            bot.Ready = false;
            bot.IdleSince = null;
            bot.StartedAt = bot.LastRegisteredAt = DateTimeOffset.UtcNow;
            bot.Process = this.Launch(bot, this.CreateStartInfo("Main.php", bot.Name));
            Log($"Bot {bot.Name} launched (process {bot.Process.Id}).");
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or UnauthorizedAccessException
            or InvalidOperationException)
        {
            await this.Stop(bot, $"cannot start: {exception.Message}");
            Delay(bot);
        }
    }

    private async Task<bool> Provision(ManagedBot bot, CancellationToken cancellation)
    {
        PoolConfig pool = bot.Pool;
        ProcessStartInfo start = this.CreateStartInfo("SQLitExpress.php",
            pool.Account, pool.Password, bot.Name, this.config.Dimension, this.config.Owner,
            pool.Pool == CoveragePool.Organization ? "true" : "false", "-1");
        start.Environment["BEBOT_PROVISION_ONLY"] = "1";
        start.Environment["BEBOT_COVERAGE_URL"] = this.coverageUrl;
        start.Environment["BEBOT_COVERAGE_TOKEN"] = this.token;
        start.Environment["BEBOT_COVERAGE_MAX"] = pool.CoverageMax.ToString(CultureInfo.InvariantCulture);

        using Process process = this.Launch(bot, start);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(ProvisionTimeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            return process.ExitCode == 0;
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(ExitTimeout);
            cancellation.ThrowIfCancellationRequested();
            return false;
        }
        finally
        {
            if (cancellation.IsCancellationRequested)
            {
                bot.Output?.Dispose();
                bot.Output = null;
                this.DeleteFiles(bot.Name);
            }
        }
    }

    private ProcessStartInfo CreateStartInfo(string script, params string[] arguments)
    {
        var start = new ProcessStartInfo(this.config.Php)
        {
            WorkingDirectory = this.config.BeBotPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in new[] { "-c", "./", script }.Concat(arguments))
            start.ArgumentList.Add(argument);
        // Bots must not inherit the controller's secrets.
        foreach (string key in start.Environment.Keys
                     .Where(key => key.StartsWith("CHATBOT_CONTROL_", StringComparison.OrdinalIgnoreCase)
                         || key.StartsWith("POOL_", StringComparison.OrdinalIgnoreCase))
                     .ToArray())
            start.Environment.Remove(key);
        return start;
    }

    private Process Launch(ManagedBot bot, ProcessStartInfo start)
    {
        StreamWriter output = bot.Output!;
        var process = new Process { StartInfo = start };
        DataReceivedEventHandler write = (_, e) =>
        {
            if (e.Data == null)
                return;
            if (e.Data.Contains("The bot has been shutdown", StringComparison.Ordinal))
                bot.ShutdownRequested = true;
            lock (output)
            {
                // The writer is closed once the bot is stopped; late lines are dropped.
                if (output.BaseStream == null || !output.BaseStream.CanWrite)
                    return;
                if (output.BaseStream.Length > MaximumLogBytes)
                    output.BaseStream.SetLength(0);
                output.WriteLine(e.Data);
            }
        };
        process.OutputDataReceived += write;
        process.ErrorDataReceived += write;
        process.Start();
        ChildProcessJob.Add(process);
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private async Task Stop(ManagedBot bot, string reason)
    {
        Process? process = bot.Process;
        if (process != null)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
                using var timeout = new CancellationTokenSource(ExitTimeout);
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (Exception exception) when (exception is Win32Exception or InvalidOperationException
                or OperationCanceledException or AggregateException)
            {
                Log($"Bot {bot.Name}: stopping the process failed: {exception.Message}");
            }
            process.Dispose();
            bot.Process = null;
        }

        if (bot.Output is { } output)
        {
            lock (output)
                output.Dispose();
            bot.Output = null;
        }
        bot.Ready = false;
        this.control.Forget(bot.Name);
        this.DeleteFiles(bot.Name);
        Log($"Bot {bot.Name} stopped and its files removed ({reason}).");
    }

    private void DeleteFiles(string name)
    {
        string conf = Path.Combine(this.config.BeBotPath, "Conf", name);
        string database = Path.Combine(this.config.BeBotPath, "Custom", "Core",
            $"{name.ToLowerInvariant()}-{this.config.Dimension}.sqlite");
        foreach (string path in new[]
                 {
                     conf + ".Bot.conf", conf + ".Mysql.conf", conf + ".Modules.ini",
                     database, database + "-journal", database + "-wal", database + "-shm"
                 })
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log($"Cannot delete {path}: {exception.Message}");
            }
        }
    }

    private StreamWriter OpenLog(string name)
    {
        string directory = Path.Combine(this.config.BeBotPath, "log", "pool");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, name.ToLowerInvariant() + ".log");
        // Keep the previous run for diagnosis.
        if (File.Exists(path))
            File.Move(path, path + ".old", overwrite: true);
        var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        return new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
    }

    private static void Delay(ManagedBot bot)
    {
        bot.Failures++;
        double seconds = Math.Min(300, 5 * Math.Pow(2, Math.Min(bot.Failures - 1, 6)));
        bot.RetryAt = DateTimeOffset.UtcNow.AddSeconds(seconds);
        Log($"Bot {bot.Name} may be retried in {seconds}s (failure {bot.Failures}).");
    }

    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static void Log(string message) =>
        Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] {message}");
}
