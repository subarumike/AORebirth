namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Knubot;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.WorldSimulation;
using Microsoft.Extensions.DependencyInjection;
using World = AretePhaseOneTests.World;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Quests;
using Vector3 = AORebirth.Core.Vector.Vector3;

public sealed partial class AretePhaseThreeTests
{
    sealed partial class Journey
    {
        internal bool DialogueContains(string text) => Session.Sent.Skip(answerPacketOffset)
            .OfType<KnuBotAppendTextMessage>().Any(message => message.Text.Contains(text, StringComparison.Ordinal));

        internal bool ShopIsOpen => trades.TryGetSession(Player, out _);

        internal void AdvanceDialogue()
        {
            for (int second = 0; second < 4; second++)
                Pump();
        }

        internal bool FeedbackContains(string text) => Session.Sent.OfType<FormatFeedbackMessage>()
            .Any(message => message.FormattedMessage.Contains(text, StringComparison.Ordinal));
        internal void Select(string hash)
        {
            Dynel target = Actor(hash);
            Player.Position = target.Position;
            var locality = Zone.Service<PlayfieldLocality>();
            locality.ActivatePlayerVisibility(Player);
            locality.Tick(.1);
            Assert.IsTrue(locality.IsVisibleTo(target, Player), hash);
            new LookAtMessageHandler().Handle(new LookAtMessage { Identity = Player.Identity, Target = target.Identity }, Session);
        }

        internal void FinishWorldUse(string hash)
        {
            Use(hash);
            Zone.Service<ItemUseService>().Tick(30);
            Save();
        }

        internal void FireEquippedLauncher(int item, string target)
        {
            int hand = (int)WeaponSlots.Righthand;
            var mover = new ClientMoveItemToInventoryMessageHandler(moves);
            mover.Handle(new() { Identity = Player.Identity, SourceContainer = Slot(item), TargetPlacement = hand }, Session);
            moves.Tick(Zone.Field, 60);
            Assert.AreEqual(item, Player.Inventory.Equipment.Content.GetValueOrDefault(hand)?.LowId, LastError);

            var enemy = (NpcCharacter)Actor(target);
            Player.Position = enemy.Position;
            Player.Stats.Set(CharacterStat.HeavyWeapons, 1000, StatDetail.Base, dirty: true);
            new AttackMessageHandler().Handle(new AttackMessage { Identity = Player.Identity, Target = enemy.Identity }, Session);
            Assert.AreEqual(enemy.Identity, Player.FightingTarget);
            for (int i = 0; i < 32 && !enemy.IsDead; i++)
                Player.Tick(.5);
            Assert.IsTrue(enemy.IsDead, LastError);
            Assert.AreEqual(295887, enemy.LethalHit.TemplateId);
            Assert.IsTrue(WeaponAmmo.Rounds(Player.Inventory.Equipment.Content[hand]) < 5);

            mover.Handle(new()
            {
                Identity = Player.Identity,
                SourceContainer = new() { Type = IdentityType.WeaponPage, Instance = hand },
                TargetPlacement = Player.Inventory.Inventory.FindFreeSlot()
            }, Session);
            moves.Tick(Zone.Field, 60);
            Assert.AreEqual(1, Held(item));
        }

