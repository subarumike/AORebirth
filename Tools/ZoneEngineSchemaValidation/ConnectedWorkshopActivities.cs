using System.Diagnostics;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Movement;
using ZoneEngine_New.Core.Quests;

static partial class ConnectedAcceptanceSmoke
{
    sealed partial class WorkshopPlayer
    {
        const string Invader = "Invader - Jaax'Sinuh";
        const string Prison = "Kyr'Ozch Prison";
        const string Infested = "Alien Infested Gift";
        const string SortingTarget = "Panicked Alien Infested Gift";
        int Progress => (int)Stored("8HQ8", "Progress");
        string contact = "";
        int observedPaths;
        long nextStim;

        // Follow the client's live locality rather than guessing entity identities from spawn indices.
        bool Gone(Identity id) => wire.Received.LastOrDefault(msg => msg switch
        {
            SimpleCharFullUpdateMessage m => m.Identity == id,
            SimpleItemFullUpdateMessage m => m.Identity == id,
            DespawnMessage m => m.Identity == id,
            CharacterActionMessage m => m.Identity == id && m.Action == CharacterActionType.Death,
            ConnectedCorpseObservation m => m.DeadNpc == id,
            _ => false
        }) is DespawnMessage or CharacterActionMessage or ConnectedCorpseObservation;

        Vector3 Location(SimpleCharFullUpdateMessage npc) =>
            wire.Received.OfType<FollowTargetMessage>().LastOrDefault(m => m.Identity == npc.Identity)?.Info switch
            {
                FollowCoordinateInfo path => path.CurrentCoordinates,
                FollowStopInfo stop => stop.Coordinates,
                FollowPositionInfo move => move.Coordinates,
                _ => npc.Coordinates
            };

        SimpleCharFullUpdateMessage? Visible(string name) =>
            wire.Received.OfType<SimpleCharFullUpdateMessage>().Reverse().Where(m => m.Name.TrimEnd('\0') == name)
                .DistinctBy(m => m.Identity).Where(m => !Gone(m.Identity)).MinBy(m => DistanceSquared(position, Location(m)));

        SimpleCharFullUpdateMessage Npc(string name)
        {
            Observe(0.12);
            var npc = Visible(name);
            if (npc != null) return npc;
            foreach (var body in wire.ObserveFor(TimeSpan.FromSeconds(20)))
                if (body is SimpleCharFullUpdateMessage spawned && spawned.Name.TrimEnd('\0') == name) return spawned;
            var guide = Visible(contact);
            var moves = guide == null ? [] : wire.Received.OfType<FollowTargetMessage>()
                .Where(m => m.Identity == guide.Identity).Select(m => m.Info).OfType<FollowCoordinateInfo>()
                .Select(p => $"{p.EndCoordinates.X:F1},{p.EndCoordinates.Z:F1}").TakeLast(6).ToArray();
            throw new FixtureFailure($"workshop-npc-missing-{name} field={instance} player={OwnerId} progress={Progress}"
                + $" contact={guide?.Identity.Instance} route={string.Join('/', moves)}");
        }

        SimpleItemFullUpdateMessage[] Objects(params int[] ids) =>
            wire.Received.OfType<SimpleItemFullUpdateMessage>().Reverse().Where(m => m.Instance == 0
                && m.Stats.Any(s => s.Value1 == CharacterStat.ACGItemTemplateID && ids.Contains((int)s.Value2)))
                .DistinctBy(m => m.Identity).Where(m => !Gone(m.Identity)).OrderBy(m => DistanceSquared(position, m.Coordinate)).ToArray();

        SimpleItemFullUpdateMessage Station(int template)
        {
            var elapsed = Stopwatch.StartNew();
            while (elapsed.Elapsed < TimeSpan.FromSeconds(20))
            {
                Observe(0.2);
                if (Objects(template).FirstOrDefault() is { } station)
                {
                    Walk(station.Coordinate, 4.5f);
                    return station;
                }
            }
            throw new FixtureFailure($"workshop-station-missing-{template}");
        }

