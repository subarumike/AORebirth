namespace ZoneEngine_New.Tests
{
    using System;
    using System.Linq;

    using AORebirth.Core.GameData;
    using AORebirth.Enums;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
    using ZoneEngine_New.Core.Characters;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Network;
    using ZoneEngine_New.Core.Nanos;

    [TestClass]
    public sealed class RequirementMaskPerkTests
    {
        const int Health = 50000;
        static readonly string Root = GameDataPaths.ResolveRuntimeRoot();
        static readonly Lazy<PerkCatalog> Ranks = new(() => PerkCatalog.Load(Root));
        static readonly Lazy<PerkActionCatalog> Actions = new(() => PerkActionCatalog.Load(Root));

        [TestMethod]
        [DataRow(253060, "USVH", 1144, 253059, 0, 65)]
        [DataRow(253063, "GUYI", 1149, 253062, 253061, 120)]
        [DataRow(253104, "CXWZ", 1174, 253103, 0, 65)]
        [DataRow(253107, "FRFR", 1179, 253106, 253105, 120)]
        public void PerkRequiresOneCompleteAlternativeBeforeEffectsOrLock(
            int actionId, string hash, int rank, int marker, int child, int duration)
        {
            using var fixture = new PerkFixture(actionId, hash, rank);
            var actor = fixture.Actor;
            var target = fixture.Target;
            bool artillery = rank >= 1170;
            int[] masks = artillery ? [2048, 4096, 16388, 32772, 65540] : [128, 256, 16386];
            int[] partial = artillery ? [0, 4, 16384, 32768, 65536, 16384 | 32768 | 65536, 128] : [0, 2, 16384, 2048];
            var action = RequirementMaskTests.Catalog.Require(actionId).Actions.Single(a => a.ActionType == (int)ActionType.ToUse);
            CollectionAssert.AreEqual(masks, action.Requirements
                .Where(r => r.Operator == (int)Operator.BitAnd && r.StatNumber == (int)CharacterStat.EquippedWeapons)
                .Select(r => r.Value).ToArray());

            foreach (int bits in partial)
            {
                fixture.SetWeapon(bits);
                Assert.AreEqual(ItemUseStart.Rejected, fixture.Uses.TryBeginPerkAction(actor, fixture.Hash),
                    $"Partial mask {bits}");
                Assert.IsFalse(fixture.Uses.HasPending(actor.Identity.Instance));
                fixture.AssertNoEffects();
                Assert.IsFalse(actor.PerkLocks.TryGet(rank, out _, out _));
                Assert.AreEqual(bits, actor.Stats.Get(CharacterStat.EquippedWeapons));
            }

            foreach (int mask in masks)
            {
                fixture.SetWeapon(mask);
                Assert.IsTrue(actor.TryPreparePerkAction(fixture.Hash, out var prepared), $"Complete mask {mask}");
                Assert.IsNotNull(prepared);
                Assert.AreSame(target, prepared.Target);
                Assert.AreEqual(actionId, prepared.Template.Id);
                fixture.AssertNoEffects();
                Assert.IsFalse(actor.PerkLocks.TryGet(rank, out _, out _));
            }

            // Extra unrelated equipment bits may coexist with the complete multi-bit alternative.
            fixture.SetWeapon(masks[^1] | 1);
            Assert.AreNotEqual(ItemUseStart.Rejected, fixture.Uses.TryBeginPerkAction(actor, fixture.Hash));
            fixture.Uses.Tick(61);
            Assert.IsFalse(fixture.Uses.HasPending(actor.Identity.Instance));
            Assert.IsTrue(target.Buffs.Any(b => b.Id == marker && b.Source == actor.Identity));
            if (child != 0)
                Assert.IsTrue(target.Buffs.Any(b => b.Id == child && b.Source == actor.Identity));
            Assert.IsFalse(actor.Buffs.Any(b => b.Id == marker || b.Id == child));
            int remaining = target.Stats.Get(CharacterStat.Health);
            Assert.IsTrue(remaining > 0 && remaining < Health);
            Assert.AreEqual(Health, actor.Stats.Get(CharacterStat.Health));
            Assert.AreEqual(1000, actor.Stats.Get(CharacterStat.CurrentNano));
            var publication = fixture.Performed.Single();
            Assert.AreEqual(actionId, publication.ItemLowId);
            Assert.AreEqual(actor.Identity, publication.Identity);
            Assert.AreEqual(target.Identity.Instance, publication.Unknown4);
            fixture.AssertLock(rank, duration);

            Assert.IsFalse(actor.TryPreparePerkAction(fixture.Hash, out _));
            Assert.AreEqual(remaining, target.Stats.Get(CharacterStat.Health));
            Assert.AreEqual(1, fixture.Performed.Length);
            fixture.AssertLock(rank, duration);
        }

        [TestMethod]
        [DataRow(253060, "USVH", 1144, 121741, 34, 129069, 8, 16386)]
        [DataRow(253063, "GUYI", 1149, 121741, 34, 129069, 9, 16387)]
        [DataRow(253104, "CXWZ", 1174, 121567, 1028, 130082, 8, 16388)]
        [DataRow(253107, "FRFR", 1179, 121567, 1028, 130082, 9, 16388)]
        public void WeaponFamilyAloneDoesNotUnlockAnEnergyAttack(int actionId, string hash, int rank,
            int wrongWeapon, int partial, int energyWeapon, int martialArts, int complete)
        {
            using var fixture = new PerkFixture(actionId, hash, rank);
            var actor = fixture.Actor;
            // Sparkling Breathing Space also enables the martial arts bit at skill 9.
            actor.Stats.Set(CharacterStat.MartialArts, martialArts);
            var wrong = RequirementMaskEquipmentTests.Arm(actor, wrongWeapon, partial);
            Assert.AreEqual(ItemUseStart.Rejected, fixture.Uses.TryBeginPerkAction(actor, fixture.Hash));
            Assert.IsFalse(fixture.Uses.HasPending(actor.Identity.Instance));
            Assert.IsFalse(actor.PerkLocks.TryGet(rank, out _, out _));
            fixture.AssertNoEffects();
            Assert.AreSame(wrong, actor.Inventory.Equipment.Remove((int)WeaponSlots.Righthand));
            var valid = RequirementMaskEquipmentTests.Arm(actor, energyWeapon, complete);
            Assert.AreNotEqual(ItemUseStart.Rejected, fixture.Uses.TryBeginPerkAction(actor, fixture.Hash));
            fixture.Uses.Tick(61);
            Assert.AreEqual(actionId, fixture.Performed.Single().ItemLowId);
            Assert.AreSame(valid, actor.Inventory.Equipment.Content[(int)WeaponSlots.Righthand]);
            Assert.IsTrue(fixture.Target.Stats.Get(CharacterStat.Health) < Health);
        }

        [TestMethod]
        [DataRow(253060, "USVH", 1144, 16386, 33)]
        [DataRow(253063, "GUYI", 1149, 16386, 60)]
        [DataRow(253104, "CXWZ", 1174, 16388, 33)]
        [DataRow(253107, "FRFR", 1179, 65540, 60)]
        public void ValidMaskButEvadedAttackAppliesOnlyTheAuthoredFailureLock(
            int actionId, string hash, int rank, int weapon, int duration)
        {
            using var fixture = new PerkFixture(actionId, hash, rank);
            fixture.SetWeapon(weapon);
            fixture.Target.Stats.Set(CharacterStat.DMSModifier, 100000);
            Assert.AreEqual(ItemUseStart.Executed, fixture.Uses.TryBeginPerkAction(fixture.Actor, fixture.Hash));
            Assert.IsFalse(fixture.Uses.HasPending(fixture.Actor.Identity.Instance));
            fixture.AssertNoEffects();
            fixture.AssertLock(rank, duration);
            Assert.IsFalse(fixture.Actor.TryPreparePerkAction(fixture.Hash, out _));
        }

        [TestMethod]
        public void RifleMasteryChainRequiresTheLiveMarkerOnTheFightingOpponent()
        {
            int findTheFlaw = PerkActionCatalog.PackHash("FDTF");
            using var fixture = new PerkFixture(225876, "AMPI", 504, firstRank: 500);
            Player actor = fixture.Actor;
            NpcCharacter target = fixture.Target;
            NpcCharacter other = fixture.AddTarget(12);
            fixture.SetWeapon(4096);
            actor.SetFightingTarget(target.Identity);
            Assert.AreEqual(ItemUseStart.Rejected, fixture.Uses.TryBeginPerkAction(actor, findTheFlaw));

            Assert.AreNotEqual(ItemUseStart.Rejected, fixture.Uses.TryBeginPerkAction(actor, fixture.Hash));
            fixture.Uses.Tick(61);
            Buff marker = target.Buffs.Single(b => b.Id == 209883);
            Assert.AreEqual(actor.Identity, marker.Source);
            Assert.AreEqual(700, marker.DurationCentiseconds);
            Assert.IsTrue(target.Buffs.Any(b => b.Id == 225875));
            Assert.IsFalse(actor.Buffs.Any(b => b.Id == 209883));

            actor.SetFightingTarget(other.Identity);
            Assert.AreEqual(ItemUseStart.Rejected, fixture.Uses.TryBeginPerkAction(actor, findTheFlaw));
            actor.SetFightingTarget(target.Identity);
            Assert.AreNotEqual(ItemUseStart.Rejected, fixture.Uses.TryBeginPerkAction(actor, findTheFlaw));
            fixture.Uses.Tick(61);
            Assert.IsTrue(target.Buffs.Any(b => b.Id == 209884));
            Assert.AreEqual(target.Identity.Instance, fixture.Performed.Last().Unknown4);
            Assert.AreEqual(ItemUseStart.Rejected, fixture.Uses.TryBeginPerkAction(actor, findTheFlaw));
            Assert.IsTrue(actor.PerkLocks.IsLocked(504, DateTime.UtcNow));

            NanoRuntime.Tick(target, marker.ExpiresAtUtc);
            actor.PerkLocks.Lock(504, 0, DateTime.UtcNow);
            Assert.IsFalse(target.Buffs.Any(b => b.Id == 209883));
            Assert.IsTrue(target.Buffs.Any(b => b.Id == 225875));
            Assert.AreEqual(ItemUseStart.Rejected, fixture.Uses.TryBeginPerkAction(actor, findTheFlaw));
            actor.PerkLocks.Lock(501, 0, DateTime.UtcNow);
            Assert.AreNotEqual(ItemUseStart.Rejected, fixture.Uses.TryBeginPerkAction(actor, fixture.Hash));
            fixture.Uses.Tick(61);
            Assert.AreNotEqual(ItemUseStart.Rejected, fixture.Uses.TryBeginPerkAction(actor, findTheFlaw));
        }

        [TestMethod]
        [DataRow(721, 200)]
        [DataRow(729, 1500)]
        public void SpiritOfBlessingHealsCasterWithoutAPet(int rank, int heal)
        {
            using var fixture = new PerkFixture(241166, "STOB", rank, firstRank: 720);
            var caster = fixture.Actor;
            caster.Stats.Set(CharacterStat.Profession, (int)Profession.Metaphysicist);
            caster.Stats.Set(CharacterStat.Health, Health - 3000);
            caster.Stats.Set(CharacterStat.MaxNCU, 500);
            Assert.AreNotEqual(ItemUseStart.Rejected, fixture.Uses.TryBeginPerkAction(caster, fixture.Hash));
            fixture.Uses.Tick(601);
            Assert.AreEqual(Health - 3000 + heal, caster.Stats.Get(CharacterStat.Health));
            Assert.AreEqual(Health, fixture.Target.Stats.Get(CharacterStat.Health));
        }

        sealed class PerkFixture : IDisposable
        {
            readonly TriggerTestWorld _world;
            readonly ItemBuilder _builder;
            readonly RecordingZoneSession _session = new() { State = SessionState.InPlay };
            public Player Actor { get; }
            public NpcCharacter Target { get; }
            public int Hash { get; }
            public ItemUseService Uses { get; }
            public TemplateActionMessage[] Performed => _session.Sent.OfType<TemplateActionMessage>()
                .Where(m => m.Action == TemplateActionType.PerkAction).ToArray();

            public PerkFixture(int id, string hash, int rank, int? firstRank = null)
            {
                Hash = PerkActionCatalog.PackHash(hash);
                Assert.IsTrue(Actions.Value.TryGet(Hash, out var definition));
                Assert.AreEqual(id, definition.ActionId);
                var builder = _builder = new ItemBuilder(RequirementMaskTests.Catalog, new StubLogger());
                _world = new TriggerTestWorld(items: builder);
                Uses = new ItemUseService(_world.Playfield, new StubLogger(),
                    _world.Playfield.GetRequiredService<InventoryMoveService>(), new StubInventoryRepository(), builder);
                Actor = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 10 },
                    new StubLogger(), builder)
                {
                    Playfield = _world.Playfield,
                    PerkCatalog = Ranks.Value,
                    PerkActionCatalog = Actions.Value,
                    Session = _session
                };
                _session.BindPlayer(Actor);
                Actor.Inventory.Apply(new CharacterHydrationResult(), Actor.Identity.Instance, builder);
                Actor.Stats.Set(CharacterStat.Level, 220);
                Actor.Stats.Set(CharacterStat.MaxHealth, Health);
                Actor.Stats.Set(CharacterStat.Health, Health);
                Actor.Stats.Set(CharacterStat.CurrentNano, 1000);
                Actor.Stats.Set(CharacterStat.AMSModifier, 10000);
                _world.Registry.Register(Actor);
                _world.Locality.RegisterDynel(Actor);
                Target = AddTarget(11);
                Actor.SetTarget(Target.Identity);
                int first = firstRank ?? (rank >= 1170 ? 1170 : 1140);
                Actor.LoadTrainedPerks(Enumerable.Range(first, rank - first + 1));
                Assert.IsTrue(Actor.PerkActions.Any(a => a.Hash == Hash && a.ActionTemplateId == id));
                _session.Sent.Clear();
            }

            public NpcCharacter AddTarget(int id)
            {
                var target = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = id }, _builder)
                {
                    Playfield = _world.Playfield, Attackable = true
                };
                target.Stats.Set(CharacterStat.Level, 210);
                target.Stats.Set(CharacterStat.MaxHealth, Health);
                target.Stats.Set(CharacterStat.Health, Health);
                target.Stats.Set(CharacterStat.MaxNCU, 500);
                _world.Registry.Register(target);
                _world.Locality.RegisterDynel(target);
                return target;
            }

            public void SetWeapon(int bits) => Actor.Stats.Set(CharacterStat.EquippedWeapons, bits);

            public void AssertNoEffects()
            {
                Assert.AreEqual(0, Performed.Length);
                Assert.AreEqual(Health, Target.Stats.Get(CharacterStat.Health));
                Assert.AreEqual(Health, Actor.Stats.Get(CharacterStat.Health));
                Assert.AreEqual(1000, Actor.Stats.Get(CharacterStat.CurrentNano));
                Assert.AreEqual(0, Target.Buffs.Count);
                Assert.AreEqual(0, Actor.Buffs.Count);
            }

            public void AssertLock(int rank, int seconds)
            {
                Assert.IsTrue(Actor.PerkLocks.TryGet(rank, out _, out var duration));
                Assert.AreEqual(TimeSpan.FromSeconds(seconds), duration);
                var message = _session.Sent.OfType<CharacterActionMessage>()
                    .Single(m => m.Action == CharacterActionType.PerkUnavailable);
                Assert.AreEqual(rank, message.Parameter1);
                Assert.AreEqual(seconds, message.Parameter2);
            }

            public void Dispose() => _world.Dispose();
        }
    }
}
