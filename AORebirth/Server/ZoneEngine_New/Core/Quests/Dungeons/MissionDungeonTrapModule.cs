namespace ZoneEngine_New.Core.Quests.Dungeons;

using System;
using System.IO;
using System.Linq;

using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;

public interface IMissionDungeonTrapModule
{
    MissionChestTrapSnapshot? Freeze(MissionChestTrapResource? resource, Func<int> allocateIdentity, IItemBuilder items);

    Action<Player>? Register(QuestDungeonPlayfield world, Chest parent, MissionChestTrapSnapshot trap,
        Func<MissionContainerTransition> claimTrigger);
}

/// <summary>Projects an explicitly authored, sealed chest attachment. No parentless or implicit trap placement.</summary>
public sealed class MissionDungeonTrapModule : IMissionDungeonTrapModule
{
    public MissionChestTrapSnapshot? Freeze(MissionChestTrapResource? resource, Func<int> allocateIdentity, IItemBuilder items)
    {
        if (resource == null)
            return null;

        ResolveEffect(resource, items);
        var snapshot = new MissionChestTrapSnapshot(MissionChestTrapSnapshot.CurrentVersion, allocateIdentity(), resource)
        {
            TriggerOperation = Guid.Empty
        };
        if (!snapshot.IsValid)
            throw new InvalidDataException("An authored chest trap could not be frozen.");
        return snapshot;
    }

    public Action<Player>? Register(QuestDungeonPlayfield world, Chest parent, MissionChestTrapSnapshot trap,
        Func<MissionContainerTransition> claimTrigger)
    {
        ArgumentNullException.ThrowIfNull(claimTrigger);
        var registry = world.GetRequiredService<DynelRegistry>();
        if (!trap.IsValid || parent.Identity.Type != IdentityType.Container || !ReferenceEquals(parent.Playfield, world)
            || !registry.TryGet(parent.Identity, out Dynel? registered) || !ReferenceEquals(registered, parent))
            throw new InvalidDataException("A frozen mission trap requires its exact registered chest parent.");

        NanoSpell? effect = trap.Triggered ? null : ResolveEffect(trap.Resource, world.GetRequiredService<IItemBuilder>());
        var locality = world.GetRequiredService<PlayfieldLocality>();
        var entity = new AttachedTrap(world, parent, trap, effect, claimTrigger, registry, locality);
        if (!registry.TryRegister(entity))
            throw new InvalidDataException("A frozen mission trap identity is already registered.");

        try { locality.RegisterDynel(entity); }
        catch
        {
            try { locality.UnregisterDynel(entity); }
            finally { registry.UnregisterExact(entity); }
            throw;
        }
        return effect == null ? null : entity.AfterOpen;
    }

    static NanoSpell ResolveEffect(MissionChestTrapResource resource, IItemBuilder items)
    {
        if (!resource.IsValid)
            throw new InvalidDataException("The authored chest trap resource is incomplete.");

        ItemTemplate trapTemplate = items.CreateTemplate(resource.TemplateId, resource.TemplateId, quality: 1);
        ItemTemplate effectSource = resource.EffectSourceTemplateId == resource.TemplateId ? trapTemplate
            : items.CreateTemplate(resource.EffectSourceTemplateId, resource.EffectSourceTemplateId, quality: 1);
        if (trapTemplate.Id != resource.TemplateId || trapTemplate.DynelType != (int)IdentityType.Trap
            || effectSource.Id != resource.EffectSourceTemplateId || effectSource.DynelType != (int)IdentityType.Trap
            || !effectSource.SpellList.TryGetValue(EventType.OnUse, out var resourceActivation)
            || resourceActivation.Count(function => function.Is(FunctionType.CastNano)
                && function.TryReadInt(0, out int nano) && nano == resource.EffectNanoId) != 1)
            throw new InvalidDataException("The authored trap does not reference its frozen effect program.");

        ItemTemplate template = items.CreateTemplate(resource.EffectNanoId, resource.EffectNanoId, quality: 1);
        NanoSpell spell = NanoSpell.From(template);
        if (template.Id != resource.EffectNanoId || !spell.IsBuff
            || spell.DurationCentiseconds != resource.EffectDurationCentiseconds
            || !spell.SpellList.TryGetValue(EventType.OnUse, out var use)
            || spell.SpellList.Any(program => program.Key != EventType.OnUse && program.Value.Count != 0))
            throw new InvalidDataException("The frozen chest trap nano program is unavailable or changed.");

        bool verified = false;
        foreach (ItemSpell function in use)
        {
            if (function.TickInterval != 0 || function.TickCount > 1 || function.Requirements.Count != 0)
                throw new InvalidDataException("The frozen chest trap has an unsupported timed or conditional effect.");
            // The authored TauntNPC spell is preserved by the resource. Its server behavior remains unresolved.
            if (function.Is(FunctionType.TauntNpc))
                continue;
            if (verified || !function.Is(FunctionType.Skill) || function.Target != (int)ItemTarget.Target
                || !function.TryReadInt(0, out int stat) || stat != (int)CharacterStat.AMSModifier
                || !function.TryReadInt(1, out int modifier) || modifier != resource.EffectAmsModifier)
                throw new InvalidDataException("The frozen chest trap has an unsupported effect.");
            verified = true;
        }
        if (!verified)
            throw new InvalidDataException("The frozen chest trap has no supported passive effect.");
        return spell;
    }

