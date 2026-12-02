namespace ZoneEngine_New.Core.Quests.Dungeons;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AORebirth.Database.Domain.Quests;
using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Missions;
using AORebirth.World.Contracts;
using AORebirth.World.Contracts.V1;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Teams;
using ZoneEngine_New.Core.World;

public sealed partial class QuestDungeonService
{
    const string TeamUnavailable = "Your team changed or a teammate is no longer eligible.";
    static readonly TimeSpan LocalTeamDispatchTimeout = TimeSpan.FromSeconds(2);

    readonly ConcurrentDictionary<int, byte> _coordinatingTeamAcceptances = new();
    readonly ConcurrentDictionary<int, RemoteTeamGrant> _remoteTeamGrants = new();

    sealed record TeamPreparation(int KeyInstance, long AssignedAtUtcTicks, MissionItemObjectiveBinding? Tool);

    sealed record PreparedTeamGrant(int Level, QuestDungeonKeyItemRow Key, QuestDungeonKeyItemRow? Tool);

    sealed record TeamCommitPlan(int OfferType, int OfferInstance, GeneratedQuestRow Quest,
        TeamMissionAssignment[] Assignments, QuestDungeonKeyItemRow? Tool);

    sealed class RemoteTeamGrant(MissionTeamRequest request, Player player, IZoneSession session, Item key,
        Item? tool, InventoryGrantPlan plan, PreparedTeamGrant prepared, long recoveryAtTimestamp)
    {
        internal MissionTeamRequest Request { get; } = request;
        internal Player Player { get; } = player;
        internal IZoneSession Session { get; } = session;
        internal Item Key { get; } = key;
        internal Item? Tool { get; } = tool;
        internal InventoryGrantPlan Plan { get; } = plan;
        internal PreparedTeamGrant Prepared { get; } = prepared;
        internal long RecoveryAtTimestamp { get; } = recoveryAtTimestamp;
        internal string? ArmedPayload { get; set; }
        internal volatile TeamCommitPlan? Commit;
    }

    internal MissionTeamRevocation? PendingTeamRevocation(Player player, IZoneSession session)
        => _remoteTeamGrants.TryGetValue(player.Identity.Instance, out RemoteTeamGrant? grant)
            && ReferenceEquals(grant.Player, player) && ReferenceEquals(grant.Session, session)
            ? new MissionTeamRevocation { OperationId = grant.Request.OperationId, Token = grant.Request.Token.Clone() }
            : null;

    string? AcceptTeamOffer(Player player, GeneratedMissionOffer offer, DateTime now)
    {
        if (_teamAcceptance == null)
            return "Team mission acceptance is unavailable.";
        WorldLink? world = _world;
        TeamSnapshot? roster = world == null ? null : _playfields.Value.Teams.GetMissionTeam(player);
        if (world == null || roster is not { TeamId: > 0 }
            || !roster.MemberIds.Contains(player.Identity.Instance)
            || roster.MemberIds.Any(id => id <= 0)
            || roster.MemberIds.Distinct().Count() != roster.MemberIds.Count
            || roster.MemberIds.All(world.OwnsLease))
            return _teamAcceptance.Accept(player, team => AcceptSelectedOffer(player, offer, now, team));

        if (player.Session is not { } session || !IsCurrentTeamAcceptanceSession(player, session))
            return TeamUnavailable;

        int owner = player.Identity.Instance;
        if (!_coordinatingTeamAcceptances.TryAdd(owner, 0))
            return "A team mission acceptance is already in progress.";

        try
        {
            string? refused = PrepareAcceptedMission(player, offer, now, roster, out AcceptedMissionDraft draft);
            if (refused != null || !IsCurrentTeamAcceptanceSession(player, session)
                || !MissionTeamAcceptanceModule.CanParticipate(player))
            {
                _coordinatingTeamAcceptances.TryRemove(owner, out _);
                return refused ?? TeamUnavailable;
            }

            _ = Task.Run(() => CoordinateTeamAcceptanceAsync(world, player, session, roster, offer, now, draft));
            return null;
        }
        catch
        {
            _coordinatingTeamAcceptances.TryRemove(owner, out _);
            throw;
        }
    }

    static bool IsCurrentTeamAcceptanceSession(Player player, IZoneSession session)
        => session.State == SessionState.InPlay && ReferenceEquals(session.Player, player)
            && ReferenceEquals(player.Session, session);

