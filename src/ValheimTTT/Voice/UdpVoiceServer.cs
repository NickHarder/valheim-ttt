using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using ValheimTTT.Core;

namespace ValheimTTT.Voice
{
    public sealed class UdpVoiceServer : IDisposable
    {
        public const int HeaderSize = 21;
        public const int HelloAckSize = 12;
        public const byte MagicByte0 = 0x54;
        public const byte MagicByte1 = 0x54;
        public const byte PacketTypeHello = 0x01;
        public const byte PacketTypeVoice = 0x02;
        public const byte PacketTypeHelloAck = 0x03;
        public const byte FlagEndOfTransmission = 0x01;
        public const byte FlagSpatial3D = 0x02;
        private const int MaxPacketBytes = 1024;
        private const int SioUdpConnReset = -1744830452; // 0x9800000C
        private static readonly long SequenceResetTimeoutTicks = TimeSpan.FromSeconds(2.0).Ticks;
        private static readonly long StaleNatTimeoutTicks = TimeSpan.FromSeconds(30.0).Ticks;

        private sealed class VoiceClientRecord
        {
            public ulong SteamId;
            public ulong SessionToken;
            public uint SpeakerId;
            public bool IsAlive;
            public TttRole Role;
            public float X;
            public float Y;
            public float Z;
            public IPEndPoint? EndPoint;
            public long LastSeenTicks;
            public uint LastVoiceSequence;
            public bool HasVoiceSequence;
            public long LastVoicePacketTicks;
            public long WindowStartTicks;
            public int WindowPacketCount;
        }

        private readonly ConcurrentDictionary<ulong, VoiceClientRecord> _clientsBySteamId = new ConcurrentDictionary<ulong, VoiceClientRecord>();
        private readonly ConcurrentDictionary<uint, VoiceClientRecord> _clientsBySpeakerId = new ConcurrentDictionary<uint, VoiceClientRecord>();
        private readonly object _lifecycleLock = new object();
        private readonly object _snapshotLock = new object();
        private readonly byte[][] _relayScratch = CreateRelayScratch();
        private readonly bool[] _relayPrepared = new bool[6];
        private readonly byte[] _helloAckScratch = new byte[HelloAckSize];

        private volatile VoiceClientRecord[] _clientSnapshot = Array.Empty<VoiceClientRecord>();
        private UdpClient? _udp;
        private CancellationTokenSource? _cts;
        private Task? _receiveTask;
        private int _roundPhase = (int)RoundPhase.Wait;

        public bool IsRunning { get; private set; }
        public int ActivePort { get; private set; }
        public int BoundPort { get; private set; }
        public float ProximityMaxMeters { get; set; } = TttConstants.VoiceProximityMeters;
        public bool TraitorRadioEnabled { get; set; } = true;
        public bool PrepAllTalkEnabled { get; set; } = false;
        public int MaxPacketsPerSecond { get; set; } = 80;

        private static byte[][] CreateRelayScratch()
        {
            var buffers = new byte[6][];
            for (int i = 0; i < buffers.Length; i++)
            {
                buffers[i] = new byte[MaxPacketBytes];
            }
            return buffers;
        }

        public bool Start(int port = 2458)
        {
            lock (_lifecycleLock)
            {
                if (IsRunning)
                {
                    return true;
                }

                CancellationTokenSource cts = new CancellationTokenSource();
                UdpClient? udp = null;
                try
                {
                    udp = new UdpClient(port);
                }
                catch (Exception ex)
                {
                    try { cts.Dispose(); } catch { /* ignore */ }
                    try { udp?.Dispose(); } catch { /* ignore */ }
                    _cts = null;
                    _udp = null;
                    ActivePort = 0;
                    BoundPort = 0;
                    IsRunning = false;
                    LogWarning($"[ValheimTTT] Failed to bind UDP voice server on port {port}: {ex.Message}");
                    return false;
                }

                _cts = cts;
                _udp = udp;

                try
                {
                    // Suppress Windows SIO_UDP_CONNRESET so ICMP Port Unreachable from closed
                    // client sockets never faults ReceiveAsync() on dedicated Windows servers.
                    _udp.Client.IOControl((IOControlCode)SioUdpConnReset, new byte[] { 0 }, null);
                }
                catch
                {
                    // Harmless no-op on macOS/Linux.
                }

                int boundPort = ((IPEndPoint)_udp.Client.LocalEndPoint).Port;
                ActivePort = boundPort;
                BoundPort = boundPort;
                IsRunning = true;
                _receiveTask = Task.Run(() => ReceiveLoopAsync(_udp, _cts.Token));
                return true;
            }
        }

