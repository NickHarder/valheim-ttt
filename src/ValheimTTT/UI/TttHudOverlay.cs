using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Death;
using ValheimTTT.Network;
using ValheimTTT.Spectator;

namespace ValheimTTT.UI
{
    public sealed class TttHudOverlay : MonoBehaviour
    {
        private static readonly float[] HitmarkerAngles = { 45f, 135f, 225f, 315f };
        private static readonly List<(Vector3 Position, float RemainingFuse)> _c4Scratch =
            new List<(Vector3 Position, float RemainingFuse)>(8);
        private static readonly List<(Vector3 WorldPos, string Label)> _traitorBotScratch =
            new List<(Vector3 WorldPos, string Label)>(16);
        private static bool _worldNameCacheInitialized;

        private static class WorldNameCache
        {
            public static readonly Dictionary<ZDOID, string> ById = new Dictionary<ZDOID, string>();
        }

        private static TttHudOverlay? _instance;
        private static bool _eventsWired;

        private static RoundStatePacket _roundState = new RoundStatePacket { Phase = RoundPhase.Wait };
        private static TttRole _role = TttRole.None;
        private static int _credits;
        private static bool _hasGlitchWarning;
        private static string _voiceStatus = "IDLE";
        private static string _dnaStatus = string.Empty;
        private static float _dnaStatusUntilTime;
        private static string _arenaPresetLabel = string.Empty;

        // Murder Mode Shard Progress & Friendly-Fire Blind Penalty
        private static int _shardsCollected;
        private static int _shardsRequired = 5;
        private static float _blindUntilTime;

        // Config / Keybind Change Invalidation Counters
        private static bool _keybindEventsWired;
        private static int _keybindRevision;

        // 4.5s Center-Screen Role Reveal Splash Card
        private static TttRole _bannerRole = TttRole.None;
        private static string _bannerSubtitle = string.Empty;
        private static string _bannerNewcomerCue = string.Empty;
        private static string _bannerHotkeys = string.Empty;
        private static float _bannerUntilTime;

        // One-Time Dormant World Spawn Hint (when TTT is inactive & PropHunt is not active)
        private static string _dormantHintWorldShown = string.Empty;
        private static float _dormantHintUntilTime;

        // 2D Crosshair Hitmarker
        private static float _hitmarkerUntilTime;
        private static bool _hitmarkerHeadshot;

        // Event / Credit-Earned Toast
        private static string _toastMessage = string.Empty;
        private static float _toastUntilTime;

        // 3D World-to-Screen Overlays (Traitors, DNA, Radar, Medium Spirit Echoes, Detective Ward Pings)
        private struct ActiveWardPing
        {
            public int WardUid;
            public Vector3 Position;
            public string Reason;
            public float ExpiresAtUnscaledTime;
        }

