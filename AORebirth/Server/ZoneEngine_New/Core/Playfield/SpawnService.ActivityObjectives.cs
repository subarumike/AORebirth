namespace ZoneEngine_New.Core.Playfield;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.World.Contracts;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Ai;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Knubot;
using ZoneEngine_New.Core.Quests;
using Vector3 = AORebirth.Core.Vector.Vector3;

public sealed partial class SpawnService
{
    private void MoveActor(NpcCharacter npc, QuestActivity room, int index)
    {
        var brain = npc.Brain ?? NpcBrain.Create(npc, npc.Position);
        brain.ScriptedMovementOnly = true;
        brain.ScriptMoveTo(Place(room.Path[index]), room.Run, direct: room.Kind != "Escort");
    }

    private void Launch(ActivityRun run, Player player, QuestActivity room, string hash, int start)
    {
        var origin = Place(room.Path[0]);
        if (room.Kind == "Intercept")
            origin.x += room.Waves[run.Score] / 2 - start;
        var npc = Actor(run, player, hash, origin, passive: true);
        run.Moving[npc] = 1;
        MoveActor(npc, room, 1);
    }

    private bool Advance(ActivityRun run, Player player, QuestActivity room)
    {
        if (!_playfieldManager.Quests!.SaveActivity(player, run.Assignment, run.Assignment.Progress + 1))
            return false;
        if (run.Score == room.Goal)
        {
            run.Started = false;
            foreach (var npc in run.Moving.Keys.ToArray())
                RemoveActor(run, npc);
            Announce(run.Contact, run.Policy.Success);
        }
        return true;
    }

    private void Reset(ActivityRun run, Player player, QuestActivity room)
    {
        _playfieldManager.Quests!.EndActivityTimer(player, run.Assignment, room, success: false);
        ClearActivity(run, keepContact: room.Kind != "Escort");
        if (_playfieldManager.Quests!.SaveActivity(player, run.Assignment, run.Policy.Start(room)))
        {
            PrepareContact(run, player, room);
            Announce(run.Contact, room.Failure);
        }
    }

    private void ShowTarget(ActivityRun run, Player player, QuestActivity room)
    {
        foreach (var old in run.Moving.Keys.ToArray())
            RemoveActor(run, old);
        int choice = Random.Shared.Next(room.Alternatives.Length + 1);
        string hash = Random.Shared.NextDouble() < room.Chance ? room.Target
            : choice == 0 ? room.Decoy : room.Alternatives[choice - 1];
        var spot = Place(room.Path[Random.Shared.Next(room.Path.Length)]);
        var target = Actor(run, player, hash, spot, passive: true, targetable: true, fixedLevel: room.TargetLevel);
        run.Moving[target] = 0;
        run.Delay = room.Interval;
    }

    internal void OnActivityCast(Player player, Identity target, int nanoId)
    {
        if (_run is not { Started: true, Room: { Kind: "Aim" } room } run || room.Nano != nanoId
            || !_registry.TryGet(target, out var hit) || hit is not NpcCharacter npc || !Alive(npc) || !run.Moving.ContainsKey(npc)
            || !_playfieldManager.CanReconnectToRaid(_playfield, player))
            return;
        if (!_playfieldManager.Quests!.HasActivityTimer(player, run.Assignment, room))
            return;
        if (npc.SpawnHash == room.Target)
        {
            if (Advance(run, player, room) && run.Started)
                RemoveActor(run, npc);
        }
        else if (_playfieldManager.Quests.SaveActivity(player, run.Assignment, run.Policy.Start(room)))
        {
            RemoveActor(run, npc);
            Announce(run.Contact, room.Failure);
        }
    }

    private bool SubmitPackage(ActivityRun run, Player player, QuestActivity room)
    {
        if (run.Moving.Count != 0 || run.Enemies.Any(Alive))
            return false;
        foreach (var (slot, item) in player.Inventory.Inventory.Content)
        {
            if (item.LowId != room.Item || item.HighId != room.Item || item.StackCount != 1)
                continue;
            return _playfield.GetRequiredService<InventoryActionService>().TryConsumeUsedItem(player,
                new Identity { Type = IdentityType.Inventory, Instance = slot }, item,
                () => _run == run && run.Started && run.Moving.Count == 0 && run.Assignment.IsActive,
                () => Launch(run, player, room, room.Decoy, 0));
        }
        return false;
    }