        public void Stop()
        {
            UdpClient? udpToClose;
            CancellationTokenSource? ctsToCancel;
            Task? taskToWait;

            lock (_lifecycleLock)
            {
                if (!IsRunning)
                {
                    BoundPort = 0;
                    ActivePort = 0;
                    return;
                }

                IsRunning = false;
                ctsToCancel = _cts;
                udpToClose = _udp;
                taskToWait = _receiveTask;
                _cts = null;
                _udp = null;
                _receiveTask = null;
                ActivePort = 0;
                BoundPort = 0;
            }

            try { ctsToCancel?.Cancel(); } catch { /* ignore */ }
            try { udpToClose?.Close(); } catch { /* ignore */ }
            try { udpToClose?.Dispose(); } catch { /* ignore */ }
            try { taskToWait?.Wait(500); } catch { /* ignore */ }
            try { ctsToCancel?.Dispose(); } catch { /* ignore */ }

            _clientsBySteamId.Clear();
            _clientsBySpeakerId.Clear();
            lock (_snapshotLock)
            {
                _clientSnapshot = Array.Empty<VoiceClientRecord>();
            }
        }

        public void SetRoundPhase(RoundPhase phase)
        {
            Volatile.Write(ref _roundPhase, (int)phase);
        }

        public void UpdateClientState(
            ulong steamId,
            ulong sessionToken,
            uint speakerId,
            bool isAlive,
            TttRole role,
            float x,
            float y,
            float z)
        {
            if (steamId == 0UL || speakerId == 0U || sessionToken == 0UL)
            {
                return;
            }

            bool added = false;
            if (!_clientsBySteamId.TryGetValue(steamId, out VoiceClientRecord? entry) || entry == null)
            {
                var candidate = new VoiceClientRecord
                {
                    SteamId = steamId,
                    LastSeenTicks = DateTime.UtcNow.Ticks
                };

                if (_clientsBySteamId.TryAdd(steamId, candidate))
                {
                    entry = candidate;
                    added = true;
                }
                else if (!_clientsBySteamId.TryGetValue(steamId, out entry) || entry == null)
                {
                    return;
                }
            }

            lock (entry)
            {
                if (entry.SpeakerId != speakerId)
                {
                    if (entry.SpeakerId != 0U)
                    {
                        _clientsBySpeakerId.TryRemove(entry.SpeakerId, out _);
                    }
                    entry.SpeakerId = speakerId;
                    _clientsBySpeakerId[speakerId] = entry;
                }
                else
                {
                    _clientsBySpeakerId[speakerId] = entry;
                }

                if (entry.SessionToken != sessionToken)
                {
                    entry.SessionToken = sessionToken;
                    entry.EndPoint = null;
                    entry.HasVoiceSequence = false;
                    entry.LastVoiceSequence = 0U;
                    entry.LastVoicePacketTicks = 0L;
                    entry.WindowStartTicks = 0L;
                    entry.WindowPacketCount = 0;
                    entry.LastSeenTicks = DateTime.UtcNow.Ticks;
                }
                else if (entry.LastSeenTicks == 0L)
                {
                    entry.LastSeenTicks = DateTime.UtcNow.Ticks;
                }

                entry.IsAlive = isAlive;
                entry.Role = role;
                entry.X = x;
                entry.Y = y;
                entry.Z = z;
            }

            if (added)
            {
                RebuildClientSnapshot();
            }
        }

