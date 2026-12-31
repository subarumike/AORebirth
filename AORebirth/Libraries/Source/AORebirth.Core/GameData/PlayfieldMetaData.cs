namespace AORebirth.Core.GameData
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
#if NETCOREAPP3_0_OR_GREATER
    using System.Text.Json.Serialization;
#endif

    /// <summary>
    /// Contract for GameData\Playfields\{id}\metadata.json, written by the RDB tilemap
    /// extractor and read by the zone runtime.
    /// Property declaration order defines the serialized field order and must not change.
    /// Instances are treated as read-only once loaded; setters exist for deserialization.
    /// </summary>
    public sealed class PlayfieldMetaData
    {
        public const int SupportedSchemaVersion = 1;

        /// <summary>Chunked ground format from the RDB tilemap extractor.</summary>
        public const string ChunkedGroundFormat = "CHGA";

        /// <summary>Embedded PNG ground format. Has no chunk grid.</summary>
        public const string EmbeddedGroundFormat = "GNDA";

        /// <summary>Outdoor locality cell size in world units (legacy AO CELL_SIZE).</summary>
        public const float CellSize = 40f;

        /// <summary>
        /// Legacy ground-tile world size used for outdoor cell counts
        /// (<c>(Width|Height) * 4 / CELL_SIZE</c>), independent of extracted <see cref="TileSize"/>.
        /// </summary>
        public const float GroundTileWorldSize = 4f;

        public int SchemaVersion { get; set; }

        public int RecordType { get; set; }

        public int TilemapResource { get; set; }

        public string RawRecordSha256 { get; set; }

        public int Width { get; set; }

        public int Height { get; set; }

        public float TileSize { get; set; }

        public float HeightScale { get; set; }

        public int? ChunkSize { get; set; }

        public int? GridWidth { get; set; }

        public int? BitsPerSample { get; set; }

        public string TilemapFormat { get; set; }

        public string HeightFormat { get; set; }

        public string HeightPixelsSha256 { get; set; }

        public string HeightImage { get; set; }

        public int[] TextureIds { get; set; }

        public int PlayfieldId { get; set; }

        public string PlayfieldName { get; set; }

        public int PlayfieldFormatVersion { get; set; }

        public int PlayfieldRecordVersion { get; set; }

        public bool IsIndoor { get; set; }

        public int ZoneSize { get; set; }

        public int ZoneCount { get; set; }

        public int UnknownV9A { get; set; }

        public int UnknownV9B { get; set; }

        public int PlayfieldTypeBits { get; set; }

        public int UnknownV9C { get; set; }

        public int UnknownV9D { get; set; }

        public byte[] ReservedV9 { get; set; }

        public int Unknown3 { get; set; }

        public int Unknown4 { get; set; }

#if NETCOREAPP3_0_OR_GREATER
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
#endif
        public RaidInstancePolicy RaidInstance { get; set; }

        /// <summary>Disallow active player casts without interrupting running buffs or NPC programs.</summary>
#if NETCOREAPP3_0_OR_GREATER
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
#endif
        public bool BlockPlayerNanoCasts { get; set; }

#if NETCOREAPP3_0_OR_GREATER
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
#endif
        public Dictionary<int, float> DestinationLineClearances { get; set; }

#if NETCOREAPP3_0_OR_GREATER
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
#endif
        public int[] WorldCoordinates { get; set; }

        /// <summary>
        /// Checks the invariants the zone runtime depends on. Does not require chunk grid
        /// fields: a document without a usable grid is valid and resolves to an indoor layout.
        /// </summary>
        public bool IsValid(out string error)
        {
            if (this.SchemaVersion != SupportedSchemaVersion)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "schemaVersion must be {0} but was {1}",
                    SupportedSchemaVersion,
                    this.SchemaVersion);
                return false;
            }

            if (!string.Equals(this.TilemapFormat, ChunkedGroundFormat, StringComparison.Ordinal)
                && !string.Equals(this.TilemapFormat, EmbeddedGroundFormat, StringComparison.Ordinal))
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "tilemapFormat must be {0} or {1} but was '{2}'",
                    ChunkedGroundFormat,
                    EmbeddedGroundFormat,
                    this.TilemapFormat ?? string.Empty);
                return false;
            }

            if (this.TilemapResource <= 0)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "tilemapResource must be positive but was {0}",
                    this.TilemapResource);
                return false;
            }

            if (this.Width <= 0 || this.Height <= 0)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "width and height must be positive but were {0}x{1}",
                    this.Width,
                    this.Height);
                return false;
            }

            if (this.TileSize <= 0f)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "tileSize must be positive but was {0}",
                    this.TileSize);
                return false;
            }

            if (WorldCoordinates != null && (WorldCoordinates.Length != 2
                    || WorldCoordinates.Any(coordinate => coordinate < -1))
                || DestinationLineClearances != null && DestinationLineClearances.Any(entry =>
                    entry.Key < 1 || entry.Key > byte.MaxValue || entry.Value < 0
                    || float.IsNaN(entry.Value) || float.IsInfinity(entry.Value)))
            {
                error = "Invalid playfield world coordinates or destination line clearance.";
                return false;
            }

            if (RaidInstance != null && (!RaidInstance.IsValid(PlayfieldId)
                || RaidInstance.EntryLine > 0 && (DestinationLineClearances == null
                    || !DestinationLineClearances.ContainsKey(RaidInstance.EntryLine))))
            {
                error = "Raid instance entry, return or progression policy is invalid.";
                return false;
            }

            error = string.Empty;
            return true;
        }

        /// <summary>
        /// Derives the outdoor cell grid from playfield dimensions and <see cref="CellSize"/>.
        /// Matches legacy locality:
        /// <c>cellCountWidth = (Width * 4) / CELL_SIZE</c>,
        /// <c>cellCountHeight = (Height * 4) / CELL_SIZE</c>.
        /// Returns false for embedded ground and when width/height are invalid;
        /// those cases resolve to an indoor layout.
        /// </summary>
        public bool TryGetOutdoorGrid(out int numZonesX, out int numZonesZ, out float cellWorldSize)
        {
            numZonesX = 0;
            numZonesZ = 0;
            cellWorldSize = 0f;

            if (!string.Equals(this.TilemapFormat, ChunkedGroundFormat, StringComparison.Ordinal))
                return false;

            if (this.Width <= 0 || this.Height <= 0 || CellSize <= 0f || GroundTileWorldSize <= 0f)
                return false;

            // Legacy: _cellCountWidth from Width, _cellCountHeight from Height; index = width * heightIndex + widthIndex.
            numZonesX = (int)((this.Width * GroundTileWorldSize) / CellSize);
            numZonesZ = (int)((this.Height * GroundTileWorldSize) / CellSize);
            cellWorldSize = CellSize;
            return numZonesX > 0 && numZonesZ > 0;
        }

        /// <summary>
        /// Outdoor playfield XZ extent in world units (<c>Width|Height * 4</c>).
        /// False for non-outdoor layouts.
        /// </summary>
        public bool TryGetOutdoorWorldSize(out float worldSizeX, out float worldSizeZ)
        {
            worldSizeX = 0f;
            worldSizeZ = 0f;
            if (!TryGetOutdoorGrid(out _, out _, out _))
                return false;

            worldSizeX = this.Width * GroundTileWorldSize;
            worldSizeZ = this.Height * GroundTileWorldSize;
            return worldSizeX > 0f && worldSizeZ > 0f;
        }
    }

    public sealed class RaidInstancePolicy
    {
        /// <summary>Use a single ordinary team as the owner, with no personal raid locks.</summary>
        public bool TeamOnly { get; set; }
        // Line-addressed private instances use the gateway conditions and the current roster.
        public int EntryLine { get; set; }
        public int GeneratorInstance { get; set; }
        /// <summary>Use the character as owner. The linked mission controls every admission.</summary>
        public bool SoloOnly { get; set; }
        /// <summary>A team member must hold one of these assignments to open a fresh instance.</summary>
        public string[] EntryQuests { get; set; } = Array.Empty<string>();
        public int[] EntryPlayfields { get; set; } = Array.Empty<int>();
        /// <summary>An unpopulated transit resource shares the owning raid and lockout of its parent.</summary>
        public int? ParentPlayfield { get; set; }
        public int ReturnPlayfield { get; set; }
        public float[] ReturnPosition { get; set; } = Array.Empty<float>();
        public Dictionary<string, RaidProgressionRule> Progression { get; set; } = new Dictionary<string, RaidProgressionRule>(StringComparer.Ordinal);

        public bool IsValid(int resource)
        {
            if (resource <= 0 || resource > 8192 || EntryPlayfields == null || EntryPlayfields.Length == 0
                || EntryPlayfields.Any(entry => entry <= 0 || entry == resource)
                || EntryPlayfields.Distinct().Count() != EntryPlayfields.Length
                || ReturnPlayfield <= 0 || ReturnPlayfield == resource
                || ReturnPosition == null || ReturnPosition.Length != 3 || ReturnPosition.Any(value => float.IsNaN(value) || float.IsInfinity(value))
                || Progression == null || EntryQuests == null)
                return false;

            if (EntryLine != 0 || GeneratorInstance != 0)
                return EntryLine > 0 && EntryLine <= byte.MaxValue && GeneratorInstance > 0
                    && !SoloOnly && !ParentPlayfield.HasValue && EntryQuests.Length == 0 && Progression.Count == 0
                    && EntryPlayfields.Contains(ReturnPlayfield);

            if (SoloOnly)
                return !TeamOnly && !ParentPlayfield.HasValue && Progression.Count == 0 && EntryQuests.Length == 0;
            if (TeamOnly)
                return !ParentPlayfield.HasValue && Progression.Count == 0 && EntryQuests.Length > 0
                    && EntryQuests.All(hash => hash != null && hash.Length == 4 && hash.All(IsHashCharacter))
                    && EntryQuests.Distinct(StringComparer.Ordinal).Count() == EntryQuests.Length;
            if (EntryQuests.Length != 0)
                return false;

            if (ParentPlayfield.HasValue)
                return EntryPlayfields.Length == 1 && EntryPlayfields[0] == ParentPlayfield.Value && Progression.Count == 0;

            return Progression.Count > 0 && Progression.All(entry =>
                entry.Key.Length > 0 && entry.Key.Length <= 8 && entry.Key.All(IsHashCharacter)
                && entry.Value != null && entry.Value.LockSeconds > 0);
        }

        private static bool IsHashCharacter(char c)
            => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
    }

    public sealed class RaidProgressionRule
    {
        public RaidProgressionRule(int lockSeconds, bool suppressRespawns)
        {
            LockSeconds = lockSeconds;
            SuppressRespawns = suppressRespawns;
        }

        public int LockSeconds { get; }
        public bool SuppressRespawns { get; }
    }
}
