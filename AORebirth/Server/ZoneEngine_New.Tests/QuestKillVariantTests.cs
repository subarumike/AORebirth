namespace ZoneEngine_New.Tests;

using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Quests;

[TestClass]
public sealed class QuestKillVariantTests
{
    [TestMethod]
    [DataRow("primary", "other", 1)]
    [DataRow("other", "alternate", 1)]
    [DataRow("alternate", "primary", 1)]
    [DataRow("ordinary", "decoration", 0)]
    public void FrozenAndOrdinaryKillsCreditTheSameVariantsOnce(string spawn, string template, int expected)
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var logger = new StubLogger();
        var data = new StubGameData(HashItemCatalog.Parse("{}"),
            rootPath: Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));
        var items = new StubItemBuilder();
        using var flush = new InventoryFlushService(new Lazy<PlayfieldManager>(() => throw new InvalidOperationException()),
            new QuestDungeonDestinationTests.Persistence(), logger);
        var service = new QuestService(new QuestCatalog(data, logger), new QuestDungeonDestinationTests.QuestStore(),
            items, flush, logger, () => now);
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 2 }, items)
        {
            SpawnHash = spawn,
            MobTemplate = new MobTemplate { Hash = template }
        };
        var player = TestWorld.CreatePlayer(1);
        player.QuestLog = new QuestLog();
        var quest = new PlayerQuest
        {
            QuestId = "test-quest", Source = QuestSource.Template, RequiredCount = 5, AssignedAtUtc = now,
            Template = new QuestTemplate
            {
                Action = QuestTemplate.KillMultipleAction,
                Objective = new QuestObjective { Npc = "primary", KillNpcAlternatives = ["alternate"] }
            }
        };
        player.QuestLog.Quests.Add(quest.QuestId, quest);

        var credits = service.FreezeWorldKillCredits(npc, [player], now);
        Assert.AreEqual(expected, credits.Count);
        service.OnNpcKilled(npc, [player], credits);
        Assert.AreEqual(expected, quest.Progress);

        quest.Progress = 0;
        service.OnNpcKilled(npc, [player]);
        Assert.AreEqual(expected, quest.Progress);
    }
}