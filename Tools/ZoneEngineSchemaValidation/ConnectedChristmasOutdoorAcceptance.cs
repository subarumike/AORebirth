using AORebirth.Database.Domain.Characters;
using AORebirth.Enums;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Quests;

static partial class ConnectedAcceptanceSmoke
{
    // The fixture changes only the logged-out character's starting position between stops.
    // All offers, purchases, crafting, pickups, inspections and claims go through the wire.
    sealed class WinterJourney(DisposableSchemaDatabase fixture, MySqlConnection connection, GameDataStore data,
        string password, MySqlCharacterPersistenceDao inventory)
    {
        static readonly (string Hash, int World, int Grant)[] Gifts =
        [
            ("STGI", 289573, 289475), ("SLGT", 289574, 289578), ("STGF", 289575, 289580),
            ("SOGF", 289576, 289588), ("SEGI", 289577, 289587), ("SOGT", 289586, 289596)
        ];
        readonly int owner = WinterOwner(0);
        Identity Actor => ChestCharacter(owner);
        int[] originals = [];

        internal void Seed(MySqlInventoryRepository repository)
        {
            int next = repository.LeaseInstanceIdBlock(33);
            void Add(int who, int slot, int id, int quality = 1)
                => repository.Insert(new ItemInstanceRecord
                {
                    InstanceId = next++, ContainerType = (int)IdentityType.Inventory, ContainerInstance = who,
                    ContainerPlacement = slot, ItemType = 0xC76D, LowId = id, HighId = id,
                    Quality = quality, StackCount = 1, Source = ItemSource.Loot
                });
            Add(owner, 64, 294035);
            Add(owner, 65, 301742);
            Add(owner, 66, 284980);
            for (int i = 64; i < 94; i++) Add(WinterOwner(790), i, 43384);
        }

        void Visit(int field, string hash, Action<ConnectedWireClient> play)
        {
            Console.WriteLine($"WINTER_JOURNEY={field}/{hash}");
            var position = data.GetPlayfieldSpawns(field).Spawns.Single(p => p.HashText == hash).Position;
            Require(FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM characters c JOIN login l ON c.Id=l.Id WHERE c.Id={owner} AND c.Online=0 AND l.GM=0") == 1,
                "winter-journey-offline-ordinary");
            SeedDreadlochLocation(connection, field, position, owner);
            using var client = EnterChest(fixture, password, out _, WinterAccount(0), owner);
            client.ReceiveWhileMoving();
            Require(client.Received.OfType<PlayfieldAnarchyFMessage>().Last().PlayfieldId2.Instance == field, "winter-journey-field");
            play(client);
            ChestLogout(client, connection, owner);
        }

        static Identity Contact(ConnectedWireClient client, string name)
        {
            bool Match(SimpleCharFullUpdateMessage m) => m.Name.TrimEnd('\0') == name;
            return (client.Received.OfType<SimpleCharFullUpdateMessage>().LastOrDefault(Match)
                ?? client.Wait<SimpleCharFullUpdateMessage>(Match, trace: false)).Identity;
        }

        void Say(ConnectedWireClient client, Identity npc, params string[] answers)
        {
            Console.WriteLine("WINTER_DIALOGUE=" + string.Join("/", answers));
            OpenAreteDialogue(client, owner, npc);
            foreach (string answer in answers)
                AnswerAreteDialogue(client, owner, npc, answer);
        }

        void Close(ConnectedWireClient client, Identity npc)
            => client.Send(new KnuBotCloseChatWindowMessage { Identity = Actor, Target = npc }, owner);

        long Stored(string hash, string column = "State")
            => FixtureSql.Scalar(connection, $"SELECT COALESCE(MAX({column}),-1) FROM characterquests WHERE CharacterId={owner} AND QuestId='{hash}'");
        int Count(int id) => inventory.LoadCarriedItems(owner).Count(row => row.LowId == id);
        int Slot(int id) => inventory.LoadCarriedItems(owner).Single(row => row.LowId == id).ContainerPlacement;
        static Identity InBag(int slot) => new() { Type = IdentityType.Inventory, Instance = slot };

        Identity Assigned(ConnectedWireClient client, string name)
        {
            var journal = client.Wait<QuestFullUpdateMessage>(m => m.Quests.Any(q =>
                q.ShortInfo.StartsWith(name, StringComparison.Ordinal)), trace: false);
            return journal.Quests.Single(q => q.ShortInfo.StartsWith(name, StringComparison.Ordinal)).QuestId;
        }

        void Buy(int field, string hash, string name, int id)
        {
            Visit(field, hash, client =>
            {
                var npc = Contact(client, name);
                long Cash() => FixtureSql.Scalar(connection,
                    $"SELECT StatValue FROM stats WHERE Type=50000 AND Instance={owner} AND StatId={(int)CharacterStat.Cash}");
                long initial = Cash();
                TradeMessage Stage()
                {
                    SendChestUse(client, npc, owner);
                    var stock = client.Wait<ShopUpdateMessage>(m => m.VendingMachineSlots.Any(item => item.ItemLowId == id), trace: false);
                    int pick = Array.FindIndex(stock.VendingMachineSlots, item => item.ItemLowId == id);
                    var add = new TradeMessage { Identity = Actor, Target = stock.Identity,
                        Container = new Identity { Type = IdentityType.ShopInventory, Instance = pick }, Action = TradeAction.AddItem };
                    client.Send(add, owner);
                    client.Wait<TradeMessage>(m => m.Action == TradeAction.AddItem, trace: false);
                    return add;
                }
                var declined = Stage();
                declined.Action = TradeAction.Decline;
                client.Send(declined, owner);
                client.Wait<TradeMessage>(m => m.Action == TradeAction.Decline, trace: false);
                Require(initial == Cash() && Count(id) == 0, "winter-declined-purchase-" + id);
                var trade = Stage();
                trade.Action = TradeAction.Accept;
                client.Send(trade, owner);
                client.Send(trade, owner);
                client.Wait<TradeMessage>(m => m.Action == TradeAction.Complete && m.Target == trade.Target, trace: false);
                long debit = initial - Cash();
                var item = inventory.LoadCarriedItems(owner).Single(i => i.LowId == id);
                Require(debit > 0 && debit <= (field == 790 ? 2000 : 2700) && item.Quality == 1
                    && item.StackCount == 1 && item.Source == (int)ItemSource.Vendor, "winter-purchase-" + id);
                Console.WriteLine($"WINTER_PURCHASE={id} OWNER={owner} CASH_DEBIT={debit} CANCEL=PASS");
            });
            Require(Count(id) == 1, "winter-purchase-replay-" + id);
        }

        void Inspect(ConnectedWireClient client, Identity npc, bool final, bool incomplete = false)
        {
            Say(client, npc, final ? "Return the stolen" : "Show all six");
            client.Wait<KnuBotStartTradeMessage>(m => m.Target == npc, trace: false);
            client.Wait<KnuBotAnswerListMessage>(m => m.Target == npc && m.DialogOptions.Length == 1
                && m.DialogOptions[0].Text.Contains("Goodbye", StringComparison.OrdinalIgnoreCase), trace: false);
            foreach (var gift in Gifts.Take(incomplete ? 5 : 6))
                client.Send(new KnuBotTradeMessage { Identity = Actor, Target = npc,
                    Action = KnuBotTradeAction.Add, Container = InBag(Slot(gift.Grant)) }, owner);
            var finish = new KnuBotFinishTradeMessage { Identity = Actor, Target = npc, Decline = 0 };
            client.Send(finish, owner);
            if (incomplete)
            {
                client.Wait<KnuBotAnswerListMessage>(m => m.Target == npc
                    && m.DialogOptions.Any(o => o.Text.Contains("Show all six")), trace: false);
                Require(Stored("NB35", "Progress") == 0 && Gifts.All(g => Count(g.Grant) == 1), "winter-inspection-rollback");
                Close(client, npc);
                Console.WriteLine("WINTER_INCOMPLETE_INSPECTION=ROLLED_BACK");
                return;
            }
            client.Send(finish, owner);
            Until(() => final ? Stored("NB35") == (int)QuestState.Completed : Stored("NB35", "Progress") == 1,
                "winter-inspect-" + final);
            Close(client, npc);
        }

        internal void Begin()
        {
            Visit(800, "GFLE", client =>
            {
                var npc = Contact(client, "Gift-Wrapped Leet");
                Say(client, npc, "Find the stolen");
                var journal = Assigned(client, "Return the Stolen");
                Close(client, npc);
                client.Send(new QuestMessage { Identity = Actor, Action = QuestAction.Delete, Mission = journal }, owner);
                client.Wait<QuestMessage>(m => m.Action == QuestAction.Delete && m.Mission == journal, trace: false);
                Until(() => Stored("NB35") == (int)QuestState.Abandoned, "winter-abandon");
                Say(client, npc, "Find the stolen");
                Assigned(client, "Return the Stolen");
                Close(client, npc);
            });
            foreach (var gift in Gifts)
            {
                Visit(800, gift.Hash, client =>
                {
                    bool Match(SimpleItemFullUpdateMessage m) => m.Instance == 0
                        && m.Stats.Any(s => s.Value1 == CharacterStat.ACGItemTemplateID && s.Value2 == gift.World);
                    var box = client.Received.OfType<SimpleItemFullUpdateMessage>().FirstOrDefault(Match)
                        ?? client.Wait<SimpleItemFullUpdateMessage>(Match, trace: false);
                    SendChestUse(client, box.Identity, owner);
                    client.Wait<AddTemplateMessage>(m => m.LowId == gift.Grant, trace: false);
                    SendChestUse(client, box.Identity, owner);
                });
                Require(Count(gift.Grant) == 1, "winter-pickup-" + gift.Hash);
            }
            originals = Gifts.Select(g => inventory.LoadCarriedItems(owner).Single(i => i.LowId == g.Grant).InstanceId).ToArray();
            Visit(800, "GFLE", client =>
            {
                var npc = Contact(client, "Gift-Wrapped Leet");
                Inspect(client, npc, false, incomplete: true);
                Inspect(client, npc, false);
            });
            Console.WriteLine("WINTER_FIRST_INSPECTION=PASS ABANDON_REACQUIRE=PASS PICKUPS=6");
        }

        internal void Finish()
        {
            Require(Stored("NB35", "Progress") == 1, "winter-restart-inspection");
            Visit(655, "SALE", client =>
            {
                var npc = Contact(client, "Santa Leet");
                Inspect(client, npc, true);
                Say(client, npc, "need help", "workshop");
                Assigned(client, "Investigate Santa");
                Close(client, npc);
                Say(client, npc, "find Gingerleet");
                Assigned(client, "Find Gingerleet");
                Close(client, npc);
            });
            var held = inventory.LoadCarriedItems(owner);
            Require(originals.All(id => held.Count(i => i.InstanceId == id) == 1)
                && Count(284567) == 1 && Count(289481) == 1, "winter-returned-and-rewarded");
            Visit(540, "SALE", client =>
            {
                var npc = Contact(client, "Santa Leet");
                Say(client, npc, "need help", "opening the presents");
                Assigned(client, "Slush to Slush");
                Close(client, npc);
            });
            Visit(710, "SALE", client =>
            {
                var npc = Contact(client, "Santa Leet");
                Say(client, npc, "need help", "saved your workshop");
                Assigned(client, "Skroog");
                Close(client, npc);
                foreach (var (answer, id) in new[] { ("Pine Tree", 245609), ("Tree Ornaments", 245649) })
                {
                    Say(client, npc, "decorate a tree", answer);
                    Until(() => Count(id) == 1, "winter-component-" + id);
                    Close(client, npc);
                }
                DragCraftPair(client, owner, Slot(245649), Slot(245609));
                Until(() => Count(245611) == 1 && Count(245649) == 0 && Count(245609) == 0, "winter-tree-craft");
            });
            Require(new[] { "8HQ8", "1YRS", "H03B" }.All(key => Stored(key) == (int)QuestState.Active), "winter-offers");
            Console.WriteLine("WINTER_SANTA=PASS CONTACTS=3 OFFERS=3 PRESERVED=6 REWARDS=2 CRAFT=245611");
            Visit(790, "GERL", client =>
            {
                var npc = Contact(client, "Gingerleet");
                foreach (var (answer, id) in new[] { ("Snowball Lantern", 279551), ("Gingerbread Yutto Tent", 279539), ("make gingerbread", 274121) })
                {
                    Say(client, npc, "Promise", answer);
                    Until(() => Count(id) == 1, "winter-claim-" + id);
                    Close(client, npc);
                }
                int original = inventory.LoadCarriedItems(owner).Single(i => i.LowId == 279551).InstanceId;
                Say(client, npc, "Promise", "Snowball Lantern");
                WaitForRefusal(client, npc);
                Require(inventory.LoadCarriedItems(owner).Single(i => i.LowId == 279551).InstanceId == original, "winter-duplicate");
                Close(client, npc);
                SendChestUse(client, InBag(Slot(294035)), owner);
                Until(() => Count(294036) == 1 && Count(294035) == 0, "winter-mask");
                SendChestUse(client, InBag(Slot(301742)), owner);
                Until(() => Count(301742) == 0, "winter-wrapper");
                SendChestUse(client, InBag(Slot(284980)), owner);
                client.Wait<AddTemplateMessage>(m => m.LowId == 284636, trace: false);
                SendChestUse(client, InBag(Slot(284980)), owner);
            });
            Require(Count(284980) == 1 && Count(284636) == 1, "winter-etching");
            Require(Count(279551) == 1 && Stored("OQTF") == (int)QuestState.Completed
                && inventory.LoadCarriedItems(owner).Count(i => i.LowId is >= 294534 and <= 294539) == 2, "winter-claims");
            Buy(790, "N046", "Eddie", 274122);
            Buy(565, "STJE", "Stolt Jensenberg", 274130);
            Buy(565, "STJE", "Stolt Jensenberg", 274126);
            Visit(800, "GFLE", client =>
            {
                DragCraftPair(client, owner, Slot(274122), Slot(274121));
                Until(() => Count(274137) == 1 && Count(274121) == 0 && Count(274122) == 1, "winter-cut");
                DragCraftPair(client, owner, Slot(274137), Slot(274130));
                Until(() => Count(274140) == 1 && Count(274137) == 0 && Count(274130) == 1, "winter-bake");
                DragCraftPair(client, owner, Slot(274126), Slot(274140));
                Until(() => Count(274116) == 1 && Count(274126) == 0 && Count(274140) == 0, "winter-frost");
                Console.WriteLine("WINTER_CRAFT=PASS ETCHING=284636 GINGERBREAD=274116 TOOLS_RETAINED=2");
                var npc = Contact(client, "Gift-Wrapped Leet");
                Say(client, npc, "Find the stolen");
                Assigned(client, "Return the Stolen");
                Close(client, npc);
            });
            Require(Stored("NB35", "Progress") == 0 && Stored("NB35") == (int)QuestState.Active, "winter-repeat");
            Console.WriteLine("WINTER_OUTDOOR=PASS GM=0 RESTART=PASS DIALOGUES=PASS REPEAT=PASS SHOPS=2 ITEMS=PASS");
        }

        static void WaitForRefusal(ConnectedWireClient client, Identity npc)
            => client.Wait<KnuBotAppendTextMessage>(m => m.Target == npc && m.Text.Contains("No gift was added", StringComparison.Ordinal), trace: false);

        internal void FullInventory(ConnectedWireClient client)
        {
            int full = WinterOwner(790);
            var npc = Contact(client, "Gingerleet");
            OpenAreteDialogue(client, full, npc);
            AnswerAreteDialogue(client, full, npc, "Promise");
            AnswerAreteDialogue(client, full, npc, "Snowball Lantern");
            WaitForRefusal(client, npc);
            client.Send(new KnuBotCloseChatWindowMessage { Identity = ChestCharacter(full), Target = npc }, full);
            Require(inventory.LoadCarriedItems(full).Count(i => i.LowId == 43384) == 30
                && !inventory.LoadCarriedItems(full).Any(i => i.LowId == 279551), "winter-full-inventory");
            Console.WriteLine("WINTER_FULL_INVENTORY=PASS");
        }
    }
}
