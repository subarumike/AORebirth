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

static partial class ConnectedAcceptanceSmoke
{
    static string ValidateSkroog(string source, DisposableSchemaDatabase fixture, MySqlConnection connection,
        string root, GameDataStore data, string password, MySqlCharacterPersistenceDao inventory, MySqlInventoryRepository repository)
    {
        string scope = Environment.GetEnvironmentVariable("AO_REBIRTH_SKROOG_SCOPE") ?? "all";
        Require(scope is "all" or "levels" or "low" or "mid" or "high" or "death" or "admission", "skroog-unknown-scope");
        string binary = WinterZone(source, fixture, root);
        string artifacts = Path.Combine(ArtifactRoot(), "connected-skroog-" + fixture.FixtureId);
        SetDungeonSeason(binary, "manual", "SKROOG");
        Require(NavMeshPathfinder.TryLoad(root, 8080, out var loaded, out var failure), "skroog-navigation-" + failure);
        using var mesh = loaded!;
        WorkshopPlayer Player(int index) => new(SlushGuests[index], fixture, connection, data, password, inventory, mesh);
        foreach (var guest in SlushGuests)
        {
            WorkshopPlayer.Prepare(guest, connection, slush: true, ship: true);
            SupplyKits(repository, guest);
        }
        bool middle = scope is "all" or "mid" or "admission";
        using var visitor = Player(3);
        using var mid = Player(1);
        int firstProcess;
        using (var zone = new ConnectedEngineProcess(binary, false, fixture, root, artifactDirectory: artifacts))
        {
            firstProcess = zone.Id;
            Console.WriteLine($"SKROOG_ZONE={zone.Id} BINARY_SHA256={zone.BinarySha256}");
            if (scope is "all" or "levels" or "death")
            {
                using var lost = Player(4);
                lost.ShipAccept();
                lost.ShipEnter();
                lost.ShipDeathAndRetry();
            }
            foreach (int index in new[] { 0, 2 })
            {
                if (scope is not ("all" or "levels") && SlushGuests[index].Room != scope)
                    continue;
                using var player = Player(index);
                player.ShipAccept();
                player.ShipEnter();
                player.ShipEntryway();
                player.ShipFinish();
            }
            if (middle)
            {
                visitor.ShipReject();
                mid.ShipAccept();
                visitor.ShipAccept();
                mid.ShipEnter();
                visitor.ShipEnter();
                mid.CheckIsolation(visitor);
                mid.Reconnect(8080, "1YRS");
                mid.CheckIsolation(visitor);
                if (scope != "admission")
                    mid.ShipEntryway(visitor);
                // The entrance guard can engage the idle peer. Defeat it before
                // camping through the ordinary combat-restricted logout path.
                visitor.ClearDoor();
                visitor.Logout();
                if (scope == "admission") mid.ClearDoor();
                mid.Logout();
            }
            zone.Stop();
        }
        if (!middle || scope == "admission")
            return scope;
        using (var zone = new ConnectedEngineProcess(binary, false, fixture, root, artifactDirectory: artifacts))
        {
            Require(zone.Id != firstProcess, "skroog-zone-restart");
            Console.WriteLine($"SKROOG_RESTART={zone.Id} BINARY_SHA256={zone.BinarySha256}");
            mid.ShipEnter(resume: true);
            mid.ShipEntryway(resume: true);
            mid.ShipFinish();
            zone.Stop();
        }
        using (var zone = new ConnectedEngineProcess(binary, false, fixture, root, artifactDirectory: artifacts))
        {
            mid.ShipVerifyCooldown();
            zone.Stop();
        }
        mid.ShipAdvanceFixture();
        using (var zone = new ConnectedEngineProcess(binary, false, fixture, root, artifactDirectory: artifacts))
        {
            mid.ShipAccept();
            mid.ShipEnter();
            SetDungeonSeason(binary, "off", "SKROOG");
            mid.ShipShutdown();
            zone.Stop();
        }
        return scope;
    }

