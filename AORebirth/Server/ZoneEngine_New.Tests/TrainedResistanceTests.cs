namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Teams;

[TestClass]
public sealed class TrainedResistanceTests
{
    const int Stun = 266223; // Hostile, strain 147, no defense vector.
    const int MartialResearch = 2580;
    readonly ItemBuilder items = new(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());
    readonly CharacterActionMessageHandler handler = new(null!, new TeamService());

    TriggerTestWorld World() => new(items: items, data: RequirementMaskTests.Data, templates: RequirementMaskTests.Catalog);

    internal Player Hydrate(TriggerTestWorld world, Profession profession, params int[] trained)
    {
        var actor = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 10 }, new StubLogger(), items);
        new PlayerHydrator(items, RequirementMaskTests.Data).Apply(actor, new CharacterHydrationResult
        {
            Character = new CharacterRecord { Id = 10, Name = "Trainee", Playfield = 1, HeadingW = 1 },
            Stats = CharacterHydrationValidator.RequiredSpawnStats.Select(stat => new StatRecord
            {
                StatId = (int)stat,
                StatValue = stat switch
                {
                    CharacterStat.Flags => 0,
                    CharacterStat.Profession => (int)profession,
                    CharacterStat.Breed or CharacterStat.Sex or CharacterStat.Fatness or CharacterStat.Side => 1,
                    CharacterStat.Level => 204,
                    CharacterStat.TitleLevel => 6,
                    CharacterStat.Expansion => 2,
                    _ => 600
                }
            }).Append(new StatRecord { StatId = (int)CharacterStat.MaxNCU, StatValue = 500 }).ToArray(),
            TrainedPerkIds = trained
        });
        var session = new RecordingZoneSession { State = SessionState.InPlay };
        session.BindPlayer(actor);
        actor.Session = session;
        actor.Playfield = world.Playfield;
        world.Registry.Register(actor);
        world.Locality.RegisterDynel(actor);
        actor.RebaseStats();
        return actor;
    }

    void Request(Player actor, CharacterActionType action, int rank, bool accepted)
    {
        var session = (RecordingZoneSession)actor.Session!;
        var request = new CharacterActionMessage { Identity = actor.Identity, Action = action, Parameter2 = rank };
        int points = actor.AvailablePerkPoints;
        int[] before = actor.TrainedPerks.Snapshot();
        var held = actor.Inventory.EnumerateHeldItems().ToArray();
        var vitals = (actor.Stats.Get(CharacterStat.CurrentNano), actor.Stats.Get(CharacterStat.Health), actor.UsedNcu);
        var now = DateTime.UtcNow;
        var locks = actor.SkillLocks.ActiveUntil(now);
        var perks = actor.PerkLocks.ActiveUntil(now);
        session.Sent.Clear();
        handler.Handle(request, session);
        Assert.AreEqual(accepted ? 1 : 0, session.Sent.OfType<CharacterActionMessage>()
            .Count(m => m.Action == action && m.Parameter2 == rank && m.Identity == actor.Identity));
        if (!accepted)
        {
            CollectionAssert.AreEqual(before, actor.TrainedPerks.Snapshot());
            Assert.AreEqual(points, actor.AvailablePerkPoints);
            CollectionAssert.AreEqual(held, actor.Inventory.EnumerateHeldItems().ToArray());
            Assert.AreEqual(vitals, (actor.Stats.Get(CharacterStat.CurrentNano), actor.Stats.Get(CharacterStat.Health), actor.UsedNcu));
            CollectionAssert.AreEqual(locks, actor.SkillLocks.ActiveUntil(now));
            CollectionAssert.AreEqual(perks, actor.PerkLocks.ActiveUntil(now));
            return;
        }
        bool training = action == CharacterActionType.TrainPerk;
        Assert.AreEqual(training, actor.TrainedPerks.Contains(rank));
        Assert.AreEqual(points + (training ? -1 : 1), actor.AvailablePerkPoints);
    }

    [TestMethod]
    public void UnstunnableRequestsAddEachRankOnceAndRejectedResetsLeaveProtectionIntact()
    {
        using var world = World();
        var actor = Hydrate(world, Profession.MartialArtist, MartialResearch);
        var carried = items.CreateWithNewInstance(205967, 205967, 1, ItemSource.Other);
        Assert.IsTrue(actor.Inventory.TryPlace(carried, out var page, out int slot));
        Request(actor, CharacterActionType.TrainPerk, 833, false);
        Request(actor, CharacterActionType.TrainPerk, MartialResearch, false);
        actor.Stats.Set(CharacterStat.Expansion, 0);
        Request(actor, CharacterActionType.TrainPerk, 830, false);
        Assert.AreEqual(0, actor.NanoStrainResistPercent(147));

        actor.Stats.Set(CharacterStat.Expansion, 2);
        int[] expected = [20, 35, 50, 100];
        for (int i = 0; i < expected.Length; i++)
        {
            Request(actor, CharacterActionType.TrainPerk, 830 + i, true);
            Assert.AreEqual(expected[i], actor.NanoStrainResistPercent(147));
        }
        Request(actor, CharacterActionType.TrainPerk, 833, false);
        Request(actor, CharacterActionType.UntrainPerk, 832, false);
        Assert.AreEqual(100, actor.NanoStrainResistPercent(147));
        Assert.AreEqual(25, actor.NanoStrainResistPercent(146));
        Assert.AreEqual(60, actor.NanoStrainResistPercent(1003));
        Request(actor, CharacterActionType.UntrainPerk, 833, true);
        Request(actor, CharacterActionType.UntrainPerk, 832, false);
        Assert.AreEqual(50, actor.NanoStrainResistPercent(147));
        Assert.AreSame(carried, page.Content[slot]);
        Assert.IsTrue(actor.SkillLocks.IsLocked((int)CharacterStat.LastPerkResetTime, DateTime.UtcNow));
        actor.ResetAllPerks();
        Assert.AreEqual(0, actor.NanoStrainResistPercent(147));
        CollectionAssert.AreEqual(new[] { MartialResearch }, actor.TrainedPerks.Snapshot());
        Assert.AreEqual(1, ((RecordingZoneSession)actor.Session!).Sent.OfType<CharacterActionMessage>()
            .Count(m => m.Action == CharacterActionType.ClearAllPerks));
    }

    [TestMethod]
    public void RehydrationAndRepeatedRebuildsKeepTrainingSeparateFromWearEligibility()
    {
        using var world = World();
        var actor = Hydrate(world, Profession.MartialArtist, 833, 832, 831, 830, 830);
        Assert.IsFalse(actor.TrainedPerks.IsDirty);
        Assert.AreEqual(4, actor.UsedPerkPoints);
        foreach (var (level, expected) in new[] { (204, 100), (203, 50), (149, 0), (150, 20), (204, 100) })
        {
            actor.Stats.Set(CharacterStat.Level, level);
            actor.RebaseStats();
            Assert.AreEqual(expected, actor.NanoStrainResistPercent(147));
            actor.RebasePerkTemplates();
            actor.RebaseStats();
            Assert.AreEqual(expected, actor.NanoStrainResistPercent(147));
            Assert.AreEqual(4, actor.UsedPerkPoints);
        }
        actor.LoadTrainedPerks([833]); // Missing predecessor.
        Assert.AreEqual(0, actor.NanoStrainResistPercent(147));
    }

    [TestMethod]
    public void IndependentRankEquipmentAndBuffContributionsLeaveIndependently()
    {
        using var world = World();
        var actor = Hydrate(world, Profession.Adventurer, 440, 610);
        Assert.AreEqual(3, actor.NanoStrainResistPercent(146));
        var helmet = items.CreateWithNewInstance(205967, 205967, 1, ItemSource.Other);
        var armor = actor.Inventory.Armor;
        int head = armor.Offset + (int)ArmorSlots.Head - 1;
        Assert.IsTrue(armor.Add(head, helmet));
        Assert.AreEqual(4, actor.NanoStrainResistPercent(146));
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(actor, actor, 70300, items, new StubInventoryRepository(), DateTime.UtcNow));
        actor.RebaseStats();
        Assert.AreEqual(14, actor.NanoStrainResistPercent(146));
        helmet.PlayshiftSuppressed = true;
        Assert.AreEqual(13, actor.NanoStrainResistPercent(146));
        helmet.PlayshiftSuppressed = false;
        actor.ResetAllPerks();
        Assert.AreEqual(11, actor.NanoStrainResistPercent(146));
        Assert.IsTrue(NanoRuntime.StripBuff(actor, 70300));
        Assert.AreEqual(1, actor.NanoStrainResistPercent(146));
        Assert.AreSame(helmet, armor.Remove(head));
        Assert.AreEqual(0, actor.NanoStrainResistPercent(146));
    }

    [TestMethod]
    public void TriggeredHostileNanoRespectsUnstunnableAndLandsAfterReset()
    {
        using var world = World();
        var actor = Hydrate(world, Profession.MartialArtist, 830, 831, 832, 833);
        var inventory = new StubInventoryRepository();
        Assert.IsFalse(NanoRuntime.TryApplyImmediate(actor, actor, Stun, items, inventory, DateTime.UtcNow));
        Assert.IsFalse(actor.TryGetBuff(Stun, out _));
        Assert.IsFalse(actor.IsStunned);
        actor.ResetAllPerks();
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(actor, actor, Stun, items, inventory, DateTime.UtcNow));
        Assert.IsTrue(actor.TryGetBuff(Stun, out _));
        Assert.IsTrue(actor.IsStunned);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void CompletedCastUsesTheRecipientsCurrentRanksAndReportsTheResult(bool protectedAtCompletion)
    {
        using var world = World();
        var target = Hydrate(world, Profession.MartialArtist, 830, 831, 832, 833);
        var caster = world.First;
        caster.Motor.Vehicle.LandNow(caster.Position.yf);
        caster.Stats.Set(CharacterStat.Level, 204);
        caster.Stats.Set(CharacterStat.MaxHealth, 1000);
        caster.Stats.Set(CharacterStat.Health, 1000);
        caster.Stats.Set(CharacterStat.MaxNanoEnergy, 2000);
        caster.Stats.Set(CharacterStat.CurrentNano, 2000);
        Assert.IsTrue(caster.TryAddUploadedNano(Stun));
        var now = DateTime.UtcNow;
        // Give the recipient the shipped PvP flag so the hostile player cast is legal.
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(target, target, 214879, items, new StubInventoryRepository(), now));
        target.RebaseStats();
        Assert.IsTrue(CombatRules.CanAttack(caster, target));
        handler.Handle(new CharacterActionMessage
        {
            Identity = caster.Identity, Action = CharacterActionType.CastNano, Parameter2 = Stun, Target = target.Identity
        }, world.FirstSession);
        var cast = caster.PendingCast;
        Assert.IsNotNull(cast);
        Assert.IsTrue(cast.NanoCost > 0);
        if (!protectedAtCompletion)
            target.ResetAllPerks();
        NanoRuntime.Tick(caster, cast.CompletesAtUtc);
        Assert.IsNull(caster.PendingCast);
        Assert.AreEqual(2000 - cast.NanoCost, caster.Stats.Get(CharacterStat.CurrentNano));
        // This stun carries NoTimerNotify, even though it has a recharge delay.
        Assert.IsFalse(caster.IsInNanoRecharge(cast.CompletesAtUtc));
        Assert.AreEqual(!protectedAtCompletion, target.TryGetBuff(Stun, out _));
        Assert.AreEqual(!protectedAtCompletion, target.IsStunned);
        var finish = world.FirstSession.Sent.OfType<CharacterActionMessage>()
            .Single(m => m.Action == CharacterActionType.FinishNanoCasting && m.Parameter2 == Stun);
        Assert.AreEqual(protectedAtCompletion ? 0 : 1, finish.Parameter1);
        Assert.AreEqual(protectedAtCompletion, world.FirstSession.Sent.OfType<FeedbackMessage>()
            .Any(m => m.MessageId == ClientFeedback.TargetResisted));
    }
}