    private void TickConveyor(ActivityRun run, Player player, QuestActivity room, double elapsed)
    {
        bool sorting = room.Kind == "Intercept";
        if (sorting && run.Sent == 0 && (run.Delay -= elapsed) <= 0)
        {
            for (; run.Sent < room.Waves[run.Score]; run.Sent++)
                Launch(run, player, room, room.Target, run.Sent);
            run.Delay = room.Interval;
        }

        foreach (var (npc, end) in run.Moving.ToArray())
        {
            if (npc.IsDead)
            {
                RemoveActor(run, npc);
                continue;
            }
            var movement = npc.Brain?.ConsumeScriptMoveResult();
            if (movement is ScriptMoveResult.Stuck or ScriptMoveResult.Interrupted)
                MoveActor(npc, room, end);
            if (movement != ScriptMoveResult.Arrived)
                continue;
            if (end + 1 < room.Path.Length)
            {
                run.Moving[npc] = end + 1;
                MoveActor(npc, room, end + 1);
                continue;
            }

            RemoveActor(run, npc);
            if (sorting)
            {
                if (npc.SpawnHash == room.Target && ++run.Escapes >= room.Limit)
                {
                    Reset(run, player, room);
                    return;
                }
                if (npc.SpawnHash == room.Target && room.Warning.Length != 0)
                    Announce(run.Contact, room.Warning);
            }
            else if (Random.Shared.NextDouble() < room.Chance)
            {
                Reset(run, player, room);
                var hostile = Actor(run, player, room.Target, Place(room.Path[end]));
                run.Enemies.Add(hostile);
                hostile.Brain?.AddThreatFrom(player, 1);
                return;
            }
            else
                Advance(run, player, room);
        }

        if (sorting && run.Sent == room.Waves[run.Score] && run.Moving.Keys.All(n => n.SpawnHash != room.Target)
            && Advance(run, player, room))
            run.Sent = 0;
    }

    private void TickRescue(ActivityRun run, Player player, QuestActivity room, double elapsed)
    {
        TickTraps(player, room, elapsed);
        foreach (var prison in run.Prisons.ToArray())
        {
            if ((prison.IsDead || prison.IsInCombat
                || prison.Stats.GetOrZero(CharacterStat.Health) < prison.Stats.GetOrOne(CharacterStat.MaxHealth))
                && run.Alerted.Add(prison))
            {
                var relief = Actor(run, player, room.Enemy, prison.Position);
                relief.Brain?.AddThreatFrom(player, 1);
                run.Enemies.Add(relief);
            }
            if (!prison.IsDead)
                continue;
            run.Prisons.Remove(prison);
            Actor(run, player, room.Captive, prison.Position);
        }

        // An unfinished rescue restarts together. Never persist the prisoners without their defenders.
        if (run.Prisons.Count == 0 && run.Enemies.All(n => n.IsDead)
            && _playfieldManager.Quests!.SaveActivity(player, run.Assignment, run.Policy.Start(room) + room.Goal))
        {
            run.Started = false;
            ClearHazards();
            Announce(run.Contact, run.Policy.Success);
        }
    }

    private void TickEscort(ActivityRun run, Player player, QuestActivity room)
    {
        var guide = run.Contact!;
        if (!Alive(guide))
        {
            Reset(run, player, room);
            return;
        }
        if (run.Enemies.Any(Alive))
            return;
        if (run.Step == room.Path.Length)
        {
            guide.Attackable = false;
            Advance(run, player, room);
            return;
        }
        if (guide.Brain?.ConsumeScriptMoveResult() != ScriptMoveResult.Arrived)
        {
            if (guide.Brain?.ScriptHoldsMovement != true)
                MoveActor(guide, room, run.Step);
            return;
        }
        if (room.Ambush.Contains(run.Step))
        {
            var invader = Actor(run, player, room.Enemy, guide.Position);
            run.Enemies.Add(invader);
            invader.Brain?.AddThreatFrom(guide, 1);
        }
        run.Step++;
    }

    private void TickFinale(ActivityRun run, Player player, double elapsed)
    {
        var boss = run.Boss!;
        var final = run.Policy.Final;
        var service = _playfieldManager.Quests!;
        if (!service.GetLog(player).Quests.TryGetValue(run.Root.NextStep!, out var assignment))
            return;
        if (boss.IsDead)
        {
            ClearHazards();
            if (!assignment.IsRewardPending && assignment.State != QuestState.Completed
                && !service.FinishActivity(player, assignment))
                return;
            // The corpse and surviving reinforcements remain under normal combat/loot ownership.
            run.ExitContact = Actor(run, player, final.Contact, Place(final.Position));
            Announce(run.ExitContact, final.Victory);
            return;
        }
        TickPresents(player, final, boss, elapsed);
        if ((run.Delay -= elapsed) > 0)
            return;
        run.Delay = final.Interval;
        long hp = boss.Stats.GetOrZero(CharacterStat.Health);
        long max = boss.Stats.GetOrOne(CharacterStat.MaxHealth);
        if (hp >= max)
            run.Step = 0;
        if (!run.InFinal || run.Step >= final.Thresholds.Length || hp * 100 >= max * final.Thresholds[run.Step])
            return;
        var wave = final.Summons[run.Step++];
        var inventory = _playfield.GetRequiredService<IInventoryRepository>();
        if (wave.AttackNano > 0)
            NanoRuntime.TryApplyImmediate(boss, player, wave.AttackNano, _items, inventory, WorldItemUtcNow);
        for (int i = 0; i < wave.Count; i++)
        {
            var origin = wave.Positions is { } sites ? Place(sites[i]) : player.Position;
            var reinforcement = Actor(run, player, wave.Actor, origin, passive: wave.SelfNano > 0);
            // The summoned actor owns the countdown, area, expiry and damage after the boss dies.
            if (wave.SelfNano > 0)
                NanoRuntime.TryApplyImmediate(reinforcement, reinforcement, wave.SelfNano, _items, inventory, WorldItemUtcNow);
            else
                reinforcement.Brain?.AddThreatFrom(player, 1);
        }
    }
}
