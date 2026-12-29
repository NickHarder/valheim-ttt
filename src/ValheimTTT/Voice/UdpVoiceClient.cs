using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using ValheimTTT.Core;

namespace ValheimTTT.Voice
{
    public sealed class UdpVoiceClient : IDisposable
    {
        private const int KeepaliveIntervalMs = 5000;
        private const int MaxIncomingQueueSize = 64;
        private const int MaxPacketBytes = 1024;
        private const int MaxPooledRxBuffers = 64;
        private static readonly long IdleProxyTimeoutTicks = TimeSpan.FromSeconds(60).Ticks;
        private static readonly long ProxyCleanupIntervalTicks = TimeSpan.FromSeconds(5).Ticks;
        private static readonly long HelloAckReachableWindowTicks = TimeSpan.FromSeconds(15).Ticks;
        private static readonly long HelloAttemptGraceTicks = TimeSpan.FromSeconds(3).Ticks;
        private static readonly long HandshakeTimeoutTicks = TimeSpan.FromSeconds(5).Ticks;
        private static readonly Action<Task<int>> ObserveFaultedSend = t => _ = t.Exception;

        private readonly struct IncomingVoiceFrame
        {
            public readonly uint SpeakerId;
            public readonly uint Sequence;
            public readonly VoiceChannel Channel;
            public readonly byte Flags;
            public readonly byte[] Payload;
            public readonly int PayloadLength;

            public IncomingVoiceFrame(uint speakerId, uint sequence, VoiceChannel channel, byte flags, byte[] payload, int payloadLength)
            {
                SpeakerId = speakerId;
                Sequence = sequence;
                Channel = channel;
                Flags = flags;
                Payload = payload;
                PayloadLength = payloadLength;
            }
        }

        private sealed class VoiceMainThreadDriver : MonoBehaviour
        {
            public UdpVoiceClient? Owner;

            private void Update()
            {
                Owner?.DispatchPendingFrames();
            }
        }

        private readonly ConcurrentQueue<IncomingVoiceFrame> _incomingQueue = new ConcurrentQueue<IncomingVoiceFrame>();
        private readonly ConcurrentBag<byte[]> _rxBufferPool = new ConcurrentBag<byte[]>();
        private readonly Dictionary<uint, SpatialSpeakerProxy> _proxies = new Dictionary<uint, SpatialSpeakerProxy>();
        private readonly Dictionary<uint, Vector3> _lastKnownPositions = new Dictionary<uint, Vector3>();
        private readonly Dictionary<uint, long> _proxyLastActiveTicks = new Dictionary<uint, long>();
        private readonly List<uint> _idleRemovalScratch = new List<uint>();
        private readonly object _lifecycleLock = new object();
        private readonly byte[] _txScratch = new byte[2048];
        private readonly object _txLock = new object();

        private int _rxBufferPoolCount;
        private UdpClient? _udp;
        private CancellationTokenSource? _cts;
        private Task? _receiveTask;
        private Task? _keepaliveTask;
        private VoiceMainThreadDriver? _driver;
        private long _nextProxyCleanupTicks;

        private ulong _sessionToken;
        private uint _speakerId;
        private ushort _configuredPort;
        private uint _txSequence;
        private uint _helloSequence;
        private long _lastHelloAckUtcTicks;
        private long _configuredUtcTicks;

        public Func<uint, (bool found, Vector3 position)>? SpeakerPositionResolver { get; set; }

        public long LastHelloAckUtcTicks => Interlocked.Read(ref _lastHelloAckUtcTicks);

        public ushort ConfiguredPort
        {
            get
            {
                lock (_lifecycleLock)
                {
                    return _configuredPort;
                }
            }
        }

        public bool IsConfigured
        {
            get
            {
                lock (_lifecycleLock)
                {
                    return _sessionToken != 0UL && _speakerId != 0U && _udp != null;
                }
            }
        }

        public bool IsServerReachable
        {
            get
            {
                if (!IsConfigured)
                {
                    return false;
                }

                long ackTicks = Interlocked.Read(ref _lastHelloAckUtcTicks);
                if (ackTicks <= 0L)
                {
                    return false;
                }

                return (DateTime.UtcNow.Ticks - ackTicks) <= HelloAckReachableWindowTicks;
            }
        }

