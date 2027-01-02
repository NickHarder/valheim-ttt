using System;
using System.Collections.Generic;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimTTT.Arena;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Death;
using ValheimTTT.Network;

namespace ValheimTTT.UI
{
    /// <summary>
    /// Zero-allocation 4 Hz 128x128 tactical minimap radar swapped onto
    /// <see cref="Minimap.m_mapImageSmall"/> during active TTT rounds.
    /// Enforces strict role privacy: Innocents NEVER see Traitor/Jackal identities,
    /// unconfirmed corpses, or unconfirmed living enemy positions.
    /// </summary>
    public static class TttTacticalRadar
    {
        public const int RadarTextureSize = 128;
        public const float DefaultRadarHalfSpanMeters = 60f;

        private const float UpdateIntervalSec = 0.25f; // 4 Hz
        private const float RadarCenterCoord = 63.5f;
        private const float RadarUsableRadiusPx = 58f;
        private const float RadarOuterRadiusSq = 62.5f * 62.5f;
        private const int MaxTesters = 8;
        private const int MaxHearths = 16;
        private const int MaxWardPings = 16;
        private const int MaxCalloutPings = 16;
        private const float WardPingDurationSec = 6.0f;
        private const float CalloutPingDurationSec = 4.0f;

        public static readonly Color32 OuterCornerMaskColor = new Color32(14, 10, 7, 252);
        // Dark charred-oak tactical radar legend strip palette (matches Valheim dark-oak UI & minimap bezel)
        public static readonly Color RadarLegendBackgroundColor = new Color(0.11f, 0.085f, 0.06f, 0.90f);
        public static readonly Color RadarLegendBorderColor = new Color(200f / 255f, 155f / 255f, 76f / 255f, 0.95f); // #C89B4C warm bronze
        public static readonly Color RadarLegendTextColor = new Color(0.98f, 0.95f, 0.88f, 1f); // crisp warm ivory
        public static readonly Color RadarLegendTextShadowColor = new Color(0.02f, 0.015f, 0.01f, 0.96f);
        public const int RadarLegendPrimaryFontSize = 11;
        public const int RadarLegendCompactFontSize = 10;
        private static readonly Color32 BezelColor = new Color32(166, 124, 55, 255);
        private static readonly Color32 BackgroundColor = new Color32(14, 20, 28, 228);
        private static readonly Color32 RangeRingColor = new Color32(30, 44, 58, 228);
        private static readonly Color32 CrosshairColor = new Color32(24, 34, 46, 228);
        private static readonly Color32 NorthTickColor = new Color32(236, 212, 134, 255);
        private static readonly Color32 ArenaFootprintFloorColor = new Color32(42, 58, 76, 234);
        private static readonly Color32 ArenaFootprintWallColor = new Color32(88, 122, 156, 238);
        private static readonly Color32 DarkOutlineColor = new Color32(12, 14, 18, 242);
        private static readonly Color32 LocalPlayerWhiteColor = new Color32(255, 255, 255, 255);
        private static readonly Color32 TesterCyanColor = new Color32(72, 226, 255, 255);
        private static readonly Color32 HearthAmberColor = new Color32(255, 168, 46, 255);
        private static readonly Color32 HearthCoreColor = new Color32(255, 232, 142, 255);
        private static readonly Color32 ConfirmedCorpseSilverColor = new Color32(182, 192, 204, 255);
        private static readonly Color32 WardPingCyanColor = new Color32(76, 195, 255, 250);
        private static readonly Color32 DnaPingBlueColor = new Color32(66, 158, 255, 255);
        private static readonly Color32 TraitorRedColor = new Color32(255, 64, 58, 255);
        private static readonly Color32 TraitorC4CrimsonColor = new Color32(255, 36, 92, 255);
        private static readonly Color32 PublicCalloutBlueColor = new Color32(102, 210, 255, 240);
        private static readonly Color32 RadarBlipGoldColor = new Color32(255, 214, 72, 250);
        private static readonly Color32 RadarBlipJackalColor = new Color32(28, 232, 181, 250);

        private struct TimedPing
        {
            public bool Active;
            public bool IsTeamRadio;
            public Vector3 WorldPos;
            public float StartTime;
            public float Duration;
            public float ExpireTime;
        }

        private static readonly Color32[] PixelBuffer = new Color32[RadarTextureSize * RadarTextureSize];
        private static readonly Color32[] BackgroundTemplate = BuildBackgroundTemplate();
        private static readonly Color32[] ArenaBackgroundCache = new Color32[RadarTextureSize * RadarTextureSize];
        private static readonly Vector3[] CachedTesterPositions = new Vector3[MaxTesters];
        private static readonly Vector3[] CachedHearthPositions = new Vector3[MaxHearths];
        private static readonly TimedPing[] ActiveWardPings = new TimedPing[MaxWardPings];
        private static readonly TimedPing[] ActiveCalloutPings = new TimedPing[MaxCalloutPings];
        private static readonly HashSet<ulong> FellowTraitorIds = new HashSet<ulong>();
        private static readonly List<RadarBlipInfo> AuthorizedRadarBlips = new List<RadarBlipInfo>(32);
        private static readonly List<(Vector3 WorldPos, string Label)> TraitorBotScratch =
            new List<(Vector3 WorldPos, string Label)>(16);
        private static readonly List<(Vector3 Position, float RemainingFuse)> C4Scratch =
            new List<(Vector3 Position, float RemainingFuse)>(8);

