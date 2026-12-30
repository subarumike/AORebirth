using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Serialization;

/// <summary>TCP framing only; all application messages use the repository AOtomation serializer.</summary>
sealed class ConnectedWireClient : IDisposable
{
    readonly TcpClient client = new();
    readonly MessageSerializer serializer = new();
    readonly ConnectedFullCharacterDecoder fullCharacter = new();
    // AOtomation's serializer resolves and caches new message types in a mutable dictionary.
    readonly object serializationGate = new();
    readonly NetworkStream network;
    readonly bool paddedLoginFrames;
    Stream input;
    BlockingCollection<MessageBody>? incoming;
    CancellationTokenSource? readerStop;
    Task? reader;
    Exception? readerFailure;
    bool disposed;
    public List<MessageBody> Received { get; } = [];
    public List<byte[]> Packets { get; } = [];
    public byte[] LastMissionRollRequest { get; private set; } = [];
    public bool ObserveDespawns { get; set; }
    public bool ObserveCorpsePrefixes { get; set; }
    public ConnectedFullCharacterRaid? ExpectedFullCharacterRaid { get; set; }
    public void ReceiveWhileMoving()
    {
        if (incoming != null) throw new InvalidOperationException("The wire reader is already active.");
        var queue = new BlockingCollection<MessageBody>(1024);
        var stop = new CancellationTokenSource();
        incoming = queue;
        readerStop = stop;
        network.ReadTimeout = Timeout.Infinite;
        reader = Task.Factory.StartNew(() =>
        {
            try
            {
                while (!stop.IsCancellationRequested)
                    if (Read() is { } message) queue.Add(message, stop.Token);
            }
            catch (Exception exception) { readerFailure = exception; }
            finally { queue.CompleteAdding(); }
        }, TaskCreationOptions.LongRunning);
    }

