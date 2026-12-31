namespace ZoneEngine_New.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Runtime.CompilerServices;

    using AORebirth.Enums;

    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.VisualStudio.TestTools.UnitTesting;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Helpers;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Nanos;
    using ZoneEngine_New.Core.Playfield;
    using ZoneEngine_New.Core.WorldSimulation;

    [TestClass]
    public sealed class NanoCastRulesTests
    {
        [TestMethod]
        public void AReadyCasterPassesTheGate()
        {
            Assert.AreEqual(NanoCastRefusal.None, NanoCastRules.Evaluate(Ready()));
        }

        [TestMethod]
        public void DeathCastingAndRechargeAllBlockACast()
        {
            Assert.AreEqual(
                NanoCastRefusal.CasterDead,
                NanoCastRules.Evaluate(Ready() with { CasterIsDead = true }));
            Assert.AreEqual(
                NanoCastRefusal.AlreadyCasting,
                NanoCastRules.Evaluate(Ready() with { CasterIsCasting = true }));
            Assert.AreEqual(
                NanoCastRefusal.Recharging,
                NanoCastRules.Evaluate(Ready() with { CasterIsRecharging = true }));
        }

        [TestMethod]
        public void MissingUploadTargetRequirementsAndNanoAreEachRefused()
        {
            Assert.AreEqual(
                NanoCastRefusal.NotUploaded,
                NanoCastRules.Evaluate(Ready() with { IsUploaded = false }));
            Assert.AreEqual(
                NanoCastRefusal.InvalidTarget,
                NanoCastRules.Evaluate(Ready() with { TargetExists = false }));
            Assert.AreEqual(
                NanoCastRefusal.TargetDead,
                NanoCastRules.Evaluate(Ready() with { TargetIsDead = true }));
            Assert.AreEqual(
                NanoCastRefusal.RequirementsNotMet,
                NanoCastRules.Evaluate(Ready() with { RequirementsMet = false }));
            Assert.AreEqual(
                NanoCastRefusal.NotEnoughNano,
                NanoCastRules.Evaluate(Ready() with { CurrentNano = 10, NanoCost = 11 }));
        }

        [TestMethod]
        public void EveryRefusalHasSomethingToTellThePlayer()
        {
            Player player = TestWorld.CreatePlayer(7101);
            var session = new RecordingZoneSession();
            player.Session = session;
            foreach (NanoCastRefusal refusal in Enum.GetValues<NanoCastRefusal>())
            {
                if (refusal == NanoCastRefusal.None)
                    continue;

                session.Sent.Clear();
                // A held unique reports the actual item name through the formatted feedback catalog.
                if (refusal == NanoCastRefusal.UniqueItemHeld)
                {
                    AssertHeldUniqueRefusal();
                }
                else
                {
                    NanoRuntime.Refuse(player, refusal);
                    Assert.IsTrue(session.Sent.Count > 0, refusal.ToString());
                    foreach (var message in session.Sent)
                        Assert.IsTrue(message is FeedbackMessage { MessageId: not 0 }
                            or ChatTextMessage { Text.Length: > 0 }, refusal.ToString());
                }
            }
        }

        static void AssertHeldUniqueRefusal()
        {
            const int nanoId = 7102;
            const int itemId = 7103;
            const string hash = "UNIQ";
            const string name = "Unique test shell";
            var held = TestWorld.CreateItem(itemId, itemId, flags: ItemFlags.Unique, name: name);
            var spawn = new ItemSpell
            {
                FunctionType = (int)FunctionType.SpawnItem,
                Target = (int)ItemTarget.Wearer,
                Arguments = [hash, 1]
            };
            NanoSpell nano = TestNanos.Create(nanoId, durationCentiseconds: 0, ncuCost: 0,
                nanoPointCost: 5, can: CanFlags.ApplyOnSelf, modifiers: [spawn]);
            var hashes = new HashItemCatalog(new(), new() { [hash] = new HashInstance(hash, [itemId]) });
            using var services = new ServiceCollection()
                .AddSingleton<IItemBuilder>(new StubItemBuilder().Add(nano))
                .AddSingleton<IGameData>(new StubGameData(hashes))
                .AddSingleton<IItemTemplateCatalog>(new UniqueItemCatalog(held.Definition))
                .AddSingleton<WorldSimulationAccess>()
                .BuildServiceProvider();

            var playfield = (Playfield)RuntimeHelpers.GetUninitializedObject(typeof(Playfield));
            TestWorld.InitializePlayfieldState(playfield);
            typeof(Playfield).GetField("_serviceProvider", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(playfield, services);
            Player caster = TestWorld.CreatePlayer(7104);
            caster.Stats.Set(CharacterStat.CurrentNano, 20);
            caster.Motor.Vehicle.LandNow(caster.Position.yf);
            Assert.IsTrue(caster.TryAddUploadedNano(nanoId));
            Assert.IsTrue(caster.Inventory.Inventory.Add(64, held));
            caster.Playfield = playfield;
            var session = new RecordingZoneSession();
            caster.Session = session;

            NanoCastRefusal refusal = NanoRuntime.TryStartCast(caster, nanoId, caster.Identity, DateTime.UtcNow);

            Assert.AreEqual(NanoCastRefusal.UniqueItemHeld, refusal);
            Assert.IsFalse(caster.IsCastingNano);
            Assert.AreEqual(20, caster.Stats.GetOrZero(CharacterStat.CurrentNano));
            Assert.AreEqual(1, session.Sent.Count);
            Assert.IsInstanceOfType<FormatFeedbackMessage>(session.Sent[0]);
            string feedback = ((FormatFeedbackMessage)session.Sent[0]).FormattedMessage;
            Assert.AreEqual(ClientFeedback.FormatText(ClientFeedback.AlreadyHaveUniqueItem, name), feedback);
            StringAssert.Contains(feedback, name);
        }

        sealed class UniqueItemCatalog(ItemTemplate template) : IItemTemplateCatalog
        {
            public bool TryGet(int aoid, out ItemTemplate item)
            {
                item = aoid == template.Id ? template : null!;
                return item != null;
            }

            public ItemTemplate Require(int aoid)
                => TryGet(aoid, out ItemTemplate item) ? item : throw new KeyNotFoundException();
        }

        [TestMethod]
        public void RechargeIsADeadlineThatExpiresOnItsOwn()
        {
            var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            NpcCharacter player = new(new Identity { Type = IdentityType.CanbeAffected, Instance = 600 }, new StubItemBuilder());

            player.StartNanoRecharge(centiseconds: 500, start);

            Assert.IsTrue(player.IsInNanoRecharge(start.AddSeconds(4)));
            Assert.IsFalse(player.IsInNanoRecharge(start.AddSeconds(5)));
        }

        [TestMethod]
        public void RechargeSurvivesAnInterruptButNotARevive()
        {
            var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            NpcCharacter player = new(new Identity { Type = IdentityType.CanbeAffected, Instance = 601 }, new StubItemBuilder());
            player.Stats.Set(CharacterStat.MaxHealth, 100);
            player.StartNanoRecharge(centiseconds: 500, start);

            player.InterruptTimedActions(TimedActionInterrupt.Jump);
            Assert.IsTrue(player.IsInNanoRecharge(start.AddSeconds(1)));

            player.Revive();
            Assert.IsFalse(player.IsInNanoRecharge(start.AddSeconds(1)));
        }

        [TestMethod]
        public void ATemplateWithoutARechargeDelayNeverLocksTheCasterOut()
        {
            var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            NpcCharacter player = new(new Identity { Type = IdentityType.CanbeAffected, Instance = 602 }, new StubItemBuilder());

            player.StartNanoRecharge(
                NanoDelayCalculator.RechargeTimeCentiseconds(0),
                start);

            Assert.IsFalse(player.IsInNanoRecharge(start));
        }

        [TestMethod]
        public void AnInterruptedCastIsDiscardedInsteadOfCompleting()
        {
            var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            NpcCharacter player = new(new Identity { Type = IdentityType.CanbeAffected, Instance = 603 }, new StubItemBuilder());
            var cast = new PendingNanoCast(
                TestNanos.Create(3000, attackDelay: 300),
                player.Identity,
                nanoCost: 50,
                attackTimeCentiseconds: 300,
                start);

            player.BeginNanoCast(cast);
            Assert.IsTrue(player.IsCastingNano);
            Assert.IsFalse(cast.IsReady(start.AddSeconds(2)));
            Assert.IsTrue(cast.IsReady(start.AddSeconds(3)));

            player.InterruptTimedActions(TimedActionInterrupt.Jump);

            Assert.IsFalse(player.IsCastingNano);
            Assert.IsFalse(player.IsInNanoRecharge(start));
        }

        static NanoCastAttempt Ready()
            => new()
            {
                CasterIsDead = false,
                CasterIsCasting = false,
                CasterIsRecharging = false,
                IsUploaded = true,
                RequirementsMet = true,
                TargetExists = true,
                TargetIsDead = false,
                CurrentNano = 500,
                NanoCost = 100
            };
    }
}
