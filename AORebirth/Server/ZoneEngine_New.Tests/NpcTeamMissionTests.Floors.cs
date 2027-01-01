namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using AORebirth.DungeonGenerator;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Quests;
using Vector3 = AORebirth.Core.Vector.Vector3;

public sealed partial class NpcTeamMissionTests
{
    static void AssertWorldLift(ZoneMessageCodec codec, DungeonFloorTransitionDynel lift,
        SimpleItemFullUpdateMessage message, int receiver)
    {
        var bytes = codec.Serialize(message, 4337, receiver);
        var update = (SimpleItemFullUpdateMessage)codec.Deserialize(bytes)!.Body;
        Assert.AreEqual(lift.Identity, update.Identity);
        Assert.AreEqual(0, update.Identitytype, $"Lift {lift.Template.Id} must be ownerless to transmit its world transform.");
        Assert.AreEqual(0, update.Instance);
        Assert.IsNotNull(update.Coordinate);
        Assert.IsNotNull(update.Heading);
        Assert.AreEqual(lift.Position.xf, update.Coordinate.X);
        Assert.AreEqual(lift.Position.yf, update.Coordinate.Y);
        Assert.AreEqual(lift.Position.zf, update.Coordinate.Z);
        Assert.AreEqual(lift.Rotation.xf, update.Heading.X);
        Assert.AreEqual(lift.Rotation.yf, update.Heading.Y);
        Assert.AreEqual(lift.Rotation.zf, update.Heading.Z);
        Assert.AreEqual(lift.Rotation.wf, update.Heading.W);
        Assert.AreEqual(lift.Playfield!.ClientPlayfieldId, update.Playfield);
        if (lift.IsAssignedLift)
        {
            Assert.AreEqual(139, bytes.Length);
            Assert.IsTrue(string.IsNullOrEmpty(update.Name));
            CollectionAssert.AreEqual(new[] { CharacterStat.Flags, CharacterStat.StaticInstance, CharacterStat.ACGItemLevel,
                CharacterStat.ACGItemTemplateID, CharacterStat.ACGItemTemplateID2, CharacterStat.MultipleCount },
                update.Stats.Select(s => s.Value1).ToArray());
            uint id = (uint)lift.Template.Id;
            CollectionAssert.AreEqual(new uint[] { 0x81401, id, 1, id, id, 1 },
                update.Stats.Select(s => s.Value2).ToArray());
        }
    }

