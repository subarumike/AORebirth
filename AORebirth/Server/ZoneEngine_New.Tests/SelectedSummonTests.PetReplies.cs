namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.World.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.Messages;
using ZoneEngine_New.Core.Chat;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Pets;
using Vector3 = AORebirth.Core.Vector.Vector3;

public sealed partial class SelectedSummonTests
{
    // Exercise the production order handler and stop at the existing Zone-to-World
    // publication boundary. This is separate from a connected chat subscriber.
    [TestMethod]
    [DataRow("CEGU", 215, "CEO Guardian", "I will wait here.", "I will follow you wherever you go, master.",
        "I'm afraid I can't do that.", "Hurry back, master! I won't survive on my own...")]
    [DataRow("AYGA", 220, "Carlo Pinnetti", "Sure I'll wait...I'm billing by the hour.",
        "I'll be right behind you.  Don't answer any questions.", "You are in violation of our agreement.",
        "Just because you died doesn't mean you won't have to pay my bill...I love this planet.")]
    public void PetCommandsPublishOnlyToTheSummoner(string hash, int level, string name, string wait, string follow,
        string refused, string ownerDied)
    {
        using var world = new World();
        using var relay = new PetReplyWitness();
        var logger = new StubLogger();
        var items = new ItemBuilder(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), logger);
        var field = world.Fixture.World(RaidPlayfieldIds.Create(4337, 0), RequirementMaskTests.Catalog, items,
            resourceId: 4337, authoredData: world.Data,
            configure: services => services.AddSingleton(new VicinityChatRelay(relay, logger)));
        var owner = world.Fixture.Player(field, 123);
        var other = world.Fixture.Player(field, 124);
        var point = world.Data.GetPlayfieldSpawns(4337).Spawns!.Single(row => row.HashText == "AOOU").Position;
        world.Fixture.Owner(field, () =>
        {
            owner.Position = new Vector3(point[0], point[1], point[2]);
            owner.MarkClientInPlay(DateTime.UnixEpoch);
            other.MarkClientInPlay(DateTime.UnixEpoch);
            var service = field.GetRequiredService<PetService>();
            var pet = service.Summon(owner, hash, level, 600);
            Assert.IsNotNull(pet);
            Assert.AreEqual(name, pet.Name);
            var handler = new PetCommandMessageHandler();
            void Order(Player sender, PetCommandCode command, string requested = "")
                => handler.Handle(new PetCommandMessage { Identity = sender.Identity, Unknown2 = (int)command,
                    Identities = [pet.Identity], Name = requested }, sender.Session!);

            var greeting = relay.Lines.Single().Text;
            string prefix = $"{owner.Name}'s pet, {name}: ";
            Assert.IsTrue(hash == "CEGU" ? greeting == prefix + "Hello master. I'm ready to obey your commands..."
                : greeting == prefix + "I'll destroy anyone opposing our initiatives." || greeting == prefix + "Who needs convincing?");
            Order(other, PetCommandCode.Wait);
            Assert.HasCount(1, relay.Lines);
            Order(owner, PetCommandCode.Wait);
            Assert.AreEqual(PetMode.Wait, pet.Pet!.Mode);
            Assert.AreEqual(prefix + wait, relay.Lines.Last().Text);
            Order(owner, PetCommandCode.Rename, "Sentrystand");
            Assert.AreEqual("Sentrystand", pet.Name);
            prefix = $"{owner.Name}'s pet, Sentrystand: ";
            Order(owner, PetCommandCode.Follow);
            Assert.AreEqual(PetMode.Follow, pet.Pet.Mode);
            Assert.AreEqual(prefix + follow, relay.Lines.Last().Text);
            Order(owner, PetCommandCode.Attack);
            Assert.AreEqual(prefix + refused, relay.Lines.Last().Text);
            service.OnOwnerDied(owner);
            Assert.AreEqual(prefix + ownerDied, relay.Lines.Last().Text);
            Assert.HasCount(5, relay.Lines);
            foreach (var reply in relay.Lines)
            {
                CollectionAssert.AreEqual(new[] { owner.Identity.Instance }, reply.Recipients);
                CollectionAssert.AreEqual(new byte[] { 4 }, reply.Blob);
            }
            relay.Fail = true;
            Order(owner, PetCommandCode.Wait);
            Assert.AreEqual(PetMode.Wait, pet.Pet.Mode);
            Assert.HasCount(5, relay.Lines);
        });
    }

    sealed class PetReplyWitness : IChatEngineLink
    {
        internal List<(string Text, int[] Recipients, byte[] Blob)> Lines { get; } = [];
        internal bool Fail { get; set; }
        public bool SendAnonymousVicinity(string text, IReadOnlyList<int> recipients, byte[]? blob = null)
        {
            if (Fail) throw new ObjectDisposedException(nameof(PetReplyWitness));
            Lines.Add((text, recipients.ToArray(), blob?.ToArray() ?? []));
            return true;
        }
        public bool SendChatCommand(int characterId, string command) => false;
        public bool SendVicinity(int senderId, string? senderName, byte messageType, string text,
            IReadOnlyList<int> recipients) => false;
        public bool SendOrganizationMessage(int organizationId, string text) => false;
        public void Start() { }
        public void Dispose() { }
    }
}
