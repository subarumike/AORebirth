namespace AORebirth.Interfaces.Persistence.World
{
    /// <summary>A kill observation for one exact authored assignment, qualified by the quest service.</summary>
    public sealed class WorldQuestKillCredit
    {
        public WorldQuestKillCredit(int characterId, string questId, long assignedAtUtcTicks, long observedAtUtcTicks,
            long expiresAtUtcTicks, int requiredCount, bool completion)
        {
            CharacterId = characterId;
            QuestId = questId;
            AssignedAtUtcTicks = assignedAtUtcTicks;
            ObservedAtUtcTicks = observedAtUtcTicks;
            ExpiresAtUtcTicks = expiresAtUtcTicks;
            RequiredCount = requiredCount;
            Completion = completion;
        }

        public int CharacterId { get; }
        public string QuestId { get; }
        public long AssignedAtUtcTicks { get; }
        public long ObservedAtUtcTicks { get; }
        public long ExpiresAtUtcTicks { get; }
        public int RequiredCount { get; }
        public bool Completion { get; }
    }

    /// <summary>The committed progress of the exact assignment, for publication to a current actor.</summary>
    public sealed class WorldQuestKillProgress
    {
        public WorldQuestKillProgress(int characterId, string questId, long assignedAtUtcTicks, int progress)
        {
            CharacterId = characterId;
            QuestId = questId;
            AssignedAtUtcTicks = assignedAtUtcTicks;
            Progress = progress;
        }

        public int CharacterId { get; }
        public string QuestId { get; }
        public long AssignedAtUtcTicks { get; }
        public int Progress { get; }
    }
}
