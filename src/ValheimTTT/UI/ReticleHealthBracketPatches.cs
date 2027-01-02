using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Death;
using ValheimTTT.Network;
using ValheimTTT.Server;
using ValheimTTT.Spectator;

namespace ValheimTTT.UI
{
    public static class ReticleHealthBracketPatches
    {
        private const float HunterCloakRevealDistanceMeters = 4.0f;
        private const float DenseMistNameplateMaxDistanceMeters = 4.0f;
        private const float RavenScoutNameplateMaxDistanceMeters = 6.0f;
        private const int MaxSanitizedNameCacheEntries = 128;
        private const int DetectiveHaloSegments = 24;
        private const float DetectiveHaloRadiusMeters = 0.24f;

        private sealed class CachedRoleNameplates
        {
            public string Traitor = string.Empty;
            public string TraitorDisguised = string.Empty;
            public string Detective = string.Empty;
            public string Infected = string.Empty;
        }

        private static readonly HashSet<ulong> FellowTraitorIds = new HashSet<ulong>();
        private static readonly HashSet<ulong> DetectiveIds = new HashSet<ulong>();
        private static readonly HashSet<ulong> DisguisedSteamIds = new HashSet<ulong>();
        private static readonly HashSet<ulong> HauntedSteamIds = new HashSet<ulong>();
        private static readonly HashSet<ulong> InfectedSteamIds = new HashSet<ulong>();
        private static readonly HashSet<ulong> CloakedHunterSteamIds = new HashSet<ulong>();
        private static readonly Dictionary<Player, GameObject> DetectiveHalos = new Dictionary<Player, GameObject>();
        private static readonly Dictionary<Player, GameObject> PhantomSmokeEffects = new Dictionary<Player, GameObject>();
        private static readonly Dictionary<Player, GameObject> InfectedMiasmaEffects = new Dictionary<Player, GameObject>();
        private static readonly Dictionary<Player, List<(Renderer Renderer, ShadowCastingMode OriginalMode)>> CloakedHunterRenderers =
            new Dictionary<Player, List<(Renderer, ShadowCastingMode)>>();
        private static readonly Dictionary<TttBotAvatar, GameObject> BotDetectiveHalos = new Dictionary<TttBotAvatar, GameObject>();
        private static readonly Dictionary<TttBotAvatar, GameObject> BotPhantomSmokeEffects = new Dictionary<TttBotAvatar, GameObject>();
        private static readonly Dictionary<TttBotAvatar, GameObject> BotInfectedMiasmaEffects = new Dictionary<TttBotAvatar, GameObject>();
        private static readonly Dictionary<TttBotAvatar, List<(Renderer Renderer, ShadowCastingMode OriginalMode)>> BotCloakedHunterRenderers =
            new Dictionary<TttBotAvatar, List<(Renderer, ShadowCastingMode)>>();

        // Precomputed rich-text bracket labels indexed by (int)HealthBracket (0..4).
        private static readonly string[] BracketRichTexts =
        {
            $"<color={CombatMath.GetHealthBracketHexColor(HealthBracket.Healthy)}>{CombatMath.GetHealthBracketLabel(HealthBracket.Healthy)}</color>",
            $"<color={CombatMath.GetHealthBracketHexColor(HealthBracket.Hurt)}>{CombatMath.GetHealthBracketLabel(HealthBracket.Hurt)}</color>",
            $"<color={CombatMath.GetHealthBracketHexColor(HealthBracket.Wounded)}>{CombatMath.GetHealthBracketLabel(HealthBracket.Wounded)}</color>",
            $"<color={CombatMath.GetHealthBracketHexColor(HealthBracket.BadlyWounded)}>{CombatMath.GetHealthBracketLabel(HealthBracket.BadlyWounded)}</color>",
            $"<color={CombatMath.GetHealthBracketHexColor(HealthBracket.NearDeath)}>{CombatMath.GetHealthBracketLabel(HealthBracket.NearDeath)}</color>"
        };

        private static readonly Dictionary<ZDOID, (ulong SteamId, string SanitizedName)> PlayerInfoCache =
            new Dictionary<ZDOID, (ulong, string)>();
        private static readonly Dictionary<string, string> _sanitizedNameCache =
            new Dictionary<string, string>(32, StringComparer.Ordinal);
        private static readonly Dictionary<string, CachedRoleNameplates> _roleNameplateCache =
            new Dictionary<string, CachedRoleNameplates>(32, StringComparer.Ordinal);
        private static readonly RaycastHit[] SmokeRaycastScratch = new RaycastHit[16];
        private static readonly Collider[] SmokeOverlapScratch = new Collider[8];
        private static readonly HashSet<Player> ActiveDetectivesScratch = new HashSet<Player>();
        private static readonly List<Player> HalosToRemoveScratch = new List<Player>(8);
        private static readonly HashSet<Player> ActiveHauntedScratch = new HashSet<Player>();
        private static readonly List<Player> SmokeToRemoveScratch = new List<Player>(8);
        private static readonly HashSet<Player> ActiveInfectedScratch = new HashSet<Player>();
        private static readonly List<Player> MiasmaToRemoveScratch = new List<Player>(8);
        private static readonly HashSet<Player> ActiveCloakedScratch = new HashSet<Player>();
        private static readonly List<Player> CloaksToRestoreScratch = new List<Player>(8);
        private static readonly HashSet<TttBotAvatar> ActiveBotDetectivesScratch = new HashSet<TttBotAvatar>();
        private static readonly List<TttBotAvatar> BotHalosToRemoveScratch = new List<TttBotAvatar>(8);
        private static readonly HashSet<TttBotAvatar> ActiveBotHauntedScratch = new HashSet<TttBotAvatar>();
        private static readonly List<TttBotAvatar> BotSmokeToRemoveScratch = new List<TttBotAvatar>(8);
        private static readonly HashSet<TttBotAvatar> ActiveBotInfectedScratch = new HashSet<TttBotAvatar>();
        private static readonly List<TttBotAvatar> BotMiasmaToRemoveScratch = new List<TttBotAvatar>(8);
        private static readonly HashSet<TttBotAvatar> ActiveBotCloakedScratch = new HashSet<TttBotAvatar>();
        private static readonly List<TttBotAvatar> BotCloaksToRestoreScratch = new List<TttBotAvatar>(8);
        private static readonly List<Renderer> HunterRendererScratch = new List<Renderer>(32);

        private static bool _eventsWired;
        private static TttRole _localRole = TttRole.None;
        private static Material? _detectiveHaloMaterial;
        private static Material? _detectiveMotesMaterial;
        private static Material? _phantomSmokeMaterial;
        private static Material? _infectedMiasmaMaterial;
        private static int _solidLosMask;
        private static float _nextDetectiveHaloCheckTime;
        private static float _nextPhantomSmokeCheckTime;
        private static float _nextInfectedMiasmaCheckTime;
        private static float _nextHunterCloakCheckTime;

        private static bool IsEnabled => TttSessionGate.IsActiveOrHeadlessTest;

        public static string CurrentReticleTargetName { get; private set; } = string.Empty;

        public static void Reset()
        {
            _localRole = TttRole.None;
            CurrentReticleTargetName = string.Empty;
            _nextDetectiveHaloCheckTime = 0f;
            _nextPhantomSmokeCheckTime = 0f;
            _nextInfectedMiasmaCheckTime = 0f;
            _nextHunterCloakCheckTime = 0f;
            FellowTraitorIds.Clear();
            DetectiveIds.Clear();
            DisguisedSteamIds.Clear();
            HauntedSteamIds.Clear();
            InfectedSteamIds.Clear();
            CloakedHunterSteamIds.Clear();
            PlayerInfoCache.Clear();
            _sanitizedNameCache.Clear();
            _roleNameplateCache.Clear();
            ActiveDetectivesScratch.Clear();
            HalosToRemoveScratch.Clear();
            ActiveHauntedScratch.Clear();
            SmokeToRemoveScratch.Clear();
            ActiveInfectedScratch.Clear();
            MiasmaToRemoveScratch.Clear();
            ActiveCloakedScratch.Clear();
            CloaksToRestoreScratch.Clear();
            ActiveBotDetectivesScratch.Clear();
            BotHalosToRemoveScratch.Clear();
            ActiveBotHauntedScratch.Clear();
            BotSmokeToRemoveScratch.Clear();
            ActiveBotInfectedScratch.Clear();
            BotMiasmaToRemoveScratch.Clear();
            ActiveBotCloakedScratch.Clear();
            BotCloaksToRestoreScratch.Clear();
            HunterRendererScratch.Clear();
            ClearAllDetectiveHalos();
            ClearAllPhantomSmokeEffects();
            ClearAllInfectedMiasmaEffects();
            RestoreAllCloakedHunterRenderers();
        }

