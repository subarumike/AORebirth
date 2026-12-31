namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Missions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Quests;

public sealed partial class AretePhaseThreeTests
{
    sealed partial class Journey
    {
        internal bool Offers(string text) => Session.Sent.Skip(answerPacketOffset).OfType<KnuBotAnswerListMessage>()
            .LastOrDefault()?.DialogOptions.Any(option => option.Text.Contains(text, StringComparison.OrdinalIgnoreCase)) == true;

        internal void OptionalJournal(string id, MissionLifecycleState state)
        {
            Assert.AreEqual(state, db.Dao.GetMission(new(111, id))?.State, id + " " + LastError);
            if (state == MissionLifecycleState.Active)
                Assert.IsTrue(Session.Sent.OfType<QuestFullUpdateMessage>().SelectMany(message => message.Quests)
                    .Any(quest => quest.QuestId.Instance == Convert.ToInt32(id["Mission:".Length..], 16)), id);
        }

        internal int LootOptionalIngredient(string spawn, int ingredient)
        {
            // Advance the isolated spawn clock between passes. The placement, death, corpse and loot roll still use the runtime.
            var candidates = Zone.Points.Where(point => point.HashText == spawn).ToArray();
            for (int pass = 0; pass < 12; pass++)
            foreach (var point in candidates)
            {
                if (actors.Remove(point.Key!))
                    point.NextSpawnTime = DateTime.UtcNow.AddSeconds(-64 * point.RespawnTimeSeconds);
                var existing = Zone.Registry.Dynels().OfType<Corpse>().Select(body => body.Identity).ToHashSet();
                Kill(point.Key!, credit: false);
                var corpse = Zone.Registry.Dynels().OfType<Corpse>().Single(body => !existing.Contains(body.Identity));
                var loot = corpse.Loot.EnumerateSlots().FirstOrDefault(slot => slot.Value.LowId == ingredient);
                if (loot.Value == null) continue;
                UseTarget(corpse, null);
                Assert.AreEqual(Player.Identity, corpse.OpenerIdentity);
                int placement = Enumerable.Range(Player.Inventory.Inventory.Offset, Player.Inventory.Inventory.Capacity)
                    .First(slot => !Player.Inventory.Inventory.Content.ContainsKey(slot));
                new ClientMoveItemToInventoryMessageHandler(moves).Handle(new()
                {
                    Identity = Player.Identity, TargetPlacement = placement,
                    SourceContainer = new() { Type = IdentityType.Backpack, Instance = (corpse.InventoryHandle << 16) | loot.Key }
                }, Session);
                Assert.AreEqual(1, Held(ingredient), ingredient.ToString());
                return loot.Value.Quality;
            }
            Assert.Fail($"No {ingredient} dropped from {spawn}.");
            return 0;
        }
    }

