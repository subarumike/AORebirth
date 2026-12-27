namespace ZoneEngine_New.Core.Playfield;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using AORebirth.Interfaces.Persistence.World;

using SmokeLounge.AOtomation.Messaging.GameData;

using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Quests;

public sealed partial class HashSpawnSystem
{
    private readonly List<HashSpawnPoint> _encounters = new();
    private int _encounterWrites;

    private WorldSpawnScope LifecycleScope => new(_playfield.ResourceId, _playfield.Identity.Instance);

    internal bool HasEncounterLifecycles => _encounters.Count != 0;
    internal bool HasPendingLifecycleWrites => _encounterWrites != 0 || _encounters.Any(point => point.ProgressQueued);
    internal bool HasFaultedLifecycle => _encounters.Any(point => point.LifecycleFaulted);

    /// <summary>Hydrates only authored bindings, before the playfield accepts admissions or ticks.</summary>
    internal async Task LoadEncounterLifecyclesAsync()
    {
        BindScheduledEncounters();
        if (_encounters.Count == 0)
            return;

        IWorldSpawnLifecycleDao dao = _lifecycleDao
            ?? throw new InvalidOperationException("An authored spawn lifecycle requires durable storage.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        IReadOnlyDictionary<string, WorldSpawnLifecycleState> states =
            await dao.LoadAsync(LifecycleScope, timeout.Token).ConfigureAwait(false);
        foreach (HashSpawnPoint point in _encounters)
        {
            if (!states.TryGetValue(point.Key!, out WorldSpawnLifecycleState? saved))
                continue;

            HashSpawnFollowUp? followUp = point.FollowUp;
            bool hasSuccessor = saved.Phase is WorldSpawnPhase.PendingSuccessor or WorldSpawnPhase.ActiveSuccessor;
            bool hasDeadline = saved.Phase is WorldSpawnPhase.PendingSuccessor or WorldSpawnPhase.Cooldown;
            if (!Enum.IsDefined(saved.Phase) || saved.Version <= 0 || saved.Cycle <= 0 || saved.Operation == Guid.Empty
                || hasDeadline != saved.DeadlineUtc.HasValue
                || (hasSuccessor
                    ? saved.SuccessorHash != (followUp?.Hash ?? point.HashText)
                        || saved.SuccessorLevel != (followUp?.Level ?? point.MinLevel)
                    : saved.SuccessorHash != null || saved.SuccessorLevel != null)
                || (saved.Health.HasValue && (saved.Phase != WorldSpawnPhase.ActiveSuccessor || saved.Health <= 0))
                || (saved.Damage != null && !saved.Health.HasValue))
                throw new InvalidDataException($"Stored spawn lifecycle at {point.Key} no longer matches the authored definition.");

            ApplyEncounterPhase(point, saved);
        }
        _spawnService.RestoreWorldCorpses(
            await dao.LoadCorpsesAsync(LifecycleScope, Now, timeout.Token).ConfigureAwait(false));
    }

    private bool PrepareEncounterSpawn(HashSpawnPoint point)
    {
        if (point.WorldShield != null)
            return point.Phase is WorldSpawnPhase.PendingSuccessor or WorldSpawnPhase.ActiveSuccessor;

        switch (point.Phase)
        {
            case WorldSpawnPhase.PendingSuccessor:
                PersistEncounter(point, CreateEncounterState(point, WorldSpawnPhase.ActiveSuccessor));
                return false;
            case WorldSpawnPhase.Cooldown:
                // Preserve the existing hash-spawn chance and catch-up window, including a failed roll's next due time.
                if (TryConsumeRespawnChance(point, out _))
                    PersistEncounter(point, CreateEncounterState(point, WorldSpawnPhase.Ready));
                else
                    PersistEncounter(point, CreateEncounterState(point, WorldSpawnPhase.Cooldown, point.NextSpawnTime));
                return false;
            case WorldSpawnPhase.ActiveSuccessor:
                return true;
            default:
                return point.RespawnChance > 0;
        }
    }

    private void TrackEncounterMember(HashSpawnPoint point, NpcCharacter npc)
    {
        npc.CommitSpawnTermination = (combatDeath, complete) =>
            BeginEncounterTermination(point, npc, combatDeath, complete);
        // A shielded actor keeps its identity when it becomes vulnerable. Subscribe once, at spawn.
        // CheckpointEncounterCombat still admits health writes only once the active phase is durable.
        if (point.Phase != WorldSpawnPhase.ActiveSuccessor && point.WorldShield == null)
            return;

        point.ObserveHealth = (stat, _, value, initial) =>
        {
            if (stat == CharacterStat.Health && value > 0 && !initial)
                QueueCombatCheckpoint(point, npc);
        };
        npc.SpawnCombatReset = () => QueueCombatCheckpoint(point, npc);
        npc.Stats.StatChanged += point.ObserveHealth;
    }

    private void QueueCombatCheckpoint(HashSpawnPoint point, NpcCharacter npc)
    {
        if (npc.IsDead || point.ProgressQueued || point.LifecycleFaulted)
            return;

        // Let the current stat change and attribution reset settle before taking the snapshot.
        point.ProgressQueued = _playfield.PostAction(() =>
        {
            point.ProgressQueued = false;
            CheckpointEncounterCombat(point, npc);
            CompleteDeferredSleep(point);
        });
    }

    private static void RestoreEncounterCombat(NpcCharacter npc, WorldSpawnLifecycleState saved)
    {
        if (saved.Health is int health)
            npc.Stats.Set(CharacterStat.Health, Math.Min(health, npc.Stats.GetOrZero(CharacterStat.MaxHealth)));
        if (saved.Damage is { } damage)
            npc.RestoreSpawnDamage(damage);
    }

    private void CheckpointEncounterCombat(HashSpawnPoint point, NpcCharacter npc)
    {
        if (npc.IsDead || point.LifecycleFaulted || point.Phase != WorldSpawnPhase.ActiveSuccessor
            || !_pointBySpawned.TryGetValue(npc, out HashSpawnPoint? owner) || owner != point)
            return;

        if (point.LifecycleWritePending)
        {
            point.ProgressDirty = true;
            return;
        }

        int health = npc.Stats.GetOrZero(CharacterStat.Health);
        if (health <= 0)
            return;

        PersistEncounter(point, CreateEncounterState(point, WorldSpawnPhase.ActiveSuccessor) with
        {
            Health = health,
            Damage = npc.CaptureSpawnDamage()
        });
    }

    private void BeginEncounterTermination(HashSpawnPoint point, NpcCharacter npc, bool combatDeath, Action complete)
    {
        if (point.LifecycleFaulted)
            return;

        DateTime now = Now;
        HashSpawnFollowUp? followUp = point.FollowUp;
        bool spawnSuccessor = combatDeath && followUp != null && point.Phase == WorldSpawnPhase.Ready
            && npc.Equipment.Content.Values.Any(item => item.LowId == followUp.ItemLowId
                && item.HighId == followUp.ItemHighId && followUp.Matches(item.Definition));
        WorldSpawnCorpse? draft = null;
        WorldKillXpDelivery? delivery = _playfield.GetService<PlayfieldManager>()?.WorldKillXp;
        WorldKillXpBatch? experience = null;
        if (combatDeath && (npc.Pet == null || npc.Pet.IsCharmed))
        {
            try
            {
                draft = _spawnService.FreezeWorldCorpse(npc, now);
                if (_playfield.GetService<QuestService>() is { } quests)
                    npc.FrozenWorldKillCredits = quests.FreezeWorldKillCredits(npc, npc.CollectKillQuestPlayers(_playfield), now);
                if (delivery != null)
                {
                    experience = delivery.Capture(npc, _playfield);
                    npc.WorldKillXpCaptured = true;
                }
            }
            catch (Exception error)
            {
                point.LifecycleFaulted = true;
                _logger.Error(error, $"World spawn rewards could not be prepared at {point.Key}; the durable cycle was retained.");
                DespawnForSleep(point);
                return;
            }
        }

        void Terminate(bool proceed)
        {
            if (!proceed)
            {
                if (experience != null)
                    delivery!.Complete(_playfield, experience, KillXpAcceptance.Rejected);
                return;
            }
            // Roll the remains once and persist them with the phase before publishing any death effects.
            WorldSpawnPhase phase = spawnSuccessor ? WorldSpawnPhase.PendingSuccessor : WorldSpawnPhase.Cooldown;
            int delay = spawnSuccessor ? followUp!.DelaySeconds : point.RespawnTimeSeconds;
            PersistEncounter(point, CreateEncounterState(point, phase, now.AddSeconds(delay),
                startCycle: point.Phase == WorldSpawnPhase.Ready, operation: experience?.Operation),
                complete, npc, draft, experience);
        }

        if (point.LifecycleWritePending)
            point.DeferredTermination = Terminate;
        else
            Terminate(true);
    }

    private void CommitCooldown(HashSpawnPoint point, DateTime now, Action? complete)
        => PersistEncounter(point, CreateEncounterState(point, WorldSpawnPhase.Cooldown,
            now.AddSeconds(point.RespawnTimeSeconds), startCycle: point.Phase == WorldSpawnPhase.Ready), complete);

    private static WorldSpawnLifecycleState CreateEncounterState(
        HashSpawnPoint point, WorldSpawnPhase phase, DateTime? deadline = null, bool startCycle = false, Guid? operation = null)
    {
        HashSpawnFollowUp? followUp = point.FollowUp;
        bool successor = phase is WorldSpawnPhase.PendingSuccessor or WorldSpawnPhase.ActiveSuccessor;
        return new WorldSpawnLifecycleState(
            checked((point.Lifecycle?.Version ?? 0) + 1), operation ?? Guid.NewGuid(),
            checked((point.Lifecycle?.Cycle ?? 0) + (startCycle ? 1 : 0)),
            phase, successor ? (followUp?.Hash ?? point.HashText) : null,
            successor ? (followUp?.Level ?? point.MinLevel) : null, deadline, null, null);
    }

    private static void ApplyEncounterPhase(HashSpawnPoint point, WorldSpawnLifecycleState next)
    {
        point.Lifecycle = next;
        point.HasSpawned = true;
        point.State = next.DeadlineUtc.HasValue ? HashSpawnState.Dead : HashSpawnState.Alive;
        point.NextSpawnTime = next.DeadlineUtc ?? DateTime.MinValue;
        if (point.WorldShield != null)
        {
            if (next.Phase == WorldSpawnPhase.PendingSuccessor)
                point.State = HashSpawnState.Alive;
            point.ProtectionExpiresUtc = next.Phase switch
            {
                WorldSpawnPhase.PendingSuccessor => next.DeadlineUtc,
                WorldSpawnPhase.ActiveSuccessor => DateTime.UnixEpoch,
                _ => null
            };
        }
    }

    private void PersistEncounter(HashSpawnPoint point, WorldSpawnLifecycleState next, Action? continuation = null,
        NpcCharacter? corpseOwner = null, WorldSpawnCorpse? draft = null, WorldKillXpBatch? experience = null)
    {
        point.LifecycleWritePending = true;
        _encounterWrites++;
        _ = WriteEncounterAsync(point, next, continuation, corpseOwner, draft, experience);
    }

    private async Task WriteEncounterAsync(HashSpawnPoint point, WorldSpawnLifecycleState next, Action? continuation,
        NpcCharacter? corpseOwner, WorldSpawnCorpse? draft, WorldKillXpBatch? experience)
    {
        Exception? failure = null;
        bool committed = false;
        WorldSpawnCorpse? saved = null;
        IReadOnlyList<WorldQuestKillProgress> questProgress = [];
        WorldQuestKillCredit[] questCredits = corpseOwner?.FrozenWorldKillCredits?
            .Where(credit => credit.Completion).ToArray() ?? [];
        WorldKillXpDelivery? delivery = _playfield.GetService<PlayfieldManager>()?.WorldKillXp;
        KillXpAcceptance prepared = experience == null ? KillXpAcceptance.Prepared
            : await delivery!.PrepareAsync(_playfield, experience).ConfigureAwait(false);
        bool unknown = prepared == KillXpAcceptance.Unknown;
        for (int attempt = 0; prepared == KillXpAcceptance.Prepared && attempt < 2; attempt++)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            try
            {
                if (draft == null)
                {
                    committed = await _lifecycleDao!.TryCommitAsync(
                        LifecycleScope, point.Key!, next.Version - 1, next, timeout.Token).ConfigureAwait(false);
                }
                else
                {
                    saved ??= await _lifecycleDao!.AllocateCorpseAsync(draft, timeout.Token).ConfigureAwait(false);
                    WorldSpawnCommitResult result = await _lifecycleDao!.CommitDeathAsync(
                        LifecycleScope, point.Key!, next.Version - 1, next, saved, questCredits,
                        experience?.Awards ?? [], timeout.Token)
                        .ConfigureAwait(false);
                    committed = result.Committed;
                    questProgress = result.QuestProgress;
                }
                break;
            }
            catch (Exception error)
            {
                failure = error;
                unknown |= error is WorldSpawnCommitOutcomeUnknownException;
            }
        }

        _playfield.Dispatch(() =>
        {
            _encounterWrites--;
            point.LifecycleWritePending = false;
            if (experience != null)
            {
                KillXpAcceptance outcome = committed ? KillXpAcceptance.Committed
                    : unknown ? KillXpAcceptance.Unknown : KillXpAcceptance.Rejected;
                delivery!.Complete(_playfield, experience, outcome);
            }
            if (!committed)
            {
                point.LifecycleFaulted = true;
                point.DeferredTermination?.Invoke(false);
                point.DeferredTermination = null;
                string message = $"Spawn lifecycle write rejected scope={LifecycleScope} placement={point.Key} version={next.Version}.";
                if (failure != null)
                    _logger.Error(failure, message);
                else
                    _logger.Warn(message);
                // The next playfield hydration reads the last committed state. Remove any local
                // actor whose state can no longer be released by this owner.
                DespawnForSleep(point);
                return;
            }

            bool phaseChanged = point.Phase != next.Phase;
            ApplyEncounterPhase(point, next);
            if (phaseChanged)
                _logger.Info(string.Create(CultureInfo.InvariantCulture,
                    $"Spawn lifecycle committed playfield={LifecycleScope.Playfield} instance={LifecycleScope.Instance} placement={point.Key} cycle={next.Cycle} phase={next.Phase} deadline={next.DeadlineUtc:O}"));
            if (corpseOwner != null)
                corpseOwner.DurableCorpse = saved;
            PublishKillQuestProgress(questProgress);
            continuation?.Invoke();
            if (point.DeferredTermination is { } terminate)
            {
                point.DeferredTermination = null;
                point.ProgressDirty = false;
                terminate(true);
            }
            else if (point.ProgressDirty)
            {
                point.ProgressDirty = false;
                if (point.MembersSnapshot().SingleOrDefault() is NpcCharacter npc)
                    CheckpointEncounterCombat(point, npc);
            }
            CompleteDeferredSleep(point);
        });
    }

    private void CompleteDeferredSleep(HashSpawnPoint point)
    {
        if (!point.SleepDeferred || point.LifecycleWritePending || point.ProgressQueued)
            return;

        point.SleepDeferred = false;
        if (point.LifecycleFaulted || _playfield.GetRequiredService<Locality.PlayfieldLocality>().IsCellAsleep(point.CellId))
            DespawnForSleep(point);
    }

    private void PublishKillQuestProgress(IReadOnlyList<WorldQuestKillProgress> progress)
    {
        if (progress.Count == 0 || _playfield.GetService<QuestService>() is not { } quests)
            return;

        PlayfieldManager? manager = _playfield.GetService<PlayfieldManager>();
        if (manager == null)
            return;

        foreach (WorldQuestKillProgress credit in progress)
        {
            if (manager.FindPlayer(credit.CharacterId, out Player player) && player.Playfield is { } owner)
                owner.DispatchPlayerProjection(player, () => quests.PublishWorldKillProgress(player, credit));
        }
    }
}
