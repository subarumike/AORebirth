namespace ZoneEngine_New.Tests;

using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;

public sealed partial class AdonisCombatProgressionTests
{
    [TestMethod]
    [TestCategory("AdonisFactionPersistenceControl")]
    [DataRow(CharacterStat.GOS)]
    [DataRow(CharacterStat.OTUnredeemed)]
    [DataRow(CharacterStat.ClanRedeemed)]
    public void ExistingFactionSurvivesCheckpointRehydrationAndFullCharacterPublication(CharacterStat counter)
        => CharacterCheckpointTests.VerifyExistingFactionRoundtrip(Canonical.Value, counter);

    [TestMethod]
    [TestCategory("AdonisFactionDiagnosis")]
    [DataRow("MSOR", 210, CharacterStat.GOS)]
    [DataRow("REGI", 170, CharacterStat.OTUnredeemed)]
    public void EligibleNpcKillsReproduceTheMissingFactionAward(string hash, int level, CharacterStat counter)
    {
        using var world = new CombatWorld(Canonical.Value, configured: true);
        var player = world.Player(170, 0, 0, 0, side: 2, profession: 4, expansion: 2047, goal: 0);
        var session = (RecordingZoneSession)player.Session!;
        int xp = player.Stats.GetOrZero(CharacterStat.XP);
        session.Sent.Clear();
        var victim = world.Heckler(hash, level);
        Assert.AreEqual(hash == "REGI" ? "Redeemed Gilthar" : "Heckler of Harmony", victim.Name);
        Assert.IsTrue(victim.ApplyDamage(player, int.MaxValue / 2, HitType.Normal));
        Assert.IsTrue(victim.IsDead);
        Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.XP) > xp, "The actual kill reward path must execute.");
        // Diagnostic assertion of the existing defect, not acceptance of retail faction acquisition.
        Assert.AreEqual(0, player.Stats.GetOrZero(counter));
        Assert.IsFalse(session.Sent.OfType<StatMessage>().Any(m => m.Stats.Any(s => s.Value1 == counter)));
        Assert.AreEqual(CharacterStat.OTUnredeemed, Canonical.Value.Progression.ShadowKnowledge!.FactionStats[2]);
    }
}