    sealed class AttachedTrap : Dynel
    {
        readonly QuestDungeonPlayfield _world;
        readonly Chest _parent;
        readonly MissionChestTrapResource _resource;
        readonly NanoSpell? _effect;
        readonly Func<MissionContainerTransition> _claim;
        readonly DynelRegistry _registry;
        readonly PlayfieldLocality _locality;
        bool _spent;

        public AttachedTrap(QuestDungeonPlayfield world, Chest parent, MissionChestTrapSnapshot trap,
            NanoSpell? effect, Func<MissionContainerTransition> claim, DynelRegistry registry, PlayfieldLocality locality)
            : base(new Identity { Type = IdentityType.Trap, Instance = trap.Instance })
        {
            _world = world;
            _parent = parent;
            _resource = trap.Resource;
            _effect = effect;
            _claim = claim;
            _registry = registry;
            _locality = locality;
            _spent = trap.Triggered;
            Playfield = world;
            Position = parent.Position;
            Rotation = parent.Rotation;
            SpawnSource = SpawnSource.ContentPlacement;
        }

        internal override Dynel VisibilityParent => _parent;

        public override double GetCollisionRadius() => 0;

        public override MessageBody BuildSpawnMessage() => new TrapItemFullUpdateMessage
        {
            Identity = Identity,
            Unknown = _resource.PassOn,
            Parent = _parent.Identity,
            PlayfieldId = _world.ClientPlayfieldId,
            NeutralIdentity = IdentityOf(_resource.NeutralType, _resource.NeutralInstance),
            HeaderStatBytes = _resource.HeaderStatBytes,
            Stats = _resource.Stats.Select(stat => new GameTuple<CharacterStat, uint>
                { Value1 = (CharacterStat)stat.StatId, Value2 = stat.Value }).ToArray(),
            Raw74 = _resource.Raw74,
            Identity78 = IdentityOf(_resource.Identity78Type, _resource.Identity78Instance),
            Identity80 = IdentityOf(_resource.Identity80Type, _resource.Identity80Instance),
            TrapFlags = (byte)(_spent ? _resource.TrapFlags & ~MissionChestTrapResource.Enabled : _resource.TrapFlags)
        };

        static Identity IdentityOf(int type, int instance) => new() { Type = (IdentityType)type, Instance = instance };

        public void AfterOpen(Player actor)
        {
            if (_spent || actor.Session is not { } session)
                return;

            // The owning tick handles the deferred activation after contents and the ordinary Use acknowledgement.
            _world.PostAction(() => Trigger(actor, session));
        }

        void Trigger(Player actor, IZoneSession session)
        {
            if (_spent || _effect == null || _world.IsDisposed || actor.IsDead || actor.IsPersistenceQuarantined
                || !ReferenceEquals(actor.Playfield, _world) || !ReferenceEquals(actor.Session, session)
                || session.State != SessionState.InPlay || !ReferenceEquals(session.Player, actor)
                || _parent.AccessValidator?.Invoke(actor) == false
                || !_registry.TryGet(_parent.Identity, out Dynel? registeredParent) || !ReferenceEquals(registeredParent, _parent)
                || !_registry.TryGet(Identity, out Dynel? registeredTrap) || !ReferenceEquals(registeredTrap, this)
                || !_locality.IsVisibleTo(this, actor))
                return;

            BuffApplyDecision canLand = BuffApplyRules.Evaluate(_effect, actor.Buffs, actor.BuffNcuCapacity, out _);
            if (canLand is not (BuffApplyDecision.Apply or BuffApplyDecision.Replace))
                return;

            try
            {
                MissionContainerTransition result = _claim();
                if (result is MissionContainerTransition.Applied or MissionContainerTransition.AlreadyApplied)
                    _spent = true;
                if (result != MissionContainerTransition.Applied)
                    return;

                if (!NanoRuntime.TryApplyEnvironmentalPassiveBuff(Identity, actor, _effect, DateTime.UtcNow,
                        () => _locality.Announce(this, ActionMessage.TrapTriggered(Identity, actor.Identity), includeSelf: true)))
                    _world.GetService<IZoneLogger>()?.Warn($"Committed mission chest trap could not land: {Identity}");
            }
            catch (Exception exception)
            {
                _world.GetService<IZoneLogger>()?.Error(exception,
                    $"Mission chest trap activation could not complete: {Identity}");
            }
        }
    }
}
