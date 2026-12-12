namespace ZoneEngine_New.Tests
{
    using System.Reflection;

    using AORebirth.Enums;
    using AORebirth.World.Contracts.V1;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Teams;

    public sealed partial class TeamServiceTests
    {
        [TestMethod]
        public void RaidRequirementUsesOnlyTheAcceptedActorsWorldRosterMembership()
        {
            using var fixture = new Fixture(withLocality: true);
            Player leader = fixture.Player(1);
            Player member = fixture.Player(2);
            Player other = fixture.Player(3);

            var raid = new ItemRequirement { Operator = (int)Operator.MustBeInRaid };
            var raidWithUnusedOperands = new ItemRequirement
            {
                Operator = (int)Operator.MustBeInRaid,
                StatNumber = (int)CharacterStat.Team,
                Value = 1
            };

            Assert.IsFalse(MeetsRaid(member, raid));
            member.Stats.Set(CharacterStat.Team, 123);
            Assert.IsFalse(MeetsRaid(member, raidWithUnusedOperands));

            var roster = new TeamState { TeamId = 0x2800100, Leader = leader.Identity.Instance };
            roster.Members.Add(new TeamMember { CharacterId = leader.Identity.Instance, RaidTeam = -1 });
            roster.Members.Add(new TeamMember { CharacterId = member.Identity.Instance, RaidTeam = -1 });
            ReceiveWorldRoster(fixture.Teams, new TeamUpdate { Team = roster, Sync = true });
            Assert.IsFalse(MeetsRaid(member, raid));

            roster.Raid = true;
            ReceiveWorldRoster(fixture.Teams, new TeamUpdate { Team = roster });
            Assert.IsTrue(MeetsRaid(leader, raid), "World's missing subgroup override represents raid subgroup zero.");
            Assert.IsTrue(MeetsRaid(member, raidWithUnusedOperands));
            Assert.IsFalse(MeetsRaid(other, raid));

            var fromTarget = new ItemRequirement { Operator = (int)Operator.OnTarget };
            var negate = new ItemRequirement { Operator = (int)Operator.Not };
            Assert.IsTrue(ItemTemplate.MeetsRequirements([fromTarget, raid], Subject(other), null, Subject(member)));
            Assert.IsTrue(ItemTemplate.MeetsRequirements([fromTarget, raid, negate], Subject(member), null, Subject(other)));

            roster.Members[1].RaidTeam = 2;
            ReceiveWorldRoster(fixture.Teams, new TeamUpdate { Team = roster });
            Assert.IsTrue(MeetsRaid(member, raid));

            using var destination = new TriggerTestWorld(teams: fixture.Teams);
            fixture.BeginZoning(member);
            member.Playfield = destination.Playfield;
            fixture.ReplaceSession(member);
            fixture.Teams.RefreshPlayer(member, preserveRoster: true);
            Assert.IsTrue(MeetsRaid(member, raid));
            Assert.IsFalse(MeetsRaid(destination.Second, raid), "The same character ID cannot impersonate the accepted actor.");

            roster.Members.RemoveAt(1);
            ReceiveWorldRoster(fixture.Teams, new TeamUpdate { Team = roster, Departed = member.Identity.Instance });
            Assert.IsFalse(MeetsRaid(member, raid));
            Assert.IsTrue(MeetsRaid(leader, raid));
        }

        private static void ReceiveWorldRoster(TeamService teams, TeamUpdate update)
        {
            MethodInfo receiver = typeof(TeamService).GetMethod("OnWorldMessage", BindingFlags.Instance | BindingFlags.NonPublic)!;
            receiver.Invoke(teams, [new WorldToService { Team = new TeamEvent { Update = update } }]);
        }

        private static RequirementSubject Subject(Player player)
            => new(stat => player.Stats.Get(stat), player.ResolveRequirement);

        private static bool MeetsRaid(Player player, ItemRequirement requirement)
            => ItemTemplate.MeetsRequirements([requirement], Subject(player), null, null);
    }
}
