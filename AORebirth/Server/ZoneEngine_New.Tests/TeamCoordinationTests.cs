namespace ZoneEngine_New.Tests;

using System;

using AORebirth.World.Contracts;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public sealed class TeamCoordinationTests
{
    private static readonly long Hour = (long)TimeSpan.FromHours(1).TotalMilliseconds;

    [TestMethod]
    public void StableTeamAdvancesOnHourlyBoundariesAndStopsAtFive()
    {
        const long start = 12345;
        var team = new TeamCoordination(start);

        Assert.AreEqual(1, team.Level);
        for (int hour = 1; hour <= 4; hour++)
        {
            long boundary = start + hour * Hour;
            Assert.IsFalse(team.Advance(boundary - 1));
            Assert.IsTrue(team.Advance(boundary));
            Assert.AreEqual(hour + 1, team.Level);
            Assert.IsFalse(team.Advance(boundary));
        }

        Assert.IsFalse(team.Advance(start + 100 * Hour));
        Assert.AreEqual(5, team.Level);
    }

    [TestMethod]
    public void ActualDepartureDeductsOneRankAndStartsANewInterval()
    {
        var team = new TeamCoordination(0);
        Assert.IsTrue(team.Advance(4 * Hour));
        long departure = 20 * Hour;
        team.MemberLeft(departure);
        Assert.AreEqual(4, team.Level);
        Assert.IsFalse(team.Advance(departure + Hour - 1));
        Assert.IsTrue(team.Advance(departure + Hour));

        for (int i = 0; i < 7; i++) team.MemberLeft(departure + Hour);
        Assert.AreEqual(1, team.Level);
    }

    [DataTestMethod]
    [DataRow(int.MinValue, 1)]
    [DataRow(0, 1)]
    [DataRow(4, 4)]
    [DataRow(220, 5)]
    public void RecoveredTeamRanksAreInTheWireRange(int restored, int expected)
        => Assert.AreEqual(expected, new TeamCoordination(0, restored).Level);
}
