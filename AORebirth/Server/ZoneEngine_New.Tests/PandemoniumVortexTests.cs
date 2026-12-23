namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using AORebirth.Enums;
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
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.WorldSimulation;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed class PandemoniumVortexTests
{
    [TestMethod]
    [DataRow(4329, "TAPD", 4330, 281501, 0, 160, 604)]
    [DataRow(4389, "TAPD", 4389, 281501, 725285, 152.877, 609.206)]
    [DataRow(4328, "SLSC", 4329, 281487, 0, 568, 456)]
    [DataRow(4389, "SLSC", 4389, 281487, 659749, 567.996, 456.039)]
    [DataRow(4330, "THPN", 4330, 281513, 0, 231, 388)]
    [DataRow(4389, "THPN", 4390, 281513, 0, 231, 388)]
    [DataRow(4331, "THBA", 1404, 245371, 0, 188, 265)]
    [DataRow(4391, "THBA", 1404, 245371, 0, 188, 265)]
    public void UseEncounterVortex(int resource, string hash, int destination, int templateId,
        int localizer, double x, double z)
    {
        var data = RequirementMaskTests.Data;
        var catalog = RequirementMaskTests.Catalog;
        var items = new ItemBuilder(catalog, new StubInstanceIdAllocator(), new StubLogger());
        using var f = new PlayfieldTransferTests.Fixture();
        var now = DateTime.UtcNow;
        f.EnableRaidRouting(data, () => now);
        var codec = new ZoneMessageCodec();
        DestinationsCatalog.Instance.ConfigureRoot(data.RootPath);
        bool raid = resource is 4389 or 4391;
        var source = f.World(raid ? RaidPlayfieldIds.Create(resource, 0) : resource, catalog, items,
            resourceId: resource, authoredData: data, configure: services => services
                .AddSingleton(new HashItemMinter(data, catalog, items)).AddSingleton<ItemUseService>());
        var target = destination == resource ? source : destination == 4390
            ? f.World(RaidPlayfieldIds.Create(destination, 0), catalog, items, resourceId: destination, authoredData: data)
            : f.World(destination, catalog, items, authoredData: data);
        var start = raid ? f.World(4328) : source;
        var actor = f.Player(start, 1);
        var teams = f.Manager.Teams;
        actor.Name = "Vortex tester";
        foreach (CharacterStat stat in CharacterHydrationValidator.RequiredSpawnStats)
            actor.Stats.Set(stat, 1, StatDetail.Base);
        actor.Stats.Set(CharacterStat.Flags, 0x00081241);
        actor.Stats.Set(CharacterStat.Level, 220);
        actor.Stats.Set(CharacterStat.Expansion, 171);
        actor.Stats.Set(CharacterStat.HeadMesh, 40683);
        actor.Stats.Set(CharacterStat.Scale, 100);
        actor.Stats.Set(CharacterStat.Health, 100);
        actor.Stats.Set(CharacterStat.MaxHealth, 100);
        teams.AttachPlayer(actor);
        void FormTeam(Playfield field, int id)
        {
            var partner = f.Player(field, id);
            partner.Name = "Partner " + id;
            partner.Stats.Set(CharacterStat.Level, 220);
            partner.Stats.Set(CharacterStat.Expansion, 171);
            teams.AttachPlayer(partner);
            Assert.IsTrue(teams.TryHandle(actor, new CharacterActionMessage { Identity = actor.Identity,
                Action = CharacterActionType.TeamRequestInvite, Target = partner.Identity, Parameter2 = 1 }));
            Assert.IsTrue(teams.TryHandle(partner, new CharacterActionMessage { Identity = partner.Identity,
                Action = CharacterActionType.TeamRequestReply, Target = actor.Identity, Parameter2 = 1 }));
            Assert.IsFalse(teams.GetTeam(actor)!.IsRaid);
        }

        if (raid)
        {
            f.Owner(start, () =>
            {
                FormTeam(start, 2);
                Assert.IsTrue(teams.ConvertToRaid(actor));
            });
            if (resource == 4391)
            {
                Enter(f.World(RaidPlayfieldIds.Create(4389, 0), resourceId: 4389));
                Enter(f.World(RaidPlayfieldIds.Create(4390, 0), resourceId: 4390));
            }
            Enter(source);
        }

        void Enter(Playfield next)
        {
            var from = actor.Playfield!;
            var departing = (ZoneSession)actor.Session!;
            f.Owner(from, () => Assert.IsTrue(f.Manager.WithPlayfield(next.ResourceId, actor, arrival =>
            {
                Assert.AreSame(next, arrival);
                Assert.IsTrue(actor.Session!.TransferToPlayfield(arrival, new Vector3(8, 0, 8)));
            })));
            CompleteTransfer(from, next, departing);
        }

        N3TeleportMessage CompleteTransfer(Playfield from, Playfield next, ZoneSession departing)
        {
            f.Drain(from);
            f.Drain(next);
            Assert.AreSame(next, actor.Playfield);
            var outgoing = f.Packets(departing);
            var teleport = Read<N3TeleportMessage>(outgoing, (uint)N3MessageType.N3Teleport).Single();
            Assert.AreEqual(next.ResourceId, teleport.ChangePlayfield.Instance);
            var redirect = Read<ZoneRedirectionMessage>(outgoing, (uint)SystemMessageType.ZoneRedirection).Single();
            Assert.IsTrue(f.ClaimRedirect(actor.Identity.Instance, redirect));
            var connected = f.ReconnectFromInbound(next, actor);
            Assert.AreEqual(SessionState.InPlay, connected.State);
            Assert.AreSame(actor, connected.Player);
            return teleport;
        }

        T[] Read<T>(byte[][] packets, uint subtype) => packets
            .Where(p => p.Length >= 20 && BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(16)) == subtype)
            .Select(p => codec.Deserialize(p)!.Body).OfType<T>().ToArray();

        var session = (ZoneSession)actor.Session!;
        var handler = new GenericCmdMessageHandler(source.GetRequiredService<IInventoryRepository>(),
            items, (AuthoredQuestService)RuntimeHelpers.GetUninitializedObject(typeof(AuthoredQuestService)));
        Identity portal = Identity.None;
        void Click()
        {
            var request = new GenericCmdMessage
            {
                Identity = actor.Identity, User = actor.Identity, Action = GenericCmdAction.Use,
                Count = 64, Temp4 = 1, Target = [portal]
            };
            var packet = codec.Serialize(request, actor.Identity.Instance, resource);
            handler.Handle((GenericCmdMessage)codec.Deserialize(packet)!.Body, session);
        }

        var raidTeam = teams.GetTeam(actor);
        int instance = source.Identity.Instance;
        f.Owner(source, () =>
        {
            var point = data.GetPlayfieldSpawns(resource).Spawns.Single(p => p.HashText == hash);
            var locality = source.GetRequiredService<PlayfieldLocality>();
            actor.Position = new Vector3(point.Position[0], point.Position[1], point.Position[2]);
            locality.Tick(0.1);
            locality.ActivatePlayerVisibility(actor);
            var spawns = source.GetRequiredService<HashSpawnSystem>();
            spawns.Initialize(locality);
            Assert.IsTrue(locality.Grid.TryGetCellId(actor.Position, out int cell));
            var tick = typeof(HashSpawnSystem).GetMethod("OnCellTick", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var registry = source.GetRequiredService<DynelRegistry>();
            NpcCharacter? boss = null;
            for (int i = 0; i < spawns.PointCount && boss == null; i++)
            {
                tick.Invoke(spawns, [cell]);
                boss = registry.Dynels().OfType<NpcCharacter>().SingleOrDefault(n => n.MobTemplate?.Hash == hash);
            }
            Assert.IsNotNull(boss, $"Missing {hash} in cell {cell} with {spawns.PointCount} placements.");
            actor.Position = boss.Position;
            boss.WorldKillXpCaptured = true;
            Assert.IsTrue(boss.ApplyDamage(actor, boss.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
            Assert.IsTrue(boss.PlayersEarnedSpoils());
            var vortex = registry.Dynels().OfType<WorldItem>().Single(item => item.Owner == boss.Identity);
            Assert.AreEqual(templateId, vortex.LowId);
            Assert.AreEqual((int)CanFlags.Use, vortex.Stats.GetOrZero(CharacterStat.Can) & (int)CanFlags.Use);
            var published = Read<SimpleItemFullUpdateMessage>(f.Packets(session), (uint)N3MessageType.SimpleItemFullUpdate)
                .Single(update => update.Identity == vortex.Identity);
            Assert.AreEqual(resource, published.Playfield);
            Assert.AreEqual(templateId, (int)published.Stats.Single(s => s.Value1 == CharacterStat.ACGItemTemplateID).Value2);
            if (raid)
                Assert.IsFalse(f.Manager.TryResolveExpiredRaidLogin(instance, actor.Identity.Instance, out _, out _));

            // The Beast's exit is across the room. The other portals are in reach at the kill site.
            if (hash == "THBA")
                actor.Position = vortex.Position;
            Assert.IsTrue(vortex.CanBeginUse(actor));
            portal = published.Identity;
            if (hash == "TAPD")
            {
                var inReach = actor.Position;
                actor.Position = new Vector3(inReach.x + 50, inReach.y, inReach.z);
                Click();
                var rejected = f.Packets(session);
                Assert.AreEqual(2, Read<GenericCmdMessage>(rejected, (uint)N3MessageType.GenericCmd).Single().Temp1);
                Assert.IsEmpty(Read<N3TeleportMessage>(rejected, (uint)N3MessageType.N3Teleport));
                Assert.IsEmpty(Read<FormatFeedbackMessage>(rejected, (uint)N3MessageType.FormatFeedback));
                Assert.IsFalse(session.IsTransferring);
                actor.Position = inReach;
            }
            Click();
            source.GetRequiredService<ItemUseService>().Tick(ItemUseService.ResolveDelayCentiseconds(vortex) / 100.0 + 0.01);
        });

        N3TeleportMessage move;
        if (source == target)
        {
            Assert.IsFalse(session.IsTransferring);
            Assert.AreSame(source, actor.Playfield);
            Assert.AreSame(session, actor.Session);
            var outgoing = f.Packets(session);
            Assert.IsEmpty(Read<ZoneRedirectionMessage>(outgoing, (uint)SystemMessageType.ZoneRedirection));
            move = Read<N3TeleportMessage>(outgoing, (uint)N3MessageType.N3Teleport).Single();
            Assert.AreEqual(Identity.None, move.ChangePlayfield);
            Assert.AreEqual(localizer == 0 ? resource : localizer, move.Playfield2.Instance);
        }
        else
            move = CompleteTransfer(source, target, session);

        Assert.AreEqual(x, actor.Position.x, 0.01);
        Assert.AreEqual(z, actor.Position.z, 0.01);
        Assert.AreEqual(actor.Position.xf, move.Destination.X, 0.01f);
        Assert.AreEqual(actor.Position.yf, move.Destination.Y, 0.01f);
        Assert.AreEqual(actor.Position.zf, move.Destination.Z, 0.01f);
        if (raid)
        {
            Assert.AreEqual(raidTeam!.TeamId, teams.GetTeam(actor)!.TeamId);
            Assert.AreEqual(raidTeam.LeaderId, teams.GetTeam(actor)!.LeaderId);
            Assert.IsTrue(teams.HasRaidMembership(actor));
            if (hash == "TAPD")
            {
                f.Owner(source, () =>
                {
                    Assert.IsTrue(teams.TryHandle(actor, new CharacterActionMessage
                    {
                        Identity = actor.Identity, Action = CharacterActionType.LeaveTeam, Target = actor.Identity
                    }));
                    Assert.IsFalse(teams.HasRaidMembership(actor));
                    Assert.IsTrue(f.Manager.CanReconnectToRaid(source, actor), "The personal lock survives leaving the raid.");
                    var vortex = source.GetRequiredService<DynelRegistry>().Dynels().OfType<WorldItem>().Single(v => v.LowId == templateId);
                    actor.Position = vortex.Position;
                    FormTeam(source, 3);
                    Assert.AreNotEqual(raidTeam.TeamId, teams.GetTeam(actor)!.TeamId);
                    Assert.IsTrue(vortex.CanBeginUse(actor), "The native raid check is on the travel effect.");
                    f.Packets(session);
                    Click();
                    Assert.AreEqual(vortex.Position, actor.Position);
                    var rejected = f.Packets(session);
                    Assert.AreEqual(2, Read<GenericCmdMessage>(rejected, (uint)N3MessageType.GenericCmd).Single().Temp1);
                    Assert.IsEmpty(Read<N3TeleportMessage>(rejected, (uint)N3MessageType.N3Teleport));
                    var feedback = Read<FormatFeedbackMessage>(rejected, (uint)N3MessageType.FormatFeedback);
                    Assert.HasCount(1, feedback, "The portal must explain the raid requirement.");
                    StringAssert.Contains(feedback.Single().FormattedMessage, "must be in a raid");
                    Assert.IsFalse(session.IsTransferring);
                    Assert.IsFalse(f.Manager.WithPlayfield(4390, actor, _ => Assert.Fail("Wrong instance owner.")));
                });
            }
            if (destination != 1404)
                Assert.IsTrue(f.Manager.CanReconnectToRaid(target, actor));
            now = now.AddHours(resource == 4391 ? 9 : 4).AddSeconds(-1);
            Assert.IsFalse(f.Manager.TryResolveExpiredRaidLogin(instance, actor.Identity.Instance, out _, out _));
            now = now.AddSeconds(1);
            Assert.IsTrue(f.Manager.TryResolveExpiredRaidLogin(instance, actor.Identity.Instance, out _, out _));
        }
    }
}
