namespace ZoneEngine_New.Tests;

using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ArrivalWorld = HealthArrivalSynchronizationTests.ArrivalWorld;

[TestClass]
public sealed class GlobalResearchArrivalTests
{
    [TestMethod]
    public void EarlyOwnerCharInPlayWaitsForSpawnAndPublishesCompleteResearchOnce()
    {
        using var world = new ArrivalWorld();
        var queue = new PlayfieldInboundQueue();
        typeof(Playfield).GetField("_inbound", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(world.Playfield, queue);
        var session = new QuestDungeonDestinationTests.Session { State = SessionState.Loading };
        var logger = new StubLogger();
        var unusedLogin = (ZoneLoginHandler)RuntimeHelpers.GetUninitializedObject(typeof(ZoneLoginHandler));
        var dispatcher = new ZoneMessageDispatcher(unusedLogin, logger);
        var router = new MessageRouter([new CharInPlayMessageHandler()], logger);

        // Retail can answer the self snapshot before FullCharacter arrives.
        session.BeforeSend = body =>
        {
            if (body is not SimpleCharFullUpdateMessage spawn || spawn.Identity != session.Player!.Identity)
                return;

            session.BeforeSend = null;
            Assert.AreEqual(SessionState.SpawnReady, session.State);
            Assert.IsFalse(session.Sent.Any(message => message is FullCharacterMessage));
            Dispatch(new CharInPlayMessage { Identity = world.ObservingSession.Player!.Identity });
            Dispatch(new CharDCMoveMessage { Identity = spawn.Identity });
            Assert.IsFalse(queue.HasPendingItems, "Only the owner's readiness message may enter during spawn.");

            Dispatch(new CharInPlayMessage { Identity = spawn.Identity });
            Dispatch(new CharInPlayMessage { Identity = spawn.Identity });
            Assert.IsTrue(queue.HasPendingItems);
            Assert.IsFalse(session.Sent.Any(message => message is ResearchUpdateMessage));
        };

        try
        {
            Assert.IsTrue(queue.TryEnqueue(new PendingSpawnInboundItem
            {
                Session = session,
                Hydration = ArrivalWorld.Hydration()
            }));
            world.OnOwner(() => queue.Drain(router, world.Spawn, world.Playfield));

            Assert.AreEqual(SessionState.InPlay, session.State);
            var owner = session.Player!;
            Assert.IsTrue(owner.ClientInPlay);
            var update = session.Sent.OfType<ResearchUpdateMessage>().Single();
            var ack = session.Sent.OfType<CharInPlayMessage>().Single(m => m.Identity == owner.Identity);
            int ready = session.Sent.FindIndex(m => m is SpecialAttackWeaponMessage);
            int index = session.Sent.IndexOf(update);
            Assert.IsTrue(ready >= 0 && ready < index);
            Assert.AreEqual(index + 1, session.Sent.IndexOf(ack));
            Assert.AreEqual(54, update.Entries.Length);
            Assert.AreEqual(54, update.Entries.Select(entry => entry.ResearchId).Distinct().Count());
            Assert.IsTrue(update.Entries.All(entry => entry.Unknown1 == 0 && entry.Unknown2 == 0 && entry.Unknown3 == 0));
            Assert.IsFalse(world.ObservingSession.Sent.Any(message => message is ResearchUpdateMessage));
        }
        finally
        {
            session.Player?.ReleaseOnlineOwnership();
        }

        void Dispatch(MessageBody body) => dispatcher.Dispatch(new Message { Body = body }, session);
    }
}
