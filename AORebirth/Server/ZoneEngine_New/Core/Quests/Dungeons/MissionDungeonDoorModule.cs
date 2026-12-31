namespace ZoneEngine_New.Core.Quests.Dungeons;

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

using AORebirth.Interfaces.Persistence.Missions;
using AORebirth.World.Collision;
using SmokeLounge.AOtomation.Messaging.GameData;

using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.Playfield;

public interface IMissionDungeonDoorModule
{
    IReadOnlyList<Door?> CreateDoors(QuestDungeonPlayfield playfield, IReadOnlyList<DungeonDoorPlacement> placements,
        MissionDungeonDoorBinding? binding);
}

public sealed record MissionDungeonDoorBinding(int OwnerId, string QuestId, long AssignedAtUtcTicks, int DungeonPlayfield, string FrozenJson);

internal sealed record MissionDungeonDoorSnapshot(int Version, string BindingSha256, string UnlockedDoors);

/// <summary>Builds the existing door entities and makes player unlocks durable for the accepted dungeon.</summary>
public sealed class MissionDungeonDoorModule(IMissionDao dao) : IMissionDungeonDoorModule
{
    public IReadOnlyList<Door?> CreateDoors(QuestDungeonPlayfield playfield, IReadOnlyList<DungeonDoorPlacement> placements,
        MissionDungeonDoorBinding? binding)
    {
        if (binding == null)
            return CreateInitialDoors(playfield, placements);
        if (binding.OwnerId <= 0 || binding.AssignedAtUtcTicks <= 0 || binding.DungeonPlayfield != playfield.Identity.Instance
            || !string.Equals(binding.QuestId, playfield.QuestId, StringComparison.Ordinal)
            || !QuestDungeonParameters.TryParse(binding.FrozenJson, out var parameters)
            || parameters.DungeonPlayfield != binding.DungeonPlayfield || parameters.Seed != playfield.Layout.Seed
            || parameters.Content != playfield.Layout.Content)
            throw new InvalidDataException("The accepted mission door binding does not match the dungeon.");

        var state = new DungeonState(dao, playfield, binding);
        Door?[] doors = CreateInitialDoors(playfield, placements, state.TryUnlock);
        state.Restore(doors, placements);
        return doors;
    }

    internal static Door?[] CreateInitialDoors(QuestDungeonPlayfield playfield, IReadOnlyList<DungeonDoorPlacement> placements,
        Func<Door, Player, BreakAndEnterResult>? tryUnlock = null)
    {
        DungeonDoorStyle? style = playfield.Layout.Doors;
        if (style == null)
            return new Door?[placements.Count];

        var templates = playfield.GetRequiredService<IItemTemplateCatalog>();
        var logger = playfield.GetRequiredService<IZoneLogger>();
        var doors = new Door?[placements.Count];
        for (int index = 0; index < placements.Count; index++)
        {
            DungeonDoorPlacement placement = placements[index];
            int templateId = placement.IsExit ? style.ExitTemplate : style.DoorTemplate;
            if (!templates.TryGet(templateId, out ItemTemplate? template) || template == null)
            {
                if (playfield.Layout.Content != null || playfield.Layout.Assignment != null)
                    throw new InvalidDataException("Accepted dungeon door template is unavailable: " + templateId);
                logger.Warn("Dungeon door template " + templateId + " is not in items.dat; door skipped");
                continue;
            }

            int flags = template.Stats.TryGetValue(CharacterStat.Flags, out int baseFlags) ? baseFlags : 0;
            flags &= ~(Door.OpenFlag | Door.LockedFlag);
            if (placement.IsExit)
                flags |= Door.OpenFlag;
            else
            {
                int seed = playfield.Layout.Seed;
                var roll = new Random(unchecked((seed * 397) ^ (index + 1)));
                if (AORebirth.DungeonGenerator.DungeonDoorLocks.IsLocked(seed, index, style.LockedChancePercent))
                    flags |= Door.LockedFlag;
                else if (roll.Next(100) < style.OpenChancePercent)
                    flags |= Door.OpenFlag;
            }

            doors[index] = new Door(new Identity { Type = IdentityType.Door, Instance = FirstDoorInstance + index },
                templateId, flags, (placement.Room << 16) | (placement.LinkedRoom & 0xFFFF),
                Math.Max(1, playfield.Quality), tryUnlock)
            {
                Playfield = playfield,
                Position = new AORebirth.Core.Vector.Vector3(placement.Position.X, placement.Position.Y, placement.Position.Z),
                Rotation = Door.Heading(placement.YawDegrees)
            };
        }
        return doors;
    }

    // Captured client identities start with the exit and then follow the original layout order.
    const int FirstDoorInstance = 0x10000001;