        internal void VisitSpecialInterior(int destination, int entryTemplate, int entryPacked, float exitX, float exitY, float exitZ)
        {
            var data = Zone.Service<IGameData>();
            var templates = Zone.Service<IItemTemplateCatalog>();
            var source = Zone.Field;
            using var handoff = new PlayfieldTransferTests.Fixture(manager: transportManager);
            using var room = new World((services, _) => services.AddSingleton(transportManager)
                .AddSingleton(s => new ZoneEngine_New.Core.Pets.PetService(s.GetRequiredService<Playfield>(), data, logger))
                .AddSingleton<ItemUseService>(), native: true, playfieldId: destination);
            var interior = room.Field;
            handoff.RegisterWorld(interior, flush, trades);
            var destinations = new DestinationsCatalog();
            destinations.ConfigureRoot(data.RootPath);
            using var sourceGeometry = PlayfieldWorldSimulation.Create(6553, data.GetPlayfieldGeometry(6553),
                data.GetPlayfieldMetaData(6553), destinations, data, logger, templates);
            using var interiorGeometry = PlayfieldWorldSimulation.Create(destination, data.GetPlayfieldGeometry(destination),
                data.GetPlayfieldMetaData(destination), destinations, data, logger, templates);
            Assert.IsTrue(PortalDoorLandingResolver.TryResolveLineLanding(destinations, destination,
                (byte)(entryPacked >> 16), out Vector3 arrival, out _), $"Native arrival line {entryPacked}");
            source.WorldAccess.Instance = sourceGeometry;
            interior.WorldAccess.Instance = interiorGeometry;
            var grace = typeof(PlayfieldWorldSimulation).GetNestedType("ZoneGrace", BindingFlags.NonPublic)!;
            var history = (System.Collections.IDictionary)grace.GetField("State", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            lock (grace.GetField("Sync", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!)
                history.Remove(Player.Identity.Instance);

            var portal = Native(entryTemplate);
            var session = handoff.TakeOver(source, Player, flush, trades);
            Approach(sourceGeometry, source, portal.Position);
            if (!session.IsTransferring)
            {
                UseTarget(portal, null);
                Zone.Service<ItemUseService>().Tick(30);
            }
            Assert.IsTrue(session.IsTransferring, LastError);
            handoff.Drain(source);
            handoff.Drain(interior);
            Assert.AreSame(interior, Player.Playfield);
            Assert.AreEqual(arrival.x, Player.Position.x, .1);
            Assert.AreEqual(arrival.z, Player.Position.z, .1);

            var insideSession = handoff.Reconnect(interior, Player);
            Assert.AreEqual(SessionState.InPlay, insideSession.State);
            if (destination == 7101)
            {
                handoff.Owner(interior, () =>
                {
                    var janos = (NpcCharacter)room.Spawn(room.Points.Single(point => point.HashText == "TPIB")).Single();
                    Player.Motor.PlaceOnGround(janos.Position);
                    new KnuBotOpenChatWindowMessageHandler(chat).Handle(new KnuBotOpenChatWindowMessage
                        { Identity = Player.Identity, Target = janos.Identity }, insideSession);
                    for (int i = 0; i < 10; i++)
                    {
                        ms += 100;
                        chat.Tick(interior);
                    }
                });
                var options = handoff.Packets(insideSession).Select(packet => new ZoneMessageCodec().Deserialize(packet)?.Body)
                    .OfType<KnuBotAnswerListMessage>().Last().DialogOptions;
                Assert.IsTrue(options.Any(option => option.Text.Contains("back to the landing", StringComparison.Ordinal)));
            }
            Thread.Sleep(600);
            Approach(interiorGeometry, interior, new Vector3(exitX, exitY, exitZ));
            if (!insideSession.IsTransferring)
            {
                var door = interior.GetRequiredService<DynelRegistry>().Dynels().OfType<StaticDynel>()
                    .FirstOrDefault(obj => obj.Template.Id == (destination == 8009 ? 253517 : 42131));
                if (door != null)
                {
                    UseTarget(door, null);
                    interior.GetRequiredService<ItemUseService>().Tick(30);
                }
            }
            Assert.IsTrue(insideSession.IsTransferring, LastError);
            handoff.Drain(interior);
            handoff.Drain(source);
            Assert.AreSame(source, Player.Playfield);
            Assert.IsFalse(MissionBits.Has(Player.Stats, 430));
            interior.WorldAccess.Instance = null;
            source.WorldAccess.Instance = null;

            void Approach(PlayfieldWorldSimulation geometry, Playfield world, Vector3 at)
            {
                Player.Motor.PlaceOnGround(new Vector3(at.x + 5, at.y, at.z));
                geometry.TickSoftTriggers(world, 0);
                Player.Motor.PlaceOnGround(at);
                geometry.TickSoftTriggers(world, 0);
            }
        }

        internal void FinishScriptedRespawn(Vector3 savePoint)
        {
            Assert.IsTrue(Player.IsDead, LastError);
            Player.Tick(4);
            Player.Tick(0);
            Zone.Service<QuestService>().RetryPendingRewards(Player, force: true);
            Assert.IsFalse(Player.IsDead);
            Assert.IsNotNull(Session.SamePlayfieldRespawn);
            Assert.AreEqual(savePoint.xf, Session.SamePlayfieldRespawn.xf, .05);
            Assert.AreEqual(savePoint.zf, Session.SamePlayfieldRespawn.zf, .05);
        }
    }

    [TestMethod]
    [DataRow("CNTD", Side.Clan, "Clan member")]
    [DataRow("CNTD", Side.Neutral, "Anyone can browse")]
    [DataRow("CNTD", Side.Omni, "Anyone can browse")]
    [DataRow("OITA", Side.Omni, "Omni-Tek member")]
    [DataRow("OITA", Side.Neutral, "Anyone can browse")]
    [DataRow("OITA", Side.Clan, "Anyone can browse")]
    public void SpecialFactionVendorsGreetEverySideAndRouteAreteArmorQuestions(string vendor, Side side, string greeting)
    {
        using var j = new Journey(new Storage(), new RkDynaPrivateLootIntegrationTests.CountingIds());
        lock (j.Zone.Tick)
        {
            j.Player.Stats.Set(CharacterStat.Side, (int)side);
            Assert.AreEqual(6553, j.Player.Stats.GetOrZero(CharacterStat.PlayfieldProxy));
            j.Open(vendor);
            Assert.IsTrue(j.DialogueContains(greeting));
            j.Answer("Armor upgrades?");
            j.AdvanceDialogue();
            j.Answer("I don't have any Newcomer's Armor");
            Assert.IsTrue(j.DialogueContains("Sarah Greene at the market"));
            j.Close();

            j.Open(vendor);
            j.Answer("New equipment, you say?");
            j.AdvanceDialogue();
            Assert.IsTrue(j.ShopIsOpen);
            Assert.AreEqual((int)side, j.Player.Stats.GetOrZero(CharacterStat.Side));
        }
    }

    [TestMethod]
    public void SpecialSurgeryClinicUsesExactFeeWithoutOccupyingNcuAndExpires()
    {
        using var j = new Journey(new Storage(), new RkDynaPrivateLootIntegrationTests.CountingIds());
        lock (j.Zone.Tick)
        {
            var clinic = j.Native(295742);
            int treatment = j.Player.Stats.GetOrZero(CharacterStat.Treatment);
            int usedNcu = j.Player.UsedNcu;
            j.Player.Stats.Set(CharacterStat.Cash, 4, StatDetail.Base, dirty: true);
            j.UseTarget(clinic, null);
            j.Zone.Service<ItemUseService>().Tick(30);
            Assert.AreEqual(4, j.Player.Stats.GetOrZero(CharacterStat.Cash));
            Assert.IsFalse(j.Player.TryGetBuff(157490, out _));

            j.Player.Stats.Set(CharacterStat.Cash, 10, StatDetail.Base, dirty: true);
            j.UseTarget(clinic, null);
            j.Zone.Service<ItemUseService>().Tick(30);
            j.Player.RebaseStats();
            Assert.AreEqual(5, j.Player.Stats.GetOrZero(CharacterStat.Cash));
            Assert.IsTrue(j.Player.TryGetBuff(157490, out var enhancement));
            Assert.AreEqual(90000, enhancement!.DurationCentiseconds);
            Assert.AreEqual(treatment + 100, j.Player.Stats.GetOrZero(CharacterStat.Treatment));
            Assert.AreEqual(usedNcu, j.Player.UsedNcu);
            Assert.IsTrue(j.FeedbackContains("15 minutes (or until you leave the playfield)"));

            j.UseTarget(clinic, null);
            j.Zone.Service<ItemUseService>().Tick(30);
            Assert.AreEqual(5, j.Player.Stats.GetOrZero(CharacterStat.Cash));
            NanoRuntime.Tick(j.Player, enhancement.ExpiresAtUtc.AddMilliseconds(-1));
            Assert.IsTrue(j.Player.TryGetBuff(157490, out _));
            NanoRuntime.Tick(j.Player, enhancement.ExpiresAtUtc);
            j.Player.RebaseStats();
            Assert.IsFalse(j.Player.TryGetBuff(157490, out _));
            Assert.AreEqual(treatment, j.Player.Stats.GetOrZero(CharacterStat.Treatment));
        }
    }

    [TestMethod]
    [DataRow(8009, 253517, 73545, 39.951f, 0f, 25.259f)]
    [DataRow(7101, 302452, 72637, 64.152f, 1.354f, 100.731f)]
    public void SpecialNativeDoorTravelsToRegisteredInteriorAndReturns(int destination, int entrance, int packed,
        float exitX, float exitY, float exitZ)
    {
        var db = new Storage();
        using var journey = new Journey(db, new RkDynaPrivateLootIntegrationTests.CountingIds());
        lock (journey.Zone.Tick)
            journey.VisitSpecialInterior(destination, entrance, packed, exitX, exitY, exitZ);
    }

    [TestMethod]
    public void SpecialLeetKingRequiresTreasureAndBothGifts()
    {
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Open("CMVE");
            Assert.IsFalse(j.Offers("flowers and chocolates"));
            j.Close();
            j.Open("GADP");
            j.Answer("recover your stolen treasure");
            j.Close();
            j.Active("A7K1");
            j.Kill("ROTE", credit: false);
            j.Kill("GRDS");
            j.Active("LL7T");
            Assert.AreEqual(1, j.Held(297045));
            j.Use("SPAU", 297045);
            j.Active("LL7T");
            j.Use("EJVC", 297045);
            j.Use("EJVC", 297045);
            j.Active("A7K2");
            j.Open("GADP");
            j.Answer("have your hammer");
            j.Trade(297045);
            j.Close();
            j.Active("A7K3");
            Assert.AreEqual(0, j.Held(297045));
            j.FinishWorldUse("SPAU");
            j.FinishWorldUse("SLPW");
            Assert.AreEqual(1, j.Held(297046));
            Assert.AreEqual(1, j.Held(297047));
        }

        db = db.Restart();
        using var restored = new Journey(db, ids);
        lock (restored.Zone.Tick)
        {
            restored.Active("A7K3");
            restored.Open("CMVE");
            restored.Answer("flowers and chocolates");
            restored.Trade(297047);
            restored.Close();
            restored.Active("A7K3");
            restored.Open("CMVE");
            restored.Answer("flowers and chocolates");
            restored.Trade([297047, 297046], decline: true);
            restored.Close();
            restored.Active("A7K3");
            restored.Open("CMVE");
            restored.Answer("flowers and chocolates");
            restored.Trade([297047, 297046]);
            restored.Close();
            Assert.AreEqual(0, restored.Held(297046));
            Assert.AreEqual(0, restored.Held(297047));
            Assert.AreEqual(1, restored.Held(246925) + restored.Held(246926));
            Assert.AreEqual((int)QuestState.Completed, db.Dao.TemplateRows["A7K3"].State);
            restored.Open("CMVE");
            Assert.IsFalse(restored.Offers("flowers and chocolates"));
        }
    }

