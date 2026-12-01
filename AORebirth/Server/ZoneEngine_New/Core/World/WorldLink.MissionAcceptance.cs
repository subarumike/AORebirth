namespace ZoneEngine_New.Core.World
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    using AORebirth.World.Contracts;
    using AORebirth.World.Contracts.V1;

    public sealed partial class WorldLink
    {
        static readonly TimeSpan MissionOwnerCallTimeout = TimeSpan.FromSeconds(4);
        Func<MissionTeamRequest, Task<MissionTeamResponse>>? _missionAcceptance;

        public void RegisterMissionAcceptance(Func<MissionTeamRequest, Task<MissionTeamResponse>> handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            if (Interlocked.CompareExchange(ref _missionAcceptance, handler, null) != null)
                throw new InvalidOperationException("A mission acceptance handler is already registered.");
        }

        public async Task<MissionTeamOpened> OpenMissionAcceptanceAsync(string operationId, int actor, int teamId,
            IReadOnlyList<int> orderedMembers, CancellationToken ct = default)
        {
            if (!IsServing) return new MissionTeamOpened { Reason = "world_unavailable" };
            var request = new MissionTeamOpen { OperationId = operationId, Actor = actor, TeamId = teamId };
            request.Members.Add(orderedMembers);
            return await _channel.Teams.OpenMissionAcceptanceAsync(request, _channel.Call(CallTimeout, ct))
                .ResponseAsync.ConfigureAwait(false);
        }

        public async Task<MissionTeamResponse> SendMissionAcceptanceAsync(string operationId, int characterId,
            MissionTeamStep step, string payload, CancellationToken ct = default)
        {
            if (!IsServing) return new MissionTeamResponse { Reason = "world_unavailable" };
            return await _channel.Teams.SendMissionAcceptanceAsync(
                new MissionTeamSend { OperationId = operationId, CharacterId = characterId, Step = step, Payload = payload },
                _channel.Call(MissionOwnerCallTimeout, ct)).ResponseAsync.ConfigureAwait(false);
        }

        public async Task<Ack> SealMissionAcceptanceAsync(string operationId, CancellationToken ct = default)
        {
            if (!IsServing) return new Ack { Reason = "world_unavailable" };
            return await _channel.Teams.SealMissionAcceptanceAsync(new MissionTeamOperation { OperationId = operationId },
                _channel.Call(CallTimeout, ct)).ResponseAsync.ConfigureAwait(false);
        }

        public async Task<Ack> FinishMissionAcceptanceAsync(string operationId, CancellationToken ct = default)
        {
            if (!IsServing) return new Ack { Reason = "world_unavailable" };
            return await _channel.Teams.FinishMissionAcceptanceAsync(new MissionTeamOperation { OperationId = operationId },
                _channel.Call(CallTimeout, ct)).ResponseAsync.ConfigureAwait(false);
        }

        Task<MissionTeamResponse> AnswerMissionAcceptanceAsync(MissionTeamRequest request)
        {
            if (!OwnsLease(request.CharacterId) || !LeaseTokens.SameAs(TokenOf(request.CharacterId), request.Token))
                return Task.FromResult(new MissionTeamResponse { Reason = "stale_lease" });
            Func<MissionTeamRequest, Task<MissionTeamResponse>>? handler = Volatile.Read(ref _missionAcceptance);
            return handler == null
                ? Task.FromResult(new MissionTeamResponse { Reason = "handler_unavailable" })
                : handler(request);
        }
    }
}
