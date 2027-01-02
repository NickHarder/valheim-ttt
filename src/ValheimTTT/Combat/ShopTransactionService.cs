using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Arena;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Death;
using ValheimTTT.Network;
using ValheimTTT.Server;
using ValheimTTT.UI;

namespace ValheimTTT.Combat
{
    public static class ShopTransactionService
    {
        private const float C4FuseSeconds = 45f;
        private const float C4BlastRadiusMeters = 12f;
        private const float InteractMaxDistanceMeters = 5.0f;
        private const float DeployMaxDistanceMeters = 4.5f;
        private const float DefaultHealingStationPoolHp = 200f;
        private const float GoldenCrossbowMaxRangeMeters = 45f;
        private const float TeleporterMarkMaxRangeMeters = 15f;
        private const float TeleporterCooldownSeconds = 20f;
        private const float CrowbarShoveCooldownSeconds = 8f;
        private const float FlareGunRangeMeters = 15.0f;
        private const float BinocularsRangeMeters = 26.0f;
        private const float DnaScannerRangeMeters = 5.5f;
        private const float CorpseMineRangeMeters = 4.5f;
        private const float DiscombobulatorMaxThrowRangeMeters = 60.0f;
        private const float FrostCrossbowMaxRangeMeters = 115.0f;
        private const float FrostCrossbowHitProximityMeters = 3.5f;
        private const float FrostCrossbowSlowDurationSeconds = 4.0f;
        private const float WardStoneRadiusMeters = 14.0f;
        private const float WardStoneChimeCooldownSeconds = 4.0f;
        private const float BanquetMeadInteractRangeMeters = 4.5f;
        private const int GoldenCrossbowsOnlyStarterBolts = 24;
        private const int GoldenCrossbowsOnlyKillAmmo = 4;

        private const string DecoyDestroyItemId = "TTT_DecoyDestroy";
        internal const string BanquetMeadItemId = "TTT_BanquetMead";
        internal const string DiscombobulatorBlastItemId = "TTT_DiscombobulatorBlast";
        internal const string FrostCryoHitPrefix = "TTT_FrostCryoHit:";

        private static readonly string[] RunicC4VisualPrefabs = { "piece_chest_wood", "Barrel", "BombOoze" };
        private static readonly string[] DecoyVisualPrefabs = { "guard_stone", "piece_dvergr_pole" };
        private static readonly string[] WardStoneVisualPrefabs = { "guard_stone", "piece_dvergr_pole" };
        private static readonly string[] BanquetMeadVisualPrefabs = { "fermenter", "piece_table", "Barrel" };
        private static readonly string[] HealingStationVisualPrefabs = { "piece_artisanstation", "fermenter", "piece_cauldron" };
        private static readonly string[] FallbackVisualPrefabs =
        {
            "SurtlingCore",
            "Ruby",
            "OozeBomb",
            "BombOoze",
            "Tankard",
            "guard_stone",
            "piece_groundtorch_wood"
        };

        private sealed class ServerC4Entry
        {
            public int Uid { get; set; }
            public float X { get; set; }
            public float Y { get; set; }
            public float Z { get; set; }
            public float ExpireWorldTime { get; set; }
            public ulong OwnerSteamId { get; set; }
            public int SafeWireIndex { get; set; }
        }

        private sealed class ServerStationEntry
        {
            public int Uid { get; set; }
            public float X { get; set; }
            public float Y { get; set; }
            public float Z { get; set; }
            public float RemainingPool { get; set; }
        }

        private sealed class ServerDecoyEntry
        {
            public int Uid { get; set; }
            public ulong OwnerSteamId { get; set; }
            public float X { get; set; }
            public float Y { get; set; }
            public float Z { get; set; }
        }

        private sealed class ServerWardEntry
        {
            public int Uid { get; set; }
            public ulong OwnerSteamId { get; set; }
            public float X { get; set; }
            public float Y { get; set; }
            public float Z { get; set; }
            public float NextChimeWorldTime { get; set; }
        }

        private sealed class ServerMeadEntry
        {
            public int Uid { get; set; }
            public float X { get; set; }
            public float Y { get; set; }
            public float Z { get; set; }
            public bool IsPoisoned { get; set; }
            public ulong BrewerSteamId { get; set; }
        }

        private sealed class ServerRiggedArbalestEntry
        {
            public long FullZdoUserId { get; set; }
            public uint ZdoUserId { get; set; }
            public uint ZdoId { get; set; }
            public int HintUid { get; set; }
            public ulong PlanterSteamId { get; set; }
            public float X { get; set; }
            public float Y { get; set; }
            public float Z { get; set; }
        }

        private static readonly RandomNumberGenerator SecureRng = RandomNumberGenerator.Create();

        private static readonly Dictionary<(ulong SteamId, string ItemId), int> PurchaseCounts =
            new Dictionary<(ulong SteamId, string ItemId), int>();

        private static readonly Dictionary<(ulong SteamId, string ItemId), int> ServerDeployedCounts =
            new Dictionary<(ulong SteamId, string ItemId), int>();

        private static readonly Dictionary<int, ServerC4Entry> ServerC4Entries =
            new Dictionary<int, ServerC4Entry>();

        private static readonly Dictionary<int, ServerStationEntry> ServerStationEntries =
            new Dictionary<int, ServerStationEntry>();

        private static readonly Dictionary<int, ServerDecoyEntry> ServerDecoyEntries =
            new Dictionary<int, ServerDecoyEntry>();

        private static readonly Dictionary<int, ServerWardEntry> ServerWardEntries =
            new Dictionary<int, ServerWardEntry>();

        private static readonly Dictionary<int, ServerMeadEntry> ServerMeadEntries =
            new Dictionary<int, ServerMeadEntry>();

        // Server-RAM-only tracking for genuine TTT_Arbalest ItemDrop ZDOs deployed as Misfire Crossbow traps.
        // Keyed by pure-C# (uint ZdoUserId, uint ZdoId) so net8.0 xUnit tests never load assembly_valheim in .cctor.
        private static readonly Dictionary<(uint UserId, uint Id), ServerRiggedArbalestEntry> _riggedArbalestZdos =
            new Dictionary<(uint UserId, uint Id), ServerRiggedArbalestEntry>();

        private static readonly Dictionary<ulong, float> TeleporterNextReadyBySteamId =
            new Dictionary<ulong, float>();

        private static readonly Dictionary<ulong, float> HealStationNextAllowedBySteamId =
            new Dictionary<ulong, float>();

        // Isolated nested holder so net8.0 xUnit tests touching ShopTransactionService's pure-C# helpers
        // never trigger CLR loading of Hoverable-implementing Unity MonoBehaviours (assembly_valheim).
        private static class ClientDeployedRegistry
        {
            public static readonly Dictionary<int, TttRunicC4Behaviour> C4 =
                new Dictionary<int, TttRunicC4Behaviour>();

            public static readonly Dictionary<int, TttHealingStationBehaviour> Stations =
                new Dictionary<int, TttHealingStationBehaviour>();

            public static readonly Dictionary<int, TttDecoyTotemBehaviour> Decoys =
                new Dictionary<int, TttDecoyTotemBehaviour>();

            public static readonly Dictionary<int, TttWardStoneBehaviour> Wards =
                new Dictionary<int, TttWardStoneBehaviour>();

            public static readonly Dictionary<int, TttBanquetMeadBehaviour> Meads =
                new Dictionary<int, TttBanquetMeadBehaviour>();
        }

        private static Dictionary<int, TttRunicC4Behaviour> ActiveC4ByUid => ClientDeployedRegistry.C4;
        private static Dictionary<int, TttHealingStationBehaviour> ActiveStationsByUid => ClientDeployedRegistry.Stations;
        private static Dictionary<int, TttDecoyTotemBehaviour> ActiveDecoysByUid => ClientDeployedRegistry.Decoys;
        private static Dictionary<int, TttWardStoneBehaviour> ActiveWardsByUid => ClientDeployedRegistry.Wards;
        private static Dictionary<int, TttBanquetMeadBehaviour> ActiveMeadsByUid => ClientDeployedRegistry.Meads;

        private static readonly HashSet<int> KnownRiggedWeaponHints = new HashSet<int>();
        private static readonly Dictionary<int, Vector3> PendingClientPortalAnchorA = new Dictionary<int, Vector3>();

        private static readonly Dictionary<uint, Material> FallbackMaterialsByColor = new Dictionary<uint, Material>();
        private static GameObject? _visualStagingHolder;
        private static AudioClip? _sharedSmiteClip;
        private static int _solidLosMask;

        private static int _nextDeployUid = 1;
        private static bool _serverEventsWired;
        private static bool _clientEventsWired;
        private static float _nextCrowbarShoveTime;
        private static int _localFrostCrossbowShotsRemaining;
        private static bool _localHasDnaPing;
        private static Vector3 _localDnaPingPos;
        private static float _localDnaPingRemainingSec;
        private static float _localDnaPingReceivedTime;
        private static bool _localPendingPortalAnchorB;
        private static Vector3 _lastLocalTarThrowOrigin;
        private static Vector3 _lastLocalTarThrowTarget;
        private static float _lastLocalTarThrowTime = -10f;

        public static bool LocalOwnsDisguiser { get; private set; }
        public static bool LocalDisguiserActive { get; private set; }
        public static bool LocalOwnsDefuser { get; private set; }
        public static bool LocalOwnsRadar { get; private set; }
        public static bool LocalOwnsCorpseBag { get; private set; }
        public static bool IsLocalEclipseActive { get; private set; }
        public static float LocalEclipseRemainingSeconds { get; private set; }
        public static float LocalEclipseFlashAlpha { get; private set; }
        private static float _localEclipseBlend;

        public static readonly ShopItemDef EclipseBlackoutItemDef = new ShopItemDef
        {
            ItemId = TttShopItemIds.EclipseBlackout,
            DisplayName = "Fenrir Eclipse Blackout",
            Description = "Plunge the arena into a 20s dark eclipse with thunder (Traitor-only, 60s global cooldown).",
            PrefabName = TttShopItemIds.EclipseBlackout,
            CreditCost = 1,
            Restriction = ShopRoleRestriction.TraitorOnly,
            MaxPerRound = 1,
            IsPassiveFlag = true
        };

        private static readonly HashSet<string> JackalAllowedShopItemIds = new HashSet<string>(StringComparer.Ordinal)
        {
            TttShopItemIds.BodyArmor,
            TttShopItemIds.Radar,
            TttShopItemIds.Teleporter,
            TttShopItemIds.AssassinDagger,
            TttShopItemIds.SilencedBow,
            TttShopItemIds.FlareGun,
            TttShopItemIds.Disguiser,
            TttShopItemIds.OdinRavenHorn
        };

