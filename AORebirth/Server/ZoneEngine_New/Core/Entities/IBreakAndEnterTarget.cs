namespace ZoneEngine_New.Core.Entities
{
    using System;
    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    /// <summary>
    /// Something a Break and Enter item (CanFlags.BreakAndEnter, e.g. Lock Pick 95577) can open: doors and chests now,
    /// traps later. The client consults the lock difficulty, then sends GenericCmd UseItemOnItem with the item's
    /// inventory slot and the target. Retail chest updates need not expose the server threshold in their stat array.
    /// </summary>
    public interface IBreakAndEnterTarget
    {
        Identity Identity { get; }

        bool IsLocked { get; }

        /// <summary>Server-side target difficulty. Individual spawn protocols determine which stats they publish.</summary>
        int LockDifficulty { get; }

        /// <summary>
        /// A pick attempt by <paramref name="player"/> with a lock pick rating of <paramref name="pickRating"/>:
        /// <see cref="BreakAndEnterResult.Refused"/> when the target is not locked or out of reach, otherwise the pick
        /// succeeds (and unlocks) once the rating reaches <see cref="LockDifficulty"/> or fails.
        /// </summary>
        BreakAndEnterResult TryBreakAndEnter(Player player, int pickRating);

        BreakAndEnterResult TryBreakAndEnter(Player player, int pickRating, Action acknowledge)
            => TryBreakAndEnter(player, pickRating);
    }

    public enum BreakAndEnterResult
    {
        Refused,
        Failed,
        Unlocked,
        Acknowledged,
    }

    /// <summary>
    /// The action result the client applies to a lockable target (ActionIIR_t, Gamecode.dll 0x1009ee72 -> the target's
    /// result handler 0x10087d40): code 0x64 clears its Locked flag (0x40) and opens it for the acting character,
    /// 0x65 shows "Lockpicking failed".
    /// </summary>
    public static class BreakAndEnterActions
    {
        public const int Unlocked = 0x64;

        public const int Failed = 0x65;

        /// <summary>Retail ActionIIR clears the lock bit without implicitly opening the container.</summary>
        public const int LockCleared = 0x73;

        /// <summary>
        /// A failed pick: 0x65 to the picker alone ("Lockpicking failed"; every observer would show it otherwise).
        /// </summary>
        public static void SendFailed(IBreakAndEnterTarget target, Player player)
            => player.Session?.Send(Result(target.Identity, player.Identity, Failed));

        public static ActionMessage Result(Identity target, Identity actor, int code) => new()
        {
            Identity = target,
            Unknown = 0,
            ActionCode = 1,
            ActionIdentity = code,
            Target = actor
        };
    }
}
