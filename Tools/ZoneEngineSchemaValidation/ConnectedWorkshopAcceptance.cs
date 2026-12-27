using System.Net;
using System.Text.Json.Nodes;
using AORebirth.Database.Domain.Characters;
using AORebirth.World.Contracts;
using AORebirth.World.Pathfinding;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Quests;
using NavPoint = System.Numerics.Vector3;

static partial class ConnectedAcceptanceSmoke
{
    sealed record WorkshopGuest(int Owner, int Level, string Room)
    {
        internal string Account => "workshop" + Owner;
    }

    static readonly WorkshopGuest[] WorkshopGuests =
    [
        new(31001, 1, "Snowball Throwing Gallery"),
        new(31002, 100, "Gift Wrapping Room"),
        new(31003, 220, "Package Sorting Room"),
        new(31004, 100, "Factory Room"),
        new(31005, 220, "Factory Storage Room"),
        new(31006, 1, "Factory Room"),
        new(31007, 1, "No assignment")
    ];

    static string ValidateWorkshop(string source, DisposableSchemaDatabase fixture, MySqlConnection connection,
        string root, GameDataStore data, string password, MySqlCharacterPersistenceDao inventory, MySqlInventoryRepository repository)
    {
        string scope = Environment.GetEnvironmentVariable("AO_REBIRTH_WORKSHOP_ROOM") ?? "all";
        Require(scope is "all" or "reconcile" or "outstanding" or "admission" or "gallery" or "wrapping" or "sorting" or "factory" or "escort" or "escort-loss" or "death" or "boss",
            "workshop-unknown-scope");
        bool Run(string room) => scope == "all" || scope == room
            || scope == "reconcile" && room is "boss" or "sorting"
            || scope == "outstanding" && room is "wrapping" or "boss" or "sorting" or "factory" or "escort";
        Console.WriteLine($"WORKSHOP_SCOPE={scope}");
        string binary = WinterZone(source, fixture, root);
        string artifacts = Path.Combine(ArtifactRoot(), "connected-workshop-" + fixture.FixtureId);
        void SetSeason(string mode) => SetDungeonSeason(binary, mode, "WORKSHOP");
        SetSeason("manual");
        Require(NavMeshPathfinder.TryLoad(root, 6028, out var navigation, out _), "workshop-navigation-load");
        using var nav = navigation!;
        var guests = WorkshopGuests.ToArray();
        if (scope == "escort-loss") guests[4] = guests[4] with { Level = 100 };
        WorkshopPlayer Player(int index) => new(guests[index], fixture, connection, data, password, inventory, nav);

        // Only disposable, offline fixture state. No flags, keys, quest progress, rewards or GM commands are seeded.
        foreach (var guest in guests)
            WorkshopPlayer.Prepare(guest, connection);
        // Standard treatment kits and First Aid stims, used through the same wire actions as Arete.
        foreach (var guest in new[] { guests[1], guests[3], guests[4] })
            SupplyKits(repository, guest);
        foreach (var guest in new[] { WorkshopGuests[0], WorkshopGuests[2] })
        {
            int first = repository.LeaseInstanceIdBlock(30);
            for (int i = 0; i < 30; i++)
                repository.Insert(new ItemInstanceRecord
                {
                    InstanceId = first + i, ContainerType = (int)IdentityType.Inventory, ContainerInstance = guest.Owner,
                    ContainerPlacement = 64 + i, ItemType = 0xC76D, LowId = 43384, HighId = 43384,
                    Quality = 1, StackCount = 1, Source = AORebirth.Enums.ItemSource.Loot
                });
        }

        using var gallery = Player(0);
        using var wrapping = Player(1);
        var failures = new List<string>();
        bool Attempt(string name, WorkshopPlayer participant, Action journey)
        {
            Console.WriteLine($"WORKSHOP_BEGIN={name}");
            try
            {
                journey();
                Console.WriteLine($"WORKSHOP_END={name} RESULT=PASS");
                return true;
            }
            catch (Exception error) when (error is FixtureFailure or TimeoutException or IOException or InvalidOperationException)
            {
                participant.Dispose();
                failures.Add(name + "/" + error.Message);
                Console.Error.WriteLine($"WORKSHOP_END={name} RESULT=FAIL ERROR={error.Message}");
                return false;
            }
        }
        string Result()
        {
            if (failures.Count > 0) throw new FixtureFailure("workshop-journeys-failed " + string.Join(" | ", failures));
            return scope;
        }
        void Exercise(string name, int index, Action<WorkshopPlayer> task)
        {
            if (!Run(name)) return;
            using var player = Player(index);
            Attempt(name, player, () =>
            {
                player.Assign();
                player.Enter();
                task(player);
                if (name == "death") return;
                player.ReturnAndClaim();
                player.Leave();
            });
        }
        void Activities()
        {
            Exercise("sorting", 2, p => p.Sorting());
            Exercise("factory", 3, p => p.Factory());
            if (scope == "escort-loss") Exercise("escort-loss", 4, p => p.Escort(loseFirst: true));
            else Exercise("escort", 4, p => p.Escort());
            Exercise("death", 5, p => p.Die());
        }
        int firstProcess;
        bool galleryDone = false, wrappingDone = false;
        using (var zone = new ConnectedEngineProcess(binary, false, fixture, root, artifactDirectory: artifacts))
        {
            firstProcess = zone.Id;
            Console.WriteLine($"WORKSHOP_ZONE={zone.Id} BINARY_SHA256={zone.BinarySha256}");
            if (Run("admission"))
            {
                using var denied = Player(6);
                Attempt("denied", denied, denied.WithoutAssignment);
            }
            bool entered = (Run("gallery") || Run("admission")) && Attempt("gallery-assign", gallery, gallery.Assign);
            bool peer = (Run("wrapping") || Run("admission") || Run("boss")) && Attempt("wrapping-assign", wrapping, wrapping.Assign);
            entered = entered && Attempt("gallery-enter", gallery, gallery.Enter);
            peer = peer && Attempt("wrapping-enter", wrapping, wrapping.Enter);
            if (Run("admission") && entered && peer)
            {
                entered = Attempt("isolation", gallery, () =>
                {
                    gallery.CheckIsolation(wrapping);
                    gallery.Reconnect();
                    gallery.CheckIsolation(wrapping);
                });
            }
            if (scope == "admission")
            {
                if (entered) Attempt("gallery-logout", gallery, gallery.Logout);
                if (peer) Attempt("wrapping-logout", wrapping, wrapping.Logout);
            }
            if (Run("gallery") && entered) galleryDone = Attempt("gallery", gallery, () =>
            {
                gallery.Gallery();
                gallery.ReturnAndClaim();
                gallery.Leave();
            });
            if ((Run("wrapping") || Run("boss")) && peer) wrappingDone = Attempt("wrapping", wrapping, () =>
            {
                wrapping.Wrapping();
                wrapping.ReturnAndClaim();
                wrapping.Logout();
            });
            if (!Run("boss")) Activities();
            zone.Stop();
        }

        if (!Run("boss")) return Result();
        using (var zone = new ConnectedEngineProcess(binary, false, fixture, root, artifactDirectory: artifacts))
        {
            Require(zone.Id != firstProcess, "workshop-zone-restart");
            Console.WriteLine($"WORKSHOP_RESTART={zone.Id} BINARY_SHA256={zone.BinarySha256}");
            if (wrappingDone) Attempt("boss", wrapping, () => { wrapping.Resume(); wrapping.Boss(); });
            Activities();
            if (galleryDone) Attempt("shutdown", gallery, () =>
            {
                gallery.Resume();
                SetSeason("off");
                gallery.Shutdown();
            });
            zone.Stop();
        }
        return Result();
    }