    async Task CoordinateTeamAcceptanceAsync(WorldLink world, Player player, IZoneSession session, TeamSnapshot roster,
        GeneratedMissionOffer offer, DateTime assigned, AcceptedMissionDraft draft)
    {
        int owner = player.Identity.Instance;
        int[] members = roster.MemberIds.ToArray();
        string operation = Guid.NewGuid().ToString("N");
        long started = Stopwatch.GetTimestamp();
        string? refusal = TeamUnavailable;
        bool opened = false;
        bool settled = true;
        bool committed = false;
        try
        {
            if (!IsCurrentTeamAcceptanceSession(player, session))
                return;

            MissionTeamOpened open = await world.OpenMissionAcceptanceAsync(operation, owner, roster.TeamId, members);
            if (!open.Ok || open.CommitWindowMilliseconds <= 0)
            {
                return;
            }
            opened = true;
            // This clock starts before World sees Open. Hosts need not agree on UTC to fence the DAO write.
            long deadline = TeamDeadline(started, open.CommitWindowMilliseconds);

            MissionTeamResponse[] replies = await Task.WhenAll(members.Select(id =>
                world.SendMissionAcceptanceAsync(operation, id, MissionTeamStep.Prepare,
                    JsonSerializer.Serialize(new TeamPreparation(draft.Keys[id].InstanceId, assigned.Ticks,
                        id == owner ? draft.Parameters.ObjectiveTool : null)))));
            if (Refusal(replies) is { } noRoom)
            {
                refusal = noRoom;
                return;
            }

            PreparedTeamGrant[] grants = replies.Select(reply =>
                JsonSerializer.Deserialize<PreparedTeamGrant>(reply.Payload)
                ?? throw new InvalidOperationException("Missing team inventory preparation.")).ToArray();
            if (!MissionTeamAcceptanceModule.LevelsCanShareExperience(grants.Select(grant => grant.Level).ToArray()))
                return;

            var quest = new GeneratedQuestRow
            {
                QuestId = draft.QuestId, OwnerType = (int)QuestOwnerType.Character, OwnerId = owner,
                DefinitionJson = JsonSerializer.Serialize(draft.Template, QuestTemplate.JsonOptions),
                AcgBuildingGeneratorJson = draft.ParametersJson, CreatedAtUtcTicks = assigned.Ticks,
                UpdatedAtUtcTicks = assigned.Ticks, ExpiresAtUtcTicks = draft.Expires.Ticks
            };
            TeamMissionAssignment[] assignments = members.Select((id, index) => new TeamMissionAssignment
            {
                CharacterQuest = new CharacterQuestRow
                {
                    CharacterId = id, QuestId = quest.QuestId, Source = (int)QuestSource.Generated,
                    State = (int)QuestState.Active, RequiredCount = draft.Template.RequiredCount,
                    AssignedAtUtcTicks = assigned.Ticks, UpdatedAtUtcTicks = assigned.Ticks
                },
                Key = grants[index].Key
            }).ToArray();
            var plan = new TeamCommitPlan(offer.OfferType, offer.OfferInstance, quest, assignments,
                grants[Array.IndexOf(members, owner)].Tool);
            string arm = JsonSerializer.Serialize(plan);
            MissionTeamResponse[] armed = await Task.WhenAll(members.Select(id =>
                world.SendMissionAcceptanceAsync(operation, id, MissionTeamStep.Arm, arm)));
            if (Refusal(armed) is { } cannotArm)
            {
                refusal = cannotArm;
                return;
            }

            Ack seal = await world.SealMissionAcceptanceAsync(operation);
            if (!seal.Ok || Stopwatch.GetTimestamp() >= deadline)
                return;

            long commitStarted = Stopwatch.GetTimestamp();
            try
            {
                settled = false;
                committed = _store.TryAcceptTeamOfferQuest(owner, offer.OfferType, offer.OfferInstance,
                    quest, assignments, plan.Tool, DateTime.UtcNow.Ticks, deadline);
                settled = true;
            }
            catch (Exception exception) when (exception is DatabaseCommitOutcomeUnknownException or MissionCommitOutcomeUnknownException)
            {
                TeamMissionAcceptanceCommitState state = ReadTeamCommit(plan);
                if (state == TeamMissionAcceptanceCommitState.Inconsistent)
                    throw;
                committed = state == TeamMissionAcceptanceCommitState.Committed;
                settled = true;
                _logger.Info($"Team mission commit reconciled operation={operation} state={state}");
            }
            catch
            {
                // The DAO reports uncertain commit separately. A known failure rolled back.
                settled = true;
                throw;
            }
            _logger.Info($"Team mission transaction operation={operation} committed={committed} elapsedMs={Stopwatch.GetElapsedTime(commitStarted).TotalMilliseconds:F2}");
            if (!committed)
            {
                refusal = "That mission is no longer offered.";
                return;
            }

            refusal = null;
            settled = false;
            RecordTeamDungeon(quest, draft.Parameters, draft.Template);
            MissionTeamResponse[] published = await Task.WhenAll(members.Select(id =>
                world.SendMissionAcceptanceAsync(operation, id, MissionTeamStep.Publish, "")));
            settled = published.All(reply => reply.Ok);
            _logger.Info($"Team mission accepted operation={operation} owner={owner} quest={quest.QuestId} members={members.Length} published={settled} elapsedMs={Stopwatch.GetElapsedTime(started).TotalMilliseconds:F2}");
        }
        catch (Exception exception)
        {
            _logger.Error(exception, $"Cross-Zone team mission acceptance interrupted operation={operation} owner={owner}");
            refusal = settled && !committed ? "Team mission acceptance failed." : null;
        }
        finally
        {
            try
            {
                if (opened && settled)
                {
                    if (!committed)
                        await Task.WhenAll(members.Select(id =>
                            world.SendMissionAcceptanceAsync(operation, id, MissionTeamStep.Abort, "")));
                    await world.FinishMissionAcceptanceAsync(operation);
                }
            }
            catch (Exception exception)
            {
                _logger.Error(exception, $"Team mission settlement will expire operation={operation}");
            }
            finally
            {
                _coordinatingTeamAcceptances.TryRemove(owner, out _);
                if (refusal is { Length: > 0 } reason)
                {
                    player.Playfield?.DispatchPlayerProjection(player, () =>
                    {
                        if (IsCurrentTeamAcceptanceSession(player, session) && !player.IsPersistenceQuarantined)
                            session.Send(new ChatTextMessage { Identity = player.Identity, Text = reason });
                    });
                }
            }
        }
    }