        public static void WireEvents()
        {
            if (_eventsWired)
            {
                return;
            }

            _eventsWired = true;
            UnicastRpcBus.OnRoleAssigned -= OnRoleAssigned;
            UnicastRpcBus.OnRoundStateReceived -= OnRoundStateReceived;
            UnicastRpcBus.OnDisguiserSyncReceived -= SetPlayerDisguised;
            UnicastRpcBus.OnPhantomHauntSyncReceived -= OnPhantomHauntSyncReceived;
            UnicastRpcBus.OnModeAuraSyncReceived -= UpdateModeAuras;
            TttEffectiveConfig.OnEffectiveConfigChanged -= OnEffectiveConfigChanged;

            UnicastRpcBus.OnRoleAssigned += OnRoleAssigned;
            UnicastRpcBus.OnRoundStateReceived += OnRoundStateReceived;
            UnicastRpcBus.OnDisguiserSyncReceived += SetPlayerDisguised;
            UnicastRpcBus.OnPhantomHauntSyncReceived += OnPhantomHauntSyncReceived;
            UnicastRpcBus.OnModeAuraSyncReceived += UpdateModeAuras;
            TttEffectiveConfig.OnEffectiveConfigChanged += OnEffectiveConfigChanged;
        }

        private static void OnEffectiveConfigChanged(TttConfigSnapshotPacket snapshot)
        {
            _nextDetectiveHaloCheckTime = 0f;
            if (snapshot != null && !snapshot.DetectiveHaloEnabled && (DetectiveHalos.Count > 0 || BotDetectiveHalos.Count > 0))
            {
                ClearAllDetectiveHalos();
            }
        }

        public static void UpdateModeAuras(ModeAuraSyncPacket pkt)
        {
            InfectedSteamIds.Clear();
            CloakedHunterSteamIds.Clear();

            if (pkt != null)
            {
                if (pkt.InfectedSteamIds != null)
                {
                    for (int i = 0; i < pkt.InfectedSteamIds.Length; i++)
                    {
                        if (pkt.InfectedSteamIds[i] != 0UL)
                        {
                            InfectedSteamIds.Add(pkt.InfectedSteamIds[i]);
                        }
                    }
                }

                if (pkt.CloakedHunterSteamIds != null)
                {
                    for (int i = 0; i < pkt.CloakedHunterSteamIds.Length; i++)
                    {
                        if (pkt.CloakedHunterSteamIds[i] != 0UL)
                        {
                            CloakedHunterSteamIds.Add(pkt.CloakedHunterSteamIds[i]);
                        }
                    }
                }
            }

            _nextInfectedMiasmaCheckTime = 0f;
            _nextHunterCloakCheckTime = 0f;

            if (InfectedSteamIds.Count == 0 && (InfectedMiasmaEffects.Count > 0 || BotInfectedMiasmaEffects.Count > 0))
            {
                ClearAllInfectedMiasmaEffects();
            }

            if (CloakedHunterSteamIds.Count == 0 && (CloakedHunterRenderers.Count > 0 || BotCloakedHunterRenderers.Count > 0))
            {
                RestoreAllCloakedHunterRenderers();
            }
        }

        private static void OnPhantomHauntSyncReceived(ulong[] hauntedSteamIds)
        {
            HauntedSteamIds.Clear();
            if (hauntedSteamIds != null)
            {
                for (int i = 0; i < hauntedSteamIds.Length; i++)
                {
                    if (hauntedSteamIds[i] != 0UL)
                    {
                        HauntedSteamIds.Add(hauntedSteamIds[i]);
                    }
                }
            }

            _nextPhantomSmokeCheckTime = 0f;
            if (HauntedSteamIds.Count == 0 && (PhantomSmokeEffects.Count > 0 || BotPhantomSmokeEffects.Count > 0))
            {
                ClearAllPhantomSmokeEffects();
            }
        }

        private static void OnRoleAssigned(RoleAssignmentPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            _localRole = pkt.Role;
            FellowTraitorIds.Clear();
            DetectiveIds.Clear();

            if (pkt.FellowTraitorSteamIds != null)
            {
                for (int i = 0; i < pkt.FellowTraitorSteamIds.Length; i++)
                {
                    FellowTraitorIds.Add(pkt.FellowTraitorSteamIds[i]);
                }
            }

            if (pkt.DetectiveSteamIds != null)
            {
                for (int i = 0; i < pkt.DetectiveSteamIds.Length; i++)
                {
                    DetectiveIds.Add(pkt.DetectiveSteamIds[i]);
                }
            }

            // Immediately refresh Detective halos on mid-round promotions (e.g. Deputy -> Detective) or role swaps.
            _nextDetectiveHaloCheckTime = 0f;
            if (DetectiveIds.Count == 0 && (DetectiveHalos.Count > 0 || BotDetectiveHalos.Count > 0))
            {
                ClearAllDetectiveHalos();
            }
        }

        private static void OnRoundStateReceived(RoundStatePacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            if (pkt.Phase == RoundPhase.Wait || pkt.Phase == RoundPhase.Prep)
            {
                Reset();
            }
        }

        public static void SetPlayerDisguised(ulong steamId, bool disguised)
        {
            if (steamId == 0UL)
            {
                return;
            }

            if (disguised)
            {
                DisguisedSteamIds.Add(steamId);
            }
            else
            {
                DisguisedSteamIds.Remove(steamId);
            }
        }

        public static void SetCharacterDisguised(string playerName, bool disguised)
        {
            if (string.IsNullOrEmpty(playerName) || ZNet.instance == null || ZNet.instance.m_players == null)
            {
                return;
            }

            var players = ZNet.instance.m_players;
            for (int i = 0; i < players.Count; i++)
            {
                ZNet.PlayerInfo info = players[i];
                if (!string.Equals(info.m_name, playerName, StringComparison.Ordinal))
                {
                    continue;
                }

                if (TryExtractSteamId(info, out ulong steamId))
                {
                    SetPlayerDisguised(steamId, disguised);
                }
            }
        }

        public static void ClearDisguisedPlayers()
        {
            DisguisedSteamIds.Clear();
        }

        private static bool IsPlayerDisguised(Player target, out ulong steamId)
        {
            steamId = 0UL;
            if (target == null)
            {
                return false;
            }

            return TryResolveSteamId(target, out steamId) && DisguisedSteamIds.Contains(steamId);
        }

        internal static bool TryResolveSteamId(Player target, out ulong steamId)
        {
            steamId = 0UL;
            if (target == null)
            {
                return false;
            }

            if (TryGetCachedPlayerInfo(target, out ulong cachedSteamId, out _))
            {
                steamId = cachedSteamId;
                return cachedSteamId != 0UL;
            }

            return false;
        }

