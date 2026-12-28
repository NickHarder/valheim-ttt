using System;
using System.Collections.Generic;
using System.Net;
using ValheimTTT.Core;
using ValheimTTT.Voice;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class VoiceRoutingMatrixTests
    {
        public static IEnumerable<object[]> AllTalkMatrixData()
        {
            var phases = new[] { RoundPhase.Wait, RoundPhase.Post };
            var bools = new[] { true, false };
            var roles = new[] { TttRole.None, TttRole.Innocent, TttRole.Detective, TttRole.Traitor };
            var channels = new[] { VoiceChannel.Proximity, VoiceChannel.TraitorRadio, VoiceChannel.Spectator };
            var distances = new[] { 0f, 15f, 30f, 250f };

            foreach (var phase in phases)
            foreach (var speakerAlive in bools)
            foreach (var speakerRole in roles)
            foreach (var channel in channels)
            foreach (var listenerAlive in bools)
            foreach (var listenerRole in roles)
            foreach (var dist in distances)
            {
                yield return new object[]
                {
                    phase, speakerAlive, speakerRole, channel, listenerAlive, listenerRole, dist
                };
            }
        }

        [Theory]
        [MemberData(nameof(AllTalkMatrixData))]
        public void WaitAndPostPhases_AlwaysAllowAllTalk2D(
            RoundPhase phase,
            bool speakerAlive,
            TttRole speakerRole,
            VoiceChannel requestedChannel,
            bool listenerAlive,
            TttRole listenerRole,
            float distanceMeters)
        {
            var decision = VoiceRouter.EvaluateRoute(new VoiceRouteQuery(
                phase,
                speakerAlive,
                speakerRole,
                requestedChannel,
                listenerAlive,
                listenerRole,
                distanceMeters));

            Assert.True(decision.Deliver);
            Assert.False(decision.IsSpatial3D);
        }

        public static IEnumerable<object[]> PrepAndActiveMatrixData()
        {
            var phases = new[] { RoundPhase.Prep, RoundPhase.Active };
            var bools = new[] { true, false };
            var roles = new[] { TttRole.None, TttRole.Innocent, TttRole.Detective, TttRole.Traitor };
            var channels = new[] { VoiceChannel.Proximity, VoiceChannel.TraitorRadio, VoiceChannel.Spectator };
            var distances = new[] { 0f, 29.99f, 30.0f, 30.01f, 500f };

            foreach (var phase in phases)
            foreach (var speakerAlive in bools)
            foreach (var speakerRole in roles)
            foreach (var channel in channels)
            foreach (var listenerAlive in bools)
            foreach (var listenerRole in roles)
            foreach (var dist in distances)
            {
                yield return new object[]
                {
                    phase, speakerAlive, speakerRole, channel, listenerAlive, listenerRole, dist
                };
            }
        }

        [Theory]
        [MemberData(nameof(PrepAndActiveMatrixData))]
        public void PrepAndActivePhases_EnforceFullZeroLeakRoutingMatrix(
            RoundPhase phase,
            bool speakerAlive,
            TttRole speakerRole,
            VoiceChannel requestedChannel,
            bool listenerAlive,
            TttRole listenerRole,
            float distanceMeters)
        {
            var decision = VoiceRouter.EvaluateRoute(new VoiceRouteQuery(
                phase,
                speakerAlive,
                speakerRole,
                requestedChannel,
                listenerAlive,
                listenerRole,
                distanceMeters,
                30.0f));

            if (!speakerAlive)
            {
                if (listenerAlive)
                {
                    Assert.False(decision.Deliver);
                }
                else
                {
                    Assert.True(decision.Deliver);
                    Assert.Equal(VoiceChannel.Spectator, decision.DeliveredChannel);
                    Assert.False(decision.IsSpatial3D);
                }
                return;
            }

            if (requestedChannel == VoiceChannel.TraitorRadio && speakerRole == TttRole.Traitor)
            {
                bool expectedDeliver = !listenerAlive || listenerRole == TttRole.Traitor;
                Assert.Equal(expectedDeliver, decision.Deliver);
                Assert.Equal(VoiceChannel.TraitorRadio, decision.DeliveredChannel);
                Assert.False(decision.IsSpatial3D);
                return;
            }

            // Alive proximity (including non-traitors downgraded from TraitorRadio or spoofed Spectator).
            Assert.Equal(VoiceChannel.Proximity, decision.DeliveredChannel);
            Assert.True(decision.IsSpatial3D);

            if (!listenerAlive)
            {
                Assert.True(decision.Deliver);
            }
            else
            {
                Assert.Equal(distanceMeters <= 30.0f, decision.Deliver);
            }
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        [InlineData(-0.01f)]
        public void ProximityRoute_RejectsInvalidDistancesForLivingListeners(float invalidDistance)
        {
            var decision = VoiceRouter.EvaluateRoute(new VoiceRouteQuery(
                RoundPhase.Active,
                SpeakerAlive: true,
                SpeakerRole: TttRole.Innocent,
                RequestedChannel: VoiceChannel.Proximity,
                ListenerAlive: true,
                ListenerRole: TttRole.Innocent,
                DistanceMeters: invalidDistance));

            Assert.False(decision.Deliver);
        }

        [Fact]
        public void DeadSpeaker_ZeroBytesReachAnyLivingRole_EvenAtZeroDistance()
        {
            foreach (var role in new[] { TttRole.None, TttRole.Innocent, TttRole.Detective, TttRole.Traitor })
            foreach (var channel in new[] { VoiceChannel.Proximity, VoiceChannel.TraitorRadio, VoiceChannel.Spectator })
            {
                var decision = VoiceRouter.EvaluateRoute(new VoiceRouteQuery(
                    RoundPhase.Active,
                    SpeakerAlive: false,
                    SpeakerRole: role,
                    RequestedChannel: channel,
                    ListenerAlive: true,
                    ListenerRole: role,
                    DistanceMeters: 0f));

                Assert.False(decision.Deliver);
            }
        }

        [Theory]
        [InlineData("hello world", true, TttRole.Innocent, ChatChannel.All, "hello world")]
        [InlineData("  stay alert  ", true, TttRole.Detective, ChatChannel.All, "stay alert")]
        [InlineData("acting normal", true, TttRole.Traitor, ChatChannel.All, "acting normal")]
        [InlineData("/t kill the detective", true, TttRole.Traitor, ChatChannel.Traitor, "kill the detective")]
        [InlineData("/T   arming c4  ", true, TttRole.Traitor, ChatChannel.Traitor, "arming c4")]
        [InlineData("/t secret", true, TttRole.Innocent, ChatChannel.System, "Traitor chat (/t) is restricted to living Traitors.")]
        [InlineData("/t secret", true, TttRole.Detective, ChatChannel.System, "Traitor chat (/t) is restricted to living Traitors.")]
        [InlineData("/t secret", true, TttRole.None, ChatChannel.System, "Traitor chat (/t) is restricted to living Traitors.")]
        [InlineData("i got rdm'd", false, TttRole.Innocent, ChatChannel.Spectator, "i got rdm'd")]
        [InlineData("/t dead traitor chat", false, TttRole.Traitor, ChatChannel.Spectator, "dead traitor chat")]
        [InlineData("watching from above", false, TttRole.Detective, ChatChannel.Spectator, "watching from above")]
        public void ParseOutgoingChat_EnforcesAliveTraitorAndSpectatorIsolation(
            string rawText,
            bool senderAlive,
            TttRole senderRole,
            ChatChannel expectedChannel,
            string expectedText)
        {
            var (channel, cleanText) = VoiceRouter.ParseOutgoingChat(rawText, senderAlive, senderRole);
            Assert.Equal(expectedChannel, channel);
            Assert.Equal(expectedText, cleanText);
        }

        [Fact]
        public void SpatialSpeakerProxy_FourQueuedFrames_DrainCleanlyToZeroWithNoClippedTailOrGhosts()
        {
            SpatialSpeakerProxy proxy = SpatialSpeakerProxy.CreateForTest();
            const int totalSamples = TttConstants.VoiceFrameSamples * 4; // 3840 samples

            float[] input = new float[totalSamples];
            for (int i = 0; i < totalSamples; i++)
            {
                input[i] = 0.25f + (i / (float)totalSamples) * 0.5f;
            }

            proxy.EnqueuePcmForTest(input, totalSamples);
            Assert.Equal(totalSamples, proxy.BufferedSampleCount);
            proxy.NotifyEndOfTransmission();

            var drained = new List<float>(totalSamples);
            float[] stereoChunk = new float[512 * 2];
            for (int step = 0; step < 20; step++)
            {
                Array.Fill(stereoChunk, 1.0f);
                proxy.ReadAudioFilterSamples(stereoChunk, channels: 2);
                for (int f = 0; f < 512; f++)
                {
                    Assert.Equal(stereoChunk[f * 2], stereoChunk[f * 2 + 1], precision: 6);
                    if (drained.Count < totalSamples)
                    {
                        drained.Add(stereoChunk[f * 2]);
                    }
                    else
                    {
                        Assert.Equal(0f, stereoChunk[f * 2], precision: 6);
                    }
                }
            }

            Assert.Equal(0, proxy.BufferedSampleCount);
            Assert.True(proxy.IsBufferingForTest);
            Assert.Equal(totalSamples, drained.Count);
            for (int i = 0; i < totalSamples; i++)
            {
                Assert.Equal(input[i], drained[i], precision: 5);
            }

            // Next transmission starts fresh with zero ghost samples
            float[] nextFrame = new float[TttConstants.VoiceFrameSamples];
            Array.Fill(nextFrame, 0.77f);
            proxy.EnqueuePcmForTest(nextFrame, nextFrame.Length);
            proxy.NotifyEndOfTransmission();

            float[] verifyChunk = new float[64 * 2];
            Array.Fill(verifyChunk, 1.0f);
            proxy.ReadAudioFilterSamples(verifyChunk, channels: 2);
            Assert.Equal(0.77f, verifyChunk[0], precision: 5);
        }

        [Fact]
        public void SpatialSpeakerProxy_TwentyFrameBurst_SelfHealsConsumerLagTo60msOrLess()
        {
            SpatialSpeakerProxy proxy = SpatialSpeakerProxy.CreateForTest();
            const int burstSamples = TttConstants.VoiceFrameSamples * 20; // 19200 samples (400ms)

            float[] burst = new float[burstSamples];
            for (int i = 0; i < burstSamples; i++)
            {
                burst[i] = 0.5f;
            }

            proxy.EnqueuePcmForTest(burst, burstSamples);
            Assert.Equal(burstSamples, proxy.BufferedSampleCount);

            // One filter callback reads 256 mono frames; burst trim first advances read to <= 2880 samples (60ms)
            float[] outBuf = new float[256];
            Array.Fill(outBuf, 1.0f);
            proxy.ReadAudioFilterSamples(outBuf, channels: 1);

            Assert.True(proxy.BufferedSampleCount <= TttConstants.VoiceFrameSamples * 3,
                $"Expected buffered samples <= 2880 (60ms), got {proxy.BufferedSampleCount}.");
            Assert.Equal(TttConstants.VoiceFrameSamples * 3 - 256, proxy.BufferedSampleCount);
        }

        [Fact]
        public void UdpVoiceServer_ReplayProtectionRateLimitAndIdleListenerExpiry()
        {
            using var server = new UdpVoiceServer
            {
                ProximityMaxMeters = 30.0f,
                MaxPacketsPerSecond = 80
            };

            const ulong speakerSteam = 9001UL;
            const ulong listenerSteam = 9002UL;
            const ulong speakerToken = 0x123456789ABCDEF0UL;
            const ulong listenerToken = 0x0FEDCBA987654321UL;
            const uint speakerId = 101U;
            const uint listenerId = 202U;

            server.SetRoundPhase(RoundPhase.Active);
            server.UpdateClientState(speakerSteam, speakerToken, speakerId, isAlive: true, TttRole.Innocent, 0f, 0f, 0f);
            server.UpdateClientState(listenerSteam, listenerToken, listenerId, isAlive: true, TttRole.Innocent, 5f, 0f, 0f);

            var legitSpeakerEp = new IPEndPoint(IPAddress.Loopback, 40001);
            var spoofSpeakerEp = new IPEndPoint(IPAddress.Loopback, 49999);
            var listenerEp = new IPEndPoint(IPAddress.Loopback, 40002);

            long t0 = TimeSpan.FromSeconds(1000).Ticks;

            // Register listener and speaker via HELLO
            byte[] listenerHello = MakeVoicePacket(UdpVoiceServer.PacketTypeHello, VoiceChannel.Proximity, listenerToken, listenerId, 0U, 0);
            Assert.True(server.EvaluateIncomingPacketForTest(listenerHello, listenerEp, t0, out _));

            // 1. Legitimate voice packet seq=10 sets speaker endpoint and relays to listener
            byte[] pkt10 = MakeVoicePacket(UdpVoiceServer.PacketTypeVoice, VoiceChannel.Proximity, speakerToken, speakerId, 10U, 16);
            Assert.True(server.EvaluateIncomingPacketForTest(pkt10, legitSpeakerEp, t0, out var targets1));
            Assert.Single(targets1);
            Assert.Equal(listenerEp, targets1[0]);
            Assert.Equal(legitSpeakerEp, server.GetClientEndPointForTest(speakerSteam));

            // 2. Replayed/stale sequence (seq=10 and seq=9) from spoofed endpoint MUST be dropped and MUST NOT hijack speaker.EndPoint
            byte[] spoofReplay = MakeVoicePacket(UdpVoiceServer.PacketTypeVoice, VoiceChannel.Proximity, speakerToken, speakerId, 10U, 16);
            Assert.False(server.EvaluateIncomingPacketForTest(spoofReplay, spoofSpeakerEp, t0 + TimeSpan.FromMilliseconds(20).Ticks, out var spoofTargets1));
            Assert.Empty(spoofTargets1);
            Assert.Equal(legitSpeakerEp, server.GetClientEndPointForTest(speakerSteam));

            byte[] spoofStale = MakeVoicePacket(UdpVoiceServer.PacketTypeVoice, VoiceChannel.Proximity, speakerToken, speakerId, 9U, 16);
            Assert.False(server.EvaluateIncomingPacketForTest(spoofStale, spoofSpeakerEp, t0 + TimeSpan.FromMilliseconds(40).Ticks, out var spoofTargets2));
            Assert.Empty(spoofTargets2);
            Assert.Equal(legitSpeakerEp, server.GetClientEndPointForTest(speakerSteam));

            // 3. Flooding > 80 packets/sec within the same 1s window drops excess packets
            long floodBase = t0 + TimeSpan.FromSeconds(5).Ticks;
            int acceptedInWindow = 0;
            int droppedInWindow = 0;
            for (uint seq = 100; seq < 200; seq++)
            {
                byte[] pkt = MakeVoicePacket(UdpVoiceServer.PacketTypeVoice, VoiceChannel.Proximity, speakerToken, speakerId, seq, 12);
                if (server.EvaluateIncomingPacketForTest(pkt, legitSpeakerEp, floodBase + seq, out _))
                {
                    acceptedInWindow++;
                }
                else
                {
                    droppedInWindow++;
                }
            }

            Assert.Equal(80, acceptedInWindow);
            Assert.Equal(20, droppedInWindow);

            // 4. Listener idle (> 30s since LastSeenTicks) receives 0 relayed bytes
            long afterIdle = t0 + TimeSpan.FromSeconds(35).Ticks;
            byte[] afterIdlePkt = MakeVoicePacket(UdpVoiceServer.PacketTypeVoice, VoiceChannel.Proximity, speakerToken, speakerId, 300U, 16);
            Assert.True(server.EvaluateIncomingPacketForTest(afterIdlePkt, legitSpeakerEp, afterIdle, out var idleTargets));
            Assert.Empty(idleTargets);
        }

        [Theory]
        [InlineData("/die", RoundPhase.Prep, true, true)]
        [InlineData("/DIE", RoundPhase.Active, true, true)]
        [InlineData("/die", RoundPhase.Active, false, true)]
        [InlineData("/die", RoundPhase.Wait, true, false)]
        [InlineData("/die", RoundPhase.Post, true, false)]
        [InlineData("/sit", RoundPhase.Active, false, true)]
        [InlineData("/wave", RoundPhase.Active, false, true)]
        [InlineData("/sit", RoundPhase.Active, true, false)]
        [InlineData("/wave", RoundPhase.Active, true, false)]
        [InlineData("/t hello", RoundPhase.Active, true, false)]
        [InlineData("hello", RoundPhase.Active, false, false)]
        public void IsBlockedSlashCommand_BlocksDieInRoundAndDeadEmotes(
            string text,
            RoundPhase phase,
            bool isAlive,
            bool expectedBlocked)
        {
            Assert.Equal(expectedBlocked, VoiceRouter.IsBlockedSlashCommand(text, phase, isAlive));
        }

        [Theory]
        [InlineData("/t", true)]
        [InlineData("/T strike now", true)]
        [InlineData("  /t flanking west  ", true)]
        [InlineData("/team nope", false)]
        [InlineData("hello /t world", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsTraitorChatCommand_DetectsExactPrefix(string? raw, bool expected)
        {
            Assert.Equal(expected, VoiceRouter.IsTraitorChatCommand(raw));
        }

        [Fact]
        public void EvaluateRouteFast_MatchesEvaluateRouteAcrossAllStates()
        {
            var phases = new[] { RoundPhase.Wait, RoundPhase.Prep, RoundPhase.Active, RoundPhase.Post };
            var bools = new[] { true, false };
            var roles = new[] { TttRole.None, TttRole.Innocent, TttRole.Detective, TttRole.Traitor };
            var channels = new[] { VoiceChannel.Proximity, VoiceChannel.TraitorRadio, VoiceChannel.Spectator };
            var distances = new[] { 0f, 10f, 29.99f, 30.0f, 30.01f, 150f, -1f, float.NaN, float.PositiveInfinity };
            const float maxProx = 30.0f;
            const float maxProxSq = maxProx * maxProx;

            foreach (var phase in phases)
            foreach (var speakerAlive in bools)
            foreach (var speakerRole in roles)
            foreach (var channel in channels)
            foreach (var listenerAlive in bools)
            foreach (var listenerRole in roles)
            foreach (var dist in distances)
            {
                float distSq = (dist < 0f || float.IsNaN(dist) || float.IsInfinity(dist))
                    ? dist
                    : dist * dist;

                VoiceRouteDecision expected = VoiceRouter.EvaluateRoute(new VoiceRouteQuery(
                    phase,
                    speakerAlive,
                    speakerRole,
                    channel,
                    listenerAlive,
                    listenerRole,
                    dist,
                    maxProx));

                VoiceRouteResult fast = VoiceRouter.EvaluateRouteFast(
                    phase,
                    speakerAlive,
                    speakerRole,
                    channel,
                    listenerAlive,
                    listenerRole,
                    distSq,
                    maxProxSq);

                Assert.Equal(expected.Deliver, fast.Deliver);
                Assert.Equal(expected.DeliveredChannel, fast.OutboundChannel);
                Assert.Equal(expected.IsSpatial3D, fast.IsSpatial3D);
            }
        }

        [Fact]
        public void UdpVoiceServer_RemoveClient_InvalidatesSessionTokenAndStopsRelay()
        {
            using var server = new UdpVoiceServer
            {
                ProximityMaxMeters = 30.0f,
                MaxPacketsPerSecond = 80
            };

            const ulong speakerSteam = 8001UL;
            const ulong listenerSteam = 8002UL;
            const ulong speakerToken = 0x1111222233334444UL;
            const ulong listenerToken = 0x5555666677778888UL;
            const uint speakerId = 11U;
            const uint listenerId = 22U;

            server.SetRoundPhase(RoundPhase.Active);
            server.UpdateClientState(speakerSteam, speakerToken, speakerId, isAlive: true, TttRole.Innocent, 0f, 0f, 0f);
            server.UpdateClientState(listenerSteam, listenerToken, listenerId, isAlive: true, TttRole.Innocent, 4f, 0f, 0f);

            var speakerEp = new IPEndPoint(IPAddress.Loopback, 41001);
            var listenerEp = new IPEndPoint(IPAddress.Loopback, 41002);
            long t0 = TimeSpan.FromSeconds(500).Ticks;

            // Both clients authenticate via HELLO; speaker relays to listener
            byte[] speakerHello = MakeVoicePacket(UdpVoiceServer.PacketTypeHello, VoiceChannel.Proximity, speakerToken, speakerId, 0U, 0);
            byte[] listenerHello = MakeVoicePacket(UdpVoiceServer.PacketTypeHello, VoiceChannel.Proximity, listenerToken, listenerId, 0U, 0);
            Assert.True(server.EvaluateIncomingPacketForTest(speakerHello, speakerEp, t0, out _));
            Assert.True(server.EvaluateIncomingPacketForTest(listenerHello, listenerEp, t0, out _));

            byte[] pkt1 = MakeVoicePacket(UdpVoiceServer.PacketTypeVoice, VoiceChannel.Proximity, speakerToken, speakerId, 1U, 16);
            Assert.True(server.EvaluateIncomingPacketForTest(pkt1, speakerEp, t0 + 1000, out var targetsBefore));
            Assert.Single(targetsBefore);
            Assert.Equal(listenerEp, targetsBefore[0]);

            // Disconnect listener -> token invalidated, endpoint cleared, zero relayed voice bytes
            server.RemoveClient(listenerSteam);
            Assert.Null(server.GetClientEndPointForTest(listenerSteam));

            byte[] staleListenerHello = MakeVoicePacket(UdpVoiceServer.PacketTypeHello, VoiceChannel.Proximity, listenerToken, listenerId, 0U, 0);
            Assert.False(server.EvaluateIncomingPacketForTest(staleListenerHello, listenerEp, t0 + 2000, out _));

            byte[] staleListenerVoice = MakeVoicePacket(UdpVoiceServer.PacketTypeVoice, VoiceChannel.Proximity, listenerToken, listenerId, 1U, 16);
            Assert.False(server.EvaluateIncomingPacketForTest(staleListenerVoice, listenerEp, t0 + 3000, out _));

            byte[] pkt2 = MakeVoicePacket(UdpVoiceServer.PacketTypeVoice, VoiceChannel.Proximity, speakerToken, speakerId, 2U, 16);
            Assert.True(server.EvaluateIncomingPacketForTest(pkt2, speakerEp, t0 + 4000, out var targetsAfter));
            Assert.Empty(targetsAfter);

            // Disconnect speaker -> speaker's old session token can no longer send HELLO or voice
            server.RemoveClient(speakerSteam);
            Assert.False(server.EvaluateIncomingPacketForTest(speakerHello, speakerEp, t0 + 5000, out _));
            byte[] pkt3 = MakeVoicePacket(UdpVoiceServer.PacketTypeVoice, VoiceChannel.Proximity, speakerToken, speakerId, 3U, 16);
            Assert.False(server.EvaluateIncomingPacketForTest(pkt3, speakerEp, t0 + 6000, out _));
        }

        private static byte[] MakeVoicePacket(byte type, VoiceChannel channel, ulong token, uint speakerId, uint seq, int payloadBytes)
        {
            byte[] buf = new byte[UdpVoiceServer.HeaderSize + payloadBytes];
            buf[0] = UdpVoiceServer.MagicByte0;
            buf[1] = UdpVoiceServer.MagicByte1;
            buf[2] = type;
            buf[3] = (byte)channel;
            UdpVoiceServer.WriteUInt64LE(buf, 4, token);
            UdpVoiceServer.WriteUInt32LE(buf, 12, speakerId);
            UdpVoiceServer.WriteUInt32LE(buf, 16, seq);
            buf[20] = 0;
            for (int i = 0; i < payloadBytes; i++)
            {
                buf[UdpVoiceServer.HeaderSize + i] = (byte)(i + 1);
            }

            return buf;
        }
    }
}