    sealed class DungeonState(IMissionDao dao, QuestDungeonPlayfield playfield, MissionDungeonDoorBinding binding)
    {
        readonly object _interactions = new();
        readonly MissionKeyData _key = new(binding.OwnerId, binding.QuestId);
        readonly string _flagKey = MissionDungeonDoorFlag.Key(binding.AssignedAtUtcTicks);
        Door?[] _doors = [];
        byte[] _initiallyLocked = [];
        string _bindingSha256 = string.Empty;
        bool _requiresReadback;
        bool _invalidSnapshot;

        public void Restore(Door?[] doors, IReadOnlyList<DungeonDoorPlacement> placements)
        {
            _doors = doors;
            _initiallyLocked = new byte[(doors.Length + 7) / 8];
            for (int index = 0; index < doors.Length; index++)
            {
                if (doors[index]?.IsLocked == true)
                    _initiallyLocked[index / 8] |= Mask(index);
            }
            _bindingSha256 = ComputeBindingHash(binding, playfield.Layout, placements, doors);
            byte[]? unlocked = ReadAuthoritative();
            if (unlocked == null)
                throw new InvalidDataException("The mission ended before its doors could be restored.");
            for (int index = 0; index < doors.Length; index++)
            {
                if (IsSet(unlocked, index))
                    doors[index]!.RestoreUnlocked();
            }
        }

        public BreakAndEnterResult TryUnlock(Door door, Player player)
        {
            lock (_interactions)
            {
                int index = door.Identity.Instance - FirstDoorInstance;
                if (_invalidSnapshot || (uint)index >= (uint)_doors.Length || !ReferenceEquals(door, _doors[index])
                    || !IsSet(_initiallyLocked, index) || !door.IsLocked || playfield.IsDisposed
                    || player.IsPersistenceQuarantined || !ReferenceEquals(door.Playfield, playfield) || !door.CanInteract(player))
                    return BreakAndEnterResult.Refused;
                if (_requiresReadback && !TryReconcile())
                    return BreakAndEnterResult.Refused;
                if (!door.IsLocked)
                    return BreakAndEnterResult.Refused;

                (byte[]? unlocked, bool changed) result;
                try
                {
                    result = dao.Execute(binding.OwnerId, tx => PersistUnlock(tx, index));
                }
                catch (MissionCommitOutcomeUnknownException exception)
                {
                    _requiresReadback = true;
                    LogFailure(exception);
                    TryReconcile();
                    return BreakAndEnterResult.Refused;
                }
                catch (Exception exception)
                {
                    _invalidSnapshot = exception is InvalidDataException;
                    _requiresReadback = exception.Data.Contains("MissionDao.RollbackFailure");
                    LogFailure(exception);
                    return BreakAndEnterResult.Refused;
                }

                if (result.unlocked == null || playfield.IsDisposed)
                    return BreakAndEnterResult.Refused;
                // The DAO has committed. Publish one successful action only for this transaction's own change.
                BreakAndEnterResult outcome = result.changed ? door.ApplyPlayerUnlock(player) : BreakAndEnterResult.Refused;
                ApplyAuthoritativeUnlocks(result.unlocked);
                return outcome;
            }
        }

        bool TryReconcile()
        {
            try
            {
                byte[]? unlocked = ReadAuthoritative();
                if (unlocked == null || playfield.IsDisposed)
                    return false;
                _requiresReadback = false;
                ApplyAuthoritativeUnlocks(unlocked);
                return true;
            }
            catch (Exception exception)
            {
                _invalidSnapshot = exception is InvalidDataException;
                LogFailure(exception);
                return false;
            }
        }

        byte[]? ReadAuthoritative()
            => dao.Execute(binding.OwnerId, tx => IsActiveAssignment(tx, DateTime.UtcNow.Ticks)
                ? Decode(tx.GetFlag(_key, _flagKey)) : null);

        (byte[]? unlocked, bool changed) PersistUnlock(IMissionDaoTransaction tx, int index)
        {
            long now = DateTime.UtcNow.Ticks;
            if (!IsActiveAssignment(tx, now))
                return (null, false);

            MissionFlagData? existing = tx.GetFlag(_key, _flagKey);
            byte[] unlocked = Decode(existing);
            if (IsSet(unlocked, index))
                return (unlocked, false);

            unlocked[index / 8] |= Mask(index);
            string value = JsonSerializer.Serialize(new MissionDungeonDoorSnapshot(
                MissionDungeonDoorFlag.Version, _bindingSha256, Convert.ToBase64String(unlocked)));
            // The existing missionflags Value column bounds its payload. A future larger layout fails closed.
            if (value.Length > 1024)
                throw new InvalidDataException("The mission door snapshot exceeds mission flag storage.");
            tx.SaveFlag(_key, new MissionFlagData
            {
                CharacterId = binding.OwnerId,
                QuestId = binding.QuestId,
                FlagKey = _flagKey,
                Value = value,
                Version = existing?.Version ?? 0,
                CreatedAtUtcTicks = existing?.CreatedAtUtcTicks ?? now,
                UpdatedAtUtcTicks = now
            });
            return (unlocked, true);
        }

