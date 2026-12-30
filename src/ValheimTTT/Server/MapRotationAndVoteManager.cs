using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using ValheimTTT.Core;

namespace ValheimTTT.Server
{
    public sealed class MapRotationAndVoteManager
    {
        public static readonly string[] DefaultBuiltInArenas =
        {
            "FjordKeep",
            "MeadhallVillage",
            "DvergrExcavation",
            "DrakkarSkyFleet",
            "AshlandsCitadel",
            "MistlandsSanctum",
            "DeepNorthBastion",
            "SunkenCatacombs"
        };

        public static readonly string[] OpenWorldArenas =
        {
            "OpenWorldHere",
            "OpenWorldRealVillage",
            "OpenWorldMeadowsVillage",
            "OpenWorldForestOutpost"
        };

        public static bool IsOpenWorldArena(string? arenaName)
        {
            if (string.IsNullOrWhiteSpace(arenaName))
            {
                return false;
            }

            string trimmed = arenaName!.Trim();
            for (int i = 0; i < OpenWorldArenas.Length; i++)
            {
                if (string.Equals(trimmed, OpenWorldArenas[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public static readonly TttGameMode[] DefaultAllowedGameModes =
        {
            TttGameMode.ClassicTtt,
            TttGameMode.Murder,
            TttGameMode.Infection,
            TttGameMode.Hunter,
            TttGameMode.Duel,
            TttGameMode.JackalHunt
        };

        public const string RandomOptionLabel = "Random";
        public const float VoteCooldownSeconds = 0.25f;
        private const int MaxExplicitCandidates = 3;

        private readonly List<string> _pool = new List<string>(DefaultBuiltInArenas);
        private readonly Dictionary<ulong, int> _votes = new Dictionary<ulong, int>();
        private readonly Dictionary<ulong, int> _modeVotes = new Dictionary<ulong, int>();
        private readonly Dictionary<ulong, float> _lastMapVoteTimeBySteamId = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, float> _lastModeVoteTimeBySteamId = new Dictionary<ulong, float>();
        private TttGameMode[] _modeVoteCandidates = Array.Empty<TttGameMode>();

        public IReadOnlyList<string> Pool => _pool;
        public string CurrentArenaName { get; private set; } = DefaultBuiltInArenas[0];
        public int RoundsPlayedOnCurrentArena { get; private set; }
        public int RoundsPerArena { get; private set; } = 4;
        public bool EnableMapVote { get; private set; } = true;
        public bool IsVoteOpen { get; private set; }
        public string[] CandidateArenas { get; private set; } = Array.Empty<string>();
        public string LastWinningArena { get; private set; } = string.Empty;
        public IReadOnlyDictionary<ulong, int> PlayerVotes => _votes;
        public bool IsModeVoteOpen { get; private set; }
        public TttGameMode LastWinningMode { get; private set; } = TttGameMode.ClassicTtt;
        public IReadOnlyDictionary<ulong, int> ModeVotes => _modeVotes;

        public void Configure(
            string? rotationCsv,
            int roundsPerArena,
            bool enableMapVote,
            string? customArenaDir = null)
        {
            ApplyPoolAndSettings(rotationCsv, roundsPerArena, enableMapVote, customArenaDir, preserveProgress: false);
        }

        /// <summary>
        /// Live-updates rotation pool, RoundsPerArena, and EnableMapVote without clobbering
        /// RoundsPlayedOnCurrentArena mid-arena when the current arena remains valid.
        /// </summary>
        public void UpdateConfiguration(
            string? rotationCsv,
            int roundsPerArena,
            bool enableMapVote,
            string? customArenaDir = null)
        {
            ApplyPoolAndSettings(rotationCsv, roundsPerArena, enableMapVote, customArenaDir, preserveProgress: true);
        }

        private void ApplyPoolAndSettings(
            string? rotationCsv,
            int roundsPerArena,
            bool enableMapVote,
            string? customArenaDir,
            bool preserveProgress)
        {
            RoundsPerArena = Math.Max(1, roundsPerArena);
            EnableMapVote = enableMapVote;

            _pool.Clear();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (!string.IsNullOrWhiteSpace(rotationCsv))
            {
                string[] parts = rotationCsv!.Split(',');
                for (int i = 0; i < parts.Length; i++)
                {
                    string name = parts[i].Trim();
                    if (name.Length == 0 ||
                        string.Equals(name, RandomOptionLabel, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (seen.Add(name))
                    {
                        _pool.Add(name);
                    }
                }
            }

            if (_pool.Count == 0)
            {
                for (int i = 0; i < DefaultBuiltInArenas.Length; i++)
                {
                    if (seen.Add(DefaultBuiltInArenas[i]))
                    {
                        _pool.Add(DefaultBuiltInArenas[i]);
                    }
                }
            }

            string? resolvedCustomDir = !string.IsNullOrWhiteSpace(customArenaDir)
                ? customArenaDir
                : TryResolveDefaultCustomArenaDir();

            DiscoverCustomArenas(resolvedCustomDir, seen);

            if (string.IsNullOrWhiteSpace(CurrentArenaName) || !ContainsArena(_pool, CurrentArenaName))
            {
                CurrentArenaName = _pool[0];
                RoundsPlayedOnCurrentArena = 0;
            }

            if (!preserveProgress || !EnableMapVote)
            {
                IsVoteOpen = false;
                _votes.Clear();
                _lastMapVoteTimeBySteamId.Clear();
                CandidateArenas = Array.Empty<string>();
                if (!preserveProgress)
                {
                    LastWinningArena = string.Empty;
                }
            }
        }

        public static List<TttGameMode> ParseAllowedGameModes(string? allowedModesCsv)
        {
            var result = new List<TttGameMode>(DefaultAllowedGameModes.Length);
            if (!string.IsNullOrWhiteSpace(allowedModesCsv))
            {
                var seen = new HashSet<TttGameMode>();
                string[] tokens = allowedModesCsv!.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < tokens.Length; i++)
                {
                    string token = tokens[i].Trim();
                    if (token.Length == 0)
                    {
                        continue;
                    }

                    TttGameMode parsed;
                    if (string.Equals(token, "classic", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(token, "ttt", StringComparison.OrdinalIgnoreCase))
                    {
                        parsed = TttGameMode.ClassicTtt;
                    }
                    else if (string.Equals(token, "jackal", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(token, "jackalhunt", StringComparison.OrdinalIgnoreCase))
                    {
                        parsed = TttGameMode.JackalHunt;
                    }
                    else if (!Enum.TryParse(token, ignoreCase: true, out parsed) ||
                             !Enum.IsDefined(typeof(TttGameMode), parsed))
                    {
                        continue;
                    }

                    if (seen.Add(parsed))
                    {
                        result.Add(parsed);
                    }
                }
            }

            if (result.Count == 0)
            {
                for (int i = 0; i < DefaultAllowedGameModes.Length; i++)
                {
                    result.Add(DefaultAllowedGameModes[i]);
                }
            }

            return result;
        }

        public void StartModeVote(string? allowedModesCsv, TttGameMode currentMode)
        {
            _modeVotes.Clear();
            _lastModeVoteTimeBySteamId.Clear();
            List<TttGameMode> allowed = ParseAllowedGameModes(allowedModesCsv);
            if (allowed.Count >= 2)
            {
                _modeVoteCandidates = allowed.ToArray();
                IsModeVoteOpen = true;
            }
            else
            {
                _modeVoteCandidates = Array.Empty<TttGameMode>();
                IsModeVoteOpen = false;
                LastWinningMode = allowed.Count == 1 ? allowed[0] : currentMode;
            }
        }

        public bool CastModeVote(ulong steamId, int optionIndex, float nowWorldTime = -1f)
        {
            if (steamId == 0UL ||
                !IsModeVoteOpen ||
                optionIndex < 0 ||
                optionIndex >= _modeVoteCandidates.Length)
            {
                return false;
            }

            if (_modeVotes.TryGetValue(steamId, out int existingOption) && existingOption == optionIndex)
            {
                return false;
            }

            if (nowWorldTime >= 0f &&
                _lastModeVoteTimeBySteamId.TryGetValue(steamId, out float lastVoteTime) &&
                (nowWorldTime - lastVoteTime) < VoteCooldownSeconds)
            {
                return false;
            }

            _modeVotes[steamId] = optionIndex;
            if (nowWorldTime >= 0f)
            {
                _lastModeVoteTimeBySteamId[steamId] = nowWorldTime;
            }

            return true;
        }

        public List<string> GetModeVoteCandidates()
        {
            var list = new List<string>(_modeVoteCandidates.Length);
            if (!IsModeVoteOpen || _modeVoteCandidates.Length == 0)
            {
                return list;
            }

            for (int i = 0; i < _modeVoteCandidates.Length; i++)
            {
                list.Add(_modeVoteCandidates[i].ToString());
            }

            return list;
        }

        public int[] GetModeVoteTallies()
        {
            if (!IsModeVoteOpen || _modeVoteCandidates.Length == 0)
            {
                return Array.Empty<int>();
            }

            int[] tallies = new int[_modeVoteCandidates.Length];
            foreach (int option in _modeVotes.Values)
            {
                if (option >= 0 && option < tallies.Length)
                {
                    tallies[option]++;
                }
            }

            return tallies;
        }

        public TttGameMode ResolveWinningMode(TttGameMode fallback)
        {
            return ResolveWinningMode(fallback, rng: null);
        }

        public TttGameMode ResolveWinningMode(TttGameMode fallback, Random? rng)
        {
            if (!IsModeVoteOpen || _modeVoteCandidates.Length == 0)
            {
                return fallback;
            }

            if (_modeVotes.Count == 0)
            {
                CloseModeVote();
                LastWinningMode = fallback;
                return fallback;
            }

            int[] tallies = GetModeVoteTallies();
            int maxVotes = -1;
            for (int i = 0; i < tallies.Length; i++)
            {
                if (tallies[i] > maxVotes)
                {
                    maxVotes = tallies[i];
                }
            }

            if (maxVotes <= 0)
            {
                CloseModeVote();
                LastWinningMode = fallback;
                return fallback;
            }

            var tiedIndices = new List<int>(tallies.Length);
            for (int i = 0; i < tallies.Length; i++)
            {
                if (tallies[i] == maxVotes)
                {
                    tiedIndices.Add(i);
                }
            }

            int winningIndex = tiedIndices.Count > 1 && rng != null
                ? tiedIndices[rng.Next(tiedIndices.Count)]
                : tiedIndices[0];

            TttGameMode chosen = _modeVoteCandidates[winningIndex];
            CloseModeVote();
            LastWinningMode = chosen;
            return chosen;
        }

        public void CloseModeVote()
        {
            IsModeVoteOpen = false;
            _modeVotes.Clear();
            _lastModeVoteTimeBySteamId.Clear();
            _modeVoteCandidates = Array.Empty<TttGameMode>();
        }

        public static List<RoundMutator> ParseAllowedMutators(string? allowedMutatorsCsv)
        {
            var result = new List<RoundMutator>(5);
            if (string.IsNullOrWhiteSpace(allowedMutatorsCsv))
            {
                return result;
            }

            var seen = new HashSet<RoundMutator>();
            string[] tokens = allowedMutatorsCsv!.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                string token = tokens[i].Trim();
                if (token.Length == 0)
                {
                    continue;
                }

                if (Enum.TryParse(token, ignoreCase: true, out RoundMutator parsed) &&
                    parsed != RoundMutator.None &&
                    Enum.IsDefined(typeof(RoundMutator), parsed) &&
                    seen.Add(parsed))
                {
                    result.Add(parsed);
                }
            }

            return result;
        }

        public static bool IsMutatorCompatibleWithMode(RoundMutator mutator, TttGameMode mode)
        {
            if (mutator == RoundMutator.None)
            {
                return true;
            }

            if ((mutator & RoundMutator.DoubleTraitorsParanoia) != 0 && mode != TttGameMode.ClassicTtt)
            {
                return false;
            }

            return true;
        }

        public static RoundMutator FilterMutatorsForMode(RoundMutator mutators, TttGameMode mode)
        {
            if (mode != TttGameMode.ClassicTtt)
            {
                mutators &= ~RoundMutator.DoubleTraitorsParanoia;
            }

            return mutators;
        }

        public static RoundMutator RollChaosMutator(
            int roundNumber,
            int chaosRoundInterval,
            string? allowedMutatorsCsv,
            TttGameMode activeMode,
            Random? rng = null)
        {
            if (chaosRoundInterval <= 0 || roundNumber <= 0 || (roundNumber % chaosRoundInterval) != 0)
            {
                return RoundMutator.None;
            }

            List<RoundMutator> parsed = ParseAllowedMutators(allowedMutatorsCsv);
            if (parsed.Count == 0)
            {
                return RoundMutator.None;
            }

            var compatible = new List<RoundMutator>(parsed.Count);
            for (int i = 0; i < parsed.Count; i++)
            {
                if (IsMutatorCompatibleWithMode(parsed[i], activeMode))
                {
                    compatible.Add(parsed[i]);
                }
            }

            if (compatible.Count == 0)
            {
                return RoundMutator.None;
            }

            int idx = rng != null
                ? rng.Next(compatible.Count)
                : ((roundNumber / chaosRoundInterval) - 1) % compatible.Count;
            if (idx < 0)
            {
                idx = 0;
            }

            return compatible[idx];
        }

        public void SetCurrentArena(string? arenaName)
        {
            if (string.IsNullOrWhiteSpace(arenaName))
            {
                return;
            }

            string trimmed = arenaName!.Trim();
            if (!ContainsArena(_pool, trimmed))
            {
                _pool.Insert(0, trimmed);
            }

            if (!string.Equals(CurrentArenaName, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                CurrentArenaName = trimmed;
                RoundsPlayedOnCurrentArena = 0;
            }
        }

        public MapVoteStatePacket OnRoundEnded()
        {
            RoundsPlayedOnCurrentArena++;
            _votes.Clear();
            _lastMapVoteTimeBySteamId.Clear();
            LastWinningArena = string.Empty;

            if (RoundsPlayedOnCurrentArena >= RoundsPerArena && EnableMapVote && _pool.Count >= 2)
            {
                IsVoteOpen = true;
                CandidateArenas = BuildCandidateList();
            }
            else
            {
                IsVoteOpen = false;
                CandidateArenas = Array.Empty<string>();
            }

            return GetCurrentState();
        }

        public bool TryCastVote(ulong steamId, int optionIndex, float nowWorldTime = -1f)
        {
            return TryCastVote(steamId, optionIndex, out _, nowWorldTime);
        }

        public bool TryCastVote(ulong steamId, int optionIndex, out MapVoteStatePacket updatedState, float nowWorldTime = -1f)
        {
            if (steamId == 0UL ||
                !IsVoteOpen ||
                optionIndex < 0 ||
                optionIndex >= CandidateArenas.Length)
            {
                updatedState = GetCurrentState();
                return false;
            }

            if (_votes.TryGetValue(steamId, out int existingOption) && existingOption == optionIndex)
            {
                updatedState = GetCurrentState();
                return false;
            }

            if (nowWorldTime >= 0f &&
                _lastMapVoteTimeBySteamId.TryGetValue(steamId, out float lastVoteTime) &&
                (nowWorldTime - lastVoteTime) < VoteCooldownSeconds)
            {
                updatedState = GetCurrentState();
                return false;
            }

            _votes[steamId] = optionIndex;
            if (nowWorldTime >= 0f)
            {
                _lastMapVoteTimeBySteamId[steamId] = nowWorldTime;
            }

            updatedState = GetCurrentState();
            return true;
        }

        public string FinalizeNextArena(Random? rng = null)
        {
            if (_pool.Count == 0)
            {
                return CurrentArenaName;
            }

            if (IsVoteOpen && CandidateArenas.Length > 0)
            {
                int[] counts = ComputeVoteCounts();
                int maxVotes = -1;
                for (int i = 0; i < counts.Length; i++)
                {
                    if (counts[i] > maxVotes)
                    {
                        maxVotes = counts[i];
                    }
                }

                var tiedIndices = new List<int>(counts.Length);
                for (int i = 0; i < counts.Length; i++)
                {
                    if (counts[i] == maxVotes)
                    {
                        tiedIndices.Add(i);
                    }
                }

                int winningIndex = tiedIndices.Count > 1 && rng != null
                    ? tiedIndices[rng.Next(tiedIndices.Count)]
                    : tiedIndices[0];

                string chosen = CandidateArenas[winningIndex];
                if (string.Equals(chosen, RandomOptionLabel, StringComparison.OrdinalIgnoreCase))
                {
                    chosen = PickNonRepeatingArena(rng);
                }

                IsVoteOpen = false;
                _votes.Clear();
                _lastMapVoteTimeBySteamId.Clear();
                CandidateArenas = Array.Empty<string>();
                LastWinningArena = chosen;
                RoundsPlayedOnCurrentArena = 0;

                if (!string.Equals(chosen, CurrentArenaName, StringComparison.OrdinalIgnoreCase))
                {
                    CurrentArenaName = chosen;
                }

                return CurrentArenaName;
            }

            if (RoundsPlayedOnCurrentArena >= RoundsPerArena)
            {
                RoundsPlayedOnCurrentArena = 0;
                if (_pool.Count >= 2)
                {
                    string next = PeekSequentialNextArena();
                    if (!string.Equals(next, CurrentArenaName, StringComparison.OrdinalIgnoreCase))
                    {
                        CurrentArenaName = next;
                    }

                    LastWinningArena = CurrentArenaName;
                }
            }

            return CurrentArenaName;
        }

        public string PeekSequentialNextArena()
        {
            if (_pool.Count == 0)
            {
                return CurrentArenaName;
            }

            int idx = IndexOfArena(_pool, CurrentArenaName);
            if (idx < 0)
            {
                return _pool[0];
            }

            return _pool[(idx + 1) % _pool.Count];
        }

        public MapVoteStatePacket GetCurrentState()
        {
            return new MapVoteStatePacket
            {
                CandidateArenas = CandidateArenas.Length > 0
                    ? (string[])CandidateArenas.Clone()
                    : Array.Empty<string>(),
                VoteCounts = ComputeVoteCounts(),
                WinningArena = LastWinningArena
            };
        }

        public void CloseVote()
        {
            IsVoteOpen = false;
            _votes.Clear();
            _lastMapVoteTimeBySteamId.Clear();
            CandidateArenas = Array.Empty<string>();
            CloseModeVote();
        }

        public void Reset()
        {
            RoundsPlayedOnCurrentArena = 0;
            IsVoteOpen = false;
            _votes.Clear();
            _lastMapVoteTimeBySteamId.Clear();
            CandidateArenas = Array.Empty<string>();
            LastWinningArena = string.Empty;
            CloseModeVote();
            LastWinningMode = TttGameMode.ClassicTtt;
        }

        private string[] BuildCandidateList()
        {
            var candidates = new List<string>(MaxExplicitCandidates + 1);
            int startIdx = IndexOfArena(_pool, CurrentArenaName);
            if (startIdx < 0)
            {
                startIdx = 0;
            }

            for (int offset = 1; offset <= _pool.Count && candidates.Count < MaxExplicitCandidates; offset++)
            {
                string arena = _pool[(startIdx + offset) % _pool.Count];
                if (_pool.Count >= 2 &&
                    string.Equals(arena, CurrentArenaName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!ContainsArena(candidates, arena))
                {
                    candidates.Add(arena);
                }
            }

            candidates.Add(RandomOptionLabel);
            return candidates.ToArray();
        }

        private string PickNonRepeatingArena(Random? rng)
        {
            var choices = new List<string>(_pool.Count);
            for (int i = 0; i < _pool.Count; i++)
            {
                if (!string.Equals(_pool[i], CurrentArenaName, StringComparison.OrdinalIgnoreCase))
                {
                    choices.Add(_pool[i]);
                }
            }

            if (choices.Count == 0)
            {
                return CurrentArenaName;
            }

            return rng != null ? choices[rng.Next(choices.Count)] : choices[0];
        }

        private int[] ComputeVoteCounts()
        {
            if (CandidateArenas.Length == 0)
            {
                return Array.Empty<int>();
            }

            int[] counts = new int[CandidateArenas.Length];
            foreach (int option in _votes.Values)
            {
                if (option >= 0 && option < counts.Length)
                {
                    counts[option]++;
                }
            }

            return counts;
        }

        private void DiscoverCustomArenas(string? dir, HashSet<string> seen)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                return;
            }

            try
            {
                string[] blueprints = Directory.GetFiles(dir!, "*.blueprint", SearchOption.TopDirectoryOnly);
                Array.Sort(blueprints, StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < blueprints.Length; i++)
                {
                    string name = Path.GetFileNameWithoutExtension(blueprints[i]).Trim();
                    if (name.Length == 0 ||
                        string.Equals(name, RandomOptionLabel, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string entitiesPath = Path.Combine(dir!, name + ".entities.json");
                    if (File.Exists(entitiesPath) && seen.Add(name))
                    {
                        _pool.Add(name);
                    }
                }
            }
            catch
            {
                // Ignore filesystem discovery errors so built-in rotation remains available.
            }
        }

        private static string? TryResolveDefaultCustomArenaDir()
        {
            try
            {
                return TryResolveBepInExArenasDir();
            }
            catch
            {
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string? TryResolveBepInExArenasDir()
        {
            string? cfgDir = BepInEx.Paths.ConfigPath;
            if (string.IsNullOrWhiteSpace(cfgDir))
            {
                return null;
            }

            return Path.Combine(cfgDir, "ValheimTTT", "Arenas");
        }

        private static bool ContainsArena(IReadOnlyList<string> list, string name)
        {
            return IndexOfArena(list, name) >= 0;
        }

        private static int IndexOfArena(IReadOnlyList<string> list, string name)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