        private static bool TryGetCachedPlayerInfo(Player target, out ulong steamId, out string sanitizedName)
        {
            steamId = 0UL;
            sanitizedName = string.Empty;
            if (target == null)
            {
                return false;
            }

            ZDOID zdoid = target.GetZDOID();
            if (!zdoid.IsNone() && PlayerInfoCache.TryGetValue(zdoid, out var cached) && cached.SteamId != 0UL)
            {
                steamId = cached.SteamId;
                sanitizedName = cached.SanitizedName;
                return true;
            }

            string rawName = target.GetPlayerName() ?? string.Empty;
            sanitizedName = GetSanitizedNameCached(rawName, 64);

            ZNet? net = ZNet.instance;
            if (net != null && net.m_players != null)
            {
                var players = net.m_players;
                if (!zdoid.IsNone())
                {
                    for (int i = 0; i < players.Count; i++)
                    {
                        ZNet.PlayerInfo info = players[i];
                        if (info.m_characterID == zdoid && TryExtractSteamId(info, out steamId))
                        {
                            break;
                        }
                    }
                }

                if (steamId == 0UL && !string.IsNullOrEmpty(rawName))
                {
                    for (int i = 0; i < players.Count; i++)
                    {
                        ZNet.PlayerInfo info = players[i];
                        if (string.Equals(info.m_name, rawName, StringComparison.Ordinal) &&
                            TryExtractSteamId(info, out steamId))
                        {
                            break;
                        }
                    }
                }
            }

            if (!zdoid.IsNone())
            {
                if (PlayerInfoCache.Count > 128)
                {
                    PlayerInfoCache.Clear();
                }

                PlayerInfoCache[zdoid] = (steamId, sanitizedName);
            }

            return steamId != 0UL;
        }

        private static bool TryExtractSteamId(ZNet.PlayerInfo info, out ulong steamId)
        {
            steamId = 0UL;
            if (info.m_userInfo.m_id.IsValid)
            {
                if (info.m_userInfo.m_id.TryParseAsUInt64(out ulong parsed) && parsed != 0UL)
                {
                    steamId = parsed;
                    return true;
                }

                if (SteamIdResolver.TryParseSteamId64(info.m_userInfo.m_id.ToString(), out steamId) && steamId != 0UL)
                {
                    return true;
                }
            }

            return false;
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

        private static bool HasLineOfSight(Vector3 origin, Vector3 targetHead, Player? localPlayer, Player targetPlayer)
        {
            Vector3 toTarget = targetHead - origin;
            float dist = toTarget.magnitude;
            if (dist <= 0.01f)
            {
                return true;
            }

            // Skip smoke raycast/overlap completely when no smoke clouds are active.
            if (VikingArsenalFactory.HasActiveSmokeClouds)
            {
                Vector3 dir = toTarget / dist;

                // Block enemy nameplates through TTT_SmokeOccluder trigger volumes using non-alloc queries.
                int hitCount = Physics.RaycastNonAlloc(
                    origin,
                    dir,
                    SmokeRaycastScratch,
                    dist,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Collide);
                for (int i = 0; i < hitCount; i++)
                {
                    Collider? col = SmokeRaycastScratch[i].collider;
                    if (col != null &&
                        string.Equals(col.gameObject.name, VikingArsenalFactory.SmokeOccluderName, StringComparison.Ordinal))
                    {
                        return false;
                    }
                }

                if (dist > 1.5f)
                {
                    int overlapCount = Physics.OverlapSphereNonAlloc(
                        origin,
                        0.08f,
                        SmokeOverlapScratch,
                        Physics.DefaultRaycastLayers,
                        QueryTriggerInteraction.Collide);
                    for (int i = 0; i < overlapCount; i++)
                    {
                        Collider? col = SmokeOverlapScratch[i];
                        if (col != null &&
                            string.Equals(col.gameObject.name, VikingArsenalFactory.SmokeOccluderName, StringComparison.Ordinal))
                        {
                            return false;
                        }
                    }
                }
            }

            int mask = GetSolidLosMask();
            if (!Physics.Linecast(origin, targetHead, out RaycastHit hit, mask, QueryTriggerInteraction.Ignore))
            {
                return true;
            }

            Character? hitChar = hit.collider != null ? hit.collider.GetComponentInParent<Character>() : null;
            return hitChar == targetPlayer || (localPlayer != null && hitChar == localPlayer);
        }

        private static bool HasLineOfSightToBot(Vector3 origin, Vector3 targetHead, Player? localPlayer, TttBotAvatar targetBot)
        {
            Vector3 toTarget = targetHead - origin;
            float dist = toTarget.magnitude;
            if (dist <= 0.01f)
            {
                return true;
            }

            if (VikingArsenalFactory.HasActiveSmokeClouds)
            {
                Vector3 dir = toTarget / dist;
                int hitCount = Physics.RaycastNonAlloc(
                    origin,
                    dir,
                    SmokeRaycastScratch,
                    dist,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Collide);
                for (int i = 0; i < hitCount; i++)
                {
                    Collider? col = SmokeRaycastScratch[i].collider;
                    if (col != null &&
                        string.Equals(col.gameObject.name, VikingArsenalFactory.SmokeOccluderName, StringComparison.Ordinal))
                    {
                        return false;
                    }
                }

                if (dist > 1.5f)
                {
                    int overlapCount = Physics.OverlapSphereNonAlloc(
                        origin,
                        0.08f,
                        SmokeOverlapScratch,
                        Physics.DefaultRaycastLayers,
                        QueryTriggerInteraction.Collide);
                    for (int i = 0; i < overlapCount; i++)
                    {
                        Collider? col = SmokeOverlapScratch[i];
                        if (col != null &&
                            string.Equals(col.gameObject.name, VikingArsenalFactory.SmokeOccluderName, StringComparison.Ordinal))
                        {
                            return false;
                        }
                    }
                }
            }

            int mask = GetSolidLosMask();
            if (!Physics.Linecast(origin, targetHead, out RaycastHit hit, mask, QueryTriggerInteraction.Ignore))
            {
                return true;
            }

            if (hit.collider == null)
            {
                return true;
            }

            TttBotAvatar? hitBot = hit.collider.GetComponentInParent<TttBotAvatar>();
            if (hitBot == targetBot)
            {
                return true;
            }

            Character? hitChar = hit.collider.GetComponentInParent<Character>();
            return localPlayer != null && hitChar == localPlayer;
        }

        private static void UpdateDetectiveHalos()
        {
            if (DetectiveIds.Count == 0 || !IsEnabled || !TttEffectiveConfig.Current.DetectiveHaloEnabled)
            {
                if (DetectiveHalos.Count > 0 || BotDetectiveHalos.Count > 0)
                {
                    ClearAllDetectiveHalos();
                }
                return;
            }

            float now = Time.unscaledTime;
            if (now < _nextDetectiveHaloCheckTime)
            {
                return;
            }
            _nextDetectiveHaloCheckTime = now + 0.5f;

            List<Player>? allPlayers = Player.GetAllPlayers();
            Player? local = Player.m_localPlayer;
            ActiveDetectivesScratch.Clear();

            if (allPlayers != null)
            {
                for (int i = 0; i < allPlayers.Count; i++)
                {
                    Player p = allPlayers[i];
                    if (p == null || p.IsDead() || p == local)
                    {
                        continue;
                    }

                    if (TryResolveSteamId(p, out ulong sid) && DetectiveIds.Contains(sid))
                    {
                        ActiveDetectivesScratch.Add(p);
                        if (!DetectiveHalos.TryGetValue(p, out GameObject? halo) || halo == null)
                        {
                            DetectiveHalos[p] = CreateDetectiveHalo(p.transform);
                        }
                    }
                }
            }

            if (DetectiveHalos.Count > ActiveDetectivesScratch.Count)
            {
                HalosToRemoveScratch.Clear();
                foreach (KeyValuePair<Player, GameObject> kv in DetectiveHalos)
                {
                    if (kv.Key == null || !ActiveDetectivesScratch.Contains(kv.Key))
                    {
                        if (kv.Value != null)
                        {
                            UnityEngine.Object.Destroy(kv.Value);
                        }
                        HalosToRemoveScratch.Add(kv.Key!);
                    }
                }

                for (int i = 0; i < HalosToRemoveScratch.Count; i++)
                {
                    DetectiveHalos.Remove(HalosToRemoveScratch[i]);
                }

                HalosToRemoveScratch.Clear();
            }

            ActiveDetectivesScratch.Clear();

            ActiveBotDetectivesScratch.Clear();
            List<TttBotAvatar> activeBots = TttBotAvatar.ActiveAvatars;
            for (int i = 0; i < activeBots.Count; i++)
            {
                TttBotAvatar bot = activeBots[i];
                if (bot == null || !bot.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (DetectiveIds.Contains(bot.BotSteamId))
                {
                    ActiveBotDetectivesScratch.Add(bot);
                    if (!BotDetectiveHalos.TryGetValue(bot, out GameObject? botHalo) || botHalo == null)
                    {
                        BotDetectiveHalos[bot] = CreateDetectiveHalo(bot.transform);
                    }
                }
            }

            if (BotDetectiveHalos.Count > ActiveBotDetectivesScratch.Count)
            {
                BotHalosToRemoveScratch.Clear();
                foreach (KeyValuePair<TttBotAvatar, GameObject> kv in BotDetectiveHalos)
                {
                    if (kv.Key == null || !ActiveBotDetectivesScratch.Contains(kv.Key))
                    {
                        if (kv.Value != null)
                        {
                            UnityEngine.Object.Destroy(kv.Value);
                        }
                        BotHalosToRemoveScratch.Add(kv.Key!);
                    }
                }

                for (int i = 0; i < BotHalosToRemoveScratch.Count; i++)
                {
                    BotDetectiveHalos.Remove(BotHalosToRemoveScratch[i]);
                }

                BotHalosToRemoveScratch.Clear();
            }

            ActiveBotDetectivesScratch.Clear();
        }

        private static GameObject CreateDetectiveHalo(Transform targetTransform)
        {
            var root = new GameObject("TTT_DetectiveHalo");
            root.transform.SetParent(targetTransform, false);
            root.transform.localPosition = new Vector3(0f, 2.25f, 0f);

            var light = root.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.23f, 0.62f, 1.0f, 1f);
            light.range = 4.0f;
            light.intensity = 1.6f;

            // Glowing sapphire circular Odin halo ring (LineRenderer, zero GameObject.CreatePrimitive).
            var ringObj = new GameObject("TTT_DetectiveOdinRing");
            ringObj.transform.SetParent(root.transform, false);
            ringObj.transform.localPosition = Vector3.zero;

            LineRenderer lr = ringObj.AddComponent<LineRenderer>();
            lr.loop = true;
            lr.useWorldSpace = false;
            lr.positionCount = DetectiveHaloSegments;
            lr.startWidth = 0.045f;
            lr.endWidth = 0.045f;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;

            Color haloColor = new Color(0.25f, 0.68f, 1.0f, 0.92f);
            lr.startColor = haloColor;
            lr.endColor = haloColor;

            if (_detectiveHaloMaterial == null)
            {
                Shader? shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
                if (shader != null)
                {
                    _detectiveHaloMaterial = new Material(shader);
                    _detectiveHaloMaterial.color = haloColor;
                }
            }

            if (_detectiveHaloMaterial != null)
            {
                lr.sharedMaterial = _detectiveHaloMaterial;
            }

            float step = Mathf.PI * 2f / DetectiveHaloSegments;
            for (int i = 0; i < DetectiveHaloSegments; i++)
            {
                float ang = i * step;
                lr.SetPosition(
                    i,
                    new Vector3(
                        Mathf.Cos(ang) * DetectiveHaloRadiusMeters,
                        0f,
                        Mathf.Sin(ang) * DetectiveHaloRadiusMeters));
            }

            // Subtle sapphire Odin rune motes orbiting the Detective halo.
            var motesObj = new GameObject("TTT_DetectiveOdinMotes");
            motesObj.transform.SetParent(root.transform, false);
            motesObj.transform.localPosition = Vector3.zero;

            var ps = motesObj.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.08f, 0.22f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.10f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.32f, 0.78f, 1.0f, 0.85f));
            main.gravityModifier = -0.04f;
            main.maxParticles = 18;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 8f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = DetectiveHaloRadiusMeters;

