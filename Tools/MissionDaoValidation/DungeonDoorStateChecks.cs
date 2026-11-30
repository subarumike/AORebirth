namespace AORebirth.Tools.MissionDaoValidation
{
    using System;
    using System.Diagnostics;
    using System.Globalization;
    using System.Linq;
    using System.Text.Json;
    using System.Threading.Tasks;
    using AORebirth.Database.Domain.Missions;
    using AORebirth.Database.Domain.Quests;
    using AORebirth.Interfaces.Persistence.Missions;
    using MySqlConnector;

    internal static partial class Program
    {
        private const string DoorBinding = "9d45c6aa9136186614a88f68eb9bfe3ff63b356701f35357f373da5dbbe3b848f";
        private const long DoorInteractionTicks = 2000;

        private static void ValidateDungeonDoorState(MySqlMissionDao dao, string connectionString)
        {
            int startingChecks = checks;
            var quests = new MySqlCharacterQuestDao(() => new MySqlConnection(connectionString));
            const string quest = "door.persist";
            SeedCompletionQuest(quests, quest);
            Require(ReadDoorFlag(dao, quest) == null, "door-new-assignment-has-no-overrides");
            Require(!CommitDoorUnlock(dao, quest, 0, owner: 102), "door-different-owner-rejected");
            Require(!CommitDoorUnlock(dao, quest, 0, assigned: CompletionAssigned + 1), "door-different-assignment-rejected");
            Require(!CommitDoorUnlock(dao, quest, 0, frozenJson: "{}"), "door-different-frozen-dungeon-rejected");
            Require(!CommitDoorUnlock(dao, quest, 0, now: 3000), "door-expired-assignment-rejected");
            Require(ReadDoorFlag(dao, quest) == null, "door-invalid-transitions-write-no-override");

            const string rollbackQuest = "door.rollback";
            SeedCompletionQuest(quests, rollbackQuest);
            Expect<ExpectedRollbackException>(() => dao.Execute<bool>(CompletionOwner, tx =>
            {
                StoreDoorSnapshot(tx, rollbackQuest, CompletionAssigned, DoorInteractionTicks, null, new byte[] { 1 });
                throw new ExpectedRollbackException();
            }), "door-failed-transaction-before-commit");
            Require(ReadDoorFlag(dao, rollbackQuest) == null, "door-failed-transaction-left-no-override");

            MeasureDoorTransactions(connectionString, quest);
            Require(!CommitDoorUnlock(dao, quest, 0), "door-repeat-request-does-not-write");
            MissionFlagData restored = ReadDoorFlag(new MySqlMissionDao(() => Open(connectionString)), quest);
            Require(restored.Version == 8 && ReadDoorSnapshot(restored)[0] == byte.MaxValue,
                "door-new-dao-reloads-all-eight-committed-overrides");

            const string concurrentQuest = "door.concurrent";
            SeedCompletionQuest(quests, concurrentQuest);
            var sameDoor = new bool[2];
            Parallel.For(0, sameDoor.Length, index => sameDoor[index] = CommitDoorUnlock(dao, concurrentQuest, 0));
            Require(sameDoor.Count(applied => applied) == 1 && ReadDoorFlag(dao, concurrentQuest).Version == 1,
                "door-concurrent-duplicate-has-one-commit");
            var differentDoors = new bool[2];
            Parallel.For(0, differentDoors.Length,
                index => differentDoors[index] = CommitDoorUnlock(dao, concurrentQuest, index + 1));
            MissionFlagData concurrent = ReadDoorFlag(dao, concurrentQuest);
            Require(differentDoors.All(applied => applied) && concurrent.Version == 3 && ReadDoorSnapshot(concurrent)[0] == 7,
                "door-concurrent-distinct-unlocks-retain-every-override");

            foreach (string point in new[] { "commit-before", "commit-after" })
            {
                string uncertainQuest = "door." + point;
                SeedCompletionQuest(quests, uncertainQuest);
                var transport = new FaultConnection(connectionString) { FailurePoint = point };
                Expect<MissionCommitOutcomeUnknownException>(() =>
                    CommitDoorUnlock(new MySqlMissionDao(() => transport), uncertainQuest, 0), "door-" + point + "-outcome-unknown");
                MissionFlagData authoritative = ReadDoorFlag(dao, uncertainQuest);
                bool didCommit = point == "commit-after";
                Require(didCommit ? authoritative != null && ReadDoorSnapshot(authoritative)[0] == 1 : authoritative == null,
                    "door-" + point + "-authoritative-reread");
                Require(CommitDoorUnlock(dao, uncertainQuest, 0) == !didCommit && ReadDoorFlag(dao, uncertainQuest).Version == 1,
                    "door-" + point + "-retry-is-idempotent");
            }

            ValidateDoorCleanup(dao, quests, connectionString);
            Console.WriteLine("MISSION_DOOR_DAO_CHECKS=" + (checks - startingChecks).ToString(CultureInfo.InvariantCulture));
        }

        private static void MeasureDoorTransactions(string connectionString, string quest)
        {
            var writeMilliseconds = new double[8];
            var writeBytes = new long[writeMilliseconds.Length];
            for (int door = 0; door < writeMilliseconds.Length; door++)
            {
                var connection = new FaultConnection(connectionString);
                var measured = new MySqlMissionDao(() => connection);
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                long started = Stopwatch.GetTimestamp();
                bool changed = CommitDoorUnlock(measured, quest, door);
                writeMilliseconds[door] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                writeBytes[door] = GC.GetAllocatedBytesForCurrentThread() - allocated;
                Require(changed && connection.CommandCount == 4, "door-transaction-locks-reads-and-writes-once-" + door);
            }

            var readConnection = new FaultConnection(connectionString);
            var readingDao = new MySqlMissionDao(() => readConnection);
            long readAllocated = GC.GetAllocatedBytesForCurrentThread();
            long readStarted = Stopwatch.GetTimestamp();
            MissionFlagData snapshot = readingDao.Execute(CompletionOwner, tx =>
            {
                var current = ((ICharacterQuestCompletionTransaction)tx).ReadCharacterQuest(quest);
                return tx.GetFlag(new MissionKeyData(current.CharacterId, current.QuestId),
                    MissionDungeonDoorFlag.Key(current.AssignedAtUtcTicks));
            });
            byte[] bits = ReadDoorSnapshot(snapshot);
            double readMilliseconds = Stopwatch.GetElapsedTime(readStarted).TotalMilliseconds;
            long readBytes = GC.GetAllocatedBytesForCurrentThread() - readAllocated;
            Require(bits[0] == byte.MaxValue && readConnection.CommandCount == 3,
                "door-restore-exact-assignment-and-snapshot-with-one-transaction");
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "MISSION_DOOR_DAO_MEASUREMENTS samples={0} unlockMeanMs={1:F3} unlockMaxMs={2:F3} unlockMeanThreadBytes={3:F0} unlockSqlCommands=4 restoreMs={4:F3} restoreThreadBytes={5} restoreSqlCommands=3",
                writeMilliseconds.Length, writeMilliseconds.Average(), writeMilliseconds.Max(), writeBytes.Average(),
                readMilliseconds, readBytes));
        }

        private static void ValidateDoorCleanup(MySqlMissionDao dao, MySqlCharacterQuestDao quests, string connectionString)
        {
            const string completed = "door.cleanup.complete";
            const string abandoned = "door.cleanup.abandon";
            const string expired = "door.cleanup.expire";
            foreach (string quest in new[] { completed, abandoned, expired })
            {
                SeedCompletionQuest(quests, quest);
                Require(CommitDoorUnlock(dao, quest, 0), "door-override-committed-before-" + quest);
            }

            const int chestContainer = 955000;
            const int chestItem = 955001;
            Require(InitializeChests(dao, ChestRequest(completed, chestContainer, chestItem)),
                "door-cleanup-mission-also-owns-an-existing-chest");
            quests.CloseCharacterQuests(completed, 2, 2100);
            quests.CloseCharacterQuests(abandoned, 5, 2100);
            quests.CloseCharacterQuests(expired, 4, 3000);
            Require(!CommitDoorUnlock(dao, completed, 1) && !CommitDoorUnlock(dao, abandoned, 1)
                && !CommitDoorUnlock(dao, expired, 1, now: 3000), "door-terminal-assignments-refuse-further-unlocks");

            dao.Execute(102, tx =>
            {
                StoreDoorSnapshot(tx, completed, CompletionAssigned, DoorInteractionTicks, null, new byte[] { 1 });
                return true;
            });
            quests.PurgeEndedGeneratedQuests(4000, 50);
            foreach (string quest in new[] { completed, abandoned, expired })
                Require(quests.LoadGenerated(quest) == null && ReadDoorFlag(dao, quest) == null, "door-retention-purged-" + quest);
            Require(Scalar(connectionString, "SELECT COUNT(*) FROM item_instances WHERE InstanceId=955001") == 0
                && dao.Execute(CompletionOwner, tx => tx.GetFlag(new MissionKeyData(CompletionOwner, completed),
                    MissionChestPopulationFlags.Seal(CompletionAssigned))) == null,
                "door-cleanup-retains-existing-chest-cleanup-behavior");
            Require(ReadDoorFlag(dao, completed, owner: 102) != null, "door-cleanup-is-owner-scoped");
        }

        // Exercise the real existing transaction scope and SQL while the runtime owns gameplay and snapshot binding.
        private static bool CommitDoorUnlock(IMissionDao dao, string quest, int door, int owner = CompletionOwner,
            long assigned = CompletionAssigned, long now = DoorInteractionTicks, string frozenJson = CompletionBinding)
            => dao.Execute(owner, tx =>
            {
                CharacterQuestCompletionSnapshotData current = ((ICharacterQuestCompletionTransaction)tx).ReadCharacterQuest(quest);
                if (current == null || current.CharacterId != owner || current.OwnerId != owner || current.OwnerType != 0
                    || current.Source != 1 || current.State != 1 || current.ExpiresAtUtcTicks <= now
                    || current.AssignedAtUtcTicks != assigned || current.AcgBuildingGeneratorJson != frozenJson)
                    return false;

                MissionFlagData previous = tx.GetFlag(new MissionKeyData(owner, quest), MissionDungeonDoorFlag.Key(assigned));
                byte[] unlocked = previous == null ? new byte[1] : ReadDoorSnapshot(previous);
                int mask = 1 << door;
                if ((unlocked[0] & mask) != 0)
                    return false;
                unlocked[0] |= (byte)mask;
                StoreDoorSnapshot(tx, quest, assigned, now, previous, unlocked);
                return true;
            });

        private static MissionFlagData ReadDoorFlag(IMissionDao dao, string quest, int owner = CompletionOwner)
            => dao.Execute(owner, tx => tx.GetFlag(new MissionKeyData(owner, quest), MissionDungeonDoorFlag.Key(CompletionAssigned)));

        private static byte[] ReadDoorSnapshot(MissionFlagData flag)
        {
            var snapshot = JsonSerializer.Deserialize<DoorTestSnapshot>(flag.Value);
            if (snapshot.Version != MissionDungeonDoorFlag.Version || snapshot.BindingSha256 != DoorBinding || snapshot.UnlockedDoors.Length != 1)
                throw new InvalidOperationException("Unexpected durable door test snapshot.");
            return snapshot.UnlockedDoors;
        }

        private static void StoreDoorSnapshot(IMissionDaoTransaction tx, string quest, long assigned, long now,
            MissionFlagData previous, byte[] unlocked)
        {
            var key = new MissionKeyData(tx.CharacterId, quest);
            var flag = previous ?? new MissionFlagData
            {
                CharacterId = key.CharacterId, QuestId = key.QuestId, FlagKey = MissionDungeonDoorFlag.Key(assigned),
                CreatedAtUtcTicks = now
            };
            flag.UpdatedAtUtcTicks = now;
            flag.Value = JsonSerializer.Serialize(new DoorTestSnapshot
            {
                Version = MissionDungeonDoorFlag.Version, BindingSha256 = DoorBinding, UnlockedDoors = unlocked
            });
            tx.SaveFlag(key, flag);
        }

        private sealed class DoorTestSnapshot
        {
            public DoorTestSnapshot() { }

            public int Version { get; set; }
            public string BindingSha256 { get; set; }
            public byte[] UnlockedDoors { get; set; }
        }
    }
}
