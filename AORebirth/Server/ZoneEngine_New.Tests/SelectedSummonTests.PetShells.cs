namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Enums;
using AORebirth.World.Contracts;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Pets;
using ZoneEngine_New.Core.Teams;

public sealed partial class SelectedSummonTests
{
    [TestMethod]
    [DataRow(223323, "WIBA", 276068, 0)]
    [DataRow(223323, "WIBA", 276068, 2)]
    [DataRow(275815, "RMM6", 276061, 0)]
    [DataRow(275815, "RMM6", 276061, 2)]
    public void PetShellOnlyReturnsBattlestationShellWhenEligible(int nano, string hash, int secondaryId, int fieldType)
    {
        using var world = new World();
        var (field, player, slot) = CastInventoryNano(world, nano, Profession.Engineer);
        player.Stats.Set(CharacterStat.PlayfieldType, fieldType);
        world.Use(field, player, slot, player.Identity);
        var pet = Npcs(field, hash).SingleOrDefault();
        Assert.IsNotNull(pet, $"Pet count {player.OwnedPets.Count}, dead {player.IsDead}, grants "
            + string.Join(", ", player.Inventory.Inventory.Content.Values.Select(x =>
                $"{x.HighId}/{x.Quality} locked={x.Locked} usable={x.CanBeginUse(player, player, slot)}")) + world.LastError);
        Assert.AreSame(player, pet.PetOwner);
        var inventory = player.Inventory.Inventory.Content.Values;
        Assert.AreEqual(fieldType == 2 ? 1 : 0, inventory.Count(i => i.Definition.Id == secondaryId && i.Quality == 220));
    }

    [TestMethod]
    [DataRow(223323, Profession.Engineer, 220, 217994, "WIBA", "Widowmaker Battle Drone")]
    [DataRow(235386, Profession.Bureaucrat, 205, 239828, "CRGA", "Corporate Guardian")]
    [DataRow(273300, Profession.Bureaucrat, 215, 273301, "CEGU", "CEO Guardian")]
    [DataRow(46391, Profession.Bureaucrat, 200, 96213, "PT38", "Bureaucrat Bodyguard")]
    [DataRow(223325, Profession.Engineer, 100, 217995, "PDM3", "Predator M-30")]
    [DataRow(45710, Profession.Engineer, 3, 150790, "PT10", "Engineer Automaton I")]
    [DataRow(45737, Profession.Engineer, 7, 150787, "PT11", "Engineer Automaton II")]
    [DataRow(45723, Profession.Engineer, 28, 150794, "PT12", "Engineer Android I")]
    [DataRow(45736, Profession.Engineer, 31, 150792, "PT13", "Engineer Android II")]
    [DataRow(45672, Profession.Engineer, 193, 150775, "PT19", "Engineer Slayerdroid I")]
    [DataRow(45673, Profession.Engineer, 198, 96218, "PT20", "Engineer Slayerdroid II")]
    public void PetShellCastAndUse(int nano, Profession profession, int level, int shellId, string hash, string name)
    {
        using var world = new World();
        var (field, player, location) = CastInventoryNano(world, nano, profession);
        var stats = player.Stats;
        Assert.IsTrue(player.Inventory.TryGetUseItem(location, out var shell), world.LastError);
        Assert.AreEqual(level, shell.Quality, $"{shell.Name} {shell.LowId}/{shell.HighId}");
        Assert.AreEqual(shellId, shell.HighId);
        Assert.AreEqual(0, player.OwnedPets.Count);
        stats.Set(CharacterStat.MaterialCreation, 0);
        world.Use(field, player, location, player.Identity);
        Assert.AreEqual(0, player.OwnedPets.Count);
        Assert.IsTrue(player.Inventory.TryGetUseItem(location, out _));
        stats.Set(CharacterStat.MaterialCreation, 2000);
        world.Use(field, player, location, player.Identity);
        var pet = Npcs(field, hash).SingleOrDefault();
        Assert.IsNotNull(pet, world.LastError);
        Assert.AreSame(player, pet.PetOwner);
        Assert.AreEqual(name, pet.Name);
        Assert.AreEqual(level, pet.Pet!.Level);
        Assert.AreEqual(1, player.OwnedPets.Count);
        Assert.IsFalse(player.Inventory.TryGetUseItem(location, out _));
    }

    [TestMethod]
    public void WidowmakerUsesItsAttackProfileAndOnlyObeysItsOwner()
    {
        using var world = new World();
        var (field, player, slot) = CastInventoryNano(world, 223323, Profession.Engineer);
        world.Use(field, player, slot, player.Identity);
        var pet = Npcs(field, "WIBA").Single();
        Assert.AreEqual(PetMode.Guard, pet.Pet!.Mode);
        Assert.AreEqual(1, pet.Pet.Type);
        Assert.IsNotNull(pet.Brain);
        Assert.IsTrue(pet.Equipment.Content.Values.Any(item => item.LowId is 234619 or 234622 or 234625 or 234628 or 234631));
        var second = world.Fixture.Player(field, 124);
        world.Fixture.Owner(field, () =>
        {
            var service = field.GetRequiredService<PetService>();
            service.Command(second, PetCommandCode.Follow, [pet.Identity]);
            Assert.AreEqual(PetMode.Guard, pet.Pet.Mode);
            Assert.IsTrue(world.Data.TryResolveMobTemplate("MSOR", 210, out var target));
            var enemy = field.GetRequiredService<SpawnService>().SpawnMob(target, player.Position, level: 210, spawnHash: "MSOR");
            player.SetTarget(enemy.Identity);
            service.Command(player, PetCommandCode.Attack, [pet.Identity]);
            Assert.AreEqual(PetMode.Attack, pet.Pet.Mode);
            Assert.AreEqual(enemy.Identity, pet.Pet.AttackTarget);
        });
    }

