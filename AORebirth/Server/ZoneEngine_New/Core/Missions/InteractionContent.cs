namespace ZoneEngine_New.Core.Missions;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using AORebirth.Enums;
using ZoneEngine.Core.Arete;
using ZoneEngine.Core.Arete.Quests;
using ZoneEngine.Core.Missions;
using ZoneEngine_New.Core.Missions.Content;
using ZoneEngine_New.Core.Quests;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

/// <summary>Generic runtime action bindings for the existing validated Content manifest/pack system.</summary>
public sealed class InteractionContent
{
    public int Version { get; set; } = 1;
    public string[] Manifests { get; set; } = [];
    public MissionDefinition[] MissionDefinitions { get; set; } = [];
    public Dictionary<string, InteractionAction> Actions { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, JournalDefinition> Journals { get; set; } = new(StringComparer.Ordinal);
    public TimedTurnInDefinition[] TimedTurnIns { get; set; } = [];
    public QuestPropDefinition[] Props { get; set; } = [];
    public Dictionary<int, QuestPropEncounter> PropEncounters { get; set; } = new();
    public const string OverlayFile = "QuestInteractions.json";
    public static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true, IncludeFields = true };

    public static InteractionContent Load(string contentRoot)
    {
        string path = Path.Combine(contentRoot, "Runtime", "interactions.json");
        var content = JsonSerializer.Deserialize<InteractionContent>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Empty interaction content.");
        content.Validate();
        return content;
    }

    static bool MatchesInsuranceQuest(ZoneEngine_New.Core.Inventory.ItemTemplate template, string hash)
    {
        if (!ZoneEngine_New.Core.Quests.QuestTemplate.IsCode(hash)
            || !template.SpellList.TryGetValue(AORebirth.Enums.EventType.OnUse, out var uses))
            return false;
        int packed = ZoneEngine_New.Core.GameData.PerkActionCatalog.PackHash(hash);
        return uses.Count(use => use.Is(AORebirth.Enums.FunctionType.SolveQuest)
            && use.TryReadString(0, out string target) && target == hash
            && use.Requirements.Count == 1
            && use.Requirements[0].Operator == (int)AORebirth.Enums.Operator.HasActiveQuest
            && use.Requirements[0].Value == packed) == 1;
    }

