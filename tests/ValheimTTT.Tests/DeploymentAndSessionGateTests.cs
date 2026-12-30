using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Voice;
using Xunit;

namespace ValheimTTT.Tests
{
    [Collection("SessionGateShared")]
    public sealed class DeploymentAndSessionGateTests
    {
        [Theory]
        // TttWorldsOnly: activates for TTT world names or dedicated servers, stays dormant on survival worlds
        [InlineData(true, WorldActivationMode.TttWorldsOnly, false, "TTT_Arena", false, false, true)]
        [InlineData(true, WorldActivationMode.TttWorldsOnly, false, "Fjord_TTT", false, false, true)]
        [InlineData(true, WorldActivationMode.TttWorldsOnly, false, "arena-ttt", false, false, true)]
        [InlineData(true, WorldActivationMode.TttWorldsOnly, false, "ValheimTTT", false, false, true)]
        [InlineData(true, WorldActivationMode.TttWorldsOnly, true, "MidgardSurvival", false, false, true)]
        [InlineData(true, WorldActivationMode.TttWorldsOnly, false, "MidgardSurvival", false, false, false)]
        [InlineData(true, WorldActivationMode.TttWorldsOnly, false, "", false, false, false)]
        [InlineData(true, WorldActivationMode.TttWorldsOnly, false, null, false, false, false)]
        // DedicatedOnly: only dedicated servers activate automatically
        [InlineData(true, WorldActivationMode.DedicatedOnly, true, "AnyWorld", false, false, true)]
        [InlineData(true, WorldActivationMode.DedicatedOnly, false, "TTT_Arena", false, false, false)]
        // Always: activates regardless of world name or dedicated flag
        [InlineData(true, WorldActivationMode.Always, false, "MainSurvival", false, false, true)]
        // CLI/Env or runtime force overrides world filter while configEnabled=false stays off
        [InlineData(true, WorldActivationMode.TttWorldsOnly, false, "MainSurvival", true, false, true)]
        [InlineData(true, WorldActivationMode.DedicatedOnly, false, "MainSurvival", false, true, true)]
        [InlineData(false, WorldActivationMode.Always, true, "TTT_Arena", true, true, false)]
        public void TttSessionGate_ShouldActivateForWorld_EnforcesAllModesAndOverrides(
            bool configEnabled,
            WorldActivationMode mode,
            bool isDedicated,
            string? worldName,
            bool cliOrEnvForce,
            bool runtimeForceEnabled,
            bool expected)
        {
            bool actual = TttSessionGate.ShouldActivateForWorld(
                configEnabled,
                mode,
                isDedicated,
                worldName,
                cliOrEnvForce,
                runtimeForceEnabled);

            Assert.Equal(expected, actual);
        }

        [Fact]
        public void TttSessionGate_ProfileSaveBlockRemainsLatchedUntilShutdownComplete()
        {
            TttSessionGate.ResetOnShutdownComplete();
            try
            {
                Assert.False(TttSessionGate.IsActiveSession);
                Assert.False(TttSessionGate.IsProfileSaveBlockedForSession);

                bool survivalActive = TttSessionGate.ActivateServerSession(
                    configEnabled: true,
                    mode: WorldActivationMode.TttWorldsOnly,
                    isDedicated: false,
                    worldName: "MySurvivalWorld",
                    cliOrEnvForce: false,
                    runtimeForce: false);
                Assert.False(survivalActive);
                Assert.False(TttSessionGate.IsProfileSaveBlockedForSession);

                bool tttActive = TttSessionGate.ActivateServerSession(
                    configEnabled: true,
                    mode: WorldActivationMode.TttWorldsOnly,
                    isDedicated: false,
                    worldName: "TTT_FjordKeep",
                    cliOrEnvForce: false,
                    runtimeForce: false);
                Assert.True(tttActive);
                Assert.True(TttSessionGate.IsActiveSession);
                Assert.True(TttSessionGate.IsProfileSaveBlockedForSession);

                // Even if session flips inactive mid-session, .fch save block stays latched until shutdown finishes.
                TttSessionGate.ActivateClientSessionFromServerConfig(false);
                Assert.False(TttSessionGate.IsActiveSession);
                Assert.True(TttSessionGate.IsProfileSaveBlockedForSession);

                TttSessionGate.ResetOnShutdownComplete();
                Assert.False(TttSessionGate.IsActiveSession);
                Assert.False(TttSessionGate.IsProfileSaveBlockedForSession);
                Assert.False(TttSessionGate.RuntimeForceEnabled);
            }
            finally
            {
                TttSessionGate.ResetOnShutdownComplete();
            }
        }

