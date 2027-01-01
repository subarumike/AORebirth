namespace ZoneEngine_New.Tests;

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Characters;
using AORebirth.Database.Domain.Missions;
using AORebirth.Tools.CharacterDaoValidation;
using AORebirth.World.Contracts;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MySqlConnector;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Quests.Dungeons;
using Bounds = ZoneEngine.Core.Missions.GeneratedMissionIdentitySpace;

[TestClass]
[DoNotParallelize]
public sealed class DungeonIdentityAllocationTests
{
    const int First = Bounds.MinimumLivePlayfield2;
    const int Last = Bounds.MaximumLivePlayfield2;
    const int ProductionLease = 2_128_876_528;
    const int Samples = 10_000;
    static DisposableMySql? database;
    static string connection = "";

    [ClassInitialize]
    public static void Start(TestContext context)
    {
        if (Environment.GetEnvironmentVariable("AO_REBIRTH_ALLOW_DISPOSABLE_MISSION_VALIDATION") != "1")
            Assert.Inconclusive("Requires opt-in disposable mission MySQL.");
        database = DisposableMySql.Create();
        connection = new MySqlConnectionStringBuilder(database.ApplicationConnectionString)
            { SslMode = MySqlSslMode.Required, Pooling = true }.ConnectionString;
        WaitForDatabase();
        string root = Path.Combine(GameDataPaths.ResolveRuntimeRoot(), "..", "AORebirth", "Libraries", "Source", "AORebirth.Database");
        foreach (string table in new[] { "characters", "generatedquests", "characterquests", "questdungeonkeys", "item_instance_id_sequence" })
            Execute(File.ReadAllText(Path.Combine(root, "SqlTables", table + ".sql")));
        Execute(File.ReadAllText(Path.Combine(root, "Migrations", "20260908_generated_mission_state.sql")));
    }

    [ClassCleanup(ClassCleanupBehavior.EndOfClass)]
    public static void Stop()
    {
        if (database == null) return;
        try { ClearFixturePool(); }
        finally { database.Dispose(); }
    }

    static void ClearFixturePool()
    {
        using var db = new MySqlConnection(connection);
        MySqlConnection.ClearPool(db);
    }

    static void WaitForDatabase()
    {
        var deadline = DateTime.UtcNow.AddSeconds(90);
        while (true)
        {
            try { Execute("SELECT 1"); return; }
            catch (MySqlException) when (DateTime.UtcNow < deadline) { Thread.Sleep(500); }
        }
    }

    static int Execute(string sql)
    {
        using var db = new MySqlConnection(connection);
        db.Open();
        using var statement = new MySqlCommand(sql, db);
        return Convert.ToInt32(statement.ExecuteScalar());
    }

    static MySqlMissionDao Missions() => new(() => new MySqlConnection(connection));
    static int Next() => Execute("SELECT NextIdentity FROM generatedmissionsequences WHERE SequenceName='playfield'");
    static int ItemNext() => Execute("SELECT NextInstanceId FROM item_instance_id_sequence WHERE Id=1");

    [TestInitialize]
    public void ResetDisposableRows()
    {
        Execute($"""
            DELETE FROM generatedmissionbindings;
            DELETE FROM generatedmissionoffers;
            DELETE FROM generatedmissionbatches;
            DELETE FROM characters;
            DELETE FROM characterquests;
            DELETE FROM questdungeonkeys;
            DELETE FROM generatedquests;
            UPDATE generatedmissionsequences SET NextIdentity={First},MaximumIdentity={Last} WHERE SequenceName='playfield';
            UPDATE item_instance_id_sequence SET NextInstanceId={ProductionLease} WHERE Id=1;
            """);
    }

