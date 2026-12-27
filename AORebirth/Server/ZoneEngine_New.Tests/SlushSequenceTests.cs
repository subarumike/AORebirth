namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Quests;

[TestClass]
public sealed class SlushSequenceTests
{
    [TestMethod]
    public void DeferredCreditOutlastsTheDeathAnimationWithoutForfeitingTheSwap()
    {
        var actor = new ZoneEngine_New.Core.Entities.NpcCharacter(new() { Instance = 501 }, new StubItemBuilder())
            { AwaitingObjectiveCredit = true, ObjectiveCreditDeferred = true };
        int swaps = 0;
        actor.Died += _ => swaps++;
        actor.OnDeath();
        actor.Tick(4);
        Assert.IsTrue(actor.IsDead);
        Assert.AreEqual(0, swaps);
        actor.ObjectiveCreditDeferred = false;
        actor.AwaitingObjectiveCredit = false;
        actor.Tick(0.05);
        actor.Tick(3);
        Assert.AreEqual(1, swaps);
    }

    [TestMethod]
    public void AStationaryRecipientCannotBePulledAgainByCasterMovement()
    {
        Assert.IsTrue(ZoneEngine_New.Core.Playfield.SpawnService.OutsidePullLanding(null, 20, 30, 2));
        Assert.IsFalse(ZoneEngine_New.Core.Playfield.SpawnService.OutsidePullLanding((20, 30), 20, 30, 2));
        Assert.IsFalse(ZoneEngine_New.Core.Playfield.SpawnService.OutsidePullLanding((20, 30), 22, 30, 2));
        Assert.IsTrue(ZoneEngine_New.Core.Playfield.SpawnService.OutsidePullLanding((20, 30), 20, 33, 2));
    }

    [TestMethod]
    public void PopulationUsesBothOriginalPlacementProgramsAndPortalsInOrder()
    {
        using var f = new QuestDungeonDestinationTests.Fixture();
        var root = f.Quests.InstanceFor(8070)!;
        Assert.AreEqual("H03B", root.Hash);
        var policy = f.GameData.GetPlayfieldMetaData(8070)!.RaidInstance!;
        Assert.IsTrue(policy.SoloOnly && policy.IsValid(8070));
        Assert.AreEqual(665, policy.ReturnPlayfield);
        var sequence = root.Instance!.Sequence!;
        var actors = sequence.Stages.SelectMany(s => s.Actors).OrderBy(a => a.Slot).ToArray();
        Assert.AreEqual(22, actors.Length);
        Assert.AreEqual(1 << 22, root.RequiredCount);
        Assert.AreEqual(231, sequence.ActorLevel(220));
        Assert.AreEqual(26, sequence.ActorLevel(25));
        Assert.AreEqual(105, sequence.ActorLevel(100));
        Assert.AreEqual("S7CD", root.NextStep);
        Assert.AreEqual("S7CD", root.Instance.Cooldown);
        Assert.AreEqual("AFDE", root.Objective.Npc);
        Assert.AreEqual(105435, root.QasInstance);
        Assert.IsTrue(root.IsNoDelete);
        CollectionAssert.AreEqual(new float[] { 904, 0, 1693 }, root.Waypoint!.Position);
        var patches = sequence.Stages[1].Formations.Single();
        Assert.AreEqual(4, patches.Patterns.Single().Length);
        Assert.IsTrue(patches.Emitter);
        var combined = sequence.Stages[2].Formations;
        Assert.AreEqual(5, combined.Single(f => f.Emitter).Patterns.Single().Length);
        Assert.AreEqual(23, combined.Where(f => f.Contact?.Item == 304335).Sum(f => f.Patterns.Single().Length));
        Assert.AreEqual(3, combined.Sum(f => f.Origin?.Positions.Length ?? 0));
        var items = new ItemBuilder(QuestDungeonDestinationTests.RuntimeItems.Value, new StubInstanceIdAllocator(), new StubLogger());
        foreach (int id in new[] { 304350, 304351 })
        {
            var program = items.CreateTemplate(id, id, id == 304350 ? 1 : 300).SpellList[EventType.OnTerminate];
            Assert.AreEqual(actors.Length, program.Count);
            foreach (var actor in actors)
            {
                var row = program[actor.Slot];
                Assert.IsTrue(row.TryReadString(0, out var source) && source == actor.Source);
                Assert.IsTrue(row.TryReadInt(1, out int level) && level == (id == 304350 ? 1 : 300));
                for (int axis = 0; axis < 3; axis++)
                    Assert.IsTrue(row.TryReadInt(axis + 2, out int coord) && coord == actor.Position[axis]);
            }
        }

        CollectionAssert.AreEqual(new[] { "LHSI", "IEGL", "AFDE" }, sequence.Stages.Select(s => s.Boss.Source).ToArray());
        CollectionAssert.AreEqual(new[] { 304343, 304344, 304345 }, sequence.Stages.Select(s => s.Portal).ToArray());
        int progress = 0;
        foreach (var stage in sequence.Stages)
        {
            Assert.IsFalse(sequence.AllBossesDefeated(progress));
            Assert.IsFalse(stage.Cleared(progress));
            progress |= 1 << stage.BossSlot;
            Assert.IsTrue(stage.Cleared(progress));
            var teleport = items.CreateTemplate(stage.Portal, stage.Portal, 1).SpellList[EventType.OnUse].Single();
            Assert.IsTrue(teleport.Is(FunctionType.Teleport));
            Assert.IsTrue(teleport.TryReadInt(3, out var field) && field == (stage == sequence.Stages[^1] ? 665 : 0));
        }
        Assert.IsTrue(sequence.AllBossesDefeated(progress));
        Assert.IsTrue(progress < sequence.Terminal);
        var repeated = new QuestSequence { Stages = [sequence.Stages[0], sequence.Stages[0]] };
        Assert.ThrowsExactly<InvalidDataException>(() => repeated.Validate(root.Hash));
    }