        private static Texture2D? _radarTex;
        private static Texture? _originalSmallMapTex;
        private static Material? _originalSmallMapMat;
        private static Rect _originalSmallMapUvRect;
        private static bool _hasOriginalSmallMapUvRect;
        private static bool _savedBiomeNameSmallActive;
        private static bool _hasSavedBiomeNameSmallState;
        private static bool _savedPinRootSmallActive;
        private static bool _hasSavedPinRootSmallState;
        private static bool _savedPinNameRootSmallActive;
        private static bool _hasSavedPinNameRootSmallState;
        private static bool _isSwapped;
        private static bool _eventsWired;
        private static float _accumSec;

        private static ArenaDefinition? _cachedArenaDef;
        private static Vector3 _cachedArenaCenter;
        private static float _cachedHalfSpanMeters = DefaultRadarHalfSpanMeters;
        private static bool _hasArenaBackgroundCache;
        private static int _cachedTesterCount;
        private static int _cachedHearthCount;

        private static int _nextWardPingSlot;
        private static int _nextCalloutPingSlot;
        private static bool _hasDnaPing;
        private static Vector3 _dnaPingWorldPos;
        private static float _dnaPingExpireTime;
        private static float _radarBlipsTimestamp = -1000f;

        public static bool IsRadarActive => _isSwapped;

        internal static Color32 SampleBackgroundTemplatePixel(int x, int y)
        {
            int cx = ClampPixel(x);
            int cy = ClampPixel(y);
            return BackgroundTemplate[cy * RadarTextureSize + cx];
        }

        /// <summary>
        /// Strict role-privacy gate for plotting fellow Traitor positions or Traitor-team pings.
        /// Innocents, Detectives, and Jackals NEVER see Traitor team intel.
        /// </summary>
        public static bool CanViewTraitorTeamIntel(TttRole viewerRole, bool viewerIsDead)
        {
            return !viewerIsDead && viewerRole == TttRole.Traitor;
        }

        /// <summary>
        /// Strict role-privacy gate for Detective Ward Stone and DNA Scanner pings.
        /// </summary>
        public static bool CanViewDetectiveIntel(TttRole viewerRole, bool viewerIsDead)
        {
            return !viewerIsDead && viewerRole == TttRole.Detective;
        }

        /// <summary>
        /// Strict role-privacy gate for server-unicast TTT_Radar equipment blips.
        /// </summary>
        public static bool CanViewShopRadarBlips(TttRole viewerRole, bool viewerIsDead)
        {
            return !viewerIsDead &&
                   (viewerRole == TttRole.Traitor ||
                    viewerRole == TttRole.Detective ||
                    viewerRole == TttRole.Jackal);
        }

        /// <summary>
        /// Pure north-up projection from world (X, Z) to clamped 128x128 pixel coordinates [0..127].
        /// </summary>
        public static void WorldToPixel(
            Vector3 worldPos,
            Vector3 centerPos,
            float halfSpanMeters,
            out int px,
            out int py)
        {
            float safeSpan = halfSpanMeters > 1f ? halfSpanMeters : DefaultRadarHalfSpanMeters;
            float normX = (worldPos.x - centerPos.x) / safeSpan;
            float normZ = (worldPos.z - centerPos.z) / safeSpan;

            float rawX = RadarCenterCoord + normX * RadarUsableRadiusPx;
            float rawY = RadarCenterCoord + normZ * RadarUsableRadiusPx;

            px = ClampPixel(Mathf.RoundToInt(rawX));
            py = ClampPixel(Mathf.RoundToInt(rawY));
        }

        public static void UpdateRadar(float dt)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            EnsureEventsWired();

            RoundPhase phase = TttHudOverlay.CurrentRoundState.Phase;
            bool roundActive = phase == RoundPhase.Prep || phase == RoundPhase.Active;

            bool shouldRun =
                TttSessionGate.IsActiveSession &&
                TttBalanceConfig.Current.TacticalRadarEnabled &&
                roundActive &&
                Player.m_localPlayer != null &&
                Minimap.instance != null &&
                Minimap.instance.m_mapImageSmall != null;

            if (!shouldRun)
            {
                if (_isSwapped)
                {
                    RestoreOriginalMap();
                }

                return;
            }

            EnsureRadarTextureAndSwap(Minimap.instance!.m_mapImageSmall!);

            _accumSec += dt > 0f ? dt : 0f;
            if (_accumSec < UpdateIntervalSec)
            {
                return;
            }

            _accumSec %= UpdateIntervalSec;
            RenderRadarFrame(Player.m_localPlayer!);
        }

