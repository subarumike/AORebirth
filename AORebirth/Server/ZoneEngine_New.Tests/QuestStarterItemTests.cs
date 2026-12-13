namespace ZoneEngine_New.Tests;

using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using AORebirth.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Quests;

[TestClass]
public sealed class QuestStarterItemTests
{
    [TestMethod]
    public void OnlyTheMatchingHeldItemStartsItsQuestAndHonorsRepeatability()
    {
        var root = Directory.CreateTempSubdirectory("ao-quest-item-");
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, QuestCatalog.FileName), """
                [{"Hash":"QST1","Name":"One assignment","Action":"TalkTo","StarterItemId":88001,"Repeatable":false},
                 {"Hash":"QST2","Name":"Ordinary assignment","Action":"TalkTo"}]
                """);
            var logger = new StubLogger();
            var data = new StubGameData(HashItemCatalog.Parse("{}"), rootPath: root.FullName);
            var items = new StubItemBuilder();
            using var flush = new InventoryFlushService(new Lazy<PlayfieldManager>(() => throw new InvalidOperationException()),
                new QuestDungeonDestinationTests.Persistence(), logger);
            var service = new QuestService(new QuestCatalog(data, logger), new QuestDungeonDestinationTests.QuestStore(),
                items, flush, logger);
            var player = TestWorld.CreatePlayer(1);
            player.QuestLog = new QuestLog();
            player.Playfield = (Playfield)RuntimeHelpers.GetUninitializedObject(typeof(Playfield));
            using var services = new ServiceCollection().AddSingleton(service)
                .AddSingleton(new PlayfieldLocality(123, null)).BuildServiceProvider();
            typeof(Playfield).GetField("_serviceProvider", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(player.Playfield, services);
            var slot = new Identity { Type = IdentityType.Inventory, Instance = player.Inventory.Inventory.FindFreeSlot() };
            var effect = new ItemSpell { FunctionType = (int)FunctionType.SpawnQuest, Target = (int)ItemTarget.Target, Arguments = ["QST1"] };
            var inventory = new StubInventoryRepository();
            var starter = TestWorld.CreateItem(lowId: 88001, highId: 88001, can: CanFlags.Use, onUse: [effect]);
            var other = TestWorld.CreateItem(lowId: 88002, highId: 88002, can: CanFlags.Use, onUse: [effect]);
            Assert.IsTrue(player.Inventory.Inventory.Add(slot.Instance, other));
            Assert.IsFalse(other.ExecuteUse(player, slot, inventory, items));
            Assert.IsFalse(starter.ExecuteUse(player, slot, inventory, items));
            player.Inventory.Inventory.Remove(slot.Instance);
            Assert.IsTrue(player.Inventory.Inventory.Add(slot.Instance, starter));
            Assert.IsFalse(starter.ExecuteUse(player, slot, inventory, items, TestWorld.CreatePlayer(2)));
            effect.Arguments = ["QST2"];
            Assert.IsFalse(starter.ExecuteUse(player, slot, inventory, items));
            effect.Arguments = ["QST1"];
            Assert.IsEmpty(player.QuestLog.Quests);
            Assert.IsTrue(starter.ExecuteUse(player, slot, inventory, items));
            Assert.IsFalse(starter.ExecuteUse(player, slot, inventory, items));
            player.QuestLog.Quests["QST1"].State = QuestState.Completed;
            Assert.IsFalse(starter.ExecuteUse(player, slot, inventory, items));
            Assert.AreEqual(QuestState.Completed, player.QuestLog.Quests["QST1"].State);
            Assert.IsTrue(service.TryAssignTemplate(player, "QST2", out _));
            player.QuestLog.Quests["QST2"].State = QuestState.Completed;
            Assert.IsTrue(service.TryAssignTemplate(player, "QST2", out _));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
