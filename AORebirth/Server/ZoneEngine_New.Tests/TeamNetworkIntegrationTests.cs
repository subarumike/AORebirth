namespace ZoneEngine_New.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Net.Sockets;
    using System.Reflection;
    using System.Text;
    using System.Threading.Tasks;

    using Microsoft.VisualStudio.TestTools.UnitTesting;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Helpers;
    using ZoneEngine_New.Core.Network;
    using ZoneEngine_New.Core.Playfield;
    using ZoneEngine_New.Core.Teams;

    using WirePeer = DoorNetworkIntegrationTests.WirePeer;

    /// <summary>Team actions driven at the Zone handler boundary, with production serialization and TCP delivery.</summary>
    [TestClass]
    public sealed class TeamNetworkIntegrationTests
    {
        const CharacterActionType TeamLevelAction = (CharacterActionType)0x1B;
        const int RosterCountUnit = 0x3F1;
        const string EndOfBatch = "team regression end of batch";

        [TestMethod]
        [Timeout(60000)]
        public async Task SimultaneousAcceptsAllowOneFinalMemberAndPublishNoRejectedRows()
        {
            await using var fixture = new Fixture();
            WirePeer[] peers = await fixture.ConnectPlayers(7);
            int teamId = await FormTeam(fixture, peers, 5);
            WirePeer leader = peers[0];
            WirePeer sixth = peers[5];
            WirePeer seventh = peers[6];

            await Invite(fixture.Teams, leader, sixth);
            await Invite(fixture.Teams, leader, seventh);
            var accept = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task AcceptWhenReleased(WirePeer member)
            {
                await accept.Task;
                Action(fixture.Teams, member, CharacterActionType.TeamRequestReply, leader.Player.Identity, 1);
            }
            Task first = AcceptWhenReleased(sixth);
            Task second = AcceptWhenReleased(seventh);
            accept.SetResult();
            await Task.WhenAll(first, second);

            Frame[][] batches = await ReadBatches(peers);
            TeamMemberMessage joined = Members(batches[0]).Single();
            WirePeer admitted = peers.Single(peer => peer.Player.Identity == joined.Member);
            Assert.IsTrue(ReferenceEquals(admitted, sixth) || ReferenceEquals(admitted, seventh));
            WirePeer refused = ReferenceEquals(admitted, sixth) ? seventh : sixth;
            for (int i = 0; i < 5; i++)
            {
                AssertRows(batches[i], peers[i], teamId, admitted.Player.Identity.Instance);
                AssertVisibleVitalsFollowPeerAnnouncement(batches[i], admitted.Player.Identity);
            }

            int[] acceptedIds = peers.Take(5).Append(admitted).Select(Id).ToArray();
            AssertRows(batches[Id(admitted) - 1], admitted, teamId, acceptedIds);
            AssertTeamLevels(batches[Id(admitted) - 1], admitted, 1);
            AssertRefusal(batches[Id(refused) - 1], "Feedback_TargetTeamFull");

            // Retry an already accepted invitation, then try a new invitation into a full team.
            Action(fixture.Teams, admitted, CharacterActionType.TeamRequestReply, leader.Player.Identity, 1);
            Action(fixture.Teams, leader, CharacterActionType.TeamRequestInvite, refused.Player.Identity);
            batches = await ReadBatches(peers);
            AssertRefusal(batches[0], "Feedback_TargetTeamFull");
            AssertRefusal(batches[Id(admitted) - 1]);
            Assert.IsFalse(batches[Id(refused) - 1].Any(frame => frame.Body is TeamInviteMessage
                || frame.Body is CharacterActionMessage { Action: CharacterActionType.TeamRequestInvite }));
            Assert.IsTrue(batches.All(batch => !Members(batch).Any()));

            WirePeer leaving = peers[1];
            Action(fixture.Teams, leaving, CharacterActionType.LeaveTeam);
            batches = await ReadBatches(peers);
            AssertLeave(batches[0], leaving.Player.Identity, teamId, -1);
            AssertTeamLevels(batches[0], leader); // Rank 1 does not decrease below its floor.
            await Invite(fixture.Teams, leader, refused);
            Action(fixture.Teams, refused, CharacterActionType.TeamRequestReply, leader.Player.Identity, 1);
            batches = await ReadBatches(peers);
            AssertRows(batches[0], leader, teamId, Id(refused));
            leader.Session.Send(leader.Player.BuildFullCharacterMessage());
            Frame full = (await ReadBatch(leader)).Single(frame => frame.Body == null);
            AssertFullRoster(full, leader, leader.Player.Identity, 0,
                [acceptedIds.Where(id => id != Id(leaving)).Append(Id(refused)).ToArray()]);
        }

        [TestMethod]
        [Timeout(60000)]
        public async Task SixConnectedPlayersPreserveTeamLevelAcrossZoningReconnectAndRaidMoves()
        {
            await using var fixture = new Fixture();
            WirePeer[] peers = await fixture.ConnectPlayers(7);
            WirePeer leader = peers[0];
            WirePeer traveler = peers[1];
            leader.Player.Stats.Set(CharacterStat.Level, 219);
            int teamId = await FormTeam(fixture, peers, 6);
            leader.Player.Stats.Set(CharacterStat.Level, 220);
            Frame[][] frames = await ReadBatches(peers);
            for (int i = 0; i < 6; i++)
                AssertTeamLevels(frames[i], peers[i]);

            // Retire the old TCP transport as the existing zoning flow does, then advance the one owner clock.
            ZoneSession oldSession = traveler.Session;
            await fixture.Close(traveler, zoning: true);
            fixture.Now = fixture.Now.AddHours(1);
            fixture.Teams.AdvanceTeamLevels();
            foreach (WirePeer observer in peers.Take(6).Where(peer => peer != traveler))
                AssertTeamLevels(await ReadBatch(observer), observer, 2);

            traveler = await fixture.Reopen(traveler.Player, preserveRoster: true, fixture.Destination.Playfield);
            peers[1] = traveler;
            fixture.Teams.OnTransportDisconnected(traveler.Player, oldSession);
            Frame[] arrival = await ReadBatch(traveler);
            Assert.IsNull(arrival[0].Body, "The arrival's FullCharacter precedes team updates.");
            AssertFullRoster(arrival[0], traveler, leader.Player.Identity, 0, [[1, 2, 3, 4, 5, 6]]);
            AssertRows(arrival, traveler, teamId);
            AssertTeamLevels(arrival, traveler, 2);

            await fixture.Close(traveler, zoning: false);
            traveler = await fixture.Reopen(traveler.Player, preserveRoster: false, fixture.Destination.Playfield);
            peers[1] = traveler;
            Frame[] reconnect = await ReadBatch(traveler);
            Assert.IsNull(reconnect[0].Body);
            AssertFullRoster(reconnect[0], traveler, leader.Player.Identity, 0, [[1, 2, 3, 4, 5, 6]]);
            AssertRows(reconnect, traveler, teamId, 1, 2, 3, 4, 5, 6);
            AssertTeamLevels(reconnect, traveler, 2);

            for (int level = 3; level <= 5; level++)
            {
                fixture.Now = fixture.Now.AddHours(1);
                fixture.Teams.AdvanceTeamLevels();
                frames = await ReadBatches(peers);
                for (int i = 0; i < 6; i++)
                    AssertTeamLevels(frames[i], peers[i], level);
            }
            fixture.Now = fixture.Now.AddHours(8);
            fixture.Teams.AdvanceTeamLevels();
            frames = await ReadBatches(peers);
            for (int i = 0; i < 6; i++)
                AssertTeamLevels(frames[i], peers[i]);

            Assert.IsTrue(fixture.Teams.ConvertToRaid(leader.Player));
            frames = await ReadBatches(peers);
            for (int i = 0; i < 6; i++)
            {
                RaidMessage raid = frames[i].Select(frame => frame.Body).OfType<RaidMessage>().Single();
                Assert.AreEqual(peers[i].Player.Identity, raid.Identity);
                AssertRows(frames[i], peers[i], teamId);
            }

            WirePeer newcomer = peers[6];
            newcomer.Player.Playfield = fixture.Destination.Playfield;
            await Invite(fixture.Teams, leader, newcomer);
            Action(fixture.Teams, newcomer, CharacterActionType.TeamRequestReply, leader.Player.Identity, 1);
            frames = await ReadBatches(peers);
            TeamMemberMessage accepted = Members(frames[0]).Single();
            Assert.AreEqual(newcomer.Player.Identity, accepted.Member);
            Assert.AreEqual(1, accepted.Unknown4);
            Assert.AreEqual(teamId + 1, accepted.Team.Instance);
            AssertTeamLevels(frames[6], newcomer, 5);

            // The destination already has six, even though the raid has room in another subgroup.
            Assert.IsFalse(fixture.Teams.TryHandleRaidCmd(leader.Player, new RaidCmdMessage
            {
                Command = 4, TargetCharacterId = Id(newcomer), DestinationTeamIndex = 0
            }));
            frames = await ReadBatches(peers);
            AssertRefusal(frames[0], "Feedback_TargetTeamFull");
            Assert.IsTrue(frames.All(batch => !Members(batch).Any()));

            WirePeer moving = peers[5];
            Assert.IsTrue(fixture.Teams.TryHandleRaidCmd(leader.Player, new RaidCmdMessage
            {
                Command = 4, TargetCharacterId = Id(moving), DestinationTeamIndex = 1
            }));
            frames = await ReadBatches(peers);
            CharacterActionMessage oldRow = AssertLeave(frames[0], moving.Player.Identity, teamId, 0);
            TeamMemberMessage newRow = Members(frames[0]).Single();
            Assert.AreEqual(moving.Player.Identity, newRow.Member);
            Assert.AreEqual(1, newRow.Unknown4);
            Assert.AreEqual(teamId + 1, newRow.Team.Instance);
            Assert.IsTrue(Array.FindIndex(frames[0], frame => frame.Body == oldRow)
                < Array.FindIndex(frames[0], frame => frame.Body == newRow));

            moving.Session.Send(moving.Player.BuildFullCharacterMessage());
            AssertFullRoster((await ReadBatch(moving)).Single(), moving, Identity.None, 1,
                [[1, 2, 3, 4, 5], [6, 7], [], [], [], []]);

            Action(fixture.Teams, leader, CharacterActionType.TeamKickMember, newcomer.Player.Identity);
            frames = await ReadBatches(peers);
            AssertLeave(frames[0], newcomer.Player.Identity, teamId + 1, 1);
            for (int i = 0; i < 6; i++)
                AssertTeamLevels(frames[i], peers[i], 4);
        }

        static async Task<int> FormTeam(Fixture fixture, WirePeer[] peers, int count)
        {
            WirePeer leader = peers[0];
            int teamId = 0;
            for (int i = 1; i < count; i++)
            {
                WirePeer joining = peers[i];
                await Invite(fixture.Teams, leader, joining);
                Action(fixture.Teams, joining, CharacterActionType.TeamRequestReply, leader.Player.Identity, 1);
                Frame[][] batches = await ReadBatches(peers);
                if (i == 1)
                {
                    teamId = Members(batches[0]).First().Team.Instance;
                    Assert.IsTrue(teamId > 0);
                    AssertRows(batches[0], leader, teamId, Id(leader), Id(joining));
                    AssertTeamLevels(batches[0], leader, 1);
                }
                else
                {
                    for (int viewer = 0; viewer < i; viewer++)
                    {
                        AssertRows(batches[viewer], peers[viewer], teamId, Id(joining));
                        AssertTeamLevels(batches[viewer], peers[viewer]);
                    }
                }
                AssertRows(batches[i], joining, teamId, peers.Take(i + 1).Select(Id).ToArray());
                AssertTeamLevels(batches[i], joining, 1);
                int level = Array.FindIndex(batches[i], frame => frame.Body is CharacterActionMessage { Action: TeamLevelAction });
                Assert.IsTrue(level > Array.FindLastIndex(batches[i], frame => frame.Body is TeamMemberMessage));
                AssertVisibleVitalsFollowPeerAnnouncement(batches[0], joining.Player.Identity);
            }
            return teamId;
        }

        static async Task Invite(TeamService teams, WirePeer inviter, WirePeer invitee)
        {
            Action(teams, inviter, CharacterActionType.TeamRequestInvite, invitee.Player.Identity);
            Frame[] frames = await ReadBatch(invitee);
            CharacterActionMessage invite = frames.Select(frame => frame.Body).OfType<CharacterActionMessage>()
                .Single(message => message.Action == CharacterActionType.TeamRequestInvite);
            Assert.AreEqual(invitee.Player.Identity, invite.Identity);
            Assert.AreEqual(inviter.Player.Identity, invite.Target);
            Assert.IsFalse(Members(frames).Any());
            TeamInviteMessage[] remote = frames.Select(frame => frame.Body).OfType<TeamInviteMessage>().ToArray();
            if (ReferenceEquals(inviter.Player.Playfield, invitee.Player.Playfield))
            {
                Assert.AreEqual(0, remote.Length);
            }
            else
            {
                TeamInviteMessage announcement = remote.Single();
                Assert.AreEqual(invitee.Player.Identity, announcement.Identity);
                Assert.AreEqual(inviter.Player.Identity, announcement.Inviter);
                Assert.AreEqual(inviter.Player.Name, announcement.Name);
                Assert.IsTrue(Array.FindIndex(frames, frame => frame.Body == announcement)
                    < Array.FindIndex(frames, frame => frame.Body == invite));
            }
        }

        static void Action(TeamService teams, WirePeer peer, CharacterActionType action, Identity target = default, int param2 = 0)
            => Assert.IsTrue(teams.TryHandle(peer.Player, new CharacterActionMessage
            {
                Identity = peer.Player.Identity, Action = action, Target = target, Parameter2 = param2
            }));

        static int Id(WirePeer peer) => peer.Player.Identity.Instance;

        static IEnumerable<TeamMemberMessage> Members(Frame[] frames)
            => frames.Select(frame => frame.Body).OfType<TeamMemberMessage>();

        static void AssertRows(Frame[] frames, WirePeer viewer, int teamId, params int[] ids)
        {
            TeamMemberMessage[] rows = Members(frames).ToArray();
            CollectionAssert.AreEquivalent(ids, rows.Select(row => row.Member.Instance).ToArray());
            foreach (TeamMemberMessage row in rows)
            {
                Assert.AreEqual(viewer.Player.Identity, row.Identity);
                Assert.AreEqual(IdentityType.CanbeAffected, row.Member.Type);
                Assert.AreEqual("Member" + row.Member.Instance, row.Name);
                Assert.AreEqual(IdentityType.TeamWindow, row.Team.Type);
                Assert.AreEqual(teamId, row.Team.Instance);
            }
        }

        static void AssertTeamLevels(Frame[] frames, WirePeer viewer, params int[] expected)
        {
            CharacterActionMessage[] updates = frames.Select(frame => frame.Body).OfType<CharacterActionMessage>()
                .Where(message => message.Action == TeamLevelAction).ToArray();
            CollectionAssert.AreEqual(expected, updates.Select(message => message.Target.Instance).ToArray());
            foreach (CharacterActionMessage update in updates)
            {
                Assert.AreEqual(viewer.Player.Identity, update.Identity);
                Assert.AreEqual(IdentityType.None, update.Target.Type);
                Assert.AreEqual(0, update.Parameter1);
                Assert.AreEqual(0, update.Parameter2);
                Assert.IsTrue(update.Target.Instance is >= 1 and <= 5);
            }
        }

        static void AssertVisibleVitalsFollowPeerAnnouncement(Frame[] frames, Identity member)
        {
            int row = Array.FindIndex(frames, frame => frame.Body is TeamMemberMessage announcement && announcement.Member == member);
            int info = Array.FindIndex(frames, frame => frame.Body is TeamMemberInfoMessage vitals && vitals.Member == member);
            Assert.IsTrue(row >= 0 && info > row, "The peer row must precede its visible vitals.");
            var packet = (TeamMemberInfoMessage)frames[info].Body!;
            Assert.AreEqual(90, packet.Unknown3);
            Assert.AreEqual(100, packet.Unknown4);
            Assert.AreEqual(500, packet.Unknown5);
            Assert.AreEqual(450, packet.Unknown6);
        }

        static CharacterActionMessage AssertLeave(Frame[] frames, Identity target, int teamId, int previousRaidGroup)
        {
            CharacterActionMessage removal = frames.Select(frame => frame.Body).OfType<CharacterActionMessage>()
                .Single(message => message.Action == CharacterActionType.TeamMemberLeft && message.Target == target);
            Assert.AreEqual(teamId, removal.Parameter1);
            Assert.AreEqual(previousRaidGroup, removal.Parameter2);
            return removal;
        }

        static void AssertRefusal(Frame[] frames, string? feedback = null)
        {
            if (feedback == null)
                Assert.IsTrue(frames.Any(frame => frame.Body is ChatTextMessage or FeedbackMessage), "Expected existing refusal feedback.");
            else
            {
                FeedbackMessage packet = frames.Select(frame => frame.Body).OfType<FeedbackMessage>().Single();
                Assert.AreEqual(ClientFeedback.CategoryId, packet.CategoryId);
                Assert.AreEqual(unchecked((int)ClientFeedback.ElfHash(feedback)), packet.MessageId);
            }
            Assert.IsFalse(Members(frames).Any());
            Assert.IsFalse(frames.Any(frame => frame.Body is CharacterActionMessage message && message.Action is
                CharacterActionType.AcceptTeamRequest or CharacterActionType.TeamMemberLeft or TeamLevelAction));
        }

        static async Task<Frame[][]> ReadBatches(WirePeer[] peers) => await Task.WhenAll(peers.Select(ReadBatch));

        static async Task<Frame[]> ReadBatch(WirePeer peer)
        {
            // The real sender is FIFO. A test-only ordinary text frame delimits a batch, including a batch expected empty.
            peer.Session.Send(new ChatTextMessage { Identity = peer.Player.Identity, Text = EndOfBatch });
            var codec = new ZoneMessageCodec();
            var frames = new List<Frame>();
            for (int i = 0; i < 128; i++)
            {
                byte[] bytes = await peer.ReadPacketAsync();
                Assert.AreEqual(Id(peer), BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(12, 4)));
                Assert.AreEqual(peer.Player.Playfield!.ClientPlayfieldId, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(8, 4)));
                bool fullCharacter = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)) == (int)N3MessageType.FullCharacter;
                MessageBody? body = fullCharacter ? null : codec.Deserialize(bytes)?.Body;
                if (body is ChatTextMessage { Text: EndOfBatch })
                    return frames.ToArray();
                Assert.IsTrue(fullCharacter || body != null, "A non-FullCharacter frame did not decode.");
                frames.Add(new Frame(bytes, body));
            }
            throw new AssertFailedException("Too many packets without a batch delimiter.");
        }

        static void AssertFullRoster(Frame frame, WirePeer viewer, Identity leader, int raidGroup, int[][] groups)
        {
            // TeamData has no length prefix on the wire. The synthetic character has empty post-team arrays.
            // Locate the team block from that fixed tail and expected member name widths, then independently decode it.
            Assert.IsNull(frame.Body);
            bool raid = groups.Length > 1;
            int length = 8 + (raid ? 4 : 0) + groups.Length * 4 + groups.SelectMany(group => group)
                .Sum(id => 19 + Encoding.Latin1.GetByteCount("Member" + id));
            int position = frame.Bytes.Length - 12 - length - 4;
            Assert.AreEqual(raid ? 3 : 1, ReadInt());
            Assert.AreEqual(leader, ReadIdentity());
            if (raid)
                Assert.AreEqual(raidGroup, ReadInt());
            foreach (int[] group in groups)
            {
                Assert.IsTrue(group.Length <= 6);
                Assert.AreEqual((group.Length + 1) * RosterCountUnit, ReadInt());
                foreach (int id in group)
                {
                    Assert.AreEqual(new Identity { Type = IdentityType.CanbeAffected, Instance = id }, ReadIdentity());
                    int nameLength = ReadShort();
                    Assert.AreEqual("Member" + id, Encoding.Latin1.GetString(frame.Bytes, position, nameLength));
                    position += nameLength;
                    Assert.AreEqual(0, ReadInt()); // These fixture characters are unaffiliated default-side members.
                    Assert.AreEqual(0, frame.Bytes[position++]);
                    int level = ReadShort();
                    Assert.IsTrue(level is >= 219 and <= 220);
                    Assert.AreEqual(3, ReadShort());
                }
            }
            Assert.AreEqual(frame.Bytes.Length - 12, position);
            for (int i = 0; i < 3; i++)
                Assert.AreEqual(RosterCountUnit, ReadInt());
            Assert.IsTrue(groups.SelectMany(group => group).Contains(Id(viewer)));

            int ReadInt()
            {
                int value = BinaryPrimitives.ReadInt32BigEndian(frame.Bytes.AsSpan(position, 4));
                position += 4;
                return value;
            }
            int ReadShort()
            {
                int value = BinaryPrimitives.ReadInt16BigEndian(frame.Bytes.AsSpan(position, 2));
                position += 2;
                return value;
            }
            Identity ReadIdentity() => new() { Type = (IdentityType)ReadInt(), Instance = ReadInt() };
        }

        sealed record Frame(byte[] Bytes, MessageBody? Body);

        sealed class Fixture : IAsyncDisposable
        {
            readonly TcpListener _listener = new(IPAddress.Loopback, 0);
            readonly List<WirePeer> _peers = [];
            public DateTime Now = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
            public TeamService Teams { get; }
            public TriggerTestWorld Origin { get; }
            public TriggerTestWorld Destination { get; }

            public Fixture()
            {
                Teams = new TeamService(utcNow: () => Now, dispatchOnOwner: (_, action) => action());
                Origin = new TriggerTestWorld(teams: Teams);
                Destination = new TriggerTestWorld(teams: Teams);
                SetPlayfieldIdentity(Origin.Playfield, 665);
                SetPlayfieldIdentity(Destination.Playfield, 800);
                _listener.Start();
            }

            public async Task<WirePeer[]> ConnectPlayers(int count)
            {
                var peers = new WirePeer[count];
                for (int id = 1; id <= count; id++)
                {
                    Player player = id switch { 1 => Origin.First, 2 => Origin.Second, _ => Origin.AddPlayer(id) };
                    player.Name = "Member" + id;
                    player.Stats.Set(CharacterStat.Level, 220);
                    player.Stats.Set(CharacterStat.Profession, 3);
                    player.Stats.Set(CharacterStat.Clan, 0);
                    player.Stats.Set(CharacterStat.Side, 0);
                    player.Stats.Set(CharacterStat.MaxHealth, 500);
                    player.Stats.Set(CharacterStat.Health, 450);
                    player.Stats.Set(CharacterStat.MaxNanoEnergy, 100);
                    player.Stats.Set(CharacterStat.CurrentNano, 90);
                    WirePeer peer = await Connect(player);
                    Teams.AttachPlayer(player);
                    peers[id - 1] = peer;
                }
                // Visibility belongs to the transport bound by ConnectAsync. Prepare each recipient
                // after the entire roster has its wire session and initialized character stats.
                foreach (WirePeer peer in peers)
                    Origin.Locality.ActivatePlayerVisibility(peer.Player);
                CollectionAssert.AreEquivalent(peers.Skip(1).Select(peer => peer.Player).ToArray(),
                    Origin.Locality.SnapshotObservers(peers[0].Player));
                _ = await ReadBatches(peers); // Discard setup visibility frames before exercising team actions.
                return peers;
            }

            public async Task Close(WirePeer peer, bool zoning)
            {
                if (zoning)
                {
                    peer.Player.Session = null;
                    peer.Session.UnbindPlayer();
                }
                Teams.OnTransportDisconnected(peer.Player, peer.Session);
                Assert.IsTrue(_peers.Remove(peer));
                await peer.DisposeAsync();
            }

            public async Task<WirePeer> Reopen(Player player, bool preserveRoster, Playfield playfield)
            {
                player.Playfield = playfield;
                WirePeer peer = await Connect(player);
                peer.Session.Send(player.BuildFullCharacterMessage());
                Teams.AttachPlayer(player);
                Teams.RefreshPlayer(player, preserveRoster);
                return peer;
            }

            async Task<WirePeer> Connect(Player player)
            {
                WirePeer peer = await WirePeer.ConnectAsync(_listener, player);
                _peers.Add(peer);
                return peer;
            }

            static void SetPlayfieldIdentity(Playfield playfield, int id)
                => typeof(Playfield).GetField("<Identity>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(playfield, new Identity { Type = IdentityType.Playfield, Instance = id });

            public async ValueTask DisposeAsync()
            {
                try
                {
                    await Task.WhenAll(_peers.Select(async peer =>
                    {
                        await peer.DisposeAsync();
                        Assert.IsTrue(peer.Log.Errors.IsEmpty, string.Join("\n", peer.Log.Errors));
                    }));
                }
                finally
                {
                    _listener.Stop();
                    Teams.Shutdown();
                    Destination.Dispose();
                    Origin.Dispose();
                }
            }
        }
    }
}
