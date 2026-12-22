using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

static partial class ConnectedAcceptanceSmoke
{
    sealed partial class ConnectedAreteJourney
    {
        public void ThroughShadeTutorial()
        {
            Identity sheila = Open("Lady Sheila Black", "LDSH");
            Answer(sheila, "teach me");
            Authored("5001");
            Close(sheila);
            SendChestUse(client, Slot(297333), Owner);
            Until(() => Held(297333) == 0, "arete-live-siphon-crystal-uploaded");
            sheila = Open("Lady Sheila Black", "LDSH");
            Answer(sheila, "uploaded");
            Authored("5002");
            Close(sheila);
            Train((CharacterStat.Dimach, 12));
            int hand = (int)WeaponSlots.Righthand;
            var weapon = inventory.GetCarriedItems(Owner).SingleOrDefault(item => item.ContainerType == (int)IdentityType.WeaponPage
                && item.ContainerPlacement == hand);
            if (weapon != null)
            {
                // The starter dagger can kill a low-level target in one swing from above the siphon's threshold.
                // Use ordinary unarmed attacks for smaller hits and put the same weapon back afterwards.
                int storage = FindFreeShadeSlot();
                client.Send(new ClientMoveItemToInventoryMessage { Identity = Actor,
                    SourceContainer = new Identity { Type = IdentityType.WeaponPage, Instance = hand },
                    TargetPlacement = storage }, Owner);
                Until(() => inventory.GetCarriedItems(Owner).Any(item => item.InstanceId == weapon.InstanceId
                    && item.ContainerType == (int)IdentityType.Inventory && item.ContainerPlacement == storage),
                    "arete-live-shade-dagger-stowed");
                attackRange = null;
            }
            Vector3? save = Stat(CharacterStat.ResurrectDest) == AretePlayfield ? StoredSaveCoordinates() : null;
            int capsule = RetryFromInsurance(save, LootShadeCapsule,
                () => Console.WriteLine("CONNECTED_ARETE_SHADE_SIPHON_RECOVERY=PASS"));
            if (weapon != null)
            {
                var carried = inventory.GetCarriedItems(Owner).Single(item => item.InstanceId == weapon.InstanceId
                    && item.ContainerType == (int)IdentityType.Inventory);
                client.Send(new ClientMoveItemToInventoryMessage { Identity = Actor, SourceContainer = InventorySlot(carried.ContainerPlacement),
                    TargetPlacement = hand }, Owner);
                Until(() => inventory.GetCarriedItems(Owner).Any(item => item.InstanceId == weapon.InstanceId
                    && item.ContainerType == (int)IdentityType.WeaponPage && item.ContainerPlacement == hand),
                    "arete-live-shade-dagger-restored");
                attackRange = null;
            }
            sheila = Open("Lady Sheila Black", "LDSH");
            Answer(sheila, "soul capsule");
            Trade(sheila, decline: false, capsule);
            Authored("5003");
            Close(sheila);
            EquipImplant(225171, Items.Value.Require(225171).Stats[CharacterStat.DefaultPos]);
            Authored("5004");
            CompleteTutorial("Lady Sheila Black", "LDSH", "5004");
        }