        [Fact]
        public void ResolveClientVoiceHost_FollowsExactFiveTierPriorityAndRejectsInvalidHosts()
        {
            // 1. Advertised host wins over everything (including listen-host & znetServerHost)
            Assert.Equal(
                "203.0.113.42",
                Plugin.ResolveClientVoiceHost("203.0.113.42:2458", isServer: true, "198.51.100.1", "198.51.100.2", "10.0.0.5:2456"));

            // 2. Local listen-host returns 127.0.0.1 when advertisedHost is empty
            Assert.Equal(
                "127.0.0.1",
                Plugin.ResolveClientVoiceHost("", isServer: true, "198.51.100.1", "198.51.100.2", "10.0.0.5:2456"));

            // 3. Direct IP/DNS join via ZNet.m_serverHost beats Steam socket & ZSocket2
            Assert.Equal(
                "ttt.example.org",
                Plugin.ResolveClientVoiceHost(null, isServer: false, "ttt.example.org:2456", "198.51.100.2", "10.0.0.5:2456"));

            // 4. Steam direct IPv4 beats ZSocket2 fallback
            Assert.Equal(
                "198.51.100.2",
                Plugin.ResolveClientVoiceHost(null, isServer: false, "", "198.51.100.2", "10.0.0.5:2456"));

            // 5. ZSocket2 fallback strips :port
            Assert.Equal(
                "10.0.0.5",
                Plugin.ResolveClientVoiceHost(null, isServer: false, null, null, "10.0.0.5:2456"));

            // Rejects raw numeric SteamIDs, "0", "0.0.0.0", and Steam_ prefixed IDs at every tier
            Assert.Equal(
                string.Empty,
                Plugin.ResolveClientVoiceHost("0", isServer: false, "0.0.0.0", "76561198012345678", "Steam_76561198012345678"));

            // Falls through invalid higher tiers to valid lower tier
            Assert.Equal(
                "203.0.113.99",
                Plugin.ResolveClientVoiceHost("76561198012345678", isServer: false, "0", "0.0.0.0", "203.0.113.99:2456"));
        }

        [Theory]
        [InlineData("0", false)]
        [InlineData("0.0.0.0", false)]
        [InlineData("76561198012345678", false)]
        [InlineData("90155555555555555", false)]
        [InlineData("255.255.255.255", false)]
        [InlineData("127.0.0.1", true)]
        [InlineData("203.0.113.42", true)]
        [InlineData("localhost", true)]
        [InlineData("[127.0.0.1]", true)]
        public void UdpVoiceClient_TryResolveHostAddress_RejectsNumericPlaceholdersAndAcceptsValidIps(
            string host,
            bool expectedSuccess)
        {
            bool resolved = UdpVoiceClient.TryResolveHostAddress(host, out IPAddress address);
            Assert.Equal(expectedSuccess, resolved);

            if (expectedSuccess)
            {
                Assert.NotEqual(IPAddress.Any, address);
                Assert.NotEqual(IPAddress.None, address);
            }
        }

