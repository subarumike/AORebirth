namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Net;

using AORebirth.Core.GameData;
using AORebirth.World.Contracts;
using AORebirth.World.Contracts.V1;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using WorldEngine;
using WorldEngine.State;

using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Teams;

[TestClass]
public sealed class RaidPlayfieldRegistryTests
{
    [TestMethod]
    public void EntriesBelongToTheirRaidAndOnlyCreditedProgressLocksThePresentCharacters()
    {
        DateTime now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var registry = new RaidPlayfieldRegistry(() => now);
        RaidInstancePolicy policy = Policy();
        TeamSnapshot first = new(10, 1, [1, 2, 3], true);
        TeamSnapshot second = new(20, 4, [4, 5], true);

        Assert.IsFalse(registry.TryEnter(51, 51, 52, policy, 1, first, out _), "Wrong exterior route.");
        Assert.IsFalse(registry.TryEnter(50, 50, 52, policy, 1, first with { IsRaid = false }, out _));
        Assert.IsTrue(registry.TryEnter(50, 50, 52, policy, 1, first, out int initial));
        Assert.IsTrue(registry.TryEnter(50, 50, 52, policy, 2, first with { LeaderId = 2 }, out int leaderTransfer));
        Assert.AreEqual(initial, leaderTransfer);
        Assert.IsTrue(registry.TryEnter(50, 50, 52, policy, 4, second, out int independent));
        Assert.AreNotEqual(initial, independent);
        Assert.IsFalse(registry.CanReenterSavedInstance(initial, 1, first), "A requested transfer is not arrival.");
        registry.RecordArrival(initial, 1);
        registry.RecordArrival(initial, 2);
        registry.RecordArrival(independent, 4);
        Assert.IsFalse(registry.CanTransfer(initial, 50, 50, 4, second));
        Assert.IsTrue(registry.CanReenterSavedInstance(initial, 1, first));
        Assert.IsFalse(registry.CanReenterSavedInstance(initial, 1, first with { MemberIds = [2, 3] }));
        Assert.IsFalse(registry.CanReenterSavedInstance(initial, 3, first), "Being on the roster is not a prior admission.");

        Assert.IsFalse(registry.RecordEncounterDeath(initial, "OTHER", () => throw new AssertFailedException(), () => []));
        Assert.IsFalse(registry.RecordEncounterDeath(initial, "BOSS", () => false, () => [1, 2]));
        Assert.IsTrue(registry.TryEnter(50, 50, 52, policy, 1, second with { MemberIds = [1, 4, 5] }, out _),
            "Initial ownership and rejected deaths must not set a character lock.");

        Assert.IsTrue(registry.RecordEncounterDeath(initial, "BOSS", () => true, () => [1, 2]));
        Assert.IsFalse(registry.TryEnter(50, 50, 52, policy, 1, second with { MemberIds = [1, 4, 5] }, out _),
            "A different raid cannot admit a character locked to the first instance.");
        Assert.IsFalse(registry.CanReenterSavedInstance(independent, 1), "An active lock overrides an earlier visit.");
        Assert.IsTrue(registry.TryEnter(50, 50, 52, policy, 1, first, out int reentry));
        Assert.AreEqual(initial, reentry);
        Assert.IsTrue(registry.CanReenterSavedInstance(initial, 1));
        Assert.IsTrue(registry.TryEnter(50, 50, 52, policy, 3, first, out int lateMember));
        Assert.AreEqual(initial, lateMember);
        Assert.IsTrue(registry.TryEnter(50, 50, 52, policy, 3, second with { MemberIds = [3, 4, 5] }, out _),
            "Absent roster members do not inherit a character lock from the earlier death.");
        Assert.IsTrue(registry.TryEnter(50, 50, 52, policy, 4, second, out int unchanged));
        Assert.AreEqual(independent, unchanged);
    }

