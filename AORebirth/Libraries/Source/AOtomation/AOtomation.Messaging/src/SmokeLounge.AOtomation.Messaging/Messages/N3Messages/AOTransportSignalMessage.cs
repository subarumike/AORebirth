namespace SmokeLounge.AOtomation.Messaging.Messages.N3Messages
{
    using SmokeLounge.AOtomation.Messaging.Serialization;
    using SmokeLounge.AOtomation.Messaging.Serialization.MappingAttributes;

    [AoContract((int)N3MessageType.AoTransportSignal)]
    public class AOTransportSignalMessage : N3Message
    {
        public AOTransportSignalMessage()
        {
            this.N3MessageType = N3MessageType.AoTransportSignal;
        }

        [AoMember(3)]
        public int Signal { get; set; }

        public byte[] Payload { get; set; }
    }

    [AoContract((int)N3MessageType.ToggleCloak)]
    public sealed class ToggleCloakMessage : N3Message
    {
        public ToggleCloakMessage() { N3MessageType = N3MessageType.ToggleCloak; }

        [AoMember(0)]
        public int WindowInstance { get; set; }
    }

    // Scene scripts use the playfield identity. A stop record has no name and
    // references the original script instance in the second word.
    [AoContract((int)N3MessageType.Script)]
    public sealed class ScriptMessage : N3Message
    {
        public ScriptMessage() { N3MessageType = N3MessageType.Script; }

        [AoMember(0)]
        public int ScriptId { get; set; }
        [AoMember(1)]
        public int PreviousId { get; set; }
        [AoMember(2)]
        public int Kind { get; set; }
        [AoMember(3, SerializeSize = ArraySizeType.Int16)]
        public string Script { get; set; } = string.Empty;
        [AoMember(4)]
        public int FirstTime { get; set; }
        [AoMember(5)]
        public int Lifetime { get; set; }
        [AoMember(6)]
        public int StartTime { get; set; }
        [AoMember(7, SerializeSize = ArraySizeType.Int16)]
        public string District { get; set; } = string.Empty;
        [AoMember(8)]
        public int X { get; set; }
        [AoMember(9)]
        public int Z { get; set; }
    }

    [AoContract((int)N3MessageType.CityControllerWindowClose)]
    public class CityControllerWindowCloseMessage : N3Message
    {
        public CityControllerWindowCloseMessage()
        {
            this.N3MessageType = N3MessageType.CityControllerWindowClose;
        }

        [AoMember(0)]
        public int WindowInstance { get; set; }
    }
}
