using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

static partial class ConnectedAcceptanceSmoke
{
    sealed partial class WorkshopPlayer
    {
        readonly List<(int Instance, int Low, int High, int Quality)> claimed = [];

        int claimedBoss;

        static bool SlushSocial(int id) => id is 284613 or 274313 or 304218 or 289447 or 284717 or 289532 or 273999
            or 274003 or 274002 or 285057 or 259929 or 294047 or 296545 or 259931 or 304222 or 304221 or 259897 or 259939 or 284715;

        static bool SlushGear(InventoryEntry drop) =>
            drop.LowId is >= 304238 and <= 304250 && drop.LowId % 2 == 0 && drop.HighId == drop.LowId + 1
                && drop.Quality is >= 1 and <= 220
            || drop.LowId is >= 304239 and <= 304251 && drop.LowId % 2 == 1 && drop.HighId == drop.LowId && drop.Quality == 220
            || drop.LowId == 304252 && drop.HighId == drop.LowId && drop.Quality == 1;

        void CheckSlushGoods()
        {
            var rows = inventory.LoadCarriedItems(OwnerId);
            foreach (var drop in claimed)
                Require(rows.Count(item => item.InstanceId == drop.Instance && item.LowId == drop.Low && item.HighId == drop.High
                    && item.Quality == drop.Quality && item.StackCount == 1 && item.ExpiresAtUtcTicks is null) == 1,
                    "slush-lost-or-expiring-reward-" + drop.Low);
        }

        void SlushRejectCorpse(Identity corpse)
        {
            int mark = wire.Received.Count;
            SendChestUse(wire, corpse, OwnerId);
            Observe(1);
            Require(!wire.Received.Skip(mark).OfType<InventoryUpdateMessage>().Any(m => m.BagIdentity == corpse)
                && !wire.Received.OfType<ConnectedCorpseObservation>().Any(m => m.Identity == corpse)
                && SlushProgress == 0 && Active(Dig), "slush-foreign-corpse");
            Console.WriteLine($"SLUSH_FOREIGN_CORPSE=DENIED VISITOR={OwnerId} INSTANCE={instance}");
        }

        void SlushClaim(ConnectedCorpseObservation corpse)
        {
            Walk(corpse.Position);
            SendChestUse(wire, corpse.Identity, OwnerId);
            var opened = wire.Wait<InventoryUpdateMessage>(m => m.BagIdentity == corpse.Identity, trace: false);
            Console.WriteLine("SLUSH_CORPSE=" + string.Join(",", opened.Entries.Select(e => $"{e.LowId}-{e.HighId}@{e.Quality}")));
            int[] supplements = claimedBoss++ switch
            {
                0 => [284651, 289461, 296544],
                1 => [294034, 296955, 296581],
                2 => [259904, 284657, 284658, 274174],
                _ => throw new FixtureFailure("slush-extra-boss")
            };
            Require(opened.Entries.Length is >= 1 and <= 5
                && opened.Entries.DistinctBy(e => e.LowId).Count() == opened.Entries.Length
                && opened.Entries.Count(SlushGear) <= 1
                && opened.Entries.All(e => SlushGear(e) || e.LowId == e.HighId && e.Quality == 1
                    && (SlushSocial(e.LowId) || supplements.Contains(e.LowId))),
                "slush-unexpected-loot");
            foreach (var drop in opened.Entries)
            {
                int slot = 80 + claimed.Count;
                int before = Count(drop.LowId);
                var src = new Identity { Type = IdentityType.Backpack,
                    Instance = opened.SlotnumberInMainInventory << 16 | drop.Slotnumber };
                var take = new ClientMoveItemToInventoryMessage { Identity = Actor, SourceContainer = src, TargetPlacement = slot };
                if (guest.Room == "low" && inventory.LoadCarriedItems(OwnerId)
                    .Any(row => row.ContainerPlacement == slot && row.LowId == 43384))
                {
                    int filler = Count(43384);
                    if (claimed.Count == 0)
                    {
                        Require(filler == 28, "slush-full-inventory-fixture");
                        wire.Send(take, OwnerId);
                        Observe(0.6);
                        Require(Count(43384) == filler && Count(drop.LowId) == before, "slush-full-inventory-loss");
                    }
                    var destination = new Identity { Type = IdentityType.Inventory, Instance = slot };
                    wire.Send(new CharacterActionMessage { Identity = Actor, Action = CharacterActionType.DeleteItem,
                        Target = destination, Parameter1 = 43384, Parameter2 = 43384 }, OwnerId);
                    wire.Wait<CharacterActionMessage>(m => m.Action == CharacterActionType.DeleteItem && m.Target == destination, trace: false);
                    Until(() => Count(43384) == filler - 1, "slush-release-loot-slot");
                    if (claimed.Count == 0)
                        Console.WriteLine("SLUSH_FULL_INVENTORY=NO_LOSS SLOT_RELEASED=YES");
                }
                wire.Send(take, OwnerId);
                if (before != 0 && drop.LowId is 259897 or 259929 or 259931 or 259939 or 274313 or 284715 or 304218 or 259904 or 284651 or 284657 or 284658)
                {
                    Observe(0.6);
                    Require(Count(drop.LowId) == before, "slush-duplicate-unique-" + drop.LowId);
                    Console.WriteLine($"SLUSH_DUPLICATE_UNIQUE=DENIED ITEM={drop.LowId}");
                    continue;
                }
                wire.Wait<ContainerAddItemMessage>(m => m.SourceContainer == src && m.TargetPlacement == slot, trace: false);
                wire.Send(take, OwnerId); // duplicate request for the already removed item
                Observe(0.3);
                Until(() => Count(drop.LowId) == before + 1, "slush-invalid-take-" + drop.LowId);
                var row = inventory.LoadCarriedItems(OwnerId).Single(item => item.ContainerPlacement == slot);
                claimed.Add((row.InstanceId, drop.LowId, drop.HighId, drop.Quality));
                CheckSlushGoods();
            }
            SendChestUse(wire, corpse.Identity, OwnerId);
            Console.WriteLine($"SLUSH_TAKE=EXACTLY_ONCE PLAYER={OwnerId} RETAINED={claimed.Count}");
        }
    }
}
