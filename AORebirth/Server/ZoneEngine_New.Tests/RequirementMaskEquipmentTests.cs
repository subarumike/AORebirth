namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;
using World = ZoneEngine_New.Tests.InventoryActionTests.World;

[TestClass]
public sealed class RequirementMaskEquipmentTests
{
    static readonly Lazy<ItemBuilder> Items = new(() => new ItemBuilder(RequirementMaskTests.Catalog, new StubLogger()));

    [TestMethod]
    [DataRow(233265, 50, 3, 724)]
    [DataRow(233440, 75, 7, 699)]
    [DataRow(233265, 50, 3, 805)]
    [DataRow(233440, 75, 7, 805)]
    public void CyberdeckReequipAppliesOneBonusAndSatisfiesCrystalAndNano(int id, int bonus, int flags, int startingMc)
    {
        using var world = new World();
        var player = world.Player;
        var stats = player.Stats;
        stats.Set(CharacterStat.Profession, 11);
        stats.Set(CharacterStat.Level, 161);
        stats.Set(CharacterStat.Breed, 3);
        stats.Set(CharacterStat.Sex, 3);
        stats.Set(CharacterStat.Expansion, 2);
        stats.Set(CharacterStat.Specialization, 6);
        stats.Set(CharacterStat.Health, 100);
        player.Rebase();
        const CharacterStat mc = CharacterStat.MaterialCreation;
        stats.Set(mc, startingMc - stats.GetOrZero(mc, StatDetail.Bonus));
        player.Rebase();
        CharacterStat[] skills = [CharacterStat.SensoryImprovement, CharacterStat.MaterialMetamorphosis,
            CharacterStat.BiologicalMetamorphosis, CharacterStat.PsychologicalModification, mc, CharacterStat.SpaceTime];
        var baseline = skills.ToDictionary(s => s, s => stats.GetOrZero(s));
        Assert.AreEqual(startingMc, baseline[mc]);
        var deck = Items.Value.Create(id, id, 1, ItemSource.Command, instanceId: 17);
        Assert.IsTrue(player.Inventory.Inventory.Add(player.Inventory.Inventory.Offset, deck));
        var crystal = Items.Value.Create(218115, 218115, 111, ItemSource.Command, instanceId: 18);
        int slot = player.Inventory.Inventory.Offset + 1;
        Assert.IsTrue(player.Inventory.Inventory.Add(slot, crystal));
        var nano = NanoSpell.From(RequirementMaskTests.Catalog.Require(218114));
        stats.Set(CharacterStat.CurrentNano, 5000);
        for (int cycle = 0; cycle < 3; cycle++)
            TryEquip(world, deck, player.Inventory.Equipment, (int)WeaponSlots.Righthand, true, worn =>
            {
                foreach (var (skill, before) in baseline)
                    Assert.AreEqual(before + (worn ? bonus : 0), stats.GetOrZero(skill), skill.ToString());
                Assert.AreEqual(worn ? flags : 0, stats.GetOrZero(CharacterStat.NanoFocusLevel));
                if (worn && cycle == 0)
                {
                    Assert.IsTrue(world.Use(crystal, slot));
                    Assert.IsFalse(player.Inventory.Inventory.Content.ContainsKey(slot));
                    Assert.IsTrue(player.UploadedNanoIds.Contains(nano.Id));
                }
                Assert.AreEqual(worn ? NanoCastRefusal.None : NanoCastRefusal.RequirementsNotMet,
                    NanoRuntime.PreviewStartCast(player, nano, player, DateTime.UtcNow));
            });
    }

    // Start from a hydrated hand slot so other gameplay paths consume the weapon
    // flags derived by Player. InventoryMoveService is exercised separately below.
    internal static Item Arm(Player player, int id, int expectedFlags)
    {
        var weapon = Items.Value.Create(id, id, 1, ItemSource.Command, instanceId: 17);
        Assert.IsTrue(player.Inventory.Equipment.Add((int)WeaponSlots.Righthand, weapon));
        player.RebaseWeapons();
        Assert.AreSame(weapon, player.Weapons[WeaponSlot.MainHand].Item);
        Assert.AreEqual(expectedFlags, player.Stats.Get(CharacterStat.EquippedWeapons));
        return weapon;
    }

