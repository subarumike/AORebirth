namespace ZoneEngine_New.Core.Characters;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

using AORebirth.Interfaces.Persistence.Characters;

using SmokeLounge.AOtomation.Messaging.GameData;

using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;

/// <summary>Drains committed world kill awards on character entry or a death-commit notification.</summary>
public sealed partial class WorldKillXpDelivery(ICharacterPersistenceDao dao, CharacterSnapshotService snapshots, IZoneLogger logger)
{
    private readonly ConditionalWeakTable<Player, Drain> _owners = new();

    // Called from the authentication worker, after World grants ownership and before
    // hydration reads any stat that a previous Zone may still be committing.
    internal void SynchronizeBeforeHydration(int characterId) => dao.SynchronizeWorldKillXp(characterId);

    internal WorldKillXpBatch Capture(Character victim, Playfield playfield)
    {
        Character.KillXpAttribution attribution = victim.CaptureKillXpAttribution(playfield);
        var previous = new Dictionary<Player, WorldKillXpBatch>();
        var inFlight = new Dictionary<Player, WorldKillXpPlan>();
        foreach (Player player in attribution.Players)
        {
            if (!_owners.TryGetValue(player, out Drain? drain))
                continue;
            if (drain.Reserved.Count != 0)
                previous.Add(player, drain.Reserved[^1]);
            else if (drain.InFlight is { } active)
                inFlight.Add(player, active);
        }
        var batch = new WorldKillXpBatch(attribution, previous, inFlight);
        batch.Refresh();
        Reserve(batch);
        return batch;
    }

    private void Reserve(WorldKillXpBatch batch)
    {
        foreach (Player player in batch.Players)
        {
            _owners.GetValue(player, static _ => new Drain()).Reserved.Add(batch);
            player.SaveState.WorldKillXpDraining = true;
        }
    }

    internal bool TryCaptureProgressionKill(Character victim, Playfield playfield)
    {
        bool shadowlands = PlayfieldEntryFlags.ExpansionPlayfield(playfield.MetaData) == 1;
        if (!victim.HasFactionKillReward(playfield) && !victim.HasKillXpCandidate(playfield,
            player => (shadowlands && player.Stats.GetOrOne(CharacterStat.Level) >= 200)
                || player.Stats.GetOrZero(CharacterStat.PersonalResearchGoal) > 0
                || (_owners.TryGetValue(player, out Drain? drain)
                    && (drain.Reserved.Count != 0 || drain.InFlight != null || drain.PublishedInDrain))))
            return false;
        WorldKillXpBatch batch = Capture(victim, playfield);
        _ = AcceptOrdinaryAsync(batch, playfield);
        return true;
    }

    internal void QueueDirectProgression(Player player, Playfield owner, WorldKillXpPlan plan)
    {
        if (plan.Owner != player.Identity || player.SaveState.ProgressionPending || player.SaveState.WorldKillXpDraining)
            throw new InvalidOperationException("Direct progression requires the current, idle progression owner.");
        if (!CanDeliver(player, owner))
            return;

        var batch = new WorldKillXpBatch(player, plan);
        Reserve(batch);
        _ = AcceptOrdinaryAsync(batch, owner);
    }

