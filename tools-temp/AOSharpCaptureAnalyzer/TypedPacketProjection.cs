namespace AOSharpCaptureAnalyzer
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Web.Script.Serialization;

    using AORebirth.CaptureProtocol;
    using SmokeLounge.AOtomation.Messaging.Messages;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
    using Reader = AORebirth.CaptureProtocol.RawSimpleCharFullUpdateDecoder.BigEndianReader;
    using MessageSerializer = SmokeLounge.AOtomation.Messaging.Serialization.MessageSerializer;

    internal static class TypedPacketProjection
    {
        internal static int Run(string captureFolder)
        {
            var serializer = new MessageSerializer();
            var json = new JavaScriptSerializer();
            var counts = new System.Collections.Generic.Dictionary<string, int>();
            string output = Path.Combine(captureFolder, "typed-packets.csv");
            string pending = output + ".pending";
            using (var writer = new StreamWriter(pending, false, new UTF8Encoding(false)))
            {
                writer.WriteLine("CapturedUtc,Direction,Sequence,Opcode,MessageType,DecodeStatus,Body,Detail");
                foreach (var row in RawInventoryLootProjection.ReadRawPacketRows(Path.Combine(captureFolder, "raw-packets.csv")))
                {
                    string type = string.Empty;
                    string status = "unsupported";
                    string fields = string.Empty;
                    string detail = string.Empty;
                    long? cursor = null;
                    try
                    {
                        byte[] raw = RawInventoryLootProjection.FromHex(row.RawHex);
                        if (row.N3Type == RawSpellListDecoder.Opcode)
                        {
                            type = "SpellListMessage";
                            fields = json.Serialize(RawSpellListDecoder.Decode(raw, out status, out detail));
                        }
                        else if (row.N3Type == RawQuestDecoder.Opcode)
                        {
                            type = "QuestFullUpdateMessage";
                            fields = json.Serialize(RawQuestDecoder.Decode(raw, out status, out detail));
                        }
                        else if (row.N3Type == (int)N3MessageType.FollowTarget && row.Direction == "IN"
                            && raw.Length > 29 && raw[29] == 2)
                        {
                            type = nameof(FollowTargetMessage);
                            fields = json.Serialize(DecodeFollowTarget(raw, out status, out detail));
                        }
                        else if (row.N3Type == (int)N3MessageType.GfxTrigger
                            && raw.Length >= 33 && new Reader(raw, "GfxTrigger").PeekInt32(29) == GfxTriggerMessage.TypeAtPosition)
                        {
                            type = nameof(GfxTriggerMessage);
                            fields = json.Serialize(DecodePositionTrigger(raw, out status, out detail));
                        }
                        else if (row.N3Type == RawSimpleCharFullUpdateDecoder.SimpleCharFullUpdateType)
                        {
                            type = "SimpleCharFullUpdateMessage";
                            var scfu = RawSimpleCharFullUpdateDecoder.DecodePacket(raw);
                            status = scfu.DecodeFullyConsumed ? "fully_consumed" : "partial";
                            if (!scfu.DecodeFullyConsumed)
                            {
                                detail = scfu.AmbiguousListOffset.HasValue
                                    ? "One count for two lists at packet offset " + scfu.AmbiguousListOffset
                                    : "Unconsumed bytes at packet offset "
                                        + (RawSimpleCharFullUpdateDecoder.N3BodyOffset + scfu.BytesConsumed);
                            }

                            // The full appearance projection is in scfu-appearance.csv.
                            fields = json.Serialize(new
                            {
                                Identity = scfu.Identity.ToString(), scfu.Name, scfu.Level, scfu.MonsterData,
                                scfu.PlayfieldId, scfu.Health, scfu.HealthDamage, scfu.CurrentHealth,
                                scfu.HealthFieldOffset, scfu.RunSpeedBase,
                                Owner = scfu.Owner.HasValue ? scfu.Owner.Value.ToString() : null,
                                AttackWeapons = RawScfuFormatting.FormatAttackWeapons(scfu.AttackWeapons),
                                ActiveNanos = scfu.ActiveNanos == null ? null : RawScfuFormatting.FormatActiveNanos(scfu.ActiveNanos),
                                scfu.AmbiguousListOffset, scfu.TextureListOffset, scfu.Flags2Offset,
                                RemainingHex = RawScfuFormatting.ToHex(scfu.UndecodedTail)
                            });
                        }
                        else if (row.N3Type != (int)N3MessageType.CorpseFullUpdate)
                        {
                            using (var input = new MemoryStream(raw, false))
                            {
                                Message message;
                                try
                                {
                                    message = serializer.Deserialize(input);
                                }
                                finally
                                {
                                    cursor = input.Position;
                                }
                                if (message != null)
                                {
                                    type = message.Body.GetType().Name;
                                    status = "partial";
                                    if (input.Position == input.Length)
                                    {
                                        using (var roundTrip = new MemoryStream())
                                        {
                                            serializer.Serialize(roundTrip, message);
                                            int mismatch = FirstDifference(raw, roundTrip.ToArray(), row.Direction);
                                            if (mismatch == -1)
                                            {
                                                status = "fully_consumed";
                                                object projected = SelectEvidence(message.Body);
                                                if (projected != null)
                                                {
                                                    fields = json.Serialize(projected);
                                                }
                                            }
                                            else
                                            {
                                                detail = "Serialized frame differs at packet offset " + mismatch;
                                            }
                                        }
                                    }
                                    else
                                    {
                                        detail = "Unread at packet offset " + input.Position + ", length " + (input.Length - input.Position);
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception exception) when (!(exception is OutOfMemoryException))
                    {
                        status = "decode_error";
                        detail = exception.GetType().Name;
                        if (cursor.HasValue)
                        {
                            detail += " at stream position " + cursor.Value;
                        }
                        else if (row.N3Type == RawSimpleCharFullUpdateDecoder.SimpleCharFullUpdateType
                            || row.N3Type == (int)N3MessageType.GfxTrigger
                            || (type == nameof(FollowTargetMessage) && exception is InvalidDataException))
                        {
                            detail += " " + exception.Message;
                        }
                    }

                    int count;
                    counts.TryGetValue(status, out count);
                    counts[status] = count + 1;
                    writer.WriteLine(string.Join(",", Csv(row.CapturedUtc), Csv(row.Direction),
                        row.Sequence.ToString(CultureInfo.InvariantCulture), row.N3Type.ToString("X8"),
                        Csv(type), Csv(status), Csv(fields), Csv(detail)));
                }
            }

            if (File.Exists(output))
            {
                File.Replace(pending, output, null);
            }
            else
            {
                File.Move(pending, output);
            }

            foreach (var entry in counts)
            {
                Console.WriteLine(entry.Key + "=" + entry.Value.ToString(CultureInfo.InvariantCulture));
            }
            return 0;
        }

        internal static void ReadN3Header(Reader reader, uint opcode)
        {
            int length = reader.Remaining;
            reader.ReadUInt16("header");
            if (reader.ReadInt16("packet type") != (short)PacketType.N3Message)
            {
                throw new InvalidDataException("Expected an N3 frame at offset 2.");
            }

            reader.ReadUInt16("header");
            if (reader.ReadUInt16("frame length") != length)
            {
                throw new InvalidDataException("Frame length mismatch at offset 6.");
            }

            reader.ReadBytes(8, "routing");
            if (reader.ReadUInt32("opcode") != opcode)
            {
                throw new InvalidDataException("Wrong N3 opcode at offset 16.");
            }
        }

        // FollowTargetIIR type 2 reads a count after the leading vector, even for a
        // zero-length path. The runtime position and stop forms describe only a
        // subset of these frames. Movement mode alone does not determine the count.
        internal static object DecodeFollowTarget(byte[] raw, out string status, out string detail)
        {
            var reader = new Reader(raw, "FollowTarget");
            ReadN3Header(reader, (uint)N3MessageType.FollowTarget);
            var identity = new { Type = reader.ReadInt32("type"), Instance = reader.ReadInt32("instance") };
            byte unknown = reader.ReadByte("unknown");
            byte infoType = reader.ReadByte("follow type");
            if (infoType != 2)
            {
                throw new InvalidDataException("Expected follow type 2 at offset 29.");
            }

            byte mode = reader.ReadByte("move mode");
            var target = new { Type = reader.ReadInt32("target type"), Instance = reader.ReadInt32("target instance") };
            float scalar = ReadFollowFloat(reader, "unknown float");
            var coordinates = ReadFollowVector(reader);
            byte count = reader.ReadByte("coordinate count");
            // The native reader has 30 vector slots. Reject oversized and short
            // records before reading any of the path.
            if (count > 30 || reader.Remaining < count * 12)
            {
                throw new InvalidDataException("Invalid FollowTarget coordinate count at offset 55.");
            }

            var path = new object[count];
            for (int i = 0; i < count; i++)
            {
                path[i] = ReadFollowVector(reader);
            }

            int end = reader.Position;
            status = reader.Remaining == 0 ? "fully_consumed" : "partial";
            detail = reader.Remaining == 0 ? string.Empty : "Unparsed FollowTarget bytes at offset " + end;
            return new
            {
                Identity = identity, Unknown = unknown, FollowInfoType = infoType, MoveMode = mode,
                Target = target, UnknownFloat = scalar, Coordinates = coordinates, CoordinateCount = count,
                Path = path, Consumed = end, RemainingHex = RawScfuFormatting.ToHex(reader.ReadRemaining())
            };
        }

        private static object ReadFollowVector(Reader reader)
        {
            return new { X = ReadFollowFloat(reader, "X"), Y = ReadFollowFloat(reader, "Y"), Z = ReadFollowFloat(reader, "Z") };
        }

        private static float ReadFollowFloat(Reader reader, string field)
        {
            float value = reader.ReadSingle(field);
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                throw new InvalidDataException("Non-finite FollowTarget " + field + " at offset " + (reader.Position - 4));
            }

            return value;
        }

        // The conditional member deserializer fails at the position field for
        // type 1. This form has no target. Keep the raw float bits as evidence.
        internal static object DecodePositionTrigger(byte[] raw, out string status, out string detail)
        {
            var reader = new Reader(raw, "GfxTrigger");
            ReadN3Header(reader, (uint)N3MessageType.GfxTrigger);
            var identity = new { Type = reader.ReadInt32("type"), Instance = reader.ReadInt32("instance") };
            byte unknown = reader.ReadByte("unknown");
            int type = reader.ReadInt32("trigger type");
            if (type != GfxTriggerMessage.TypeAtPosition)
            {
                throw new InvalidDataException("Expected position trigger at offset 29.");
            }

            int gfxId = reader.ReadInt32("gfx id");
            var position = new { X = reader.ReadSingle("X"), Y = reader.ReadSingle("Y"), Z = reader.ReadSingle("Z") };
            int end = reader.Position;
            status = reader.Remaining == 0 ? "fully_consumed" : "partial";
            detail = reader.Remaining == 0 ? string.Empty : "Unparsed position trigger bytes at offset " + end;
            return new
            {
                Identity = identity, Unknown = unknown, Type = type, GfxId = gfxId, Position = position,
                PositionHex = BitConverter.ToString(raw, end - 12, 12).Replace("-", string.Empty),
                Consumed = end, RemainingHex = RawScfuFormatting.ToHex(reader.ReadRemaining())
            };
        }

        private static int FirstDifference(byte[] raw, byte[] encoded, string direction)
        {
            if (raw.Length < 8)
            {
                return 0;
            }

            // AOSharp's outbound pre-send callback may have a zero frame length.
            // The serializer populates it, while all other bytes must round-trip.
            bool beforeSend = direction == "OUT" && raw[6] == 0 && raw[7] == 0;
            for (int index = 0; index < Math.Min(raw.Length, encoded.Length); index++)
            {
                if (raw[index] != encoded[index] && !(beforeSend && (index == 6 || index == 7)))
                {
                    return index;
                }
            }
            return raw.Length == encoded.Length ? -1 : Math.Min(raw.Length, encoded.Length);
        }

        private static object SelectEvidence(MessageBody body)
        {
            if (body is AttackMessage attack)
            {
                return new { attack.Identity, attack.Target, attack.Action };
            }
            if (body is AttackInfoMessage hit)
            {
                return new { hit.Identity, hit.Target, hit.Unknown1, hit.Unknown2, hit.Unknown3, hit.Unknown4, hit.Unknown5, hit.Unknown6 };
            }
            if (body is SpecialAttackInfo special)
            {
                return new { special.Identity, special.Target, special.Unknown1, special.Unknown2, special.Unknown3, special.Unknown4, special.Unknown5 };
            }
            if (body is CastNanoSpellMessage nano)
            {
                return new { nano.Identity, nano.NanoId, nano.Caster, nano.Target, nano.Unknown1 };
            }
            if (body is CharacterActionMessage action)
            {
                return new { action.Identity, action.Action, action.Target, action.Parameter1, action.Parameter2 };
            }
            if (body is StatMessage stat)
            {
                return new { stat.Identity, stat.Stats };
            }
            if (body is N3TeleportMessage teleport)
            {
                return new { teleport.Identity, teleport.Destination, teleport.Playfield, teleport.ChangePlayfield, teleport.Playfield2 };
            }
            return null;
        }

        private static string Csv(string value)
        {
            return RawInventoryLootProjection.Csv(value);
        }
    }
}