    [TestMethod]
    public void OnlyActiveUnexpiredOwnerCanEnterAndCompletionSurvivesLostCooldownPublication()
    {
        var clock = new DateTime(2026, 12, 31, 11, 0, 0, DateTimeKind.Utc);
        using var f = new QuestDungeonDestinationTests.Fixture(now: () => clock);
        var quests = f.Quests;
        var player = f.Player;
        var settings = new GameplaySettings { Events = new GameplayEvents {
            Seasonal = new Dictionary<string, SeasonalEvent> { ["christmas_all"] = new()
            { Mode = "manual", Categories = new Dictionary<string, bool> { ["christmas_quests"] = true } } } } };
        bool Enter() => quests.CanEnterInstance(player, 8070, settings);
        bool Assign() => quests.TryAssignTemplate(player, "H03B", out _);
        Assert.IsFalse(Enter());
        Assert.IsTrue(Assign());
        Assert.IsTrue(Enter());
        Assert.IsFalse(quests.CanEnterInstance(player, 8070, new GameplaySettings()));
        Assert.IsFalse(quests.CanEnterInstance(player, 6028, settings));
        Assert.IsFalse(Assign());
        Assert.IsFalse(quests.TryComplete(player, "H03B", out _));
        clock = clock.AddHours(24);
        Assert.IsFalse(Enter());
        Assert.IsTrue(Assign());
        var entry = quests.GetLog(player).Quests["H03B"];
        entry.Progress = 1 << 18;
        Assert.IsTrue(Enter());
        entry.Progress = entry.RequiredCount;
        Assert.IsFalse(Enter());
        Assert.IsFalse(Assign());
        var journal = QuestJournal.Build(player, entry, false)!.Quests.Single();
        Assert.AreEqual(1026, journal.Flags);
        Assert.AreEqual(1, (int)journal.QuestActions.Single().Version);
        Assert.AreEqual(QuestJournal.FourCc("AFDE"), journal.QuestActions.Single().UnknownId2.Instance);
        entry.State = QuestState.Completed;
        entry.LastSavedUtc = clock;
        Assert.IsFalse(Enter());
        Assert.IsFalse(Assign());
        clock = clock.AddMinutes(3);
        quests.Restore(player);
        var wait = quests.GetLog(player).Quests["S7CD"];
        Assert.IsTrue(wait.Template.IsNoDelete);
        Assert.AreEqual(105436, wait.Template.QasInstance);
        Assert.AreEqual(entry.LastSavedUtc.AddMinutes(20), wait.ExpiresAtUtc!.Value);
        quests.Restore(player);
        Assert.AreSame(wait, quests.GetLog(player).Quests["S7CD"]);
        clock = entry.LastSavedUtc.AddMinutes(20).AddTicks(-1);
        Assert.IsFalse(Assign());
        clock = clock.AddTicks(1);
        Assert.IsTrue(Assign());
        Assert.AreEqual(0, quests.GetLog(player).Quests["H03B"].Progress);
    }
}