    [TestMethod]
    public void TenThousandDurableDungeonReservationsIgnoreHighItemLeases()
    {
        var inventory = new MySqlCharacterPersistenceDao(() => new MySqlConnection(connection));
        Assert.AreEqual(ProductionLease, inventory.LeaseItemInstanceIds(Samples));
        var missions = Missions();
        for (int i = 0; i < Samples; i++)
        {
            int oldCandidate = QuestDungeonIds.FirstPlayfield + ProductionLease + i;
            Assert.IsTrue(ProxyPlayfieldIds.IsProxy(oldCandidate));
            Assert.IsFalse(QuestDungeonIds.IsDungeonPlayfield(oldCandidate));
            Assert.IsFalse(QuestDungeonIds.TryCreate(ProductionLease + i, out _, out _));
            int serial = missions.ReserveIdentities("playfield", 1);
            Assert.AreEqual(First + i, serial);
            Assert.IsTrue(QuestDungeonIds.TryCreate(serial, out string quest, out int field));
            Assert.AreEqual(QuestDungeonIds.FirstPlayfield + serial, field);
            Assert.IsTrue(QuestDungeonIds.IsDungeonPlayfield(field));
            Assert.IsFalse(ProxyPlayfieldIds.IsProxy(field));
            Assert.IsFalse(RaidPlayfieldIds.TryGetResource(field, out _));
            Assert.IsTrue(QuestDungeonIds.TryGetQuestId(field, out string decoded));
            Assert.AreEqual(quest, decoded);
            Assert.IsTrue(QuestDungeonIds.TryGetPlayfield(quest, out int restored));
            Assert.AreEqual(field, restored);
        }
        Assert.AreEqual(First + Samples, Next());
        Assert.AreEqual(ProductionLease + Samples, ItemNext());
        Assert.AreEqual(ProductionLease + Samples, inventory.LeaseItemInstanceIds(Samples));
        Assert.AreEqual(First + Samples, missions.ReserveIdentities("playfield", 1));
        Assert.AreEqual(ProductionLease + 2 * Samples, ItemNext());
    }

    [TestMethod]
    public void PriorDungeonLookupPreservesBoundariesWithoutEnteringTheProxyRange()
    {
        const int lastDungeonSerial = ProxyPlayfieldIds.First - QuestDungeonIds.FirstPlayfield - 1;
        Assert.IsFalse(QuestDungeonIds.TryCreate(0, out _, out _));
        Assert.IsFalse(QuestDungeonIds.TryCreate(lastDungeonSerial + 1, out _, out _));
        Assert.IsFalse(QuestDungeonIds.TryCreate(int.MaxValue, out _, out _));
        foreach (int serial in new[] { 1, lastDungeonSerial })
        {
            string oldQuest = $"D{serial}";
            int expected = QuestDungeonIds.FirstPlayfield + serial;
            Assert.IsTrue(QuestDungeonIds.TryGetPlayfield(oldQuest, out int field));
            Assert.AreEqual(expected, field);
            Assert.IsTrue(QuestDungeonIds.TryGetQuestId(expected, out string restored));
            Assert.AreEqual(oldQuest, restored);
        }
        foreach (int reserved in new[] { 4364, RaidPlayfieldIds.Create(4337, 0), Bounds.LegacySharedPlayfield2,
            First, Last, ProxyPlayfieldIds.First, int.MaxValue })
            Assert.IsFalse(QuestDungeonIds.TryGetQuestId(reserved, out _));
    }

    [TestMethod]
    public void ExistingQuestBindingsAndSavedCharactersAreNeverReassigned()
    {
        const int field = QuestDungeonIds.FirstPlayfield + First;
        Execute($"""
            INSERT INTO generatedquests VALUES
                ('D{First}',0,1,JSON_OBJECT(),NULL,1,0,1),
                ('G1',1,1,JSON_OBJECT('TeamSelection',JSON_OBJECT('Dungeon',JSON_OBJECT('Playfield',{field + 1}))),NULL,1,0,1),
                ('D42',0,1,JSON_OBJECT(),JSON_OBJECT('DungeonPlayfield',{field + 2}),1,0,1);
            INSERT INTO characterquests VALUES (1,'D{First + 3}',1,1,0,1,1,1);
            INSERT INTO questdungeonkeys VALUES (1,'D{First + 6}',1);
            INSERT INTO characters (Id,Username,Name,FirstName,LastName,playfield,X,Y,Z,HeadingX,HeadingY,HeadingZ,HeadingW)
                VALUES (1,'fixture','Owner','','',{field + 4},0,0,0,0,0,0,1);
            INSERT INTO generatedmissionbatches VALUES (1,0,'batch',1,1,0,1,1,1,1,1,1,1,1,1,1,1,2,0,0);
            INSERT INTO generatedmissionoffers VALUES
                (1,'batch',0,1,1,1,1,1,1,1,0,0,0,1,1,1,1,0,0,1,1,1,1,'title','description',X'01',REPEAT('0',64),1,1,2,1);
            INSERT INTO generatedmissionbindings
                (OwnerId,OfferType,OfferInstance,QuestType,QuestInstance,TeamType,TeamInstance,KeyInstance,BundleId,BundleSha256,
                 BuildingType,BuildingInstance,LivePlayfield,ActivePlayfield,ObjectiveType,ObjectiveInstance,ObjectiveTemplateId,
                 ObjectiveInteraction,RequiredCount,State,AcceptedAtUtcTicks,ExpiresAtUtcTicks,UpdatedAtUtcTicks,Version)
                VALUES (1,1,1,1,1,1,1,1,'bundle',REPEAT('0',64),1,1,{field + 5},{field + 5},1,1,1,1,1,1,1,2,1,1);
            """);
        Assert.AreEqual(First + 7, Missions().ReserveIdentities("playfield", 1));
        Assert.AreEqual(First + 8, Next());
        Assert.AreEqual(3, Execute("SELECT COUNT(*) FROM generatedquests"));
        Assert.AreEqual(field + 4, Execute("SELECT playfield FROM characters WHERE Id=1"));
        Assert.AreEqual(ProductionLease, ItemNext());
    }

