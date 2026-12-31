namespace ZoneEngine_New.Core.Playfield
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    using AORebirth.Core.Textures;

    using AODB.Common.RDBObjects;

    using Microsoft.Extensions.DependencyInjection;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Ai;
    using ZoneEngine_New.Core.Characters;
    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Helpers;
    using ZoneEngine_New.Core.Teams;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Logging;
    using ZoneEngine_New.Core.Metrics;
    using ZoneEngine_New.Core.Mobs;
    using ZoneEngine_New.Core.Movement;
    using ZoneEngine_New.Core.Nanos;
    using ZoneEngine_New.Core.Network;
    using ZoneEngine_New.Core.Playfield.Locality;
    using ZoneEngine_New.Core.Trade;
    using ZoneEngine_New.Core.WorldSimulation;

    using Dynel = ZoneEngine_New.Core.Entities.Dynel;
    using Quaternion = AORebirth.Core.Vector.Quaternion;
    using Vector3 = AORebirth.Core.Vector.Vector3;

    /// <summary>
    /// Playfield-scoped spawn. Constructs players via DI; session/DB row are method args.
    /// </summary>
    public sealed partial class SpawnService
    {
        private readonly IServiceProvider _services;
        private readonly DynelRegistry _registry;
        private readonly IZoneLogger _logger;
        private readonly Playfield _playfield;
        private readonly PlayfieldManager _playfieldManager;
        private readonly IGameData _gameData;
        private readonly IItemBuilder _items;
        private readonly HashItemMinter _hashItems;
        private readonly InventoryFlushService _flush;
        private readonly TradeService _trades;
        private readonly CharacterSnapshotService _snapshot;
        private readonly byte[] _cityHouses;

        public SpawnService(
            IServiceProvider services,
            DynelRegistry registry,
            IZoneLogger logger,
            Playfield playfield,
            PlayfieldManager playfieldManager,
            IGameData gameData,
            IItemBuilder items,
            HashItemMinter hashItems,
            InventoryFlushService flush,
            TradeService trades,
            CharacterSnapshotService snapshot,
            TimeProvider? deathEventClock = null,
            Random? deathEventRandom = null)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(registry);
            ArgumentNullException.ThrowIfNull(logger);
            ArgumentNullException.ThrowIfNull(playfield);
            ArgumentNullException.ThrowIfNull(playfieldManager);
            ArgumentNullException.ThrowIfNull(gameData);
            ArgumentNullException.ThrowIfNull(items);
            ArgumentNullException.ThrowIfNull(hashItems);
            ArgumentNullException.ThrowIfNull(flush);
            ArgumentNullException.ThrowIfNull(trades);
            ArgumentNullException.ThrowIfNull(snapshot);

            _services = services;
            _registry = registry;
            _logger = logger;
            _playfield = playfield;
            _playfieldManager = playfieldManager;
            _gameData = gameData;
            _hashItems = hashItems;
            _items = items;
            _flush = flush;
            _trades = trades;
            _snapshot = snapshot;
            _deathEventClock = deathEventClock ?? TimeProvider.System;
            _deathEventRandom = deathEventRandom ?? Random.Shared;
            _cityHouses = CityHouseSnapshot.Load(playfield);
        }

        /// <summary>Spawns one randomly resolved NPC from a mob template hash and registers it on this playfield.</summary>
        public NpcCharacter Spawn(
            string hash,
            Vector3 position,
            Quaternion? heading = null,
            int? level = null,
            SpawnSource spawnSource = SpawnSource.None)
        {
            ArgumentException.ThrowIfNullOrEmpty(hash);
            ArgumentNullException.ThrowIfNull(position);

            if (!_gameData.TryResolveMobTemplate(hash, level, out MobTemplate template))
            {
                throw new KeyNotFoundException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Mob template hash '{0}' not found",
                        hash));
            }

            return SpawnMob(template, position, heading, level, spawnSource, spawnHash: hash);
        }

        /// <summary>
        /// Spawns every branch of <paramref name="hash"/>. A parent with SpawnAll creates one NPC per branch;
        /// any other hash creates the single resolved NPC.
        /// </summary>
        public IReadOnlyList<NpcCharacter> SpawnBranches(
            string hash,
            Vector3 position,
            Quaternion? heading = null,
            int? level = null,
            SpawnSource spawnSource = SpawnSource.None,
            Action<NpcCharacter>? configure = null)
        {
            ArgumentException.ThrowIfNullOrEmpty(hash);
            ArgumentNullException.ThrowIfNull(position);

            var templates = new List<MobTemplate>();
            _gameData.CollectMobSpawns(hash, level, templates);
            var spawned = new List<NpcCharacter>(templates.Count);
            for (int i = 0; i < templates.Count; i++)
            {
                if (!NpcTemplateValidation.CanSpawn(templates[i]))
                    continue;

                spawned.Add(SpawnMob(templates[i], position, heading, level, spawnSource, spawnHash: hash, configure: configure));
            }

            return spawned;
        }

        /// <summary>Spawns one already-resolved NPC template and registers it on this playfield.</summary>
        public NpcCharacter SpawnMob(
            MobTemplate template,
            Vector3 position,
            Quaternion? heading = null,
            int? level = null,
            SpawnSource spawnSource = SpawnSource.None,
            string? spawnHash = null,
            Action<NpcCharacter>? configure = null,
            bool attachDefaultBrain = true,
            Identity? fixedIdentity = null,
            string? spawnPointKey = null,
            IReadOnlyDictionary<int, Buff?>? heldWearRestrictions = null)
        {
            NpcCharacter npc = PrepareMob(template, position, out var shopBinding, heading, level, spawnSource,
                spawnHash, configure, attachDefaultBrain, fixedIdentity, spawnPointKey, heldWearRestrictions);
            PublishMob(npc, position, shopBinding, fixedIdentity.HasValue);
            return npc;
        }

        private NpcCharacter PrepareMob(
            MobTemplate template,
            Vector3 position,
            out NpcContentBinding? shopBinding,
            Quaternion? heading = null,
            int? level = null,
            SpawnSource spawnSource = SpawnSource.None,
            string? spawnHash = null,
            Action<NpcCharacter>? configure = null,
            bool attachDefaultBrain = true,
            Identity? fixedIdentity = null,
            string? spawnPointKey = null,
            IReadOnlyDictionary<int, Buff?>? heldWearRestrictions = null,
            bool atCorpse = false)
        {
            ArgumentNullException.ThrowIfNull(template);
            ArgumentNullException.ThrowIfNull(position);
            if (fixedIdentity is { } acceptedIdentity
                && (acceptedIdentity.Type != IdentityType.CanbeAffected || acceptedIdentity.Instance <= 0))
                throw new ArgumentException("A fixed NPC identity must be a positive SimpleChar identity.", nameof(fixedIdentity));

            using Metrics.TickStallWatch.StageScope stageScope = Metrics.TickStallWatch.Enter("spawn.stats", 0);
            NpcTemplateValidation.RequireSpawnable(template);
            int? spawnLevel = NpcTemplateLevelPolicy.ClampRequestedLevel(template, level);
            var resolvedStats = _gameData.ComposeNpcStats(template, spawnLevel);
            NpcTemplateLevelPolicy.RequireExactLevel(template, spawnLevel, resolvedStats);
            Identity identity = fixedIdentity ?? _registry.AllocateNpcIdentity();
            if (fixedIdentity != null && _registry.TryGet(identity, out _))
                throw new InvalidOperationException("The accepted NPC identity is already registered.");
            Metrics.TickStallWatch.Stage("spawn.snap", identity.Instance);
            Vector3 at = atCorpse ? new Vector3(position.x, position.y, position.z) : _playfield.SnapNpcSpawn(position);
            if (!atCorpse && spawnSource == SpawnSource.DeathEvent && _playfield.UsesPrivateProxy
                && _playfield.TrySnapFeetToFloor(at, out var surface))
                at = Playfield.InstanceStandingPosition(surface);
            Metrics.TickStallWatch.Stage("spawn.build", identity.Instance);
            NpcCharacter npc = new NpcCharacter(identity, _items)
            {
                Playfield = _playfield,
                Name = template.Name,
                MobTemplate = template,
                SpawnHash = spawnHash ?? template.Hash,
                SpawnPointKey = spawnPointKey,
                Attackable = !template.Has(NpcFeature.NoCombat),
                Position = at,
                Rotation = heading ?? new Quaternion(),
                SpawnSource = spawnSource
            };

            // The playfield-entry stats were set when the NPC entered this playfield (Character.OnEnteredPlayfield);
            // a template's captured values (PlayfieldProxy 800 on Senior Subjugator) must not replace them, or
            // playfield criteria such as Pandemonium 2's [PlayfieldProxy = 4329] portal spawn never match.
            foreach (var entry in resolvedStats)
            {
                var stat = (CharacterStat)entry.Key;
                if (stat is CharacterStat.PlayfieldProxy or CharacterStat.PlayfieldType or CharacterStat.ExpansionPlayfield)
                    continue;

                npc.Stats.Set(stat, entry.Value);
            }

            // The client writes the MonsterData record's stats onto an NPC (Gamecode.dll 0x100523d3); Mass and
            // CharRadius (its weapon-range body radius) come from there, not the template.
            if (_gameData.TryGetMonsterBodyStats(npc.Stats.GetOrZero(CharacterStat.MonsterData), out int? mass, out int? charRadius))
            {
                if (mass != null)
                    npc.Stats.Set(CharacterStat.Mass, mass.Value);
                if (charRadius != null)
                    npc.Stats.Set(CharacterStat.CharRadius, charRadius.Value);
            }

            // Features too: whether the body can move at all (NpcCharacter.IsImmobile).
            if (_gameData.TryGetMonsterFeatures(npc.Stats.GetOrZero(CharacterStat.MonsterData), out int features))
                npc.Stats.Set(CharacterStat.Features, features);

            Metrics.TickStallWatch.Stage("spawn.equip", identity.Instance);
            ApplyTextures(npc, template);
            foreach (Mesh mesh in template.Meshes)
                npc.AddSpawnMesh(mesh);
            npc.SetTextureOverrides(template.TextureOverrides);
            npc.FillEquipment(_gameData, _logger);
            Metrics.TickStallWatch.Stage("equip.wearcast", identity.Instance);
            WearCastNano.ApplyContainer(
                npc,
                npc.Equipment,
                includeWield: true,
                _items,
                _playfield.GetRequiredService<IInventoryRepository>(),
                heldWearRestrictions);
            if (template.SpawnProtection != null)
                npc.BindSpawnProtection(template.SpawnProtection, heldWearRestrictions);
            if (spawnPointKey != null)
                npc.TrackSpawnWearRestrictions(heldWearRestrictions);
            Metrics.TickStallWatch.Stage("spawn.rebase", identity.Instance);
            npc.Rebase();

            // The official-client seated NPC spawn update carries Walk as its previous speed mode.
            // Seed the motor before registration, since the initial update reads the motor rather than the stat.
            if (resolvedStats.TryGetValue((int)CharacterStat.CurrentMovementMode, out int movementMode)
                && movementMode == (int)MovementState.Sit)
            {
                npc.Motor.ApplyAction(MovementAction.SwitchToWalk);
                npc.Motor.ApplyAction(MovementAction.SwitchToSit);
            }

            shopBinding = null;
            var npcContent = _playfield.GetService<NpcContentActivationService>();
            if (npcContent?.TryPrepareNanoServiceShop(npc, out shopBinding) != true
                && npcContent?.TryPreparePlacementShop(npc, out shopBinding) != true)
                TryAttachShop(npc);
            // A temporarily protected NPC still needs its brain when the wear nano expires.
            if (attachDefaultBrain && !template.Has(NpcFeature.NoCombat))
                NpcBrain.Create(npc, new Vector3(at.x, at.y, at.z), NpcAiProfiles.Resolve(template.Hash));

            // Anything the first spawn packet has to carry (a pet's PetMaster) goes on before it is registered.
            configure?.Invoke(npc);
            BindSpawnNanos(npc);

            // NpcScripts: the most specific binding for this spawn point / hash, if any.
            if (spawnSource != SpawnSource.Summoned)
                _playfield.GetService<NpcScripts.NpcScriptCatalog>()?.TryAttach(npc, _playfield.ResourceId, spawnPointKey, npcKey: null);

            return npc;
        }

        private void PublishMob(NpcCharacter npc, Vector3 position, NpcContentBinding? shopBinding, bool fixedIdentity = false)
        {
            Identity identity = npc.Identity;
            Metrics.TickStallWatch.Stage("spawn.register", identity.Instance);
            if (!fixedIdentity)
                _registry.Register(npc);
            else if (!_registry.TryRegister(npc))
                throw new InvalidOperationException("The accepted NPC identity is already registered.");
            if (shopBinding != null)
                _playfield.GetRequiredService<NpcContentActivationService>().Bind(npc, shopBinding);
            BindEquipmentDeathAction(npc);
            _playfield.GetRequiredService<PlayfieldLocality>().RegisterDynel(npc);

            Metrics.TickStallWatch.Stage("spawn.log", identity.Instance);
            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Spawned mob hash={0} name={1} id={2} level={3} at ({4},{5},{6})",
                    npc.MobTemplate!.Hash,
                    npc.Name,
                    identity.Instance,
                    npc.Stats.GetOrZero(CharacterStat.Level),
                    position.xf,
                    position.yf,
                    position.zf));

            Modules.ModuleHooks.NpcSpawned(_playfield, npc);
        }

        /// <summary>
        /// Spawns one randomly resolved item template hash as a static world dynel. <paramref name="level"/> is the
        /// requested item quality.
        /// </summary>
        public StaticDynel SpawnStatic(
            string hash,
            Vector3 position,
            Quaternion? heading = null,
            int? level = null,
            SpawnSource spawnSource = SpawnSource.None)
        {
            ArgumentException.ThrowIfNullOrEmpty(hash);
            ArgumentNullException.ThrowIfNull(position);

            if (!_gameData.TryResolveHashInstance(hash, out HashInstance instance))
            {
                throw new KeyNotFoundException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Item template hash '{0}' not found",
                        hash));
            }

            StaticDynel? dynel = SpawnStaticInstance(instance, position, heading, level, spawnSource, hash);
            if (dynel == null)
            {
                throw new KeyNotFoundException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Item template hash '{0}' not found",
                        hash));
            }

            return dynel;
        }

        /// <summary>
        /// Spawns every branch of <paramref name="hash"/> as a world item.
        /// A parent with SpawnAll creates one dynel per branch; any other hash creates one dynel.
        /// A <paramref name="lifetime"/> makes each one temporary; null keeps them until despawned.
        /// </summary>
        public IReadOnlyList<StaticDynel> SpawnStaticBranches(
            string hash,
            Vector3 position,
            Quaternion? heading = null,
            int? level = null,
            SpawnSource spawnSource = SpawnSource.None,
            TimeSpan? lifetime = null)
        {
            ArgumentException.ThrowIfNullOrEmpty(hash);
            ArgumentNullException.ThrowIfNull(position);

            var instances = new List<HashInstance>();
            _gameData.CollectHashSpawns(hash, instances);
            var spawned = new List<StaticDynel>(instances.Count);
            for (int i = 0; i < instances.Count; i++)
            {
                StaticDynel? dynel = SpawnStaticInstance(
                    instances[i],
                    position,
                    heading,
                    level,
                    spawnSource,
                    instances[i].Hash,
                    lifetime);
                if (dynel != null)
                    spawned.Add(dynel);
            }

            return spawned;
        }

        internal bool HasStaticTemplate(int templateId)
            => _services.GetRequiredService<IItemTemplateCatalog>().TryGet(templateId, out _);

        /// <summary>
        /// Spawns one resolved item family as a world dynel. Returns null when the quality band cannot be selected.
        /// A <paramref name="lifetime"/> makes it temporary; null keeps it until despawned.
        /// </summary>
        public StaticDynel? SpawnStaticInstance(
            HashInstance instance,
            Vector3 position,
            Quaternion? heading = null,
            int? level = null,
            SpawnSource spawnSource = SpawnSource.None,
            string? logHash = null,
            TimeSpan? lifetime = null)
        {
            ArgumentNullException.ThrowIfNull(instance);
            ArgumentNullException.ThrowIfNull(position);

            if (!_hashItems.TryRollIdsFor(instance, level ?? 1, out int lowId, out int highId, out int quality))
                return null;

            ItemTemplate template = _items.CreateTemplate(lowId, highId, quality);
            string hash = string.IsNullOrEmpty(logHash) ? instance.Hash : logHash;

            // A shop item spawned from a hash is a standing shop, as a Dynels.dat one is: a plain world item would let
            // the client open its pane with no stock behind it.
            StaticDynel dynel;
            if (IsShopItem(template))
            {
                dynel = new VendingMachine(_registry.AllocateVendingMachineIdentity(), template)
                {
                    Playfield = _playfield,
                    Position = position,
                    Rotation = heading ?? new Quaternion(),
                    SpawnSource = spawnSource
                };
            }
            else
            {
                dynel = new WorldItem(_registry.AllocateStaticDynelIdentity(), template, lowId, highId, quality)
                {
                    Playfield = _playfield,
                    Position = position,
                    Rotation = heading ?? new Quaternion(),
                    SpawnSource = spawnSource,
                    ExpiresAtUtc = lifetime is TimeSpan life ? WorldItemUtcNow + life : null,
                    ExitLifetime = spawnSource == SpawnSource.DeathEvent ? lifetime : null
                };
            }

            Identity identity = dynel.Identity;

            _registry.Register(dynel);
            _playfield.GetRequiredService<PlayfieldLocality>().RegisterDynel(dynel);
            _playfield.WorldAccess.Instance?.RegisterVicinityDynel(
                identity, template, position.xf, position.yf, position.zf);

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Spawned static hash={0} name={1} id={2} template={3}/{4} ql={5} at ({6},{7},{8})",
                    hash,
                    template.Name,
                    identity.Instance,
                    lowId,
                    highId,
                    quality,
                    position.xf,
                    position.yf,
                    position.zf));

            return dynel;
        }

        /// <summary>
        /// Places a dropped inventory item in the world as a temporary <see cref="WorldItem"/> only
        /// <paramref name="owner"/> can pick up, removed after <paramref name="lifetime"/>.
        /// </summary>
        public WorldItem SpawnDroppedItem(Item item, Vector3 position, Quaternion rotation, Identity owner, TimeSpan lifetime)
        {
            ArgumentNullException.ThrowIfNull(item);
            ArgumentNullException.ThrowIfNull(position);

            ItemTemplate template = item.Definition ?? _items.CreateTemplate(item.LowId, item.HighId, item.Quality);
            Identity identity = _registry.AllocateStaticDynelIdentity();
            var dynel = new WorldItem(identity, template, item.LowId, item.HighId, item.Quality)
            {
                Playfield = _playfield,
                Position = position,
                Rotation = rotation,
                SpawnSource = SpawnSource.None,
                Owner = owner,
                StackCount = Math.Max(1, item.StackCount),
                ExpiresAtUtc = WorldItemUtcNow + lifetime
            };

            _registry.Register(dynel);
            _playfield.GetRequiredService<PlayfieldLocality>().RegisterDynel(dynel);
            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Dropped item name={0} id={1} template={2}/{3} ql={4} count={5} owner={6} at ({7},{8},{9})",
                    template.Name,
                    identity.Instance,
                    item.LowId,
                    item.HighId,
                    item.Quality,
                    dynel.StackCount,
                    owner.Instance,
                    position.xf,
                    position.yf,
                    position.zf));
            return dynel;
        }

        /// <summary>Removes a hash-spawned static dynel from the playfield (visibility + registry).</summary>
        public void DespawnStatic(StaticDynel dynel)
        {
            ArgumentNullException.ThrowIfNull(dynel);

            Identity identity = dynel.Identity;
            _playfield.WorldAccess.Instance?.UnregisterVicinityDynel(identity);
            _playfield.GetRequiredService<PlayfieldLocality>().UnregisterDynel(dynel);
            _registry.Unregister(identity);
            dynel.Playfield = null;

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Despawned static id={0} playfield={1}",
                    identity.Instance,
                    _playfield.Identity.Instance));
        }

        static void ApplyTextures(NpcCharacter npc, MobTemplate template)
        {
            Dictionary<int, int>? textures = template.Textures;
            if (textures == null)
                return;

            foreach (KeyValuePair<int, int> entry in textures)
            {
                if (entry.Value < 0 || (entry.Value == 0 && !template.PreserveEmptyTextureSlots))
                    continue;

                npc.SetSpawnTexture(entry.Key, entry.Value);
            }
        }

        /// <summary>
        /// Turns an NPC into a vendor when its equipment carries a shop item. A shop item is an
        /// equipment entry with both vendor price modifiers set, which is how the live templates mark
        /// the machine an NPC is standing behind.
        /// </summary>
        void TryAttachShop(NpcCharacter npc)
        {
            int last = npc.Equipment.Offset + npc.Equipment.Capacity;
            for (int slot = npc.Equipment.Offset; slot < last; slot++)
            {
                if (!npc.Equipment.Content.TryGetValue(slot, out Item? item) || item == null)
                    continue;
                if (!IsShopItem(item.Definition))
                    continue;

                var machine = new VendingMachine(_registry.AllocateVendingMachineIdentity(), item.Definition)
                {
                    Playfield = _playfield,
                    Position = npc.Position,
                    Rotation = npc.Rotation,
                    SpawnSource = SpawnSource.None
                };
                npc.AttachShop(machine);

                _logger.Info(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Attached shop to NPC id={0} name={1} shopTemplate={2} machine={3}",
                        npc.Identity.Instance,
                        npc.Name,
                        item.Definition.Id,
                        machine.Identity.Instance));
                return;
            }

            MobTemplate? template = npc.MobTemplate;
            if (template == null)
                return;

            List<List<int>> equipment = template.Equipment;
            for (int i = 0; i < equipment.Count; i++)
            {
                List<int> pair = equipment[i];
                if (pair == null || pair.Count < 1 || pair[0] <= 0)
                    continue;

                int lowId = pair[0];
                int highId = pair.Count >= 2 && pair[1] > 0 ? pair[1] : lowId;
                ItemTemplate shopTemplate = _items.CreateTemplate(lowId, highId, 1);
                if (!IsShopItem(shopTemplate))
                    continue;

                var machine = new VendingMachine(_registry.AllocateVendingMachineIdentity(), shopTemplate)
                {
                    Playfield = _playfield,
                    Position = npc.Position,
                    Rotation = npc.Rotation,
                    SpawnSource = SpawnSource.None
                };
                npc.AttachShop(machine);

            _logger.Info(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Attached shop to NPC id={0} name={1} shopTemplate={2} machine={3}",
                        npc.Identity.Instance,
                        npc.Name,
                        shopTemplate.Id,
                        machine.Identity.Instance));
                return;
            }
        }

        static bool IsShopItem(ItemTemplate template)
            => template.Stats.TryGetValue(CharacterStat.BuyModifier, out int buy)
                && buy > 0
                && template.Stats.TryGetValue(CharacterStat.SellModifier, out int sell)
                && sell > 0;

        /// <summary>
        /// Tells whoever holds loot rights before the corpse spawns. A solo winner gets "You can loot these remains."
        /// (live zone Feedback, capture 2026-10-05T01:45:30Z). A team shares the rights (<see cref="Corpse"/>), so every
        /// member gets "All team members can loot these remains." (text.mdb category 110), on any playfield. Live sends
        /// that line from the chat server as an anonymous vicinity message (type 0x23, empty name and blob, capture
        /// 17:37:31; the client shows it yellow), so it goes there; zone Feedback with the same text to the members on
        /// this playfield only when the chat server cannot be reached.
        /// </summary>
        /// <summary>Live's chat-server text for a team's shared loot rights.</summary>
        const string AllTeamMembersCanLootText = "All team members can loot these remains.";

        void AnnounceLootRights(Identity lootWinner)
        {
            if (!_registry.TryGet(lootWinner, out Dynel? winnerDynel) || winnerDynel is not Player winner)
                return;

            TeamSnapshot? team = _playfield.GetService<TeamService>()?.GetTeam(winner);
            if (team == null)
            {
                ClientFeedback.Send(winner, ClientFeedback.CanLootRemains);
                return;
            }

            if (_playfield.GetService<Chat.VicinityChatRelay>()?.Announce(AllTeamMembersCanLootText, team.MemberIds) == true)
                return;

            foreach (int memberId in team.MemberIds)
            {
                var member = new Identity { Type = winner.Identity.Type, Instance = memberId };
                if (_registry.TryGet(member, out Dynel? memberDynel) && memberDynel is Player teammate)
                    ClientFeedback.Send(teammate, ClientFeedback.AllTeamMembersCanLootRemains);
            }
        }

        /// <summary>
        /// Spawns a corpse for a dead character. Resolves loot before cell registration (spawn packet).
        /// </summary>
        public Corpse SpawnCorpse(Character dead) => SpawnCorpse(dead, Random.Shared);

        internal Corpse SpawnCorpse(Character dead, Random random)
        {
            ArgumentNullException.ThrowIfNull(dead);

            if (dead is NpcCharacter { DurableCorpse: { } saved })
                return PublishWorldCorpse(saved, announceRights: true);

            Corpse corpse = PrepareCorpse(_registry.AllocateCorpseIdentity(), dead, DateTime.UtcNow, durable: false, random);
            if (corpse.LootWinner != Identity.None)
                AnnounceLootRights(corpse.LootWinner);
            RegisterCorpse(corpse, dead is NpcCharacter && !dead.PlayersEarnedSpoils());
            return corpse;
        }

        private Corpse PrepareCorpse(Identity identity, Character dead, DateTime publishAt, bool durable, Random? random = null)
        {
            Corpse corpse = new Corpse(identity, dead, _gameData, durable)
            {
                Playfield = _playfield,
                SpawnSource = SpawnSource.Corpse
            };

            if (dead.TryGetLootWinner(out Identity lootWinner) && lootWinner.Instance != 0)
            {
                corpse.LootWinner = lootWinner;
                corpse.ReservedUntilUtc = publishAt.AddSeconds(Corpse.LootReserveSeconds);
            }

            // An NPC killed by NPCs, with no player over the damage bar, leaves no loot roll and no credits.
            bool forfeited = dead is NpcCharacter && !dead.PlayersEarnedSpoils();
            if (forfeited)
                corpse.ForfeitSpoils();

            corpse.ResolveLoot(_hashItems,
                _playfield.GetService<Configuration.GameplaySettings>()?.Loot.QualityVariancePercent ?? new Configuration.GameplayLoot().QualityVariancePercent,
                durable ? (low, high, quality) => _items.Create(low, high, quality, AORebirth.Enums.ItemSource.Loot) : null,
                random ?? Random.Shared);
            return corpse;
        }

        private void RegisterCorpse(Corpse corpse, bool forfeited = false)
        {
            _registry.Register(corpse);
            _playfield.GetRequiredService<PlayfieldLocality>().RegisterDynel(corpse);

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Spawned corpse id={0} owner={1} name={2} loot={3}{4}",
                    corpse.Identity.Instance,
                    corpse.Owner.Instance,
                    corpse.Name,
                    corpse.Loot.Content.Count,
                    forfeited ? " spoils=forfeited (NPC kill)" : string.Empty));
        }

        /// <summary>
        /// Materializes every Dynels.dat record as a <see cref="StaticDynel"/> on this playfield.
        /// </summary>
        public int LoadStaticDynels()
        {
            PlayfieldDynels? dynels = _playfield.Geometry.Dynels;
            if (dynels?.Dynels == null)
                return 0;

            int spawned = 0;
            for (int i = 0; i < dynels.Dynels.Count; i++)
            {
                PlayfieldDynel record = dynels.Dynels[i];
                StaticDynel dynel = CreateStaticDynel(record);
                _registry.Register(dynel);
                _playfield.GetRequiredService<PlayfieldLocality>().RegisterDynel(dynel);
                _playfield.WorldAccess.Instance?.BindStaticDoor(dynel);
                _playfield.GetRequiredService<AreaTriggerService>().Register(dynel);
                spawned++;
            }

            _playfield.GetRequiredService<AreaTriggerService>().Initialize();

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Loaded static dynels playfield={0} count={1}",
                    _playfield.Identity.Instance,
                    spawned));

            return spawned;
        }

        StaticDynel CreateStaticDynel(PlayfieldDynel record)
        {
            var identity = new Identity
            {
                Type = (IdentityType)record.IdentityType,
                Instance = record.IdentityInstance
            };

            ItemTemplate template = _items.CreateTemplate(record.TemplateId, record.TemplateId, 1);
            template = DynelEventSpells.WithOnUseFromDynel(template, record);
            StaticDynel dynel;
            if (MissionTerminal.IsMissionTerminalType(identity.Type))
                dynel = new MissionTerminal(identity, template);
            else if (VendingMachine.IsVendingMachineType(identity.Type))
                dynel = new VendingMachine(_registry.AllocateVendingMachineIdentity(), template)
                {
                    PlacementIdentity = identity
                };
            else
                dynel = new PlayfieldStaticDynel(identity, template);

            // Placement state overrides shared template defaults (including the authored state-machine resource).
            if (record.Blob is { Length: > 12 })
            {
                try
                {
                    DynelBlob blob = new ItemBase().ReadDynelBlob(record.Blob);
                    foreach (KeyValuePair<int, int> stat in blob.AppliedStats)
                        dynel.Stats.Set((CharacterStat)stat.Key, stat.Value, StatDetail.Base);
                }
                catch (Exception exception)
                {
                    _logger.Warn("Static placement state unreadable for " + identity + ": " + exception.GetType().Name);
                }
            }

            dynel.Playfield = _playfield;
            dynel.Position = new Vector3(record.Position.X, record.Position.Y, record.Position.Z);
            dynel.Rotation = new Quaternion(
                record.Heading.X,
                record.Heading.Y,
                record.Heading.Z,
                record.Heading.W);
            dynel.SpawnSource = SpawnSource.StaticDynel;
            return dynel;
        }

        /// <summary>One registry snapshot per tick for the expiry passes (a fresh copy per pass was 10% of tick garbage).</summary>
        readonly List<Dynel> _tickSnapshot = new();

        /// <summary>Lifetime / expiry pass. Called from <see cref="Playfield.Tick"/> after inbound drain.</summary>
        public void Tick() => Tick(0);

        internal void Tick(double elapsed)
        {
            DespawnExpiredLinkDeadPlayers();
            PublishRecoveredWorldCorpses();
            TickEquipmentDeathSpawns();
            TickQuestEncounters();
            TickInstanceActivities(elapsed);
            TickObjectiveEncounters(elapsed);
            _playfield.GetRequiredService<Pets.PetService>().DismissUnclaimed(DateTime.UtcNow);
            _registry.CopyDynels(_tickSnapshot);
            DespawnExpiredCorpses(_tickSnapshot);
            DespawnEmptyLootables(_tickSnapshot);
            DespawnExpiredWorldItems(_tickSnapshot);
            DespawnExpiredNpcs(_tickSnapshot);
            _tickSnapshot.Clear();
        }

        private void DespawnExpiredNpcs(List<Dynel> snapshot)
        {
            DateTime now = WorldItemUtcNow;
            foreach (Dynel dynel in snapshot)
                if (dynel is NpcCharacter { IsDead: false, ExpiresAtUtc: { } expiry } npc && expiry <= now && IsLive(npc))
                    DespawnNpc(npc);
        }

        internal DateTime ChildSummonExpiry(DateTime parentExpiry, int lifetimeSeconds)
        {
            DateTime childExpiry = WorldItemUtcNow.AddSeconds(lifetimeSeconds);
            return childExpiry < parentExpiry ? childExpiry : parentExpiry;
        }

        internal bool CanUseInstanceExit(WorldItem item, Player player)
        {
            if (_playfield.IsDisposed || !IsLive(item) || !IsLive(player) || item.IsExpired(WorldItemUtcNow)
                || player.IsDead || player.IsPersistenceQuarantined || player.Session is not { IsTransferring: false } session
                || !ReferenceEquals(session.Player, player))
                return false;

            // A raid resident can lose membership while the exit is still in the world.
            // Only the original admitted occupant may use it, subject to the device's own requirements.
            if (_playfield.UsesPrivateProxy && _playfield.MetaData?.RaidInstance is { TeamOnly: false, SoloOnly: false })
                return !session.IsClosed && _registry.TryGet(player.Identity, out var resident) && ReferenceEquals(resident, player)
                    && _registry.TryGet(item.Identity, out var device) && ReferenceEquals(device, item)
                    && _playfieldManager.CanUseRaidExit(_playfield, player) && item.CanBeginUse(player);

            return _playfieldManager.CanReconnectToRaid(_playfield, player) && item.CanBeginUse(player);
        }

        /// <summary>Still on this playfield: an earlier pass this tick may have despawned it (Playfield is then null).</summary>

        bool IsLive(Dynel dynel) => ReferenceEquals(dynel.Playfield, _playfield);

        /// <summary>Temporary world items (player drops) leave once their lifetime is up.</summary>
        void DespawnExpiredWorldItems(List<Dynel> snapshot)
        {
            DateTime now = WorldItemUtcNow;
            List<WorldItem>? expired = null;
            for (int i = 0; i < snapshot.Count; i++)
            {
                if (snapshot[i] is WorldItem item && IsLive(item) && item.IsExpired(now))
                    (expired ??= new List<WorldItem>()).Add(item);
            }

            if (expired == null)
                return;
            foreach (WorldItem item in expired)
                DespawnStatic(item);
        }

        void DespawnExpiredCorpses(List<Dynel> snapshot)
        {
            for (int i = 0; i < snapshot.Count; i++)
            {
                if (snapshot[i] is not Corpse corpse || !IsLive(corpse) || !corpse.IsExpired)
                    continue;

                if (corpse.DurableId > 0)
                    ExpireWorldCorpse(corpse.DurableId);
                DespawnLootable(corpse);
            }
        }

        /// <summary>
        /// Despawns opened lootables whose loot is empty after the 1s delay.
        /// </summary>
        void DespawnEmptyLootables(List<Dynel> snapshot)
        {
            for (int i = 0; i < snapshot.Count; i++)
            {
                if (snapshot[i] is not LootableDynel lootable || !IsLive(lootable) || !lootable.ShouldDespawnEmpty)
                    continue;

                DespawnLootable(lootable);
            }
        }

        /// <summary>Removes a corpse from the playfield (visibility + registry).</summary>
        public void DespawnCorpse(Corpse corpse) => DespawnLootable(corpse);

        /// <summary>Removes a lootable dynel from the playfield (visibility + registry).</summary>
        public void DespawnLootable(LootableDynel lootable)
        {
            ArgumentNullException.ThrowIfNull(lootable);

            if (lootable.IsOpen)
                lootable.Close();
            lootable.ReleaseClientHandles();

            Identity identity = lootable.Identity;
            _playfield.GetRequiredService<PlayfieldLocality>().UnregisterDynel(lootable);
            _registry.Unregister(identity);
            lootable.Playfield = null;

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Despawned lootable {0} id={1} playfield={2}",
                    lootable.GetType().Name,
                    identity.Instance,
                    _playfield.Identity.Instance));
        }

        public Player SpawnPlayer(IZoneSession session, CharacterHydrationResult hydration)
        {
            ArgumentNullException.ThrowIfNull(session);
            ArgumentNullException.ThrowIfNull(hydration);

            // Validate before constructing a player, acquiring Online ownership or touching inventory.
            CharacterHydrationValidator.RequireValid(hydration);
            if (!_playfield.AllowsCityAdmission(hydration.Organization))
                throw new InvalidOperationException("Character does not belong to this city.");

            CharacterRecord character = hydration.Character;
            int characterId = character.Id;
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(characterId);

            Identity identity = new Identity
            {
                Type = IdentityType.CanbeAffected,
                Instance = characterId
            };

            Player player = ActivatorUtilities.CreateInstance<Player>(_services, identity);
            player.Playfield = _playfield;
            player.SpawnSource = SpawnSource.Player;
            IDisposable? ownership = _snapshot.AcquireOnlineOwnership(characterId);
            bool registered = false;
            try
            {
                _services.GetRequiredService<PlayerHydrator>().Apply(player, hydration);
                player.SaveState.SeedPersisted(character, hydration.Stats);
                int savedCash = player.Stats.GetOrZero(CharacterStat.Cash, StatDetail.Base);
                if (savedCash > Characters.CashLimit.Max)
                {
                    player.Stats.Set(CharacterStat.Cash, Characters.CashLimit.Max, StatDetail.Base, dirty: true);
                    _logger.Warn(string.Format(CultureInfo.InvariantCulture,
                        "Character {0} held {1} credits, above the {2} cap; reduced to the cap", characterId, savedCash,
                        Characters.CashLimit.Max));
                }
                if (_playfield is QuestDungeonPlayfield || _playfield.City != null)
                {
                    // A fresh motor starts airborne. Its first physics step can slide an idle
                    // player down a city landing or into a generated dungeon's walk-out volume.
                    if (_playfield.TrySnapFeetToFloor(player.Position, out Vector3 floor))
                        player.Motor.PlaceOnGround(floor);
                }
                else
                {
                    player.Position = _playfield.SnapFeetToFloor(player.Position);
                }
                player.Rebase();
                PlayerSpawnPayloadValidator.RequireValid(player);
                PlayerSpawnPayloadValidator.RequireValidMessages(player.BuildSpawnMessage(), player.BuildFullCharacterMessage(), player.IsGm);
                _playfieldManager.RegisterPlayer(player);
                _registry.Register(player);
                registered = true;
                // A fresh login can return to a field the character left through a door.
                // Sample the landing alone, without sweeping from the previous session.
                _playfield.GetService<WorldSimulationAccess>()?.Instance?.DropCharacterTriggerMemory(characterId);
                _playfield.GetRequiredService<PlayfieldLocality>().RegisterDynel(player);
                player.EnterOnline(session);
                player.AttachOnlineOwnership(ownership);
                ownership = null;
            }
            catch
            {
                if (registered)
                {
                    _playfield.GetRequiredService<PlayfieldLocality>().UnregisterDynel(player);
                    _registry.Unregister(identity);
                }
                _playfieldManager.UnregisterPlayer(player);
                if (ReferenceEquals(session.Player, player)) session.UnbindPlayer();
                player.Session = null;
                player.Playfield = null;
                throw;
            }
            finally
            {
                if (ownership != null)
                    _snapshot.AbandonOnlineOwnership(characterId, ownership);
            }

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Spawned player {0} name={1} at ({2},{3},{4})",
                    characterId,
                    character.Name,
                    character.X,
                    character.Y,
                    character.Z));

            return player;
        }

        static void SendSpawnMovement(IZoneSession session, Player player)
        {
            foreach (CharDCMoveMessage move in player.Motor.BuildSpawnMoves())
                session.Send(move);
        }

        /// <summary>Called from <see cref="Playfield.Tick"/> via inbound drain only.</summary>
        public void CompletePendingSpawn(IZoneSession session, PendingSpawnInboundItem command)
        {
            ArgumentNullException.ThrowIfNull(session);
            ArgumentNullException.ThrowIfNull(command);

            lock (session)
            {
                CompletePendingSpawnCore(session, command);
            }
        }

        private void CompletePendingSpawnCore(IZoneSession session, PendingSpawnInboundItem command)
        {
            if (session.State != SessionState.Loading)
            {
                return;
            }

            int characterId = command.Hydration.Character.Id;
            if (_playfieldManager.FindPlayer(characterId, out _))
            {
                CompletePendingReconnect(session, new PendingReconnectInboundItem
                {
                    Session = session,
                    CharacterId = characterId
                });
                return;
            }
            using Metrics.TickStallWatch.StageScope stageScope = Metrics.TickStallWatch.Enter("arrive.hydrate", characterId);
            Player player = SpawnPlayer(session, command.Hydration);
            // Worn items this playfield's playshift requirements forbid go ineffective before FullCharacter.
            ZoneEngine_New.Core.Inventory.PlayshiftItems.Refresh(player);
            if (command.Envelope != null)
            {
                // Arriving from another zone instance: the zone-change rules a same-instance arrival applies.
                // Buffs with a playshift requirement the character no longer meets end before FullCharacter.
                Nanos.NanoRuntime.StripPlayshiftFailures(player);
                if (command.Envelope.ExitProxyDoor != 0 && _playfield is ACGPlayfield acg)
                    acg.World?.RegisterExitProxyDoor(command.Envelope.ExitProxyDoor);
            }

            // Stripping a nano queues its stat rebase. Settle it before the owner and observers get their HP snapshots.
            _playfield.RebasePendingStats(player);

            // Fly the playfield no longer allows ends before FullCharacter reports the movement mode.
            player.Motor.RefreshFlightAuthority();

            Metrics.TickStallWatch.Stage("arrive.self", characterId);
            session.State = SessionState.SpawnReady;
            // InitiateCompression + ChatServerInfo + PlayfieldAnarchyF + GameTime are sent from ZoneLoginHandler.
            // Retail follows PlayfieldAnarchyF with a DoorStatusUpdate per door, before any SimpleCharFullUpdate.
            _playfield.WorldAccess.Instance?.Doors.SendStates(session);

            _playfieldManager.Teams.AttachPlayer(player);
            // From another instance with a team: the client's team window stays; FullCharacter carries its stats.
            if (command.Envelope?.Team != null)
                _playfieldManager.Teams.ApplyArrivedTeam(player, command.Envelope.Team);
            SimpleCharFullUpdateMessage spawn = player.BuildSpawnMessage();
            FullCharacterMessage full = player.BuildFullCharacterMessage();
            PlayerSpawnPayloadValidator.RequireValidMessages(spawn, full, player.IsGm);
            ScfuSendLog.Write(spawn);
            session.Send(spawn);
            SendSpawnMovement(session, player);
            foreach (WeaponItemFullUpdateMessage wifu in player.BuildWeaponInstanceMessages())
                session.Send(wifu);
            _playfield.GetService<Quests.IGeneratedMissionLifecycleModule>()?.SendCarriedObjectives(player);
            foreach (MessageBody stance in player.BuildCombatStanceMessages())
                session.Send(stance);
            // The client establishes vending dynels at the pre-FullCharacter world-entry
            // boundary. The complete locality activation below sends every remaining dynel.
            _playfield.GetRequiredService<PlayfieldLocality>().PrimeVendingMachineVisibility(player);
            SendRetailWorldEntryReadyBlock(session, player);
            player.Inventory.ResetClientWeaponBindings(full.InventorySlots);
            session.Send(full);
            player.MarkServerInPlay(DateTime.UtcNow);
            // The receive loop may enqueue the client's acknowledgment as soon as completion is sent.
            session.State = SessionState.InPlay;
            SendRetailWorldEntryCompletion(session, player);
            player.SendPerkActions();

            Metrics.TickStallWatch.Stage("arrive.teams", characterId);
            _playfieldManager.Teams.AttachPlayer(player);
            _playfieldManager.Teams.RefreshPlayer(player, preserveRoster: command.Envelope?.Team != null);

            Metrics.TickStallWatch.Stage("arrive.visibility", characterId);
            _playfield.GetService<Organizations.OrgMembershipService>()?.Attach(player);
            _playfield.GetService<Characters.CharacterPlayedClock>()?.Start(characterId, player.Name ?? string.Empty);
            TryEnsureMissionChests();
            // Visibility must activate even when journal/quest restore fails; otherwise nearby
            // hash-spawns never send SCFU and the client cannot see or tab NPCs.
            _playfield.GetRequiredService<PlayfieldLocality>()
                .ActivatePlayerVisibility(player, awaitClientReady: command.Envelope != null);
            Metrics.TickStallWatch.Stage("arrive.content", characterId);
            _playfieldManager.WorldKillXp?.Request(player);
            TryRestorePostSpawnContent(player);
            // A fresh client's overflow window is empty: send the saved one.
            OverflowGrants.Resend(player);
            if (command.Envelope != null)
                World.EnvelopeApplier.SummonPets(_playfield, player, command.Envelope, _logger);
            else
                Modules.ModuleHooks.PlayerLoggedIn(_playfield, player);
            Modules.ModuleHooks.PlayerEntered(_playfield, player);

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "ZoneLogin completed character={0} playfield={1}",
                    characterId,
                    command.Hydration.Character.Playfield));
        }

        /// <summary>Called from <see cref="Playfield.Tick"/> via inbound drain only.</summary>
        public void CompletePendingReconnect(IZoneSession session, PendingReconnectInboundItem command)
        {
            ArgumentNullException.ThrowIfNull(session);
            ArgumentNullException.ThrowIfNull(command);

            lock (session)
            {
                CompletePendingReconnectCore(session, command);
            }
        }

        private void CompletePendingReconnectCore(IZoneSession session, PendingReconnectInboundItem command)
        {
            if (session.State != SessionState.Loading)
                return;

            int characterId = command.CharacterId;
            if (!_playfieldManager.FindPlayer(characterId, out Player player)
                || !ReferenceEquals(player.Playfield, _playfield))
            {
                _logger.Warn(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Reconnect failed character={0}: not present on playfield {1}",
                        characterId,
                        _playfield.Identity.Instance));
                session.Close();
                return;
            }

            if (player.IsPersistenceQuarantined)
            {
                // An uncertain durable transaction invalidates this in-memory aggregate.
                // Remove it without writing it back; the next login must hydrate storage.
                DespawnPlayer(player);
                session.Close();
                return;
            }

            // Membership can end between the initial reconnect check and the owning tick.
            if (!_playfield.AllowsCityAdmission(player.Organization))
            {
                session.Close();
                return;
            }

            if (!_playfieldManager.CanReconnectToRaid(_playfield, player))
            {
                // Save normally, then have fresh login apply the raid's authored exit if access is gone.
                DespawnPlayer(player);
                session.Close();
                return;
            }

            // Reject a damaged retained aggregate before stealing or publishing session ownership.
            PlayerSpawnPayloadValidator.RequireValid(player);
            PlayerSpawnPayloadValidator.RequireValidMessages(player.BuildSpawnMessage(), player.BuildFullCharacterMessage(), player.IsGm);
            StealSessionIfNeeded(player, session);
            player.EnterOnline(session);
            _playfield.RebasePendingStats(player);
            // The reconnecting client starts with no keys held: whatever the old connection was doing (a crash never
            // sends its key releases) must not come back in the spawn's movement status.
            player.StopInPlace();

            session.State = SessionState.SpawnReady;
            // A retained player still reconnects into a rebuilt client world. Restore authored door state
            // at the same pre-SCFU boundary as initial entry, including the close-inhibit latch.
            _playfield.WorldAccess.Instance?.Doors.SendStates(session);

            PlayerSpawnPayloadValidator.RequireValid(player);

            SimpleCharFullUpdateMessage reconnectSpawn = player.BuildSpawnMessage();
            FullCharacterMessage reconnectFull = player.BuildFullCharacterMessage();
            PlayerSpawnPayloadValidator.RequireValidMessages(reconnectSpawn, reconnectFull, player.IsGm);
            ScfuSendLog.Write(reconnectSpawn);
            session.Send(reconnectSpawn);
            SendSpawnMovement(session, player);
            foreach (WeaponItemFullUpdateMessage wifu in player.BuildWeaponInstanceMessages())
                session.Send(wifu);
            _playfield.GetService<Quests.IGeneratedMissionLifecycleModule>()?.SendCarriedObjectives(player);
            foreach (MessageBody stance in player.BuildCombatStanceMessages())
                session.Send(stance);
            // Reconnect must use the same pre-FullCharacter vending boundary as initial entry.
            _playfield.GetRequiredService<PlayfieldLocality>().PrimeVendingMachineVisibility(player);
            SendRetailWorldEntryReadyBlock(session, player);
            player.Inventory.ResetClientWeaponBindings(reconnectFull.InventorySlots);
            session.Send(reconnectFull);
            player.MarkServerInPlay(DateTime.UtcNow);
            session.State = SessionState.InPlay;
            SendRetailWorldEntryCompletion(session, player);
            player.SendPerkActions();

            _playfieldManager.Teams.AttachPlayer(player);
            // Zoning retains the client roster (capture 2026-10-06T16:36:31Z); reconcile only changes missed
            // during transfer. A fresh client needs the full initial roster instead.
            _playfieldManager.Teams.RefreshPlayer(player, preserveRoster: player.ZoneReconnectPending);
            // A zoning client keeps its overflow window; a reconnecting one starts empty and gets it again.
            bool freshClient = !player.ZoneReconnectPending;
            player.ZoneReconnectPending = false;

            _playfield.GetService<Organizations.OrgMembershipService>()?.Attach(player);
            _playfield.GetService<Characters.CharacterPlayedClock>()?.Start(player.Identity.Instance, player.Name ?? string.Empty);
            TryEnsureMissionChests();
            _playfield.GetRequiredService<PlayfieldLocality>().ActivatePlayerVisibility(player, awaitClientReady: true);
            _playfieldManager.WorldKillXp?.Request(player, reconnect: true);
            TryRestorePostSpawnContent(player);
            if (freshClient)
                OverflowGrants.Resend(player);

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "ZoneReconnect completed character={0} playfield={1}",
                    characterId,
                    _playfield.Identity.Instance));
        }

        /// <summary>
        /// Mission/quest restore must not block locality visibility. A bad frozen offer previously
        /// aborted spawn completion before <see cref="PlayfieldLocality.ActivatePlayerVisibility"/>,
        /// so hash-spawned NPCs never sent SCFU to the joining player.
        /// </summary>
        void TryRestorePostSpawnContent(Player player)
        {
            // Pets still waiting here since the character logged out serve it again; the client lists its pets once it
            // has zoned in (or reconnected).
            _playfield.GetRequiredService<Pets.PetService>().ReclaimAwaitingPets(player);
            if (player.OwnedPets.Count > 0)
                _playfield.GetRequiredService<Pets.PetService>().AnnounceOwnedPets(player);

            TryRestoreJournal(player);
        }

        /// <summary>
        /// Puts the active quests, authored missions and mission key names back in the client. Every playfield load
        /// on the client drops its quest journal, so this runs after zone entry and after an in-zone reload.
        /// </summary>
        void TryRestoreJournal(Player player)
        {
            try
            {
                if (player.Session is { } session)
                    Quests.QuestJournalPublication.PrepareForReload(player, session);
                _playfieldManager.AuthoredQuests.Restore(player);
            }
            catch (Exception ex)
            {
                _logger.Error(
                    ex,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Authored quest restore failed character={0}; continuing with world visibility",
                        player.Identity.Instance));
            }

            _playfield.GetService<Quests.IGeneratedMissionLifecycleModule>()?.Restore(player);
        }

        /// <summary>
        /// GameTime from the shared world clock (Gameplay.json worldClock, moved by .gametime). The session records the
        /// server seconds it carried: the mission and perk timers sent afterwards are given in that clock.
        /// </summary>
        public void SendGameTime(IZoneSession session, Player player)
        {
            DateTime now = DateTime.UtcNow;
            GameClock.Reading reading = GameClock.Now(
                _playfield.GetService<ZoneEngine_New.Core.Configuration.GameplaySettings>()?.WorldClock, now);
            if (session is IGameTimeSession clock)
                clock.RecordGameTimeSynchronization(now, reading.ServerSeconds);
            session.Send(GameClock.BuildMessage(player.Identity, reading), _playfield.ClientPlayfieldId, player.Identity.Instance);
        }

        private void SendRetailWorldEntryReadyBlock(IZoneSession session, Player player)
        {
            // Official capture 20260623-042326 sends the entering player's SCFU and
            // weapon state before GameTime, then SocialStatus before FullCharacter.
            SendGameTime(session, player);

            // Before FullCharacter, so it carries the perk reset time in the clock just given.
            player.SyncLastPerkResetTime();

            session.Send(
                new StatMessage
                {
                    Identity = player.Identity,
                    Unknown = 1,
                    Stats =
                    [
                        new GameTuple<CharacterStat, uint>
                        {
                            Value1 = CharacterStat.SocialStatus,
                            Value2 = (uint)player.Stats.GetOrZero(CharacterStat.SocialStatus, StatDetail.Base)
                        }
                    ]
                });

            // Capture 20260623-042326: Clan then ClanLevel as separate Stat messages (Unknown=0).
            int clanId = player.Stats.GetOrZero(CharacterStat.Clan, StatDetail.Base);
            if (clanId > 0)
            {
                session.Send(new StatMessage
                {
                    Identity = player.Identity,
                    Unknown = 0,
                    Stats = [new GameTuple<CharacterStat, uint> { Value1 = CharacterStat.Clan, Value2 = (uint)clanId }]
                });
                session.Send(new StatMessage
                {
                    Identity = player.Identity,
                    Unknown = 0,
                    Stats =
                    [
                        new GameTuple<CharacterStat, uint>
                        {
                            Value1 = CharacterStat.ClanLevel,
                            Value2 = (uint)player.Stats.GetOrZero(CharacterStat.ClanLevel, StatDetail.Base)
                        }
                    ]
                });
            }
        }

        private void SendRetailWorldEntryCompletion(IZoneSession session, Player player)
        {
            // Both captured retail zone transitions finish the ready block with
            // towers, cities and SpecialAttackWeapon before the client sends CharInPlay.
            var playfieldIdentity = new Identity
            {
                Type = IdentityType.Playfield2,
                Instance = _playfield.ClientPlayfieldId
            };

            session.Send(
                new PlayfieldAllTowersMessage
                {
                    Identity = playfieldIdentity,
                    Unknown1 = []
                });
            session.Send(
                new PlayfieldAllCitiesMessage
                {
                    Identity = playfieldIdentity,
                    Unknown = 0,
                    Payload = _cityHouses
                });
            session.Send(player.BuildSpecialAttackWeaponMessage());
        }

        void DespawnExpiredLinkDeadPlayers()
        {
            DateTime now = DateTime.UtcNow;
            foreach (Player player in _registry.PlayerEntities())
            {
                // A retained member without an organization cannot rebind in a private city.
                // Retire through normal logout so a fresh admission can resolve the exit.
                bool lostCity = _playfield.City != null && player.Organization == null
                    && player.ConnectionPhase == PlayerConnectionPhase.LinkDead && player.LinkDeadUntilUtc.HasValue
                    && player.Session == null && !player.ZoneReconnectPending;
                if (player.SaveState.ProgressionPending || (!lostCity && !player.HasLinkDeadExpired(now)))
                    continue;

                DespawnPlayer(player);
            }
        }

        /// <summary>Intentional logout / remove player from the playfield and close the session.</summary>
        public void LogoutPlayer(Player player)
        {
            ArgumentNullException.ThrowIfNull(player);
            DespawnPlayer(player);
        }

        /// <summary>
        /// Soft-leave for cross-playfield transfer. Keeps <see cref="PlayfieldManager"/> registration and session.
        /// </summary>
        public void LeaveForTransfer(Player player)
        {
            ArgumentNullException.ThrowIfNull(player);
            if (!ReferenceEquals(player.Playfield, _playfield))
                throw new InvalidOperationException("Player is not on this playfield.");

            // Zoning ends a /terminate countdown.
            if (ReferenceEquals(_stages?.Recipient, player))
                ResetFormations();
            player.CancelSelfTermination();
            _playfield.GetService<Organizations.OrgMembershipService>()?.Detach(player);
            _playfield.GetService<Characters.CharacterPlayedClock>()?.Stop(player.Identity.Instance);

            // Pets zone with their owner, as the same NPCs: they leave here and arrive with it.
            _playfield.GetRequiredService<Pets.PetService>().LeaveWithOwner(player);

            // Zoning ends the fight on the client too. Retail sends the leaving player two StopFights before the
            // N3Teleport (capture 2026-10-14T20:12:33Z: Attack, then StopFight x2, then N3Teleport to 3089); without
            // them the client keeps attacking in the new zone. Observers see it stop once.
            if (player.FightingTarget.Instance != 0)
            {
                var stop = new StopFightMessage { Identity = player.Identity, Unknown = 0, Unknown1 = 1 };
                player.Cell?.Announce(stop);
                player.Session?.Send(stop);
            }

            player.SetFightingTarget(Identity.None);
            player.SetTarget(Identity.None);

            player.InterruptTimedActions(TimedActionInterrupt.LeavePlayfield);
            _trades.Cancel(player, "left playfield");
            _flush.HardFlush(player);

            PlayfieldLocality locality = _playfield.GetRequiredService<PlayfieldLocality>();
            locality.DeactivatePlayerVisibility(player);
            locality.UnregisterDynel(player);
            _registry.Unregister(player.Identity);
            player.Playfield = null;
            Modules.ModuleHooks.PlayerLeft(_playfield, player);

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Player {0} left playfield {1} for transfer",
                    player.Identity.Instance,
                    _playfield.Identity.Instance));
        }

        /// <summary>
        /// Death respawn when the hospital is on the current playfield. Mirrors live in-zone respawn:
        /// N3Teleport, playfield ready block, self spawn packets, then DeathRespawn action.
        /// </summary>
        public void CompleteSamePlayfieldDeathRespawn(Player player, Vector3 landing)
        {
            ArgumentNullException.ThrowIfNull(player);
            ArgumentNullException.ThrowIfNull(landing);

            if (player.Session == null)
                return;

            Pets.PetService pets = _playfield.GetRequiredService<Pets.PetService>();
            pets.RemoveClientPetEntries(player);
            if (SendSamePlayfieldArrival(player, landing, awaitClientReady: true))
            {
                player.SendDeathRespawnAction();
                // Re-read current ownership: a released or expired charm must not be announced again.
                pets.AnnounceOwnedPets(player);
            }
        }

        /// <summary>
        /// Reloads the player where they stand: the same arrival sequence as an in-zone respawn, so the
        /// client rebuilds the character (equipment, stats, nanos) from a fresh full update, and observers
        /// see a fresh spawn.
        /// </summary>
        public void ReloadInPlace(Player player)
        {
            ArgumentNullException.ThrowIfNull(player);
            if (player.Session == null || player.IsDead)
                return;

            SendSamePlayfieldArrival(player, player.Position, awaitClientReady: false);
        }

        /// <summary>
        /// N3Teleport, playfield ready block, self spawn packets, then locality visibility. The client drops
        /// every dynel on the teleport, so the player's visible set is cleared first and activation resends
        /// all of it, including cells the player could already see.
        /// </summary>
        bool SendSamePlayfieldArrival(Player player, Vector3 landing, bool awaitClientReady)
        {
            IZoneSession? session = player.Session;
            if (session == null || (awaitClientReady && (session.State != SessionState.InPlay
                || !ReferenceEquals(session.Player, player) || !ReferenceEquals(player.Playfield, _playfield))))
                return false;

            PlayfieldLocality locality = _playfield.GetRequiredService<PlayfieldLocality>();
            locality.DeactivatePlayerVisibility(player);

            // Loot the player has open closes while the client still has it: the teleport drops it client-side, and
            // left open here it would take two uses to reopen (the first only closes it).
            foreach (Identity loot in player.Inventory.KnownLootIdentities())
            {
                if (_registry.TryGet(loot, out Dynel? dynel) && dynel is LootableDynel lootable
                    && lootable.OpenerIdentity == player.Identity)
                    lootable.Close();
            }

            int characterId = player.Identity.Instance;
            int playfieldId = _playfield.Identity.Instance;

            Vector3 onFloor = _playfield.SnapFeetToFloor(landing);
            session.SendSamePlayfieldRespawnTeleport(onFloor);
            // The client rebuilds this character standing still: drop input held before death (its key releases
            // never arrive) and any path, or observers are told it is still running.
            player.Motor.ResetForPlayfieldTransfer(onFloor);
            // The rebuilt character has no bag contents on the client: forget what was sent, so the next use of a
            // bag sends its contents again instead of only opening a bag the client knows nothing about.
            player.Inventory.ResetBackpackClientState();

            session.Send(
                _playfield.CreatePlayfieldAnarchyFMessage(
                    new SmokeLounge.AOtomation.Messaging.GameData.Vector3
                    {
                        X = onFloor.xf,
                        Y = onFloor.yf,
                        Z = onFloor.zf
                    }),
                playfieldId,
                characterId);

            SimpleCharFullUpdateMessage spawn = player.BuildSpawnMessage();
            ScfuSendLog.Write(spawn);
            session.Send(spawn);
            SendSpawnMovement(session, player);
            foreach (WeaponItemFullUpdateMessage wifu in player.BuildWeaponInstanceMessages())
                session.Send(wifu);
            _playfield.GetService<Quests.IGeneratedMissionLifecycleModule>()?.SendCarriedObjectives(player);
            foreach (MessageBody stance in player.BuildCombatStanceMessages())
                session.Send(stance);
            FullCharacterMessage full = player.BuildFullCharacterMessage();
            player.Inventory.ResetClientWeaponBindings(full.InventorySlots);
            session.Send(full);
            // Reclaim reloads the character on the same connection. The previous life's
            // CharInPlay must not suppress the new acknowledgment or allow stale movement.
            if (awaitClientReady)
                player.MarkServerInPlay(DateTime.UtcNow);
            player.SendPerkActions();

            SendGameTime(session, player);
            player.SyncLastPerkResetTime();
            player.FlushDirtyStats();

            TryEnsureMissionChests();
            locality.ActivatePlayerVisibility(player, awaitClientReady);
            // The teleport reloads the playfield on the client, which clears its quest journal.
            TryRestoreJournal(player);
            return true;
        }

        private void TryEnsureMissionChests()
        {
            if (_playfield is not QuestDungeonPlayfield dungeon)
                return;
            try { dungeon.EnsureChestPopulation(); }
            catch (Exception exception)
            {
                _logger.Error(exception, "Mission chest admission initialization failed; continuing world visibility quest=" + dungeon.QuestId);
            }
        }

        /// <summary>
        /// Soft-arrive after cross-playfield transfer. Does not activate locality visibility (reconnect does).
        /// </summary>
        public void ArriveFromTransfer(Player player, Vector3 position)
        {
            ArgumentNullException.ThrowIfNull(player);
            ArgumentNullException.ThrowIfNull(position);

            player.Motor.ResetForPlayfieldTransfer(position);
            // A route already placed on the destination floor must stay grounded while the client rebinds.
            if (_playfield.TrySnapFeetToFloor(position, out Vector3 floor)
                && (floor.yf == position.yf || ((_playfield.UsesPrivateProxy || _playfield.MetaData?.WorldCoordinates != null)
                    && Playfield.InstanceStandingPosition(floor).yf == position.yf)))
                player.Motor.PlaceOnGround(position);
            player.ZoneReconnectPending = true;
            player.Inventory.ResetBackpackClientState();
            player.Playfield = _playfield;
            player.Logger = _logger;
            _registry.Register(player);
            _playfield.GetService<Organizations.OrgMembershipService>()?.Attach(player);
            _playfield.GetService<Characters.CharacterPlayedClock>()?.Start(player.Identity.Instance, player.Name ?? string.Empty);
            _playfield.GetRequiredService<PlayfieldLocality>().RegisterDynel(player);
            // Remove ineligible buffs, then settle their bonuses before publishing the destination state.
            Nanos.NanoRuntime.StripPlayshiftFailures(player);
            // Worn items go ineffective (or work again) by the same requirements.
            ZoneEngine_New.Core.Inventory.PlayshiftItems.Refresh(player);
            _playfield.RebasePendingStats(player);
            // A flyer that just went ineffective (a Yalmaha in the Shadowlands) leaves Fly now, not on the next tick: the
            // FullCharacter the client gets carries CurrentMovementMode, and Fly there keeps the client flying.
            player.Motor.RefreshFlightAuthority();
            _playfield.GetRequiredService<Pets.PetService>().ArriveWithOwner(player);
            player.SaveState.MarkDirty();
            // The next trigger sample has to start at this landing. Keeping the position from
            // the last visit draws a segment through the pad they left by, which zones them back.
            // Zone triggers then stay off for the grace period, so a step off the landing (an exit
            // door or border right beside it) cannot rezone the character straight away.
            _playfield.GetService<WorldSimulationAccess>()?.Instance?.ForgetCharacterTriggers(player.Identity.Instance);
            Modules.ModuleHooks.PlayerEntered(_playfield, player);

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Player {0} arrived playfield {1} at ({2},{3},{4})",
                    player.Identity.Instance,
                    _playfield.Identity.Instance,
                    position.xf,
                    position.yf,
                    position.zf));
        }

        /// <summary>
        /// Soft-leave for an NPC changing playfield with its owner (a pet). Like the player's, it keeps the object
        /// whole, with its stats, buffs and brain; only its place in this world goes. The caller has already ended
        /// what tied it here (<see cref="Ai.NpcBrain.LeavePlayfield"/>).
        /// </summary>
        public void LeaveForTransfer(NpcCharacter npc)
        {
            ArgumentNullException.ThrowIfNull(npc);
            if (!ReferenceEquals(npc.Playfield, _playfield))
                throw new InvalidOperationException("NPC is not on this playfield.");

            npc.SetFightingTarget(Identity.None);
            // These casts belong to the original site. A transfer must release both the
            // pending first tick and the old field's reference without activating either.
            npc.PendingSpawnCast = null;
            NanoRuntime.ReleaseDeathEffect(npc, combatDeath: false);
            npc.InterruptTimedActions(TimedActionInterrupt.LeavePlayfield);
            _playfield.GetRequiredService<PlayfieldLocality>().UnregisterDynel(npc);
            _registry.Unregister(npc.Identity);
            npc.Playfield = null;
            Modules.ModuleHooks.NpcDespawned(_playfield, npc);

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "NPC {0} left playfield {1} for transfer",
                    npc.Identity.Instance,
                    _playfield.Identity.Instance));
        }

        /// <summary>
        /// An NPC that left another playfield alive (<see cref="LeaveForTransfer(NpcCharacter)"/>) enters this one at
        /// <paramref name="position"/>, as <see cref="ArriveFromTransfer(Player, Vector3)"/> does for a player: the
        /// same object under the same identity, which no NPC here can hold: NPC identities are engine-wide
        /// (<see cref="DynelRegistry.AllocateNpcIdentity"/>).
        /// </summary>
        public void ArriveFromTransfer(NpcCharacter npc, Vector3 position, Quaternion heading)
        {
            ArgumentNullException.ThrowIfNull(npc);
            ArgumentNullException.ThrowIfNull(position);
            ArgumentNullException.ThrowIfNull(heading);
            if (npc.Playfield != null)
                throw new InvalidOperationException("NPC is still on a playfield.");

            npc.Motor.ClearPath();
            npc.Motor.Warp(position, heading);
            // Entering sets the playfield stats the spawn packet carries (Character.OnEnteredPlayfield).
            npc.Playfield = _playfield;
            if (!_registry.TryRegister(npc))
            {
                npc.Playfield = null;
                throw new InvalidOperationException("Transferred NPC identity is already occupied.");
            }

            _playfield.GetRequiredService<PlayfieldLocality>().RegisterDynel(npc);
            Modules.ModuleHooks.NpcSpawned(_playfield, npc);

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "NPC {0} arrived playfield {1} at ({2},{3},{4})",
                    npc.Identity.Instance,
                    _playfield.Identity.Instance,
                    position.xf,
                    position.yf,
                    position.zf));
        }

        /// <summary>Removes an NPC from the playfield (visibility + registry). Does not fire death.</summary>
        public void DespawnNpc(NpcCharacter npc)
        {
            ArgumentNullException.ThrowIfNull(npc);

            // A charmed NPC leaving the world leaves its owner first.
            if (npc.Pet is { IsCharmed: true })
                _playfield.GetRequiredService<Pets.PetService>().EndCharm(npc, "despawned", turnOnOwner: false, staysInWorld: false);

            // An NPC leaving the world takes its pets with it.
            if (npc.OwnedPets.Count > 0)
                _playfield.GetRequiredService<Pets.PetService>().DismissAll(npc, "owner despawned");

            _playfield.GetRequiredService<ZoneEngine_New.Core.Mobs.NpcContentActivationService>().Detached(npc);

            npc.Brain?.ResetReinforcement();
            npc.Scripts?.OnDespawn();
            npc.SetFightingTarget(Identity.None);
            npc.InterruptTimedActions(TimedActionInterrupt.LeavePlayfield);
            Identity identity = npc.Identity;
            _playfield.GetRequiredService<PlayfieldLocality>().UnregisterDynel(npc);
            // A delayed death can finish after another actor has taken this identity.
            _registry.UnregisterExact(npc);
            npc.Playfield = null;
            Modules.ModuleHooks.NpcDespawned(_playfield, npc);

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Despawned NPC id={0} playfield={1}",
                    identity.Instance,
                    _playfield.Identity.Instance));
        }

        private void StealSessionIfNeeded(Player player, IZoneSession newSession)
        {
            IZoneSession? oldSession = player.Session;
            if (oldSession == null || ReferenceEquals(oldSession, newSession))
                return;

            lock (oldSession)
            {
                // Closing the old socket cannot race the accepted reconnect's ownership.
                if (ReferenceEquals(player.Session, oldSession)) player.Session = null;
                oldSession.UnbindPlayer();
                oldSession.Close();
            }

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Session steal character={0}",
                    player.Identity.Instance));
        }

        /// <summary>
        /// The player moved to another zone instance: it was saved for the move and World gave its lease to the
        /// destination, so it leaves here without another save. The session stays open, unbound, so the redirect
        /// already queued reaches the client; the client drops it when it reconnects elsewhere.
        /// </summary>
        internal void DepartToInstance(Player player)
        {
            ArgumentNullException.ThrowIfNull(player);
            int characterId = player.Identity.Instance;
            // Its towers stay and wait; the other pets were captured for the destination to summon again, so these
            // copies go.
            Pets.PetService pets = _playfield.GetRequiredService<Pets.PetService>();
            pets.HoldStayBehindPets(player);
            pets.DismissAll(player, "owner changed zone instance", charmTurnsOnOwner: false);
            player.SetFightingTarget(Identity.None);
            // Its team goes on on the destination instance.
            _playfieldManager.Teams.DetachForTransfer(player);
            player.QuarantinePersistence();

            IZoneSession? session = player.Session;
            if (session != null)
            {
                player.Session = null;
                session.UnbindPlayer();
            }

            _playfield.GetRequiredService<PlayfieldLocality>().UnregisterDynel(player);
            _registry.Unregister(player.Identity);
            _playfield.ReleaseVacantTeamOwnership();
            _playfieldManager.UnregisterPlayer(player);
            player.Playfield = null;
            player.ConnectionPhase = PlayerConnectionPhase.LinkDead;
            player.LinkDeadUntilUtc = null;
            player.ReleaseOnlineOwnership();
            Modules.ModuleHooks.PlayerLeft(_playfield, player);

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Player {0} departed playfield {1} for another zone instance",
                    characterId,
                    _playfield.Identity.Instance));
        }

        private void DespawnPlayer(Player player)
        {
            if (player.SaveState.DeferProgression(() => DespawnPlayer(player)))
                return;

            if (ReferenceEquals(_stages?.Recipient, player))
                ResetFormations();
            int characterId = player.Identity.Instance;
            player.CancelSelfTermination();
            _playfield.GetService<Organizations.OrgMembershipService>()?.Detach(player);
            _playfield.GetService<Characters.CharacterPlayedClock>()?.Stop(characterId);
            // Logging out leaves the player's pets waiting here for it to come back (retail: 30 seconds).
            // Charmed NPCs stay here, their own again, and do not turn on a player who is gone.
            _playfield.GetRequiredService<Pets.PetService>().AwaitOwnerReturn(player);
            player.SetFightingTarget(Identity.None);
            _playfieldManager.Teams.DetachPlayer(player);

            if (!player.IsPersistenceQuarantined)
            {
                try
                {
                    player.InterruptTimedActions(TimedActionInterrupt.LeavePlayfield);
                    // Return offered items before the snapshot so a logout mid-trade cannot eat them.
                    _trades.Cancel(player, "logged out");
                    if (player.Inventory.IsHydrated)
                    {
                        // Buffs stop running while the character is offline: they are saved with the time they have left.
                        player.SnapshotActiveNanosForLogout();
                        _flush.HardFlush(player);
                    }

                    // Leaving dead must not store the corpse: the character is saved where its respawn would put it.
                    _snapshot.Commit(player, player.SettleDeathForLogout());
                }
                catch (Exception exception)
                {
                    // The character still leaves the world: a save that cannot complete (its rows were deleted while
                    // it was link-dead) must not keep it registered and retrying on every tick forever.
                    _logger.Error(
                        exception,
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Logout save failed for character {0}; despawning without it",
                            characterId));
                    player.QuarantinePersistence();
                }
            }

            IZoneSession? session = player.Session;
            if (session != null)
            {
                player.Session = null;
                session.UnbindPlayer();
                session.Close();
            }

            _playfield.GetRequiredService<PlayfieldLocality>().UnregisterDynel(player);
            _registry.Unregister(player.Identity);
            _playfield.ReleaseVacantTeamOwnership();
            _playfieldManager.UnregisterPlayer(player);
            player.Playfield = null;
            player.ConnectionPhase = PlayerConnectionPhase.LinkDead;
            player.LinkDeadUntilUtc = null;
            player.ReleaseOnlineOwnership();
            if (player.IsPersistenceQuarantined)
                _snapshot.ClearOnlineIfUnowned(characterId);
            Modules.ModuleHooks.PlayerLeft(_playfield, player);
            Modules.ModuleHooks.PlayerLoggedOut(_playfield, characterId);

            _logger.Info(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Despawned LinkDead player {0} playfield={1}",
                    characterId,
                    _playfield.Identity.Instance));
        }
    }
}
