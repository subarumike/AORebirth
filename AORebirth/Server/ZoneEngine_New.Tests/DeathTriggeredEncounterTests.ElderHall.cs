namespace ZoneEngine_New.Tests;

using System;
using System.Linq;

using AORebirth.World.Contracts;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.NpcScripts;

public sealed partial class DeathTriggeredEncounterTests
{
    [TestMethod]
    [DataRow(209, 0)]
    [DataRow(220, 3)]
    public void ElderHallCombatDeathsPublishOnePrivateChainAndFilterAwakening(int secondLevel, int secondFamily)
    {
        using var raid = new Encounter(6015, RaidPlayfieldIds.Create(6015, 0));
        using var other = new Encounter(6015, RaidPlayfieldIds.Create(6015, 1));
        raid.World.First.Stats.Set(CharacterStat.Level, 210);
        raid.World.First.Stats.Set(CharacterStat.NPCFamily, 0);
        raid.World.Second.Stats.Set(CharacterStat.Level, secondLevel);
        raid.World.Second.Stats.Set(CharacterStat.NPCFamily, secondFamily);

        void Advance(int milliseconds) => raid.Advance(TimeSpan.FromMilliseconds(milliseconds), deathOnly: true);
        void CheckEffects(int locks, int visuals, int awakenings = 0)
        {
            AssertElderEffects(raid.World.FirstSession, raid.World.First, locks, visuals, awakenings);
            AssertElderEffects(raid.World.SecondSession, raid.World.Second, locks, visuals, 0);
        }

        var spirit = raid.Spawn("XRSI");
        raid.PlaceObservers(spirit);
        AssertElderProfile(spirit, "Xan Spirit of Redemption", 250, 217022, 160_000);
        Assert.IsFalse(raid.Spawns.HasCompletedExit("XRSI"));
        raid.Kill(spirit);
        spirit.OnDeath(raid.World.First);
        Assert.IsTrue(raid.Spawns.HasCompletedExit("XRSI"));
        Advance(99);
        CheckEffects(0, 0);
        Advance(1);
        CheckEffects(1, 0);
        Advance(3899);
        CheckEffects(1, 0);
        Advance(1);
        CheckEffects(1, 1);
        Advance(999);
        foreach (string hash in new[] { "XABO", "GCCV", "TESN", "NOUS", "URMU" })
            Assert.HasCount(0, raid.Children(hash), hash);
        Advance(1);

        NpcCharacter Child(string hash, string name, int level, int model, int health)
        {
            var npc = raid.Children(hash).Single();
            Assert.AreEqual(SpawnSource.DeathEvent, npc.SpawnSource);
            AssertElderProfile(npc, name, level, model, health);
            return npc;
        }

        var boss = Child("XABO", "Deranged Xan", 300, 280161, 4_200_000);
        var left = Child("GCCV", "Left Hand of Insanity", 300, 208760, 4_200_000);
        var right = Child("TESN", "Right Hand of Madness", 300, 214121, 2_800_000);
        Child("NOUS", "Redeemed Munching Leet", 1, 40059, 25);
        Child("URMU", "Unredeemed Munching Leet", 1, 40059, 25);
        // The trigger fixture exposes the native coordinates without floor projection.
        AssertPosition(boss, 100, 35, 90);
        Assert.IsTrue(boss.TryGetBuff(281089, out _));
        Assert.IsTrue(right.TryGetBuff(281091, out _));
        Assert.IsTrue(right.Equipment.Content.Values.Any(item => item.LowId == 234643));
        AssertWeapon(left, "JMYN", 0, 281361, 281362);
        AssertWeapon(left, "JFOV", 2, 281367, 281368);
        AssertWeapon(right, "FEGR", 1, 281373, 281374);

        static void AssertWeapon(NpcCharacter npc, string tag, int slot, int low, int high)
        {
            var weapon = npc.Weapons.Values.Single(w => w.SawTagName == tag);
            Assert.AreEqual(slot, weapon.WireSlot);
            Assert.AreEqual(low, weapon.Item!.LowId);
            Assert.AreEqual(high, weapon.Item.HighId);
        }
        Assert.AreEqual(110d, left.Position.x, 0.001);
        Assert.AreEqual(90d, right.Position.x, 0.001);
        Assert.AreEqual(65d, left.Position.z, 0.001);
        Assert.AreEqual(65d, right.Position.z, 0.001);

        // Exercise one attack order without requiring that order for activation.
        raid.Kill(left);
        Assert.IsTrue(raid.Spawns.HasCompletedExit("GCCV"));
        Advance(9);
        Assert.HasCount(0, raid.Children("XAFR"));
        Advance(1);
        Child("XAFR", "Xan Fear Leet", 1, 17655, 20);
        Advance(89);
        CheckEffects(1, 1);
        Advance(1);
        CheckEffects(2, 1);
        raid.Kill(right);
        Assert.IsTrue(raid.Spawns.HasCompletedExit("TESN"));
        Advance(99);
        CheckEffects(2, 1);
        Advance(1);
        CheckEffects(3, 1);
        Assert.HasCount(0, raid.Exits);
        Assert.IsFalse(raid.Spawns.HasCompletedExit("XABO"));

        raid.Kill(boss);
        boss.OnDeath(raid.World.First);
        Assert.IsTrue(raid.Spawns.HasCompletedExit("XABO"));
        Assert.HasCount(1, raid.CorpsesOf(boss));
        WorldItem exit = raid.Exits.Single();
        Assert.AreEqual(280857, exit.LowId);
        Assert.AreEqual(280857, exit.HighId);
        AssertPosition(exit, 100, 31, 33);
        ItemSpell use = exit.Template.SpellList[AORebirth.Enums.EventType.OnUse].Single();
        Assert.IsTrue(use.Is(AORebirth.Enums.FunctionType.Teleport));
        int[] expected = [428, 312, 341, 6013];
        Assert.AreEqual(expected.Length, use.ArgumentCount);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.IsTrue(use.TryReadInt(i, out int value));
            Assert.AreEqual(expected[i], value);
        }

