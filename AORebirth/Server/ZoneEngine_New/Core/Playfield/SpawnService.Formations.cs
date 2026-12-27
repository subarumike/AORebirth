namespace ZoneEngine_New.Core.Playfield;

using System;
using System.Linq;
using AORebirth.Enums;
using ZoneEngine_New.Core.GameData;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Quests;

public sealed partial class SpawnService
{
    private sealed class HazardWave(QuestFormation form, NpcCharacter[] indicators, NpcCharacter[] origins)
    {
        internal readonly QuestFormation Form = form;
        internal readonly NpcCharacter[] Indicators = indicators;
        internal NpcCharacter[] Origins = origins;
        internal WorldItem[]? Contacts;
        internal bool Inside;
        internal double Age;
        internal double Delay = form.Warning;
        internal int Remaining = form.Pulses;
    }

    private void TickFormations(Player player, StageRun state, QuestStage stage, NpcCharacter boss, double elapsed)
    {
        if (boss.IsEvading || !boss.IsInCombat && boss.Stats.GetOrZero(CharacterStat.Health)
            >= boss.Stats.GetOrOne(CharacterStat.MaxHealth))
        {
            if (state.Recipient != null)
                ResetFormations();
            return;
        }
        state.Recipient = player;
        for (int i = 0; i < stage.Formations.Length; i++)
        {
            if ((state.Timers[i] -= elapsed) > 0)
                continue;
            var form = stage.Formations[i];
            var points = form.Patterns[state.Patterns[i]];
            state.Patterns[i] = (state.Patterns[i] + 1) % form.Patterns.Length;
            state.Timers[i] = form.Interval;
            // The indicators are normal visible entities. Their snapped positions determine
            // the damage footprint as well, including on sloping floors.
            var origins = form.Origin is { } origin
                ? origin.Positions.Select(p => Actor(state.Run, player, origin.Marker, Place(p),
                    passive: true, fixedLevel: origin.Level)).ToArray()
                : Array.Empty<NpcCharacter>();
            var indicators = points.Select(p => Actor(state.Run, player, form.Marker, Place(p),
                passive: true, targetable: form.Emitter, fixedLevel: form.MarkerLevel)).ToArray();
            if (form.Emitter)
                foreach (var indicator in indicators)
                    indicator.IsHazardEmitter = true;
            state.Waves.Add(new HazardWave(form, indicators, origins));
        }

        if (stage.WarpStun > 0 && (state.Warp -= elapsed) <= 0)
        {
            state.Warp = stage.WarpInterval;
            // The caster can keep moving after a pull. Its movement alone must not
            // rearm a stun on a player who is still standing at the landing point.
            if (player.Distance3D(boss) <= stage.WarpRange && player.GetEdgeDistanceTo(boss) > 0
                && OutsidePullLanding(state.LastPull, player.Position.x, player.Position.z,
                    player.GetCollisionRadius() + boss.GetCollisionRadius()))
            {
                player.TeleportWithinPlayfield(boss.Position);
                state.LastPull = (boss.Position.x, boss.Position.z);
                ApplyStageNano(state, boss, player, stage.WarpStun);
            }
        }

        TickWaves(player, state, elapsed);
    }

    internal static bool OutsidePullLanding((double X, double Z)? landing, double x, double z, double radius)
        => landing is not { } last || (last.X - x) * (last.X - x) + (last.Z - z) * (last.Z - z) > radius * radius;

    private bool ValidContact(QuestContact contact)
    {
        var item = _items.CreateTemplate(contact.Item, contact.Item, 1);
        return item.Id == contact.Item && item.SpellList.TryGetValue(EventType.OnEnter, out var rows)
            && rows.Count == 1 && rows[0].Is(FunctionType.Hit) && Buff.IsVitalHit(rows[0]);
    }

