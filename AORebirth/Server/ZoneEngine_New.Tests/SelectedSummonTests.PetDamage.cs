namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.World.Contracts;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Pets;
using ZoneEngine_New.Core.Playfield;

public sealed partial class SelectedSummonTests
{
    [TestMethod]
    [DataRow("WIBA", 220)]
    [DataRow("RMM6", 220)]
    [DataRow("CRGA", 205)]
    [DataRow("AYGA", 220)]
    [DataRow("AAMT", 220)]
    [DataRow("ZHTH", 212)]
    public void SummonedCombatPetScalesItsOwnWeaponsAgainstHighArmor(string hash, int level)
    {
        using var world = new World();
        var field = world.CreateField(RaidPlayfieldIds.Create(4337, 0));
        var player = world.Fixture.Player(field, 123);
        StayAtAltar(world, field, player, out _);
        player.MarkClientInPlay(DateTime.UnixEpoch);
        world.Fixture.Owner(field, () =>
        {
            var pet = field.GetRequiredService<PetService>().Summon(player, hash, level, 0);
            Assert.IsNotNull(pet, hash);
            Assert.IsTrue(world.Data.TryResolveMobTemplate("MSOR", 210, out var template));
            var target = field.GetRequiredService<SpawnService>().SpawnMob(template, player.Position,
                level: 210, spawnHash: "MSOR");
            target.Stats.Set(CharacterStat.MeleeAC, 1000000);
            int skill = pet.Stats.GetOrZero(CharacterStat.MartialArts);
            Assert.IsTrue(skill > 1000);
            Assert.IsTrue(pet.Weapons.Count > 0);
            foreach (var weapon in pet.Weapons.Values)
            {
                var item = weapon.DamageItem;
                Assert.IsNotNull(item);
                int minimum = item.GetStat(CharacterStat.MinDamage);
                Assert.IsTrue(minimum > 0);
                var hit = DamageCalculator.CalculateFromWeapon(pet, target, item,
                    alwaysHits: true, canCrit: false, damageTypeSource: weapon.DamageTypeItem);
                Assert.AreEqual((int)(minimum * (1 + skill / 400.0)), hit.Damage, hash);
            }
        });
    }

    [TestMethod]
    public void PetDamageScalingLeavesOtherActorsAndLowRatingsAlone()
    {
        using var world = new World();
        var (field, player, slot) = CastInventoryNano(world, 223323, Profession.Engineer);
        world.Use(field, player, slot, player.Identity);
        var pet = Npcs(field, "WIBA").Single();
        var item = pet.Weapons.Values.First().DamageItem!;
        int Hit(Character source, int rating) => DamageCalculator.CalculateFromWeapon(source, player, item,
            minDamageOverride: 100, maxDamageOverride: 100, alwaysHits: true, canCrit: false,
            attackSkillOverride: rating).Damage;

        Assert.AreEqual(300, Hit(pet, 800));
        Assert.AreEqual(350, Hit(pet, 1000));
        Assert.AreEqual(600, Hit(pet, 2000));
        Assert.AreEqual(425, Hit(player, 2000));
        pet.Stats.AddBonus(CharacterStat.AMSModifier, 400);
        pet.Stats.AddBonus(CharacterStat.MeleeDamageModifier, 50);
        Assert.AreEqual(750, Hit(pet, 2000));
        var types = PetTypeCatalog.For(world.Data.RootPath);
        Assert.IsFalse(types.IsCombatPet("URTX"));
        Assert.IsFalse(types.IsCombatPet("MCTE"));
        Assert.IsFalse(types.IsCombatPet("unknown"));
    }
}