    static void SetDungeonSeason(string binary, string mode, string label)
    {
        string path = Path.Combine(Path.GetDirectoryName(binary)!, "Config", "Gameplay.json");
        var config = JsonNode.Parse(File.ReadAllBytes(path))!;
        var events = config["events"]!;
        events["halloween"]!["enabled"] = false;
        var master = events["seasonal"]!["christmas_all"]!;
        master["categories"]!["christmas_quests"] = true;
        master["mode"] = mode;
        File.WriteAllText(path + ".tmp", config.ToJsonString());
        File.Move(path + ".tmp", path, true);
        Console.WriteLine($"{label}_MODE={mode}");
    }

    static void SupplyKits(MySqlInventoryRepository repository, WorkshopGuest guest)
    {
        int first = repository.LeaseInstanceIdBlock(2);
        for (int i = 0; i < 2; i++)
            repository.Insert(new ItemInstanceRecord
            {
                InstanceId = first + i, ContainerType = (int)IdentityType.Inventory, ContainerInstance = guest.Owner,
                ContainerPlacement = 70 + i, ItemType = 0xC76D, LowId = i == 0 ? 291082 : 291043,
                HighId = i == 0 ? 291083 : 291044, Quality = i == 0 ? Math.Clamp(guest.Level / 2, 1, 100) : Math.Min(200, guest.Level),
                StackCount = i == 0 ? 50 : 25, Source = AORebirth.Enums.ItemSource.Loot
            });
    }