        public static void RestoreOriginalMap()
        {
            _accumSec = 0f;

            if (!_isSwapped)
            {
                return;
            }

            if (!GUIManager.IsHeadless() &&
                Minimap.instance != null &&
                Minimap.instance.m_mapImageSmall != null &&
                Minimap.instance.m_mapImageSmall.texture == _radarTex)
            {
                if (_originalSmallMapTex != null)
                {
                    Minimap.instance.m_mapImageSmall.texture = _originalSmallMapTex;
                }

                Minimap.instance.m_mapImageSmall.material = _originalSmallMapMat;
                if (_hasOriginalSmallMapUvRect)
                {
                    Minimap.instance.m_mapImageSmall.uvRect = _originalSmallMapUvRect;
                }
            }

            if (!GUIManager.IsHeadless() && Minimap.instance != null)
            {
                if (Minimap.instance.m_biomeNameSmall != null && _hasSavedBiomeNameSmallState)
                {
                    Minimap.instance.m_biomeNameSmall.gameObject.SetActive(_savedBiomeNameSmallActive);
                    Minimap.instance.m_biomeNameSmall.enabled = true;
                }

                if (Minimap.instance.m_pinRootSmall != null && _hasSavedPinRootSmallState)
                {
                    Minimap.instance.m_pinRootSmall.gameObject.SetActive(_savedPinRootSmallActive);
                }

                if (Minimap.instance.m_pinNameRootSmall != null && _hasSavedPinNameRootSmallState)
                {
                    Minimap.instance.m_pinNameRootSmall.gameObject.SetActive(_savedPinNameRootSmallActive);
                }
            }

            _isSwapped = false;
            _originalSmallMapTex = null;
            _originalSmallMapMat = null;
            _originalSmallMapUvRect = default;
            _hasOriginalSmallMapUvRect = false;
            _hasSavedBiomeNameSmallState = false;
            _savedBiomeNameSmallActive = false;
            _hasSavedPinRootSmallState = false;
            _savedPinRootSmallActive = false;
            _hasSavedPinNameRootSmallState = false;
            _savedPinNameRootSmallActive = false;
        }

        public static void Dispose()
        {
            if (_eventsWired)
            {
                UnicastRpcBus.OnRoleAssigned -= HandleRoleAssigned;
                UnicastRpcBus.OnRoundStateReceived -= HandleRoundStateReceived;
                UnicastRpcBus.OnWardPingReceived -= HandleWardPingReceived;
                UnicastRpcBus.OnDnaPingReceived -= HandleDnaPingReceived;
                UnicastRpcBus.OnRadarPingReceived -= HandleRadarPingReceived;
                UnicastRpcBus.OnQuickCalloutReceived -= HandleQuickCalloutReceived;
                _eventsWired = false;
            }

            RestoreOriginalMap();
            ClearRoundIntel();
            InvalidateArenaCache();

            if (!GUIManager.IsHeadless() && _radarTex != null)
            {
                UnityEngine.Object.Destroy(_radarTex);
                _radarTex = null;
            }
        }

        private static void EnsureEventsWired()
        {
            if (_eventsWired)
            {
                return;
            }

            _eventsWired = true;
            UnicastRpcBus.OnRoleAssigned -= HandleRoleAssigned;
            UnicastRpcBus.OnRoleAssigned += HandleRoleAssigned;
            UnicastRpcBus.OnRoundStateReceived -= HandleRoundStateReceived;
            UnicastRpcBus.OnRoundStateReceived += HandleRoundStateReceived;
            UnicastRpcBus.OnWardPingReceived -= HandleWardPingReceived;
            UnicastRpcBus.OnWardPingReceived += HandleWardPingReceived;
            UnicastRpcBus.OnDnaPingReceived -= HandleDnaPingReceived;
            UnicastRpcBus.OnDnaPingReceived += HandleDnaPingReceived;
            UnicastRpcBus.OnRadarPingReceived -= HandleRadarPingReceived;
            UnicastRpcBus.OnRadarPingReceived += HandleRadarPingReceived;
            UnicastRpcBus.OnQuickCalloutReceived -= HandleQuickCalloutReceived;
            UnicastRpcBus.OnQuickCalloutReceived += HandleQuickCalloutReceived;
        }

        private static void HandleRoleAssigned(RoleAssignmentPacket pkt)
        {
            FellowTraitorIds.Clear();
            AuthorizedRadarBlips.Clear();
            _hasDnaPing = false;

            if (pkt == null || pkt.Role != TttRole.Traitor || pkt.FellowTraitorSteamIds == null)
            {
                return;
            }

            for (int i = 0; i < pkt.FellowTraitorSteamIds.Length; i++)
            {
                ulong sid = pkt.FellowTraitorSteamIds[i];
                if (sid != 0UL)
                {
                    FellowTraitorIds.Add(sid);
                }
            }
        }

        private static void HandleRoundStateReceived(RoundStatePacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            if (pkt.Phase == RoundPhase.Wait || pkt.Phase == RoundPhase.Prep || pkt.Phase == RoundPhase.Post)
            {
                ClearRoundIntel();
            }
        }

        private static void HandleWardPingReceived(WardPingPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            Vector3 pos = new Vector3(pkt.X, pkt.Y, pkt.Z);
            if (!IsValidWorldPos(pos))
            {
                return;
            }

            float now = Time.unscaledTime;
            int slot = _nextWardPingSlot % MaxWardPings;
            _nextWardPingSlot = (slot + 1) % MaxWardPings;
            ActiveWardPings[slot] = new TimedPing
            {
                Active = true,
                IsTeamRadio = false,
                WorldPos = pos,
                StartTime = now,
                Duration = WardPingDurationSec,
                ExpireTime = now + WardPingDurationSec
            };
        }

        private static void HandleDnaPingReceived(float x, float y, float z, float remainingSec, bool expired)
        {
            if (expired || remainingSec <= 0.01f)
            {
                _hasDnaPing = false;
                return;
            }

            Vector3 pos = new Vector3(x, y, z);
            if (!IsValidWorldPos(pos))
            {
                _hasDnaPing = false;
                return;
            }

            _hasDnaPing = true;
            _dnaPingWorldPos = pos;
            _dnaPingExpireTime = Time.unscaledTime + Mathf.Clamp(remainingSec, 0.5f, 45f);
        }

