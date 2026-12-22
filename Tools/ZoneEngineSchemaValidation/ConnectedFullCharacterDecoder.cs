using System.Reflection;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Serialization;
using SmokeLounge.AOtomation.Messaging.Serialization.MappingAttributes;
using WireReader = SmokeLounge.AOtomation.Messaging.Serialization.StreamReader;

sealed class ConnectedFullCharacterDecoder
{
    const int FrameHeaderBytes = 16;
    const int TeamFlags = 1;
    const int RaidFlags = 3;
    const int RosterCountUnit = 0x3F1;
    const int MaxGroupMembers = 6;
    const int RaidGroupCount = 6;

    static readonly PropertyMetaData[] Envelope = Members(typeof(N3Message));
    static readonly PropertyMetaData[] Fields = Members(typeof(FullCharacterMessage));
    readonly Lazy<SerializerResolver> resolver = new(() => new SerializerResolverBuilder<MessageBody>().Build());

    public FullCharacterMessage Decode(MemoryStream frame, byte[] bytes)
    {
        var reader = new WireReader(frame) { Position = FrameHeaderBytes };
        var context = new SerializationContext(resolver.Value);
        var message = new FullCharacterMessage();
        foreach (var member in Envelope) ReadMember(member);
        foreach (var member in Fields)
        {
            if (member.Property.Name == nameof(FullCharacterMessage.TeamData))
            {
                int start = checked((int)reader.Position);
                ReadTeam(reader, message.Unknown10);
                message.TeamData = bytes[start..checked((int)reader.Position)];
            }
            else
                ReadMember(member);
        }
        if (reader.Remaining != 0)
            throw new InvalidDataException("Extra data after FullCharacter.");
        return message;

        void ReadMember(PropertyMetaData member)
        {
            var data = resolver.Value.GetSerializer(member.Type).Deserialize(reader, context, member);
            member.Property.SetValue(message, member.Type.IsEnum ? Enum.ToObject(member.Type, data) : data);
        }
    }

    static PropertyMetaData[] Members(Type type) => type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
        .Select(property => (Property: property, Member: property.GetCustomAttribute<AoMemberAttribute>()))
        .Where(entry => entry.Member != null && entry.Property.CanWrite)
        .OrderBy(entry => entry.Member!.Order)
        .Select(entry => new PropertyMetaData(entry.Property, entry.Member!, null, []))
        .ToArray();

    static void ReadTeam(WireReader reader, int flags)
    {
        if (flags == 0) return;
        if (flags is not (TeamFlags or RaidFlags))
            throw new InvalidDataException($"Unsupported FullCharacter team flags {flags}.");

        // TeamService.FullCharacter writes an unprefixed leader and either one team list or six raid lists.
        reader.ReadIdentity();
        if (flags == RaidFlags)
        {
            int group = reader.ReadInt32();
            if (group is < 0 or >= RaidGroupCount)
                throw new InvalidDataException($"Invalid FullCharacter raid group {group}.");
        }
        int lists = flags == TeamFlags ? 1 : RaidGroupCount;
        for (int list = 0; list < lists; list++)
        {
            int encoded = reader.ReadInt32();
            int count = encoded / RosterCountUnit - 1;
            if (encoded % RosterCountUnit != 0 || count is < 0 or > MaxGroupMembers)
                throw new InvalidDataException($"Invalid FullCharacter roster count {encoded}.");
            for (int row = 0; row < count; row++)
            {
                if (reader.ReadIdentity().Type != IdentityType.CanbeAffected)
                    throw new InvalidDataException("Invalid FullCharacter roster member identity.");
                int nameLength = reader.ReadInt16();
                if (nameLength <= 0) throw new InvalidDataException("Missing FullCharacter roster member name.");
                reader.ReadBytes(reader.CheckElementCount(nameLength));
                reader.ReadInt32(); // Organization
                reader.ReadByte();  // Side
                reader.ReadInt16(); // Level
                reader.ReadInt16(); // Profession
            }
        }
    }
}
