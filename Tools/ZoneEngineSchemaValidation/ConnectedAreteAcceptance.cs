using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using AORebirth.Core.Encryption;
using AORebirth.Core.GameData;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

static partial class ConnectedAcceptanceSmoke
{
    sealed record PlayfieldWitness(string Name, uint MonsterData, short Level, float X, float Y, float Z,
        uint? Appearance, short? Scale, uint? HeadMesh, uint? MeshId, byte? MeshLayer);

    const int AretePlayfield = 6553;

    public static void ValidateArete(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        string gameDataRoot = GameDataPaths.ResolveRuntimeRoot();
        Require(Directory.Exists(gameDataRoot), "arete-fixture-gamedata-root-missing");
        string? gameDataOverride = GameDataPaths.ResolveOverrideRoot();
        if (gameDataOverride == null)
        {
            ValidateCanonicalArete(zoneBinary, loginBinary, worldBinary, fixture, connection, gameDataRoot);
            return;
        }
        Require(File.Exists(Path.Combine(gameDataOverride, "Playfields", "6553", "Spawns.json")),
            "arete-fixture-requires-explicit-spawn-override");
        string? witnessPath = Environment.GetEnvironmentVariable("AO_REBIRTH_CONNECTED_ARETE_WITNESS_PATH");
        if (witnessPath == null || !Path.IsPathFullyQualified(witnessPath) || !File.Exists(witnessPath))
            throw new FixtureFailure("arete-fixture-requires-local-witness");
        var witness = JsonSerializer.Deserialize<PlayfieldWitness>(File.ReadAllText(witnessPath));
        if (witness == null || string.IsNullOrWhiteSpace(witness.Name) || witness.MonsterData == 0 || witness.Level < 1
            || !float.IsFinite(witness.X) || !float.IsFinite(witness.Y) || !float.IsFinite(witness.Z)
            || (witness.MeshId == null) != (witness.MeshLayer == null))
            throw new FixtureFailure("arete-fixture-invalid-local-witness");
        bool waitForUnload = Environment.GetEnvironmentVariable("AO_REBIRTH_CONNECTED_ARETE_WAIT_FOR_UNLOAD") == "1";
        string artifacts = Path.Combine(RepositoryRoot(), ".local", "arete-reconstruction", fixture.FixtureId);
        Directory.CreateDirectory(artifacts);
        Console.WriteLine("CONNECTED_ARETE_ARTIFACTS=" + artifacts);

        var config = XDocument.Load(fixture.ConfigPath);
        config.Root!.SetElementValue("LoginPort", fixture.LoginPort);
        config.Save(fixture.ConfigPath);
        fixture.ConfigureOwnedWorld();

        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        SeedAretePlayer(connection, password, witness);
        using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameDataRoot, world: true, artifactDirectory: artifacts);
        using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameDataRoot, artifactDirectory: artifacts);
        using var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, gameDataRoot, zonePort: fixture.ZonePort,
            artifactDirectory: artifacts, gameDataOverride: gameDataOverride);

        Observe("initial");
        if (waitForUnload)
        {
            int after = zone.OutputMark;
            Console.WriteLine("CONNECTED_ARETE_IDLE_UNLOAD_TIMEOUT_SECONDS=660");
            zone.WaitForOutput($"Empty playfield unloaded playfield={AretePlayfield} ", after, TimeSpan.FromMinutes(11));
            Console.WriteLine("CONNECTED_ARETE_IDLE_UNLOAD=PASS");
            Observe("after-unload");
        }

        zone.Stop();
        login.Stop();
        world.Stop();
        Console.WriteLine($"CONNECTED_ARETE=PASS PLAYFIELD={AretePlayfield} WIRE=LOOPBACK IDLE_UNLOAD={(waitForUnload ? "PASS" : "SKIPPED")} PRODUCTION_CONTACT=NO");

        void Observe(string phase)
        {
            using var client = EnterChest(fixture, password, out _);
            world.WaitForPlayfieldAssignment(AretePlayfield);
            var npc = client.Received.OfType<SimpleCharFullUpdateMessage>().FirstOrDefault(IsExpectedActor)
                ?? client.Wait<SimpleCharFullUpdateMessage>(IsExpectedActor);
            Require(npc.Level == witness.Level, "arete-fixture-expected-actor-level");
            Require((witness.Appearance == null || npc.Appearance?.Value == witness.Appearance)
                && (witness.Scale == null || npc.MonsterScale == witness.Scale)
                && (witness.HeadMesh == null || npc.HeadMesh == witness.HeadMesh)
                && (witness.MeshId == null || npc.Meshes?.Any(mesh => mesh.Id == witness.MeshId && mesh.Layer == witness.MeshLayer) == true),
                "arete-fixture-expected-actor-appearance");
            var actors = client.Received.OfType<SimpleCharFullUpdateMessage>()
                .Where(actor => actor.Identity.Instance != Owner)
                .DistinctBy(actor => actor.Identity)
                .Select(actor => new
                {
                    actor.Name, actor.MonsterData, actor.Level, actor.Appearance, actor.MonsterScale, actor.HeadMesh,
                    Position = new[] { actor.Coordinates.X, actor.Coordinates.Y, actor.Coordinates.Z },
                    Textures = actor.Textures?.Select(texture => new { texture.Place, texture.Id }).ToArray(),
                    Meshes = actor.Meshes?.Select(mesh => new { mesh.Position, mesh.Id, mesh.OverrideTextureId, mesh.Layer }).ToArray()
                }).ToArray();
            File.WriteAllText(Path.Combine(artifacts, phase + "-actors.json"), JsonSerializer.Serialize(actors));
            Console.WriteLine($"CONNECTED_ARETE_OBSERVATION=PASS PHASE={phase} EXPECTED_MONSTERDATA={npc.MonsterData} LOCAL_ACTORS={actors.Length}");
            ChestLogout(client, connection);
        }

        bool IsExpectedActor(SimpleCharFullUpdateMessage actor)
            => actor.Name == witness.Name && actor.MonsterData == witness.MonsterData
                && Math.Abs(actor.Coordinates.X - witness.X) <= 3 && Math.Abs(actor.Coordinates.Y - witness.Y) <= 3
                && Math.Abs(actor.Coordinates.Z - witness.Z) <= 3;
    }

    static void SeedAretePlayer(MySqlConnection connection, string password, PlayfieldWitness witness)
    {
        using var account = new MySqlCommand("INSERT INTO login (Id,CreationDate,Email,FirstName,LastName,Username,Password,AllowedCharacters,Flags,AccountFlags,Expansions,GM) VALUES (@owner,'2026-10-24','fixture@invalid','','',@account,@password,6,0,0,2047,0)", connection);
        account.Parameters.AddWithValue("@owner", Owner);
        account.Parameters.AddWithValue("@account", Account);
        account.Parameters.AddWithValue("@password", PasswordHash.CreateHash(password));
        account.ExecuteNonQuery();

        using var character = new MySqlCommand("INSERT INTO characters (Id,Username,Name,FirstName,LastName,Playfield,X,Y,Z,HeadingW,HeadingX,HeadingY,HeadingZ,Online) VALUES (@owner,@account,'AreteConnectedFixture','','',@field,@x,@y,@z,1,0,0,0,0)", connection);
        character.Parameters.AddWithValue("@owner", Owner);
        character.Parameters.AddWithValue("@account", Account);
        character.Parameters.AddWithValue("@field", AretePlayfield);
        character.Parameters.AddWithValue("@x", witness.X);
        character.Parameters.AddWithValue("@y", witness.Y);
        character.Parameters.AddWithValue("@z", witness.Z);
        character.ExecuteNonQuery();

        var stats = LifecycleSpawnFixture.Stats();
        stats[CharacterStat.ExternalPlayfieldInstance] = stats[CharacterStat.ExternalDoorInstance] = 0;
        foreach (var stat in stats)
            FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{Owner},{(int)stat.Key},{stat.Value})");
    }
}
