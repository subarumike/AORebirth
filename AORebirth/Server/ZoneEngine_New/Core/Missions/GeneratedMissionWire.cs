namespace ZoneEngine_New.Core.Missions;

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using AORebirth.Interfaces.Persistence.Missions;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Serialization;
using WireReader = SmokeLounge.AOtomation.Messaging.Serialization.StreamReader;
using WireWriter = SmokeLounge.AOtomation.Messaging.Serialization.StreamWriter;

// Original QuestAlternative selector at AoMember(9), raw N3 packet byte 41.
internal enum GeneratedMissionMode : byte
{
    Solo = 1,
    Team = 2
}

/// <summary>Codec for server-generated offers frozen by the DAO. Never constructs game content.</summary>
internal static class GeneratedMissionWire
{
    // Existing server-generated solo packets use the historical evidence cohort's selector.
    const byte HistoricalSoloResponse = 3;

    static readonly SerializerResolver Resolver = new SerializerResolverBuilder<MessageBody>().Build();
    internal static QuestAlternativeMessage Read(byte[] body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (body.Length == 0) throw new ArgumentException("A frozen mission packet is required.", nameof(body));
        using var stream = new MemoryStream(body, writable: false);
        using var reader = new WireReader(stream);
        var response = (QuestAlternativeMessage)Resolver.GetSerializer(typeof(QuestAlternativeMessage)).Deserialize(reader, new SerializationContext(Resolver));
        // The AO string reader drops terminators; QuestInfo's serializer writes its string literally.
        foreach (var offer in response.QuestInfos ?? [])
            if (offer?.Info is { } text && !text.EndsWith('\0')) offer.Info = text + '\0';
        return response;
    }
    internal static byte[] Write(QuestAlternativeMessage message)
    {
        using var stream = new MemoryStream();
        using var writer = new WireWriter(stream);
        Resolver.GetSerializer(typeof(QuestAlternativeMessage)).Serialize(writer, new SerializationContext(Resolver), message);
        return stream.ToArray();
    }
    // OriginatorType on the individual/team terminal pairs is 1/2 (generic),
    // 3/4 (Omni) and 5/6 (Clan). Only accept a faction selector from that
    // terminal. Keep the downstream roll, offer and persistence modes canonical.
    internal static bool TryNormalizeTerminalRequest(QuestAlternativeMessage request, int originatorType,
        out GeneratedMissionMode mode)
    {
        if (TryReadRequestMode(request, out mode))
            return true;
        if (request.Unknown5 != originatorType || originatorType is < 3 or > 6)
            return false;

        mode = originatorType is 3 or 5 ? GeneratedMissionMode.Solo : GeneratedMissionMode.Team;
        request.Unknown5 = (byte)mode;
        return true;
    }

    internal static bool TryReadRequestMode(QuestAlternativeMessage request, out GeneratedMissionMode mode)
    {
        // Keep compatibility with callers that left this field at its former default.
        mode = request.Unknown5 == 0 ? GeneratedMissionMode.Solo : (GeneratedMissionMode)request.Unknown5;
        return mode is GeneratedMissionMode.Solo or GeneratedMissionMode.Team;
    }

    internal static bool TryReadResponseMode(QuestAlternativeMessage response, out GeneratedMissionMode mode)
    {
        mode = response.Unknown5 == HistoricalSoloResponse ? GeneratedMissionMode.Solo : (GeneratedMissionMode)response.Unknown5;
        var offers = response.QuestInfos;
        if (mode is not (GeneratedMissionMode.Solo or GeneratedMissionMode.Team)
            || offers is not { Length: MissionOfferCatalog.OfferCount })
            return false;

        bool team = mode == GeneratedMissionMode.Team;
        return offers.All(offer => offer != null && ((offer.Unknown4 & QuestInfo.TeamMissionFlag) != 0) == team);
    }

    internal static bool TryReadOfferMode(GeneratedMissionOffer offer, out GeneratedMissionMode mode)
        => TryReadFrozenOffer(offer, out mode, out _);

    internal static bool TryReadTeamRewardChoices(GeneratedMissionOffer offer, out QuestItemShort[] choices)
    {
        choices = [];
        if (!TryReadFrozenOffer(offer, out var mode, out var frozen) || mode != GeneratedMissionMode.Team
            || frozen.ItemRewards is not { Length: >= 2 }
            || frozen.ItemRewards.Any(item => item.LowId <= 0 || item.HighId <= 0 || item.Quality is < 1 or > 300))
            return false;

        choices = frozen.ItemRewards;
        return true;
    }

    private static bool TryReadFrozenOffer(GeneratedMissionOffer offer, out GeneratedMissionMode mode, out QuestInfo frozen)
    {
        mode = default;
        frozen = null!;
        if (offer.FrozenWireBody is not { Length: > 0 } body
            || !string.Equals(offer.FrozenWireSha256, Convert.ToHexStringLower(SHA256.HashData(body)), StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            var response = Read(body);
            if (response.N3MessageType != N3MessageType.QuestAlternative || !TryReadResponseMode(response, out mode)
                || response.Identity.Type != IdentityType.CanbeAffected || response.Identity.Instance != offer.OwnerId
                || (uint)offer.OfferIndex >= (uint)response.QuestInfos.Length)
                return false;

            var entry = response.QuestInfos[offer.OfferIndex];
            if (entry.QuestIdentity.Type != IdentityType.Mission || (int)entry.QuestIdentity.Type != offer.OfferType
                || entry.QuestIdentity.Instance != offer.OfferInstance)
                return false;

            frozen = entry;
            return true;
        }
        catch (Exception error) when (error is IOException or ArgumentException or OverflowException)
        {
            return false;
        }
    }

    /// <summary>The client's now: the server seconds its last GameTime carried plus the real seconds since.</summary>
    internal static int ClientClock(ZoneEngine_New.Core.Network.IGameTimeSession clock, DateTime now)
        => checked(clock.GameTimeServerSeconds + (int)Math.Max(0, (now - (clock.GameTimeSynchronizedAtUtc ?? now)).TotalSeconds));
    internal static int ClientExpiry(ZoneEngine_New.Core.Network.IGameTimeSession clock, DateTime now, DateTime expires)
        => expires <= now ? 0 : checked(ClientClock(clock, now) + (int)Math.Ceiling((expires - now).TotalSeconds));
    internal static string ExpiryField(int value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(int)];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return System.Text.Encoding.Latin1.GetString(bytes);
    }
}