        private static class ClientSabotageVisuals
        {
            private static bool _hasSavedRenderSettings;
            private static float _origAmbientIntensity;
            private static Color _origAmbientLight;
            private static bool _origFog;
            private static FogMode _origFogMode;
            private static float _origFogDensity;
            private static Color _origFogColor;
            private static AudioClip? _eclipseThunderClip;
            private static AudioSource? _eclipseAudio2D;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void OnEclipseStarted()
            {
                if (GUIManager.IsHeadless())
                {
                    return;
                }

                if (!_hasSavedRenderSettings)
                {
                    _hasSavedRenderSettings = true;
                    _origAmbientIntensity = RenderSettings.ambientIntensity;
                    _origAmbientLight = RenderSettings.ambientLight;
                    _origFog = RenderSettings.fog;
                    _origFogMode = RenderSettings.fogMode;
                    _origFogDensity = RenderSettings.fogDensity;
                    _origFogColor = RenderSettings.fogColor;
                }

                PlayEclipseThunderAndRumble();
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void ApplyEclipseBlend(float blend)
            {
                if (GUIManager.IsHeadless())
                {
                    return;
                }

                // When EnvMan is live, SkyArenaManager's EnvMan.Update Postfix drives eclipse lighting/fog
                // strictly AFTER Niflheim mist without saving dirty Niflheim fog state.
                if (EnvMan.instance != null)
                {
                    return;
                }

                float t = Mathf.Clamp01(blend);
                if (t <= 0.0001f)
                {
                    RestoreRenderSettings();
                    return;
                }

                if (!_hasSavedRenderSettings)
                {
                    _hasSavedRenderSettings = true;
                    _origAmbientIntensity = RenderSettings.ambientIntensity;
                    _origAmbientLight = RenderSettings.ambientLight;
                    _origFog = RenderSettings.fog;
                    _origFogMode = RenderSettings.fogMode;
                    _origFogDensity = RenderSettings.fogDensity;
                    _origFogColor = RenderSettings.fogColor;
                }

                RenderSettings.ambientIntensity = Mathf.Lerp(_origAmbientIntensity, 0.14f, t);
                RenderSettings.ambientLight = Color.Lerp(_origAmbientLight, new Color(0.05f, 0.02f, 0.09f, 1f), t);
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = Color.Lerp(_origFogColor, new Color(0.04f, 0.02f, 0.07f, 1f), t);
                float baseDensity = _origFog ? _origFogDensity : 0.004f;
                RenderSettings.fogDensity = Mathf.Lerp(baseDensity, 0.075f, t);
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void ApplyEclipseEnvManOverride(EnvMan? envMan, float blend)
            {
                if (GUIManager.IsHeadless())
                {
                    return;
                }

                float t = Mathf.Clamp01(blend);
                if (t <= 0.0001f)
                {
                    return;
                }

                if (envMan != null && envMan.m_dirLight != null)
                {
                    envMan.m_dirLight.intensity = Mathf.Lerp(envMan.m_dirLight.intensity, 0.12f, t);
                }

                bool wasFog = RenderSettings.fog;
                float baseDensity = wasFog ? RenderSettings.fogDensity : 0.004f;

                RenderSettings.ambientIntensity = Mathf.Lerp(RenderSettings.ambientIntensity, 0.14f, t);
                RenderSettings.ambientLight = Color.Lerp(RenderSettings.ambientLight, new Color(0.05f, 0.02f, 0.09f, 1f), t);
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = Color.Lerp(RenderSettings.fogColor, new Color(0.04f, 0.02f, 0.07f, 1f), t);
                RenderSettings.fogDensity = Mathf.Lerp(baseDensity, 0.075f, t);
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void RestoreRenderSettings()
            {
                if (!_hasSavedRenderSettings)
                {
                    return;
                }

                _hasSavedRenderSettings = false;
                if (GUIManager.IsHeadless())
                {
                    return;
                }

                RenderSettings.ambientIntensity = _origAmbientIntensity;
                RenderSettings.ambientLight = _origAmbientLight;
                RenderSettings.fog = _origFog;
                RenderSettings.fogMode = _origFogMode;
                RenderSettings.fogDensity = _origFogDensity;
                RenderSettings.fogColor = _origFogColor;
            }

            private static void PlayEclipseThunderAndRumble()
            {
                try
                {
                    if (_eclipseThunderClip == null)
                    {
                        const int sampleRate = 22050;
                        const int len = 33075; // ~1.5s deep Fenrir thunder crack + rolling sub-bass
                        float[] samples = new float[len];
                        uint seed = 0xFE11B1ACu;
                        for (int i = 0; i < len; i++)
                        {
                            float t = i / (float)sampleRate;
                            seed = seed * 1664525u + 1013904223u;
                            float noise = ((seed >> 8) / 16777215f) * 2f - 1f;
                            float crack = noise * Mathf.Exp(-t * 9.5f) * 0.65f;
                            float roll = noise * Mathf.Exp(-t * 1.8f) * 0.28f;
                            float sub = Mathf.Sin(2f * Mathf.PI * (52f - 16f * t) * t) * Mathf.Exp(-t * 2.1f) * 0.65f;
                            samples[i] = Mathf.Clamp(crack + roll + sub, -1f, 1f);
                        }

                        _eclipseThunderClip = AudioClip.Create("TTT_EclipseThunder", len, 1, sampleRate, stream: false);
                        _eclipseThunderClip.SetData(samples, 0);
                    }

                    if (_eclipseAudio2D == null)
                    {
                        var go = new GameObject("ValheimTTT_EclipseAudio2D");
                        UnityEngine.Object.DontDestroyOnLoad(go);
                        AudioSource src = go.AddComponent<AudioSource>();
                        src.spatialBlend = 0f;
                        src.playOnAwake = false;
                        src.loop = false;
                        src.bypassEffects = true;
                        src.bypassListenerEffects = true;
                        src.bypassReverbZones = true;
                        _eclipseAudio2D = src;
                    }

                    _eclipseAudio2D.PlayOneShot(_eclipseThunderClip, 0.9f);

                    Player? local = Player.m_localPlayer;
                    if (local != null && GameCamera.instance != null)
                    {
                        GameCamera.instance.AddShake(local.transform.position, 40f, 0.9f, false);
                    }
                }
                catch
                {
                    // Ignore audio/camera rumble errors in headless environments.
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TryNotifyEclipseStartedSafe()
        {
            try
            {
                ClientSabotageVisuals.OnEclipseStarted();
            }
            catch
            {
                // Ignore in net8.0 unit test host or headless environments.
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TryApplyEclipseBlendSafe(float blend)
        {
            try
            {
                ClientSabotageVisuals.ApplyEclipseBlend(blend);
            }
            catch
            {
                // Ignore in net8.0 unit test host or headless environments.
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TryRestoreEclipseVisualsSafe()
        {
            try
            {
                ClientSabotageVisuals.RestoreRenderSettings();
            }
            catch
            {
                // Ignore in net8.0 unit test host or headless environments.
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ApplyEclipseEnvManOverride(EnvMan envMan)
        {
            if (!IsLocalEclipseActive || _localEclipseBlend <= 0.0001f)
            {
                return;
            }

            try
            {
                ClientSabotageVisuals.ApplyEclipseEnvManOverride(envMan, _localEclipseBlend);
            }
            catch
            {
                // Ignore in net8.0 unit test host or headless environments.
            }
        }

        public static bool IsDefuseModalOpen => GetDefuseModalOpenSafe();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool GetDefuseModalOpenSafe()
        {
            try
            {
                return TttArsenalRuntime.IsDefuseModalOpen;
            }
            catch
            {
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void CloseDefuseModalSafe()
        {
            try
            {
                TttArsenalRuntime.CloseDefuseModal();
            }
            catch
            {
                // Ignore in net8.0 unit test host or headless environments.
            }
        }

        public static void ApplyClientSabotageSync(SabotageSyncPacket? pkt)
        {
            bool ravenFogActive = pkt != null && pkt.RavenFogActive && pkt.RavenFogRemainingSeconds > 0f;
            string? activeArenaName = SkyArenaManager.Instance.ActiveArena?.Name;
            TttValheimTwistsRuntime.ApplyClientRavenFogSync(
                ravenFogActive,
                pkt?.RavenFogRemainingSeconds ?? 0f,
                activeArenaName);

            bool active = pkt != null && pkt.EclipseActive && pkt.RemainingSeconds > 0f;
            bool wasActive = IsLocalEclipseActive;

            if (active)
            {
                IsLocalEclipseActive = true;
                LocalEclipseRemainingSeconds = Math.Max(0f, pkt!.RemainingSeconds);
                if (!wasActive)
                {
                    _localEclipseBlend = 0.25f;
                    LocalEclipseFlashAlpha = 0.75f;
                    TryNotifyEclipseStartedSafe();
                }

                TryApplyEclipseBlendSafe(_localEclipseBlend);
                return;
            }

            IsLocalEclipseActive = false;
            LocalEclipseRemainingSeconds = 0f;
            LocalEclipseFlashAlpha = 0f;
            _localEclipseBlend = 0f;
            TryRestoreEclipseVisualsSafe();
        }

        public static void TickClientEclipseEffect(float dt)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f)
            {
                return;
            }

            if (LocalEclipseFlashAlpha > 0f)
            {
                LocalEclipseFlashAlpha = Math.Max(0f, LocalEclipseFlashAlpha - (0.75f / 0.22f) * dt);
            }

            if (IsLocalEclipseActive)
            {
                LocalEclipseRemainingSeconds = Math.Max(0f, LocalEclipseRemainingSeconds - dt);
                if (LocalEclipseRemainingSeconds <= 0f)
                {
                    IsLocalEclipseActive = false;
                    LocalEclipseRemainingSeconds = 0f;
                    LocalEclipseFlashAlpha = 0f;
                    _localEclipseBlend = 0f;
                    TryRestoreEclipseVisualsSafe();
                    return;
                }

                float targetBlend = LocalEclipseRemainingSeconds < 2.0f
                    ? Math.Max(0f, LocalEclipseRemainingSeconds / 2.0f)
                    : 1.0f;
                float step = dt * 0.85f;
                if (_localEclipseBlend < targetBlend)
                {
                    _localEclipseBlend = Math.Min(targetBlend, _localEclipseBlend + step);
                }
                else if (_localEclipseBlend > targetBlend)
                {
                    _localEclipseBlend = Math.Max(targetBlend, _localEclipseBlend - step);
                }

                TryApplyEclipseBlendSafe(_localEclipseBlend);
            }
            else if (_localEclipseBlend > 0f)
            {
                _localEclipseBlend = 0f;
                TryRestoreEclipseVisualsSafe();
            }
        }

        public static void ResetClientSabotageEffects()
        {
            IsLocalEclipseActive = false;
            LocalEclipseRemainingSeconds = 0f;
            LocalEclipseFlashAlpha = 0f;
            _localEclipseBlend = 0f;
            TryRestoreEclipseVisualsSafe();
        }

        public static bool LocalHasFreeInventorySlot()
        {
            Player? local = Player.m_localPlayer;
            Inventory? inv = local?.GetInventory();
            return inv != null && inv.HaveEmptySlot();
        }

        private static bool IsEnabled => TttSessionGate.IsActiveOrHeadlessTest;

        /// <summary>
        /// Pure-C# server-authoritative C4 wire verification helper.
        /// Wire index -1 requires HasDefuser (100% safe); indices 0..3 must match server-random safeWireIndex.
        /// </summary>
        internal static bool ValidateC4WireAttempt(int submittedWireIndex, int safeWireIndex, bool hasDefuser)
        {
            if (submittedWireIndex == -1)
            {
                return hasDefuser;
            }

            if (submittedWireIndex < 0 || submittedWireIndex > 3 || safeWireIndex < 0 || safeWireIndex > 3)
            {
                return false;
            }

            return submittedWireIndex == safeWireIndex;
        }

        /// <summary>
        /// Pure-C# server-side placement/interaction distance validator.
        /// </summary>
        internal static bool ValidateDeployDistance(
            float playerX, float playerY, float playerZ,
            float targetX, float targetY, float targetZ,
            float maxDistanceMeters = DeployMaxDistanceMeters)
        {
            if (maxDistanceMeters < 0f ||
                float.IsNaN(maxDistanceMeters) || float.IsInfinity(maxDistanceMeters) ||
                float.IsNaN(playerX) || float.IsNaN(playerY) || float.IsNaN(playerZ) ||
                float.IsNaN(targetX) || float.IsNaN(targetY) || float.IsNaN(targetZ) ||
                float.IsInfinity(playerX) || float.IsInfinity(playerY) || float.IsInfinity(playerZ) ||
                float.IsInfinity(targetX) || float.IsInfinity(targetY) || float.IsInfinity(targetZ))
            {
                return false;
            }

            double dx = (double)playerX - targetX;
            double dy = (double)playerY - targetY;
            double dz = (double)playerZ - targetZ;
            double distSq = dx * dx + dy * dy + dz * dz;
            double maxSq = (double)maxDistanceMeters * maxDistanceMeters + 1e-4;
            return distSq <= maxSq;
        }

        private static int NextSecureWireIndex()
        {
            byte[] buf = new byte[1];
            SecureRng.GetBytes(buf);
            return buf[0] & 3;
        }

        public static void CopyActiveC4Markers(List<(Vector3 Position, float RemainingFuse)> dest)
        {
            if (dest == null)
            {
                return;
            }

            dest.Clear();
            foreach (TttRunicC4Behaviour c4 in ActiveC4ByUid.Values)
            {
                if (c4 != null && !c4.IsResolved)
                {
                    dest.Add((c4.transform.position, c4.RemainingFuse));
                }
            }
        }

        internal static bool IsKnownRiggedWeaponHint(int uid) => KnownRiggedWeaponHints.Contains(uid);

        public static void EnsureServerEventsWired()
        {
            if (_serverEventsWired)
            {
                return;
            }

            _serverEventsWired = true;
            UnicastRpcBus.OnServerDeployShopObject -= HandleServerDeployShopObject;
            UnicastRpcBus.OnServerDefuseC4Wire -= HandleServerDefuseC4Wire;
            UnicastRpcBus.OnServerHealStationUse -= HandleServerHealStationUse;
            UnicastRpcBus.OnServerSpecialGadget -= HandleServerSpecialGadget;
            UnicastRpcBus.OnServerMisfirePickupClaim -= HandleServerMisfirePickupClaim;
            RoundStateMachine.Instance.OnServerViolentOrCorpseAction -= HandleServerViolentOrCorpseAction;

            UnicastRpcBus.OnServerDeployShopObject += HandleServerDeployShopObject;
            UnicastRpcBus.OnServerDefuseC4Wire += HandleServerDefuseC4Wire;
            UnicastRpcBus.OnServerHealStationUse += HandleServerHealStationUse;
            UnicastRpcBus.OnServerSpecialGadget += HandleServerSpecialGadget;
            UnicastRpcBus.OnServerMisfirePickupClaim += HandleServerMisfirePickupClaim;
            RoundStateMachine.Instance.OnServerViolentOrCorpseAction += HandleServerViolentOrCorpseAction;
        }

        public static void WireEvents()
        {
            EnsureServerEventsWired();

            if (!_clientEventsWired)
            {
                _clientEventsWired = true;
                UnicastRpcBus.OnGrantShopItemReceived -= GrantItemToLocalPlayer;
                UnicastRpcBus.OnSyncDeployedObjectReceived -= HandleClientSyncDeployedObject;
                UnicastRpcBus.OnRoundStateReceived -= HandleClientRoundState;
                UnicastRpcBus.OnTraitorHazardHintsReceived -= HandleClientTraitorHazardHints;
                UnicastRpcBus.OnDnaPingReceived -= HandleClientDnaPing;
                UnicastRpcBus.OnSabotageSyncReceived -= ApplyClientSabotageSync;
                UnicastRpcBus.OnRavenScoutSyncReceived -= HandleClientRavenScoutSync;

                UnicastRpcBus.OnGrantShopItemReceived += GrantItemToLocalPlayer;
                UnicastRpcBus.OnSyncDeployedObjectReceived += HandleClientSyncDeployedObject;
                UnicastRpcBus.OnRoundStateReceived += HandleClientRoundState;
                UnicastRpcBus.OnTraitorHazardHintsReceived += HandleClientTraitorHazardHints;
                UnicastRpcBus.OnDnaPingReceived += HandleClientDnaPing;
                UnicastRpcBus.OnSabotageSyncReceived += ApplyClientSabotageSync;
                UnicastRpcBus.OnRavenScoutSyncReceived += HandleClientRavenScoutSync;
            }

            if (!GUIManager.IsHeadless())
            {
                TttArsenalRuntime.EnsureCreated();
            }
        }

        private const float DiscombobulatorCooldownSeconds = 2.0f;
        private const int DiscombobulatorMaxBlastsPerRound = 4;

        private static readonly Dictionary<ulong, float> DiscombobulatorLastUseBySteamId = new Dictionary<ulong, float>();
        private static readonly Dictionary<ulong, int> DiscombobulatorRoundUsesBySteamId = new Dictionary<ulong, int>();

        internal static bool CanUseDiscombobulatorBlast(
            TttRole senderRole,
            TttGameMode activeMode,
            RoundMutator activeMutators,
            float nowWorldTime,
            float lastUseWorldTime,
            int roundUsesSoFar)
        {
            if (senderRole.IsZeroDamageRole() || senderRole == TttRole.Infected)
            {
                return false;
            }

            if (activeMode == TttGameMode.Murder || activeMode == TttGameMode.Duel)
            {
                return false;
            }

            if ((activeMutators & RoundMutator.GoldenCrossbowsOnly) != 0)
            {
                return false;
            }

            if (roundUsesSoFar >= DiscombobulatorMaxBlastsPerRound)
            {
                return false;
            }

            if (lastUseWorldTime >= 0f && (nowWorldTime - lastUseWorldTime) < DiscombobulatorCooldownSeconds)
            {
                return false;
            }

            return true;
        }

        public static void GrantDiscombobulatorCharge(PlayerSessionState? session, int amount = 1)
        {
            if (session == null || amount <= 0)
            {
                return;
            }

            session.DiscombobulatorCharges = Math.Min(
                DiscombobulatorMaxBlastsPerRound,
                session.DiscombobulatorCharges + amount);
        }

        public static void GrantDiscombobulatorCharge(ulong steamId, int amount = 1)
        {
            if (steamId != 0UL && RoundStateMachine.Instance.TryGetSession(steamId, out PlayerSessionState session))
            {
                GrantDiscombobulatorCharge(session, amount);
            }
        }

        public static void GrantGoldenCrossbowKillAmmo(ulong killerSteamId)
        {
            if (killerSteamId == 0UL)
            {
                return;
            }

            RoundStateMachine fsm = RoundStateMachine.Instance;
            if ((fsm.ActiveMutators & RoundMutator.GoldenCrossbowsOnly) == 0)
            {
                return;
            }

            if (!fsm.TryGetSession(killerSteamId, out PlayerSessionState killer) || !killer.IsAlive || killer.IsBot)
            {
                return;
            }

            string grantPayload = $"BoltBone:{GoldenCrossbowsOnlyKillAmmo}";
            if (ZNet.instance != null && ZRoutedRpc.instance != null && killer.PeerId != 0L)
            {
                UnicastRpcBus.SendGrantShopItem(killer.PeerId, grantPayload);
            }
            else if (ZNet.instance != null && !ZNet.instance.IsDedicated() && !GUIManager.IsHeadless())
            {
                GrantItemToLocalPlayer(grantPayload);
            }
        }

        public static void SyncActiveDeployedObjectsToPeer(long peerId)
        {
            if (peerId <= 0L || ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null)
            {
                return;
            }

            RoundStateMachine fsm = RoundStateMachine.Instance;
            if (fsm.CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            float now = (float)ZNet.instance.GetTimeSeconds();

            foreach (ServerC4Entry c4 in ServerC4Entries.Values)
            {
                int remainingFuse = Mathf.Max(3, Mathf.CeilToInt(c4.ExpireWorldTime - now));
                UnicastRpcBus.SendSyncDeployedObject(peerId, c4.Uid, TttShopItemIds.RunicC4, c4.X, c4.Y, c4.Z, stateFlag: remainingFuse);
            }

            foreach (ServerStationEntry station in ServerStationEntries.Values)
            {
                int remainingPool = Mathf.CeilToInt(station.RemainingPool);
                if (remainingPool > 0)
                {
                    UnicastRpcBus.SendSyncDeployedObject(peerId, station.Uid, TttShopItemIds.HealingStation, station.X, station.Y, station.Z, stateFlag: remainingPool);
                }
            }

            foreach (ServerWardEntry ward in ServerWardEntries.Values)
            {
                UnicastRpcBus.SendSyncDeployedObject(peerId, ward.Uid, TttShopItemIds.WardStone, ward.X, ward.Y, ward.Z, stateFlag: 1);
            }

            foreach (ServerMeadEntry mead in ServerMeadEntries.Values)
            {
                // Zero-Leak: identical stateFlag=1 for wholesome and venom-laced mead tankards.
                UnicastRpcBus.SendSyncDeployedObject(peerId, mead.Uid, BanquetMeadItemId, mead.X, mead.Y, mead.Z, stateFlag: 1);
            }

            IReadOnlyList<PocketPortalPairEngine.PocketPortalPairState> activePortals = TttValheimTwistsRuntime.PocketPortals.ActivePairs;
            for (int i = 0; i < activePortals.Count; i++)
            {
                PocketPortalPairEngine.PocketPortalPairState pair = activePortals[i];
                UnicastRpcBus.SendSyncDeployedObject(peerId, pair.PairId, TttShopItemIds.PocketPortal, pair.AnchorA.x, pair.AnchorA.y, pair.AnchorA.z, stateFlag: 1);
                UnicastRpcBus.SendSyncDeployedObject(peerId, pair.PairId, TttShopItemIds.PocketPortal, pair.AnchorB.x, pair.AnchorB.y, pair.AnchorB.z, stateFlag: 2);
            }

            IReadOnlyList<TarFlaskHazardEngine.TarPuddleState> activeTar = TttValheimTwistsRuntime.TarHazards.ActivePuddles;
            for (int i = 0; i < activeTar.Count; i++)
            {
                TarFlaskHazardEngine.TarPuddleState puddle = activeTar[i];
                UnicastRpcBus.SendSyncDeployedObject(peerId, puddle.PuddleId, TttShopItemIds.TarFlask, puddle.Center.x, puddle.Center.y, puddle.Center.z, stateFlag: 1);
                if (puddle.IsIgnited)
                {
                    UnicastRpcBus.SendSyncDeployedObject(peerId, puddle.PuddleId, TttShopItemIds.TarFlask, puddle.Center.x, puddle.Center.y, puddle.Center.z, stateFlag: 2);
                }
            }

            // Never sync Decoy coordinates to non-Traitors; only living Traitor peers receive Decoy visuals.
            if (fsm.TryGetSessionByPeer(peerId, out PlayerSessionState session) &&
                session.IsAlive &&
                session.Role == TttRole.Traitor)
            {
                foreach (ServerDecoyEntry decoy in ServerDecoyEntries.Values)
                {
                    UnicastRpcBus.SendSyncDeployedObject(peerId, decoy.Uid, TttShopItemIds.Decoy, decoy.X, decoy.Y, decoy.Z, stateFlag: 1);
                }
            }
        }

        public static void ResetRoundState()
        {
            PurchaseCounts.Clear();
            ServerDeployedCounts.Clear();
            ServerC4Entries.Clear();
            ServerStationEntries.Clear();
            ServerDecoyEntries.Clear();
            ServerWardEntries.Clear();
            ServerMeadEntries.Clear();
            _riggedArbalestZdos.Clear();
            TeleporterNextReadyBySteamId.Clear();
            HealStationNextAllowedBySteamId.Clear();
            DiscombobulatorLastUseBySteamId.Clear();
            DiscombobulatorRoundUsesBySteamId.Clear();
            TryClearDeployedObjectsSafe();
            LocalOwnsDisguiser = false;
            LocalDisguiserActive = false;
            LocalOwnsDefuser = false;
            LocalOwnsRadar = false;
            LocalOwnsCorpseBag = false;
            KnownRiggedWeaponHints.Clear();
            _nextCrowbarShoveTime = 0f;
            _localFrostCrossbowShotsRemaining = 0;
            _localHasDnaPing = false;
            _localDnaPingRemainingSec = 0f;
            ResetClientSabotageEffects();
            VitalsNormalizationPatches.ResetAllBodyArmor();
        }

        public static void ResetLocalClientState()
        {
            TryClearDeployedObjectsSafe();
            LocalOwnsDisguiser = false;
            LocalDisguiserActive = false;
            LocalOwnsDefuser = false;
            LocalOwnsRadar = false;
            LocalOwnsCorpseBag = false;
            KnownRiggedWeaponHints.Clear();
            _nextCrowbarShoveTime = 0f;
            _localFrostCrossbowShotsRemaining = 0;
            _localHasDnaPing = false;
            _localDnaPingRemainingSec = 0f;
            ResetClientSabotageEffects();
            VitalsNormalizationPatches.LocalHasBodyArmor = false;
            VitalsNormalizationPatches.ResetLocalEffects();
            GameCamera.instance?.ResetTempFOV();
        }

        private static void HandleClientRavenScoutSync(
            bool active,
            float anchorX,
            float anchorY,
            float anchorZ,
            float durationSeconds)
        {
            if (!active || GUIManager.IsHeadless())
            {
                return;
            }

            TryPlayRavenHornCueSafe(anchorX, anchorY, anchorZ);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TryPlayRavenHornCueSafe(float x, float y, float z)
        {
            try
            {
                Vector3 pos = new Vector3(x, y, z);
                TttArsenalRuntime.PlayGadgetCueAt(pos, TttArsenalRuntime.GadgetCueKind.Horn);
                TttValheimTwistsRuntime.SpawnClientSwoopingHuginVisual(pos);
            }
            catch
            {
                // Ignore audio playback errors in headless/test hosts.
            }
        }

        internal static float GetEffectiveWardRadiusMeters()
        {
            float val = TttBalanceConfig.Current?.WardRadiusMeters ?? WardStoneRadiusMeters;
            return float.IsNaN(val) || float.IsInfinity(val) || val <= 0f ? WardStoneRadiusMeters : val;
        }

        internal static float GetEffectiveWardCooldownSec()
        {
            float val = TttBalanceConfig.Current?.WardCooldownSec ?? WardStoneChimeCooldownSeconds;
            return float.IsNaN(val) || float.IsInfinity(val) || val < 0f ? WardStoneChimeCooldownSeconds : val;
        }

        internal static float GetEffectiveMeadHealHp()
        {
            float val = TttBalanceConfig.Current?.MeadHealHp ?? 15f;
            return float.IsNaN(val) || float.IsInfinity(val) || val < 0f ? 15f : val;
        }

        private static bool IsJackalAllowedByBalanceConfig(string itemId)
        {
            TttBalanceData? balance = TttBalanceConfig.Current;
            if (balance != null)
            {
                return balance.IsJackalShopItemAllowed(itemId);
            }

            return JackalAllowedShopItemIds.Contains(itemId);
        }

        private static void HandleClientDnaPing(float x, float y, float z, float remainingSec, bool expired)
        {
            if (expired || remainingSec <= 0f)
            {
                _localHasDnaPing = false;
                _localDnaPingRemainingSec = 0f;
                return;
            }

            _localHasDnaPing = true;
            _localDnaPingPos = new Vector3(x, y, z);
            _localDnaPingRemainingSec = remainingSec;
            _localDnaPingReceivedTime = Time.unscaledTime;
        }

        private static void HandleClientRoundState(RoundStatePacket pkt)
        {
            if (pkt != null && (pkt.Phase == RoundPhase.Wait || pkt.Phase == RoundPhase.Prep))
            {
                ResetLocalClientState();
            }
        }

        private static void HandleClientTraitorHazardHints(int[] trappedCorpseUids, int[] riggedWeaponUids)
        {
            KnownRiggedWeaponHints.Clear();
            if (riggedWeaponUids != null)
            {
                for (int i = 0; i < riggedWeaponUids.Length; i++)
                {
                    KnownRiggedWeaponHints.Add(riggedWeaponUids[i]);
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TryClearDeployedObjectsSafe()
        {
            try
            {
                ClearDeployedObjects();
            }
            catch
            {
                // Ignore in net8.0 unit test host or headless environments.
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ClearDeployedObjects()
        {
            foreach (TttRunicC4Behaviour c4 in ActiveC4ByUid.Values)
            {
                if (c4 != null)
                {
                    UnityEngine.Object.Destroy(c4.gameObject);
                }
            }
            ActiveC4ByUid.Clear();

            foreach (TttHealingStationBehaviour st in ActiveStationsByUid.Values)
            {
                if (st != null)
                {
                    UnityEngine.Object.Destroy(st.gameObject);
                }
            }
            ActiveStationsByUid.Clear();

            foreach (TttDecoyTotemBehaviour dec in ActiveDecoysByUid.Values)
            {
                if (dec != null)
                {
                    UnityEngine.Object.Destroy(dec.gameObject);
                }
            }
            ActiveDecoysByUid.Clear();

            foreach (TttWardStoneBehaviour ward in ActiveWardsByUid.Values)
            {
                if (ward != null)
                {
                    UnityEngine.Object.Destroy(ward.gameObject);
                }
            }
            ActiveWardsByUid.Clear();

            foreach (TttBanquetMeadBehaviour mead in ActiveMeadsByUid.Values)
            {
                if (mead != null)
                {
                    UnityEngine.Object.Destroy(mead.gameObject);
                }
            }
            ActiveMeadsByUid.Clear();

            PendingClientPortalAnchorA.Clear();
            _localPendingPortalAnchorB = false;
            _lastLocalTarThrowTime = -10f;
            TttValheimTwistsRuntime.ClearClientVisuals();

            if (_visualStagingHolder != null)
            {
                UnityEngine.Object.Destroy(_visualStagingHolder);
                _visualStagingHolder = null;
            }

            CloseDefuseModalSafe();
        }

        public static bool ToggleLocalDisguiser()
        {
            if (!LocalOwnsDisguiser)
            {
                return false;
            }

            LocalDisguiserActive = !LocalDisguiserActive;
            Player? local = Player.m_localPlayer;
            if (local != null && ReticleHealthBracketPatches.TryResolveSteamId(local, out ulong localSteamId))
            {
                ReticleHealthBracketPatches.SetPlayerDisguised(localSteamId, LocalDisguiserActive);
            }

            if (ZNet.instance != null && ZRoutedRpc.instance != null)
            {
                UnicastRpcBus.SendToggleDisguiser();
            }

            return LocalDisguiserActive;
        }

        public static bool TryProcessPurchase(
            PlayerSessionState buyer,
            string itemId,
            out ShopItemDef? purchased,
            out string failReason)
        {
            EnsureServerEventsWired();

            purchased = null;
            if (buyer == null)
            {
                failReason = "Invalid buyer session.";
                return false;
            }

            if (!buyer.IsAlive)
            {
                failReason = "Dead players cannot purchase equipment.";
                return false;
            }

            if (RoundStateMachine.Instance.ActiveGameMode != TttGameMode.ClassicTtt &&
                RoundStateMachine.Instance.ActiveGameMode != TttGameMode.JackalHunt)
            {
                failReason = "Equipment shop is only available in Classic TTT or Jackal Hunt.";
                return false;
            }

            if (buyer.Role != TttRole.Traitor &&
                buyer.Role != TttRole.Detective &&
                buyer.Role != TttRole.Jackal)
            {
                failReason = "Only Traitors, Detectives, and Jackals have access to the equipment shop.";
                return false;
            }

            ShopItemDef? item = ResolveShopItem(itemId);
            if (item == null)
            {
                failReason = "Unknown shop item.";
                return false;
            }

            if (!IsItemAvailableForRole(item, buyer.Role))
            {
                failReason = "Your role cannot purchase this item.";
                return false;
            }

            int effectiveCost = item.CreditCost;
            int effectiveMaxPerRound = item.MaxPerRound;
            if (TttEffectiveConfig.TryGetShopOverride(item.ItemId, out ShopItemOverrideEntry overrideEntry) &&
                overrideEntry != null)
            {
                if (!overrideEntry.Enabled)
                {
                    failReason = "This item is disabled by server configuration.";
                    return false;
                }

                if (overrideEntry.CreditCost >= 0)
                {
                    effectiveCost = overrideEntry.CreditCost;
                }

                if (overrideEntry.MaxPerRound >= 0)
                {
                    effectiveMaxPerRound = overrideEntry.MaxPerRound;
                }
            }

            var key = (buyer.SteamId, item.ItemId);
            PurchaseCounts.TryGetValue(key, out int count);
            if (effectiveMaxPerRound > 0 && count >= effectiveMaxPerRound)
            {
                failReason = "Round purchase limit reached for this item.";
                return false;
            }

            if (buyer.Credits < effectiveCost)
            {
                failReason = "Insufficient credits.";
                return false;
            }

            bool isEclipseBlackout = string.Equals(item.ItemId, TttShopItemIds.EclipseBlackout, StringComparison.Ordinal);
            if (isEclipseBlackout)
            {
                if (!RoundStateMachine.Instance.TryTriggerEclipseBlackout(buyer.SteamId, out string eclipseErr))
                {
                    failReason = string.IsNullOrWhiteSpace(eclipseErr)
                        ? "Fenrir Eclipse Blackout cannot be triggered right now."
                        : eclipseErr;
                    return false;
                }
            }

            buyer.Credits -= effectiveCost;
            PurchaseCounts[key] = count + 1;

            ApplyServerPurchaseFlags(buyer, item.ItemId);

            if (buyer.PeerId != 0)
            {
                TrySendShopPurchaseNetworkSafe(buyer.PeerId, item, buyer.Credits, grantItem: !isEclipseBlackout);
            }

            purchased = item;
            failReason = string.Empty;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TrySendShopPurchaseNetworkSafe(long peerId, ShopItemDef item, int remainingCredits, bool grantItem)
        {
            if (ZNet.instance != null && ZRoutedRpc.instance != null && peerId != 0)
            {
                if (grantItem)
                {
                    UnicastRpcBus.SendGrantShopItem(peerId, item.PrefabName);
                }

                UnicastRpcBus.SendCreditUpdate(peerId, remainingCredits, $"PURCHASE:{item.ItemId}");
            }
        }

        internal static ShopItemDef? ResolveShopItem(string? itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId))
            {
                return null;
            }

            ShopItemDef? found = VikingArsenalFactory.FindShopItem(itemId!);
            if (found != null)
            {
                return found;
            }

            if (string.Equals(itemId, TttShopItemIds.EclipseBlackout, StringComparison.Ordinal))
            {
                return EclipseBlackoutItemDef;
            }

            return null;
        }

        public static bool IsItemAvailableForRole(ShopItemDef? item, TttRole role)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.ItemId))
            {
                return false;
            }

            switch (role)
            {
                case TttRole.Traitor:
                    return item.Restriction == ShopRoleRestriction.TraitorOnly ||
                           item.Restriction == ShopRoleRestriction.TraitorOrDetective;

                case TttRole.Detective:
                    return item.Restriction == ShopRoleRestriction.DetectiveOnly ||
                           item.Restriction == ShopRoleRestriction.TraitorOrDetective;

                case TttRole.Jackal:
                    return IsJackalAllowedByBalanceConfig(item.ItemId);

                default:
                    return false;
            }
        }

        private static void ApplyServerPurchaseFlags(PlayerSessionState buyer, string itemId)
        {
            switch (itemId)
            {
                case TttShopItemIds.BodyArmor:
                    buyer.HasBodyArmor = true;
                    buyer.ShadowArmor = Math.Max(0f, RoundStateMachine.Instance.Settings.BodyArmorValue);
                    break;

                case TttShopItemIds.Disguiser:
                    buyer.HasDisguiser = true;
                    buyer.DisguiserActive = true;
                    RoundStateMachine.Instance.BroadcastDisguiserSyncFiltered(buyer.SteamId, true, includeProximityNonTraitors: true);
                    break;

                case TttShopItemIds.Binoculars:
                    buyer.HasBinoculars = true;
                    break;

                case TttShopItemIds.AssassinDagger:
                    buyer.HasAssassinDagger = true;
                    break;

                case TttShopItemIds.DnaScanner:
                    buyer.HasDnaScanner = true;
                    break;

                case TttShopItemIds.Radar:
                    buyer.HasRadar = true;
                    buyer.NextRadarPingWorldTime = 0f;
                    break;

                case TttShopItemIds.Defuser:
                    buyer.HasDefuser = true;
                    break;

                case TttShopItemIds.FlareGun:
                    buyer.HasFlareGun = true;
                    break;

                case TttShopItemIds.MisfireCrossbow:
                    buyer.HasMisfireCrossbow = true;
                    break;

                case TttShopItemIds.CorpseBag:
                    buyer.HasCorpseBag = true;
                    break;

                case TttShopItemIds.CorpseMine:
                    buyer.HasCorpseMine = true;
                    break;

                case TttShopItemIds.Harpoon:
                    buyer.HasHarpoon = true;
                    break;

                case TttShopItemIds.GoldenCrossbow:
                    buyer.HasGoldenCrossbow = true;
                    break;

                case TttShopItemIds.FrostCrossbow:
                    buyer.HasFrostCrossbow = true;
                    buyer.FrostCrossbowShotsRemaining = 2;
                    break;

                case TttShopItemIds.Teleporter:
                    buyer.TeleporterCharges = 3;
                    break;

                case TttShopItemIds.OdinRavenHorn:
                {
                    int ravenUses = TttBalanceConfig.Current?.RavenUses ?? 2;
                    buyer.RavenHornUsesRemaining = Math.Max(1, ravenUses);
                    break;
                }

                case TttShopItemIds.PocketPortal:
                    buyer.HasPocketPortal = true;
                    buyer.PocketPortalAnchorsPlaced = 0;
                    break;

                case TttShopItemIds.TarFlask:
                    buyer.HasTarFlask = true;
                    break;

                case TttShopItemIds.FramingVial:
                    buyer.HasFramingVial = true;
                    break;

                case TttWeaponIds.Discombobulator:
                    GrantDiscombobulatorCharge(buyer, 1);
                    break;
            }
        }

        public static bool IsRoleAllowed(TttRole role, ShopRoleRestriction restriction)
        {
            return restriction switch
            {
                ShopRoleRestriction.TraitorOnly => role == TttRole.Traitor,
                ShopRoleRestriction.DetectiveOnly => role == TttRole.Detective,
                ShopRoleRestriction.TraitorOrDetective => role == TttRole.Traitor || role == TttRole.Detective,
                _ => false
            };
        }

        public static void GrantItemToLocalPlayer(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName))
            {
                return;
            }

            if (string.Equals(prefabName, TttShopItemIds.EclipseBlackout, StringComparison.Ordinal))
            {
                return;
            }

            if (string.Equals(prefabName, TttShopItemIds.BodyArmor, StringComparison.Ordinal))
            {
                VitalsNormalizationPatches.LocalHasBodyArmor = true;
                float armorVal = Mathf.Max(0f, TttEffectiveConfig.Current.BodyArmorValue);
                Player.m_localPlayer?.Message(MessageHud.MessageType.Center, $"Body Armor Equipped (+{armorVal:0} Armor)");
                return;
            }

            if (string.Equals(prefabName, TttShopItemIds.Disguiser, StringComparison.Ordinal))
            {
                LocalOwnsDisguiser = true;
                LocalDisguiserActive = true;
                string disgKey = TttConfig.Instance?.DisguiserKey.Value ?? "B";
                if (Player.m_localPlayer != null)
                {
                    if (ReticleHealthBracketPatches.TryResolveSteamId(Player.m_localPlayer, out ulong sid))
                    {
                        ReticleHealthBracketPatches.SetPlayerDisguised(sid, true);
                    }
                    Player.m_localPlayer.Message(MessageHud.MessageType.Center, $"Disguiser Acquired (Press {disgKey} to toggle)");
                }

                return;
            }

            if (string.Equals(prefabName, TttShopItemIds.Radar, StringComparison.Ordinal))
            {
                LocalOwnsRadar = true;
                int radarSec = Mathf.RoundToInt(TttEffectiveConfig.Current.RadarIntervalSeconds);
                Player.m_localPlayer?.Message(MessageHud.MessageType.Center, $"Odin's Raven Radar Active ({radarSec}s pulses)");
                return;
            }

            if (string.Equals(prefabName, TttShopItemIds.Defuser, StringComparison.Ordinal))
            {
                LocalOwnsDefuser = true;
                Player.m_localPlayer?.Message(MessageHud.MessageType.Center, "Runic Wire Defuser Acquired (100% Safe C4 Disarm)");
                return;
            }

            if (string.Equals(prefabName, TttShopItemIds.CorpseBag, StringComparison.Ordinal))
            {
                LocalOwnsCorpseBag = true;
                string bagKey = TttConfig.Instance?.CorpseBagKey.Value ?? "J";
                Player.m_localPlayer?.Message(MessageHud.MessageType.Center, $"Hel's Shroud Body Bag Acquired (Press {bagKey} on corpse)");
                return;
            }

            Player? local = Player.m_localPlayer;
            ObjectDB? db = ObjectDB.instance;
            if (local == null || db == null)
            {
                return;
            }

            string resolvedPrefabName = prefabName;
            int grantCount = 1;
            bool hasExplicitCount = false;
            int colonIdx = prefabName.IndexOf(':');
            if (colonIdx > 0 && colonIdx + 1 < prefabName.Length)
            {
                string rawCount = prefabName.Substring(colonIdx + 1);
                if (int.TryParse(rawCount, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int parsedCount) &&
                    parsedCount > 0)
                {
                    resolvedPrefabName = prefabName.Substring(0, colonIdx);
                    grantCount = Mathf.Clamp(parsedCount, 1, 100);
                    hasExplicitCount = true;
                }
            }

            GameObject? prefab = db.GetItemPrefab(resolvedPrefabName);
            if (prefab == null)
            {
                return;
            }

            Inventory? inv = local.GetInventory();
            if (inv == null)
            {
                return;
            }

            bool isGoldenMutator = (TttHudOverlay.CurrentRoundState.ActiveMutators & RoundMutator.GoldenCrossbowsOnly) != 0;

            // Avoid duplicating an extra single bolt when RoundStateMachine sends bare "BoltBone"
            // alongside InstagibCrossbow in GoldenCrossbowsOnly (which already grants 24 starter bolts).
            if (string.Equals(resolvedPrefabName, "BoltBone", StringComparison.Ordinal) &&
                !hasExplicitCount &&
                isGoldenMutator &&
                CountInventoryItemsByPrefab(inv, "BoltBone") >= GoldenCrossbowsOnlyStarterBolts)
            {
                return;
            }

            if (string.Equals(resolvedPrefabName, TttWeaponIds.DraugrClaws, StringComparison.Ordinal))
            {
                List<ItemDrop.ItemData> existingItems = inv.GetAllItems();
                for (int i = existingItems.Count - 1; i >= 0; i--)
                {
                    ItemDrop.ItemData existing = existingItems[i];
                    if (existing == null)
                    {
                        continue;
                    }

                    string? dropName = existing.m_dropPrefab != null ? existing.m_dropPrefab.name : null;
                    bool isBlockedType = existing.m_shared != null &&
                                         (existing.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Ammo ||
                                          existing.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Bow);
                    if (SilentDeathPatches.IsInfectedBlockedWeaponPrefab(dropName) || isBlockedType)
                    {
                        local.UnequipItem(existing, triggerEquipEffects: false);
                        inv.RemoveItem(existing);
                    }
                }
            }

            bool droppedPrimaryAtFeet = !TryAddOrDropAtFeet(local, inv, prefab, grantCount);

            if (!droppedPrimaryAtFeet && string.Equals(resolvedPrefabName, TttWeaponIds.DraugrClaws, StringComparison.Ordinal))
            {
                List<ItemDrop.ItemData> afterAdd = inv.GetAllItems();
                for (int i = 0; i < afterAdd.Count; i++)
                {
                    ItemDrop.ItemData item = afterAdd[i];
                    if (item?.m_dropPrefab != null &&
                        string.Equals(item.m_dropPrefab.name, TttWeaponIds.DraugrClaws, StringComparison.OrdinalIgnoreCase))
                    {
                        local.EquipItem(item, triggerEquipEffects: false);
                        break;
                    }
                }
            }

            // Grant matched ammunition so purchased/mode ranged items are immediately usable.
            bool droppedAmmoAtFeet = false;
            if (string.Equals(resolvedPrefabName, TttShopItemIds.SilencedBow, StringComparison.Ordinal))
            {
                GameObject? arrowPrefab = db.GetItemPrefab("ArrowWood");
                if (arrowPrefab != null)
                {
                    droppedAmmoAtFeet = !TryAddOrDropAtFeet(local, inv, arrowPrefab, 24);
                }
            }
            else if (string.Equals(resolvedPrefabName, TttShopItemIds.GoldenCrossbow, StringComparison.Ordinal))
            {
                GameObject? boltPrefab = db.GetItemPrefab("BoltBone");
                if (boltPrefab != null)
                {
                    int bolts = isGoldenMutator ? GoldenCrossbowsOnlyStarterBolts : 1;
                    droppedAmmoAtFeet = !TryAddOrDropAtFeet(local, inv, boltPrefab, bolts);
                }
            }
            else if (string.Equals(resolvedPrefabName, TttShopItemIds.FrostCrossbow, StringComparison.Ordinal))
            {
                _localFrostCrossbowShotsRemaining = 2;
                GameObject? boltPrefab = db.GetItemPrefab("BoltBone");
                if (boltPrefab != null)
                {
                    droppedAmmoAtFeet = !TryAddOrDropAtFeet(local, inv, boltPrefab, 2);
                }
            }
            else if (string.Equals(resolvedPrefabName, "TTT_Arbalest", StringComparison.Ordinal))
            {
                GameObject? boltPrefab = db.GetItemPrefab("BoltBone");
                if (boltPrefab != null)
                {
                    int bolts = isGoldenMutator ? GoldenCrossbowsOnlyStarterBolts : 8;
                    droppedAmmoAtFeet = !TryAddOrDropAtFeet(local, inv, boltPrefab, bolts);
                }
            }
            else if (string.Equals(resolvedPrefabName, TttWeaponIds.MurderCrossbow, StringComparison.Ordinal))
            {
                GameObject? boltPrefab = db.GetItemPrefab("BoltBone");
                if (boltPrefab != null)
                {
                    int bolts = isGoldenMutator ? GoldenCrossbowsOnlyStarterBolts : 12;
                    droppedAmmoAtFeet = !TryAddOrDropAtFeet(local, inv, boltPrefab, bolts);
                }
            }
            else if (string.Equals(resolvedPrefabName, TttWeaponIds.InstagibCrossbow, StringComparison.Ordinal))
            {
                GameObject? boltPrefab = db.GetItemPrefab("BoltBone");
                if (boltPrefab != null)
                {
                    int bolts = isGoldenMutator ? GoldenCrossbowsOnlyStarterBolts : 24;
                    droppedAmmoAtFeet = !TryAddOrDropAtFeet(local, inv, boltPrefab, bolts);
                }
            }

            if (droppedPrimaryAtFeet || droppedAmmoAtFeet)
            {
                const string fullWarning = "Inventory full — item dropped at your feet!";
                local.Message(MessageHud.MessageType.Center, fullWarning);
                TttHudOverlay.NotifyToast(fullWarning, 4.0f);
                return;
            }

            ShopItemDef? def = VikingArsenalFactory.FindShopItem(resolvedPrefabName);
            string displayName = def != null
                ? def.DisplayName
                : (string.Equals(resolvedPrefabName, "BoltBone", StringComparison.Ordinal) ? "Bone Bolts" : resolvedPrefabName);
            string receivedMsg = grantCount > 1 ? $"+{grantCount} {displayName}" : $"Received {displayName}";
            local.Message(MessageHud.MessageType.Center, receivedMsg);
        }

        private static bool TryAddOrDropAtFeet(Player local, Inventory inv, GameObject prefab, int amount)
        {
            int count = Mathf.Max(1, amount);
            if ((inv.HaveEmptySlot() || inv.CanAddItem(prefab, count)) && inv.AddItem(prefab, count))
            {
                return true;
            }

            DropPrefabAtPlayerFeet(local, prefab, count);
            return false;
        }

        private static void DropPrefabAtPlayerFeet(Player local, GameObject prefab, int amount)
        {
            ItemDrop? template = prefab.GetComponent<ItemDrop>();
            if (template == null || template.m_itemData == null)
            {
                return;
            }

            ItemDrop.ItemData clone = template.m_itemData.Clone();
            clone.m_dropPrefab = prefab;
            Vector3 dropPos = local.transform.position + local.transform.forward * 0.65f + Vector3.up * 0.45f;
            ItemDrop? spawned = ItemDrop.DropItem(clone, Mathf.Max(1, amount), dropPos, local.transform.rotation);
            if (spawned != null && spawned.m_nview != null && spawned.m_nview.IsValid())
            {
                spawned.m_nview.GetZDO()?.Set(TttZdoKeys.RoundDynamicTag, SilentDeathPatches.LocalRoundId);
            }
        }

        private static int CountInventoryItemsByPrefab(Inventory inv, string prefabName)
        {
            int total = 0;
            List<ItemDrop.ItemData> items = inv.GetAllItems();
            for (int i = 0; i < items.Count; i++)
            {
                ItemDrop.ItemData item = items[i];
                if (item?.m_dropPrefab == null)
                {
                    continue;
                }

                string raw = item.m_dropPrefab.name;
                if (raw.EndsWith("(Clone)", StringComparison.Ordinal))
                {
                    raw = raw.Substring(0, raw.Length - 7).Trim();
                }

                if (string.Equals(raw, prefabName, StringComparison.OrdinalIgnoreCase))
                {
                    total += Math.Max(1, item.m_stack);
                }
            }

            return total;
        }

        public static void ConsumeLocalFrostCrossbowShot(Player shooter, ItemDrop.ItemData weapon)
        {
            if (shooter == null || weapon == null)
            {
                return;
            }

            if (_localFrostCrossbowShotsRemaining <= 0)
            {
                _localFrostCrossbowShotsRemaining = 2;
            }

            _localFrostCrossbowShotsRemaining--;
            if (_localFrostCrossbowShotsRemaining <= 0)
            {
                _localFrostCrossbowShotsRemaining = 0;
                Inventory? inv = shooter.GetInventory();
                if (inv != null)
                {
                    shooter.UnequipItem(weapon, triggerEquipEffects: false);
                    inv.RemoveOneItem(weapon);
                }
            }
        }

        public static void NotifyLocalFrostCrossbowHit(ulong targetSteamId, Vector3 hitPoint)
        {
            if (targetSteamId == 0UL || ZNet.instance == null || ZRoutedRpc.instance == null)
            {
                return;
            }

            UnicastRpcBus.SendDeployShopObject(
                FrostCryoHitPrefix + targetSteamId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                hitPoint.x,
                hitPoint.y,
                hitPoint.z);
        }

        internal static float ClampC4FuseSeconds(float requestedSeconds, float minSeconds, float maxSeconds)
        {
            float safeMin = (float.IsNaN(minSeconds) || float.IsInfinity(minSeconds) || minSeconds < 10f)
                ? 30f
                : minSeconds;
            float safeMax = (float.IsNaN(maxSeconds) || float.IsInfinity(maxSeconds) || maxSeconds < safeMin)
                ? Math.Max(safeMin, 60f)
                : maxSeconds;
            float safeReq = (float.IsNaN(requestedSeconds) || float.IsInfinity(requestedSeconds) || requestedSeconds <= 0f)
                ? C4FuseSeconds
                : requestedSeconds;

            if (safeReq < safeMin) return safeMin;
            if (safeReq > safeMax) return safeMax;
            return safeReq;
        }

        private static void HandleServerViolentOrCorpseAction(float x, float y, float z, string reason)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ServerWardEntries.Count == 0)
            {
                return;
            }

            RoundStateMachine fsm = RoundStateMachine.Instance;
            if (fsm.CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            float now = (float)ZNet.instance.GetTimeSeconds();
            float wardRadius = GetEffectiveWardRadiusMeters();
            float wardCooldown = GetEffectiveWardCooldownSec();
            string cleanReason = string.IsNullOrWhiteSpace(reason) ? "Disturbance" : reason;

            foreach (ServerWardEntry ward in ServerWardEntries.Values)
            {
                if (now < ward.NextChimeWorldTime)
                {
                    continue;
                }

                if (!ValidateDeployDistance(x, y, z, ward.X, ward.Y, ward.Z, wardRadius))
                {
                    continue;
                }

                ward.NextChimeWorldTime = now + wardCooldown;
                UnicastRpcBus.SendSyncDeployedObjectAll(ward.Uid, TttShopItemIds.WardStone, ward.X, ward.Y, ward.Z, stateFlag: 2);

                var ping = new WardPingPacket
                {
                    WardUid = ward.Uid,
                    X = ward.X,
                    Y = ward.Y,
                    Z = ward.Z,
                    Reason = cleanReason
                };

                foreach (PlayerSessionState s in fsm.Sessions.Values)
                {
                    if (s.IsAlive && s.Role == TttRole.Detective && !s.IsBot && s.PeerId != 0L)
                    {
                        UnicastRpcBus.SendWardPing(s.PeerId, ping);
                    }
                }
            }
        }

        public static void SpawnRoundBanquetMeads(ArenaDefinition? arena, float centerX, float elevationY, float centerZ)
        {
            if (arena == null || ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            RoundStateMachine fsm = RoundStateMachine.Instance;
            if (!fsm.Settings.EnableMeadHallFeast)
            {
                return;
            }

            if (fsm.ActiveGameMode != TttGameMode.ClassicTtt && fsm.ActiveGameMode != TttGameMode.JackalHunt)
            {
                return;
            }

            if (ServerMeadEntries.Count > 0)
            {
                return;
            }

            var candidates = new List<Vector3>(arena.WeaponSpawns.Count + arena.PlayerSpawns.Count);
            for (int i = 0; i < arena.WeaponSpawns.Count; i++)
            {
                LootMarkerDef m = arena.WeaponSpawns[i];
                candidates.Add(new Vector3(centerX + m.X, elevationY + m.Y, centerZ + m.Z));
            }

            for (int i = 0; i < arena.PlayerSpawns.Count; i++)
            {
                ArenaSpawnDef s = arena.PlayerSpawns[i];
                candidates.Add(new Vector3(centerX + s.X, elevationY + s.Y, centerZ + s.Z));
            }

            if (candidates.Count == 0)
            {
                return;
            }

            // Pick up to 2 well-spaced floor-supported positions across the arena.
            var chosen = new List<Vector3>(2);
            int firstIdx = UnityEngine.Random.Range(0, candidates.Count);
            chosen.Add(SnapMeadToFloorSafe(candidates[firstIdx]));

            if (candidates.Count > 1)
            {
                Vector3 firstPos = chosen[0];
                int bestSecondIdx = -1;
                float bestSecondDistSq = -1f;
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (i == firstIdx)
                    {
                        continue;
                    }

                    float dSq = (candidates[i] - firstPos).sqrMagnitude;
                    if (dSq >= 100f && (bestSecondIdx < 0 || UnityEngine.Random.value < 0.35f))
                    {
                        bestSecondIdx = i;
                        bestSecondDistSq = dSq;
                    }
                    else if (bestSecondIdx < 0 && dSq > bestSecondDistSq)
                    {
                        bestSecondDistSq = dSq;
                        bestSecondIdx = i;
                    }
                }

                if (bestSecondIdx >= 0)
                {
                    chosen.Add(SnapMeadToFloorSafe(candidates[bestSecondIdx]));
                }
            }

            for (int i = 0; i < chosen.Count; i++)
            {
                Vector3 p = chosen[i];
                int uid = _nextDeployUid++;
                ServerMeadEntries[uid] = new ServerMeadEntry
                {
                    Uid = uid,
                    X = p.x,
                    Y = p.y,
                    Z = p.z,
                    IsPoisoned = false,
                    BrewerSteamId = 0UL
                };

                UnicastRpcBus.SendSyncDeployedObjectAll(uid, BanquetMeadItemId, p.x, p.y, p.z, stateFlag: 1);
            }
        }

        private static Vector3 SnapMeadToFloorSafe(Vector3 candidate)
        {
            try
            {
                Vector3 origin = candidate + Vector3.up * 1.2f;
                if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 4.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    return hit.point + Vector3.up * 0.08f;
                }
            }
            catch
            {
                // Fallback to marker position if physics scene is unavailable.
            }

            return candidate;
        }

        private static void HandleServerDeployShopObject(ulong senderSteamId, string itemId, float x, float y, float z)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            RoundStateMachine fsm = RoundStateMachine.Instance;
            bool isPostPvp = fsm.CurrentPhase == RoundPhase.Post && fsm.Settings.PostRoundPvpEnabled;
            if (fsm.CurrentPhase != RoundPhase.Active && !isPostPvp)
            {
                return;
            }

            if (!fsm.TryGetSession(senderSteamId, out PlayerSessionState sender) || !sender.IsAlive)
            {
                return;
            }

            // Discombobulator knockback impulse broadcast + server shove attribution for void falls.
            if (string.Equals(itemId, DiscombobulatorBlastItemId, StringComparison.Ordinal))
            {
                HandleServerDiscombobulatorBlast(sender, x, y, z, (float)ZNet.instance.GetTimeSeconds(), broadcastNetwork: true);
                return;
            }

            // Frost Cryo-Taser hit: server-verified 2-shot charge decrement + LOS & proximity validation + 4.0s 60% slow.
            if (itemId.StartsWith(FrostCryoHitPrefix, StringComparison.Ordinal))
            {
                if (!sender.HasFrostCrossbow || sender.FrostCrossbowShotsRemaining <= 0)
                {
                    return;
                }

                string rawTarget = itemId.Substring(FrostCryoHitPrefix.Length);
                if (!ulong.TryParse(rawTarget, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out ulong targetSteamId) ||
                    targetSteamId == 0UL ||
                    targetSteamId == senderSteamId)
                {
                    return;
                }

                if (!fsm.TryGetSession(targetSteamId, out PlayerSessionState target) || !target.IsAlive)
                {
                    return;
                }

                if (!ValidateDeployDistance(sender.LastX, sender.LastY, sender.LastZ, target.LastX, target.LastY, target.LastZ, FrostCrossbowMaxRangeMeters))
                {
                    return;
                }

                bool hitNearTarget =
                    ValidateDeployDistance(x, y, z, target.LastX, target.LastY + 1.0f, target.LastZ, FrostCrossbowHitProximityMeters) ||
                    ValidateDeployDistance(x, y, z, target.LastX, target.LastY, target.LastZ, FrostCrossbowHitProximityMeters);
                if (!hitNearTarget)
                {
                    return;
                }

                if (!HasServerLineOfSight(
                    new Vector3(sender.LastX, sender.LastY + 1.5f, sender.LastZ),
                    new Vector3(target.LastX, target.LastY + 1.1f, target.LastZ)))
                {
                    return;
                }

                sender.FrostCrossbowShotsRemaining--;
                if (sender.FrostCrossbowShotsRemaining <= 0)
                {
                    sender.FrostCrossbowShotsRemaining = 0;
                    sender.HasFrostCrossbow = false;
                }

                float nowCryo = (float)ZNet.instance.GetTimeSeconds();
                target.CryoSlowUntil = Math.Max(target.CryoSlowUntil, nowCryo + FrostCrossbowSlowDurationSeconds);

                if (target.IsBot || target.PeerId < 0)
                {
                    TttBotManager.Instance.ApplyCryoSlowToBot(target.SteamId, FrostCrossbowSlowDurationSeconds);
                }
                else if (target.PeerId != 0)
                {
                    UnicastRpcBus.SendSyncDeployedObject(target.PeerId, 0, TttShopItemIds.FrostCrossbow, x, y, z, stateFlag: 4);
                }
                return;
            }

            if (fsm.CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            // Special interaction paths for deployed world objects (decoy shatter).
            if (string.Equals(itemId, DecoyDestroyItemId, StringComparison.Ordinal))
            {
                HandleServerDestroyDecoy(sender, Mathf.RoundToInt(x));
                return;
            }

            float requestedC4Fuse = C4FuseSeconds;
            string canonicalItemId = itemId;
            if (itemId.StartsWith(TttShopItemIds.RunicC4 + ":", StringComparison.Ordinal))
            {
                canonicalItemId = TttShopItemIds.RunicC4;
                string rawFuse = itemId.Substring(TttShopItemIds.RunicC4.Length + 1);
                if (float.TryParse(rawFuse, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float parsedFuse))
                {
                    requestedC4Fuse = parsedFuse;
                }
            }

            bool isC4 = string.Equals(canonicalItemId, TttShopItemIds.RunicC4, StringComparison.Ordinal);
            bool isStation = string.Equals(canonicalItemId, TttShopItemIds.HealingStation, StringComparison.Ordinal);
            bool isDecoy = string.Equals(canonicalItemId, TttShopItemIds.Decoy, StringComparison.Ordinal);
            bool isMisfire = string.Equals(canonicalItemId, TttShopItemIds.MisfireCrossbow, StringComparison.Ordinal);
            bool isWardStone = string.Equals(canonicalItemId, TttShopItemIds.WardStone, StringComparison.Ordinal);
            bool isPoisonedMead = string.Equals(canonicalItemId, TttShopItemIds.PoisonedMead, StringComparison.Ordinal);
            if (!isC4 && !isStation && !isDecoy && !isMisfire && !isWardStone && !isPoisonedMead)
            {
                return;
            }

            if (!ValidateDeployDistance(sender.LastX, sender.LastY, sender.LastZ, x, y, z, DeployMaxDistanceMeters))
            {
                return;
            }

            var key = (senderSteamId, canonicalItemId);
            PurchaseCounts.TryGetValue(key, out int purchasedCount);
            ServerDeployedCounts.TryGetValue(key, out int deployedCount);
            if (deployedCount >= purchasedCount)
            {
                return;
            }

            ServerDeployedCounts[key] = deployedCount + 1;
            int uid = _nextDeployUid++;

            if (isC4)
            {
                float now = (float)ZNet.instance.GetTimeSeconds();
                float clampedFuse = ClampC4FuseSeconds(
                    requestedC4Fuse,
                    fsm.Settings.C4FuseMinSeconds,
                    fsm.Settings.C4FuseMaxSeconds);
                int fuseFlag = Mathf.Max(10, Mathf.RoundToInt(clampedFuse));

                ServerC4Entries[uid] = new ServerC4Entry
                {
                    Uid = uid,
                    X = x,
                    Y = y,
                    Z = z,
                    ExpireWorldTime = now + clampedFuse,
                    OwnerSteamId = senderSteamId,
                    SafeWireIndex = NextSecureWireIndex()
                };

                UnicastRpcBus.SendSyncDeployedObjectAll(uid, TttShopItemIds.RunicC4, x, y, z, stateFlag: fuseFlag);
            }
            else if (isStation)
            {
                float stationPoolHp = Math.Max(10f, fsm.Settings.HealingStationPoolHp);
                ServerStationEntries[uid] = new ServerStationEntry
                {
                    Uid = uid,
                    X = x,
                    Y = y,
                    Z = z,
                    RemainingPool = stationPoolHp
                };

                UnicastRpcBus.SendSyncDeployedObjectAll(uid, TttShopItemIds.HealingStation, x, y, z, stateFlag: Mathf.RoundToInt(stationPoolHp));
            }
            else if (isDecoy)
            {
                HandleServerPlaceDecoy(senderSteamId, uid, x, y, z);
            }
            else if (isMisfire)
            {
                sender.HasMisfireCrossbow = false;
                SpawnServerRiggedArbalest(senderSteamId, x, y, z);
            }
            else if (isWardStone)
            {
                ServerWardEntries[uid] = new ServerWardEntry
                {
                    Uid = uid,
                    OwnerSteamId = senderSteamId,
                    X = x,
                    Y = y,
                    Z = z,
                    NextChimeWorldTime = 0f
                };

                UnicastRpcBus.SendSyncDeployedObjectAll(uid, TttShopItemIds.WardStone, x, y, z, stateFlag: 1);
            }
            else if (isPoisonedMead)
            {
                HandleServerDeployPoisonedMead(sender, uid, x, y, z);
            }
        }

        private static void HandleServerDeployPoisonedMead(PlayerSessionState sender, int newUid, float x, float y, float z)
        {
            ServerMeadEntry? nearestUnpoisoned = null;
            double bestDistSq = (double)BanquetMeadInteractRangeMeters * BanquetMeadInteractRangeMeters + 1e-4;

            foreach (ServerMeadEntry entry in ServerMeadEntries.Values)
            {
                if (entry.IsPoisoned)
                {
                    continue;
                }

                double dx = (double)entry.X - x;
                double dy = (double)entry.Y - y;
                double dz = (double)entry.Z - z;
                double distSq = dx * dx + dy * dy + dz * dz;
                if (distSq <= bestDistSq)
                {
                    bestDistSq = distSq;
                    nearestUnpoisoned = entry;
                }
            }

            if (nearestUnpoisoned == null)
            {
                bestDistSq = (double)BanquetMeadInteractRangeMeters * BanquetMeadInteractRangeMeters + 1e-4;
                foreach (ServerMeadEntry entry in ServerMeadEntries.Values)
                {
                    if (entry.IsPoisoned)
                    {
                        continue;
                    }

                    double dx = (double)entry.X - sender.LastX;
                    double dy = (double)entry.Y - sender.LastY;
                    double dz = (double)entry.Z - sender.LastZ;
                    double distSq = dx * dx + dy * dy + dz * dz;
                    if (distSq <= bestDistSq)
                    {
                        bestDistSq = distSq;
                        nearestUnpoisoned = entry;
                    }
                }
            }

            if (nearestUnpoisoned != null)
            {
                // Covertly poison the existing tankard with zero visual or ZDO change!
                nearestUnpoisoned.IsPoisoned = true;
                nearestUnpoisoned.BrewerSteamId = sender.SteamId;
                if (sender.PeerId != 0L)
                {
                    UnicastRpcBus.SendReceiveChat(
                        sender.PeerId,
                        ChatChannel.System,
                        "Venom",
                        0,
                        "You covertly laced the Banquet Mead with Loki's venom (8s delay).");
                }
                return;
            }

            ServerMeadEntries[newUid] = new ServerMeadEntry
            {
                Uid = newUid,
                X = x,
                Y = y,
                Z = z,
                IsPoisoned = true,
                BrewerSteamId = sender.SteamId
            };

            UnicastRpcBus.SendSyncDeployedObjectAll(newUid, BanquetMeadItemId, x, y, z, stateFlag: 1);
            if (sender.PeerId != 0L)
            {
                UnicastRpcBus.SendReceiveChat(
                    sender.PeerId,
                    ChatChannel.System,
                    "Venom",
                    0,
                    "You placed a venom-laced Banquet Mead tankard (identical to arena mead).");
            }
        }

        /// <summary>
        /// Server-authoritative Discombobulator blast processor requiring server-tracked ownership charges.
        /// Pure-C# compatible when broadcastNetwork is false.
        /// </summary>
        internal static bool HandleServerDiscombobulatorBlast(
            PlayerSessionState? sender,
            float x,
            float y,
            float z,
            float nowBlast,
            bool broadcastNetwork = true)
        {
            if (sender == null || !sender.IsAlive || sender.DiscombobulatorCharges <= 0)
            {
                return false;
            }

            RoundStateMachine fsm = RoundStateMachine.Instance;
            float lastUse = DiscombobulatorLastUseBySteamId.TryGetValue(sender.SteamId, out float prevUse) ? prevUse : -100f;
            int roundUses = DiscombobulatorRoundUsesBySteamId.TryGetValue(sender.SteamId, out int prevUses) ? prevUses : 0;

            if (!CanUseDiscombobulatorBlast(
                    sender.Role,
                    fsm.ActiveGameMode,
                    fsm.ActiveMutators,
                    nowBlast,
                    lastUse,
                    roundUses))
            {
                return false;
            }

            if (!ValidateDeployDistance(sender.LastX, sender.LastY, sender.LastZ, x, y, z, DiscombobulatorMaxThrowRangeMeters))
            {
                return false;
            }

            sender.DiscombobulatorCharges--;
            DiscombobulatorLastUseBySteamId[sender.SteamId] = nowBlast;
            DiscombobulatorRoundUsesBySteamId[sender.SteamId] = roundUses + 1;

            foreach (PlayerSessionState s in fsm.Sessions.Values)
            {
                if (!s.IsAlive || s.SteamId == sender.SteamId)
                {
                    continue;
                }

                if (ValidateDeployDistance(s.LastX, s.LastY, s.LastZ, x, y, z, VikingArsenalFactory.DiscombobulatorRadiusMeters))
                {
                    s.LastDamagedBySteamId = sender.SteamId;
                    s.LastDamagedWorldTime = nowBlast;
                    s.LastDamagedWeapon = "Discombobulator";
                }
            }

            if (broadcastNetwork)
            {
                BroadcastDiscombobulatorBlastSafe(x, y, z);
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BroadcastDiscombobulatorBlastSafe(float x, float y, float z)
        {
            UnicastRpcBus.SendSyncDeployedObjectAll(0, TttWeaponIds.Discombobulator, x, y, z, stateFlag: 1);
        }

        private static void HandleServerPlaceDecoy(ulong senderSteamId, int uid, float x, float y, float z)
        {
            ServerDecoyEntries[uid] = new ServerDecoyEntry
            {
                Uid = uid,
                OwnerSteamId = senderSteamId,
                X = x,
                Y = y,
                Z = z
            };

            RoundStateMachine.Instance.RegisterDecoy(senderSteamId, uid, x, y, z);

            // Zero-Leak: ONLY send Decoy coordinates to living Traitor peers (never broadcast to Innocents/Detectives).
            SendDecoySyncToTraitors(uid, x, y, z, stateFlag: 1, livingOnly: true);
        }

        private static void SendDecoySyncToTraitors(int uid, float x, float y, float z, int stateFlag, bool livingOnly)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null)
            {
                return;
            }

            foreach (PlayerSessionState s in RoundStateMachine.Instance.Sessions.Values)
            {
                if (s.Role != TttRole.Traitor || s.IsBot || s.PeerId <= 0L)
                {
                    continue;
                }

                if (livingOnly && !s.IsAlive)
                {
                    continue;
                }

                UnicastRpcBus.SendSyncDeployedObject(s.PeerId, uid, TttShopItemIds.Decoy, x, y, z, stateFlag);
            }
        }

        private static void SpawnServerRiggedArbalest(ulong planterSteamId, float x, float y, float z)
        {
            ZNetScene? scene = ZNetScene.instance;
            if (scene == null)
            {
                return;
            }

            GameObject? arbalestPrefab = scene.GetPrefab("TTT_Arbalest");
            if (arbalestPrefab == null)
            {
                return;
            }

            Vector3 spawnPos = new Vector3(x, y + 0.35f, z);
            Quaternion spawnRot = Quaternion.Euler(0f, (float)(planterSteamId % 360UL), 0f);
            GameObject spawned = UnityEngine.Object.Instantiate(arbalestPrefab, spawnPos, spawnRot);
            ZNetView? nview = spawned.GetComponent<ZNetView>();
            ZDO? zdo = nview != null && nview.IsValid() ? nview.GetZDO() : null;
            if (zdo == null)
            {
                UnityEngine.Object.Destroy(spawned);
                return;
            }

            // Tag ONLY with public round-dynamic cleanup key — ZERO secret ZDO keys!
            zdo.Set(TttZdoKeys.RoundDynamicTag, RoundStateMachine.Instance.CurrentRoundId);

            ZDOID uid = zdo.m_uid;
            uint keyUserId = unchecked((uint)uid.UserID);
            int hintUid = unchecked((int)uid.ID);

            _riggedArbalestZdos[(keyUserId, uid.ID)] = new ServerRiggedArbalestEntry
            {
                FullZdoUserId = uid.UserID,
                ZdoUserId = keyUserId,
                ZdoId = uid.ID,
                HintUid = hintUid,
                PlanterSteamId = planterSteamId,
                X = spawnPos.x,
                Y = spawnPos.y,
                Z = spawnPos.z
            };

            // Unicast Traitor hazard hints ONLY to Traitors (no broadcast packet giveaway).
            RoundStateMachine.Instance.RegisterRiggedWeaponHint(hintUid);
        }

        internal static void ClearRiggedArbalestsForTest()
        {
            _riggedArbalestZdos.Clear();
        }

        internal static void RegisterRiggedArbalestForTest(
            uint zdoUserId,
            uint zdoId,
            ulong planterSteamId,
            float x,
            float y,
            float z)
        {
            _riggedArbalestZdos[(zdoUserId, zdoId)] = new ServerRiggedArbalestEntry
            {
                FullZdoUserId = zdoUserId,
                ZdoUserId = zdoUserId,
                ZdoId = zdoId,
                HintUid = unchecked((int)zdoId),
                PlanterSteamId = planterSteamId,
                X = x,
                Y = y,
                Z = z
            };
        }

        internal static bool TryClaimRiggedArbalestForTest(
            PlayerSessionState picker,
            uint zdoUserId,
            uint zdoId)
        {
            return TryClaimRiggedArbalestCore(picker, zdoUserId, zdoId, notifyNetwork: false);
        }

        internal static bool ResolveMissingRiggedDropByProximityForTest(
            uint zdoUserId,
            uint zdoId,
            IEnumerable<PlayerSessionState> sessions,
            float maxDistanceMeters = DeployMaxDistanceMeters)
        {
            return ResolveMissingRiggedDropByProximityCore(
                zdoUserId,
                zdoId,
                sessions,
                maxDistanceMeters,
                notifyNetwork: false);
        }

        private static bool TryClaimRiggedArbalestCore(
            PlayerSessionState picker,
            uint zdoUserId,
            uint zdoId,
            bool notifyNetwork)
        {
            if (picker == null || !picker.IsAlive)
            {
                return false;
            }

            var key = (zdoUserId, zdoId);
            if (!_riggedArbalestZdos.TryGetValue(key, out ServerRiggedArbalestEntry? entry))
            {
                return false;
            }

            if (!ValidateDeployDistance(
                picker.LastX, picker.LastY, picker.LastZ,
                entry.X, entry.Y, entry.Z,
                InteractMaxDistanceMeters))
            {
                return false;
            }

            _riggedArbalestZdos.Remove(key);
            ApplyRiggedArbalestAttribution(picker, entry, notifyNetwork);
            return true;
        }

        private static bool ResolveMissingRiggedDropByProximityCore(
            uint zdoUserId,
            uint zdoId,
            IEnumerable<PlayerSessionState> sessions,
            float maxDistanceMeters,
            bool notifyNetwork)
        {
            var key = (zdoUserId, zdoId);
            if (!_riggedArbalestZdos.TryGetValue(key, out ServerRiggedArbalestEntry? entry))
            {
                return false;
            }

            _riggedArbalestZdos.Remove(key);
            if (notifyNetwork)
            {
                RoundStateMachine.Instance.RemoveRiggedWeaponHint(entry.HintUid);
            }

            if (sessions == null)
            {
                return false;
            }

            PlayerSessionState? nearest = null;
            double bestDistSq = (double)maxDistanceMeters * maxDistanceMeters + 1e-4;

            foreach (PlayerSessionState candidate in sessions)
            {
                if (candidate == null || !candidate.IsAlive)
                {
                    continue;
                }

                if (!ValidateDeployDistance(
                    candidate.LastX, candidate.LastY, candidate.LastZ,
                    entry.X, entry.Y, entry.Z,
                    maxDistanceMeters))
                {
                    continue;
                }

                double dx = (double)candidate.LastX - entry.X;
                double dy = (double)candidate.LastY - entry.Y;
                double dz = (double)candidate.LastZ - entry.Z;
                double distSq = dx * dx + dy * dy + dz * dz;
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    nearest = candidate;
                }
            }

            if (nearest == null)
            {
                return false;
            }

            ApplyRiggedArbalestAttribution(nearest, entry, notifyNetwork, hintAlreadyRemoved: true);
            return true;
        }

        private static void ApplyRiggedArbalestAttribution(
            PlayerSessionState picker,
            ServerRiggedArbalestEntry entry,
            bool notifyNetwork,
            bool hintAlreadyRemoved = false)
        {
            if (notifyNetwork && !hintAlreadyRemoved)
            {
                RoundStateMachine.Instance.RemoveRiggedWeaponHint(entry.HintUid);
            }

            if (picker.Role != TttRole.Traitor)
            {
                picker.HoldingRiggedArbalestFromTraitor = entry.PlanterSteamId;
            }
            else if (notifyNetwork && picker.PeerId != 0)
            {
                NotifyTraitorPickedRiggedArbalestSafe(picker, entry);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void NotifyTraitorPickedRiggedArbalestSafe(PlayerSessionState picker, ServerRiggedArbalestEntry entry)
        {
            if (ZNet.instance == null || ZRoutedRpc.instance == null)
            {
                return;
            }

            // Warn Traitor via unicast system toast without arming self-kill.
            UnicastRpcBus.SendSyncDeployedObject(
                picker.PeerId,
                0,
                TttShopItemIds.MisfireCrossbow,
                entry.X,
                entry.Y,
                entry.Z,
                stateFlag: 3);
            UnicastRpcBus.SendReceiveChat(
                picker.PeerId,
                ChatChannel.System,
                "Trap",
                0,
                "Warning: You picked up a rigged Misfire Arbalest (safe for Traitors).");
        }

        private static void HandleServerMisfirePickupClaim(ulong senderSteamId, uint zdoUserId, uint zdoId)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            if (RoundStateMachine.Instance.CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            if (!RoundStateMachine.Instance.TryGetSession(senderSteamId, out PlayerSessionState picker) || !picker.IsAlive)
            {
                return;
            }

            TryClaimRiggedArbalestCore(picker, zdoUserId, zdoId, notifyNetwork: true);
        }

        /// <summary>
        /// Server-side ~5 Hz poll (invoked from Plugin.ZNetUpdatePatch) checking tracked rigged
        /// TTT_Arbalest ItemDrop ZDOs. If a ZDO disappears without a client claim (e.g. suppressed RPC),
        /// attributes pickup to the nearest living player within 4.5m.
        /// </summary>
        public static void TickServerRiggedDrops()
        {
            if (!IsEnabled || ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            if (RoundStateMachine.Instance.CurrentPhase != RoundPhase.Active || _riggedArbalestZdos.Count == 0)
            {
                return;
            }

            ZDOMan? zdoMan = ZDOMan.instance;
            if (zdoMan == null)
            {
                return;
            }

            List<(uint UserId, uint Id)>? missing = null;
            foreach (KeyValuePair<(uint UserId, uint Id), ServerRiggedArbalestEntry> kv in _riggedArbalestZdos)
            {
                ServerRiggedArbalestEntry entry = kv.Value;
                ZDOID uid = new ZDOID(entry.FullZdoUserId, entry.ZdoId);
                ZDO? zdo = zdoMan.GetZDO(uid);
                if (zdo == null || !zdo.IsValid())
                {
                    missing ??= new List<(uint UserId, uint Id)>();
                    missing.Add(kv.Key);
                }
                else
                {
                    Vector3 currentPos = zdo.GetPosition();
                    entry.X = currentPos.x;
                    entry.Y = currentPos.y;
                    entry.Z = currentPos.z;
                }
            }

            if (missing == null)
            {
                return;
            }

            for (int i = 0; i < missing.Count; i++)
            {
                ResolveMissingRiggedDropByProximityCore(
                    missing[i].UserId,
                    missing[i].Id,
                    RoundStateMachine.Instance.Sessions.Values,
                    DeployMaxDistanceMeters,
                    notifyNetwork: true);
            }
        }

        private static void HandleServerDestroyDecoy(PlayerSessionState sender, int decoyUid)
        {
            if (!ServerDecoyEntries.TryGetValue(decoyUid, out ServerDecoyEntry? entry))
            {
                return;
            }

            if (!ValidateDeployDistance(sender.LastX, sender.LastY, sender.LastZ, entry.X, entry.Y, entry.Z, InteractMaxDistanceMeters))
            {
                return;
            }

            ServerDecoyEntries.Remove(decoyUid);
            RoundStateMachine.Instance.RemoveDecoy(entry.OwnerSteamId, decoyUid);
            SendDecoySyncToTraitors(decoyUid, entry.X, entry.Y, entry.Z, stateFlag: 0, livingOnly: false);
        }

        private static void HandleServerSpecialGadget(
            ulong senderSteamId,
            SpecialGadgetEvent evt,
            ulong targetSteamId,
            float x,
            float y,
            float z)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            if (RoundStateMachine.Instance.CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            if (!RoundStateMachine.Instance.TryGetSession(senderSteamId, out PlayerSessionState sender) || !sender.IsAlive)
            {
                return;
            }

            float now = (float)ZNet.instance.GetTimeSeconds();

            switch (evt)
            {
                case SpecialGadgetEvent.MisfireTriggerCheck:
                {
                    if (sender.HoldingRiggedArbalestFromTraitor == 0UL)
                    {
                        return;
                    }

                    ulong planter = sender.HoldingRiggedArbalestFromTraitor;
                    sender.HoldingRiggedArbalestFromTraitor = 0UL;

                    if (sender.Role != TttRole.Traitor)
                    {
                        UnicastRpcBus.SendSyncDeployedObjectAll(
                            0,
                            TttShopItemIds.MisfireCrossbow,
                            sender.LastX,
                            sender.LastY,
                            sender.LastZ,
                            stateFlag: 2);

                        RoundStateMachine.Instance.ApplyServerHazardDamage(
                            sender.SteamId,
                            120f,
                            planter,
                            "Cursed Misfire Arbalest",
                            ignoreArmor: true);
                    }
                    break;
                }

                case SpecialGadgetEvent.GoldenJudgmentShot:
                {
                    if (!sender.HasGoldenCrossbow || targetSteamId == 0UL || targetSteamId == sender.SteamId)
                    {
                        return;
                    }

                    if (!RoundStateMachine.Instance.TryGetSession(targetSteamId, out PlayerSessionState target) || !target.IsAlive)
                    {
                        return;
                    }

                    if (!ValidateDeployDistance(
                        sender.LastX, sender.LastY, sender.LastZ,
                        target.LastX, target.LastY, target.LastZ,
                        GoldenCrossbowMaxRangeMeters))
                    {
                        return;
                    }

                    // Verify reported hit coordinates are within <= 2.5m of target's authoritative position.
                    bool hitNearTarget =
                        ValidateDeployDistance(x, y, z, target.LastX, target.LastY + 1.0f, target.LastZ, 2.5f) ||
                        ValidateDeployDistance(x, y, z, target.LastX, target.LastY, target.LastZ, 2.5f);
                    if (!hitNearTarget)
                    {
                        return;
                    }

                    // Server-side line-of-sight check between shooter eyes and target torso when physics is available.
                    if (!HasServerLineOfSight(
                        new Vector3(sender.LastX, sender.LastY + 1.5f, sender.LastZ),
                        new Vector3(target.LastX, target.LastY + 1.1f, target.LastZ)))
                    {
                        return;
                    }

                    sender.HasGoldenCrossbow = false;

                    // Neutral thunder smite audio cue at target position (zero role leak to bystanders).
                    UnicastRpcBus.SendSyncDeployedObjectAll(
                        0,
                        TttShopItemIds.GoldenCrossbow,
                        target.LastX,
                        target.LastY + 1.0f,
                        target.LastZ,
                        stateFlag: 0);

                    bool targetIsTraitor = target.Role == TttRole.Traitor;
                    if (sender.PeerId != 0)
                    {
                        // Unicast outcome toast to shooter only.
                        UnicastRpcBus.SendSyncDeployedObject(
                            sender.PeerId,
                            1,
                            TttShopItemIds.GoldenCrossbow,
                            target.LastX,
                            target.LastY + 1.0f,
                            target.LastZ,
                            stateFlag: targetIsTraitor ? 1 : 2);
                    }

                    if (targetIsTraitor)
                    {
                        RoundStateMachine.Instance.ApplyServerHazardDamage(
                            target.SteamId,
                            999f,
                            sender.SteamId,
                            "Odin's Golden Judgment",
                            ignoreArmor: true);
                    }
                    else
                    {
                        RoundStateMachine.Instance.ApplyServerHazardDamage(
                            sender.SteamId,
                            999f,
                            sender.SteamId,
                            "Odin's Golden Backfire",
                            ignoreArmor: true);
                    }
                    break;
                }

                case SpecialGadgetEvent.TeleporterMark:
                {
                    if (sender.TeleporterCharges <= 0)
                    {
                        if (sender.PeerId != 0)
                        {
                            UnicastRpcBus.SendSyncDeployedObject(
                                sender.PeerId, 5, TttShopItemIds.Teleporter, 0f, 0f, 0f, 0);
                        }
                        return;
                    }

                    // Ignore client-supplied (x, y, z); validate and store server-authoritative position only.
                    float arenaElev = RoundStateMachine.Instance.Settings.ArenaElevationY;
                    float minAllowedY = arenaElev >= 5000f ? (arenaElev - 12f) : (arenaElev - 45f);
                    if (sender.LastY < minAllowedY)
                    {
                        if (sender.PeerId != 0)
                        {
                            UnicastRpcBus.SendSyncDeployedObject(
                                sender.PeerId, 2, TttShopItemIds.Teleporter, 0f, 0f, 0f, -1);
                        }
                        return;
                    }

                    sender.HasTeleportMark = true;
                    sender.TeleportMarkX = sender.LastX;
                    sender.TeleportMarkY = sender.LastY;
                    sender.TeleportMarkZ = sender.LastZ;
                    if (sender.PeerId != 0)
                    {
                        UnicastRpcBus.SendSyncDeployedObject(
                            sender.PeerId,
                            1,
                            TttShopItemIds.Teleporter,
                            sender.TeleportMarkX,
                            sender.TeleportMarkY,
                            sender.TeleportMarkZ,
                            sender.TeleporterCharges);
                        UnicastRpcBus.SendReceiveChat(
                            sender.PeerId,
                            ChatChannel.System,
                            "Teleporter",
                            0,
                            $"Recall mark saved ({sender.TeleporterCharges} charges left).");
                    }
                    break;
                }

                case SpecialGadgetEvent.TeleporterWarp:
                {
                    if (sender.TeleporterCharges <= 0)
                    {
                        if (sender.PeerId != 0)
                        {
                            UnicastRpcBus.SendSyncDeployedObject(
                                sender.PeerId, 5, TttShopItemIds.Teleporter, 0f, 0f, 0f, 0);
                        }
                        return;
                    }

                    if (!sender.HasTeleportMark)
                    {
                        if (sender.PeerId != 0)
                        {
                            UnicastRpcBus.SendSyncDeployedObject(
                                sender.PeerId, 3, TttShopItemIds.Teleporter, 0f, 0f, 0f, sender.TeleporterCharges);
                        }
                        return;
                    }

                    if (TeleporterNextReadyBySteamId.TryGetValue(sender.SteamId, out float readyAt) && now < readyAt)
                    {
                        if (sender.PeerId != 0)
                        {
                            int cdSec = Mathf.Max(1, Mathf.CeilToInt(readyAt - now));
                            UnicastRpcBus.SendSyncDeployedObject(
                                sender.PeerId, 4, TttShopItemIds.Teleporter, 0f, 0f, 0f, cdSec);
                        }
                        return;
                    }

                    sender.TeleporterCharges--;
                    TeleporterNextReadyBySteamId[sender.SteamId] = now + TeleporterCooldownSeconds;

                    Vector3 dest = new Vector3(sender.TeleportMarkX, sender.TeleportMarkY + 0.25f, sender.TeleportMarkZ);
                    TeleportSessionPlayer(sender, dest);

                    if (sender.PeerId != 0)
                    {
                        UnicastRpcBus.SendSyncDeployedObject(
                            sender.PeerId,
                            6,
                            TttShopItemIds.Teleporter,
                            dest.x,
                            dest.y,
                            dest.z,
                            sender.TeleporterCharges);
                        UnicastRpcBus.SendReceiveChat(
                            sender.PeerId,
                            ChatChannel.System,
                            "Teleporter",
                            0,
                            $"Bifrost recall triggered ({sender.TeleporterCharges} charges remaining).");
                    }
                    break;
                }

                case SpecialGadgetEvent.OdinRavenScout:
                {
                    if (RoundStateMachine.Instance.TryStartRavenScout(senderSteamId, out string err))
                    {
                        if (sender.RavenHornUsesRemaining <= 0 && sender.PeerId != 0L)
                        {
                            UnicastRpcBus.SendStripWeaponToPeer(sender.PeerId, TttShopItemIds.OdinRavenHorn);
                        }
                    }
                    else if (sender.PeerId != 0L && !string.IsNullOrEmpty(err))
                    {
                        UnicastRpcBus.SendReceiveChat(sender.PeerId, ChatChannel.System, "Raven Horn", 0, err);
                    }
                    break;
                }

                case SpecialGadgetEvent.DrinkBanquetMead:
                {
                    int meadUid = unchecked((int)targetSteamId);
                    if (meadUid <= 0 || !ServerMeadEntries.TryGetValue(meadUid, out ServerMeadEntry? entry))
                    {
                        return;
                    }

                    if (!ValidateDeployDistance(
                        sender.LastX, sender.LastY, sender.LastZ,
                        entry.X, entry.Y, entry.Z,
                        BanquetMeadInteractRangeMeters))
                    {
                        return;
                    }

                    if (RoundStateMachine.Instance.TryApplyBanquetMeadDrink(
                        sender.SteamId,
                        entry.IsPoisoned,
                        entry.BrewerSteamId,
                        out string feedback))
                    {
                        ServerMeadEntries.Remove(meadUid);
                        UnicastRpcBus.SendSyncDeployedObjectAll(meadUid, BanquetMeadItemId, entry.X, entry.Y, entry.Z, stateFlag: 0);
                        if (sender.PeerId != 0L)
                        {
                            UnicastRpcBus.SendSyncDeployedObject(sender.PeerId, meadUid, BanquetMeadItemId, entry.X, entry.Y, entry.Z, stateFlag: 2);
                            if (!string.IsNullOrEmpty(feedback))
                            {
                                UnicastRpcBus.SendReceiveChat(sender.PeerId, ChatChannel.System, "Banquet", 0, feedback);
                            }
                        }
                    }
                    else if (sender.PeerId != 0L && !string.IsNullOrEmpty(feedback))
                    {
                        UnicastRpcBus.SendReceiveChat(sender.PeerId, ChatChannel.System, "Banquet", 0, feedback);
                    }
                    break;
                }

                case SpecialGadgetEvent.ShatterWardStone:
                {
                    if (sender.Role != TttRole.Traitor && sender.Role != TttRole.Jackal)
                    {
                        return;
                    }

                    int wardUid = unchecked((int)targetSteamId);
                    if (wardUid <= 0 || !ServerWardEntries.TryGetValue(wardUid, out ServerWardEntry? ward))
                    {
                        return;
                    }

                    if (!ValidateDeployDistance(
                        sender.LastX, sender.LastY, sender.LastZ,
                        ward.X, ward.Y, ward.Z,
                        DeployMaxDistanceMeters))
                    {
                        return;
                    }

                    ServerWardEntries.Remove(wardUid);
                    UnicastRpcBus.SendSyncDeployedObjectAll(wardUid, TttShopItemIds.WardStone, ward.X, ward.Y, ward.Z, stateFlag: 0);

                    var shatteredPing = new WardPingPacket
                    {
                        WardUid = wardUid,
                        X = ward.X,
                        Y = ward.Y,
                        Z = ward.Z,
                        Reason = "Ward Shattered"
                    };

                    foreach (PlayerSessionState s in RoundStateMachine.Instance.Sessions.Values)
                    {
                        if (s.IsAlive && s.Role == TttRole.Detective && !s.IsBot && s.PeerId != 0L)
                        {
                            UnicastRpcBus.SendWardPing(s.PeerId, shatteredPing);
                            UnicastRpcBus.SendReceiveChat(
                                s.PeerId,
                                ChatChannel.System,
                                "Ward Stone",
                                0,
                                "Your Ward Stone was shattered!");
                        }
                    }
                    break;
                }

                case SpecialGadgetEvent.CancelRavenScout:
                {
                    RoundStateMachine.Instance.CancelRavenScoutIfActive(senderSteamId);
                    break;
                }

                case SpecialGadgetEvent.PlacePocketPortalAnchor:
                case SpecialGadgetEvent.TransitPocketPortal:
                case SpecialGadgetEvent.ThrowTarFlask:
                case SpecialGadgetEvent.ApplyFramingVial:
                case SpecialGadgetEvent.TriggerRavenFog:
                {
                    RoundStateMachine.Instance.HandleSpecialGadget(senderSteamId, evt, targetSteamId, x, y, z);
                    break;
                }
            }
        }

        private static void TeleportSessionPlayer(PlayerSessionState session, Vector3 dest)
        {
            if (ZNet.instance == null || ZRoutedRpc.instance == null)
            {
                return;
            }

            if (!ZNet.instance.IsDedicated() && !GUIManager.IsHeadless() && session.PeerId == ZRoutedRpc.instance.GetServerPeerID())
            {
                Player? local = Player.m_localPlayer;
                if (local != null)
                {
                    local.TeleportTo(dest, local.transform.rotation, distantTeleport: false);
                }
                return;
            }

            ZNetPeer? peer = ZNet.instance.GetPeer(session.PeerId);
            if (peer != null && !peer.m_characterID.IsNone())
            {
                ZRoutedRpc.instance.InvokeRoutedRPC(
                    session.PeerId,
                    peer.m_characterID,
                    "RPC_TeleportTo",
                    dest,
                    Quaternion.identity,
                    false);
            }
        }

        private static void HandleServerDefuseC4Wire(ulong senderSteamId, int c4Uid, int wireIndex)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            if (RoundStateMachine.Instance.CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            if (!RoundStateMachine.Instance.TryGetSession(senderSteamId, out PlayerSessionState session) || !session.IsAlive)
            {
                return;
            }

            if (c4Uid <= 0 || !ServerC4Entries.TryGetValue(c4Uid, out ServerC4Entry? entry))
            {
                return;
            }

            if (!ValidateDeployDistance(session.LastX, session.LastY, session.LastZ, entry.X, entry.Y, entry.Z, InteractMaxDistanceMeters))
            {
                return;
            }

            // Defuser wire index (-1) requires server-verified ownership; ignore spoofed -1 attempts.
            if (wireIndex == -1 && !session.HasDefuser)
            {
                return;
            }

            bool safe = ValidateC4WireAttempt(wireIndex, entry.SafeWireIndex, session.HasDefuser);
            ServerC4Entries.Remove(c4Uid);

            if (safe)
            {
                // Defuser safe cut preserves planter DNA and tracks planter immediately for Detective.
                if (wireIndex == -1 && session.HasDefuser && entry.OwnerSteamId != 0UL)
                {
                    float now = (float)ZNet.instance.GetTimeSeconds();
                    int dnaKey = -Math.Abs(c4Uid);
                    RoundStateMachine.Instance.DnaTracker.RecordKill(dnaKey, entry.OwnerSteamId, 0f, now);
                    if (session.Role == TttRole.Detective)
                    {
                        RoundStateMachine.Instance.DnaTracker.TryStartSample(session.SteamId, dnaKey, now, out _);
                    }
                }

                UnicastRpcBus.SendSyncDeployedObjectAll(c4Uid, TttShopItemIds.RunicC4, entry.X, entry.Y, entry.Z, stateFlag: 1);
            }
            else
            {
                TriggerServerC4Blast(entry);
                UnicastRpcBus.SendSyncDeployedObjectAll(c4Uid, TttShopItemIds.RunicC4, entry.X, entry.Y, entry.Z, stateFlag: 2);
            }
        }

        private static void HandleServerHealStationUse(ulong senderSteamId, int stationUid)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            if (RoundStateMachine.Instance.CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            if (!RoundStateMachine.Instance.TryGetSession(senderSteamId, out PlayerSessionState session) || !session.IsAlive)
            {
                return;
            }

            if (!ServerStationEntries.TryGetValue(stationUid, out ServerStationEntry? station) || station.RemainingPool <= 0f)
            {
                return;
            }

            if (!ValidateDeployDistance(session.LastX, session.LastY, session.LastZ, station.X, station.Y, station.Z, InteractMaxDistanceMeters))
            {
                return;
            }

            // RoundStateMachine.CurePlayerMeadPoison sends the single authoritative cure chat message.
            RoundStateMachine.Instance.CurePlayerMeadPoison(session.SteamId);

            if (session.ShadowHp >= TttConstants.NormalizedMaxHp)
            {
                return;
            }

            float now = (float)ZNet.instance.GetTimeSeconds();
            if (HealStationNextAllowedBySteamId.TryGetValue(senderSteamId, out float nextAllowed) && now < nextAllowed)
            {
                return;
            }

            HealStationNextAllowedBySteamId[senderSteamId] = now + 0.95f;

            float tickHp = Math.Max(1f, TttEffectiveConfig.Current.HealingStationTickHp);
            float grant = Math.Min(tickHp, Math.Min(station.RemainingPool, TttConstants.NormalizedMaxHp - session.ShadowHp));
            session.ShadowHp += grant;
            station.RemainingPool = Math.Max(0f, station.RemainingPool - grant);

            int statePool = Mathf.CeilToInt(station.RemainingPool);
            if (statePool <= 0)
            {
                ServerStationEntries.Remove(stationUid);
            }

            UnicastRpcBus.SendSyncDeployedObjectAll(stationUid, TttShopItemIds.HealingStation, station.X, station.Y, station.Z, statePool);
        }

        private static void TickServerC4Expiry()
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ServerC4Entries.Count == 0)
            {
                return;
            }

            if (RoundStateMachine.Instance.CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            float now = (float)ZNet.instance.GetTimeSeconds();
            List<ServerC4Entry>? expired = null;

            foreach (ServerC4Entry entry in ServerC4Entries.Values)
            {
                if (now >= entry.ExpireWorldTime)
                {
                    expired ??= new List<ServerC4Entry>();
                    expired.Add(entry);
                }
            }

            if (expired == null)
            {
                return;
            }

            for (int i = 0; i < expired.Count; i++)
            {
                ServerC4Entry entry = expired[i];
                if (ServerC4Entries.Remove(entry.Uid))
                {
                    TriggerServerC4Blast(entry);
                    UnicastRpcBus.SendSyncDeployedObjectAll(entry.Uid, TttShopItemIds.RunicC4, entry.X, entry.Y, entry.Z, stateFlag: 2);
                }
            }
        }

        private static void TriggerServerC4Blast(ServerC4Entry entry)
        {
            Vector3 blastOrigin = new Vector3(entry.X, entry.Y + 0.35f, entry.Z);
            int solidMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain");
            if (solidMask == 0)
            {
                solidMask = Physics.DefaultRaycastLayers;
            }

            float blastRadius = TttBalanceConfig.Current?.C4BlastRadius ?? C4BlastRadiusMeters;
            if (float.IsNaN(blastRadius) || float.IsInfinity(blastRadius) || blastRadius <= 0f)
            {
                blastRadius = C4BlastRadiusMeters;
            }

            float baseDamage = TttBalanceConfig.Current?.C4BaseDamage ?? 250f;
            if (float.IsNaN(baseDamage) || float.IsInfinity(baseDamage) || baseDamage <= 0f)
            {
                baseDamage = 250f;
            }

            var victims = new List<(ulong SteamId, float Damage)>();
            foreach (PlayerSessionState s in RoundStateMachine.Instance.Sessions.Values)
            {
                if (!s.IsAlive)
                {
                    continue;
                }

                float dist = (float)Math.Sqrt(DistanceSquared(s.LastX, s.LastY, s.LastZ, entry.X, entry.Y, entry.Z));
                if (dist <= blastRadius)
                {
                    float falloff = Math.Max(0.45f, 1f - (dist / (blastRadius + 2f)));
                    Vector3 targetPos = new Vector3(s.LastX, s.LastY + 1.0f, s.LastZ);
                    bool occluded = Physics.Linecast(blastOrigin, targetPos, solidMask, QueryTriggerInteraction.Ignore);
                    float coverFactor = occluded ? 0.35f : 1.0f;
                    victims.Add((s.SteamId, baseDamage * falloff * coverFactor));
                }
            }

            for (int i = 0; i < victims.Count; i++)
            {
                var v = victims[i];
                RoundStateMachine.Instance.ApplyServerHazardDamage(
                    v.SteamId,
                    v.Damage,
                    entry.OwnerSteamId,
                    TttShopItemIds.RunicC4,
                    ignoreArmor: false);
            }
        }

        private static void HandleClientSyncDeployedObject(int uid, string itemId, float x, float y, float z, int stateFlag)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (string.Equals(itemId, TttShopItemIds.RunicC4, StringComparison.Ordinal))
            {
                if (stateFlag == 0 || stateFlag >= 3)
                {
                    if (!ActiveC4ByUid.ContainsKey(uid))
                    {
                        float fuseSeconds = stateFlag >= 3 ? stateFlag : C4FuseSeconds;
                        SpawnClientRunicC4(uid, new Vector3(x, y, z), fuseSeconds);
                    }
                }
                else if (stateFlag == 1)
                {
                    if (ActiveC4ByUid.TryGetValue(uid, out TttRunicC4Behaviour? c4) && c4 != null)
                    {
                        c4.MarkDefused();
                    }
                }
                else if (stateFlag == 2)
                {
                    if (ActiveC4ByUid.TryGetValue(uid, out TttRunicC4Behaviour? c4) && c4 != null)
                    {
                        c4.DetonateVisual();
                    }
                }
            }
            else if (string.Equals(itemId, TttShopItemIds.HealingStation, StringComparison.Ordinal))
            {
                if (stateFlag > 0)
                {
                    if (!ActiveStationsByUid.TryGetValue(uid, out TttHealingStationBehaviour? station) || station == null)
                    {
                        station = SpawnClientHealingStation(uid, new Vector3(x, y, z), stateFlag);
                    }

                    station.UpdateRemainingPool(stateFlag);
                }
                else if (ActiveStationsByUid.TryGetValue(uid, out TttHealingStationBehaviour? station) && station != null)
                {
                    station.MarkDepleted();
                    ActiveStationsByUid.Remove(uid);
                }
            }
            else if (string.Equals(itemId, TttWeaponIds.Discombobulator, StringComparison.Ordinal))
            {
                if (stateFlag == 1)
                {
                    VikingArsenalFactory.ApplyLocalDiscombobulatorImpulse(new Vector3(x, y, z));
                }
            }
            else if (string.Equals(itemId, TttShopItemIds.FrostCrossbow, StringComparison.Ordinal))
            {
                if (stateFlag > 0)
                {
                    VitalsNormalizationPatches.ApplyLocalCryoSlow(stateFlag);
                }
            }
            else if (string.Equals(itemId, TttShopItemIds.Decoy, StringComparison.Ordinal))
            {
                if (stateFlag > 0)
                {
                    if (!ActiveDecoysByUid.ContainsKey(uid))
                    {
                        SpawnClientDecoy(uid, new Vector3(x, y, z));
                    }
                }
                else if (ActiveDecoysByUid.TryGetValue(uid, out TttDecoyTotemBehaviour? decoy) && decoy != null)
                {
                    ActiveDecoysByUid.Remove(uid);
                    UnityEngine.Object.Destroy(decoy.gameObject);
                }
            }
            else if (string.Equals(itemId, TttShopItemIds.MisfireCrossbow, StringComparison.Ordinal))
            {
                if (stateFlag == 2)
                {
                    Vector3 boomPos = new Vector3(x, y, z);
                    VikingArsenalFactory.SpawnSmokeCloud(boomPos);
                    TttArsenalRuntime.PlayBoomAt(boomPos);
                    TttHudOverlay.NotifyToast("A cursed arbalest misfired!", 3.5f);
                }
                else if (stateFlag == 3)
                {
                    TttHudOverlay.NotifyToast("Warning: Rigged Misfire Arbalest picked up (safe for Traitors)", 3.5f);
                }
            }
            else if (string.Equals(itemId, TttShopItemIds.GoldenCrossbow, StringComparison.Ordinal))
            {
                if (uid == 0 && stateFlag == 0)
                {
                    TttArsenalRuntime.PlaySmiteAt(new Vector3(x, y, z));
                }
                else if (uid == 1)
                {
                    if (stateFlag == 1)
                    {
                        TttHudOverlay.NotifyToast("Odin's Golden Judgment: TRAITOR SMOTE!", 4.5f);
                    }
                    else if (stateFlag == 2)
                    {
                        TttHudOverlay.NotifyToast("Odin's Golden Judgment: INNOCENT BACKFIRE!", 4.5f);
                    }
                }
            }
            else if (string.Equals(itemId, TttShopItemIds.Teleporter, StringComparison.Ordinal))
            {
                HandleClientTeleporterFeedback(uid, stateFlag);
            }
            else if (string.Equals(itemId, TttShopItemIds.WardStone, StringComparison.Ordinal))
            {
                if (stateFlag == 1)
                {
                    if (!ActiveWardsByUid.ContainsKey(uid))
                    {
                        SpawnClientWardStone(uid, new Vector3(x, y, z));
                    }
                }
                else if (stateFlag == 2)
                {
                    if (!ActiveWardsByUid.TryGetValue(uid, out TttWardStoneBehaviour? ward) || ward == null)
                    {
                        ward = SpawnClientWardStone(uid, new Vector3(x, y, z));
                    }

                    ward.TriggerChimePulse();
                }
                else if (ActiveWardsByUid.TryGetValue(uid, out TttWardStoneBehaviour? ward) && ward != null)
                {
                    ActiveWardsByUid.Remove(uid);
                    UnityEngine.Object.Destroy(ward.gameObject);
                }
            }
            else if (string.Equals(itemId, BanquetMeadItemId, StringComparison.Ordinal))
            {
                if (stateFlag == 1)
                {
                    if (!ActiveMeadsByUid.ContainsKey(uid))
                    {
                        SpawnClientBanquetMead(uid, new Vector3(x, y, z));
                    }
                }
                else if (stateFlag == 2)
                {
                    float meadHealHp = GetEffectiveMeadHealHp();
                    Player? local = Player.m_localPlayer;
                    if (local != null && !local.IsDead() && meadHealHp > 0f)
                    {
                        local.Heal(meadHealHp, showText: false);
                    }
                    TttHudOverlay.NotifyToast($"+{meadHealHp:0} HP! Refreshing Viking mead.", 3.0f);
                }
                else if (ActiveMeadsByUid.TryGetValue(uid, out TttBanquetMeadBehaviour? mead) && mead != null)
                {
                    ActiveMeadsByUid.Remove(uid);
                    UnityEngine.Object.Destroy(mead.gameObject);
                }
            }
            else if (string.Equals(itemId, TttShopItemIds.PocketPortal, StringComparison.Ordinal))
            {
                if (stateFlag == 1)
                {
                    PendingClientPortalAnchorA[uid] = new Vector3(x, y, z);
                }
                else if (stateFlag == 2)
                {
                    _localPendingPortalAnchorB = false;
                    if (PendingClientPortalAnchorA.TryGetValue(uid, out Vector3 anchorA))
                    {
                        PendingClientPortalAnchorA.Remove(uid);
                        TttValheimTwistsRuntime.SpawnClientPortalPairVisual(uid, anchorA, new Vector3(x, y, z));
                    }
                }
                else if (stateFlag == 0)
                {
                    _localPendingPortalAnchorB = false;
                    PendingClientPortalAnchorA.Remove(uid);
                    TttValheimTwistsRuntime.RemoveClientPortalPairVisual(uid);
                }
                else if (stateFlag == 3)
                {
                    _localPendingPortalAnchorB = true;
                    TttHudOverlay.NotifyToast("Bifrost Pocket Portal: Anchor A placed — use again to link Anchor B!", 3.5f);
                }
                else if (stateFlag == 4)
                {
                    TttValheimTwistsRuntime.NotifyClientPortalTransit(uid);
                    ApplyLocalPortalTransitWarp(new Vector3(x, y, z));
                }
            }
            else if (string.Equals(itemId, TttShopItemIds.TarFlask, StringComparison.Ordinal))
            {
                if (stateFlag == 1)
                {
                    float radius = TttBalanceConfig.Current?.TarFlaskRadiusMeters ?? TarFlaskHazardEngine.TarFlaskDefaultRadiusMeters;
                    Vector3 landingPos = new Vector3(x, y, z);
                    Vector3 throwOrigin = ResolveClientTarThrowOrigin(landingPos);
                    TttValheimTwistsRuntime.SpawnClientTarFlaskArcThenPuddle(uid, throwOrigin, landingPos, radius);
                }
                else if (stateFlag == 2)
                {
                    TttValheimTwistsRuntime.IgniteClientTarPuddleVisual(uid, new Vector3(x, y, z));
                }
                else if (stateFlag == 0)
                {
                    TttValheimTwistsRuntime.RemoveClientTarPuddleVisual(uid);
                }
            }
            else if (string.Equals(itemId, TttShopItemIds.FramingVial, StringComparison.Ordinal))
            {
                if (stateFlag == 1)
                {
                    TttValheimTwistsRuntime.SpawnClientFramingShimmer(new Vector3(x, y, z) + Vector3.up * 0.35f);
                    TttHudOverlay.NotifyToast("Loki's Framing Vial: DNA sampled! Plant on an unconfirmed corpse (<=4.5m) or kill within 45s.", 4.0f);
                }
                else if (stateFlag == 2)
                {
                    TttValheimTwistsRuntime.SpawnClientFramingShimmer(new Vector3(x, y, z) + Vector3.up * 0.35f);
                    TttHudOverlay.NotifyToast("Loki's Framing Vial: Framed DNA planted on corpse!", 3.5f);
                }
                else if (stateFlag == 3)
                {
                    TttHudOverlay.NotifyToast("Loki's Framing Vial: Move within 6m of a living target to sample DNA.", 3.0f);
                }
            }
        }

        private static Vector3 ResolveClientTarThrowOrigin(Vector3 landingPos)
        {
            if ((Time.time - _lastLocalTarThrowTime) <= 1.2f &&
                (_lastLocalTarThrowTarget - landingPos).sqrMagnitude <= 6.25f)
            {
                return _lastLocalTarThrowOrigin;
            }

            List<Player>? players = Player.GetAllPlayers();
            if (players != null)
            {
                Player? best = null;
                float bestDistSq = 16f * 16f;
                for (int i = 0; i < players.Count; i++)
                {
                    Player? p = players[i];
                    if (p == null || p.IsDead())
                    {
                        continue;
                    }

                    float dSq = (p.transform.position - landingPos).sqrMagnitude;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        best = p;
                    }
                }

                if (best != null)
                {
                    return best.transform.position + Vector3.up * 1.55f + best.transform.forward * 0.30f;
                }
            }

            return landingPos + new Vector3(0f, 1.85f, -2.2f);
        }

        private static void ApplyLocalPortalTransitWarp(Vector3 dest)
        {
            Player? local = Player.m_localPlayer;
            if (local == null || local.IsDead())
            {
                return;
            }

            local.transform.position = dest;
            local.m_teleporting = false;
            local.m_maxAirAltitude = dest.y;

            if (local.m_body != null)
            {
                local.m_body.position = dest;
                local.m_body.linearVelocity = Vector3.zero;
                local.m_body.angularVelocity = Vector3.zero;
            }

            if (local.m_nview != null && local.m_nview.IsValid())
            {
                local.m_nview.GetZDO()?.SetPosition(dest);
            }

            TttValheimTwistsRuntime.SpawnClientTransientVfx(dest, "vfx_portal_teleport", "sfx_portal_teleport", 2.0f);
        }

        private static void HandleClientTeleporterFeedback(int code, int stateFlag)
        {
            switch (code)
            {
                case 1:
                    TttHudOverlay.NotifyToast($"Bifrost recall mark saved ({stateFlag} charges left)", 3.0f);
                    break;
                case 2:
                    TttHudOverlay.NotifyToast("Cannot mark recall position below the arena!", 3.0f);
                    break;
                case 3:
                    TttHudOverlay.NotifyToast("No recall mark set — press RMB to mark first", 3.0f);
                    break;
                case 4:
                    TttHudOverlay.NotifyToast($"Bifrost Teleporter cooling down ({stateFlag}s)", 2.5f);
                    break;
                case 5:
                    TttHudOverlay.NotifyToast("Bifrost Teleporter depleted (0 charges)", 3.0f);
                    RemoveDepletedTeleporterFromLocalPlayer();
                    break;
                case 6:
                    if (stateFlag <= 0)
                    {
                        TttHudOverlay.NotifyToast("Bifrost recall triggered! (Teleporter depleted)", 3.5f);
                        RemoveDepletedTeleporterFromLocalPlayer();
                    }
                    else
                    {
                        TttHudOverlay.NotifyToast($"Bifrost recall triggered! ({stateFlag} charges left)", 3.0f);
                    }
                    break;
            }
        }

        private static void RemoveDepletedTeleporterFromLocalPlayer()
        {
            Player? local = Player.m_localPlayer;
            Inventory? inv = local?.GetInventory();
            if (local == null || inv == null)
            {
                return;
            }

            List<ItemDrop.ItemData> items = inv.GetAllItems();
            for (int i = items.Count - 1; i >= 0; i--)
            {
                ItemDrop.ItemData item = items[i];
                if (VikingArsenalFactory.IsItemMatch(item, TttShopItemIds.Teleporter, "Bifrost Rune Teleporter"))
                {
                    local.UnequipItem(item, triggerEquipEffects: false);
                    inv.RemoveItem(item);
                }
            }
        }

        private static int GetSolidLosMask()
        {
            if (_solidLosMask == 0)
            {
                int mask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain");
                _solidLosMask = mask != 0 ? mask : Physics.DefaultRaycastLayers;
            }

            return _solidLosMask;
        }

        private static bool HasServerLineOfSight(Vector3 origin, Vector3 targetPoint)
        {
            try
            {
                int mask = GetSolidLosMask();
                if (!Physics.Linecast(origin, targetPoint, out RaycastHit hit, mask, QueryTriggerInteraction.Ignore))
                {
                    return true;
                }

                // Allow hits against player capsules themselves; block solid walls/terrain/pieces.
                return hit.collider != null && hit.collider.GetComponentInParent<Character>() != null;
            }
            catch
            {
                // If physics scene is unavailable (e.g., pure unit-test harness), allow through.
                return true;
            }
        }

        private static Material? GetOrCreateCachedFallbackMaterial(Color color)
        {
            uint r = (uint)Mathf.Clamp(Mathf.RoundToInt(color.r * 255f), 0, 255);
            uint g = (uint)Mathf.Clamp(Mathf.RoundToInt(color.g * 255f), 0, 255);
            uint b = (uint)Mathf.Clamp(Mathf.RoundToInt(color.b * 255f), 0, 255);
            uint a = (uint)Mathf.Clamp(Mathf.RoundToInt(color.a * 255f), 0, 255);
            uint key = (r << 24) | (g << 16) | (b << 8) | a;

            if (FallbackMaterialsByColor.TryGetValue(key, out Material? cached) && cached != null)
            {
                return cached;
            }

            Shader? shader = Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Sprites/Default")
                ?? Shader.Find("Unlit/Color")
                ?? Shader.Find("Standard");
            if (shader == null)
            {
                return null;
            }

            Material mat = new Material(shader);
            mat.color = color;
            FallbackMaterialsByColor[key] = mat;
            return mat;
        }

        internal static GameObject GetOrCreateVisualStagingHolder()
        {
            if (_visualStagingHolder == null)
            {
                _visualStagingHolder = new GameObject("ValheimTTT_ShopVisualStagingHolder");
                _visualStagingHolder.SetActive(false);
                _visualStagingHolder.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(_visualStagingHolder);
            }

            if (_visualStagingHolder.activeSelf)
            {
                _visualStagingHolder.SetActive(false);
            }

            return _visualStagingHolder;
        }

        private static void StripComponentType<T>(GameObject root) where T : Component
        {
            T[] components = root.GetComponentsInChildren<T>(includeInactive: true);
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(components[i]);
                }
            }
        }

        internal static void StripVisualCloneComponents(GameObject visual)
        {
            // Strip all gameplay, AI, network, and physics components (dependent behaviors BEFORE ZNetView).
            StripComponentType<Container>(visual);
            StripComponentType<PrivateArea>(visual);
            StripComponentType<CraftingStation>(visual);
            StripComponentType<Fermenter>(visual);
            StripComponentType<Fireplace>(visual);
            StripComponentType<CinderSpawner>(visual);
            StripComponentType<SmokeSpawner>(visual);
            StripComponentType<WearNTear>(visual);
            StripComponentType<Piece>(visual);
            StripComponentType<ItemDrop>(visual);
            StripComponentType<Character>(visual);
            StripComponentType<MonsterAI>(visual);
            StripComponentType<AnimalAI>(visual);
            StripComponentType<BaseAI>(visual);
            StripComponentType<EffectArea>(visual);
            StripComponentType<RandomMaterialValues>(visual);
            StripComponentType<MaterialVariation>(visual);
            StripComponentType<StaticPhysics>(visual);
            StripComponentType<TimedDestruction>(visual);
            StripComponentType<ZSyncTransform>(visual);
            StripComponentType<ZSyncAnimation>(visual);
            StripComponentType<ZNetView>(visual);
            StripComponentType<Rigidbody>(visual);
            StripComponentType<Collider>(visual);
        }

        internal static GameObject? TryFindVisualPrefab(string[]? candidates)
        {
            if (candidates == null || candidates.Length == 0)
            {
                return null;
            }

            ZNetScene? scene = ZNetScene.instance;
            ObjectDB? odb = ObjectDB.instance;
            for (int i = 0; i < candidates.Length; i++)
            {
                string prefabName = candidates[i];
                if (string.IsNullOrEmpty(prefabName))
                {
                    continue;
                }

                GameObject? prefab = scene != null ? scene.GetPrefab(prefabName) : null;
                if (prefab == null && odb != null)
                {
                    prefab = odb.GetItemPrefab(prefabName);
                }

                if (prefab != null)
                {
                    return prefab;
                }
            }

            return null;
        }

        internal static GameObject? CloneZeroZdoVisualPrefab(GameObject sourcePrefab, string visualName, Vector3 scale)
        {
            if (sourcePrefab == null)
            {
                return null;
            }

            GameObject staging = GetOrCreateVisualStagingHolder();
            GameObject? visual;
            bool prevDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                visual = UnityEngine.Object.Instantiate(sourcePrefab, staging.transform);
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevDisable;
            }

            if (visual == null)
            {
                return null;
            }

            visual.name = visualName;
            visual.hideFlags = HideFlags.HideAndDontSave;
            StripVisualCloneComponents(visual);

            visual.transform.SetParent(null, worldPositionStays: false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = scale;
            visual.SetActive(true);
            return visual;
        }

        private static GameObject CloneVanillaPropVisual(
            string[] preferredPrefabs,
            Vector3 scale,
            Color fallbackColor,
            PrimitiveType _)
        {
            GameObject? sourcePrefab = TryFindVisualPrefab(preferredPrefabs)
                ?? TryFindVisualPrefab(FallbackVisualPrefabs);

            if (sourcePrefab != null)
            {
                GameObject? cloned = CloneZeroZdoVisualPrefab(sourcePrefab, $"{sourcePrefab.name}_Visual", scale);
                if (cloned != null)
                {
                    return cloned;
                }
            }

            // Headless/unavailable fallback: empty GameObject with subtle Light + tinted ParticleSystem.
            var fallback = new GameObject("FallbackVisual");
            fallback.hideFlags = HideFlags.HideAndDontSave;
            fallback.transform.localScale = scale;

            if (!GUIManager.IsHeadless())
            {
                Light light = fallback.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = fallbackColor;
                light.range = 2.6f;
                light.intensity = 1.0f;

                ParticleSystem ps = fallback.AddComponent<ParticleSystem>();
                var main = ps.main;
                main.loop = true;
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.4f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.08f, 0.28f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
                main.startColor = new ParticleSystem.MinMaxGradient(fallbackColor);
                main.maxParticles = 16;

                var emission = ps.emission;
                emission.enabled = true;
                emission.rateOverTime = 8f;

                var shape = ps.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.22f;

                ParticleSystemRenderer? psRenderer = fallback.GetComponent<ParticleSystemRenderer>();
                Material? mat = GetOrCreateCachedFallbackMaterial(fallbackColor);
                if (psRenderer != null && mat != null)
                {
                    psRenderer.sharedMaterial = mat;
                }

                ps.Play();
            }

            return fallback;
        }

        private static Vector3 ComputeGroundDeployPosition(Player player)
        {
            Vector3 origin = player.transform.position + player.transform.forward * 1.25f + Vector3.up * 1.0f;
            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                return hit.point + Vector3.up * 0.15f;
            }

            return player.transform.position + player.transform.forward * 1.25f;
        }

        private static Vector3 ComputeTarFlaskTargetPosition(Player player)
        {
            GameCamera? cam = GameCamera.instance;
            if (cam != null)
            {
                Transform camTf = cam.transform;
                if (Physics.Raycast(camTf.position, camTf.forward, out RaycastHit hit, 14f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    return hit.point + Vector3.up * 0.05f;
                }
            }

            return ComputeGroundDeployPosition(player);
        }

        private static ulong TryRaycastLivingPlayerSteamId(float maxDistance)
        {
            GameCamera? cam = GameCamera.instance;
            Player? local = Player.m_localPlayer;
            if (cam == null || local == null)
            {
                return 0UL;
            }

            Transform camTf = cam.transform;
            if (Physics.Raycast(camTf.position, camTf.forward, out RaycastHit hit, maxDistance + 1.0f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide))
            {
                Player? hitPlayer = hit.collider != null ? hit.collider.GetComponentInParent<Player>() : null;
                if (hitPlayer != null &&
                    hitPlayer != local &&
                    !hitPlayer.IsDead() &&
                    Vector3.Distance(local.transform.position, hitPlayer.transform.position) <= maxDistance + 0.5f &&
                    ReticleHealthBracketPatches.TryResolveSteamId(hitPlayer, out ulong sid))
                {
                    return sid;
                }
            }

            return 0UL;
        }

        private static bool TryRaycastCorpse(
            float maxDistance,
            bool unconfirmedOnly,
            out int corpseUid,
            out Vector3 hitPoint,
            out bool rejectedBecauseConfirmed)
        {
            corpseUid = 0;
            hitPoint = Vector3.zero;
            rejectedBecauseConfirmed = false;
            GameCamera? cam = GameCamera.instance;
            Player? local = Player.m_localPlayer;
            if (cam == null || local == null)
            {
                return false;
            }

            Transform camTf = cam.transform;
            if (Physics.Raycast(camTf.position, camTf.forward, out RaycastHit hit, maxDistance + 1.0f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide))
            {
                TttCorpseComponent? corpse = hit.collider != null
                    ? hit.collider.GetComponentInParent<TttCorpseComponent>()
                    : null;
                if (corpse != null)
                {
                    float distFromPlayer = Vector3.Distance(local.transform.position, corpse.transform.position);
                    if (distFromPlayer <= maxDistance + 0.5f)
                    {
                        if (unconfirmedOnly && corpse.IsConfirmed)
                        {
                            rejectedBecauseConfirmed = true;
                            return false;
                        }

                        int uid = corpse.CorpseUid;
                        if (uid > 0)
                        {
                            corpseUid = uid;
                            hitPoint = hit.point;
                            return true;
                        }
                    }
                }
            }

            // Flat-ragdoll aim-cone fallback for limbs that miss thin direct raycasts.
            // Zero-GC: iterate TttCorpseComponent.ActiveCorpses instead of FindObjectsByType.
            List<TttCorpseComponent> corpses = TttCorpseComponent.ActiveCorpses;
            TttCorpseComponent? best = null;
            float bestDot = maxDistance <= 5.0f ? 0.72f : 0.88f;
            float maxDistSq = maxDistance * maxDistance;
            Vector3 camPos = camTf.position;
            Vector3 camFwd = camTf.forward;
            Vector3 playerPos = local.transform.position;

            for (int i = corpses.Count - 1; i >= 0; i--)
            {
                TttCorpseComponent? c = corpses[i];
                if (c == null)
                {
                    corpses.RemoveAt(i);
                    continue;
                }

                if (c.CorpseUid <= 0)
                {
                    continue;
                }

                Vector3 cPos = c.transform.position;
                if ((cPos - playerPos).sqrMagnitude > maxDistSq)
                {
                    continue;
                }

                Vector3 toCorpse = cPos + Vector3.up * 0.25f - camPos;
                if (toCorpse.sqrMagnitude < 0.0001f)
                {
                    continue;
                }

                float dot = Vector3.Dot(camFwd, toCorpse.normalized);
                if (dot > bestDot)
                {
                    if (unconfirmedOnly && c.IsConfirmed)
                    {
                        rejectedBecauseConfirmed = true;
                        continue;
                    }

                    bestDot = dot;
                    best = c;
                }
            }

            if (best != null)
            {
                corpseUid = best.CorpseUid;
                hitPoint = best.transform.position;
                rejectedBecauseConfirmed = false;
                return true;
            }

            return false;
        }

        private static void SpawnClientRunicC4(int uid, Vector3 pos, float fuseSeconds = C4FuseSeconds)
        {
            var go = new GameObject($"TTT_RunicC4_{uid}");
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.position = pos;
            int pieceLayer = LayerMask.NameToLayer("piece");
            if (pieceLayer >= 0)
            {
                go.layer = pieceLayer;
            }

            BoxCollider interactCol = go.AddComponent<BoxCollider>();
            interactCol.center = new Vector3(0f, 0.25f, 0f);
            interactCol.size = new Vector3(0.60f, 0.45f, 0.60f);

            GameObject? visual = TttCustomModelBuilder.CreateTraitorRuneBombInstance(
                $"TTT_RunicC4_Model_{uid}",
                pos,
                Quaternion.identity,
                go.transform);
            if (visual != null)
            {
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                visual.transform.localScale = Vector3.one;
            }
            else
            {
                visual = CloneVanillaPropVisual(
                    RunicC4VisualPrefabs,
                    Vector3.one * 0.55f,
                    new Color(0.55f, 0.10f, 0.10f, 1f),
                    PrimitiveType.Cube);
                visual.transform.SetParent(go.transform, worldPositionStays: false);
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
            }

            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = Color.red;
            light.range = 4.5f;
            light.intensity = 2.0f;

            TttRunicC4Behaviour c4 = go.AddComponent<TttRunicC4Behaviour>();
            c4.Initialize(uid, fuseSeconds);
            ActiveC4ByUid[uid] = c4;
        }

        private static TttHealingStationBehaviour SpawnClientHealingStation(int uid, Vector3 pos, float initialPoolHp = DefaultHealingStationPoolHp)
        {
            var go = new GameObject($"TTT_HealingStation_{uid}");
            go.transform.position = pos;
            int pieceLayer = LayerMask.NameToLayer("piece");
            if (pieceLayer >= 0)
            {
                go.layer = pieceLayer;
            }

            BoxCollider interactCol = go.AddComponent<BoxCollider>();
            interactCol.center = new Vector3(0f, 0.45f, 0f);
            interactCol.size = new Vector3(0.95f, 0.90f, 0.95f);

            GameObject visual = CloneVanillaPropVisual(
                HealingStationVisualPrefabs,
                Vector3.one * 0.75f,
                new Color(0.24f, 0.85f, 0.42f, 1f),
                PrimitiveType.Cylinder);
            visual.transform.SetParent(go.transform, worldPositionStays: false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;

            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.35f, 0.95f, 0.48f, 1f);
            light.range = 5.0f;
            light.intensity = 1.8f;

            TttHealingStationBehaviour station = go.AddComponent<TttHealingStationBehaviour>();
            station.Initialize(uid, initialPoolHp);
            ActiveStationsByUid[uid] = station;
            return station;
        }

        private static void SpawnClientDecoy(int uid, Vector3 pos)
        {
            var go = new GameObject($"TTT_DecoyTotem_{uid}");
            go.transform.position = pos;
            int pieceLayer = LayerMask.NameToLayer("piece");
            if (pieceLayer >= 0)
            {
                go.layer = pieceLayer;
            }

            BoxCollider interactCol = go.AddComponent<BoxCollider>();
            interactCol.center = new Vector3(0f, 0.55f, 0f);
            interactCol.size = new Vector3(0.55f, 1.10f, 0.55f);

            GameObject visual = CloneVanillaPropVisual(
                DecoyVisualPrefabs,
                Vector3.one * 0.65f,
                new Color(0.62f, 0.22f, 0.78f, 1f),
                PrimitiveType.Capsule);
            visual.transform.SetParent(go.transform, worldPositionStays: false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;

            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.58f, 0.78f, 1.0f, 1f);
            light.range = 4.0f;
            light.intensity = 1.5f;

            TttDecoyTotemBehaviour decoy = go.AddComponent<TttDecoyTotemBehaviour>();
            decoy.Initialize(uid);
            ActiveDecoysByUid[uid] = decoy;
        }

        private static TttWardStoneBehaviour SpawnClientWardStone(int uid, Vector3 pos)
        {
            var go = new GameObject($"TTT_WardStone_{uid}");
            go.transform.position = pos;
            int pieceLayer = LayerMask.NameToLayer("piece");
            if (pieceLayer >= 0)
            {
                go.layer = pieceLayer;
            }

            BoxCollider interactCol = go.AddComponent<BoxCollider>();
            interactCol.center = new Vector3(0f, 0.55f, 0f);
            interactCol.size = new Vector3(0.60f, 1.15f, 0.60f);

            GameObject visual = CloneVanillaPropVisual(
                WardStoneVisualPrefabs,
                Vector3.one * 0.68f,
                new Color(0.24f, 0.78f, 0.96f, 1f),
                PrimitiveType.Capsule);
            visual.transform.SetParent(go.transform, worldPositionStays: false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;

            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.28f, 0.88f, 1.0f, 1f);
            light.range = 5.5f;
            light.intensity = 1.8f;

            TttWardStoneBehaviour ward = go.AddComponent<TttWardStoneBehaviour>();
            ward.Initialize(uid);
            ActiveWardsByUid[uid] = ward;
            return ward;
        }

        private static TttBanquetMeadBehaviour SpawnClientBanquetMead(int uid, Vector3 pos)
        {
            var go = new GameObject($"TTT_BanquetMead_{uid}");
            go.transform.position = pos;
            int pieceLayer = LayerMask.NameToLayer("piece");
            if (pieceLayer >= 0)
            {
                go.layer = pieceLayer;
            }

            BoxCollider interactCol = go.AddComponent<BoxCollider>();
            interactCol.center = new Vector3(0f, 0.42f, 0f);
            interactCol.size = new Vector3(0.75f, 0.85f, 0.75f);

            GameObject visual = CloneVanillaPropVisual(
                BanquetMeadVisualPrefabs,
                Vector3.one * 0.48f,
                new Color(0.86f, 0.58f, 0.16f, 1f),
                PrimitiveType.Cylinder);
            visual.transform.SetParent(go.transform, worldPositionStays: false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;

            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1.0f, 0.74f, 0.28f, 1f);
            light.range = 4.2f;
            light.intensity = 1.35f;

            TttBanquetMeadBehaviour mead = go.AddComponent<TttBanquetMeadBehaviour>();
            mead.Initialize(uid);
            ActiveMeadsByUid[uid] = mead;
            return mead;
        }

        internal static void UnregisterC4(int uid)
        {
            ActiveC4ByUid.Remove(uid);
        }

        internal static void RequestDestroyDecoy(int uid)
        {
            if (ZNet.instance != null && ZRoutedRpc.instance != null)
            {
                UnicastRpcBus.SendDeployShopObject(DecoyDestroyItemId, uid, 0f, 0f);
            }
        }

        private static float DistanceSquared(float x1, float y1, float z1, float x2, float y2, float z2)
        {
            float dx = x1 - x2;
            float dy = y1 - y2;
            float dz = z1 - z2;
            return dx * dx + dy * dy + dz * dz;
        }

        [HarmonyPatch(typeof(ZNet), nameof(ZNet.Update))]
        public static class ZNetUpdateArsenalServerTickPatch
        {
            private static void Postfix(ZNet __instance)
            {
                if (!IsEnabled || __instance == null || !__instance.IsServer())
                {
                    return;
                }

                EnsureServerEventsWired();
                TickServerC4Expiry();
            }
        }

        [HarmonyPatch(
            typeof(Humanoid),
            nameof(Humanoid.Pickup),
            new[] { typeof(GameObject), typeof(bool), typeof(bool) })]
        public static class HumanoidPickupMisfirePatch
        {
            private static void Prefix(Humanoid __instance, GameObject go, out ZDOID __state)
            {
                __state = ZDOID.None;
                if (!IsEnabled ||
                    ZNet.instance == null ||
                    __instance == null ||
                    __instance != Player.m_localPlayer ||
                    go == null)
                {
                    return;
                }

                ItemDrop? drop = go.GetComponent<ItemDrop>();
                if (drop == null || drop.m_itemData == null)
                {
                    return;
                }

                if (!VikingArsenalFactory.IsItemMatch(drop.m_itemData, "TTT_Arbalest", "Marksman Arbalest") &&
                    !VikingArsenalFactory.IsItemMatch(drop.m_itemData, "TTT_Arbalest", "Runic Arbalest"))
                {
                    return;
                }

                ZNetView? nview = drop.m_nview;
                if (nview == null || !nview.IsValid())
                {
                    return;
                }

                ZDO? zdo = nview.GetZDO();
                if (zdo != null && !zdo.m_uid.IsNone())
                {
                    __state = zdo.m_uid;
                }
            }

            private static void Postfix(Humanoid __instance, bool __result, ZDOID __state)
            {
                ZDOID pickedUid = __state;
                if (!__result ||
                    !IsEnabled ||
                    ZNet.instance == null ||
                    ZRoutedRpc.instance == null ||
                    __instance == null ||
                    __instance != Player.m_localPlayer ||
                    pickedUid.IsNone())
                {
                    return;
                }

                UnicastRpcBus.SendMisfirePickupClaim(unchecked((uint)pickedUid.UserID), pickedUid.ID);
            }
        }

        [HarmonyPatch(typeof(ItemDrop), nameof(ItemDrop.GetHoverText))]
        public static class ItemDropHoverTextRiggedHintPatch
        {
            private static void Postfix(ItemDrop __instance, ref string __result)
            {
                if (!IsEnabled ||
                    __instance == null ||
                    TttHudOverlay.LocalRole != TttRole.Traitor ||
                    KnownRiggedWeaponHints.Count == 0)
                {
                    return;
                }

                ZNetView? nview = __instance.m_nview;
                if (nview == null || !nview.IsValid())
                {
                    return;
                }

                ZDO? zdo = nview.GetZDO();
                if (zdo == null || zdo.m_uid.IsNone())
                {
                    return;
                }

                if (IsKnownRiggedWeaponHint(unchecked((int)zdo.m_uid.ID)))
                {
                    __result = string.IsNullOrEmpty(__result)
                        ? "<color=#FF4444>[RIGGED MISFIRE TRAP]</color>"
                        : __result + "\n<color=#FF4444>[RIGGED MISFIRE TRAP]</color>";
                }
            }
        }

        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.StartAttack), new[] { typeof(Character), typeof(bool) })]
        public static class HumanoidStartAttackArsenalPatch
        {
            private static bool Prefix(Humanoid __instance, bool secondaryAttack)
            {
                if (!IsEnabled || !(__instance is Player player) || player != Player.m_localPlayer)
                {
                    return true;
                }

                ItemDrop.ItemData? weapon = player.GetCurrentWeapon();
                if (weapon == null)
                {
                    return true;
                }

                // Viking Crowbar secondary shove 8s cooldown + mutator shove force scaling
                if (secondaryAttack && VikingArsenalFactory.IsItemMatch(weapon, "TTT_Crowbar", "Viking Crowbar"))
                {
                    if (Time.unscaledTime < _nextCrowbarShoveTime)
                    {
                        return false;
                    }

                    _nextCrowbarShoveTime = Time.unscaledTime + CrowbarShoveCooldownSeconds;
                    VikingArsenalFactory.ApplyDynamicCrowbarShoveForce(weapon, TttHudOverlay.CurrentRoundState.ActiveMutators);
                    return true;
                }

                bool isActivePhase = TttHudOverlay.CurrentRoundState.Phase == RoundPhase.Active;

                if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.RunicC4, "Runic C4"))
                {
                    if (!isActivePhase)
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Equipment can only be deployed during an active round");
                        return false;
                    }

                    Vector3 pos = ComputeGroundDeployPosition(player);
                    TttArsenalRuntime.RequestBriefCrouch(player, 0.65f);
                    player.m_zanim?.SetTrigger("interact");
                    TttArsenalRuntime.PlayGadgetCueAt(pos, TttArsenalRuntime.GadgetCueKind.Deploy);
                    player.UnequipItem(weapon, triggerEquipEffects: false);
                    player.GetInventory()?.RemoveOneItem(weapon);

                    TttConfigSnapshotPacket effCfg = TttEffectiveConfig.Current;
                    float clampedFuse = ClampC4FuseSeconds(
                        BuyMenuModal.SelectedC4FuseSeconds,
                        effCfg.C4FuseMinSeconds,
                        effCfg.C4FuseMaxSeconds);
                    int fuseSec = Mathf.Max(10, Mathf.RoundToInt(clampedFuse));

                    if (ZNet.instance != null && ZRoutedRpc.instance != null)
                    {
                        UnicastRpcBus.SendDeployShopObject($"{TttShopItemIds.RunicC4}:{fuseSec}", pos.x, pos.y, pos.z);
                    }

                    player.Message(MessageHud.MessageType.Center, $"Runic C4 Armed ({fuseSec}s)");
                    return false;
                }

                if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.HealingStation, "Runic Healing Station"))
                {
                    if (!isActivePhase)
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Equipment can only be deployed during an active round");
                        return false;
                    }

                    Vector3 pos = ComputeGroundDeployPosition(player);
                    player.m_zanim?.SetTrigger("interact");
                    TttArsenalRuntime.PlayGadgetCueAt(pos, TttArsenalRuntime.GadgetCueKind.Deploy);
                    player.UnequipItem(weapon, triggerEquipEffects: false);
                    player.GetInventory()?.RemoveOneItem(weapon);

                    if (ZNet.instance != null && ZRoutedRpc.instance != null)
                    {
                        UnicastRpcBus.SendDeployShopObject(TttShopItemIds.HealingStation, pos.x, pos.y, pos.z);
                    }

                    float poolHp = Mathf.Max(10f, TttEffectiveConfig.Current.HealingStationPoolHp);
                    player.Message(MessageHud.MessageType.Center, $"Healing Station Deployed ({poolHp:0} HP Pool)");
                    return false;
                }

