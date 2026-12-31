namespace ZoneEngine_New.Tests;

using System.Collections.Generic;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Playfield;
using World = ZoneEngine_New.Tests.InventoryActionTests.World;

[TestClass]
public sealed class GlobalResearchItemTests
{
    static ItemTemplateCatalog Catalog => RequirementMaskTests.Catalog;

    [TestMethod]
    public void AllItemAndEffectReferencesResolveIntermediateAndFinalTiersOnEverySide()
    {
        Player[] players = [TestWorld.CreatePlayer(1), TestWorld.CreatePlayer(2), TestWorld.CreatePlayer(3)];
        for (int side = 0; side < players.Length; side++)
        {
            players[side].Stats.Set(CharacterStat.Side, side);
        }

        var tiers = new HashSet<int>();
        var affected = new HashSet<int>();
        var vehicles = new HashSet<int>();
        int positive = 0, negative = 0, wear = 0;
        foreach (ItemTemplate item in Catalog.Templates)
        {
            foreach (ItemAction action in item.Actions)
            {
                if (Check(item.Id, action.Requirements) && action.ActionType == (int)ActionType.ToWear)
                {
                    wear++;
                    foreach (Player player in players)
                    {
                        Assert.IsTrue(item.MeetsActionRequirements(stat => player.Stats.Get(stat),
                            ActionType.ToWear, player.ResolveRequirement), $"Prerequisite on {item.Id}");
                    }
                }
            }
            foreach (var spells in item.SpellList.Values)
            {
                foreach (ItemSpell spell in spells)
                {
                    if (Check(item.Id, spell.Requirements))
                    {
                        vehicles.Add(item.Id);
                    }
                }
            }
        }

        Assert.AreEqual((54, 57, 316, 210, 33), (tiers.Count, affected.Count, positive, negative, wear));
        CollectionAssert.AreEquivalent(new[] { 262437, 262587, 262590, 263026, 265856, 287222 }, vehicles.ToArray());
        foreach (Player player in players)
        {
            // An untrained alien perk, uncompleted personal research and a gap between global branches.
            foreach (int id in new[] { 1250, 2020, 3013 })
            {
                Assert.AreEqual<bool?>(false, player.ResolveRequirement(new ItemRequirement { Operator = (int)Operator.HasPerk, Value = id }));
                Assert.AreEqual<bool?>(true, player.ResolveRequirement(new ItemRequirement { Operator = (int)Operator.HasNotPerk, Value = id }));
            }
        }

        bool Check(int itemId, List<ItemRequirement> rows)
        {
            bool found = false;
            foreach (ItemRequirement row in rows)
            {
                var op = (Operator)row.Operator;
                if (op is not (Operator.HasPerk or Operator.HasNotPerk) || (PerkCatalog.Default.GetFlags(row.Value) & 0x80) == 0)
                    continue;
                found = true;
                tiers.Add(row.Value);
                affected.Add(itemId);
                bool expected = op == Operator.HasPerk;
                if (expected)
                {
                    positive++;
                }
                else
                {
                    negative++;
                }
                foreach (Player player in players)
                {
                    Assert.AreEqual<bool?>(expected, player.ResolveRequirement(row), $"Item {itemId}, {op} {row.Value}");
                }
            }
            return found;
        }
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public void AllAttunementDevicesStillRequireTheRightLevelAndSlot(int side)
    {
        var items = new ItemBuilder(Catalog, new StubLogger());
        var ranks = new HashSet<int>();
        foreach (int id in Enumerable.Range(269401, 18))
        {
            using var world = new World();
            Player player = world.Player;
            player.Stats.Set(CharacterStat.Side, side);
            player.Stats.Set(CharacterStat.Health, 100);
            var item = items.Create(id, id, 100, ItemSource.Command, instanceId: 17);
            item.IsPersisted = true;
            var template = item.Definition;
            var wield = template.Actions.Single(action => action.ActionType == (int)ActionType.ToWield);
            int rank = wield.Requirements.Single(row => row.Operator == (int)Operator.HasPerk).Value;
            Assert.IsTrue(ranks.Add(rank));
            int minLevel = ((rank - 3200) % 3) switch { 0 => 50, 1 => 150, _ => 200 };
            var inventory = player.Inventory.Inventory;
            var equipment = player.Inventory.Equipment;
            Assert.IsTrue(inventory.Add(inventory.Offset, item));
            world.Persistence.Rows[item.InstanceId] = item.ToRecord(inventory.Identity, inventory.Offset, item.StackCount);
            var moves = new InventoryMoveService(new StubLogger(), world.Flush, world.Actions);
            player.Stats.Set(CharacterStat.Level, minLevel - 1);
            player.Rebase();
            Equip(WeaponSlots.Hud3, false);
            player.Stats.Set(CharacterStat.Level, minLevel);
            player.Rebase();
            Assert.IsFalse(template.MeetsActionRequirements(stat => player.Stats.Get(stat), ActionType.ToWield,
                row => row.Operator == (int)Operator.HasPerk ? false : player.ResolveRequirement(row)));
            Equip(WeaponSlots.Hud1, false);
            Equip(WeaponSlots.Hud3, true);

            void Equip(WeaponSlots slot, bool allowed)
            {
                int destination = equipment.Offset + (int)slot - 1;
                moves.Handle(player, new ClientMoveItemToInventoryMessage
                {
                    SourceContainer = new Identity { Type = IdentityType.Inventory, Instance = inventory.Offset },
                    TargetPlacement = destination
                });
                moves.Tick(player.Playfield!, deltaTime: 60);
                Assert.AreEqual(allowed, equipment.Content.ContainsKey(destination), $"Device {id}, side {side}, slot {slot}");
                Assert.AreSame(item, allowed ? equipment.Content[destination] : inventory.Content[inventory.Offset]);
                Assert.AreEqual(allowed ? 1 : 0, world.Persistence.Calls);
                Assert.AreEqual(allowed ? destination : inventory.Offset, world.Persistence.Rows[item.InstanceId].ContainerPlacement);
            }
        }
        CollectionAssert.AreEquivalent(Enumerable.Range(3200, 18).ToArray(), ranks.ToArray());
    }

    [TestMethod]
    public void AllDeviceUpgradesExchangeOneItemForTheNextWieldableRank()
    {
        var devices = Enumerable.Range(269401, 18).Select(Catalog.Require)
            .ToDictionary(item => Rank(item, ActionType.ToWield));
        int upgrades = 0;
        foreach (var (rank, item) in devices)
        {
            if (!item.SpellList.TryGetValue(EventType.OnUse, out var effects))
                continue;
            Assert.AreEqual(ItemUsePolicy.InventoryBundle, item.UsePolicy);
            Assert.AreEqual(rank + 1, Rank(item, ActionType.ToUse));
            Assert.IsTrue(ItemUseFunctions.TryReadInventoryExchangeReward(effects[0], out string hash, out int quality));
            Assert.AreEqual(100, quality);
            Assert.IsTrue(RequirementMaskTests.Data.TryGetHashInstance(hash, out var result));
            Assert.AreEqual(devices[rank + 1].Id, result.TemplateIds.Single());
            if (item.Id == 269408)
            {
                Assert.AreEqual("AttunementMedical3", hash);
                Assert.AreEqual(269409, result.TemplateIds.Single());
                Assert.IsFalse(RequirementMaskTests.Data.TryGetHashInstance("RSAU", out _));
            }
            upgrades++;
        }
        Assert.AreEqual(12, upgrades);

        static int Rank(ItemTemplate item, ActionType action) => item.Actions.Single(a => a.ActionType == (int)action)
            .Requirements.Single(r => r.Operator == (int)Operator.HasPerk).Value;
    }

    [TestMethod]
    public void FailedMedicalUpgradeRetainsSourceAndPublishesNoReplacement()
    {
        var templates = QuestDungeonDestinationTests.RuntimeItems.Value;
        var ids = new StubInstanceIdAllocator();
        var items = new ItemBuilder(templates, ids, new StubLogger());
        var inventory = new MissionChestObjectiveIntegrationTests.ObjectiveInventory(new AuthoredMissionTestDao());
        using var fixture = new QuestDungeonDestinationTests.Fixture(items: items, templates: templates, inventory: inventory, ids: ids);
        var field = fixture.CreateWorld(25);
        var player = fixture.Player;
        player.Playfield = field;
        player.Motor.PlaceOnGround(player.Position);
        field.GetRequiredService<DynelRegistry>().Register(player);
        player.Stats.Set(CharacterStat.Level, 200);
        var bag = player.Inventory.Inventory;
        var device = items.CreateWithNewInstance(269408, 269408, 100, ItemSource.Other);
        device.IsPersisted = true;
        Assert.IsTrue(bag.Add(bag.Offset, device));
        fixture.Persistence.BeforeMutation = _ => throw new System.InvalidOperationException("Reject before commit.");
        var uses = field.GetRequiredService<ItemUseService>();
        var slot = new Identity { Type = IdentityType.Inventory, Instance = bag.Offset };
        if (uses.TryBegin(player, slot, device) == ItemUseStart.Started)
            uses.Tick(30);
        Assert.AreEqual(1, fixture.Persistence.MutationCalls);
        Assert.AreSame(device, bag.Content.Values.Single());
        Assert.AreEqual(1, device.StackCount);
        Assert.IsFalse(fixture.Session.Sent.Any(m => m is AddTemplateMessage
            or CharacterActionMessage { Action: CharacterActionType.DeleteItem }));
    }

    [TestMethod]
    public void PersonalMechUsesTheFullyUpgradedBranchOnlyWithExpansionAccess()
    {
        var player = TestWorld.CreatePlayer(1);
        var effects = Catalog.Require(262437).SpellList[EventType.OnUse];
        var models = effects.Where(row => row.Is(FunctionType.Set) && row.TryReadInt(0, out int stat)
            && stat == (int)CharacterStat.MechData).ToArray();
        var basic = models.First(row => row.Requirements.Any(r => r.Operator == (int)Operator.HasNotPerk));
        var upgraded = models.First(row => row.Requirements.Any(r => r.Operator == (int)Operator.HasPerk));
        Assert.IsFalse(Matches(basic, 64));
        Assert.IsTrue(Matches(upgraded, 64));
        Assert.IsFalse(Matches(upgraded, 0));

        bool Matches(ItemSpell effect, int expansion) => ItemTemplate.MeetsRequirements(effect.Requirements,
            stat => stat switch
            {
                CharacterStat.Breed => 1,
                CharacterStat.Sex => 2,
                CharacterStat.Expansion => expansion,
                _ => 0
            }, player.ResolveRequirement);
    }
}
