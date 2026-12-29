using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;

namespace ValheimTTT.Core
{
    /// <summary>
    /// Zero-dependency pure-BCL AppDomain bus adapter connecting ValheimTTT to ValheimPartyHub.
    /// Uses only mscorlib/System types so ValheimTTT runs identically with or without PartyHub installed.
    /// </summary>
    public static class PartyHubBridge
    {
        public const string ProvidersKey = "ValheimPartyMods.Providers";
        public const string RoundCompletedKey = "ValheimPartyMods.OnRoundCompleted";
        public const string ActiveGamemodeKey = "ValheimPartyMods.ActiveGamemode";
        public const string ModId = "TTT";

        private static readonly object BusLock = new object();

        public static void Register(
            string displayName,
            string version,
            string menuKey,
            string[] subModes,
            Func<string[]> getArenas,
            Func<IDictionary<string, object>, bool> startLegServer,
            Action<string> stopLegServer,
            Func<bool> isActive)
        {
            if (getArenas == null) throw new ArgumentNullException(nameof(getArenas));
            if (startLegServer == null) throw new ArgumentNullException(nameof(startLegServer));
            if (stopLegServer == null) throw new ArgumentNullException(nameof(stopLegServer));
            if (isActive == null) throw new ArgumentNullException(nameof(isActive));

            ConcurrentDictionary<string, IDictionary<string, object>> providers = GetOrCreateProviders();
            providers[ModId] = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["ModId"] = ModId,
                ["DisplayName"] = string.IsNullOrWhiteSpace(displayName) ? "Trouble in Valheim (TTT)" : displayName.Trim(),
                ["Version"] = string.IsNullOrWhiteSpace(version) ? TttConstants.PluginVersion : version.Trim(),
                ["MenuKey"] = string.IsNullOrWhiteSpace(menuKey) ? "F6" : menuKey.Trim(),
                ["SubModes"] = subModes ?? Array.Empty<string>(),
                ["GetArenas"] = getArenas,
                ["StartLegServer"] = startLegServer,
                ["StopLegServer"] = stopLegServer,
                ["IsActive"] = isActive
            };
        }

        public static void Unregister()
        {
            if (AppDomain.CurrentDomain.GetData(ProvidersKey) is ConcurrentDictionary<string, IDictionary<string, object>> providers)
            {
                providers.TryRemove(ModId, out _);
            }
        }

        public static void PublishRoundCompleted(IDictionary<string, object>? summary)
        {
            if (summary == null)
            {
                return;
            }

            if (AppDomain.CurrentDomain.GetData(RoundCompletedKey) is not IList<Action<IDictionary<string, object>>> listeners)
            {
                return;
            }

            Action<IDictionary<string, object>>[] snapshot;
            lock (listeners)
            {
                snapshot = new Action<IDictionary<string, object>>[listeners.Count];
                listeners.CopyTo(snapshot, 0);
            }

            for (int i = 0; i < snapshot.Length; i++)
            {
                try
                {
                    snapshot[i]?.Invoke(summary);
                }
                catch
                {
                    // Isolate subscriber errors so PartyHub listeners never disrupt TTT round-end flow.
                }
            }
        }

        public static IDictionary<string, object> BuildRoundCompletedPayload(
            string? subMode,
            string? arena,
            int roundIndex,
            int targetRounds,
            bool isLegComplete,
            IList<IDictionary<string, object>>? players)
        {
            int safeRoundIndex = roundIndex < 1 ? 1 : roundIndex;
            int safeTargetRounds = targetRounds < 1 ? 1 : targetRounds;

            var playerList = new List<IDictionary<string, object>>();
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    IDictionary<string, object>? entry = players[i];
                    if (entry != null)
                    {
                        playerList.Add(entry);
                    }
                }
            }

            return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["ModId"] = ModId,
                ["SubMode"] = string.IsNullOrWhiteSpace(subMode) ? "ClassicTtt" : subMode!.Trim(),
                ["Arena"] = string.IsNullOrWhiteSpace(arena) ? "FjordKeep" : arena!.Trim(),
                ["RoundIndex"] = safeRoundIndex,
                ["TargetRounds"] = safeTargetRounds,
                ["IsLegComplete"] = isLegComplete,
                ["Players"] = playerList
            };
        }

        public static IDictionary<string, object> BuildPlayerEntry(
            ulong steamId64,
            string? displayName,
            bool wonRound,
            int placement,
            float rawScore,
            bool isMvp = false,
            string? mvpTitle = null)
        {
            return BuildPlayerEntry(
                FormatSteamId(steamId64),
                displayName,
                wonRound,
                placement,
                rawScore,
                isMvp,
                mvpTitle);
        }

        public static IDictionary<string, object> BuildPlayerEntry(
            string? steamId,
            string? displayName,
            bool wonRound,
            int placement,
            float rawScore,
            bool isMvp = false,
            string? mvpTitle = null)
        {
            float safeScore = float.IsNaN(rawScore) || float.IsInfinity(rawScore) ? 0f : rawScore;
            int safePlacement = placement < 0 ? 0 : placement;

            return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["SteamId"] = NormalizeSteamId(steamId),
                ["DisplayName"] = string.IsNullOrWhiteSpace(displayName) ? "Viking" : displayName!.Trim(),
                ["WonRound"] = wonRound,
                ["Placement"] = safePlacement,
                ["RawScore"] = safeScore,
                ["IsMvp"] = isMvp,
                ["MvpTitle"] = string.IsNullOrWhiteSpace(mvpTitle) ? string.Empty : mvpTitle!.Trim()
            };
        }

        public static string FormatSteamId(ulong steamId64)
        {
            return steamId64 == 0UL
                ? string.Empty
                : "Steam_" + steamId64.ToString(CultureInfo.InvariantCulture);
        }

        public static string NormalizeSteamId(string? rawSteamId)
        {
            if (string.IsNullOrWhiteSpace(rawSteamId))
            {
                return string.Empty;
            }

            string trimmed = rawSteamId!.Trim();
            if (trimmed.StartsWith("Steam_", StringComparison.OrdinalIgnoreCase))
            {
                string suffix = trimmed.Substring("Steam_".Length);
                return ulong.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsed) && parsed > 0UL
                    ? "Steam_" + parsed.ToString(CultureInfo.InvariantCulture)
                    : trimmed;
            }

            if (ulong.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out ulong bareId) && bareId > 0UL)
            {
                return "Steam_" + bareId.ToString(CultureInfo.InvariantCulture);
            }

            return trimmed;
        }

        private static ConcurrentDictionary<string, IDictionary<string, object>> GetOrCreateProviders()
        {
            if (AppDomain.CurrentDomain.GetData(ProvidersKey) is ConcurrentDictionary<string, IDictionary<string, object>> existing)
            {
                return existing;
            }

            lock (BusLock)
            {
                if (AppDomain.CurrentDomain.GetData(ProvidersKey) is ConcurrentDictionary<string, IDictionary<string, object>> lockedExisting)
                {
                    return lockedExisting;
                }

                var created = new ConcurrentDictionary<string, IDictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
                AppDomain.CurrentDomain.SetData(ProvidersKey, created);
                return created;
            }
        }
    }
}
