namespace ZoneEngine_New.Tests;

using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Quests;

public sealed partial class AretePhaseThreeTests
{
    [TestMethod]
    public void RecoveryPublishesExactlyOneEntryForAnInterruptedNextStep()
    {
        var store = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        using (var first = new Journey(store, ids))
        {
            var quests = first.Zone.Service<QuestService>();
            Assert.IsTrue(quests.TryAssignTemplate(first.Player, "VXZ0", out string message), message);
            var spider = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 978 },
                first.Zone.Service<IItemBuilder>())
            {
                SpawnHash = "ZIXI", Playfield = first.Player.Playfield, Position = first.Player.Position
            };
            var parent = quests.GetLog(first.Player).Quests["VXZ0"];
            quests.OnNpcKilled(spider, [first.Player]);
            store.VerifyCommittedSuccessor(first.Player, parent, "0A9M", lost: false);
        }
        for (int login = 0; login < 2; login++)
        {
            store = login == 0 ? store.RestartWithHistoricalGap("0A9M") : store.Restart();
            if (login == 0) Assert.IsFalse(store.Dao.TemplateRows.ContainsKey("0A9M"));
            using var restored = new Journey(store, ids);
            restored.Active("0A9M");
            var session = (RecordingZoneSession)restored.Player.Session!;
            var entries = session.Sent.OfType<QuestFullUpdateMessage>().SelectMany(packet => packet.Quests)
                .Where(q => q.QuestId.Instance == QuestJournal.JournalInstance("0A9M")).ToArray();
            Assert.AreEqual(1, entries.Length, $"Login {login} must publish the recovered mission exactly once");
            Assert.AreEqual((byte)0, entries.Single().Unknown28);
        }
    }
}
