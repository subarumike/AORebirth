namespace ZoneEngine_New.Tests;

using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using AORebirth.Interfaces.Persistence.Missions;
using SmokeLounge.AOtomation.Messaging.GameData;

public sealed partial class AretePhaseThreeTests
{
    [TestMethod]
    [DataRow(156695, 100, 80)]
    [DataRow(156696, 40, 30)]
    [DataRow(156696, 70, 55)]
    [DataRow(156696, 40, 0)]
    public void PersonalSafeExchangesOnceForMaterialAndEligibleDisc(int id, int quality, int center)
    {
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        var db = new Storage();
        int key = ids.Allocate();
        db.Dao.Items.Add(key, new MissionItemInstanceData
        {
            InstanceId = key, ContainerType = (int)IdentityType.Inventory, ContainerInstance = 111,
            ContainerPlacement = 64, LowId = id, HighId = quality == 70 ? 156695 : id, Quality = quality, StackCount = 1
        });
        if (center == 0)
        {
            for (int slot = 65; slot < 94; ++slot)
            {
                int item = ids.Allocate();
                db.Dao.Items.Add(item, new MissionItemInstanceData
                {
                    InstanceId = item, ContainerType = (int)IdentityType.Inventory, ContainerInstance = 111,
                    ContainerPlacement = slot, LowId = 248323, HighId = 248323, Quality = 1, StackCount = 1
                });
            }
            using var full = new Journey(db, ids);
            full.Player.Stats.Set(CharacterStat.BreakingEntry, 1200);
            full.UseInventory(id);
            Assert.AreEqual(1, full.Held(id));
            Assert.AreEqual(30, db.Inventory().Length);
            Assert.AreEqual(id, db.Restart().Dao.Items[key].LowId);
            return;
        }
        using (var journey = new Journey(db, ids))
        {
            var program = journey.Player.Inventory.Inventory.Content.Values.Single().Definition
                .SpellList[AORebirth.Enums.EventType.OnUse];
            Assert.IsTrue(program.Any(row => row.TryReadString(0, out string hash) && hash == "INDI"
                && row.TryReadInt(1, out int ql) && ql == center));
            journey.Player.Stats.Set(CharacterStat.BreakingEntry, 1);
            journey.UseInventory(id);
            Assert.AreEqual(1, journey.Held(id));
            Assert.AreEqual(1, db.Inventory().Length);
            journey.Player.Stats.Set(CharacterStat.BreakingEntry, 1200);
            journey.UseInventory(id);
            Assert.AreEqual(0, journey.Held(id), journey.LastError);
        }

        var restored = db.Restart();
        using var next = new Journey(restored, ids);
        var inventory = next.Player.Inventory.Inventory.Content.Values;
        Assert.AreEqual(2, inventory.Count);
        Assert.AreEqual(2, restored.Inventory().Length);
        var data = RequirementMaskTests.Data;
        Assert.IsFalse(data.CanResolveItemHash("INDI"));
        var eligible = data.GetEquipmentLootMembers("INDI")!
            .Where(member => member.MinCenter <= center && center <= member.MaxCenter)
            .SelectMany(member => member.Family.TemplateIds).ToHashSet();
        Assert.AreEqual(1, inventory.Count(item => eligible.Contains(item.LowId)));
        Assert.AreEqual(quality, inventory.Single(item => !eligible.Contains(item.LowId)).Quality);
    }
}
