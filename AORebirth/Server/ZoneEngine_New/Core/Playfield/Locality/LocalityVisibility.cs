namespace ZoneEngine_New.Core.Playfield.Locality
{
    using System;
    using System.Collections.Generic;

    using AORebirth.Modules.Events;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Logging;
    using ZoneEngine_New.Core.Modules;
    using ZoneEngine_New.Core.Network;
    using ZoneEngine_New.Core.Teams;

    /// <summary>
    /// Cell-neighbor interest management: enter via ISpawnable.BuildSpawnMessage, leave via Despawn.
    /// </summary>
    internal sealed class LocalityVisibility
    {
        private readonly CellGrid _grid;
        private readonly LocalityPolicy _policy;
        private readonly HashSet<Dynel> _tracked;
        private readonly Dictionary<ulong, HashSet<ulong>> _visibleSourcesByRecipient = new();
        private readonly Dictionary<ulong, HashSet<ulong>> _visibleRecipientsBySource = new();
        private readonly HashSet<ulong> _initializedRecipients = new();
        private readonly Dictionary<ulong, IZoneSession> _recipientSessions = new();
        private readonly HashSet<ulong> _pendingPlayerVisibility = new();
        private readonly List<Player> _readyPlayers = new();
        private readonly List<int> _neighborBuffer = new();
        private readonly Dictionary<ulong, Dynel> _byIdentity = new();

        // The playfield this locality serves, taken from the first recipient prepared here; module visibility hooks
        // publish on it. Nothing is sent to a client before a recipient is prepared.
        private Playfield? _owner;

        internal LocalityVisibility(CellGrid grid, LocalityPolicy policy, HashSet<Dynel> tracked)
        {
            _grid = grid;
            _policy = policy;
            _tracked = tracked;
        }

        internal void Track(Dynel dynel)
        {
            ulong key = dynel.Identity.Long();
            _byIdentity[key] = dynel;
            if (dynel is Player { ZoneReconnectPending: true })
                _pendingPlayerVisibility.Add(key);
            else
                _pendingPlayerVisibility.Remove(key);
        }

        internal void Untrack(Dynel dynel, Player? transferredTo = null)
        {
            ulong key = dynel.Identity.Long();
            // A stale object's cleanup must not withdraw its replacement's visibility.
            // PlayfieldLocality still removes the old reference from its own cell/set.
            if (!_byIdentity.TryGetValue(key, out Dynel? current) || !ReferenceEquals(current, dynel)) return;
            // A pickup transfers this exact client identity into the collector's inventory. Do not delete it there.
            if (transferredTo != null)
                RemoveVisibleEntry(transferredTo.Identity.Long(), key);
            if (!NeverDespawns(dynel))
                DespawnSourceFromObservers(dynel, Observed());
            RemoveSourceState(key);
            ForgetRecipient(key);
            _pendingPlayerVisibility.Remove(key);
            _byIdentity.Remove(key);
        }

        internal void Clear()
        {
            _visibleSourcesByRecipient.Clear();
            _visibleRecipientsBySource.Clear();
            _initializedRecipients.Clear();
            _recipientSessions.Clear();
            _pendingPlayerVisibility.Clear();
            _readyPlayers.Clear();
            _byIdentity.Clear();
        }

        /// <summary>The playfield to raise visibility hooks on, or null when no module observes it (checked once per change set).</summary>
        private Playfield? Observed() => ModuleHooks.WantsVisibility(_owner) ? _owner : null;

        /// <summary>
        /// After the joining player's self packets: snapshot neighborhood to the player, then announce the player out.
        /// </summary>
        internal void ActivatePlayerVisibility(Player player, bool awaitClientReady)
        {
            ArgumentNullException.ThrowIfNull(player);

            if (!PrepareRecipient(player)) return;

            ulong key = player.Identity.Long();
            if (awaitClientReady)
                _pendingPlayerVisibility.Add(key);
            else
                _pendingPlayerVisibility.Remove(key);
            _initializedRecipients.Add(key);

            Playfield? observe = Observed();
            foreach (Dynel source in CollectCandidates(player))
            {
                TryEnterVisibility(player, source, observe, VisibilityReason.PlayerArrived);
            }

            // Everyone else near is told about the arriving player.
            ReconcileSource(player, observe, VisibilityReason.Spawned);
        }

        internal void AcknowledgePlayerVisibility(Player player, IZoneSession session)
        {
            ulong key = player.Identity.Long();
            if (!_pendingPlayerVisibility.Contains(key) || !_initializedRecipients.Contains(key)
                || !ReferenceEquals(PreparedSession(player), session))
                return;

            ActivatePlayerVisibility(player, awaitClientReady: false);
        }

        internal void CompleteExpiredPlayerVisibility()
        {
            if (_pendingPlayerVisibility.Count == 0)
                return;

            // Same readiness deadline as movement. Each timed-out session gets one activation.
            DateTime now = DateTime.UtcNow;
            _readyPlayers.Clear();
            foreach (ulong key in _pendingPlayerVisibility)
            {
                if (_initializedRecipients.Contains(key) && _byIdentity.TryGetValue(key, out Dynel? dynel)
                    && dynel is Player player && PreparedSession(player) is { State: SessionState.InPlay }
                    && player.AcceptsClientMoves(now))
                    _readyPlayers.Add(player);
            }
            foreach (Player player in _readyPlayers)
                if (PreparedSession(player) is { State: SessionState.InPlay } session)
                    AcknowledgePlayerVisibility(player, session);
            _readyPlayers.Clear();
        }

        /// <summary>
        /// The retail/Legacy world-entry sequence sends vending machine full updates before
        /// GameTime and FullCharacter. Record those machines in the ordinary visibility set so
        /// the later complete activation sends the remaining dynels without duplicating shops.
        /// </summary>
        internal void PrimeVendingMachineVisibility(Player player)
        {
            ArgumentNullException.ThrowIfNull(player);

            if (!PrepareRecipient(player)) return;

            Playfield? observe = Observed();
            foreach (Dynel source in CollectCandidates(player))
            {
                if (source is VendingMachine)
                {
                    TryEnterVisibility(player, source, observe, VisibilityReason.PlayerArrived);
                }
            }
        }

        /// <summary>
        /// Forgets every source currently visible to a departing player, then the recipient. Every caller follows
        /// this with an N3Teleport, on which the client drops all its dynels itself, so no Despawn is sent (retail
        /// sends none on a playfield change, capture 2026-10-23T19:14:22Z).
        /// </summary>
        internal void DeactivatePlayerVisibility(Player player)
        {
            ArgumentNullException.ThrowIfNull(player);

            ulong recipientKey = player.Identity.Long();
            if (_visibleSourcesByRecipient.TryGetValue(recipientKey, out HashSet<ulong>? visibleSources))
            {
                Playfield? observe = Observed();
                foreach (ulong sourceKey in new List<ulong>(visibleSources))
                {
                    if (observe != null && player.Session != null
                        && _byIdentity.TryGetValue(sourceKey, out Dynel? source) && !NeverDespawns(source))
                    {
                        ModuleHooks.Visibility(observe, player, source, false, VisibilityReason.PlayerLeft);
                    }

                    RemoveVisibleEntry(recipientKey, sourceKey);
                }
            }

            ForgetRecipient(recipientKey);
        }

        /// <summary>
        /// Despawns <paramref name="source"/> for every other player that sees it. For a character about to be rebuilt in
        /// place (in-zone death respawn): observers still in range would otherwise keep the copy they had, dead body
        /// included. The caller shows it again on a later tick through the ordinary enter-visibility path; a spawn in
        /// the same burst as the despawn is not shown by the client. <paramref name="except"/> keeps the copy it has.
        /// </summary>
        internal void DespawnForObservers(Dynel source, Player? except = null)
        {
            if (source == null)
            {
                return;
            }

            if (_visibleRecipientsBySource.TryGetValue(source.Identity.Long(), out HashSet<ulong>? recipientKeys))
            {
                Playfield? observe = Observed();
                foreach (ulong recipientKey in new List<ulong>(recipientKeys))
                {
                    if (_byIdentity.TryGetValue(recipientKey, out Dynel? recipientDynel)
                        && recipientDynel is Player recipient
                        && !ReferenceEquals(recipient, source)
                        && !ReferenceEquals(recipient, except))
                    {
                        LeaveVisibility(recipient, source, observe, VisibilityReason.Despawned);
                    }
                }
            }
        }

        /// <param name="shownReason">
        /// The module visibility reason for observers newly shown <paramref name="changed"/>: Spawned for a dynel that
        /// was just registered or is shown again after a despawn, EnteredRange for one that moved or became perceivable.
        /// </param>
        internal void Reconcile(Dynel changed, VisibilityReason shownReason = VisibilityReason.EnteredRange)
        {
            if (changed == null)
            {
                return;
            }

            Playfield? observe = Observed();
            if (changed is Player player
                && player.Session != null
                && _initializedRecipients.Contains(player.Identity.Long()))
            {
                ReconcileRecipient(player, observe);
            }

            ReconcileSource(changed, observe, shownReason);
        }

        internal void Announce(Dynel source, MessageBody message, bool includeSelf)
        {
            if (includeSelf
                && source is Player self
                && self.Session != null)
            {
                self.Session.Send(message);
            }

            ulong sourceKey = source.Identity.Long();
            if (!_visibleRecipientsBySource.TryGetValue(sourceKey, out HashSet<ulong>? recipientKeys))
            {
                return;
            }

            foreach (ulong recipientKey in recipientKeys)
            {
                if (!_byIdentity.TryGetValue(recipientKey, out Dynel? recipientDynel)
                    || recipientDynel is not Player recipient
                    || PreparedSession(recipient) is not { } session)
                {
                    continue;
                }

                session.Send(message);
            }
        }

        internal bool IsVisibleTo(Dynel source, Player player)
            => _visibleRecipientsBySource.TryGetValue(source.Identity.Long(), out HashSet<ulong>? keys)
               && keys.Contains(player.Identity.Long());

        /// <summary>Owner-tick snapshot of exactly the existing Announce recipient filter.</summary>
        internal Player[] SnapshotObservers(Dynel source, bool includeSelf)
        {
            var result = new List<Player>();
            if (includeSelf && source is Player self && self.Session != null) result.Add(self);
            if (_visibleRecipientsBySource.TryGetValue(source.Identity.Long(), out HashSet<ulong>? keys))
                foreach (ulong key in keys)
                    if (_byIdentity.TryGetValue(key, out Dynel? dynel) && dynel is Player recipient
                        && PreparedSession(recipient) != null && !result.Contains(recipient)) result.Add(recipient);
            return result.ToArray();
        }

        private void ReconcileRecipient(Player recipient, Playfield? observe)
        {
            HashSet<ulong> currentlyVisible = GetVisibleSourceKeys(recipient.Identity);
            HashSet<ulong> desired = new();
            foreach (Dynel source in CollectCandidates(recipient))
            {
                if (CanShare(recipient, source))
                {
                    desired.Add(source.Identity.Long());
                }
            }

            foreach (ulong sourceKey in currentlyVisible)
            {
                if (desired.Contains(sourceKey))
                {
                    continue;
                }

                if (!_byIdentity.TryGetValue(sourceKey, out Dynel? source))
                {
                    RemoveVisibleEntry(recipient.Identity.Long(), sourceKey);
                    continue;
                }

                if (!IsPinnedVisibility(recipient, source) && !NeverDespawns(source))
                {
                    LeaveVisibility(recipient, source, observe, VisibilityReason.LeftRange);
                }
            }

            foreach (Dynel source in CollectCandidates(recipient))
            {
                TryEnterVisibility(recipient, source, observe, VisibilityReason.EnteredRange);
            }
        }

        private void ReconcileSource(Dynel source, Playfield? observe, VisibilityReason shownReason)
        {
            foreach (Player recipient in GetInitializedConnectedRecipients())
            {
                if (!CanShare(recipient, source))
                {
                    // A source that just went out of this recipient's sight (a sneaker it cannot perceive) leaves it.
                    if (!ReferenceEquals(recipient, source) && IsVisibleToRecipient(recipient, source)
                        && !IsPinnedVisibility(recipient, source) && !NeverDespawns(source))
                        LeaveVisibility(recipient, source, observe, VisibilityReason.LeftRange);
                    continue;
                }

                bool shouldBeVisible = IsInVisibilityNeighborhood(recipient, source)
                                       || IsPinnedVisibility(recipient, source);
                bool isVisible = IsVisibleToRecipient(recipient, source);
                if (shouldBeVisible && !isVisible)
                {
                    TryEnterVisibility(recipient, source, observe, shownReason);
                }
                else if (!shouldBeVisible && isVisible && !IsPinnedVisibility(recipient, source) && !NeverDespawns(source))
                {
                    LeaveVisibility(recipient, source, observe, VisibilityReason.LeftRange);
                }
            }
        }

        private IEnumerable<Dynel> CollectCandidates(Player recipient)
        {
            if (!_grid.IsOutdoor && !_grid.IsDungeon)
            {
                foreach (Dynel dynel in _tracked)
                {
                    if (!ReferenceEquals(dynel, recipient))
                    {
                        yield return dynel;
                    }
                }

                yield break;
            }

            if (recipient.Cell == null)
            {
                yield break;
            }

            _grid.CollectNeighbors(recipient.Cell.Id, _policy.VisibilityNeighborLevel, _neighborBuffer);
            HashSet<int> neighborSet = new(_neighborBuffer);
            foreach (int cellId in _neighborBuffer)
            {
                foreach (Dynel dynel in _grid.OccupantsInCell(cellId))
                {
                    if (!ReferenceEquals(dynel, recipient))
                    {
                        yield return dynel;
                    }
                }
            }

            // Pinned pets outside the ring still need to appear in candidate set.
            foreach (Dynel dynel in _tracked)
            {
                if (ReferenceEquals(dynel, recipient) || !IsPinnedVisibility(recipient, dynel))
                {
                    continue;
                }

                if (dynel.Cell == null || !neighborSet.Contains(dynel.Cell.Id))
                {
                    yield return dynel;
                }
            }
        }

        private bool IsInVisibilityNeighborhood(Player recipient, Dynel source)
        {
            if (!_grid.IsOutdoor && !_grid.IsDungeon)
            {
                return !ReferenceEquals(recipient, source);
            }

            if (recipient.Cell == null || source.Cell == null)
            {
                return false;
            }

            _grid.CollectNeighbors(recipient.Cell.Id, _policy.VisibilityNeighborLevel, _neighborBuffer);
            return _neighborBuffer.Contains(source.Cell.Id);
        }

        /// <param name="observe">The playfield to raise the module visibility hook on, or null to raise none.</param>
        private bool TryEnterVisibility(Player recipient, Dynel source, Playfield? observe, VisibilityReason reason)
        {
            IZoneSession? session = PreparedSession(recipient);
            if (session == null || !CanShare(recipient, source))
                return false;

            // The client can defer character creation while loading the field. CharInPlay
            // activates immediately and is lost if creation has not happened yet.
            if (source is Player && (session.State == SessionState.Loading
                || _pendingPlayerVisibility.Contains(recipient.Identity.Long())
                || _pendingPlayerVisibility.Contains(source.Identity.Long())))
                return false;

            // A parented FullUpdate has no independent transform. Raw candidate order
            // doesn't guarantee the recipient has already received the exact parent.
            if (source.VisibilityParent is { } parent
                && (!_byIdentity.TryGetValue(parent.Identity.Long(), out Dynel? tracked)
                    || !ReferenceEquals(parent, tracked)
                    || (!IsVisibleToRecipient(recipient, parent) && !TryEnterVisibility(recipient, parent, observe, reason))))
                return false;

            if (!MarkVisibleEntry(recipient, source))
            {
                return false;
            }

            // The client already has the playfield's own statics from its Dynels.dat: they join the visible set (so
            // their announcements reach the player) without a spawn packet.
            if (IsClientResident(source))
            {
                return true;
            }

            try
            {
                if (source.BuildSpawnPacket(recipient.Identity) is { } packet)
                    session.Send(packet);
                else
                {
                    MessageBody spawn = source.BuildSpawnMessage();
                    if (spawn is SimpleCharFullUpdateMessage scfu)
                        ScfuSendLog.Write(scfu);
                    session.Send(spawn);
                }

                // Observers render a player only after CharInPlay for that identity.
                // The following CharDCMove carries the movement they are already in.
                if (source is Player spawnedPlayer)
                {
                    session.Send(new CharInPlayMessage
                    {
                        Identity = source.Identity,
                        Unknown = 0x00
                    });
                    foreach (CharDCMoveMessage move in spawnedPlayer.Motor.BuildSpawnMoves())
                        session.Send(move);
                }
            }
            catch
            {
                RemoveVisibleEntry(recipient.Identity.Long(), source.Identity.Long());
                throw;
            }

            if (observe != null)
                ModuleHooks.Visibility(observe, recipient, source, true, reason);

            if (source is Character character)
            {
                foreach (WeaponItemFullUpdateMessage wifu in character.BuildWeaponInstanceMessages())
                    session.Send(wifu);
            }

            foreach (MessageBody companion in source.BuildSpawnCompanionMessages())
                session.Send(companion);

            if (source is Player teammate)
                recipient.Playfield?.GetService<TeamService>()?.OnMemberBecameVisible(recipient, teammate);

            return true;
        }

        private bool PrepareRecipient(Player player)
        {
            ulong recipientKey = player.Identity.Long();
            IZoneSession? session = player.Session;
            if (session == null || session.State == SessionState.Closed
                || !ReferenceEquals(session.Player, player)
                || !_byIdentity.TryGetValue(recipientKey, out Dynel? current)
                || !ReferenceEquals(current, player)) return false;

            _owner = player.Playfield ?? _owner;

            // Fence visibility to the exact transport. Repeating either priming or complete
            // activation on the same session preserves successful spawn de-duplication.
            if (!_recipientSessions.TryGetValue(recipientKey, out IZoneSession? previousSession)
                || !ReferenceEquals(previousSession, session))
            {
                ForgetRecipient(recipientKey);
                _recipientSessions[recipientKey] = session;
            }

            if (!_visibleSourcesByRecipient.ContainsKey(recipientKey))
            {
                _visibleSourcesByRecipient[recipientKey] = new HashSet<ulong>();
            }

            return true;
        }

        private IZoneSession? PreparedSession(Player player)
        {
            return _recipientSessions.TryGetValue(player.Identity.Long(), out IZoneSession? prepared)
                   && ReferenceEquals(prepared, player.Session) && ReferenceEquals(prepared.Player, player)
                   && prepared.State != SessionState.Closed ? prepared : null;
        }

        /// <param name="observe">The playfield to raise the module visibility hook on, or null to raise none.</param>
        private void LeaveVisibility(Player recipient, Dynel source, Playfield? observe, VisibilityReason reason)
        {
            if (PreparedSession(recipient) is { } session)
            {
                session.Send(
                    new DespawnMessage
                    {
                        Identity = source.Identity,
                        Unknown = 1
                    });
                if (observe != null)
                    ModuleHooks.Visibility(observe, recipient, source, false, reason);
            }

            RemoveVisibleEntry(recipient.Identity.Long(), source.Identity.Long());
        }

        private void DespawnSourceFromObservers(Dynel source, Playfield? observe)
        {
            ulong sourceKey = source.Identity.Long();
            if (!_visibleRecipientsBySource.TryGetValue(sourceKey, out HashSet<ulong>? recipientKeys))
            {
                return;
            }

            foreach (ulong recipientKey in recipientKeys)
            {
                if (!_byIdentity.TryGetValue(recipientKey, out Dynel? recipientDynel)
                    || recipientDynel is not Player recipient
                    || PreparedSession(recipient) is not { } session)
                {
                    continue;
                }

                session.Send(
                    new DespawnMessage
                    {
                        Identity = source.Identity,
                        Unknown = 1
                    });
                if (observe != null)
                    ModuleHooks.Visibility(observe, recipient, source, false, VisibilityReason.Despawned);
            }
        }

        private bool MarkVisibleEntry(Player recipient, Dynel source)
        {
            ulong recipientKey = recipient.Identity.Long();
            ulong sourceKey = source.Identity.Long();
            HashSet<ulong> visibleSources = GetOrCreate(_visibleSourcesByRecipient, recipientKey);
            if (!visibleSources.Add(sourceKey))
            {
                return false;
            }

            GetOrCreate(_visibleRecipientsBySource, sourceKey).Add(recipientKey);
            return true;
        }

        private void RemoveVisibleEntry(ulong recipientKey, ulong sourceKey)
        {
            if (_visibleSourcesByRecipient.TryGetValue(recipientKey, out HashSet<ulong>? visibleSources))
            {
                visibleSources.Remove(sourceKey);
            }

            if (_visibleRecipientsBySource.TryGetValue(sourceKey, out HashSet<ulong>? visibleRecipients))
            {
                visibleRecipients.Remove(recipientKey);
            }
        }

        private void ForgetRecipient(ulong recipientKey)
        {
            _recipientSessions.Remove(recipientKey);
            if (_visibleSourcesByRecipient.TryGetValue(recipientKey, out HashSet<ulong>? visibleSources))
            {
                foreach (ulong sourceKey in visibleSources)
                {
                    if (_visibleRecipientsBySource.TryGetValue(sourceKey, out HashSet<ulong>? recipients))
                    {
                        recipients.Remove(recipientKey);
                    }
                }

                _visibleSourcesByRecipient.Remove(recipientKey);
            }

            _initializedRecipients.Remove(recipientKey);
        }

        private void RemoveSourceState(ulong sourceKey)
        {
            if (!_visibleRecipientsBySource.TryGetValue(sourceKey, out HashSet<ulong>? visibleRecipients))
            {
                return;
            }

            foreach (ulong recipientKey in visibleRecipients)
            {
                if (_visibleSourcesByRecipient.TryGetValue(recipientKey, out HashSet<ulong>? visibleSources))
                {
                    visibleSources.Remove(sourceKey);
                }
            }

            _visibleRecipientsBySource.Remove(sourceKey);
        }

        private HashSet<ulong> GetVisibleSourceKeys(Identity recipientIdentity)
        {
            if (_visibleSourcesByRecipient.TryGetValue(recipientIdentity.Long(), out HashSet<ulong>? stored))
            {
                return new HashSet<ulong>(stored);
            }

            return new HashSet<ulong>();
        }

        private bool IsVisibleToRecipient(Player recipient, Dynel source)
        {
            return _visibleSourcesByRecipient.TryGetValue(recipient.Identity.Long(), out HashSet<ulong>? visibleSources)
                   && visibleSources.Contains(source.Identity.Long());
        }

        private IEnumerable<Player> GetInitializedConnectedRecipients()
        {
            foreach (ulong key in _initializedRecipients)
            {
                if (_byIdentity.TryGetValue(key, out Dynel? dynel)
                    && dynel is Player player
                    && PreparedSession(player) != null)
                {
                    yield return player;
                }
            }
        }

        private static bool CanShare(Player recipient, Dynel source)
        {
            return recipient != null
                   && source != null
                   && !ReferenceEquals(recipient, source)
                   && recipient.Identity != source.Identity
                   && !IsHiddenFrom(recipient, source);
        }

        /// <summary>
        /// A sneaking player whose Concealment beats <paramref name="recipient"/>'s Perception is not on that client at
        /// all: it is despawned there and gets none of its packets. A GM always sees sneakers. A player hidden with
        /// <c>.visibility off</c> is hidden the same way from everyone but GMs.
        /// </summary>
        internal static bool IsHiddenFrom(Player recipient, Dynel source)
        {
            if (source is Player hidden && hidden.HiddenFromPlayers && !recipient.IsGm)
                return true;

            if (source is not Player sneaker || sneaker.Motor.State != Movement.MovementState.Sneak || recipient.IsGm)
                return false;

            return sneaker.Stats.GetOrZero(CharacterStat.Concealment) > recipient.Stats.GetOrZero(CharacterStat.Perception);
        }

        /// <summary>
        /// A playfield static from Dynels.dat under its own identity: the client loads it with the playfield, so it is
        /// never spawned or despawned. Vending machines are excluded: they get a server identity the client must be
        /// sent.
        /// </summary>
        private static bool IsClientResident(Dynel source)
            => source.SpawnSource == SpawnSource.StaticDynel && source is not VendingMachine;

        /// <summary>
        /// Sources that stay on a client once it has them: playfield statics, and dungeon doors (spawned when first
        /// seen, then kept until the client leaves the playfield, which unloads them itself).
        /// </summary>
        private static bool NeverDespawns(Dynel source) => IsClientResident(source) || source is Door;

        private static bool IsPinnedVisibility(Player recipient, Dynel source)
        {
            int petMaster = source.Stats.Get(CharacterStat.PetMaster);
            return !StatCollection.IsUnset(petMaster)
                   && petMaster != 0
                   && petMaster == recipient.Identity.Instance;
        }

        private static HashSet<ulong> GetOrCreate(Dictionary<ulong, HashSet<ulong>> map, ulong key)
        {
            if (!map.TryGetValue(key, out HashSet<ulong>? set))
            {
                set = new HashSet<ulong>();
                map.Add(key, set);
            }

            return set;
        }
    }
}
