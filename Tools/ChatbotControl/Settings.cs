namespace AORebirth.ChatbotControl;

/// <summary>Environment variables first, then the gitignored .env file (see env.dist).</summary>
internal static class Settings
{
    private static readonly Dictionary<string, string> FileValues = Load();

    public static string? Get(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : FileValues.GetValueOrDefault(name);

    private static Dictionary<string, string> Load()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        string? path = Environment.GetEnvironmentVariable("CHATBOT_CONTROL_ENV_FILE") is { Length: > 0 } explicitPath
            ? explicitPath
            : Find(Directory.GetCurrentDirectory()) ?? Find(AppContext.BaseDirectory);
        if (path == null)
            return values;

        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            int separator = line.IndexOf('=');
            if (line.StartsWith('#') || separator <= 0)
                continue;
            string value = line[(separator + 1)..].Trim();
            if (value.Length >= 2 && value[0] is '"' or '\'' && value[^1] == value[0])
                value = value[1..^1];
            if (value.Length != 0)
                values[line[..separator].Trim()] = value;
        }
        Console.WriteLine($"Settings loaded from {path}.");
        return values;
    }

    private static string? Find(string start)
    {
        for (DirectoryInfo? directory = new(start); directory != null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, ".env");
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }
}
