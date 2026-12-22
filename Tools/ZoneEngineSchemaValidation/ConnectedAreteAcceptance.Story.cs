using AORebirth.Enums;
using AORebirth.World.Pathfinding;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Movement;
using ZoneEngine_New.Core.Quests;
using NavPoint = System.Numerics.Vector3;

static partial class ConnectedAcceptanceSmoke
{
    sealed partial class ConnectedAreteJourney(ConnectedWireClient client, AreteCharacter player,
        NavMeshPathfinder navigation, MySqlConnection connection, MySqlInventoryRepository inventory, string gameDataRoot)
    {
        int Owner => player.Id;
        Identity Actor => ChestCharacter(Owner);
        static readonly Lazy<GameDataStore> Data = new(() => new GameDataStore(new SilentLogger()));
        static readonly Lazy<ItemTemplateCatalog> Items = new(() => new ItemTemplateCatalog(Data.Value, new SilentLogger()));
        float? attackRange;
        int health = client.Received.OfType<SimpleCharFullUpdateMessage>().Last(packet => packet.Identity == ChestCharacter(player.Id)).Health;
        int maxHealth = client.Received.OfType<SimpleCharFullUpdateMessage>().Last(packet => packet.Identity == ChestCharacter(player.Id)).Health;
        long nextStim;
        Vector3? insuredPosition;
        bool recoveredAtScanner;

        public Vector3 Position { get; private set; } = PlayerCoordinates(client, player.Id);

        public void ThroughMarcus()
        {
            ReachMarcusTurnIn();
            Identity marcus = Open("Marcus Stone", "MUSN");
            Answer(marcus, "Thanks.");
            Trade(marcus, decline: true, 296780);
            Require(State("B196") == QuestState.Active && Held(296780) == 1, "arete-marcus-suppressant-cancelled");
            Close(marcus);
            marcus = Open("Marcus Stone", "MUSN");
            long cash = Stat(CharacterStat.Cash);
            Answer(marcus, "Thanks.");
            Trade(marcus, decline: false, 296780);
            Active("B197", "Talk to Flint Novak");
            Answer(marcus, "Thanks again");
            Close(marcus);
            Until(() => Held(296780) == 0 && Held(296569) == 1 && Stat(CharacterStat.Cash) == cash + 1080,
                "arete-marcus-suppressant-reward-exactly-once");
            Console.WriteLine($"CONNECTED_ARETE_MARCUS=PASS PROFESSION={player.Profession} B194=COMPLETE B196=COMPLETE B197=ACTIVE CASH=1080");
        }

        void ReachMarcusTurnIn()
        {
            CompleteConnectedRex(client, player, navigation, connection, inventory, this);
            Close(FindAreteActor(client, "Rex Larsson").Identity);

            Identity marcus = Open("Marcus Stone", "MUSN");
            Answer(marcus, "Who are you", "Where am I", "About that fire", "Actually", "let me guess");
            Active("B194", "Extinguish the Gas Fire");
            Close(marcus);
            var fire = ApproachObject("FOJN");
            UseOn(Slot(296780), fire);
            Active("B196", "Return to Marcus");
        }

        public void EquipStarterWeapon()
        {
            PrepareStarterAid();
            int hand = (int)WeaponSlots.Righthand;
            // Starter slots mix weapons, ammo, profession items and nano crystals. Use a carried weapon whose
            // canonical template doesn't require ammunition, so the dock combat needs no fixture supplies.
            var weapon = inventory.GetCarriedItems(Owner)
                .Where(item => item.ContainerType == (int)IdentityType.Inventory)
                .OrderBy(item => item.ContainerPlacement)
                .FirstOrDefault(item =>
                {
                    var template = Items.Value.Require(item.LowId);
                    var stats = template.Stats;
                    return stats.GetValueOrDefault(CharacterStat.ItemClass) == (int)ItemClass.Weapon
                        && (stats.GetValueOrDefault(CharacterStat.Slot) & (1 << hand)) != 0
                        && !WeaponAmmo.UsesAmmo(new Item { Definition = template });
                });
            if (weapon == null) return; // The normal unarmed attack is available.
            client.Send(new ClientMoveItemToInventoryMessage
            {
                Identity = Actor, SourceContainer = InventorySlot(weapon.ContainerPlacement), TargetPlacement = hand
            }, Owner);
            Until(() => inventory.GetCarriedItems(Owner).Any(item => item.ContainerPlacement == hand && item.LowId == weapon.LowId),
                $"arete-starter-main-hand-{player.Profession}-{weapon.LowId}");
            Console.WriteLine($"CONNECTED_ARETE_STARTER_WEAPON=PASS PROFESSION={player.Profession} TEMPLATE={weapon.LowId}");
        }

        void PrepareStarterAid()
        {
            // At level one, Solitus First Aid can reach effective 11 through 9 trained base and ability trickle.
            Train((CharacterStat.FirstAid, 9), (CharacterStat.Treatment, 9), (CharacterStat.Agility, 9), (CharacterStat.Intelligence, 9),
                (CharacterStat.Sense, 9), (CharacterStat.Stamina, 9), (CharacterStat.BodyDevelopment, 9));
        }

        public ConnectedCorpseObservation Defeat(SimpleCharFullUpdateMessage target, bool requireOutgoingDamage = true)
        {
            float range = attackRange ??= StarterAttackRange();
            Require(TryApproachCombat(target.Coordinates, range), $"arete-fight-no-reachable-approach-{target.Name}");
            int firstPacket = client.Received.Count;
            client.Send(new AttackMessage { Identity = Actor, Target = target.Identity, Action = 1 }, Owner);
            ConnectedCorpseObservation? corpse = ObserveForCorpse(target.Identity, TimeSpan.FromSeconds(7));
            if (corpse == null && !Attacked())
            {
                foreach (float approach in new[] { 6f, 2f }.Where(approach => approach < range))
                {
                    if (!TryApproachCombat(target.Coordinates, approach)) continue;
                    client.Send(new AttackMessage { Identity = Actor, Target = target.Identity, Action = 1 }, Owner);
                    corpse = ObserveForCorpse(target.Identity, TimeSpan.FromSeconds(6));
                    if (corpse != null || Attacked()) break;
                }
            }
            corpse ??= ObserveForCorpse(target.Identity, TimeSpan.FromSeconds(53));
            if (corpse == null)
                throw new FixtureFailure($"arete-combat-no-corpse {target.Name}={target.Identity} health={health}/{maxHealth}");
            Require(!requireOutgoingDamage || client.Received.Skip(firstPacket).OfType<AttackInfoMessage>().Any(
                message => message.Identity == Actor && message.Target == target.Identity && message.Unknown1 > 0),
                "arete-combat-positive-outgoing-damage");
            return corpse;

            bool Attacked() => client.Received.Skip(firstPacket).OfType<AttackInfoMessage>().Any(
                message => message.Identity == Actor && message.Target == target.Identity);
        }

        bool TryApproachCombat(Vector3 target, float range)
        {
            try
            {
                Walk(target, range);
                return true;
            }
            catch (FixtureFailure failure) when (failure.Message.Contains("arete-walk-path-missing", StringComparison.Ordinal)
                || failure.Message.Contains("arete-walk-no-nearby-destination", StringComparison.Ordinal))
            {
                if (FindApproach(target, range) is not { } location)
                    return false;
                Walk(location, 0.5f);
                return true;
            }
        }

        float StarterAttackRange()
        {
            var equipped = inventory.GetCarriedItems(Owner).SingleOrDefault(item =>
                item.ContainerType == (int)IdentityType.WeaponPage && item.ContainerPlacement == (int)WeaponSlots.Righthand);
            if (equipped == null) return 2f;
            var template = Items.Value.Require(equipped.LowId);
            return Math.Max(2f, template.Stats.GetValueOrDefault(CharacterStat.AttackRange) - 1.5f);
        }

        public ConnectedCorpseObservation? ObserveForCorpse(Identity target, TimeSpan wait)
        {
            foreach (var message in client.ObserveFor(wait))
            {
                ObserveVitals(message);
                if (message is ConnectedCorpseObservation corpse && corpse.DeadNpc == target)
                    return corpse;
            }
            return null;
        }

        void ObserveVitals(SmokeLounge.AOtomation.Messaging.Messages.MessageBody message, bool allowFirstAid = true)
        {
            if (message is AttackInfoMessage attack && attack.Target == Actor && attack.Unknown1 > 0)
                health -= attack.Unknown1;
            if (message is HealthDamageMessage change && change.Identity == Actor)
                health = change.Unknown1;
            if (message is InfoPacketMessage info && info.Identity == Actor && info.Info is CharacterInfoPacket vitals)
            {
                health = vitals.Health;
                maxHealth = vitals.MaxHealth;
            }
            if (message is SimpleCharFullUpdateMessage self && self.Identity == Actor)
            {
                maxHealth = self.Health;
                health = self.Health - self.HealthDamage;
            }
            if (message is StatMessage stats && stats.Identity == Actor)
            {
                foreach (var stat in stats.Stats)
                {
                    if (stat.Value1 == CharacterStat.MaxHealth) maxHealth = (int)stat.Value2;
                    if (stat.Value1 == CharacterStat.Health) health = (int)stat.Value2;
                }
            }
            if (message is N3TeleportMessage hop && hop.Identity == Actor)
            {
                var destination = new Vector3(hop.Destination.X, hop.Destination.Y, hop.Destination.Z);
                if (insuredPosition is { } saved && DistanceSquared(destination, saved) < 2f)
                {
                    // A movement update sent before the respawn arrived can be corrected after it.
                    if (hop.ChangePlayfield.Instance == 0 && DistanceSquared(destination, Position) < 2f)
                    {
                        Position = destination;
                        Console.WriteLine($"CONNECTED_ARETE_RESPAWN_MOVEMENT_CORRECTION=PASS PROFESSION={player.Profession}");
                        return;
                    }
                    Require(hop.ChangePlayfield.Instance == AretePlayfield, "arete-respawn-unexpected-playfield");
                    Console.WriteLine($"CONNECTED_ARETE_INSURED_DEATH PROFESSION={player.Profession} FROM={Position} SAVED={destination}");
                    Position = destination;
                    recoveredAtScanner = true;
                    throw new FixtureFailure("arete-combat-death-returned-to-insurance");
                }
                foreach (var hit in client.Received.OfType<AttackInfoMessage>().Where(hit => hit.Target == Actor).TakeLast(8))
                {
                    string source = client.Received.OfType<SimpleCharFullUpdateMessage>().LastOrDefault(npc => npc.Identity == hit.Identity)?.Name
                        ?? hit.Identity.ToString();
                    Console.WriteLine($"CONNECTED_ARETE_RECENT_INCOMING_DAMAGE ACTOR={source} DAMAGE={hit.Unknown1}");
                }
                throw new FixtureFailure($"arete-journey-unexpected-zone field={hop.ChangePlayfield.Instance} from={Position} health={health}/{maxHealth}");
            }
            long now = Environment.TickCount64;
            if (allowFirstAid && health > 0 && maxHealth - health >= Math.Min(30, maxHealth / 3) && now >= nextStim)
            {
                nextStim = now + 41000;
                client.Send(new LookAtMessage { Identity = Actor, Target = Actor }, Owner);
                SendChestUse(client, InventorySlot(65), Owner);
            }
        }

        public Vector3 Walk(Vector3 target, float within = 2f, bool expectTransfer = false, bool allowFirstAid = true)
        {
            return Position = WalkArete(client, Owner, navigation, Position, target, within, interval =>
            {
                foreach (var message in client.ObserveFor(interval))
                {
                    if (expectTransfer && IsIccTransfer(message))
                        return false;
                    ObserveVitals(message, allowFirstAid);
                }
                return true;
            });
        }

        Vector3[] SpawnCoordinates(string hash)
            => Data.Value.GetPlayfieldSpawns(AretePlayfield).Spawns.Where(spawn => spawn.HashText == hash)
                .Select(spawn => new Vector3(spawn.Position[0], spawn.Position[1], spawn.Position[2])).ToArray();

        Identity Open(string name, string hash)
        {
            Approach(SpawnCoordinates(hash).Single());
            var npc = FindAreteActor(client, name);
            OpenAreteDialogue(client, Owner, npc.Identity);
            return npc.Identity;
        }

        Identity ApproachObject(string hash)
        {
            var placement = SpawnCoordinates(hash).OrderBy(point => DistanceSquared(point, Position))
                .Select(point => (Reference: point, Approach: FindApproach(point))).FirstOrDefault(site => site.Approach != null);
            if (placement.Approach is not { } approach)
                throw new FixtureFailure("arete-no-reachable-interaction-site-" + hash);
            Walk(approach, 0.8f);
            var reference = placement.Reference;
            bool Matches(SimpleItemFullUpdateMessage item) => DistanceSquared(item.Coordinate, reference) < 1f;
            return (client.Received.OfType<SimpleItemFullUpdateMessage>().LastOrDefault(Matches)
                ?? client.Wait<SimpleItemFullUpdateMessage>(Matches, trace: false)).Identity;
        }

        Vector3? FindApproach(Vector3 target, float? attackDistance = null)
        {
            var start = new NavPoint(Position.X, Position.Y, Position.Z);
            var route = new List<NavPoint>();
            float reach = attackDistance ?? 5f;
            float[] radii = attackDistance.HasValue
                ? [reach * 0.8f, reach * 0.5f, reach * 0.25f, 0f]
                : [0f, 1.5f, 3f, 4.5f];
            float towardPlayer = MathF.Atan2(Position.Z - target.Z, Position.X - target.X);
            foreach (float radius in radii)
            {
                for (int direction = 0; direction < (radius == 0 ? 1 : 16); direction++)
                {
                    float radians = MathF.PI * direction / 8 + (attackDistance.HasValue ? towardPlayer : 0f);
                    var sample = new NavPoint(target.X + radius * MathF.Cos(radians), target.Y,
                        target.Z + radius * MathF.Sin(radians));
                    if (!navigation.TrySnap(sample, 0.75f, out var feet)
                        || Math.Abs(feet.Y - target.Y) > 2f
                        || DistanceSquared(new Vector3(feet.X, feet.Y, feet.Z), target) > reach * reach)
                        continue;
                    route.Clear();
                    if (navigation.TryFindPath(start, feet, route) && route.Count > 0 && NavPoint.Distance(route[^1], feet) < 0.75f)
                        return new Vector3(feet.X, feet.Y, feet.Z);
                }
            }
            return null;
        }

        void Answer(Identity npc, params string[] fragments)
        {
            foreach (string fragment in fragments) AnswerAreteDialogue(client, Owner, npc, fragment);
        }

        void Close(Identity npc)
            => client.Send(new KnuBotCloseChatWindowMessage { Identity = Actor, Target = npc }, Owner);

        void Trade(Identity npc, bool decline, params int[] items)
        {
            StageTrade(npc, items);
            FinishTrade(npc, decline);
            if (decline)
                client.Wait<KnuBotRejectedItemsMessage>(message => message.Target == npc);
            else
                FinishTrade(npc);
        }

        void StageTrade(Identity npc, params int[] items)
        {
            client.Wait<KnuBotStartTradeMessage>(message => message.Target == npc);
            client.Wait<KnuBotAnswerListMessage>(message => message.Target == npc && message.DialogOptions.Length == 1
                && message.DialogOptions[0].Text.Contains("Goodbye", StringComparison.OrdinalIgnoreCase));
            foreach (int item in items)
                client.Send(new KnuBotTradeMessage { Identity = Actor, Target = npc, Action = KnuBotTradeAction.Add,
                    Container = Slot(item) }, Owner);
        }

        void FinishTrade(Identity npc, bool decline = false)
            => client.Send(new KnuBotFinishTradeMessage { Identity = Actor, Target = npc, Decline = decline ? 1 : 0 }, Owner);

        void UseOn(Identity slot, Identity target)
            => client.Send(new GenericCmdMessage { Identity = Actor, Count = 26, Action = GenericCmdAction.UseItemOnItem,
                Temp4 = 1, User = Actor, Target = [slot, target] }, Owner);

        void Train(params (CharacterStat Stat, uint Value)[] training)
        {
            client.Send(new SkillMessage { Identity = Actor, Skills = training.Select(pair =>
                new GameTuple<CharacterStat, uint> { Value1 = pair.Stat, Value2 = pair.Value }).ToArray() }, Owner);
            var reply = client.Wait<SkillMessage>(message => message.Identity == Actor
                && message.Skills.Any(skill => skill.Value1 == training[0].Stat));
            foreach (var (stat, value) in training)
            {
                uint actual = reply.Skills.Single(skill => skill.Value1 == stat).Value2;
                Require(actual >= value, $"arete-training-{stat}-actual-{actual}-expected-{value}");
            }
        }

        public void RechargeBetweenFights()
        {
            client.Send(new LookAtMessage { Identity = Actor, Target = Actor }, Owner);
            var inspected = client.Wait<InfoPacketMessage>(message => message.Identity == Actor && message.Info is CharacterInfoPacket);
            var vitals = (CharacterInfoPacket)inspected.Info;
            health = vitals.Health;
            maxHealth = vitals.MaxHealth;
            if (maxHealth - health < 12) return;
            client.Send(new StopFightMessage { Identity = Actor }, Owner);
            ChangePosture(MovementAction.SwitchToSit);
            client.Send(new LookAtMessage { Identity = Actor, Target = Actor }, Owner);
            SendChestUse(client, InventorySlot(64), Owner);
            ObserveIdle(TimeSpan.FromSeconds(4));
            ChangePosture(MovementAction.LeaveSit);
        }

        void ChangePosture(MovementAction action)
            => client.Send(new CharDCMoveMessage { Identity = Actor, MoveType = (byte)action,
                Coordinates = Position, Heading = new Quaternion { W = 1 } }, Owner);

        static Identity InventorySlot(int placement) => new() { Type = IdentityType.Inventory, Instance = placement };

        Identity Slot(int template)
        {
            var matches = inventory.GetCarriedItems(Owner).Where(item => item.LowId == template).Take(2).ToArray();
            Require(matches.Length == 1, $"arete-live-item-slot-{template}-matches-{matches.Length}");
            return InventorySlot(matches[0].ContainerPlacement);
        }

        int Held(int template) => inventory.GetCarriedItems(Owner).Where(item => item.LowId == template).Sum(item => (int)item.StackCount);

        void Active(string hash, string journal)
        {
            RequireJournal(client, journal);
            Until(() => State(hash) == QuestState.Active, "arete-live-active-" + hash);
        }

        QuestState State(string hash) => (QuestState)FixtureSql.Scalar(connection,
            $"SELECT State FROM characterquests WHERE CharacterId={Owner} AND QuestId='{hash}'");

        long Stat(CharacterStat stat) => FixtureSql.Scalar(connection,
            $"SELECT StatValue FROM stats WHERE Type=50000 AND Instance={Owner} AND StatId={(int)stat}");
    }
}
