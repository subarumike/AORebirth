namespace ZoneEngine_New.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    using AORebirth.Core.GameData;
    using AORebirth.Enums;

    using Microsoft.VisualStudio.TestTools.UnitTesting;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Nanos;
    using ZoneEngine_New.Core.Playfield.Locality;

    [TestClass]
    public sealed class HitProcTests
    {
        const int ProcNanoId = 204830;
        const int ChancePercent = 80;

        [TestMethod]
        public void OnHitCastChanceLandsNanoOnTheCharacterWhoWasHit()
        {
            var items = new StubItemBuilder().Add(DamageNano(ProcNanoId, damage: 25));
            NpcCharacter attacker = Attacker(items);
            attacker.Stats.Set(CharacterStat.MaxHealth, 100);
            attacker.Stats.Set(CharacterStat.Health, 100);
            Player target = Victim(health: 100);

            Assert.IsTrue(Swing(attacker, target, items, roll: 80));
            Assert.AreEqual(75, target.Stats.GetOrZero(CharacterStat.Health));
            Assert.AreEqual(100, attacker.Stats.GetOrZero(CharacterStat.Health));
        }

        [TestMethod]
        public void OnHitCastChanceMissesWhenTheRollExceedsTheChance()
        {
            var items = new StubItemBuilder().Add(DamageNano(ProcNanoId, damage: 25));
            NpcCharacter attacker = Attacker(items);
            Player target = Victim(health: 100);

            Assert.IsTrue(Swing(attacker, target, items, roll: 81));
            Assert.AreEqual(100, target.Stats.GetOrZero(CharacterStat.Health));
        }

        [TestMethod]
        public void OnHitCastChanceAimedAtTheUserLandsOnTheAttacker()
        {
            const int healNanoId = 204831;
            var items = new StubItemBuilder().Add(HealNano(healNanoId, heal: 25));
            NpcCharacter attacker = Attacker(items);
            attacker.Stats.Set(CharacterStat.MaxHealth, 100);
            attacker.Stats.Set(CharacterStat.Health, 50);
            Player target = Victim(health: 100);

            Assert.IsTrue(Swing(attacker, target, items, roll: 1, applyOn: ItemTarget.User, nanoId: healNanoId));
            Assert.AreEqual(100, target.Stats.GetOrZero(CharacterStat.Health));
            Assert.AreEqual(75, attacker.Stats.GetOrZero(CharacterStat.Health));
        }

        [DataTestMethod]
        [DataRow(250469, 24)]
        [DataRow(250472, 42)]
        public void SectorSevenGloryLandsOnWeaponUserAndExpires(int nanoId, int offense)
        {
            var items = new StubItemBuilder().Add(TestNanos.Create(nanoId, durationCentiseconds: 10000, strain: 791,
                modifiers:
                [
                    new ItemSpell
                    {
                        FunctionType = (int)FunctionType.Skill,
                        Target = (int)ItemTarget.Wearer,
                        Arguments = [(int)CharacterStat.AMSModifier, offense]
                    }
                ]));
            NpcCharacter attacker = Attacker(items);
            attacker.Stats.Set(CharacterStat.MaxNCU, 60);
            using var world = new TriggerTestWorld(items: items);
            attacker.Playfield = world.Playfield;
            world.Registry.Register(attacker);
            Player target = world.Second;
            target.Stats.Set(CharacterStat.MaxNCU, 60);
            attacker.SetFightingTarget(target.Identity);

            Assert.IsTrue(Swing(attacker, target, items, roll: 6, applyOn: ItemTarget.Fightingtarget, nanoId: nanoId, chance: 5));
            Assert.IsFalse(attacker.TryGetBuff(nanoId, out _));
            Assert.IsFalse(target.TryGetBuff(nanoId, out _));

            Assert.IsTrue(Swing(attacker, target, items, roll: 5, applyOn: ItemTarget.Fightingtarget, nanoId: nanoId, chance: 5));
            Assert.IsTrue(attacker.TryGetBuff(nanoId, out Buff? buff));
            Assert.AreEqual(attacker.Identity, buff!.Source);
            Assert.IsFalse(target.TryGetBuff(nanoId, out _));
            world.OnTick(() => world.Playfield.RebasePendingStats(attacker));
            Assert.AreEqual(offense, attacker.Stats.GetOrZero(CharacterStat.AMSModifier));
            Assert.AreEqual(0, target.Stats.GetOrZero(CharacterStat.AMSModifier));

            NanoRuntime.Tick(attacker, buff.ExpiresAtUtc);
            world.OnTick(() => world.Playfield.RebasePendingStats(attacker));
            Assert.IsFalse(attacker.TryGetBuff(nanoId, out _));
            Assert.AreEqual(0, attacker.Stats.GetOrZero(CharacterStat.AMSModifier));
        }

        [TestMethod]
        public void FerociousHitsUsesTheHolderOnlyForTheRegisteredOffensiveProc()
        {
            const int registration = 263366, child = 266724;
            var catalog = new ItemTemplateCatalog(
                new StubGameData(HashItemCatalog.Parse("{}"), rootPath: GameDataPaths.ResolveRuntimeRoot()), new StubLogger());
            var items = new ItemBuilder(catalog, new StubLogger());
            using var world = new TriggerTestWorld(items: items);
            ((StubGameData)world.Playfield.GetRequiredService<IGameData>()).AllowMissingXpLevels = true;
            Player holder = world.First;
            holder.Stats.Set(CharacterStat.MaxNCU, 100);
            var opponent = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 100 }, items)
                { Playfield = world.Playfield, Attackable = true };
            world.Registry.Register(opponent);
            NanoSpell nano = NanoSpell.From(items.CreateTemplate(child, child, 1));
            Assert.IsTrue(nano.IsHostile);
            Assert.IsTrue(nano.IsSelfOnly);
            Assert.AreEqual(8, nano.SpellList[EventType.OnUse].Count);
            var parent = NanoSpell.From(items.CreateTemplate(registration, registration, 1));
            holder.TryApplyBuff(parent, holder.Identity, DateTime.UtcNow, out Buff? active, out _);
            Assert.IsNotNull(active);
            ProcRules.OnWeaponHit(holder, opponent, null, () => 5);
            Assert.IsFalse(holder.TryGetBuff(child, out _));
            Assert.IsFalse(opponent.TryGetBuff(child, out _));
            ProcRules.OnWeaponHit(holder, opponent, null, () => 4);
            Assert.IsTrue(holder.TryGetBuff(child, out Buff? proc));
            Assert.AreEqual(holder.Identity, proc!.Source);
            Assert.IsFalse(opponent.TryGetBuff(child, out _));
            // Player modifier recalculation runs on the playfield tick after NCU admission.
            world.PublishPendingStats(holder);
            foreach (ItemSpell effect in nano.SpellList[EventType.OnUse])
            {
                Assert.IsTrue(effect.TryReadInt(0, out int stat));
                Assert.AreEqual(15, holder.Stats.GetOrZero((CharacterStat)stat));
                Assert.AreEqual(0, opponent.Stats.GetOrZero((CharacterStat)stat));
            }
            NanoRuntime.Tick(holder, proc.ExpiresAtUtc);
            world.PublishPendingStats(holder);
            Assert.IsFalse(holder.TryGetBuff(child, out _));
            Assert.AreEqual(0, holder.Stats.GetOrZero(CharacterStat.MeleeDamageModifier));

            // The same hostile template on an unrelated weapon still uses the opponent.
            var weapon = TestWorld.CreateItem();
            weapon.Definition.SpellList[EventType.OnHit] =
            [
                new ItemSpell { FunctionType = (int)FunctionType.AddOffProc, Arguments = [100, child] }
            ];
            ProcRules.OnWeaponHit(holder, opponent, weapon, () => 99);
            Assert.IsFalse(holder.TryGetBuff(child, out _));
            Assert.IsTrue(opponent.TryGetBuff(child, out _));
        }

        [TestMethod]
        public void SectorSevenGloryMatchesAllSixteenAuthoredWeaponTemplates()
        {
            var catalog = new ItemTemplateCatalog(
                new StubGameData(HashItemCatalog.Parse("{}"), rootPath: GameDataPaths.ResolveRuntimeRoot()), new StubLogger());
            var items = new ItemBuilder(catalog, new StubLogger());
            using var world = new TriggerTestWorld(items: items);
            ((StubGameData)world.Playfield.GetRequiredService<IGameData>()).AllowMissingXpLevels = true;
            for (int id = 288283; id <= 288298; id++)
            {
                ItemTemplate weapon = items.CreateTemplate(id, id, quality: 1);
                Assert.AreEqual(id, weapon.Id);
                List<ItemSpell> procs = weapon.SpellList[EventType.OnHit];
                Assert.AreEqual(2, procs.Count);
                for (int i = 0; i < procs.Count; i++)
                {
                    Assert.IsTrue(procs[i].Is(FunctionType.CastChance));
                    Assert.AreEqual((int)ItemTarget.Fightingtarget, procs[i].Target);
                    Assert.IsTrue(procs[i].TryReadInt(0, out int nanoId));
                    Assert.AreEqual(i == 0 ? 250469 : 250472, nanoId);
                    Assert.IsTrue(procs[i].TryReadInt(1, out int chance));
                    Assert.AreEqual(5, chance);
                }

                Player attacker = world.AddPlayer(id);
                attacker.Stats.Set(CharacterStat.MaxNCU, 60);
                var opponent = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = id + 100 }, items)
                {
                    Playfield = world.Playfield
                };
                world.Registry.Register(opponent);
                attacker.SetFightingTarget(opponent.Identity);
                Assert.IsTrue(weapon.ExecuteSpells(EventType.OnHit, opponent, new StubInventoryRepository(), items,
                    new SpellCriteria { NextRoll = () => 5 }, source: attacker));
                Assert.IsTrue(attacker.TryGetBuff(250472, out Buff? glory));
                Assert.AreEqual(attacker.Identity, glory!.Source);
                world.PublishPendingStats(attacker);
                Assert.AreEqual(42, attacker.Stats.GetOrZero(CharacterStat.AMSModifier));
                Assert.AreEqual(0, opponent.Stats.GetOrZero(CharacterStat.AMSModifier));
                Assert.IsFalse(opponent.TryGetBuff(250469, out _));
                Assert.IsFalse(opponent.TryGetBuff(250472, out _));
            }
        }

        [TestMethod]
        public void OnHitBuffProcIsAnnouncedToOtherPlayers()
        {
            const int buffId = 204832;
            const int duration = 6000;
            var items = new StubItemBuilder().Add(TestNanos.Create(buffId, durationCentiseconds: duration, ncuCost: 10));
            NpcCharacter attacker = Attacker(items);
            Player target = WatchedPlayer(2, maxNcu: 60);
            Player watcher = WatchedPlayer(4, maxNcu: 60);
            ShareCell(target, watcher);

            Assert.IsTrue(Swing(attacker, target, items, roll: 1, nanoId: buffId));
            Assert.AreEqual(1, target.Buffs.Count);

            CharacterActionMessage announced = DurationMessages(watcher).Single();
            Assert.AreEqual(target.Identity, announced.Identity);
            Assert.AreEqual(IdentityType.NanoProgram, announced.Target.Type);
            Assert.AreEqual(buffId, announced.Target.Instance);
            Assert.AreEqual(attacker.Identity.Instance, announced.Parameter1);
            Assert.AreEqual(duration, announced.Parameter2);
            Assert.AreEqual(1, DurationMessages(target).Count());

            DateTime landedAt = DateTime.UtcNow;
            ((InventoryActionTests.Session)target.Session!).Messages.Clear();
            ((InventoryActionTests.Session)watcher.Session!).Messages.Clear();
            NanoRuntime.Tick(target, landedAt.AddSeconds(61));

            Assert.AreEqual(0, target.Buffs.Count);
            BuffMessage cleared = ((InventoryActionTests.Session)watcher.Session).Messages.OfType<BuffMessage>().Single();
            Assert.AreEqual(target.Identity, cleared.Identity);
            Assert.AreEqual(0, cleared.Action);
            Assert.AreEqual(buffId, cleared.NanoProgram.Instance);
            Assert.AreEqual(1, ((InventoryActionTests.Session)target.Session).Messages.OfType<BuffMessage>().Count());
        }

        [TestMethod]
        [DataRow(267141, 267142)]
        [DataRow(267154, 267155)]
        public void NativeWeaponNcuProcClearsUnambiguousSchools(int low, int high)
        {
            var catalog = new ItemTemplateCatalog(
                new StubGameData(HashItemCatalog.Parse("{}"), rootPath: GameDataPaths.ResolveRuntimeRoot()), new StubLogger());
            var items = new ItemBuilder(catalog, new StubLogger());
            ItemTemplate weapon = items.CreateTemplate(low, high, quality: 300);
            ItemSpell proc = weapon.SpellList[EventType.OnHit].Single();
            Assert.IsTrue(proc.Is(FunctionType.CastChance));
            Assert.IsTrue(proc.TryReadInt(0, out int nanoId));
            Assert.AreEqual(267144, nanoId);
            Assert.IsTrue(proc.TryReadInt(1, out int chance));
            Assert.AreEqual(100, chance);

            Player target = WatchedPlayer(2, maxNcu: 300);
            Player watcher = WatchedPlayer(4, maxNcu: 300);
            ShareCell(target, watcher);
            NpcCharacter attacker = Attacker(new StubItemBuilder());
            ApplySchoolNano(target, id: 21, school: 2, cost: 79, offense: 17);
            ApplySchoolNano(target, id: 22, school: 2, cost: 10);
            ApplySchoolNano(target, id: 23, school: 2, cost: 11);
            ApplySchoolNano(target, id: 24, school: 3, cost: 10, flags: NanoFlags.IsHostile);
            ApplySchoolNano(target, id: 25, school: 2, cost: 80);
            ApplySchoolNano(target, id: 26, school: 1, cost: 5);
            Assert.AreEqual(185, target.UsedNcu);
            Assert.AreEqual(17, target.Stats.GetOrZero(CharacterStat.AMSModifier));

            Assert.IsTrue(weapon.ExecuteSpells(EventType.OnHit, target, new StubInventoryRepository(), items,
                new SpellCriteria { NextRoll = () => 100 }, source: attacker));

            CollectionAssert.AreEquivalent(new[] { 25, 26 }, target.Buffs.Select(buff => buff.Id).ToArray());
            Assert.AreEqual(85, target.UsedNcu);
            Assert.AreEqual(0, target.Stats.GetOrZero(CharacterStat.AMSModifier));
            foreach (Player recipient in new[] { target, watcher })
            {
                var session = (InventoryActionTests.Session)recipient.Session!;
                CollectionAssert.AreEquivalent(new[] { 21, 22, 23, 24 }, session.Messages.OfType<BuffMessage>()
                    .Where(message => message.Action == 0 && message.Identity == target.Identity)
                    .Select(message => message.NanoProgram.Instance).ToArray());
            }
        }

        [TestMethod]
        public void NativeRemoveNanoEffectsLeavesSchoolUnchangedWhenSelectionOrderMatters()
        {
            Player target = WatchedPlayer(2, maxNcu: 60);
            for (int id = 21; id <= 24; id++)
                ApplySchoolNano(target, id, school: 2, cost: id - 20);
            var items = new StubItemBuilder();

            Assert.IsFalse(ItemUseFunctions.TryExecute(1, target, target, SchoolStrip(15, 2, 3),
                new StubInventoryRepository(), items));
            Assert.AreEqual(4, target.Buffs.Count);
            Assert.AreEqual(10, target.UsedNcu);
            Assert.IsFalse(((InventoryActionTests.Session)target.Session!).Messages.OfType<BuffMessage>().Any());
        }

        [TestMethod]
        public void NativeRemoveNanoEffectsInterpolatesPowerBlastNcuCeiling()
        {
            var catalog = new ItemTemplateCatalog(
                new StubGameData(HashItemCatalog.Parse("{}"), rootPath: GameDataPaths.ResolveRuntimeRoot()), new StubLogger());
            var items = new ItemBuilder(catalog, new StubLogger());
            ItemTemplate powerBlast = items.CreateTemplate(lowId: 226506, highId: 226507, quality: 250);
            ItemSpell[] stripRows = powerBlast.SpellList[EventType.OnUse]
                .Where(spell => spell.Is(FunctionType.RemoveNanoEffects)).ToArray();

            Assert.AreEqual(2, stripRows.Length);
            CollectionAssert.AreEqual(new object[] { 11, 3, 1 }, stripRows[0].Arguments.ToArray());
            CollectionAssert.AreEqual(new object[] { 11, 2, 1 }, stripRows[1].Arguments.ToArray());
        }

        [TestMethod]
        [DataRow(1, NanoFlags.NotRemovable)]
        [DataRow(1, NanoFlags.NoRemoveNoNCUFriendly)]
        [DataRow(0, NanoFlags.None)]
        public void NativeRemoveNanoEffectsLeavesSchoolUnchangedForUnresolvedEligibility(int cost, NanoFlags flags)
        {
            Player target = WatchedPlayer(2, maxNcu: 60);
            ApplySchoolNano(target, id: 21, school: 2, cost: 10);
            ApplySchoolNano(target, id: 22, school: 2, cost, flags);

            Assert.IsFalse(ItemUseFunctions.TryExecute(1, target, target, SchoolStrip(15, 2, 3),
                new StubInventoryRepository(), new StubItemBuilder()));
            Assert.AreEqual(2, target.Buffs.Count);
            Assert.IsFalse(((InventoryActionTests.Session)target.Session!).Messages.OfType<BuffMessage>().Any());
        }

        [TestMethod]
        public void NativeRemoveNanoEffectsUsesItsAuthoredRecipient()
        {
            Player caster = WatchedPlayer(1, maxNcu: 60);
            Player target = WatchedPlayer(2, maxNcu: 60);
            ApplySchoolNano(caster, id: 21, school: 1, cost: 10);
            ApplySchoolNano(target, id: 21, school: 1, cost: 10);

            var item = new ItemTemplate
            {
                SpellList = new Dictionary<EventType, List<ItemSpell>>
                {
                    [EventType.OnUse] = [SchoolStrip(15, 1, 6, ItemTarget.User)]
                }
            };
            Assert.IsTrue(item.ExecuteOnUseSpells(target, new StubInventoryRepository(), new StubItemBuilder(), source: caster));
            Assert.AreEqual(0, caster.UsedNcu);
            Assert.AreEqual(10, target.UsedNcu);
        }

        static ItemSpell SchoolStrip(int ncuLimit, int school, int count, ItemTarget target = ItemTarget.Target)
            => new() { FunctionType = (int)FunctionType.RemoveNanoEffects, Target = (int)target, Arguments = [ncuLimit, school, count] };

        static void ApplySchoolNano(Player player, int id, int school, int cost, NanoFlags flags = NanoFlags.None, int offense = 0)
        {
            NanoSpell nano = TestNanos.Create(id, ncuCost: cost, flags: flags,
                modifiers:
                [
                    new ItemSpell
                    {
                        FunctionType = (int)FunctionType.Skill,
                        Target = (int)ItemTarget.Target,
                        Arguments = [(int)CharacterStat.AMSModifier, offense]
                    }
                ]);
            nano.Stats[CharacterStat.School] = school;
            player.TryApplyBuff(nano, player.Identity, DateTime.UtcNow, out Buff? applied, out _);
            Assert.IsNotNull(applied);
        }

        static bool Swing(
            NpcCharacter attacker,
            Player target,
            StubItemBuilder items,
            int roll,
            ItemTarget applyOn = ItemTarget.Target,
            int nanoId = ProcNanoId,
            int chance = ChancePercent)
        {
            var weapon = new ItemTemplate
            {
                Id = 205012,
                SpellList = new Dictionary<EventType, List<ItemSpell>>
                {
                    [EventType.OnHit] =
                    [
                        new ItemSpell
                        {
                            FunctionType = (int)FunctionType.CastChance,
                            Target = (int)applyOn,
                            Arguments = [nanoId, chance]
                        }
                    ]
                }
            };

            return weapon.ExecuteSpells(
                EventType.OnHit,
                target,
                new StubInventoryRepository(),
                items,
                new SpellCriteria { NextRoll = () => roll },
                source: attacker);
        }

        static NpcCharacter Attacker(StubItemBuilder items)
            => new(new Identity { Type = IdentityType.CanbeAffected, Instance = 3 }, items);

        static Player Victim(int health)
        {
            Player player = TestWorld.CreatePlayer(2);
            player.Stats.Set(CharacterStat.MaxHealth, health);
            player.Stats.Set(CharacterStat.Health, health);
            return player;
        }

        static Player WatchedPlayer(int id, int maxNcu)
        {
            Player player = TestWorld.CreatePlayer(id);
            player.Stats.Set(CharacterStat.MaxNCU, maxNcu);
            var session = new InventoryActionTests.Session();
            session.BindPlayer(player);
            player.Session = session;
            return player;
        }

        static void ShareCell(params Dynel[] dynels)
        {
            Cell cell = new CellGrid(null, visibilityNeighborLevel: 0).ResolveCell(default);
            for (int i = 0; i < dynels.Length; i++)
            {
                cell.Add(dynels[i]);
                dynels[i].Cell = cell;
            }
        }

        static IEnumerable<CharacterActionMessage> DurationMessages(Player player)
            => ((InventoryActionTests.Session)player.Session!).Messages
                .OfType<CharacterActionMessage>()
                .Where(message => message.Action == CharacterActionType.SetNanoDuration);

        static NanoSpell DamageNano(int id, int damage)
            => TestNanos.Create(
                id,
                durationCentiseconds: 0,
                can: CanFlags.ApplyOnHostile,
                modifiers:
                [
                    new ItemSpell
                    {
                        FunctionType = (int)FunctionType.Hit,
                        Arguments = [(int)CharacterStat.Health, -damage, -damage]
                    }
                ]);

        static NanoSpell HealNano(int id, int heal)
            => TestNanos.Create(
                id,
                durationCentiseconds: 0,
                can: CanFlags.ApplyOnSelf,
                modifiers:
                [
                    new ItemSpell
                    {
                        FunctionType = (int)FunctionType.Hit,
                        Arguments = [(int)CharacterStat.Health, heal, heal]
                    }
                ]);
    }
}