    sealed partial class WorkshopPlayer
    {
        const string ShipTask = "1YRS", ShipWait = "S8CD";
        const int Destroyer = 8080, Holes = 791;
        const string GiftAlien = "Heavily Wrapped Alien Infested Gift";
        static readonly Vector3 ShipDoor = new(828.9753f, 1.1367f, 1523.5924f);
        long shipAssigned, shipCompleted, shipCooldownStarted;
        long shipStartKills, shipStartAxp, shipStartAiLevel;
        int shipCheckpoint;
        int ShipProgress => (int)Stored(ShipTask, "Progress");
        long ShipStat(CharacterStat stat) => FixtureSql.Scalar(connection,
            $"SELECT COALESCE(MAX(StatValue),0) FROM stats WHERE Type=50000 AND Instance={OwnerId} AND StatId={(int)stat}");

        internal void ShipAccept()
        {
            StageOffline(710, data.GetPlayfieldSpawns(710).Spawns.Single(p => p.HashText == "SALE").Position);
            Login(710);
            Talk(Npc("Santa Leet").Identity, "need help", "saved your workshop");
            Window("Skroog'd", 86400);
            var info = wire.Received.OfType<QuestFullUpdateMessage>().SelectMany(m => m.Quests)
                .Last(q => q.ShortInfo.StartsWith("Skroog'd", StringComparison.Ordinal));
            Require(info.QuestActions.Any(a => a.PlayfieldId.Instance == Holes && a.Position != null
                && DistanceSquared(a.Position, new(832, 6, 1523)) < 0.1f), "skroog-marker");
            long accepted = Stored(ShipTask, "AssignedAtUtcTicks");
            Require(Active(ShipTask) && !Active(ShipWait) && ShipProgress == 0 && accepted > shipAssigned, "skroog-assignment");
            shipAssigned = accepted;
            Logout();
            shipStartKills = ShipStat(CharacterStat.InvadersKilled);
            shipStartAxp = ShipStat(CharacterStat.AlienXP);
            shipStartAiLevel = ShipStat(CharacterStat.AlienLevel);
            StageOffline(Holes, [838, 1, 1523]);
        }

        void ShipApproach()
        {
            Login(Holes);
            Observe(4.5);
            Require(DistanceSquared(position, ShipDoor) < 500, "skroog-distant-return");
            ShipWalkStraight(ShipDoor, transition: true);
        }

        void ShipWalkStraight(Vector3 point, bool transition = false)
        {
            var start = position;
            int count = (int)Math.Ceiling(Math.Sqrt(DistanceSquared(start, point)) / 2.2);
            for (int i = 1; i <= count; i++)
            {
                float ratio = (float)i / count;
                Step(new(start.X + ratio * (point.X - start.X), start.Y + ratio * (point.Y - start.Y),
                    start.Z + ratio * (point.Z - start.Z)));
                if (!transition || i != count)
                    Observe(0.62);
                if (transition && wire.Received.OfType<ZoneRedirectionMessage>().Any())
                    break;
            }
        }

        internal void ShipReject()
        {
            StageOffline(Holes, [838, 1, 1523]);
            ShipApproach();
            Observe(2);
            Require(!Active(ShipTask) && !wire.Received.OfType<ZoneRedirectionMessage>().Any(), "skroog-no-quest");
            Logout();
        }

        internal void ShipEnter(bool resume = false)
        {
            ShipApproach();
            Follow(wire.Received.OfType<ZoneRedirectionMessage>().LastOrDefault()
                ?? wire.Wait<ZoneRedirectionMessage>(trace: false), Destroyer);
            instance = ResidentInstance(Destroyer);
            Require(RaidPlayfieldIds.TryGetResource(instance, out int resource) && resource == Destroyer
                && Active(ShipTask) && Stored(ShipTask, "AssignedAtUtcTicks") == shipAssigned
                && ShipProgress == (resume ? shipCheckpoint : 0), "skroog-entry-progress");
            Require(DistanceSquared(position, new(16.876f, 1.135f, 13.625f)) < 36, "skroog-arrival");
            Observe(0.75);
            CheckSlushGoods();
            Console.WriteLine($"SKROOG_ENTER={OwnerId} INSTANCE={instance} PROGRESS={ShipProgress} RESUME={resume}");
        }

