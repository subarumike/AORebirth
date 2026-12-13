#if MISSION_CHEST_CONNECTED_TESTS
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using AORebirth.Database.Domain.Characters;
using AORebirth.Interfaces.Persistence.Characters;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;

/// <summary>Actual-combat projections through the real DAO and owned process-loss boundaries.</summary>
static class FactionPersistenceSmoke
{
    const string ConnectionVariable = "AO_REBIRTH_FACTION_DISPOSABLE_CONNECTION";
    const string ParentVariable = "AO_REBIRTH_FACTION_DISPOSABLE_PARENT";

    public static int Consume(int owner)
    {
        var parent = Process.GetProcessById(int.Parse(Environment.GetEnvironmentVariable(ParentVariable)!));
        if (parent.HasExited || owner < 8800 || owner > 8802)
            throw new FixtureFailure("faction-worker-owner");
        var settings = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(ConnectionVariable)!);
        if (settings.Server != "127.0.0.1" || settings.Port == 0 || settings.Database != DisposableSchemaDatabase.DatabaseName)
            throw new FixtureFailure("faction-worker-not-disposable");
        var dao = new MySqlCharacterPersistenceDao(() => new MySqlConnection(settings.ConnectionString));
        for (int read = 0; read < 4; read++)
        {
            var pending = dao.LoadPendingWorldKillXp(owner);
            if (pending.Count == 0)
                return 0;
            foreach (var grant in pending)
                if (grant.Progression == null || !dao.TryApplyWorldKillXp(grant, grant.Progression, () => true))
                    throw new FixtureFailure("faction-worker-projected-head");
        }
        throw new FixtureFailure("faction-worker-read-bound");
    }

    public static void Validate(DisposableSchemaDatabase fixture, MySqlConnection connection, string evidence)
    {
        string repository = ConnectedAcceptanceSmoke.RepositoryRoot();
        string tables = Path.Combine(repository,"AORebirth/Libraries/Source/AORebirth.Database/SqlTables");
        foreach (string file in new[] {"characters.sql","stats.sql","charactersperks.sql","characterresearch.sql","organizations.sql","login.sql"})
            FixtureSql.Execute(connection, File.ReadAllText(Path.Combine(tables,file)));
        FixtureSql.Execute(connection,File.ReadAllText(Path.Combine(repository,
            "AORebirth/Libraries/Source/AORebirth.Database/Migrations/20261116_pork_meta.sql")));
        // Reuse the existing queue definition, without executing unrelated index maintenance.
        string migration = File.ReadAllText(Path.Combine(repository,
            "AORebirth/Libraries/Source/AORebirth.Database/Migrations/20261208_world_spawn_kill_xp.sql"));
        FixtureSql.Execute(connection,migration.Split("DROP PROCEDURE",2,StringSplitOptions.None)[0]);
        var dao = new MySqlCharacterPersistenceDao(fixture.Open);
        foreach (int side in new[] {0,1,2})
        {
            Console.WriteLine($"FACTION_PERSISTENCE_PHASE=SEED SIDE={side}");
            byte[] bytes = File.ReadAllBytes(Path.Combine(evidence,$"faction-journey-{side}.json"));
            Journey journey = JsonSerializer.Deserialize<Journey>(bytes)!;
            Require(journey.Version == 1 && journey.Side == side && journey.Mutations.Length is > 1 and < 64
                && journey.PolicySha256.Length == 64 && journey.Provenance.StartsWith("Actual NPC damage/death"),"faction-combat-input");
            int owner = 8800+side;
            FixtureSql.Execute(connection,$"INSERT INTO characters (Id,Username,Name,FirstName,LastName,Playfield,X,Y,Z,HeadingX,HeadingY,HeadingZ,HeadingW) VALUES ({owner},'faction{side}','Faction{side}','','',4872,1,2,3,0,0,0,1)");
            dao.SaveStats(owner,journey.Initial);
            var operations = new List<Guid>();
            foreach (WorldKillXpMutation mutation in journey.Mutations)
            {
                var id = Guid.NewGuid();
                operations.Add(id);
                dao.EnqueueWorldKillXp(id,[new(owner,[],mutation)]);
            }
            WorldKillXpPending first = dao.LoadPendingWorldKillXp(owner)[0];
            Console.WriteLine($"FACTION_PERSISTENCE_PHASE=RECOVER SIDE={side} QUEUED={journey.Mutations.Length}");
            if (side == 2)
                foreach (WorldKillXpBoundary boundary in new[] {WorldKillXpBoundary.PendingRead,
                    WorldKillXpBoundary.ProgressionConsume,WorldKillXpBoundary.ProgressionCommitReply})
                {
                    using var fence = new WorldKillXpSqlFence(fixture,boundary);
                    fence.ArmRecoveryOfCommittedAwards(owner);
                    using var worker = Worker(fixture,owner,fence.ConnectionFor(fixture));
                    fence.WaitForBoundary();
                    int expected = boundary == WorldKillXpBoundary.ProgressionCommitReply ? 5 : 0;
                    Require(Standing(dao,owner,journey.Counter)==expected,"faction-crash-boundary-standing");
                    worker.Kill(entireProcessTree:true);
                    Require(worker.WaitForExit(10000),"faction-owned-worker-abort");
                    Console.WriteLine($"FACTION_PROCESS_LOSS=PASS BOUNDARY={boundary} STANDING={expected} CHILD_PID={worker.Id}");
                }
            using (var worker = Worker(fixture,owner,fixture.ConnectionString))
            {
                Require(worker.WaitForExit(30000) && worker.ExitCode == 0,"faction-recovery-worker");
            }
            Verify();
            Require(!dao.TryApplyWorldKillXp(first,first.Progression!,()=>true),"faction-consumed-award-rejected");
            using (var worker = Worker(fixture,owner,fixture.ConnectionString))
                Require(worker.WaitForExit(30000) && worker.ExitCode == 0,"faction-repeat-worker");
            Verify();
            Console.WriteLine($"FACTION_PERSISTENCE_PHASE=LOCATION SIDE={side}");
            var location = dao.LoadCharacter(owner);
            foreach (int playfield in new[] {4873,4872})
            {
                location.Playfield=playfield;
                dao.SaveLocation(location,0);
                Require(dao.LoadCharacter(owner).Playfield==playfield,"faction-location-roundtrip");
                Verify();
            }
            Console.WriteLine($"FACTION_MYSQL_JOURNEY=PASS SIDE={side} AWARDS={journey.Mutations.Length} FACTION={journey.FinalFaction} RESEARCH={journey.ResearchRemaining} INPUT_SHA256={Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()}");

            void Verify()
            {
                Require(dao.LoadPendingWorldKillXp(owner).Count==0,"faction-queue-drained");
                var expected = journey.Initial.ToDictionary(s=>s.StatId,s=>s.StatValue);
                foreach (var mutation in journey.Mutations)
                    foreach (var stat in mutation.Stats) expected[stat.StatId]=stat.StatValue;
                var actual = dao.LoadStats(owner).ToDictionary(s=>s.StatId,s=>s.StatValue);
                Require(expected.All(s=>actual.GetValueOrDefault(s.Key)==s.Value),"faction-exact-persisted-progression");
                Require(Standing(dao,owner,journey.Counter)==journey.FinalFaction
                    && Standing(dao,owner,(int)CharacterStat.SK)==journey.ExpectedSk,"faction-and-sk-exact");
                Require(dao.LoadResearch(owner).Single(r=>r.ResearchId==journey.ResearchId).RemainingXp==journey.ResearchRemaining,
                    "faction-earned-research-exact");
            }
        }
        Console.WriteLine("FACTION_PERSISTENCE=PASS PROCESS_LOSS_BOUNDARIES=3 REPLAY=IDEMPOTENT SIGNED_STATS=EXACT RESEARCH=EXACT LOCATION_ROUNDTRIP=PASS PRODUCTION_CONTACT=NO");
    }

    static int Standing(MySqlCharacterPersistenceDao dao,int owner,int stat)
        => dao.LoadStats(owner).FirstOrDefault(s=>s.StatId==stat)?.StatValue ?? 0;

    static OwnedWorker Worker(DisposableSchemaDatabase fixture,int owner,string connection)
    {
        var info = new ProcessStartInfo("dotnet") {UseShellExecute=false,CreateNoWindow=true};
        info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        info.ArgumentList.Add("--consume-faction-pending");
        info.ArgumentList.Add(owner.ToString(System.Globalization.CultureInfo.InvariantCulture));
        info.Environment[ConnectionVariable]=connection;
        info.Environment[ParentVariable]=Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new OwnedWorker(Process.Start(info) ?? throw new FixtureFailure("faction-worker-start"));
    }
    sealed class OwnedWorker(Process process) : IDisposable
    {
        public int Id => process.Id;
        public int ExitCode => process.ExitCode;
        public bool WaitForExit(int milliseconds) => process.WaitForExit(milliseconds);
        public void Kill(bool entireProcessTree) => process.Kill(entireProcessTree);
        public void Dispose()
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree:true);
                process.WaitForExit(10000);
            }
            process.Dispose();
        }
    }
    static void Require(bool condition,string failure) {if (!condition) throw new FixtureFailure(failure);}
    sealed record Journey(int Version,int Side,int Counter,string Npc,int Level,string PolicySha256,
        CharacterStatData[] Initial,WorldKillXpMutation[] Mutations,int ResearchId,int ResearchRemaining,
        int FinalFaction,int ExpectedSk,string Provenance);
}
#endif
