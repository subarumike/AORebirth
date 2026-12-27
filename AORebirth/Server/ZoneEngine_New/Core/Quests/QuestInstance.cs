namespace ZoneEngine_New.Core.Quests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class QuestInstance
{
    public string Master { get; init; } = "";
    public string Return { get; init; } = "";
    public string Exit { get; init; } = "";
    public required string Season { get; init; }
    public required string Category { get; init; }
    public string Cooldown { get; init; } = "";
    public float[] Lobby { get; init; } = [];
    public QuestActivity[] Rooms { get; init; } = [];
    public QuestFinale Final { get; init; } = null!;
    public string Success { get; init; } = "";
    public QuestSequence? Sequence { get; init; }

    // Disjoint ranges of the existing solo objective counter. Zero is undecided.
    // Each room has a separate terminal value past the last playable range.
    // Earning replaces progress with that value, preserving the floor across a crash.
    [JsonIgnore] public int Required => Sequence?.Terminal ?? 1 + Rooms.Sum(r => r.Goal + 1);
    internal int Start(QuestActivity room) => 1 + Rooms.TakeWhile(r => r != room).Sum(r => r.Goal + 1);
    internal QuestActivity? Selected(int progress)
        => Rooms.FirstOrDefault(r => progress >= Start(r) && progress <= Start(r) + r.Goal);
    internal int Terminal(QuestActivity room) => Required + Array.IndexOf(Rooms, room);

    internal static bool Point(float[] coordinates) => coordinates is { Length: 3 } && coordinates.All(float.IsFinite);
    internal void Validate(QuestTemplate root, IReadOnlyDictionary<string, QuestTemplate> templates)
    {
        if (Sequence != null)
        {
            if (root.Action != QuestTemplate.EntranceAction || root.Scope != "Solo"
                || (Cooldown.Length == 0 ? root.NextStep != null : root.NextStep != Cooldown
                    || !templates.TryGetValue(Cooldown, out var wait) || wait.Action != "Wait" || !wait.IsNoDelete
                    || wait.ExpiresAfterSeconds is not > 0 || wait.Reward != null || wait.Instance != null
                    || wait.NextStep != null || wait.Scope != root.Scope)
                || root.Objective.Npc != null && !QuestTemplate.IsCode(root.Objective.Npc)
                || root.AlternateEntranceCode != null || root.ExpiresAfterHours is not > 0 || Rooms.Length != 0
                || Final != null || string.IsNullOrWhiteSpace(Season) || string.IsNullOrWhiteSpace(Category)
                || new[] { Master, Return, Exit, Success }.Any(s => s.Length != 0) || Lobby.Length != 0)
                throw new InvalidDataException($"Invalid sequential instance for {root.Hash}");
            Sequence.Validate(root.Hash);
            return;
        }
        if (root.Action != QuestTemplate.EntranceAction || root.Scope != "Solo" || root.NextStep == null || Final == null
            || !templates.TryGetValue(root.NextStep, out var follow) || follow.Instance != null
            || follow.Objective.Playfield != root.Objective.Playfield || follow.AlternateEntranceCode != root.Hash
            || follow.Action != root.Action || root.AlternateEntranceCode != follow.Hash
            || follow.ExpiresAfterSeconds is not > 0 || root.ExpiresAfterHours is not > 0
            || root.Reward?.Hash != root.Hash || follow.Reward != null && follow.Reward.Hash != follow.Hash
            || !templates.TryGetValue(Cooldown, out var timer) || timer.ExpiresAfterSeconds is not > 0
            || !timer.IsNoDelete || timer.Reward != null || !Point(Lobby)
            || new[] { Master, Return, Exit, Season, Category, Success, Final.Key, Final.Contact, Final.Boss,
                Final.Enemy, Final.Victory }.Any(string.IsNullOrWhiteSpace)
            || Rooms.Length == 0 || Rooms.Any(r => !r.Valid())
            || Rooms.Any(r => r.Timer.Length > 0 && (!templates.TryGetValue(r.Timer, out var clock)
                || clock.Action != "Wait" || clock.ExpiresAfterSeconds is not > 0 || !clock.IsNoDelete
                || clock.NextStep != null || clock.Reward != null))
            || Final.Summons.Length != Final.Thresholds.Length
            || Final.Summons.Any(s => s.Count <= 0 || s.Count > 16 || string.IsNullOrWhiteSpace(s.Actor)
                || s.Positions != null && (s.Positions.Length != s.Count || !s.Positions.All(Point))
                || s.SelfNano < 0 || s.AttackNano < 0)
            || Rooms.Select(r => r.Key).Append(Final.Key).Distinct().Count() != Rooms.Length + 1
            || !Point(Final.Landing) || !Point(Final.Spawn) || !Point(Final.Position)
            || Final.Interval <= 0 || Final.Renew <= 0 || Final.Device <= 0 || Final.Reaction <= 0 || Final.Thresholds.Length == 0
            || Final.Thresholds.Any(n => n is <= 0 or >= 100)
            || !Final.Thresholds.Distinct().OrderDescending().SequenceEqual(Final.Thresholds)
            || Final.Presents.Length == 0 || Final.Presents.Any(p => p.Id <= 0 || !Point(p.Position)))
            throw new InvalidDataException($"Invalid quest instance for {root.Hash}");
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class QuestActivity
{
    public required string Key { get; init; }
    public required string Kind { get; init; }
    public required string Contact { get; init; }
    public string Timer { get; init; } = "";
    public QuestRewardItem? Bonus { get; init; }
    public string[] Alternatives { get; init; } = [];
    public int TargetLevel { get; init; }
    public bool Placed { get; init; }
    public required float[] Position { get; init; }
    public required float[] Landing { get; init; }
    public required float[][] Path { get; init; }
    public required int Goal { get; init; }
    public string Target { get; init; } = "";
    public string Decoy { get; init; } = "";
    public string Enemy { get; init; } = "";
    public string Captive { get; init; } = "";
    public int Item { get; init; }
    public int Nano { get; init; }
    public int Trap { get; init; }
    public int[] Waves { get; init; } = [];
    public int[] Ambush { get; init; } = [];
    public float[] Patrol { get; init; } = [];
    public int Limit { get; init; }
    public bool Run { get; init; }
    public double Radius { get; init; }
    public double Chance { get; init; }
    public double Interval { get; init; }
    public string Failure { get; init; } = "";
    public string Warning { get; init; } = "";

    internal bool Valid() => !string.IsNullOrWhiteSpace(Key) && !string.IsNullOrWhiteSpace(Contact)
        && QuestInstance.Point(Position) && QuestInstance.Point(Landing) && Goal > 0
        && (Bonus == null || Bonus is { Id: > 0, Quality: > 0, Count: null, HighId: null })
        && Path.Length >= 2 && Path.All(QuestInstance.Point) && (Kind == "Rescue" || Failure.Length > 0)
        && (Kind switch
        {
            "Aim" => Target.Length > 0 && Decoy.Length > 0 && Target != Decoy && Nano > 0
                && TargetLevel > 0 && Interval > 0 && Chance is > 0 and < 1
                && Alternatives.All(a => !string.IsNullOrWhiteSpace(a) && a != Target),
            "Deliver" => Target.Length > 0 && Decoy.Length > 0 && Item > 0 && Chance is >= 0 and < 1,
            "Intercept" => Target.Length > 0 && Waves.Length == Goal
                && Waves.All(w => w > 0) && Interval > 0 && Limit > 0,
            "Rescue" => Target.Length > 0 && Captive.Length > 0 && Enemy.Length > 0 && Goal == Path.Length
                && Trap > 0 && Nano > 0 && Radius > 0,
            "Escort" => Goal == 1 && Enemy.Length > 0 && QuestInstance.Point(Patrol)
                && Ambush.Length > 0 && Ambush.All(n => n >= 0 && n < Path.Length),
            _ => false
        });
}

public sealed record QuestFinale(string Key, string Contact, float[] Position, float[] Landing,
    string Boss, float[] Spawn, string Enemy, int Interval, int[] Thresholds, int Renew, int Device, int Reaction,
    QuestPresent[] Presents, string Victory, QuestSummon[] Summons);
public sealed record QuestSummon(string Actor, int Count, int SelfNano = 0, int AttackNano = 0, float[][]? Positions = null);
public sealed record QuestPresent(int Id, float[] Position);
