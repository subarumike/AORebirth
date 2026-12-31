namespace ZoneEngine_New.Tests;

using System;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Nanos;

public sealed partial class DeathTriggeredEncounterTests
{
    // Nine death sites, including three different deaths near the same camp. The target counts
    // exercise the two native area selectors with controlled distances, not prescribed party sizes.
    [TestMethod]
    [DataRow(218.272156, 7.82000065, 86.78955, 1)]
    [DataRow(59.09371, 6.01997852, 61.20594, 1)]
    [DataRow(62.86175, 6.01997852, 60.92011, 1)]
    [DataRow(59.1205864, 6.01997852, 61.4944763, 0)]
    [DataRow(67.38641, 6.01997852, 70.77508, 3)]
    [DataRow(295.8057, 6.02000046, 74.37058, 1)]
    [DataRow(298.01, 11.02, 200.960678, 0)]
    [DataRow(297.728577, 9.020001, 227.831055, 1)]
    [DataRow(317.0741, 6.020002, 91.57753, 0)]
    public void PyramidOfHomeBlumboUsesTheCorpseSiteOnceThenCastsInOrder(double x, double y, double z, int targets)
    {
        using var encounter = new Encounter(8020);
        var world = encounter.World;
        var parent = encounter.Spawn("BFBU");
        parent.Position = new(x, y, z);
        parent.Rotation = new(0, 0.6, 0, 0.8);
        encounter.PlaceObservers(parent);
        AssertElderProfile(parent, "Breiflabb Blumbo", 300, 17706, 93_334);
        var held = parent.Buffs.Single(b => b.Id == 302845);
        Assert.AreEqual(parent.Identity, held.Source);
        Assert.AreEqual(300, held.DurationCentiseconds);
        world.OnTick(() => NanoRuntime.Tick(parent, DateTime.UtcNow.AddSeconds(4)));
        var active = parent.BuildSpawnMessage().ActiveNanos.Single(n => n.NanoIdentity.Instance == 302845);
        Assert.AreEqual(300, active.Time1);
        Assert.AreEqual(300, active.Time2);
        Assert.HasCount(0, encounter.Children("BUWR"));

        encounter.Kill(parent, completeCorpse: false);
        Assert.HasCount(0, encounter.Children("BUWR"));
        Assert.HasCount(0, encounter.CorpsesOf(parent));
        world.OnTick(() => parent.Tick(Character.CorpseSwapDelayMilliseconds / 1000d));
        parent.OnDeath(world.First);
        var corpse = encounter.CorpsesOf(parent).Single();
        var child = encounter.Children("BUWR").Single();
        Assert.IsFalse(parent.TryGetBuff(302845, out _));
        Assert.AreNotEqual(parent.Identity, child.Identity);
        AssertPosition(corpse, x, y, z);
        AssertPosition(child, x, y, z);
        Assert.AreEqual((corpse.Rotation.x, corpse.Rotation.y, corpse.Rotation.z, corpse.Rotation.w),
            (child.Rotation.x, child.Rotation.y, child.Rotation.z, child.Rotation.w));
        AssertElderProfile(child, "Breiflabb Blumbo", 300, 302820, 2_800_000);
        Assert.IsFalse(child.TryGetBuff(302845, out _));
        var stream = world.FirstSession.Sent;
        var death = stream.OfType<CharacterActionMessage>().Single(m => m.Identity == parent.Identity
            && m.Action == CharacterActionType.Death);
        var removal = stream.OfType<BuffMessage>().Single(m => m.Identity == parent.Identity
            && m.Action == 0 && m.NanoProgram.Instance == 302845);
        var birth = stream.OfType<SimpleCharFullUpdateMessage>().Single(m => m.Identity == child.Identity);
        var body = stream.OfType<CorpseFullUpdateMessage>().Single(m => m.Identity == corpse.Identity);
        Assert.IsTrue(stream.IndexOf(death) < stream.IndexOf(removal) && stream.IndexOf(removal) < stream.IndexOf(birth)
            && stream.IndexOf(birth) < stream.IndexOf(body));
        Assert.AreEqual(302820u, birth.MonsterData);
        Assert.AreEqual(2_800_000, birth.Health);
        Assert.IsFalse(stream.OfType<CastNanoSpellMessage>().Any(m => m.NanoId == 302842));

        var players = new[] { world.First, world.Second, world.AddPlayer(3) };
        for (int i = 0; i < players.Length; i++)
        {
            var player = players[i];
            player.Stats.Set(CharacterStat.NPCFamily, 0);
            player.Stats.Set(CharacterStat.MaxHealth, 100_000);
            player.Stats.Set(CharacterStat.Health, 100_000);
            player.Position = new(x + (i < targets ? 1 : 11), y, z);
            world.Locality.ActivatePlayerVisibility(player);
        }
        world.OnTick(() => child.Tick(0.1));
        var cast = stream.OfType<CastNanoSpellMessage>().Single(m => m.NanoId == 302842);
        Assert.AreEqual(child.Identity, cast.Caster);
        Assert.AreEqual(child.Identity, cast.Target);
        Assert.IsTrue(stream.IndexOf(body) < stream.IndexOf(cast));
        var areas = stream.OfType<AreaFormulaMessage>().Where(m => m.Identity == child.Identity).ToArray();
        Assert.HasCount(targets == 0 ? 1 : 2, areas);
        Assert.IsTrue(areas.All(m => m.Unknown3 == child.Identity && stream.IndexOf(m) > stream.IndexOf(cast)));
        if (targets > 0)
        {
            Assert.AreEqual(302843, areas[0].Unknown2);
            CollectionAssert.AreEquivalent(players.Take(targets).Select(p => p.Identity).ToArray(), areas[0].Unknown1);
        }
        for (int i = 0; i < players.Length; i++)
        {
            Assert.AreEqual(i < targets ? 75_000 : 100_000, players[i].Stats.GetOrZero(CharacterStat.Health));
            Assert.IsFalse(players[i].TryGetBuff(302844, out _));
        }
        var duration = stream.OfType<CharacterActionMessage>().Single(m => m.Identity == child.Identity
            && m.Action == CharacterActionType.SetNanoDuration && m.Target.Type == IdentityType.NanoProgram
            && m.Target.Instance == 302844);
        Assert.AreEqual(child.Identity.Instance, duration.Parameter1);
        Assert.AreEqual(2000, duration.Parameter2);
        Assert.IsTrue(stream.IndexOf(cast) < stream.IndexOf(duration) && stream.IndexOf(duration) < stream.IndexOf(areas[^1]));
        Assert.AreEqual(302844, areas[^1].Unknown2);
        Assert.AreEqual(child.Identity, areas[^1].Unknown1.Single());
        var blessing = child.Buffs.Single(b => b.Id == 302844);
        Assert.AreEqual(child.Identity, blessing.Source);
        Assert.AreEqual(2000, blessing.DurationCentiseconds);
        world.OnTick(() => NanoRuntime.Tick(child, blessing.ExpiresAtUtc));
        Assert.IsFalse(child.TryGetBuff(302844, out _));
        world.OnTick(() => child.Tick(0.1));
        Assert.AreEqual(1, stream.OfType<CastNanoSpellMessage>().Count(m => m.NanoId == 302842));
        Assert.HasCount(1, encounter.Children("BUWR"));
        encounter.Kill(child);
        Assert.HasCount(1, encounter.CorpsesOf(child));
        Assert.HasCount(0, encounter.Children("BUWR"));
    }

