namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Network;

[TestClass]
public sealed class TrainingConformancePathTests
{
    const CharacterStat Martial = CharacterStat.MartialArts;
    const CharacterStat Agility = CharacterStat.Agility;
    const int ExtraIp = 37;
    // Level ten earns 1500 + 9 * 4000. Extra IP and lifetime expenditure are stored separately.
    const int Total = 37500 + ExtraIp;
    const int Available = Total - 1000;
    readonly ZoneMessageCodec codec = new();
    readonly SkillMessageHandler handler = new();

    [TestMethod]
    [DataRow(21)]
    [DataRow(30)]
    public void TemporaryAbilityBonusesCannotPayForAStoredSkillAboveTwenty(int target)
    {
        using var world = Soldier(5);
        var actor = world.First;
        Assert.AreEqual(15, actor.Stats.Get(Agility));
        Assert.AreEqual(8, actor.Stats.Get(Martial));
        AssertUnchanged(world, [(Martial, (uint)target)], [(Martial, 5)]);
    }

    [TestMethod]
    [DataRow(5, 23)]
    [DataRow(0, 22)]
    [DataRow(-5, 21)]
    public void BaseTwentyIsTrainableAndEffectiveTrickleStillUsesLiveAbilities(int bonus, int effective)
    {
        using var world = Soldier(bonus);
        var actor = world.First;
        // Soldier Martial Arts costs 2 * (5 + ... + 19) = 360.
        Send(world, [(Martial, 20)]);
        Reply(world, Available - 360, [(Martial, 20)]);
        Assert.AreEqual(20, actor.Stats.Get(Martial, StatDetail.Base));
        Assert.AreEqual(effective, actor.Stats.Get(Martial));
        Assert.AreEqual(10, actor.Stats.Get(Agility, StatDetail.Base));
        Assert.AreEqual(10 + bonus, actor.Stats.Get(Agility));
        AssertBalance(actor, Available - 360);
        if (bonus == 0)
            return;
        Assert.IsTrue(NanoRuntime.StripBuff(actor, AbilityBuff));
        actor.RebaseStats();
        Assert.AreEqual(22, actor.Stats.Get(Martial));
        AssertBalance(actor, Available - 360);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void SameRequestRaisesUseEachDeltaOnceAndPersistOnlySettledBases(bool skillFirst)
    {
        using var world = Soldier(5);
        var actor = world.First;
        // 50% Agility. Raising its stored value from ten to eleven adds one to the skill cap.
        // The level-ten Soldier pays 400 for Martial Arts and 20 for Solitus Agility.
        (CharacterStat, uint)[] raises = skillFirst ? [(Martial, 21), (Agility, 11)] : [(Agility, 11), (Martial, 21)];
        Send(world, raises);
        Reply(world, Available - 420, raises);
        Assert.AreEqual(11, actor.Stats.Get(Agility, StatDetail.Base));
        Assert.AreEqual(16, actor.Stats.Get(Agility));
        Assert.AreEqual(21, actor.Stats.Get(Martial, StatDetail.Base));
        Assert.AreEqual(24, actor.Stats.Get(Martial));
        AssertBalance(actor, Available - 420);
        Assert.IsTrue(DirtyCheckpointDue(actor));

        var store = new Checkpoint();
        using var snapshots = new CharacterSnapshotService(store, store, new StubLogger());
        snapshots.CommitOnline(actor);
        Assert.AreEqual(1, store.Writes);
        Assert.AreEqual(actor.Identity.Instance, store.CharacterId);
        Assert.AreEqual(11, store.Bases[Agility]);
        Assert.AreEqual(21, store.Bases[Martial]);
        Assert.AreEqual(ExtraIp, store.Bases[CharacterStat.IP]);
        Assert.AreEqual(1420, store.Bases[CharacterStat.UsedIP]);

        world.FirstSession.Sent.Clear();
        Send(world, raises);
        Reply(world, Available - 420, raises);
        AssertBalance(actor, Available - 420);
        Assert.AreEqual(1, world.FirstSession.Sent.Count);
    }

    [TestMethod]
    [DataRow(419, false)]
    [DataRow(420, true)]
    [DataRow(421, true)]
    public void ServerChargesTheWholePacketIncludingAnExactBalance(int available, bool accepted)
    {
        // Current server admission policy. The client preview's positive-remainder check
        // does not establish an authoritative server rejection.
        using var world = Soldier(0, available);
        var actor = world.First;
        Send(world, [(Agility, 11), (Martial, 21)]);
        uint agility = accepted ? 11u : 10u, skill = accepted ? 21u : 5u;
        int remaining = accepted ? available - 420 : available;
        Reply(world, remaining, [(Agility, agility), (Martial, skill)]);
        Assert.AreEqual((int)agility, actor.Stats.Get(Agility, StatDetail.Base));
        Assert.AreEqual((int)skill, actor.Stats.Get(Martial, StatDetail.Base));
        AssertBalance(actor, remaining);
        Assert.AreEqual(accepted, DirtyCheckpointDue(actor));
    }

    [TestMethod]
    [DataRow(138, 7)]
    [DataRow(139, 8)]
    [DataRow(140, 8)]
    public void ServerKeepsPricedSkillsSeparateFromPreviewExclusions(int id, int cost)
    {
        using var world = Soldier(0);
        var skill = (CharacterStat)id;
        Send(world, [(skill, 6)]);
        Reply(world, Available - cost, [(skill, 6)]);
        Assert.AreEqual(6, world.First.Stats.Get(skill, StatDetail.Base));
        AssertBalance(world.First, Available - cost);
    }

    [TestMethod]
    public void RejectedPacketsRestoreAuthoritativePairsWithoutPartialWritesOrPublication()
    {
        using var world = Soldier(5);
        AssertUnchanged(world, [], []);
        AssertUnchanged(world, [(Agility, 11), (Martial, 22)], [(Agility, 10), (Martial, 5)]);
        AssertUnchanged(world, [(Agility, 11), (Martial, 4)], [(Agility, 10), (Martial, 5)]);
        AssertUnchanged(world, [(Martial, 6), (Agility, 37)], [(Martial, 5), (Agility, 10)]);
        AssertUnchanged(world, [(Martial, 6), (Martial, 7)], [(Martial, 5)]);
        AssertUnchanged(world, [(Agility, 11), (CharacterStat.GmLevel, 1)], [(Agility, 10)]);
        AssertUnchanged(world, [(Agility, 11), (CharacterStat.UsedIP, 1001)], [(Agility, 10)]);
        AssertUnchanged(world, [(Agility, 11), (Martial, uint.MaxValue)], [(Agility, 10), (Martial, 5)]);
        AssertUnchanged(world, [(Agility, 10), (Martial, 5)], [(Agility, 10), (Martial, 5)]);
        AssertUnchanged(world, Enumerable.Repeat((Martial, 6u), 76).ToArray(), [(Martial, 5)]);
    }

    [TestMethod]
    public void WrongActorStaleSessionAndQuarantineGetNoReplyOrDebit()
    {
        using var world = Soldier(5);
        var player = world.First;
        var session = world.FirstSession;
        var request = new SkillMessage { Identity = world.Second.Identity, Skills = [new() { Value1 = Martial, Value2 = 20 }] };
        handler.Handle(request, session);
        request.Identity = player.Identity;
        session.State = SessionState.Connected;
        handler.Handle(request, session);
        session.State = SessionState.InPlay;
        var stale = new RecordingZoneSession { State = SessionState.InPlay };
        stale.BindPlayer(player);
        handler.Handle(request, stale);
        player.QuarantinePersistence();
        handler.Handle(request, session);
        Assert.AreEqual(0, stale.Sent.Count);
        Assert.AreEqual(0, session.Sent.Count);
        Assert.AreEqual(0, world.SecondSession.Sent.Count);
        Assert.AreEqual(5, player.Stats.Get(Martial, StatDetail.Base));
        AssertBalance(player, Available);
        Assert.IsFalse(DirtyCheckpointDue(player));
    }

    [TestMethod]
    public void BodyDevelopmentPublishesTheRebasedMaximumAfterTheSkillReply()
    {
        using var world = Soldier(0);
        var actor = world.First;
        int previous = actor.Stats.Get(CharacterStat.MaxHealth);
        Send(world, [(CharacterStat.BodyDevelopment, 6)]);
        Reply(world, Available - 5, [(CharacterStat.BodyDevelopment, 6)]);
        Assert.AreEqual(previous + 3, actor.Stats.Get(CharacterStat.MaxHealth));
        var messages = world.FirstSession.Sent;
        var update = messages.OfType<StatMessage>().Single(m =>
            m.Stats.Any(s => s.Value1 == CharacterStat.MaxHealth && s.Value2 == previous + 3));
        Assert.IsTrue(messages.IndexOf(messages.OfType<SkillMessage>().Single()) < messages.IndexOf(update));
    }

    const int AbilityBuff = 990006;

    static TriggerTestWorld Soldier(int bonus, int available = Available)
    {
        var world = new TriggerTestWorld();
        ((StubGameData)world.Playfield.GetRequiredService<IGameData>()).AllowMissingXpLevels = true;
        var actor = world.First;
        var stats = actor.Stats;
        stats.Set(CharacterStat.Breed, (int)Breed.Solitus);
        stats.Set(CharacterStat.Profession, (int)Profession.Soldier);
        stats.Set(CharacterStat.Level, 10);
        stats.Set(CharacterStat.TitleLevel, 1);
        stats.Set(CharacterStat.IP, ExtraIp);
        stats.Set(CharacterStat.UsedIP, Total - available);
        stats.Set(CharacterStat.MaxNCU, 100);
        for (int id = 16; id <= 21; id++)
            stats.Set((CharacterStat)id, 10);
        for (int id = 100; id <= 168; id++)
            stats.Set((CharacterStat)id, 5);
        if (bonus != 0)
        {
            var modifiers = Enumerable.Range(16, 6).Select(id => TestNanos.Modify((CharacterStat)id, bonus));
            Assert.AreEqual(BuffApplyDecision.Apply, actor.TryApplyBuff(TestNanos.Create(AbilityBuff, modifiers: modifiers),
                actor.Identity, DateTime.UtcNow, out _, out _));
        }
        actor.RebaseStats();
        actor.FlushDirtyStats();
        actor.SaveState.SeedPersisted(new CharacterRecord { Id = actor.Identity.Instance }, stats.GetEntries()
            .Select(s => new StatRecord { StatId = (int)s.Stat, StatValue = s.Base }).ToArray());
        world.FirstSession.Sent.Clear();
        world.SecondSession.Sent.Clear();
        AssertBalance(actor, available);
        return world;
    }

    static bool DirtyCheckpointDue(Player actor) => actor.SaveState.TakeDue(
        Environment.TickCount64 + CharacterSnapshotService.MaxDirtyDelayMilliseconds + 1, actor.Identity.Instance);

    static void AssertBalance(Player actor, int remaining)
    {
        Assert.AreEqual(ExtraIp, actor.Stats.Get(CharacterStat.IP, StatDetail.Base));
        Assert.AreEqual(Total - remaining, actor.Stats.Get(CharacterStat.UsedIP, StatDetail.Base));
        Assert.AreEqual(remaining, actor.AvailableIp);
        Assert.AreEqual(remaining, actor.Stats.WireValue(CharacterStat.IP));
    }

    void AssertUnchanged(TriggerTestWorld world, (CharacterStat, uint)[] request, (CharacterStat, uint)[] bases)
    {
        var before = world.First.Stats.GetEntries().ToArray();
        world.FirstSession.Sent.Clear();
        Send(world, request);
        Reply(world, Available, bases);
        CollectionAssert.AreEqual(before, world.First.Stats.GetEntries().ToArray());
        Assert.AreEqual(1, world.FirstSession.Sent.Count);
        Assert.IsFalse(DirtyCheckpointDue(world.First));
    }

    void Send(TriggerTestWorld world, (CharacterStat, uint)[] pairs)
    {
        var bytes = Frame(world.First.Identity.Instance, false, pairs);
        var packet = codec.Deserialize(bytes);
        Assert.IsNotNull(packet);
        handler.Handle(packet.Body, world.FirstSession);
    }

    void Reply(TriggerTestWorld world, int available, (CharacterStat, uint)[] pairs)
    {
        var actor = world.First;
        var reply = world.FirstSession.Sent.OfType<SkillMessage>().Single();
        Assert.AreEqual(actor.Identity, reply.Identity);
        Assert.IsFalse(world.SecondSession.Sent.OfType<SkillMessage>().Any());
        Assert.IsFalse(world.FirstSession.Sent.OfType<StatMessage>()
            .SelectMany(packet => packet.Stats).Any(entry => entry.Value1 == CharacterStat.UsedIP));
        var expected = Frame(actor.Identity.Instance, true, [.. pairs, (CharacterStat.IP, (uint)available)]);
        CollectionAssert.AreEqual(expected, codec.Serialize(reply, 2, actor.Identity.Instance));
    }

    // Independent SkillIIR layout, 026 n3.3e205660. 16-byte header, N3 prefix, count,
    // then two big-endian words per pair. A signed -1 target keeps all its wire bits.
    static byte[] Frame(int actor, bool reply, (CharacterStat Stat, uint Value)[] pairs)
    {
        byte[] bytes = new byte[33 + pairs.Length * 8];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, 0xDFDF);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(2), 10);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(4), 1);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(6), checked((short)bytes.Length));
        Word(8, reply ? 2 : actor);
        Word(12, reply ? actor : 2);
        Word(16, 0x3E205660);
        Word(20, 50000);
        Word(24, actor);
        bytes[28] = reply ? (byte)0 : (byte)1;
        Word(29, pairs.Length);
        for (int i = 0; i < pairs.Length; i++)
        {
            Word(33 + i * 8, (int)pairs[i].Stat);
            Word(37 + i * 8, unchecked((int)pairs[i].Value));
        }
        return bytes;

        void Word(int offset, int value) => BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(offset), value);
    }

    sealed class Checkpoint : ICharacterRepository, IStatRepository
    {
        public int Writes { get; private set; }
        public int CharacterId { get; private set; }
        public Dictionary<CharacterStat, int> Bases { get; private set; } = [];

        public bool SaveOnlineCheckpoint(int characterId, CharacterRecord? location, IReadOnlyList<StatRecord> stats)
        {
            Writes++;
            CharacterId = characterId;
            Bases = stats.ToDictionary(s => (CharacterStat)s.StatId, s => s.StatValue);
            return true;
        }

        public CharacterRecord? GetById(int id) => throw new NotSupportedException();
        public void SetOnline(int id) => throw new NotSupportedException();
        public void SetOffline(int id) => throw new NotSupportedException();
        public void SaveLocation(CharacterRecord record, int online) => throw new NotSupportedException();
        public void SaveSnapshot(CharacterRecord record, int online, IReadOnlyList<StatRecord> stats) => throw new NotSupportedException();
        public IReadOnlyList<StatRecord> GetForCharacter(int id) => throw new NotSupportedException();
        public void UpsertForCharacter(int id, IReadOnlyList<StatRecord> stats) => throw new NotSupportedException();
    }
}
