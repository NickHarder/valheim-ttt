using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using ValheimTTT.Core;

namespace ValheimTTT.Server
{
    public static class RoleAssigner
    {
        public static (int Traitors, int Detectives) ComputeRoleCounts(
            int playerCount,
            float traitorRatio = 0.25f,
            float detectiveRatio = 0.13f,
            int minPlayersForDetective = 8)
        {
            if (playerCount <= 0)
            {
                return (0, 0);
            }

            int traitors = Math.Max(1, (int)Math.Floor(playerCount * traitorRatio));
            if (playerCount >= 2 && traitors > playerCount - 1)
            {
                traitors = playerCount - 1;
            }
            else if (traitors > playerCount)
            {
                traitors = playerCount;
            }

            int detectives = playerCount >= minPlayersForDetective
                ? Math.Max(1, (int)Math.Floor(playerCount * detectiveRatio))
                : 0;

            if (traitors + detectives > playerCount)
            {
                detectives = Math.Max(0, playerCount - traitors);
            }

            return (traitors, detectives);
        }

        private static readonly TttRole[] DefaultExtraRolePool =
        {
            TttRole.Jester,
            TttRole.Glitch,
            TttRole.Phantom,
            TttRole.Swapper,
            TttRole.Deputy,
            TttRole.Medium
        };

        public static List<TttRole> BuildEnabledExtraRolePool(
            bool enableJester = true,
            bool enableGlitch = true,
            bool enablePhantom = true,
            bool enableSwapper = true,
            bool enableDeputy = true,
            bool enableMedium = true,
            bool enableJackal = false)
        {
            var pool = new List<TttRole>(7);
            if (enableJester) pool.Add(TttRole.Jester);
            if (enableGlitch) pool.Add(TttRole.Glitch);
            if (enablePhantom) pool.Add(TttRole.Phantom);
            if (enableSwapper) pool.Add(TttRole.Swapper);
            if (enableDeputy) pool.Add(TttRole.Deputy);
            if (enableMedium) pool.Add(TttRole.Medium);
            if (enableJackal) pool.Add(TttRole.Jackal);
            return pool;
        }

