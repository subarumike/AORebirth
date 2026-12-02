namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Playfield;
using Fixture = QuestDungeonDestinationTests.Fixture;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
[DoNotParallelize]
public sealed class MissionDungeonReconnectLocationTests
{
    [TestMethod]
    public void ReconstructingTheStoredDungeonRetainsASupportedPositionOnALowerFloor()
    {
        using var fixture = new Fixture { TestSeed = 134200257, TestMultiFloorProfile = true };
        fixture.Offer.Quality = 60;
        Assert.IsNull(fixture.Accept());
        var parameters = fixture.Parameters();
        int playfield = parameters.DungeonPlayfield;
        string quest = fixture.Store.Generated!.QuestId;
        var first = fixture.Service.ResolveLogin(playfield);
        using var firstAdmission = first.Admission;
        var original = (QuestDungeonPlayfield)first.Playfield;

        Vector3 saved = original.Layout.FloorTransitions.SelectMany(link => new[] { link.From.Position, link.To.Position })
            .Select(point => new Vector3(point.X, point.Y, point.Z))
            .First(point => Math.Abs(point.y - original.Layout.Spawn.y) >= 32 && original.TrySnapFeetToFloor(point, out _));
        Assert.IsTrue(original.TrySnapFeetToFloor(saved, out Vector3 supported));
        Assert.IsTrue(fixture.Manager.TryReleaseQuestDungeon(playfield, quest));

        var restored = fixture.Service.ResolveLogin(playfield, supported);
        using var restoredAdmission = restored.Admission;
        var rebuilt = (QuestDungeonPlayfield)restored.Playfield;
        Assert.AreNotSame(original, rebuilt);
        Assert.IsNull(restored.Position, "The authenticated snapshot should stand on a supported reconstructed floor.");
        Assert.IsTrue(rebuilt.TrySnapFeetToFloor(supported, out Vector3 rebuiltFloor));
        Assert.AreEqual((supported.xf, supported.yf, supported.zf), (rebuiltFloor.xf, rebuiltFloor.yf, rebuiltFloor.zf));

        var unsupported = new Vector3(-1000, supported.y, -1000);
        Assert.IsFalse(rebuilt.TrySnapFeetToFloor(unsupported, out _));
        Assert.IsNull(fixture.Service.ResolveLogin(playfield, unsupported).Position,
            "The active dungeon retains the existing warm-login semantics for saved positions.");
        Assert.IsTrue(fixture.Manager.TryReleaseQuestDungeon(playfield, quest));

        var fallback = fixture.Service.ResolveLogin(playfield, unsupported);
        using var fallbackAdmission = fallback.Admission;
        Assert.IsNotNull(fallback.Position);
        Vector3 entrance = ((QuestDungeonPlayfield)fallback.Playfield).Layout.Spawn;
        Assert.AreEqual((entrance.xf, entrance.yf, entrance.zf), (fallback.Position.xf, fallback.Position.yf, fallback.Position.zf));
    }
}
