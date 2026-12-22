namespace ZoneEngine_New.Core.Playfield;

using System;
using System.Collections.Generic;
using System.Linq;

using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Ai;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Network;

using Quaternion = AORebirth.Core.Vector.Quaternion;
using Vector3 = AORebirth.Core.Vector.Vector3;

public sealed partial class SpawnService
{
    sealed record QuestActor(Player Owner, StaticDynel Trigger, NpcCharacter Actor, double Lifetime)
    {
        public double Remaining = Lifetime;
    }

    sealed record Challenge(Player Owner, NpcCharacter Leader, NpcCharacter Reinforcement, Func<bool> Settle);

    readonly List<Challenge> _challenges = [];
    readonly List<QuestActor> _questActors = [];

    internal void TickObjectiveEncounters(double elapsed)
    {
        for (int i = _challenges.Count - 1; i >= 0; i--)
        {
            Challenge challenge = _challenges[i];
            Player owner = challenge.Owner;
            bool valid = ReferenceEquals(owner.Playfield, _playfield) && !owner.IsDead
                && owner.Session?.State == SessionState.InPlay
                && (challenge.Leader.IsDead || ObjectiveActorLive(challenge.Leader))
                && (challenge.Reinforcement.IsDead || ObjectiveActorLive(challenge.Reinforcement))
                && owner.GetEdgeDistanceTo(challenge.Leader) <= NpcAiRules.MaxLeashRange
                && (!challenge.Leader.IsDead || CreditedDeath(owner, challenge.Leader))
                && (!challenge.Reinforcement.IsDead || CreditedDeath(owner, challenge.Reinforcement));
            if (valid && !(challenge.Leader.IsDead && challenge.Reinforcement.IsDead && challenge.Settle()))
                continue;

            _challenges.RemoveAt(i);
            if (ObjectiveActorLive(challenge.Reinforcement))
                DespawnNpc(challenge.Reinforcement);
        }

        for (int i = _questActors.Count - 1; i >= 0; i--)
        {
            QuestActor encounter = _questActors[i];
            if (ObjectiveActorLive(encounter.Actor) && ReferenceEquals(encounter.Owner.Playfield, _playfield)
                && ReferenceEquals(encounter.Trigger.Playfield, _playfield) && (encounter.Remaining -= elapsed) > 0)
                continue;
            _questActors.RemoveAt(i);
            if (ObjectiveActorLive(encounter.Actor))
                DespawnNpc(encounter.Actor);
        }

    }

    private static bool ObjectiveSpawnEligible(ItemSpell row, Player player, StaticDynel target, int? draggedItem)
    {
        int Read(CharacterStat stat) => draggedItem.HasValue
            && stat is CharacterStat.SecondaryItemInstance or CharacterStat.SecondaryItemTemplate
                ? draggedItem.Value : player.Stats.Get(stat);
        var wearer = new RequirementSubject(Read, player.ResolveRequirement);
        return ItemTemplate.MeetsRequirements(row.Requirements, wearer, wearer,
            new RequirementSubject(stat => target.Stats.Get(stat)));
    }

    static bool CreditedDeath(Player owner, NpcCharacter defeated)
        => defeated.LethalHit.Attacker == owner.Identity
            || owner.OwnedPets.All.Any(pet => pet.Identity == defeated.LethalHit.Attacker);

