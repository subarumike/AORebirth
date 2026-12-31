namespace ZoneEngine_New.Tests;

using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Nanos;

public sealed partial class DeathTriggeredEncounterTests
{
    [TestMethod]
    [DataRow("BFBU", 8, "Breiflabb Blumbo", 17706, 93334, 1100, 137, 1739, "breiflabb", 302736, "MJMT PWMO IUWR BRW7 BRW6")]
    [DataRow("CUSC", 10, "Cultist Silencer", 40812, 233334, 1100, 137, 1611, "cloak", 302812, "PBOK VYXJ DSGI")]
    [DataRow("CTSN", 6, "Cultist Shaman", 40818, 373334, 1100, 137, 1579, "cloak", 302812, "PBOK VYXJ DSGI GMHZ")]
    [DataRow("CUEL", 3, "Cultist Elder", 40808, 373334, 1100, 137, 1899, "cloak", 302812, "PBOK VYXJ DSGI")]
    [DataRow("ANVF", 7, "Hiisi Berserker", 159966, 466667, 1100, 205, 1419, "cloak", 302812, "PBOK VYXJ DSGI")]
    [DataRow("AWWR", 4, "Archaic Wardrone", 218928, 140000, 220, 137, 1227, "cloak", 302812, "PBOK VYXJ DSGI GMHZ")]
    [DataRow("SAHO", 4, "Shambling Horror", 295766, 560000, 1100, 137, 1227, "Material #1", 295563, "XQCS JIVB CCEU UIQJ")]
    [DataRow("THCY", 1, "The Cybernetic Daemon", 214973, 2333334, 1100, 137, 1227, "Material #21", 302713, "QFHP XDGU HFRV")]
    [DataRow("AZDA", 1, "Azdaja the Joyous", 213208, 2800000, 2200, 103, 1227, "hydra map", 213128, "UQHO OQLR KJQJ ZMSJ")]
    [DataRow("AFOO", 1, "Altar of Purification", 302651, 933334, 550, 137, 1227, "plumbo", 152551, "")]
    [DataRow("AOOR", 1, "Altar of Torture", 302651, 933334, 550, 137, 1227, "plumbo", 152551, "")]
    public void PyramidOfHomePlacementPublishesTheNamedBody(string hash, int count, string name,
        int body, int health, int speed, int scale, int appearance, string material, int texture, string tags)
    {
        var placements = Data.GetPlayfieldSpawns(8020).Spawns.Where(p => p.HashText == hash).ToArray();
        Assert.AreEqual(count, placements.Length);
        using var encounter = new Encounter(8020);
        foreach (var point in placements)
        {
            Assert.AreEqual(300, point.MinLevel);
            Assert.AreEqual(300, point.MaxLevel);
            var npc = encounter.Spawns.SpawnBranches(point.NpcTemplateHash ?? point.HashText,
                new(point.Position[0], point.Position[1], point.Position[2]), level: point.MinLevel).Single();
            Assert.AreEqual(hash, npc.MobTemplate!.Hash);
            var packet = ElderHallSpiritTests.RoundTrip(npc.BuildSpawnMessage());
            Assert.AreEqual(name, packet.Name);
            Assert.AreEqual((uint)body, packet.MonsterData);
            Assert.AreEqual((short)300, packet.Level);
            Assert.AreEqual(health, packet.Health);
            Assert.AreEqual(0, packet.HealthDamage);
            Assert.AreEqual((short)speed, packet.RunSpeedBase);
            Assert.AreEqual((short)scale, packet.MonsterScale);
            Assert.AreEqual((uint)appearance, packet.Appearance.Value);
            Assert.AreEqual((short)85, ((SimpleNpcInfo)packet.CharacterInfo).Family);
            Assert.AreEqual((short)31, packet.VisualFlags);
            Assert.AreEqual(0x10081201, (int)packet.CharacterFlags);
            Assert.AreEqual((short)0, packet.Expansions);
            Assert.IsNull(packet.OwnerInstance);
            var skin = packet.TextureOverrides.Single();
            Assert.AreEqual((material, texture), (skin.Material, skin.Texture));
            Assert.IsTrue(skin.Unknown1 == 0 && skin.Unknown2 == (material == "cloak" ? 0 : 1));
            var textures = hash is "CTSN" or "CUSC" or "CUEL"
                ? new[] { 0, 161708, 161713, 161703, 161723 } : new int[5];
            CollectionAssert.AreEqual(textures, packet.Textures.Select(t => (int)t.Id).ToArray());
            AssertPyramidTags(npc, tags);
        }
    }

