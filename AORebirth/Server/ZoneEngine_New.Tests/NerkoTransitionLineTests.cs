namespace ZoneEngine_New.Tests;

using System.Linq;
using AORebirth.Core.GameData;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.WorldSimulation;

[TestClass]
public sealed class NerkoTransitionLineTests
{
    [TestMethod]
    [DataRow(6017, 1, 100.148865f, 110.949921f)]
    [DataRow(6015, 1, 97.764008f, 42.993439f)]
    [DataRow(6061, 1, 161.744507f, 201.585205f)]
    [DataRow(152, 38, 242.300690f, 191.764694f)]
    public void ProxyArrivalClearsTheAuthoredLine(int field, int line, float x, float z)
    {
        var data = RequirementMaskTests.Data;
        var destinations = new DestinationsCatalog();
        destinations.ConfigureRoot(data.RootPath);
        Assert.IsTrue(PortalDoorLandingResolver.TryResolveMidpointLanding(
            destinations, field, (byte)line, out var landing, out _, data.GetPlayfieldMetaData(field)));
        Assert.AreEqual(x, landing.xf, 0.001f);
        Assert.AreEqual(z, landing.zf, 0.001f);
    }

    [TestMethod]
    [DataRow(6010, 15, 3122.5f, 826f)]
    [DataRow(5002, 16, 3138.5f, 810.5f)]
    [DataRow(5001, 17, 3153.5f, 826f)]
    public void WalkInDoorUsesDestinationClearanceWithoutCopyingTangentialDrift(
        int source, int line, float x, float z)
    {
        var data = RequirementMaskTests.Data;
        var destinations = new DestinationsCatalog();
        destinations.ConfigureRoot(data.RootPath);
        var door = data.GetPlayfieldGeometry(source).Dynels!.Dynels.Single(d =>
            d.IdentityType == (int)IdentityType.Door && d.IdentityInstance == (unchecked((int)0xC0000000) | source));

        Assert.IsTrue(PortalDoorLandingResolver.TryReadPortal(door, out var route));
        Assert.AreEqual(PortalLandingKind.DestinationLine, route.Kind);
        Assert.AreEqual(655, route.PlayfieldId);
        Assert.AreEqual((line << 16) | 655, route.DestinationKey);
        Assert.IsTrue(PortalDoorLandingResolver.TryResolveLineLanding(
            destinations, route.PlayfieldId, route.DestinationIndex, out var landing, out _,
            data.GetPlayfieldMetaData(route.PlayfieldId)));
        Assert.AreEqual(x, landing.xf, 0.001f);
        Assert.AreEqual(z, landing.zf, 0.001f);
    }

    [TestMethod]
    public void UnconfiguredLinesAndSurfaceTeleportsKeepTheirDefaults()
    {
        var destinations = new DestinationsCatalog();
        destinations.Register(12, new()
        {
            [1] = new() { DestinationId = (1 << 16) | 12, EndX = 2 },
            [2] = new() { DestinationId = (2 << 16) | 12, EndX = 2 }
        });
        var metadata = new PlayfieldMetaData { PlayfieldId = 12, DestinationLineClearances = new() { [1] = 1.5f } };
        Assert.IsTrue(PortalDoorLandingResolver.TryResolveMidpointLanding(
            destinations, 12, 1, out var surface, out _));
        Assert.AreEqual(0f, surface.zf);
        Assert.IsTrue(PortalDoorLandingResolver.TryResolveMidpointLanding(
            destinations, 12, 2, out var proxy, out _, metadata));
        Assert.AreEqual(0f, proxy.zf);
        Assert.IsTrue(PortalDoorLandingResolver.TryResolveLineLanding(
            destinations, 12, 2, out var line, out _, metadata));
        Assert.AreEqual(4f, line.zf);
    }

    [TestMethod]
    public void ConfiguredLineRejectsDifferentDestinationResource()
    {
        var destinations = new DestinationsCatalog();
        destinations.Register(12, new() { [1] = new() { DestinationId = (1 << 16) | 13, EndX = 2 } });
        var metadata = new PlayfieldMetaData { PlayfieldId = 12, DestinationLineClearances = new() { [1] = 1.5f } };
        Assert.IsFalse(PortalDoorLandingResolver.TryResolveMidpointLanding(
            destinations, 12, 1, out _, out _, metadata));
    }
}
