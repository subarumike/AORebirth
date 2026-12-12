namespace ZoneEngine_New.Tests;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Tradeskills;

[TestClass]
public sealed class TradeskillFixedValueTests
{
    [TestMethod]
    public void Fixed_value_is_parsed_and_wins_over_percent_at_any_ql()
    {
        TradeskillCatalog catalog = TradeskillCatalog.Parse("""
            { "Recipes": [
              { "Key": "1>2", "Source": [1], "Target": [2, 5], "Result": { "LowId": 3, "HighId": 4 },
                "ResultQl":"Target","AnyOrder":false,"ConsumeSource":false,"ConsumeTarget":false,
                "Skills": [
                  {"Stat":125,"Value":325,"QlBasis":"Target","Rounding":"Ceiling"},
                  {"Stat":126,"Percent":250,"QlBasis":"Target","Rounding":"Ceiling"}
                ] }
            ] }
            """);
        Assert.IsTrue(catalog.TryMatch(1, 1, 2, 2, out TradeskillRecipe recipe, out _));
        TradeskillSkill fixedSkill = recipe.Skills[0], percentSkill = recipe.Skills[1];
        Assert.AreEqual(325, fixedSkill.Value);
        Assert.AreEqual(325, TradeskillService.SkillNeeded(fixedSkill, 1));
        Assert.AreEqual(325, TradeskillService.SkillNeeded(fixedSkill, 200));
        Assert.AreEqual(500, TradeskillService.SkillNeeded(percentSkill, 200), "no Value keeps Percent x QL");
        Assert.AreEqual(3, TradeskillService.SkillNeeded(percentSkill, 1), "rounded up");
    }

    [TestMethod]
    public void Decimal_percent_is_exact_and_min_result_ql_parses()
    {
        TradeskillCatalog catalog = TradeskillCatalog.Parse("""
            { "Recipes": [
              { "Key": "1>2", "Source": [1], "Target": [2], "Result": { "LowId": 3, "HighId": 3 }, "MinResultQl": 100,
                "ResultQl":"Target","AnyOrder":false,"ConsumeSource":false,"ConsumeTarget":false,
                "Skills": [ {"Stat":160,"Percent":322.5,"QlBasis":"Target","Rounding":"Ceiling"} ] }
            ] }
            """);
        Assert.IsTrue(catalog.TryMatch(1, 1, 2, 2, out TradeskillRecipe recipe, out _));
        Assert.AreEqual(100, recipe.MinResultQl);
        Assert.AreEqual(645, TradeskillService.SkillNeeded(recipe.Skills[0], 200), "3.225 x 200 is exactly 645, not 646");
        Assert.AreEqual(323, TradeskillService.SkillNeeded(recipe.Skills[0], 100), "322.5 rounds up");
        Assert.AreEqual(320, TradeskillService.SkillNeeded(recipe.Skills[0], 99), "3.225 x 99 = 319.275");
    }
}
