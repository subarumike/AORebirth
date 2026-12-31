namespace ZoneEngine_New.Tests;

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
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Nanos;

[TestClass]
public sealed class TrainingConformanceGameplayTests
{
    static ItemTemplateCatalog Catalog => RequirementMaskTests.Catalog;
    readonly ItemBuilder items = new(Catalog, new StubInstanceIdAllocator(), new StubLogger());
    readonly StubInventoryRepository inventory = new();
    static readonly DateTime Now = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    TriggerTestWorld World() => new(items: items, data: RequirementMaskTests.Data, templates: Catalog);

    static void Prepare(Player actor, Profession profession = Profession.Soldier)
    {
        var stats = actor.Stats;
        stats.Set(CharacterStat.Breed, (int)Breed.Solitus);
        stats.Set(CharacterStat.Profession, (int)profession);
        stats.Set(CharacterStat.Level, 10);
        stats.Set(CharacterStat.TitleLevel, 1);
        stats.Set(CharacterStat.MaxNCU, 500);
        stats.Set(CharacterStat.MaxNanoEnergy, 5000);
        stats.Set(CharacterStat.CurrentNano, 5000);
        stats.Set(CharacterStat.MaxHealth, 100);
        stats.Set(CharacterStat.Health, 100);
        for (var a = CharacterStat.Strength; a <= CharacterStat.Psychic; a++)
            stats.Set(a, 10);
        for (var s = CharacterStat.MartialArts; s <= CharacterStat.NanoAC; s++)
            stats.Set(s, 5);
        actor.RebaseStats();
    }

