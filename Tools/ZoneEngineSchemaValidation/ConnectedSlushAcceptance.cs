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
    static readonly WorkshopGuest[] SlushGuests =
    [
        new(31011, 25, "low"), new(31012, 100, "mid"), new(31013, 220, "high"),
        new(31014, 100, "visitor"), new(31015, 100, "death")
    ];

    static string ValidateSlush(string source, DisposableSchemaDatabase fixture, MySqlConnection connection,
        string root, GameDataStore data, string password, MySqlCharacterPersistenceDao inventory, MySqlInventoryRepository repository)
    {
        string scope = Environment.GetEnvironmentVariable("AO_REBIRTH_SLUSH_SCOPE") ?? "all";
        Require(scope is "all" or "low" or "mid" or "high" or "death" or "admission", "slush-unknown-scope");
        Console.WriteLine($"SLUSH_SCOPE={scope}");
        string binary = WinterZone(source, fixture, root);
        string artifacts = Path.Combine(ArtifactRoot(), "connected-slush-" + fixture.FixtureId);
        SetDungeonSeason(binary, "manual", "SLUSH");
        Require(NavMeshPathfinder.TryLoad(root, 8070, out var loaded, out var failure), "slush-navigation-load-" + failure);
        using var mesh = loaded!;
        WorkshopPlayer Player(int index) => new(SlushGuests[index], fixture, connection, data, password, inventory, mesh);
        foreach (var guest in SlushGuests)
        {
            // Offline, disposable non-GM characters. No dungeon state or drops are seeded.
            WorkshopPlayer.Prepare(guest, connection, slush: true);
            SupplyKits(repository, guest);
            if (guest.Room == "low")
            {
                int next = repository.LeaseInstanceIdBlock(28);
                for (int slot = 64; slot < 94; slot++)
                {
                    if (slot is 70 or 71)
                        continue;
                    repository.Insert(new ItemInstanceRecord
                    {
                        InstanceId = next++, ContainerType = (int)IdentityType.Inventory, ContainerInstance = guest.Owner,
                        ContainerPlacement = slot, ItemType = 0xC76D, LowId = 43384, HighId = 43384,
                        Quality = 1, StackCount = 1, Source = AORebirth.Enums.ItemSource.Loot
                    });
                }
            }
        }

        bool middle = scope is "all" or "mid" or "admission";
        using var visitor = Player(3);
        using var mid = Player(1);
        int firstProcess;
        using (var zone = new ConnectedEngineProcess(binary, false, fixture, root, artifactDirectory: artifacts))
        {
            firstProcess = zone.Id;
            Console.WriteLine($"SLUSH_ZONE={zone.Id} BINARY_SHA256={zone.BinarySha256}");
            if (scope is "all" or "death")
            {
                using var lost = Player(4);
                lost.SlushDeathAndRetry();
            }
            if (scope is "all" or "low" or "high")
            {
                foreach (int index in new[] { 0, 2 })
                {
                    if (scope != "all" && SlushGuests[index].Room != scope) continue;
                    using var player = Player(index);
                    player.SlushAccept();
                    player.SlushEnter();
                    player.SlushFirstSection();
                    player.SlushFinish();
                }
            }
            if (middle)
            {
                mid.SlushAccept();
                mid.SlushDenyTeammate(visitor);
                mid.Logout();
                visitor.SlushAccept();
                mid.SlushLoginOutside();
                mid.SlushInvite(visitor);
                mid.SlushEnter(attached: true);
                visitor.SlushEnter(attached: true);
                mid.CheckIsolation(visitor);
                mid.Reconnect(8070, "H03B");
                mid.CheckIsolation(visitor);
                mid.SlushCheckTeam(visitor);
                if (scope != "admission") mid.SlushFirstSection(visitor);
                mid.SlushDisband(visitor);
                visitor.Logout();
                mid.Logout();
            }
            zone.Stop();
        }
        if (!middle || scope == "admission") return scope;
        using (var zone = new ConnectedEngineProcess(binary, false, fixture, root, artifactDirectory: artifacts))
        {
            Require(zone.Id != firstProcess, "slush-zone-restart");
            Console.WriteLine($"SLUSH_RESTART={zone.Id} BINARY_SHA256={zone.BinarySha256}");
            mid.SlushEnter(resume: true);
            mid.SlushFinish();
            zone.Stop();
        }
        using (var zone = new ConnectedEngineProcess(binary, false, fixture, root, artifactDirectory: artifacts))
        {
            mid.SlushCheckCooldown();
            zone.Stop();
        }
        mid.SlushAdvanceFixture();
        using (var zone = new ConnectedEngineProcess(binary, false, fixture, root, artifactDirectory: artifacts))
        {
            mid.SlushAccept(repeat: true);
            mid.SlushEnter();
            SetDungeonSeason(binary, "off", "SLUSH");
            mid.SlushShutdown();
            zone.Stop();
        }
        return scope;
    }

    sealed partial class WorkshopPlayer
    {
        // Ordinary uploaded MA heals for the solo builds. These are
        // player loadout, never consumable grants or server-side encounter buffs.
        static int SlushHeal(int level) => level switch
        {
            100 => 82031,  // Greater Restore Essence
            25 => 82033,   // Restore Essence
            220 => 82030,  // Enlightened Aura of Healing
            _ => 0
        };

        const string Dig = "H03B";
        const string DigCooldown = "S7CD";
        long digCompleted;
        long digCooldownStarted;

        internal void SlushCheckCooldown()
        {
            StageOffline(710, data.GetPlayfieldSpawns(710).Spawns.Single(p => p.HashText == "SALE").Position);
            Login(710);
            Require(Active(DigCooldown) && !Active(Dig) && Stored(DigCooldown, "AssignedAtUtcTicks") == digCooldownStarted,
                "slush-cooldown-restart");
            var santa = Npc("Santa Leet").Identity;
            OpenAreteDialogue(wire, OwnerId, santa);
            AnswerAreteDialogue(wire, OwnerId, santa, "need help");
            var menu = wire.Wait<KnuBotAnswerListMessage>(m => m.Target == santa && m.DialogOptions.Any(
                o => o.Text.Contains("workshop", StringComparison.OrdinalIgnoreCase)), trace: false);
            Require(!menu.DialogOptions.Any(o => o.Text.Contains("opening the presents", StringComparison.OrdinalIgnoreCase)),
                "slush-early-repeat");
            wire.Send(new KnuBotCloseChatWindowMessage { Identity = Actor, Target = santa }, OwnerId);
            CheckSlushGoods();
            Logout();
            Console.WriteLine("SLUSH_COOLDOWN=RESTARTED EARLY_OFFER=DENIED");
        }

        internal void SlushAdvanceFixture()
        {
            // Only in the disposable fixture, with Zone stopped. Shift both timestamps
            // rather than deleting the cooldown or editing mission state/progress.
            long elapsed = TimeSpan.FromMinutes(21).Ticks;
            Require(Active(DigCooldown) && Stored(Dig) == (int)QuestState.Completed, "slush-not-cooling-down");
            FixtureSql.Execute(connection, $"UPDATE characterquests SET AssignedAtUtcTicks=AssignedAtUtcTicks-{elapsed}, " +
                $"UpdatedAtUtcTicks=UpdatedAtUtcTicks-{elapsed} WHERE CharacterId={OwnerId} AND " +
                $"((QuestId='{DigCooldown}' AND AssignedAtUtcTicks={digCooldownStarted}) OR " +
                $"(QuestId='{Dig}' AND UpdatedAtUtcTicks={digCompleted}))");
            Require(Stored(DigCooldown, "AssignedAtUtcTicks") == digCooldownStarted - elapsed
                && Stored(Dig, "UpdatedAtUtcTicks") == digCompleted - elapsed, "slush-fixture-clock");
            Console.WriteLine("SLUSH_COOLDOWN=OFFLINE_CLOCK_ADVANCE MINUTES=21");
        }
        const int Shores = 665;
        const int Cave = 8070;
        static readonly Vector3 DigGate = new(903.74054f, 18.28613f, 1698.6011f);
        static readonly Vector3 FirstLanding = new(200.8f, 6.02f, 55.8f);
        static readonly Vector3 DigExit = new(200.79849f, 6.0202f, 52.95699f);
        long slushAssigned;
        int slushCheckpoint;
        int stageLevel;
        int SlushProgress => (int)Stored(Dig, "Progress");
        int PlayerLevel() => (int)FixtureSql.Scalar(connection,
            $"SELECT StatValue FROM stats WHERE Type=50000 AND Instance={OwnerId} AND StatId={(int)CharacterStat.Level}");

        internal void SlushAccept(bool repeat = false)
        {
            Console.WriteLine($"SLUSH_ASSIGN={guest.Room} OWNER={OwnerId} LEVEL={guest.Level} REPEAT={repeat}");
            StageOffline(710, data.GetPlayfieldSpawns(710).Spawns.Single(p => p.HashText == "SALE").Position);
            Login(710);
            int mark = wire.Received.Count;
            Talk(Npc("Santa Leet").Identity, "need help", "opening the presents");
            Window("Slush to Slush", 86400);
            var info = wire.Received.Skip(mark).OfType<QuestFullUpdateMessage>().SelectMany(m => m.Quests)
                .Last(q => q.ShortInfo.StartsWith("Slush to Slush", StringComparison.Ordinal));
            Require(info.QuestActions.Any(a => a.PlayfieldId.Instance == Shores && a.Position != null
                && DistanceSquared(a.Position, new(904, 0, 1693)) < 0.1f && a.Version == 1
                && a.UnknownId2.Instance == 0x41464445) && info.Flags == 1026 && info.Unknown24 == 105435,
                "slush-incorrect-waypoint-or-target");
            long accepted = Stored(Dig, "AssignedAtUtcTicks");
            Require(Active(Dig) && SlushProgress == 0 && accepted > slushAssigned, "slush-quest-assignment");
            slushAssigned = accepted;
            Logout();
            StageOffline(Shores, [903.7f, 18.30f, 1702.6f]);
        }

        void SlushApproach()
        {
            Observe(4.5); // Wait outside the maximum return grace. Approach from the original exterior landing.
            Require(DistanceSquared(position, DigGate) is > 5 and < 500, "slush-distant-return-" + position.X);
            int count = (int)Math.Ceiling(Math.Sqrt(DistanceSquared(position, DigGate)) / 2.5);
            var start = position;
            for (int step = 1; step <= count; step++)
            {
                float ratio = (float)step / count;
                Step(new Vector3(start.X + (DigGate.X - start.X) * ratio, start.Y + (DigGate.Y - start.Y) * ratio,
                    start.Z + (DigGate.Z - start.Z) * ratio));
                if (step != count) Observe(0.65);
                if (wire.Received.OfType<ZoneRedirectionMessage>().Any()) break;
            }
        }

        internal void SlushLoginOutside() => Login(Shores);

        internal void SlushInvite(WorkshopPlayer peer)
        {
            peer.Login(Shores);
            // The joining client's own initial update can precede World presence.
            // Require a fresh view of the invitee on the leader's connection.
            if (!wire.Received.OfType<SimpleCharFullUpdateMessage>().Any(m => m.Identity == peer.Actor))
                wire.Wait<SimpleCharFullUpdateMessage>(m => m.Identity == peer.Actor, trace: false);
            peer.Observe(1);
#if MISSION_CHEST_CONNECTED_TESTS
            FormWorldKillXpTeam(wire, peer.wire, OwnerId, peer.OwnerId);
#else
            throw new FixtureFailure("slush-requires-connected-chest-wrapper");
#endif
        }

        internal void SlushCheckTeam(WorkshopPlayer peer)
        {
            // This is a fresh connection. The roster must survive transfer and link loss.
            if (!wire.Received.OfType<TeamMemberMessage>().Any(m => m.Member == peer.Actor))
                wire.Wait<TeamMemberMessage>(m => m.Member == peer.Actor, TimeSpan.FromSeconds(10), trace: false);
            Console.WriteLine($"SLUSH_TEAM=RECONNECTED LEADER={OwnerId} MEMBER={peer.OwnerId}");
        }

        internal void SlushDisband(WorkshopPlayer peer)
        {
            peer.wire.Send(new CharacterActionMessage { Identity = peer.Actor, Action = CharacterActionType.LeaveTeam }, peer.OwnerId);
            wire.Wait<CharacterActionMessage>(m => m.Action == CharacterActionType.TeamMemberLeft
                && m.Target == peer.Actor, TimeSpan.FromSeconds(10), trace: false);
            Require(Active(Dig) && peer.SlushProgress == (peer.slushAssigned == 0 ? -1 : 0), "slush-shared-progress");
        }

        internal void SlushDenyTeammate(WorkshopPlayer peer)
        {
            Login(Shores);
            peer.StageOffline(Shores, [903.7f, 18.30f, 1702.6f]);
            SlushInvite(peer);
            peer.SlushApproach();
            peer.Observe(3);
            Require(!peer.Active(Dig) && !peer.wire.Received.OfType<ZoneRedirectionMessage>().Any(), "slush-entered-unassigned");
            SlushDisband(peer);
            peer.Logout();
            Console.WriteLine("SLUSH_NO_QUEST=DENIED TEAMMATE=ASSIGNED");
        }

        internal void SlushEnter(bool resume = false, bool attached = false)
        {
            stageLevel = (int)Math.Round(PlayerLevel() * 1.05, MidpointRounding.AwayFromZero);
            if (!attached) Login(Shores);
            SlushApproach();
            var redirect = wire.Received.OfType<ZoneRedirectionMessage>().LastOrDefault()
                ?? wire.Wait<ZoneRedirectionMessage>(trace: false);
            Follow(redirect, Cave);
            instance = ResidentInstance(Cave);
            Require(RaidPlayfieldIds.TryGetResource(instance, out int resource) && resource == Cave
                && Active(Dig) && Stored(Dig, "AssignedAtUtcTicks") == slushAssigned
                && SlushProgress == (resume ? slushCheckpoint : 0), "slush-entry-window");
            Require(DistanceSquared(position, FirstLanding) < 36, $"slush-entry-position {position.X}/{position.Y}/{position.Z}");
            Observe(0.75);
            CheckSlushGoods();
            Console.WriteLine($"SLUSH_ENTER={OwnerId} INSTANCE={instance} PROGRESS={SlushProgress} RESUME={resume}");
            if (resume) SlushFirstSection(replay: true);
        }

        internal void SlushShutdown()
        {
            Follow(wire.Wait<ZoneRedirectionMessage>(trace: false), Shores);
            CheckSlushGoods();
            Logout();
            Login(Shores);
            SlushApproach();
            Observe(3);
            Require(!wire.Received.OfType<ZoneRedirectionMessage>().Any() && Active(Dig), "slush-disabled-door");
            CheckSlushGoods();
            Logout();
            Console.WriteLine("SLUSH_SHUTDOWN=EVACUATED REENTRY=DENIED REWARDS=RETAINED");
        }

        internal void SlushDeathAndRetry()
        {
            SlushAccept();
            SlushEnter();
            int original = instance;
            Npc("Dust Brigade Excavator");
            // The ordinary one-minute command goes through the character death and
            // resurrection services without depending on proc rolls or regeneration.
            wire.Send(new ChatCmdMessage { Identity = Actor, Target = Identity.None, Command = "terminate" }, OwnerId);
            wire.Wait<ChatTextMessage>(m => m.Text.Contains("Self termination started", StringComparison.Ordinal), trace: false);
            wire.Wait<CharacterActionMessage>(m => m.Action == CharacterActionType.Death && m.Identity == Actor,
                TimeSpan.FromSeconds(90), trace: false);
            Follow(wire.Wait<ZoneRedirectionMessage>(trace: false), Shores);
            Require(Active(Dig) && SlushProgress == 0, "slush-death-lost-assignment");
            Logout();
            SlushEnter();
            var fresh = Npc("Dust Brigade Excavator");
            Require(instance != original && fresh.Health > 0 && fresh.HealthDamage == 0, "slush-death-stale-actor");
            Observe(4.5);
            Step(DigExit);
            Follow(wire.Wait<ZoneRedirectionMessage>(trace: false), Shores);
            Require(Active(Dig) && SlushProgress == 0, "slush-early-exit");
            Logout();
            Console.WriteLine($"SLUSH_DEATH=RESPAWNED VIA=TERMINATE RETRY=FRESH EARLY_EXIT=ACTIVE OLD={original} NEW={instance}");
        }
    }
}
