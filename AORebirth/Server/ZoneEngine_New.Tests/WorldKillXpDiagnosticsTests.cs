namespace ZoneEngine_New.Tests;

using System;

using AORebirth.Interfaces.Persistence.Characters;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Characters;

[TestClass]
public sealed class WorldKillXpDiagnosticsTests
{
    private static WorldKillXpPending Award(long queueId = 10) =>
        new(queueId, Guid.NewGuid(), 17, [new WorldKillXpGrant(false, 500, 500, 10, false)],
            new WorldKillXpMutation
            {
                Stats =
                [
                    new CharacterStatData { StatId = (int)CharacterStat.Level, StatValue = 60 },
                    new CharacterStatData { StatId = (int)CharacterStat.XP, StatValue = 2_955_000 }
                ],
                LastLevelGain = 500,
                Qualities = [new ItemQualityData { InstanceId = 71, ExpectedQuality = 59, FinalQuality = 60 }]
            });

    [TestMethod]
    public void FailedHeadTracksRepeatedPlansAndHydratedArmorWithoutChangingIt()
    {
        var player = TestWorld.CreatePlayer(17);
        player.Stats.Set(CharacterStat.Level, 60);
        var armor = TestWorld.CreateItem(instanceId: 71, quality: 58);
        player.Inventory.Armor.Content.Add(1, armor);
        var diagnostics = new WorldKillXpDiagnostics();
        var head = Award();
        diagnostics.Observe(head, 3, 100);
        StringAssert.Contains(diagnostics.Failure(player, "PLAN", 1, 120), "WORLD_KILL_XP_FAILURE");
        diagnostics.Observe(head, 5, 200);
        string report = diagnostics.Failure(player, "PLAN", 1, 250);
        StringAssert.Contains(report, "WORLD_KILL_XP_REPEATED_FAILURE stage=PLAN");
        StringAssert.Contains(report, $"character=17 operation={head.OperationId} queueId=10");
        StringAssert.Contains(report, "batchRemaining=5 failures=2 eligibleMs=150");
        StringAssert.Contains(report, "actualLevel=60");
        StringAssert.Contains(report, "projectedLevel=60 levelGain=True");
        StringAssert.Contains(report, "armorInstance=71 expectedQl=59 hydratedQl=58 targetQl=60");
        Assert.AreEqual(58, armor.Quality);
    }

    [TestMethod]
    public void TwoFailedCommitAttemptsAreClassifiedBeforeRetiringTheHead()
    {
        var player = TestWorld.CreatePlayer(17);
        var diagnostics = new WorldKillXpDiagnostics();
        diagnostics.Observe(Award(), 1, 1);
        string report = diagnostics.Failure(player, "COMMIT", 2, 10);
        StringAssert.Contains(report, "WORLD_KILL_XP_REPEATED_FAILURE stage=COMMIT");
        StringAssert.Contains(report, "hydratedQl=missing");
        diagnostics.Reset();
        Assert.IsNull(diagnostics.CheckStall(player, true, 100_000));
    }

    [TestMethod]
    public void PersistentEligibleHeadAlertsOnceAndProgressRestartsTheWindow()
    {
        var player = TestWorld.CreatePlayer(17);
        var diagnostics = new WorldKillXpDiagnostics();
        var head = Award();
        const int timeout = WorldKillXpDiagnostics.StallMilliseconds;
        diagnostics.Observe(head, 3, 0);
        Assert.IsNull(diagnostics.CheckStall(player, true, timeout - 1));
        diagnostics.Observe(head, 4, timeout);
        string? warning = diagnostics.CheckStall(player, true, timeout);
        Assert.IsNotNull(warning);
        StringAssert.Contains(warning, "WORLD_KILL_XP_STALLED");
        StringAssert.Contains(warning, $"operation={head.OperationId} queueId=10");
        Assert.IsNull(diagnostics.CheckStall(player, true, timeout * 2));
        diagnostics.Observe(Award(11), 3, timeout * 2);
        Assert.IsNull(diagnostics.CheckStall(player, true, timeout * 3 - 1));
        Assert.IsNotNull(diagnostics.CheckStall(player, true, timeout * 3));
    }

    [TestMethod]
    public void IneligibleOrOfflineTimeDoesNotCountTowardStallsOrRetries()
    {
        var player = TestWorld.CreatePlayer(17);
        var diagnostics = new WorldKillXpDiagnostics();
        var head = Award();
        diagnostics.Observe(head, 1, 0);
        diagnostics.Failure(player, "PLAN", 1, 20);
        Assert.IsNull(diagnostics.CheckStall(player, false, 300_000));
        Assert.IsFalse(diagnostics.HasHead);
        Assert.IsNull(diagnostics.CheckStall(player, true, 600_000));
        diagnostics.Observe(head, 1, 600_001);
        Assert.IsNull(diagnostics.CheckStall(player, true, 600_002));
        StringAssert.Contains(diagnostics.Failure(player, "PLAN", 1, 600_003), "failures=1 eligibleMs=2");
    }
}