    [TestMethod]
    public void OptionalWorkersUseOnlyTheBoundTargetAndReturnTheStimAcrossRestart()
    {
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Open("MUSN");
            j.Answer("wounded dockworkers");
            j.Close();
            var quest = j.Active("B199");
            Assert.IsTrue(quest.ExpiresAtUtc > quest.AssignedAtUtc.AddHours(7));
            j.Use("MUSN", 297044, selected: true);
            Assert.AreEqual(1, j.Held(297044));
            j.Active("B199");
            j.Player.Position = j.Actor("MUSN").Position;
            j.Use("WODO", 297044, selected: true, distant: true);
            j.Active("B199");
            j.Lose(297044);
            j.Open("MUSN");
            j.Answer("need a replacement stim");
            j.Close();
            j.Use("WODO@3431.3,10.0,800.2", 297044, selected: true);
            j.Active("B19A");
            j.Player.OnDeath();
            j.Player.Revive();
            j.Save();
        }
        db = db.Restart();
        using var restored = new Journey(db, ids);
        lock (restored.Zone.Tick)
        {
            restored.Active("B19A");
            restored.Open("MUSN");
            restored.Answer("treated a wounded worker");
            restored.Trade(297044, decline: true);
            restored.Close();
            restored.Active("B19A");
            restored.Open("MUSN");
            restored.Answer("treated a wounded worker");
            restored.Payout(1040, 1281, () => restored.Trade(297044));
            restored.Close();
            Assert.AreEqual(0, restored.Held(297044));
            Assert.AreEqual(50, db.Inventory().Single(item => item.LowId == 291082).StackCount);
            Assert.AreEqual(25, db.Inventory().Single(item => item.LowId == 291043).StackCount);
            restored.Open("MUSN");
            Assert.IsFalse(restored.Offers("wounded dockworkers"));
        }
    }

    [TestMethod]
    public void OptionalBrainTutorialUsesPurchasedAndLootedPartsAndOnlyInspectsTheResult()
    {
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Player.Stats.Set(CharacterStat.Cash, 5000, StatDetail.Base, dirty: true);
            j.Open("ALGI");
            j.Answer("assemble a robot brain");
            j.Close();
            j.Authored("4367", MissionLifecycleState.Active);
            j.Buy(j.Native(297281), 150922);
            j.Buy(j.Native(297281), 156020);
            j.Buy(j.Native(297281), 156024);
            int quality = j.LootOptionalIngredient("JUCO", 42620);
            j.Combine(156020, 42620);
            j.Authored("4367", MissionLifecycleState.Active);
            j.Combine(150922, 42620);
            j.Authored("4367", MissionLifecycleState.Completed);
            j.Authored("4368", MissionLifecycleState.Active);
            Assert.AreEqual(1, j.Held(150922));
            Assert.AreEqual(quality, db.Inventory().Single(item => item.LowId == 150923).Quality);
            j.Player.Stats.Set(CharacterStat.ElectricalEngineering, 4, StatDetail.Base, dirty: true);
            j.Combine(156020, 150923);
            j.Authored("4368", MissionLifecycleState.Active);
            Assert.AreEqual(1, j.Held(150923));
            j.Player.Stats.Set(CharacterStat.ElectricalEngineering, 5, StatDetail.Base, dirty: true);
            j.Combine(156020, 150923);
            j.Authored("4369", MissionLifecycleState.Active);
            j.Player.Stats.Set(CharacterStat.ElectricalEngineering, 4, StatDetail.Base, dirty: true);
            j.Combine(156024, 156022);
            j.Authored("4369", MissionLifecycleState.Active);
            Assert.AreEqual(1, j.Held(156022));
            j.Player.Stats.Set(CharacterStat.ElectricalEngineering, 5, StatDetail.Base, dirty: true);
            j.Combine(156024, 156022);
            j.Authored("436A", MissionLifecycleState.Active);
            Assert.AreEqual(1, j.Held(156026));
            j.Save();
        }
        db = db.Restart();
        using var restored = new Journey(db, ids);
        lock (restored.Zone.Tick)
        {
            restored.Authored("436A", MissionLifecycleState.Active);
            restored.Open("ALGI");
            restored.Answer("for you to inspect");
            restored.Close();
            restored.Authored("436A", MissionLifecycleState.Completed);
            Assert.AreEqual(1, restored.Held(156026));
            restored.Open("ALGI");
            Assert.IsFalse(restored.Offers("assemble a robot brain"));
            Assert.IsFalse(restored.Offers("for you to inspect"));
        }
    }

    [TestMethod]
    public void OptionalDesmondRequiresThePlainBurgerAndBothCorrectKillObjectives()
    {
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Player.Stats.Set(CharacterStat.Cash, 1000, StatDetail.Base, dirty: true);
            j.Open("DNCI");
            Assert.IsFalse(j.Offers("dealt with the protesters"));
            j.Answer("work for me");
            j.Close();
            j.Active("A7D1");
            j.Open("VJTN");
            j.Answer("Desmond sent me");
            j.Close();
            j.Buy("VJTN", 130625);
            j.Buy("VJTN", 130623);
            j.Open("DNCI");
            j.Answer("plain Bronto Burger");
            j.Trade(130625);
            j.Close();
            j.Active("A7D1");
            Assert.AreEqual(1, j.Held(130625));
            j.Open("DNCI");
            j.Answer("plain Bronto Burger");
            j.Trade(130623);
            j.Close();
            j.Active("A7D2");
            j.Kill("JUCO", credit: false);
            j.Kill(j.Zone.Points.First(point => point.HashText == "ROTE").Key!);
            j.Active("A7D2", 1);
            j.Save();
        }
        db = db.Restart();
        using var restored = new Journey(db, ids);
        lock (restored.Zone.Tick)
        {
            restored.Active("A7D2", 1);
            restored.Kill(restored.Zone.Points.Where(point => point.HashText == "ROTE").Skip(1).First().Key!);
            restored.Active("A7D3");
            restored.Open("DNCI");
            restored.Answer("dealt with the protesters");
            restored.Close();
            restored.Active("A7D4");
            restored.Kill(restored.Zone.Points.Where(point => point.HashText == "ROTE").Skip(2).First().Key!, credit: false);
            restored.Open("CEHA");
            restored.Answer("sent me to end");
            restored.Close();
            var reinforcement = restored.Zone.Registry.Dynels().OfType<NpcCharacter>().Single(npc => npc.SpawnHash == "V7CP");
            Assert.AreEqual(restored.Player.Identity, reinforcement.FightingTarget);
            restored.Open("CEHA");
            restored.Answer("sent me to end");
            restored.Close();
            Assert.AreEqual(1, restored.Zone.Registry.Dynels().OfType<NpcCharacter>().Count(npc => npc.SpawnHash == "V7CP"));
            var camp = restored.Player.Position;
            restored.Player.Position = new(camp.x + 100, camp.y, camp.z);
            restored.Zone.Service<SpawnService>().TickObjectiveEncounters(.01);
            Assert.IsNull(reinforcement.Playfield);
            restored.Active("A7D4");
            restored.Open("CEHA");
            restored.Answer("sent me to end");
            restored.Close();
            reinforcement = restored.Zone.Registry.Dynels().OfType<NpcCharacter>().Single(npc => npc.SpawnHash == "V7CP");
            restored.Kill("CEHA", credit: false);
            restored.Zone.Service<SpawnService>().TickObjectiveEncounters(.01);
            restored.Active("A7D4");
            Assert.IsTrue(reinforcement.ApplyDamage(restored.Player, reinforcement.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
            restored.Payout(1120, 2229, () => restored.Zone.Service<SpawnService>().TickObjectiveEncounters(.01));
            Assert.AreEqual((int)QuestState.Completed, db.Dao.TemplateRows["A7D4"].State);
            foreach (int id in new[] { 295557, 295699, 295703 })
                Assert.AreEqual(1, db.Inventory().Single(item => item.LowId == id).Quality);
            restored.Open("DNCI");
            Assert.IsFalse(restored.Offers("dealt with Cedric"));
        }
    }

    [TestMethod]
    [DataRow("heavy", 246926)]
    [DataRow("light", 246925)]
    public void OptionalFoodDeliveryRecoversLostParcelAndPaysExactlyOneMesh(string choice, int item)
    {
        const string parcel = "Mission:6A507701";
        const string mesh = "Mission:6A507702";
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Open("FACS");
            Assert.IsFalse(j.Offers("choose my mesh"));
            j.Close();
            j.Open("ALPG");
            j.Answer("work for a courier");
            j.Close();
            j.OptionalJournal(parcel, MissionLifecycleState.Active);
            j.Lose(297048);
            j.Open("ALPG");
            j.Answer("lost the parcel");
            j.Close();
            j.Open("FACS");
            j.Answer("food parcel");
            j.Trade(297048, decline: true);
            j.Close();
            j.OptionalJournal(parcel, MissionLifecycleState.Active);
            j.Open("FACS");
            j.Answer("food parcel");
            j.Trade(297048);
            j.Close();
            j.OptionalJournal(parcel, MissionLifecycleState.Completed);
            j.OptionalJournal(mesh, MissionLifecycleState.Active);
            j.Save();
        }
        db = db.Restart();
        using var restored = new Journey(db, ids);
        lock (restored.Zone.Tick)
        {
            restored.Open("FACS");
            restored.Answer("choose my mesh");
            restored.Answer(choice + " mesh");
            restored.Close();
            restored.OptionalJournal(mesh, MissionLifecycleState.Completed);
            Assert.AreEqual(0, restored.Held(297048));
            Assert.AreEqual(1, restored.Held(item));
            Assert.AreEqual(0, restored.Held(choice == "heavy" ? 246925 : 246926));
            restored.Open("FACS");
            Assert.IsFalse(restored.Offers("choose my mesh"));
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void OptionalLostCardReturnsOrFundsPaidDepartureButCannotDoBoth(bool redeem)
    {
        const string card = "Mission:6A507703";
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Open("LEMY");
            Assert.IsFalse(j.Offers("found your credit card"));
            j.Close();
            var pickup = j.Actor("BBOC");
            Assert.IsTrue(j.Zone.Service<QuestPropService>().ClaimsTarget(pickup.Identity),
                $"{pickup.Identity} {pickup.SpawnSource} {pickup.Position}");
            j.Player.Position = j.Actor("LEMY").Position;
            j.Use("BBOC", distant: true);
            Assert.AreEqual(0, j.Held(297302));
            j.Use("BBOC");
            j.Use("BBOC");
            j.OptionalJournal(card, MissionLifecycleState.Active);
            Assert.AreEqual(1, j.Held(297302));
            j.Lose(297302);
            j.Use("BBOC");
            Assert.AreEqual(1, j.Held(297302));
            j.Save();
        }
        db = db.Restart();
        using var restored = new Journey(db, ids);
        lock (restored.Zone.Tick)
        {
            restored.OptionalJournal(card, MissionLifecycleState.Active);
            int cash = restored.Player.Stats.GetOrZero(CharacterStat.Cash);
            int xp = restored.Player.Stats.GetOrZero(CharacterStat.XP);
            if (redeem)
                restored.UseInventory(297302);
            else
            {
                restored.Open("LEMY");
                restored.Answer("found your credit card");
                restored.Trade(297302, decline: true);
                restored.Close();
                restored.OptionalJournal(card, MissionLifecycleState.Active);
                restored.Open("LEMY");
                restored.Answer("found your credit card");
                restored.Trade(297302);
                restored.Close();
            }
            restored.OptionalJournal(card, MissionLifecycleState.Completed);
            restored.Use("BBOC");
            Assert.AreEqual(0, restored.Held(297302));
            Assert.AreEqual(cash + (redeem ? 15000 : 0), restored.Player.Stats.GetOrZero(CharacterStat.Cash));
            Assert.AreEqual(xp + (redeem ? 0 : 2080), restored.Player.Stats.GetOrZero(CharacterStat.XP));
            if (!redeem)
            {
                Assert.AreEqual(2, restored.Player.Stats.GetOrZero(CharacterStat.Level));
                Assert.AreEqual(2L, db.Dao.Stats[(int)CharacterStat.Level]);
                Assert.AreEqual(xp + 2080L, db.Dao.Stats[(int)CharacterStat.XP]);
                Assert.AreEqual(1, db.Dao.Rewards.Keys.Count(key => key.Mission.QuestId == card));
            }
            Assert.AreEqual(redeem ? 0 : 1, restored.Held(297054));
            if (redeem)
            {
                restored.Open("VUHO");
                restored.Answer("pay for passage");
                restored.Answer("Pay 15,000 credits");
                restored.Trade([], credits: 15000);
                restored.Close();
                Assert.IsTrue(MissionBits.Has(restored.Player.Stats, 430));
                restored.Depart(exerciseFailures: false);
                Assert.AreEqual(655, db.Location?.Playfield);
            }
        }
    }

    [TestMethod]
    public void OptionalPatrickRequiresAFundedSaveAndRestoresTheSavePoint()
    {
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Player.Stats.Set(CharacterStat.Cash, 0, StatDetail.Base, dirty: true);
            j.Open("OFTP");
            j.Answer("insurance scanner work");
            j.Close();
            j.Active("IT50");
            j.UseTarget(j.Native(300813), null);
            Assert.AreNotEqual(6553, j.Player.Stats.GetOrZero(CharacterStat.ResurrectDest));
            j.Open("OFTP");
            Assert.IsFalse(j.Offers("I saved"));
            j.Close();
            j.Player.Stats.Set(CharacterStat.Cash, 1000, StatDetail.Base, dirty: true);
            j.UseTarget(j.Native(300813), null);
            Assert.AreEqual(900, j.Player.Stats.GetOrZero(CharacterStat.Cash));
            j.Active("A7PR");
            Assert.AreEqual((int)QuestState.Completed, db.Dao.TemplateRows["IT50"].State);
            Assert.AreEqual(0, j.Held(303993));
            j.Save();
        }
        db = db.Restart();
        DateTime now = DateTime.UtcNow;
        using var restored = new Journey(db, ids, () => now);
        lock (restored.Zone.Tick)
        {
            Assert.AreEqual(6553, restored.Player.Stats.GetOrZero(CharacterStat.ResurrectDest));
            var savePoint = restored.Native(300813).Position;
            restored.Open("OFTP");
            restored.Answer("I saved");
            restored.Answer("another time");
            restored.Close();
            Assert.IsFalse(restored.Player.IsDead);
            Assert.AreEqual(0, restored.Held(303993));
            restored.Open("OFTP");
            restored.Answer("I saved");
            restored.Answer("begin the demonstration");
            restored.Close();
            Assert.AreEqual((int)QuestState.Active, db.Dao.TemplateRows["A7P0"].State);
            restored.Open("OFTP");
            restored.Answer("ready for the knockout");
            restored.Close();
            Assert.IsFalse(restored.Player.IsDead);
            now = now.AddSeconds(121);
            restored.Open("OFTP");
            restored.Answer("ready for the knockout");
            restored.FinishScriptedRespawn(savePoint);
            restored.Close();
            restored.Open("OFTP");
            restored.Answer("returned to the scanner");
            restored.Close();
            Assert.AreEqual(25, db.Inventory().Single(item => item.LowId == 303993).Quality);
            restored.Open("OFTP");
            Assert.IsFalse(restored.Offers("I saved"));
        }
    }

    [TestMethod]
    public void OptionalGreedyReetTradesTheLootedSwordWithoutStartingTheKingEncounter()
    {
        const string sword = "Mission:6A507704";
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Open("GRDS");
            Assert.IsFalse(j.Offers("shiny sword"));
            j.Close();
            j.LootOptionalIngredient("JNME", 297289);
            j.Open("GRDS");
            Assert.IsFalse(j.Offers("shiny sword"));
            j.Close();
            j.UseInventory(297289);
            j.UseInventory(297289);
            j.OptionalJournal(sword, MissionLifecycleState.Active);
            Assert.AreEqual(1, j.Held(297289));
            j.Save();
        }
        db = db.Restart();
        using var restored = new Journey(db, ids);
        lock (restored.Zone.Tick)
        {
            restored.Open("GRDS");
            restored.Answer("shiny sword");
            restored.Trade(297289, decline: true);
            restored.Close();
            restored.OptionalJournal(sword, MissionLifecycleState.Active);
            restored.Open("GRDS");
            restored.Answer("shiny sword");
            restored.Trade(297289);
            restored.Close();
            restored.OptionalJournal(sword, MissionLifecycleState.Completed);
            Assert.AreEqual(1, restored.Held(223381));
            Assert.AreEqual(0, restored.Held(297289));
            Assert.AreEqual(1, db.Dao.Missions.Count);
            restored.Open("GRDS");
            Assert.IsFalse(restored.Offers("shiny sword"));
        }
    }

    [TestMethod]
    public void OptionalAntonioAndSarahUseTheExistingShopAndWeaponCraftingHandlers()
    {
        var db = new Storage();
        using var j = new Journey(db, new RkDynaPrivateLootIntegrationTests.CountingIds());
        lock (j.Zone.Tick)
        {
            j.Player.Stats.Set(CharacterStat.Cash, 10000, StatDetail.Base, dirty: true);
            j.Open("BSTP");
            j.Answer("What do you do");
            j.Answer("before this");
            j.Answer("fighting ring");
            j.Answer("suppression gas");
            j.Answer("suppression levels");
            Assert.IsTrue(j.Spoken("At 100%"));
            j.Answer("lower suppression");
            j.Close();
            Assert.AreEqual(0, db.Dao.TemplateRows.Count);
            j.Open("SAGE");
            j.Answer("armor supplies");
            Assert.IsTrue(j.Spoken("wear requirements"));
            j.Close();
            j.Open("RMGL");
            Assert.IsTrue(j.Offers("show me your weapons"));
            j.Close();
            j.Open("VOEQ");
            j.Answer("upgrade a starter weapon");
            j.Answer("Oak Bo");
            Assert.IsTrue(j.Spoken("Leather Hide"));
            j.Close();
            j.Buy("VOEQ", 248306);
            j.Buy("VOEQ", 121565);
            j.LootOptionalIngredient("WTSO", 248325);
            j.CombineStarterUpgrade(248306, 248325);
            Assert.AreEqual(0, j.Held(248306));
            Assert.AreEqual(0, j.Held(248325));
            Assert.AreEqual(1, j.Held(248326));
            j.CombineStarterUpgrade(248326, 121565);
            Assert.AreEqual(1, j.Held(301071));
            Assert.AreEqual(0, j.Held(248326));
            Assert.AreEqual(0, j.Held(121565));
        }
    }
}
