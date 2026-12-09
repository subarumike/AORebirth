#if MISSION_CHEST_CONNECTED_TESTS
using System.Security.Cryptography;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Characters;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;

static partial class ConnectedAcceptanceSmoke
{
    const int DreadlochNcuHack = 267144;
    const int DreadlochSeededNcu = 71;
    const int DreadlochRetainedNcu = 59;

    // Three ordinary Psionic programs, four eligible Medical programs, and a protected
    // Protection program with a second Protection entry. NUIT Shield Blocker has no
    // chance to break on the agents' other attacks. Each uses a distinct native stacking line.
    static readonly (int Id, int Strain)[] DreadlochNcuRemoved = [(27127, 103), (26387, 47), (27110, 93)];
    static readonly (int Id, int Strain)[] DreadlochNcuRetained =
        [(26342, 29), (26356, 30), (26357, 31), (26358, 32), (279415, 876), (27112, 94)];

    public static void ValidateDreadlochNcu(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        string? configuredGameData = Environment.GetEnvironmentVariable(GameDataPaths.EnvironmentVariableName);
        Require(!string.IsNullOrWhiteSpace(configuredGameData), "dreadloch-ncu-requires-explicit-isolated-gamedata");
        string gameData = Path.GetFullPath(configuredGameData!.Trim());
        Require(File.Exists(Path.Combine(gameData, GameDataPaths.ItemsFileName)), "dreadloch-ncu-gamedata-items-missing");
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        string artifacts = Path.Combine(RepositoryRoot(), "build-verify", "connected-dreadloch-ncu-" + fixture.FixtureId);
        Console.WriteLine("DREADLOCH_NCU_ARTIFACTS=" + artifacts);
        PrepareDreadlochFixture(fixture, connection, password);
        var data = new GameDataStore(new SilentLogger());
        var nanos = new MySqlActiveNanoRepository(new MySqlCharacterPersistenceDao(fixture.Open));
        using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameData, world: true, artifactDirectory: artifacts);
        using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameData, artifactDirectory: artifacts);
        foreach (DreadlochSite site in DreadlochSites)
        {
            PlayfieldSpawnEntry placement = data.GetPlayfieldSpawns(site.Playfield).Spawns
                .Single(spawn => spawn.HashText == site.TowerHash);
            SeedDreadlochLocation(connection, site.Playfield, placement.Position);
            SeedDreadlochFighters(connection);
            PrepareDreadlochNcuFighters(connection, nanos);
            using var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, gameData,
                instanceName: "ncu-" + site.Playfield, artifactDirectory: artifacts);
            int recipient;
            using (var primary = EnterChest(fixture, password, out _, observeCorpsePrefixes: true))
            using (var companion = EnterChest(fixture, password, out _, ChestPeerAccount, ChestPeerOwner,
                observeCorpsePrefixes: true))
            {
                world.WaitForPlayfieldAssignment(site.Playfield);
                recipient = VerifyDreadlochNcuHit(site, primary, companion);
            }

            zone.Stop();
            var expected = DreadlochNcuRetained.Select(nano => nano.Id).ToHashSet();
            var planted = DreadlochNcuRemoved.Select(nano => nano.Id).Concat(expected).ToHashSet();
            int[] persisted = nanos.GetForCharacter(recipient).Select(nano => nano.NanoId)
                .Where(planted.Contains).Order().ToArray();
            Require(expected.SetEquals(persisted), "dreadloch-ncu-wire-removal-not-persisted-" + site.Playfield
                + "-retained-" + string.Join(",", persisted));
            Console.WriteLine($"DREADLOCH_NCU_PERSISTED PLAYFIELD={site.Playfield} CHARACTER={recipient} RETAINED={expected.Count}");
        }
        login.Stop();
        world.Stop();
        Console.WriteLine("CONNECTED_DREADLOCH_NCU=PASS CAMPS=2 RETAIL_CLIENT=NOT_EXERCISED PRODUCTION_CONTACT=NO");
    }

    static void PrepareDreadlochNcuFighters(MySqlConnection connection, MySqlActiveNanoRepository nanos,
        int primaryOwner = Owner, int companionOwner = ChestPeerOwner)
    {
        foreach (int owner in new[] { primaryOwner, companionOwner })
        {
            // Each fixture character can survive the camp. Zero the added defenses so the agent can
            // hit either character, and let only the primary carry the tower-killing damage bonus.
            foreach (CharacterStat stat in new[]
            {
                CharacterStat.DMSModifier, CharacterStat.DodgeRanged, CharacterStat.EvadeClsC,
                CharacterStat.DuckExp, CharacterStat.NanoAC, CharacterStat.Pistol
            })
                SetStat(owner, stat, stat == CharacterStat.Pistol ? 500 : 0);
            if (owner == companionOwner)
                SetStat(owner, CharacterStat.MeleeDamageModifier, 0);

            nanos.WriteReplaceAll(owner, DreadlochNcuRemoved.Concat(DreadlochNcuRetained)
                .Select(nano => new ActiveNanoRecord
                {
                    NanoId = nano.Id,
                    Strain = nano.Strain,
                    NanoInstance = nano.Id,
                    DurationCentiseconds = 30_000,
                    ExpiresAtUtcTicks = ActiveNanoRecord.Paused(TimeSpan.FromMinutes(5))
                }).ToArray());
        }

        void SetStat(int owner, CharacterStat stat, int value)
            => FixtureSql.Execute(connection,
                $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{owner},{(int)stat},{value}) ON DUPLICATE KEY UPDATE StatValue={value}");
    }

    static int VerifyDreadlochNcuHit(DreadlochSite site, ConnectedWireClient primary, ConnectedWireClient companion,
        int primaryOwner = Owner, int companionOwner = ChestPeerOwner, SimpleCharFullUpdateMessage? verifiedTower = null)
    {
        const string failure = "dreadloch-ncu-";
        VerifyDreadlochPlayfield(primary, site.Playfield);
        VerifyDreadlochPlayfield(companion, site.Playfield);
        Identity own = ChestCharacter(primaryOwner);
        Identity peer = ChestCharacter(companionOwner);
        var expectedInitial = DreadlochNcuRemoved.Concat(DreadlochNcuRetained).Select(nano => nano.Id).ToHashSet();
        foreach ((ConnectedWireClient client, Identity seen) in new[] { (primary, peer), (companion, own) })
        {
            SimpleCharFullUpdateMessage update = Read(client, (SimpleCharFullUpdateMessage message) => message.Identity == seen);
            Require(expectedInitial.SetEquals(update.ActiveNanos.Select(nano => nano.NanoIdentity.Instance)),
                failure + "fixture-nanos-not-in-initial-full-update");
        }

        SimpleCharFullUpdateMessage tower = verifiedTower ?? FindDreadlochNpc(primary, site.TowerName);
        if (verifiedTower != null)
        {
            SimpleCharFullUpdateMessage seenByPeer = FindRestoredTower(companion, site, verifiedTower);
            Require(seenByPeer.Name == tower.Name && seenByPeer.Level == tower.Level
                && seenByPeer.MonsterData == tower.MonsterData,
                failure + "companion-tower-identity-disagrees-" + DescribeDreadlochTower(seenByPeer));
        }
        MoveDreadlochFighter(primary, primaryOwner, tower.Coordinates);
        AttackDreadlochNpc(primary, primaryOwner, tower.Identity);
        Read(primary, (CharacterActionMessage message) => message.Identity == tower.Identity
            && message.Action == CharacterActionType.Death);
        SimpleCharFullUpdateMessage agent = FindDreadlochNpc(primary, site.AgentName);
        Require(agent.MonsterData == site.AgentMonsterData && agent.Level == 300, failure + "wrong-agent");
        MoveDreadlochFighter(companion, companionOwner, agent.Coordinates);
        AttackDreadlochNpc(companion, companionOwner, agent.Identity);
        CastNanoSpellMessage cast = Read(primary, (CastNanoSpellMessage message) => message.NanoId == DreadlochNcuHack
            && message.Caster == agent.Identity && (message.Target == own || message.Target == peer));

        int castIndex = primary.Received.IndexOf(cast);
        Require(primary.Received.Take(castIndex).OfType<AttackInfoMessage>().Any(hit =>
                hit.Identity == agent.Identity && hit.Target == cast.Target
                && hit.Unknown5 is (int)HitType.Normal or (int)HitType.Critical or (int)HitType.Glancing),
            failure + "native-cast-without-landed-weapon-hit");

        ConnectedWireClient target = cast.Target == own ? primary : companion;
        ConnectedWireClient observer = cast.Target == own ? companion : primary;
        FullCharacterMessage full = target.Received.OfType<FullCharacterMessage>().First(message => message.Identity == cast.Target);
        // FullCharacter transmits the Pistol base. The client applies its modifiers from the active
        // nanos in the full update, then learns that Expertise ended from its Buff removal message.
        Require(full.Stats2.Single(stat => stat.Value1 == (int)CharacterStat.Pistol).Value2 == 500,
            failure + "fixture-pistol-base");

        foreach (ConnectedWireClient client in new[] { target, observer })
        {
            foreach ((int id, _) in DreadlochNcuRemoved)
                Read(client, (BuffMessage message) => message.Identity == cast.Target && message.Action == 0
                    && message.NanoProgram.Instance == id);
            var retained = DreadlochNcuRetained.Select(nano => nano.Id).ToHashSet();
            int[] clears = client.Received.OfType<BuffMessage>().Where(message => message.Identity == cast.Target
                && message.Action == 0).Select(message => message.NanoProgram.Instance).Distinct().Order().ToArray();
            string observerActor = client == target ? "recipient" : "peer";
            Console.WriteLine($"DREADLOCH_NCU_WIRE_CLEARS PLAYFIELD={site.Playfield} OBSERVER={observerActor} NANOS={string.Join(",", clears)}");
            Require(!clears.Any(retained.Contains), failure + "protected-entry-removed-" + observerActor
                + "-" + string.Join(",", clears.Where(retained.Contains)));
        }
        Read(target, (StatMessage message) => message.Identity == cast.Target
            && message.Stats.Any(stat => stat.Value1 == CharacterStat.CurrentNCU && stat.Value2 == DreadlochRetainedNcu));
        Console.WriteLine($"DREADLOCH_NCU_WEAPON_HIT PLAYFIELD={site.Playfield} AGENT={agent.Identity.Instance} " +
            $"NANO={cast.NanoId} RECIPIENT={cast.Target.Instance} OBSERVERS=2 REMOVED={DreadlochNcuRemoved.Length} " +
            $"USED_NCU_SEEDED={DreadlochSeededNcu} USED_NCU_WIRE={DreadlochRetainedNcu} PISTOL_EXPERTISE_CLEARED=YES");
        return cast.Target.Instance;

        static T Read<T>(ConnectedWireClient client, Func<T, bool> match) where T : MessageBody
            => client.Received.OfType<T>().FirstOrDefault(match) ?? client.Wait(match, TimeSpan.FromSeconds(35), trace: false);
    }
}
#endif
