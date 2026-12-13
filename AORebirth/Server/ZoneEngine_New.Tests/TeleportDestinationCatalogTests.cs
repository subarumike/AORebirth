namespace ZoneEngine_New.Tests
{
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using AODB.Common.RDBObjects;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.WorldSimulation;

    [TestClass]
    public sealed class TeleportDestinationCatalogTests
    {
        [TestMethod]
        public void DirectUseRedirectRequiresTheExactPlacementAndOriginalTeleport()
        {
            const string json = """
                { "Routes": [
                    { "Playfield": 100, "Type": "Terminal", "Instance": "C0000001",
                      "DestinationPlayfield": 200, "X": 3.25, "Y": 4.5, "Z": 5,
                      "OnUseTeleport": { "TemplateId": 123, "Playfield": 0, "X": 1, "Y": 2, "Z": 3, "RequireMissionBit": 8 } }
                ] }
                """;
            var catalog = new TeleportDestinationCatalog(TeleportDestinationCatalog.Parse(json));
            const uint instance = 0xC0000001;
            const int terminal = (int)SmokeLounge.AOtomation.Messaging.GameData.IdentityType.Terminal;
            var route = catalog.GetDirectUse(100, terminal, instance);
            Assert.IsNotNull(route);
            Assert.AreEqual(200, route.Playfield);
            Assert.AreEqual(3.25f, route.X);
            Assert.AreEqual(8, route.Original.RequireMissionBit);
            Assert.IsTrue(route.Original.Matches(123, 0, 1, 2, 3));
            Assert.IsFalse(route.Original.Matches(124, 0, 1, 2, 3));
            Assert.IsFalse(route.Original.Matches(123, 1, 1, 2, 3));
            Assert.IsFalse(route.Original.Matches(123, 0, 1, 2, 4));
            Assert.IsNull(catalog.GetDirectUse(101, terminal, instance));
            Assert.IsNull(catalog.GetDirectUse(100, terminal, instance + 1));
            Assert.IsNull(catalog.GetDirectUse(100, terminal + 1, instance));
            Assert.IsFalse(catalog.TryGetLanding(100, terminal, instance, out _, out _, out _));
            Assert.IsFalse(catalog.TryGet(100, terminal, instance, out _, out _, out _));
            Assert.ThrowsExactly<InvalidDataException>(() =>
                new TeleportDestinationCatalog(TeleportDestinationCatalog.Parse(json.Replace("\"RequireMissionBit\": 8", "\"RequireMissionBit\": -1"))));
            Assert.ThrowsExactly<InvalidDataException>(() =>
                new TeleportDestinationCatalog(TeleportDestinationCatalog.Parse(json.Replace("3.25", "1e80"))));
            foreach (string field in new[] { "TemplateId", "Playfield", "X", "Y", "Z", "RequireMissionBit" })
            {
                var incomplete = System.Text.Json.Nodes.JsonNode.Parse(json)!;
                Assert.IsTrue(incomplete["Routes"]![0]!["OnUseTeleport"]!.AsObject().Remove(field));
                Assert.ThrowsExactly<KeyNotFoundException>(() => TeleportDestinationCatalog.Parse(incomplete.ToJsonString()));
            }
        }

        [TestMethod]
        [DataRow(800, 3081)]
        [DataRow(3081, 954)]
        public void Observed_backyard_route_faces_into_destination(int sourcePf, int destinationPf)
        {
            var data = new GameDataStore(new StubLogger());
            DestinationsCatalog.Instance.ConfigureRoot(data.RootPath);
            var source = data.GetPlayfieldGeometry(sourcePf).Dynels!.Dynels.First(d =>
                PortalDoorLandingResolver.TryReadPortal(d, out var route) && route.PlayfieldId == destinationPf);
            Assert.IsTrue(PortalDoorLandingResolver.TryReadPortal(source, out var portal));
            using var world = PlayfieldWorldSimulation.Create(sourcePf, data.GetPlayfieldGeometry(sourcePf),
                data.GetPlayfieldMetaData(sourcePf), DestinationsCatalog.Instance, data, new StubLogger());
            Assert.IsTrue(world.TryResolveZoneCrossing(source.Position.X, source.Position.Z,
                new AORebirth.Core.Vector.Vector3(source.Position.X, source.Position.Y, source.Position.Z),
                new HashSet<int>(), default, out var crossing));
            Assert.AreEqual(destinationPf, crossing.DestPlayfieldId);
            Assert.IsNotNull(crossing.Heading);
            if (portal.Kind == PortalLandingKind.DoorDynel)
            {
                var door = data.GetPlayfieldGeometry(destinationPf).Dynels!.Dynels.Single(d =>
                    d.IdentityType == 51016 && d.IdentityInstance == portal.DoorInstance);
                AssertFacesAwayFromDoor(crossing, door);
            }
            else
            {
                Assert.IsTrue(DestinationsCatalog.Instance.TryGetDestination(destinationPf, portal.DestinationIndex, out var line));
                Assert.IsNotNull(line);
                var forward = (AORebirth.Core.Vector.Vector3)crossing.Heading.RotateVector3(AORebirth.Core.Vector.Vector3.AxisZ);
                double awayX = crossing.Landing.x - ((line.StartX + line.EndX) * 0.5);
                double awayZ = crossing.Landing.z - ((line.StartZ + line.EndZ) * 0.5);
                Assert.IsTrue(awayX * forward.x + awayZ * forward.z > 3.99,
                    "LineTeleport arrival must face along its four-unit clearance into the destination.");
            }
        }

        // Existing teleports DAO rows, verified against the staging database.
        [TestMethod]
        [DataRow(1186, 0xC0170320u, 0xC00404A2u, 175.00107f, 113.01496f)]
        [DataRow(2064, 0xC0030320u, 0xC0010810u, 191.00363f, 158.98544f)]
        public void Dao_destination_controls_both_arrival_and_reverse_exit(
            int destinationPf, uint sourceDoor, uint destinationDoor, float expectedX, float expectedZ)
        {
            var row = Route(destinationPf, sourceDoor, destinationDoor);
            var data = new GameDataStore(new StubLogger(), new TeleportDestinationCatalog(new[] { row }));
            var door = data.GetPlayfieldGeometry(800).Dynels!.Dynels.Single(d =>
                d.IdentityType == 51016 && unchecked((uint)d.IdentityInstance) == sourceDoor);
            Assert.IsTrue(PortalDoorLandingResolver.TryReadPortal(door, out var portal));
            Assert.AreEqual(unchecked((int)destinationDoor), portal.DoorInstance);
            Assert.IsTrue(portal.RecordsReturn);
            Assert.IsTrue(PortalDoorLandingResolver.TryResolveDoorLanding(
                data.GetPlayfieldGeometry(destinationPf), portal.DoorInstance, portal.DoorClearance, out var landing));
            Assert.AreEqual(expectedX, (float)landing.x, 0.001f);
            Assert.AreEqual(expectedZ, (float)landing.z, 0.001f);
            var exits = new Dictionary<int, HashSet<int>>();
            ExitProxyDoorCatalog.CollectFromDynels(new PlayfieldDynels { Dynels = new List<PlayfieldDynel> { door } }, exits);
            CollectionAssert.AreEquivalent(new[] { unchecked((int)destinationDoor) }, exits[destinationPf].ToArray());
            CollectionAssert.Contains(data.GetExitProxyDoorInstances(destinationPf).ToArray(), unchecked((int)destinationDoor));
            DestinationsCatalog.Instance.ConfigureRoot(data.RootPath);
            using var world = PlayfieldWorldSimulation.Create(destinationPf, data.GetPlayfieldGeometry(destinationPf),
                data.GetPlayfieldMetaData(destinationPf), DestinationsCatalog.Instance, data, new StubLogger());
            var returnTo = new ProxyReturn { PlayfieldId = 800, DoorInstance = unchecked((int)sourceDoor) };
            var target = data.GetPlayfieldGeometry(destinationPf).Dynels!.Dynels.Single(d =>
                d.IdentityType == 51016 && unchecked((uint)d.IdentityInstance) == destinationDoor);
            using var outside = PlayfieldWorldSimulation.Create(800, data.GetPlayfieldGeometry(800),
                data.GetPlayfieldMetaData(800), DestinationsCatalog.Instance, data, new StubLogger());
            Assert.IsTrue(outside.TryResolveZoneCrossing(door.Position.X, door.Position.Z,
                new AORebirth.Core.Vector.Vector3(door.Position.X, door.Position.Y, door.Position.Z),
                new HashSet<int>(), default, out var entry));
            Assert.AreEqual(destinationPf, entry.DestPlayfieldId);
            AssertFacesAwayFromDoor(entry, target);
            Assert.IsTrue(world.TryResolveZoneCrossing(target.Position.X, target.Position.Z,
                new AORebirth.Core.Vector.Vector3(target.Position.X, target.Position.Y, target.Position.Z),
                new HashSet<int>(), returnTo, out var crossing));
            Assert.AreEqual(800, crossing.DestPlayfieldId);
            AssertFacesAwayFromDoor(crossing, door);
            var wrong = data.GetPlayfieldGeometry(destinationPf).Dynels!.Dynels.Single(d =>
                d.IdentityType == 51016 && unchecked((uint)d.IdentityInstance) == (0xC0000000u | (uint)destinationPf));
            Assert.IsFalse(world.TryResolveZoneCrossing(wrong.Position.X, wrong.Position.Z,
                new AORebirth.Core.Vector.Vector3(wrong.Position.X, wrong.Position.Y, wrong.Position.Z),
                new HashSet<int>(), returnTo, out _), "An unrelated room door must not become this character's return exit.");
        }

        [TestMethod]
        public void Andromeda_subway_proxy_names_the_city_exit_door()
        {
            // teleports.sql 1250. Raw Dynels.dat names subway door 0; the route names door 6.
            var row = new TeleportRoute
            {
                Playfield = 655,
                StatelType = 51016,
                StatelInstance = 0xC01A028Fu,
                DestinationPlayfield = 127,
                DestinationType = 51016,
                DestinationInstance = 0xC006007Fu
            };
            var data = new GameDataStore(new StubLogger(), new TeleportDestinationCatalog(new[] { row }));
            var door = data.GetPlayfieldGeometry(655).Dynels!.Dynels.Single(d =>
                d.IdentityType == 51016 && unchecked((uint)d.IdentityInstance) == row.StatelInstance);
            Assert.IsTrue(PortalDoorLandingResolver.TryReadPortal(door, out var portal));
            Assert.AreEqual(PortalLandingKind.DoorDynel, portal.Kind);
            Assert.AreEqual(127, portal.PlayfieldId);
            Assert.AreEqual(unchecked((int)0xC006007Fu), portal.DoorInstance);
            Assert.IsTrue(portal.RecordsReturn);
            var exit = data.GetPlayfieldGeometry(127).Dynels!.Dynels.Single(d =>
                d.IdentityType == 51016 && d.IdentityInstance == portal.DoorInstance);
            Assert.IsTrue(PortalDoorLandingResolver.TryResolveDoorLanding(
                data.GetPlayfieldGeometry(127), portal.DoorInstance, portal.DoorClearance, out var landing, out _));
            Assert.AreEqual(64.0083f, exit.Position.X, 0.01f);
            Assert.AreEqual(318.9879f, exit.Position.Z, 0.01f);
            Assert.AreEqual(exit.Position.X, (float)landing.x, 5.1f);
            Assert.AreEqual(exit.Position.Z, (float)landing.z, 5.1f);
        }

        [TestMethod]
        public void Conflicting_routes_are_rejected_instead_of_using_row_order()
        {
            Assert.ThrowsExactly<InvalidDataException>(() => new TeleportDestinationCatalog(new[]
            {
                Route(1186, 0xC0170320u, 0xC00404A2u),
                Route(1186, 0xC0170320u, 0xC00004A2u)
            }));
        }

        [TestMethod]
        public void Another_identity_type_cannot_override_a_door_with_the_same_instance()
        {
            var row = Route(1186, 0xC0170320u, 0xC00404A2u);
            row.StatelType = 51035;
            var data = new GameDataStore(new StubLogger(), new TeleportDestinationCatalog(new[] { row }));
            var door = data.GetPlayfieldGeometry(800).Dynels!.Dynels.Single(d =>
                d.IdentityType == 51016 && unchecked((uint)d.IdentityInstance) == row.StatelInstance);
            Assert.IsTrue(PortalDoorLandingResolver.TryReadPortal(door, out var portal));
            Assert.AreEqual(unchecked((int)0xC00004A2u), portal.DoorInstance);
        }

        [TestMethod]
        [DataRow(1186, 51016, 0xC0010810u)]
        [DataRow(0, 0, 0u)]
        public void Invalid_or_disabled_route_cannot_fall_back_to_raw_destination(int pf, int type, uint target)
        {
            var row = Route(pf, 0xC0170320u, target);
            row.DestinationType = type;
            var data = new GameDataStore(new StubLogger(), new TeleportDestinationCatalog(new[]
            {
                row
            }));
            var door = data.GetPlayfieldGeometry(800).Dynels!.Dynels.Single(d =>
                d.IdentityType == 51016 && unchecked((uint)d.IdentityInstance) == row.StatelInstance);
            Assert.IsFalse(PortalDoorLandingResolver.TryReadPortal(door, out _));
        }

        static TeleportRoute Route(int pf, uint source, uint target) => new()
        {
            Playfield = 800, StatelType = 51016, StatelInstance = source,
            DestinationPlayfield = pf, DestinationType = 51016, DestinationInstance = target
        };

        static void AssertFacesAwayFromDoor(ZoneCrossing crossing, PlayfieldDynel door)
        {
            Assert.IsNotNull(crossing.Heading, "Door crossing discarded destination heading.");
            var forward = (AORebirth.Core.Vector.Vector3)crossing.Heading.RotateVector3(AORebirth.Core.Vector.Vector3.AxisZ);
            double awayX = crossing.Landing.x - door.Position.X;
            double awayZ = crossing.Landing.z - door.Position.Z;
            Assert.IsTrue(awayX * forward.x + awayZ * forward.z > 0,
                "Arrival must face away from the door frame along its existing landing clearance.");
            Assert.AreEqual((double)door.Heading.X, crossing.Heading.x);
            Assert.AreEqual((double)door.Heading.Y, crossing.Heading.y);
            Assert.AreEqual((double)door.Heading.Z, crossing.Heading.z);
            Assert.AreEqual((double)door.Heading.W, crossing.Heading.w);
        }
    }
}