    private async Task AcceptOrdinaryAsync(WorldKillXpBatch batch, Playfield owner)
    {
        KillXpAcceptance outcome = await PrepareAsync(owner, batch).ConfigureAwait(false);
        if (outcome == KillXpAcceptance.Prepared)
        {
            // An uncertain commit can recover through the queue. Never reinsert this
            // ordinary event once it could have been consumed.
            outcome = KillXpAcceptance.Rejected;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    await Task.Run(() => dao.EnqueueWorldKillXp(batch.Operation, batch.Awards)).ConfigureAwait(false);
                    outcome = KillXpAcceptance.Committed;
                    break;
                }
                catch (Exception error)
                {
                    logger.Error(error, $"Could not enqueue overlapping kill XP operation {batch.Operation}.");
                    if (error is CharacterPersistenceCommitOutcomeUnknownException)
                    {
                        outcome = KillXpAcceptance.Unknown;
                        break;
                    }
                }
            }
        }
        owner.Dispatch(() => Complete(owner, batch, outcome));
    }

    internal async Task<KillXpAcceptance> PrepareAsync(Playfield owner, WorldKillXpBatch batch)
    {
        if (!batch.HasPredecessors)
            return KillXpAcceptance.Prepared;
        if (!await batch.PredecessorsResolvedAsync().ConfigureAwait(false))
            return KillXpAcceptance.Unknown;

        // Plans read player-owned state. Resolve the frozen kill inputs on the owning tick, after
        // all preceding operations have either committed their final plan or definitively failed.
        var prepared = new TaskCompletionSource<KillXpAcceptance>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!owner.Dispatch(() =>
        {
            try
            {
                batch.Refresh();
                prepared.SetResult(KillXpAcceptance.Prepared);
            }
            catch (Exception error)
            {
                logger.Error(error, $"Could not resolve dependent kill XP operation {batch.Operation}.");
                prepared.SetResult(KillXpAcceptance.Rejected);
            }
        }))
            return KillXpAcceptance.Rejected;
        return await prepared.Task.ConfigureAwait(false);
    }

    internal void Complete(Playfield owner, WorldKillXpBatch batch, KillXpAcceptance outcome)
    {
        batch.Complete(outcome);
        var manager = owner.GetRequiredService<PlayfieldManager>();
        foreach (Player player in batch.Players)
        {
            if ((outcome != KillXpAcceptance.Committed || batch.AwardPlan(player) == null)
                && _owners.TryGetValue(player, out Drain? drain))
                drain.Reserved.Remove(batch);
            if (manager.FindPlayer(player.Identity.Instance, out Player current)
                && current.Playfield is { } currentOwner)
            {
                if (batch.IsDirect && outcome == KillXpAcceptance.Rejected && ReferenceEquals(current, player))
                {
                    // The client may already display a requested slider or goal. Reload the
                    // committed state after a definitive failure instead of keeping that illusion.
                    player.QuarantinePersistence();
                    player.Session?.Close();
                    continue;
                }
                currentOwner.DispatchPlayerProjection(current, () => Request(current));
            }
        }
        if (outcome == KillXpAcceptance.Committed)
            batch.PublishFeedback();
    }

    internal void Request(Player player, bool reconnect = false)
    {
        if (player.Playfield is not { } playfield || !CanDeliver(player, playfield))
            return;

        Drain drain = _owners.GetValue(player, static _ => new Drain());
        if (reconnect && !player.SaveState.ProgressionPending)
        {
            // An in-process zoning gap can retire an old read's projection before admission.
            drain.Diagnostics.Reset();
            drain.Active = false;
            drain.Generation++;
        }
        if (drain.Active)
        {
            drain.Requested = true;
            return;
        }

        drain.Active = true;
        drain.Requested = false;
        player.SaveState.WorldKillXpDraining = true;
        _ = ReadAsync(player, playfield, drain, drain.Generation);
    }

    private async Task ReadAsync(Player player, Playfield startingOwner, Drain drain, int generation, int attempt = 1)
    {
        try
        {
            int id = player.Identity.Instance;
            IReadOnlyList<WorldKillXpPending> pending =
                await Task.Run(() => dao.LoadPendingWorldKillXp(id)).ConfigureAwait(false);
            (player.Playfield ?? startingOwner).DispatchPlayerProjection(player, () =>
            {
                if (generation == drain.Generation)
                    Deliver(player, drain, pending, 0);
            });
        }
        catch (Exception error)
        {
            logger.Error(error, $"Could not read pending world kill XP for character {player.Identity.Instance}. "
                + $"stage=READ attempt={attempt} generation={generation}");
            (player.Playfield ?? startingOwner).DispatchPlayerProjection(player, () =>
            {
                if (generation != drain.Generation)
                    return;
                if (attempt == 1 && player.Playfield is { } owner && CanDeliver(player, owner))
                {
                    _ = ReadAsync(player, owner, drain, generation, attempt + 1);
                    return;
                }
                StopFailedDrain(player, drain);
            });
        }
    }

    private void Deliver(Player player, Drain drain, IReadOnlyList<WorldKillXpPending> pending, int index)
    {
        if (player.Playfield is not { } playfield || !CanDeliver(player, playfield))
        {
            drain.Diagnostics.Reset();
            Finish(player, drain);
            return;
        }
        if (index == pending.Count)
        {
            drain.Diagnostics.Reset();
            // Follow a nonempty batch once to pick up awards outside the read limit. An empty
            // read parks the drain until a new encounter notification or a character entry.
            drain.Requested |= index != 0;
            Finish(player, drain);
            return;
        }

        WorldKillXpPending grant = pending[index];
        drain.Diagnostics.Observe(grant, pending.Count - index, Environment.TickCount64);
        try
        {
            IGameData gameData = playfield.GetRequiredService<IGameData>();
            var remembered = drain.Reserved.FirstOrDefault(item => item.Operation == grant.OperationId);
            WorldKillXpPlan plan = remembered?.AwardPlan(player) ?? (grant.Progression is { } progression
                ? player.RestoreWorldKillXpPlan(progression, gameData)
                : player.PlanWorldKillXp(grant.Grants, gameData, playfield.GetService<GameplaySettings>()));
            plan.RequirePersistedArmor();
            player.SaveState.BeginProgression(plan.Mutation.Stats);
            drain.InFlight = plan;
            _ = CommitAsync(player, playfield, drain, pending, index, plan);
        }
        catch (Exception error)
        {
            logger.Error(error, $"Could not plan world kill XP for character {grant.CharacterId} operation {grant.OperationId}. "
                + drain.Diagnostics.Failure(player, "PLAN", 1, Environment.TickCount64));
            StopFailedDrain(player, drain);
        }
    }

    // An unreadable queue or an invalid projection is not an empty queue. Do not
    // release later progression against an older state or acknowledge the head.
    private void StopFailedDrain(Player player, Drain drain)
    {
        drain.Requested = false;
        drain.Diagnostics.Reset();
        player.QuarantinePersistence();
        player.Session?.Close();
        Finish(player, drain);
    }

    private async Task CommitAsync(Player player, Playfield startingOwner, Drain drain,
        IReadOnlyList<WorldKillXpPending> pending, int index, WorldKillXpPlan plan)
    {
        WorldKillXpPending grant = pending[index];
        bool committed = false;
        bool reload = false;
        int attempts = 0;
        string failureStage = "COMMIT";
        while (attempts < 2)
        {
            attempts++;
            try
            {
                committed = await Task.Run(() => snapshots.CommitWorldKillXp(player, grant, plan.Mutation, dao.TryApplyWorldKillXp))
                    .ConfigureAwait(false);
                reload = !committed;
                if (!committed)
                {
                    failureStage = "HEAD_OR_LEASE_CHANGED";
                }
                else
                {
                    logger.Info($"World kill XP committed for character {grant.CharacterId} operation {grant.OperationId}. queueId={grant.QueueId}");
                }
                break;
            }
            catch (Exception error)
            {
                reload = error is DatabaseCommitOutcomeUnknownException;
                logger.Error(error, $"Could not commit world kill XP for character {grant.CharacterId} operation {grant.OperationId}. "
                    + $"queueId={grant.QueueId} attempt={attempts} unknownOutcome={reload}");
                if (reload)
                {
                    failureStage = "COMMIT_UNCERTAIN";
                    break;
                }
            }
        }

        (player.Playfield ?? startingOwner).DispatchPlayerProjection(player, () =>
        {
            Playfield owner = player.Playfield ?? startingOwner;
            try
            {
                if (reload || !committed)
                {
                    if (CanDeliver(player, owner))
                    {
                        logger.Warn(drain.Diagnostics.Failure(player, failureStage, attempts, Environment.TickCount64));
                    }
                    player.QuarantinePersistence();
                    player.Session?.Close();
                }
                else if (committed)
                {
                    player.PublishWorldKillXp(plan);
                    drain.Reserved.RemoveAll(item => item.Operation == grant.OperationId);
                    drain.PublishedInDrain = true;
                    logger.Info($"World kill XP published for character {grant.CharacterId} operation {grant.OperationId}. queueId={grant.QueueId}");
                }
            }
            catch (Exception error)
            {
                player.QuarantinePersistence();
                player.Session?.Close();
                logger.Error(error, $"Could not publish committed world kill XP for character {grant.CharacterId}. "
                    + $"operation={grant.OperationId} queueId={grant.QueueId}");
            }
            finally
            {
                drain.Diagnostics.Reset();
                drain.InFlight = null;
                player.SaveState.EndProgression(player.IsPersistenceQuarantined, action => RunDeferred(player, action));
                owner.GetService<InventoryFlushService>()?.NotifyDirty(player);
            }

            if (committed)
                owner.DispatchPlayerProjection(player, () => Deliver(player, drain, pending, index + 1));
            else
                Finish(player, drain);
        });
    }

    private void Finish(Player player, Drain drain)
    {
        drain.Active = false;
        if (drain.Requested && player.Playfield is { } playfield && CanDeliver(player, playfield))
        {
            Request(player);
            return;
        }

        if (drain.Reserved.Count == 0 || player.IsPersistenceQuarantined)
        {
            drain.PublishedInDrain = false;
            player.SaveState.EndWorldKillXpDrain(player.IsPersistenceQuarantined, action => RunDeferred(player, action));
        }
    }

    private void RunDeferred(Player player, Action action)
    {
        try { action(); }
        catch (Exception error)
        {
            logger.Error(error, $"Deferred action failed after world kill XP for character {player.Identity.Instance}.");
        }
    }

    // Only the owning playfield tick examines active heads. Never query the queue from the heartbeat.
    internal void CheckForStall(Player player)
    {
        if (!_owners.TryGetValue(player, out Drain? drain) || !drain.Diagnostics.HasHead)
            return;
        bool eligible = player.Playfield is { } owner && CanDeliver(player, owner);
        if (drain.Diagnostics.CheckStall(player, eligible, Environment.TickCount64) is { } warning)
        {
            logger.Warn(warning);
        }
    }

    private bool CanDeliver(Player player, Playfield playfield) =>
        !player.IsPersistenceQuarantined && player.Session is { State: SessionState.InPlay } session
        && ReferenceEquals(session.Player, player)
        && playfield.IsAuthoritativePlayer(player) && snapshots.OwnsLease(player.Identity.Instance);

    private sealed class Drain
    {
        public bool Active;
        public bool Requested;
        public int Generation;
        public WorldKillXpDiagnostics Diagnostics { get; } = new();
        public WorldKillXpPlan? InFlight;
        public bool PublishedInDrain;
        public List<WorldKillXpBatch> Reserved { get; } = new();
    }
}

