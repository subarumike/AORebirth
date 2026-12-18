namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;

[TestClass]
public sealed class ShadowlandsMapNanoTests
{
    readonly ItemBuilder items = new(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());
    readonly StubInventoryRepository inventory = new();

    Player Restore(params ActiveNanoRecord[] nanos)
    {
        var player = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 1 }, new StubLogger(), items);
        var stats = CharacterHydrationValidator.RequiredSpawnStats.ToDictionary(stat => stat, _ => 100);
        stats[CharacterStat.Breed] = (int)Breed.Solitus;
        stats[CharacterStat.Profession] = (int)Profession.Adventurer;
        stats[CharacterStat.Sex] = 1;
        stats[CharacterStat.Fatness] = 1;
        stats[CharacterStat.Side] = 0;
        stats[CharacterStat.Level] = 205;
        stats[CharacterStat.TitleLevel] = 7;
        stats[CharacterStat.Expansion] = 2;
        stats[CharacterStat.MaxNCU] = 500;
        stats[CharacterStat.MapsC] = 0;
        stats[CharacterStat.MapsD] = 0;
        stats[CharacterStat.MapOptions] = 7;
        new PlayerHydrator(items, RequirementMaskTests.Data).Apply(player, new CharacterHydrationResult
        {
            Character = new CharacterRecord { Id = 1, Name = "Explorer", Playfield = 4582, HeadingW = 1 },
            Stats = stats.Select(p => new StatRecord { StatId = (int)p.Key, StatValue = p.Value }).ToArray(),
            ActiveNanos = nanos
        });
        player.RebaseStats();
        return player;
    }

    Buff Land(Player player, int id)
    {
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(player, player, id, items, inventory, DateTime.UtcNow));
        Assert.IsTrue(player.TryGetBuff(id, out var buff));
        Assert.IsNotNull(buff);
        return buff;
    }

    // Independent map masks from the eight native SetFlag programs in AO_MAP_UPGRADES_032.
    [TestMethod]
    [DataRow(223767, 0x180f807fu, 0u)]
    [DataRow(227508, 0xe0001f80u, 1u)]
    [DataRow(227509, 0x01800000u, 0x48006u)]
    [DataRow(227510, 0x06000000u, 0x78u)]
    [DataRow(227511, 0x00700000u, 0x780u)]
    [DataRow(227512, 0x6000u, 0x7800u)]
    [DataRow(227514, 0u, 0x80000u)]
    [DataRow(268610, 0xffffffffu, 0xcffffu)]
    public void ActiveMapReachesOwnerOnTransferAndRelogWithoutRecasting(int id, uint mapsC, uint mapsD)
    {
        var player = Restore();
        Buff original = Land(player, id);
        player.RebaseStats();
        player.SnapshotActiveNanosForTransfer();
        var transferred = Restore(player.TakeDirtyActiveNanos()!.ToArray());
        transferred.SnapshotActiveNanosForLogout();
        var reconnected = Restore(transferred.TakeDirtyActiveNanos()!.ToArray());

        foreach (Player current in new[] { transferred, reconnected, player })
        {
            var buff = current.Buffs.Single(b => b.Id == id);
            Assert.AreEqual(original.NanoInstance, buff.NanoInstance);
            Assert.AreEqual(0, current.Stats.Get(CharacterStat.MapsC, StatDetail.Base));
            Assert.AreEqual(0, current.Stats.Get(CharacterStat.MapsD, StatDetail.Base));
            Assert.AreEqual(mapsC, unchecked((uint)current.Stats.Get(CharacterStat.MapsC)));
            Assert.AreEqual(mapsD, unchecked((uint)current.Stats.Get(CharacterStat.MapsD)));
            var full = current.BuildFullCharacterMessage();
            uint Wire(CharacterStat stat) => full.Stats1.Single(s => s.Value1 == (int)stat).Value2;
            Assert.AreEqual(mapsC, Wire(CharacterStat.MapsC), "FullCharacter MapsC");
            Assert.AreEqual(mapsD, Wire(CharacterStat.MapsD), "FullCharacter MapsD");
            Assert.AreEqual(7u, Wire(CharacterStat.MapOptions));
        }
    }

    [TestMethod]
    public void PermanentCoastalUploadsRemainDistinctFromTheTemporaryShadowlandsMask()
    {
        var player = Restore();
        Buff insight = Land(player, 268610);
        player.RebaseStats();
        player.Stats.Set(CharacterStat.MapNavigation, 100);
        foreach (int id in new[] { 256534, 256535 })
        {
            var map = items.CreateTemplate(id, id, quality: 1);
            bool CanUpload() => map.MeetsActionRequirements(stat => player.Stats.Get(stat), ActionType.ToUse);
            Assert.IsTrue(CanUpload());
            Assert.IsTrue(map.ExecuteOnUseSpells(player, inventory, items, source: player));
            Assert.IsFalse(CanUpload());
        }
        Assert.AreEqual(0x30000, player.Stats.Get(CharacterStat.MapsD, StatDetail.Base));
        Assert.AreEqual(0xfffff, player.Stats.WireValue(CharacterStat.MapsD));
        NanoRuntime.Tick(player, insight.ExpiresAtUtc);
        player.RebaseStats();
        Assert.AreEqual(0x30000, player.Stats.WireValue(CharacterStat.MapsD));
        Assert.AreEqual(0, player.Stats.WireValue(CharacterStat.MapsC));
    }

    [TestMethod]
    public void MapCastRequiresLevelExpansionAndNoCartographerAndCanBeCancelled()
    {
        const int elysium = 227508;
        using var world = new TriggerTestWorld(items: items, data: RequirementMaskTests.Data, templates: RequirementMaskTests.Catalog);
        Player player = world.First;
        player.Motor.Vehicle.LandNow(player.Position.yf);
        player.Stats.Set(CharacterStat.MaxHealth, 100);
        player.Stats.Set(CharacterStat.Health, 100);
        player.Stats.Set(CharacterStat.MaxNanoEnergy, 2000);
        player.Stats.Set(CharacterStat.CurrentNano, 2000);
        player.Stats.Set(CharacterStat.MaxNCU, 100);
        player.Stats.Set(CharacterStat.Level, 24);
        player.Stats.Set(CharacterStat.Expansion, 2);
        Assert.IsTrue(player.TryAddUploadedNano(elysium));
        DateTime now = DateTime.UtcNow;
        NanoCastRefusal Cast() => NanoRuntime.TryStartCast(player, elysium, player.Identity, now);
        Assert.AreEqual(NanoCastRefusal.RequirementsNotMet, Cast());
        player.Stats.Set(CharacterStat.Level, 25);
        player.Stats.Set(CharacterStat.Expansion, 0);
        Assert.AreEqual(NanoCastRefusal.RequirementsNotMet, Cast());
        player.Stats.Set(CharacterStat.Expansion, 2);
        player.TrainedPerks.Add(240);
        Assert.AreEqual(NanoCastRefusal.RequirementsNotMet, Cast());
        Assert.AreEqual(2000, player.Stats.Get(CharacterStat.CurrentNano));
        Assert.AreEqual(0, player.UsedNcu);
        Assert.IsFalse(player.BuildFullCharacterMessage().Stats1.Any(s =>
            s.Value1 == (int)CharacterStat.MapsC || s.Value1 == (int)CharacterStat.MapsD));

        player.TrainedPerks.Remove(240);
        Assert.AreEqual(NanoCastRefusal.None, Cast());
        if (player.PendingCast is { } cast)
            NanoRuntime.Tick(player, cast.CompletesAtUtc);
        world.PublishPendingStats(player);
        Assert.AreEqual(0xe0001f80u, unchecked((uint)player.Stats.WireValue(CharacterStat.MapsC)));
        Assert.AreEqual(1, player.Stats.WireValue(CharacterStat.MapsD));
        Assert.AreEqual(BuffRemovalOutcome.Removed, NanoRuntime.TryCancelBuff(player, elysium));
        world.PublishPendingStats(player);
        Assert.AreEqual(0, player.Stats.WireValue(CharacterStat.MapsC));
        Assert.AreEqual(0, player.Stats.WireValue(CharacterStat.MapsD));
        player.SnapshotActiveNanosForTransfer();
        Assert.AreEqual(0, player.TakeDirtyActiveNanos()!.Count);
    }

    [TestMethod]
    public void GrantAndExpiryUpdateOwnerOnceAndPreservePermanentBits()
    {
        using var world = new TriggerTestWorld(items: items, data: RequirementMaskTests.Data, templates: RequirementMaskTests.Catalog);
        var player = world.First;
        player.Stats.Set(CharacterStat.Level, 100);
        player.Stats.Set(CharacterStat.MaxNCU, 500);
        player.Stats.Set(CharacterStat.Expansion, 2);
        player.Stats.Set(CharacterStat.MapsC, 0x81);
        world.Locality.ActivatePlayerVisibility(player);
        world.Locality.ActivatePlayerVisibility(world.Second);
        Assert.IsTrue(world.Locality.IsVisibleTo(player, world.Second));
        player.RebaseStats();
        player.FlushDirtyStats();
        world.FirstSession.Sent.Clear();
        world.SecondSession.Sent.Clear();

        Buff buff = Land(player, 227508);
        world.PublishPendingStats(player);
        player.RebaseStats();
        player.FlushDirtyStats();
        NanoRuntime.Tick(player, buff.ExpiresAtUtc);
        world.PublishPendingStats(player);
        Assert.IsFalse(player.TryGetBuff(227508, out _));
        Assert.AreEqual(0x81, player.Stats.Get(CharacterStat.MapsC));
        Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.MapsD));
        static uint[] Updates(RecordingZoneSession session, CharacterStat stat)
            => session.Sent.OfType<StatMessage>().SelectMany(m => m.Stats)
                .Where(s => s.Value1 == stat).Select(s => s.Value2).ToArray();
        CollectionAssert.AreEqual(new[] { 0xe0001f81u, 0x81u }, Updates(world.FirstSession, CharacterStat.MapsC));
        CollectionAssert.AreEqual(new[] { 1u, 0u }, Updates(world.FirstSession, CharacterStat.MapsD));
        Assert.AreEqual(0, Updates(world.SecondSession, CharacterStat.MapsC).Length);
        Assert.AreEqual(0, Updates(world.SecondSession, CharacterStat.MapsD).Length);
    }
}
