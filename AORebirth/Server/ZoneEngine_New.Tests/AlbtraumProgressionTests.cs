namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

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
using ZoneEngine_New.Core.Helpers;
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
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public void Eligible_team_earns_the_bomb_and_profession_reward_in_isolated_Albtraum(int previousKills)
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
        if (previousKills == 0)
            Choose(partner, outside, "Start or resume Finding answers.");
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
        Corpse? ordinaryCorpse = null;
        HashSpawnPoint? pendingRespawn = null;
        foreach (var objective in hunt)
        {
            foreach (var point in ordinary.Where(row => row.HashText == objective.Hash).Take(objective.Count))
            {
                var actor = Warm(first, leader, point);
                Assert.IsTrue(first.GetRequiredService<HashSpawnSystem>().TryGetSpawnPoint(actor, out pendingRespawn));
                ordinaryCorpse = Defeat(actor, leader, partner);
            }
            CheckQuest(leader, objective.Quest, QuestState.Completed);
            Assert.HasCount(1, Slots(objective.Sample));
            Assert.AreEqual(0, quests.GetLog(other).Quests[objective.Quest].Progress);
        }

        var survivingPoint = ordinary.Last(row => row.HashText == "VAHO");
        var ordinarySurvivor = Warm(first, partner, survivingPoint);
        var otherSurvivor = Warm(second, other, survivingPoint);
        var pendingDeath = Warm(first, partner, ordinary.Last(row => row.HashText == "SKEE"));
        Assert.IsTrue(first.GetRequiredService<HashSpawnSystem>().TryGetSpawnPoint(pendingDeath, out var dyingPoint));
        fixture.Owner(first, () =>
        {
            Stand(first, pendingDeath.Position, leader, partner);
            Assert.IsTrue(pendingDeath.ApplyDamage(leader, pendingDeath.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
            Stand(first, ordinarySurvivor.Position, partner);
        });
        Assert.IsEmpty(Npcs(first).Where(npc => npc.SpawnSource == SpawnSource.DeathEvent));
        Travel(leader, exit, inferno);
        fixture.Owner(first, () =>
        {
            clock.Advance(TimeSpan.FromSeconds(9));
            first.GetRequiredService<SpawnService>().TickEquipmentDeathSpawns();
        });
        Assert.IsFalse(pendingRespawn!.Retired);
        Assert.IsTrue(pendingRespawn.NextSpawnTime > clock.UtcDateTime);
        var children = Npcs(first).Where(npc => npc.SpawnHash is "VNSI" or "VOHR").ToArray();
        CollectionAssert.AreEquivalent(new[] { "VNSI", "VOHR" }, children.Select(npc => npc.SpawnHash).Distinct().ToArray());
        Assert.IsTrue(children.All(npc => npc.Stats.GetOrZero(CharacterStat.Scale) == 112));
        Assert.IsEmpty(Npcs(second).Where(npc => npc.SpawnSource == SpawnSource.DeathEvent));
        Exchange(outside, "Hand in the four samples.", hunt.Select(objective => objective.Sample));
        CheckQuest(leader, "QJ6Q", QuestState.Completed);
        Travel(leader, entrance, first);
        Choose(leader, contact, "Continue preparing for the final battle.");
        CheckQuest(leader, "R0A7", QuestState.Active);

        (string Hash, int Item)[] components = [("ABME", 260525), ("ABWD", 260526), ("ABOH", 260527)];
        NpcCharacter[] LivingBosses(Playfield field) => Npcs(field)
            .Where(npc => !npc.IsDead && components.Any(component => component.Hash == npc.SpawnHash)).ToArray();
        NpcCharacter[] original = LivingBosses(first);
        Assert.HasCount(3, original);
        var wings = original.Single(npc => npc.SpawnHash == "ABWD");
        var horror = original.Single(npc => npc.SpawnHash == "ABOH");
        var eremite = original.Single(npc => npc.SpawnHash == "ABME");
        var wingsSpawn = (wings.Position.x, wings.Position.y, wings.Position.z);
        var horrorSpawn = (horror.Position.x, horror.Position.y, horror.Position.z);
        var eremiteSpawn = (eremite.Position.x, eremite.Position.y, eremite.Position.z);
        short wingsScale = wings.BuildSpawnMessage().MonsterScale;
        bool ordinaryCleared = ordinarySurvivor.Playfield == null
            && !Npcs(first).Any(npc => !npc.IsDead && hunt.Any(objective => objective.Hash == npc.SpawnHash));
        var corpses = new List<(string Hash, Corpse Corpse)>();
        foreach (var boss in original.Take(previousKills))
            corpses.Add((boss.SpawnHash, Defeat(boss, leader, partner)));
        var survivor = previousKills == 1 ? original[1] : null;
        int injuredHealth = 0;
        if (survivor != null)
        {
            fixture.Owner(first, () =>
            {
                Stand(first, survivor.Position, leader, partner);
                int initialHealth = survivor.Stats.GetOrZero(CharacterStat.Health);
                Assert.IsFalse(survivor.ApplyDamage(leader, 1_000, HitType.Normal));
                injuredHealth = survivor.Stats.GetOrZero(CharacterStat.Health);
                Assert.AreEqual(initialHealth - 1_000, injuredHealth);
            });
            Assert.IsFalse(survivor.IsDead);
        }
        Choose(leader, contact, "Locate the component bosses.", replayAnswer: true);
        NpcCharacter[] renewed = LivingBosses(first);
        if (survivor != null)
            Assert.AreEqual(injuredHealth, survivor.Stats.GetOrZero(CharacterStat.Health));
        Console.WriteLine($"Ordinary cleared={ordinaryCleared}; minibosses 3 -> {3 - previousKills} -> {renewed.Length}; "
            + $"Wings {wingsSpawn} scale={wingsScale}; Horror {horrorSpawn}; Eremite {eremiteSpawn}");
        Assert.IsTrue(ordinaryCleared && renewed.Length == 6 - previousKills
            && Math.Abs(wingsSpawn.x - 335.6) < 0.01 && Math.Abs(wingsSpawn.z - 434.2) < 0.01
            && Math.Abs(horrorSpawn.x - 204.6) < 0.01 && Math.Abs(horrorSpawn.z - 286) < 0.01
            && wingsScale == 230, "Albtraum transition, repeat, placement and scale evidence above.");
        Assert.AreEqual(452d, eremiteSpawn.x, 0.01);
        Assert.AreEqual(295d, eremiteSpawn.z, 0.01);
        var encounter = gameData.GetPlayfieldNpcs(albtraumId).QuestEncounters.Single(row => row.Key == "BombComponents");
        CollectionAssert.AreEqual(new[] { 335.6f, 30f, 434.2f }, encounter.Actors.Single(actor => actor.Hash == "ABWD").Position);
        CollectionAssert.AreEqual(new[] { 204.6f, 37.7f, 286f }, encounter.Actors.Single(actor => actor.Hash == "ABOH").Position);
        foreach (var boss in original.Concat(renewed).Distinct())
            if (!boss.IsDead)
                AssertCombatPlacement(boss);
        Assert.IsTrue(original.Skip(previousKills).All(renewed.Contains));
        Assert.AreEqual(renewed.Length, renewed.Select(boss => boss.Identity).Distinct().Count());
        Assert.AreSame(second, otherSurvivor.Playfield);
        Assert.AreSame(first, contact.Playfield);
        var registry = first.GetRequiredService<DynelRegistry>();
        Assert.IsTrue(registry.Dynels().Contains(ordinaryCorpse!));
        Assert.IsTrue(children.All(npc => ReferenceEquals(npc.Playfield, first)));
        Assert.AreEqual(DateTime.MaxValue, pendingRespawn.NextSpawnTime);
        Assert.IsTrue(pendingRespawn.Retired);
        fixture.Owner(first, () => pendingDeath.Tick(Character.CorpseSwapDelayMilliseconds / 1000d));
        Assert.IsTrue(registry.Dynels().OfType<Corpse>().Any(corpse => corpse.Owner == pendingDeath.Identity));
        Assert.IsTrue(dyingPoint.Retired);
        Assert.AreEqual(DateTime.MaxValue, dyingPoint.NextSpawnTime);
        Assert.IsEmpty(LivingBosses(second));

        if (previousKills == 1)
        {
            Travel(leader, exit, inferno);
            Travel(leader, entrance, first);
            var prior = (ZoneSession)leader.Session!;
            fixture.Owner(first, () =>
            {
                leader.EnterLinkDead(TimeSpan.FromMinutes(2));
                leader.QuestLog = null;
            });
            Assert.AreEqual(SessionState.InPlay, fixture.ReconnectFromInbound(first, leader).State);
            Assert.AreNotSame(prior, leader.Session);
            fixture.Owner(first, () => quests.Restore(leader));
            CheckQuest(leader, "R0A7", QuestState.Active);
            Assert.IsNull(WarmIfAvailable(first, leader, survivingPoint));
            CollectionAssert.AreEquivalent(renewed, LivingBosses(first));
        }

        foreach (var boss in renewed)
            corpses.Add((boss.SpawnHash, Defeat(boss, leader, partner)));
        foreach (var component in components)
        {
            var matching = corpses.Where(pair => pair.Hash == component.Hash).Select(pair => pair.Corpse).ToArray();
            Assert.HasCount(2, matching);
            foreach (var corpse in matching)
            {
                Assert.IsFalse(corpse.TryUse(other));
                Assert.HasCount(4, corpse.Loot.EnumerateSlots().Where(slot => slot.Value.LowId == component.Item));
                if (component.Hash == "ABWD")
                {
                    var published = (CorpseFullUpdateMessage)corpse.BuildSpawnMessage();
                    Assert.AreEqual(230u, published.Stats.Single(stat => stat.Value1 == CharacterStat.Scale).Value2);
                }
            }
            if (previousKills == 1)
                Take(matching[0], leader, component.Item);
        }

        if (previousKills == 0)
        {
            foreach (var objective in hunt)
                CheckQuest(partner, objective.Quest, QuestState.Completed);
            Travel(partner, exit, inferno);
            Exchange(outside, "Hand in the four samples.", hunt.Select(objective => objective.Sample), player: partner);
            Travel(partner, entrance, first);
            Choose(partner, contact, "Continue preparing for the final battle.");
            CheckQuest(partner, "R0A7", QuestState.Active);
            var partnerWave = LivingBosses(first);
            Assert.HasCount(3, partnerWave);
            foreach (var boss in partnerWave)
                Defeat(boss, leader, partner);

            Action leaderAnswer = null!, partnerAnswer = null!;
            fixture.Owner(first, () =>
            {
                leaderAnswer = OpenAnswer(first, leader, contact, "Locate the component bosses.");
                partnerAnswer = OpenAnswer(first, partner, contact, "Locate the component bosses.");
            });
            SubmitConcurrently(first, leaderAnswer, partnerAnswer);
            var concurrentWaves = LivingBosses(first);
            Assert.HasCount(6, concurrentWaves);
            Assert.AreEqual(6, concurrentWaves.Select(boss => boss.Identity).Distinct().Count());
            Assert.IsTrue(components.All(component => concurrentWaves.Count(boss => boss.SpawnHash == component.Hash) == 2));
            Assert.IsEmpty(LivingBosses(second));
            Console.WriteLine("Two eligible players requested concurrently after a full clear and received six distinct bosses.");
        }

        if (previousKills != 1)
            return;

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
        Assert.IsFalse(Offers(leader, contact).Contains("Locate the component bosses."));
        Assert.IsNull(WarmIfAvailable(first, leader, survivingPoint));
        Assert.IsNull(WarmIfAvailable(first, leader, ordinary.First(row => row.HashText == "KGBP")));
        Assert.IsEmpty(LivingBosses(first));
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
        Assert.IsNull(WarmIfAvailable(first, leader, survivingPoint));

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
        // Earn a replacement from a second set of actually looted parts after the first bomb is spent.
        foreach (var component in components)
            Take(corpses.Last(pair => pair.Hash == component.Hash).Corpse, leader, component.Item);
        Travel(leader, exit, inferno);
        Choose(leader, outside, "I need a replacement Novictum Bomb.");
        CheckQuest(leader, "B7BR", QuestState.Active);
        int replacementCredits = leader.Stats.GetOrZero(CharacterStat.Cash);
        Exchange(outside, "Hand in replacement bomb components.", components.Select(component => component.Item));
        CheckQuest(leader, "B7BR", QuestState.Completed);
        Assert.AreEqual(replacementCredits, leader.Stats.GetOrZero(CharacterStat.Cash));
        Assert.HasCount(1, Slots(260523));
        Assert.AreEqual(3, leader.Inventory.Inventory.Content[Slots(260523).Single()].StackCount);
        Travel(leader, entrance, first);
        CheckQuest(leader, "B7KT", QuestState.Active);
        Assert.IsEmpty(LivingBosses(first));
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
        Assert.IsFalse(fixture.Manager.CanTransferToRaid(first.Identity.Instance, leader, inferno));
        Travel(leader, entrance, fresh);
        Travel(partner, entrance, fresh);
        CheckQuest(leader, "NVMW", QuestState.Active);
        NpcCharacter freshContact = Warm(fresh, leader, ordinary.Single(row => row.HashText == "TWOO"));
        Assert.AreSame(fresh, Warm(fresh, partner, survivingPoint).Playfield);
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
                    .AddSingleton(fixture.Flush), clock: clock, deathEventRandom: new Random(43));
            if (resource == albtraumId)
            {
                var spawns = result.GetRequiredService<HashSpawnSystem>();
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
            => WarmIfAvailable(field, player, point)
                ?? throw new AssertFailedException("Canonical placement " + point.HashText + " " + logger.LastError);

        NpcCharacter? WarmIfAvailable(Playfield field, Player player, AORebirth.Core.GameData.PlayfieldSpawnEntry point)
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
            return picked;
        }

        void AssertCombatPlacement(NpcCharacter actor)
        {
            fixture.Owner(first, () =>
            {
                Assert.IsTrue(first.HasCollision);
                Assert.IsTrue(first.TrySnapFeetToFloor(actor.Position, out var floor));
                Assert.AreEqual(actor.Position.y, floor.y, 0.1);
                var position = new Vector3(actor.Position.x + 1d, actor.Position.y, actor.Position.z);
                Assert.IsTrue(first.TrySnapFeetToFloor(position, out var feet));
                Stand(first, feet, leader, partner);
                Assert.IsTrue(first.GetRequiredService<PlayfieldLocality>().IsVisibleTo(actor, leader));
                Assert.IsTrue(actor.HasLineOfSightTo(leader));
                Assert.IsTrue(CombatRules.CanAttack(leader, actor));
            });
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
                Stand(player.Playfield!, corpse.Position, player);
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

        void Choose(Player player, NpcCharacter npc, string answer, bool replayAnswer = false)
        {
            Playfield field = player.Playfield!;
            Action? submit = null;
            fixture.Owner(field, () =>
            {
                submit = OpenAnswer(field, player, npc, answer);
                if (!replayAnswer)
                {
                    submit();
                    DialogueTick(field);
                }
            });
            if (!replayAnswer)
                return;

            SubmitConcurrently(field, submit!, submit!);
            fixture.Owner(field, submit!);
        }

        Action OpenAnswer(Playfield field, Player player, NpcCharacter npc, string answer)
        {
            var session = (ZoneSession)player.Session!;
            string[] options = OpenOffers(field, player, npc, session);
            int index = Array.IndexOf(options, answer);
            Assert.IsTrue(index >= 0, answer + " offered alternatives " + string.Join(", ", options));
            var handler = new KnuBotAnswerMessageHandler(knubot);
            var message = new KnuBotAnswerMessage { Target = npc.Identity, Answer = index };
            return () => handler.Handle(message, session);
        }

        void SubmitConcurrently(Playfield field, Action firstAnswer, Action secondAnswer)
        {
            Assert.IsTrue(Task.WaitAll(
                [Task.Run(() => Assert.IsTrue(field.PostAction(firstAnswer))),
                 Task.Run(() => Assert.IsTrue(field.PostAction(secondAnswer)))], TimeSpan.FromSeconds(5)));
            fixture.Drain(field);
            fixture.Owner(field, () => DialogueTick(field));
        }

        string[] Offers(Player player, NpcCharacter npc)
        {
            var session = (ZoneSession)player.Session!;
            Playfield field = player.Playfield!;
            string[] options = [];
            fixture.Owner(field, () => options = OpenOffers(field, player, npc, session));
            return options;
        }

        string[] OpenOffers(Playfield field, Player player, NpcCharacter npc, ZoneSession session)
        {
            knubot.TryClose(session, npc.Identity);
            Stand(field, npc.Position, player);
            fixture.Packets(session);
            new KnuBotOpenChatWindowMessageHandler(knubot).Handle(new() { Target = npc.Identity }, session);
            DialogueTick(field);
            return Read<KnuBotAnswerListMessage>(session, (uint)N3MessageType.KnuBotAnswerList)
                .LastOrDefault()?.DialogOptions.Select(option => option.Text).ToArray() ?? [];
        }

        void Exchange(NpcCharacter npc, string answer, IEnumerable<int> turnIn, Action? beforeFinish = null, Player? player = null)
        {
            player ??= leader;
            Choose(player, npc, answer);
            var offer = new KnuBotTradeMessageHandler(knubot);
            fixture.Owner(player.Playfield!, () =>
            {
                foreach (int id in turnIn)
                    offer.Handle(new KnuBotTradeMessage
                    { Target = npc.Identity, Action = KnuBotTradeAction.Add, Container = Slot(Slots(id, player).Single()) }, player.Session!);
                beforeFinish?.Invoke();
            });
            Finish(npc, player);
        }

        void Finish(NpcCharacter npc, Player? player = null)
        {
            player ??= leader;
            fixture.Owner(player.Playfield!, () =>
            {
                new KnuBotFinishTradeMessageHandler(knubot).Handle(new() { Target = npc.Identity }, player.Session!);
                DialogueTick(player.Playfield!);
            });
        }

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

        int[] Slots(int template, Player? player = null) => (player ?? leader).Inventory.Inventory.Content
            .Where(item => item.Value.LowId == template).Select(item => item.Key).ToArray();
        void CheckQuest(Player player, string hash, QuestState expected)
        {
            Assert.IsTrue(quests.GetLog(player).Quests.TryGetValue(hash, out var quest), hash + " missing");
            Assert.AreEqual(expected, quest!.State, $"{player.Name} {hash}, progress {quest.Progress}/{quest.RequiredCount}. {logger.LastError}");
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