        public static Dictionary<ulong, TttRole> AssignRoles(
            IReadOnlyList<PlayerSessionState> players,
            float traitorRatio = 0.25f,
            float detectiveRatio = 0.13f,
            int minPlayersForDetective = 8,
            int minDetectiveKarma = 600,
            Func<double>? rngNextDouble = null,
            bool enableExtraRoles = false,
            int minPlayersForExtraRole = 7,
            float extraRoleChance = 1.0f,
            TttRole? forcedExtraRoleForTest = null,
            TttGameMode gameMode = TttGameMode.ClassicTtt,
            RoundMutator mutators = RoundMutator.None,
            IReadOnlyCollection<TttRole>? enabledExtraRoles = null)
        {
            var result = new Dictionary<ulong, TttRole>();
            if (players == null || players.Count == 0)
            {
                return result;
            }

            Func<double> nextDouble = rngNextDouble ?? CreateCryptoNextDouble();
            var pool = new List<PlayerSessionState>(players.Count);
            for (int i = 0; i < players.Count; i++)
            {
                PlayerSessionState p = players[i];
                if (!result.ContainsKey(p.SteamId))
                {
                    result[p.SteamId] = TttRole.Innocent;
                    pool.Add(p);
                }
            }

            int totalPlayerCount = pool.Count;

            if (gameMode == TttGameMode.Duel)
            {
                // All players are Innocent in FFA Duel.
                return result;
            }

            if (gameMode == TttGameMode.Infection)
            {
                int alphaTarget = totalPlayerCount >= 8 ? 2 : 1;
                if (totalPlayerCount >= 2 && alphaTarget > totalPlayerCount - 1)
                {
                    alphaTarget = totalPlayerCount - 1;
                }

                for (int a = 0; a < alphaTarget && pool.Count > 0; a++)
                {
                    int chosenIndex = PickWeightedIndex(
                        pool,
                        p => 1.0 / (1.0 + Math.Max(0, p.RecentTraitorCount) * 2.0),
                        nextDouble);

                    PlayerSessionState chosen = pool[chosenIndex];
                    result[chosen.SteamId] = TttRole.Infected;
                    pool.RemoveAt(chosenIndex);
                }

                return result;
            }

            if (gameMode == TttGameMode.Murder)
            {
                if (pool.Count > 0)
                {
                    int murdererIndex = PickWeightedIndex(
                        pool,
                        p => 1.0 / (1.0 + Math.Max(0, p.RecentTraitorCount) * 2.0),
                        nextDouble);

                    PlayerSessionState murderer = pool[murdererIndex];
                    result[murderer.SteamId] = TttRole.Traitor;
                    pool.RemoveAt(murdererIndex);
                }

                if (pool.Count > 0)
                {
                    AssignDetectivesFromPool(pool, result, 1, minDetectiveKarma, nextDouble);
                }

                return result;
            }

            if (gameMode == TttGameMode.Hunter)
            {
                if (pool.Count > 0)
                {
                    int hunterIndex = PickWeightedIndex(
                        pool,
                        p => 1.0 / (1.0 + Math.Max(0, p.RecentTraitorCount) * 2.0),
                        nextDouble);

                    PlayerSessionState hunter = pool[hunterIndex];
                    result[hunter.SteamId] = TttRole.Hunter;
                    pool.RemoveAt(hunterIndex);
                }

                return result;
            }

            if (gameMode == TttGameMode.JackalHunt)
            {
                if (pool.Count > 0)
                {
                    int jackalIndex = PickWeightedIndex(
                        pool,
                        p => 1.0 / (1.0 + Math.Max(0, p.RecentTraitorCount) * 2.0),
                        nextDouble);

                    PlayerSessionState jackal = pool[jackalIndex];
                    result[jackal.SteamId] = TttRole.Jackal;
                    pool.RemoveAt(jackalIndex);
                }

                if (totalPlayerCount <= 1)
                {
                    return result;
                }

                if (totalPlayerCount == 2 || totalPlayerCount == 3)
                {
                    if (pool.Count > 0)
                    {
                        int traitorIndex = PickWeightedIndex(
                            pool,
                            p => 1.0 / (1.0 + Math.Max(0, p.RecentTraitorCount) * 2.0),
                            nextDouble);

                        PlayerSessionState traitor = pool[traitorIndex];
                        result[traitor.SteamId] = TttRole.Traitor;
                        pool.RemoveAt(traitorIndex);
                    }

                    return result;
                }

                // totalPlayerCount >= 4: 1 Jackal, >=1 Traitor leaving >=2 slots for Innocent/Detective, optional Detective.
                (int jhTraitors, int jhDetectives) = ComputeRoleCounts(
                    totalPlayerCount,
                    traitorRatio,
                    detectiveRatio,
                    minPlayersForDetective);

                int maxTraitors = Math.Max(1, totalPlayerCount - 3);
                int clampedTraitors = Math.Max(1, Math.Min(jhTraitors, maxTraitors));

                for (int t = 0; t < clampedTraitors && pool.Count > 0; t++)
                {
                    int chosenIndex = PickWeightedIndex(
                        pool,
                        p => 1.0 / (1.0 + Math.Max(0, p.RecentTraitorCount) * 2.0),
                        nextDouble);

                    PlayerSessionState chosen = pool[chosenIndex];
                    result[chosen.SteamId] = TttRole.Traitor;
                    pool.RemoveAt(chosenIndex);
                }

                if (totalPlayerCount >= minPlayersForDetective && jhDetectives > 0 && pool.Count > 0)
                {
                    int clampedDetectives = Math.Min(jhDetectives, pool.Count);
                    AssignDetectivesFromPool(pool, result, clampedDetectives, minDetectiveKarma, nextDouble);
                }

                return result;
            }

            // ClassicTtt (supports DoubleTraitorsParanoia mutator)
            bool doubleTraitorsParanoia = (mutators & RoundMutator.DoubleTraitorsParanoia) != 0;
            float effectiveTraitorRatio = doubleTraitorsParanoia
                ? Math.Min(0.50f, Math.Max(0f, traitorRatio) * 2.0f)
                : traitorRatio;

            (int traitorTarget, int detectiveTarget) = ComputeRoleCounts(
                totalPlayerCount,
                effectiveTraitorRatio,
                detectiveRatio,
                minPlayersForDetective);

            if (doubleTraitorsParanoia && totalPlayerCount >= 2)
            {
                int maxAllowed = Math.Min(totalPlayerCount - 1, Math.Max(1, (int)Math.Floor(totalPlayerCount * 0.50f)));
                if (traitorTarget > maxAllowed)
                {
                    traitorTarget = maxAllowed;
                }

                if (traitorTarget + detectiveTarget > totalPlayerCount)
                {
                    detectiveTarget = Math.Max(0, totalPlayerCount - traitorTarget);
                }
            }

            // 1. Weighted selection of Traitors with anti-repeat weighting: 1 / (1 + recentTraitorCount * 2)
            for (int t = 0; t < traitorTarget && pool.Count > 0; t++)
            {
                int chosenIndex = PickWeightedIndex(
                    pool,
                    p => 1.0 / (1.0 + Math.Max(0, p.RecentTraitorCount) * 2.0),
                    nextDouble);

                PlayerSessionState chosen = pool[chosenIndex];
                result[chosen.SteamId] = TttRole.Traitor;
                pool.RemoveAt(chosenIndex);
            }

            // 2. Weighted selection of Detectives from remaining Karma-eligible pool (or highest-Karma fallback)
            if (detectiveTarget > 0 && pool.Count > 0)
            {
                AssignDetectivesFromPool(pool, result, detectiveTarget, minDetectiveKarma, nextDouble);
            }

            // 3. DoubleTraitorsParanoia mutator forces a Glitch when playerCount >= 5
            if (doubleTraitorsParanoia && totalPlayerCount >= 5)
            {
                var innocentCandidates = CollectInnocentCandidates(pool, result);
                if (innocentCandidates.Count > 0)
                {
                    double playerSample = ClampUnit(nextDouble());
                    int candidateIdx = Math.Min(
                        innocentCandidates.Count - 1,
                        (int)(playerSample * innocentCandidates.Count));
                    result[innocentCandidates[candidateIdx]] = TttRole.Glitch;
                    return result;
                }
            }

            // 4. Optional Extra Wild-Card Role (Jester, Glitch, Phantom, Swapper, Deputy, Medium, Jackal):
            // replaces exactly 1 Innocent slot when enabled, playerCount >= minPlayersForExtraRole, and roll <= chance.
            if (enableExtraRoles && totalPlayerCount >= Math.Max(1, minPlayersForExtraRole))
            {
                float clampedChance = Math.Max(0f, Math.Min(1f, extraRoleChance));
                if (clampedChance > 0f)
                {
                    var innocentCandidates = CollectInnocentCandidates(pool, result);
                    if (innocentCandidates.Count > 0)
                    {
                        bool hasDetective = HasAssignedRole(result, TttRole.Detective);
                        bool hasForcedRole = forcedExtraRoleForTest.HasValue && IsExtraRole(forcedExtraRoleForTest.Value);
                        List<TttRole> candidateExtraRoles = BuildActiveExtraRoleCandidates(enabledExtraRoles, hasDetective);

                        if (hasForcedRole || candidateExtraRoles.Count > 0)
                        {
                            double roll = ClampUnit(nextDouble());
                            if (roll <= clampedChance)
                            {
                                TttRole chosenExtraRole;
                                if (hasForcedRole)
                                {
                                    chosenExtraRole = forcedExtraRoleForTest!.Value;
                                }
                                else
                                {
                                    double roleSample = ClampUnit(nextDouble());
                                    int roleIdx = Math.Min(
                                        candidateExtraRoles.Count - 1,
                                        (int)(roleSample * candidateExtraRoles.Count));
                                    chosenExtraRole = candidateExtraRoles[roleIdx];
                                }

                                double playerSample = ClampUnit(nextDouble());
                                int candidateIdx = Math.Min(
                                    innocentCandidates.Count - 1,
                                    (int)(playerSample * innocentCandidates.Count));
                                result[innocentCandidates[candidateIdx]] = chosenExtraRole;
                            }
                        }
                    }
                }
            }

            return result;
        }

