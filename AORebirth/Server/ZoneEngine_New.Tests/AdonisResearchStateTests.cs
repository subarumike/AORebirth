namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using System.IO;
using System.Text.Json;
using AORebirth.Interfaces.Persistence.Characters;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Teams;
using Vector3 = AORebirth.Core.Vector.Vector3;

public sealed partial class AdonisCombatProgressionTests
{
    [TestMethod]
    [TestCategory("AdonisResearchState")]
    [DataRow("clan", 1, 50000, 2, 100, 0, true)]
    [DataRow("omni", 2, 50000, 2, 100, 0, true)]
    [DataRow("neutral", 0, 50000, 2, 100, 0, true)]
    [DataRow("xp-disabled", 1, 50000, 2, 100, 16, true)]
    [DataRow("half-faction", 1, 25000, 2, 50, 0, true)]
    [DataRow("zero-faction", 1, 0, 2, 100, 0, false)]
    [DataRow("low-faction-rounding", 1, 1, 2, 100, 0, false)]
    [DataRow("wrong-faction-counter", 1, 0, 2, 100, 0, false)]
    [DataRow("no-shadowlands", 1, 50000, 0, 100, 0, false)]
    [DataRow("wrong-expansion-bit", 1, 50000, 16, 100, 0, false)]
    [DataRow("zero-allocation", 1, 50000, 2, 0, 0, false)]
    [DataRow("no-goal", 1, 50000, 2, 100, 0, false)]
    [DataRow("completed-goal", 1, 50000, 2, 100, 0, false)]
    [DataRow("missing-predecessor", 1, 50000, 2, 100, 0, false)]
    [DataRow("wrong-profession", 1, 50000, 2, 100, 0, false)]
    [DataRow("empty-research-catalog", 1, 50000, 2, 100, 0, false)]
    [DataRow("global-only", 1, 50000, 2, 0, 0, false)]
    [DataRow("xp-modifier-minus100", 1, 50000, 2, 100, 0, false)]
    public void RepresentativeLevel220StatesExplainResearchEligibility(string state, int side, int faction,
        int expansion, int share, int flags, bool earnsResearch)
    {
        using var world = new CombatWorld(Canonical.Value, configured: true);
        Player player = world.Player(220, flags, share, faction, side: side, expansion: expansion,
            goal: state == "empty-research-catalog" ? 0 : 2020, emptyCatalog: state == "empty-research-catalog");
        switch (state)
        {
            case "wrong-faction-counter":
                player.Stats.Set(CharacterStat.OTUnredeemed, 50000);
                player.Stats.Set(CharacterStat.GOS, 50000);
                break;
            case "no-goal": player.TrySelectPersonalResearch(0); break;
            case "completed-goal": player.TrainedPerks.Restore([2020]); break;
            case "missing-predecessor": player.Stats.Set(CharacterStat.PersonalResearchGoal, 2021); break;
            case "wrong-profession": player.Stats.Set(CharacterStat.Profession, 1); break;
            case "global-only": player.Stats.Set(CharacterStat.GlobalResearchLevel, 100); break;
            case "xp-modifier-minus100": player.Stats.Set(CharacterStat.XPModifier, -100); break;
        }
        int sk = player.Stats.GetOrZero(CharacterStat.SK);
        Assert.IsTrue(world.Heckler("MSOR").ApplyDamage(player, int.MaxValue / 2, HitType.Normal));
        bool allocated = player.Research.TryGetRemaining(2020, out int remaining);
        Assert.AreEqual(earnsResearch, allocated, state);
        if (allocated) Assert.AreEqual(45000, remaining, state);
        else Assert.AreEqual(0, player.Research.Snapshot().Length, state);
        Assert.AreEqual(220, player.Stats.GetOrOne(CharacterStat.Level));
        Assert.AreEqual(sk, player.Stats.GetOrZero(CharacterStat.SK));
    }

