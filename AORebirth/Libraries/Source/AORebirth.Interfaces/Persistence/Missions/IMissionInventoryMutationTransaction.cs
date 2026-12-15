namespace AORebirth.Interfaces.Persistence.Missions
{
    using System.Collections.Generic;

    /// <summary>The parked offer no longer matches this owner. Do not save an in-memory refund.</summary>
    public sealed class MissionOfferConflictException : System.InvalidOperationException
    {
        public MissionOfferConflictException(System.Exception inner) : base("Parked NPC offer changed.", inner) { }
    }

    /// <summary>
    /// Optional capability on the existing, owner-locked mission transaction. It does not
    /// commit independently: item rows, mission state, objectives and rewards succeed together.
    /// Inputs are trusted server plans, never packet-owned row identities.
    /// </summary>
    public interface IMissionInventoryMutationTransaction
    {
        void ApplyInventoryMutation(
            IReadOnlyList<MissionItemInstanceData> grants,
            IReadOnlyList<MissionItemInstanceData> consumed);

        /// <summary>Retires the exact owner-bound row parked for an active NPC trade.</summary>
        void RetireNpcTradeOffer(MissionItemInstanceData offered);
    }
}
