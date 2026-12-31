namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AODB.Common.RDBObjects;
using AORebirth.Core.GameData;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.WorldSimulation;

/// <summary>Bounded witnesses of the baseline interpreter. Update the audit when a verified repair changes a witness.</summary>
[TestClass]
public sealed class EffectCoverageAuditTests
{
    static readonly DateTime Now = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    static readonly ItemTemplateCatalog Catalog = RequirementMaskTests.Catalog;
    readonly StubInventoryRepository inventory = new();
    readonly ItemBuilder items = new(Catalog, new StubInstanceIdAllocator(), new StubLogger());

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void CanonicalProductionReaderAccountsForEachEffect()
    {
        var templates = Catalog.Templates;
        var rows = templates.SelectMany(template => template.SpellList.Values).SelectMany(effects => effects).ToArray();
        // The production reader binds two additional Widowmaker nanos from the pet shell and its donors.
        var build = Catalog.Require(276069);
        var restriction = Catalog.Require(276070);
        Assert.IsTrue(build.IsNanoProgram && restriction.IsNanoProgram);
        var end = build.SpellList.Single();
        Assert.AreEqual(EventType.OnTerminate, end.Key);
        Assert.AreEqual(2, end.Value.Count);
        Assert.IsTrue(end.Value[0].Is(FunctionType.SummonPet));
        Assert.IsTrue(end.Value[1].Is(FunctionType.SpawnItem));
        var start = restriction.SpellList.Single();
        Assert.AreEqual(EventType.OnUse, start.Key);
        Assert.IsTrue(start.Value.Single().Is(FunctionType.RestrictAction));

        // Keep the original catalog counts independent of the two bound programs.
        var original = templates.Where(item => item.Id is not (276069 or 276070)).ToArray();
        var imported = original.SelectMany(item => item.SpellList.Values).SelectMany(effects => effects).ToArray();
        Assert.AreEqual(131807, original.Length);
        Assert.AreEqual(10965, original.Count(item => item.IsNanoProgram));
        // Bugfix 016 removed the final Nano Programming lock from five crystals.
        Assert.AreEqual(425863, imported.Length);
        Assert.AreEqual(425853, imported.Count(spell => spell.Metadata35 == 9));
        Assert.AreEqual(10, imported.Count(spell => spell.Metadata35 != 9));
        Assert.AreEqual(131809, templates.Count);
        Assert.AreEqual(10967, templates.Count(item => item.IsNanoProgram));
        Assert.AreEqual(425866, rows.Length);
        Assert.AreEqual(124, rows.Select(spell => spell.FunctionType).Distinct().Count());
        Assert.AreEqual(425856, rows.Count(spell => spell.Metadata35 == 9));
        Assert.AreEqual(10, rows.Count(spell => spell.Metadata35 != 9));
        TestContext.WriteLine("EFFECT_GAMEDATA_ROOT " + GameDataPaths.ResolveRuntimeRoot());
        TestContext.WriteLine($"EFFECT_WITNESS reader templates={templates.Count} spells={rows.Length} opcodes=124 uncommon-target-list=10");
    }

