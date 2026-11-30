using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SmokeLounge.AOtomation.Messaging.Messages.N3Messages
{
    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Serialization.MappingAttributes;

    [AoContract((int)N3MessageType.Action)]
    public class ActionMessage : N3Message
    {
        public ActionMessage()
        {
            this.N3MessageType = N3MessageType.Action;
        }

        [AoMember(0)]
        public int ActionCode { get; set; }

        [AoMember(1)]
        public int ActionIdentity { get; set; }

        [AoMember(2)]
        public Identity Target { get; set; }

        /// <summary>Original ActionIIR trap trigger. The target is the actor, separate from the trap object.</summary>
        public static ActionMessage TrapTriggered(Identity trap, Identity actor)
        {
            return new ActionMessage { Identity = trap, Unknown = 0, ActionCode = 1, ActionIdentity = 109, Target = actor };
        }

    }
}
