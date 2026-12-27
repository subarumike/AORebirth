namespace ZoneEngine_New.Core.Quests;

using System;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;

// The objective's persisted Int32 holds one bit per spawn. Slot numbers are stable across
// edits and independent of spawn order. A separate terminal value is reserved for the DAO.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class QuestSequence
{
    public required QuestStage[] Stages { get; init; }
    public double LevelMultiplier { get; init; } = 1;

    internal int ActorLevel(int ownerLevel)
        => (int)Math.Clamp(Math.Round(ownerLevel * LevelMultiplier, MidpointRounding.AwayFromZero), 1, 300);
    [JsonIgnore] public int Terminal => 1 << Stages.Sum(s => s.Actors.Length);

    public bool AllBossesDefeated(int progress) => Stages.All(stage => stage.Cleared(progress));
    internal void Validate(string hash)
    {
        var actors = Stages.SelectMany(s => s.Actors).ToArray();
        if (!double.IsFinite(LevelMultiplier) || LevelMultiplier <= 0 || Stages.Length == 0 || actors.Length is < 1 or > 30
            || !actors.Select(a => a.Slot).Order().SequenceEqual(Enumerable.Range(0, actors.Length))
            || actors.Any(a => !QuestTemplate.IsCode(a.Hash) || !QuestTemplate.IsCode(a.Source)
                || !QuestInstance.Point(a.Position) || !a.ValidLevelBands() || a.Facing is < 0 or > 360
                || a.GroundY is float y && !float.IsFinite(y))
            || Stages[^1].BossSlot < 0
            || Stages.Select(s => s.Portal).Distinct().Count() != Stages.Length || Stages.Any(s => !s.Valid()))
            throw new InvalidDataException($"Invalid sequential encounter for {hash}.");
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class QuestStage
{
    public required QuestActor[] Actors { get; init; }
    public required int BossSlot { get; init; }
    public required int Portal { get; init; }
    public string PortalSource { get; init; } = "";
    public float[] PortalPosition { get; init; } = [];
    [JsonIgnore] public string GateSource => PortalSource.Length > 0 ? PortalSource : Boss.Source;
    [JsonIgnore] public float[] GatePosition => PortalPosition.Length > 0 ? PortalPosition : Boss.Position;
    public required QuestFormation[] Formations { get; init; }
    public int WarpStun { get; init; }
    public double WarpInterval { get; init; }
    public float WarpRange { get; init; }
    [JsonIgnore] public QuestActor Boss => Actors.Single(a => a.Slot == BossSlot);

    public bool Cleared(int progress) => BossSlot < 0 || (progress & (1 << BossSlot)) != 0;
    internal bool Valid() => Portal > 0
        && (BossSlot == -1
            ? QuestTemplate.IsCode(PortalSource) && QuestInstance.Point(PortalPosition)
                && Formations.Length == 0 && WarpStun == 0 && Actors.All(a => !a.AfterBoss)
            : Actors.Any(a => a.Slot == BossSlot && !a.AfterBoss)
                && (PortalSource.Length == 0 || QuestTemplate.IsCode(PortalSource))
                && (PortalPosition.Length == 0 || QuestInstance.Point(PortalPosition)))
        && Formations.All(f => f.Valid())
        && (WarpStun == 0 && WarpInterval == 0 && WarpRange == 0 || WarpStun > 0 && WarpInterval > 0 && WarpRange > 0);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class QuestActor
{
    public required int Slot { get; init; }
    public required string Source { get; init; }
    public required string Hash { get; init; }
    public required float[] Position { get; init; }
    public int? Facing { get; init; }
    public float? GroundY { get; init; }
    public bool AfterBoss { get; init; }
    public int[][] LevelBands { get; init; } = [];

    // Inclusive owner-level lower bound and resulting level. Empty retains the sequence curve.
    internal bool ValidLevelBands()
    {
        int previous = 0;
        foreach (int[] pair in LevelBands)
        {
            if (pair is not [>= 1 and <= 300, >= 1 and <= 300] || pair[0] <= previous
                || previous == 0 && pair[0] != 1)
                return false;
            previous = pair[0];
        }
        return true;
    }

    internal int LevelFor(int ownerLevel, int defaultLevel)
    {
        for (int i = LevelBands.Length - 1; i >= 0; i--)
            if (ownerLevel >= LevelBands[i][0])
                return LevelBands[i][1];
        return defaultLevel;
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class QuestFormation
{
    public required string Marker { get; init; }
    public int Damage { get; init; }
    public int MarkerLevel { get; init; }
    public bool Emitter { get; init; }
    public double Delay { get; init; }
    public QuestOrigin? Origin { get; init; }
    public QuestContact? Contact { get; init; }
    public int Debuff { get; init; }
    public required double Radius { get; init; }
    public required double Interval { get; init; }
    public required double Warning { get; init; }
    public required int Pulses { get; init; }
    public double PulseInterval { get; init; }
    public required float[][][] Patterns { get; init; }

    internal bool Valid() => QuestTemplate.IsCode(Marker) && MarkerLevel is >= 0 and <= 300
        && Delay >= 0 && Debuff >= 0 && (Origin == null || Origin.Valid())
        && (Contact == null ? Damage > 0 : !Emitter && Damage == 0 && Debuff == 0 && Pulses == 1
            && Contact.Item > 0 && Contact.Duration > 0 && Contact.Lifetime >= Warning + Contact.Duration)
        && Radius > 0 && Interval > 0 && Warning > 0 && Pulses > 0 && PulseInterval >= 0
        && (Pulses == 1 || PulseInterval > 0) && Patterns.Length > 0
        && Patterns.All(p => p.Length > 0 && p.All(QuestInstance.Point));
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record QuestOrigin(string Marker, int Level, double Duration, float[][] Positions)
{
    internal bool Valid() => QuestTemplate.IsCode(Marker) && Level is >= 1 and <= 300 && Duration > 0
        && Positions is { Length: > 0 } && Positions.All(QuestInstance.Point);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record QuestContact(int Item, double Duration, double Lifetime);
