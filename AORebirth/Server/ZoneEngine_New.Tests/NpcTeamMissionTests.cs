namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Characters;
using AORebirth.Database.Domain.Missions;
using AORebirth.Database.Domain.Quests;
using AORebirth.Tools.CharacterDaoValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using Utility.GameData.Missions;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Chat;
using ZoneEngine_New.Core.Ai;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Knubot;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Quests.Dungeons;
using ZoneEngine_New.Core.WorldSimulation;
using Fixture = QuestDungeonDestinationTests.Fixture;
using Session = QuestDungeonDestinationTests.Session;

[TestClass]
[DoNotParallelize]
public sealed partial class NpcTeamMissionTests
{
    static readonly StubLogger Logger = new();
    static DisposableMySql? database;
    static string connection = "";
    static KnubotCatalog scripts = null!;
    static MissionDestinationCatalog destinations = null!;

    [ClassInitialize]
    public static void Start(TestContext context)
    {
        using var f = new Fixture();
        var catalog = new QuestCatalog(f.GameData, Logger);
        scripts = new KnubotCatalog(f.GameData, catalog, QuestDungeonDestinationTests.RuntimeItems.Value, Logger);
        destinations = MissionDestinationCatalog.Load(f.GameData.RootPath);
    }

    static int Execute(string sql, bool count = false)
    {
        using var db = new MySqlConnection(connection);
        var deadline = DateTime.UtcNow.AddSeconds(90);
        while (true)
        {
            try { db.Open(); break; }
            catch (MySqlException) when (DateTime.UtcNow < deadline) { System.Threading.Thread.Sleep(500); }
        }
        using var statement = new MySqlCommand(sql, db);
        return count ? Convert.ToInt32(statement.ExecuteScalar()) : statement.ExecuteNonQuery();
    }

    static MySqlCharacterQuestStore Store()
    {
        if (Environment.GetEnvironmentVariable("AO_REBIRTH_ALLOW_DISPOSABLE_MISSION_VALIDATION") != "1")
            Assert.Inconclusive("Requires opt-in disposable mission MySQL.");
        if (database == null)
        {
            database = DisposableMySql.Create();
            connection = new MySqlConnectionStringBuilder(database.ApplicationConnectionString)
                { SslMode = MySqlSslMode.Required, Pooling = false }.ConnectionString;
            Execute("CREATE TABLE characters(Id INT PRIMARY KEY, playfield INT NOT NULL DEFAULT 0) ENGINE=InnoDB");
            Execute("INSERT INTO characters (Id) VALUES (77),(78),(79),(80),(81),(82)");
            foreach (var name in new[] { "generatedquests", "characterquests", "questdungeonkeys",
                "missionstates", "missionobjectiveprogress", "missionflags", "missionrewardledger", "missionobjectiveobservations", "item_instances", "item_instance_id_sequence" })
                Execute(File.ReadAllText(Path.Combine(GameDataPaths.ResolveRuntimeRoot(), "..", "AORebirth", "Libraries",
                    "Source", "AORebirth.Database", "SqlTables", name + ".sql")));
            Execute(File.ReadAllText(Path.Combine(GameDataPaths.ResolveRuntimeRoot(), "..", "AORebirth", "Libraries",
                "Source", "AORebirth.Database", "Migrations", "20260908_generated_mission_state.sql")));
        }
        return new MySqlCharacterQuestStore(Logger, new MySqlCharacterQuestDao(() => new MySqlConnection(connection)));
    }

    [ClassCleanup(ClassCleanupBehavior.EndOfClass)]
    public static void Stop() => database?.Dispose();

    static void ClearAssignments()
    {
        Execute("DELETE FROM questdungeonkeys");
        Execute("DELETE FROM item_instances");
        Execute("DELETE FROM characterquests");
        Execute("DELETE FROM generatedquests");
    }

    static void AssertKeyCount(int expected, int retired = 0)
    {
        Assert.AreEqual(expected, Execute("SELECT COUNT(*) FROM questdungeonkeys", true));
        Assert.AreEqual(expected + retired, Execute("SELECT COUNT(*) FROM item_instances WHERE LowId=28577", true));
        Assert.AreEqual(retired, Execute("SELECT COUNT(*) FROM item_instances WHERE LowId=28577 AND ContainerType=0 AND ContainerPlacement=InstanceId", true));
    }

    static void AssertKeyReference(Quest entry, int instance)
    {
        Assert.AreEqual(8, entry.Unknown27);
        var keys = entry.QuestIdentities.Where(row => row.Unknown1.Type == IdentityType.MissionKey).ToArray();
        CollectionAssert.AreEqual(new[] { 8, 4, 2 }, keys.Select(row => row.Unknown2).ToArray());
        Assert.IsTrue(keys.All(row => row.Unknown1.Instance == instance));
    }

    static int AssertKeyGrant(Player player, Session session, string questId)
    {
        var slot = player.Inventory.Inventory.Content.Single(pair => pair.Value.Identity.Type == IdentityType.MissionKey);
        var key = slot.Value;
        Assert.IsTrue(key.IsPersisted);
        Assert.AreEqual(key.InstanceId, key.Identity.Instance);
        Assert.AreEqual(28577, key.LowId);
        Assert.AreEqual(28577, key.HighId);
        Assert.AreEqual(1, key.Quality);
        Assert.AreEqual(1, key.StackCount);
        Assert.AreEqual(1, Execute($"""
            SELECT COUNT(*) FROM questdungeonkeys k JOIN item_instances i ON i.InstanceId=k.KeyInstanceId
            WHERE k.QuestId='{questId}' AND k.KeyInstanceId={key.InstanceId} AND i.ItemType={(int)IdentityType.MissionKey}
              AND i.ContainerInstance={player.Identity.Instance} AND i.ContainerPlacement={slot.Key}
              AND i.LowId=28577 AND i.HighId=28577 AND i.Quality=1 AND i.StackCount=1
            """, true));
        var update = session.Sent.OfType<SimpleItemFullUpdateMessage>().Single(m => m.Identity == key.Identity);
        Assert.AreEqual(player.Identity, update.Owner);
        var journal = session.Sent.OfType<QuestFullUpdateMessage>().Single();
        Assert.IsTrue(session.Sent.IndexOf(update) < session.Sent.IndexOf(journal));
        Assert.AreEqual(1, session.Sent.OfType<ContainerAddItemMessage>().Count());
        AssertKeyReference(journal.Quests.Single(), key.InstanceId);
        return key.InstanceId;
    }

    sealed class RecruiterChat : IChatEngineLink
    {
        internal List<(int Sender, string? Name, byte Type, string Text, int[] Recipients)> Lines { get; } = [];
        public bool SendVicinity(int senderId, string? senderName, byte messageType, string text, IReadOnlyList<int> recipients)
        {
            Lines.Add((senderId, senderName, messageType, text, recipients.ToArray()));
            return true;
        }
        public bool SendAnonymousVicinity(string text, IReadOnlyList<int> recipients, byte[]? blob = null) => false;
        public bool SendChatCommand(int characterId, string command) => false;
        public bool SendOrganizationMessage(int organizationId, string text) => false;
        public void Start() { }
        public void Dispose() { }
    }

    sealed class Dialogue : IDisposable
    {
        readonly ServiceProvider provider;
        internal readonly Fixture World;
        internal readonly IReadOnlyList<(Player Player, Session Session)> Members;
        internal readonly NpcCharacter Npc;
        internal readonly KnubotService Service;
        internal readonly RecruiterChat Chat = new();
        internal long Time;

        readonly CharacterSnapshotService? snapshots;
        internal Dialogue(int count, ICharacterQuestStore? store = null, MySqlMissionDao? census = null, IItemInstanceIdAllocator? ids = null)
        {
            if (store != null)
                census ??= new MySqlMissionDao(() => new MySqlConnection(connection));
            MySqlInventoryMutationPersistence? mutations = null;
            if (census != null)
            {
                var dao = new MySqlCharacterPersistenceDao(() => new MySqlConnection(connection));
                var inventory = new MySqlInventoryRepository(Logger, dao);
                mutations = new MySqlInventoryMutationPersistence(inventory, new MySqlUploadedNanoRepository(Logger, dao));
                var checkpoint = new MissionDungeonReconnectTests.LoginSnapshots();
                snapshots = new CharacterSnapshotService(checkpoint, checkpoint, Logger);
                ids ??= new ItemInstanceIdAllocator(inventory, Logger);
            }
            World = new Fixture(teamTest: true, ids: ids, dungeonIds: census, questStore: store, templates: QuestDungeonDestinationTests.RuntimeItems.Value,
                snapshots: snapshots, completionDao: census, items: census == null ? null : new ZoneEngine_New.Core.Inventory.ItemBuilder(
                    QuestDungeonDestinationTests.RuntimeItems.Value, ids!, Logger));
            if (mutations != null)
                World.Persistence.BeforeMutation = batch =>
                {
                    Assert.IsEmpty(batch.Inserts);
                    var retirement = batch.Locations.Single();
                    Assert.AreEqual((int)IdentityType.None, retirement.ContainerType);
                    Assert.AreEqual(1, Execute($"SELECT COUNT(*) FROM item_instances WHERE InstanceId={retirement.InstanceId} AND LowId=28577 AND ContainerType=0", true));
                    mutations.Persist(batch);
                };
            World.SetExteriorIdentity(4364);
            var field = World.Player.Playfield!;
            typeof(Playfield).GetField("_inbound", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(field, Queue);
            typeof(Playfield).GetField("_lifecycleSync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(field, Activator.CreateInstance(typeof(System.Threading.Lock)));
            var registry = new DynelRegistry();
            var locality = new PlayfieldLocality(4364, null);
            provider = new ServiceCollection().AddSingleton(World.Manager.Teams).AddSingleton(World.Manager)
                .AddSingleton(new VicinityChatRelay(Chat, Logger))
                .AddSingleton(scripts).AddSingleton(registry).AddSingleton(new WorldSimulationAccess()).AddSingleton(locality)
                .AddSingleton(new NpcContentActivationService(field, registry, locality, World.Items,
                    QuestDungeonDestinationTests.RuntimeItems.Value))
                .BuildServiceProvider();
            void Set(string name, object value) =>
                typeof(Playfield).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(field, value);
            Set("_serviceProvider", provider);
            Set("<ResourceId>k__BackingField", 4364);
            var point = World.GameData.GetPlayfieldSpawns(4364).Spawns!.Single(p => p.HashText == "UIRC");
            Assert.AreEqual(250, (int)point.MinLevel);
            Assert.IsTrue(World.GameData.TryResolveMobTemplate(point.HashText, point.MinLevel, out var template));
            World.Player.Position = new AORebirth.Core.Vector.Vector3(point.Position[0], point.Position[1], point.Position[2]);
            Members = MissionTeamAcceptanceIntegrationTests.AttachTeam(World, count);
            foreach (var member in Members) registry.Register(member.Player);
            Npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 10 }, World.Items)
            {
                Name = "Unicorn Recruiter", SpawnHash = point.HashText, MobTemplate = template,
                Playfield = field, Position = World.Player.Position
            };
            registry.Register(Npc);
            Service = new KnubotService(scripts, new KnubotEffectServices(World.Quests, null!, null!, World.Trades, World.Actions),
                Logger, () => Time, new MissionTeamAcceptanceModule(World.Manager.Teams, new(() => World.Manager)), destinations);
        }

        internal readonly PlayfieldInboundQueue Queue = new();

