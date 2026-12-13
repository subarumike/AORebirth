namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Immutable;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using AORebirth.Interfaces.Persistence.Characters;
using ZoneEngine_New.Core.Teams;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using AORebirth.Enums;

[TestClass]
[TestCategory("FactionAcquisition")]
public sealed class FactionAcquisitionTests
{
    internal static FactionCatalog Policy(params FactionKillPolicy[] kills)
        => FactionCatalog.Parse(JsonSerializer.SerializeToUtf8Bytes(new FactionCatalog
        {
            Version = 1, Expansion = 1, NativeSetValues = [0], Kills = [.. kills],
            Counters = Enumerable.Range(560, 13).ToImmutableDictionary(i => (CharacterStat)i,
                _ => new FactionCounter(0, -50000, 50000))
        }));

    [TestMethod]
    public void EveryNativeCounterSupportsSignedChangesAndTheAuthoredReset()
    {
        FactionCatalog policy = Policy();
        foreach (CharacterStat counter in policy.Counters.Keys)
        {
            Assert.AreEqual(5, policy.Apply(new(counter, 1, 15000, 15, 10, 5), 0));
            Assert.AreEqual(-5, policy.Apply(new(counter, -1, 0, 5, 0, 5), 0));
            Assert.IsTrue(policy.CanSet(counter, 0));
            Assert.IsFalse(policy.CanSet(counter, 5));
        }
        Assert.IsFalse(policy.CanSet(CharacterStat.SK, 0));
    }

    [TestMethod]
    public void CapturedGuardianSequenceMatchesTheApprovedAdonisCeiling()
    {
        int[] measured = [25782,25885,25978,26062,26137,26205,26266,26321,26370];
        FactionCatalog policy = Policy();
        for (int i = 1; i < measured.Length; i++)
            Assert.AreEqual(measured[i], policy.Apply(new(CharacterStat.GOS, 1, 26820, 15, 10, 5), measured[i-1]));
    }

    [TestMethod]
    [DataRow(40, 46)] [DataRow(46, 52)] [DataRow(133, 152)] [DataRow(-81, -69)]
    public void CapturedSidedGrowthIsSignedAndStandingDependent(int current, int expected)
        => Assert.AreEqual(expected, Policy().Apply(new(CharacterStat.OTUnredeemed, 1, 15000, 15, 10, 5), current));

    [TestMethod]
    [DataRow(-124, -130)] [DataRow(145, 138)] [DataRow(0, -5)] [DataRow(-49999, -50000)]
    public void CapturedLossesKeepTheirSignAndStopAtTheAuthoredBoundary(int current, int expected)
        => Assert.AreEqual(expected, Policy().Apply(new(CharacterStat.ClanRedeemed, -1, 0, 5, 0, 5), current));

    [TestMethod]
    public void AnIneligibleGainDoesNotCorrectHistoricalStanding()
    {
        var gain = new FactionChange(CharacterStat.GOS, 1, 26820, 15, 10, 5);
        Assert.AreEqual(26820, Policy().Apply(gain, 26820));
        Assert.AreEqual(60000, Policy().Apply(gain, 60000));
    }