        private static void HandleRadarPingReceived(IReadOnlyList<RadarBlipInfo> blips)
        {
            AuthorizedRadarBlips.Clear();
            if (blips == null || blips.Count == 0)
            {
                return;
            }

            int count = Math.Min(blips.Count, 32);
            for (int i = 0; i < count; i++)
            {
                RadarBlipInfo? b = blips[i];
                if (b != null)
                {
                    AuthorizedRadarBlips.Add(b);
                }
            }

            _radarBlipsTimestamp = Time.unscaledTime;
        }

        private static void HandleQuickCalloutReceived(QuickCalloutPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            // Defense-in-depth: never store team radio pings for non-adversaries.
            if (pkt.IsTeamRadio && !TttHudOverlay.LocalRole.IsAdversaryRadioRole())
            {
                return;
            }

            Vector3 pos = new Vector3(pkt.PosX, pkt.PosY, pkt.PosZ);
            if (!IsValidWorldPos(pos))
            {
                return;
            }

            float now = Time.unscaledTime;
            int slot = _nextCalloutPingSlot % MaxCalloutPings;
            _nextCalloutPingSlot = (slot + 1) % MaxCalloutPings;
            ActiveCalloutPings[slot] = new TimedPing
            {
                Active = true,
                IsTeamRadio = pkt.IsTeamRadio,
                WorldPos = pos,
                StartTime = now,
                Duration = CalloutPingDurationSec,
                ExpireTime = now + CalloutPingDurationSec
            };
        }

        private static void ClearRoundIntel()
        {
            FellowTraitorIds.Clear();
            AuthorizedRadarBlips.Clear();
            TraitorBotScratch.Clear();
            C4Scratch.Clear();
            _hasDnaPing = false;
            _dnaPingWorldPos = Vector3.zero;
            _dnaPingExpireTime = 0f;
            _radarBlipsTimestamp = -1000f;
            _nextWardPingSlot = 0;
            _nextCalloutPingSlot = 0;

            for (int i = 0; i < MaxWardPings; i++)
            {
                ActiveWardPings[i].Active = false;
                ActiveWardPings[i].ExpireTime = 0f;
            }

            for (int i = 0; i < MaxCalloutPings; i++)
            {
                ActiveCalloutPings[i].Active = false;
                ActiveCalloutPings[i].ExpireTime = 0f;
            }
        }

        private static void InvalidateArenaCache()
        {
            _cachedArenaDef = null;
            _cachedArenaCenter = Vector3.zero;
            _cachedHalfSpanMeters = DefaultRadarHalfSpanMeters;
            _hasArenaBackgroundCache = false;
            _cachedTesterCount = 0;
            _cachedHearthCount = 0;
        }

        private static void EnsureRadarTextureAndSwap(RawImage smallMapImage)
        {
            if (_radarTex == null)
            {
                _radarTex = new Texture2D(RadarTextureSize, RadarTextureSize, TextureFormat.RGBA32, false)
                {
                    name = "ValheimTTT_TacticalRadarTex",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp
                };
            }

            if (!_isSwapped)
            {
                if (smallMapImage.texture != _radarTex)
                {
                    _originalSmallMapTex = smallMapImage.texture;
                }

                _originalSmallMapMat = smallMapImage.material;
                _originalSmallMapUvRect = smallMapImage.uvRect;
                _hasOriginalSmallMapUvRect = true;

                smallMapImage.texture = _radarTex;
                smallMapImage.material = null;
                smallMapImage.uvRect = new Rect(0f, 0f, 1f, 1f);
                _isSwapped = true;
                _accumSec = UpdateIntervalSec;
                SuppressSmallBiomeText(Minimap.instance);
            }
            else
            {
                if (smallMapImage.texture != _radarTex)
                {
                    if (smallMapImage.texture != null)
                    {
                        _originalSmallMapTex = smallMapImage.texture;
                    }

                    smallMapImage.texture = _radarTex;
                }

                smallMapImage.material = null;
                smallMapImage.uvRect = new Rect(0f, 0f, 1f, 1f);
                SuppressSmallBiomeText(Minimap.instance);
            }
        }

        private static void SuppressSmallBiomeText(Minimap? minimap)
        {
            if (minimap == null)
            {
                return;
            }

            if (minimap.m_biomeNameSmall != null)
            {
                GameObject biomeGo = minimap.m_biomeNameSmall.gameObject;
                if (!_hasSavedBiomeNameSmallState)
                {
                    _savedBiomeNameSmallActive = biomeGo.activeSelf;
                    _hasSavedBiomeNameSmallState = true;
                }

                if (biomeGo.activeSelf)
                {
                    biomeGo.SetActive(false);
                }

                if (minimap.m_biomeNameSmall.enabled)
                {
                    minimap.m_biomeNameSmall.enabled = false;
                }
            }

            if (minimap.m_pinRootSmall != null)
            {
                GameObject pinRootGo = minimap.m_pinRootSmall.gameObject;
                if (!_hasSavedPinRootSmallState)
                {
                    _savedPinRootSmallActive = pinRootGo.activeSelf;
                    _hasSavedPinRootSmallState = true;
                }

                if (pinRootGo.activeSelf)
                {
                    pinRootGo.SetActive(false);
                }
            }

            if (minimap.m_pinNameRootSmall != null)
            {
                GameObject pinNameRootGo = minimap.m_pinNameRootSmall.gameObject;
                if (!_hasSavedPinNameRootSmallState)
                {
                    _savedPinNameRootSmallActive = pinNameRootGo.activeSelf;
                    _hasSavedPinNameRootSmallState = true;
                }

                if (pinNameRootGo.activeSelf)
                {
                    pinNameRootGo.SetActive(false);
                }
            }
        }