        public void RemoveClient(ulong steamId)
        {
            if (_clientsBySteamId.TryRemove(steamId, out VoiceClientRecord? removed) && removed != null)
            {
                uint speakerId;
                lock (removed)
                {
                    speakerId = removed.SpeakerId;
                    removed.SessionToken = 0UL;
                    removed.EndPoint = null;
                }

                if (speakerId != 0U)
                {
                    _clientsBySpeakerId.TryRemove(speakerId, out _);
                }

                RebuildClientSnapshot();
            }
        }

        private void RebuildClientSnapshot()
        {
            lock (_snapshotLock)
            {
                ICollection<VoiceClientRecord> values = _clientsBySteamId.Values;
                if (values.Count == 0)
                {
                    _clientSnapshot = Array.Empty<VoiceClientRecord>();
                    return;
                }

                var snapshot = new VoiceClientRecord[values.Count];
                int idx = 0;
                foreach (VoiceClientRecord rec in values)
                {
                    if (idx < snapshot.Length)
                    {
                        snapshot[idx++] = rec;
                    }
                }

                if (idx != snapshot.Length)
                {
                    Array.Resize(ref snapshot, idx);
                }

                _clientSnapshot = snapshot;
            }
        }

        private static void LogWarning(string message)
        {
            try
            {
                UnityEngine.Debug.LogWarning(message);
            }
            catch
            {
                // Safe outside Unity runtime (e.g. headless xUnit tests).
            }
        }

        private async Task ReceiveLoopAsync(UdpClient udp, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                UdpReceiveResult result;
                try
                {
                    result = await udp.ReceiveAsync().ConfigureAwait(false);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    if (ct.IsCancellationRequested)
                    {
                        break;
                    }
                    continue;
                }
                catch
                {
                    if (ct.IsCancellationRequested)
                    {
                        break;
                    }
                    continue;
                }

                try
                {
                    ProcessIncomingDatagram(udp, result.Buffer, result.RemoteEndPoint);
                }
                catch
                {
                    // Never allow a malformed packet to crash the server voice relay.
                }
            }
        }

        private void ProcessIncomingDatagram(UdpClient udp, byte[] data, IPEndPoint remoteEndPoint)
        {
            HandlePacketCore(data, remoteEndPoint, DateTime.UtcNow.Ticks, udp, testTargets: null);
        }

        internal bool EvaluateIncomingPacketForTest(
            byte[] data,
            IPEndPoint remoteEndPoint,
            long nowTicks,
            out List<IPEndPoint> relayTargets)
        {
            var targets = new List<IPEndPoint>();
            bool accepted = HandlePacketCore(data, remoteEndPoint, nowTicks, udp: null, testTargets: targets);
            relayTargets = targets;
            return accepted;
        }

        internal IPEndPoint? GetClientEndPointForTest(ulong steamId)
        {
            if (!_clientsBySteamId.TryGetValue(steamId, out VoiceClientRecord? entry) || entry == null)
            {
                return null;
            }

            lock (entry)
            {
                return entry.EndPoint;
            }
        }

