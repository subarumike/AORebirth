#if MISSION_CHEST_CONNECTED_TESTS
using System.Diagnostics;
using AORebirth.Database.Domain.Characters;
using AORebirth.Database.Domain.World;
using AORebirth.Interfaces.Persistence.World;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;

static partial class ConnectedAcceptanceSmoke
{
    static readonly WorkshopGuest[] FatherGuests =
    [
        new(31041, 220, "attacker"), new(31042, 220, "teammate"), new(31043, 220, "observer"),
        new(31044, 220, "teammate"), new(31045, 220, "teammate"),
        new(31046, 220, "doctor"), new(31047, 220, "doctor")
    ];

    const int CompleteHealingNano = 28650;

    // Synthetic level-220 loadouts, using the same ordinary-character stat inputs as Workshop.
    // These are effective skill, defence and gear budgets for combat testing, not equipment drops.
    // Health, nano, crit and damage remain subject to the server's normal calculations.
    static void PrepareFatherFighter(WorkshopGuest guest, MySqlConnection connection)
    {
        bool medic = guest.Room == "doctor";
        WorkshopPlayer.Prepare(guest, connection, slush: !medic);
        var stats = new Dictionary<CharacterStat, int>
        {
            [CharacterStat.Profession] = medic ? 10 : 2, [CharacterStat.VisualProfession] = medic ? 10 : 2,
            [CharacterStat.BodyDevelopment] = 2100, [CharacterStat.NanoPool] = medic ? 2100 : 1400,
            [CharacterStat.Stamina] = 900, [CharacterStat.Psychic] = 800,
            [CharacterStat.AggDef] = -100, [CharacterStat.DMSModifier] = medic ? 800 : 1100,
            [CharacterStat.AMSModifier] = medic ? 250 : 450,
            [CharacterStat.MartialArts] = medic ? 1650 : 2750, [CharacterStat.PhysicalInit] = medic ? 1550 : 2200,
            [CharacterStat.Brawl] = medic ? 1250 : 1950, [CharacterStat.Dimach] = medic ? 1150 : 1850,
            [CharacterStat.MeleeDamageModifier] = medic ? 300 : 600,
            [CharacterStat.NanoCInit] = medic ? 2550 : 1800, [CharacterStat.NanoDelta] = medic ? 220 : 130,
            [CharacterStat.HealDelta] = 180, [CharacterStat.NPCostModifier] = medic ? -45 : -25
        };
        if (medic)
        {
            stats[CharacterStat.MaterialMetamorphosis] = stats[CharacterStat.BiologicalMetamorphosis] = 2150;
            FixtureSql.Execute(connection,
                $"INSERT INTO charactersuploadednanos (CharacterId,NanoId) VALUES ({guest.Owner},{CompleteHealingNano})");
        }
        foreach (var stat in new[] { CharacterStat.ReflectProjectileAC, CharacterStat.ReflectMeleeAC,
            CharacterStat.ReflectEnergyAC, CharacterStat.ReflectChemicalAC, CharacterStat.ReflectRadiationAC,
            CharacterStat.ReflectColdAC, CharacterStat.ReflectPoisonAC, CharacterStat.ReflectFireAC })
            stats[stat] = 30;
        foreach (var (stat, value) in stats)
            FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{guest.Owner},{(int)stat},{value}) ON DUPLICATE KEY UPDATE StatValue={value}");
    }

    static void ValidateFatherTime(string source, DisposableSchemaDatabase fixture, MySqlConnection connection,
        string root, GameDataStore data, string password, MySqlCharacterPersistenceDao inventory, MySqlInventoryRepository repository)
    {
        Require(connection.Database == DisposableSchemaDatabase.DatabaseName, "father-disposable-only");
        const int field = 615;
        var point = data.GetPlayfieldSpawns(field).Spawns.Single(row => row.HashText == "FATM");
        string binary = WinterZone(source, fixture, root);
        string artifacts = Path.Combine(ArtifactRoot(), "connected-father-" + fixture.FixtureId);
        var observer = new MySqlConnectionStringBuilder(fixture.ConnectionString) { ConnectionTimeout = 10 };
        var dao = new MySqlWorldSpawnLifecycleDao(() => new MySqlConnection(observer.ConnectionString));
        var scope = new WorldSpawnScope(field, field);
        IReadOnlyDictionary<string, WorldSpawnLifecycleState> Read()
        {
            // A transient loopback connection failure can occur while the fixture restarts Zone.
            // Repeat only the read, never a mutation or a gameplay request.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            try { return dao.LoadAsync(scope, timeout.Token).GetAwaiter().GetResult(); }
            catch (MySqlException error) when (error.Number == 1042)
            {
                Console.WriteLine("FATHER_OBSERVER_RECONNECT=1042");
                return dao.LoadAsync(scope, timeout.Token).GetAwaiter().GetResult();
            }
        }
        WorldSpawnLifecycleState State() => Read().Single().Value;
        void AdvanceDeadline(DateTime dueUtc)
        {
            // Only shorten an offline timer in the disposable database. The entire health and
            // damage history, including the transition to cooldown, must come from the engine.
            string actors = string.Join(",", FatherGuests.Select(guest => guest.Owner));
            Require(FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM characters WHERE Id IN ({actors}) AND Online<>0") == 0,
                "father-disconnected-before-seed");
            var (key, state) = Read().Single();
            Require((state.Phase is WorldSpawnPhase.PendingSuccessor or WorldSpawnPhase.Cooldown)
                && state.DeadlineUtc > dueUtc, "father-advance-timer-only");
            Require(dao.TryCommitAsync(scope, key, state.Version, state with
                { DeadlineUtc = dueUtc, Version = state.Version + 1, Operation = Guid.NewGuid() },
                CancellationToken.None).GetAwaiter().GetResult(), "father-versioned-seed");
        }
        ConnectedEngineProcess Start() => new(binary, false, fixture, root, artifactDirectory: artifacts);
        foreach (var guest in FatherGuests)
        {
            if (guest.Room == "observer") WorkshopPlayer.Prepare(guest, connection, slush: true);
            else PrepareFatherFighter(guest, connection);
            SupplyKits(repository, guest);
        }
        // Outdoor clients are staged at the native spot. No dungeon navigation is used.
        WorkshopPlayer Player(int i) => new(FatherGuests[i], fixture, connection, data, password, inventory, null!);
        using var leader = Player(0);
        using var peer = Player(1);
        using var watcher = Player(2);
        using var third = Player(3);
        using var fourth = Player(4);
        using var doctor = Player(5);
        using var backup = Player(6);
        WorkshopPlayer[] team = [leader, peer, third, fourth, doctor, backup];
        foreach (var player in team) player.StageFather(field, point.Position);
        watcher.StageFather(710, data.GetPlayfieldSpawns(710).Spawns.Single(row => row.HashText == "SALE").Position);
        SetDungeonSeason(binary, "off", "FATHER");
        using (var zone = Start())
        {
            watcher.FatherObserver(710);
            Require(Read().Count == 0, "father-off-unexpected-spawn");
            DateTime enabled = DateTime.UtcNow;
            SetDungeonSeason(binary, "manual", "FATHER");
            watcher.FatherNotice("harsh cold");
            var shield = State();
            Require(shield.Phase == WorldSpawnPhase.PendingSuccessor && shield.Cycle == 1
                && shield.DeadlineUtc >= enabled.AddMinutes(15) && shield.DeadlineUtc <= DateTime.UtcNow.AddMinutes(15),
                "father-spawn-epoch");
            Console.WriteLine($"FATHER_BEFORE_FIRST_VISITOR=PROTECTED DEADLINE={shield.DeadlineUtc:O}");
            watcher.Logout();
            leader.FatherImmune();
            leader.Logout();
            leader.FatherImmune();
            leader.Logout();
            Require(State().Version == shield.Version, "father-reconnect-reset");
            zone.Stop();
        }
        DateTime due = DateTime.UtcNow.AddSeconds(70);
        AdvanceDeadline(due);
        using (var zone = Start())
        {
            Require(State().DeadlineUtc == due, "father-restart-deadline");
            watcher.FatherObserver(710);
            watcher.FatherNotice("no longer immortal");
            Require(State().Phase == WorldSpawnPhase.ActiveSuccessor && DateTime.UtcNow >= due, "father-early-active");
            watcher.Logout();
            leader.FatherObserver(field);
            leader.FatherFight(team, State, finish: false);
            zone.Stop();
            foreach (var player in team) player.Dispose();
        }
        var injured = State();
        Require(injured is { Phase: WorldSpawnPhase.ActiveSuccessor, Health: > 0 and < 1574354 }
            && injured.Damage != null && team.All(player => injured.Damage.Any(entry =>
                entry.Instance == player.FatherId && entry.IsPlayer && entry.Damage > 0)), "father-combat-checkpoint");
        Console.WriteLine($"FATHER_CHECKPOINT={injured.Health} RESTART_BEFORE_FINISH=YES DAMAGE=" +
            string.Join(",", injured.Damage!.Select(entry => $"{entry.Instance}:{entry.Damage}")));
        WorkshopPlayer winner;
        watcher.StageFather(field, point.Position);
        using (var zone = Start())
        {
            leader.FatherResume(injured.Health!.Value);
            var recovered = State();
            Require(recovered.Phase == WorldSpawnPhase.ActiveSuccessor && recovered.Damage != null
                && recovered.Damage.SequenceEqual(injured.Damage!), "father-damage-attribution-recovery");
            var corpse = leader.FatherFight(team, State, finish: true)
                ?? throw new FixtureFailure("father-no-connected-corpse");
            var savedCorpse = dao.LoadCorpsesAsync(scope, DateTime.UtcNow, CancellationToken.None)
                .GetAwaiter().GetResult().Single(row => row.Appearance.OwnerInstance == corpse.DeadNpc.Instance);
            var rights = savedCorpse.Appearance;
            Require(rights.TemplateHash == "FATM" && rights.ReservedUntilUtc > DateTime.UtcNow
                && team.Any(player => player.FatherId == rights.LootWinner), "father-unexpected-loot-owner");
            winner = team.Single(player => player.FatherId == rights.LootWinner);
            Console.WriteLine($"FATHER_LOOT_WINNER={rights.LootWinner} CORPSE={savedCorpse.Id}");
            winner.FatherClaim(watcher, corpse);
            var cooldown = State();
            Require(cooldown.Phase == WorldSpawnPhase.Cooldown && cooldown.Cycle == 1
                && cooldown.DeadlineUtc > DateTime.UtcNow.AddHours(9).AddMinutes(-2)
                && cooldown.DeadlineUtc <= DateTime.UtcNow.AddHours(9), "father-cooldown");
            Console.WriteLine($"FATHER_COOLDOWN={cooldown.DeadlineUtc:O}");
            zone.Stop();
            foreach (var player in team) player.Dispose();
            watcher.Dispose();
        }
        var saved = State();
        using (var zone = Start())
        {
            winner.FatherAbsent();
            var restored = State();
            Require(restored.DeadlineUtc == saved.DeadlineUtc && restored.Version == saved.Version, "father-lost-death-clock");
            Console.WriteLine($"FATHER_DEATH_CLOCK_RECOVERED={restored.DeadlineUtc:O}");
            zone.Stop();
            winner.Dispose();
        }

        DateTime elapsed = DateTime.UtcNow.AddMinutes(-2);
        AdvanceDeadline(elapsed);
        using (var zone = Start())
        {
            Until(() => State().Cycle == 2, "father-no-respawn");
            Require(State().DeadlineUtc == elapsed.AddMinutes(15), "father-refreshed-while-down");
            winner.FatherImmune();
            winner.FatherClosed(binary);
            zone.Stop();
        }
    }

    sealed partial class WorkshopPlayer
    {
        internal void StageFather(int field, float[] location) => StageOffline(field, location);
        internal void FatherObserver(int field) => Login(field);

        internal void FatherNotice(string text)
        {
            wire.Wait<ChatTextMessage>(m => m.Text.Contains(text, StringComparison.OrdinalIgnoreCase), TimeSpan.FromSeconds(95), trace: false);
            Observe(0.5);
            Require(wire.Received.OfType<ChatTextMessage>().Count(m => m.Text.Contains(text, StringComparison.OrdinalIgnoreCase)) == 1,
                "father-notice-duplicated");
            Console.WriteLine($"FATHER_GLOBAL_NOTICE={text} PF=710");
        }

        SimpleCharFullUpdateMessage Father()
        {
            var boss = Npc("Father Time");
            Require(boss.MonsterData == 296486 && boss.Level == 220 && boss.Health == 1574354
                && wire.Received.OfType<SimpleCharFullUpdateMessage>().Where(m => m.MonsterData == 296486)
                    .DistinctBy(m => m.Identity).Count() == 1, $"father-profile-{boss.MonsterData}-{boss.Level}-{boss.Health}");
            return boss;
        }

        internal void FatherImmune()
        {
            Login(615);
            var boss = Father();
            int mark = wire.Received.Count;
            AttackDreadlochNpc(wire, OwnerId, boss.Identity);
            wire.Wait<CharacterActionMessage>(m => m.Identity == Actor && m.Action == CharacterActionType.StartingAttackFailed, trace: false);
            Observe(0.5);
            Require(boss.HealthDamage == 0 && !FatherFlagged(mark)
                && !wire.Received.Skip(mark).OfType<AttackInfoMessage>().Any(m => m.Identity == Actor && m.Target == boss.Identity)
                && !wire.Received.Skip(mark).OfType<HealthDamageMessage>().Any(m => m.Identity == boss.Identity && m.Unknown2 < 0),
                "father-immune-attack");
            Console.WriteLine($"FATHER_IMMUNE=BLOCKED ACTOR={OwnerId}");
        }

        bool FatherFlagged(int mark = 0) => wire.Received.Skip(mark).OfType<BuffMessage>().Any(m => m.Identity == Actor
            && m.NanoProgram.Instance == 214879 && m.Action != 0) || SlushCast(mark, 214879);

        internal void FatherResume(int expected)
        {
            Login(615);
            var boss = Father();
            Require(boss.Health - boss.HealthDamage == expected,
                $"father-health-recovery-expected-{expected}-actual-{boss.Health - boss.HealthDamage}");
            Console.WriteLine($"FATHER_RECOVERED={expected}");
        }

        internal int FatherId => OwnerId;
        int fatherHealth, fatherMax, fatherHits;
        long nextFatherHeal, nextFatherBrawl;
        bool FatherDoctor => guest.Room == "doctor";

        internal ConnectedCorpseObservation? FatherFight(WorkshopPlayer[] team, Func<WorldSpawnLifecycleState> state, bool finish)
        {
            var boss = Father();
            Require(finish || boss.HealthDamage == 0, "father-not-full-at-pull");
            foreach (var player in team.Skip(1))
            {
                player.Login(615);
                Require(player.Father().Identity == boss.Identity, "father-shared-world");
            }
            // The local CharInPlay reply can precede World's name and level publication.
            // Use the same presence barrier as the connected team missions before inviting anyone.
            WaitForTeamWorldStatus(fixture, state => team.All(member => state.GetProperty("leases").EnumerateArray()
                .Any(lease => lease.GetProperty("character").GetInt32() == member.OwnerId
                    && lease.GetProperty("name").GetString() == $"ChestConnectedFixture{member.OwnerId}"
                    && lease.GetProperty("state").GetString() == "InPlay"
                    && !lease.GetProperty("linkDead").GetBoolean()
                    && lease.GetProperty("playfield").GetInt32() == 615))
                ? "hydrated-world-cards" : null, "father-world-presence-not-ready");
            foreach (var player in team.Skip(1))
            {
                var full = player.wire.Received.OfType<FullCharacterMessage>().Last(m => m.Identity == player.Actor);
                if ((full.Unknown10 & 1) == 0)
                    FormWorldKillXpTeam(wire, player.wire, OwnerId, player.OwnerId);
                else Require(finish && full.TeamData.Length > 0, "father-unexpected-team");
            }
            Console.WriteLine($"FATHER_PULL={(finish ? "RESUME" : "FIRST")} OBSERVED={boss.Health - boss.HealthDamage} TEAM={team.Length} DOCTORS={team.Count(p => p.FatherDoctor)}");
            foreach (var player in team)
            {
                var self = player.wire.Received.OfType<SimpleCharFullUpdateMessage>().Last(m => m.Identity == player.Actor);
                player.fatherMax = self.Health;
                player.fatherHealth = self.Health - self.HealthDamage;
                player.fatherHits = 0;
                AttackDreadlochNpc(player.wire, player.OwnerId, boss.Identity);
                if (!finish) player.FatherSpecial(boss.Identity, CharacterStat.Dimach);
                player.FatherSpecial(boss.Identity, CharacterStat.Brawl);
                player.nextFatherBrawl = Environment.TickCount64 + 16000;
            }

            var elapsed = Stopwatch.StartNew();
            double report = 15, progressed = 0;
            int low = boss.Health;
            long nextDoctor = 0;
            // Individual operation limits for the initial control pulse and a sustained full-health kill.
            while (elapsed.Elapsed.TotalSeconds < (finish ? 900 : 105))
            {
                foreach (var player in team)
                {
                    var corpse = player.FatherObserveCombat(boss.Identity);
                    if (corpse != null)
                    {
                        Require(finish && team.All(p => p.fatherHits > 0), "father-unexpected-kill");
                        Console.WriteLine($"FATHER_DEFEAT=TCP SECONDS={elapsed.Elapsed.TotalSeconds:F1} HITS=" +
                            string.Join(",", team.Select(p => $"{p.OwnerId}:{p.fatherHits}")));
                        return corpse;
                    }
                }

                long now = Environment.TickCount64;
                var patient = team.Where(p => p.fatherHealth > 0 && p.fatherMax - p.fatherHealth >= 2400)
                    .OrderBy(p => p.fatherHealth).FirstOrDefault();
                var healer = team.FirstOrDefault(p => p.FatherDoctor && now >= p.nextFatherHeal);
                if (patient != null && healer != null && now >= nextDoctor)
                {
                    healer.FatherCast(patient, CompleteHealingNano);
                    healer.nextFatherHeal = now + 9000;
                    nextDoctor = now + 1700;
                }

                if (!finish && elapsed.Elapsed.TotalSeconds >= 40
                    && team.Any(p => p.SlushCast(0, 284263)))
                {
                    bool redirect = wire.Received.OfType<AttackMessage>().Any(m => m.Identity != m.Target
                        && team.Any(p => p.Actor == m.Identity && p.SlushCast(0, 284263))
                        && team.Any(p => p.Actor == m.Target));
                    if (redirect)
                    {
                        int pulses = team.Count(p => p.SlushCast(0, 304324));
                        int flags = team.Count(p => p.FatherFlagged());
                        Console.WriteLine($"FATHER_COMBAT=TEAM AOE={pulses} CONTROL=YES REDIRECT=YES FLAGS={flags}");
                        Require(pulses == team.Length && flags == team.Length && team.All(p => p.fatherHits > 0),
                            "father-team-combat");
                        return null;
                    }
                }
                if (elapsed.Elapsed.TotalSeconds < report) continue;
                report += 15;
                var observed = state();
                if (observed.Phase == WorldSpawnPhase.Cooldown) continue; // Corpse swap follows the death transaction.
                int remaining = observed.Health ?? boss.Health;
                if (remaining < low)
                {
                    low = remaining;
                    progressed = elapsed.Elapsed.TotalSeconds;
                }
                Console.WriteLine($"FATHER_SECONDS={elapsed.Elapsed.TotalSeconds:F1} HP={remaining} VERSION={observed.Version} " +
                    $"DAMAGE={observed.Damage?.Sum(entry => entry.Damage)} PARTY=" +
                    string.Join(",", team.Select(p => $"{p.OwnerId}:{p.fatherHealth}/{p.fatherMax}:{p.fatherHits}")));
                Require(elapsed.Elapsed.TotalSeconds - progressed < 120, "father-no-combat-progress");
            }
            throw new FixtureFailure(finish ? "father-kill-timeout" : "father-team-control-timeout");
        }

        void FatherSpecial(Identity target, CharacterStat skill)
            => wire.Send(new CharSecSpecAttackMessage { Identity = Actor, Target = target, Stat = (int)skill }, OwnerId);

        void FatherCast(WorkshopPlayer recipient, int nano)
            => wire.Send(new CharacterActionMessage { Identity = Actor, Target = recipient.Actor,
                Action = CharacterActionType.CastNano, Parameter2 = nano }, OwnerId);

        ConnectedCorpseObservation? FatherObserveCombat(Identity boss)
        {
            foreach (var packet in wire.ObserveFor(TimeSpan.FromMilliseconds(35)))
            {
                if (packet is ConnectedCorpseObservation corpse && corpse.DeadNpc == boss) return corpse;
                if (packet is CharacterActionMessage death && death.Identity == Actor && death.Action == CharacterActionType.Death)
                    throw new FixtureFailure($"father-fallen-{OwnerId}-hits-{fatherHits}");
                if (packet is AttackInfoMessage hit && hit.Unknown1 > 0)
                {
                    if (hit.Target == Actor) fatherHealth -= hit.Unknown1;
                    if (hit.Identity == Actor && hit.Target == boss) fatherHits++;
                }
                if (packet is HealthDamageMessage hp && hp.Identity == Actor)
                    fatherHealth = hp.Unknown1;
                if (packet is StatMessage stats && stats.Identity == Actor)
                    foreach (var stat in stats.Stats)
                    {
                        if (stat.Value1 == CharacterStat.Health) fatherHealth = (int)stat.Value2;
                        if (stat.Value1 == CharacterStat.MaxHealth) fatherMax = (int)stat.Value2;
                    }
            }
            long now = Environment.TickCount64;
            if (now >= nextFatherBrawl)
            {
                nextFatherBrawl = now + 16000;
                FatherSpecial(boss, CharacterStat.Brawl);
            }
            if (fatherHealth <= 0 || fatherMax - fatherHealth < 1200) return null;
            if (!FatherDoctor && now >= nextFatherHeal)
            {
                nextFatherHeal = now + 4500;
                FatherCast(this, SlushHeal(220));
            }
            if (now >= nextStim && Count(291043) > 0)
            {
                nextStim = now + 41000;
                wire.Send(new LookAtMessage { Identity = Actor, Target = Actor }, OwnerId);
                SendChestUse(wire, Item(291043), OwnerId);
            }
            return null;
        }

        internal void FatherClaim(WorkshopPlayer watcher, ConnectedCorpseObservation corpse)
        {
            watcher.FatherObserver(615);
            var foreign = watcher.wire.Received.OfType<ConnectedCorpseObservation>().FirstOrDefault(m => m.Identity == corpse.Identity)
                ?? watcher.wire.Wait<ConnectedCorpseObservation>(m => m.Identity == corpse.Identity, trace: false);
            Require(foreign.Identity == corpse.Identity, "father-visitor");
            int before = watcher.wire.Received.Count;
            SendChestUse(watcher.wire, corpse.Identity, watcher.OwnerId);
            watcher.Observe(1);
            Require(!watcher.wire.Received.Skip(before).OfType<InventoryUpdateMessage>().Any(m => m.BagIdentity == corpse.Identity),
                "father-foreign-corpse");
            SendChestUse(wire, corpse.Identity, OwnerId);
            var opened = wire.Wait<InventoryUpdateMessage>(m => m.BagIdentity == corpse.Identity, trace: false);
            var rows = opened.Entries;
            Console.WriteLine("FATHER_CORPSE=" + string.Join(",", rows.Select(drop => $"{drop.LowId}@{drop.Quality}")));
            Require(rows.Count(r => r.LowId == 296475) is 0 or 6 && rows.Count(r => r.LowId == 304223) is 0 or 2
                && rows.Count(r => r.LowId is not (296475 or 304223)) == 2
                && rows.All(r => r.Quality == 1 && r.LowId == r.HighId && r.LowId is 296475 or 304223 or 259904 or 304220
                    or 289557 or 294192 or 259943 or 294529 or 289433 or 274003 or 274002), "father-loot-policy");
            var drop = rows.First(r => r.LowId is not (296475 or 304223));
            var src = new Identity { Type = IdentityType.Backpack, Instance = opened.SlotnumberInMainInventory << 16 | drop.Slotnumber };
            var take = new ClientMoveItemToInventoryMessage { Identity = Actor, SourceContainer = src, TargetPlacement = 80 };
            wire.Send(take, OwnerId);
            wire.Wait<ContainerAddItemMessage>(m => m.SourceContainer == src && m.TargetPlacement == 80, trace: false);
            wire.Send(take, OwnerId);
            Observe(0.5);
            Until(() => Count(drop.LowId) == 1, "father-take-once");
            var row = inventory.LoadCarriedItems(OwnerId).Single(r => r.ContainerPlacement == 80);
            claimed.Add((row.InstanceId, drop.LowId, drop.HighId, drop.Quality));
            CheckSlushGoods();
        }

        internal void FatherAbsent()
        {
            Login(615);
            Observe(3);
            Require(Visible("Father Time") == null, "father-respawned-early");
            CheckSlushGoods();
        }

        internal void FatherClosed(string binary)
        {
            var boss = Father();
            SetDungeonSeason(binary, "off", "FATHER");
            wire.Wait<DespawnMessage>(m => m.Identity == boss.Identity, TimeSpan.FromSeconds(70), trace: false);
            Observe(1);
            Require(Visible("Father Time") == null, "father-still-active");
            CheckSlushGoods();
            Console.WriteLine("FATHER_CLOSED=REMOVED REWARD=RETAINED");
        }
    }
}
#endif