        void Lift(string name, string selection, Vector3 expected)
        {
            var elevator = Npc(name);
            // The master stands on a disconnected raised platform. The lobby floor is in dialogue range.
            if (name == "Master Elevator")
                Walk(new Vector3(198.65f, 1.02f, 28f), 0.6f);
            else
                Walk(elevator.Coordinates, 4.5f);
            Require(DistanceSquared(position, elevator.Coordinates) <= 25, "workshop-lift-range");
            Talk(elevator.Identity, selection);
            position = wire.Wait<N3TeleportMessage>(m => m.Identity == Actor, trace: false).Destination;
            Require(DistanceSquared(position, expected) < 1f, "workshop-landing-" + selection);
            Console.WriteLine($"WORKSHOP_LANDING={selection} PLAYER={OwnerId} POSITION={position.X:F1},{position.Y:F1},{position.Z:F1}");
        }

        void Choose(string name, int z)
        {
            contact = name;
            Lift("Master Elevator", guest.Room, new Vector3(199, z == 112 ? 2 : 1, z));
            Observe(0.5);
        }

        Identity ApproachContact()
        {
            var npc = Npc(contact);
            Walk(Location(npc));
            return npc.Identity;
        }

        void Start()
        {
            Talk(ApproachContact(), "ready");
            Observe(0.4);
            Console.WriteLine($"WORKSHOP_START={guest.Room} PROGRESS={Progress}");
        }

        void FreeSlot()
        {
            int before = Count(43384);
            var filler = inventory.LoadCarriedItems(OwnerId).First(row => row.LowId == 43384);
            var slot = new Identity { Type = IdentityType.Inventory, Instance = filler.ContainerPlacement };
            wire.Send(new CharacterActionMessage { Identity = Actor, Action = CharacterActionType.DeleteItem,
                Target = slot, Parameter1 = filler.LowId, Parameter2 = filler.HighId }, OwnerId);
            wire.Wait<CharacterActionMessage>(m => m.Action == CharacterActionType.DeleteItem && m.Target == slot, trace: false);
            Until(() => Count(43384) == before - 1, "workshop-freed-slot");
        }

        void Throw(string name)
        {
            var wait = Stopwatch.StartNew();
            bool Decoy() => name == "Gift" && Visible("Elfleet Worker") != null;
            while (Visible(name) == null && !Decoy() && wait.Elapsed < TimeSpan.FromSeconds(90))
                Observe(0.2);
            if (Decoy())
                name = "Elfleet Worker";
            var target = Npc(name);
            wire.Send(new CharacterActionMessage { Identity = Actor, Target = target.Identity,
                Action = CharacterActionType.CastNano, Parameter2 = 294174 }, OwnerId);
            var result = wire.Wait<CharacterActionMessage>(m => m.Identity == Actor
                && m.Action == CharacterActionType.FinishNanoCasting && m.Parameter2 == 294174, trace: false);
            Require(result.Parameter1 == 1, "workshop-snowball-cast-" + name);
            Observe(1.1);
            Console.WriteLine($"WORKSHOP_THROW={name} PROGRESS={Progress}");
        }

