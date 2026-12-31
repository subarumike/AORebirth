namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.WorldSimulation;

[TestClass]
public sealed class NanoLineRequirementTests
{
    static readonly DateTime Deadline = DateTime.UnixEpoch.AddYears(100);
    static ItemTemplateCatalog Catalog => RequirementMaskTests.Catalog;
    static TriggerTestWorld World() => new(items: new ItemBuilder(Catalog, new StubLogger()),
        data: RequirementMaskTests.Data, templates: Catalog);

    [TestMethod]
    public void AllAuthoredLineLeavesAgreeWithTheSixNativeWordsOnEveryRestorableNano()
    {
        using var world = World();
        var player = world.First;
        // Supply the stored level and real signed observations needed to bind
        // scaled running rows. Line matching below still examines every entry.
        player.Stats.Set(CharacterStat.Level, 100);
        foreach (var row in Catalog.Templates.SelectMany(t => t.SpellList.Values).SelectMany(s => s))
            if (row.Is(FunctionType.ModifyCurrentPercentage) && row.TryReadInt(0, out int stat))
                player.Stats.Set((CharacterStat)stat, 100);
        var rows = new List<(int Owner, ItemRequirement Row)>();
        int[] actions = new int[2], effects = new int[2];
        foreach (var item in Catalog.Templates)
        {
            foreach (var action in item.Actions)
                Collect(item.Id, action.Requirements, actions);
            foreach (var spell in item.SpellList.Values.SelectMany(s => s))
                Collect(item.Id, spell.Requirements, effects);
        }
        void Collect(int id, List<ItemRequirement> words, int[] counts)
        {
            foreach (var row in words)
                if (row.Operator is 92 or 102)
                {
                    counts[row.Operator == 92 ? 0 : 1]++;
                    rows.Add((id, row));
                }
        }

        // Include the build and restriction nanos bound by PetShellProgram.
        Assert.AreEqual(131809, Catalog.Templates.Count);
        CollectionAssert.AreEqual(new[] { 175, 257 }, actions);
        CollectionAssert.AreEqual(new[] { 398, 31 }, effects);
        Assert.AreEqual(560, rows.Select(r => r.Owner).Distinct().Count());
        Assert.AreEqual(56, rows.Select(r => r.Row.Value).Distinct().Count());
        var sources = new HashSet<int>();
        var exposed = new HashSet<ItemRequirement>();
        var owners = new HashSet<int>();
        int templates = 0, restored = 0, extra = 0, primary = 0, wrongLive = 0, wrongFrozen = 0;
        foreach (var template in Catalog.Templates.Where(t => t.IsNanoProgram))
        {
            templates++;
            var spell = NanoSpell.From(template);
            // Compare the stored words independently of stacking, actor state and runtime matching.
            int first = template.Stats.GetValueOrDefault((CharacterStat)75, template.Id);
            var other = Enumerable.Range(546, 5).Select(n => template.Stats.GetValueOrDefault((CharacterStat)n)).ToArray();
            var active = player.TryRestoreBuff(spell, player.Identity, templates, Deadline);
            if (active == null)
            {
                Assert.IsFalse(spell.IsBuff);
                Assert.IsFalse(rows.Any(r => first != r.Row.Value && other.Contains(r.Row.Value)),
                    $"Unexpected non-running alternate provider {template.Id}");
                continue;
            }

            restored++;
            var snapshot = player.CaptureWorldKillXpInputs();
            foreach (var (owner, row) in rows)
            {
                bool found = first == row.Value;
                if (found)
                    primary++;
                else if (other.Contains(row.Value))
                {
                    found = true;
                    sources.Add(template.Id);
                    exposed.Add(row);
                    owners.Add(owner);
                    extra++;
                }
                bool expected = found == (row.Operator == 92);
                if (player.ResolveRequirement(row) != expected) wrongLive++;
                if (snapshot.ResolveRequirement(row) != expected) wrongFrozen++;
            }
            Assert.AreEqual(1, player.DrainExpiredBuffs(Deadline).Count);
        }

        Assert.AreEqual((10967, 8213, 30446), (templates, restored, primary));
        Assert.AreEqual((42, 344, 288, 1494), (sources.Count, exposed.Count, owners.Count, extra));
        Assert.AreEqual((0, 0), (wrongLive, wrongFrozen),
            $"Live and projected disagreements across {restored} running templates x {rows.Count} leaves, {primary} primary matches");
        Assert.IsTrue(rows.All(pair => player.ResolveRequirement(pair.Row) == (pair.Row.Operator == 102)));
    }

