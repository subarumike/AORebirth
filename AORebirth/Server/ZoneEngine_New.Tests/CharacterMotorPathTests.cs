namespace ZoneEngine_New.Tests
{
    using System;
    using System.Reflection;
    using System.Runtime.CompilerServices;

    using AORebirth.World.Collision;

    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.VisualStudio.TestTools.UnitTesting;

    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Movement;
    using ZoneEngine_New.Core.Playfield;
    using ZoneEngine_New.Core.WorldSimulation;

    using NumVector3 = System.Numerics.Vector3;
    using Vector3 = AORebirth.Core.Vector.Vector3;

    [TestClass]
    public sealed class CharacterMotorPathTests
    {
        [TestMethod]
        public void NavigateTo_WithoutPathfinder_SetsSingleWaypoint()
        {
            NpcCharacter npc = new(
                new Identity { Type = IdentityType.CanbeAffected, Instance = 2101 },
                new StubItemBuilder());
            npc.Position = new Vector3(1, 2, 3);

            npc.Motor.NavigateTo(new Vector3(10, 0, 20));

            Assert.IsTrue(npc.Motor.HasPath);
            var remaining = npc.Motor.CopyRemainingWaypoints();
            Assert.AreEqual(1, remaining.Length);
            Assert.AreEqual(10f, remaining[0].X);
            Assert.AreEqual(0f, remaining[0].Y);
            Assert.AreEqual(20f, remaining[0].Z);
        }

        [TestMethod]
        public void Tick_OnPath_CoversRunSpeedAfterAcceleration()
        {
            NpcCharacter npc = new(
                new Identity { Type = IdentityType.CanbeAffected, Instance = 2102 },
                new StubItemBuilder());
            npc.Motor.RefreshFromStats();
            npc.Position = new Vector3(0, 0, 0);
            npc.Motor.NavigateTo(new Vector3(50, 0, 0));
            for (int i = 0; i < 20; i++)
                npc.Motor.Tick(0.05);

            // The first five steps add 0.5 m/s each. At 50 ms per step the remaining
            // gap to 5 m/s then shrinks by a fifth per step (SteeringArrive gain 4).
            double firstSecond = 0.05 * (7.5 + 15 * 5 - 10 * (1 - Math.Pow(0.8, 15)));
            Assert.AreEqual(firstSecond, npc.Position.x, 0.01);
            for (int i = 0; i < 20; i++)
                npc.Motor.Tick(0.05);
            double before = npc.Position.x;
            Assert.AreEqual(5f, npc.Motor.Vehicle.Speed, 0.01f);

            for (int i = 0; i < 20; i++)
                npc.Motor.Tick(0.05);

            Assert.IsTrue(npc.Motor.HasPath);
            Assert.AreEqual(5f, npc.Motor.Vehicle.MaxVel, 1e-4f, "State 3 with RunSpeed 0 is the 5 m/s base.");
            Assert.AreEqual(5.0, npc.Position.x - before, 0.01, "One second of steady running covers five metres.");
            Assert.AreEqual(0f, (float)npc.Position.z, 0.01f);
        }

        [TestMethod]
        public void Tick_OnPath_SnapsFacingToSegmentDirection()
        {
            NpcCharacter npc = new(
                new Identity { Type = IdentityType.CanbeAffected, Instance = 2104 },
                new StubItemBuilder());
            npc.Motor.RefreshFromStats();
            // N3Lite aligns the body heading during surface alignment. Supply a level collision floor.
            const int id = 910001;
            var floor = new CollisionTriangleMesh(
                [new NumVector3(0, 0, 0), new NumVector3(32, 0, 0), new NumVector3(0, 0, 32)],
                [new CollisionTriangle(0, 2, 1)]);
            var geometry = new PlayfieldGeometryData { Collision = new PlayfieldCollisionSet(id, [floor], null) };
            var data = new StubGameData(HashItemCatalog.Parse(null)) { ConfiguredExitProxyDoorInstances = [] };
            using var world = PlayfieldWorldSimulation.Create(id, geometry, null, new DestinationsCatalog(), data, new StubLogger());
            using var services = new ServiceCollection()
                .AddSingleton(new WorldSimulationAccess { Instance = world })
                .BuildServiceProvider();
            var playfield = (Playfield)RuntimeHelpers.GetUninitializedObject(typeof(Playfield));
            TestWorld.InitializePlayfieldState(playfield);
            typeof(Playfield).GetField("_serviceProvider", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(playfield, services);
            npc.Playfield = playfield;
            npc.Position = new Vector3(2, 0, 2);
            npc.Motor.NavigateTo(new Vector3(12, 0, 2));

            npc.Motor.Tick(0.05);

            float half = MathF.PI * 0.25f;
            Assert.AreEqual(0f, npc.Rotation.xf, 0.01f);
            Assert.AreEqual(MathF.Sin(half), npc.Rotation.yf, 0.01f);
            Assert.AreEqual(0f, npc.Rotation.zf, 0.01f);
            Assert.AreEqual(MathF.Cos(half), npc.Rotation.wf, 0.01f);
        }

        [TestMethod]
        public void Tick_OnPath_ReachesEndAndClears()
        {
            NpcCharacter npc = new(
                new Identity { Type = IdentityType.CanbeAffected, Instance = 2103 },
                new StubItemBuilder());
            npc.Motor.RefreshFromStats();
            npc.Position = new Vector3(0, 0, 0);
            npc.Motor.NavigateTo(new Vector3(10, 0, 0));

            bool completed = false;
            npc.Motor.PathCompleted += () => completed = true;
            for (int i = 0; i < 120 && npc.Motor.HasPath; i++)
                npc.Motor.Tick(0.05);

            Assert.IsTrue(completed);
            Assert.IsFalse(npc.Motor.HasPath);
            // FollowSteerTarget retires the waypoint on the first step inside FollowDistance.
            var body = (N3Lite.NpcVehicleSim)npc.Motor.Vehicle;
            double remaining = 10 - npc.Position.x;
            Assert.AreEqual(1f, body.FollowDistance, 1e-5f);
            Assert.IsTrue(remaining < body.FollowDistance);
            Assert.IsTrue(remaining >= body.FollowDistance - body.MaxVel * 0.05);
            Assert.AreEqual(0f, body.Speed, 1e-5f);
            Assert.AreEqual(0, npc.Motor.CopyRemainingWaypoints().Length);
        }

        [TestMethod]
        public void Tick_NewPath_AcceleratesAtTheVehicleForceLimit()
        {
            NpcCharacter npc = new(
                new Identity { Type = IdentityType.CanbeAffected, Instance = 2105 },
                new StubItemBuilder());
            npc.Motor.RefreshFromStats();
            npc.Position = new Vector3(0, 0, 0);
            npc.Motor.Tick(0.05);
            npc.Motor.NavigateTo(new Vector3(50, 0, 0));

            npc.Motor.Tick(0.05);

            // The first straight step is force-limited. The integrator advances with the new velocity.
            var body = npc.Motor.Vehicle;
            float initialSpeed = body.MaxForce / body.Mass * 0.05f;
            Assert.AreEqual(0.5f, initialSpeed, 1e-5f);
            Assert.AreEqual(initialSpeed, body.Speed, 1e-5f);
            Assert.AreEqual(initialSpeed * 0.05, npc.Position.x, 1e-5);
        }

        [TestMethod]
        public void ReplacePath_PreservesVelocityAndDoesNotCompleteTheOldPath()
        {
            NpcCharacter npc = new(
                new Identity { Type = IdentityType.CanbeAffected, Instance = 2106 },
                new StubItemBuilder());
            npc.Motor.RefreshFromStats();
            npc.Position = new Vector3(0, 0, 0);
            npc.Motor.NavigateTo(new Vector3(50, 0, 0));
            for (int i = 0; i < 40; i++)
                npc.Motor.Tick(0.05);
            float speed = npc.Motor.Vehicle.Speed;
            Assert.AreEqual(npc.Motor.Vehicle.MaxVel, speed, 0.05f);

            bool completed = false;
            npc.Motor.PathCompleted += () => completed = true;
            npc.Motor.ReplacePath(new[] { new Vector3(npc.Position.x, 0, 0), new Vector3(50, 0, 0) });
            Assert.IsFalse(completed);
            Assert.AreEqual(speed, npc.Motor.Vehicle.Speed, 1e-5f);
            double before = npc.Position.x;
            for (int i = 0; i < 4; i++)
                npc.Motor.Tick(0.05);

            Assert.AreEqual(speed, npc.Motor.Vehicle.Speed, 0.05f);
            Assert.AreEqual(speed * 0.2, npc.Position.x - before, 0.05);
        }
    }
}