    [TestMethod]
    public void SpecialClanTagConsumesOnlyTheCorrectDeviceAndAwardsTheApplication()
    {
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Player.Stats.Set(CharacterStat.Side, 2, StatDetail.Base, dirty: true);
            j.Open("FDCS");
            Assert.IsFalse(j.Offers("work for a recruit"));
            j.Close();
            j.Player.Stats.Set(CharacterStat.Side, 0, StatDetail.Base, dirty: true);
            j.Open("CAGD");
            j.Answer("about joining");
            Assert.IsTrue(j.Spoken("Ericson"));
            j.Close();
            j.Open("FDCS");
            Assert.IsFalse(j.Offers("marked the cruiser"));
            j.Answer("work for a recruit");
            j.Close();
            j.Active("SP7Z");
            Assert.AreEqual(1, j.Held(295767));
            j.Use("EJVC", 295767);
            j.Active("SP7Z");
            Assert.IsFalse(j.Zone.Registry.Dynels().OfType<NpcCharacter>().Any(npc => npc.SpawnHash == "OMPT"));
            j.Use("OIMS", 295767);
            j.Active("A7C1");
            var patrol = j.Zone.Registry.Dynels().OfType<NpcCharacter>().Single(npc => npc.SpawnHash == "OMPT");
            Assert.AreEqual(10, patrol.Stats.GetOrZero(CharacterStat.Level));
            j.Zone.Service<SpawnService>().TickObjectiveEncounters(179);
            Assert.IsNotNull(patrol.Playfield);
            j.Zone.Service<SpawnService>().TickObjectiveEncounters(2);
            Assert.IsNull(patrol.Playfield);
            j.Open("OMCN");
            Assert.IsFalse(j.Offers("job for a new recruit"));
            j.Close();
            Assert.AreEqual(0, j.Held(295767));
            j.Use("OIMS");
            j.Save();
        }

