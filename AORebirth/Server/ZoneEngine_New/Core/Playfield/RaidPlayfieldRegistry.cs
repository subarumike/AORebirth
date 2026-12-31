namespace ZoneEngine_New.Core.Playfield;

using System;
using System.Collections.Generic;
using System.Linq;

using AORebirth.Core.GameData;
using AORebirth.World.Contracts;

using ZoneEngine_New.Core.Teams;

/// <summary>One running Zone owns the playfield and raid state together. Character locks are distinct
/// from the raid's right to use its instance. All decisions are serialized with encounter progress.
/// </summary>
internal sealed class RaidPlayfieldRegistry(Func<DateTime> utcNow)
{
    internal sealed class Instance(int id, int resource, int raidId, RaidInstancePolicy policy, DateTime now,
        Instance? parent)
    {
        internal int Id { get; } = id;
        internal int Resource { get; } = resource;
        internal int RaidId { get; } = raidId;
        internal RaidInstancePolicy Policy { get; } = policy;
        internal Instance? Parent { get; } = parent;
        internal Instance Lockout => Parent ?? this;
        internal HashSet<int> AdmittedCharacters { get; } = [];
        internal bool Vacated;
        internal DateTime LastRequested = now;
        internal DateTime LockUntil;
    }

    private sealed record CharacterLock(int InstanceId, DateTime Expires);

    private readonly object _sync = new();
    private readonly Dictionary<int, Instance> _instances = [];
    private readonly Dictionary<(int Resource, int Raid), Instance> _owned = [];
    private readonly Dictionary<(int Resource, int Character), CharacterLock> _locks = [];
    private readonly Dictionary<int, int> _nextSlot = [];

    internal bool TryEnter(int sourceId, int sourceResource, int resource, RaidInstancePolicy policy, int character,
        TeamSnapshot? raid, out int runtimeId, bool? canCreate = null)
    {
        runtimeId = 0;
        if (!TryOwner(policy, raid, character, out int owner) || !policy.EntryPlayfields.Contains(sourceResource)
            || (policy.SoloOnly && canCreate != true))
            return false;

        lock (_sync)
        {
            DateTime now = utcNow();
            if (!CanUsePrivateSource(sourceId, sourceResource, character, owner, now))
                return false;

            Instance? parent = null;
            if (policy.ParentPlayfield is int parentResource
                && (!_instances.TryGetValue(sourceId, out parent) || parent.Resource != parentResource
                    || parent.Parent != null))
                return false;

            var ownerKey = (resource, owner);
            _owned.TryGetValue(ownerKey, out Instance? instance);
            if (instance != null && (instance.Policy.SoloOnly != policy.SoloOnly || !ReferenceEquals(instance.Parent, parent)))
                return false;
            if (!HasCompatibleLock(parent?.Resource ?? resource, character, parent?.Id ?? instance?.Id ?? 0, now))
                return false;

            if (instance == null)
            {
                if (canCreate == false)
                    return false;
                int slot = _nextSlot.GetValueOrDefault(resource);
                for (int attempt = 0; attempt < RaidPlayfieldIds.SlotsPerResource; attempt++)
                {
                    int id = RaidPlayfieldIds.Create(resource, slot);
                    slot = (slot + 1) % RaidPlayfieldIds.SlotsPerResource;
                    if (_instances.ContainsKey(id))
                        continue;

                    instance = new Instance(id, resource, owner, policy, now, parent);
                    _instances.Add(id, instance);
                    _owned.Add(ownerKey, instance);
                    _nextSlot[resource] = slot;
                    break;
                }

                if (instance == null)
                    return false;
            }

            instance.LastRequested = now;
            runtimeId = instance.Id;
            return true;
        }
    }

    internal bool CanTransfer(int runtimeId, int sourceId, int sourceResource, int character, TeamSnapshot? raid)
    {
        lock (_sync)
        {
            DateTime now = utcNow();
            return _instances.TryGetValue(runtimeId, out Instance? instance) && !instance.Vacated
                && TryOwner(instance.Policy, raid, character, out int owner) && owner == instance.RaidId
                && instance.Policy.EntryPlayfields.Contains(sourceResource)
                && (instance.Parent == null || instance.Parent.Id == sourceId)
                && HasCompatibleLock(instance.Lockout.Resource, character, instance.Lockout.Id, now)
                && CanUsePrivateSource(sourceId, sourceResource, character, owner, now);
        }
    }

    private static bool TryOwner(RaidInstancePolicy policy, TeamSnapshot? team, int character, out int owner)
    {
        owner = policy.SoloOnly ? character : team?.TeamId ?? 0;
        if (policy.SoloOnly)
            return character > 0;

        return team != null
            && (policy.TeamOnly ? !team.IsRaid && team.MemberIds.Count is >= 2 and <= TeamService.TeamMemberLimit : team.IsRaid)
            && team.MemberIds.Contains(character);
    }

    private bool CanUsePrivateSource(int sourceId, int sourceResource, int character, int raidId, DateTime now)
        => !RaidPlayfieldIds.TryGetResource(sourceId, out _)
            || (_instances.TryGetValue(sourceId, out Instance? source) && !source.Vacated && source.Resource == sourceResource
                && !source.Policy.SoloOnly && source.RaidId == raidId && source.AdmittedCharacters.Contains(character)
                && HasCompatibleLock(source.Lockout.Resource, character, source.Lockout.Id, now));

