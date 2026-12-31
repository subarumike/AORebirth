using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SmokeLounge.AOtomation.Messaging.Messages.N3Messages
{
    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Serialization;
    using SmokeLounge.AOtomation.Messaging.Serialization.MappingAttributes;
    using SmokeLounge.AOtomation.Messaging.Serialization.Serializers;

    [AoContract((int)N3MessageType.QuestFullUpdate)]
    public class QuestFullUpdateMessage : N3Message
    {
        public QuestFullUpdateMessage()
        {
            this.N3MessageType = N3MessageType.QuestFullUpdate;
        }


        [AoMember(0, SerializeSize = ArraySizeType.X3F1)]
        public Quest[] Quests { get; set; }

        private byte? announcement;

        /// <summary>
        /// QuestFullUpdateIIR_t +0x28 (Gamecode.dll FUN_100acd41). One byte after all Quest_t
        /// records. Single-entry content and callers use Quest.Unknown28 for this same value.
        /// </summary>
        [AoMember(1)]
        public byte Announcement
        {
            get { return this.announcement ?? (this.Quests != null && this.Quests.Length == 1 ? this.Quests[0].Unknown28 : (byte)0); }
            set { this.announcement = value; }
        }

    }
}