        Advance(99);
        CheckEffects(3, 1);
        Advance(1);
        CheckEffects(4, 1, 1);
        Advance(1899);
        CheckEffects(4, 1, 1);
        Advance(1);
        CheckEffects(4, 2, 1);
        Advance(7999);
        Assert.HasCount(0, raid.Children("AAXA"));
        Advance(1);
        var successor = Child("AAXA", "Awakened Xan", 300, 280161, 173_334);
        Assert.AreNotEqual(boss.Identity, successor.Identity);
        AssertPosition(successor, 100, 33, 90);
        Assert.IsFalse(successor.Attackable);
        var scripts = new NpcScriptCatalog(Data, new StubLogger());
        Assert.IsTrue(scripts.TryAttach(successor, 6015, null, null));
        Assert.IsNotNull(successor.Brain);
        var ops = successor.Scripts!.Program.Ops;
        Assert.AreEqual(6, ops.Count(op => op.Code == ScriptOpCode.InstanceShout));
        Assert.AreEqual(5, ops.Single(op => op.Code == ScriptOpCode.MoveTo).C);
        Assert.AreEqual(1, ops.Count(op => op.Code == ScriptOpCode.Despawn));
        Advance(10000);
        Assert.HasCount(0, raid.Children("AWXA"));
        Assert.AreSame(successor, raid.Children("AAXA").Single());
        Assert.AreSame(exit, raid.Exits.Single());
        CheckEffects(4, 2, 1);

