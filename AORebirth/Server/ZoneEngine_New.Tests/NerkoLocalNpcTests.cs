namespace ZoneEngine_New.Tests;

using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;

public sealed partial class DeathTriggeredEncounterTests
{
    // Exercise the unchanged placement level policy and rebase path on each edited leaf.
    // Values here describe the spawn before temporary health and speed effects.
    [TestMethod]
    [DataRow(655, "ARDJOP", 5, 203740, 115, 19)]
    [DataRow(655, "ARLDGO", 5, 26143, 115, 19)]
    [DataRow(655, "AROGPX", 5, 26074, 115, 19)]
    [DataRow(655, "ARSDUA", 5, 26143, 115, 19)]
    [DataRow(655, "RPOF", 25, 26088, 724, 86)]
    [DataRow(655, "WIKA", 200, 40818, 51008, 515)]
    [DataRow(655, "XMSANT", 5, 284637, 115, 19)]
    [DataRow(655, "XMSANT", 14, 284637, 360, 48)]
    [DataRow(655, "XMSICE", 1, 17655, 25, 6)]
    [DataRow(655, "XMSICE", 6, 17655, 138, 22)]
    [DataRow(655, "XMSICE", 10, 17655, 227, 34)]
    [DataRow(4328, "LDOT", 227, 214072, 87328, 2493)]
    [DataRow(4328, "LDOT", 229, 214072, 91473, 2563)]
    [DataRow(4328, "LDOT", 231, 214072, 95619, 2633)]
    [DataRow(4328, "RASI", 228, 159966, 238400, 2528)]
    [DataRow(4328, "RASI", 229, 159966, 243928, 2563)]
    [DataRow(4328, "RASI", 235, 159966, 277091, 2774)]
    [DataRow(4328, "RASI", 236, 159966, 282619, 2809)]
    [DataRow(4328, "RASI", 238, 159966, 293673, 2879)]
    [DataRow(4328, "RGGU", 224, 208753, 135182, 2387)]
    [DataRow(4328, "RGGU", 226, 208753, 142091, 2457)]
    [DataRow(4328, "RGGU", 229, 208753, 152455, 2563)]
    [DataRow(4328, "TMSE", 250, 216869, 450000, 1100)]
    [DataRow(4328, "TWHR", 222, 208635, 153928, 2317)]
    [DataRow(4328, "TWHR", 223, 208635, 158073, 2352)]
    [DataRow(4328, "TWHR", 227, 208635, 174655, 2493)]
    [DataRow(4328, "TWHR", 228, 208635, 178800, 2528)]
    [DataRow(4328, "TWHR", 233, 208635, 199528, 2703)]
    [DataRow(4328, "TWHR", 239, 208635, 224400, 2914)]
    [DataRow(4328, "TWHR", 240, 208635, 228546, 2949)]
    [DataRow(4328, "YTGO", 223, 209173, 115195, 1020)]
    [DataRow(4347, "DRJE", 215, 256393, 85504, 751)]
    [DataRow(4347, "ZNSA", 132, 95357, 16542, 423)]
    [DataRow(4347, "ZNSA", 133, 95357, 17013, 423)]
    [DataRow(4347, "ZNSA", 134, 95357, 17484, 424)]
    [DataRow(4347, "ZNSA", 137, 95357, 18896, 425)]
    [DataRow(4347, "ZNSH", 173, 233478, 38830, 445)]
    [DataRow(4364, "CHOT", 100, 26103, 6829, 346)]
    [DataRow(4364, "RNUG", 160, 257048, 14860, 438)]
    [DataRow(4364, "UCCM", 250, 247033, 400000, 1100)]
    [DataRow(4364, "UIBU", 250, 257055, 400000, 1100)]
    [DataRow(4364, "UIGU", 250, 163003, 800000, 1100)]
    [DataRow(4697, "FLFS", 220, 208863, 175546, 749)]
    [DataRow(4697, "JGLG", 244, 247042, 307110, 1030)]
    [DataRow(4697, "RVOX", 244, 208544, 307110, 1030)]
    [DataRow(4697, "VOEK", 220, 208863, 175546, 749)]
    [DataRow(4697, "VOEL", 220, 208746, 175546, 749)]
    [DataRow(4697, "WRDG", 235, 208646, 257773, 925)]
    [DataRow(4697, "XIUI", 228, 208644, 219400, 843)]
    [DataRow(6013, "AURL", 220, 26092, 101861, 749)]
    [DataRow(6013, "PAGU", 205, 26092, 42233, 1761)]
    [DataRow(6013, "SPOX", 250, 217022, 160000, 3300)]
    [DataRow(6013, "UCAA", 220, 278577, 203721, 1124)]
    [DataRow(6013, "UCGU", 210, 163003, 276588, 632)]
    [DataRow(6013, "UCGU", 220, 163003, 407441, 749)]
    [DataRow(6013, "UNHB", 220, 40818, 203721, 1124)]
    [DataRow(6013, "URCA", 220, 257305, 203721, 1124)]
    public void NerkoLocalNpcSpawnsWithMeasuredVitals(int field, string hash, int level, int monster, int hp, int speed)
    {
        using var encounter = new Encounter(field);
        Assert.IsTrue(Data.TryResolveMobTemplate(hash, level, out var template));
        var npc = encounter.Spawns.SpawnMob(template, encounter.World.First.Position,
            level: level, spawnHash: hash, attachDefaultBrain: false);
        npc.Rebase();
        var update = ElderHallSpiritTests.RoundTrip(npc.BuildSpawnMessage());
        Assert.AreEqual((uint)monster, update.MonsterData);
        Assert.AreEqual((short)level, update.Level);
        Assert.AreEqual(hp, npc.Stats.GetOrZero(CharacterStat.MaxHealth, StatDetail.Base));
        Assert.AreEqual(hp, npc.Stats.GetOrZero(CharacterStat.Health, StatDetail.Base));
        Assert.AreEqual(hp, update.Health);
        Assert.AreEqual(0, update.HealthDamage);
        Assert.AreEqual((short)speed, update.RunSpeedBase);
    }