        public bool HasCompletedHandshake => IsServerReachable;

        public float ElapsedSinceConfiguredSeconds
        {
            get
            {
                long configuredTicks = Interlocked.Read(ref _configuredUtcTicks);
                if (configuredTicks <= 0L)
                {
                    return 0f;
                }

                long deltaTicks = DateTime.UtcNow.Ticks - configuredTicks;
                return deltaTicks > 0L ? (float)TimeSpan.FromTicks(deltaTicks).TotalSeconds : 0f;
            }
        }

        public bool HandshakeTimedOut
        {
            get
            {
                if (!IsConfigured || HasCompletedHandshake)
                {
                    return false;
                }

                long configuredTicks = Interlocked.Read(ref _configuredUtcTicks);
                if (configuredTicks <= 0L)
                {
                    return false;
                }

                return (DateTime.UtcNow.Ticks - configuredTicks) >= HandshakeTimeoutTicks;
            }
        }

        public bool HasAttemptedHello
        {
            get
            {
                long configuredTicks = Interlocked.Read(ref _configuredUtcTicks);
                if (configuredTicks <= 0L)
                {
                    return false;
                }

                return (DateTime.UtcNow.Ticks - configuredTicks) > HelloAttemptGraceTicks;
            }
        }

        public string GetConnectionStatusLabel(bool hasMicrophone = true)
        {
            if (!hasMicrophone)
            {
                return "NO MIC";
            }

            ushort port = ConfiguredPort != 0 ? ConfiguredPort : (ushort)2458;
            if (!IsConfigured)
            {
                return $"UDP {port} BLOCKED";
            }

            if (HasCompletedHandshake)
            {
                return "CONNECTED (UDP)";
            }

            if (HandshakeTimedOut)
            {
                return $"UDP {port} BLOCKED";
            }

            return "HANDSHAKING...";
        }

        public void ConfigureAuth(string serverHost, ushort port, ulong sessionToken, uint speakerId)
        {
            if (sessionToken == 0UL || speakerId == 0U || port == 0)
            {
                return;
            }

            if (!TryResolveHostAddress(serverHost, out IPAddress address))
            {
                StopNetworkOnly();
                return;
            }

            var endPoint = new IPEndPoint(address, port);

            StopNetworkOnly();

            lock (_lifecycleLock)
            {
                _sessionToken = sessionToken;
                _speakerId = speakerId;
                _configuredPort = port;
                _txSequence = 0;
                _helloSequence = 0;
                Interlocked.Exchange(ref _lastHelloAckUtcTicks, 0L);
                Interlocked.Exchange(ref _configuredUtcTicks, DateTime.UtcNow.Ticks);
                _cts = new CancellationTokenSource();
                _udp = new UdpClient(0);
                _udp.Connect(endPoint);

                CancellationToken ct = _cts.Token;
                UdpClient udp = _udp;
                uint localSpeakerId = _speakerId;
                _receiveTask = Task.Run(() => ReceiveLoopAsync(udp, localSpeakerId, ct));
                _keepaliveTask = Task.Run(() => KeepaliveLoopAsync(ct));

                EnsureDriverExists();
            }

            SendHello();
        }

