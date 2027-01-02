namespace ZoneEngine_New.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO.Compression;
    using System.Linq;
    using System.Net;
    using System.Net.Sockets;
    using System.Runtime.CompilerServices;
    using System.Threading;
    using System.Threading.Tasks;

    using AORebirth.Core.GameData;
    using AORebirth.Enums;

    using Microsoft.VisualStudio.TestTools.UnitTesting;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Characters;
    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Nanos;
    using ZoneEngine_New.Core.Network;
    using ZoneEngine_New.Core.Playfield;
    using ZoneEngine_New.Core.Teams;

    using Vector3 = AORebirth.Core.Vector.Vector3;

    public sealed partial class CastNanoTests
    {
        // Use the real trained perk grants, action templates, tier expressions and child nanos.
        static readonly Lazy<ItemBuilder> TeamPerkItems = new(() => new ItemBuilder(
            new ItemTemplateCatalog(new StubGameData(HashItemCatalog.Parse("{}"), rootPath: GameDataPaths.ResolveRuntimeRoot()),
                new StubLogger()), new StubLogger()));

        [TestMethod]
        [Timeout(60000)]
        public Task FreakShieldTwoCompressedSessionsReleaseActionsAfterBothTeamCasts()
            => ExerciseTeamPerk("ERRU", 251899, [1110], 1110, 250, 251897, 0);

        [TestMethod]
        [DataRow(721, 241106, 200)]
        [DataRow(729, 241147, 1500)]
        [Timeout(60000)]
        public Task SpiritOfBlessingSelectsCasterTierAndHealsBothCompressedSessions(int tier, int child, int heal)
            => ExerciseTeamPerk("STOB", 241166, Enumerable.Range(720, tier - 719).ToArray(), 721, 20, child, heal);

        static async Task ExerciseTeamPerk(string hash, int actionId, int[] perks, int lockId, int seconds, int child, int heal)
        {
            var items = TeamPerkItems.Value;
            const int FollowUp = 900777;
            var spells = new StubItemBuilder().Add(TestNanos.Create(FollowUp, ncuCost: 0, attackDelay: 100, strain: 79009));
            var data = new StubGameData(HashItemCatalog.Parse("{}"), rootPath: GameDataPaths.ResolveRuntimeRoot())
            {
                AllowMissingXpLevels = true
            };
            using var world = new FanoutWorld(spells, data);
            var field = world.Playfield;
            var moves = field.GetRequiredService<InventoryMoveService>();
            var uses = new ItemUseService(field, new StubLogger(), moves, field.GetRequiredService<IInventoryRepository>(), items);
            var caster = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 1 }, new StubLogger(), items)
            {
                Playfield = field, FirstName = "Caster", Position = new Vector3(0, 0, 0),
                PerkCatalog = PerkCatalog.Load(data.RootPath),
                PerkActionCatalog = PerkActionCatalog.Load(data.RootPath)
            };
            caster.Inventory.Apply(new CharacterHydrationResult(), 1, items);
            var mate = world.Player(2, 5, 0, 0);
            var bystander = world.Player(3, 6, 0, 0);
            Player[] players = [caster, mate, bystander];
            foreach (Player player in players)
            {
                player.Stats.Set(CharacterStat.Level, 150);
                player.Stats.Set(CharacterStat.Profession, ReferenceEquals(player, caster) && heal > 0 ? 12 : 3);
                player.Stats.Set(CharacterStat.MaxNCU, 120);
                player.Stats.Set(CharacterStat.MaxHealth, 5000);
                player.Stats.Set(CharacterStat.Health, 500);
                player.UploadedNanoIds.Add(FollowUp);
                player.Motor.Vehicle.LandNow(player.Position.yf);
            }

            caster.LoadTrainedPerks(perks);
            int action = PerkActionCatalog.PackHash(hash);
            Assert.IsTrue(caster.PerkActions.Any(p => p.Hash == action && p.ActionTemplateId == actionId));
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            await using var first = await PerkPeer.Connect(listener, caster);
            await using var second = await PerkPeer.Connect(listener, mate);
            field.GetRequiredService<DynelRegistry>().Register(caster);
            field.GetRequiredService<PlayfieldManager>().RegisterPlayer(caster);
            field.GetRequiredService<TeamService>().AttachPlayer(caster);
            world.Join(caster, mate);
            world.MakeVisible(players);
            CollectionAssert.AreEquivalent(new[] { 1, 2 }, field.GetRequiredService<TeamService>().GetImmediateTeam(caster)!.MemberIds.ToArray());
            await Task.WhenAll(first.ReadBatch(), second.ReadBatch());

            Assert.AreEqual(ItemUseStart.Started, uses.TryBeginPerkAction(caster, action));
            Assert.IsTrue(uses.HasPending(1));
            Assert.IsFalse(uses.HasPending(2));
            Assert.AreEqual(ItemUseStart.Rejected, uses.TryBeginPerkAction(caster, action));
            var queued = await Task.WhenAll(first.ReadBatch(), second.ReadBatch());
            var queueNotice = queued[0].OfType<CharacterActionMessage>().Single(m => m.Action == CharacterActionType.QueuePerk);
            Assert.IsTrue(queueNotice.Parameter2 > 0);
            Assert.IsFalse(queued[1].OfType<CharacterActionMessage>().Any(m => m.Action == CharacterActionType.QueuePerk));
            uses.Tick(queueNotice.Parameter2 * 0.01);
            Assert.IsFalse(uses.HasPending(1));
            Assert.IsTrue(caster.PerkLocks.IsLocked(lockId, DateTime.UtcNow));
            Assert.IsFalse(mate.PerkLocks.IsLocked(lockId, DateTime.UtcNow));
            Assert.AreEqual(ItemUseStart.Rejected, uses.TryBeginPerkAction(caster, action));
            Assert.AreEqual(500, bystander.Stats.GetOrZero(CharacterStat.Health));
            Assert.IsFalse(bystander.TryGetBuff(child, out _));
            foreach (Player player in new[] { caster, mate })
            {
                Assert.IsFalse(player.IsCastingNano);
                Assert.IsFalse(player.IsInNanoRecharge(DateTime.UtcNow));
                Assert.IsFalse(player.IsStunned);
                Assert.IsFalse(moves.HasPending(player.Identity.Instance));
                Assert.AreEqual(500 + heal, player.Stats.GetOrZero(CharacterStat.Health));
                if (heal == 0)
                {
                    Assert.IsTrue(player.TryGetBuff(child, out _));
                    Assert.IsTrue(player.TryGetBuff(251898, out _));
                    player.RebaseStats();
                    Assert.AreEqual(3000, player.Stats.GetOrZero(CharacterStat.MeleeAC));
                }
            }

            var batches = await Task.WhenAll(first.ReadBatch(), second.ReadBatch());
            foreach (var batch in batches)
            {
                var casts = batch.OfType<CastNanoSpellMessage>().Where(c => c.NanoId == child).ToArray();
                CollectionAssert.AreEquivalent(new[] { caster.Identity, mate.Identity }, casts.Select(c => c.Target).ToArray());
                Assert.IsTrue(casts.All(c => c.Caster == caster.Identity && c.Identity == c.Target));
                Assert.AreEqual(2, batch.OfType<CharacterActionMessage>().Count(m => m.Action == CharacterActionType.FinishNanoCasting
                    && m.Identity == caster.Identity && m.Parameter1 == 1 && m.Parameter2 == child));
            }
            var notices = batches[0].OfType<CharacterActionMessage>().ToArray();
            Assert.IsFalse(notices.Any(m => m.Action == CharacterActionType.QueuePerk));
            Assert.AreEqual(1, notices.Count(m => m.Action == CharacterActionType.PerkUnavailable
                && m.Parameter1 == lockId && m.Parameter2 == seconds));
            Assert.IsFalse(batches[1].OfType<CharacterActionMessage>().Any(m =>
                m.Action is CharacterActionType.PerkUnavailable or CharacterActionType.QueuePerk));

            foreach (Player player in new[] { caster, mate })
            {
                DateTime now = DateTime.UtcNow;
                Assert.AreEqual(NanoCastRefusal.None, NanoRuntime.TryStartCast(player, FollowUp, player.Identity, now));
                NanoRuntime.Tick(player, now.AddSeconds(3));
                Assert.IsFalse(player.IsCastingNano);
                Assert.IsTrue(player.TryGetBuff(FollowUp, out _));
            }
            foreach (var batch in await Task.WhenAll(first.ReadBatch(), second.ReadBatch()))
            {
                CollectionAssert.AreEquivalent(new[] { caster.Identity, mate.Identity }, batch.OfType<CharacterActionMessage>()
                    .Where(m => m.Action == CharacterActionType.FinishNanoCasting && m.Parameter2 == FollowUp)
                    .Select(m => m.Identity).ToArray());
            }
        }

        // Connected peers run the real sender and independently inflate the two zlib streams.
        // An ordinary chat frame bounds each observation without sleeps or a live client.
        sealed class PerkPeer : IAsyncDisposable
        {
            readonly TcpClient _client;
            readonly ZoneSession _session;
            readonly ZLibStream _reader;
            readonly ZoneMessageCodec _codec = new();
            readonly Task _connection;
            readonly CancellationTokenSource _timeout = new(TimeSpan.FromSeconds(25));
            ushort _sequence;

            PerkPeer(TcpClient client, Socket accepted, Player player)
            {
                _client = client;
                var dispatcher = (ZoneMessageDispatcher)RuntimeHelpers.GetUninitializedObject(typeof(ZoneMessageDispatcher));
                _session = new ZoneSession(Guid.NewGuid(), accepted, new ZoneMessageCodec(), dispatcher, new StubLogger());
                player.Session?.UnbindPlayer();
                player.Session = _session;
                _session.BindPlayer(player);
                _session.State = SessionState.InPlay;
                _reader = new ZLibStream(client.GetStream(), CompressionMode.Decompress, leaveOpen: true);
                _connection = _session.RunAsync(_timeout.Token);
            }

            public static async Task<PerkPeer> Connect(TcpListener listener, Player player)
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var client = new TcpClient(AddressFamily.InterNetwork);
                var endpoint = (IPEndPoint)listener.LocalEndpoint;
                await client.ConnectAsync(endpoint.Address, endpoint.Port, deadline.Token);
                var peer = new PerkPeer(client, await listener.AcceptSocketAsync(deadline.Token), player);
                peer._session.SendInitiateCompression();
                var header = new byte[16];
                await client.GetStream().ReadExactlyAsync(header, deadline.Token);
                Assert.AreEqual((byte)0x7f, header[2]);
                return peer;
            }

            public async Task<List<MessageBody>> ReadBatch()
            {
                const string End = "team perk test end";
                var result = new List<MessageBody>();
                Identity viewer = _session.Player!.Identity;
                _session.Send(new ChatTextMessage { Identity = viewer, Text = End });
                for (int i = 0; i < 256; i++)
                {
                    var header = new byte[16];
                    await _reader.ReadExactlyAsync(header, _timeout.Token);
                    Assert.AreEqual(++_sequence, BinaryPrimitives.ReadUInt16BigEndian(header));
                    Assert.AreEqual(viewer.Instance, BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(12)));
                    int size = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(6));
                    Assert.IsTrue(size is >= 20 and <= 8192);
                    var frame = new byte[size];
                    header.CopyTo(frame, 0);
                    await _reader.ReadExactlyAsync(frame.AsMemory(16), _timeout.Token);
                    var type = (N3MessageType)BinaryPrimitives.ReadInt32BigEndian(frame.AsSpan(16));
                    if (type is not (N3MessageType.CharacterAction or N3MessageType.CastNanoSpell or N3MessageType.ChatText))
                        continue;
                    MessageBody body = _codec.Deserialize(frame)!.Body;
                    if (body is ChatTextMessage { Text: End })
                        return result;
                    result.Add(body);
                }
                throw new AssertFailedException("Missing batch delimiter.");
            }

            public async ValueTask DisposeAsync()
            {
                _session.UnbindPlayer();
                _session.Close();
                _timeout.Cancel();
                try
                {
                    await _connection.WaitAsync(TimeSpan.FromSeconds(5));
                }
                finally
                {
                    _reader.Dispose();
                    _client.Dispose();
                    _timeout.Dispose();
                }
            }
        }
    }
}
