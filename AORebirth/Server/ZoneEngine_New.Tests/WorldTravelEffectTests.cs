namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Linq;
using AORebirth.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Network;
using Quaternion = AORebirth.Core.Vector.Quaternion;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed class WorldTravelEffectTests
{
    [TestMethod]
    public void CanonicalRecallWithNoAnchorDoesNotExecuteOrDrainEitherActor()
    {
        using var world = new TriggerTestWorld();
        var items = new ItemBuilder(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());
        foreach (var actor in new[] { world.First, world.Second })
        {
            actor.Stats.Set(CharacterStat.MaxNanoEnergy, 6000);
            actor.Stats.Set(CharacterStat.CurrentNano, 6000);
        }

        Assert.IsFalse(NanoRuntime.TryApplyImmediate(world.First, world.Second, 233849,
            items, new StubInventoryRepository(), DateTime.UnixEpoch));
        Assert.AreEqual(6000, world.First.Stats.GetOrZero(CharacterStat.CurrentNano));
        Assert.AreEqual(6000, world.Second.Stats.GetOrZero(CharacterStat.CurrentNano));
        Assert.IsFalse(world.SecondSession.Sent.OfType<CastNanoSpellMessage>().Any());
    }

    [TestMethod]
    public void OrbitalApartmentClaimCannotPayItsPromotionalRewardWithoutAnOwnershipRoute()
    {
        using var world = new TriggerTestWorld();
        var builder = new ItemBuilder(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());
        ItemTemplate door = builder.CreateTemplate(281160, 281160, 1);
        var rows = door.SpellList[EventType.OnUseItemOn];
        CollectionAssert.AreEqual(new[] { FunctionType.SystemText, FunctionType.SpawnItem, FunctionType.CreateApartment },
            rows.Select(row => (FunctionType)row.FunctionType).ToArray());
        Assert.IsFalse(door.CanBindUseRequirements(world.First, world.First, EventType.OnUseItemOn));
        Assert.IsFalse(door.ExecuteSpells(EventType.OnUseItemOn, world.First, new StubInventoryRepository(), builder,
            new SpellCriteria { SecondaryItemTemplate = 281835 }, source: world.First));
        Assert.AreEqual(0, world.FirstSession.Sent.Count);
    }

    [TestMethod]
    public void CanonicalAnchorAndRecallTransferOnlyTheAnchoredTeammate()
    {
        const int anchor = 233847, recall = 233849;
        var items = new ItemBuilder(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());
        using var fixture = new PlayfieldTransferTests.Fixture();
        var destination = fixture.World(4329, itemBuilder: items, configure: RegisterNanoInputs);
        var recovery = fixture.World(4544, itemBuilder: items, configure: RegisterNanoInputs);
        var transit = fixture.World(4545, itemBuilder: items, configure: RegisterNanoInputs);
        Player caster = fixture.Player(destination, 1);
        Player teammate = fixture.Player(destination, 2);
        Player outsider = fixture.Player(destination, 3);
        var ready = DateTime.UtcNow;
        var anchorPosition = new Vector3(9, 0, 9);
        var anchorHeading = new Quaternion(0, 1, 0, 0);
        caster.Motor.PlaceOnGround(anchorPosition);
        caster.Rotation = anchorHeading;
        teammate.Position = new Vector3(9.5, 0, 9);
        outsider.Position = teammate.Position;
        foreach (Player player in new[] { caster, teammate, outsider })
        {
            player.Name = "Travel tester " + player.Identity.Instance;
            foreach (CharacterStat stat in CharacterHydrationValidator.RequiredSpawnStats)
                player.Stats.Set(stat, 1, StatDetail.Base);
            player.Stats.Set(CharacterStat.Flags, 0x00081241);
            player.Stats.Set(CharacterStat.HeadMesh, 40683);
            player.Stats.Set(CharacterStat.Scale, 100);
            player.Stats.Set(CharacterStat.Health, 100);
            player.Stats.Set(CharacterStat.MaxHealth, 100);
            player.Stats.Set(CharacterStat.ExpansionPlayfield, 1);
            player.Stats.Set(CharacterStat.MaxNanoEnergy, 8000);
            player.Stats.Set(CharacterStat.CurrentNano, 8000);
            player.Stats.Set(CharacterStat.Level, 220);
            fixture.Manager.Teams.AttachPlayer(player);
        }
        caster.Stats.Set(CharacterStat.Profession, 12);
        caster.Stats.Set(CharacterStat.Level, 220);
        caster.Stats.Set(CharacterStat.MaterialCreation, 1500);
        caster.Stats.Set(CharacterStat.SpaceTime, 1500);
        caster.Stats.Set(CharacterStat.Expansion, 2);
        caster.Stats.Set(CharacterStat.PlayfieldType, 0);
        caster.TryAddUploadedNano(anchor);
        caster.TryAddUploadedNano(recall);

        TeamAction(caster, teammate, CharacterActionType.TeamRequestInvite);
        TeamAction(teammate, caster, CharacterActionType.TeamRequestReply);
        Assert.IsNotNull(fixture.Manager.Teams.GetTeam(caster));
        Assert.AreEqual(NanoCastRefusal.InvalidTarget, Start(recall, teammate, ready));
        Assert.AreEqual(8000, caster.Stats.GetOrZero(CharacterStat.CurrentNano));

        Assert.AreEqual(NanoCastRefusal.None, Start(anchor, caster, ready));
        fixture.Owner(destination, () => NanoRuntime.Tick(caster, ready.AddMinutes(3)));
        Assert.AreEqual(1, caster.Stats.GetOrZero(CharacterStat.CurrentNano));
        Assert.IsNotNull(caster.RecallAnchor);
        Assert.AreSame(caster.RecallAnchor, teammate.RecallAnchor);
        Assert.IsNull(outsider.RecallAnchor);

        var departure = (ZoneSession)teammate.Session!;
        Assert.IsTrue(departure.TransferToPlayfield(recovery, new Vector3(4, 0, 5)));
        fixture.Drain(destination);
        fixture.Drain(recovery);
        ZoneSession waiting = fixture.Reconnect(recovery, teammate);
        teammate.Stats.Set(CharacterStat.ExpansionPlayfield, 1);
        fixture.Packets(waiting);
        caster.Stats.Set(CharacterStat.CurrentNano, 8000);
        Assert.AreEqual(NanoCastRefusal.InvalidTarget, Start(recall, outsider, ready.AddMinutes(5)));
        Assert.AreEqual(8000, caster.Stats.GetOrZero(CharacterStat.CurrentNano));

        caster.Motor.PlaceOnGround(new Vector3(30, 0, 30));
        Assert.AreEqual(NanoCastRefusal.InvalidTarget, Start(recall, teammate, ready.AddMinutes(5)));
        caster.Motor.PlaceOnGround(anchorPosition);
        caster.Stats.Set(CharacterStat.NanoRange, -200);
        Assert.AreEqual(NanoCastRefusal.InvalidTarget, Start(recall, teammate, ready.AddMinutes(5)));
        Assert.AreEqual(8000, caster.Stats.GetOrZero(CharacterStat.CurrentNano));
        caster.Stats.Set(CharacterStat.NanoRange, 0);
        Assert.AreEqual(NanoCastRefusal.None, Start(recall, teammate, ready.AddMinutes(5)));
        DateTime recharge = caster.NanoRechargeUntilUtc;
        Assert.IsTrue(waiting.TransferToPlayfield(transit, new Vector3(4, 0, 5)));
        fixture.Owner(destination, () => NanoRuntime.Tick(caster, ready.AddMinutes(9)));
        Assert.AreEqual(8000, caster.Stats.GetOrZero(CharacterStat.CurrentNano));
        Assert.AreEqual(recharge, caster.NanoRechargeUntilUtc);
        fixture.Drain(recovery);
        fixture.Drain(transit);
        waiting = fixture.Reconnect(transit, teammate);
        teammate.Stats.Set(CharacterStat.ExpansionPlayfield, 1);
        fixture.Packets(waiting);

        Assert.AreEqual(NanoCastRefusal.None, Start(recall, teammate, ready.AddMinutes(10)));
        fixture.Owner(destination, () => NanoRuntime.Tick(caster, ready.AddMinutes(14)));
        Assert.AreEqual(1, caster.Stats.GetOrZero(CharacterStat.CurrentNano));
        Assert.AreEqual(8000, teammate.Stats.GetOrZero(CharacterStat.CurrentNano));
        Assert.AreSame(transit, teammate.Playfield);
        fixture.Drain(transit);
        fixture.Drain(destination);
        Assert.AreSame(destination, teammate.Playfield);
        Assert.AreEqual(anchorPosition.x, teammate.Position.x);
        Assert.AreEqual(anchorPosition.z, teammate.Position.z);
        Assert.AreEqual(anchorHeading.y, teammate.Rotation.y);
        byte[][] packets = fixture.Packets(waiting);
        byte[] teleport = packets.Single(packet => packet.Length >= 82
            && BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16)) == 0x43197d22);
        Assert.AreEqual(anchorPosition.xf, BinaryPrimitives.ReadSingleBigEndian(teleport.AsSpan(29)));
        Assert.AreEqual(anchorPosition.zf, BinaryPrimitives.ReadSingleBigEndian(teleport.AsSpan(37)));
        Assert.AreEqual(anchorHeading.yf, BinaryPrimitives.ReadSingleBigEndian(teleport.AsSpan(45)));
        Assert.AreEqual(destination.ClientPlayfieldId, BinaryPrimitives.ReadInt32BigEndian(teleport.AsSpan(78)));

        var codec = new ZoneMessageCodec();
        var redirect = packets.Where(packet => packet.Length >= 20
                && BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16)) == (uint)SystemMessageType.ZoneRedirection)
            .Select(packet => codec.Deserialize(packet)?.Body)
            .OfType<ZoneRedirectionMessage>().Single();
        Assert.IsTrue(fixture.ClaimRedirect(teammate.Identity.Instance, redirect));
        ZoneSession reconnected = fixture.ReconnectFromInbound(destination, teammate);
        Assert.AreEqual(SessionState.InPlay, reconnected.State);
        Assert.AreSame(teammate, reconnected.Player);
        Assert.AreEqual(anchorPosition.x, teammate.Position.x);
        Assert.AreEqual(anchorPosition.z, teammate.Position.z);
        Assert.AreSame(caster.RecallAnchor, teammate.RecallAnchor);
        teammate.Stats.Set(CharacterStat.ExpansionPlayfield, 1);
        teammate.Motor.PlaceOnGround(new Vector3(20, 0, 21));
        fixture.Packets(reconnected);
        caster.Stats.Set(CharacterStat.CurrentNano, 8000);
        Assert.AreEqual(NanoCastRefusal.None, Start(recall, teammate, ready.AddMinutes(19)));
        fixture.Owner(destination, () => NanoRuntime.Tick(caster, ready.AddMinutes(23)));
        Assert.AreSame(destination, teammate.Playfield);
        Assert.AreSame(reconnected, teammate.Session);
        Assert.AreEqual(anchorPosition.x, teammate.Position.x);
        byte[] softTeleport = fixture.Packets(reconnected).Single(packet => packet.Length >= 82
            && BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16)) == 0x43197d22);
        Assert.AreEqual(anchorPosition.xf, BinaryPrimitives.ReadSingleBigEndian(softTeleport.AsSpan(29)));
        Assert.AreEqual(0, BinaryPrimitives.ReadInt32BigEndian(softTeleport.AsSpan(78)));

        void RegisterNanoInputs(IServiceCollection services)
        {
            services.AddSingleton<IItemBuilder>(items);
            services.AddSingleton<IItemTemplateCatalog>(RequirementMaskTests.Catalog);
            services.AddSingleton<ZoneEngine_New.Core.Data.IInventoryRepository>(new StubInventoryRepository());
        }
        void TeamAction(Player player, Player target, CharacterActionType action)
            => fixture.Owner(destination, () => Assert.IsTrue(fixture.Manager.Teams.TryHandle(player,
                new CharacterActionMessage { Identity = player.Identity, Target = target.Identity, Action = action, Parameter2 = 1 })));
        NanoCastRefusal Start(int nanoId, Player target, DateTime now)
        {
            NanoCastRefusal result = default;
            fixture.Owner(destination, () => result = NanoRuntime.TryStartCast(caster, nanoId, target.Identity, now));
            return result;
        }
    }
}
