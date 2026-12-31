namespace ZoneEngine_New.Tests;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Quests;
using SmokeLounge.AOtomation.Messaging.GameData;

public sealed partial class AretePhaseThreeTests
{
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void BrandonThornResumesAfterTheReetWithoutReissuingTheLeet(bool kill, bool interrupt)
        => VerifyBrandonThorn(kill, interrupt, historicalGap: false);

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void BrandonThornRecoversHistoricalMissingAssignmentAfterTheReet(bool kill)
        => VerifyBrandonThorn(kill, interrupt: false, historicalGap: true);

    static void VerifyBrandonThorn(bool kill, bool interrupt, bool historicalGap)
    {
        var store = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        string[] chain = kill ? ["91S8", "0NEC", "GFM9", "R1FQ", "Q5V8"] : ["L5G4", "97YJ", "QAP2", "37A1", "C8MH"];
        string[] hashes = ["FDQO", "ISRE", "SRLZ", "SRSK"];
        for (int step = 0; step < chain.Length; step++)
        {
            using var journey = new Journey(store, ids);
            var quests = journey.Zone.Service<QuestService>();
            var player = journey.Player;
            if (step == 0)
                Assert.IsTrue(quests.TryAssignTemplate(player, chain[0], out string detail), detail);
            else
                Assert.IsFalse(quests.GetLog(player).Quests[chain[0]].IsActive);
            Assert.IsTrue(quests.GetLog(player).Quests.TryGetValue(chain[step], out var active) && active.IsActive, chain[step]);
            if (step == hashes.Length)
            {
                Assert.IsTrue(quests.TryAbandon(player, QuestJournal.JournalInstance(active.QuestId)));
                Assert.AreEqual(QuestState.Abandoned, active.State);
                using var retry = new Journey(store.Restart(), ids);
                Assert.IsTrue(retry.Zone.Service<QuestService>().TryAssignTemplate(retry.Player, chain[0], out var note), note);
                break;
            }

            var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 978 },
                journey.Zone.Service<IItemBuilder>())
            {
                SpawnHash = hashes[step], Playfield = player.Playfield, Position = player.Position
            };
            bool lost = interrupt && step == 1;
            if (lost) store.LoseSuccessorAcknowledgment(chain[step], chain[step + 1]);
            if (kill)
                quests.OnNpcKilled(npc, [player]);
            else
                quests.OnNpcTargeted(player, npc);
            store.VerifyCommittedSuccessor(player, active, chain[step + 1], lost);
            store = historicalGap && step == 1 ? store.RestartWithHistoricalGap(chain[step + 1]) : store.Restart();
        }
    }
}
