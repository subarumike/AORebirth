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
using ZoneEngine_New.Core.Knubot;
using ZoneEngine_New.Core.Quests;
using Vector3 = AORebirth.Core.Vector.Vector3;

public sealed partial class SpawnService
{
    // One run belongs to the private playfield. The journal owns earned progress and deadlines.
    private sealed class ActivityRun(QuestTemplate root, PlayerQuest assignment)
    {
        internal readonly QuestTemplate Root = root;
        internal PlayerQuest Assignment = assignment;
        internal QuestInstance Policy => Root.Instance!;
        internal QuestActivity? Room = root.Instance!.Selected(assignment.Progress);
        internal int Score => Room == null ? 0 : Assignment.Progress - Policy.Start(Room);
        internal bool Started;
        internal bool InFinal;
        internal NpcCharacter? Contact, Boss, ExitContact;
        internal readonly List<NpcCharacter> Actors = [];
        internal readonly List<NpcCharacter> Enemies = [];
        internal readonly Dictionary<NpcCharacter, int> Moving = [];
        internal readonly HashSet<NpcCharacter> Prisons = [];
        internal readonly HashSet<NpcCharacter> Alerted = [];
        internal int Step, Sent, Escapes;
        internal double Delay;
    }

    private ActivityRun? _run;
    private QuestTemplate? _privateQuest;
    private bool _checkedActivities;

    private static Vector3 Place(float[] p) => new(p[0], p[1], p[2]);

    private QuestTemplate? ActiveInstance()
    {
        if (!_checkedActivities)
        {
            if (RaidPlayfieldIds.TryGetResource(_playfield.Identity.Instance, out int resource)
                && _gameData.GetPlayfieldMetaData(resource)?.RaidInstance?.SoloOnly == true)
                _privateQuest = _playfieldManager.Quests?.InstanceFor(resource);
            _checkedActivities = true;
        }
        return _privateQuest;
    }

    private ActivityRun? RunFor(Player player, QuestTemplate root)
    {
        var service = _playfieldManager.Quests!;
        var log = service.GetLog(player).Quests;
        if (!log.TryGetValue(root.Hash, out var assignment) || assignment.Source != QuestSource.Template
            || !(assignment.IsActive || assignment.State == QuestState.Completed))
            return null;
        if (root.Instance!.Sequence == null && !assignment.IsActive && (!log.TryGetValue(root.NextStep!, out var next)
            || next.AssignedAtUtc < assignment.AssignedAtUtc || !(next.IsActive || next.State == QuestState.Completed)))
            return null;
        if (_run?.Assignment.AssignedAtUtc != assignment.AssignedAtUtc)
        {
            if (_run != null)
                ClearActivity(_run);
            _run = new ActivityRun(root, assignment);
            if (root.Instance.Sequence == null && assignment.State == QuestState.Completed && log.TryGetValue(root.NextStep!, out var follow)
                && follow.IsActive && !follow.IsRewardPending && follow.Progress > 0
                && follow.Progress <= _run.Policy.Rooms.Length)
                _run.Room = _run.Policy.Rooms[follow.Progress - 1];
        }
        else if (_run.Assignment != assignment)
        {
            _run.Assignment = assignment;
            if (assignment.IsActive && !assignment.IsRewardPending)
                _run.Room = _run.Policy.Selected(assignment.Progress);
        }
        return _run;
    }