    [TestMethod]
    public void CanonicalPlacedEffectsReachTheRealAdapter()
    {
        string root = GameDataPaths.ResolveRuntimeRoot();
        int files = 0, dynelsRead = 0, dynelsWithModifiers = 0, rawRows = 0, copiedRows = 0, walkInRows = 0;
        var opcodes = new HashSet<int>();
        var histogram = new SortedDictionary<(int Event, int Opcode), int>();
        foreach (string folder in Directory.EnumerateDirectories(Path.Combine(root, GameDataPaths.PlayfieldsFolderName)).Order())
        {
            if (!int.TryParse(Path.GetFileName(folder), out int playfield))
                continue;
            string file = Path.Combine(root, GameDataPaths.PlayfieldDynelsRelativePath(playfield));
            if (!File.Exists(file))
                continue;

            var dynels = new PlayfieldDynels();
            using var reader = new BinaryReader(File.OpenRead(file));
            dynels.Deserialize(reader);
            Assert.AreEqual(reader.BaseStream.Length, reader.BaseStream.Position, file);
            files++;
            dynelsRead += dynels.Dynels.Count;
            foreach (var dynel in dynels.Dynels)
            {
                if (dynel.Modifiers == null || dynel.Modifiers.Count == 0)
                    continue;
                dynelsWithModifiers++;
                foreach (var (eventType, modifier) in dynel.Modifiers)
                {
                    if (modifier?.Modifiers == null)
                        continue;
                    foreach (var pair in modifier.Modifiers)
                    {
                        if (pair.Value == null)
                            continue;
                        rawRows += pair.Value.Count;
                        opcodes.Add((int)pair.Key);
                        var key = ((int)eventType, (int)pair.Key);
                        histogram[key] = histogram.GetValueOrDefault(key) + pair.Value.Count;
                    }
                }
                var template = new ItemTemplate { Id = dynel.TemplateId };
                var merged = DynelEventSpells.WithOnUseFromDynel(template, dynel);
                copiedRows += merged.SpellList.Values.Sum(rows => rows.Count);
                walkInRows += DynelEventSpells.ReadWalkIn(dynel)?.Count ?? 0;
            }
        }
        Assert.IsTrue(files > 0 && dynelsRead > dynelsWithModifiers && dynelsWithModifiers > 0);
        Assert.IsTrue(rawRows >= copiedRows && copiedRows > 0 && walkInRows > 0);
        Assert.AreEqual(3944, rawRows);
        var machines = StaticObjectStateMachineCatalog.Load(root, new StubLogger());
        Assert.AreEqual(1, machines.Count);
        Assert.IsTrue(machines.TryGet(200964, out var crypt));
        Assert.AreEqual(8, crypt.States.Values.Sum(state => state.EntrySpells.Count));
        TestContext.WriteLine($"EFFECT_WITNESS placed files={files} dynels={dynelsRead} with-modifiers={dynelsWithModifiers} "
                              + $"raw-rows={rawRows} opcodes={opcodes.Count} copied-rows={copiedRows} walk-in-rows={walkInRows} "
                              + "state-machines=1 state-entry-rows=8");
        TestContext.WriteLine("EFFECT_PLACEMENT_HISTOGRAM " + string.Join(',', histogram.Select(bucket =>
            $"{bucket.Key.Event}/{bucket.Key.Opcode}={bucket.Value}")));
    }

    [TestMethod]
    [DataRow(269497, 53229)] // Resolves Mission GR1U.
    [DataRow(275339, 53230)] // Magma Leet Useitem.
    public void UnsupportedCanonicalUseDoesNotAcknowledgeAnEffect(int id, int opcode)
    {
        using var world = new TriggerTestWorld();
        ItemTemplate template = Catalog.Templates.Single(item => item.Id == id);
        var row = template.SpellList[EventType.OnUse].Single();
        Assert.AreEqual(opcode, row.FunctionType);
        Assert.AreEqual(0, row.Requirements.Count);
        Assert.AreEqual(0, template.Actions.Count);
        var position = world.Second.Position;
        int health = world.Second.Stats.GetOrZero(CharacterStat.Health);
        int nano = world.Second.Stats.GetOrZero(CharacterStat.CurrentNano);
        int messages = world.FirstSession.Sent.Count + world.SecondSession.Sent.Count;
        Assert.IsFalse(template.ExecuteSpells(EventType.OnUse, world.Second, inventory, items, source: world.First));
        Assert.AreEqual(position, world.Second.Position);
        Assert.AreEqual(health, world.Second.Stats.GetOrZero(CharacterStat.Health));
        Assert.AreEqual(nano, world.Second.Stats.GetOrZero(CharacterStat.CurrentNano));
        Assert.AreEqual(messages, world.FirstSession.Sent.Count + world.SecondSession.Sent.Count);
        TestContext.WriteLine($"EFFECT_WITNESS unsupported-use item={id} opcode={opcode} accepted=false mutation=false notification=false");
    }

