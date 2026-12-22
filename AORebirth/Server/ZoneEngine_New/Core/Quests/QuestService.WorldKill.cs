namespace ZoneEngine_New.Core.Quests;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.Modules.Events;
using AORebirth.Interfaces.Persistence.World;
using ZoneEngine_New.Core.Entities;

public sealed partial class QuestService
{
    // Capture the already-qualified players' authored assignments without loading or expiring a journal
    // in combat. World entry restores the journal, and a kill cannot advance an assignment created later.
    internal IReadOnlyList<WorldQuestKillCredit> FreezeWorldKillCredits(NpcCharacter npc,
        IReadOnlyList<Player> players, DateTime observedAtUtc)
    {
        var credits = new List<WorldQuestKillCredit>();
        foreach (var player in players)
        {
            if (player.IsPersistenceQuarantined || player.QuestLog is not { } journal)
                continue;
            foreach (var quest in journal.Quests.Values)
            {
                if (quest.Source != QuestSource.Template || !quest.IsActive || quest.IsRewardPending
                    || quest.AssignedAtUtc > observedAtUtc
                    || quest.ExpiresAtUtc is DateTime expiry && expiry <= observedAtUtc
                    || !quest.Template.IsKill || !MatchesKill(npc, quest.Template.Objective)
                    || !MatchesKillingWeapon(npc, player, quest.Template.Objective))
                    continue;

                bool completion = quest.Remaining == 1
                    || quest.Template.Objective.FindChance is int chance && Random.Shared.Next(100) < chance;
                credits.Add(new WorldQuestKillCredit(player.Identity.Instance, quest.QuestId,
                    quest.AssignedAtUtc.Ticks, observedAtUtc.Ticks, quest.ExpiresAtUtc?.Ticks ?? 0,
                    quest.RequiredCount, completion));
            }
        }
        return credits;
    }

    static bool MatchesKillingWeapon(NpcCharacter npc, Player player, QuestObjective objective)
    {
        if (objective.KillWeapon is not { } weapon)
            return true;
        var hit = npc.LethalHit;
        if (hit.Attacker != player.Identity
            || npc.Playfield?.GetService<GameData.IGameData>()?.TryGetHashInstance(weapon, out var item) != true
            || item.TemplateIds is not [var template])
            return false;

        return hit.Source == CombatSource.AutoAttack && hit.TemplateId == template
            || hit.Source == CombatSource.Nano && hit.TemplateId == objective.KillWeaponProc
                && player.Inventory.Equipment.Content.Values.Any(worn => worn.LowId == template && worn.HighId == template);
    }

    // Called on the recipient's current playfield after commit. The existing online and login retry
    // paths deliver the earned ledger's rewards. This projection requires no database or inventory work.
    internal void PublishWorldKillProgress(Player player, WorldQuestKillProgress progress)
    {
        if (player.Identity.Instance != progress.CharacterId
            || player.QuestLog?.Quests.TryGetValue(progress.QuestId, out var quest) != true
            || quest.Source != QuestSource.Template || quest.AssignedAtUtc.Ticks != progress.AssignedAtUtcTicks
            || quest.RequiredCount != progress.Progress || quest.State is not (QuestState.Active or QuestState.Expired))
            return;

        bool reopenJournal = quest.State == QuestState.Expired;
        quest.State = QuestState.Active;
        quest.Progress = progress.Progress;
        quest.NextRewardRetryUtcTicks = 0;
        if (reopenJournal)
            QuestJournal.Send(player, quest, announce: false);
    }
}
