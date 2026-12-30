namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Tradeskills;

[TestClass]
[DoNotParallelize]
public sealed class MedicalCrystalTests
{
    static readonly Lazy<TradeskillCatalog> Catalog = new(() => TradeskillCatalog.Load(RequirementMaskTests.Data.RootPath));
    static Identity Slot(int at) => new() { Type = IdentityType.Inventory, Instance = at };

    [TestMethod]
    [DataRow(50, 144809, 149831)]
    [DataRow(51, 149831, 149830)]
    [DataRow(67, 149831, 149830)]
    [DataRow(125, 149831, 149830)]
    [DataRow(126, 149830, 144810)]
    [DataRow(255, 149830, 144810)]
    public void BothInterfacesReportTheApplicableBandAndConsumeOnlyOnSuccess(int quality, int low, int high)
    {
        var templates = QuestDungeonDestinationTests.RuntimeItems.Value;
        foreach (bool window in new[] { false, true })
        foreach (var missing in new[] { CharacterStat.ElectricalEngineering, CharacterStat.QuantumFT })
        {
            using var world = new InventoryActionTests.World();
            var logger = new StubLogger();
            var builder = new ItemBuilder(templates, world.Ids, logger);
            var service = new TradeskillService(Catalog.Value, world.Actions, builder, templates, logger);
            var player = world.Player;
            var main = player.Inventory.Inventory;
            Item Add(int first, int last, int ql, int at)
            {
                var item = builder.Create(first, last, ql, ItemSource.Other, instanceId: at + 1000);
                Assert.IsTrue(main.Add(at, item));
                world.Persistence.Rows.Add(item.InstanceId, item.ToRecord(main.Identity, at, 1));
                item.IsPersisted = true;
                return item;
            }
            var pattern = Add(149881, 149881, 75, 64);
            var crystal = Add(144801, 144802, quality, 65);
            int needed = (quality * 9 + 1) / 2;
            if (quality == 67)
                Assert.AreEqual(302, needed);
            player.Stats.Set(CharacterStat.ElectricalEngineering, needed);
            player.Stats.Set(CharacterStat.QuantumFT, needed);
            player.Stats.Set(missing, needed - 1);
            if (window)
            {
                service.SourceChanged(player, (int)IdentityType.Inventory, 64);
                service.TargetChanged(player, (int)IdentityType.Inventory, 65);
                var requirement = world.Session.Messages.OfType<CharacterActionMessage>()
                    .Single(m => m.Action == CharacterActionType.TradeskillRequirement);
                Assert.AreEqual((int)missing, requirement.Parameter1);
                Assert.AreEqual(needed, requirement.Parameter2);
                service.BuildPressed(player, quality);
            }
            else
                Assert.AreEqual(TradeskillService.CombineOutcome.Refused, service.TryCombineDrag(player, Slot(64), Slot(65)));

            Assert.AreEqual(0, world.Persistence.Calls);
            Assert.AreSame(pattern, main.Content[64]);
            Assert.AreSame(crystal, main.Content[65]);
            var text = world.Session.Messages.OfType<FormatFeedbackMessage>().Last();
            Assert.AreEqual(ClientFeedback.FormatText(ClientFeedback.CombineNeedsSkill,
                pattern.Definition.Name, crystal.Definition.Name, needed, missing.ToString()), text.FormattedMessage);

            player.Stats.Set(missing, needed);
            if (window)
            {
                service.TargetChanged(player, (int)IdentityType.Inventory, 65);
                service.BuildPressed(player, quality);
            }
            else
                Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(player, Slot(64), Slot(65)));
            Assert.AreEqual(1, world.Persistence.Calls);
            var output = main.Content.Values.Single();
            Assert.AreEqual((low, high, quality), (output.LowId, output.HighId, output.Quality));
            foreach (var ingredient in new[] { crystal, pattern })
                Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[ingredient.InstanceId].ContainerType);
        }
    }
}