    [TestMethod]
    public void OriginalMaskBoundaryAndRecipientAreObservableInTheRealDispatcher()
    {
        using var world = new TriggerTestWorld();
        ItemTemplate map = Catalog.Templates.Single(item => item.Id == 116648);
        var original = map.SpellList[EventType.OnUse].Single();
        Assert.IsTrue(original.Is(FunctionType.SetFlag));
        Assert.IsTrue(original.TryReadInt(0, out int statId));
        Assert.IsTrue(original.TryReadInt(1, out int bit));
        Assert.AreEqual(6, bit);
        var stat = (CharacterStat)statId;
        world.First.Stats.Set(stat, 0);
        world.Second.Stats.Set(stat, 0);
        Assert.IsTrue(Dispatch(original));
        Assert.AreEqual(1 << bit, world.First.Stats.GetOrZero(stat, StatDetail.Base));
        Assert.AreEqual(0, world.Second.Stats.GetOrZero(stat, StatDetail.Base));
        Assert.IsTrue(Dispatch(original));
        Assert.AreEqual(1 << bit, world.First.Stats.GetOrZero(stat, StatDetail.Base));
        Assert.IsTrue(Dispatch(WithIndex(31)));
        Assert.AreEqual(int.MinValue | (1 << bit), world.First.Stats.GetOrZero(stat, StatDetail.Base));
        int expected = int.MinValue | (1 << bit);
        foreach ((int index, int mask) in new[] { (-1, int.MinValue), (32, 1), (int.MaxValue, int.MinValue) })
        {
            Assert.IsTrue(Dispatch(WithIndex(index)));
            expected |= mask;
            Assert.AreEqual(expected, world.First.Stats.GetOrZero(stat, StatDetail.Base));
        }
        TestContext.WriteLine("EFFECT_WITNESS set-flag item=116648 recipient=wearer duplicate=idempotent bit31=applied shift=low-five");

        ItemSpell WithIndex(int index) => new() { FunctionType = original.FunctionType, Target = original.Target, Arguments = [statId, index] };
        bool Dispatch(ItemSpell row)
        {
            var candidate = new ItemTemplate { Id = map.Id, SpellList = new() { [EventType.OnUse] = [row] } };
            return candidate.ExecuteSpells(EventType.OnUse, world.Second, inventory, items, source: world.First);
        }
    }

    [TestMethod]
    public void AuthoredOutlierUsesTheNativeShiftAtDispatchOnly()
    {
        using var world = new TriggerTestWorld();
        var item = Catalog.Templates.Single(template => template.Id == 118128);
        var row = item.SpellList[EventType.OnUse].Single(spell => spell.Is(FunctionType.SetFlag));
        Assert.IsTrue(row.TryReadInt(0, out int statId));
        Assert.IsTrue(row.TryReadInt(1, out int bit));
        Assert.AreEqual((1, 179), (statId, bit));
        var stat = (CharacterStat)statId;
        int before = 100;
        world.Second.Stats.Set(stat, before);

        // Gamecode+a8a65 masks the shift if the subject has this stat. Isolate the authored row
        // from other actions on the dummy template without assuming that a player can activate it.
        const int nativeExpected = 100 | (1 << 19);
        Assert.IsTrue(ItemUseFunctions.TryExecute(item.Id, world.Second, world.First, row, inventory, items));
        Assert.AreEqual(nativeExpected, world.Second.Stats.GetOrZero(stat, StatDetail.Base));
        TestContext.WriteLine($"EFFECT_WITNESS flag-outlier item=118128 native={nativeExpected} server={world.Second.Stats.Get(stat, StatDetail.Base)} live-admission=unverified");
    }

