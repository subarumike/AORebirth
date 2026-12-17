namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using World = ZoneEngine_New.Tests.InventoryActionTests.World;

[TestClass]
public sealed class ProspectiveEquipmentMoveTests
{
    static readonly Lazy<ItemBuilder> Items = new(() => new ItemBuilder(RequirementMaskTests.Catalog, new StubLogger()));

    [TestMethod]
    public void RingCanChangeFingersOrBeReplacedButCannotOccupyBoth()
    {
        using var world = new World();
        var player = world.Player;
        PrepareAdventurer(player);
        var bag = player.Inventory.Inventory;
        var armor = player.Inventory.Armor;
        int right = armor.Offset + (int)ArmorSlots.RightFinger - 1;
        int left = armor.Offset + (int)ArmorSlots.LeftFinger - 1;
        // Jayde's Odyssey ring. Both endpoint templates forbid wearing another of either ID.
        var first = Add(bag, 64, 267560, 267561, 1);
        var second = Add(bag, 65, 267560, 267561, 300);
        int Bonus() => player.Stats.GetOrZero(CharacterStat.AMSModifier, StatDetail.Bonus);

        Move(world, bag, 64, armor, right);
        Assert.AreEqual(1, Bonus());
        Move(world, bag, 65, armor, left, allowed: false);
        Assert.AreSame(first, armor.Content[right]);
        Assert.AreEqual(1, Bonus());

        Move(world, armor, right, armor, left);
        Assert.AreEqual(1, Bonus());
        Move(world, bag, 65, armor, left);
        Assert.AreSame(first, bag.Content[65]);
        Assert.AreSame(second, armor.Content[left]);
        Assert.AreEqual(20, Bonus());

        Move(world, armor, left, bag, 64);
        Assert.AreEqual(0, Bonus());
        Move(world, bag, 65, armor, right);
        Assert.AreEqual(1, Bonus());
    }

    [TestMethod]
    public void UtilitySwapChecksTheDisplacedItemsWieldProgramBeforeLockingEitherItem()
    {
        using var world = new World();
        var player = world.Player;
        player.Stats.Set(CharacterStat.Health, 100);
        player.Stats.Set(CharacterStat.FastAttack, 1000);
        player.Stats.Set(CharacterStat.Riposte, 1000);
        var bag = player.Inventory.Inventory;
        var weapons = player.Inventory.Equipment;
        const int first = (int)WeaponSlots.Util1, second = (int)WeaponSlots.Util2;
        // Flurry of Blows at QL 95 interpolates 40% of the way from +5 to +50.
        var flurry = Add(bag, 64, 85907, 85908, 95);
        var shield = Add(bag, 65, 70254, 70251, 200);
        Add(bag, 66, 85908, 85908, 200);
        int Bonus(CharacterStat stat) => player.Stats.GetOrZero(stat, StatDetail.Bonus);

        Move(world, bag, 64, weapons, first);
        Assert.AreEqual(23, Bonus(CharacterStat.MeleeInit));
        Move(world, bag, 66, weapons, second, allowed: false);
        Assert.AreEqual(23, Bonus(CharacterStat.MeleeInit));
        Move(world, bag, 65, weapons, second);
        Assert.AreEqual(15, Bonus(CharacterStat.ShieldProjectileAC));

        player.Stats.Set(CharacterStat.Riposte, 999);
        Move(world, weapons, first, weapons, second, allowed: false);
        Assert.AreEqual(23, Bonus(CharacterStat.MeleeInit));
        Assert.AreEqual(15, Bonus(CharacterStat.ShieldProjectileAC));
        player.Stats.Set(CharacterStat.Riposte, 1000);
        Move(world, weapons, first, weapons, second);
        Assert.AreSame(flurry, weapons.Content[second]);
        Assert.AreSame(shield, weapons.Content[first]);
        Assert.AreEqual(23, Bonus(CharacterStat.MeleeInit));
        Assert.AreEqual(15, Bonus(CharacterStat.ShieldProjectileAC));

        Move(world, weapons, second, bag, 64);
        Assert.AreEqual(0, Bonus(CharacterStat.MeleeInit));
        Assert.AreEqual(15, Bonus(CharacterStat.ShieldProjectileAC));
        Move(world, bag, 66, weapons, second);
        Assert.AreEqual(50, Bonus(CharacterStat.MeleeInit));
    }