    [TestMethod]
    public void PyramidOfHomeStripAndZoneTransferNeverExecuteTheHeldDeathAction()
    {
        using var source = new Encounter(8020);
        using var destination = new Encounter(8020);
        var stripped = source.Spawn("BFBU");
        source.World.OnTick(() => Assert.IsTrue(NanoRuntime.StripBuff(stripped, 302845)));
        source.Kill(stripped);
        Assert.HasCount(0, source.Children("BUWR"));

        var moved = source.Spawn("BFBU");
        source.World.OnTick(() => source.Spawns.LeaveForTransfer(moved));
        Assert.IsFalse(moved.TryGetBuff(302845, out _));
        destination.World.OnTick(() => destination.Spawns.ArriveFromTransfer(moved, moved.Position, moved.Rotation));
        destination.Kill(moved);
        Assert.HasCount(0, source.Children("BUWR"));
        Assert.HasCount(0, destination.Children("BUWR"));
    }

    [TestMethod]
    public void PyramidOfHomeBlumboDespawnAndTeardownDoNotActivateOtherLives()
    {
        using var first = new Encounter(8020);
        using var other = new Encounter(8020);
        var survivor = other.Spawn("BFBU");
        var removed = first.Spawn("BFBU");
        first.World.OnTick(removed.DespawnAsDeath);
        var despawned = first.Spawn("BFBU");
        first.Spawns.DespawnNpc(despawned);
        Assert.HasCount(0, first.Children("BUWR"));
        first.Kill(first.Spawn("BFBU"), completeCorpse: false);
        first.Shutdown();
        first.Advance(TimeSpan.FromSeconds(10), deathOnly: true);
        Assert.HasCount(0, first.Children("BUWR"));
        Assert.HasCount(0, other.Children("BUWR"));
        other.Kill(survivor);
        Assert.HasCount(1, other.Children("BUWR"));
        Assert.HasCount(0, first.Children("BUWR"));
    }
}
