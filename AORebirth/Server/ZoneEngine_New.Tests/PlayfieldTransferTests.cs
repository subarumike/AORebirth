namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using AORebirth.Database.Dao;
using AORebirth.World.Collision;
using AORebirth.World.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Movement;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Pets;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Teams;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.World;
using ZoneEngine_New.Core.WorldSimulation;
using NumVector3 = System.Numerics.Vector3;
using Vector3 = AORebirth.Core.Vector.Vector3;
using Quaternion = AORebirth.Core.Vector.Quaternion;

[TestClass]
public sealed class PlayfieldTransferTests
{
    [TestMethod]
    [DataRow(29)]
    [DataRow(38)]
    public void Surface_teleportal_within_4504_uses_the_resolved_line_without_redirect(int line)
    {
        const int playfieldId = 4504;
        var data = new GameDataStore(new StubLogger());
        PlayfieldGeometryData geometry = data.GetPlayfieldGeometry(playfieldId);
        var portal = geometry.Collision!.Teleportals.First(p =>
            p.DestinationPlayfield == playfieldId && p.DestinationLine == line);
        var destinations = new DestinationsCatalog();
        destinations.ConfigureRoot(data.RootPath);
        Assert.IsTrue(PortalDoorLandingResolver.TryResolveMidpointLanding(destinations, playfieldId, (byte)line,
            out Vector3 expected, out Quaternion heading));
        using var simulation = PlayfieldWorldSimulation.Create(playfieldId, geometry,
            data.GetPlayfieldMetaData(playfieldId), destinations, data, new StubLogger());

        using var fixture = new Fixture(runPlayfieldShutdown: false);
        Playfield source = fixture.World(playfieldId, resourceId: playfieldId);
        source.WorldAccess.Instance = simulation;
        Player player = fixture.Player(source, 10100 + line);
        var session = (ZoneSession)player.Session!;
        (Vector3 outside, Vector3 inside) = SurfaceEntry(portal);
        var movement = new CharDCMoveMessageHandler();

        fixture.Owner(source, () =>
        {
            player.Motor.Warp(outside);
            simulation.TickSoftTriggers(source, 0.1);
            session.State = SessionState.Loading;
            player.Motor.Warp(inside);
            simulation.TickSoftTriggers(source, 0.1);
            Assert.AreEqual(0, CountPackets<N3TeleportMessage>(fixture.Packets(session)));

            session.State = SessionState.InPlay;
            player.MarkClientInPlay(DateTime.UtcNow);
            player.Motor.Warp(outside);
            simulation.TickSoftTriggers(source, 0.1);
            movement.Handle(PoseUpdate(player, inside), session);
            simulation.TickSoftTriggers(source, 0.1);
        });

        byte[][] packets = fixture.Packets(session);
        var codec = new ZoneMessageCodec();
        N3TeleportMessage teleport = packets.Select(packet => codec.Deserialize(packet)?.Body)
            .OfType<N3TeleportMessage>().Single();
        Assert.AreEqual(Identity.None, teleport.ChangePlayfield);
        Assert.AreEqual((line << 16) | playfieldId, teleport.Playfield2.Instance);
        Assert.AreEqual(expected.xf, teleport.Destination.X, 0.001f);
        Assert.AreEqual(expected.yf, teleport.Destination.Y, 0.001f);
        Assert.AreEqual(expected.zf, teleport.Destination.Z, 0.001f);
        Assert.AreEqual(heading.yf, teleport.Heading.Y, 0.001f);
        Assert.AreEqual(heading.wf, teleport.Heading.W, 0.001f);
        Assert.AreEqual(0, CountPackets<ZoneRedirectionMessage>(packets));
        Assert.AreEqual(SessionState.InPlay, session.State);
        Assert.AreSame(source, player.Playfield);
        Assert.AreSame(player, source.GetRequiredService<DynelRegistry>().PlayerEntities().Single());

        var next = new Vector3(expected.x + 0.1, expected.y, expected.z);
        fixture.Owner(source, () =>
        {
            simulation.TickSoftTriggers(source, 0.1);
            movement.Handle(PoseUpdate(player, next), session);
            simulation.TickSoftTriggers(source, 0.1);
        });
        Assert.AreEqual(next.x, player.Position.x, 0.001);
        Assert.AreEqual(0, CountPackets<N3TeleportMessage>(fixture.Packets(session)));
        new CharacterSnapshotService(fixture.Snapshots, fixture.Snapshots, new StubLogger()).Commit(player);
        Assert.AreEqual(playfieldId, fixture.Snapshots.Writes.Single().Playfield);
        Assert.AreEqual(player.Position.xf, fixture.Snapshots.Writes.Single().X, 0.001f);
    }

    [TestMethod]
    public void JobeResearch_surface_area_resolves_to_NascenseFrontier_line_four()
    {
        const int source = 4001;
        const int destination = 4310;
        const byte line = 4;
        var data = new GameDataStore(new StubLogger());
        PlayfieldGeometryData geometry = data.GetPlayfieldGeometry(source);
        var portal = geometry.Collision!.Teleportals.First(p => p.DestinationPlayfield == destination
            && p.DestinationLine == line);
        var destinations = new DestinationsCatalog();
        destinations.ConfigureRoot(data.RootPath);
        Assert.IsTrue(PortalDoorLandingResolver.TryResolveMidpointLanding(destinations, destination, line,
            out Vector3 expected, out _));
        using var simulation = PlayfieldWorldSimulation.Create(source, geometry,
            data.GetPlayfieldMetaData(source), destinations, data, new StubLogger());

        var center = new Vector3(portal.Area.Average(v => v.X), portal.Area.Average(v => v.Y),
            portal.Area.Average(v => v.Z));
        var overlaps = new HashSet<int>();
        Assert.IsTrue(simulation.TryResolveZoneCrossing(center.xf, center.zf, center, overlaps, default,
            out ZoneCrossing crossing));
        Assert.AreEqual(ZoneTriggerKind.Teleportal, crossing.Trigger.Kind);
        Assert.AreEqual(destination, crossing.DestPlayfieldId);
        Assert.AreEqual(line, crossing.Trigger.DestIndex);
        Assert.AreEqual(expected.x, crossing.Landing.x, 0.001);
        Assert.AreEqual(expected.y, crossing.Landing.y, 0.001);
        Assert.AreEqual(expected.z, crossing.Landing.z, 0.001);
        Assert.IsFalse(simulation.TryResolveZoneCrossing(center.xf, center.zf, center, overlaps, default, out _));
    }

    static (Vector3 Outside, Vector3 Inside) SurfaceEntry(AODB.Common.RDBObjects.SurfaceTeleportal portal)
    {
        float x = portal.Area.Average(v => v.X);
        float y = portal.Area.Average(v => v.Y);
        float z = portal.Area.Average(v => v.Z);
        float outside = portal.Area.Min(v => v.X) - 1;
        Assert.IsTrue(portal.Contains(x, z));
        // Begin with one point on either side, then approach within one accepted movement update.
        while (x - outside > 0.1f)
        {
            float sample = (outside + x) * 0.5f;
            if (portal.Contains(sample, z))
                x = sample;
            else
                outside = sample;
        }

        return (new Vector3(outside, y, z), new Vector3(x, y, z));
    }

    static CharDCMoveMessage PoseUpdate(Player player, Vector3 position) => new()
    {
        Identity = player.Identity,
        MoveType = (byte)MovementAction.Update,
        Coordinates = new SmokeLounge.AOtomation.Messaging.GameData.Vector3
        {
            X = position.xf, Y = position.yf, Z = position.zf
        },
        Heading = new SmokeLounge.AOtomation.Messaging.GameData.Quaternion
        {
            X = player.Rotation.xf, Y = player.Rotation.yf, Z = player.Rotation.zf, W = player.Rotation.wf
        }
    };

