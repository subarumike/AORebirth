#if MISSION_CHEST_CONNECTED_TESTS
using System.Text.Json;
using AORebirth.Database.Domain.Characters;
using AORebirth.Database.Domain.Missions;
using AORebirth.World.Collision;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Quests.Dungeons;
using ZoneEngine_New.Core.WorldSimulation;
using WorldVector = AORebirth.Core.Vector.Vector3;

static partial class ConnectedAcceptanceSmoke
{
    static void VerifySharedTeamChest(TeamMissionClient lead, TeamMissionClient peer, TeamAcceptedMission accepted,
        MySqlMissionDao missions, MySqlCharacterPersistenceDao inventory, Action<string, object> record)
    {
        int owner = accepted.Row.OwnerId;
        int dungeon = accepted.Parameters.DungeonPlayfield;
        var before = ReadTeamPopulation(accepted, missions, inventory);
        using var persisted = JsonDocument.Parse(before.Snapshot);
        var members = new[] { lead, peer };
        var initialSpawns = members.ToDictionary(member => member.Owner,
            member => ObservedChestInstances(member, dungeon));
        var flags = missions.ReadCharacter(owner).Flags.Where(flag => flag.QuestId == accepted.Row.QuestId
            && flag.FlagKey.StartsWith("mission-chest:1:", StringComparison.Ordinal)
            && flag.FlagKey.Contains(":chest:", StringComparison.Ordinal)).ToArray();
        var chest = flags.Select(flag => JsonSerializer.Deserialize<MissionChestSnapshot>(flag.Value)
                ?? throw new FixtureFailure("team-native-chest-flag-invalid"))
            .Where(snapshot => snapshot.Lock == null && snapshot.Trap == null)
            // The shared-open scenario can use any eligible chest. Prefer one already published to both clients.
            .OrderByDescending(snapshot => members.All(member => initialSpawns[member.Owner].Contains(snapshot.ContainerInstance)))
            .Select(snapshot => (Snapshot: snapshot, Items: inventory.LoadContainerItems(snapshot.ContainerInstance).ToArray()))
            .FirstOrDefault(candidate => candidate.Items.Length > 0);
        record("team-shared-chest-target", new
        {
            accepted.Row.QuestId, dungeon, frozenGeneration = accepted.Row.AcgBuildingGeneratorJson,
            persisted = persisted.RootElement, selected = chest.Snapshot?.ContainerInstance, initialSpawns
        });
        MissionChestSnapshot selected = chest.Snapshot ?? throw new FixtureFailure("team-native-natural-unlocked-chest-required");
        foreach (TeamMissionClient member in members)
        {
            var approach = MoveNearChest(member.Wire, selected, member.Owner);
            bool spawnValidated = false;
            try
            {
                CheckChestSpawn(member.Wire, selected);
                spawnValidated = true;
            }
            finally
            {
                record("team-shared-chest-publication", new
                {
                    accepted.Row.QuestId, dungeon, member.Owner, chest = selected.ContainerInstance,
                    selected.RoomIndex, approach = new { approach.X, approach.Y, approach.Z }, spawnValidated,
                    observed = ObservedChestInstances(member, dungeon)
                });
            }
            OpenChest(member.Wire, selected, chest.Items, member.Owner);
            CloseChest(member.Wire, selected, member.Owner);
        }
        Require(ReadTeamPopulation(accepted, missions, inventory) == before, "team-native-chest-reads-changed-durable-content");
        record("team-shared-chest-open", new
        {
            accepted.Row.QuestId, chest = selected.ContainerInstance, observers = new[] { lead.Owner, peer.Owner },
            items = chest.Items.Select(item => item.InstanceId), durableContentsMatch = true
        });
    }

    static int[] ObservedChestInstances(TeamMissionClient member, int dungeon)
        => member.Wire.Received.OfType<ChestItemFullUpdateMessage>()
            .Where(message => message.PlayfieldId == dungeon && message.Identity.Type == IdentityType.Container)
            .Select(message => message.Identity.Instance).Distinct().Order().ToArray();

