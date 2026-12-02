namespace WorldEngine.Teams
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;

    using AORebirth.World.Contracts;
    using AORebirth.World.Contracts.V1;

    using WorldEngine.State;

    public sealed partial class TeamRegistry
    {
        // The DAO checks the first deadline under its character locks. Keep World ownership
        // fenced beyond that deadline so interrupted Zone projections have time to reconcile.
        static readonly TimeSpan MissionCommitWindow = TimeSpan.FromSeconds(10);
        static readonly TimeSpan MissionRecoveryMargin = TimeSpan.FromSeconds(8);
        static readonly TimeSpan MissionOwnerTimeout = TimeSpan.FromSeconds(3);
        const int MaximumPendingMissionAcceptances = 1024;
        const int MaximumMissionPayloadLength = 128 * 1024;

        sealed class MissionStageProgress(string payload)
        {
            public string Payload { get; } = payload;
            public MissionTeamResponse? Response;
        }

        sealed class MissionOwnerProgress(WorldState.MissionParticipant participant)
        {
            public WorldState.MissionParticipant Participant { get; } = participant;
            public Dictionary<MissionTeamStep, MissionStageProgress> Stages { get; } = new();
            public bool Pending;
        }

        sealed class MissionAcceptance(Guid id, Team team, ulong rosterVersion, int actor, ServiceInstance caller,
            int[] members, WorldState.MissionParticipant[] participants, long expiresMs, long deadlineUtcTicks)
        {
            public Guid Id { get; } = id;
            public Team Team { get; } = team;
            public ulong RosterVersion { get; } = rosterVersion;
            public int Actor { get; } = actor;
            public ServiceInstance Caller { get; } = caller;
            public int[] Members { get; } = members;
            public WorldState.MissionParticipant[] Participants { get; } = participants;
            public Dictionary<int, MissionOwnerProgress> Owners { get; } = participants.ToDictionary(
                participant => participant.CharacterId, participant => new MissionOwnerProgress(participant));
            public long ExpiresMs { get; } = expiresMs;
            public long DeadlineUtcTicks { get; } = deadlineUtcTicks;
            public bool Sealed;
            public bool Publishing;
            public bool Aborting;
        }

        readonly Dictionary<Guid, MissionAcceptance> _missionAcceptances = new();

        void RevokePendingMissionParticipant(WorldState.MemberView member, MissionTeamRevocation revocation)
        {
            if (!Guid.TryParseExact(revocation.OperationId, "N", out Guid id)
                || !_missionAcceptances.TryGetValue(id, out MissionAcceptance? operation) || operation.Sealed
                || !operation.Owners.TryGetValue(member.CharacterId, out MissionOwnerProgress? owner)
                || !ReferenceEquals(member.Owner, owner.Participant.Owner)
                || !LeaseTokens.SameAs(member.Token, owner.Participant.Token))
                return;

            // Serialize the exact grant's disconnect with Seal, independently of periodic presence.
            operation.Aborting = true;
        }

        internal MissionTeamOpened OpenMissionAcceptance(ServiceInstance caller, MissionTeamOpen request)
        {
            lock (_sync)
            {
                long now = Now;
                PruneMissionAcceptances(now);
                if (!Guid.TryParseExact(request.OperationId, "N", out Guid id) || id == Guid.Empty)
                    return new MissionTeamOpened { Reason = "invalid_operation" };
                if (_missionAcceptances.TryGetValue(id, out MissionAcceptance? existing))
                    return ReferenceEquals(existing.Caller, caller) && existing.Actor == request.Actor
                        && existing.Team.Id == request.TeamId && existing.Members.SequenceEqual(request.Members)
                        && MissionCommitWindowOpen(existing, now) && !existing.Aborting
                        ? MissionOpened(existing)
                        : new MissionTeamOpened { Reason = "operation_unavailable" };

                if (_state.Options.RecoveryWindow <= MissionCommitWindow + MissionRecoveryMargin)
                    return new MissionTeamOpened { Reason = "unsafe_recovery_window" };
                if (!_membership.TryGetValue(request.Actor, out Team? team) || team.Id != request.TeamId
                    || team.IsRaid || team.Members.Count is < 2 or > TeamMemberLimit
                    || !team.Members.SequenceEqual(request.Members))
                    return new MissionTeamOpened { Reason = "roster_changed" };
                if (_missionAcceptances.Count >= MaximumPendingMissionAcceptances
                    || _missionAcceptances.Values.Any(operation => operation.Team.Id == team.Id))
                    return new MissionTeamOpened { Reason = "acceptance_pending" };

                int[] members = team.Members.ToArray();
                WorldState.MissionParticipant[]? participants = _state.ObserveMissionParticipants(caller, request.Actor, members);
                if (participants == null) return new MissionTeamOpened { Reason = "member_unavailable" };

                var operation = new MissionAcceptance(id, team, team.RosterRevision, request.Actor, caller, members, participants,
                    now + (long)MissionCommitWindow.TotalMilliseconds, DateTime.UtcNow.Add(MissionCommitWindow).Ticks);
                _missionAcceptances.Add(id, operation);
                return MissionOpened(operation);
            }
        }

        internal async Task<MissionTeamResponse> SendMissionAcceptanceAsync(ServiceInstance caller, MissionTeamSend request,
            CancellationToken cancellation)
        {
            MissionAcceptance? operation;
            MissionOwnerProgress? owner;
            MissionStageProgress stage;
            MissionTeamRequest dispatch;
            lock (_sync)
            {
                long now = Now;
                PruneMissionAcceptances(now);
                if (!TryFindMissionAcceptance(caller, request.OperationId, out operation)
                    || !operation.Owners.TryGetValue(request.CharacterId, out owner))
                    return new MissionTeamResponse { Reason = "operation_unavailable" };
                if (request.Payload.Length > MaximumMissionPayloadLength)
                    return new MissionTeamResponse { Reason = "payload_too_large" };

                bool preparing = request.Step is MissionTeamStep.Prepare or MissionTeamStep.Arm;
                if (preparing && (operation.Sealed || operation.Aborting || !MissionCommitWindowOpen(operation, now)
                    || !HasCurrentMissionRoster(operation)))
                    return new MissionTeamResponse { Reason = "acceptance_closed" };
                if (request.Step == MissionTeamStep.Arm && !AllOwnersCompleted(operation, MissionTeamStep.Prepare))
                    return new MissionTeamResponse { Reason = "members_not_prepared" };
                if (request.Step == MissionTeamStep.Publish)
                {
                    if (!operation.Sealed || operation.Aborting)
                        return new MissionTeamResponse { Reason = "acceptance_not_sealed" };
                    operation.Publishing = true;
                }
                else if (request.Step == MissionTeamStep.Abort)
                {
                    if (operation.Publishing) return new MissionTeamResponse { Reason = "publication_started" };
                    // After Seal, only the coordinator can decide that no durable write can still succeed.
                    operation.Aborting = true;
                }
                else if (!preparing)
                {
                    return new MissionTeamResponse { Reason = "invalid_step" };
                }

                if (owner.Stages.TryGetValue(request.Step, out MissionStageProgress? attempted))
                {
                    if (!string.Equals(attempted.Payload, request.Payload, StringComparison.Ordinal))
                        return new MissionTeamResponse { Reason = "payload_changed" };
                    if (attempted.Response != null) return attempted.Response.Clone();
                }
                if (owner.Pending) return new MissionTeamResponse { Reason = "request_pending" };
                if (!_state.CanContactMissionParticipant(owner.Participant, requireConnectedPlayer: preparing))
                    return new MissionTeamResponse { Reason = "member_unavailable" };

                owner.Pending = true;
                stage = attempted ?? new MissionStageProgress(request.Payload);
                owner.Stages[request.Step] = stage;
                dispatch = new MissionTeamRequest
                {
                    OperationId = operation.Id.ToString("N"),
                    Actor = operation.Actor,
                    TeamId = operation.Team.Id,
                    CharacterId = request.CharacterId,
                    Step = request.Step,
                    Payload = request.Payload,
                    Token = owner.Participant.Token.Clone(),
                    CommitDeadlineUtcTicks = operation.DeadlineUtcTicks,
                    CommitWindowMilliseconds = (int)MissionCommitWindow.TotalMilliseconds
                };
                dispatch.Members.Add(operation.Members);
            }

            MissionTeamResponse? confirmed = null;
            try
            {
                ServiceReply? answer = await owner.Participant.Owner.RequestAsync(_state.NextRequestId(),
                    new ServiceRequest { MissionTeam = dispatch }, MissionOwnerTimeout, cancellation).ConfigureAwait(false);
                if (answer?.BodyCase != ServiceReply.BodyOneofCase.MissionTeam)
                    return new MissionTeamResponse { Reason = "owner_did_not_respond" };
                if (answer.MissionTeam.Payload.Length > MaximumMissionPayloadLength)
                    return new MissionTeamResponse { Reason = "payload_too_large" };
                confirmed = answer.MissionTeam;
                return confirmed;
            }
            finally
            {
                lock (_sync)
                {
                    if (confirmed?.Ok == true) stage.Response = confirmed.Clone();
                    owner.Pending = false;
                }
            }
        }

        internal Ack SealMissionAcceptance(ServiceInstance caller, MissionTeamOperation request)
        {
            lock (_sync)
            {
                long now = Now;
                PruneMissionAcceptances(now);
                if (!TryFindMissionAcceptance(caller, request.OperationId, out MissionAcceptance? operation)
                    || operation.Aborting || !MissionCommitWindowOpen(operation, now))
                    return new Ack { Reason = "operation_unavailable" };
                if (operation.Sealed) return new Ack { Ok = true };
                if (!HasCurrentMissionRoster(operation) || !AllOwnersCompleted(operation, MissionTeamStep.Arm))
                    return new Ack { Reason = "members_not_armed" };
                TimeSpan remaining = TimeSpan.FromMilliseconds(operation.ExpiresMs - now);
                if (!_state.SealMissionParticipants(operation.Id, operation.Participants, remaining + MissionRecoveryMargin))
                    return new Ack { Reason = "member_unavailable" };
                operation.Sealed = true;
                return new Ack { Ok = true };
            }
        }

        internal Ack FinishMissionAcceptance(ServiceInstance caller, MissionTeamOperation request)
        {
            lock (_sync)
            {
                PruneMissionAcceptances(Now);
                if (!TryFindMissionAcceptance(caller, request.OperationId, out MissionAcceptance? operation))
                    return new Ack { Reason = "operation_unavailable" };
                if (operation.Owners.Values.Any(owner => owner.Pending)
                    || (operation.Sealed && !operation.Aborting && !AllOwnersCompleted(operation, MissionTeamStep.Publish)))
                    return new Ack { Reason = "acceptance_pending" };

                _state.ReleaseMissionParticipants(operation.Id, operation.Participants);
                _missionAcceptances.Remove(operation.Id);
                return new Ack { Ok = true };
            }
        }

        bool TryFindMissionAcceptance(ServiceInstance caller, string operationId,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out MissionAcceptance? operation)
        {
            operation = null;
            return Guid.TryParseExact(operationId, "N", out Guid id)
                && _missionAcceptances.TryGetValue(id, out operation)
                && ReferenceEquals(caller, operation.Caller);
        }

        bool HasCurrentMissionRoster(MissionAcceptance operation)
            => _teams.TryGetValue(operation.Team.Id, out Team? team) && ReferenceEquals(team, operation.Team)
                && !team.IsRaid && team.RosterRevision == operation.RosterVersion && team.Members.SequenceEqual(operation.Members);

        static bool AllOwnersCompleted(MissionAcceptance operation, MissionTeamStep step)
            => operation.Owners.Values.All(owner => owner.Stages.TryGetValue(step, out MissionStageProgress? stage)
                && stage.Response != null);

        static bool MissionCommitWindowOpen(MissionAcceptance operation, long now)
            => now < operation.ExpiresMs && DateTime.UtcNow.Ticks < operation.DeadlineUtcTicks;

        void PruneMissionAcceptances(long now)
        {
            foreach (Guid id in _missionAcceptances.Values
                .Where(operation => now >= operation.ExpiresMs + (long)MissionRecoveryMargin.TotalMilliseconds)
                .Select(operation => operation.Id).ToArray())
                _missionAcceptances.Remove(id);
        }

        static MissionTeamOpened MissionOpened(MissionAcceptance operation)
            => new() { Ok = true, CommitDeadlineUtcTicks = operation.DeadlineUtcTicks,
                CommitWindowMilliseconds = (int)MissionCommitWindow.TotalMilliseconds };
    }
}
