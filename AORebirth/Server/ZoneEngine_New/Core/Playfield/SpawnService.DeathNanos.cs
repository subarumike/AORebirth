namespace ZoneEngine_New.Core.Playfield;

using System;
using System.Linq;

using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;

using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;

public sealed partial class SpawnService
{
    private SpawnNanoBinding[]? _spawnNanos;

    // Resolve the whole native chain before the holder is registered. The one admitted
    // NCU entry owns this life, independent of the original placement's respawn policy.
    private void BindSpawnNanos(NpcCharacter npc)
    {
        if (npc.SpawnSource != SpawnSource.HashSpawn || _playfield.ResourceId <= 0)
            return;

        var rows = _spawnNanos ??= _gameData.GetPlayfieldNpcs(_playfield.ResourceId).SpawnNanos;
        if (rows.Length == 0 || rows.FirstOrDefault(row => row.SourceHash == npc.SpawnHash) is not { } binding)
            return;

        if (npc.MobTemplate?.Hash != binding.SourceHash || npc.Stats.GetOrZero(CharacterStat.Level) != binding.Level)
            throw new InvalidOperationException($"Invalid spawn nano owner {binding.SourceHash}.");

        if (binding.RefreshId > 0)
            ApplySpawnLoop(npc, binding.RefreshId);
        if (binding.HolderId == 0)
            return;

        if (!NanoCastFunctions.TryResolveChild(_items, binding.HolderId, out var holder) || holder == null
            || !holder.SpellList.TryGetValue(EventType.OnTerminate, out var end)
            || end is not [{ DeathSummon: { } program } row] || program.HolderId != holder.Id
            || !row.TryReadString(0, out string hash) || !row.TryReadInt(1, out int level)
            || hash == binding.SourceHash || !holder.MeetsRecipientRequirements(npc, npc))
            throw new InvalidOperationException($"Invalid death nano {binding.HolderId} for {binding.SourceHash}.");

        Action<NpcCharacter> effect;
        if (program.DeviceId > 0)
        {
            if (!_gameData.TryGetHashInstance(hash, out var item) || item.TemplateIds is not [int id]
                || id != program.DeviceId || !row.TryReadInt(3, out int lifetime))
                throw new InvalidOperationException($"Invalid death device {hash} for {binding.SourceHash}.");
            effect = owner =>
            {
                if (SpawnStaticInstance(item, owner.Position, level: level, spawnSource: SpawnSource.DeathEvent,
                    lifetime: TimeSpan.FromSeconds(lifetime)) is not WorldItem)
                    throw new InvalidOperationException($"Could not publish death device {hash}.");
            };
        }
        else
        {
            if (!TryResolveSpawn(hash, level, out var template)
                || !NanoCastFunctions.TryResolveChild(_items, program.SuccessorCastId, out var cast) || cast == null)
                throw new InvalidOperationException($"Invalid successor {hash} for {binding.SourceHash}.");
            effect = owner =>
            {
                var child = PrepareMob(template, owner.Position, out var shop, owner.Rotation, level,
                    SpawnSource.DeathEvent, hash, atCorpse: true);
                child.PendingSpawnCast = cast;
                PublishMob(child, child.Position, shop);
            };
        }

        if (!NanoRuntime.ApplyChild(npc, npc, holder, _items, _playfield.GetRequiredService<IInventoryRepository>(),
                DateTime.UtcNow) || !npc.TryGetBuff(holder.Id, out var buff) || buff == null || buff.Source != npc.Identity)
            throw new InvalidOperationException($"Could not arm {binding.SourceHash} with {holder.Id}.");

        buff.DeathEffect = owner =>
        {
            if (owner.IsDead && !_playfield.IsDisposed && ReferenceEquals(owner.Playfield, _playfield)
                && _registry.TryGet(owner.Identity, out var current) && ReferenceEquals(owner, current))
                effect(owner);
        };
    }

    // The native program owns duration, conditional children and reapplication.
    // Only admit the verified timed self-cast shape, never a synchronous loop.
    private void ApplySpawnLoop(NpcCharacter npc, int id)
    {
        if (!NanoCastFunctions.TryResolveChild(_items, id, out var loop)
            || loop is not { IsBuff: true, DurationCentiseconds: > 0 }
            || !loop.SpellList.TryGetValue(EventType.OnTerminate, out var end)
            || end.Count == 0 || !end[^1].Is(FunctionType.CastNano)
            || !SingleWearerAction(end[^1]) || end[^1].TickInterval != 0
            || !end[^1].TryReadInt(0, out int repeat) || repeat != id
            || !loop.MeetsRecipientRequirements(npc, npc)
            || !NanoRuntime.ApplyChild(npc, npc, loop, _items, _playfield.GetRequiredService<IInventoryRepository>(),
                DateTime.UtcNow))
            throw new InvalidOperationException($"Invalid self-refreshing program {id} for {npc.SpawnHash}.");
    }
}
