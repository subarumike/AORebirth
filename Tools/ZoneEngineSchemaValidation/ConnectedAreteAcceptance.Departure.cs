using System.Net;
using AORebirth.World.Pathfinding;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.WorldSimulation;
using NavPoint = System.Numerics.Vector3;

static partial class ConnectedAcceptanceSmoke
{
    sealed partial class ConnectedAreteJourney
    {
        const int Icc = 655;
        const int Fare = 15000;
        const int DepartureMask = 16384;

        bool IsIccTransfer(MessageBody message)
            => message is N3TeleportMessage hop && hop.Identity == Actor && hop.ChangePlayfield.Instance == Icc;

        public void ApproachHammondByRoad()
        {
            var desk = SpawnCoordinates("ICIM").Single();
            Walk(new Vector3(3609.1f, 52.3f, 786.8f));
            Approach(desk);
            Approach(SpawnCoordinates("VUHO").Single());
        }

        public void PayForPassage(bool funded)
        {
            long cash = Stat(CharacterStat.Cash);
            Require((Stat(CharacterStat.MissionBits14) & DepartureMask) == 0, "arete-initial-departure-unauthorized");
            if (funded)
            {
                var npc = Open("Vaughn Hammond", "VUHO");
                StartPayment(npc);
                FinishPayment(npc, decline: true);
                client.Wait<KnuBotRejectedItemsMessage>(message => message.Target == npc && message.Credits == 0);
                Close(npc);
                Require(Stat(CharacterStat.Cash) == cash && (Stat(CharacterStat.MissionBits14) & DepartureMask) == 0,
                    "arete-paid-cancelled-stored");
            }
            var hammond = Open("Vaughn Hammond", "VUHO");
            StartPayment(hammond);
            FinishPayment(hammond, decline: false);
            if (!funded)
            {
                client.Wait<KnuBotRejectedItemsMessage>(message => message.Target == hammond && message.Credits == Fare);
                Require(Stat(CharacterStat.Cash) == cash && (Stat(CharacterStat.MissionBits14) & DepartureMask) == 0,
                    "arete-paid-insufficient-stored");
                Console.WriteLine("CONNECTED_ARETE_PAID_REJECTION=PASS FUNDS=INSUFFICIENT");
                Close(hammond);
                return;
            }
            FinishPayment(hammond, decline: false);
            Until(() => Stat(CharacterStat.Cash) == cash - Fare
                && (Stat(CharacterStat.MissionBits14) & DepartureMask) != 0, "arete-paid-exact-durable-debit");
            Close(hammond);
            Console.WriteLine("CONNECTED_ARETE_PAID_CANCELLATION=PASS DEBIT=15000 PERMISSION=430");
        }

        public void VerifyUnauthorizedGate()
        {
            Require((Stat(CharacterStat.MissionBits14) & DepartureMask) == 0, "arete-live-gate-negative-not-authorized");
            var (terminal, terminalPoint) = NativeObject(297303);
            var (_, gatePoint) = NativeObject(302601);
            Approach(terminalPoint);
            int first = client.Received.Count;
            SendChestUse(client, terminal, Owner);
            client.Wait<GenericCmdMessage>(message => message.Action == GenericCmdAction.Use
                && message.Target.Length == 1 && message.Target[0] == terminal);
            Walk(new Vector3(gatePoint.X + 4, gatePoint.Y, gatePoint.Z), 0.3f);
            Walk(gatePoint, 0.3f);
            ObserveIdle(TimeSpan.FromSeconds(2));
            Require(!client.Received.Skip(first).OfType<N3TeleportMessage>().Any(hop => hop.Identity == Actor)
                && (Stat(CharacterStat.MissionBits14) & DepartureMask) == 0, "arete-live-gate-helped-unauthorized-character");
            Console.WriteLine("CONNECTED_ARETE_UNAUTHORIZED_GATE=PASS MISSING_PERMISSION=REJECTED");
        }

        void StartPayment(Identity npc)
        {
            Answer(npc, "pay for passage", "Pay 15,000 credits");
            client.Wait<KnuBotStartTradeMessage>(message => message.Target == npc);
            client.Wait<KnuBotAnswerListMessage>(message => message.Target == npc && message.DialogOptions.Length == 1
                && message.DialogOptions[0].Text.Contains("Goodbye", StringComparison.OrdinalIgnoreCase));
        }

        void FinishPayment(Identity npc, bool decline)
            => client.Send(new KnuBotFinishTradeMessage { Identity = Actor, Target = npc, Decline = decline ? 1 : 0,
                Amount = Fare }, Owner);

