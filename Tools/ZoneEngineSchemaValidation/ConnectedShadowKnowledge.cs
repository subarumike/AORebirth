#if MISSION_CHEST_CONNECTED_TESTS
using System.Security.Cryptography;
using System.Text.Json;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Characters;
using AORebirth.Interfaces.Persistence.Characters;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.GameData;

static partial class ConnectedAcceptanceSmoke
{
    public static void ValidateShadowKnowledge(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        string gameData = Environment.GetEnvironmentVariable(GameDataPaths.EnvironmentVariableName) ?? "";
        string? overlay = GameDataPaths.ResolveOverrideRoot();
        Require(Path.IsPathFullyQualified(gameData) && File.Exists(Path.Combine(overlay ?? gameData, ProgressionCatalog.FileName)), "sk-fixture-content");
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        string artifacts = Path.Combine(RepositoryRoot(), ".local", "connected-sk-" + fixture.FixtureId);
        PrepareDreadlochFixture(fixture, connection, password);
        var data = new GameDataStore(new SilentLogger());
        var persistence = new MySqlCharacterPersistenceDao(fixture.Open);
        int xpFloor = data.Progression.Levels[200].FloorXp;
        using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameData, world: true, artifactDirectory: artifacts);
        using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameData, artifactDirectory: artifacts);

        // Pending head and in-transaction writes must both survive an owned abrupt process exit.
        Prepare(200, 79999);
        Enqueue(1000, true);
        foreach (var boundary in new[] { WorldKillXpBoundary.PendingRead, WorldKillXpBoundary.ProgressionConsume,
            WorldKillXpBoundary.ProgressionCommitReply })
        {
            using var fence = new WorldKillXpSqlFence(fixture, boundary);
            using var zone = Start("crash-" + boundary, fence);
            fence.ArmRecoveryOfCommittedAwards(Owner);
            using var client = Enter();
            fence.WaitForBoundary();
            bool committed = boundary == WorldKillXpBoundary.ProgressionCommitReply;
            Require(committed == fence.ProgressionCommitted, "sk-crash-commit-boundary");
            VerifyStored(committed ? 201 : 200, committed ? 80000 : 79999, committed ? 0 : 1);
            zone.Abort();
            fence.Dispose();
            VerifyStored(committed ? 201 : 200, committed ? 80000 : 79999, committed ? 0 : 1);
            Console.WriteLine("DURABLE_SK_CRASH_BOUNDARY=PASS BOUNDARY=" + boundary);
        }
        Reconnect("after-committed-reply-loss", 201, 80000, 176000);
        Reconnect("repeat-after-committed-reply-loss", 201, 80000, 176000);

        Prepare(199, 0, xpFloor - 1);
        Enqueue(1000, true);
        Enqueue(100000, true);
        using (var zone = Start("ordered-199-to-200"))
        {
            using var client = Enter();
            WaitStat(client, CharacterStat.SK, 100);
            Require(client.Received.OfType<NewLevelMessage>().Any(m => m.Level == 200 && m.NextLevelXp == 80000), "sk-200-transition-message");
            VerifyStored(200, 100, 0);
            Require(Stored(CharacterStat.XP) == xpFloor + 999, "sk-xp-overflow-preserved");
            zone.Stop();
        }
        Reconnect("ordered-reentry", 200, 100, 80000);

        Prepare(200, 0);
        Enqueue(91000, false);
        Reconnect("rk-kill-ineligible", 200, 0, 80000);

        Prepare(200, 79999);
        Enqueue(1000, true);
        using (var zone = Start("exact-80000-sk"))
        {
            using var client = Enter();
            var level = client.Wait<ShadowLevelMessage>(m => m.Identity == ChestCharacter(Owner) && m.Level == 201);
            Require(level.Sk == 80000 && level.LastLevelSk == 80000 && level.NextLevelSk == 176000 && level.Ip > 0,
                "sk-native-shadowlevel-layout");
            WaitStat(client, CharacterStat.NextXP, 176000);
            VerifyStored(201, 80000, 0);
            zone.Stop();
        }
        Reconnect("shadowlevel-reentry", 201, 80000, 176000);

        Prepare(201, 80037);
        Reconnect("historic-insurance-watermark", 201, 80037, 176000);
        using (var zone = Start("sk-zoning"))
        {
            var source = EnterChest(fixture, password, out var ticket, Account, Owner, observeCorpsePrefixes: true);
            using (source)
            {
                Command(source, ".tp 100 0 100 800");
                source.Wait<N3TeleportMessage>();
                source.Wait<ZoneRedirectionMessage>();
            }
            using (var destination = EnterChestTicket(fixture, ticket))
            {
                VerifyBar(destination, 201, 80037, 176000);
                Command(destination, ".tp 100 0 100 4582");
                destination.Wait<N3TeleportMessage>();
                destination.Wait<ZoneRedirectionMessage>();
            }
            using (var returned = EnterChestTicket(fixture, ticket))
                VerifyBar(returned, 201, 80037, 176000);
            VerifyStored(201, 80037, 0);
            zone.Stop();
        }
        Console.WriteLine("CONNECTED_SK_ZONING=PASS ROUND_TRIP=4582,800,4582 SK=80037 LAST=80000 NEXT=176000");

        Prepare(219, data.Progression.ShadowFloor(220) - 1);
        Enqueue(1000, true);
        using (var zone = Start("220-cap"))
        {
            using var client = Enter();
            var level = client.Wait<ShadowLevelMessage>(m => m.Level == 220);
            Require(level.NextLevelSk == 0 && level.Sk == data.Progression.ShadowFloor(220), "sk-220-native-cap");
            VerifyStored(220, data.Progression.ShadowFloor(220), 0);
            zone.Stop();
        }
        Reconnect("220-reentry", 220, data.Progression.ShadowFloor(220), 0);
        using (var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(gameData, GameDataPaths.ResearchFileName))))
        {
            int profession = Stored(CharacterStat.Profession);
            var line = document.RootElement.GetProperty("PersonalResearch").EnumerateArray().First(entry =>
                entry.GetProperty("ProfessionMask").GetInt32() == 0
                || (entry.GetProperty("ProfessionMask").GetInt32() & (1 << profession)) != 0);
            var tier = line.GetProperty("Tiers").EnumerateArray().OrderBy(entry => entry.GetProperty("Tier").GetInt32()).First();
            int researchId = tier.GetProperty("Id").GetInt32();
            Require(tier.GetProperty("Xp").GetInt32() == 50000, "sk-reviewed-first-research-tier");
            persistence.SaveResearch(Owner, [new() { ResearchId = researchId, RemainingXp = 50000 }]);
            persistence.SaveStats(Owner, [new() { StatId = (int)CharacterStat.PersonalResearchGoal, StatValue = researchId },
                new() { StatId = (int)CharacterStat.PersonalResearchLevel, StatValue = 50 }]);
            persistence.SaveStats(Owner, [new() { StatId = (int)CharacterStat.DeathSkPool, StatValue = 73 }]);
            Enqueue(4000, true);
            using (var zone = Start("220-research"))
            {
                using (var client = Enter())
                {
                    var update = client.Received.OfType<PerkUpdateMessage>().FirstOrDefault(m => m.Unknown1 == researchId && m.Unknown3 == 48000)
                        ?? client.Wait<PerkUpdateMessage>(m => m.Unknown1 == researchId && m.Unknown3 == 48000);
                    Require(update.Unknown2 == researchId, "sk-research-goal-preserved");
                    Require(client.Received.OfType<FullCharacterMessage>().Where(m => m.Identity == ChestCharacter(Owner))
                        .Any(m => m.Stats1.Concat(m.Stats2).Any(s => s.Value1 == (int)CharacterStat.UnsavedXP && s.Value2 == 73)),
                        "sk-220-existing-pool-visible");
                    VerifyStored(220, data.Progression.ShadowFloor(220), 0);
                    Require(persistence.LoadResearch(Owner).Single().RemainingXp == 48000 && Stored(CharacterStat.DeathSkPool) == 73,
                        "sk-220-research-and-pool-exact-persistence");
                }
                zone.Stop();
            }
            using (var zone = Start("220-research-reentry"))
            {
                using (var client = Enter())
                {
                    VerifyBar(client, 220, data.Progression.ShadowFloor(220), 0);
                    client.Send(new SetStatMessage { Identity = ChestCharacter(Owner), Stat = CharacterStat.PersonalResearchGoal, Value = researchId }, Owner);
                    client.Wait<PerkUpdateMessage>(m => m.Unknown1 == researchId && m.Unknown3 == 48000);
                    Require(persistence.LoadResearch(Owner).Single().RemainingXp == 48000 && Stored(CharacterStat.DeathSkPool) == 73,
                        "sk-220-research-reentry-no-duplicate");
                }
                zone.Stop();
            }

            int nextResearchId = line.GetProperty("Tiers").EnumerateArray().Single(entry =>
                entry.GetProperty("Tier").GetInt32() == 2).GetProperty("Id").GetInt32();
            int alternateId = document.RootElement.GetProperty("PersonalResearch").EnumerateArray()
                .Where(entry => entry.GetProperty("ProfessionMask").GetInt32() == 1 << profession)
                .Select(entry => entry.GetProperty("Tiers").EnumerateArray().First(tier => tier.GetProperty("Tier").GetInt32() == 1)
                    .GetProperty("Id").GetInt32())
                .First(id => id != researchId);
            persistence.SaveResearch(Owner, [new() { ResearchId = researchId, RemainingXp = 700 },
                new() { ResearchId = nextResearchId, RemainingXp = 400000 }]);
            Enqueue(4000, true);
            using (var fence = new WorldKillXpSqlFence(fixture, WorldKillXpBoundary.ProgressionConsume))
            using (var zone = Start("overflow-before-commit", fence))
            {
                fence.ArmRecoveryOfCommittedAwards(Owner);
                using var client = Enter();
                fence.WaitForBoundary();
                zone.Abort();
                fence.Dispose();
                VerifyStored(220, data.Progression.ShadowFloor(220), 1);
                Require(persistence.LoadResearch(Owner).Single(r => r.ResearchId == researchId).RemainingXp == 700
                    && !persistence.LoadTrainedPerks(Owner).Contains(researchId), "research-rollback-before-commit");
            }
            void VerifyOverflow(int expected)
            {
                VerifyStored(220, data.Progression.ShadowFloor(220), 0);
                var row = persistence.LoadResearch(Owner).Single();
                Require(row.ResearchId == nextResearchId && row.RemainingXp == expected
                    && persistence.LoadTrainedPerks(Owner).Count(id => id == researchId) == 1
                    && Stored(CharacterStat.DeathSkPool) == 73, "research-overflow-durable-exactly-once");
            }
            using (var zone = Start("220-research-complete-and-switch"))
            using (var client = Enter())
            {
                bool Completed(PerkUpdateMessage message) => message.Unknown1 == researchId
                    && message.Unknown2 == nextResearchId && message.Unknown3 == 0;
                if (!client.Received.OfType<PerkUpdateMessage>().Any(Completed))
                    client.Wait<PerkUpdateMessage>(Completed);
                bool Partial(PerkUpdateMessage message) => message.Unknown1 == nextResearchId
                    && message.Unknown2 == nextResearchId && message.Unknown3 == 398700;
                if (!client.Received.OfType<PerkUpdateMessage>().Any(Partial))
                    client.Wait<PerkUpdateMessage>(Partial);
                VerifyOverflow(398700);
                Require(Stored(CharacterStat.PersonalResearchGoal) == nextResearchId, "research-auto-select-durable");

                client.Send(new SetStatMessage { Identity = ChestCharacter(Owner), Stat = CharacterStat.PersonalResearchGoal, Value = alternateId }, Owner);
                client.Wait<PerkUpdateMessage>(m => m.Unknown1 == alternateId && m.Unknown2 == alternateId);
                Require(Stored(CharacterStat.PersonalResearchGoal) == alternateId, "research-switch-commit-before-publication");
                client.Send(new SetStatMessage { Identity = ChestCharacter(Owner), Stat = CharacterStat.PersonalResearchLevel, Value = 75 }, Owner);
                WaitStat(client, CharacterStat.PersonalResearchLevel, 75);
                Require(Stored(CharacterStat.PersonalResearchLevel) == 75, "research-slider-commit-before-publication");
                zone.Abort();
            }
            using (var zone = Start("220-research-zoning"))
            {
                using (var source = EnterChest(fixture, password, out var ticket, Account, Owner, observeCorpsePrefixes: true))
                {
                    Command(source, ".tp 100 0 100 800");
                    source.Wait<N3TeleportMessage>();
                    source.Wait<ZoneRedirectionMessage>();
                    using var destination = EnterChestTicket(fixture, ticket);
                    VerifyBar(destination, 220, data.Progression.ShadowFloor(220), 0);
                    VerifyOverflow(398700);
                }
                zone.Stop();
            }
            using (var zone = Start("220-research-after-abort"))
            {
                using var client = Enter();
                var full = client.Received.OfType<FullCharacterMessage>().Single(m => m.Identity == ChestCharacter(Owner));
                Require(full.Unknown13.Any(perk => perk.PerkId == researchId && perk.Value == 0), "research-finished-after-abort");
                Require(full.Stats1.Concat(full.Stats2).Any(stat => stat.Value1 == (int)CharacterStat.PersonalResearchGoal
                    && stat.Value2 == alternateId), "research-selection-after-abort");
                Require(full.Stats1.Concat(full.Stats2).Any(stat => stat.Value1 == (int)CharacterStat.PersonalResearchLevel
                    && stat.Value2 == 75), "research-slider-after-abort");
                VerifyOverflow(398700);
                zone.Stop();
            }
        }
        Console.WriteLine("CONNECTED_SK_RESEARCH_220=PASS AWARD=4_SK ALLOCATED=2000_XP REMAINING_RESEARCH=48000_XP POOL=73_SK UNCHANGED=YES OVERFLOW=1300_XP REENTRY=EXACT");
        login.Stop();
        world.Stop();
        Console.WriteLine("CONNECTED_SHADOWKNOWLEDGE=PASS CRASH_BOUNDARIES=3 REPEATED_RECOVERY=YES ORDERED_199_200=PASS RK_KILL=REJECTED SHADOWLEVEL_MESSAGE=PASS LEVEL_220_CAP=PASS ZONING=PASS RESEARCH_220=PASS PRODUCTION_CONTACT=NO");

        ConnectedEngineProcess Start(string name, WorldKillXpSqlFence? fence = null)
            => new(zoneBinary, false, fixture, gameData, instanceName: name, artifactDirectory: artifacts,
                worldKillXpFence: fence, gameDataOverride: overlay);
        ConnectedWireClient Enter() => EnterChest(fixture, password, out _, Account, Owner, observeCorpsePrefixes: true);
        void Prepare(int level, int sk, int? xp = null)
        {
            Require(FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM character_world_kill_xp") == 0, "sk-prepare-no-pending-awards");
            persistence.SaveStats(Owner, new Dictionary<CharacterStat, int> {
                [CharacterStat.Level] = level, [CharacterStat.XP] = xp ?? xpFloor, [CharacterStat.SK] = sk,
                [CharacterStat.Side] = 1, [CharacterStat.ClanRedeemed] = 50000, [CharacterStat.Expansion] = 2,
                [CharacterStat.IP] = 37, [CharacterStat.UsedIP] = 100, [CharacterStat.RP] = 0,
                [CharacterStat.DeathSkPool] = 0, [CharacterStat.SavedSk] = 0,
                [CharacterStat.PersonalResearchGoal] = 0, [CharacterStat.PersonalResearchLevel] = 0
            }.Select(p => new CharacterStatData { StatId = (int)p.Key, StatValue = p.Value }).ToArray());
        }
        void Enqueue(int amount, bool sl) => persistence.EnqueueWorldKillXp(Guid.NewGuid(),
            [new WorldKillXpAward(Owner, [new(false, amount, amount, 10, false, sl)])]);
        int Stored(CharacterStat stat) => checked((int)FixtureSql.Scalar(connection,
            $"SELECT COALESCE(MAX(StatValue),0) FROM stats WHERE Type={(int)IdentityType.CanbeAffected} AND Instance={Owner} AND StatId={(int)stat}"));
        void VerifyStored(int level, int sk, int pending)
        {
            Require(Stored(CharacterStat.Level) == level && Stored(CharacterStat.SK) == sk, "sk-exact-persisted-progression");
            Require(FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM character_world_kill_xp WHERE CharacterId={Owner}") == pending, "sk-exact-pending-head-count");
        }
        static void WaitStat(ConnectedWireClient client, CharacterStat stat, int value)
        {
            if (client.Received.OfType<StatMessage>().Any(m => m.Stats.Any(s => s.Value1 == stat && s.Value2 == (uint)value)))
                return;
            client.Wait<StatMessage>(m => m.Stats.Any(s => s.Value1 == stat && s.Value2 == (uint)value));
        }
        void Reconnect(string name, int level, int sk, int next)
        {
            using var zone = Start(name);
            using (var client = Enter())
            {
                VerifyBar(client, level, sk, next);
                if (name == "rk-kill-ineligible")
                    Require(SpinWait.SpinUntil(() => FixtureSql.Scalar(connection,
                        $"SELECT COUNT(*) FROM character_world_kill_xp WHERE CharacterId={Owner}") == 0, TimeSpan.FromSeconds(10)),
                        "sk-rk-ineligible-award-acknowledged");
                Require(!client.Received.OfType<ShadowLevelMessage>().Any(), "sk-reconnect-no-duplicate-shadowlevel");
                VerifyStored(level, sk, 0);
            }
            zone.Stop();
        }
        void VerifyBar(ConnectedWireClient client, int level, int sk, int next)
        {
                var full = client.Received.OfType<FullCharacterMessage>().Single(m => m.Identity == ChestCharacter(Owner));
                // Existing FullCharacter blocks repeat SocialStatus and the alien kill counters.
                // Require their values to agree before folding the two native stat blocks.
                var groups = full.Stats1.Concat(full.Stats2).GroupBy(s => (CharacterStat)s.Value1).ToArray();
                Require(groups.All(group => group.Select(s => s.Value2).Distinct().Count() == 1), "sk-full-character-duplicate-values-agree");
                var stats = groups
                    .ToDictionary(group => group.Key, group => group.Last().Value2);
                // A pending award can settle after the initial snapshot; observe its authoritative delta as needed.
                if (stats.GetValueOrDefault(CharacterStat.SK) != sk) WaitStat(client, CharacterStat.SK, sk);
                Require(stats.GetValueOrDefault(CharacterStat.LastXP) == data.Progression.ShadowFloor(level) && stats.GetValueOrDefault(CharacterStat.NextXP) == next,
                    "sk-reconnect-native-bar");
                Require((stats.GetValueOrDefault(CharacterStat.PlayerOptions) & (uint)PlayerOptionsFlags.CumulativeShadowKnowledge) != 0,
                    "sk-reconnect-native-cumulative-bar-flag");
                Require(stats.GetValueOrDefault(CharacterStat.SavedXP) >= data.Progression.ShadowFloor(level)
                    && stats.GetValueOrDefault(CharacterStat.SavedXP) <= sk, "sk-reconnect-insured-floor");
        }
    }
}
#endif