    [TestMethod]
    [DataRow(290398, 961)]
    [DataRow(266820, 219)]
    [DataRow(220331, 163)]
    public void SnapshotRetainsTheRawLineThroughExpiryAndTheStackingPolicyStaysIndependent(int id, int line)
    {
        using var world = World();
        var player = world.First;
        var spell = NanoSpell.From(Catalog.Require(id));
        Assert.IsNotNull(player.TryRestoreBuff(spell, player.Identity, 1, Deadline));
        var snapshot = player.CaptureWorldKillXpInputs();
        if (id == 266820)
            Assert.IsFalse(spell.StackingLines.Contains(line));
        if (id == 290398)
        {
            Assert.IsFalse(spell.Stats.ContainsKey(CharacterStat.MetaType));
            Assert.AreEqual(0, spell.NanoStrain);
            Check(player.ResolveRequirement, id, true);
            Check(player.ResolveRequirement, 0, true);
        }
        Check(player.ResolveRequirement, line, true);
        Assert.AreEqual(0, player.DrainExpiredBuffs(Deadline.AddTicks(-1)).Count);
        Assert.AreEqual(1, player.DrainExpiredBuffs(Deadline).Count);
        Check(player.ResolveRequirement, line, false);
        Check(snapshot.ResolveRequirement, line, true);
        Check(player.CaptureWorldKillXpInputs().ResolveRequirement, line, false);
    }

    [TestMethod]
    public void ExactSignedWordsZerosDuplicatesAndStackingOrderHaveDistinctMeanings()
    {
        using var world = World();
        var actor = world.First;
        var template = new ItemTemplate
        {
            Id = 42,
            Flags = (int)NanoFlags.IsBuff,
            Stats =
            {
                [CharacterStat.MetaType] = 0,
                [CharacterStat.StackingLine2] = -1,
                [CharacterStat.StackingLine3] = int.MinValue,
                [CharacterStat.StackingLine4] = int.MaxValue,
                [CharacterStat.StackingLine5] = -1,
                [CharacterStat.StackingLine6] = 71,
                [CharacterStat.StackingOrder] = 72
            }
        };
        Assert.IsNotNull(actor.TryRestoreBuff(NanoSpell.From(template), actor.Identity, 1, Deadline));
        var frozen = actor.CaptureWorldKillXpInputs();
        foreach (int line in new[] { 0, -1, int.MinValue, int.MaxValue, 71, 72, template.Id })
        {
            bool found = line is not (72 or 42);
            Check(actor.ResolveRequirement, line, found);
            Check(frozen.ResolveRequirement, line, found);
        }
        Assert.IsTrue(actor.ResolveRequirement(new ItemRequirement { Operator = 91, Value = template.Id }));
        Assert.IsFalse(actor.ResolveRequirement(new ItemRequirement { Operator = 91, Value = 71 }));
        Check(world.Second.ResolveRequirement, 0, false);
    }

