namespace ZoneEngine_New.Core.Quests;

using System;
using System.Linq;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Entities;

public sealed partial class QuestService
{
    internal QuestTemplate? InstanceFor(int resource)
        => _catalog.Templates.SingleOrDefault(t => t.Instance != null && t.Objective.Playfield == resource);

    bool IsInstanceFollowUp(QuestTemplate template)
        => template.AlternateEntranceCode is { } code && _catalog.TryGet(code, out var root)
            && root.Instance != null && root.NextStep == template.Hash;

    static void CarryRoomSelection(QuestLog log, PlayerQuest child)
    {
        if (child.Template.AlternateEntranceCode is not { } key
            || !log.Quests.TryGetValue(key, out var parent) || parent.Template.Instance is not { } policy
            || parent.Template.NextStep != child.QuestId || parent.RequiredCount < policy.Required
            || parent.RequiredCount >= policy.Required + policy.Rooms.Length)
            return;
        // Persist the floor on the child as the parent is now paid. Never carry earned state across steps.
        child.Progress = parent.RequiredCount - policy.Required + 1;
        child.RequiredCount = policy.Rooms.Length + 1;
    }

    internal bool IsInstanceOpen(QuestInstance instance, GameplaySettings settings)
        => settings.Events.Seasonal.TryGetValue(instance.Season, out var policy)
            && policy.IsActive(instance.Category, _now());

    public bool CanEnterInstance(Player player, int resource, GameplaySettings settings)
    {
        if (InstanceFor(resource) is not { Instance: { } instance } root || !IsInstanceOpen(instance, settings))
            return false;

        // The entrance can run during a movement tick. Consult only the restored journal.
        // Loading, closing expired rows and delivering rewards belong to quest processing.
        if (player.QuestLog is not { } log)
            return false;
        var quests = log.Quests;
        bool Active(string key) => quests.TryGetValue(key, out var q)
            && q.Source == QuestSource.Template && q.IsActive && !q.IsRewardPending
            && (q.ExpiresAtUtc == null || q.ExpiresAtUtc > _now());
        if (instance.Sequence != null)
            return Active(root.Hash) || player.Playfield?.ResourceId == resource && quests.TryGetValue(root.Hash, out var last)
                && (last.State == QuestState.Completed || last.IsRewardPending);
        return Active(root.Hash) || Active(root.NextStep!)
            || player.Playfield?.ResourceId == resource && quests.TryGetValue(root.NextStep!, out var done)
                && (done.State == QuestState.Completed || done.IsRewardPending);
    }

    public void OnInstanceDeparture(Player player, int resource)
    {
        if (InstanceFor(resource) is { Instance: { Sequence: null } instance } root
            && GetLog(player).Quests.TryGetValue(root.Hash, out var assignment)
            && (assignment.State == QuestState.Completed || assignment.IsRewardPending))
            TryAssignTemplate(player, instance.Cooldown, out _);
    }

    bool CanAssignInstanceStep(Player player, QuestTemplate template, QuestLog log)
    {
        if (IsInstanceFollowUp(template))
            return log.Quests.TryGetValue(template.AlternateEntranceCode!, out var parent)
                && parent.State == QuestState.Completed
                && (!log.Quests.TryGetValue(template.Hash, out var previous) || previous.AssignedAtUtc < parent.AssignedAtUtc);
        if (template.Instance is not { Cooldown.Length: > 0 } instance)
            return true;
        if (log.Quests.TryGetValue(instance.Cooldown, out var cleanup) && cleanup.IsActive
            || log.Quests.TryGetValue(template.Hash, out var held) && (held.IsActive
                || held.State == QuestState.Completed && _catalog.TryGet(instance.Cooldown, out var timer)
                    && timer.ExpiresAt(held.LastSavedUtc) > _now()))
            return false;
        if (instance.Sequence != null)
            return true;
        // Starting another assignment explicitly gives up a skipped, still-open finale.
        return !log.Quests.TryGetValue(template.NextStep!, out var optional)
            || !optional.IsActive || TryFail(player, optional);
    }