        internal void Gallery()
        {
            Choose("Scared Elfleet", 54);
            // A normal logout retires the instance. The chosen floor must survive reentry.
            long assigned = Stored("8HQ8", "AssignedAtUtcTicks");
            Logout();
            Enter();
            var master = Npc("Master Elevator");
            Walk(new Vector3(198.65f, 1.02f, 28f), 0.6f);
            OpenAreteDialogue(wire, OwnerId, master.Identity);
            var choices = wire.Wait<KnuBotAnswerListMessage>(m => m.Target == master.Identity, trace: false);
            Require(!choices.DialogOptions.Any(option => option.Text.Contains("Gift Wrapping Room"))
                && Progress == 1 && Stored("8HQ8", "AssignedAtUtcTicks") == assigned && Gifts == 0, "workshop-second-choice");
            wire.Send(new KnuBotCloseChatWindowMessage { Identity = Actor, Target = master.Identity }, OwnerId);
            Choose("Scared Elfleet", 54);
            Talk(ApproachContact(), "snowball");
            Observe(0.6);
            Require(Count(43384) == 30 && Count(294023) == 0 && Active("8HQ8"), "workshop-full-crystal-rollback");
            FreeSlot();
            Talk(ApproachContact(), "snowball");
            Until(() => Count(294023) == 1, "workshop-snowball-crystal");
            SendChestUse(wire, Item(294023), OwnerId);
            Until(() => Count(294023) == 0, "workshop-snowball-upload");
            Start();
            Walk(new Vector3(199, 1, 58), 1f);
            Window("Assist the Elfleet", 300);
            Throw(Infested);
            Until(() => Progress == 2, "workshop-first-hit");
            Throw("Gift");
            Until(() => Progress == 1, "workshop-decoy-reset");
            Require(Count(WrappedGift) == 0, "workshop-failure-gave-reward");
            for (int hit = 1; hit <= 10; hit++)
            {
                Throw(Infested);
                Until(() => Progress == hit + 1, "workshop-gallery-hit-" + hit);
            }
            Console.WriteLine("WORKSHOP_GALLERY=10/10 WRONG_TARGET=RESET CRYSTAL_FULL=REFUSED");
        }

        void Collect(int template)
        {
            var station = Station(template);
            Console.WriteLine($"WORKSHOP_PICKUP={template} WORLD_TARGET={station.Identity.Instance}");
            wire.Send(new ClientGetItemMessage { Identity = Actor, Identity1 = station.Identity }, OwnerId);
            wire.Wait<AddTemplateMessage>(m => m.Identity == Actor && m.LowId == template && m.Count == 1,
                TimeSpan.FromSeconds(8), trace: false);
            Until(() => Count(template) == 1, "workshop-material-" + template);
        }

        internal void Wrapping()
        {
            Choose("Assembly Line Elfleet", 82);
            Start();
            int failures = 0;
            while (Progress != 17)
            {
                int before = Progress;
                Require(before is >= 12 and < 17, "workshop-wrapping-state-" + before);
                Collect(294126);
                Collect(294130);
                DragCraftPair(wire, OwnerId, Item(294130).Instance, Item(294126).Instance);
                Until(() => Count(294127) == 1 && Count(294130) == 0 && Count(294126) == 0, "workshop-packed-toy");
                var paper = Station(294144);
                wire.Send(new GenericCmdMessage
                {
                    Identity = Actor, User = Actor, Count = 26, Temp4 = 1,
                    Action = GenericCmdAction.UseItemOnItem, Target = [Item(294127), paper.Identity]
                }, OwnerId);
                Until(() => Count(294131) == 1 && Count(294127) == 0, "workshop-wrapped-toy");
                Talk(ApproachContact(), "wrapped box");
                Until(() => Count(294131) == 0, "workshop-wrapped-delivery");
                var transit = Stopwatch.StartNew();
                while (Progress == before && Visible(Infested) == null && transit.Elapsed < TimeSpan.FromSeconds(20))
                    Observe(0.25);
                Console.WriteLine($"WORKSHOP_CONVEYOR={before}->{Progress} ELAPSED_MS={transit.ElapsedMilliseconds}");
                if (Progress == before + 1) continue;
                Observe(0.3);
                Require(Visible(Infested) != null && Progress == 12 && Count(WrappedGift) == 0, "workshop-infested-reset");
                Defeat(Npc(Infested));
                failures++;
                Start();
            }
            Console.WriteLine($"WORKSHOP_WRAPPING=5/5 INFECTIONS={failures}");
        }