    [TestMethod]
    public void EitherRemainingProviderKeepsTheLineAndNoSelectorFallsBackToTheCaster()
    {
        using var world = World();
        var player = world.First;
        foreach (int id in new[] { 70300, 70301 })
            Assert.IsNotNull(player.TryRestoreBuff(NanoSpell.From(Catalog.Require(id)), player.Identity, id, Deadline));
        // A controlled restored set isolates membership from ordinary stacking admission.
        Assert.AreEqual(BuffRemovalOutcome.Removed, player.TryRemoveBuff(70300, BuffRemovalReason.Stripped, out _));
        Check(player.ResolveRequirement, 669, true);
        foreach (int op in new[] { 92, 102 })
        {
            ItemRequirement[] program =
            [
                new() { Operator = (int)Operator.OnTarget },
                new() { Operator = op, Value = 669 }
            ];
            Assert.IsFalse(ItemTemplate.MeetsRequirements(program, _ => 0, player.ResolveRequirement));
            Assert.IsFalse(ItemTemplate.MeetsRequirements([.. program, new() { Operator = (int)Operator.Not }],
                _ => 0, player.ResolveRequirement));
            Assert.AreEqual(op == 102, ItemTemplate.MeetsRequirements(program, _ => 0, player.ResolveRequirement,
                _ => 0, world.Second.ResolveRequirement));
        }
        Assert.AreEqual(1, player.RemoveAllBuffs(BuffRemovalReason.Death).Count);
        Check(player.ResolveRequirement, 669, false);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void TerminationTestsTheRemainingMezzLineAfterExpiry(bool mezzPresent)
    {
        using var world = World();
        var player = world.First;
        player.Stats.Set(CharacterStat.MaxHealth, 100);
        player.Stats.Set(CharacterStat.Health, 100);
        player.Stats.Set(CharacterStat.MaxNCU, 500);
        var end = DateTime.UtcNow;
        if (mezzPresent)
            Assert.IsNotNull(player.TryRestoreBuff(NanoSpell.From(Catalog.Require(223444)),
                player.Identity, 1, end.AddSeconds(5)));
        var previous = player.TryRestoreBuff(NanoSpell.From(Catalog.Require(294123)), player.Identity, 2, end);
        Assert.IsNotNull(previous);
        world.FirstSession.Sent.Clear();
        NanoRuntime.Tick(player, end);
        // The final, unconditional OnTerminate row restarts the loop.
        Assert.IsTrue(player.TryGetBuff(294123, out var replacement));
        Assert.AreNotSame(previous, replacement);
        // LastRnd is zero for the first event row. No other root or snare line is supplied.
        var messages = world.FirstSession.Sent;
        int clear = messages.FindIndex(m => m is BuffMessage b && b.NanoProgram.Instance == 294123);
        Assert.IsTrue(clear >= 0);
        Assert.IsTrue(messages.FindIndex(m => m is CastNanoSpellMessage c && c.NanoId == 294123) > clear);
        var casts = messages.OfType<CastNanoSpellMessage>().Where(m => m.NanoId == 294122).ToList();
        Assert.AreEqual(mezzPresent ? 1 : 0, casts.Count);
        Assert.AreEqual(mezzPresent, player.TryGetBuff(294122, out _));
        Assert.AreEqual(mezzPresent ? 100 : 0, player.NanoStrainResistPercent(147));
        if (mezzPresent)
        {
            Assert.IsTrue(messages.IndexOf(casts[0]) > clear);
            // The hostile child also triggers the 100% break-on-debuff on Mezz.
            Assert.IsFalse(player.TryGetBuff(223444, out _));
            Assert.IsTrue(messages.FindIndex(m => m is BuffMessage b && b.NanoProgram.Instance == 223444)
                > messages.IndexOf(casts[0]));
        }
    }

    [TestMethod]
    public void ControlPointsRequireAllShieldLinesAbsentBeforeQueuingUse()
    {
        using var world = World();
        var player = world.First;
        var objects = Catalog.Templates.Where(t => t.Actions.Any(a => a.ActionType == (int)ActionType.ToUse
            && a.Requirements.Any(r => r.Operator == 102 && r.Value == 669)))
            .Select(t => world.Add(t.Id, IdentityType.Terminal, t, player.Position)).ToList();
        Assert.AreEqual(38, objects.Count);
        Assert.IsTrue(objects.All(o => o.CanBeginUse(player)));
        int providers = 0, bad = 0;
        foreach (var spell in Catalog.Templates.Where(t => t.IsNanoProgram && t.Stats.GetValueOrDefault(CharacterStat.MetaType) != 669
            && Enumerable.Range(546, 5).Any(i => t.Stats.GetValueOrDefault((CharacterStat)i) == 669)))
        {
            Assert.IsNotNull(player.TryRestoreBuff(NanoSpell.From(spell), player.Identity, ++providers, Deadline));
            bad += objects.Count(o => o.CanBeginUse(player));
            Assert.AreEqual(1, player.DrainExpiredBuffs(Deadline).Count);
        }
        Assert.AreEqual(18, providers);
        Assert.AreEqual(0, bad, "Shield allowed a control point use");
        Assert.IsTrue(objects.All(o => o.CanBeginUse(player)));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void PlacedControlPointChecksTheShieldBeforeAnyUseFeedback(bool bindSecondary)
    {
        const int field = 4380;
        var data = RequirementMaskTests.Data;
        var items = new ItemBuilder(Catalog, new StubLogger());
        using var world = new TriggerTestWorld(items: items, data: data, templates: Catalog, playfieldId: field);
        var player = world.First;
        var placement = data.GetPlayfieldGeometry(field).Dynels!.Dynels.First(d => d.TemplateId == 266771);
        var template = DynelEventSpells.WithOnUseFromDynel(
            items.CreateTemplate(placement.TemplateId, placement.TemplateId, 1), placement);
        // Use the authored identity and programs at the player's position so the range check is identical.
        var point = world.Add(placement.IdentityInstance, (IdentityType)placement.IdentityType, template, player.Position);
        var uses = new ItemUseService(world.Playfield, new StubLogger(), world.Playfield.GetRequiredService<InventoryMoveService>(),
            new StubInventoryRepository(), items);
        point.Stats.Set(CharacterStat.Side, 1);
        player.Stats.Set(CharacterStat.BattlestationSide, 1);
        if (bindSecondary)
        {
            player.Stats.Set(CharacterStat.SecondaryItemType, (int)point.Identity.Type);
            player.Stats.Set(CharacterStat.SecondaryItemInstance, point.Identity.Instance);
        }
        bool AlreadyOwned() => world.FirstSession.Sent.OfType<FormatFeedbackMessage>().Any(m =>
            m.FormattedMessage.Contains("already owns", StringComparison.Ordinal));

        var shield = player.TryRestoreBuff(NanoSpell.From(Catalog.Require(70300)), player.Identity, 50, Deadline);
        Assert.IsNotNull(shield);
        int ncu = player.UsedNcu;
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBegin(player, point));
        Assert.IsFalse(uses.HasPending(player.Identity.Instance));
        Assert.AreSame(shield, player.Buffs.Single());
        Assert.AreEqual(ncu, player.UsedNcu);
        Assert.IsFalse(player.SkillLocks.IsDirty);
        Assert.AreSame(shield, player.DrainExpiredBuffs(Deadline).Single());
        Assert.IsFalse(AlreadyOwned());
        Assert.IsTrue(point.CanBeginUse(player));
        world.FirstSession.Sent.Clear();
        Assert.AreNotEqual(ItemUseStart.Rejected, uses.TryBegin(player, point));
        uses.Tick(61);
        world.Tick(61);
        Assert.IsFalse(uses.HasPending(player.Identity.Instance));
        Assert.AreEqual(bindSecondary, AlreadyOwned());
    }

    static void Check(Func<ItemRequirement, bool?> resolve, int line, bool present)
    {
        foreach (int op in new[] { 92, 102 })
        {
            var row = new ItemRequirement { Operator = op, Value = line };
            bool expected = present == (op == 92);
            Assert.AreEqual(expected, resolve(row), $"operator {op}, B={line}");
            Assert.AreEqual(!expected, ItemTemplate.MeetsRequirements(
                [row, new() { Operator = (int)Operator.Not }], _ => 0, resolve));
        }
    }
}
