namespace ZoneEngine_New.Core.Playfield;

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.World;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Nanos;

public sealed partial class HashSpawnSystem
{
    internal bool RequiresScheduledWorld => _encounters.Exists(point => point.WorldShield != null
        && !point.SeasonClosed && !point.LifecycleFaulted);

    private void BindScheduledEncounters()
    {
        if (_seasonalPoints.Count == 0 || _playfield.ResourceId != _playfield.Identity.Instance)
            return;

        foreach (var (hash, policy) in MonsterCombatRulesCatalog.For(_gameData.RootPath).WorldEvents)
        {
            if (policy.Playfield != _playfield.ResourceId)
                continue;

            var point = _seasonalPoints.SingleOrDefault(candidate => candidate.HashText == hash);
            if (point == null || point.Durable || !point.RespawnsAfterDeath || point.IsStatic
                || !_gameData.TryResolveMobTemplate(hash, point.MinLevel, out var source)
                || source.Hash != hash || !NpcTemplateValidation.CanSpawn(source) || source.SpawnProtection == null
                || !_playfield.GetRequiredService<IItemTemplateCatalog>().TryGet(source.SpawnProtection.NanoId, out var shield))
                throw new InvalidDataException($"Invalid world encounter '{hash}' in playfield {policy.Playfield}.");

            point.WorldShield = NanoSpell.From(shield);
            _encounters.Add(point);
        }
    }

    // Always on the playfield thread. No simulation of unrelated placements in a sleeping cell.
    internal void TickScheduledEncounters()
    {
        foreach (HashSpawnPoint point in _encounters)
        {
            if (point.WorldShield is not { } shield || point.LifecycleWritePending || point.LifecycleFaulted)
                continue;

            if (point.SeasonClosed)
            {
                // Close a live cycle. A death timer remains authoritative even while the season is closed.
                if (point.Phase is WorldSpawnPhase.PendingSuccessor or WorldSpawnPhase.ActiveSuccessor)
                    PersistEncounter(point, CreateEncounterState(point, WorldSpawnPhase.Ready));
                continue;
            }

            DateTime now = Now;
            if (point.Phase is WorldSpawnPhase.Ready or WorldSpawnPhase.Cooldown)
            {
                if (point.MemberCount != 0 || point.Phase == WorldSpawnPhase.Cooldown && now < point.NextSpawnTime)
                    continue;
                // After an outage, age an elapsed cooldown from its committed due time.
                DateTime spawned = point.Phase == WorldSpawnPhase.Cooldown ? point.NextSpawnTime : now;
                DateTime expires = spawned.AddTicks(shield.DurationCentiseconds * TimeSpan.TicksPerMillisecond * 10);
                bool protectedNow = now < expires;
                var phase = protectedNow ? WorldSpawnPhase.PendingSuccessor : WorldSpawnPhase.ActiveSuccessor;
                PersistEncounter(point, CreateEncounterState(point, phase, protectedNow ? expires : null, startCycle: true), () =>
                {
                    if (!point.SeasonClosed && TrySpawn(point) && protectedNow && Now < expires)
                        _ = BroadcastWorldNotice(shield, EventType.OnUse);
                });
                continue;
            }

            if (point.Phase == WorldSpawnPhase.PendingSuccessor && now >= point.ProtectionExpiresUtc)
            {
                if (point.MembersSnapshot().SingleOrDefault() is NpcCharacter live && !live.IsDead)
                    live.TryRemoveBuff(shield.Id, BuffRemovalReason.Expired, out _);
                PersistEncounter(point, CreateEncounterState(point, WorldSpawnPhase.ActiveSuccessor), () =>
                {
                    if (!point.SeasonClosed)
                        _ = BroadcastWorldNotice(shield, EventType.OnTerminate);
                });
            }
            else if (ShouldSpawn(point, now))
                TrySpawn(point);
        }
    }

    private async Task BroadcastWorldNotice(NanoSpell shield, EventType phase)
    {
        if (_playfield.GetService<PlayfieldManager>()?.World is not { } world)
            return;
        try
        {
            await world.AnnounceAsync(MonsterWorldEvent.Notice(shield, phase)).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            // A lost RPC reply cannot safely be retried. Never repeat a lease or mint another boss to send a notice.
            _logger.Error(error, $"World encounter announcement failed for {_playfield.ResourceId} at {phase}.");
        }
    }
}
