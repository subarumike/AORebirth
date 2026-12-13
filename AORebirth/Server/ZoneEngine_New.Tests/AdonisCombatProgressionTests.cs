namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Text.Json;
using AORebirth.Interfaces.Persistence.Characters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Serialization;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Teams;

[TestClass]
public sealed partial class AdonisCombatProgressionTests
{
    static readonly Lazy<GameDataStore> Canonical = new(() => new GameDataStore(new StubLogger(), null, DataRoot()));

    static string DataRoot()
    {
        string? root = Environment.GetEnvironmentVariable("AO_REBIRTH_ADONIS_ACCEPTANCE_GAMEDATA");
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
            Assert.Inconclusive("This acceptance requires the explicitly selected canonical Adonis GameData.");
        return root!;
    }

    [TestMethod]
    [DataRow(220, 0, 50)] [DataRow(220, 16, 50)]
    [DataRow(220, 0, 100)] [DataRow(220, 16, 100)]
    [DataRow(219, 0, 50)] [DataRow(219, 16, 50)]
    [DataRow(199, 0, 50)] [DataRow(199, 16, 50)]
    public void CanonicalHecklerCombatKeepsResearchEligibleAtTheShadowlevelCap(int level, int xpOptions, int researchShare)
    {
        foreach (string hash in new[] { "MSOR", "MSOD", "MLOE" })
        {
            using var world = new CombatWorld(Canonical.Value);
            Player player = world.Player(level, xpOptions, researchShare, 50000);
            NpcCharacter victim = world.Heckler(hash);
            int beforeSk = player.Stats.GetOrZero(CharacterStat.SK);
            int beforeXp = player.Stats.GetOrZero(CharacterStat.XP);
            Assert.IsTrue(victim.ApplyDamage(player, int.MaxValue / 2, HitType.Normal), "The real NPC damage/death path must execute.");
            Assert.IsTrue(victim.IsDead);
            Assert.IsTrue(player.Research.TryGetRemaining(2020, out int remaining));
            Assert.AreEqual(45000, remaining, $"{hash}: the first-tier 10% research cap is 5,000 XP.");
            Assert.AreEqual(level, player.Stats.GetOrOne(CharacterStat.Level));
            if (level == 220)
                Assert.AreEqual(beforeSk, player.Stats.GetOrZero(CharacterStat.SK));
            else if (xpOptions == 0 && level >= 200)
                Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.SK) > beforeSk);
            else if (xpOptions == 0)
                Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.XP) > beforeXp);
            Console.WriteLine($"ADONIS_COMBAT hash={hash} level={level} xpOptions={xpOptions} researchShare={researchShare} researchBefore=50000 researchAfter={remaining} skBefore={beforeSk} skAfter={player.Stats.GetOrZero(CharacterStat.SK)} xpBefore={beforeXp} xpAfter={player.Stats.GetOrZero(CharacterStat.XP)}");
        }
    }

    [TestMethod]
    public void ZeroFactionCannotCreateSkOrResearchFromTheSameEligibleNpc()
    {
        using var world = new CombatWorld(Canonical.Value);
        Player player = world.Player(220, 0, 100, 0);
        NpcCharacter victim = world.Heckler("MSOR");
        Assert.IsTrue(victim.ApplyDamage(player, int.MaxValue / 2, HitType.Normal));
        Assert.IsFalse(player.Research.TryGetRemaining(2020, out _));
        Assert.AreEqual(220, player.Stats.GetOrOne(CharacterStat.Level));
    }

    [TestMethod]
    public void LegacyLevel220SkBalanceDoesNotPreventActualCombatResearch()
    {
        using var world = new CombatWorld(Canonical.Value);
        Player player = world.Player(220, 0, 100, 50000);
        player.Stats.Set(CharacterStat.SK, 0);
        Assert.IsTrue(world.Heckler("MSOR").ApplyDamage(player, int.MaxValue / 2, HitType.Normal));
        Assert.IsTrue(player.Research.TryGetRemaining(2020, out int remaining));
        Assert.AreEqual(45000, remaining);
        Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.SK));
        Assert.AreEqual(220, player.Stats.GetOrOne(CharacterStat.Level));
    }

    [TestMethod]
    [DataRow(220, 0)] [DataRow(220, 16)] [DataRow(219, 0)] [DataRow(199, 0)]
    public void ActualNpcDeathProducesResearchInThePersistedAwardPayload(int level, int options)
    {
        foreach (string hash in new[] { "MSOR", "MSOD", "MLOE" })
        {
            using var world = new CombatWorld(Canonical.Value);
            Player player = world.Player(level, options, 100, 50000);
            WorldKillXpPlan plan = world.CaptureActualKillPlan(player, hash);
            Assert.IsFalse(player.Research.TryGetRemaining(2020, out _), "A captured award is unpublished before commit.");
            var payload = JsonSerializer.Deserialize<WorldKillXpMutation>(JsonSerializer.Serialize(plan.Mutation))!;
            Assert.AreEqual(45000, payload.Research!.Single(r => r.ResearchId == 2020).RemainingXp);
            player.PublishWorldKillXp(player.RestoreWorldKillXpPlan(payload, Canonical.Value), recovering: true);
            Assert.IsTrue(player.Research.TryGetRemaining(2020, out int remaining));
            Assert.AreEqual(45000, remaining);
            Assert.AreEqual(level, player.Stats.GetOrOne(CharacterStat.Level));
        }
    }

    [TestMethod]
    public void EveryAuditedSpiritAndDredgePlacementResolvesAtItsActualLevel()
    {
        string[] hashes = ["AXIS", "CUSP", "VSSP", "VESI", "IQSI", "DQSI", "GHSD", "SGSR", "SISD", "TESU", "SNSD", "SFSD", "WCSU", "WKSO"];
        var points = Canonical.Value.GetPlayfieldSpawns(4872).Spawns.Where(p => hashes.Contains(p.HashText)).ToArray();
        Assert.AreEqual(14, points.Length);
        foreach (var point in points)
        {
            Assert.AreEqual(80, point.RespawnChance);
            Assert.AreEqual(1500, point.RespawnTime);
            for (int level = point.MinLevel; level <= point.MaxLevel; level++)
            {
                Assert.IsTrue(Canonical.Value.TryResolveMobTemplate(point.HashText, level, out var template));
                Assert.IsTrue(ZoneEngine_New.Core.Mobs.NpcTemplateValidation.CanSpawn(template));
                Assert.AreEqual(level, Canonical.Value.ComposeNpcStats(template, level)[(int)CharacterStat.Level]);
            }
        }
    }

    [TestMethod]
    [TestCategory("ShadowlandsCombatBar")]
    [DataRow(false)]
    [DataRow(true)]
    public void HecklerKillCrossingTwoHundredPublishesTheSameShadowBarAsLogin(bool explicitZero)
    {
        using var world = new CombatWorld(Canonical.Value, configured: true);
        var player = world.Player(199, 0, 0, 0, side: 2);
        int threshold = Canonical.Value.Progression.Levels[200].FloorXp;
        player.Stats.Set(CharacterStat.XP, threshold - 1);
        player.Stats.Set(CharacterStat.LastXP, Canonical.Value.Progression.Levels[199].FloorXp);
        player.Stats.Set(CharacterStat.NextXP, threshold);
        player.Stats.Set(CharacterStat.PlayerOptions, 0x80);
        if (explicitZero)
            player.Stats.Set(CharacterStat.SK, 0);
        player.Stats.DrainDirty();
        var session = (RecordingZoneSession)player.Session!;
        session.Sent.Clear();

        Assert.IsTrue(world.Heckler("MSOR").ApplyDamage(player, int.MaxValue / 2, HitType.Normal));
        Assert.AreEqual(200, player.Stats.GetOrOne(CharacterStat.Level));
        T RoundTrip<T>(T packet) where T : MessageBody
        {
            using var stream = new MemoryStream();
            var serializer = new MessageSerializer();
            serializer.Serialize(stream, new Message
            {
                Header = new Header
                {
                    PacketType = PacketType.N3Message, Sender = player.Identity.Instance, Receiver = player.Identity.Instance
                },
                Body = packet
            });
            stream.Position = 0;
            return (T)serializer.Deserialize(stream).Body;
        }

        var notification = session.Sent.OfType<NewLevelMessage>().Single();
        var level = RoundTrip(notification);
        Assert.AreEqual(200, level.Level);
        Assert.IsTrue(level.Xp >= threshold);
        Assert.AreEqual(80000, level.NextLevelXp);
        Assert.AreEqual(0, level.LastSaveXp);
        Assert.IsFalse(session.Sent.OfType<ShadowLevelMessage>().Any());
        var update = session.Sent.OfType<StatMessage>().Single(m => m.Stats.Any(s => s.Value1 == CharacterStat.Level));
        Assert.IsTrue(session.Sent.IndexOf(notification) < session.Sent.IndexOf(update));
        var wire = RoundTrip(update).Stats.ToDictionary(s => s.Value1, s => unchecked((int)s.Value2));
        var login = player.BuildFullCharacterMessage();
        var full = login.Stats1.Concat(login.Stats2).GroupBy(s => (CharacterStat)s.Value1)
            .ToDictionary(g => g.Key, g => unchecked((int)g.Last().Value2));
        Console.WriteLine($"TRANSITION xp={level.Xp} gain={level.LastXp} sk={wire.GetValueOrDefault(CharacterStat.SK, (int)CharacterStat.Unset)} next={level.NextLevelXp} login={full[CharacterStat.SK]} options={wire.GetValueOrDefault(CharacterStat.PlayerOptions, -1)}");
        Assert.AreEqual(0, full[CharacterStat.SK]);
        Assert.AreEqual(0, wire.GetValueOrDefault(CharacterStat.SK, (int)CharacterStat.Unset));
        Assert.AreEqual(0x81, wire[CharacterStat.PlayerOptions]);
        Assert.AreEqual(0x80, player.Stats.GetOrZero(CharacterStat.PlayerOptions));
        foreach (var stat in new[] { CharacterStat.SK, CharacterStat.PlayerOptions, CharacterStat.LastXP,
            CharacterStat.NextXP, CharacterStat.SavedXP, CharacterStat.UnsavedXP })
            Assert.AreEqual(full[stat], wire[stat], stat.ToString());
    }

    [TestMethod]
    [TestCategory("ShadowlandsCombatBar")]
    [DataRow(0, 0)]
    [DataRow(0, 16)]
    [DataRow(1, 0)]
    [DataRow(1, 16)]
    [DataRow(2, 0)]
    [DataRow(2, 16)]
    public void ShadowlandsHecklerUsesOpeningStandingForThePlayersSide(int side, int options)
    {
        using var world = new CombatWorld(Canonical.Value, configured: true);
        var player = world.Player(200, options, 50, 0, side: side);
        player.Stats.Set(CharacterStat.GOS, 26811);
        var victim = world.Heckler("MSOR");
        Assert.AreEqual("Heckler of Harmony", victim.Name);
        Assert.IsTrue(victim.ApplyDamage(player, int.MaxValue / 2, HitType.Normal));
        Assert.IsTrue(victim.IsDead);
        int sk = player.Stats.GetOrZero(CharacterStat.SK);
        int pool = player.Stats.GetOrZero(CharacterStat.DeathSkPool);
        int research = player.Research.TryGetRemaining(2020, out int remaining) ? 50000 - remaining : 0;
        Console.WriteLine($"STANDING side={side} options={options} sk={sk} pool={pool} research={research} gos={player.Stats.GetOrZero(CharacterStat.GOS)}");
        Assert.AreEqual(200, player.Stats.GetOrOne(CharacterStat.Level));
        Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.OTUnredeemed));
        Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.ClanRedeemed));
        Assert.AreEqual(side == 0 && options == 0, sk > 0);
        Assert.AreEqual(side == 0 && options != 0, pool > 0);
        Assert.AreEqual(side == 0 ? 5000 : 0, research);
    }

    [TestMethod]
    [TestCategory("ShadowlandsCombatBar")]
    [DataRow(0)]
    [DataRow(16)]
    public void OmniEarnsUnredeemedBeforeHecklerResearchAndShadowKnowledge(int options)
    {
        using var world = new CombatWorld(Canonical.Value, configured: true);
        var player = world.Player(200, options, 0, 0, side: 2);
        player.Stats.Set(CharacterStat.GOS, 26811);
        int kills = 0;
        while (player.Stats.GetOrZero(CharacterStat.OTUnredeemed) < 1000 && kills < 48)
        {
            Assert.IsTrue(world.Heckler("REGI", 170).ApplyDamage(player, int.MaxValue / 2, HitType.Normal));
            kills++;
        }
        int standing = player.Stats.GetOrZero(CharacterStat.OTUnredeemed);
        Assert.IsTrue(standing >= 1000);
        player.SetPersonalResearchShare(50);
        int beforeSk = player.Stats.GetOrZero(CharacterStat.SK);
        int beforePool = player.Stats.GetOrZero(CharacterStat.DeathSkPool);
        Assert.IsTrue(world.Heckler("MSOR").ApplyDamage(player, int.MaxValue / 2, HitType.Normal));
        int sk = player.Stats.GetOrZero(CharacterStat.SK) - beforeSk;
        int pool = player.Stats.GetOrZero(CharacterStat.DeathSkPool) - beforePool;
        Assert.IsTrue(player.Research.TryGetRemaining(2020, out int remaining));
        Console.WriteLine($"EARNED kills={kills} faction={standing} options={options} sk={sk} pool={pool} research={50000 - remaining}");
        Assert.IsTrue(remaining < 50000);
        Assert.AreEqual(options == 0, sk > 0);
        Assert.AreEqual(options != 0, pool > 0);
        Assert.AreEqual(standing, player.Stats.GetOrZero(CharacterStat.OTUnredeemed));
    }

    sealed class CombatWorld : IDisposable
    {
        readonly IGameData data;
        readonly ServiceProvider services;
        readonly Playfield field = (Playfield)RuntimeHelpers.GetUninitializedObject(typeof(Playfield));
        readonly DynelRegistry registry = new();
        int nextNpcInstance = 455;
        internal TeamService? Teams { get; }

        internal CombatWorld(IGameData data, bool configured = false, int playfield = 4872)
        {
            this.data = data;
            var rules = configured ? GameplaySettings.Load(GameplaySettings.ResolvePath(data.RootPath))
                : new GameplaySettings { Xp = new() { GlobalModifier = 1, ShadowlandsModifier = 1, SideBonusPercent = 0 } };
            var registrations = new ServiceCollection().AddSingleton(data).AddSingleton(rules)
                .AddSingleton(new InventoryMoveService(new StubLogger(),
                    (InventoryFlushService)RuntimeHelpers.GetUninitializedObject(typeof(InventoryFlushService)),
                    (InventoryActionService)RuntimeHelpers.GetUninitializedObject(typeof(InventoryActionService))))
                .AddSingleton(registry).AddSingleton(new PlayfieldLocality(playfield, null));
            if (configured)
            {
                Teams = new TeamService(dispatchOnOwner: (_, action) => action());
                registrations.AddSingleton(Teams).AddSingleton(new NoKillXpFamilyCatalog(data, rules, new StubLogger()));
            }
            services = registrations.BuildServiceProvider();
            Set("_serviceProvider", services);
            Set("_lifecycleSync", new Lock());
            Set("_tickSync", new Lock());
            Set("_pendingStatRebases", new ConcurrentDictionary<Character, byte>());
            Set("<MetaData>k__BackingField", data.GetPlayfieldMetaData(playfield)!);
            Set("<Identity>k__BackingField", new Identity { Type = IdentityType.Playfield2, Instance = playfield });
            Set("<ResourceId>k__BackingField", playfield);
            Set("<FightModes>k__BackingField", DistrictFightModes.None);
            if (playfield is 4872 or 4873)
                Assert.AreEqual(1, PlayfieldEntryFlags.ExpansionPlayfield(field.MetaData));
        }

        void Set(string name, object value) => typeof(Playfield).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(field, value);

        internal Player Player(int level, int options, int share, int faction, int instance = 123,
            int side = 1, int profession = 6, int expansion = 2, int goal = 2020, bool emptyCatalog = false,
            IItemBuilder? actualItems = null)
        {
            IItemBuilder items = actualItems ?? new StubItemBuilder();
            var player = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = instance }, new StubLogger(), items)
            { FirstName = "Adonis" + instance, ResearchCatalog = emptyCatalog ? ResearchCatalog.Empty : ResearchCatalog.Load(data.RootPath) };
            player.Inventory.Apply(new ZoneEngine_New.Core.Characters.CharacterHydrationResult(), instance, items);
            player.Playfield = field;
            player.Stats.Set(CharacterStat.Level, level);
            player.Stats.Set(CharacterStat.Expansion, expansion);
            player.Stats.Set(CharacterStat.Profession, profession);
            player.Stats.Set(CharacterStat.Side, side);
            player.Stats.Set(side == 0 ? CharacterStat.GOS : side == 2 ? CharacterStat.OTUnredeemed : CharacterStat.ClanRedeemed, faction);
            player.Stats.Set(CharacterStat.XP, data.Progression.Levels[level].FloorXp);
            if (level >= 200) player.Stats.Set(CharacterStat.SK, data.Progression.ShadowFloor(level));
            player.Stats.Set(CharacterStat.PercentRemainingHealth, 100);
            player.Stats.Set(CharacterStat.PercentRemainingNano, 100);
            player.Rebase();
            player.SetXpGainOptions(options);
            Assert.IsTrue(player.TrySelectPersonalResearch(goal));
            player.SetPersonalResearchShare(share);
            registry.Register(player);
            if (Teams != null)
            {
                var session = new RecordingZoneSession { State = SessionState.InPlay };
                session.BindPlayer(player);
                player.Session = session;
                Teams.AttachPlayer(player);
            }
            return player;
        }

        internal NpcCharacter Heckler(string hash, int level = 210)
        {
            Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var template));
            var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = ++nextNpcInstance }, new StubItemBuilder())
            { MobTemplate = template, Playfield = field, Name = template.Name };
            foreach (var pair in data.ComposeNpcStats(template, level))
                npc.Stats.Set((CharacterStat)pair.Key, pair.Value);
            npc.Stats.Set(CharacterStat.Health, npc.Stats.GetOrOne(CharacterStat.MaxHealth));
            registry.Register(npc);
            return npc;
        }

        internal WorldKillXpPlan CaptureActualKillPlan(Player player, string hash, Player? attacker = null,
            int level = 210, WorldKillXpPlan? previous = null)
        {
            NpcCharacter npc = Heckler(hash, level);
            WorldKillXpPlan? plan = null;
            // The lifecycle's commit hook freezes this same attribution/plan before publishing death.
            // Exercise its persisted payload with actual damage credit; no fabricated reward grants or database writes.
            npc.CommitSpawnTermination = (combatDeath, complete) =>
            {
                Assert.IsTrue(combatDeath);
                plan = npc.CaptureKillXpAttribution(field).Plan(_ => previous).Awards.Single(a => ReferenceEquals(a.Player, player)).Plan;
                npc.WorldKillXpCaptured = true;
                complete();
            };
            Assert.IsTrue(npc.ApplyDamage(attacker ?? player, int.MaxValue / 2, HitType.Normal));
            Assert.IsNotNull(plan);
            return plan;
        }

        public void Dispose() => services.Dispose();
    }
}