        internal void AwaitTransfers(Func<bool> ready)
        {
            Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() =>
            {
                Queue.Drain(null!, null!, World.Player.Playfield!);
                World.AssertNoErrors();
                return ready();
            }, TimeSpan.FromSeconds(30)));
        }

        internal void Click(int index = 0)
        {
            var session = Members[index].Session;
            session.Sent.Clear();
            new KnuBotOpenChatWindowMessageHandler(Service).Handle(new KnuBotOpenChatWindowMessage
                { Identity = Members[index].Player.Identity, Target = Npc.Identity }, session);
            Pump();
        }

        internal void Open(int index = 0)
        {
            Click(index);
            var session = Members[index].Session;
            Assert.AreEqual(0, Chat.Lines.Count);
            Assert.AreEqual(Npc.Identity, session.Sent.OfType<KnuBotOpenChatWindowMessage>().Single().Target);
            Assert.IsTrue(session.Sent.OfType<KnuBotAppendTextMessage>().Any(m => !string.IsNullOrWhiteSpace(m.Text)));
            CollectionAssert.AreEqual(new[] { "I want to visit the alien mothership!", "Goodbye" },
                session.Sent.OfType<KnuBotAnswerListMessage>().Single().DialogOptions.Select(o => o.Text).ToArray());
            Assert.IsTrue(Service.TryAnswer(session, Npc.Identity, 0));
            Pump();
            CollectionAssert.AreEqual(new[] { "Take it easy on us.  We want to come back in one piece.", "We can handle our business.",
                "I want the mission Unicorns are too chicken to take.", "Goodbye" },
                session.Sent.OfType<KnuBotAnswerListMessage>().Last().DialogOptions.Select(o => o.Text).ToArray());
        }

        internal void Pump()
        {
            for (int i = 0; i < 12; i++)
            {
                Time += 100;
                Service.Tick(World.Player.Playfield!);
            }
        }

        internal void Answer(int answer, int index = 0)
        {
            Assert.IsTrue(Service.TryAnswer(Members[index].Session, Npc.Identity, answer));
            Service.TryAnswer(Members[index].Session, Npc.Identity, answer);
            Pump();
        }

        internal void Empty()
        {
            foreach (var (player, session) in Members)
            {
                Assert.AreEqual(0, World.Quests.GetLog(player).Quests.Count);
                Assert.IsFalse(session.Sent.OfType<QuestFullUpdateMessage>().Any());
            }
        }

        public void Dispose() { World.Dispose(); snapshots?.Dispose(); provider.Dispose(); }
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public void RecruiterRejectsOnceAfterBothMenusAndIgnoresStaleAnswers(int difficulty)
    {
        using var d = new Dialogue(2);
        var (player, session) = d.Members[0];
        var other = d.Members[1].Player;
        other.Stats.Set(CharacterStat.Level, 220);
        player.Stats.Set(CharacterStat.Level, 1);
        var inventory = d.Members.Select(m => m.Player.Inventory.EnumerateHeldItems()
            .Select(i => (i.InstanceId, i.StackCount)).ToArray()).ToArray();
        var handler = new KnuBotAnswerMessageHandler(d.Service);
        void Answer(Session sender, int choice) => handler.Handle(new KnuBotAnswerMessage
            { Identity = player.Identity, Target = d.Npc.Identity, Answer = choice }, sender);

        d.Click();
        int open = session.Sent.FindIndex(p => p is KnuBotOpenChatWindowMessage);
        int text = session.Sent.FindIndex(p => p is KnuBotAppendTextMessage);
        int visit = session.Sent.FindIndex(p => p is KnuBotAnswerListMessage);
        Assert.IsTrue(open >= 0 && open < text && text < visit);
        Answer(session, 0);
        d.Pump();
        int choices = session.Sent.FindLastIndex(p => p is KnuBotAnswerListMessage);
        Assert.IsTrue(choices > visit);
        Assert.AreEqual(4, ((KnuBotAnswerListMessage)session.Sent[choices]).DialogOptions.Length);

        var stale = new Session();
        stale.BindPlayer(player);
        Answer(stale, difficulty);
        d.Pump();
        Assert.IsEmpty(stale.Sent);
        Assert.IsFalse(session.Sent.Any(p => p is KnuBotCloseChatWindowMessage));
        Answer(session, difficulty);
        d.Pump();
        Answer(session, difficulty);
        d.Pump();
        var close = session.Sent.OfType<KnuBotCloseChatWindowMessage>().Single();
        Assert.IsTrue(session.Sent.IndexOf(close) > choices);
        StringAssert.Contains(close.Text, "XP sharing range");
        Assert.AreEqual(2, session.Sent.OfType<KnuBotAnswerListMessage>().Count());
        d.Empty();
        Assert.AreEqual(0, d.World.Store.TeamTemplateWrites);
        for (int i = 0; i < d.Members.Count; i++)
            CollectionAssert.AreEqual(inventory[i], d.Members[i].Player.Inventory.EnumerateHeldItems()
                .Select(item => (item.InstanceId, item.StackCount)).ToArray());
    }

    [TestMethod]
    public void SoloRecruiterSpeaksInVicinityWithoutOpeningDialogue()
    {
        using var d = new Dialogue(1);
        var (player, session) = d.Members.Single();
        var registry = player.Playfield!.GetRequiredService<DynelRegistry>();
        var nearby = TestWorld.CreatePlayer(78);
        var distant = TestWorld.CreatePlayer(79);
        nearby.Playfield = distant.Playfield = player.Playfield;
        nearby.Position = player.Position;
        distant.Position = new AORebirth.Core.Vector.Vector3(0, 0, 0);
        registry.Register(nearby);
        registry.Register(distant);

        d.Click();
        var line = d.Chat.Lines.Single();
        Assert.AreEqual(d.Npc.Identity.Instance, line.Sender);
        Assert.AreEqual(d.Npc.Name, line.Name);
        Assert.AreEqual((byte)ChatMessageType.Say, line.Type);
        Assert.AreEqual("Make sure you have a squad and the proper authorization! (You must be in a team and have the Lost Eden expansion to enter the alien missions.)", line.Text);
        CollectionAssert.AreEquivalent(new[] { player.Identity.Instance, nearby.Identity.Instance }, line.Recipients);
        Assert.IsFalse(session.Sent.Any(m => m is KnuBotOpenChatWindowMessage or KnuBotAppendTextMessage
            or KnuBotAnswerListMessage or KnuBotCloseChatWindowMessage));
        Assert.IsFalse(d.Service.TryAnswer(session, d.Npc.Identity, 0));
        d.Empty();
        Assert.AreEqual(0, d.World.Store.TeamTemplateWrites);
    }

    [TestMethod]
    [DataRow("range")]
    [DataRow("offlineAtOpen")]
    [DataRow("leave")]
    [DataRow("leader")]
    [DataRow("expired")]
    [DataRow("invalid")]
    [DataRow("goodbye")]
    [DataRow("distance")]
    [DataRow("unavailable")]
    [DataRow("level")]
    public void InvalidRequests(string reason)
    {
        using var d = new Dialogue(3);
        var first = d.Members[0];
        Assert.IsFalse(d.Service.TryAnswer(first.Session, d.Npc.Identity, 0));
        if (reason == "range") first.Player.Stats.Set(CharacterStat.Level, 220);
        if (reason == "offlineAtOpen") d.Members[1].Session.UnbindPlayer();
        d.Open();
        var other = d.Members[1].Player;
        if (reason is "leader" or "leave")
        {
            var actor = reason == "leader" ? first.Player : other;
            Assert.IsTrue(d.World.Manager.Teams.TryHandle(actor, new CharacterActionMessage
            {
                Identity = actor.Identity, Target = other.Identity,
                Action = reason == "leader" ? CharacterActionType.TransferLeader : CharacterActionType.LeaveTeam
            }));
            var changed = d.World.Manager.Teams.GetMissionTeam(first.Player)!;
            if (reason == "leader") Assert.AreEqual(other.Identity.Instance, changed.LeaderId);
            else Assert.AreEqual(2, changed.MemberIds.Count);
        }
        if (reason == "unavailable") d.Members[1].Session.UnbindPlayer();
        if (reason == "level") other.Stats.Set(CharacterStat.Level, 220);
        if (reason == "expired") d.Time += 601000;
        if (reason == "distance") first.Player.Position = new AORebirth.Core.Vector.Vector3(0, 0, 0);
        d.Answer(reason switch { "invalid" => 4, "goodbye" => 3, _ => 0 });
        if (reason is "range" or "level" or "offlineAtOpen" or "unavailable" or "leader" or "leave")
        {
            var rejection = first.Session.Sent.OfType<KnuBotCloseChatWindowMessage>().Single();
            Assert.IsFalse(string.IsNullOrWhiteSpace(rejection.Text));
            if (reason is "offlineAtOpen" or "unavailable")
                StringAssert.Contains(rejection.Text, "available");
            if (reason is "range" or "level")
                StringAssert.Contains(rejection.Text, "XP sharing range");
        }
        d.Empty();
        Assert.AreEqual(0, d.World.Store.TeamTemplateWrites);
    }

    [TestMethod]
    [DataRow(2128876528)]
    [DataRow(2140000000)]
    public void RecruiterAssignsToTeammateInAnotherPlayfield(int itemSeed)
    {
        var store = Store();
        ClearAssignments();
        Execute($"UPDATE item_instance_id_sequence SET NextInstanceId={itemSeed} WHERE Id=1");
        var inventory = new MySqlInventoryRepository(Logger, new MySqlCharacterPersistenceDao(() => new MySqlConnection(connection)));
        var ids = new ItemInstanceIdAllocator(inventory, Logger);
        Assert.AreEqual(0, Enumerable.Range(itemSeed, ItemInstanceIdAllocator.LeaseBlockSize)
            .Count(id => QuestDungeonIds.IsDungeonPlayfield(QuestDungeonIds.FirstPlayfield + id)));
        using var d = new Dialogue(2, store, ids: ids);
        using var remote = new Fixture();
        remote.SetExteriorIdentity(127);
        var peer = d.Members[1].Player;
        Assert.IsTrue(d.Npc.Playfield!.GetRequiredService<DynelRegistry>().UnregisterExact(peer));
        peer.Playfield = remote.Player.Playfield;
        Assert.AreNotEqual(d.Npc.Playfield.Identity, peer.Playfield!.Identity);

        var flag = d.Npc.BuildSpawnCompanionMessages().OfType<StatMessage>().Single(m => m.Identity == d.Npc.Identity);
        Assert.IsTrue(flag.Stats.Any(s => s.Value1 == CharacterStat.HasKnubotData && s.Value2 == 1));
        d.Open();
        d.Empty();
        d.Answer(0);
        Assert.AreEqual(1, Execute("SELECT COUNT(*) FROM generatedquests", true));
        Assert.AreEqual(2, Execute("SELECT COUNT(*) FROM characterquests WHERE State=1", true));
        AssertKeyCount(2);
        Assert.AreEqual(itemSeed + 2, ids.Allocate());
        Assert.AreEqual(itemSeed + 3, ids.Allocate());
        Assert.AreEqual(itemSeed + ItemInstanceIdAllocator.LeaseBlockSize,
            Execute("SELECT NextInstanceId FROM item_instance_id_sequence WHERE Id=1", true));
        string id = d.World.Quests.GetLog(d.World.Player).Quests.Keys.Single();
        var granted = new List<int>();
        foreach (var (player, session) in d.Members)
        {
            Assert.AreEqual("829N", d.World.Quests.GetLog(player).Quests[id].Template.Hash);
            var entry = session.Sent.OfType<QuestFullUpdateMessage>().Single().Quests.Single();
            Assert.AreEqual(QuestJournal.JournalInstance(id), entry.QuestId.Instance);
            granted.Add(AssertKeyGrant(player, session, id));
        }
        CollectionAssert.AreEquivalent(new[] { itemSeed, itemSeed + 1 }, granted);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RecruiterRejectsEntireAssignmentWhenSecondKeyCannotBeGranted(bool rejectWrite)
    {
        var store = Store();
        ClearAssignments();
        using var d = new Dialogue(2, store);
        var peer = d.Members[1].Player;
        if (!rejectWrite)
            TestWorld.FillInventory(peer);
        var before = d.Members.Select(m => m.Player.Inventory.EnumerateHeldItems()
            .Select(i => (i.InstanceId, i.StackCount)).ToArray()).ToArray();
        d.Open();
        if (rejectWrite)
            Execute($"ALTER TABLE item_instances ADD CONSTRAINT reject_key CHECK (LowId <> 28577 OR ContainerInstance <> {peer.Identity.Instance})");
        try { d.Answer(0); }
        finally
        {
            if (rejectWrite)
                Execute("ALTER TABLE item_instances DROP CHECK reject_key");
        }
        d.Empty();
        AssertKeyCount(0);
        Assert.AreEqual(0, Execute("SELECT COUNT(*) FROM generatedquests", true));
        Assert.AreEqual(0, Execute("SELECT COUNT(*) FROM characterquests", true));
        for (int i = 0; i < d.Members.Count; i++)
        {
            var (player, session) = d.Members[i];
            CollectionAssert.AreEqual(before[i], player.Inventory.EnumerateHeldItems()
                .Select(item => (item.InstanceId, item.StackCount)).ToArray());
            Assert.IsFalse(session.Sent.OfType<SimpleItemFullUpdateMessage>().Any(m => m.Identity.Type == IdentityType.MissionKey));
            Assert.IsFalse(session.Sent.OfType<ContainerAddItemMessage>().Any());
        }
        if (rejectWrite)
        {
            d.Open();
            d.Answer(0);
            AssertKeyCount(2);
            string id = d.World.Quests.GetLog(d.World.Player).Quests.Keys.Single();
            foreach (var (player, session) in d.Members)
                AssertKeyGrant(player, session, id);
        }
    }

    [TestMethod]
    public void FailedGenerationDoesNotPublishOrConsumeAnAssignment()
    {
        var store = Store();
        ClearAssignments();
        using var d = new Dialogue(2, store);
        var f = d.World;
        f.RejectAssignedGeneration = true;
        d.Open();
        d.Answer(0);
        d.Empty();
        AssertKeyCount(0);
        Assert.AreEqual(0, Execute("SELECT COUNT(*) FROM generatedquests", true));
        Assert.AreEqual(0, Execute("SELECT COUNT(*) FROM characterquests", true));

        f.RejectAssignedGeneration = false;
        d.Open();
        d.Answer(0);
        var quest = f.Quests.GetLog(f.Player).Quests.Values.Single();
        var pos = quest.Template.Waypoint!.Position;
        f.Player.Position = new AORebirth.Core.Vector.Vector3(pos[0], pos[1], pos[2]);
        var dungeon = quest.Template.TeamSelection!.Dungeon!;
        f.RejectAssignedGeneration = true;
        Assert.IsFalse(f.Lifecycle.TryEnter(f.Player, Shuttle));
        Assert.IsFalse(f.Manager.TryGetQuestDungeon(dungeon.Playfield, out _));
        Assert.AreEqual(0, f.Session.Transfers.Count);
        Assert.IsTrue(quest.IsActive);
        AssertKeyCount(2);
        Assert.AreEqual(1, Execute("SELECT COUNT(*) FROM generatedquests", true));
        Assert.AreEqual(2, Execute("SELECT COUNT(*) FROM characterquests WHERE State=1", true));
        f.RejectAssignedGeneration = false;
        f.RestartService();
        Assert.IsTrue(f.Lifecycle.TryEnter(f.Player, Shuttle));
        d.AwaitTransfers(() => f.Session.Transfers.Count > 0);
        Assert.AreEqual(dungeon, ((QuestDungeonPlayfield)f.Session.Transfers.Single().World).Layout.Assignment);
    }

    [TestMethod]
    [DataRow(0, "MOOB", 224, 459782, false, 220, 200)]
    [DataRow(1, "MOOB", 247, 760745, false, 220, 200)]
    [DataRow(1, "MOOB", 247, 760745, true, 220, 200)]
    [DataRow(2, "EBOT", 255, 906667, false, 220, 200)]
    [DataRow(0, "MOOB", 1, 100, false, 1, 1)]
    [DataRow(1, "MOOB", 56, 19802, false, 50, 49)]
    [DataRow(2, "EBOT", 116, 41295, false, 100, 99)]
    [DataRow(2, "EBOT", 254, 898541, false, 219, 201)]
    public void AssignedBoss(int choice, string hash, int level, int hp, bool failWrite, int puller, int other)
    {
        var store = Store();
        ClearAssignments();
        using var scene = new Dialogue(2, store);
        var f = scene.World;
        var player = f.Player;
        f.EncounterRoll = choice == 2 ? 1 : 0;
        f.Quests.TokenDraw = _ => 0;
        scene.Members[1].Player.Stats.Set(CharacterStat.Side, 2);
        player.Stats.Set(CharacterStat.Level, puller);
        scene.Members[1].Player.Stats.Set(CharacterStat.Level, other);
        player.Stats.Set(CharacterStat.SK, f.GameData.Progression.ShadowFloor(puller));
        scene.Members[1].Player.Stats.Set(CharacterStat.SK, f.GameData.Progression.ShadowFloor(other));
        scene.Open();
        scene.Answer(choice);
        AssertKeyCount(2);
        var quest = f.Quests.GetLog(player).Quests.Values.Single();
        Assert.AreEqual("Infiltrate the alien ships!", quest.Template.Name);
        var target = quest.Template.Waypoint!.Position;
        player.Position = new AORebirth.Core.Vector.Vector3(target[0], target[1], target[2]);
        Assert.IsTrue(f.Lifecycle.TryEnter(player, Shuttle));
        scene.AwaitTransfers(() => f.Session.Transfers.Count == 1);
        var ship = (QuestDungeonPlayfield)f.Session.Transfers.Single().World;
        var outside = player.Playfield;
        var gate = (System.Threading.Lock)typeof(Playfield).GetField("_tickSync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(ship)!;
        lock (gate)
        {
            int floors = puller < 25 ? 1 : puller < 100 ? 2 : puller < 180 ? 3 : 4;
            Assert.AreEqual(floors, ship.Layout.FloorTransitions.Count);
            var registry = ship.GetRequiredService<DynelRegistry>();
            var spawns = ship.GetRequiredService<HashSpawnSystem>();
            var wake = typeof(HashSpawnSystem).GetMethod("OnIndoorSpawnTick", BindingFlags.Instance | BindingFlags.NonPublic)!;
            foreach (var _ in ship.Layout.AssignedEnemies)
                wake.Invoke(spawns, null);
            var visible = new List<Dynel>();
            registry.CopyDynels(visible);
            var buttons = visible.OfType<DungeonFloorTransitionDynel>().ToArray();
            Assert.AreEqual(4 * floors, buttons.Length);
            player.Playfield = ship;
            player.Stats.Set(CharacterStat.Health, 10000);
            foreach (var pair in ship.Layout.FloorTransitions)
            {
                foreach (var (from, to) in new[] { (pair.From, pair.To), (pair.To, pair.From) })
                {
                    var button = buttons.Single(b => b.Template.Id == from.ButtonTemplateId
                        && b.Position.xf == from.Position.X && b.Position.yf == from.Position.Y && b.Position.zf == from.Position.Z);
                    player.Position = button.Position;
                    f.Session.Sent.Clear();
                    Assert.IsTrue(((IUsableDynel)button).TryUse(player));
                    var packet = f.Session.Sent.OfType<N3TeleportMessage>().Single();
                    Assert.AreEqual(to.Position.Y, packet.Destination.Y);
                    Assert.IsTrue(ship.TrySnapFeetToFloor(player.Position, out _));
                    if (choice == 0 && puller == 220 && from.Equals(ship.Layout.FloorTransitions.First().From))
                    {
                        var landing = player.Position;
                        f.Session.UnbindPlayer();
                        var resume = f.Lifecycle.ResolveLogin(player.Identity.Instance, ship.Identity.Instance, landing);
                        Assert.IsNotNull(resume);
                        Assert.AreSame(ship, resume.Value.Playfield);
                        Assert.IsNull(resume.Value.Position);
                        f.Session.BindPlayer(player);
                    }
                }
            }
            var boss = visible.OfType<NpcCharacter>().Single(n => n.SpawnHash == hash);
            Assert.AreEqual(level, boss.Stats.GetOrZero(CharacterStat.Level));
            Assert.AreEqual(hp, boss.Stats.GetOrZero(CharacterStat.Health));
            player.Position = boss.Position;
            registry.Register(player);
            player.MarkClientInPlay(DateTime.UnixEpoch);
            player.Stats.Set(CharacterStat.XPKillRange, f.GameData.Progression.Levels[puller].XpKillRange);
            player.Stats.Set(CharacterStat.MaxHealth, 100000);
            player.Stats.Set(CharacterStat.Health, 100000);
            var locality = ship.GetRequiredService<PlayfieldLocality>();
            locality.RegisterDynel(player);
            locality.ActivatePlayerVisibility(player);
            if (choice == 0)
            {
                var service = ship.GetRequiredService<SpawnService>();
                foreach (var parent in new[] { "SHIP01", "SHIP02" })
                {
                    Assert.IsTrue(f.GameData.TryResolveMobTemplate(parent, puller, out var template));
                    var owner = service.SpawnMob(template, player.Position, level: puller, spawnHash: parent);
                    var summon = NpcPetSummons.TryCreate(owner, f.GameData);
                    Assert.IsNotNull(summon);
                    var now = DateTime.UtcNow;
                    summon.Tick(true, now);
                    summon.Tick(true, now.AddSeconds(3));
                    visible.Clear();
                    registry.CopyDynels(visible);
                    var pets = visible.OfType<NpcCharacter>().Where(n => n.PetOwner == owner).ToArray();
                    Assert.AreEqual(2, pets.Length, parent);
                    Assert.IsTrue(pets.All(n => n.SpawnHash == "MDKN"));
                    service.DespawnNpc(owner);
                    Assert.IsTrue(pets.All(n => !registry.TryGet(n.Identity, out _)));
                }
            }
            var partner = scene.Members[1].Player;
            var partnerQuest = f.Quests.GetLog(partner).Quests[quest.QuestId];
            partner.Playfield = ship;
            partner.Position = boss.Position;
            partner.Stats.Set(CharacterStat.MaxHealth, 100000);
            partner.Stats.Set(CharacterStat.Health, 100000);
            registry.Register(partner);
            partner.MarkClientInPlay(DateTime.UnixEpoch);
            locality.RegisterDynel(partner);
            locality.ActivatePlayerVisibility(partner);
            Assert.IsNotNull(boss.Brain);
            Assert.IsTrue(boss.Weapons.Count > 0);
            CollectionAssert.AreEquivalent(new[] { 266549, 266552, 266555, 266558 },
                boss.Weapons.Values.Select(w => w.Item!.LowId).Order().ToArray());
            boss.ApplyDamage(player, 1, HitType.Normal);
            Assert.IsTrue(boss.Brain.Hate.Contains(player.Identity));
            boss.StartFighting(player.Identity, 0);
            if (choice != 2 && !failWrite)
            {
                var towers = visible.OfType<NpcCharacter>().Where(n => n.SpawnHash == "SHIPCO").ToArray();
                Assert.AreEqual(2, towers.Length);
                foreach (var tower in towers)
                    CollectionAssert.Contains(tower.UploadedNanoIds, 257546);
                int wounded = Math.Max(1, hp - 60000);
                boss.Stats.Set(CharacterStat.Health, wounded);
                Assert.IsTrue(NanoRuntime.TryApplyImmediate(towers[0], boss, 257546, f.Items,
                    ship.GetRequiredService<IInventoryRepository>(), DateTime.UtcNow));
                Assert.IsTrue(boss.Stats.GetOrZero(CharacterStat.Health) > wounded);
                boss.Stats.Set(CharacterStat.Health, hp - 1);
                var caster = new NpcNanoCaster(boss.Brain);
                var start = DateTime.UtcNow;
                caster.Tick(start);
                caster.Tick(start.AddSeconds(25));
                Assert.IsFalse(player.IsRooted);
                caster.Tick(start.AddSeconds(26));
                Assert.AreEqual(level >= 224, player.IsRooted);
                if (player.IsRooted)
                    f.Persistence.ActiveNanos = active => Assert.IsTrue(active.Any(n => n.NanoId == 286237));
            }
            boss.Brain.TickReinforcement(15);
            visible.Clear();
            registry.CopyDynels(visible);
            var adds = visible.OfType<NpcCharacter>().Where(n => n.SpawnHash == "SHIPADS").ToArray();
            Assert.AreEqual(choice == 2, adds.Length is >= 1 and <= 4);
            if (choice == 2)
            {
                var drone = adds.First();
                int droneLevel = Math.Max(1, (int)Math.Round(100d * level / 255));
                Assert.AreEqual(droneLevel, drone.Stats.GetOrZero(CharacterStat.Level));
                Assert.AreEqual(13 + (int)Math.Round(1251d * (droneLevel - 1) / 99), drone.Stats.GetOrZero(CharacterStat.Health));
                Assert.AreSame(boss.Brain, drone.SummonOwner);
                Assert.IsTrue(drone.Weapons.Count > 0);
                Assert.IsTrue(NanoRuntime.TryApplyImmediate(drone, player, 262722, f.Items,
                    ship.GetRequiredService<IInventoryRepository>(), DateTime.UtcNow));
                visible.Clear();
                registry.CopyDynels(visible);
                var pulse = visible.OfType<NpcCharacter>().Single(n => n.SpawnHash == "ATDE");
                Assert.IsNotNull(pulse.PendingPulse);
                Assert.AreEqual(-(int)Math.Round(28000 * Math.Pow(droneLevel / 100d, 3)), pulse.ScaleFlatHit(-28000));
                pulse.Tick(3.7);
                Assert.IsNull(pulse.PendingPulse);
            }
            if (failWrite)
            {
                Execute($"ALTER TABLE characterquests ADD CONSTRAINT reject_member CHECK (CharacterId <> {partner.Identity.Instance} OR Progress=0)");
                try
                {
                    int axp = player.Stats.GetOrZero(CharacterStat.AlienXP);
                    int xp = player.Stats.GetOrZero(CharacterStat.XP);
                    Assert.IsTrue(boss.ApplyDamage(player, hp, HitType.Normal));
                    Assert.IsTrue(ship.TokenProgress!.RequiresReconstruction);
                    Assert.IsFalse(boss.PlayersEarnedSpoils());
                    Assert.AreEqual(axp, player.Stats.GetOrZero(CharacterStat.AlienXP));
                    Assert.AreEqual(xp, player.Stats.GetOrZero(CharacterStat.XP));
                    Assert.AreEqual(0, Execute($"SELECT COUNT(*) FROM missionflags WHERE QuestId='{quest.QuestId}' AND FlagKey LIKE 'token-reward:%'", true));
                    Assert.AreEqual(0, Execute($"SELECT SUM(Progress) FROM characterquests WHERE QuestId='{quest.QuestId}'", true));
                    Assert.AreEqual(0, Execute($"SELECT COUNT(*) FROM missionobjectiveobservations WHERE QuestId='{quest.QuestId}'", true));
                    Assert.AreEqual(0, quest.Progress);
                    Assert.AreEqual(0, partnerQuest.Progress);
                    AssertKeyCount(2);
                }
                finally { Execute("ALTER TABLE characterquests DROP CHECK reject_member"); }
                return;
            }
            Assert.IsTrue(boss.ApplyDamage(player, hp, HitType.Normal));
            f.AssertNoErrors();
            Assert.IsFalse(player.IsPersistenceQuarantined);
            Assert.IsTrue(boss.IsDead);
            Assert.IsTrue(ship.TokenProgress!.DefeatedAssignedTarget(boss, player.Identity.Instance), $"credit {player.Session?.State}, {quest.Template.Action}, {quest.Template.Objective.Npc}");
            Assert.IsTrue(adds.All(n => !registry.TryGet(n.Identity, out _)));
            Assert.AreEqual(quest.RequiredCount, quest.Progress);
            Assert.AreEqual(1, partnerQuest.Progress);
            AssertKeyCount(0, retired: 2);
            Assert.AreEqual(2, Execute($"SELECT COUNT(*) FROM characterquests WHERE QuestId='{quest.QuestId}' AND Progress=1", true));
            f.Quests.OnNpcKilled(boss, [player]);
            Assert.AreEqual(1, Execute($"SELECT COUNT(*) FROM missionobjectiveobservations WHERE QuestId='{quest.QuestId}'", true));
            visible.Clear();
            registry.CopyDynels(visible);
            var back = visible.OfType<DungeonFloorTransitionDynel>().Single(e => e.Template.Id == 301688);
            AssertWorldLift(new ZoneEngine_New.Core.Network.ZoneMessageCodec(), back,
                (SimpleItemFullUpdateMessage)back.BuildSpawnMessage(), player.Identity.Instance);
            Assert.IsTrue(((IUsableDynel)back).TryUse(player));
            Assert.AreEqual(ship.Layout.Spawn.y, player.Position.y, 0.1);
            f.Quests.RetryPendingRewards(player, true);
            f.Quests.RetryPendingRewards(player, true);
            f.AssertNoErrors();
            Assert.IsFalse(quest.IsActive, $"pending payout, hydrated {player.Inventory.IsHydrated}");
            if (choice == 0)
            {
                database!.Restart();
                Assert.AreEqual(1, Execute($"SELECT COUNT(*) FROM characterquests WHERE QuestId='{quest.QuestId}' AND State=2", true));
                Assert.AreEqual(1, Execute($"SELECT COUNT(*) FROM characterquests WHERE QuestId='{quest.QuestId}' AND State=1 AND Progress=1", true));
                var restored = new MissionTokenProgress(new MySqlMissionDao(() => new MySqlConnection(connection)),
                    quest.QuestId, quest.AssignedAtUtc.Ticks, quest.Template.TeamSelection!);
                Assert.IsTrue(restored.IsKilled("objective", 0));
                Assert.AreEqual(0, store.PurgeEndedGeneratedQuests(DateTime.UtcNow.AddDays(2).Ticks, 10));
                Assert.IsFalse(f.Quests.TryDrop(partner, quest.QuestId, out _));
                partner.QuestLog = null;
                partner.Stats.Set(CharacterStat.Side, 1);
                f.Quests.TokenDraw = _ => throw new InvalidOperationException("Cannot reroll an earned reward.");
                f.Quests.GetLog(partner);
                f.Quests.RetryPendingRewards(partner, true);
                f.Quests.RetryPendingRewards(partner, true);
                f.AssertNoErrors();
                Assert.AreEqual(1, Execute("SELECT COUNT(*) FROM item_instances WHERE LowId=96349 AND Quality=1", true));
                Assert.AreEqual(2, Execute($"SELECT COUNT(*) FROM characterquests WHERE QuestId='{quest.QuestId}' AND State=2", true));
                var selected = quest.Template.TeamSelection!;
                var layout = f.Layouts.GenerateAssigned(selected.Offer, selected.Dungeon!.Playfield, selected.Dungeon.Seed,
                    selected.PullerLevel)!;
                CollectionAssert.AreEqual(ship.Layout.AssignedEnemies.ToArray(),
                    restored.RestoreAssignedRoster(layout).AssignedEnemies.ToArray());
                partner.QuestLog = null;
                f.Quests.Restore(partner);
                f.Quests.Restore(partner);
                f.AssertNoErrors();
                Assert.AreEqual(2, Execute($"SELECT COUNT(*) FROM characterquests WHERE QuestId='{quest.QuestId}' AND State=2", true));
            }
            Assert.IsFalse(f.Manager.TryReleaseQuestDungeon(ship.Identity.Instance, quest.QuestId));
            registry.Unregister(partner.Identity);
            partner.Playfield = outside;
            registry.Unregister(player.Identity);
            player.Playfield = outside;
            f.AssertNoErrors();
            typeof(QuestDungeonService).GetMethod("Sweep", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Service, null);
            Assert.IsFalse(f.Manager.TryGetQuestDungeon(ship.Identity.Instance, out _));
            if (choice == 0)
            {
                Assert.AreEqual(1, store.PurgeEndedGeneratedQuests(DateTime.UtcNow.AddDays(2).Ticks, 10));
                Assert.AreEqual(0, Execute($"SELECT COUNT(*) FROM missionflags WHERE QuestId='{quest.QuestId}'", true));
                Assert.AreEqual(1, Execute("SELECT COUNT(*) FROM item_instances WHERE LowId=96349", true));
            }
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AssignedPopulationCombat(bool clearFloor)
    {
        var store = Store();
        Execute("DELETE FROM missionrewardledger");
        ClearAssignments();
        var dao = new MySqlMissionDao(() => new MySqlConnection(connection));
        using var d = new Dialogue(2, store, dao);
        var f = d.World;
        // Exercise both historical single-floor formats through the pre-plan binding path.
        var bind = f.Quests.AllocateDungeon!;
        f.Quests.AllocateDungeon = (selection, _) => bind(selection, false);
        foreach (var member in d.Members) member.Player.Stats.Set(CharacterStat.Level, 20);
        d.Open();
        d.Answer(1);
        var quest = f.Quests.GetLog(f.Player).Quests.Values.Single();
        var selected = quest.Template.TeamSelection!;
        int id = selected.Dungeon!.Playfield;
        QuestDungeonPlayfield Restore() => (QuestDungeonPlayfield)f.Lifecycle.ResolveLogin(
            f.Player.Identity.Instance, id, null)!.Value.Playfield!;
        List<HashSpawnPoint> Slots(QuestDungeonPlayfield world)
        {
            var points = (List<HashSpawnPoint>)typeof(HashSpawnSystem)
                .GetField("_allPoints", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(world.GetRequiredService<HashSpawnSystem>())!;
            Assert.AreEqual(world.Layout.AssignedEnemies.Count, points.Count);
            return points;

        }

        // Reject the last write, after the branch flags and counter insert.
        var progress = new MissionTokenProgress(dao, quest.QuestId, quest.AssignedAtUtc.Ticks, selected);
        progress.RegisterPoint(progress.ResolvePoint("control", "CAEX", 20, f.GameData)!);
        Execute($"ALTER TABLE missionflags ADD CONSTRAINT reject_seal CHECK (QuestId <> '{quest.QuestId}' OR FlagKey NOT LIKE '%sealed')");
        try
        {
            var error = Assert.ThrowsExactly<MySqlException>(() => progress.Seal());
            StringAssert.Contains(error.Message, "reject_seal");
            Assert.AreEqual(0, Execute($"SELECT COUNT(*) FROM missionflags WHERE QuestId='{quest.QuestId}'", true));
            Assert.AreEqual(0, Execute($"SELECT COUNT(*) FROM missionobjectiveprogress WHERE QuestId='{quest.QuestId}'", true));
        }
        finally { Execute("ALTER TABLE missionflags DROP CHECK reject_seal"); }

        if (!clearFloor)
        {
            // Reopen a mission that already sealed the per-room roll before floor targets existed.
            var layout = f.Layouts.GenerateAssigned(selected.Offer, id, selected.Dungeon.Seed, selected.PullerLevel)!;
            var old = DungeonLayoutGenerator.RollPopulation(layout.SpawnPoints,
                layout.PopulationProfile! with { FloorTarget = null }, selected.Offer, selected.PullerLevel, layout.Seed);
            var frozen = new MissionTokenProgress(dao, quest.QuestId, quest.AssignedAtUtc.Ticks, selected);
            foreach (var enemy in old)
            {
                var key = FormattableString.Invariant($"r{enemy.RoomIndex}p{enemy.PointIndex}");
                frozen.RegisterPoint(frozen.ResolvePoint(key, enemy.Hash, enemy.Level, f.GameData)!);
            }
            frozen.Seal();
            var reopened = new MissionTokenProgress(dao, quest.QuestId, quest.AssignedAtUtc.Ticks, selected);
            CollectionAssert.AreEqual(old.ToArray(), reopened.RestoreAssignedRoster(layout with { AssignedEnemies = [] })
                .AssignedEnemies.ToArray());
        }

        HashSpawnPoint Slot(QuestDungeonPlayfield instance) => Slots(instance).First();
        // A shell exterior has no heartbeat. Drain its real projection queue
        // here so both independent walk-ins exercise asynchronous publication.
        var exterior = f.Player.Playfield!;
        var other = MissionTeamAcceptanceIntegrationTests.AttachTeam(f, 2, 80);
        foreach (var member in other)
            exterior.GetRequiredService<DynelRegistry>().Register(member.Player);
        Assert.IsTrue(d.Service.TryOpen(other[0].Session, d.Npc.Identity));
        d.Pump();
        Assert.IsTrue(d.Service.TryAnswer(other[0].Session, d.Npc.Identity, 0));
        d.Pump();
        Assert.IsTrue(d.Service.TryAnswer(other[0].Session, d.Npc.Identity, 2));
        d.Pump();
        var destination = quest.Template.Waypoint!.Position;
        foreach (var member in new[] { f.Player, other[0].Player })
        {
            member.Position = new AORebirth.Core.Vector.Vector3(destination[0], destination[1], destination[2]);
            Assert.IsTrue(f.Lifecycle.TryEnter(member, Shuttle));
        }
        Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() =>
        {
            d.Queue.Drain(null!, null!, exterior);
            f.AssertNoErrors();
            return f.Session.Transfers.Count > 0 && other[0].Session.Transfers.Count > 0;
        }, TimeSpan.FromSeconds(30)));
        var world = (QuestDungeonPlayfield)f.Session.Transfers.Single().World;
        var independent = (QuestDungeonPlayfield)other[0].Session.Transfers.Single().World;
        Assert.AreNotEqual(world.Identity, independent.Identity);
        if (clearFloor)
            Assert.IsTrue(world.Layout.AssignedEnemies.Count is >= 4 and <= 10);
        Assert.AreSame(world, Restore());
        Assert.AreSame(world, f.Lifecycle.ResolveLogin(d.Members[1].Player.Identity.Instance, id, null)!.Value.Playfield);
        var point = Slot(world);
        Assert.IsFalse(point.RespawnsAfterDeath);
        void Wake(QuestDungeonPlayfield instance)
        {
            var tick = typeof(HashSpawnSystem).GetMethod("OnIndoorSpawnTick", BindingFlags.Instance | BindingFlags.NonPublic)!;
            foreach (var _ in Slots(instance))
                tick.Invoke(instance.GetRequiredService<HashSpawnSystem>(), null);
        }
        void Unload(QuestDungeonPlayfield instance)
            => typeof(HashSpawnSystem).GetMethod("OnCellSleep", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(instance.GetRequiredService<HashSpawnSystem>(), [Slot(instance).CellId]);
        // These are live test worlds. Execute fixture operations under the
        // same gate as their heartbeats, including visibility and death.
        static System.Threading.Lock TickGate(Playfield instance) => (System.Threading.Lock)typeof(Playfield)
            .GetField("_tickSync", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;
        lock (TickGate(independent))
        {
            Wake(independent);
            Assert.AreEqual(1, Slot(independent).MemberCount);
            Unload(independent);
            Assert.AreEqual(0, Slot(independent).MemberCount);
            Wake(independent);
            Assert.AreEqual(1, Slot(independent).MemberCount);
        }
        lock (TickGate(world))
        {
            Wake(world);
            Wake(world);
            f.AssertNoErrors();
            Assert.AreEqual(1, point.MemberCount, $"Census point {point.HashText} state {point.State}, retired {point.Retired}");
            var actor = point.MembersSnapshot().OfType<NpcCharacter>().Single();
            foreach (var (slot, expected) in Slots(world).Zip(world.Layout.AssignedEnemies))
            {
                var npc = slot.MembersSnapshot().OfType<NpcCharacter>().Single();
                Assert.AreEqual(expected.Hash, npc.SpawnHash);
                Assert.AreEqual(expected.Level, npc.Stats.GetOrZero(CharacterStat.Level));
                Assert.IsTrue(npc.Attackable && npc.Brain != null && npc.Weapons.Count > 0);
                Assert.IsTrue(world.TrySnapFeetToFloor(npc.Position, out _));
            }
            Assert.IsTrue(world.TrySnapFeetToFloor(actor.Position, out _));
            var player = d.Members[1].Player;
            var outside = player.Playfield;
            var registry = world.GetRequiredService<DynelRegistry>();
            registry.Register(player);
            player.Playfield = world;
            player.Position = actor.Position;
            player.MarkClientInPlay(DateTime.UnixEpoch);
            player.Stats.Set(CharacterStat.XPKillRange, f.GameData.Progression.Levels[20].XpKillRange);
            player.Stats.Set(CharacterStat.MaxHealth, 100000);
            player.Stats.Set(CharacterStat.Health, 100000);
            var locality = world.GetRequiredService<PlayfieldLocality>();
            locality.RegisterDynel(player);
            locality.ActivatePlayerVisibility(player);
            Assert.IsNotNull(actor.Brain);
            Assert.IsTrue(actor.Weapons.Count > 0);
            Assert.IsTrue(actor.HasLineOfSightTo(player));
            var service = world.GetRequiredService<SpawnService>();
            var helper = service.SpawnMob(actor.MobTemplate!, actor.Position,
                level: actor.Stats.GetOrZero(CharacterStat.Level), spawnHash: actor.SpawnHash);
            actor.Brain.ScanProximity();
            Assert.IsTrue(actor.Brain.Hate.Contains(player.Identity), "proximity " + actor.SpawnHash);
            int health = actor.Stats.GetOrZero(CharacterStat.Health);
            Assert.IsTrue(health > 1);
            actor.ApplyDamage(player, 1, HitType.Normal);
            Assert.IsTrue(helper.Brain!.Hate.Contains(player.Identity), "assistance " + actor.SpawnHash);
            service.DespawnNpc(helper);
            Assert.IsTrue(actor.Stats.GetOrZero(CharacterStat.Health) < health);
            Assert.IsTrue(actor.Brain.Hate.Contains(player.Identity));
            actor.Brain.Tick(1.0);
            Assert.AreEqual(player.Identity, actor.FightingTarget);
            // Force only the hit check in this fixture. Use the loaded weapon and native swing.
            actor.Stats.Set(CharacterStat.AMSModifier, 400);
            var weapon = actor.Weapons.Values.First();
            int before = player.Stats.GetOrZero(CharacterStat.Health);
            Assert.IsTrue(weapon.Tick(weapon.AttackSpeed));
            Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.Health) < before);
            int xpBefore = player.Stats.GetOrZero(CharacterStat.XP);
            int alienBefore = player.Stats.GetOrZero(CharacterStat.AlienXP);
            int alienRank = player.Stats.GetOrZero(CharacterStat.AlienLevel);
            Assert.IsTrue(actor.ApplyDamage(player, health, HitType.Normal));
            Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.XP) > xpBefore
                || player.Stats.GetOrZero(CharacterStat.Level) > 20, actor.SpawnHash);
            Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.AlienXP) > alienBefore
                || player.Stats.GetOrZero(CharacterStat.AlienLevel) > alienRank, actor.SpawnHash);
            Assert.IsTrue(actor.IsDead);
            Assert.AreEqual(1, Execute($"SELECT COUNT(*) FROM missionobjectiveobservations WHERE QuestId='{quest.QuestId}'", true));
            f.Quests.OnNpcKilled(actor, [player]);
            Assert.AreEqual(1, Execute($"SELECT COUNT(*) FROM missionobjectiveobservations WHERE QuestId='{quest.QuestId}'", true));
            Assert.AreEqual(0, quest.Progress);
            actor.Tick(Character.CorpseSwapDelayMilliseconds / 1000d + 0.1);
            var bodies = new List<Dynel>();
            registry.CopyDynels(bodies);
            var corpse = bodies.OfType<Corpse>().Single();
            Assert.IsTrue(registry.TryGet(corpse.Identity, out _));
            service.DespawnCorpse(corpse);
            // Cover partial clearance of a previous roster and full clearance under the new targets.
            var room = world.Layout.AssignedEnemies[0].RoomIndex;
            int defeated = 1;
            foreach (var (slot, enemy) in Slots(world).Zip(world.Layout.AssignedEnemies).Skip(1))
            {
                if (!clearFloor && enemy.RoomIndex != room)
                    continue;
                var member = slot.MembersSnapshot().OfType<NpcCharacter>().Single();
                player.Position = member.Position;
                Assert.IsTrue(member.ApplyDamage(player, member.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
                member.Tick(Character.CorpseSwapDelayMilliseconds / 1000d + 0.1);
                defeated++;
            }
            Assert.AreEqual(defeated, Execute($"SELECT COUNT(*) FROM missionobjectiveobservations WHERE QuestId='{quest.QuestId}'", true));
            Assert.IsFalse(registry.TryGet(corpse.Identity, out _));
            Unload(world);
            Wake(world);
            Assert.AreEqual(0, point.MemberCount);
            var profile = AssignedPopulation.Load(GameDataContentProvider.ForBaseRoot(f.GameData.RootPath), 386)!;
            foreach (var group in profile.Groups)
            foreach (var hash in group.Hashes)
            {
                Assert.IsTrue(f.GameData.TryResolveMobTemplate(hash, 150, out var template));
                var opponent = service.SpawnMob(template, actor.Position, level: 150, spawnHash: hash);
                player.Position = opponent.Position;
                player.Stats.Set(CharacterStat.Health, 100000);
                Assert.IsTrue(opponent.Attackable && opponent.Brain != null, hash);
                Assert.IsTrue(opponent.Stats.GetOrZero(CharacterStat.Health) > 0, hash);
                Assert.IsTrue(opponent.Brain!.CanPathTo(player), hash);
                opponent.ApplyDamage(player, 1, HitType.Normal);
                opponent.Brain.Tick(1);
                Assert.IsTrue(opponent.Brain.Hate.Contains(player.Identity), hash);
                if (group.Name != "Oneirodes")
                {
                    Assert.IsTrue(opponent.Weapons.Count > 0, hash);
                    opponent.Stats.Set(CharacterStat.AMSModifier, 400);
                    foreach (var swing in opponent.Weapons.Values)
                    {
                        int hp = player.Stats.GetOrZero(CharacterStat.Health);
                        Assert.IsTrue(swing.AttackSpeed > 0 && swing.GetAttackRange() > 0, hash);
                        Assert.IsTrue(swing.Tick(swing.AttackSpeed), hash);
                        Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.Health) < hp, hash);
                    }
                }
                else Assert.IsEmpty(opponent.Weapons);
                if (group.Name is "Dasyatis" or "Oneirodes")
                {
                    Assert.IsTrue(opponent.UploadedNanoIds.Contains(288439), hash);
                    Assert.IsTrue(NanoRuntime.TryGetSpell(opponent, 288439, out var spell), hash);
                    var caster = (NpcNanoCaster)typeof(NpcBrain).GetField("_nanos",
                        BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(opponent.Brain)!;
                    var now = DateTime.UtcNow.AddMinutes(1);
                    int hp = player.Stats.GetOrZero(CharacterStat.Health);
                    caster.Tick(now);
                    Assert.IsTrue(opponent.IsCastingNano || player.Stats.GetOrZero(CharacterStat.Health) < hp,
                        hash + " " + NanoRuntime.PreviewStartCast(opponent, spell!, player, now));
                    NanoRuntime.Tick(opponent, now.AddMinutes(1));
                    Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.Health) < hp, hash);
                }
                service.DespawnNpc(opponent);
            }
            // Drive a real NPC motor across an opened internal socket.
            var socket = world.Layout.Geometry!.Doors.First(port => !port.IsExit);
            var door = bodies.OfType<Door>().Single(port =>
                Math.Abs(port.Position.x - socket.Position.X) < 0.01 && Math.Abs(port.Position.z - socket.Position.Z) < 0.01);
            Assert.IsTrue(door.IsOpen || door.OpenByTouch());
            world.WorldAccess.Instance!.InvalidateLineOfSight();
            int dx = socket.YawDegrees % 180 == 0 ? 0 : 1, dz = 1 - dx;
            AORebirth.Core.Vector.Vector3 Along(double offset) =>
                new(door.Position.x + dx * offset, door.Position.y, door.Position.z + dz * offset);
            Assert.IsTrue(world.TrySnapFeetToFloor(Along(-1), out var left));
            Assert.IsTrue(world.TrySnapFeetToFloor(Along(1), out var right));
            Assert.IsTrue(f.GameData.TryResolveMobTemplate("JACY", 150, out var chaser));
            var walker = service.SpawnMob(chaser, left, level: 150, spawnHash: chaser.Hash);
            walker.Brain!.PathTo(right);
            for (int step = 0; step < 80 && walker.Motor.HasPath; step++)
                walker.Motor.Tick(0.05);
            Assert.IsTrue(dx * (walker.Position.x - door.Position.x) + dz * (walker.Position.z - door.Position.z) > 0,
                $"Door traversal {left} to {right} stopped at {walker.Position}");
            // The brain must enter pursuit when its attacker is beyond reach.
            // Stay inside the acquisition radius even on the longest generated ships.
            Assert.IsTrue(world.TrySnapFeetToFloor(Along(12), out var chaseTarget)
                || world.TrySnapFeetToFloor(Along(-12), out chaseTarget));
            player.Position = chaseTarget;
            walker.Brain.StopPathing();
            Assert.IsFalse(walker.Brain.IsInAttackRange(player));
            walker.ApplyDamage(player, 1, HitType.Normal);
            walker.Brain.Tick(1);
            Assert.AreEqual(player.Identity, walker.FightingTarget);
            Assert.IsTrue(walker.Motor.HasPath);
            service.DespawnNpc(walker);
            locality.UnregisterDynel(player);
            registry.Unregister(player.Identity);
            player.Playfield = outside;
        }
        Assert.IsTrue(f.Manager.TryReleaseQuestDungeon(id, quest.QuestId));
        lock (TickGate(independent))
        {
            Assert.AreEqual(1, Slot(independent).MemberCount);
            Assert.IsFalse(Slot(independent).MembersSnapshot().OfType<NpcCharacter>().Single().IsDead);
        }
        database!.Restart();
        Assert.AreEqual(2, Execute("SELECT COUNT(*) FROM generatedquests", true));
        f.RestartService();
        var rebuilt = Restore();
        Assert.AreNotSame(world, rebuilt);
        CollectionAssert.AreEqual(world.Layout.AssignedEnemies.ToArray(), rebuilt.Layout.AssignedEnemies.ToArray());
        lock (TickGate(rebuilt))
        {
            Wake(rebuilt);
            Assert.IsTrue(Slot(rebuilt).Retired);
            Assert.IsEmpty(Slot(rebuilt).MembersSnapshot());
            int cleared = rebuilt.Layout.AssignedEnemies.First().RoomIndex;
            foreach (var (slot, enemy) in Slots(rebuilt).Zip(rebuilt.Layout.AssignedEnemies))
            {
                Assert.AreEqual(clearFloor || enemy.RoomIndex == cleared, slot.Retired);
                Assert.AreEqual(clearFloor || enemy.RoomIndex == cleared ? 0 : 1, slot.MemberCount);
            }
        }
        Assert.AreEqual(0, Execute("SELECT COUNT(*) FROM missionrewardledger", true));
    }

    [TestMethod]
    public async System.Threading.Tasks.Task ExistingTeamRestoresOneDungeon()
    {
        var store = Store();
        ClearAssignments();
        using var original = new Dialogue(2, store);
        original.Open();
        original.Answer(1);
        var id = original.World.Player.QuestLog!.Quests.Keys.Single();
        // A pre-binding assignment had neither a generated layout nor a key policy.
        Assert.AreEqual(1, Execute("""
            UPDATE generatedquests SET DefinitionJson=JSON_REMOVE(DefinitionJson,
                '$.TeamSelection.Dungeon','$.TeamSelection.KeyInstanceIds','$.TeamSelection.Offer.GrantMissionKey')
            """));
        Assert.AreEqual(2, Execute("DELETE FROM questdungeonkeys"));
        Assert.AreEqual(2, Execute("DELETE FROM item_instances WHERE LowId=28577"));
        using var next = new Dialogue(2, Store());
        var restored = await System.Threading.Tasks.Task.WhenAll(next.Members.Select(m => System.Threading.Tasks.Task.Run(() =>
        {
            m.Player.QuestLog = null;
            return next.World.Quests.GetLog(m.Player).Quests[id].Template.TeamSelection!;
        }))).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.IsNotNull(restored[0].Dungeon);
        Assert.AreEqual(restored[0].Dungeon, restored[1].Dungeon);
        Assert.AreEqual("Medium", restored[1].Offer.Difficulty);
        Assert.IsTrue(restored.All(selection => !selection.Offer.GrantMissionKey && selection.KeyInstanceIds == null));
        AssertKeyCount(0);
        Assert.AreEqual(1, Execute("SELECT COUNT(*) FROM generatedquests", true));
        Assert.AreEqual(2, Execute("SELECT COUNT(*) FROM characterquests WHERE State=1", true));
    }

    static readonly Identity Shuttle = new() { Type = IdentityType.MissionEntrance, Instance = unchecked((int)3221229836u) };

    [TestMethod]
    [DataRow(0, "MOOB")]
    [DataRow(1, "EBOT")]
    [DataRow(2, "MLOS")]
    [DataRow(3, "MYOS")]
    [DataRow(4, "MEOO")]
    [DataRow(5, "CCAT")]
    public void EncounterLifecycle(int roll, string hash)
    {
        var store = Store();
        ClearAssignments();
        int size = 2 + roll % 5;
        using var d = new Dialogue(size, store);
        var f = d.World;
        f.EncounterRoll = roll;
        f.Persistence.ActiveNanos = active => Assert.IsTrue(active.All(n => n.NanoId > 0));
        var player = f.Player;
        int side = roll % 3;
        player.Stats.Set(CharacterStat.Side, side);
        f.Quests.TokenDraw = total => roll == 4 ? total - 1 : 0;

        foreach (var m in d.Members)
            m.Player.Stats.Set(CharacterStat.Level, 150);
        d.Open();
        d.Answer(1);
        f.AssertNoErrors();
        var quest = f.Quests.GetLog(player).Quests.Values.Single();
        var accepted = quest.Template.TeamSelection!;
        var binding = accepted.Dungeon!;
        Assert.AreEqual(hash, accepted.Offer.Scale!.Encounter);
        var pos = quest.Template.Waypoint!.Position;
        player.Position = new AORebirth.Core.Vector.Vector3(pos[0], pos[1], pos[2]);
        var exterior = player.Playfield;
        Assert.IsTrue(f.Lifecycle.TryEnter(player, Shuttle));
        d.AwaitTransfers(() => f.Session.Transfers.Count == 1);
        var world = (QuestDungeonPlayfield)f.Session.Transfers.Single().World;
        static System.Threading.Lock Gate(Playfield w) => (System.Threading.Lock)typeof(Playfield)
            .GetField("_tickSync", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w)!;
        NpcCharacter[] Visible(string key)
        {
            var visible = new List<Dynel>();
            world.GetRequiredService<DynelRegistry>().CopyDynels(visible);
            return visible.OfType<NpcCharacter>().Where(n => n.SpawnHash == key && !n.IsDead).ToArray();
        }
        void Wake()
        {
            var spawns = world.GetRequiredService<HashSpawnSystem>();
            var tick = typeof(HashSpawnSystem).GetMethod("OnIndoorSpawnTick", BindingFlags.Instance | BindingFlags.NonPublic)!;
            foreach (var _ in world.Layout.AssignedEnemies)
                tick.Invoke(spawns, null);
            f.AssertNoErrors();
        }
        void Join()
        {
            player.Playfield = world;
            player.Position = Visible(hash).Single().Position;
            world.GetRequiredService<DynelRegistry>().Register(player);
            player.MarkClientInPlay(DateTime.UnixEpoch);
            player.Stats.Set(CharacterStat.XPKillRange, f.GameData.Progression.Levels[150].XpKillRange);
            player.Stats.Set(CharacterStat.MaxHealth, 10000000);
            player.Stats.Set(CharacterStat.Health, 10000000);
            player.Stats.Set(CharacterStat.MaxNanoEnergy, 50000);
            player.Stats.Set(CharacterStat.CurrentNano, 50000);
            var locality = world.GetRequiredService<PlayfieldLocality>();
            locality.RegisterDynel(player);
            locality.ActivatePlayerVisibility(player);
        }
        void Leave()
        {
            world.GetRequiredService<PlayfieldLocality>().UnregisterDynel(player);
            world.GetRequiredService<DynelRegistry>().Unregister(player.Identity);
            player.Playfield = exterior;
        }
        void Kill(NpcCharacter actor)
        {
            player.Position = actor.Position;
            Assert.IsTrue(actor.ApplyDamage(player, actor.Stats.GetOrZero(CharacterStat.Health), HitType.Normal), actor.SpawnHash);
            f.AssertNoErrors();
        }
        lock (Gate(world))
        {
            Wake();
            Join();
            if (hash == "CCAT")
            {
                Assert.AreEqual(42, Visible("AOCO").Length);
                Assert.IsEmpty(Visible("CCAC"));
                Kill(Visible("ACCN").Single());
                Kill(Visible("AOCO").First());
                Wake();
                Assert.IsEmpty(Visible("CCAC"));
                Assert.AreEqual(0, quest.Progress);
            }
            if (hash == "MLOS")
            {
                Assert.AreEqual(7, Visible("ANOV").Length);
                Assert.IsEmpty(Visible("NOVO"));
                Kill(Visible("VOID").Single());
                Kill(Visible("ANOV").First());
            }
            Leave();
        }
        Assert.IsTrue(f.Manager.TryReleaseQuestDungeon(binding.Playfield, quest.QuestId));
        if (hash == "CCAT")
            database!.Restart();
        Assert.AreEqual(1, Execute("SELECT COUNT(*) FROM generatedquests", true));
        f.RestartService();
        world = (QuestDungeonPlayfield)f.Lifecycle.ResolveLogin(player.Identity.Instance, binding.Playfield, null)!.Value.Playfield!;
        lock (Gate(world))
        {
            Wake();
            Join();
            var boss = Visible(hash).Single();
            Assert.AreEqual(168, boss.Stats.GetOrZero(CharacterStat.Level));
            Assert.AreEqual(binding, world.Layout.Assignment);
            Assert.IsTrue(boss.Weapons.Count > 0);
            if (hash == "CCAT")
            {
                Assert.AreEqual(41, Visible("AOCO").Length);
                Assert.IsEmpty(Visible("ACCN"));
                Assert.AreEqual(1, Visible("HAQY").Length);
                var accelerator = Visible("CCAC").Single();
                player.Position = accelerator.Position;
                accelerator.ApplyDamage(player, 1, HitType.Normal);
                for (int i = 0; i < 60 && player.Stats.GetOrZero(CharacterStat.Health) == 10000000; i++)
                    accelerator.Tick(1);
                Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.Health) < 10000000);
                Kill(accelerator);
                accelerator.Tick(Character.CorpseSwapDelayMilliseconds / 1000d + 0.1);
                var bodies = new List<Dynel>();
                world.GetRequiredService<DynelRegistry>().CopyDynels(bodies);
                Assert.IsNotEmpty(bodies.OfType<Corpse>().Single().Loot.Content);
                Assert.AreEqual(0, quest.Progress);
                Assert.IsFalse(world.TokenProgress!.IsKilled("objective", 0));
            }
            if (hash == "MLOS")
            {
                Assert.AreEqual(6, Visible("ANOV").Length);
                Assert.IsEmpty(Visible("VOID"));
                Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() =>
                {
                    Wake();
                    return Visible("NOVO").Length == 6;
                }, TimeSpan.FromSeconds(32)));
                var replacement = Visible("NOVO").First();
                int initialAxp = player.Stats.GetOrZero(CharacterStat.AlienXP);
                int initialXp = player.Stats.GetOrZero(CharacterStat.XP);
                Kill(replacement);
                replacement.Tick(Character.CorpseSwapDelayMilliseconds / 1000d + 0.1);
                Wake();
                Assert.AreEqual(5, Visible("NOVO").Length);
                Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() =>
                {
                    Wake();
                    return Visible("NOVO").Length == 6;
                }, TimeSpan.FromSeconds(32)));
                Kill(Visible("NOVO").Single(n => n.Position.Equals(replacement.Position)));
                Assert.AreEqual(initialAxp, player.Stats.GetOrZero(CharacterStat.AlienXP));
                Assert.AreEqual(initialXp, player.Stats.GetOrZero(CharacterStat.XP));
                Assert.AreEqual(0, quest.Progress);
            }
            if (hash == "MEOO")
                Assert.IsEmpty(Visible("ANOV"));
            player.Position = boss.Position;
            var partner = d.Members[1].Player;
            if (hash is "MEOO" or "MYOS")
            {
                partner.Playfield = world;
                partner.Position = boss.Position;
                partner.Stats.Set(CharacterStat.MaxHealth, 10000000);
                partner.Stats.Set(CharacterStat.Health, 10000000);
                partner.Stats.Set(CharacterStat.MaxNanoEnergy, 50000);
                partner.Stats.Set(CharacterStat.CurrentNano, 50000);
                world.GetRequiredService<DynelRegistry>().Register(partner);
                partner.MarkClientInPlay(DateTime.UnixEpoch);
                var locality = world.GetRequiredService<PlayfieldLocality>();
                locality.RegisterDynel(partner);
                locality.ActivatePlayerVisibility(partner);
            }
            int full = boss.Stats.GetOrZero(CharacterStat.Health);
            boss.ApplyDamage(player, hash == "MOOB" ? full / 2 : 1, HitType.Normal);
            Assert.IsTrue(boss.Brain!.Hate.Contains(player.Identity));
            for (int i = 0; i < 160; i++)
            {
                boss.Tick(1);
                if (hash == "MOOB")
                    foreach (var healer in Visible("SHIPCO"))
                        healer.Tick(1);
                if (hash == "EBOT")
                    foreach (var drone in Visible("SHIPADS"))
                        drone.Tick(1);
                if (hash == "MLOS")
                    foreach (var globe in Visible("ANOV"))
                        globe.Tick(1);
                if (hash switch
                {
                    "MOOB" => boss.Stats.GetOrZero(CharacterStat.Health) >= full - full / 2 + 10000,
                    "EBOT" => Visible("ATDE").Length > 0,
                    "MYOS" => player.IsStunned,
                    "MLOS" => player.IsStunned && player.Stats.GetOrZero(CharacterStat.CurrentNano) < 50000,
                    "MEOO" => player.Stats.GetOrZero(CharacterStat.CurrentNano) < 50000,
                    _ => player.Stats.GetOrZero(CharacterStat.Health) < 10000000
                }) break;
            }
            f.AssertNoErrors();
            Assert.AreEqual(player.Identity, boss.FightingTarget);
            if (hash is "MLOS" or "EBOT")
            {
                var caster = Visible(hash == "MLOS" ? "ANOV" : "SHIPADS").First();
                var weapon = caster.Weapons.Values.First().Item;
                var result = ZoneEngine_New.Core.Helpers.DamageCalculator.CalculateFromWeapon(caster, player, weapon);
                Assert.IsTrue(result.IsHit);
                Assert.AreEqual(0, result.Damage);
            }
            if (hash == "MOOB") Assert.IsTrue(boss.Stats.GetOrZero(CharacterStat.Health) >= full - full / 2 + 10000);
            if (hash is "MLOS" or "MYOS") Assert.IsTrue(player.IsStunned);
            if (hash is "MLOS" or "MEOO") Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.CurrentNano) < 50000);
            if (hash == "EBOT")
            {
                Assert.IsNotEmpty(Visible("ATDE"));
                var explosive = Visible("ATDE").First();
                Assert.IsNotNull(explosive.PendingPulse);
                int hp = player.Stats.GetOrZero(CharacterStat.Health);
                explosive.Tick(1);
                Assert.IsNotNull(explosive.PendingPulse);
                explosive.Tick(2.7);
                Assert.IsNull(explosive.PendingPulse);
                Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.Health) < hp);
            }
            if (hash is "MEOO" or "MYOS")
            {
                if (hash == "MYOS") Assert.IsTrue(partner.IsStunned);
                else Assert.IsTrue(partner.Stats.GetOrZero(CharacterStat.CurrentNano) < 50000);
                world.GetRequiredService<PlayfieldLocality>().UnregisterDynel(partner);
                world.GetRequiredService<DynelRegistry>().Unregister(partner.Identity);
                partner.Playfield = exterior;
            }
            int present = hash == "CCAT" ? 1 : size;
            foreach (var member in d.Members.Skip(1).Take(present - 1))
            {
                var other = member.Player;
                other.Playfield = world;
                other.Position = boss.Position;
                other.Stats.Set(CharacterStat.MaxHealth, 100000);
                other.Stats.Set(CharacterStat.Health, 100000);
                other.Stats.Set(CharacterStat.Side, 1);
                world.GetRequiredService<DynelRegistry>().Register(other);
                other.MarkClientInPlay(DateTime.UnixEpoch);
                var local = world.GetRequiredService<PlayfieldLocality>();
                local.RegisterDynel(other);
                local.ActivatePlayerVisibility(other);
            }
            if (hash == "CCAT") d.Members[1].Session.UnbindPlayer();
            int beforeAxp = player.Stats.GetOrZero(CharacterStat.AlienXP);
            int beforeLevel = player.Stats.GetOrZero(CharacterStat.AlienLevel);
            int beforeXp = player.Stats.GetOrZero(CharacterStat.XP);
            Kill(boss);
            Assert.AreEqual(1, quest.Progress);
            Assert.IsTrue(world.TokenProgress!.DefeatedAssignedTarget(boss, player.Identity.Instance));
            Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.AlienXP) > beforeAxp
                || player.Stats.GetOrZero(CharacterStat.AlienLevel) > beforeLevel, "alien experience");
            Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.XP) > beforeXp
                || player.Stats.GetOrZero(CharacterStat.Level) > 150, "kill experience");
            Assert.AreEqual(present, Execute($"SELECT SUM(Progress) FROM characterquests WHERE QuestId='{quest.QuestId}'", true));
            if (hash == "CCAT")
            {
                var missing = store.Load(partner.Identity.Instance).Single(row => row.QuestId == quest.QuestId);
                Assert.AreEqual((int)QuestState.Completed, missing.State);
                Assert.AreEqual(0, missing.Progress);
                Assert.AreEqual(0, Execute($"SELECT COUNT(*) FROM missionflags WHERE CharacterId={partner.Identity.Instance} AND QuestId='{quest.QuestId}' AND FlagKey LIKE 'token-reward:%'", true));
            }
            Wake();
            if (hash == "CCAT")
            {
                Assert.AreEqual(41, Visible("AOCO").Length);
                Kill(Visible("AOCO").First());
                Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() =>
                {
                    Wake();
                    return Visible("HAQY").Length == 2;
                }, TimeSpan.FromSeconds(6)));
            }
            foreach (var member in d.Members.Skip(1).Take(present - 1))
            {
                Assert.AreEqual(1, f.Quests.GetLog(member.Player).Quests[quest.QuestId].Progress);
                Assert.IsTrue(member.Player.Stats.GetOrZero(CharacterStat.AlienXP) > 0
                    || member.Player.Stats.GetOrZero(CharacterStat.AlienLevel) > 0);
            }
            if (present > 1)
            {
                boss.Tick(Character.CorpseSwapDelayMilliseconds / 1000d + 0.1);
                var remains = new List<Dynel>();
                world.GetRequiredService<DynelRegistry>().CopyDynels(remains);
                var body = remains.OfType<Corpse>().Single(c => c.Owner == boss.Identity);
                Assert.AreEqual(player.Identity, body.LootWinner);
                Assert.IsNotEmpty(body.Loot.Content);
                Assert.IsTrue(body.TryUse(partner));
                Assert.IsFalse(body.TryUse(player));
                body.Close();
            }
            int earnedXp = player.Stats.GetOrZero(CharacterStat.XP);
            int possible = world.Layout.AssignedEnemies.Count(a => !a.Remains && !a.RetireWithObjective && a.Parent == null);
            string feedback = ZoneEngine_New.Core.Helpers.ClientFeedback.FormatText(66434430, (float)(100.0 / possible));
            Assert.AreEqual(side == 0 ? 0 : 1, f.Session.Sent.OfType<FormatFeedbackMessage>()
                .Count(m => m.FormattedMessage == feedback));
            int earnedAxp = player.Stats.GetOrZero(CharacterStat.AlienXP);
            f.Quests.OnNpcKilled(boss, [player]);
            f.Quests.RetryPendingRewards(player, true);
            f.Quests.RetryPendingRewards(player, true);
            f.AssertNoErrors();
            Assert.IsFalse(quest.IsActive);
            Assert.AreEqual(earnedXp, player.Stats.GetOrZero(CharacterStat.XP));
            Assert.AreEqual(earnedAxp, player.Stats.GetOrZero(CharacterStat.AlienXP));
            int[] tokens = player.Inventory.Inventory.Content.Values.Where(i => i.LowId is 96349 or 96350)
                .Select(i => i.LowId).ToArray();
            CollectionAssert.AreEqual(side == 0 || roll == 4 ? Array.Empty<int>() : new[] { side == 1 ? 96350 : 96349 }, tokens);
            Assert.AreEqual(tokens.Length, Execute("SELECT COUNT(*) FROM item_instances WHERE LowId IN (96349,96350) AND Quality=1", true));
            foreach (string key in new[] { "SHIPADS", "ATDE", "ANOV", "NOVO", "VOID" })
                Assert.IsEmpty(Visible(key), key);
            Leave();
        }
    }

    [TestMethod]
    public void AcceptedShipSurvivesRosterChangesAndConduitDeath()
    {
        var store = Store();
        ClearAssignments();
        using var d = new Dialogue(4, store);
        var f = d.World;
        var player = f.Player;
        f.EncounterRoll = 0;
        foreach (var member in d.Members)
            member.Player.Stats.Set(CharacterStat.Level, 125);
        d.Open();
        d.Answer(0);
        var quest = f.Quests.GetLog(player).Quests.Values.Single();
        var accepted = quest.Template.TeamSelection!;
        var binding = accepted.Dungeon!;
        var expected = f.Layouts.GenerateAssigned(accepted.Offer, binding.Playfield, binding.Seed, 125)!;
        var leaver = d.Members.Last().Player;
        Assert.IsTrue(f.Manager.Teams.TryHandle(leaver, new CharacterActionMessage
        {
            Identity = leaver.Identity, Target = leaver.Identity, Action = CharacterActionType.LeaveTeam
        }));
        Assert.AreEqual(3, f.Manager.Teams.GetMissionTeam(player)!.MemberIds.Count);
        player.Stats.Set(CharacterStat.Level, 210);
        player.Stats.Set(CharacterStat.SK, f.GameData.Progression.ShadowFloor(210));
        var pos = quest.Template.Waypoint!.Position;
        player.Position = new AORebirth.Core.Vector.Vector3(pos[0], pos[1], pos[2]);
        var exterior = player.Playfield;
        Assert.IsTrue(f.Lifecycle.TryEnter(player, Shuttle));
        d.AwaitTransfers(() => f.Session.Transfers.Count == 1);
        var world = (QuestDungeonPlayfield)f.Session.Transfers.Single().World;
        static System.Threading.Lock Gate(Playfield w) => (System.Threading.Lock)typeof(Playfield)
            .GetField("_tickSync", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w)!;
        static NpcCharacter[] Conduits(QuestDungeonPlayfield w)
        {
            var spawns = w.GetRequiredService<HashSpawnSystem>();
            var tick = typeof(HashSpawnSystem).GetMethod("OnIndoorSpawnTick", BindingFlags.Instance | BindingFlags.NonPublic)!;
            foreach (var _ in w.Layout.AssignedEnemies)
                tick.Invoke(spawns, null);
            var visible = new List<Dynel>();
            w.GetRequiredService<DynelRegistry>().CopyDynels(visible);
            return visible.OfType<NpcCharacter>().Where(n => n.SpawnHash == "SHIPCO").ToArray();
        }
        lock (Gate(world))
        {
            CollectionAssert.AreEqual(expected.GeneratorPayload, world.Layout.GeneratorPayload);
            CollectionAssert.AreEqual(expected.AssignedEnemies.ToArray(), world.Layout.AssignedEnemies.ToArray());
            var conduits = Conduits(world);
            Assert.AreEqual(2, conduits.Length);
            var victim = conduits.First();
            player.Playfield = world;
            player.Position = victim.Position;
            var registry = world.GetRequiredService<DynelRegistry>();
            registry.Register(player);
            player.MarkClientInPlay(DateTime.UnixEpoch);
            player.Stats.Set(CharacterStat.XPKillRange, f.GameData.Progression.Levels[210].XpKillRange);
            player.Stats.Set(CharacterStat.MaxHealth, 100000);
            player.Stats.Set(CharacterStat.Health, 100000);
            var locality = world.GetRequiredService<PlayfieldLocality>();
            locality.RegisterDynel(player);
            locality.ActivatePlayerVisibility(player);
            Assert.IsTrue(victim.ApplyDamage(player, victim.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
            Assert.AreEqual(0, quest.Progress);
            locality.UnregisterDynel(player);
            registry.Unregister(player.Identity);
            player.Playfield = exterior;
        }
        Assert.IsTrue(f.Manager.TryReleaseQuestDungeon(binding.Playfield, quest.QuestId));
        database!.Restart();
        Assert.AreEqual(1, Execute($"SELECT COUNT(*) FROM missionobjectiveobservations WHERE QuestId='{quest.QuestId}'", true));
        f.RestartService();
        var restored = (QuestDungeonPlayfield)f.Lifecycle.ResolveLogin(player.Identity.Instance, binding.Playfield, null)!.Value.Playfield!;
        lock (Gate(restored))
        {
            Assert.AreNotSame(world, restored);
            Assert.AreEqual(binding, restored.Layout.Assignment);
            CollectionAssert.AreEqual(expected.AssignedEnemies.ToArray(), restored.Layout.AssignedEnemies.ToArray());
            Assert.AreEqual(1, Conduits(restored).Length);
            Assert.IsFalse(restored.TokenProgress!.IsKilled("objective", 0));
            f.AssertNoErrors();
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AssignedRetirementIsScopedAndPreservesUntimedAssignments(bool timed)
    {
        var store = Store();
        ClearAssignments();
        using var d = new Dialogue(3, store);
        var f = d.World;
        d.Open();
        d.Answer(0);
        var quest = f.Quests.GetLog(f.Player).Quests.Values.Single();
        string id = quest.QuestId;
        int field = quest.Template.TeamSelection!.Dungeon!.Playfield;
        var destination = quest.Template.Waypoint!.Position;
        f.Player.Position = new AORebirth.Core.Vector.Vector3(destination[0], destination[1], destination[2]);
        Assert.IsTrue(f.Lifecycle.TryEnter(f.Player, Shuttle));
        d.AwaitTransfers(() => f.Session.Transfers.Count == 1);
        var ship = (QuestDungeonPlayfield)f.Session.Transfers.Single().World;
        Assert.IsTrue(Execute($"SELECT COUNT(*) FROM missionflags WHERE QuestId='{id}'", true) > 0);
        Assert.AreEqual(0, store.PurgeEndedGeneratedQuests(DateTime.UtcNow.Ticks, 5));
        Assert.IsNull(quest.ExpiresAtUtc);
        Assert.IsEmpty(store.LoadExpiredQuestsWithKeys(DateTime.UtcNow.AddYears(1).Ticks, 5));
        Assert.IsTrue(f.Manager.Teams.TryHandle(f.Player, new CharacterActionMessage
        {
            Identity = f.Player.Identity, Target = d.Members[1].Player.Identity, Action = CharacterActionType.TransferLeader
        }));
        foreach (var member in d.Members.Skip(1))
            Assert.IsTrue(f.Manager.Teams.TryHandle(member.Player, new CharacterActionMessage
            {
                Identity = member.Player.Identity, Target = member.Player.Identity, Action = CharacterActionType.LeaveTeam
            }));
        Assert.IsNull(f.Manager.Teams.GetMissionTeam(f.Player));
        Assert.AreSame(ship, f.Lifecycle.ResolveLogin(f.Player.Identity.Instance, field, ship.Layout.Spawn)!.Value.Playfield);
        int journal = QuestJournal.JournalInstance(id);
        Assert.IsTrue(f.Quests.TryAbandon(d.Members[1].Player, journal));
        Assert.AreEqual(3, Execute($"SELECT COUNT(*) FROM characterquests WHERE QuestId='{id}' AND State=1", true));
        AssertKeyCount(3);
        if (timed)
        {
            // Use a timed persisted assignment to exercise the standard expiry sweep.
            Execute($"UPDATE generatedquests SET ExpiresAtUtcTicks={DateTime.UtcNow.Ticks - 1} WHERE QuestId='{id}'");
            typeof(QuestDungeonService).GetMethod("Sweep", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Service, null);
        }
        else
        {
            Execute("ALTER TABLE characterquests ADD CONSTRAINT deny_close CHECK (CharacterId<>78 OR State<>5)");
            try
            {
                var definition = store.LoadGenerated(id)!;
                Assert.ThrowsExactly<MySqlException>(() => new MySqlCharacterQuestDao(() => new MySqlConnection(connection))
                    .EndTeamQuest(id, 5, DateTime.UtcNow.Ticks, null, f.Player.Identity.Instance, quest.AssignedAtUtc.Ticks, definition));
                Assert.AreEqual(3, Execute($"SELECT COUNT(*) FROM characterquests WHERE QuestId='{id}' AND State=1", true));
                AssertKeyCount(3);
            }
            finally { Execute("ALTER TABLE characterquests DROP CHECK deny_close"); }
            Assert.IsTrue(f.Quests.TryAbandon(f.Player, journal));
        }
        var state = timed ? QuestState.Expired : QuestState.Abandoned;
        d.AwaitTransfers(() => d.Members.All(m => m.Player.QuestLog!.Quests[id].State == state));
        Assert.AreEqual(3, Execute($"SELECT COUNT(*) FROM characterquests WHERE QuestId='{id}' AND State={(int)state}", true));
        AssertKeyCount(0, retired: 3);
        foreach (var member in d.Members)
            Assert.IsFalse(member.Player.Inventory.EnumerateHeldItems().Any(i => i.Identity.Type == IdentityType.MissionKey));
        Assert.IsFalse(f.Manager.TryGetQuestDungeon(field, out _));
        Assert.IsFalse(f.Lifecycle.TryEnter(f.Player, Shuttle));
        // An entry worker may still have a valid snapshot of the old roster after a terminal notification.
        if (!timed)
        {
            var stale = f.Quests.AssignedPopulation(id, quest.AssignedAtUtc.Ticks, quest.Template.TeamSelection!);
            StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(() => stale.Seal()).Message,
                "ended before population");
        }
        Assert.AreEqual(0, store.PurgeEndedGeneratedQuests(DateTime.UtcNow.AddDays(-1).Ticks, 5));
        Assert.AreEqual(1, store.PurgeEndedGeneratedQuests(DateTime.UtcNow.AddMinutes(1).Ticks, 5));
        foreach (var table in new[] { "generatedquests", "characterquests", "missionflags", "missionobjectiveprogress", "missionobjectiveobservations" })
            Assert.AreEqual(0, Execute($"SELECT COUNT(*) FROM {table} WHERE QuestId='{id}'", true), table);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AssignedRecoveryAfterDeathAndWipe(bool wipe)
    {
        var store = Store();
        ClearAssignments();
        using var d = new Dialogue(2, store);
        var f = d.World;
        f.EncounterRoll = 0;
        d.Open();
        d.Answer(1);
        var quest = f.Quests.GetLog(f.Player).Quests.Values.Single();
        int field = quest.Template.TeamSelection!.Dungeon!.Playfield;
        var dest = quest.Template.Waypoint!.Position;
        var exterior = f.Player.Playfield!;
        foreach (var (player, _) in d.Members)
        {
            player.Position = new AORebirth.Core.Vector.Vector3(dest[0], dest[1], dest[2]);
            player.StoreSavePoint();
        }
        Assert.IsTrue(f.Lifecycle.TryEnter(f.Player, Shuttle));
        d.AwaitTransfers(() => f.Session.Transfers.Count == 1);
        var world = (QuestDungeonPlayfield)f.Session.Transfers.Single().World;
        var registry = world.GetRequiredService<DynelRegistry>();
        var local = world.GetRequiredService<PlayfieldLocality>();
        lock ((System.Threading.Lock)typeof(Playfield).GetField("_tickSync", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(world)!)
        {
            var spawn = world.GetRequiredService<HashSpawnSystem>();
            var wake = typeof(HashSpawnSystem).GetMethod("OnIndoorSpawnTick", BindingFlags.Instance | BindingFlags.NonPublic)!;
            foreach (var _ in world.Layout.AssignedEnemies) wake.Invoke(spawn, null);
            var enemies = new List<Dynel>();
            registry.CopyDynels(enemies);
            var boss = enemies.OfType<NpcCharacter>().Single(a => a.SpawnHash == "MOOB");
            foreach (var (player, _) in d.Members)
            {
                player.Playfield = world;
                player.Position = boss.Position;
                registry.Register(player);
                player.MarkClientInPlay(DateTime.UnixEpoch);
                local.RegisterDynel(player);
                local.ActivatePlayerVisibility(player);
            }
            var target = enemies.OfType<NpcCharacter>().First(a => a.SpawnHash == "SHIPCO");
            Assert.IsTrue(target.ApplyDamage(f.Player, target.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
            int health = boss.Stats.GetOrZero(CharacterStat.Health);
            Assert.IsFalse(boss.ApplyDamage(f.Player, 1, HitType.Normal));
            Assert.AreEqual(health - 1, boss.Stats.GetOrZero(CharacterStat.Health));
            foreach (var (player, _) in d.Members.Take(wipe ? 2 : 1))
            {
                Assert.IsTrue(player.ApplyDamage(boss, 100000, HitType.Normal));
                Assert.IsTrue(player.IsDead);
                Assert.IsFalse(f.Lifecycle.TryEnter(player, Shuttle));
                var saved = player.SettleDeathForLogout();
                Assert.IsNotNull(saved);
                Assert.AreEqual(4364, saved.Value.Playfield);
                Assert.IsFalse(player.IsDead);
                Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.Health) > 0);
                Assert.IsTrue(player.QuestLog!.Quests[quest.QuestId].IsActive);
                local.UnregisterDynel(player);
                registry.Unregister(player.Identity);
                player.Playfield = exterior;
                player.Position = saved.Value.Landing;
                player.QuestLog = null;
                f.Quests.Restore(player);
            }
        }
        Assert.AreEqual(wipe, f.Manager.TryReleaseQuestDungeon(field, quest.QuestId));
        if (wipe) f.RestartService();
        // A fast logout settlement can return before the shared entrance request cooldown elapses.
        Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() => f.Lifecycle.TryEnter(f.Player, Shuttle),
            TimeSpan.FromSeconds(3)));
        d.AwaitTransfers(() => f.Session.Transfers.Count == 2);
        var back = (QuestDungeonPlayfield)f.Session.Transfers.Last().World;
        Assert.AreEqual(!wipe, ReferenceEquals(world, back));
        CollectionAssert.AreEqual(world.Layout.GeneratorPayload, back.Layout.GeneratorPayload);
        Assert.AreEqual(1, Execute($"SELECT COUNT(*) FROM missionobjectiveobservations WHERE QuestId='{quest.QuestId}'", true));
        Assert.IsFalse(back.TokenProgress!.IsKilled("objective", 0));
        Assert.AreEqual(0, f.Quests.GetLog(f.Player).Quests[quest.QuestId].Progress);
        if (!wipe)
        {
            local.UnregisterDynel(d.Members[1].Player);
            registry.Unregister(d.Members[1].Player.Identity);
            d.Members[1].Player.Playfield = exterior;
        }
        f.AssertNoErrors();
    }

    [TestMethod]
    public async System.Threading.Tasks.Task ConcurrentAdmissionExitAndReentry()
    {
        var store = Store();
        ClearAssignments();
        using var d = new Dialogue(3, store);
        var f = d.World;
        var other = MissionTeamAcceptanceIntegrationTests.AttachTeam(f, 3, 80);
        foreach (var member in other)
            f.Player.Playfield!.GetRequiredService<DynelRegistry>().Register(member.Player);
        d.Open();
        d.Answer(0);
        Assert.IsTrue(d.Service.TryOpen(other[0].Session, d.Npc.Identity));
        d.Pump();
        Assert.IsTrue(d.Service.TryAnswer(other[0].Session, d.Npc.Identity, 0));
        d.Pump();
        Assert.IsTrue(d.Service.TryAnswer(other[0].Session, d.Npc.Identity, 2));
        d.Pump();
        Assert.AreEqual(2, Execute("SELECT COUNT(*) FROM generatedquests", true));
        PlayerQuest Quest(Player player) => player.QuestLog!.Quests.Values.Single();
        var outside = Quest(f.Player).Template.Waypoint!.Position;
        foreach (var member in d.Members.Concat(other))
            member.Player.Position = new AORebirth.Core.Vector.Vector3(outside[0], outside[1], outside[2]);
        var routes = new DestinationsCatalog();
        routes.ConfigureRoot(f.GameData.RootPath);
        using var dock = PlayfieldWorldSimulation.Create(4364, f.GameData.GetPlayfieldGeometry(4364),
            f.GameData.GetPlayfieldMetaData(4364), routes, f.GameData, Logger, QuestDungeonDestinationTests.RuntimeItems.Value);
        var at = f.Player.Position;
        Assert.IsTrue(dock.TryResolveZoneCrossing(at.xf, at.zf + 6, at, [], default, out var walkIn));
        Assert.AreEqual(ZoneTriggerKind.MissionEntrance, walkIn.Trigger.Kind);
        Assert.AreEqual(Shuttle.Instance, walkIn.Trigger.DynelInstance);
        bool Enter(Player member) => f.Lifecycle.TryEnter(member, Shuttle);
        var outsider = TestWorld.CreatePlayer(200);
        var transport = new Session();
        transport.BindPlayer(outsider);
        outsider.Session = transport;
        outsider.Playfield = f.Player.Playfield;
        outsider.Position = f.Player.Position;
        outsider.QuestLog = new QuestLog();
        outsider.Stats.Set(CharacterStat.Health, 100);
        // Even injecting another member's log cannot make the outsider a recipient.
        var foreign = Quest(f.Player);
        outsider.QuestLog.Quests[foreign.QuestId] = foreign;
        Assert.IsFalse(Enter(outsider));
        Assert.AreEqual(0, transport.Transfers.Count);
        Assert.IsFalse(f.Lifecycle.TryEnter(f.Player, new Identity { Type = IdentityType.MissionEntrance, Instance = 0 }));
        var concurrent = d.Members.Take(2).Concat(other.Take(2)).Select(m =>
            System.Threading.Tasks.Task.Run(() => Enter(m.Player))).ToArray();
        Assert.IsTrue((await System.Threading.Tasks.Task.WhenAll(concurrent).WaitAsync(TimeSpan.FromSeconds(30))).All(x => x));
        d.AwaitTransfers(() => d.Members.Take(2).Concat(other.Take(2)).All(m => m.Session.Transfers.Count == 1));
        var first = (QuestDungeonPlayfield)f.Session.Transfers.Single().World;
        var second = (QuestDungeonPlayfield)other[0].Session.Transfers.Single().World;
        Assert.AreNotEqual(first.Identity.Instance, second.Identity.Instance);
        Assert.AreNotEqual(first.QuestId, second.QuestId);
        Assert.AreSame(first, d.Members[1].Session.Transfers.Single().World);
        Assert.AreSame(second, other[1].Session.Transfers.Single().World);
        Assert.IsTrue(Enter(d.Members[2].Player));
        Assert.AreSame(first, d.Members[2].Session.Transfers.Single().World);

        var late = other[2];
        late.Session.RejectTransfer = true;
        Assert.IsFalse(Enter(late.Player));
        Assert.IsTrue(Quest(late.Player).IsActive);
        Assert.AreSame(f.Player.Playfield, late.Player.Playfield);
        late.Session.RejectTransfer = false;
        f.RestartService();
        Assert.IsTrue(Enter(late.Player));
        Assert.AreSame(second, late.Session.Transfers.Single().World);

        foreach (var world in new[] { first, second })
        {
            var simulation = world.WorldAccess.Instance!;
            var start = world.Layout.Spawn;
            Assert.IsTrue(world.TrySnapFeetToFloor(start, out _));
            Assert.IsFalse(simulation.TryResolveZoneCrossing(start.xf, start.zf, start, [], default, out _));
            var dynels = new List<Dynel>();
            world.GetRequiredService<DynelRegistry>().CopyDynels(dynels);
            var doors = dynels.OfType<Door>().ToArray();
            Assert.AreEqual(world.Layout.Geometry!.Doors.Count, doors.Length);
            Assert.IsTrue(world.Layout.AssignedEnemies.Count > 0);
            var exit = doors.Single(door => door.Position.xf < 0.01f && door.Position.zf == start.zf);
            Assert.IsTrue(exit.IsOpen);
            Assert.IsTrue(simulation.TryResolveZoneCrossing(start.xf, start.zf, exit.Position, [], default, out var crossing));
            Assert.AreEqual(ZoneTriggerKind.DungeonExit, crossing.Trigger.Kind);
            Assert.AreEqual(4364, crossing.DestPlayfieldId);
            Assert.IsFalse(dock.TryResolveZoneCrossing(crossing.Landing.xf, crossing.Landing.zf, crossing.Landing, [], default, out _));
            Assert.IsTrue(f.GameData.TryGetDynelCollisionSphere(266913, out var radius, out _));
            Assert.IsTrue(Math.Abs(crossing.Landing.z - outside[2]) >= radius + f.GameData.PlayerCollisionSphere!.Radius);
            foreach (var door in doors.Where(door => door != exit))
            {
                Assert.IsFalse(door.IsLocked);
                Assert.IsTrue(door.IsOpen || door.OpenByTouch());
                Assert.IsTrue(world.TrySnapFeetToFloor(door.Position, out _));
                var socket = world.Layout.Geometry.Doors.Single(p =>
                    Math.Abs(p.Position.X - door.Position.x) < 0.01 && Math.Abs(p.Position.Z - door.Position.z) < 0.01
                    && Math.Abs(p.Position.Y - door.Position.y) < 0.01);
                var x = socket.YawDegrees % 180 == 0 ? 0 : 1;
                var z = 1 - x;
                var left = new AORebirth.Core.Vector.Vector3(door.Position.x - x, door.Position.y + 1, door.Position.z - z);
                var right = new AORebirth.Core.Vector.Vector3(door.Position.x + x, door.Position.y + 1, door.Position.z + z);
                simulation.InvalidateLineOfSight();
                Assert.IsTrue(simulation.HasLineOfSight(left, right));
                Assert.IsFalse(simulation.TrySphereCast(left, right, f.GameData.PlayerCollisionSphere!.Radius, out _, out _));
            }
        }

        // Exercise the real occupancy check for individual and final departure.
        var registry = first.GetRequiredService<DynelRegistry>();
        var original = f.Player.Playfield;
        foreach (var (body, _) in d.Members)
        {
            body.Playfield = first;
            registry.Register(body);
        }
        for (int i = 0; i < d.Members.Count; i++)
        {
            Assert.IsFalse(f.Manager.TryReleaseQuestDungeon(first.Identity.Instance, first.QuestId));
            var body = d.Members[i].Player;
            registry.Unregister(body.Identity);
            body.Playfield = original;
        }
        var emptyAt = DateTime.UtcNow;
        f.Manager.SweepQuestDungeons(emptyAt, TimeSpan.FromMinutes(1));
        Assert.IsTrue(f.Manager.TryGetQuestDungeon(first.Identity.Instance, out _));
        var guard = second.GetRequiredService<DynelRegistry>();
        guard.Register(other[0].Player);
        f.Manager.SweepQuestDungeons(emptyAt.AddMinutes(2), TimeSpan.FromMinutes(1));
        guard.Unregister(other[0].Player.Identity);
        Assert.IsFalse(f.Manager.TryGetQuestDungeon(first.Identity.Instance, out _));
        var restored = f.Lifecycle.ResolveLogin(f.Player.Identity.Instance, first.Identity.Instance, first.Layout.Spawn);
        Assert.IsNotNull(restored);
        var fresh = (QuestDungeonPlayfield)restored.Value.Playfield!;
        Assert.AreNotSame(first, fresh);
        CollectionAssert.AreEqual(first.Layout.GeneratorPayload, fresh.Layout.GeneratorPayload);
        Assert.IsTrue(f.Manager.TryReleaseQuestDungeon(fresh.Identity.Instance, fresh.QuestId));
        f.RestartService();
        Assert.IsTrue(Enter(f.Player));
        d.AwaitTransfers(() => f.Session.Transfers.Count > 1);
        var reentry = (QuestDungeonPlayfield)f.Session.Transfers.Last().World;
        CollectionAssert.AreEqual(first.Layout.GeneratorPayload, reentry.Layout.GeneratorPayload);
        Assert.IsTrue(f.Manager.TryGetQuestDungeon(second.Identity.Instance, out var stillLive));
        Assert.AreSame(second, stillLive);

        var leaver = d.Members[1].Player;
        var accepted = Quest(leaver);
        var selection = accepted.Template.TeamSelection!;
        accepted.Template.TeamSelection = selection with { Dungeon = selection.Dungeon! with { Seed = selection.Dungeon!.Seed ^ 1 } };
        f.RestartService();
        Assert.IsFalse(Enter(leaver));
        Assert.IsTrue(accepted.IsActive);
        accepted.Template.TeamSelection = selection;
        Assert.IsTrue(f.Quests.TryAbandon(leaver, QuestJournal.JournalInstance(accepted.QuestId)));
        f.RestartService();
        Assert.IsTrue(accepted.IsActive);
        Assert.IsTrue(Enter(leaver));
        Assert.IsTrue(Enter(d.Members[2].Player));
        Assert.IsTrue(f.Quests.TryAbandon(f.Player, QuestJournal.JournalInstance(accepted.QuestId)));
        d.AwaitTransfers(() => d.Members.All(m => !Quest(m.Player).IsActive));
        Assert.IsFalse(Enter(leaver));
        Assert.IsFalse(f.Manager.TryGetQuestDungeon(first.Identity.Instance, out _));
        Assert.AreSame(second, f.Lifecycle.ResolveLogin(other[0].Player.Identity.Instance,
            second.Identity.Instance, second.Layout.Spawn)!.Value.Playfield);
        Assert.AreEqual(3, Execute("SELECT COUNT(*) FROM characterquests WHERE State=5", true));
        Assert.AreEqual(3, Execute("SELECT COUNT(*) FROM characterquests WHERE State=1", true));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public void RecruiterPopulation(int choice)
    {
        var store = Store();
        var report = new List<string> { "puller,size,partner,floors,ordinary,boss,level,hp,minDamage,maxDamage" };
        foreach (int level in new[] { 1, 10, 25, 50, 60, 75, 100, 125, 150, 175, 200, 210, 219, 220 })
        foreach (int size in Enumerable.Range(2, 5))
        {
            ClearAssignments();
            using var scene = new Dialogue(size, store);
            scene.World.EncounterRoll = choice == 2 ? 1 : 0;
            int partner = level >= 219 ? 199 + (size - 2) % 3 : Math.Max(1, level - 1);
            for (int member = 0; member < size; member++)
                scene.Members[member].Player.Stats.Set(CharacterStat.Level, member % 2 == 0 ? level : partner);
            scene.Open();
            scene.Answer(choice);
            var f = scene.World;
            var quest = f.Quests.GetLog(f.Player).Quests.Values.Single();
            var target = quest.Template.Waypoint!.Position;
            f.Player.Position = new AORebirth.Core.Vector.Vector3(target[0], target[1], target[2]);
            Assert.IsTrue(f.Lifecycle.TryEnter(f.Player, Shuttle));
            scene.AwaitTransfers(() => f.Session.Transfers.Count == 1);
            var ship = (QuestDungeonPlayfield)f.Session.Transfers.Single().World;
            var enemies = ship.Layout.AssignedEnemies;
            var selection = quest.Template.TeamSelection!;
            Assert.AreEqual(size, selection.CharacterIds.Length);
            Assert.AreEqual(level, selection.PullerLevel);
            Assert.IsNull(selection.Offer.PartnerLevel);
            var plan = selection.Offer.Scale!;
            Assert.AreEqual(plan.Floors - 1, ship.Layout.FloorTransitions.Count);
            Assert.IsNotNull(ship.Layout.BossRoomIndex);
            var ordinary = enemies.Where(e => e.RoomIndex != ship.Layout.BossRoomIndex).ToArray();
            Assert.IsTrue(ordinary.Length >= 4 * (plan.Floors - 1));
            Assert.IsTrue(ordinary.All(e => e.Level >= plan.Low && e.Level <= plan.High));
            foreach (var member in scene.Members)
                Assert.AreEqual(selection.Offer, f.Quests.GetLog(member.Player).Quests[quest.QuestId].Template.TeamSelection!.Offer);
            Assert.AreEqual(enemies.Count, Execute($"SELECT RequiredCount FROM missionobjectiveprogress WHERE QuestId='{quest.QuestId}'", true));
            var gate = (System.Threading.Lock)typeof(Playfield).GetField("_tickSync",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ship)!;
            lock (gate)
            {
                var spawns = ship.GetRequiredService<HashSpawnSystem>();
                var wake = typeof(HashSpawnSystem).GetMethod("OnIndoorSpawnTick", BindingFlags.Instance | BindingFlags.NonPublic)!;
                foreach (var _ in enemies)
                    wake.Invoke(spawns, null);
                var visible = new List<Dynel>();
                ship.GetRequiredService<DynelRegistry>().CopyDynels(visible);
                var npcs = visible.OfType<NpcCharacter>().ToArray();
                f.AssertNoErrors();
                CollectionAssert.AreEquivalent(enemies.Select(e => (e.Hash, e.Level)).ToArray(),
                    npcs.Select(n => (n.SpawnHash, n.Stats.GetOrZero(CharacterStat.Level))).ToArray());
                Assert.IsTrue(npcs.All(n => n.Brain != null && n.Attackable && !n.IsDead
                    && (n.Weapons.Count > 0 || n.UploadedNanoIds.Count > 0)
                    && ship.TrySnapFeetToFloor(n.Position, out _)));
                var boss = npcs.Single(n => n.SpawnHash == (choice == 2 ? "EBOT" : "MOOB"));
                int actual = boss.Stats.GetOrZero(CharacterStat.Level);
                Assert.AreEqual(plan.ObjectiveLevel, actual);
                var weapons = boss.Weapons.Values.Select(w => w.Item!).ToArray();
                Assert.AreEqual(4, weapons.Length);
                Assert.IsTrue(weapons.All(w => w.Quality == actual));
                report.Add($"{level},{size},{partner},{plan.Floors - 1},{ordinary.Length},{boss.SpawnHash},{actual}," +
                    $"{boss.Stats.GetOrZero(CharacterStat.Health)},{weapons.Min(w => w.GetStat(CharacterStat.MinDamage))}," +
                    $"{weapons.Max(w => w.GetStat(CharacterStat.MaxDamage))}");
            }
        }
        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, $"universal-combat-{choice}.csv"), report);
    }

    [TestMethod]
    [DataRow(0, "Easy", 2)]
    [DataRow(1, "Medium", 3)]
    [DataRow(2, "Hard", 6)]
    public void AssignAndRestore(int choice, string difficulty, int count)
    {
        var store = Store();
        ClearAssignments();
        using var d = new Dialogue(count, store);
        int level = choice == 0 ? 1 : choice == 2 ? 220 : 60;
        foreach (var member in d.Members) member.Player.Stats.Set(CharacterStat.Level, level);
        d.Open(1);
        if (choice == 0)
        {
            Execute("ALTER TABLE characterquests ADD CONSTRAINT reject_member CHECK (CharacterId <> 78)");
            try { d.Answer(choice, 1); }
            finally { Execute("ALTER TABLE characterquests DROP CHECK reject_member"); }
            d.Empty();
            AssertKeyCount(0);
            Assert.AreEqual(0, Execute("SELECT COUNT(*) FROM characterquests", true));
            Assert.AreEqual(0, Execute("SELECT COUNT(*) FROM generatedquests", true));
            d.Open(1);
        }
        d.Answer(choice, 1);
        Assert.AreEqual(count, Execute("SELECT COUNT(*) FROM characterquests", true));
        Assert.AreEqual(1, Execute("SELECT COUNT(*) FROM generatedquests", true));
        string id = d.World.Quests.GetLog(d.World.Player).Quests.Keys.Single();
        var keys = d.Members.ToDictionary(m => m.Player.Identity.Instance, m => AssertKeyGrant(m.Player, m.Session, id));
        Assert.AreEqual(count, keys.Values.Distinct().Count());
        void Check(Dialogue scene, bool restored)
        {
            AssertKeyCount(count);
            foreach (var (player, session) in scene.Members)
            {
                if (restored)
                {
                    player.QuestLog = null;
                    scene.World.Quests.Restore(player);
                }
                var quest = scene.World.Quests.GetLog(player).Quests[id];
                Assert.IsTrue(quest.IsActive);
                Assert.AreEqual("829N", quest.Template.Hash);
                Assert.AreEqual("MJ9O", quest.Template.Objective.Npc);
                Assert.IsNull(quest.ExpiresAtUtc);
                Assert.IsNull(quest.AcgBuildingGeneratorJson);
                var selected = quest.Template.TeamSelection!;
                Assert.AreEqual(difficulty, selected.Offer.Difficulty);
                Assert.IsTrue(selected.Offer.GrantMissionKey);
                Assert.AreEqual(keys[player.Identity.Instance], selected.KeyFor(player.Identity.Instance));
                Assert.AreEqual(386, selected.Offer.Style);
                Assert.AreEqual(3221229836u, selected.Offer.EntranceInstance);
                Assert.AreEqual(4364, quest.Template.Waypoint!.Playfield);
                Assert.AreEqual(78, selected.PullerId);
                Assert.AreEqual(level, selected.PullerLevel);
                var entry = session.Sent.OfType<QuestFullUpdateMessage>().Single().Quests.Single();
                Assert.AreEqual(QuestJournal.JournalInstance(id), entry.QuestId.Instance);
                AssertKeyReference(entry, keys[player.Identity.Instance]);
                Assert.AreEqual(102307, entry.Unknown24);
                Assert.AreEqual(restored ? 0 : 1, (int)entry.Unknown28);
                Assert.AreEqual(1, entry.QuestActions.Length);
                Assert.AreEqual(4364, entry.QuestActions.Single().PlayfieldId.Instance);
                Assert.AreEqual(IdentityType.NpcHash, entry.QuestActions.Single().UnknownId2.Type);
                Assert.IsTrue(MissionObjectiveModule.RequiresBoundObjective(quest));
                CollectionAssert.AreEqual(Enumerable.Range(77, count).ToArray(), entry.PlayerIds.Select(i => i.Instance).ToArray());
            }
        }
        void Enter(Dialogue scene)
        {
            var player = scene.World.Player;
            var quest = scene.World.Quests.GetLog(player).Quests[id];
            var dungeon = quest.Template.TeamSelection!.Dungeon!;
            var pos = quest.Template.Waypoint!.Position;
            player.Position = new AORebirth.Core.Vector.Vector3(pos[0], pos[1], pos[2]);
            Assert.IsTrue(scene.World.Lifecycle.TryEnter(player, new Identity
                { Type = IdentityType.MissionEntrance, Instance = unchecked((int)3221229836u) }));
            scene.AwaitTransfers(() => scene.World.Session.Transfers.Count > 0);
            var world = (QuestDungeonPlayfield)scene.World.Session.Transfers.Single().World;
            Assert.AreEqual(dungeon, world.Layout.Assignment);
            Assert.AreEqual(id, world.QuestId);
            player.Position = scene.Npc.Position;
        }
        Check(d, false);
        Enter(d);
        Assert.AreEqual(0, store.PurgeEndedGeneratedQuests(DateTime.UtcNow.Ticks, 5));
        Assert.IsFalse(d.World.Quests.TryAssignGenerated(d.World.Player, id, out _));
        Assert.IsFalse(d.World.Quests.TryAssignTemplate(d.World.Player, "829N", out _));
        // Simulate a second process whose logs predate this assignment. The DB must refuse it too.
        using (var stale = new Dialogue(count, Store()))
        {
            stale.Open();
            stale.Answer(choice);
            stale.Empty();
        }
        d.Open();
        d.Answer(0);
        Assert.AreEqual(1, Execute("SELECT COUNT(*) FROM generatedquests", true));
        if (choice == 0)
        {
            database!.Restart();
            // Docker returns before MySQL accepts connections. Use the same bounded
            // readiness probe as initial setup, then read through the production store.
            Assert.AreEqual(count, Execute("SELECT COUNT(*) FROM characterquests", true));
        }
        var before = d.World.Quests.GetLog(d.World.Player).Quests[id].Template.TeamSelection!;
        using var reconnect = new Dialogue(count, Store());
        Check(reconnect, true);
        var after = reconnect.World.Quests.GetLog(reconnect.World.Player).Quests[id].Template.TeamSelection!;
        Assert.AreEqual(before.Offer, after.Offer);
        Assert.IsNotNull(after.Offer.Scale);
        Assert.AreEqual(before.Dungeon, after.Dungeon);
        Enter(reconnect);
        Assert.IsTrue(reconnect.World.Quests.TryAbandon(reconnect.Members.Single(m => m.Player.Identity.Instance == after.PullerId).Player, QuestJournal.JournalInstance(id)));
        reconnect.AwaitTransfers(() => reconnect.Members.All(m => !m.Player.QuestLog!.Quests[id].IsActive));
        AssertKeyCount(0, retired: count);
        reconnect.Open();
        reconnect.Answer(choice);
        Assert.AreEqual(2, Execute("SELECT COUNT(*) FROM generatedquests", true));
        AssertKeyCount(count, retired: count);
    }
}