        internal void ShipDeathAndRetry()
        {
            int original = instance;
            Npc(GiftAlien);
            wire.Send(new ChatCmdMessage { Identity = Actor, Target = Identity.None, Command = "terminate" }, OwnerId);
            wire.Wait<ChatTextMessage>(m => m.Text.Contains("Self termination started", StringComparison.Ordinal), trace: false);
            wire.Wait<CharacterActionMessage>(m => m.Action == CharacterActionType.Death && m.Identity == Actor,
                TimeSpan.FromSeconds(90), trace: false);
            Follow(wire.Wait<ZoneRedirectionMessage>(trace: false), Holes);
            Require(Active(ShipTask) && ShipProgress == 0, "skroog-death-lost-task");
            Logout();
            ShipEnter();
            Require(instance != original && Npc(GiftAlien).Health > 0, "skroog-death-stale-actor");
            ClearDoor();
            Logout();
            Console.WriteLine("SKROOG_DEATH=REENTERED");
        }

        internal void ShipShutdown()
        {
            Follow(wire.Wait<ZoneRedirectionMessage>(trace: false), Holes);
            Logout();
            ShipApproach();
            Observe(2);
            Require(!wire.Received.OfType<ZoneRedirectionMessage>().Any() && Active(ShipTask), "skroog-disabled-door");
            CheckSlushGoods();
            Logout();
            CheckSlushGoods();
            Console.WriteLine("SKROOG_SHUTDOWN=EVACUATED REENTRY=DENIED REWARDS=RETAINED");
        }

        internal void ShipVerifyCooldown()
        {
            StageOffline(710, data.GetPlayfieldSpawns(710).Spawns.Single(p => p.HashText == "SALE").Position);
            Login(710);
            Require(Active(ShipWait) && Stored(ShipTask) == (int)QuestState.Completed
                && Stored(ShipWait, "AssignedAtUtcTicks") == shipCooldownStarted, "skroog-lost-cooldown");
            var santa = Npc("Santa Leet").Identity;
            OpenAreteDialogue(wire, OwnerId, santa);
            AnswerAreteDialogue(wire, OwnerId, santa, "need help");
            var menu = wire.Wait<KnuBotAnswerListMessage>(m => m.Target == santa && m.DialogOptions.Any(
                o => o.Text.Contains("workshop", StringComparison.OrdinalIgnoreCase)), trace: false);
            Require(!menu.DialogOptions.Any(o => o.Text.Contains("saved your workshop", StringComparison.OrdinalIgnoreCase)),
                "skroog-early-repeat");
            wire.Send(new KnuBotCloseChatWindowMessage { Identity = Actor, Target = santa }, OwnerId);
            CheckSlushGoods();
            Logout();
            Console.WriteLine("SKROOG_COOLDOWN=RESTARTED EARLY_OFFER=DENIED");
        }

        internal void ShipAdvanceFixture()
        {
            // Move both dates only in the disposable schema after the owned Zone process has stopped.
            long elapsed = TimeSpan.FromMinutes(21).Ticks;
            Require(Active(ShipWait) && Stored(ShipTask) == (int)QuestState.Completed, "skroog-not-cooling-down");
            FixtureSql.Execute(connection, $"UPDATE characterquests SET AssignedAtUtcTicks=AssignedAtUtcTicks-{elapsed}, " +
                $"UpdatedAtUtcTicks=UpdatedAtUtcTicks-{elapsed} WHERE CharacterId={OwnerId} AND " +
                $"((QuestId='{ShipWait}' AND AssignedAtUtcTicks={shipCooldownStarted}) OR " +
                $"(QuestId='{ShipTask}' AND UpdatedAtUtcTicks={shipCompleted}))");
            Require(Stored(ShipWait, "AssignedAtUtcTicks") == shipCooldownStarted - elapsed
                && Stored(ShipTask, "UpdatedAtUtcTicks") == shipCompleted - elapsed, "skroog-fixture-clock");
            Console.WriteLine("SKROOG_COOLDOWN=OFFLINE_CLOCK_ADVANCE MINUTES=21");
        }
    }
}