    internal void AddGameDataActions(ReadOnlySpan<byte> json, ZoneEngine_New.Core.Inventory.IItemTemplateCatalog items)
    {
        var overlay = JsonSerializer.Deserialize<InteractionContent>(json, JsonOptions)
            ?? throw new InvalidDataException("Empty quest interactions.");
        if (overlay.Version != Version || overlay.Manifests.Length != 0
            || overlay.TimedTurnIns.Length != 0 || overlay.Props.Any(prop => !(prop.WorldItem || prop.InsuranceSave) || prop.ItemTarget))
            throw new InvalidDataException("Quest interactions may add supported prop uses but cannot replace quest packs, timed rules or existing props.");
        foreach (var prop in overlay.Props)
        {
            var template = items.Require(prop.TemplateId);
            if (prop.InsuranceSave && (!string.IsNullOrEmpty(prop.Action) || prop.WorldItem
                || !template.SpellList.TryGetValue(AORebirth.Enums.EventType.OnUse, out var uses)
                || !uses.Any(use => use.Is(AORebirth.Enums.FunctionType.SaveChar))))
                throw new InvalidDataException("An insurance binding requires a native SaveChar use.");
            if (prop.InsuranceQuest is { } hash && (!prop.InsuranceSave || !MatchesInsuranceQuest(template, hash)))
                throw new InvalidDataException("An insurance objective must match the native quest and active-quest requirement.");
        }
        foreach (var (instance, encounter) in overlay.PropEncounters)
        {
            var prop = Props.SingleOrDefault(prop => prop.Instance == instance);
            if (prop == null || prop.ItemTarget || prop.WorldItem || prop.InsuranceSave
                || !Actions.TryGetValue(prop.Action, out var action)
                || !action.AnyMissions.Concat(action.RequireMissions).Any(condition =>
                    condition.Quest == encounter.ActiveMission && condition.States.SequenceEqual(["Active"]))
                || !action.Complete.Any(completion => completion.Quest == encounter.ActiveMission)
                || !ZoneEngine_New.Core.Quests.QuestTemplate.IsCode(encounter.NativeQuest))
                throw new InvalidDataException("A prop encounter requires an existing active quest objective.");

            var template = items.Require(prop.TemplateId);
            int packed = ZoneEngine_New.Core.GameData.PerkActionCatalog.PackHash(encounter.NativeQuest);
            if (!template.SpellList.TryGetValue(EventType.OnUse, out var uses)
                || !template.Actions.Any(use => use.ActionType == (int)ActionType.ToUse
                    && use.Requirements.Count == 2
                    && use.Requirements.Count(requirement => requirement.Operator == (int)Operator.OnUser) == 1
                    && use.Requirements.Count(requirement => requirement.Operator == (int)Operator.HasActiveQuest
                        && requirement.Value == packed) == 1)
                || !uses.Any(use => use.Is(FunctionType.SolveQuest)
                    && use.TryReadString(0, out string hash) && hash == encounter.NativeQuest))
                throw new InvalidDataException("A prop encounter must match the native use and quest transition.");
            var matching = uses.Where(use => use.Is(FunctionType.SpawnMonster2) && use.Requirements.Count == 0)
                .Take(2).ToArray();
            if (matching is not [var spawn] || spawn.TickCount != 1
                || !PropEncounters.TryAdd(instance, encounter with { Spawn = spawn }))
                throw new InvalidDataException("A prop encounter requires one single native spawn for its quest.");
        }
        Props = [..Props, ..overlay.Props];
        MissionDefinitions = [..MissionDefinitions, ..overlay.MissionDefinitions];
        foreach (var (key, action) in overlay.Actions)
        {
            foreach (int item in action.ItemIds.Concat(action.AnyCarried).Concat(action.RejectCarried)
                .Concat(action.RequiredNanos)
                .Concat(action.Grants.SelectMany(grant => new[] { grant.ItemId, grant.HighId ?? grant.ItemId }))
                .Concat(action.Grants.Where(grant => grant.SkipIfNanoKnown.HasValue).Select(grant => grant.SkipIfNanoKnown!.Value))
                .Concat(action.EquippedItems))
                items.Require(item);
            if (action.NativeQuestRequirements.Any()
                && (!action.DirectItemUse || action.NativeQuestRequirements.Values.Any(quest =>
                    !action.RequireMissions.Any(condition => condition.Quest == quest && condition.States.SequenceEqual(["Active"])))))
                throw new InvalidDataException("Native quest requirements must name an active mission guard on a direct item use: " + key);
            if (!Actions.TryAdd(key, action))
                throw new InvalidDataException("Quest interaction replaces an existing action: " + key);
        }
        foreach (var (key, journal) in overlay.Journals)
        {
            if (journal.Preview != null)
                items.Require(journal.Preview.ItemId);
            if (!Journals.TryAdd(key, journal))
                throw new InvalidDataException("Quest interaction replaces an existing journal: " + key);
        }
        foreach (var (key, condition) in overlay.RequireObjectiveToAdvance)
        {
            if (!Actions.TryGetValue(key, out var existing) || !existing.Complete.Any(x => x.Quest == condition)
                || !RequireObjectiveToAdvance.TryAdd(key, condition))
                throw new InvalidDataException("Quest progression guard must name an action and one of its objectives: " + key);
        }
        foreach (var (key, requirements) in overlay.AdditionalMissionRequirements)
        {
            if (!Actions.TryGetValue(key, out var existing) || requirements.Length == 0)
                throw new InvalidDataException("Quest requirements need an existing action: " + key);
            existing.RequireMissions = [..existing.RequireMissions, ..requirements];
        }
        Validate();
    }

