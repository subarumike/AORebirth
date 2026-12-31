namespace ZoneEngine_New.Tests;

using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

using ZoneEngine_New.Core.Entities;

public sealed partial class DeathTriggeredEncounterTests
{
    // Exercise only measured levels. These are direct profile spawns, independent of wave selection.
    [TestMethod]
    [DataRow("AAFC", "Guard - Cha'Uri", 221, 251786, 77900, 1239, 125, 5088, "OLFI NLLB AYEP QWHG")]
    [DataRow("AAFE", "Guard - Jaax'Uri", 201, 251785, 48865, 852, 122, 4032, "RCYD VMCG TTTJ")]
    [DataRow("AAFE", "Guard - Jaax'Uri", 221, 251785, 77900, 1239, 125, 5088, "RCYD VMCG TTTJ")]
    [DataRow("AAFU", "Scout - Ilari'Uri", 221, 251788, 77900, 3716, 125, 5088, "GTOK QTNH SXDW")]
    [DataRow("ACFJ", "Scout - Jaax'Sinuh", 221, 251782, 38950, 4954, 125, 5088, "AZXG FNWV WXJL")]
    [DataRow("ACFM", "Commando - Rimah'Uri", 201, 251788, 48865, 852, 122, 4032, "DONP TRRO KMBX")]
    [DataRow("ACFU", "Scout - Rimah'Uri", 221, 251788, 77900, 3716, 125, 5088, "DONP TRRO KMBX")]
    [DataRow("ACFX", "Commando - Xoch'Heru", 221, 251774, 38950, 1652, 125, 5088, "GYIB FFVO HIID UTGY FUQQ")]
    [DataRow("ADFO", "Guard - Ilari'Uri", 221, 251788, 77900, 1239, 125, 5088, "AVZN CKFM KHNM")]
    [DataRow("AGFK", "Guard - Xoch'Nakthi", 221, 251776, 116850, 826, 125, 5088, "CZOK ZOUV NHDF")]
    [DataRow("AHFA", "Scout - Cha'Heru", 201, 251772, 73297, 2838, 122, 4032, "KXOV MSYS XWQC HSCQ IFRT")]
    [DataRow("AHFD", "Guard - Cha'Sinuh", 221, 251781, 38950, 2477, 125, 5088, "WGHG IQRH DWFI XMIK")]
    [DataRow("AIFX", "Specialist - Jaax'Nakthi", 201, 251776, 73297, 568, 122, 4032, "LEJQ XYRK VTOH")]
    [DataRow("ALFR", "Scout - Cha'Uri", 221, 251786, 77900, 3716, 125, 5088, "BNLJ BGYU PNRK VVCW")]
    [DataRow("AMFI", "Commando - Rimah'Heru", 221, 251775, 38950, 1652, 125, 5088, "OXPR UJXH RDDE JNWK YTQM")]
    [DataRow("ANFE", "Scout - Ankari'Heru", 201, 251773, 73297, 2838, 122, 4032, "OCXW")]
    [DataRow("ANFE", "Scout - Ankari'Heru", 221, 251773, 116850, 4129, 125, 5088, "OCXW")]
    [DataRow("ANFU", "Commando - Jaax'Sinuh", 201, 251782, 24433, 1703, 122, 4032, "AZXG FNWV WXJL")]
    [DataRow("AOFD", "Guard - Rimah'Heru", 221, 251775, 116850, 1652, 125, 5088, "OXPR UJXH RDDE JNWK YTQM")]
    [DataRow("APFX", "Specialist - Xoch'Heru", 221, 251774, 116850, 1652, 125, 5088, "GYIB FFVO HIID UTGY FUQQ")]
    [DataRow("ASFJ", "Scout - Jaax'Heru", 221, 251774, 116850, 4129, 125, 5088, "JGNG KVEQ ETMI EBYL HVGY")]
    [DataRow("ASFX", "Scout - Xoch'Heru", 202, 251774, 75475, 2902, 122, 4084, "GYIB FFVO HIID UTGY FUQQ")]
    [DataRow("ASFX", "Scout - Xoch'Heru", 221, 251774, 116850, 4129, 125, 5088, "VUGV ISLM CQGX ONEF TFZT")]
    [DataRow("ATFM", "Commando - Ilari'Uri", 221, 251788, 77900, 1239, 125, 5088, "AVZN CKFM KHNM")]
    [DataRow("FOHQ", "Commando - Ilari'Sinuh", 201, 251783, 24433, 1703, 122, 4032, "WPDM THHX KCUV")]
    [DataRow("FRFK", "Scout - Ankari'Sinuh", 221, 251784, 38950, 2477, 125, 5088, "ITNI")]
    [DataRow("LENE", "Scout - Ilari'Sinuh", 221, 251783, 38950, 2477, 125, 5088, "WPDM THHX KCUV")]
    public void AlienCityEscortPublishesMeasuredBodyWeaponsAndCorpse(string hash, string name, int level,
        int monster, int hp, int speed, int scale, int cash, string tags)
    {
        using var encounter = new Encounter(6010);
        Assert.IsTrue(Data.TryResolveMobTemplate(hash, level, out var template));
        var npc = encounter.Spawns.SpawnMob(template, new(995, 5, 1200), level: level,
            spawnSource: SpawnSource.DeathEvent, spawnHash: hash, attachDefaultBrain: false);
        encounter.PlaceObservers(npc);
        AssertAlienCityActor(npc, hash, name, level, monster, hp, speed, scale, tags);
        encounter.Kill(npc);
        AssertAlienCityCorpse(encounter.CorpsesOf(npc).Single(), cash, 18000);
    }

