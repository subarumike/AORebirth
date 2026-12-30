#if MISSION_CHEST_CONNECTED_TESTS
using System.Reflection;
using AORebirth.Core.Encryption;
using AORebirth.Core.GameData;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.Movement;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.WorldSimulation;
using AoVector3 = AORebirth.Core.Vector.Vector3;
using FunctionType = AORebirth.Enums.FunctionType;

static partial class ConnectedAcceptanceSmoke
{
    const int PortalItemSlot = 64;
    static readonly TimeSpan PortalPacketDeadline = TimeSpan.FromSeconds(30);
    static readonly TimeSpan PortalSourceAdmissionDeadline = TimeSpan.FromSeconds(90);

    sealed record PortalActor(int Id, int Playfield, FixturePosition Source, int ItemTemplate = 0, int Gos = 1,
        int Side = 0, int Level = 60, int Expansions = 2)
    {
        public string Account => "portalfixture" + Id;
        public Identity Character => ChestCharacter(Id);
    }

    sealed record CollisionRoute(string Id, int Source, Identity Target, int TemplateId, FixturePosition Placement,
        FunctionType Effect, int[] Arguments);

    sealed record CollisionTrial(CollisionRoute Route, PortalActor Actor, FixturePosition Inside, int Destination,
        FixturePosition Landing, int? Localizer = null, string? PreparationError = null);

    static uint WeaponValue(WeaponItemFullUpdateMessage message, CharacterStat stat)
        => message.Stats.Single(row => row.Value1 == stat).Value2;

    static ConnectedWireClient EnterPortalActor(DisposableSchemaDatabase fixture, string password, out ZoneLoginMessage ticket,
        PortalActor actor)
        => EnterChest(fixture, password, out ticket, actor.Account, actor.Id, fullCharacterTimeout: PortalSourceAdmissionDeadline);

