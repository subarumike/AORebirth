namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AORebirth.World.Pathfinding;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.NpcScripts;
using ZoneEngine_New.Core.WorldSimulation;
using Vector = AORebirth.Core.Vector.Vector3;
using NavPoint = System.Numerics.Vector3;

[TestClass]
public sealed class AreteGeometryAcceptanceTests
{
    const int Playfield = 6553;
    const float EyeHeight = 1.2f;
    const float MaxFloorDifference = 2f;
    static readonly string[] StoryStops = ["RELS", "MLCE", "CABX", "MUSN", "FOJN", "FLNV", "ALGI", "SRDO",
        "PRHO", "ICIM", "UNAF", "SAGO", "SAGE", "VRTR", "SPMF", "RAOH", "LDSH", "LRTH", "REPT", "VUHO"];

    sealed record Probe(string Key, string Kind, double X, double Y, double Z,
        bool Ground, bool Approach, bool FromArrival, double? FloorDelta);

    [TestMethod]
    public void MeasureAllAreteAnchorsAndNativeObjectsAgainstRuntimeCollisionAndNavigation()
    {
        using var area = new AretePhaseOneTests.World(native: true);
        var data = area.Service<IGameData>();
        var logger = area.Service<IZoneLogger>();
        Assert.IsTrue(NavMeshPathfinder.TryLoad(data.RootPath, Playfield, out var navigation, out var failure), failure);
        DestinationsCatalog.Instance.ConfigureRoot(data.RootPath);
        using var geometry = PlayfieldWorldSimulation.Create(Playfield, data.GetPlayfieldGeometry(Playfield),
            data.GetPlayfieldMetaData(Playfield), DestinationsCatalog.Instance, data, logger, area.Service<IItemTemplateCatalog>());
        var arrival = new NavPoint(3609.1f, 52.3f, 786.8f);
        Assert.IsTrue(navigation!.TrySnap(arrival, out var start), "The production Arete landing needs navmesh coverage.");

        var rows = new List<Probe>();
        foreach (var point in area.Points)
            rows.Add(Measure(point.Key ?? throw new AssertFailedException("Placement has no key."), "placement", point.Sites[0].Centre));
        foreach (var placement in area.Registry.Dynels().OfType<StaticDynel>().Where(item => item.SpawnSource == SpawnSource.StaticDynel))
            rows.Add(Measure($"{(int)placement.Identity.Type}:{unchecked((uint)placement.Identity.Instance):X8}", "native", placement.Position));

        Assert.AreEqual(377, rows.Count(row => row.Kind == "placement"));
        Assert.AreEqual(rows.Count, rows.Select(row => (row.Kind, row.Key)).Distinct().Count());
        Assert.IsTrue(rows.All(row => double.IsFinite(row.X) && double.IsFinite(row.Y) && double.IsFinite(row.Z)));
        Assert.IsTrue(rows.Any(row => row.Key.StartsWith("RELS@", StringComparison.Ordinal) && row.FromArrival), "Rex has no reachable interaction perimeter.");
        Assert.IsTrue(rows.Any(row => row.Kind == "native" && row.Approach), "Native targets were not exercised.");
        var gnarl = area.Points.Single(point => point.HashText == "YBSH");
        var patrol = new NpcScriptCatalog(data, logger).Resolve(gnarl.HashText, Playfield, gnarl.Key, null)?.Patrol;
        Assert.IsNotNull(patrol);
        Assert.AreEqual(25, patrol.Waypoints.Length);
        Assert.IsTrue(patrol.Run);
        var patrolRoute = new List<NavPoint>();
        for (int i = 0; i < patrol.Waypoints.Length; i++)
        {
            Vector source = patrol.Waypoints[i];
            Vector destination = patrol.Waypoints[(i + 1) % patrol.Waypoints.Length];
            Assert.IsTrue(navigation.TrySnap(new NavPoint(source.xf, source.yf, source.zf), out var patrolStart), $"Gnarl waypoint {i}");
            Assert.IsTrue(navigation.TrySnap(new NavPoint(destination.xf, destination.yf, destination.zf), out var patrolEnd), $"Gnarl destination {i}");
            patrolRoute.Clear();
            Assert.IsTrue(navigation.TryFindPath(patrolStart, patrolEnd, patrolRoute) && patrolRoute.Count > 0
                && NavPoint.Distance(patrolRoute[^1], patrolEnd) < 1f, $"Gnarl patrol leg {i}");
        }

        var summary = new
        {
            Playfield, PlacementCount = rows.Count(row => row.Kind == "placement"),
            NativeCount = rows.Count(row => row.Kind == "native"),
            Grounded = rows.Count(row => row.Ground), Approachable = rows.Count(row => row.Approach),
            ReachableFromArrival = rows.Count(row => row.FromArrival),
            GnarlPatrolLegs = patrol.Waypoints.Length,
            StoryCandidates = StoryStops.Select(stop => new
            {
                Hash = stop,
                Anchors = rows.Count(row => row.Key.StartsWith(stop + "@", StringComparison.Ordinal)),
                Reachable = rows.Count(row => row.FromArrival && row.Key.StartsWith(stop + "@", StringComparison.Ordinal))
            }).ToArray(),
            Rows = rows
        };
        string? report = Environment.GetEnvironmentVariable("AO_REBIRTH_ARETE_GEOMETRY_REPORT");
        if (!string.IsNullOrWhiteSpace(report))
            File.WriteAllText(report, JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));

        Probe Measure(string key, string kind, Vector target)
        {
            bool ground = geometry.TrySnapToFloor(target, out var floor);
            double? floorDelta = ground ? Math.Abs(floor.y - target.y) : null;
            bool approach = false;
            var route = new List<NavPoint>();
            foreach (float radius in new[] { 1.5f, 3f, 4.5f })
            for (int direction = 0; direction < 16; direction++)
            {
                double angle = Math.PI * direction / 8;
                var probe = new Vector(target.x + radius * Math.Cos(angle), target.y + 0.5f,
                    target.z + radius * Math.Sin(angle));
                if (!geometry.TryRaycastDown(probe, MaxFloorDifference + 0.5f, out var surface)
                    && !geometry.TrySnapToFloor(probe, out surface))
                    continue;
                var sample = new NavPoint(surface.xf, surface.yf, surface.zf);
                if (!navigation.TrySnap(sample, 0.75f, out var walkable)
                    || Math.Abs(walkable.Y - target.yf) > MaxFloorDifference)
                    continue;
                var feet = new Vector(walkable.X, walkable.Y, walkable.Z);
                if (!geometry.TrySnapToFloor(feet, out var resolved) || (feet - resolved).Magnitude > MaxFloorDifference
                    || (resolved - target).Magnitude > LootableDynel.OpenRange
                    || !geometry.HasLineOfSight(resolved.xf, resolved.yf + EyeHeight, resolved.zf,
                        target.xf, target.yf + EyeHeight, target.zf))
                    continue;
                approach = true;
                route.Clear();
                if (navigation.TryFindPath(start, walkable, route)
                    && route.Count > 0 && NavPoint.Distance(route[^1], walkable) < 1f)
                    return new(key, kind, target.x, target.y, target.z, ground, true, true, floorDelta);
            }
            return new(key, kind, target.x, target.y, target.z, ground, approach, false, floorDelta);
        }
    }
}