    [TestMethod]
    public void NerkoGatewaySpiritUsesItsOwnPlacementAndWearPrograms()
    {
        using var encounter = new Encounter(6013);
        var point = Data.GetPlayfieldSpawns(6013).Spawns.Single(s => s.HashText == "SJOE");
        Assert.AreEqual(1, point.MinLevel);
        Assert.AreEqual(1, point.MaxLevel);
        var spirit = encounter.Spawn("SJOE");
        spirit.Rebase();
        var update = ElderHallSpiritTests.RoundTrip(spirit.BuildSpawnMessage());
        Assert.AreEqual("Spirit of Judgement", update.Name);
        Assert.AreEqual(217007u, update.MonsterData);
        Assert.AreEqual((short)36, ((SimpleNpcInfo)update.CharacterInfo).Family);
        Assert.AreEqual((short)1, update.Level);
        Assert.AreEqual(125, update.Health);
        Assert.AreEqual(0, update.HealthDamage);
        Assert.AreEqual((short)1, update.RunSpeedBase);
        Assert.AreEqual((short)117, update.MonsterScale);
        Assert.AreEqual((short)0, update.Expansions);
        Assert.AreEqual(1483u, update.Appearance.Value);
        Assert.AreEqual(0x10081201, (int)update.CharacterFlags);
        Assert.AreEqual(0x0A2A4A43, (int)update.Flags);
        Assert.IsNull(update.OwnerInstance);
        Assert.AreEqual(0, update.Meshes.Length);
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4 }, update.Textures.Select(t => t.Place).ToArray());
        Assert.IsTrue(update.Textures.All(t => t.Id == 0 && t.Unknown == 0));
        CollectionAssert.AreEquivalent(new[] { 234377, 234412 },
            update.ActiveNanos.Select(n => n.NanoIdentity.Instance).ToArray());
        Assert.HasCount(0, spirit.MobTemplate!.ItemTable);
    }
}
