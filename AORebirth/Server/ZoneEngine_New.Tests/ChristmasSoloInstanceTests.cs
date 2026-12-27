namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;

using AORebirth.Core.GameData;
using AORebirth.Enums;
using AORebirth.World.Contracts;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Teams;
using ZoneEngine_New.Core.WorldSimulation;

[TestClass]
public sealed class ChristmasSoloInstanceTests
{
    private const int Workshop = 6028;
    private const int Exterior = 565;

    [TestMethod]
    public void SoloInstancesRequireIndividualPermissionEvenWhenGroupedAndRetireOnVacancy()
    {
        var policy = RequirementMaskTests.Data.GetPlayfieldMetaData(Workshop)!.RaidInstance;
        Assert.IsTrue(policy.SoloOnly && policy.IsValid(Workshop));
        var registry = new RaidPlayfieldRegistry(() => DateTime.UnixEpoch);
        var team = new TeamSnapshot(1, 1, [1, 2], false);
        Assert.IsFalse(registry.TryEnter(Exterior, Exterior, Workshop, policy, 1, null, out _));
        Assert.IsFalse(registry.TryEnter(100, 100, Workshop, policy, 1, null, out _, canCreate: true));
        Assert.IsTrue(registry.TryEnter(Exterior, Exterior, Workshop, policy, 1, null, out int first, canCreate: true));
        Assert.IsFalse(registry.CanReenterSavedInstance(first, 1));
        registry.RecordArrival(first, 1);
        Assert.IsTrue(registry.CanReenterSavedInstance(first, 1, team));
        Assert.IsFalse(registry.TryEnter(Exterior, Exterior, Workshop, policy, 1, team, out _, canCreate: false));
        Assert.IsTrue(registry.TryEnter(Exterior, Exterior, Workshop, policy, 1, team, out int retry, canCreate: true));
        Assert.AreEqual(first, retry);
        Assert.IsTrue(registry.TryEnter(Exterior, Exterior, Workshop, policy, 2, team, out int second, canCreate: true));
        Assert.AreNotEqual(first, second);
        Assert.IsFalse(registry.CanTransfer(first, Exterior, Exterior, 2, team));
        registry.RecordArrival(first, 2);
        Assert.IsFalse(registry.CanReenterSavedInstance(first, 2, team));
        Assert.IsTrue(registry.CanTransfer(second, Exterior, Exterior, 2, null));
        registry.RecordArrival(second, 2);
        Assert.IsTrue(registry.ResetsWhenVacant(first));
        registry.ReleaseVacantTeam(first);
        Assert.IsFalse(registry.CanReenterSavedInstance(first, 1));
        Assert.IsFalse(registry.CanTransfer(first, Exterior, Exterior, 1, null));
        Assert.IsTrue(registry.CanReenterSavedInstance(second, 2));
        Assert.IsTrue(registry.TryEnter(Exterior, Exterior, Workshop, policy, 1, null, out int fresh, canCreate: true));
        Assert.AreNotEqual(first, fresh);
        registry.Remove(first);
        Assert.IsTrue(registry.TryEnter(Exterior, Exterior, Workshop, policy, 1, null, out int retained, canCreate: true));
        Assert.AreEqual(fresh, retained);
    }

    [TestMethod]
    public void NativeDoorsDefineLandingAndColdLoginFallbackWithNoSharedInterior()
    {
        var data = RequirementMaskTests.Data;
        using var fixture = new PlayfieldTransferTests.Fixture();
        fixture.EnableRaidRouting(data, () => DateTime.UnixEpoch);
        var destinations = new DestinationsCatalog();
        destinations.ConfigureRoot(data.RootPath);

        IEnumerable<ItemSpell> Pads(int field) => data.GetPlayfieldGeometry(field).Dynels!.Dynels
            .SelectMany(d => DynelEventSpells.WithOnUseFromDynel(new ItemTemplate(), d).SpellList
                .GetValueOrDefault(EventType.OnTargetInVicinity) ?? []);
        var enter = Pads(Exterior).Single(s => s.Is(FunctionType.TeleportProxy2)
            && s.TryReadInt(1, out int to) && to == Workshop);
        Assert.IsTrue(PortalDoorLandingResolver.TryParseProxyDestination(enter.Arguments, 0, false, out var route));
        Assert.IsTrue(PortalDoorLandingResolver.TryResolveMidpointLanding(destinations, Workshop,
            route.DestinationIndex, out var point, out _));
        Assert.AreEqual(198.65, point.x, 0.001);
        Assert.AreEqual(1.02, point.y, 0.001);
        Assert.AreEqual(23.734, point.z, 0.001);

        var exit = Pads(Workshop).Single(s => s.Is(FunctionType.Teleport));
        Assert.IsTrue(exit.TryReadInt(0, out int x));
        Assert.IsTrue(exit.TryReadInt(1, out int y));
        Assert.IsTrue(exit.TryReadInt(2, out int z));
        Assert.IsTrue(exit.TryReadInt(3, out int toField));
        Assert.AreEqual(Exterior, toField);
        foreach (int saved in new[] { Workshop, RaidPlayfieldIds.Create(Workshop, 0) })
        {
            Assert.IsTrue(fixture.Manager.TryResolveExpiredRaidLogin(saved, 1, out int outside, out var landing));
            Assert.AreEqual(toField, outside);
            Assert.AreEqual((float)x, landing.x);
            Assert.AreEqual((float)y, landing.y);
            Assert.AreEqual((float)z, landing.z);
        }

        var player = fixture.Player(fixture.World(Exterior), 1);
        Assert.IsFalse(fixture.Manager.WithPlayfield(Workshop, player, _ => Assert.Fail("Missing mission authority.")));
    }

    [TestMethod]
    public void SoloPolicyRejectsConflictingRaidOwnershipOrTeamEntryRules()
    {
        var policy = new RaidInstancePolicy
        {
            SoloOnly = true, EntryPlayfields = [Exterior], ReturnPlayfield = Exterior, ReturnPosition = [1, 2, 3]
        };
        Assert.IsTrue(policy.IsValid(Workshop));
        policy.TeamOnly = true;
        Assert.IsFalse(policy.IsValid(Workshop));
        policy.TeamOnly = false;
        policy.EntryQuests = ["AAAA"];
        Assert.IsFalse(policy.IsValid(Workshop));
        policy.EntryQuests = [];
        policy.ParentPlayfield = Exterior;
        Assert.IsFalse(policy.IsValid(Workshop));
        policy.ParentPlayfield = null;
        policy.Progression.Add("BOSS", new RaidProgressionRule(600, true));
        Assert.IsFalse(policy.IsValid(Workshop));
    }
}
