namespace SmokeLounge.AOtomation.Messaging.Tests
{
    using System;
    using System.IO;

    using Microsoft.VisualStudio.TestTools.UnitTesting;

    [TestClass]
    public class PlayfieldLocalitySafetyTests
    {
        [TestMethod]
        public void CellHeatSchedulingIsFailSafeAndExplicitlyOptIn()
        {
            string settings = ReadRepositoryFile(
                @"AORebirth\Libraries\Source\Utility\Config\LocalitySettings.cs");
            string config = ReadRepositoryFile(@"AORebirth\Config\Config.xml");
            string example = ReadRepositoryFile(@"AORebirth\Config\Config.example.xml");
            string policy = ReadRepositoryFile(@"AORebirth\Server\ZoneEngine_New\Core\Playfield\Locality\LocalityPolicy.cs");
            string scheduler = ReadRepositoryFile(@"AORebirth\Server\ZoneEngine_New\Core\Playfield\Locality\CellHeatScheduler.cs");

            // The shipped server opts in. Missing locality settings and the example remain fail-safe.
            StringAssert.Contains(settings, "public bool EnableCellHeatScheduling { get; set; }");
            StringAssert.Contains(policy, "bool enableCellHeatScheduling = settings != null && settings.EnableCellHeatScheduling;");
            string tick = ExtractBlock(scheduler, "internal void Tick(IEnumerable<Dynel> tracked, double heartbeatDeltaTime)");
            string fullRate = ExtractBlock(tick, "if ((!_grid.IsOutdoor && !_grid.IsDungeon) || !_policy.EnableCellHeatScheduling)");
            StringAssert.Contains(fullRate, "dynel.Tick(heartbeatDeltaTime);");
            StringAssert.Contains(fullRate, "return;");
            AssertScheduling(config, "true");
            AssertScheduling(example, "false");
        }

        private static void AssertScheduling(string config, string expected)
        {
            const string opening = "<EnableCellHeatScheduling>";
            Assert.AreEqual(2, config.Split(new[] { opening }, StringSplitOptions.None).Length, "Expected one scheduling setting.");
            StringAssert.Contains(config, opening + expected + "</EnableCellHeatScheduling>");
        }

        private static string ReadRepositoryFile(string relativePath)
        {
            return File.ReadAllText(
                Path.Combine(TestRepositoryRootResolver.FindFromCallerFilePath(), relativePath));
        }

        private static string ExtractBlock(string text, string signature)
        {
            int start = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.IsTrue(start >= 0, "Missing source signature: " + signature);

            int open = text.IndexOf('{', start);
            Assert.IsTrue(open >= 0, "Missing opening brace for: " + signature);

            int depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                if (text[i] == '{')
                {
                    depth++;
                }
                else if (text[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return text.Substring(start, i - start + 1);
                    }
                }
            }

            Assert.Fail("Unterminated source block: " + signature);
            return string.Empty;
        }
    }
}
