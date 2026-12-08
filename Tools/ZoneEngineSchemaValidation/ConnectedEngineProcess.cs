using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

/// <summary>Owns only an explicitly supplied binary, fixture environment, loopback listener and shutdown file.</summary>
sealed class ConnectedEngineProcess : IDisposable
{
    readonly Process process;
    readonly string shutdown;
    readonly StringBuilder output = new();
    readonly DisposableSchemaDatabase fixture;
    readonly string role;
    readonly string? artifactDirectory;
    readonly Func<string, bool>? retainOutput;
    readonly Queue<string> retainedEvidence = new();
    const int TeamInitialLogCharacters = 1_500_000;
    const int TeamRecentLogCharacters = 500_000;
    const string QuestDungeonRelease = "Quest dungeon released playfield=";
    readonly Queue<string> recentOutput = new();
    readonly Queue<string> releasedQuestDungeons = new();
    int recentOutputCharacters;
    bool outputLimitReached;
    bool disposed;
    bool exitReported;
    public int Id { get; }
    public int Port { get; }
    public string Name { get; }
    public string BinarySha256 { get; }
    public bool UsedProvenShutdownBaseline { get; private set; }
    public bool HasExited => process.HasExited;
    public int OutputMark { get { lock (output) return output.Length; } }

    public string WaitForObservedLine(Func<string, bool> matches, TimeSpan timeout, string failure)
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < timeout && !HasExited)
        {
            using var captured = new StringReader(CapturedOutput());
            while (captured.ReadLine() is { } line)
            {
                if (matches(line))
                    return line;
            }
            Thread.Sleep(1000);
        }
        throw new FixtureFailure(failure);
    }

    public bool HasPlayfieldAssignment(int playfield)
    {
        string marker = "Assigned playfield " + playfield.ToString(System.Globalization.CultureInfo.InvariantCulture) + " to ";
        lock (output)
            return output.ToString().Contains(marker, StringComparison.Ordinal);
    }

    public bool HasQuestDungeonRelease(int playfield, string quest)
    {
        string marker = FormattableString.Invariant($"{QuestDungeonRelease}{playfield} quest={quest}");
        lock (output)
            return releasedQuestDungeons.Contains(marker);
    }

    public void WaitForPlayfieldAssignment(int playfield)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            if (HasPlayfieldAssignment(playfield))
                return;
            if (process.HasExited)
                throw new FixtureFailure("chest-world-exited-before-dungeon-assignment");
            Thread.Sleep(20);
        }
        throw new FixtureFailure("chest-world-dungeon-assignment-timeout");
    }

    public void WaitForOutput(string marker, int after, TimeSpan timeout)
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < timeout)
        {
            lock (output)
            {
                if (output.ToString(after, output.Length - after).Contains(marker, StringComparison.Ordinal)
                    || recentOutput.Any(line => line.Contains(marker, StringComparison.Ordinal)))
                    return;
            }
            if (process.HasExited)
                throw new FixtureFailure("connected-engine-exited-before-" + marker);
            Thread.Sleep(250);
        }
        throw new FixtureFailure("connected-engine-output-timeout-" + marker);
    }

    public void WaitForChestPopulation(string quest, int expected)
    {
        string pattern = "Mission chests loaded quest=" + System.Text.RegularExpressions.Regex.Escape(quest) + @" count=(\d+)(?:\s|$)";
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            string text;
            lock (output) text = output.ToString();
            var match = System.Text.RegularExpressions.Regex.Match(text, pattern);
            if (match.Success)
            {
                if (int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) != expected)
                    throw new FixtureFailure("chest-instantiated-log-count-disagrees-with-durable-seal");
                return;
            }
            if (process.HasExited)
                throw new FixtureFailure("chest-engine-exited-before-population-log");
            Thread.Sleep(20);
        }
        throw new FixtureFailure("chest-instantiated-count-log-timeout");
    }

    public string ChestPlanMetrics(string quest, int expectedGenerated)
    {
        string text;
        lock (output) text = output.ToString();
        var match = System.Text.RegularExpressions.Regex.Match(text,
            "Mission chest population planned quest=" + System.Text.RegularExpressions.Regex.Escape(quest)
            + @" [^\r\n]* totalCells=(\d+) placementSeed=(-?\d+) eligibleRooms=(\d+) requested=(\d+) generated=(\d+) candidates=(\d+)");
        if (!match.Success)
            throw new FixtureFailure("chest-initial-population-plan-metrics-missing");
        if (int.Parse(match.Groups[5].Value, System.Globalization.CultureInfo.InvariantCulture) != expectedGenerated)
            throw new FixtureFailure("chest-generated-plan-count-disagrees-with-durable-seal");
        return "TOTAL_CELLS=" + match.Groups[1].Value + " PLACEMENT_SEED=" + match.Groups[2].Value
            + " ELIGIBLE_ROOMS=" + match.Groups[3].Value + " REQUESTED=" + match.Groups[4].Value
            + " GENERATED=" + match.Groups[5].Value + " CANDIDATES=" + match.Groups[6].Value;
    }

    public void WaitForChestRetirement(int containerInstance)
    {
        string marker = "Despawned lootable Chest id=" + containerInstance + " playfield=";
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            lock (output)
            {
                if (output.ToString().Contains(marker, StringComparison.Ordinal))
                    return;
            }
            if (process.HasExited)
                throw new FixtureFailure("chest-engine-exited-before-empty-retirement");
            Thread.Sleep(20);
        }
        throw new FixtureFailure("chest-empty-retirement-log-timeout");
    }

    public FixturePosition WaitForSnapshot(int after)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            string text;
            lock (output) text = output.ToString(after, output.Length - after);
            var match = System.Text.RegularExpressions.Regex.Match(text,
                @"Character snapshot character=9901 playfield=4582 pos=\(([^,]+),([^,]+),([^\)]+)\)");
            if (match.Success)
                return new FixturePosition(Parse(1), Parse(2), Parse(3));
            Thread.Sleep(20);
            float Parse(int group) => float.Parse(match.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);
        }
        throw new FixtureFailure("position-runtime-snapshot-log-timeout");
    }
    public ConnectedEngineProcess(string assembly, bool login, DisposableSchemaDatabase fixture, string? gameDataRoot = null,
        bool world = false, bool chat = false, int? zonePort = null, string? instanceName = null, string? artifactDirectory = null,
        int? worldHandoffSeconds = null, Func<string, bool>? retainOutput = null,
        WorldKillXpSqlFence? worldKillXpFence = null, string? gameDataOverride = null)
    {
        this.fixture = fixture;
        this.retainOutput = retainOutput;
        this.artifactDirectory = artifactDirectory;
        role = world ? "world" : login ? "login" : chat ? "chat" : "zone";
        Name = instanceName ?? role;
        Port = world ? fixture.WorldPort : login ? fixture.LoginPort : chat ? fixture.ChatPort : (zonePort ?? fixture.ZonePort);
        assembly = Path.GetFullPath(assembly);
        BinarySha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(assembly)));
        shutdown = Path.Combine(fixture.DirectoryPath, "connected-stop-" + Guid.NewGuid().ToString("N"));
        bool managed = Path.GetExtension(assembly).Equals(".dll", StringComparison.OrdinalIgnoreCase);
        string workingDirectory = artifactDirectory == null ? Path.GetDirectoryName(assembly)!
            : Path.Combine(fixture.DirectoryPath, Name);
        Directory.CreateDirectory(workingDirectory);
        var start = new ProcessStartInfo(managed ? "dotnet" : assembly) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, WorkingDirectory = workingDirectory };
        FixtureEnvironment.ClearInheritedRuntimeSettings(start);
        if (world && worldHandoffSeconds is int seconds)
            start.Environment["AO_REBIRTH_LOGIN_HANDOFF_TIMEOUT_SECONDS"] = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (Port == 0)
            throw new FixtureFailure("connected-engine-requires-fixture-owned-endpoint-" + Name);
        if (role == "zone" && zonePort.HasValue)
        {
            start.Environment["AO_REBIRTH_ZONE_PORT"] = Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            start.Environment["AO_REBIRTH_ZONE_INSTANCE"] = Name;
            start.Environment["AO_REBIRTH_ZONE_STATE_DIR"] = workingDirectory;
        }
        if (managed) start.ArgumentList.Add(assembly);
        start.ArgumentList.Add(login ? "/headless" : "--headless");
        start.ArgumentList.Add(login ? "/shutdown-file" : "--shutdown-file");
        start.ArgumentList.Add(shutdown);
        if (worldKillXpFence != null && role != "zone")
            throw new FixtureFailure("world-kill-xp-fence-requires-disposable-zone");
        start.Environment["AO_REBIRTH_MYSQL_CONNECTION"] = worldKillXpFence?.ConnectionFor(fixture) ?? fixture.ConnectionString;
        start.Environment["AO_REBIRTH_CONFIG_PATH"] = fixture.ConfigPath;
        start.Environment["AO_REBIRTH_BIND_MODE"] = "Loopback";
        start.Environment["AO_REBIRTH_EXPECTED_DATABASE"] = DisposableSchemaDatabase.DatabaseName;
        start.Environment["AO_REBIRTH_REQUIRED_SQL_TYPE"] = "MySql";
        start.Environment["AO_REBIRTH_SESSION_OWNERSHIP_DIR"] = Path.Combine(fixture.DirectoryPath, "sessions");
        if (fixture.WorldPort != 0)
        {
            start.Environment["AO_REBIRTH_WORLD_TOKEN"] = fixture.WorldToken;
        }
        if (gameDataRoot != null)
        {
            if (!Directory.Exists(gameDataRoot)) throw new FixtureFailure("connected-gamedata-root-missing");
            start.Environment["AO_REBIRTH_GAMEDATA_PATH"] = Path.GetFullPath(gameDataRoot);
        }
        if (gameDataOverride != null)
        {
            if (role != "zone" || !Directory.Exists(gameDataOverride))
                throw new FixtureFailure("connected-zone-gamedata-override-invalid");
            start.Environment["AO_REBIRTH_GAMEDATA_OVERRIDE_PATH"] = Path.GetFullPath(gameDataOverride);
        }
        process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => AppendOutput(e.Data);
        process.ErrorDataReceived += (_, e) => AppendOutput(e.Data);
        if (!process.Start())
            throw new FixtureFailure("connected-engine-process-start-failed-" + Name);
        Id = process.Id;
        try
        {
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            var elapsed = Stopwatch.StartNew();
            while (elapsed.Elapsed < TimeSpan.FromSeconds(60))
            {
                if (process.HasExited) throw new FixtureFailure("connected-engine-exited-before-ready-" + Name);
                bool marker;
                lock (output) marker = world
                    ? output.ToString().Contains("WORLDENGINE_READY") && output.ToString().Contains("Recovery window closed; World is authoritative")
                    : login ? output.ToString().Contains("Starting LoginEngine in headless mode.")
                    : chat ? output.ToString().Contains("Starting ChatEngine in headless mode.")
                    : output.ToString().Contains("ZONEENGINE_NEW_READY");
                if (marker)
                {
                    try
                    {
                        using var socket = new TcpClient();
                        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
                        socket.ConnectAsync(IPAddress.Loopback, Port, timeout.Token).AsTask().GetAwaiter().GetResult();
                        if (artifactDirectory != null)
                            Console.WriteLine($"CONNECTED_TEAM_READY NAME={Name} PID={Id} LOOPBACK_PORT={Port} BINARY_SHA256={BinarySha256}");
                        return;
                    }
                    catch (Exception exception) when (exception is SocketException or OperationCanceledException) { }
                }
                Thread.Sleep(100);
            }
            throw new FixtureFailure("connected-engine-readiness-timeout-" + Name);
        }
        catch { Dispose(); throw; }
    }

    void AppendOutput(string? line)
    {
        if (line == null)
            return;
        lock (output)
        {
            if (retainOutput?.Invoke(line) == true)
            {
                retainedEvidence.Enqueue(line.Length <= 1024 ? line : line[..1024]);
                if (retainedEvidence.Count > 64)
                    retainedEvidence.Dequeue();
            }
            int releaseMarker = artifactDirectory != null ? line.IndexOf(QuestDungeonRelease, StringComparison.Ordinal) : -1;
            if (releaseMarker >= 0)
            {
                releasedQuestDungeons.Enqueue(line[releaseMarker..].TrimEnd());
                if (releasedQuestDungeons.Count > 32)
                    releasedQuestDungeons.Dequeue();
            }
            if (artifactDirectory == null || (!outputLimitReached
                && output.Length + line.Length + Environment.NewLine.Length <= TeamInitialLogCharacters))
            {
                output.AppendLine(line);
                return;
            }
            outputLimitReached = true;
            int limit = TeamRecentLogCharacters - Environment.NewLine.Length;
            if (line.Length > limit)
                line = line[^limit..];
            recentOutput.Enqueue(line);
            recentOutputCharacters += line.Length + Environment.NewLine.Length;
            while (recentOutputCharacters > TeamRecentLogCharacters)
                recentOutputCharacters -= recentOutput.Dequeue().Length + Environment.NewLine.Length;
        }
    }
    string CapturedOutput()
    {
        lock (output)
        {
            return outputLimitReached
                ? output.ToString() + "CONNECTED_ENGINE_LOG_LIMIT_REACHED: only the most recent lines follow"
                    + Environment.NewLine + string.Join(Environment.NewLine, recentOutput) + Environment.NewLine
                    + (retainedEvidence.Count == 0 ? "" : "CONNECTED_ENGINE_SELECTED_EVIDENCE" + Environment.NewLine
                        + string.Join(Environment.NewLine, retainedEvidence) + Environment.NewLine)
                : output.ToString();
        }
    }

    public static (string SourceSha, string ProofSha) ValidateProvenChestShutdownBaseline()
    {
        string path = Environment.GetEnvironmentVariable("AO_REBIRTH_CHEST_SHUTDOWN_BASELINE_PATH") ?? "";
        string expected = Environment.GetEnvironmentVariable("AO_REBIRTH_CHEST_SHUTDOWN_BASELINE_SHA256") ?? "";
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path)
            || !System.Text.RegularExpressions.Regex.IsMatch(expected, "^[0-9a-f]{64}$"))
            throw new FixtureFailure("chest-shutdown-baseline-proof-required");
        byte[] bytes = File.ReadAllBytes(path);
        string actual = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (actual != expected)
            throw new FixtureFailure("chest-shutdown-baseline-proof-hash-mismatch");
        using var document = JsonDocument.Parse(bytes);
        JsonElement proof = document.RootElement;
        string source = proof.GetProperty("PUBLIC_MASTER_SHA").GetString() ?? "";
        if (!System.Text.RegularExpressions.Regex.IsMatch(source, "^[0-9a-f]{40}$")
            || proof.GetProperty("FORMAT_VERSION").GetInt32() != 1
            || proof.GetProperty("CLASSIFICATION").GetString() != "PROVEN_CURRENT_PUBLIC_BASELINE_SHUTDOWN_FAILURE"
            || proof.GetProperty("RUNTIME_SOURCE_DIFFS").GetInt32() != 0
            || !proof.GetProperty("NO_FORCE").GetBoolean() || !proof.GetProperty("NO_TIMEOUT").GetBoolean())
            throw new FixtureFailure("chest-shutdown-baseline-proof-metadata-invalid");
        return (source, actual);
    }

    public void Stop(bool allowProvenChestShutdownBaseline = false)
        => Stop(allowProvenChestShutdownBaseline, expectRejectedEncounter: false);

    public void StopAfterRejectedEncounter()
        => Stop(allowProvenChestShutdownBaseline: false, expectRejectedEncounter: true);

    void Stop(bool allowProvenChestShutdownBaseline, bool expectRejectedEncounter)
    {
        if (disposed)
            return;
        bool shutdownRequested = !process.HasExited;
        if (shutdownRequested)
            File.WriteAllText(shutdown, "stop");
        if (!process.WaitForExit(30000)) throw new FixtureFailure("connected-clean-shutdown-timeout-" + Name);
        process.WaitForExit();
        if (!shutdownRequested && !exitReported)
            ReportUnexpectedExit();
        string text = CapturedOutput();
        string[] failures = System.Text.RegularExpressions.Regex.Matches(text,
                @"(?m)^ZONEENGINE_NEW_SHUTDOWN_FAILED type=([^\r\n]*)\r?$")
            .Select(match => match.Groups[1].Value).ToArray();
        Console.WriteLine("CONNECTED_ENGINE_STOP ROLE=" + role + " NAME=" + Name + " PID=" + process.Id
            + " BINARY_SHA256=" + BinarySha256 + " EXIT_CODE=" + process.ExitCode
            + " SHUTDOWN_FAILURE_TYPES=" + (failures.Length == 0 ? "NONE" : string.Join(",", failures))
            + " SHUTDOWN_REQUESTED=" + (shutdownRequested ? "YES" : "NO"));
        exitReported = true;
        if (expectRejectedEncounter)
        {
            if (!shutdownRequested || role != "zone" || process.ExitCode != 3
                || !failures.SequenceEqual(new[] { "EncounterLifecycleDrainException" }))
                throw new FixtureFailure("connected-rejected-encounter-shutdown-mismatch");
            Console.WriteLine("CONNECTED_REJECTED_ENCOUNTER_SHUTDOWN=PASS PID=" + Id);
            return;
        }
        if (process.ExitCode == 0)
            return;
        if (allowProvenChestShutdownBaseline && role == "zone" && process.ExitCode == 3
            && failures.SequenceEqual(new[] { "NotSupportedException", "ObjectDisposedException" }))
        {
            var baseline = ValidateProvenChestShutdownBaseline();
            UsedProvenShutdownBaseline = true;
            Console.WriteLine("CONNECTED_ENGINE_STOP_ACCEPTANCE=PASS_WITH_PROVEN_BASELINE_EXCEPTIONS"
                + " BASELINE_SOURCE_SHA=" + baseline.SourceSha + " BASELINE_PROOF_SHA256=" + baseline.ProofSha);
            return;
        }
        throw new FixtureFailure("connected-clean-shutdown-exit-" + process.ExitCode);
    }

    public bool ReportedWorldCorpsePublication(int durableId)
        => CapturedOutput().Contains(FormattableString.Invariant($" durable={durableId} actor="), StringComparison.Ordinal);

    public void Abort()
    {
        if (disposed || process.HasExited)
            throw new FixtureFailure("connected-abrupt-stop-requires-running-owned-process-" + Name);

        process.Kill(entireProcessTree: true);
        if (!process.WaitForExit(10000))
            throw new FixtureFailure("connected-abrupt-stop-timeout-" + Name);
        process.WaitForExit();
        Console.WriteLine($"CONNECTED_ENGINE_ABORT NAME={Name} PID={Id} EXIT_CODE={process.ExitCode}");
        exitReported = true;
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        bool forcedCleanup = !process.HasExited;
        if (forcedCleanup)
        {
            process.Kill(entireProcessTree: true);
            if (!process.WaitForExit(5000))
                throw new FixtureFailure("connected-engine-tree-cleanup-timeout-" + Name);
        }
        process.WaitForExit();
        if (forcedCleanup && artifactDirectory != null)
            Console.WriteLine(FormattableString.Invariant(
                $"CONNECTED_TEAM_FORCE_CLEANUP NAME={Name} PID={Id} EXIT_CODE={process.ExitCode} EXIT_CODE_HEX=0x{process.ExitCode:X8}"));
        if (!forcedCleanup && !exitReported)
            ReportUnexpectedExit();
        string text = CapturedOutput();
        // Persist local diagnostics without ephemeral credentials.
        string secret = new MySqlConnector.MySqlConnectionStringBuilder(fixture.ConnectionString).Password;
        text = text.Replace(fixture.ConnectionString, "<fixture-connection>").Replace(secret, "<fixture-secret>");
        if (!string.IsNullOrEmpty(fixture.WorldToken))
        {
            text = text.Replace(fixture.WorldToken, "<fixture-world-secret>");
        }
        string logDirectory = artifactDirectory ?? Path.Combine(ConnectedAcceptanceSmoke.RepositoryRoot(), "build-verify");
        Directory.CreateDirectory(logDirectory);
        string logName = artifactDirectory == null ? "connected-engine-" : Name + "-";
        File.WriteAllText(Path.Combine(logDirectory, logName + process.Id + ".log"), text);
        process.Dispose();
        if (File.Exists(shutdown)) File.Delete(shutdown);
    }

    private void ReportUnexpectedExit()
    {
        int exitCode = process.ExitCode;
        string evidence = FormattableString.Invariant(
            $"CONNECTED_ENGINE_UNEXPECTED_EXIT ROLE={role} NAME={Name} PID={Id} BINARY_SHA256={BinarySha256} EXIT_CODE={exitCode} EXIT_CODE_HEX=0x{exitCode:X8}");
        Console.WriteLine(evidence);
        AppendOutput(evidence);
        exitReported = true;
    }
}