    internal bool TryStartChallenge(Player owner, NpcCharacter leader, string reinforcementHash, int level, Func<bool> settle)
    {
        if (!ReferenceEquals(owner.Playfield, _playfield) || !ObjectiveActorLive(leader) || !leader.Attackable || leader.Pet != null || leader.Brain == null || !Finite(leader.Position)
            || _challenges.Any(x => ReferenceEquals(x.Leader, leader))
            || !_gameData.TryResolveMobTemplate(reinforcementHash, level, out var template)
            || template.Hash != reinforcementHash || template.UnresolvedPlaceholder || !NpcTemplateValidation.CanSpawn(template))
            return false;

        NpcCharacter? actor = null;
        bool published = false;
        try
        {
            actor = PrepareMob(template, leader.Position, out var binding, leader.Rotation, level,
                SpawnSource.Summoned, template.Hash);
            if (actor is not { Brain: not null, Attackable: true })
                return false;

            _challenges.Add(new(owner, leader, actor, settle));
            PublishMob(actor, actor.Position, binding);
            published = true;
            Engage(leader);
            Engage(actor);
            return true;
        }
        catch (Exception error)
        {
            _logger.Error(error, $"Conversation encounter activation failed for NPC {leader.Identity.Instance}.");
            return published;
        }
        finally
        {
            if (!published && actor != null)
            {
                _challenges.RemoveAll(x => ReferenceEquals(x.Reinforcement, actor));
                if (_registry.TryGet(actor.Identity, out Dynel? registered)
                    && ReferenceEquals(registered, actor))
                    DespawnNpc(actor);
            }
        }

        void Engage(NpcCharacter npc)
        {
            npc.Brain!.AddThreatFrom(owner, NpcAiRules.ProximityHate);
            npc.StartFighting(owner.Identity, 0);
        }
    }

    internal bool TrySpawnQuestActor(Player player, StaticDynel trigger, Item tool, Func<bool> settleObjective)
    {
        if (!trigger.Template.SpellList.TryGetValue(EventType.OnUseItemOn, out var rows))
            return false;
        var candidates = rows.Where(row => row.Is(FunctionType.SpawnMonster2) && ObjectiveSpawnEligible(row, player, trigger, tool.LowId))
            .Take(2).ToArray();
        return candidates is [var spawn] && TrySpawnQuestActor(player, trigger, spawn, settleObjective);
    }

    internal bool TrySpawnQuestActor(Player player, StaticDynel trigger, ItemSpell spawn, Func<bool> settleObjective)
    {
        if (_questActors.Any(x => ReferenceEquals(x.Owner, player) && ReferenceEquals(x.Trigger, trigger) && ObjectiveActorLive(x.Actor))
            || !ReferenceEquals(player.Playfield, _playfield) || !ReferenceEquals(trigger.Playfield, _playfield)
            || !Finite(player.Position) || !spawn.TryReadString(0, out string hash)
            || !spawn.TryReadInt(1, out int level) || level <= 0
            || !spawn.TryReadInt(2, out int lifetime) || lifetime <= 0
            || !_gameData.TryResolveMobTemplate(hash, level, out var template)
            || template.Hash != hash || template.UnresolvedPlaceholder || !NpcTemplateValidation.CanSpawn(template))
            return false;

        NpcCharacter? actor = null;
        bool settled = false;
        try
        {
            Quaternion heading = player.Rotation;
            if (!double.IsFinite(heading.magnitude) || heading.magnitude == 0)
                heading = new Quaternion(0, 0, 0, 1);
            actor = PrepareMob(template, player.Position, out var binding, heading, level,
                SpawnSource.Summoned, template.Hash);
            if (!Finite(actor.Position)
                || actor.Stats.GetOrZero(CharacterStat.Level) != level || !settleObjective())
                return false;

            settled = true;
            _questActors.Add(new(player, trigger, actor, lifetime));
            PublishMob(actor, actor.Position, binding);
            return true;
        }
        catch (Exception error)
        {
            _logger.Error(error, $"Quest encounter activation failed for template {trigger.Template.Id}.");
            return settled;
        }
        finally
        {
            if (!settled && actor != null && _registry.TryGet(actor.Identity, out Dynel? found)
                && ReferenceEquals(actor, found))
                DespawnNpc(actor);
        }
    }

    private bool ObjectiveActorLive(NpcCharacter actor) => !actor.IsDead && IsLive(actor);

    private static bool Finite(Vector3 position)
        => float.IsFinite(position.xf) && float.IsFinite(position.yf) && float.IsFinite(position.zf);
}
