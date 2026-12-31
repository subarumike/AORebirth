namespace ZoneEngine_New.Core.Playfield
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    using AODB.Common.RDBObjects;
    using AORebirth.World.Contracts;
    using SmokeLounge.AOtomation.Messaging.GameData;
    using ZoneEngine_New.Core.GameData;

    /// <summary>
    /// Optional, instance-local occupancy supplied by the GameData override owner.
    /// A land controller or a static model alone establishes no occupied houses.
    /// </summary>
    internal static class CityHouseSnapshot
    {
        private const int RowBytes = 25;
        private const int MaxRows = (short.MaxValue - sizeof(uint)) / RowBytes;

        private sealed record Roster(int Version, int PlayfieldId, int ResourceId, House[] Houses,
            int OwnerOrganizationId = 0);

        internal sealed record Admission(int Instance, int Resource, int OwnerOrganization, byte[] Houses, byte[] Generator)
        {
            public bool Allows(Data.OrganizationRecord? organization)
                => organization is { Id: > 0 } && organization.Id == OwnerOrganization && organization.CityId == Instance;
        }

        // A city is an existing, independently provisioned instance. Its organization must
        // name it in the DAO too. Never create a city for a visitor or treat the model as one.
        internal static bool IsCandidate(int instance)
            => instance > ushort.MaxValue && instance != ZoneEngine.Core.Missions.GeneratedMissionIdentitySpace.LegacySharedPlayfield2
                && instance is not (>= ZoneEngine.Core.Missions.GeneratedMissionIdentitySpace.MinimumLivePlayfield2
                    and <= ZoneEngine.Core.Missions.GeneratedMissionIdentitySpace.MaximumLivePlayfield2)
                && !Quests.Dungeons.QuestDungeonIds.IsDungeonPlayfield(instance)
                && !ProxyPlayfieldIds.IsProxy(instance) && !RaidPlayfieldIds.TryGetResource(instance, out _);

        // A missing roster must never turn the organization's saved private
        // destination into an ordinary, unowned playfield after a restart.
        internal static bool Allows(int instance, Admission? city, Data.OrganizationRecord? organization)
            => city == null ? organization?.CityId != instance || !IsCandidate(instance)
                : city.Instance == instance && city.Allows(organization);

        internal static Admission? Find(int instance, IGameData data)
        {
            if (!IsCandidate(instance)
                || GameDataContentProvider.Runtime.ReadCityHouses(instance) is not { } bytes)
                return null;
            using var input = new MemoryStream(bytes, writable: false);
            return ReadAdmission(input, instance, data);
        }

        internal static Admission? ReadAdmission(Stream input, int instance, IGameData data)
        {
            Roster roster = JsonSerializer.Deserialize<Roster>(input, Options)
                ?? throw new InvalidDataException("Missing city instance roster.");
            if (roster.Version == 1 && roster.OwnerOrganizationId == 0)
                return null;
            if (roster.Version != 2 || roster.PlayfieldId != instance || !IsCandidate(instance)
                || roster.OwnerOrganizationId <= 0 || roster.ResourceId is <= 0 or > ushort.MaxValue
                || data.GetPlayfieldMetaData(instance) != null
                || data.GetPlayfieldMetaData(roster.ResourceId)?.DestinationLineClearances == null)
                throw new InvalidDataException("Invalid private city instance or resource.");
            var placements = data.GetPlayfieldGeometry(roster.ResourceId).Dynels?.Dynels;
            if (placements is not { Count: 3 } || placements.Any(d => d.IdentityInstance == 0)
                || !placements.Select(d => d.IdentityType).ToHashSet().SetEquals(
                    [(int)IdentityType.CityController, (int)IdentityType.Terminal, (int)IdentityType.Door]))
                throw new InvalidDataException("Unsupported city generator layout.");

            // One single-entry range per authored type in placement order. Publish actual
            // server identities, scoped to the generated playfield, never recorded wire IDs.
            byte[] generator = new byte[20 + 20 * placements.Count];
            int offset = 0;
            void Word(int value)
            {
                BinaryPrimitives.WriteInt32BigEndian(generator.AsSpan(offset), value);
                offset += sizeof(int);
            }

            Word((int)IdentityType.PrivatePlayfieldGenerator);
            Word(1);
            Word(1);
            Word(1);
            Word(placements.Count);
            for (int i = 0; i < placements.Count; i++)
            {
                Word(placements[i].IdentityType);
                Word(1);
                Word(i);
                Word(1);
                Word(placements[i].IdentityInstance);
            }

            return new(instance, roster.ResourceId, roster.OwnerOrganizationId, EncodeRows(roster.Houses, placements), generator);
        }
        private sealed record House(
            int ControllerType, uint ControllerInstance, int ControllerTemplate, int TemplateType, int TemplateInstance,
            float X, float Y, float Z, int Degrees, bool Demolishing);

        private static readonly JsonSerializerOptions Options = new()
        {
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };

        public static byte[] Load(Playfield playfield)
        {
            if (playfield.City is { } city)
                return city.Houses;
            int instance = playfield.Identity.Instance;
            if (GameDataContentProvider.Runtime.ReadCityHouses(instance) is not { } bytes)
                return [];

            using var source = new MemoryStream(bytes, writable: false);
            return Encode(source, instance, playfield.ResourceId, playfield.Geometry.Dynels?.Dynels);
        }

        internal static byte[] Encode(Stream source, int instance, int resource, List<PlayfieldDynel>? dynels)
        {
            Roster? roster = JsonSerializer.Deserialize<Roster>(source, Options);
            if (roster == null || roster.Version != 1 || roster.OwnerOrganizationId != 0 || roster.PlayfieldId != instance
                || roster.ResourceId != resource || roster.Houses.Length > MaxRows)
                throw new InvalidDataException("Invalid city roster version, playfield, resource or size.");
            return EncodeRows(roster.Houses, dynels);
        }

        static byte[] EncodeRows(House[] houses, List<PlayfieldDynel>? dynels)
        {
            if (houses == null || houses.Length > MaxRows)
                throw new InvalidDataException("Invalid city roster size.");
            if (houses.Length == 0)
                return [];

            // PlayfieldAllCities owns the outer u16 byte length. The original city receiver
            // reads a big-endian count and the same house fields as transport selector 2.
            byte[] payload = new byte[sizeof(uint) + houses.Length * RowBytes];
            BinaryPrimitives.WriteUInt32BigEndian(payload, (uint)houses.Length);
            Span<byte> row = payload.AsSpan(sizeof(uint));
            var origins = new HashSet<(float, float)>();
            foreach (House h in houses)
            {
                if (h == null || h.ControllerType != (int)IdentityType.CityController
                    || h.ControllerInstance == 0 || h.ControllerTemplate <= 0
                    || dynels == null || !dynels.Any(d => d.IdentityType == h.ControllerType
                        && unchecked((uint)d.IdentityInstance) == h.ControllerInstance && d.TemplateId == h.ControllerTemplate))
                    throw new InvalidDataException("City controller absent from this playfield.");
                if (h.TemplateType != 1000040 || h.TemplateInstance <= 0
                    || !float.IsFinite(h.X) || !float.IsFinite(h.Y) || !float.IsFinite(h.Z)
                    || h.Degrees is not (0 or 90 or 180 or 270)
                    || !origins.Add((MathF.Floor(h.X / 4), MathF.Floor(h.Z / 4))))
                    throw new InvalidDataException("Invalid city house template, pose or duplicate tile.");

                BinaryPrimitives.WriteSingleBigEndian(row, h.X);
                BinaryPrimitives.WriteSingleBigEndian(row[4..], h.Y);
                BinaryPrimitives.WriteSingleBigEndian(row[8..], h.Z);
                BinaryPrimitives.WriteInt32BigEndian(row[12..], h.Degrees);
                row[16] = h.Demolishing ? (byte)1 : (byte)0;
                BinaryPrimitives.WriteInt32BigEndian(row[17..], h.TemplateType);
                BinaryPrimitives.WriteInt32BigEndian(row[21..], h.TemplateInstance);
                row = row[RowBytes..];
            }
            return payload;
        }
    }
}
