namespace ZoneEngine_New.Core.Playfield.Locality
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    using SmokeLounge.AOtomation.Messaging.GameData;

    using Utility;

    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Metrics;

    internal enum CellHeat
    {
        Asleep = 0,
        Cold = 1,
        Warm = 2,
        Hot = 3
    }

    /// <summary>
    /// Outdoor cell tick cadence by heat tier. Indoor and disabled-heat paths tick every dynel every heartbeat.
    /// Warm/Cold pass accumulated wall-clock delta since the cell's last successful tick.
    /// Cells default Asleep until Hot/Warm (player proximity or forced hot); Cold is only the
    /// post-Hot/Warm cooldown before sleep, except the cells of living vendors and scripted NPCs, which stay Cold.
    /// Heat candidates = occupied ∪ spawn-bearing ∪ cells
    /// within Warm range of connected players (so empty neighbor heat transitions are tracked).
    /// </summary>
    internal sealed class CellHeatScheduler
    {
        private readonly int _playfieldId;
        private readonly CellGrid _grid;
        private readonly LocalityPolicy _policy;
        private readonly Dictionary<int, DateTime> _coldSinceUtcByCell = new();
        private readonly Dictionary<int, DateTime> _lastTickUtcByCell = new();
        private readonly Dictionary<int, CellHeat> _heatByCell = new();

        internal bool IsCellAsleep(int cellId) => _heatByCell.GetValueOrDefault(cellId) == CellHeat.Asleep;
        private readonly HashSet<int> _spawnCellIds = new();

        /// <summary>Spawn cells with a scripted NPC's point: Cold from load, whether or not the NPC is up.</summary>
        private readonly HashSet<int> _scriptedSpawnCellIds = new();
        private readonly List<int> _playerCells = new();
        private readonly HashSet<int> _forcedHotCells = new();
        private readonly HashSet<int> _vendorCells = new();

        /// <summary>Cells a living scripted NPC is in: Cold, but they only spawn when something else keeps them awake.</summary>
        private readonly HashSet<int> _scriptedNpcCells = new();
        private readonly List<int> _heatCellBuffer = new();
        private readonly List<int> _neighborBuffer = new();
        private readonly List<Dynel> _tickDynelBuffer = new();
        private readonly HashSet<Dynel> _updatedDynels = new(ReferenceEqualityComparer.Instance);
        // Per-tick scratch sets, kept so their arrays are not reallocated every heartbeat (they were 85% of the
        // engine's steady-state garbage; a playfield tracks thousands of cells).
        private readonly HashSet<int> _connectedPlayerInstances = new();
        private readonly HashSet<int> _seenCells = new();
        private readonly HashSet<int> _collectedCells = new();
        private readonly List<int> _staleCells = new();
        private readonly List<int> _populatedCellBuffer = new();
        private Action<int>? _onCellSleep;
        private Action<int>? _onCellTick;
        private Action? _onIndoorSpawnTick;
        private int _heartbeatCounter;

        internal CellHeatScheduler(int playfieldId, CellGrid grid, LocalityPolicy policy)
        {
            _playfieldId = playfieldId;
            _grid = grid;
            _policy = policy;
        }

        internal void ConfigureSpawnHooks(
            IEnumerable<int> spawnCellIds,
            Action<int> onCellSleep,
            Action<int> onCellTick,
            Action onIndoorSpawnTick,
            IEnumerable<int>? scriptedSpawnCellIds = null)
        {
            ArgumentNullException.ThrowIfNull(spawnCellIds);
            _scriptedSpawnCellIds.Clear();
            foreach (int cellId in scriptedSpawnCellIds ?? [])
                _scriptedSpawnCellIds.Add(cellId);
            ArgumentNullException.ThrowIfNull(onCellSleep);
            ArgumentNullException.ThrowIfNull(onCellTick);
            ArgumentNullException.ThrowIfNull(onIndoorSpawnTick);

            _spawnCellIds.Clear();
            foreach (int cellId in spawnCellIds)
                _spawnCellIds.Add(cellId);

            _onCellSleep = onCellSleep;
            _onCellTick = onCellTick;
            _onIndoorSpawnTick = onIndoorSpawnTick;
        }

        internal void Tick(IEnumerable<Dynel> tracked, double heartbeatDeltaTime)
        {
            _heartbeatCounter++;

            if ((!_grid.IsOutdoor && !_grid.IsDungeon) || !_policy.EnableCellHeatScheduling)
            {
                // Snapshot: Tick may despawn/spawn (death → corpse) and mutate _tracked.
                _tickDynelBuffer.Clear();
                foreach (Dynel dynel in tracked)
                    _tickDynelBuffer.Add(dynel);

                for (int i = 0; i < _tickDynelBuffer.Count; i++)
                {
                    Dynel dynel = _tickDynelBuffer[i];
                    TickStallWatch.BeginDynel("heat.dynel.indoor", dynel);
                    dynel.Tick(heartbeatDeltaTime);
                    TickStallWatch.EndDynel();
                }

                TickStallWatch.Stage("heat.indoorspawn");
                _onIndoorSpawnTick?.Invoke();
                return;
            }

            DateTime now = DateTime.UtcNow;
            TickStallWatch.Stage("heat.context");
            CollectHeatContext(tracked);
            TickStallWatch.Stage("heat.transitions");
            try
            {
                TrackHeatTransitions(now, heartbeatDeltaTime);
            }
            finally
            {
                _updatedDynels.Clear();
            }
        }

        private void CollectHeatContext(IEnumerable<Dynel> tracked)
        {
            _playerCells.Clear();
            _forcedHotCells.Clear();
            _vendorCells.Clear();
            _scriptedNpcCells.Clear();

            HashSet<int> connectedPlayerInstances = _connectedPlayerInstances;
            connectedPlayerInstances.Clear();

            foreach (Dynel dynel in tracked)
            {
                if (dynel is Player player && player.Session != null && player.Cell != null)
                {
                    _playerCells.Add(player.Cell.Id);
                    connectedPlayerInstances.Add(player.Identity.Instance);
                }
            }

            foreach (Dynel dynel in tracked)
            {
                if (dynel.Cell == null)
                    continue;

                if (IsCombatHot(dynel))
                    _forcedHotCells.Add(dynel.Cell.Id);

                // A connected player's pet heats cells like its owner does (hot around it, warm beyond), so it and
                // whatever it fights keep ticking when it is away from the player.
                if (IsPetPinnedToConnectedPlayer(dynel, connectedPlayerInstances) && !_playerCells.Contains(dynel.Cell.Id))
                    _playerCells.Add(dynel.Cell.Id);
                if (dynel is VendingMachine || dynel is NpcCharacter { Shop: not null, IsDead: false })
                    _vendorCells.Add(dynel.Cell.Id);
                // A living NPC that runs a script keeps its cell Cold: it ticks its script once a second and is not
                // despawned by the cell sleeping when no player is near.
                else if (dynel is NpcCharacter { Scripts: not null, IsDead: false })
                    _scriptedNpcCells.Add(dynel.Cell.Id);
            }
        }

        private void TrackHeatTransitions(DateTime now, double heartbeatDeltaTime)
        {
            CollectHeatCells(_heatCellBuffer);
            HashSet<int> seenCells = _seenCells;
            seenCells.Clear();

            foreach (int cellId in _heatCellBuffer)
            {
                seenCells.Add(cellId);
                bool isNewCell = !_heatByCell.TryGetValue(cellId, out CellHeat previousHeat);
                CellHeat heat = ResolveHeat(cellId, out bool heldByScript);

                // Leaving Hot/Warm with no cold timer would resolve Asleep; enter Cold cooldown first.
                if (!isNewCell
                    && (previousHeat == CellHeat.Hot || previousHeat == CellHeat.Warm)
                    && (heat == CellHeat.Asleep || heldByScript))
                {
                    heat = CellHeat.Cold;
                    heldByScript = false;
                }

                if (!isNewCell && previousHeat != heat)
                    LogHeatChange(cellId, previousHeat, heat);

                _heatByCell[cellId] = heat;
                // A cell held only by a passing scripted NPC starts no cooldown: it sleeps as soon as the NPC leaves.
                if (!heldByScript)
                    UpdateColdTimer(cellId, heat, now);

                if (heat == CellHeat.Asleep)
                {
                    if (!isNewCell && previousHeat != CellHeat.Asleep)
                    {
                        TickStallWatch.Stage("heat.cellsleep", cellId);
                        _onCellSleep?.Invoke(cellId);
                    }

                    // Keep last-tick current so wake does not dump the full sleep duration as delta.
                    _lastTickUtcByCell[cellId] = now;
                    continue;
                }

                if (!ShouldTickCell(cellId, heat, now))
                    continue;

                double elapsed = heartbeatDeltaTime;
                if (_lastTickUtcByCell.TryGetValue(cellId, out DateTime lastTick))
                {
                    elapsed = (now - lastTick).TotalSeconds;
                    if (elapsed <= 0.0)
                        elapsed = heartbeatDeltaTime;
                }

                _lastTickUtcByCell[cellId] = now;
                // Not spawned by a scripted NPC walking through: every cell on its route would spawn its mobs for no
                // one, then sleep-despawn them once it moved on.
                if (!heldByScript)
                {
                    TickStallWatch.Stage("heat.cellspawn", cellId);
                    _onCellTick?.Invoke(cellId);
                }

                // Snapshot: Tick may despawn NPCs and spawn corpses into this cell.
                _tickDynelBuffer.Clear();
                _grid.CopyOccupants(cellId, _tickDynelBuffer);

                for (int i = 0; i < _tickDynelBuffer.Count; i++)
                {
                    Dynel dynel = _tickDynelBuffer[i];
                    // A dynel can move into another due cell during its update.
                    if (!_updatedDynels.Add(dynel))
                        continue;

                    TickStallWatch.BeginDynel("heat.dynel", dynel);
                    dynel.Tick(elapsed);
                    TickStallWatch.EndDynel();
                }
            }

            List<int> staleCells = _staleCells;
            staleCells.Clear();
            foreach (int cellId in _heatByCell.Keys)
            {
                if (!seenCells.Contains(cellId) && !_spawnCellIds.Contains(cellId))
                    staleCells.Add(cellId);
            }

            foreach (int cellId in staleCells)
            {
                if (_heatByCell.TryGetValue(cellId, out CellHeat previousHeat)
                    && previousHeat != CellHeat.Asleep)
                {
                    LogHeatChange(cellId, previousHeat, CellHeat.Asleep);
                }

                _heatByCell.Remove(cellId);
                _coldSinceUtcByCell.Remove(cellId);
                _lastTickUtcByCell.Remove(cellId);
            }
        }

        private void CollectHeatCells(List<int> results)
        {
            results.Clear();
            HashSet<int> added = _collectedCells;
            added.Clear();

            _grid.CollectPopulatedCells(_populatedCellBuffer);
            for (int i = 0; i < _populatedCellBuffer.Count; i++)
            {
                if (added.Add(_populatedCellBuffer[i]))
                    results.Add(_populatedCellBuffer[i]);
            }

            foreach (int cellId in _spawnCellIds)
            {
                if (added.Add(cellId))
                    results.Add(cellId);
            }

            // Track empty cells near players so Hot/Warm/Cold transitions are visible without occupants.
            if ((_grid.IsOutdoor || _grid.IsDungeon) && _playerCells.Count > 0)
            {
                foreach (int playerCell in _playerCells)
                {
                    _grid.CollectNeighbors(playerCell, _policy.WarmNeighborLevel, _neighborBuffer);
                    foreach (int neighborId in _neighborBuffer)
                    {
                        if (added.Add(neighborId))
                            results.Add(neighborId);
                    }
                }
            }
        }

        private CellHeat ResolveHeat(int cellId, out bool heldByScript)
        {
            heldByScript = false;
            if (_forcedHotCells.Contains(cellId))
                return CellHeat.Hot;

            int minDistance = int.MaxValue;
            if (_playerCells.Count == 0)
            {
                minDistance = int.MaxValue;
            }
            else
            {
                foreach (int playerCell in _playerCells)
                {
                    int distance = _grid.ChebyshevDistance(cellId, playerCell);
                    if (distance < minDistance)
                        minDistance = distance;
                }
            }

            if (minDistance <= _policy.HotNeighborLevel)
                return CellHeat.Hot;

            if (minDistance <= _policy.WarmNeighborLevel)
                return CellHeat.Warm;

            if (_vendorCells.Contains(cellId) || _scriptedSpawnCellIds.Contains(cellId)) return CellHeat.Cold;

            // No cooling timer → never woken (or fully slept) → Asleep. Cold only while cooling.
            if (_coldSinceUtcByCell.TryGetValue(cellId, out DateTime coldSince)
                && (DateTime.UtcNow - coldSince).TotalSeconds < _policy.CellSleepTimeSeconds)
                return CellHeat.Cold;

            heldByScript = _scriptedNpcCells.Contains(cellId);
            return heldByScript ? CellHeat.Cold : CellHeat.Asleep;
        }

        private void UpdateColdTimer(int cellId, CellHeat heat, DateTime now)
        {
            if (heat == CellHeat.Hot || heat == CellHeat.Warm)
            {
                _coldSinceUtcByCell.Remove(cellId);
                return;
            }

            if (heat == CellHeat.Asleep)
            {
                _coldSinceUtcByCell.Remove(cellId);
                return;
            }

            if (!_coldSinceUtcByCell.ContainsKey(cellId))
                _coldSinceUtcByCell[cellId] = now;
        }

        private bool ShouldTickCell(int cellId, CellHeat heat, DateTime now)
        {
            switch (heat)
            {
                case CellHeat.Asleep:
                    return false;
                case CellHeat.Hot:
                    return true;
                case CellHeat.Warm:
                    return _heartbeatCounter % 2 == 0;
                case CellHeat.Cold:
                    if (!_lastTickUtcByCell.TryGetValue(cellId, out DateTime lastTick))
                        return true;

                    return (now - lastTick).TotalSeconds >= 1.0;
                default:
                    return false;
            }
        }

        private void LogHeatChange(int cellId, CellHeat previousHeat, CellHeat newHeat)
        {
            if (!LogUtil.HasDetail(DebugInfoDetail.Locality))
                return;

            _grid.GetCellCoords(cellId, out int ix, out int iz);

            string coldSuffix = string.Empty;
            if (newHeat == CellHeat.Asleep
                && _coldSinceUtcByCell.TryGetValue(cellId, out DateTime coldSince))
            {
                coldSuffix = string.Format(
                    CultureInfo.InvariantCulture,
                    " (cold for {0:F1}s)",
                    (DateTime.UtcNow - coldSince).TotalSeconds);
            }

            LogUtil.Debug(
                DebugInfoDetail.Locality,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Playfield {0} cell {1} ({2},{3}) heat {4} -> {5}{6}",
                    _playfieldId,
                    cellId,
                    ix,
                    iz,
                    previousHeat,
                    newHeat,
                    coldSuffix));
        }

        private static bool IsCombatHot(Dynel dynel)
        {
            if (dynel.Stats.GetOrZero(CharacterStat.Health) <= 0)
                return false;

            if (dynel is Character { IsDead: false } character && character.FightingTarget.Instance != 0)
                return true;

            if (dynel is NpcCharacter { IsDead: false, IsAiBusy: true })
                return true;

            int selectedTarget = dynel.Stats.Get(CharacterStat.SelectedTarget);
            return !StatCollection.IsUnset(selectedTarget) && selectedTarget != 0;
        }

        private static bool IsPetPinnedToConnectedPlayer(Dynel dynel, HashSet<int> connectedPlayerInstances)
        {
            int petMaster = dynel.Stats.Get(CharacterStat.PetMaster);
            return !StatCollection.IsUnset(petMaster)
                   && petMaster != 0
                   && connectedPlayerInstances.Contains(petMaster);
        }

        private static bool IsVendor(Dynel dynel)
        {
            if (dynel is VendingMachine)
                return true;

            return dynel is NpcCharacter npc && npc.Shop != null && !npc.IsDead;
        }
    }
}
