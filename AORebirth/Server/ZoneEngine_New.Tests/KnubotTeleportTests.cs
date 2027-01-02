namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

using AORebirth.Core.GameData;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Knubot;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;
using Quaternion = AORebirth.Core.Vector.Quaternion;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed class KnubotTeleportTests
{
    [TestMethod]
    public void SelectionResolvesAnAuthoredDestination()
    {
        using var world = new Fixture();
        var errors = new List<string>();

        KnubotParser.Parsed parsed = KnubotParser.Parse("Safe travels. {teleport 501 18.25 4 21.5}", false, world.Load, errors);

        Assert.AreEqual(0, errors.Count);
        Assert.IsInstanceOfType<KnubotTeleport>(parsed.Effects.Single());
        var travel = (KnubotTeleport)parsed.Effects.Single();
        Assert.AreEqual(Fixture.DestinationId, travel.PlayfieldId);
        CheckLanding(new Vector3(travel.X, travel.Y, travel.Z));
    }

    [TestMethod]
    [DataRow("999 18.25 4 21.5")]
    [DataRow("0 18.25 4 21.5")]
    [DataRow("501 NaN 4 21.5")]
    [DataRow("501 18.25 Infinity 21.5")]
    [DataRow("501 18.25 4 -Infinity")]
    [DataRow("501 18.25 4")]
    public void RejectsUnauthoredPlayfieldOrInvalidCoordinates(string arguments)
    {
        using var world = new Fixture();
        var errors = new List<string>();

        KnubotParser.Parsed parsed = KnubotParser.Parse("{teleport " + arguments + "}", false, world.Load, errors);

        Assert.AreEqual(1, errors.Count);
        Assert.AreEqual(0, parsed.Effects.Count);
        world.AssertUnmoved();
    }

    [TestMethod]
    [DataRow("{shop} {teleport 501 18.25 4 21.5}")]
    [DataRow("{teleport 501 18.25 4 21.5} {teleport 500 1 2 3}")]
    public void RejectsOtherEffectsOnATeleportLine(string line)
    {
        using var world = new Fixture();
        var errors = new List<string>();

        KnubotParser.Parse(line, false, world.Load, errors);

        CollectionAssert.Contains(errors, "{teleport} must be the sole effect on its line.");
        world.AssertUnmoved();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RuntimeRejectsInvalidEffectWithoutChangingPlayer(bool invalidPlayfield)
    {
        using var world = new Fixture();
        var effect = new KnubotTeleport(invalidPlayfield ? 999 : Fixture.DestinationId,
            invalidPlayfield ? 18.25f : float.NaN, 4, 21.5f);

        Assert.IsFalse(world.Apply(effect));
        world.AssertUnmoved();
    }

    [TestMethod]
    public void SamePlayfieldUsesTheIntrazoneTeleportAndClearsReturn()
    {
        using var world = new Fixture();

        Assert.IsTrue(world.Apply(new KnubotTeleport(Fixture.SourceId, 18.25f, 4, 21.5f)));

        Assert.AreEqual(1, world.Session.IntrazoneMoves);
        Assert.AreEqual(Fixture.SourceId, world.Session.IntrazoneKey);
        Assert.AreEqual(0, world.Session.TransferRequests);
        CheckLanding(world.Player.Position);
        CheckLanding(world.Session.Landing!);
        world.AssertReturnCleared();
    }

    [TestMethod]
    [DataRow("500 501 1 2 3 0 0 0 0")]
    [DataRow("500 500 1 2 3 0 0 0 1")]
    [DataRow("999 501 1 2 3 0 0 0 1")]
    [DataRow("500 999 1 2 3 0 0 0 1")]
    [DataRow("500 501 1 2 3 0 NaN 0 1")]
    public void RejectsInvalidSourceBoundTransport(string arguments)
    {
        using var world = new Fixture();
        var errors = new List<string>();
        KnubotParser.Parse("{teleport " + arguments + "}", false, world.Load, errors);
        Assert.IsTrue(errors.Count > 0);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ZyvaniaCapturedDialogueTransfersOnceAndOnlyOnConsent(bool reconnect)
    {
        using var world = new Fixture(zyvania: true);
        world.OpenDialogue();
        var session = world.Session;
        if (reconnect)
        {
            session.Close();
            session = new RecordingSession();
            world.Player.Session = session;
            session.BindPlayer(world.Player);
            world.Service.TryAnswer(world.Session, world.Npc.Identity, 0);
            Assert.AreEqual(0, world.Session.TransferRequests);
            Assert.IsTrue(world.Service.TryOpen(session, world.Npc.Identity));
            world.AdvanceDialogue();
        }

        foreach (int reply in new[] { 0, 0, 0, 4, 0 })
        {
            Assert.AreEqual(0, session.TransferRequests);
            Assert.IsTrue(world.Service.TryAnswer(session, world.Npc.Identity, reply));
            world.AdvanceDialogue();
        }

        Assert.AreEqual(1, session.TransferRequests);
        Assert.AreEqual(716, session.Destination!.Identity.Instance);
        Assert.AreEqual(808, session.Landing!.xf, 0.001);
        Assert.AreEqual(11.66283, session.Landing.yf, 0.001);
        Assert.AreEqual(2823, session.Landing.zf, 0.001);
        Assert.AreEqual(-0.9645079, session.Heading!.y, 0.00001);
        Assert.AreEqual(0.2640538, session.Heading.w, 0.00001);
        Assert.IsFalse(world.Service.HasSession(world.Player));
        Assert.IsFalse(world.Service.TryAnswer(session, world.Npc.Identity, 0));
        Assert.AreEqual(1, session.TransferRequests);
        world.AssertReturnCleared();
    }

    [TestMethod]
    public void ZyvaniaRejectsWrongPlayfieldOutOfRangeAndGoodbye()
    {
        using var world = new Fixture(zyvania: true);
        var travel = world.Service.Catalog.LoadedScripts()["teleport-test"].Lines.Values
            .SelectMany(line => line.Effects).OfType<KnubotTeleport>().Single();
        Assert.IsFalse(world.Apply(travel with { SourceId = 500 }));
        world.OpenDialogue();
        Assert.IsTrue(world.Answer(1));
        world.AdvanceDialogue();
        world.Player.Position = new Vector3(100, 0, 100);
        Assert.IsFalse(world.Apply(travel));
        Assert.AreEqual(0, world.Session.TransferRequests);
        Assert.AreEqual(321, world.Player.Stats.GetOrZero(CharacterStat.ExternalPlayfieldInstance));
        Assert.AreEqual(654, world.Player.Stats.GetOrZero(CharacterStat.ExternalDoorInstance));
    }

    [TestMethod]
    public void AcceptedCrossPlayfieldTravelClosesConversationExactlyOnce()
    {
        using var world = new Fixture();
        world.OpenDialogue();

        Assert.IsTrue(world.Answer(0));
        world.Answer(0); // A repeat while the line is still finishing.
        world.AdvanceDialogue();

        Assert.AreSame(world.Destination, world.Session.Destination);
        Assert.AreEqual(1, world.Session.TransferRequests);
        Assert.AreEqual(0, world.Session.IntrazoneMoves);
        CheckLanding(world.Session.Landing!);
        world.AssertReturnCleared();
        Assert.IsFalse(world.Service.HasSession(world.Player));
        Assert.IsFalse(world.Answer(0));
        Assert.AreEqual(1, world.Session.TransferRequests);

        KnuBotCloseChatWindowMessage closed = world.Session.Messages.OfType<KnuBotCloseChatWindowMessage>().Single();
        Assert.AreEqual(world.Player.Identity, closed.Identity);
        Assert.AreEqual(world.Npc.Identity, closed.Target);
        Assert.AreEqual(0, closed.Seconds);
        Assert.AreEqual((short)2, closed.Unknown1);
        Assert.AreEqual(1, world.Session.Messages.OfType<KnuBotAnswerListMessage>().Count(),
            "The teleport closes the old line instead of showing its following replies.");
        Assert.IsFalse(world.Session.Messages.OfType<KnuBotAppendTextMessage>()
            .Any(message => message.Text.Contains("Stale line text", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void ARejectedTransferDoesNotClearReturnOrCloseAsAccepted()
    {
        using var world = new Fixture();
        world.Session.AcceptTransfer = false;
        world.OpenDialogue();

        Assert.IsTrue(world.Answer(0));
        world.AdvanceDialogue();

        Assert.AreEqual(1, world.Session.TransferRequests);
        Assert.IsNull(world.Session.Destination);
        world.AssertUnmoved(expectedRequests: 1);
        Assert.IsTrue(world.Session.Messages.OfType<KnuBotAppendTextMessage>()
            .Any(message => message.Text.Contains("Travel unavailable", StringComparison.Ordinal)));
        Assert.AreEqual(7, world.Session.Messages.OfType<KnuBotCloseChatWindowMessage>().Single().Seconds);
    }

    [TestMethod]
    public void DeferredTravelClosesTheConversationBeforeTheDestinationLoads()
    {
        using var world = new Fixture();
        TaskCompletionSource<Playfield> load = world.PauseDestinationLoad();
        world.OpenDialogue();

        Assert.IsTrue(world.Answer(0));
        world.AdvanceDialogue();

        Assert.IsFalse(world.Service.HasSession(world.Player));
        Assert.AreEqual(0, world.Session.Messages.OfType<KnuBotCloseChatWindowMessage>().Single().Seconds);
        world.AssertUnmoved();
        Assert.IsFalse(world.Answer(0));
        Assert.IsFalse(world.Apply(new KnubotTeleport(Fixture.DestinationId, 18.25f, 4, 21.5f)),
            "Another request cannot supersede the pending destination load.");
        world.AssertUnmoved();

        world.CompleteDestinationLoad(load);
        Assert.AreEqual(1, world.Session.TransferRequests);
        Assert.AreSame(world.Destination, world.Session.Destination);
        CheckLanding(world.Session.Landing!);
        world.AssertReturnCleared();
    }

    [TestMethod]
    [DataRow("disconnect")]
    [DataRow("death")]
    [DataRow("quarantine")]
    [DataRow("ownership")]
    public void DeferredTravelRejectsAPlayerThatNoLongerOwnsTheMove(string changedState)
    {
        using var world = new Fixture();
        TaskCompletionSource<Playfield> load = world.PauseDestinationLoad();
        var travel = new KnubotTeleport(Fixture.DestinationId, 18.25f, 4, 21.5f);

        Assert.IsTrue(world.Apply(travel));
        world.ChangeState(changedState);
        Assert.IsFalse(world.Apply(travel));
        world.CompleteDestinationLoad(load);

        world.AssertUnmoved();
    }

    [TestMethod]
    [DataRow("request")]
    [DataRow("tick")]
    [DataRow("access")]
    [DataRow("despawn")]
    public void JeffersonOffersTheClinicQuoteWithoutGrantingAccess(string finish)
    {
        string root = Environment.GetEnvironmentVariable("AO_REBIRTH_RUNTIME_CATALOG_VALIDATION_ROOT")
            ?? GameDataPaths.ResolveRuntimeRoot();
        string script = File.ReadAllText(Path.Combine(root, KnubotCatalog.DirectoryName, "DrJefferson.json"));
        using var world = new Fixture(dialogue: script, spawnHash: "DRJE");
        world.Player.Stats.Set(CharacterStat.Cash, 27_000_000);
        world.OpenDialogue();
        var open = world.Session.Messages.OfType<KnuBotOpenChatWindowMessage>().Single();
        Assert.AreEqual(0, open.Unknown2);
        Assert.AreEqual(0, open.Unknown3);
        Assert.AreEqual("Yes? ", world.Session.Messages.OfType<KnuBotAppendTextMessage>().Single().Text);
        CollectionAssert.AreEqual(new[] { "Who are you?", "How can I get into the Clinique Plastique?", "Goodbye" },
            world.Session.Messages.OfType<KnuBotAnswerListMessage>().Single().DialogOptions.Select(x => x.Text).ToArray());

        Assert.IsTrue(world.Answer(1));
        world.AdvanceDialogue();
        Assert.AreEqual("Because we can't allow too many users in the clinic at the same time, I will give access "
            + "when there is room for it.  However, the easy road to perfection isn't without a price.  "
            + "25,000,000 credits to be exact. ", world.Session.Messages.OfType<KnuBotAppendTextMessage>().Last().Text);
        CollectionAssert.AreEqual(new[] { "That's fine, I would like to get access!", "Who are you?", "Goodbye" },
            world.Session.Messages.OfType<KnuBotAnswerListMessage>().Last().DialogOptions.Select(x => x.Text).ToArray());

        if (finish == "access")
        {
            Assert.IsTrue(world.Answer(0));
            world.AssertUnmoved();
        }
        else
        {
            world.Player.Position = new Vector3(40, 0, 40);
            if (finish == "despawn")
                world.Player.Playfield!.GetRequiredService<DynelRegistry>().Unregister(world.Npc.Identity);
            if (finish == "request")
                Assert.IsTrue(world.Service.TryClose(world.Session, world.Npc.Identity));
        }
        world.AdvanceDialogue();
        var close = world.Session.Messages.OfType<KnuBotCloseChatWindowMessage>().Single();
        if (finish is "request" or "tick")
        {
            Assert.AreEqual(5, close.Seconds);
            Assert.AreEqual("You are too far away from Dr. Jefferson to continue this conversation.", close.Text);
        }
        else
            Assert.AreEqual(string.Empty, close.Text);

        Assert.AreEqual(27_000_000, world.Player.Stats.GetOrZero(CharacterStat.Cash));
        Assert.IsFalse(world.Service.HasSession(world.Player));
        Assert.IsFalse(world.Answer(0));
        Assert.IsFalse(world.Service.TryClose(world.Session, world.Npc.Identity));
    }

    [TestMethod]
    public void OutOfRangeMustBeACloseOnlyLine()
    {
        using var world = new Fixture();
        var catalog = new KnubotCatalog(world.Load.GameData, world.Load.Quests, world.Load.Items, new StubLogger());
        const string broken = """
            {
              "Npcs": ["Test"], "Openers": [{"Say":"greeting"}], "OutOfRange": "greeting",
              "Lines": {"greeting": {"Text":"Unexpected dialogue.{close 5}"}}
            }
            """;
        Assert.IsTrue(catalog.Check("test", broken).Any(error => error.Contains("OutOfRange", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void OrdinaryDialogueStillRendersAndClosesWithItsOwnDelay()
    {
        using var world = new Fixture();
        world.Player.Name = "Test";
        world.OpenDialogue();
        Assert.IsTrue(world.Answer(1));
        world.AdvanceDialogue();

        Assert.IsTrue(world.Session.Messages.OfType<KnuBotAppendTextMessage>()
            .Any(message => message.Text.Contains("Hello Test.", StringComparison.Ordinal)));
        Assert.AreEqual(5, world.Session.Messages.OfType<KnuBotCloseChatWindowMessage>().Single().Seconds);
        world.AssertUnmoved();
    }

    [TestMethod]
    [DataRow("open")]
    [DataRow("trade")]
    [DataRow("missing")]
    public void KnubotRangeClosesThePreviousWindowBeforeTheNextInboundRequest(string request)
    {
        using var world = new Fixture();
        world.OpenDialogue();
        world.Player.Position = new Vector3(40, 0, 40);
        var next = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 3 }, new StubItemBuilder())
        {
            Playfield = world.Player.Playfield, Position = new Vector3(41, 0, 41),
            SpawnHash = world.Npc.SpawnHash
        };
        if (request != "missing")
        {
            next.Playfield!.GetRequiredService<DynelRegistry>().Register(next);
        }

        // The playfield drains both movement and interactions before the next conversation tick.
        world.Session.Messages.Clear();
        bool handled = request == "trade" ? world.Service.TryStartTrade(world.Session, next.Identity)
            : world.Service.TryOpen(world.Session, next.Identity);
        Assert.AreEqual(request != "missing", handled);
        var close = world.Session.Messages.OfType<KnuBotCloseChatWindowMessage>().Single();
        Assert.AreSame(close, world.Session.Messages[0]);
        Assert.AreEqual(world.Npc.Identity, close.Target);
        Assert.AreEqual(5, close.Seconds);
        if (handled)
        {
            Assert.AreEqual(next.Identity, world.Session.Messages.OfType<KnuBotOpenChatWindowMessage>().Single().Target);
        }
        world.AdvanceDialogue();
        Assert.AreEqual(handled, world.Service.HasSession(world.Player));
        Assert.AreEqual(1, world.Session.Messages.OfType<KnuBotCloseChatWindowMessage>().Count());
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public void KnubotRangeClosesTheDialogueAndCategoryShopOnDepartureOrDespawn(bool despawn, bool specialist)
    {
        using var world = new Fixture(specialist: specialist);
        var field = world.Player.Playfield!;
        var registry = field.GetRequiredService<DynelRegistry>();
        var other = TestWorld.CreatePlayer(4);
        other.Playfield = field;
        other.Position = world.Player.Position;
        var second = new RecordingSession();
        second.BindPlayer(other);
        other.Session = second;
        registry.Register(other);
        world.OpenDialogue();
        Assert.IsTrue(world.Service.TryOpen(second, world.Npc.Identity));
        world.AdvanceDialogue();
        var pane = world.OpenCategory(specialist);
        Assert.AreEqual(1, pane.Stock.OpenTrades);
        Assert.AreEqual(pane.ShopIdentity, world.Session.Messages.OfType<VendingMachineFullUpdateMessage>().Single().Identity);
        world.Trades.Tick(field, .05);
        Assert.IsTrue(world.Trades.TryGetSession(world.Player, out _));
        if (despawn)
        {
            registry.Unregister(world.Npc.Identity);
        }
        else
        {
            world.Player.Position = new Vector3(40, 0, 40);
        }
        for (int i = 0; i < 2; i++)
        {
            world.Trades.Tick(field, .05);
            world.AdvanceDialogue();
        }
        Assert.IsFalse(world.Trades.TryGetSession(world.Player, out _));
        Assert.IsFalse(world.Service.HasSession(world.Player));
        Assert.AreEqual(0, pane.Stock.OpenTrades);
        Assert.AreEqual(1, world.Session.Messages.OfType<TradeMessage>().Count(m => m.Action == TradeAction.Decline));
        Assert.AreEqual(pane.ShopIdentity, world.Session.Messages.OfType<DespawnMessage>().Single().Identity);
        Assert.AreEqual(despawn ? 0 : 5, world.Session.Messages.OfType<KnuBotCloseChatWindowMessage>().Single().Seconds);
        Assert.AreEqual(!despawn, world.Service.HasSession(other));
        Assert.AreEqual(despawn ? 1 : 0, second.Messages.OfType<KnuBotCloseChatWindowMessage>().Count());
        Assert.IsFalse(second.Messages.OfType<TradeMessage>().Any());
    }

    [TestMethod]
    [DataRow("general", "tick")]
    [DataRow("doctor", "request")]
    [DataRow("doctor", "accept")]
    public void SpecialistRangeClosesBothPanesOnceAndCanReopen(string category, string first)
    {
        using var world = new Fixture(specialist: true);
        var field = world.Player.Playfield!;
        world.OpenDialogue();
        var pane = world.OpenCategory(true, category);
        Assert.AreEqual(1, pane.Stock.OpenTrades);
        world.Session.Messages.Clear();
        var npc = world.Npc;
        var edge = npc.Position.x + 5 + npc.GetCollisionRadius() + world.Player.GetCollisionRadius();
        world.Player.Position = new Vector3(edge, npc.Position.y, npc.Position.z);
        world.Trades.Tick(field, .05);
        world.AdvanceDialogue();
        Assert.IsTrue(world.Service.HasSession(world.Player));
        Assert.IsTrue(world.Trades.TryGetSession(world.Player, out _));

        world.Player.Position = new Vector3(edge + .1, npc.Position.y, npc.Position.z);
        if (first == "request")
            Assert.IsTrue(world.Service.TryClose(world.Session, npc.Identity));
        if (first == "accept")
            world.Trades.Handle(world.Player, new TradeMessage { Action = TradeAction.Accept });
        if (first != "tick")
            Assert.IsFalse(world.Trades.TryGetSession(world.Player, out _));
        world.Trades.Tick(field, .05);
        world.AdvanceDialogue();
        Assert.IsFalse(world.Service.TryClose(world.Session, npc.Identity));
        Assert.IsFalse(world.Service.HasSession(world.Player));
        Assert.AreEqual(0, pane.Stock.OpenTrades);
        var frames = world.Session.Messages.Where(m => m is TradeMessage or DespawnMessage or KnuBotCloseChatWindowMessage).ToArray();
        Assert.AreEqual(3, frames.Length);
        Assert.AreEqual(TradeAction.Decline, ((TradeMessage)frames[0]).Action);
        Assert.AreEqual(pane.ShopIdentity, ((DespawnMessage)frames[1]).Identity);
        var codec = new ZoneMessageCodec();
        var bytes = codec.Serialize(frames[2], 0, world.Player.Identity.Instance);
        Assert.AreEqual("270A4C62", Convert.ToHexString(bytes, 16, 4));
        Assert.AreEqual("0000000500000000", Convert.ToHexString(bytes, 39, 8));
        var close = (KnuBotCloseChatWindowMessage)codec.Deserialize(bytes)!.Body;
        Assert.AreEqual(world.Player.Identity, close.Identity);
        Assert.AreEqual(npc.Identity, close.Target);
        Assert.AreEqual(2, close.Unknown1);

        world.Session.Messages.Clear();
        world.Player.Position = npc.Position;
        world.OpenDialogue();
        Assert.IsTrue(world.Answer(category == "doctor" ? 4 : 0));
        world.AdvanceDialogue();
        Assert.AreEqual(1, pane.Stock.OpenTrades);
        Assert.IsFalse(world.Session.Messages.OfType<KnuBotCloseChatWindowMessage>().Any());
    }

    [TestMethod]
    [DataRow("death")]
    [DataRow("disconnect")]
    [DataRow("transfer")]
    [DataRow("replacement")]
    public void SpecialistRangeCleanupIsBoundToTheOpeningSession(string cause)
    {
        using var world = new Fixture(specialist: true);
        var field = world.Player.Playfield!;
        world.OpenDialogue();
        var pane = world.OpenCategory(true);
        var replacement = new RecordingSession();
        world.Session.Messages.Clear();
        if (cause == "transfer")
            world.Player.Playfield = world.Destination;
        else if (cause == "replacement")
        {
            world.Player.Session = replacement;
            replacement.BindPlayer(world.Player);
        }
        else
            world.ChangeState(cause);
        world.Trades.Tick(field, .05);
        world.AdvanceDialogue();
        Assert.IsFalse(world.Service.HasSession(world.Player));
        Assert.IsFalse(world.Trades.TryGetSession(world.Player, out _));
        Assert.AreEqual(0, pane.Stock.OpenTrades);
        Assert.IsEmpty(replacement.Messages);
        Assert.AreEqual(cause == "death" ? 1 : 0, world.Session.Messages.OfType<KnuBotCloseChatWindowMessage>().Count());
        Assert.AreEqual(cause == "death" ? 1 : 0, world.Session.Messages.OfType<TradeMessage>().Count(m => m.Action == TradeAction.Decline));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void KnubotRangeDoesNotSendStaleCloseToReconnectedOrTransferredSession(bool transfer)
    {
        using var world = new Fixture();
        world.OpenDialogue();
        var replacement = new RecordingSession();
        if (transfer)
        {
            world.Player.Playfield = world.Destination;
        }
        else
        {
            world.Session.Close();
            world.Player.Session = replacement;
            replacement.BindPlayer(world.Player);
            Assert.IsTrue(world.Service.TryOpen(replacement, world.Npc.Identity));
        }
        world.AdvanceDialogue();
        Assert.AreEqual(!transfer, world.Service.HasSession(world.Player));
        Assert.IsFalse(world.Session.Messages.OfType<KnuBotCloseChatWindowMessage>().Any());
        Assert.IsFalse(replacement.Messages.OfType<KnuBotCloseChatWindowMessage>().Any());
    }

    [TestMethod]
    [TestCategory("OwnedArrivalHallContent")]
    public void ApprovedArrivalHallFilesResolveThroughTheirProductionCatalogs()
    {
        string? root = Environment.GetEnvironmentVariable("AO_REBIRTH_ARRIVAL_HALL_VALIDATION_ROOT");
        if (string.IsNullOrWhiteSpace(root))
            Assert.Inconclusive("Set AO_REBIRTH_ARRIVAL_HALL_VALIDATION_ROOT to the selected, owner-verified GameData.");

        var logger = new StubLogger();
        var data = new GameDataStore(logger, teleportDestinations: null, root!);
        var catalog = new KnubotCatalog(data, new QuestCatalog(data, logger), new StubCatalog(), logger);
        IReadOnlyDictionary<string, KnubotScript> scripts = catalog.LoadedScripts();
        foreach (string scriptName in new[] { "ICCImmigrationOfficer", "PioneerHistorian" })
        {
            string json = File.ReadAllText(Path.Combine(root!, KnubotCatalog.DirectoryName, scriptName + ".json"));
            IReadOnlyList<string> problems = catalog.Check(scriptName, json);
            Assert.AreEqual(0, problems.Count, string.Join("; ", problems));
            Assert.IsTrue(scripts.TryGetValue(scriptName, out KnubotScript? script));
            KnubotTeleport[] choices = script!.Lines.Values.SelectMany(line => line.Effects).OfType<KnubotTeleport>().ToArray();
            Assert.AreEqual(3, choices.Length);
            Assert.AreEqual(3, choices.Select(choice => choice.PlayfieldId).Distinct().Count());
            foreach (KnubotTeleport choice in choices)
                Assert.IsNotNull(data.GetPlayfieldMetaData(choice.PlayfieldId));
        }

        Assert.IsNull(data.RespawnContent.StartLocationError);
        Assert.IsTrue(data.RespawnContent.StartPlayfieldId > 0);
        Assert.IsNotNull(data.GetPlayfieldMetaData(data.RespawnContent.StartPlayfieldId));
        Assert.AreEqual(3, data.RespawnContent.StartPosition.Length);
        Assert.IsTrue(data.RespawnContent.StartPosition.All(float.IsFinite));
    }

    static void CheckLanding(Vector3 position)
    {
        Assert.AreEqual(18.25, position.x);
        Assert.AreEqual(4.0, position.y);
        Assert.AreEqual(21.5, position.z);
    }

    sealed class Fixture : IDisposable
    {
        sealed class NoIndependentFlush : ICharacterCoalesceCommit
        {
            public void Persist(IReadOnlyList<ItemInstanceRecord> inserts, IReadOnlyList<ItemLocationUpdate> updates,
                int characterId, IReadOnlyList<int> uploadedNanoIds, IReadOnlyList<ActiveNanoRecord>? activeNanos,
                IReadOnlyList<SkillLockRecord>? skillLocks)
                => throw new InvalidOperationException("Closing an empty shop should not persist an inventory change.");
        }

        InventoryFlushService? _shopFlush;
        internal const int SourceId = 500;
        internal const int DestinationId = 501;
        const int SavedPlayfield = 321;
        const int SavedDoor = 654;

        readonly string _root = Path.Combine(Path.GetTempPath(), "aor-knubot-teleport-" + Guid.NewGuid().ToString("N"));
        readonly StubLogger _logger = new();
        readonly StubItemBuilder _items = new();
        readonly StubCatalog _catalog = new();
        readonly PlayfieldManager _manager = Blank<PlayfieldManager>();
        readonly Dictionary<int, Playfield> _loaded = new();
        readonly ConcurrentDictionary<int, Lazy<Task<Playfield>>> _building = new();
        readonly Lock _managerLock = new();
        readonly List<ServiceProvider> _providers = new();
        readonly PlayfieldInboundQueue _sourceQueue = new();
        readonly Lock _sourceTick = new();
        readonly Playfield _source;
        readonly KnubotEffectServices _effects;
        readonly StubGameData _data;
        long _milliseconds = 1000;

        internal Fixture(bool zyvania = false, bool specialist = false, string? dialogue = null, string? spawnHash = null)
        {
            string dialogueRoot = Directory.CreateDirectory(Path.Combine(_root, KnubotCatalog.DirectoryName)).FullName;
            int origin = specialist ? 567 : zyvania ? 655 : SourceId;
            int destination = zyvania ? 716 : DestinationId;
            string script = Path.Combine(dialogueRoot, "teleport-test.json");
            if (zyvania || specialist)
            {
                string root = Environment.GetEnvironmentVariable("AO_REBIRTH_RUNTIME_CATALOG_VALIDATION_ROOT")
                    ?? GameDataPaths.ResolveRuntimeRoot();
                File.Copy(Path.Combine(root, KnubotCatalog.DirectoryName,
                    specialist ? "NanoEnhancementSpecialist.json" : "ZyvaniaBagh.json"), script);
            }
            else
                File.WriteAllText(script, dialogue ?? """
                {
                  "Npcs": ["TeleportTestNpc"],
                  "TradeRefused": "failure",
                  "Openers": [{"Say": "start"}],
                  "Replies": {
                    "travel": {"Text": "Travel", "Goto": "travel"},
                    "stay": {"Text": "Stay", "Goto": "stay"}
                  },
                  "Lines": {
                    "start": {"Text": "Choose a destination.", "Replies": ["travel", "stay"]},
                    "travel": {
                      "Text": "Safe travels. {teleport 501 18.25 4 21.5} Stale line text.",
                      "Replies": ["stay"], "Fail": "failure"
                    },
                    "stay": {"Text": "Hello {name}. {close 5}"},
                    "failure": {"Text": "Travel unavailable. {close 7}"}
                  }
                }
                """);
            _data = new StubGameData(HashItemCatalog.Parse("{}"), rootPath: _root)
            {
                AuthoredPlayfieldMetadata = new Dictionary<int, PlayfieldMetaData>
                {
                    [origin] = new() { PlayfieldId = origin },
                    [destination] = new() { PlayfieldId = destination }
                }
            };
            Set(_manager, "_sync", _managerLock);
            Set(_manager, "_playersByCharacterId", new Dictionary<int, Player>());
            Set(_manager, "_playfields", _loaded);
            Set(_manager, "_building", _building);
            Set(_manager, "_pendingMoveByCharacter", new ConcurrentDictionary<int, int>());
            Set(_manager, "_logger", _logger);

            var trades = Blank<TradeService>();
            Set(trades, "_gate", new object());
            Set(trades, "_byPlayer", new Dictionary<int, TradeSession>());
            Set(trades, "_logger", _logger);
            Set(trades, "_catalog", _catalog);
            _effects = new KnubotEffectServices(null!, null!, null!, trades, null!);

            _source = World(origin, _sourceTick, _sourceQueue);
            Destination = World(destination, new Lock(), new PlayfieldInboundQueue());
            _loaded.Add(origin, _source);
            _loaded.Add(destination, Destination);

            Player = TestWorld.CreatePlayer(1);
            Player.Playfield = _source;
            Player.Position = new Vector3(1, 0, 1);
            Player.Stats.Set(CharacterStat.ExternalPlayfieldInstance, SavedPlayfield);
            Player.Stats.Set(CharacterStat.ExternalDoorInstance, SavedDoor);
            Player.Session = Session;
            Session.BindPlayer(Player);
            _manager.RegisterPlayer(Player);

            Npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 2 }, _items)
            {
                Name = "Travel guide",
                SpawnHash = specialist ? "NESP" : zyvania ? "ZYBA" : spawnHash ?? "TeleportTestNpc",
                Playfield = _source,
                Position = new Vector3(2, 0, 2)
            };
            DynelRegistry registry = _source.GetRequiredService<DynelRegistry>();
            registry.Register(Player);
            registry.Register(Npc);
            var quests = new QuestCatalog(_data, _logger);
            Load = new KnubotLoadContext(quests, _data, _catalog);
            var catalog = new KnubotCatalog(_data, quests, _catalog, _logger);
            Service = new KnubotService(catalog, _effects, _logger, () => _milliseconds);
        }

        internal Player Player { get; }
        internal NpcCharacter Npc { get; }
        internal Playfield Destination { get; }
        internal RecordingSession Session { get; } = new();
        internal KnubotLoadContext Load { get; }
        internal KnubotService Service { get; }
        internal TradeService Trades => _effects.Trades;

        internal VendingMachine OpenCategory(bool specialist = false, string category = "general")
        {
            _shopFlush ??= new InventoryFlushService(new Lazy<PlayfieldManager>(() => _manager), new NoIndependentFlush(), _logger);
            Set(Trades, "_flush", _shopFlush);
            var shop = new VendingMachine(new Identity { Type = IdentityType.VendingMachine, Instance = 10 },
                new ItemTemplate { Id = 43579, Quality = 1 }) { Playfield = _source };
            shop.Stock.SetConfiguredSnapshot([new ShopStockSlot(223373, 223373, 25, serviceNanoId: 223372)]);
            Npc.AttachNanoServiceShops(new Dictionary<string, VendingMachine> { [category] = shop });
            _source.GetRequiredService<NpcContentActivationService>().Bind(Npc,
                new NpcContentBinding("test", "test", Npc.SpawnHash!, _source.ResourceId, HasVendor: true));
            if (specialist)
            {
                Assert.IsTrue(Answer(category == "doctor" ? 4 : 0));
                AdvanceDialogue();
                return shop;
            }
            new KnubotOpenShop("general").Apply(new KnubotContext(Player, Npc,
                Service.Catalog.LoadedScripts()["teleport-test"], true, null!), _effects);
            return shop;
        }

        internal bool Apply(KnubotTeleport effect)
        {
            lock (_sourceTick)
                return KnubotEffect.TryApply(effect, new KnubotContext(Player, Npc,
                    Service.Catalog.LoadedScripts()["teleport-test"], false, null!), _effects);
        }

        internal bool Answer(int reply)
        {
            lock (_sourceTick)
                return Service.TryAnswer(Session, Npc.Identity, reply);
        }

        internal void OpenDialogue()
        {
            lock (_sourceTick)
                Assert.IsTrue(Service.TryOpen(Session, Npc.Identity));
            AdvanceDialogue();
            Assert.AreEqual(1, Session.Messages.OfType<KnuBotAnswerListMessage>().Count());
        }

        internal void AdvanceDialogue()
        {
            for (int i = 0; i < 8; i++)
            {
                _milliseconds += 20;
                lock (_sourceTick)
                    Service.Tick(_source);
            }
        }

        internal TaskCompletionSource<Playfield> PauseDestinationLoad()
        {
            var load = new TaskCompletionSource<Playfield>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_managerLock)
                _loaded.Remove(DestinationId);
            Assert.IsTrue(_building.TryAdd(DestinationId, new Lazy<Task<Playfield>>(() => load.Task)));
            return load;
        }

        internal void CompleteDestinationLoad(TaskCompletionSource<Playfield> load)
        {
            lock (_managerLock)
                _loaded.Add(DestinationId, Destination);
            load.SetResult(Destination);
            Assert.IsTrue(SpinWait.SpinUntil(() => _sourceQueue.HasPendingItems, TimeSpan.FromSeconds(5)),
                "The production playfield manager should dispatch the deferred request back to the source owner.");
            lock (_sourceTick)
                _sourceQueue.Drain(null!, null!, _source);
        }

        internal void ChangeState(string changedState)
        {
            switch (changedState)
            {
                case "disconnect":
                    Session.Close();
                    Session.UnbindPlayer();
                    Player.Session = null;
                    break;
                case "death":
                    typeof(Character).GetField("_deathNotified", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Player, true);
                    break;
                case "quarantine":
                    Player.QuarantinePersistence();
                    break;
                case "ownership":
                    _manager.UnregisterPlayer(Player);
                    break;
                default:
                    throw new AssertFailedException(changedState);
            }
        }

        internal void AssertUnmoved(int expectedRequests = 0)
        {
            Assert.AreEqual(expectedRequests, Session.TransferRequests);
            Assert.AreEqual(0, Session.IntrazoneMoves);
            Assert.AreSame(_source, Player.Playfield);
            Assert.AreEqual(1.0, Player.Position.x);
            Assert.AreEqual(0.0, Player.Position.y);
            Assert.AreEqual(1.0, Player.Position.z);
            Assert.AreEqual(SavedPlayfield, Player.Stats.GetOrZero(CharacterStat.ExternalPlayfieldInstance));
            Assert.AreEqual(SavedDoor, Player.Stats.GetOrZero(CharacterStat.ExternalDoorInstance));
        }

        internal void AssertReturnCleared()
        {
            Assert.AreEqual(0, Player.Stats.GetOrZero(CharacterStat.ExternalPlayfieldInstance));
            Assert.AreEqual(0, Player.Stats.GetOrZero(CharacterStat.ExternalDoorInstance));
        }

        Playfield World(int id, Lock tick, PlayfieldInboundQueue queue)
        {
            var world = Blank<Playfield>();
            var registry = new DynelRegistry();
            var locality = new PlayfieldLocality(id, null);
            ServiceProvider provider = new ServiceCollection().AddSingleton<IGameData>(_data)
                .AddSingleton(_manager).AddSingleton(registry).AddSingleton(locality).AddSingleton(new WorldSimulationAccess())
                .AddSingleton(new NpcContentActivationService(world, registry, locality, _items, _catalog)).BuildServiceProvider();
            _providers.Add(provider);
            Set(world, "<Identity>k__BackingField", new Identity { Type = IdentityType.Playfield2, Instance = id });
            Set(world, "_serviceProvider", provider);
            Set(world, "_playfieldManager", _manager);
            Set(world, "_lifecycleSync", new Lock());
            Set(world, "_tickSync", tick);
            Set(world, "_inbound", queue);
            return world;
        }

        public void Dispose()
        {
            _shopFlush?.Dispose();
            foreach (ServiceProvider provider in _providers)
                provider.Dispose();
            File.Delete(Path.Combine(_root, KnubotCatalog.DirectoryName, "teleport-test.json"));
            Directory.Delete(Path.Combine(_root, KnubotCatalog.DirectoryName));
            Directory.Delete(_root);
        }

        static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        static void Set(object target, string name, object value)
            => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    }

    sealed class RecordingSession : IZoneSession
    {
        public SessionState State { get; set; } = SessionState.InPlay;
        public Player? Player { get; private set; }
        internal bool AcceptTransfer { get; set; } = true;
        internal int TransferRequests { get; private set; }
        internal int IntrazoneMoves { get; private set; }
        internal int IntrazoneKey { get; private set; }
        internal Playfield? Destination { get; private set; }
        internal Vector3? Landing { get; private set; }
        internal List<MessageBody> Messages { get; } = new();

        public void BindPlayer(Player player) => Player = player;
        public void UnbindPlayer() => Player = null;
        public void Close() => State = SessionState.Closed;

        internal Quaternion? Heading { get; private set; }
        public bool TransferToPlayfield(Playfield destination, Vector3 landing, Quaternion heading)
        {
            Heading = heading;
            return TransferToPlayfield(destination, landing);
        }

        public bool TransferToPlayfield(Playfield destination, Vector3 landing)
        {
            TransferRequests++;
            if (!AcceptTransfer)
                return false;

            Destination = destination;
            Landing = landing;
            return true;
        }

        public void SendIntrazoneTeleport(Vector3 landing, Quaternion heading, int destinationKey)
        {
            IntrazoneMoves++;
            IntrazoneKey = destinationKey;
            Landing = landing;
        }

        public void Send(byte[] packet) => throw new NotSupportedException();
        public void Send(Message message) => Send(message.Body);
        public void Send(MessageBody body) => Messages.Add(body);
        public void Send(MessageBody body, int sender, int receiver) => Send(body);
        public void SendInitiateCompression() => throw new NotSupportedException();
    }
}
