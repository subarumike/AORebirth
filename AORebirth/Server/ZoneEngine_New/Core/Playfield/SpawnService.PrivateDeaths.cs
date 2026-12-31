namespace ZoneEngine_New.Core.Playfield;

using System;
using System.Collections.Generic;
using System.Linq;

using AORebirth.Core.Vector;
using AORebirth.Enums;
using AORebirth.World.Contracts;
using IdentityType = SmokeLounge.AOtomation.Messaging.GameData.IdentityType;

using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Network;

public sealed partial class SpawnService
{
    private sealed record DeathFieldEffect(NanoSpell Spell, (Player Player, IZoneSession? Session)[] Participants,
        bool Delayed) : EquipmentDeathEvent;

    private bool TryPublishInstanceExit(NpcCharacter source, List<ItemSpell> spells)
    {
        if (spells is not [var device, var summon] || !SingleWearerAction(summon)
            || !TryReadAbsoluteSuccessor(source, summon, out var child, out int timeExist) || timeExist != -1
            || !TryPublishDevice(device, null))
            return false;

        _equipmentDeathSpawns.Enqueue(child,
            (WorldItemUtcNow.AddMilliseconds(summon.TickInterval * 10L), _equipmentDeathSpawnOrder++));
        return true;
    }

    private bool TryPublishPrivateSequence(NpcCharacter source, List<ItemSpell> spells, PrivateDeathSequence policy)
    {
        if (!RaidPlayfieldIds.TryGetResource(_playfield.Identity.Instance, out int resource)
            || resource != _playfield.ResourceId || !_playfieldManager.HasLiveInstance(_playfield.Identity.Instance))
            return false;

        // An independently observed field effect can have a separate native program. Never
        // silently add that item to equipment or run the other events on its definition.
        if (policy.AdditionalFieldProgramId is int extra)
        {
            ItemTemplate item = _items.CreateTemplate(extra, extra, 1);
            if (item.Id != extra || !item.SpellList.TryGetValue(EventType.OnTerminate, out var additional)
                || additional is not [var field] || !field.Is(FunctionType.PlayfieldNano))
                return false;
            spells = [.. spells, field];
        }

        var participants = _registry.PlayerEntities().Where(player => !player.IsDead
            && ReferenceEquals(player.Playfield, _playfield))
            .Select(player => (player, player.Session)).ToArray();
        var pending = new List<(EquipmentDeathEvent Event, DateTime Due)>();
        var expected = policy.PlayerNanoIds.ToHashSet();
        int? held = policy.HeldRewardNanoId;
        bool foundSuccessor = false;
        ItemSpell? device = null;
        DateTime now = WorldItemUtcNow;
        foreach (var row in spells)
        {
            if (!SingleWearerAction(row))
                return false;
            DateTime due = now.AddMilliseconds(row.TickInterval * 10L);
            if (row.Is(FunctionType.PlayfieldNano))
            {
                if (row.ArgumentCount != 1 || !row.TryReadInt(0, out int id)
                    || !NanoCastFunctions.TryResolveChild(_items, id, out var child) || child == null)
                    return false;
                if (id == held)
                {
                    // The definition proves an item grant, not eligibility for it. This
                    // explicit hold must not absorb an unknown action or solve any quest.
                    if (!child.SpellList.TryGetValue(EventType.OnUse, out var uses)
                        || uses is not [var grant] || !grant.Is(FunctionType.SpawnItem))
                        return false;
                    held = null;
                    continue;
                }
                if (!expected.Remove(id) || !child.IsBuff)
                    return false;
                pending.Add((new DeathFieldEffect(child, participants, row.TickInterval != 0), due));
            }
            else if (row.Is(FunctionType.SpawnMonster2))
            {
                if (foundSuccessor || !TryReadAbsoluteSuccessor(source, row, out var successor, out _)
                    || successor.Template.Hash != policy.SuccessorHash)
                    return false;
                foundSuccessor = true;
                pending.Add((successor, due));
                foreach (var companion in policy.Companions)
                {
                    if (!TryResolveSpawn(companion.Hash, companion.Level, out var template))
                        return false;
                    var at = companion.Position;
                    pending.Add((new EquipmentDeathNpc(template, companion.Level,
                        new Vector3(at[0], at[1], at[2]), new Quaternion(), 0), due));
                }
            }
            else if (row.Is(FunctionType.SpawnItem) && device == null && policy.NativeDeviceHash != null
                && row.TryReadString(0, out string native) && native == policy.NativeDeviceHash)
                device = row;
            else
                return false;
        }

        if (expected.Count != 0 || held.HasValue || foundSuccessor != (policy.SuccessorHash != null)
            || (device != null) != (policy.ExitDeviceHash != null)
            || (device != null && !TryPublishDevice(device, policy.ExitDeviceHash)))
            return false;
        foreach (var action in pending)
            _equipmentDeathSpawns.Enqueue(action.Event, (action.Due, _equipmentDeathSpawnOrder++));
        return true;
    }

