namespace ZoneEngine_New.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.IO.Compression;
    using System.Net;
    using System.Net.Sockets;
    using System.Reflection;
    using System.Runtime.CompilerServices;
    using System.Threading;
    using System.Threading.Tasks;

    using Microsoft.VisualStudio.TestTools.UnitTesting;

    using ZoneEngine_New.Core.Logging;
    using ZoneEngine_New.Core.MessageHandlers;
    using ZoneEngine_New.Core.Network;

    [TestClass]
    public sealed class ZoneCompressedSequenceTests
    {
        [TestMethod]
        public void CompressedWritesKeepOneStreamAndNeverEmitZeroAtRollover()
        {
            using var primary = new SessionStream();
            using var separate = new SessionStream();
            Assert.IsFalse(primary.Session.IsClosed);
            primary.SetNextSequence(65533);

            for (int index = 0; index < 6; index++)
            {
                primary.Write(0x12340000 + index);
                separate.Write(0x43210000 + index);
            }

            primary.AssertFrames(0x12340000, 65533, 65534, 65535, 1, 2, 3);
            separate.AssertFrames(0x43210000, 1, 2, 3, 4, 5, 6);
            Assert.IsFalse(primary.Session.IsClosed);
            Assert.IsFalse(separate.Session.IsClosed);
        }

        [TestMethod]
        public void CompressedSequenceUsesUnsignedNetworkOrder()
        {
            using var peer = new SessionStream();
            peer.SetNextSequence(32766);
            peer.Write(0x12340000);
            peer.Write(0x12340001);
            peer.Write(0x12340002);
            peer.Write(0x12340003);
            peer.AssertFrames(0x12340000, 32766, 32767, 32768, 32769);
        }

        [TestMethod]
        public void ReplacementSessionStartsAtOneAfterClosingPreviousSession()
        {
            using var old = new SessionStream();
            old.Write(0x12340000);
            old.Write(0x12340001);
            old.AssertFrames(0x12340000, 1, 2);
            old.Session.Close();
            Assert.AreEqual(SessionState.Closed, old.Session.State);

            using var replacement = new SessionStream();
            replacement.Write(0x43210000);
            replacement.AssertFrames(0x43210000, 1);
            Assert.IsFalse(replacement.Session.IsClosed);
        }

        [TestMethod]
        public async Task ConnectedSessionNegotiatesCompressionAndClosesAfterPeerEof()
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var endpoint = (IPEndPoint)listener.LocalEndpoint;
            using var client = new TcpClient(AddressFamily.InterNetwork);
            await client.ConnectAsync(endpoint.Address, endpoint.Port, deadline.Token);
            using Socket server = await listener.AcceptSocketAsync(deadline.Token);
            var dispatcher = (ZoneMessageDispatcher)RuntimeHelpers.GetUninitializedObject(typeof(ZoneMessageDispatcher));
            await using var session = new ZoneSession(Guid.NewGuid(), server, new ZoneMessageCodec(), dispatcher, new StubLogger());
            Task connection = session.RunAsync(deadline.Token);
            try
            {
                session.SendInitiateCompression();
                session.Send(Frame(0x12340000));
                session.Send(Frame(0x12340001));
                using NetworkStream network = client.GetStream();
                var control = new byte[16];
                await network.ReadExactlyAsync(control, deadline.Token);
                CollectionAssert.AreEqual(new byte[] { 0xdf, 0xdf, 0x7f, 0, 0, 1, 0, 16, 1, 0, 0, 0, 0, 0, 0, 0 }, control);

                using var inflater = new ZLibStream(network, CompressionMode.Decompress, leaveOpen: true);
                await AssertNetworkFrame(inflater, 0x12340000, 1, deadline.Token);
                await AssertNetworkFrame(inflater, 0x12340001, 2, deadline.Token);

                // Move only the server's session counter, then keep reading the same compressed stream.
                SessionStream.SetNextSequence(session, 65533);
                ushort[] boundary = [65533, 65534, 65535, 1, 2, 3];
                for (int index = 0; index < boundary.Length; index++)
                    session.Send(Frame(0x43210000 + index));
                for (int index = 0; index < boundary.Length; index++)
                    await AssertNetworkFrame(inflater, 0x43210000 + index, boundary[index], deadline.Token);

                Assert.IsFalse(session.IsClosed);
                client.Client.Shutdown(SocketShutdown.Send);
                await connection.WaitAsync(deadline.Token);
                Assert.AreEqual(SessionState.Closed, session.State);
            }
            finally
            {
                session.Close();
                await connection.WaitAsync(TimeSpan.FromSeconds(2));
            }
        }

        private static async Task AssertNetworkFrame(Stream input, int marker, ushort sequence, CancellationToken deadline)
        {
            byte[] expected = Frame(marker);
            var received = new byte[expected.Length];
            BinaryPrimitives.WriteUInt16BigEndian(expected, sequence);
            await input.ReadExactlyAsync(received, deadline);
            CollectionAssert.AreEqual(expected, received);
        }

        private static byte[] Frame(int marker)
        {
            byte[] bytes = new byte[20];
            bytes[2] = 0;
            bytes[3] = 1;
            bytes[5] = 1;
            bytes[7] = 20;
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), marker);
            return bytes;
        }

        // Uses ZoneSession's actual compression setup and writer. The socket is never connected.
        // Replace only the output sink so every frame can be verified after inflating independently.
        private sealed class SessionStream : IDisposable
        {
            private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            private static readonly MethodInfo EnableCompression =
                typeof(ZoneSession).GetMethod("EnableOutboundCompression", PrivateInstance)!;
            private static readonly MethodInfo WriteCompressed =
                typeof(ZoneSession).GetMethod("WriteCompressed", PrivateInstance)!;
            private static readonly FieldInfo Compressor =
                typeof(ZoneSession).GetField("_zStream", PrivateInstance)!;
            private static readonly FieldInfo WriterLock =
                typeof(ZoneSession).GetField("_compressSync", PrivateInstance)!;
            private static readonly FieldInfo Sequence =
                typeof(ZoneSession).GetField("_packetNumber", PrivateInstance)!;

            private readonly Socket _socket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            private readonly MemoryStream _sink = new();
            private readonly ZLibStream _compressor;

            public SessionStream()
            {
                var dispatcher = (ZoneMessageDispatcher)RuntimeHelpers.GetUninitializedObject(typeof(ZoneMessageDispatcher));
                Session = new ZoneSession(Guid.NewGuid(), _socket, new ZoneMessageCodec(), dispatcher, new StubLogger());
                EnableCompression.Invoke(Session, null);
                _compressor = new ZLibStream(_sink, CompressionLevel.Fastest, leaveOpen: true);
                var socketCompressor = (ZLibStream)Compressor.GetValue(Session)!;
                Compressor.SetValue(Session, _compressor);
                socketCompressor.Dispose();
            }

            public ZoneSession Session { get; }

            public void SetNextSequence(ushort value) => SetNextSequence(Session, value);

            public static void SetNextSequence(ZoneSession session, ushort value)
            {
                // Support measuring the original signed field and the corrected field with the same assertions.
                object next = Sequence.FieldType == typeof(short) ? (object)unchecked((short)value) : value;
                lock (WriterLock.GetValue(session)!)
                {
                    Sequence.SetValue(session, next);
                }
            }

            public void Write(int marker)
            {
                WriteCompressed.Invoke(Session, new object[] { Frame(marker) });
            }

            public void AssertFrames(int firstMarker, params ushort[] expectedSequences)
            {
                _compressor.Dispose();
                _sink.Position = 0;
                using var inflater = new ZLibStream(_sink, CompressionMode.Decompress, leaveOpen: true);
                for (int index = 0; index < expectedSequences.Length; index++)
                {
                    byte[] expected = Frame(firstMarker + index);
                    byte[] actual = new byte[expected.Length];
                    inflater.ReadExactly(actual);
                    ushort actualSequence = BinaryPrimitives.ReadUInt16BigEndian(actual);
                    Assert.AreEqual(expectedSequences[index], actualSequence, $"Frame {index + 1} sequence");
                    BinaryPrimitives.WriteUInt16BigEndian(expected, expectedSequences[index]);
                    CollectionAssert.AreEqual(expected, actual, $"Frame {index + 1} bytes");
                }

                Assert.AreEqual(-1, inflater.ReadByte(), "Unexpected bytes after the last frame");
            }


            public void Dispose()
            {
                Session.Close();
                _compressor.Dispose();
                _sink.Dispose();
                _socket.Dispose();
            }
        }
    }
}
