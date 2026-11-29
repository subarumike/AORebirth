namespace ZoneEngine_New.Tests;

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Quests.Dungeons;

[TestClass]
public sealed class DungeonArchiveAdmissionTests
{
    [TestMethod]
    public void ValidatesOriginalArchiveAndResolvesOlderReferencesAfterIndexSwitch()
    {
        string firstRoot = RequiredRoot("AO_REBIRTH_DUNGEON_TEST_ROOT");
        string secondRoot = RequiredRoot("AO_REBIRTH_DUNGEON_TEST_RESTART_ROOT");
        RetainedDungeonContent.ValidatePackage(firstRoot);
        RetainedDungeonContent.ValidatePackage(secondRoot);
        using JsonDocument first = ReadIndex(firstRoot);
        using JsonDocument second = ReadIndex(secondRoot);

        var reader = new RetainedDungeonContent(secondRoot);
        foreach (JsonProperty style in first.RootElement.GetProperty("Styles").EnumerateObject())
        {
            string? originalIdentity = style.Value.GetString();
            Assert.IsNotNull(originalIdentity);
            Assert.AreNotEqual(originalIdentity, second.RootElement.GetProperty("Styles").GetProperty(style.Name).GetString());
            int styleId = int.Parse(style.Name, System.Globalization.CultureInfo.InvariantCulture);
            var reference = new DungeonContentReference(DungeonContentReference.SupportedSchemaVersion, styleId, originalIdentity);
            var original = reader.Resolve(reference, out NpcTemplateCatalog npcs);
            Assert.AreEqual(reference, original.Reference);
            Assert.AreEqual(styleId, original.Catalog.StyleId);
            Assert.IsTrue(original.Catalog.Rooms.Any());
            Assert.IsTrue(npcs.LeafCount > 0);
        }
    }

    static JsonDocument ReadIndex(string root) => JsonDocument.Parse(
        File.ReadAllBytes(Path.Combine(root, RetainedDungeonContent.CurrentFile)));

    static string RequiredRoot(string setting) => Environment.GetEnvironmentVariable(setting)
        ?? throw new AssertFailedException("The verified retained archive fixture is required: " + setting);
}