        public void SendVoicePacket(VoiceChannel channel, byte[] opusFrame, int length, bool endOfTransmission)
        {
            UdpClient? udp;
            ulong token;
            uint speakerId;
            uint seq;

            lock (_lifecycleLock)
            {
                udp = _udp;
                token = _sessionToken;
                speakerId = _speakerId;
                if (udp == null || token == 0UL || speakerId == 0U || opusFrame == null || length <= 0)
                {
                    return;
                }
                seq = _txSequence++;
            }

            int clampedLen = length > opusFrame.Length ? opusFrame.Length : length;
            int totalLen = UdpVoiceServer.HeaderSize + clampedLen;
            if (totalLen > _txScratch.Length)
            {
                return;
            }

            lock (_txLock)
            {
                _txScratch[0] = UdpVoiceServer.MagicByte0;
                _txScratch[1] = UdpVoiceServer.MagicByte1;
                _txScratch[2] = UdpVoiceServer.PacketTypeVoice;
                _txScratch[3] = (byte)channel;
                UdpVoiceServer.WriteUInt64LE(_txScratch, 4, token);
                UdpVoiceServer.WriteUInt32LE(_txScratch, 12, speakerId);
                UdpVoiceServer.WriteUInt32LE(_txScratch, 16, seq);
                _txScratch[20] = endOfTransmission ? UdpVoiceServer.FlagEndOfTransmission : (byte)0;
                Buffer.BlockCopy(opusFrame, 0, _txScratch, UdpVoiceServer.HeaderSize, clampedLen);

                try
                {
                    udp.Client.Send(_txScratch, totalLen, SocketFlags.None);
                }
                catch
                {
                    // Socket closing during disconnect/round transition.
                }
            }
        }

        public void DispatchPendingFrames(Func<uint, (bool found, Vector3 position)>? speakerPosLookup = null)
        {
            Func<uint, (bool found, Vector3 position)>? resolver = speakerPosLookup ?? SpeakerPositionResolver;
            long nowTicks = DateTime.UtcNow.Ticks;

            while (_incomingQueue.TryDequeue(out IncomingVoiceFrame frame))
            {
                try
                {
                    SpatialSpeakerProxy? proxy = GetOrCreateProxy(frame.SpeakerId);
                    if (proxy == null)
                    {
                        continue;
                    }

                    _proxyLastActiveTicks[frame.SpeakerId] = nowTicks;

                    bool isSpatial3D =
                        (frame.Flags & UdpVoiceServer.FlagSpatial3D) != 0 &&
                        frame.Channel == VoiceChannel.Proximity;

                    Vector3 worldPos;
                    if (isSpatial3D)
                    {
                        if (resolver != null)
                        {
                            var resolved = resolver(frame.SpeakerId);
                            if (resolved.found)
                            {
                                worldPos = resolved.position;
                                _lastKnownPositions[frame.SpeakerId] = worldPos;
                            }
                            else if (_lastKnownPositions.TryGetValue(frame.SpeakerId, out Vector3 lastPos))
                            {
                                // Hold last known speaker position instead of snapping onto local player.
                                worldPos = lastPos;
                            }
                            else
                            {
                                worldPos = proxy.transform.position;
                            }
                        }
                        else if (_lastKnownPositions.TryGetValue(frame.SpeakerId, out Vector3 lastPos))
                        {
                            worldPos = lastPos;
                        }
                        else
                        {
                            worldPos = proxy.transform.position;
                        }
                    }
                    else
                    {
                        worldPos = Vector3.zero;
                    }

                    proxy.PushOpusFrame(frame.Sequence, frame.Payload, frame.PayloadLength, isSpatial3D, worldPos);
                    if ((frame.Flags & UdpVoiceServer.FlagEndOfTransmission) != 0)
                    {
                        proxy.NotifyEndOfTransmission();
                    }
                }
                finally
                {
                    ReturnRxBuffer(frame.Payload);
                }
            }

            if (_proxies.Count > 0 && nowTicks >= _nextProxyCleanupTicks)
            {
                _nextProxyCleanupTicks = nowTicks + ProxyCleanupIntervalTicks;
                CleanupIdleProxies(nowTicks);
            }
        }

        public void ClearProxies()
        {
            foreach (KeyValuePair<uint, SpatialSpeakerProxy> kvp in _proxies)
            {
                if (kvp.Value != null)
                {
                    UnityEngine.Object.Destroy(kvp.Value.gameObject);
                }
            }

            _proxies.Clear();
            _lastKnownPositions.Clear();
            _proxyLastActiveTicks.Clear();
            _idleRemovalScratch.Clear();
        }

        public void Stop()
        {
            StopNetworkOnly();

            while (_incomingQueue.TryDequeue(out IncomingVoiceFrame dropped))
            {
                ReturnRxBuffer(dropped.Payload);
            }

            ClearProxies();

            if (_driver != null)
            {
                UnityEngine.Object.Destroy(_driver.gameObject);
                _driver = null;
            }
        }

