using System.Globalization;

namespace AORebirth.ChatbotControl;

internal sealed record PoolConfig(
    CoveragePool Pool, string Account, string Password, IReadOnlyList<string> Bots, int Minimum, int CoverageMax);

internal sealed record SupervisorConfig(
    string BeBotPath,
    string Php,
    string Dimension,
    string Owner,
    TimeSpan IdleDelay,
    TimeSpan StartTimeout,
    int ScaleUpPercent,
    IReadOnlyList<PoolConfig> Pools)
{
    /// <summary>A null configuration with a true result means bots are started by hand.</summary>
    public static bool TryRead(out SupervisorConfig? config)
    {
        config = null;
        string? path = Settings.Get("BEBOT_PATH");
        if (string.IsNullOrWhiteSpace(path))
            return true;

        try
        {
            path = Path.GetFullPath(path);
            if (!File.Exists(Path.Combine(path, "SQLitExpress.php")) || !File.Exists(Path.Combine(path, "Main.php")))
                throw new InvalidDataException("BEBOT_PATH must contain SQLitExpress.php and Main.php.");

            var pools = new[] { ReadPool(CoveragePool.Organization, "ORG"), ReadPool(CoveragePool.Raid, "RAID") };
            var names = pools.SelectMany(pool => pool.Bots).ToArray();
            if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
                throw new InvalidDataException("A bot name is listed twice in the pools.");

            config = new SupervisorConfig(
                path,
                Settings.Get("PHP_BIN") ?? "php",
                Alphanumeric("BOT_DIMENSION"),
                Alphanumeric("BOT_OWNER"),
                TimeSpan.FromSeconds(Number("POOL_IDLE_SECONDS", 300, 10, 86400)),
                TimeSpan.FromSeconds(Number("POOL_START_TIMEOUT_SECONDS", 120, 30, 3600)),
                Number("POOL_SCALE_UP_PERCENT", 80, 1, 100),
                pools);
            return true;
        }
        catch (Exception exception) when (exception is InvalidDataException or ArgumentException or NotSupportedException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return false;
        }
    }

    private static PoolConfig ReadPool(CoveragePool pool, string prefix)
    {
        string[] bots = (Settings.Get($"POOL_{prefix}_BOTS") ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (bots.Any(name => name.Length > 32 || !name.All(char.IsAsciiLetterOrDigit)))
            throw new InvalidDataException($"POOL_{prefix}_BOTS must be comma-separated character names.");
        // Same casing as BeBot uses for its file names.
        bots = bots.Select(name => char.ToUpperInvariant(name[0]) + name[1..].ToLowerInvariant()).ToArray();
        if (bots.Length == 0)
            return new PoolConfig(pool, string.Empty, string.Empty, bots, 0, 1);

        string password = Settings.Get($"POOL_{prefix}_PASSWORD") ?? string.Empty;
        // SQLitExpress writes the password into a PHP string, which these characters would corrupt.
        if (password.Length == 0 || password.IndexOfAny(['$', '\\', '\'', '"']) >= 0)
            throw new InvalidDataException($"POOL_{prefix}_PASSWORD is required and cannot contain $ \\ ' or \".");

        return new PoolConfig(
            pool,
            Alphanumeric($"POOL_{prefix}_ACCOUNT"),
            password,
            bots,
            Number($"POOL_{prefix}_MIN", 1, 0, bots.Length),
            Number($"POOL_{prefix}_COVERAGE_MAX", pool == CoveragePool.Organization ? 50 : 5, 1, 100000));
    }

    private static string Alphanumeric(string name)
    {
        string value = Settings.Get(name) ?? string.Empty;
        if (value.Length == 0 || !value.All(char.IsAsciiLetterOrDigit))
            throw new InvalidDataException($"{name} is required and must contain only letters and digits.");
        return value;
    }

    private static int Number(string name, int fallback, int minimum, int maximum)
    {
        string? text = Settings.Get(name);
        if (string.IsNullOrWhiteSpace(text))
            return fallback;
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            && value >= minimum && value <= maximum)
            return value;
        throw new InvalidDataException($"{name} must be an integer from {minimum} to {maximum}.");
    }
}
