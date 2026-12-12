namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

using AODB.Common.RDBObjects;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using SmokeLounge.AOtomation.Messaging.GameData;

using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.WorldSimulation;

using AodbEventType = AODB.Common.Enums.EventType;
using AodbFunction = AODB.Common.Enums.FunctionType;
using AodbFunctionOperator = AODB.Common.Enums.FunctionOperator;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed class ExitSlotPortalTests
{
    const int Model = 1234;
    const int SourceDoor = unchecked((int)0xC00004D2);
    const int TargetDoor = unchecked((int)0xC00904D2);
    const int Slot = 4;

    [TestMethod]
    public void ReadsTheAuthoredSixWordWalkInProxy()
    {
        PlayfieldDynel source = Placement(IdentityType.Door, SourceDoor, x: 10f);
        SetOnEnterProxy(source, Slot);

        Assert.IsTrue(PortalDoorLandingResolver.TryReadPortal(source, out PortalDestination destination));
        Assert.AreEqual(PortalLandingKind.ExitSlot, destination.Kind);
        Assert.AreEqual(Model, destination.PlayfieldId);
        Assert.AreEqual(Slot, destination.ExitSlot);
        Assert.AreEqual(0, destination.DoorInstance);
        Assert.AreEqual(PortalDoorLandingResolver.ExitDoorClearance, destination.DoorClearance);
        Assert.IsFalse(destination.RecordsReturn);
    }

    [TestMethod]
    public void RejectsOtherProxyShapesAsExitSlots()
    {
        Assert.IsFalse(PortalDoorLandingResolver.TryParseExitSlotDestination(
            new[] { 51100, Model, 0, 0, 100002 }, out _));
        Assert.IsFalse(PortalDoorLandingResolver.TryParseExitSlotDestination(
            new[] { 51100, Model, 0, 0, 100002, Slot, 0 }, out _));
        Assert.IsFalse(PortalDoorLandingResolver.TryParseExitSlotDestination(
            new[] { 51105, Model, 0, 0, 100002, Slot }, out _));
        Assert.IsFalse(PortalDoorLandingResolver.TryParseExitSlotDestination(
            new[] { 51100, Model, 1, 0, 100002, Slot }, out _));
        Assert.IsFalse(PortalDoorLandingResolver.TryParseExitSlotDestination(
            new[] { 51100, Model, 0, 1, 100002, Slot }, out _));
        Assert.IsFalse(PortalDoorLandingResolver.TryParseExitSlotDestination(
            new[] { 51100, Model, 0, 0, 100001, Slot }, out _));
        Assert.IsFalse(PortalDoorLandingResolver.TryParseExitSlotDestination(
            new object[] { 51100, Model, 0, 0, 100002, "4" }, out _));
    }

    [TestMethod]
    public void TeleportProxy2DoesNotUseTheExitSlotFormat()
    {
        PlayfieldDynel source = Placement(IdentityType.Door, SourceDoor, x: 10f);
        SetOnEnterProxy(source, Slot, AodbFunction.TeleportProxy2);

        Assert.IsFalse(PortalDoorLandingResolver.TryReadPortal(source, out _));
    }

    [TestMethod]
    public void FindsTheTypedDoorEvenWhenATerminalSharesItsSlotAndInstance()
    {
        PlayfieldGeometryData geometry = Geometry(
            Placement(IdentityType.Terminal, TargetDoor, x: 20f, slot: Slot),
            Placement(IdentityType.Door, TargetDoor, x: 40f, slot: Slot));

        Assert.IsTrue(PortalDoorLandingResolver.TryResolveExitSlotLanding(
            geometry, Slot, PortalDoorLandingResolver.ExitDoorClearance,
            out int instance, out var landing, out var heading, out string? failure), failure);
        Assert.AreEqual(TargetDoor, instance);
        Assert.AreEqual(42.5f, landing.xf, 0.0001f);
        Assert.AreEqual(2f, landing.yf, 0.0001f);
        Assert.AreEqual(10f, landing.zf, 0.0001f);
        Assert.AreEqual(0.70710677f, heading.yf, 0.0001f);
        Assert.AreEqual(0.70710677f, heading.wf, 0.0001f);
    }

    [TestMethod]
    public void RejectsMissingDuplicateAndInvalidLandingDoors()
    {
        AssertUnresolved(Geometry(Placement(IdentityType.Terminal, TargetDoor, x: 20f, slot: Slot)),
            Slot, "no destination door");
        AssertUnresolved(Geometry(
            Placement(IdentityType.Door, SourceDoor, x: 20f, slot: Slot),
            Placement(IdentityType.Door, TargetDoor, x: 40f, slot: Slot)),
            Slot, "multiple destination doors");
        AssertUnresolved(Geometry(Placement(IdentityType.Door, TargetDoor, x: float.NaN, slot: Slot)),
            Slot, "invalid landing pose");
        AssertUnresolved(Geometry(Placement(IdentityType.Door, TargetDoor, x: 40f, slot: Slot)),
            0, "exit slot must be positive");
    }

    [TestMethod]
    [DataRow(Slot, true)]
    [DataRow(0, false)]
    public void SameModelWalkInUsesTheBakedLandingAndRejectsInvalidSlots(int slot, bool expectedCrossing)
    {
        PlayfieldDynel source = Placement(IdentityType.Door, SourceDoor, x: 10f);
        SetOnEnterProxy(source, slot);
        var gameData = new StubGameData(new HashItemCatalog(new(), new()))
        {
            ConfiguredExitProxyDoorInstances = []
        };
        using var world = PlayfieldWorldSimulation.Create(Model,
            Geometry(source, Placement(IdentityType.Door, TargetDoor, x: 40f, slot: Slot)),
            null, DestinationsCatalog.Instance, gameData, new StubLogger());

        bool crossed = world.TryResolveZoneCrossing(0f, 10f, new Vector3(10f, 2f, 10f),
            new HashSet<int>(), new ProxyReturn { PlayfieldId = Model, DoorInstance = TargetDoor },
            out ZoneCrossing crossing);

        Assert.AreEqual(expectedCrossing, crossed);
        if (expectedCrossing)
        {
            Assert.AreEqual(Model, crossing.DestPlayfieldId);
            Assert.AreEqual(PortalLandingKind.ExitSlot, crossing.Trigger.LandingKind);
            Assert.AreEqual(TargetDoor, crossing.Trigger.DestDoorInstance);
            Assert.AreEqual(42.5f, crossing.Landing.xf, 0.0001f);
            Assert.IsNotNull(crossing.Heading);
            Assert.IsFalse(crossing.Trigger.RecordsReturn);
        }
    }

    static void AssertUnresolved(PlayfieldGeometryData geometry, int slot, string reason)
    {
        Assert.IsFalse(PortalDoorLandingResolver.TryResolveExitSlotLanding(
            geometry, slot, PortalDoorLandingResolver.ExitDoorClearance,
            out int instance, out _, out _, out string? failure));
        Assert.AreEqual(0, instance);
        Assert.IsNotNull(failure);
        StringAssert.Contains(failure, reason);
    }

    static PlayfieldGeometryData Geometry(params PlayfieldDynel[] placements) => new()
    {
        Dynels = new PlayfieldDynels { Dynels = [.. placements] }
    };

    static void SetOnEnterProxy(PlayfieldDynel source, int slot, AodbFunction function = AodbFunction.TeleportProxy)
    {
        var events = new global::Modifier();
        events.Modifiers[function] =
        [
            new Dictionary<AodbFunctionOperator, object>
            {
                [AodbFunctionOperator.Arg1] = new[] { 51100, Model, 0, 0, 100002, slot }
            }
        ];
        source.Modifiers[AodbEventType.OnEnter] = events;
    }

    static PlayfieldDynel Placement(IdentityType type, int instance, float x, int? slot = null)
    {
        byte[] blob = [];
        if (slot.HasValue)
        {
            // Minimal encoding-1009 HLOB with one applied-stat pair.
            int[] words = [102, 103, 1009, 1, 15, 24, 2 * 1009, (int)CharacterStat.ExitInstance, slot.Value, 0];
            blob = new byte[words.Length * sizeof(int)];
            for (int i = 0; i < words.Length; i++)
                BinaryPrimitives.WriteInt32BigEndian(blob.AsSpan(i * sizeof(int)), words[i]);
        }

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(1);
            writer.Write(64 + blob.Length);
            writer.Write((int)type);
            writer.Write(instance);
            writer.Write(1);
            writer.Write(0);
            writer.Write(0);
            writer.Write(Model);
            writer.Write(x);
            writer.Write(2f);
            writer.Write(10f);
            writer.Write(0.70710677f);
            writer.Write(0f);
            writer.Write(0.70710677f);
            writer.Write(0f);
            writer.Write(0);
            writer.Write(1);
            writer.Write(blob.Length);
            writer.Write(blob);
        }

        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var dynels = new PlayfieldDynels();
        dynels.Deserialize(reader);
        return dynels.Dynels[0];
    }
}