    public IEnumerable<MessageBody> ObserveFor(TimeSpan duration)
    {
        if (incoming == null) throw new InvalidOperationException("Start the wire reader before observing packets.");
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            TimeSpan remaining = duration - elapsed.Elapsed;
            if (remaining <= TimeSpan.Zero) yield break;
            if (!incoming.TryTake(out MessageBody? message, remaining))
            {
                if (incoming.IsCompleted && readerFailure != null)
                    throw new FixtureFailure("connected-wire-closed-" + readerFailure.GetType().Name + ": " + readerFailure.Message);
                yield break;
            }
            Received.Add(message);
            yield return message;
        }
    }

    public ConnectedWireClient(int port, bool paddedLoginFrames = false)
    {
        this.paddedLoginFrames = paddedLoginFrames;
        client.ReceiveTimeout = 15000; client.SendTimeout = 15000; client.NoDelay = true;
        client.Connect(IPAddress.Loopback, port);
        input = network = client.GetStream();
    }
    public void Send(MessageBody body, int characterId = 0, int? headerSender = null, int? headerReceiver = null)
    {
        using var stream = new MemoryStream();
        lock (serializationGate)
            serializer.Serialize(stream, new Message { Header = new Header {
                MessageId = 0xdfdf, PacketType = body.PacketType, Unknown = 1,
                Sender = headerSender ?? (body is SmokeLounge.AOtomation.Messaging.Messages.SystemMessages.ZoneLoginMessage zone ? zone.CharacterId : characterId),
                Receiver = headerReceiver ?? (body is SmokeLounge.AOtomation.Messaging.Messages.SystemMessages.ZoneLoginMessage ? 2 : 0) }, Body = body });
        byte[] bytes = stream.ToArray();
        if (bytes.Length < 16) throw new FixtureFailure("connected-message-not-serialized");
        // ZoneSession.TryPopPacket consumes four-byte-aligned plaintext frames.
        if (!paddedLoginFrames && bytes.Length % 4 != 0)
            Array.Resize(ref bytes, bytes.Length + 4 - bytes.Length % 4);
        if (body is SmokeLounge.AOtomation.Messaging.Messages.N3Messages.QuestAlternativeMessage)
            LastMissionRollRequest = bytes;
        network.Write(bytes); network.Flush();
        Console.WriteLine("WIRE_SENT=" + body.GetType().Name);
    }
    public T Wait<T>(Func<T, bool>? matches = null, TimeSpan? timeout = null, bool trace = true) where T : MessageBody
    {
        if (incoming != null)
        {
            foreach (MessageBody body in ObserveFor(timeout ?? TimeSpan.FromSeconds(30)))
            {
                if (trace) Console.WriteLine("WIRE_RECEIVED=" + body.GetType().Name);
                if (body is T result && (matches == null || matches(result))) return result;
            }
            throw new FixtureFailure("connected-packet-timeout-" + typeof(T).Name);
        }

        var deadline = Stopwatch.StartNew();
        TimeSpan wait = timeout ?? TimeSpan.FromSeconds(30);
        int previousReadTimeout = timeout.HasValue ? network.ReadTimeout : 0;
        try
        {
            while (deadline.Elapsed < wait)
            {
                if (timeout.HasValue)
                    network.ReadTimeout = Math.Max(1, (int)Math.Ceiling((wait - deadline.Elapsed).TotalMilliseconds));
                MessageBody? body;
                try { body = Read(); }
                catch (IOException exception)
                {
                    string reason = exception is EndOfStreamException ? "end-of-stream"
                        : exception.InnerException is SocketException socket ? socket.SocketErrorCode.ToString()
                        : exception.GetType().Name;
                    throw new FixtureFailure("connected-read-failed-waiting-" + typeof(T).Name + "-" + reason);
                }
                if (trace)
                    Console.WriteLine("WIRE_RECEIVED=" + (body?.GetType().Name ?? "transport-or-unmapped"));
                if (body != null) Received.Add(body);
                if (body is T result && (matches == null || matches(result))) return result;
            }
        }
        finally
        {
            if (timeout.HasValue)
                network.ReadTimeout = previousReadTimeout;
        }
        throw new FixtureFailure("connected-packet-timeout-" + typeof(T).Name);
    }
    MessageBody? Read()
    {
        byte[] header = new byte[16]; input.ReadExactly(header);
        int length = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(6, 2));
        if (length < 16 || length > ushort.MaxValue) throw new FixtureFailure("connected-invalid-frame-size");
        byte[] packet = new byte[length]; header.CopyTo(packet, 0);
        input.ReadExactly(packet.AsSpan(16));
        // LoginEngine.Client.Send aligns the transmitted buffer to four bytes
        // without changing Header.Size. ZoneSession does not add this padding.
        if (paddedLoginFrames && length % 4 != 0)
        {
            byte[] padding = new byte[4 - length % 4]; input.ReadExactly(padding);
            if (padding.Any(value => value != 0)) throw new FixtureFailure("connected-invalid-login-padding");
        }
        // Exact negotiation framing from ZoneSession.InitiateCompressionPacket.
        if (header[2] == 0x7f && header[3] == 0 && length == 16)
        {
            if (!ReferenceEquals(input, network)) throw new FixtureFailure("connected-compression-renegotiated");
            input = new ZLibStream(network, CompressionMode.Decompress, leaveOpen: true);
            return null;
        }
        Packets.Add(packet);
        // ToClientQuit shares this key but its key-only decoder discards the dynel identity.
        // Observe only the full N3 despawn form sent by LocalityVisibility.
        if (ObserveDespawns && packet.Length == 29
            && BinaryPrimitives.ReadInt16BigEndian(header.AsSpan(2, 2)) == (short)PacketType.N3Message
            && BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16, 4)) == (uint)N3MessageType.Despawn)
            return new SmokeLounge.AOtomation.Messaging.Messages.N3Messages.DespawnMessage
            {
                Identity = new Identity { Type = (IdentityType)BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(20, 4)),
                    Instance = BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(24, 4)) },
                Unknown = packet[28]
            };
        if (ObserveCorpsePrefixes && packet.Length >= 20
            && BinaryPrimitives.ReadInt16BigEndian(header.AsSpan(2, 2)) == (short)PacketType.N3Message
            && BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16, 4)) == (uint)N3MessageType.CorpseFullUpdate)
            return ConnectedCorpseObservation.Decode(packet);
        using var stream = new MemoryStream(packet);
        SerializationContext? context = null;
        try
        {
            lock (serializationGate)
            {
                if (packet.Length >= 20
                    && BinaryPrimitives.ReadInt16BigEndian(header.AsSpan(2, 2)) == (short)PacketType.N3Message
                    && BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16, 4)) == (uint)N3MessageType.FullCharacter)
                {
                    var message = fullCharacter.Decode(stream, packet);
                    ExpectedFullCharacterRaid?.Verify(packet, message);
                    return message;
                }
                return serializer.Deserialize(stream, out context)?.Body;
            }
        }
        catch (Exception exception)
        {
            short frameType = BinaryPrimitives.ReadInt16BigEndian(header.AsSpan(2, 2));
            string key = frameType == (short)PacketType.N3Message && packet.Length >= 20
                ? " N3_TYPE=0x" + BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16, 4)).ToString("X8") : "";
            Console.Error.WriteLine("WIRE_DECODE_FAILED FRAME=0x" + ((ushort)frameType).ToString("X4") + key
                + " LENGTH=" + packet.Length + " OFFSET=" + stream.Position + " ERROR=" + exception.GetType().Name);
            // Only N3 messages carry gameplay data. Never print authentication payloads or diagnostic values.
            if (frameType == (short)PacketType.N3Message)
            {
                Exception? error = exception;
                for (int depth = 0; error != null && depth < 8; depth++, error = error.InnerException)
                {
                    string firstLine = error.Message.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                    Console.Error.WriteLine("WIRE_DECODE_EXCEPTION TYPE=" + error.GetType().Name + " MESSAGE="
                        + firstLine[..Math.Min(firstLine.Length, 512)]);
                }
                DiagnosticInfo? field = context?.DiagnosticInfos.LastOrDefault();
                for (int depth = 0; field != null && depth < 16; depth++)
                {
                    var property = field.PropertyMetaData?.Property;
                    Console.Error.WriteLine("WIRE_DECODE_FIELD NAME=" + (property == null ? "<body>" : property.DeclaringType?.Name + "." + property.Name)
                        + " OFFSET=" + field.Offset + " LENGTH=" + field.Length);
                    field = field.DiagnosticInfos.LastOrDefault();
                }
            }
            throw;
        }
    }
    public bool AdmissionRejected(int characterId)
    {
        if (incoming != null) throw new InvalidOperationException("Admission must be checked before starting the gameplay reader.");
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(30))
        {
            MessageBody? body;
            try { body = Read(); }
            catch (EndOfStreamException) { return true; }
            if (body != null) Received.Add(body);
            if (body is SmokeLounge.AOtomation.Messaging.Messages.N3Messages.FullCharacterMessage full
                && full.Identity.Instance == characterId) return false;
        }
        throw new FixtureFailure("connected-negative-admission-inconclusive");
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        readerStop?.Cancel();
        client.Dispose();
        if (reader != null)
        {
            if (!reader.Wait(TimeSpan.FromSeconds(2)))
                throw new FixtureFailure("connected-wire-reader-did-not-stop");
            incoming!.Dispose();
            readerStop!.Dispose();
        }
        if (!ReferenceEquals(input, network)) input.Dispose();
    }
}