    [TestMethod]
    public void WidowmakerBattlestationShellBuildsOnceAndKeepsAttackSlot()
    {
        using var world = new World();
        var (field, player, location) = CastInventoryNano(world, 223323, Profession.Engineer);
        player.Stats.Set(CharacterStat.PlayfieldType, 2);
        world.Use(field, player, location, player.Identity);
        Assert.AreEqual(1, player.OwnedPets.Count, world.LastError);
        var pet = Npcs(field, "WIBA").Single();
        var inventory = player.Inventory.Inventory;
        var returned = inventory.Content.Single(p => p.Value.Definition.Id == 276068);
        Identity slot = new() { Type = IdentityType.Inventory, Instance = returned.Key };
        world.Use(field, player, slot, player.Identity);
        Assert.AreSame(returned.Value, inventory.Content[slot.Instance]);
        Assert.AreSame(pet, Npcs(field, "WIBA").Single());
        world.Fixture.Owner(field, () => field.GetRequiredService<PetService>().Dismiss(pet, "test"));
        player.Stats.Set(CharacterStat.PlayfieldType, 0);
        world.Use(field, player, slot, player.Identity);
        Assert.AreSame(returned.Value, inventory.Content[slot.Instance]);
        player.Stats.Set(CharacterStat.PlayfieldType, 2);
        world.Use(field, player, slot, player.Identity);
        Assert.IsFalse(inventory.Content.ContainsKey(slot.Instance), world.LastError);
        var build = player.Buffs.Single(b => b.Id == 276069);
        var restriction = player.Buffs.Single(b => b.Id == 276070);
        Assert.AreEqual(2000, build.DurationCentiseconds);
        Assert.AreEqual(1000, restriction.DurationCentiseconds);
        Assert.IsTrue(player.IsRooted);
        world.Fixture.Owner(field, () => NanoRuntime.Tick(player, restriction.ExpiresAtUtc.AddMilliseconds(1)));
        Assert.AreEqual(0, player.OwnedPets.Count);
        Assert.IsFalse(player.IsRooted);
        world.Fixture.Owner(field, () => NanoRuntime.Tick(player, build.ExpiresAtUtc.AddMilliseconds(1)));
        Assert.AreSame(player, Npcs(field, "WIBA").Single().PetOwner);
        Assert.AreEqual(1, inventory.Content.Values.Count(v => v.Definition.Id == 276068));
    }

    static (Playfield Field, Player Player, Identity Slot) CastInventoryNano(World world, int nano, Profession profession, Action<Player>? prepare = null)
    {
        var field = world.CreateField(RaidPlayfieldIds.Create(4337, 0));
        var player = world.Fixture.Player(field, 123);
        StayAtAltar(world, field, player, out _);
        player.MarkClientInPlay(DateTime.UnixEpoch);
        var stats = player.Stats;
        stats.Set(CharacterStat.Level, 220);
        stats.Set(CharacterStat.Profession, (int)profession);
        stats.Set(CharacterStat.MaxHealth, 10000);
        stats.Set(CharacterStat.Health, 10000);
        stats.Set(CharacterStat.MaxNanoEnergy, 10000);
        stats.Set(CharacterStat.CurrentNano, 10000);
        stats.Set(CharacterStat.Cash, 100000);
        stats.Set(CharacterStat.Expansion, 2);
        stats.Set(CharacterStat.Specialization, 15);
        stats.Set(CharacterStat.NanoFocusLevel, 64);
        stats.Set(CharacterStat.MaterialCreation, 2000);
        stats.Set(CharacterStat.SpaceTime, 2000);
        prepare?.Invoke(player);
        Assert.IsTrue(player.TryAddUploadedNano(nano));
        var inventory = player.Inventory.Inventory;
        int slot = inventory.FindFreeSlot();
        world.Fixture.Owner(field, () =>
        {
            var handler = new CharacterActionMessageHandler(field.GetRequiredService<InventoryActionService>(),
                field.GetRequiredService<TeamService>());
            handler.Handle(new CharacterActionMessage
            {
                Identity = player.Identity, Action = CharacterActionType.CastNano, Parameter2 = nano, Target = player.Identity
            }, player.Session!);
            Assert.IsNotNull(player.PendingCast);
            NanoRuntime.Tick(player, player.PendingCast.CompletesAtUtc);
            Assert.IsNull(player.PendingCast);
        });

        return (field, player, new Identity { Type = IdentityType.Inventory, Instance = slot });
    }
}
