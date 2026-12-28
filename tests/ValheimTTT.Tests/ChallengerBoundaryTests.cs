using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Tasks;
using ValheimTTT.Combat;
using ValheimTTT.Core;
using ValheimTTT.Server;
using ValheimTTT.Spectator;
using ValheimTTT.Voice;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class ChallengerBoundaryTests
    {
        private static string FindRepoRoot()
        {
            var candidates = new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            foreach (var start in candidates)
            {
                var dir = new DirectoryInfo(start);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "ValheimTTT.sln")))
                    {
                        return dir.FullName;
                    }
                    dir = dir.Parent;
                }
            }

            throw new DirectoryNotFoundException("Could not locate repository root containing ValheimTTT.sln.");
        }

        [Theory]
        [InlineData(0, 0, 0)]
        [InlineData(1, 1, 0)]
        [InlineData(2, 1, 0)]
        [InlineData(7, 1, 0)]
        [InlineData(8, 2, 1)]
        [InlineData(16, 4, 2)]
        public void RoleAssigner_BoundaryPlayerCounts_DoNotThrow(int playerCount, int expectedTraitors, int expectedDetectives)
        {
            var (traitors, detectives) = RoleAssigner.ComputeRoleCounts(playerCount);
            Assert.Equal(expectedTraitors, traitors);
            Assert.Equal(expectedDetectives, detectives);

            var sessions = Enumerable.Range(0, playerCount)
                .Select(i => new PlayerSessionState
                {
                    SteamId = 76561198100000000UL + (ulong)i,
                    Karma = 1000
                })
                .ToList();

            var assigned = RoleAssigner.AssignRoles(sessions);
            Assert.Equal(playerCount, assigned.Count);
            Assert.Equal(expectedTraitors, assigned.Values.Count(r => r == TttRole.Traitor));
            Assert.Equal(expectedDetectives, assigned.Values.Count(r => r == TttRole.Detective));
        }

        [Fact]
        public void RoleAssigner_AllPlayersBelow600Karma_FallsBackToHighestKarmaDetective()
        {
            var sessions = Enumerable.Range(0, 8)
                .Select(i => new PlayerSessionState
                {
                    SteamId = 76561198200000000UL + (ulong)i,
                    Karma = 400 + i * 20 // All < 600; max is 540 on index 7
                })
                .ToList();

            var assigned = RoleAssigner.AssignRoles(sessions, rngNextDouble: () => 0.0);
            Assert.Equal(2, assigned.Values.Count(r => r == TttRole.Traitor));
            Assert.Equal(1, assigned.Values.Count(r => r == TttRole.Detective));
            Assert.Equal(5, assigned.Values.Count(r => r == TttRole.Innocent));

            ulong highestNonTraitor = sessions
                .Where(s => assigned[s.SteamId] != TttRole.Traitor)
                .OrderByDescending(s => s.Karma)
                .First().SteamId;
            Assert.Equal(TttRole.Detective, assigned[highestNonTraitor]);
        }

        [Theory]
        [InlineData(0f, 120f)]
        [InlineData(36f, 30f)]
        [InlineData(100f, 30f)]
        public void DnaTracker_KillDistanceFloorAt30Seconds(float distanceMeters, float expectedLifetime)
        {
            Assert.Equal(expectedLifetime, DnaTracker.ComputeDnaLifetimeSeconds(distanceMeters), precision: 3);
        }

        [Theory]
        [InlineData(0.28f, 0f, 0f, true)]
        [InlineData(0.28001f, 0f, 0f, false)]
        public void CombatMath_HeadshotExact028mBoundary(float hitX, float hitY, float hitZ, bool expected)
        {
            Assert.Equal(expected, CombatMath.IsHeadshot(hitX, hitY, hitZ, 0f, 0f, 0f, 0.28f));
        }

        [Theory]
        [InlineData(0.9367f, -0.3501f, true)]
        [InlineData(0.937f, -0.3499f, false)]
        public void CombatMath_BackstabExactMinus035Boundary(float attX, float attZ, bool expected)
        {
            Assert.Equal(expected, CombatMath.IsBackstab(0f, 0f, 1f, 0f, 0f, 0f, attX, 0f, attZ, -0.35f));
        }

        [Theory]
        [InlineData(0f, HealthBracket.NearDeath)]
        [InlineData(19.99f, HealthBracket.NearDeath)]
        [InlineData(20f, HealthBracket.BadlyWounded)]
        [InlineData(44.99f, HealthBracket.BadlyWounded)]
        [InlineData(45f, HealthBracket.Wounded)]
        [InlineData(69.99f, HealthBracket.Wounded)]
        [InlineData(70f, HealthBracket.Hurt)]
        [InlineData(89.99f, HealthBracket.Hurt)]
        [InlineData(90f, HealthBracket.Healthy)]
        [InlineData(100f, HealthBracket.Healthy)]
        public void CombatMath_HealthBracketExactEdges(float hp, HealthBracket expected)
        {
            Assert.Equal(expected, CombatMath.GetHealthBracket(hp, 100f));
        }

        [Fact]
        public void HoldingRoom_OffsetsAreHorizontallySeparatedBy6PlusZones()
        {
            var (hx, hy, hz) = HoldingRoomManager.ComputeHoldingRoomPosition(0f, 0f);
            Assert.Equal(9600f, hx);
            Assert.Equal(5200f, hy);
            Assert.Equal(9600f, hz);
        }

        [Fact]
        public void OpusCodecWrapper_EncodeDecodeRoundTripAndPlcNullDecode()
        {
            using var codec = new OpusCodecWrapper();
            short[] pcmIn = new short[OpusCodecWrapper.FrameSamples];
            for (int i = 0; i < pcmIn.Length; i++)
            {
                pcmIn[i] = (short)(Math.Sin(2.0 * Math.PI * 440.0 * i / OpusCodecWrapper.SampleRate) * 10000);
            }

            byte[] opus = new byte[512];
            int encodedBytes = codec.Encode(pcmIn, opus);
            Assert.InRange(encodedBytes, 2, opus.Length);

            short[] pcmOut = new short[OpusCodecWrapper.FrameSamples];
            int decodedSamples = codec.Decode(opus, encodedBytes, pcmOut, decodeFec: false);
            Assert.Equal(OpusCodecWrapper.FrameSamples, decodedSamples);

            short[] plcOut = new short[OpusCodecWrapper.FrameSamples];
            int plcSamples = codec.Decode(null, 0, plcOut, decodeFec: false);
            Assert.Equal(OpusCodecWrapper.FrameSamples, plcSamples);
        }

        [Fact]
        public void UdpVoiceServer_StartStopRestartLifecycle_SucceedsCleanly()
        {
            using var server = new UdpVoiceServer();
            server.Start(0);
            Assert.True(server.IsRunning);
            int firstPort = server.ActivePort;
            Assert.InRange(firstPort, 1, 65535);

            server.Stop();
            Assert.False(server.IsRunning);
            Assert.Equal(0, server.ActivePort);

            server.Start(0);
            Assert.True(server.IsRunning);
            Assert.InRange(server.ActivePort, 1, 65535);

            server.Stop();
            Assert.False(server.IsRunning);
        }

        [Fact]
        public async Task UdpVoiceServer_LiveLoopbackRelay_EnforcesTokensDistancesDeadIsolationAndChannelDowngrade()
        {
            using var server = new UdpVoiceServer
            {
                ProximityMaxMeters = 30.0f
            };
            server.Start(0);
            int port = server.ActivePort;
            var serverEp = new IPEndPoint(IPAddress.Loopback, port);

            const ulong speakerToken = 0x1122334455667788UL;
            const ulong listenerToken = 0xAABBCCDDEEFF0011UL;
            const uint speakerId = 10U;
            const uint listenerId = 20U;

            server.SetRoundPhase(RoundPhase.Active);
            server.UpdateClientState(1001UL, speakerToken, speakerId, isAlive: true, TttRole.Innocent, 0f, 0f, 0f);
            server.UpdateClientState(1002UL, listenerToken, listenerId, isAlive: true, TttRole.Innocent, 5f, 0f, 0f);

            using var speakerUdp = new UdpClient(0);
            using var listenerUdp = new UdpClient(0);

            // Listener & speaker register their endpoints via HELLO and receive 12-byte HELLO_ACK replies.
            byte[] hello = BuildVoicePacket(UdpVoiceServer.PacketTypeHello, VoiceChannel.Proximity, listenerToken, listenerId, 0U, 0, 0);
            await speakerUdp.SendAsync(BuildVoicePacket(UdpVoiceServer.PacketTypeHello, VoiceChannel.Proximity, speakerToken, speakerId, 0U, 0, 0), UdpVoiceServer.HeaderSize, serverEp);
            await listenerUdp.SendAsync(hello, hello.Length, serverEp);
            byte[]? speakerAck = await ReceiveWithTimeoutAsync(speakerUdp, 500);
            byte[]? listenerAck = await ReceiveWithTimeoutAsync(listenerUdp, 500);
            Assert.NotNull(speakerAck);
            Assert.Equal(UdpVoiceServer.HelloAckSize, speakerAck!.Length);
            Assert.Equal(UdpVoiceServer.PacketTypeHelloAck, speakerAck[2]);
            Assert.NotNull(listenerAck);
            Assert.Equal(UdpVoiceServer.HelloAckSize, listenerAck!.Length);
            Assert.Equal(UdpVoiceServer.PacketTypeHelloAck, listenerAck[2]);

            // 1. Valid proximity within 30m -> relayed with SessionToken stripped to 0.
            byte[] validVoice = BuildVoicePacket(UdpVoiceServer.PacketTypeVoice, VoiceChannel.Proximity, speakerToken, speakerId, 1U, 0, 12);
            await speakerUdp.SendAsync(validVoice, validVoice.Length, serverEp);
            byte[]? relayed = await ReceiveWithTimeoutAsync(listenerUdp, 500);
            Assert.NotNull(relayed);
            Assert.Equal(validVoice.Length, relayed!.Length);
            Assert.Equal(0UL, UdpVoiceServer.ReadUInt64LE(relayed, 4));
            Assert.Equal((byte)VoiceChannel.Proximity, relayed[3]);
            Assert.True((relayed[20] & UdpVoiceServer.FlagSpatial3D) != 0);

            // 2. Spoofed TraitorRadio by Innocent within 30m -> downgraded to Proximity Spatial3D.
            byte[] spoofRadio = BuildVoicePacket(UdpVoiceServer.PacketTypeVoice, VoiceChannel.TraitorRadio, speakerToken, speakerId, 2U, 0, 12);
            await speakerUdp.SendAsync(spoofRadio, spoofRadio.Length, serverEp);
            byte[]? downgraded = await ReceiveWithTimeoutAsync(listenerUdp, 500);
            Assert.NotNull(downgraded);
            Assert.Equal((byte)VoiceChannel.Proximity, downgraded![3]);
            Assert.True((downgraded[20] & UdpVoiceServer.FlagSpatial3D) != 0);

            // 3. Tampered SessionToken -> dropped.
            byte[] badToken = BuildVoicePacket(UdpVoiceServer.PacketTypeVoice, VoiceChannel.Proximity, speakerToken ^ 1UL, speakerId, 3U, 0, 12);
            await speakerUdp.SendAsync(badToken, badToken.Length, serverEp);
            Assert.Null(await ReceiveWithTimeoutAsync(listenerUdp, 100));

            // 4. Invalid channel byte -> dropped.
            byte[] badChannel = (byte[])validVoice.Clone();
            badChannel[3] = 99;
            await speakerUdp.SendAsync(badChannel, badChannel.Length, serverEp);
            Assert.Null(await ReceiveWithTimeoutAsync(listenerUdp, 100));

            // 5. NaN & NegativeInfinity speaker coordinates -> dropped.
            server.UpdateClientState(1001UL, speakerToken, speakerId, isAlive: true, TttRole.Innocent, float.NaN, 0f, 0f);
            await speakerUdp.SendAsync(validVoice, validVoice.Length, serverEp);
            Assert.Null(await ReceiveWithTimeoutAsync(listenerUdp, 100));

            server.UpdateClientState(1001UL, speakerToken, speakerId, isAlive: true, TttRole.Innocent, float.NegativeInfinity, 0f, 0f);
            await speakerUdp.SendAsync(validVoice, validVoice.Length, serverEp);
            Assert.Null(await ReceiveWithTimeoutAsync(listenerUdp, 100));

            // 6. Dead speaker -> 0 bytes reach living listener even at 0m.
            server.UpdateClientState(1001UL, speakerToken, speakerId, isAlive: false, TttRole.Innocent, 5f, 0f, 0f);
            await speakerUdp.SendAsync(validVoice, validVoice.Length, serverEp);
            Assert.Null(await ReceiveWithTimeoutAsync(listenerUdp, 100));

            // 7. Out-of-range (>30m) living speaker -> dropped.
            server.UpdateClientState(1001UL, speakerToken, speakerId, isAlive: true, TttRole.Innocent, 100f, 0f, 0f);
            await speakerUdp.SendAsync(validVoice, validVoice.Length, serverEp);
            Assert.Null(await ReceiveWithTimeoutAsync(listenerUdp, 100));

            server.Stop();
        }

        private static async Task<byte[]?> ReceiveWithTimeoutAsync(UdpClient client, int timeoutMs)
        {
            using var cts = new System.Threading.CancellationTokenSource(timeoutMs);
            try
            {
                UdpReceiveResult res = await client.ReceiveAsync(cts.Token);
                return res.Buffer;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }

        private static byte[] BuildVoicePacket(byte type, VoiceChannel channel, ulong token, uint speakerId, uint seq, byte flags, int payloadBytes)
        {
            byte[] buf = new byte[UdpVoiceServer.HeaderSize + payloadBytes];
            buf[0] = UdpVoiceServer.MagicByte0;
            buf[1] = UdpVoiceServer.MagicByte1;
            buf[2] = type;
            buf[3] = (byte)channel;
            UdpVoiceServer.WriteUInt64LE(buf, 4, token);
            UdpVoiceServer.WriteUInt32LE(buf, 12, speakerId);
            UdpVoiceServer.WriteUInt32LE(buf, 16, seq);
            buf[20] = flags;
            for (int i = 0; i < payloadBytes; i++)
            {
                buf[UdpVoiceServer.HeaderSize + i] = (byte)(i + 1);
            }
            return buf;
        }

        [Fact]
        public void FjordKeep_BlueprintAndEntitiesJson_AreStructurallyValid()
        {
            string repoRoot = FindRepoRoot();
            string blueprintPath = Path.Combine(repoRoot, "src", "ValheimTTT", "Arena", "DefaultArenas", "FjordKeep.blueprint");
            string entitiesPath = Path.Combine(repoRoot, "src", "ValheimTTT", "Arena", "DefaultArenas", "FjordKeep.entities.json");

            Assert.True(File.Exists(blueprintPath), "Missing FjordKeep.blueprint");
            Assert.True(File.Exists(entitiesPath), "Missing FjordKeep.entities.json");

            string[] lines = File.ReadAllLines(blueprintPath);
            bool inPieces = false;
            int pieceCount = 0;
            var prefabs = new HashSet<string>(StringComparer.Ordinal);
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.Equals("#PIECES", StringComparison.OrdinalIgnoreCase))
                {
                    inPieces = true;
                    continue;
                }
                if (line.StartsWith("#", StringComparison.Ordinal))
                {
                    inPieces = false;
                    continue;
                }
                if (inPieces)
                {
                    string[] parts = line.Split(';');
                    Assert.True(parts.Length >= 9, $"Malformed blueprint piece line: {line}");
                    Assert.False(string.IsNullOrWhiteSpace(parts[0]), $"Empty prefab name in line: {line}");
                    prefabs.Add(parts[0].Trim());
                    pieceCount++;
                }
            }

            Assert.True(pieceCount > 100, $"Expected substantial arena structure, found {pieceCount} pieces.");
            Assert.Contains("stone_floor_2x2", prefabs);
            Assert.Contains("wood_floor", prefabs);

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(entitiesPath));
            JsonElement root = doc.RootElement;
            Assert.Equal("FjordKeep", root.GetProperty("arenaName").GetString());
            Assert.True(root.GetProperty("info_player_deathmatch").GetArrayLength() >= 16);
            Assert.True(root.GetProperty("ttt_random_weapon").GetArrayLength() >= 1);
            Assert.True(root.GetProperty("ttt_random_ammo").GetArrayLength() >= 1);
            Assert.True(root.GetProperty("ttt_traitor_check").GetArrayLength() >= 1);
            Assert.True(root.GetProperty("ttt_traitor_button").GetArrayLength() >= 1);
        }
    }
}
