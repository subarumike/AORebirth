namespace ZoneEngine_New.Tests;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Quests;

public sealed partial class AretePhaseThreeTests
{
    [TestMethod]
    [DataRow(-1)]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public void FixxRequiresThreeSeparateZixKillsThenDebriefsOnce(int interruptAfter)
        => VerifyFixx(interruptAfter, historicalGapAfter: -1);

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public void FixxRecoversHistoricalMissingAssignmentAfterEachKill(int step)
        => VerifyFixx(interruptAfter: -1, historicalGapAfter: step);

    static void VerifyFixx(int interruptAfter, int historicalGapAfter)
    {
        var store = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        string[] chain = ["VXZ0", "0A9M", "HKD7", "P8S1"];
        for (int step = 0; step < chain.Length; step++)
        {
            using var journey = new Journey(store, ids);
            var quests = journey.Zone.Service<QuestService>();
            var player = journey.Player;
            if (step == 0)
                Assert.IsTrue(quests.TryAssignTemplate(player, chain[0], out string detail), detail);
            var log = quests.GetLog(player);
            Assert.IsTrue(log.Quests.TryGetValue(chain[step], out var quest) && quest.IsActive, chain[step]);
            var spider = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 978 + step },
                journey.Zone.Service<IItemBuilder>())
            {
                SpawnHash = "ZIXI", Playfield = player.Playfield, Position = player.Position
            };
            bool lost = interruptAfter == step;
            if (lost) store.LoseSuccessorAcknowledgment(chain[step], chain[step + 1]);
            quests.OnNpcKilled(spider, [player]);
            if (step < 3)
            {
                store.VerifyCommittedSuccessor(player, quest, chain[step + 1], lost);
            }
            else
            {
                Assert.IsTrue(quest.IsActive, "A fourth kill cannot substitute for the debrief.");
                Assert.IsTrue(quests.TryComplete(player, "P8S1", out string debrief), debrief);
                Assert.IsFalse(quests.TryComplete(player, "P8S1", out _));
                Assert.AreEqual(2, journey.Held(248360));
            }
            store = historicalGapAfter == step ? store.RestartWithHistoricalGap(chain[step + 1]) : store.Restart();
        }
    }
}