        void Defeat(SimpleCharFullUpdateMessage npc)
        {
            Walk(Location(npc), 1.6f);
            Console.WriteLine($"WORKSHOP_ATTACK={npc.Name} LEVEL={npc.Level} HEALTH={npc.Health} " +
                $"AT={position.X:F2},{position.Y:F2},{position.Z:F2} TARGET={Location(npc).X:F2},{Location(npc).Y:F2},{Location(npc).Z:F2}");
            AttackDreadlochNpc(wire, OwnerId, npc.Identity);
            WaitForDeath(npc);
            if (npc.Name.TrimEnd('\0') is Invader or Infested)
                Recover();
        }

        void Recover()
        {
            wire.Send(new LookAtMessage { Identity = Actor, Target = Actor }, OwnerId);
            var current = (CharacterInfoPacket)wire.Wait<InfoPacketMessage>(
                m => m.Identity == Actor && m.Info is CharacterInfoPacket, trace: false).Info;
            Console.WriteLine($"WORKSHOP_VITALS={current.Health}/{current.MaxHealth}");
            if (current.Health * 10 >= current.MaxHealth * 9 || Visible(Invader) != null || Count(291082) == 0) return;
            wire.Send(new StopFightMessage { Identity = Actor }, OwnerId);
            void Posture(MovementAction action) => wire.Send(new CharDCMoveMessage
            {
                Identity = Actor, MoveType = (byte)action, Coordinates = position, Heading = new Quaternion { W = 1 }
            }, OwnerId);
            Posture(MovementAction.SwitchToSit);
            wire.Send(new LookAtMessage { Identity = Actor, Target = Actor }, OwnerId);
            SendChestUse(wire, Item(291082), OwnerId);
            Observe(4);
            Posture(MovementAction.LeaveSit);
        }