    [TestMethod]
    [DataRow(0.015625)]
    [DataRow(0.03125)]
    public void Snapshot_after_transfer_uses_simulated_position_not_requested_landing(double dt)
    {
        using var f = new Fixture(); var source = f.World(800); var destination = f.World(4582);
        var data = new ZoneEngine_New.Core.GameData.GameDataStore(new StubLogger());
        DestinationsCatalog.Instance.ConfigureRoot(data.RootPath);
        using var collision = PlayfieldWorldSimulation.Create(4582, data.GetPlayfieldGeometry(4582),
            data.GetPlayfieldMetaData(4582), DestinationsCatalog.Instance, data, new StubLogger());
        destination.WorldAccess.Instance = collision;
        var player = f.Player(source, 1);
        const double landingX = 923.0542;
        const double landingZ = 859.19006;
        Assert.IsTrue(collision.TryRaycastDown(new Vector3(landingX, 80, landingZ), 100, out var surface));
        // Start just above the surface so the new horizontal grounded sweep still
        // exercises a real correction, rather than requiring the old downward drift.
        var landing = new Vector3(landingX, surface.y + 0.015625, landingZ);
        player.Session!.TransferToPlayfield(destination, landing);
        f.Drain(source); f.Drain(destination);
        Assert.AreEqual(landing.y, player.Position.y, "Transfer publishes the requested coordinate before simulation.");
        f.Owner(destination, () => player.Motor.Tick(dt));
        double authoritativeY = player.Position.y;
        Assert.AreNotEqual(landing.y, authoritativeY, "This route must exercise a real post-arrival adjustment.");
        Assert.AreEqual(surface.y + N3Lite.VehicleSim.StepHeight,
            authoritativeY, 1e-4, "The vehicle lands a step height above the surface; DAO persistence must preserve that exact result.");
        var snapshot = new CharacterSnapshotService(f.Snapshots, f.Snapshots, new StubLogger());
        snapshot.Commit(player);
        var saved = f.Snapshots.Writes.Single();
        Assert.AreEqual((float)authoritativeY, saved.Y);
        Assert.AreEqual(authoritativeY, player.Position.y, "Snapshot/logout must not move the player.");
        Assert.AreEqual((float)landingX, saved.X); Assert.AreEqual((float)landingZ, saved.Z);
        destination.WorldAccess.Instance = null;
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Transfer_heading_reaches_destination_and_teleport_without_rotating_source(bool explicitDoorHeading)
    {
        using var f = new Fixture(); var outside = f.World(800); var inside = f.World(1186);
        var player = f.Player(outside, 1); var session = (ZoneSession)player.Session!;
        player.Rotation = new Quaternion(0, 0.6, 0, 0.8);
        var expected = explicitDoorHeading ? new Quaternion(0, 1, 0, 0) : player.Rotation;
        IZoneSession contract = session;
        if (explicitDoorHeading)
            contract.TransferToPlayfield(inside, new Vector3(175.00107, 5.01, 113.01496), expected);
        else
            contract.TransferToPlayfield(inside, new Vector3(175.00107, 5.01, 113.01496));
        Assert.AreEqual(0.6f, player.Rotation.yf, "Scheduling must not rotate the character on the source.");
        f.Drain(outside);
        Assert.AreEqual(0.6f, player.Rotation.yf);
        f.Drain(inside);
        Assert.AreEqual(expected.y, player.Rotation.y);
        Assert.AreEqual(expected.w, player.Rotation.w);
        var teleport = (N3TeleportMessage)new ZoneMessageCodec().Deserialize(f.Packets(session)[0])!.Body;
        Assert.AreEqual(expected.yf, teleport.Heading.Y);
        Assert.AreEqual(expected.wf, teleport.Heading.W);
    }

    [TestMethod]
    public void Transfer_does_not_replay_held_movement_when_release_arrives_during_loading()
    {
        using var f = new Fixture(); var outside = f.World(800); var inside = f.World(1186);
        var player = f.Player(outside, 1); var session = (ZoneSession)player.Session!;
        player.Motor.ApplyAction(MovementAction.ForwardStart);
        Assert.AreEqual((byte)1, player.Motor.BuildMovementStatus().FwdDir);
        session.TransferToPlayfield(inside, new Vector3(175.00107, 5.01, 113.01496));
        f.Drain(outside);
        new CharDCMoveMessageHandler().Handle(new CharDCMoveMessage { MoveType = (byte)MovementAction.ForwardStop }, session);
        Assert.AreEqual(SessionState.Loading, session.State);
        Assert.IsTrue(player.Motor.IsMoving);
        f.Drain(inside);
        var movement = player.BuildSpawnMessage().MovementStatus;
        Assert.IsFalse(player.Motor.IsMoving);
        Assert.AreEqual((byte)1, movement.FwdState);
        Assert.AreEqual((byte)0, movement.FwdDir);
        Assert.AreEqual((byte)MovementState.Run, movement.ModeId);
        player.Motor.ApplyAction(MovementAction.ForwardStart);
        Assert.IsTrue(player.Motor.IsMoving);
    }

    [TestMethod]
    public void Transfer_clears_old_path_and_directional_input_but_preserves_selected_speed_mode()
    {
        using var f = new Fixture(); var outside = f.World(800); var inside = f.World(1186);
        var player = f.Player(outside, 1);
        player.Motor.ApplyAction(MovementAction.SwitchToWalk);
        player.Motor.SetPath(new[] { new Vector3(10, 0, 20) });
        player.Motor.ApplyAction(MovementAction.StrafeLeftStart);
        player.Motor.ApplyAction(MovementAction.TurnRightStart);
        player.Motor.ApplyAction(MovementAction.JumpStart);
        player.Session!.TransferToPlayfield(inside, new Vector3(175.00107, 5.01, 113.01496));
        f.Drain(outside); f.Drain(inside);
        Assert.IsFalse(player.Motor.HasPath);
        Assert.AreEqual(MovementFlags.None, player.Motor.MovementFlags);
        var movement = player.BuildSpawnMessage().MovementStatus;
        Assert.AreEqual((byte)1, movement.FwdState);
        Assert.AreEqual((byte)1, movement.StrafeState);
        Assert.AreEqual((byte)1, movement.TurnState);
        Assert.AreEqual((byte)1, movement.JumpState);
        Assert.AreEqual((byte)MovementState.Walk, movement.ModeId);
        Assert.AreEqual((byte)MovementState.Walk, movement.LastSpeedMode);
    }

    [TestMethod]
    public void Departure_flushes_on_source_tick_and_arrival_waits_for_destination_tick()
    {
        using var f = new Fixture(); var a = f.World(500); var b = f.World(501);
        var p = f.Player(a, 1); var s = (ZoneSession)p.Session!;
        p.TryAddUploadedNano(999); p.MarkUploadedNanoDirty(999);
        f.Persist.Before = () => { Assert.AreSame(a, p.Playfield); Assert.IsTrue(f.Held(a)); Assert.IsFalse(f.Held(b)); };
        s.TransferToPlayfield(b, new Vector3(8, 9, 10), new Quaternion(0, 1, 0, 0));
        Assert.AreSame(a, p.Playfield); Assert.AreEqual(0, f.Persist.Count);
        f.Drain(a);
        Assert.IsNull(p.Playfield); Assert.AreEqual(1, f.Persist.Count); Assert.AreEqual(SessionState.Loading, s.State);
        Assert.AreEqual(0, f.Packets(s).Length);
        f.Drain(b);
        Assert.AreSame(b, p.Playfield); Assert.IsNull(p.Session); Assert.IsNull(s.Player);
        Assert.AreEqual(8d, p.Position.x); Assert.AreEqual(1d, p.Rotation.y);
        var packets = f.Packets(s); Assert.AreEqual(2, packets.Length);
        var codec = new ZoneMessageCodec(); var teleport = codec.Deserialize(packets[0])!;
        Assert.IsInstanceOfType<N3TeleportMessage>(teleport.Body);
        Assert.AreEqual(501, teleport.Header.Sender); Assert.AreEqual(1, teleport.Header.Receiver);
        Assert.IsInstanceOfType<ZoneRedirectionMessage>(codec.Deserialize(packets[1])!.Body);
        var redirect = (ZoneRedirectionMessage)codec.Deserialize(packets[1])!.Body;
        Assert.IsTrue(f.ClaimRedirect(1, redirect));
        Assert.IsFalse(f.ClaimRedirect(1, redirect));
        Assert.AreEqual(0x61, ((N3TeleportMessage)teleport.Body).Unknown1);
        f.Drain(a); f.Drain(b);
        Assert.AreEqual(0, f.Packets(s).Length); Assert.AreEqual(1, f.Persist.Count);
    }

    [TestMethod]
    public void Albtraum_public_portal_refuses_a_solo_player()
    {
        var data = new GameDataStore(new StubLogger());
        using var f = new Fixture();
        f.EnableRaidRouting(data, () => DateTime.UtcNow);
        Playfield inferno = f.World(4005);
        f.World(4337);
        Player solo = f.Player(inferno, 1);

        f.Owner(inferno, () => Assert.IsFalse(f.Manager.WithPlayfield(4337, solo,
            _ => Assert.Fail("The Albtraum portal routed a solo player into the shared playfield."))));
    }

    [TestMethod]
    [DataRow("THOH", 200)]
    [DataRow("TWOO", 200)]
    public void Albtraum_yutto_resolves_a_production_dialogue(string hash, int level)
    {
        var data = RequirementMaskTests.Data;
        var logger = new StubLogger();
        var scripts = new ZoneEngine_New.Core.Knubot.KnubotCatalog(data,
            new ZoneEngine_New.Core.Quests.QuestCatalog(data, logger), RequirementMaskTests.Catalog, logger);
        scripts.Reload();
        Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out _));
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 2 }, new StubItemBuilder())
        {
            SpawnHash = hash
        };
        Assert.IsTrue(scripts.TryResolve(npc, out _), $"Existing Albtraum Yutto {hash} has no dialogue.");
    }

    [TestMethod]
    public void Albtraum_native_portals_isolate_teams_and_release_the_vacant_instance()
    {
        const int resource = 4337, infernoId = 4005;
        var data = new GameDataStore(new StubLogger());
        DestinationsCatalog.Instance.ConfigureRoot(data.RootPath);
        using var f = new Fixture();
        f.EnableRaidRouting(data, () => DateTime.UnixEpoch);
        Playfield inferno = f.World(infernoId);
        Playfield first = f.World(RaidPlayfieldIds.Create(resource, 0), resourceId: resource);
        Playfield second = f.World(RaidPlayfieldIds.Create(resource, 1), resourceId: resource);
        Playfield fresh = f.World(RaidPlayfieldIds.Create(resource, 2), resourceId: resource);
        Player a = f.Player(inferno, 1), b = f.Player(inferno, 2);
        Player c = f.Player(inferno, 3), d = f.Player(inferno, 4);
        Player late = f.Player(inferno, 5);
        TeamService teams = f.Manager.Teams;
        foreach (Player actor in new[] { a, b, c, d, late })
        {
            actor.Name = "Tester " + actor.Identity.Instance;
            foreach (CharacterStat stat in CharacterHydrationValidator.RequiredSpawnStats)
                actor.Stats.Set(stat, 1, StatDetail.Base);
            actor.Stats.Set(CharacterStat.Flags, 0x00081241);
            actor.Stats.Set(CharacterStat.Expansion, 171);
            actor.Stats.Set(CharacterStat.HeadMesh, 40683);
            actor.Stats.Set(CharacterStat.Level, 220);
            actor.Stats.Set(CharacterStat.Scale, 100);
            actor.Stats.Set(CharacterStat.Health, 100);
            actor.Stats.Set(CharacterStat.MaxHealth, 100);
            teams.AttachPlayer(actor);
        }

        var enter = Portal(infernoId, AORebirth.Enums.FunctionType.TeleportProxy2);
        var leave = Portal(resource, AORebirth.Enums.FunctionType.LineTeleport);
        Assert.IsFalse(Use(a, enter));
        Invite(a, b);
        Invite(c, d);
        Assert.IsFalse(Use(a, enter), "A team without an active entry mission cannot open an instance.");
        SetQuest(a);
        SetQuest(c);
        Move(a, enter, first);
        Move(d, enter, second, opener: c);
        Move(b, enter, first);
        Action(a, CharacterActionType.TransferLeader, b);
        Assert.AreEqual(b.Identity.Instance, teams.GetTeam(a)?.LeaderId);
        Invite(b, late);
        Move(late, enter, first);
        Assert.IsFalse(f.Manager.CanTransferToRaid(first.Identity.Instance, d, inferno));
        Assert.IsFalse(f.Manager.RecordRaidEncounterDeath(first.Identity.Instance, "KGBP", () => true));

        ZoneSession deathSession = (ZoneSession)a.Session!;
        f.Owner(first, () =>
        {
            a.StoreSavePoint(infernoId, new Vector3(8, 0, 8));
            a.OnDeath();
            Assert.IsTrue(a.IsDead);
            a.Tick(3.0);
            Assert.IsFalse(a.IsDead);
        });
        FinishMove(a, deathSession, first, inferno);
        Move(b, leave, inferno);
        Assert.IsTrue(f.Manager.CanReconnectToRaid(first, late), "A resident teammate holds the existing instance.");
        Move(late, leave, inferno);
        Assert.IsTrue(f.Manager.TryResolveExpiredRaidLogin(first.Identity.Instance, a.Identity.Instance,
            out int fallback, out var position));
        Assert.AreEqual(infernoId, fallback);
        Assert.IsTrue(PortalDoorLandingResolver.TryResolveLineLanding(DestinationsCatalog.Instance, infernoId, 7,
            out var landing, out _));
        Assert.AreEqual(landing.x, position.x, 0.001);
        Assert.AreEqual(landing.y, position.y, 0.001);
        Assert.AreEqual(landing.z, position.z, 0.001);
        Move(a, enter, fresh);
        Assert.AreSame(second, c.Playfield);
        Assert.AreSame(second, d.Playfield);
        Assert.IsTrue(a.QuestLog!.Quests["VRXD"].IsActive);

        void SetQuest(Player actor)
        {
            var catalog = new ZoneEngine_New.Core.Quests.QuestCatalog(data, new StubLogger());
            Assert.IsTrue(catalog.TryGet("VRXD", out var template));
            actor.QuestLog = new ZoneEngine_New.Core.Quests.QuestLog();
            actor.QuestLog.Quests[template.Hash] = new ZoneEngine_New.Core.Quests.PlayerQuest
            {
                QuestId = template.Hash, Template = template, State = ZoneEngine_New.Core.Quests.QuestState.Active,
                Source = ZoneEngine_New.Core.Quests.QuestSource.Template
            };
        }

        ItemSpell Portal(int pf, AORebirth.Enums.FunctionType type) =>
            data.GetPlayfieldGeometry(pf).Dynels!.Dynels
                .SelectMany(dynel => DynelEventSpells.WithOnUseFromDynel(new ItemTemplate(), dynel).SpellList
                    .GetValueOrDefault(AORebirth.Enums.EventType.OnTargetInVicinity) ?? [])
                .Single(spell => spell.Is(type) && (pf != infernoId
                    || (PortalDoorLandingResolver.TryParseProxyDestination(spell.Arguments, 0f, false, out var route)
                        && route.PlayfieldId == resource)));

        bool Use(Player actor, ItemSpell spell)
        {
            bool result = false;
            f.Owner(actor.Playfield!, () => result = ItemUseFunctions.TryExecute(95351, actor, null, spell, new StubInventoryRepository(), new StubItemBuilder()));
            return result;
        }

        void Invite(Player leader, Player join)
        {
            Action(leader, CharacterActionType.TeamRequestInvite, join, 1);
            Action(join, CharacterActionType.TeamRequestReply, leader, 1);
        }

        void Action(Player actor, CharacterActionType action, Player target, int parameter = 0)
            => f.Owner(actor.Playfield!, () => Assert.IsTrue(teams.TryHandle(actor, new CharacterActionMessage
            { Identity = actor.Identity, Action = action, Target = target.Identity, Parameter2 = parameter })));

        void Move(Player actor, ItemSpell spell, Playfield destination, Player? opener = null)
        {
            if (opener != null)
                Move(opener, spell, destination);
            Playfield source = actor.Playfield!;
            ZoneSession session = (ZoneSession)actor.Session!;
            Assert.IsTrue(Use(actor, spell));
            FinishMove(actor, session, source, destination);
        }

        void FinishMove(Player actor, ZoneSession session, Playfield source, Playfield destination)
        {
            f.Drain(source);
            f.Drain(destination);
            Assert.AreSame(destination, actor.Playfield);
            var codec = new ZoneMessageCodec();
            var frames = f.Packets(session).Where(packet => packet.Length >= 20 &&
                (BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16, 4)) == (uint)N3MessageType.N3Teleport
                    || BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16, 4)) == (uint)SystemMessageType.ZoneRedirection))
                .Select(packet => codec.Deserialize(packet)?.Body).ToArray();
            Assert.AreEqual(destination.ResourceId, frames.OfType<N3TeleportMessage>().Single().ChangePlayfield.Instance);
            Assert.IsTrue(f.ClaimRedirect(actor.Identity.Instance, frames.OfType<ZoneRedirectionMessage>().Single()));
            Assert.AreEqual(SessionState.InPlay, f.ReconnectFromInbound(destination, actor).State);
        }
    }

    [TestMethod]
    public void Pandemonium_raids_zone_separately_and_a_member_cannot_bypass_their_lock()
    {
        const int exteriorId = 4328;
        const int resourceId = 4389;
        DateTime now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var data = new GameDataStore(new StubLogger());
        using var f = new Fixture();
        f.EnableRaidRouting(data, () => now);
        Playfield exterior = f.World(exteriorId);
        Playfield first = f.World(RaidPlayfieldIds.Create(resourceId, 0), resourceId: resourceId);
        Playfield second = f.World(RaidPlayfieldIds.Create(resourceId, 1), resourceId: resourceId);
        Player a = f.Player(exterior, 1);
        Player aLeader = f.Player(exterior, 2);
        Player late = f.Player(exterior, 3);
        Player bLeader = f.Player(exterior, 4);
        Player b = f.Player(exterior, 5);
        TeamService teams = f.Manager.Teams;
        foreach (Player member in new[] { a, aLeader, late, bLeader, b })
        {
            member.Name = "Fixture raider " + member.Identity.Instance;
            foreach (CharacterStat stat in CharacterHydrationValidator.RequiredSpawnStats)
                member.Stats.Set(stat, 1, StatDetail.Base);
            member.Stats.Set(CharacterStat.Flags, 0x00081241);
            member.Stats.Set(CharacterStat.Expansion, 171);
            member.Stats.Set(CharacterStat.HeadMesh, 40683);
            member.Stats.Set(CharacterStat.Level, 220);
            member.Stats.Set(CharacterStat.Scale, 100);
            member.Stats.Set(CharacterStat.Health, 100);
            member.Stats.Set(CharacterStat.MaxHealth, 100);
            teams.AttachPlayer(member);
        }

        Act(a, CharacterActionType.TeamRequestInvite, aLeader, 1);
        Act(aLeader, CharacterActionType.TeamRequestReply, a, 1);
        f.Owner(exterior, () => Assert.IsFalse(f.Manager.WithPlayfield(resourceId, a,
            _ => Assert.Fail("An ordinary team cannot enter the raid."))));
        Assert.IsTrue(teams.ConvertToRaid(a));
        Act(bLeader, CharacterActionType.TeamRequestInvite, b, 1);
        Act(b, CharacterActionType.TeamRequestReply, bLeader, 1);
        Assert.IsTrue(teams.ConvertToRaid(bLeader));

        Enter(a, first);
        Enter(aLeader, first);
        Enter(bLeader, second);
        Enter(b, second);
        Assert.IsTrue(f.Manager.CanReconnectToRaid(first, aLeader));
        Assert.IsTrue(f.Manager.TryResolveExpiredRaidLogin(first.Identity.Instance, aLeader.Identity.Instance,
            out int authoredExit, out _), "A full logout without a lock loses the RI reentry authority.");
        Assert.AreEqual(exteriorId, authoredExit);

        Act(a, CharacterActionType.TransferLeader, aLeader);
        Assert.AreEqual(aLeader.Identity.Instance, teams.GetTeam(a)?.LeaderId);
        f.Owner(first, () => Assert.IsTrue(f.Manager.RecordRaidEncounterDeath(first.Identity.Instance, "SLSC", () => true)));
        Assert.IsFalse(f.Manager.TryResolveExpiredRaidLogin(first.Identity.Instance, a.Identity.Instance, out _, out _));
        Assert.IsTrue(f.Manager.TryResolveExpiredRaidLogin(second.Identity.Instance, b.Identity.Instance, out _, out _));

        Act(aLeader, CharacterActionType.TeamRequestInvite, late, 1);
        Act(late, CharacterActionType.TeamRequestReply, aLeader, 1);
        Enter(late, first);
        Assert.IsTrue(f.Manager.TryResolveExpiredRaidLogin(first.Identity.Instance, late.Identity.Instance, out _, out _),
            "A late arrival did not inherit an earlier kill's lock.");

        ZoneSession deathSession = (ZoneSession)a.Session!;
        f.Owner(first, () =>
        {
            a.StoreSavePoint(exteriorId, new Vector3(8, 0, 8));
            a.OnDeath();
            Assert.IsTrue(a.IsDead);
            a.Tick(3.0);
            Assert.IsFalse(a.IsDead);
        });
        CompleteMove(a, deathSession, first, exterior);
        Act(a, CharacterActionType.LeaveTeam, a);
        Act(bLeader, CharacterActionType.TeamRequestInvite, a, 1);
        Act(a, CharacterActionType.TeamRequestReply, bLeader, 1);
        f.Owner(exterior, () => Assert.IsFalse(f.Manager.WithPlayfield(resourceId, a,
            _ => Assert.Fail("An incompatible domain lock cannot queue a move."))));
        Assert.AreSame(exterior, a.Playfield);
        Assert.AreSame(second, b.Playfield);

        Act(late, CharacterActionType.LeaveTeam, late);
        ZoneSession rejectedReconnect = f.ReconnectFromInbound(first, late);
        Assert.AreEqual(SessionState.Closed, rejectedReconnect.State);
        Assert.IsNull(late.Playfield);
        Assert.AreEqual(first.Identity.Instance, f.Snapshots.Writes.Last(write => write.Id == late.Identity.Instance).Playfield);
        Assert.IsTrue(f.Manager.TryResolveExpiredRaidLogin(first.Identity.Instance, late.Identity.Instance, out int lateExit, out _));
        Assert.AreEqual(exteriorId, lateExit);

        now = now.AddHours(4);
        Enter(a, second);
        f.Owner(second, () => Assert.IsTrue(f.Manager.RecordRaidEncounterDeath(second.Identity.Instance, "SLSC", () => true)));
        f.Owner(second, () => second.GetRequiredService<SpawnService>().LogoutPlayer(a));
        int saved = f.Snapshots.Writes.Last(write => write.Id == a.Identity.Instance).Playfield;
        Assert.AreEqual(second.Identity.Instance, saved);
        Assert.AreEqual(resourceId, RaidPlayfieldIds.ToClientId(saved));
        Assert.IsFalse(f.Manager.TryResolveExpiredRaidLogin(saved, a.Identity.Instance, out _, out _),
            "A real logout persists the private route and its active personal lock permits returning.");

        void Act(Player actor, CharacterActionType action, Player target, int parameter = 0)
            => f.Owner(actor.Playfield!, () => Assert.IsTrue(teams.TryHandle(actor,
                new CharacterActionMessage
                {
                    Identity = actor.Identity, Action = action, Target = target.Identity, Parameter2 = parameter
                })));

        void Enter(Player actor, Playfield expected)
        {
            ZoneSession session = (ZoneSession)actor.Session!;
            f.Owner(exterior, () => Assert.IsTrue(f.Manager.WithPlayfield(resourceId, actor, destination =>
            {
                Assert.AreSame(expected, destination);
                Assert.IsTrue(session.TransferToPlayfield(destination, new Vector3(8, 0, 8)));
            })));
            CompleteMove(actor, session, exterior, expected);
        }

        void CompleteMove(Player actor, ZoneSession session, Playfield source, Playfield destination)
        {
            f.Drain(source);
            Assert.IsNull(actor.Playfield);
            f.Drain(destination);
            Assert.AreSame(destination, actor.Playfield);
            Assert.IsNull(actor.Session);
            var codec = new ZoneMessageCodec();
            var messages = f.Packets(session)
                .Where(packet => HasSubtype(packet, PacketType.N3Message, (uint)N3MessageType.N3Teleport)
                    || HasSubtype(packet, PacketType.SystemMessage, (uint)SystemMessageType.ZoneRedirection))
                .Select(packet => codec.Deserialize(packet)?.Body).ToArray();
            var teleport = messages.OfType<N3TeleportMessage>().Single();
            Assert.AreEqual(destination.ResourceId, teleport.ChangePlayfield.Instance);
            Assert.AreEqual(destination.ResourceId, teleport.Playfield.Instance);
            Assert.IsTrue(f.ClaimRedirect(actor.Identity.Instance, messages.OfType<ZoneRedirectionMessage>().Single()));
            Assert.IsTrue(f.Manager.CanReconnectToRaid(destination, actor));
            ZoneSession connected = f.ReconnectFromInbound(destination, actor);
            Assert.AreEqual(SessionState.InPlay, connected.State);
            Assert.AreSame(actor, connected.Player);
            byte[][] reconnect = f.Packets(connected);
            Assert.HasCount(1, reconnect.Where(packet => HasSubtype(packet, PacketType.N3Message, (uint)N3MessageType.FullCharacter)).ToArray());
            var scfu = reconnect.Where(packet => HasSubtype(packet, PacketType.N3Message, (uint)N3MessageType.SimpleCharFullUpdate))
                .Select(packet => codec.Deserialize(packet)?.Body).OfType<SimpleCharFullUpdateMessage>()
                .Single(update => update.Identity == actor.Identity);
            Assert.AreEqual(destination.ResourceId,
                scfu.PlayfieldId);
        }

        static bool HasSubtype(byte[] packet, PacketType type, uint subtype)
            => packet.Length >= 20 && BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(2, 2)) == (ushort)type
                && BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16, 4)) == subtype;
    }

    [TestMethod]
    public void Pandemonium_native_vicinity_portals_keep_their_midpoint_routes()
    {
        var data = new GameDataStore(new StubLogger());
        var destinations = new DestinationsCatalog();
        destinations.ConfigureRoot(data.RootPath);
        var localPads = ReadPortals(4389, 4389);
        CollectionAssert.AreEqual(new byte[] { 4, 9, 12, 13 }, localPads.Select(p => p.DestinationIndex).Order().ToArray());
        var beastEntrances = ReadPortals(4390, 4391);
        Assert.HasCount(60, beastEntrances);
        Assert.IsTrue(beastEntrances.All(p => p.DestinationIndex == 1));

        PortalDestination[] ReadPortals(int source, int target)
        {
            var geometry = data.GetPlayfieldGeometry(source);
            Assert.IsNotNull(geometry.Dynels);
            List<PortalDestination> routes = [];
            foreach (var placement in geometry.Dynels.Dynels)
            {
                var events = DynelEventSpells.WithOnUseFromDynel(new ItemTemplate(), placement).SpellList;
                if (!events.TryGetValue(AORebirth.Enums.EventType.OnTargetInVicinity, out var spells))
                    continue;

                foreach (ItemSpell spell in spells)
                {
                    if (!spell.Is(AORebirth.Enums.FunctionType.TeleportProxy2)
                        || !PortalDoorLandingResolver.TryParseProxyDestination(spell.Arguments,
                            PortalDoorLandingResolver.Proxy2EntryDoorClearance, recordsReturn: false, out PortalDestination route)
                        || route.PlayfieldId != target || route.Kind != PortalLandingKind.DestinationMidpoint)
                        continue;

                    Assert.IsFalse(route.RecordsReturn);
                    Assert.IsTrue(PortalDoorLandingResolver.TryResolveMidpointLanding(destinations, target,
                        route.DestinationIndex, out _, out _));
                    routes.Add(route);
                }
            }
            return routes.ToArray();
        }
    }

    [TestMethod]
    public void Foremans_entrance_and_exit_transfer_two_independent_sessions()
    {
        const int roadId = 795, dungeonId = 1941;
        const int entranceId = unchecked((int)0xC009031Bu), exitId = unchecked((int)0xC03E0795u);
        var logger = new StubLogger();
        string root = AORebirth.Core.GameData.GameDataPaths.ResolveRuntimeRoot();
        var routes = TeleportDestinationCatalog.Load(root, logger);
        Assert.IsTrue(routes.TryGet(dungeonId, (int)IdentityType.Door, unchecked((uint)exitId),
            out int exterior, out int exteriorType, out uint exteriorDoor));
        Assert.AreEqual(roadId, exterior);
        Assert.AreEqual((int)IdentityType.Door, exteriorType);
        Assert.AreEqual(unchecked((uint)entranceId), exteriorDoor);
        var data = new GameDataStore(logger, routes, root);
        DestinationsCatalog.Instance.ConfigureRoot(data.RootPath);
        Assert.IsTrue(ProxyPlayfieldIds.TryCreate(roadId, entranceId, out int instanceId));

        using var f = new Fixture();
        f.EnableRaidRouting(data, () => DateTime.UtcNow);
        var road = f.World(roadId, authoredData: data);
        var dungeon = f.World(instanceId, resourceId: dungeonId, authoredData: data);
        var entrance = DoorPose(roadId, entranceId);
        var exit = DoorPose(dungeonId, exitId);
        Assert.IsTrue(PortalDoorLandingResolver.TryResolveDoorLanding(data.GetPlayfieldGeometry(roadId), entranceId,
            PortalDoorLandingResolver.ExitDoorClearance, out Vector3 expected));

        var first = f.Player(road, 10101);
        var second = f.Player(dungeon, 10102);
        first.Name = "Foremans tester";
        foreach (CharacterStat stat in CharacterHydrationValidator.RequiredSpawnStats)
            first.Stats.Set(stat, 1, StatDetail.Base);
        first.Stats.Set(CharacterStat.Flags, 0x00081241);
        first.Stats.Set(CharacterStat.Expansion, 171);
        first.Stats.Set(CharacterStat.HeadMesh, 40683);
        first.Stats.Set(CharacterStat.Level, 85);
        first.Stats.Set(CharacterStat.Scale, 100);
        first.Stats.Set(CharacterStat.Health, 100);
        first.Stats.Set(CharacterStat.MaxHealth, 100);
        var entering = (ZoneSession)first.Session!;
        WalkAcross(road, first, entrance);
        f.Drain(road);
        f.Drain(dungeon);
        Assert.AreSame(dungeon, first.Playfield);
        Assert.HasCount(1, Teleports(entering));
        Assert.AreEqual(roadId, first.Stats.GetOrZero(CharacterStat.ExternalPlayfieldInstance));
        Assert.AreEqual(entranceId, first.Stats.GetOrZero(CharacterStat.ExternalDoorInstance));

        var firstExit = f.ReconnectFromInbound(dungeon, first);
        Assert.AreEqual(SessionState.InPlay, firstExit.State);
        f.ExpireZoneGrace(dungeon, first);
        var secondExit = (ZoneSession)second.Session!;
        Assert.AreEqual(0, second.Stats.GetOrZero(CharacterStat.ExternalPlayfieldInstance));
        WalkAcross(dungeon, first, exit);
        WalkAcross(dungeon, second, exit);
        Assert.AreEqual(entranceId, first.Stats.GetOrZero(CharacterStat.ExternalDoorInstance));
        f.Drain(dungeon);
        Assert.AreEqual(entranceId, first.Stats.GetOrZero(CharacterStat.ExternalDoorInstance));
        f.Drain(road);

        VerifyArrived(first, firstExit);
        VerifyArrived(second, secondExit);

        Vector3 DoorPose(int pf, int id)
        {
            var door = data.GetPlayfieldGeometry(pf).Dynels!.Dynels.Single(
                d => d.IdentityType == (int)IdentityType.Door && d.IdentityInstance == id);
            return new Vector3(door.Position.X, door.Position.Y, door.Position.Z);
        }

        void WalkAcross(Playfield playfield, Player player, Vector3 door)
        {
            var world = playfield.WorldAccess.Instance!;
            f.Owner(playfield, () =>
            {
                player.MarkClientInPlay(DateTime.UtcNow.AddSeconds(-5));
                player.Motor.Warp(new Vector3(door.x + 6, door.y, door.z));
                // The fixture warps to the approach. Only the following walk should sample a crossing.
                world.DropCharacterTriggerMemory(player.Identity.Instance);
                world.TickSoftTriggers(playfield, 0.1);
                player.Motor.Warp(door);
                world.TickSoftTriggers(playfield, 0.1);
                Assert.IsTrue(player.Session!.IsTransferring, $"Character {player.Identity.Instance} did not start zoning.");
                world.TickSoftTriggers(playfield, 0.1);
            });
        }

        N3TeleportMessage[] Teleports(ZoneSession session)
        {
            var codec = new ZoneMessageCodec();
            return f.Packets(session).Select(packet => codec.Deserialize(packet)?.Body)
                .OfType<N3TeleportMessage>().ToArray();
        }

        void VerifyArrived(Player player, ZoneSession session)
        {
            Assert.AreSame(road, player.Playfield);
            var teleport = Teleports(session).Single();
            Assert.AreEqual(roadId, teleport.ChangePlayfield.Instance);
            Assert.AreEqual(expected.xf, teleport.Destination.X, 0.001f);
            Assert.AreEqual(expected.yf, teleport.Destination.Y, 0.001f);
            Assert.AreEqual(expected.zf, teleport.Destination.Z, 0.001f);
            Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.ExternalPlayfieldInstance));
            Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.ExternalDoorInstance));
        }
    }

    [TestMethod]
    public void Aborted_door_transfer_preserves_return_entrance_until_successful_retry()
    {
        using var f = new Fixture();
        var inside = f.World(1941);
        var refused = f.World(795);
        var reachable = f.World(800);
        var player = f.Player(inside, 10203);
        var session = (ZoneSession)player.Session!;
        const int originalDoor = unchecked((int)0xC009031Bu);
        new ProxyReturn { PlayfieldId = 795, DoorInstance = originalDoor }.Apply(player);

        Assert.IsTrue(session.TransferToPlayfield(refused, new Vector3(8, 0, 8), player.Rotation,
            stillAuthorized: null, returnEntrance: default(ProxyReturn)));
        f.Drain(inside);
        refused.Dispose();
        f.Drain(inside);
        Assert.AreSame(inside, player.Playfield);
        Assert.AreEqual(SessionState.InPlay, session.State);
        Assert.AreEqual(795, player.Stats.GetOrZero(CharacterStat.ExternalPlayfieldInstance));
        Assert.AreEqual(originalDoor, player.Stats.GetOrZero(CharacterStat.ExternalDoorInstance));
        Assert.AreEqual(0, CountPackets<N3TeleportMessage>(f.Packets(session)));

        Assert.IsTrue(session.TransferToPlayfield(reachable, new Vector3(8, 0, 8), player.Rotation,
            stillAuthorized: null, returnEntrance: default(ProxyReturn)));
        f.Drain(inside);
        f.Drain(reachable);
        Assert.AreSame(reachable, player.Playfield);
        Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.ExternalDoorInstance));
        Assert.AreEqual(1, CountPackets<N3TeleportMessage>(f.Packets(session)));
    }

    [TestMethod]
    public void Refused_cross_instance_exit_restores_source_snapshot_and_return_entrance_together()
    {
        using var f = new Fixture();
        var inside = f.World(1941);
        var player = f.Player(inside, 10204);
        const int originalDoor = unchecked((int)0xC009031Bu);
        new ProxyReturn { PlayfieldId = 795, DoorInstance = originalDoor }.Apply(player);
        using var persistence = new CharacterSnapshotService(f.Snapshots, f.Snapshots, new StubLogger());

        persistence.CommitForTransfer(player, 795, new Vector3(1934, 17, 774), player.Rotation, default(ProxyReturn));
        Assert.AreEqual(795, f.Snapshots.Writes.Single().Playfield);
        Assert.AreEqual(0, f.Snapshots.LastSnapshotOnline);
        Assert.AreEqual(0, SavedStat(CharacterStat.ExternalDoorInstance));
        Assert.AreEqual(originalDoor, player.Stats.GetOrZero(CharacterStat.ExternalDoorInstance));

        persistence.RestoreSourceAfterRefusedTransfer(player);
        Assert.AreEqual(1941, f.Snapshots.Writes.Last().Playfield);
        Assert.AreEqual(player.Position.xf, f.Snapshots.Writes.Last().X);
        Assert.AreEqual(1, f.Snapshots.LastSnapshotOnline);
        Assert.AreEqual(795, SavedStat(CharacterStat.ExternalPlayfieldInstance));
        Assert.AreEqual(originalDoor, SavedStat(CharacterStat.ExternalDoorInstance));

        int SavedStat(CharacterStat stat) =>
            f.Snapshots.LastSnapshotStats.Single(record => record.StatId == (int)stat).StatValue;
    }

    [TestMethod]
    public void FairTrade_repeated_zone_returns_replay_all_63_vending_machines()
    {
        using var f = new Fixture();
        Playfield fairTrade = f.World(1186);
        Playfield outside = f.World(655);
        Player player = f.Player(fairTrade, 1);
        DynelRegistry registry = fairTrade.GetRequiredService<DynelRegistry>();
        PlayfieldLocality locality = fairTrade.GetRequiredService<PlayfieldLocality>();

        for (int index = 0; index < 63; index++)
        {
            int instance = unchecked((int)(0xC00004A2u | ((uint)index << 16)));
            var shop = new VendingMachine(
                new Identity
                {
                    Type = IdentityType.VendingMachine,
                    Instance = instance
                },
                new ItemTemplate { Id = 300000 + index, Name = "Fair Trade shop " + index });
            shop.Playfield = fairTrade;
            shop.SpawnSource = SpawnSource.StaticDynel;
            Assert.IsTrue(registry.TryRegister(shop));
            locality.RegisterDynel(shop);
        }

        ZoneSession current = (ZoneSession)player.Session!;
        locality.ActivatePlayerVisibility(player);
        Assert.AreEqual(63, CountPackets<VendingMachineFullUpdateMessage>(f.Packets(current)));

        for (int cycle = 0; cycle < 2; cycle++)
        {
            current.TransferToPlayfield(outside, new Vector3(8, 0, 0));
            f.Drain(fairTrade);
            Assert.IsNull(player.Playfield);
            Assert.IsFalse(registry.TryGet(player.Identity, out _));
            Assert.HasCount(0, f.Packets(current),
                "The client clears visible shops on playfield change. Departure sends no per-shop Despawn.");

            f.Drain(outside);
            f.Packets(current);
            ZoneSession outsideSession = f.Reconnect(outside, player);
            f.Packets(outsideSession);

            outsideSession.TransferToPlayfield(fairTrade, new Vector3(175.00107, 5.01, 113.01496));
            f.Drain(outside);
            f.Drain(fairTrade);
            f.Packets(outsideSession);

            current = f.Reconnect(fairTrade, player);
            byte[][] returnPackets = f.Packets(current);
            Assert.AreEqual(63, CountPackets<VendingMachineFullUpdateMessage>(returnPackets),
                "All Fair Trade shops must be visible after return cycle " + cycle + ".");
            AssertVendingUpdatesPrecedeFullCharacter(returnPackets, cycle);
        }
    }

    static int CountPackets<TBody>(byte[][] packets)
    {
        var codec = new ZoneMessageCodec();
        return packets.Count(packet => codec.Deserialize(packet)?.Body is TBody);
    }

    static void AssertVendingUpdatesPrecedeFullCharacter(byte[][] packets, int cycle)
    {
        var codec = new ZoneMessageCodec();
        var bodies = packets.Select(packet => codec.Deserialize(packet)?.Body).ToArray();
        int fullCharacterIndex = Array.FindIndex(bodies, body => body is FullCharacterMessage);
        Assert.IsTrue(fullCharacterIndex >= 0, "Reconnect must include FullCharacter on cycle " + cycle + ".");
        Assert.AreEqual(63, bodies.Take(fullCharacterIndex).Count(body => body is VendingMachineFullUpdateMessage),
            "Every Fair Trade shop must be established before FullCharacter on cycle " + cycle + ".");
        Assert.AreEqual(0, bodies.Skip(fullCharacterIndex + 1).Count(body => body is VendingMachineFullUpdateMessage),
            "Complete visibility activation must not duplicate shops after FullCharacter on cycle " + cycle + ".");
    }

    [TestMethod]
    public void Abandoned_redirect_expires_on_destination_tick_and_releases_ownership_once()
    {
        using var f = new Fixture(); var a = f.World(500); var b = f.World(501);
        var p = f.Player(a, 1); var lease = new Lease(); p.AttachOnlineOwnership(lease);
        p.Session!.TransferToPlayfield(b, new Vector3(8, 9, 10)); f.Drain(a); f.Drain(b);
        Assert.AreEqual(PlayerConnectionPhase.LinkDead, p.ConnectionPhase);
        Assert.IsNotNull(p.LinkDeadUntilUtc); Assert.IsTrue(p.LinkDeadUntilUtc > DateTime.UtcNow);
        Assert.IsTrue(f.Manager.FindPlayer(1, out var owner)); Assert.AreSame(p, owner);
        Assert.AreEqual(0, lease.Released); Assert.AreEqual(0, f.Snapshots.Writes.Count);
        p.LinkDeadUntilUtc = DateTime.UtcNow.AddSeconds(-1);
        f.Owner(b, () => b.GetRequiredService<SpawnService>().Tick());
        f.Owner(b, () => b.GetRequiredService<SpawnService>().Tick());
        Assert.IsNull(p.Playfield); Assert.IsFalse(f.Manager.FindPlayer(1, out _));
        Assert.IsFalse(b.GetRequiredService<DynelRegistry>().TryGet(p.Identity, out _));
        Assert.AreEqual(1, lease.Released); Assert.AreEqual(1, f.Snapshots.Writes.Count);
        Assert.AreEqual(501, f.Snapshots.Writes[0].Playfield); Assert.AreEqual(8f, f.Snapshots.Writes[0].X);
    }

    [TestMethod]
    public void Redirect_reconnect_clears_deadline_and_old_transport_cannot_release_new_session()
    {
        using var f = new Fixture(); var a = f.World(500); var b = f.World(501);
        var p = f.Player(a, 1); var old = (ZoneSession)p.Session!; var lease = new Lease(); p.AttachOnlineOwnership(lease);
        old.TransferToPlayfield(b, new Vector3(8, 0, 0)); f.Drain(a); f.Drain(b);
        p.LinkDeadUntilUtc = DateTime.UtcNow.AddSeconds(-1);
        var current = f.Session(); p.EnterOnline(current); old.Close();
        f.Owner(b, () => b.GetRequiredService<SpawnService>().Tick());
        Assert.AreEqual(PlayerConnectionPhase.Online, p.ConnectionPhase); Assert.IsNull(p.LinkDeadUntilUtc);
        Assert.AreSame(current, p.Session); Assert.AreSame(p, current.Player); Assert.AreSame(b, p.Playfield);
        Assert.IsTrue(f.Manager.FindPlayer(1, out var owner)); Assert.AreSame(p, owner);
        Assert.AreEqual(0, lease.Released); Assert.AreEqual(0, f.Snapshots.Writes.Count);
    }

    [TestMethod]
    public void Reciprocal_owner_tick_transfers_never_enter_the_other_tick_lock()
    {
        using var f = new Fixture(); var a = f.World(500); var b = f.World(501);
        var p = f.Player(a, 1); var q = f.Player(b, 2);
        using var ready = new Barrier(2);
        Task first = Task.Run(() => f.Owner(a, () => { Assert.IsTrue(ready.SignalAndWait(TimeSpan.FromSeconds(5))); p.Session!.TransferToPlayfield(b, new Vector3(2, 0, 0)); }));
        Task second = Task.Run(() => f.Owner(b, () => { Assert.IsTrue(ready.SignalAndWait(TimeSpan.FromSeconds(5))); q.Session!.TransferToPlayfield(a, new Vector3(3, 0, 0)); }));
        Assert.IsTrue(Task.WaitAll([first, second], TimeSpan.FromSeconds(5)), "Reciprocal departure must not wait on the foreign tick.");
        p.TryAddUploadedNano(999); q.TryAddUploadedNano(999); p.MarkUploadedNanoDirty(999); q.MarkUploadedNanoDirty(999);
        f.Persist.Before = () => Assert.IsTrue(ready.SignalAndWait(TimeSpan.FromSeconds(5)));
        Task departA = Task.Run(() => f.Drain(a)), departB = Task.Run(() => f.Drain(b));
        Assert.IsTrue(Task.WaitAll([departA, departB], TimeSpan.FromSeconds(5)), "Opposite flushed departures must not enter the foreign tick lock.");
        f.Persist.Before = null;
        Parallel.Invoke(() => f.Drain(a), () => f.Drain(b));
        Assert.AreSame(b, p.Playfield); Assert.AreSame(a, q.Playfield);
        Assert.IsTrue(f.Manager.FindPlayer(1, out var owner)); Assert.AreSame(p, owner);
    }

    [TestMethod]
    public void Background_writer_close_cannot_deadlock_a_departure_waiting_for_persistence()
    {
        using var f = new Fixture(); var a = f.World(500); var b = f.World(501);
        var p = f.Player(a, 1); var s = (ZoneSession)p.Session!;
        using var writerHeld = new ManualResetEventSlim(); using var closeNow = new ManualResetEventSlim();
        Task writer = Task.Run(() => { lock (p.PersistenceGate) { writerHeld.Set(); Assert.IsTrue(closeNow.Wait(TimeSpan.FromSeconds(5))); s.Close(); } });
        Assert.IsTrue(writerHeld.Wait(TimeSpan.FromSeconds(5)));
        s.TransferToPlayfield(b, new Vector3(8, 0, 0));
        Task departure = Task.Run(() => f.Owner(a, () => { closeNow.Set(); f.Drain(a); }));
        Assert.IsTrue(Task.WaitAll([writer, departure], TimeSpan.FromSeconds(5)), "Departure cannot hold Session while awaiting the writer's PersistenceGate.");
        f.Drain(b); Assert.AreSame(a, p.Playfield); Assert.IsNull(p.Session);
    }

    [TestMethod]
    public void Late_socket_close_after_disposed_playfield_does_not_resolve_its_child_provider()
    {
        using var f = new Fixture(); var a = f.World(500); var p = f.Player(a, 1); var s = (ZoneSession)p.Session!;
        // A pending progression write defers logout, leaving the transport attached
        // while shutdown disposes playfield-local services.
        p.SaveState.BeginProgression([]);
        a.Dispose();
        Assert.IsTrue(a.IsDisposed);
        Assert.AreSame(p, s.Player);
        Assert.AreSame(s, p.Session);
        Assert.AreSame(a, p.Playfield);

        s.Close();
        s.Close();
        Assert.AreEqual(SessionState.Closed, s.State);
        Assert.IsNull(s.Player);
        Assert.IsNull(p.Session);
        Assert.AreEqual(PlayerConnectionPhase.LinkDead, p.ConnectionPhase);

        p.SaveState.EndProgression(quarantined: false, work => a.DispatchPlayerProjection(p, work));
        f.Manager.UnregisterPlayer(p);
    }

    [TestMethod]
    public void Failed_flush_retains_source_actor_session_and_dirty_work_without_arrival()
    {
        using var f = new Fixture(); var a = f.World(500); var b = f.World(501);
        var p = f.Player(a, 1); var s = (ZoneSession)p.Session!; p.TryAddUploadedNano(999); p.MarkUploadedNanoDirty(999);
        f.Persist.Fail = true;
        s.TransferToPlayfield(b, new Vector3(8, 0, 0));
        Assert.ThrowsExactly<InvalidOperationException>(() => f.Drain(a));
        Assert.AreSame(a, p.Playfield); Assert.AreSame(s, p.Session); Assert.AreEqual(SessionState.InPlay, s.State);
        Assert.IsTrue(p.HasDirtyUploadedNanos); f.Drain(b); Assert.AreSame(a, p.Playfield);
        f.Persist.Fail = false;
    }

    [TestMethod]
    public void Disposed_destination_returns_detached_actor_on_source_tick_only()
    {
        using var f = new Fixture(); var a = f.World(500); var b = f.World(501);
        var p = f.Player(a, 1); var s = (ZoneSession)p.Session!;
        s.TransferToPlayfield(b, new Vector3(8, 0, 0)); f.Drain(a);
        b.Dispose(); Assert.IsNull(p.Playfield);
        f.Drain(a); Assert.AreSame(a, p.Playfield); Assert.AreSame(s, p.Session);
        Assert.AreEqual(SessionState.InPlay, s.State); Assert.AreEqual(1d, p.Position.x);
        Assert.AreEqual(0, f.Snapshots.Writes.Count);
    }

    [TestMethod]
    public void Destination_collision_preserves_foreign_actor_and_returns_original()
    {
        using var f = new Fixture(); var a = f.World(500); var b = f.World(501);
        var p = f.Player(a, 1); var s = (ZoneSession)p.Session!;
        var collision = TestWorld.CreatePlayer(1); collision.Playfield = b;
        b.GetRequiredService<DynelRegistry>().Register(collision);
        s.TransferToPlayfield(b, new Vector3(8, 0, 0)); f.Drain(a); f.Drain(b); f.Drain(a);
        Assert.AreSame(a, p.Playfield);
        Assert.IsTrue(b.GetRequiredService<DynelRegistry>().TryGet(p.Identity, out var still)); Assert.AreSame(collision, still);
        Assert.AreEqual(0, f.Packets(s).Length);
        b.GetRequiredService<DynelRegistry>().UnregisterExact(collision);
    }

    [TestMethod]
    public void Transport_close_returns_same_actor_linkdead_without_binding_a_replacement_session()
    {
        using var f = new Fixture(); var a = f.World(500); var b = f.World(501);
        var p = f.Player(a, 1); var s = (ZoneSession)p.Session!;
        s.TransferToPlayfield(b, new Vector3(8, 0, 0)); f.Drain(a); s.Close();
        f.Drain(b); f.Drain(a);
        Assert.AreSame(a, p.Playfield); Assert.IsNull(p.Session); Assert.IsNull(s.Player);
        Assert.AreEqual(PlayerConnectionPhase.LinkDead, p.ConnectionPhase); Assert.IsNotNull(p.LinkDeadUntilUtc);
        var replacement = f.Session(); p.EnterOnline(replacement); f.Drain(b); f.Drain(a);
        Assert.AreSame(replacement, p.Session); Assert.AreSame(p, replacement.Player);
    }

    [TestMethod]
    public void Source_shutdown_recovers_pending_departure_then_snapshots_original_location_once()
    {
        using var f = new Fixture(); var a = f.World(500); var b = f.World(501);
        var p = f.Player(a, 1); var lease = new Lease(); p.AttachOnlineOwnership(lease);
        p.Session!.TransferToPlayfield(b, new Vector3(8, 0, 0)); f.Drain(a);
        a.Dispose(); f.Drain(b);
        Assert.IsNull(p.Playfield); Assert.IsFalse(f.Manager.FindPlayer(1, out _));
        Assert.AreEqual(1, lease.Released); Assert.AreEqual(1, f.Snapshots.Writes.Count);
        Assert.AreEqual(500, f.Snapshots.Writes[0].Playfield); Assert.AreEqual(1f, f.Snapshots.Writes[0].X);
    }

    [TestMethod]
    public void Both_playfield_shutdown_orders_dispose_pending_owner_once()
    {
        foreach (bool sourceFirst in new[] { false, true })
        {
            using var f = new Fixture(); var a = f.World(500); var b = f.World(501);
            var p = f.Player(a, 1); var lease = new Lease(); p.AttachOnlineOwnership(lease);
            p.Session!.TransferToPlayfield(b, new Vector3(8, 0, 0)); f.Drain(a);
            if (sourceFirst) { a.Dispose(); b.Dispose(); } else { b.Dispose(); a.Dispose(); }
            Assert.IsNull(p.Playfield); Assert.AreEqual(1, f.Snapshots.Writes.Count); Assert.AreEqual(1, lease.Released);
        }
    }

    [TestMethod]
    public void Late_departure_or_arrival_cannot_steal_replacement_character_authority()
    {
        foreach (bool departed in new[] { false, true })
        {
            using var f = new Fixture(); var a = f.World(500); var b = f.World(501);
            var old = f.Player(a, 1); var s = (ZoneSession)old.Session!;
            s.TransferToPlayfield(b, new Vector3(8, 0, 0)); if (departed) f.Drain(a);
            f.Manager.UnregisterPlayer(old);
            var current = TestWorld.CreatePlayer(1); f.Manager.RegisterPlayer(current);
            f.Drain(a); f.Drain(b); f.Drain(a);
            Assert.IsTrue(f.Manager.FindPlayer(1, out var owner)); Assert.AreSame(current, owner);
            Assert.IsNull(current.Playfield); Assert.AreEqual(0, f.Snapshots.Writes.Count);
            Assert.IsTrue(old.IsPersistenceQuarantined); Assert.IsNull(old.Playfield);
            Assert.IsFalse(a.GetRequiredService<DynelRegistry>().TryGet(old.Identity, out _));
        }
    }

    sealed class Lease : IDisposable { public int Released; public void Dispose() => Released++; }

    internal sealed class Fixture : IDisposable
    {
        internal readonly PlayfieldManager Manager;
        internal readonly PersistStore Persist = new();
        internal readonly SnapshotStore Snapshots = new();
        Dictionary<int, Playfield>? _routedPlayfields;
        readonly InventoryFlushService _flush;
        readonly TradeService _trades = Blank<TradeService>();
        readonly List<Playfield> _worlds = [];
        readonly List<PlayfieldWorldSimulation> _simulations = [];
        readonly List<ZoneSession> _sessions = [];
        readonly ZoneRedirects _redirects = new();
        readonly bool _runPlayfieldShutdown;
        internal Fixture(bool runPlayfieldShutdown = true, ICharacterCoalesceCommit? inventoryPersistence = null, PlayfieldManager? manager = null)
        {
            _runPlayfieldShutdown = runPlayfieldShutdown;
            Manager = manager ?? Blank<PlayfieldManager>();
            if (manager != null)
            {
                _routedPlayfields = [];
                Set(Manager, "_playfields", _routedPlayfields);
            }
            Set(Manager, "_sync", new Lock()); Set(Manager, "_playersByCharacterId", new Dictionary<int, Player>());
            Set(Manager, "_pendingMoveByCharacter", new ConcurrentDictionary<int, int>());
            Set(Manager, "<Teams>k__BackingField", new TeamService(dispatchOnOwner: (player, action) =>
                player.Playfield?.DispatchPlayerProjection(player, action)));
            _flush = new InventoryFlushService(new Lazy<PlayfieldManager>(() => Manager), inventoryPersistence ?? Persist, new StubLogger());
            Set(_trades, "_gate", new object()); Set(_trades, "_byPlayer", new Dictionary<int, TradeSession>());
        }
        internal InventoryFlushService Flush => _flush;

        internal void EnableRaidRouting(IGameData data, Func<DateTime> utcNow)
        {
            _routedPlayfields = [];
            Set(Manager, "_playfields", _routedPlayfields);
            Set(Manager, "_building", new ConcurrentDictionary<int, Lazy<Task<Playfield>>>());
            Set(Manager, "_gameData", data);
            Set(Manager, "_raidPlayfields", new RaidPlayfieldRegistry(utcNow));
        }
        internal Playfield World(int id, IItemTemplateCatalog? itemCatalog = null, IItemBuilder? itemBuilder = null,
            Func<long>? milliseconds = null, int resourceId = 0, IGameData? authoredData = null,
            Action<IServiceCollection>? configure = null, TimeProvider? clock = null, Random? deathEventRandom = null)
        {
            var world = Blank<Playfield>(); var registry = new DynelRegistry(); var logger = new StubLogger();
            var metadata = authoredData?.GetPlayfieldMetaData(resourceId > 0 ? resourceId : id);
            var locality = new PlayfieldLocality(id, metadata);
            if (metadata != null) Set(world, "<MetaData>k__BackingField", metadata);
            Set(world, "<Identity>k__BackingField", new Identity { Type = IdentityType.Playfield2, Instance = id });
            Set(world, "<ResourceId>k__BackingField", resourceId > 0 ? resourceId : id);
            Set(world, "_tickSync", new Lock()); Set(world, "_inbound", new PlayfieldInboundQueue());
            Set(world, "_lifecycleSync", new Lock());
            Set(world, "_outgoingTransfers", new ConcurrentDictionary<PlayfieldTransfer, byte>());
            Set(world, "_incomingTransfers", new ConcurrentDictionary<PlayfieldTransfer, byte>());
            Set(world, "_pendingStatRebases", new ConcurrentDictionary<Character, byte>());
            Set(world, "_dynelRegistry", registry); Set(world, "_logger", logger); Set(world, "_playfieldManager", Manager);
            Set(world, "<FightModes>k__BackingField", DistrictFightModes.None);
            itemCatalog ??= new StubCatalog(); itemBuilder ??= new StubItemBuilder();
            var accepted = new NpcContentActivationService(world, registry, locality, itemBuilder, itemCatalog);
            var contentData = authoredData ?? new StubGameData(HashItemCatalog.Parse("{}"))
            {
                RootPath = AORebirth.Core.GameData.GameDataPaths.ResolveRuntimeRoot(),
                ConfiguredExitProxyDoorInstances = []
            };
            // Tests without real geometry need an admissible destination that leaves their synthetic landings alone.
            var floor = new CollisionTriangleMesh(
                [new NumVector3(0, -1000, 0), new NumVector3(32, -1000, 0), new NumVector3(0, -1000, 32)],
                [new CollisionTriangle(0, 2, 1)]);
            var geometry = authoredData?.GetPlayfieldGeometry(world.ResourceId)
                ?? new PlayfieldGeometryData { Collision = new PlayfieldCollisionSet(id, [floor], null) };
            var simulation = authoredData == null
                ? PlayfieldWorldSimulation.Create(id, geometry, metadata, new DestinationsCatalog(), contentData, logger)
                : PlayfieldWorldSimulation.Create(world.ResourceId, geometry, metadata, DestinationsCatalog.Instance,
                    contentData, logger, itemCatalog);
            _simulations.Add(simulation);
            var minter = new HashItemMinter(contentData, itemCatalog, itemBuilder);
            var snapshot = new CharacterSnapshotService(Snapshots, Snapshots, logger);
            var collection = new ServiceCollection().AddSingleton(world).AddSingleton(registry).AddSingleton(locality)
                .AddSingleton<IZoneLogger>(logger)
                .AddSingleton<IItemTemplateCatalog>(itemCatalog)
                .AddSingleton<IItemBuilder>(itemBuilder)
                .AddSingleton<IInventoryRepository>(new StubInventoryRepository())
                .AddSingleton(provider => new SpawnService(provider, registry, logger, world, Manager, contentData,
                    itemBuilder, minter, _flush, _trades, snapshot, deathEventClock: clock, deathEventRandom: deathEventRandom))
                .AddSingleton(provider => new HashSpawnSystem(world, provider.GetRequiredService<SpawnService>(),
                    contentData, logger, clock: clock))
                .AddSingleton<IGameData>(contentData)
                .AddSingleton(Manager).AddSingleton(Manager.Teams).AddSingleton(new WorldSimulationAccess { Instance = simulation })
                .AddSingleton(new AreaTriggerService(world, registry, StaticObjectStateMachineCatalog.Empty, logger))
                .AddSingleton(new PetService(world, contentData, logger))
                .AddSingleton(new InventoryMoveService(logger, _flush, Blank<InventoryActionService>()))
                .AddSingleton(_trades)
                .AddSingleton(new QuestPropService(world, registry, locality, new StubCatalog(), null!))
                .AddSingleton(accepted);
            configure?.Invoke(collection);
            var services = collection.BuildServiceProvider();
            Set(world, "_serviceProvider", services);
            _routedPlayfields?.Add(id, world);
            _worlds.Add(world); return world;
        }
        internal Player Player(Playfield world, int id)
        {
            var player = TestWorld.CreatePlayer(id); player.Position = new Vector3(id, 0, 0); player.Playfield = world;
            player.Stats.Set(CharacterStat.Health, 100); player.Stats.Set(CharacterStat.MaxHealth, 100);
            ZoneSession session = Session();
            BindHandoff(session, id);
            player.EnterOnline(session); Manager.RegisterPlayer(player);
            world.GetRequiredService<DynelRegistry>().Register(player); world.GetRequiredService<PlayfieldLocality>().RegisterDynel(player);
            return player;
        }
        internal void RegisterWorld(Playfield source, InventoryFlushService flush, TradeService trades)
        {
            Set(source, "_playfieldManager", Manager);
            Set(source, "_inbound", new PlayfieldInboundQueue());
            Set(source, "_outgoingTransfers", new ConcurrentDictionary<PlayfieldTransfer, byte>());
            Set(source, "_incomingTransfers", new ConcurrentDictionary<PlayfieldTransfer, byte>());
            Set(source, "_dynelRegistry", source.GetRequiredService<DynelRegistry>());
            Set(source, "_logger", source.GetRequiredService<IZoneLogger>());
            var spawn = source.GetRequiredService<SpawnService>();
            Set(spawn, "_playfieldManager", Manager);
            Set(spawn, "_flush", flush);
            Set(spawn, "_trades", trades);
            ((Dictionary<int, Playfield>)Get(Manager, "_playfields"))[source.Identity.Instance] = source;
        }

        internal ZoneSession TakeOver(Playfield source, Player player, InventoryFlushService flush, TradeService trades)
        {
            RegisterWorld(source, flush, trades);
            Manager.RegisterPlayer(player);
            player.Session?.UnbindPlayer();
            var session = Session();
            BindHandoff(session, player.Identity.Instance);
            player.EnterOnline(session);
            return session;
        }

        internal ZoneSession Session()
        {
            var s = new ZoneSession(Guid.NewGuid(), new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp),
                new ZoneMessageCodec(), Blank<ZoneMessageDispatcher>(), new StubLogger()) { State = SessionState.InPlay };
            _sessions.Add(s); return s;
        }
        internal ZoneSession Reconnect(Playfield world, Player player)
        {
            ZoneSession session = Session();
            int characterId = player.Identity.Instance;
            BindHandoff(session, characterId);
            Owner(world, () =>
            {
                player.EnterOnline(session);
                session.State = SessionState.SpawnReady;
                PlayfieldLocality locality = world.GetRequiredService<PlayfieldLocality>();
                locality.PrimeVendingMachineVisibility(player);
                session.Send(player.BuildFullCharacterMessage());
                session.State = SessionState.InPlay;
                locality.ActivatePlayerVisibility(player);
            });
            return session;
        }
        internal ZoneSession ReconnectFromInbound(Playfield world, Player player)
        {
            ZoneSession session = Session();
            int character = player.Identity.Instance;
            BindHandoff(session, character);
            session.State = SessionState.Loading;
            Assert.IsTrue(world.TryEnqueue(new PendingReconnectInboundItem { Session = session, CharacterId = character }));
            Drain(world);
            return session;
        }
        internal bool Held(Playfield world) => ((Lock)Get(world, "_tickSync")).IsHeldByCurrentThread;
        internal void Owner(Playfield world, Action work) { lock ((Lock)Get(world, "_tickSync")) work(); }
        // Treat the subsequent movement as happening after the normal zone-in grace.
        internal void ExpireZoneGrace(Playfield world, Player player) => Owner(world, () =>
            ((Dictionary<int, double>)Get(world.WorldAccess.Instance!, "_zoneGraceUntil")).Remove(player.Identity.Instance));

        internal async System.Threading.Tasks.Task DrainGameplayAsync(Playfield world, IMessageRouter router)
        {
            var queue = (PlayfieldInboundQueue)Get(world, "_inbound");
            using var deadline = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!queue.HasPendingItems)
                await System.Threading.Tasks.Task.Delay(1, deadline.Token);
            Owner(world, () => queue.Drain(router, world.GetRequiredService<SpawnService>(), world));
        }
        internal void Drain(Playfield world) => Owner(world, () => ((PlayfieldInboundQueue)Get(world, "_inbound"))
            .Drain(null!, world.GetRequiredService<SpawnService>(), world));
        internal byte[][] Packets(ZoneSession session)
        {
            var result = new List<byte[]>(); var queue = (Channel<byte[]>)Get(session, "_sendQueue");
            while (queue.Reader.TryRead(out var packet)) result.Add(packet);
            return result.ToArray();
        }
        void BindHandoff(ZoneSession session, int character)
        {
            session.BindZoneHandoff(character, (uint)character, 4321, _redirects, Account(character));
        }
        static string Account(int character)
            => "fixture-" + character.ToString(System.Globalization.CultureInfo.InvariantCulture);
        internal bool ClaimRedirect(int character, ZoneRedirectionMessage redirect)
        {
            ZoneRedirectEndpoint expected = ZoneRedirectEndpoint.Configured();
            Assert.AreEqual(expected.Address, redirect.ServerIpAddress);
            Assert.AreEqual(expected.Port, redirect.ServerPort);
            bool consumed = _redirects.TryConsume(character, (uint)character, 4321, out string account);
            if (consumed)
                Assert.AreEqual(Account(character), account);
            return consumed;
        }
        public void Dispose()
        {
            if (_runPlayfieldShutdown)
            {
                foreach (var world in _worlds) world.Dispose();
            }
            foreach (var session in _sessions) session.Close();
            _flush.Dispose();
            if (!_runPlayfieldShutdown)
            {
                // The surface test installs a partial playfield with no runtime lifecycle.
                foreach (var world in _worlds) ((ServiceProvider)Get(world, "_serviceProvider")).Dispose();
            }
            foreach (var simulation in _simulations) simulation.Dispose();
        }
        static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        static object Get(object target, string name) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
        static void Set(object target, string name, object value) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    }
    internal sealed class PersistStore : ICharacterCoalesceCommit
    {
        public int Count; public bool Fail; public Action? Before;
        public void Persist(IReadOnlyList<ItemInstanceRecord> inserts, IReadOnlyList<ItemLocationUpdate> updates, int characterId, IReadOnlyList<int> uploadedNanoIds, IReadOnlyList<ActiveNanoRecord>? activeNanos, IReadOnlyList<SkillLockRecord>? skillLocks)
        { Before?.Invoke(); if (Fail) throw new InvalidOperationException("fixture flush failure"); Interlocked.Increment(ref Count); }
    }
    internal sealed class SnapshotStore : ICharacterRepository, IStatRepository
    {
        public readonly List<CharacterRecord> Writes = [];
        public CharacterRecord? GetById(int id) => throw new NotSupportedException();
        public void SetOnline(int id) { }
        public void SetOffline(int id) { }
        public void SaveLocation(CharacterRecord character, int online) => throw new NotSupportedException();
        public int LastSnapshotOnline { get; private set; }
        public IReadOnlyList<StatRecord> LastSnapshotStats { get; private set; } = [];

        public void SaveSnapshot(CharacterRecord character, int online, IReadOnlyList<StatRecord> stats)
        {
            LastSnapshotOnline = online;
            LastSnapshotStats = stats;
            Writes.Add(character);
        }
        public bool SaveOnlineCheckpoint(int characterId, CharacterRecord? location, IReadOnlyList<StatRecord> stats)
        { if (location != null) Writes.Add(location); return true; }
        public IReadOnlyList<StatRecord> GetForCharacter(int id) => [];
        public void UpsertForCharacter(int id, IReadOnlyList<StatRecord> stats) => throw new NotSupportedException();
    }
}