    internal bool Act(Player player, NpcCharacter contact, KnubotActivity command)
    {
        if (ActiveInstance() != command.Root || !_playfieldManager.CanReconnectToRaid(_playfield, player)
            || player.IsPersistenceQuarantined || !ReferenceEquals(player.Playfield, _playfield)
            || !ReferenceEquals(contact.Playfield, _playfield) || contact.SpawnHash != command.Owner
            || player.IsDead || contact.IsDead || RunFor(player, command.Root) is not { } run)
            return false;
        var policy = run.Policy;
        var service = _playfieldManager.Quests!;
        bool paid = run.Assignment.State == QuestState.Completed;
        switch (command.Operation)
        {
            case "select":
                if (command.Key == policy.Final.Key)
                {
                    if (!paid || !service.GetLog(player).Quests.TryGetValue(run.Root.NextStep!, out var finale)
                        || !finale.IsActive || finale.IsRewardPending)
                        return false;
                    run.InFinal = true;
                    player.TeleportWithinPlayfield(Place(policy.Final.Landing));
                    if (run.Boss == null)
                    {
                        run.Boss = Actor(run, player, policy.Final.Boss, Place(policy.Final.Spawn));
                        run.Delay = policy.Final.Interval;
                        run.Step = 0;
                        TickPresents(player, policy.Final, run.Boss, 0);
                    }
                    return true;
                }
                if (run.Room == null)
                {
                    var choice = policy.Rooms.SingleOrDefault(r => r.Key == command.Key);
                    if (choice == null || run.Assignment.Progress != 0
                        || !service.SaveActivity(player, run.Assignment, policy.Start(choice)))
                        return false;
                    run.Room = choice;
                }
                if (run.Room.Key != command.Key)
                    return false;
                run.InFinal = false;
                player.TeleportWithinPlayfield(Place(run.Room.Landing));
                PrepareContact(run, player, run.Room);
                return true;
            case "return":
                if (!paid || run.ExitContact != null || run.Boss?.IsDead == true)
                    return false;
                run.InFinal = false;
                player.TeleportWithinPlayfield(Place(policy.Lobby));
                return true;
            case "leave":
                return run.ExitContact == contact && _playfieldManager.ReturnFromSoloInstance(player);
        }

        if (run.Room is { Placed: true } placed && placed.Contact == contact.SpawnHash && run.Contact == null)
            run.Contact = contact;
        if (run.Assignment.IsRewardPending || run.Room is not { } activity || run.InFinal
            || command.Key != activity.Key || run.Contact != contact)
            return false;
        if (paid)
            return command.Operation == "finish";
        if (command.Operation == "finish")
        {
            if (run.Score != activity.Goal || !service.HasActivityTimer(player, run.Assignment, activity)
                || !service.FinishActivity(player, run.Assignment))
                return false;
            service.EndActivityTimer(player, run.Assignment, activity, success: true);
            return true;
        }
        if (run.Score >= activity.Goal)
            return false;
        if (command.Operation == "submit")
            return activity.Kind == "Deliver" && run.Started && SubmitPackage(run, player, activity);
        if (command.Operation != "start" || run.Started || activity.Kind == "Deliver" && run.Enemies.Any(Alive))
            return false;

        if (!service.HasActivityTimer(player, run.Assignment, activity))
        {
            if (run.Score != 0 && !service.SaveActivity(player, run.Assignment, policy.Start(activity)))
                return false;
            if (!service.TryAssignTemplate(player, activity.Timer, out _))
                return false;
        }
        run.Started = true;
        run.Step = run.Sent = run.Escapes = 0;
        run.Delay = 0;
        switch (activity.Kind)
        {
            case "Aim":
                ShowTarget(run, player, activity);
                break;
            case "Rescue":
                foreach (var at in activity.Path.Skip(run.Score))
                    run.Prisons.Add(Actor(run, player, activity.Target, Place(at), passive: true));
                break;
            case "Escort":
                contact.Attackable = true;
                MoveActor(contact, activity, 0);
                break;
        }
        return true;
    }

    private void PrepareContact(ActivityRun run, Player player, QuestActivity room)
    {
        if (run.Contact != null && Alive(run.Contact))
            return;

        if (room.Placed)
            run.Contact = _registry.Dynels().OfType<NpcCharacter>().FirstOrDefault(npc => npc.SpawnHash == room.Contact);
        else
        {
            bool arrived = room.Kind == "Escort"
                && (run.Assignment.State == QuestState.Completed || run.Score == room.Goal);
            run.Contact = Actor(run, player, room.Contact, Place(arrived ? room.Path[^1] : room.Position));
            if (room.Kind == "Escort" && !arrived)
                run.Enemies.Add(Actor(run, player, room.Enemy, Place(room.Patrol)));
        }
    }