        db = db.Restart();
        using var restored = new Journey(db, ids);
        lock (restored.Zone.Tick)
        {
            restored.Active("A7C1");
            restored.Open("FDCS");
            restored.Answer("marked the cruiser");
            restored.Close();
            Assert.AreEqual((int)QuestState.Completed, db.Dao.TemplateRows["A7C1"].State);
            Assert.AreEqual(0, restored.Player.Stats.GetOrZero(CharacterStat.Side));
            Assert.AreEqual(1, restored.Held(81757));
            Assert.AreEqual(1, restored.Held(96350));
            Assert.AreEqual(2, db.Inventory().Where(row => row.LowId == 248359).Sum(row => row.StackCount));
            restored.Open("FDCS");
            Assert.IsFalse(restored.Offers("marked the cruiser"));
        }
    }

    [TestMethod]
    public void SpecialRemiRequiresEntitlementAndNativeLauncherDamageAndExpiresAfterReport()
    {
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Player.Stats.Set(CharacterStat.Expansion, 1, StatDetail.Base, dirty: true);
            j.Open("RMGL");
            Assert.IsFalse(j.Offers("field-test"));
            j.Close();
            j.Player.Stats.Set(CharacterStat.Expansion, 32, StatDetail.Base, dirty: true);
            j.Open("RMGL");
            j.Answer("field-test");
            j.Close();
            j.Active("7RM1");
            Assert.AreEqual(1, j.Held(295757));
            var marauders = j.Zone.Points.Where(point => point.HashText == "CMDI").Take(2).ToArray();
            Assert.AreEqual(2, marauders.Length);
            j.Kill(marauders[0].Key!, credit: false);
            j.Active("7RM1");
            j.FireEquippedLauncher(295757, marauders[1].Key!);
            Assert.IsTrue(((NpcCharacter)j.Actor(marauders[1].Key!)).IsDead, j.LastError);
            j.Active("7RM2");
            foreach (int nano in new[] { 223349, 223361, 215265, 223365 })
                Assert.AreEqual(1, j.Held(nano));
            j.Open("RMGL");
            j.Answer("finished the Hellfyre");
            j.Close();
            j.Active("7RM3");
            Assert.AreEqual(1, j.Held(295757));
            j.Save();
        }

