namespace ZoneEngine_New.Core.Playfield;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Quests;
using Vector3 = AORebirth.Core.Vector.Vector3;

public sealed partial class SpawnService
{
    private sealed class PresentSlot(QuestPresent definition)
    {
        public readonly QuestPresent Definition = definition;
        public WorldItem? Item;
        public double Delay;
    }

    private PresentSlot[]? _presentSlots;
    private Buff? _deviceSignal;
    private readonly List<Vector3> _insideTraps = [];

    private void TickTraps(Player player, QuestActivity room, double elapsed)
    {
        // A static can respawn before the character steps off it. The native event
        // is OnEnter, so keep the occupied footprint until the character leaves.
        double radius = room.Radius;
        for (int i = _insideTraps.Count - 1; i >= 0; i--)
            if (player.Position.Distance2D(_insideTraps[i]) > radius)
                _insideTraps.RemoveAt(i);

        _registry.CopyDynels(_tickSnapshot);
        foreach (var dynel in _tickSnapshot)
        {
            if (player.IsDead)
                break;
            if (dynel is not WorldItem { SpawnSource: SpawnSource.HashSpawn } trap
                || trap.LowId != room.Trap || !IsLive(trap) || player.Distance3D(trap) > radius
                || _insideTraps.Exists(p => p.Distance2D(trap.Position) <= radius)
                || !trap.Template.SpellList.TryGetValue(EventType.OnEnter, out var rows))
                continue;

            // Execute the player-facing cast only. The owner's TimeExist=0 is
            // a despawn, never a write to the entering character's stats.
            var cast = rows.Find(row => row.Is(FunctionType.CastNano) && row.TryReadInt(0, out int id) && id == room.Nano);
            if (cast == null || !trap.Template.ExecuteStaticSpell(cast, player, new SpellCriteria()))
                continue;
            _insideTraps.Add(trap.Position);
            _playfield.GetRequiredService<HashSpawnSystem>().TryDespawnStaticAsDeath(trap);
        }
    }

    private void TickPresents(Player player, QuestFinale final, NpcCharacter boss, double elapsed)
    {
        // The area's child nano must have landed on this actor. A miss,
        // resistance, cancellation or an earlier encounter cannot fire the signal.
        if (_deviceSignal is { } signal)
        {
            var now = WorldItemUtcNow;
            if (signal.IsExpired(now))
            {
                _deviceSignal = null;
                if (signal.Source == player.Identity && signal.TerminateSpells.Any(row =>
                    row.Is(FunctionType.NpcSayRobotSpeech) && ItemTemplate.MeetsRequirements(
                        row.Requirements, stat => boss.Stats.GetOrZero(stat))))
                    NanoRuntime.TryApplyImmediate(player, boss, final.Reaction, _items,
                        _playfield.GetRequiredService<IInventoryRepository>(), now);
            }
            else if (!boss.TryGetBuff(final.Device, out var active) || active != signal)
                _deviceSignal = null;
        }

        _presentSlots ??= final.Presents.Select(p => new PresentSlot(p)).ToArray();
        foreach (var slot in _presentSlots)
        {
            if (slot.Item != null && IsLive(slot.Item))
                continue;
            slot.Delay -= elapsed;
            if (slot.Delay > 0)
                continue;
            var point = slot.Definition;
            if (SpawnStaticInstance(new HashInstance(final.Key, [point.Id]), Place(point.Position),
                spawnSource: SpawnSource.QuestEncounter) is not WorldItem item)
                throw new InvalidOperationException($"Unavailable encounter item {point.Id}.");
            item.EncounterUse = UseEncounterItem;
            slot.Item = item;
        }
    }

    private bool UseEncounterItem(WorldItem item, Player player)
    {
        if (_run is not { InFinal: true, Boss: { } boss, ExitContact: null } run
            || !Alive(boss) || !IsLive(item) || !IsLive(player) || player.IsDead || player.IsPersistenceQuarantined
            || player.Session is not { State: SessionState.InPlay, IsTransferring: false }
            || !ReferenceEquals(player.Session.Player, player)
            || !_playfieldManager.CanReconnectToRaid(_playfield, player)
            || !item.CanBeginUse(player) || _presentSlots?.FirstOrDefault(s => s.Item == item) is not { } slot
            || !_playfieldManager.Quests!.GetLog(player).Quests.TryGetValue(run.Root.NextStep!, out var stage)
            || !stage.IsActive || stage.IsRewardPending || stage.ExpiresAtUtc <= WorldItemUtcNow)
            return false;

        var final = run.Policy.Final;
        boss.TryGetBuff(final.Device, out var previous);
        // Execute the catalog's entire use program once. This preserves the one
        // shared Rnd/LastRnd draw, native healing, area eligibility and text.
        if (!item.Template.ExecuteSpells(EventType.OnUse, player,
                _playfield.GetRequiredService<IInventoryRepository>(), _items, source: player))
            return false;
        if (boss.TryGetBuff(final.Device, out var applied) && applied != previous && applied?.Source == player.Identity)
            _deviceSignal = applied;

        slot.Item = null;
        slot.Delay = final.Renew;
        DespawnStatic(item);
        return true;
    }

    private void ClearHazards()
    {
        _insideTraps.Clear();
        _deviceSignal = null;
        if (_presentSlots == null)
            return;
        foreach (var slot in _presentSlots)
            if (slot.Item is { } item && IsLive(item))
                DespawnStatic(item);
        _presentSlots = null;
    }
}
