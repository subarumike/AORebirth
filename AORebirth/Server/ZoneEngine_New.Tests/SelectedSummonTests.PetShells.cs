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
        var (field, player, slot) = CastPetShell(world, nano, Profession.Engineer);
        player.Stats.Set(CharacterStat.PlayfieldType, fieldType);
        world.Use(field, player, slot, player.Identity);
        Assert.AreSame(player, Npcs(field, hash).Single().PetOwner);
        var inventory = player.Inventory.Inventory.Content.Values;
        Assert.AreEqual(fieldType == 2 ? 1 : 0, inventory.Count(i => i.Definition.Id == secondaryId && i.Quality == 220));
    }

    [TestMethod]
    public void PredatorM30CreatesTheLevel150Shell()
    {
        using var world = new World();
        var (_, player, location) = CastPetShell(world, 301855, Profession.Engineer);
        Assert.IsTrue(player.Inventory.TryGetUseItem(location, out var shell));
        Assert.AreEqual(301857, shell.Definition.Id);
        Assert.AreEqual(150, shell.Quality);
        var summon = shell.SpellList[AORebirth.Enums.EventType.OnUse].Single(s => s.Is(FunctionType.SummonPet));
        Assert.IsTrue(summon.TryReadString(0, out string hash));
        Assert.AreEqual("PRM0", hash);
    }

    [TestMethod]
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
        var (field, player, location) = CastPetShell(world, nano, profession);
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

    static (Playfield Field, Player Player, Identity Slot) CastPetShell(World world, int nano, Profession profession)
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
