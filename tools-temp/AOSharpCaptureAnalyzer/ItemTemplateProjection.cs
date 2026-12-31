namespace AOSharpCaptureAnalyzer
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;
    using System.Web.Script.Serialization;

    using AORebirth.Core.Events;
    using AORebirth.Core.Items;

    using MsgPack;
    using MsgPack.Serialization;

    using Utility;
    using Operator = AORebirth.Enums.Operator;
    using AORebirth.Core.Requirements;
    using AORebirth.Enums;

    internal static class ItemTemplateProjection
    {
        public static int RunAll(
            string itemDatabasePath,
            string expectedSha256,
            string expectedByteLengthText,
            string outputPath)
        {
            try
            {
                long expectedByteLength;
                if (!long.TryParse(
                    expectedByteLengthText,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out expectedByteLength)
                    || expectedByteLength < 0)
                {
                    throw new InvalidDataException("Item database byte length is invalid.");
                }

                ItemTemplate[] templates = ReadVerifiedTemplates(itemDatabasePath, expectedSha256, expectedByteLength)
                    .OrderBy(value => value.ID)
                    .ToArray();
                if (templates.Length == 0)
                {
                    throw new InvalidDataException("Item database contains no templates.");
                }

                JavaScriptSerializer serializer = new JavaScriptSerializer
                {
                    MaxJsonLength = int.MaxValue,
                    RecursionLimit = 256,
                };
                using (StreamWriter writer = new StreamWriter(
                    outputPath,
                    false,
                    new UTF8Encoding(false)))
                {
                    foreach (ItemTemplate template in templates)
                    {
                        writer.WriteLine(
                            serializer.Serialize(
                                new SortedDictionary<string, object>(StringComparer.Ordinal)
                                {
                                    { "flags", template.Flags },
                                    { "item_id", template.ID },
                                    { "item_type", template.ItemType },
                                    { "quality_level", template.Quality },
                                    {
                                        "relations",
                                        (template.Relations ?? new List<int>())
                                            .OrderBy(value => value)
                                            .ToArray()
                                    },
                                }));
                    }
                }

                Console.WriteLine(
                    "AORebirth item template export PASS templates="
                    + templates.Length.ToString(CultureInfo.InvariantCulture));
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("Item template export failed: " + error.Message);
                return 1;
            }
        }

        public static int Run(
            string itemDatabasePath,
            string expectedSha256,
            string expectedByteLengthText,
            string templateIdsText,
            string outputPath)
        {
            try
            {
                long expectedByteLength;
                if (!long.TryParse(
                    expectedByteLengthText,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out expectedByteLength)
                    || expectedByteLength < 0)
                {
                    throw new InvalidDataException("Item database byte length is invalid.");
                }

                HashSet<int> requestedIds = ParseTemplateIds(templateIdsText);
                SortedDictionary<string, object> templates =
                    new SortedDictionary<string, object>(StringComparer.Ordinal);
                foreach (ItemTemplate template in
                    ReadVerifiedTemplates(itemDatabasePath, expectedSha256, expectedByteLength))
                {
                    int templateId = template.ID;
                    if (!requestedIds.Contains(templateId))
                    {
                        continue;
                    }

                    templates.Add(
                        templateId.ToString(CultureInfo.InvariantCulture),
                        new Dictionary<string, object>
                        {
                            { "actions", ConvertValue(PackToObject(template.Events)) },
                            {
                                "qualityLevel",
                                template.Quality
                            },
                            {
                                "stats",
                                template.Stats.ToDictionary(
                                    row => row.Key.ToString(CultureInfo.InvariantCulture),
                                    row => (object)row.Value)
                            },
                        });
                }

                int[] missingIds = requestedIds
                    .Where(id => !templates.ContainsKey(id.ToString(CultureInfo.InvariantCulture)))
                    .OrderBy(id => id)
                    .ToArray();
                if (missingIds.Length != 0)
                {
                    throw new InvalidDataException(
                        "Item database is missing requested templates: "
                        + string.Join(",", missingIds));
                }

                JavaScriptSerializer serializer = new JavaScriptSerializer
                {
                    MaxJsonLength = int.MaxValue,
                    RecursionLimit = 256,
                };
                string rendered = serializer.Serialize(
                    new Dictionary<string, object>
                    {
                        { "templates", templates },
                    });
                File.WriteAllText(outputPath, rendered + "\n", new UTF8Encoding(false));
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("Item template projection failed: " + error.Message);
                return 1;
            }
        }

        private static HashSet<int> ParseTemplateIds(string value)
        {
            HashSet<int> result = new HashSet<int>();
            foreach (string part in value.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int templateId;
                if (!int.TryParse(
                    part,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out templateId)
                    || templateId <= 0)
                {
                    throw new InvalidDataException("Item template ID list is invalid.");
                }

                result.Add(templateId);
            }

            if (result.Count == 0)
            {
                throw new InvalidDataException("Item template ID list is empty.");
            }

            return result;
        }

        // The archived 18.8.62_EP1 input predates the name OnFightingTarget for operator 110.
        // This single-purpose CLI reads one database per process. Keep the historical spelling
        // confined to this verified input and restore normal serialization before projecting events.
        private static List<ItemTemplate> ReadVerifiedTemplates(string path, string sha256, long length)
        {
            VerifyItemDatabase(path, sha256, length);
            if (sha256 != "4e5355f177a42fbd05b33b4a27083a53ecfee93f5fce982880f19e5461badf3c")
            {
                return MessagePackZip.UncompressData<ItemTemplate>(path);
            }

            var original = SerializationContext.Default;
            var archived = new SerializationContext();
            if (!archived.Serializers.Register(new ArchivedRequirementSerializer()))
            {
                throw new InvalidOperationException("Archived operator serializer could not be registered.");
            }

            try
            {
                SerializationContext.Default = archived;
                return MessagePackZip.UncompressData<ItemTemplate>(path);
            }
            finally
            {
                SerializationContext.Default = original;
            }
        }

        // MsgPack resolves enum serializers before registered codecs, so intercept the
        // enclosing five-field record and delegate every unchanged field to the stock reader.
        private sealed class ArchivedRequirementSerializer : MessagePackSerializer<Requirement>
        {
            private readonly MessagePackSerializer<Operator> operators = MessagePackSerializer.Create<Operator>();
            private readonly MessagePackSerializer<ItemTarget> targets = MessagePackSerializer.Create<ItemTarget>();
            private readonly MessagePackSerializer<int> numbers = MessagePackSerializer.Create<int>();

            protected override void PackToCore(Packer packer, Requirement value)
            {
                throw new NotSupportedException("Archived requirements are read-only.");
            }

            protected override Requirement UnpackFromCore(Unpacker unpacker)
            {
                if (!unpacker.IsArrayHeader || unpacker.ItemsCount != 5)
                {
                    throw new InvalidDataException("Expected five fields in an archived item requirement.");
                }

                return new Requirement
                {
                    ChildOperator = ReadOperator(unpacker),
                    Operator = ReadOperator(unpacker),
                    Statnumber = numbers.UnpackFrom(Next(unpacker)),
                    Target = targets.UnpackFrom(Next(unpacker)),
                    Value = numbers.UnpackFrom(Next(unpacker)),
                };
            }

            private Operator ReadOperator(Unpacker unpacker)
            {
                return Next(unpacker).LastReadData.AsString() == "Unknown3"
                    ? Operator.OnFightingTarget
                    : operators.UnpackFrom(unpacker);
            }

            private static Unpacker Next(Unpacker unpacker)
            {
                if (!unpacker.Read())
                {
                    throw new EndOfStreamException("Truncated archived item requirement.");
                }

                return unpacker;
            }
        }

        internal static void CheckArchivedOperator()
        {
            var archived = new ArchivedRequirementSerializer();
            var bytes = MessagePackSerializer.Create<Requirement>().PackSingleObject(
                new Requirement { ChildOperator = Operator.Or, Operator = Operator.OnFightingTarget, Statnumber = 12,
                    Target = ItemTarget.Self, Value = -2 });
            var canonical = archived.UnpackSingleObject(bytes);
            var historical = archived.UnpackSingleObject(ArchivedOperatorFixture("Unknown3"));
            if ((int)historical.Operator != 110 || historical.Operator != canonical.Operator
                || historical.ChildOperator != Operator.Or || historical.Statnumber != 12
                || historical.Target != ItemTarget.Self || historical.Value != -2)
            {
                throw new InvalidDataException("Archived requirement did not preserve its fields.");
            }

            try
            {
                archived.UnpackSingleObject(ArchivedOperatorFixture("UnknownOperatorForTest"));
            }
            catch (System.Runtime.Serialization.SerializationException)
            {
                return;
            }

            throw new InvalidDataException("Invalid archived operator was accepted.");
        }

        private static byte[] ArchivedOperatorFixture(string name)
        {
            using (var bytes = new MemoryStream())
            using (var packer = Packer.Create(bytes))
            {
                packer.PackArrayHeader(5);
                packer.PackString("Or");
                packer.PackString(name);
                packer.Pack(12);
                packer.PackString("Self");
                packer.Pack(-2);
                return bytes.ToArray();
            }
        }

        private static void VerifyItemDatabase(
            string path,
            string expectedSha256,
            long expectedByteLength)
        {
            FileInfo source = new FileInfo(path);
            if (!source.Exists || source.Length != expectedByteLength)
            {
                throw new InvalidDataException("Item database byte length does not match its descriptor.");
            }

            string actualSha256;
            using (SHA256 hasher = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
            {
                actualSha256 = string.Concat(
                    hasher.ComputeHash(stream).Select(value => value.ToString("x2")));
            }

            if (!string.Equals(actualSha256, expectedSha256, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Item database SHA-256 does not match its descriptor.");
            }
        }

        private static object ConvertValue(MessagePackObject value)
        {
            if (value.IsNil)
            {
                return null;
            }

            if (value.IsList)
            {
                return value.AsList().Select(ConvertValue).ToList();
            }

            if (value.IsDictionary)
            {
                SortedDictionary<string, object> result =
                    new SortedDictionary<string, object>(StringComparer.Ordinal);
                foreach (KeyValuePair<MessagePackObject, MessagePackObject> entry
                    in value.AsDictionary())
                {
                    result.Add(
                        Convert.ToString(entry.Key.ToObject(), CultureInfo.InvariantCulture),
                        ConvertValue(entry.Value));
                }

                return result;
            }

            object scalar = value.ToObject();
            byte[] binary = scalar as byte[];
            return binary == null ? scalar : Convert.ToBase64String(binary);
        }

        private static MessagePackObject PackToObject(List<Event> events)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                MessagePackSerializer<List<Event>> serializer =
                    MessagePackSerializer.Create<List<Event>>();
                serializer.Pack(stream, events);
                stream.Position = 0;
                return Unpacking.UnpackObject(stream);
            }
        }
    }
}