        private void CleanupIdleProxies(long nowTicks)
        {
            _idleRemovalScratch.Clear();

            foreach (KeyValuePair<uint, SpatialSpeakerProxy> kvp in _proxies)
            {
                uint speakerId = kvp.Key;
                SpatialSpeakerProxy proxy = kvp.Value;
                if (proxy == null ||
                    !_proxyLastActiveTicks.TryGetValue(speakerId, out long lastActive) ||
                    (nowTicks - lastActive) > IdleProxyTimeoutTicks)
                {
                    _idleRemovalScratch.Add(speakerId);
                }
            }

            for (int i = 0; i < _idleRemovalScratch.Count; i++)
            {
                uint speakerId = _idleRemovalScratch[i];
                if (_proxies.TryGetValue(speakerId, out SpatialSpeakerProxy? proxy) && proxy != null)
                {
                    UnityEngine.Object.Destroy(proxy.gameObject);
                }

                _proxies.Remove(speakerId);
                _lastKnownPositions.Remove(speakerId);
                _proxyLastActiveTicks.Remove(speakerId);
            }

            _idleRemovalScratch.Clear();
        }

        private void StopNetworkOnly()
        {
            UdpClient? udpToClose;
            CancellationTokenSource? ctsToCancel;
            Task? rxTask;
            Task? kaTask;

            lock (_lifecycleLock)
            {
                ctsToCancel = _cts;
                udpToClose = _udp;
                rxTask = _receiveTask;
                kaTask = _keepaliveTask;
                _cts = null;
                _udp = null;
                _receiveTask = null;
                _keepaliveTask = null;
                _sessionToken = 0UL;
                _speakerId = 0U;
                _configuredPort = 0;
                Interlocked.Exchange(ref _lastHelloAckUtcTicks, 0L);
                Interlocked.Exchange(ref _configuredUtcTicks, 0L);
            }

            try { ctsToCancel?.Cancel(); } catch { /* ignore */ }
            try { udpToClose?.Close(); } catch { /* ignore */ }
            try { udpToClose?.Dispose(); } catch { /* ignore */ }
            try { rxTask?.Wait(300); } catch { /* ignore */ }
            try { kaTask?.Wait(300); } catch { /* ignore */ }
            try { ctsToCancel?.Dispose(); } catch { /* ignore */ }
        }

        private void SendHello()
        {
            UdpClient? udp;
            ulong token;
            uint speakerId;
            uint helloSeq;

            lock (_lifecycleLock)
            {
                udp = _udp;
                token = _sessionToken;
                speakerId = _speakerId;
                helloSeq = _helloSequence++;
            }

            if (udp == null || token == 0UL || speakerId == 0U)
            {
                return;
            }

            byte[] packet = new byte[UdpVoiceServer.HeaderSize];
            packet[0] = UdpVoiceServer.MagicByte0;
            packet[1] = UdpVoiceServer.MagicByte1;
            packet[2] = UdpVoiceServer.PacketTypeHello;
            packet[3] = (byte)VoiceChannel.Proximity;
            UdpVoiceServer.WriteUInt64LE(packet, 4, token);
            UdpVoiceServer.WriteUInt32LE(packet, 12, speakerId);
            UdpVoiceServer.WriteUInt32LE(packet, 16, helloSeq);
            packet[20] = 0;

            try
            {
                _ = udp.SendAsync(packet, packet.Length)
                    .ContinueWith(ObserveFaultedSend, TaskContinuationOptions.OnlyOnFaulted);
            }
            catch
            {
                // Ignore transient send errors during disconnect.
            }
        }

        private async Task KeepaliveLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(KeepaliveIntervalMs, ct).ConfigureAwait(false);
                }
                catch (TaskCanceledException)
                {
                    break;
                }

                if (ct.IsCancellationRequested)
                {
                    break;
                }