    [TestMethod]
    [TestCategory("AdonisResearchState")]
    [DataRow(2, false, 0, 0, 50000, 50000, 0, 5000)]
    [DataRow(2, true, 16, 0, 50000, 50000, 0, 5000)]
    [DataRow(6, true, 16, 0, 50000, 50000, 0, 5000)]
    [DataRow(2, true, 0, 0, 0, 50000, 0, 0)]
    [DataRow(2, true, 0, 0, 50000, 0, 0, 5000)]
    [DataRow(2, true, 0, 100, 50000, 50000, 0, 5000)]
    [DataRow(2, true, 0, 101, 50000, 50000, 0, 0)]
    [DataRow(2, true, 0, 0, 50000, 50000, -100, 0)]
    public void NormalTeamResearchUsesEachRecipientsState(int members, bool teammateKills, int flags,
        int distance, int reportedFaction, int killerFaction, int xpModifier, int expectedResearch)
    {
        using var world = new CombatWorld(Canonical.Value, configured: true);
        Player reported = world.Player(220, flags, 100, reportedFaction);
        reported.Stats.Set(CharacterStat.XPModifier, xpModifier);
        Player leader = world.Player(219, 0, 100, killerFaction, instance: 124);
        Join(world.Teams!, leader, reported);
        for (int i = 2; i < members; i++)
            Join(world.Teams!, leader, world.Player(i == 2 ? 199 : 220, 0, 100, 50000, instance: 124 + i));
        Assert.AreEqual(members, world.Teams!.GetTeam(reported)!.MemberIds.Count);
        Assert.IsFalse(world.Teams.GetTeam(reported)!.IsRaid);
        reported.Position = new Vector3(distance, 0, 0);
        Assert.IsTrue(world.Heckler("MSOR").ApplyDamage(teammateKills ? leader : reported,
            int.MaxValue / 2, HitType.Normal));
        bool allocated = reported.Research.TryGetRemaining(2020, out int remaining);
        Assert.AreEqual(expectedResearch > 0, allocated);
        if (allocated) Assert.AreEqual(50000 - expectedResearch, remaining);
        Assert.AreEqual(220, reported.Stats.GetOrOne(CharacterStat.Level));
    }

    [TestMethod]
    [TestCategory("AdonisResearchState")]
    public void StoredPartialResearchCompletesAndAdvancesItsSelectionInANormalTeam()
    {
        using var world = new CombatWorld(Canonical.Value, configured: true);
        Player reported = world.Player(220, 16, 100, 50000);
        reported.Research.Set(2020, 2000);
        Player leader = world.Player(220, 0, 100, 50000, instance: 124);
        Join(world.Teams!, leader, reported);
        Assert.IsTrue(world.Heckler("MSOR").ApplyDamage(leader, int.MaxValue / 2, HitType.Normal));
        Assert.IsFalse(reported.Research.TryGetRemaining(2020, out _));
        Assert.IsTrue(reported.TrainedPerks.Contains(2020));
        Assert.AreEqual(2021, reported.Stats.GetOrZero(CharacterStat.PersonalResearchGoal));
    }

    [TestMethod]
    [TestCategory("AdonisResearchState")]
    public void ExcludedNpcFamilyCannotFeedResearchEvenAtMaximumFaction()
    {
        using var world = new CombatWorld(Canonical.Value, configured: true);
        Player player = world.Player(220, 0, 100, 50000);
        var npc = world.Heckler("MSOR");
        npc.Stats.Set(CharacterStat.NPCFamily, 219);
        Assert.IsTrue(npc.ApplyDamage(player, int.MaxValue / 2, HitType.Normal));
        Assert.AreEqual(0, player.Research.Snapshot().Length);
    }

    [TestMethod]
    [TestCategory("AdonisResearchState")]
    [DataRow(4873, true)] [DataRow(551, false)]
    public void ActualPlayfieldClassificationControlsShadowlandsResearch(int playfield, bool earnsResearch)
    {
        using var world = new CombatWorld(Canonical.Value, configured: true, playfield: playfield);
        Player player = world.Player(220, 0, 100, 50000);
        Assert.IsTrue(world.Heckler("MSOR").ApplyDamage(player, int.MaxValue / 2, HitType.Normal));
        Assert.AreEqual(earnsResearch, player.Research.TryGetRemaining(2020, out _));
    }

