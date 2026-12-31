#if MISSION_CHEST_CONNECTED_TESTS
using AORebirth.Database.Domain.Characters;
using AORebirth.World.Pathfinding;
using ZoneEngine_New.Core.Inventory;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using FunctionType = AORebirth.Enums.FunctionType;

static partial class ConnectedAcceptanceSmoke
{
    static GatewayTrial ElderGateway() => new(new("elder-hall", CentralGateway,
        new Identity { Type = IdentityType.Terminal, Instance = unchecked((int)0xC009177D) },
        95351, new(418.524353f, 311.979584f, 323.773071f), FunctionType.TeleportProxy2,
        [51102, 6015, 0, 0, 100001, 71551, 500]),
        new(97.764008f, 29.035f, 42.993439f), new(428, 312.085f, 341),
        280857, new Vector3(100, 31, 33), new Vector3(428, 312, 341));

    sealed partial class GatewayParty
    {
        IEnumerable<(PortalActor Actor, ConnectedWireClient Wire)> ElderResidents()
        {
            yield return (lead, leader);
            yield return (mate, peer);
            foreach (var guest in guests)
                yield return (guest.Actor, guest.Wire);
        }

        static bool ElderEffect(CastNanoSpellMessage cast)
            => cast.NanoId is 281064 or 281026 or 281334;

        void CheckElderEffects(GatewayParty other, bool completed)
        {
            int expected = completed ? 2 : 1;
            foreach (var (actor, wire) in ElderResidents())
            {
                bool Own(CastNanoSpellMessage m)
                    => ElderEffect(m) && m.Target == actor.Character && m.Caster == actor.Character;
                var current = wire.Received.OfType<CastNanoSpellMessage>().Where(Own);
                if (current.Count(m => m.NanoId == 281026) < expected)
                    wire.Wait<CastNanoSpellMessage>(m => Own(m) && m.NanoId == 281026, PortalPacketDeadline, trace: false);
                _ = wire.ObserveFor(TimeSpan.FromMilliseconds(80)).Count();
                int locks = current.Count(m => m.NanoId == 281064);
                int visuals = current.Count(m => m.NanoId == 281026);
                int awards = current.Count(m => m.NanoId == 281334);
                Console.WriteLine($"ELDER_EFFECTS={actor.Id} LEVEL={actor.Level} LOCK={locks} VISUAL={visuals} EFFECT_281334={awards}");
                Require(locks == (completed ? 4 : 1) && visuals == expected && awards == (completed && actor.Level > 209 ? 1 : 0),
                    $"elder-recipient-{actor.Id}");
            }
            foreach (var (_, wire) in other.ElderResidents())
            {
                Drain(wire);
                Require(!wire.Received.OfType<CastNanoSpellMessage>().Any(ElderEffect)
                    && !wire.Received.OfType<SimpleCharFullUpdateMessage>().Any(m => m.Name is "Deranged Xan" or "Awakened Xan"),
                    "elder-cross-instance-effect");
                other.NoCompletion(wire);
            }
        }

        SimpleCharFullUpdateMessage ObserveElderActor(string name, int monster, int health)
        {
            bool Match(SimpleCharFullUpdateMessage m) => m.Name == name && m.PlayfieldId == instance;
            var actor = leader.Received.OfType<SimpleCharFullUpdateMessage>().FirstOrDefault(Match)
                ?? leader.Wait<SimpleCharFullUpdateMessage>(Match, TimeSpan.FromSeconds(45), trace: false);
            Console.WriteLine($"ELDER_ACTOR={name} INSTANCE={instance} ID={actor.Identity.Instance} LEVEL={actor.Level} MD={actor.MonsterData} HP={actor.Health}");
            Require(actor.Level == 300 && actor.MonsterData == monster && actor.Health == health, "elder-actor-" + name);
            return actor;
        }