        DateTime due = new DateTime(db.Dao.TemplateRows["7RM3"].AssignedAtUtcTicks, DateTimeKind.Utc).AddMinutes(1);
        db = db.Restart();
        using var restored = new Journey(db, ids, () => due.AddSeconds(1));
        lock (restored.Zone.Tick)
        {
            Assert.AreEqual(0, restored.Held(295757));
            Assert.AreEqual((int)QuestState.Expired, db.Dao.TemplateRows["7RM3"].State);
            restored.Open("RMGL");
            Assert.IsFalse(restored.Offers("field-test one"));
        }
    }

    [TestMethod]
    public void SpecialOmniRequiresTheNoticeAndAReleasedGuardAtTheActualDestination()
    {
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Player.Stats.Set(CharacterStat.Side, 1, StatDetail.Base, dirty: true);
            j.Open("OMCN");
            Assert.IsFalse(j.Offers("job for a new recruit"));
            j.Close();
            j.Player.Stats.Set(CharacterStat.Side, 0, StatDetail.Base, dirty: true);
            j.Open("OMCN");
            Assert.IsFalse(j.Offers("reached Henri"));
            j.Answer("job for a new recruit");
            j.Close();
            j.Active("WFLZ");
            var key = j.Zone.Points.First(point => point.HashText == "OIUR").Key!;
            j.Use("VAHE", 297243, selected: true);
            Assert.AreEqual(0, j.Player.OwnedPets.Count);
            j.Use(key, 297243, selected: true);
            var escort = j.Player.OwnedPets.All.Single();
            Assert.AreEqual(297247, escort.Pet?.Charm?.NanoId, j.LastError);
            j.Use(key, 297243, selected: true);
            Assert.AreEqual(1, j.Player.OwnedPets.Count);
            j.Select("VAHE");
            j.Active("WFLZ");
            NanoRuntime.Tick(escort, DateTime.UtcNow.AddSeconds(51));
            Assert.AreEqual(0, j.Player.OwnedPets.Count);
            Assert.AreEqual(1, j.Held(297243));
            j.Open("FDCS");
            Assert.IsFalse(j.Offers("work for a recruit"));
            j.Close();
            j.Save();
        }

        db = db.Restart();
        using var restored = new Journey(db, ids);
        lock (restored.Zone.Tick)
        {
            restored.Active("WFLZ");
            Assert.AreEqual(0, restored.Player.OwnedPets.Count);
            var key = restored.Zone.Points.First(point => point.HashText == "OIUR").Key!;
            restored.Use(key, 297243, selected: true);
            var escort = restored.Player.OwnedPets.All.Single();
            escort.Motor.Warp(restored.Actor("VAHE").Position);
            restored.Select("VAHE");
            Assert.AreEqual(0, restored.Held(297243));
            Assert.AreEqual(0, restored.Player.OwnedPets.Count);
            Assert.IsNull(escort.Pet);
            restored.Active("2PZ7");
            restored.Open("OMCN");
            restored.Answer("reached Henri");
            restored.Close();
            Assert.AreEqual((int)QuestState.Completed, db.Dao.TemplateRows["2PZ7"].State);
            Assert.AreEqual(1, restored.Held(81753));
            Assert.AreEqual(1, restored.Held(96349));
            Assert.AreEqual(2, db.Inventory().Where(row => row.LowId == 248360).Sum(row => row.StackCount));
            restored.Open("OMCN");
            Assert.IsFalse(restored.Offers("reached Henri"));
        }
    }

    [TestMethod]
    public void SpecialMarioRequiresTheCrowbarBeforeTheKillAndBothItemsAtTurnIn()
    {
        var db = new Storage();
        var ids = new RkDynaPrivateLootIntegrationTests.CountingIds();
        using (var j = new Journey(db, ids))
        lock (j.Zone.Tick)
        {
            j.Open("ICTA");
            j.Answer("happened to your vehicle");
            j.Close();
            j.Active("A7M1");
            j.Use("ICTA", 297052, selected: true);
            j.Active("A7M1");
            j.Use("FRAG", 297052, selected: true);
            j.Active("A7M2");
            Assert.AreEqual(j.Player.Identity, ((NpcCharacter)j.Actor("FRAG")).FightingTarget);
            j.Use("FRAG", 297052, selected: true);
            j.Kill("ROTE", credit: false);
            j.Kill("FRAG");
            j.Active("A7M3");
            Assert.AreEqual(1, j.Held(297051));
            j.Save();
        }

        db = db.Restart();
        using var restored = new Journey(db, ids);
        lock (restored.Zone.Tick)
        {
            restored.Active("A7M3");
            restored.Open("ICTA");
            restored.Answer("recovered the vehicle");
            restored.Trade(297051);
            restored.Close();
            restored.Active("A7M3");
            restored.Open("ICTA");
            restored.Answer("recovered the vehicle");
            restored.Payout(5000, 1540, () => restored.Trade([297051, 297052]));
            restored.Close();
            Assert.AreEqual(1, restored.Held(295705));
            Assert.AreEqual(0, restored.Held(297051));
            Assert.AreEqual(0, restored.Held(297052));
            restored.Open("ICTA");
            Assert.IsFalse(restored.Offers("recovered the vehicle"));
        }
    }
}
