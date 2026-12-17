namespace ZoneEngine_New.Tests
{
    using System.IO;
    using System.Reflection;
    using System.Runtime.CompilerServices;
    using System.Text.Json;

    using AORebirth.Core.GameData;
    using AORebirth.Core.Vector;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using ZoneEngine_New.Core.Playfield;
    using ZoneEngine_New.Core.Playfield.Locality;

    [TestClass]
    public sealed class RequirementDistrictTests
    {
        [TestMethod]
        public void CurrentPositionSelectsSignedMaximumIndependentlyOfFightModeAndGrace()
        {
            var modes = LoadDistricts();
            Assert.AreEqual(FightMode.Normal, modes.At(0));
            Assert.AreEqual(FightMode.Normal, modes.At(1));
            Assert.AreEqual(DistrictFightModes.GraceSeconds, modes.GraceSecondsAt(0));
            Assert.AreEqual(DistrictFightModes.LandControlGraceSeconds, modes.GraceSecondsAt(1));

            var actor = TestWorld.CreatePlayer(1);
            Assert.IsNull(DistrictFightModes.HasPositiveLandControlMax(null));
            Assert.IsNull(DistrictFightModes.HasPositiveLandControlMax(actor));

            var field = (Playfield)RuntimeHelpers.GetUninitializedObject(typeof(Playfield));
            actor.Playfield = field;
            Set("<FightModes>k__BackingField", modes);
            Assert.IsNull(DistrictFightModes.HasPositiveLandControlMax(actor));

            // Four 40 m cells with identical gas. Change position before locality updates the cached cell.
            var locality = new PlayfieldLocality(1, new PlayfieldMetaData
            {
                TilemapFormat = PlayfieldMetaData.ChunkedGroundFormat, Width = 40, Height = 10
            });
            using var services = new ServiceCollection().AddSingleton(locality).BuildServiceProvider();
            Set("_serviceProvider", services);
            actor.Position = new Vector3(1, 0, 1);
            locality.RegisterDynel(actor);
            Assert.AreEqual<bool?>(true, ReadAt(1));
            var condition = new Core.Inventory.ItemRequirement { Operator = 120 };
            var owner = new Core.Inventory.ItemTemplate { Actions = [
                new Core.Inventory.ItemAction { ActionType = (int)AORebirth.Enums.ActionType.ToUse,
                    Requirements = [condition] }] };
            bool Eligible() => owner.MeetsActionRequirements(key => actor.Stats.Get(key),
                AORebirth.Enums.ActionType.ToUse, actor.ResolveRequirement);
            Assert.IsTrue(Eligible());
            Assert.IsFalse(Core.Inventory.ItemTemplate.MeetsRequirements([condition], _ => 0, actor.ResolveRequirement));
            Assert.AreEqual<bool?>(false, ReadAt(40));
            Assert.IsFalse(Eligible());
            Assert.AreEqual<bool?>(false, ReadAt(80));
            Assert.IsNull(ReadAt(120)); // The mapped district has no record.
            Assert.IsNull(ReadAt(-1));  // Clamping to the first cell would incorrectly pass.
            Set("<FightModes>k__BackingField", DistrictFightModes.None);
            Assert.IsNull(ReadAt(1));

            bool? ReadAt(int x)
            {
                actor.Position = new Vector3(x, 0, 1);
                return DistrictFightModes.HasPositiveLandControlMax(actor);
            }

            void Set(string name, object value) => typeof(Playfield)
                .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(field, value);
        }

        static DistrictFightModes LoadDistricts()
        {
            var data = new PlayfieldDistrictsData
            {
                SchemaVersion = PlayfieldDistrictsData.SupportedSchemaVersion,
                ZoneCount = 4,
                ZoneToDistrictMap = [9, 4, 6, 7],
                Districts =
                [
                    new() { DistrictIndex = 4, FightMode = 1, LandControlMinLevel = 1, LandControlMaxLevel = 0 },
                    new() { DistrictIndex = 6, FightMode = 1, LandControlMaxLevel = -1 },
                    new() { DistrictIndex = 9, FightMode = 1, LandControlMaxLevel = 1 }
                ]
            };
            DirectoryInfo root = Directory.CreateTempSubdirectory("aorebirth-requirement-district-");
            try
            {
                string path = Path.Combine(root.FullName, GameDataPaths.PlayfieldDistrictsRelativePath(1));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, JsonSerializer.Serialize(data));
                return DistrictFightModes.Load(root.FullName, 1, new StubLogger());
            }
            finally
            {
                root.Delete(recursive: true);
            }
        }
    }
}
