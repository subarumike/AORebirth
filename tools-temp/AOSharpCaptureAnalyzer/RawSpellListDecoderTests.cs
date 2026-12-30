namespace AOSharpCaptureAnalyzer
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;

    internal static partial class RawSpellListDecoder
    {
        internal static void RunSelfTest()
        {
            var records = new[]
            {
                Record(53045, null, 154, -12), Record(53051, null, 4000),
                Record(53002, null, 27, -5, -40, 0), Record(53026, null, 0, 22, 10),
                Record(53030, null, 17, 9, 8, 7, 6, 5, 4), Record(53044, "Hello", 1, 2, 3, 4, 5),
                Record(53060, null, 1, 0), Record(53063, null, 0x41424344, 1, 3, 4, 0, 0, 0, 0, 0, 0),
                Record(53066, null, 2), Record(53068, null, 2, 0), Record(53087, null, 3, 4),
                Record(53104, "Synthetic", 1), Record(53105, null, 5, 6, 7),
                Record(53121, null), Record(53122, null), Record(53139, null, 0, 2),
                Record(53162, null, 3, 75), Record(53212, null, 8), Record(53228, null, 9)
            };
            var name = new string('A', 135);
            byte[] frame = Frame(name, true, records);
            var result = Expect(frame, "fully_consumed");
            if (result.Count != records.Length || result.Effects.Count != records.Length
                || result.Effects[0].Criteria[0][1] != 7 || result.Effects[0].Arguments[1] != -12
                || result.Effects[5].Text != "Hello" || result.Effects[11].Text != "Synthetic"
                || result.Effects[4].Arguments[6] != 4 || result.NanoName != name
                || result.NanoIdentity.Type != 53019 || result.NanoIdentity.Instance != 42
                || result.Identities[0].Instance != 1 || result.Identities[1].Type != 51005)
                throw new InvalidDataException("SpellList fields differ.");

            int position = 33;
            for (int i = 0; i < records.Length; ++i)
            {
                if (result.Effects[i].Offset != position || result.Effects[i].End != position + records[i].Length)
                    throw new InvalidDataException("SpellList record boundary differs.");
                position += records[i].Length;
            }

            var named = Expect(Frame("Test", false, records[1]), "fully_consumed");
            var unnamed = Expect(Frame("", false, records[4]), "fully_consumed");
            if (named.NanoName != "Test" || named.NanoIdentity != null
                || unnamed.NanoName.Length != 0 || unnamed.NanoIdentity != null)
                throw new InvalidDataException("SpellList trailer differs.");

            // Even a correctly reframed prefix must never consume the next record as an identity.
            for (int length = 0; length < frame.Length; ++length)
            {
                byte[] truncated = frame.Take(length).ToArray();
                if (length >= 8)
                {
                    SetLength(truncated);
                }
                Expect(truncated, "decode_error");
            }

            Expect(ChangeWord(frame, 16, 0), "decode_error");
            Expect(ChangeWord(frame, 0, 1), "decode_error");
            Expect(ChangeWord(frame, 29, 1008), "decode_error");
            Expect(ChangeWord(frame, 29, 3028), "decode_error");
            Expect(ChangeWord(frame, 29, 1009 * 50000), "decode_error");
            Expect(ChangeWord(frame, 45, -1), "decode_error");
            Expect(ChangeWord(frame, 45, int.MaxValue), "decode_error");
            Expect(ChangeWord(frame, result.Effects[5].ArgumentsOffset, int.MaxValue), "decode_error");
            byte[] malformed = (byte[])frame.Clone();
            malformed[result.Effects[5].ArgumentsOffset + 9] = 1;
            Expect(malformed, "decode_error");
            var unsupported = Expect(ChangeWord(frame, result.Effects[1].Offset, -1), "partial");
            if (unsupported.Effects.Count != 1 || unsupported.Consumed != result.Effects[1].Offset)
                throw new InvalidDataException("SpellList lost unsupported record boundary.");
            Expect(ChangeWord(frame, result.TrailerOffset + 1, 3), "partial");
            malformed = frame.Concat(new byte[] { 255 }).ToArray();
            Expect(malformed, "decode_error");
            SetLength(malformed);
            Expect(malformed, "partial");
        }

        private static Projection Expect(byte[] bytes, string expected)
        {
            string status, detail;
            var result = (Projection)Decode(bytes, out status, out detail);
            if (status != expected || result.RemainingHex != Hex(bytes, result.Consumed)
                || (expected == "fully_consumed" && result.Consumed != bytes.Length))
                throw new InvalidDataException("SpellList self-test expected " + expected + ", got " + status + " " + detail);
            return result;
        }

        private static byte[] Frame(string name, bool withIdentity, params byte[][] records)
        {
            var bytes = new List<byte>(new byte[16]);
            bytes[3] = 10;
            Words(bytes, (int)Opcode, 50000, 1);
            bytes.Add(0);
            Words(bytes, 1009 * (records.Length + 1));
            foreach (byte[] record in records)
            {
                bytes.AddRange(record);
            }
            Words(bytes, name.Length == 0 ? 0 : 50000, name.Length == 0 ? 0 : 1, withIdentity ? 51005 : 50000, 2);
            bytes.Add(0);
            bytes.Add((byte)(name.Length >> 8));
            bytes.Add((byte)name.Length);
            bytes.AddRange(Encoding.ASCII.GetBytes(name));
            bytes.Add((byte)(withIdentity ? 1 : 0));
            if (withIdentity)
            {
                Words(bytes, 53019, 42);
            }
            bytes.AddRange(new byte[5]);
            byte[] frame = bytes.ToArray();
            SetLength(frame);
            return frame;
        }

        private static byte[] Record(int function, string text, params int[] arguments)
        {
            var bytes = new List<byte>();
            Words(bytes, function, 42, 4, 1, 54, 7, 2, 1, 0, 2, 9);
            if (text != null)
            {
                Words(bytes, text.Length + 1);
                bytes.AddRange(Encoding.ASCII.GetBytes(text));
                bytes.Add(0);
            }
            Words(bytes, arguments);
            return bytes.ToArray();
        }

        private static void Words(List<byte> bytes, params int[] words)
        {
            foreach (int word in words)
            {
                bytes.Add((byte)(word >> 24));
                bytes.Add((byte)(word >> 16));
                bytes.Add((byte)(word >> 8));
                bytes.Add((byte)word);
            }
        }

        private static void SetLength(byte[] bytes)
        {
            bytes[6] = (byte)(bytes.Length >> 8);
            bytes[7] = (byte)bytes.Length;
        }

        private static byte[] ChangeWord(byte[] source, int offset, int value)
        {
            byte[] bytes = (byte[])source.Clone();
            var word = new List<byte>();
            Words(word, value);
            word.CopyTo(bytes, offset);
            return bytes;
        }
    }
}