        private readonly struct WardPingLabelKey : IEquatable<WardPingLabelKey>
        {
            public readonly int WardUid;
            public readonly int DistMeters;
            public readonly string Reason;

            public WardPingLabelKey(int wardUid, int distMeters, string reason)
            {
                WardUid = wardUid;
                DistMeters = distMeters;
                Reason = reason ?? string.Empty;
            }

            public bool Equals(WardPingLabelKey other) =>
                WardUid == other.WardUid &&
                DistMeters == other.DistMeters &&
                string.Equals(Reason, other.Reason, StringComparison.Ordinal);

            public override bool Equals(object? obj) => obj is WardPingLabelKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = 17;
                    hash = hash * 31 + WardUid;
                    hash = hash * 31 + DistMeters;
                    hash = hash * 31 + StringComparer.Ordinal.GetHashCode(Reason);
                    return hash;
                }
            }
        }

        private const float WardPingDisplaySeconds = 6.0f;
        private const float WardPingDistantChimeThresholdMeters = 36f;
        private const int MaxActiveWardPings = 16;

        private static readonly HashSet<ulong> FellowTraitorIds = new HashSet<ulong>();
        private static bool _hasDnaPingPos;
        private static Vector3 _dnaPingWorldPos;
        private static float _dnaPingRemainingSec;
        private static readonly List<RadarBlipInfo> RadarBlips = new List<RadarBlipInfo>();
        private static float _radarPingTimestamp = -1000f;
        private static readonly List<ActiveWardPing> ActiveWardPings = new List<ActiveWardPing>(8);

        // Fenrir Eclipse Blackout, Ashlands Cinder Storm & Medium Spirit Echo State
        private const float SpiritEchoDisplaySeconds = 11.5f;
        private const int MaxSpiritWispPoolSize = 16;
        private const float SpiritWispBaseHeightMeters = 1.2f;
        private const float SpiritWispBobAmplitudeMeters = 0.16f;
        private const float SpiritWispBobSpeed = 2.4f;

        private static bool _eclipseActive;
        private static float _eclipseEndUnscaledTime;
        private static string _eclipseTriggeredBy = string.Empty;
        private static bool _cinderStormActive;
        private static float _cinderStormEndUnscaledTime;
        private static bool _ravenFogActive;
        private static float _ravenFogEndUnscaledTime;
        private static int _lastRavenFogBannerSec = -1;
        private static string _cachedRavenFogBannerText = string.Empty;
        private static readonly List<SpiritEchoEntry> SpiritEchoes = new List<SpiritEchoEntry>(16);
        private static float _spiritEchoReceivedTime = -1000f;
        private static readonly List<GameObject> SpiritWispPool = new List<GameObject>(16);
        private static readonly List<Vector3> SpiritWispBasePositions = new List<Vector3>(16);
        private static GameObject? _spiritWispStagingHolder;
        private static Material? _spiritWispMaterial;
        private static Material? _spiritWispParticleMaterial;

        // Zero-GC Plain-Text Shadow Cache (for transparent gold drop-shadowed top-center HUD text)
        private static readonly Dictionary<string, string> _plainShadowTextCache =
            new Dictionary<string, string>(64, StringComparer.Ordinal);

        // Zero-GC World Marker & Banner String Caches
        private static readonly Dictionary<int, string> _c4LabelCache = new Dictionary<int, string>(64);
        private static readonly Dictionary<int, string> _radarBlipLabelCache = new Dictionary<int, string>(128);
        private static readonly Dictionary<long, string> _spiritEchoLabelCache = new Dictionary<long, string>(128);
        private static readonly Dictionary<WardPingLabelKey, string> _wardPingLabelCache = new Dictionary<WardPingLabelKey, string>(64);

        private static int _lastDnaMarkerDistMeters = -1;
        private static int _lastDnaMarkerRemainingSec = -1;
        private static string _cachedDnaMarkerLabel = string.Empty;

        private static int _lastEclipseBannerSec = -1;
        private static string _lastEclipseBannerTrigger = string.Empty;
        private static string _cachedEclipseBannerText = string.Empty;

        private static int _lastCinderStormBannerSec = -1;
        private static string _cachedCinderStormBannerText = string.Empty;

        private static int _lastRavenScoutBannerSec = -1;
        private static string _cachedRavenScoutBannerText = string.Empty;

        private static int _lastDormantHintKeybindRev = -1;
        private static string _cachedDormantHintText = string.Empty;

        private static int _lastWaitBannerPlayers = -1;
        private static int _lastWaitBannerMinPlayers = -1;
        private static int _lastWaitBannerKeybindRev = -1;
        private static string _cachedWaitBannerText = string.Empty;

        private static int _lastBlindTenths = -1;
        private static string _cachedBlindBannerText = string.Empty;

        private static int _lastPromptC4Fuse = -1;
        private static string _cachedC4Prompt = string.Empty;
        private static int _lastPromptHealPoolHp = -1;
        private static string _cachedHealStationPrompt = string.Empty;

        // Cached Role Reveal 2D Audio
        private static AudioSource? _roleAudio2D;
        private static AudioClip? _innocentStingClip;
        private static AudioClip? _detectiveStingClip;
        private static AudioClip? _traitorStingClip;
        private static AudioClip? _jesterStingClip;
        private static AudioClip? _glitchStingClip;
        private static AudioClip? _phantomStingClip;
        private static AudioClip? _infectedStingClip;
        private static AudioClip? _hunterStingClip;
        private static AudioClip? _swapperStingClip;
        private static AudioClip? _deputyStingClip;
        private static AudioClip? _jackalStingClip;
        private static AudioClip? _mediumStingClip;
        private static AudioClip? _wardChime2DClip;

        // Cached Bottom-Left & Context Strings (avoid per-frame allocations)
        private static bool _lastHeaderDead;
        private static TttRole _lastHeaderRole = TttRole.None;
        private static TttGameMode _lastHeaderMode = (TttGameMode)255;
        private static RoundPhase _lastHeaderPhase = (RoundPhase)255;
        private static int _lastHeaderSec = -1;
        private static bool _lastHeaderHaste;
        private static int _lastHeaderWaitPlayers = -1;
        private static int _lastHeaderMinPlayers = -1;
        private static string _cachedHeaderRoleLabel = string.Empty;
        private static string _cachedHeaderTimerLabel = string.Empty;

        private static int _lastHpInt = -1;
        private static int _lastStamInt = -1;
        private static string _cachedHpReadout = string.Empty;
        private static string _cachedStamReadout = string.Empty;
        private static int _lastCreditsPill = -1;
        private static string _cachedCreditsPill = string.Empty;
        private static string _lastVoiceLineRaw = string.Empty;
        private static string _cachedVoiceLine = string.Empty;

        private static TttRole _lastStatusRole = (TttRole)255;
        private static TttGameMode _lastStatusMode = (TttGameMode)255;
        private static int _lastStatusCredits = -1;
        private static bool _lastStatusArmor;
        private static bool _lastStatusOwnsDisg;
        private static bool _lastStatusDisgActive;
        private static bool _lastStatusRadar;
        private static bool _lastStatusDefuser;
        private static bool _lastStatusBagged;
        private static bool _lastStatusGlitchWarning;
        private static int _lastStatusKeybindRev = -1;
        private static string _lastStatusVoice = string.Empty;
        private static string _cachedBadgesLine = string.Empty;

        private static TttRole _lastKeybindRole = (TttRole)255;
        private static TttGameMode _lastKeybindMode = (TttGameMode)255;
        private static bool _lastKeybindRadioEnabled = true;
        private static int _lastKeybindRev = -1;
        private static string _cachedKeybindLine = string.Empty;

        private static int _lastShardsCollected = -1;
        private static int _lastShardsRequired = -1;
        private static string _cachedShardsLine = string.Empty;

        private static bool _lastSpecOrbiting;
        private static string _lastSpecTargetName = string.Empty;
        private static HealthBracket _lastSpecBracket = (HealthBracket)255;
        private static TttRole _lastSpecRole = (TttRole)255;
        private static string _cachedSpecLine = string.Empty;

        private static readonly List<(TttHudBadgeKind Kind, string RichLabel)> _passiveBadgeScratch =
            new List<(TttHudBadgeKind, string)>(5);

        private static readonly (TttRadarLegendKind Kind, string Label)[] BaseRadarLegendEntries =
        {
            (TttRadarLegendKind.You, "You"),
            (TttRadarLegendKind.Tester, "Test"),
            (TttRadarLegendKind.Hearth, "Fire"),
            (TttRadarLegendKind.Corpse, "Body"),
            (TttRadarLegendKind.Intel, "Ping")
        };

        private GUIStyle? _panelStyle;
        private GUIStyle? _titleStyle;
        private GUIStyle? _timerStyle;
        private GUIStyle? _bodyStyle;
        private GUIStyle? _smallStyle;
        private GUIStyle? _footerStyle;
        private GUIStyle? _badgeStripLabelStyle;
        private GUIStyle? _legendLabelStyle;
        private GUIStyle? _bannerTitleStyle;
        private GUIStyle? _bannerSubStyle;
        private GUIStyle? _bannerCueStyle;
        private GUIStyle? _toastStyle;
        private GUIStyle? _toastShadowStyle;
        private GUIStyle? _markerStyle;
        private GUIStyle? _contextBarStyle;
        private GUIStyle? _contextBarShadowStyle;
        private GUIStyle? _eclipseBannerStyle;
        private GUIStyle? _eclipseBannerShadowStyle;
        private Texture2D? _bgTex;
        private Texture2D? _oakInsetTex;
        private Texture2D? _whiteTex;
        private Texture2D? _eclipseVignetteTex;

        private static bool IsEnabled => TttSessionGate.IsActiveOrHeadlessTest;

        public static TttRole LocalRole => _role;
        public static RoundStatePacket CurrentRoundState => _roundState;
        public static int LocalCredits => _credits;
        public static string CurrentVoiceStatus => _voiceStatus;
        internal static string FormatVoiceStatusDisplay(string rawStatus) => FormatVoiceStatusColored(rawStatus);

        /// <summary>
        /// Pure-C# 1-line newcomer role + win condition + primary keybind cue for every TTT role.
        /// </summary>
        public static string FormatNewcomerRoleCue(TttRole role)
        {
            return role switch
            {
                TttRole.Innocent =>
                    "INNOCENT — Survive or eliminate all Traitors! Inspect bodies [E], use Callouts [Z], & press [F1] Guide.",
                TttRole.Detective =>
                    "DETECTIVE — Inspect bodies [E], buy forensic tools [M], & call out suspects [Z]!",
                TttRole.Traitor =>
                    "TRAITOR — Eliminate all Innocents secretly! Press [M] Buy Shop, [Y] Traitor Radio, or /ttt_fog!",
                TttRole.Jester =>
                    "JESTER — Deal 0 damage & bait an Innocent into killing you to win solo! Press [Z] Callouts or [F1] Guide.",
                TttRole.Glitch =>
                    "GLITCH — Win with Innocents while Traitors see you as [T]! Seed doubt, inspect bodies [E], & call out [Z].",
                TttRole.Phantom =>
                    "PHANTOM — Win with Innocents & haunt your killer! Revive at 50 HP if they fall — use [E] Inspect & [Z] Callouts.",
                TttRole.Infected =>
                    "INFECTED — Claw all Survivors into the Draugr Hive! Hold [Y] Hive Radio & press [Z] Callouts.",
                TttRole.Hunter =>
                    "HUNTER — Stalk and eliminate all Survivors! Toggle Shadow Cloak [B] & press [F1] Guide.",
                TttRole.Swapper =>
                    "SWAPPER — Deal 0 damage; if slain, steal your killer's role & life! Bait carefully with [Z] Callouts.",
                TttRole.Deputy =>
                    "DEPUTY — Protect the Detective & win with Innocents! Inherit Detective [M] Shop if they fall; press [Z] Callouts.",
                TttRole.Jackal =>
                    "JACKAL — Solo 3rd faction: eliminate ALL Traitors & Innocents! Press [M] Stealth Shop & [B] Disguiser.",
                TttRole.Medium =>
                    "MEDIUM — Win with Innocents by tracking glowing Spirit Echoes of unconfirmed bodies [E] & calling out [Z]!",
                _ =>
                    "SPECTATOR — Fly with WASD/Space/Ctrl, LMB/RMB orbit players, inspect bodies [E], or press [F1] Role Guide."
            };
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ClearWorldNameCache()
        {
            if (!_worldNameCacheInitialized)
            {
                return;
            }

            WorldNameCache.ById.Clear();
        }

        public static void Reset()
        {
            _roundState = new RoundStatePacket { Phase = RoundPhase.Wait };
            _role = TttRole.None;
            _credits = 0;
            _hasGlitchWarning = false;
            _voiceStatus = "IDLE";
            _dnaStatus = string.Empty;
            _dnaStatusUntilTime = 0f;
            _arenaPresetLabel = string.Empty;
            _shardsCollected = 0;
            _shardsRequired = 5;
            _blindUntilTime = 0f;
            _bannerRole = TttRole.None;
            _bannerSubtitle = string.Empty;
            _bannerNewcomerCue = string.Empty;
            _bannerHotkeys = string.Empty;
            _bannerUntilTime = 0f;
            _dormantHintWorldShown = string.Empty;
            _dormantHintUntilTime = 0f;
            _hitmarkerUntilTime = 0f;
            _hitmarkerHeadshot = false;
            _toastMessage = string.Empty;
            _toastUntilTime = 0f;
            _hasDnaPingPos = false;
            _dnaPingWorldPos = Vector3.zero;
            _dnaPingRemainingSec = 0f;
            _radarPingTimestamp = -1000f;
            FellowTraitorIds.Clear();
            RadarBlips.Clear();
            ActiveWardPings.Clear();
            ResetSabotageAndSpiritUi();
            DestroyAllSpiritWispOrbs();
            _c4Scratch.Clear();
            _traitorBotScratch.Clear();
            ClearWorldNameCache();
            _c4LabelCache.Clear();
            _radarBlipLabelCache.Clear();
            _spiritEchoLabelCache.Clear();
            _wardPingLabelCache.Clear();
            _plainShadowTextCache.Clear();

            _lastDnaMarkerDistMeters = -1;
            _lastDnaMarkerRemainingSec = -1;
            _cachedDnaMarkerLabel = string.Empty;
            _lastEclipseBannerSec = -1;
            _lastEclipseBannerTrigger = string.Empty;
            _cachedEclipseBannerText = string.Empty;
            _lastCinderStormBannerSec = -1;
            _cachedCinderStormBannerText = string.Empty;
            _lastRavenScoutBannerSec = -1;
            _cachedRavenScoutBannerText = string.Empty;
            _lastDormantHintKeybindRev = -1;
            _cachedDormantHintText = string.Empty;
            _lastWaitBannerPlayers = -1;
            _lastWaitBannerMinPlayers = -1;
            _lastWaitBannerKeybindRev = -1;
            _cachedWaitBannerText = string.Empty;
            _lastBlindTenths = -1;
            _cachedBlindBannerText = string.Empty;
            _lastPromptC4Fuse = -1;
            _cachedC4Prompt = string.Empty;
            _lastPromptHealPoolHp = -1;
            _cachedHealStationPrompt = string.Empty;

            _lastHeaderPhase = (RoundPhase)255;
            _lastHeaderMode = (TttGameMode)255;
            _lastHeaderWaitPlayers = -1;
            _lastHeaderMinPlayers = -1;
            _lastHpInt = -1;
            _lastStamInt = -1;
            _lastStatusRole = (TttRole)255;
            _lastStatusMode = (TttGameMode)255;
            _lastStatusKeybindRev = -1;
            _lastKeybindRole = (TttRole)255;
            _lastKeybindMode = (TttGameMode)255;
            _lastKeybindRev = -1;
            _lastShardsCollected = -1;
            _lastShardsRequired = -1;
            _lastSpecBracket = (HealthBracket)255;
            _cachedHeaderRoleLabel = string.Empty;
            _cachedHeaderTimerLabel = string.Empty;
            _cachedHpReadout = string.Empty;
            _cachedStamReadout = string.Empty;
            _lastCreditsPill = -1;
            _cachedCreditsPill = string.Empty;
            _lastVoiceLineRaw = string.Empty;
            _cachedVoiceLine = string.Empty;
            _cachedBadgesLine = string.Empty;
            _cachedKeybindLine = string.Empty;
            _cachedShardsLine = string.Empty;
            _cachedSpecLine = string.Empty;

            FirstPersonEnforcerPatches.IsSpectating = false;
        }

        public static void EnsureCreated()
        {
            if (_instance != null)
            {
                return;
            }

            var go = new GameObject("ValheimTTT_HudOverlay");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<TttHudOverlay>();
        }

        public static void WireEvents()
        {
            EnsureKeybindSubscriptions();

            if (_eventsWired)
            {
                return;
            }

            _eventsWired = true;
            UnicastRpcBus.OnRoleAssigned += OnRoleAssigned;
            UnicastRpcBus.OnRoundStateReceived += OnRoundStateReceived;
            UnicastRpcBus.OnCreditsUpdated += OnCreditsUpdated;
            UnicastRpcBus.OnDnaPingReceived += OnDnaPingReceived;
            UnicastRpcBus.OnRadarPingReceived += OnRadarPingReceived;
            UnicastRpcBus.OnShardProgressReceived += UpdateShardProgress;
            UnicastRpcBus.OnArenaSyncReceived += OnArenaSyncReceived;
            UnicastRpcBus.OnSabotageSyncReceived -= ApplySabotageSync;
            UnicastRpcBus.OnSabotageSyncReceived += ApplySabotageSync;
            UnicastRpcBus.OnSpiritEchoReceived -= ApplySpiritEchoSync;
            UnicastRpcBus.OnSpiritEchoReceived += ApplySpiritEchoSync;
            UnicastRpcBus.OnWardPingReceived -= ApplyWardPing;
            UnicastRpcBus.OnWardPingReceived += ApplyWardPing;
            TttEffectiveConfig.OnEffectiveConfigChanged += OnEffectiveConfigChanged;
            ReticleHealthBracketPatches.WireEvents();
            ShopTransactionService.WireEvents();
        }

        private static void EnsureKeybindSubscriptions()
        {
            if (_keybindEventsWired || TttConfig.Instance == null)
            {
                return;
            }

            _keybindEventsWired = true;
            TttConfig cfg = TttConfig.Instance;
            cfg.ProximityPushToTalkKey.SettingChanged += OnKeybindSettingChanged;
            cfg.TraitorRadioPushToTalkKey.SettingChanged += OnKeybindSettingChanged;
            cfg.BuyMenuKey.SettingChanged += OnKeybindSettingChanged;
            cfg.InventoryKey.SettingChanged += OnKeybindSettingChanged;
            cfg.DisguiserKey.SettingChanged += OnKeybindSettingChanged;
            cfg.CorpseBagKey.SettingChanged += OnKeybindSettingChanged;
            cfg.CorpseDragKey.SettingChanged += OnKeybindSettingChanged;
            cfg.HostMenuKey.SettingChanged += OnKeybindSettingChanged;
            cfg.HelpKey.SettingChanged += OnKeybindSettingChanged;
            cfg.CalloutWheelKey.SettingChanged += OnKeybindSettingChanged;
        }

        private static void OnKeybindSettingChanged(object sender, EventArgs args)
        {
            _keybindRevision++;
        }

        private static void OnEffectiveConfigChanged(TttConfigSnapshotPacket snapshot)
        {
            _lastHeaderMinPlayers = -1;
            _lastKeybindRev = -1;
        }

        private static void OnArenaSyncReceived(ArenaSyncPacket pkt)
        {
            if (pkt != null && !string.IsNullOrWhiteSpace(pkt.PresetLabel))
            {
                _arenaPresetLabel = pkt.PresetLabel;
            }
        }

        public static void UpdateState(RoundStatePacket roundState, TttRole role, int credits, string voiceStatus)
        {
            _roundState = roundState ?? new RoundStatePacket();
            _role = role;
            _credits = credits;
            _voiceStatus = string.IsNullOrWhiteSpace(voiceStatus) ? "IDLE" : voiceStatus;
            if (_roundState.LocalIsDead || _role != TttRole.Medium)
            {
                HideAllSpiritWispOrbs();
            }

            FirstPersonEnforcerPatches.IsSpectating = _roundState.LocalIsDead;
        }

        public static void UpdateVoiceStatus(string voiceStatus)
        {
            _voiceStatus = string.IsNullOrWhiteSpace(voiceStatus) ? "IDLE" : voiceStatus;
        }

        public static void UpdateShardProgress(ShardProgressPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            _shardsCollected = Mathf.Max(0, pkt.Collected);
            _shardsRequired = pkt.Required > 0 ? pkt.Required : 5;
            _blindUntilTime = pkt.BlindRemainingSeconds > 0f
                ? Time.unscaledTime + pkt.BlindRemainingSeconds
                : 0f;
        }

        public static void NotifyHitmarker(bool isHeadshot)
        {
            _hitmarkerHeadshot = isHeadshot;
            _hitmarkerUntilTime = Time.unscaledTime + 0.18f;
        }

        public static void NotifyToast(string msg, float duration = 4f)
        {
            if (string.IsNullOrWhiteSpace(msg))
            {
                return;
            }

            _toastMessage = TttTextSanitizer.SanitizeRichText(msg, 140);
            _toastUntilTime = Time.unscaledTime + Mathf.Max(0.5f, duration);
        }

        private static float SafeUnscaledTime()
        {
            try
            {
                return Time.unscaledTime;
            }
            catch
            {
                return 0f;
            }
        }

        public static void ApplySabotageSync(SabotageSyncPacket pkt)
        {
            if (pkt == null)
            {
                _eclipseActive = false;
                _eclipseEndUnscaledTime = 0f;
                _eclipseTriggeredBy = string.Empty;
                _cinderStormActive = false;
                _cinderStormEndUnscaledTime = 0f;
                _ravenFogActive = false;
                _ravenFogEndUnscaledTime = 0f;
                return;
            }

            float now = SafeUnscaledTime();

            if (!pkt.EclipseActive || pkt.RemainingSeconds <= 0.01f)
            {
                _eclipseActive = false;
                _eclipseEndUnscaledTime = 0f;
                _eclipseTriggeredBy = string.Empty;
            }
            else
            {
                _eclipseActive = true;
                _eclipseEndUnscaledTime = now + pkt.RemainingSeconds;
                _eclipseTriggeredBy = TttTextSanitizer.SanitizeRichText(pkt.TriggeredByLabel, 48);
            }

            if (!pkt.CinderStormActive || pkt.CinderStormRemainingSeconds <= 0.01f)
            {
                _cinderStormActive = false;
                _cinderStormEndUnscaledTime = 0f;
            }
            else
            {
                _cinderStormActive = true;
                _cinderStormEndUnscaledTime = now + pkt.CinderStormRemainingSeconds;
            }

            if (!pkt.RavenFogActive || pkt.RavenFogRemainingSeconds <= 0.01f)
            {
                _ravenFogActive = false;
                _ravenFogEndUnscaledTime = 0f;
            }
            else
            {
                _ravenFogActive = true;
                _ravenFogEndUnscaledTime = now + pkt.RavenFogRemainingSeconds;
            }
        }

        public static void ApplyWardPing(WardPingPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            float expiresAt = SafeUnscaledTime() + WardPingDisplaySeconds;
            Vector3 pos = new Vector3(pkt.X, pkt.Y, pkt.Z);
            string reason = string.IsNullOrWhiteSpace(pkt.Reason)
                ? "Alert"
                : TttTextSanitizer.SanitizeRichText(pkt.Reason, 40);

            bool updated = false;
            if (pkt.WardUid != 0)
            {
                for (int i = 0; i < ActiveWardPings.Count; i++)
                {
                    if (ActiveWardPings[i].WardUid == pkt.WardUid)
                    {
                        ActiveWardPings[i] = new ActiveWardPing
                        {
                            WardUid = pkt.WardUid,
                            Position = pos,
                            Reason = reason,
                            ExpiresAtUnscaledTime = expiresAt
                        };
                        updated = true;
                        break;
                    }
                }
            }

            if (!updated)
            {
                if (ActiveWardPings.Count >= MaxActiveWardPings)
                {
                    ActiveWardPings.RemoveAt(0);
                }

                ActiveWardPings.Add(new ActiveWardPing
                {
                    WardUid = pkt.WardUid,
                    Position = pos,
                    Reason = reason,
                    ExpiresAtUnscaledTime = expiresAt
                });
            }

            TryNotifyWardPingClient(pos, reason);
        }

        private static void TryNotifyWardPingClient(Vector3 wardPos, string reason)
        {
            try
            {
                if (GUIManager.IsHeadless())
                {
                    return;
                }

                Player? local = Player.m_localPlayer;
                if (local != null)
                {
                    float distMeters = Vector3.Distance(local.transform.position, wardPos);
                    int roundedMeters = Mathf.Clamp(Mathf.RoundToInt(distMeters), 0, 9999);
                    NotifyToast($"[WARD: {reason} — {roundedMeters}m]", 3.5f);

                    if (distMeters > WardPingDistantChimeThresholdMeters)
                    {
                        PlayDistantWardChime2D();
                    }
                }
                else
                {
                    NotifyToast($"[WARD: {reason}]", 3.5f);
                }
            }
            catch
            {
                // Ignore client UI/audio feedback in headless or unit-test environments.
            }
        }

        private static AudioSource EnsureUiAudio2D()
        {
            if (_roleAudio2D == null)
            {
                var go = new GameObject("ValheimTTT_StingAudio2D");
                DontDestroyOnLoad(go);
                AudioSource src = go.AddComponent<AudioSource>();
                src.spatialBlend = 0f;
                src.playOnAwake = false;
                src.loop = false;
                src.bypassEffects = true;
                src.bypassListenerEffects = true;
                src.bypassReverbZones = true;
                _roleAudio2D = src;
            }

            return _roleAudio2D;
        }

        private static void PlayDistantWardChime2D()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            try
            {
                AudioClip? clip = GetOrCreateWardChime2DClip();
                if (clip == null)
                {
                    return;
                }

                EnsureUiAudio2D().PlayOneShot(clip, 0.35f);
            }
            catch
            {
                // Ignore audio cue failures in headless/dedicated environments.
            }
        }

        private static AudioClip? GetOrCreateWardChime2DClip()
        {
            if (_wardChime2DClip != null)
            {
                return _wardChime2DClip;
            }

            const int sampleRate = 22050;
            const int len = 9922; // ~0.45s subtle resonant runic 2D chime
            float[] samples = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)sampleRate;
                float attack = Mathf.Clamp01(t / 0.015f);
                float bell1 = Mathf.Sin(2f * Mathf.PI * 880f * t) * Mathf.Exp(-t * 6.5f) * 0.45f;
                float bell2 = Mathf.Sin(2f * Mathf.PI * 1318.5f * t) * Mathf.Exp(-t * 8.0f) * 0.30f;
                samples[i] = Mathf.Clamp((bell1 + bell2) * attack, -1f, 1f);
            }

            _wardChime2DClip = AudioClip.Create("TTT_WardChime2D", len, 1, sampleRate, stream: false);
            _wardChime2DClip.SetData(samples, 0);
            return _wardChime2DClip;
        }

        public static void ApplySpiritEchoSync(IReadOnlyList<SpiritEchoEntry> entries)
        {
            SpiritEchoes.Clear();
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    SpiritEchoEntry entry = entries[i];
                    if (entry != null)
                    {
                        SpiritEchoes.Add(entry);
                    }
                }
            }

            _spiritEchoReceivedTime = SpiritEchoes.Count > 0 ? SafeUnscaledTime() : -1000f;
            SyncSpiritWispOrbs();
        }

        public static void ResetSabotageAndSpiritUi()
        {
            _eclipseActive = false;
            _eclipseEndUnscaledTime = 0f;
            _eclipseTriggeredBy = string.Empty;
            _cinderStormActive = false;
            _cinderStormEndUnscaledTime = 0f;
            _ravenFogActive = false;
            _ravenFogEndUnscaledTime = 0f;
            SpiritEchoes.Clear();
            _spiritEchoReceivedTime = -1000f;
            ActiveWardPings.Clear();
            HideAllSpiritWispOrbs();
        }

        private static bool CanManageSceneVisuals()
        {
            try
            {
                return _instance != null && !GUIManager.IsHeadless();
            }
            catch
            {
                return false;
            }
        }

        private static void SyncSpiritWispOrbs()
        {
            if (!CanManageSceneVisuals())
            {
                SpiritWispBasePositions.Clear();
                return;
            }

            try
            {
                bool shouldShow = _role == TttRole.Medium &&
                                  !_roundState.LocalIsDead &&
                                  _roundState.Phase == RoundPhase.Active &&
                                  SpiritEchoes.Count > 0;
                if (!shouldShow)
                {
                    HideAllSpiritWispOrbs();
                    return;
                }

                SpiritWispBasePositions.Clear();
                int count = Math.Min(SpiritEchoes.Count, MaxSpiritWispPoolSize);

                for (int i = 0; i < count; i++)
                {
                    GameObject orb = GetOrCreateSpiritWispOrb(i);
                    SpiritEchoEntry entry = SpiritEchoes[i];
                    Vector3 basePos = new Vector3(entry.X, entry.Y + SpiritWispBaseHeightMeters, entry.Z);
                    SpiritWispBasePositions.Add(basePos);
                    orb.transform.position = basePos;
                    if (!orb.activeSelf)
                    {
                        orb.SetActive(true);
                    }
                }

                for (int i = count; i < SpiritWispPool.Count; i++)
                {
                    GameObject? orb = SpiritWispPool[i];
                    if (orb != null && orb.activeSelf)
                    {
                        orb.SetActive(false);
                    }
                }
            }
            catch
            {
                // Ignore scene visual creation failures in headless/unit-test contexts.
            }
        }

        private static GameObject EnsureSpiritWispStagingHolder()
        {
            if (_spiritWispStagingHolder == null)
            {
                _spiritWispStagingHolder = new GameObject("TTT_SpiritWispStagingHolder")
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                _spiritWispStagingHolder.SetActive(false);
                if (_instance != null)
                {
                    _spiritWispStagingHolder.transform.SetParent(_instance.transform, false);
                }
            }

            return _spiritWispStagingHolder;
        }

        private static void StripSpiritWispComponentImmediate<T>(GameObject target) where T : Component
        {
            T[] components = target.GetComponentsInChildren<T>(true);
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] != null)
                {
                    DestroyImmediate(components[i]);
                }
            }
        }

        private static GameObject? TryCreateStrippedSpiritCorePrefab(Transform parent)
        {
            ZNetScene? scene = ZNetScene.instance;
            if (scene == null)
            {
                return null;
            }

            string? chosenName = null;
            GameObject? prefab = scene.GetPrefab("SurtlingCore");
            if (prefab != null)
            {
                chosenName = "SurtlingCore";
            }
            else if ((prefab = scene.GetPrefab("Ruby")) != null)
            {
                chosenName = "Ruby";
            }
            else if ((prefab = scene.GetPrefab("piece_groundtorch_blue")) != null)
            {
                chosenName = "piece_groundtorch_blue";
            }

            if (prefab == null)
            {
                return null;
            }

            GameObject stagingHolder = EnsureSpiritWispStagingHolder();
            GameObject? clone = null;
            bool prevDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = Instantiate(prefab, Vector3.zero, Quaternion.identity, stagingHolder.transform);
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevDisable;
            }

            if (clone == null)
            {
                return null;
            }

            clone.name = "WispCore";
            clone.hideFlags = HideFlags.HideAndDontSave;

            StripSpiritWispComponentImmediate<RandomMaterialValues>(clone);
            StripSpiritWispComponentImmediate<MaterialVariation>(clone);
            StripSpiritWispComponentImmediate<StaticPhysics>(clone);
            StripSpiritWispComponentImmediate<TimedDestruction>(clone);
            StripSpiritWispComponentImmediate<EffectArea>(clone);
            StripSpiritWispComponentImmediate<CinderSpawner>(clone);
            StripSpiritWispComponentImmediate<Fireplace>(clone);
            StripSpiritWispComponentImmediate<SmokeSpawner>(clone);
            StripSpiritWispComponentImmediate<Piece>(clone);
            StripSpiritWispComponentImmediate<WearNTear>(clone);
            StripSpiritWispComponentImmediate<ItemDrop>(clone);
            StripSpiritWispComponentImmediate<BaseAI>(clone);
            StripSpiritWispComponentImmediate<Character>(clone);
            StripSpiritWispComponentImmediate<ZSyncTransform>(clone);
            StripSpiritWispComponentImmediate<ZSyncAnimation>(clone);
            StripSpiritWispComponentImmediate<ZNetView>(clone);
            StripSpiritWispComponentImmediate<ZSFX>(clone);
            StripSpiritWispComponentImmediate<AudioSource>(clone);
            StripSpiritWispComponentImmediate<Rigidbody>(clone);
            StripSpiritWispComponentImmediate<Collider>(clone);

            if (_spiritWispMaterial == null)
            {
                Shader? shader = Shader.Find("Sprites/Default")
                    ?? Shader.Find("Unlit/Color")
                    ?? Shader.Find("Standard");
                if (shader != null)
                {
                    _spiritWispMaterial = new Material(shader);
                    _spiritWispMaterial.color = new Color(0.32f, 0.94f, 1.0f, 0.92f);
                    if (_spiritWispMaterial.HasProperty("_EmissionColor"))
                    {
                        _spiritWispMaterial.EnableKeyword("_EMISSION");
                        _spiritWispMaterial.SetColor("_EmissionColor", new Color(0.25f, 0.92f, 1.0f) * 1.8f);
                    }
                }
            }

            Renderer[] renderers = clone.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || r is ParticleSystemRenderer)
                {
                    continue;
                }

                if (_spiritWispMaterial != null)
                {
                    r.sharedMaterial = _spiritWispMaterial;
                }

                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }

            clone.transform.SetParent(parent, false);
            clone.transform.localPosition = Vector3.zero;
            float coreScale = string.Equals(chosenName, "piece_groundtorch_blue", StringComparison.Ordinal) ? 0.24f : 0.42f;
            clone.transform.localScale = Vector3.one * coreScale;
            clone.SetActive(true);
            return clone;
        }

        private static GameObject GetOrCreateSpiritWispOrb(int index)
        {
            while (SpiritWispPool.Count <= index)
            {
                SpiritWispPool.Add(null!);
            }

            GameObject? existing = SpiritWispPool[index];
            if (existing != null)
            {
                return existing;
            }

            var root = new GameObject($"TTT_SpiritWispOrb_{index}")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            if (_instance != null)
            {
                root.transform.SetParent(_instance.transform, false);
            }

            TryCreateStrippedSpiritCorePrefab(root.transform);

            var ps = root.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.08f, 0.28f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.10f, 0.22f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.32f, 0.94f, 1.0f, 0.85f));
            main.gravityModifier = -0.10f;
            main.maxParticles = 24;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 12f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.18f;

            ParticleSystemRenderer? psRenderer = root.GetComponent<ParticleSystemRenderer>();
            if (psRenderer != null)
            {
                if (_spiritWispParticleMaterial == null)
                {
                    Shader? particleShader = Shader.Find("Particles/Standard Unlit")
                        ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                        ?? Shader.Find("Sprites/Default");
                    if (particleShader != null)
                    {
                        _spiritWispParticleMaterial = new Material(particleShader);
                        _spiritWispParticleMaterial.color = new Color(0.32f, 0.94f, 1.0f, 0.88f);
                    }
                }

                if (_spiritWispParticleMaterial != null)
                {
                    psRenderer.sharedMaterial = _spiritWispParticleMaterial;
                }

                psRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psRenderer.receiveShadows = false;
            }

            ps.Play();

            Light light = root.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.28f, 0.92f, 1.0f, 1f);
            light.range = 4.5f;
            light.intensity = 1.45f;
            light.shadows = LightShadows.None;

            SpiritWispPool[index] = root;
            return root;
        }

        private static void HideAllSpiritWispOrbs()
        {
            SpiritWispBasePositions.Clear();
            if (SpiritWispPool.Count == 0)
            {
                return;
            }

            try
            {
                for (int i = 0; i < SpiritWispPool.Count; i++)
                {
                    GameObject? orb = SpiritWispPool[i];
                    if (orb != null && orb.activeSelf)
                    {
                        orb.SetActive(false);
                    }
                }
            }
            catch
            {
                // Ignore in non-Unity test environments.
            }
        }

        private static void DestroyAllSpiritWispOrbs()
        {
            SpiritWispBasePositions.Clear();
            try
            {
                for (int i = 0; i < SpiritWispPool.Count; i++)
                {
                    GameObject? orb = SpiritWispPool[i];
                    if (orb != null)
                    {
                        Destroy(orb);
                    }
                }
            }
            catch
            {
                // Ignore in non-Unity test environments.
            }

            SpiritWispPool.Clear();
        }

        private static void OnRoleAssigned(RoleAssignmentPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            _role = pkt.Role;
            _credits = pkt.Credits;
            _hasGlitchWarning = pkt.Role == TttRole.Traitor && pkt.HasGlitchWarning;
            _dnaStatus = string.Empty;
            _hasDnaPingPos = false;
            RadarBlips.Clear();
            FellowTraitorIds.Clear();

            if (pkt.FellowTraitorSteamIds != null)
            {
                for (int i = 0; i < pkt.FellowTraitorSteamIds.Length; i++)
                {
                    FellowTraitorIds.Add(pkt.FellowTraitorSteamIds[i]);
                }
            }

            if (_role != TttRole.Medium)
            {
                HideAllSpiritWispOrbs();
            }

            _bannerRole = pkt.Role;
            _bannerUntilTime = Time.unscaledTime + 4.5f;
            _bannerSubtitle = BuildRoleBannerSubtitle(pkt.Role, _hasGlitchWarning, _roundState.ActiveMode);
            _bannerNewcomerCue = ShouldShowNewcomerCue(pkt.Role, _roundState.ActiveMode)
                ? FormatNewcomerRoleCue(pkt.Role)
                : string.Empty;
            _bannerHotkeys = BuildRoleBannerHotkeys(pkt.Role, _roundState.ActiveMode);

            FirstPersonEnforcerPatches.IsSpectating = false;
            PlayRoleRevealSting(pkt.Role);
        }

        private static void PlayRoleRevealSting(TttRole role)
        {
            if (role == TttRole.None || GUIManager.IsHeadless())
            {
                return;
            }

            try
            {
                AudioClip? clip = GetOrCreateRoleStingClip(role);
                if (clip == null)
                {
                    return;
                }

                EnsureUiAudio2D().PlayOneShot(clip, 0.72f);
            }
            catch
            {
                // Ignore audio cue failures in headless/dedicated environments.
            }
        }

        private static AudioClip? GetOrCreateRoleStingClip(TttRole role)
        {
            switch (role)
            {
                case TttRole.Innocent:
                    _innocentStingClip ??= BuildHornChordClip("TTT_StingInnocent", 0.55f, new[] { 293.66f, 440.00f, 587.33f });
                    return _innocentStingClip;
                case TttRole.Detective:
                    _detectiveStingClip ??= BuildHornChordClip("TTT_StingDetective", 0.65f, new[] { 349.23f, 440.00f, 523.25f, 698.46f });
                    return _detectiveStingClip;
                case TttRole.Traitor:
                    _traitorStingClip ??= BuildHornChordClip("TTT_StingTraitor", 0.75f, new[] { 146.83f, 207.65f, 311.13f });
                    return _traitorStingClip;
                case TttRole.Jester:
                    _jesterStingClip ??= BuildHornChordClip("TTT_StingJester", 0.65f, new[] { 392.00f, 493.88f, 554.37f, 739.99f });
                    return _jesterStingClip;
                case TttRole.Glitch:
                    _glitchStingClip ??= BuildHornChordClip("TTT_StingGlitch", 0.60f, new[] { 293.66f, 415.30f, 587.33f });
                    return _glitchStingClip;
                case TttRole.Phantom:
                    _phantomStingClip ??= BuildHornChordClip("TTT_StingPhantom", 0.70f, new[] { 220.00f, 261.63f, 329.63f, 415.30f });
                    return _phantomStingClip;
                case TttRole.Infected:
                    _infectedStingClip ??= BuildHornChordClip("TTT_StingInfected", 0.75f, new[] { 130.81f, 164.81f, 196.00f, 246.94f });
                    return _infectedStingClip;
                case TttRole.Hunter:
                    _hunterStingClip ??= BuildHornChordClip("TTT_StingHunter", 0.75f, new[] { 155.56f, 220.00f, 311.13f, 369.99f });
                    return _hunterStingClip;
                case TttRole.Swapper:
                    _swapperStingClip ??= BuildHornChordClip("TTT_StingSwapper", 0.65f, new[] { 329.63f, 415.30f, 523.25f, 659.25f });
                    return _swapperStingClip;
                case TttRole.Deputy:
                    _deputyStingClip ??= BuildHornChordClip("TTT_StingDeputy", 0.60f, new[] { 329.63f, 440.00f, 523.25f });
                    return _deputyStingClip;
                case TttRole.Jackal:
                    _jackalStingClip ??= BuildHornChordClip("TTT_StingJackal", 0.72f, new[] { 164.81f, 220.00f, 293.66f, 349.23f });
                    return _jackalStingClip;
                case TttRole.Medium:
                    _mediumStingClip ??= BuildHornChordClip("TTT_StingMedium", 0.68f, new[] { 246.94f, 329.63f, 392.00f, 493.88f });
                    return _mediumStingClip;
                default:
                    return null;
            }
        }

        private static AudioClip BuildHornChordClip(string name, float durationSec, float[] freqs)
        {
            const int sampleRate = 22050;
            int len = Mathf.Max(256, Mathf.RoundToInt(sampleRate * durationSec));
            float[] samples = new float[len];
            float invCount = 1f / Math.Max(1, freqs.Length);

            for (int i = 0; i < len; i++)
            {
                float t = i / (float)sampleRate;
                float attack = Mathf.Clamp01(t / 0.045f);
                float decay = Mathf.Exp(-t * 3.2f);
                float env = attack * decay;

                float sum = 0f;
                for (int f = 0; f < freqs.Length; f++)
                {
                    float w = 2f * Mathf.PI * freqs[f] * t;
                    // Brass-like warm harmonic stack (fundamental + 2nd + 3rd harmonic).
                    sum += (Mathf.Sin(w) * 0.65f + Mathf.Sin(2f * w) * 0.25f + Mathf.Sin(3f * w) * 0.10f);
                }

                samples[i] = Mathf.Clamp(sum * invCount * env * 0.65f, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create(name, len, 1, sampleRate, stream: false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static string BuildRoleBannerSubtitle(TttRole role, bool hasGlitchWarning, TttGameMode mode)
        {
            if (role == TttRole.Infected)
            {
                string radioKey = TttConfig.Instance?.TraitorRadioPttKeyLabel ?? "Y";
                return TttEffectiveConfig.Current.TraitorRadioEnabled
                    ? $"DRAUGR INFECTED — Infect all Survivors! [{radioKey}] Hive Radio"
                    : "DRAUGR INFECTED — Infect all Survivors!";
            }

            if (role == TttRole.Hunter)
            {
                return "NIFLHEIM HUNTER — Stalk and eliminate all Vikings!";
            }

            if (mode == TttGameMode.Murder)
            {
                return role switch
                {
                    TttRole.Traitor => "MURDERER — Eliminate all Bystanders and the Lawbringer in secret.",
                    TttRole.Detective => "LAWBRINGER — Identify and shoot the Murderer. Friendly fire blinds you!",
                    _ => "BYSTANDER — Survive the Murderer and collect 5 Rune Shards for a crossbow!"
                };
            }

            if (mode == TttGameMode.Infection && role == TttRole.Innocent)
            {
                return "SURVIVOR — Hold out against the Draugr Outbreak until time runs out!";
            }

            if (mode == TttGameMode.Hunter && role == TttRole.Innocent)
            {
                return "SURVIVOR — Watch for the cloaked Niflheim Hunter and survive!";
            }

            if (mode == TttGameMode.Duel)
            {
                return "VALHALLA DUEL — Outfight your rivals to claim the arena!";
            }

            if (role == TttRole.Innocent)
            {
                return "Trust no one. Identify and eliminate all Traitors.";
            }

            if (role == TttRole.Detective)
            {
                return "Lead the Innocents. Inspect corpses and track killer DNA.";
            }

            if (role == TttRole.Jester)
            {
                return "JESTER — Deal 0 damage. Trick an Innocent into killing you to win solo!";
            }

            if (role == TttRole.Glitch)
            {
                return "GLITCH (Innocent) — Traitors see you as [T]! Expose them!";
            }

            if (role == TttRole.Phantom)
            {
                return "PHANTOM (Innocent) — Haunt your killer with black smoke; revive at 50 HP when they die!";
            }

            if (role == TttRole.Swapper)
            {
                return "SWAPPER — Deal 0 damage. If killed, you steal your killer's role & life while they fall!";
            }

            if (role == TttRole.Deputy)
            {
                return "DEPUTY (Innocent) — Backup Detective. Promoted to Detective (+1 CR & DNA Scanner) if the Detective falls!";
            }

            if (role == TttRole.Jackal)
            {
                return "JACKAL (Solo 3rd Faction) — Eliminate ALL Traitors and Innocents to win solo!";
            }

            if (role == TttRole.Medium)
            {
                return "MEDIUM (Innocent) — Sense unconfirmed corpses within 22m as Spirit Echoes and read witness counts!";
            }

            if (role == TttRole.Traitor)
            {
                List<string> allies = ResolveFellowTraitorNames();
                if (hasGlitchWarning)
                {
                    if (allies.Count > 0)
                    {
                        return $"<color=#FFA64D>[GLITCH MOLE WARNING]</color> Suspect allies: {string.Join(", ", allies)}";
                    }

                    return "<color=#FFA64D>[GLITCH MOLE WARNING]</color> A Glitch is masquerading as [T]!";
                }

                if (allies.Count > 0)
                {
                    return $"Fellow Traitors: {string.Join(", ", allies)}";
                }

                return "You are the lone Traitor. Eliminate all Innocents.";
            }

            return string.Empty;
        }

        private static bool ShouldShowNewcomerCue(TttRole role, TttGameMode mode)
        {
            if (role == TttRole.None)
            {
                return false;
            }

            return mode == TttGameMode.ClassicTtt ||
                   mode == TttGameMode.JackalHunt ||
                   role == TttRole.Infected ||
                   role == TttRole.Hunter;
        }

        private static string BuildRoleBannerHotkeys(TttRole role, TttGameMode mode)
        {
            TttConfig? cfg = TttConfig.Instance;
            string buyKey = cfg?.BuyMenuKeyLabel ?? "M";
            string disgKey = cfg?.DisguiserKeyLabel ?? "B";
            string calloutKey = cfg?.CalloutWheelKeyLabel ?? "Z";
            string helpKey = cfg?.HelpKeyLabel ?? "F1";
            string radioKey = cfg?.TraitorRadioPttKeyLabel ?? "Y";

            var parts = new List<string>(5);
            bool shopMode = mode == TttGameMode.ClassicTtt || mode == TttGameMode.JackalHunt;
            if (shopMode && (role == TttRole.Traitor || role == TttRole.Detective || role == TttRole.Jackal))
            {
                parts.Add($"<color=#FFD24C>[{buyKey}]</color> Buy Menu");
            }

            if (role == TttRole.Hunter)
            {
                parts.Add($"<color=#CC66FF>[{disgKey}]</color> Shadow Cloak");
            }
            else if ((role == TttRole.Traitor || role == TttRole.Jackal) && shopMode)
            {
                parts.Add($"<color=#CC77FF>[{disgKey}]</color> Disguiser");
            }

            if (role.IsAdversaryRadioRole() && TttEffectiveConfig.Current.TraitorRadioEnabled)
            {
                parts.Add($"<color=#FF6666>[{radioKey}]</color> Team Radio");
            }

            parts.Add($"<color=#66D2FF>[{calloutKey}]</color> Callouts");
            parts.Add($"<color=#CCCCCC>[{helpKey}]</color> Role Guide");
            return string.Join("   |   ", parts);
        }

        private static List<string> ResolveFellowTraitorNames()
        {
            var names = new List<string>();
            if (ZNet.instance == null || ZNet.instance.m_players == null || FellowTraitorIds.Count == 0)
            {
                return names;
            }

            ulong localSid = 0UL;
            if (Player.m_localPlayer != null)
            {
                ReticleHealthBracketPatches.TryResolveSteamId(Player.m_localPlayer, out localSid);
            }

            var players = ZNet.instance.m_players;
            for (int i = 0; i < players.Count; i++)
            {
                ZNet.PlayerInfo info = players[i];
                ulong sid = 0UL;
                if (info.m_userInfo.m_id.IsValid && !info.m_userInfo.m_id.TryParseAsUInt64(out sid))
                {
                    SteamIdResolver.TryParseSteamId64(info.m_userInfo.m_id.ToString(), out sid);
                }

                if (sid != 0UL && sid != localSid && FellowTraitorIds.Contains(sid))
                {
                    names.Add(TttTextSanitizer.SanitizeRichText(info.m_name, 40));
                }
            }

            return names;
        }

        private static void OnRoundStateReceived(RoundStatePacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            _roundState = pkt;
            if (_bannerRole != TttRole.None && Time.unscaledTime <= _bannerUntilTime)
            {
                _bannerSubtitle = BuildRoleBannerSubtitle(_bannerRole, _hasGlitchWarning, pkt.ActiveMode);
                _bannerNewcomerCue = ShouldShowNewcomerCue(_bannerRole, pkt.ActiveMode)
                    ? FormatNewcomerRoleCue(_bannerRole)
                    : string.Empty;
                _bannerHotkeys = BuildRoleBannerHotkeys(_bannerRole, pkt.ActiveMode);
            }

            if (pkt.Phase == RoundPhase.Wait || pkt.Phase == RoundPhase.Prep)
            {
                _role = TttRole.None;
                _credits = 0;
                _hasGlitchWarning = false;
                _dnaStatus = string.Empty;
                _hasDnaPingPos = false;
                _shardsCollected = 0;
                _shardsRequired = 5;
                _blindUntilTime = 0f;
                _bannerNewcomerCue = string.Empty;
                _bannerUntilTime = 0f;
                FellowTraitorIds.Clear();
                RadarBlips.Clear();
                ResetSabotageAndSpiritUi();
                ClearWorldNameCache();
                VikingArsenalFactory.ClearAllSmokeClouds();
            }

            if (pkt.LocalIsDead || _role != TttRole.Medium)
            {
                HideAllSpiritWispOrbs();
            }

            FirstPersonEnforcerPatches.IsSpectating = pkt.LocalIsDead;
        }

        private static void OnCreditsUpdated(int credits, string reasonCode)
        {
            int previous = _credits;
            _credits = credits;

            if (string.Equals(reasonCode, "round_start", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (reasonCode != null && reasonCode.StartsWith("PURCHASE:", StringComparison.OrdinalIgnoreCase))
            {
                string itemId = reasonCode.Substring("PURCHASE:".Length);
                ShopItemDef? def = VikingArsenalFactory.FindShopItem(itemId);
                string label = def != null ? def.DisplayName : itemId;
                NotifyToast($"Equipped {label} ({credits} CR left)", 3.0f);
                return;
            }

            int delta = credits - previous;
            if (delta > 0)
            {
                string reasonText = reasonCode switch
                {
                    "confirmed_traitor" => "Confirmed Traitor",
                    "innocent_casualties_35pct" => "Attrition Milestone",
                    _ => TttTextSanitizer.SanitizeRichText(reasonCode, 48)
                };
                NotifyToast(
                    string.IsNullOrEmpty(reasonText)
                        ? $"+{delta} Credit Earned ({credits} CR)"
                        : $"+{delta} Credit: {reasonText} ({credits} CR)",
                    4.0f);
            }
        }

        private static void OnDnaPingReceived(float x, float y, float z, float remainingSec, bool expired)
        {
            if (expired)
            {
                _hasDnaPingPos = false;
                _lastDnaMarkerDistMeters = -1;
                _lastDnaMarkerRemainingSec = -1;
                _cachedDnaMarkerLabel = string.Empty;
                _dnaStatus = "<color=#55B6FF>DNA Trace Expired</color>";
                _dnaStatusUntilTime = Time.unscaledTime + 4f;
                NotifyToast("DNA Trace Expired", 3.0f);
                return;
            }

            _hasDnaPingPos = true;
            _dnaPingWorldPos = new Vector3(x, y, z);
            _dnaPingRemainingSec = remainingSec;

            Player? local = Player.m_localPlayer;
            float dist = local != null
                ? Vector3.Distance(local.transform.position, _dnaPingWorldPos)
                : 0f;
            _dnaStatus = $"<color=#55B6FF>DNA Ping: {dist:0}m ({remainingSec:0}s)</color>";
            _dnaStatusUntilTime = Time.unscaledTime + 6f;
        }

        private static void OnRadarPingReceived(IReadOnlyList<RadarBlipInfo> blips)
        {
            RadarBlips.Clear();
            if (blips != null)
            {
                for (int i = 0; i < blips.Count; i++)
                {
                    if (blips[i] != null)
                    {
                        RadarBlips.Add(blips[i]);
                    }
                }
            }

            _radarPingTimestamp = Time.unscaledTime;
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            WireEvents();
        }

        private void Update()
        {
            if (SpiritWispBasePositions.Count == 0)
            {
                return;
            }

            if (!IsEnabled ||
                _role != TttRole.Medium ||
                _roundState.LocalIsDead ||
                _roundState.Phase != RoundPhase.Active ||
                (Time.unscaledTime - _spiritEchoReceivedTime) >= SpiritEchoDisplaySeconds)
            {
                HideAllSpiritWispOrbs();
                return;
            }

            float now = Time.unscaledTime;
            int count = Math.Min(SpiritWispBasePositions.Count, SpiritWispPool.Count);
            for (int i = 0; i < count; i++)
            {
                GameObject? orb = SpiritWispPool[i];
                if (orb != null && orb.activeSelf)
                {
                    Vector3 basePos = SpiritWispBasePositions[i];
                    float bobY = Mathf.Sin(now * SpiritWispBobSpeed + i * 1.15f) * SpiritWispBobAmplitudeMeters;
                    orb.transform.position = new Vector3(basePos.x, basePos.y + bobY, basePos.z);
                }
            }
        }

        private void OnDestroy()
        {
            DestroyAllSpiritWispOrbs();
            if (_spiritWispStagingHolder != null)
            {
                Destroy(_spiritWispStagingHolder);
                _spiritWispStagingHolder = null;
            }

            if (_spiritWispMaterial != null)
            {
                Destroy(_spiritWispMaterial);
                _spiritWispMaterial = null;
            }

            if (_spiritWispParticleMaterial != null)
            {
                Destroy(_spiritWispParticleMaterial);
                _spiritWispParticleMaterial = null;
            }

            if (_bgTex != null)
            {
                Destroy(_bgTex);
                _bgTex = null;
            }

            if (_oakInsetTex != null)
            {
                Destroy(_oakInsetTex);
                _oakInsetTex = null;
            }

            if (_whiteTex != null)
            {
                Destroy(_whiteTex);
                _whiteTex = null;
            }

            if (_eclipseVignetteTex != null)
            {
                Destroy(_eclipseVignetteTex);
                _eclipseVignetteTex = null;
            }
        }

        private static Texture2D BuildEclipseVignetteTexture()
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = ((y + 0.5f) / size) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = ((x + 0.5f) / size) * 2f - 1f;
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);
                    float edge = Mathf.Clamp01((dist - 0.52f) / 0.88f);
                    float alpha = edge * edge * 0.78f;
                    pixels[y * size + x] = new Color(0.05f, 0.01f, 0.03f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return tex;
        }

        private void EnsureStyles()
        {
            if (_panelStyle != null)
            {
                return;
            }

            // High-Contrast Obsidian-Oak UI Theme (#0D0906 @ 98.5%, #16100B wells, #A67C37 bronze, 2px #FFE082 outer gold)
            _bgTex = TttObsidianOakTheme.CreateSolidTexture(TttObsidianOakTheme.PanelBackground);
            _oakInsetTex = TttObsidianOakTheme.CreateBorderedTexture(
                TttObsidianOakTheme.CardWellBackground,
                TttObsidianOakTheme.BronzeBorder);
            _whiteTex = TttObsidianOakTheme.CreateSolidTexture(Color.white);
            _eclipseVignetteTex = BuildEclipseVignetteTexture();

            Color primaryText = TttObsidianOakTheme.PrimaryText;            // #FFFDF7
            Color subtext = TttObsidianOakTheme.SubtextParchment;           // #EADBC0
            Color brightGold = TttObsidianOakTheme.OuterGoldBorder;         // #FFE082
            Color espressoShadow = TttObsidianOakTheme.EspressoShadow;

            _panelStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _bgTex },
                padding = new RectOffset(10, 10, 8, 8)
            };

            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                richText = true,
                normal = { textColor = primaryText },
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };

            _timerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                richText = true,
                alignment = TextAnchor.MiddleRight,
                normal = { textColor = brightGold },
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };

            _bodyStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                richText = true,
                normal = { textColor = primaryText },
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };

            _smallStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                richText = true,
                normal = { textColor = primaryText },
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };

            _footerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 10,
                richText = true,
                normal = { textColor = subtext },
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };

            _badgeStripLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 10,
                fontStyle = FontStyle.Bold,
                richText = true,
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = primaryText },
                padding = new RectOffset(0, 0, 0, 0)
            };

            _legendLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 10,
                fontStyle = FontStyle.Bold,
                richText = false,
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = primaryText },
                padding = new RectOffset(0, 0, 0, 0)
            };

            _bannerTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 32,
                fontStyle = FontStyle.Bold,
                richText = true,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = brightGold }
            };

            _bannerSubStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16,
                richText = true,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = primaryText }
            };

            _bannerCueStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                richText = false,
                wordWrap = true,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = brightGold }
            };

            // Transparent gold drop-shadowed styles (no opaque grey boxes — 90%+ unobstructed Valheim!)
            _toastStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                richText = true,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = null, textColor = brightGold },
                padding = new RectOffset(6, 6, 4, 4)
            };

            _toastShadowStyle = new GUIStyle(_toastStyle)
            {
                richText = false,
                normal = { background = null, textColor = espressoShadow }
            };

            _markerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                richText = true,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = primaryText }
            };

            _contextBarStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                richText = true,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = null, textColor = brightGold },
                padding = new RectOffset(6, 6, 4, 4)
            };

            _contextBarShadowStyle = new GUIStyle(_contextBarStyle)
            {
                richText = false,
                normal = { background = null, textColor = espressoShadow }
            };

            _eclipseBannerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                richText = true,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = null, textColor = brightGold },
                padding = new RectOffset(8, 8, 5, 5)
            };

            _eclipseBannerShadowStyle = new GUIStyle(_eclipseBannerStyle)
            {
                richText = false,
                normal = { background = null, textColor = espressoShadow }
            };
        }

        private static string GetCachedPlainShadowText(string richText)
        {
            if (string.IsNullOrEmpty(richText))
            {
                return string.Empty;
            }

            if (_plainShadowTextCache.TryGetValue(richText, out string? cached))
            {
                return cached;
            }

            if (_plainShadowTextCache.Count >= 128)
            {
                _plainShadowTextCache.Clear();
            }

            var sb = new System.Text.StringBuilder(richText.Length);
            bool inTag = false;
            for (int i = 0; i < richText.Length; i++)
            {
                char c = richText[i];
                if (c == '<')
                {
                    inTag = true;
                    continue;
                }

                if (inTag)
                {
                    if (c == '>')
                    {
                        inTag = false;
                    }
                    continue;
                }

                sb.Append(c);
            }

            string plain = sb.ToString();
            _plainShadowTextCache[richText] = plain;
            return plain;
        }

        private void DrawDropShadowedBannerText(
            Rect rect,
            string richText,
            GUIStyle? mainStyle,
            GUIStyle? shadowStyle,
            bool drawGoldRule = false,
            Color? ruleColor = null)
        {
            if (string.IsNullOrEmpty(richText) || mainStyle == null)
            {
                return;
            }

            Color prev = GUI.color;
            float alpha = prev.a;

            if (shadowStyle != null)
            {
                string plain = GetCachedPlainShadowText(richText);
                GUI.color = new Color(1f, 1f, 1f, alpha);
                GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), plain, shadowStyle);
                GUI.Label(new Rect(rect.x + 1f, rect.y + 2f, rect.width, rect.height), plain, shadowStyle);
            }

            GUI.color = prev;
            GUI.Label(rect, richText, mainStyle);

            if (drawGoldRule && _whiteTex != null)
            {
                Color accent = ruleColor ?? new Color(0.784f, 0.608f, 0.235f, 0.85f); // #C89B3C hammered gold
                float ruleW = Mathf.Min(rect.width * 0.64f, 380f);
                float ruleX = rect.x + (rect.width - ruleW) * 0.5f;
                GUI.color = new Color(accent.r, accent.g, accent.b, accent.a * alpha);
                GUI.DrawTexture(new Rect(ruleX, rect.yMax - 2f, ruleW, 1.5f), _whiteTex);
                GUI.color = prev;
            }
        }

        private void DrawBorderRect(Rect rect, float thickness, Color borderColor)
        {
            if (_whiteTex == null)
            {
                return;
            }

            Color prev = GUI.color;
            GUI.color = borderColor;
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, thickness), _whiteTex);
            GUI.DrawTexture(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), _whiteTex);
            GUI.DrawTexture(new Rect(rect.x, rect.y, thickness, rect.height), _whiteTex);
            GUI.DrawTexture(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), _whiteTex);
            GUI.color = prev;
        }

        private static Color ResolveRoleTrimColor(bool isDead, TttRole role)
        {
            if (isDead)
            {
                return new Color(0.784f, 0.608f, 0.235f, 0.92f); // #C89B3C hammered gold
            }

            if (role == TttRole.Traitor)
            {
                return new Color(0.784f, 0.243f, 0.196f, 0.98f); // #C83E32 hammered crimson
            }

            if (role == TttRole.Detective || role == TttRole.Deputy)
            {
                return new Color(0.231f, 0.549f, 0.910f, 0.98f); // #3B8CE8 hammered sapphire
            }

            return new Color(0.784f, 0.608f, 0.235f, 0.96f); // #C89B3C hammered gold
        }

        private static bool ShouldShowVoiceStatusInHud()
        {
            if (TttHostMenuModal.IsOpen)
            {
                return true;
            }

            KeyCode proxKey = TttConfig.Instance?.ProximityPttKeyCode ?? KeyCode.V;
            KeyCode radioKey = TttConfig.Instance?.TraitorRadioPttKeyCode ?? KeyCode.Y;
            if (Input.GetKey(proxKey) || Input.GetKey(radioKey))
            {
                return true;
            }

            return !string.IsNullOrEmpty(_voiceStatus) &&
                   _voiceStatus.IndexOf("TRANSMIT", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void OnGUI()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (ZNet.instance == null || Player.m_localPlayer == null)
            {
                _dormantHintWorldShown = string.Empty;
                _dormantHintUntilTime = 0f;
                return;
            }

            if (!IsEnabled)
            {
                if (Menu.IsVisible() || IsPartyHubLoaded())
                {
                    return;
                }

                EnsureStyles();
                if (Event.current != null && Event.current.type == EventType.Repaint)
                {
                    Matrix4x4 dormantPrevMatrix = TttUiScale.BeginGuiScale(out float dormantVirtualWidth, out _, out _);
                    try
                    {
                        DrawDormantWorldHint(dormantVirtualWidth);
                    }
                    finally
                    {
                        TttUiScale.EndGuiScale(dormantPrevMatrix);
                    }
                }
                return;
            }

            // Suppress transient HUD banners & overlays cleanly whenever the Escape menu or build wheel is visible.
            if (Menu.IsVisible() || (Hud.instance != null && Hud.IsPieceSelectionVisible()))
            {
                return;
            }

            EnsureKeybindSubscriptions();
            EnsureStyles();

            Matrix4x4 prevMatrix = TttUiScale.BeginGuiScale(out float virtualWidth, out float virtualHeight, out float scale);
            try
            {
                if (Event.current != null && Event.current.type == EventType.Repaint)
                {
                    DrawEclipseBlackoutOverlay(virtualWidth, virtualHeight);
                    DrawCinderStormOverlay(virtualWidth);
                    DrawRavenFogOverlay(virtualWidth);
                    DrawRavenScoutBanner(virtualWidth);
                    DrawMurderBlindOverlay(virtualWidth, virtualHeight);
                    DrawWorldMarkers(virtualWidth, virtualHeight, scale);
                    DrawCrosshairHitmarker(virtualWidth, virtualHeight);
                    DrawToast(virtualWidth, virtualHeight);
                    DrawWaitLobbyGuidanceBanner(virtualWidth);
                    DrawSpectatorBar(virtualWidth);
                    DrawSpectatorRespawnRoleBanner(virtualWidth);
                    DrawActiveGadgetPrompt(virtualWidth, virtualHeight);
                    DrawPassiveStatusIconStrip(virtualHeight);
                    DrawTacticalRadarLegendStrip(virtualWidth);
                }

                DrawRoleRevealBanner(virtualWidth, virtualHeight);
                DrawBottomLeftHudPanel(virtualHeight);
            }
            finally
            {
                TttUiScale.EndGuiScale(prevMatrix);
            }
        }

        private static bool IsPropHuntSessionActive()
        {
            return TttSessionGate.IsOtherPartyModActive(out _);
        }

        private static bool IsPartyHubLoaded()
        {
            try
            {
                return BepInEx.Bootstrap.Chainloader.PluginInfos != null &&
                       BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.nharder.valheimpartyhub");
            }
            catch
            {
                return false;
            }
        }

        internal static bool ShouldShowDormantWorldHintCore(
            bool isHostMenuOpen,
            bool isOtherPartyModActive,
            bool isPartyHubLoaded,
            bool isEscapeMenuVisible)
        {
            return !isHostMenuOpen &&
                   !isOtherPartyModActive &&
                   !isPartyHubLoaded &&
                   !isEscapeMenuVisible;
        }

        private void DrawDormantWorldHint(float virtualWidth)
        {
            if (!ShouldShowDormantWorldHintCore(
                    TttHostMenuModal.IsOpen,
                    IsPropHuntSessionActive(),
                    IsPartyHubLoaded(),
                    Menu.IsVisible()))
            {
                return;
            }

            string worldName = ZNet.instance != null ? (ZNet.instance.GetWorldName() ?? "world") : "world";
            if (!string.Equals(_dormantHintWorldShown, worldName, StringComparison.Ordinal))
            {
                _dormantHintWorldShown = worldName;
                _dormantHintUntilTime = Time.unscaledTime + 7.5f;
            }

            float remaining = _dormantHintUntilTime - Time.unscaledTime;
            if (remaining <= 0f)
            {
                return;
            }

            float alpha = remaining < 1.2f ? Mathf.Clamp01(remaining / 1.2f) : 0.90f;
            Color prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);

            if (_lastDormantHintKeybindRev != _keybindRevision || string.IsNullOrEmpty(_cachedDormantHintText))
            {
                _lastDormantHintKeybindRev = _keybindRevision;
                string hostKey = TttConfig.Instance?.HostMenuKeyLabel ?? "F6";
                _cachedDormantHintText =
                    $"<color=#FFFDF7>ValheimTTT dormant — Press <color=#FFE082><b>[{hostKey}]</b></color> or type <color=#FFE082><b>/ttt enable</b></color> to start TTT</color>";
            }

            float w = Mathf.Min(580f, virtualWidth - 40f);
            const float h = 30f;
            Rect rect = new Rect((virtualWidth - w) * 0.5f, 18f, w, h);
            DrawDropShadowedBannerText(rect, _cachedDormantHintText, _contextBarStyle, _contextBarShadowStyle);
            GUI.color = prev;
        }

        private void DrawWaitLobbyGuidanceBanner(float virtualWidth)
        {
            if (_roundState.Phase != RoundPhase.Wait || TttHostMenuModal.IsOpen)
            {
                return;
            }

            int players = ResolveConnectedPlayerCount() + Math.Max(0, TttEffectiveConfig.Current.BotCount);
            int minPlayers = Mathf.Max(1, TttEffectiveConfig.Current.MinPlayers);

            if (_lastWaitBannerPlayers != players ||
                _lastWaitBannerMinPlayers != minPlayers ||
                _lastWaitBannerKeybindRev != _keybindRevision ||
                string.IsNullOrEmpty(_cachedWaitBannerText))
            {
                _lastWaitBannerPlayers = players;
                _lastWaitBannerMinPlayers = minPlayers;
                _lastWaitBannerKeybindRev = _keybindRevision;
                string hostKey = TttConfig.Instance?.HostMenuKeyLabel ?? "F6";
                _cachedWaitBannerText =
                    $"<color=#FFE082><b>WAITING IN SKY LOBBY ({players} / {minPlayers})</b></color> <color=#FFFDF7>— Press</color> <color=#FFE082><b>[{hostKey}] Host Setup</b></color> <color=#FFFDF7>to Add Bots, Pick Mode, or Start</color>";
            }

            float w = Mathf.Min(820f, virtualWidth - 36f);
            const float h = 32f;
            Rect rect = new Rect((virtualWidth - w) * 0.5f, 16f, w, h);
            DrawDropShadowedBannerText(rect, _cachedWaitBannerText, _contextBarStyle, _contextBarShadowStyle);
        }

        private void DrawSpectatorRespawnRoleBanner(float virtualWidth)
        {
            if (!_roundState.LocalIsDead || _roundState.Phase != RoundPhase.Active)
            {
                return;
            }

            string? banner = null;
            if (_role == TttRole.Phantom)
            {
                banner = "<color=#C5A3FF><b>HAUNTING YOUR KILLER</b></color> <color=#FFFDF7>— You will <b>REVIVE at 50 HP</b> if they die before your corpse is burned!</color>";
            }
            else if (_roundState.ActiveMode == TttGameMode.Infection && _role == TttRole.Innocent)
            {
                banner = "<color=#55FF66><b>REANIMATING AS INFECTED...</b></color>";
            }

            if (string.IsNullOrEmpty(banner))
            {
                return;
            }

            float w = Mathf.Min(780f, virtualWidth - 36f);
            const float h = 30f;
            float y = SilentDeathPatches.IsLocalPlayerSpectating ? 50f : 16f;
            DrawDropShadowedBannerText(new Rect((virtualWidth - w) * 0.5f, y, w, h), banner!, _contextBarStyle, _contextBarShadowStyle);
        }

        private void DrawEclipseBlackoutOverlay(float virtualWidth, float virtualHeight)
        {
            Color prev = GUI.color;

            // Initial white-violet lightning flash overlay on Fenrir Eclipse start.
            float flashAlpha = ShopTransactionService.LocalEclipseFlashAlpha;
            if (_whiteTex != null && flashAlpha > 0.005f)
            {
                GUI.color = new Color(0.86f, 0.78f, 1.0f, Mathf.Clamp01(flashAlpha));
                GUI.DrawTexture(new Rect(0f, 0f, virtualWidth, virtualHeight), _whiteTex);
                GUI.color = prev;
            }

            if (!_eclipseActive)
            {
                return;
            }

            float remaining = _eclipseEndUnscaledTime - Time.unscaledTime;
            if (remaining <= 0f)
            {
                _eclipseActive = false;
                _eclipseEndUnscaledTime = 0f;
                _eclipseTriggeredBy = string.Empty;
                return;
            }

            float fade = remaining < 0.75f ? Mathf.Clamp01(remaining / 0.75f) : 1f;
            float pulse = 0.84f + 0.16f * Mathf.Sin(Time.unscaledTime * 5.0f);

            if (_eclipseVignetteTex != null)
            {
                GUI.color = new Color(1f, 1f, 1f, fade);
                GUI.DrawTexture(new Rect(0f, 0f, virtualWidth, virtualHeight), _eclipseVignetteTex);
            }

            float w = Mathf.Min(580f, virtualWidth - 40f);
            const float h = 34f;
            float y = SilentDeathPatches.IsLocalPlayerSpectating ? 52f : 18f;
            Rect rect = new Rect((virtualWidth - w) * 0.5f, y, w, h);

            GUI.color = new Color(1f, 1f, 1f, fade * pulse);
            int secCeil = Mathf.Max(1, Mathf.CeilToInt(remaining));
            if (_lastEclipseBannerSec != secCeil ||
                !string.Equals(_lastEclipseBannerTrigger, _eclipseTriggeredBy, StringComparison.Ordinal) ||
                string.IsNullOrEmpty(_cachedEclipseBannerText))
            {
                _lastEclipseBannerSec = secCeil;
                _lastEclipseBannerTrigger = _eclipseTriggeredBy;
                string triggerSuffix = string.IsNullOrEmpty(_eclipseTriggeredBy)
                    ? string.Empty
                    : $"  <color=#FFFDF7>({_eclipseTriggeredBy})</color>";
                _cachedEclipseBannerText = $"<color=#FFE082><b>FENRIR ECLIPSE BLACKOUT — {secCeil}s</b></color>{triggerSuffix}";
            }
            DrawDropShadowedBannerText(
                rect,
                _cachedEclipseBannerText,
                _eclipseBannerStyle ?? _contextBarStyle,
                _eclipseBannerShadowStyle ?? _contextBarShadowStyle,
                drawGoldRule: true,
                ruleColor: new Color(0.784f, 0.608f, 0.235f, 0.90f));

            GUI.color = prev;
        }

        private void DrawCinderStormOverlay(float virtualWidth)
        {
            if (!_cinderStormActive)
            {
                return;
            }

            float remaining = _cinderStormEndUnscaledTime - Time.unscaledTime;
            if (remaining <= 0f)
            {
                _cinderStormActive = false;
                _cinderStormEndUnscaledTime = 0f;
                return;
            }

            float fade = remaining < 0.75f ? Mathf.Clamp01(remaining / 0.75f) : 1f;
            float pulse = 0.86f + 0.14f * Mathf.Sin(Time.unscaledTime * 6.0f);
            int secCeil = Mathf.Max(1, Mathf.CeilToInt(remaining));
            if (_lastCinderStormBannerSec != secCeil || string.IsNullOrEmpty(_cachedCinderStormBannerText))
            {
                _lastCinderStormBannerSec = secCeil;
                _cachedCinderStormBannerText =
                    $"<color=#FFE082><b>ASHLANDS CINDER STORM — {secCeil}s</b></color> <color=#FF8855>| SEEK ROOF COVER</color>";
            }

            float w = Mathf.Min(600f, virtualWidth - 40f);
            const float h = 34f;
            float y = SilentDeathPatches.IsLocalPlayerSpectating ? 52f : 18f;
            if (_eclipseActive)
            {
                y += 40f;
            }

            Rect rect = new Rect((virtualWidth - w) * 0.5f, y, w, h);
            Color prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, fade * pulse);
            DrawDropShadowedBannerText(
                rect,
                _cachedCinderStormBannerText,
                _eclipseBannerStyle ?? _contextBarStyle,
                _eclipseBannerShadowStyle ?? _contextBarShadowStyle,
                drawGoldRule: true,
                ruleColor: new Color(0.95f, 0.45f, 0.20f, 0.90f));

            GUI.color = prev;
        }

        private void DrawRavenFogOverlay(float virtualWidth)
        {
            if (!_ravenFogActive)
            {
                return;
            }

            float remaining = _ravenFogEndUnscaledTime - Time.unscaledTime;
            if (remaining <= 0f)
            {
                _ravenFogActive = false;
                _ravenFogEndUnscaledTime = 0f;
                return;
            }

            float fade = remaining < 0.75f ? Mathf.Clamp01(remaining / 0.75f) : 1f;
            float pulse = 0.86f + 0.14f * Mathf.Sin(Time.unscaledTime * 4.5f);
            int secCeil = Mathf.Max(1, Mathf.CeilToInt(remaining));
            if (_lastRavenFogBannerSec != secCeil || string.IsNullOrEmpty(_cachedRavenFogBannerText))
            {
                _lastRavenFogBannerSec = secCeil;
                _cachedRavenFogBannerText =
                    $"<color=#FFE082><b>ODIN'S RAVEN FOG — {secCeil}s</b></color> <color=#FFFDF7>| VISIBILITY DROPS</color>";
            }

            float w = Mathf.Min(640f, virtualWidth - 40f);
            const float h = 34f;
            float y = SilentDeathPatches.IsLocalPlayerSpectating ? 52f : 18f;
            if (_eclipseActive)
            {
                y += 40f;
            }
            if (_cinderStormActive)
            {
                y += 38f;
            }

            Rect rect = new Rect((virtualWidth - w) * 0.5f, y, w, h);
            Color prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, fade * pulse);
            DrawDropShadowedBannerText(
                rect,
                _cachedRavenFogBannerText,
                _eclipseBannerStyle ?? _contextBarStyle,
                _eclipseBannerShadowStyle ?? _contextBarShadowStyle,
                drawGoldRule: true,
                ruleColor: new Color(0.784f, 0.608f, 0.235f, 0.85f));

            GUI.color = prev;
        }

        private void DrawRavenScoutBanner(float virtualWidth)
        {
            if (!SpectatorDronePatches.IsRavenScouting)
            {
                return;
            }

            int secCeil = Mathf.Max(0, Mathf.CeilToInt(SpectatorDronePatches.RavenScoutRemainingSeconds));
            if (_lastRavenScoutBannerSec != secCeil || string.IsNullOrEmpty(_cachedRavenScoutBannerText))
            {
                _lastRavenScoutBannerSec = secCeil;
                _cachedRavenScoutBannerText =
                    $"<color=#FFE082><b>ODIN'S RAVEN SCOUT — {secCeil}s</b></color> <color=#FFFDF7>| RMB / ESC Return</color>";
            }

            float w = Mathf.Min(560f, virtualWidth - 40f);
            const float h = 32f;
            float y = 18f;
            if (_eclipseActive)
            {
                y += 40f;
            }
            if (_cinderStormActive)
            {
                y += 38f;
            }
            if (_ravenFogActive)
            {
                y += 38f;
            }

            Rect rect = new Rect((virtualWidth - w) * 0.5f, y, w, h);
            DrawDropShadowedBannerText(rect, _cachedRavenScoutBannerText, _contextBarStyle, _contextBarShadowStyle);
        }

        private void DrawMurderBlindOverlay(float virtualWidth, float virtualHeight)
        {
            if (_whiteTex == null || _blindUntilTime <= 0f)
            {
                return;
            }

            float remaining = _blindUntilTime - Time.unscaledTime;
            if (remaining <= 0f)
            {
                _blindUntilTime = 0f;
                return;
            }

            float fade = remaining < 0.8f ? Mathf.Clamp01(remaining / 0.8f) : 1f;
            Color prev = GUI.color;
            GUI.color = new Color(0.02f, 0.02f, 0.04f, 0.90f * fade);
            GUI.DrawTexture(new Rect(0f, 0f, virtualWidth, virtualHeight), _whiteTex);
            GUI.color = new Color(1f, 1f, 1f, fade);

            int tenths = Mathf.Max(0, Mathf.CeilToInt(remaining * 10f));
            if (_lastBlindTenths != tenths || string.IsNullOrEmpty(_cachedBlindBannerText))
            {
                _lastBlindTenths = tenths;
                _cachedBlindBannerText = $"<color=#E85548><b>BLINDED — Friendly Fire Penalty ({tenths * 0.1f:0.0}s)</b></color>";
            }

            const float w = 480f;
            const float h = 40f;
            Rect rect = new Rect((virtualWidth - w) * 0.5f, virtualHeight * 0.42f, w, h);
            DrawDropShadowedBannerText(rect, _cachedBlindBannerText, _eclipseBannerStyle ?? _contextBarStyle, _eclipseBannerShadowStyle ?? _contextBarShadowStyle);
            GUI.color = prev;
        }

        private float ComputeBottomLeftCrestHeight(bool showVoiceLine, bool hasContextLine)
        {
            float height = 112f;
            if (hasContextLine)
            {
                height += 16f;
            }
            if (showVoiceLine)
            {
                height += 16f;
            }
            return height;
        }

        private void RefreshBottomLeftCrestCaches(
            out bool showMurderShards,
            out bool showDnaLine,
            out bool showShopCredits,
            out bool showVoiceLine,
            out bool hasContextLine)
        {
            int waitCount = _roundState.Phase == RoundPhase.Wait
                ? ResolveConnectedPlayerCount() + Math.Max(0, TttEffectiveConfig.Current.BotCount)
                : 0;
            int minPlayers = Mathf.Max(1, TttEffectiveConfig.Current.MinPlayers);
            int secCeil = Mathf.Max(0, Mathf.CeilToInt(_roundState.RemainingSeconds));

            if (_lastHeaderDead != _roundState.LocalIsDead ||
                _lastHeaderRole != _role ||
                _lastHeaderMode != _roundState.ActiveMode ||
                _lastHeaderPhase != _roundState.Phase ||
                _lastHeaderSec != secCeil ||
                _lastHeaderHaste != _roundState.IsHaste ||
                _lastHeaderWaitPlayers != waitCount ||
                _lastHeaderMinPlayers != minPlayers)
            {
                _lastHeaderDead = _roundState.LocalIsDead;
                _lastHeaderRole = _role;
                _lastHeaderMode = _roundState.ActiveMode;
                _lastHeaderPhase = _roundState.Phase;
                _lastHeaderSec = secCeil;
                _lastHeaderHaste = _roundState.IsHaste;
                _lastHeaderWaitPlayers = waitCount;
                _lastHeaderMinPlayers = minPlayers;

                _cachedHeaderRoleLabel = FormatRoleBadge(_roundState.LocalIsDead, _role, _roundState.ActiveMode);
                _cachedHeaderTimerLabel = FormatPhaseTimer(_roundState, waitCount, minPlayers);
            }

            bool hasArmor = VitalsNormalizationPatches.LocalHasBodyArmor;
            bool ownsDisg = ShopTransactionService.LocalOwnsDisguiser;
            bool disgActive = ShopTransactionService.LocalDisguiserActive;
            bool ownsRadar = ShopTransactionService.LocalOwnsRadar;
            bool ownsDefuser = ShopTransactionService.LocalOwnsDefuser;
            bool carryingBag = TttCorpseComponent.LocalCarryingBaggedCorpse;
            if (_lastStatusRole != _role ||
                _lastStatusMode != _roundState.ActiveMode ||
                _lastStatusCredits != _credits ||
                _lastStatusArmor != hasArmor ||
                _lastStatusOwnsDisg != ownsDisg ||
                _lastStatusDisgActive != disgActive ||
                _lastStatusRadar != ownsRadar ||
                _lastStatusDefuser != ownsDefuser ||
                _lastStatusBagged != carryingBag ||
                _lastStatusGlitchWarning != _hasGlitchWarning ||
                _lastStatusKeybindRev != _keybindRevision ||
                !string.Equals(_lastStatusVoice, _voiceStatus, StringComparison.Ordinal))
            {
                _lastStatusRole = _role;
                _lastStatusMode = _roundState.ActiveMode;
                _lastStatusCredits = _credits;
                _lastStatusArmor = hasArmor;
                _lastStatusOwnsDisg = ownsDisg;
                _lastStatusDisgActive = disgActive;
                _lastStatusRadar = ownsRadar;
                _lastStatusDefuser = ownsDefuser;
                _lastStatusBagged = carryingBag;
                _lastStatusGlitchWarning = _hasGlitchWarning;
                _lastStatusKeybindRev = _keybindRevision;
                _lastStatusVoice = _voiceStatus;

                string bagKey = TttConfig.Instance?.CorpseBagKeyLabel ?? "J";
                string badges = string.Empty;
                if (_role == TttRole.Traitor && _hasGlitchWarning) badges += "<color=#FFA64D>[GLITCH MOLE]</color> ";
                if (_role == TttRole.Jester) badges += "<color=#FF66CC>[0 DMG — BAIT]</color> ";
                if (_role == TttRole.Glitch) badges += "<color=#FFA64D>[DISGUISED AS T]</color> ";
                if (_role == TttRole.Phantom) badges += "<color=#9B7BFF>[HAUNT ON DEATH]</color> ";
                if (_role == TttRole.Swapper) badges += "<color=#E066FF>[SWAP ON DEATH]</color> ";
                if (_role == TttRole.Deputy) badges += "<color=#55B8FF>[BACKUP DETECTIVE]</color> ";
                if (_role == TttRole.Jackal) badges += "<color=#1CE8B5>[SOLO 3RD FACTION]</color> ";
                if (_role == TttRole.Medium) badges += "<color=#8A7CFF>[SPIRIT SENSE]</color> ";
                if (_role == TttRole.Infected) badges += "<color=#55FF66>[DRAUGR HIVE]</color> ";
                if (_role == TttRole.Hunter) badges += "<color=#CC66FF>[SHADOW CLOAK]</color> ";
                if (carryingBag) badges += $"<color=#FF9966>[BODY BAGGED — {bagKey}]</color> ";
                _cachedBadgesLine = badges.TrimEnd();
            }

            bool shopMode = _roundState.ActiveMode == TttGameMode.ClassicTtt ||
                            _roundState.ActiveMode == TttGameMode.JackalHunt;
            showShopCredits = shopMode &&
                              !_roundState.LocalIsDead &&
                              (_role == TttRole.Traitor || _role == TttRole.Detective || _role == TttRole.Jackal);
            if (showShopCredits && (_lastCreditsPill != _credits || string.IsNullOrEmpty(_cachedCreditsPill)))
            {
                _lastCreditsPill = _credits;
                _cachedCreditsPill = $"<color=#FFE082><b>{_credits} CR</b></color>";
            }

            showMurderShards = _roundState.ActiveMode == TttGameMode.Murder &&
                               _roundState.Phase == RoundPhase.Active &&
                               !_roundState.LocalIsDead;
            if (showMurderShards && (_lastShardsCollected != _shardsCollected || _lastShardsRequired != _shardsRequired))
            {
                _lastShardsCollected = _shardsCollected;
                _lastShardsRequired = _shardsRequired;
                _cachedShardsLine = $"<color=#FFE082><b>Rune Shards: {_shardsCollected} / {_shardsRequired}</b></color>";
            }

            showDnaLine = !showMurderShards && !string.IsNullOrEmpty(_dnaStatus) && Time.unscaledTime <= _dnaStatusUntilTime;
            hasContextLine = showMurderShards || showDnaLine || !string.IsNullOrEmpty(_cachedBadgesLine);

            showVoiceLine = ShouldShowVoiceStatusInHud();
            if (showVoiceLine && (!string.Equals(_lastVoiceLineRaw, _voiceStatus, StringComparison.Ordinal) || string.IsNullOrEmpty(_cachedVoiceLine)))
            {
                _lastVoiceLineRaw = _voiceStatus;
                _cachedVoiceLine = $"<color=#EADBC0>Voice:</color> {FormatVoiceStatusColored(_voiceStatus)}";
            }
        }

        private void DrawBottomLeftHudPanel(float virtualHeight)
        {
            RefreshBottomLeftCrestCaches(
                out bool showMurderShards,
                out bool showDnaLine,
                out bool showShopCredits,
                out bool showVoiceLine,
                out bool hasContextLine);

            const float width = 310f;
            float height = ComputeBottomLeftCrestHeight(showVoiceLine, hasContextLine);

            float x = 18f;
            float y = virtualHeight - height - 18f;
            Rect outerRect = new Rect(x, y, width, height);
            Color roleAccentColor = ResolveRoleTrimColor(_roundState.LocalIsDead, _role);

            // High-Contrast Obsidian-Oak panel (#0D0906 @ 98.5%) + recessed #16100B well with #A67C37 bronze border + 2px #FFE082 bright gold outer frame
            if (_bgTex != null)
            {
                GUI.DrawTexture(outerRect, _bgTex);
            }
            if (_oakInsetTex != null)
            {
                GUI.DrawTexture(new Rect(x + 4f, y + 4f, width - 8f, height - 8f), _oakInsetTex);
            }
            DrawBorderRect(new Rect(x + 4f, y + 4f, width - 8f, height - 8f), 1f, TttObsidianOakTheme.BronzeBorder);
            DrawBorderRect(outerRect, 2f, TttObsidianOakTheme.OuterGoldBorder);

            GUILayout.BeginArea(new Rect(x + 11f, y + 8f, width - 22f, height - 16f));

            // Row 1: Crisp Role Crest Title + Warm Gold Round Timer
            GUILayout.BeginHorizontal();
            GUILayout.Label(_cachedHeaderRoleLabel, _titleStyle, GUILayout.Height(21f));
            GUILayout.FlexibleSpace();
            GUILayout.Label(_cachedHeaderTimerLabel, _timerStyle, GUILayout.Height(21f));
            GUILayout.EndHorizontal();

            // Thin role-accented rule separating crest title from vitals
            GUILayout.Space(4f);
            Rect sepRect = GUILayoutUtility.GetRect(width - 22f, 1.5f);
            if (_whiteTex != null)
            {
                Color prevSep = GUI.color;
                GUI.color = new Color(roleAccentColor.r, roleAccentColor.g, roleAccentColor.b, 0.85f);
                GUI.DrawTexture(sepRect, _whiteTex);
                GUI.color = prevSep;
            }
            GUILayout.Space(6f);

            // Row 2: Compact HP Bar + Warm-White HP/Stamina readout (+ Credits when relevant)
            Player local = Player.m_localPlayer;
            float hpClamped = Mathf.Clamp(local.GetHealth(), 0f, CombatMath.NormalizedHp);
            float stamClamped = Mathf.Clamp(local.GetStamina(), 0f, CombatMath.NormalizedStamina);
            int hpInt = Mathf.RoundToInt(hpClamped);
            int stamInt = Mathf.RoundToInt(stamClamped);
            if (_lastHpInt != hpInt || _lastStamInt != stamInt)
            {
                _lastHpInt = hpInt;
                _lastStamInt = stamInt;
                _cachedHpReadout = $"<b>{hpInt}</b> <color=#EADBC0>HP</color>";
                _cachedStamReadout = $"<color=#EADBC0>STM</color> <b>{stamInt}</b>";
            }

            GUILayout.BeginHorizontal();
            Rect barRect = GUILayoutUtility.GetRect(112f, 10f, GUILayout.Width(112f), GUILayout.Height(10f));
            barRect.y += 4f;
            if (_whiteTex != null)
            {
                Color prevBar = GUI.color;
                GUI.color = TttObsidianOakTheme.PanelBackground; // #0D0906 trough
                GUI.DrawTexture(barRect, _whiteTex);

                float hpFrac = Mathf.Clamp01(hpClamped / CombatMath.NormalizedHp);
                float fillW = Mathf.Max(0f, (barRect.width - 2f) * hpFrac);
                if (fillW > 0.5f)
                {
                    GUI.color = hpFrac <= 0.30f
                        ? new Color(0.92f, 0.24f, 0.20f, 1f)
                        : TttObsidianOakTheme.BloodCrimsonButton;
                    GUI.DrawTexture(new Rect(barRect.x + 1f, barRect.y + 1f, fillW, barRect.height - 2f), _whiteTex);
                }

                GUI.color = prevBar;
                DrawBorderRect(barRect, 1f, TttObsidianOakTheme.BronzeBorder);
            }
            GUILayout.Space(8f);
            GUILayout.Label(_cachedHpReadout, _bodyStyle, GUILayout.Width(56f), GUILayout.Height(18f));
            GUILayout.Label(_cachedStamReadout, _smallStyle, GUILayout.Width(58f), GUILayout.Height(18f));
            if (showShopCredits)
            {
                GUILayout.FlexibleSpace();
                GUILayout.Label(_cachedCreditsPill, _bodyStyle, GUILayout.Height(18f));
            }
            GUILayout.EndHorizontal();

            // Row 3 (Optional): Murder Shards / Active DNA Trace / Role Badge
            if (showMurderShards)
            {
                GUILayout.Space(3f);
                GUILayout.Label(_cachedShardsLine, _smallStyle, GUILayout.Height(16f));
            }
            else if (showDnaLine)
            {
                GUILayout.Space(3f);
                GUILayout.Label(_dnaStatus, _smallStyle, GUILayout.Height(16f));
            }
            else if (!string.IsNullOrEmpty(_cachedBadgesLine))
            {
                GUILayout.Space(3f);
                GUILayout.Label(_cachedBadgesLine, _smallStyle, GUILayout.Height(16f));
            }

            // Row 4 (Optional): Voice status ONLY while PTT held, transmitting, or [F1]/[F6] menu is open
            if (showVoiceLine)
            {
                GUILayout.Space(2f);
                GUILayout.Label(_cachedVoiceLine, _smallStyle, GUILayout.Height(15f));
            }

            // Row 5: Compact Single-Line Keybind Footer in Crisp Parchment (#EADBC0)
            bool radioEnabled = TttEffectiveConfig.Current.TraitorRadioEnabled;
            if (_lastKeybindRole != _role ||
                _lastKeybindMode != _roundState.ActiveMode ||
                _lastKeybindRadioEnabled != radioEnabled ||
                _lastKeybindRev != _keybindRevision)
            {
                _lastKeybindRole = _role;
                _lastKeybindMode = _roundState.ActiveMode;
                _lastKeybindRadioEnabled = radioEnabled;
                _lastKeybindRev = _keybindRevision;

                string voiceKey = TttConfig.Instance?.ProximityPttKeyLabel ?? "V";
                string radioKey = TttConfig.Instance?.TraitorRadioPttKeyLabel ?? "Y";
                string buyKey = TttConfig.Instance?.BuyMenuKeyLabel ?? "M";
                string calloutKey = TttConfig.Instance?.CalloutWheelKeyLabel ?? "Z";
                string helpKey = TttConfig.Instance?.HelpKeyLabel ?? "F1";
                string invKey = TttConfig.Instance?.InventoryKeyLabel ?? "I";
                bool allowShop = _roundState.ActiveMode == TttGameMode.ClassicTtt ||
                                 _roundState.ActiveMode == TttGameMode.JackalHunt;

                if (_role == TttRole.Traitor)
                {
                    string radioPart = radioEnabled ? $" · [{radioKey}] Radio" : string.Empty;
                    string shopPart = allowShop ? $" · [{buyKey}] Shop" : string.Empty;
                    _cachedKeybindLine = $"[{voiceKey}] Mic{radioPart}{shopPart} · [{calloutKey}] Call · [{helpKey}] Guide";
                }
                else if (_role == TttRole.Infected)
                {
                    string radioPart = radioEnabled ? $" · [{radioKey}] Hive" : string.Empty;
                    _cachedKeybindLine = $"[{voiceKey}] Mic{radioPart} · [{calloutKey}] Call · [{helpKey}] Guide";
                }
                else if ((_role == TttRole.Detective || _role == TttRole.Jackal) && allowShop)
                {
                    _cachedKeybindLine = $"[{voiceKey}] Mic · [{buyKey}] Shop · [{calloutKey}] Call · [{helpKey}] Guide";
                }
                else
                {
                    _cachedKeybindLine = $"[{voiceKey}] Mic · [{calloutKey}] Call · [{invKey}] Inv · [{helpKey}] Guide";
                }
            }

            GUILayout.FlexibleSpace();
            GUILayout.Label(_cachedKeybindLine, _footerStyle, GUILayout.Height(15f));

            GUILayout.EndArea();
        }

        private void DrawPassiveStatusIconStrip(float virtualHeight)
        {
            if (_roundState.LocalIsDead || _roundState.Phase != RoundPhase.Active)
            {
                return;
            }

            _passiveBadgeScratch.Clear();
            if (VitalsNormalizationPatches.LocalHasBodyArmor)
            {
                _passiveBadgeScratch.Add((TttHudBadgeKind.Armor, "<color=#66CCFF>ARM</color>"));
            }

            if (ShopTransactionService.LocalOwnsDisguiser)
            {
                bool active = ShopTransactionService.LocalDisguiserActive;
                _passiveBadgeScratch.Add((
                    active ? TttHudBadgeKind.DisguiserOn : TttHudBadgeKind.DisguiserOff,
                    active ? "<color=#CC77FF>DISG</color>" : "<color=#9E8F78>OFF</color>"));
            }

            if (ShopTransactionService.LocalOwnsRadar)
            {
                _passiveBadgeScratch.Add((TttHudBadgeKind.Radar, "<color=#66FF88>RDR</color>"));
            }

            if (ShopTransactionService.LocalOwnsDefuser)
            {
                _passiveBadgeScratch.Add((TttHudBadgeKind.Defuser, "<color=#5AA8FF>DEF</color>"));
            }

            if (TttCorpseComponent.LocalCarryingBaggedCorpse)
            {
                _passiveBadgeScratch.Add((TttHudBadgeKind.BodyBag, "<color=#FF9966>BAG</color>"));
            }

            if (_passiveBadgeScratch.Count == 0 || _bgTex == null)
            {
                return;
            }

            RefreshBottomLeftCrestCaches(out _, out _, out _, out bool showVoiceLine, out bool hasContextLine);
            float crestHeight = ComputeBottomLeftCrestHeight(showVoiceLine, hasContextLine);

            const float iconSize = 18f;
            const float chipW = 64f;
            const float chipGap = 4f;
            const float stripH = 24f;
            float stripW = 8f + (_passiveBadgeScratch.Count * chipW) + ((_passiveBadgeScratch.Count - 1) * chipGap);
            float x = 18f;
            float y = virtualHeight - crestHeight - 18f - stripH - 6f;

            Rect stripRect = new Rect(x, y, stripW, stripH);
            GUI.DrawTexture(stripRect, _bgTex);
            DrawBorderRect(stripRect, 1f, TttObsidianOakTheme.BronzeBorder);

            float cursorX = x + 6f;
            float iconY = y + (stripH - iconSize) * 0.5f;
            for (int i = 0; i < _passiveBadgeScratch.Count; i++)
            {
                var badge = _passiveBadgeScratch[i];
                Texture2D? tex = TttIconAtlas.TryGetHudBadgeTexture(badge.Kind);
                if (tex != null)
                {
                    GUI.DrawTexture(
                        new Rect(cursorX, iconY, iconSize, iconSize),
                        tex,
                        ScaleMode.ScaleToFit,
                        alphaBlend: true);
                }

                GUI.Label(
                    new Rect(cursorX + iconSize + 4f, y, chipW - iconSize - 6f, stripH),
                    badge.RichLabel,
                    _badgeStripLabelStyle);
                cursorX += chipW + chipGap;
            }
        }

        private void DrawTacticalRadarLegendStrip(float virtualWidth)
        {
            if (!TttTacticalRadar.IsRadarActive || _bgTex == null)
            {
                return;
            }

            bool showTraitorAlly = TttTacticalRadar.CanViewTraitorTeamIntel(_role, _roundState.LocalIsDead);
            int totalEntries = BaseRadarLegendEntries.Length + (showTraitorAlly ? 1 : 0);

            const float iconSize = 14f;
            const float cellW = 46f;
            const float stripH = 22f;
            float stripW = 10f + (totalEntries * cellW);
            float x = Mathf.Max(16f, virtualWidth - stripW - 18f);
            const float y = 228f;

            Rect legendRect = new Rect(x, y, stripW, stripH);
            GUI.DrawTexture(legendRect, _bgTex);
            DrawBorderRect(legendRect, 1f, TttObsidianOakTheme.BronzeBorder);

            float cursorX = x + 6f;
            float iconY = y + (stripH - iconSize) * 0.5f;
            for (int i = 0; i < BaseRadarLegendEntries.Length; i++)
            {
                var entry = BaseRadarLegendEntries[i];
                Texture2D? tex = TttIconAtlas.TryGetRadarLegendTexture(entry.Kind);
                if (tex != null)
                {
                    GUI.DrawTexture(
                        new Rect(cursorX, iconY, iconSize, iconSize),
                        tex,
                        ScaleMode.ScaleToFit,
                        alphaBlend: true);
                }

                GUI.Label(
                    new Rect(cursorX + iconSize + 2f, y, cellW - iconSize - 2f, stripH),
                    entry.Label,
                    _legendLabelStyle);
                cursorX += cellW;
            }

            if (showTraitorAlly)
            {
                Texture2D? allyTex = TttIconAtlas.TryGetRadarLegendTexture(TttRadarLegendKind.Traitor);
                if (allyTex != null)
                {
                    GUI.DrawTexture(
                        new Rect(cursorX, iconY, iconSize, iconSize),
                        allyTex,
                        ScaleMode.ScaleToFit,
                        alphaBlend: true);
                }

                GUI.Label(
                    new Rect(cursorX + iconSize + 2f, y, cellW - iconSize - 2f, stripH),
                    "Ally",
                    _legendLabelStyle);
            }
        }

        private void DrawSpectatorBar(float virtualWidth)
        {
            if (!SilentDeathPatches.IsLocalPlayerSpectating)
            {
                return;
            }

            var status = SpectatorDronePatches.GetHudStatus();
            if (_lastSpecOrbiting != status.IsOrbiting ||
                _lastSpecBracket != status.TargetBracket ||
                _lastSpecRole != status.TargetRole ||
                !string.Equals(_lastSpecTargetName, status.TargetName, StringComparison.Ordinal))
            {
                _lastSpecOrbiting = status.IsOrbiting;
                _lastSpecTargetName = status.TargetName ?? string.Empty;
                _lastSpecBracket = status.TargetBracket;
                _lastSpecRole = status.TargetRole;

                if (status.IsOrbiting)
                {
                    string safeName = TttTextSanitizer.SanitizeRichText(_lastSpecTargetName, 32);
                    string hex = CombatMath.GetHealthBracketHexColor(status.TargetBracket);
                    string bracketLabel = CombatMath.GetHealthBracketLabel(status.TargetBracket);
                    string roleSuffix = status.TargetRole switch
                    {
                        TttRole.Traitor => " <color=#FF3333>[T]</color>",
                        TttRole.Detective => " <color=#3B9EFF>[D]</color>",
                        TttRole.Innocent => " <color=#4CFF4C>[I]</color>",
                        TttRole.Jester => " <color=#FF66CC>[J]</color>",
                        TttRole.Glitch => " <color=#FFA64D>[G]</color>",
                        TttRole.Phantom => " <color=#9B7BFF>[P]</color>",
                        TttRole.Infected => " <color=#55FF66>[Z]</color>",
                        TttRole.Hunter => " <color=#CC66FF>[H]</color>",
                        TttRole.Swapper => " <color=#E066FF>[S]</color>",
                        TttRole.Deputy => " <color=#55B8FF>[DEP]</color>",
                        TttRole.Jackal => " <color=#1CE8B5>[JK]</color>",
                        TttRole.Medium => " <color=#8A7CFF>[M]</color>",
                        _ => string.Empty
                    };
                    _cachedSpecLine =
                        $"<color=#FFE082><b>SPECTATING</b></color> <color=#FFFDF7>[ORBIT: <b>{safeName}</b>{roleSuffix} (<color={hex}>{bracketLabel}</color>)] — WASD/Space/Ctrl Fly | Shift Boost | LMB/RMB Orbit | E Inspect</color>";
                }
                else
                {
                    _cachedSpecLine =
                        "<color=#FFE082><b>SPECTATING</b></color> <color=#FFFDF7>[FREE CAM] — WASD/Space/Ctrl Fly | Shift Boost | LMB/RMB Orbit | E Inspect Corpse</color>";
                }
            }

            float w = Mathf.Min(880f, virtualWidth - 36f);
            const float h = 30f;
            Rect rect = new Rect((virtualWidth - w) * 0.5f, 14f, w, h);
            DrawDropShadowedBannerText(rect, _cachedSpecLine, _contextBarStyle, _contextBarShadowStyle);
        }

        private void DrawActiveGadgetPrompt(float virtualWidth, float virtualHeight)
        {
            if (_roundState.LocalIsDead || SilentDeathPatches.IsLocalPlayerSpectating)
            {
                return;
            }

            Player? local = Player.m_localPlayer;
            if (local == null || local.IsDead())
            {
                return;
            }

            ItemDrop.ItemData? held = local.GetCurrentWeapon();
            string? prompt = ResolveHeldGadgetPrompt(held);
            if (string.IsNullOrEmpty(prompt))
            {
                return;
            }

            float w = Mathf.Min(580f, virtualWidth - 40f);
            const float h = 28f;
            Rect rect = new Rect((virtualWidth - w) * 0.5f, virtualHeight - 64f, w, h);
            DrawDropShadowedBannerText(rect, prompt!, _contextBarStyle, _contextBarShadowStyle);
        }

        private static string? ResolveHeldGadgetPrompt(ItemDrop.ItemData? weapon)
        {
            if (weapon == null)
            {
                return null;
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, "TTT_Crowbar", "Viking Crowbar"))
            {
                return "<color=#FFD24C>Viking Crowbar:</color> [LMB] Swing (18) | [MMB] Heavy Shove (8s CD)";
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.Teleporter, "Bifrost Rune Teleporter"))
            {
                return "<color=#66CCFF>Bifrost Teleporter:</color> [RMB] Mark Recall | [LMB] Warp to Mark (20s CD)";
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.Binoculars, "Watcher Binoculars"))
            {
                return "<color=#4DA6FF>Watcher Binoculars:</color> Hold [RMB] Zoom | [E] Remote Corpse ID (26m LOS)";
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.FlareGun, "Muspelheim Flare Gun"))
            {
                return "<color=#FF7744>Muspelheim Flare Gun:</color> [LMB] Burn Corpse (<=15m, Single-Use)";
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.CorpseMine, "Draugr Corpse Booby-Trap"))
            {
                return "<color=#FF4C4C>Corpse Booby-Trap:</color> [LMB] Rig Unconfirmed Corpse (<=4.5m)";
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.Harpoon, "Kraken Abyssal Harpoon"))
            {
                return "<color=#66E0FF>Abyssal Harpoon:</color> [MMB] Throw (250 dmg, 1-Use) | [LMB] Poke (28)";
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.GoldenCrossbow, "Odin's Golden Judgment"))
            {
                return "<color=#FFD24C>Golden Judgment:</color> [LMB] Smite Traitor / Backfire on Innocent (1-Shot)";
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.RunicC4, "Runic C4"))
            {
                int fuse = Mathf.RoundToInt(BuyMenuModal.SelectedC4FuseSeconds);
                if (_lastPromptC4Fuse != fuse || string.IsNullOrEmpty(_cachedC4Prompt))
                {
                    _lastPromptC4Fuse = fuse;
                    _cachedC4Prompt = $"<color=#FF4C4C>Runic C4:</color> [LMB] Plant {fuse}s Timed Explosive";
                }
                return _cachedC4Prompt;
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.Decoy, "Loki Decoy Totem"))
            {
                return "<color=#CC77FF>Loki Decoy Totem:</color> [LMB] Deploy DNA & Radar Decoy";
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.HealingStation, "Runic Healing Station"))
            {
                int poolHp = Mathf.RoundToInt(TttEffectiveConfig.Current.HealingStationPoolHp);
                if (_lastPromptHealPoolHp != poolHp || string.IsNullOrEmpty(_cachedHealStationPrompt))
                {
                    _lastPromptHealPoolHp = poolHp;
                    _cachedHealStationPrompt = $"<color=#4CE0FF>Healing Station:</color> [LMB] Deploy {poolHp} HP Shared Healing Pool";
                }
                return _cachedHealStationPrompt;
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.WardStone, "Hugin's Ward Stone"))
            {
                return "<color=#4CC3FF>Hugin's Ward Stone:</color> [LMB] Deploy Proximity Alert Ward";
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.PoisonedMead, "Loki's Venom-Laced Mead"))
            {
                return "<color=#AAFF44>Venom-Laced Mead:</color> [LMB] Lace Mead Keg or Deploy Poisoned Tankard";
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.OdinRavenHorn, "Odin's Raven Horn"))
            {
                return "<color=#66D2FF>Odin's Raven Horn:</color> [LMB] Launch Scouting Raven (RMB / ESC Return)";
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.MisfireCrossbow, "Cursed Loki Misfire Arbalest"))
            {
                return "<color=#FF4C4C>Misfire Arbalest:</color> [LMB] Deploy Rigged Floor Arbalest Trap";
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.DnaScanner, "Odin's Rune DNA Scanner"))
            {
                return "<color=#4DA6FF>DNA Scanner:</color> Inspect Corpse [E] -> Sample Killer DNA";
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.AssassinDagger, "Runic Assassin Dagger"))
            {
                return "<color=#FF4C4C>Assassin Dagger:</color> [LMB] Silent Backstab from Behind (1-Use)";
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.FrostCrossbow, "Frost Cryo-Taser"))
            {
                return "<color=#66E0FF>Frost Cryo-Taser:</color> [LMB] Slow & Freeze Target (2 Shots)";
            }

            if (VikingArsenalFactory.IsItemMatch(weapon, TttWeaponIds.Discombobulator, "Discombobulator"))
            {
                return "<color=#66CCFF>Discombobulator:</color> [LMB] Throw Knockback Impulse Orb";
            }

            return null;
        }

        private static int ResolveConnectedPlayerCount()
        {
            ZNet? znet = ZNet.instance;
            if (znet != null && znet.m_players != null && znet.m_players.Count > 0)
            {
                return znet.m_players.Count;
            }

            return Player.m_localPlayer != null ? 1 : 0;
        }

        private void DrawRoleRevealBanner(float virtualWidth, float virtualHeight)
        {
            if (_bannerRole == TttRole.None || Time.unscaledTime > _bannerUntilTime)
            {
                return;
            }

            float remaining = _bannerUntilTime - Time.unscaledTime;
            float alpha = remaining < 0.7f ? Mathf.Clamp01(remaining / 0.7f) : 1f;

            Color prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);

            float w = Mathf.Min(760f, virtualWidth - 64f);
            bool hasCue = !string.IsNullOrEmpty(_bannerNewcomerCue);
            float h = hasCue ? 158f : 132f;
            Rect rect = new Rect((virtualWidth - w) * 0.5f, virtualHeight * 0.22f, w, h);
            if (_bgTex != null)
            {
                GUI.DrawTexture(rect, _bgTex);
            }
            if (_oakInsetTex != null)
            {
                GUI.DrawTexture(new Rect(rect.x + 4f, rect.y + 4f, rect.width - 8f, rect.height - 8f), _oakInsetTex);
            }
            DrawBorderRect(
                new Rect(rect.x + 4f, rect.y + 4f, rect.width - 8f, rect.height - 8f),
                1f,
                new Color(TttObsidianOakTheme.BronzeBorder.r, TttObsidianOakTheme.BronzeBorder.g, TttObsidianOakTheme.BronzeBorder.b, alpha));
            Color outerGold = TttObsidianOakTheme.OuterGoldBorder;
            DrawBorderRect(rect, 2f, new Color(outerGold.r, outerGold.g, outerGold.b, alpha));

            GUILayout.BeginArea(new Rect(rect.x + 12f, rect.y + 10f, rect.width - 24f, rect.height - 20f));

            string title = FormatRoleBannerTitle(_bannerRole, _roundState.ActiveMode);

            GUILayout.Label(title, _bannerTitleStyle);
            if (!string.IsNullOrEmpty(_bannerSubtitle))
            {
                GUILayout.Label(_bannerSubtitle, _bannerSubStyle);
            }

            if (hasCue)
            {
                GUILayout.Space(2f);
                GUILayout.Label(_bannerNewcomerCue, _bannerCueStyle ?? _bannerSubStyle);
            }

            if (!string.IsNullOrEmpty(_bannerHotkeys))
            {
                GUILayout.Space(4f);
                GUILayout.Label(_bannerHotkeys, _bannerSubStyle);
            }

            GUILayout.EndArea();
            GUI.color = prev;
        }

        private static string FormatRoleBannerTitle(TttRole role, TttGameMode mode)
        {
            if (role == TttRole.Infected)
            {
                return "<color=#55FF66>DRAUGR INFECTED</color>";
            }

            if (role == TttRole.Hunter)
            {
                return "<color=#CC66FF>NIFLHEIM HUNTER</color>";
            }

            if (mode == TttGameMode.Murder)
            {
                return role switch
                {
                    TttRole.Traitor => "<color=#FF4444>MURDERER</color>",
                    TttRole.Detective => "<color=#3B9EFF>LAWBRINGER</color>",
                    TttRole.Innocent => "<color=#4CFF4C>BYSTANDER</color>",
                    _ => string.Empty
                };
            }

            if (mode == TttGameMode.Infection && role == TttRole.Innocent)
            {
                return "<color=#4CFF4C>SURVIVOR</color>";
            }

            if (mode == TttGameMode.Hunter && role == TttRole.Innocent)
            {
                return "<color=#4CFF4C>SURVIVOR</color>";
            }

            if (mode == TttGameMode.Duel && role != TttRole.None)
            {
                return "<color=#FFD700>DUELIST</color>";
            }

            return role switch
            {
                TttRole.Innocent => "<color=#4CFF4C>YOU ARE INNOCENT</color>",
                TttRole.Detective => "<color=#3B9EFF>YOU ARE A DETECTIVE</color>",
                TttRole.Traitor => "<color=#FF3333>YOU ARE A TRAITOR</color>",
                TttRole.Jester => "<color=#FF66CC>YOU ARE THE JESTER</color>",
                TttRole.Glitch => "<color=#FFA64D>YOU ARE THE GLITCH</color>",
                TttRole.Phantom => "<color=#9B7BFF>YOU ARE THE PHANTOM</color>",
                TttRole.Swapper => "<color=#E066FF>YOU ARE THE SWAPPER</color>",
                TttRole.Deputy => "<color=#55B8FF>YOU ARE THE DEPUTY</color>",
                TttRole.Jackal => "<color=#1CE8B5>YOU ARE THE JACKAL</color>",
                TttRole.Medium => "<color=#8A7CFF>YOU ARE THE MEDIUM</color>",
                _ => string.Empty
            };
        }

        private void DrawToast(float virtualWidth, float virtualHeight)
        {
            if (string.IsNullOrEmpty(_toastMessage) || Time.unscaledTime > _toastUntilTime)
            {
                return;
            }

            float remaining = _toastUntilTime - Time.unscaledTime;
            float alpha = remaining < 0.5f ? Mathf.Clamp01(remaining / 0.5f) : 1f;
            Color prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);

            float w = Mathf.Min(520f, virtualWidth - 40f);
            const float h = 34f;
            Rect rect = new Rect((virtualWidth - w) * 0.5f, virtualHeight * 0.14f, w, h);
            DrawDropShadowedBannerText(rect, _toastMessage, _toastStyle, _toastShadowStyle);
            GUI.color = prev;
        }

        private void DrawCrosshairHitmarker(float virtualWidth, float virtualHeight)
        {
            if (_whiteTex == null || Time.unscaledTime > _hitmarkerUntilTime)
            {
                return;
            }

            float cx = virtualWidth * 0.5f;
            float cy = virtualHeight * 0.5f;
            float len = _hitmarkerHeadshot ? 11f : 8f;
            float gap = 5f;
            float thickness = _hitmarkerHeadshot ? 2.5f : 2f;

            Color prevColor = GUI.color;
            Matrix4x4 scaledMatrix = GUI.matrix;
            Vector3 pivot = new Vector3(cx, cy, 0f);
            Matrix4x4 toPivotOrigin = Matrix4x4.TRS(-pivot, Quaternion.identity, Vector3.one);
            GUI.color = _hitmarkerHeadshot ? new Color(1f, 0.22f, 0.22f, 0.96f) : new Color(1f, 1f, 1f, 0.92f);

            for (int i = 0; i < HitmarkerAngles.Length; i++)
            {
                Matrix4x4 rotateAboutPivot =
                    Matrix4x4.TRS(pivot, Quaternion.Euler(0f, 0f, HitmarkerAngles[i]), Vector3.one) * toPivotOrigin;
                GUI.matrix = scaledMatrix * rotateAboutPivot;
                GUI.DrawTexture(new Rect(cx + gap, cy - thickness * 0.5f, len, thickness), _whiteTex);
            }

            GUI.matrix = scaledMatrix;
            GUI.color = prevColor;
        }

        private void DrawWorldMarkers(float virtualWidth, float virtualHeight, float scale)
        {
            Camera? cam = GameCamera.instance != null && GameCamera.instance.m_camera != null
                ? GameCamera.instance.m_camera
                : Camera.main;
            if (cam == null || _roundState.Phase != RoundPhase.Active)
            {
                return;
            }

            Player? local = Player.m_localPlayer;
            Vector3 localPos = local != null ? local.transform.position : cam.transform.position;

            // 1. Fellow-Traitor [T] markers and active C4 countdowns for living Traitors.
            if (_role == TttRole.Traitor && !_roundState.LocalIsDead)
            {
                List<Player>? allPlayers = Player.GetAllPlayers();
                if (allPlayers != null)
                {
                    for (int i = 0; i < allPlayers.Count; i++)
                    {
                        Player p = allPlayers[i];
                        if (p == null || p == local || p.IsDead())
                        {
                            continue;
                        }

                        if (ReticleHealthBracketPatches.TryResolveSteamId(p, out ulong sid) &&
                            FellowTraitorIds.Contains(sid))
                        {
                            Vector3 worldPos = p.GetHeadPoint() + Vector3.up * 0.45f;
                            if (TryProjectToScreen(cam, worldPos, virtualWidth, virtualHeight, scale, out Vector2 sp))
                            {
                                string label = GetCachedTraitorWorldLabel(p);
                                DrawLabelAt(sp, label, 160f);
                            }
                        }
                    }
                }

                _traitorBotScratch.Clear();
                ReticleHealthBracketPatches.CopyFellowTraitorBotMarkers(_traitorBotScratch);
                for (int i = 0; i < _traitorBotScratch.Count; i++)
                {
                    var botMarker = _traitorBotScratch[i];
                    if (TryProjectToScreen(cam, botMarker.WorldPos, virtualWidth, virtualHeight, scale, out Vector2 sp))
                    {
                        DrawLabelAt(sp, botMarker.Label, 170f);
                    }
                }

                ShopTransactionService.CopyActiveC4Markers(_c4Scratch);
                for (int i = 0; i < _c4Scratch.Count; i++)
                {
                    var marker = _c4Scratch[i];
                    if (TryProjectToScreen(cam, marker.Position + Vector3.up * 0.55f, virtualWidth, virtualHeight, scale, out Vector2 sp))
                    {
                        int sec = Mathf.Clamp(Mathf.RoundToInt(marker.RemainingFuse), 0, 999);
                        DrawLabelAt(sp, GetCachedC4Label(sec), 130f);
                    }
                }
            }

            // 2. Detective 3D directional on-screen DNA diamond & Hugin Ward Stone pings.
            if (_role == TttRole.Detective && !_roundState.LocalIsDead)
            {
                if (_hasDnaPingPos && Time.unscaledTime <= _dnaStatusUntilTime)
                {
                    int distM = Mathf.Clamp(Mathf.RoundToInt(Vector3.Distance(localPos, _dnaPingWorldPos)), 0, 9999);
                    int remSec = Mathf.Clamp(Mathf.RoundToInt(_dnaPingRemainingSec), 0, 999);
                    Vector2 sp = ProjectOrClampEdge(cam, _dnaPingWorldPos + Vector3.up * 1.2f, virtualWidth, virtualHeight, scale);
                    DrawLabelAt(sp, GetCachedDnaMarkerLabel(distM, remSec), 180f);
                }

                if (ActiveWardPings.Count > 0)
                {
                    float now = Time.unscaledTime;
                    Color prev = GUI.color;
                    for (int i = ActiveWardPings.Count - 1; i >= 0; i--)
                    {
                        ActiveWardPing ping = ActiveWardPings[i];
                        float remaining = ping.ExpiresAtUnscaledTime - now;
                        if (remaining <= 0f)
                        {
                            ActiveWardPings.RemoveAt(i);
                            continue;
                        }

                        float alpha = remaining < 1.0f ? Mathf.Clamp01(remaining) : 1f;
                        GUI.color = new Color(1f, 1f, 1f, alpha);
                        int distM = Mathf.Clamp(Mathf.RoundToInt(Vector3.Distance(localPos, ping.Position)), 0, 9999);
                        Vector2 sp = ProjectOrClampEdge(cam, ping.Position + Vector3.up * 1.15f, virtualWidth, virtualHeight, scale);
                        DrawLabelAt(sp, GetCachedWardPingLabel(ping.WardUid, distM, ping.Reason), 320f);
                    }
                    GUI.color = prev;
                }
            }

            // 3. Radar blips fading over configured RadarIntervalSeconds.
            if (RadarBlips.Count > 0)
            {
                float radarInterval = Mathf.Max(1f, TttEffectiveConfig.Current.RadarIntervalSeconds);
                float elapsed = Time.unscaledTime - _radarPingTimestamp;
                if (elapsed >= 0f && elapsed < radarInterval)
                {
                    float alpha = Mathf.Clamp01(1f - (elapsed / radarInterval));
                    Color prev = GUI.color;
                    GUI.color = new Color(1f, 1f, 1f, alpha);

                    for (int i = 0; i < RadarBlips.Count; i++)
                    {
                        RadarBlipInfo b = RadarBlips[i];
                        Vector3 pos = new Vector3(b.X, b.Y + 1.1f, b.Z);
                        if (TryProjectToScreen(cam, pos, virtualWidth, virtualHeight, scale, out Vector2 sp))
                        {
                            int distM = Mathf.Clamp(Mathf.RoundToInt(Vector3.Distance(localPos, pos)), 0, 9999);
                            DrawLabelAt(sp, GetCachedRadarBlipLabel(b.RoleHint, distM), 100f);
                        }
                    }

                    GUI.color = prev;
                }
            }

            // 4. Medium Spirit Echo 3D-projected screen markers for nearby unconfirmed corpses.
            if (_role == TttRole.Medium && !_roundState.LocalIsDead && SpiritEchoes.Count > 0)
            {
                float elapsed = Time.unscaledTime - _spiritEchoReceivedTime;
                if (elapsed >= 0f && elapsed < SpiritEchoDisplaySeconds)
                {
                    float alpha = elapsed > (SpiritEchoDisplaySeconds - 1.5f)
                        ? Mathf.Clamp01((SpiritEchoDisplaySeconds - elapsed) / 1.5f)
                        : 1f;
                    Color prev = GUI.color;
                    GUI.color = new Color(1f, 1f, 1f, alpha);

                    for (int i = 0; i < SpiritEchoes.Count; i++)
                    {
                        SpiritEchoEntry echo = SpiritEchoes[i];
                        Vector3 pos = new Vector3(echo.X, echo.Y + 1.15f, echo.Z);
                        if (TryProjectToScreen(cam, pos, virtualWidth, virtualHeight, scale, out Vector2 sp))
                        {
                            int distM = Mathf.Clamp(Mathf.RoundToInt(Vector3.Distance(localPos, pos)), 0, 9999);
                            DrawLabelAt(sp, GetCachedSpiritEchoLabel(distM, echo.NearbyLivingWitnessCount), 260f);
                        }
                    }

                    GUI.color = prev;
                }
            }
        }

        private static string GetCachedC4Label(int seconds)
        {
            if (_c4LabelCache.TryGetValue(seconds, out string? cached))
            {
                return cached;
            }

            if (_c4LabelCache.Count >= 256)
            {
                _c4LabelCache.Clear();
            }

            string label = $"<color=#FF4444>C4 [{seconds}s]</color>";
            _c4LabelCache[seconds] = label;
            return label;
        }

        private static string GetCachedDnaMarkerLabel(int distMeters, int remainingSeconds)
        {
            if (_lastDnaMarkerDistMeters != distMeters ||
                _lastDnaMarkerRemainingSec != remainingSeconds ||
                string.IsNullOrEmpty(_cachedDnaMarkerLabel))
            {
                _lastDnaMarkerDistMeters = distMeters;
                _lastDnaMarkerRemainingSec = remainingSeconds;
                _cachedDnaMarkerLabel = $"<color=#4CC3FF>◆ DNA {distMeters}m ({remainingSeconds}s)</color>";
            }

            return _cachedDnaMarkerLabel;
        }

        private static string GetCachedRadarBlipLabel(byte roleHint, int distMeters)
        {
            int roleBucket = roleHint == (byte)TttRole.Traitor
                ? 1
                : roleHint == (byte)TttRole.Detective
                    ? 2
                    : roleHint == (byte)TttRole.Jackal
                        ? 3
                        : 0;
            int key = (roleBucket << 16) | distMeters;
            if (_radarBlipLabelCache.TryGetValue(key, out string? cached))
            {
                return cached;
            }

            if (_radarBlipLabelCache.Count >= 512)
            {
                _radarBlipLabelCache.Clear();
            }

            string color = roleBucket switch
            {
                1 => "#FF4444",
                2 => "#3B9EFF",
                3 => "#1CE8B5",
                _ => "#66FF88"
            };
            string label = $"<color={color}>◉ {distMeters}m</color>";
            _radarBlipLabelCache[key] = label;
            return label;
        }

        private static string GetCachedSpiritEchoLabel(int distMeters, int witnessCount)
        {
            int witnessKey = witnessCount < 0 ? -1 : witnessCount;
            long key = ((long)witnessKey << 32) | (uint)distMeters;
            if (_spiritEchoLabelCache.TryGetValue(key, out string? cached))
            {
                return cached;
            }

            if (_spiritEchoLabelCache.Count >= 512)
            {
                _spiritEchoLabelCache.Clear();
            }

            string witnessHint = witnessKey >= 0
                ? $" | {witnessKey} witness{(witnessKey == 1 ? string.Empty : "es")}"
                : string.Empty;
            string label = $"<color=#66F0FF>[SPIRIT ECHO — {distMeters}m{witnessHint}]</color>";
            _spiritEchoLabelCache[key] = label;
            return label;
        }

        private static string GetCachedWardPingLabel(int wardUid, int distMeters, string? reason)
        {
            string safeReason = string.IsNullOrEmpty(reason) ? "Alert" : reason!;
            var key = new WardPingLabelKey(wardUid, distMeters, safeReason);
            if (_wardPingLabelCache.TryGetValue(key, out string? cached))
            {
                return cached;
            }

            if (_wardPingLabelCache.Count >= 256)
            {
                _wardPingLabelCache.Clear();
            }

            string label = $"<color=#4CC3FF>[WARD: {safeReason} — {distMeters}m]</color>";
            _wardPingLabelCache[key] = label;
            return label;
        }

        private bool TryProjectToScreen(
            Camera cam,
            Vector3 worldPos,
            float virtualWidth,
            float virtualHeight,
            float scale,
            out Vector2 screenPos)
        {
            Vector3 vp = cam.WorldToScreenPoint(worldPos);
            if (vp.z <= 0.1f)
            {
                screenPos = Vector2.zero;
                return false;
            }

            screenPos = new Vector2(vp.x / scale, (Screen.height - vp.y) / scale);
            return screenPos.x >= -40f && screenPos.x <= virtualWidth + 40f &&
                   screenPos.y >= -40f && screenPos.y <= virtualHeight + 40f;
        }

        private Vector2 ProjectOrClampEdge(
            Camera cam,
            Vector3 worldPos,
            float virtualWidth,
            float virtualHeight,
            float scale)
        {
            Vector3 vp = cam.WorldToScreenPoint(worldPos);
            float sx = vp.x / scale;
            float sy = (Screen.height - vp.y) / scale;
            if (vp.z < 0f)
            {
                sx = virtualWidth - sx;
                sy = virtualHeight - 40f;
            }

            return new Vector2(
                Mathf.Clamp(sx, 70f, Mathf.Max(70f, virtualWidth - 70f)),
                Mathf.Clamp(sy, 40f, Mathf.Max(40f, virtualHeight - 40f)));
        }

        private void DrawLabelAt(Vector2 screenPos, string text, float width)
        {
            Rect r = new Rect(screenPos.x - width * 0.5f, screenPos.y - 12f, width, 24f);
            GUI.Label(r, text, _markerStyle);
        }

        private static string FormatRoleBadge(bool isDead, TttRole role, TttGameMode mode)
        {
            if (isDead)
            {
                return "<color=#B0B0B0>SPECTATOR</color>";
            }

            if (role == TttRole.Infected)
            {
                return "<color=#55FF66>INFECTED</color>";
            }

            if (role == TttRole.Hunter)
            {
                return "<color=#CC66FF>HUNTER</color>";
            }

            if (mode == TttGameMode.Murder)
            {
                return role switch
                {
                    TttRole.Traitor => "<color=#FF4444>MURDERER</color>",
                    TttRole.Detective => "<color=#3B9EFF>LAWBRINGER</color>",
                    TttRole.Innocent => "<color=#4CFF4C>BYSTANDER</color>",
                    _ => "<color=#FFD24C>PREPARING</color>"
                };
            }

            if ((mode == TttGameMode.Infection || mode == TttGameMode.Hunter) && role == TttRole.Innocent)
            {
                return "<color=#4CFF4C>SURVIVOR</color>";
            }

            if (mode == TttGameMode.Duel && role != TttRole.None)
            {
                return "<color=#FFD700>DUELIST</color>";
            }

            return role switch
            {
                TttRole.Innocent => "<color=#4CFF4C>INNOCENT</color>",
                TttRole.Detective => "<color=#3B9EFF>DETECTIVE</color>",
                TttRole.Traitor => "<color=#FF3333>TRAITOR</color>",
                TttRole.Jester => "<color=#FF66CC>JESTER</color>",
                TttRole.Glitch => "<color=#FFA64D>GLITCH</color>",
                TttRole.Phantom => "<color=#9B7BFF>PHANTOM</color>",
                TttRole.Swapper => "<color=#E066FF>SWAPPER</color>",
                TttRole.Deputy => "<color=#55B8FF>DEPUTY</color>",
                TttRole.Jackal => "<color=#1CE8B5>JACKAL</color>",
                TttRole.Medium => "<color=#8A7CFF>MEDIUM</color>",
                _ => "<color=#FFD24C>PREPARING</color>"
            };
        }

        internal static string FormatGameModeName(TttGameMode mode)
        {
            return mode switch
            {
                TttGameMode.Murder => "MURDER",
                TttGameMode.Infection => "DRAUGR OUTBREAK",
                TttGameMode.Hunter => "NIFLHEIM HUNTER",
                TttGameMode.Duel => "VALHALLA DUEL",
                TttGameMode.JackalHunt => "JACKAL HUNT",
                _ => "CLASSIC TTT"
            };
        }

        internal static string FormatMutatorName(RoundMutator mutator)
        {
            return mutator switch
            {
                RoundMutator.GoldenCrossbowsOnly => "GOLDEN CROSSBOWS",
                RoundMutator.LowGravityValkyrieLeap => "VALKYRIE LEAP",
                RoundMutator.NiflheimDenseMist => "DENSE MIST",
                RoundMutator.DoubleTraitorsParanoia => "DOUBLE TRAITORS",
                RoundMutator.SpeedHaste => "SPEED HASTE",
                RoundMutator.AshlandsCinderStorm => "CINDER STORM",
                RoundMutator.ForsakenEikthyrRush => "EIKTHYR RUSH",
                RoundMutator.DraugrValkyriePact => "VALKYRIE PACT",
                _ => string.Empty
            };
        }

        internal static string FormatMutatorsLabel(RoundMutator mutators)
        {
            if (mutators == RoundMutator.None)
            {
                return string.Empty;
            }

            var parts = new List<string>(8);
            if ((mutators & RoundMutator.GoldenCrossbowsOnly) != 0) parts.Add(FormatMutatorName(RoundMutator.GoldenCrossbowsOnly));
            if ((mutators & RoundMutator.LowGravityValkyrieLeap) != 0) parts.Add(FormatMutatorName(RoundMutator.LowGravityValkyrieLeap));
            if ((mutators & RoundMutator.NiflheimDenseMist) != 0) parts.Add(FormatMutatorName(RoundMutator.NiflheimDenseMist));
            if ((mutators & RoundMutator.DoubleTraitorsParanoia) != 0) parts.Add(FormatMutatorName(RoundMutator.DoubleTraitorsParanoia));
            if ((mutators & RoundMutator.SpeedHaste) != 0) parts.Add(FormatMutatorName(RoundMutator.SpeedHaste));
            if ((mutators & RoundMutator.AshlandsCinderStorm) != 0) parts.Add(FormatMutatorName(RoundMutator.AshlandsCinderStorm));
            if ((mutators & RoundMutator.ForsakenEikthyrRush) != 0) parts.Add(FormatMutatorName(RoundMutator.ForsakenEikthyrRush));
            if ((mutators & RoundMutator.DraugrValkyriePact) != 0) parts.Add(FormatMutatorName(RoundMutator.DraugrValkyriePact));
            return string.Join(" + ", parts);
        }

        internal static string BuildModeMutatorPresetPill(TttGameMode mode, RoundMutator mutators, string? presetLabel)
        {
            string modeStr = FormatGameModeName(mode);
            string mutStr = FormatMutatorsLabel(mutators);
            string cleanPreset = string.IsNullOrWhiteSpace(presetLabel)
                ? "CLASSIC"
                : TttTextSanitizer.SanitizeRichText(presetLabel, 24).ToUpperInvariant();

            if (!string.IsNullOrEmpty(mutStr))
            {
                return $"<color=#7CC8FF>{modeStr}</color> | <color=#FF9955>{mutStr}</color> | <color=#FFD24C>{cleanPreset}</color>";
            }

            return $"<color=#7CC8FF>{modeStr}</color> | <color=#FFD24C>{cleanPreset}</color>";
        }

        private static string FormatVoiceStatusColored(string rawStatus)
        {
            string clean = string.IsNullOrWhiteSpace(rawStatus)
                ? "IDLE"
                : TttTextSanitizer.SanitizeRichText(rawStatus, 36);
            string upper = clean.ToUpperInvariant();
            int udpPort = TttConfig.Instance?.VoiceUdpPort.Value ?? 2458;

            if (upper.Contains("BLOCKED") || upper.Contains("UNREACHABLE") || upper.Contains("FAILED") || upper.Contains("ERROR") || upper.Contains("OFFLINE"))
            {
                string label = upper.Contains("BLOCKED") ? clean : $"UDP {udpPort} BLOCKED";
                return $"<color=#FF5544><b>{label}</b></color>";
            }

            if (upper.Contains("NO MIC"))
            {
                return "<color=#FFA64D><b>NO MIC</b></color>";
            }

            if (upper.Contains("HANDSHAK") || upper.Contains("CONNECTING"))
            {
                return "<color=#FFD24C><b>HANDSHAKING...</b></color>";
            }

            if (upper.Contains("WARN") || upper.Contains("MUTED"))
            {
                return $"<color=#FFA64D><b>{clean}</b></color>";
            }

            if (upper.Contains("HIVE") || upper.Contains("RADIO") || upper.Contains("SPEC"))
            {
                return $"<color=#4CE0FF><b>{clean}</b></color>";
            }

            if (upper.Contains("CONNECTED") || upper.Equals("READY", StringComparison.Ordinal))
            {
                return "<color=#55FF66><b>CONNECTED (UDP)</b></color>";
            }

            if (upper.Contains("PROX") || upper.Contains("TALK") || upper.Contains("ALL"))
            {
                return $"<color=#55FF66><b>{clean}</b></color>";
            }

            return $"<color=#CCCCCC><b>{clean}</b></color>";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string GetCachedTraitorWorldLabel(Player p)
        {
            _worldNameCacheInitialized = true;
            ZDOID id = p.GetZDOID();
            if (!id.IsNone() && WorldNameCache.ById.TryGetValue(id, out string? cached))
            {
                return cached;
            }

            string safeName = TttTextSanitizer.SanitizeRichText(p.GetPlayerName(), 24);
            string label = $"<color=#FF3333>[T]</color> {safeName}";
            if (!id.IsNone())
            {
                if (WorldNameCache.ById.Count > 64)
                {
                    WorldNameCache.ById.Clear();
                }

                WorldNameCache.ById[id] = label;
            }

            return label;
        }

        private static string FormatPhaseTimer(RoundStatePacket state, int waitPlayerCount, int minPlayers)
        {
            if (state.Phase == RoundPhase.Active && state.IsHaste && state.RemainingSeconds <= 0.01f)
            {
                return "<color=#FF4C4C>OVERTIME</color>";
            }

            if (state.Phase == RoundPhase.Wait)
            {
                return $"WAITING ({waitPlayerCount}/{Mathf.Max(1, minPlayers)})";
            }

            int total = Mathf.Max(0, Mathf.CeilToInt(state.RemainingSeconds));
            int mins = total / 60;
            int secs = total % 60;
            string clock = $"{mins:00}:{secs:00}";

            return state.Phase switch
            {
                RoundPhase.Prep => $"PREP {clock}",
                RoundPhase.Active => state.IsHaste ? $"HASTE {clock}" : clock,
                RoundPhase.Post => $"POST {clock}",
                _ => clock
            };
        }
    }
}