            ParticleSystemRenderer? psRenderer = motesObj.GetComponent<ParticleSystemRenderer>();
            if (psRenderer != null)
            {
                if (_detectiveMotesMaterial == null)
                {
                    Shader? moteShader = Shader.Find("Particles/Standard Unlit")
                        ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                        ?? Shader.Find("Sprites/Default");
                    if (moteShader != null)
                    {
                        _detectiveMotesMaterial = new Material(moteShader);
                        _detectiveMotesMaterial.color = new Color(0.32f, 0.78f, 1.0f, 0.85f);
                    }
                }

                if (_detectiveMotesMaterial != null)
                {
                    psRenderer.sharedMaterial = _detectiveMotesMaterial;
                }
            }

            ps.Play();
            return root;
        }

        private static void ClearAllDetectiveHalos()
        {
            foreach (GameObject halo in DetectiveHalos.Values)
            {
                if (halo != null)
                {
                    UnityEngine.Object.Destroy(halo);
                }
            }
            DetectiveHalos.Clear();

            foreach (GameObject halo in BotDetectiveHalos.Values)
            {
                if (halo != null)
                {
                    UnityEngine.Object.Destroy(halo);
                }
            }
            BotDetectiveHalos.Clear();

            if (_detectiveHaloMaterial != null)
            {
                UnityEngine.Object.Destroy(_detectiveHaloMaterial);
                _detectiveHaloMaterial = null;
            }

            if (_detectiveMotesMaterial != null)
            {
                UnityEngine.Object.Destroy(_detectiveMotesMaterial);
                _detectiveMotesMaterial = null;
            }
        }

        private static void UpdatePhantomSmokeEffects()
        {
            if (HauntedSteamIds.Count == 0 || !IsEnabled)
            {
                if (PhantomSmokeEffects.Count > 0 || BotPhantomSmokeEffects.Count > 0)
                {
                    ClearAllPhantomSmokeEffects();
                }
                return;
            }

            float now = Time.unscaledTime;
            if (now < _nextPhantomSmokeCheckTime)
            {
                return;
            }
            _nextPhantomSmokeCheckTime = now + 0.5f;

            List<Player>? allPlayers = Player.GetAllPlayers();
            ActiveHauntedScratch.Clear();

            if (allPlayers != null)
            {
                for (int i = 0; i < allPlayers.Count; i++)
                {
                    Player p = allPlayers[i];
                    if (p == null || p.IsDead())
                    {
                        continue;
                    }

                    if (TryResolveSteamId(p, out ulong sid) && HauntedSteamIds.Contains(sid))
                    {
                        ActiveHauntedScratch.Add(p);
                        if (!PhantomSmokeEffects.TryGetValue(p, out GameObject? smoke) || smoke == null)
                        {
                            PhantomSmokeEffects[p] = CreatePhantomSmoke(p.transform);
                        }
                    }
                }
            }

            if (PhantomSmokeEffects.Count > ActiveHauntedScratch.Count)
            {
                SmokeToRemoveScratch.Clear();
                foreach (KeyValuePair<Player, GameObject> kv in PhantomSmokeEffects)
                {
                    if (kv.Key == null || !ActiveHauntedScratch.Contains(kv.Key))
                    {
                        if (kv.Value != null)
                        {
                            UnityEngine.Object.Destroy(kv.Value);
                        }
                        SmokeToRemoveScratch.Add(kv.Key!);
                    }
                }

                for (int i = 0; i < SmokeToRemoveScratch.Count; i++)
                {
                    PhantomSmokeEffects.Remove(SmokeToRemoveScratch[i]);
                }

                SmokeToRemoveScratch.Clear();
            }

            ActiveHauntedScratch.Clear();

            ActiveBotHauntedScratch.Clear();
            List<TttBotAvatar> activeBots = TttBotAvatar.ActiveAvatars;
            for (int i = 0; i < activeBots.Count; i++)
            {
                TttBotAvatar bot = activeBots[i];
                if (bot == null || !bot.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (HauntedSteamIds.Contains(bot.BotSteamId))
                {
                    ActiveBotHauntedScratch.Add(bot);
                    if (!BotPhantomSmokeEffects.TryGetValue(bot, out GameObject? botSmoke) || botSmoke == null)
                    {
                        BotPhantomSmokeEffects[bot] = CreatePhantomSmoke(bot.transform);
                    }
                }
            }

            if (BotPhantomSmokeEffects.Count > ActiveBotHauntedScratch.Count)
            {
                BotSmokeToRemoveScratch.Clear();
                foreach (KeyValuePair<TttBotAvatar, GameObject> kv in BotPhantomSmokeEffects)
                {
                    if (kv.Key == null || !ActiveBotHauntedScratch.Contains(kv.Key))
                    {
                        if (kv.Value != null)
                        {
                            UnityEngine.Object.Destroy(kv.Value);
                        }
                        BotSmokeToRemoveScratch.Add(kv.Key!);
                    }
                }

                for (int i = 0; i < BotSmokeToRemoveScratch.Count; i++)
                {
                    BotPhantomSmokeEffects.Remove(BotSmokeToRemoveScratch[i]);
                }

                BotSmokeToRemoveScratch.Clear();
            }

            ActiveBotHauntedScratch.Clear();
        }

        private static GameObject CreatePhantomSmoke(Transform targetTransform)
        {
            var root = new GameObject("TTT_PhantomSmoke");
            root.transform.SetParent(targetTransform, false);
            root.transform.localPosition = new Vector3(0f, 1.15f, 0f);

            var ps = root.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.55f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.28f, 0.52f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.06f, 0.04f, 0.09f, 0.58f));
            main.gravityModifier = -0.08f;
            main.maxParticles = 32;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 10f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.35f;

