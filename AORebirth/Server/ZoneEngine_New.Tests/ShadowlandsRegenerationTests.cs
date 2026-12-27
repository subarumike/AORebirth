namespace ZoneEngine_New.Tests;

using System;
using System.Reflection;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Text;
using System.Text.Json;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Ai;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Pets;
using ZoneEngine_New.Core.Playfield;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Mobs;

[TestClass]
public sealed class ShadowlandsRegenerationTests
{
    internal static TriggerTestWorld Area(int resource, int? instance = null)
    {
        var data = RequirementMaskTests.Data;
        var world = new TriggerTestWorld(playfieldId: resource, runtimeInstanceId: instance,
            data: data, templates: RequirementMaskTests.Catalog, items: new StubItemBuilder());
        var field = world.Playfield;
        var metadata = data.GetPlayfieldMetaData(resource);
        Assert.IsNotNull(metadata);
        field.GetType().GetField("<MetaData>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(field, metadata);
        return world;
    }

    static NpcCharacter Spawn(TriggerTestWorld world, string hash, int level, int instance = 101)
    {
        Assert.IsTrue(RequirementMaskTests.Data.TryResolveMobTemplate(hash, level, out var template));
        Assert.AreEqual(hash, template.Hash);
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = instance }, new StubItemBuilder())
        {
            Playfield = world.Playfield,
            Attackable = !template.Has(NpcFeature.NoCombat),
            Position = world.First.Position,
            MobTemplate = template
        };
        foreach (var stat in template.Stats)
            npc.Stats.Set((CharacterStat)stat.Key, stat.Value);
        npc.RebaseStats();
        world.Registry.Register(npc);
        npc.Stats.Set(CharacterStat.Health, 1);
        return npc;
    }

    static int Hp(Character actor) => actor.Stats.GetOrZero(CharacterStat.Health);

    [TestMethod]
    [DataRow(4311, "ORAD", 50, 63, 26)]
    [DataRow(4540, "ANIU", 115, 221, 21)]
    [DataRow(4880, "CFMN", 130, 433, 20)]
    [DataRow(4872, "CYGE", 195, 1166, 16)]
    [DataRow(4320, "DTWN", 200, 3484, 15)]
    [DataRow(4329, "RASI", 240, 6348, 10)]
    [DataRow(4311, "MLOF", 80, 47, 24)]
    [DataRow(4540, "MOOT", 170, 239, 17)]
    [DataRow(4880, "MSOH", 200, 549, 15)]
    [DataRow(4320, "MEOH", 220, 1462, 13)]
    [DataRow(4215, "ANEZ", 250, 9378, 9)]
    [DataRow(4605, "AEDA", 220, 20227, 13)]
    [DataRow(4311, "TGFT", 50, 250, 26)]
    [DataRow(4337, "ABKT", 300, 1400, 2)]
    [DataRow(4337, "ABWD", 285, 2800, 2)]
    [DataRow(4389, "THNI", 285, 1400, 3)]
    [DataRow(4872, "MSOR", 210, 1006, 14)]
    [DataRow(4605, "HLOH", 240, 3174, 10)]
    [DataRow(4873, "NPSL", 195, 1166, 16)]
    [DataRow(4320, "DOWM", 170, 1448, 17)]
    [DataRow(4605, "KGRL", 250, 15000, 9)]
    [DataRow(4605, "LFOH", 250, 22500, 9)]
    [DataRow(4329, "THNI", 285, 1400, 3)]
    [DataRow(4331, "THBA", 300, 63333, 2)]
    [DataRow(6061, "GHCM", 300, 35009, 2)]
    [DataRow(650, "CLTN", 300, 17290, 2)]
    [DataRow(570, "GENI", 300, 35003, 2)]
    public void SustainedCombatAndIdle(int pf, string hash, int level, int delta, int seconds)
    {
        using var world = Area(pf);
        var npc = Spawn(world, hash, level);
        int combat = pf is 650 or 570 or 6061 ? delta : 0;
        Measure(true, combat);
        Measure(false, delta);
        Measure(true, combat);
        void Measure(bool fighting, int expected)
        {
            npc.Stats.Set(CharacterStat.Health, 1);
            world.First.SetFightingTarget(fighting ? npc.Identity : Identity.None);
            for (int step = 1; step <= seconds * 4 * 8; step++)
            {
                npc.Tick(0.25);
                Assert.AreEqual(fighting, npc.IsInCombat);
                Assert.AreEqual(1 + step / (seconds * 4) * expected, Hp(npc), $"{hash} fighting={fighting}, step={step}");
            }
        }
    }

    [TestMethod]
    [DataRow(4328)]
    [DataRow(4389)]
    public void AllZodiacsStopHealingInPublicAndPrivateCombat(int pf)
    {
        using var world = Area(pf, pf == 4389 ? 807001 : pf);
        int id = 400;
        foreach (var hash in new[] { "CHHJ", "RTRF", "PSYO", "MBSB", "LEOR", "JDDI", "VBDQ", "VGTX", "AGIT", "TRWK", "BLKJ", "WQYF" })
        {
            var npc = Spawn(world, hash, 240, id++);
            npc.SetFightingTarget(world.First.Identity);
            for (int i = 0; i < 40; i++)
                npc.Tick(1);
            Assert.AreEqual(1, Hp(npc), hash);
            npc.LeaveCombat();
            npc.Tick(10);
            Assert.AreEqual(1 + (hash == "VBDQ" ? 22219 : 19045), Hp(npc), hash);
        }
    }

    [TestMethod]
    public void ExcludedPocketBossesRemainDisabledAtRest()
    {
        using var world = Area(4337);
        int id = 200;
        foreach (var hash in new[] { "DILO", "GRMS", "SEPI", "SNTE", "SSME" })
        {
            var npc = Spawn(world, hash, 300, id++);
            world.First.SetFightingTarget(npc.Identity);
            npc.Tick(30);
            Assert.AreEqual(1, Hp(npc));
            npc.LeaveCombat();
            npc.Tick(30);
            Assert.AreEqual(1, Hp(npc));
            npc.OnReset();
            Assert.AreEqual(npc.Stats.GetOrZero(CharacterStat.MaxHealth), Hp(npc));
        }
    }

    [TestMethod]
    [DataRow(362, true)] // Shadowlands generated mission
    [DataRow(6035, true)]
    [DataRow(6036, true)]
    [DataRow(7015, true)]
    [DataRow(9042, true)] // Inferno mission
    [DataRow(6011, false)]
    [DataRow(6012, false)]
    [DataRow(6056, false)]
    [DataRow(1404, false)]
    [DataRow(7010, false)]
    [DataRow(620, false)]
    public void ResourceClassifiesMissionAndSpecialInstances(int resource, bool suppressed)
    {
        using var world = Area(resource, 811911);
        var npc = Spawn(world, "AD07", 76);
        world.First.SetFightingTarget(npc.Identity);
        npc.Tick(24);
        Assert.AreEqual(suppressed ? 1 : 60, Hp(npc));
    }

    [TestMethod]
    [DataRow("BR03", 60, 4542, 600)]
    [DataRow("ZFBL", 90, 4504, 560)]
    [DataRow("SCMR", 200, 4686, 655)]
    [DataRow("NESP", 200, 4686, 655)]
    public void SameHashRebindsOnZoneEntry(string hash, int level, int shadowlands, int rubika)
    {
        using var sl = Area(shadowlands);
        using var rk = Area(rubika);
        var npc = Spawn(sl, hash, level);
        npc.SetFightingTarget(sl.First.Identity);
        npc.Tick(30);
        Assert.AreEqual(1, Hp(npc));
        npc.LeaveCombat();
        npc.Playfield = rk.Playfield;
        npc.SetFightingTarget(rk.First.Identity);
        npc.Tick(30);
        Assert.IsGreaterThan(1, Hp(npc));
        int current = Hp(npc);
        npc.LeaveCombat();
        npc.Playfield = sl.Playfield;
        npc.SetFightingTarget(sl.Second.Identity);
        npc.Tick(30);
        Assert.AreEqual(current, Hp(npc));
    }

    [TestMethod]
    public void MultipleAttackersAndShortGapsDiscardRemaindersButAllowActiveHealing()
    {
        using var world = Area(4872);
        var npc = Spawn(world, "MSOR", 210);
        npc.Tick(13.75);
        world.First.SetFightingTarget(npc.Identity);
        npc.Tick(0.25);
        world.Second.SetFightingTarget(npc.Identity);
        world.First.LeaveCombat();
        npc.Tick(60);
        world.Second.LeaveCombat();
        npc.Tick(0.25);
        npc.SetFightingTarget(world.First.Identity);
        npc.Tick(14);
        npc.SetFightingTarget(world.Second.Identity);
        npc.Tick(14);
        Assert.AreEqual(1, Hp(npc));
        var heal = new ItemSpell { FunctionType = (int)FunctionType.Hit, Target = 2,
            Arguments = [(int)CharacterStat.Health, 55, 55, 0], TickCount = 3, TickInterval = 100 };
        var start = DateTime.UtcNow;
        npc.Stats.Set(CharacterStat.MaxNCU, 500);
        Assert.AreEqual(BuffApplyDecision.Apply,
            npc.TryApplyBuff(TestNanos.Create(9001, modifiers: [heal]), npc.Identity, start, out _, out _));
        int before = Hp(npc);
        NanoRuntime.Tick(npc, start.AddSeconds(1));
        Assert.AreEqual(before + 55, Hp(npc));
        npc.LeaveCombat();
        npc.Tick(13.75);
        Assert.AreEqual(before + 55, Hp(npc));
        npc.Tick(0.25);
        Assert.AreEqual(before + 55 + 1006, Hp(npc));
    }

    [TestMethod]
    public void HateWithoutATargetAndIncomingCombatSuppressBonusesButNotNanoRecovery()
    {
        using var world = Area(4872);
        var npc = Spawn(world, "MSOR", 210);
        var brain = NpcBrain.Create(npc);
        brain.Hate.Add(world.First.Identity, 20);
        Assert.IsFalse(npc.IsInCombat);
        Assert.IsTrue(npc.SuppressPassiveHealthTick());
        brain.Hate.Clear();
        Assert.IsFalse(npc.SuppressPassiveHealthTick());
        npc.Stats.AddBonus(CharacterStat.HealDelta, 500);
        npc.Stats.Set(CharacterStat.BodyDevelopment, 1200);
        npc.Stats.Set(CharacterStat.Breed, (int)Breed.Atrox);
        npc.Stats.Set(CharacterStat.Stamina, 900);
        npc.Stats.Set(CharacterStat.MaxNanoEnergy, 1000);
        npc.Stats.Set(CharacterStat.CurrentNano, 1);
        npc.Stats.Set(CharacterStat.NanoDelta, 25);
        world.First.SetFightingTarget(npc.Identity);
        npc.Tick(30);
        Assert.AreEqual(1, Hp(npc));
        Assert.IsGreaterThan(1, npc.Stats.GetOrZero(CharacterStat.CurrentNano));
    }

    [TestMethod]
    public void PendingDamagePreventsIdlePulsesBetweenHits()
    {
        using var world = Area(4872);
        var npc = Spawn(world, "MSOR", 210);
        npc.Stats.Set(CharacterStat.Health, 5000);
        var hit = new ItemSpell { FunctionType = (int)FunctionType.Hit, Target = 2,
            Arguments = [(int)CharacterStat.Health, -10, -10, 0], TickCount = 3, TickInterval = 2000 };
        var start = DateTime.UtcNow;
        npc.ScheduleItemHits(new ItemTemplate(), hit, world.First, start);
        npc.Tick(14);
        Assert.AreEqual(5000, Hp(npc));
        npc.ClearDetachedEffects();
        npc.Stats.Set(CharacterStat.MaxNCU, 500);
        Assert.AreEqual(BuffApplyDecision.Apply,
            npc.TryApplyBuff(TestNanos.Create(9002, modifiers: [hit]), world.First.Identity, start, out _, out _));
        Assert.IsTrue(npc.SuppressPassiveHealthTick());
        Assert.IsTrue(NanoRuntime.StripBuff(npc, 9002));
        npc.Tick(14);
        Assert.AreEqual(6006, Hp(npc));
    }

    [TestMethod]
    public void CombatBanBeatsExplicitRateButNotControlledPetOrPlayerRecovery()
    {
        using var world = Area(4872);
        var npc = Spawn(world, "MSOR", 210);
        npc.MobTemplate = new MobTemplate { HealthRegeneration = new() {
            InCombat = new() { Enabled = true, IntervalSeconds = 1, HealthPerTick = 900 },
            Idle = new() { Enabled = true, IntervalSeconds = 2, HealthPerTick = 8 } } };
        world.First.SetFightingTarget(npc.Identity);
        npc.Tick(30);
        Assert.AreEqual(1, Hp(npc));
        npc.LeaveCombat();
        npc.Tick(2);
        Assert.AreEqual(9, Hp(npc));
        npc.BindPet(new PetController(world.First, 1, "pet", 60, null));
        npc.Tick(1);
        Assert.AreEqual(1015, Hp(npc));
        npc.SetFightingTarget(world.Second.Identity);
        npc.Tick(14);
        Assert.AreEqual(2021, Hp(npc));
        var player = world.First;
        player.Stats.Set(CharacterStat.MaxHealth, 5000);
        player.Stats.Set(CharacterStat.Health, 100);
        player.Stats.Set(CharacterStat.HealDelta, 20);
        player.Stats.Set(CharacterStat.BodyDevelopment, 200);
        player.Stats.Set(CharacterStat.Breed, (int)Breed.Solitus);
        world.Second.SetFightingTarget(player.Identity);
        player.Tick(30);
        Assert.AreEqual(125, Hp(player));
    }

    [TestMethod]
    [DataRow("{\"DisableInShadowlands\":true}")]
    [DataRow("{\"DisableInShadowlands\":true,\"ExcludedPlayfields\":[-1]}")]
    [DataRow("{\"DisableInShadowlands\":true,\"ExcludedPlayfields\":[42,42]}")]
    [DataRow("{\"DisableInShadowlands\":true,\"ExcludedPlayfields\":[],\"BossOverride\":true}")]
    public void RejectsMalformedScope(string scope)
    {
        byte[] json = Encoding.UTF8.GetBytes("{\"$HealthRegeneration\":" + scope + "}");
        Assert.ThrowsExactly<JsonException>(() => MonsterCombatRulesCatalog.ParseRetainedRules(json));
    }

    [TestMethod, Timeout(30000)]
    public async Task ConnectedAttackAndDisengagementUseRealZoneSession()
    {
        using var world = Area(4872);
        var inbound = new PlayfieldInboundQueue();
        world.Playfield.GetType().GetField("_inbound", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(world.Playfield, inbound);
        var router = new MessageRouter([new AttackMessageHandler()], new StubLogger());
        var npc = Spawn(world, "MSOR", 210);
        world.Locality.RegisterDynel(npc);
        var player = world.First;
        player.Stats.Set(CharacterStat.Health, 1000);
        player.Stats.Set(CharacterStat.MaxHealth, 1000);
        player.Stats.Set(CharacterStat.Level, 210);
        world.Locality.ActivatePlayerVisibility(player);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        await using var peer = await DoorNetworkIntegrationTests.WirePeer.ConnectAsync(listener, player);
        async Task Attack(Identity target)
        {
            await peer.SendAsync(new AttackMessage { Identity = player.Identity, Target = target });
            for (int i = 0; i < 200 && player.FightingTarget != target; i++)
            {
                await Task.Delay(10);
                inbound.Drain(router, null!, world.Playfield);
            }
            Assert.AreEqual(target, player.FightingTarget, string.Join(" ", peer.Log.Errors));
        }
        await Attack(npc.Identity);
        npc.Stats.Set(CharacterStat.Health, 25000);
        Assert.IsFalse(npc.ApplyDamage(player, 100, HitType.Normal));
        int wounded = Hp(npc);
        Assert.AreEqual(24900, wounded);
        for (int i = 0; i < 120; ++i)
            npc.Tick(0.5);
        Assert.AreEqual(wounded, Hp(npc));
        await Attack(Identity.None);
        npc.Tick(13.75);
        Assert.AreEqual(wounded, Hp(npc));
        npc.Tick(0.25);
        Assert.AreEqual(wounded + 1006, Hp(npc));
        Assert.IsTrue(peer.Log.Errors.IsEmpty);
    }

    [TestMethod]
    [DataRow(28625)] // stun
    [DataRow(56216)] // root
    [DataRow(224115)] // snare
    public void ControlEffectsAndInterruptedRangeDoNotReleaseCombat(int nano)
    {
        using var world = Area(4872);
        var npc = Spawn(world, "MSOR", 210);
        var items = new ItemBuilder(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());
        npc.Stats.Set(CharacterStat.Level, 133);
        npc.Stats.Set(CharacterStat.MaxNCU, 2000);
        npc.Stats.Set(CharacterStat.RunSpeed, 500);
        world.First.Stats.Set(CharacterStat.Level, 220);
        world.First.SetFightingTarget(npc.Identity);
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(world.First, npc, nano, items, new StubInventoryRepository(), DateTime.UtcNow));
        npc.RebaseStats();
        if (nano == 28625) Assert.IsTrue(npc.IsStunned);
        if (nano == 56216) Assert.IsTrue(npc.IsRooted);
        if (nano == 224115) Assert.AreEqual(380, npc.Stats.GetOrZero(CharacterStat.RunSpeed));
        world.First.Position = new(300, 0, 300);
        int wounded = Hp(npc);
        npc.Tick(30);
        Assert.AreEqual(wounded, Hp(npc));
        Assert.IsTrue(npc.IsInCombat);
    }

    [TestMethod]
    public void CharmOwnershipExemptsAnOtherwiseAffectedActorOnlyWhileControlled()
    {
        using var world = Area(4872);
        var npc = Spawn(world, "MSOR", 210);
        var brain = NpcBrain.Create(npc);
        var controller = new PetController(world.First, 1, "MSOR", 210, null)
        {
            Charm = new PetCharm(297247, brain, 0)
        };
        npc.SetFightingTarget(world.Second.Identity);
        Assert.IsTrue(npc.SuppressPassiveHealthTick());
        npc.BindPet(controller);
        Assert.IsFalse(npc.SuppressPassiveHealthTick());
        npc.UnbindPet();
        Assert.IsTrue(npc.SuppressPassiveHealthTick());
    }

    sealed class EvadingOpponent(Identity identity) : NpcCharacter(identity, new StubItemBuilder())
    {
        public int EvasionChecks { get; private set; }
        public override bool IsEvading
        {
            get { EvasionChecks++; return true; }
        }
    }

    [TestMethod]
    public void MissedSwingsKeepAnInjuredOpponentInCombat()
    {
        using var world = Area(4872);
        var attacker = world.First;
        var npc = new EvadingOpponent(new Identity { Type = IdentityType.CanbeAffected, Instance = 249 })
        {
            Playfield = world.Playfield, Position = attacker.Position, Attackable = true
        };
        npc.Stats.Set(CharacterStat.MaxHealth, 5000);
        npc.Stats.Set(CharacterStat.Health, 500);
        npc.Stats.Set(CharacterStat.HealDelta, 200);
        npc.Stats.Set(CharacterStat.Stamina, 900);
        world.Registry.Register(npc);
        attacker.Stats.Set(CharacterStat.Health, 1000);
        var weapon = new CharacterWeapon();
        attacker.SetWeapon(WeaponSlot.MainHand, weapon);
        attacker.SetFightingTarget(npc.Identity);
        for (int swing = 0; swing < 3; swing++)
        {
            int checkedBefore = npc.EvasionChecks;
            weapon.ResetAttack();
            Assert.IsTrue(weapon.Tick(weapon.AttackSpeed));
            Assert.IsGreaterThan(checkedBefore, npc.EvasionChecks);
            npc.Tick(2);
            Assert.IsTrue(npc.IsInCombat);
            Assert.AreEqual(500, Hp(npc));
        }
        attacker.LeaveCombat();
        npc.Tick(2);
        Assert.IsGreaterThan(500, Hp(npc));
    }
}