        other.Advance(TimeSpan.FromMinutes(1), deathOnly: true);
        Assert.HasCount(0, other.Exits);
        Assert.HasCount(0, other.Children("XABO"));
        Assert.HasCount(0, other.Children("AAXA"));
        Assert.IsFalse(other.Spawns.HasCompletedExit("XABO"));
        AssertElderEffects(other.World.FirstSession, other.World.First, 0, 0, 0);
    }

    [TestMethod]
    [DataRow(281073, 0, "9CZW", 102, 35, 90)]
    [DataRow(281073, 1, "9CZW", 98, 35, 90)]
    [DataRow(281090, 0, "HLCG", 1, 1, 1)]
    public void ElderHallProcSummonsRespectNativePlacement(int id, int index, string hash, int x, int y, int z)
    {
        using var raid = new Encounter(6015, RaidPlayfieldIds.Create(6015, 0));
        var target = raid.World.First;
        var field = raid.World.Playfield;
        target.Position = new(100, 35, 90);
        var nano = Templates.Require(id);
        var row = nano.SpellList[AORebirth.Enums.EventType.OnUse]
            .Where(effect => effect.Is(AORebirth.Enums.FunctionType.SpawnMonster2)).ElementAt(index);
        Assert.IsTrue(row.UseTargetSummonPlacement);
        // Invoke just the selected native action. The choice of branch belongs to the proc interpreter.
        raid.World.OnTick(() =>
        {
            Assert.IsTrue(ItemUseFunctions.TryExecute(id, target, target, row,
                field.GetRequiredService<IInventoryRepository>(), field.GetRequiredService<IItemBuilder>()));
        });
        var adds = raid.World.Registry.Dynels().OfType<NpcCharacter>().Where(a => a.SpawnHash == hash).ToArray();
        Assert.IsTrue(adds.Length > 0);
        foreach (var add in adds)
        {
            AssertPosition(add, x, y, z);
            Assert.AreEqual(hash == "HLCG", add.ExpiresAtUtc.HasValue);
        }
    }

    [TestMethod]
    public void ElderHallPendingFieldsRejectAReusedIdentity()
    {
        using var raid = new Encounter(6015, RaidPlayfieldIds.Create(6015, 0));
        var departed = raid.World.Second;
        var oldSession = raid.World.SecondSession;
        raid.Kill(raid.Spawn("XRSI"));
        raid.RemovePlayer(departed);
        var replacement = raid.World.AddPlayer(departed.Identity.Instance);
        replacement.Stats.Set(CharacterStat.Level, 220);
        raid.Advance(TimeSpan.FromSeconds(4), deathOnly: true);
        AssertElderEffects(raid.World.FirstSession, raid.World.First, 1, 1, 0);
        AssertElderEffects(oldSession, departed, 0, 0, 0);
        AssertElderEffects((RecordingZoneSession)replacement.Session!, replacement, 0, 0, 0);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ElderHallPendingFieldsDoNotFollowALinkDeadPlayerIntoANewSession(bool reconnect)
    {
        using var raid = new Encounter(6015, RaidPlayfieldIds.Create(6015, 0));
        var player = raid.World.Second;
        var original = raid.World.SecondSession;
        raid.Kill(raid.Spawn("XRSI"));
        raid.Advance(TimeSpan.FromMilliseconds(99), deathOnly: true);
        player.EnterLinkDead(TimeSpan.FromMinutes(1));
        original.UnbindPlayer();
        RecordingZoneSession? replacement = null;
        if (reconnect)
        {
            replacement = new RecordingZoneSession { State = SessionState.InPlay };
            player.EnterOnline(replacement);
        }

        Assert.IsTrue(raid.World.Registry.TryGet(player.Identity, out var registered));
        Assert.AreSame(player, registered);
        Assert.AreSame(replacement, player.Session);
        raid.Advance(TimeSpan.FromMilliseconds(3901), deathOnly: true);
        AssertElderEffects(raid.World.FirstSession, raid.World.First, 1, 1, 0);
        AssertElderEffects(original, player, 0, 0, 0);
        if (replacement != null)
            AssertElderEffects(replacement, player, 0, 0, 0);
        raid.Advance(TimeSpan.FromSeconds(1), deathOnly: true);
        Assert.HasCount(1, raid.Children("XABO"));
    }

    [TestMethod]
    public void ElderHallShutdownCancelsPendingActivationAndClearsCompletion()
    {
        using var raid = new Encounter(6015, RaidPlayfieldIds.Create(6015, 0));
        raid.Kill(raid.Spawn("XRSI"));
        Assert.IsTrue(raid.Spawns.HasCompletedExit("XRSI"));
        raid.Shutdown();
        Assert.IsFalse(raid.Spawns.HasCompletedExit("XRSI"));
        Assert.AreEqual(0, raid.PendingEquipmentDeathSpawns);
        raid.Advance(TimeSpan.FromSeconds(10), deathOnly: true);
        Assert.HasCount(0, raid.Children("XABO"));
        Assert.HasCount(0, raid.Exits);
        AssertElderEffects(raid.World.FirstSession, raid.World.First, 0, 0, 0);
    }

    static void AssertElderProfile(NpcCharacter npc, string name, int level, int model, int health)
    {
        Assert.AreEqual(name, npc.Name);
        Assert.AreEqual(level, npc.Stats.GetOrZero(CharacterStat.Level));
        Assert.AreEqual(model, npc.Stats.GetOrZero(CharacterStat.MonsterData));
        var info = (CharacterInfoPacket)npc.BuildInfoPacket().Info;
        Assert.AreEqual(health, info.Health, name);
        Assert.AreEqual(health, info.MaxHealth, name);
    }

    static void AssertElderEffects(RecordingZoneSession session, Player recipient, int locks, int visuals, int awakenings)
    {
        var casts = session.Sent.OfType<CastNanoSpellMessage>().ToArray();
        int Received(int id) => casts.Count(m => m.Target == recipient.Identity && m.Caster == recipient.Identity && m.NanoId == id);
        Assert.AreEqual(locks, Received(281064), "Touched by the Ancient");
        Assert.AreEqual(visuals, Received(281026), "Seismic Activity");
        Assert.AreEqual(awakenings, Received(281334), "The Awakening");
        Assert.AreEqual(Math.Min(locks, 1), recipient.Buffs.Count(b => b.Id == 281064));
        Assert.AreEqual(awakenings, recipient.Buffs.Count(b => b.Id == 281334));
        Assert.IsFalse(recipient.Inventory.EnumerateHeldItems().Any(i =>
            i.LowId is 281277 or 279328 || i.HighId is 281277 or 279328));
        Assert.IsFalse(casts.Any(m => m.NanoId == 281275), "The unresolved reward program must stay disabled.");
    }
}
