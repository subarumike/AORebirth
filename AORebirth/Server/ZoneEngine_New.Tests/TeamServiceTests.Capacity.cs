namespace ZoneEngine_New.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Linq;
    using System.Reflection;
    using System.Threading.Tasks;

    using AORebirth.World.Contracts.V1;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Teams;

    public sealed partial class TeamServiceTests
    {
        [TestMethod]
        public void LocalAcceptanceRechecksSixSlotsAndConsumesTheRejectedInvitation()
        {
            var f = new Fixture();
            Player[] members = Enumerable.Range(1, 8).Select(id => f.Player(id)).ToArray();
            Player leader = members[0];
            f.Join(leader, members[1]);
            foreach (Player candidate in members.Skip(2).Take(5)) f.Invite(leader, candidate);
            foreach (Player candidate in members.Skip(2).Take(3)) f.Accept(candidate, leader);
            f.Clear();

            Parallel.Invoke(() => f.Accept(members[5], leader), () => f.Accept(members[6], leader));

            Assert.AreEqual(6, f.Teams.GetTeam(leader)!.MemberIds.Count);
            Player accepted = members.Skip(5).Take(2).Single(player => f.Teams.AreTeammates(leader, player));
            Player rejected = members.Skip(5).Take(2).Single(player => player != accepted);
            AssertRosterRows(f, leader, accepted.Identity.Instance);
            AssertFeedback(f.Session(rejected).Bodies.OfType<FeedbackMessage>().Single(), "Feedback_TargetTeamFull");
            Assert.IsFalse(f.Session(rejected).Bodies.OfType<TeamMemberMessage>().Any());

            f.Clear();
            f.Invite(leader, members[7]);
            AssertFeedback(f.Session(leader).Bodies.OfType<FeedbackMessage>().Single(), "Feedback_TargetTeamFull");
            Assert.IsFalse(f.Session(members[7]).Bodies.OfType<TeamInviteMessage>().Any());
            f.Action(accepted, CharacterActionType.LeaveTeam);
            f.Clear();
            f.Accept(rejected, leader);
            Assert.IsNull(f.Teams.GetTeam(rejected), "The refused acceptance cannot be replayed after a slot opens.");
            Assert.IsFalse(f.Session(leader).Bodies.OfType<TeamMemberMessage>().Any());
            f.Join(leader, members[7]);
            AssertRosterRows(f, leader, members[7].Identity.Instance);
            Assert.AreEqual(6, f.Teams.GetTeam(leader)!.MemberIds.Count);
        }

        [TestMethod]
        public void LocalRaidAdmitsTheSeventhMemberToAnotherGroupAndRefusesFullDestinations()
        {
            var f = new Fixture();
            Player[] members = Enumerable.Range(1, 7).Select(id => f.Player(id)).ToArray();
            Player leader = members[0], overflow = members[6];
            foreach (Player candidate in members.Skip(1).Take(5)) f.Join(leader, candidate);
            Assert.IsTrue(f.Teams.ConvertToRaid(leader));
            f.Clear();
            f.Join(leader, overflow);
            Assert.AreEqual(7, f.Teams.GetTeam(leader)!.MemberIds.Count);
            Assert.AreEqual(6, f.Teams.GetImmediateTeam(leader)!.MemberIds.Count);
            Assert.AreEqual(1, f.Teams.GetImmediateTeam(overflow)!.MemberIds.Count);
            TeamMemberMessage join = f.Session(leader).Bodies.OfType<TeamMemberMessage>().Single();
            Assert.AreEqual(overflow.Identity, join.Member);
            Assert.AreEqual(1, join.Unknown4);
            Assert.AreEqual(f.Teams.GetTeam(leader)!.TeamId + 1, join.Team.Instance);

            f.Clear();
            Assert.IsTrue(f.Teams.MoveRaidMember(leader, overflow.Identity.Instance, 1));
            Assert.IsFalse(f.AllBodies.Any(), "Moving within the current group does not publish a roster update.");
            Assert.IsFalse(f.Teams.MoveRaidMember(leader, overflow.Identity.Instance, 0));
            AssertFeedback(f.Session(leader).Bodies.OfType<FeedbackMessage>().Single(), "Feedback_TargetTeamFull");
            Assert.IsFalse(f.Teams.MoveRaidMember(leader, overflow.Identity.Instance, 6));
            Assert.IsFalse(f.AllBodies.OfType<TeamMemberMessage>().Any());

            Assert.IsTrue(f.Teams.MoveRaidMember(leader, members[5].Identity.Instance, 2));
            Assert.IsTrue(f.Teams.MoveRaidMember(leader, overflow.Identity.Instance, 0));
            Assert.AreEqual(6, f.Teams.GetImmediateTeam(leader)!.MemberIds.Count);
            Assert.IsTrue(f.Teams.GetImmediateTeam(leader)!.MemberIds.Contains(overflow.Identity.Instance));
        }

        [TestMethod]
        public void DeferredRaidMovesRemoveOldRowsBeforeFillingEitherSixSlotGroup()
        {
            var pending = new ProjectionQueue();
            var f = new Fixture(pending.Dispatch);
            Player[] members = Enumerable.Range(1, 12).Select(id => f.Player(id)).ToArray();
            Player leader = members[0], firstGroupMember = members[5], secondGroupMember = members[6];
            foreach (Player candidate in members.Skip(1).Take(5)) f.Join(leader, candidate);
            Assert.IsTrue(f.Teams.ConvertToRaid(leader));
            foreach (Player candidate in members.Skip(6)) f.Join(leader, candidate);
            f.Clear();

            pending.Deferred = true;
            Assert.IsTrue(f.Teams.MoveRaidMember(leader, firstGroupMember.Identity.Instance, 2));
            Assert.IsTrue(f.Teams.MoveRaidMember(leader, secondGroupMember.Identity.Instance, 0));
            Assert.IsTrue(f.Teams.MoveRaidMember(leader, firstGroupMember.Identity.Instance, 1));
            pending.Drain(reverse: true);

            MessageBody[] roster = f.Session(leader).Bodies.Where(message => message is TeamMemberMessage
                || message is CharacterActionMessage { Action: CharacterActionType.TeamMemberLeft }).ToArray();
            Assert.AreEqual(4, roster.Length);
            CollectionAssert.AreEquivalent(new[] { 0, 1 }, roster.Take(2)
                .Cast<CharacterActionMessage>().Select(message => message.Parameter2).ToArray());
            CollectionAssert.AreEquivalent(new[] { 0, 1 }, roster.Skip(2)
                .Cast<TeamMemberMessage>().Select(message => message.Unknown4).ToArray());
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void RestoredOversizedMembershipKeepsAuthorityAndBoundsTheFullCharacterRows(bool raid)
        {
            var f = new Fixture();
            Player viewer = f.Player(8);
            var state = new TeamState { TeamId = 0x2800100, Leader = 1, Raid = raid };
            for (int id = 1; id <= (raid ? 15 : 8); id++)
            {
                state.Members.Add(new TeamMember
                {
                    CharacterId = id,
                    RaidTeam = raid ? (id <= 8 ? 0 : 1) : -1,
                    Card = new PlayerCard { CharacterId = id, Name = "Member" + id, Level = 60, Profession = 3 }
                });
            }

            var restored = new WorldToService
            {
                Team = new TeamEvent { Update = new TeamUpdate { Team = state, Sync = true } }
            };
            MethodInfo receive = typeof(TeamService).GetMethod("OnWorldMessage", BindingFlags.Instance | BindingFlags.NonPublic)!;
            receive.Invoke(f.Teams, [restored]);
            Assert.AreEqual(raid ? 15 : 8, f.Teams.GetTeam(viewer)!.MemberIds.Count);
            Assert.AreEqual(raid ? 12 : 6, viewer.Stats.GetOrZero(CharacterStat.NumberOfTeamMembers));
            int[] firstGroup = [1, 2, 3, 4, 5, 8];
            int[] secondGroup = [9, 10, 11, 12, 13, 14];
            CollectionAssert.AreEquivalent(raid ? firstGroup.Concat(secondGroup).ToArray() : firstGroup,
                f.Session(viewer).Bodies.OfType<TeamMemberMessage>().Select(row => row.Member.Instance).ToArray());
            byte[] block = f.Teams.BuildFullCharacterTeam(viewer, out int flags);
            Assert.AreEqual(raid ? 3 : 1, flags);
            Assert.AreEqual(1, FullCharacterInt(block, 4), "The retained leader remains the client leader.");
            int offset = 8;
            if (raid)
            {
                Assert.AreEqual(0, FullCharacterInt(block, offset));
                offset += 4;
            }

            CollectionAssert.AreEqual(firstGroup, ReadFullCharacterTeamRows(block, ref offset));
            if (raid)
            {
                CollectionAssert.AreEqual(secondGroup, ReadFullCharacterTeamRows(block, ref offset));
                for (int group = 2; group < 6; group++)
                    Assert.AreEqual(0, ReadFullCharacterTeamRows(block, ref offset).Length);
            }
            Assert.AreEqual(block.Length, offset);
        }

        static int[] ReadFullCharacterTeamRows(byte[] block, ref int offset)
        {
            int encodedCount = FullCharacterInt(block, offset);
            Assert.AreEqual(0, encodedCount % 0x3F1);
            offset += 4;
            var ids = new int[encodedCount / 0x3F1 - 1];
            for (int row = 0; row < ids.Length; row++)
            {
                Assert.AreEqual((int)IdentityType.CanbeAffected, FullCharacterInt(block, offset));
                ids[row] = FullCharacterInt(block, offset + 4);
                short nameLength = BinaryPrimitives.ReadInt16BigEndian(block.AsSpan(offset + 8, 2));
                offset += 10 + nameLength + 4 + 1 + 2 + 2;
            }
            return ids;
        }

        static int FullCharacterInt(byte[] block, int offset) => BinaryPrimitives.ReadInt32BigEndian(block.AsSpan(offset, 4));
    }
}