        public void TravelToIcc(ZoneLoginMessage ticket, DisposableSchemaDatabase fixture, int? expectedPort = null)
        {
            Require((Stat(CharacterStat.MissionBits14) & DepartureMask) != 0, "arete-live-icc-permission");
            // Keep the measured transfer inventory free of client-initiated consumable use.
            var originalInventory = Items();
            var preservedStats = new[] { CharacterStat.Cash, CharacterStat.XP, CharacterStat.Level, CharacterStat.MissionBits14 };
            long[] state = preservedStats.Select(Stat).ToArray();
            var (terminal, terminalPoint) = NativeObject(297303);
            var (_, gatePoint) = NativeObject(302601);
            Approach(terminalPoint, allowFirstAid: false);
            SendChestUse(client, terminal, Owner);
            var local = client.Wait<N3TeleportMessage>(hop => hop.Identity == Actor && Math.Abs(hop.Destination.X - 3364) < 0.2f);
            Position = new Vector3(local.Destination.X, local.Destination.Y, local.Destination.Z);
            // The native terminal grants a temporary nano and sets a short zone reentry guard.
            Thread.Sleep(650);
            Walk(new Vector3(gatePoint.X + 4, gatePoint.Y, gatePoint.Z), 0.3f, allowFirstAid: false);
            int beforeGate = client.Received.Count;
            Walk(gatePoint, 0.3f, expectTransfer: true, allowFirstAid: false);
            var destination = client.Received.Skip(beforeGate).OfType<N3TeleportMessage>().FirstOrDefault(IsIccTransfer)
                ?? client.Wait<N3TeleportMessage>(IsIccTransfer);
            var requested = new Vector3(destination.Destination.X, destination.Destination.Y, destination.Destination.Z);
            Require(Math.Abs(requested.X - 3337f) < 0.02f && Math.Abs(requested.Z - 866f) < 0.02f
                && requested.Y is > 32 and < 42, "arete-icc-transfer-coordinates");
            var endpoint = client.Wait<ZoneRedirectionMessage>();
            Require(endpoint.ServerIpAddress.Equals(IPAddress.Loopback) && endpoint.ServerPort == (expectedPort ?? fixture.ZonePort),
                "arete-icc-owned-redirect");

            if (expectedPort.HasValue)
            {
                Require(endpoint.ServerPort != fixture.ZonePort, "arete-icc-negative-test-needs-distinct-zone-owners");
                client.Dispose();
                using var wrongEndpoint = new ConnectedWireClient(fixture.ZonePort);
                wrongEndpoint.Send(ticket);
                Require(wrongEndpoint.AdmissionRejected(Owner), "arete-icc-handoff-wrong-owner-admitted");
                Console.WriteLine("CONNECTED_ARETE_WRONG_ZONE_REJECTION=PASS PLAYFIELD=655");
            }

            using var arrived = EnterChestTicket(ticket, endpoint.ServerPort, observeCorpsePrefixes: true);
            Vector3 admitted = PlayerCoordinates(arrived, Owner);
            Console.WriteLine(FormattableString.Invariant(
                $"CONNECTED_ARETE_ICC_COORDINATES REDIRECT=({destination.Destination.X:R},{destination.Destination.Y:R},{destination.Destination.Z:R}) ADMITTED=({admitted.X:R},{admitted.Y:R},{admitted.Z:R})"));
            var appearance = arrived.Received.OfType<FullCharacterMessage>().Single(message => message.Identity == Actor);
            var unpublished = originalInventory.Where(item => !appearance.InventorySlots.Any(slot => slot.Identity.Instance == item.InstanceId
                && slot.Placement == item.ContainerPlacement && slot.ItemLowId == item.LowId && slot.ItemHighId == item.HighId
                && slot.Quality == item.Quality && slot.Count == item.StackCount)).ToArray();
            foreach (var item in unpublished)
            {
                var candidates = appearance.InventorySlots.Where(slot => slot.Identity.Instance == item.InstanceId
                    || (slot.Placement == item.ContainerPlacement && slot.ItemLowId == item.LowId));
                Console.WriteLine($"CONNECTED_ARETE_ICC_WIRE_ITEM_DIFFERENCE PROFESSION={player.Profession} EXPECTED={item} "
                    + $"OBSERVED={string.Join(", ", candidates.Select(slot => (slot.Identity, slot.Placement, slot.ItemLowId, slot.ItemHighId, slot.Quality, slot.Count)))}");
            }
            ChestLogout(arrived, connection, Owner);
            var stored = ReadStoredIccPosition();
            var restoredInventory = Items();
            if (!originalInventory.SequenceEqual(restoredInventory))
            {
                Console.WriteLine($"CONNECTED_ARETE_ICC_DURABLE_ITEMS_MISSING PROFESSION={player.Profession} ITEMS={string.Join(", ", originalInventory.Except(restoredInventory))}");
                Console.WriteLine($"CONNECTED_ARETE_ICC_DURABLE_ITEMS_ADDED PROFESSION={player.Profession} ITEMS={string.Join(", ", restoredInventory.Except(originalInventory))}");
            }
            Require(stored.Playfield == Icc
                && Stat(CharacterStat.ExternalDoorInstance) == 0 && Stat(CharacterStat.ExternalPlayfieldInstance) == 0
                && state.SequenceEqual(preservedStats.Select(Stat))
                && originalInventory.SequenceEqual(restoredInventory), "arete-icc-durable-location-and-progression");
            Console.WriteLine(FormattableString.Invariant(
                $"CONNECTED_ARETE_ICC_STORED FIELD={stored.Playfield} X={stored.Position.X:R} Y={stored.Position.Y:R} Z={stored.Position.Z:R}"));
            // Destination ticks can settle the character between publishing its spawn and saving on logout.
            // Check both positions against the landing and its collision floor.
            Require(DistanceSquared(admitted, requested) <= 4f && DistanceSquared(stored.Position, requested) <= 4f,
                "arete-icc-wire-and-durable-landing");
            VerifyIccFooting(admitted, stored.Position);
            Require(unpublished.Length == 0, "arete-icc-wire-inventory");
            Console.WriteLine($"CONNECTED_ARETE_ICC=PASS PROFESSION={player.Profession} LOCATION=655 INVENTORY=PASS STATS=PASS RETURN_LINK=ABSENT");

            (int InstanceId, int ContainerType, int ContainerPlacement, int LowId, int HighId, int Quality, int StackCount)[] Items()
                => inventory.GetCarriedItems(Owner).OrderBy(item => item.InstanceId).Select(item =>
                    (item.InstanceId, item.ContainerType, item.ContainerPlacement, item.LowId, item.HighId, item.Quality, (int)item.StackCount)).ToArray();

            (int Playfield, Vector3 Position) ReadStoredIccPosition()
            {
                using var command = new MySqlCommand("SELECT Playfield,X,Y,Z FROM characters WHERE Id=@owner", connection);
                command.Parameters.AddWithValue("@owner", Owner);
                using var row = command.ExecuteReader();
                Require(row.Read(), "arete-icc-missing-durable-character");
                return (row.GetInt32(0), new Vector3(row.GetFloat(1), row.GetFloat(2), row.GetFloat(3)));
            }
        }

