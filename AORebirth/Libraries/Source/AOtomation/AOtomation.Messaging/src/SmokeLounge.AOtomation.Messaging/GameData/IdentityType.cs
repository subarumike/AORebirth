// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IdentityType.cs" company="SmokeLounge">
//   Copyright © 2013 SmokeLounge.
//   This program is free software. It comes without any warranty, to
//   the extent permitted by applicable law. You can redistribute it
//   and/or modify it under the terms of the Do What The Fuck You Want
//   To Public License, Version 2, as published by Sam Hocevar. See
//   http://www.wtfpl.net/ for more details.
// </copyright>
// <summary>
//   Defines the IdentityType type.
// </summary>
// --------------------------------------------------------------------------------------------------------------------

namespace SmokeLounge.AOtomation.Messaging.GameData
{
    public enum IdentityType
    {
        None = 0, 

        WeaponPage = 0x00000065, 

        ArmorPage = 0x00000066, 

        ImplantPage = 0x00000067, 

        Inventory = 0x00000068, 

        /// <summary>Bank page / persistence identity (ContainerType 0x69).</summary>
        BankByRef = 0x00000069,

        Backpack = 0x0000006B, 

        // On Trade this will be the bag for the Character's items to sell
        KnuBotTradeWindow = 0x0000006C, 

        OverflowWindow = 0x0000006E, 

        // On Trade this will be the bag for the Items to buy
        TradeWindow = 0x0000006F, 

        SocialPage = 0x00000073, 

        ShopInventory = 0x00000767, 

        PlayerShopInventory = 0x00000790, 

        Playfield2 = 0x00009C50, 

        CanbeAffected = 0x0000C350,

        CityController = 0x0000C418,

        Terminal = 0x0000C73D,

        /// <summary>Original mission TrapItem identity from retail FullUpdate and Action packets.</summary>
        Trap = 0x0000C740,

        Door = 0x0000C748,

        Container = 0x0000C749,

        WeaponInstance = 0x0000C74A, 

        VendingMachine = 0x0000C75B, 

        TempBag = 0x0000C767, 

        Corpse = 0x0000C76A,
        /// <summary>Mission key item identity used by the captured inventory grant.</summary>
        MissionKey = 0x0000C76D,
        /// <summary>Mission key duplicator item identity from its RDB definition.</summary>
        MissionKeyDuplicator = 0x0000C76E,

        MailTerminal = 0x0000C773,
        
        Playfield1 = 0x0000C79C, 

        Playfield = 0x0000C79D,

        /// <summary>Playfield door / proxy destination identity (TeleportProxy dest type).</summary>
        PlayfieldDoor = 0x0000C79E,

        PrivatePlayfieldGenerator = 51069,
        TeamReturn = 100010,

        /// <summary>ACG building generator DbObject (mission interiors).</summary>
        AcgBuildingGenerator = 0x0000C79F,

        /// <summary>ACGEntrance generator DbObject (Nascence doors / outdoor stamps).</summary>
        AcgEntrance = 0x0000C7A1,

        NanoProgram = 0x0000CF1B, 

        GfxEffect = 0x0000CF26,

        SpecialAction = 0x0000DEB0,

        MissionEntrance = 0x0000DAC6,

        /// <summary>Mission journal identity (QuestFullUpdate / Quest Delete). Capture 0xDAC3.</summary>
        Mission = 0x0000DAC3,

        MissionTerminal = 0x0000DCA1,

        TeamWindow = 0x0000DEA9, 

        Organization = 0x0000DEAA, 

        /// <summary>Bank window on the wire (0xDEAD).</summary>
        Bank = 0x0000DEAD,

        IncomingTradeWindow = Bank,

        /// <summary>NPC hash reference (instance = the hash as a FourCC), e.g. a quest action's kill target. Capture 0x111D3.</summary>
        NpcHash = 0x000111D3,

        Playfield3 = 0x000186A1,
        PlayfieldExitSlot = 0x000186A2,
    }
}
