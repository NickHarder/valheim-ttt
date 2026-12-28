using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.Server;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class RoleAndKarmaTests
    {
        [Theory]
        [InlineData(0, 0, 0)]
        [InlineData(2, 1, 0)]
        [InlineData(4, 1, 0)]
        [InlineData(7, 1, 0)]
        [InlineData(8, 2, 1)]
        [InlineData(10, 2, 1)]
        [InlineData(12, 3, 1)]
        [InlineData(16, 4, 2)]
        public void ComputeRoleCounts_FollowsTraitorAndDetectiveRatios(
            int playerCount,
            int expectedTraitors,
            int expectedDetectives)
        {
            (int traitors, int detectives) = RoleAssigner.ComputeRoleCounts(playerCount);
            Assert.Equal(expectedTraitors, traitors);
            Assert.Equal(expectedDetectives, detectives);
        }

        [Fact]
        public void AssignRoles_EnforcesDetectiveMinKarmaGate()
        {
            var players = new List<PlayerSessionState>();
            for (int i = 0; i < 8; i++)
            {
                players.Add(new PlayerSessionState
                {
                    SteamId = 76561198000000000UL + (ulong)i,
                    PlayerName = $"Player{i}",
                    Karma = i == 7 ? 850 : 599 // Only Player7 meets Karma >= 600
                });
            }

            // Use deterministic RNG that cycles smoothly
            int step = 0;
            double[] seq = { 0.05, 0.12, 0.50, 0.25, 0.75 };
            Dictionary<ulong, TttRole> roles = RoleAssigner.AssignRoles(
                players,
                rngNextDouble: () => seq[step++ % seq.Length]);

            Assert.Equal(2, roles.Values.Count(r => r == TttRole.Traitor));
            Assert.Equal(1, roles.Values.Count(r => r == TttRole.Detective));
            Assert.Equal(TttRole.Detective, roles[76561198000000007UL]);
        }

        [Fact]
        public void AssignRoles_ZeroEligibleKarma_FallsBackToHighestKarmaDetective()
        {
            var players = Enumerable.Range(0, 8)
                .Select(i => new PlayerSessionState
                {
                    SteamId = 1000UL + (ulong)i,
                    Karma = 300 + i * 25 // All < 600; max is 475 on SteamId 1007
                })
                .ToList();

            // Deterministic RNG picks first two players (1000, 1001) as Traitors
            Dictionary<ulong, TttRole> roles = RoleAssigner.AssignRoles(
                players,
                rngNextDouble: () => 0.0);

            Assert.Equal(2, roles.Values.Count(r => r == TttRole.Traitor));
            Assert.Equal(1, roles.Values.Count(r => r == TttRole.Detective));
            Assert.Equal(5, roles.Values.Count(r => r == TttRole.Innocent));

            ulong expectedDetective = players
                .Where(p => roles[p.SteamId] != TttRole.Traitor)
                .OrderByDescending(p => p.Karma)
                .First().SteamId;
            Assert.Equal(TttRole.Detective, roles[expectedDetective]);
        }

        [Fact]
        public void AssignRoles_TwoPlayersWithHighTraitorRatio_ClampsToOneTraitorOneInnocent()
        {
            var players = new List<PlayerSessionState>
            {
                new PlayerSessionState { SteamId = 5001UL, Karma = 1000 },
                new PlayerSessionState { SteamId = 5002UL, Karma = 1000 }
            };

            (int traitors, int detectives) = RoleAssigner.ComputeRoleCounts(2, traitorRatio: 0.95f);
            Assert.Equal(1, traitors);
            Assert.Equal(0, detectives);

            Dictionary<ulong, TttRole> roles = RoleAssigner.AssignRoles(
                players,
                traitorRatio: 0.95f,
                rngNextDouble: () => 0.1);

            Assert.Equal(1, roles.Values.Count(r => r == TttRole.Traitor));
            Assert.Equal(1, roles.Values.Count(r => r == TttRole.Innocent));
            Assert.Equal(0, roles.Values.Count(r => r == TttRole.Detective));
        }

        [Fact]
        public void AssignRoles_AntiRepeatWeighting_ReducesConsecutiveTraitorPicks()
        {
            var players = new List<PlayerSessionState>
            {
                new PlayerSessionState { SteamId = 1, Karma = 1000, RecentTraitorCount = 3 },
                new PlayerSessionState { SteamId = 2, Karma = 1000, RecentTraitorCount = 0 },
                new PlayerSessionState { SteamId = 3, Karma = 1000, RecentTraitorCount = 0 },
                new PlayerSessionState { SteamId = 4, Karma = 1000, RecentTraitorCount = 0 }
            };

            var rand = new Random(12345);
            int p1Traitors = 0;
            int p2Traitors = 0;
            const int trials = 1000;

            for (int i = 0; i < trials; i++)
            {
                Dictionary<ulong, TttRole> roles = RoleAssigner.AssignRoles(
                    players,
                    rngNextDouble: () => rand.NextDouble());

                if (roles[1] == TttRole.Traitor) p1Traitors++;
                if (roles[2] == TttRole.Traitor) p2Traitors++;
            }

            // Weight(1) = 1/7, Weight(2,3,4) = 1 each -> P(1) ~= 1 / (3 + 1/7) ~= 4.5%, P(2) ~= 31.8%
            Assert.True(p1Traitors < p2Traitors / 2,
                $"Expected repeat-weighted player 1 ({p1Traitors}) to be picked far less than player 2 ({p2Traitors}).");
        }

        [Theory]
        [InlineData(1000, 1.0f)]
        [InlineData(1200, 1.0f)]
        [InlineData(600, 0.6f)]
        [InlineData(500, 0.5f)]
        [InlineData(100, 0.5f)]
        [InlineData(0, 0.5f)]
        public void ComputeDamageScale_FollowsQuadraticCurveAndClamps(int karma, float expectedScale)
        {
            float scale = KarmaManager.ComputeDamageScale(karma);
            Assert.Equal(expectedScale, scale, precision: 3);
        }

        [Fact]
        public void ComputeDamageScale_CustomMaxKarma1200_ReturnsFullScaleAtMaxKarma()
        {
            Assert.Equal(1.0f, KarmaManager.ComputeDamageScale(1200, minKarma: 100, maxKarma: 1200), precision: 4);
            // At 1000 with maxKarma=1200: 1 - 0.0000025 * 200^2 = 0.90f
            Assert.Equal(0.90f, KarmaManager.ComputeDamageScale(1000, minKarma: 100, maxKarma: 1200), precision: 4);
        }

        [Theory]
        [InlineData(40f, 1000, 10)]
        [InlineData(100f, 1000, 25)]
        [InlineData(100f, 500, 12)]
        [InlineData(0f, 1000, 0)]
        public void ComputeDamagePenalty_ScalesWithDamageAndVictimKarma(float dmg, int victimKarma, int expected)
        {
            int actual = KarmaManager.ComputeDamagePenalty(dmg, victimKarma);
            Assert.Equal(expected, actual);
        }

        [Theory]
        [InlineData(TttRole.Innocent, TttRole.Innocent, true)]
        [InlineData(TttRole.Innocent, TttRole.Detective, true)]
        [InlineData(TttRole.Detective, TttRole.Innocent, true)]
        [InlineData(TttRole.Detective, TttRole.Detective, true)]
        [InlineData(TttRole.Traitor, TttRole.Traitor, true)]
        [InlineData(TttRole.Innocent, TttRole.Traitor, false)]
        [InlineData(TttRole.Detective, TttRole.Traitor, false)]
        [InlineData(TttRole.Traitor, TttRole.Innocent, false)]
        [InlineData(TttRole.Traitor, TttRole.Detective, false)]
        [InlineData(TttRole.None, TttRole.Innocent, false)]
        [InlineData(TttRole.Innocent, TttRole.None, false)]
        public void IsSameTeam_GroupsInnocentAndDetectiveTogether(TttRole a, TttRole b, bool expected)
        {
            Assert.Equal(expected, KarmaManager.IsSameTeam(a, b));
        }

        [Theory]
        [InlineData(TttRole.Innocent, TttRole.Innocent, 1000, -150)]
        [InlineData(TttRole.Innocent, TttRole.Detective, 1000, -150)]
        [InlineData(TttRole.Detective, TttRole.Innocent, 1000, -150)]
        [InlineData(TttRole.Detective, TttRole.Detective, 1000, -150)]
        [InlineData(TttRole.Traitor, TttRole.Traitor, 1000, -150)]
        [InlineData(TttRole.Innocent, TttRole.Traitor, 1000, 35)]
        [InlineData(TttRole.Detective, TttRole.Traitor, 1000, 35)]
        [InlineData(TttRole.Traitor, TttRole.Innocent, 1000, 35)]
        public void ComputeKillDelta_AppliesRdmPenaltyAndEnemyReward(
            TttRole attacker,
            TttRole victim,
            int victimKarma,
            int expectedDelta)
        {
            Assert.Equal(expectedDelta, KarmaManager.ComputeKillDelta(attacker, victim, victimKarma));
        }

        [Fact]
        public void KarmaManager_ClampAndJsonPersistenceRoundTrip()
        {
            Assert.Equal(100, KarmaManager.ClampKarma(25));
            Assert.Equal(1000, KarmaManager.ClampKarma(1500));
            Assert.Equal(745, KarmaManager.ClampKarma(745));

            string tempPath = Path.Combine(Path.GetTempPath(), $"valheimttt_karma_{Guid.NewGuid():N}.json");
            try
            {
                var mgr1 = new KarmaManager(tempPath);
                mgr1.SetKarma(76561198000000001UL, 820);
                int afterPenalty = mgr1.ApplyDelta(76561198000000001UL, -150);
                Assert.Equal(670, afterPenalty);
                mgr1.SetKarma(76561198000000002UL, 50); // clamped to 100
                mgr1.Save();

                var mgr2 = new KarmaManager(tempPath);
                mgr2.Load();
                Assert.Equal(670, mgr2.GetKarma(76561198000000001UL));
                Assert.Equal(100, mgr2.GetKarma(76561198000000002UL));
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
        }

        [Fact]
        public void KarmaManager_LoadClampsOutOfRangeJsonValues_AndAtomicSaveLeavesNoTempFile()
        {
            string tempPath = Path.Combine(Path.GetTempPath(), $"valheimttt_karma_clamp_{Guid.NewGuid():N}.json");
            string tmpArtifact = tempPath + ".tmp";
            try
            {
                File.WriteAllText(tempPath, "{\n  \"76561198000000010\": -500,\n  \"76561198000000011\": 99999,\n  \"76561198000000012\": 750\n}\n");

                var mgr = new KarmaManager(tempPath);
                mgr.Load(minKarma: 100, maxKarma: 1000);

                Assert.Equal(100, mgr.GetKarma(76561198000000010UL));
                Assert.Equal(1000, mgr.GetKarma(76561198000000011UL));
                Assert.Equal(750, mgr.GetKarma(76561198000000012UL));

                // Atomic save overwrites cleanly without leaving a .tmp file behind
                mgr.SetKarma(76561198000000012UL, 888);
                mgr.Save();
                Assert.True(File.Exists(tempPath));
                Assert.False(File.Exists(tmpArtifact));

                var reloaded = new KarmaManager(tempPath);
                reloaded.Load();
                Assert.Equal(888, reloaded.GetKarma(76561198000000012UL));
                Assert.Equal(100, reloaded.GetKarma(76561198000000010UL));
                Assert.Equal(1000, reloaded.GetKarma(76561198000000011UL));
            }
            finally
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
                if (File.Exists(tmpArtifact)) File.Delete(tmpArtifact);
            }
        }

        [Theory]
        [InlineData(0f, 120f)]
        [InlineData(10f, 95f)]
        [InlineData(20f, 70f)]
        [InlineData(36f, 30f)]
        [InlineData(80f, 30f)]
        [InlineData(-5f, 120f)]
        public void ComputeDnaLifetimeSeconds_MatchesDecayFormulaWith30sFloor(float distanceMeters, float expectedSeconds)
        {
            Assert.Equal(expectedSeconds, DnaTracker.ComputeDnaLifetimeSeconds(distanceMeters), precision: 3);
        }

        [Theory]
        [InlineData("Steam_76561198012345678", "76561198012345678")]
        [InlineData("steam_76561198012345678", "76561198012345678")]
        [InlineData("  Steam_76561198012345678  ", "76561198012345678")]
        [InlineData("76561198012345678", "76561198012345678")]
        [InlineData("", "")]
        [InlineData("   ", "")]
        [InlineData(null, "")]
        public void StripSteamPrefix_NormalizesPlatformUserIds(string? raw, string expected)
        {
            Assert.Equal(expected, SteamIdResolver.StripSteamPrefix(raw));
        }
    }
}
