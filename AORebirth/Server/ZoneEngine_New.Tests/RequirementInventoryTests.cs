namespace ZoneEngine_New.Tests
{
    using AORebirth.Enums;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using SmokeLounge.AOtomation.Messaging.GameData;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Inventory;

    [TestClass]
    public sealed class RequirementInventoryTests
    {
        static ItemRequirement Row(Operator op, int value = 0, CharacterStat stat = 0)
            => new() { Operator = (int)op, StatNumber = (int)stat, Value = value };

        [TestMethod]
        public void UnhydratedPagesCannotSatisfyInventoryPredicatesEvenUnderNegation()
        {
            var player = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 1 },
                new StubLogger(), new StubItemBuilder());
            Assert.IsFalse(player.Inventory.IsHydrated);
            foreach (var requirement in new[] { Row((Operator)106, 1), Row((Operator)111), Row((Operator)125, 2) })
            {
                Assert.IsNull(player.ResolveRequirement(requirement));
                var actor = new RequirementSubject(stat => player.Stats.Get(stat), player.ResolveRequirement);
                Assert.IsNull(ItemTemplate.EvaluateProgram([requirement, Row(Operator.Not)],
                    new ItemTemplate.RequirementContext(actor, actor, null)));
            }
        }

        [TestMethod]
        public void FreeSlotsCountOccupiedPlacementsBeforeReservationsAndIgnoreStackSize()
        {
            var player = TestWorld.CreatePlayer(1);
            var bag = player.Inventory.Inventory;
            bool? HasSpace(int threshold) => player.ResolveRequirement(Row((Operator)106, threshold));
            Assert.AreEqual<bool?>(true, HasSpace(30));
            Assert.AreEqual<bool?>(false, HasSpace(31));
            Assert.IsTrue(bag.Add(64, TestWorld.CreateItem(stackCount: 90, can: CanFlags.Stackable)));
            Assert.AreEqual<bool?>(true, HasSpace(29));
            Assert.AreEqual<bool?>(false, HasSpace(30));

            TestWorld.FillInventory(player);
            foreach (int threshold in new[] { int.MinValue, -1, 0, 1, 2 })
                Assert.AreEqual<bool?>(false, HasSpace(threshold));

            Assert.IsNotNull(bag.Remove(93));
            Assert.IsTrue(bag.TryReserve(93));
            Assert.AreEqual(-1, bag.FindFreeSlot());
            foreach (int threshold in new[] { int.MinValue, -1, 0, 1 })
                Assert.AreEqual<bool?>(true, HasSpace(threshold));
            Assert.AreEqual<bool?>(false, HasSpace(2));

            bag.ReleaseReservation(93);
            Assert.IsNotNull(bag.Remove(65));
            Assert.AreEqual<bool?>(true, HasSpace(2));
            Assert.AreEqual<bool?>(false, HasSpace(3));
        }

        [TestMethod]
        public void VehicleCheckReadsOnlyEquipmentSlotOneAndRequiresExactlyOne()
        {
            var player = TestWorld.CreatePlayer(1);
            var equipment = player.Inventory.Equipment;
            bool? Allowed() => player.ResolveRequirement(Row((Operator)111));
            Assert.AreEqual<bool?>(true, Allowed());
            var vehicle = TestWorld.CreateItem();
            vehicle.Definition.Stats[CharacterStat.IsVehicle] = 1;
            Assert.IsTrue(equipment.Add(2, vehicle));
            Assert.AreEqual<bool?>(true, Allowed());
            Assert.AreSame(vehicle, equipment.Remove(2));
            Assert.IsTrue(equipment.Add(1, vehicle));
            Assert.AreEqual<bool?>(false, Allowed());
            vehicle.Definition.Stats[CharacterStat.IsVehicle] = 2;
            Assert.AreEqual<bool?>(true, Allowed());
            vehicle.Definition.Stats.Remove(CharacterStat.IsVehicle);
            Assert.AreEqual<bool?>(true, Allowed());
        }

        [TestMethod]
        public void EmptyWearPagesRequireTheExplicitUserAndExcludeCarriedSlot64()
        {
            var player = TestWorld.CreatePlayer(1);
            var pages = player.Inventory;
            var check = Row((Operator)125, 2);
            var item = new ItemTemplate
            {
                Actions = [new ItemAction { ActionType = (int)ActionType.ToUse, Requirements = [check] }]
            };
            bool Allowed() => item.MeetsActionRequirements(stat => player.Stats.Get(stat),
                ActionType.ToUse, player.ResolveRequirement);

            Assert.IsTrue(pages.Inventory.Add(64, TestWorld.CreateItem()));
            Assert.AreEqual<bool?>(true, player.ResolveRequirement(check));
            Assert.IsTrue(Allowed());
            Assert.IsFalse(ItemTemplate.MeetsRequirements([check], stat => player.Stats.Get(stat),
                player.ResolveRequirement));
            Assert.IsFalse(ItemTemplate.MeetsRequirements([check, Row(Operator.Not)],
                stat => player.Stats.Get(stat), player.ResolveRequirement));

            foreach (var page in new[] { pages.Equipment, pages.Armor, pages.Implant, pages.Social })
            {
                foreach (int slot in new[] { page.Offset, page.Offset + page.Capacity - 1 })
                {
                    Assert.IsTrue(page.Add(slot, TestWorld.CreateItem(instanceId: 2)));
                    Assert.AreEqual<bool?>(false, player.ResolveRequirement(check), $"Occupied wear slot {slot}");
                    Assert.IsFalse(Allowed(), $"Occupied wear slot {slot}");
                    Assert.IsNotNull(page.Remove(slot));
                    Assert.IsTrue(Allowed());
                }
            }
        }

        [TestMethod]
        [DataRow(CharacterStat.Clan)]
        [DataRow(CharacterStat.Side)]
        public void SelectedTargetComparisonRequiresALiveRegisteredTarget(CharacterStat stat)
        {
            using var world = new TriggerTestWorld();
            var actor = world.First;
            var target = world.Second;
            var check = Row((Operator)85, stat: stat);
            actor.Stats.Set(stat, 1);
            target.Stats.Set(stat, 1);
            Assert.IsNull(actor.ResolveRequirement(check));
            actor.SetTarget(target.Identity);
            Assert.AreEqual<bool?>(true, actor.ResolveRequirement(check));
            target.Stats.Set(stat, 2);
            actor.Stats.AddBonus(stat, 1);
            Assert.AreEqual<bool?>(false, actor.ResolveRequirement(check));
            actor.Stats.Set(stat, 2);
            Assert.AreEqual<bool?>(true, actor.ResolveRequirement(check));
            world.Registry.Unregister(target.Identity);
            Assert.IsNull(actor.ResolveRequirement(check));
            Assert.IsFalse(ItemTemplate.MeetsRequirements([check, Row(Operator.Not)],
                key => actor.Stats.Get(key), actor.ResolveRequirement));
        }
    }
}
