namespace WorldEngine.State
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    using AORebirth.World.Contracts;
    using AORebirth.World.Contracts.V1;

    public sealed partial class WorldState
    {
        internal sealed record MissionParticipant(int CharacterId, ServiceInstance Owner, LeaseToken Token, int Level);

        sealed record MissionAcceptanceFence(Guid OperationId, LeaseToken Token, long ExpiresMs)
        {
            public bool ReleaseRequested;
            public bool ClearOnlineRequested;
        }

        readonly Dictionary<int, MissionAcceptanceFence> _missionAcceptanceFences = new();

        internal MissionParticipant[]? ObserveMissionParticipants(ServiceInstance caller, int actor, IReadOnlyList<int> members)
        {
            lock (_sync)
            {
                long now = Now;
                if (Recovering(now)) return null;
                var participants = new MissionParticipant[members.Count];
                for (int i = 0; i < members.Count; i++)
                {
                    int characterId = members[i];
                    if (MissionAcceptancePins(characterId, now)
                        || !TryGetMissionParticipant(characterId, now, requireConnectedPlayer: true, out var lease, out var owner)
                        || (characterId == actor && !ReferenceEquals(caller, owner)))
                        return null;
                    participants[i] = new MissionParticipant(characterId, owner, lease.Token.Clone(), MissionParticipantLevel(lease));
                }

                return participants;
            }
        }

        internal bool CanContactMissionParticipant(MissionParticipant participant, bool requireConnectedPlayer)
        {
            lock (_sync) return IsCurrentMissionParticipant(participant, Now, requireConnectedPlayer);
        }

        internal bool SealMissionParticipants(Guid operationId, IReadOnlyList<MissionParticipant> participants, TimeSpan hold)
        {
            lock (_sync)
            {
                long now = Now;
                if (Recovering(now) || hold <= TimeSpan.Zero || hold >= _options.RecoveryWindow) return false;
                ExpireMissionAcceptanceFences(now);
                foreach (MissionParticipant participant in participants)
                    if (MissionAcceptancePins(participant.CharacterId, now)
                        || !IsCurrentMissionParticipant(participant, now, requireConnectedPlayer: true))
                        return false;

                // No handoff or release can change any of the observed leases between checking them and pinning them.
                foreach (MissionParticipant participant in participants)
                    _missionAcceptanceFences[participant.CharacterId] = new MissionAcceptanceFence(
                        operationId, participant.Token, now + (long)hold.TotalMilliseconds);
                return true;
            }
        }

        internal void ReleaseMissionParticipants(Guid operationId, IReadOnlyList<MissionParticipant> participants)
        {
            lock (_sync)
            {
                foreach (MissionParticipant participant in participants)
                    if (_missionAcceptanceFences.TryGetValue(participant.CharacterId, out MissionAcceptanceFence? fence)
                        && fence.OperationId == operationId)
                        EndMissionAcceptanceFence(participant.CharacterId, fence);
            }
        }

        bool MissionAcceptancePins(int characterId, long now)
        {
            if (!_missionAcceptanceFences.TryGetValue(characterId, out MissionAcceptanceFence? fence)) return false;
            if (now < fence.ExpiresMs) return true;
            EndMissionAcceptanceFence(characterId, fence);
            return false;
        }

        bool DeferMissionAcceptanceRelease(CharacterLease lease, long now, bool clearOnline = false)
        {
            if (!MissionAcceptancePins(lease.CharacterId, now)) return false;
            MissionAcceptanceFence fence = _missionAcceptanceFences[lease.CharacterId];
            fence.ReleaseRequested = true;
            fence.ClearOnlineRequested |= clearOnline;
            lease.LinkDead = true;
            return true;
        }

        void ExpireMissionAcceptanceFences(long now)
        {
            if (_missionAcceptanceFences.Count == 0) return;
            foreach (var expired in _missionAcceptanceFences.Where(pair => now >= pair.Value.ExpiresMs).ToArray())
                EndMissionAcceptanceFence(expired.Key, expired.Value);
        }

        void EndMissionAcceptanceFence(int characterId, MissionAcceptanceFence fence)
        {
            _missionAcceptanceFences.Remove(characterId);
            if (fence.ReleaseRequested && _leases.TryGetValue(characterId, out CharacterLease? lease)
                && LeaseTokens.SameAs(lease.Token, fence.Token))
            {
                _leases.Remove(characterId);
                if (fence.ClearOnlineRequested) _pendingClearOnline.Add(characterId);
                _gone.Enqueue(characterId);
            }
        }

        bool IsCurrentMissionParticipant(MissionParticipant participant, long now, bool requireConnectedPlayer)
            => TryGetMissionParticipant(participant.CharacterId, now, requireConnectedPlayer, out var lease, out var owner)
                && ReferenceEquals(owner, participant.Owner)
                && LeaseTokens.SameAs(lease.Token, participant.Token)
                && (!requireConnectedPlayer || MissionParticipantLevel(lease) == participant.Level);

        static int MissionParticipantLevel(CharacterLease lease)
            => lease.Card is { Level: > 0 } card ? card.Level : lease.Level;

        bool TryGetMissionParticipant(int characterId, long now, bool requireConnectedPlayer,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out CharacterLease? lease,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ServiceInstance? owner)
        {
            owner = null;
            if (!_leases.TryGetValue(characterId, out lease) || lease.State != LeaseState.InPlay
                || _deleting.ContainsKey(characterId)
                || (requireConnectedPlayer && (lease.LinkDead
                    || (_tickets.TryGetValue(characterId, out HandoffTicket? ticket) && now < ticket.ExpiresMs))))
                return false;

            owner = Instance(lease.Owner);
            return owner != null && IsRoutable(owner, now);
        }
    }
}
