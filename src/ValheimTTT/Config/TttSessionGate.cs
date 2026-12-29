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
        public const string CrossModAppDomainKey = "ValheimPartyMods.ActiveGamemode";
        public const string CrossModGamemodeId = "TTT";

        public static bool IsActiveSession { get; private set; }
        public static bool IsProfileSaveBlockedForSession { get; private set; }
        public static bool RuntimeForceEnabled { get; private set; }
        public static bool RuntimeForceDisabled { get; private set; }
        public static bool AllowProfileSaveDuringCleanup { get; set; }
        public static bool HasEvaluatedSession { get; private set; }
        public static string ActiveWorldName { get; private set; } = string.Empty;

        public static event Action<bool>? OnSessionActivationChanged;

        public static bool IsOtherPartyModActive(out string otherMod)
        {
            otherMod = string.Empty;
            try
            {
                object? value = AppDomain.CurrentDomain.GetData(CrossModAppDomainKey);
                if (value is string activeMode &&
                    !string.IsNullOrWhiteSpace(activeMode) &&
                    !string.Equals(activeMode.Trim(), CrossModGamemodeId, StringComparison.OrdinalIgnoreCase))
                {
                    otherMod = activeMode.Trim();
                    return true;
                }
            }
            catch (Exception)
            {
                // Ignore restricted AppDomain lookups.
            }

            return false;
        }

        private static void SyncCrossModAppDomainKey(bool active)
        {
            try
            {
                if (active)
                {
                    AppDomain.CurrentDomain.SetData(CrossModAppDomainKey, CrossModGamemodeId);
                }
                else
                {
                    object? current = AppDomain.CurrentDomain.GetData(CrossModAppDomainKey);
                    if (current is string s &&
                        string.Equals(s.Trim(), CrossModGamemodeId, StringComparison.OrdinalIgnoreCase))
                    {
                        AppDomain.CurrentDomain.SetData(CrossModAppDomainKey, null);
                    }
                }
            }
            catch (Exception)
            {
                // Ignore restricted AppDomain writes.
            }
        }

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
                WorldActivationMode.TttWorldNamesOnly => IsTttWorldName(worldName),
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
                RuntimeForceDisabled = false;
                RuntimeForceEnabled = true;
            }

            bool previous = IsActiveSession;
            bool active = !RuntimeForceDisabled && ShouldActivateForWorld(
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

            SyncCrossModAppDomainKey(active);

            if (previous != active)
            {
                OnSessionActivationChanged?.Invoke(active);
            }

            return active;
        }

        public static bool DeactivateServerSession()
        {
            bool previous = IsActiveSession;
            RuntimeForceDisabled = true;
            RuntimeForceEnabled = false;
            HasEvaluatedSession = true;
            IsActiveSession = false;
            SyncCrossModAppDomainKey(false);

            if (previous)
            {
                OnSessionActivationChanged?.Invoke(false);
            }

            return previous;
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

            SyncCrossModAppDomainKey(serverEnabled);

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
            RuntimeForceDisabled = false;
            AllowProfileSaveDuringCleanup = false;
            HasEvaluatedSession = false;
            ActiveWorldName = string.Empty;
            SyncCrossModAppDomainKey(false);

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
                try
                {
                    if (IsZNetNull())
                    {
                        return TttConfig.Instance == null || TttConfig.Instance.Enabled.Value;
                    }
                }
                catch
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
