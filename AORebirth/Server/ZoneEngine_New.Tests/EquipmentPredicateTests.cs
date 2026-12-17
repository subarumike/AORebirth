namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;

[TestClass]
public sealed class EquipmentPredicateTests
{
    static readonly Lazy<ItemBuilder> Items = new(() => new ItemBuilder(RequirementMaskTests.Catalog, new StubLogger()));

    [TestMethod]
    public void AllAuthoredEquipmentLeavesReadOnlyTheirOwnSlotClass()
    {
        var player = TestWorld.CreatePlayer(1);
        var inventory = player.Inventory;
        var owners = new HashSet<int>();
        var operands = new HashSet<int>();
        int[] actionCounts = new int[4], eventCounts = new int[4];
        int wrong = 0, wearerRows = 0, targetRows = 0;
        foreach (var template in RequirementMaskTests.Catalog.Templates)
        {
            foreach (var action in template.Actions)
                Check(template, action.Requirements, actionCounts);
            foreach (var rows in template.SpellList.Values)
                foreach (var spell in rows)
                    Check(template, spell.Requirements, eventCounts, spell);
        }

        CollectionAssert.AreEqual(new[] { 52, 620, 73, 104 }, actionCounts);
        CollectionAssert.AreEqual(new[] { 3, 2, 117, 51 }, eventCounts);
        Assert.AreEqual((172, 1), (wearerRows, targetRows));
        Assert.AreEqual((189, 214), (owners.Count, operands.Count));
        Assert.AreEqual(0, wrong, "Unexpected player decisions over six page states per shipped criterion");

        void Check(ItemTemplate template, List<ItemRequirement> requirements, int[] counts, ItemSpell? spell = null)
        {
            foreach (var row in requirements)
            {
                if (row.Operator is < 31 or > 34)
                    continue;
                owners.Add(template.Id);
                operands.Add(row.Value);
                counts[row.Operator - 31]++;
                if (spell?.Target == (int)ItemTarget.Wearer) wearerRows++;
                if (spell?.Target == (int)ItemTarget.Target) targetRows++;
                var definition = RequirementMaskTests.Catalog.Require(row.Value);
                var item = Items.Value.Create(row.Value, row.Value, definition.Quality, ItemSource.Command, instanceId: 42);
                // These deliberately controlled placements test predicates, not equip legality.
                bool positive = row.Operator is 31 or 33;
                bool worn = row.Operator is 31 or 32;
                if (player.ResolveRequirement(row) != !positive) wrong++;
                foreach (var page in new[] { inventory.Armor, inventory.Equipment, inventory.Implant, inventory.Social, inventory.Inventory })
                {
                    Assert.IsTrue(page.Add(page.Offset, item));
                    bool present = page == (worn ? inventory.Armor : inventory.Equipment);
                    if (player.ResolveRequirement(row) != (present == positive)) wrong++;
                    Assert.AreSame(item, page.Remove(page.Offset));
                }
            }
        }
    }

    [TestMethod]
    [DataRow(true, 1)]
    [DataRow(true, 150)]
    [DataRow(true, 300)]
    [DataRow(false, 25)]
    [DataRow(false, 95)]
    [DataRow(false, 200)]
    public void LiveAndFrozenViewsFollowThePublishedLowWordEvenAtMaximumQl(bool worn, int quality)
    {
        var actor = TestWorld.CreatePlayer(2);
        var page = worn ? actor.Inventory.Armor : actor.Inventory.Equipment;
        int slot = worn ? 31 : 3;
        var (low, high) = worn ? (267560, 267561) : (85907, 85908);
        var item = Items.Value.Create(low, high, quality, ItemSource.Command, instanceId: 80);
        Assert.IsTrue(page.Add(slot, item));
        item.Locked = true;
        item.PlayshiftSuppressed = true;
        var wire = actor.Inventory.BuildInventorySlots().Single(s => s.Placement == slot);
        Assert.AreEqual(low, wire.ItemLowId);
        Assert.AreEqual(high, wire.ItemHighId);
        Assert.AreEqual(quality, (int)wire.Quality);
        var snapshot = actor.CaptureWorldKillXpInputs();
        var queries = new List<(ItemRequirement Row, bool Expected)>();
        foreach (int op in new[] { 31, 32, 33, 34 })
        foreach (int id in new[] { low, high })
        {
            bool found = (op <= 32) == worn && id == low;
            queries.Add((new ItemRequirement { Operator = op, Value = id }, found == (op is 31 or 33)));
        }
        var live = queries.Select(q => actor.ResolveRequirement(q.Row)).ToArray();
        item.Locked = false;
        Assert.AreSame(item, page.Remove(slot));
        var frozen = queries.Select(q => snapshot.ResolveRequirement(q.Row)).ToArray();
        var expected = queries.Select(q => (bool?)q.Expected).ToArray();
        CollectionAssert.AreEqual(expected, frozen, "Kill credit must evaluate the captured inventory");
        CollectionAssert.AreEqual(expected, live, "Player requirements must use the same identity");
        foreach (var (row, _) in queries)
            Assert.AreEqual(row.Operator is 32 or 34, actor.ResolveRequirement(row));
    }