    private NpcCharacter Actor(ActivityRun run, Player owner, string hash, Vector3 position, bool passive = false,
        bool targetable = false, int fixedLevel = 0, int? facing = null, float? groundY = null)
    {
        int ownerLevel = owner.Stats.GetOrOne(CharacterStat.Level);
        int level = fixedLevel > 0 ? fixedLevel : run.Policy.Sequence?.ActorLevel(ownerLevel) ?? ownerLevel;
        if (!_gameData.TryResolveMobTemplate(hash, level, out var template))
            throw new InvalidOperationException($"Unresolved activity actor {hash} at level {level}.");
        var npc = SpawnMob(template, position, heading: facing is int angle ? SpawnHeading.FromFacingDegrees(angle) : null,
            level: level, spawnSource: SpawnSource.QuestEncounter,
            spawnHash: hash, attachDefaultBrain: !passive,
            configure: targetable || groundY.HasValue ? Prepare : null);

        void Prepare(NpcCharacter spawned)
        {
            if (targetable)
                spawned.Attackable = true;
            // Some stacked rooms have only their lower floor in the packed navigation mesh.
            // Correct the authored elevation before publication and AI home selection.
            if (groundY is float y)
                spawned.Position = new Vector3(position.x, y, position.z);
        }
        run.Actors.Add(npc);
        return npc;
    }

    private bool Alive(NpcCharacter npc) => !npc.IsDead && ReferenceEquals(npc.Playfield, _playfield);

    private void RemoveActor(ActivityRun run, NpcCharacter actor)
    {
        run.Moving.Remove(actor);
        run.Actors.Remove(actor);
        if (Alive(actor))
            DespawnNpc(actor);
    }

    private void ClearActivity(ActivityRun run, bool keepContact = false)
    {
        ClearStages();
        foreach (var actor in run.Actors.ToArray())
            if (!keepContact || actor != run.Contact)
                RemoveActor(run, actor);
        run.Moving.Clear();
        run.Enemies.Clear();
        run.Prisons.Clear();
        run.Alerted.Clear();
        run.Started = false;
        ClearHazards();
    }

    private void Announce(NpcCharacter? actor, string text)
    {
        if (actor != null)
            _playfield.GetService<Chat.VicinityChatRelay>()?.Speak(actor, text);
    }

    private void TickInstanceActivities(double elapsed)
    {
        if (ActiveInstance() is not { } root || _playfield.IsDisposed)
            return;
        var player = _registry.PlayerEntities().FirstOrDefault();
        if (player == null || player.Session is not { IsTransferring: false } || player.IsDead)
        {
            if (_stages != null)
                ResetFormations();
            return;
        }
        var service = _playfieldManager.Quests!;
        if (!service.IsInstanceOpen(root.Instance!, _playfieldManager.Gameplay!)
            || RunFor(player, root) is not { } run)
        {
            if (_run != null)
            {
                ClearActivity(_run);
                _run = null;
            }
            _playfieldManager.ReturnFromSoloInstance(player);
            return;
        }
        if (run.Policy.Sequence is { } sequence)
        {
            TickStages(player, run, sequence, elapsed);
            return;
        }
        if (run.Boss != null && run.ExitContact == null)
            TickFinale(run, player, elapsed);
        if (run.Room is not { } room || !run.Assignment.IsActive || run.Assignment.IsRewardPending)
            return;
        if ((run.Started || run.Score > 0) && !service.HasActivityTimer(player, run.Assignment, room))
        {
            Reset(run, player, room);
            return;
        }
        if (!run.Started)
            return;
        if (room.Kind == "Aim")
        {
            if ((run.Delay -= elapsed) <= 0)
                ShowTarget(run, player, room);
        }
        else if (room.Kind == "Rescue")
            TickRescue(run, player, room, elapsed);
        else if (room.Kind == "Escort")
            TickEscort(run, player, room);
        else
            TickConveyor(run, player, room, elapsed);
    }
}