    static void SeedPortalActor(MySqlConnection connection, string password, PortalActor actor,
        MySqlInventoryRepository inventory, ItemTemplateCatalog items)
    {
        using (var login = new MySqlCommand("INSERT INTO login (Id,CreationDate,Email,FirstName,LastName,Username,Password,AllowedCharacters,Flags,AccountFlags,Expansions,GM) VALUES (@id,'2026-12-11','fixture@invalid','','',@account,@password,6,0,0,@expansions,0)", connection))
        {
            login.Parameters.AddWithValue("@id", actor.Id);
            login.Parameters.AddWithValue("@account", actor.Account);
            login.Parameters.AddWithValue("@password", PasswordHash.CreateHash(password));
            login.Parameters.AddWithValue("@expansions", actor.Expansions);
            login.ExecuteNonQuery();
        }
        using (var character = new MySqlCommand("INSERT INTO characters (Id,Username,Name,FirstName,LastName,Playfield,X,Y,Z,HeadingW,HeadingX,HeadingY,HeadingZ,Online) VALUES (@id,@account,@name,'','',@pf,@x,@y,@z,1,0,0,0,0)", connection))
        {
            character.Parameters.AddWithValue("@id", actor.Id);
            character.Parameters.AddWithValue("@account", actor.Account);
            character.Parameters.AddWithValue("@name", "PortalFixture" + actor.Id);
            character.Parameters.AddWithValue("@pf", actor.Playfield);
            character.Parameters.AddWithValue("@x", actor.Source.X);
            character.Parameters.AddWithValue("@y", actor.Source.Y);
            character.Parameters.AddWithValue("@z", actor.Source.Z);
            character.ExecuteNonQuery();
        }
        var stats = LifecycleSpawnFixture.Stats();
        stats[CharacterStat.Level] = actor.Level;
        stats[CharacterStat.BodyDevelopment] = actor.Level * 5;
        stats[CharacterStat.Health] = stats[CharacterStat.MaxHealth] = actor.Level * 30;
        stats[CharacterStat.GOS] = actor.Gos;
        stats[CharacterStat.Side] = actor.Side;
        stats[CharacterStat.GmLevel] = 0;
        stats[CharacterStat.Expansion] = actor.Expansions;
        stats[CharacterStat.ExternalPlayfieldInstance] = stats[CharacterStat.ExternalDoorInstance] = 0;
        foreach (var stat in stats)
            FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{actor.Id},{(int)stat.Key},{stat.Value})");
        if (actor.ItemTemplate != 0)
        {
            ItemTemplate template = items.Require(actor.ItemTemplate);
            inventory.Insert(new ItemInstanceRecord { InstanceId = inventory.LeaseInstanceIdBlock(1), ContainerType = (int)IdentityType.Inventory,
                ContainerInstance = actor.Id, ContainerPlacement = PortalItemSlot, ItemType = template.ItemType, LowId = template.Id,
                HighId = template.Id, Quality = Math.Max(1, template.Quality), StackCount = 1 });
        }
    }

    static void MovePortalActor(ConnectedWireClient client, PortalActor actor, FixturePosition target)
        => client.Send(new CharDCMoveMessage { Identity = actor.Character, MoveType = (byte)MovementAction.Update,
            Heading = new Quaternion { W = 1 }, Coordinates = new Vector3(target.X, target.Y, target.Z) }, actor.Id);

    static void InvitePortalActor(ConnectedWireClient lead, PortalActor leader, ConnectedWireClient peer, PortalActor member)
    {
        if (!RequestInvite(retryOnMissingLevel: true))
            RequestInvite(retryOnMissingLevel: false);
        peer.Send(new CharacterActionMessage { Identity = member.Character, Action = CharacterActionType.TeamRequestReply,
            Target = leader.Character, Parameter2 = 1 }, member.Id);
        lead.Wait<TeamMemberMessage>(m => m.Member == member.Character, PortalPacketDeadline);
        peer.Wait<TeamMemberMessage>(m => m.Member == leader.Character, PortalPacketDeadline);

        bool RequestInvite(bool retryOnMissingLevel)
        {
            lead.Send(new CharacterActionMessage { Identity = leader.Character, Action = CharacterActionType.TeamRequestInvite,
                Target = member.Character }, leader.Id);
            try
            {
                peer.Wait<CharacterActionMessage>(m => m.Action == CharacterActionType.TeamRequestInvite && m.Target == leader.Character,
                    TimeSpan.FromSeconds(8));
                return true;
            }
            catch (FixtureFailure failure)
            {
                ChatTextMessage? feedback = null;
                try
                {
                    feedback = lead.Wait<ChatTextMessage>(m => m.Text.Contains("team", StringComparison.OrdinalIgnoreCase)
                        || m.Text.Contains("too high", StringComparison.OrdinalIgnoreCase)
                        || m.Text.Contains("too low", StringComparison.OrdinalIgnoreCase), TimeSpan.FromSeconds(1));
                }
                catch (FixtureFailure) { }

                // World can receive the invite before the newly admitted peer's level update.
                if (retryOnMissingLevel && feedback?.Text == "Team invite target level is unavailable.")
                    return false;
                throw new FixtureFailure(feedback == null ? "portal-team-invite-unobserved-" + failure.Message
                    : "portal-team-invite-refused-" + feedback.Text);
            }
        }
    }

    static bool Near(Vector3 actual, FixturePosition expected, float tolerance)
        => float.IsFinite(actual.X) && float.IsFinite(actual.Y) && float.IsFinite(actual.Z)
            && MathF.Abs(actual.X - expected.X) <= tolerance && MathF.Abs(actual.Z - expected.Z) <= tolerance;

    static FixturePosition? ReadPortalPosition(MySqlConnection connection, int actor, int playfield)
    {
        using var command = new MySqlCommand("SELECT X,Y,Z FROM characters WHERE Id=@id AND Playfield=@pf AND Online=0", connection);
        command.Parameters.AddWithValue("@id", actor);
        command.Parameters.AddWithValue("@pf", playfield);
        using var reader = command.ExecuteReader();
        return reader.Read() ? new FixturePosition(reader.GetFloat(0), reader.GetFloat(1), reader.GetFloat(2)) : null;
    }

    static SimpleCharFullUpdateMessage ReadPortalSelf(ConnectedWireClient client, PortalActor actor)
    {
        var self = client.Received.OfType<SimpleCharFullUpdateMessage>().Where(m => m.Identity == actor.Character).ToArray();
        Require(self.Length == 1, "portal-missing-or-duplicate-self-update");
        return self[0];
    }

    static PlayfieldWorldSimulation CreatePlacedTraversalWorld(int playfield, PlayfieldGeometryData geometry,
        GameDataStore data, IZoneLogger logger, ItemTemplateCatalog templates)
    {
        // This is the same room-collision composition as the live ACGPlayfield.Build path.
        if (PlayfieldManager.RequiresWorldSimulation(data, playfield))
        {
            var layout = DungeonPlayfieldBinder.TryBuild(data.RootPath, playfield, generator: null, logger);
            geometry = DungeonPlayfieldBinder.WithDungeonCollision(playfield, geometry, layout);
        }
        return PlayfieldWorldSimulation.Create(playfield, geometry, data.GetPlayfieldMetaData(playfield),
            DestinationsCatalog.Instance, data, logger, templates);
    }

    static bool TryFloor(PlayfieldWorldSimulation world, FixturePosition point, out FixturePosition position)
    {
        position = default;
        if (!world.TrySnapToFloor(new(point.X, point.Y, point.Z), out var floor))
            return false;
        position = new((float)floor.x, (float)floor.y, (float)floor.z);
        return MathF.Abs(position.Y - point.Y) <= 3;
    }

    static bool TryCollisionStep(PlayfieldWorldSimulation world, FixturePosition from, FixturePosition to, out ZoneTriggerVolume trigger)
    {
        bool selected = world.TryResolveZoneCrossing(from.X, from.Z, new AoVector3(to.X, to.Y, to.Z), [], default, out var crossing);
        trigger = crossing.Trigger;
        return selected;
    }

    static bool TryFindPlacedApproach(PlayfieldWorldSimulation world, CollisionRoute route, ZoneTriggerKind kind,
        out FixturePosition outside, out FixturePosition inside, out ZoneTriggerVolume selected, out string failure,
        bool allowRoutedExitDoor = false)
    {
        outside = default;
        inside = default;
        selected = null!;
        failure = "no-exact-runtime-trigger-found-at-authored-placement";
        float[] probeOffsets = [0, 0.35f, -0.35f, 0.8f, -0.8f];
        foreach (float dx in probeOffsets)
        {
            foreach (float dz in probeOffsets)
            {
                var seed = route.Placement with { X = route.Placement.X + dx, Z = route.Placement.Z + dz };
                if (TryFloor(world, seed, out var floor) && TryCollisionStep(world, floor, floor, out var trigger)
                    && trigger.Kind == kind && (trigger.DynelIdentity == route.Target
                        || (allowRoutedExitDoor && route.Target.Type == IdentityType.Door
                            && trigger.DynelIdentity == default && trigger.DynelInstance == route.Target.Instance)))
                {
                    selected = trigger;
                    break;
                }
            }
            if (selected != null)
                break;
        }
        if (selected != null)
        {
            failure = "no-tested-walkable-approach-selects-the-typed-placement-trigger";
            if (kind == ZoneTriggerKind.PortalDynel && selected.DoorPlane)
            {
                float normalLength = MathF.Sqrt(selected.PlaneNx * selected.PlaneNx + selected.PlaneNz * selected.PlaneNz);
                if (normalLength > 0.01f)
                {
                    foreach (int direction in new[] { -1, 1 })
                    {
                        float dx = selected.PlaneNx / normalLength * direction;
                        float dz = selected.PlaneNz / normalLength * direction;
                        float depth = TriggerVolumeCatalog.DoorPlaneHalfDepth;
                        var start = new FixturePosition(selected.CenterX + dx * (depth + 0.25f), route.Placement.Y,
                            selected.CenterZ + dz * (depth + 0.25f));
                        var entry = new FixturePosition(selected.CenterX + dx * (depth - 0.35f), route.Placement.Y,
                            selected.CenterZ + dz * (depth - 0.35f));
                        if (TryFloor(world, start, out outside) && TryFloor(world, entry, out inside)
                            && !TryCollisionStep(world, outside, outside, out _)
                            && TryCollisionStep(world, outside, inside, out var crossing)
                            && ReferenceEquals(crossing, selected))
                            return true;
                    }
                }
            }

            float[] edgeOffsets = [0, 0.35f, 0.7f, 1.15f];
            for (int bearing = 0; bearing < 16; bearing++)
            {
                float angle = bearing * MathF.Tau / 16;
                float dx = MathF.Cos(angle);
                float dz = MathF.Sin(angle);
                foreach (float edgeOffset in edgeOffsets)
                {
                    float enter = MathF.Max(0, selected.Radius - edgeOffset - 0.25f);
                    float exit = enter + 1.25f;
                    var entry = new FixturePosition(selected.CenterX + dx * enter, route.Placement.Y, selected.CenterZ + dz * enter);
                    var start = new FixturePosition(selected.CenterX + dx * exit, route.Placement.Y, selected.CenterZ + dz * exit);
                    if (TryFloor(world, start, out outside) && TryFloor(world, entry, out inside)
                        && !TryCollisionStep(world, outside, outside, out _)
                        && TryCollisionStep(world, outside, inside, out var crossing)
                        && ReferenceEquals(crossing, selected))
                        return true;
                }
            }
        }

        return kind == ZoneTriggerKind.TargetVicinity
            && TryFindOverlappingVicinityApproach(world, route, out outside, out inside, out selected, ref failure);
    }

    static bool TryFindOverlappingVicinityApproach(PlayfieldWorldSimulation world, CollisionRoute route,
        out FixturePosition outside, out FixturePosition inside, out ZoneTriggerVolume selected, ref string failure)
    {
        outside = default;
        inside = default;
        selected = null!;
        // Read the baked volumes from the exact Zone binary under test. A neighboring pad can win
        // the sample at the authored center, even though the typed target's volume exists.
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var catalog = (TriggerVolumeCatalog)typeof(PlayfieldWorldSimulation).GetField("_triggers", fields)!.GetValue(world)!;
        var volumes = (List<ZoneTriggerVolume>)typeof(TriggerVolumeCatalog).GetField("_all", fields)!.GetValue(catalog)!;
        ZoneTriggerVolume[] matching = volumes.Where(volume => volume.Kind == ZoneTriggerKind.TargetVicinity
            && volume.DynelIdentity == route.Target).ToArray();
        if (matching.Length != 1)
            return false;

        ZoneTriggerVolume pad = matching[0];
        failure = "no-tested-walkable-approach-selects-the-typed-placement-trigger";
        float[] startOffsets = [0.15f, 0.5f, 1f];
        float[] entryOffsets = [0.25f, 0.65f, 1.2f];
        for (int bearing = 0; bearing < 32; bearing++)
        {
            float angle = bearing * MathF.Tau / 32;
            float dx = MathF.Cos(angle);
            float dz = MathF.Sin(angle);
            foreach (float startOffset in startOffsets)
            {
                float distance = pad.Radius + startOffset;
                var start = new FixturePosition(pad.CenterX + dx * distance, pad.CenterY, pad.CenterZ + dz * distance);
                if (!TryPlacedPadFloor(world, pad, start, out outside))
                    continue;

                // An authenticated actor begins with the ordinary first-sighting overlap state.
                var initiallyOverlapping = new HashSet<int>();
                catalog.CollectOverlapping(outside.X, outside.Y, outside.Z, initiallyOverlapping);
                if (initiallyOverlapping.Contains(pad.Id))
                    continue;

                foreach (float entryOffset in entryOffsets)
                {
                    distance = MathF.Max(0, pad.Radius - entryOffset);
                    var entry = new FixturePosition(pad.CenterX + dx * distance, pad.CenterY, pad.CenterZ + dz * distance);
                    if (!TryPlacedPadFloor(world, pad, entry, out inside) || MathF.Abs(inside.Y - outside.Y) > 1)
                        continue;

                    var overlapping = new HashSet<int>(initiallyOverlapping);
                    catalog.ClearOverlapOutside(inside.X, inside.Y, inside.Z, overlapping);
                    if (world.TryResolveZoneCrossing(outside.X, outside.Z, new AoVector3(inside.X, inside.Y, inside.Z),
                            overlapping, default, out var crossing) && ReferenceEquals(crossing.Trigger, pad))
                    {
                        selected = pad;
                        Console.WriteLine(FormattableString.Invariant(
                            $"CONNECTED_PORTAL_APPROACH route={route.Id} source={route.Source} target={(int)route.Target.Type}:{unchecked((uint)route.Target.Instance):X8} start=({outside.X:R},{outside.Y:R},{outside.Z:R}) entry=({inside.X:R},{inside.Y:R},{inside.Z:R}) initial_overlaps={initiallyOverlapping.Count}"));
                        return true;
                    }
                }
            }
        }
        return false;
    }

    static bool TryPlacedPadFloor(PlayfieldWorldSimulation world, ZoneTriggerVolume pad, FixturePosition point,
        out FixturePosition floor)
    {
        // Some room pads sit below the walkable floor. Probe downward from the top of the
        // baked volume when the probe at its center cannot see that floor.
        return TryFloor(world, point, out floor) || TryFloor(world, point with { Y = pad.MaxY }, out floor);
    }
}
#endif
