namespace AOSharpCaptureAnalyzer
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    using SmokeLounge.AOtomation.Messaging.Messages;
    using IdentityType = SmokeLounge.AOtomation.Messaging.GameData.IdentityType;
    using Reader = AORebirth.CaptureProtocol.RawSimpleCharFullUpdateDecoder.BigEndianReader;

    // Offline SpellList evidence. Offsets are absolute within the captured frame, end-exclusive.
    // Function numbers select wire widths. The effects need not all be GfxEffect records.
    internal static partial class RawSpellListDecoder
    {
        internal const uint Opcode = (uint)N3MessageType.SpellList;
        private const int CountFactor = 0x3F1;
        private const int MinimumEffectSize = 32;
        private const int MinimumTailSize = 25;

        private sealed class Identity
        {
            public int Type { get; set; }
            public int Instance { get; set; }
        }

        private sealed class Effect
        {
            public int Offset { get; set; }
            public int Function { get; set; }
            public int Instance { get; set; }
            public int Unknown1 { get; set; }
            public int[][] Criteria { get; set; }
            public int Hits { get; set; }
            public int Delay { get; set; }
            public int Unknown2 { get; set; }
            public int Unknown3 { get; set; }
            public int ArgumentsOffset { get; set; }
            public string Text { get; set; }
            public int[] Arguments { get; set; }
            public int End { get; set; }
        }

        private sealed class Projection
        {
            public Identity Identity { get; set; }
            public byte HeaderUnknown { get; set; }
            public int Count { get; set; }
            public List<Effect> Effects { get; } = new List<Effect>();
            public int IdentitiesOffset { get; set; }
            public Identity[] Identities { get; set; }
            public byte NameFlag { get; set; }
            public int NameOffset { get; set; }
            public string NanoName { get; set; }
            public int TrailerOffset { get; set; }
            public byte IdentityFlag { get; set; }
            public Identity NanoIdentity { get; set; }
            public string UnknownTailHex { get; set; }
            public int Consumed { get; set; }
            public string RemainingHex { get; set; }
        }

        internal static object Decode(byte[] raw, out string status, out string detail)
        {
            var result = new Projection();
            var reader = new Reader(raw, "SpellList");
            try
            {
                TypedPacketProjection.ReadN3Header(reader, Opcode);
                result.Identity = ReadIdentity(reader);
                result.HeaderUnknown = reader.ReadByte("header unknown");
                result.Consumed = reader.Position;
                int encoded = reader.ReadInt32("effect count");
                if (encoded < CountFactor || encoded % CountFactor != 0)
                    throw new InvalidDataException("Invalid X3F1 count at offset 29.");
                result.Count = encoded / CountFactor - 1;
                if (reader.Remaining < MinimumTailSize
                    || result.Count > (reader.Remaining - MinimumTailSize) / MinimumEffectSize)
                    throw new InvalidDataException("Effect count exceeds frame at offset 29.");
                result.Consumed = reader.Position;
                if (result.Count == 0)
                    throw new NotSupportedException("No verified empty effect layout.");
                for (int i = 0; i < result.Count; ++i)
                {
                    result.Effects.Add(ReadEffect(reader, result.Count - i - 1));
                    result.Consumed = reader.Position;
                }

                // Keep both identities in wire order. Neither position alone proves ownership.
                result.IdentitiesOffset = reader.Position;
                result.Identities = new[] { ReadIdentity(reader), ReadIdentity(reader) };
                result.NameFlag = reader.ReadByte("name flag");
                result.NameOffset = reader.Position;
                result.Consumed = reader.Position;
                int length = reader.ReadUInt16("name length");
                result.NanoName = ReadText(reader, length, "name");
                result.TrailerOffset = reader.Position;
                result.Consumed = reader.Position;
                result.IdentityFlag = reader.ReadByte("identity flag");
                if (result.IdentityFlag == 1)
                {
                    result.NanoIdentity = ReadIdentity(reader);
                    if (result.NanoIdentity.Type != (int)IdentityType.NanoProgram)
                        throw new NotSupportedException("Unsupported typed trailer.");
                }
                else if (result.IdentityFlag != 0)
                    throw new NotSupportedException("Unsupported identity flag.");
                result.Consumed = reader.Position;
                result.UnknownTailHex = Hex(reader.ReadBytes(5, "unknown tail"), 0);
                if (result.UnknownTailHex != "0000000000")
                    throw new NotSupportedException("Unverified five-byte suffix.");
                result.Consumed = reader.Position;
                if (reader.Remaining != 0)
                    throw new NotSupportedException("Unconsumed extension.");
                status = "fully_consumed";
                detail = string.Empty;
            }
            catch (NotSupportedException e)
            {
                status = "partial";
                detail = e.Message + " Unsupported region starts at frame offset " + result.Consumed + ".";
            }
            catch (InvalidDataException e)
            {
                status = "decode_error";
                detail = e.Message;
            }

            // Roll back incomplete effects to their boundary. Never hunt for the next plausible opcode.
            result.RemainingHex = raw == null ? string.Empty : Hex(raw, result.Consumed);
            return result;
        }

        private static Identity ReadIdentity(Reader reader)
        {
            return new Identity { Type = reader.ReadInt32("type"), Instance = reader.ReadInt32("instance") };
        }

        private static Effect ReadEffect(Reader reader, int following)
        {
            var effect = new Effect
            {
                Offset = reader.Position,
                Function = reader.ReadInt32("function"),
                Instance = reader.ReadInt32("function instance"),
                Unknown1 = reader.ReadInt32("unknown 1")
            };
            int count = reader.ReadInt32("criterion count");
            int available = reader.Remaining - MinimumTailSize - following * MinimumEffectSize - 16;
            if (count < 0 || available < 0 || count > available / 12)
                throw new InvalidDataException("Invalid criterion count at offset " + (reader.Position - 4) + ".");
            effect.Criteria = new int[count][];
            for (int i = 0; i < count; ++i)
            {
                effect.Criteria[i] = ReadWords(reader, 3);
            }

            effect.Hits = reader.ReadInt32("hits");
            effect.Delay = reader.ReadInt32("delay");
            effect.Unknown2 = reader.ReadInt32("unknown 2");
            effect.Unknown3 = reader.ReadInt32("unknown 3");
            effect.ArgumentsOffset = reader.Position;
            int words;
            switch (effect.Function)
            {
                case 53121: // Fear
                case 53122: // Stun
                    words = 0;
                    break;
                case 53051: // CastNano
                case 53066: // TeamCastNano
                case 53212: // CastNanoIfPossibleOnFightTarget
                case 53228: // PlayfieldNano
                    words = 1;
                    break;
                case 53045: // Modify
                case 53060: // MonsterShape
                case 53068: // RestrictAction
                case 53087: // AreaCastNano
                case 53139: // SetFlag
                case 53162: // ResistNanoStrain
                    words = 2;
                    break;
                case 53026: // Set
                case 53105: // RemoveNanoEffects
                    words = 3;
                    break;
                case 53002: // Hit
                    words = 4;
                    break;
                case 53030: // GfxEffect
                    words = 7;
                    break;
                case 53063: // SpawnMonster2
                    words = 10;
                    break;
                case 53044: // SystemText
                case 53104: // NpcSayRobotSpeech
                    int size = reader.ReadInt32("effect text length");
                    if (size < 1 || size > reader.Remaining)
                        throw new InvalidDataException("Invalid text size at offset " + effect.ArgumentsOffset + ".");
                    effect.Text = ReadText(reader, size - 1, "effect text");
                    if (reader.ReadByte("text terminator") != 0)
                        throw new InvalidDataException("Missing text terminator at offset " + (reader.Position - 1) + ".");
                    words = effect.Function == 53044 ? 5 : 1;
                    break;
                default:
                    throw new NotSupportedException("Unknown effect function " + effect.Function + ".");
            }

            // Include extra wire words even when the editable item definition uses fewer arguments.
            effect.Arguments = ReadWords(reader, words);
            effect.End = reader.Position;
            return effect;
        }

        private static int[] ReadWords(Reader reader, int count)
        {
            var words = new int[count];
            for (int i = 0; i < count; ++i)
            {
                words[i] = reader.ReadInt32("word");
            }

            return words;
        }

        private static string ReadText(Reader reader, int size, string field)
        {
            reader.EnsureRemaining(size, field);
            for (int i = 0; i < size; ++i)
            {
                if (reader.PeekByte(i) < 32 || reader.PeekByte(i) > 126)
                    throw new NotSupportedException("Unknown " + field + " encoding at offset " + (reader.Position + i) + ".");
            }

            return reader.ReadAscii(size, false, field);
        }

        private static string Hex(byte[] bytes, int offset)
        {
            if (offset == bytes.Length)
                return string.Empty;
            return BitConverter.ToString(bytes, offset, bytes.Length - offset).Replace("-", string.Empty);
        }
    }
}