    private bool TryReadAbsoluteSuccessor(NpcCharacter source, ItemSpell row, out EquipmentDeathNpc successor,
        out int timeExist)
    {
        successor = null!;
        timeExist = 0;
        if (!row.Is(FunctionType.SpawnMonster2) || row.TickInterval == 0 || row.ArgumentCount != 3
            || row.AbsoluteSpawnPosition is not { } at || !row.TryReadString(0, out string hash)
            || string.IsNullOrWhiteSpace(hash) || hash == source.MobTemplate!.Hash
            || !row.TryReadInt(1, out int level) || level <= 0
            || !row.TryReadInt(2, out timeExist) || (timeExist != -1 && timeExist <= 0)
            || !TryResolveSpawn(hash, level, out var template))
            return false;

        // No independent expiry clock is known for finite TimeExist on this opcode.
        successor = new EquipmentDeathNpc(template, level, new Vector3(at.X, at.Y, at.Z), new Quaternion(), 0);
        return true;
    }

    private bool TryResolveSpawn(string hash, int level, out MobTemplate template)
        => _gameData.TryResolveMobTemplate(hash, level, out template)
            && template.Hash == hash && level >= template.MinLevel && level <= template.MaxLevel
            && !template.UnresolvedPlaceholder && NpcTemplateValidation.CanSpawn(template);

    private static bool SingleWearerAction(ItemSpell row) => row.Target == (int)ItemTarget.Wearer
        && row.TickCount == 1 && row.Requirements.Count == 0 && row.Metadata35 == 9;

    private bool TryPublishDevice(ItemSpell device, string? scopedHash)
    {
        if (!RaidPlayfieldIds.TryGetResource(_playfield.Identity.Instance, out int resource)
            || resource != _playfield.ResourceId || !_playfieldManager.HasLiveInstance(_playfield.Identity.Instance)
            || !SingleWearerAction(device) || device.TickInterval != 0 || !ItemUseFunctions.IsWorldItemSpawn(device)
            || !device.TryReadInt(4, out int mode) || mode != 4
            || !device.TryReadString(0, out string itemHash) || !_gameData.TryGetHashInstance(scopedHash ?? itemHash, out var instance)
            || instance.TemplateIds is not [int id] || !device.TryReadInt(1, out int quality)
            || !device.TryReadInt(2, out int minimumQuality) || minimumQuality != 0
            || !device.TryReadInt(3, out int lifetime) || lifetime > int.MaxValue / 100
            || !ItemUseFunctions.TryReadSpawnOffset(device, 5, out int x)
            || !ItemUseFunctions.TryReadSpawnOffset(device, 6, out int y)
            || !ItemUseFunctions.TryReadSpawnOffset(device, 7, out int z))
            return false;

        // Validate the fixed leaf and its whole Use program before either result becomes visible.
        ItemTemplate exit = _items.CreateTemplate(id, id, quality);
        if (exit.Id != id || exit.Quality != quality || exit.DynelType != (int)IdentityType.Terminal || IsShopItem(exit)
            || !exit.SpellList.TryGetValue(EventType.OnUse, out var uses) || uses is not [var use]
            || !SingleWearerAction(use) || !use.Is(FunctionType.Teleport) || use.TickInterval != 0
            || use.ArgumentCount != 4 || !use.TryReadInt(0, out _) || !use.TryReadInt(1, out _)
            || !use.TryReadInt(2, out _) || !use.TryReadInt(3, out int destination)
            || destination <= 0 || destination == resource || _gameData.GetPlayfieldMetaData(destination) == null)
            return false;

        if (SpawnStaticInstance(instance, new Vector3(x, y, z), level: quality, spawnSource: SpawnSource.DeathEvent,
            lifetime: TimeSpan.FromSeconds(lifetime)) is not WorldItem)
            return false;
        return true;
    }

    private void ApplyDeathFieldEffect(DeathFieldEffect effect, DateTime now)
    {
        // These are recipient self-casts, including their normal requirements and stacking.
        // Disconnect, zoning or replacement of an identity invalidates a pending recipient.
        foreach (var (player, session) in effect.Participants)
        {
            // A reconnect may reuse the registered Player. A delayed cast belongs to the original session only.
            if (effect.Delayed && (session == null || session.IsClosed || !ReferenceEquals(player.Session, session)))
                continue;
            if (player.IsDead || !ReferenceEquals(player.Playfield, _playfield)
                || !_registry.TryGet(player.Identity, out var current) || !ReferenceEquals(current, player))
                continue;
            try
            {
                if (effect.Spell.MeetsRecipientRequirements(player, player)
                    && !NanoRuntime.ApplyChild(player, player, effect.Spell, _items,
                        _playfield.GetRequiredService<IInventoryRepository>(), now))
                    _logger.Warn($"Private death nano {effect.Spell.Id} rejected for {player.Identity}.");
            }
            catch (Exception error)
            {
                _logger.Error(error, $"Private death nano {effect.Spell.Id} failed for {player.Identity}.");
            }
        }
    }
}
