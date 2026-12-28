namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Linq;
using System.Threading.Tasks;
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
using ZoneEngine_New.Core.Movement;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed class MultiplayerTransferVisibilityTests
{
    private const uint Appearance = 0x271b3a6b;
    private const uint Activation = 0x570c2039;
    private const uint Removal = 0x36510078;

    [TestMethod]
    [DataRow(6553)]
    [DataRow(800)]
    public async Task SamePlayfieldDeathAcknowledgesOneFreshReadyOnTheWire(int playfield)
    {
        using var fixture = new PlayfieldTransferTests.Fixture();
        var world = fixture.World(playfield);
        var locality = world.GetRequiredService<PlayfieldLocality>();
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        await using var owner = await DoorNetworkIntegrationTests.WirePeer.ConnectAsync(listener, CreatePlayer(fixture, world, 1));
        await using var observer = await DoorNetworkIntegrationTests.WirePeer.ConnectAsync(listener, CreatePlayer(fixture, world, 2));
        var player = owner.Player;
        var router = new MessageRouter([new CharInPlayMessageHandler()], owner.Log);
        foreach (var peer in new[] { owner, observer })
        {
            peer.Player.MarkServerInPlay(DateTime.UtcNow);
            locality.ActivatePlayerVisibility(peer.Player, awaitClientReady: true);
            await Ready(peer, peer.Player.Identity);
        }
        Assert.AreEqual(1, Count(await ReadFrames(owner), player, Activation));
        await ReadFrames(observer);
        Assert.IsTrue(player.ClientInPlay);
        fixture.Owner(world, () =>
        {
            player.StoreSavePoint();
            player.OnDeath();
            player.RequestRespawn();
            Assert.IsTrue(player.IsDead);
            player.Tick(4);
            Assert.IsTrue(player.IsDead);
        });
        Assert.AreEqual(1, Count(await ReadFrames(observer), player, Removal));
        fixture.Owner(world, () => player.Tick(0));
        Assert.IsFalse(player.IsDead);
        Assert.IsFalse(player.IsRespawnPending);
        var arrival = await ReadFrames(owner);
        int teleport = Array.FindIndex(arrival, frame => Key(frame) == (uint)N3MessageType.N3Teleport);
        int full = Array.FindIndex(arrival, frame => Key(frame) == (uint)N3MessageType.FullCharacter);
        Assert.IsTrue(teleport >= 0 && full > teleport);
        bool acceptedBeforeReady = player.AcceptsClientMoves(player.InPlaySinceUtc);
        await Ready(owner, observer.Player.Identity);
        Assert.AreEqual(0, Count(await ReadFrames(owner), player, Activation));
        await Ready(owner, player.Identity);
        Assert.AreEqual(1, Count(await ReadFrames(owner), player, Activation), "Missing post-reclaim CharInPlay acknowledgment");
        Assert.IsFalse(acceptedBeforeReady);
        Assert.IsTrue(player.AcceptsClientMoves(DateTime.UtcNow));
        Assert.IsTrue(locality.IsVisibleTo(player, observer.Player));
        var restored = await ReadFrames(observer);
        Assert.AreEqual(1, Count(restored, player, Appearance));
        Assert.AreEqual(1, Count(restored, player, Activation));
        await Ready(owner, player.Identity);
        Assert.AreEqual(0, Count(await ReadFrames(owner), player, Activation));
        Assert.AreEqual(0, Count(await ReadFrames(observer), player, Appearance));
        Assert.AreEqual(0, owner.Log.Errors.Count + observer.Log.Errors.Count);

        async Task Ready(DoorNetworkIntegrationTests.WirePeer peer, Identity identity)
        {
            await peer.SendAsync(new CharInPlayMessage { Identity = identity });
            await fixture.DrainGameplayAsync(world, router);
        }

        static int Count(byte[][] frames, Player actor, uint type) => frames.Count(frame =>
            IsActorFrame(frame) && Key(frame) == type && BinaryPrimitives.ReadInt32BigEndian(frame.AsSpan(24)) == actor.Identity.Instance);

        static async Task<byte[][]> ReadFrames(DoorNetworkIntegrationTests.WirePeer peer)
        {
            // A distinct boundary packet makes absence assertions independent of network timing.
            peer.Session.Send(new CharInPlayMessage { Identity = peer.Player.Identity, Unknown = 0x7f });
            var frames = new System.Collections.Generic.List<byte[]>();
            while (frames.Count < 128)
            {
                byte[] frame = await peer.ReadPacketAsync();
                if (IsActorFrame(frame) && Key(frame) == Activation && frame[28] == 0x7f)
                    return frames.ToArray();
                frames.Add(frame);
            }
            throw new AssertFailedException("Missing batch boundary.");
        }
    }

    [TestMethod]
    public void CrossPlayfieldDeathWaitsForDestinationReconnectAndAcknowledgesOnlyItsSession()
    {
        using var fixture = new PlayfieldTransferTests.Fixture();
        fixture.EnableRaidRouting(RequirementMaskTests.Data, () => DateTime.UtcNow);
        var source = fixture.World(6553);
        var destination = fixture.World(800);
        Player player = CreatePlayer(fixture, source, 1);
        var log = new DoorNetworkIntegrationTests.WireLogger();
        player.Logger = log;
        var oldSession = (ZoneSession)player.Session!;
        Acknowledge(fixture, source, player, oldSession);
        Assert.IsTrue(player.ClientInPlay);
        fixture.Packets(oldSession);
        fixture.Owner(source, () =>
        {
            player.StoreSavePoint(800, new Vector3(10, 0, 10));
            player.OnDeath();
            player.Tick(4);
        });
        Assert.IsTrue(oldSession.IsTransferring, string.Join(Environment.NewLine, log.Errors));
        fixture.Drain(source);
        fixture.Drain(destination);
        Assert.AreSame(destination, player.Playfield, string.Join(Environment.NewLine, log.Errors));
        Assert.IsFalse(player.IsDead);
        var current = Reconnect(fixture, destination, player, oldSession);
        Assert.IsFalse(player.ClientInPlay);
        fixture.Packets(current);
        Acknowledge(fixture, destination, player, oldSession);
        Assert.IsFalse(player.ClientInPlay);
        Acknowledge(fixture, destination, player, current);
        Acknowledge(fixture, destination, player, current);
        Assert.IsTrue(player.ClientInPlay);
        Assert.AreEqual(1, fixture.Packets(current).Count(frame => IsActorFrame(frame) && Key(frame) == Activation));
    }

    [TestMethod]
    public void DelayedWorldReadyCannotLoseTeammateActivation()
    {
        using var fixture = new PlayfieldTransferTests.Fixture();
        var source = fixture.World(4328);
        var destination = fixture.World(4389);
        Player[] players = Enumerable.Range(1, 6).Select(id => CreatePlayer(fixture, source, id)).ToArray();
        var departing = players.Select(player => (ZoneSession)player.Session!).ToArray();
        for (int index = 0; index < players.Length; index++)
            Assert.IsTrue(departing[index].TransferToPlayfield(destination, new Vector3(10 + index, 0, 10)));
        fixture.Drain(source);
        fixture.Drain(destination);

        var sessions = players.Select((player, index) => Reconnect(fixture, destination, player, departing[index])).ToArray();
        var visibility = destination.GetRequiredService<PlayfieldLocality>();
        var views = sessions.Select((_, index) => new Observer(players[index].Identity.Instance, players.Length)).ToArray();

        // This schedule deliberately holds native actor creation behind world readiness. The native
        // activation message itself does not wait for the subject (Gamecode +4017 and +72b96).
        for (int index = 0; index < sessions.Length; index++)
            views[index].Receive(fixture.Packets(sessions[index]));

        foreach (int index in new[] { 4, 1, 5, 0, 3, 2 })
        {
            views[index].SetWorldReady();
            Acknowledge(fixture, destination, players[index], sessions[index]);
            for (int observer = 0; observer < sessions.Length; observer++)
                views[observer].Receive(fixture.Packets(sessions[observer]));
        }

        int premature = views.Sum(view => view.PrematureAppearances);
        int missed = views.Sum(view => view.MissingActivations);
        int invisible = views.Sum(view => players.Count(target => !view.IsSelf(target) && !view.CanTarget(target)));
        int advertised = players.Sum(observer => players.Count(target => visibility.IsVisibleTo(target, observer)));
        Console.WriteLine($"six players: premature={premature} activation-without-actor={missed} invisible={invisible} server-visible={advertised}");
        Assert.AreEqual(30, advertised);
        Assert.AreEqual(0, premature, "Remote snapshots must reach the destination client after its ready signal.");
        Assert.AreEqual(0, missed);
        Assert.AreEqual(0, invisible);
        Assert.AreEqual(30, views.Sum(view => view.Appearances));
    }

    [TestMethod]
    [DataRow(2, 500, 501)]
    [DataRow(6, 4005, 4337)]
    [DataRow(6, 4005, 4692)]
    [DataRow(6, 647, 1931)]
    [DataRow(12, 4328, 4389)]
    [DataRow(36, 4328, 4389)]
    public void SimultaneousHandoffsPublishEveryDirectedRelationship(int count, int from, int to)
    {
        using var fixture = new PlayfieldTransferTests.Fixture();
        var source = fixture.World(from);
        var destination = fixture.World(to);
        var players = Enumerable.Range(1, count).Select(id => CreatePlayer(fixture, source, id)).ToArray();
        PrimeSource(fixture, source, players);

        var evidence = new VisibilityEvidence();
        var scheduling = new Random(12000 + count);
        TransferLeg(fixture, source, destination, players, scheduling, parallel: count > 2, evidence);
        TransferLeg(fixture, destination, source, players, scheduling, parallel: false, evidence);

        evidence.Verify(legs: 2, count);
    }

    [TestMethod]
    public void ThousandVaryingSixCharacterRoundTripsKeepVisibilitySymmetric()
    {
        using var fixture = new PlayfieldTransferTests.Fixture();
        var source = fixture.World(4328);
        var destination = fixture.World(4389);
        var players = Enumerable.Range(1, 6).Select(id => CreatePlayer(fixture, source, id)).ToArray();
        PrimeSource(fixture, source, players);

        var scheduling = new Random(12000);
        var evidence = new VisibilityEvidence();
        for (int cycle = 0; cycle < 1000; cycle++)
        {
            TransferLeg(fixture, source, destination, players, scheduling, parallel: cycle % 2 == 0, evidence);
            TransferLeg(fixture, destination, source, players, scheduling, parallel: cycle % 3 == 0, evidence);
        }

        evidence.Verify(legs: 2000, players.Length);
    }


    [TestMethod]
    public void ExistingReadinessDeadlineCompletesPeerSnapshotsOnlyOnce()
    {
        using var fixture = new PlayfieldTransferTests.Fixture();
        var source = fixture.World(500);
        var destination = fixture.World(501);
        var players = Enumerable.Range(1, 2).Select(id => CreatePlayer(fixture, source, id)).ToArray();
        var old = players.Select(player => (ZoneSession)player.Session!).ToArray();
        foreach (ZoneSession session in old)
            Assert.IsTrue(session.TransferToPlayfield(destination, new Vector3(8, 0, 8)));
        fixture.Drain(source);
        fixture.Drain(destination);

        var sessions = players.Select((player, i) => Reconnect(fixture, destination, player, old[i])).ToArray();
        var viewers = players.Select(player => new Observer(player.Identity.Instance, players.Length)).ToArray();
        for (int i = 0; i < viewers.Length; i++)
        {
            viewers[i].Receive(fixture.Packets(sessions[i]));
            Assert.AreEqual(0, viewers[i].Appearances);
            viewers[i].SetWorldReady();
        }

        var locality = destination.GetRequiredService<PlayfieldLocality>();
        fixture.Owner(destination, () =>
        {
            foreach (Player player in players)
                player.MarkServerInPlay(DateTime.UtcNow.AddSeconds(-11));
            locality.Tick(0);
            locality.Tick(0);
        });
        for (int i = 0; i < viewers.Length; i++)
        {
            Acknowledge(fixture, destination, players[i], sessions[i]);
            viewers[i].Receive(fixture.Packets(sessions[i]));
            Assert.AreEqual(1, viewers[i].Appearances);
            Assert.AreEqual(1, viewers[i].Activations);
            Assert.IsTrue(viewers[i].CanTarget(players[1 - i]));
        }
    }

    private static void PrimeSource(PlayfieldTransferTests.Fixture fixture, Playfield source, Player[] players)
    {
        var visibility = source.GetRequiredService<PlayfieldLocality>();
        fixture.Owner(source, () =>
        {
            foreach (Player player in players)
                visibility.ActivatePlayerVisibility(player);
        });
        foreach (Player player in players)
            fixture.Packets((ZoneSession)player.Session!);
    }

    private static void TransferLeg(PlayfieldTransferTests.Fixture fixture, Playfield source, Playfield destination,
        Player[] players, Random scheduling, bool parallel, VisibilityEvidence evidence)
    {
        ZoneSession[] oldSessions = players.Select(player => (ZoneSession)player.Session!).ToArray();
        int[] order = Enumerable.Range(0, players.Length).ToArray();
        scheduling.Shuffle(order);
        if (parallel)
            Parallel.ForEach(order, Schedule);
        else
            foreach (int participant in order)
                Schedule(participant);

        fixture.Drain(source);
        fixture.Drain(destination);
        var sourceRegistry = source.GetRequiredService<DynelRegistry>();
        var destinationRegistry = destination.GetRequiredService<DynelRegistry>();
        foreach (Player player in players)
        {
            if (sourceRegistry.TryGet(player.Identity, out _) || !destinationRegistry.TryGet(player.Identity, out var current)
                || !ReferenceEquals(current, player) || !ReferenceEquals(player.Playfield, destination))
                evidence.StaleRegistrations++;
        }

        var views = players.Select(player => new Observer(player.Identity.Instance, players.Length)).ToArray();
        var sessions = new ZoneSession?[players.Length];
        scheduling.Shuffle(order);
        foreach (int id in order)
        {
            sessions[id] = Reconnect(fixture, destination, players[id], oldSessions[id], prior =>
            {
                evidence.SourceRemovals += prior.Count(packet => IsActorFrame(packet) && Key(packet) == Removal);
            });
            ReadObservers();
            if (scheduling.Next(3) == 0)
                SetReady(id);
        }

        scheduling.Shuffle(order);
        foreach (int id in order)
            SetReady(id);

        var visibility = destination.GetRequiredService<PlayfieldLocality>();
        for (int observer = 0; observer < players.Length; observer++)
        {
            for (int subject = 0; subject < players.Length; subject++)
            {
                if (subject == observer)
                    continue;
                if (!visibility.IsVisibleTo(players[subject], players[observer]))
                    evidence.MissingServerEdges++;
                if (!views[observer].CanTarget(players[subject]))
                    evidence.MissingClientActors++;
                if (observer < subject && views[observer].CanTarget(players[subject]) != views[subject].CanTarget(players[observer]))
                    evidence.AsymmetricPairs++;
            }
        }

        evidence.Appearances += views.Sum(view => view.Appearances);
        evidence.PrematureAppearances += views.Sum(view => view.PrematureAppearances);
        evidence.MissingActivations += views.Sum(view => view.MissingActivations);
        evidence.Activations += views.Sum(view => view.Activations);

        void Schedule(int id)
            => Assert.IsTrue(oldSessions[id].TransferToPlayfield(destination, new Vector3(8 + id % 5, 0, 8 + id / 5)));

        void SetReady(int id)
        {
            if (views[id].Ready)
                return;
            ZoneSession session = sessions[id]!;
            views[id].SetWorldReady();
            Acknowledge(fixture, destination, players[id], session);
            Acknowledge(fixture, destination, players[id], session); // A replay may not introduce a second peer copy.
            ReadObservers();
        }

        void ReadObservers()
        {
            for (int index = 0; index < sessions.Length; index++)
                if (sessions[index] is { } session)
                    views[index].Receive(fixture.Packets(session));
        }
    }

    private sealed class VisibilityEvidence
    {
        internal int Appearances;
        internal int PrematureAppearances;
        internal int Activations;
        internal int MissingActivations;
        internal int MissingClientActors;
        internal int AsymmetricPairs;
        internal int MissingServerEdges;
        internal int SourceRemovals;
        internal int StaleRegistrations;

        internal void Verify(int legs, int count)
        {
            int expected = legs * count * (count - 1);
            Console.WriteLine($"legs={legs} characters={count} expected-directed={expected} appearances={Appearances} "
                + $"premature={PrematureAppearances} activations={Activations} without-actor={MissingActivations} "
                + $"untargetable={MissingClientActors} asymmetric={AsymmetricPairs} absent-edges={MissingServerEdges} "
                + $"source-removals={SourceRemovals} stale={StaleRegistrations}");
            Assert.AreEqual(0, PrematureAppearances);
            Assert.AreEqual(0, MissingActivations);
            Assert.AreEqual(0, MissingClientActors);
            Assert.AreEqual(0, AsymmetricPairs);
            Assert.AreEqual(0, MissingServerEdges);
            Assert.AreEqual(0, StaleRegistrations);
            Assert.AreEqual(expected / 2, SourceRemovals);
            Assert.AreEqual(expected, Appearances);
            Assert.AreEqual(expected, Activations);
        }
    }

    [TestMethod]
    public void IndependentPandemoniumRaidsPublishAndHealOnlyTheirOwnMembers()
    {
        const int resource = 4389;
        const int exterior = 4328;
        const int heal = 28650;
        const int buff = 28669;
        using var fixture = new PlayfieldTransferTests.Fixture();
        var data = new GameDataStore(new StubLogger());
        fixture.EnableRaidRouting(data, () => DateTime.UtcNow);
        var source = fixture.World(exterior);
        var catalog = RequirementMaskTests.Catalog;
        var items = new ItemBuilder(catalog, new StubLogger());
        var first = RaidWorld(0);
        var second = RaidWorld(1);
        Player[] players = Enumerable.Range(1, 4).Select(id => CreatePlayer(fixture, source, id)).ToArray();
        Playfield[] expected = [first, second, first, second];
        foreach (Player player in players)
        {
            fixture.Manager.Teams.AttachPlayer(player);
            player.Stats.Set(CharacterStat.MaxNCU, 200);
        }

        FormRaid(players[0], players[2]);
        FormRaid(players[1], players[3]);
        ZoneSession[] departing = players.Select(player => (ZoneSession)player.Session!).ToArray();
        for (int index = 0; index < players.Length; index++)
        {
            int id = index;
            fixture.Owner(source, () => Assert.IsTrue(fixture.Manager.WithPlayfield(resource, players[id], world =>
            {
                Assert.AreSame(expected[id], world);
                Assert.IsTrue(departing[id].TransferToPlayfield(world, new Vector3(8 + id, -1000, 8)));
            })));
        }
        fixture.Drain(source);
        fixture.Drain(first);
        fixture.Drain(second);

        var observers = players.Select(player => new Observer(player.Identity.Instance, players.Length)).ToArray();
        var sessions = new ZoneSession[players.Length];
        foreach (int id in new[] { 3, 0, 1, 2 })
            sessions[id] = Reconnect(fixture, expected[id], players[id], departing[id]);

        for (int id = 0; id < players.Length; id++)
        {
            observers[id].Receive(fixture.Packets(sessions[id]));
            observers[id].SetWorldReady();
            Acknowledge(fixture, expected[id], players[id], sessions[id]);
        }

        for (int id = 0; id < players.Length; id++)
        {
            observers[id].Receive(fixture.Packets(sessions[id]));
            Assert.AreEqual(1, observers[id].Appearances);
            Assert.AreEqual(1, observers[id].Activations);
            for (int peer = 0; peer < players.Length; peer++)
                Assert.AreEqual(peer != id && ReferenceEquals(expected[id], expected[peer]), observers[id].CanTarget(players[peer]));
        }

        Player doctor = players[0];
        Player patient = players[2];
        Player outsider = players[1];
        foreach (CharacterStat stat in new[] { CharacterStat.BiologicalMetamorphosis, CharacterStat.MaterialMetamorphosis,
                     CharacterStat.PsychologicalModification, CharacterStat.SensoryImprovement })
            doctor.Stats.Set(stat, 1500);
        doctor.Stats.Set(CharacterStat.Profession, 10);
        doctor.Stats.Set(CharacterStat.VisualProfession, 10);
        doctor.Stats.Set(CharacterStat.MaxNanoEnergy, 2000);
        doctor.Stats.Set(CharacterStat.CurrentNano, 2000);
        doctor.TryAddUploadedNano(heal);
        doctor.TryAddUploadedNano(buff);
        patient.Stats.Set(CharacterStat.Health, 13);
        outsider.Stats.Set(CharacterStat.Health, 23);
        var handler = new CharacterActionMessageHandler(null!, fixture.Manager.Teams);
        Request(outsider, heal);
        Assert.IsNull(doctor.PendingCast);
        Assert.AreEqual(2000, doctor.Stats.GetOrZero(CharacterStat.CurrentNano));
        Assert.AreEqual(23, outsider.Stats.GetOrZero(CharacterStat.Health));

        Request(patient, heal);
        var healing = doctor.PendingCast ?? throw new AssertFailedException("Complete Healing was refused.");
        fixture.Owner(first, () => NanoRuntime.Tick(doctor, healing.CompletesAtUtc.AddTicks(1)));
        Assert.AreEqual(patient.Stats.GetOrZero(CharacterStat.MaxHealth), patient.Stats.GetOrZero(CharacterStat.Health));
        Assert.AreEqual(23, outsider.Stats.GetOrZero(CharacterStat.Health));

        int previousInitiative = patient.Stats.GetOrZero(CharacterStat.NanoCInit);
        fixture.Owner(first, () => Assert.AreEqual(NanoCastRefusal.None,
            NanoRuntime.TryStartCast(doctor, buff, patient.Identity, doctor.NanoRechargeUntilUtc.AddTicks(1))));
        var enhancing = doctor.PendingCast ?? throw new AssertFailedException("Instinctive Control was refused.");
        fixture.Owner(first, () =>
        {
            NanoRuntime.Tick(doctor, enhancing.CompletesAtUtc.AddTicks(1));
            first.RebasePendingStats(patient);
        });
        Assert.IsTrue(patient.TryGetBuff(buff, out var running));
        Assert.AreEqual(doctor.Identity, running!.Source);
        Assert.AreEqual(previousInitiative + 200, patient.Stats.GetOrZero(CharacterStat.NanoCInit));
        Assert.IsFalse(outsider.TryGetBuff(buff, out _));
        fixture.Owner(first, () => new CharDCMoveMessageHandler().Handle(new CharDCMoveMessage
        {
            Identity = doctor.Identity,
            MoveType = (byte)MovementAction.Update,
            Heading = new SmokeLounge.AOtomation.Messaging.GameData.Quaternion
                { X = doctor.Rotation.xf, Y = doctor.Rotation.yf, Z = doctor.Rotation.zf, W = doctor.Rotation.wf },
            Coordinates = new SmokeLounge.AOtomation.Messaging.GameData.Vector3
                { X = doctor.Position.xf, Y = doctor.Position.yf, Z = doctor.Position.zf }
        }, sessions[0]));

        byte[][] delivered = fixture.Packets(sessions[2]);
        Assert.HasCount(1, delivered.Where(IsHealingUpdate));
        Assert.HasCount(1, delivered.Where(IsBuffDuration));
        Assert.HasCount(1, delivered.Where(IsDoctorMovement));
        Assert.IsFalse(fixture.Packets(sessions[1]).Any(packet =>
            IsHealingUpdate(packet) || IsBuffDuration(packet) || IsDoctorMovement(packet)));
        Console.WriteLine("Two private raids: 4 directed publications, 0 cross-instance edges, 1 heal, 1 buff, "
            + "1 movement update landed, 1 cross-instance heal refused.");

        bool IsHealingUpdate(byte[] packet) => IsActorFrame(packet) && packet.Length >= 57 && Key(packet) == 0x3710256c
            && Word(packet, 24) == patient.Identity.Instance && Word(packet, 33) > 0 && Word(packet, 49) == doctor.Identity.Instance;
        bool IsBuffDuration(byte[] packet) => IsActorFrame(packet) && packet.Length == 55 && Key(packet) == 0x5e477770
            && Word(packet, 24) == patient.Identity.Instance && Word(packet, 29) == 0x62
            && Word(packet, 41) == buff && Word(packet, 45) == doctor.Identity.Instance;
        bool IsDoctorMovement(byte[] packet) => IsActorFrame(packet) && Key(packet) == 0x54111123
            && Word(packet, 24) == doctor.Identity.Instance;
        static int Word(byte[] packet, int offset) => BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(offset));

        Playfield RaidWorld(int slot) => fixture.World(RaidPlayfieldIds.Create(resource, slot),
            itemCatalog: catalog, itemBuilder: items, resourceId: resource, configure: services =>
            {
                services.AddSingleton<IGameData>(data);
                services.AddSingleton<IItemBuilder>(items);
                services.AddSingleton<IItemTemplateCatalog>(catalog);
                services.AddSingleton<IInventoryRepository>(new StubInventoryRepository());
            });

        void FormRaid(Player leader, Player member)
        {
            TeamAction(leader, member, CharacterActionType.TeamRequestInvite);
            TeamAction(member, leader, CharacterActionType.TeamRequestReply);
            Assert.IsTrue(fixture.Manager.Teams.ConvertToRaid(leader));
        }

        void TeamAction(Player actor, Player subject, CharacterActionType action)
            => fixture.Owner(source, () => Assert.IsTrue(fixture.Manager.Teams.TryHandle(actor, new CharacterActionMessage
            {
                Identity = actor.Identity, Target = subject.Identity, Action = action, Parameter2 = 1
            })));

        void Request(Player recipient, int nanoId) => fixture.Owner(first, () => handler.Handle(new CharacterActionMessage
        {
            Identity = doctor.Identity, Target = recipient.Identity, Action = CharacterActionType.CastNano, Parameter2 = nanoId
        }, sessions[0]));
    }

    private static Player CreatePlayer(PlayfieldTransferTests.Fixture fixture, Playfield world, int id)
    {
        Player player = fixture.Player(world, id);
        player.Name = "Visibility tester " + id;
        foreach (CharacterStat stat in CharacterHydrationValidator.RequiredSpawnStats)
            player.Stats.Set(stat, 1, StatDetail.Base);
        player.Stats.Set(CharacterStat.Flags, 0x00081241);
        player.Stats.Set(CharacterStat.Expansion, 171);
        player.Stats.Set(CharacterStat.HeadMesh, 40683);
        player.Stats.Set(CharacterStat.Level, 220);
        player.Stats.Set(CharacterStat.Scale, 100);
        player.Stats.Set(CharacterStat.MaxHealth, 100);
        player.Stats.Set(CharacterStat.Health, 100);
        return player;
    }

    private static ZoneSession Reconnect(PlayfieldTransferTests.Fixture fixture, Playfield world, Player player, ZoneSession previous,
        Action<byte[][]>? inspectPrior = null)
    {
        var codec = new ZoneMessageCodec();
        byte[][] packets = fixture.Packets(previous);
        inspectPrior?.Invoke(packets);
        ZoneRedirectionMessage redirect = packets
            .Where(packet => packet.Length >= 20 && Key(packet) == (uint)SystemMessageType.ZoneRedirection)
            .Select(packet => codec.Deserialize(packet)?.Body).OfType<ZoneRedirectionMessage>().Single();
        Assert.IsTrue(fixture.ClaimRedirect(player.Identity.Instance, redirect));
        previous.Close();
        ZoneSession session = fixture.ReconnectFromInbound(world, player);
        Assert.AreEqual(SessionState.InPlay, session.State);
        Assert.AreSame(player, session.Player);
        return session;
    }

    private static void Acknowledge(PlayfieldTransferTests.Fixture fixture, Playfield world, Player player, ZoneSession session)
        => fixture.Owner(world, () => new CharInPlayMessageHandler().Handle(
            new CharInPlayMessage { Identity = player.Identity, Unknown = 0 }, session));

    private static uint Key(byte[] packet) => BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16));

    private static bool IsActorFrame(byte[] packet)
        => packet.Length >= 29 && BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(2)) == (ushort)PacketType.N3Message
           && BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(20)) == 50000;

    private sealed class Observer(int localCharacter, int participants)
    {
        private readonly bool[] _actors = new bool[participants + 1];
        private readonly bool[] _deferred = new bool[participants + 1];
        private readonly bool[] _active = new bool[participants + 1];
        private bool _ready;

        internal int PrematureAppearances { get; private set; }
        internal int MissingActivations { get; private set; }
        internal int Appearances { get; private set; }
        internal int Activations { get; private set; }
        internal bool Ready => _ready;
        internal bool IsSelf(Player player) => player.Identity.Instance == localCharacter;
        internal bool CanTarget(Player player) => _active[player.Identity.Instance];

        internal void SetWorldReady()
        {
            _ready = true;
            for (int subject = 1; subject < _actors.Length; subject++)
                _actors[subject] |= _deferred[subject];
        }

        internal void Receive(byte[][] packets)
        {
            foreach (byte[] packet in packets)
            {
                if (!IsActorFrame(packet))
                    continue;
                int subject = BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(24));
                if (subject == localCharacter || subject < 1 || subject >= _actors.Length)
                    continue;
                switch (Key(packet))
                {
                    case Appearance:
                        Appearances++;
                        if (_ready)
                            _actors[subject] = true;
                        else
                        {
                            PrematureAppearances++;
                            _deferred[subject] = true;
                        }
                        break;
                    case Activation:
                        Activations++;
                        if (_actors[subject])
                            _active[subject] = true;
                        else
                            MissingActivations++;
                        break;
                }
            }
        }
    }
}
