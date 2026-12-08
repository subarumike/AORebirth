namespace ZoneEngine_New.Core.Characters;

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

using AORebirth.Interfaces.Persistence.Characters;

using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;

/// <summary>Drains committed world kill awards on character entry or a death-commit notification.</summary>
public sealed class WorldKillXpDelivery(ICharacterPersistenceDao dao, CharacterSnapshotService snapshots, IZoneLogger logger)
{
    private readonly ConditionalWeakTable<Player, Drain> _owners = new();

    // Called from the authentication worker, after World grants ownership and before
    // hydration reads any stat that a previous Zone may still be committing.
    internal void SynchronizeBeforeHydration(int characterId) => dao.SynchronizeWorldKillXp(characterId);

    internal void Request(Player player, bool reconnect = false)
    {
        if (player.Playfield is not { } playfield || !CanDeliver(player, playfield))
            return;

        Drain drain = _owners.GetValue(player, static _ => new Drain());
        if (reconnect && !player.SaveState.ProgressionPending)
        {
            // An in-process zoning gap can retire an old read's projection before admission.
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

    private async Task ReadAsync(Player player, Playfield startingOwner, Drain drain, int generation)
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
            logger.Error(error, $"Could not read pending world kill XP for character {player.Identity.Instance}.");
            (player.Playfield ?? startingOwner).DispatchPlayerProjection(player, () =>
            {
                if (generation == drain.Generation)
                    Finish(player, drain);
            });
        }
    }

    private void Deliver(Player player, Drain drain, IReadOnlyList<WorldKillXpPending> pending, int index)
    {
        if (player.Playfield is not { } playfield || !CanDeliver(player, playfield))
        {
            Finish(player, drain);
            return;
        }
        if (index == pending.Count)
        {
            // Follow a nonempty batch once to pick up awards outside the read limit. An empty
            // read parks the drain until a new encounter notification or a character entry.
            drain.Requested |= index != 0;
            Finish(player, drain);
            return;
        }

        WorldKillXpPending grant = pending[index];
        try
        {
            var plan = player.PlanWorldKillXp(grant.Grants, playfield.GetRequiredService<IGameData>(),
                playfield.GetService<GameplaySettings>());
            player.SaveState.BeginProgression(plan.Mutation.Stats);
            _ = CommitAsync(player, playfield, drain, pending, index, plan);
        }
        catch (Exception error)
        {
            logger.Error(error, $"Could not plan world kill XP for character {grant.CharacterId} operation {grant.OperationId}.");
            Finish(player, drain);
        }
    }

    private async Task CommitAsync(Player player, Playfield startingOwner, Drain drain,
        IReadOnlyList<WorldKillXpPending> pending, int index, WorldKillXpPlan plan)
    {
        WorldKillXpPending grant = pending[index];
        bool committed = false;
        bool reload = false;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                committed = await Task.Run(() => snapshots.CommitWorldKillXp(player, grant, plan.Mutation, dao.TryApplyWorldKillXp))
                    .ConfigureAwait(false);
                reload = !committed;
                if (committed)
                    logger.Info($"World kill XP committed for character {grant.CharacterId} operation {grant.OperationId}.");
                break;
            }
            catch (Exception error)
            {
                reload = error is DatabaseCommitOutcomeUnknownException;
                logger.Error(error, $"Could not commit world kill XP for character {grant.CharacterId} operation {grant.OperationId}.");
                if (reload)
                    break;
            }
        }

        (player.Playfield ?? startingOwner).DispatchPlayerProjection(player, () =>
        {
            Playfield owner = player.Playfield ?? startingOwner;
            try
            {
                if (reload)
                {
                    player.QuarantinePersistence();
                    player.Session?.Close();
                }
                else if (committed)
                {
                    player.PublishWorldKillXp(plan);
                    logger.Info($"World kill XP published for character {grant.CharacterId} operation {grant.OperationId}.");
                }
            }
            catch (Exception error)
            {
                player.QuarantinePersistence();
                player.Session?.Close();
                logger.Error(error, $"Could not publish committed world kill XP for character {grant.CharacterId}.");
            }
            finally
            {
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

        player.SaveState.EndWorldKillXpDrain(player.IsPersistenceQuarantined, action => RunDeferred(player, action));
    }

    private void RunDeferred(Player player, Action action)
    {
        try { action(); }
        catch (Exception error)
        {
            logger.Error(error, $"Deferred action failed after world kill XP for character {player.Identity.Instance}.");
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
    }
}
