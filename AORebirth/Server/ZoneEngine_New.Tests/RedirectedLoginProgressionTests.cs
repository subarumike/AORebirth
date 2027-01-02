namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.MessageHandlers;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed class RedirectedLoginProgressionTests
{
    [TestMethod]
    public void RepositionedLoginPreservesTrainedResearchUnfinishedProgressAndActiveNanos()
    {
        var saved = new CharacterHydrationResult
        {
            Character = new CharacterRecord { Id = 111, Name = "Redirect", Playfield = 4582, HeadingW = 1 },
            TrainedPerkIds = [250, 2650, 2651, 2670, 2671, 2672, 2680, 2681],
            Research = [new ResearchProgressRecord(2682, 12345)],
            ActiveNanos = [new ActiveNanoRecord
            {
                NanoId = 90445, NanoInstance = 1, DurationCentiseconds = 6000,
                ExpiresAtUtcTicks = DateTime.UtcNow.AddSeconds(60).Ticks
            }],
            UploadedNanoIds = [90445]
        };

        var relocate = typeof(ZoneLoginHandler).GetMethod("WithLoginPosition", BindingFlags.Static | BindingFlags.NonPublic)!;
        var moved = (CharacterHydrationResult)relocate.Invoke(null, [saved, 630, new Vector3(101, 2, 103)])!;
        Assert.AreEqual(630, moved.Character.Playfield);
        Assert.AreEqual(saved.Character.Id, moved.Character.Id);
        CollectionAssert.AreEqual(saved.TrainedPerkIds.ToArray(), moved.TrainedPerkIds.ToArray());
        CollectionAssert.AreEqual(saved.Research.ToArray(), moved.Research.ToArray());
        CollectionAssert.AreEqual(saved.ActiveNanos.ToArray(), moved.ActiveNanos.ToArray());
        CollectionAssert.AreEqual(saved.UploadedNanoIds.ToArray(), moved.UploadedNanoIds.ToArray());
    }
}