    sealed record TeamFixtureDoor(Identity Identity, WorldVector Standing, int LockedChancePercent);

    static TeamFixtureDoor SelectTeamInteriorDoor(TeamAcceptedMission accepted, GameDataStore gameData)
    {
        var generator = new DungeonLayoutGenerator(gameData, new SilentLogger());
        if (!generator.TryGenerate(accepted.Parameters, out DungeonLayout layout) || layout.Geometry == null || layout.Doors == null)
            throw new FixtureFailure("team-native-recovery-real-layout-with-door-policy-required");
        // Select a real interior connection far enough from the arrival door to make this a
        // separate reconnect case. The published policy rolls zero ordinary locks.
        const float minimumDistanceFromEntry = 12f;
        var candidate = layout.Geometry.Doors.Select((door, index) => (Door: door, Index: index,
            Distance: System.Numerics.Vector3.Distance(door.Position,
                new System.Numerics.Vector3(layout.Spawn.xf, layout.Spawn.yf, layout.Spawn.zf))))
            .Where(value => !value.Door.IsExit && value.Distance >= minimumDistanceFromEntry)
            .OrderBy(value => value.Distance).FirstOrDefault();
        Require(candidate.Door != null, "team-native-recovery-no-interior-door");
        var door = candidate.Door!;
        var position = door.Position;
        var standing = PortalDoorLandingResolver.LandingInFront(new WorldVector(position.X, position.Y, position.Z),
            Door.Heading(door.YawDegrees), 2.25f);
        return new TeamFixtureDoor(new Identity { Type = IdentityType.Door, Instance = 0x10000001 + candidate.Index },
            standing, layout.Doors.LockedChancePercent);
    }

    static void ObserveTeamInteriorDoor(TeamMissionClient[] members, TeamAcceptedMission accepted, TeamFixtureDoor door,
        string phase, Action<string, object> record)
    {
        bool[] locked = members.Select(member => TeamDoorWireLocked(member, accepted, door)).ToArray();
        Require(locked.Distinct().Count() == 1 && (door.LockedChancePercent != 0 || !locked[0]),
            "team-native-shared-door-lock-wire-mismatch");
        record("team-shared-interior-door", new
        {
            phase, accepted.Row.QuestId, door = door.Identity.Instance, observers = members.Select(member => member.Owner),
            locked = locked[0], door.LockedChancePercent
        });
    }

    static void VerifyTeamInteriorPositions(TeamMissionClient[] members, TeamAcceptedMission accepted, TeamFixtureDoor door,
        string phase, Action<string, object> record)
    {
        const float standingTolerance = 2f;
        var expected = new System.Numerics.Vector3(door.Standing.xf, door.Standing.yf, door.Standing.zf);
        var positions = members.Select(member =>
        {
            var coordinates = TeamWireLayout(member, accepted.Parameters.DungeonPlayfield).CharacterCoordinates;
            var actual = new System.Numerics.Vector3(coordinates.X, coordinates.Y, coordinates.Z);
            Require(System.Numerics.Vector3.Distance(expected, actual) <= standingTolerance,
                FormattableString.Invariant($"team-native-interior-position-{phase}-{member.Owner}: expected={expected}, actual={actual}"));
            return new { member.Owner, actual.X, actual.Y, actual.Z };
        }).ToArray();
        record("team-shared-interior-position", new { phase, accepted.Row.QuestId, door = door.Identity.Instance, positions });
    }

    static bool TeamDoorWireLocked(TeamMissionClient member, TeamAcceptedMission accepted, TeamFixtureDoor door)
    {
        bool MatchingDoor(DoorFullUpdateMessage update) => update.Identity == door.Identity
            && update.Playfield == accepted.Parameters.DungeonPlayfield;
        var spawn = member.Wire.Received.OfType<DoorFullUpdateMessage>().LastOrDefault(MatchingDoor)
            ?? member.Wire.Wait<DoorFullUpdateMessage>(MatchingDoor);
        return (spawn.Stats.Single(stat => stat.Value1 == CharacterStat.Flags).Value2 & Door.LockedFlag) != 0;
    }
}
#endif
