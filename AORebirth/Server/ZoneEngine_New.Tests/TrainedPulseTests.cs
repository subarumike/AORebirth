namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Core.GameData;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Teams;

[TestClass]
public sealed class TrainedPulseTests
{
    const int Siphon = 590;
    static readonly Lazy<PerkCatalog> Ranks = new(() => PerkCatalog.Load(GameDataPaths.ResolveRuntimeRoot()));

    [TestMethod]
    public void TrainEchoPrecedesFirstPulseAndTheNormalStatFlushPublishesItOnce()
    {
        using var f = new Fixture();
        var request = f.Request(CharacterActionType.TrainPerk);
        Assert.AreSame(request, f.Session.Sent.OfType<CharacterActionMessage>()
            .Single(m => m.Action == CharacterActionType.TrainPerk));
        Assert.IsTrue(f.Actor.TrainedPerks.Contains(Siphon));
        var perk = f.Actor.PerkTemplates.Single();
        Assert.AreEqual(223600, perk.Id);
        var hit = perk.SpellList[EventType.OnWear][0];
        Assert.IsTrue(hit.Is(FunctionType.Hit));
        Assert.AreEqual((-1, 1000u, (int)ItemTarget.Wearer), (hit.TickCount, hit.TickInterval, hit.Target));
        Assert.AreEqual(f.InitialNano, f.Nano);
        f.Request(CharacterActionType.TrainPerk);
        Assert.AreEqual(1, f.Session.Sent.OfType<CharacterActionMessage>()
            .Count(m => m.Action == CharacterActionType.TrainPerk));

        f.SetPool(100);
        // A zero simulation delta keeps ordinary passive regeneration out of this check.
        f.Actor.Tick(0);
        Assert.AreEqual(100, f.Nano);
        f.AdvanceToPulse();
        Assert.AreEqual(150, f.Nano);
        Assert.AreEqual(15, f.Actor.Stats.Get(CharacterStat.PercentRemainingNano));
        f.Actor.Tick(0);
        Assert.AreEqual(150, f.Nano);
        var update = f.Session.Sent.OfType<StatMessage>().Single(m =>
            m.Identity == f.Actor.Identity && m.Stats.Any(s => s.Value1 == CharacterStat.CurrentNano));
        Assert.AreEqual(150u, update.Stats.Single(s => s.Value1 == CharacterStat.CurrentNano).Value2);
        Assert.AreEqual(15u, update.Stats.Single(s => s.Value1 == CharacterStat.PercentRemainingNano).Value2);
        Assert.IsFalse(f.Session.Sent.OfType<CastNanoSpellMessage>().Any());
        Assert.AreEqual(0, f.Actor.Buffs.Count);
        Assert.AreEqual(0, f.Actor.UsedNcu);
    }

    [TestMethod]
    [DataRow(29, 11, 2, 590)]
    [DataRow(100, 1, 2, 590)]
    [DataRow(100, 11, 0, 590)]
    [DataRow(100, 11, 2, 591)]
    public void RejectedTrainingCannotScheduleAPulse(int level, int profession, int expansion, int rank)
    {
        using var f = new Fixture();
        f.Actor.Stats.Set(CharacterStat.Level, level);
        f.Actor.Stats.Set(CharacterStat.Profession, profession);
        f.Actor.Stats.Set(CharacterStat.Expansion, expansion);
        f.SetPool(100);
        f.Request(CharacterActionType.TrainPerk, rank);
        f.AdvanceToPulse();
        Assert.IsFalse(f.Session.Sent.OfType<CharacterActionMessage>().Any(m => m.Action == CharacterActionType.TrainPerk));
        Assert.AreEqual(0, f.Actor.PerkTemplates.Count);
        Assert.AreEqual(DateTime.MaxValue, f.Actor.NextPerkPulseUtc);
        Assert.IsFalse(f.Actor.TrainedPerks.IsDirty);
        Assert.AreEqual(100, f.Nano);
    }

    [TestMethod]
    public void TrainAndResetChangeTheActiveTierWithoutPayingTheOldOne()
    {
        using var f = new Fixture();
        f.Request(CharacterActionType.TrainPerk);
        f.Request(CharacterActionType.TrainPerk, Siphon + 1);
        Assert.IsTrue(f.Actor.TrainedPerks.Contains(Siphon + 1));
        f.SetPool(100);
        f.AdvanceToPulse();
        Assert.AreEqual(190, f.Nano);
        f.Request(CharacterActionType.UntrainPerk, Siphon + 1);
        Assert.IsFalse(f.Actor.TrainedPerks.Contains(Siphon + 1));
        f.SetPool(100);
        f.AdvanceToPulse();
        Assert.AreEqual(150, f.Nano);
        f.Actor.ResetAllPerks();
        Assert.AreEqual(DateTime.MaxValue, f.Actor.NextPerkPulseUtc);
    }

    [TestMethod]
    public void UntrainBeforeFirstTickRemovesThePulseAndEchoesOnlyOnce()
    {
        using var f = new Fixture();
        f.Request(CharacterActionType.TrainPerk);
        Assert.IsTrue(f.Actor.TrainedPerks.Contains(Siphon));
        var request = f.Request(CharacterActionType.UntrainPerk);
        f.Request(CharacterActionType.UntrainPerk);
        Assert.AreSame(request, f.Session.Sent.OfType<CharacterActionMessage>()
            .Single(m => m.Action == CharacterActionType.UntrainPerk));
        Assert.IsFalse(f.Actor.TrainedPerks.Contains(Siphon));
        Assert.AreEqual(0, f.Actor.PerkTemplates.Count);
        Assert.AreEqual(DateTime.MaxValue, f.Actor.NextPerkPulseUtc);
        f.SetPool(100);
        f.AdvanceToPulse();
        Assert.AreEqual(100, f.Nano);
    }