    [TestMethod]
    [DataRow(211280, 1)]
    [DataRow(211281, 299)]
    public void ThunderStickNeedsBothExpansionBitsToArm(int id, int quality)
    {
        using var world = new World();
        Item weapon = Prepare(world.Player, id, quality, ActionType.ToWield, CharacterStat.Expansion, 3);
        foreach (int expansion in new[] { 0, 1, 2, 3, 7 })
        {
            world.Player.Stats.Set(CharacterStat.Expansion, expansion);
            TryWeapon(world, weapon, allowed: expansion is 3 or 7);
        }
    }

    [TestMethod]
    [DataRow(275418, 100)]
    [DataRow(275419, 199)]
    [DataRow(275420, 200)]
    [DataRow(275421, 299)]
    [DataRow(275422, 300)]
    public void TarasqueAcceptsFullProfessionMaskOrTheExplicitProfessionAlternative(int id, int quality)
    {
        using var world = new World();
        Item weapon = Prepare(world.Player, id, quality, ActionType.ToWield, CharacterStat.Profession, 9);
        // 1 and 8 each share one bit. 11 contains both and an extra bit.
        // 14 shares only bit 8, and passes the separate equality branch.
        foreach (int profession in new[] { 1, 8, 10, 9, 11, 14 })
        {
            world.Player.Stats.Set(CharacterStat.Profession, profession);
            TryWeapon(world, weapon, allowed: profession is 9 or 11 or 14);
        }
    }

    [TestMethod]
    [DataRow(252988, 1, 4, 1)]
    [DataRow(252989, 300, 400, 60)]
    public void GlovesGrantArmorAndDamageOnlyWhileAdmittedAndWorn(int id, int quality, int armor, int damage)
    {
        using var world = new World();
        Player player = world.Player;
        Item gloves = Prepare(player, id, quality, ActionType.ToWear, CharacterStat.Expansion, 3);
        var page = player.Inventory.Armor;
        int hands = page.Offset + (int)ArmorSlots.Hands - 1;
        foreach (int expansion in new[] { 1, 2, 3, 7 })
        {
            player.Stats.Set(CharacterStat.Expansion, expansion);
            TryEquip(world, gloves, page, hands, expansion is 3 or 7, worn =>
            {
                Assert.AreEqual(worn ? armor : 0, player.Stats.GetOrZero(CharacterStat.EnergyAC, StatDetail.Bonus));
                Assert.AreEqual(worn ? damage : 0, player.Stats.GetOrZero(CharacterStat.EnergyDamageModifier, StatDetail.Bonus));
            });
        }
    }

    [TestMethod]
    [DataRow(246057, 250, 1400)]
    [DataRow(246058, 254, 1480)]
    public void ToolboxZeroMaskPreservesTheStrictTutoringThreshold(int id, int quality, int threshold)
    {
        using var world = new World();
        Player player = world.Player;
        Item tool = Prepare(player, id, quality, ActionType.ToWield, CharacterStat.Expansion, 0);
        player.Stats.Set(CharacterStat.Expansion, 0);
        player.Stats.Set(CharacterStat.Tutoring, threshold);
        TryEquip(world, tool, player.Inventory.Equipment, (int)WeaponSlots.LeftHand, false, Bonuses);
        player.Stats.Set(CharacterStat.Tutoring, threshold + 1);
        TryEquip(world, tool, player.Inventory.Equipment, (int)WeaponSlots.LeftHand, true, Bonuses);
        player.Stats.Set(CharacterStat.Expansion, 1);
        TryEquip(world, tool, player.Inventory.Equipment, (int)WeaponSlots.LeftHand, true, Bonuses);

        void Bonuses(bool worn)
        {
            int Bonus(CharacterStat stat) => player.Stats.GetOrZero(stat, StatDetail.Bonus);
            Assert.AreEqual(worn ? 70 : 0, Bonus(CharacterStat.Chemistry));
            Assert.AreEqual(worn ? 70 : 0, Bonus(CharacterStat.Pharmaceuticals));
            Assert.AreEqual(worn ? -5 : 0, Bonus(CharacterStat.SkillLockModifier));
        }
    }