    [TestMethod]
    public void ExhaustionAndOutOfRangeSequenceRowsFailClosed()
    {
        void Reject(int next, int maximum)
        {
            Execute($"UPDATE generatedmissionsequences SET NextIdentity={next},MaximumIdentity={maximum} WHERE SequenceName='playfield'");
            Assert.ThrowsExactly<InvalidOperationException>(() => Missions().ReserveIdentities("playfield", 1));
            Assert.AreEqual(next, Next());
        }

        Reject(First - 1, Last);
        Reject(First, Last + 1);
        Reject(First, Last - 1);
        Reject(Last + 1, Last);
        Execute($"UPDATE generatedmissionsequences SET NextIdentity={Last},MaximumIdentity={Last} WHERE SequenceName='playfield'");
        Assert.AreEqual(Last, Missions().ReserveIdentities("playfield", 1));
        Assert.ThrowsExactly<InvalidOperationException>(() => Missions().ReserveIdentities("playfield", 1));
        Assert.AreEqual(Last + 1, Next());
        Assert.AreEqual(ProductionLease, ItemNext());
    }

    [TestMethod]
    public void FailedReservationRollsBackAndAnInterruptedCallerCannotRecycleItsCommit()
    {
        Execute($"ALTER TABLE generatedmissionsequences ADD CONSTRAINT reject_allocation CHECK (SequenceName<>'playfield' OR NextIdentity={First})");
        try { Assert.ThrowsExactly<MySqlException>(() => Missions().ReserveIdentities("playfield", 1)); }
        finally { Execute("ALTER TABLE generatedmissionsequences DROP CHECK reject_allocation"); }
        Assert.AreEqual(First, Next());
        Assert.AreEqual(First, Missions().ReserveIdentities("playfield", 1));
        // The caller disappears between reservation and publication. Only the durable lease survives.
        ClearFixturePool();
        database!.Restart();
        WaitForDatabase();
        Assert.AreEqual(First + 1, Missions().ReserveIdentities("playfield", 1));
        Assert.AreEqual(0, Execute("SELECT COUNT(*) FROM generatedquests"));
        Assert.AreEqual(0, Execute("SELECT COUNT(*) FROM characterquests"));
        Assert.AreEqual(ProductionLease, ItemNext());
    }

    [TestMethod]
    public async Task ConcurrentConnectionsAllocateDistinctIdentities()
    {
        const int workers = 4;
        const int count = 40;
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<int[]> Reserve()
        {
            var dao = Missions();
            await start.Task.ConfigureAwait(false);
            return Enumerable.Range(0, count).Select(_ => dao.ReserveIdentities("playfield", 1)).ToArray();
        }
        var batches = Enumerable.Range(0, workers).Select(_ => Reserve()).ToArray();
        start.SetResult();
        int[] all = (await Task.WhenAll(batches)).SelectMany(batch => batch).Order().ToArray();
        CollectionAssert.AreEqual(Enumerable.Range(First, workers * count).ToArray(), all);
        Assert.AreEqual(First + workers * count, Next());
    }
}
