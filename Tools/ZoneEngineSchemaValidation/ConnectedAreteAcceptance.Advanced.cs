using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Missions;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

static partial class ConnectedAcceptanceSmoke
{
    sealed partial class ConnectedAreteJourney
    {
        public void ThroughVernon()
        {
            Identity stan = Open("Stanley Goodman", "SAGO");
            Answer(stan, "retrieve the factory");
            Authored("D124");
            Close(stan);

            var merchant = TechnologyShop();
            Buy(merchant.Identity, merchant.Position, 295999);
            SendChestUse(client, Slot(295999), Owner);
            Authored("E9C5");
            var (strongbox, position) = NativeObject(295604);
            Approach(position);
            UseOn(Slot(95577), strongbox);
            Authored("E9F2");
            Require(Held(248306) == 1, "arete-live-factory-component");

            stan = Open("Stanley Goodman", "SAGO");
            Answer(stan, "brought the factory");
            Trade(stan, decline: true, 248306);
            Authored("E9F2");
            Require(Held(248306) == 1, "arete-live-cancelled-factory-turn-in");
            Close(stan);
            stan = Open("Stanley Goodman", "SAGO");
            Answer(stan, "brought the factory");
            Trade(stan, decline: false, 248306);
            Authored("E9F3");
            Close(stan);
            Console.WriteLine($"CONNECTED_ARETE_STAN=PASS PROFESSION={player.Profession} STRONGBOX=PASS FACTORY_COMPONENT=DELIVERED");

            Identity sarah = Open("Sarah Greene", "SAGE");
            Answer(sarah, "missing armor");
            Authored("E9F5");
            Close(sarah);
            Vector3? save = Stat(CharacterStat.ResurrectDest) == AretePlayfield ? StoredSaveCoordinates() : null;
            RetryFromInsurance(save, () =>
            {
                var (remains, remainsPosition) = NativeObject(295620);
                Approach(remainsPosition);
                SendChestUse(client, remains, Owner);
                SendChestUse(client, remains, Owner);
                Authored("E9F6");
                Until(() => Held(295618) == 1, "arete-live-armor-recovered-once");
                return true;
            }, () => Console.WriteLine($"CONNECTED_ARETE_ARMOR_APPROACH_RECOVERY=PASS PROFESSION={player.Profession}"));
            sarah = RetryFromInsurance(save, () =>
            {
                Require(Held(295618) == 1, "arete-live-armor-retained-on-return");
                return Open("Sarah Greene", "SAGE");
            }, () => Console.WriteLine($"CONNECTED_ARETE_ARMOR_RETURN_RECOVERY=PASS PROFESSION={player.Profession} ARMOR_CARRIED={Held(295618)}"),
                maxRecoveries: 2);
            Answer(sarah, "recovered the armor");
            Trade(sarah, decline: false, 295618);
            Authored("E9F7");
            Close(sarah);
            Console.WriteLine($"CONNECTED_ARETE_SARAH=PASS PROFESSION={player.Profession} ARMOR=DELIVERED");

            Identity vernon = Open("Vernon Godfray", "VRTR");
            Answer(vernon, "work on the library");
            Authored("E9F8");
            Close(vernon);
            Buy(merchant.Identity, merchant.Position, 87810);
            UseOn(Slot(87810), Slot(248377));
            Authored("E9F9");
            vernon = Open("Vernon Godfray", "VRTR");
            Answer(vernon, "hacked library");
            Trade(vernon, decline: false, 295756);
            Authored("E9FA");
            Close(vernon);
            Identity manifest = Open("Shipping Manifest Terminal", "SPMF");
            Answer(manifest, "Use my Hacker Tool");
            Authored("E9FB");
            Close(manifest);
            vernon = Open("Vernon Godfray", "VRTR");
            Answer(vernon, "identification chip");
            Trade(vernon, decline: false, 296572);
            Authored("E9FB", MissionLifecycleState.Completed);
            Close(vernon);
            Console.WriteLine($"CONNECTED_ARETE_ADVANCED=PASS PROFESSION={player.Profession} STAN=PASS SARAH=PASS VERNON=PASS MANIFEST=PASS");
        }