    static Item Prepare(Player player, int id, int quality, ActionType type, CharacterStat stat, int mask)
    {
        Item item = Items.Value.Create(id, id, quality, ItemSource.Command, instanceId: 17);
        Assert.AreEqual(id, item.Definition.Id);
        Assert.AreEqual(quality, item.Quality);
        var rows = item.Definition.Actions.Single(action => action.ActionType == (int)type).Requirements;
        var test = rows.Single(row => row.Operator == (int)Operator.BitAnd);
        Assert.AreEqual((int)stat, test.StatNumber);
        Assert.AreEqual(mask, test.Value);
        player.Stats.Set(CharacterStat.Level, 100);
        player.Stats.Set(CharacterStat.Health, 100);
        foreach (var skill in rows.Where(row => row.Operator == (int)Operator.GreaterThan))
            player.Stats.Set((CharacterStat)skill.StatNumber, skill.Value + 1);
        player.Rebase();
        Assert.IsTrue(player.Inventory.Inventory.Add(player.Inventory.Inventory.Offset, item));
        return item;
    }

    static void TryWeapon(World world, Item item, bool allowed)
    {
        Player player = world.Player;
        TryEquip(world, item, player.Inventory.Equipment, (int)WeaponSlots.Righthand, allowed, worn =>
        {
            Assert.AreEqual(worn, player.Weapons.Values.Any(weapon => ReferenceEquals(weapon.Item, item)));
            if (worn)
            {
                Assert.AreSame(item, player.Weapons[WeaponSlot.MainHand].Item);
                Assert.AreEqual(item.Definition.GetWeaponTypeFlags(), player.Stats.Get(CharacterStat.EquippedRHWeapon));
            }
        });
    }

    static void TryEquip(World world, Item item, Container page, int slot, bool allowed, Action<bool> checkEffects)
    {
        Player player = world.Player;
        var moves = new InventoryMoveService(new StubLogger(), world.Flush, world.Actions);
        var inventory = player.Inventory.Inventory;
        int source = inventory.Offset;
        int commits = world.Persistence.Calls;
        world.Session.Messages.Clear();
        Move(IdentityType.Inventory, source, slot, allowed);
        Assert.AreEqual(allowed, world.Session.Messages.OfType<CharacterActionMessage>()
            .Any(message => message.Action == CharacterActionType.Equip && message.Parameter2 == slot));
        if (allowed)
        {
            Assert.IsFalse(inventory.Content.ContainsKey(source));
            Assert.AreSame(item, page.Content[slot]);
            Assert.AreEqual(slot, world.Persistence.Rows[item.InstanceId].ContainerPlacement);
            checkEffects(true);
            Move(page.Identity.Type, slot, source, true);
            Assert.AreEqual(source, world.Persistence.Rows[item.InstanceId].ContainerPlacement);
        }
        Assert.AreEqual(commits + (allowed ? 2 : 0), world.Persistence.Calls);
        Assert.AreSame(item, inventory.Content[source]);
        Assert.IsFalse(page.Content.ContainsKey(slot));
        checkEffects(false);

        void Move(IdentityType from, int placement, int destination, bool expected)
        {
            moves.Handle(player, new ClientMoveItemToInventoryMessage
            {
                SourceContainer = new Identity { Type = from, Instance = placement },
                TargetPlacement = destination
            });
            Assert.AreEqual(expected, moves.HasPending(player.Identity.Instance), $"Item {item.LowId} to slot {destination}");
            Assert.AreEqual(expected, item.Locked);
            moves.Tick(player.Playfield!, deltaTime: 60);
            Assert.IsFalse(moves.HasPending(player.Identity.Instance));
            Assert.IsFalse(item.Locked);
        }
    }
}
