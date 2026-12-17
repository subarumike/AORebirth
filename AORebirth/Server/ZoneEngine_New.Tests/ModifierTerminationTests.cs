namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;

[TestClass]
public sealed class ModifierTerminationTests
{
    const int Wolf = 31556, MorphBuffRemoval = 273292;

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void WolfClearsItsContributionBeforeCastingMorphBuffRemoval(bool cancel)
    {
        var start = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var catalog = new ObservedCatalog();
        var items = new ItemBuilder(catalog, new StubLogger());
        using var world = new TriggerTestWorld(items: items, data: RequirementMaskTests.Data,
            templates: RequirementMaskTests.Catalog);
        var actor = world.First;
        actor.Stats.Set(CharacterStat.MaxNCU, 100);
        actor.Stats.Set(CharacterStat.Health, 100);
        actor.Stats.Set(CharacterStat.Level, 100);
        actor.Stats.Set(CharacterStat.RunSpeed, 250);
        actor.RebaseStats();
        int speed = actor.Stats.Get(CharacterStat.RunSpeed);
        var sent = world.FirstSession.Sent;
        int Clears() => sent.OfType<BuffMessage>().Count(m => m.Action == 0 && m.NanoProgram.Instance == Wolf);

        // Observe the start of the real child cast, before its own effects or a later queue drain.
        var atChild = new List<(bool Active, int Ncu, int Speed, int Clears)>();
        catalog.OnChildLookup = () => atChild.Add((actor.TryGetBuff(Wolf, out _), actor.UsedNcu,
            actor.Stats.Get(CharacterStat.RunSpeed), Clears()));
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(actor, actor, Wolf, items, new StubInventoryRepository(), start));
        world.PublishPendingStats(actor);
        var wolf = actor.Buffs.Single(b => b.Id == Wolf);
        Assert.AreEqual(start.AddHours(1), wolf.ExpiresAtUtc);
        var end = wolf.TerminateSpells.Single();
        Assert.IsTrue(end.Is(FunctionType.CastNano));
        Assert.IsTrue(end.TryReadInt(0, out int child));
        Assert.AreEqual(MorphBuffRemoval, child);
        Assert.AreEqual(48, actor.UsedNcu);
        Assert.AreEqual(speed + 390, actor.Stats.Get(CharacterStat.RunSpeed));
        Assert.AreEqual(0, atChild.Count);
        Assert.AreEqual(0, Clears());

        if (cancel)
            Assert.AreEqual(BuffRemovalOutcome.Removed, NanoRuntime.TryCancelBuff(actor, Wolf));
        else
            NanoRuntime.Tick(actor, wolf.ExpiresAtUtc);

        Assert.AreEqual((false, 0, speed, 1), atChild.Single());
        var clear = sent.OfType<BuffMessage>().Single(m => m.Action == 0 && m.NanoProgram.Instance == Wolf);
        var cast = sent.OfType<CastNanoSpellMessage>().Single(m => m.NanoId == MorphBuffRemoval);
        Assert.IsTrue(sent.IndexOf(clear) < sent.IndexOf(cast));
        NanoRuntime.Tick(actor, wolf.ExpiresAtUtc.AddSeconds(1));
        world.PublishPendingStats(actor);
        Assert.AreEqual(speed, actor.Stats.Get(CharacterStat.RunSpeed));
        Assert.AreEqual(1, atChild.Count);
        Assert.AreEqual(1, Clears());
    }

    sealed class ObservedCatalog : IItemTemplateCatalog
    {
        public Action? OnChildLookup { get; set; }

        public bool TryGet(int aoid, out ItemTemplate template)
        {
            if (aoid == MorphBuffRemoval)
                OnChildLookup?.Invoke();
            return RequirementMaskTests.Catalog.TryGet(aoid, out template);
        }

        public ItemTemplate Require(int aoid) => RequirementMaskTests.Catalog.Require(aoid);
    }
}