        private bool HandlePacketCore(
            byte[] data,
            IPEndPoint remoteEndPoint,
            long nowTicks,
            UdpClient? udp,
            List<IPEndPoint>? testTargets)
        {
            if (data == null || data.Length < HeaderSize || data.Length > MaxPacketBytes || remoteEndPoint == null)
            {
                return false;
            }

            if (data[0] != MagicByte0 || data[1] != MagicByte1)
            {
                return false;
            }

            byte packetType = data[2];
            if (packetType != PacketTypeHello && packetType != PacketTypeVoice)
            {
                return false;
            }

            byte channelByte = data[3];
            if (channelByte > (byte)VoiceChannel.Spectator)
            {
                return false;
            }

            ulong sessionToken = ReadUInt64LE(data, 4);
            uint speakerId = ReadUInt32LE(data, 12);
            uint sequence = ReadUInt32LE(data, 16);
            byte incomingFlags = data[20];

            if (sessionToken == 0UL || speakerId == 0U)
            {
                return false;
            }

            if (!_clientsBySpeakerId.TryGetValue(speakerId, out VoiceClientRecord? speaker) || speaker == null)
            {
                return false;
            }

            bool speakerAlive = false;
            TttRole speakerRole = TttRole.None;
            float sx = 0f, sy = 0f, sz = 0f;
            ulong speakerSteamId = 0UL;
            bool isHelloPacket = false;

            lock (speaker)
            {
                if (speaker.SessionToken != sessionToken)
                {
                    return false;
                }

                // Per-speaker 1-second sliding window rate limit.
                int maxPps = MaxPacketsPerSecond;
                if (maxPps > 0)
                {
                    if (speaker.WindowStartTicks == 0L || (nowTicks - speaker.WindowStartTicks) >= TimeSpan.TicksPerSecond)
                    {
                        speaker.WindowStartTicks = nowTicks;
                        speaker.WindowPacketCount = 1;
                    }
                    else
                    {
                        if (speaker.WindowPacketCount >= maxPps)
                        {
                            return false;
                        }
                        speaker.WindowPacketCount++;
                    }
                }

                if (packetType == PacketTypeHello)
                {
                    speaker.EndPoint = remoteEndPoint;
                    speaker.LastSeenTicks = nowTicks;
                    isHelloPacket = true;
                }
                else
                {
                    if (data.Length <= HeaderSize)
                    {
                        return false;
                    }

                    // Sequence replay protection & endpoint hijack defense:
                    // Reject stale/duplicate voice sequence numbers (allowing wraparound and >2s reconnect reset)
                    // and only update speaker.EndPoint when the sequence strictly advances.
                    if (speaker.HasVoiceSequence)
                    {
                        bool silenceReset = (nowTicks - speaker.LastVoicePacketTicks) > SequenceResetTimeoutTicks;
                        int seqDelta = unchecked((int)(sequence - speaker.LastVoiceSequence));
                        if (!silenceReset && seqDelta <= 0)
                        {
                            return false;
                        }
                    }

                    speaker.HasVoiceSequence = true;
                    speaker.LastVoiceSequence = sequence;
                    speaker.LastVoicePacketTicks = nowTicks;
                    speaker.EndPoint = remoteEndPoint;
                    speaker.LastSeenTicks = nowTicks;

                    speakerSteamId = speaker.SteamId;
                    speakerAlive = speaker.IsAlive;
                    speakerRole = speaker.Role;
                    sx = speaker.X;
                    sy = speaker.Y;
                    sz = speaker.Z;
                }
            }

            if (isHelloPacket)
            {
                SendHelloAck(udp, remoteEndPoint, speakerId, sequence);
                return true;
            }

            bool traitorRadioEnabled = TraitorRadioEnabled;
            bool prepAllTalkEnabled = PrepAllTalkEnabled;

            var requestedChannel = (VoiceChannel)channelByte;
            // Enforce Traitor / Infected radio strictly (blocks Glitch, Jester, Phantom, Innocent, Detective, Hunter).
            if (requestedChannel == VoiceChannel.TraitorRadio &&
                (!traitorRadioEnabled || !VoiceRouter.CanUseTraitorChannel(speakerRole)))
            {
                requestedChannel = VoiceChannel.Proximity;
            }
            var phase = (RoundPhase)Volatile.Read(ref _roundPhase);
            float configuredMax = ProximityMaxMeters;
            float maxProximity = !float.IsNaN(configuredMax) && !float.IsInfinity(configuredMax) && configuredMax > 0f
                ? configuredMax
                : TttConstants.VoiceProximityMeters;
            float maxProximitySq = maxProximity * maxProximity;

            // Reuse preallocated per-(channel, spatial) S->C scratch buffers with SessionToken stripped (0).
            Array.Clear(_relayPrepared, 0, _relayPrepared.Length);
            VoiceClientRecord[] snap = _clientSnapshot;
            int payloadLen = data.Length;

            for (int i = 0; i < snap.Length; i++)
            {
                VoiceClientRecord listener = snap[i];
                if (listener.SteamId == speakerSteamId)
                {
                    continue;
                }

                IPEndPoint? listenerEp;
                bool listenerAlive;
                TttRole listenerRole;
                float lx, ly, lz;

                lock (listener)
                {
                    listenerEp = listener.EndPoint;
                    if (listenerEp == null ||
                        listener.SessionToken == 0UL ||
                        (nowTicks - listener.LastSeenTicks) > StaleNatTimeoutTicks)
                    {
                        continue;
                    }

                    listenerAlive = listener.IsAlive;
                    listenerRole = listener.Role;
                    lx = listener.X;
                    ly = listener.Y;
                    lz = listener.Z;
                }

                float dx = sx - lx;
                float dy = sy - ly;
                float dz = sz - lz;
                float distSq = (dx * dx) + (dy * dy) + (dz * dz);

                VoiceRouteResult decision = VoiceRouter.EvaluateRouteFast(
                    phase,
                    speakerAlive,
                    speakerRole,
                    requestedChannel,
                    listenerAlive,
                    listenerRole,
                    distSq,
                    maxProximitySq,
                    traitorRadioEnabled,
                    prepAllTalkEnabled);

                if (!decision.Deliver)
                {
                    continue;
                }

                int cacheIdx = ((int)decision.OutboundChannel * 2) + (decision.IsSpatial3D ? 1 : 0);
                byte[] outBuf = _relayScratch[cacheIdx];
                if (!_relayPrepared[cacheIdx])
                {
                    Buffer.BlockCopy(data, 0, outBuf, 0, payloadLen);
                    outBuf[2] = PacketTypeVoice;
                    outBuf[3] = (byte)decision.OutboundChannel;
                    // Strip SessionToken before relaying to peers.
                    Array.Clear(outBuf, 4, 8);
                    outBuf[20] = (byte)((incomingFlags & FlagEndOfTransmission) | (decision.IsSpatial3D ? FlagSpatial3D : 0));
                    _relayPrepared[cacheIdx] = true;
                }

                if (udp != null)
                {
                    try
                    {
                        udp.Client.SendTo(outBuf, 0, payloadLen, SocketFlags.None, listenerEp);
                    }
                    catch
                    {
                        // Ignore transient per-peer send errors so remaining listeners still receive voice.
                    }
                }
                else
                {
                    testTargets?.Add(listenerEp);
                }
            }

            return true;
        }