    [TestMethod]
    public void PyramidOfHomeSuccessorAndUnresolvedControllersStayOutOfTheStaticRoster()
    {
        var points = Data.GetPlayfieldSpawns(8020).Spawns.ToArray();
        Assert.AreEqual(51, points.Length);
        Assert.IsFalse(points.Any(p => (p.NpcTemplateHash ?? p.HashText) == "BUWR"));
        CollectionAssert.AreEquivalent(new[] { "TAGN", "PT1C", "PT2C", "PR3C", "PRET" },
            points.Where(p => !Data.LoadedNpcTemplates.HasTemplate(p.NpcTemplateHash ?? p.HashText))
                .Select(p => p.HashText).ToArray());
        using var encounter = new Encounter(8020);
        var successor = encounter.Spawns.SpawnBranches("BUWR", new(100, 6, 100), level: 300).Single();
        var packet = ElderHallSpiritTests.RoundTrip(successor.BuildSpawnMessage());
        Assert.AreEqual("Breiflabb Blumbo", packet.Name);
        Assert.AreEqual(302820u, packet.MonsterData);
        Assert.AreEqual((short)300, packet.Level);
        Assert.AreEqual(2800000, packet.Health);
        Assert.AreEqual((short)2200, packet.RunSpeedBase);
        Assert.AreEqual((short)205, packet.MonsterScale);
        Assert.AreEqual(1227u, packet.Appearance.Value);
        CollectionAssert.AreEqual(new[] { ("medusa2", 32515), ("medusa1", 32509) },
            packet.TextureOverrides.Select(t => (t.Material, t.Texture)).ToArray());
        AssertPyramidTags(successor, "EOAD");
    }

    [TestMethod]
    [DataRow("AFOO", 302693, 300)]
    [DataRow("AOOR", 302694, 300)]
    [DataRow("THCY", 302623, 100)]
    [DataRow("AZDA", 302701, 100)]
    [DataRow("AWWR", 294123, 500)]
    [DataRow("SAHO", 294123, 500)]
    [DataRow("CUSC", 294123, 500)]
    [DataRow("CTSN", 294123, 500)]
    [DataRow("CUEL", 294123, 500)]
    [DataRow("ANVF", 294123, 500)]
    public void PyramidOfHomeNativeLoopRenewsOnlyOnTheLivingHolder(string hash, int id, int duration)
    {
        using var encounter = new Encounter(8020);
        var actor = encounter.Spawn(hash);
        var original = actor.Buffs.Single(b => b.Id == id);
        Assert.AreEqual(duration, original.DurationCentiseconds);
        encounter.World.OnTick(() => NanoRuntime.Tick(actor, original.ExpiresAtUtc));
        var next = actor.Buffs.Single(b => b.Id == id);
        Assert.AreNotSame(original, next);
        Assert.AreEqual(actor.Identity, next.Source);
        encounter.Kill(actor, completeCorpse: false);
        encounter.World.OnTick(() => NanoRuntime.Tick(actor, next.ExpiresAtUtc));
        Assert.IsFalse(actor.TryGetBuff(id, out _));
    }

    [TestMethod]
    [DataRow("BFBU", 6963, 18000)]
    [DataRow("CUSC", 11605, 18000)]
    [DataRow("CTSN", 11605, 18000)]
    [DataRow("CUEL", 11605, 18000)]
    [DataRow("THCY", 11605, 180000)]
    public void PyramidOfHomeFreshCorpseCarriesTheObservedCashAndLifetime(string hash, int cash, int lifetime)
    {
        using var encounter = new Encounter(8020);
        var actor = encounter.Spawn(hash);
        encounter.Kill(actor);
        var corpse = encounter.CorpsesOf(actor).Single();
        Assert.AreEqual(lifetime, corpse.TimeExist);
        var body = (CorpseFullUpdateMessage)corpse.BuildSpawnMessage();
        Assert.AreEqual((uint)cash, body.Stats.Single(s => s.Value1 == CharacterStat.Cash).Value2);
    }

    static void AssertPyramidTags(NpcCharacter actor, string expected)
        => Assert.AreEqual(expected, string.Join(" ",
            actor.BuildSpecialAttackWeaponMessage().Specials.Select(item => item.Unknown4)));
}
