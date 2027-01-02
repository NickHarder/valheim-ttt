#nullable enable
using System;
using System.Collections.Generic;
using ValheimTTT.Arena;
using ValheimTTT.Combat;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.Server;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class AiRealismAndSocialParityTests
    {
        private static readonly HashSet<string> ExpectedFemaleNorseNames =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Freya",
                "Astrid",
                "Sigrid",
                "Ingrid",
                "Helga",
                "Brynja",
                "Yrsa",
                "Signe"
            };

        [Fact]
        public void ComputeSocialSteeringAndSeparation_EnforcesPersonalSpacePlayerDoorwayYieldAndRightHandPassing()
        {
            const ulong selfId = 0xB070_0000_0000_0001UL;
            const ulong otherBotId = 0xB070_0000_0000_0002UL;
            const ulong humanPlayerId = 76561198012345678UL;

            // 1. Personal-space hard separation floor (>= 1.40m non-combat) when overlapping within 0.80m of another bot.
            var closeBot = new[]
            {
                new SocialNeighborSample(otherBotId, posX: 0f, posY: 0f, posZ: 0.80f, velX: 0f, velZ: 0f, isBot: true)
            };
            SocialSteeringResult closeRes = TttGroundedBotNavMath.ComputeSocialSteeringAndSeparation(
                selfId, 0f, 0f, 0f, desiredDirX: 0f, desiredDirZ: 1f, selfSpeed: 3.2f, closeBot);
            Assert.True(closeRes.AppliedAvoidance);
            Assert.False(closeRes.YieldedToPlayer);
            float postSepX = 0f + closeRes.PushX;
            float postSepZ = 0f + closeRes.PushZ;
            float postSepDist = (float)Math.Sqrt((postSepX - 0f) * (postSepX - 0f) + (postSepZ - 0.80f) * (postSepZ - 0.80f));
            Assert.True(postSepDist >= TttGroundedBotNavMath.HardSeparationFloorMeters - 0.001f,
                $"Expected hard separation floor >= 1.40m after push, got {postSepDist:F3}m.");

            // 2. Real human player doorway yield: slows to 0.55x speed & yields right when within 1.45m of a human player.
            var closeHuman = new[]
            {
                new SocialNeighborSample(humanPlayerId, posX: 0f, posY: 0f, posZ: 1.25f, velX: 0f, velZ: -1.5f, isBot: false)
            };
            SocialSteeringResult yieldRes = TttGroundedBotNavMath.ComputeSocialSteeringAndSeparation(
                selfId, 0f, 0f, 0f, desiredDirX: 0f, desiredDirZ: 1f, selfSpeed: 3.2f, closeHuman);
            Assert.True(yieldRes.AppliedAvoidance);
            Assert.True(yieldRes.YieldedToPlayer);
            Assert.Equal(TttGroundedBotNavMath.PlayerDoorwayYieldSpeedMultiplier, yieldRes.SpeedMultiplier, precision: 3);
            Assert.True(yieldRes.DirX > 0.1f, $"Expected right-hand sidestep (+X) around doorway player, got DirX={yieldRes.DirX:F3}.");

            // 3. Predictive right-hand passing (1.55m..4.2m, tCpa in [0, 1.6s], dCpa < 1.50m) for head-on approaches.
            var headOnForA = new[]
            {
                new SocialNeighborSample(otherBotId, posX: 0f, posY: 0f, posZ: 3.2f, velX: 0f, velZ: -3.2f, isBot: true)
            };
            SocialSteeringResult passA = TttGroundedBotNavMath.ComputeSocialSteeringAndSeparation(
                selfId, 0f, 0f, 0f, desiredDirX: 0f, desiredDirZ: 1f, selfSpeed: 3.2f, headOnForA);
            Assert.True(passA.AppliedAvoidance);
            Assert.True(passA.DirX > 0.15f, $"Bot A heading +Z must steer right (+X) on head-on approach; got DirX={passA.DirX:F3}.");

            var headOnForB = new[]
            {
                new SocialNeighborSample(selfId, posX: 0f, posY: 0f, posZ: 0f, velX: 0f, velZ: 3.2f, isBot: true)
            };
            SocialSteeringResult passB = TttGroundedBotNavMath.ComputeSocialSteeringAndSeparation(
                otherBotId, 0f, 0f, 3.2f, desiredDirX: 0f, desiredDirZ: -1f, selfSpeed: 3.2f, headOnForB);
            Assert.True(passB.AppliedAvoidance);
            Assert.True(passB.DirX < -0.15f, $"Bot B heading -Z must steer to its own right (-X) on head-on approach; got DirX={passB.DirX:F3}.");

            // 4. Soft-suspicion widens passing clearance by +0.7m (passes at 1.9m lateral offset that would otherwise be ignored).
            var neutralPasser = new[]
            {
                new SocialNeighborSample(otherBotId, posX: 1.85f, posY: 0f, posZ: 3.0f, velX: 0f, velZ: -2.0f, isBot: true, isSoftSuspicious: false)
            };
            var softSuspectPasser = new[]
            {
                new SocialNeighborSample(otherBotId, posX: 1.85f, posY: 0f, posZ: 3.0f, velX: 0f, velZ: -2.0f, isBot: true, isSoftSuspicious: true)
            };
            SocialSteeringResult neutralRes = TttGroundedBotNavMath.ComputeSocialSteeringAndSeparation(
                selfId, 0f, 0f, 0f, desiredDirX: 0f, desiredDirZ: 1f, selfSpeed: 3.2f, neutralPasser);
            SocialSteeringResult suspectRes = TttGroundedBotNavMath.ComputeSocialSteeringAndSeparation(
                selfId, 0f, 0f, 0f, desiredDirX: 0f, desiredDirZ: 1f, selfSpeed: 3.2f, softSuspectPasser);
            Assert.False(neutralRes.AppliedAvoidance);
            Assert.True(suspectRes.AppliedAvoidance);

            // 5. Neighbors on another floor (|dy| > 2.2m) or active melee targets are ignored.
            var ignoredNeighbors = new[]
            {
                new SocialNeighborSample(otherBotId, posX: 0f, posY: 4.0f, posZ: 0.5f, velX: 0f, velZ: 0f, isBot: true),
                new SocialNeighborSample(humanPlayerId, posX: 0f, posY: 0f, posZ: 0.5f, velX: 0f, velZ: 0f, isBot: false, isMeleeTarget: true)
            };
            SocialSteeringResult ignoredRes = TttGroundedBotNavMath.ComputeSocialSteeringAndSeparation(
                selfId, 0f, 0f, 0f, desiredDirX: 0f, desiredDirZ: 1f, selfSpeed: 3.2f, ignoredNeighbors);
            Assert.False(ignoredRes.AppliedAvoidance);
            Assert.Equal(1.0f, ignoredRes.SpeedMultiplier, precision: 3);
        }

        [Fact]
        public void FemaleNorseBotNames_ResolveModelIndex1AndEmptyBeardAcrossAll16VikingBotNames()
        {
            IReadOnlyList<string> allNames = TttBotManager.GetVikingBotNames();
            Assert.Equal(16, allNames.Count);

            int femaleCount = 0;
            int maleCount = 0;
            var seenCapes = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < allNames.Count; i++)
            {
                string name = allNames[i];
                ulong botSteamId = TttBotManager.ComputeBotSteamId(Math.Min(TttBotManager.MaxBots, i + 1));
                VikingVisualCloneFactory.BotAppearanceProfile profile =
                    VikingVisualCloneFactory.ResolveDeterministicBotAppearance(botSteamId, name, isDraugrThrall: false);

                if (!string.IsNullOrEmpty(profile.ShoulderPrefab))
                {
                    seenCapes.Add(profile.ShoulderPrefab);
                }

                if (ExpectedFemaleNorseNames.Contains(name))
                {
                    femaleCount++;
                    Assert.True(VikingVisualCloneFactory.IsFemaleNorseBotName(name));
                    Assert.Equal(1, profile.ModelIndex);
                    Assert.Equal(string.Empty, profile.BeardPrefab);
                }
                else
                {
                    maleCount++;
                    Assert.False(VikingVisualCloneFactory.IsFemaleNorseBotName(name));
                    Assert.Equal(0, profile.ModelIndex);
                    Assert.False(string.IsNullOrWhiteSpace(profile.BeardPrefab));
                }

                // When botName is omitted for indices 1..15, SteamId auto-resolves the exact same gender/beard parity.
                if (i < TttBotManager.MaxBots)
                {
                    VikingVisualCloneFactory.BotAppearanceProfile byIdOnly =
                        VikingVisualCloneFactory.ResolveDeterministicBotAppearance(botSteamId, botName: null, isDraugrThrall: false);
                    Assert.Equal(profile.ModelIndex, byIdOnly.ModelIndex);
                    Assert.Equal(profile.BeardPrefab, byIdOnly.BeardPrefab);
                }
            }

            Assert.Equal(8, femaleCount);
            Assert.Equal(8, maleCount);

            // Verify expanded weapon fallback diversity while keeping existing contract intact.
            Assert.Equal("SwordIron", VikingVisualCloneFactory.SelectVanillaWeaponFallback("TTT_IronSword"));
            Assert.Equal("AxeBronze", VikingVisualCloneFactory.SelectVanillaWeaponFallback("TTT_RaiderAxe"));
            Assert.Equal("MaceIron", VikingVisualCloneFactory.SelectVanillaWeaponFallback("TTT_Crowbar"));
            Assert.Equal("SpearBronze", VikingVisualCloneFactory.SelectVanillaWeaponFallback("TTT_SkirmishSpear"));
            Assert.Equal("AtgeirBronze", VikingVisualCloneFactory.SelectVanillaWeaponFallback("TTT_RuneAtgeir"));
            Assert.Equal("BowHuntsman", VikingVisualCloneFactory.SelectVanillaWeaponFallback("TTT_HuntsmanBow"));
            Assert.Equal("CrossbowArbalest", VikingVisualCloneFactory.SelectVanillaWeaponFallback("TTT_Arbalest"));
        }

        [Fact]
        public void AnimationDesyncSeeds_ProduceDiverseCadenceAndDistinctPhaseOffsetsAcross12Bots()
        {
            var cadenceValues = new List<float>(12);
            var phaseSeeds = new List<float>(12);

            for (int i = 1; i <= 12; i++)
            {
                ulong sid = TttBotManager.ComputeBotSteamId(i);
                float cadence = VikingVisualCloneFactory.ComputeDeterministicStrideCadenceScale(sid);
                float phase = VikingVisualCloneFactory.ComputeDeterministicPhaseSeed01(sid);

                Assert.InRange(cadence, 0.94f, 1.06f);
                Assert.InRange(phase, 0.0f, 1.0f);

                // Deterministic repeat call matches identically.
                Assert.Equal(cadence, VikingVisualCloneFactory.ComputeDeterministicStrideCadenceScale(sid));
                Assert.Equal(phase, VikingVisualCloneFactory.ComputeDeterministicPhaseSeed01(sid));

                cadenceValues.Add(cadence);
                phaseSeeds.Add(phase);
            }

            // All 12 bots must have distinct phase offsets and varied stride cadences.
            for (int a = 0; a < phaseSeeds.Count; a++)
            {
                for (int b = a + 1; b < phaseSeeds.Count; b++)
                {
                    Assert.True(Math.Abs(phaseSeeds[a] - phaseSeeds[b]) > 0.01f,
                        $"Bots {a + 1} and {b + 1} collided on animation PhaseSeed01 ({phaseSeeds[a]:F4} vs {phaseSeeds[b]:F4}).");
                }
            }

            var distinctCadences = new HashSet<int>();
            for (int i = 0; i < cadenceValues.Count; i++)
            {
                distinctCadences.Add((int)Math.Round(cadenceValues[i] * 1000f));
            }
            Assert.True(distinctCadences.Count >= 10, $"Expected >= 10 distinct stride cadences across 12 bots, got {distinctCadences.Count}.");
        }

        [Fact]
        public void BotSyncEntry_HealthBracketRoundTripAndTruncatedLegacyPacketDecodeCleanly()
        {
            var entries = new List<BotSyncEntry>
            {
                new BotSyncEntry
                {
                    SteamId = TttBotManager.ComputeBotSteamId(1),
                    BotIndex = 1,
                    Name = "Erik",
                    PosX = 12.5f,
                    PosY = 5601f,
                    PosZ = -8.25f,
                    Yaw = 145f,
                    IsMoving = true,
                    IsAlive = true,
                    WeaponPrefab = "TTT_HuntsmanBow",
                    IsCryoSlowed = false,
                    AttackPulse = 3,
                    HurtPulse = 1,
                    IsDraugrThrall = false,
                    EmoteCode = TttBotManager.EmoteWave,
                    HealthBracket = (byte)HealthBracket.Hurt
                },
                new BotSyncEntry
                {
                    SteamId = TttBotManager.ComputeBotSteamId(2),
                    BotIndex = 2,
                    Name = "Freya",
                    PosX = -4.0f,
                    PosY = 5601f,
                    PosZ = 6.5f,
                    Yaw = 270f,
                    IsMoving = false,
                    IsAlive = true,
                    WeaponPrefab = "TTT_Arbalest",
                    IsCryoSlowed = true,
                    AttackPulse = 0,
                    HurtPulse = 4,
                    IsDraugrThrall = false,
                    EmoteCode = TttBotManager.EmoteKneel,
                    HealthBracket = (byte)HealthBracket.NearDeath
                }
            };

            // 1. Full payload round-trip preserves HealthBracket and all existing fields.
            byte[] fullBytes = UnicastRpcBus.SerializeBotSyncStream(entries, includeHealthBracket: true);
            List<BotSyncEntry> decoded = UnicastRpcBus.DeserializeBotSyncStream(fullBytes);
            Assert.Equal(2, decoded.Count);
            Assert.Equal((byte)HealthBracket.Hurt, decoded[0].HealthBracket);
            Assert.Equal((byte)HealthBracket.NearDeath, decoded[1].HealthBracket);
            Assert.Equal(TttBotManager.EmoteWave, decoded[0].EmoteCode);
            Assert.Equal(TttBotManager.EmoteKneel, decoded[1].EmoteCode);

            // 2. Legacy single-entry payload missing trailing HealthBracket byte decodes safely with HealthBracket == 0.
            byte[] legacySingleBytes = UnicastRpcBus.SerializeBotSyncStream(new[] { entries[0] }, includeHealthBracket: false);
            List<BotSyncEntry> decodedLegacy = UnicastRpcBus.DeserializeBotSyncStream(legacySingleBytes);
            Assert.Single(decodedLegacy);
            Assert.Equal(entries[0].SteamId, decodedLegacy[0].SteamId);
            Assert.Equal(entries[0].EmoteCode, decodedLegacy[0].EmoteCode);
            Assert.Equal((byte)HealthBracket.Healthy, decodedLegacy[0].HealthBracket);

            // 3. Fuzz/truncated payload missing last 3 trailing bytes still decodes cleanly without throwing.
            byte[] truncated = new byte[Math.Max(0, legacySingleBytes.Length - 3)];
            Array.Copy(legacySingleBytes, truncated, truncated.Length);
            List<BotSyncEntry> decodedTruncated = UnicastRpcBus.DeserializeBotSyncStream(truncated);
            Assert.Single(decodedTruncated);
            Assert.Equal(entries[0].SteamId, decodedTruncated[0].SteamId);
            Assert.Equal((byte)0, decodedTruncated[0].HealthBracket);

            // 4. TttBotManager.BuildBotSyncEntries computes exact CombatMath health brackets.
            var fsm = new RoundStateMachine { SuppressNetworkCalls = true };
            fsm.Settings.MinPlayers = 4;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Initialize();
            var bots = new TttBotManager();
            bots.SpawnBotSessionsForTest(fsm, 4);
            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            fsm.Sessions[ids[0]].ShadowHp = 100f; // Healthy
            fsm.Sessions[ids[1]].ShadowHp = 78f;  // Hurt
            fsm.Sessions[ids[2]].ShadowHp = 52f;  // Wounded
            fsm.Sessions[ids[3]].ShadowHp = 12f;  // NearDeath

            List<BotSyncEntry> built = bots.BuildBotSyncEntries(fsm);
            Assert.Equal((byte)HealthBracket.Healthy, built[0].HealthBracket);
            Assert.Equal((byte)HealthBracket.Hurt, built[1].HealthBracket);
            Assert.Equal((byte)HealthBracket.Wounded, built[2].HealthBracket);
            Assert.Equal((byte)HealthBracket.NearDeath, built[3].HealthBracket);
        }

        [Fact]
        public void SpatialEmoteAntiEcho_PreventsDuplicateEmotesWithin8Point5Meters()
        {
            var fsm = new RoundStateMachine { SuppressNetworkCalls = true };
            fsm.Settings.MinPlayers = 4;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Initialize();

            var bots = new TttBotManager();
            bots.SpawnBotSessionsForTest(fsm, 3);
            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong bot1 = ids[0];
            ulong bot2Near = ids[1];
            ulong bot3Far = ids[2];

            fsm.SimulatedWorldTime = 20f;
            fsm.SetPlayerPositionForTest(bot1, 0f, 5601f, 0f);
            fsm.SetPlayerPositionForTest(bot2Near, 4.5f, 5601f, 0f);  // within 8.5m
            fsm.SetPlayerPositionForTest(bot3Far, 14.0f, 5601f, 0f);  // outside 8.5m

            // Sync agent positions with a tiny tick.
            bots.StepBotWaypointsForTest(fsm, 0.01f);

            // Bot 1 starts playing EmoteCheer for 3.0s.
            bots.SetBotEmoteForTest(bot1, TttBotManager.EmoteCheer, now: 20f, durationSec: 3.0f);

            Assert.True(bots.HasNearbyBotPlayingEmote(bot2Near, TttBotManager.EmoteCheer, radiusMeters: 8.5f, now: 20.5f));
            Assert.False(bots.HasNearbyBotPlayingEmote(bot3Far, TttBotManager.EmoteCheer, radiusMeters: 8.5f, now: 20.5f));

            // Bot 2 offered [Cheer, Dance] must avoid echoing Cheer and pick Dance.
            byte pickedNear = bots.TrySelectNonEchoingEmoteForTest(
                bot2Near,
                new[] { TttBotManager.EmoteCheer, TttBotManager.EmoteDance },
                radiusMeters: 8.5f,
                now: 20.5f);
            Assert.Equal(TttBotManager.EmoteDance, pickedNear);

            // Bot 2 offered ONLY [Cheer] suppresses echo cleanly (EmoteNone).
            byte suppressed = bots.TrySelectNonEchoingEmoteForTest(
                bot2Near,
                new[] { TttBotManager.EmoteCheer },
                radiusMeters: 8.5f,
                now: 20.5f);
            Assert.Equal(TttBotManager.EmoteNone, suppressed);

            // Bot 3 outside 8.5m is allowed to play Cheer.
            byte pickedFar = bots.TrySelectNonEchoingEmoteForTest(
                bot3Far,
                new[] { TttBotManager.EmoteCheer },
                radiusMeters: 8.5f,
                now: 20.5f);
            Assert.Equal(TttBotManager.EmoteCheer, pickedFar);
        }

        [Fact]
        public void BotBlueprintNavigationIndex_EmitsDivinerStandOffInspectionPointsOutsideTesterChamber()
        {
            ArenaDefinition fjordKeep = BlueprintArenaLoader.LoadArena("FjordKeep");
            BotBlueprintNavigationIndex nav = BotBlueprintNavigationIndex.Build(fjordKeep, 0f, 5600f, 0f);

            Assert.NotEmpty(nav.DivinerInspectionPoints);
            TesterEntityDef tester = fjordKeep.Testers[0];
            BotBlueprintNavigationIndex.DivinerInspectionPoint pt = nav.DivinerInspectionPoints[0];

            float dx = pt.StandX - tester.X;
            float dz = pt.StandZ - tester.Z;
            float distFromTester = (float)Math.Sqrt(dx * dx + dz * dz);
            Assert.True(distFromTester > tester.Radius,
                $"Expected Diviner stand-off point outside Tester radius {tester.Radius:F2}m, got {distFromTester:F2}m.");
            Assert.True(nav.HasWalkableSupport(pt.StandX, pt.StandY, pt.StandZ));
            Assert.False(nav.HitsSolidWall(pt.StandX, pt.StandY, pt.StandZ));
        }
    }
}
