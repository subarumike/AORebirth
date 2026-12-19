namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Linq;
using System.Threading.Tasks;

using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;

public sealed partial class SelectedSummonTests
{
    [TestMethod]
    public void NightHeartCorpsePublishesTenSymbiantsAndAllowsSafeTeamLooting()
    {
        using var world = new World();
        world.VerifyNightHeartCorpse();
    }

    sealed partial class World
    {
        internal void VerifyNightHeartCorpse()
        {
            const int pf = 4329;
            Playfield field = CreateField(pf, pf);
            var (winner, partner, outsider) = (Fixture.Player(field, 700), Fixture.Player(field, 701), Fixture.Player(field, 702));
            foreach (Player player in new[] { winner, partner, outsider })
            {
                player.Stats.Set(CharacterStat.Level, 220);
                Fixture.Manager.Teams.AttachPlayer(player);
            }
            var locality = field.GetRequiredService<PlayfieldLocality>();
            var registry = field.GetRequiredService<DynelRegistry>();
            Fixture.Owner(field, () =>
            {
                TeamAction(winner, partner, CharacterActionType.TeamRequestInvite);
                TeamAction(partner, winner, CharacterActionType.TeamRequestReply);
                var team = Fixture.Manager.Teams.GetTeam(partner);
                Assert.IsNotNull(team);
                Assert.Contains(winner.Identity.Instance, team.MemberIds);
                Assert.IsTrue(Data.TryResolveMobTemplate("THNI", 285, out var template));
                var boss = field.GetRequiredService<SpawnService>()
                    .SpawnMob(template, new(340.06528f, 36.47416f, 591.9695f), level: 285, spawnHash: "THNI", attachDefaultBrain: false);
                foreach (Player player in new[] { winner, partner, outsider })
                {
                    player.Position = boss.Position;
                    locality.ActivatePlayerVisibility(player);
                }
                locality.Tick(1);
                Assert.IsTrue(CombatRules.CanAttack(winner, boss));
                Assert.IsTrue(boss.ApplyDamage(winner, boss.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
                Assert.IsTrue(boss.IsDead);
                Assert.IsTrue(boss.PlayersEarnedSpoils());
                boss.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0 + 0.01);
            });
            var corpse = registry.Dynels().OfType<Corpse>().Single();
            Assert.AreEqual(winner.Identity, corpse.LootWinner);
            Assert.IsTrue(locality.IsVisibleTo(corpse, winner));
            Assert.IsTrue(locality.IsVisibleTo(corpse, partner));
            var originals = corpse.Loot.EnumerateSlots().ToArray();
            var symbiants = originals.Where(entry => entry.Value.Name.Contains(" Symbiant,", StringComparison.Ordinal)).ToArray();
            Assert.HasCount(10, symbiants.Select(entry => entry.Value.LowId).Distinct());
            Assert.HasCount(10, symbiants);
            Assert.HasCount(1, originals.Where(entry => entry.Value.LowId is 244988 or 244989 or 244990 or 246817 or 246818));
            var chosen = symbiants[0];

            var page = winner.Inventory.Inventory;
            int unfilled = page.FindFreeSlot();
            while (page.FindFreeSlot() >= 0)
                Assert.IsTrue(page.Add(page.FindFreeSlot(), _items.CreateWithNewInstance(235663, 235663, 300, ItemSource.Loot)));
            Fixture.Owner(field, () =>
            {
                Open(outsider);
                Assert.IsFalse(corpse.IsOpen);
                var session = (ZoneSession)winner.Session!;
                Fixture.Packets(session);
                Open(winner);
                Assert.AreEqual(winner.Identity, corpse.OpenerIdentity);
                var codec = new ZoneMessageCodec();
                var update = Fixture.Packets(session).Where(packet => packet.Length >= 20
                        && BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16)) == (uint)N3MessageType.InventoryUpdate)
                    .Select(packet => codec.Deserialize(packet)?.Body).OfType<InventoryUpdateMessage>()
                    .Single(packet => packet.BagIdentity == corpse.Identity);
                CollectionAssert.AreEquivalent(originals.Select(item => (item.Key, item.Value.LowId, item.Value.HighId, item.Value.Quality)).ToArray(),
                    update.Entries.Select(entry => ((int)entry.Slotnumber, entry.LowId, entry.HighId, (int)entry.Quality)).ToArray());
                Open(partner);
                Assert.AreEqual(winner.Identity, corpse.OpenerIdentity);

                RequestMove(winner, chosen.Key, unfilled);
                Assert.IsTrue(corpse.Loot.Content.ContainsKey(chosen.Key));
                Assert.IsEmpty(Inventory.Items);
                Assert.IsNotNull(page.Remove(unfilled));
                Inventory.Refuse = true;
                RequestMove(winner, chosen.Key, unfilled);
                Inventory.Refuse = false;
                Assert.IsTrue(corpse.Loot.Content.ContainsKey(chosen.Key));
                Assert.IsFalse(page.Content.ContainsKey(unfilled));
                Assert.IsEmpty(Inventory.Items);
            });

            // Model competing client requests on the playfield's production owner lock.
            Parallel.Invoke(
                () => Fixture.Owner(field, () => RequestMove(winner, chosen.Key, unfilled)),
                () => Fixture.Owner(field, () => RequestMove(winner, chosen.Key, unfilled)));
            Assert.AreSame(chosen.Value, page.Content[unfilled]);
            Assert.HasCount(1, Inventory.Items);
            Assert.IsFalse(corpse.Loot.Content.ContainsKey(chosen.Key));
            Fixture.Owner(field, () =>
            {
                int handle = corpse.InventoryHandle;
                Open(winner);
                Assert.IsFalse(corpse.IsOpen);
                RequestMove(winner, symbiants[1].Key, unfilled, handle);
                Assert.IsTrue(corpse.Loot.Content.ContainsKey(symbiants[1].Key));
            });
            foreach (var loot in originals.Where(item => item.Key != chosen.Key))
                Loot(field, partner, corpse, loot.Value.LowId);
            Assert.IsEmpty(corpse.Loot.Content);
            Assert.HasCount(originals.Length, Inventory.Items);
            Assert.AreEqual(winner.Identity.Instance, Inventory.Items[chosen.Value.InstanceId].Instance);
            foreach (var loot in originals.Where(item => item.Key != chosen.Key))
                Assert.AreEqual(partner.Identity.Instance, Inventory.Items[loot.Value.InstanceId].Instance);
            Console.WriteLine($"NIGHT_HEART_CORPSE persisted {originals.Length} items for two teammates; ten symbiants and the primary reward.");

            void TeamAction(Player actor, Player target, CharacterActionType action)
                => Assert.IsTrue(Fixture.Manager.Teams.TryHandle(actor, new CharacterActionMessage
                {
                    Identity = actor.Identity, Target = target.Identity, Action = action, Parameter2 = 1
                }));

            void Open(Player player) => _use.Handle(new GenericCmdMessage
            {
                Identity = player.Identity, Action = GenericCmdAction.Use, Target = [corpse.Identity]
            }, player.Session!);

            void RequestMove(Player player, int slot, int destination, int? handle = null)
                => _move.Handle(new ClientMoveItemToInventoryMessage
                {
                    Identity = player.Identity, TargetPlacement = destination,
                    SourceContainer = new Identity { Type = IdentityType.Backpack, Instance = ((handle ?? corpse.InventoryHandle) << 16) | slot }
                }, player.Session!);
        }
    }
}