    [TestMethod]
    public void CanonicalMacheteSliceUsesOnlyTheCastersFightingTarget()
    {
        using var world = new TriggerTestWorld();
        var template = Catalog.Templates.Single(item => item.Id == 266726);
        var row = template.SpellList[EventType.OnUse].Single();
        Assert.IsTrue(row.Is(FunctionType.Hit));
        Assert.AreEqual(14, row.Target);
        Assert.AreEqual(0, world.First.FightingTarget.Instance);
        var fighting = world.AddPlayer(3);
        const int health = 5000;
        foreach (var player in new[] { world.First, world.Second, fighting })
        {
            player.Stats.Set(CharacterStat.MaxHealth, health);
            player.Stats.Set(CharacterStat.Health, health);
            player.Stats.Set(CharacterStat.Level, 100);
            player.ActionRestrictionFlags = ActionRestrictionFlags.PvPEnabled;
        }
        Assert.IsTrue(CombatRules.CanAttack(world.First, world.Second));
        Assert.IsFalse(template.ExecuteSpells(EventType.OnUse, world.Second, inventory, items, source: world.First));
        Assert.AreEqual(health, world.Second.Stats.GetOrZero(CharacterStat.Health));

        world.First.SetFightingTarget(fighting.Identity);
        Assert.AreSame(fighting, template.ResolveApplyOn(world.Second, world.First, row));
        Assert.IsTrue(template.ExecuteSpells(EventType.OnUse, world.Second, inventory, items, source: world.First));
        Assert.AreEqual(health, world.First.Stats.GetOrZero(CharacterStat.Health));
        Assert.AreEqual(health, world.Second.Stats.GetOrZero(CharacterStat.Health));
        Assert.IsTrue(fighting.Stats.GetOrZero(CharacterStat.Health) < health);

        using var otherInstance = new TriggerTestWorld(runtimeInstanceId: 2);
        Assert.IsFalse(template.ExecuteSpells(EventType.OnUse, otherInstance.Second, inventory, items, source: world.First));
        world.Registry.Unregister(fighting.Identity);
        world.First.SetFightingTarget(fighting.Identity);
        Assert.IsFalse(template.CanBindUseRequirements(world.Second, world.First));
        Assert.AreEqual(fighting.Identity, world.First.FightingTarget, "Admission must not change combat state.");
        Assert.IsFalse(template.ExecuteSpells(EventType.OnUse, world.Second, inventory, items, source: world.First));
        Assert.AreEqual(health, world.Second.Stats.GetOrZero(CharacterStat.Health));
    }

    [TestMethod]
    public void ImmediateChildChecksItsOwnRecipientBeforeAnnouncingAnyExecution()
    {
        const int id = 71;
        using var world = new TriggerTestWorld();
        var other = world.AddPlayer(3);
        other.Stats.Set(CharacterStat.Stamina, 9);
        var row = new ItemSpell
        {
            FunctionType = (int)FunctionType.Set, Target = (int)ItemTarget.Fightingtarget,
            Arguments = [(int)CharacterStat.Strength, 53],
            Requirements = [new() { Operator = (int)Operator.EqualTo, StatNumber = (int)CharacterStat.Stamina, Value = 9 }]
        };
        var builder = new StubItemBuilder().Add(new ItemTemplate
        {
            Id = id, IsNanoProgram = true, SpellList = new() { [EventType.OnUse] = [row] }
        });

        Assert.IsFalse(NanoRuntime.TryApplyImmediate(world.First, world.Second, id, builder, inventory, Now));
        Assert.AreEqual(0, world.FirstSession.Sent.OfType<CastNanoSpellMessage>().Count());
        Assert.AreEqual(0, world.SecondSession.Sent.OfType<CastNanoSpellMessage>().Count());

        world.First.SetFightingTarget(other.Identity);
        // A resolved fighting target must not turn an ordinary item into a child program.
        var nonNano = new StubItemBuilder().Add(new ItemTemplate
        {
            Id = id, SpellList = new() { [EventType.OnUse] = [row] }
        });
        Assert.IsFalse(NanoRuntime.TryApplyImmediate(world.First, world.Second, id, nonNano, inventory, Now));
        Assert.AreNotEqual(53, other.Stats.GetOrZero(CharacterStat.Strength));
        Assert.AreEqual(0, world.SecondSession.Sent.OfType<CastNanoSpellMessage>().Count());

        Assert.IsTrue(NanoRuntime.TryApplyImmediate(world.First, world.Second, id, builder, inventory, Now));
        Assert.AreEqual(53, other.Stats.GetOrZero(CharacterStat.Strength));
        Assert.AreNotEqual(53, world.Second.Stats.GetOrZero(CharacterStat.Strength));
        Assert.AreNotEqual(53, world.First.Stats.GetOrZero(CharacterStat.Strength));
        CastNanoSpellMessage notification = world.SecondSession.Sent.OfType<CastNanoSpellMessage>().Single();
        Assert.AreEqual(world.First.Identity, notification.Caster);
        Assert.AreEqual(world.Second.Identity, notification.Target);
    }

