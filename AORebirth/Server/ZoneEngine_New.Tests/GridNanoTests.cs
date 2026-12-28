namespace ZoneEngine_New.Tests;

using System;
using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Nanos;

[TestClass]
public sealed class GridNanoTests
{
    [TestMethod]
    [DataRow(152, true)]
    [DataRow(6553, false)]
    public void DoctorCanCastMinorHealingOnlyOutsideTheGrid(int playfield, bool blocked)
    {
        const int minorHealing = 26465;
        using var world = new ShadowlandsVendorAmmoTests.MerchantWorld(playfield, 0);
        var player = world.Player;
        player.Stats.Set(CharacterStat.Level, 220);
        player.Stats.Set(CharacterStat.MaxNCU, 500);
        player.Stats.Set(CharacterStat.MaxNanoEnergy, 1000);
        player.Stats.Set(CharacterStat.CurrentNano, 1000);
        player.Stats.Set(CharacterStat.Profession, (int)Profession.Doctor);
        player.Stats.Set(CharacterStat.VisualProfession, (int)Profession.Doctor);
        player.Stats.Set(CharacterStat.BiologicalMetamorphosis, 500);
        player.Stats.Set(CharacterStat.MaterialMetamorphosis, 500);
        player.Stats.Set(CharacterStat.MaxHealth, 1000);
        player.Stats.Set(CharacterStat.Health, 500);
        player.Motor.Vehicle.LandNow(player.Position.yf);
        Assert.IsTrue(player.TryAddUploadedNano(minorHealing));
        var now = DateTime.UtcNow;
        var result = NanoRuntime.TryStartCast(player, minorHealing, player.Identity, now);
        if (blocked)
        {
            Assert.AreEqual(NanoCastRefusal.PlayfieldRestricted, result);
            Assert.IsNull(player.PendingCast);
            Assert.IsFalse(player.IsInNanoRecharge(now));
            Assert.AreEqual(1000, player.Stats.Get(CharacterStat.CurrentNano));
            Assert.AreEqual(500, player.Stats.Get(CharacterStat.Health));
        }
        else
        {
            Assert.AreEqual(NanoCastRefusal.None, result);
            if (player.PendingCast != null)
                NanoRuntime.Tick(player, player.PendingCast.CompletesAtUtc);
            Assert.IsTrue(player.Stats.Get(CharacterStat.Health) > 500);
        }
    }
}
