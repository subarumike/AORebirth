namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Movement;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.WorldSimulation;
using Fixture = QuestDungeonDestinationTests.Fixture;
using Session = QuestDungeonDestinationTests.Session;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
[DoNotParallelize]
public sealed class MissionDungeonReconnectTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task WorkshopColdLoginDoesNotSweepFromThePreviousBodyOnTheEntrance()
    {
        const int character = 31001;
        var store = new LoginSnapshots();
        using var snapshots = new CharacterSnapshotService(store, store, new StubLogger());
        var templates = QuestDungeonDestinationTests.RuntimeItems.Value;
        using var fixture = new Fixture(snapshots: snapshots, templates: templates);
        DestinationsCatalog.Instance.ConfigureRoot(fixture.GameData.RootPath);
        var catalog = new QuestCatalog(fixture.GameData, new StubLogger(),
            new HashItemMinter(fixture.GameData, templates, fixture.Items));
        Assert.IsTrue(catalog.TryGet("8HQ8", out var quest));
        Assert.IsTrue(fixture.Manager.TryResolveExpiredRaidLogin(6028, character, out int field, out Vector3 landing));
        Assert.AreEqual(quest.Waypoint!.Playfield, field);
        float[] point = quest.Waypoint.Position;
        var pad = new Vector3(point[0], point[1], point[2]);
        Playfield exterior = fixture.Manager.GetOrCreate(field);
        var world = exterior.WorldAccess.Instance!;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.IsTrue(exterior.Dispatch(() =>
        {
            try
            {
                SpawnService spawn = exterior.GetRequiredService<SpawnService>();
                // Remember an overlap at the original pad. No intermediate tick with a loading
                // session may erase this sample before the next body is acknowledged.
                Player old = spawn.SpawnPlayer(new Session(), Hydration(character, field, pad));
                try
                {
                    old.MarkClientInPlay(DateTime.UtcNow);
                    old.Motor.Warp(pad);
                    world.TickSoftTriggers(exterior, 0.1);
                }
                finally { spawn.LogoutPlayer(old); }

                var session = new Session();
                Player player = spawn.SpawnPlayer(session, Hydration(character, field, landing));
                try
                {
                    var now = DateTime.UtcNow;
                    player.QuestLog = new QuestLog();
                    player.QuestLog.Quests.Add(quest.Hash, new PlayerQuest
                    {
                        QuestId = quest.Hash, Template = quest, Source = QuestSource.Template,
                        AssignedAtUtc = now, RequiredCount = quest.RequiredCount, ExpiresAtUtc = quest.ExpiresAt(now)
                    });
                    // This fixture has no active season. A valid door program reaches the solo
                    // eligibility refusal synchronously, without starting an instance build.
                    int Requests() => session.Sent.OfType<ChatTextMessage>()
                        .Count(m => m.Text == "You need an eligible mission to enter this instance.");
                    player.MarkClientInPlay(now);
                    world.TickSoftTriggers(exterior, 0.1);
                    Assert.AreEqual(0, Requests(), "A cold login must start sampling at the exterior landing.");
                    player.Motor.Warp(pad);
                    world.TickSoftTriggers(exterior, 0.1);
                    Assert.AreEqual(1, Requests(), "A deliberate walk back must still reach the native admission check.");
                }
                finally { spawn.LogoutPlayer(player); }
                finished.SetResult();
            }
            catch (Exception exception) { finished.SetException(exception); }
        }));
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(4)]
    public async Task RetainedDungeonSlopeDoesNotExitFreshlyAdmittedPlayersWithoutInput(int participants)
    {
        var store = new LoginSnapshots();
        using var snapshots = new CharacterSnapshotService(store, store, new StubLogger());
        using var fixture = new Fixture(snapshots: snapshots) { TestSeed = 134200257 };
        QuestDungeonPlayfield dungeon = fixture.CreateTeamWorld(60);
        Vector3 saved = dungeon.Layout.Spawn;
        Assert.AreEqual(341, (int)dungeon.Layout.Generator.Style);
        Assert.AreEqual((2.5f, 133.01f, 115f), (saved.xf, saved.yf, saved.zf));
        PlayfieldWorldSimulation world = dungeon.WorldAccess.Instance!;
        Assert.IsNotNull(world);

        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.IsTrue(dungeon.Dispatch(() =>
        {
            try
            {
                var admitted = new List<Player>();
                SpawnService spawn = dungeon.GetRequiredService<SpawnService>();
                try
                {
                    for (int index = 0; index < participants; index++)
                    {
                        Player player = spawn.SpawnPlayer(new Session(), Hydration(101 + index, dungeon.Identity.Instance, saved));
                        admitted.Add(player);
                        Vector3 initial = player.Position;
                        // The same original entrance drifted into its exit on the first elapsed heartbeat after a long tick.
                        player.Motor.Tick(0.35);
                        TestContext.WriteLine($"actor={player.Identity.Instance} initial={initial.xf:R},{initial.yf:R},{initial.zf:R} idle={player.Position.xf:R},{player.Position.yf:R},{player.Position.zf:R}");
                        Assert.IsFalse(world.TryResolveZoneCrossing(initial.xf, initial.zf, player.Position, [], default, out _),
                            "A new authenticated body with no movement input must not trigger the original exit.");
                        Assert.AreEqual((initial.xf, initial.yf, initial.zf),
                            (player.Position.xf, player.Position.yf, player.Position.zf));
                    }

                    // The original door remains a working walk-out once the player's actual move crosses it.
                    Player walking = admitted[0];
                    var dynels = new List<Dynel>();
                    dungeon.GetRequiredService<DynelRegistry>().CopyDynels(dynels);
                    Door exit = dynels.OfType<Door>().Single(
                        door => door.Position.xf is > 0f and < 0.01f && door.Position.zf == saved.zf);
                    Vector3 from = walking.Position;
                    Assert.IsTrue(walking.Motor.Consume(new CharDCMoveMessage
                    {
                        Identity = walking.Identity,
                        MoveType = (byte)MovementAction.Update,
                        Heading = new Quaternion { W = 1 },
                        Coordinates = new SmokeLounge.AOtomation.Messaging.GameData.Vector3
                            { X = exit.Position.xf, Y = exit.Position.yf, Z = exit.Position.zf }
                    }));
                    Assert.IsTrue(world.TryResolveZoneCrossing(from.xf, from.zf, walking.Position, [], default, out ZoneCrossing crossing));
                    Assert.AreEqual(ZoneTriggerKind.DungeonExit, crossing.Trigger.Kind);
                    Assert.AreEqual(dungeon.Entrance.PlayfieldId, crossing.DestPlayfieldId);
                }
                finally
                {
                    foreach (Player player in admitted)
                        spawn.LogoutPlayer(player);
                }
                finished.SetResult();
            }
            catch (Exception exception) { finished.SetException(exception); }
        }));
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    static CharacterHydrationResult Hydration(int character, int playfield, Vector3 location)
    {
        var stats = new Dictionary<CharacterStat, int>
        {
            [CharacterStat.Flags] = 0x00081241, [CharacterStat.Breed] = 1, [CharacterStat.Sex] = 2,
            [CharacterStat.Profession] = 1, [CharacterStat.Fatness] = 0, [CharacterStat.Race] = 1,
            [CharacterStat.HeadMesh] = 40683, [CharacterStat.VisualFlags] = 31, [CharacterStat.Scale] = 100,
            [CharacterStat.Level] = 1, [CharacterStat.TitleLevel] = 1, [CharacterStat.Side] = 0,
            [CharacterStat.Expansion] = 171,
            [CharacterStat.Strength] = 6, [CharacterStat.Agility] = 6, [CharacterStat.Stamina] = 6,
            [CharacterStat.Intelligence] = 6, [CharacterStat.Sense] = 6, [CharacterStat.Psychic] = 6,
            [CharacterStat.BodyDevelopment] = 5, [CharacterStat.NanoPool] = 5,
            [CharacterStat.MaxHealth] = 31, [CharacterStat.Health] = 25,
            [CharacterStat.MaxNanoEnergy] = 29, [CharacterStat.CurrentNano] = 20, [CharacterStat.RunSpeed] = 100
        };
        return new CharacterHydrationResult
        {
            Character = new CharacterRecord
            {
                Id = character, Name = $"Restore{character}", Playfield = playfield, HeadingW = 1,
                X = location.xf, Y = location.yf, Z = location.zf
            },
            Stats = stats.Select(pair => new StatRecord { StatId = (int)pair.Key, StatValue = pair.Value }).ToArray(),
        };
    }

    internal sealed class LoginSnapshots : ICharacterRepository, IStatRepository
    {
        public CharacterRecord? GetById(int characterId) => null;
        public void SetOnline(int characterId) { }
        public void SetOffline(int characterId) { }
        public void SaveLocation(CharacterRecord character, int online) { }
        public void SaveSnapshot(CharacterRecord character, int online, IReadOnlyList<StatRecord> stats) { }
        public bool SaveOnlineCheckpoint(int characterId, CharacterRecord? location, IReadOnlyList<StatRecord> stats) => true;
        public IReadOnlyList<StatRecord> GetForCharacter(int characterId) => [];
        public void UpsertForCharacter(int characterId, IReadOnlyList<StatRecord> stats) { }
    }
}