    void Land(Player actor, int id)
    {
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(actor, actor, id, items, inventory, Now));
        Assert.IsTrue(actor.TryGetBuff(id, out _));
        actor.RebaseStats();
    }

    static bool Train(Player actor, CharacterStat skill, uint value) =>
        SkillTraining.TryTrain(actor, [new() { Value1 = skill, Value2 = value }], actor.SkillCatalog);

    [TestMethod]
    public void TwoNanosAndAWeaponDoNotIncreaseTheTrainedBaseLimit()
    {
        using var world = World();
        var player = world.First;
        Prepare(player);
        // Meet the six Concrete Cushion wield thresholds before placing the weapon.
        var weapon = items.CreateWithNewInstance(125456, 125456, 10, ItemSource.Command);
        foreach (var row in weapon.Definition.Actions.Single(a => a.ActionType == (int)ActionType.ToWield).Requirements)
            if (row.Operator == (int)Operator.GreaterThan)
                player.Stats.Set((CharacterStat)row.StatNumber, row.Value + 1);
        int slot = (int)WeaponSlots.Righthand;
        Assert.IsTrue(player.Inventory.Equipment.Add(slot, weapon));
        Land(player, 26342); // Agility Boost
        Land(player, 220345); // Neuronal Stimulator
        int funds = player.AvailableIp;
        void Verify(int strength, int agility, int psychic)
        {
            player.RebaseStats();
            player.RebaseStats();
            Assert.AreEqual(strength, player.Stats.Get(CharacterStat.Strength));
            Assert.AreEqual(agility, player.Stats.Get(CharacterStat.Agility));
            Assert.AreEqual(psychic, player.Stats.Get(CharacterStat.Psychic));
            int trickle = (20 * strength + 50 * agility + 30 * psychic) / 400;
            Assert.AreEqual(5 + trickle, player.Stats.Get(CharacterStat.MartialArts));
            Assert.IsFalse(Train(player, CharacterStat.MartialArts, 21));
            Assert.AreEqual(5, player.Stats.Get(CharacterStat.MartialArts, StatDetail.Base));
            Assert.AreEqual(funds, player.AvailableIp);
        }
        Verify(18, 22, 33);
        Assert.IsTrue(NanoRuntime.StripBuff(player, 26342));
        Verify(18, 10, 33);
        Assert.AreSame(weapon, player.Inventory.Equipment.Remove(slot));
        Verify(10, 10, 33);
        Assert.IsTrue(NanoRuntime.StripBuff(player, 220345));
        Verify(10, 10, 10);
        Assert.IsTrue(Train(player, CharacterStat.MartialArts, 20));
        Assert.AreEqual(funds - 360, player.AvailableIp);
    }

    [TestMethod]
    public void EnhanceDnaImprovesEffectiveSkillWithoutRaisingItsTrainingCeiling()
    {
        var actor = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 77 }, new StubLogger(), items)
        {
            PerkCatalog = PerkCatalog.Load(GameDataPaths.ResolveRuntimeRoot())
        };
        actor.Inventory.Apply(new CharacterHydrationResult(), actor.Identity.Instance, items);
        Prepare(actor);
        actor.Stats.Set(CharacterStat.Level, 100);
        actor.LoadTrainedPerks([330]);
        actor.RebaseStats();
        Assert.AreEqual(211793, actor.PerkTemplates.Single().Id);
        Assert.AreEqual(14, actor.Stats.Get(CharacterStat.Agility));
        Assert.AreEqual(8, actor.Stats.Get(CharacterStat.MartialArts));
        Assert.IsFalse(Train(actor, CharacterStat.MartialArts, 21));
        actor.LoadTrainedPerks([]);
        actor.RebaseStats();
        Assert.AreEqual(7, actor.Stats.Get(CharacterStat.MartialArts));
        Assert.AreEqual(0, actor.Stats.GetOrZero(CharacterStat.UsedIP));
    }

    [TestMethod]
    [DataRow(26402, CharacterStat.Intelligence, 3, -3, CharacterStat.ComputerLiteracy)]
    [DataRow(26416, CharacterStat.Stamina, 6, -6, CharacterStat.BodyDevelopment)]
    public void SignedTrickleAndSkillAdmissionDuringARealDebuff(
        int id, CharacterStat ability, int start, int reduced, CharacterStat skill)
    {
        using var world = World();
        var actor = world.First;
        Prepare(actor);
        if (start == 3)
            actor.Stats.Set(CharacterStat.Breed, (int)Breed.Atrox);
        actor.Stats.Set(ability, start);
        actor.RebaseStats();
        Land(actor, id);
        Assert.AreEqual(reduced, actor.Stats.Get(ability));
        Assert.AreEqual(5 + reduced / 4, actor.Stats.Get(skill));
        int funds = actor.AvailableIp;
        Assert.IsFalse(Train(actor, skill, (uint)(2 * start + 1)));
        Assert.AreEqual(funds, actor.AvailableIp);
        Assert.IsTrue(Train(actor, skill, (uint)(2 * start)));
        Assert.AreEqual(2 * start + reduced / 4, actor.Stats.Get(skill));
        Assert.IsTrue(actor.TryGetBuff(id, out var buff));
        Assert.IsNotNull(buff);
        NanoRuntime.Tick(actor, buff.ExpiresAtUtc);
        actor.RebaseStats();
        Assert.AreEqual(start, actor.Stats.Get(ability));
        Assert.AreEqual(2 * start + start / 4, actor.Stats.Get(skill));
        Assert.IsTrue(world.FirstSession.Sent.OfType<BuffMessage>().Any(m => m.NanoProgram.Instance == id));
    }

    [TestMethod]
    public void APositiveDebuffedAbilityCannotLowerTheStoredTrainingCeiling()
    {
        using var world = World();
        var player = world.First;
        Prepare(player);
        Land(player, 26402);
        Assert.AreEqual(4, player.Stats.Get(CharacterStat.Intelligence));
        var skill = CharacterStat.ComputerLiteracy;
        var ring = items.CreateWithNewInstance(202717, 202717, 1, ItemSource.Command);
        Assert.IsTrue(player.Inventory.Inventory.Add(64, ring));
        player.SkillLocks.Lock((int)CharacterStat.Treatment, 30, Now);
        var locks = player.SkillLocks.Active(Now).ToArray();
        int funds = player.AvailableIp;
        Assert.IsTrue(player.SkillCatalog.TryGetRaiseCost(Breed.Solitus, Profession.Soldier, skill, 5, 20, out long price));

        void Request(uint target, uint expected, int balance)
        {
            world.FirstSession.Sent.Clear();
            new SkillMessageHandler().Handle(new SkillMessage
            {
                Identity = player.Identity,
                Skills = [new() { Value1 = skill, Value2 = target }]
            }, world.FirstSession);
            var reply = world.FirstSession.Sent.OfType<SkillMessage>().Single();
            Assert.AreEqual(expected, reply.Skills.Single(p => p.Value1 == skill).Value2);
            Assert.AreEqual((uint)balance, reply.Skills.Single(p => p.Value1 == CharacterStat.IP).Value2);
            Assert.AreEqual(balance, player.AvailableIp);
            Assert.AreSame(ring, player.Inventory.Inventory.Content[64]);
            CollectionAssert.AreEqual(locks, player.SkillLocks.Active(Now).ToArray());
            Assert.IsTrue(player.TryGetBuff(26402, out _));
        }

        var before = player.Stats.GetEntries().ToArray();
        Request(21, 5, funds);
        CollectionAssert.AreEqual(before, player.Stats.GetEntries().ToArray());
        Request(20, 20, funds - (int)price);
        Assert.AreEqual(21, player.Stats.Get(skill));
    }

    [TestMethod]
    public void DisguisedAgentCannotChainAnIncompatibleFalseProfessionCast()
    {
        using var world = World();
        var actor = world.First;
        Prepare(actor, Profession.Agent);
        foreach (int stat in new[] { 122, 128, 129 }) actor.Stats.Set((CharacterStat)stat, 250);
        Assert.IsTrue(actor.TryAddUploadedNano(32030));
        Land(actor, 32033);
        Assert.AreEqual((int)Profession.Doctor, actor.Stats.Get(CharacterStat.VisualProfession));
        actor.Stats.Set(CharacterStat.MaxNanoEnergy, 5000);
        actor.Stats.Set(CharacterStat.CurrentNano, 5000);
        actor.Motor.Vehicle.LandNow(actor.Position.yf);
        var prior = actor.Buffs.Single();
        int ncu = actor.UsedNcu, nano = actor.Stats.Get(CharacterStat.CurrentNano);
        world.FirstSession.Sent.Clear();
        Assert.AreEqual(NanoCastRefusal.RequirementsNotMet, NanoRuntime.TryStartCast(actor, 32030, actor.Identity, Now));
        Assert.AreSame(prior, actor.Buffs.Single());
        Assert.AreEqual(ncu, actor.UsedNcu);
        Assert.AreEqual(nano, actor.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsNull(actor.PendingCast);
        Assert.IsFalse(actor.IsInNanoRecharge(Now));
        Assert.IsFalse(actor.NanoLineLocks.Active(Now).Any());
        Assert.IsFalse(world.FirstSession.Sent.OfType<CastNanoSpellMessage>().Any());
        Assert.IsTrue(world.FirstSession.Sent.OfType<FeedbackMessage>().Any());
        Assert.IsTrue(NanoRuntime.StripBuff(actor, 32033));
        actor.RebaseStats();
        actor.Stats.Set(CharacterStat.MaxNanoEnergy, 5000);
        actor.Stats.Set(CharacterStat.CurrentNano, 5000);
        Assert.AreEqual(NanoCastRefusal.None, NanoRuntime.TryStartCast(actor, 32030, actor.Identity, Now));
        var due = actor.PendingCast!.CompletesAtUtc;
        NanoRuntime.Tick(actor, due);
        Assert.IsNull(actor.PendingCast);
        Assert.IsTrue(world.FirstSession.Sent.OfType<CastNanoSpellMessage>().Any(m => m.NanoId == 32030));
        var messages = world.FirstSession.Sent.OfType<CharacterActionMessage>();
        Assert.IsTrue(messages.Any(m => m.Action == CharacterActionType.FinishNanoCasting
            && m.Parameter1 == 1 && m.Parameter2 == 32030));
        Assert.IsTrue(messages.Any(m => m.Action == CharacterActionType.SetNanoDuration
            && m.Target.Instance == 32030 && m.Parameter2 > 0));
        actor.RebaseStats();
        Assert.AreEqual((int)Profession.Adventurer, actor.Stats.Get(CharacterStat.VisualProfession));
        Assert.AreEqual((int)Profession.Agent, actor.Stats.Get(CharacterStat.Profession));
        Assert.IsTrue(actor.TryGetBuff(32030, out _));
    }

    [TestMethod]
    [DataRow(true, 150)]
    [DataRow(false, 361)]
    public void BailOutSelectsOneRunSpeedBonusForTheCurrentDisguise(bool disguise, int expected)
    {
        using var world = World();
        var actor = world.First;
        Prepare(actor, Profession.Agent);
        if (disguise) Land(actor, 32033);
        int before = actor.Stats.Get(CharacterStat.RunSpeed);
        Land(actor, 227768);
        Assert.AreEqual(before + expected, actor.Stats.Get(CharacterStat.RunSpeed));
        actor.RebaseStats();
        Assert.AreEqual(before + expected, actor.Stats.Get(CharacterStat.RunSpeed));
    }

    [TestMethod]
    public void SkillEqualityIgnoresTrickleButIncludesAnAppliedDirectModifier()
    {
        using var world = World();
        var actor = world.First;
        Prepare(actor);
        var skill = CharacterStat.VehicleAir;
        actor.Stats.Set(skill, 19999);
        actor.RebaseStats();
        actor.Stats.AddBonus(skill, 1);
        Assert.IsTrue(actor.Stats.Get(skill) > 20000);
        actor.Stats.Set(CharacterStat.CharState, 0);
        actor.Stats.Set(CharacterStat.NumberOfFightingOpponents, 0);
        actor.Stats.Set(CharacterStat.PercentRemainingHealth, 100);
        // Isolate the actual Set row, excluding the repeating loop and unrelated actions.
        var set = Catalog.Require(291095).SpellList[EventType.OnTerminate][2];
        var effect = new ItemTemplate { SpellList = { [EventType.OnTerminate] = [set] } };
        Assert.IsTrue(effect.ExecuteTerminateSpells(actor, inventory, items, actor));
        Assert.AreEqual(0, actor.Stats.Get(skill, StatDetail.Base));
    }

    [TestMethod]
    public void ModeTwoAndModeThreeUseDifferentPartsOfARebasedSkill()
    {
        using var world = World();
        var actor = world.First;
        Prepare(actor);
        var skill = CharacterStat.VehicleAir;
        actor.Stats.Set(skill, 0);
        actor.RebaseStats();
        var priestess = Catalog.Require(302710).SpellList[EventType.OnTerminate];
        var absent = priestess.SelectMany(s => s.Requirements).Single(r => r.StatNumber == 139 && r.Operator == 24);
        var zero = priestess.SelectMany(s => s.Requirements).Single(r => r.StatNumber == 139 && r.Operator == 0);
        bool Test(ItemRequirement row) => ItemTemplate.EvaluateLeaf(row, s => actor.Stats.Get(s), actor.ResolveRequirement);
        Assert.IsTrue(actor.Stats.Get(skill) > 0);
        Assert.IsTrue(Test(zero));
        Assert.IsFalse(Test(absent));
        actor.Stats.AddBonus(skill, 1);
        Assert.IsFalse(Test(zero));
        Assert.IsFalse(Test(absent));
        actor.Stats.Set(skill, 1);
        Assert.IsTrue(Test(absent));
        actor.Stats.ClearBonuses();
        actor.Stats.Set(skill, 0);
        Assert.IsTrue(Test(zero));
    }

    [TestMethod]
    public void RingOfTheNucleusBasalisStillChecksEffectiveTreatment()
    {
        using var world = World();
        var player = world.First;
        Prepare(player);
        var ring = Catalog.Require(202717);
        Assert.AreEqual(5, player.Stats.Get(CharacterStat.Treatment, StatDetail.Base));
        Assert.IsTrue(ring.MeetsActionRequirements(stat => player.Stats.Get(stat), ActionType.ToWear, player.ResolveRequirement));
        Assert.IsFalse(ring.MeetsActionRequirements(stat => player.Stats.Get(stat, StatDetail.Base), ActionType.ToWear));
    }

    [TestMethod]
    public void PercentageAndTrickleStaySeparateFromDirectPointsEvenWhenBonusesCancel()
    {
        using var world = World();
        var actor = world.First;
        Prepare(actor);
        var skill = (CharacterStat)129;
        actor.Stats.Set(skill, 200);
        actor.RebaseStats();
        actor.Stats.AddBonus(skill, 3);
        StatModifierSpells.Apply(Catalog.Require(32033).SpellList[EventType.OnUse], actor.Stats);
        bool Test(Operator op, int amount) => ItemTemplate.EvaluateLeaf(
            new ItemRequirement { StatNumber = (int)skill, Operator = (int)op, Value = amount },
            s => actor.Stats.Get(s), actor.ResolveRequirement);
        Assert.AreEqual(155, actor.Stats.Get(skill));
        Assert.IsTrue(Test(Operator.EqualTo, 203));
        Assert.IsFalse(Test(Operator.EqualTo, 155));
        Assert.IsFalse(Test(Operator.Unequal, 200));
        Assert.IsTrue(Test(Operator.Unequal, 203));
        Assert.IsTrue(Test(Operator.GreaterThan, 154));
        Assert.IsFalse(Test(Operator.GreaterThan, 155));
        actor.Stats.AddBonus(skill, 45);
        Assert.AreEqual(0, actor.Stats.Get(skill, StatDetail.Bonus));
        Assert.IsTrue(Test(Operator.EqualTo, 248));
        actor.Stats.ClearBonuses();
        Assert.IsTrue(Test(Operator.EqualTo, 200));
    }

    [TestMethod]
    [DataRow(5, 5, true)]
    [DataRow(5, 6, true)]
    [DataRow(5, 10, false)]
    [DataRow(6, 6, false)]
    public void FalseProfessionHonorsBothExplicitVisualAlternativesAndRealProfession(int real, int visual, bool pass)
    {
        using var world = World();
        var actor = world.First;
        Prepare(actor, (Profession)real);
        foreach (int stat in new[] { 122, 128, 129 }) actor.Stats.Set((CharacterStat)stat, 250);
        actor.Stats.Set(CharacterStat.VisualProfession, visual - real, StatDetail.Bonus);
        var nano = Catalog.Require(32030);
        Assert.AreEqual(pass, nano.MeetsActionRequirements(s => actor.Stats.Get(s), ActionType.ToUse, actor.ResolveRequirement));
    }

    [TestMethod]
    public void ARunSpeedOverrideDoesNotReplaceTheStoredPriceOfAMixedRequest()
    {
        using var world = World();
        var actor = world.First;
        Prepare(actor);
        // Exercise the real ChangeVariable row in isolation. Server admission
        // and the preview's saved-override veto are separate contracts.
        var change = Catalog.Require(289399).SpellList[EventType.OnUse]
            .Single(s => s.FunctionType == (int)FunctionType.ChangeVariable && s.TryReadInt(0, out var stat) && stat == 156);
        StatModifierSpells.Apply([change], actor.Stats);
        Assert.AreEqual(2500, actor.Stats.Get(CharacterStat.RunSpeed));
        int funds = actor.AvailableIp;
        Assert.IsTrue(actor.SkillCatalog.TryGetRaiseCost(Breed.Solitus, Profession.Soldier, CharacterStat.RunSpeed, 5, 6, out long cost));
        Assert.IsTrue(SkillTraining.TryTrain(actor, [
            new() { Value1 = CharacterStat.RunSpeed, Value2 = 6 },
            new() { Value1 = CharacterStat.Agility, Value2 = 11 }
        ], actor.SkillCatalog));
        Assert.AreEqual(funds - 20 - (int)cost, actor.AvailableIp);
        Assert.AreEqual(6, actor.Stats.Get(CharacterStat.RunSpeed, StatDetail.Base));
    }

    [TestMethod]
    public void PhalanxRecipientReadsItsOwnDisguiseEvenWithASoldierCaster()
    {
        using var world = World();
        var actor = world.First;
        var recipient = world.Second;
        Prepare(actor);
        Prepare(recipient);
        var child = items.CreateTemplate(162357, 162357, 1);
        Assert.IsTrue(child.MeetsRecipientRequirements(actor, recipient));
        recipient.Stats.Set(CharacterStat.VisualProfession, (int)Profession.Doctor);
        Assert.IsFalse(child.MeetsRecipientRequirements(actor, recipient));
        recipient.Stats.Set(CharacterStat.Profession, (int)Profession.Agent);
        recipient.Stats.Set(CharacterStat.VisualProfession, (int)Profession.Soldier);
        Assert.IsTrue(child.MeetsRecipientRequirements(actor, recipient));
        recipient.Stats.Remove(CharacterStat.VisualProfession);
        Assert.IsFalse(child.MeetsRecipientRequirements(actor, recipient));
    }

    [TestMethod]
    public void CompareEveryPricedScalarAndOrdinaryVisualLeafAtTheReadBoundary()
    {
        using var world = World();
        var actor = world.First;
        Prepare(actor);
        int priced = 0, changed = 0, nano = 0, events = 0, visualChanged = 0;
        var subject = new RequirementSubject(s => actor.Stats.Get(s), actor.ResolveRequirement);
        var context = new ItemTemplate.RequirementContext(subject, null, null, LiteralVisualProfession: true);
        var professions = Enum.GetValues<Profession>().Where(p => p is not (Profession.None or Profession.Monster)).ToArray();
        foreach (var template in Catalog.Templates)
        {
            foreach (var action in template.Actions)
                foreach (var row in action.Requirements)
                    Check(row, template.IsNanoProgram && action.ActionType == (int)ActionType.ToUse, false);
            foreach (var spell in template.SpellList.Values.SelectMany(rows => rows))
                foreach (var row in spell.Requirements)
                    Check(row, false, true);
        }
        // Include the build and restriction nanos bound by PetShellProgram.
        Assert.AreEqual(131809, Catalog.Templates.Count);
        Assert.AreEqual((173899, 1710, 136), (priced, nano, events));
        // The old full-value read flips one false and one true per exposed skill row.
        Assert.AreEqual(42, changed);
        Assert.AreEqual(14, professions.Length);
        Assert.AreEqual(24952, visualChanged);

        void Check(ItemRequirement row, bool cast, bool effect)
        {
            int op = row.Operator;
            if (op is not (0 or 1 or 2 or 24)) return;
            int threshold = row.Value;
            var stat = (CharacterStat)row.StatNumber;
            bool Match(int value) => op switch
            {
                0 => value == threshold,
                1 => value < threshold,
                2 => value > threshold,
                _ => value != threshold
            };
            if (SkillCatalog.IsAbility(stat) || SkillCatalog.IsSkill(stat))
            {
                priced++;
                int derived = SkillCatalog.IsSkill(stat) ? 2 : 0;
                int offset = op switch { 0 => 1, 24 => 0, _ => 1 + derived };
                // Include the prior comparison boundary (two or three points lower).
                for (int i = -3; i <= 1; i++)
                {
                    int at = threshold + i;
                    actor.Stats.Set(stat, at - offset);
                    actor.Stats.Set(stat, 1, StatDetail.Bonus);
                    actor.Stats.AddDerivedBonus(stat, derived);
                    bool actual = ItemTemplate.EvaluateLeaf(row, subject.GetStat, actor.ResolveRequirement);
                    if (actual != Match(at)) Assert.Fail($"Stat {stat} op {op} threshold {threshold} at {at}");
                    if (actual != Match(actor.Stats.Get(stat))) changed++;
                }
            }
            if (stat != CharacterStat.VisualProfession || !(cast || effect)) return;
            if (cast) nano++;
            else events++;
            foreach (var real in professions)
            {
                actor.Stats.Set(CharacterStat.Profession, (int)real);
                foreach (var visual in professions)
                {
                    actor.Stats.Set(stat, (int)visual);
                    bool expected = Match((int)visual);
                    if (ItemTemplate.EvaluateProgram([row], context) != expected)
                        Assert.Fail($"Visual profession {real}/{visual} op {op} threshold {threshold}");
                    if (!expected && Match((int)real)) visualChanged++;
                }
            }
        }
    }

    [TestMethod]
    public void StatCompareTestItemReadsBothEffectiveAbilities()
    {
        using var world = World();
        var actor = world.First;
        Prepare(actor);
        var comparisons = Catalog.Require(287749).SpellList[EventType.OnUse];
        Assert.AreEqual(4, comparisons.Count);
        foreach (int bonus in new[] { -1, 0, 1 })
        {
            actor.Stats.Set(CharacterStat.Intelligence, bonus, StatDetail.Bonus);
            foreach (var spell in comparisons)
            {
                var row = spell.Requirements.Single();
                bool expected = row.Operator switch
                {
                    130 => bonus == 0, 131 => bonus < 0, 132 => bonus > 0, 133 => bonus != 0,
                    _ => throw new InvalidOperationException()
                };
                Assert.AreEqual(expected, ItemTemplate.EvaluateLeaf(row, s => actor.Stats.Get(s), actor.ResolveRequirement));
            }
        }
    }
}