    [TestMethod]
    public void MissingInventoryCannotBeInvertedIntoPermission()
    {
        var actor = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 1 },
            new StubLogger(), Items.Value);
        Assert.IsFalse(actor.Inventory.IsHydrated);
        foreach (int op in new[] { 31, 32, 33, 34 })
        {
            var row = new ItemRequirement { Operator = op, Value = 267560 };
            Assert.IsNull(actor.ResolveRequirement(row));
            Assert.IsFalse(ItemTemplate.MeetsRequirements([row, new() { Operator = (int)Operator.Not }],
                stat => actor.Stats.Get(stat), actor.ResolveRequirement));
        }
    }

    [TestMethod]
    public void SlotClassAndHydrationAreRequiredEvenOnTheRightPage()
    {
        var actor = TestWorld.CreatePlayer(1);
        var inventory = actor.Inventory;
        var item = Items.Value.Create(267560, 267561, 150, ItemSource.Command, instanceId: 1);
        foreach (bool wielded in new[] { false, true })
        {
            var page = wielded ? inventory.Equipment : inventory.Armor;
            int first = wielded ? 0 : 16;
            foreach (int slot in new[] { first - 1, first, first + 15, first + 16 })
            {
                // Deliberately inject raw placements outside the page allocator.
                page.Content.Add(slot, item);
                Assert.AreEqual(slot >= first && slot < first + 16, inventory.IsEquipped(item.LowId, wielded));
                page.Content.Remove(slot);
            }

            page.IsHydrated = false;
            var absent = new ItemRequirement { Operator = wielded ? 34 : 32, Value = item.LowId };
            var snapshot = actor.CaptureWorldKillXpInputs();
            Assert.IsNull(actor.ResolveRequirement(absent));
            page.IsHydrated = true;
            Assert.IsTrue(actor.ResolveRequirement(absent));
            Assert.IsNull(snapshot.ResolveRequirement(absent));
        }
    }

    [TestMethod]
    public void SelectedActorAndProspectiveExclusionsAreIndependent()
    {
        var caster = TestWorld.CreatePlayer(1);
        var wearer = TestWorld.CreatePlayer(2);
        var inventory = wearer.Inventory;
        var left = Items.Value.Create(267560, 267561, 150, ItemSource.Command, instanceId: 1);
        var right = Items.Value.Create(267560, 267561, 300, ItemSource.Command, instanceId: 2);
        Assert.IsTrue(inventory.Armor.Add(29, right));
        Assert.IsTrue(inventory.Armor.Add(31, left));
        Assert.IsTrue(inventory.IsEquipped(left.LowId, false, left));
        Assert.IsTrue(inventory.IsEquipped(left.LowId, false, right));
        Assert.IsFalse(inventory.IsEquipped(left.LowId, false, left, right));
        Assert.IsFalse(inventory.IsEquipped(left.HighId, false));
        ItemRequirement[] program =
        [
            new() { Operator = (int)Operator.OnTarget },
            new() { Operator = 31, Value = left.LowId }
        ];
        bool Matches(Player actor, Player target) => ItemTemplate.MeetsRequirements(program,
            stat => actor.Stats.Get(stat), actor.ResolveRequirement,
            stat => target.Stats.Get(stat), target.ResolveRequirement);
        Assert.IsTrue(Matches(caster, wearer));
        Assert.IsFalse(Matches(wearer, caster));
    }
}