    private void TickContact(Player player, HazardWave wave, QuestContact contact)
    {
        var form = wave.Form;
        if (wave.Age < form.Warning)
            return;
        if (wave.Age >= form.Warning + contact.Duration)
        {
            ClearContacts(wave);
            return;
        }
        wave.Contacts ??= wave.Indicators.Select(indicator =>
            SpawnStaticInstance(new HashInstance(form.Marker, [contact.Item]), indicator.Position,
                spawnSource: SpawnSource.QuestEncounter) as WorldItem
            ?? throw new InvalidOperationException($"Cannot create encounter contact {contact.Item}.")).ToArray();
        var entered = wave.Contacts.FirstOrDefault(item => IsLive(item) && player.Distance3D(item) <= form.Radius);
        if (entered == null)
            wave.Inside = false;
        else if (!wave.Inside)
            wave.Inside = entered.Template.ExecuteStaticSpell(entered.Template.SpellList[EventType.OnEnter].Single(),
                player, new SpellCriteria());
    }

    private void ClearContacts(HazardWave wave)
    {
        if (wave.Contacts == null)
            return;
        foreach (var item in wave.Contacts)
            if (IsLive(item))
                DespawnStatic(item);
        wave.Contacts = null;
    }

    private void RemoveWave(StageRun state, HazardWave wave)
    {
        ClearContacts(wave);
        foreach (var origin in wave.Origins)
            RemoveActor(state.Run, origin);
        foreach (var indicator in wave.Indicators)
            RemoveActor(state.Run, indicator);
    }

    private void TickWaves(Player player, StageRun state, double elapsed)
    {
        for (int i = state.Waves.Count - 1; i >= 0; i--)
        {
            var wave = state.Waves[i];
            var form = wave.Form;
            wave.Age += elapsed;
            if (wave.Origins.Length > 0 && wave.Age >= form.Origin!.Duration)
            {
                foreach (var origin in wave.Origins)
                    RemoveActor(state.Run, origin);
                wave.Origins = [];
            }
            if (form.Contact is { } contact)
            {
                TickContact(player, wave, contact);
                if (!player.IsDead && wave.Age < contact.Lifetime)
                    continue;
            }
            else if (form.Emitter || state.Boss is { } live && Alive(live))
            {
                if ((wave.Delay -= elapsed) > 0)
                    continue;
                // Intersecting circles in a single formation produce one hit per pulse.
                var hit = wave.Indicators.FirstOrDefault(n => Alive(n) && player.Distance3D(n) <= form.Radius);
                if (hit != null)
                {
                    var source = form.Emitter ? hit : state.Boss!;
                    ApplyStageNano(state, source, player, form.Damage);
                    if (!player.IsDead && form.Debuff != 0)
                        ApplyStageNano(state, source, player, form.Debuff);
                }
                if (!player.IsDead && --wave.Remaining > 0)
                {
                    wave.Delay = form.PulseInterval;
                    continue;
                }
            }
            if (player.IsDead)
            {
                ResetFormations();
                return;
            }
            RemoveWave(state, wave);
            state.Waves.RemoveAt(i);
        }
    }

    private void ApplyStageNano(StageRun state, NpcCharacter boss, Player player, int nano)
    {
        if (NanoRuntime.TryApplyImmediate(boss, player, nano, _items,
            _playfield.GetRequiredService<IInventoryRepository>(), WorldItemUtcNow)
            && player.TryGetBuff(nano, out var applied) && applied?.Source == boss.Identity)
            state.Effects[nano] = applied;
    }

    private void ResetFormations()
    {
        if (_stages is not { } state)
            return;
        foreach (var wave in state.Waves)
            RemoveWave(state, wave);
        state.Waves.Clear();
        if (state.Recipient is { } player && ReferenceEquals(player.Playfield, _playfield))
            foreach (var (nano, applied) in state.Effects)
                if (player.TryGetBuff(nano, out var current) && ReferenceEquals(current, applied))
                    NanoRuntime.TryStripNano(player, nano);
        state.Recipient = null;
        state.LastPull = null;
        state.Effects.Clear();
        Array.Clear(state.Timers);
        Array.Clear(state.Patterns);
        if (state.Index >= 0)
        {
            var stage = state.Run.Policy.Sequence!.Stages[state.Index];
            state.Warp = stage.WarpInterval;
            for (int i = 0; i < stage.Formations.Length; i++)
                state.Timers[i] = stage.Formations[i].Delay;
        }
    }
}