        bool IsActiveAssignment(IMissionDaoTransaction tx, long now)
        {
            if (tx is not ICharacterQuestCompletionTransaction completion)
                throw new InvalidOperationException("The mission DAO cannot validate accepted quest ownership.");
            CharacterQuestCompletionSnapshotData? quest = completion.ReadCharacterQuest(binding.QuestId);
            return quest != null && quest.CharacterId == binding.OwnerId && quest.OwnerId == binding.OwnerId
                && quest.Source == (int)QuestSource.Generated && quest.OwnerType == (int)QuestOwnerType.Character
                && quest.State == (int)QuestState.Active && quest.AssignedAtUtcTicks == binding.AssignedAtUtcTicks
                && quest.ExpiresAtUtcTicks > now && string.Equals(quest.QuestId, binding.QuestId, StringComparison.Ordinal)
                && string.Equals(quest.AcgBuildingGeneratorJson, binding.FrozenJson, StringComparison.Ordinal);
        }

        byte[] Decode(MissionFlagData? flag)
        {
            var unlocked = new byte[_initiallyLocked.Length];
            if (flag == null)
                return unlocked;
            if (string.IsNullOrEmpty(flag.Value))
                throw new InvalidDataException("The mission door snapshot is empty.");

            MissionDungeonDoorSnapshot? snapshot;
            try
            {
                snapshot = JsonSerializer.Deserialize<MissionDungeonDoorSnapshot>(flag.Value);
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException("The mission door snapshot is unreadable.", exception);
            }
            if (snapshot == null || snapshot.Version != MissionDungeonDoorFlag.Version
                || !string.Equals(snapshot.BindingSha256, _bindingSha256, StringComparison.Ordinal)
                || snapshot.UnlockedDoors == null || !Convert.TryFromBase64String(snapshot.UnlockedDoors, unlocked, out int written)
                || written != unlocked.Length)
                throw new InvalidDataException("The mission door snapshot does not match the reconstructed layout.");

            for (int index = 0; index < unlocked.Length; index++)
            {
                if ((unlocked[index] & ~_initiallyLocked[index]) != 0)
                    throw new InvalidDataException("The mission door snapshot references an invalid lock.");
            }
            return unlocked;
        }

        void ApplyAuthoritativeUnlocks(byte[] unlocked)
        {
            for (int index = 0; index < _doors.Length; index++)
            {
                if (IsSet(unlocked, index) && _doors[index] is { IsLocked: true } door)
                    door.ApplyFlags(door.Flags & ~Door.LockedFlag);
            }
        }

        void LogFailure(Exception exception)
            => playfield.GetRequiredService<IZoneLogger>().Error(exception, "Failed mission door interaction for " + binding.QuestId);
    }

    static byte Mask(int index) => (byte)(1 << (index % 8));
    static bool IsSet(byte[] bits, int index) => (bits[index / 8] & Mask(index)) != 0;

    static string ComputeBindingHash(MissionDungeonDoorBinding binding, DungeonLayout layout,
        IReadOnlyList<DungeonDoorPlacement> placements, Door?[] doors)
    {
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        writer.Write(MissionDungeonDoorFlag.Version);
        writer.Write(binding.OwnerId);
        writer.Write(binding.QuestId);
        writer.Write(binding.AssignedAtUtcTicks);
        writer.Write(binding.DungeonPlayfield);
        writer.Write(binding.FrozenJson);
        writer.Write(layout.GeneratorPayload.Length);
        writer.Write(layout.GeneratorPayload);
        writer.Write(doors.Length);
        for (int index = 0; index < doors.Length; index++)
        {
            DungeonDoorPlacement placement = placements[index];
            writer.Write(placement.Room);
            writer.Write(placement.LinkedRoom);
            writer.Write(placement.Position.X);
            writer.Write(placement.Position.Y);
            writer.Write(placement.Position.Z);
            writer.Write(placement.YawDegrees);
            Door? door = doors[index];
            writer.Write(door != null);
            if (door == null)
                continue;
            writer.Write(door.Identity.Instance);
            writer.Write(door.TemplateId);
            writer.Write(door.Flags);
            writer.Write(door.LockDifficulty);
        }
        return Convert.ToHexStringLower(SHA256.HashData(data.GetBuffer().AsSpan(0, (int)data.Length)));
    }
}
