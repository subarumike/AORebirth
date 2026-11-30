namespace ZoneEngine_New.Core.Quests.Dungeons;

using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

using AORebirth.Interfaces.Persistence.Missions;

using ZoneEngine_New.Core.Logging;

public sealed record MissionContainerBinding(int OwnerId, string QuestId, long AssignedAtUtcTicks, string FrozenJson, int DungeonPlayfield);

public sealed record MissionChestLockSnapshot(
    [property: JsonRequired] int Version,
    [property: JsonRequired] int Difficulty,
    [property: JsonRequired] bool IsLocked)
{
    public const int CurrentVersion = 1;

    [JsonIgnore]
    public bool IsValid => Version == CurrentVersion && Difficulty > 0;
}

public enum MissionContainerTransition
{
    Applied,
    AlreadyApplied,
    Rejected,
    Uncertain
}

public interface IMissionContainerInteractionModule
{
    MissionContainerTransition TryUnlock(MissionContainerBinding binding, int index, MissionChestSnapshot expectedSnapshot);
    MissionContainerTransition TryTriggerTrap(MissionContainerBinding binding, int index, MissionChestSnapshot expectedSnapshot);
}

/// <summary>Updates one sealed chest row under the existing exact-assignment mission transaction.</summary>
public sealed class MissionContainerInteractionModule(IMissionDao dao, IZoneLogger logger) : IMissionContainerInteractionModule
{
    const int MaximumSnapshotLength = 1024;
    const string RollbackFailureKey = "MissionDao.RollbackFailure";

    enum Operation { Unlock, TriggerTrap }

    public MissionContainerTransition TryUnlock(MissionContainerBinding binding, int index, MissionChestSnapshot expectedSnapshot)
        => TryChange(binding, index, expectedSnapshot, Operation.Unlock, Guid.Empty);

    public MissionContainerTransition TryTriggerTrap(MissionContainerBinding binding, int index, MissionChestSnapshot expectedSnapshot)
        => TryChange(binding, index, expectedSnapshot, Operation.TriggerTrap, Guid.NewGuid());

    MissionContainerTransition TryChange(MissionContainerBinding binding, int index, MissionChestSnapshot expected,
        Operation operation, Guid triggerOperation)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(expected);
        if (binding.OwnerId <= 0 || binding.AssignedAtUtcTicks <= 0 || string.IsNullOrWhiteSpace(binding.QuestId)
            || index < 0 || expected.ContainerInstance <= 0
            || !QuestDungeonParameters.TryParse(binding.FrozenJson, out QuestDungeonParameters parameters)
            || parameters.DungeonPlayfield != binding.DungeonPlayfield)
            return MissionContainerTransition.Rejected;

