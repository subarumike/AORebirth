namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using System.Runtime.CompilerServices;

using AORebirth.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;

[TestClass]
public sealed class PandemoniumRaidContentTests
{
    static GameDataStore Data => RequirementMaskTests.Data;
    static ItemTemplateCatalog Templates => RequirementMaskTests.Catalog;

    [TestMethod]
    public void OnlyThe209OrdinaryInstancePlacementsUseTheTenMinuteProgressionRule()
    {
        var field = Data.GetPlayfieldSpawns(4389);
        Assert.HasCount(221, field.Spawns);
        string[] zodiacGroups = ["PAZD", "PAZO", "PNZD", "PNZO"];
        var zodiacs = field.Spawns.Where(p => zodiacGroups.Contains(p.HashText)).ToArray();
        Assert.HasCount(4, zodiacs);
        Assert.IsTrue(zodiacs.All(p => p.SuppressRespawnAfterEncounterProgress && p.NpcTemplateHash == p.HashText));
        var ordinary = field.Spawns.Where(p => p.SuppressRespawnAfterEncounterProgress
            && !zodiacGroups.Contains(p.HashText)).ToArray();
        CollectionAssert.AreEquivalent(new[] { ("LDOT", 60), ("RASI", 56), ("RGGU", 40), ("TWHR", 53) },
            ordinary.GroupBy(p => p.HashText).Select(g => (g.Key, g.Count())).ToArray());
        Assert.IsTrue(ordinary.All(p => p.RespawnTime == 600));
        CollectionAssert.AreEquivalent(new[]
        {
            ("JHBL", 30), ("PAZD", 21600), ("PAZO", 21600), ("PNZD", 21600), ("PNZO", 21600),
            ("SLSC", 1800), ("TAPD", 1800), ("THNI", 21600), ("THPN", 1800),
            ("YTGO", 28800), ("YTGO", 28800), ("YTGO", 28800)
        }, field.Spawns.Where(p => !p.SuppressRespawnAfterEncounterProgress || zodiacGroups.Contains(p.HashText))
            .Select(p => (p.HashText, p.RespawnTime)).ToArray());

        foreach (int id in new[] { 4328, 4329, 4330, 4331, 4390, 4391 })
            Assert.IsFalse(Data.GetPlayfieldSpawns(id).Spawns.Any(p => p.SuppressRespawnAfterEncounterProgress), $"PF{id}");
        Assert.AreEqual(32400, Data.GetPlayfieldSpawns(4391).Spawns.Single(p => p.HashText == "THBA").RespawnTime);
    }

    [TestMethod]
    public void EveryResolvedNamedZodiacHasStationaryCombatAtItsOriginalBossLevel()
    {
        var progression = Data.GetPlayfieldMetaData(4389)!.RaidInstance.Progression;
        var named = new[]
        {
            ("AGIT", "Sagittarius"), ("BLKJ", "Aquarius"), ("CHHJ", "Aries"), ("JDDI", "Virgo"),
            ("MBSB", "Cancer"), ("PSYO", "Gemini"), ("RTRF", "Taurus"), ("TRWK", "Capricorn"),
            ("VBDQ", "Libra"), ("VGTX", "Scorpio"), ("WQYF", "Pisces"), ("LEOR", "Leo")
        };
        foreach (var (hash, name) in named)
        {
            Assert.IsTrue(Data.TryResolveMobTemplate(hash, 240, out var template), hash);
            Assert.AreEqual(name, template.Name);
            Assert.IsTrue(template.Has(NpcFeature.NoMove), name);
            Assert.AreEqual(14400, progression[hash].LockSeconds, name);
            Assert.IsTrue(progression[hash].SuppressRespawns, name);
        }
    }

    [TestMethod]
    [DataRow(4389, "SLSC", 281487, 7200, 4389, 659749)]
    [DataRow(4389, "TAPD", 281501, 7200, 4389, 725285)]
    [DataRow(4389, "THPN", 281513, 7200, 4390, 0)]
    [DataRow(4391, "THBA", 245371, 61200, 1404, 0)]
    [DataRow(4328, "SLSC", 281487, 400, 4329, 0)]
    [DataRow(4329, "TAPD", 281501, 400, 4330, 0)]
    [DataRow(4330, "THPN", 281513, 400, 4330, 0)]
    [DataRow(4331, "THBA", 245371, 61200, 1404, 0)]
    public void PlayerKillSpawnsExactEncounterVortex(int resourceId, string hash, int portalId, int lifetimeSeconds,
        int destination, int localizer)
    {
        var logger = new StubLogger();
        var items = new ItemBuilder(Templates, new StubInstanceIdAllocator(), logger);
        using var world = new TriggerTestWorld(items: items, data: Data, templates: Templates, playfieldId: resourceId,
            configure: services => services.AddSingleton(provider => new SpawnService(provider,
                provider.GetRequiredService<DynelRegistry>(), logger, provider.GetRequiredService<Playfield>(),
                Unused<PlayfieldManager>(), Data, items, provider.GetRequiredService<HashItemMinter>(),
                provider.GetRequiredService<InventoryFlushService>(), Unused<TradeService>(), Unused<CharacterSnapshotService>())));
        world.Playfield.GetRequiredService<WorldSimulationAccess>().Instance = null;
        var spawns = world.Playfield.GetRequiredService<SpawnService>();
        var point = Data.GetPlayfieldSpawns(resourceId).Spawns.Single(p => p.HashText == hash);
        Assert.IsTrue(Data.TryResolveMobTemplate(hash, point.MinLevel, out var template));
        NpcCharacter boss = spawns.SpawnMob(template, new(point.Position[0], point.Position[1], point.Position[2]),
            level: point.MinLevel, spawnHash: hash, attachDefaultBrain: false);
        world.First.Position = boss.Position;
        boss.WorldKillXpCaptured = true;
        DateTime before = DateTime.UtcNow;
        Assert.IsTrue(boss.ApplyDamage(world.First, boss.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
        Assert.IsTrue(boss.PlayersEarnedSpoils());

        WorldItem vortex = world.Registry.Dynels().OfType<WorldItem>().Single();
        Assert.AreEqual(portalId, vortex.LowId);
        Assert.AreEqual(portalId, vortex.HighId);
        Assert.AreEqual(1, vortex.Quality);
        Assert.AreEqual(boss.Identity, vortex.Owner);
        Assert.IsFalse(vortex.CanBePickedUpBy(world.First));
        DateTime expires = vortex.ExpiresAtUtc ?? throw new AssertFailedException("No vortex expiration");
        Assert.IsTrue(expires >= before.AddSeconds(lifetimeSeconds) && expires <= DateTime.UtcNow.AddSeconds(lifetimeSeconds));
        Assert.IsFalse(vortex.IsExpired(expires.AddTicks(-1)));
        Assert.IsTrue(vortex.IsExpired(expires));

        var uses = vortex.Template.SpellList[EventType.OnUse];
        if (localizer != 0)
        {
            ItemSpell move = uses.Single(row => row.Is(FunctionType.TeleportProxy2));
            Assert.IsTrue(move.TryReadInt(1, out int playfield) && playfield == destination);
            Assert.IsTrue(move.TryReadInt(5, out int line) && line == localizer);
        }
        else
        {
            Assert.HasCount(1, uses.Where(row => row.Is(FunctionType.Teleport)
                && row.TryReadInt(3, out int playfield) && playfield == destination).ToArray());
        }
    }

    static T Unused<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
}
