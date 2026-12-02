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
        var before = ReadTeamPopulation(accepted, missions, inventory);
        var flags = missions.ReadCharacter(owner).Flags.Where(flag => flag.QuestId == accepted.Row.QuestId
            && flag.FlagKey.StartsWith("mission-chest:1:", StringComparison.Ordinal)
            && flag.FlagKey.Contains(":chest:", StringComparison.Ordinal)).ToArray();
        var chest = flags.Select(flag => JsonSerializer.Deserialize<MissionChestSnapshot>(flag.Value)
                ?? throw new FixtureFailure("team-native-chest-flag-invalid"))
            .Where(snapshot => snapshot.Lock == null && snapshot.Trap == null)
            .Select(snapshot => (Snapshot: snapshot, Items: inventory.LoadContainerItems(snapshot.ContainerInstance).ToArray()))
            .FirstOrDefault(candidate => candidate.Items.Length > 0);
        Require(chest.Snapshot != null, "team-native-natural-unlocked-chest-required");
        foreach (TeamMissionClient member in new[] { lead, peer })
        {
            MoveNearChest(member.Wire, chest.Snapshot!, member.Owner);
            CheckChestSpawn(member.Wire, chest.Snapshot!);
            OpenChest(member.Wire, chest.Snapshot!, chest.Items, member.Owner);
            CloseChest(member.Wire, chest.Snapshot!, member.Owner);
        }
        Require(ReadTeamPopulation(accepted, missions, inventory) == before, "team-native-chest-reads-changed-durable-content");
        record("team-shared-chest-open", new
        {
            accepted.Row.QuestId, chest = chest.Snapshot!.ContainerInstance, observers = new[] { lead.Owner, peer.Owner },
            items = chest.Items.Select(item => item.InstanceId), durableContentsMatch = true
        });
    }

    sealed record TeamFixtureDoor(Identity Identity, DungeonDoorPlacement Placement, int LockedChancePercent);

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
        return new TeamFixtureDoor(new Identity { Type = IdentityType.Door, Instance = 0x10000001 + candidate.Index },
            candidate.Door!, layout.Doors.LockedChancePercent);
    }

    static void ObserveTeamInteriorDoor(TeamMissionClient[] members, TeamAcceptedMission accepted, TeamFixtureDoor door,
        DisposableSchemaDatabase fixture, string phase, Action<string, object> record)
    {
        var position = door.Placement.Position;
        var standing = PortalDoorLandingResolver.LandingInFront(new WorldVector(position.X, position.Y, position.Z),
            Door.Heading(door.Placement.YawDegrees), 2.25f);
        foreach (TeamMissionClient member in members)
            MoveTeamFixture(member, fixture, accepted.Parameters.DungeonPlayfield, standing.xf, standing.yf, standing.zf);
        bool[] locked = members.Select(member => TeamDoorWireLocked(member, accepted, door)).ToArray();
        Require(locked.Distinct().Count() == 1 && (door.LockedChancePercent != 0 || !locked[0]),
            "team-native-shared-door-lock-wire-mismatch");
        record("team-shared-interior-door", new
        {
            phase, accepted.Row.QuestId, door = door.Identity.Instance, observers = members.Select(member => member.Owner),
            locked = locked[0], door.LockedChancePercent
        });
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
