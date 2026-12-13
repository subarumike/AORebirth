namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AORebirth.Core.GameData;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Movement;
using ZoneEngine_New.Core.WorldSimulation;
using AoVector3 = AORebirth.Core.Vector.Vector3;

public sealed partial class AdonisCorpseLootTests
{
    // Change only the policy root; delegate all collision, travel and catalog inputs to the same canonical store.
    public class WaterPolicyRoot : DispatchProxy
    {
        public IGameData Source = null!;
        public string Root = "";
        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => method!.Name == "get_RootPath" ? Root : method.Invoke(Source, args);
    }

    [TestMethod]
    [TestCategory("AdonisContinuousTraversal")]
    public void ContinuousOrdinaryMovementKeepsAbyssRoutesFreeOfSavePointTriggers()
    {
        string root = Path.Combine(Path.GetTempPath(), "adonis-route-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string water = GameDataPaths.PlayfieldWaterRelativePath(4873);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, water))!);
            File.Copy(Path.Combine(Before.Value.RootPath, water), Path.Combine(root, water));
            File.Copy(AdonisWaterExitTests.SourcePolicy(), Path.Combine(root, "WaterExits.json"));
            var data = DispatchProxy.Create<IGameData, WaterPolicyRoot>();
            ((WaterPolicyRoot)data).Source = Before.Value;
            ((WaterPolicyRoot)data).Root = root;
            var destinations = new DestinationsCatalog();
            destinations.ConfigureRoot(Before.Value.RootPath);
            var geometry = Before.Value.GetPlayfieldGeometry(4873);
            using var before = PlayfieldWorldSimulation.Create(4873, geometry, Before.Value.GetPlayfieldMetaData(4873),
                destinations, Before.Value, new StubLogger(), Items.Value);
            using var after = PlayfieldWorldSimulation.Create(4873, geometry, Before.Value.GetPlayfieldMetaData(4873),
                destinations, data, new StubLogger(), Items.Value);
            Assert.IsTrue(after.HardStaticCount > 0, "Use the actual terrain and collision bake.");
            Assert.AreEqual(11, before.WaterExitTriggerCount);
            Assert.AreEqual(0, after.WaterExitTriggerCount);
            ZoneTriggerVolume[] Triggers(PlayfieldWorldSimulation simulation)
            {
                var catalog = typeof(PlayfieldWorldSimulation).GetField("_triggers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(simulation)!;
                return ((List<ZoneTriggerVolume>)catalog.GetType().GetField("_all", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(catalog)!).Where(t => t.Kind != ZoneTriggerKind.WaterExit).ToArray();
            }
            string Signature(ZoneTriggerVolume t) => $"{t.Kind}:{t.DynelInstance}:{t.DestPlayfieldId}:{t.DestIndex}:{t.MinX:R}:{t.MaxX:R}:{t.MinY:R}:{t.MaxY:R}:{t.MinZ:R}:{t.MaxZ:R}";
            CollectionAssert.AreEqual(Triggers(before).Select(Signature).ToArray(), Triggers(after).Select(Signature).ToArray(),
                "All native non-water zoning volumes and destinations remain identical.");
            Assert.IsTrue(Triggers(after).Length > 0);

            using var world = new World(Before.Value, Items.Value, 4873);
            world.Player.Playfield!.WorldAccess.Instance = after;
            world.Player.Stats.Set(CharacterStat.GmLevel, 0);
            AoVector3 lament = new(2232, 56, 1522);
            var routes = new[]
            {
                new[] { lament, new AoVector3(2055, 56, 1699) }, // NW
                new[] { lament, new AoVector3(2232, 56, 1772) }, // N
                new[] { lament, new AoVector3(2409, 56, 1699) }, // NE
                // Sanctuary landing, original SLIT placements, then approach to the original Penumbra gate.
                new[] { new AoVector3(1961, 1.2, 2460), new AoVector3(1591.4233, 4.700873, 3195.889),
                    new AoVector3(1447.7607, 1.2702783, 3394.8748), new AoVector3(1895.5, 40.8, 3915) }
            };
            int steps = 0;
            foreach (var route in routes)
            foreach (var path in new[] { route, route.Reverse().ToArray() })
            {
                world.Player.Motor.Warp(path[0]); // Fixture placement only; every traversal step uses normal inbound validation.
                var overlapping = new HashSet<int>();
                for (int segment = 1; segment < path.Length; segment++)
                {
                    var a = path[segment - 1]; var b = path[segment];
                    int count = (int)Math.Ceiling(Math.Sqrt(Math.Pow(b.x - a.x, 2) + Math.Pow(b.z - a.z, 2)) / 0.25);
                    for (int i = 1; i <= count; i++)
                    {
                        double f = (double)i / count;
                        var previous = world.Player.Position;
                        Assert.IsTrue(world.Player.Motor.Consume(new CharDCMoveMessage
                        {
                            Identity = world.Player.Identity, MoveType = (byte)MovementAction.Update,
                            Heading = new() { W = 1 }, Coordinates = new((float)(a.x + (b.x - a.x) * f),
                                (float)(a.y + (b.y - a.y) * f), (float)(a.z + (b.z - a.z) * f))
                        }), $"route segment {segment} step {i}");
                        if (after.TryResolveZoneCrossing(previous.xf, previous.zf, world.Player.Position,
                            overlapping, default, out var crossing))
                            Assert.AreNotEqual(ZoneTriggerKind.WaterExit, crossing.Trigger.Kind);
                        steps++;
                    }
                }
            }
            Assert.IsTrue(steps > 10000);
            // This validates geometry-backed server admission and trigger selection, not original-client collision walking.
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