    static string? Refusal(MissionTeamResponse[] replies) =>
        replies.FirstOrDefault(reply => !reply.Ok) is { } refused
            ? refused.Reason switch
            {
                "A teammate has no room for the mission items." or "A teammate is already preparing a team mission." => refused.Reason,
                _ => TeamUnavailable
            }
            : null;

    static MissionTeamResponse TeamReply(bool ok, string reason = "", string payload = "") =>
        new() { Ok = ok, Reason = reason, Payload = payload };

    static long TeamDeadline(long start, int milliseconds) => start + Stopwatch.Frequency * milliseconds / 1000;

    async Task<MissionTeamResponse> ReceiveTeamAcceptanceAsync(MissionTeamRequest request)
    {
        int character = request.CharacterId;
        long arrived = Stopwatch.GetTimestamp();
        if (request.Step is MissionTeamStep.Publish or MissionTeamStep.Abort)
        {
            if (!_remoteTeamGrants.TryGetValue(character, out RemoteTeamGrant? grant))
                return TeamReply(request.Step == MissionTeamStep.Abort, TeamUnavailable);
            if (grant.Request.OperationId != request.OperationId || !LeaseTokens.SameAs(grant.Request.Token, request.Token))
                return TeamReply(false, TeamUnavailable);
            return await ResolveTeamGrantAsync(grant, request.Step == MissionTeamStep.Abort);
        }

        if (request.CommitWindowMilliseconds <= 0 || !OwnsTeamParticipant(request)
            || !_playfields.Value.FindPlayer(character, out Player player)
            || player.Session is not { } session)
            return TeamReply(false, TeamUnavailable);

        if (request.Step == MissionTeamStep.Prepare && !_remoteTeamGrants.ContainsKey(character))
        {
            // The inventory writer already supports background flushes under this gate.
            // Reserving slots and publishing client state still run on the owning tick.
            await Task.Run(() =>
            {
                lock (player.PersistenceGate)
                    if (OwnsTeamParticipant(request) && ReferenceEquals(player.Session, session)
                        && !player.IsPersistenceQuarantined)
                        _flush.HardFlush(player);
            });
        }

        return await PostTeamActionAsync(player, () =>
        {
            if (!OwnsTeamParticipant(request)
                || !ReferenceEquals(player.Session, session) || !MissionTeamAcceptanceModule.CanParticipate(player))
                return TeamReply(false, TeamUnavailable);

            return request.Step switch
            {
                MissionTeamStep.Prepare => PrepareTeamGrant(request, player, session,
                    TeamDeadline(arrived, request.CommitWindowMilliseconds)),
                MissionTeamStep.Arm => ArmTeamGrant(request, player),
                _ => TeamReply(false, TeamUnavailable)
            };
        });
    }