    [TestMethod]
    [DataRow(Operator.HasWornItem, 267560, true)]
    [DataRow(Operator.HasWornItem, 267561, false)]
    [DataRow(Operator.HasNotWornItem, 267561, true)]
    [DataRow(Operator.HasWieldedItem, 85907, true)]
    [DataRow(Operator.HasWieldedItem, 85908, false)]
    [DataRow(Operator.HasNotWieldedItem, 85908, true)]
    [DataRow(Operator.HasWornItem, 85907, false)]
    [DataRow(Operator.HasNotWornItem, 85907, true)]
    [DataRow(Operator.HasWieldedItem, 267560, false)]
    [DataRow(Operator.HasWornItem, 25806, false)]
    [DataRow(Operator.HasNotWornItem, 25806, true)]
    public void MoveAdmissionUsesTheRequestedPageAndFirstEndpointEvenAtMaximumQuality(
        Operator op, int requiredId, bool allowed)
    {
        using var world = new World();
        var player = world.Player;
        PrepareAdventurer(player);
        var pages = player.Inventory;
        var ring = Add(pages.Armor, pages.Armor.Offset + (int)ArmorSlots.RightFinger - 1, 267560, 267561, 300);
        var flurry = Add(pages.Equipment, (int)WeaponSlots.Util1, 85907, 85908, 200);
        Add(pages.Implant, pages.Implant.Offset + 12, 25806, 25806, 1);
        player.Rebase();
        Assert.AreEqual(ring.HighId, ring.Definition.Id);
        Assert.AreEqual(flurry.HighId, flurry.Definition.Id);

        // The real one-only programs above name both endpoints. A test-only HUD
        // item isolates one operand in the same production move resolver.
        const int hud = (int)WeaponSlots.Hud1;
        var probe = TestWorld.CreateItem(instanceId: 101, persisted: false);
        probe.Definition.Stats[CharacterStat.ItemClass] = (int)ItemClass.Utility;
        probe.Definition.Stats[CharacterStat.Slot] = 1 << hud;
        probe.Definition.Actions.Add(new ItemAction
        {
            ActionType = (int)ActionType.ToWield,
            Requirements = [new ItemRequirement { Operator = (int)op, Value = requiredId }]
        });
        probe.SpellList[EventType.OnWear] = [new ItemSpell
        {
            FunctionType = (int)FunctionType.Modify,
            Arguments = [(int)CharacterStat.MeleeAC, 17]
        }];
        Assert.IsTrue(pages.Inventory.Add(64, probe));
        Move(world, pages.Inventory, 64, pages.Equipment, hud, allowed);
        Assert.AreEqual(allowed ? 17 : 0, player.Stats.GetOrZero(CharacterStat.MeleeAC, StatDetail.Bonus));
    }

    static void PrepareAdventurer(Player player)
    {
        player.Stats.Set(CharacterStat.Health, 100);
        player.Stats.Set(CharacterStat.Level, 220);
        player.Stats.Set(CharacterStat.Profession, 6);
        player.Stats.Set(CharacterStat.Expansion, 32);
        player.Stats.Set(CharacterStat.Strength, 900);
        player.Stats.Set(CharacterStat.Agility, 1100);
        player.Stats.Set(CharacterStat.FastAttack, 1000);
    }

    static Item Add(Container page, int slot, int low, int high, int quality)
    {
        Item item = Items.Value.Create(low, high, quality, ItemSource.Command, instanceId: slot);
        Assert.AreEqual(quality, item.Quality);
        Assert.IsTrue(page.Add(slot, item));
        return item;
    }

    static void Move(World world, Container source, int from, Container destination, int to, bool allowed = true)
    {
        var player = world.Player;
        var moves = new InventoryMoveService(new StubLogger(), world.Flush, world.Actions);
        var item = source.Content[from];
        destination.Content.TryGetValue(to, out var occupant);
        int commits = world.Persistence.Calls;
        world.Session.Messages.Clear();
        moves.Handle(player, new ClientMoveItemToInventoryMessage
        {
            SourceContainer = new Identity { Type = source.Identity.Type, Instance = from },
            TargetPlacement = to
        });
        Assert.AreEqual(allowed, moves.HasPending(player.Identity.Instance), $"{item.Name} from {from} to {to}");
        Assert.AreEqual(allowed, item.Locked);
        if (occupant != null)
            Assert.AreEqual(allowed, occupant.Locked);
        Assert.AreSame(item, source.Content[from]);
        Assert.AreEqual(commits, world.Persistence.Calls);
        moves.Tick(player.Playfield!, deltaTime: 60);

        Assert.IsFalse(moves.HasPending(player.Identity.Instance));
        Assert.IsFalse(item.Locked);
        if (occupant != null)
            Assert.IsFalse(occupant.Locked);
        Assert.AreEqual(commits + (allowed ? 1 : 0), world.Persistence.Calls);
        Assert.AreEqual(allowed ? 1 : 0, world.Session.Messages.OfType<ContainerAddItemMessage>().Count());
        if (!allowed)
        {
            Assert.AreSame(item, source.Content[from]);
            Assert.AreEqual(occupant != null, destination.Content.TryGetValue(to, out var current));
            Assert.AreSame(occupant, current);
            Assert.IsFalse(world.Session.Messages.OfType<CharacterActionMessage>().Any());
            return;
        }

        Assert.AreSame(item, destination.Content[to]);
        Assert.AreEqual(to, world.Persistence.Rows[item.InstanceId].ContainerPlacement);
        Assert.AreEqual(occupant != null, source.Content.TryGetValue(from, out var replaced));
        Assert.AreSame(occupant, replaced);
        if (occupant != null)
            Assert.AreEqual(from, world.Persistence.Rows[occupant.InstanceId].ContainerPlacement);
    }
}