/// <summary>Observed corpse identity and position, without interpreting the variable animation tail.</summary>
sealed class ConnectedCorpseObservation : N3Message
{
    public int PlayfieldId { get; private init; }
    public Identity DeadNpc { get; private init; }
    public Vector3 Position { get; private init; }
    public string Name { get; private init; } = "";

    public static ConnectedCorpseObservation Decode(ReadOnlySpan<byte> frame)
    {
        // Keep the fixed prefix checked by decode_npc_lifecycle_capture.py. The X3F1 stat
        // array and length-prefixed, NUL-terminated name precede the unsupported tail.
        const int statCountOffset = 87;
        const int statOffset = statCountOffset + sizeof(int);
        const int statWidth = sizeof(int) * 2;
        if (frame.Length < statOffset + sizeof(int) + 1)
            throw new FixtureFailure("connected-corpse-prefix-truncated");
        int encodedCount = BinaryPrimitives.ReadInt32BigEndian(frame[statCountOffset..]);
        if (encodedCount < 0x3F1 || encodedCount % 0x3F1 != 0)
            throw new FixtureFailure("connected-corpse-invalid-stat-count");
        int count = encodedCount / 0x3F1 - 1;
        if (count > (frame.Length - statOffset - sizeof(int) - 1) / statWidth)
            throw new FixtureFailure("connected-corpse-truncated-stats");
        int nameLengthOffset = statOffset + count * statWidth;
        int nameLength = BinaryPrimitives.ReadInt32BigEndian(frame[nameLengthOffset..]);
        int nameOffset = nameLengthOffset + sizeof(int);
        if (nameLength < 2 || nameLength > frame.Length - nameOffset || frame[nameOffset + nameLength - 1] != 0)
            throw new FixtureFailure("connected-corpse-invalid-name");

        var corpse = new Identity { Type = (IdentityType)BinaryPrimitives.ReadInt32BigEndian(frame[20..]),
            Instance = BinaryPrimitives.ReadInt32BigEndian(frame[24..]) };
        if (corpse.Type != IdentityType.Corpse || corpse.Instance <= 0)
            throw new FixtureFailure("connected-corpse-invalid-identity");
        var deadNpc = new Identity();
        for (int i = 0; i < count; i++)
        {
            int offset = statOffset + i * statWidth;
            var stat = (CharacterStat)BinaryPrimitives.ReadInt32BigEndian(frame[offset..]);
            int value = BinaryPrimitives.ReadInt32BigEndian(frame[(offset + sizeof(int))..]);
            if (stat == CharacterStat.CorpseType)
                deadNpc.Type = (IdentityType)value;
            if (stat == CharacterStat.CorpseInstance)
                deadNpc.Instance = value;
        }

        return new ConnectedCorpseObservation
        {
            N3MessageType = N3MessageType.CorpseFullUpdate,
            Identity = corpse,
            DeadNpc = deadNpc,
            Position = new Vector3(BinaryPrimitives.ReadSingleBigEndian(frame[45..]),
                BinaryPrimitives.ReadSingleBigEndian(frame[49..]), BinaryPrimitives.ReadSingleBigEndian(frame[53..])),
            PlayfieldId = BinaryPrimitives.ReadInt32BigEndian(frame[73..]),
            Name = Encoding.ASCII.GetString(frame.Slice(nameOffset, nameLength - 1))
        };
    }
}