    bool OwnsTeamParticipant(MissionTeamRequest request)
        => _world is { } world && world.OwnsLease(request.CharacterId)
            && LeaseTokens.SameAs(world.TokenOf(request.CharacterId), request.Token);

    static async Task<MissionTeamResponse> PostTeamActionAsync(Player player, Func<MissionTeamResponse> action)
    {
        if (player.Playfield is not Playfield playfield)
            return TeamReply(false, TeamUnavailable);
        using var timeout = new CancellationTokenSource(LocalTeamDispatchTimeout);
        var completed = new TaskCompletionSource<MissionTeamResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken token = timeout.Token;
        if (!playfield.PostAction(() =>
        {
            try
            {
                if (token.IsCancellationRequested || !ReferenceEquals(player.Playfield, playfield)
                    || !playfield.IsAuthoritativePlayer(player))
                {
                    completed.TrySetResult(TeamReply(false, TeamUnavailable));
                    return;
                }
                if (!Monitor.TryEnter(player.PersistenceGate))
                {
                    completed.TrySetResult(TeamReply(false, TeamUnavailable));
                    return;
                }
                try
                {
                    if (!token.IsCancellationRequested)
                        completed.TrySetResult(action());
                }
                finally { Monitor.Exit(player.PersistenceGate); }
            }
            catch (Exception exception) { completed.TrySetException(exception); }
        }))
            return TeamReply(false, TeamUnavailable);
        try { return await completed.Task.WaitAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return TeamReply(false, TeamUnavailable); }
    }

    MissionTeamResponse PrepareTeamGrant(MissionTeamRequest request, Player player, IZoneSession session, long recoveryAt)
    {
        long started = Stopwatch.GetTimestamp();
        if (_remoteTeamGrants.TryGetValue(request.CharacterId, out RemoteTeamGrant? existing))
        {
            if (existing.Request.OperationId == request.OperationId && existing.Request.Payload == request.Payload
                && ReferenceEquals(existing.Session, session) && LeaseTokens.SameAs(existing.Request.Token, request.Token))
                return TeamReply(true, payload: JsonSerializer.Serialize(existing.Prepared));
            return TeamReply(false, "A teammate is already preparing a team mission.");
        }

        var preparation = JsonSerializer.Deserialize<TeamPreparation>(request.Payload);
        if (preparation == null || preparation.KeyInstance <= 0 || preparation.AssignedAtUtcTicks <= 0
            || Stopwatch.GetTimestamp() >= recoveryAt
            || (preparation.Tool is { } toolBinding && (!toolBinding.IsValid || !toolBinding.IsSourceItem
                || toolBinding.OwnerId != request.Actor || request.CharacterId != request.Actor)))
            return TeamReply(false, TeamUnavailable);

        Item key = CreateKey(preparation.KeyInstance);
        Item? tool = preparation.Tool is { } binding ? _items.Create(binding.LowId, binding.HighId,
            binding.Quality, ItemSource.Quest, 1, binding.Instance, binding.Identity) : null;
        if (!InventoryGrantPlan.TryCreate(player, tool == null ? [key] : [tool, key], out InventoryGrantPlan plan)
            || !plan.TryReserve())
            return TeamReply(false, "A teammate has no room for the mission items.");

        DateTime assigned = new(preparation.AssignedAtUtcTicks, DateTimeKind.Utc);
        var prepared = new PreparedTeamGrant(player.Stats.GetOrZero(CharacterStat.Level),
            KeyRow(plan.Rows[tool == null ? 0 : 1], assigned), tool == null ? null : KeyRow(plan.Rows[0], assigned));
        var grant = new RemoteTeamGrant(request, player, session, key, tool, plan, prepared, recoveryAt);
        if (!_remoteTeamGrants.TryAdd(request.CharacterId, grant))
        {
            plan.ReleaseReservation();
            return TeamReply(false, TeamUnavailable);
        }
        _ = RecoverExpiredTeamGrantAsync(grant);
        _logger.Info($"Team mission prepared operation={request.OperationId} char={request.CharacterId} elapsedMs={Stopwatch.GetElapsedTime(started).TotalMilliseconds:F2}");
        return TeamReply(true, payload: JsonSerializer.Serialize(prepared));
    }