    sealed partial class WorkshopPlayer(WorkshopGuest guest, DisposableSchemaDatabase fixture, MySqlConnection connection,
        GameDataStore data, string password, MySqlCharacterPersistenceDao inventory, NavMeshPathfinder nav) : IDisposable
    {
        const int Workshop = 6028;
        const int Meetmedere = 565;
        const int WrappedGift = 301742;
        static readonly Vector3 Entrance = new(1555.4915f, 31.4064f, 2718.4285f);
        static readonly Vector3 Exit = new(198.9563f, 0.99645f, 20.27253f);
        int OwnerId => guest.Owner;
        Identity Actor => ChestCharacter(OwnerId);
        ConnectedWireClient wire = null!;
        ZoneLoginMessage ticket = null!;
        Vector3 position = default!;
        int instance;
        int retainedReward;

        internal static void Prepare(WorkshopGuest guest, MySqlConnection connection, bool slush = false, bool ship = false)
        {
            int level = guest.Level;
            int skill = level switch { 220 => 2200, 100 => 800, 25 => 250, _ => 10 };
            int ability = level switch { 220 => 780, 100 => 300, 25 => 78, _ => 6 };
            var stats = new Dictionary<CharacterStat, int>
            {
                [CharacterStat.Level] = level,
                [CharacterStat.TitleLevel] = level switch { 220 => 7, 100 => 4, 25 => 2, _ => 1 },
                [CharacterStat.Profession] = 2, // Martial artist with ordinary unarmed attacks
                [CharacterStat.ResurrectDest] = ship ? 791 : slush ? 665 : Meetmedere,
                [CharacterStat.SavePointX] = ship ? 83800 : slush ? 91500 : 156000,
                [CharacterStat.SavePointY] = ship ? 100 : slush ? 2200 : 3200,
                [CharacterStat.SavePointZ] = ship ? 152300 : slush ? 169000 : 271900,
                [CharacterStat.Strength] = ability, [CharacterStat.Stamina] = ability,
                [CharacterStat.Agility] = ability, [CharacterStat.Intelligence] = ability,
                [CharacterStat.Sense] = ability, [CharacterStat.Psychic] = ability,
                [CharacterStat.BodyDevelopment] = level switch { 220 => 1800, 100 => 700, 25 => 175, _ => 7 },
                [CharacterStat.FirstAid] = level == 100 ? 800 : skill * 3 / 4, [CharacterStat.Treatment] = skill * 3 / 4,
                [CharacterStat.DMSModifier] = level * 2, [CharacterStat.HealDelta] = level / 2,
                [CharacterStat.CriticalIncrease] = level / 6,
                [CharacterStat.Health] = 40 + level * 50, [CharacterStat.MaxHealth] = 40 + level * 50,
                [CharacterStat.NanoPool] = skill / 2, [CharacterStat.CurrentNano] = 29 + level * 15,
                [CharacterStat.MartialArts] = skill, [CharacterStat.PhysicalInit] = skill * 3 / 4,
                [CharacterStat.MeleeDamageModifier] = level * 2,
                [CharacterStat.RunSpeed] = 100 + level * 5,
                [CharacterStat.DodgeRanged] = skill, [CharacterStat.EvadeClsC] = skill, [CharacterStat.DuckExp] = skill
            };
            if (slush && level >= 25)
                stats[CharacterStat.Brawl] = stats[CharacterStat.Dimach] = skill * 3 / 4;
            if (slush && SlushHeal(level) is > 0)
            {
                stats[CharacterStat.SensoryImprovement] = stats[CharacterStat.BiologicalMetamorphosis] =
                    stats[CharacterStat.NanoCInit] = skill * 3 / 4;
                FixtureSql.Execute(connection,
                    $"INSERT INTO charactersuploadednanos (CharacterId,NanoId) VALUES ({guest.Owner},{SlushHeal(level)})");
            }
            foreach (var ac in new[] { CharacterStat.ProjectileAC, CharacterStat.MeleeAC, CharacterStat.EnergyAC,
                CharacterStat.ChemicalAC, CharacterStat.RadiationAC, CharacterStat.ColdAC, CharacterStat.PoisonAC, CharacterStat.FireAC })
                stats[ac] = (level - 1) * 40;
            foreach (var (stat, value) in stats)
                FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{guest.Owner},{(int)stat},{value}) ON DUPLICATE KEY UPDATE StatValue={value}");
        }