    void RestoreInstanceSteps(Player player, QuestLog log)
    {
        // A crash after earning, before retiring a timed helper, must not leave the helper open.
        foreach (var parent in log.Quests.Values.Where(q => q.Template.Instance is { Sequence: null }
            && (q.State == QuestState.Completed || q.IsRewardPending)).ToArray())
        {
            var policy = parent.Template.Instance!;
            int selected = parent.RequiredCount - policy.Required;
            if (selected >= 0 && selected < policy.Rooms.Length)
                EndActivityTimer(player, parent, policy.Rooms[selected], success: true);
        }

        // A disconnect can split completion and the timed follow-up. Preserve the original
        // deadline and publish once, in Restore's normal journal replay.
        foreach (var parent in log.Quests.Values.Where(q => q.Source == QuestSource.Template
            && q.Template.Instance is { Sequence: not null, Cooldown.Length: > 0 }
            && q.State == QuestState.Completed).ToArray())
        {
            string key = parent.Template.Instance!.Cooldown;
            if (!_catalog.TryGet(key, out var wait) || wait.ExpiresAt(parent.LastSavedUtc) <= _now()
                || log.Quests.TryGetValue(key, out var existing)
                    && (existing.IsActive || existing.AssignedAtUtc >= parent.AssignedAtUtc))
                continue;
            Assign(player, log, key, QuestSource.Template, wait, null, null, parent.LastSavedUtc, announce: false);
        }
        foreach (var q in log.Quests.Values.Where(q => q.Template.Instance is { Sequence: null }
            && q.State == QuestState.Completed).ToArray())
        {
            if (!_catalog.TryGet(q.Template.NextStep!, out var child)
                || child.ExpiresAt(q.LastSavedUtc) <= _now()
                || !CanAssignInstanceStep(player, child, log))
                continue;
            // Recover a lost delivery -> next-step transition without extending the return window.
            Assign(player, log, child.Hash, QuestSource.Template, child, null, null, q.LastSavedUtc);
        }
    }

    internal bool SaveActivity(Player player, PlayerQuest quest, int progress)
    {
        if (!CanProgressObjective(player) || !quest.IsActive || quest.IsRewardPending
            || quest.Template.Instance is not { } definition || progress < 1 || progress >= definition.Required
            || player.Playfield?.ResourceId != quest.Template.Objective.Playfield
            || !GetLog(player).Quests.TryGetValue(quest.QuestId, out var current) || current != quest
            || !quest.IsActive)
            return false;

        int before = quest.Progress;
        int required = quest.RequiredCount;
        try
        {
            // Upgrade an undecided entrance accepted before activities existed in this catalog.
            quest.RequiredCount = definition.Sequence?.Terminal ?? definition.Terminal(definition.Selected(progress)!);
            quest.Progress = progress;
            Save(player, quest);
            return true;
        }
        catch (Exception error)
        {
            quest.Progress = before;
            quest.RequiredCount = required;
            CompletionFailure(player, error, false);
            return false;
        }
    }

    internal bool HasActivityTimer(Player player, PlayerQuest assignment, QuestActivity room)
        => room.Timer.Length == 0 || GetLog(player).Quests.TryGetValue(room.Timer, out var timer)
            && timer.IsActive && timer.AssignedAtUtc >= assignment.AssignedAtUtc
            && timer.ExpiresAtUtc > _now();

    internal void EndActivityTimer(Player player, PlayerQuest assignment, QuestActivity room, bool success)
    {
        if (room.Timer.Length == 0 || !GetLog(player).Quests.TryGetValue(room.Timer, out var timer)
            || !timer.IsActive || timer.AssignedAtUtc < assignment.AssignedAtUtc)
            return;
        if (success)
            Complete(player, timer);
        else
            TryFail(player, timer);
    }

    internal bool FinishActivity(Player player, PlayerQuest quest)
    {
        if (player.Playfield?.ResourceId != quest.Template.Objective.Playfield
            || !GetLog(player).Quests.TryGetValue(quest.QuestId, out var current) || current != quest
            || !quest.IsActive || quest.IsRewardPending)
            return false;
        if (quest.Template.Instance is { Sequence: { } sequence })
        {
            if (!sequence.AllBossesDefeated(quest.Progress))
                return false;
        }
        else if (quest.Template.Instance is { } definition)
        {
            if (definition.Selected(quest.Progress) is not { } room
                || quest.Progress != definition.Start(room) + room.Goal)
                return false;
        }
        else if (!IsInstanceFollowUp(quest.Template))
            return false;
        Complete(player, quest);
        return quest.State == QuestState.Completed || quest.IsRewardPending;
    }
}