    MissionTeamResponse ArmTeamGrant(MissionTeamRequest request, Player player)
    {
        if (!_remoteTeamGrants.TryGetValue(request.CharacterId, out RemoteTeamGrant? grant)
            || grant.Request.OperationId != request.OperationId || !ReferenceEquals(grant.Session, player.Session)
            || !LeaseTokens.SameAs(grant.Request.Token, request.Token) || !grant.Plan.ReservationIsValid()
            || player.Stats.GetOrZero(CharacterStat.Level) != grant.Prepared.Level)
            return TeamReply(false, TeamUnavailable);

        if (grant.ArmedPayload != null)
            return TeamReply(grant.ArmedPayload == request.Payload);

        var plan = JsonSerializer.Deserialize<TeamCommitPlan>(request.Payload);
        TeamMissionAssignment? own = plan?.Assignments.SingleOrDefault(a => a.CharacterQuest.CharacterId == request.CharacterId);
        if (plan == null || own == null || plan.Quest.OwnerId != request.Actor
            || request.CommitDeadlineUtcTicks != grant.Request.CommitDeadlineUtcTicks
            || !plan.Assignments.Select(a => a.CharacterQuest.CharacterId).SequenceEqual(request.Members)
            || !QuestDungeonParameters.TryParse(plan.Quest.AcgBuildingGeneratorJson, out QuestDungeonParameters parameters)
            || parameters.TeamRoster is not { } roster || roster.TeamId != request.TeamId
            || !roster.CharacterIds.SequenceEqual(request.Members)
            || !roster.KeyInstanceIds.SequenceEqual(plan.Assignments.Select(a => a.Key.InstanceId))
            || plan.Quest.CreatedAtUtcTicks != grant.Prepared.Key.CreatedAtUtcTicks
            || JsonSerializer.Serialize(own.Key) != JsonSerializer.Serialize(grant.Prepared.Key)
            || (request.CharacterId == request.Actor
                && JsonSerializer.Serialize(plan.Tool) != JsonSerializer.Serialize(grant.Prepared.Tool)))
            return TeamReply(false, TeamUnavailable);

        grant.ArmedPayload = request.Payload;
        grant.Commit = plan;
        return TeamReply(true);
    }