        public GatewayClaim CompleteElderEncounter(GatewayParty other, string gameData,
            ItemTemplateCatalog catalog, MySqlCharacterPersistenceDao dao)
        {
            var route = ElderGateway();
            Require(NavMeshPathfinder.TryLoad(gameData, route.Model, out var loaded, out var error),
                "elder-navigation-" + error);
            using var mesh = loaded!;
            var position = PlayerCoordinates(leader, lead.Id);
            Require(!leader.Received.OfType<SimpleCharFullUpdateMessage>().Any(m => m.Name is "Deranged Xan" or "Awakened Xan")
                && !leader.Received.OfType<CastNanoSpellMessage>().Any(ElderEffect), "elder-premature-activation");
            KillGatewayActor(mesh, ref position);
            CheckElderEffects(other, completed: false);

            // The test chooses one order of attacks. It does not impose an order on the encounter.
            var left = ObserveElderActor("Left Hand of Insanity", 208760, 4_200_000);
            var right = ObserveElderActor("Right Hand of Madness", 214121, 2_800_000);
            var deranged = ObserveElderActor("Deranged Xan", 280161, 4_200_000);
            Require(new[] { boss.Identity, left.Identity, right.Identity, deranged.Identity }.Distinct().Count() == 4,
                "elder-identity-reuse");
            foreach (var actor in new[] { left, right, deranged })
            {
                NoCompletion(leader);
                boss = actor;
                KillGatewayActor(mesh, ref position);
            }
            var exit = leader.Received.OfType<SimpleItemFullUpdateMessage>().FirstOrDefault(Device)
                ?? leader.Wait<SimpleItemFullUpdateMessage>(Device, PortalPacketDeadline, trace: false);
            Require(exit.Playfield == instance && DistanceSquared(exit.Coordinate, route.Placement!) < 0.001f
                && exit.Stats.Any(s => s.Value1 == CharacterStat.ACGItemTemplateID2 && s.Value2 == route.Device),
                "elder-exit-source");
            CheckElderEffects(other, completed: true);
            var awakened = ObserveElderActor("Awakened Xan", 280161, 173334);
            Require(awakened.Identity != deranged.Identity, "elder-boss-and-successor-identity");
            var claim = InspectGatewayLoot(other, mesh, ref position, catalog, dao);
            foreach (var wire in new[] { leader, peer })
            {
                Drain(wire);
                Require(wire.Received.OfType<SimpleItemFullUpdateMessage>().Where(Device).Select(m => m.Identity)
                    .Distinct().SequenceEqual(new[] { exit.Identity })
                    && wire.Received.OfType<SimpleCharFullUpdateMessage>().Where(m => m.Name == "Awakened Xan")
                        .Select(m => m.Identity).Distinct().SequenceEqual(new[] { awakened.Identity }),
                    "elder-duplicate-completion");
            }
            RebindGatewayLooter(claim, dao);
            CheckElderLock(peer, mate);
            foreach (var (actor, _) in ElderResidents().Concat(other.ElderResidents()))
                Require(!dao.LoadCarriedItems(actor.Id).Any(row => row.LowId is 281277 or 279328 || row.HighId is 281277 or 279328),
                    "elder-unearned-mission-item");
            SendChestUse(other.leader, exit.Identity, other.lead.Id);
            Drain(other.leader);
            Require(!other.leader.Received.OfType<N3TeleportMessage>().Any(), "elder-foreign-exit-use");

            // One other raid member accompanies the leader to witness the blocked return at the real door.
            var witness = guests[0];
            WalkArete(witness.Wire, witness.Actor.Id, mesh, PlayerCoordinates(witness.Wire, witness.Actor.Id),
                exit.Coordinate, 1.25f);
            SendChestUse(witness.Wire, exit.Identity, witness.Actor.Id);
            witness.Wire = Return(witness.Wire, witness.Actor, witness.Ticket, route.Return!, ejected: false);
            WalkArete(leader, lead.Id, mesh, position, exit.Coordinate, 1.25f);
            SendChestUse(leader, exit.Identity, lead.Id);
            SendChestUse(leader, exit.Identity, lead.Id);
            leader = Return(leader, lead, ticket, route.Return!, ejected: false);
            CheckElderLock(leader, lead);
            SendChestUse(leader, exit.Identity, lead.Id);
            Drain(leader);
            Require(!leader.Received.OfType<N3TeleportMessage>().Any(), "elder-stale-exit-use");

            Require(NavMeshPathfinder.TryLoad(gameData, CentralGateway, out var exterior, out error),
                "elder-return-navigation-" + error);
            using var gateway = exterior!;
            WalkArete(leader, lead.Id, gateway, PlayerCoordinates(leader, lead.Id),
                new Vector3(lead.Source.X, lead.Source.Y, lead.Source.Z), 0.25f);
            DeniedApproach(leader, lead, witness.Wire, "locked-raid-member");

            // Retain both ordinary raid exits above. A different admitted occupant leaves
            // the roster inside, uses the same live device and remains barred at the door.
            var former = guests[1];
            WalkArete(former.Wire, former.Actor.Id, mesh, PlayerCoordinates(former.Wire, former.Actor.Id),
                exit.Coordinate, 1.25f);
            former.Wire.Send(new CharacterActionMessage { Identity = former.Actor.Character,
                Action = CharacterActionType.LeaveTeam }, former.Actor.Id);
            leader.Wait<CharacterActionMessage>(m => m.Action == CharacterActionType.TeamMemberLeft
                && m.Target == former.Actor.Character, PortalPacketDeadline);
            VerifyInterior(former.Wire, former.Actor, atDoor: false);
            SendChestUse(former.Wire, exit.Identity, former.Actor.Id);
            former.Wire = Return(former.Wire, former.Actor, former.Ticket, route.Return!, ejected: false, leftRaid: true);
            CheckElderLock(former.Wire, former.Actor);
            WalkArete(former.Wire, former.Actor.Id, gateway, PlayerCoordinates(former.Wire, former.Actor.Id),
                new Vector3(former.Actor.Source.X, former.Actor.Source.Y, former.Actor.Source.Z), 0.25f);
            DeniedApproach(former.Wire, former.Actor, witness.Wire, "left-raid-inside");
            Console.WriteLine($"ELDER_INSIDE_LEAVE={former.Actor.Id} DEVICE={route.Device} REENTRY=BLOCKED");

            Console.WriteLine($"ELDER_TERMINAL={route.Device} DERANGED={deranged.Identity.Instance} AWAKENED={awakened.Identity.Instance} EXIT={exit.Identity.Instance} REENTRY=BLOCKED");
            return claim;
        }