    internal void RecordArrival(int runtimeId, int character)
    {
        lock (_sync)
            if (_instances.TryGetValue(runtimeId, out Instance? instance) && !instance.Vacated
                && (!instance.Policy.SoloOnly || instance.RaidId == character))
                instance.AdmittedCharacters.Add(character);
    }

    // Departure by an existing occupant does not authorize a later entry or reconnect.
    internal bool CanUseRaidExit(int runtimeId, int resource, int character)
    {
        lock (_sync)
            return _instances.TryGetValue(runtimeId, out Instance? instance) && !instance.Vacated
                && instance.Resource == resource && instance.Policy is { EntryLine: > 0, TeamOnly: false, SoloOnly: false }
                && instance.AdmittedCharacters.Contains(character);
    }

    internal bool CanReenterSavedInstance(int runtimeId, int character, TeamSnapshot? raid = null)
    {
        lock (_sync)
        {
            DateTime now = utcNow();
            return _instances.TryGetValue(runtimeId, out Instance? instance) && !instance.Vacated
                && instance.AdmittedCharacters.Contains(character)
                && ((TryOwner(instance.Policy, raid, character, out int owner) && owner == instance.RaidId
                        && HasCompatibleLock(instance.Lockout.Resource, character, instance.Lockout.Id, now))
                    || (_locks.TryGetValue((instance.Lockout.Resource, character), out CharacterLock? personal)
                        && personal.InstanceId == instance.Lockout.Id && personal.Expires > now));
        }
    }

    private bool HasCompatibleLock(int resource, int character, int runtimeId, DateTime now)
        => !_locks.TryGetValue((resource, character), out CharacterLock? existing)
            || existing.InstanceId == runtimeId
            || existing.Expires <= now;

    internal bool TryGet(int runtimeId, out Instance? instance)
    {
        lock (_sync)
            return _instances.TryGetValue(runtimeId, out instance);
    }

    internal bool RecordEncounterDeath(int runtimeId, string defeatedHash, Func<bool> hasPlayerCredit,
        Func<IEnumerable<int>> residentCharacters)
    {
        RaidProgressionRule rule;
        Instance active;
        lock (_sync)
        {
            if (!_instances.TryGetValue(runtimeId, out Instance? found)
                || !found.Policy.Progression.TryGetValue(defeatedHash, out RaidProgressionRule? candidate))
                return false;

            active = found;
            rule = candidate;
        }

        if (!hasPlayerCredit())
            return false;

        int[] residents = residentCharacters().ToArray();
        lock (_sync)
        {
            if (!_instances.TryGetValue(runtimeId, out Instance? instance) || !ReferenceEquals(instance, active))
                return false;

            DateTime now = utcNow();
            DateTime until = now.AddSeconds(rule.LockSeconds);
            if (instance.LockUntil < until)
                instance.LockUntil = until;

            foreach (int character in residents)
            {
                if (!instance.AdmittedCharacters.Contains(character)
                    || !HasCompatibleLock(instance.Resource, character, runtimeId, now))
                    continue;

                var key = (instance.Resource, character);
                if (!_locks.TryGetValue(key, out CharacterLock? current) || current.Expires < until)
                    _locks[key] = new CharacterLock(runtimeId, until);
            }

            return rule.SuppressRespawns;
        }
    }

    internal void ReleaseVacantTeam(int identity)
    {
        lock (_sync)
        {
            if (_instances.TryGetValue(identity, out Instance? instance) && ResetsWhenVacant(instance.Policy)
                && !instance.Vacated && instance.AdmittedCharacters.Count != 0)
            {
                instance.Vacated = true;
                _owned.Remove((instance.Resource, instance.RaidId));
            }
        }
    }

    private static bool ResetsWhenVacant(RaidInstancePolicy policy)
        => policy.TeamOnly || policy.SoloOnly || policy.EntryLine > 0;

    internal bool ResetsWhenVacant(int identity)
    {
        lock (_sync)
            return _instances.TryGetValue(identity, out Instance? instance) && ResetsWhenVacant(instance.Policy);
    }

    internal bool RequiresLoadedWorld(int identity)
    {
        lock (_sync)
        {
            // Keep the public entrance's World assignment while any owned private world or character lock
            // depends on this process. The ordinary cell-heat policy still governs its NPCs.
            if (!RaidPlayfieldIds.TryGetResource(identity, out _))
                return _instances.Values.Any(instance => instance.Policy.EntryPlayfields.Contains(identity));

            return _instances.TryGetValue(identity, out Instance? raid)
                && (raid.Lockout.LockUntil > utcNow() || _instances.Values.Any(instance => ReferenceEquals(instance.Parent, raid)));
        }
    }

    internal void PruneUnloaded(IReadOnlySet<int> retained, TimeSpan idleGrace)
    {
        lock (_sync)
        {
            DateTime now = utcNow();
            foreach (Instance instance in _instances.Values
                .Where(i => !retained.Contains(i.Id) && now - i.LastRequested >= idleGrace
                    && i.Lockout.LockUntil <= now && !_instances.Values.Any(child => ReferenceEquals(child.Parent, i))).ToArray())
                Remove(instance.Id);

            foreach (var stale in _locks.Where(pair => pair.Value.Expires <= now).Select(pair => pair.Key).ToArray())
                _locks.Remove(stale);
        }
    }

    internal void Remove(int id)
    {
        lock (_sync)
        {
            if (_instances.Remove(id, out Instance? instance) && !instance.Vacated)
                _owned.Remove((instance.Resource, instance.RaidId));
        }
    }
}