        private static void AssignDetectivesFromPool(
            List<PlayerSessionState> pool,
            Dictionary<ulong, TttRole> result,
            int detectiveTarget,
            int minDetectiveKarma,
            Func<double> nextDouble)
        {
            var eligible = new List<PlayerSessionState>(pool.Count);
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i].Karma >= minDetectiveKarma)
                {
                    eligible.Add(pool[i]);
                }
            }

            if (eligible.Count == 0)
            {
                var fallback = new List<PlayerSessionState>(pool);
                fallback.Sort((a, b) =>
                {
                    int karmaCmp = b.Karma.CompareTo(a.Karma);
                    if (karmaCmp != 0) return karmaCmp;
                    int recentCmp = a.RecentDetectiveCount.CompareTo(b.RecentDetectiveCount);
                    if (recentCmp != 0) return recentCmp;
                    return a.SteamId.CompareTo(b.SteamId);
                });

                int fallbackCount = Math.Min(detectiveTarget, fallback.Count);
                for (int d = 0; d < fallbackCount; d++)
                {
                    result[fallback[d].SteamId] = TttRole.Detective;
                }
            }
            else
            {
                for (int d = 0; d < detectiveTarget && eligible.Count > 0; d++)
                {
                    int chosenIndex = PickWeightedIndex(
                        eligible,
                        p => 1.0 / (1.0 + Math.Max(0, p.RecentDetectiveCount) * 2.0),
                        nextDouble);

                    PlayerSessionState chosen = eligible[chosenIndex];
                    result[chosen.SteamId] = TttRole.Detective;
                    eligible.RemoveAt(chosenIndex);
                }
            }
        }

        private static List<ulong> CollectInnocentCandidates(
            List<PlayerSessionState> pool,
            Dictionary<ulong, TttRole> result)
        {
            var innocentCandidates = new List<ulong>(pool.Count);
            for (int i = 0; i < pool.Count; i++)
            {
                ulong sid = pool[i].SteamId;
                if (result.TryGetValue(sid, out TttRole assignedRole) && assignedRole == TttRole.Innocent)
                {
                    innocentCandidates.Add(sid);
                }
            }

            return innocentCandidates;
        }

        private static bool HasAssignedRole(Dictionary<ulong, TttRole> result, TttRole role)
        {
            foreach (TttRole assigned in result.Values)
            {
                if (assigned == role)
                {
                    return true;
                }
            }

            return false;
        }

        private static List<TttRole> BuildActiveExtraRoleCandidates(
            IReadOnlyCollection<TttRole>? enabledExtraRoles,
            bool hasDetective)
        {
            var candidates = new List<TttRole>(7);
            if (enabledExtraRoles != null)
            {
                var seen = new HashSet<TttRole>();
                foreach (TttRole role in enabledExtraRoles)
                {
                    if (!IsExtraRole(role))
                    {
                        continue;
                    }

                    if (role == TttRole.Deputy && !hasDetective)
                    {
                        continue;
                    }

                    if (seen.Add(role))
                    {
                        candidates.Add(role);
                    }
                }

                return candidates;
            }

            for (int i = 0; i < DefaultExtraRolePool.Length; i++)
            {
                TttRole role = DefaultExtraRolePool[i];
                if (role == TttRole.Deputy && !hasDetective)
                {
                    continue;
                }

                candidates.Add(role);
            }

            return candidates;
        }

        public static bool IsExtraRole(TttRole role) =>
            role == TttRole.Jester ||
            role == TttRole.Glitch ||
            role == TttRole.Phantom ||
            role == TttRole.Swapper ||
            role == TttRole.Deputy ||
            role == TttRole.Medium ||
            role == TttRole.Jackal;

        private static double ClampUnit(double sample)
        {
            if (double.IsNaN(sample) || sample < 0.0)
            {
                return 0.0;
            }

            if (sample >= 1.0)
            {
                return 0.999999999;
            }

            return sample;
        }

        private static int PickWeightedIndex(
            IReadOnlyList<PlayerSessionState> candidates,
            Func<PlayerSessionState, double> weightSelector,
            Func<double> nextDouble)
        {
            double totalWeight = 0.0;
            double[] weights = new double[candidates.Count];

            for (int i = 0; i < candidates.Count; i++)
            {
                double w = Math.Max(1e-6, weightSelector(candidates[i]));
                weights[i] = w;
                totalWeight += w;
            }

            double sample = nextDouble();
            if (double.IsNaN(sample) || sample < 0.0)
            {
                sample = 0.0;
            }
            else if (sample >= 1.0)
            {
                sample = 0.999999999;
            }

            double threshold = sample * totalWeight;
            double cumulative = 0.0;

            for (int i = 0; i < candidates.Count; i++)
            {
                cumulative += weights[i];
                if (threshold < cumulative)
                {
                    return i;
                }
            }

            return candidates.Count - 1;
        }

        private static Func<double> CreateCryptoNextDouble()
        {
            var rng = RandomNumberGenerator.Create();
            byte[] buffer = new byte[8];
            return () =>
            {
                rng.GetBytes(buffer);
                ulong raw = BitConverter.ToUInt64(buffer, 0);
                // Top 53 bits for uniform IEEE-754 double in [0.0, 1.0)
                return (raw >> 11) / (double)(1UL << 53);
            };
        }
    }
}
