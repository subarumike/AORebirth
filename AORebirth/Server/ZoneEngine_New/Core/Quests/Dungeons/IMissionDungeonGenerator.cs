namespace ZoneEngine_New.Core.Quests.Dungeons;

/// <summary>Configures new mission dungeons and reconstructs accepted layouts through the existing procedural generator.</summary>
public interface IMissionDungeonGenerator
{
    bool IsAvailable { get; }

    bool IsAssignedEntrance(uint instance) => false;

    TeamMissionOffer? PlanAssignment(TeamMissionOffer offer, int pullerLevel, int roll) => null;

    DungeonLayout? GenerateAssigned(TeamMissionOffer offer, int playfield, int seed, int pullerLevel = 0) => null;

    bool ConfigureNewDungeon(QuestDungeonParameters parameters, bool team);

    bool TryGenerate(QuestDungeonParameters parameters, out DungeonLayout layout);

    DungeonFindItemPolicy? FindItemPolicy { get; }
    DungeonFindItemPolicy? ReturnItemPolicy { get; }
    DungeonRepairMachinePolicy? RepairMachinePolicy { get; }
    DungeonNpcObjectivePolicy? NpcObjectivePolicy { get; }
    MissionChestPolicy? ChestPolicy { get; }
}