internal enum KillXpAcceptance { Prepared, Committed, Rejected, Unknown }

internal sealed class WorldKillXpBatch(
    Character.KillXpAttribution? attribution,
    IReadOnlyDictionary<Player, WorldKillXpBatch> predecessors,
    IReadOnlyDictionary<Player, WorldKillXpPlan> inFlight)
{
    private readonly TaskCompletionSource<KillXpAcceptance> _completed =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Dictionary<Player, WorldKillXpPlan?>? _inputs;
    private Dictionary<Player, WorldKillXpPlan> _plans = new();
    private Action? _publishFeedback;
    private KillXpAcceptance _outcome = KillXpAcceptance.Prepared;

    internal Guid Operation { get; } = Guid.NewGuid();
    internal IReadOnlyList<Player> Players { get; } = attribution?.Players ?? [];
    internal bool IsDirect => attribution == null;
    internal bool HasPredecessors => predecessors.Count != 0;
    internal WorldKillXpAward[] Awards { get; private set; } = [];

    internal WorldKillXpPlan? AwardPlan(Player player) => _plans.GetValueOrDefault(player);

    internal WorldKillXpBatch(Player player, WorldKillXpPlan plan)
        : this(null, new Dictionary<Player, WorldKillXpBatch>(), new Dictionary<Player, WorldKillXpPlan>())
    {
        Players = [player];
        _plans.Add(player, plan);
        Awards = [new WorldKillXpAward(player.Identity.Instance, [], plan.Mutation)];
    }

    internal void Refresh()
    {
        if (attribution == null)
            return;
        var inputs = Players.ToDictionary(player => player, SurvivingPlan);
        if (_inputs != null && inputs.All(input => ReferenceEquals(input.Value, _inputs[input.Key])))
            return;

        var result = attribution.Plan(player => inputs[player]);
        _inputs = inputs;
        _plans = result.Awards.ToDictionary(entry => entry.Player, entry => entry.Plan);
        Awards = result.Awards.Select(entry =>
            new WorldKillXpAward(entry.Player.Identity.Instance, entry.Grants, entry.Plan.Mutation)).ToArray();
        _publishFeedback = result.PublishFeedback;

        WorldKillXpPlan? SurvivingPlan(Player player)
            => predecessors.TryGetValue(player, out WorldKillXpBatch? previous)
                ? previous.LastPlan(player) : inFlight.GetValueOrDefault(player);
    }

    private WorldKillXpPlan? LastPlan(Player player)
    {
        WorldKillXpBatch cursor = this;
        while (true)
        {
            if (cursor._outcome is KillXpAcceptance.Prepared or KillXpAcceptance.Committed
                && cursor.AwardPlan(player) is { } plan)
                return plan;
            if (!cursor.PredecessorFor(player, out WorldKillXpBatch? previous))
                return cursor.FixedPredecessorFor(player);
            cursor = previous!;
        }
    }

    private bool PredecessorFor(Player player, out WorldKillXpBatch? previous)
        => predecessors.TryGetValue(player, out previous);

    private WorldKillXpPlan? FixedPredecessorFor(Player player) => inFlight.GetValueOrDefault(player);

    internal async Task<bool> PredecessorsResolvedAsync()
    {
        foreach (WorldKillXpBatch predecessor in predecessors.Values.Distinct())
            if (await predecessor._completed.Task.ConfigureAwait(false) == KillXpAcceptance.Unknown)
                return false;
        return true;
    }

    internal void Complete(KillXpAcceptance outcome)
    {
        _outcome = outcome;
        _completed.TrySetResult(outcome);
    }

    internal void PublishFeedback() => _publishFeedback?.Invoke();
}
