using System;
using System.Runtime.CompilerServices;
using ValheimTTT.Core;

namespace ValheimTTT.Config
{
    /// <summary>
    /// Guards ValheimTTT activation per world/session so survival worlds and player .fch
    /// character saves remain untouched unless TTT is explicitly active for the session.
    /// </summary>
    public static class TttSessionGate
    {
        public static bool IsActiveSession { get; private set; }
        public static bool IsProfileSaveBlockedForSession { get; private set; }
        public static bool RuntimeForceEnabled { get; private set; }
        public static bool HasEvaluatedSession { get; private set; }
        public static string ActiveWorldName { get; private set; } = string.Empty;

        public static event Action<bool>? OnSessionActivationChanged;

        /// <summary>
        /// Pure-C# activation decision matrix (zero Unity/Valheim dependencies).
        /// </summary>
        public static bool ShouldActivateForWorld(
            bool configEnabled,
            WorldActivationMode mode,
            bool isDedicated,
            string? worldName,
            bool cliOrEnvForce,
            bool runtimeForceEnabled)
        {
            if (!configEnabled)
            {
                return false;
            }

            if (runtimeForceEnabled || cliOrEnvForce)
            {
                return true;
            }

            return mode switch
            {
                WorldActivationMode.Always => true,
                WorldActivationMode.DedicatedOnly => isDedicated,
                WorldActivationMode.TttWorldsOnly => isDedicated || IsTttWorldName(worldName),
                _ => isDedicated || IsTttWorldName(worldName)
            };
        }

        public static bool IsTttWorldName(string? worldName)
        {
            if (string.IsNullOrWhiteSpace(worldName))
            {
                return false;
            }

            string trimmed = worldName!.Trim();
            return trimmed.StartsWith("TTT", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.EndsWith("TTT", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.IndexOf("_TTT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf("-TTT", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool HasCliOrEnvForceFlag()
        {
            try
            {
                if (IsTruthyEnvVar("VALHEIMTTT_ENABLE") || IsTruthyEnvVar("VALHEIM_TTT"))
                {
                    return true;
                }

                string[] args = Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--ttt", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(args[i], "-ttt", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch (Exception)
            {
                // Ignore restricted environment lookups.
            }

            return false;
        }

        private static bool IsTruthyEnvVar(string name)
        {
            string? env = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(env))
            {
                return false;
            }

            string v = env!.Trim();
            return string.Equals(v, "1", StringComparison.Ordinal) ||
                   string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(v, "yes", StringComparison.OrdinalIgnoreCase);
        }

        public static bool ActivateServerSession(
            string? worldName,
            bool isDedicated,
            bool runtimeForce = false)
        {
            bool configEnabled = TttConfig.Instance == null || TttConfig.Instance.Enabled.Value;
            WorldActivationMode mode = TttConfig.Instance != null
                ? TttConfig.Instance.ParsedWorldActivationMode
                : WorldActivationMode.TttWorldsOnly;
            bool cliOrEnv = HasCliOrEnvForceFlag();

            return ActivateServerSession(configEnabled, mode, isDedicated, worldName, cliOrEnv, runtimeForce);
        }

        public static bool ActivateServerSession(
            bool configEnabled,
            WorldActivationMode mode,
            bool isDedicated,
            string? worldName,
            bool cliOrEnvForce,
            bool runtimeForce = false)
        {
            if (runtimeForce)
            {
                RuntimeForceEnabled = true;
            }

            bool previous = IsActiveSession;
            bool active = ShouldActivateForWorld(
                configEnabled,
                mode,
                isDedicated,
                worldName,
                cliOrEnvForce,
                RuntimeForceEnabled);

            ActiveWorldName = worldName ?? string.Empty;
            HasEvaluatedSession = true;
            IsActiveSession = active;
            if (active)
            {
                // Once TTT activates in a session, keep .fch profile save blocking latched
                // until shutdown completes so arena loadouts/positions never overwrite survival saves.
                IsProfileSaveBlockedForSession = true;
            }

            if (previous != active)
            {
                OnSessionActivationChanged?.Invoke(active);
            }

            return active;
        }

        public static void ActivateClientSessionFromServerConfig(bool serverEnabled)
        {
            bool previous = IsActiveSession;
            HasEvaluatedSession = true;
            IsActiveSession = serverEnabled;
            if (serverEnabled)
            {
                IsProfileSaveBlockedForSession = true;
            }

            if (previous != serverEnabled)
            {
                OnSessionActivationChanged?.Invoke(serverEnabled);
            }
        }

        public static void ResetOnShutdownComplete()
        {
            bool previous = IsActiveSession;
            IsActiveSession = false;
            IsProfileSaveBlockedForSession = false;
            RuntimeForceEnabled = false;
            HasEvaluatedSession = false;
            ActiveWorldName = string.Empty;

            if (previous)
            {
                OnSessionActivationChanged?.Invoke(false);
            }
        }

        /// <summary>
        /// Returns true when either running in headless unit tests (ZNet.instance == null, falling back to
        /// TttConfig.Instance == null || TttConfig.Instance.Enabled.Value) or inside an active TTT session.
        /// </summary>
        public static bool IsActiveOrHeadlessTest
        {
            get
            {
                if (IsZNetNull())
                {
                    return TttConfig.Instance == null || TttConfig.Instance.Enabled.Value;
                }

                return IsActiveSession;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsZNetNull()
        {
            return ZNet.instance == null;
        }
    }
}
