namespace ZoneEngine_New.Core.Missions;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.Interfaces.Persistence.Missions;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;

/// <summary>
/// Editable prop placements and action bindings using the existing owner and DAO boundaries.
/// </summary>
internal sealed class QuestPropService(Playfield playfield, DynelRegistry registry,
    PlayfieldLocality locality, IItemTemplateCatalog catalog, AuthoredQuestService quests)
{
    internal IReadOnlyList<QuestPropDefinition> Definitions => quests?.Content.Props.Where(x => x.Playfield == playfield.Identity.Instance).ToArray() ?? [];
    static Identity PropIdentity(QuestPropDefinition definition) => new() { Type = IdentityType.Terminal, Instance = definition.Instance };
    readonly Dictionary<int, QuestPropDefinition> _targets = new();
    readonly Dictionary<int, StaticDynel> _bindings = new();
    readonly Dictionary<int, string> _unavailable = new();
    internal IReadOnlyDictionary<int, string> Unavailable => _unavailable;
    bool _stopped;

    internal void Activate()
    {
        if (_stopped) return;
        var native = playfield.ResourceId > 0
            ? playfield.GetService<IGameData>()?.GetPlayfieldNpcs(playfield.ResourceId).NativeQuestProps : null;
        foreach (var definition in Definitions)
        {
            if (definition.WorldItem) continue; // The normal hash spawner owns this object's lifetime.

            // Only the placed terminal owns these actions. A missing or changed placement must
            // neither create a second object nor fall through to the generic template spells.
            if (native != null && native.TryGetValue(definition.Instance, out int instance))
            {
                _targets[instance] = definition;
                if (_bindings.ContainsKey(instance)) continue;
                var target = new Identity { Type = IdentityType.Terminal, Instance = instance };
                if (registry.TryGet(target, out var placed) && placed is StaticDynel terminal
                    && Matches(terminal, definition, target))
                {
                    _bindings.Add(instance, terminal);
                    _unavailable.Remove(instance);
                }
                else _unavailable[instance] = "Native terminal absent or does not match the authored quest prop.";
                continue;
            }
            if (definition.InsuranceSave)
            {
                _unavailable[definition.Instance] = "Insurance binding requires a native terminal placement.";
                continue;
            }
            _targets[definition.Instance] = definition;
            if (_bindings.ContainsKey(definition.Instance)) continue;
            if (registry.TryGet(PropIdentity(definition), out var existing))
            {
                if (existing is StaticDynel prop && Matches(prop, definition, PropIdentity(definition))) _bindings.Add(definition.Instance, prop);
                else _unavailable[definition.Instance] = "Existing identity does not match the complete accepted placement.";
                continue;
            }
            if (!catalog.TryGet(definition.TemplateId, out var template) || template.Id != definition.TemplateId)
            { _unavailable[definition.Instance] = "Missing exact accepted template " + definition.TemplateId; continue; }
            var created = new ContentProp(definition, template)
            {
                Playfield = playfield, SpawnSource = SpawnSource.ContentPlacement,
                Position = new AORebirth.Core.Vector.Vector3(definition.Position[0], definition.Position[1], definition.Position[2]),
                Rotation = new AORebirth.Core.Vector.Quaternion(definition.Rotation[0], definition.Rotation[1], definition.Rotation[2], definition.Rotation[3])
            };
            if (!registry.TryRegister(created))
                throw new InvalidOperationException("Accepted quest prop identity collided during owner activation.");
            try
            {
                locality.RegisterDynel(created);
                _bindings.Add(definition.Instance, created);
            }
            catch
            {
                locality.UnregisterDynel(created); registry.UnregisterExact(created); throw;
            }
        }
    }

    internal bool ClaimsTarget(Identity target)
        => (target.Type == IdentityType.Terminal && _targets.ContainsKey(target.Instance)) || FindWorldItem(target) != null;

    internal bool TryUseProp(IZoneSession session, Identity target, Action acknowledgement)
    {
        if (FindWorldItem(target) is { } use
            && registry.TryGet(target, out var worldItem) && worldItem is WorldItem item)
            return CurrentPlayer(session, out var owner) && owner.GetEdgeDistanceTo(item) <= LootableDynel.OpenRange
                && quests.TryExecuteAction(owner, use.Action, acknowledge: acknowledgement);
        return target.Type == IdentityType.Terminal && _targets.TryGetValue(target.Instance, out var terminal)
            && !terminal.ItemTarget && Current(session, target, out var player)
            && (terminal.InsuranceSave ? SaveInsurance(player, terminal, acknowledgement)
                : UseBoundProp(player, target, terminal, acknowledgement));
    }

    bool UseBoundProp(Player player, Identity target, QuestPropDefinition definition, Action acknowledgement)
    {
        bool Settle() => quests.TryExecuteAction(player, definition.Action, acknowledge: acknowledgement);
        if (!quests.Content.PropEncounters.TryGetValue(definition.Instance, out var encounter))
            return Settle();

        lock (player.PersistenceGate)
        {
            if (!quests.TryReadState(player, encounter.ActiveMission, out var state))
                return false;
            // Item recovery is still available after this single objective has been credited.
            if (state != MissionLifecycleState.Active)
                return Settle();
            var placed = _bindings[target.Instance];
            return placed.SpawnSource == SpawnSource.StaticDynel && encounter.Spawn is { } spawn
                && playfield.GetRequiredService<SpawnService>().TrySpawnQuestActor(player, placed, spawn, Settle);
        }
    }

    bool SaveInsurance(Player player, QuestPropDefinition definition, Action acknowledgement)
    {
        lock (player.PersistenceGate)
        {
            // A queued save does not establish a new insurance point yet.
            if (player.SaveState.ProgressionPending || !player.InsuranceSave())
                return false;
            if (definition.InsuranceQuest is { } hash)
                playfield.GetService<Quests.IMissionObjectiveModule>()?.OnInsuranceSaved(player, hash);
            acknowledgement();
            return true;
        }
    }

    internal bool TryUseItemOnProp(IZoneSession session, Identity slot, Identity target, Action acknowledgement)
        => target.Type == IdentityType.Terminal && _targets.TryGetValue(target.Instance, out var terminal)
            && terminal.ItemTarget && Current(session, target, out var player)
            && slot.Type == IdentityType.Inventory && player.Inventory.TryGetItem(slot.Type, slot.Instance, out var item)
            && quests.TryExecuteAction(player, _targets[target.Instance].Action, slot, item, acknowledgement);

    QuestPropDefinition? FindWorldItem(Identity target)
    {
        if (target.Type != IdentityType.Terminal || !registry.TryGet(target, out var dynel) || dynel is not WorldItem { SpawnSource: SpawnSource.HashSpawn } item
            || !ReferenceEquals(item.Playfield, playfield)
            || playfield.GetService<HashSpawnSystem>()?.TryGetSpawnPoint(item, out var point) != true) return null;
        return Definitions.SingleOrDefault(rule => rule.WorldItem && item.Template.Id == rule.TemplateId
            && rule.SpawnPoint == point.Key);
    }

    bool CurrentPlayer(IZoneSession session, out Player player)
    {
        player = session?.Player!;
        return !_stopped && player != null && session!.State == SessionState.InPlay && ReferenceEquals(player.Session, session)
            && ReferenceEquals(player.Playfield, playfield) && !player.IsDead && !player.IsPersistenceQuarantined
            && player.Inventory.IsHydrated && registry.TryGet(player.Identity, out var current) && ReferenceEquals(current, player);
    }

    bool Current(IZoneSession session, Identity target, out Player player)
        => CurrentPlayer(session, out player) && _bindings.TryGetValue(target.Instance, out var prop)
            && registry.TryGet(target, out var current) && ReferenceEquals(current, prop)
            && player.GetEdgeDistanceTo(prop) <= LootableDynel.OpenRange && Matches(prop, _targets[target.Instance], target);

    static bool PlacementMatches(StaticDynel prop, QuestPropDefinition definition)
        => Math.Abs(prop.Position.xf - definition.Position[0]) <= 0.001f
            && Math.Abs(prop.Position.yf - definition.Position[1]) <= 0.001f
            && Math.Abs(prop.Position.zf - definition.Position[2]) <= 0.001f;

    bool Matches(StaticDynel prop, QuestPropDefinition definition, Identity target)
    {
        if (!ReferenceEquals(prop.Playfield, playfield) || prop.Identity != target || prop.Template.Id != definition.TemplateId)
            return false;
        // Native placements own their heading. Captured positions are rounded to three decimals.
        if (target.Instance != definition.Instance)
            return prop.SpawnSource == SpawnSource.StaticDynel && PlacementMatches(prop, definition);
        return prop.Position.xf == definition.Position[0] && prop.Position.yf == definition.Position[1] && prop.Position.zf == definition.Position[2]
            && prop.Rotation.xf == definition.Rotation[0] && prop.Rotation.yf == definition.Rotation[1] && prop.Rotation.zf == definition.Rotation[2] && prop.Rotation.wf == definition.Rotation[3];
    }

    internal void Shutdown() { _stopped = true; _bindings.Clear(); }

    sealed class ContentProp(QuestPropDefinition definition, ItemTemplate template) : StaticDynel(PropIdentity(definition), template)
    {
        protected override bool OnUse(Player player) => false; // Only the exact trusted owner route may apply a quest mutation.
        public override MessageBody BuildSpawnMessage()
        {
            var message = (SimpleItemFullUpdateMessage)base.BuildSpawnMessage();
            message.Stats = definition.Stats.Select(x => Stat((CharacterStat)x.Key, x.Value)).ToArray();
            return message;
        }
        static GameTuple<CharacterStat, uint> Stat(CharacterStat id, uint value) => new() { Value1 = id, Value2 = value };
    }
}