    [TestMethod]
    public void EmptyUseSucceedsWhileAnUnavailableSavedSelectionDoesNotBecomeThePeer()
    {
        using var world = new TriggerTestWorld();
        var template = new ItemTemplate();
        Assert.IsTrue(template.ExecuteSpells(EventType.OnUse, world.Second, inventory, items, source: world.First));
        template.SpellList[EventType.OnUse] =
        [
            new ItemSpell
            {
                FunctionType = (int)FunctionType.Set, Target = (int)ItemTarget.Selectedtarget,
                Arguments = [(int)CharacterStat.Strength, 53]
            }
        ];
        Assert.IsFalse(template.CanBindUseRequirements(world.Second, world.First));
        Assert.IsFalse(template.ExecuteSpells(EventType.OnUse, world.Second, inventory, items, source: world.First));
        Assert.AreNotEqual(53, world.Second.Stats.GetOrZero(CharacterStat.Strength));
    }

    [TestMethod]
    public void CanonicalScaledModifierOwnsItsRecipientAndExpiresOnce()
    {
        using var world = new TriggerTestWorld(items: items, data: RequirementMaskTests.Data, templates: Catalog);
        var owner = world.First;
        var bystander = world.Second;
        owner.Stats.Set(CharacterStat.MaxNCU, 1500);
        owner.Stats.Set(CharacterStat.MaxNanoEnergy, 8000);
        owner.Stats.Set(CharacterStat.CurrentNano, 8000);
        owner.Stats.Set(CharacterStat.EvadeClsC, 48);
        bystander.Stats.Set(CharacterStat.EvadeClsC, 48);
        int before = owner.Stats.Get(CharacterStat.EvadeClsC);
        int bystanderBefore = bystander.Stats.Get(CharacterStat.EvadeClsC);
        var template = Catalog.Templates.Single(item => item.Id == 267311);
        var scaled = template.SpellList[EventType.OnUse].Single(spell => spell.Is(FunctionType.ModifyCurrentPercentage));
        Assert.IsTrue(scaled.TryReadInt(1, out int percentage));
        int expected = before + (int)((double)before * (float)(percentage / 100d));
        Assert.IsTrue(expected < before);
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(owner, owner, 267311, items, inventory, Now));
        Assert.IsTrue(owner.TryGetBuff(267311, out var buff));
        world.PublishPendingStats(owner, bystander);
        owner.RebaseStats();
        Assert.AreEqual(expected, owner.Stats.Get(CharacterStat.EvadeClsC));
        Assert.AreEqual(bystanderBefore, bystander.Stats.Get(CharacterStat.EvadeClsC));
        NanoRuntime.Tick(owner, buff!.ExpiresAtUtc);
        world.PublishPendingStats(owner);
        Assert.IsFalse(owner.TryGetBuff(267311, out _));
        Assert.AreEqual(before, owner.Stats.Get(CharacterStat.EvadeClsC));
        NanoRuntime.Tick(owner, buff.ExpiresAtUtc.AddSeconds(1));
        Assert.AreEqual(before, owner.Stats.Get(CharacterStat.EvadeClsC));
        TestContext.WriteLine("EFFECT_WITNESS scaled-nano id=267311 target=owner bystander=unchanged expire=once");
    }
}
