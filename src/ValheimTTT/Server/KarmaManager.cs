using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ValheimTTT.Core;

namespace ValheimTTT.Server
{
    public sealed class KarmaManager
    {
        private readonly Dictionary<ulong, int> _ledger = new Dictionary<ulong, int>();
        private readonly string? _overridePath;

        public KarmaManager(string? jsonPath = null)
        {
            _overridePath = jsonPath;
        }

        public static int ClampKarma(int value, int minKarma = 100, int maxKarma = 1000)
        {
            if (minKarma > maxKarma)
            {
                int tmp = minKarma;
                minKarma = maxKarma;
                maxKarma = tmp;
            }

            if (value < minKarma) return minKarma;
            if (value > maxKarma) return maxKarma;
            return value;
        }

        /// <summary>
        /// GMod TTT quadratic Karma damage scaling: 1 - 0.0000025 * (maxKarma - karma)^2, clamped to [0.5f, 1.0f].
        /// </summary>
        public static float ComputeDamageScale(int karma, int minKarma = 100, int maxKarma = 1000)
        {
            return ComputeDamageScale(karma, minKarma, maxKarma, damageScalingEnabled: true, minDamageMultiplier: 0.5f);
        }

        /// <summary>
        /// Configurable GMod TTT quadratic Karma damage scaling.
        /// Returns 1.0f when damageScalingEnabled is false; otherwise clamps to [minDamageMultiplier, 1.0f].
        /// </summary>
        public static float ComputeDamageScale(
            int karma,
            int minKarma,
            int maxKarma,
            bool damageScalingEnabled,
            float minDamageMultiplier)
        {
            if (!damageScalingEnabled)
            {
                return 1.0f;
            }

            float floor = Math.Max(0.25f, Math.Min(1.0f, minDamageMultiplier));
            int effectiveMax = Math.Max(minKarma, maxKarma);
            int clamped = ClampKarma(karma, minKarma, maxKarma);
            float diff = effectiveMax - clamped;
            float scale = 1.0f - 0.0000025f * diff * diff;
            if (scale < floor) return floor;
            if (scale > 1.0f) return 1.0f;
            return scale;
        }

        /// <summary>
        /// RDM friendly damage penalty proportional to victim's Karma: damage * 0.25 * (victimKarma / maxKarma).
        /// </summary>
        public static int ComputeDamagePenalty(float damageDealt, int victimKarma, int maxKarma = 1000)
        {
            if (damageDealt <= 0f)
            {
                return 0;
            }

            float denom = Math.Max(1f, maxKarma);
            float victimFactor = Math.Max(0.1f, Math.Min(1.0f, victimKarma / denom));
            int penalty = (int)Math.Round(damageDealt * 0.25f * victimFactor);
            return Math.Max(1, penalty);
        }

        /// <summary>
        /// Returns true if both roles belong to the same team (Innocent/Detective/Glitch/Phantom vs Traitors vs Infected).
        /// Jester and Hunter are neutral/solo and are never on the same team as any other role.
        /// </summary>
        public static bool IsSameTeam(TttRole a, TttRole b)
        {
            if (a == TttRole.None || b == TttRole.None ||
                a == TttRole.Jester || b == TttRole.Jester ||
                a == TttRole.Hunter || b == TttRole.Hunter)
            {
                return false;
            }

            if (a == TttRole.Traitor && b == TttRole.Traitor)
            {
                return true;
            }

            if (a == TttRole.Infected && b == TttRole.Infected)
            {
                return true;
            }

            return a.IsInnocentTeam() && b.IsInnocentTeam();
        }

        /// <summary>
        /// Kill Karma delta: -150 RDM penalty for friendly kill, +35 for justified Traitor/Enemy kill,
        /// and 0 when Jester is involved (neutral/solo role).
        /// </summary>
        public static int ComputeKillDelta(TttRole attackerRole, TttRole victimRole, int victimKarma)
        {
            return ComputeKillDelta(attackerRole, victimRole, victimKarma, teamKillPenalty: 150, enemyKillReward: 35);
        }

        /// <summary>
        /// Configurable kill Karma delta using server-configured teamKillPenalty and enemyKillReward.
        /// </summary>
        public static int ComputeKillDelta(
            TttRole attackerRole,
            TttRole victimRole,
            int victimKarma,
            int teamKillPenalty,
            int enemyKillReward)
        {
            _ = victimKarma;
            if (attackerRole == TttRole.None ||
                victimRole == TttRole.None ||
                attackerRole == TttRole.Jester ||
                victimRole == TttRole.Jester)
            {
                return 0;
            }

            if (IsSameTeam(attackerRole, victimRole))
            {
                return -Math.Max(0, teamKillPenalty);
            }

            return Math.Max(0, enemyKillReward);
        }

        public static bool ShouldAutoKick(
            int karma,
            bool autoKickEnabled,
            int kickThreshold,
            bool isAdminExempt)
        {
            return autoKickEnabled && !isAdminExempt && karma < kickThreshold;
        }

