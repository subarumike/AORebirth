namespace ZoneEngine_New.Core.Quests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

using AORebirth.Database.Domain.Quests;
using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Missions;
using SmokeLounge.AOtomation.Messaging.GameData;
using Utility.GameData.Missions;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Teams;
using ZoneEngine_New.Core.Quests.Dungeons;

/// <summary>NPC offer inputs, retained separately from an actual generated layout or dungeon key.</summary>
public sealed record TeamMissionOffer(string Quest, string Difficulty, int Playfield, uint EntranceInstance, int Style)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool GrantMissionKey { get; init; }

    // Read-only compatibility input for missions issued before assignment plans.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? PartnerLevel { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dungeons.AssignedScale? Scale { get; init; }

    internal bool Supports(QuestTemplate template, bool assigned = false) =>
        !string.IsNullOrWhiteSpace(Difficulty) && Playfield > 0 && EntranceInstance != 0 && Style > 0
        && template.Hash == Quest && template.Scope == "Team" && template.Action == QuestTemplate.KillOneAction
        && !string.IsNullOrWhiteSpace(template.Objective.Npc) && (template.TeamSelection != null) == assigned
        && !template.Once && template.PreviousStep == null && template.NextStep == null
        && template.StartItems is not { Count: > 0 } && template.Reward == null && template.Objective.Interaction == null;
}

