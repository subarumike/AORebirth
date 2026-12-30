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

public sealed partial class SpawnService
{
    // The playfield owns the live actors. Only the accepted assignment owns their durable state.
    private sealed class StageRun(ActivityRun run)
    {
        internal readonly ActivityRun Run = run;
        internal readonly Dictionary<NpcCharacter, int> Slots = [];
        internal readonly HashSet<NpcCharacter> Deferred = [];
        internal readonly Dictionary<WorldItem, int> Gates = [];
        internal readonly List<HazardWave> Waves = [];
        internal readonly Dictionary<int, Buff> Effects = [];
        internal Player? Recipient;
        internal int Index = -1;
        internal NpcCharacter? Boss;
        internal double[] Timers = [];
        internal int[] Patterns = [];
        internal double Warp;
        internal (double X, double Z)? LastPull;
    }

    private StageRun? _stages;

    private bool ResolveSequence(QuestSequence sequence, Player player)
    {
        int level = sequence.ActorLevel(player.Stats.GetOrOne(CharacterStat.Level));
        foreach (var stage in sequence.Stages)
        {
            foreach (var actor in stage.Actors)
                if (!_gameData.TryResolveMobTemplate(actor.Hash,
                        actor.LevelFor(player.Stats.GetOrOne(CharacterStat.Level), level), out _))
                    return false;
            var portal = _items.CreateTemplate(stage.Portal, stage.Portal, 1);
            if (portal.Id != stage.Portal || !portal.SpellList.TryGetValue(EventType.OnUse, out var rows)
                || rows.Count != 1 || !rows[0].Is(FunctionType.Teleport) || !rows[0].TryReadInt(3, out int field)
                || (stage == sequence.Stages[^1] ? field != _gameData.GetPlayfieldMetaData(
                    _playfield.ResourceId)?.RaidInstance?.ReturnPlayfield : field != 0))
                return false;
            if (stage.WarpStun != 0 && !NanoCastFunctions.TryResolveChild(_items, stage.WarpStun, out _))
                return false;
            foreach (var form in stage.Formations)
                if (!_gameData.TryResolveMobTemplate(form.Marker, form.MarkerLevel > 0 ? form.MarkerLevel : level, out _)
                    || form.Origin is { } origin && !_gameData.TryResolveMobTemplate(origin.Marker, origin.Level, out _)
                    || form.Contact is { } contact && !ValidContact(contact)
                    || form.Damage != 0 && !NanoCastFunctions.TryResolveChild(_items, form.Damage, out _)
                    || form.Debuff != 0 && !NanoCastFunctions.TryResolveChild(_items, form.Debuff, out _))
                    return false;
        }
        return true;
    }

    private void OpenStage(StageRun state, Player player, int index)
    {
        var run = state.Run;
        var stage = run.Policy.Sequence!.Stages[index];
        ResetFormations();
        state.Index = index;
        state.Boss = null;
        state.Timers = stage.Formations.Select(f => f.Delay).ToArray();
        state.Patterns = new int[stage.Formations.Length];
        state.Warp = stage.WarpInterval;

        if (!run.Assignment.IsActive || run.Assignment.IsRewardPending)
            return;

        bool defeated = stage.BossSlot >= 0 && stage.Cleared(run.Assignment.Progress);
        SpawnStageActors(state, player, stage, defeated);
    }

    private void SpawnStageActors(StageRun state, Player player, QuestStage stage, bool afterBoss)
    {
        int ownerLevel = player.Stats.GetOrOne(CharacterStat.Level);
        int level = state.Run.Policy.Sequence!.ActorLevel(ownerLevel);
        foreach (var member in stage.Actors)
        {
            if (member.AfterBoss != afterBoss || (state.Run.Assignment.Progress & (1 << member.Slot)) != 0)
                continue;
            var actor = Actor(state.Run, player, member.Hash, Place(member.Position),
                fixedLevel: member.LevelFor(ownerLevel, level), facing: member.Facing, groundY: member.GroundY);
            actor.AwaitingObjectiveCredit = true;
            state.Slots.Add(actor, member.Slot);
            if (member.Slot == stage.BossSlot)
                state.Boss = actor;
        }
    }