    [TestMethod]
    public void TransitWorldSharesItsExactParentAndExpiresAfterTheLatestProgression()
    {
        DateTime now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var registry = new RaidPlayfieldRegistry(() => now);
        RaidInstancePolicy policy = Policy();
        RaidInstancePolicy transit = new() { ParentPlayfield = 52, EntryPlayfields = [52], ReturnPlayfield = 50, ReturnPosition = [1, 2, 3] };
        Assert.IsTrue(transit.IsValid(53));
        TeamSnapshot first = new(10, 1, [1, 2], true);
        TeamSnapshot second = new(20, 3, [3, 4], true);
        Assert.IsTrue(registry.TryEnter(50, 50, 52, policy, 1, first, out int initial));
        Assert.IsTrue(registry.TryEnter(50, 50, 52, policy, 3, second, out int independent));
        registry.RecordArrival(initial, 1);
        registry.RecordArrival(independent, 3);
        Assert.IsFalse(registry.TryEnter(independent, 52, 53, transit, 1, first, out _));
        Assert.IsTrue(registry.TryEnter(initial, 52, 53, transit, 1, first, out int transitId));
        Assert.IsTrue(registry.TryEnter(independent, 52, 53, transit, 3, second, out int independentTransit));
        registry.RecordArrival(transitId, 1);
        registry.RecordArrival(independentTransit, 3);
        Assert.AreNotEqual(transitId, independentTransit);

        RaidInstancePolicy separate = Policy();
        separate.EntryPlayfields = [53];
        TeamSnapshot switchedRaid = second with { MemberIds = [1, 3, 4] };
        Assert.IsTrue(registry.TryEnter(transitId, 53, 54, separate, 1, first, out int firstEnd));
        Assert.IsTrue(registry.TryEnter(independentTransit, 53, 54, separate, 3, second, out int secondEnd));
        Assert.AreNotEqual(firstEnd, secondEnd);
        Assert.IsFalse(registry.TryEnter(transitId, 53, 54, separate, 1, switchedRaid, out _),
            "A former member cannot reach another raid's separate lock scope through the old raid's transit.");
        Assert.IsFalse(registry.CanTransfer(secondEnd, transitId, 53, 1, switchedRaid));

        Assert.IsTrue(registry.RecordEncounterDeath(initial, "BOSS", () => true, () => [1]));

        now = now.AddHours(3);
        Assert.IsTrue(registry.RecordEncounterDeath(initial, "BOSS", () => true, () => [1]));
        now = now.AddHours(2);
        registry.PruneUnloaded(new HashSet<int>(), TimeSpan.FromMinutes(10));
        Assert.IsFalse(registry.CanReenterSavedInstance(independent, 3));
        Assert.IsFalse(registry.CanReenterSavedInstance(independentTransit, 3));
        Assert.IsTrue(registry.CanReenterSavedInstance(transitId, 1));
        Assert.IsTrue(registry.RequiresLoadedWorld(initial));
        Assert.IsTrue(registry.RequiresLoadedWorld(transitId));
        Assert.IsTrue(registry.RequiresLoadedWorld(50));
        Assert.IsFalse(registry.CanTransfer(transitId, independent, 52, 1, first));

        now = now.AddHours(2);
        registry.PruneUnloaded(new HashSet<int>(), TimeSpan.FromMinutes(10));
        registry.PruneUnloaded(new HashSet<int>(), TimeSpan.FromMinutes(10));
        Assert.IsFalse(registry.CanReenterSavedInstance(initial, 1));
        Assert.IsFalse(registry.CanReenterSavedInstance(transitId, 1));
        Assert.IsFalse(registry.RequiresLoadedWorld(50));
        Assert.IsTrue(registry.TryEnter(50, 50, 52, policy, 1, first, out int fresh));
        Assert.AreNotEqual(initial, fresh);
    }

    [TestMethod]
    public void WorldPinsAnAuthenticatedZoneAndNeverUsesAnotherHostForThatRaid()
    {
        long now = 0;
        var options = new WorldOptions
        {
            LeaseTtl = TimeSpan.FromMinutes(2), LeaseGrace = TimeSpan.FromSeconds(5),
            HandoffLifetime = TimeSpan.FromSeconds(20), Heartbeat = TimeSpan.FromSeconds(1),
            ListenAddress = IPAddress.Loopback, Port = 1, StatusPort = 0, Token = string.Empty
        };
        var world = new WorldState(options, NullLogger<WorldState>.Instance, () => now);
        now = (long)options.RecoveryWindow.TotalMilliseconds;

        ServiceInstance AddZone(string name)
        {
            var service = new ServiceInstance(name, ServiceRole.RoleZone, Guid.NewGuid().ToString("N"), now);
            world.Register(service, new Register
            {
                Game = new Endpoint { Address = "127.0.0.1", Port = 7500 },
                PreferredSlot = -1
            });
            return service;
        }

        ServiceInstance occupied = AddZone("occupied");
        ServiceInstance other = AddZone("other");
        for (int id = 50; id < 90; id++)
        {
            Assert.IsTrue(world.Resolve(new ResolveRequest
            {
                PlayfieldId = id, Affinity = occupied.Name, RequireAffinity = true
            }, occupied).Accepted);
        }

        int raidId = RaidPlayfieldIds.Create(52, 0);
        var pin = new ResolveRequest
        {
            PlayfieldId = raidId, Affinity = occupied.Name, RequireAffinity = true
        };
        Assert.AreEqual("invalid_affinity", world.Resolve(pin, other).Reason);
        Assert.AreEqual(occupied.Name, world.Resolve(pin, occupied).Instance);
        pin.Affinity = other.Name;
        Assert.IsFalse(world.Resolve(pin, other).Accepted);
        Assert.AreEqual(occupied.Name, world.Resolve(new ResolveRequest { PlayfieldId = raidId }).Instance,
            "Normal reconnect routing follows the raid's existing assignment.");
    }

    private static RaidInstancePolicy Policy()
        => new()
        {
            EntryPlayfields = [50], ReturnPlayfield = 50, ReturnPosition = [1, 2, 3],
            Progression = new() { ["BOSS"] = new RaidProgressionRule(4 * 60 * 60, true) }
        };
}
