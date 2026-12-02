namespace ZoneEngine_New.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Threading.Tasks;

    using AORebirth.World.Contracts.V1;
    using Microsoft.Extensions.Logging.Abstractions;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using WorldEngine;
    using WorldEngine.State;
    using WorldEngine.Teams;

    [TestClass]
    public sealed class WorldTeamRegistryTests
    {
        const long Hour = 60 * 60 * 1000;

        [TestMethod]
        public void TeamCoordinationPublishesToBothInstancesOnlyWhenTheRankChanges()
        {
            var world = new Fixture([1, 3], [2]);
            world.Join(1, 2);
            TeamUpdate initial = world.ReadSharedUpdate();
            Assert.AreEqual(1, initial.Team.CoordinationLevel);
            Assert.AreEqual(2, initial.Joined);
            CollectionAssert.AreEqual(new[] { 161, 162 }, initial.Team.Members.Select(member => member.Card.Level).ToArray());

            world.Elapse(Hour - 1);
            world.AssertNoUpdates();
            world.Elapse(1);
            TeamUpdate advanced = world.ReadSharedUpdate();
            Assert.AreEqual(initial.Team.TeamId, advanced.Team.TeamId);
            Assert.AreEqual(2, advanced.Team.CoordinationLevel);
            Assert.IsTrue(advanced.Team.Version > initial.Team.Version);
            Assert.AreEqual(0, advanced.Joined);
            world.Elapse(0);
            world.AssertNoUpdates();

            world.Join(1, 3);
            Assert.AreEqual(2, world.ReadSharedUpdate().Team.CoordinationLevel);
            world.Elapse(Hour / 2);
            Assert.IsTrue(world.Command(2, TeamOp.TeamLeave).Ok);
            TeamUpdate departure = world.ReadSharedUpdate();
            Assert.AreEqual(2, departure.Departed);
            Assert.IsTrue(departure.NotifyLeaving);
            Assert.AreEqual(1, departure.Team.CoordinationLevel);
            CollectionAssert.AreEqual(new[] { 1, 3 }, departure.Team.Members.Select(member => member.CharacterId).ToArray());

            world.Elapse(Hour / 2);
            world.AssertNoUpdates();
            world.Elapse(Hour / 2);
            Assert.AreEqual(2, DrainUpdates(world.West).Single().Team.CoordinationLevel);
            Assert.AreEqual(0, DrainUpdates(world.East).Count);
        }

        [TestMethod]
        public void ReconnectedInstanceReceivesCurrentWorldRankAndRestartRecoversPublishedRank()
        {
            var world = new Fixture([1], [2]);
            world.Join(1, 2);
            TeamState stale = world.ReadSharedUpdate().Team;

            world.ReconnectEastAfterAdvancement(Hour * 2, stale);
            TeamUpdate synced = DrainUpdates(world.East).Single();
            Assert.IsTrue(synced.Sync);
            Assert.AreEqual(stale.TeamId, synced.Team.TeamId);
            Assert.AreEqual(3, synced.Team.CoordinationLevel);
            Assert.AreEqual(3, DrainUpdates(world.West).Single().Team.CoordinationLevel);

            var restarted = new Fixture([1], [2], synced.Team);
            List<TeamUpdate> recoveredWest = DrainUpdates(restarted.West);
            List<TeamUpdate> recoveredEast = DrainUpdates(restarted.East);
            Assert.AreEqual(2, recoveredWest.Count);
            Assert.AreEqual(2, recoveredEast.Count);
            TeamState recoveredTeam = recoveredWest[0].Team;
            Assert.IsTrue(recoveredWest.Concat(recoveredEast).All(update => update.Sync && update.Team.Equals(recoveredTeam)));
            Assert.AreEqual(synced.Team.TeamId, recoveredTeam.TeamId);
            Assert.AreEqual(3, recoveredTeam.CoordinationLevel);
            CollectionAssert.AreEqual(new[] { 1, 2 }, recoveredTeam.Members.Select(member => member.CharacterId).ToArray());

            restarted.Elapse(Hour - 1);
            restarted.AssertNoUpdates();
            restarted.Elapse(1);
            Assert.AreEqual(4, restarted.ReadSharedUpdate().Team.CoordinationLevel);
            restarted.Elapse(Hour * 8);
            Assert.AreEqual(5, restarted.ReadSharedUpdate().Team.CoordinationLevel);
            restarted.Elapse(Hour * 8);
            restarted.AssertNoUpdates();
        }

        [TestMethod]
        public async Task OnlyOnePendingCrossInstanceAcceptanceCanTakeTheSixthSlot()
        {
            var world = new Fixture([1, 3, 5, 7], [2, 4, 6, 8]);
            for (int character = 2; character <= 5; character++)
            {
                world.Join(1, character);
                world.ReadSharedUpdate();
            }

            Assert.IsTrue(world.Command(1, TeamOp.TeamInvite, 6).Ok);
            Assert.IsTrue(world.Command(1, TeamOp.TeamInvite, 7).Ok);
            TeamCommandReply[] results = await Task.WhenAll(
                Task.Run(() => world.Command(6, TeamOp.TeamAccept, 1)),
                Task.Run(() => world.Command(7, TeamOp.TeamAccept, 1)));

            Assert.AreEqual(1, results.Count(reply => reply.Ok));
            Assert.AreEqual("Feedback_TargetTeamFull", results.Single(reply => !reply.Ok).Feedback);
            int joined = results[0].Ok ? 6 : 7;
            TeamUpdate update = world.ReadSharedUpdate();
            Assert.AreEqual(joined, update.Joined);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5, joined }, update.Team.Members.Select(member => member.CharacterId).ToArray());
            TeamCommandReply furtherInvite = world.Command(1, TeamOp.TeamInvite, 8);
            Assert.IsFalse(furtherInvite.Ok);
            Assert.AreEqual("Feedback_TargetTeamFull", furtherInvite.Feedback);
            world.AssertNoUpdates();
        }

        [TestMethod]
        public void TwelveRaidMembersFillTwoGroupsWithoutOverfillingTheFirstGroup()
        {
            var world = new Fixture([1, 3, 5, 7, 9, 11], [2, 4, 6, 8, 10, 12]);
            for (int character = 2; character <= 6; character++)
            {
                world.Join(1, character);
                world.ReadSharedUpdate();
            }

            Assert.IsTrue(world.Command(1, TeamOp.TeamConvertRaid).Ok);
            Assert.IsTrue(world.ReadSharedUpdate().Team.Raid);
            for (int character = 7; character < 12; character++)
            {
                world.Join(1, character);
                world.ReadSharedUpdate();
            }
            world.Join(1, 12);
            TeamUpdate joined = world.ReadSharedUpdate();

            Assert.AreEqual(6, joined.Team.Members.Count(member => member.RaidTeam <= 0));
            Assert.AreEqual(6, joined.Team.Members.Count(member => member.RaidTeam == 1));
            TeamCommandReply full = world.Command(1, TeamOp.TeamMoveRaidMember, 7, raidTeam: 0);
            Assert.IsFalse(full.Ok);
            Assert.AreEqual("Feedback_TargetTeamFull", full.Feedback);
            world.AssertNoUpdates();

            Assert.IsTrue(world.Command(6, TeamOp.TeamLeave).Ok);
            world.ReadSharedUpdate();
            Assert.IsTrue(world.Command(1, TeamOp.TeamMoveRaidMember, 7, raidTeam: 0).Ok);
            TeamUpdate moved = world.ReadSharedUpdate();
            Assert.AreEqual(0, moved.Team.Members.Single(member => member.CharacterId == 7).RaidTeam);
            Assert.AreEqual(6, moved.Team.Members.Count(member => member.RaidTeam <= 0));
            Assert.AreEqual(5, moved.Team.Members.Count(member => member.RaidTeam == 1));
        }

        static List<TeamUpdate> DrainUpdates(ServiceInstance instance)
        {
            var updates = new List<TeamUpdate>();
            while (instance.Outbound.TryRead(out WorldToService? message))
                if (message.Team?.Update is { } update)
                    updates.Add(update);
            return updates;
        }

        sealed class Fixture
        {
            readonly WorldState _state;
            readonly TeamRegistry _teams;
            readonly int[] _eastCharacters;
            long _now;

            public Fixture(int[] westCharacters, int[] eastCharacters, TeamState? recovered = null)
            {
                _eastCharacters = eastCharacters;
                var options = new WorldOptions
                {
                    ListenAddress = IPAddress.Loopback,
                    Port = 7600,
                    StatusPort = 0,
                    LeaseTtl = TimeSpan.FromSeconds(15),
                    LeaseGrace = TimeSpan.FromSeconds(30),
                    Heartbeat = TimeSpan.FromSeconds(5),
                    HandoffLifetime = TimeSpan.FromSeconds(30),
                    Token = string.Empty
                };
                _state = new WorldState(options, NullLogger<WorldState>.Instance, () => _now);
                _teams = new TeamRegistry(_state, NullLogger<TeamRegistry>.Instance, () => _now);
                West = RegisterZone("west", "west-1", westCharacters, 100);
                East = RegisterZone("east", "east-1", eastCharacters, 200);
                if (recovered != null)
                {
                    Assert.IsTrue(_state.IsRecovering);
                    _teams.Reconcile(West, [recovered], recovering: true);
                    _teams.Reconcile(East, [recovered], recovering: true);
                }
            }

            public ServiceInstance West { get; }
            public ServiceInstance East { get; private set; }

            public TeamCommandReply Command(int actor, TeamOp op, int target = 0, int raidTeam = 0)
                => _teams.Command(_state.OwnerOf(actor)!, new TeamCommand
                {
                    Actor = actor,
                    Op = op,
                    Target = target,
                    RaidTeam = raidTeam,
                    ConfirmedRange = true
                });

            public void Join(int inviter, int invitee)
            {
                Assert.IsTrue(Command(inviter, TeamOp.TeamInvite, invitee).Ok);
                Assert.IsTrue(Command(invitee, TeamOp.TeamAccept, inviter).Ok);
            }

            public void Elapse(long milliseconds)
            {
                _now += milliseconds;
                _teams.AdvanceTeamLevels();
            }

            public void ReconnectEastAfterAdvancement(long milliseconds, TeamState oldSnapshot)
            {
                _state.Disconnected(East);
                East.Close();
                Elapse(milliseconds);
                East = RegisterZone(East.Name, "east-2", _eastCharacters, 200, East.Session, oldSnapshot);
            }

            public TeamUpdate ReadSharedUpdate()
            {
                TeamUpdate west = DrainUpdates(West).Single();
                TeamUpdate east = DrainUpdates(East).Single();
                Assert.AreEqual(west, east);
                return west;
            }

            public void AssertNoUpdates()
            {
                Assert.AreEqual(0, DrainUpdates(West).Count);
                Assert.AreEqual(0, DrainUpdates(East).Count);
            }

            ServiceInstance RegisterZone(string name, string session, int[] characters, int playfield,
                string previousSession = "", TeamState? asserted = null)
            {
                var instance = new ServiceInstance(name, ServiceRole.RoleZone, session, _now);
                var register = new Register
                {
                    Instance = name,
                    Role = ServiceRole.RoleZone,
                    Game = new Endpoint { Address = "127.0.0.1", Port = 7501 },
                    PreviousSession = previousSession
                };
                foreach (int id in characters)
                    register.Leases.Add(new LeaseAssertion { CharacterId = id, PlayfieldId = playfield, Name = "Player" + id });
                if (asserted != null)
                    register.Teams.Add(asserted);

                RegisterAccepted accepted = _state.Register(instance, register);
                Assert.AreEqual(characters.Length, accepted.Leases.Count);
                foreach (LeaseAssertion lease in accepted.Leases)
                    Assert.IsTrue(_state.UpdatePresence(instance, new PresenceUpdate
                    {
                        CharacterId = lease.CharacterId,
                        Token = lease.Token,
                        PlayfieldId = playfield,
                        Level = 160 + lease.CharacterId
                    }).Ok);
                _state.AfterRegister();
                _teams.Reconcile(instance, register.Teams, accepted.Recovering);
                return instance;
            }
        }
    }
}
