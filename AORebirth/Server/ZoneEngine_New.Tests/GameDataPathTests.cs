namespace ZoneEngine_New.Tests
{
    using System;
    using System.IO;

    using AORebirth.Core.GameData;

    using Microsoft.VisualStudio.TestTools.UnitTesting;

    using ZoneEngine_New.Core.GameData;

    [TestClass]
    [DoNotParallelize]
    public sealed class GameDataPathTests
    {
        [TestMethod]
        public void CheckoutUsesRootGameDataUnlessOverriddenAndExplicitPackagesStayIsolated()
        {
            string? previous = Environment.GetEnvironmentVariable(GameDataPaths.EnvironmentVariableName);
            DirectoryInfo? checkout = new DirectoryInfo(AppContext.BaseDirectory);
            while (checkout != null && !File.Exists(Path.Combine(checkout.FullName, "AI_START_HERE.md")))
                checkout = checkout.Parent;
            Assert.IsNotNull(checkout, "Run from a repository build output.");
            string canonical = Path.Combine(checkout.FullName, "GameData");
            string overrideRoot = Path.Combine(Path.GetTempPath(), "AORebirthGameDataOverride_" + Guid.NewGuid().ToString("N"));
            try
            {
                Environment.SetEnvironmentVariable(GameDataPaths.EnvironmentVariableName, null);
                Assert.AreEqual(canonical, GameDataPaths.ResolveRuntimeRoot());

                Environment.SetEnvironmentVariable(GameDataPaths.EnvironmentVariableName, "   ");
                Assert.AreEqual(canonical, GameDataPaths.ResolveRuntimeRoot());

                Environment.SetEnvironmentVariable(GameDataPaths.EnvironmentVariableName, "  " + overrideRoot + "  ");
                Assert.AreEqual(Path.GetFullPath(overrideRoot), GameDataPaths.ResolveRuntimeRoot());

                string fixture = Path.Combine(overrideRoot, "package");
                string packaged = Directory.CreateDirectory(Path.Combine(fixture, GameDataPaths.RootFolderName)).FullName;
                Assert.AreEqual(packaged, GameDataPaths.Resolve(fixture));

                var store = new GameDataStore(new StubLogger());
                Assert.AreEqual(Path.GetFullPath(overrideRoot), store.RootPath);
            }
            finally
            {
                Environment.SetEnvironmentVariable(GameDataPaths.EnvironmentVariableName, previous);
                if (Directory.Exists(overrideRoot))
                    Directory.Delete(overrideRoot, recursive: true);
            }
        }
    }
}
