namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Reflection;

using AORebirth.Core.GameData;
using AORebirth.World.Contracts;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;

using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Teams;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed class NerkoTransitionTests
{
    [TestMethod]
    [DataRow(6017, false, 1)]
    [DataRow(6061, false, 1)]
    [DataRow(6015, true, 6015)]
    public void GatewayUsesLiveRosterAndPublishesSeparateModelAndInstance(int model, bool raid, int generator)
    {
        var metadata = RequirementMaskTests.Data.GetPlayfieldMetaData(model)!;
        Assert.IsTrue(metadata.IsValid(out string error), error);
        var policy = metadata.RaidInstance;
        var registry = new RaidPlayfieldRegistry(() => DateTime.UtcNow);
        var first = new TeamSnapshot(17, 301, [301, 302], raid);
        var second = new TeamSnapshot(20, 304, [304, 305], raid);
        Assert.IsFalse(registry.TryEnter(6013, 6013, model, policy, 301, null, out _));
        Assert.IsFalse(registry.TryEnter(6013, 6013, model, policy, 301, first with { IsRaid = !raid }, out _));
        Assert.IsFalse(registry.TryEnter(6013, 6013, model, policy, 304, first, out _));
        Assert.IsFalse(registry.TryEnter(655, 655, model, policy, 301, first, out _));
        Assert.IsTrue(registry.TryEnter(6013, 6013, model, policy, 301, first, out int instance));
        Assert.IsTrue(registry.TryEnter(6013, 6013, model, policy, 302, first, out int join));
        Assert.AreEqual(instance, join);
        Assert.IsTrue(registry.TryEnter(6013, 6013, model, policy, 304, second, out int other));
        Assert.AreNotEqual(instance, other);
        Assert.IsFalse(registry.CanTransfer(other, 6013, 6013, 301, first));
        Assert.IsFalse(registry.CanUseRaidExit(instance, model, 301), "Exit requires recorded arrival");
        registry.RecordArrival(instance, 301);
        Assert.AreEqual(raid, registry.CanUseRaidExit(instance, model, 301));
        Assert.IsFalse(registry.CanUseRaidExit(instance, model, 302));
        Assert.IsFalse(registry.CanUseRaidExit(other, model, 301));
        Assert.IsFalse(registry.CanUseRaidExit(instance, 6013, 301));
        Assert.IsFalse(registry.CanReenterSavedInstance(instance, 301), "An exit never permits reentry without the roster");
        Assert.IsTrue(registry.CanReenterSavedInstance(instance, 301, first));
        Assert.IsFalse(registry.CanReenterSavedInstance(instance, 301, second));
        using var world = Field(model, instance, metadata);
        var playfield = world.Playfield.CreatePlayfieldAnarchyFMessage(new() { X = 1, Y = 2, Z = 3 });
        Assert.AreEqual(instance, playfield.Identity.Instance);
        Assert.AreEqual(instance, playfield.PlayfieldId2.Instance);
        Assert.AreEqual(model, playfield.PlayfieldId1.Instance);
        Assert.AreEqual(IdentityType.PlayfieldDoor, playfield.PlayfieldId1.Type);
        Assert.AreEqual(2, playfield.Unknown3);
        Assert.AreEqual(-1, playfield.PlayfieldX);
        Assert.AreEqual(-1, playfield.PlayfieldZ);
        Assert.AreEqual(20, playfield.GeneratorPayload.Length);
        Assert.AreEqual(51069, BinaryPrimitives.ReadInt32BigEndian(playfield.GeneratorPayload));
        Assert.AreEqual(generator, BinaryPrimitives.ReadInt32BigEndian(playfield.GeneratorPayload.AsSpan(4)));
        var message = ZoneSession.BuildPortalTeleport(world.First, new(1, 2, 3), world.First.Rotation, world.Playfield,
            new(4, 5, 6), world.First.Rotation, PortalArrival.Line(65536 + model));
        Assert.AreEqual(playfield.PlayfieldId1, message.Playfield);
        Assert.AreEqual(playfield.PlayfieldId2, message.ChangePlayfield);
        Assert.AreEqual(4f, message.Destination.X);
        Assert.AreEqual(65536 + model, message.Playfield2.Instance);
        CollectionAssert.AreEqual(new byte[] { 63, 0, 0, 0, 0, 0, 0, 0 }, message.Payload);
        registry.ReleaseVacantTeam(instance);
        Assert.IsFalse(registry.CanUseRaidExit(instance, model, 301));
        Assert.IsFalse(registry.CanReenterSavedInstance(instance, 301, first));
        Assert.IsFalse(registry.CanTransfer(instance, 6013, 6013, 301, first));
        Assert.IsTrue(registry.TryEnter(6013, 6013, model, policy, 301, first, out int fresh));
        Assert.AreNotEqual(instance, fresh);
    }

    [TestMethod]
    [DataRow(6013, 100000, 100000)]
    [DataRow(655, 37182, 31311)]
    [DataRow(4697, 100000, 100000)]
    [DataRow(4364, 200000, 200000)]
    [DataRow(4328, -1, -1)]
    public void StaticTravelKeepsSourcePoseAndNativeTargetSeparateFromFloor(int model, int x, int z)
    {
        using var world = Field(model, model, RequirementMaskTests.Data.GetPlayfieldMetaData(model)!);
        var field = world.Playfield.CreatePlayfieldAnarchyFMessage(new() { X = 358, Y = 310.905f, Z = 411 });
        Assert.AreEqual(x, field.PlayfieldX);
        Assert.AreEqual(z, field.PlayfieldZ);
        Assert.AreEqual(IdentityType.Playfield1, field.PlayfieldId1.Type);
        Assert.AreEqual(model, field.PlayfieldId2.Instance);
        Vector3 native = new(358, 311, 411);
        foreach (var target in new[] { PortalArrival.At(native), PortalArrival.TeamReturn(native) })
        {
            var teleport = ZoneSession.BuildPortalTeleport(world.First, new(358, 310.905, 411), world.First.Rotation,
                world.Playfield, new(5, 6, 7), world.First.Rotation, target);
            Assert.AreEqual(field.PlayfieldId1, teleport.Playfield);
            Assert.AreEqual(target.Localizer, teleport.Playfield2);
            Assert.AreEqual(5f, teleport.Destination.X);
            Assert.AreEqual(311f, BinaryPrimitives.ReadSingleBigEndian(teleport.Payload.AsSpan(4)));
        }
    }

    static TriggerTestWorld Field(int model, int instance, PlayfieldMetaData metadata)
    {
        var world = new TriggerTestWorld(playfieldId: model, runtimeInstanceId: instance,
            data: RequirementMaskTests.Data, templates: RequirementMaskTests.Catalog, items: new StubItemBuilder());
        typeof(Playfield).GetField("<MetaData>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(world.Playfield, metadata);
        return world;
    }
}
