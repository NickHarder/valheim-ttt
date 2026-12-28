using System;
using System.Collections.Generic;
using System.Linq;
using ValheimTTT.Core;
using ValheimTTT.Server;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class RoundFsmFuzzAndLifecycleTests
    {
        private static RoundStateMachine CreateTestFsm(
            int minPlayers = 4,
            float prepSeconds = 10f,
            float roundSeconds = 300f,
            float postSeconds = 10f,
            bool hasteEnabled = true,
            float hasteStart = 150f,
            float hastePerKill = 30f)
        {
            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = minPlayers;
            fsm.Settings.PrepSeconds = prepSeconds;
            fsm.Settings.RoundSeconds = roundSeconds;
            fsm.Settings.PostSeconds = postSeconds;
            fsm.Settings.HasteEnabled = hasteEnabled;
            fsm.Settings.HasteStartingSeconds = hasteStart;
            fsm.Settings.HasteSecondsPerKill = hastePerKill;
            fsm.Settings.HasteMaxSeconds = 300f;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Initialize();
            return fsm;
        }

        [Fact]
        public void Deterministic1000SeedFuzzer_ZeroExceptionsZeroStuckPhasesMonotonicRoundIds()
        {
            for (int seed = 1; seed <= 1000; seed++)
            {
                var rng = new Random(seed);
                var fsm = CreateTestFsm(
                    minPlayers: 3,
                    prepSeconds: 2.0f,
                    roundSeconds: 12.0f,
                    postSeconds: 2.0f,
                    hasteEnabled: (seed % 2) == 0,
                    hasteStart: 8.0f,
                    hastePerKill: 2.0f);

                fsm.RoleRngOverrideForTest = () => rng.NextDouble();
                fsm.ArenaRngOverrideForTest = rng;

                int lastRoundId = 0;
                ulong nextSteam = 76561199000000000UL + (ulong)(seed * 100);
                long nextPeer = 1000L;

                // Seed initial players
                int initialCount = rng.Next(2, 7);
                for (int i = 0; i < initialCount; i++)
                {
                    fsm.AddOrUpdateSessionForTest(nextSteam++, nextPeer++, $"Bot{i}", rng.Next(250, 1001));
                }

                for (int step = 0; step < 35; step++)
                {
                    int action = rng.Next(100);
                    if (action < 18 && fsm.Sessions.Count < 10)
                    {
                        fsm.AddOrUpdateSessionForTest(nextSteam++, nextPeer++, $"Join{step}", rng.Next(200, 1001));
                    }
                    else if (action < 32 && fsm.Sessions.Count > 0)
                    {
                        var ids = fsm.Sessions.Keys.ToList();
                        ulong victim = ids[rng.Next(ids.Count)];
                        fsm.RemoveSessionForTest(victim);
                    }
                    else if (action < 58 && fsm.CurrentPhase == RoundPhase.Active && fsm.Sessions.Count > 0)
                    {
                        var alive = fsm.Sessions.Values.Where(s => s.IsAlive).ToList();
                        if (alive.Count > 0)
                        {
                            PlayerSessionState victim = alive[rng.Next(alive.Count)];
                            PlayerSessionState killer = alive[rng.Next(alive.Count)];
                            fsm.HandlePlayerDeath(
                                victim.SteamId,
                                killer.SteamId == victim.SteamId ? 0UL : killer.SteamId,
                                "Bow",
                                (float)(rng.NextDouble() * 35.0),
                                0f,
                                fsm.Settings.ArenaElevationY,
                                0f);
                        }
                    }
                    else if (action == 58 && fsm.Sessions.Count >= fsm.Settings.MinPlayers && fsm.CurrentPhase == RoundPhase.Wait)
                    {
                        fsm.ForceStartPrepForTest();
                    }
                    else if (action == 59 && fsm.Sessions.Count >= fsm.Settings.MinPlayers && fsm.CurrentPhase == RoundPhase.Prep)
                    {
                        fsm.ForceStartActiveForTest();
                    }

                    float dt = 0.25f + (float)(rng.NextDouble() * 2.75);
                    fsm.TickForTest(dt);

                    // Monotonic round ID invariant
                    Assert.True(fsm.CurrentRoundId >= lastRoundId,
                        $"Seed {seed}: RoundId regressed from {lastRoundId} to {fsm.CurrentRoundId}.");
                    lastRoundId = fsm.CurrentRoundId;

                    // Phase/summary invariants
                    if (fsm.Sessions.Count == 0)
                    {
                        Assert.Equal(RoundPhase.Wait, fsm.CurrentPhase);
                    }

                    if (fsm.CurrentPhase == RoundPhase.Post)
                    {
                        Assert.NotEqual(WinningTeam.None, fsm.LastWinningTeam);
                        Assert.NotNull(fsm.LastRoundSummary);
                        Assert.Equal(fsm.LastWinningTeam, fsm.LastRoundSummary!.Winner);
                    }
                }

                // Drain invariant: removing all players always returns cleanly to Wait (never stuck).
                foreach (ulong sid in fsm.Sessions.Keys.ToList())
                {
                    fsm.RemoveSessionForTest(sid);
                }
                fsm.TickForTest(1.0f);
                Assert.Equal(RoundPhase.Wait, fsm.CurrentPhase);
            }
        }

        [Fact]
        public void SimultaneousSameTickKills_LastTraitorAndLastInnocent_YieldsDraw()
        {
            var fsm = CreateTestFsm(minPlayers: 2);
            fsm.RoleRngOverrideForTest = () => 0.0;

            fsm.AddOrUpdateSessionForTest(101UL, 1L, "Alpha");
            fsm.AddOrUpdateSessionForTest(102UL, 2L, "Beta");

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState traitor = fsm.Sessions.Values.Single(s => s.Role == TttRole.Traitor);
            PlayerSessionState innocent = fsm.Sessions.Values.Single(s => s.Role == TttRole.Innocent);

            // Both die on the exact same tick before win resolution runs.
            fsm.HandlePlayerDeath(traitor.SteamId, innocent.SteamId, "Crossbow", 8f, 0f, 5600f, 0f);
            fsm.HandlePlayerDeath(innocent.SteamId, traitor.SteamId, "Runic C4", 2f, 1f, 5600f, 0f);

            Assert.Equal(RoundPhase.Active, fsm.CurrentPhase);

            fsm.TickForTest(0.1f);
            Assert.Equal(RoundPhase.Post, fsm.CurrentPhase);
            Assert.Equal(WinningTeam.Draw, fsm.LastWinningTeam);
            Assert.NotNull(fsm.LastRoundSummary);
            Assert.Equal(WinningTeam.Draw, fsm.LastRoundSummary!.Winner);
        }

        [Fact]
        public void MidRoundDisconnect_LastTraitorLastInnocentAndAllPlayers_ResolveCleanly()
        {
            // 1. Last Traitor disconnects -> Innocents win
            var fsm1 = CreateTestFsm(minPlayers: 4);
            fsm1.RoleRngOverrideForTest = () => 0.0;
            for (ulong i = 1; i <= 4; i++) fsm1.AddOrUpdateSessionForTest(i, (long)i, $"P{i}");
            fsm1.ForceStartPrepForTest();
            fsm1.ForceStartActiveForTest();

            ulong traitorId = fsm1.Sessions.Values.Single(s => s.Role == TttRole.Traitor).SteamId;
            fsm1.RemoveSessionForTest(traitorId);
            fsm1.TickForTest(0.1f);
            Assert.Equal(RoundPhase.Post, fsm1.CurrentPhase);
            Assert.Equal(WinningTeam.Innocents, fsm1.LastWinningTeam);

            // 2. Last Innocent disconnects -> Traitors win
            var fsm2 = CreateTestFsm(minPlayers: 2);
            fsm2.RoleRngOverrideForTest = () => 0.0;
            fsm2.AddOrUpdateSessionForTest(10UL, 10L, "P10");
            fsm2.AddOrUpdateSessionForTest(11UL, 11L, "P11");
            fsm2.ForceStartPrepForTest();
            fsm2.ForceStartActiveForTest();

            ulong innocentId = fsm2.Sessions.Values.Single(s => s.Role == TttRole.Innocent).SteamId;
            fsm2.RemoveSessionForTest(innocentId);
            fsm2.TickForTest(0.1f);
            Assert.Equal(RoundPhase.Post, fsm2.CurrentPhase);
            Assert.Equal(WinningTeam.Traitors, fsm2.LastWinningTeam);

            // 3. All players disconnect -> immediate reset to Wait
            var fsm3 = CreateTestFsm(minPlayers: 2);
            fsm3.RoleRngOverrideForTest = () => 0.0;
            fsm3.AddOrUpdateSessionForTest(20UL, 20L, "P20");
            fsm3.AddOrUpdateSessionForTest(21UL, 21L, "P21");
            fsm3.ForceStartPrepForTest();
            fsm3.ForceStartActiveForTest();

            fsm3.RemoveSessionForTest(20UL);
            fsm3.RemoveSessionForTest(21UL);
            Assert.Equal(RoundPhase.Wait, fsm3.CurrentPhase);
        }

        [Fact]
        public void DeadInnocentDisconnectingMidRound_StillCountsMonotonicallyToward35PctAttritionCredit()
        {
            // 6 players -> 1 Traitor, 5 Innocents. 35% of 5 = 1.75 => 2 Innocent casualties triggers +1 credit.
            var fsm = CreateTestFsm(minPlayers: 6);
            fsm.RoleRngOverrideForTest = () => 0.0;

            for (ulong i = 1; i <= 6; i++)
            {
                fsm.AddOrUpdateSessionForTest(i, (long)i, $"Viking{i}");
            }

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState traitor = fsm.Sessions.Values.Single(s => s.Role == TttRole.Traitor);
            var innocents = fsm.Sessions.Values.Where(s => s.Role != TttRole.Traitor).ToList();
            Assert.Equal(5, innocents.Count);
            Assert.Equal(2, traitor.Credits);

            // Kill Innocent #1 (1/5 = 20% < 35%) -> still 2 credits
            fsm.HandlePlayerDeath(innocents[0].SteamId, traitor.SteamId, "Dagger", 2f, 0f, 5600f, 0f);
            Assert.Equal(2, traitor.Credits);

            // Dead Innocent #1 disconnects mid-round
            fsm.RemoveSessionForTest(innocents[0].SteamId);

            // Kill Innocent #2 -> total monotonic casualties = 2/5 = 40% >= 35% -> Traitor receives +1 bonus credit!
            fsm.HandlePlayerDeath(innocents[1].SteamId, traitor.SteamId, "Dagger", 2f, 0f, 5600f, 0f);
            Assert.Equal(3, traitor.Credits);
        }

        [Fact]
        public void HasteMode_StartsBothClocksAt150s_AndInnocentDeathAdds30sOnlyToRealClock()
        {
            var fsm = CreateTestFsm(
                minPlayers: 4,
                hasteEnabled: true,
                hasteStart: 150f,
                hastePerKill: 30f);
            fsm.RoleRngOverrideForTest = () => 0.0;

            for (ulong i = 1; i <= 4; i++)
            {
                fsm.AddOrUpdateSessionForTest(i, (long)i, $"Player{i}");
            }

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            Assert.Equal(150f, fsm.BaseClockRemainingSeconds, precision: 3);
            Assert.Equal(150f, fsm.RemainingSeconds, precision: 3);
            Assert.Equal(0f, fsm.HasteAddedTotalSeconds, precision: 3);

            PlayerSessionState traitor = fsm.Sessions.Values.Single(s => s.Role == TttRole.Traitor);
            PlayerSessionState innocent = fsm.Sessions.Values.First(s => s.Role != TttRole.Traitor);

            fsm.HandlePlayerDeath(innocent.SteamId, traitor.SteamId, "Bow", 12f, 0f, 5600f, 0f);

            // Real clock gets +30s (180s), Innocent visible clock stays at 150s!
            Assert.Equal(180f, fsm.RemainingSeconds, precision: 3);
            Assert.Equal(30f, fsm.HasteAddedTotalSeconds, precision: 3);
            Assert.Equal(150f, fsm.BaseClockRemainingSeconds, precision: 3);
        }

        [Fact]
        public void MidRoundSpectatorJoiner_ExcludedFromCleanRoundKarmaAndRoundSummary()
        {
            var fsm = CreateTestFsm(minPlayers: 4);
            fsm.RoleRngOverrideForTest = () => 0.0;

            for (ulong i = 1; i <= 4; i++)
            {
                fsm.AddOrUpdateSessionForTest(i, (long)i, $"Active{i}", karma: 800);
            }

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            // Mid-round joiner gets Role == None, IsAlive == false
            const ulong lateJoinerSteamId = 999UL;
            PlayerSessionState lateJoiner = fsm.AddOrUpdateSessionForTest(lateJoinerSteamId, 999L, "LateSpectator", karma: 800);
            Assert.Equal(TttRole.None, lateJoiner.Role);
            Assert.False(lateJoiner.IsAlive);

            // Eliminate the Traitor so Innocents win cleanly
            PlayerSessionState traitor = fsm.Sessions.Values.Single(s => s.Role == TttRole.Traitor);
            PlayerSessionState innocent = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent);
            fsm.HandlePlayerDeath(traitor.SteamId, innocent.SteamId, "Crossbow", 10f, 0f, 5600f, 0f);
            fsm.TickForTest(0.1f);

            Assert.Equal(RoundPhase.Post, fsm.CurrentPhase);
            Assert.NotNull(fsm.LastRoundSummary);

            // Late spectator must NOT get +10 clean-round Karma and must NOT appear in RoundSummaryData.Players
            Assert.Equal(800, lateJoiner.Karma);
            Assert.DoesNotContain(fsm.LastRoundSummary!.Players, p => p.SteamId == lateJoinerSteamId);

            // Active non-offending Innocents DO receive +10 clean-round Karma
            PlayerSessionState bystanderInnocent = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent && s.SteamId != innocent.SteamId);
            Assert.Equal(810, bystanderInnocent.Karma);
        }

        [Fact]
        public void BuildTailoredRosterForViewer_FreezesKarmaDuringActive_RevealsLiveKarmaInPost()
        {
            var fsm = CreateTestFsm(minPlayers: 4);
            fsm.RoleRngOverrideForTest = () => 0.0;

            for (ulong i = 1; i <= 4; i++)
            {
                fsm.AddOrUpdateSessionForTest(i, (long)i, $"Viking{i}", karma: 900);
            }

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState traitor = fsm.Sessions.Values.Single(s => s.Role == TttRole.Traitor);
            var innocents = fsm.Sessions.Values.Where(s => s.Role == TttRole.Innocent).ToList();
            PlayerSessionState rdmOffender = innocents[0];
            PlayerSessionState rdmVictim = innocents[1];

            // Innocent RDM kills another Innocent -> live Karma drops sharply in server RAM
            fsm.HandlePlayerDeath(rdmVictim.SteamId, rdmOffender.SteamId, "Bow", 8f, 0f, 5600f, 0f);
            Assert.True(rdmOffender.Karma < 900, $"Expected RDM offender live Karma < 900, got {rdmOffender.Karma}.");

            // During Active, scoreboard Karma must stay frozen to round-start value (900) for all viewers
            List<ScoreboardPlayerView> activeInnocentView = fsm.BuildTailoredRosterForViewer(TttRole.Innocent, viewerIsAlive: true);
            List<ScoreboardPlayerView> activeTraitorView = fsm.BuildTailoredRosterForViewer(TttRole.Traitor, viewerIsAlive: true);
            Assert.Equal(900, activeInnocentView.Single(r => r.SteamId == rdmOffender.SteamId).Karma);
            Assert.Equal(900, activeTraitorView.Single(r => r.SteamId == rdmOffender.SteamId).Karma);

            // End round into Post -> live updated Karma is now revealed
            fsm.HandlePlayerDeath(traitor.SteamId, innocents[2].SteamId, "Crossbow", 6f, 0f, 5600f, 0f);
            fsm.TickForTest(0.1f);
            Assert.Equal(RoundPhase.Post, fsm.CurrentPhase);

            List<ScoreboardPlayerView> postView = fsm.BuildTailoredRosterForViewer(TttRole.Innocent, viewerIsAlive: true);
            Assert.Equal(rdmOffender.Karma, postView.Single(r => r.SteamId == rdmOffender.SteamId).Karma);
            Assert.True(postView.Single(r => r.SteamId == rdmOffender.SteamId).Karma < 900);
        }

        [Fact]
        public void TransitionToWait_ResetsDeadSessionsAndClosesOpenMapVote()
        {
            var fsm = CreateTestFsm(minPlayers: 4, postSeconds: 1.0f);
            fsm.Settings.RoundsPerArena = 1;
            fsm.Settings.EnableMapVote = true;
            fsm.MapRotation.Configure(fsm.Settings.ArenaRotation, roundsPerArena: 1, enableMapVote: true);
            fsm.RoleRngOverrideForTest = () => 0.0;

            for (ulong i = 1; i <= 4; i++)
            {
                fsm.AddOrUpdateSessionForTest(i, (long)i, $"Viking{i}", karma: 1000);
            }

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState traitor = fsm.Sessions.Values.Single(s => s.Role == TttRole.Traitor);
            var innocents = fsm.Sessions.Values.Where(s => s.Role == TttRole.Innocent).ToList();
            PlayerSessionState deadInnocent = innocents[0];

            // Kill deadInnocent, then eliminate traitor so round enters Post and opens MapVote
            fsm.HandlePlayerDeath(deadInnocent.SteamId, traitor.SteamId, "Dagger", 2f, 0f, 5600f, 0f);
            fsm.HandlePlayerDeath(traitor.SteamId, innocents[1].SteamId, "Bow", 10f, 0f, 5600f, 0f);
            fsm.TickForTest(0.1f);

            Assert.Equal(RoundPhase.Post, fsm.CurrentPhase);
            Assert.True(fsm.MapRotation.IsVoteOpen);
            Assert.False(deadInnocent.IsAlive);

            // Drop below MinPlayers while deadInnocent remains connected
            fsm.RemoveSessionForTest(innocents[1].SteamId);
            fsm.RemoveSessionForTest(innocents[2].SteamId);

            bool waitResetEventFired = false;
            fsm.OnWaitResetRequested += () => waitResetEventFired = true;

            // Tick past PostSeconds -> FSM transitions to Wait
            fsm.TickForTest(1.5f);

            Assert.Equal(RoundPhase.Wait, fsm.CurrentPhase);
            Assert.True(waitResetEventFired);
            Assert.False(fsm.MapRotation.IsVoteOpen);

            // No player remains stuck dead or retaining stale round role/state
            Assert.All(fsm.Sessions.Values, s =>
            {
                Assert.True(s.IsAlive);
                Assert.Equal(TttRole.None, s.Role);
                Assert.False(s.CorpseConfirmed);
                Assert.Equal(TttConstants.NormalizedMaxHp, s.ShadowHp);
            });
        }

        [Fact]
        public void StartActive_GrantsFreeDnaScannerToDetectives()
        {
            var fsm = CreateTestFsm(minPlayers: 8);
            fsm.Settings.MinPlayersForDetective = 8;
            fsm.RoleRngOverrideForTest = () => 0.0;

            for (ulong i = 1; i <= 8; i++)
            {
                fsm.AddOrUpdateSessionForTest(i, (long)i, $"Viking{i}", karma: 1000);
            }

            fsm.ForceStartPrepForTest();
            Assert.All(fsm.Sessions.Values, s => Assert.False(s.HasDnaScanner));

            fsm.ForceStartActiveForTest();

            var detectives = fsm.Sessions.Values.Where(s => s.Role == TttRole.Detective).ToList();
            Assert.NotEmpty(detectives);
            Assert.All(detectives, d => Assert.True(d.HasDnaScanner));
            Assert.All(fsm.Sessions.Values.Where(s => s.Role != TttRole.Detective), s => Assert.False(s.HasDnaScanner));
        }
    }
}
