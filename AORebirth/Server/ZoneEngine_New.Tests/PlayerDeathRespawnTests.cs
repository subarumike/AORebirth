namespace ZoneEngine_New.Tests
{
    using System;
    using System.IO;
    using System.Reflection;
    using System.Runtime.CompilerServices;

    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.VisualStudio.TestTools.UnitTesting;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using Utility.GameData.Missions;

    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Playfield;
    using ZoneEngine_New.Core.Playfield.Locality;
    using Vector3 = AORebirth.Core.Vector.Vector3;

    [TestClass]
    public sealed class PlayerDeathRespawnTests
    {
        [TestMethod]
        public void DeathDoesNotRespawnBeforeThreeSecondGrace()
        {
            Player player = CreateWoundedPlayer();

            player.OnDeath();
            player.RequestRespawn();
            player.Tick(2.9);

            Assert.IsTrue(player.IsDead);
        }

        [TestMethod]
        public void DeathRespawnsAfterThreeSecondTick()
        {
            Player player = CreateWoundedPlayer();

            player.OnDeath();
            player.Tick(3.0);

            Assert.IsFalse(player.IsDead);
            Assert.AreEqual(100, player.Stats.GetOrZero(CharacterStat.Health));
        }

        [TestMethod]
        [DataRow(100, 0, 0, true, 100)]
        [DataRow(101, 0, 0, true, 100)]
        [DataRow(300, 0, 0, true, 200)]
        [DataRow(300, 0, 100, true, 200)]
        [DataRow(100, 0, 100, true, 100)]
        [DataRow(300, 0, 200, true, 200)]
        [DataRow(300, 0, 400, true, 400)]
        [DataRow(950, 101, 0, true, 100)]
        [DataRow(950, 300, 0, true, 200)]
        [DataRow(300, 0, 0, false, 100)]
        public void DeadLogoutRespectsInsuranceAndStarterArea(int resource, int entrance, int insurance,
            bool configureExit, int expectedPlayfield)
        {
            var root = Directory.CreateTempSubdirectory("aor-respawn-");
            try
            {
                File.WriteAllText(Path.Combine(root.FullName, "NewCharacter.json"),
                    """{"StartLocation":{"Playfield":100,"X":1,"Y":2,"Z":3}}""");
                string exit = configureExit
                    ? ""","OutsideStartArea":{"InteriorPlayfields":[101],"PlayfieldId":200,"Position":[4,5,6]}"""
                    : "";
                File.WriteAllText(Path.Combine(root.FullName, "Respawn.json"),
                    """{"SchemaVersion":1,"PlayfieldId":900,"Position":[7,8,9]""" + exit + "}");
                using var services = new ServiceCollection()
                    .AddSingleton(new PlayfieldLocality(resource, null))
                    .AddSingleton<IGameData>(new StubGameData(null!, rootPath: root.FullName))
                    .BuildServiceProvider();
                var player = CreateWoundedPlayer();
                if (insurance != 0)
                    player.StoreSavePoint(insurance, new Vector3(11, 12, 13));
                player.OnDeath();
                player.Playfield = RespawnWorld(resource, entrance, services);

                var destination = player.SettleDeathForLogout();

                Assert.IsTrue(destination.HasValue);
                var (id, landing) = destination.Value;
                Assert.AreEqual(expectedPlayfield, id);
                double expectedX = insurance == expectedPlayfield ? 11 : expectedPlayfield == 200 ? 4 : 1;
                Assert.AreEqual(expectedX, landing.x);
                Assert.AreEqual(expectedX + 1, landing.y);
                Assert.AreEqual(expectedX + 2, landing.z);
                Assert.IsNull(player.SettleDeathForLogout());
                Assert.AreEqual(insurance == 0 ? 100 : insurance, player.ResolveSavePointDestination(player.Playfield).Playfield);
            }
            finally
            {
                root.Delete(recursive: true);
            }
        }

        static Playfield RespawnWorld(int resource, int entrance, IServiceProvider services)
        {
            var world = (Playfield)RuntimeHelpers.GetUninitializedObject(
                entrance == 0 ? typeof(Playfield) : typeof(QuestDungeonPlayfield));
            const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(Playfield).GetField("_serviceProvider", fields)!.SetValue(world, services);
            typeof(Playfield).GetField("<ResourceId>k__BackingField", fields)!.SetValue(world, resource);
            if (world is QuestDungeonPlayfield dungeon)
            {
                var door = (MissionEntrancePlacement)RuntimeHelpers.GetUninitializedObject(typeof(MissionEntrancePlacement));
                typeof(MissionEntrancePlacement).GetField("<PlayfieldId>k__BackingField", fields)!.SetValue(door, entrance);
                typeof(QuestDungeonPlayfield).GetField("<Entrance>k__BackingField", fields)!.SetValue(dungeon, door);
            }
            return world;
        }

        static Player CreateWoundedPlayer()
        {
            Player player = TestWorld.CreatePlayer(1);
            player.Stats.Set(CharacterStat.MaxHealth, 100, StatDetail.Base, dirty: false);
            player.Stats.Set(CharacterStat.Health, 1, StatDetail.Base, dirty: false);
            return player;
        }
    }
}
