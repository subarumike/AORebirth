namespace ZoneEngine_New.Core.Entities
{
    using System;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Trade;

    using MsgQuaternion = SmokeLounge.AOtomation.Messaging.GameData.Quaternion;
    using MsgVector3 = SmokeLounge.AOtomation.Messaging.GameData.Vector3;

    /// <summary>
    /// A shop. Either placed directly by Dynels.dat, or attached to an <see cref="NpcCharacter"/>
    /// that carries a shop item in its equipment (<see cref="OwnerNpc"/>).
    /// </summary>
    public sealed class VendingMachine : StaticDynel
    {
        const int FullUpdateTypeIdentifier = 0x0b;
        const int FullUpdateUnknown4 = 0xf424f;
        const int FullUpdateUnknown5 = 0;
        const short FullUpdateUnknown6 = 111;
        const int FullUpdateUnknown8 = 2;
        const int FullUpdateUnknown9 = 50;
        const int FullUpdateUnknown11 = 3;

        public VendingMachine(Identity identity, ItemTemplate template)
            : base(identity, template)
        {
            PlacementIdentity = new Identity
            {
                Type = identity.Type,
                Instance = identity.Instance
            };
        }

        public static bool IsVendingMachineType(IdentityType type)
            => type == IdentityType.VendingMachine;

        /// <summary>Shared stock for every concurrent shopper. Rolled lazily on first open.</summary>
        public ShopStock Stock { get; } = new();

        /// <summary>Database vendor identity retained independently from the runtime dynel identity.</summary>
        public int DatabaseVendorId { get; private set; }

        public string DatabaseVendorTemplateHash { get; private set; } = string.Empty;

        public string DatabaseStockGroupHash { get; private set; } = string.Empty;

        public int PricingSkill { get; private set; } = (int)CharacterStat.ComputerLiteracy;

        internal void BindDatabaseDefinition(int vendorId, string vendorTemplateHash, string stockGroupHash, int pricingSkill)
        {
            if (vendorId <= 0 || string.IsNullOrWhiteSpace(vendorTemplateHash) || string.IsNullOrWhiteSpace(stockGroupHash))
                throw new ArgumentException("Database shop binding is incomplete.");
            if (DatabaseVendorId != 0)
                throw new InvalidOperationException("Vending machine already has a database vendor binding.");
            DatabaseVendorId = vendorId;
            DatabaseVendorTemplateHash = vendorTemplateHash;
            DatabaseStockGroupHash = stockGroupHash;
            PricingSkill = pricingSkill;
        }

        /// <summary>
        /// Set when this machine is the shop behind an NPC vendor. The NPC owns the transform and is
        /// the identity the player interacts with; the machine itself is never directly usable.
        /// </summary>
        public NpcCharacter? OwnerNpc { get; set; }

        /// <summary>A named dialogue shop is announced only to the player opening its pane.</summary>
        internal bool IsDialogueShop => OwnerNpc is { } owner && !ReferenceEquals(owner.Shop, this);

        public Identity PlacementIdentity { get; set; }

        /// <summary>Credits the machine pays per unit of item value when buying from a player.</summary>
        public int BuyModifier => Stats.GetOrZero(CharacterStat.BuyModifier);

        /// <summary>Credits the machine charges per unit of item value when selling to a player.</summary>
        public int SellModifier => Stats.GetOrZero(CharacterStat.SellModifier);

        /// <summary>
        /// The stat a purchase here is paid in: the machine's stat 156 names it (a VP shop: 669, Victory Points), else
        /// Cash. The client prices the shop the same way (Gamecode.dll 0x100998c1, read by N3Msg_TradeAddItem for its
        /// "N extra VP is needed" check). Stat 156 is RunSpeed on a character; on a vending machine it is the currency.
        /// </summary>
        /// <summary>The client's default TradeLimit for a vending machine (Gamecode.dll 0x10099a06).</summary>
        const int DefaultTradeLimit = 10_000_000;

        /// <summary>
        /// The most this shop pays for one item; the client refuses to sell it anything worth more (Gamecode.dll
        /// 0x1006701d).
        /// </summary>
        public int TradeLimit => Stats.TryGetValue(CharacterStat.TradeLimit, out int limit) && !StatCollection.IsUnset(limit)
            ? limit
            : DefaultTradeLimit;

        /// <summary>
        /// Whether the shop buys items. Only a credit shop does: the client refuses every item dropped on a shop priced
        /// in any other currency (Gamecode.dll 0x1006701d: not a Cash shop, no sale).
        /// </summary>
        public bool BuysItems => CurrencyStat == CharacterStat.Cash;

        public CharacterStat CurrencyStat
        {
            get
            {
                int stat = Stats.GetOrZero(CharacterStat.RunSpeed);
                return stat > 0 && !StatCollection.IsUnset(stat) ? (CharacterStat)stat : CharacterStat.Cash;
            }
        }

        /// <summary>
        /// The client binds a shop pane to the machine dynel it was told about in
        /// <see cref="VendingMachineFullUpdateMessage"/>, so shop and trade frames are always keyed to
        /// this machine even when an NPC owns it. The NPC is only the Use entry point.
        /// </summary>
        public Identity ShopIdentity => Identity;

        /// <summary>Opening the shop pane is immediate.</summary>
        protected override bool DelaysUse => false;

        /// <summary>
        /// An NPC-owned machine is opened through the NPC, never by targeting the machine directly.
        /// Returning false here keeps a crafted GenericCmd Use on the hidden machine from opening a
        /// shop the player cannot see.
        /// </summary>
        protected override bool OnUse(Player player)
        {
            ArgumentNullException.ThrowIfNull(player);

            if (OwnerNpc != null || Playfield == null)
                return false;

            return Playfield.GetRequiredService<TradeService>().TryOpenShop(player, this);
        }

        public override MessageBody BuildSpawnMessage()
        {
            MsgVector3 coordinate = Position;
            MsgQuaternion heading = Rotation;
            NpcCharacter? owner = OwnerNpc;

            // World-placed machine: with no owning NPC the client reads the transform off this packet.
            // NPC-owned machine: NpcIdentity binds the pane to the character instead.
            return new VendingMachineFullUpdateMessage
            {
                Identity = Identity,
                Unknown = 0,
                TypeIdentifier = FullUpdateTypeIdentifier,
                NpcIdentity = owner != null ? owner.Identity : Identity.None,
                Coordinates = owner != null ? owner.Position : coordinate,
                Heading = owner != null ? owner.Rotation : heading,
                PlayfieldId = Playfield != null ? Playfield.ClientPlayfieldId : 0,
                Unknown4 = FullUpdateUnknown4,
                Unknown5 = FullUpdateUnknown5,
                Unknown6 = FullUpdateUnknown6,
                Stats = BuildStats(),
                Unknown7 = (Template.Name ?? string.Empty) + "\0",
                Unknown8 = FullUpdateUnknown8,
                Unknown9 = FullUpdateUnknown9,
                Unknown10 = Array.Empty<Identity>(),
                Unknown11 = FullUpdateUnknown11
            };
        }
    }
}