    // Called only for eligible kill participants by the normal death path. A same-template
    // NPC elsewhere cannot advance a slot. Reopening the mission does not reroll cleared actors.
    internal void RecordStageKill(Player player, NpcCharacter npc)
    {
        if (_stages is not { } state || !state.Slots.TryGetValue(npc, out int slot)
            || !ReferenceEquals(player.Playfield, _playfield) || !state.Run.Assignment.IsActive)
            return;
        // Existing independent hazards keep their remaining lifetime. Clearing the boss
        // prevents further waves. Travel, death and instance teardown remove everything.
        // Some kills first drain research XP. Hold this exact participant's credit until
        // the normal persistence gate reopens. Never infer credit from a dead body alone.
        if (player.SaveState.WorldKillXpDraining)
        {
            npc.ObjectiveCreditDeferred = true;
            state.Deferred.Add(npc);
            return;
        }
        var journal = _playfieldManager.Quests!;
        var quest = state.Run.Assignment;
        if (!journal.SaveActivity(player, quest, quest.Progress | (1 << slot)))
            return;
        npc.AwaitingObjectiveCredit = false;
        state.Slots.Remove(npc);
        state.Run.Actors.Remove(npc);
        // Only issue a successor after its own encounter kill became durable. A cold reentry
        // also tests the successor's progress bit, so a previous kill never pays out twice.
        var current = state.Run.Policy.Sequence!.Stages[state.Index];
        if (slot == current.BossSlot && current.Actors.Any(member => member.AfterBoss))
            SpawnStageActors(state, player, current, afterBoss: true);
    }

    private void TickStages(Player player, ActivityRun run, QuestSequence sequence, double elapsed)
    {
        if (_stages == null)
        {
            if (!ResolveSequence(sequence, player))
            {
                _logger.Warn($"Rejected unresolved encounter in {run.Root.Hash}");
                _playfieldManager.ReturnFromSoloInstance(player);
                return;
            }
            _stages = new StageRun(run);
            OpenStage(_stages, player, 0);
        }
        var state = _stages;
        var quest = run.Assignment;
        if (state.Deferred.Count != 0)
        {
            if (player.SaveState.WorldKillXpDraining)
                return;
            foreach (var credited in state.Deferred.ToArray())
            {
                state.Deferred.Remove(credited);
                credited.ObjectiveCreditDeferred = false;
                RecordStageKill(player, credited);
            }
        }
        // An uncommitted death cannot publish loot. Recreate that slot on an ordinary
        // reentry instead of leaving the character behind a permanently locked portal.
        if (quest.IsActive && !quest.IsRewardPending && state.Slots.Keys.Any(n => n.IsDead))
        {
            ResetFormations();
            _playfieldManager.ReturnFromSoloInstance(player);
            return;
        }
        var stage = sequence.Stages[state.Index];
        if (!stage.Cleared(quest.Progress) && quest.IsActive && !quest.IsRewardPending)
        {
            if (state.Boss is { } boss && Alive(boss))
                TickFormations(player, state, stage, boss, elapsed);
            return;
        }

        if (state.Waves.Count > 0)
            TickWaves(player, state, elapsed);
        if (state.Index == sequence.Stages.Length - 1 && quest.IsActive && !quest.IsRewardPending
            && !_playfieldManager.Quests!.FinishActivity(player, quest))
            return;
        if (state.Gates.ContainsValue(state.Index))
            return;
        if (quest.State == QuestState.Completed)
            foreach (var survivor in state.Slots.Keys)
                survivor.AwaitingObjectiveCredit = false;

        if (SpawnStaticInstance(new HashInstance(stage.GateSource, [stage.Portal]), Place(stage.GatePosition),
                spawnSource: SpawnSource.QuestEncounter) is not WorldItem gate)
            throw new InvalidOperationException($"Cannot place portal {stage.Portal}.");
        gate.EncounterUse = UseStageGate;
        state.Gates.Add(gate, state.Index);
    }

    private bool UseStageGate(WorldItem gate, Player player)
    {
        if (_stages is not { } state || !state.Gates.TryGetValue(gate, out int index) || state.Index != index
            || !IsLive(player) || !IsLive(gate) || player.IsDead || player.IsPersistenceQuarantined
            || player.Session is not { State: SessionState.InPlay, IsTransferring: false }
            || !ReferenceEquals(player.Session.Player, player) || !_playfieldManager.CanReconnectToRaid(_playfield, player)
            || !gate.CanBeginUse(player))
            return false;

        var run = state.Run;
        var stages = run.Policy.Sequence!.Stages;
        if (index == stages.Length - 1 ? run.Assignment.State != QuestState.Completed
            : !run.Assignment.IsActive || !stages[index].Cleared(run.Assignment.Progress))
            return false;
        if (!gate.Template.ExecuteSpells(EventType.OnUse, player,
            _playfield.GetRequiredService<IInventoryRepository>(), _items, source: player))
            return false;
        state.Gates.Remove(gate);
        if (IsLive(gate))
            DespawnStatic(gate);
        if (index + 1 < stages.Length)
        {
            _playfield.GetRequiredService<Pets.PetService>().RejoinAfterStageGate(player);
            OpenStage(state, player, index + 1);
        }
        return true;
    }

    private void ClearStages()
    {
        if (_stages is not { } state)
            return;
        ResetFormations();
        foreach (var gate in state.Gates.Keys)
            if (IsLive(gate))
                DespawnStatic(gate);
        foreach (var pending in state.Deferred)
            pending.ObjectiveCreditDeferred = false;
        _stages = null;
    }
}