        int LootShadeCapsule()
        {
            const int siphonNano = 297342;
            const int maxAttempts = 6;
            int carriedCapsule = new[] { 236635, 238946 }.FirstOrDefault(template => Held(template) > 0);
            if (carriedCapsule != 0) return carriedCapsule;
            RechargeBetweenFights();
            var camping = new HashSet<Identity>();
            var fleaSites = SpawnCoordinates("VUFL");
            // The tutorial permits low-health level-one opponents. The ground-level junkyard also has
            // ordinary cleaning robots for players who have already left the elevated landing.
            var anchors = SpawnCoordinates("MLCE").Select(point => (Name: "Malfunctioning Cleaning Robot", Point: point))
                .Concat(SpawnCoordinates("JUCO").Select(point => (Name: "Cleaning Robot", Point: point)))
                .Where(anchor => fleaSites.All(flea => DistanceSquared(flea, anchor.Point) >= 17 * 17))
                .OrderBy(anchor => DistanceSquared(anchor.Point, Position)).ToArray();
            int attempts = 0;
            foreach (var anchor in anchors)
            {
                if (attempts == maxAttempts) break;
                if (FindApproach(anchor.Point) is not { } approach) continue;
                Walk(approach, 0.8f);
                ObserveIdle(TimeSpan.FromMilliseconds(500));
                bool Matches(SimpleCharFullUpdateMessage npc) => npc.Name == anchor.Name && npc.Level == 1
                    && !camping.Contains(npc.Identity) && npc.Health > npc.HealthDamage
                    && DistanceSquared(npc.Coordinates, anchor.Point) < 16;
                var target = client.Received.OfType<SimpleCharFullUpdateMessage>().LastOrDefault(Matches);
                if (target == null || FindApproach(target.Coordinates, 1.4f) is not { } meleeApproach) continue;
                Walk(meleeApproach, 0.35f);
                client.Send(new LookAtMessage { Identity = Actor, Target = target.Identity }, Owner);
                CharacterInfoPacket? inspected = null;
                foreach (var packet in client.ObserveFor(TimeSpan.FromSeconds(3)))
                {
                    ObserveVitals(packet);
                    if (packet is InfoPacketMessage { Info: CharacterInfoPacket vitals } info && info.Identity == target.Identity)
                    {
                        inspected = vitals;
                        break;
                    }
                }
                if (inspected == null || inspected.Health <= 0) continue;
                camping.Add(target.Identity);
                attempts++;
                client.Send(new AttackMessage { Identity = Actor, Target = target.Identity, Action = 1 }, Owner);
                int remaining = inspected.Health;
                int hits = 0;
                ConnectedCorpseObservation? corpse = null;
                foreach (var message in client.ObserveFor(TimeSpan.FromSeconds(60)))
                {
                    ObserveVitals(message);
                    if (message is AttackInfoMessage hit && hit.Identity == Actor && hit.Target == target.Identity)
                    {
                        if (hit.Unknown1 <= 0) continue;
                        hits++;
                        remaining -= hit.Unknown1;
                        if (remaining <= 0) break;
                        if (remaining * 100 <= inspected.MaxHealth * 20)
                        {
                            client.Send(new StopFightMessage { Identity = Actor }, Owner);
                            client.Send(new CharacterActionMessage { Identity = Actor, Target = target.Identity,
                                Action = CharacterActionType.CastNano, Parameter2 = siphonNano }, Owner);
                            bool landed = false;
                            foreach (var castPacket in client.ObserveFor(TimeSpan.FromSeconds(6)))
                            {
                                ObserveVitals(castPacket);
                                if (castPacket is CharacterActionMessage cast && cast.Identity == Actor
                                    && cast.Action == CharacterActionType.FinishNanoCasting && cast.Parameter2 == siphonNano)
                                {
                                    landed = cast.Parameter1 == 1;
                                    break;
                                }
                            }
                            Console.WriteLine($"CONNECTED_ARETE_SHADE_SIPHON={(landed ? "LANDED" : "NOT_LANDED")} TARGET={target.Name} REMAINING_HP={remaining}");
                            corpse = Defeat(target, requireOutgoingDamage: false);
                            break;
                        }
                    }
                }
                Console.WriteLine($"CONNECTED_ARETE_SHADE_SIPHON_ATTEMPT={attempts} TARGET={target.Identity} HITS={hits} INITIAL_HP={inspected.Health} REMAINING_HP={remaining}");
                if (corpse == null)
                {
                    client.Send(new StopFightMessage { Identity = Actor }, Owner);
                    continue;
                }
                Walk(corpse.Position);
                SendChestUse(client, corpse.Identity, Owner);
                var view = client.Wait<InventoryUpdateMessage>(message => message.BagIdentity == corpse.Identity);
                var entry = view.Entries.SingleOrDefault(item => item.LowId is 236635 or 238946);
                if (entry != null)
                {
                    var item = new Identity { Type = IdentityType.Backpack,
                        Instance = view.SlotnumberInMainInventory << 16 | entry.Slotnumber };
                    client.Send(new ClientMoveItemToInventoryMessage { Identity = Actor, SourceContainer = item,
                        TargetPlacement = FindFreeShadeSlot() }, Owner);
                    Until(() => Held(entry.LowId) == 1, "arete-live-soul-capsule-looted");
                }
                SendChestUse(client, corpse.Identity, Owner);
                if (entry != null) return entry.LowId;
            }
            throw new FixtureFailure($"arete-live-siphon-no-capsule-after-{attempts}-targets");
        }

        int FindFreeShadeSlot()
        {
            var used = inventory.GetCarriedItems(Owner).Where(item => item.ContainerType == (int)IdentityType.Inventory)
                .Select(item => item.ContainerPlacement).ToHashSet();
            return Enumerable.Range(64, 30).First(slot => !used.Contains(slot));
        }
    }
}