        public int ApplyCleanRoundBonus(
            ulong steamId,
            int cleanRoundBonus = 10,
            int minKarma = 100,
            int maxKarma = 1000)
        {
            if (cleanRoundBonus <= 0)
            {
                return GetKarma(steamId, maxKarma);
            }

            return ApplyDelta(steamId, cleanRoundBonus, minKarma, maxKarma);
        }

        public int GetKarma(ulong steamId, int defaultKarma = 1000)
        {
            if (_ledger.TryGetValue(steamId, out int karma))
            {
                return karma;
            }

            _ledger[steamId] = defaultKarma;
            return defaultKarma;
        }

        public void SetKarma(ulong steamId, int karma, int minKarma = 100, int maxKarma = 1000)
        {
            _ledger[steamId] = ClampKarma(karma, minKarma, maxKarma);
        }

        public int ApplyDelta(ulong steamId, int delta, int minKarma = 100, int maxKarma = 1000)
        {
            int current = GetKarma(steamId, maxKarma);
            int updated = ClampKarma(current + delta, minKarma, maxKarma);
            _ledger[steamId] = updated;
            return updated;
        }

        public IReadOnlyDictionary<ulong, int> Snapshot()
        {
            return _ledger;
        }

        public void Load(int minKarma = 100, int maxKarma = 1000)
        {
            string? path = ResolvePath();
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return;
            }

            try
            {
                string raw = File.ReadAllText(path!, Encoding.UTF8);
                ParseSimpleJsonLedger(raw, minKarma, maxKarma);
            }
            catch
            {
                // Ignore corrupt karma file on startup rather than crashing server.
            }
        }

        public void Save()
        {
            string? path = ResolvePath();
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            string tmpPath = path! + ".tmp";
            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir!);
                }

                var sb = new StringBuilder();
                sb.AppendLine("{");
                int index = 0;
                int count = _ledger.Count;
                foreach (KeyValuePair<ulong, int> kv in _ledger)
                {
                    index++;
                    string comma = index < count ? "," : string.Empty;
                    sb.Append("  \"")
                      .Append(kv.Key.ToString(CultureInfo.InvariantCulture))
                      .Append("\": ")
                      .Append(kv.Value.ToString(CultureInfo.InvariantCulture))
                      .AppendLine(comma);
                }
                sb.AppendLine("}");

                File.WriteAllText(tmpPath, sb.ToString(), Encoding.UTF8);

                if (File.Exists(path!))
                {
                    try
                    {
                        File.Replace(tmpPath, path!, destinationBackupFileName: null);
                    }
                    catch
                    {
                        File.Delete(path!);
                        File.Move(tmpPath, path!);
                    }
                }
                else
                {
                    File.Move(tmpPath, path!);
                }
            }
            catch
            {
                // Non-fatal persistence failure.
                try
                {
                    if (File.Exists(tmpPath))
                    {
                        File.Delete(tmpPath);
                    }
                }
                catch
                {
                    // Ignore cleanup failure.
                }
            }
        }

        private string? ResolvePath()
        {
            if (!string.IsNullOrWhiteSpace(_overridePath))
            {
                return _overridePath;
            }

            return TryResolveBepInExConfigPath();
        }

        private static string? TryResolveBepInExConfigPath()
        {
            try
            {
                string? cfgDir = BepInEx.Paths.ConfigPath;
                if (!string.IsNullOrWhiteSpace(cfgDir))
                {
                    return Path.Combine(cfgDir, "ValheimTTT.karma.json");
                }
            }
            catch
            {
                // BepInEx not initialized in unit tests.
            }

            return null;
        }

        private void ParseSimpleJsonLedger(string json, int minKarma, int maxKarma)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            int i = 0;
            int len = json.Length;
            while (i < len)
            {
                int q1 = json.IndexOf('"', i);
                if (q1 < 0) break;
                int q2 = json.IndexOf('"', q1 + 1);
                if (q2 < 0) break;

                string keyStr = json.Substring(q1 + 1, q2 - q1 - 1);
                int colon = json.IndexOf(':', q2 + 1);
                if (colon < 0) break;

                int valStart = colon + 1;
                while (valStart < len && (char.IsWhiteSpace(json[valStart]) || json[valStart] == '"'))
                {
                    valStart++;
                }

                int valEnd = valStart;
                while (valEnd < len && (char.IsDigit(json[valEnd]) || json[valEnd] == '-'))
                {
                    valEnd++;
                }

                if (valEnd > valStart &&
                    ulong.TryParse(keyStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong steamId) &&
                    int.TryParse(json.Substring(valStart, valEnd - valStart), NumberStyles.Integer, CultureInfo.InvariantCulture, out int karma))
                {
                    _ledger[steamId] = ClampKarma(karma, minKarma, maxKarma);
                }

                i = valEnd + 1;
            }
        }
    }
}
