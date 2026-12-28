namespace ZoneEngine_New.Core.Characters;

using System;
using AORebirth.Interfaces.Persistence.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;

public sealed partial class WorldKillXpDelivery
{
    // Only direct rewards that actually rescale equipped pieces reach here. Complete
    // publication on the owning tick before equipment can move or an alien share reads
    // the new level. The durable head survives a rollback, disconnect or process exit.
    internal void CommitArmorProgression(Player player, WorldKillXpPlan plan)
    {
        int id = player.Identity.Instance;
        if (plan.Owner != player.Identity || plan.Mutation.Qualities.Count == 0
            || player.SaveState.WorldKillXpDraining || player.SaveState.ProgressionPending)
            throw new InvalidOperationException("An armor reward requires its current, idle progression owner.");

        Guid operation = Guid.NewGuid();
        WorldKillXpPending? head = null;
        lock (player.PersistenceGate)
        {
            var ownsCharacter = snapshots.CaptureProgressionOwner(player, id);
            if (player.Playfield is not { } owner || !owner.IsAuthoritativePlayer(player) || !ownsCharacter())
            {
                logger.Warn($"ARMOR_XP_FAILURE stage=OWNER character={id} operation={operation} targetLevel={plan.LevelAfter}");
                return;
            }

            string stage = "ENQUEUE";
            int attempt = 0;
            try
            {
                head = Retry(() => dao.EnqueueArmorProgression(operation, id, plan.Mutation, ownsCharacter));
                stage = "ARMOR";
                plan.RequirePersistedArmor();
                stage = "COMMIT";
                if (!Retry(() => snapshots.CommitWorldKillXp(player, head, plan.Mutation, dao.TryApplyWorldKillXp, ownsCharacter)))
                    throw new InvalidOperationException("The armor reward head or character owner changed.");

                stage = "PUBLISH";
                player.PublishWorldKillXp(plan);
                player.SaveState.MarkDirty();
            }
            catch (Exception error)
            {
                // Never retry an ambiguous COMMIT or a post-commit publication. A fresh
                // owner observes either the unchanged head or the fully committed state.
                player.QuarantinePersistence();
                player.Session?.Close();
                logger.Error(error, $"ARMOR_XP_FAILURE stage={stage} character={id} operation={operation} "
                    + $"queueId={head?.QueueId} attempts={attempt} targetLevel={plan.LevelAfter}");
            }

            T Retry<T>(Func<T> execute)
            {
                attempt = 1;
                try
                {
                    return execute();
                }
                catch (Exception error) when (error is not (CharacterPersistenceCommitOutcomeUnknownException
                    or DatabaseCommitOutcomeUnknownException) && ownsCharacter())
                {
                    logger.Error(error, $"ARMOR_XP_RETRY stage={stage} character={id} operation={operation} queueId={head?.QueueId}");
                    attempt++;
                    return execute();
                }
            }
        }
    }
}