    public Dictionary<string, string> RequireObjectiveToAdvance { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, MissionCondition[]> AdditionalMissionRequirements { get; set; } = new(StringComparer.Ordinal);

    public void Validate()
    {
        if (Version != 1) throw new InvalidDataException("Unsupported interaction content version.");
        AuthoredMissionProgression.Validate(MissionDefinitions);
        var quests = MissionDefinitions.Select(x => x.QuestId).ToHashSet(StringComparer.Ordinal);
        if (quests.Count != MissionDefinitions.Length) throw new InvalidDataException("Duplicate mission definition.");
        if (Actions.Values.Where(x => x.DirectItemUse).SelectMany(x => x.ItemIds).GroupBy(x => x).Any(x => x.Count() > 1))
            throw new InvalidDataException("Ambiguous item-use action binding.");
        foreach (var pair in Actions)
        {
            var a = pair.Value;
            if (string.IsNullOrWhiteSpace(pair.Key) || a.ItemIds.Any(x => x <= 0)
                || a.Grants.Any(x => x.ItemId <= 0 || x.HighId is <= 0 || x.Quality <= 0 || x.SkipIfNanoKnown is <= 0)
                || a.Playfields.Any(x => x <= 0) || a.RequiredNanos.Any(x => x <= 0)
                || a.CreditTrade && (a.DirectItemUse || a.Consume || a.ItemIds.Length != 0 || a.StatReward == null)
                || a.TradeRequiresAllItems && (a.ItemIds.Length < 2 || a.ItemIds.Distinct().Count() != a.ItemIds.Length || !a.Consume || a.DirectItemUse)
                || a.AssemblyResult is { } result && (result <= 0 || a.DirectItemUse || a.Consume || a.ItemIds.Length != 0
                    || a.Complete.Length == 0 || a.RequireMissions.Length == 0 || !a.AnyCarried.Contains(result))
                || a.EquippedItems.Length != 0 && (a.EquippedItems.Any(id => id <= 0)
                    || a.DirectItemUse || a.Consume || a.ItemIds.Length != 0
                    || a.Complete.Length == 0 || a.RequireMissions.Length == 0))
                throw new InvalidDataException("Invalid action content: " + pair.Key);
            foreach (var q in a.Accept.Concat(a.Complete.Select(x => x.Quest)).Concat(a.RequireMissions.Select(x => x.Quest)))
                if (!quests.Contains(q)) throw new InvalidDataException("Unknown mission in action " + pair.Key + ": " + q);
            foreach (var c in a.RequireMissions.Concat(a.RejectMissions).Concat(a.AnyMissions))
                if (!quests.Contains(c.Quest) || c.States.Length == 0 || c.States.Any(s => !Enum.TryParse<AORebirth.Interfaces.Persistence.Missions.MissionLifecycleState>(s, out _)))
                    throw new InvalidDataException("Invalid mission condition: " + pair.Key);
            foreach (var completion in a.Complete)
                if (!MissionDefinitions.Single(x => x.QuestId == completion.Quest).Objectives.Any(x => x.ObjectiveId == completion.Objective))
                    throw new InvalidDataException("Unknown mission objective: " + completion.Objective);
            foreach (string journal in a.DeleteJournals.Concat(a.SendJournals))
                if (!Journals.ContainsKey(journal)) throw new InvalidDataException("Unknown journal: " + journal);
            if (a.StatReward is { } reward && (!quests.Contains(reward.Quest) || string.IsNullOrWhiteSpace(reward.Key) || reward.Xp < 0 || reward.Cash < 0
                || reward.MissionBit is int bit && !Quests.MissionBits.IsValid(bit)))
                throw new InvalidDataException("Invalid stat reward identity or amount: " + pair.Key);
            foreach (var follow in a.OptionalActions) if (!Actions.ContainsKey(follow)) throw new InvalidDataException("Unknown optional action: " + follow);
            if (a.OptionalActions.Length != 0 && a.OptionalActions.Any(x => Actions[x].OptionalActions.Length != 0))
                throw new InvalidDataException("Nested optional action graphs are unsupported.");
        }
        var timedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var timed in TimedTurnIns)
            if (string.IsNullOrWhiteSpace(timed.Key) || timed.Key != timed.Key.Trim() || !timedKeys.Add(timed.Key)
                || timed.TurnInPlayfields.Length == 0 || timed.TurnInPlayfields.Any(id => id <= 0)
                || timed.TurnInPlayfields.Distinct().Count() != timed.TurnInPlayfields.Length
                || timed.Items.Length == 0 || timed.Items.Any(x => x.ItemId <= 0 || x.MinLevel < 1 || x.MaxLevel < x.MinLevel)
                || timed.CooldownSeconds <= 0 || !quests.Contains(timed.Quest) || !quests.Contains(timed.CooldownQuest))
                throw new InvalidDataException("Invalid timed item turn-in definition.");
        foreach (var pair in Journals)
        {
            var journal = pair.Value;
            if (!quests.Contains(pair.Key) || journal.DurationSeconds < 0)
                throw new InvalidDataException("Invalid journal definition: " + pair.Key);

            // A QAS identifies the journal resource, not an offer, completion or reward rule.
            // Publish only an already active owner's display, never a captured mission identity.
            if (pair.Key.StartsWith("QAS:", StringComparison.Ordinal))
            {
                if (journal.Display is not { QasInstance: > 0, UntimedJournal: { } layout } view
                    || pair.Key != "QAS:" + view.QasInstance.ToString(CultureInfo.InvariantCulture)
                    || !QuestTemplate.IsCode(layout.LinkHash) || journal.DurationSeconds != 0
                    || view.ExpiresAfterSeconds > 0 || view.ExpiresAfterHours > 0
                    || journal.Preview is not { ItemId: > 0, Quality: > 0 } icon || !QuestTemplate.IsCode(icon.Hash)
                    || MissionDefinitions.Single(x => x.QuestId == pair.Key).IsResolved
                    || MissionDefinitions.Any(d => d.PrerequisiteQuestIds.Contains(pair.Key, StringComparer.OrdinalIgnoreCase))
                    || TimedTurnIns.Any(t => t.Quest == pair.Key || t.CooldownQuest == pair.Key)
                    || Actions.Values.Any(a => a.Accept.Contains(pair.Key) || a.SendJournals.Contains(pair.Key)
                        || a.DeleteJournals.Contains(pair.Key) || a.Complete.Any(step => step.Quest == pair.Key)
                        || a.StatReward?.Quest == pair.Key
                        || a.RequireMissions.Concat(a.RejectMissions).Concat(a.AnyMissions).Any(c => c.Quest == pair.Key)))
                    throw new InvalidDataException("Invalid restore-only QAS journal: " + pair.Key);
            }
            else if (journal.DurationSeconds == 0 || journal.Preview != null || journal.Display?.UntimedJournal != null
                || !pair.Key.StartsWith("Mission:", StringComparison.Ordinal) || pair.Key.Length != 16
                || !int.TryParse(pair.Key.AsSpan(8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
                throw new InvalidDataException("Invalid journal identity: " + pair.Key);

            if (journal.Display is { } display)
            {
                if (string.IsNullOrWhiteSpace(display.Name) || string.IsNullOrWhiteSpace(display.Description)
                    || journal.Packet.HasValue || journal.DeletePackets is not [JournalDeletePacket.QuestDelete]
                    || journal.SynchronizeClock || journal.ClientClockExpiryActionIndex.HasValue || display.Reward != null
                    || display.Waypoint is { } waypoint && (waypoint.Playfield <= 0 || waypoint.Position is not { Length: 3 }
                        || waypoint.Position.Any(value => !float.IsFinite(value))))
                    throw new InvalidDataException("Invalid editable journal projection: " + pair.Key);
                continue;
            }

            if (journal.Packet is not { } packet || journal.RecipientMarker <= 0
                || journal.DeletePackets is not ([JournalDeletePacket.MissionAccomplished, JournalDeletePacket.QuestDelete]
                    or [JournalDeletePacket.MissionAccomplished, JournalDeletePacket.QuestDelete, JournalDeletePacket.QuestDelete]))
                throw new InvalidDataException("Invalid journal definition or deletion sequence: " + pair.Key);

            var projection = packet.Deserialize<QuestFullUpdateMessage>(JsonOptions);
            if (projection?.Quests is not { Length: 1 }
                || projection.Quests[0]?.QuestId is not { Type: IdentityType.Mission } mission
                || !string.Equals(pair.Key, $"Mission:{mission.Instance:X8}", StringComparison.Ordinal)
                || projection.Identity is not { Type: IdentityType.CanbeAffected } recipient
                || recipient.Instance != journal.RecipientMarker
                || (journal.ClientClockExpiryActionIndex is int index
                    && (index < 0 || projection.Quests[0].QuestActions == null
                        || index >= projection.Quests[0].QuestActions.Length || projection.Quests[0].QuestActions[index] == null)))
                throw new InvalidDataException("Invalid typed quest journal or expiry projection: " + pair.Key);
        }
        if (Props.GroupBy(x => (x.Playfield, x.Instance)).Any(x => x.Count() > 1)
            || Props.Any(x => (!x.InsuranceSave && !Actions.ContainsKey(x.Action)) || x.Position.Length != 3 || x.Rotation.Length != 4
                || x.Position.Concat(x.Rotation).Any(x => !float.IsFinite(x)))
            || Props.Where(x => x.WorldItem).GroupBy(x => (x.Playfield, x.TemplateId, x.SpawnPoint))
                .Any(group => string.IsNullOrWhiteSpace(group.Key.SpawnPoint) || group.Count() > 1))
            throw new InvalidDataException("Invalid quest prop content.");
    }

    /// <summary>Loads and validates every quest pack the manifests name.</summary>
    public QuestIndex LoadQuestIndex(string contentRoot)
    {
        string root = Path.GetFullPath(contentRoot) + Path.DirectorySeparatorChar;
        var questPaths = new List<string>();
        foreach (string relative in Manifests)
        {
            var path = Path.GetFullPath(Path.Combine(root, relative));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Content manifest escapes root.");
            questPaths.AddRange(InteractionManifest.Read(path).QuestPacks);
        }
        var questPacks = QuestIndex.ReadFiles(questPaths.Distinct(StringComparer.OrdinalIgnoreCase));
        if (!questPacks.IsValid) throw new InvalidDataException(string.Join("; ", questPacks.Validation.Errors));
        var quests = new QuestIndex();
        var validation = quests.Load(questPacks.Packs);
        if (!validation.IsValid) throw new InvalidDataException(string.Join("; ", validation.Errors));
        return quests;
    }
}

public sealed class InteractionAction
{
    public bool DirectItemUse { get; set; }
    public Dictionary<int, string> NativeQuestRequirements { get; set; } = new();
    public int? AssemblyResult { get; set; }
    public int[] EquippedItems { get; set; } = [];
    public bool TradeRequiresAllItems { get; set; }
    public bool CreditTrade { get; set; }
    public int[] RequiredNanos { get; set; } = [];
    public int[] ItemIds { get; set; } = [];
    public int[] Playfields { get; set; } = [];
    public MissionCondition[] RequireMissions { get; set; } = [];
    public MissionCondition[] RejectMissions { get; set; } = [];
    public MissionCondition[] AnyMissions { get; set; } = [];
    public int[] AnyCarried { get; set; } = [];
    public int[] RejectCarried { get; set; } = [];
    public bool Consume { get; set; }
    public bool UseProjection { get; set; }
    public ItemGrant[] Grants { get; set; } = [];
    public MissionCompletion[] Complete { get; set; } = [];
    public string[] Accept { get; set; } = [];
    public string[] OptionalActions { get; set; } = [];
    public StatReward? StatReward { get; set; }
    public string[] DeleteJournals { get; set; } = [];
    public string[] SendJournals { get; set; } = [];
    public string Feedback { get; set; } = "";
    public int FeedbackCategory { get; set; }
    public int FeedbackMessage { get; set; }
    public bool AcknowledgementBeforeConsumption { get; set; }
}
public sealed class MissionCondition { public string Quest { get; set; } = ""; public string[] States { get; set; } = []; }
public sealed class MissionCompletion
{
    public string Quest { get; set; } = ""; public string Objective { get; set; } = "";
    public string Observation { get; set; } = ""; public string Event { get; set; } = "";
}
public sealed class ItemGrant
{
    public int ItemId { get; set; }
    public int? HighId { get; set; }
    public int? SkipIfNanoKnown { get; set; }
    public int Quality { get; set; } = 1;
    public bool SkipIfCarried { get; set; } public bool NotifyIfCarried { get; set; }
    public bool HonorUnique { get; set; }
    public bool PublishBeforeConsumption { get; set; }
}
public sealed class StatReward
{
    public string Quest { get; set; } = ""; public string Key { get; set; } = "";
    public int Xp { get; set; } public int Cash { get; set; } public string Evidence { get; set; } = "";
    public string EffectReference { get; set; } = "";
    public int? MissionBit { get; set; }
}
/// <summary>A single displayed icon. No inventory, progression or grant semantics.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record JournalRewardPreview(string Hash, int ItemId, int Quality);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class JournalDefinition
{
    public JournalRewardPreview? Preview { get; set; }
    public ZoneEngine_New.Core.Quests.QuestTemplate? Display { get; set; }
    public JsonElement? Packet { get; set; }
    public int RecipientMarker { get; set; }
    public required JournalDeletePacket[] DeletePackets { get; set; }
    /// <summary>Send a GameTime from the shared world clock ahead of the journal; the expiry is written in that clock.</summary>
    public bool SynchronizeClock { get; set; }
    public int DurationSeconds { get; set; }
    /// <summary>The quest action whose four-byte journal field carries expiry in the client's synchronized clock.</summary>
    public int? ClientClockExpiryActionIndex { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter<JournalDeletePacket>))]
public enum JournalDeletePacket
{
    MissionAccomplished,
    QuestDelete
}
public sealed class TimedTurnInDefinition
{
    public string Key { get; set; } = ""; public string Quest { get; set; } = "";
    public string Objective { get; set; } = ""; public string CooldownQuest { get; set; } = "";
    public string CooldownObjective { get; set; } = ""; public string CooldownFlag { get; set; } = "";
    public string GrantedFlag { get; set; } = ""; public int CooldownSeconds { get; set; }
    public int[] TurnInPlayfields { get; set; } = [];
    public TimedItem[] Items { get; set; } = [];
    public string XpRewardKey { get; set; } = ""; public string TokenRewardKey { get; set; } = "";
    public string ObservationPrefix { get; set; } = ""; public string EventType { get; set; } = "";
    public string IneligibleText { get; set; } = ""; public string CooldownText { get; set; } = "";
    public string UnavailableText { get; set; } = ""; public string TokenText { get; set; } = "";
}
public sealed class TimedItem { public int ItemId { get; set; } public int MinLevel { get; set; } public int MaxLevel { get; set; } public bool Enabled { get; set; } public string Name { get; set; } = ""; }
public sealed record QuestPropEncounter(string NativeQuest, string ActiveMission)
{
    internal ZoneEngine_New.Core.Inventory.ItemSpell? Spawn { get; init; }
}

public sealed class QuestPropDefinition
{
    public int Instance { get; set; } public int Playfield { get; set; } public int TemplateId { get; set; }
    public float[] Position { get; set; } = []; public float[] Rotation { get; set; } = [];
    public string Action { get; set; } = ""; public bool ItemTarget { get; set; }
    public bool WorldItem { get; set; }
    public string? SpawnPoint { get; set; }
    public bool InsuranceSave { get; set; }
    public string? InsuranceQuest { get; set; }
    public Dictionary<int,uint> Stats { get; set; } = new();
}
