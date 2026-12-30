using System.Buffers.Binary;
using System.Text;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.GameData;

/// <summary>Validates the native, unframed v26 raid roster against the decoded FullCharacter message.</summary>
sealed class ConnectedFullCharacterRaid(Identity leader, int subgroup, IReadOnlyList<(int Character, string Name, int Group)> members,
    bool allowNoRaid = false, int memberLevel = 60, IReadOnlyDictionary<int, int>? levels = null)
{
    const int CountUnit = 0x3F1;
    const int TransportHeaderSize = 16;
    const int NativeMessageHeaderSize = 13;
    const int RaidSubgroupCount = 6;

    public void Verify(byte[] original, FullCharacterMessage message)
    {
        // Follow FullCharacterMessage's v26 prefix fields. Private bytes never enter stdout or a separate raw capture.
        var reader = new FrameCursor(original, TransportHeaderSize + NativeMessageHeaderSize);
        Require(reader.Int32() == 26, "version");
        reader.SkipEncodedArray(32); // InventorySlot
        reader.SkipEncodedArray(4);  // UploadedNanoIds
        reader.SkipEncodedArray(3);  // FullCharacterSub
        for (int block = 0; block < 3; block++)
        {
            reader.Skip(4); // Block discriminator, then the int-counted FullCharacterSub2 array.
            reader.SkipElements(reader.Int32(), 20);
        }
        reader.SkipEncodedArray(8); // Stats1
        reader.SkipEncodedArray(8); // Stats2
        reader.SkipEncodedArray(2); // Stats3
        reader.SkipEncodedArray(3); // Stats4
        reader.Skip(4); // Unknown9 precedes the team flags.
        int flags = reader.Int32();
        if (allowNoRaid && flags == 0)
        {
            Require(message.Unknown10 == 0 && message.TeamData.Length == 0, "no-raid");
            return;
        }
        Require(flags == 3, "flags");
        int rosterStart = reader.Position;
        Require(reader.Identity() == leader, "leader");
        Require(reader.Int32() == subgroup, "subgroup");
        for (int group = 0; group < RaidSubgroupCount; group++)
        {
            var expected = members.Where(member => member.Group == group).ToDictionary(member => member.Character);
            int count = reader.EncodedCount();
            Require(count == expected.Count, "member-count");
            for (int index = 0; index < count; index++)
            {
                Identity identity = reader.Identity();
                Require(identity.Type == IdentityType.CanbeAffected, "member-identity-type");
                Require(expected.Remove(identity.Instance, out var member), "member-identity");
                Require(reader.Name() == member.Name, "member-name");
                Require(reader.Int32() == 0 && reader.Byte() == 0, "member-org-and-side");
                int level = levels?.GetValueOrDefault(identity.Instance, memberLevel) ?? memberLevel;
                Require(reader.Int16() == level && reader.Int16() == 1, "member-level-and-profession");
            }
        }
        int rosterEnd = reader.Position;
        Require(reader.EncodedCount() == 0 && reader.EncodedCount() == 0, "post-team-arrays");
        reader.SkipEncodedArray(16); // Four Int32 values per PerkMapEntry.
        Require(reader.Position == original.Length, "tail-length");

        Require(message is { MsgVersion: 26, Unknown10: 3 }
            && original.AsSpan(rosterStart, rosterEnd - rosterStart).SequenceEqual(message.TeamData),
            "tail-decode");
    }

    static void Require(bool ok, string field)
    {
        if (!ok)
            throw new FixtureFailure("portal-FullCharacter-raid-" + field);
    }

    sealed class FrameCursor(byte[] frame, int position)
    {
        public int Position { get; private set; } = position;

        public void Skip(int bytes) => Read(bytes);
        public int Int32() => BinaryPrimitives.ReadInt32BigEndian(Read(4));
        public short Int16() => BinaryPrimitives.ReadInt16BigEndian(Read(2));
        public byte Byte() => Read(1)[0];
        public string Name() => Encoding.Latin1.GetString(Read(Int16()));
        public Identity Identity() => new() { Type = (IdentityType)Int32(), Instance = Int32() };

        public int EncodedCount()
        {
            int value = Int32();
            Require(value >= CountUnit && value % CountUnit == 0, "array-count");
            return value / CountUnit - 1;
        }

        public void SkipEncodedArray(int itemWidth) => SkipElements(EncodedCount(), itemWidth);

        public void SkipElements(int count, int itemWidth)
        {
            Require(count >= 0 && count <= (frame.Length - Position) / itemWidth, "array-size");
            Skip(count * itemWidth);
        }

        ReadOnlySpan<byte> Read(int bytes)
        {
            Require(bytes >= 0 && bytes <= frame.Length - Position, "framing");
            ReadOnlySpan<byte> segment = frame.AsSpan(Position, bytes);
            Position += bytes;
            return segment;
        }
    }
}