        void WaitForDeath(SimpleCharFullUpdateMessage npc, int resumeAfterStun = 0, int selfHeal = 0)
        {
            long nextHeal = 0;
            int hp = npc.Health - npc.HealthDamage, swings = 0, damage = 0;
            int incoming = 0;
            int mark = wire.Received.Count;
            long nextStep = Environment.TickCount64 + 1500;
            void Report(string result)
            {
                var packets = wire.Received.Skip(mark);
                string recent = string.Join(',', packets.TakeLast(10).Select(m => m.GetType().Name));
                Console.WriteLine($"WORKSHOP_COMBAT={result} ACTOR={OwnerId} TARGET={npc.Name.TrimEnd('\0')}/{npc.Identity.Instance} " +
                    $"LEVEL={npc.Level} HP_OBSERVED={hp}/{npc.Health} SWINGS={swings} DAMAGE={damage} INCOMING={incoming} RECENT={recent}");
            }
            // A 185k-HP solo target can still be losing health after two minutes.
            var combatTimeout = npc.Health >= 100000 ? TimeSpan.FromMinutes(4) : TimeSpan.FromMinutes(2);
            long nextBrawl = Environment.TickCount64 + 16000;
            foreach (var body in wire.ObserveFor(combatTimeout))
            {
                if (selfHeal > 0 && guest.Level == 220 && Environment.TickCount64 >= nextBrawl
                    && body is AttackInfoMessage swing && swing.Identity == Actor && swing.Target == npc.Identity)
                {
                    nextBrawl = Environment.TickCount64 + 16000;
                    wire.Send(new CharSecSpecAttackMessage { Identity = Actor, Target = npc.Identity,
                        Stat = (int)CharacterStat.Brawl }, OwnerId);
                }
                if (selfHeal > 0 && body is HealthDamageMessage health && health.Identity == Actor
                    && health.Unknown2 < 0 && health.Unknown1 > 0 && incoming >= guest.Level * 5
                    && Environment.TickCount64 >= nextHeal)
                {
                    nextHeal = Environment.TickCount64 + 3200;
                    wire.Send(new CharacterActionMessage { Identity = Actor, Target = Actor,
                        Action = CharacterActionType.CastNano, Parameter2 = selfHeal }, OwnerId);
                }
                if (resumeAfterStun != 0 && body is BuffMessage ended && ended.Identity == Actor
                    && ended.Action == 0 && ended.NanoProgram.Instance == resumeAfterStun)
                    AttackDreadlochNpc(wire, OwnerId, npc.Identity);
                if (body is AttackInfoMessage received && received.Target == Actor)
                    incoming += Math.Max(0, received.Unknown1);
                if (body is HealthDamageMessage change && change.Identity == Actor && change.Unknown2 < 0)
                    incoming -= change.Unknown2;
                if (guest.Room != "Package Sorting Room" && incoming >= guest.Level * 8
                    && Environment.TickCount64 >= nextStim && Count(291043) > 0)
                {
                    nextStim = Environment.TickCount64 + 41000;
                    wire.Send(new LookAtMessage { Identity = Actor, Target = Actor }, OwnerId);
                    SendChestUse(wire, Item(291043), OwnerId);
                    Console.WriteLine($"WORKSHOP_FIRST_AID={OwnerId}");
                }
                if (body is AttackInfoMessage hit && hit.Target == npc.Identity && hit.Identity == Actor)
                {
                    if (npc.Name.TrimEnd('\0') == SortingTarget && Environment.TickCount64 >= nextStep
                        && position.Z < 130 && hit.Unknown1 < hp)
                    {
                        // Stay in reach as the wave advances up the west side.
                        Step(new Vector3(190.7f, 1.02f, position.Z + 2.5f));
                        nextStep = Environment.TickCount64 + 1350;
                    }
                    swings++;
                    damage += Math.Max(0, hit.Unknown1);
                    hp = Math.Max(0, hp - Math.Max(0, hit.Unknown1));
                }
                if (body is HealthDamageMessage vitals && vitals.Identity == npc.Identity)
                    hp = vitals.Unknown1;
                if (body is CharacterActionMessage { Action: CharacterActionType.Death } death)
                {
                    if (death.Identity == Actor)
                    {
                        Report("PLAYER_DIED");
                        throw new FixtureFailure("workshop-player-killed-by-" + npc.Name);
                    }
                    if (death.Identity == npc.Identity) { Report("DEATH"); return; }
                }
                if (body is ConnectedCorpseObservation corpse && corpse.DeadNpc == npc.Identity)
                {
                    Report("CORPSE");
                    return;
                }
                if (body is DespawnMessage removed && removed.Identity == npc.Identity)
                {
                    Report("DESPAWN_BEFORE_DEATH");
                    throw new FixtureFailure($"workshop-lost-target-{npc.Name} before death progress={Progress} hp={hp}");
                }
            }
            Report("TIMEOUT");
            throw new FixtureFailure($"workshop-combat-timeout-{npc.Name} actor={OwnerId} progress={Progress}");
        }

        internal void Sorting()
        {
            Choose("Elfleet Foreman", 112);
            Step(new Vector3(199, 1.25f, 115));
            Observe(0.7);
            Start();
            Window("Stop the Presents", 600);
            // The journal says a single escape resets progress.
            Walk(new Vector3(190.4f, 1.02f, 119), 0.8f);
            Intercept();
            Until(() => Progress == 19, "workshop-first-wave");
            var timer = Stopwatch.StartNew();
            while (Progress != 18 && timer.Elapsed < TimeSpan.FromSeconds(130))
                Observe(0.4);
            var moving = Visible(SortingTarget);
            Console.WriteLine($"WORKSHOP_ESCAPE={timer.Elapsed.TotalSeconds:F1} PROGRESS={Progress} LAST={moving?.Identity.Instance}");
            Require(Progress == 18 && !Active("W6ST") && Count(WrappedGift) == 0, "workshop-escape-no-reset");
            Start();
            Walk(new Vector3(190.4f, 1.02f, 119), 0.8f);
            for (int wave = 1; wave <= 3; wave++)
            {
                if (wave > 1)
                    Walk(new Vector3(190.4f, 1.02f, 119), 0.8f);
                for (int package = 0; package < wave; package++)
                {
                    if (package > 0)
                    {
                        Step(new Vector3(190.7f, 1.02f, position.Z + 2.5f));
                        Observe(0.4);
                    }
                    Intercept();
                }
                Until(() => Progress == 18 + wave, "workshop-sorting-wave-" + wave);
            }
            Console.WriteLine($"WORKSHOP_SORTING=3/3 ESCAPES=RESET INTERCEPTED=6 OBSERVED_PATHS={observedPaths}/7");
        }

