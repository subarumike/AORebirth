namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Linq;
using AORebirth.Core.GameData;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Teams;

[TestClass]
public sealed class NanoNotificationOwnershipTests
{
    const int TiredLimbs = 99578;
    const int Insight = 252319;
    readonly ItemBuilder items = new(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());

    TriggerTestWorld World(TeamService? teams = null) => new(teams: teams, items: items, trackPlayers: true,
        data: RequirementMaskTests.Data, templates: RequirementMaskTests.Catalog);

    static void Prepare(Character actor)
    {
        actor.Stats.Set(CharacterStat.Level, 220);
        actor.Stats.Set(CharacterStat.MaxNCU, 500);
        actor.Stats.Set(CharacterStat.MaxHealth, 1000);
        actor.Stats.Set(CharacterStat.Health, 1000);
        actor.Stats.Set(CharacterStat.MaxNanoEnergy, 1000);
        actor.Stats.Set(CharacterStat.CurrentNano, 1000);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void HostileNanoLeavesPlayerReadyAndOwnedByNpc(bool timed)
    {
        using var world = World();
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 11 }, items)
        {
            Playfield = world.Playfield, Attackable = true
        };
        world.Registry.Register(npc);
        world.Locality.RegisterDynel(npc);
        var player = world.First;
        Prepare(npc);
        Prepare(player);
        npc.Stats.Set(CharacterStat.VisualProfession, (int)Profession.Doctor);
        npc.Stats.Set(CharacterStat.BiologicalMetamorphosis, 2000);
        npc.Stats.Set(CharacterStat.PsychologicalModification, 2000);
        npc.Stats.Set(CharacterStat.AMSModifier, 10000);
        var now = DateTime.UtcNow;
        if (timed)
        {
            Assert.AreEqual(NanoCastRefusal.None, NanoRuntime.TryStartCast(npc, TiredLimbs, player.Identity, now));
            Assert.IsNotNull(npc.PendingCast);
            now = npc.PendingCast.CompletesAtUtc;
            NanoRuntime.Tick(npc, now);
        }
        else
        {
            Assert.IsTrue(NanoRuntime.TryApplyImmediate(npc, player, TiredLimbs, items, new StubInventoryRepository(), now));
        }
        Assert.IsNull(npc.PendingCast);
        Assert.AreEqual(timed, npc.IsInNanoRecharge(now));
        Assert.AreEqual(timed ? 980 : 1000, npc.Stats.Get(CharacterStat.CurrentNano));
        Assert.AreEqual(0, npc.Buffs.Count);
        foreach (var session in new[] { world.FirstSession, world.SecondSession })
        {
            AssertRecipient(session, player, npc, TiredLimbs, now, timed);
            Assert.AreEqual(1, session.Sent.OfType<CharacterActionMessage>()
                .Count(m => m.Action == CharacterActionType.FinishNanoCasting && m.Parameter2 == TiredLimbs));
        }
    }

    [TestMethod]
    public void GmGrantToAnotherPlayerDoesNotQueueOrFinishACastOnTheGrantor()
    {
        using var world = World();
        var grantor = world.First;
        var recipient = world.Second;
        var observer = world.AddPlayer(3);
        Prepare(grantor);
        Prepare(recipient);
        var now = DateTime.UtcNow;
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(grantor, recipient, TiredLimbs, items,
            new StubInventoryRepository(), now, gmApply: true));

        AssertRecipient(world.SecondSession, recipient, grantor, TiredLimbs, now);
        AssertRecipient((RecordingZoneSession)observer.Session!, recipient, grantor, TiredLimbs, now);
        Assert.IsNull(grantor.PendingCast);
        Assert.IsFalse(grantor.IsInNanoRecharge(now));
        Assert.AreEqual(1000, grantor.Stats.Get(CharacterStat.CurrentNano));
        Assert.AreEqual(0, grantor.Buffs.Count);
        var sent = world.FirstSession.Sent;
        Assert.IsFalse(sent.OfType<CastNanoSpellMessage>().Any(m => m.NanoId == TiredLimbs));
        Assert.IsFalse(sent.OfType<CharacterActionMessage>().Any(m =>
            m.Action == CharacterActionType.FinishNanoCasting && m.Parameter2 == TiredLimbs));
        var duration = sent.OfType<CharacterActionMessage>().Single(m =>
            m.Action == CharacterActionType.SetNanoDuration && m.Target.Instance == TiredLimbs);
        Assert.AreEqual(recipient.Identity, duration.Identity);
        Assert.AreEqual(grantor.Identity.Instance, duration.Parameter1);
        Assert.AreEqual(recipient.Buffs.Single(b => b.Id == TiredLimbs).DurationCentiseconds, duration.Parameter2);
    }

    [TestMethod]
    public void ImmediateEffectOnMobRetainsRecipientPresentation()
    {
        using var world = World();
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 11 }, items)
        {
            Playfield = world.Playfield, Attackable = true
        };
        world.Registry.Register(npc);
        world.Locality.RegisterDynel(npc);
        Prepare(npc);
        Prepare(world.First);
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(world.First, npc, TiredLimbs, items,
            new StubInventoryRepository(), DateTime.UtcNow));
        var effect = world.FirstSession.Sent.OfType<CastNanoSpellMessage>().Single(m => m.NanoId == TiredLimbs);
        Assert.AreEqual(npc.Identity, effect.Identity);
        Assert.AreEqual(npc.Identity, effect.Target);
        Assert.AreEqual(world.First.Identity, effect.Caster);
        Assert.AreEqual(1, effect.Unknown1);
    }

    [TestMethod]
    [DataRow(721, 200)]
    [DataRow(722, 350)]
    [DataRow(723, 505)]
    [DataRow(724, 650)]
    [DataRow(725, 775)]
    [DataRow(726, 825)]
    [DataRow(727, 985)]
    [DataRow(728, 1250)]
    [DataRow(729, 1500)]
    public void SpiritOfBlessingHealsTeamButNotBystanders(int rank, int amount)
    {
        var teams = new TeamService(dispatchOnOwner: (_, action) => action());
        using var world = World(teams);
        var session = new RecordingZoneSession { State = SessionState.InPlay };
        var root = GameDataPaths.ResolveRuntimeRoot();
        var mp = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 10 }, new StubLogger(), items)
        {
            Playfield = world.Playfield, Session = session,
            PerkCatalog = PerkCatalog.Load(root), PerkActionCatalog = PerkActionCatalog.Load(root)
        };
        session.BindPlayer(mp);
        mp.Inventory.Apply(new CharacterHydrationResult(), mp.Identity.Instance, items);
        world.Registry.Register(mp);
        world.Locality.RegisterDynel(mp);
        world.Playfield.GetRequiredService<PlayfieldManager>().RegisterPlayer(mp);
        var mate = world.First;
        foreach (var player in new[] { mp, mate })
        {
            Prepare(player);
            teams.AttachPlayer(player);
            world.Locality.ActivatePlayerVisibility(player);
        }
        Assert.IsTrue(teams.TryHandle(mp, new CharacterActionMessage
        {
            Identity = mp.Identity, Action = CharacterActionType.TeamRequestInvite, Target = mate.Identity
        }));
        Assert.IsTrue(teams.TryHandle(mate, new CharacterActionMessage
        {
            Identity = mate.Identity, Action = CharacterActionType.TeamRequestReply, Target = mp.Identity, Parameter2 = 1
        }));
        Assert.IsTrue(teams.AreTeammates(mp, mate));
        mp.Stats.Set(CharacterStat.Profession, (int)Profession.Metaphysicist);
        mp.LoadTrainedPerks(Enumerable.Range(720, rank - 719));
        foreach (var actor in new[] { mp, mate, world.Second })
        {
            actor.Stats.Set(CharacterStat.MaxHealth, 5000);
            actor.Stats.Set(CharacterStat.Health, 1000);
        }
        int hash = PerkActionCatalog.PackHash("STOB");
        session.Sent.Clear();
        mp.SendPerkActions();
        var grant = session.Sent.OfType<CharacterActionMessage>()
            .Last(message => message.Action == CharacterActionType.AddPerkAction && message.Parameter2 == hash);
        var uses = new ItemUseService(world.Playfield, new StubLogger(),
            world.Playfield.GetRequiredService<InventoryMoveService>(), new StubInventoryRepository(), items);
        Assert.AreNotEqual(ItemUseStart.Rejected, uses.TryBeginPerkAction(mp, grant.Parameter2, grant.Parameter1));
        uses.Tick(5);
        Assert.IsFalse(uses.HasPending(mp.Identity.Instance));
        Assert.AreEqual(1000 + amount, mp.Stats.Get(CharacterStat.Health));
        Assert.AreEqual(1000 + amount, mate.Stats.Get(CharacterStat.Health));
        Assert.AreEqual(1000, world.Second.Stats.Get(CharacterStat.Health));
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBeginPerkAction(mp, hash));
    }

    [TestMethod]
    public void CrusadeSixInsightAppliesToTeamButOnlyPerformerOwnsTheAction()
    {
        var teams = new TeamService(dispatchOnOwner: (_, action) => action());
        using var world = World(teams);
        var session = new RecordingZoneSession { State = SessionState.InPlay };
        var root = GameDataPaths.ResolveRuntimeRoot();
        var keeper = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 10 }, new StubLogger(), items)
        {
            Playfield = world.Playfield, Session = session,
            PerkCatalog = PerkCatalog.Load(root), PerkActionCatalog = PerkActionCatalog.Load(root)
        };
        session.BindPlayer(keeper);
        keeper.Inventory.Apply(new CharacterHydrationResult(), keeper.Identity.Instance, items);
        world.Registry.Register(keeper);
        world.Locality.RegisterDynel(keeper);
        world.Playfield.GetRequiredService<PlayfieldManager>().RegisterPlayer(keeper);
        var mate = world.First;
        foreach (var player in new[] { keeper, mate })
        {
            Prepare(player);
            teams.AttachPlayer(player);
            world.Locality.ActivatePlayerVisibility(player);
        }
        Assert.IsTrue(teams.TryHandle(keeper, new CharacterActionMessage
        {
            Identity = keeper.Identity, Action = CharacterActionType.TeamRequestInvite, Target = mate.Identity
        }));
        Assert.IsTrue(teams.TryHandle(mate, new CharacterActionMessage
        {
            Identity = mate.Identity, Action = CharacterActionType.TeamRequestReply, Target = keeper.Identity, Parameter2 = 1
        }));
        Assert.IsTrue(teams.AreTeammates(keeper, mate));
        keeper.LoadTrainedPerks(Enumerable.Range(1130, 6));
        int hash = PerkActionCatalog.PackHash("JGTG");
        Assert.IsTrue(keeper.PerkActions.Any(a => a.Hash == hash && a.ActionTemplateId == 252324));
        var uses = new ItemUseService(world.Playfield, new StubLogger(),
            world.Playfield.GetRequiredService<InventoryMoveService>(), new StubInventoryRepository(), items);
        Assert.AreEqual(ItemUseStart.Started, uses.TryBeginPerkAction(keeper, hash));
        uses.Tick(5);
        Assert.IsFalse(uses.HasPending(keeper.Identity.Instance));
        Assert.IsTrue(keeper.PerkLocks.TryGet(1135, out _, out var duration));
        Assert.AreEqual(TimeSpan.FromSeconds(110), duration);
        Assert.IsFalse(mate.PerkLocks.TryGet(1135, out _, out _));
        Assert.IsTrue(keeper.Buffs.Any(b => b.Id == Insight && b.Source == keeper.Identity));
        Assert.IsFalse(keeper.IsInNanoRecharge(DateTime.UtcNow));
        Assert.IsFalse(world.Second.Buffs.Any(b => b.Id == Insight));
        Assert.AreEqual(keeper.Identity, session.Sent.OfType<TemplateActionMessage>()
            .Single(m => m.Action == TemplateActionType.PerkAction && m.ItemLowId == 252324).Identity);
        foreach (int id in new[] { 252325, Insight })
        {
            AssertRecipient(world.FirstSession, mate, keeper, id, DateTime.UtcNow);
            var self = session.Sent.OfType<CastNanoSpellMessage>().Single(m => m.NanoId == id);
            Assert.AreEqual(keeper.Identity, self.Identity);
            Assert.AreEqual(keeper.Identity, self.Target);
            Assert.AreEqual(keeper.Identity, self.Caster);
            Assert.AreEqual(1, self.Unknown1);
            Assert.AreEqual(keeper.Identity, session.Sent.OfType<CharacterActionMessage>()
                .Single(m => m.Action == CharacterActionType.FinishNanoCasting && m.Parameter2 == id).Identity);
        }
    }

    [TestMethod]
    [DataRow(212161, 210899, 210898)]
    [DataRow(211043, 211038, 211037)]
    [DataRow(210611, 210605, 0)]
    [DataRow(235279, 235058, 0)]
    public void PeriodicTeamEffectTargetsTheMemberOnConsecutivePulses(int holder, int child, int marker)
    {
        var teams = new TeamService(dispatchOnOwner: (_, work) => work());
        using var world = World(teams);
        var caster = world.First;
        var mate = world.Second;
        foreach (var player in new[] { caster, mate })
        {
            Prepare(player);
            teams.AttachPlayer(player);
            world.Locality.ActivatePlayerVisibility(player);
        }
        Assert.IsTrue(teams.TryHandle(caster, new CharacterActionMessage
        {
            Identity = caster.Identity, Action = CharacterActionType.TeamRequestInvite, Target = mate.Identity
        }));
        Assert.IsTrue(teams.TryHandle(mate, new CharacterActionMessage
        {
            Identity = mate.Identity, Action = CharacterActionType.TeamRequestReply, Target = caster.Identity, Parameter2 = 1
        }));
        Assert.IsTrue(teams.AreTeammates(caster, mate));
        var pulse = RequirementMaskTests.Catalog.Require(holder).SpellList.Values.SelectMany(rows => rows)
            .Single(row => row.Is(FunctionType.TeamCastNano) && row.TickInterval > 0
                && row.TryReadInt(0, out int id) && id == child);
        var now = DateTime.UtcNow;
        for (int i = 0; i < 2; i++)
        {
            world.SecondSession.Sent.Clear();
            Assert.IsTrue(NanoCastFunctions.TryExecute(caster, caster, pulse, items, new StubInventoryRepository(), now));
            var packets = world.SecondSession.Sent.OfType<CastNanoSpellMessage>()
                .Where(m => m.Target == mate.Identity && m.Caster == caster.Identity).ToArray();
            Assert.AreEqual(1, packets.Count(m => m.NanoId == child));
            if (marker != 0)
                Assert.AreEqual(1, packets.Count(m => m.NanoId == marker));
            now = now.AddMilliseconds(pulse.TickInterval * 10);
        }
    }

    [TestMethod]
    public void FreakShieldTeamRecipientsCanOpenLootAndCastAgain()
    {
        const int creativeMind = 1110, action = 251899, shield = 251897, marker = 251898, firstAidExpertise = 26441;
        var teams = new TeamService(dispatchOnOwner: (_, work) => work());
        using var world = World(teams);
        var session = new RecordingZoneSession { State = SessionState.InPlay };
        var root = GameDataPaths.ResolveRuntimeRoot();
        var engineer = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 10 }, new StubLogger(), items)
        {
            Playfield = world.Playfield, Session = session,
            PerkCatalog = PerkCatalog.Load(root), PerkActionCatalog = PerkActionCatalog.Load(root)
        };
        session.BindPlayer(engineer);
        world.Registry.Register(engineer);
        world.Locality.RegisterDynel(engineer);
        world.Playfield.GetRequiredService<PlayfieldManager>().RegisterPlayer(engineer);
        var bystander = world.AddPlayer(3);
        var players = new[] { engineer, world.First, world.Second, bystander };
        foreach (var p in players)
        {
            if (!p.Inventory.IsHydrated)
                p.Inventory.Apply(new CharacterHydrationResult(), p.Identity.Instance, items);
            Prepare(p);
            p.Motor.Vehicle.LandNow(p.Position.yf);
            p.Stats.Set(CharacterStat.Profession, (int)Profession.Engineer);
            p.Stats.Set(CharacterStat.VisualProfession, (int)Profession.Engineer);
            p.Stats.Set(CharacterStat.BiologicalMetamorphosis, 200);
            p.Stats.Set(CharacterStat.PsychologicalModification, 200);
            Assert.IsTrue(p.TryAddUploadedNano(firstAidExpertise));
            teams.AttachPlayer(p);
            world.Locality.ActivatePlayerVisibility(p);
        }
        foreach (var mate in new[] { world.First, world.Second })
        {
            Assert.IsTrue(teams.TryHandle(engineer, new CharacterActionMessage
            {
                Identity = engineer.Identity, Action = CharacterActionType.TeamRequestInvite, Target = mate.Identity
            }));
            Assert.IsTrue(teams.TryHandle(mate, new CharacterActionMessage
            {
                Identity = mate.Identity, Action = CharacterActionType.TeamRequestReply, Target = engineer.Identity, Parameter2 = 1
            }));
            Assert.IsTrue(teams.AreTeammates(engineer, mate));
        }
        engineer.LoadTrainedPerks(new[] { creativeMind });
        int hash = PerkActionCatalog.PackHash("ERRU");
        Assert.IsTrue(engineer.PerkActions.Any(a => a.Hash == hash && a.ActionTemplateId == action));
        var uses = new ItemUseService(world.Playfield, new StubLogger(),
            world.Playfield.GetRequiredService<InventoryMoveService>(), new StubInventoryRepository(), items);
        Assert.AreEqual(ItemUseStart.Started, uses.TryBeginPerkAction(engineer, hash));
        uses.Tick(5);
        Assert.IsTrue(engineer.PerkLocks.TryGet(creativeMind, out _, out var duration));
        Assert.AreEqual(TimeSpan.FromSeconds(250), duration);
        foreach (int id in new[] { shield, marker })
        {
            Assert.IsTrue(engineer.Buffs.Any(b => b.Id == id && b.Source == engineer.Identity));
            Assert.IsFalse(bystander.Buffs.Any(b => b.Id == id));
            AssertRecipient(world.FirstSession, world.First, engineer, id, DateTime.UtcNow);
            AssertRecipient(world.SecondSession, world.Second, engineer, id, DateTime.UtcNow);
        }

        var dead = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 90 }, items)
        {
            Playfield = world.Playfield
        };
        var corpse = new Corpse(new Identity { Type = IdentityType.Corpse, Instance = 91 }, dead, RequirementMaskTests.Data);
        world.Registry.Register(corpse);
        foreach (var p in players)
        {
            var peer = (RecordingZoneSession)p.Session!;
            Assert.IsFalse(uses.HasPending(p.Identity.Instance));
            Assert.IsNull(p.PendingCast);
            if (p != engineer)
                Assert.IsFalse(p.PerkLocks.TryGet(creativeMind, out _, out _));
            foreach (int id in new[] { shield, marker })
            {
                int pending = 0;
                foreach (var message in peer.Sent)
                {
                    if (message is CastNanoSpellMessage start && start.NanoId == id)
                    {
                        Assert.AreEqual(engineer.Identity, start.Identity);
                        pending++;
                    }
                    if (message is CharacterActionMessage finish && finish.Action == CharacterActionType.FinishNanoCasting
                        && finish.Parameter2 == id)
                    {
                        Assert.AreEqual(engineer.Identity, finish.Identity);
                        pending--;
                        Assert.IsTrue(pending >= 0);
                    }
                }
                Assert.AreEqual(0, pending);
            }
            Assert.IsTrue(corpse.TryUse(p));
            Assert.IsTrue(peer.Sent.OfType<InventoryUpdateMessage>().Any(m => m.BagIdentity == corpse.Identity));
            corpse.Close();
            Assert.AreEqual(NanoCastRefusal.None, NanoRuntime.TryStartCast(p, firstAidExpertise, p.Identity, DateTime.UtcNow));
            Assert.IsNotNull(p.PendingCast);
            NanoRuntime.Tick(p, p.PendingCast.CompletesAtUtc);
            Assert.IsNull(p.PendingCast);
            Assert.IsTrue(p.Buffs.Any(b => b.Id == firstAidExpertise));
        }
    }

    static void AssertRecipient(RecordingZoneSession session, Player recipient, Character source, int id,
        DateTime now, bool timed = false)
    {
        var buff = recipient.Buffs.Single(b => b.Id == id);
        Assert.AreEqual(source.Identity, buff.Source);
        Assert.IsNull(recipient.PendingCast);
        Assert.IsFalse(recipient.IsInNanoRecharge(now));
        Assert.AreEqual(1000, recipient.Stats.Get(CharacterStat.CurrentNano));
        var duration = session.Sent.OfType<CharacterActionMessage>().Single(m =>
            m.Identity == recipient.Identity && m.Action == CharacterActionType.SetNanoDuration && m.Target.Instance == id);
        Assert.AreEqual(source.Identity.Instance, duration.Parameter1);
        Assert.AreEqual(buff.DurationCentiseconds, duration.Parameter2);
        Assert.IsFalse(session.Sent.OfType<CastNanoSpellMessage>().Any(m => m.Identity == recipient.Identity && m.NanoId == id),
            "An incoming effect must not occupy the recipient's cast queue.");
        Assert.IsFalse(session.Sent.OfType<CharacterActionMessage>().Any(m => m.Identity == recipient.Identity &&
            m.Action == CharacterActionType.FinishNanoCasting && m.Parameter2 == id));
        var start = session.Sent.OfType<CastNanoSpellMessage>()
            .Single(m => m.NanoId == id && m.Target == recipient.Identity);
        Assert.AreEqual(source.Identity, start.Identity);
        Assert.AreEqual(timed ? Identity.None : source.Identity, start.Caster);
        Assert.AreEqual(timed ? 0 : 1, start.Unknown1);
        int finish = session.Sent.FindIndex(session.Sent.IndexOf(start) + 1, m => m is CharacterActionMessage action &&
            action.Identity == start.Identity && action.Action == CharacterActionType.FinishNanoCasting &&
            action.Parameter1 == 1 && action.Parameter2 == id);
        Assert.IsTrue(finish >= 0 && finish < session.Sent.IndexOf(duration));

        ReadCastFrame(new ZoneMessageCodec().Serialize(start, 0, session.Player!.Identity.Instance),
            source.Identity.Instance, recipient.Identity.Instance, id, timed);
        var release = (CharacterActionMessage)session.Sent[finish];
        byte[] wire = new ZoneMessageCodec().Serialize(release, 0, session.Player.Identity.Instance);
        Assert.AreEqual(55, wire.Length);
        Assert.AreEqual(0x5e477770, Word(wire, 16));
        Assert.AreEqual(source.Identity.Instance, Word(wire, 24));
        Assert.AreEqual(0x6b, Word(wire, 29));
        Assert.AreEqual(1, Word(wire, 45));
        Assert.AreEqual(id, Word(wire, 49));
    }

    // Incoming CastNanoSpell (25314d6d) carries a common actor and a separate
    // effect target. Read the words without invoking the production decoder.
    static void ReadCastFrame(byte[] frame, int actor, int target, int nano, bool timed)
    {
        Assert.AreEqual(53, frame.Length);
        Assert.AreEqual(0x25314d6d, Word(frame, 16));
        Assert.AreEqual(actor, Word(frame, 24));
        Assert.AreEqual(nano, Word(frame, 29));
        Assert.AreEqual(target, Word(frame, 37));
        Assert.AreEqual(timed ? 0 : 1, Word(frame, 41));
        Assert.AreEqual(timed ? 0 : actor, Word(frame, 49));
    }

    static int Word(byte[] frame, int offset) => BinaryPrimitives.ReadInt32BigEndian(frame.AsSpan(offset, 4));
}