    [TestMethod]
    public void ReloadRejectsInvalidPolicyAndKeepsThePublishedSnapshot()
    {
        string path = Path.Combine(Path.GetTempPath(), "aorebirth-faction-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        try
        {
            File.WriteAllBytes(Path.Combine(path, FactionCatalog.FileName), JsonSerializer.SerializeToUtf8Bytes(Policy()));
            var slot = FactionCatalog.Register(new GameDataContentProvider(path));
            var snapshot = slot.Current;
            File.WriteAllText(Path.Combine(path, FactionCatalog.FileName), "{\"Version\":99}");
            Assert.ThrowsExactly<InvalidDataException>(() => slot.Reload());
            Assert.AreSame(snapshot, slot.Current);
            Assert.AreEqual("NpcTemplates", snapshot.Dependencies.Single().ModuleId);
        }
        finally { Directory.Delete(path, true); }
    }

    [TestMethod]
    public void SelectedPrivatePolicyResolvesItsCompleteNpcClosure()
    {
        string? path=Environment.GetEnvironmentVariable("AO_REBIRTH_FACTION_POLICY");
        string? root=Environment.GetEnvironmentVariable("AO_REBIRTH_ADONIS_ACCEPTANCE_GAMEDATA");
        if (path is null || root is null)
            Assert.Inconclusive("Explicit reviewed private faction inputs are required.");
        var policy=FactionCatalog.Parse(File.ReadAllBytes(path!));
        policy.ValidateNpcReferences(new GameDataStore(new StubLogger(),null,root!));
        Assert.AreEqual(13,policy.Counters.Count);
        Assert.IsTrue(policy.Kills.Length>0);
    }

    public class DataProxy : DispatchProxy
    {
        IGameData inner = null!;
        FactionCatalog factions = null!;
        internal static IGameData Wrap(IGameData source, FactionCatalog policy)
        {
            var result = Create<IGameData, DataProxy>();
            ((DataProxy)result).inner = source;
            ((DataProxy)result).factions = policy;
            return result;
        }
        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => method!.Name == "get_Factions" ? factions : method.Invoke(inner, args);
    }
}

public sealed partial class AdonisCombatProgressionTests
{
    static IGameData FactionData()
    {
        string? path = Environment.GetEnvironmentVariable("AO_REBIRTH_FACTION_POLICY");
        if (string.IsNullOrEmpty(path))
            Assert.Inconclusive("Select the separately authored faction policy; canonical Adonis data stays frozen.");
        byte[] bytes = File.ReadAllBytes(path!);
        Console.WriteLine("FACTION_POLICY_SHA256=" + Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
        FactionCatalog policy = FactionCatalog.Parse(bytes);
        policy.ValidateNpcReferences(Canonical.Value);
        return FactionAcquisitionTests.DataProxy.Wrap(Canonical.Value, policy);
    }

    [TestMethod]
    [TestCategory("FactionCombat")]
    [DataRow(0)] [DataRow(1)] [DataRow(2)]
    public void ActualHecklerDeathEarnsOnlyGuardianFromZeroEvenWhenXpIsDisabled(int side)
    {
        using var world = new CombatWorld(FactionData(), configured: true);
        var player = world.Player(220, 16, 100, 0, side: side);
        Assert.IsTrue(world.Heckler("MSOR").ApplyDamage(player, int.MaxValue / 2, HitType.Normal));
        Assert.AreEqual(5, player.Stats.GetOrZero(CharacterStat.GOS));
        Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.OTUnredeemed));
        Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.ClanRedeemed));
        Assert.AreEqual(220, player.Stats.GetOrOne(CharacterStat.Level));
        Assert.IsTrue(((RecordingZoneSession)player.Session!).Sent.OfType<StatMessage>()
            .Any(message => message.Stats.Any(s => s.Value1 == CharacterStat.GOS && s.Value2 == 5)));
    }

    [TestMethod]
    [TestCategory("FactionCombat")]
    public void ActualGiltharDeathEarnsOmniStandingAndLosesOpposingStanding()
    {
        using var world = new CombatWorld(FactionData(), configured: true);
        var player = world.Player(220, 0, 100, 0, side: 2);
        Assert.IsTrue(world.Heckler("REGI", 170).ApplyDamage(player, int.MaxValue / 2, HitType.Normal));
        Assert.AreEqual(5, player.Stats.GetOrZero(CharacterStat.OTUnredeemed));
        Assert.AreEqual(-5, player.Stats.GetOrZero(CharacterStat.ClanRedeemed));
        Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.GOS));
        Assert.IsTrue(((RecordingZoneSession)player.Session!).Sent.OfType<StatMessage>()
            .Any(message => message.Stats.Any(s => s.Value1 == CharacterStat.ClanRedeemed && unchecked((int)s.Value2) == -5)));
    }

    [TestMethod]
    [TestCategory("FactionCombat")]
    [DataRow(0,"MSOR",210,CharacterStat.GOS)]
    [DataRow(1,"EDDJ",192,CharacterStat.ClanRedeemed)]
    [DataRow(2,"REGI",170,CharacterStat.OTUnredeemed)]
    public void ZeroStandingEarnedByActualKillsEnablesLevel220Research(int side, string hash, int level, CharacterStat counter)
    {
        using var world = new CombatWorld(FactionData(), configured: true);
        var player = world.Player(220, 0, 100, 0, side: side);
        var data = FactionData();
        var initial = data.Factions.Counters.Keys.Concat(new[] { CharacterStat.Level, CharacterStat.XP, CharacterStat.SK,
            CharacterStat.IP, CharacterStat.RP, CharacterStat.Side, CharacterStat.Expansion, CharacterStat.Profession,
            CharacterStat.PersonalResearchGoal, CharacterStat.PersonalResearchLevel }).Distinct()
            .Select(stat => new CharacterStatData { StatId=(int)stat, StatValue=player.Stats.GetOrZero(stat,StatDetail.Base) }).ToArray();
        var mutations = new List<WorldKillXpMutation>();
        int beforeSk = player.Stats.GetOrZero(CharacterStat.SK);
        int kills = 0;
        while (player.Stats.GetOrZero(counter) < 1000 && kills++ < 48)
        {
            var earned = world.CaptureActualKillPlan(player,hash,level:level);
            mutations.Add(earned.Mutation);
            player.PublishWorldKillXp(earned);
        }
        Assert.IsTrue(player.Stats.GetOrZero(counter) >= 1000, "A bounded number of legitimate kills must earn the standing.");
        int remainingBefore = player.Research.TryGetRemaining(2020, out int prior) ? prior : 50000;
        var final = world.CaptureActualKillPlan(player,"MSOR");
        mutations.Add(final.Mutation);
        player.PublishWorldKillXp(final);
        Assert.IsTrue(player.Research.TryGetRemaining(2020, out int remaining));
        Assert.IsTrue(remaining < remainingBefore);
        Assert.AreEqual(beforeSk, player.Stats.GetOrZero(CharacterStat.SK));
        Assert.AreEqual(220, player.Stats.GetOrOne(CharacterStat.Level));
        Console.WriteLine($"FACTION_JOURNEY side={side} native={hash} kills={kills} earned={player.Stats.GetOrZero(counter)} researchBefore={remainingBefore} researchAfter={remaining} sk={beforeSk}");
        if (Environment.GetEnvironmentVariable("AO_REBIRTH_TEST_ARTIFACTS") is { } artifacts)
            File.WriteAllText(Path.Combine(artifacts,$"faction-journey-{side}.json"),JsonSerializer.Serialize(new
            {
                Version=1, Side=side, Counter=(int)counter, Npc=hash, Level=level,
                PolicySha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Environment.GetEnvironmentVariable("AO_REBIRTH_FACTION_POLICY")!))).ToLowerInvariant(),
                Initial=initial, Mutations=mutations, ResearchId=2020, ResearchRemaining=remaining,
                FinalFaction=player.Stats.GetOrZero(counter), ExpectedSk=beforeSk,
                Provenance="Actual NPC damage/death -> frozen existing progression mutations; no injected numerical grants"
            }));
    }

    [TestMethod]
    [TestCategory("FactionCombat")]
    [DataRow(199)] [DataRow(219)]
    public void NormalTeamGetsOnePersonalRollWithXpDisabled(int peerLevel)
    {
        using var world = new CombatWorld(FactionData(), configured: true);
        var leader = world.Player(220, 0, 100, 0, side: 2);
        var peer = world.Player(peerLevel, 16, 0, 0, instance:124, side:2, goal:0);
        Join(world.Teams!,leader,peer);
        Assert.IsTrue(world.Heckler("REGI",170).ApplyDamage(leader, int.MaxValue / 2, HitType.Normal));
        foreach (var player in new[] {leader,peer})
        {
            Assert.AreEqual(5,player.Stats.GetOrZero(CharacterStat.OTUnredeemed));
            Assert.AreEqual(-5,player.Stats.GetOrZero(CharacterStat.ClanRedeemed));
        }
    }

    [TestMethod]
    [TestCategory("FactionCombat")]
    public void FrozenActualKillsCarrySignedFactionThroughOrderedRecovery()
    {
        IGameData data = FactionData();
        using var world = new CombatWorld(data, configured: true);
        var player = world.Player(220,0,100,0,side:2);
        WorldKillXpPlan first = world.CaptureActualKillPlan(player,"REGI",level:170);
        WorldKillXpPlan second = world.CaptureActualKillPlan(player,"REGI",level:170,previous:first);
        Assert.AreEqual(0,player.Stats.GetOrZero(CharacterStat.OTUnredeemed));
        Assert.AreEqual(5,first.Stats[CharacterStat.OTUnredeemed]);
        Assert.AreEqual(10,second.Stats[CharacterStat.OTUnredeemed]);
        Assert.AreEqual(-10,second.Stats[CharacterStat.ClanRedeemed]);
        var payload = JsonSerializer.Deserialize<WorldKillXpMutation>(JsonSerializer.Serialize(second.Mutation))!;
        player.PublishWorldKillXp(player.RestoreWorldKillXpPlan(payload,data),recovering:true);
        Assert.AreEqual(10,player.Stats.GetOrZero(CharacterStat.OTUnredeemed));
        Assert.AreEqual(-10,player.Stats.GetOrZero(CharacterStat.ClanRedeemed));
        player.PublishWorldKillXp(player.RestoreWorldKillXpPlan(payload,data),recovering:true);
        Assert.AreEqual(10,player.Stats.GetOrZero(CharacterStat.OTUnredeemed));
        Assert.AreEqual(-10,player.Stats.GetOrZero(CharacterStat.ClanRedeemed));
    }

    [TestMethod]
    [TestCategory("FactionCombat")]
    public void NativeRdbResetWaitsForTheExistingPendingProgressionAndNeverCallsSql()
    {
        IGameData data = FactionData();
        using var world = new CombatWorld(data,configured:true);
        var player = world.Player(220,0,100,0,side:2);
        var plan = world.CaptureActualKillPlan(player,"REGI",level:170);
        player.SaveState.BeginProgression(plan.Mutation.Stats);
        Assert.IsTrue(ItemUseFunctions.TryExecute(296484,player,player,new ItemSpell
        {
            FunctionType=(int)FunctionType.Faction, Arguments=new List<object>{(int)CharacterStat.OTUnredeemed,0}
        },new StubInventoryRepository(),new StubItemBuilder()));
        player.PublishWorldKillXp(plan);
        Assert.AreEqual(5,player.Stats.GetOrZero(CharacterStat.OTUnredeemed));
        player.SaveState.EndProgression(false,action=>action());
        Assert.AreEqual(0,player.Stats.GetOrZero(CharacterStat.OTUnredeemed));
        Assert.AreEqual(-5,player.Stats.GetOrZero(CharacterStat.ClanRedeemed));
    }
}
