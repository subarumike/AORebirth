namespace ZoneEngine_New.Tests
{
    using System;
    using System.Net;
    using System.Text.Json;

    using AORebirth.World.Contracts.V1;

    using Microsoft.Extensions.Logging.Abstractions;
    using Microsoft.VisualStudio.TestTools.UnitTesting;

    using WorldEngine;
    using WorldEngine.State;

    using ZoneEngine_New.Core.Quests.Dungeons;

    [TestClass]
    public sealed class MissionDungeonRoutingReleaseTests
    {
        const int Dungeon = QuestDungeonIds.FirstPlayfield + 42;
        const int Outdoor = 800;
        const int GuardMs = 30_000;

        [DataTestMethod]
        [DataRow(7_600)]
        [DataRow(31_000)]
        public void DisposedAssignmentIsReleasedWhenItsHandoffGuardPermits(int unloadAfterMs)
        {
            var fixture = new Fixture();
            ulong assignment = fixture.Route(Dungeon);
            fixture.Elapsed += unloadAfterMs;
            fixture.Heartbeat(fixture.Zone, release: Retirement(assignment));
            Assert.AreEqual(assignment, fixture.Assignment(Dungeon));
            Assert.IsTrue(fixture.Pending());

            if (unloadAfterMs < GuardMs)
            {
                fixture.Elapsed += GuardMs - unloadAfterMs - 1;
                fixture.World.Sweep();
                Assert.AreEqual(assignment, fixture.Assignment(Dungeon));
                fixture.Elapsed++;
            }

            fixture.World.Sweep();
            Assert.IsNull(fixture.Assignment(Dungeon));
        }

        [TestMethod]
        public void AReusedAssignmentIsCancelledByItsNextAuthoritativeLoadedSnapshot()
        {
            var fixture = new Fixture();
            ulong assignment = fixture.Route(Dungeon);
            fixture.Heartbeat(fixture.Zone, release: Retirement(assignment));
            Assert.IsTrue(fixture.Pending());

            Assert.AreEqual(assignment, fixture.Route(Dungeon));
            fixture.Heartbeat(fixture.Zone, loaded: Dungeon);
            Assert.IsFalse(fixture.Pending());
            fixture.Elapsed += GuardMs;
            fixture.World.Sweep();
            Assert.AreEqual(assignment, fixture.Assignment(Dungeon));

            fixture.Heartbeat(fixture.Zone, release: Retirement(assignment));
            fixture.World.Sweep();
            Assert.IsNull(fixture.Assignment(Dungeon));
        }

        [TestMethod]
        public void StaleGenerationEpochAndOwnerCannotReleaseANewerAssignment()
        {
            var fixture = new Fixture();
            ulong old = fixture.Route(Dungeon);
            fixture.Elapsed += GuardMs;
            Assert.IsTrue(fixture.World.ReleasePlayfield(fixture.Zone, new PlayfieldReleaseRequest
            {
                PlayfieldId = Dungeon,
                Assignment = old
            }).Ok);
            ulong current = fixture.Route(Dungeon);
            Assert.AreNotEqual(old, current);

            fixture.Heartbeat(fixture.Zone, release: Retirement(old));
            fixture.Heartbeat(fixture.Zone, release: Retirement(0));
            fixture.Heartbeat(fixture.AddZone("other"), release: Retirement(current));
            Assert.IsFalse(fixture.Pending());

            fixture.Reconnect(fixture.World.Epoch - 1, Retirement(current));
            fixture.Heartbeat(fixture.Zone);
            fixture.Elapsed += GuardMs;
            fixture.World.Sweep();
            Assert.AreEqual(current, fixture.Assignment(Dungeon));
            Assert.IsFalse(fixture.Pending());
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void ReconnectKeepsTheProtectedGenerationUntilAValidLoadSnapshot(bool worldAlreadyAcknowledged)
        {
            var fixture = new Fixture();
            ulong assignment = fixture.Route(Dungeon);
            if (worldAlreadyAcknowledged)
                fixture.Heartbeat(fixture.Zone, release: Retirement(assignment));
            fixture.Reconnect(fixture.World.Epoch, worldAlreadyAcknowledged ? null : Retirement(assignment));
            Assert.AreEqual(assignment, fixture.Assignment(Dungeon));
            Assert.IsTrue(fixture.Pending());

            fixture.Elapsed += GuardMs;
            fixture.World.Sweep();
            Assert.AreEqual(assignment, fixture.Assignment(Dungeon));
            fixture.Heartbeat(fixture.Zone, unavailable: true);
            fixture.World.Sweep();
            Assert.AreEqual(assignment, fixture.Assignment(Dungeon));

            fixture.Heartbeat(fixture.Zone);
            fixture.World.Sweep();
            Assert.IsNull(fixture.Assignment(Dungeon));
        }

        [TestMethod]
        public void InFlightTransferAndLinkDeadDestinationLeaseProtectTheAssignment()
        {
            var fixture = new Fixture();
            ServiceInstance source = fixture.AddZone("source");
            ulong assignment = fixture.Route(Dungeon);
            ClaimReply sourceClaim = fixture.Login(source, 67, Outdoor);
            TransferReply transfer = fixture.World.BeginTransfer(source, new TransferRequest
            {
                CharacterId = 67,
                Cookie1 = 321,
                Cookie2 = 123,
                Token = sourceClaim.Token,
                Envelope = new TransferEnvelope { DestinationPlayfield = Dungeon }
            });
            Assert.IsTrue(transfer.Accepted, transfer.Reason);
            fixture.Heartbeat(fixture.Zone, release: Retirement(assignment));

            fixture.Elapsed += GuardMs - 1;
            fixture.World.Sweep();
            Assert.AreEqual(assignment, fixture.Assignment(Dungeon));
            ClaimReply claim = fixture.World.Claim(fixture.Zone,
                new ClaimRequest { CharacterId = 67, Cookie1 = 321, Cookie2 = 123 });
            Assert.IsTrue(claim.Accepted, claim.Reason);
            Assert.IsTrue(fixture.World.UpdatePresence(fixture.Zone, new PresenceUpdate
            {
                CharacterId = 67,
                Token = claim.Token,
                PlayfieldId = Dungeon,
                LinkDead = true
            }).Ok);

            fixture.Elapsed++;
            fixture.World.Sweep();
            Assert.AreEqual(assignment, fixture.Assignment(Dungeon));

            Assert.IsTrue(fixture.World.Release(fixture.Zone, new ReleaseRequest
            {
                CharacterId = 67,
                Token = claim.Token
            }).Ok);
            fixture.World.Sweep();
            Assert.IsNull(fixture.Assignment(Dungeon));
        }

        [TestMethod]
        public void ClaimedLoginProtectsItsDestinationBeforeFirstPresenceProjection()
        {
            var fixture = new Fixture();
            ulong assignment = fixture.Route(Dungeon);
            fixture.Heartbeat(fixture.Zone, release: Retirement(assignment));

            fixture.Elapsed += GuardMs - 1;
            ClaimReply claim = fixture.Login(fixture.Zone, 67, Dungeon);
            fixture.Elapsed += GuardMs;
            fixture.Heartbeat(fixture.Zone);
            fixture.World.Sweep();
            Assert.AreEqual(assignment, fixture.Assignment(Dungeon));
            Assert.IsTrue(fixture.Pending());

            Assert.IsTrue(fixture.World.UpdatePresence(fixture.Zone, new PresenceUpdate
            {
                CharacterId = 67,
                Token = claim.Token,
                PlayfieldId = Outdoor
            }).Ok);
            fixture.World.Sweep();
            Assert.IsNull(fixture.Assignment(Dungeon));
        }

        [TestMethod]
        public void OrdinaryPlayfieldReleaseRetainsItsExistingImmediateContract()
        {
            var fixture = new Fixture();
            ulong assignment = fixture.Route(Outdoor);
            var request = new PlayfieldReleaseRequest { PlayfieldId = Outdoor, Assignment = assignment };
            Ack busy = fixture.World.ReleasePlayfield(fixture.Zone, request);
            Assert.IsFalse(busy.Ok);
            Assert.AreEqual("busy", busy.Reason);

            fixture.Elapsed += GuardMs;
            fixture.World.Sweep();
            Assert.AreEqual(assignment, fixture.Assignment(Outdoor));
            Assert.IsTrue(fixture.World.ReleasePlayfield(fixture.Zone, request).Ok);
            Assert.IsNull(fixture.Assignment(Outdoor));
        }

        static PlayfieldAssertion Retirement(ulong assignment) => new() { PlayfieldId = Dungeon, Assignment = assignment };

        sealed class Fixture
        {
            public Fixture()
            {
                var options = new WorldOptions
                {
                    LeaseTtl = TimeSpan.FromMinutes(2),
                    LeaseGrace = TimeSpan.FromSeconds(5),
                    HandoffLifetime = TimeSpan.FromMilliseconds(GuardMs),
                    Heartbeat = TimeSpan.FromSeconds(1),
                    ListenAddress = IPAddress.Loopback,
                    Port = 1,
                    StatusPort = 0,
                    Token = string.Empty
                };
                World = new WorldState(options, NullLogger<WorldState>.Instance, () => Elapsed);
                Elapsed = (long)options.RecoveryWindow.TotalMilliseconds;
                Zone = AddZone("host");
            }

            public long Elapsed { get; set; }

            public WorldState World { get; }

            public ServiceInstance Zone { get; private set; }

            public ServiceInstance AddZone(string name, long epoch = 0, string previous = "", PlayfieldAssertion? release = null)
            {
                var instance = new ServiceInstance(name, ServiceRole.RoleZone, Guid.NewGuid().ToString("N"), Elapsed);
                var register = new Register
                {
                    Game = new Endpoint { Address = "127.0.0.1", Port = 7500 },
                    PreferredSlot = -1,
                    PreviousSession = previous,
                    LastEpoch = epoch
                };
                if (release != null) register.DungeonReleases.Add(release);
                World.Register(instance, register);
                return instance;
            }

            public void Reconnect(long epoch, PlayfieldAssertion? release)
            {
                World.Disconnected(Zone);
                Zone = AddZone(Zone.Name, epoch, Zone.Session, release);
            }

            public void Heartbeat(ServiceInstance instance, int loaded = 0, PlayfieldAssertion? release = null, bool unavailable = false)
            {
                var heartbeat = new Heartbeat { Sequence = 1, PlayfieldLoadUnavailable = unavailable };
                if (loaded != 0) heartbeat.Playfields.Add(new PlayfieldLoad { PlayfieldId = loaded });
                if (release != null) heartbeat.DungeonReleases.Add(release);
                World.Heartbeat(instance, heartbeat);
            }

            public ulong Route(int playfieldId, ServiceInstance? owner = null)
            {
                owner ??= Zone;
                ResolveReply reply = World.Resolve(new ResolveRequest { PlayfieldId = playfieldId, Affinity = owner.Name });
                Assert.IsTrue(reply.Accepted, reply.Reason);
                Assert.AreEqual(owner.Name, reply.Instance);
                return reply.Assignment;
            }

            public ClaimReply Login(ServiceInstance owner, int characterId, int playfieldId)
            {
                Route(playfieldId, owner);
                string account = "test-" + characterId;
                SelectCharacterReply ticket = World.SelectCharacter(new SelectCharacterRequest
                {
                    Account = account,
                    Generation = World.BeginLogin(account),
                    CharacterId = characterId,
                    StoredPlayfield = playfieldId
                });
                Assert.IsTrue(ticket.Accepted, ticket.Reason);
                ClaimReply claim = World.Claim(owner, new ClaimRequest
                {
                    CharacterId = characterId,
                    Cookie1 = ticket.Cookie1,
                    Cookie2 = ticket.Cookie2
                });
                Assert.IsTrue(claim.Accepted, claim.Reason);
                return claim;
            }

            public ulong? Assignment(int playfieldId) => Playfield(playfieldId)?.GetProperty("assignment").GetUInt64();

            public bool Pending() => Playfield(Dungeon)?.GetProperty("releasePending").GetBoolean() == true;

            JsonElement? Playfield(int playfieldId)
            {
                JsonElement playfields = JsonSerializer.SerializeToElement(World.Snapshot()).GetProperty("playfields");
                foreach (JsonElement row in playfields.EnumerateArray())
                    if (row.GetProperty("playfield").GetInt32() == playfieldId)
                        return row;
                return null;
            }
        }
    }
}