    [TestMethod]
    [DataRow(0, 2, 2, "MLOS")]
    [DataRow(2, 6, 3, "MYOS")]
    public void AssignedFloorTravel(int choice, int count, int roll, string bossHash)
    {
        var input = Environment.GetEnvironmentVariable("AO_REBIRTH_TEST_SHIP_SEEDS");
        using TextWriter trace = string.IsNullOrEmpty(input) ? TextWriter.Null :
            new StreamWriter(Path.Combine(AppContext.BaseDirectory, $"ship-floors-{choice}.txt")) { AutoFlush = true };
        var store = Store();
        ClearAssignments();
        using var scene = new Dialogue(count, store);
        var f = scene.World;
        f.EncounterRoll = roll;
        foreach (var member in scene.Members)
        {
            member.Player.Stats.Set(CharacterStat.Level, 220);
            member.Player.Stats.Set(CharacterStat.SK, f.GameData.Progression.ShadowFloor(220));
        }

        // Reserve a real playfield and freeze the selected plan. Optional reproduction
        // seeds affect only the layout drawn before acceptance, never the stored row.
        var seeds = string.IsNullOrEmpty(input) ? [42, 12345]
            : input.Split(',', StringSplitOptions.TrimEntries).Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray();
        Assert.AreEqual(2, seeds.Length);
        int seed = seeds[choice == 0 ? 0 : 1];
        var allocate = f.Quests.AllocateDungeon!;
        f.Quests.AllocateDungeon = (selection, fresh) =>
        {
            var assigned = allocate(selection, fresh);
            if (!fresh || assigned?.Dungeon == null)
                return assigned;
            var reproduced = f.Layouts.GenerateAssigned(assigned.Offer, assigned.Dungeon.Playfield, seed, assigned.PullerLevel);
            Assert.IsNotNull(reproduced);
            return assigned with { Dungeon = reproduced.Assignment };
        };

        scene.Open();
        scene.Answer(choice);
        var player = f.Player;
        var quest = f.Quests.GetLog(player).Quests.Values.Single();
        var saved = QuestService.Deserialize(store.LoadGenerated(quest.QuestId)!.DefinitionJson)!.TeamSelection!;
        var scale = saved.Offer.Scale!;
        trace.WriteLine($"hash={saved.Dungeon!.GeneratorHash} floors={scale.Floors} encounter={scale.Encounter} location={scale.Location}");
        Assert.AreEqual(seed, saved.Dungeon.Seed);
        Assert.AreEqual(5, scale.Floors);
        Assert.AreEqual(bossHash, scale.Encounter);
        Assert.AreEqual(0, scale.Location);
        var waypoint = quest.Template.Waypoint!.Position;
        player.Position = new Vector3(waypoint[0], waypoint[1], waypoint[2]);
        Assert.IsTrue(f.Lifecycle.TryEnter(player, Shuttle));
        scene.AwaitTransfers(() => f.Session.Transfers.Count == 1);
        var (world, landing) = f.Session.Transfers.Single();
        var ship = (QuestDungeonPlayfield)world;
        var layout = ship.Layout;
        Assert.AreEqual(saved.Dungeon, layout.Assignment);
        Assert.AreEqual(4, layout.FloorTransitions.Count);
        CollectionAssert.AreEqual(layout.GeneratorPayload, ship.CreatePlayfieldAnarchyFMessage(landing).GeneratorPayload);
        var locality = ship.GetRequiredService<PlayfieldLocality>();
        var registry = ship.GetRequiredService<DynelRegistry>();
        var handler = new GenericCmdMessageHandler(ship.GetRequiredService<IInventoryRepository>(),
            f.Items, f.Manager.AuthoredQuests, f.Lifecycle);
        var codec = new ZoneMessageCodec();
        var gate = (System.Threading.Lock)typeof(Playfield).GetField("_tickSync",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ship)!;
        lock (gate)
        {
            // The test host may not load the server configuration. Enable cell heat
            // on this instance only; visibility and spawning run via locality.Tick.
            if (!locality.Policy.EnableCellHeatScheduling)
                typeof(LocalityPolicy).GetField("<EnableCellHeatScheduling>k__BackingField",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(locality.Policy, true);
            Assert.IsTrue(locality.Grid.IsDungeon && locality.Policy.EnableCellHeatScheduling);
            var lifts = registry.Dynels().OfType<DungeonFloorTransitionDynel>().ToArray();
            trace.WriteLine($"rooms={layout.Generator.Rooms.Length} lifts={lifts.Length} enemies={layout.AssignedEnemies.Count} bossRoom={layout.BossRoomIndex}");
            Assert.AreEqual(16, lifts.Length);
            var points = (List<HashSpawnPoint>)typeof(HashSpawnSystem)
                .GetField("_allPoints", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(ship.GetRequiredService<HashSpawnSystem>())!;
            Assert.AreEqual(layout.AssignedEnemies.Count, points.Count);
            var bossPoint = points.Single(pt => pt.HashText == bossHash);
            var pos = bossPoint.Sites[0].Centre;
            var goal = layout.SpawnPoints.Single(p => p.Objective).Position;
            trace.WriteLine($"objective={goal} snapped={pos.xf},{pos.yf},{pos.zf} registered={bossPoint.CellId} wanted={layout.BossRoomIndex}");
            Assert.AreEqual(layout.BossRoomIndex, bossPoint.CellId);
            foreach (var (actor, point) in layout.AssignedEnemies.Zip(points))
            {
                Assert.AreEqual(actor.Hash, point.HashText);
                Assert.AreEqual(layout.Generator.Rooms[actor.RoomIndex].Floor, layout.Generator.Rooms[point.CellId].Floor,
                    $"Wrong floor for {actor.Hash}, expected room {actor.RoomIndex}, resolved {point.CellId}");
            }
            var exterior = player.Playfield!;
            Assert.IsTrue(exterior.GetRequiredService<DynelRegistry>().UnregisterExact(player));
            player.Playfield = ship;
            player.Motor.Warp(landing);
            player.Stats.Set(CharacterStat.Health, 10000);
            registry.Register(player);
            f.Session.Sent.Clear();
            locality.RegisterDynel(player);
            locality.ActivatePlayerVisibility(player);
            try
            {
                locality.Tick(0.05);
                Assert.IsFalse(registry.Dynels().OfType<NpcCharacter>().Any(n => n.SpawnHash == bossHash));
                foreach (var link in layout.FloorTransitions)
                    Travel(link.From, link.To);
                Assert.AreEqual(layout.BossRoomIndex, player.Cell?.Id);
                for (int tick = 0; tick <= layout.AssignedEnemies.Count
                    && !registry.Dynels().OfType<NpcCharacter>().Any(n => n.SpawnHash == bossHash); ++tick)
                    locality.Tick(0.05);
                f.AssertNoErrors();
                trace.WriteLine($"bossPoint={bossPoint.CellId} state={bossPoint.State} live={bossPoint.MemberCount} spawned={registry.Dynels().OfType<NpcCharacter>().Count()} player={player.Cell?.Id}");
                var boss = registry.Dynels().OfType<NpcCharacter>().Single(n => n.SpawnHash == bossHash);
                Assert.AreEqual(layout.BossRoomIndex, boss.Cell?.Id);
                Assert.IsFalse(boss.IsDead);
                Assert.AreEqual(scale.ObjectiveLevel, boss.Stats.GetOrZero(CharacterStat.Level));
                Assert.IsTrue(locality.IsVisibleTo(boss, player));
                Assert.IsTrue(f.Session.Sent.OfType<SimpleCharFullUpdateMessage>().Any(m => m.Identity == boss.Identity));
                trace.WriteLine($"boss={boss.SpawnHash} cell={boss.Cell?.Id} visible=true");
                foreach (var link in layout.FloorTransitions.Reverse())
                    Travel(link.To, link.From);
                f.AssertNoErrors();
                Assert.AreEqual(16, lifts.Count(lift => f.Session.Sent.OfType<SimpleItemFullUpdateMessage>()
                    .Any(message => message.Identity == lift.Identity)));
            }
            finally
            {
                locality.DeactivatePlayerVisibility(player);
                locality.UnregisterDynel(player);
                registry.Unregister(player.Identity);
                player.Playfield = exterior;
                exterior.GetRequiredService<DynelRegistry>().Register(player);
            }

            void Travel(DungeonTransitionEndpoint from, DungeonTransitionEndpoint to)
            {
                // Walk-up is simulated within the current floor. Crossing levels
                // must come from a visible button and an accepted use packet.
                Assert.AreEqual(layout.Generator.Rooms[from.RoomIndex].Floor,
                    layout.Generator.Rooms[player.Cell!.Id].Floor);
                player.Motor.Warp(new Vector3(from.Position.X, from.Position.Y, from.Position.Z));
                locality.Tick(0.05);
                var button = Visible(from, from.ButtonTemplateId);
                Visible(from, from.PlatformTemplateId);
                int start = f.Session.Sent.Count;
                var request = new GenericCmdMessage
                {
                    Identity = player.Identity, User = player.Identity, Count = 0x38, Temp4 = 1, Action = GenericCmdAction.Use,
                    Target = [button.Identity]
                };
                handler.Handle((GenericCmdMessage)codec.Deserialize(codec.Serialize(request, player.Identity.Instance, 4337))!.Body, f.Session);
                var replies = f.Session.Sent.Skip(start).ToArray();
                Assert.IsTrue(replies.OfType<GenericCmdMessage>().Any(m => m.Action == GenericCmdAction.Use
                    && m.Temp1 == 1 && m.Target.Single() == button.Identity));
                var teleport = replies.OfType<N3TeleportMessage>().Single();
                Assert.AreEqual(ship.Identity.Instance, teleport.Playfield2.Instance);
                Assert.AreEqual(to.Position.X, teleport.Destination.X);
                Assert.AreEqual(to.Position.Y, teleport.Destination.Y);
                Assert.AreEqual(to.Position.Z, teleport.Destination.Z);
                locality.Tick(0.05);
                Assert.AreEqual(to.RoomIndex, player.Cell?.Id);
                Visible(to, to.ButtonTemplateId);
                Visible(to, to.PlatformTemplateId);
            }

            DungeonFloorTransitionDynel Visible(DungeonTransitionEndpoint endpoint, int template)
            {
                var pos = endpoint.Position;
                var lift = lifts.Single(l => l.Template.Id == template && l.Position.xf == pos.X
                    && l.Position.yf == pos.Y && l.Position.zf == pos.Z);
                var updates = f.Session.Sent.OfType<SimpleItemFullUpdateMessage>().Where(m => m.Identity == lift.Identity).ToArray();
                bool visible = locality.IsVisibleTo(lift, player);
                trace.WriteLine($"floor={layout.Generator.Rooms[endpoint.RoomIndex].Floor} room={endpoint.RoomIndex} cell={lift.Cell?.Id} player={player.Cell?.Id} template={template} at={pos} visible={visible} updates={updates.Length}");
                Assert.AreEqual(endpoint.RoomIndex, player.Cell?.Id);
                Assert.AreEqual(endpoint.RoomIndex, lift.Cell?.Id);
                Assert.IsTrue(visible);
                Assert.IsNotEmpty(updates);
                var spawn = updates.Last();
                AssertWorldLift(codec, lift, spawn, player.Identity.Instance);
                Assert.AreEqual(ship.Identity.Instance, spawn.Playfield);
                Assert.IsTrue(spawn.Stats.Any(s => s.Value1 == CharacterStat.StaticInstance && s.Value2 == (uint)template));
                return lift;
            }
        }
    }
}
