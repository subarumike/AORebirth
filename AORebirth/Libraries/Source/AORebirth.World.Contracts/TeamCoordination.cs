namespace AORebirth.World.Contracts
{
    using System;

    /// <summary>Elapsed-time coordination state for an established team, owned by one authority.</summary>
    public sealed class TeamCoordination(long nowMilliseconds, int level = TeamCoordination.MinimumLevel)
    {
        public const int MinimumLevel = 1;
        public const int MaximumLevel = 5;

        // Funcom documents several hours to level 5. One hour per step is the server's compatibility cadence.
        private const long StepMilliseconds = 60 * 60 * 1000;

        private long _stepStartedAt = nowMilliseconds;

        public int Level { get; private set; } = NormalizeLevel(level);

        public static int NormalizeLevel(int level) => Math.Clamp(level, MinimumLevel, MaximumLevel);

        public bool Advance(long nowMilliseconds)
        {
            if (Level == MaximumLevel || nowMilliseconds <= _stepStartedAt) return false;

            long steps = (nowMilliseconds - _stepStartedAt) / StepMilliseconds;
            if (steps == 0) return false;

            int increase = (int)Math.Min(steps, MaximumLevel - Level);
            Level += increase;
            _stepStartedAt += increase * StepMilliseconds;
            return true;
        }

        public void MemberLeft(long nowMilliseconds)
        {
            Advance(nowMilliseconds);
            Level = Math.Max(Level - 1, MinimumLevel);
            _stepStartedAt = Math.Max(_stepStartedAt, nowMilliseconds);
        }
    }
}