        void VerifyIccFooting(params Vector3[] positions)
        {
            var data = Data.Value;
            var destinations = DestinationsCatalog.Instance;
            destinations.ConfigureRoot(data.RootPath);
            using var world = PlayfieldWorldSimulation.Create(Icc, data.GetPlayfieldGeometry(Icc),
                data.GetPlayfieldMetaData(Icc), destinations, data, new SilentLogger());
            Require(NavMeshPathfinder.TryLoad(gameDataRoot, Icc, out var nav, out _), "arete-icc-navigation-load");
            using (nav)
            {
                foreach (var position in positions)
                {
                    var feet = new AORebirth.Core.Vector.Vector3(position.X, position.Y, position.Z);
                    Require(world.TrySnapToFloor(feet, out var floor) && Math.Abs(floor.y - feet.y) <= 0.15,
                        $"arete-icc-arrival-not-on-collision-floor-{floor.y:F3}");
                    var onFloor = new NavPoint(position.X, position.Y, position.Z);
                    Require(nav!.TrySnap(onFloor, 0.75f, out var polygon) && NavPoint.Distance(polygon, onFloor) <= 0.75f,
                        $"arete-icc-arrival-not-near-walkable-navigation-{polygon}");
                }
            }
        }

        (Identity Identity, Vector3 Position) NativeObject(int template)
        {
            var data = Data.Value;
            var record = data.GetPlayfieldGeometry(AretePlayfield).Dynels!.Dynels.Single(item => item.TemplateId == template);
            return (new Identity { Type = (IdentityType)record.IdentityType, Instance = record.IdentityInstance },
                new Vector3(record.Position.X, record.Position.Y, record.Position.Z));
        }
    }
}