        public static void CheckElderLock(ConnectedWireClient client, PortalActor actor)
            => Require(ReadPortalSelf(client, actor).ActiveNanos?.Count(n => n.NanoIdentity.Instance == 281064) == 1,
                "elder-lock-restoration-" + actor.Id);
    }

    static void ObserveElderSpirit(ConnectedWireClient client, string phase, int instance)
    {
        Require(client.Received.OfType<PlayfieldAnarchyFMessage>().Last().PlayfieldId2.Instance == instance, "elder-hall-playfield-" + phase);
        static bool IsSpirit(SimpleCharFullUpdateMessage m) => m.Name == "Xan Spirit of Redemption";
        if (!client.Received.OfType<SimpleCharFullUpdateMessage>().Any(IsSpirit))
            client.Wait<SimpleCharFullUpdateMessage>(IsSpirit, PortalPacketDeadline);
        // Drain the initial visibility burst, including any other actor at the same placement.
        _ = client.ObserveFor(TimeSpan.FromMilliseconds(750)).Count();
        var updates = client.Received.OfType<SimpleCharFullUpdateMessage>().Where(IsSpirit).ToArray();
        Require(updates.Select(m => m.Identity).Distinct().Count() == 1, "elder-hall-duplicate-spirit-" + phase);
        foreach (var spirit in updates)
        {
            Console.WriteLine($"ELDER_HALL_PHASE={phase} INSTANCE={spirit.Identity.Instance} LEVEL={spirit.Level} MD={spirit.MonsterData} HP={spirit.Health} DAMAGE={spirit.HealthDamage} SPEED={spirit.RunSpeedBase} SCALE={spirit.MonsterScale}");
            Require(spirit.PlayfieldId == instance && spirit.Level == 250 && spirit.MonsterData == 217022 && spirit.MonsterScale == 115
                && spirit.Health == 160000 && spirit.HealthDamage == 0 && spirit.RunSpeedBase == 3300,
                "elder-hall-entry-spirit-" + phase);
        }
    }
}
#endif
