using System;
using System.Linq;
using ValheimTTT.Core;
using ValheimTTT.Server;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class MapVoteAndRotationTests
    {
        [Fact]
        public void RoundLimitRotation_SequentialWithoutVote_RotatesAfterRoundsPerArena()
        {
            var mgr = new MapRotationAndVoteManager();
            mgr.Configure("FjordKeep,MeadhallVillage,DvergrExcavation,DrakkarSkyFleet", roundsPerArena: 3, enableMapVote: false);
            mgr.SetCurrentArena("FjordKeep");

            // Rounds 1 & 2 stay on FjordKeep
            mgr.OnRoundEnded();
            Assert.False(mgr.IsVoteOpen);
            Assert.Equal("FjordKeep", mgr.FinalizeNextArena());

            mgr.OnRoundEnded();
            Assert.False(mgr.IsVoteOpen);
            Assert.Equal("FjordKeep", mgr.FinalizeNextArena());

            // Round 3 hits RoundsPerArena -> rotates sequentially to MeadhallVillage
            mgr.OnRoundEnded();
            Assert.False(mgr.IsVoteOpen);
            string next = mgr.FinalizeNextArena();
            Assert.Equal("MeadhallVillage", next);
            Assert.Equal(0, mgr.RoundsPlayedOnCurrentArena);
        }

        [Fact]
        public void VoteOpening_ExcludesCurrentArena_AndAppendsRandomOption()
        {
            var mgr = new MapRotationAndVoteManager();
            mgr.Configure("FjordKeep,MeadhallVillage,DvergrExcavation,DrakkarSkyFleet", roundsPerArena: 2, enableMapVote: true);
            mgr.SetCurrentArena("MeadhallVillage");

            MapVoteStatePacket r1 = mgr.OnRoundEnded();
            Assert.False(mgr.IsVoteOpen);
            Assert.Empty(r1.CandidateArenas);

            MapVoteStatePacket r2 = mgr.OnRoundEnded();
            Assert.True(mgr.IsVoteOpen);
            Assert.Equal(4, r2.CandidateArenas.Length); // 3 other maps + "Random"
            Assert.DoesNotContain("MeadhallVillage", r2.CandidateArenas, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(MapRotationAndVoteManager.RandomOptionLabel, r2.CandidateArenas.Last());
        }

        [Fact]
        public void CastVote_PerSteamIdDeduplicationChangingAndInvalidIndexRejection()
        {
            var mgr = new MapRotationAndVoteManager();
            mgr.Configure("FjordKeep,MeadhallVillage,DvergrExcavation,DrakkarSkyFleet", roundsPerArena: 1, enableMapVote: true);
            mgr.SetCurrentArena("FjordKeep");

            // Voting while closed fails
            Assert.False(mgr.TryCastVote(1001UL, 0, out _));

            mgr.OnRoundEnded();
            Assert.True(mgr.IsVoteOpen);

            // Invalid indices and zero SteamID rejected
            Assert.False(mgr.TryCastVote(0UL, 0, out _));
            Assert.False(mgr.TryCastVote(1001UL, -1, out _));
            Assert.False(mgr.TryCastVote(1001UL, mgr.CandidateArenas.Length, out _));
            Assert.False(mgr.TryCastVote(1001UL, 99, out _));

            // Player 1001 votes 0, then changes vote to 1 (deduplicated)
            Assert.True(mgr.TryCastVote(1001UL, 0, out MapVoteStatePacket state1));
            Assert.Equal(1, state1.VoteCounts[0]);
            Assert.Equal(0, state1.VoteCounts[1]);

            Assert.True(mgr.TryCastVote(1001UL, 1, out MapVoteStatePacket state2));
            Assert.Equal(0, state2.VoteCounts[0]);
            Assert.Equal(1, state2.VoteCounts[1]);
            Assert.Single(mgr.PlayerVotes);

            // Player 1002 also votes 1 -> clear winner
            Assert.True(mgr.TryCastVote(1002UL, 1, out MapVoteStatePacket state3));
            Assert.Equal(2, state3.VoteCounts[1]);

            string expectedWinner = mgr.CandidateArenas[1];
            string finalized = mgr.FinalizeNextArena();
            Assert.Equal(expectedWinner, finalized);
            Assert.False(mgr.IsVoteOpen);
        }

        [Fact]
        public void TieBreakingAndRandomOption_NeverImmediatelyRepeatCurrentArena()
        {
            // 1. Tie breaking between index 0 and index 1
            var mgr = new MapRotationAndVoteManager();
            mgr.Configure("FjordKeep,MeadhallVillage,DvergrExcavation,DrakkarSkyFleet", roundsPerArena: 1, enableMapVote: true);
            mgr.SetCurrentArena("FjordKeep");
            mgr.OnRoundEnded();

            string c0 = mgr.CandidateArenas[0];
            string c1 = mgr.CandidateArenas[1];
            Assert.True(mgr.TryCastVote(1UL, 0, out _));
            Assert.True(mgr.TryCastVote(2UL, 1, out _));

            // Without RNG, first tied index wins deterministically
            Assert.Equal(c0, mgr.FinalizeNextArena(rng: null));
            Assert.NotEqual("FjordKeep", mgr.CurrentArenaName);

            // With RNG, tie winner must be one of the tied options
            mgr.SetCurrentArena("FjordKeep");
            mgr.OnRoundEnded();
            c0 = mgr.CandidateArenas[0];
            c1 = mgr.CandidateArenas[1];
            mgr.TryCastVote(1UL, 0, out _);
            mgr.TryCastVote(2UL, 1, out _);
            string rngTieWinner = mgr.FinalizeNextArena(new Random(42));
            Assert.True(rngTieWinner == c0 || rngTieWinner == c1);

            // 2. "Random" option resolution != CurrentArenaName across 50 seeds
            for (int seed = 1; seed <= 50; seed++)
            {
                mgr.SetCurrentArena("DvergrExcavation");
                mgr.OnRoundEnded();
                int randomIdx = Array.IndexOf(mgr.CandidateArenas, MapRotationAndVoteManager.RandomOptionLabel);
                Assert.True(randomIdx >= 0);

                Assert.True(mgr.TryCastVote(555UL, randomIdx, out _));
                string chosen = mgr.FinalizeNextArena(new Random(seed));
                Assert.NotEqual("DvergrExcavation", chosen);
                Assert.NotEqual(MapRotationAndVoteManager.RandomOptionLabel, chosen);
                Assert.Contains(chosen, mgr.Pool);
            }
        }
    }
}
