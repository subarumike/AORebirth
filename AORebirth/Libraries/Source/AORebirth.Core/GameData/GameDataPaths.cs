namespace AORebirth.Core.GameData
{
    using System;
    using System.Globalization;
    using System.IO;

    /// <summary>
    /// Path conventions for the checked-in GameData tree.
    /// Relative segments are resolved by the extractor against its output root.
    /// The server resolves them with <see cref="ResolveRuntimeRoot"/>.
    /// </summary>
    public static class GameDataPaths
    {
        public const string EnvironmentVariableName = "AO_REBIRTH_GAMEDATA_PATH";

        /// <summary>
        /// A writable folder laid over GameData: a file at a relative path in it replaces the shipped file at the same
        /// relative path (<see cref="ResolveFile"/>). Unset, or the file absent there: the shipped file.
        /// </summary>
        public const string OverrideEnvironmentVariableName = "AO_REBIRTH_GAMEDATA_OVERRIDE_PATH";

        public const string RootFolderName = "GameData";

        public const string PlayfieldsFolderName = "Playfields";

        public const string PlayfieldContentFolderName = "PlayfieldContent";

        public const string MetadataFileName = "metadata.json";

        public const string DistrictsFileName = "Districts.json";

        public const string RoomsFileName = "Rooms.json";

        public const string SpawnsFileName = "Spawns.json";

        public const string NpcTemplatesFileName = "NpcTemplates.json";

        public const string MonsterWeaponsFileName = "MonsterWeapons.json";

        public const string ComboNamesFileName = "ComboNames.json";

        public const string GoverningFormsFileName = "GoverningForms.json";

        public const string ItemTemplatesFileName = "ItemTemplates.json";

        public const string VendingMachinesFileName = "VendingMachines.json";

        public const string StartPackagesFileName = "StartPackages.json";

        public const string TeamsFolderName = "Teams";

        public const string LevelEligibilityFileName = "LevelEligibility.json";

        public const string MonsterDataFileName = "MonsterData.json";

        /// <summary>Static ChatEngine channels and their join conditions (ChatEngine ChannelCatalog).</summary>
        public const string ChatChannelsFileName = "ChatChannels.json";

        /// <summary>Client collision spheres of door and mission entrance templates (<see cref="DynelCollisionData"/>).</summary>
        public const string DynelCollisionFileName = "DynelCollision.json";

        public const string TextFileName = "Text.json";

        public const string RespawnFileName = "Respawn.json";

        /// <summary>Door and pad teleport routing overrides (ZoneEngine_New TeleportDestinationCatalog).</summary>
        public const string TeleportRoutesFileName = "TeleportRoutes.json";

        /// <summary>Hash spawn points that are not loaded (ZoneEngine_New SpawnExclusionCatalog).</summary>
        public const string SpawnExclusionsFileName = "SpawnExclusions.json";

        public const string XpFileName = "Xp.json";

        public const string NewCharacterFileName = "NewCharacter.json";

        public const string AlienXpFileName = "AlienXp.json";

        public const string SkillTrickleFileName = "SkillTrickle.json";

        public const string SkillCostsFileName = "SkillCosts.json";

        public const string AbilityCostsFileName = "AbilityCosts.json";

        public const string PerksFileName = "Perks.json";

        public const string PerkActionsFileName = "PerkActions.json";

        public const string ResearchFileName = "Research.json";

        public const string ItemsFileName = "items.dat";

        public const string WallsFileName = "Walls.dat";

        public const string DynelsFileName = "Dynels.dat";

        public const string DoorsFileName = "Doors.dat";

        public const string ExitProxyDoorsFileName = "ExitProxyDoors.json";

        public const string PlayfieldNpcsFileName = "Npcs.json";

        public const string CharacterAppearanceFileName = "CharacterAppearance.json";

        public const string CollisionFileName = "Collision.dat";

        public const string SurfacesFileName = "Surfaces.dat";

        public const string DestinationsFileName = "Destinations.dat";

        public const string WaterFileName = "Water.dat";

        public const string NavMeshFileName = "Navmesh.dat";

        private static readonly Lazy<string> ProcessRoot =
            new Lazy<string>(() => ResolveDefaultRoot(AppContext.BaseDirectory));

        /// <summary>
        /// Outdoor SurfaceResource RDB instance id for a locality cell:
        /// <c>(playfieldId &lt;&lt; 16) | (cellId &amp; 0xFFFF)</c>.
        /// </summary>
        public static int CollisionSurfaceResourceRecordId(int playfieldId, int cellId)
        {
            if (playfieldId <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(playfieldId),
                    playfieldId,
                    "A positive playfield id is required.");
            }

            return (playfieldId << 16) | (cellId & 0xFFFF);
        }

        /// <summary>
        /// GameData directory for this process.
        /// <see cref="EnvironmentVariableName"/> takes precedence over both checkout and packaged data.
        /// </summary>
        public static string ResolveRuntimeRoot()
        {
            return Resolve(AppContext.BaseDirectory);
        }

        /// <summary>
        /// GameData directory for <paramref name="baseDirectory"/>.
        /// The environment override applies only when that directory is this process's runtime base.
        /// </summary>
        public static string Resolve(string baseDirectory)
        {
            if (IsProcessBaseDirectory(baseDirectory))
            {
                string configured = Environment.GetEnvironmentVariable(EnvironmentVariableName);
                if (!string.IsNullOrWhiteSpace(configured))
                    return Path.GetFullPath(configured.Trim());

                return ProcessRoot.Value;
            }

            // Explicit fixture and standalone package roots stay isolated. A connected
            // validator can also point at an engine built in the checkout without a copy.
            string packaged = Path.Combine(baseDirectory, RootFolderName);
            return Directory.Exists(packaged) || !Directory.Exists(baseDirectory)
                ? packaged
                : ResolveDefaultRoot(baseDirectory);
        }

        private static string ResolveDefaultRoot(string baseDirectory)
        {
            // Identify the source tree independently of its data. An incomplete checkout
            // must report its missing inputs even when an older output contains a copy.
            for (var dir = new DirectoryInfo(baseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Directory.Build.targets"))
                    && File.Exists(Path.Combine(dir.FullName, "AORebirth", "AORebirth.sln")))
                    return Path.Combine(dir.FullName, RootFolderName);
            }

            return Path.Combine(baseDirectory, RootFolderName);
        }

        /// <summary>The <see cref="OverrideEnvironmentVariableName"/> folder, or null when it is not set.</summary>
        public static string ResolveOverrideRoot()
        {
            string configured = Environment.GetEnvironmentVariable(OverrideEnvironmentVariableName);
            return string.IsNullOrWhiteSpace(configured) ? null : Path.GetFullPath(configured.Trim());
        }

        /// <summary>
        /// The file to read for <paramref name="relativePath"/> under the GameData <paramref name="root"/>: the override
        /// folder's copy when it has one, else the shipped file (which may not exist either).
        /// </summary>
        public static string ResolveFile(string root, string relativePath)
        {
            if (string.IsNullOrWhiteSpace(root))
                throw new ArgumentException("GameData root is required.", nameof(root));
            if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
                throw new ArgumentException("A path relative to GameData is required.", nameof(relativePath));

            string overrideRoot = ResolveOverrideRoot();
            if (overrideRoot != null)
            {
                string candidate = Path.GetFullPath(Path.Combine(overrideRoot, relativePath));
                if (IsUnder(candidate, overrideRoot) && File.Exists(candidate))
                    return candidate;
            }

            return Path.GetFullPath(Path.Combine(root, relativePath));
        }

        private static bool IsUnder(string path, string root)
        {
            string prefix = NormalizeDirectory(root) + Path.DirectorySeparatorChar;
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsProcessBaseDirectory(string baseDirectory)
        {
            if (string.IsNullOrWhiteSpace(baseDirectory))
                return false;

            string normalized = NormalizeDirectory(baseDirectory);
            return string.Equals(normalized, NormalizeDirectory(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, NormalizeDirectory(AppDomain.CurrentDomain.BaseDirectory), StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeDirectory(string path)
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        public static string PlayfieldRelativeDirectory(int playfieldId)
        {
            if (playfieldId <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    "playfieldId",
                    playfieldId,
                    "A positive playfield id is required.");
            }

            return Path.Combine(
                PlayfieldsFolderName,
                playfieldId.ToString(CultureInfo.InvariantCulture));
        }

        public static string PlayfieldContentRelativeDirectory(int playfieldId)
        {
            if (playfieldId <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    "playfieldId",
                    playfieldId,
                    "A positive playfield id is required.");
            }

            return Path.Combine(
                PlayfieldContentFolderName,
                playfieldId.ToString(CultureInfo.InvariantCulture));
        }

        public static string PlayfieldMetadataRelativePath(int playfieldId)
        {
            return Path.Combine(PlayfieldRelativeDirectory(playfieldId), MetadataFileName);
        }

        public static string PlayfieldDistrictsRelativePath(int playfieldId)
        {
            return Path.Combine(PlayfieldRelativeDirectory(playfieldId), DistrictsFileName);
        }

        public static string PlayfieldRoomsRelativePath(int playfieldId)
        {
            return Path.Combine(PlayfieldRelativeDirectory(playfieldId), RoomsFileName);
        }

        public static string PlayfieldSpawnsRelativePath(int playfieldId)
        {
            return Path.Combine(PlayfieldRelativeDirectory(playfieldId), SpawnsFileName);
        }

        public static string PlayfieldWallsRelativePath(int playfieldId)
        {
            return Path.Combine(PlayfieldRelativeDirectory(playfieldId), WallsFileName);
        }

        public static string PlayfieldDynelsRelativePath(int playfieldId)
        {
            return Path.Combine(PlayfieldRelativeDirectory(playfieldId), DynelsFileName);
        }

        public static string PlayfieldDoorsRelativePath(int playfieldId)
        {
            return Path.Combine(PlayfieldRelativeDirectory(playfieldId), DoorsFileName);
        }

        public static string PlayfieldExitProxyDoorsRelativePath(int playfieldId)
        {
            return Path.Combine(PlayfieldContentRelativeDirectory(playfieldId), ExitProxyDoorsFileName);
        }

        public static string PlayfieldNpcsRelativePath(int playfieldId)
        {
            return Path.Combine(PlayfieldContentRelativeDirectory(playfieldId), PlayfieldNpcsFileName);
        }

        public static string PlayfieldCharacterAppearanceRelativePath(int playfieldId)
        {
            return Path.Combine(PlayfieldContentRelativeDirectory(playfieldId), CharacterAppearanceFileName);
        }

        public static string PlayfieldCollisionRelativePath(int playfieldId)
        {
            return Path.Combine(PlayfieldRelativeDirectory(playfieldId), CollisionFileName);
        }

        public static string PlayfieldDestinationsRelativePath(int playfieldId)
        {
            return Path.Combine(PlayfieldRelativeDirectory(playfieldId), DestinationsFileName);
        }

        public static string PlayfieldSurfacesRelativePath(int playfieldId)
        {
            return Path.Combine(PlayfieldRelativeDirectory(playfieldId), SurfacesFileName);
        }

        public static string PlayfieldWaterRelativePath(int playfieldId)
        {
            return Path.Combine(PlayfieldRelativeDirectory(playfieldId), WaterFileName);
        }

        public static string PlayfieldNavMeshRelativePath(int playfieldId)
        {
            return Path.Combine(PlayfieldRelativeDirectory(playfieldId), NavMeshFileName);
        }
    }
}
