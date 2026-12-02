namespace ZoneEngine_New.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Threading;
    using System.Threading.Tasks;

    using AORebirth.World.Contracts;
    using AORebirth.World.Contracts.V1;

    using Grpc.Core;
    using Microsoft.Extensions.Logging.Abstractions;
    using Microsoft.VisualStudio.TestTools.UnitTesting;

    using WorldEngine;
    using WorldEngine.Services;
    using WorldEngine.State;
    using WorldEngine.Teams;

    /// <summary>
    /// Exercise the actual World RPC/session boundary and ownership state machine. The registered test Zone peers
    /// control only when an actual request is acknowledged. Durable grants and client packets are verified separately.
    /// </summary>
    [TestClass]
    public sealed class MissionDungeonAcceptanceRaceTests
    {
        [TestMethod]
        [DataRow("leave")]
        [DataRow("kick")]
        [DataRow("promote")]
        [DataRow("join")]
        [DataRow("disband")]
        [DataRow("raid")]
        [DataRow("membership-restored")]
        public async Task StructuralRosterChangesAfterPrepareCannotSeal(string change)
        {
            using var world = new Fixture(change == "disband" ? [1, 2] : [1, 2, 3]);
            MissionTeamOpen operation = await world.Open();
            await world.CompleteStage(operation, MissionTeamStep.Prepare);
            await world.CompleteStage(operation, MissionTeamStep.Arm);

            switch (change)
            {
                case "leave":
                case "disband":
                    world.Command(2, TeamOp.TeamLeave);
                    break;
                case "kick":
                    world.Command(1, TeamOp.TeamKick, 2);
                    break;
                case "promote":
                    world.Command(1, TeamOp.TeamPromote, 2);
                    break;
                case "join":
                    world.Join(4);
                    break;
                case "raid":
                    world.Command(1, TeamOp.TeamConvertRaid);
                    break;
                case "membership-restored":
                    world.Command(3, TeamOp.TeamLeave);
                    world.Join(3);
                    CollectionAssert.AreEqual(operation.Members.ToArray(), world.Roster().Members.Select(x => x.CharacterId).ToArray());
                    break;
            }

            Ack denied = await world.Seal(operation);
            Assert.IsFalse(denied.Ok);
            Assert.AreEqual("members_not_armed", denied.Reason);
            Assert.IsTrue((await world.Finish(operation)).Ok);
            Assert.IsFalse((await world.Send(operation, 2, MissionTeamStep.Publish)).Ok);
            world.AssertNoMissionRequests();
        }

        [TestMethod]
        public async Task CoordinationLevelAndSyncCanAdvanceDuringAcceptance()
        {
            using var world = new Fixture([1, 2]);
            TeamState original = world.Roster();
            world.Elapse(TimeSpan.FromHours(1) - TimeSpan.FromMilliseconds(1));
            MissionTeamOpen operation = await world.Open();
            await world.CompleteStage(operation, MissionTeamStep.Prepare);
            world.Elapse(TimeSpan.FromMilliseconds(1));
            world.Teams.AdvanceTeamLevels();
            world.Command(2, TeamOp.TeamSync);
            TeamState advanced = world.Roster();

            Assert.IsTrue(advanced.Version > original.Version);
            Assert.AreEqual(original.CoordinationLevel + 1, advanced.CoordinationLevel);
            CollectionAssert.AreEqual(operation.Members.ToArray(), advanced.Members.Select(x => x.CharacterId).ToArray());
            await world.CompleteStage(operation, MissionTeamStep.Arm);
            Assert.IsTrue((await world.Seal(operation)).Ok);
        }

        [TestMethod]
        public async Task CapacityRaceRefusesSeventhAndStillAllowsTheExactSixthRoster()
        {
            using var world = new Fixture([1, 2, 3, 4, 5]);
            Assert.IsTrue(world.Command(1, TeamOp.TeamInvite, 6).Ok);
            Assert.IsTrue(world.Command(1, TeamOp.TeamInvite, 7).Ok);
            MissionTeamOpen former = await world.Open();
            await world.CompleteStage(former, MissionTeamStep.Prepare);

            Assert.IsTrue(world.Command(6, TeamOp.TeamAccept, 1).Ok);
            TeamCommandReply rejected = world.Command(7, TeamOp.TeamAccept, 1, expected: false);
            Assert.AreEqual("Feedback_TargetTeamFull", rejected.Feedback);
            Assert.AreEqual(6, world.Roster().Members.Count);

            Assert.IsFalse((await world.Send(former, 2, MissionTeamStep.Arm)).Ok);
            Assert.IsFalse((await world.Seal(former)).Ok);
            Assert.IsTrue((await world.Finish(former)).Ok);
            MissionTeamOpen next = await world.Open();
            Assert.AreEqual(6, next.Members.Count);
            await world.CompleteStage(next, MissionTeamStep.Prepare);
            await world.CompleteStage(next, MissionTeamStep.Arm);
            Assert.IsTrue((await world.Seal(next)).Ok);
        }

        [TestMethod]
        public async Task GrandfatheredRosterCanRemainTeamedButCannotOpenAnOversizedMission()
        {
            using var world = new Fixture([1, 2, 3, 4, 5, 6, 7], recoverOversized: true);
            Assert.AreEqual(7, world.Roster().Members.Count);
            MissionTeamOpen refused = world.Request();
            MissionTeamOpened opened = await world.SendOpen(refused);
            Assert.IsFalse(opened.Ok);
            Assert.AreEqual("roster_changed", opened.Reason);
            Assert.AreEqual(7, world.Roster().Members.Count);
            world.AssertNoMissionRequests();
        }

        [TestMethod]
        [DataRow("transfer-pending")]
        [DataRow("transfer-claimed")]
        [DataRow("reconnect")]
        [DataRow("linkdead")]
        [DataRow("zone-loss")]
        [DataRow("zone-reregistered")]
        [DataRow("level")]
        public async Task OwnershipAndPublishedCharacterChangesAfterArmCannotSeal(string change)
        {
            using var world = new Fixture([1, 2]);
            MissionTeamOpen operation = await world.Open();
            await world.CompleteStage(operation, MissionTeamStep.Prepare);
            await world.CompleteStage(operation, MissionTeamStep.Arm);

            switch (change)
            {
                case "transfer-pending":
                case "transfer-claimed":
                    world.TransferPeer(change == "transfer-claimed");
                    break;
                case "reconnect":
                    world.ReconnectPeer();
                    break;
                case "linkdead":
                    world.Presence(2, linkDead: true);
                    break;
                case "zone-loss":
                    world.Drop(world.East);
                    break;
                case "zone-reregistered":
                    world.ReregisterEast();
                    break;
                case "level":
                    world.Presence(2, level: 220);
                    break;
            }

            Ack denied = await world.Seal(operation);
            Assert.IsFalse(denied.Ok);
            Assert.AreEqual("member_unavailable", denied.Reason);
            Assert.IsTrue((await world.Finish(operation)).Ok);
            world.AssertNoMissionRequests();
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task OwnerDisconnectRevokesBeforeSealWithoutWaitingForPresence(bool armed)
        {
            using var world = new Fixture([1, 2]);
            MissionTeamOpen operation = await world.Open();
            await world.CompleteStage(operation, MissionTeamStep.Prepare);
            if (armed)
                await world.CompleteStage(operation, MissionTeamStep.Arm);

            Assert.IsTrue((await world.NoticeDisconnect(operation, 2)).Ok);
            world.Presence(2);
            Assert.IsFalse(world.State.View(2)!.Value.LinkDead);
            Assert.AreEqual("acceptance_closed", (await world.Send(operation, 2, MissionTeamStep.Arm)).Reason);
            Assert.AreEqual("operation_unavailable", (await world.Seal(operation)).Reason);
            Assert.AreEqual("acceptance_not_sealed", (await world.Send(operation, 2, MissionTeamStep.Publish)).Reason);
            Assert.IsTrue((await world.Finish(operation)).Ok);
            world.AssertNoMissionRequests();
        }

        [TestMethod]
        public async Task OwnerDisconnectAfterSealPreservesFrozenPublication()
        {
            using var world = new Fixture([1, 2]);
            MissionTeamOpen operation = await world.Open();
            await world.CompleteStage(operation, MissionTeamStep.Prepare);
            await world.CompleteStage(operation, MissionTeamStep.Arm);
            Assert.IsTrue((await world.Seal(operation)).Ok);

            Assert.IsTrue((await world.NoticeDisconnect(operation, 2)).Ok);
            world.Presence(2, linkDead: true);
            Assert.IsTrue((await world.Seal(operation)).Ok);
            await world.CompleteStage(operation, MissionTeamStep.Publish);
            Assert.IsTrue((await world.Finish(operation)).Ok);
            world.AssertNoMissionRequests();
        }

        [TestMethod]
        public async Task UnrelatedOwnerOrStaleLeaseAndOperationCannotRevokeCurrentGrant()
        {
            using var world = new Fixture([1, 2]);
            MissionTeamOpen former = await world.Open();
            LeaseToken oldToken = world.State.View(2)!.Value.Token.Clone();
            Assert.IsTrue((await world.Finish(former)).Ok);
            world.ReconnectPeer();

            MissionTeamOpen current = await world.Open();
            await world.CompleteStage(current, MissionTeamStep.Prepare);
            await world.CompleteStage(current, MissionTeamStep.Arm);
            Assert.IsFalse((await world.NoticeDisconnect(current, 2, caller: world.West)).Ok);
            Assert.IsFalse((await world.NoticeDisconnect(current, 2, token: oldToken)).Ok);
            Assert.IsTrue((await world.NoticeDisconnect(former, 2)).Ok);
            Assert.IsTrue((await world.Seal(current)).Ok);
            await world.CompleteStage(current, MissionTeamStep.Publish);
            Assert.IsTrue((await world.Finish(current)).Ok);
            world.AssertNoMissionRequests();
        }

        [TestMethod]
        public async Task LatePrepareFromChangedOwnerDoesNotAuthorizeAnArmOrCommit()
        {
            using var world = new Fixture([1, 2]);
            MissionTeamOpen operation = await world.Open();
            await world.Complete(operation, 1, MissionTeamStep.Prepare);
            Task<MissionTeamResponse> pending = world.Send(operation, 2, MissionTeamStep.Prepare);
            ServiceRequest captured = await world.NextRequest(world.East, operation, 2, MissionTeamStep.Prepare);
            world.TransferPeer(claim: true);
            Fixture.Acknowledge(world.East, captured);
            await pending;

            MissionTeamResponse denied = await world.Send(operation, 2, MissionTeamStep.Arm);
            Assert.IsFalse(denied.Ok);
            Assert.AreEqual("member_unavailable", denied.Reason);
            Assert.IsFalse((await world.Seal(operation)).Ok);
            Assert.IsTrue((await world.Finish(operation)).Ok);
            world.AssertNoMissionRequests();
        }

        [TestMethod]
        public async Task LostPrepareAndDelayedDuplicateRepliesCannotOverwriteAResentStage()
        {
            using var world = new Fixture([1, 2]);
            MissionTeamOpen operation = await world.Open();
            MissionTeamOpen duplicateOpen = operation.Clone();
            Assert.AreEqual((await world.SendOpen(operation)).CommitDeadlineUtcTicks,
                (await world.SendOpen(duplicateOpen)).CommitDeadlineUtcTicks);
            MissionTeamOpen contending = world.Request();
            MissionTeamOpened refused = await world.SendOpen(contending);
            Assert.IsFalse(refused.Ok);
            Assert.AreEqual("acceptance_pending", refused.Reason);

            await world.Complete(operation, 1, MissionTeamStep.Prepare);
            using var lostAck = new CancellationTokenSource();
            Task<MissionTeamResponse> lost = world.Send(operation, 2, MissionTeamStep.Prepare, cancellation: lostAck.Token);
            ServiceRequest original = await world.NextRequest(world.East, operation, 2, MissionTeamStep.Prepare);
            MissionTeamResponse overlap = await world.Send(operation, 2, MissionTeamStep.Prepare);
            Assert.AreEqual("request_pending", overlap.Reason);
            lostAck.Cancel();
            Assert.AreEqual("owner_did_not_respond", (await lost).Reason);
            Assert.AreEqual("members_not_prepared", (await world.Send(operation, 1, MissionTeamStep.Arm)).Reason);
            Assert.AreEqual("payload_changed",
                (await world.Send(operation, 2, MissionTeamStep.Prepare, payload: "different")).Reason);

            Task<MissionTeamResponse> retry = world.Send(operation, 2, MissionTeamStep.Prepare);
            ServiceRequest resent = await world.NextRequest(world.East, operation, 2, MissionTeamStep.Prepare);
            Assert.AreNotEqual(original.RequestId, resent.RequestId);
            Assert.AreEqual(original.MissionTeam, resent.MissionTeam);
            Fixture.Acknowledge(world.East, original, "obsolete");
            Assert.IsFalse(retry.IsCompleted, "The obsolete request id cannot complete the resend.");
            Fixture.Acknowledge(world.East, resent, "retained-plan");
            Assert.AreEqual("retained-plan", (await retry).Payload);
            Assert.AreEqual("retained-plan", (await world.Send(operation, 2, MissionTeamStep.Prepare)).Payload);
            world.AssertNoMissionRequests();

            await world.CompleteStage(operation, MissionTeamStep.Arm);
            Assert.IsTrue((await world.Seal(operation)).Ok);
        }

        [TestMethod]
        public async Task LostSealReplyAndDuplicateSealKeepOneBoundedOwnershipFence()
        {
            using var world = new Fixture([1, 2]);
            MissionTeamOpen operation = await world.Open();
            await world.CompleteStage(operation, MissionTeamStep.Prepare);
            await world.CompleteStage(operation, MissionTeamStep.Arm);
            // The first Seal executes in World. Its result is deliberately discarded at this boundary.
            await world.Seal(operation);
            Assert.AreEqual("mission_acceptance_pending", world.TransferPeer(claim: false, expected: false).Reason);
            Assert.AreEqual("acceptance_pending", (await world.Finish(operation)).Reason);
            Assert.IsTrue((await world.Seal(operation)).Ok);
            await world.CompleteStage(operation, MissionTeamStep.Publish);
            Assert.IsTrue((await world.Finish(operation)).Ok);
            Assert.IsFalse((await world.Seal(operation)).Ok);
            Assert.IsTrue(world.TransferPeer(claim: false).Accepted);
        }

        [TestMethod]
        public async Task LostSealReplyCanAbortWithoutAdmittingPublicationOrLeavingAStaleFence()
        {
            using var world = new Fixture([1, 2]);
            MissionTeamOpen operation = await world.Open();
            await world.CompleteStage(operation, MissionTeamStep.Prepare);
            await world.CompleteStage(operation, MissionTeamStep.Arm);
            await world.Seal(operation);

            await world.CompleteStage(operation, MissionTeamStep.Abort);
            Assert.AreEqual("acceptance_not_sealed", (await world.Send(operation, 1, MissionTeamStep.Publish)).Reason);
            Assert.IsTrue((await world.Finish(operation)).Ok);
            Assert.IsTrue(world.TransferPeer(claim: false).Accepted);
        }

        [TestMethod]
        public async Task ASecondAuthenticatedZoneCannotSealOrFinishTheCoordinatorsOperation()
        {
            using var world = new Fixture([1, 2]);
            MissionTeamOpen operation = await world.Open();
            await world.CompleteStage(operation, MissionTeamStep.Prepare);
            await world.CompleteStage(operation, MissionTeamStep.Arm);
            Assert.AreEqual("operation_unavailable", (await world.Seal(operation, world.East)).Reason);
            Assert.AreEqual("operation_unavailable", (await world.Finish(operation, world.East)).Reason);
            Assert.IsTrue((await world.Seal(operation)).Ok);
        }

        [TestMethod]
        public async Task DisconnectedCoordinatorCannotSealAfterOnePreparedOwnerStops()
        {
            using var world = new Fixture([1, 2]);
            MissionTeamOpen operation = await world.Open();
            await world.CompleteStage(operation, MissionTeamStep.Prepare);
            Task<MissionTeamResponse> pending = world.Send(operation, 2, MissionTeamStep.Arm);
            ServiceRequest captured = await world.NextRequest(world.East, operation, 2, MissionTeamStep.Arm);
            world.Drop(world.West);
            Fixture.Acknowledge(world.East, captured);
            await pending;

            Assert.IsFalse((await world.Seal(operation)).Ok);
            Assert.IsFalse((await world.Send(operation, 1, MissionTeamStep.Publish)).Ok);
            world.AssertNoMissionRequests();
        }

        [TestMethod]
        public async Task RestartDuringPrepareCannotAuthorizeOperationInNewWorld()
        {
            using var original = new Fixture([1, 2]);
            MissionTeamOpen former = await original.Open();
            await original.Complete(former, 1, MissionTeamStep.Prepare);
            Task<MissionTeamResponse> interrupted = original.Send(former, 2, MissionTeamStep.Prepare);
            ServiceRequest captured = await original.NextRequest(original.East, former, 2, MissionTeamStep.Prepare);
            original.Drop(original.East);
            original.Drop(original.West);
            Assert.AreEqual("owner_did_not_respond", (await interrupted).Reason);

            using var restarted = new Fixture([1, 2]);
            Assert.AreEqual(former.TeamId, restarted.Roster().TeamId, "Exercise the same published team identity.");
            MissionTeamOpen next = await restarted.Open();
            MissionTeamResponse delayed = await restarted.Send(former, 2, MissionTeamStep.Arm);
            Assert.AreEqual("operation_unavailable", delayed.Reason);
            Assert.AreEqual("operation_unavailable", (await restarted.Seal(former)).Reason);
            Assert.AreEqual("operation_unavailable", (await restarted.Finish(former)).Reason);

            Task<MissionTeamResponse> preparation = restarted.Send(next, 2, MissionTeamStep.Prepare);
            ServiceRequest current = await restarted.NextRequest(restarted.East, next, 2, MissionTeamStep.Prepare);
            Fixture.Acknowledge(original.East, captured, "obsolete");
            Assert.IsFalse(preparation.IsCompleted);
            Fixture.Acknowledge(restarted.East, current);
            Assert.IsTrue((await preparation).Ok);
            await restarted.Complete(next, 1, MissionTeamStep.Prepare);
            await restarted.CompleteStage(next, MissionTeamStep.Arm);
            Assert.IsTrue((await restarted.Seal(next)).Ok);
        }

        [TestMethod]
        public async Task ExpiredSealedOperationReleasesFenceWithoutAuthorizingItsSuccessor()
        {
            using var world = new Fixture([1, 2]);
            MissionTeamOpen former = await world.Open();
            await world.CompleteStage(former, MissionTeamStep.Prepare);
            await world.CompleteStage(former, MissionTeamStep.Arm);
            Assert.IsTrue((await world.Seal(former)).Ok);

            world.Elapse(TimeSpan.FromSeconds(11));
            Assert.IsFalse((await world.Seal(former)).Ok);
            Assert.AreEqual("mission_acceptance_pending", world.TransferPeer(claim: false, expected: false).Reason);
            world.Elapse(TimeSpan.FromSeconds(8));
            world.State.Sweep();
            MissionTeamOpen next = await world.Open();
            Assert.IsFalse((await world.Finish(former)).Ok);
            Assert.IsFalse((await world.Send(former, 2, MissionTeamStep.Abort)).Ok);
            Assert.IsFalse((await world.Seal(next)).Ok);
            world.AssertNoMissionRequests();

            await world.CompleteStage(next, MissionTeamStep.Prepare);
            await world.CompleteStage(next, MissionTeamStep.Arm);
            Assert.IsTrue((await world.Seal(next)).Ok);
        }

        sealed class Fixture : IDisposable
        {
            const string FixtureToken = "world-mission-race-fixture";
            const int WestPlayfield = 100;
            const int EastPlayfield = 200;
            readonly Dictionary<int, LeaseToken> _leases = new();
            readonly TeamsService _rpc;
            readonly TokenInterceptor _auth;
            long _now;

            public Fixture(int[] team, bool recoverOversized = false)
            {
                var options = new WorldOptions
                {
                    ListenAddress = IPAddress.Loopback,
                    Port = 7600,
                    StatusPort = 0,
                    LeaseTtl = TimeSpan.FromSeconds(15),
                    LeaseGrace = TimeSpan.FromSeconds(30),
                    Heartbeat = TimeSpan.FromSeconds(5),
                    HandoffLifetime = TimeSpan.FromSeconds(30),
                    Token = FixtureToken
                };
                State = new WorldState(options, NullLogger<WorldState>.Instance, () => _now);
                Teams = new TeamRegistry(State, NullLogger<TeamRegistry>.Instance, () => _now);
                _rpc = new TeamsService(State, Teams);
                _auth = new TokenInterceptor(options);

                West = Register("west", WestPlayfield, [1, 3, 5, 7]);
                East = Register("east", EastPlayfield, [2, 4, 6, 8]);
                if (recoverOversized)
                {
                    var restored = new TeamState { TeamId = 123, Leader = 1, CoordinationLevel = 1 };
                    restored.Members.Add(team.Select(id => new TeamMember { CharacterId = id }));
                    Teams.Reconcile(West, [restored], recovering: true);
                }
                Elapse(State.Options.RecoveryWindow);
                State.Sweep();
                if (!recoverOversized)
                    foreach (int peer in team.Skip(1))
                        Join(peer);
            }

            public WorldState State { get; }
            public TeamRegistry Teams { get; }
            public ServiceInstance West { get; }
            public ServiceInstance East { get; private set; }

            ServiceInstance Register(string name, int field, int[] characters, string previousSession = "")
            {
                var instance = new ServiceInstance(name, ServiceRole.RoleZone, Guid.NewGuid().ToString("N"), _now);
                var registration = new Register
                {
                    Instance = name,
                    Role = ServiceRole.RoleZone,
                    Game = new Endpoint { Address = "127.0.0.1", Port = 7501 },
                    PreviousSession = previousSession
                };
                foreach (int id in characters)
                {
                    var lease = new LeaseAssertion { CharacterId = id, PlayfieldId = field, Name = "Fixture" + id };
                    if (_leases.TryGetValue(id, out LeaseToken? token)) lease.Token = token;
                    registration.Leases.Add(lease);
                }
                RegisterAccepted accepted = State.Register(instance, registration);
                Assert.AreEqual(characters.Length, accepted.Leases.Count);
                foreach (LeaseAssertion lease in accepted.Leases)
                {
                    _leases[lease.CharacterId] = lease.Token;
                    Presence(lease.CharacterId, level: 100 + lease.CharacterId);
                }
                State.AfterRegister();
                return instance;
            }

            public void Elapse(TimeSpan elapsed)
            {
                _now += (long)elapsed.TotalMilliseconds;
                State.Heartbeat(West, new Heartbeat { Sequence = (ulong)_now });
                State.Heartbeat(East, new Heartbeat { Sequence = (ulong)_now });
            }

            public void Join(int peer)
            {
                Command(1, TeamOp.TeamInvite, peer);
                Command(peer, TeamOp.TeamAccept, 1);
            }

            public TeamCommandReply Command(int actor, TeamOp op, int target = 0, bool expected = true)
            {
                TeamCommandReply response = Teams.Command(State.OwnerOf(actor)!, new TeamCommand
                {
                    Actor = actor, Op = op, Target = target, ConfirmedRange = true
                });
                Assert.AreEqual(expected, response.Ok, response.Text + " " + response.Feedback);
                return response;
            }

            public TeamState Roster()
            {
                Command(1, TeamOp.TeamSync);
                TeamState? roster = null;
                while (West.Outbound.TryRead(out WorldToService? message))
                {
                    Assert.IsNull(message.Request);
                    if (message.Team?.Update is { Sync: true, Team: { } team })
                        roster = team;
                }
                return roster ?? throw new AssertFailedException("World did not publish the authorized roster.");
            }

            public MissionTeamOpen Request()
            {
                TeamState team = Roster();
                var open = new MissionTeamOpen { OperationId = Guid.NewGuid().ToString("N"), Actor = 1, TeamId = team.TeamId };
                open.Members.Add(team.Members.Select(member => member.CharacterId));
                return open;
            }

            public async Task<MissionTeamOpen> Open()
            {
                MissionTeamOpen open = Request();
                MissionTeamOpened result = await SendOpen(open);
                Assert.IsTrue(result.Ok, result.Reason);
                return open;
            }

            public Task<MissionTeamOpened> SendOpen(MissionTeamOpen request) => Invoke(request, _rpc.OpenMissionAcceptance);

            public Task<TeamCommandReply> NoticeDisconnect(MissionTeamOpen open, int characterId,
                ServiceInstance? caller = null, LeaseToken? token = null)
                => Invoke(new TeamCommand
                {
                    Actor = characterId,
                    Op = TeamOp.TeamDisconnect,
                    MissionRevocation = new MissionTeamRevocation
                    {
                        OperationId = open.OperationId,
                        Token = token ?? _leases[characterId]
                    }
                }, _rpc.Command, caller: caller ?? State.OwnerOf(characterId));

            public Task<Ack> Seal(MissionTeamOpen open, ServiceInstance? caller = null)
                => Invoke(new MissionTeamOperation { OperationId = open.OperationId }, _rpc.SealMissionAcceptance, caller: caller);

            public Task<Ack> Finish(MissionTeamOpen open, ServiceInstance? caller = null)
                => Invoke(new MissionTeamOperation { OperationId = open.OperationId }, _rpc.FinishMissionAcceptance, caller: caller);

            public Task<MissionTeamResponse> Send(MissionTeamOpen open, int characterId, MissionTeamStep step,
                string? payload = null, CancellationToken cancellation = default)
                => Invoke(new MissionTeamSend
                {
                    OperationId = open.OperationId, CharacterId = characterId, Step = step,
                    Payload = payload ?? "fixture-" + step
                }, _rpc.SendMissionAcceptance, cancellation);

            Task<TResponse> Invoke<TRequest, TResponse>(TRequest request,
                UnaryServerMethod<TRequest, TResponse> handler, CancellationToken cancellation = default, ServiceInstance? caller = null)
                where TRequest : class
                where TResponse : class
                => _auth.UnaryServerHandler(request, new SessionContext((caller ?? West).Session, cancellation), handler);

            public async Task CompleteStage(MissionTeamOpen open, MissionTeamStep step)
            {
                foreach (int id in open.Members)
                    await Complete(open, id, step);
            }

            public async Task Complete(MissionTeamOpen open, int id, MissionTeamStep step)
            {
                Task<MissionTeamResponse> pending = Send(open, id, step);
                ServiceRequest request = await NextRequest(State.OwnerOf(id)!, open, id, step);
                Acknowledge(State.OwnerOf(id)!, request);
                Assert.IsTrue((await pending).Ok);
            }

            public async Task<ServiceRequest> NextRequest(ServiceInstance owner, MissionTeamOpen open, int id, MissionTeamStep step)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                while (await owner.Outbound.WaitToReadAsync(timeout.Token))
                {
                    if (!owner.Outbound.TryRead(out WorldToService? message) || message.Request is not { } request)
                        continue;
                    Assert.AreEqual(open.OperationId, request.MissionTeam.OperationId);
                    Assert.AreEqual(id, request.MissionTeam.CharacterId);
                    Assert.AreEqual(step, request.MissionTeam.Step);
                    Assert.AreEqual(_leases[id], request.MissionTeam.Token);
                    CollectionAssert.AreEqual(open.Members.ToArray(), request.MissionTeam.Members.ToArray());
                    return request;
                }
                throw new AssertFailedException("The registered Zone peer closed before the mission stage arrived.");
            }

            public static void Acknowledge(ServiceInstance owner, ServiceRequest request, string payload = "")
                => owner.CompleteRequest(new ServiceReply
                {
                    RequestId = request.RequestId, MissionTeam = new MissionTeamResponse { Ok = true, Payload = payload }
                });

            public void AssertNoMissionRequests()
            {
                foreach (ServiceInstance owner in new[] { West, East })
                    while (owner.Outbound.TryRead(out WorldToService? message))
                        Assert.IsNull(message.Request);
            }

            public void Presence(int id, bool linkDead = false, int? level = null)
            {
                ServiceInstance owner = State.OwnerOf(id)!;
                int characterLevel = level ?? 100 + id;
                Assert.IsTrue(State.UpdatePresence(owner, new PresenceUpdate
                {
                    CharacterId = id, Token = _leases[id], PlayfieldId = owner.Name == "west" ? WestPlayfield : EastPlayfield,
                    Level = characterLevel, Card = new PlayerCard { Level = characterLevel }, LinkDead = linkDead
                }).Ok);
            }

            public TransferReply TransferPeer(bool claim, bool expected = true)
            {
                Route(West, WestPlayfield);
                var ticket = new ClaimRequest { CharacterId = 2, Cookie1 = 4321, Cookie2 = 1234 };
                TransferReply transfer = State.BeginTransfer(East, new TransferRequest
                {
                    CharacterId = 2, Token = _leases[2], Cookie1 = ticket.Cookie1, Cookie2 = ticket.Cookie2,
                    Envelope = new TransferEnvelope { DestinationPlayfield = WestPlayfield }
                });
                Assert.AreEqual(expected, transfer.Accepted, transfer.Reason);
                if (claim)
                {
                    ClaimReply result = State.Claim(West, ticket);
                    Assert.IsTrue(result.Accepted, result.Reason);
                    Assert.AreEqual(ClaimKind.ClaimTransfer, result.Kind);
                    Assert.AreNotEqual(_leases[2], result.Token);
                    _leases[2] = result.Token;
                    Presence(2);
                }
                return transfer;
            }

            public void ReconnectPeer()
            {
                Presence(2, linkDead: true);
                Route(East, EastPlayfield);
                const string account = "fixture-reconnect-peer";
                SelectCharacterReply ticket = State.SelectCharacter(new SelectCharacterRequest
                {
                    Account = account, Generation = State.BeginLogin(account), CharacterId = 2, StoredPlayfield = EastPlayfield
                });
                Assert.IsTrue(ticket.Accepted, ticket.Reason);
                ClaimReply result = State.Claim(East, new ClaimRequest
                {
                    CharacterId = 2, Cookie1 = ticket.Cookie1, Cookie2 = ticket.Cookie2
                });
                Assert.IsTrue(result.Accepted, result.Reason);
                Assert.AreEqual(ClaimKind.ClaimReconnect, result.Kind);
                Assert.AreNotEqual(_leases[2], result.Token);
                _leases[2] = result.Token;
                Presence(2);
            }

            void Route(ServiceInstance instance, int field)
            {
                ResolveReply route = State.Resolve(new ResolveRequest { PlayfieldId = field, Affinity = instance.Name });
                Assert.IsTrue(route.Accepted, route.Reason);
                Assert.AreEqual(instance.Name, route.Instance);
            }

            public void Drop(ServiceInstance instance)
            {
                State.Disconnected(instance);
                instance.Close();
            }

            public void ReregisterEast()
            {
                Drop(East);
                East = Register(East.Name, EastPlayfield, [2, 4, 6, 8], East.Session);
            }

            public void Dispose()
            {
                West.Close();
                East.Close();
            }

            sealed class SessionContext(string session, CancellationToken cancellation) : ServerCallContext
            {
                readonly Metadata _request = new() { { WorldChannel.TokenHeader, FixtureToken }, { WorldChannel.SessionHeader, session } };

                protected override string MethodCore => "fixture-world-mission-race";
                protected override string HostCore => "localhost";
                protected override string PeerCore => "fixture-world-owner";
                protected override DateTime DeadlineCore => DateTime.MaxValue;
                protected override Metadata RequestHeadersCore => _request;
                protected override CancellationToken CancellationTokenCore => cancellation;
                protected override Metadata ResponseTrailersCore { get; } = new();
                protected override Status StatusCore { get; set; }
                protected override WriteOptions? WriteOptionsCore { get; set; }
                protected override AuthContext AuthContextCore => throw new NotSupportedException();
                protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options)
                    => throw new NotSupportedException();
                protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
            }
        }
    }
}
