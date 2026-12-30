namespace AOSharpCaptureAnalyzer
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Web.Script.Serialization;

    internal static partial class RawQuestDecoder
    {
        internal static void RunSelfTest()
        {
            // Construct independent, synthetic v15 records. A per-entry trailer shifts the
            // second mission identity and a missing list trailer truncates the frame.
            var bytes = new List<byte>(new byte[16]);
            void Word(int value)
            {
                bytes.Add((byte)(value >> 24));
                bytes.Add((byte)(value >> 16));
                bytes.Add((byte)(value >> 8));
                bytes.Add((byte)value);
            }

            void Entry(int id, bool populated)
            {
                Word(56003); Word(id); Word(15); Word(0); Word(0); Word(2);
                bytes.AddRange(new byte[] { 65, 0 });
                Word(2); bytes.AddRange(new byte[] { 66, 0 });
                Word(0); Word(0); Word(6); Word(100); Word(0); Word(123); Word(0); Word(0);
                Word(populated ? 2018 : 1009);
                if (populated)
                {
                    Word(101); Word(102); Word(3); Word(0);
                }

                bytes.AddRange(new byte[56]);
                Word(populated ? 2018 : 1009);
                if (populated)
                {
                    Word(24); Word(70099); Word(11); bytes.AddRange(new byte[124]);
                }

                Word(1009); Word(0); Word(0); Word(populated ? 1 : 0);
                if (populated)
                {
                    Word(50000); Word(42); bytes.AddRange(new byte[] { 67, 0 });
                }

                Word(0); Word(1009);
                Word(0); Word(id + 20); bytes.AddRange(new byte[16]);
                Word(0); Word(0); Word(1009);
            }

            Dictionary<string, object> Check(string expected)
            {
                bytes[6] = (byte)(bytes.Count >> 8);
                bytes[7] = (byte)bytes.Count;
                object result = Decode(bytes.ToArray(), out string actual, out string detail);
                if (actual != expected)
                {
                    throw new InvalidDataException("QuestFullUpdate expected " + expected + ", got " + actual + ". " + detail);
                }

                var serializer = new JavaScriptSerializer();
                return (Dictionary<string, object>)serializer.DeserializeObject(serializer.Serialize(result));
            }

            bytes[3] = 10;
            Word(0x465A4061); Word(50000); Word(42); bytes.Add(1);
            Word(2018); Entry(71, false);
            int split = bytes.Count;
            bytes.Add(1);
            bytes[3] = 11;
            Check("decode_error");
            bytes[3] = 10;
            var single = Check("fully_consumed");
            if ((int)single["Trailer"] != 1 || (int)single["TrailerOffset"] != split)
            {
                throw new InvalidDataException("Single journal trailer lost.");
            }

            bytes.RemoveAt(split);
            bytes[31] = 0x0B; bytes[32] = 0xD3; // 3027 = (2 + 1) * 1009
            Entry(72, true); bytes.Add(0);
            var journal = Check("fully_consumed");
            var quests = (IList)journal["Quests"];
            var first = (IDictionary)quests[0];
            var second = (IDictionary)quests[1];
            var action = (IDictionary)((IList)second["QuestActions"])[0];
            var reward = (IDictionary)((IList)second["MissionItemData"])[0];
            if (quests.Count != 2 || (int)first["EndOffset"] != split || (int)second["Offset"] != split
                || (int)((IDictionary)first["QuestId"])["Instance"] != 71
                || (int)((IDictionary)second["QuestId"])["Instance"] != 72
                || (int)((IDictionary)action["Action"])["Instance"] != 11
                || (int)second["Unknown24"] != 92 || (int)reward["Ql"] != 3
                || (string)((IDictionary)((IList)second["CharacterInfos"])[0])["Name"] != "C"
                || (int)journal["ConsumedBytes"] != bytes.Count)
            {
                throw new InvalidDataException("Quest order, objective, state or reward changed.");
            }

            bytes.Add(0xAB);
            if ((string)Check("partial")["RemainingHex"] != "AB")
            {
                throw new InvalidDataException("Unrecognized journal tail lost.");
            }

            bytes.RemoveAt(bytes.Count - 1);
            bytes[split + 11] = 16;
            Check("partial");
            bytes[split + 11] = 15;
            bytes.Insert(split, 0);
            Check("decode_error");
            bytes.RemoveAt(split);
            bytes[32]++;
            Check("decode_error");
            bytes[32]--;
            int nested = (int)second["QuestActionsOffset"];
            bytes[nested] = 0x7F;
            Check("decode_error");
            bytes[nested] = 0;
            bytes.RemoveAt(bytes.Count - 1);
            Check("decode_error");
            bytes.RemoveRange(split + 50, bytes.Count - split - 50);
            Check("decode_error");
        }
    }
}