public sealed record TeamMissionSelection(TeamMissionOffer Offer, int TeamId, int LeaderId,
    int PullerId, int PullerLevel, int[] CharacterIds)
{
    public Dungeons.AssignedDungeon? Dungeon { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dungeons.MissionTokenRewardPolicy? TokenReward { get; init; }

    // The parallel array is part of the frozen assignment. Pre-key assignments keep
    // their original identity and never mint inventory during restoration.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int[]? KeyInstanceIds { get; init; }

    internal int KeyFor(int characterId)
    {
        int index = Array.IndexOf(CharacterIds, characterId);
        return KeyInstanceIds != null && index >= 0 && index < KeyInstanceIds.Length ? KeyInstanceIds[index] : 0;
    }

    internal bool Matches(QuestTemplate template, GeneratedQuestRow definition, CharacterQuestRow row, int characterId)
        => Offer != null && Offer.Supports(template, assigned: true)
        && TokenReward is not { IsValid: false }
        && template.Waypoint is { Position.Length: 3 } waypoint && waypoint.Playfield == Offer.Playfield
        && row.Source == (int)QuestSource.Generated && row.RequiredCount == template.RequiredCount
        && row.CharacterId == characterId && row.AssignedAtUtcTicks == definition.CreatedAtUtcTicks
        && definition.QuestId == row.QuestId && definition.OwnerType == (int)QuestOwnerType.Team
        && definition.OwnerId == PullerId && definition.AcgBuildingGeneratorJson == null
        && TeamId > 0 && PullerLevel > 0 && CharacterIds is { Length: >= 2 }
        && CharacterIds.All(id => id > 0) && CharacterIds.Distinct().Count() == CharacterIds.Length
        && (Offer.GrantMissionKey
            ? Dungeon != null && KeyInstanceIds is { } keys && keys.Length == CharacterIds.Length
                && keys.All(id => id > 0) && keys.Distinct().Count() == keys.Length
            : KeyInstanceIds == null)
        && CharacterIds.Contains(characterId) && CharacterIds.Contains(PullerId) && CharacterIds.Contains(LeaderId);
}

public sealed partial class QuestService
{
    internal Func<TeamMissionSelection, bool, TeamMissionSelection?>? AllocateDungeon { get; set; }

    internal Func<Player, string, DateTime, QuestDungeonService.AssignedKeyGrant?>? PlanAssignedKey { get; set; }

    // Pre-existing assignments have no playfield. Bind on restoration, never
    // during movement. Preserve both the original journal id and the complete roster.
    QuestTemplate RestoreDungeon(QuestTemplate template, GeneratedQuestRow row)
    {
        if (template.TeamSelection is not { Dungeon: null } original || AllocateDungeon == null)
            return template;
        if (AllocateDungeon(original, false) is not { } bound)
            return template;
        template.TeamSelection = bound;
        string updated = JsonSerializer.Serialize(template, QuestTemplate.JsonOptions);
        if (_store.TryBindAssignedDungeon(row.QuestId, row.DefinitionJson, updated))
            return template;
        var winner = _store.LoadGenerated(row.QuestId);
        var saved = Deserialize(winner?.DefinitionJson);
        if (winner == null || saved?.TeamSelection is not { Dungeon: not null } selected
            || winner.OwnerId != row.OwnerId || winner.CreatedAtUtcTicks != row.CreatedAtUtcTicks
            || selected.Offer != original.Offer || selected.TeamId != original.TeamId
            || selected.PullerId != original.PullerId || !selected.CharacterIds.SequenceEqual(original.CharacterIds))
            throw new InvalidOperationException("The accepted team mission changed during dungeon allocation.");
        return saved;
    }

    internal bool TryAcceptTeamTemplate(Player player, TeamMissionOffer offer, TeamSnapshot displayed,
        MissionTeamAcceptance acceptance, MissionDestinationCatalog destinations, Func<bool> current)
    {
        var team = acceptance.Team;
        int owner = player.Identity.Instance;
        if (team.IsRaid || team.TeamId != displayed.TeamId || team.LeaderId != displayed.LeaderId
            || !team.MemberIds.SequenceEqual(displayed.MemberIds) || !acceptance.Participants.Contains(player)
            || !team.MemberIds.SequenceEqual(acceptance.Participants.Select(p => p.Identity.Instance))
            || player.Playfield?.ResourceId != offer.Playfield
            || !_catalog.TryGet(offer.Quest, out var source) || !offer.Supports(source)
            || !destinations.TryGetByIdentity((uint)IdentityType.MissionEntrance, offer.EntranceInstance, out var entrance)
            || entrance.PlayfieldId != offer.Playfield)
            return false;

        var template = Deserialize(JsonSerializer.Serialize(source, QuestTemplate.JsonOptions))!;
        template.Waypoint = new QuestWaypoint
        {
            Playfield = entrance.PlayfieldId, Position = [entrance.LocalX, entrance.LocalY, entrance.LocalZ]
        };
        int level = player.Stats.GetOrZero(CharacterStat.Level);
        var levels = acceptance.Participants.Select(p => p.Stats.GetOrZero(CharacterStat.Level)).ToArray();
        template.TeamSelection = new TeamMissionSelection(offer, team.TeamId, team.LeaderId, owner, level, team.MemberIds.ToArray());
        var now = _now();
        var expires = template.ExpiresAt(now);
        string id = "G" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        var definition = new GeneratedQuestRow
        {
            QuestId = id, OwnerType = (int)QuestOwnerType.Team, OwnerId = owner,
            CreatedAtUtcTicks = now.Ticks, UpdatedAtUtcTicks = now.Ticks, ExpiresAtUtcTicks = expires?.Ticks ?? 0
        };
        var rows = new List<CharacterQuestRow>();
        var keys = new List<QuestDungeonService.AssignedKeyGrant>();
        bool committed = false;
        var journals = new List<(Player Player, QuestLog Log, PlayerQuest Quest)>();
        bool CanCommit() => current() && acceptance.CanCommit() && level == player.Stats.GetOrZero(CharacterStat.Level)
            && levels.SequenceEqual(acceptance.Participants.Select(p => p.Stats.GetOrZero(CharacterStat.Level)))
            && acceptance.Participants.All(member => member.Session is { IsClosed: false, IsTransferring: false });
        try
        {
            foreach (var member in acceptance.Participants)
            {
                var log = GetLog(member);
                if (log.Quests.Values.Any(q => q.IsActive && (q.Template.Hash == offer.Quest
                    || QuestJournal.JournalInstance(q.QuestId) == QuestJournal.JournalInstance(id))))
                    return false;
                var row = new CharacterQuestRow
                {
                    CharacterId = member.Identity.Instance, QuestId = id, State = (int)QuestState.Active,
                    Source = (int)QuestSource.Generated, RequiredCount = template.RequiredCount,
                    AssignedAtUtcTicks = now.Ticks, UpdatedAtUtcTicks = now.Ticks
                };
                if (offer.GrantMissionKey)
                {
                    if (PlanAssignedKey?.Invoke(member, entrance.DisplayName, now) is not { } grant)
                        return false;
                    keys.Add(grant);
                }
                rows.Add(row);
                journals.Add((member, log, new PlayerQuest
                {
                    QuestId = id, Template = template, Source = QuestSource.Generated, State = QuestState.Active,
                    AssignedAtUtc = now, ExpiresAtUtc = expires, RequiredCount = template.RequiredCount
                }));
            }
            if (AllocateDungeon != null)
            {
                if (AllocateDungeon(template.TeamSelection, true) is not { } bound)
                    return false;
                template.TeamSelection = bound;
            }
            if (offer.GrantMissionKey)
                template.TeamSelection = template.TeamSelection with { KeyInstanceIds = keys.Select(g => g.Row.InstanceId).ToArray() };
            if (!rows.All(row => template.TeamSelection.Matches(template, definition, row, row.CharacterId)) || !CanCommit())
                return false;

            definition.DefinitionJson = JsonSerializer.Serialize(template, QuestTemplate.JsonOptions);
            committed = offer.GrantMissionKey
                ? _store.TryAcceptTeamTemplate(definition, offer.Quest, rows.Select((row, i) =>
                    new TeamMissionAssignment { CharacterQuest = row, Key = keys[i].Row }).ToArray(), CanCommit)
                : _store.TryAcceptTeamTemplate(definition, offer.Quest, rows, CanCommit);
            if (!committed)
                return false;
            foreach (var key in keys)
                key.Plan.PublishAfterCommit(notify: false);
        }
        catch (Exception e)
        {
            if (committed || e is MissionCommitOutcomeUnknownException or DatabaseCommitOutcomeUnknownException)
                foreach (var member in acceptance.Participants)
                    member.QuarantinePersistence();
            _logger.Warn($"Team template acceptance {id} failed: {e.GetType().Name}");
            return false;
        }

        // All journals advance together before the first notification. A lost connection
        // can restore the committed row through the ordinary zone-entry publication.
        foreach (var entry in journals)
            entry.Log.Quests[id] = entry.Quest;
        for (int i = 0; i < journals.Count; ++i)
        {
            var entry = journals[i];
            try
            {
                if (offer.GrantMissionKey)
                    keys[i].Send(entry.Player);
                QuestJournal.Send(entry.Player, entry.Quest, announce: true);
            }
            catch (Exception e)
            {
                _logger.Warn($"Team mission {id} journal delivery failed for {entry.Player.Identity.Instance}: {e.GetType().Name}");
                entry.Player.QuarantinePersistence();
            }
        }
        return true;
    }
}
