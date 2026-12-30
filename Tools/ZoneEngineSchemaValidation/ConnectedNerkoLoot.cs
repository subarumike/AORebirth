#if MISSION_CHEST_CONNECTED_TESTS
using AORebirth.Database.Domain.Characters;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Inventory;

static partial class ConnectedAcceptanceSmoke
{
    // The inventory is a fresh production draw. Remember the actual issued identity, not a template
    // selected from a capture. A second legitimate copy has a different item and source slot.
    sealed record GatewayClaim(int Owner, InventoryEntry Entry, int Placement)
    {
        public void CheckStorage(MySqlCharacterPersistenceDao dao)
        {
            var rows = dao.LoadCarriedItems(Owner);
            Require(rows.Count(row => row.InstanceId == Entry.Identity.Instance) == 1
                && rows.Any(row => row.InstanceId == Entry.Identity.Instance && row.ItemType == (int)Entry.Identity.Type
                    && row.ContainerType == (int)IdentityType.Inventory && row.ContainerInstance == Owner
                    && row.ContainerPlacement == Placement && row.LowId == Entry.LowId && row.HighId == Entry.HighId
                    && row.Quality == Entry.Quality && row.StackCount == unchecked((ushort)Entry.Unknown1)),
                "gateway-loot-owner-and-item");
        }

        public void CheckLogin(ConnectedWireClient wire, MySqlCharacterPersistenceDao dao, string phase)
        {
            CheckStorage(dao);
            var slots = wire.Received.OfType<FullCharacterMessage>().Single(m => m.Identity == ChestCharacter(Owner)).InventorySlots;
            Require(slots.Count(s => s.Identity.Instance == Entry.Identity.Instance) == 1
                && slots.Any(s => s.Identity == Entry.Identity && s.Placement == Placement
                    && s.ItemLowId == Entry.LowId && s.ItemHighId == Entry.HighId && s.Quality == Entry.Quality
                    && s.Count == Entry.Unknown1), "gateway-loot-full-character-" + phase);
            Console.WriteLine($"GATEWAY_LOOT_RESTORED={phase} CHARACTER={Owner} ITEM={Entry.Identity.Instance} PLACEMENT={Placement}");
        }
    }

    static InventoryUpdateMessage OpenGatewayCorpse(ConnectedWireClient wire, int actor, Identity corpse)
    {
        SendChestUse(wire, corpse, actor);
        var loot = wire.Wait<InventoryUpdateMessage>(m => m.Identity == ChestCharacter(actor) && m.BagIdentity == corpse,
            PortalPacketDeadline, trace: false);
        wire.Wait<GenericCmdMessage>(m => m.Identity == ChestCharacter(actor) && m.Action == GenericCmdAction.Use
            && m.Temp1 == 1 && m.Target.Contains(corpse), PortalPacketDeadline, trace: false);
        Require(loot.SlotnumberInMainInventory > 0, "gateway-loot-window-handle");
        return loot;
    }

    static void CloseGatewayCorpse(ConnectedWireClient wire, int actor, Identity corpse)
    {
        SendChestUse(wire, corpse, actor);
        wire.Wait<ActionMessage>(m => m.Identity == corpse && m.ActionIdentity == 0x66,
            PortalPacketDeadline, trace: false);
        wire.Wait<GenericCmdMessage>(m => m.Identity == ChestCharacter(actor) && m.Action == GenericCmdAction.Use
            && m.Temp1 == 1 && m.Target.Contains(corpse), PortalPacketDeadline, trace: false);
    }

    static void CheckGatewayDrops(int model, InventoryUpdateMessage loot, ItemTemplateCatalog catalog)
    {
        var entries = loot.Entries;
        Require(entries.Length > 0 && entries.Length <= loot.NumberOfSlots
            && entries.Select(e => e.Slotnumber).Distinct().Count() == entries.Length
            && entries.Select(e => e.Identity.Instance).Distinct().Count() == entries.Length,
            "gateway-loot-distinct-slots-and-instances");
        var items = new ItemBuilder(catalog, new SilentLogger());
        foreach (var e in entries)
        {
            var low = catalog.Require(e.LowId);
            var high = catalog.Require(e.HighId);
            var actual = items.CreateTemplate(e.LowId, e.HighId, e.Quality);
            int quantity = unchecked((ushort)e.Unknown1);
            Console.WriteLine($"GATEWAY_LOOT_SLOT={model} CORPSE={loot.BagIdentity.Instance} SLOT={e.Slotnumber} ITEM={(int)e.Identity.Type}:{e.Identity.Instance} LOW={e.LowId} HIGH={e.HighId} QL={e.Quality} COUNT={quantity}");
            Require(e.Identity.Instance > 0 && e.Slotnumber >= 0 && e.Slotnumber < loot.NumberOfSlots
                && low.Id == e.LowId && high.Id == e.HighId && actual.Quality == e.Quality && e.Quality > 0
                && quantity == actual.MintStackCount, "gateway-loot-template-quality-and-quantity");
        }
    }

    static void CheckGatewayContents(InventoryUpdateMessage actual, IEnumerable<InventoryEntry> expected)
    {
        static (int, Identity, int, int, int, short) Signature(InventoryEntry e)
            => (e.Slotnumber, e.Identity, e.LowId, e.HighId, e.Quality, e.Unknown1);
        Require(actual.Entries.OrderBy(e => e.Slotnumber).Select(Signature)
            .SequenceEqual(expected.OrderBy(e => e.Slotnumber).Select(Signature)), "gateway-loot-inventory-changed");
    }

    static GatewayClaim ClaimGatewayDrop(ConnectedWireClient peer, int owner, InventoryUpdateMessage contents,
        MySqlCharacterPersistenceDao dao)
    {
        // Prefer a duplicated outcome if this independent draw produced one. Leave its sibling in
        // the corpse, so an accidental claim by template instead of slot is observable on reopen.
        var entry = contents.Entries.GroupBy(e => (e.LowId, e.HighId, e.Quality))
            .OrderByDescending(group => group.Count()).First().First();
        var source = new Identity { Type = IdentityType.Backpack,
            Instance = contents.SlotnumberInMainInventory << 16 | entry.Slotnumber };
        const int target = 80, replay = 81;
        var before = dao.LoadCarriedItems(owner);
        Require(!before.Any(row => row.InstanceId == entry.Identity.Instance
            || row.ContainerType == (int)IdentityType.Inventory && row.ContainerPlacement is target or replay),
            "gateway-loot-initial-owner");
        void Take(int slot) => peer.Send(new ClientMoveItemToInventoryMessage
            { Identity = ChestCharacter(owner), SourceContainer = source, TargetPlacement = slot }, owner);
        Take(target);
        peer.Wait<ContainerAddItemMessage>(m => m.Identity == ChestCharacter(owner) && m.SourceContainer == source
            && m.TargetPlacement == target, PortalPacketDeadline, trace: false);
        Take(replay);
        CloseGatewayCorpse(peer, owner, contents.BagIdentity);
        Require(peer.Received.OfType<ContainerAddItemMessage>().Count(m => m.SourceContainer == source) == 1
            && dao.LoadCarriedItems(owner).Count() == before.Count() + 1, "gateway-loot-repeat-claim");
        var claim = new GatewayClaim(owner, entry, target);
        claim.CheckStorage(dao);
        return claim;
    }
}
#endif