        public void ThroughStandardTutorial()
        {
            Authored("E9FC");
            Identity mason = Open("Dr. Mason", "RAOH");
            Answer(mason, "assemble an implant");
            Authored("E9FD");
            Close(mason);
            UseOn(Slot(101781), Slot(101261));
            Authored("E9FE");
            UseOn(Slot(101785), Slot(113127));
            Authored("E9FF");
            UseOn(Slot(101807), Slot(113186));
            Authored("EA00");
            mason = Open("Dr. Mason", "RAOH");
            Answer(mason, "finished implant");
            Authored("EA01");
            Close(mason);
            Train((CharacterStat.Stamina, 13));
            var (clinic, location) = NativeObject(295742);
            long cash = Stat(CharacterStat.Cash);
            Approach(location);
            SendChestUse(client, clinic, Owner);
            Until(() => Stat(CharacterStat.Cash) == cash - 5, "arete-live-tutorial-clinic-fee");
            EquipImplant(113440, (int)ImplantSlots.Legs);
            Authored("EA02");
            CompleteTutorial("Dr. Mason", "RAOH", "EA02");
        }

        void CompleteTutorial(string name, string hash, string mission)
        {
            Identity guide = Open(name, hash);
            Answer(guide, "both ID materials");
            Trade(guide, decline: false, 296574, 296575);
            Authored(mission, MissionLifecycleState.Completed);
            Authored("EA03");
            Close(guide);
            Require(Held(296574) == 0 && Held(296575) == 0 && Held(296576) == 1, "arete-live-tutorial-id-materials");
            Console.WriteLine($"CONNECTED_ARETE_TUTORIAL=PASS PROFESSION={player.Profession} MISSION={mission}");
        }

        public void CompleteStoryAuthorization()
        {
            Identity lorelei = Open("Lorelei the Bartender", "LRTH");
            Answer(lorelei, "look for Lolly");
            Authored("EA04");
            Close(lorelei);
            Buy(lorelei, SpawnCoordinates("LRTH").Single(), 297370);
            Vector3? save = Stat(CharacterStat.ResurrectDest) == AretePlayfield ? StoredSaveCoordinates() : null;
            RetryFromInsurance(save, () =>
            {
                if (Held(297367) == 0)
                {
                    Identity reet = Open("Lolly the Reet", "REPT");
                    Answer(reet, "offer a cookie");
                    Trade(reet, decline: false, 297366, 297370);
                    Authored("EA05");
                    Close(reet);
                }
                Require(Held(297367) == 1 && Held(297366) == 0 && Held(297370) == 0,
                    "arete-live-lolly-capture-exchange-once");
                return true;
            }, () => Console.WriteLine($"CONNECTED_ARETE_LOLLY_APPROACH_RECOVERY=PASS PROFESSION={player.Profession}"));
            Console.WriteLine($"CONNECTED_ARETE_LOLLY_CAPTURE=PASS PROFESSION={player.Profession}");
            lorelei = RetryFromInsurance(save, () =>
            {
                Require(Held(297367) == 1 && Held(296576) == 1, "arete-live-lolly-and-chip-retained-on-return");
                return Open("Lorelei the Bartender", "LRTH");
            }, () => Console.WriteLine($"CONNECTED_ARETE_LOLLY_RETURN_RECOVERY=PASS PROFESSION={player.Profession} REET_CARRIED={Held(297367)} CHIP_CARRIED={Held(296576)}"));
            Answer(lorelei, "brought Lolly");
            Trade(lorelei, decline: false, 297367, 296576);
            Authored("EA06");
            Close(lorelei);
            Require(Held(297367) == 0 && Held(296576) == 0 && Held(296578) == 1, "arete-live-lorelei-id-card-exchange-once");
            Identity hammond = Open("Vaughn Hammond", "VUHO");
            Answer(hammond, "identification card");
            Trade(hammond, decline: false, 296578);
            Authored("EA06", MissionLifecycleState.Completed);
            Close(hammond);
            Until(() => Held(296578) == 0 && (Stat(CharacterStat.MissionBits14) & DepartureMask) != 0,
                "arete-live-story-authorization");
            Console.WriteLine($"CONNECTED_ARETE_STORY_AUTHORIZATION=PASS PROFESSION={player.Profession} EA06=COMPLETE PERMISSION=430");
        }

        public void VerifyStoryCompletionAfterDeparture()
            => Authored("EA06", MissionLifecycleState.Completed);