        long Stored(string key, string column = "State") => FixtureSql.Scalar(connection,
            $"SELECT COALESCE(MAX({column}),-1) FROM characterquests WHERE CharacterId={OwnerId} AND QuestId='{key}'");
        bool Active(string key) => Stored(key) == (int)QuestState.Active;
        int Count(int template) => inventory.LoadCarriedItems(OwnerId).Count(row => row.LowId == template);
        Identity Item(int template) => new() { Type = IdentityType.Inventory,
            Instance = inventory.LoadCarriedItems(OwnerId).Single(row => row.LowId == template).ContainerPlacement };

        void StageOffline(int field, float[] point)
        {
            Require(FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM characters c JOIN login l ON c.Id=l.Id JOIN stats s ON s.Instance=c.Id AND s.Type=50000 WHERE c.Id={OwnerId} AND c.Online=0 AND l.GM=0 AND s.StatId={(int)CharacterStat.GmLevel} AND s.StatValue=0") == 1,
                "workshop-fixture-offline-nongm");
            SeedDreadlochLocation(connection, field, point, OwnerId);
        }

        void Login(int field)
        {
            ticket = Authorize(fixture, password, guest.Account, OwnerId);
            Attach(field);
        }

        void Attach(int field)
        {
            wire = EnterChestTicket(ticket, fixture.ZonePort, observeCorpsePrefixes: true);
            wire.ObserveDespawns = true;
            wire.ReceiveWhileMoving();
            int actual = wire.Received.OfType<PlayfieldAnarchyFMessage>().Last().PlayfieldId2.Instance;
            Require(actual == field, $"workshop-expected-field-{field}-got-{actual}");
            position = (wire.Received.OfType<SimpleCharFullUpdateMessage>().LastOrDefault(m => m.Identity == Actor)
                ?? wire.Wait<SimpleCharFullUpdateMessage>(m => m.Identity == Actor, trace: false)).Coordinates;
            Console.WriteLine($"WORKSHOP_PLAYER={OwnerId} FIELD={field} LEVEL={guest.Level} POSITION={position.X:F1},{position.Y:F1},{position.Z:F1}");
        }

