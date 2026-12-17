namespace ZoneEngine_New.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Linq;
    using System.Text;
    using AORebirth.Core.GameData;
    using AORebirth.Enums;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using MsgPack.Serialization;
    using CharacterStat = SmokeLounge.AOtomation.Messaging.GameData.CharacterStat;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Inventory.Dat;

    [TestClass]
    public sealed class ItemsDatCompressionCompatibilityTests
    {
        // Frozen with DotNetZip 1.16.0 Ionic.Zlib.ZlibStream.CompressBuffer(new byte[] { 0x90 }).
        // 0x90 is the MessagePack empty-array marker; the decoder must retain zlib framing.
        private const string LegacyEmptyMessagePackSlice = "eNqbAAAAkQCR";

        [TestMethod]
        public void ReaderAcceptsLegacyDotNetZipSliceWithoutTheLegacyDependency()
        {
            string path = Path.GetTempFileName();
            try
            {
                byte[] compressed = Convert.FromBase64String(LegacyEmptyMessagePackSlice);
                using (var writer = new BinaryWriter(File.Create(path)))
                {
                    writer.Write((byte)0); // version-label length
                    writer.Write(10000); // pack size
                    writer.Write(0); // item count
                    writer.Write(1); // slice count
                    writer.Write(compressed.Length);
                    writer.Write(compressed);
                }
                List<DatItemTemplate> items = ItemsDatReader.Read(path);
                Assert.AreEqual(0, items.Count);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [TestMethod]
        public void ValidItemDataKeepsExistingTemplatePrecedence()
        {
            DirectoryInfo directory = Directory.CreateTempSubdirectory();
            try
            {
                WriteItemsDat(directory, 2,
                    Pack(new DatItemTemplate { ID = 1, Name = "Initial fixture item", Quality = 100 }),
                    Pack(new DatItemTemplate { ID = 1, Name = "Fixture item", Quality = 125 }));
                var catalog = LoadCatalog(directory);
                Assert.AreEqual(1, catalog.Templates.Count);
                Assert.AreEqual("Fixture item", catalog.Require(1).Name);
                Assert.AreEqual(125, catalog.Require(1).Quality);
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void MissingOrEmptyRequiredItemDataFailsCatalogConstruction(bool present)
        {
            DirectoryInfo directory = Directory.CreateTempSubdirectory();
            try
            {
                if (present)
                    WriteItemsDat(directory, 0);
                var failure = Assert.ThrowsExactly<InvalidDataException>(() => LoadCatalog(directory));
                StringAssert.Contains(failure.Message, Path.Combine(directory.FullName, "items.dat"));
                if (present)
                    StringAssert.Contains(failure.Message, "no item templates");
                else
                    Assert.IsInstanceOfType<FileNotFoundException>(failure.InnerException);
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        }

        [TestMethod]
        public void ItemCountMismatchFailsCatalogConstruction()
        {
            DirectoryInfo directory = Directory.CreateTempSubdirectory();
            try
            {
                WriteItemsDat(directory, 2, Pack(new DatItemTemplate { ID = 1 }));
                var failure = Assert.ThrowsExactly<InvalidDataException>(() => LoadCatalog(directory));
                StringAssert.Contains(failure.Message, "declares 2 items but 1 were decoded");
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        }

        [TestMethod]
        public void GenuineDuplicateSpellStatFailsCatalogConstructionWithSliceContext()
        {
            DirectoryInfo directory = Directory.CreateTempSubdirectory();
            try
            {
                byte[] corrupted = Pack(new DatItemTemplate
                {
                    ID = 2,
                    Rdb = new DatRdbTemplate
                    {
                        Events = { [1] = [new DatSpell { Stats = { [725] = 1, [726] = 2 } }] }
                    }
                });
                byte[] originalMap = [0x82, 0xd1, 0x02, 0xd5, 0x01, 0xd1, 0x02, 0xd6, 0x02];
                int offset = corrupted.AsSpan().IndexOf(originalMap);
                Assert.IsTrue(offset >= 0, "Fixture must contain the original two-key MessagePack map.");
                corrupted[offset + 7] = 0xd5;
                WriteItemsDat(directory, 2, Pack(new DatItemTemplate { ID = 1 }), corrupted);

                var failure = Assert.ThrowsExactly<InvalidDataException>(() => LoadCatalog(directory));
                StringAssert.Contains(failure.Message, Path.Combine(directory.FullName, "items.dat"));
                StringAssert.Contains(failure.Message, "slice 2 at file offset");
                StringAssert.Contains(failure.Message, "decompressed offset");
                StringAssert.Contains(failure.Message, "725");
                Assert.IsInstanceOfType<ArgumentException>(failure.InnerException?.InnerException);
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        }

        private static ItemTemplateCatalog LoadCatalog(DirectoryInfo directory)
            => new ItemTemplateCatalog(new StubGameData(HashItemCatalog.Parse("{}"), rootPath: directory.FullName), new StubLogger());

        private static byte[] Pack(DatItemTemplate template)
        {
            using var stream = new MemoryStream();
            MessagePackSerializer.Get<List<DatItemTemplate>>().Pack(stream, [template]);
            return stream.ToArray();
        }

        private static void WriteItemsDat(DirectoryInfo directory, int count, params byte[][] slices)
        {
            using var writer = new BinaryWriter(File.Create(Path.Combine(directory.FullName, "items.dat")));
            writer.Write((byte)0);
            writer.Write(10000);
            writer.Write(count);
            writer.Write(slices.Length);
            foreach (byte[] slice in slices)
            {
                using var compressed = new MemoryStream();
                using (var zlib = new ZLibStream(compressed, CompressionMode.Compress, leaveOpen: true))
                    zlib.Write(slice);
                writer.Write((int)compressed.Length);
                writer.Write(compressed.ToArray());
            }
        }

        [TestMethod]
        public void Windows1252RemainsAvailableFromTheNet10Runtime()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            Assert.AreEqual("\u20ac", Encoding.GetEncoding(1252).GetString(new byte[] { 0x80 }));
        }
    }

    // Investigation 024, item fields 2 and 22/36. Exercise the shipped records through
    // the production reader and mapper without invoking any of their gameplay effects.
    [TestClass]
    public sealed class LosslessItemConversionTests
    {
        private static readonly Lazy<Dictionary<int, DatItemTemplate>> Catalog = new(() =>
            ItemsDatReader.Read(Path.Combine(GameDataPaths.ResolveRuntimeRoot(), GameDataPaths.ItemsFileName))
                .Where(d => d.ID is 81797 or 160646 or (>= 205407 and <= 205410) or (>= 209562 and <= 209567)
                    or 213967 or 213968 or 260020 or 118262 or 118263 or 118264 or 225624 or 225625 or 281160)
                .ToDictionary(d => d.ID));

        private static (DatRdbTemplate Mirror, ItemTemplate Item) Read(int id)
        {
            DatItemTemplate dat = Catalog.Value[id];
            Assert.IsNotNull(dat.Rdb, $"Item {id} must retain its RDB projection.");
            Assert.IsNull(dat.Rdb.Nano);
            ItemTemplate item = DatItemMapper.ToTemplate(dat, dat.Name ?? string.Empty);
            Assert.AreEqual(id, item.Id);
            return (dat.Rdb, item);
        }

        private static void Program(List<DatCriterion> raw, List<ItemRequirement> mapped,
            params (int Stat, int Value, int Operator)[] words)
        {
            CollectionAssert.AreEqual(words, raw.Select(r => (r.Value1, r.Value2, r.Operator)).ToArray(), "RDB program");
            CollectionAssert.AreEqual(words, mapped.Select(r => (r.StatNumber, r.Value, r.Operator)).ToArray(), "Runtime program");
            foreach (ItemRequirement r in mapped)
            {
                Assert.AreEqual((int)ItemTarget.Self, r.Target);
                Assert.AreEqual(0, r.ChildOperator);
            }
        }

        private static void ActionProgram(DatRdbTemplate mirror, ItemTemplate item, int key,
            params (int Stat, int Value, int Operator)[] words)
        {
            Assert.AreEqual(1, mirror.ActionCriteria.Count);
            Assert.AreEqual(key, item.Actions.Single().ActionType);
            Program(mirror.ActionCriteria[key], item.Actions.Single().Requirements, words);
        }

        private static void Effect(DatRdbTemplate mirror, ItemTemplate item, EventType group, int index,
            int opcode, int target, int[] args, params (int Stat, int Value, int Operator)[] conditions)
        {
            string where = $"Item {item.Id} event {group} row {index}";
            DatSpell source = mirror.Events[(int)group][index];
            ItemSpell actual = item.SpellList[group][index];
            Assert.AreEqual(opcode, source.TypeId, where);
            Assert.AreEqual(4, source.Version, where);
            Assert.AreEqual(0, source.Header2, where);
            Assert.AreEqual(1, source.Stats[3], where);
            Assert.AreEqual(0, source.Stats[4], where);
            Assert.AreEqual(target, source.Stats[32], where);
            Assert.AreEqual(9, source.Stats[35], where);
            Assert.AreEqual(opcode, actual.FunctionType, where);
            Assert.AreEqual(target, actual.Target, where);
            Assert.AreEqual(1, actual.TickCount, where);
            Assert.AreEqual(0u, actual.TickInterval, where);
            CollectionAssert.AreEqual(args.Cast<object>().ToArray(), actual.Arguments.ToArray(), where);
            Program(source.Criteria, actual.Requirements, conditions);
            if (opcode == 53045)
            {
                Assert.AreEqual(args[0], source.Stats[0], where);
                Assert.AreEqual(args[1], source.Stats[39], where);
            }
            else if (opcode == 53039)
            {
                // Texture keeps three raw words. Its established positional projection consumes two.
                Assert.AreEqual(117653, source.Stats[57], where);
                Assert.AreEqual(0, source.Stats[56], where);
                Assert.AreEqual(0, source.Stats[58], where);
            }
            else if (opcode == 53137)
                Assert.AreEqual(args.Single(), source.Stats[39], where);
        }

        [TestMethod]
        public void UseCriterionIsRetainedWithoutInventingAnEffect()
        {
            var (mirror, item) = Read(81797);
            ActionProgram(mirror, item, 3, (33, 2, 0));
            Assert.AreEqual(0, item.SpellList.Count);

            bool CanUse(int side) => item.MeetsActionRequirements(
                stat => stat == CharacterStat.Side ? side : 0, ActionType.ToUse);
            Assert.IsFalse(CanUse(1));
            Assert.IsTrue(CanUse(2));
            Assert.IsFalse(CanUse(3));
        }

        [TestMethod]
        public void EmptyWearGroupStaysEmpty()
        {
            var (mirror, item) = Read(260020);
            Assert.AreEqual(0, mirror.ActionCriteria[6].Count);
            Assert.AreEqual(0, item.Actions.Count);
            Assert.AreEqual(0, item.SpellList.Count);
        }

        [TestMethod]
        public void ControllerKeepsOriginalOnUseOnceAndThreeAdditionalEvents()
        {
            var (mirror, item) = Read(160646);
            ActionProgram(mirror, item, 3, (389, 1, 22), (0, 0, 80), (0, 0, 4));
            CollectionAssert.AreEqual(new[] { 0, 24, 25, 26 }, item.SpellList.Keys.Select(k => (int)k).ToArray());
            Assert.AreEqual(4, item.SpellList.Values.Sum(group => group.Count));
            Effect(mirror, item, EventType.OnUse, 0, 53173, 2, []);
            Effect(mirror, item, EventType.OnFriendlyInVicinity, 0, 53045, 2, [91, 10]);
            Effect(mirror, item, EventType.OnEnemyInVicinity, 0, 53045, 2, [91, -10]);
            Effect(mirror, item, EventType.PersonalModifier, 0, 53045, 2, [16, 10]);
        }

        [TestMethod]
        public void ControllerRequiresBothTheExpansionBitAndAnExplicitTowerDecision()
        {
            var (_, item) = Read(160646);
            // Only supply a test answer for the unresolved tower predicate. The interpreter
            // must still evaluate the shipped expansion mask and the conjunction itself.
            bool CanUse(int expansion, bool? towerAllowed) => item.MeetsActionRequirements(
                stat => stat == CharacterStat.Expansion ? expansion : 0, ActionType.ToUse,
                requirement => requirement.Operator == (int)Operator.IsTowerCreateAllowed ? towerAllowed : null);

            Assert.IsFalse(item.MeetsActionRequirements(
                stat => stat == CharacterStat.Expansion ? 1 : 0, ActionType.ToUse));
            Assert.IsFalse(CanUse(1, null));
            Assert.IsFalse(CanUse(1, false));
            Assert.IsFalse(CanUse(0, true));
            Assert.IsFalse(CanUse(2, true));
            Assert.IsTrue(CanUse(1, true));
            Assert.IsTrue(CanUse(3, true));
        }

        [TestMethod]
        [DataRow(205407, 10, 1)]
        [DataRow(205408, 599, 10)]
        [DataRow(205409, 599, 100)]
        [DataRow(205410, 1399, 400)]
        [DataRow(209562, 1400, 450)]
        [DataRow(209563, 1405, 1)]
        [DataRow(209564, 1410, 1)]
        [DataRow(209565, 1440, 1)]
        [DataRow(209566, 1555, 1)]
        [DataRow(209567, 1567, 1)]
        public void EachWearThresholdStaysPairedWithItsModifier(int id, int threshold, int amount)
        {
            var (mirror, item) = Read(id);
            ActionProgram(mirror, item, 6, (162, threshold, 2));
            Assert.AreEqual(1, item.SpellList.Single().Value.Count);
            Effect(mirror, item, EventType.OnWear, 0, 53045, 2, [91, amount]);

            bool CanWear(int psychology) => item.MeetsActionRequirements(
                stat => stat == CharacterStat.Psychology ? psychology : 0, ActionType.ToWear);
            Assert.IsFalse(CanWear(threshold - 1));
            Assert.IsFalse(CanWear(threshold));
            Assert.IsTrue(CanWear(threshold + 1));
        }

        [TestMethod]
        [DataRow(213967, 8, 6, 1)]
        [DataRow(213968, 377, 293, 10)]
        public void GlovesKeepBothCriteriaAndAllTenOrderedWearEffects(int id, int first, int second, int scale)
        {
            var (mirror, item) = Read(id);
            ActionProgram(mirror, item, 6, (19, first, 2), (20, second, 2));
            Assert.AreEqual(10, item.SpellList.Single().Value.Count);
            Effect(mirror, item, EventType.OnWear, 0, 53045, 2, [91, 0]);
            Effect(mirror, item, EventType.OnWear, 1, 53045, 2, [90, 0]);
            Effect(mirror, item, EventType.OnWear, 2, 53045, 2, [92, 30 * scale]);
            Effect(mirror, item, EventType.OnWear, 3, 53045, 2, [97, 20 * scale]);
            Effect(mirror, item, EventType.OnWear, 4, 53045, 2, [95, 20 * scale]);
            Effect(mirror, item, EventType.OnWear, 5, 53045, 2, [94, 5 * scale]);
            Effect(mirror, item, EventType.OnWear, 6, 53045, 2, [93, 10 * scale]);
            Effect(mirror, item, EventType.OnWear, 7, 53045, 2, [96, 5 * scale]);
            Effect(mirror, item, EventType.OnWear, 8, 53039, 2, [117653, 0]);
            Effect(mirror, item, EventType.OnWear, 9, 53045, 2, [122, scale]);

            bool CanWear(int intelligence, int sense) => item.MeetsActionRequirements(stat => stat switch
            {
                CharacterStat.Intelligence => intelligence,
                CharacterStat.Sense => sense,
                _ => 0
            }, ActionType.ToWear);
            Assert.IsFalse(CanWear(first, second));
            Assert.IsFalse(CanWear(first, second + 1));
            Assert.IsFalse(CanWear(first + 1, second));
            Assert.IsTrue(CanWear(first + 1, second + 1));
        }

        [TestMethod]
        [DataRow(118262, 1406, 1)]
        [DataRow(118263, 1407, 1)]
        [DataRow(118264, 1405, 1)]
        [DataRow(225624, 4327, 2)]
        [DataRow(225625, 4534, 4)]
        public void DoorKeepsConditionalOperandBeforeUnconditionalEntry(int id, int destination, int mask)
        {
            var (mirror, item) = Read(id);
            Assert.AreEqual(2, item.SpellList.Single().Value.Count);
            Effect(mirror, item, EventType.OnEnter, 0, 53137, 1, [destination],
                (0, 0, 26), (582, mask, 22), (583, mask, 22), (0, 0, 42), (0, 0, 4),
                (587, 0, 0), (0, 0, 4), (0, 0, 106), (0, 0, 4));
            Effect(mirror, item, EventType.OnEnter, 1, 53109, 1, []);
        }

        [TestMethod]
        public void SixthOperandBelongsToUseItemOnAndKeepsItsOwnCondition()
        {
            var (mirror, item) = Read(281160);
            Assert.AreEqual(2, item.SpellList.Count);
            CollectionAssert.AreEqual(new[] { 53044, 53064, 53137 },
                item.SpellList[EventType.OnUseItemOn].Select(spell => spell.FunctionType).ToArray());
            Effect(mirror, item, EventType.OnUseItemOn, 2, 53137, 1, [6001],
                (0, 0, 26), (583, 8, 22), (0, 0, 42), (587, 0, 0), (0, 0, 4),
                (0, 1, 106), (0, 0, 4), (273, 281835, 0), (0, 0, 4));
            Assert.AreEqual(1, item.SpellList[EventType.OnEnter].Count);
            Effect(mirror, item, EventType.OnEnter, 0, 53109, 1, []);
        }
    }
}
