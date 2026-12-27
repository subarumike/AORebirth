namespace ZoneEngine_New.Core.Configuration;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class SeasonalEvent
{
    public string Mode { get; init; } = "off";
    public string? StartUtc { get; init; }
    public string? EndUtc { get; init; }
    public IReadOnlyDictionary<string, bool> Categories { get; init; } = new Dictionary<string, bool>();

    private int _start;
    private int _end;

    internal void Validate(string path, string master)
    {
        if (Mode is not ("off" or "manual" or "automatic") || Categories == null
            || Categories.ContainsKey(master) || Categories.Keys.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException($"{path}: invalid mode or categories for {master}.");

        if (Mode != "automatic" && StartUtc == null && EndUtc == null)
            return;
        if (!Boundary(StartUtc, out _start) || !Boundary(EndUtc, out _end) || _start == _end)
            throw new InvalidDataException($"{path}: {master} needs distinct UTC boundaries in MM-dd HH:mm format.");
    }

    // Use a non-leap year so each boundary exists every year.
    private static bool Boundary(string? text, out int key)
    {
        bool valid = DateTime.TryParseExact("2001-" + text, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out DateTime value);
        key = Minute(value);
        return valid;
    }

    private static int Minute(DateTime value)
        => ((value.Month * 100 + value.Day) * 24 + value.Hour) * 60 + value.Minute;

    internal bool IsActive(string? category, DateTime utc)
    {
        if (category != null && (!Categories.TryGetValue(category, out bool enabled) || !enabled))
            return false;
        if (Mode != "automatic")
            return Mode == "manual";

        int now = Minute(utc);
        return _start < _end ? now >= _start && now < _end : _start > _end && (now >= _start || now < _end);
    }
}