        void Follow(ZoneRedirectionMessage redirect, int field)
        {
            Require(redirect.ServerIpAddress.Equals(IPAddress.Loopback) && redirect.ServerPort == fixture.ZonePort,
                "workshop-unowned-redirect");
            wire.Dispose();
            Attach(field);
        }

        void Observe(double seconds)
        {
            foreach (var _ in wire.ObserveFor(TimeSpan.FromSeconds(seconds))) { }
        }

        void Step(Vector3 point)
        {
            MoveArete(wire, OwnerId, point);
            position = point;
        }

        void Walk(Vector3 point, float stopWithin = 2f)
        {
            if (DistanceSquared(position, point) <= stopWithin * stopWithin) return;
            var start = new NavPoint(position.X, position.Y, position.Z);
            var goal = new NavPoint(point.X, point.Y, point.Z);
            float angle = MathF.Atan2(position.Z - point.Z, position.X - point.X);
            var route = new List<NavPoint>();
            foreach (float radius in new[] { 0.85f, 0.6f, 0.35f, 0f })
                for (int i = 0; i < (radius == 0 ? 1 : 16); i++)
                {
                    float direction = angle + MathF.PI * i / 8;
                    var sample = goal + new NavPoint(MathF.Cos(direction), 0, MathF.Sin(direction)) * (radius * stopWithin);
                    if (!nav.TrySnap(sample, 1.6f, out var feet) || NavPoint.Distance(feet, goal) > stopWithin
                        || !nav.TryFindPath(start, feet, route) || route.Count == 0 || NavPoint.Distance(route[^1], feet) >= 0.75f)
                        continue;
                    position = WalkArete(wire, OwnerId, nav, position, new Vector3(feet.X, feet.Y, feet.Z), 0.15f,
                        contact == "Factory Supervisor" ? WaitForMineRoot : null);
                    return;
                }
            throw new FixtureFailure($"workshop-no-approach from={start} to={goal} reach={stopWithin} result={nav.LastOutcome}");
        }

        void Talk(Identity npc, params string[] answers)
        {
            Console.WriteLine($"WORKSHOP_DIALOGUE={OwnerId}/{string.Join("/", answers)}");
            OpenAreteDialogue(wire, OwnerId, npc);
            foreach (string answer in answers)
                AnswerAreteDialogue(wire, OwnerId, npc, answer);
            wire.Send(new KnuBotCloseChatWindowMessage { Identity = Actor, Target = npc }, OwnerId);
        }

        internal void Assign()
        {
            Console.WriteLine($"WORKSHOP_ASSIGN={guest.Room} OWNER={OwnerId}");
            StageOffline(710, data.GetPlayfieldSpawns(710).Spawns.Single(p => p.HashText == "SALE").Position);
            Login(710);
            Talk(Npc("Santa Leet").Identity, "need help", "workshop");
            Window("Investigate Santa", 86400);
            Require(Active("8HQ8") && !Active("15UR"), "workshop-assignment");
            Logout();
            StageOffline(Meetmedere, [1559, 32, 2719]);
        }

        void Approach()
        {
            Login(Meetmedere);
            // The login after retiring a private floor starts on the return point.
            // Send a normal movement update to the exterior starting position before
            // waiting through the maximum four seconds of zone grace.
            Step(new Vector3(1560.5f, 31.2f, 2719));
            Observe(4.5);
            Require(!wire.Received.OfType<ZoneRedirectionMessage>().Any(), "workshop-redirect-on-arrival");
            Step(new Vector3(1560, 31.2f, 2719));
            Observe(0.6);
            Step(new Vector3(1558, 31.65f, 2719));
            Observe(0.7);
            Require(!wire.Received.OfType<ZoneRedirectionMessage>().Any(), "workshop-premature-crossing");
            Step(Entrance);
        }

