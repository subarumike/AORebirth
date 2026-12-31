namespace ZoneEngine_New.Core.GameData
{
    using System;
    using System.Collections.Generic;

    using AORebirth.Core.GameData;

    using ZoneEngine_New.Core.Mobs;

    /// <summary>MonsterData Features (stat 224) bits the server acts on.</summary>
    public static class MonsterBodyFeatures
    {
        /// <summary>
        /// Set on bodies that can move. Clear on 155 of the client's 1470 MonsterData records: plants (Parspalum),
        /// guard machines (Carte Blanche Liberator), towers, turrets, terminals and stationary bosses. The client does
        /// not animate such a body along a path, so it visibly skips between path points.
        /// </summary>
        public const int CanMove = 0x4;

        public static bool IsImmobile(int features) => (features & CanMove) == 0;
    }

    /// <summary>
    /// Runtime view of the checked-in GameData tree under {BaseDirectory}\GameData.
    /// </summary>
    public interface IGameData
    {
        string RootPath { get; }

        RespawnContentCatalog RespawnContent => RespawnContentCatalog.Load(RootPath);

        /// <summary>ComboNames.json: what a ComboNameGen item names its NPC.</summary>
        ComboNameCatalog ComboNames => ComboNameCatalog.Empty;

        /// <summary>GoverningForms.json: organization governing form and rank names.</summary>
        GoverningFormCatalog GoverningForms => GoverningFormCatalog.Empty;

        /// <summary>SpawnExclusions.json: hash spawn points that are not loaded.</summary>
        SpawnExclusionCatalog SpawnExclusions => SpawnExclusionCatalog.Empty;

        int MobTemplateCount { get; }

        int HashTemplateCount { get; }

        int HashInstanceCount { get; }

        /// <summary>Existing item-family metadata, without selecting any parent loot or reward catalog.</summary>
        IReadOnlyCollection<HashInstance> ItemFamilies => Array.Empty<HashInstance>();

        int MonsterDataCount { get; }

        int XpLevelCount { get; }

        ProgressionCatalog Progression => ProgressionCatalog.Empty;

        FactionCatalog Factions => FactionCatalog.Empty;

        bool TryGetXpLevel(int level, out XpLevelEntry entry);

        int AlienXpLevelCount => 0;

        bool TryGetAlienXpLevel(int level, out AlienXpLevelEntry entry)
        {
            entry = null!;
            return false;
        }

        bool CanResolveMobHash(string hash) => TryGetMobTemplate(hash, out _);

        /// <summary>Like <see cref="CanResolveMobHash"/> but false when only the placeholder fallback would match.</summary>
        bool HasMobTemplate(string hash) => CanResolveMobHash(hash);

        /// <summary>Authoritative NPC identity for a hash still awaiting a spawnable profile.</summary>
        bool TryGetIdentityOnlyNpc(string hash, out NpcIdentity identity)
        {
            identity = null!;
            return false;
        }

        /// <summary>True when every branch of an explicit placement binding is an authored, non-placeholder NPC.</summary>
        bool CanBindNpcSpawn(string hash)
            => TryGetMobTemplate(hash, out MobTemplate template) && NpcTemplateValidation.CanSpawn(template)
                && !template.UnresolvedPlaceholder;

        /// <summary>
        /// True when <paramref name="hash"/> is an item and has no authored NPC template or pending identity.
        /// </summary>
        bool IsStaticSpawnHash(string hash)
            => !string.IsNullOrEmpty(hash) && !HasMobTemplate(hash) && !TryGetIdentityOnlyNpc(hash, out _)
                && CanResolveItemHash(hash);

        bool TryGetMobTemplate(string hash, out MobTemplate template);

        bool TryResolveMobTemplate(string hash, int? level, out MobTemplate template)
            => TryGetMobTemplate(hash, out template);

        bool TryResolveIncarnatorTemplate(string hash, int level, out MobTemplate template)
            => TryResolveMobTemplate(hash, level, out template);

        MobTemplate RequireMobTemplate(string hash);

        Dictionary<int, int> ComposeNpcStats(MobTemplate template, int? level)
            => new Dictionary<int, int>(template.Stats);

        bool TryGetMonsterWeapon(string hash, out int[] ids)
        { ids = []; return false; }

        bool TryGetHashTemplate(string hash, out IReadOnlyList<string> childHashes);

        bool TryGetHashInstance(string hash, out HashInstance instance);

        /// <summary>Returns the unique assigned leaf hash for one exact LowId/HighId pair.</summary>
        bool TryGetAssignedItemHash(int lowId, int highId, out string hash)
        { hash = string.Empty; return false; }

        bool TryResolveHashInstance(string hash, out HashInstance instance);

        /// <summary>True when some leaf item family is reachable from <paramref name="hash"/>.</summary>
        bool CanResolveItemHash(string hash);

        /// <summary>
        /// Item families one loot roll or world-item spawn should create.
        /// A parent with optional SpawnAll contributes every child branch; other parents contribute one random child.
        /// </summary>
        void CollectHashSpawns(string hash, List<HashInstance> into);

        /// <summary>
        /// Same as <see cref="CollectHashSpawns(string, List{HashInstance})"/>, but random category picks only
        /// consider child hashes accepted by <paramref name="canPick"/> (parent category, child hash).
        /// </summary>
        void CollectHashSpawns(string hash, List<HashInstance> into, Func<string, string, bool> canPick)
            => CollectHashSpawns(hash, into);

        void CollectHashSpawns(string hash, List<HashInstance> into, Func<string, string, bool> canPick, Random random)
            => CollectHashSpawns(hash, into, canPick);

        /// <summary>True when the item hash is a category flagged SpawnAll (every child branch spawns).</summary>
        bool IsSpawnAllItemHash(string hash) => false;

        /// <summary>
        /// NPCs one spawn of <paramref name="hash"/> should create.
        /// A parent with optional SpawnAll contributes every child branch; other parents contribute one random child.
        /// </summary>
        void CollectMobSpawns(string hash, int? level, List<MobTemplate> into);

        /// <summary>Appends every leaf item family reachable from <paramref name="hash"/>.</summary>
        void CollectHashLeafInstances(string hash, List<HashInstance> into);

        /// <summary>Reconstructed families scoped to modifier equipment on outdoor Rubi-Ka bosses.</summary>
        IReadOnlyList<EquipmentLootMember>? GetEquipmentLootMembers(string hash) => null;

        /// <summary>Relative weight among equally eligible SpawnItem families in this specific pool.</summary>
        int GetSpawnWeight(string hash, string child) => 1;

        /// <summary>Shop stock table for a vending machine template id.</summary>
        bool TryGetVendingMachine(int templateId, out VendingMachineDefinition definition);

        bool TryGetCatMesh(int monsterData, out int catMesh);

        /// <summary>
        /// Mass (stat 2) and CharRadius (stat 421) from a MonsterData record. The client writes a MonsterData record's
        /// stats onto an NPC when its MonsterData is set (Gamecode.dll 0x10052466 -> 0x100523d3; players are skipped).
        /// </summary>
        bool TryGetMonsterBodyStats(int monsterData, out int? mass, out int? charRadius)
        {
            mass = null;
            charRadius = null;
            return false;
        }

        /// <summary>
        /// Features (stat 224) from a MonsterData record. Bit <see cref="MonsterBodyFeatures.CanMove"/> clear: the body
        /// cannot move (plants, towers, turrets, stationary bosses).
        /// </summary>
        bool TryGetMonsterFeatures(int monsterData, out int features)
        {
            features = 0;
            return false;
        }

        /// <summary>Playfield-local character MonsterData override for SimpleCharFullUpdate.</summary>
        bool TryGetPlayfieldCharacterAppearanceOverride(int playfieldId, out uint monsterData);

        /// <summary>Null when playfield metadata is missing (indoor fallback).</summary>
        PlayfieldMetaData? GetPlayfieldMetaData(int playfieldId);

        /// <summary>Missing Spawns.json yields an empty Spawns array (no throw).</summary>
        PlayfieldSpawnsData GetPlayfieldSpawns(int playfieldId);

        /// <summary>Missing Npcs.json yields an empty playfield NPC catalog (no throw).</summary>
        PlayfieldNpcContentCatalog GetPlayfieldNpcs(int playfieldId)
            => PlayfieldNpcContentCatalog.Load(RootPath, playfieldId);

        /// <summary>
        /// Walls.dat / Dynels.dat / Doors.dat / Collision.dat. Missing files yield null members (no throw).
        /// </summary>
        PlayfieldGeometryData GetPlayfieldGeometry(int playfieldId);

        /// <summary>
        /// Door instances on <paramref name="playfieldId"/> that are TeleportProxy return exits
        /// (static catalog, built once from all playfield Dynels.dat). Empty when none.
        /// </summary>
        IReadOnlyList<int> GetExitProxyDoorInstances(int playfieldId);

        /// <summary>
        /// Explicit destination door allow-list for reverse ExitProxy surfaces. Null means use
        /// portal data without an authored allow-list for this playfield.
        /// </summary>
        IReadOnlyCollection<int>? GetConfiguredExitProxyDoorInstances(int playfieldId);

        /// <summary>
        /// A dungeon's doors that open onto no room, in Dynels.dat order (see WorldSimulation.DungeonExitDoors). Null
        /// outside dungeons or when the rooms name none.
        /// </summary>
        IReadOnlyList<int>? GetDungeonExitDoors(int playfieldId) => null;

        /// <summary>
        /// The client collision sphere of a door or mission entrance template (GameData DynelCollision.json): radius and
        /// centre height above the dynel. False when the template has none.
        /// </summary>
        bool TryGetDynelCollisionSphere(int templateId, out float radius, out float centerY)
        {
            radius = 0f;
            centerY = 0f;
            return false;
        }

        /// <summary>
        /// Like <see cref="TryGetDynelCollisionSphere(int, out float, out float)"/> for a placed dynel whose own stats set
        /// its Mesh (<paramref name="placedMesh"/>) or Scale (<paramref name="placedScale"/>, percent); 0 means not set.
        /// </summary>
        bool TryGetDynelCollisionSphere(int templateId, int placedMesh, int placedScale, out float radius, out float centerY)
            => TryGetDynelCollisionSphere(templateId, out radius, out centerY);

        /// <summary>The player body's collision sphere (radius, centre height above the feet); null without the data.</summary>
        AORebirth.Core.GameData.CollisionSphereData? PlayerCollisionSphere => null;

        /// <summary>
        /// DAO override for a placed door. False when this statel has no route.
        /// </summary>
        bool TryGetTeleportRoute(
            int playfield,
            int statelType,
            uint statelInstance,
            out int destinationPlayfield,
            out int destinationType,
            out uint destinationInstance)
        {
            destinationPlayfield = 0;
            destinationType = 0;
            destinationInstance = 0;
            return false;
        }

        /// <summary>Whether a configured native effect route moves the insurance point on successful arrival.</summary>
        bool SavesOnEffectArrival(int source, int destination, AORebirth.Core.Vector.Vector3 landing) => false;

        /// <summary>
        /// TeleportRoutes.json route that lands a placed statel's user on coordinates of another playfield, and whether
        /// the landing also becomes their save point. False when it has none.
        /// </summary>
        bool TryGetTeleportLanding(
            int playfield,
            int statelType,
            uint statelInstance,
            out int destinationPlayfield,
            out AORebirth.Core.Vector.Vector3 landing,
            out bool setsSavePoint)
        {
            destinationPlayfield = 0;
            landing = default!;
            setsSavePoint = false;
            return false;
        }
    }
}

