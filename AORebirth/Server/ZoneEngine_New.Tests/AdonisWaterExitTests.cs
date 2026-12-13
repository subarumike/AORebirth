namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using AORebirth.Core.GameData;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.WorldSimulation;

[TestClass]
public sealed class AdonisWaterExitTests
{
    [TestMethod]
    public void AbyssWaterIsTraversableWithoutChangingTheSurfaceSeaOrGardenExits()
    {
        string? canonical = Environment.GetEnvironmentVariable("AO_REBIRTH_ADONIS_ACCEPTANCE_GAMEDATA");
        if (string.IsNullOrWhiteSpace(canonical))
            Assert.Inconclusive("Select the canonical Adonis GameData explicitly.");
        string root = Path.Combine(Path.GetTempPath(), "adonis-water-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (int pf in new[] { 4872, 4873, 4687 })
            {
                string relative = GameDataPaths.PlayfieldWaterRelativePath(pf);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, relative))!);
                File.Copy(Path.Combine(canonical!, relative), Path.Combine(root, relative));
            }

            // Reproduce the old unlisted-playfield fallback against the actual native water meshes.
            using (var before = Bake(root, 4873))
            {
                Assert.AreEqual(11, before.WaterExitTriggerCount);
                var volumes = Volumes(before);
                var waters = PlayfieldWaterDat.Parse(File.ReadAllBytes(Path.Combine(root,
                    GameDataPaths.PlayfieldWaterRelativePath(4873))), out int pf);
                Assert.AreEqual(4873, pf);
                // Original Clan Lament Lagoon exit, and the configured Dalja sanctuary water landing.
                foreach (var landing in new[] { (X: 2232f, Y: 56f, Z: 1522f), (X: 1961f, Y: 1.2f, Z: 2460f) })
                foreach (float dx in new[] { -1f, 0f, 1f })
                {
                    Assert.IsTrue(volumes.TrySample(landing.X, landing.Z,
                        landing.X + dx, landing.Y, landing.Z + 1, [], out var reported));
                    Assert.AreEqual(WaterExit.ToSavePoint, reported.Volume.DestPlayfieldId);
                }
                foreach (var water in waters)
                {
                    Assert.AreEqual(0x152, water.Flags);
                    int a = water.Triangles[0] * 3, b = water.Triangles[1] * 3, c = water.Triangles[2] * 3;
                    float x = (water.Vertices[a] + water.Vertices[b] + water.Vertices[c]) / 3;
                    float z = (water.Vertices[a + 2] + water.Vertices[b + 2] + water.Vertices[c + 2]) / 3;
                    Assert.IsTrue(volumes.TrySample(x - 0.1f, z - 0.1f, x, -1, z, [], out var hit));
                    Assert.AreEqual(ZoneTriggerKind.WaterExit, hit.Volume.Kind);
                    Assert.AreEqual(WaterExit.ToSavePoint, hit.Volume.DestPlayfieldId);
                }
            }

            // A fresh root avoids the intentional per-root immutable policy cache.
            string afterRoot = Path.Combine(root, "accepted");
            Directory.CreateDirectory(afterRoot);
            File.Copy(SourcePolicy(),
                Path.Combine(afterRoot, "WaterExits.json"));
            foreach (int pf in new[] { 4872, 4873, 4687 })
            {
                string relative = GameDataPaths.PlayfieldWaterRelativePath(pf);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(afterRoot, relative))!);
                File.Copy(Path.Combine(root, relative), Path.Combine(afterRoot, relative));
                using var after = Bake(afterRoot, pf);
                if (pf == 4873)
                {
                    Assert.AreEqual(0, after.WaterExitTriggerCount);
                    var waters = PlayfieldWaterDat.Parse(File.ReadAllBytes(Path.Combine(afterRoot, relative)), out _);
                    foreach (var water in waters)
                    {
                        int a = water.Triangles[0] * 3, b = water.Triangles[1] * 3, c = water.Triangles[2] * 3;
                        float x = (water.Vertices[a] + water.Vertices[b] + water.Vertices[c]) / 3;
                        float z = (water.Vertices[a + 2] + water.Vertices[b + 2] + water.Vertices[c + 2]) / 3;
                        foreach (float direction in new[] { -1f, 1f })
                        {
                            Assert.IsFalse(Volumes(after).TrySample(x - direction, z - direction, x, -1, z, [], out _));
                            Assert.IsFalse(Volumes(after).TrySample(x, z, x - direction, -1, z - direction, [], out _));
                        }
                    }
                }
                else
                    Assert.IsTrue(after.WaterExitTriggerCount > 0, "Legitimate surface/garden water exits remain active.");
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    static PlayfieldWorldSimulation Bake(string root, int pf)
    {
        var data = new StubGameData(HashItemCatalog.Parse(null), rootPath: root);
        var world = (PlayfieldWorldSimulation)Activator.CreateInstance(typeof(PlayfieldWorldSimulation),
            BindingFlags.Instance | BindingFlags.NonPublic, null,
            [pf, null, null, null, data, new StubLogger()], null)!;
        typeof(PlayfieldWorldSimulation).GetMethod("BakeWaterExitTriggers", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(world, [root, pf]);
        return world;
    }

    static TriggerVolumeCatalog Volumes(PlayfieldWorldSimulation world)
        => (TriggerVolumeCatalog)typeof(PlayfieldWorldSimulation).GetField("_triggers", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(world)!;

    internal static string SourcePolicy()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string path = Path.Combine(dir.FullName, "AORebirth", "GameData", "WaterExits.json");
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException("The owning checkout's water policy is required.");
    }
}
