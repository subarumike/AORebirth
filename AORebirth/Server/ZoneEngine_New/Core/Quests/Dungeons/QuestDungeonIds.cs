namespace ZoneEngine_New.Core.Quests.Dungeons
{
    using System;
    using System.Globalization;
    using AORebirth.Interfaces.Persistence.Missions;

    using SmokeLounge.AOtomation.Messaging.GameData;

    /// <summary>
    /// A dungeon quest takes a serial from the persistent mission playfield sequence. Its quest id and
    /// its dungeon's Playfield2 id are both derived from that number, so login can find the quest from the stored
    /// playfield without any lookup table, and two quests can never share a dungeon id.
    /// </summary>
    public static class QuestDungeonIds
    {
        /// <summary>First dungeon Playfield2 id: above every RDB playfield and the legacy mission lease range.</summary>
        public const int FirstPlayfield = GeneratedDungeonIdentity.PlayfieldOffset;

        // Discriminator already stored in generatedquests. Its value is part of the persisted identifier format.
        const char PersistedDungeonDiscriminator = GeneratedDungeonIdentity.QuestPrefix;

        /// <summary>Dungeon ids run from <see cref="FirstPlayfield"/> up to the proxy playfield block (<see cref="ZoneEngine_New.Core.Playfield.ProxyPlayfieldIds.First"/>).</summary>
        public static bool IsDungeonPlayfield(int playfieldId)
            => playfieldId >= FirstPlayfield && playfieldId < ZoneEngine_New.Core.Playfield.ProxyPlayfieldIds.First;

        public static bool TryCreate(int number, out string questId, out int playfieldId)
        {
            questId = string.Empty;
            playfieldId = 0;
            if (number <= 0 || number >= ZoneEngine_New.Core.Playfield.ProxyPlayfieldIds.First - FirstPlayfield)
                return false;

            questId = FormatQuestId(number);
            playfieldId = FirstPlayfield + number;
            return true;
        }

        public static bool TryGetQuestId(int playfieldId, out string questId)
        {
            questId = string.Empty;
            if (!IsDungeonPlayfield(playfieldId))
                return false;

            questId = FormatQuestId(playfieldId - FirstPlayfield);
            return true;
        }

        public static bool TryGetPlayfield(string questId, out int playfieldId)
        {
            playfieldId = 0;
            if (string.IsNullOrEmpty(questId) || questId[0] != PersistedDungeonDiscriminator
                || !int.TryParse(questId.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                return false;

            return TryCreate(number, out _, out playfieldId);
        }

        /// <summary>The team journal and generated playfield reference the same allocated ACG model identity.</summary>
        internal static Identity TeamGeneratorIdentity(int dungeonPlayfield)
            => new() { Type = IdentityType.AcgBuildingGenerator, Instance = dungeonPlayfield };

        static string FormatQuestId(int number)
            => PersistedDungeonDiscriminator + number.ToString(CultureInfo.InvariantCulture);
    }
}
