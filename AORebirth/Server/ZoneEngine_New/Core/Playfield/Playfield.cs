namespace ZoneEngine_New.Core.Playfield
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Concurrent;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;

    using AORebirth.Core.GameData;
    using AORebirth.World.Collision;
    using AORebirth.World.Contracts;
    using AORebirth.World.Pathfinding;

    using Microsoft.Extensions.DependencyInjection;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Characters;
    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Helpers;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Logging;
    using ZoneEngine_New.Core.Metrics;
    using ZoneEngine_New.Core.Mobs;
    using ZoneEngine_New.Core.Network;
    using ZoneEngine_New.Core.Playfield.Locality;
    using ZoneEngine_New.Core.Trade;
    using ZoneEngine_New.Core.WorldSimulation;
    using AORebirth.Interfaces.Persistence.Shops;

    /// <summary>
    /// Playfield instance: GameData metadata, child DI (DynelRegistry, SpawnService), heartbeat.
    /// </summary>
    public class Playfield : IPlayfield, IDisposable
    {
        private readonly IZoneLogger _logger;
        private readonly IMessageRouter _router;
        private readonly PlayfieldManager _playfieldManager;
        private readonly PlayerHydrator _playerHydrator;
        private readonly IGameData _gameData;
        private readonly IItemBuilder _items;
        private readonly HashItemMinter _hashItems;
        private readonly IInventoryRepository _inventoryRepository;
        private readonly IItemInstanceIdAllocator _instanceIds;
        private readonly InventoryMoveService _inventoryMoves;
        private readonly InventoryFlushService _inventoryFlush;
        private readonly TradeService _trades;
        private readonly CharacterSnapshotService _characterSnapshot;
        private readonly PlayfieldMetrics _metrics;
        private readonly IShopDao _shopDao;
        private ServiceProvider _serviceProvider;
        private readonly DynelRegistry _dynelRegistry;

        /// <summary>Per-tick player snapshot (navmesh prefetch, checkpoint); avoids a list copy per pass.</summary>
        readonly System.Collections.Generic.List<Player> _tickPlayers = new();
        private readonly PlayfieldInboundQueue _inbound = new();
        private PlayfieldHeartbeat? _heartBeat;

        /// <summary>Configured heartbeat rate (ticks per second); 0 before the heartbeat starts.</summary>
        internal int TickRate => _heartBeat?.TickRate ?? 0;
        private readonly Lock _tickSync = new();
        private readonly Lock _lifecycleSync = new();
        private readonly TaskCompletionSource _idleRetirementCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource? _spawnLifecycleDrain;
        private int _admissions;
        private DateTime? _emptySinceUtc;
        private volatile bool _retiring;
        // TEMP: WIFU Identity.Instance until real weapon-instance identity allocation exists.
        /// <summary>
        /// First announced weapon id. Weapon items reach the client as WeaponInstance (51018) : item InstanceId, and
        /// item_instance_id_sequence counts up from 1, so announced weapons use a separate range above it. Sharing ids
        /// made the client resolve a player's own weapon to an NPC weapon it had seen with the same id.
        /// </summary>
        private const int FirstWeaponInstanceId = 0x70000000;

        private int _nextWeaponInstanceId = FirstWeaponInstanceId;
        private volatile bool _disposed;
        private readonly ConcurrentDictionary<PlayfieldTransfer, byte> _outgoingTransfers = new();
        private readonly ConcurrentDictionary<PlayfieldTransfer, byte> _incomingTransfers = new();
        private bool _built;

        public Playfield(
            Identity playfieldIdentity,
            IZoneLogger playfieldLogger,
            IMessageRouter router,
            PlayfieldManager playfieldManager,
            PlayerHydrator playerHydrator,
            IGameData gameData,
            IItemBuilder items,
            HashItemMinter hashItems,
            IInventoryRepository inventoryRepository,
            IItemInstanceIdAllocator instanceIds,
            InventoryMoveService inventoryMoves,
            InventoryFlushService inventoryFlush,
            TradeService trades,
            CharacterSnapshotService characterSnapshot,
            IPlayfieldMetricsRegistry metricsRegistry,
            IShopDao shopDao,
            int resourcePlayfieldId = 0,
            int proxySourceDoorInstance = 0)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(
                playfieldIdentity.Instance,
                nameof(playfieldIdentity));
            ResourceId = resourcePlayfieldId > 0 ? resourcePlayfieldId : playfieldIdentity.Instance;
            ProxySourceDoorInstance = proxySourceDoorInstance;
            ArgumentNullException.ThrowIfNull(playfieldLogger);
            ArgumentNullException.ThrowIfNull(router);
            ArgumentNullException.ThrowIfNull(playfieldManager);
            ArgumentNullException.ThrowIfNull(playerHydrator);
            ArgumentNullException.ThrowIfNull(gameData);
            ArgumentNullException.ThrowIfNull(items);
            ArgumentNullException.ThrowIfNull(hashItems);
            ArgumentNullException.ThrowIfNull(inventoryRepository);
            ArgumentNullException.ThrowIfNull(instanceIds);
            ArgumentNullException.ThrowIfNull(inventoryMoves);
            ArgumentNullException.ThrowIfNull(inventoryFlush);
            ArgumentNullException.ThrowIfNull(trades);
            ArgumentNullException.ThrowIfNull(characterSnapshot);
            ArgumentNullException.ThrowIfNull(metricsRegistry);
            ArgumentNullException.ThrowIfNull(shopDao);

            Identity = playfieldIdentity;
            _logger = playfieldLogger;
            _router = router;
            _playfieldManager = playfieldManager;
            _playerHydrator = playerHydrator;
            _gameData = gameData;
            _items = items;
            _hashItems = hashItems;
            _inventoryRepository = inventoryRepository;
            _instanceIds = instanceIds;
            _inventoryMoves = inventoryMoves;
            _inventoryFlush = inventoryFlush;
            _trades = trades;
            _characterSnapshot = characterSnapshot;
            _shopDao = shopDao;
            _metrics = metricsRegistry.GetOrCreate(playfieldIdentity.Instance);
            int id = playfieldIdentity.Instance;
            // Data comes from the resource playfield: for a proxy instance that is the interior it copies.
            ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("pf.metadata", id);
            MetaData = _gameData.GetPlayfieldMetaData(ResourceId);
            ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("pf.geometry", id);
            Geometry = _gameData.GetPlayfieldGeometry(ResourceId);
            if (IsProxyInstance && !ProxyPlayfieldIds.IsProxy(id) && !RaidPlayfieldIds.TryGetResource(id, out _))
            {
                City = CityHouseSnapshot.Find(id, gameData);
                if (City != null && City.Resource != ResourceId)
                    throw new InvalidOperationException("The configured city resource changed during admission.");
            }
            ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("pf.navmesh", id);
            Pathfinder = TryLoadPathfinder(_gameData.RootPath, ResourceId, _logger);
            FightModes = DistrictFightModes.Load(_gameData.RootPath, ResourceId, _logger);

            ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("pf.services", id);
            _serviceProvider = BuildServices().BuildServiceProvider();
            _dynelRegistry = _serviceProvider.GetRequiredService<DynelRegistry>();
            ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("pf.hashspawns", id);
            _serviceProvider.GetRequiredService<HashSpawnSystem>().Initialize(
                _serviceProvider.GetRequiredService<PlayfieldLocality>());

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Playfield created resource={5} metadata={0} walls={1} dynels={2} doors={3} collision={4}",
                    MetaData == null ? "null(indoor)" : "loaded",
                    Geometry.Walls != null,
                    Geometry.Dynels != null,
                    Geometry.Doors != null,
                    Geometry.Collision?.HasCollision ?? false,
                    ResourceId == id ? "self" : ResourceId.ToString(CultureInfo.InvariantCulture)));
        }

        /// <summary>
        /// Default Build loads static dynels (indoor / non-ACG). Outdoor world construction lives on <see cref="ACGPlayfield"/>.
        /// </summary>
        public virtual void Build()
        {
            if (_built)
                return;

            _built = true;
            Stopwatch sw = Stopwatch.StartNew();
            ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("pf.statics", Identity.Instance);
            int staticDynels = SpawnStaticDynels();
            sw.Stop();
            _metrics.RecordBuild(sw.Elapsed.TotalMilliseconds);
            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Playfield Build complete id={0} elapsedMs={1} statics=0 wallTriggers=0 portalTriggers=0 doors={2} staticDynels={3}",
                    Identity.Instance,
                    sw.ElapsedMilliseconds,
                    Geometry.Doors?.Doors?.Count ?? 0,
                    staticDynels));
        }

        protected PlayfieldMetrics Metrics => _metrics;
        protected bool IsBuilt => _built;
        protected void MarkBuilt() => _built = true;

        protected int SpawnStaticDynels()
            => GetRequiredService<SpawnService>().LoadStaticDynels();

        /// <summary>Starts the tick thread after the playfield is registered with <see cref="PlayfieldManager"/>.</summary>
        public void StartHeartbeat()
        {
            if (_heartBeat != null || IsDisposed)
                return;

            ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("pf.activate", Identity.Instance);
            GetRequiredService<NpcContentActivationService>().Activate();
            GetRequiredService<ZoneEngine_New.Core.Missions.QuestPropService>().Activate();
            ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("pf.heartbeat", Identity.Instance);
            _heartBeat = new PlayfieldHeartbeat(Identity, Tick);
        }

        public Identity Identity { get; }

        /// <summary>
        /// The playfield whose GameData this one is built from. Equal to the identity for an ordinary playfield; for a
        /// proxy instance (<see cref="ProxyPlayfieldIds"/>) the interior it copies. Key every data lookup on this, and
        /// every runtime identity (registry, World, messages to the client) on <see cref="Identity"/>.
        /// </summary>
        public int ResourceId { get; }

        public bool IsProxyInstance => ResourceId != Identity.Instance;

        /// <summary>
        /// The playfield id the client is told it is in. A door's proxy instance (<see cref="ProxyPlayfieldIds"/>) is
        /// shown as the interior it copies, so the client loads that interior's own data and never sees the instance:
        /// only the server knows the instance apart. Every other playfield is shown as itself.
        /// </summary>
        public int ClientPlayfieldId => ProxyPlayfieldIds.IsProxy(Identity.Instance)
            || RaidPlayfieldIds.TryGetResource(Identity.Instance, out _) && !UsesPrivateProxy
            ? ResourceId : Identity.Instance;

        internal bool UsesPrivateProxy => MetaData?.RaidInstance is { EntryLine: > 0 }
            && RaidPlayfieldIds.TryGetResource(Identity.Instance, out int model) && model == ResourceId;

        internal CityHouseSnapshot.Admission? City { get; }

        internal bool AllowsCityAdmission(Data.OrganizationRecord? organization)
            => CityHouseSnapshot.Allows(Identity.Instance, City, organization);

        // A saved city is private. The sole unconditional walk-out, if present, establishes
        // a public landing without granting any access to the city or guessing a save point.
        internal bool TryResolveCityExit(out PortalDestination route, out AORebirth.Core.Vector.Vector3 landing)
        {
            route = default;
            landing = default!;
            if (City == null || Geometry.Dynels?.Dynels is not { } placements)
                return false;

            var door = placements.SingleOrDefault(d => d.IdentityType == (int)IdentityType.Door);
            if (door == null || DynelEventSpells.ReadWalkIn(door) is not [var action]
                || !action.Is(AORebirth.Enums.FunctionType.LineTeleport) || action.Requirements.Count != 0
                || !PortalDoorLandingResolver.TryReadPortal(door, out route)
                || route.Kind != PortalLandingKind.DestinationLine || route.DestinationIndex == 0
                || route.PlayfieldId is <= 0 or > ushort.MaxValue || route.PlayfieldId == ResourceId
                || route.DestinationKey != ((route.DestinationIndex << 16) | route.PlayfieldId))
                return false;

            var target = _gameData.GetPlayfieldMetaData(route.PlayfieldId);
            return target is { RaidInstance: null, DestinationLineClearances: { } lines }
                && lines.ContainsKey(route.DestinationIndex)
                && PortalDoorLandingResolver.TryResolveLineLanding(DestinationsCatalog.Instance, route.PlayfieldId,
                    route.DestinationIndex, out landing, out _, target);
        }

        internal Identity ClientProxy => new()
        {
            Type = UsesPrivateProxy || City != null ? IdentityType.PlayfieldDoor : IdentityType.Playfield1,
            Instance = UsesPrivateProxy || City != null ? ResourceId : ClientPlayfieldId
        };

        internal int ClientProxyServer => UsesPrivateProxy ? 2 : 0;

        /// <summary>The walk-in door a proxy instance was entered through (full dynel instance); 0 for an ordinary playfield.</summary>
        public int ProxySourceDoorInstance { get; }

        protected IZoneLogger Logger => _logger;

        /// <summary>Null for playfields with no extracted GameData; those resolve to an indoor layout.</summary>
        public PlayfieldMetaData? MetaData { get; }

        // NPCs bind the current combat catalog on entry, including private copies of this map.
        internal bool SuppressNpcCombatRegen => PlayfieldEntryFlags.ExpansionPlayfield(MetaData) == 1
            && MonsterCombatRulesCatalog.For(GetRequiredService<IGameData>().RootPath).SuppressShadowlandsCombatRegen(ResourceId);

        /// <summary>Parsed Walls.dat / Dynels.dat / Doors.dat / Collision.dat; members null when files are missing.</summary>
        public PlayfieldGeometryData Geometry { get; }

        /// <summary>Null when the playfield is a style template or GameData has no usable Navmesh.dat.</summary>
        public NavMeshPathfinder? Pathfinder { get; private set; }

        /// <summary>Suppression gas per zone, from the resource playfield's Districts.json.</summary>
        public DistrictFightModes FightModes { get; }

        /// <summary>
        /// The fight mode where <paramref name="dynel"/> stands: its locality cell is the client's zone (an outdoor
        /// 40 m cell or an indoor room).
        /// </summary>
        public FightMode FightModeOf(Dynel dynel) => FightModes.At(ZoneOf(dynel));

        /// <summary>The client's zone <paramref name="dynel"/> stands in: its locality cell, or -1 off the grid.</summary>
        public int ZoneOf(Dynel dynel)
        {
            ArgumentNullException.ThrowIfNull(dynel);
            return dynel.Cell?.Id
                ?? (GetService<PlayfieldLocality>()?.Grid.TryGetCellId(dynel.Position, out int cellId) == true ? cellId : -1);
        }

        // Resolve the optional clearance only on the actual receiving world. An intrazone
        // line or a different copy of the same resource retains its original landing.
        internal bool TryPlaceOnLine(DestinationsCatalog destinations, byte line, ref AORebirth.Core.Vector.Vector3 landing)
        {
            if (MetaData?.DestinationLineClearances?.ContainsKey(line) != true)
                return true;
            if (!PortalDoorLandingResolver.TryResolveLineLanding(destinations, ResourceId, line,
                    out var at, out _, MetaData))
                return false;
            // The authored line can be higher than the ordinary movement snap tolerance.
            if (!TrySnapFeetToFloor(at, out landing)
                && WorldAccess.Instance?.TryRaycastDown(at, Movement.MovementConfig.VoidProbeDepth, out landing) != true)
                return false;
            if (UsesPrivateProxy)
                landing = InstanceStandingPosition(landing);
            return true;
        }

        // Private door arrivals and summoned occupants stand one centimetre above the collision
        // surface, as with generated dungeon entries. The N3 localizer still carries the native target.
        internal static AORebirth.Core.Vector.Vector3 InstanceStandingPosition(AORebirth.Core.Vector.Vector3 floor)
            => new(floor.x, floor.yf + 0.01f, floor.z);

        internal AORebirth.Core.Vector.Vector3 SnapInstanceReturn(AORebirth.Core.Vector.Vector3 target)
            => TrySnapFeetToFloor(target, out var floor) ? InstanceStandingPosition(floor) : target;

        public bool TrySnapFeetToFloor(
            AORebirth.Core.Vector.Vector3 position,
            out AORebirth.Core.Vector.Vector3 floor)
        {
            ArgumentNullException.ThrowIfNull(position);
            WorldSimulation.PlayfieldWorldSimulation? world = WorldAccess.Instance;
            if (world != null && world.TrySnapToFloor(position, out floor))
                return true;

            floor = new AORebirth.Core.Vector.Vector3(position.x, position.y, position.z);
            return false;
        }

        /// <summary>
        /// Same XZ; Y becomes the walkable floor when the world knows one.
        /// </summary>
        public AORebirth.Core.Vector.Vector3 SnapFeetToFloor(AORebirth.Core.Vector.Vector3 position)
        {
            if (TrySnapFeetToFloor(position, out AORebirth.Core.Vector.Vector3 floor))
                return floor;

            return new AORebirth.Core.Vector.Vector3(position.x, position.y, position.z);
        }

        /// <summary>
        /// Places an NPC on the walkable surface at spawn. The authored spot wins: when the collision
        /// floor is right under it the NPC stands there, same XZ, even off the navmesh. Recast erodes
        /// walkable area by the agent radius, so a spawn at a bridge edge or behind a desk has no
        /// polygon under it; snapping to the mesh there dropped the NPC to the ground below or pulled
        /// it through the obstacle. Only a spawn with no floor near it falls back to the navmesh.
        /// </summary>
        public AORebirth.Core.Vector.Vector3 SnapNpcSpawn(AORebirth.Core.Vector.Vector3 position)
        {
            ArgumentNullException.ThrowIfNull(position);
            var at = new AORebirth.Core.Vector.Vector3(position.x, position.y, position.z);
            if (TrySnapFeetToFloor(at, out AORebirth.Core.Vector.Vector3 authored))
                return authored;

            var spawn = new System.Numerics.Vector3((float)position.x, (float)position.y, (float)position.z);
            // Straight down first: a spawn placed above its floor belongs on the first surface under it,
            // not on a nearer ledge beside it. Only with nothing below does the nearest polygon win.
            if (Pathfinder != null
                && (Pathfinder.TrySnapDown(spawn, NavMeshPathfinder.SpawnSnapExtent, out System.Numerics.Vector3 snapped)
                    || Pathfinder.TrySnap(spawn, NavMeshPathfinder.SpawnSnapExtent, out snapped)))
                at = new AORebirth.Core.Vector.Vector3(snapped.X, snapped.Y, snapped.Z);

            return SnapFeetToFloor(at);
        }

        /// <summary>Zoning needs the destination playfield's geometry, not just this one's.</summary>
        protected IGameData GameData => _gameData;

        /// <summary>Item definitions, including vicinity spells that live on the template rather than the placement.</summary>
        protected IItemTemplateCatalog ItemTemplates => _playfieldManager.ItemTemplates;

        /// <summary>Optional world simulation assigned by <see cref="ACGPlayfield.Build"/>.</summary>
        public WorldSimulationAccess WorldAccess =>
            _serviceProvider.GetRequiredService<WorldSimulationAccess>();

        /// <summary>
        /// False when the playfield built with no collision at all (no terrain, no surfaces, no dungeon rooms): a
        /// character sent there has nothing to stand on, so movers refuse the trip (<see cref="RefuseArrivalWithoutCollision"/>).
        /// </summary>
        public bool HasCollision => WorldAccess.Instance?.Surface != null;

        /// <summary>
        /// True, after telling <paramref name="player"/> and logging it, when this playfield has no collision and the
        /// move here must not start. False when the playfield can be entered.
        /// </summary>
        public bool RefuseArrivalWithoutCollision(Player player)
        {
            ArgumentNullException.ThrowIfNull(player);
            if (HasCollision)
                return false;

            _logger.Warn(string.Format(CultureInfo.InvariantCulture,
                "Refused transfer of character {0} to playfield {1} (resource {2}): it has no collision geometry",
                player.Identity.Instance, Identity.Instance, ResourceId));
            ClientFeedback.SendFormatted(player, ClientFeedback.PlainText,
                "This area did not load properly and can't be entered right now.");
            return true;
        }

        protected void RegisterWorldServices(WorldSimulation.PlayfieldWorldSimulation world)
        {
            ArgumentNullException.ThrowIfNull(world);
            WorldAccess.Instance = world;
        }

        /// <summary>
        /// Builds a PlayfieldAnarchyF login packet for this playfield.
        /// Preserve existing defaults for resources without authored world coordinates.
        /// </summary>
        public virtual PlayfieldAnarchyFMessage CreatePlayfieldAnarchyFMessage(Vector3 characterCoordinates)
        {
            int[]? world = MetaData?.WorldCoordinates;
            byte[]? generator = City?.Generator;
            if (UsesPrivateProxy)
            {
                // Native single-model generator. The live instance is carried separately in PlayfieldId2.
                generator = new byte[20];
                BinaryPrimitives.WriteInt32BigEndian(generator, (int)IdentityType.PrivatePlayfieldGenerator);
                BinaryPrimitives.WriteInt32BigEndian(generator.AsSpan(4), MetaData!.RaidInstance.GeneratorInstance);
                BinaryPrimitives.WriteInt32BigEndian(generator.AsSpan(8), 1);
                BinaryPrimitives.WriteInt32BigEndian(generator.AsSpan(12), 1);
            }

            return new PlayfieldAnarchyFMessage
            {
                Identity = new Identity
                {
                    Type = IdentityType.Playfield2,
                    Instance = ClientPlayfieldId
                },
                CharacterCoordinates = characterCoordinates,
                PlayfieldId1 = ClientProxy,
                Unknown3 = ClientProxyServer,
                GeneratorPayload = generator,
                Unknown4 = City?.OwnerOrganization ?? 0,
                PlayfieldId2 = new Identity
                {
                    Type = IdentityType.Playfield2,
                    Instance = ClientPlayfieldId
                },
                PlayfieldX = UsesPrivateProxy || City != null ? -1 : world?[0] ?? 32321,
                PlayfieldZ = UsesPrivateProxy || City != null ? -1 : world?[1] ?? 26244
            };
        }

        public T GetRequiredService<T>()
            where T : class
            => _serviceProvider.GetRequiredService<T>();

        public T? GetService<T>()
            where T : class
            => _serviceProvider == null ? null : _serviceProvider.GetService<T>();

        /// <summary>
        /// TEMP: Playfield-scoped unique id for WeaponItemFullUpdate Identity.Instance.
        /// Increments on every WIFU build; kept above every inventory item InstanceId.
        /// </summary>
        public int AllocateWeaponInstanceId()
        {
            int id = _nextWeaponInstanceId;
            if (_nextWeaponInstanceId == int.MaxValue)
                _nextWeaponInstanceId = FirstWeaponInstanceId;
            else
                _nextWeaponInstanceId++;

            return id;
        }

        /// <summary>Called from async I/O tasks. Handlers run on the playfield tick thread.</summary>
        public bool TryEnqueue(PlayfieldInboundItem item)
        {
            lock (_lifecycleSync)
            {
                if (IsDisposed)
                    return false;

                bool accepted = _inbound.TryEnqueue(item);
                if (accepted && (item is PendingSpawnInboundItem or PendingReconnectInboundItem
                    or TransferDepartureInboundItem or TransferArrivalInboundItem or TransferReturnInboundItem))
                    _emptySinceUtc = null;
                return accepted;
            }
        }

        internal PlayfieldAdmission? TryAcquireAdmission()
        {
            lock (_lifecycleSync)
            {
                if (IsDisposed)
                    return null;

                _admissions++;
                _emptySinceUtc = null;
                return new PlayfieldAdmission(this);
            }
        }

        internal void ReleaseAdmission()
        {
            lock (_lifecycleSync)
            {
                _admissions--;
                _emptySinceUtc = null;
                ReleaseVacantTeamOwnershipLocked();
            }
        }

        internal void ReleaseVacantTeamOwnership()
        {
            if (!AORebirth.World.Contracts.RaidPlayfieldIds.TryGetResource(Identity.Instance, out _))
                return;
            lock (_lifecycleSync)
                ReleaseVacantTeamOwnershipLocked();
        }

        private void ReleaseVacantTeamOwnershipLocked()
        {
            if (AORebirth.World.Contracts.RaidPlayfieldIds.TryGetResource(Identity.Instance, out _)
                && _admissions == 0 && _incomingTransfers.IsEmpty && _outgoingTransfers.IsEmpty && !_dynelRegistry.HasPlayers())
                _playfieldManager.ReleaseVacantTeamPlayfield(Identity.Instance);
        }

        internal bool TryBeginIdleRetirement(DateTime nowUtc, TimeSpan emptyLifetime, Func<bool>? retain = null)
        {
            // Ticks may acquire the manager lock. The sweeper must reach this method without it.
            lock (_tickSync)
            lock (_lifecycleSync)
            {
                if (IsDisposed)
                    return false;

                if (_admissions != 0 || !_incomingTransfers.IsEmpty || !_outgoingTransfers.IsEmpty
                    || _dynelRegistry.HasPlayers())
                {
                    _emptySinceUtc = null;
                    return false;
                }

                if (_emptySinceUtc is not DateTime since || nowUtc < since)
                {
                    since = nowUtc;
                    _emptySinceUtc = since;
                }

                // NPC work may defer a release, but only player activity restarts the empty grace.
                if (nowUtc - since < emptyLifetime || retain?.Invoke() == true
                    || _inbound.HasPendingItems || !_pendingStatRebases.IsEmpty
                    || GetRequiredService<HashSpawnSystem>().HasPendingLifecycleWrites)
                    return false;

                _retiring = true;
                return true;
            }
        }

        internal Task IdleRetirementCompleted => _idleRetirementCompleted.Task;

        private sealed class EncounterLifecycleDrainException()
            : InvalidOperationException("An encounter lifecycle write failed during Zone ownership.");

        internal Task DrainSpawnLifecyclesAsync()
        {
            if (IsDisposed || !GetRequiredService<HashSpawnSystem>().HasEncounterLifecycles
                && !_dynelRegistry.HasPlayers())
                return Task.CompletedTask;

            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return PostAction(() => _spawnLifecycleDrain = completion) ? completion.Task : Task.CompletedTask;
        }

        internal void CompleteIdleRetirement(Exception? failure = null)
        {
            if (failure == null)
            {
                _idleRetirementCompleted.TrySetResult();
            }
            else
            {
                _idleRetirementCompleted.TrySetException(failure);
            }
        }

        /// <summary>True on a thread inside any playfield's tick.</summary>
        internal static bool IsOnTickThread => t_ticking != 0;

        [ThreadStatic]
        static int t_ticking;

        /// <summary>True when the calling thread is inside this playfield's tick.</summary>
        internal bool IsTickHeldByCurrentThread => _tickSync.IsHeldByCurrentThread;

        internal void RequireTick()
        {
            if (!_tickSync.IsHeldByCurrentThread)
                throw new InvalidOperationException("This work requires the owning playfield tick.");
        }

        /// <summary>
        /// Runs <paramref name="action"/> on this playfield's tick: now when the caller is already on it, otherwise on the
        /// next drain. Never takes the tick lock from the calling thread. False when the playfield no longer accepts work.
        /// </summary>
        internal bool Dispatch(Action action)
        {
            ArgumentNullException.ThrowIfNull(action);
            if (_tickSync.IsHeldByCurrentThread)
            {
                action();
                return true;
            }

            return TryEnqueue(new PlayfieldActionInboundItem { Action = action });
        }

        /// <summary>Queues <paramref name="action"/> for the next drain even on the tick, so it runs after the current stat write.</summary>
        internal bool PostAction(Action action)
        {
            ArgumentNullException.ThrowIfNull(action);
            return TryEnqueue(new PlayfieldActionInboundItem { Action = action });
        }

        // Team projections may originate on another playfield. Never enter the
        // recipient tick lock synchronously while the caller owns another tick.
        public void DispatchPlayerProjection(Player player, Action projection)
        {
            if (_tickSync.IsHeldByCurrentThread && ReferenceEquals(player.Playfield, this))
            {
                projection();
                return;
            }
            TryEnqueue(new PlayerProjectionInboundItem { Player = player, Projection = projection });
        }

        internal bool IsDisposed => _disposed || _retiring;
        internal void NotifyTransportDisconnected(Player player, IZoneSession session)
            => _playfieldManager.Teams.OnTransportDisconnected(player, session,
                _playfieldManager.QuestDungeons?.PendingTeamRevocation(player, session));
        internal void RequireTransferTick()
        {
            if (!_tickSync.IsHeldByCurrentThread)
                throw new InvalidOperationException("Transfer world changes require the owning playfield tick.");
        }

        internal bool IsAuthoritativePlayer(Player player) =>
            _playfieldManager.FindPlayer(player.Identity.Instance, out Player current) && ReferenceEquals(current, player);

        internal bool ScheduleTransfer(PlayfieldTransfer transfer)
        {
            lock (_lifecycleSync)
            {
                if (IsDisposed)
                    return false;

                _outgoingTransfers.TryAdd(transfer, 0);
                // Even an owner-tick request is queued: departure must take PersistenceGate first.
                if (!_inbound.TryEnqueue(new TransferDepartureInboundItem(transfer)))
                {
                    _outgoingTransfers.TryRemove(transfer, out _);
                    return false;
                }

                _emptySinceUtc = null;
                return true;
            }
        }

        internal bool QueueTransferArrival(PlayfieldTransfer transfer)
        {
            lock (_lifecycleSync)
            {
                if (IsDisposed)
                    return false;

                _incomingTransfers.TryAdd(transfer, 0);
                if (!_inbound.TryEnqueue(new TransferArrivalInboundItem(transfer)))
                {
                    _incomingTransfers.TryRemove(transfer, out _);
                    return false;
                }

                _emptySinceUtc = null;
                return true;
            }
        }

        internal void QueueTransferReturn(PlayfieldTransfer transfer) =>
            TryEnqueue(new TransferReturnInboundItem(transfer));
        internal void ForgetOutgoingTransfer(PlayfieldTransfer transfer)
        {
            lock (_lifecycleSync)
            {
                _outgoingTransfers.TryRemove(transfer, out _);
                _emptySinceUtc = null;
                ReleaseVacantTeamOwnershipLocked();
            }
        }

        internal void ForgetIncomingTransfer(PlayfieldTransfer transfer)
        {
            lock (_lifecycleSync)
            {
                _incomingTransfers.TryRemove(transfer, out _);
                _emptySinceUtc = null;
            }
        }

        /// <summary>Destination-owner operation only; the caller must queue across playfields.</summary>
        public void ArriveTransferredPlayer(Player player, AORebirth.Core.Vector.Vector3 position)
        {
            ArgumentNullException.ThrowIfNull(player);
            ArgumentNullException.ThrowIfNull(position);

            RequireTransferTick();
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (!_dynelRegistry.TryRegister(player))
                throw new InvalidOperationException("Transfer destination identity is already occupied.");
            GetRequiredService<SpawnService>().ArriveFromTransfer(player, position);
            _playfieldManager.RecordRaidArrival(Identity.Instance, player);
        }

        /// <summary>Soft-leave for playfield transfer. Must run on this playfield's tick thread.</summary>
        public void LeaveTransferredPlayer(Player player)
        {
            ArgumentNullException.ThrowIfNull(player);
            RequireTransferTick();
            GetRequiredService<SpawnService>().LeaveForTransfer(player);
        }

        internal void RemovePartialTransferArrival(Player player)
        {
            RequireTransferTick();
            // Pets that arrived with it leave again, so the source can take them back along with it.
            GetRequiredService<Pets.PetService>().LeaveWithOwner(player);
            if (_dynelRegistry.TryGet(player.Identity, out Dynel? current) && ReferenceEquals(current, player))
            {
                GetRequiredService<PlayfieldLocality>().UnregisterDynel(player);
                _dynelRegistry.UnregisterExact(player);
            }
            if (ReferenceEquals(player.Playfield, this)) player.Playfield = null;
        }

        internal bool CanRestoreTransfer(Player player) =>
            (_playfieldManager.FindPlayer(player.Identity.Instance, out Player current) ? ReferenceEquals(current, player) : _disposed)
            && (!_dynelRegistry.TryGet(player.Identity, out Dynel? resident) || ReferenceEquals(resident, player));

        internal void RestoreTransfer(Player player, AORebirth.Core.Vector.Vector3 origin, AORebirth.Core.Vector.Quaternion heading)
        {
            RequireTransferTick();
            // Shutdown also restores pending departures before its ordinary snapshot/logout pass.
            GetRequiredService<SpawnService>().ArriveFromTransfer(player, origin);
            player.Motor.Warp(origin, heading);
        }

        internal void RefreshReturnedTransfer(Player player) =>
            GetRequiredService<PlayfieldLocality>().ActivatePlayerVisibility(player);

        internal void AbandonDetachedTransfer(Player player, IZoneSession oldSession)
        {
            RequireTransferTick();
            // An abandoned aggregate leaves no pets behind, in this world or in transit.
            GetRequiredService<Pets.PetService>().DismissAll(player, "owner abandoned", charmTurnsOnOwner: false);
            // A replacement identity must never receive an old aggregate's snapshot or unregister.
            player.QuarantinePersistence();
            _playfieldManager.Teams.DetachPlayer(player);
            if (ReferenceEquals(player.Session, oldSession)) player.EnterLinkDead(PlayfieldManager.ResolveLinkDeadTimeout());
            if (ReferenceEquals(oldSession.Player, player))
            { oldSession.UnbindPlayer(); oldSession.Close(); }
            _playfieldManager.UnregisterPlayer(player);
            player.ReleaseOnlineOwnership();
        }

        internal void ReportTransferFailure(Player player, Exception exception) =>
            _logger.Error(exception, "Transfer failed for character " + player.Identity.Instance.ToString(CultureInfo.InvariantCulture));

        public void Dispose()
        {
            lock (_lifecycleSync)
            {
                if (_disposed)
                    return;

                _disposed = true;
            }

            _heartBeat?.Dispose();
            _heartBeat = null;

            lock (_tickSync)
            {
                SpawnService spawn = _serviceProvider.GetRequiredService<SpawnService>();
                spawn.ClearEquipmentDeathSpawns();
                spawn.ClearQuestEncounters();
                foreach (PlayfieldTransfer transfer in _incomingTransfers.Keys) transfer.RequestReturn();
                foreach (PlayfieldTransfer transfer in _outgoingTransfers.Keys) transfer.SourceShutdown();
                _playfieldManager.Knubot?.Shutdown(this);
                GetRequiredService<ZoneEngine_New.Core.Missions.QuestPropService>().Shutdown();
                GetRequiredService<AreaTriggerService>().Dispose();
                Player[] remaining = [.. _dynelRegistry.PlayerEntities()];
                foreach (Player player in remaining)
                {
                    try
                    {
                        spawn.LogoutPlayer(player);
                    }
                    catch (Exception exception)
                    {
                        _logger.Error(
                            exception,
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "Shutdown logout failed for character {0}",
                                player.Identity.Instance));
                    }
                }

                GetRequiredService<NpcContentActivationService>().Shutdown();
                _pendingStatRebases.Clear();
                _dynelRegistry.Clear();
            }

            OnDispose();
            Pathfinder?.Dispose();
            Pathfinder = null;
            _serviceProvider.Dispose();
        }

        protected virtual void OnDispose()
        {
        }

        private readonly ConcurrentDictionary<Character, byte> _pendingStatRebases = new();

        public void QueueRebase(Character character)
        {
            ArgumentNullException.ThrowIfNull(character);
            lock (_lifecycleSync)
            {
                if (IsDisposed || !ReferenceEquals(character.Playfield, this))
                    return;

                _pendingStatRebases.TryAdd(character, 0);
            }
        }

        /// <summary>Settles an actor's queued stat changes before an arrival snapshot. Does not send Stat packets.</summary>
        internal bool RebasePendingStats(Character character)
        {
            RequireTick();
            if (!_pendingStatRebases.TryRemove(character, out _) || !ReferenceEquals(character.Playfield, this))
                return false;

            character.RebaseStats();
            return true;
        }

        private void DrainRebases()
        {
            foreach (Character character in _pendingStatRebases.Keys)
            {
                try
                {
                    if (RebasePendingStats(character))
                        character.FlushDirtyStats();
                }
                catch (Exception exception)
                {
                    _logger.Error(exception, $"Stat rebase failed for character {character.Identity.Instance}");
                }
            }
        }

        public void Tick(double deltaTime)
        {
            if (IsDisposed)
                return;

            ZoneEngine_New.Core.Metrics.TickStallWatch.BeginTick(Identity.Instance, TickRate > 0 ? 1000.0 / TickRate : 0);
            try { TickCore(deltaTime); }
            finally { ZoneEngine_New.Core.Metrics.TickStallWatch.EndTick(); }
        }

        private void TickCore(double deltaTime)
        {
            long tickStart = Stopwatch.GetTimestamp();
            lock (_tickSync)
            {
                if (IsDisposed)
                    return;

                t_ticking++;
                try { TickLocked(deltaTime); }
                finally { t_ticking--; }
            }

            _metrics.TickExecution.Record(ElapsedMilliseconds(tickStart));
        }

        private void TickLocked(double deltaTime)
        {
            {
                SpawnService spawn = _serviceProvider.GetRequiredService<SpawnService>();
                GetRequiredService<HashSpawnSystem>().RefreshSeasonalEvents();
                ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("inbound.drain");
                _inbound.Drain(_router, spawn, this);
                if (_spawnLifecycleDrain is { } drain)
                {
                    // During shutdown keep dispatching persistence acknowledgements without
                    // advancing combat or scheduling a new spawn.
                    HashSpawnSystem lifecycles = GetRequiredService<HashSpawnSystem>();
                    if (!lifecycles.HasPendingLifecycleWrites
                        && !_dynelRegistry.PlayerEntities().Any(player => player.SaveState.ProgressionPending))
                    {
                        if (lifecycles.HasFaultedLifecycle)
                            drain.TrySetException(new EncounterLifecycleDrainException());
                        else
                            drain.TrySetResult();
                    }
                    return;
                }
                ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("spawn.tick");
                GetRequiredService<HashSpawnSystem>().TickScheduledEncounters();
                spawn.Tick(deltaTime);
                ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("npc.activation");
                GetRequiredService<NpcContentActivationService>().Tick();
                ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("inventory.moves");
                _inventoryMoves.Tick(this, deltaTime);
                ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("itemuse");
                GetRequiredService<ItemUseService>().Tick(deltaTime);
                ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("static.triggers");
                GetRequiredService<AreaTriggerService>().Tick(deltaTime);
                ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("trades");
                _trades.Tick(this, deltaTime);

                WorldSimulation.PlayfieldWorldSimulation? world = WorldAccess.Instance;
                if (world != null)
                {
                    ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("world.softtriggers");
                    long worldStart = Stopwatch.GetTimestamp();
                    world.TickSoftTriggers(this, deltaTime);
                    _metrics.WorldSimTick.Record(ElapsedMilliseconds(worldStart));
                }

                ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("locality");
                _serviceProvider.GetRequiredService<PlayfieldLocality>().Tick(deltaTime);
                if (Pathfinder is { } finder)
                {
                    ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("navmesh.prefetch");
                    _dynelRegistry.CopyPlayers(_tickPlayers);
                    foreach (Player player in _tickPlayers)
                    {
                        if (player.Session == null)
                            continue;
                        AORebirth.Core.Vector.Vector3 at = player.Position;
                        finder.Prefetch(new System.Numerics.Vector3((float)at.x, (float)at.y, (float)at.z));
                    }

                    ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("navmesh.sweep");
                    finder.Tick();
                }
                ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("stats.rebase");
                DrainRebases();
                ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("knubot");
                _playfieldManager.Knubot?.Tick(this);
                ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("checkpoint");
                _dynelRegistry.CopyPlayers(_tickPlayers);
                foreach (Player player in _tickPlayers)
                {
                    if (!ReferenceEquals(player.Playfield, this))
                        continue;
                    if (MetaData?.RaidInstance is { TeamOnly: true, EntryLine: > 0 } policy && UsesPrivateProxy)
                        _playfieldManager.CheckPrivateTeam(this, player, policy);
                    _playfieldManager.WorldKillXp?.CheckForStall(player);
                    _characterSnapshot.CheckpointIfDue(player);
                }

                ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("org.tax");
                if (_playfieldManager.OrgTax is { } orgTax)
                {
                    DateTime utcNow = DateTime.UtcNow;
                    foreach (Player player in _tickPlayers)
                    {
                        if (ReferenceEquals(player.Playfield, this))
                            orgTax.Tick(player, utcNow);
                    }
                }

                if (_playfieldManager.ModuleWorld is { } moduleWorld)
                {
                    ZoneEngine_New.Core.Metrics.TickStallWatch.Stage("modules.world");
                    moduleWorld.OnTick(this);
                }
            }
        }

        private static double ElapsedMilliseconds(long startTimestamp)
        {
            long elapsed = Stopwatch.GetTimestamp() - startTimestamp;
            return elapsed * 1000.0 / Stopwatch.Frequency;
        }

        static NavMeshPathfinder? TryLoadPathfinder(string gameDataRoot, int playfieldId, IZoneLogger logger)
        {
            if (NavMeshPathfinder.TryLoad(gameDataRoot, playfieldId, out NavMeshPathfinder? pathfinder, out string? failure)
                && pathfinder != null)
            {
                logger.Info(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Playfield navmesh indexed id={0} islands={1} tiles={2} polys={3}",
                        playfieldId,
                        pathfinder.IslandCheckEnabled ? pathfinder.IslandCount.ToString(CultureInfo.InvariantCulture) : "off(off-mesh links)",
                        pathfinder.Residency.IndexedTiles,
                        pathfinder.Residency.TotalPolys));
                return pathfinder;
            }

            string reason = "invalid";
            if (DungeonPlayfieldKinds.IsStyleTemplate(gameDataRoot, playfieldId))
                reason = "template";
            else if (!File.Exists(Path.Combine(gameDataRoot, GameDataPaths.PlayfieldNavMeshRelativePath(playfieldId))))
                reason = "missing";

            if (failure != null)
            {
                logger.Warn(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Playfield navmesh skipped id={0} reason=invalid detail={1}",
                        playfieldId,
                        failure));
                return null;
            }

            logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Playfield navmesh skipped id={0} reason={1}",
                    playfieldId,
                    reason));
            return null;
        }

        private IServiceCollection BuildServices()
        {
            IServiceCollection services = new ServiceCollection();

            services.AddSingleton(this);
            services.AddSingleton(_logger);
            services.AddSingleton(_playfieldManager);
            if (_playfieldManager.SpawnLifecycle is { } spawnLifecycle)
                services.AddSingleton(spawnLifecycle);
            if (_playfieldManager.ShadowlandsTravel is { } shadowlandsTravel)
                services.AddSingleton(shadowlandsTravel);
            services.AddSingleton(_playfieldManager.Teams);
            services.AddSingleton(_playfieldManager.AuthoredQuests);
            if (_playfieldManager.Vicinity != null)
                services.AddSingleton(_playfieldManager.Vicinity);
            if (_playfieldManager.Quests != null)
            {
                services.AddSingleton(_playfieldManager.Quests);
                services.AddSingleton<Quests.IMissionObjectiveModule>(_playfieldManager.Quests.MissionObjectives);
            }
            if (_playfieldManager.QuestDungeons != null)
                services.AddSingleton(_playfieldManager.QuestDungeons);
            if (_playfieldManager.MissionLifecycle != null)
                services.AddSingleton(_playfieldManager.MissionLifecycle);
            if (_playfieldManager.Knubot != null)
                services.AddSingleton(_playfieldManager.Knubot.Catalog);
            if (_playfieldManager.NpcScripts != null)
                services.AddSingleton(_playfieldManager.NpcScripts);
            if (_playfieldManager.OrgMembership != null)
                services.AddSingleton(_playfieldManager.OrgMembership);
            if (_playfieldManager.PlayedClock != null)
                services.AddSingleton(_playfieldManager.PlayedClock);
            if (_playfieldManager.Gameplay != null)
                services.AddSingleton(_playfieldManager.Gameplay);
            if (_playfieldManager.ModuleEvents != null)
                services.AddSingleton(_playfieldManager.ModuleEvents);
            services.AddSingleton(_playfieldManager.ItemTemplates);
            services.AddSingleton(_playerHydrator);
            services.AddSingleton(_gameData);
            services.AddSingleton<ZoneEngine_New.Core.GameData.PvpLegacyTitleCatalog>();
            services.AddSingleton(_items);
            services.AddSingleton(_hashItems);
            services.AddSingleton(_inventoryRepository);
            services.AddSingleton(_instanceIds);
            if (_playfieldManager.InventoryActions is { } inventoryActions)
                services.AddSingleton(inventoryActions);
            services.AddSingleton(_inventoryMoves);
            services.AddSingleton(_inventoryFlush);
            services.AddSingleton(_trades);
            services.AddSingleton<IShopTradeLifecycle>(_trades);
            services.AddSingleton(_characterSnapshot);
            services.AddSingleton(new WorldSimulationAccess());
            services.Add(new ServiceDescriptor(typeof(Identity), Identity));
            if (MetaData != null)
            {
                services.AddSingleton(MetaData);
            }

            services.AddSingleton(Geometry);
            if (Geometry.Walls != null)
                services.AddSingleton(Geometry.Walls);
            if (Geometry.Dynels != null)
                services.AddSingleton(Geometry.Dynels);
            if (Geometry.Doors != null)
                services.AddSingleton(Geometry.Doors);
            if (Geometry.Collision != null)
                services.AddSingleton(Geometry.Collision);

            services.AddSingleton<IUploadedNanoRepository, MySqlUploadedNanoRepository>();
            services.AddSingleton<DynelRegistry>();
            services.AddSingleton<PlayfieldLocality>(_ =>
            {
                var locality = new PlayfieldLocality(Identity.Instance, MetaData);
                DungeonWorldLayout? layout = DungeonPlayfieldBinder.TryBuild(
                    _gameData.RootPath,
                    ResourceId,
                    generator: null,
                    _logger);
                if (layout != null)
                    locality.ApplyDungeonRooms(layout);
                return locality;
            });
            services.AddSingleton<SpawnService>();
            services.AddSingleton(_ => StaticObjectStateMachineCatalog.Load(_gameData.RootPath, _logger));
            services.AddSingleton<AreaTriggerService>();
            services.AddSingleton<ZoneEngine_New.Core.Ai.ReachMaps>();
            services.AddSingleton(provider => new Pets.PetService(this, _gameData, _logger));
            services.AddSingleton(_shopDao);
            services.AddSingleton<NpcContentActivationService>();
            services.AddSingleton<ZoneEngine_New.Core.Missions.QuestPropService>();
            services.AddSingleton<HashSpawnSystem>();
            services.AddSingleton<ItemUseService>();
            return services;
        }
    }
}
