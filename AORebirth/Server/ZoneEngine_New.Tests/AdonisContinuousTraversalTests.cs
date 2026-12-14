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
            IGameData WaterInput(string folder, bool withPolicy)
            {
                string selected = Path.Combine(root, folder);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(selected, water))!);
                File.Copy(Path.Combine(Before.Value.RootPath, water), Path.Combine(selected, water));
                if (withPolicy)
                    File.Copy(AdonisWaterExitTests.SourcePolicy(), Path.Combine(selected, "WaterExits.json"));
                var data = DispatchProxy.Create<IGameData, WaterPolicyRoot>();
                ((WaterPolicyRoot)data).Source = Before.Value;
                ((WaterPolicyRoot)data).Root = selected;
                return data;
            }
            // The installed catalog already contains the correction. Reproduce the old unlisted
            // fallback explicitly and compare it with the source policy using the same mesh.
            var destinations = new DestinationsCatalog();
            destinations.ConfigureRoot(Before.Value.RootPath);
            var geometry = Before.Value.GetPlayfieldGeometry(4873);
            using var before = PlayfieldWorldSimulation.Create(4873, geometry, Before.Value.GetPlayfieldMetaData(4873),
                destinations, WaterInput("unlisted", false), new StubLogger(), Items.Value);
            using var after = PlayfieldWorldSimulation.Create(4873, geometry, Before.Value.GetPlayfieldMetaData(4873),
                destinations, WaterInput("listed", true), new StubLogger(), Items.Value);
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

    static PlayfieldWorldSimulation RouteSimulation(int playfield)
    {
        var data = Before.Value;
        var destinations = new DestinationsCatalog();
        destinations.ConfigureRoot(data.RootPath);
        return PlayfieldWorldSimulation.Create(playfield, data.GetPlayfieldGeometry(playfield),
            data.GetPlayfieldMetaData(playfield), destinations, data, new StubLogger(), Items.Value);
    }

    [TestMethod]
    [TestCategory("ShadowlandsWaterRoutes")]
    public void PenumbraBridgeUsesLocalWaterHeightOnEntryExitAndReentry()
    {
        const int valley = 4321;
        using var sim = RouteSimulation(valley);
        using var world = new World(Before.Value, Items.Value, valley);
        var player = world.Player;
        player.Playfield!.WorldAccess.Instance = sim;
        player.Stats.Set(CharacterStat.GmLevel, 0);
        Assert.AreEqual(4, sim.WaterExitTriggerCount);
        // Terminal 226070 lands at (1860, 15, 93). Follow the collision surface north and
        // across the western span over the terrain gap. The sea's highest vertex is at 26.15.
        var path = new List<AoVector3> { new(1860, 15, 93) };
        for (float z = 93.25f; z <= 246; z += .25f)
        {
            float x = 1860f - Math.Clamp((z - 144) * 42 / 48, 0, 42);
            Assert.IsTrue(sim.TryRaycastDown(new AoVector3(x, 41, z), 42, out var feet), $"No floor at {x},{z}");
            Assert.IsTrue(feet.y > 13 && feet.y < 41, $"Unexpected floor at {x},{z}: {feet.y}");
            if (z == 190)
                Assert.IsTrue(feet.y > 22 && feet.y < 24);
            path.Add(feet);
        }

        foreach (var route in new[] { path.ToArray(), path.AsEnumerable().Reverse().ToArray() })
        {
            player.Motor.Warp(route[0]);
            var overlap = new HashSet<int>();
            foreach (var point in route.Skip(1))
            {
                var previous = player.Position;
                Assert.IsTrue(player.Motor.Consume(new CharDCMoveMessage
                {
                    Identity = player.Identity, MoveType = (byte)MovementAction.Update,
                    Heading = new() { W = 1 }, Coordinates = new(point.xf, point.yf, point.zf)
                }));
                Assert.IsFalse(sim.TryResolveZoneCrossing(previous.xf, previous.zf, player.Position,
                    overlap, default, out _), $"Unexpected crossing at {point.x},{point.y},{point.z}");
            }
        }

        // At this X/Z the triangle is Y=12.064. A real fall through it must still zone.
        var triggers = (TriggerVolumeCatalog)typeof(PlayfieldWorldSimulation)
            .GetField("_triggers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(sim)!;
        var active = new HashSet<int>();
        triggers.CollectOverlapping(1860, 12.1f, 190, active);
        for (int pass = 0; pass < 2; pass++)
        {
            Assert.IsTrue(sim.TryResolveZoneCrossing(1860, 190, new(1860, 12, 190), active, default, out var hit));
            Assert.AreEqual(ZoneTriggerKind.WaterExit, hit.Trigger.Kind);
            Assert.AreEqual(605, hit.DestPlayfieldId);
            Assert.IsFalse(sim.TryResolveZoneCrossing(1860, 190, new(1860, 12, 190), active, default, out _));
            triggers.ClearOverlapOutside(1860, 12.1f, 190, active);
        }
    }

    [TestMethod]
    [TestCategory("ShadowlandsWaterRoutes")]
    public void CityNorthJumpAndSwimStayAboveTheAdonisFallExit()
    {
        using var sim = RouteSimulation(4872);
        using var world = new World(Before.Value, Items.Value, 4872);
        var player = world.Player;
        player.Playfield!.WorldAccess.Instance = sim;
        player.Stats.Set(CharacterStat.GmLevel, 0);
        var motor = player.Motor;
        var overlap = new HashSet<int>();
        void NoExit(AoVector3 previous)
        {
            var p = player.Position;
            Assert.IsFalse(sim.TryResolveZoneCrossing(previous.xf, previous.zf, p, overlap,
                default, out _), $"Unexpected exit at ({p.x}, {p.y}, {p.z})");
        }
        void Move(MovementAction action, AoVector3 point)
        {
            var previous = player.Position;
            Assert.IsTrue(motor.Consume(new CharDCMoveMessage
            {
                Identity = player.Identity, MoveType = (byte)action,
                Heading = new() { Y = 0.38268343f, W = 0.92387953f }, Coordinates = new(point.xf, point.yf, point.zf)
            }), action.ToString());
            NoExit(previous);
        }

        // Dalja garden PYTR / 244984. Drive the client jump and splashdown with ordinary move messages.
        var landing = new AoVector3(1591, 132, 1484);
        motor.Warp(landing);
        Move(MovementAction.JumpStart, landing);
        for (int i = 1; i <= 100; i++)
        {
            double t = i / 100.0;
            Move(MovementAction.Update, new(1591 + 19 * t, 132 + 8 * t - 61 * t * t, 1484 + 16 * t));
        }
        Move(MovementAction.SwitchToSwim, new(1610, 79, 1500));
        Move(MovementAction.ForwardStart, player.Position);
        Assert.AreEqual(MovementState.Swim, motor.State);
        // No coordinate corrections while holding forward. Gravity used to trip the sea at Y=1.
        for (int tick = 0; tick < 100; tick++)
        {
            var previous = player.Position;
            motor.Tick(.05);
            NoExit(previous);
        }
        Assert.IsTrue(player.Position.x > 1611 && player.Position.z > 1501, player.Position.ToString());
        Assert.AreEqual(79.0, player.Position.y, .1);
        Move(MovementAction.ForwardStop, player.Position);
        var start = player.Position;
        foreach (int direction in new[] { 1, -1 })
        for (int i = 1; i <= 600; i++)
        {
            int step = direction > 0 ? i : 600 - i;
            Move(MovementAction.Update, new(start.x + step * .15, 79, start.z + step * .15));
        }
        Assert.IsTrue(sim.TryResolveZoneCrossing(1610, 1500, new(1610, .5, 1500), [], default, out var hit));
        Assert.AreEqual(ZoneTriggerKind.WaterExit, hit.Trigger.Kind);
        Assert.AreEqual(551, hit.DestPlayfieldId);
    }

    [TestMethod]
    [TestCategory("ShadowlandsWaterRoutes")]
    public void SwimStateAboveTheNativeWaterDoesNotSuspendGravity()
    {
        using var sim = RouteSimulation(4872);
        using var world = new World(Before.Value, Items.Value, 4872);
        var player = world.Player;
        player.Playfield!.WorldAccess.Instance = sim;
        var motor = player.Motor;
        motor.Warp(new(1610, 100, 1500));
        foreach (var action in new[] { MovementAction.SwitchToSwim, MovementAction.ForwardStart })
            Assert.IsTrue(motor.Consume(new CharDCMoveMessage
            {
                Identity = player.Identity, MoveType = (byte)action,
                Heading = new() { W = 1 }, Coordinates = new(1610, 100, 1500)
            }));
        for (int i = 0; i < 10; i++)
            motor.Tick(.05);
        Assert.IsTrue(player.Position.y < 100 && player.Position.y > 80);
    }

    [TestMethod]
    [TestCategory("ShadowlandsWaterRoutes")]
    [DataRow(4320, 610)]
    [DataRow(4321, 605)]
    public void SlopingPenumbraWaterTestsEachTriangleAtItsOwnElevation(int playfield, int destination)
    {
        using var sim = RouteSimulation(playfield);
        var file = Path.Combine(Before.Value.RootPath, GameDataPaths.PlayfieldWaterRelativePath(playfield));
        var water = PlayfieldWaterDat.Parse(File.ReadAllBytes(file), out int id);
        Assert.AreEqual(playfield, id);
        Assert.IsTrue(WaterExitCatalog.For(Before.Value.RootPath).TryGet(id, out var policy));
        var catalog = typeof(PlayfieldWorldSimulation).GetField("_triggers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(sim)!;
        var exits = ((List<ZoneTriggerVolume>)catalog.GetType().GetField("_all", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(catalog)!).Where(t => t.Kind == ZoneTriggerKind.WaterExit).ToArray();
        var meshes = water.Where(m => (m.Flags & policy.WaterFlags) != 0).ToArray();
        Assert.AreEqual(meshes.Length, exits.Length);
        int checkedMeshes = 0;
        for (int index = 0; index < meshes.Length; index++)
        {
            var v = meshes[index].Vertices;
            var t = meshes[index].Triangles;
            float top = t.Max(i => v[i * 3 + 1]);
            bool sloped = false;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                float Center(int axis) => (v[t[i] * 3 + axis] + v[t[i + 1] * 3 + axis] + v[t[i + 2] * 3 + axis]) / 3;
                float x = Center(0), y = Center(1), z = Center(2);
                if (top - y < 1)
                    continue;

                // A higher, overlapping exit can legitimately fire over a lower sheet in Penumbra Forest.
                // Check the selected mesh in isolation and then the real landing below its surface.
                Assert.IsFalse(exits[index].Water!.Contains(x, y + .25f, z));
                Assert.IsTrue(exits[index].Water!.Contains(x, y - .25f, z));
                Assert.IsTrue(((TriggerVolumeCatalog)catalog).CrossesWaterExit(new(x, y + .25f, z), y - .25f));
                Assert.IsTrue(sim.TryResolveZoneCrossing(x, z, new(x, y - .25, z), [], default, out var hit));
                Assert.AreEqual(ZoneTriggerKind.WaterExit, hit.Trigger.Kind);
                Assert.AreEqual(destination, hit.DestPlayfieldId);
                sloped = true;
            }
            if (sloped)
                checkedMeshes++;
        }
        if (playfield == 4320)
        {
            // Y=20 is above mesh 5 (16.75), but below mesh 3 (32.70).
            Assert.IsTrue(sim.TryResolveZoneCrossing(139, 1247, new(139, 20, 1247), [], default, out var overlap));
            Assert.AreEqual(32.7f, overlap.Trigger.MaxY, .01f);
            Assert.AreEqual(destination, overlap.DestPlayfieldId);
        }
        Assert.AreEqual(playfield == 4320 ? 3 : 2, checkedMeshes);
    }

    [TestMethod]
    [TestCategory("ShadowlandsWaterRoutes")]
    [DataRow(2010, false)]
    [DataRow(2045, true)]
    [DataRow(2080, false)]
    public void NorthernAdonisMotionStaysInTheLakeAboveTheExit(int x, bool swimming)
    {
        using var sim = RouteSimulation(4872);
        using var world = new World(Before.Value, Items.Value, 4872);
        var player = world.Player;
        player.Playfield!.WorldAccess.Instance = sim;
        player.Stats.Set(CharacterStat.GmLevel, 0);
        var motor = player.Motor;
        var start = new AoVector3(x, 79, 2100);
        Assert.IsTrue(sim.IsInSwimmingWater(new(x, 79, 2100)));
        Assert.IsTrue(sim.TryRaycastDown(start, 4096, out var floor) && floor.y < 1);
        motor.Warp(start);
        void Move(MovementAction action) => Assert.IsTrue(motor.Consume(new CharDCMoveMessage
        {
            Identity = player.Identity, MoveType = (byte)action, Heading = new() { W = 1 },
            Coordinates = new(start.xf, start.yf, start.zf)
        }));
        if (swimming)
            Move(MovementAction.SwitchToSwim);
        Move(MovementAction.ForwardStart);
        Assert.AreEqual(swimming ? MovementState.Swim : MovementState.Run, motor.State);

        // Holding forward sends no new depth. An uncorrected run used to hit the exit on tick 56.
        var overlap = new HashSet<int>();
        for (int tick = 0; tick < 100; tick++)
        {
            var previous = player.Position;
            motor.Tick(.05);
            Assert.IsFalse(sim.TryResolveZoneCrossing(previous.xf, previous.zf, player.Position, overlap,
                default, out var hit), $"Unexpected {hit.Trigger?.Kind} at tick {tick + 1}.");
        }
        Assert.IsTrue(player.Position.z > start.z + 1);
        Assert.AreEqual(start.y, player.Position.y, .1);

        // An explicit depth update still reaches the original exit even after prolonged travel.
        var current = player.Position;
        Assert.IsTrue(motor.Consume(new CharDCMoveMessage
        {
            Identity = player.Identity, MoveType = (byte)MovementAction.Update, Heading = new() { W = 1 },
            Coordinates = new(current.xf, .5f, current.zf)
        }));
        Assert.IsTrue(sim.TryResolveZoneCrossing(current.xf, current.zf, player.Position, overlap, default, out var exit));
        Assert.AreEqual(ZoneTriggerKind.WaterExit, exit.Trigger.Kind);
        Assert.AreEqual(551, exit.DestPlayfieldId);
    }

    [TestMethod]
    [TestCategory("ShadowlandsWaterRoutes")]
    public void AdonisFallExitKeepsItsDestinationAndRequiresReentryAfterArrival()
    {
        using var sim = RouteSimulation(4872);
        var triggers = (TriggerVolumeCatalog)typeof(PlayfieldWorldSimulation)
            .GetField("_triggers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(sim)!;
        var below = new AoVector3(2010, .5, 2100);
        Assert.IsFalse(triggers.CrossesWaterExit(new(2010, 79, 2100), 2f), "Solid ground above the exit");
        Assert.IsTrue(triggers.CrossesWaterExit(new(2010, 79, 2100), 0f));
        Assert.IsFalse(triggers.CrossesWaterExit(new(2010, .5f, 2100), 0f), "Already in the exit");
        // Login and transfer both adopt the initial overlaps. A real descent after leaving must still fire.
        var overlap = new HashSet<int>();
        triggers.CollectOverlapping(below.xf, below.yf, below.zf, overlap);
        Assert.IsFalse(sim.TryResolveZoneCrossing(2010, 2100, below, overlap, default, out _));
        triggers.ClearOverlapOutside(2010, 79, 2100, overlap);
        Assert.IsTrue(sim.TryResolveZoneCrossing(2010, 2100, below, overlap, default, out var hit));
        Assert.AreEqual(ZoneTriggerKind.WaterExit, hit.Trigger.Kind);
        Assert.AreEqual(551, hit.DestPlayfieldId);
        Assert.AreEqual(835.3, hit.Landing.x, .001);
        Assert.AreEqual(29.6, hit.Landing.y, .001);
        Assert.AreEqual(3365.7, hit.Landing.z, .001);
        Assert.IsFalse(sim.TryResolveZoneCrossing(2010, 2100, below, overlap, default, out _));
    }

    [TestMethod]
    [TestCategory("ShadowlandsWaterRoutes")]
    public void AdonisRunAboveTheLakeStillFallsIntoWater()
    {
        using var sim = RouteSimulation(4872);
        using var world = new World(Before.Value, Items.Value, 4872);
        var player = world.Player;
        player.Playfield!.WorldAccess.Instance = sim;
        var motor = player.Motor;
        motor.Warp(new(2010, 100, 2100));
        Assert.IsFalse(sim.IsInSwimmingWater(new(2010, 100, 2100)));
        Assert.IsTrue(motor.Consume(new CharDCMoveMessage
        {
            Identity = player.Identity, MoveType = (byte)MovementAction.ForwardStart,
            Heading = new() { W = 1 }, Coordinates = new(2010, 100, 2100)
        }));
        for (int tick = 0; tick < 10; tick++)
            motor.Tick(.05);
        Assert.IsTrue(player.Position.y < 100 && player.Position.y > 80);
        for (int tick = 0; tick < 90; tick++)
            motor.Tick(.05);
        Assert.IsTrue(sim.IsInSwimmingWater(new(player.Position.xf, player.Position.yf, player.Position.zf)));
        Assert.IsTrue(player.Position.y > 1);
    }
}