                if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.Decoy, "Loki Decoy Totem"))
                {
                    if (!isActivePhase)
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Equipment can only be deployed during an active round");
                        return false;
                    }

                    Vector3 pos = ComputeGroundDeployPosition(player);
                    player.m_zanim?.SetTrigger("interact");
                    TttArsenalRuntime.PlayGadgetCueAt(pos, TttArsenalRuntime.GadgetCueKind.Deploy);
                    player.UnequipItem(weapon, triggerEquipEffects: false);
                    player.GetInventory()?.RemoveOneItem(weapon);

                    if (ZNet.instance != null && ZRoutedRpc.instance != null)
                    {
                        UnicastRpcBus.SendDeployShopObject(TttShopItemIds.Decoy, pos.x, pos.y, pos.z);
                    }

                    player.Message(MessageHud.MessageType.Center, "Loki Decoy Totem Deployed");
                    return false;
                }

                if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.WardStone, "Hugin's Ward Stone"))
                {
                    if (!isActivePhase)
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Equipment can only be deployed during an active round");
                        return false;
                    }

                    Vector3 pos = ComputeGroundDeployPosition(player);
                    player.m_zanim?.SetTrigger("swing_hammer");
                    TttArsenalRuntime.PlayGadgetCueAt(pos, TttArsenalRuntime.GadgetCueKind.Deploy);
                    player.UnequipItem(weapon, triggerEquipEffects: false);
                    player.GetInventory()?.RemoveOneItem(weapon);

                    if (ZNet.instance != null && ZRoutedRpc.instance != null)
                    {
                        UnicastRpcBus.SendDeployShopObject(TttShopItemIds.WardStone, pos.x, pos.y, pos.z);
                    }

                    float wardRadius = GetEffectiveWardRadiusMeters();
                    player.Message(MessageHud.MessageType.Center, $"Hugin's Ward Stone Deployed ({wardRadius:0}m Perimeter)");
                    return false;
                }

                if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.PoisonedMead, "Loki's Venom-Laced Mead"))
                {
                    if (!isActivePhase)
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Equipment can only be deployed during an active round");
                        return false;
                    }

                    Vector3 pos = ComputeGroundDeployPosition(player);
                    TttArsenalRuntime.RequestBriefCrouch(player, 0.65f);
                    player.m_zanim?.SetTrigger("interact");
                    TttArsenalRuntime.PlayGadgetCueAt(pos, TttArsenalRuntime.GadgetCueKind.Deploy);
                    TttValheimTwistsRuntime.SpawnClientVenomMistPuff(pos);
                    player.UnequipItem(weapon, triggerEquipEffects: false);
                    player.GetInventory()?.RemoveOneItem(weapon);

                    if (ZNet.instance != null && ZRoutedRpc.instance != null)
                    {
                        UnicastRpcBus.SendDeployShopObject(TttShopItemIds.PoisonedMead, pos.x, pos.y, pos.z);
                    }

                    player.Message(MessageHud.MessageType.TopLeft, "Loki's Venom deployed");
                    return false;
                }

                if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.OdinRavenHorn, "Odin's Raven Horn"))
                {
                    if (!isActivePhase)
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Odin's Raven Horn can only be used during an active round");
                        return false;
                    }

                    Vector3 pos = player.transform.position;
                    player.m_zanim?.SetTrigger("eat");
                    TttArsenalRuntime.PlayGadgetCueAt(pos, TttArsenalRuntime.GadgetCueKind.Horn);
                    TttValheimTwistsRuntime.SpawnClientSwoopingHuginVisual(pos);
                    if (ZNet.instance != null && ZRoutedRpc.instance != null)
                    {
                        UnicastRpcBus.SendSpecialGadget(SpecialGadgetEvent.OdinRavenScout, 0UL, pos.x, pos.y, pos.z);
                    }

                    return false;
                }

                if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.PocketPortal, "Bifrost Pocket Portal"))
                {
                    if (!isActivePhase)
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Bifrost Pocket Portal can only be used during an active round");
                        return false;
                    }

                    Vector3 pos = ComputeGroundDeployPosition(player);
                    player.m_zanim?.SetTrigger(_localPendingPortalAnchorB ? "gpower" : "swing_hammer");
                    TttArsenalRuntime.PlayGadgetCueAt(pos, TttArsenalRuntime.GadgetCueKind.Deploy);
                    if (ZNet.instance != null && ZRoutedRpc.instance != null)
                    {
                        UnicastRpcBus.SendSpecialGadget(SpecialGadgetEvent.PlacePocketPortalAnchor, 0UL, pos.x, pos.y, pos.z);
                    }

                    return false;
                }

                if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.TarFlask, "Gjall Tar Flask"))
                {
                    if (!isActivePhase)
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Gjall Tar Flask can only be used during an active round");
                        return false;
                    }

                    Vector3 pos = ComputeTarFlaskTargetPosition(player);
                    _lastLocalTarThrowOrigin = player.transform.position + Vector3.up * 1.55f + player.transform.forward * 0.30f;
                    _lastLocalTarThrowTarget = pos;
                    _lastLocalTarThrowTime = Time.time;
                    player.m_zanim?.SetTrigger("throw_bomb");
                    TttArsenalRuntime.PlayGadgetCueAt(pos, TttArsenalRuntime.GadgetCueKind.Deploy);
                    player.UnequipItem(weapon, triggerEquipEffects: false);
                    player.GetInventory()?.RemoveOneItem(weapon);
                    if (ZNet.instance != null && ZRoutedRpc.instance != null)
                    {
                        UnicastRpcBus.SendSpecialGadget(SpecialGadgetEvent.ThrowTarFlask, 0UL, pos.x, pos.y, pos.z);
                    }

                    return false;
                }

                if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.FramingVial, "Loki's Framing Vial"))
                {
                    if (!isActivePhase)
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Loki's Framing Vial can only be used during an active round");
                        return false;
                    }

                    Vector3 pos = player.transform.position;
                    ulong targetSteamId = TryRaycastLivingPlayerSteamId(6.0f);
                    player.m_zanim?.SetTrigger("knife_stab0");
                    TttArsenalRuntime.PlayGadgetCueAt(pos, TttArsenalRuntime.GadgetCueKind.Scan);
                    TttValheimTwistsRuntime.SpawnClientFramingShimmer(pos + player.transform.forward * 0.85f + Vector3.up * 0.90f);
                    if (ZNet.instance != null && ZRoutedRpc.instance != null)
                    {
                        UnicastRpcBus.SendSpecialGadget(SpecialGadgetEvent.ApplyFramingVial, targetSteamId, pos.x, pos.y, pos.z);
                    }

                    return false;
                }

                if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.MisfireCrossbow, "Cursed Loki Misfire Arbalest"))
                {
                    if (!isActivePhase)
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Equipment can only be deployed during an active round");
                        return false;
                    }

                    Vector3 pos = ComputeGroundDeployPosition(player);
                    player.m_zanim?.SetTrigger("interact");
                    TttArsenalRuntime.PlayGadgetCueAt(pos, TttArsenalRuntime.GadgetCueKind.Deploy);
                    player.UnequipItem(weapon, triggerEquipEffects: false);
                    player.GetInventory()?.RemoveOneItem(weapon);

                    if (ZNet.instance != null && ZRoutedRpc.instance != null)
                    {
                        UnicastRpcBus.SendDeployShopObject(TttShopItemIds.MisfireCrossbow, pos.x, pos.y, pos.z);
                    }

                    player.Message(MessageHud.MessageType.Center, "Rigged Marksman Arbalest Placed");
                    return false;
                }

                if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.Teleporter, "Bifrost Rune Teleporter"))
                {
                    if (!isActivePhase)
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Teleporter can only be used during an active round");
                        return false;
                    }

                    Vector3 pos = player.transform.position;
                    player.m_zanim?.SetTrigger("interact");
                    TttArsenalRuntime.PlayGadgetCueAt(pos, TttArsenalRuntime.GadgetCueKind.Scan);
                    if (ZNet.instance != null && ZRoutedRpc.instance != null)
                    {
                        SpecialGadgetEvent evt = secondaryAttack
                            ? SpecialGadgetEvent.TeleporterMark
                            : SpecialGadgetEvent.TeleporterWarp;
                        UnicastRpcBus.SendSpecialGadget(evt, 0UL, pos.x, pos.y, pos.z);
                    }
                    return false;
                }

                if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.FlareGun, "Muspelheim Flare Gun"))
                {
                    if (!isActivePhase)
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Equipment can only be used during an active round");
                        return false;
                    }

                    if (TryRaycastCorpse(FlareGunRangeMeters, unconfirmedOnly: false, out int corpseUid, out Vector3 hitPos, out _))
                    {
                        player.m_zanim?.SetTrigger("interact");
                        TttArsenalRuntime.PlayGadgetCueAt(player.transform.position, TttArsenalRuntime.GadgetCueKind.Flare);
                        player.UnequipItem(weapon, triggerEquipEffects: false);
                        player.GetInventory()?.RemoveOneItem(weapon);
                        UnicastRpcBus.SendCorpseTactical(CorpseTacticalAction.FlareBurn, corpseUid, hitPos.x, hitPos.y, hitPos.z);
                        player.Message(MessageHud.MessageType.Center, "Flare Gun Fired: Corpse Incinerated");
                    }
                    else
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Aim at a corpse within 15m to incinerate");
                    }
                    return false;
                }

                if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.CorpseMine, "Draugr Corpse Booby-Trap"))
                {
                    if (!isActivePhase)
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Equipment can only be used during an active round");
                        return false;
                    }

                    if (TryRaycastCorpse(CorpseMineRangeMeters, unconfirmedOnly: true, out int corpseUid, out Vector3 hitPos, out bool rejectedConfirmed))
                    {
                        player.m_zanim?.SetTrigger("interact");
                        TttArsenalRuntime.PlayGadgetCueAt(hitPos, TttArsenalRuntime.GadgetCueKind.Deploy);
                        player.UnequipItem(weapon, triggerEquipEffects: false);
                        player.GetInventory()?.RemoveOneItem(weapon);
                        UnicastRpcBus.SendCorpseTactical(CorpseTacticalAction.PlantMine, corpseUid, hitPos.x, hitPos.y, hitPos.z);
                        player.Message(MessageHud.MessageType.Center, "Corpse Booby-Trap Armed");
                    }
                    else if (rejectedConfirmed)
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Cannot booby-trap an already confirmed corpse");
                    }
                    else
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "Aim at an unconfirmed corpse within 4.5m");
                    }
                    return false;
                }

                if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.DnaScanner, "Odin's Rune DNA Scanner"))
                {
                    if (!isActivePhase)
                    {
                        player.Message(MessageHud.MessageType.TopLeft, "DNA Scanner can only be used during an active round");
                        return false;
                    }

                    if (TryRaycastCorpse(DnaScannerRangeMeters, unconfirmedOnly: false, out int corpseUid, out _, out _))
                    {
                        player.m_zanim?.SetTrigger("interact");
                        TttArsenalRuntime.PlayGadgetCueAt(player.transform.position, TttArsenalRuntime.GadgetCueKind.Scan);
                        if (ZNet.instance != null && ZRoutedRpc.instance != null)
                        {
                            UnicastRpcBus.SendSearchCorpse(corpseUid, covert: false);
                            UnicastRpcBus.SendSampleDna(corpseUid);
                        }

                        TttHudOverlay.NotifyToast("Odin's Rune DNA Scanner: Scanning corpse & sampling killer DNA...", 3.0f);
                        player.Message(MessageHud.MessageType.TopLeft, "Runic DNA Scan initiated");
                    }
                    else if (_localHasDnaPing)
                    {
                        float elapsed = Mathf.Max(0f, Time.unscaledTime - _localDnaPingReceivedTime);
                        float remaining = Mathf.Max(0f, _localDnaPingRemainingSec - elapsed);
                        if (remaining > 0f)
                        {
                            float dist = Vector3.Distance(player.transform.position, _localDnaPingPos);
                            TttHudOverlay.NotifyToast($"DNA Scanner Active: Killer trace ~{dist:0}m away ({remaining:0}s remaining)", 3.0f);
                        }
                        else
                        {
                            _localHasDnaPing = false;
                            TttHudOverlay.NotifyToast("DNA Scanner: No active DNA trace — aim at a corpse within 5.5m to scan", 3.0f);
                        }
                    }
                    else
                    {
                        TttHudOverlay.NotifyToast("DNA Scanner: No active DNA trace — aim at a corpse within 5.5m to scan", 3.0f);
                    }

                    return false;
                }

                if (VikingArsenalFactory.IsItemMatch(weapon, TttShopItemIds.GoldenCrossbow, "Odin's Golden Judgment") && !isActivePhase)
                {
                    player.Message(MessageHud.MessageType.TopLeft, "Odin's Golden Judgment can only be fired during an active round");
                    return false;
                }

                return true;
            }
        }

        public sealed class TttArsenalRuntime : MonoBehaviour
        {
            public enum GadgetCueKind
            {
                Deploy,
                Scan,
                Flare,
                Horn
            }

            private static readonly string[] WireNames = { "Red Wire", "Blue Wire", "Green Wire", "Yellow Wire" };

            private static TttArsenalRuntime? _instance;
            private static TttRunicC4Behaviour? _defuseTarget;
            private static bool _defuseModalOpen;
            private static AudioSource? _worldOneShotSource;
            private static AudioClip? _deployCueClip;
            private static AudioClip? _scanCueClip;
            private static AudioClip? _flareCueClip;
            private static AudioClip? _hornCueClip;
            private static bool _wasCrouchedBeforeDefuse;
            private static float _nextDefuseInteractAnimTime;
            private static bool _briefCrouchActive;
            private static bool _wasCrouchedBeforeBrief;
            private static float _briefCrouchEndTime;
            private bool _binocularZoomActive;

            public static bool IsDefuseModalOpen => _defuseModalOpen;

            public static void RequestBriefCrouch(Player? player, float durationSec)
            {
                if (player == null || player.IsDead() || GUIManager.IsHeadless())
                {
                    return;
                }

                if (!_briefCrouchActive)
                {
                    _wasCrouchedBeforeBrief = player.m_crouchToggled;
                }

                _briefCrouchActive = true;
                _briefCrouchEndTime = Time.time + Mathf.Clamp(durationSec, 0.2f, 2.0f);
                player.m_crouchToggled = true;
                player.m_zanim?.SetBool(Player.s_crouching, true);
            }

            public static void EnsureCreated()
            {
                if (_instance != null)
                {
                    return;
                }

                var go = new GameObject("ValheimTTT_ArsenalRuntime");
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<TttArsenalRuntime>();
            }

            public static void PlayGadgetCueAt(Vector3 position, GadgetCueKind kind)
            {
                AudioClip? clip = kind switch
                {
                    GadgetCueKind.Deploy => GetOrCreateDeployCueClip(),
                    GadgetCueKind.Scan => GetOrCreateScanCueClip(),
                    GadgetCueKind.Flare => GetOrCreateFlareCueClip(),
                    GadgetCueKind.Horn => GetOrCreateHornCueClip(),
                    _ => null
                };

                if (clip != null)
                {
                    PlayWorldClipAt(position, clip, kind == GadgetCueKind.Horn ? 0.65f : 0.45f);
                }
            }

            private static AudioClip? GetOrCreateDeployCueClip()
            {
                if (_deployCueClip != null) return _deployCueClip;
                try
                {
                    const int sampleRate = 22050;
                    const int len = 3307;
                    float[] samples = new float[len];
                    for (int i = 0; i < len; i++)
                    {
                        float t = i / (float)sampleRate;
                        float thud = Mathf.Sin(2f * Mathf.PI * (145f - 65f * t) * t) * Mathf.Exp(-t * 28f) * 0.55f;
                        float click = Mathf.Sin(2f * Mathf.PI * 1240f * t) * Mathf.Exp(-t * 65f) * 0.30f;
                        samples[i] = Mathf.Clamp(thud + click, -1f, 1f);
                    }
                    _deployCueClip = AudioClip.Create("TTT_GadgetDeploy", len, 1, sampleRate, stream: false);
                    _deployCueClip.SetData(samples, 0);
                }
                catch { return null; }
                return _deployCueClip;
            }

            private static AudioClip? GetOrCreateScanCueClip()
            {
                if (_scanCueClip != null) return _scanCueClip;
                try
                {
                    const int sampleRate = 22050;
                    const int len = 4410;
                    float[] samples = new float[len];
                    for (int i = 0; i < len; i++)
                    {
                        float t = i / (float)sampleRate;
                        float freq = 660f + 440f * (t / 0.20f);
                        samples[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * Mathf.Exp(-t * 14f) * 0.35f;
                    }
                    _scanCueClip = AudioClip.Create("TTT_GadgetScan", len, 1, sampleRate, stream: false);
                    _scanCueClip.SetData(samples, 0);
                }
                catch { return null; }
                return _scanCueClip;
            }

            private static AudioClip? GetOrCreateFlareCueClip()
            {
                if (_flareCueClip != null) return _flareCueClip;
                try
                {
                    const int sampleRate = 22050;
                    const int len = 6615;
                    float[] samples = new float[len];
                    uint rng = 0xF1A2E019u;
                    for (int i = 0; i < len; i++)
                    {
                        float t = i / (float)sampleRate;
                        rng = rng * 1664525u + 1013904223u;
                        float noise = ((rng >> 8) / 16777215f) * 2f - 1f;
                        float pop = Mathf.Sin(2f * Mathf.PI * 240f * t) * Mathf.Exp(-t * 42f) * 0.6f;
                        float hiss = noise * Mathf.Exp(-t * 8.5f) * 0.35f;
                        samples[i] = Mathf.Clamp(pop + hiss, -1f, 1f);
                    }
                    _flareCueClip = AudioClip.Create("TTT_GadgetFlare", len, 1, sampleRate, stream: false);
                    _flareCueClip.SetData(samples, 0);
                }
                catch { return null; }
                return _flareCueClip;
            }

            private static AudioClip? GetOrCreateHornCueClip()
            {
                if (_hornCueClip != null) return _hornCueClip;
                try
                {
                    const int sampleRate = 22050;
                    const int len = 11025;
                    float[] samples = new float[len];
                    for (int i = 0; i < len; i++)
                    {
                        float t = i / (float)sampleRate;
                        float env = Mathf.Clamp01(t / 0.06f) * Mathf.Exp(-t * 4.2f);
                        float fund = Mathf.Sin(2f * Mathf.PI * 261.63f * t) * 0.45f;
                        float fifth = Mathf.Sin(2f * Mathf.PI * 392.00f * t) * 0.25f;
                        float overtone = Mathf.Sin(2f * Mathf.PI * 523.25f * t) * 0.15f;
                        samples[i] = Mathf.Clamp((fund + fifth + overtone) * env, -1f, 1f);
                    }
                    _hornCueClip = AudioClip.Create("TTT_RavenHorn", len, 1, sampleRate, stream: false);
                    _hornCueClip.SetData(samples, 0);
                }
                catch { return null; }
                return _hornCueClip;
            }

            public static void PlayBoomAt(Vector3 position)
            {
                PlayWorldClipAt(position, TttRunicC4Behaviour.GetOrCreateBoomClip(), 0.95f);
            }

            public static void PlaySmiteAt(Vector3 position)
            {
                PlayWorldClipAt(position, GetOrCreateSmiteClip(), 0.95f);
            }

            private static AudioClip GetOrCreateSmiteClip()
            {
                if (_sharedSmiteClip != null)
                {
                    return _sharedSmiteClip;
                }

                const int sampleRate = 22050;
                const int len = 15435; // ~0.70s thunder crack + low rumble
                float[] samples = new float[len];
                uint seed = 0x5A17E123u;
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)sampleRate;
                    seed = seed * 1664525u + 1013904223u;
                    float noise = ((seed >> 8) / 16777215f) * 2f - 1f;
                    float crack = noise * Mathf.Exp(-t * 14f) * 0.65f;
                    float sub = Mathf.Sin(2f * Mathf.PI * (85f - 35f * t) * t) * Mathf.Exp(-t * 4.5f) * 0.55f;
                    float chime = Mathf.Sin(2f * Mathf.PI * 1175f * t) * Mathf.Exp(-t * 11f) * 0.28f;
                    samples[i] = Mathf.Clamp(crack + sub + chime, -1f, 1f);
                }

                _sharedSmiteClip = AudioClip.Create("TTT_GoldenSmite", len, 1, sampleRate, stream: false);
                _sharedSmiteClip.SetData(samples, 0);
                return _sharedSmiteClip;
            }

            private static void PlayWorldClipAt(Vector3 position, AudioClip? clip, float volume)
            {
                if (clip == null || GUIManager.IsHeadless())
                {
                    return;
                }

                try
                {
                    if (_worldOneShotSource == null)
                    {
                        var audioGo = new GameObject("ValheimTTT_WorldSfx3D");
                        DontDestroyOnLoad(audioGo);
                        AudioSource src = audioGo.AddComponent<AudioSource>();
                        src.spatialBlend = 1f;
                        src.minDistance = 4f;
                        src.maxDistance = 48f;
                        src.rolloffMode = AudioRolloffMode.Logarithmic;
                        src.playOnAwake = false;
                        src.loop = false;
                        _worldOneShotSource = src;
                    }

                    _worldOneShotSource.transform.position = position;
                    _worldOneShotSource.PlayOneShot(clip, volume);
                }
                catch
                {
                    // Ignore audio playback errors in headless mode.
                }
            }

            public static void OpenDefuseModal(TttRunicC4Behaviour c4)
            {
                if (c4 == null || c4.IsResolved)
                {
                    return;
                }

                _defuseTarget = c4;
                if (!_defuseModalOpen)
                {
                    _defuseModalOpen = true;
                    GUIManager.BlockInput(true);

                    Player? local = Player.m_localPlayer;
                    if (local != null && !local.IsDead())
                    {
                        _wasCrouchedBeforeDefuse = local.m_crouchToggled;
                        local.m_crouchToggled = true;
                        local.m_zanim?.SetBool(Player.s_crouching, true);
                        local.m_zanim?.SetTrigger("interact");
                        _nextDefuseInteractAnimTime = Time.time + 1.15f;
                    }
                }

                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }

            public static void CloseDefuseModal()
            {
                _defuseTarget = null;
                if (!_defuseModalOpen)
                {
                    return;
                }

                _defuseModalOpen = false;
                GUIManager.BlockInput(false);

                Player? local = Player.m_localPlayer;
                if (local != null && !local.IsDead() && !_wasCrouchedBeforeDefuse)
                {
                    local.m_crouchToggled = false;
                    local.m_zanim?.SetBool(Player.s_crouching, false);
                }

                if (ZNet.instance != null && !IsOtherBlockingUiOpen())
                {
                    Cursor.lockState = CursorLockMode.Locked;
                    Cursor.visible = false;
                }
            }

            private static bool IsOtherBlockingUiOpen()
            {
                if (Chat.instance != null && Chat.instance.HasFocus())
                {
                    return true;
                }

                return Menu.IsVisible() ||
                       InventoryGui.IsVisible() ||
                       Console.IsVisible() ||
                       TextInput.IsVisible() ||
                       BuyMenuModal.IsOpen ||
                       CorpseInspectModal.IsOpen ||
                       ScoreboardModal.IsPostSummaryInteractive;
            }

            private void Awake()
            {
                if (_instance != null && _instance != this)
                {
                    Destroy(gameObject);
                }
            }

            private void Update()
            {
                if (!IsEnabled || ZNet.instance == null)
                {
                    if (_defuseModalOpen)
                    {
                        CloseDefuseModal();
                    }
                    if (IsLocalEclipseActive || _localEclipseBlend > 0f)
                    {
                        ResetClientSabotageEffects();
                    }
                    return;
                }

                TickClientEclipseEffect(Time.deltaTime);

                if (_briefCrouchActive && !_defuseModalOpen && Time.time >= _briefCrouchEndTime)
                {
                    _briefCrouchActive = false;
                    Player? localBrief = Player.m_localPlayer;
                    if (localBrief != null && !localBrief.IsDead() && !_wasCrouchedBeforeBrief)
                    {
                        localBrief.m_crouchToggled = false;
                        localBrief.m_zanim?.SetBool(Player.s_crouching, false);
                    }
                }

                if (_defuseModalOpen)
                {
                    if (_defuseTarget == null || _defuseTarget.IsResolved)
                    {
                        CloseDefuseModal();
                        return;
                    }

                    Player? localDefuser = Player.m_localPlayer;
                    if (localDefuser != null && !localDefuser.IsDead())
                    {
                        localDefuser.m_crouchToggled = true;
                        localDefuser.m_zanim?.SetBool(Player.s_crouching, true);
                        if (Time.time >= _nextDefuseInteractAnimTime)
                        {
                            localDefuser.m_zanim?.SetTrigger("interact");
                            _nextDefuseInteractAnimTime = Time.time + 1.15f;
                        }
                    }

                    if (Input.GetKeyDown(KeyCode.Escape))
                    {
                        AnonymityHudPatches.MarkEscapeConsumed();
                        CloseDefuseModal();
                        return;
                    }
                }

                UpdateBinoculars();
                UpdateTeleporterMarkInput();
            }

            private void UpdateTeleporterMarkInput()
            {
                Player? local = Player.m_localPlayer;
                if (local == null || local.IsDead() || IsUiBlocking())
                {
                    return;
                }

                if (Input.GetMouseButtonDown(1) &&
                    VikingArsenalFactory.IsItemMatch(local.GetCurrentWeapon(), TttShopItemIds.Teleporter, "Bifrost Rune Teleporter"))
                {
                    if (TttHudOverlay.CurrentRoundState.Phase != RoundPhase.Active)
                    {
                        local.Message(MessageHud.MessageType.TopLeft, "Teleporter can only be used during an active round");
                        return;
                    }

                    Vector3 pos = local.transform.position;
                    UnicastRpcBus.SendSpecialGadget(SpecialGadgetEvent.TeleporterMark, 0UL, pos.x, pos.y, pos.z);
                }
            }

            private void UpdateBinoculars()
            {
                Player? local = Player.m_localPlayer;
                GameCamera? cam = GameCamera.instance;
                if (local == null || local.IsDead() || cam == null)
                {
                    ResetZoomIfActive(cam);
                    return;
                }

                bool holdingBinos = VikingArsenalFactory.IsItemMatch(
                    local.GetCurrentWeapon(),
                    TttShopItemIds.Binoculars,
                    "Watcher Binoculars");
                if (!holdingBinos)
                {
                    ResetZoomIfActive(cam);
                    return;
                }

                if (Input.GetMouseButton(1))
                {
                    cam.SetTempFOV(22f, 6f);
                    _binocularZoomActive = true;
                }
                else
                {
                    ResetZoomIfActive(cam);
                }

                if (Input.GetKeyDown(KeyCode.E) && !IsUiBlocking())
                {
                    Transform camTf = cam.transform;
                    // QueryTriggerInteraction.Ignore prevents invisible arena trigger volumes from blocking 26m corpse ID.
                    if (Physics.Raycast(camTf.position, camTf.forward, out RaycastHit hit, BinocularsRangeMeters, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    {
                        TttCorpseComponent? corpse = hit.collider != null
                            ? hit.collider.GetComponentInParent<TttCorpseComponent>()
                            : null;
                        if (corpse != null)
                        {
                            ZNetView? nview = corpse.GetComponent<ZNetView>();
                            int corpseUid = nview != null && nview.IsValid() && nview.GetZDO() != null
                                ? nview.GetZDO().GetInt(TttZdoKeys.CorpseUid, 0)
                                : 0;
                            if (corpseUid > 0)
                            {
                                UnicastRpcBus.SendSearchCorpse(corpseUid, covert: false);
                                local.Message(MessageHud.MessageType.TopLeft, "Binoculars: Corpse Identified");
                            }
                        }
                    }
                }
            }

            private void ResetZoomIfActive(GameCamera? cam)
            {
                if (_binocularZoomActive)
                {
                    _binocularZoomActive = false;
                    cam?.ResetTempFOV();
                }
            }

            private static bool IsUiBlocking()
            {
                if (IsDefuseModalOpen || TextInput.IsVisible() || ScoreboardModal.IsPostSummaryInteractive)
                {
                    return true;
                }

                if (Chat.instance != null && Chat.instance.HasFocus())
                {
                    return true;
                }

                return Console.IsVisible() || Menu.IsVisible() || InventoryGui.IsVisible() || BuyMenuModal.IsOpen || CorpseInspectModal.IsOpen;
            }

            private void OnGUI()
            {
                if (!_defuseModalOpen)
                {
                    return;
                }

                if (_defuseTarget == null || _defuseTarget.IsResolved)
                {
                    CloseDefuseModal();
                    return;
                }

                Matrix4x4 prevMatrix = TttUiScale.BeginGuiScale(out float virtualWidth, out float virtualHeight, out _);
                try
                {
                    bool hasDefuser = LocalOwnsDefuser;
                    const float w = 340f;
                    float h = hasDefuser ? 270f : 230f;
                    Rect rect = new Rect((virtualWidth - w) * 0.5f, (virtualHeight - h) * 0.5f, w, h);
                    GUI.Box(rect, $"Runic C4 Defusal ({_defuseTarget.RemainingFuse:0.0}s)");

                    GUILayout.BeginArea(new Rect(rect.x + 16f, rect.y + 32f, w - 32f, h - 44f));
                    if (hasDefuser)
                    {
                        if (GUILayout.Button("[DEFUSER] 100% Safe Disarm", GUILayout.Height(32f)))
                        {
                            _defuseTarget.AttemptSafeDefuserCut();
                            CloseDefuseModal();
                            GUILayout.EndArea();
                            return;
                        }
                        GUILayout.Space(6f);
                    }

                    GUILayout.Label("Cut the safe rune wire (1 in 4):");
                    for (int i = 0; i < WireNames.Length; i++)
                    {
                        if (GUILayout.Button(WireNames[i]))
                        {
                            _defuseTarget.AttemptWireCut(i);
                            CloseDefuseModal();
                            break;
                        }
                    }

                    GUILayout.Space(6f);
                    if (GUILayout.Button("Cancel [Esc]"))
                    {
                        AnonymityHudPatches.MarkEscapeConsumed();
                        CloseDefuseModal();
                    }
                    GUILayout.EndArea();
                }
                finally
                {
                    TttUiScale.EndGuiScale(prevMatrix);
                }
            }
        }
    }

    public sealed class TttRunicC4Behaviour : MonoBehaviour, Hoverable, Interactable
    {
        private static AudioClip? _sharedBeepClip;
        private static AudioClip? _sharedBoomClip;
        private static Material? _fuseSparkMat;
        private static Material? _defuseBlueSparkMat;
        private static Material? _defuseGreenSparkMat;
        private static Material? _shortCircuitMat;
        private static Material? _shortCircuitLineMat;

        private static readonly int EmissionColorPropId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color ArmedRuneBaseEmission = new Color(1.0f, 0.18f, 0.14f, 1.0f);
        private static readonly Color DefusedEmeraldEmission = new Color(0.14f, 0.72f, 0.38f, 1.0f);

        private int _uid;
        private float _initialFuseSeconds = 45f;
        private float _nextBeepTime;
        private float _nextSparkTime;
        private float _beepFlashIntensity = 0.8f;
        private Light? _light;
        private AudioSource? _audioSource;
        private Renderer[]? _cachedRenderers;
        private MaterialPropertyBlock? _mpb;

        public float RemainingFuse { get; private set; } = 45f;
        public bool IsResolved { get; private set; }

        public void Initialize(int uid, float fuseSeconds)
        {
            _uid = uid;
            _initialFuseSeconds = Mathf.Max(5f, fuseSeconds);
            RemainingFuse = fuseSeconds;
            _light = GetComponent<Light>();
            _nextBeepTime = 0f;
            _nextSparkTime = Time.time + 0.35f;
            _beepFlashIntensity = 0.8f;

            if (!GUIManager.IsHeadless())
            {
                _cachedRenderers = GetComponentsInChildren<Renderer>(includeInactive: false);
                _mpb = new MaterialPropertyBlock();

                _audioSource = gameObject.AddComponent<AudioSource>();
                _audioSource.spatialBlend = 1f;
                _audioSource.minDistance = 2f;
                _audioSource.maxDistance = 30f;
                _audioSource.rolloffMode = AudioRolloffMode.Logarithmic;
                _audioSource.playOnAwake = false;
                _audioSource.loop = false;
            }
        }

        private void Update()
        {
            if (IsResolved)
            {
                return;
            }

            RemainingFuse = Mathf.Max(0f, RemainingFuse - Time.deltaTime);

            float fuseFraction = Mathf.Clamp01(RemainingFuse / Mathf.Max(5f, _initialFuseSeconds));
            float curve = Mathf.Pow(fuseFraction, 1.6f);

            if (Time.time >= _nextBeepTime && RemainingFuse > 0f)
            {
                float targetPitchHz = Mathf.Lerp(1480f, 880f, curve);
                PlayBeep(targetPitchHz);
                _beepFlashIntensity = 4.2f;
                float interval = Mathf.Lerp(0.14f, 1.35f, curve);
                _nextBeepTime = Time.time + interval;
            }

            if (!GUIManager.IsHeadless() && Time.time >= _nextSparkTime && RemainingFuse > 0f)
            {
                float sparkT = Mathf.Clamp01((fuseFraction - 0.15f) / 0.85f);
                float sparkInterval = Mathf.Lerp(0.12f, 1.20f, sparkT);
                _nextSparkTime = Time.time + sparkInterval;
                int sparkCount = fuseFraction <= 0.25f ? 6 : 4;
                Color sparkColor = Color.Lerp(new Color(1.0f, 0.24f, 0.12f), new Color(1.0f, 0.72f, 0.18f), fuseFraction);
                SpawnSparkShower(transform.position + Vector3.up * 0.34f, sparkColor, sparkCount, 0.32f, 1.8f, ref _fuseSparkMat);
            }

            _beepFlashIntensity = Mathf.MoveTowards(_beepFlashIntensity, 0.65f, Time.deltaTime * 14f);
            if (_light != null)
            {
                _light.intensity = _beepFlashIntensity;
            }

            if (!GUIManager.IsHeadless())
            {
                float flashT = Mathf.InverseLerp(0.65f, 4.2f, _beepFlashIntensity);
                float emissionMult = Mathf.Lerp(0.85f, 4.10f, flashT);
                ApplyRuneEmissionColor(ArmedRuneBaseEmission * emissionMult);
            }
        }

        private void ApplyRuneEmissionColor(Color color)
        {
            if (_mpb == null || _cachedRenderers == null)
            {
                return;
            }

            for (int i = 0; i < _cachedRenderers.Length; i++)
            {
                Renderer? r = _cachedRenderers[i];
                if (r == null || r is ParticleSystemRenderer)
                {
                    continue;
                }

                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(EmissionColorPropId, color);
                r.SetPropertyBlock(_mpb);
            }
        }

        public string GetHoverText()
        {
            if (IsResolved)
            {
                return "Defused Runic C4";
            }

            string defuserTag = ShopTransactionService.LocalOwnsDefuser ? " (Defuser Ready)" : string.Empty;
            return $"Runic C4 ({RemainingFuse:0}s){defuserTag}\n[<color=yellow><b>E</b></color>] Cut Wire / Defuse";
        }

        public string GetHoverName() => "Runic C4";

        public float GetHoverOffset() => 0.35f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || IsResolved || user != Player.m_localPlayer)
            {
                return false;
            }

            ShopTransactionService.TttArsenalRuntime.OpenDefuseModal(this);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;

        public void AttemptWireCut(int wireIndex)
        {
            if (IsResolved)
            {
                return;
            }

            if (ZNet.instance != null && ZRoutedRpc.instance != null)
            {
                UnicastRpcBus.SendDefuseC4(_uid, wireIndex);
            }
        }

        public void AttemptSafeDefuserCut()
        {
            if (IsResolved || !ShopTransactionService.LocalOwnsDefuser)
            {
                return;
            }

            if (ZNet.instance != null && ZRoutedRpc.instance != null)
            {
                UnicastRpcBus.SendDefuseC4(_uid, -1);
            }
        }

        public void MarkDefused()
        {
            if (IsResolved)
            {
                return;
            }

            IsResolved = true;
            if (_light != null)
            {
                _light.color = new Color(0.22f, 0.90f, 0.50f);
                _light.intensity = 0.85f;
            }

            if (!GUIManager.IsHeadless())
            {
                ApplyRuneEmissionColor(DefusedEmeraldEmission);
                Vector3 sparkOrigin = transform.position + Vector3.up * 0.34f;
                SpawnSparkShower(sparkOrigin, new Color(0.22f, 0.85f, 1.0f), 8, 0.58f, 2.4f, ref _defuseBlueSparkMat);
                SpawnSparkShower(sparkOrigin, new Color(0.30f, 1.0f, 0.60f), 6, 0.52f, 2.0f, ref _defuseGreenSparkMat);
            }

            Player.m_localPlayer?.Message(MessageHud.MessageType.Center, "Runic C4 Defused!");
            ShopTransactionService.UnregisterC4(_uid);
            Destroy(gameObject, 2f);
        }

        public void DetonateVisual()
        {
            if (IsResolved)
            {
                return;
            }

            IsResolved = true;
            Vector3 pos = transform.position;
            if (!GUIManager.IsHeadless())
            {
                SpawnShortCircuitArc(pos + Vector3.up * 0.34f);
            }

            VikingArsenalFactory.SpawnSmokeCloud(pos);
            ShopTransactionService.TttArsenalRuntime.PlayBoomAt(pos);
            Player.m_localPlayer?.Message(MessageHud.MessageType.Center, "Runic C4 Detonated!");
            ShopTransactionService.UnregisterC4(_uid);
            Destroy(gameObject);
        }

        private static void SpawnSparkShower(
            Vector3 origin,
            Color color,
            int count,
            float lifetimeSec,
            float speed,
            ref Material? cachedMat)
        {
            if (GUIManager.IsHeadless() || count <= 0)
            {
                return;
            }

            if (cachedMat == null)
            {
                Shader? shader = Shader.Find("Particles/Standard Unlit")
                    ?? Shader.Find("Sprites/Default")
                    ?? Shader.Find("Unlit/Color");
                if (shader != null)
                {
                    cachedMat = new Material(shader) { color = color };
                }
            }
            else
            {
                cachedMat.color = color;
            }

            var root = new GameObject("TTT_C4SparkBurst");
            root.hideFlags = HideFlags.HideAndDontSave;
            root.transform.position = origin;

            TttSparkBurstBehaviour burst = root.AddComponent<TttSparkBurstBehaviour>();
            burst.Initialize(count, lifetimeSec, speed, cachedMat);
        }

        private static void SpawnShortCircuitArc(Vector3 origin)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            SpawnSparkShower(origin, new Color(1.0f, 0.17f, 0.17f), 10, 0.40f, 3.2f, ref _shortCircuitMat);

            var arcGo = new GameObject("TTT_C4ShortCircuitArc");
            arcGo.hideFlags = HideFlags.HideAndDontSave;
            arcGo.transform.position = origin;

            LineRenderer lr = arcGo.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = 7;
            lr.startWidth = 0.07f;
            lr.endWidth = 0.02f;
            lr.startColor = new Color(1.0f, 0.85f, 0.85f, 1.0f);
            lr.endColor = new Color(1.0f, 0.17f, 0.17f, 0.9f);
            if (_shortCircuitLineMat == null)
            {
                Shader? shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
                if (shader != null)
                {
                    _shortCircuitLineMat = new Material(shader);
                }
            }

            if (_shortCircuitLineMat != null)
            {
                lr.sharedMaterial = _shortCircuitLineMat;
            }

            Vector3 dir = UnityEngine.Random.onUnitSphere;
            dir.y = Mathf.Abs(dir.y) * 0.8f + 0.35f;
            dir.Normalize();
            for (int i = 0; i < 7; i++)
            {
                float frac = i / 6.0f;
                Vector3 jitter = i == 0 || i == 6
                    ? Vector3.zero
                    : new Vector3(
                        UnityEngine.Random.Range(-0.22f, 0.22f),
                        UnityEngine.Random.Range(-0.18f, 0.18f),
                        UnityEngine.Random.Range(-0.22f, 0.22f));
                lr.SetPosition(i, origin + dir * (frac * 1.45f) + jitter);
            }

            Light arcFlash = arcGo.AddComponent<Light>();
            arcFlash.type = LightType.Point;
            arcFlash.color = new Color(1.0f, 0.20f, 0.16f);
            arcFlash.range = 6.5f;
            arcFlash.intensity = 6.5f;

            Destroy(arcGo, 0.36f);
        }

        internal static AudioClip? GetOrCreateBoomClip()
        {
            if (_sharedBoomClip != null)
            {
                return _sharedBoomClip;
            }

            try
            {
                const int sampleRate = 22050;
                const int len = 19845; // ~0.90s explosion boom
                float[] samples = new float[len];
                uint seed = 0xC4B00471u;
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)sampleRate;
                    seed = seed * 1664525u + 1013904223u;
                    float noise = ((seed >> 8) / 16777215f) * 2f - 1f;
                    float blast = noise * Mathf.Exp(-t * 5.2f) * 0.70f;
                    float bass = Mathf.Sin(2f * Mathf.PI * (65f * Mathf.Exp(-t * 1.4f)) * t) * Mathf.Exp(-t * 3.4f) * 0.75f;
                    samples[i] = Mathf.Clamp(blast + bass, -1f, 1f);
                }

                _sharedBoomClip = AudioClip.Create("TTT_C4Boom", len, 1, sampleRate, stream: false);
                _sharedBoomClip.SetData(samples, 0);
            }
            catch
            {
                return null;
            }

            return _sharedBoomClip;
        }

        private void PlayBeep(float pitchHz = 980f)
        {
            if (_audioSource == null)
            {
                return;
            }

            try
            {
                if (_sharedBeepClip == null)
                {
                    const int sampleRate = 22050;
                    const int len = 1323;
                    float[] samples = new float[len];
                    for (int i = 0; i < len; i++)
                    {
                        float t = i / (float)sampleRate;
                        samples[i] = Mathf.Sin(2f * Mathf.PI * 980f * t) * Mathf.Exp(-t * 18f) * 0.4f;
                    }
                    _sharedBeepClip = AudioClip.Create("TTT_C4Beep", len, 1, sampleRate, stream: false);
                    _sharedBeepClip.SetData(samples, 0);
                }

                _audioSource.pitch = Mathf.Clamp(pitchHz / 980f, 0.5f, 2.0f);
                _audioSource.PlayOneShot(_sharedBeepClip, 0.72f);
            }
            catch
            {
                // Ignore audio playback errors in headless mode.
            }
        }
    }

    public sealed class TttHealingStationBehaviour : MonoBehaviour, Hoverable, Interactable
    {
        private static readonly int EmissionColorPropId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color HealingAuraEmission = new Color(0.24f, 0.78f, 0.38f, 1.0f);

        private int _uid;
        private float _maxPool = 200f;
        private float _remainingPool = 200f;
        private float _nextHealTime;
        private Light? _light;
        private Renderer[]? _cachedRenderers;
        private MaterialPropertyBlock? _mpb;

        public void Initialize(int uid, float initialPoolHp = 200f)
        {
            _uid = uid;
            float clamped = Mathf.Max(10f, initialPoolHp);
            _maxPool = clamped;
            _remainingPool = clamped;
            _nextHealTime = 0f;
            _light = GetComponent<Light>();
            if (!GUIManager.IsHeadless())
            {
                _cachedRenderers = GetComponentsInChildren<Renderer>(includeInactive: false);
                _mpb = new MaterialPropertyBlock();
            }
        }

        private void Update()
        {
            if (GUIManager.IsHeadless() || _remainingPool <= 0.5f)
            {
                return;
            }

            float poolRatio = Mathf.Clamp01(_remainingPool / Mathf.Max(1f, _maxPool));
            float wave = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 2.1f + _uid * 0.73f);
            float pulse = Mathf.Lerp(0.82f, 1.24f, wave) * (0.45f + 0.55f * poolRatio);

            if (_light != null)
            {
                _light.intensity = 1.75f * pulse;
            }

            if (_mpb != null && _cachedRenderers != null)
            {
                Color aura = HealingAuraEmission * (0.28f * pulse);
                for (int i = 0; i < _cachedRenderers.Length; i++)
                {
                    Renderer? r = _cachedRenderers[i];
                    if (r == null || r is ParticleSystemRenderer)
                    {
                        continue;
                    }

                    r.GetPropertyBlock(_mpb);
                    _mpb.SetColor(EmissionColorPropId, aura);
                    r.SetPropertyBlock(_mpb);
                }
            }
        }

        public void UpdateRemainingPool(float remainingPool)
        {
            _remainingPool = Mathf.Max(0f, remainingPool);
            if (_remainingPool > _maxPool)
            {
                _maxPool = _remainingPool;
            }
        }

        public void MarkDepleted()
        {
            _remainingPool = 0f;
            Destroy(gameObject);
        }

        public string GetHoverText()
        {
            if (_remainingPool <= 0.5f)
            {
                return "Runic Healing Station (Depleted)";
            }

            float tickHp = Mathf.Max(1f, TttEffectiveConfig.Current.HealingStationTickHp);
            return $"Runic Healing Station\nPool: {_remainingPool:0}/{_maxPool:0} HP\n[<color=yellow><b>E</b></color>] Heal (+{tickHp:0} HP/s)";
        }

        public string GetHoverName() => "Runic Healing Station";

        public float GetHoverOffset() => 0.45f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (!(user is Player player) || player != Player.m_localPlayer || player.IsDead())
            {
                return false;
            }

            if (_remainingPool <= 0f || Time.time < _nextHealTime)
            {
                return false;
            }

            float missing = Math.Max(0f, CombatMath.NormalizedHp - player.GetHealth());
            _nextHealTime = Time.time + 1.0f;

            if (missing > 0.1f)
            {
                float tickHp = Mathf.Max(1f, TttEffectiveConfig.Current.HealingStationTickHp);
                float heal = Mathf.Min(tickHp, Mathf.Min(_remainingPool, missing));
                _remainingPool = Mathf.Max(0f, _remainingPool - heal);
                player.Heal(heal, showText: false);
            }
            else
            {
                player.Message(MessageHud.MessageType.TopLeft, "Healing Station: Purging toxins / Full health");
            }

            if (ZNet.instance != null && ZRoutedRpc.instance != null)
            {
                UnicastRpcBus.SendHealStationUse(_uid);
            }

            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
    }

    public sealed class TttDecoyTotemBehaviour : MonoBehaviour, Hoverable, Interactable
    {
        private int _uid;

        public void Initialize(int uid)
        {
            _uid = uid;
        }

        public string GetHoverText() => "Loki Decoy Totem\n[<color=yellow><b>E</b></color>] Shatter Decoy";

        public string GetHoverName() => "Loki Decoy Totem";

        public float GetHoverOffset() => 0.5f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || !(user is Player player) || player != Player.m_localPlayer || player.IsDead())
            {
                return false;
            }

            ShopTransactionService.RequestDestroyDecoy(_uid);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
    }

    public sealed class TttWardStoneBehaviour : MonoBehaviour, Hoverable, Interactable
    {
        private static AudioClip? _sharedWardChimeClip;
        private static readonly Color IdleRuneColor = new Color(0.28f, 0.88f, 1.0f, 1.0f);
        private static readonly Color AlertRuneColor = new Color(1.0f, 0.28f, 0.16f, 1.0f);

        private static readonly string[] WardRunePrefabs = { "Ruby", "SurtlingCore" };

        private int _uid;
        private Light? _light;
        private AudioSource? _audioSource;
        private Transform? _floatingRune;
        private ParticleSystem? _runeParticles;
        private Light? _runeLight;
        private Material? _runeMaterial;
        private float _flashIntensity = 1.8f;
        private float _alertPulseTimer;
        private Vector3 _runeBaseScale = Vector3.one * 0.85f;

        public int Uid => _uid;

        public void Initialize(int uid)
        {
            _uid = uid;
            _light = GetComponent<Light>();
            _flashIntensity = 1.8f;
            _alertPulseTimer = 0f;

            if (!GUIManager.IsHeadless())
            {
                _audioSource = gameObject.AddComponent<AudioSource>();
                _audioSource.spatialBlend = 1f;
                _audioSource.minDistance = 3f;
                _audioSource.maxDistance = 36f;
                _audioSource.rolloffMode = AudioRolloffMode.Logarithmic;
                _audioSource.playOnAwake = false;
                _audioSource.loop = false;

                GameObject? runePrefab = ShopTransactionService.TryFindVisualPrefab(WardRunePrefabs);
                GameObject? runeGo = runePrefab != null
                    ? ShopTransactionService.CloneZeroZdoVisualPrefab(runePrefab, $"TTT_WardRuneCrystal_{uid}", _runeBaseScale)
                    : null;

                if (runeGo == null)
                {
                    runeGo = new GameObject($"TTT_WardRuneCrystal_{uid}");
                    runeGo.hideFlags = HideFlags.HideAndDontSave;
                    _runeBaseScale = Vector3.one;

                    _runeLight = runeGo.AddComponent<Light>();
                    _runeLight.type = LightType.Point;
                    _runeLight.color = IdleRuneColor;
                    _runeLight.range = 2.8f;
                    _runeLight.intensity = 1.4f;
                }

                runeGo.transform.SetParent(transform, worldPositionStays: false);
                runeGo.transform.localPosition = new Vector3(0f, 1.38f, 0f);
                runeGo.transform.localRotation = Quaternion.Euler(45f, 0f, 45f);
                runeGo.transform.localScale = _runeBaseScale;

                ParticleSystem ps = runeGo.AddComponent<ParticleSystem>();
                var main = ps.main;
                main.loop = true;
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.65f, 1.15f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.06f, 0.22f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.13f);
                main.startColor = new ParticleSystem.MinMaxGradient(IdleRuneColor);
                main.maxParticles = 18;

                var emission = ps.emission;
                emission.enabled = true;
                emission.rateOverTime = 9f;

                var shape = ps.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.14f;

                ParticleSystemRenderer? psRend = runeGo.GetComponent<ParticleSystemRenderer>();
                Shader? shader = Shader.Find("Particles/Standard Unlit")
                    ?? Shader.Find("Sprites/Default")
                    ?? Shader.Find("Unlit/Color");
                if (psRend != null && shader != null)
                {
                    _runeMaterial = new Material(shader) { color = Color.white };
                    psRend.sharedMaterial = _runeMaterial;
                }

                ps.Play();
                _runeParticles = ps;
                _floatingRune = runeGo.transform;
            }
        }

        public void TriggerChimePulse()
        {
            _flashIntensity = 5.5f;
            _alertPulseTimer = 0.50f;
            if (_light != null)
            {
                _light.intensity = _flashIntensity;
                _light.color = AlertRuneColor;
            }

            if (_runeLight != null)
            {
                _runeLight.intensity = 3.2f;
                _runeLight.color = AlertRuneColor;
            }

            if (_audioSource != null)
            {
                AudioClip? clip = GetOrCreateWardChimeClip();
                if (clip != null)
                {
                    _audioSource.PlayOneShot(clip, 0.9f);
                }
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            float alertT = 0f;
            if (_alertPulseTimer > 0f)
            {
                _alertPulseTimer = Mathf.Max(0f, _alertPulseTimer - dt);
                alertT = _alertPulseTimer / 0.50f;
            }

            Color currentRuneColor = Color.Lerp(IdleRuneColor, AlertRuneColor, alertT);

            if (_floatingRune != null)
            {
                float bobY = 1.38f + Mathf.Sin(Time.time * 2.4f) * 0.14f;
                _floatingRune.localPosition = new Vector3(0f, bobY, 0f);
                _floatingRune.Rotate(Vector3.up, (alertT > 0f ? 140f : 55f) * dt, Space.World);
                float scaleMult = Mathf.Lerp(1.0f, 1.40f, alertT);
                _floatingRune.localScale = _runeBaseScale * scaleMult;
            }

            if (_runeParticles != null)
            {
                var main = _runeParticles.main;
                main.startColor = new ParticleSystem.MinMaxGradient(currentRuneColor);
            }

            if (_runeLight != null)
            {
                _runeLight.color = currentRuneColor;
                _runeLight.intensity = Mathf.Lerp(1.35f, 3.2f, alertT);
            }

            if (_light != null)
            {
                float idlePulse = 1.55f + Mathf.Sin(Time.time * 2.2f) * 0.25f;
                if (_flashIntensity > idlePulse)
                {
                    _flashIntensity = Mathf.MoveTowards(_flashIntensity, idlePulse, dt * 4.5f);
                    _light.intensity = _flashIntensity;
                }
                else
                {
                    _light.intensity = idlePulse;
                }

                _light.color = currentRuneColor;
            }
        }

        private void OnDestroy()
        {
            if (_runeMaterial != null)
            {
                Destroy(_runeMaterial);
                _runeMaterial = null;
            }
        }

        public string GetHoverText()
        {
            float radius = ShopTransactionService.GetEffectiveWardRadiusMeters();
            string baseText = $"Hugin's Ward Stone\n<color=#66E0FF>Monitoring {radius:0}m radius for violence & corpse tampering</color>";
            TttRole localRole = TttHudOverlay.LocalRole;
            if ((localRole == TttRole.Traitor || localRole == TttRole.Jackal) &&
                !SilentDeathPatches.IsLocalPlayerSpectating &&
                !SilentDeathPatches.IsLocalDeathPending)
            {
                return baseText + "\n[<color=yellow><b>E</b></color>] Shatter Ward Stone";
            }

            return baseText;
        }

        public string GetHoverName() => "Hugin's Ward Stone";

        public float GetHoverOffset() => 0.55f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || !(user is Player player) || player != Player.m_localPlayer || player.IsDead())
            {
                return false;
            }

            if (SilentDeathPatches.IsLocalPlayerSpectating || SilentDeathPatches.IsLocalDeathPending)
            {
                return false;
            }

            TttRole localRole = TttHudOverlay.LocalRole;
            if (localRole != TttRole.Traitor && localRole != TttRole.Jackal)
            {
                return false;
            }

            if (ZNet.instance != null && ZRoutedRpc.instance != null)
            {
                Vector3 pos = transform.position;
                UnicastRpcBus.SendSpecialGadget(
                    SpecialGadgetEvent.ShatterWardStone,
                    (ulong)(uint)_uid,
                    pos.x,
                    pos.y,
                    pos.z);
            }

            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;

        private static AudioClip? GetOrCreateWardChimeClip()
        {
            if (_sharedWardChimeClip != null)
            {
                return _sharedWardChimeClip;
            }

            try
            {
                const int sampleRate = 22050;
                const int len = 17640; // ~0.80s resonant runic thunder chime
                float[] samples = new float[len];
                uint rng = 0xA4D5701Eu;
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)sampleRate;
                    rng = rng * 1664525u + 1013904223u;
                    float noise = ((rng >> 8) / 16777215f) * 2f - 1f;
                    float bell1 = Mathf.Sin(2f * Mathf.PI * 880f * t) * Mathf.Exp(-t * 4.2f) * 0.42f;
                    float bell2 = Mathf.Sin(2f * Mathf.PI * 1318.5f * t) * Mathf.Exp(-t * 5.0f) * 0.30f;
                    float thunder = noise * Mathf.Exp(-t * 11f) * 0.35f +
                                    Mathf.Sin(2f * Mathf.PI * 75f * t) * Mathf.Exp(-t * 5.5f) * 0.35f;
                    samples[i] = Mathf.Clamp(bell1 + bell2 + thunder, -1f, 1f);
                }

                _sharedWardChimeClip = AudioClip.Create("TTT_WardChime", len, 1, sampleRate, stream: false);
                _sharedWardChimeClip.SetData(samples, 0);
            }
            catch
            {
                return null;
            }

            return _sharedWardChimeClip;
        }
    }

    public sealed class TttBanquetMeadBehaviour : MonoBehaviour, Hoverable, Interactable
    {
        private static readonly int EmissionColorPropId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color WarmMeadAuraEmission = new Color(0.85f, 0.56f, 0.16f, 1.0f);

        private int _uid;
        private float _nextInteractTime;
        private Light? _light;
        private Renderer[]? _cachedRenderers;
        private MaterialPropertyBlock? _mpb;

        public void Initialize(int uid)
        {
            _uid = uid;
            _nextInteractTime = 0f;
            _light = GetComponent<Light>();
            if (!GUIManager.IsHeadless())
            {
                _cachedRenderers = GetComponentsInChildren<Renderer>(includeInactive: false);
                _mpb = new MaterialPropertyBlock();
            }
        }

        private void Update()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            float wave = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 1.85f + _uid * 1.17f);
            float pulse = Mathf.Lerp(0.84f, 1.20f, wave);

            if (_light != null)
            {
                _light.intensity = 1.35f * pulse;
            }

            if (_mpb != null && _cachedRenderers != null)
            {
                Color aura = WarmMeadAuraEmission * (0.22f * pulse);
                for (int i = 0; i < _cachedRenderers.Length; i++)
                {
                    Renderer? r = _cachedRenderers[i];
                    if (r == null || r is ParticleSystemRenderer)
                    {
                        continue;
                    }

                    r.GetPropertyBlock(_mpb);
                    _mpb.SetColor(EmissionColorPropId, aura);
                    r.SetPropertyBlock(_mpb);
                }
            }
        }

        public string GetHoverText()
        {
            float meadHealHp = ShopTransactionService.GetEffectiveMeadHealHp();
            return $"Banquet Mead Tankard\n[<color=yellow><b>E</b></color>] Drink Mead (+{meadHealHp:0} HP)";
        }

        public string GetHoverName() => "Banquet Mead";

        public float GetHoverOffset() => 0.45f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || !(user is Player player) || player != Player.m_localPlayer || player.IsDead())
            {
                return false;
            }

            if (SilentDeathPatches.IsLocalPlayerSpectating || SilentDeathPatches.IsLocalDeathPending)
            {
                return false;
            }

            if (Time.time < _nextInteractTime)
            {
                return false;
            }

            _nextInteractTime = Time.time + 1.0f;
            player.m_zanim?.SetTrigger("eat");
            ShopTransactionService.TttArsenalRuntime.PlayGadgetCueAt(transform.position, ShopTransactionService.TttArsenalRuntime.GadgetCueKind.Deploy);

            if (ZNet.instance != null && ZRoutedRpc.instance != null)
            {
                Vector3 pos = transform.position;
                UnicastRpcBus.SendSpecialGadget(
                    SpecialGadgetEvent.DrinkBanquetMead,
                    (ulong)(uint)_uid,
                    pos.x,
                    pos.y,
                    pos.z);
            }

            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
    }

    internal sealed class TttSparkBurstBehaviour : MonoBehaviour
    {
        private static Material? _sharedSparkParticleMat;
        private float _destroyAtElapsed = 0.55f;
        private float _elapsed;

        public void Initialize(int count, float lifetimeSec, float speed, Material? mat)
        {
            float life = Mathf.Max(0.15f, lifetimeSec);
            _destroyAtElapsed = life + 0.15f;
            _elapsed = 0f;

            if (GUIManager.IsHeadless())
            {
                return;
            }

            Color sparkColor = mat != null ? mat.color : new Color(1.0f, 0.78f, 0.28f, 1.0f);
            short burstCount = (short)Mathf.Clamp(count, 1, 64);

            ParticleSystem ps = gameObject.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = false;
            main.duration = life;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.55f, life);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.65f, speed * 1.15f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.085f);
            main.startColor = new ParticleSystem.MinMaxGradient(sparkColor);
            main.gravityModifier = 0.78f;
            main.maxParticles = Mathf.Max(16, count * 2);

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, burstCount) });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.08f;

            ParticleSystemRenderer? psRenderer = gameObject.GetComponent<ParticleSystemRenderer>();
            if (psRenderer != null)
            {
                if (_sharedSparkParticleMat == null)
                {
                    Shader? shader = Shader.Find("Particles/Standard Unlit")
                        ?? Shader.Find("Sprites/Default")
                        ?? Shader.Find("Unlit/Color");
                    if (shader != null)
                    {
                        _sharedSparkParticleMat = new Material(shader) { color = Color.white };
                    }
                }

                if (_sharedSparkParticleMat != null)
                {
                    psRenderer.sharedMaterial = _sharedSparkParticleMat;
                }
                else if (mat != null)
                {
                    psRenderer.sharedMaterial = mat;
                }
            }

            ps.Play();

            // Optional zero-ZDO Valheim despawn puff on heavier short-circuit bursts.
            if (count >= 10 && ZNetScene.instance != null)
            {
                GameObject? vfxPrefab = ZNetScene.instance.GetPrefab("vfx_odin_despawn");
                if (vfxPrefab != null)
                {
                    GameObject? vfx = ShopTransactionService.CloneZeroZdoVisualPrefab(
                        vfxPrefab,
                        "TTT_SparkBurst_OdinVfx",
                        Vector3.one * 0.35f);
                    if (vfx != null)
                    {
                        ZSFX[] sfxs = vfx.GetComponentsInChildren<ZSFX>(includeInactive: true);
                        for (int i = 0; i < sfxs.Length; i++)
                        {
                            if (sfxs[i] != null)
                            {
                                DestroyImmediate(sfxs[i]);
                            }
                        }

                        AudioSource[] audioSources = vfx.GetComponentsInChildren<AudioSource>(includeInactive: true);
                        for (int i = 0; i < audioSources.Length; i++)
                        {
                            if (audioSources[i] != null)
                            {
                                DestroyImmediate(audioSources[i]);
                            }
                        }

                        vfx.transform.position = transform.position;
                        Destroy(vfx, 1.2f);
                    }
                }
            }
        }

        private void Update()
        {
            _elapsed += Time.deltaTime;
            if (_elapsed >= _destroyAtElapsed)
            {
                Destroy(gameObject);
            }
        }
    }
}
