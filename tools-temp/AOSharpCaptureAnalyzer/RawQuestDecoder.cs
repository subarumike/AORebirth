namespace AOSharpCaptureAnalyzer
{
    using System;
    using System.IO;
    using System.Text;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages;
    using Reader = AORebirth.CaptureProtocol.RawSimpleCharFullUpdateDecoder.BigEndianReader;

    /// <summary>Offline QuestFullUpdate, with byte positions relative to the start of the frame.</summary>
    internal static partial class RawQuestDecoder
    {
        internal const uint Opcode = (uint)N3MessageType.QuestFullUpdate;
        private const int ArrayScale = 0x3F1;
        private const int ActionSize = 136;

        // Preserve every recorded byte, even where the original text code page is unknown.
        private static readonly Encoding Text = Encoding.GetEncoding(28591);

        internal static object Decode(byte[] raw, out string status, out string detail)
        {
            var reader = new Reader(raw, "QuestFullUpdate");
            try
            {
                TypedPacketProjection.ReadN3Header(reader, Opcode);
                Identity identity = ReadIdentity(reader);
                byte unknown = reader.ReadByte("Unknown");
                // The minimum includes the two empty strings, all fixed fields and empty array counts.
                object[] quests = ReadArray(reader, "Quests", 186, ReadQuest);

                // QuestFullUpdateIIR_t +0x28 (Gamecode FUN_100acd41) belongs to the list.
                // See Quest.Unknown28 and the accepted grammar in trap_mission_context.py.
                int trailerOffset = reader.Position;
                byte trailer = reader.ReadByte("quest list trailer");
                status = reader.Remaining == 0 ? "fully_consumed" : "partial";
                detail = reader.Remaining == 0 ? string.Empty : "Unparsed quest bytes at frame offset " + reader.Position;
                return new
                {
                    Identity = identity,
                    Unknown = unknown,
                    QuestCount = quests.Length,
                    Quests = quests,
                    TrailerOffset = trailerOffset,
                    Trailer = trailer,
                    ConsumedBytes = reader.Position,
                    RemainingHex = reader.Remaining == 0 ? string.Empty : BitConverter.ToString(raw, reader.Position).Replace("-", string.Empty)
                };
            }
            catch (Exception error) when (error is InvalidDataException || error is NotSupportedException)
            {
                // No resynchronization on identity-like byte sequences and no incomplete quest publication.
                status = error is NotSupportedException ? "partial" : "decode_error";
                detail = error.Message + " Frame offset " + reader.Position + ".";
                return new { Offset = reader.Position, RawHex = BitConverter.ToString(raw).Replace("-", string.Empty) };
            }
        }

        private static object ReadQuest(Reader r)
        {
            int offset = r.Position;
            if (r.PeekInt32(0) != (int)IdentityType.Mission)
            {
                throw new InvalidDataException("Expected a quest identity.");
            }

            Identity id = ReadIdentity(r);
            if (r.PeekInt32(0) != 15)
            {
                throw new NotSupportedException("Unsupported Quest_t version.");
            }

            int version = r.ReadInt32("Version");
            int unknown2 = r.ReadInt32("Unknown2");
            int unknown3 = r.ReadInt32("Unknown3");
            int flags = r.ReadInt32("Flags");
            string title = CString(r);
            int descriptionLength = r.ReadInt32("LongInfo length");
            if (descriptionLength < 1 || descriptionLength > r.Remaining || r.PeekByte(descriptionLength - 1) != 0)
            {
                throw new InvalidDataException("Invalid LongInfo length or missing terminator.");
            }

            string description = Text.GetString(r.ReadBytes(descriptionLength, "LongInfo"), 0, descriptionLength - 1);
            int rewardOffset = r.Position;
            Identity rewardId = ReadIdentity(r);
            if (r.PeekInt32(0) != 6)
            {
                throw new NotSupportedException("Unsupported RewardBox_t version.");
            }

            int rewardVersion = r.ReadInt32("RewardDescriptorVersion");
            int cash = r.ReadInt32("CashReward");
            int unknown7 = r.ReadInt32("Unknown7");
            int xp = r.ReadInt32("ExperienceReward");
            int unknown9 = r.ReadInt32("Unknown9");
            int unknown10 = r.ReadInt32("Unknown10");
            var rewards = ReadArray(r, "MissionItemData", 16, item => new MissionItemReward
            {
                LowId = item.ReadInt32("LowId"),
                HighId = item.ReadInt32("HighId"),
                Ql = item.ReadInt32("Ql"),
                Unknown = item.ReadInt32("Unknown")
            });

            return new
            {
                Offset = offset,
                QuestId = id,
                Version = version,
                Unknown2 = unknown2,
                Unknown3 = unknown3,
                Flags = flags,
                ShortInfo = title,
                LongInfo = description,
                RewardOffset = rewardOffset,
                UnknownId1 = rewardId,
                RewardDescriptorVersion = rewardVersion,
                CashReward = cash,
                Unknown7 = unknown7,
                ExperienceReward = xp,
                Unknown9 = unknown9,
                Unknown10 = unknown10,
                MissionItemData = rewards,
                StateOffset = r.Position,
                Unknown11 = r.ReadInt32("Unknown11"),
                Unknown12 = r.ReadInt32("Unknown12"),
                Unknown13 = r.ReadInt32("Unknown13"),
                UnknownHash1 = Text.GetString(r.ReadBytes(4, "UnknownHash1")),
                Unknown14 = r.ReadInt32("Unknown14"),
                Unknown15 = r.ReadInt32("Unknown15"),
                Unknown16 = r.ReadInt32("Unknown16"),
                Unknown17 = r.ReadInt32("Unknown17"),
                Unknown18 = r.ReadInt32("Unknown18"),
                UnknownId2 = ReadIdentity(r),
                MissionIconId = r.ReadInt32("MissionIconId"),
                Unknown20 = r.ReadInt32("Unknown20"),
                Unknown21 = r.ReadInt32("Unknown21"),
                QuestActionsOffset = r.Position,
                QuestActions = ReadArray(r, "QuestActions", ActionSize, ReadAction),
                PlayerIds = ReadArray(r, "PlayerIds", 8, ReadIdentity),
                UnknownArray1 = ReadArray(r, "UnknownArray1", 4, item => item.ReadInt32("value"), false),
                UnknownArray2 = ReadArray(r, "UnknownArray2", 4, item => item.ReadInt32("value"), false),
                CharacterInfos = ReadArray(r, "CharacterInfos", 9, item => new CharacterInfo
                {
                    MissionIdentity = ReadIdentity(item),
                    Name = CString(item)
                }, false),
                Unknown22Offset = r.Position,
                Unknown22 = r.ReadInt32("Unknown22"),
                PlayerIds2 = ReadArray(r, "PlayerIds2", 8, ReadIdentity),
                Unknown23Offset = r.Position,
                Unknown23 = r.ReadInt32("Unknown23"),
                Unknown24 = r.ReadInt32("Unknown24"),
                UnknownId3 = ReadIdentity(r),
                Unknown25 = r.ReadInt32("Unknown25"),
                Unknown26 = r.ReadInt32("Unknown26"),
                QuestIdentities = ReadArray(r, "QuestIdentities", 12, item => new QuestIdentity
                {
                    Unknown1 = ReadIdentity(item),
                    Unknown2 = item.ReadInt32("Unknown2")
                }, false),
                Unknown27Offset = r.Position,
                Unknown27 = r.ReadInt32("Unknown27"),
                FactionInfos = ReadArray(r, "FactionInfos", 8, ReadIdentity),
                EndOffset = r.Position
            };
        }

        private static QuestActionInfo ReadAction(Reader r)
        {
            return new QuestActionInfo
            {
                Version = r.ReadInt32("Version"),
                Action = ReadIdentity(r),
                UnknownId1 = ReadIdentity(r),
                UnknownId2 = ReadIdentity(r),
                UnknownId3 = ReadIdentity(r),
                UnknownId4 = ReadIdentity(r),
                Unknown1 = r.ReadSingle("Unknown1"),
                Unknown2 = r.ReadSingle("Unknown2"),
                Unknown3 = r.ReadSingle("Unknown3"),
                Unknown4 = r.ReadSingle("Unknown4"),
                UnknownId5 = ReadIdentity(r),
                Unknown5 = r.ReadSingle("Unknown5"),
                Unknown6 = r.ReadSingle("Unknown6"),
                Unknown7 = r.ReadSingle("Unknown7"),
                Unknown8 = r.ReadSingle("Unknown8"),
                UnknownId6 = ReadIdentity(r),
                UnknownHash1 = Text.GetString(r.ReadBytes(4, "UnknownHash1")),
                Unknown9 = r.ReadInt32("Unknown9"),
                UnknownId7 = ReadIdentity(r),
                PlayfieldId = ReadIdentity(r),
                Unknown10 = r.ReadInt32("Unknown10"),
                Unknown11 = r.ReadInt32("Unknown11"),
                Position = new Vector3(r.ReadSingle("X"), r.ReadSingle("Y"), r.ReadSingle("Z"))
            };
        }

        private static Identity ReadIdentity(Reader r)
        {
            return new Identity { Type = (IdentityType)r.ReadInt32("Type"), Instance = r.ReadInt32("Instance") };
        }

        private static string CString(Reader r)
        {
            int length = 0;
            while (r.PeekByte(length) != 0)
            {
                length++;
            }

            return Text.GetString(r.ReadBytes(length + 1, "CString"), 0, length);
        }

        private static T[] ReadArray<T>(Reader r, string field, int minimumSize, Func<Reader, T> read, bool scaled = true)
        {
            int count = r.PeekInt32(0);
            if (scaled)
            {
                if (count < ArrayScale || count % ArrayScale != 0)
                {
                    throw new InvalidDataException("Noncanonical scaled count for " + field + ".");
                }

                count = count / ArrayScale - 1;
            }

            if (count < 0 || count > (r.Remaining - 4) / minimumSize)
            {
                throw new InvalidDataException("Out of bounds count for " + field + ".");
            }

            r.ReadInt32(field);
            var result = new T[count];
            for (int i = 0; i < count; i++)
            {
                result[i] = read(r);
            }

            return result;
        }
    }
}