        [Fact]
        public async Task UdpVoiceServer_HelloPacket_RepliesWith12ByteHelloAckOnEphemeralLoopbackPort()
        {
            using var server = new UdpVoiceServer();
            Assert.True(server.Start(0));
            Assert.True(server.IsRunning);
            Assert.InRange(server.BoundPort, 1, 65535);
            Assert.Equal(server.ActivePort, server.BoundPort);

            const ulong steamId = 76561198099900001UL;
            const ulong token = 0x55667788AABBCCDDUL;
            const uint speakerId = 42U;
            const uint helloSeq = 7U;

            server.UpdateClientState(steamId, token, speakerId, isAlive: true, TttRole.Innocent, 0f, 5600f, 0f);

            var serverEp = new IPEndPoint(IPAddress.Loopback, server.BoundPort);
            using var clientUdp = new UdpClient(0);

            byte[] hello = new byte[UdpVoiceServer.HeaderSize];
            hello[0] = UdpVoiceServer.MagicByte0;
            hello[1] = UdpVoiceServer.MagicByte1;
            hello[2] = UdpVoiceServer.PacketTypeHello;
            hello[3] = (byte)VoiceChannel.Proximity;
            UdpVoiceServer.WriteUInt64LE(hello, 4, token);
            UdpVoiceServer.WriteUInt32LE(hello, 12, speakerId);
            UdpVoiceServer.WriteUInt32LE(hello, 16, helloSeq);
            hello[20] = 0;

            await clientUdp.SendAsync(hello, hello.Length, serverEp);

            Task<UdpReceiveResult> rxTask = clientUdp.ReceiveAsync();
            Task completed = await Task.WhenAny(rxTask, Task.Delay(1000));
            Assert.Same(rxTask, completed);

            byte[] ack = (await rxTask).Buffer;
            Assert.Equal(UdpVoiceServer.HelloAckSize, ack.Length);
            Assert.Equal(12, ack.Length);
            Assert.Equal(UdpVoiceServer.MagicByte0, ack[0]);
            Assert.Equal(UdpVoiceServer.MagicByte1, ack[1]);
            Assert.Equal(UdpVoiceServer.PacketTypeHelloAck, ack[2]);
            Assert.Equal(speakerId, UdpVoiceServer.ReadUInt32LE(ack, 4));
            Assert.Equal(helloSeq, UdpVoiceServer.ReadUInt32LE(ack, 8));

            // Invalid session token must receive zero bytes (no HELLO_ACK).
            byte[] badHello = (byte[])hello.Clone();
            UdpVoiceServer.WriteUInt64LE(badHello, 4, token ^ 0xFFUL);
            await clientUdp.SendAsync(badHello, badHello.Length, serverEp);
            Task<UdpReceiveResult> badRxTask = clientUdp.ReceiveAsync();
            Task badCompleted = await Task.WhenAny(badRxTask, Task.Delay(150));
            Assert.NotSame(badRxTask, badCompleted);

            server.Stop();
            Assert.Equal(0, server.BoundPort);
        }

        [Fact]
        public void RoundStateMachine_RuntimeBoundVoicePortOverride_AdvertisesZeroOnBindFailure()
        {
            var fsm = new ValheimTTT.Server.RoundStateMachine();
            fsm.Settings.VoicePublicPort = 2458;

            // Failed bind (0) must always advertise 0 even when VoicePublicPort is configured.
            fsm.SetRuntimeBoundVoicePort(0);
            Assert.Equal((ushort)0, fsm.Settings.VoiceUdpPort);
            Assert.Equal((ushort)0, ValheimTTT.Server.RoundStateMachine.ResolveAdvertisedVoicePort(fsm.Settings.VoiceUdpPort, fsm.Settings.VoicePublicPort));

            // Successful bind advertises configured public port or bound port.
            fsm.SetRuntimeBoundVoicePort(2499);
            Assert.Equal((ushort)2499, fsm.Settings.VoiceUdpPort);
            Assert.Equal((ushort)2458, ValheimTTT.Server.RoundStateMachine.ResolveAdvertisedVoicePort(fsm.Settings.VoiceUdpPort, 2458));
            Assert.Equal((ushort)2499, ValheimTTT.Server.RoundStateMachine.ResolveAdvertisedVoicePort(fsm.Settings.VoiceUdpPort, 0));
        }
    }
}
