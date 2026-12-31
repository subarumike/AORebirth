#nullable enable

namespace AORebirth.Interfaces.Persistence.Characters
{
    /// <summary>Read-only character projection for account inspection. Level and profession default to zero.</summary>
    public sealed class AccountCharacter
    {
        public int Id { get; private set; }
        public string Name { get; private set; } = string.Empty;
        public int Level { get; private set; }
        public int Profession { get; private set; }
        public int PlayfieldId { get; private set; }
        private long OnlineState { get; set; }

        public bool Online => OnlineState != 0;
    }
}