        [HarmonyPatch(typeof(Minimap), nameof(Minimap.CenterMap))]
        private static class MinimapCenterMapPatch
        {
            [HarmonyPostfix]
            private static void Postfix(Minimap __instance)
            {
                if (_isSwapped &&
                    __instance != null &&
                    __instance.m_mapImageSmall != null &&
                    __instance.m_mapImageSmall.texture == _radarTex)
                {
                    __instance.m_mapImageSmall.material = null;
                    __instance.m_mapImageSmall.uvRect = new Rect(0f, 0f, 1f, 1f);
                    SuppressSmallBiomeText(__instance);
                }
            }
        }

        [HarmonyPatch(typeof(Minimap), nameof(Minimap.UpdateBiome), new[] { typeof(Player) })]
        private static class MinimapUpdateBiomePatch
        {
            [HarmonyPostfix]
            private static void Postfix(Minimap __instance)
            {
                if (_isSwapped && __instance != null)
                {
                    SuppressSmallBiomeText(__instance);
                }
            }
        }

        private static void EnsureArenaCacheUpdated(Vector3 fallbackPos)
        {
            SkyArenaManager arenaMgr = SkyArenaManager.Instance;
            ArenaDefinition? activeDef = arenaMgr.ActiveArena;
            Vector3 centerPos;
            if (arenaMgr.IsArenaLoaded)
            {
                (float cx, float cy, float cz) = arenaMgr.GetArenaCenter();
                centerPos = new Vector3(cx, cy, cz);
            }
            else
            {
                centerPos = fallbackPos;
            }

            if (_hasArenaBackgroundCache &&
                ReferenceEquals(_cachedArenaDef, activeDef) &&
                (_cachedArenaCenter - centerPos).sqrMagnitude < 0.25f)
            {
                return;
            }

            _cachedArenaDef = activeDef;
            _cachedArenaCenter = centerPos;
            _cachedTesterCount = 0;
            _cachedHearthCount = 0;

            Array.Copy(BackgroundTemplate, ArenaBackgroundCache, ArenaBackgroundCache.Length);

            if (activeDef == null)
            {
                _cachedHalfSpanMeters = DefaultRadarHalfSpanMeters;
                _hasArenaBackgroundCache = true;
                return;
            }

            // Compute arena horizontal half-span from pieces & testers so the full arena fits comfortably inside the radar.
            float maxAbsCoord = 28f;
            List<BlueprintPieceDef> pieces = activeDef.Pieces;
            for (int i = 0; i < pieces.Count; i++)
            {
                BlueprintPieceDef piece = pieces[i];
                float absX = Math.Abs(piece.PosX);
                float absZ = Math.Abs(piece.PosZ);
                if (absX > maxAbsCoord) maxAbsCoord = absX;
                if (absZ > maxAbsCoord) maxAbsCoord = absZ;
            }

            List<TesterEntityDef> testers = activeDef.Testers;
            for (int i = 0; i < testers.Count; i++)
            {
                TesterEntityDef t = testers[i];
                float absX = Math.Abs(t.X);
                float absZ = Math.Abs(t.Z);
                if (absX > maxAbsCoord) maxAbsCoord = absX;
                if (absZ > maxAbsCoord) maxAbsCoord = absZ;
            }

            _cachedHalfSpanMeters = Mathf.Clamp(maxAbsCoord * 1.22f, 34f, 84f);

            // Pre-bake arena footprint (floors first, walls second) into ArenaBackgroundCache (zero per-frame cost!).
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < pieces.Count; i++)
                {
                    BlueprintPieceDef piece = pieces[i];
                    string prefab = piece.Prefab ?? string.Empty;
                    if (prefab.Length == 0)
                    {
                        continue;
                    }

                    bool isFloor = IsFloorPrefab(prefab);
                    bool isWall = !isFloor && IsWallPrefab(prefab);

                    if (pass == 0)
                    {
                        if (IsHearthOrFirePrefab(prefab) && _cachedHearthCount < MaxHearths)
                        {
                            Vector3 hearthWorld = new Vector3(
                                centerPos.x + piece.PosX,
                                centerPos.y + piece.PosY,
                                centerPos.z + piece.PosZ);
                            if (!ContainsNearby(CachedHearthPositions, _cachedHearthCount, hearthWorld, 2.5f))
                            {
                                CachedHearthPositions[_cachedHearthCount++] = hearthWorld;
                            }
                        }

                        if (!isFloor)
                        {
                            continue;
                        }

                        WorldToPixel(
                            new Vector3(centerPos.x + piece.PosX, centerPos.y, centerPos.z + piece.PosZ),
                            centerPos,
                            _cachedHalfSpanMeters,
                            out int fx,
                            out int fy);
                        DrawSquareIntoBuffer(ArenaBackgroundCache, fx, fy, 2, ArenaFootprintFloorColor);
                    }
                    else if (isWall)
                    {
                        WorldToPixel(
                            new Vector3(centerPos.x + piece.PosX, centerPos.y, centerPos.z + piece.PosZ),
                            centerPos,
                            _cachedHalfSpanMeters,
                            out int wx,
                            out int wy);
                        DrawSquareIntoBuffer(ArenaBackgroundCache, wx, wy, 1, ArenaFootprintWallColor);
                    }
                }
            }

            // Cache Dvergr Tester world positions.
            int testerCount = Math.Min(testers.Count, MaxTesters);
            for (int i = 0; i < testerCount; i++)
            {
                TesterEntityDef t = testers[i];
                CachedTesterPositions[_cachedTesterCount++] = new Vector3(
                    centerPos.x + t.X,
                    centerPos.y + t.Y,
                    centerPos.z + t.Z);
            }

            _hasArenaBackgroundCache = true;
        }

        private static void RenderRadarFrame(Player localPlayer)
        {
            if (_radarTex == null || localPlayer == null)
            {
                return;
            }

            Vector3 localPos = localPlayer.transform.position;
            EnsureArenaCacheUpdated(localPos);

            Array.Copy(ArenaBackgroundCache, PixelBuffer, PixelBuffer.Length);

            Vector3 centerPos = _cachedArenaCenter;
            float halfSpan = _cachedHalfSpanMeters;
            TttRole localRole = TttHudOverlay.LocalRole;
            bool localIsDead = TttHudOverlay.CurrentRoundState.LocalIsDead ||
                               SilentDeathPatches.IsLocalPlayerSpectating ||
                               localPlayer.IsDead();
            float now = Time.unscaledTime;

            // 1. Public Landmark: Lit Hearths (warm amber flame pips)
            for (int i = 0; i < _cachedHearthCount; i++)
            {
                WorldToPixel(CachedHearthPositions[i], centerPos, halfSpan, out int hx, out int hy);
                DrawDisc(hx, hy, 3, DarkOutlineColor);
                DrawDisc(hx, hy, 2, HearthAmberColor);
                SetPixelMasked(hx, hy, HearthCoreColor);
            }

            // 2. Public Landmark: Dvergr Tester(s) (cyan diamond)
            for (int i = 0; i < _cachedTesterCount; i++)
            {
                WorldToPixel(CachedTesterPositions[i], centerPos, halfSpan, out int tx, out int ty);
                DrawDisc(tx, ty, 4, DarkOutlineColor);
                DrawDiamond(tx, ty, 3, TesterCyanColor);
            }

            // 3. Public Confirmed Corpses ONLY (NEVER unconfirmed corpses!)
            List<TttCorpseComponent> corpses = TttCorpseComponent.ActiveCorpses;
            for (int i = 0; i < corpses.Count; i++)
            {
                TttCorpseComponent? corpse = corpses[i];
                if (corpse == null || !corpse.IsConfirmed)
                {
                    continue;
                }

                WorldToPixel(corpse.transform.position, centerPos, halfSpan, out int cx, out int cy);
                DrawCross(cx, cy, 3, DarkOutlineColor);
                DrawCross(cx, cy, 2, ConfirmedCorpseSilverColor);
            }

            // 4. Detective-Only Intel: Ward Stone sonar pings & DNA Scanner ping
            if (CanViewDetectiveIntel(localRole, localIsDead))
            {
                for (int i = 0; i < MaxWardPings; i++)
                {
                    TimedPing ping = ActiveWardPings[i];
                    if (!ping.Active || now >= ping.ExpireTime)
                    {
                        continue;
                    }

                    float progress01 = Mathf.Clamp01((now - ping.StartTime) / Mathf.Max(0.1f, ping.Duration));
                    int ringRadiusPx = 3 + Mathf.RoundToInt(progress01 * 11f);
                    WorldToPixel(ping.WorldPos, centerPos, halfSpan, out int wx, out int wy);
                    DrawRing(wx, wy, ringRadiusPx, WardPingCyanColor);
                    DrawDisc(wx, wy, 2, WardPingCyanColor);
                }

                if (_hasDnaPing && now <= _dnaPingExpireTime)
                {
                    WorldToPixel(_dnaPingWorldPos, centerPos, halfSpan, out int dx, out int dy);
                    DrawDisc(dx, dy, 4, DarkOutlineColor);
                    DrawDiamond(dx, dy, 3, DnaPingBlueColor);
                }
            }

            // 5. Traitor-Only Intel: Fellow Traitors & planted C4 markers (strictly gated)
            if (CanViewTraitorTeamIntel(localRole, localIsDead))
            {
                List<Player>? allPlayers = Player.GetAllPlayers();
                if (allPlayers != null && FellowTraitorIds.Count > 0)
                {
                    for (int i = 0; i < allPlayers.Count; i++)
                    {
                        Player p = allPlayers[i];
                        if (p == null || p == localPlayer || p.IsDead())
                        {
                            continue;
                        }

                        if (ReticleHealthBracketPatches.TryResolveSteamId(p, out ulong sid) &&
                            FellowTraitorIds.Contains(sid))
                        {
                            WorldToPixel(p.transform.position, centerPos, halfSpan, out int px, out int py);
                            DrawDisc(px, py, 3, DarkOutlineColor);
                            DrawDisc(px, py, 2, TraitorRedColor);
                        }
                    }
                }

                TraitorBotScratch.Clear();
                ReticleHealthBracketPatches.CopyFellowTraitorBotMarkers(TraitorBotScratch);
                for (int i = 0; i < TraitorBotScratch.Count; i++)
                {
                    WorldToPixel(TraitorBotScratch[i].WorldPos, centerPos, halfSpan, out int bx, out int by);
                    DrawDisc(bx, by, 3, DarkOutlineColor);
                    DrawDisc(bx, by, 2, TraitorRedColor);
                }

                C4Scratch.Clear();
                ShopTransactionService.CopyActiveC4Markers(C4Scratch);
                for (int i = 0; i < C4Scratch.Count; i++)
                {
                    WorldToPixel(C4Scratch[i].Position, centerPos, halfSpan, out int c4x, out int c4y);
                    DrawSquareIntoBuffer(PixelBuffer, c4x, c4y, 2, DarkOutlineColor);
                    DrawSquareIntoBuffer(PixelBuffer, c4x, c4y, 1, TraitorC4CrimsonColor);
                }
            }

            // 6. Server-Authorized TTT_Radar Equipment Blips (Traitor / Detective / Jackal who bought Radar)
            if (CanViewShopRadarBlips(localRole, localIsDead) && AuthorizedRadarBlips.Count > 0)
            {
                float radarInterval = Mathf.Max(1f, TttEffectiveConfig.Current.RadarIntervalSeconds);
                if (now - _radarBlipsTimestamp < radarInterval)
                {
                    for (int i = 0; i < AuthorizedRadarBlips.Count; i++)
                    {
                        RadarBlipInfo b = AuthorizedRadarBlips[i];
                        WorldToPixel(new Vector3(b.X, b.Y, b.Z), centerPos, halfSpan, out int rbx, out int rby);
                        Color32 blipColor = b.RoleHint == (byte)TttRole.Traitor
                            ? TraitorRedColor
                            : b.RoleHint == (byte)TttRole.Detective
                                ? DnaPingBlueColor
                                : b.RoleHint == (byte)TttRole.Jackal
                                    ? RadarBlipJackalColor
                                    : RadarBlipGoldColor;
                        DrawDisc(rbx, rby, 3, DarkOutlineColor);
                        DrawDisc(rbx, rby, 2, blipColor);
                    }
                }
            }

            // 7. Quick-Callout Pings (Public callouts to everyone; Team Radio pings strictly to Traitor/Infected team)
            bool canSeeTeamRadio = !localIsDead && localRole.IsAdversaryRadioRole();
            for (int i = 0; i < MaxCalloutPings; i++)
            {
                TimedPing ping = ActiveCalloutPings[i];
                if (!ping.Active || now >= ping.ExpireTime)
                {
                    continue;
                }

                if (ping.IsTeamRadio && !canSeeTeamRadio)
                {
                    continue;
                }

                float progress01 = Mathf.Clamp01((now - ping.StartTime) / Mathf.Max(0.1f, ping.Duration));
                int ringRadiusPx = 3 + Mathf.RoundToInt(progress01 * 9f);
                WorldToPixel(ping.WorldPos, centerPos, halfSpan, out int px, out int py);
                Color32 pingColor = ping.IsTeamRadio ? TraitorRedColor : PublicCalloutBlueColor;
                DrawRing(px, py, ringRadiusPx, pingColor);
            }

            // 8. Local Player Directional Arrow (white)
            WorldToPixel(localPos, centerPos, halfSpan, out int lpx, out int lpy);
            DrawLocalPlayerArrow(lpx, lpy, localPlayer.transform.eulerAngles.y);

            _radarTex.SetPixels32(PixelBuffer);
            _radarTex.Apply(false, false);
        }

        private static bool IsFloorPrefab(string prefab)
        {
            return prefab.IndexOf("floor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   prefab.IndexOf("grate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   prefab.IndexOf("stair", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsWallPrefab(string prefab)
        {
            return prefab.IndexOf("wall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   prefab.IndexOf("pillar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   prefab.IndexOf("arch", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   prefab.IndexOf("gate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   prefab.IndexOf("door", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsHearthOrFirePrefab(string prefab)
        {
            return prefab.IndexOf("hearth", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   prefab.IndexOf("fire_pit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   prefab.IndexOf("brazier", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   prefab.IndexOf("bonfire", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool ContainsNearby(Vector3[] arr, int count, Vector3 pos, float minDistMeters)
        {
            float minDistSq = minDistMeters * minDistMeters;
            for (int i = 0; i < count; i++)
            {
                Vector3 d = arr[i] - pos;
                d.y = 0f;
                if (d.sqrMagnitude <= minDistSq)
                {
                    return true;
                }
            }

            return false;
        }

        private static Color32[] BuildBackgroundTemplate()
        {
            var buf = new Color32[RadarTextureSize * RadarTextureSize];
            for (int y = 0; y < RadarTextureSize; y++)
            {
                float dy = y - RadarCenterCoord;
                for (int x = 0; x < RadarTextureSize; x++)
                {
                    float dx = x - RadarCenterCoord;
                    float distSq = dx * dx + dy * dy;
                    int idx = y * RadarTextureSize + x;

                    if (distSq > RadarOuterRadiusSq)
                    {
                        buf[idx] = OuterCornerMaskColor;
                        continue;
                    }

                    float dist = Mathf.Sqrt(distSq);
                    if (dist >= 60.2f)
                    {
                        buf[idx] = BezelColor;
                    }
                    else if (Mathf.Abs(dist - 20f) <= 0.65f || Mathf.Abs(dist - 40f) <= 0.65f)
                    {
                        buf[idx] = RangeRingColor;
                    }
                    else if (x == 64 || y == 64)
                    {
                        buf[idx] = CrosshairColor;
                    }
                    else
                    {
                        buf[idx] = BackgroundColor;
                    }
                }
            }

            for (int y = 120; y <= 125; y++)
            {
                buf[y * RadarTextureSize + 63] = NorthTickColor;
                buf[y * RadarTextureSize + 64] = NorthTickColor;
            }

            return buf;
        }

        private static void DrawLocalPlayerArrow(int cx, int cy, float yawDeg)
        {
            float rad = yawDeg * Mathf.Deg2Rad;
            float fx = Mathf.Sin(rad);
            float fy = Mathf.Cos(rad);
            float rx = fy;
            float ry = -fx;

            int tipX = Mathf.RoundToInt(cx + fx * 5.0f);
            int tipY = Mathf.RoundToInt(cy + fy * 5.0f);
            int leftX = Mathf.RoundToInt(cx - fx * 3.0f - rx * 3.2f);
            int leftY = Mathf.RoundToInt(cy - fy * 3.0f - ry * 3.2f);
            int rightX = Mathf.RoundToInt(cx - fx * 3.0f + rx * 3.2f);
            int rightY = Mathf.RoundToInt(cy - fy * 3.0f + ry * 3.2f);

            DrawDisc(cx, cy, 3, DarkOutlineColor);
            DrawLine(cx, cy, tipX, tipY, LocalPlayerWhiteColor);
            DrawLine(tipX, tipY, leftX, leftY, LocalPlayerWhiteColor);
            DrawLine(tipX, tipY, rightX, rightY, LocalPlayerWhiteColor);
            DrawDisc(cx, cy, 1, LocalPlayerWhiteColor);
        }

        private static void DrawSquareIntoBuffer(Color32[] target, int cx, int cy, int halfSize, Color32 color)
        {
            for (int dy = -halfSize; dy <= halfSize; dy++)
            {
                int py = cy + dy;
                if (py < 0 || py >= RadarTextureSize)
                {
                    continue;
                }

                for (int dx = -halfSize; dx <= halfSize; dx++)
                {
                    SetPixelMaskedInBuffer(target, cx + dx, py, color);
                }
            }
        }

        private static void DrawDisc(int cx, int cy, int radius, Color32 color)
        {
            int rSq = radius * radius;
            for (int dy = -radius; dy <= radius; dy++)
            {
                int py = cy + dy;
                if (py < 0 || py >= RadarTextureSize)
                {
                    continue;
                }

                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (dx * dx + dy * dy > rSq)
                    {
                        continue;
                    }

                    SetPixelMasked(cx + dx, py, color);
                }
            }
        }

        private static void DrawDiamond(int cx, int cy, int radius, Color32 color)
        {
            for (int dy = -radius; dy <= radius; dy++)
            {
                int rem = radius - Math.Abs(dy);
                for (int dx = -rem; dx <= rem; dx++)
                {
                    SetPixelMasked(cx + dx, cy + dy, color);
                }
            }
        }

        private static void DrawCross(int cx, int cy, int radius, Color32 color)
        {
            for (int d = -radius; d <= radius; d++)
            {
                SetPixelMasked(cx + d, cy + d, color);
                SetPixelMasked(cx + d, cy - d, color);
            }
        }

        private static void DrawRing(int cx, int cy, int radius, Color32 color)
        {
            if (radius <= 0)
            {
                SetPixelMasked(cx, cy, color);
                return;
            }

            int x = radius;
            int y = 0;
            int err = 1 - x;
            while (x >= y)
            {
                SetPixelMasked(cx + x, cy + y, color);
                SetPixelMasked(cx + y, cy + x, color);
                SetPixelMasked(cx - y, cy + x, color);
                SetPixelMasked(cx - x, cy + y, color);
                SetPixelMasked(cx - x, cy - y, color);
                SetPixelMasked(cx - y, cy - x, color);
                SetPixelMasked(cx + y, cy - x, color);
                SetPixelMasked(cx + x, cy - y, color);

                y++;
                if (err < 0)
                {
                    err += 2 * y + 1;
                }
                else
                {
                    x--;
                    err += 2 * (y - x + 1);
                }
            }
        }

        private static void DrawLine(int x0, int y0, int x1, int y1, Color32 color)
        {
            int dx = Math.Abs(x1 - x0);
            int sx = x0 < x1 ? 1 : -1;
            int dy = -Math.Abs(y1 - y0);
            int sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;

            for (int steps = 0; steps < 64; steps++)
            {
                SetPixelMasked(x0, y0, color);
                if (x0 == x1 && y0 == y1)
                {
                    break;
                }

                int e2 = 2 * err;
                if (e2 >= dy)
                {
                    err += dy;
                    x0 += sx;
                }

                if (e2 <= dx)
                {
                    err += dx;
                    y0 += sy;
                }
            }
        }

        private static void SetPixelMasked(int x, int y, Color32 color)
        {
            SetPixelMaskedInBuffer(PixelBuffer, x, y, color);
        }

        private static void SetPixelMaskedInBuffer(Color32[] target, int x, int y, Color32 color)
        {
            if (x < 0 || x >= RadarTextureSize || y < 0 || y >= RadarTextureSize)
            {
                return;
            }

            float dx = x - RadarCenterCoord;
            float dy = y - RadarCenterCoord;
            if (dx * dx + dy * dy > 60.0f * 60.0f)
            {
                return;
            }

            target[y * RadarTextureSize + x] = color;
        }

        private static int ClampPixel(int p)
        {
            if (p < 0) return 0;
            if (p >= RadarTextureSize) return RadarTextureSize - 1;
            return p;
        }

        private static bool IsValidWorldPos(Vector3 pos)
        {
            return !float.IsNaN(pos.x) &&
                   !float.IsNaN(pos.y) &&
                   !float.IsNaN(pos.z) &&
                   !float.IsInfinity(pos.x) &&
                   !float.IsInfinity(pos.y) &&
                   !float.IsInfinity(pos.z) &&
                   pos.sqrMagnitude > 1f;
        }
    }
}
