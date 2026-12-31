namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using AORebirth.Database.Domain.CharacterCreation;
using AORebirth.Database.Domain.Quests;
using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Missions;
using LoginEngine.CharacterCreation;
using Microsoft.Extensions.DependencyInjection;
using ZoneEngine_New.Core.Playfield.Locality;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Knubot;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.Tradeskills;
using ZoneEngine_New.Core.WorldSimulation;
using Vector3 = AORebirth.Core.Vector.Vector3;
using World = AretePhaseOneTests.World;

[TestClass]
public sealed partial class AretePhaseThreeTests
{
    // Only persistence is isolated. Save, earn, deliver, trade parking and reload all
    // share the same rows. No test step inserts an assignment, objective or reward.
    sealed class Storage : ICharacterQuestStore, ICharacterRepository, IStatRepository,
        ICharacterCoalesceCommit, IInventoryMutationPersistence, ITradePersistence, IInventoryRepository
    {
        internal readonly AuthoredMissionTestDao Dao = new();
        sealed record Checkpoint(Dictionary<string, CharacterQuestCompletionSnapshotData> Quests,
            Dictionary<int, MissionItemInstanceData> Items, Dictionary<int, long> Stats, MissionRewardStageData[] Rewards,
            MissionStateData[] Missions, MissionObjectiveProgressData[] Objectives, string[] Observations, int[] Nanos,
            CharacterRecord? Location);

        internal HashSet<int> Nanos = [];
        internal CharacterRecord? Location;

        // Cross a disk boundary without carrying over live actors, a DAO, inventory objects or service caches.
        internal Storage Restart() => Restart(Dao.TemplateRows);

        // Earlier versions saved the assignment separately. Recreate that persisted image
        // without deleting the successor from the committed transaction being verified.
        internal Storage RestartWithHistoricalGap(string successor)
        {
            var oldRows = new Dictionary<string, CharacterQuestCompletionSnapshotData>(Dao.TemplateRows);
            Assert.IsTrue(oldRows.Remove(successor));
            var restored = Restart(oldRows);
            Assert.IsFalse(restored.Dao.TemplateRows.ContainsKey(successor));
            return restored;
        }

        Storage Restart(Dictionary<string, CharacterQuestCompletionSnapshotData> quests)
        {
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, JsonSerializer.Serialize(new Checkpoint(
                    quests, Dao.Items, Dao.Stats, Dao.Rewards.Values.ToArray(),
                    Dao.Missions.Values.ToArray(), Dao.Objectives.Values.ToArray(), Dao.Observations.ToArray(), Nanos.ToArray(), Location)));
                var image = JsonSerializer.Deserialize<Checkpoint>(File.ReadAllText(path))!;
                var restored = new Storage();
                restored.Dao.TemplateRows = image.Quests;
                restored.Dao.Items = image.Items;
                restored.Dao.Stats = image.Stats;
                restored.Dao.Rewards = image.Rewards.ToDictionary(row =>
                    new MissionRewardKeyData(new MissionKeyData(row.CharacterId, row.QuestId), row.RewardKey));
                restored.Dao.Missions = image.Missions.ToDictionary(row => new MissionKeyData(row.CharacterId, row.QuestId));
                restored.Dao.Objectives = image.Objectives.ToDictionary(row => new MissionObjectiveKeyData(
                    new MissionKeyData(row.CharacterId, row.QuestId), row.ObjectiveId));
                restored.Dao.Observations = new HashSet<string>(image.Observations, StringComparer.Ordinal);
                restored.Nanos = new HashSet<int>(image.Nanos);
                restored.Location = image.Location;
                return restored;
            }
            finally { File.Delete(path); }
        }

        public IList<CharacterQuestRow> Load(int id) => Dao.TemplateRows.Values.Where(row => row.CharacterId == id)
            .Select(row => new CharacterQuestRow
            {
                CharacterId = id, QuestId = row.QuestId, Source = row.Source, State = row.State,
                Progress = row.Progress, RequiredCount = row.RequiredCount, AssignedAtUtcTicks = row.AssignedAtUtcTicks,
                UpdatedAtUtcTicks = row.UpdatedAtUtcTicks
            }).ToList();

        internal void LoseSuccessorAcknowledgment(string predecessor, string successor)
        {
            Assert.IsFalse(Dao.TemplateRows.ContainsKey(successor));
            Dao.BeforeCommit = working =>
            {
                if (!working.TemplateRows.ContainsKey(successor)) return; // Allow the earn transaction to commit.
                Assert.AreEqual((int)QuestState.Active, Dao.TemplateRows[predecessor].State);
                Assert.IsFalse(Dao.TemplateRows.ContainsKey(successor));
                Assert.AreEqual((int)QuestState.Completed, working.TemplateRows[predecessor].State);
                Assert.AreEqual((int)QuestState.Active, working.TemplateRows[successor].State);
                Dao.BeforeCommit = null;
                Dao.UnknownCommit = true; // Execute publishes its private copy, then throws.
            };
        }

        internal void VerifyCommittedSuccessor(Player player, PlayerQuest parent, string successor, bool lost)
        {
            Assert.AreEqual(lost, Dao.UnknownCommit);
            Assert.AreEqual(lost, player.IsPersistenceQuarantined);
            Assert.AreEqual(lost ? QuestState.Active : QuestState.Completed, parent.State);
            Assert.AreEqual(lost, parent.IsRewardPending);
            Assert.AreEqual(!lost, player.QuestLog!.Quests.ContainsKey(successor));
            var stored = Dao.TemplateRows[parent.QuestId];
            Assert.AreEqual((int)QuestState.Completed, stored.State);
            Assert.AreEqual(stored.RequiredCount, stored.Progress);
            Assert.AreEqual(MissionRewardStatus.Applied, Dao.Rewards.Values.Single(x => x.QuestId == parent.QuestId).Status);
            Assert.AreEqual((int)QuestState.Active, Dao.TemplateRows[successor].State);
            Assert.AreEqual(stored.UpdatedAtUtcTicks, Dao.TemplateRows[successor].AssignedAtUtcTicks);
            Dao.UnknownCommit = false;
        }

        public void Save(CharacterQuestRow row)
        {
            Assert.AreEqual(111, row.CharacterId);
            Assert.AreEqual((int)QuestSource.Template, row.Source);
            Dao.TemplateRows[row.QuestId] = new()
            {
                CharacterId = row.CharacterId, QuestId = row.QuestId, Source = row.Source, State = row.State,
                Progress = row.Progress, RequiredCount = row.RequiredCount, AssignedAtUtcTicks = row.AssignedAtUtcTicks,
                UpdatedAtUtcTicks = row.UpdatedAtUtcTicks
            };
        }

        public void Persist(TradePersistenceBatch batch)
        {
            var row = batch.Characters.Single();
            Assert.AreEqual(111, row.CharacterId);
            Persist(batch.Inserts, batch.Updates, row.CharacterId, row.UploadedNanoIds, row.ActiveNanos, null);
            Dao.Stats[(int)CharacterStat.Cash] = row.Cash;
        }

        public void Persist(InventoryMutationBatch batch)
        {
            Assert.AreEqual(0, batch.Stacks.Count);
            Persist(batch.Inserts, batch.Locations, 111, batch.UploadedNanoIds, null, null);
        }

        public void Persist(IReadOnlyList<ItemInstanceRecord> inserts, IReadOnlyList<ItemLocationUpdate> updates,
            int owner, IReadOnlyList<int> nanos, IReadOnlyList<ActiveNanoRecord>? activeNanos, IReadOnlyList<SkillLockRecord>? skillLocks)
        {
            Assert.AreEqual(111, owner);
            Nanos.UnionWith(nanos);
            foreach (var row in inserts)
                Dao.Items.Add(row.InstanceId, QuestService.ToMissionItem(row));
            foreach (var change in updates)
            {
                var row = Dao.Items[change.InstanceId];
                row.ContainerType = change.ContainerType;
                row.ContainerInstance = change.ContainerInstance;
                row.ContainerPlacement = change.ContainerPlacement;
                row.StackCount = change.StackCount ?? row.StackCount;
            }
        }

        internal ItemInstanceRecord[] Inventory() => Dao.Items.Values.Where(row => row.ContainerType != 0)
            .Select(row => new ItemInstanceRecord
            {
                InstanceId = row.InstanceId, ContainerType = row.ContainerType, ContainerInstance = row.ContainerInstance,
                ContainerPlacement = row.ContainerPlacement, LowId = row.LowId, HighId = row.HighId,
                ItemType = row.ItemType, Quality = row.Quality, StackCount = row.StackCount, Source = (ItemSource)row.Source
            }).ToArray();

        public IReadOnlyList<ItemInstanceRecord> GetCarriedItems(int characterId) => Inventory()
            .Where(row => row.ContainerInstance == characterId && (IdentityType)row.ContainerType is
                IdentityType.Inventory or IdentityType.WeaponPage or IdentityType.ArmorPage or IdentityType.ImplantPage or IdentityType.SocialPage)
            .ToArray();

        public IReadOnlyList<ItemInstanceRecord> GetBankItems(int characterId) => Inventory()
            .Where(row => row.ContainerInstance == characterId && row.ContainerType == (int)IdentityType.BankByRef)
            .ToArray();

        public IReadOnlyList<ItemInstanceRecord> GetContainerItems(int containerInstanceId) => Inventory()
            .Where(row => row.ContainerInstance == containerInstanceId && row.ContainerType == (int)IdentityType.Container)
            .ToArray();

        public int LeaseInstanceIdBlock(int count) => throw new NotSupportedException();
        public ItemInstanceRecord Insert(ItemInstanceRecord item) => throw new NotSupportedException();
        public void UpdateLocation(int instanceId, int containerType, int containerInstance, int containerPlacement)
            => throw new NotSupportedException();
        public void UpdateLocations(IReadOnlyList<ItemLocationUpdate> locations) => throw new NotSupportedException();
        public void PersistNewAndUpdateLocations(IReadOnlyList<ItemInstanceRecord> inserts, IReadOnlyList<ItemLocationUpdate> updates)
            => throw new NotSupportedException();

        public bool SaveOnlineCheckpoint(int id, CharacterRecord? location, IReadOnlyList<StatRecord> stats)
        {
            Assert.AreEqual(111, id);
            if (location != null) Location = location;
            foreach (var stat in stats)
                Dao.Stats[stat.StatId] = stat.StatValue;
            return true;
        }

        public IList<GeneratedQuestRow> LoadGeneratedFor(int id) => [];
        public GeneratedQuestRow? LoadGenerated(string id) => null;
        public void SaveGenerated(GeneratedQuestRow row) => throw new NotSupportedException();
        public bool TryAcceptOfferQuest(int owner, int type, int slot, GeneratedQuestRow generated, CharacterQuestRow row,
            QuestDungeonKeyItemRow key, long now) => throw new NotSupportedException();
        public string? TryAddDuplicateKey(int key, QuestDungeonKeyItemRow copy, int max, long nowUtcTicks) => throw new NotSupportedException();
        public IDictionary<int, string> LoadKeyQuests(IReadOnlyCollection<int> ids) => new Dictionary<int, string>();
        public IList<RetiredDungeonKey> EndQuestKeys(string key) => [];
        public IList<int> RetireUnlinkedKeys(IReadOnlyCollection<int> ids, int key) => [];
        public int RetireDeadKeysForCharacter(int id, int key, IReadOnlyCollection<int> types, int bag) => 0;
        public IList<string> LoadExpiredQuestsWithKeys(long now, int limit) => [];
        public int PurgeEndedGeneratedQuests(long cutoff, int limit) => 0;
        public void CloseCharacterQuests(string key, int state, long now) => throw new NotSupportedException();
        public CharacterRecord? GetById(int id) => throw new NotSupportedException();
        public void SetOnline(int id) => throw new NotSupportedException();
        public void SetOffline(int id) => throw new NotSupportedException();
        public void SaveLocation(CharacterRecord character, int online) => throw new NotSupportedException();
        public void SaveSnapshot(CharacterRecord character, int online, IReadOnlyList<StatRecord> stats) => throw new NotSupportedException();
        public IReadOnlyList<StatRecord> GetForCharacter(int characterId) => throw new NotSupportedException();
        public void UpsertForCharacter(int characterId, IReadOnlyList<StatRecord> stats) => throw new NotSupportedException();
    }

    sealed partial class Journey : IDisposable
    {
        static readonly Lazy<TradeskillCatalog> Recipes = new(() => TradeskillCatalog.Load(
            AORebirth.Core.GameData.GameDataPaths.ResolveRuntimeRoot()));
        readonly Storage db;
        readonly PlayfieldManager transportManager;
        readonly AuthoredQuestTests.ErrorLogger logger = new();
        readonly InventoryFlushService flush;
        readonly CharacterSnapshotService snapshots;
        readonly InventoryActionService inventory;
        readonly KnubotService chat;
        readonly TradeService trades;
        readonly GenericCmdMessageHandler commands;
        readonly QuestService quests;
        readonly InventoryMoveService moves;
        readonly Dictionary<string, Dynel> actors = [];
        internal readonly World Zone;
        internal readonly Player Player;
        internal string LastError => logger.LastError;
        RecordingZoneSession Session => (RecordingZoneSession)Player.Session!;
        long ms;
        int answerPacketOffset;
        NpcCharacter current = null!;

        internal Journey(Storage store, RkDynaPrivateLootIntegrationTests.CountingIds ids, Func<DateTime>? now = null)
        {
            db = store;
            var manager = (PlayfieldManager)RuntimeHelpers.GetUninitializedObject(typeof(PlayfieldManager));
            transportManager = manager;
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(PlayfieldManager).GetField("_sync", fields)!.SetValue(manager, Activator.CreateInstance(typeof(Lock)));
            typeof(PlayfieldManager).GetField("_playersByCharacterId", fields)!.SetValue(manager, new Dictionary<int, Player>());
            flush = new(new Lazy<PlayfieldManager>(() => manager), db, logger);
            snapshots = new(db, db, logger);
            inventory = new(db, flush, ids, logger);
            moves = new(logger, flush, inventory);
            Zone = new World((services, minter) => services
                .AddSingleton(manager)
                .AddSingleton<IInventoryRepository>(db)
                .AddSingleton(s => new QuestCatalog(s.GetRequiredService<IGameData>(), logger, minter))
                .AddSingleton(s => new QuestService(s.GetRequiredService<QuestCatalog>(), db, s.GetRequiredService<IItemBuilder>(),
                    flush, logger, now ?? (() => DateTime.UtcNow), db.Dao, snapshots, new QuestRewardTable(s.GetRequiredService<IGameData>(), minter, logger)))
                .AddSingleton<IMissionObjectiveModule>(s => s.GetRequiredService<QuestService>().MissionObjectives)
                .AddSingleton(s =>
                {
                    var provider = new GameDataContentProvider(s.GetRequiredService<IGameData>().RootPath);
                    MissionContent.RegisterCompatibility(provider);
                    return AuthoredQuestCatalog.Register(provider, Path.Combine(AppContext.BaseDirectory, "Content"),
                        s.GetRequiredService<IItemTemplateCatalog>()).Current.Value;
                })
                .AddSingleton(s => new KnubotCatalog(s.GetRequiredService<IGameData>(), s.GetRequiredService<QuestCatalog>(),
                    s.GetRequiredService<IItemTemplateCatalog>(), logger, s.GetRequiredService<AuthoredQuestCatalog>()))
                .AddSingleton(s => new TradeService(logger, s.GetRequiredService<IGameData>(), s.GetRequiredService<IItemTemplateCatalog>(),
                    minter, ids, flush, db))
                .AddSingleton(s => new QuestPropService(s.GetRequiredService<Playfield>(), s.GetRequiredService<DynelRegistry>(),
                    s.GetRequiredService<ZoneEngine_New.Core.Playfield.Locality.PlayfieldLocality>(), s.GetRequiredService<IItemTemplateCatalog>(),
                    s.GetRequiredService<AuthoredQuestService>()))
                .AddSingleton(s => new AuthoredQuestService(db.Dao, flush, s.GetRequiredService<IItemBuilder>(),
                    s.GetRequiredService<IItemTemplateCatalog>(), ids, s.GetRequiredService<AuthoredQuestCatalog>(), logger))
                .AddSingleton(s => new TradeskillService(Recipes.Value, inventory, s.GetRequiredService<IItemBuilder>(),
                    s.GetRequiredService<IItemTemplateCatalog>(), logger))
                .AddSingleton(moves)
                .AddSingleton(inventory)
                .AddSingleton<IInventoryItemRetirement>(inventory)
                .AddSingleton(flush)
                .AddSingleton(s => new ZoneEngine_New.Core.Pets.PetService(s.GetRequiredService<Playfield>(),
                    s.GetRequiredService<IGameData>(), logger))
                .AddSingleton<ItemUseService>(), native: true, allocator: ids);
            quests = Zone.Service<QuestService>();
            trades = Zone.Service<TradeService>();
            chat = new KnubotService(Zone.Service<KnubotCatalog>(), new(quests, Zone.Minter, flush, trades, inventory), logger, () => ms);
            commands = new(Zone.Service<IInventoryRepository>(), Zone.Service<IItemBuilder>(),
                Zone.Service<AuthoredQuestService>(), missionObjectives: quests.MissionObjectives, tradeskills: Zone.Service<TradeskillService>());
            lock (Zone.Tick)
            {
                Assert.IsTrue(quests.Catalog.TryGet("B18C", out _), logger.LastError);
                Player = Zone.AddPlayer(111, Actor("RELS"));
                Player.Stats.Set(CharacterStat.Level, 1);
                Player.Rebase();
                foreach (var stat in db.Dao.Stats)
                    Player.Stats.Set((CharacterStat)stat.Key, (int)stat.Value, StatDetail.Base);
                Player.Inventory.Apply(new CharacterHydrationResult { Items = db.Inventory() }, 111, Zone.Service<IItemBuilder>());
                Player.UploadedNanoIds.AddRange(db.Nanos);
                quests.Restore(Player);
                Zone.Service<AuthoredQuestService>().Restore(Player);
                var props = Zone.Service<QuestPropService>();
                props.Activate();
                Assert.AreEqual(0, props.Unavailable.Count);
            }
        }

        internal Dynel Actor(string key)
        {
            if (!actors.TryGetValue(key, out var dynel))
                actors[key] = dynel = Zone.Spawn(Zone.Points.First(p => p.HashText == key || p.Key == key)).Single();
            return dynel;
        }

        internal PlayerQuest Active(string key, int count = 0)
        {
            var active = quests.GetLog(Player).Quests.Values.Where(q => q.IsActive).ToArray();
            string detail = key + " active=" + string.Join(",", active.Select(q => q.QuestId)) + " " + logger.LastError;
            Assert.AreEqual(1, active.Length, detail);
            Assert.AreEqual(key, active[0].QuestId, detail);
            Assert.AreEqual(count, active[0].Progress, detail);
            Assert.AreEqual(count, db.Dao.TemplateRows[key].Progress);
            var journal = Session.Sent.OfType<QuestFullUpdateMessage>().Last().Quests.Single();
            Assert.AreEqual(QuestJournal.JournalInstance(key), journal.QuestId.Instance);
            Assert.AreEqual(active[0].Template.Name, journal.LongInfo.Split("<BR>")[0]);
            Assert.AreEqual(1, journal.QuestActions.Length, key);
            Assert.AreEqual(active[0].Template.Reward?.Credits ?? 0, journal.CashReward);
            Assert.AreEqual(active[0].Template.Reward?.Xp ?? 0, journal.ExperienceReward);
            Assert.IsFalse(Player.IsPersistenceQuarantined, detail);
            return active[0];
        }

        internal void Open(string key)
        {
            current = (NpcCharacter)Actor(key);
            Player.Position = current.Position;
            Assert.IsTrue(chat.Catalog.TryResolve(current, out _), key + " " + logger.LastError);
            answerPacketOffset = Session.Sent.Count;
            new KnuBotOpenChatWindowMessageHandler(chat).Handle(new KnuBotOpenChatWindowMessage
                { Identity = Player.Identity, Target = current.Identity }, Session);
            Pump();
        }

        internal void Answer(string fragment)
        {
            var shown = Session.Sent.OfType<KnuBotAnswerListMessage>().Last().DialogOptions;
            int index = Array.FindIndex(shown, r => r.Text.Contains(fragment, StringComparison.OrdinalIgnoreCase));
            Assert.IsTrue(index >= 0, fragment + " " + string.Join(" / ", shown.Select(x => x.Text)) + " " + logger.LastError);
            answerPacketOffset = Session.Sent.Count;
            new KnuBotAnswerMessageHandler(chat).Handle(new KnuBotAnswerMessage
                { Identity = Player.Identity, Target = current.Identity, Answer = index }, Session);
            Pump();
        }

        void Pump()
        {
            for (int i = 0; i < 10; i++)
            {
                ms += 100;
                chat.Tick(Zone.Field);
            }
        }

        internal bool Spoken(string fragment) => Session.Sent.OfType<KnuBotAppendTextMessage>()
            .Any(message => message.Text.Contains(fragment, StringComparison.OrdinalIgnoreCase));

        internal void Close()
        {
            new KnuBotCloseChatWindowMessageHandler(chat).Handle(new KnuBotCloseChatWindowMessage
                { Identity = Player.Identity, Target = current.Identity }, Session);
            Pump();
        }

        internal (int Cash, int Level, int Experience) Payout(int credits, int experience, Action complete,
            bool lost = false)
        {
            int cash = Player.Stats.GetOrZero(CharacterStat.Cash, StatDetail.Base);
            int beforeLevel = Player.Stats.GetOrZero(CharacterStat.Level, StatDetail.Base);
            int beforeXp = Player.Stats.GetOrZero(CharacterStat.XP, StatDetail.Base);
            var xp = DirectXpRewardPlan.CreateQuestReward(Player, experience);
            int rewards = db.Dao.Rewards.Count;
            complete();
            Assert.AreEqual(rewards + 1, db.Dao.Rewards.Count);
            Assert.AreEqual(lost ? cash : cash + credits, Player.Stats.GetOrZero(CharacterStat.Cash, StatDetail.Base));
            Assert.AreEqual((long)cash + credits, db.Dao.Stats[(int)CharacterStat.Cash]);
            Assert.AreEqual(lost ? beforeLevel : xp.LevelAfter, Player.Stats.GetOrZero(CharacterStat.Level, StatDetail.Base));
            Assert.AreEqual(lost ? beforeXp : xp.ExperienceAfter, Player.Stats.GetOrZero(CharacterStat.XP, StatDetail.Base));
            return (cash + credits, xp.LevelAfter, xp.ExperienceAfter);
        }

        internal void OtherPlayerKill(string key)
        {
            var npc = (NpcCharacter)Actor(key);
            Player.Position = npc.Position;
            var other = Zone.AddPlayer(222, npc);
            Assert.IsTrue(npc.ApplyDamage(other, npc.Stats.GetOrZero(CharacterStat.Health), HitType.Normal), key);
            npc.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0);
        }

        internal void Kill(string key, bool credit = true)
        {
            var npc = (NpcCharacter)Actor(key);
            Player.Position = npc.Position;
            var frozen = quests.FreezeWorldKillCredits(npc, [Player], DateTime.UtcNow);
            Assert.AreEqual(credit ? 1 : 0, frozen.Count, key);
            if (credit)
            {
                var currentQuest = quests.GetLog(Player).Quests.Values.Single(q => q.IsActive);
                Assert.AreEqual(currentQuest.QuestId, frozen[0].QuestId);
                Assert.AreEqual(currentQuest.Remaining == 1, frozen[0].Completion);
            }
            Assert.IsTrue(npc.ApplyDamage(Player, npc.Stats.GetOrZero(CharacterStat.Health), HitType.Normal), key);
            npc.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0);
        }

        internal int Held(int id) => Player.Inventory.Inventory.Content.Values.Count(x => x.LowId == id);
        Identity Slot(int id) => new()
        {
            Type = IdentityType.Inventory,
            Instance = Player.Inventory.Inventory.Content.Single(pair => pair.Value.LowId == id).Key
        };

        internal void Use(string key, int? id = null, bool selected = false, bool distant = false)
        {
            UseTarget(Actor(key), id, selected, distant);
        }

        internal void UseTarget(Dynel target, int? id, bool selected = false, bool distant = false, bool inventoryOnly = false)
        {
            if (!distant)
                Player.Position = target.Position;
            if (selected)
                new LookAtMessageHandler().Handle(new LookAtMessage { Identity = Player.Identity, Target = target.Identity }, Session);
            commands.Handle(new GenericCmdMessage
            {
                Identity = Player.Identity, User = Player.Identity,
                Action = id.HasValue && !selected && !inventoryOnly ? GenericCmdAction.UseItemOnItem : GenericCmdAction.Use,
                Target = id == null ? [target.Identity] : selected || inventoryOnly ? [Slot(id.Value)] : [Slot(id.Value), target.Identity]
            }, Player.Session!);
            flush.HardFlush(Player);
        }

        internal void CombineStarterUpgrade(int tool, int component)
        {
            const CharacterStat skill = CharacterStat.ComputerLiteracy;
            const int required = 20;
            int bonus = Player.Stats.GetOrZero(skill, StatDetail.Bonus);
            var main = Player.Inventory.Inventory.Content;
            var source = main[Slot(tool).Instance];
            var target = main[Slot(component).Instance];
            int start = Session.Sent.Count;
            Player.Stats.Set(skill, required - 1 - bonus, StatDetail.Base, dirty: true);
            Assert.AreEqual(required - 1, Player.Stats.GetOrZero(skill));
            Combine(tool, component);
            var refusal = Session.Sent.Skip(start).OfType<FormatFeedbackMessage>().Single();
            Assert.AreEqual(ClientFeedback.FormatText(ClientFeedback.CombineNeedsSkill,
                source.Definition.Name, target.Definition.Name, required, skill.ToString()), refusal.FormattedMessage);
            Assert.AreSame(source, main[Slot(tool).Instance]);
            Assert.AreSame(target, main[Slot(component).Instance]);

            Player.Stats.Set(skill, required - bonus, StatDetail.Base, dirty: true);
            Assert.AreEqual(required, Player.Stats.GetOrZero(skill));
            Combine(tool, component);
        }

        internal void Combine(int tool, int component)
        {
            commands.Handle(new GenericCmdMessage
            {
                Identity = Player.Identity, User = Player.Identity, Action = GenericCmdAction.UseItemOnItem,
                Target = [Slot(tool), Slot(component)]
            }, Session);
        }

        internal void Buy(string vendor, int id) => Buy(Actor(vendor), id);

        internal void Buy(Dynel target, int id)
        {
            var machine = target is NpcCharacter npc ? npc.Shop! : (VendingMachine)target;
            UseTarget(target, null);
            Assert.IsTrue(trades.TryGetSession(Player, out _));
            int index = Array.FindIndex(machine.Stock.Slots.ToArray(), row => row.LowId == id);
            Assert.IsTrue(index >= 0, id.ToString());
            var handler = new TradeMessageHandler();
            foreach (var action in new[] { TradeAction.AddItem, TradeAction.Accept, TradeAction.Accept })
            {
                handler.Handle(new TradeMessage
                {
                    Identity = Player.Identity, Target = machine.ShopIdentity, Action = action,
                    Container = new() { Type = IdentityType.ShopInventory, Instance = index }
                }, Session);
            }
            Assert.AreEqual(1, Held(id), logger.LastError);
        }

        internal StaticDynel Native(int id) => Zone.Registry.Dynels().OfType<StaticDynel>().Single(x => x.Template.Id == id);

        internal void Authored(string code, MissionLifecycleState expected)
        {
            string id = (code.StartsWith("50", StringComparison.Ordinal) ? "Mission:6A50" : "Mission:555B") + code;
            var row = db.Dao.GetMission(new(111, id));
            Assert.AreEqual(expected, row?.State, code + " " + logger.LastError);
            if (expected == MissionLifecycleState.Active)
                Assert.IsTrue(Session.Sent.OfType<QuestFullUpdateMessage>()
                    .SelectMany(message => message.Quests).Any(quest => quest.QuestId.Instance == Convert.ToInt32(id["Mission:".Length..], 16)), code);
            else
                Assert.IsTrue(db.Dao.Objectives.Values.Where(x => x.QuestId == id).All(x => x.Progress == x.RequiredCount), code);
        }

        internal void Trade(int id, bool decline = false) => Trade([id], decline);

        internal void Trade(int[] ids, bool decline = false, int credits = 0)
        {
            Assert.IsTrue(trades.TryGetKnubot(Player, current, out _), logger.LastError);
            foreach (int id in ids)
                new KnuBotTradeMessageHandler(chat).Handle(new KnuBotTradeMessage
                    { Identity = Player.Identity, Target = current.Identity, Action = KnuBotTradeAction.Add, Container = Slot(id) }, Session);
            var handler = new KnuBotFinishTradeMessageHandler(chat);
            var finish = new KnuBotFinishTradeMessage
                { Identity = Player.Identity, Target = current.Identity, Decline = decline ? 1 : 0, Amount = credits };
            handler.Handle(finish, Session);
            handler.Handle(finish, Session);
            Pump();
            Assert.IsFalse(trades.TryGetKnubot(Player, current, out _));
        }

        internal void Profession(int number)
        {
            Player.Stats.Set(CharacterStat.Profession, number, StatDetail.Base, dirty: true);
            Player.Stats.Set(CharacterStat.VisualProfession, number, StatDetail.Base, dirty: true);
        }

        internal void UseInventory(int id)
        {
            UseTarget(Player, id, inventoryOnly: true);
            Zone.Service<ItemUseService>().Tick(30);
            Save();
        }

        internal void Train(CharacterStat stat, uint amount)
        {
            new SkillMessageHandler().Handle(new SkillMessage
            {
                Identity = Player.Identity,
                Skills = [new() { Value1 = stat, Value2 = amount }]
            }, Session);
            int trained = Player.Stats.GetOrZero(stat, StatDetail.Base);
            Assert.IsTrue(trained >= amount, $"{stat} base {trained}, requested {amount}.");
        }

        internal bool WearImplant(int id, int slot)
        {
            new ClientMoveItemToInventoryMessageHandler(moves).Handle(new()
            {
                Identity = Player.Identity, SourceContainer = Slot(id),
                TargetPlacement = Player.Inventory.Implant.Offset + slot - 1
            }, Session);
            moves.Tick(Zone.Field, 60);
            return Player.Inventory.Implant.Content.Values.Any(item => item.LowId == id);
        }

        internal int CollectSiphonedCapsule(string key)
        {
            var enemy = (NpcCharacter)Actor(key);
            Player.Motor.PlaceOnGround(Zone.Field.SnapFeetToFloor(enemy.Position));
            Train(CharacterStat.Dimach, 12);
            new LookAtMessageHandler().Handle(new LookAtMessage { Identity = Player.Identity, Target = enemy.Identity }, Session);
            Player.Stats.Set(CharacterStat.CurrentNano, Math.Max(50, Player.Stats.GetOrZero(CharacterStat.CurrentNano)));
            var handler = new CharacterActionMessageHandler(inventory, new ZoneEngine_New.Core.Teams.TeamService());
            var cast = new CharacterActionMessage
            {
                Identity = Player.Identity, Target = enemy.Identity,
                Action = CharacterActionType.CastNano, Parameter2 = 297342
            };
            handler.Handle(cast, Session);
            NanoRuntime.Tick(Player, DateTime.UtcNow.AddSeconds(2));
            Assert.IsFalse(enemy.CarriedLoot.Any(x => x.LowId is 236635 or 238946));
            int health = enemy.Stats.GetOrZero(CharacterStat.Health);
            Assert.IsFalse(enemy.ApplyDamage(Player, health - Math.Max(1, health / 10), HitType.Normal));
            Assert.IsTrue(enemy.Stats.GetOrZero(CharacterStat.PercentRemainingHealth) is > 0 and < 21);
            Assert.IsTrue(NanoRuntime.TryGetSpell(Player, 297342, out var spiritSiphon));
            Assert.AreEqual(NanoCastRefusal.None, NanoRuntime.PreviewStartCast(Player, spiritSiphon!, enemy, DateTime.UtcNow),
                $"profession {Player.Stats.GetOrZero(CharacterStat.Profession)} expansion {Player.Stats.GetOrZero(CharacterStat.Expansion)}"
                + $" target type {Player.Stats.GetOrZero(CharacterStat.SelectedTargetType)} cost {spiritSiphon!.NanoPointCost}");
            // Against this level-one opponent, ordinary Dimach training removes the RNG from the cast.
            ZoneEngine_New.Core.Helpers.DamageCalculator.ResolveNanoLand(Player, enemy, spiritSiphon!,
                out int attack, out int defense, out int chance);
            Assert.AreEqual(100, chance, $"Dimach-based attack {attack}, defense {defense}.");
            int packetStart = Session.Sent.Count;
            handler.Handle(cast, Session);
            NanoRuntime.Tick(Player, DateTime.UtcNow.AddSeconds(10));
            Assert.IsNull(Player.PendingCast);
            var packets = Session.Sent.Skip(packetStart).ToArray();
            Assert.IsTrue(enemy.CarriedLoot.Any(x => x.LowId is 236635 or 238946),
                $"HP {enemy.Stats.GetOrZero(CharacterStat.PercentRemainingHealth)}, level {enemy.Stats.GetOrZero(CharacterStat.Level)},"
                + $" held {Held(236635)}/{Held(238946)}, marker {enemy.Buffs.Any(x => x.Id == 301114)}, attacks {spiritSiphon!.AttackDelayCentiseconds}, "
                + string.Join(" / ", packets.OfType<CharacterActionMessage>().Select(x => $"{x.Action} {x.Parameter1},{x.Parameter2}"))
                + " feedback: " + string.Join(",", packets.OfType<FeedbackMessage>().Select(x => x.MessageId))
                + " casts: " + string.Join(",", packets.OfType<CastNanoSpellMessage>().Select(x => $"{x.NanoId}:{x.Target}"))
                + " carried: " + string.Join(",", enemy.CarriedLoot.Select(x => x.LowId)));
            // The native siphon can deal the last point of damage itself.
            if (!enemy.IsDead)
                Assert.IsTrue(enemy.ApplyDamage(Player, enemy.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
            enemy.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0);
            var body = Zone.Registry.Dynels().OfType<Corpse>().Single();
            var capsule = body.Loot.EnumerateSlots().Single(x => x.Value.LowId is 236635 or 238946);
            UseTarget(body, null);
            Assert.AreEqual(Player.Identity, body.OpenerIdentity);
            int placement = Enumerable.Range(Player.Inventory.Inventory.Offset, Player.Inventory.Inventory.Capacity)
                .First(s => !Player.Inventory.Inventory.Content.ContainsKey(s));
            new ClientMoveItemToInventoryMessageHandler(moves).Handle(new()
            {
                Identity = Player.Identity, TargetPlacement = placement,
                SourceContainer = new() { Type = IdentityType.Backpack, Instance = (body.InventoryHandle << 16) | capsule.Key }
            }, Session);
            Assert.AreSame(capsule.Value, Player.Inventory.Inventory.Content[placement]);
            return capsule.Value.LowId;
        }

        internal void Loot(Corpse body, int id)
        {
            var drop = body.Loot.EnumerateSlots().SingleOrDefault(x => x.Value.LowId == id);
            Assert.IsNotNull(drop.Value, $"Expected item {id} on the corpse.");
            UseTarget(body, null);
            Assert.AreEqual(Player.Identity, body.OpenerIdentity);
            int placement = Enumerable.Range(Player.Inventory.Inventory.Offset, Player.Inventory.Inventory.Capacity)
                .First(slot => !Player.Inventory.Inventory.Content.ContainsKey(slot));
            new ClientMoveItemToInventoryMessageHandler(moves).Handle(new()
            {
                Identity = Player.Identity, TargetPlacement = placement,
                SourceContainer = new() { Type = IdentityType.Backpack, Instance = (body.InventoryHandle << 16) | drop.Key }
            }, Session);
            Assert.AreSame(drop.Value, Player.Inventory.Inventory.Content[placement]);
        }

        internal void Lose(int id)
        {
            var slot = Slot(id);
            Assert.IsTrue(inventory.TryDelete(Player, slot, Player.Inventory.Inventory.Content[slot.Instance].InstanceId));
            Assert.AreEqual(0, Held(id));
        }

        internal void StartWithCreationLoadout(int profession, RkDynaPrivateLootIntegrationTests.CountingIds ids)
        {
            var data = Zone.Service<IGameData>();
            var creation = NewCharacterStats.Load(Path.Combine(data.RootPath, "NewCharacter.json"));
            foreach (var row in creation.Stats)
                Player.Stats.Set((CharacterStat)row.Stat, row.Value, StatDetail.Base, dirty: true);
            var breed = creation.AbilitiesFor(1)!;
            Player.Stats.Set(CharacterStat.Breed, breed.Breed, StatDetail.Base, dirty: true);
            Player.Stats.Set(CharacterStat.Sex, (int)Gender.Male, StatDetail.Base, dirty: true);
            Player.Stats.Set(CharacterStat.Strength, breed.Strength, StatDetail.Base, dirty: true);
            Player.Stats.Set(CharacterStat.Agility, breed.Agility, StatDetail.Base, dirty: true);
            Player.Stats.Set(CharacterStat.Stamina, breed.Stamina, StatDetail.Base, dirty: true);
            Player.Stats.Set(CharacterStat.Intelligence, breed.Intelligence, StatDetail.Base, dirty: true);
            Player.Stats.Set(CharacterStat.Sense, breed.Sense, StatDetail.Base, dirty: true);
            Player.Stats.Set(CharacterStat.Psychic, breed.Psychic, StatDetail.Base, dirty: true);
            Profession(profession);
            if (profession is 14 or 15)
                Player.Stats.Set(CharacterStat.Expansion, 2, StatDetail.Base, dirty: true);

            var kit = new JsonCharacterStartPackageDao(data.RootPath).TryGetPackage(profession).ResolveForGender((int)Gender.Male);
            foreach (var spec in kit.Items)
            {
                int id = ids.Allocate();
                db.Dao.Items.Add(id, new MissionItemInstanceData
                {
                    InstanceId = id, ContainerType = (int)IdentityType.Inventory, ContainerInstance = Player.Identity.Instance,
                    ContainerPlacement = spec.Placement, LowId = spec.LowId, HighId = spec.HighId,
                    Quality = spec.Quality, StackCount = spec.Count, Source = (byte)ItemSource.Loot
                });
            }
            db.Nanos.UnionWith(kit.UploadedNanos);
            Player.Inventory.Apply(new CharacterHydrationResult { Items = db.Inventory() },
                Player.Identity.Instance, Zone.Service<IItemBuilder>());
            Player.UploadedNanoIds.AddRange(kit.UploadedNanos);
            Player.RebaseStats();

            StartInArrivalHall(creation.StartLocation, ids);
        }

        void StartInArrivalHall(NewCharacterStartLocation start, RkDynaPrivateLootIntegrationTests.CountingIds ids)
        {
            var data = Zone.Service<IGameData>();
            var templates = Zone.Service<IItemTemplateCatalog>();
            using var hall = new World((services, _) => services
                .AddSingleton(transportManager)
                .AddSingleton(s => new ZoneEngine_New.Core.Pets.PetService(s.GetRequiredService<Playfield>(), data, logger)),
                allocator: ids, playfieldId: start.Playfield);
            using var transport = new PlayfieldTransferTests.Fixture(manager: transportManager);
            using var hallGeometry = CreateGeometry(start.Playfield, data, templates, logger);
            using var areteGeometry = CreateGeometry(6553, data, templates, logger);
            hall.Field.WorldAccess.Instance = hallGeometry;
            Zone.Field.WorldAccess.Instance = areteGeometry;
            transport.RegisterWorld(Zone.Field, flush, trades);

            Zone.Service<PlayfieldLocality>().UnregisterDynel(Player);
            Zone.Registry.Unregister(Player.Identity);
            Player.Playfield = hall.Field;
            Player.Motor.PlaceOnGround(new Vector3(start.X, start.Y, start.Z));
            hall.Registry.Register(Player);
            hall.Service<PlayfieldLocality>().RegisterDynel(Player);
            var session = transport.TakeOver(hall.Field, Player, flush, trades);

            transport.Owner(hall.Field, () =>
            {
                var npc = (NpcCharacter)hall.Spawn(hall.Points.Single(x => x.HashText == "NEOB")).Single();
                Player.Motor.PlaceOnGround(hall.Field.SnapFeetToFloor(npc.Position));
                new KnuBotOpenChatWindowMessageHandler(chat).Handle(new KnuBotOpenChatWindowMessage
                    { Identity = Player.Identity, Target = npc.Identity }, session);
                TickHall();
                var options = transport.Packets(session).Select(packet => new ZoneMessageCodec().Deserialize(packet)?.Body)
                    .OfType<KnuBotAnswerListMessage>().Last().DialogOptions;
                int index = Array.FindIndex(options, answer => answer.Text.Contains("Arete Landing", StringComparison.Ordinal));
                Assert.IsTrue(index >= 0);
                new KnuBotAnswerMessageHandler(chat).Handle(new KnuBotAnswerMessage
                    { Identity = Player.Identity, Target = npc.Identity, Answer = index }, session);
                TickHall();
            });
            Assert.IsTrue(session.IsTransferring, logger.LastError);
            transport.Drain(hall.Field);
            transport.Drain(Zone.Field);
            Assert.AreSame(Zone.Field, Player.Playfield);
            Assert.AreEqual(3609.1, Player.Position.x, .02);
            Assert.AreEqual(786.8, Player.Position.z, .02);
            var reconnected = transport.Reconnect(Zone.Field, Player);
            reconnected.UnbindPlayer();
            Player.EnterOnline(new RecordingZoneSession { State = SessionState.InPlay });
            hall.Field.WorldAccess.Instance = null;
            Zone.Field.WorldAccess.Instance = null;

            void TickHall()
            {
                for (int i = 0; i < 10; i++)
                {
                    ms += 100;
                    chat.Tick(hall.Field);
                }
            }
        }

        internal void CompleteStoryDeparture(bool exerciseFailures)
        {
            Open("LRTH");
            Answer("look for Lolly");
            Close();
            Authored("EA03", MissionLifecycleState.Completed);
            Authored("EA04", MissionLifecycleState.Active);
            Assert.AreEqual(1, Held(297366));
            Buy("LRTH", 297370);
            Open("REPT");
            Answer("offer a cookie");
            if (exerciseFailures)
            {
                Trade(297370, decline: true);
                Close();
                Assert.AreEqual(1, Held(297370));
                Open("REPT");
                Answer("offer a cookie");
                Trade(297370);
                Close();
                Authored("EA04", MissionLifecycleState.Active);
                Open("REPT");
                Answer("offer a cookie");
            }
            Trade([297366, 297370]);
            Close();
            Assert.AreEqual(0, Held(297366));
            Assert.AreEqual(0, Held(297370));
            Assert.AreEqual(1, Held(297367));
            Authored("EA04", MissionLifecycleState.Completed);
            Authored("EA05", MissionLifecycleState.Active);

            Open("LRTH");
            Answer("brought Lolly");
            Trade([297367, 296576]);
            Close();
            Assert.AreEqual(0, Held(297367));
            Assert.AreEqual(0, Held(296576));
            Assert.AreEqual(1, Held(296578));
            Authored("EA05", MissionLifecycleState.Completed);
            Authored("EA06", MissionLifecycleState.Active);

            Open("VUHO");
            Answer("identification card");
            Trade(296578);
            Close();
            Assert.AreEqual(0, Held(296578));
            Authored("EA06", MissionLifecycleState.Completed);
            Assert.IsTrue(MissionBits.Has(Player.Stats, 430));
            Save();
        }

        internal void Depart(bool exerciseFailures)
        {
            var data = Zone.Service<IGameData>();
            var gate = Native(302601);
            var terminal = Native(297303);
            var getNano = () => Player.Buffs.Any(buff => buff.Id == 295602);
            Assert.IsFalse(getNano());
            bool authorized = MissionBits.Has(Player.Stats, 430);
            var source = Zone.Field;
            // Each isolated journey uses identity 111. Its independent fixture must not inherit
            // the process-wide anti-bounce history from a different character journey.
            var grace = typeof(PlayfieldWorldSimulation).GetNestedType("ZoneGrace", BindingFlags.NonPublic)!;
            var history = (System.Collections.IDictionary)grace.GetField("State", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            var graceGate = grace.GetField("Sync", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            lock (graceGate)
                history.Remove(Player.Identity.Instance);
            using var handoff = new PlayfieldTransferTests.Fixture(manager: transportManager);
            var icc = handoff.World(655, Zone.Service<IItemTemplateCatalog>(), Zone.Service<IItemBuilder>(),
                authoredData: data, configure: services => services.AddSingleton<IInventoryRepository>(db));
            using var sourceWorld = CreateGeometry(6553, data, Zone.Service<IItemTemplateCatalog>(), logger);
            using var iccWorld = CreateGeometry(655, data, Zone.Service<IItemTemplateCatalog>(), logger);
            source.WorldAccess.Instance = sourceWorld;
            // Show the real destination's rejection before making collision available, to force a retry.
            icc.WorldAccess.Instance = exerciseFailures ? null : iccWorld;
            var session = handoff.TakeOver(source, Player, flush, trades);

            // Without the native nano, proximity to the gate must not start a transfer even with authorization.
            ApproachGate();
            Assert.IsFalse(session.IsTransferring);
            UseTarget(terminal, null);
            Zone.Service<ItemUseService>().Tick(30);
            Assert.AreEqual(authorized, getNano(), logger.LastError);
            if (!authorized)
            {
                ApproachGate();
                Assert.IsFalse(session.IsTransferring);
                source.WorldAccess.Instance = null;
                return;
            }
            Assert.AreEqual(16384, Player.Stats.GetOrZero(CharacterStat.MissionBits14) & 16384);
            // A local terminal teleport holds off walk-in triggers for half a second.
            Thread.Sleep(600);

            if (exerciseFailures)
            {
                ApproachGate();
                Assert.IsFalse(session.IsTransferring);
                Assert.AreSame(source, Player.Playfield);
                Assert.IsTrue(MissionBits.Has(Player.Stats, 430));
                icc.WorldAccess.Instance = iccWorld;
                Thread.Sleep(600);
            }
            ApproachGate();
            Assert.IsTrue(session.IsTransferring, logger.LastError);
            handoff.Drain(source);
            handoff.Drain(icc);
            Assert.AreSame(icc, Player.Playfield);
            var transfer = handoff.Packets(session).Select(packet => new ZoneMessageCodec().Deserialize(packet)?.Body)
                .OfType<N3TeleportMessage>().Single(message => message.ChangePlayfield.Instance == 655);
            Assert.AreEqual(655, transfer.ChangePlayfield.Instance);
            Assert.AreEqual(3337d, Player.Position.x, .01);
            Assert.AreEqual(866d, Player.Position.z, .01);
            Assert.IsTrue(Player.Position.y is > 32 and < 42, $"ICC surface {Player.Position.y}.");
            NanoRuntime.Tick(Player, DateTime.UtcNow.AddSeconds(6));
            Assert.IsFalse(getNano(), "The terminal's temporary clearance must expire.");
            Assert.AreEqual(0, Player.Stats.GetOrZero(CharacterStat.ExternalPlayfieldInstance));
            Assert.AreEqual(0, Player.Stats.GetOrZero(CharacterStat.ExternalDoorInstance));
            Assert.AreEqual(655, Player.ResolveSavePointDestination(icc).Playfield);
            Assert.IsTrue(MissionBits.Has(Player.Stats, 430));
            var reconnect = handoff.Reconnect(icc, Player);
            Assert.AreEqual(SessionState.InPlay, reconnect.State);
            Save();
            icc.WorldAccess.Instance = null;
            source.WorldAccess.Instance = null;

            void ApproachGate()
            {
                Player.Motor.PlaceOnGround(source.SnapFeetToFloor(new Vector3(gate.Position.x + 4, gate.Position.y, gate.Position.z)));
                sourceWorld.TickSoftTriggers(source, 0);
                Player.Motor.PlaceOnGround(source.SnapFeetToFloor(gate.Position));
                sourceWorld.TickSoftTriggers(source, 0);
            }
        }

        static PlayfieldWorldSimulation CreateGeometry(int playfield, IGameData data, IItemTemplateCatalog templates,
            ZoneEngine_New.Core.Logging.IZoneLogger logger)
            => PlayfieldWorldSimulation.Create(playfield, data.GetPlayfieldGeometry(playfield),
                data.GetPlayfieldMetaData(playfield), DestinationsCatalog.Instance, data, logger, templates);

        internal void Save()
        {
            flush.HardFlush(Player);
            snapshots.CommitOnline(Player);
        }

        public void Dispose()
        {
            chat.Shutdown(Zone.Field);
            flush.Dispose();
            snapshots.Dispose();
            Zone.Dispose();
        }
    }

    [TestMethod]
    public void ShippingManifestTerminalPublishesOncePerVisitAndOffersOnlyEligibleDialogue()
    {
        using var journey = new Journey(new Storage(), new RkDynaPrivateLootIntegrationTests.CountingIds());
        lock (journey.Zone.Tick)
        {
            var placement = journey.Zone.Points.Single(point => point.HashText == "SPMF");
            Assert.IsTrue(journey.Zone.Due(placement, DateTime.UtcNow));
            var terminal = (NpcCharacter)journey.Actor("SPMF");
            Assert.AreEqual(279184, terminal.Stats.GetOrZero(CharacterStat.MonsterData));
            Assert.AreEqual(3551.007, terminal.Position.x, .1);
            Assert.AreEqual(832.8596, terminal.Position.z, .1);
            var locality = journey.Zone.Service<PlayfieldLocality>();
            Player player = journey.Player;
            for (int visit = 0; visit < 3; visit++)
            {
                locality.UnregisterDynel(player);
                if (visit == 2)
                {
                    player.Session!.UnbindPlayer();
                    player.EnterOnline(new RecordingZoneSession { State = SessionState.InPlay });
                }
                player.Position = terminal.Position;
                var session = (RecordingZoneSession)player.Session!;
                session.Sent.Clear();
                locality.RegisterDynel(player);
                locality.ActivatePlayerVisibility(player);
                locality.ActivatePlayerVisibility(player);
                Assert.IsTrue(locality.IsVisibleTo(terminal, player));
                var appearance = session.Sent.OfType<SimpleCharFullUpdateMessage>()
                    .Single(packet => packet.Identity == terminal.Identity);
                Assert.AreEqual("Shipping Manifest Terminal", appearance.Name);
                Assert.IsTrue(session.Sent.OfType<StatMessage>().Any(packet =>
                    packet.Identity == terminal.Identity && packet.Stats.Any(pair =>
                        pair.Value1 == CharacterStat.HasKnubotData && pair.Value2 == 1)));
                journey.Open("SPMF");
                Assert.IsTrue(journey.Spoken("Manifest access is restricted"));
                journey.Close();
            }
        }
    }

    [TestMethod]
    public void DockerPowerSupplyCanBeLootedAndUsedForTheStarterUpgrade()
    {
        const int powerSupply = 248307;
        const int factory = 248306;
        const int adaptedPowerSupply = 248308;
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        int factoryInstance = ids.Allocate();
        db.Dao.Items.Add(factoryInstance, new MissionItemInstanceData
        {
            InstanceId = factoryInstance, ContainerType = (int)IdentityType.Inventory, ContainerInstance = 111,
            ContainerPlacement = 64, LowId = factory, HighId = factory, Quality = 1, StackCount = 1
        });
        using var j = new Journey(db, ids);
        var docker = (NpcCharacter)j.Actor("32DO");
        Assert.AreEqual(3, docker.Stats.GetOrZero(CharacterStat.Level));
        Assert.AreEqual(0, j.Held(powerSupply));
        j.Player.Position = docker.Position;
        Assert.IsTrue(docker.ApplyDamage(j.Player, docker.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
        // The zero roll makes both independent 50% checks pass.
        Corpse body = j.Zone.Service<SpawnService>().SpawnCorpse(docker, new FirstLootRoll());
        Assert.IsTrue(body.Loot.EnumerateSlots().Any(slot => slot.Value.LowId == 248318));
        j.Loot(body, powerSupply);
        Assert.AreEqual(1, j.Held(powerSupply));
        Assert.AreEqual(1, db.Inventory().Count(row => row.LowId == powerSupply && row.Quality == 1));

        Assert.AreEqual(1, j.Held(factory));
        j.CombineStarterUpgrade(factory, powerSupply);
        Assert.AreEqual(0, j.Held(factory));
        Assert.AreEqual(0, j.Held(powerSupply));
        Assert.AreEqual(1, j.Held(adaptedPowerSupply));
        Assert.AreEqual(1, db.Inventory().Count(row => row.LowId == adaptedPowerSupply && row.Quality == 1));
    }

    sealed class FirstLootRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }

    [TestMethod]
    public void AlexQuestionsDoNotAssignOrAdvanceAMission()
    {
        var db = new Storage();
        using var j = new Journey(db, new RkDynaPrivateLootIntegrationTests.CountingIds());
        lock (j.Zone.Tick)
        {
            string[] options = ["What do you do", "Have you been", "What goes on", "Who is in charge"];
            foreach (string via in new[] { "hub", "robots", "idea", "charge" })
            foreach (string answer in via == "charge" ? options.Take(3) : options)
            {
                j.Open("ALGI");
                j.Answer("questions");
                if (via == "robots")
                {
                    j.Answer("Who are you");
                    j.Answer("too many robots");
                }
                if (via == "idea")
                {
                    j.Answer("What do you do");
                    j.Answer("these workers");
                    j.Answer("a good thing");
                    j.Answer("an idea");
                }
                if (via == "charge")
                    j.Answer("Who is in charge");
                j.Answer(answer);
                j.Close();
                Assert.AreEqual(0, db.Dao.TemplateRows.Count);
                Assert.AreEqual(0, db.Dao.Items.Count);
            }
        }
    }

    [TestMethod]
    [DataRow(1, 248265)]
    [DataRow(2, 248262)]
    [DataRow(3, 248260)]
    [DataRow(4, 248261)]
    [DataRow(5, 248256)]
    [DataRow(6, 248255)]
    [DataRow(7, 248266)]
    [DataRow(8, 248257)]
    [DataRow(9, 248259)]
    [DataRow(10, 248258)]
    [DataRow(11, 248264)]
    [DataRow(12, 248263)]
    [DataRow(14, 300892)]
    [DataRow(15, 300893)]
    public void ProfessionPackagesUseTheirOwnRequirementsAndDurableRewards(int profession, int container)
    {
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        int[] expected;
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            var data = j.Zone.Service<IGameData>();
            var metadata = j.Zone.Service<IItemTemplateCatalog>();
            var packages = new JsonCharacterStartPackageDao(data.RootPath).LoadCatalog().Packages;
            Assert.AreEqual(14, packages.Count);
            var kit = packages.Single(package => package.ProfessionId == profession);
            Assert.IsTrue(kit.Items.Count > 0);
            var variants = Enum.GetValues<Gender>().Where(gender => gender != Gender.None)
                .Select(gender => kit.ResolveForGender((int)gender)).Prepend(kit);
            foreach (var variant in variants)
            foreach (var item in variant.Items)
            {
                Assert.IsTrue(metadata.TryGet(item.LowId, out _), item.LowId.ToString());
                Assert.IsTrue(metadata.TryGet(item.HighId, out _), item.HighId.ToString());
            }
            foreach (int nano in kit.UploadedNanos)
                Assert.IsTrue(metadata.TryGet(nano, out _), nano.ToString());

            var action = j.Zone.Service<AuthoredQuestCatalog>().Content.Actions.Values.Single(x => x.DirectItemUse && x.ItemIds.Contains(container));
            expected = action.Grants.Select(x => x.ItemId).ToArray();
            Assert.IsTrue(expected.Length >= 3);
            foreach (var crystal in action.Grants.Where(g => g.SkipIfNanoKnown.HasValue))
            {
                var spell = metadata.Require(crystal.ItemId).SpellList[EventType.OnUse];
                Assert.IsTrue(spell.Any(x => x.FunctionType == (int)FunctionType.UploadNano
                    && x.TryReadInt(0, out int uploaded) && uploaded == crystal.SkipIfNanoKnown), crystal.ItemId.ToString());
            }
            j.Player.Stats.Set(CharacterStat.Cash, 10000, StatDetail.Base, dirty: true);
            j.Buy("ONRP", container);
            j.Profession(profession == 1 ? 2 : 1);
            j.UseInventory(container);
            Assert.AreEqual(1, j.Held(container));

            j.Profession(profession);
            j.UseInventory(container);
            Assert.AreEqual(0, j.Held(container));
            foreach (int item in expected) Assert.AreEqual(1, j.Held(item), item.ToString());
            j.Save();
        }

        db = db.Restart();
        using var restored = new Journey(db, ids);
        lock (restored.Zone.Tick)
        {
            Assert.AreEqual(0, restored.Held(container));
            foreach (int item in expected) Assert.AreEqual(1, restored.Held(item), item.ToString());
        }
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(4)]
    [DataRow(5)]
    [DataRow(6)]
    [DataRow(7)]
    [DataRow(8)]
    [DataRow(9)]
    [DataRow(10)]
    [DataRow(11)]
    [DataRow(12)]
    [DataRow(13)]
    [DataRow(14)]
    public void FromCharacterCreationThroughIccArrival(int fire)
        => VerifyIccArrival(fire, historicalGap: false);

    [TestMethod]
    public void IccArrivalRecoversHistoricalMissingAssignmentWithoutPayingAgain()
        => VerifyIccArrival(8, historicalGap: true);

    static void VerifyIccArrival(int fire, bool historicalGap)
    {
        (int Cash, int Level, int Experience) payout;
        int profession = new[] { 1, 15, 14, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 15 }[fire];
        bool shade = profession == 15;
        bool loseTools = fire == 1;
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        string[] cleaners;
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.StartWithCreationLoadout(profession, ids);
            Assert.AreEqual(0, db.Dao.TemplateRows.Count);
            j.Open("MUSN");
            j.Close();
            j.Use("CABX");
            Assert.AreEqual(0, db.Dao.TemplateRows.Count);
            j.Open("RELS");
            j.Answer("secrets");
            if (fire % 2 == 0)
            {
                j.Answer("Who said");
                j.Answer("to the point");
            }
            else
                j.Answer("Tell me who");
            j.Answer("I'll do it");
            j.Close();
            j.Active("B18C");
            j.Open("RELS");
            j.Close();
            var pool = j.Zone.Points.Where(p => p.HashText == "MLCE").Select(p => p.Key!).ToArray();
            Assert.AreEqual(8, pool.Length);
            cleaners = pool.Skip(fire % pool.Length).Concat(pool).Take(5).ToArray();
            j.OtherPlayerKill(pool.Except(cleaners).First());
            j.Kill("JUCO", credit: false);
            j.Active("B18C");
            j.Kill(cleaners[0]);
            j.Active("B18C", 1);
            j.Kill(cleaners[1]);
            j.Active("B18C", 2);
            j.Player.OnDeath();
            Assert.IsTrue(j.Player.IsDead);
            j.Active("B18C", 2);
            j.Player.Revive();
            j.Save();
        }

        db = db.Restart();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Active("B18C", 2);
            for (int i = 2; i < 5; i++)
            {
                j.Active("B18C", i);
                j.Kill(cleaners[i]);
            }
            j.Active("B18D");
            j.Player.Position = j.Actor("MUSN").Position;
            j.Use("CABX", distant: true);
            j.Active("B18D");
            j.Use("CABX");
            j.Active("B18E");
            j.Use("CABX");
            j.Active("B18E");
            j.Open("RELS");
            j.Payout(1040, 1281, () => j.Answer("done what you asked"));
            j.Answer("I can see why");
            j.Close();
            j.Active("B18F");
            j.Open("RELS");
            j.Close();
            j.Active("B18F");
            j.Open("MUSN");
            j.Answer("Who are you");
            j.Answer("Where am I");
            j.Answer("About that fire");
            j.Answer("Actually");
            j.Answer("let me guess");
            j.Close();
            j.Active("B194");
            if (loseTools)
            {
                j.Save();
                j.Lose(296780);
                j.Open("MUSN");
                j.Answer("lost");
                j.Close();
                j.Save();
            }
            Assert.AreEqual(1, j.Held(296780));
            j.Use("CABX", 296780);
            j.Active("B194");
            var fires = j.Zone.Points.Where(p => p.HashText == "FOJN").OrderBy(p => p.Key, StringComparer.Ordinal).ToArray();
            Assert.AreEqual(9, fires.Length);
            j.Use(fires[fire % fires.Length].Key!, 296780);
            j.Active("B196");
            j.Open("MUSN");
            j.Answer("Thanks.");
            j.Trade(296780, decline: true);
            j.Close();
            j.Active("B196");
            Assert.AreEqual(1, j.Held(296780));
            j.Open("MUSN");
            j.Answer("Thanks.");
            j.Payout(1080, 1281, () => j.Trade(296780));
            j.Answer("Thanks again");
            j.Close();
            j.Active("B197");
            Assert.AreEqual(0, j.Held(296780));
            Assert.AreEqual(1, j.Held(296569));
            j.Open("FLNV");
            j.Answer("Hi Flint");
            j.Answer("hardware");
            j.Answer("What is a");
            j.Answer("What does this");
            j.Close();
            var points = j.Active("B19B").Template.Objective.SpawnPoints!;
            j.Kill("VUFL", credit: false);
            j.Kill(j.Zone.Points.First(p => p.HashText == "JUCO" && !points.Contains(p.Key!)).Key!, credit: false);
            j.Active("B19B");
            // July deaths earning 6..0 remaining. Both Garbage Fleas were excluded.
            int progress = 0;
            var killed = new HashSet<string>();
            foreach (string kind in new[] { "JUCO", "JUCO", "JNME", "JNME", "PRC2", "JUCO", "JUCO" })
            {
                j.Active("B19B", progress++);
                string[] family = points.Where(key => key.StartsWith(kind + "@", StringComparison.Ordinal)).ToArray();
                j.Kill(family.Skip(fire % family.Length).Concat(family).First(killed.Add));
            }
            j.Active("B19C");
            Assert.AreEqual(1, j.Held(156020));
            j.Save();
        }

        db = db.Restart();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Active("B19C");
            if (loseTools)
            {
                j.Lose(156020);
                j.Open("ALGI");
                j.Answer("replacement");
                j.Close();
                j.Open("FLNV");
                j.Answer("I lost the Bio");
                j.Close();
                Assert.AreEqual(1, j.Held(156020));
            }
            else
            {
                j.Open("ALGI");
                j.Answer("bring you this");
                j.Trade(296569);
                j.Close();
                j.Active("B19C");
                Assert.AreEqual(1, j.Held(296569));
            }
            j.Open("ALGI");
            j.Answer("bring you this");
            j.Payout(1120, 2229, () => j.Trade(156020));
            j.Answer("get it done");
            j.Close();
            j.Active("B19D");
            Assert.AreEqual(0, j.Held(156020));
            Assert.AreEqual(1, j.Held(296570));
            Assert.AreEqual(1, j.Held(295800));
            if (loseTools)
            {
                j.Save();
                j.Lose(295800);
                j.Open("ALGI");
                j.Answer("lost the monitor");
                j.Close();
                Assert.AreEqual(1, j.Held(295800));
            }
            j.Use("ALGI", 295800, selected: true);
            j.Active("B19D");
            j.Use("SRDO", 295800, selected: true);
            j.Active("B19E");
            if (loseTools)
            {
                j.Lose(295801);
                j.Open("ALGI");
                j.Answer("lost the recording");
                j.Close();
                j.Save();
            }
            Assert.AreEqual(1, j.Held(295801));
            j.Use("FOJN", 295801);
            j.Active("B19E");
            j.Use("PRHO", 295801);
            j.Active("B19F");
            if (fire == 2)
            {
                j.Save();
                j.Lose(295800);
                j.Open("ICIM");
                j.Answer("lost the monitor");
                j.Close();
                j.Open("ALGI");
                j.Answer("lost the monitor");
                j.Close();
            }
            Assert.AreEqual(0, j.Held(295801));
            Assert.AreEqual(1, j.Held(295800));
            j.Open("ICIM");
            if (fire is >= 1 and <= 4)
            {
                j.Answer("My name is");
                if (fire is 2 or 3)
                    j.Answer("What do you do");
                if (fire is 3 or 4)
                    j.Answer("What locations");
            }
            j.Answer("Alex Gibbs");
            j.Payout(1160, 2569, () => j.Trade(295800));
            j.Answer("take care");
            j.Close();
            j.Active("B1A0");
            Assert.AreEqual(0, j.Held(295800));
            j.Kill("JUCO", credit: false);
            j.Active("B1A0");
            if (fire == 5)
            {
                var boss = (NpcCharacter)j.Actor("UNAF");
                j.Player.Position = boss.Position;
                var bossBrain = boss.Brain!;
                bossBrain.TickReinforcement(5);
                Assert.IsFalse(j.Zone.Registry.Dynels().OfType<NpcCharacter>().Any(IsReinforcement));
                int health = boss.Stats.GetOrZero(CharacterStat.Health);
                int damage = health / 4;
                Assert.IsFalse(boss.ApplyDamage(j.Player, damage, HitType.Normal), "This hit should not kill the boss.");
                Assert.AreEqual(health - damage, boss.Stats.GetOrZero(CharacterStat.Health));
                boss.StartFighting(j.Player.Identity, 0);
                bossBrain.TickReinforcement(2.75);
                Assert.IsFalse(j.Zone.Registry.Dynels().OfType<NpcCharacter>().Any(IsReinforcement));
                bossBrain.TickReinforcement(0.25);
                var support = j.Zone.Registry.Dynels().OfType<NpcCharacter>().Single(IsReinforcement);
                Assert.AreEqual(5, support.Stats.GetOrZero(CharacterStat.Level));
                bossBrain.TickReinforcement(6);
                Assert.AreSame(support, j.Zone.Registry.Dynels().OfType<NpcCharacter>().Single(IsReinforcement));
                boss.Brain.ResetEncounterAbilities();
                Assert.IsFalse(j.Zone.Registry.TryGet(support.Identity, out _));
                bossBrain.TickReinforcement(3);
                var next = j.Zone.Registry.Dynels().OfType<NpcCharacter>().Single(IsReinforcement);
                j.Kill("UNAF");
                j.Zone.Service<SpawnService>().TickObjectiveEncounters(0.25);
                Assert.IsFalse(j.Zone.Registry.TryGet(next.Identity, out _));

                static bool IsReinforcement(NpcCharacter npc)
                    => npc.SpawnSource == SpawnSource.Summoned && npc.SpawnHash == "ALJA";
            }
            else
                j.Kill("UNAF");
            var parent = j.Active("4365");
            j.Open("ALGI");
            bool interrupt = fire == 8 && !historicalGap;
            if (interrupt) db.LoseSuccessorAcknowledgment("4365", "4366");
            payout = j.Payout(1200, 2569, () => j.Answer("don't think"), interrupt);
            db.VerifyCommittedSuccessor(j.Player, parent, "4366", interrupt);
            if (!interrupt)
            {
                j.Close();
                j.Active("4366");
                j.Open("ALGI");
                j.Close();
                j.Save();
            }
        }

        db = historicalGap ? db.RestartWithHistoricalGap("4366") : db.Restart();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Active("4366");
            Assert.AreEqual(payout.Cash, j.Player.Stats.GetOrZero(CharacterStat.Cash, StatDetail.Base));
            Assert.AreEqual(payout.Level, j.Player.Stats.GetOrZero(CharacterStat.Level, StatDetail.Base));
            Assert.AreEqual(payout.Experience, j.Player.Stats.GetOrZero(CharacterStat.XP, StatDetail.Base));
            Assert.AreEqual(15, db.Dao.TemplateRows.Count);
            Assert.AreEqual(14, db.Dao.TemplateRows.Values.Count(x => x.State == (int)QuestState.Completed && x.Progress == x.RequiredCount));
            Assert.AreEqual(14, db.Dao.Rewards.Count);
            Assert.IsTrue(db.Dao.Rewards.Values.All(x => x.Status == MissionRewardStatus.Applied));
            foreach (int id in new[] { 296569, 296570, 296571, 287041 })
                Assert.AreEqual(1, j.Held(id), id.ToString());
            Assert.AreEqual(25, db.Inventory().Single(x => x.LowId == 287041).Quality);
            Assert.IsTrue(j.Player.Stats.GetOrZero(CharacterStat.Cash) >= 5600);
            Assert.IsTrue(j.Player.Stats.GetOrZero(CharacterStat.Level) > 1 || j.Player.Stats.GetOrZero(CharacterStat.XP) > 0);
            j.Open("SAGE");
            j.Close();
            j.Open("SPMF");
            j.Close();
            j.Open("VRTR");
            j.Close();
            j.UseTarget(j.Native(295620), null);
            Assert.AreEqual(0, db.Dao.Missions.Count);
            Assert.AreEqual(0, j.Held(295618));
            if (fire == 0)
            {
                j.Buy("ICTE", 295999);
                j.UseTarget(j.Actor("SAGO"), 295999, inventoryOnly: true);
                Assert.AreEqual(1, j.Held(95577));
                j.UseTarget(j.Native(295604), 95577);
                Assert.AreEqual(0, j.Held(248306));
                Assert.AreEqual(0, db.Dao.Missions.Count);
            }

            j.Open("SAGO");
            j.Answer("retrieve the factory");
            j.Close();
            j.Authored("D124", MissionLifecycleState.Active);
            Assert.AreEqual((int)QuestState.Completed, db.Dao.TemplateRows["4366"].State);
            j.Buy("ICTE", 295999);
            j.UseTarget(j.Actor("SAGO"), 295999, inventoryOnly: true);
            j.Authored("D124", MissionLifecycleState.Completed);
            j.Authored("E9C5", MissionLifecycleState.Active);
            j.UseTarget(j.Native(295604), 95577);
            j.UseTarget(j.Native(295604), 95577);
            j.Authored("E9C5", MissionLifecycleState.Completed);
            j.Authored("E9F2", MissionLifecycleState.Active);
            Assert.AreEqual(1, j.Held(248306));
            if (fire == 1)
            {
                j.Lose(248306);
                j.UseTarget(j.Native(295604), 95577);
                Assert.AreEqual(1, j.Held(248306));
            }
            j.Open("SAGO");
            j.Answer("brought the factory");
            j.Trade(248306, decline: true);
            j.Close();
            j.Authored("E9F2", MissionLifecycleState.Active);
            Assert.AreEqual(1, j.Held(248306));
            j.Save();
        }

        db = db.Restart();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Authored("E9F2", MissionLifecycleState.Active);
            int cash = j.Player.Stats.GetOrZero(CharacterStat.Cash);
            int xp = j.Player.Stats.GetOrZero(CharacterStat.XP);
            j.Open("SAGO");
            j.Answer("brought the factory");
            j.Trade(248306);
            j.Close();
            j.Authored("E9F2", MissionLifecycleState.Completed);
            j.Authored("E9F3", MissionLifecycleState.Active);
            Assert.AreEqual(cash + 1240, j.Player.Stats.GetOrZero(CharacterStat.Cash));
            Assert.AreEqual(xp + 2596, j.Player.Stats.GetOrZero(CharacterStat.XP));
            Assert.AreEqual(0, j.Held(248306));
            Assert.AreEqual(1, j.Held(296572));
            j.Open("SAGE");
            j.Answer("missing armor");
            j.Close();
            j.Authored("E9F3", MissionLifecycleState.Completed);
            j.Authored("E9F5", MissionLifecycleState.Active);
            j.UseTarget(j.Native(295620), null);
            j.UseTarget(j.Native(295620), null);
            var flea = j.Zone.Registry.Dynels().OfType<NpcCharacter>()
                .Single(npc => npc.SpawnSource == SpawnSource.Summoned && npc.SpawnHash == "VUFL");
            Assert.AreEqual(5, flea.Stats.GetOrZero(CharacterStat.Level));
            var spawns = j.Zone.Service<SpawnService>();
            spawns.TickObjectiveEncounters(179);
            Assert.IsTrue(j.Zone.Registry.TryGet(flea.Identity, out _));
            spawns.TickObjectiveEncounters(1);
            Assert.IsFalse(j.Zone.Registry.TryGet(flea.Identity, out _));
            j.Authored("E9F5", MissionLifecycleState.Completed);
            j.Authored("E9F6", MissionLifecycleState.Active);
            Assert.AreEqual(1, j.Held(295618));
            j.Player.OnDeath();
            j.Player.Revive();
            j.Save();
        }

        db = db.Restart();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Authored("E9F6", MissionLifecycleState.Active);
            int cash = j.Player.Stats.GetOrZero(CharacterStat.Cash);
            int xp = j.Player.Stats.GetOrZero(CharacterStat.XP);
            j.Open("SAGE");
            j.Answer("recovered the armor");
            j.Trade(295618);
            j.Close();
            j.Authored("E9F6", MissionLifecycleState.Completed);
            j.Authored("E9F7", MissionLifecycleState.Active);
            Assert.AreEqual(cash + 1280, j.Player.Stats.GetOrZero(CharacterStat.Cash));
            Assert.AreEqual(xp + 2229, j.Player.Stats.GetOrZero(CharacterStat.XP));
            Assert.AreEqual(0, j.Held(295618));
            Assert.AreEqual(1, j.Held(296574));
            j.Open("VRTR");
            j.Answer("work on the library");
            j.Close();
            j.Authored("E9F7", MissionLifecycleState.Completed);
            j.Authored("E9F8", MissionLifecycleState.Active);
            Assert.AreEqual(1, j.Held(248377));
            j.Open("SPMF");
            j.Close();
            j.Authored("E9F8", MissionLifecycleState.Active);
            j.Buy("ICTE", 87810);
            j.Combine(87810, 248377);
            j.Authored("E9F8", MissionLifecycleState.Completed);
            j.Authored("E9F9", MissionLifecycleState.Active);
            Assert.AreEqual(1, j.Held(87810));
            Assert.AreEqual(0, j.Held(248377));
            Assert.AreEqual(1, j.Held(295756));
            j.Open("VRTR");
            j.Answer("hacked library");
            j.Trade(296572);
            j.Close();
            j.Authored("E9F9", MissionLifecycleState.Active);
            Assert.AreEqual(1, j.Held(296572));
            j.Open("VRTR");
            j.Answer("hacked library");
            j.Trade(295756);
            j.Close();
            j.Authored("E9F9", MissionLifecycleState.Completed);
            j.Authored("E9FA", MissionLifecycleState.Active);
            j.Open("SPMF");
            j.Answer("Use my Hacker Tool");
            j.Close();
            j.Open("SPMF");
            j.Close();
            j.Authored("E9FA", MissionLifecycleState.Completed);
            j.Authored("E9FB", MissionLifecycleState.Active);
            Assert.AreEqual(0, j.Held(295756));
            Assert.AreEqual(1, j.Held(87810));
            Assert.AreEqual(1, j.Held(296572));
            j.Save();
        }

        db = db.Restart();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Authored("E9FB", MissionLifecycleState.Active);
            j.Open("VRTR");
            j.Answer("identification chip");
            j.Trade(296572);
            j.Close();
            j.Authored("E9FB", MissionLifecycleState.Completed);
            if (!shade)
                j.Authored("E9FC", MissionLifecycleState.Active);
            else
                Assert.IsNull(db.Dao.GetMission(new(111, "Mission:555BE9FC")));
            Assert.AreEqual(0, j.Held(296572));
            Assert.AreEqual(17, db.Dao.Rewards.Count);
            Assert.IsFalse(j.Player.IsPersistenceQuarantined);
            j.Save();
        }

        db = db.Restart();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Authored("E9FB", MissionLifecycleState.Completed);
            Assert.AreEqual(profession, j.Player.Stats.GetOrZero(CharacterStat.Profession));
            Assert.AreEqual(1, j.Held(296575));
            j.Open("VRTR");
            string referral = shade ? "Lady Sheila" : "Doctor Mason";
            Assert.IsTrue(j.Spoken(referral), referral);
            j.Close();
            if (!shade)
            {
                j.Open("LDSH");
                j.Close();
                Assert.IsNull(db.Dao.GetMission(new(111, "Mission:6A505001")));
                j.Open("RAOH");
                j.Answer("assemble an implant");
                j.Close();
                j.Authored("E9FC", MissionLifecycleState.Completed);
                j.Authored("E9FD", MissionLifecycleState.Active);
                if (fire == 0)
                {
                    j.Lose(101781);
                    j.Open("RAOH");
                    j.Answer("need a replacement");
                    j.Close();
                }
                j.Combine(101781, 101261);
                j.Authored("E9FD", MissionLifecycleState.Completed);
                j.Authored("E9FE", MissionLifecycleState.Active);
                j.Combine(101785, 113127);
                j.Authored("E9FE", MissionLifecycleState.Completed);
                j.Authored("E9FF", MissionLifecycleState.Active);
                j.Combine(101807, 113186);
                j.Authored("E9FF", MissionLifecycleState.Completed);
                j.Authored("EA00", MissionLifecycleState.Active);
                j.Open("RAOH");
                j.Answer("finished implant");
                j.Close();
                j.Authored("EA01", MissionLifecycleState.Active);
                j.Train(CharacterStat.Stamina, 13);
                Assert.IsFalse(j.WearImplant(295706, (int)ImplantSlots.Legs));
                int cash = j.Player.Stats.GetOrZero(CharacterStat.Cash);
                j.UseTarget(j.Native(295742), null);
                j.Zone.Service<ItemUseService>().Tick(30);
                Assert.AreEqual(cash - 5, j.Player.Stats.GetOrZero(CharacterStat.Cash));
                int treatment = j.Player.Stats.GetOrZero(CharacterStat.Treatment);
                if (treatment >= 54)
                    Assert.IsTrue(j.WearImplant(295706, (int)ImplantSlots.Legs));
                else
                {
                    if (treatment < 11) j.Train(CharacterStat.Treatment, 11);
                    Assert.IsTrue(j.WearImplant(113440, (int)ImplantSlots.Legs),
                        $"Stamina {j.Player.Stats.GetOrZero(CharacterStat.Stamina)} Treatment {j.Player.Stats.GetOrZero(CharacterStat.Treatment)}");
                }
                j.Authored("EA01", MissionLifecycleState.Completed);
                j.Authored("EA02", MissionLifecycleState.Active);
            }
            else
            {
                j.Open("RAOH");
                j.Close();
                j.Open("LDSH");
                j.Answer("teach me");
                j.Close();
                j.Authored("5001", MissionLifecycleState.Active);
                if (fire == 1)
                {
                    j.Open("LDSH");
                    j.Answer("uploaded");
                    j.Close();
                    j.Authored("5001", MissionLifecycleState.Active);
                    j.Lose(297333);
                    j.Open("LDSH");
                    j.Answer("lost the siphon crystal");
                    j.Close();
                    Assert.AreEqual(1, j.Held(297333));
                }
                j.UseInventory(297333);
                Assert.IsTrue(j.Player.UploadedNanoIds.Contains(297342));
                j.Open("LDSH");
                j.Answer("uploaded");
                j.Close();
                j.Authored("5001", MissionLifecycleState.Completed);
                j.Authored("5002", MissionLifecycleState.Active);
                int capsule = j.CollectSiphonedCapsule("MLCE");
                j.Open("LDSH");
                j.Answer("soul capsule");
                j.Trade(capsule);
                j.Close();
                j.Authored("5002", MissionLifecycleState.Completed);
                j.Authored("5003", MissionLifecycleState.Active);
                if (fire == 14)
                {
                    j.Lose(225171);
                    j.Open("LDSH");
                    j.Answer("replacement spirit");
                    j.Close();
                    Assert.AreEqual(1, j.Held(225171));
                }
                int slot = j.Zone.Service<IItemTemplateCatalog>().Require(225171).Stats[CharacterStat.DefaultPos];
                j.Profession(14);
                Assert.IsFalse(j.WearImplant(225171, slot));
                j.Profession(15);
                Assert.IsTrue(j.WearImplant(225171, slot));
                j.Authored("5003", MissionLifecycleState.Completed);
                j.Authored("5004", MissionLifecycleState.Active);
            }
            j.Save();
        }

        db = db.Restart();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            string giver = shade ? "LDSH" : "RAOH";
            string active = shade ? "5004" : "EA02";
            j.Authored(active, MissionLifecycleState.Active);
            Assert.AreEqual(1, j.Held(296574));
            Assert.AreEqual(1, j.Held(296575));
            j.Open(giver);
            j.Answer("both ID materials");
            j.Trade(296575);
            j.Close();
            j.Authored(active, MissionLifecycleState.Active);
            j.Open(giver);
            j.Answer("both ID materials");
            j.Trade([296574, 296575]);
            j.Close();
            j.Authored(active, MissionLifecycleState.Completed);
            j.Authored("EA03", MissionLifecycleState.Active);
            Assert.AreEqual(1, j.Held(296576));
            Assert.AreEqual(0, j.Held(296574));
            Assert.AreEqual(0, j.Held(296575));
            Assert.AreEqual(17, db.Dao.Rewards.Count);
            j.Authored("E9F4", MissionLifecycleState.Active);
            int container = profession switch
            {
                1 => 248265, 2 => 248262, 3 => 248260, 4 => 248261, 5 => 248256, 6 => 248255, 7 => 248266,
                8 => 248257, 9 => 248259, 10 => 248258, 11 => 248264, 12 => 248263, 14 => 300892, 15 => 300893,
                _ => throw new ArgumentOutOfRangeException(nameof(profession))
            };
            j.Open("ONRP");
            j.Answer("Stan told me");
            j.Close();
            j.Buy("ONRP", container);
            int rewards = db.Dao.Rewards.Count;
            int bonusCash = j.Player.Stats.GetOrZero(CharacterStat.Cash, StatDetail.Base);
            int bonusXp = j.Player.Stats.GetOrZero(CharacterStat.XP, StatDetail.Base);
            j.UseInventory(container);
            Assert.AreEqual(rewards + 1, db.Dao.Rewards.Count);
            Assert.AreEqual(bonusCash + 1240, j.Player.Stats.GetOrZero(CharacterStat.Cash, StatDetail.Base));
            Assert.AreEqual(bonusXp + 2569, j.Player.Stats.GetOrZero(CharacterStat.XP, StatDetail.Base));
            j.Authored("E9F4", MissionLifecycleState.Completed);
            Assert.AreEqual(1, j.Held(223373));
            Assert.AreEqual(0, j.Held(container));
            j.Open("ONRP");
            Assert.IsFalse(j.Offers("Stan told me"));
            j.Close();
            j.CompleteStoryDeparture(exerciseFailures: fire == 0);
        }

        db = db.Restart();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Authored("EA06", MissionLifecycleState.Completed);
            j.Authored("E9F4", MissionLifecycleState.Completed);
            Assert.AreEqual(1, j.Held(223373));
            int cash = j.Player.Stats.GetOrZero(CharacterStat.Cash);
            int xp = j.Player.Stats.GetOrZero(CharacterStat.XP);
            int[] items = db.Inventory().Select(x => x.InstanceId).Order().ToArray();
            int equipment = j.Player.Inventory.Implant.Content.Count;
            Assert.IsTrue(equipment > 0);
            j.Depart(exerciseFailures: fire == 0);
            Assert.AreEqual(cash, j.Player.Stats.GetOrZero(CharacterStat.Cash));
            Assert.AreEqual(xp, j.Player.Stats.GetOrZero(CharacterStat.XP));
            CollectionAssert.AreEqual(items, db.Inventory().Select(x => x.InstanceId).Order().ToArray());
            Assert.AreEqual(equipment, j.Player.Inventory.Implant.Content.Count);
        }

        var expectedState = db.Dao.Stats.ToDictionary();
        var expectedItems = db.Inventory().OrderBy(item => item.InstanceId)
            .Select(item => (item.InstanceId, item.ContainerType, item.ContainerPlacement, item.LowId, item.HighId, item.StackCount)).ToArray();
        db = db.Restart();
        CollectionAssert.AreEqual(expectedItems, db.Inventory().OrderBy(item => item.InstanceId)
            .Select(item => (item.InstanceId, item.ContainerType, item.ContainerPlacement, item.LowId, item.HighId, item.StackCount)).ToArray());
        foreach (var (stat, value) in expectedState)
            Assert.AreEqual(value, db.Dao.Stats[stat]);
        Assert.AreEqual(655, db.Location?.Playfield);
        Assert.AreEqual(3337f, db.Location!.X, .01f);
        Assert.AreEqual(866f, db.Location.Z, .01f);
        Assert.AreEqual(16384L, db.Dao.Stats[(int)CharacterStat.MissionBits14] & 16384);
    }

    [TestMethod]
    public void HammondPaymentIsExactAndCanLeaveWithoutFinishingTheStory()
    {
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            const int existingMissionFlags = int.MinValue | 8;
            j.Player.Stats.Set(CharacterStat.MissionBits14, existingMissionFlags, StatDetail.Base, dirty: true);
            j.Player.Stats.Set(CharacterStat.Cash, 14999, StatDetail.Base, dirty: true);
            OfferPayment();
            j.Trade([], credits: 15000);
            j.Close();
            Assert.AreEqual(14999, j.Player.Stats.GetOrZero(CharacterStat.Cash));
            Assert.IsFalse(MissionBits.Has(j.Player.Stats, 430));

            j.Player.Stats.Set(CharacterStat.Cash, 16000, StatDetail.Base, dirty: true);
            OfferPayment();
            j.Trade([], decline: true, credits: 15000);
            j.Close();
            Assert.AreEqual(16000, j.Player.Stats.GetOrZero(CharacterStat.Cash));
            OfferPayment();
            j.Trade([], credits: 14999);
            j.Close();
            Assert.AreEqual(16000, j.Player.Stats.GetOrZero(CharacterStat.Cash));
            OfferPayment();
            j.Trade([], credits: 15000);
            j.Close();
            Assert.AreEqual(1000, j.Player.Stats.GetOrZero(CharacterStat.Cash), j.LastError);
            Assert.IsTrue(MissionBits.Has(j.Player.Stats, 430));
            int expectedMissionFlags = existingMissionFlags | MissionBits.Locate(430).Mask;
            Assert.AreEqual(expectedMissionFlags, j.Player.Stats.GetOrZero(CharacterStat.MissionBits14));
            Assert.AreEqual((long)expectedMissionFlags, db.Dao.Stats[(int)CharacterStat.MissionBits14]);
            Assert.IsNull(db.Dao.GetMission(new(111, "Mission:555BEA06")));
            Assert.AreEqual(1, db.Dao.Rewards.Count);
            j.Save();

            void OfferPayment()
            {
                j.Open("VUHO");
                j.Answer("pay for passage");
                j.Answer("Pay 15,000 credits");
                Assert.AreEqual(MissionLifecycleState.Active, db.Dao.GetMission(new(111, "Mission:6A506001"))?.State, j.LastError);
            }
        }
        db = db.Restart();
        using var last = new Journey(db, ids);
        lock (last.Zone.Tick)
        {
            Assert.AreEqual(1000, last.Player.Stats.GetOrZero(CharacterStat.Cash));
            last.Depart(exerciseFailures: true);
        }
        Assert.AreEqual(655, db.Restart().Location?.Playfield);
    }

    [TestMethod]
    public void GateAndTerminalRejectAnUnapprovedCharacter()
    {
        using var j = new Journey(new Storage(), new RkDynaPrivateLootIntegrationTests.CountingIds());
        lock (j.Zone.Tick)
        {
            j.Depart(exerciseFailures: false);
            Assert.AreSame(j.Zone.Field, j.Player.Playfield);
            Assert.IsFalse(MissionBits.Has(j.Player.Stats, 430));
        }
    }
}