    [TestMethod]
    public void RestoredRankWaitsForItsIntervalAndChangingPlayfieldsDoesNotGrantAgain()
    {
        using var source = new Fixture();
        source.Request(CharacterActionType.TrainPerk);
        var saved = source.Actor.TrainedPerks.TakeDirty();
        Assert.IsNotNull(saved);
        CollectionAssert.AreEqual(new[] { Siphon }, saved);
        using var arrival = new Fixture(saved);
        Assert.IsFalse(arrival.Actor.TrainedPerks.IsDirty);
        arrival.SetPool(100);
        arrival.Actor.Tick(0);
        Assert.AreEqual(100, arrival.Nano);
        arrival.AdvanceToPulse();
        Assert.AreEqual(150, arrival.Nano);
        var nextDeadline = arrival.Actor.NextPerkPulseUtc;

        using var next = new TriggerTestWorld(items: arrival.Items, data: RequirementMaskTests.Data, playfieldId: 2);
        arrival.World.Locality.UnregisterDynel(arrival.Actor);
        Assert.IsTrue(arrival.World.Registry.UnregisterExact(arrival.Actor));
        arrival.Actor.Playfield = null;
        arrival.Actor.Tick(0);
        arrival.Enter(next);
        arrival.Actor.RebasePerkTemplates();
        Assert.AreEqual(nextDeadline, arrival.Actor.NextPerkPulseUtc);
        arrival.Actor.Tick(0);
        Assert.AreEqual(150, arrival.Nano);
        Assert.IsFalse(arrival.Actor.TrainedPerks.IsDirty);
    }

    [TestMethod]
    public void DeathBlocksADuePulseAndRestorationCapsAtMaximumNano()
    {
        using var f = new Fixture(Siphon);
        f.Actor.OnDeath();
        f.SetPool(100);
        f.AdvanceToPulse();
        Assert.IsTrue(f.Actor.IsDead);
        Assert.AreEqual(100, f.Nano);
        f.Actor.Revive();
        f.SetPool(990);
        f.AdvanceToPulse();
        Assert.AreEqual(1000, f.Nano);
        Assert.AreEqual(100, f.Actor.Stats.Get(CharacterStat.PercentRemainingNano));
    }

    sealed class Fixture : IDisposable
    {
        readonly CharacterActionMessageHandler handler = new(null!, new TeamService());
        public readonly ItemBuilder Items = new(RequirementMaskTests.Catalog, new StubLogger());
        public readonly TriggerTestWorld World;
        public readonly Player Actor;
        public readonly RecordingZoneSession Session = new() { State = SessionState.InPlay };
        public readonly int InitialNano;
        public int Nano => Actor.Stats.Get(CharacterStat.CurrentNano);

        public Fixture(params int[] ranks)
        {
            World = new TriggerTestWorld(items: Items, data: RequirementMaskTests.Data);
            Actor = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 12 }, new StubLogger(), Items)
            {
                PerkCatalog = Ranks.Value
            };
            var stats = CharacterHydrationValidator.RequiredSpawnStats.ToDictionary(s => s, _ => 100);
            stats[CharacterStat.Flags] = 0;
            stats[CharacterStat.Sex] = 1;
            stats[CharacterStat.Fatness] = 1;
            stats[CharacterStat.TitleLevel] = 4;
            stats[CharacterStat.Side] = 0;
            stats[CharacterStat.Profession] = (int)Profession.Nanotechnician;
            stats[CharacterStat.Breed] = (int)Breed.Solitus;
            stats[CharacterStat.Expansion] = 2;
            stats[CharacterStat.PercentRemainingNano] = 10;
            new PlayerHydrator(Items, RequirementMaskTests.Data).Apply(Actor, new CharacterHydrationResult
            {
                Character = new CharacterRecord { Id = 12, Name = "Siphon", Playfield = 1, HeadingW = 1 },
                Stats = stats.Select(p => new StatRecord { StatId = (int)p.Key, StatValue = p.Value }).ToArray(),
                TrainedPerkIds = ranks
            });
            Actor.Session = Session;
            Session.BindPlayer(Actor);
            Enter(World);
            Actor.RebaseStats();
            Actor.FlushDirtyStats();
            Session.Sent.Clear();
            InitialNano = Nano;
        }

        public void Enter(TriggerTestWorld world)
        {
            Actor.Playfield = world.Playfield;
            world.Registry.Register(Actor);
            world.Locality.RegisterDynel(Actor);
        }

        public CharacterActionMessage Request(CharacterActionType action, int rank = Siphon)
        {
            var message = new CharacterActionMessage
            {
                Identity = Actor.Identity, Action = action, Target = Identity.None, Parameter2 = rank
            };
            handler.Handle(message, Session);
            return message;
        }

        public void SetPool(int current)
        {
            Actor.Stats.Set(CharacterStat.MaxNanoEnergy, 1000);
            Actor.Stats.Set(CharacterStat.CurrentNano, current);
            Actor.FlushDirtyStats();
            Session.Sent.Clear();
        }

        public void AdvanceToPulse()
        {
            if (Actor.NextPerkPulseUtc < DateTime.MaxValue)
                Actor.TickPerkPulses(Actor.NextPerkPulseUtc);
        }

        public void Dispose() => World.Dispose();
    }
}