                SendHello();
            }
        }

        private async Task ReceiveLoopAsync(UdpClient udp, uint localSpeakerId, CancellationToken ct)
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

                byte[] buf = result.Buffer;
                if (buf == null || buf.Length < UdpVoiceServer.HelloAckSize || buf.Length > MaxPacketBytes)
                {
                    continue;
                }

                if (buf[0] != UdpVoiceServer.MagicByte0 || buf[1] != UdpVoiceServer.MagicByte1)
                {
                    continue;
                }

                if (buf[2] == UdpVoiceServer.PacketTypeHelloAck)
                {
                    uint ackSpeakerId = UdpVoiceServer.ReadUInt32LE(buf, 4);
                    if (ackSpeakerId == localSpeakerId)
                    {
                        Interlocked.Exchange(ref _lastHelloAckUtcTicks, DateTime.UtcNow.Ticks);
                    }
                    continue;
                }

                if (buf.Length <= UdpVoiceServer.HeaderSize || buf[2] != UdpVoiceServer.PacketTypeVoice)
                {
                    continue;
                }

                byte channelByte = buf[3];
                if (channelByte > (byte)VoiceChannel.Spectator)
                {
                    continue;
                }

                uint speakerId = UdpVoiceServer.ReadUInt32LE(buf, 12);
                uint seq = UdpVoiceServer.ReadUInt32LE(buf, 16);
                byte flags = buf[20];
                if (speakerId == 0U || speakerId == localSpeakerId)
                {
                    continue;
                }

                int payloadLen = buf.Length - UdpVoiceServer.HeaderSize;
                byte[] payload = RentRxBuffer(payloadLen);
                Buffer.BlockCopy(buf, UdpVoiceServer.HeaderSize, payload, 0, payloadLen);

                EnqueueBoundedFrame(new IncomingVoiceFrame(
                    speakerId,
                    seq,
                    (VoiceChannel)channelByte,
                    flags,
                    payload,
                    payloadLen));
            }
        }

        private byte[] RentRxBuffer(int requiredLength)
        {
            if (requiredLength <= MaxPacketBytes && _rxBufferPool.TryTake(out byte[]? pooled))
            {
                Interlocked.Decrement(ref _rxBufferPoolCount);
                return pooled;
            }

            return new byte[Math.Max(MaxPacketBytes, requiredLength)];
        }

        private void ReturnRxBuffer(byte[]? buffer)
        {
            if (buffer == null || buffer.Length != MaxPacketBytes)
            {
                return;
            }

            if (Interlocked.Increment(ref _rxBufferPoolCount) <= MaxPooledRxBuffers)
            {
                _rxBufferPool.Add(buffer);
            }
            else
            {
                Interlocked.Decrement(ref _rxBufferPoolCount);
            }
        }

        private void EnqueueBoundedFrame(IncomingVoiceFrame frame)
        {
            while (_incomingQueue.Count >= MaxIncomingQueueSize)
            {
                if (_incomingQueue.TryDequeue(out IncomingVoiceFrame dropped))
                {
                    ReturnRxBuffer(dropped.Payload);
                }
                else
                {
                    break;
                }
            }

            _incomingQueue.Enqueue(frame);
        }

        private SpatialSpeakerProxy? GetOrCreateProxy(uint speakerId)
        {
            if (_proxies.TryGetValue(speakerId, out SpatialSpeakerProxy? existing) && existing != null)
            {
                return existing;
            }

            var go = new GameObject($"TTT_VoiceProxy_{speakerId}");
            UnityEngine.Object.DontDestroyOnLoad(go);
            SpatialSpeakerProxy proxy = go.AddComponent<SpatialSpeakerProxy>();
            _proxies[speakerId] = proxy;
            _proxyLastActiveTicks[speakerId] = DateTime.UtcNow.Ticks;
            return proxy;
        }

        private void EnsureDriverExists()
        {
            if (_driver != null || !Application.isPlaying)
            {
                return;
            }

            var driverGo = new GameObject("TTT_UdpVoiceClientDriver");
            UnityEngine.Object.DontDestroyOnLoad(driverGo);
            _driver = driverGo.AddComponent<VoiceMainThreadDriver>();
            _driver.Owner = this;
        }

        private static bool IsDisallowedIpv4(IPAddress? candidate)
        {
            return candidate == null ||
                   IPAddress.Any.Equals(candidate) ||
                   IPAddress.None.Equals(candidate);
        }

        internal static bool TryResolveHostAddress(string? serverHost, out IPAddress address)
        {
            address = IPAddress.None;

            if (string.IsNullOrWhiteSpace(serverHost))
            {
                address = IPAddress.Loopback;
                return true;
            }

            string trimmed = serverHost!.Trim();
            if (trimmed.StartsWith("[", StringComparison.Ordinal) && trimmed.EndsWith("]", StringComparison.Ordinal) && trimmed.Length > 2)
            {
                trimmed = trimmed.Substring(1, trimmed.Length - 2);
            }

            if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "127.0.0.1", StringComparison.Ordinal))
            {
                address = IPAddress.Loopback;
                return true;
            }

            // Explicitly reject bare numeric strings (e.g., "0", SteamID64s, or integer IPv4 encodings)
            // so .NET's IPAddress.TryParse never turns them into 0.0.0.0 or bogus IPv4 addresses.
            if (ulong.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                LogWarning($"[ValheimTTT] Voice server host '{serverHost}' is a bare numeric string (likely SteamID or invalid placeholder); rejecting instead of resolving to IPv4.");
                return false;
            }

            if (IPAddress.TryParse(trimmed, out IPAddress? parsed))
            {
                // Also reject single-integer IPv4 forms like hex/octal (no '.' and no ':').
                if (trimmed.IndexOf('.') < 0 && trimmed.IndexOf(':') < 0)
                {
                    LogWarning($"[ValheimTTT] Voice server host '{serverHost}' is a non-dotted numeric address; rejecting.");
                    return false;
                }

                if (parsed.AddressFamily == AddressFamily.InterNetwork)
                {
                    if (IsDisallowedIpv4(parsed))
                    {
                        LogWarning($"[ValheimTTT] Voice server host '{serverHost}' resolved to disallowed address '{parsed}'; skipping voice connection.");
                        return false;
                    }

                    address = parsed;
                    return true;
                }

                if (parsed.IsIPv4MappedToIPv6)
                {
                    IPAddress mapped = parsed.MapToIPv4();
                    if (IsDisallowedIpv4(mapped))
                    {
                        LogWarning($"[ValheimTTT] Voice server host '{serverHost}' mapped to disallowed IPv4 address '{mapped}'; skipping voice connection.");
                        return false;
                    }

                    address = mapped;
                    return true;
                }

                if (IPAddress.IPv6Loopback.Equals(parsed))
                {
                    address = IPAddress.Loopback;
                    return true;
                }

                LogWarning($"[ValheimTTT] Voice server host '{serverHost}' is an IPv6 address without an IPv4 route; skipping voice connection instead of falling back to 127.0.0.1.");
                return false;
            }

            try
            {
                IPAddress[] addresses = Dns.GetHostAddresses(trimmed);
                for (int i = 0; i < addresses.Length; i++)
                {
                    if (addresses[i].AddressFamily == AddressFamily.InterNetwork && !IsDisallowedIpv4(addresses[i]))
                    {
                        address = addresses[i];
                        return true;
                    }
                }

                for (int i = 0; i < addresses.Length; i++)
                {
                    if (addresses[i].IsIPv4MappedToIPv6)
                    {
                        IPAddress mapped = addresses[i].MapToIPv4();
                        if (!IsDisallowedIpv4(mapped))
                        {
                            address = mapped;
                            return true;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogWarning($"[ValheimTTT] Failed to resolve voice server host '{serverHost}': {ex.Message}. Voice will not fall back to 127.0.0.1.");
                return false;
            }

            LogWarning($"[ValheimTTT] Voice server host '{serverHost}' resolved to no valid IPv4 (InterNetwork) addresses; skipping voice connection instead of falling back to 127.0.0.1.");
            return false;
        }

        private static void LogWarning(string message)
        {
            try
            {
                Debug.LogWarning(message);
            }
            catch
            {
                // Safe outside Unity runtime (e.g. headless xUnit tests).
            }
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