        void Intercept()
        {
            var npc = Npc(SortingTarget);
            Require(npc.Level == 220 && npc.Health == 7072, "workshop-sorting-profile");
            Console.WriteLine($"WORKSHOP_TARGET={npc.Identity.Instance} LEVEL={npc.Level} HP={npc.Health} " +
                $"FROM={npc.Coordinates.X:F2},{npc.Coordinates.Z:F2} CROSSING={position.X:F2},{position.Z:F2}");
            // FollowTarget supplies a segment, not a stream of position samples. Stage an ordinary
            // attack and let the weapon wait for melee range as the alien crosses the player.
            Require(!Gone(npc.Identity), "workshop-sorting-missed");
            AttackDreadlochNpc(wire, OwnerId, npc.Identity);
            WaitForDeath(npc);
            var path = wire.Received.OfType<FollowTargetMessage>().Where(m => m.Identity == npc.Identity)
                .Select(m => m.Info).OfType<FollowCoordinateInfo>().FirstOrDefault();
            if (path != null)
            {
                Require(path.CurrentCoordinates.Z < path.EndCoordinates.Z, "workshop-conveyor-direction");
                observedPaths++;
            }
            Console.WriteLine($"WORKSHOP_INTERCEPT={npc.Identity.Instance} PATH_OBSERVED={path != null} PROGRESS={Progress}");
        }

        bool WaitForMineRoot(TimeSpan interval)
        {
            // Cast 294212 roots for 3 s. A normal movement packet sent before expiry is
            // corrected back to the held position, leaving the player out of melee range.
            int mark = wire.Received.Count;
            Observe(interval.TotalSeconds);
            if (wire.Received.Skip(mark).OfType<CastNanoSpellMessage>().Any(m => m.Target == Actor && m.NanoId == 294212))
            {
                Console.WriteLine("WORKSHOP_MOVEMENT=WAIT_FOR_ROOT");
                Observe(3.5);
            }
            return true;
        }

        internal void Factory()
        {
            Choose("Factory Supervisor", 144);
            Start();
            var trap = Objects(294211).FirstOrDefault() ?? throw new FixtureFailure("workshop-no-mines");
            int mark = wire.Received.Count;
            Walk(trap.Coordinate, 0.8f);
            if (!wire.Received.Skip(mark).OfType<DespawnMessage>().Any(m => m.Identity == trap.Identity))
                wire.Wait<DespawnMessage>(m => m.Identity == trap.Identity, TimeSpan.FromSeconds(10), trace: false);
            bool observedCast = wire.Received.Skip(mark).OfType<CastNanoSpellMessage>().Any(m => m.Target == Actor && m.NanoId == 294212);
            Console.WriteLine($"WORKSHOP_MINE={trap.Identity.Instance} ON_ENTER=DESPAWNED CAST_OBSERVED={observedCast}");
            Observe(3.5);
            var rescued = new HashSet<Identity>();
            for (int prison = 0; prison < 6; prison++)
            {
                Defeat(Npc(Prison));
                Defeat(Npc(Invader));
                Observe(0.5);
                foreach (var npc in wire.Received.OfType<SimpleCharFullUpdateMessage>().Where(n => n.Name.TrimEnd('\0') == "Factory Elfleet"))
                    rescued.Add(npc.Identity);
            }
            Until(() => Progress == 28, "workshop-factory-rescue");
            Require(rescued.Count == 6, "workshop-rescued-elfleets-" + rescued.Count);
            Console.WriteLine("WORKSHOP_FACTORY=6/6 PRISONS=6 REINFORCEMENTS=6");
        }