        private void SendHelloAck(UdpClient? udp, IPEndPoint remoteEndPoint, uint speakerId, uint sequence)
        {
            if (udp == null || remoteEndPoint == null)
            {
                return;
            }

            _helloAckScratch[0] = MagicByte0;
            _helloAckScratch[1] = MagicByte1;
            _helloAckScratch[2] = PacketTypeHelloAck;
            _helloAckScratch[3] = 0;
            WriteUInt32LE(_helloAckScratch, 4, speakerId);
            WriteUInt32LE(_helloAckScratch, 8, sequence);

            try
            {
                udp.Client.SendTo(_helloAckScratch, 0, HelloAckSize, SocketFlags.None, remoteEndPoint);
            }
            catch
            {
                // Ignore transient per-peer send errors.
            }
        }

        internal static uint ReadUInt32LE(byte[] buf, int offset)
        {
            return (uint)(buf[offset]
                | (buf[offset + 1] << 8)
                | (buf[offset + 2] << 16)
                | (buf[offset + 3] << 24));
        }

        internal static ulong ReadUInt64LE(byte[] buf, int offset)
        {
            uint lo = ReadUInt32LE(buf, offset);
            uint hi = ReadUInt32LE(buf, offset + 4);
            return lo | ((ulong)hi << 32);
        }

        internal static void WriteUInt32LE(byte[] buf, int offset, uint value)
        {
            buf[offset] = (byte)(value & 0xFF);
            buf[offset + 1] = (byte)((value >> 8) & 0xFF);
            buf[offset + 2] = (byte)((value >> 16) & 0xFF);
            buf[offset + 3] = (byte)((value >> 24) & 0xFF);
        }

        internal static void WriteUInt64LE(byte[] buf, int offset, ulong value)
        {
            WriteUInt32LE(buf, offset, (uint)(value & 0xFFFFFFFFUL));
            WriteUInt32LE(buf, offset + 4, (uint)(value >> 32));
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
