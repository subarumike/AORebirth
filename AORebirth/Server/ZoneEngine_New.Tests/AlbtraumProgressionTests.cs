namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Missions;
using AORebirth.World.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Knubot;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.NpcScripts;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.Tradeskills;
using ZoneEngine_New.Core.World;
using ZoneEngine_New.Core.WorldSimulation;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
[DoNotParallelize]
public sealed class AlbtraumProgressionTests
{
    [TestMethod]
    public void Eligible_team_earns_the_bomb_and_profession_reward_in_isolated_Albtraum()
    {
        const int infernoId = 4005, albtraumId = 4337;
        var gameData = RequirementMaskTests.Data;
        var templates = RequirementMaskTests.Catalog;
        var logger = new AuthoredQuestTests.ErrorLogger();
        var inventoryRepository = new StubInventoryRepository();
        var clock = new EncounterClock();
        var ids = new Ids();
        var items = new ItemBuilder(templates, ids, logger);
        var minter = new HashItemMinter(gameData, templates, items);
        var questCatalog = new QuestCatalog(gameData, logger, minter);
        var store = new QuestDungeonDestinationTests.QuestStore { TemplateAssignments = [] };
        var database = new AuthoredMissionTestDao();
        database.ReadTemplateQuest = (character, quest) =>
        {
            if (!store.TemplateAssignments.TryGetValue((character, quest), out var row))
                return null;
            return new CharacterQuestCompletionSnapshotData
            {
                CharacterId = character, QuestId = quest, State = row.State, Source = row.Source,
                AssignedAtUtcTicks = row.AssignedAtUtcTicks, UpdatedAtUtcTicks = row.UpdatedAtUtcTicks,
                RequiredCount = row.RequiredCount, Progress = row.Progress
            };
        };
        database.CommitTemplateQuest = snapshot =>
        {
            var row = store.TemplateAssignments[(snapshot.CharacterId, snapshot.QuestId)];
            row.State = snapshot.State;
            row.Progress = snapshot.Progress;
            row.UpdatedAtUtcTicks = snapshot.UpdatedAtUtcTicks;
        };
        var persistence = new TestInventory(database);
        DestinationsCatalog.Instance.ConfigureRoot(gameData.RootPath);
        using var fixture = new PlayfieldTransferTests.Fixture(inventoryPersistence: persistence);
        fixture.EnableRaidRouting(gameData, () => clock.UtcDateTime);
        using var snapshot = new CharacterSnapshotService(fixture.Snapshots, fixture.Snapshots, logger);
        var rewards = new QuestRewardTable(gameData, minter, logger);
        var quests = new QuestService(questCatalog, store, items, fixture.Flush, logger, () => clock.UtcDateTime,
            database, snapshot, rewards);
        var inventory = new InventoryActionService(persistence, fixture.Flush, ids, logger);
        var move = new ClientMoveItemToInventoryMessageHandler(new InventoryMoveService(logger, fixture.Flush, inventory));
        var trades = new TradeService(logger, gameData, templates, minter, ids, fixture.Flush, persistence);
        var scripts = new KnubotCatalog(gameData, questCatalog, templates, logger);
        var knubot = new KnubotService(scripts, new KnubotEffectServices(quests, minter, fixture.Flush, trades, inventory),
            logger, () => clock.ElapsedMilliseconds);
        var recipes = TradeskillCatalog.Load(gameData.RootPath, templateExists: id => templates.TryGet(id, out _));
        var tradeskills = new TradeskillService(recipes, inventory, items, templates, logger);

        var inferno = CreateWorld(infernoId, infernoId);
        var first = CreateWorld(RaidPlayfieldIds.Create(albtraumId, 0), albtraumId);
        var second = CreateWorld(RaidPlayfieldIds.Create(albtraumId, 1), albtraumId);
        var fresh = CreateWorld(RaidPlayfieldIds.Create(albtraumId, 2), albtraumId);
        Player leader = NewPlayer(111), partner = NewPlayer(112), other = NewPlayer(211), otherPartner = NewPlayer(212);
        Invite(leader, partner);
        Invite(other, otherPartner);
        Assert.IsEmpty(leader.Inventory.Inventory.Content);
        Assert.IsEmpty(quests.GetLog(leader).Quests);

        NpcCharacter outside = PlaceContact(inferno, "THOH");
        Choose(leader, outside, "Start or resume Finding answers.");
        Choose(other, outside, "Start or resume Finding answers.");
        ItemSpell entrance = Portal(infernoId, FunctionType.TeleportProxy2);
        ItemSpell exit = Portal(albtraumId, FunctionType.LineTeleport);
        Travel(leader, entrance, first);
        Travel(partner, entrance, first);
        Travel(other, entrance, second);
        Travel(otherPartner, entrance, second);
        var ordinary = gameData.GetPlayfieldSpawns(albtraumId).Spawns!;
        NpcCharacter contact = Warm(first, leader, ordinary.Single(row => row.HashText == "TWOO"));
        Assert.IsFalse(fixture.Manager.CanTransferToRaid(first.Identity.Instance, other, second));
        Assert.IsFalse(first.GetRequiredService<PlayfieldLocality>().IsVisibleTo(contact, other));

        (string Quest, string Hash, int Count, int Sample)[] hunt =
        [
            ("VRXD", "SKEE", 4, 260654), ("AQSN", "KGBP", 12, 260653),
            ("6WZE", "SHWN", 15, 260652), ("ACSQ", "VAHO", 20, 260655)
        ];
        foreach (var objective in hunt)
        {
            foreach (var point in ordinary.Where(row => row.HashText == objective.Hash).Take(objective.Count))
                Defeat(Warm(first, leader, point), leader, partner);
            CheckQuest(leader, objective.Quest, QuestState.Completed);
            Assert.HasCount(1, Slots(objective.Sample));
            Assert.AreEqual(0, quests.GetLog(other).Quests[objective.Quest].Progress);
        }

        Travel(leader, exit, inferno);
        Exchange(outside, "Hand in the four samples.", hunt.Select(objective => objective.Sample));
        CheckQuest(leader, "QJ6Q", QuestState.Completed);
        Travel(leader, entrance, first);
        Choose(leader, contact, "Continue preparing for the final battle.");
        CheckQuest(leader, "R0A7", QuestState.Active);
        Choose(leader, contact, "Locate the component bosses.");
        Assert.HasCount(3, Npcs(first).Where(npc => npc.SpawnSource == SpawnSource.QuestEncounter));
        Assert.IsEmpty(Npcs(second).Where(npc => npc.SpawnSource == SpawnSource.QuestEncounter));

        (string Hash, int Item)[] components = [("ABME", 260525), ("ABWD", 260526), ("ABOH", 260527)];
        foreach (var component in components)
        {
            var boss = Npcs(first).Single(npc => npc.SpawnHash == component.Hash);
            var corpse = Defeat(boss, leader, partner);
            Assert.IsFalse(corpse.TryUse(other));
            Assert.HasCount(4, corpse.Loot.EnumerateSlots().Where(slot => slot.Value.LowId == component.Item));
            Take(corpse, leader, component.Item);
        }

        Travel(leader, exit, inferno);
        int credits = leader.Stats.GetOrZero(CharacterStat.Cash);
        Exchange(outside, "Hand in the bomb components.", components.Select(component => component.Item));
        CheckQuest(leader, "R0A7", QuestState.Completed);
        CheckQuest(leader, "FPIA", QuestState.Active);
        Assert.AreEqual(credits + 400_000, leader.Stats.GetOrZero(CharacterStat.Cash));
        int outsideBomb = Slots(260523).Single();
        Assert.IsFalse(leader.Inventory.Inventory.Content[outsideBomb].Use(leader, Slot(outsideBomb), inventoryRepository, items));
        Assert.HasCount(1, Slots(260523));
        Assert.AreEqual(3, leader.Inventory.Inventory.Content[outsideBomb].StackCount);

        Travel(leader, entrance, first);
        Choose(leader, contact, "I have the Novictum Bomb.");
        CheckQuest(leader, "B7KT", QuestState.Active);
        Choose(leader, contact, "I am ready to confront the Keeper.");
        fixture.Owner(first, () => Assert.IsTrue(quests.TryAbandon(leader, QuestJournal.JournalInstance("B7KT"))));
        CheckQuest(leader, "B7KT", QuestState.Abandoned);
        Choose(leader, contact, "Resume the Keeper mission.");
        CheckQuest(leader, "B7KT", QuestState.Active);
        NpcCharacter keeper = Npcs(first).Single(npc => npc.SpawnHash == "ABKT");
        ZoneSession deathSession = (ZoneSession)partner.Session!;
        fixture.Owner(first, () =>
        {
            partner.StoreSavePoint(infernoId, outside.Position);
            partner.OnDeath();
            Assert.IsTrue(partner.IsDead);
            partner.Tick(3);
            Assert.IsFalse(partner.IsDead);
        });
        FinishTravel(partner, deathSession, first, inferno);
        Travel(partner, entrance, first);
        Assert.AreSame(keeper, Npcs(first).Single(npc => npc.SpawnHash == "ABKT"));
        var allowReconnect = (ZoneSession)leader.Session!;
        fixture.Owner(first, () =>
        {
            leader.EnterLinkDead(TimeSpan.FromMinutes(2));
            leader.QuestLog = null;
        });
        Assert.AreEqual(SessionState.InPlay, fixture.ReconnectFromInbound(first, leader).State);
        Assert.AreNotSame(allowReconnect, leader.Session);
        fixture.Owner(first, () => quests.Restore(leader));
        CheckQuest(leader, "B7KT", QuestState.Active);

        fixture.Owner(first, () =>
        {
            Stand(first, keeper.Position, leader, partner);
            int health = keeper.Stats.GetOrZero(CharacterStat.Health);
            Assert.IsFalse(keeper.ApplyDamage(leader, health * 26 / 100, HitType.Normal));
            Assert.AreEqual(health - health * 26 / 100, keeper.Stats.GetOrZero(CharacterStat.Health));
            first.GetRequiredService<SpawnService>().TickQuestEncounters();
            first.GetRequiredService<SpawnService>().TickQuestEncounters();
            NpcCharacter[] adds = Npcs(first).Where(npc => npc.SpawnHash == "ABSS").ToArray();
            Assert.HasCount(2, adds);
            Assert.IsTrue(adds.All(npc => npc.Stats.GetOrZero(CharacterStat.Level) == 205));
            Assert.IsTrue(adds.All(npc => first.GetRequiredService<PlayfieldLocality>().IsVisibleTo(npc, partner)));
            int keeperHealth = keeper.Stats.GetOrZero(CharacterStat.Health);
            int slot = Slots(260523).Single();
            Assert.IsTrue(leader.Inventory.Inventory.Content[slot].Use(leader, Slot(slot), inventoryRepository, items));
            Assert.AreEqual(2, leader.Inventory.Inventory.Content[slot].StackCount);
            Assert.IsTrue(adds.All(npc => npc.IsDead), "The native recipient-family explosion must kill both nearby summoned spirits.");
            Assert.AreEqual(keeperHealth, keeper.Stats.GetOrZero(CharacterStat.Health));
        });

        foreach (int remainingPercent in new[] { 49, 24 })
        {
            fixture.Owner(first, () =>
            {
                int maximum = keeper.Stats.GetOrZero(CharacterStat.MaxHealth);
                int current = keeper.Stats.GetOrZero(CharacterStat.Health);
                Assert.IsFalse(keeper.ApplyDamage(leader, current - maximum * remainingPercent / 100, HitType.Normal));
                first.GetRequiredService<SpawnService>().TickQuestEncounters();
            });
            NpcCharacter[] nextWave = Npcs(first).Where(npc => !npc.IsDead && npc.SpawnHash == "ABSS").ToArray();
            Assert.HasCount(2, nextWave);
            if (remainingPercent == 24)
                Defeat(nextWave[0], leader, partner);
            fixture.Owner(first, () =>
            {
                int slot = Slots(260523).Single();
                Assert.IsTrue(leader.Inventory.Inventory.Content[slot].Use(leader, Slot(slot), inventoryRepository, items));
                Assert.IsTrue(nextWave.All(npc => npc.IsDead));
            });
        }

        Assert.IsEmpty(Slots(260523));
        Corpse keeperCorpse = Defeat(keeper, leader, partner);
        CheckQuest(leader, "B7KT", QuestState.Completed);
        CheckQuest(leader, "NVMW", QuestState.Active);
        Choose(leader, contact, "I need more Phobia Beads.");
        Assert.IsEmpty(Npcs(first).Where(npc => !npc.IsDead && npc.SpawnHash == "ABKT"));
        Assert.HasCount(6, keeperCorpse.Loot.EnumerateSlots().Where(slot => slot.Value.LowId == 260661));
        Assert.IsFalse(keeperCorpse.TryUse(other));

        // The team can recover from a missed corpse without a new journal or bomb reward.
        Travel(leader, exit, inferno);
        Travel(partner, exit, inferno);
        Travel(leader, entrance, fresh);
        Travel(partner, entrance, fresh);
        CheckQuest(leader, "NVMW", QuestState.Active);
        NpcCharacter freshContact = Warm(fresh, leader, ordinary.Single(row => row.HashText == "TWOO"));
        Choose(leader, freshContact, "I need more Phobia Beads.");
        NpcCharacter freshKeeper = Npcs(fresh).Single(npc => npc.SpawnHash == "ABKT");
        Corpse freshCorpse = Defeat(freshKeeper, leader, partner);
        Assert.HasCount(6, freshCorpse.Loot.EnumerateSlots().Where(slot => slot.Value.LowId == 260661));
        for (int i = 0; i < 5; i++)
            Take(freshCorpse, leader, 260661);
        int sourceId = 260661;
        foreach (int resultId in new[] { 260662, 260663, 260664, 260660 })
        {
            int source = Slots(sourceId).First();
            int target = Slots(260661).First(slot => slot != source);
            fixture.Owner(fresh, () => Assert.AreEqual(TradeskillService.CombineOutcome.Combined,
                tradeskills.TryCombineDrag(leader, Slot(source), Slot(target))));
            Assert.HasCount(1, Slots(resultId));
            sourceId = resultId;
        }
        Travel(leader, exit, inferno);
        credits = leader.Stats.GetOrZero(CharacterStat.Cash);
        var placeholders = new List<(Container Page, int Slot)>();
        Exchange(outside, "Hand in the Necklace of Phobia.", [260660], beforeFinish: () =>
        {
            foreach (Container page in new[] { leader.Inventory.Inventory, leader.Inventory.Overflow })
            {
                int slot;
                while ((slot = page.FindFreeSlot()) >= 0)
                {
                    Assert.IsTrue(page.Add(slot, TestWorld.CreateItem()));
                    placeholders.Add((page, slot));
                }
            }
        });
        Assert.IsTrue(quests.GetLog(leader).Quests["NVMW"].IsRewardPending);
        Assert.IsEmpty(Slots(260673));
        Assert.AreEqual(credits, leader.Stats.GetOrZero(CharacterStat.Cash));
        foreach (var (page, slot) in placeholders)
            page.Remove(slot);
        fixture.Owner(inferno, () => quests.Restore(leader));
        CheckQuest(leader, "NVMW", QuestState.Completed);
        Assert.HasCount(1, Slots(260673));
        Assert.AreEqual(205, leader.Inventory.Inventory.Content[Slots(260673).Single()].Quality);
        Assert.AreEqual(credits + 500_000, leader.Stats.GetOrZero(CharacterStat.Cash));
        Assert.IsEmpty(Slots(260660));
        Finish(outside);
        fixture.Owner(inferno, () => quests.Restore(leader));
        Assert.HasCount(1, Slots(260673));
        Assert.AreEqual(credits + 500_000, leader.Stats.GetOrZero(CharacterStat.Cash));
        Assert.AreSame(second, other.Playfield);
        Assert.IsEmpty(Npcs(second).Where(npc => npc.SpawnSource == SpawnSource.QuestEncounter));

        Playfield CreateWorld(int id, int resource)
        {
            Playfield result = fixture.World(id, templates, items, resourceId: resource, authoredData: gameData,
                configure: services => services.AddSingleton(quests).AddSingleton<IItemBuilder>(items)
                    .AddSingleton<IItemTemplateCatalog>(templates).AddSingleton<IInventoryRepository>(inventoryRepository)
                    .AddSingleton(fixture.Flush), clock: clock);
            if (resource == albtraumId)
            {
                var spawns = new HashSpawnSystem(result, result.GetRequiredService<SpawnService>(), gameData, logger, clock: clock);
                fixture.Owner(result, () => spawns.Initialize(result.GetRequiredService<PlayfieldLocality>()));
            }
            return result;
        }

        Player NewPlayer(int id)
        {
            Player actor = fixture.Player(inferno, id);
            actor.Name = "Test Raider " + id;
            foreach (CharacterStat stat in CharacterHydrationValidator.RequiredSpawnStats)
                actor.Stats.Set(stat, 1, StatDetail.Base);
            actor.Stats.Set(CharacterStat.Flags, 0x00081241);
            actor.Stats.Set(CharacterStat.Expansion, 171);
            actor.Stats.Set(CharacterStat.HeadMesh, 40683);
            actor.Stats.Set(CharacterStat.Level, 220);
            actor.Stats.Set(CharacterStat.Profession, (int)Profession.Agent);
            actor.Stats.Set(CharacterStat.Scale, 100);
            actor.Stats.Set(CharacterStat.Health, 40_000);
            actor.Stats.Set(CharacterStat.MaxHealth, 40_000);
            fixture.Manager.Teams.AttachPlayer(actor);
            return actor;
        }

        NpcCharacter PlaceContact(Playfield field, string hash)
        {
            var point = gameData.GetPlayfieldSpawns(field.ResourceId).Spawns!.FirstOrDefault(row => row.HashText == hash);
            Assert.IsNotNull(point, hash);
            NpcCharacter? contactActor = null;
            fixture.Owner(field, () => contactActor = field.GetRequiredService<SpawnService>().Spawn(hash,
                new Vector3(point.Position[0], point.Position[1], point.Position[2]), level: point.MinLevel));
            return contactActor!;
        }

        void Invite(Player inviter, Player invitee)
        {
            Send(inviter, invitee, CharacterActionType.TeamRequestInvite);
            Send(invitee, inviter, CharacterActionType.TeamRequestReply);
            void Send(Player from, Player to, CharacterActionType action) => fixture.Owner(inferno, () =>
                Assert.IsTrue(fixture.Manager.Teams.TryHandle(from, new CharacterActionMessage
                { Identity = from.Identity, Target = to.Identity, Action = action, Parameter2 = 1 })));
        }

        void Stand(Playfield field, Vector3 position, params Player[] players)
        {
            var locality = field.GetRequiredService<PlayfieldLocality>();
            foreach (var player in players)
            {
                player.Position = position;
                locality.ActivatePlayerVisibility(player);
            }
            locality.Tick(1);
        }

        NpcCharacter Warm(Playfield field, Player player, AORebirth.Core.GameData.PlayfieldSpawnEntry point)
        {
            var at = new Vector3(point.Position[0], point.Position[1], point.Position[2]);
            // A real spawn can occupy another point in the placement radius or settle on the collision surface.
            string placement = SpawnPointKey.Build(point.HashText, at.xf, at.yf, at.zf, 1);
            NpcCharacter? picked = null;
            fixture.Owner(field, () =>
            {
                Stand(field, at, player);
                for (int i = 0; i < 12 && picked == null; i++)
                {
                    clock.Advance(TimeSpan.FromSeconds(1));
                    field.GetRequiredService<PlayfieldLocality>().Tick(1);
                    picked = Npcs(field).FirstOrDefault(npc => !npc.IsDead && npc.SpawnPointKey == placement);
                }
            });
            Assert.IsNotNull(picked, "Canonical placement " + placement + " " + logger.LastError);
            return picked!;
        }

        Corpse Defeat(NpcCharacter npc, Player attacker, Player teammate)
        {
            Playfield field = npc.Playfield!;
            var registry = field.GetRequiredService<DynelRegistry>();
            fixture.Owner(field, () =>
            {
                Stand(field, npc.Position, attacker, teammate);
                Assert.IsTrue(npc.ApplyDamage(attacker, npc.Stats.GetOrZero(CharacterStat.Health), HitType.Normal), npc.Name);
                Assert.IsTrue(npc.IsDead, npc.Name);
                npc.Tick(Character.CorpseSwapDelayMilliseconds / 1000d);
            });
            return registry.Dynels().OfType<Corpse>().Single(corpse => corpse.Owner == npc.Identity);
        }

        void Take(Corpse corpse, Player player, int template)
        {
            fixture.Owner(player.Playfield!, () =>
            {
                Assert.IsTrue(corpse.TryUse(player));
                var loot = corpse.Loot.EnumerateSlots().First(entry => entry.Value.LowId == template);
                int free = player.Inventory.Inventory.FindFreeSlot();
                move.Handle(new ClientMoveItemToInventoryMessage
                {
                    Identity = player.Identity,
                    SourceContainer = new Identity { Type = IdentityType.Backpack, Instance = (corpse.InventoryHandle << 16) | loot.Key },
                    TargetPlacement = free
                }, player.Session!);
                Assert.AreSame(loot.Value, player.Inventory.Inventory.Content[free]);
                Assert.AreEqual(player.Identity.Instance, database.Items[loot.Value.InstanceId].ContainerInstance);
                corpse.Close();
            });
        }

        ItemSpell Portal(int resource, FunctionType type) => gameData.GetPlayfieldGeometry(resource).Dynels!.Dynels
            .SelectMany(dynel => DynelEventSpells.WithOnUseFromDynel(new ItemTemplate(), dynel).SpellList
                .GetValueOrDefault(EventType.OnTargetInVicinity) ?? [])
            .Single(spell => spell.Is(type) && (resource == albtraumId
                || (PortalDoorLandingResolver.TryParseProxyDestination(spell.Arguments, 0f, false, out var route)
                    && route.PlayfieldId == albtraumId)));

        void Travel(Player player, ItemSpell portal, Playfield destination)
        {
            Playfield source = player.Playfield!;
            var session = (ZoneSession)player.Session!;
            fixture.Owner(source, () => Assert.IsTrue(ItemUseFunctions.TryExecute(95351, player, null, portal, inventoryRepository, items)));
            FinishTravel(player, session, source, destination);
        }

        void FinishTravel(Player player, ZoneSession session, Playfield source, Playfield destination)
        {
            fixture.Drain(source);
            fixture.Drain(destination);
            Assert.AreSame(destination, player.Playfield);
            var redirect = Read<ZoneRedirectionMessage>(session, (uint)SystemMessageType.ZoneRedirection).Single();
            Assert.IsTrue(fixture.ClaimRedirect(player.Identity.Instance, redirect));
            Assert.AreEqual(SessionState.InPlay, fixture.ReconnectFromInbound(destination, player).State);
        }

        void Choose(Player player, NpcCharacter npc, string answer)
        {
            Playfield field = player.Playfield!;
            var session = (ZoneSession)player.Session!;
            fixture.Owner(field, () =>
            {
                knubot.TryClose(session, npc.Identity);
                Stand(field, npc.Position, player);
                fixture.Packets(session);
                new KnuBotOpenChatWindowMessageHandler(knubot).Handle(new() { Target = npc.Identity }, session);
                DialogueTick(field);
                var options = Read<KnuBotAnswerListMessage>(session, (uint)N3MessageType.KnuBotAnswerList).Last().DialogOptions.ToArray();
                int index = Array.FindIndex(options, option => option.Text == answer);
                Assert.IsTrue(index >= 0, answer + " offered alternatives " + string.Join(", ", options.Select(option => option.Text)));
                new KnuBotAnswerMessageHandler(knubot).Handle(new() { Target = npc.Identity, Answer = index }, session);
                DialogueTick(field);
            });
        }

        void Exchange(NpcCharacter npc, string answer, IEnumerable<int> turnIn, Action? beforeFinish = null)
        {
            Choose(leader, npc, answer);
            var offer = new KnuBotTradeMessageHandler(knubot);
            fixture.Owner(leader.Playfield!, () =>
            {
                foreach (int id in turnIn)
                    offer.Handle(new KnuBotTradeMessage
                    { Target = npc.Identity, Action = KnuBotTradeAction.Add, Container = Slot(Slots(id).Single()) }, leader.Session!);
                beforeFinish?.Invoke();
            });
            Finish(npc);
        }

        void Finish(NpcCharacter npc) => fixture.Owner(leader.Playfield!, () =>
        {
            new KnuBotFinishTradeMessageHandler(knubot).Handle(new() { Target = npc.Identity }, leader.Session!);
            DialogueTick(leader.Playfield!);
        });

        void DialogueTick(Playfield field)
        {
            for (int i = 0; i < 15; i++)
            {
                clock.Advance(TimeSpan.FromMilliseconds(50));
                knubot.Tick(field);
            }
        }

        T[] Read<T>(ZoneSession session, uint opcode) where T : MessageBody
        {
            var codec = new ZoneMessageCodec();
            return fixture.Packets(session).Where(packet => packet.Length >= 20
                    && BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16, 4)) == opcode)
                .Select(packet => codec.Deserialize(packet)?.Body).OfType<T>().ToArray();
        }

        int[] Slots(int template) => leader.Inventory.Inventory.Content
            .Where(item => item.Value.LowId == template).Select(item => item.Key).ToArray();
        void CheckQuest(Player player, string hash, QuestState expected)
        {
            Assert.IsTrue(quests.GetLog(player).Quests.TryGetValue(hash, out var quest), hash + " missing");
            Assert.AreEqual(expected, quest!.State, hash);
        }
    }

    [TestMethod]
    public void Albtraum_final_reward_resolves_once_for_all_14_professions()
    {
        var data = RequirementMaskTests.Data;
        var catalog = RequirementMaskTests.Catalog;
        var logger = new StubLogger();
        var rewards = new QuestRewardTable(data, new HashItemMinter(data, catalog, new StubItemBuilder()), logger);
        (int Profession, int Reward)[] expected =
        [
            (1, 260676), (2, 260675), (3, 260669), (4, 260673), (5, 260673), (6, 260676),
            (7, 260672), (8, 260669), (9, 260670), (10, 260669), (11, 260672), (12, 260669),
            (14, 260670), (15, 260675)
        ];
        var player = TestWorld.CreatePlayer(111);
        foreach (var row in expected)
        {
            player.Stats.Set(CharacterStat.Profession, row.Profession);
            Assert.IsTrue(rewards.TryResolve("ONVH", player, null, out var items));
            Assert.HasCount(1, items);
            Assert.AreEqual((row.Reward, 205, 1), (items[0].Id, items[0].Quality, items[0].Count ?? 1));
        }
    }

    static IEnumerable<NpcCharacter> Npcs(Playfield field) => field.GetRequiredService<DynelRegistry>().Dynels().OfType<NpcCharacter>();
    static Identity Slot(int placement) => new() { Type = IdentityType.Inventory, Instance = placement };

    sealed class EncounterClock : TimeProvider
    {
        readonly DateTimeOffset _start = DateTimeOffset.UtcNow;
        TimeSpan _elapsed;
        public override DateTimeOffset GetUtcNow() => _start + _elapsed;
        public DateTime UtcDateTime => GetUtcNow().UtcDateTime;
        public long ElapsedMilliseconds => (long)_elapsed.TotalMilliseconds;
        public void Advance(TimeSpan elapsed) => _elapsed += elapsed;
    }

    sealed class Ids : IItemInstanceIdAllocator
    {
        int _next = 50_000;
        public int Allocate() => _next++;
    }

    sealed class TestInventory(AuthoredMissionTestDao database) : ICharacterCoalesceCommit, IInventoryMutationPersistence, ITradePersistence
    {
        public void Persist(TradePersistenceBatch batch) => Assert.Fail("Mission turn-ins use the quest transaction.");

        public void Persist(InventoryMutationBatch batch)
        {
            Save(batch.Inserts, batch.Locations);
            foreach (var change in batch.Stacks)
                database.Items[change.InstanceId].StackCount = change.FinalCount;
            foreach (var change in batch.Qualities)
                database.Items[change.InstanceId].Quality = change.FinalQuality;
        }

        public void Persist(IReadOnlyList<ItemInstanceRecord> inserts, IReadOnlyList<ItemLocationUpdate> locations, int owner,
            IReadOnlyList<int> nanos, IReadOnlyList<ActiveNanoRecord>? activeNanos, IReadOnlyList<SkillLockRecord>? skillLocks)
            => Save(inserts, locations);

        void Save(IReadOnlyList<ItemInstanceRecord> inserts, IReadOnlyList<ItemLocationUpdate> locations)
        {
            foreach (ItemInstanceRecord record in inserts)
                database.Items.Add(record.InstanceId, new MissionItemInstanceData
                {
                    InstanceId = record.InstanceId, ItemType = record.ItemType, LowId = record.LowId, HighId = record.HighId,
                    Quality = record.Quality, StackCount = record.StackCount, Source = (byte)record.Source,
                    ContainerType = record.ContainerType, ContainerInstance = record.ContainerInstance,
                    ContainerPlacement = record.ContainerPlacement
                });
            foreach (ItemLocationUpdate change in locations)
            {
                var row = database.Items[change.InstanceId];
                row.ContainerType = change.ContainerType;
                row.ContainerInstance = change.ContainerInstance;
                row.ContainerPlacement = change.ContainerPlacement;
                row.StackCount = change.StackCount ?? row.StackCount;
            }
        }
    }
}