    async Task RecoverExpiredTeamGrantAsync(RemoteTeamGrant grant)
    {
        try
        {
            // World opens before it sends Prepare, so a full window measured here expires after the DAO cutoff.
            TimeSpan delay = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), grant.RecoveryAtTimestamp);
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay + TimeSpan.FromMilliseconds(2));
            await ResolveTeamGrantAsync(grant, abort: true);
        }
        catch (Exception exception)
        {
            _logger.Error(exception, $"Team mission recovery failed operation={grant.Request.OperationId}");
        }
    }

    TeamMissionAcceptanceCommitState ReadTeamCommit(TeamCommitPlan plan)
        => _store.ReadTeamOfferAcceptance(plan.Quest.OwnerId, plan.OfferType, plan.OfferInstance,
            plan.Quest, plan.Assignments, plan.Tool);

    async Task<MissionTeamResponse> ResolveTeamGrantAsync(RemoteTeamGrant grant, bool abort)
    {
        int character = grant.Request.CharacterId;
        if (!_remoteTeamGrants.TryGetValue(character, out RemoteTeamGrant? current) || !ReferenceEquals(current, grant))
            return TeamReply(true);

        TeamCommitPlan? commit = grant.Commit;
        TeamMissionAcceptanceCommitState state;
        Exception? failure = null;
        try
        {
            state = commit == null ? TeamMissionAcceptanceCommitState.NotCommitted
                : await Task.Run(() => _store.ReadTeamOfferAcceptance(commit.Quest.OwnerId, commit.OfferType,
                    commit.OfferInstance, commit.Quest, commit.Assignments, commit.Tool, character));
        }
        catch (Exception exception)
        {
            failure = exception;
            state = TeamMissionAcceptanceCommitState.Inconsistent;
        }

        if (state == TeamMissionAcceptanceCommitState.NotCommitted && !abort)
            return TeamReply(false, TeamUnavailable);

        MissionTeamResponse result = await PostTeamActionAsync(grant.Player, () =>
        {
            if (!_remoteTeamGrants.TryRemove(new KeyValuePair<int, RemoteTeamGrant>(character, grant)))
                return TeamReply(true);

            try
            {
                if (state == TeamMissionAcceptanceCommitState.NotCommitted)
                    return TeamReply(true);

                if (!OwnsTeamParticipant(grant.Request) || !ReferenceEquals(grant.Player.Session, grant.Session)
                    || grant.Player.IsPersistenceQuarantined)
                    throw new InvalidOperationException("Team mission recipient no longer owns the prepared character.");

                if (state == TeamMissionAcceptanceCommitState.Inconsistent)
                    throw failure ?? new InvalidOperationException("Team mission durable acceptance is inconsistent.");

                PublishRemoteTeamGrant(grant, commit!);
                return TeamReply(true);
            }
            catch (Exception exception)
            {
                Quarantine(grant.Player, exception);
                return TeamReply(false, TeamUnavailable);
            }
            finally { grant.Plan.ReleaseReservation(); }
        });

        if (!result.Ok && Stopwatch.GetTimestamp() >= grant.RecoveryAtTimestamp)
        {
            // A gone session will hydrate from the DAO. A still-live but unreachable projection
            // cannot safely use this inventory until it does the same.
            lock (grant.Player.PersistenceGate)
            {
                if (_remoteTeamGrants.TryRemove(new KeyValuePair<int, RemoteTeamGrant>(character, grant)))
                {
                    grant.Plan.ReleaseReservation();
                    if (state != TeamMissionAcceptanceCommitState.NotCommitted && grant.Player.Session != null)
                        Quarantine(grant.Player, new InvalidOperationException("Team mission recovery could not reach the owning tick."));
                }
            }
        }
        return result;
    }

    void PublishRemoteTeamGrant(RemoteTeamGrant grant, TeamCommitPlan commit)
    {
        GeneratedQuestRow quest = commit.Quest;
        var template = JsonSerializer.Deserialize<QuestTemplate>(quest.DefinitionJson, QuestTemplate.JsonOptions)
            ?? throw new InvalidOperationException("Missing accepted mission definition.");
        if (!QuestDungeonParameters.TryParse(quest.AcgBuildingGeneratorJson, out QuestDungeonParameters parameters))
            throw new InvalidOperationException("Missing accepted mission dungeon.");

        Player player = grant.Player;
        grant.Plan.PublishAfterCommit(notify: false);
        RecordTeamDungeon(quest, parameters, template);
        string keyName = _keys.NamePrefix + parameters.EntranceName;
        if (grant.Tool is { } tool)
            SendOwnedTeamItem(player, tool, tool.Name);
        SendOwnedTeamItem(player, grant.Key, keyName);
        foreach (TeamMissionAssignment other in commit.Assignments)
        {
            int identity = other.CharacterQuest.CharacterId;
            if (identity != player.Identity.Instance)
                SendNamedMissionItem(player, CreateKey(other.Key.InstanceId), keyName, OverflowSlot,
                    new Identity { Type = IdentityType.CanbeAffected, Instance = identity });
        }
        _quests.AdoptGenerated(player, quest.QuestId, template,
            new DateTime(quest.CreatedAtUtcTicks, DateTimeKind.Utc), new DateTime(quest.ExpiresAtUtcTicks, DateTimeKind.Utc),
            quest.AcgBuildingGeneratorJson);
        _logger.Info($"Team mission grant published operation={grant.Request.OperationId} char={player.Identity.Instance} quest={quest.QuestId}");
    }

    void RecordTeamDungeon(GeneratedQuestRow quest, QuestDungeonParameters parameters, QuestTemplate template)
        => _dungeons.TryAdd(quest.QuestId, new CachedDungeon(parameters, quest.ExpiresAtUtcTicks,
            parameters.ObjectiveNpc == null ? KillTarget(template) : null, OwnerId: quest.OwnerId,
            AssignedAtUtcTicks: quest.CreatedAtUtcTicks, FrozenJson: quest.AcgBuildingGeneratorJson));
}
