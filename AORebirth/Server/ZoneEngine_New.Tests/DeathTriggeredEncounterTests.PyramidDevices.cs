namespace ZoneEngine_New.Tests;

using System;
using System.Linq;

using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Teams;

public sealed partial class DeathTriggeredEncounterTests
{
    [TestMethod]
    [DataRow(302836, "EVVT", 302834, 93, 6, 35)]
    [DataRow(302884, "EYVX", 302883, 220, 18, 25)]
    [DataRow(302827, "EGVT", 302830, 333, 6, 340)]
    [DataRow(302828, "EYVT", 302831, 65, 3, 294)]
    public void PyramidOfHomeEnergyVortexChecksNativeChainRaidCombatAndLifetime(
        int holderId, string hash, int deviceId, int x, int y, int z)
    {
        Assert.IsTrue(Templates.TryGet(holderId, out var holder));
        var spawn = holder.SpellList[EventType.OnTerminate].Single();
        Assert.AreEqual(new NpcDeathSummon(holderId, DeviceId: deviceId), spawn.DeathSummon);
        Assert.IsTrue(ItemUseFunctions.IsWorldItemSpawn(spawn));
        Assert.AreEqual((int)ItemTarget.Wearer, spawn.Target);
        Assert.IsTrue(spawn.TryReadString(0, out string tag));
        Assert.AreEqual(hash, tag);
        Assert.IsTrue(spawn.TryReadInt(1, out int quality));
        Assert.AreEqual(1, quality);
        Assert.IsTrue(spawn.TryReadInt(3, out int seconds));
        Assert.AreEqual(14_400, seconds);
        Assert.IsTrue(Data.TryGetHashInstance(tag, out var instance));
        Assert.AreEqual(deviceId, instance.TemplateIds.Single());

        var teams = new TeamService(dispatchOnOwner: (_, action) => action());
        using var encounter = new Encounter(8020, teams: teams);
        var world = encounter.World;
        if (holderId == 302836)
            KillPyramidDaemon(encounter);
        else
        {
            // Soldier placement hashes remain unverified. Exercise their actual terminal hashes
            // without binding a soldier to a placement or inventing a death trigger.
            world.First.Position = world.Second.Position = new(100, 5, 100);
            world.Locality.ActivatePlayerVisibility(world.First);
            world.Locality.ActivatePlayerVisibility(world.Second);
            encounter.Spawns.SpawnStaticInstance(instance, world.First.Position, level: quality,
                spawnSource: SpawnSource.DeathEvent, lifetime: TimeSpan.FromSeconds(seconds));
        }
        var device = encounter.Exits.Single();
        Assert.AreEqual(IdentityType.Terminal, device.Identity.Type);
        Assert.AreEqual(deviceId, device.LowId);
        Assert.AreEqual(deviceId, device.HighId);
        Assert.AreEqual(1, device.Quality);
        Assert.AreEqual(Identity.None, device.Owner);
        Assert.IsFalse(device.CanBePickedUpBy(world.First));
        Assert.IsTrue(world.Locality.IsVisibleTo(device, world.Second));
        var published = world.SecondSession.Sent.OfType<SimpleItemFullUpdateMessage>().Single(m => m.Identity == device.Identity);
        Assert.AreEqual(1_440_000u, published.Stats.Single(s => s.Value1 == CharacterStat.TimeExist).Value2);
        Assert.AreEqual((uint)deviceId, published.Stats.Single(s => s.Value1 == CharacterStat.StaticInstance).Value2);
        var gates = device.Template.Actions.Single(a => a.ActionType == (int)ActionType.ToUse).Requirements;
        Assert.HasCount(3, gates);
        Assert.AreEqual((int)CharacterStat.NumberOfFightingOpponents, gates[0].StatNumber);
        Assert.AreEqual((int)Operator.EqualTo, gates[0].Operator);
        Assert.AreEqual(0, gates[0].Value);
        Assert.AreEqual((int)Operator.MustBeInRaid, gates[1].Operator);
        Assert.AreEqual((int)Operator.And, gates[2].Operator);
        var move = device.Template.SpellList[EventType.OnUse].Single();
        Assert.IsTrue(move.Is(FunctionType.Teleport));
        Assert.AreEqual((int)ItemTarget.Wearer, move.Target);
        Assert.AreEqual(4, move.ArgumentCount);
        int[] expected = [x, y, z, 0];
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.IsTrue(move.TryReadInt(i, out int operand));
            Assert.AreEqual(expected[i], operand);
        }

