namespace ZoneEngine_New.Core.Quests.Dungeons;

/// <summary>Configures new mission dungeons and reconstructs accepted layouts through the existing procedural generator.</summary>
public interface IMissionDungeonGenerator
{
    bool IsAvailable { get; }

    bool ConfigureNewDungeon(QuestDungeonParameters parameters, bool team);

    bool TryGenerate(QuestDungeonParameters parameters, out DungeonLayout layout);

    DungeonFindItemPolicy? FindItemPolicy { get; }
    DungeonFindItemPolicy? ReturnItemPolicy { get; }
    DungeonRepairMachinePolicy? RepairMachinePolicy { get; }
    DungeonNpcObjectivePolicy? NpcObjectivePolicy { get; }
    MissionChestPolicy? ChestPolicy { get; }
}
