namespace AORebirth.Tools.RDBDataExtractor
{
    using System.Collections.Generic;
    using System.IO;
    using AODB.Common;
    using AODB.Common.RDBObjects;
    using AODB.Common.Spells;

    // Investigation 024, template fields 2 and 22/36. AODB's class admission
    // stops before these lists on some items. Its untyped dynel reader expects
    // big-endian placement data. Here the item payload is little-endian.
    internal static class ItemProgramReader
    {
        internal static ItemBase Read(byte[] payload, int templateType, int id)
        {
            using var stream = new MemoryStream(payload, writable: false);
            using var reader = new BinaryReader(stream);
            var input = new AoBinaryStream(reader);
            var programs = new ItemBase();

            InvalidDataException Invalid(string reason) =>
                new InvalidDataException($"Item {id} at payload offset {stream.Position}: {reason}");

            int Count(int minimumBytes, int maximum = 30000)
            {
                int encoded = reader.ReadInt32();
                int count = encoded / 1009 - 1;
                if (encoded % 1009 != 0 || count < 0 || count > maximum
                    || count > (stream.Length - stream.Position) / minimumBytes)
                    throw Invalid("invalid framed count");
                return count;
            }

            void Skip(int bytes)
            {
                if (bytes > stream.Length - stream.Position)
                    throw Invalid("truncated field");
                stream.Position += bytes;
            }

            if (reader.ReadInt32() != templateType)
                throw Invalid("constructor mismatch");
            int fields = reader.ReadInt32();
            if (fields < 1 || fields > (stream.Length - stream.Position) / 8)
                throw Invalid("invalid field count");

            // Re-read the complete field sequence into separate collections. Appending
            // a second copy of the typed prefix would duplicate already decoded effects.
            for (int field = 0; field < fields; field++)
            {
                int key = reader.ReadInt32();
                int sub = reader.ReadInt32();
                switch (key, sub)
                {
                    case (15, 23):
                        Skip(Count(8) * 8);
                        break;
                    case (21, 33):
                        Skip(reader.ReadUInt16() + reader.ReadUInt16());
                        break;
                    case (14, 19):
                        for (int n = Count(8); n > 0; n--)
                        {
                            reader.ReadInt32();
                            Skip(Count(4) * 4);
                        }
                        break;
                    case (2, _):
                        if (!programs.Events.TryGetValue(sub, out List<SpellData> spells))
                            programs.Events.Add(sub, spells = new List<SpellData>());
                        for (int n = Count(32, 999); n > 0; n--)
                        {
                            SpellData spell = SpellData.Read(input);
                            if (input.Failed || spell.Version != 4)
                                throw Invalid(input.FailReason ?? "unsupported spell version");
                            spells.Add(spell);
                        }
                        break;
                    case (22, 36):
                        for (int n = Count(8, 998); n > 0; n--)
                        {
                            int action = reader.ReadInt32();
                            var words = new List<Criterion>();
                            if (!programs.ActionCriteria.TryAdd(action, words))
                                throw Invalid($"ambiguous duplicate action group {action}");
                            for (int m = Count(12); m > 0; m--)
                            {
                                words.Add(Criterion.Read(input));
                                if (input.Failed)
                                    throw Invalid(input.FailReason);
                            }
                        }
                        break;
                    default:
                        throw Invalid($"unsupported field {key}/{sub}");
                }
            }
            if (stream.Position != stream.Length)
                throw Invalid("unconsumed bytes after final field");
            return programs;
        }
    }
}