        internal void Escort(bool loseFirst = false)
        {
            Choose("Scared Factory Leet", 174);
            Defeat(Npc(Invader));
            Start();
            if (loseFirst)
            {
                var guide = Npc(contact);
                long assigned = Stored("8HQ8", "AssignedAtUtcTicks");
                // Stay back and let the first ambush play out without player damage or interference.
                var ambusher = Npc(Invader);
                bool killed = wire.ObserveFor(TimeSpan.FromSeconds(300)).Any(m =>
                    m is CharacterActionMessage { Action: CharacterActionType.Death } death && death.Identity == guide.Identity
                    || m is ConnectedCorpseObservation corpse && corpse.DeadNpc == guide.Identity);
                Require(killed, "workshop-escort-ambush-timeout");
                Require(wire.Received.OfType<AttackInfoMessage>().Any(m => m.Identity == ambusher.Identity
                    && m.Target == guide.Identity && m.Unknown1 > 0), "workshop-no-escort-attack");
                var replacement = Npc(contact);
                Require(replacement.Identity != guide.Identity && DistanceSquared(replacement.Coordinates, guide.Coordinates) < 4
                    && Active("8HQ8") && Progress == 29 && Stored("8HQ8", "AssignedAtUtcTicks") == assigned
                    && Gifts == 0 && !Active("15UR"), "workshop-escort-replacement");
                Defeat(Npc(Invader));
                Start();
                var second = Npc(Invader);
                Require(second.Identity != ambusher.Identity && wire.Received.OfType<FollowTargetMessage>()
                    .Any(m => m.Identity == replacement.Identity && m.Info is FollowCoordinateInfo), "workshop-escort-retry");
                Console.WriteLine($"WORKSHOP_ESCORT_LOSS=RESET OLD={guide.Identity.Instance} NEW={replacement.Identity.Instance} RETRY=AMBUSH");
            }
            foreach (var (x, z, ambush) in new[] { (202,190,false), (202,185,true), (194,185,false),
                (194,180,false), (199,181.5f,true), (199,174.8f,false) })
            {
                Walk(new Vector3(x, 1, z), 1f);
                if (ambush) Defeat(Npc(Invader));
            }
            Until(() => Progress == 30, "workshop-escort-arrival");
            Require(!Gone(Npc(contact).Identity), "workshop-escort-survival");
            Console.WriteLine("WORKSHOP_ESCORT=ARRIVED PATROL=1 AMBUSHES=2");
        }

        internal void Die()
        {
            Choose("Factory Supervisor", 144);
            Start();
            var prison = Npc(Prison);
            Walk(Location(prison), 1.6f);
            AttackDreadlochNpc(wire, OwnerId, prison.Identity);
            Npc(Invader);
            wire.Send(new StopFightMessage { Identity = Actor }, OwnerId);
            wire.Wait<CharacterActionMessage>(m => m.Identity == Actor && m.Action == CharacterActionType.Death,
                TimeSpan.FromSeconds(180), trace: false);
            Follow(wire.Wait<ZoneRedirectionMessage>(trace: false), Meetmedere);
            Require(Active("8HQ8") && Count(WrappedGift) == 0, "workshop-death-kept-assignment");
            Logout();
            Console.WriteLine("WORKSHOP_DEATH=RESPAWNED REWARD=0");
        }
    }
}