        void Buy(Identity vendor, Vector3 position, int template)
        {
            Approach(position);
            int prior = Held(template);
            long cashBefore = Stat(CharacterStat.Cash);
            SendChestUse(client, vendor, Owner);
            var stock = client.Wait<ShopUpdateMessage>(message => message.VendingMachineSlots.Any(slot => slot.ItemLowId == template));
            int pick = Array.FindIndex(stock.VendingMachineSlots, slot => slot.ItemLowId == template);
            var trade = new TradeMessage { Identity = Actor, Target = stock.Identity,
                Container = new Identity { Type = IdentityType.ShopInventory, Instance = pick }, Action = TradeAction.AddItem };
            client.Send(trade, Owner);
            trade.Action = TradeAction.Accept;
            client.Send(trade, Owner);
            client.Send(trade, Owner);
            Until(() => Held(template) == prior + 1, "arete-live-shop-delivery-" + template);
            Console.WriteLine($"CONNECTED_ARETE_PURCHASE=PASS PROFESSION={player.Profession} TEMPLATE={template} CASH_DEBIT={cashBefore - Stat(CharacterStat.Cash)}");
        }

        public void VerifyTechnologyPurchases()
        {
            ThroughMarcus();
            var shop = TechnologyShop();
            Buy(shop.Identity, shop.Position, 295999);
            Buy(shop.Identity, shop.Position, 87810);
            // Move away from the hostile actors near the shop before requesting an orderly logout.
            Approach(SpawnCoordinates("ICIM").Single());
        }

        (Identity Identity, Vector3 Position) TechnologyShop()
        {
            var placement = Data.Value.GetPlayfieldNpcs(AretePlayfield).StandaloneShops.Single(obj => obj.Vendor.TemplateId == 300946);
            var point = new Vector3(placement.Position[0], placement.Position[1], placement.Position[2]);
            Approach(point);
            bool Matches(VendingMachineFullUpdateMessage message) => message.PlayfieldId == AretePlayfield
                && (placement.NativeInstance.HasValue || message.Identity.Instance == placement.Vendor.InstanceId)
                && message.NpcIdentity == Identity.None
                && DistanceSquared(message.Coordinates, point) < 0.25f;
            var machine = client.Received.OfType<VendingMachineFullUpdateMessage>().LastOrDefault(Matches)
                ?? client.Wait<VendingMachineFullUpdateMessage>(Matches, trace: false);
            return (machine.Identity, point);
        }

        void EquipImplant(int template, int slot)
        {
            const int implantPageOffset = 0x21;
            int placement = implantPageOffset + slot - 1;
            client.Send(new ClientMoveItemToInventoryMessage { Identity = Actor, SourceContainer = Slot(template),
                TargetPlacement = placement }, Owner);
            Until(() => inventory.GetCarriedItems(Owner).Any(item => item.LowId == template
                && item.ContainerType == (int)IdentityType.ImplantPage && item.ContainerPlacement == placement),
                "arete-live-equipped-" + template);
        }

        void Approach(Vector3 position, bool allowFirstAid = true)
            => Walk(FindApproach(position) ?? throw new FixtureFailure(
                $"arete-no-approach-for-{position.X:F2}-{position.Y:F2}-{position.Z:F2}"), 0.8f, allowFirstAid: allowFirstAid);

        void Authored(string code, MissionLifecycleState state = MissionLifecycleState.Active)
        {
            string prefix = code.StartsWith("50", StringComparison.Ordinal) ? "6A50" : "555B";
            Until(() =>
            {
                if (insuredPosition is not null) ObserveIdle(TimeSpan.FromMilliseconds(50));
                return FixtureSql.Scalar(connection,
                    $"SELECT State FROM missionstates WHERE CharacterId={Owner} AND QuestId='Mission:{prefix}{code}'") == (int)state;
            }, $"arete-live-authored-{code}-{state}");
            if (state == MissionLifecycleState.Active)
            {
                int questId = Convert.ToInt32(prefix + code, 16);
                bool Matches(QuestFullUpdateMessage batch) => batch.Quests.Any(quest => quest.QuestId.Instance == questId);
                if (!client.Received.OfType<QuestFullUpdateMessage>().Any(Matches))
                    client.Wait<QuestFullUpdateMessage>(Matches, trace: false);
            }
        }
    }
}
