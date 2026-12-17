namespace ZoneEngine_New.Tests
{
    using AORebirth.Enums;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using SmokeLounge.AOtomation.Messaging.GameData;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.WorldSimulation;

    [TestClass]
    public sealed class RequirementRoleTests
    {
        [TestMethod]
        public void OutsideServiceWaivesCasterThresholdsButCannotWaiveAnUnknownPredicate()
        {
            var action = new ItemAction { ActionType = (int)ActionType.ToUse,
                Requirements = [Row(Operator.GreaterThan, 100), Row(Operator.OnTarget),
                    Row(Operator.EqualTo, 7), Row(Operator.And)] };
            var template = new ItemTemplate { Actions = [action] };
            bool Allowed(int value) => template.MeetsTargetActionRequirements(ActionType.ToUse, Subject(1), Subject(value));
            Assert.IsTrue(Allowed(7));
            Assert.IsFalse(Allowed(6));
            action.Requirements[0] = Row((Operator)86);
            Assert.IsFalse(Allowed(7));
        }

        [TestMethod]
        [DataRow(86, 2)]
        [DataRow((int)Operator.False, 1)]
        public void AbortedEffectPreservesSignalButOrdinaryFalseConsumesIt(int op, int expectedState)
        {
            var states = new System.Collections.Generic.Dictionary<int, StaticObjectState>
            {
                [1] = new([], [], [new(2, [new(20, 1024, 0)])]),
                [2] = new([], [], [])
            };
            using var world = new TriggerTestWorld(new StaticObjectStateMachineCatalog([
                new(71, 1, states, "Signal admission test")], []));
            var effect = new ItemSpell { FunctionType = (int)FunctionType.Set, Target = 1, TickCount = 1,
                Arguments = [(int)CharacterStat.Level, 73],
                Requirements = [Row(Operator.Signal, 0, (CharacterStat)1024), Row((Operator)op), Row(Operator.And)] };
            var machine = world.Add(10, 0, 0, 0, effect);
            machine.Stats.Set(CharacterStat.StateMachine, 71);
            world.Triggers.Initialize();
            var actor = world.First;
            var context = new AreaTriggerContext(machine, actor, actor, actor, actor.Session);
            foreach (int signal in new[] { 1024, 2 })
                Assert.IsTrue(world.Triggers.TryExecute(new ItemSpell { FunctionType = (int)FunctionType.AreaTrigger,
                    Target = 1, TickCount = 1, Arguments = [signal, 1] }, context));
            world.Tick(0.05);
            Assert.AreEqual(expectedState, machine.Stats.GetOrZero(CharacterStat.State));
            Assert.AreNotEqual(73, machine.Stats.GetOrZero(CharacterStat.Level));
        }

        [TestMethod]
        public void CatalogProgramsReachABooleanOrAbortWithExplicitRoles()
        {
            // A deterministic binding probe, not permission to use a template.
            // Run the actual post-deserialization fold without spending or rolling.
            using var world = new TriggerTestWorld();
            var actor = world.First;
            var patient = world.Second;
            actor.Stats.Set(CharacterStat.Intelligence, 10);
            actor.Stats.Set(CharacterStat.Psychic, 9);
            var point = world.Add(10, 0, 0, 0);
            actor.Stats.Set(CharacterStat.SecondaryItemType, (int)point.Identity.Type);
            actor.Stats.Set(CharacterStat.SecondaryItemInstance, point.Identity.Instance);
            var user = new RequirementSubject(stat => actor.Stats.Get(stat),
                ItemTemplate.WithActionTarget(actor.ResolveRequirement, actor, patient));
            var target = new RequirementSubject(stat => patient.Stats.Get(stat),
                ItemTemplate.WithActionTarget(patient.ResolveRequirement, actor, patient));
            int templates = 0, programs = 0, words = 0, bound = 0;
            var path = System.IO.Path.Combine(AORebirth.Core.GameData.GameDataPaths.ResolveRuntimeRoot(),
                AORebirth.Core.GameData.GameDataPaths.ItemsFileName);
            foreach (var dat in ZoneEngine_New.Core.Inventory.Dat.ItemsDatReader.Read(path))
            {
                templates++;
                var item = ZoneEngine_New.Core.Inventory.Dat.DatItemMapper.ToTemplate(dat, dat.Name ?? string.Empty);
                foreach (var action in item.Actions)
                    Inspect(action.Requirements);
                foreach (var group in item.SpellList.Values)
                    foreach (var effect in group)
                        Inspect(effect.Requirements);
            }
            Assert.AreEqual(131807, templates);
            Assert.AreEqual(131445, programs);
            Assert.AreEqual(566242, words);
            // Independent 051 replay with explicit input stats and secondary actor,
            // but no active slot, selected identity, auxiliary or raid manager.
            Assert.IsNull(actor.ResolveRequirement(new ItemRequirement { Operator = 121 }));
            Assert.AreEqual(130310, bound);

            void Inspect(System.Collections.Generic.List<ItemRequirement> rows)
            {
                if (rows.Count == 0)
                    return;
                programs++;
                words += rows.Count;
                var roles = new ItemTemplate.RequirementContext(user, user, target, user,
                    ItemTemplate.SecondarySubject(actor, rows));
                if (ItemTemplate.EvaluateProgram(rows, roles, bindingsOnly: true).HasValue)
                    bound++;
            }
        }

        [TestMethod]
        public void AdmittedModifierDoesNotReevaluateWithoutItsCaster()
        {
            using var world = new TriggerTestWorld();
            var user = world.First;
            var patient = world.Second;
            user.Stats.Set(CharacterStat.Strength, 21);
            patient.Stats.Set(CharacterStat.Strength, 3);
            var template = new ItemTemplate();
            template.SpellList[EventType.OnUse] = [
                new ItemSpell { FunctionType = (int)FunctionType.Modify, Target = (int)ItemTarget.Target,
                    Arguments = [(int)CharacterStat.Strength, 4],
                    Requirements = [Row(Operator.OnCaster), Row(Operator.EqualTo, 21)] }
            ];
            Assert.IsTrue(template.ExecuteOnUseSpells(patient, new StubInventoryRepository(), new StubItemBuilder(),
                source: user));
            Assert.AreEqual(7, patient.Stats.Get(CharacterStat.Strength));
            Assert.AreEqual(21, user.Stats.Get(CharacterStat.Strength));
            Assert.IsFalse(template.ExecuteOnUseSpells(patient, new StubInventoryRepository(), new StubItemBuilder()));
        }

        [TestMethod]
        public void MissingActionTargetCannotPassByNegation()
        {
            var owner = new object();
            var comparison = Row(Operator.IsSameAs, 3, (CharacterStat)1);
            bool CanUse(object? target) => ItemTemplate.MeetsRequirements([comparison, Row(Operator.Not)],
                _ => 0, ItemTemplate.WithActionTarget(null, owner, target));
            Assert.IsFalse(CanUse(null));
            Assert.IsFalse(CanUse(owner));
            Assert.IsTrue(CanUse(new object()));
        }

        static ItemRequirement Row(Operator op, int value = 0, CharacterStat stat = CharacterStat.Strength)
            => new() { Operator = (int)op, StatNumber = (int)stat, Value = value };

        static RequirementSubject Subject(int value) => new(_ => value);

        [TestMethod]
        public void SelectionPersistsAcrossLinksAndReturnsToInitialRegardlessOfLastSelection()
        {
            var self = Subject(1);
            Assert.IsTrue(ItemTemplate.MeetsRequirements([
                Row(Operator.OnTarget), Row(Operator.EqualTo, 3), Row(Operator.GreaterThan, 2), Row(Operator.And),
                Row(Operator.LessThan, 4), Row(Operator.And),
                Row(Operator.OnCaster), Row(Operator.EqualTo, 5), Row(Operator.And),
                Row(Operator.OnUser), Row(Operator.EqualTo, 2), Row(Operator.And),
                Row(Operator.OnSecondaryItem), Row(Operator.EqualTo, 4), Row(Operator.And),
                Row(Operator.OnSelf), Row(Operator.EqualTo, 1), Row(Operator.And)
            ], self, Subject(2), Subject(3), caster: Subject(5), secondaryItem: Subject(4)));
            Assert.IsTrue(ItemTemplate.MeetsRequirements([
                Row(Operator.OnTarget), Row(Operator.EqualTo, 3), Row(Operator.EqualTo, 3)
            ], self, null, Subject(3)));
        }

        [TestMethod]
        [DataRow(Operator.OnTarget)]
        [DataRow(Operator.OnUser)]
        [DataRow(Operator.OnSecondaryItem)]
        [DataRow(Operator.OnCaster)]
        [DataRow(Operator.OnFightingTarget)]
        public void MissingRoleCannotBeInvertedIgnoredOrHiddenInDisjunction(Operator selector)
        {
            var context = new ItemTemplate.RequirementContext(Subject(1), null, null);
            Assert.IsNull(ItemTemplate.EvaluateProgram([Row(Operator.True), Row(selector)], context));
            Assert.IsNull(ItemTemplate.EvaluateProgram([
                Row(Operator.True), Row(selector), Row(Operator.False), Row(Operator.Not), Row(Operator.Or)
            ], context));
        }

        [TestMethod]
        public void FightingRoleIsNotAnAliasForTheSuppliedTargetAndUserIsNotImplicitCaster()
        {
            Assert.IsFalse(ItemTemplate.MeetsRequirements(
                [Row(Operator.OnFightingTarget), Row(Operator.True)], Subject(1), Subject(2), Subject(3)));
            Assert.IsFalse(ItemTemplate.MeetsRequirements(
                [Row(Operator.OnCaster), Row(Operator.True)], Subject(1), Subject(2), Subject(3)));
        }

        [TestMethod]
        public void UnknownIsAnAbortButKnownFalseIsAnInvertibleOperand()
        {
            var unknown = Row((Operator)86);
            Assert.IsFalse(ItemTemplate.MeetsRequirements([unknown, Row(Operator.Not)], _ => 0));
            Assert.IsFalse(ItemTemplate.MeetsRequirements(
                [Row(Operator.True), unknown, Row(Operator.Or)], _ => 0));
            Assert.IsTrue(ItemTemplate.MeetsRequirements(
                [Row(Operator.False), Row(Operator.Not)], _ => 0));
            Assert.IsFalse(ItemTemplate.MeetsRequirements([Row(Operator.Not), Row(Operator.Not)], _ => 0));
            unknown.ChildOperator = (int)Operator.Or;
            Assert.IsFalse(ItemTemplate.MeetsRequirements([Row(Operator.True), unknown], _ => 0));
        }

        [TestMethod]
        public void TargetNeverBorrowsInitialActorStateAndEventRollStaysWithEvent()
        {
            var target = Row(Operator.OnTarget);
            var state = Row(Operator.HasRunningNano, 10);
            Assert.IsFalse(ItemTemplate.MeetsRequirements([target, state], _ => 1, _ => true, _ => 1));
            Assert.IsTrue(ItemTemplate.MeetsRequirements([target, state], _ => 1, _ => false, _ => 1, _ => true));
            Assert.IsTrue(ItemTemplate.MeetsRequirements([
                target, Row(Operator.EqualTo, 73, CharacterStat.LastRnd), Row(Operator.EqualTo, 9), Row(Operator.And)
            ], Subject(73), null, Subject(9)));
        }

        [TestMethod]
        public void NestedPostfixUsesSignedOperandsAndEagerOrder()
        {
            var sequence = new System.Collections.Generic.List<int>();
            bool? Record(ItemRequirement row) { sequence.Add(row.Value); return null; }
            Assert.IsTrue(ItemTemplate.MeetsRequirements([
                Row(Operator.EqualTo, -7), Row(Operator.GreaterThan, -7), Row(Operator.Or),
                Row(Operator.LessThan, int.MinValue), Row(Operator.Not), Row(Operator.And)
            ], _ => -7, Record));
            CollectionAssert.AreEqual(new[] { -7, -7, int.MinValue }, sequence);
            Assert.IsFalse(ItemTemplate.MeetsRequirements([Row(Operator.GreaterThan, int.MaxValue)], _ => int.MaxValue));
            Assert.IsTrue(ItemTemplate.MeetsRequirements([Row(Operator.LessThan, -1)], _ => int.MinValue));
        }

        [TestMethod]
        public void SecondarySelectionRequiresBothIdentityWordsAndALiveLocalSimpleItem()
        {
            using var world = new TriggerTestWorld();
            var point = world.Add(10, 0, 0, 0);
            var actor = world.First;
            actor.Stats.Set(CharacterStat.Side, 2);
            point.Stats.Set(CharacterStat.Side, 1);
            ItemRequirement[] rows = [Row(Operator.OnSecondaryItem), Row(Operator.EqualTo, 1, CharacterStat.Side),
                Row(Operator.OnUser), Row(Operator.EqualTo, 2, CharacterStat.Side), Row(Operator.And)];
            var initial = new RequirementSubject(stat => actor.Stats.Get(stat));
            bool Run() => ItemTemplate.MeetsRequirements(rows, initial, initial, null,
                secondaryItem: ItemTemplate.SecondarySubject(actor, rows));
            actor.Stats.Set(CharacterStat.SecondaryItemTemplate, point.Template.Id);
            Assert.IsFalse(Run());
            actor.Stats.Set(CharacterStat.SecondaryItemInstance, point.Identity.Instance);
            Assert.IsFalse(Run());
            actor.Stats.Set(CharacterStat.SecondaryItemType, (int)point.Identity.Type);
            Assert.IsTrue(Run());
            point.Stats.Set(CharacterStat.Side, 2);
            Assert.IsFalse(Run());
            actor.Stats.Set(CharacterStat.SecondaryItemType, (int)world.Second.Identity.Type);
            actor.Stats.Set(CharacterStat.SecondaryItemInstance, world.Second.Identity.Instance);
            Assert.IsNull(ItemTemplate.SecondarySubject(actor, rows));
            actor.Stats.Set(CharacterStat.SecondaryItemType, (int)point.Identity.Type);
            actor.Stats.Set(CharacterStat.SecondaryItemInstance, point.Identity.Instance);
            world.Registry.Unregister(point.Identity);
            Assert.IsNull(ItemTemplate.SecondarySubject(actor, rows));
        }

        [TestMethod]
        public void UnsupportedSiblingRejectsBeforeMutationsOrRandomConsumption()
        {
            using var world = new TriggerTestWorld();
            var player = world.First;
            int before = player.Stats.Get(CharacterStat.Strength);
            int rolls = 0;
            var template = new ItemTemplate();
            template.SpellList[EventType.OnUse] = [
                new ItemSpell { FunctionType = (int)FunctionType.Set, Arguments = [(int)CharacterStat.Strength, 77],
                    Requirements = [Row(Operator.GreaterThan, 0, CharacterStat.Rnd)] },
                new ItemSpell { FunctionType = (int)FunctionType.Set, Arguments = [(int)CharacterStat.Strength, 78],
                    Requirements = [Row((Operator)86), Row(Operator.Not)] }
            ];
            var criteria = new SpellCriteria { NextRoll = () => ++rolls };
            Assert.IsFalse(template.ExecuteOnUseSpells(player, new StubInventoryRepository(), new StubItemBuilder(),
                source: player, criteria: criteria));
            Assert.AreEqual(before, player.Stats.Get(CharacterStat.Strength));
            Assert.AreEqual(0, rolls);
        }
    }
}
