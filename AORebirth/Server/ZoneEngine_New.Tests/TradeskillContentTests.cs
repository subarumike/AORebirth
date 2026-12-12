namespace ZoneEngine_New.Tests;

using System.IO;
using System.Linq;

using AORebirth.Core.GameData;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Tradeskills;

[TestClass]
public sealed class TradeskillContentTests
{
    [TestMethod]
    public void ReloadPublishesOnlyCompleteValidatedCatalogsAndKeepsBaseSkillLabels()
    {
        using var files = new TemporaryFiles();
        string baseFile = Path.Combine(files.Directory.FullName, TradeskillCatalog.FileName);
        string overrideDirectory = files.Directory.CreateSubdirectory("overlay").FullName;
        string overrideFile = Path.Combine(overrideDirectory, TradeskillCatalog.FileName);
        int skill = (int)CharacterStat.MechanicalEngineering;
        File.WriteAllText(baseFile, Recipe(3));
        File.WriteAllText(overrideFile, Recipe(4));
        File.WriteAllText(Path.Combine(files.Directory.FullName, GameDataPaths.TextFileName), SkillText("Base label"));
        File.WriteAllText(Path.Combine(overrideDirectory, GameDataPaths.TextFileName), SkillText("Override label"));

        var provider = new GameDataContentProvider(files.Directory.FullName, overrideDirectory);
        using var world = new InventoryActionTests.World();
        var templates = new StubCatalog().Add(1, 1).Add(2, 1).Add(3, 1).Add(4, 1).Add(5, 1);
        var slot = TradeskillContent.Register(provider, id => templates.TryGet(id, out _));
        world.Add(10, 1, 64, 1);
        world.Add(11, 1, 65, 2);
        world.Add(12, 1, 66, 1);
        world.Add(13, 1, 67, 2);
        var logger = new StubLogger();
        var service = new TradeskillService(slot, world.Actions, new ItemBuilder(templates, world.Ids, logger), templates, logger);
        var registry = new GameDataReloadRegistry([new TradeskillsReload(service)]);
        Assert.AreEqual(4, service.Catalog.Recipes.Single().Result.LowId);
        Assert.IsTrue(slot.Current.Value.StatNames.TryGet(skill, out string? label));
        Assert.AreEqual("Base label", label);
        Assert.AreEqual(ContentFileSource.Override, slot.Current.Files.Single().Source);
        Craft(64, 65, 4);

        File.WriteAllText(overrideFile, Recipe(5));
        var accepted = registry.Reload(TradeskillCatalog.ReloadName);
        Assert.IsTrue(accepted.Ok);
        Assert.AreEqual(1, accepted.Entries);
        Assert.AreEqual(5, service.Catalog.Recipes.Single().Result.LowId);
        Craft(66, 67, 5);
        ContentSnapshot<TradeskillContent> published = slot.Current;

        File.WriteAllText(overrideFile, Recipe(999));
        Reject("unresolved item template 999");
        File.WriteAllText(overrideFile, "{bad json");
        Reject("not published");
        Assert.AreSame(published.Value.Catalog, service.Catalog);

        File.Delete(overrideFile);
        Assert.IsTrue(registry.Reload(TradeskillCatalog.ReloadName).Ok);
        Assert.AreEqual(3, service.Catalog.Recipes.Single().Result.LowId);
        Assert.AreEqual(ContentFileSource.Base, slot.Current.Files.Single().Source);
        published = slot.Current;
        File.Delete(baseFile);
        Reject("Required GameData file is missing");

        string SkillText(string name) => $$"""[{"category":2003,"id":{{skill}},"text":"{{name}}"}]""";

        void Craft(int sourceSlot, int targetSlot, int expectedResult)
        {
            int before = world.Persistence.Calls;
            var source = new Identity { Type = IdentityType.Inventory, Instance = sourceSlot };
            var target = new Identity { Type = IdentityType.Inventory, Instance = targetSlot };
            Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(world.Player, source, target));
            Assert.AreEqual(before + 1, world.Persistence.Calls);
            var result = world.Player.Inventory.Inventory.Content.Values.Single(item => item.LowId == expectedResult);
            Assert.AreEqual(expectedResult, world.Persistence.Rows[result.InstanceId].LowId);
        }

        void Reject(string problem)
        {
            var rejected = registry.Reload(TradeskillCatalog.ReloadName);
            Assert.IsFalse(rejected.Ok);
            Assert.AreEqual(1, rejected.Entries);
            StringAssert.Contains(rejected.Problems.Single(), problem);
            Assert.AreSame(published, slot.Current);
        }
    }

    [TestMethod]
    public void EnabledTradeskillXpRequiresAnExplicitRate()
    {
        using var files = new TemporaryFiles();
        string path = Path.Combine(files.Directory.FullName, GameplaySettings.ConfigFileName);
        WriteXp("{}");
        GameplayXp disabled = GameplaySettings.Load(path).Xp;
        Assert.IsFalse(disabled.TradeskillGrantsXp);
        Assert.IsNull(disabled.TradeskillXpPerQl);

        WriteXp("{\"tradeskillGrantsXp\":true}");
        var missingRate = Assert.ThrowsExactly<InvalidDataException>(() => GameplaySettings.Load(path));
        StringAssert.Contains(missingRate.Message, "xp.tradeskillXpPerQl is required");

        WriteXp("{\"tradeskillGrantsXp\":true,\"tradeskillXpPerQl\":7}");
        GameplayXp enabled = GameplaySettings.Load(path).Xp;
        Assert.IsTrue(enabled.TradeskillGrantsXp);
        Assert.AreEqual<int?>(7, enabled.TradeskillXpPerQl);

        void WriteXp(string xp) => File.WriteAllText(path, $$"""{"stuckLocation":{"playfield":4582,"x":0,"y":0,"z":0},"xp":{{xp}}}""");
    }

    static string Recipe(int result) => $$"""
        { "Recipes": [{ "Key": "test", "Source": [1], "Target": [2], "AnyOrder": false,
          "Result": { "LowId": {{result}}, "HighId": {{result}} }, "ResultQl": "Source",
          "ConsumeSource": true, "ConsumeTarget": true }] }
        """;

    sealed class TemporaryFiles : System.IDisposable
    {
        internal DirectoryInfo Directory { get; } = System.IO.Directory.CreateTempSubdirectory("aorebirth-tradeskills-");

        public void Dispose() => Directory.Delete(recursive: true);
    }
}