    static void AssertAlienCityActor(NpcCharacter npc, string hash, string name, int level,
        int monster, int hp, int speed, int scale, string tags)
    {
        Assert.AreEqual(hash, npc.MobTemplate!.Hash);
        var packet = ElderHallSpiritTests.RoundTrip(npc.BuildSpawnMessage());
        Assert.AreEqual(name, packet.Name);
        Assert.AreEqual((short)level, packet.Level);
        Assert.AreEqual((uint)monster, packet.MonsterData);
        Assert.AreEqual(hp, packet.Health);
        Assert.AreEqual(0, packet.HealthDamage);
        Assert.AreEqual((short)speed, packet.RunSpeedBase);
        Assert.AreEqual((short)scale, packet.MonsterScale);
        Assert.AreEqual((short)220, ((SimpleNpcInfo)packet.CharacterInfo).Family);
        Assert.AreEqual(1227u, packet.Appearance.Value);
        Assert.AreEqual((short)31, packet.VisualFlags);
        Assert.AreEqual(0x10081201, (int)packet.CharacterFlags);
        Assert.IsNull(packet.OwnerInstance);
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4 }, packet.Textures.Select(t => t.Place).ToArray());
        Assert.IsTrue(packet.Textures.All(t => t.Id == 0 && t.Unknown == 0));

        var weapons = npc.BuildSpecialAttackWeaponMessage().Specials;
        // The existing Scout also equips a second variant. Only its final three tags are corroborated.
        if (hash == "ACFJ")
            weapons = weapons.TakeLast(3).ToArray();
        Assert.AreEqual(tags, string.Join(" ", weapons.Select(w => w.Unknown4)));
        foreach (var weapon in weapons)
        {
            Assert.IsTrue(Data.TryGetMonsterWeapon(weapon.Unknown4, out var ids));
            Assert.AreEqual((ids[0], ids[1]), (weapon.Unknown1, weapon.Unknown2));
        }
    }

    static void AssertAlienCityCorpse(Corpse corpse, int cash, int lifetime)
    {
        Assert.AreEqual(lifetime, corpse.TimeExist);
        var body = (CorpseFullUpdateMessage)corpse.BuildSpawnMessage();
        Assert.AreEqual((uint)cash, body.Stats.Single(s => s.Value1 == CharacterStat.Cash).Value2);
    }
}