        internal void WithoutAssignment()
        {
            StageOffline(Meetmedere, [1559, 32, 2719]);
            Approach();
            Observe(3);
            Require(!wire.Received.OfType<ZoneRedirectionMessage>().Any() && !Active("8HQ8") && !Active("15UR"),
                "workshop-unauthorized-entry");
            Logout();
            Console.WriteLine("WORKSHOP_NO_ASSIGNMENT=DENIED");
        }

        internal void Enter()
        {
            Approach();
            var redirect = wire.ObserveFor(TimeSpan.FromSeconds(30)).OfType<ZoneRedirectionMessage>().FirstOrDefault()
                ?? throw new FixtureFailure($"workshop-door-timeout player={OwnerId} assignment={Active("8HQ8")}"
                    + $" followup={Active("15UR")} progress={Progress} corrections={wire.Received.OfType<N3TeleportMessage>().Count()}");
            Follow(redirect, Workshop);
            instance = ResidentInstance();
            Require(RaidPlayfieldIds.TryGetResource(instance, out int resource) && resource == Workshop,
                "workshop-private-playfield-" + instance);
            Require(Active("8HQ8") || Active("15UR"), "workshop-entry-consumed-window");
            Npc("Master Elevator");
        }

        int ResidentInstance(int expected = Workshop)
        {
            // A transfer rebinds the resident character. Its SQL position may still be the last checkpoint.
#if MISSION_CHEST_CONNECTED_TESTS
            return int.Parse(WaitForTeamWorldStatus(fixture, world => world.GetProperty("leases").EnumerateArray()
                .Where(lease => lease.GetProperty("character").GetInt32() == OwnerId
                    && lease.GetProperty("state").GetString() == "InPlay" && !lease.GetProperty("linkDead").GetBoolean())
                .Select(lease => lease.GetProperty("playfield").GetInt32())
                .Where(id => RaidPlayfieldIds.TryGetResource(id, out int resource) && resource == expected)
                .Select(id => id.ToString()).SingleOrDefault(), "workshop-resident-instance"));
#else
            throw new FixtureFailure("workshop-requires-connected-chest-wrapper");
#endif
        }

        internal void CheckIsolation(WorkshopPlayer peer)
        {
            Observe(0.5);
            peer.Observe(0.5);
            Require(instance != peer.instance && !wire.Received.OfType<SimpleCharFullUpdateMessage>().Any(m => m.Identity == peer.Actor)
                && !peer.wire.Received.OfType<SimpleCharFullUpdateMessage>().Any(m => m.Identity == Actor), "workshop-solo-isolation");
            Console.WriteLine($"WORKSHOP_ISOLATION={instance}/{peer.instance}");
        }

        internal void Reconnect(int expected = Workshop, string quest = "8HQ8")
        {
            wire.Dispose();
#if MISSION_CHEST_CONNECTED_TESTS
            WaitForTeamWorldStatus(fixture, world => world.GetProperty("leases").EnumerateArray().Any(lease =>
                lease.GetProperty("character").GetInt32() == OwnerId && lease.GetProperty("linkDead").GetBoolean())
                ? "link-dead" : null, "workshop-linkdead");
#endif
            ticket = Authorize(fixture, password, guest.Account, OwnerId, awaitLoginOnlineClear: false);
            Attach(expected);
            Require(ResidentInstance(expected) == instance && Active(quest), "workshop-reconnect-instance");
            if (expected == Workshop) Npc("Master Elevator");
            Console.WriteLine($"WORKSHOP_RECONNECT={OwnerId} INSTANCE={instance}");
        }

        internal void Logout()
        {
            ChestLogout(wire, connection, OwnerId);
            wire.Dispose();
        }

        public void Dispose() => wire?.Dispose();
    }
}
