namespace ZoneEngine_New.Core.Playfield;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using AORebirth.Interfaces.Persistence.World;

using SmokeLounge.AOtomation.Messaging.GameData;

using ZoneEngine_New.Core.Entities;

public sealed partial class SpawnService
{
    private readonly List<WorldSpawnCorpse> _recoveringWorldCorpses = new();

    internal WorldSpawnCorpse FreezeWorldCorpse(NpcCharacter npc, DateTime killedAtUtc)
    {
        DateTime publishAt = killedAtUtc.AddMilliseconds(Character.CorpseSwapDelayMilliseconds);
        string templateHash = npc.MobTemplate?.Hash ?? npc.SpawnHash
            ?? throw new InvalidOperationException("A durable world corpse requires a source template.");
        return PrepareCorpse(Identity.None, npc, publishAt, durable: true).Freeze(templateHash, publishAt);
    }

    internal void RestoreWorldCorpses(IReadOnlyList<WorldSpawnCorpse> corpses)
        => _recoveringWorldCorpses.AddRange(corpses);

    private void PublishRecoveredWorldCorpses()
    {
        if (_recoveringWorldCorpses.Count == 0)
            return;

        DateTime now = DateTime.UtcNow;
        for (int i = _recoveringWorldCorpses.Count - 1; i >= 0; i--)
        {
            WorldSpawnCorpse corpse = _recoveringWorldCorpses[i];
            if (now < corpse.Appearance.PublishAtUtc)
                continue;

            _recoveringWorldCorpses.RemoveAt(i);
            try
            {
                if (now < corpse.ExpiresAtUtc)
                    PublishWorldCorpse(corpse, announceRights: false);
                else
                    ExpireWorldCorpse(corpse.Id);
            }
            catch (Exception error)
            {
                _logger.Error(error, $"World corpse {corpse.Id} could not be restored. Its durable items were retained.");
            }
        }
    }

    private Corpse PublishWorldCorpse(WorldSpawnCorpse saved, bool announceRights)
    {
        var corpse = new Corpse(_registry.AllocateCorpseIdentity(), saved, _gameData, _playfield, _items);
        if (corpse.IsExpired)
        {
            ExpireWorldCorpse(saved.Id);
            return corpse;
        }
        if (announceRights && corpse.LootWinner != Identity.None)
            AnnounceLootRights(corpse.LootWinner);
        RegisterCorpse(corpse);
        _logger.Info($"World corpse published playfield={_playfield.Identity.Instance} durable={saved.Id} actor={corpse.Identity.Instance}.");
        return corpse;
    }

    private void ExpireWorldCorpse(int id)
        => _ = ExpireWorldCorpseAsync(id);

    private async Task ExpireWorldCorpseAsync(int id)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            var scope = new WorldSpawnScope(_playfield.ResourceId, _playfield.Identity.Instance);
            await _playfield.GetRequiredService<IWorldSpawnLifecycleDao>()
                .ExpireCorpseAsync(scope, id, DateTime.UtcNow, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            // An expired row is filtered and cleaned the next time its playfield is loaded.
            _logger.Error(error, $"World corpse {id} could not be cleaned after expiry.");
        }
    }
}