    [TestMethod]
    [TestCategory("AdonisResearchProfile")]
    public void EveryCanonicalProfessionCanResearchItsHighestUnfinishedTierInANormalTeam()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(Canonical.Value.RootPath, "Research.json")));
        var lines = document.RootElement.GetProperty("PersonalResearch").EnumerateArray().ToArray();
        int checkedProfessions = 0;
        for (int profession = 1; profession < 31; profession++)
        {
            var matching = lines.Where(line => (line.GetProperty("ProfessionMask").GetInt32() & (1 << profession)) != 0).ToArray();
            if (matching.Length == 0) continue;
            var tiers = matching[0].GetProperty("Tiers").EnumerateArray().OrderBy(t => t.GetProperty("Tier").GetInt32()).ToArray();
            int goal = tiers[^1].GetProperty("Id").GetInt32();
            int total = tiers[^1].GetProperty("Xp").GetInt32();
            using var world = new CombatWorld(Canonical.Value, configured: true);
            Player reported = world.Player(220, 16, 100, 50000, profession: profession, goal: 0);
            reported.TrainedPerks.Restore(tiers.Take(tiers.Length - 1).Select(t => t.GetProperty("Id").GetInt32()));
            Assert.IsTrue(reported.TrySelectPersonalResearch(goal));
            Player leader = world.Player(219, 0, 100, 50000, instance: 124);
            Join(world.Teams!, leader, reported);
            Assert.IsTrue(world.Heckler("MSOR").ApplyDamage(leader, int.MaxValue / 2, HitType.Normal));
            Assert.IsTrue(reported.Research.TryGetRemaining(goal, out int remaining), "profession=" + profession);
            Assert.IsTrue(remaining > 0 && remaining < total);
            Assert.AreEqual(220, reported.Stats.GetOrOne(CharacterStat.Level));
            checkedProfessions++;
        }
        Assert.AreEqual(14, checkedProfessions);
    }

    [TestMethod]
    [TestCategory("AdonisResearchProfile")]
    [DataRow(0)] [DataRow(16)]
    public void TeammateKillsCreateRecoverableRecipientResearchPayloads(int flags)
    {
        using var world = new CombatWorld(Canonical.Value, configured: true);
        Player reported = world.Player(220, flags, 100, 50000);
        Player leader = world.Player(219, 0, 100, 50000, instance: 124);
        Join(world.Teams!, leader, reported);
        var plan = world.CaptureActualKillPlan(reported, "MSOR", attacker: leader);
        Assert.AreEqual(0, reported.Research.Snapshot().Length);
        var payload = JsonSerializer.Deserialize<WorldKillXpMutation>(JsonSerializer.Serialize(plan.Mutation))!;
        Assert.AreEqual(45000, payload.Research!.Single(r => r.ResearchId == 2020).RemainingXp);
        reported.PublishWorldKillXp(reported.RestoreWorldKillXpPlan(payload, Canonical.Value), recovering: true);
        Assert.IsTrue(reported.Research.TryGetRemaining(2020, out int remaining));
        Assert.AreEqual(45000, remaining);
        Assert.AreEqual(220, reported.Stats.GetOrOne(CharacterStat.Level));
    }

    [TestMethod]
    [DataRow(false, 0)] [DataRow(true, 0)] [DataRow(false, 16)] [DataRow(true, 16)]
    public void ActualHecklerDeathSpendsOneCappedShareAcrossTiers(bool team, int flags)
    {
        using var world = new CombatWorld(Canonical.Value, configured: true);
        var recipient = world.Player(220, flags, 100, 50000);
        recipient.Research.Set(2020, 2000);
        recipient.Stats.Set(CharacterStat.DeathSkPool, 123);
        var attacker = team ? world.Player(219, 0, 100, 50000, instance: 124) : recipient;
        if (team) Join(world.Teams!, attacker, recipient);
        var plan = world.CaptureActualKillPlan(recipient, "MSOR", attacker: attacker);
        CollectionAssert.AreEqual(new[] { 2000, 3000 }, plan.ResearchUpdates.Select(u => u.Applied).ToArray());
        var payload = JsonSerializer.Deserialize<WorldKillXpMutation>(JsonSerializer.Serialize(plan.Mutation))!;
        recipient.PublishWorldKillXp(recipient.RestoreWorldKillXpPlan(payload, Canonical.Value), recovering: true);
        Assert.IsTrue(recipient.TrainedPerks.Contains(2020));
        Assert.AreEqual(2021, recipient.Stats.GetOrZero(CharacterStat.PersonalResearchGoal));
        Assert.IsTrue(recipient.Research.TryGetRemaining(2021, out int remaining));
        Assert.AreEqual(447000, remaining);
        Assert.AreEqual(123, recipient.Stats.GetOrZero(CharacterStat.DeathSkPool));
    }

    static void Join(TeamService teams, Player inviter, Player invitee)
    {
        Assert.IsTrue(teams.TryHandle(inviter, new CharacterActionMessage
        { Identity = inviter.Identity, Action = CharacterActionType.TeamRequestInvite, Target = invitee.Identity }));
        Assert.IsTrue(teams.TryHandle(invitee, new CharacterActionMessage
        { Identity = invitee.Identity, Action = CharacterActionType.TeamRequestReply, Target = inviter.Identity, Parameter2 = 1 }));
        Assert.IsTrue(teams.AreTeammates(inviter, invitee));
    }
}