            ParticleSystemRenderer? renderer = root.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                if (_phantomSmokeMaterial == null)
                {
                    Shader? shader = Shader.Find("Particles/Standard Unlit")
                        ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                        ?? Shader.Find("Sprites/Default");
                    if (shader != null)
                    {
                        _phantomSmokeMaterial = new Material(shader);
                        _phantomSmokeMaterial.color = new Color(0.07f, 0.05f, 0.10f, 0.60f);
                    }
                }

                if (_phantomSmokeMaterial != null)
                {
                    renderer.sharedMaterial = _phantomSmokeMaterial;
                }
            }

            ps.Play();
            return root;
        }

        private static void ClearAllPhantomSmokeEffects()
        {
            foreach (GameObject smoke in PhantomSmokeEffects.Values)
            {
                if (smoke != null)
                {
                    UnityEngine.Object.Destroy(smoke);
                }
            }
            PhantomSmokeEffects.Clear();

            foreach (GameObject smoke in BotPhantomSmokeEffects.Values)
            {
                if (smoke != null)
                {
                    UnityEngine.Object.Destroy(smoke);
                }
            }
            BotPhantomSmokeEffects.Clear();
        }

        private static void UpdateInfectedMiasmaEffects()
        {
            if (InfectedSteamIds.Count == 0 || !IsEnabled)
            {
                if (InfectedMiasmaEffects.Count > 0 || BotInfectedMiasmaEffects.Count > 0)
                {
                    ClearAllInfectedMiasmaEffects();
                }
                return;
            }

            float now = Time.unscaledTime;
            if (now < _nextInfectedMiasmaCheckTime)
            {
                return;
            }
            _nextInfectedMiasmaCheckTime = now + 0.5f;

            List<Player>? allPlayers = Player.GetAllPlayers();
            ActiveInfectedScratch.Clear();

            if (allPlayers != null)
            {
                for (int i = 0; i < allPlayers.Count; i++)
                {
                    Player p = allPlayers[i];
                    if (p == null || p.IsDead())
                    {
                        continue;
                    }

                    if (TryResolveSteamId(p, out ulong sid) && InfectedSteamIds.Contains(sid))
                    {
                        ActiveInfectedScratch.Add(p);
                        if (!InfectedMiasmaEffects.TryGetValue(p, out GameObject? miasma) || miasma == null)
                        {
                            InfectedMiasmaEffects[p] = CreateInfectedMiasma(p.transform);
                        }
                    }
                }
            }

            if (InfectedMiasmaEffects.Count > ActiveInfectedScratch.Count)
            {
                MiasmaToRemoveScratch.Clear();
                foreach (KeyValuePair<Player, GameObject> kv in InfectedMiasmaEffects)
                {
                    if (kv.Key == null || !ActiveInfectedScratch.Contains(kv.Key))
                    {
                        if (kv.Value != null)
                        {
                            UnityEngine.Object.Destroy(kv.Value);
                        }
                        MiasmaToRemoveScratch.Add(kv.Key!);
                    }
                }

                for (int i = 0; i < MiasmaToRemoveScratch.Count; i++)
                {
                    InfectedMiasmaEffects.Remove(MiasmaToRemoveScratch[i]);
                }

                MiasmaToRemoveScratch.Clear();
            }

            ActiveInfectedScratch.Clear();

            ActiveBotInfectedScratch.Clear();
            List<TttBotAvatar> activeBots = TttBotAvatar.ActiveAvatars;
            for (int i = 0; i < activeBots.Count; i++)
            {
                TttBotAvatar bot = activeBots[i];
                if (bot == null || !bot.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (InfectedSteamIds.Contains(bot.BotSteamId))
                {
                    ActiveBotInfectedScratch.Add(bot);
                    if (!BotInfectedMiasmaEffects.TryGetValue(bot, out GameObject? botMiasma) || botMiasma == null)
                    {
                        BotInfectedMiasmaEffects[bot] = CreateInfectedMiasma(bot.transform);
                    }
                }
            }

            if (BotInfectedMiasmaEffects.Count > ActiveBotInfectedScratch.Count)
            {
                BotMiasmaToRemoveScratch.Clear();
                foreach (KeyValuePair<TttBotAvatar, GameObject> kv in BotInfectedMiasmaEffects)
                {
                    if (kv.Key == null || !ActiveBotInfectedScratch.Contains(kv.Key))
                    {
                        if (kv.Value != null)
                        {
                            UnityEngine.Object.Destroy(kv.Value);
                        }
                        BotMiasmaToRemoveScratch.Add(kv.Key!);
                    }
                }

                for (int i = 0; i < BotMiasmaToRemoveScratch.Count; i++)
                {
                    BotInfectedMiasmaEffects.Remove(BotMiasmaToRemoveScratch[i]);
                }

                BotMiasmaToRemoveScratch.Clear();
            }

            ActiveBotInfectedScratch.Clear();
        }

        private static GameObject CreateInfectedMiasma(Transform targetTransform)
        {
            var root = new GameObject("TTT_InfectedMiasma");
            root.transform.SetParent(targetTransform, false);
            root.transform.localPosition = new Vector3(0f, 1.1f, 0f);

            var ps = root.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.0f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.20f, 0.50f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.24f, 0.46f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.16f, 0.90f, 0.34f, 0.60f));
            main.gravityModifier = -0.06f;
            main.maxParticles = 36;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 12f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.38f;

            ParticleSystemRenderer? renderer = root.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                if (_infectedMiasmaMaterial == null)
                {
                    Shader? shader = Shader.Find("Particles/Standard Unlit")
                        ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                        ?? Shader.Find("Sprites/Default");
                    if (shader != null)
                    {
                        _infectedMiasmaMaterial = new Material(shader);
                        _infectedMiasmaMaterial.color = new Color(0.18f, 0.92f, 0.36f, 0.62f);
                    }
                }

                if (_infectedMiasmaMaterial != null)
                {
                    renderer.sharedMaterial = _infectedMiasmaMaterial;
                }
            }

            ps.Play();
            return root;
        }

        private static void ClearAllInfectedMiasmaEffects()
        {
            foreach (GameObject miasma in InfectedMiasmaEffects.Values)
            {
                if (miasma != null)
                {
                    UnityEngine.Object.Destroy(miasma);
                }
            }
            InfectedMiasmaEffects.Clear();

            foreach (GameObject miasma in BotInfectedMiasmaEffects.Values)
            {
                if (miasma != null)
                {
                    UnityEngine.Object.Destroy(miasma);
                }
            }
            BotInfectedMiasmaEffects.Clear();
        }

        private static void UpdateCloakedHunterVisuals()
        {
            if (CloakedHunterSteamIds.Count == 0 || !IsEnabled)
            {
                if (CloakedHunterRenderers.Count > 0 || BotCloakedHunterRenderers.Count > 0)
                {
                    RestoreAllCloakedHunterRenderers();
                }
                return;
            }

            float now = Time.unscaledTime;
            if (now < _nextHunterCloakCheckTime)
            {
                return;
            }
            _nextHunterCloakCheckTime = now + 0.15f;

            List<Player>? allPlayers = Player.GetAllPlayers();
            Player? local = Player.m_localPlayer;
            Vector3 observerPos = GameCamera.instance != null
                ? GameCamera.instance.transform.position
                : (local != null ? local.transform.position : Vector3.zero);

            ActiveCloakedScratch.Clear();

            if (allPlayers != null)
            {
                for (int i = 0; i < allPlayers.Count; i++)
                {
                    Player p = allPlayers[i];
                    if (p == null || p == local || p.IsDead())
                    {
                        continue;
                    }

                    if (!TryResolveSteamId(p, out ulong sid) || !CloakedHunterSteamIds.Contains(sid))
                    {
                        continue;
                    }

                    float dist = Vector3.Distance(observerPos, p.transform.position);
                    if (dist <= HunterCloakRevealDistanceMeters)
                    {
                        continue;
                    }

                    ActiveCloakedScratch.Add(p);
                    ApplyHunterCloakToPlayer(p);
                }
            }

            if (CloakedHunterRenderers.Count > 0)
            {
                CloaksToRestoreScratch.Clear();
                foreach (KeyValuePair<Player, List<(Renderer Renderer, ShadowCastingMode OriginalMode)>> kv in CloakedHunterRenderers)
                {
                    if (kv.Key == null || !ActiveCloakedScratch.Contains(kv.Key))
                    {
                        RestorePlayerCloakRenderers(kv.Value);
                        CloaksToRestoreScratch.Add(kv.Key!);
                    }
                }

                for (int i = 0; i < CloaksToRestoreScratch.Count; i++)
                {
                    CloakedHunterRenderers.Remove(CloaksToRestoreScratch[i]);
                }

                CloaksToRestoreScratch.Clear();
            }

            ActiveCloakedScratch.Clear();

            ActiveBotCloakedScratch.Clear();
            List<TttBotAvatar> activeBots = TttBotAvatar.ActiveAvatars;
            for (int i = 0; i < activeBots.Count; i++)
            {
                TttBotAvatar bot = activeBots[i];
                if (bot == null || !bot.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (!CloakedHunterSteamIds.Contains(bot.BotSteamId))
                {
                    continue;
                }

                float dist = Vector3.Distance(observerPos, bot.transform.position);
                if (dist <= HunterCloakRevealDistanceMeters)
                {
                    continue;
                }

                ActiveBotCloakedScratch.Add(bot);
                ApplyHunterCloakToBot(bot);
            }

            if (BotCloakedHunterRenderers.Count > 0)
            {
                BotCloaksToRestoreScratch.Clear();
                foreach (KeyValuePair<TttBotAvatar, List<(Renderer Renderer, ShadowCastingMode OriginalMode)>> kv in BotCloakedHunterRenderers)
                {
                    if (kv.Key == null || !ActiveBotCloakedScratch.Contains(kv.Key))
                    {
                        RestorePlayerCloakRenderers(kv.Value);
                        BotCloaksToRestoreScratch.Add(kv.Key!);
                    }
                }

                for (int i = 0; i < BotCloaksToRestoreScratch.Count; i++)
                {
                    BotCloakedHunterRenderers.Remove(BotCloaksToRestoreScratch[i]);
                }

                BotCloaksToRestoreScratch.Clear();
            }

            ActiveBotCloakedScratch.Clear();
        }

        private static void ApplyHunterCloakToPlayer(Player hunter)
        {
            GameObject visualRoot = hunter.m_visual != null ? hunter.m_visual : hunter.gameObject;
            if (!CloakedHunterRenderers.TryGetValue(hunter, out List<(Renderer Renderer, ShadowCastingMode OriginalMode)>? tracked))
            {
                tracked = new List<(Renderer, ShadowCastingMode)>(16);
                CloakedHunterRenderers[hunter] = tracked;
            }

            ApplyHunterCloakToVisualRoot(visualRoot, tracked);
        }

        private static void ApplyHunterCloakToBot(TttBotAvatar hunterBot)
        {
            if (!BotCloakedHunterRenderers.TryGetValue(hunterBot, out List<(Renderer Renderer, ShadowCastingMode OriginalMode)>? tracked))
            {
                tracked = new List<(Renderer, ShadowCastingMode)>(16);
                BotCloakedHunterRenderers[hunterBot] = tracked;
            }

            ApplyHunterCloakToVisualRoot(hunterBot.gameObject, tracked);
        }

        private static void ApplyHunterCloakToVisualRoot(
            GameObject visualRoot,
            List<(Renderer Renderer, ShadowCastingMode OriginalMode)> tracked)
        {
            HunterRendererScratch.Clear();
            visualRoot.GetComponentsInChildren(includeInactive: true, HunterRendererScratch);
            for (int i = 0; i < HunterRendererScratch.Count; i++)
            {
                Renderer r = HunterRendererScratch[i];
                if (r == null || r is ParticleSystemRenderer)
                {
                    continue;
                }

                bool alreadyTracked = false;
                for (int j = 0; j < tracked.Count; j++)
                {
                    if (ReferenceEquals(tracked[j].Renderer, r))
                    {
                        alreadyTracked = true;
                        break;
                    }
                }

                if (!alreadyTracked)
                {
                    tracked.Add((r, r.shadowCastingMode));
                }

                if (r.shadowCastingMode != ShadowCastingMode.ShadowsOnly)
                {
                    r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                }
            }
            HunterRendererScratch.Clear();
        }

        private static void RestorePlayerCloakRenderers(List<(Renderer Renderer, ShadowCastingMode OriginalMode)>? tracked)
        {
            if (tracked == null)
            {
                return;
            }

            for (int i = 0; i < tracked.Count; i++)
            {
                Renderer r = tracked[i].Renderer;
                if (r != null)
                {
                    r.shadowCastingMode = tracked[i].OriginalMode;
                }
            }
        }

        private static void RestoreAllCloakedHunterRenderers()
        {
            foreach (List<(Renderer Renderer, ShadowCastingMode OriginalMode)> tracked in CloakedHunterRenderers.Values)
            {
                RestorePlayerCloakRenderers(tracked);
            }
            CloakedHunterRenderers.Clear();

            foreach (List<(Renderer Renderer, ShadowCastingMode OriginalMode)> tracked in BotCloakedHunterRenderers.Values)
            {
                RestorePlayerCloakRenderers(tracked);
            }
            BotCloakedHunterRenderers.Clear();
        }

        internal static string FormatBotHoverText(ulong botSteamId, string botName, HealthBracket bracket)
        {
            bool isFellowTraitor = _localRole == TttRole.Traitor && FellowTraitorIds.Contains(botSteamId);
            bool isDisguised = DisguisedSteamIds.Contains(botSteamId);
            if (isDisguised && !isFellowTraitor)
            {
                return string.Empty;
            }

            string safeName = GetSanitizedNameCached(botName, 36);
            string nameLine = safeName;
            if (isFellowTraitor)
            {
                nameLine = GetCachedRoleNameplate(safeName, isDisguised ? (byte)2 : (byte)1);
            }
            else if (DetectiveIds.Contains(botSteamId))
            {
                nameLine = GetCachedRoleNameplate(safeName, 3);
            }
            else if (InfectedSteamIds.Contains(botSteamId))
            {
                nameLine = GetCachedRoleNameplate(safeName, 4);
            }

            int bracketIdx = (int)bracket;
            string bracketText = (uint)bracketIdx < (uint)BracketRichTexts.Length
                ? BracketRichTexts[bracketIdx]
                : BracketRichTexts[BracketRichTexts.Length - 1];
            return $"{nameLine}\n{bracketText}";
        }

        private static string GetSanitizedNameCached(string? rawName, int maxLength = 36)
        {
            if (string.IsNullOrEmpty(rawName))
            {
                return string.Empty;
            }

            if (_sanitizedNameCache.TryGetValue(rawName!, out string? cached))
            {
                return cached;
            }

            if (_sanitizedNameCache.Count >= MaxSanitizedNameCacheEntries)
            {
                _sanitizedNameCache.Clear();
            }

            string clean = TttTextSanitizer.SanitizeRichText(rawName, maxLength);
            _sanitizedNameCache[rawName!] = clean;
            return clean;
        }

        private static string GetCachedRoleNameplate(string safeName, byte tagKind)
        {
            if (!_roleNameplateCache.TryGetValue(safeName, out CachedRoleNameplates? entry))
            {
                if (_roleNameplateCache.Count >= MaxSanitizedNameCacheEntries)
                {
                    _roleNameplateCache.Clear();
                }

                entry = new CachedRoleNameplates();
                _roleNameplateCache[safeName] = entry;
            }

            switch (tagKind)
            {
                case 1:
                    if (entry.Traitor.Length == 0)
                    {
                        entry.Traitor = $"<color=#FF3333>[T]</color> {safeName}";
                    }
                    return entry.Traitor;

                case 2:
                    if (entry.TraitorDisguised.Length == 0)
                    {
                        entry.TraitorDisguised = $"<color=#FF3333>[T]</color> {safeName} <color=#CC77FF>(Disguised)</color>";
                    }
                    return entry.TraitorDisguised;

                case 3:
                    if (entry.Detective.Length == 0)
                    {
                        entry.Detective = $"<color=#3B9EFF>[D]</color> {safeName}";
                    }
                    return entry.Detective;

                case 4:
                    if (entry.Infected.Length == 0)
                    {
                        entry.Infected = $"<color=#55FF66>[INFECTED]</color> {safeName}";
                    }
                    return entry.Infected;

                default:
                    return safeName;
            }
        }

        internal static void CopyFellowTraitorBotMarkers(List<(Vector3 WorldPos, string Label)> dest)
        {
            if (dest == null || !IsEnabled || _localRole != TttRole.Traitor || FellowTraitorIds.Count == 0)
            {
                return;
            }

            List<TttBotAvatar> activeBots = TttBotAvatar.ActiveAvatars;
            for (int i = 0; i < activeBots.Count; i++)
            {
                TttBotAvatar bot = activeBots[i];
                if (bot == null || !bot.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (FellowTraitorIds.Contains(bot.BotSteamId))
                {
                    string safeName = GetSanitizedNameCached(bot.BotName, 24);
                    Vector3 worldPos = bot.transform.position + Vector3.up * 2.15f;
                    dest.Add((worldPos, GetCachedRoleNameplate(safeName, 1)));
                }
            }
        }

        private static void UpdateCurrentReticleTargetName(EnemyHud enemyHud, Player? localPlayer)
        {
            if (!IsEnabled || localPlayer == null)
            {
                CurrentReticleTargetName = string.Empty;
                return;
            }

            // 1. Direct Valheim hover object check for TttBotAvatar or TttCorpseComponent.
            GameObject? hoverObj = localPlayer.GetHoverObject();
            if (hoverObj != null)
            {
                TttBotAvatar? bot = hoverObj.GetComponentInParent<TttBotAvatar>();
                if (bot != null && bot.gameObject.activeInHierarchy)
                {
                    ulong botSid = bot.BotSteamId;
                    bool isFellowTraitor = _localRole == TttRole.Traitor && FellowTraitorIds.Contains(botSid);
                    Vector3 hoverOrigin = GameCamera.instance != null
                        ? GameCamera.instance.transform.position
                        : localPlayer.GetHeadPoint();
                    Vector3 hoverBotHead = bot.transform.position + Vector3.up * 1.45f;
                    float hoverDist = Vector3.Distance(hoverOrigin, hoverBotHead);
                    bool hiddenByDisguise = DisguisedSteamIds.Contains(botSid) && !isFellowTraitor;
                    bool hiddenByCloak = CloakedHunterSteamIds.Contains(botSid) && hoverDist > HunterCloakRevealDistanceMeters;
                    if (!hiddenByDisguise && !hiddenByCloak && HasLineOfSightToBot(hoverOrigin, hoverBotHead, localPlayer, bot))
                    {
                        CurrentReticleTargetName = GetSanitizedNameCached(bot.BotName, 36);
                        return;
                    }
                }

                TttCorpseComponent? corpse = hoverObj.GetComponentInParent<TttCorpseComponent>();
                if (corpse != null)
                {
                    CurrentReticleTargetName = GetSanitizedNameCached(corpse.GetHoverName(), 36);
                    return;
                }
            }

            // 2. Camera reticle aim check against active visible players & TttBotAvatars.
            Vector3 refPoint;
            Vector3 aimForward;
            if (GameCamera.instance != null)
            {
                refPoint = GameCamera.instance.transform.position;
                aimForward = GameCamera.instance.transform.forward;
            }
            else if (!localPlayer.IsDead())
            {
                refPoint = localPlayer.GetHeadPoint();
                aimForward = localPlayer.GetLookDir();
            }
            else
            {
                CurrentReticleTargetName = string.Empty;
                return;
            }

            Vector3 aimNorm = aimForward.normalized;
            TttConfigSnapshotPacket cfg = TttEffectiveConfig.Current;
            float maxDist = cfg.NameplateMaxDistance > 0.1f ? cfg.NameplateMaxDistance : TttConstants.NameplateMaxDistance;
            if ((TttHudOverlay.CurrentRoundState.ActiveMutators & RoundMutator.NiflheimDenseMist) != 0)
            {
                maxDist = Mathf.Min(maxDist, DenseMistNameplateMaxDistanceMeters);
            }

            if (SpectatorDronePatches.IsRavenScouting)
            {
                maxDist = Mathf.Min(maxDist, RavenScoutNameplateMaxDistanceMeters);
            }

            float minDot = cfg.NameplateMinAimDot > 0f ? Mathf.Min(cfg.NameplateMinAimDot, 0.96f) : 0.96f;
            float bestDot = minDot;
            string bestName = string.Empty;

            if (enemyHud != null && enemyHud.m_huds != null)
            {
                foreach (EnemyHud.HudData hud in enemyHud.m_huds.Values)
                {
                    if (hud == null || !(hud.m_character is Player target) || target == localPlayer || target.IsDead())
                    {
                        continue;
                    }

                    bool resolved = TryGetCachedPlayerInfo(target, out ulong sid, out string safeName);
                    if (resolved)
                    {
                        bool isFellowTraitor = _localRole == TttRole.Traitor && FellowTraitorIds.Contains(sid);
                        if (DisguisedSteamIds.Contains(sid) && !isFellowTraitor)
                        {
                            continue;
                        }
                    }

                    Vector3 toTarget = target.GetHeadPoint() - refPoint;
                    float dist = toTarget.magnitude;
                    if (dist <= 0.05f || dist > maxDist)
                    {
                        continue;
                    }

                    if (resolved && CloakedHunterSteamIds.Contains(sid) && dist > HunterCloakRevealDistanceMeters)
                    {
                        continue;
                    }

                    float dot = Vector3.Dot(aimNorm, toTarget / dist);
                    if (dot > bestDot && HasLineOfSight(refPoint, target.GetHeadPoint(), localPlayer, target))
                    {
                        bestDot = dot;
                        bestName = safeName;
                    }
                }
            }

            List<TttBotAvatar> activeBots = TttBotAvatar.ActiveAvatars;
            for (int i = 0; i < activeBots.Count; i++)
            {
                TttBotAvatar bot = activeBots[i];
                if (bot == null || !bot.gameObject.activeInHierarchy)
                {
                    continue;
                }

                ulong botSid = bot.BotSteamId;
                bool isFellowTraitor = _localRole == TttRole.Traitor && FellowTraitorIds.Contains(botSid);
                if (DisguisedSteamIds.Contains(botSid) && !isFellowTraitor)
                {
                    continue;
                }

                Vector3 botHead = bot.transform.position + Vector3.up * 1.45f;
                Vector3 toBot = botHead - refPoint;
                float dist = toBot.magnitude;
                if (dist <= 0.05f || dist > maxDist)
                {
                    continue;
                }

                if (CloakedHunterSteamIds.Contains(botSid) && dist > HunterCloakRevealDistanceMeters)
                {
                    continue;
                }

                float dot = Vector3.Dot(aimNorm, toBot / dist);
                if (dot > bestDot && HasLineOfSightToBot(refPoint, botHead, localPlayer, bot))
                {
                    bestDot = dot;
                    bestName = GetSanitizedNameCached(bot.BotName, 36);
                }
            }

            CurrentReticleTargetName = bestName;
        }

        [HarmonyPatch(typeof(EnemyHud), nameof(EnemyHud.TestShow), new[] { typeof(Character), typeof(bool) })]
        public static class EnemyHudTestShowPatch
        {
            private static bool Prefix(Character c, ref bool __result)
            {
                if (!IsEnabled || c == null || !c.IsPlayer())
                {
                    return true;
                }

                if (!(c is Player targetPlayer))
                {
                    return true;
                }

                Player? local = Player.m_localPlayer;
                if (targetPlayer == local)
                {
                    return true;
                }

                if (IsPlayerDisguised(targetPlayer, out ulong targetSteamId))
                {
                    // Keep disguised fellow Traitors visible to Traitors.
                    bool isFellowTraitor = _localRole == TttRole.Traitor && FellowTraitorIds.Contains(targetSteamId);
                    if (!isFellowTraitor)
                    {
                        __result = false;
                        return false;
                    }
                }

                Vector3 refPoint;
                Vector3 aimForward;
                if (GameCamera.instance != null)
                {
                    refPoint = GameCamera.instance.transform.position;
                    aimForward = GameCamera.instance.transform.forward;
                }
                else if (local != null && !local.IsDead() && !FirstPersonEnforcerPatches.IsSpectating)
                {
                    refPoint = local.GetHeadPoint();
                    aimForward = local.GetLookDir();
                }
                else
                {
                    __result = false;
                    return false;
                }

                Vector3 targetHead = targetPlayer.GetHeadPoint();
                Vector3 toTarget = targetHead - refPoint;
                float dist = toTarget.magnitude;

                if (targetSteamId != 0UL &&
                    CloakedHunterSteamIds.Contains(targetSteamId) &&
                    dist > HunterCloakRevealDistanceMeters)
                {
                    __result = false;
                    return false;
                }

                TttConfigSnapshotPacket cfg = TttEffectiveConfig.Current;
                float maxDist = cfg.NameplateMaxDistance > 0.1f ? cfg.NameplateMaxDistance : TttConstants.NameplateMaxDistance;
                if ((TttHudOverlay.CurrentRoundState.ActiveMutators & RoundMutator.NiflheimDenseMist) != 0)
                {
                    maxDist = Mathf.Min(maxDist, DenseMistNameplateMaxDistanceMeters);
                }

                if (SpectatorDronePatches.IsRavenScouting)
                {
                    maxDist = Mathf.Min(maxDist, RavenScoutNameplateMaxDistanceMeters);
                }

                if (dist > maxDist)
                {
                    __result = false;
                    return false;
                }

                float minAimDot = cfg.NameplateMinAimDot > 0f ? cfg.NameplateMinAimDot : TttConstants.NameplateMinAimDot;
                if (dist > 0.05f)
                {
                    float aimDot = Vector3.Dot(aimForward.normalized, toTarget / dist);
                    if (aimDot < minAimDot)
                    {
                        __result = false;
                        return false;
                    }
                }

                if (!HasLineOfSight(refPoint, targetHead, local, targetPlayer))
                {
                    __result = false;
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(EnemyHud), nameof(EnemyHud.UpdateHuds), new[] { typeof(Player), typeof(Sadle), typeof(float) })]
        public static class EnemyHudUpdateHudsPatch
        {
            private static void Postfix(EnemyHud __instance, Player player, Sadle sadle, float dt)
            {
                if (!IsEnabled || __instance == null || __instance.m_huds == null)
                {
                    CurrentReticleTargetName = string.Empty;
                    if (DetectiveHalos.Count > 0 || BotDetectiveHalos.Count > 0) ClearAllDetectiveHalos();
                    if (PhantomSmokeEffects.Count > 0 || BotPhantomSmokeEffects.Count > 0) ClearAllPhantomSmokeEffects();
                    if (InfectedMiasmaEffects.Count > 0 || BotInfectedMiasmaEffects.Count > 0) ClearAllInfectedMiasmaEffects();
                    if (CloakedHunterRenderers.Count > 0 || BotCloakedHunterRenderers.Count > 0) RestoreAllCloakedHunterRenderers();
                    return;
                }

                UpdateDetectiveHalos();
                UpdatePhantomSmokeEffects();
                UpdateInfectedMiasmaEffects();
                UpdateCloakedHunterVisuals();
                UpdateCurrentReticleTargetName(__instance, player);

                foreach (EnemyHud.HudData hud in __instance.m_huds.Values)
                {
                    if (hud == null || !(hud.m_character is Player target) || target == player)
                    {
                        continue;
                    }

                    // Hide exact vanilla health bars so players see brackets only.
                    if (hud.m_healthFast != null)
                    {
                        hud.m_healthFast.gameObject.SetActive(false);
                    }

                    if (hud.m_healthFastFriendly != null)
                    {
                        hud.m_healthFastFriendly.gameObject.SetActive(false);
                    }

                    if (hud.m_healthSlow != null)
                    {
                        hud.m_healthSlow.gameObject.SetActive(false);
                    }

                    HealthBracket bracket = CombatMath.GetHealthBracket(target.GetHealth(), CombatMath.NormalizedHp);
                    int bracketIdx = (int)bracket;
                    string bracketText = (uint)bracketIdx < (uint)BracketRichTexts.Length
                        ? BracketRichTexts[bracketIdx]
                        : BracketRichTexts[BracketRichTexts.Length - 1];

                    TMP_Text? healthText = hud.m_healthText;
                    if (healthText != null)
                    {
                        if (!healthText.gameObject.activeSelf)
                        {
                            healthText.gameObject.SetActive(true);
                        }

                        if (!string.Equals(healthText.text, bracketText, StringComparison.Ordinal))
                        {
                            healthText.text = bracketText;
                        }
                    }

                    TMP_Text? nameText = hud.m_name;
                    if (nameText != null)
                    {
                        bool resolved = TryGetCachedPlayerInfo(target, out ulong steamId, out string safeName);
                        string desiredName = safeName;

                        if (resolved)
                        {
                            // Strict zero-leak nameplate policy: only Fellow Traitors (to Traitors),
                            // publicly confirmed Detectives (including promoted Deputies), and Infected
                            // receive role tags. Secret roles (Deputy, Swapper, Jackal, Medium, Jester,
                            // Glitch to non-Traitors, Phantom) are never leaked on enemy nameplates.
                            if (_localRole == TttRole.Traitor && FellowTraitorIds.Contains(steamId))
                            {
                                desiredName = GetCachedRoleNameplate(
                                    safeName,
                                    DisguisedSteamIds.Contains(steamId) ? (byte)2 : (byte)1);
                            }
                            else if (DetectiveIds.Contains(steamId))
                            {
                                desiredName = GetCachedRoleNameplate(safeName, 3);
                            }
                            else if (InfectedSteamIds.Contains(steamId))
                            {
                                desiredName = GetCachedRoleNameplate(safeName, 4);
                            }
                        }

                        if (!string.Equals(nameText.text, desiredName, StringComparison.Ordinal))
                        {
                            nameText.text = desiredName;
                        }
                    }
                }
            }
        }
    }
}