        try
        {
            return dao.Execute(binding.OwnerId, tx => Change(tx, binding, index, expected, operation, triggerOperation, write: true));
        }
        catch (Exception exception) when (exception is MissionCommitOutcomeUnknownException || exception.Data.Contains(RollbackFailureKey))
        {
            logger.Error(exception, $"Uncertain mission chest interaction quest={binding.QuestId} chest={expected.ContainerInstance}");
            MissionContainerTransition observed = MissionContainerTransition.Uncertain;
            try
            {
                // The owner-locked read performs no mutations and can prove only this request's exact operation.
                return dao.Execute(binding.OwnerId, tx =>
                    observed = Change(tx, binding, index, expected, operation, triggerOperation, write: false));
            }
            catch (MissionCommitOutcomeUnknownException) when (operation == Operation.TriggerTrap
                && observed == MissionContainerTransition.Applied)
            {
                // The completed read already saw the durable marker. Its own commit has no data to lose.
                return observed;
            }
            catch (Exception readFailure)
            {
                logger.Error(readFailure, $"Mission chest interaction readback failed quest={binding.QuestId} chest={expected.ContainerInstance}");
                return MissionContainerTransition.Uncertain;
            }
        }
        catch (Exception exception)
        {
            logger.Error(exception, $"Mission chest interaction rejected quest={binding.QuestId} chest={expected.ContainerInstance}");
            return MissionContainerTransition.Rejected;
        }
    }

    static MissionContainerTransition Change(IMissionDaoTransaction tx, MissionContainerBinding binding, int index,
        MissionChestSnapshot expected, Operation operation, Guid triggerOperation, bool write)
    {
        if (tx is not ICharacterQuestCompletionTransaction completion)
            throw new InvalidOperationException("The mission DAO cannot validate accepted quest ownership.");
        var quest = completion.ReadCharacterQuest(binding.QuestId);
        long now = DateTime.UtcNow.Ticks;
        if (quest == null || tx.CharacterId != binding.OwnerId || quest.CharacterId != binding.OwnerId
            || quest.OwnerId != binding.OwnerId || quest.OwnerType != (int)QuestOwnerType.Character
            || quest.Source != (int)QuestSource.Generated || quest.State != (int)QuestState.Active
            || quest.AssignedAtUtcTicks != binding.AssignedAtUtcTicks || quest.ExpiresAtUtcTicks <= now
            || !string.Equals(quest.QuestId, binding.QuestId, StringComparison.Ordinal)
            || !string.Equals(quest.AcgBuildingGeneratorJson, binding.FrozenJson, StringComparison.Ordinal))
            return MissionContainerTransition.Rejected;

        var key = new MissionKeyData(binding.OwnerId, binding.QuestId);
        var seal = tx.GetFlag(key, MissionChestPopulationFlags.Seal(binding.AssignedAtUtcTicks));
        if (seal == null || !int.TryParse(seal.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int count) || index >= count)
            return MissionContainerTransition.Rejected;

        string flagKey = MissionChestPopulationFlags.Chest(binding.AssignedAtUtcTicks, index);
        var row = tx.GetFlag(key, flagKey);
        if (row == null || row.Version <= 0 || row.CharacterId != key.CharacterId || row.QuestId != key.QuestId || row.FlagKey != flagKey
            || string.IsNullOrEmpty(row.Value) || row.Value.Length > MaximumSnapshotLength)
            throw new InvalidDataException("The sealed mission chest snapshot is missing or invalid.");

        var document = JsonNode.Parse(row.Value) as JsonObject;
        var current = document?.Deserialize<MissionChestSnapshot>();
        if (current == null || !MatchesFrozenSnapshot(document!, expected, current))
            throw new InvalidDataException("The live mission chest does not match its sealed snapshot.");

        MissionContainerTransition transition = operation == Operation.Unlock
            ? PrepareUnlock(document!, expected.Lock, current.Lock, write)
            : PrepareTrigger(document!, expected.Trap, current.Trap, triggerOperation, write);
        if (transition != MissionContainerTransition.Applied || !write)
            return transition;

        string value = document!.ToJsonString();
        if (value.Length > MaximumSnapshotLength)
            throw new InvalidDataException("The mission chest interaction exceeds mission flag storage.");
        MissionFlagData update = row.Clone();
        update.Value = value;
        update.UpdatedAtUtcTicks = now;
        tx.SaveFlag(key, update);
        return MissionContainerTransition.Applied;
    }

    static bool MatchesFrozenSnapshot(JsonObject document, MissionChestSnapshot expected, MissionChestSnapshot current)
    {
        if (current.ContainerInstance != expected.ContainerInstance || current.Lock?.IsValid == false || current.Trap?.IsValid == false)
            return false;

        // Match the full metadata, accounting for only the two allowed one-way state transitions.
        var comparable = JsonSerializer.SerializeToNode(expected)!.AsObject();
        if (expected.Lock is { } expectedLock && current.Lock is { } currentLock)
            comparable[nameof(MissionChestSnapshot.Lock)] = JsonSerializer.SerializeToNode(expectedLock with { IsLocked = currentLock.IsLocked });
        if (expected.Trap is { } expectedTrap && current.Trap is { } currentTrap)
        {
            comparable[nameof(MissionChestSnapshot.Trap)] = JsonSerializer.SerializeToNode(expectedTrap with
            {
                Triggered = currentTrap.Triggered,
                TriggerOperation = currentTrap.TriggerOperation
            });
        }
        return JsonNode.DeepEquals(document, comparable);
    }

    static MissionContainerTransition PrepareUnlock(JsonObject document, MissionChestLockSnapshot? expected, MissionChestLockSnapshot? current, bool write)
    {
        if (expected?.IsValid != true || current == null)
            return MissionContainerTransition.Rejected;
        if (!current.IsLocked)
            return MissionContainerTransition.AlreadyApplied;
        if (!expected.IsLocked || !write)
            return MissionContainerTransition.Rejected;

        document[nameof(MissionChestSnapshot.Lock)] = JsonSerializer.SerializeToNode(current with { IsLocked = false });
        return MissionContainerTransition.Applied;
    }

    static MissionContainerTransition PrepareTrigger(JsonObject document, MissionChestTrapSnapshot? expected,
        MissionChestTrapSnapshot? current, Guid triggerOperation, bool write)
    {
        if (expected?.IsValid != true || current == null)
            return MissionContainerTransition.Rejected;
        if (current.Triggered)
            return !write && current.TriggerOperation == triggerOperation
                ? MissionContainerTransition.Applied : MissionContainerTransition.AlreadyApplied;
        if (expected.Triggered || !write)
            return MissionContainerTransition.Rejected;

        document[nameof(MissionChestSnapshot.Trap)] = JsonSerializer.SerializeToNode(current with
        {
            Triggered = true,
            TriggerOperation = current.Version == MissionChestTrapSnapshot.CurrentVersion ? triggerOperation : null
        });
        return MissionContainerTransition.Applied;
    }
}