        var first = world.First;
        var second = world.Second;
        teams.AttachPlayer(first);
        teams.AttachPlayer(second);
        Assert.IsFalse(device.TryUse(first), "Solo");
        teams.TryHandle(first, new CharacterActionMessage { Identity = first.Identity,
            Action = CharacterActionType.TeamRequestInvite, Target = second.Identity });
        teams.TryHandle(second, new CharacterActionMessage { Identity = second.Identity,
            Action = CharacterActionType.TeamRequestReply, Target = first.Identity, Parameter2 = 1 });
        Assert.IsTrue(teams.AreTeammates(first, second));
        Assert.IsFalse(device.TryUse(first), "Ordinary team");
        Assert.IsTrue(teams.ConvertToRaid(first));
        Assert.IsTrue(device.CanBeginUse(first));
        second.SetFightingTarget(first.Identity);
        Assert.AreEqual(1, first.Stats.GetOrZero(CharacterStat.NumberOfFightingOpponents));
        Assert.IsFalse(device.TryUse(first), "Fighting");
        Assert.IsFalse(device.ExecuteUse(first), "Revalidate on delayed completion");
        second.SetFightingTarget(Identity.None);
        Assert.IsFalse(world.FirstSession.Sent.OfType<N3TeleportMessage>().Any());

        Assert.IsTrue(device.TryUse(first));
        Assert.AreSame(world.Playfield, first.Playfield);
        AssertPosition(first, x, y, z);
        var message = world.FirstSession.Sent.OfType<N3TeleportMessage>().Single();
        Assert.AreEqual(Identity.None, message.ChangePlayfield);
        Assert.AreEqual(Identity.None, message.ChangePlayfield);
        Assert.AreEqual(Identity.None, message.Playfield2);
        Assert.HasCount(12, message.Payload);
        for (int i = 0; i < 3; i++)
            Assert.AreEqual((float)expected[i], System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(
                message.Payload.AsSpan(4 * i)));
        Assert.AreEqual((float)x, message.Destination.X);
        Assert.AreEqual((float)y, message.Destination.Y);
        Assert.AreEqual((float)z, message.Destination.Z);
        Assert.IsFalse(device.TryUse(first), "No replay from the distant landing");
        Assert.IsFalse(world.SecondSession.Sent.OfType<N3TeleportMessage>().Any());
        encounter.Advance(TimeSpan.FromSeconds(seconds) - TimeSpan.FromTicks(1));
        Assert.AreSame(device, encounter.Exits.Single());
        Assert.IsTrue(device.CanBeginUse(second));
        encounter.Advance(TimeSpan.FromTicks(1));
        Assert.HasCount(0, encounter.Exits);
        Assert.IsFalse(device.TryUse(second));
        Assert.IsFalse(device.ExecuteUse(second));
    }

    static void KillPyramidDaemon(Encounter encounter)
    {
        var world = encounter.World;
        var daemon = encounter.Spawn("THCY");
        AssertElderProfile(daemon, "The Cybernetic Daemon", 300, 214973, 2_333_334);
        Assert.IsTrue(daemon.TryGetBuff(302836, out _));
        daemon.Position = new(306.497101, 1.452962, 340.776459);
        encounter.PlaceObservers(daemon);
        Assert.HasCount(0, encounter.Exits);
        encounter.Kill(daemon, completeCorpse: false);
        Assert.HasCount(0, encounter.Exits);
        world.OnTick(() => daemon.Tick(Character.CorpseSwapDelayMilliseconds / 1000d));
        daemon.OnDeath(world.First);
        var device = encounter.Exits.Single();
        var corpse = encounter.CorpsesOf(daemon).Single();
        AssertPosition(device, corpse.Position.x, corpse.Position.y, corpse.Position.z);
        AssertPosition(device, 306.497101, 1.452962, 340.776459);
        var stream = world.FirstSession.Sent;
        var death = stream.OfType<CharacterActionMessage>().Single(m => m.Identity == daemon.Identity
            && m.Action == CharacterActionType.Death);
        var removal = stream.OfType<BuffMessage>().Single(m => m.Identity == daemon.Identity
            && m.Action == 0 && m.NanoProgram.Instance == 302836);
        var exit = stream.OfType<SimpleItemFullUpdateMessage>().Single(m => m.Identity == device.Identity);
        var body = stream.OfType<CorpseFullUpdateMessage>().Single(m => m.Identity == corpse.Identity);
        Assert.IsTrue(stream.IndexOf(death) < stream.IndexOf(removal) && stream.IndexOf(removal) < stream.IndexOf(exit)
            && stream.IndexOf(exit) < stream.IndexOf(body));
    }
}
