namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AORebirth.Core.GameData;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Knubot;

[TestClass]
public sealed class RequirementMaskTests
{
    internal static readonly GameDataStore Data = new(new StubLogger(), teleportDestinations: null,
        gameDataRoot: GameDataPaths.ResolveRuntimeRoot());
    static readonly Lazy<ItemTemplateCatalog> Templates = new(() => new ItemTemplateCatalog(Data, new StubLogger()));
    internal static ItemTemplateCatalog Catalog => Templates.Value;

    [TestMethod]
    public void ScalarAndPostfixNegationPreserveAllThirtyTwoBits()
    {
        var inverse = new ItemRequirement { Operator = (int)Operator.Not };
        foreach (int mask in new[] { 0, 1, 2, 3, 6, 9, int.MinValue, int.MinValue | 1, -1 })
        {
            var row = new ItemRequirement { Operator = 22, StatNumber = (int)CharacterStat.Flags, Value = mask };
            var clear = new ItemRequirement { Operator = 107, StatNumber = row.StatNumber, Value = mask };
            foreach (int value in new[] { 0, 1, 2, 3, 4, 7, 8, 9, int.MinValue, int.MinValue | 1, int.MaxValue, -1 })
            {
                bool includes = (mask & ~value) == 0;
                string input = $"value={value:X8}, mask={mask:X8}";
                Assert.AreEqual(includes, ItemTemplate.EvaluateRequirement(value, row), input);
                Assert.AreEqual(!includes, ItemTemplate.MeetsRequirements([row, inverse], _ => value), input);
                Assert.AreEqual((value & mask) == 0, ItemTemplate.MeetsRequirements([clear], _ => value), input);
            }
        }
    }

    [TestMethod]
    public void AllConvertedMasksAndEveryExposedProgramMatchTheOriginalRule()
    {
        int actions = 0, effects = 0, single = 0, zero = 0, multiple = 0, programs = 0;
        var exposed = new HashSet<int>();
        var wrongLeaves = new List<string>();
        var wrongPrograms = new List<string>();
        foreach (ItemTemplate item in Catalog.Templates)
        {
            foreach (var action in item.Actions)
                Check(item.Id, action.Requirements, true);
            foreach (var spell in item.SpellList.Values.SelectMany(rows => rows))
                Check(item.Id, spell.Requirements, false);
        }

        // Include the build and restriction nanos bound by PetShellProgram.
        Assert.AreEqual(131809, Catalog.Templates.Count);
        Assert.AreEqual((13762, 736, 14464, 6, 28, 27, 26), (actions, effects, single, zero, multiple, programs, exposed.Count));
        Assert.IsTrue(wrongLeaves.Count == 0 && wrongPrograms.Count == 0,
            $"{wrongLeaves.Count} wrong leaves [{string.Join(", ", wrongLeaves)}], " +
            $"{wrongPrograms.Count} wrong programs [{string.Join(", ", wrongPrograms)}]");

        void Check(int id, List<ItemRequirement> rows, bool action)
        {
            ItemRequirement? probe = null;
            foreach (ItemRequirement row in rows)
            {
                if (row.Operator != 22)
                    continue;
                if (action) actions++;
                else effects++;
                int mask = row.Value;
                int bits = BitOperations.PopCount(unchecked((uint)mask));
                if (bits == 1) single++;
                else
                {
                    if (bits == 0) zero++;
                    else multiple++;
                    probe ??= row;
                }

                int witness = mask & unchecked(-mask);
                // A single matching bit satisfies precisely the zero and one-bit cases.
                if (ItemTemplate.EvaluateRequirement(witness, row) != (bits <= 1))
                    wrongLeaves.Add($"{id}/{row.StatNumber}/{mask}");
                if (mask != 0)
                {
                    Assert.IsFalse(ItemTemplate.EvaluateRequirement(~mask, row), $"id={id}");
                    Assert.IsTrue(ItemTemplate.EvaluateRequirement(mask | int.MinValue, row), $"id={id}");
                }
            }
            if (probe == null)
                return;
            exposed.Add(id);
            programs++;

            // Supply the other authored conjuncts. Keep every link and alternative,
            // including the separate exact profession and weapon-type alternatives.
            var stats = new Dictionary<int, int>();
            foreach (var row in rows)
                switch ((Operator)row.Operator)
                {
                    case Operator.GreaterThan: stats[row.StatNumber] = row.Value + 1; break;
                    case Operator.EqualTo: stats[row.StatNumber] = row.Value; break;
                    case Operator.BitAnd: stats[row.StatNumber] = row.Value; break;
                }
            bool? Resolve(ItemRequirement row) => (Operator)row.Operator switch
            {
                Operator.HasPerk or Operator.IsPerkUnlocked => true,
                Operator.HasRunningNanoLine => false,
                _ => null
            };
            bool Run(int value)
            {
                stats[probe.StatNumber] = value;
                return ItemTemplate.MeetsRequirements(rows, stat => stats.GetValueOrDefault((int)stat), Resolve);
            }
            int partial = probe.Value & unchecked(-probe.Value);
            bool actual = Run(partial);
            bool full = Run(probe.Value);
            if (actual != (probe.Value == 0) || !full)
                wrongPrograms.Add($"{id}/{(action ? "action" : "effect")}={actual}/{full}");
        }
    }

    [TestMethod]
    public void NumericDialogueAndWieldUseTheSameConvertedExpansionCheck()
    {
        ItemTemplate item = Catalog.Require(211280);
        var program = item.Actions.Single(row => row.ActionType == (int)ActionType.ToWield).Requirements;
        var actor = TestWorld.CreatePlayer(1);
        actor.Stats.Set(CharacterStat.Rifle, 11);
        actor.Stats.Set(CharacterStat.AimedShot, 11);
        var dialog = new KnubotRequirementCondition(program.ToArray());
        var context = new KnubotContext(actor, null!, null!, false, null!);
        foreach (int expansion in new[] { 0, 1, 2, 3, 7 })
        {
            actor.Stats.Set(CharacterStat.Expansion, expansion);
            bool expected = expansion is 3 or 7;
            Assert.AreEqual(expected, dialog.Passes(context));
            Assert.AreEqual(expected, item.MeetsActionRequirements(stat => actor.Stats.Get(stat), ActionType.ToWield));
        }
    }
}
