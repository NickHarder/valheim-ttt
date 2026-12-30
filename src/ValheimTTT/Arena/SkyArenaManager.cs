using System;
using System.Collections.Generic;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;

namespace ValheimTTT.Arena
{
    [HarmonyPatch]
    public sealed class SkyArenaManager
    {
        public static SkyArenaManager Instance { get; } = new SkyArenaManager();

        private const float SkyArenaMinY = 5000f;
        private const float InteriorFoliageSweepIntervalSeconds = 1.0f;

        private ArenaDefinition? _activeArena;
        private float _centerX;
        private float _elevationY = TttConstants.ArenaElevationY;
        private float _centerZ;
        private float _activeBoundaryRadius;
        private bool _isOpenWorldActive;
        private bool _hasOpenWorldHereAnchor;
        private float _openWorldHereX;
        private float _openWorldHereY;
        private float _openWorldHereZ;
        private float? _openWorldHereRadiusOverride;
        private string _loadedArenaKey = string.Empty;
        private readonly List<(float x, float y, float z, float yaw)> _worldSpawns = new List<(float x, float y, float z, float yaw)>();
        private readonly Dictionary<string, List<ZDOID>> _taggedArenaZdos = new Dictionary<string, List<ZDOID>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<GameObject> _suppressedWorldVisuals = new List<GameObject>();
        private readonly HashSet<int> _suppressedVisualInstanceIds = new HashSet<int>();
        private float _nextFoliageSweepTime;
        private GameObject? _wardRingObject;
        private LineRenderer? _wardRingRenderer;
        private GameObject? _wardTorchStagingHolder;
        private readonly List<GameObject> _wardTorchObjects = new List<GameObject>(12);
        private float _wardRingCenterX;
        private float _wardRingCenterZ;
        private float _wardRingRadius;
        private const int BoundaryWardTorchCount = 12;
        private static readonly Dictionary<GameObject, (bool hasSmoke, bool hasFireplace)> _prefabLightCache = new Dictionary<GameObject, (bool hasSmoke, bool hasFireplace)>();
        private bool _taggedIndexHydrated;
        private static bool _forcedClearSkyEnv;
        private static RoundPhase _clientRoundPhase = RoundPhase.Wait;
        private static TttGameMode _clientActiveMode = TttGameMode.ClassicTtt;
        private static RoundMutator _clientActiveMutators = RoundMutator.None;
        private static bool _niflheimFogApplied;
        private static bool _savedFogEnabled;
        private static FogMode _savedFogMode;
        private static float _savedFogDensity;
        private static Color _savedFogColor;
        private bool _arenaSyncSubscribed;

        private SkyArenaManager()
        {
            EnsureSubscribed();
        }

        public ArenaDefinition? ActiveArena => _activeArena;
        public bool IsArenaLoaded => _activeArena != null;
        public float ActiveBoundaryRadius => _activeBoundaryRadius;
        public bool IsOpenWorldActive => _isOpenWorldActive;

        public void SetOpenWorldHereAnchor(float x, float y, float z, float? radius = null)
        {
            _hasOpenWorldHereAnchor = true;
            _openWorldHereX = x;
            _openWorldHereY = y;
            _openWorldHereZ = z;
            if (radius.HasValue && !float.IsNaN(radius.Value) && !float.IsInfinity(radius.Value))
            {
                _openWorldHereRadiusOverride = Math.Max(
                    TttGroundedSiteLocator.MinOpenWorldBoundaryRadius,
                    Math.Min(TttGroundedSiteLocator.MaxOpenWorldBoundaryRadius, radius.Value));
            }
            else
            {
                _openWorldHereRadiusOverride = null;
            }

            _loadedArenaKey = string.Empty;
        }

        public bool TryGetActiveRuntimeOrigin(out float cx, out float cy, out float cz, out float boundaryRadius)
        {
            if (_activeArena != null)
            {
                cx = _centerX;
                cy = _elevationY;
                cz = _centerZ;
                boundaryRadius = _activeBoundaryRadius;
                return true;
            }

            cx = 0f;
            cy = TttConstants.ArenaElevationY;
            cz = 0f;
            boundaryRadius = 0f;
            return false;
        }

        public static bool IsPointInsideArenaBounds(
            float px,
            float py,
            float pz,
            float cx,
            float cy,
            float cz,
            float boundaryRadius)
        {
            if (cy >= SkyArenaMinY)
            {
                if (py >= SkyArenaMinY)
                {
                    return true;
                }

                float sdx = px - cx;
                float sdz = pz - cz;
                return (sdx * sdx + sdz * sdz) <= 180f * 180f && Math.Abs(py - cy) <= 120f;
            }

            float radius = boundaryRadius > 1f ? (boundaryRadius + 18f) : 110f;
            float dx = px - cx;
            float dz = pz - cz;
            return (dx * dx + dz * dz) <= (radius * radius) && Math.Abs(py - cy) <= 90f;
        }

        public bool IsInsideActiveArenaBounds(Vector3 pos)
        {
            if (_activeArena == null)
            {
                return pos.y >= SkyArenaMinY;
            }

            return IsPointInsideArenaBounds(
                pos.x, pos.y, pos.z,
                _centerX, _elevationY, _centerZ,
                _activeBoundaryRadius);
        }

        public void EnsureSubscribed()
        {
            if (_arenaSyncSubscribed) return;
            _arenaSyncSubscribed = true;
            UnicastRpcBus.OnArenaSyncReceived += HandleClientArenaSync;
            UnicastRpcBus.OnRoundStateReceived += HandleClientRoundState;
        }

        public (float x, float y, float z) GetArenaCenter()
        {
            return (_centerX, _elevationY, _centerZ);
        }

        public IReadOnlyList<(float x, float y, float z, float yaw)> GetPlayerSpawns()
        {
            return _worldSpawns;
        }

        /// <summary>
        /// Syncs the active arena definition and spawn coordinates on remote clients WITHOUT spawning any ZDOs.
        /// Ensures remote clients have ActiveArena metadata populated for localized Dvergr Tester interaction.
        /// </summary>
        public void HandleClientArenaSync(ArenaSyncPacket pkt)
        {
            if (pkt == null) return;

            _clientActiveMode = pkt.ActiveMode;
            _clientActiveMutators = pkt.ActiveMutators;

            bool pktOpenWorld = TttGroundedSiteLocator.IsOpenWorldArenaName(pkt.ArenaName) || pkt.BoundaryRadius > 0.1f;
            float pktRadius = pktOpenWorld
                ? (pkt.BoundaryRadius > 1f ? pkt.BoundaryRadius : TttGroundedSiteLocator.DefaultOpenWorldBoundaryRadius)
                : 0f;

            bool unchanged = _activeArena != null &&
                             string.Equals(_activeArena.Name, pkt.ArenaName, StringComparison.OrdinalIgnoreCase) &&
                             Math.Abs(_centerX - pkt.CenterX) < 0.01f &&
                             Math.Abs(_elevationY - pkt.ElevationY) < 0.01f &&
                             Math.Abs(_centerZ - pkt.CenterZ) < 0.01f &&
                             Math.Abs(_activeBoundaryRadius - pktRadius) < 0.01f;

            if (!unchanged)
            {
                if (ZNet.instance == null || !ZNet.instance.IsServer())
                {
                    PopulateArenaMetadata(pkt.ArenaName, pkt.CenterX, pkt.ElevationY, pkt.CenterZ);
                }

                _centerX = pkt.CenterX;
                _elevationY = pkt.ElevationY;
                _centerZ = pkt.CenterZ;
                _isOpenWorldActive = pktOpenWorld;
                _activeBoundaryRadius = pktRadius;

                if (!pktOpenWorld &&
                    pkt.ElevationY < SkyArenaMinY &&
                    _activeArena != null &&
                    !TttGroundedSiteLocator.IsOceanFjordArena(_activeArena.Name))
                {
                    RestoreSuppressedWorldVisuals();
                    SuppressOverlappingWorldVisualsIncremental(_activeArena, _centerX, _centerZ);
                }
                else
                {
                    RestoreSuppressedWorldVisuals();
                }
            }

            RefreshRunicWardPerimeterRing();
        }

        private static void HandleClientRoundState(RoundStatePacket pkt)
        {
            if (pkt == null) return;

            _clientRoundPhase = pkt.Phase;
            _clientActiveMode = pkt.ActiveMode;
            _clientActiveMutators = pkt.ActiveMutators;

            if (pkt.Phase != RoundPhase.Active)
            {
                TttValheimTwistsRuntime.RestoreClientRavenFogIfNeeded();
            }

            if (pkt.Phase != RoundPhase.Prep && pkt.Phase != RoundPhase.Active)
            {
                RestoreNiflheimFogIfNeeded();
                Instance.DestroyRunicWardPerimeterRing();
            }
            else if (Instance._isOpenWorldActive)
            {
                Instance.RefreshRunicWardPerimeterRing();
            }
        }

        private ArenaDefinition PopulateArenaMetadata(string arenaName, float centerX, float elevationY, float centerZ)
        {
            ArenaDefinition definition = BlueprintArenaLoader.LoadArena(arenaName);
            _activeArena = definition;
            _centerX = centerX;
            _elevationY = elevationY;
            _centerZ = centerZ;

            _worldSpawns.Clear();
            for (int i = 0; i < definition.PlayerSpawns.Count; i++)
            {
                ArenaSpawnDef sp = definition.PlayerSpawns[i];
                _worldSpawns.Add((centerX + sp.X, elevationY + sp.Y, centerZ + sp.Z, sp.Yaw));
            }

            if (_worldSpawns.Count == 0)
            {
                _worldSpawns.Add((centerX, elevationY + 1.5f, centerZ, 0f));
            }

            return definition;
        }

        public void ResetSessionState()
        {
            RestoreSuppressedWorldVisuals();
            DestroyRunicWardPerimeterRing();
            TttValheimTwistsRuntime.RestoreClientRavenFogIfNeeded();
            TttGroundedSiteLocator.ClearCache();
            _activeArena = null;
            _loadedArenaKey = string.Empty;
            _activeBoundaryRadius = 0f;
            _isOpenWorldActive = false;
            _hasOpenWorldHereAnchor = false;
            _openWorldHereRadiusOverride = null;
            _worldSpawns.Clear();
            _taggedArenaZdos.Clear();
            _taggedIndexHydrated = false;
            _forcedClearSkyEnv = false;
            _clientRoundPhase = RoundPhase.Wait;
            _clientActiveMode = TttGameMode.ClassicTtt;
            _clientActiveMutators = RoundMutator.None;
            RestoreNiflheimFogIfNeeded();
            _prefabLightCache.Clear();
        }

        /// <summary>
        /// Loads the configured/active sky arena immediately on RoundPhase.Wait session boot
        /// so Wait-phase players spawn in the sky arena instead of survival Meadows.
        /// </summary>
        public void EnsureArenaLoadedForWait(string? preferredArenaName = null)
        {
            string arenaName = !string.IsNullOrWhiteSpace(preferredArenaName)
                ? preferredArenaName!.Trim()
                : (TttConfig.Instance != null ? TttConfig.Instance.ActiveArenaName.Value : "FjordKeep");
            if (string.IsNullOrWhiteSpace(arenaName))
            {
                arenaName = "FjordKeep";
            }

            float centerX = TttConfig.Instance != null ? TttConfig.Instance.ArenaCenterX.Value : 0f;
            float elevationY = TttConfig.Instance != null ? TttConfig.Instance.ArenaElevationY.Value : TttConstants.ArenaElevationY;
            float centerZ = TttConfig.Instance != null ? TttConfig.Instance.ArenaCenterZ.Value : 0f;

            EnsureArenaLoaded(arenaName, centerX, elevationY, centerZ);
        }

        public void EnsureArenaLoaded(string arenaName, float centerX, float elevationY, float centerZ)
        {
            EnsureSubscribed();

            string requestedName = string.IsNullOrWhiteSpace(arenaName) ? "FjordKeep" : arenaName.Trim();
            string placementMode = TttGroundedSiteLocator.NormalizePlacementMode(TttConfig.Instance?.ArenaPlacementMode.Value);
            bool explicitOpenWorld = TttGroundedSiteLocator.IsOpenWorldArenaName(requestedName);
            bool useOpenWorld = explicitOpenWorld ||
                                string.Equals(placementMode, TttGroundedSiteLocator.PlacementModeOpenWorld, StringComparison.OrdinalIgnoreCase);
            bool useGrounded = !useOpenWorld &&
                               string.Equals(placementMode, TttGroundedSiteLocator.PlacementModeGrounded, StringComparison.OrdinalIgnoreCase);

            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZNetScene.instance == null)
            {
                PopulateArenaMetadata(requestedName, centerX, elevationY, centerZ);
                _isOpenWorldActive = explicitOpenWorld;
                _activeBoundaryRadius = explicitOpenWorld
                    ? (TttConfig.Instance?.OpenWorldBoundaryRadius.Value ?? TttGroundedSiteLocator.DefaultOpenWorldBoundaryRadius)
                    : 0f;
                return;
            }

            float resolvedX = centerX;
            float resolvedY = elevationY;
            float resolvedZ = centerZ;
            float boundaryRadius = 0f;
            bool isOceanFjord = false;
            ArenaDefinition definition;

            if (useOpenWorld)
            {
                string owName = explicitOpenWorld
                    ? requestedName
                    : (_hasOpenWorldHereAnchor ? TttGroundedSiteLocator.OpenWorldHere : TttGroundedSiteLocator.OpenWorldMeadowsVillage);

                float cfgRadius = TttConfig.Instance != null
                    ? TttConfig.Instance.OpenWorldBoundaryRadius.Value
                    : TttGroundedSiteLocator.DefaultOpenWorldBoundaryRadius;
                boundaryRadius = Math.Max(
                    TttGroundedSiteLocator.MinOpenWorldBoundaryRadius,
                    Math.Min(TttGroundedSiteLocator.MaxOpenWorldBoundaryRadius, _openWorldHereRadiusOverride ?? cfgRadius));

                ResolveOpenWorldAnchor(owName, centerX, centerZ, out string effectiveOwName, out resolvedX, out resolvedY, out resolvedZ);
                TttGroundedSiteLocator.PokeZonesAndSampleFootprint(resolvedX, resolvedZ, null, out _, out float waterLevel);
                float groundCenterY = TttGroundedSiteLocator.SampleLiveGroundHeight(resolvedX, resolvedZ, resolvedY);
                if (!string.Equals(effectiveOwName, TttGroundedSiteLocator.OpenWorldHere, StringComparison.OrdinalIgnoreCase) || resolvedY < waterLevel + 0.5f)
                {
                    resolvedY = Math.Max(waterLevel + 0.8f, groundCenterY);
                }

                definition = TttGroundedSiteLocator.BuildProceduralOpenWorldArena(
                    effectiveOwName,
                    resolvedX,
                    resolvedY,
                    resolvedZ,
                    boundaryRadius,
                    (wx, wz) => TttGroundedSiteLocator.SampleLiveGroundHeight(wx, wz, resolvedY),
                    RaycastOpenWorldSurfaceY,
                    waterLevel,
                    HasOverheadPieceOrRoofCollider);

                ApplyLoadedArenaDefinition(definition, resolvedX, resolvedY, resolvedZ, isOpenWorld: true, boundaryRadius: boundaryRadius);
            }
            else
            {
                definition = BlueprintArenaLoader.LoadArena(requestedName);
                if (useGrounded && WorldGenerator.instance != null)
                {
                    if (TttGroundedSiteLocator.TryLocateGroundedSite(definition.Name, out GroundedSiteResult site))
                    {
                        resolvedX = site.CenterX;
                        resolvedZ = site.CenterZ;
                        isOceanFjord = site.IsOceanFjord;
                    }

                    TttGroundedSiteLocator.PokeZonesAndSampleFootprint(
                        resolvedX,
                        resolvedZ,
                        definition,
                        out float maxFootprintGroundY,
                        out float waterLevel);

                    float minPlayableRelY = TttGroundedSiteLocator.ComputeMinPlayableRelY(definition);
                    resolvedY = TttGroundedSiteLocator.ComputePlinthElevationY(
                        definition.Name,
                        maxFootprintGroundY,
                        minPlayableRelY,
                        waterLevel);
                }

                ApplyLoadedArenaDefinition(definition, resolvedX, resolvedY, resolvedZ, isOpenWorld: false, boundaryRadius: 0f);
            }

            SyncResolvedOriginToServerSettings(resolvedX, resolvedY, resolvedZ, boundaryRadius);

            if (GUIManager.IsHeadless() || Player.m_localPlayer == null)
            {
                ZNet.instance.SetReferencePosition(new Vector3(resolvedX, resolvedY, resolvedZ));
            }

            string targetKey = $"{definition.Name}:{resolvedX:F1}:{resolvedY:F1}:{resolvedZ:F1}:{boundaryRadius:F1}";
            if (_loadedArenaKey == targetKey && HasExistingArenaPiecesNear(resolvedX, resolvedY, resolvedZ))
            {
                HydrateTaggedArenaZdoIndexIfNeeded();
                LockArenaPieces();
                RefreshRunicWardPerimeterRing();
                return;
            }

            bool clearedPrevious = false;
            if (!string.IsNullOrEmpty(_loadedArenaKey) && _loadedArenaKey != targetKey)
            {
                ClearExistingArenaPieces();
                clearedPrevious = true;
            }

            if (clearedPrevious || !HasExistingArenaPiecesNear(resolvedX, resolvedY, resolvedZ))
            {
                bool nonPersistent = resolvedY < SkyArenaMinY || useOpenWorld;
                if (!useOpenWorld && resolvedY < SkyArenaMinY && !isOceanFjord)
                {
                    SuppressOverlappingWorldVisuals(definition, resolvedX, resolvedZ);
                }

                SpawnArenaPieces(definition, resolvedX, resolvedY, resolvedZ, nonPersistent);

                if (!useOpenWorld && resolvedY < SkyArenaMinY)
                {
                    Vector3 origin = new Vector3(resolvedX, resolvedY, resolvedZ);
                    List<BlueprintPieceDef> skirts = TttGroundedSiteLocator.ComputeFoundationSkirtPieces(
                        definition,
                        resolvedX,
                        resolvedY,
                        resolvedZ,
                        (wx, wz) => TttGroundedSiteLocator.SampleLiveGroundHeight(wx, wz, resolvedY),
                        isOceanFjord);
                    for (int i = 0; i < skirts.Count; i++)
                    {
                        SpawnSinglePiece(skirts[i], origin, nonPersistent: true);
                    }

                    List<BlueprintPieceDef> trapShafts = TttGroundedSiteLocator.ComputeTrapdoorShaftPieces(
                        definition,
                        resolvedX,
                        resolvedY,
                        resolvedZ,
                        (wx, wz) => TttGroundedSiteLocator.SampleLiveGroundHeight(wx, wz, resolvedY));
                    for (int i = 0; i < trapShafts.Count; i++)
                    {
                        SpawnSinglePiece(trapShafts[i], origin, nonPersistent: true);
                    }

                    if (!isOceanFjord)
                    {
                        List<BlueprintPieceDef> entranceStairs = TttGroundedSiteLocator.ComputeExteriorEntranceStairPieces(
                            definition,
                            resolvedX,
                            resolvedY,
                            resolvedZ,
                            (wx, wz) => TttGroundedSiteLocator.SampleLiveGroundHeight(wx, wz, resolvedY));
                        for (int i = 0; i < entranceStairs.Count; i++)
                        {
                            SpawnSinglePiece(entranceStairs[i], origin, nonPersistent: true);
                        }
                    }
                }

                _taggedIndexHydrated = true;
            }
            else
            {
                HydrateTaggedArenaZdoIndexIfNeeded();
            }

            _loadedArenaKey = targetKey;
            LockArenaPieces();
            RefreshRunicWardPerimeterRing();
        }

        private void ApplyLoadedArenaDefinition(
            ArenaDefinition definition,
            float centerX,
            float elevationY,
            float centerZ,
            bool isOpenWorld,
            float boundaryRadius)
        {
            _activeArena = definition;
            _centerX = centerX;
            _elevationY = elevationY;
            _centerZ = centerZ;
            _isOpenWorldActive = isOpenWorld;
            _activeBoundaryRadius = boundaryRadius;

            _worldSpawns.Clear();
            for (int i = 0; i < definition.PlayerSpawns.Count; i++)
            {
                ArenaSpawnDef sp = definition.PlayerSpawns[i];
                _worldSpawns.Add((centerX + sp.X, elevationY + sp.Y, centerZ + sp.Z, sp.Yaw));
            }

            if (_worldSpawns.Count == 0)
            {
                _worldSpawns.Add((centerX, elevationY + 1.5f, centerZ, 0f));
            }
        }

        private static void SyncResolvedOriginToServerSettings(float cx, float cy, float cz, float boundaryRadius)
        {
            ValheimTTT.Server.RoundStateMachine fsm = ValheimTTT.Server.RoundStateMachine.Instance;
            if (fsm == null) return;
            fsm.Settings.ArenaCenterX = cx;
            fsm.Settings.ArenaElevationY = cy;
            fsm.Settings.ArenaCenterZ = cz;
            fsm.Settings.ActiveOpenWorldRadius = boundaryRadius;
        }

        private void ResolveOpenWorldAnchor(
            string openWorldArenaName,
            float fallbackX,
            float fallbackZ,
            out string effectiveOpenWorldName,
            out float anchorX,
            out float anchorY,
            out float anchorZ)
        {
            effectiveOpenWorldName = openWorldArenaName;

            if (string.Equals(openWorldArenaName, TttGroundedSiteLocator.OpenWorldHere, StringComparison.OrdinalIgnoreCase))
            {
                if (_hasOpenWorldHereAnchor)
                {
                    anchorX = _openWorldHereX;
                    anchorY = _openWorldHereY;
                    anchorZ = _openWorldHereZ;
                    return;
                }

                if (Player.m_localPlayer != null)
                {
                    Vector3 lp = Player.m_localPlayer.transform.position;
                    if (lp.y < SkyArenaMinY)
                    {
                        anchorX = lp.x;
                        anchorY = lp.y;
                        anchorZ = lp.z;
                        return;
                    }
                }

                if (ZNet.instance != null)
                {
                    List<ZNetPeer> peers = ZNet.instance.GetPeers();
                    if (peers != null)
                    {
                        for (int i = 0; i < peers.Count; i++)
                        {
                            Vector3 rp = peers[i].m_refPos;
                            if (rp.y < SkyArenaMinY && rp.sqrMagnitude > 1f)
                            {
                                anchorX = rp.x;
                                anchorY = rp.y;
                                anchorZ = rp.z;
                                return;
                            }
                        }
                    }
                }
            }

            if (string.Equals(openWorldArenaName, TttGroundedSiteLocator.OpenWorldRealVillage, StringComparison.OrdinalIgnoreCase))
            {
                float refX = 0f;
                float refZ = 0f;
                if (Player.m_localPlayer != null && Player.m_localPlayer.transform.position.y < SkyArenaMinY)
                {
                    refX = Player.m_localPlayer.transform.position.x;
                    refZ = Player.m_localPlayer.transform.position.z;
                }

                if (TttGroundedSiteLocator.TryLocateRealWorldVillage(out GroundedSiteResult villageSite, out string matchedPrefab, refX, refZ))
                {
                    anchorX = villageSite.CenterX;
                    anchorY = villageSite.SampledGroundY;
                    anchorZ = villageSite.CenterZ;
                    Jotunn.Logger.LogInfo($"[ValheimTTT] Located real Valheim village '{matchedPrefab}' at ({anchorX:F0}, {anchorY:F1}, {anchorZ:F0}).");
                    return;
                }

                Jotunn.Logger.LogWarning("[ValheimTTT] No unwarded vanilla Valheim village found; falling back to OpenWorldMeadowsVillage.");
                effectiveOpenWorldName = TttGroundedSiteLocator.OpenWorldMeadowsVillage;
            }

            if (TttGroundedSiteLocator.TryLocateGroundedSite(effectiveOpenWorldName, out GroundedSiteResult scouted))
            {
                anchorX = scouted.CenterX;
                anchorY = scouted.SampledGroundY;
                anchorZ = scouted.CenterZ;
                return;
            }

            anchorX = fallbackX;
            anchorZ = fallbackZ;
            anchorY = TttGroundedSiteLocator.SampleLiveGroundHeight(fallbackX, fallbackZ, TttGroundedSiteLocator.DefaultWaterLevelY + 4f);
        }

        private static float? RaycastOpenWorldSurfaceY(float worldX, float startY, float worldZ)
        {
            if (Physics.Raycast(
                    new Vector3(worldX, startY, worldZ),
                    Vector3.down,
                    out RaycastHit hit,
                    42f,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore))
            {
                return hit.point.y;
            }

            return null;
        }

        private static bool HasOverheadPieceOrRoofCollider(float worldX, float groundY, float worldZ)
        {
            // Check upward sky clearance across center + 4 shrine footprint corners so the portable
            // Runic Traitor Tester Shrine never clips beneath a vanilla WoodVillage1 cabin roof.
            Vector3[] probeOrigins =
            {
                new Vector3(worldX, groundY + 0.65f, worldZ),
                new Vector3(worldX + 1.6f, groundY + 0.65f, worldZ),
                new Vector3(worldX - 1.6f, groundY + 0.65f, worldZ),
                new Vector3(worldX, groundY + 0.65f, worldZ + 1.6f),
                new Vector3(worldX, groundY + 0.65f, worldZ - 1.6f)
            };

            for (int p = 0; p < probeOrigins.Length; p++)
            {
                RaycastHit[] hits = Physics.RaycastAll(
                    probeOrigins[p],
                    Vector3.up,
                    18f,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore);

                if (hits == null)
                {
                    continue;
                }

                for (int h = 0; h < hits.Length; h++)
                {
                    Collider? col = hits[h].collider;
                    if (col == null)
                    {
                        continue;
                    }

                    if (col.GetComponentInParent<Player>() != null)
                    {
                        continue;
                    }

                    if (col.GetComponentInParent<Piece>() != null ||
                        col.GetComponentInParent<WearNTear>() != null ||
                        col.GetComponentInParent<StaticPhysics>() != null)
                    {
                        return true;
                    }
                }
            }

            // Also reject spots where the 4m x 3m shrine volume overlaps an existing building wall/tree/rock.
            Collider[] overlaps = Physics.OverlapBox(
                new Vector3(worldX + 1.0f, groundY + 1.55f, worldZ),
                new Vector3(2.2f, 1.35f, 2.0f),
                Quaternion.identity,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            if (overlaps != null)
            {
                for (int i = 0; i < overlaps.Length; i++)
                {
                    Collider? col = overlaps[i];
                    if (col == null || col.GetComponentInParent<Player>() != null)
                    {
                        continue;
                    }

                    if (col.GetComponentInParent<Piece>() != null ||
                        col.GetComponentInParent<WearNTear>() != null ||
                        col.GetComponentInParent<TreeBase>() != null ||
                        col.GetComponentInParent<MineRock>() != null ||
                        col.GetComponentInParent<MineRock5>() != null)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private void SuppressOverlappingWorldVisuals(ArenaDefinition arena, float originX, float originZ)
        {
            RestoreSuppressedWorldVisuals();
            SuppressOverlappingWorldVisualsIncremental(arena, originX, originZ);
        }

        private void SuppressOverlappingWorldVisualsIncremental(ArenaDefinition arena, float originX, float originZ)
        {
            if (arena == null)
            {
                return;
            }

            TttGroundedSiteLocator.ComputeFootprintBounds(arena, out float minX, out float maxX, out float minZ, out float maxZ);
            float worldMinX = originX + minX - 3.0f;
            float worldMaxX = originX + maxX + 3.0f;
            float worldMinZ = originZ + minZ - 3.0f;
            float worldMaxZ = originZ + maxZ + 3.0f;

            void TrySuppressComponent(Component comp)
            {
                if (comp == null || comp.gameObject == null || !comp.gameObject.activeSelf) return;
                if (comp.GetComponentInParent<Player>() != null) return;

                ZNetView nv = comp.GetComponentInParent<ZNetView>();
                if (nv != null && nv.IsValid())
                {
                    ZDO? zdo = nv.GetZDO();
                    if (zdo != null &&
                        (zdo.GetBool(TttZdoKeys.ArenaPieceTag, false) ||
                         zdo.GetInt(TttZdoKeys.RoundDynamicTag, 0) != 0 ||
                         zdo.GetInt(TttZdoKeys.CorpseUid, 0) != 0))
                    {
                        return;
                    }
                }

                Vector3 p = comp.transform.position;
                if (p.x >= worldMinX && p.x <= worldMaxX && p.z >= worldMinZ && p.z <= worldMaxZ)
                {
                    GameObject go = comp.gameObject;
                    go.SetActive(false);
                    if (_suppressedVisualInstanceIds.Add(go.GetInstanceID()))
                    {
                        _suppressedWorldVisuals.Add(go);
                    }
                }
            }

            TreeBase[] trees = UnityEngine.Object.FindObjectsByType<TreeBase>(FindObjectsSortMode.None);
            for (int i = 0; i < trees.Length; i++) TrySuppressComponent(trees[i]);

            MineRock[] rocks = UnityEngine.Object.FindObjectsByType<MineRock>(FindObjectsSortMode.None);
            for (int i = 0; i < rocks.Length; i++) TrySuppressComponent(rocks[i]);

            MineRock5[] rocks5 = UnityEngine.Object.FindObjectsByType<MineRock5>(FindObjectsSortMode.None);
            for (int i = 0; i < rocks5.Length; i++) TrySuppressComponent(rocks5[i]);

            Destructible[] destructibles = UnityEngine.Object.FindObjectsByType<Destructible>(FindObjectsSortMode.None);
            for (int i = 0; i < destructibles.Length; i++) TrySuppressComponent(destructibles[i]);
        }

        private void SweepInteriorFoliageIfDue()
        {
            if (!TttSessionGate.IsActiveSession ||
                _activeArena == null ||
                _isOpenWorldActive ||
                _elevationY >= SkyArenaMinY ||
                TttGroundedSiteLocator.IsOceanFjordArena(_activeArena.Name))
            {
                return;
            }

            float now = Time.unscaledTime;
            if (now < _nextFoliageSweepTime)
            {
                return;
            }

            _nextFoliageSweepTime = now + InteriorFoliageSweepIntervalSeconds;
            SuppressOverlappingWorldVisualsIncremental(_activeArena, _centerX, _centerZ);
        }

        private void RestoreSuppressedWorldVisuals()
        {
            for (int i = 0; i < _suppressedWorldVisuals.Count; i++)
            {
                GameObject go = _suppressedWorldVisuals[i];
                if (go != null)
                {
                    go.SetActive(true);
                }
            }

            _suppressedWorldVisuals.Clear();
            _suppressedVisualInstanceIds.Clear();
            _nextFoliageSweepTime = 0f;
        }

        private void RefreshRunicWardPerimeterRing()
        {
            if (GUIManager.IsHeadless() || (ZNet.instance != null && ZNet.instance.IsDedicated()))
            {
                return;
            }

            if (!_isOpenWorldActive || _activeBoundaryRadius < 10f)
            {
                DestroyRunicWardPerimeterRing();
                return;
            }

            if (_wardRingObject != null &&
                _wardRingRenderer != null &&
                Math.Abs(_wardRingCenterX - _centerX) < 0.25f &&
                Math.Abs(_wardRingCenterZ - _centerZ) < 0.25f &&
                Math.Abs(_wardRingRadius - _activeBoundaryRadius) < 0.25f)
            {
                return;
            }

            DestroyRunicWardPerimeterRing();

            const int segments = 72;
            _wardRingObject = new GameObject("ValheimTTT_RunicWardPerimeterRing");
            UnityEngine.Object.DontDestroyOnLoad(_wardRingObject);
            LineRenderer lr = _wardRingObject.AddComponent<LineRenderer>();
            lr.loop = true;
            lr.useWorldSpace = true;
            lr.positionCount = segments;
            lr.startWidth = 0.22f;
            lr.endWidth = 0.22f;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;

            Shader? shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
            if (shader != null)
            {
                var mat = new Material(shader);
                mat.color = new Color(0.28f, 0.85f, 1.0f, 0.42f);
                lr.material = mat;
            }

            Color wardColor = new Color(0.28f, 0.85f, 1.0f, 0.42f);
            lr.startColor = wardColor;
            lr.endColor = wardColor;

            float step = Mathf.PI * 2f / segments;
            for (int i = 0; i < segments; i++)
            {
                float ang = i * step;
                float wx = _centerX + Mathf.Cos(ang) * _activeBoundaryRadius;
                float wz = _centerZ + Mathf.Sin(ang) * _activeBoundaryRadius;
                float wy = TttGroundedSiteLocator.SampleLiveGroundHeight(wx, wz, _elevationY) + 0.65f;
                lr.SetPosition(i, new Vector3(wx, wy, wz));
            }

            _wardRingRenderer = lr;
            _wardRingCenterX = _centerX;
            _wardRingCenterZ = _centerZ;
            _wardRingRadius = _activeBoundaryRadius;

            SpawnZeroZdoBoundaryWardTorches();
        }

        private void SpawnZeroZdoBoundaryWardTorches()
        {
            if (GUIManager.IsHeadless() || (ZNet.instance != null && ZNet.instance.IsDedicated()))
            {
                return;
            }

            if (_wardRingObject == null || !_isOpenWorldActive || _activeBoundaryRadius < 10f)
            {
                return;
            }

            if (_wardTorchStagingHolder == null)
            {
                _wardTorchStagingHolder = new GameObject("ValheimTTT_BoundaryWardTorchStaging");
                _wardTorchStagingHolder.SetActive(false);
                _wardTorchStagingHolder.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(_wardTorchStagingHolder);
            }

            GameObject? torchPrefab = null;
            if (ZNetScene.instance != null)
            {
                torchPrefab = ZNetScene.instance.GetPrefab("piece_groundtorch_blue")
                    ?? ZNetScene.instance.GetPrefab("piece_dvergr_pole")
                    ?? ZNetScene.instance.GetPrefab("piece_groundtorch");
            }

            float torchStep = Mathf.PI * 2f / BoundaryWardTorchCount;
            for (int i = 0; i < BoundaryWardTorchCount; i++)
            {
                float ang = i * torchStep;
                float wx = _centerX + Mathf.Cos(ang) * _activeBoundaryRadius;
                float wz = _centerZ + Mathf.Sin(ang) * _activeBoundaryRadius;
                float wy = TttGroundedSiteLocator.SampleLiveGroundHeight(wx, wz, _elevationY);
                Vector3 pos = new Vector3(wx, wy, wz);
                Quaternion rot = Quaternion.LookRotation(new Vector3(_centerX - wx, 0f, _centerZ - wz).normalized, Vector3.up);

                GameObject? torchGo = null;
                if (torchPrefab != null)
                {
                    bool prevDisable = ZNetView.m_forceDisableInit;
                    ZNetView.m_forceDisableInit = true;
                    try
                    {
                        torchGo = UnityEngine.Object.Instantiate(torchPrefab, pos, rot, _wardTorchStagingHolder.transform);
                    }
                    finally
                    {
                        ZNetView.m_forceDisableInit = prevDisable;
                    }

                    if (torchGo != null)
                    {
                        torchGo.name = $"ValheimTTT_BoundaryWardTorch_{i}";
                        torchGo.hideFlags = HideFlags.HideAndDontSave;

                        // Strip all network, physics, wear, smoke, fireplace, and material-variation scripts BEFORE activating.
                        StripTorchComponentsImmediate<RandomMaterialValues>(torchGo);
                        StripTorchComponentsImmediate<MaterialVariation>(torchGo);
                        StripTorchComponentsImmediate<StaticPhysics>(torchGo);
                        StripTorchComponentsImmediate<EffectArea>(torchGo);
                        StripTorchComponentsImmediate<CinderSpawner>(torchGo);
                        StripTorchComponentsImmediate<Fireplace>(torchGo);
                        StripTorchComponentsImmediate<SmokeSpawner>(torchGo);
                        StripTorchComponentsImmediate<Piece>(torchGo);
                        StripTorchComponentsImmediate<WearNTear>(torchGo);
                        StripTorchComponentsImmediate<ZSyncTransform>(torchGo);
                        StripTorchComponentsImmediate<ZSyncAnimation>(torchGo);
                        StripTorchComponentsImmediate<ZNetView>(torchGo);
                        StripTorchComponentsImmediate<Collider>(torchGo);
                        StripTorchComponentsImmediate<Rigidbody>(torchGo);

                        torchGo.transform.SetParent(_wardRingObject.transform, worldPositionStays: true);
                        torchGo.SetActive(true);
                    }
                }

                if (torchGo == null)
                {
                    torchGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    torchGo.name = $"ValheimTTT_BoundaryWardTorchFallback_{i}";
                    torchGo.hideFlags = HideFlags.HideAndDontSave;
                    torchGo.transform.SetParent(_wardRingObject.transform, worldPositionStays: false);
                    torchGo.transform.position = pos + new Vector3(0f, 1.1f, 0f);
                    torchGo.transform.localScale = new Vector3(0.22f, 1.1f, 0.22f);

                    Collider? fallbackCol = torchGo.GetComponent<Collider>();
                    if (fallbackCol != null)
                    {
                        UnityEngine.Object.DestroyImmediate(fallbackCol);
                    }
                }

                Light wardLight = torchGo.AddComponent<Light>();
                wardLight.type = LightType.Point;
                wardLight.color = new Color(0.28f, 0.85f, 1.0f);
                wardLight.range = 7.5f;
                wardLight.intensity = 1.6f;

                _wardTorchObjects.Add(torchGo);
            }
        }

        private static void StripTorchComponentsImmediate<T>(GameObject root) where T : Component
        {
            T[] comps = root.GetComponentsInChildren<T>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                if (comps[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(comps[i]);
                }
            }
        }

        private void DestroyRunicWardPerimeterRing()
        {
            for (int i = 0; i < _wardTorchObjects.Count; i++)
            {
                if (_wardTorchObjects[i] != null)
                {
                    UnityEngine.Object.Destroy(_wardTorchObjects[i]);
                }
            }
            _wardTorchObjects.Clear();

            if (_wardTorchStagingHolder != null)
            {
                UnityEngine.Object.Destroy(_wardTorchStagingHolder);
                _wardTorchStagingHolder = null;
            }

            if (_wardRingRenderer != null && _wardRingRenderer.material != null)
            {
                UnityEngine.Object.Destroy(_wardRingRenderer.material);
            }

            if (_wardRingObject != null)
            {
                UnityEngine.Object.Destroy(_wardRingObject);
            }

            _wardRingObject = null;
            _wardRingRenderer = null;
            _wardRingRadius = 0f;
        }

        public void CollectTaggedArenaZdos(string tag, List<ZDO> results)
        {
            if (results == null || string.IsNullOrWhiteSpace(tag) || ZDOMan.instance == null)
            {
                return;
            }

            HydrateTaggedArenaZdoIndexIfNeeded();

            string normalized = tag.Trim();
            if (!_taggedArenaZdos.TryGetValue(normalized, out List<ZDOID>? ids) || ids.Count == 0)
            {
                return;
            }

            for (int i = ids.Count - 1; i >= 0; i--)
            {
                ZDOID uid = ids[i];
                if (ZDOMan.instance.m_deadZDOs.ContainsKey(uid))
                {
                    ids.RemoveAt(i);
                    continue;
                }

                ZDO? zdo = ZDOMan.instance.GetZDO(uid);
                if (zdo == null || !zdo.IsValid() || !zdo.GetBool(TttZdoKeys.ArenaPieceTag, false))
                {
                    ids.RemoveAt(i);
                    continue;
                }

                results.Add(zdo);
            }
        }

        private void RegisterTaggedZdo(string normalizedTag, ZDOID uid)
        {
            if (string.IsNullOrEmpty(normalizedTag) || uid.IsNone()) return;

            if (!_taggedArenaZdos.TryGetValue(normalizedTag, out List<ZDOID>? ids))
            {
                ids = new List<ZDOID>();
                _taggedArenaZdos[normalizedTag] = ids;
            }

            for (int i = 0; i < ids.Count; i++)
            {
                if (ids[i] == uid) return;
            }

            ids.Add(uid);
        }

        private void HydrateTaggedArenaZdoIndexIfNeeded()
        {
            if (_taggedIndexHydrated || ZDOMan.instance == null) return;
            _taggedIndexHydrated = true;
            _taggedArenaZdos.Clear();

            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (zdo == null || !zdo.IsValid()) continue;
                if (ZDOMan.instance.m_deadZDOs.ContainsKey(zdo.m_uid)) continue;
                if (!zdo.GetBool(TttZdoKeys.ArenaPieceTag, false)) continue;

                string tag = zdo.GetString(TttZdoKeys.ArenaTrapTag, string.Empty);
                if (!string.IsNullOrWhiteSpace(tag))
                {
                    RegisterTaggedZdo(tag.Trim(), zdo.m_uid);
                }
            }
        }

        public void SetActiveArenaForEditor(ArenaDefinition definition, float centerX, float elevationY, float centerZ)
        {
            if (definition == null) return;

            _activeArena = definition;
            _centerX = centerX;
            _elevationY = elevationY;
            _centerZ = centerZ;

            _worldSpawns.Clear();
            for (int i = 0; i < definition.PlayerSpawns.Count; i++)
            {
                ArenaSpawnDef sp = definition.PlayerSpawns[i];
                _worldSpawns.Add((centerX + sp.X, elevationY + sp.Y, centerZ + sp.Z, sp.Yaw));
            }

            if (_worldSpawns.Count == 0)
            {
                _worldSpawns.Add((centerX, elevationY + 1.5f, centerZ, 0f));
            }
        }

        public void InvalidateLoadedArenaKey()
        {
            _loadedArenaKey = string.Empty;
        }

        public void RegisterTaggedArenaZdo(string trapTag, ZDOID uid)
        {
            if (string.IsNullOrWhiteSpace(trapTag) || uid.IsNone()) return;
            HydrateTaggedArenaZdoIndexIfNeeded();
            RegisterTaggedZdo(trapTag.Trim(), uid);
        }

        /// <summary>
        /// Spawns a 16m x 16m stone_floor_2x2 starter build platform centered at (centerX, elevationY, centerZ)
        /// for brand-new arenas created in /ttt_edit mode.
        /// </summary>
        public int SpawnStarterPlatform(float centerX, float elevationY, float centerZ)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZNetScene.instance == null)
            {
                return 0;
            }

            if (GUIManager.IsHeadless() || Player.m_localPlayer == null)
            {
                ZNet.instance.SetReferencePosition(new Vector3(centerX, elevationY, centerZ));
            }

            ClearExistingArenaPieces();
            _loadedArenaKey = string.Empty;
            _centerX = centerX;
            _elevationY = elevationY;
            _centerZ = centerZ;

            Vector3 origin = new Vector3(centerX, elevationY, centerZ);
            int spawned = 0;

            for (int ix = -4; ix < 4; ix++)
            {
                for (int iz = -4; iz < 4; iz++)
                {
                    var tile = new BlueprintPieceDef
                    {
                        Prefab = "stone_floor_2x2",
                        Category = "Build",
                        PosX = ix * 2f + 1f,
                        PosY = 0f,
                        PosZ = iz * 2f + 1f,
                        RotX = 0f,
                        RotY = 0f,
                        RotZ = 0f,
                        RotW = 1f,
                        AdditionalInfo = string.Empty,
                        ScaleX = 1f,
                        ScaleY = 1f,
                        ScaleZ = 1f
                    };

                    if (SpawnSinglePiece(tile, origin))
                    {
                        spawned++;
                    }
                }
            }

            _taggedIndexHydrated = true;
            return spawned;
        }

        /// <summary>
        /// Stamps ONLY the public TttZdoKeys.ArenaPieceTag = true on all Piece/WearNTear ZDOs within
        /// the sky arena bounds (excluding dynamic round pickups and corpses) so newly Hammer-placed
        /// sky pieces remain immune to support wear after /ttt_edit off and clean up on map switch.
        /// </summary>
        public int StampArenaPieceTagsInBounds(float centerX, float elevationY, float centerZ)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null || ZNetScene.instance == null)
            {
                return 0;
            }

            const float maxHorizDistSq = 160f * 160f;
            const float maxVertDist = 120f;
            long sessionId = ZDOMan.GetSessionID();
            int stamped = 0;

            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (zdo == null || !zdo.IsValid()) continue;
                if (ZDOMan.instance.m_deadZDOs.ContainsKey(zdo.m_uid)) continue;
                if (zdo.GetBool(TttZdoKeys.ArenaPieceTag, false)) continue;
                if (zdo.GetInt(TttZdoKeys.RoundDynamicTag, 0) != 0) continue;
                if (zdo.GetInt(TttZdoKeys.CorpseUid, 0) != 0) continue;

                Vector3 worldPos = zdo.GetPosition();
                float dx = worldPos.x - centerX;
                float dz = worldPos.z - centerZ;
                if (dx * dx + dz * dz > maxHorizDistSq) continue;
                if (Math.Abs(worldPos.y - elevationY) > maxVertDist) continue;

                GameObject? prefab = ZNetScene.instance.GetPrefab(zdo.GetPrefab());
                if (prefab == null) continue;
                if (prefab.GetComponent<Player>() != null || prefab.GetComponent<ItemDrop>() != null) continue;
                if (prefab.GetComponent<Piece>() == null && prefab.GetComponent<WearNTear>() == null) continue;

                zdo.SetOwner(sessionId);
                zdo.Set(TttZdoKeys.ArenaPieceTag, true);
                stamped++;
            }

            return stamped;
        }

        /// <summary>
        /// Scans all arena Piece/WearNTear ZDOs within 160m horizontally and 120m vertically of
        /// (centerX, elevationY, centerZ) into relative BlueprintPieceDef entries for live validation/export.
        /// </summary>
        public List<BlueprintPieceDef> ScanArenaPiecesFromZdos(float centerX, float elevationY, float centerZ)
        {
            var pieces = new List<BlueprintPieceDef>();
            if (ZDOMan.instance == null || ZNetScene.instance == null)
            {
                return pieces;
            }

            const float maxHorizDistSq = 160f * 160f;
            const float maxVertDist = 120f;
            Vector3 origin = new Vector3(centerX, elevationY, centerZ);

            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (zdo == null || !zdo.IsValid()) continue;
                if (ZDOMan.instance.m_deadZDOs.ContainsKey(zdo.m_uid)) continue;
                if (zdo.GetInt(TttZdoKeys.RoundDynamicTag, 0) != 0) continue;
                if (zdo.GetInt(TttZdoKeys.CorpseUid, 0) != 0) continue;

                Vector3 worldPos = zdo.GetPosition();
                float dx = worldPos.x - centerX;
                float dz = worldPos.z - centerZ;
                if (dx * dx + dz * dz > maxHorizDistSq) continue;
                if (Math.Abs(worldPos.y - elevationY) > maxVertDist) continue;

                GameObject? prefab = ZNetScene.instance.GetPrefab(zdo.GetPrefab());
                if (prefab == null) continue;
                if (prefab.GetComponent<Player>() != null || prefab.GetComponent<ItemDrop>() != null) continue;
                if (prefab.GetComponent<Piece>() == null && prefab.GetComponent<WearNTear>() == null) continue;

                Vector3 relPos = worldPos - origin;
                Quaternion rot = zdo.GetRotation();
                Vector3 scale = zdo.GetVec3(ZDOVars.s_scaleHash, Vector3.one);
                if (scale == Vector3.zero)
                {
                    scale = Vector3.one;
                }

                string trapTag = zdo.GetString(TttZdoKeys.ArenaTrapTag, string.Empty);

                pieces.Add(new BlueprintPieceDef
                {
                    Prefab = prefab.name,
                    Category = "Build",
                    PosX = relPos.x,
                    PosY = relPos.y,
                    PosZ = relPos.z,
                    RotX = rot.x,
                    RotY = rot.y,
                    RotZ = rot.z,
                    RotW = rot.w,
                    AdditionalInfo = string.IsNullOrWhiteSpace(trapTag) ? string.Empty : trapTag.Trim(),
                    ScaleX = scale.x,
                    ScaleY = scale.y,
                    ScaleZ = scale.z
                });
            }

            pieces.Sort((a, b) =>
            {
                int cmp = string.Compare(a.Prefab, b.Prefab, StringComparison.Ordinal);
                if (cmp != 0) return cmp;
                cmp = a.PosY.CompareTo(b.PosY);
                if (cmp != 0) return cmp;
                cmp = a.PosX.CompareTo(b.PosX);
                if (cmp != 0) return cmp;
                return a.PosZ.CompareTo(b.PosZ);
            });

            return pieces;
        }

        public void SetArenaPiecesRemovable(bool removable)
        {
            List<WearNTear> allPieces = WearNTear.GetAllInstances();
            if (allPieces == null) return;

            for (int i = 0; i < allPieces.Count; i++)
            {
                WearNTear wnt = allPieces[i];
                if (wnt == null) continue;
                if (IsArenaPiece(wnt) || IsSkyEditPiece(wnt))
                {
                    Piece piece = wnt.GetComponent<Piece>();
                    if (piece != null)
                    {
                        piece.m_canBeRemoved = removable;
                    }
                }
            }
        }

        public void LockArenaPieces()
        {
            List<WearNTear> allPieces = WearNTear.GetAllInstances();
            if (allPieces == null) return;

            for (int i = 0; i < allPieces.Count; i++)
            {
                WearNTear wnt = allPieces[i];
                if (wnt == null) continue;
                if (IsArenaPiece(wnt))
                {
                    ConfigureIndestructibleWearNTear(wnt);
                }
            }
        }

        /// <summary>
        /// Respawns any missing blueprint pieces carrying the specified public structural trapTag
        /// (e.g. destroyed TrapdoorDrop floor tiles or ChandelierDrop beams/lanterns) on Prep/Post.
        /// </summary>
        public int RespawnPiecesByTrapTag(string trapTag)
        {
            if (string.IsNullOrWhiteSpace(trapTag)) return 0;
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZNetScene.instance == null || _activeArena == null)
            {
                return 0;
            }

            string normalizedTag = trapTag.Trim();
            Vector3 origin = new Vector3(_centerX, _elevationY, _centerZ);
            var existingTagged = new List<ZDO>();
            CollectTaggedArenaZdos(normalizedTag, existingTagged);

            int respawned = 0;

            for (int i = 0; i < _activeArena.Pieces.Count; i++)
            {
                BlueprintPieceDef pieceDef = _activeArena.Pieces[i];
                if (!string.Equals(pieceDef.AdditionalInfo, normalizedTag, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                Vector3 worldPos = origin + new Vector3(pieceDef.PosX, pieceDef.PosY, pieceDef.PosZ);
                if (HasExistingTaggedPieceNear(existingTagged, worldPos, 0.45f))
                {
                    continue;
                }

                if (SpawnSinglePiece(pieceDef, origin))
                {
                    respawned++;
                }
            }

            return respawned;
        }

        /// <summary>
        /// Ensures all tagged interactive arena pieces (trapdoors, chandeliers, gates, lanterns) exist on Prep.
        /// </summary>
        public int RespawnAllMissingTaggedPieces()
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || _activeArena == null)
            {
                return 0;
            }

            var seenTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int total = 0;
            for (int i = 0; i < _activeArena.Pieces.Count; i++)
            {
                string tag = _activeArena.Pieces[i].AdditionalInfo;
                if (!string.IsNullOrWhiteSpace(tag) && seenTags.Add(tag))
                {
                    total += RespawnPiecesByTrapTag(tag);
                }
            }

            return total;
        }

        private void SpawnArenaPieces(ArenaDefinition definition, float centerX, float elevationY, float centerZ, bool nonPersistent = false)
        {
            if (ZNetScene.instance == null) return;

            Vector3 origin = new Vector3(centerX, elevationY, centerZ);
            for (int i = 0; i < definition.Pieces.Count; i++)
            {
                SpawnSinglePiece(definition.Pieces[i], origin, nonPersistent);
            }
        }

        private bool SpawnSinglePiece(BlueprintPieceDef pieceDef, Vector3 origin, bool nonPersistent = false)
        {
            if (ZNetScene.instance == null || pieceDef == null) return false;

            GameObject prefab = ResolvePrefab(pieceDef.Prefab);
            if (prefab == null) return false;

            Vector3 worldPos = origin + new Vector3(pieceDef.PosX, pieceDef.PosY, pieceDef.PosZ);
            Quaternion worldRot = new Quaternion(pieceDef.RotX, pieceDef.RotY, pieceDef.RotZ, pieceDef.RotW);
            GameObject instance = UnityEngine.Object.Instantiate(prefab, worldPos, worldRot);
            if (instance == null) return false;

            StripSmokeAndEnableInfiniteFuel(instance, prefab);

            Vector3 scale = new Vector3(pieceDef.ScaleX, pieceDef.ScaleY, pieceDef.ScaleZ);
            bool hasCustomScale = scale != Vector3.one;

            ZNetView nview = instance.GetComponent<ZNetView>();
            if (nview != null)
            {
                if (nonPersistent)
                {
                    nview.m_persistent = false;
                }

                if (hasCustomScale)
                {
                    nview.m_syncInitialScale = true;
                    nview.SetLocalScale(scale);
                }

                ZDO zdo = nview.GetZDO();
                if (zdo != null)
                {
                    if (nonPersistent)
                    {
                        zdo.Persistent = false;
                    }

                    if (hasCustomScale)
                    {
                        zdo.Set(ZDOVars.s_scaleHash, scale);
                    }

                    zdo.Set(TttZdoKeys.ArenaPieceTag, true);
                    if (!string.IsNullOrWhiteSpace(pieceDef.AdditionalInfo))
                    {
                        string normalizedTag = pieceDef.AdditionalInfo.Trim();
                        zdo.Set(TttZdoKeys.ArenaTrapTag, normalizedTag);
                        RegisterTaggedZdo(normalizedTag, zdo.m_uid);
                    }
                }
            }
            else if (hasCustomScale)
            {
                instance.transform.localScale = scale;
            }

            WearNTear wnt = instance.GetComponent<WearNTear>();
            if (wnt != null)
            {
                ConfigureIndestructibleWearNTear(wnt);
            }

            Piece piece = instance.GetComponent<Piece>();
            if (piece != null)
            {
                piece.m_canBeRemoved = false;
            }

            return true;
        }

        private static (bool hasSmoke, bool hasFireplace) GetPrefabLightFlags(GameObject? prefab)
        {
            if (prefab == null) return (true, true);

            if (_prefabLightCache.TryGetValue(prefab, out var cached))
            {
                return cached;
            }

            bool hasSmoke = prefab.GetComponentsInChildren<SmokeSpawner>(true).Length > 0;
            bool hasFireplace = prefab.GetComponentsInChildren<Fireplace>(true).Length > 0;
            var flags = (hasSmoke, hasFireplace);
            _prefabLightCache[prefab] = flags;
            return flags;
        }

        private static void StripSmokeAndEnableInfiniteFuel(GameObject instance, GameObject? prefab)
        {
            if (instance == null) return;

            var (hasSmoke, hasFireplace) = GetPrefabLightFlags(prefab);
            if (hasSmoke)
            {
                SmokeSpawner[] smokeSpawners = instance.GetComponentsInChildren<SmokeSpawner>(true);
                for (int s = 0; s < smokeSpawners.Length; s++)
                {
                    if (smokeSpawners[s] != null)
                    {
                        UnityEngine.Object.DestroyImmediate(smokeSpawners[s]);
                    }
                }
            }

            if (hasFireplace)
            {
                Fireplace[] fireplaces = instance.GetComponentsInChildren<Fireplace>(true);
                for (int f = 0; f < fireplaces.Length; f++)
                {
                    if (fireplaces[f] != null)
                    {
                        fireplaces[f].m_infiniteFuel = true;
                        fireplaces[f].m_smokeSpawner = null;
                    }
                }
            }
        }

        private static bool HasExistingTaggedPieceNear(List<ZDO> taggedZdos, Vector3 worldPos, float maxDist)
        {
            if (taggedZdos == null || taggedZdos.Count == 0 || ZDOMan.instance == null) return false;

            float maxDistSq = maxDist * maxDist;
            for (int i = 0; i < taggedZdos.Count; i++)
            {
                ZDO zdo = taggedZdos[i];
                if (zdo == null || !zdo.IsValid()) continue;
                if (ZDOMan.instance.m_deadZDOs.ContainsKey(zdo.m_uid)) continue;

                if ((zdo.GetPosition() - worldPos).sqrMagnitude <= maxDistSq)
                {
                    return true;
                }
            }

            return false;
        }

        private bool HasExistingTaggedPieceNear(string trapTag, Vector3 worldPos, float maxDist)
        {
            var matches = new List<ZDO>();
            CollectTaggedArenaZdos(trapTag, matches);
            return HasExistingTaggedPieceNear(matches, worldPos, maxDist);
        }

        private static GameObject ResolvePrefab(string prefabName)
        {
            if (ZNetScene.instance == null || string.IsNullOrEmpty(prefabName)) return null!;

            GameObject direct = ZNetScene.instance.GetPrefab(prefabName);
            if (direct != null) return direct;

            // Smokeless Valheim 1.0 lighting fallbacks for legacy/custom blueprints
            if (prefabName.Equals("piece_dvergr_lantern", StringComparison.OrdinalIgnoreCase))
            {
                return ZNetScene.instance.GetPrefab("piece_dvergr_wall_lantern")
                    ?? ZNetScene.instance.GetPrefab("piece_dvergr_pole");
            }

            if (prefabName.Equals("piece_dvergr_wall_lantern", StringComparison.OrdinalIgnoreCase))
            {
                return ZNetScene.instance.GetPrefab("piece_dvergr_pole");
            }

            if (prefabName.Equals("stone_floor_2x2", StringComparison.OrdinalIgnoreCase))
            {
                return ZNetScene.instance.GetPrefab("stone_floor");
            }

            if (prefabName.Equals("wood_pole_log_4", StringComparison.OrdinalIgnoreCase))
            {
                return ZNetScene.instance.GetPrefab("wood_log_pole4")
                    ?? ZNetScene.instance.GetPrefab("wood_pole2");
            }

            if (prefabName.Equals("blackmarble_2x2x2", StringComparison.OrdinalIgnoreCase))
            {
                return ZNetScene.instance.GetPrefab("stone_wall_4x2");
            }

            if (prefabName.Equals("stone_stair", StringComparison.OrdinalIgnoreCase))
            {
                return ZNetScene.instance.GetPrefab("wood_stair");
            }

            return null!;
        }

        private static bool HasExistingArenaPiecesNear(float centerX, float elevationY, float centerZ)
        {
            if (ZDOMan.instance == null) return false;

            const float searchRadiusSq = 250f * 250f;
            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (zdo == null || !zdo.IsValid()) continue;
                if (ZDOMan.instance.m_deadZDOs.ContainsKey(zdo.m_uid)) continue;
                if (!zdo.GetBool(TttZdoKeys.ArenaPieceTag, false)) continue;

                Vector3 pos = zdo.GetPosition();
                float dx = pos.x - centerX;
                float dz = pos.z - centerZ;
                if (dx * dx + dz * dz <= searchRadiusSq && Math.Abs(pos.y - elevationY) <= 150f)
                {
                    return true;
                }
            }

            return false;
        }

        private void ClearExistingArenaPieces()
        {
            RestoreSuppressedWorldVisuals();
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null) return;

            var toRemove = new List<ZDO>();
            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (zdo != null &&
                    zdo.IsValid() &&
                    !ZDOMan.instance.m_deadZDOs.ContainsKey(zdo.m_uid) &&
                    zdo.GetBool(TttZdoKeys.ArenaPieceTag, false))
                {
                    toRemove.Add(zdo);
                }
            }

            _taggedArenaZdos.Clear();
            _taggedIndexHydrated = false;

            if (toRemove.Count == 0) return;

            long sessionId = ZDOMan.GetSessionID();
            for (int i = 0; i < toRemove.Count; i++)
            {
                ZDO zdo = toRemove[i];
                if (zdo == null || !zdo.IsValid()) continue;

                zdo.SetOwner(sessionId);

                if (ZNetScene.instance != null &&
                    ZNetScene.instance.m_instances != null &&
                    ZNetScene.instance.m_instances.TryGetValue(zdo, out ZNetView view))
                {
                    ZNetScene.instance.m_instances.Remove(zdo);
                    if (view != null)
                    {
                        view.ResetZDO();
                        if (view.gameObject != null)
                        {
                            UnityEngine.Object.Destroy(view.gameObject);
                        }
                    }
                }

                ZDOMan.instance.DestroyZDO(zdo);
            }

            ZDOMan.instance.SendDestroyed();
        }

        internal static bool IsArenaPiece(WearNTear? wnt)
        {
            if (wnt == null) return false;
            ZNetView nview = wnt.m_nview;
            if (nview == null || !nview.IsValid()) return false;
            return nview.GetZDO().GetBool(TttZdoKeys.ArenaPieceTag, false);
        }

        private static void ConfigureIndestructibleWearNTear(WearNTear wnt)
        {
            wnt.m_noSupportWear = true;
            wnt.m_noRoofWear = true;
            wnt.m_snowDamageImmune = true;
            wnt.m_ashDamageImmune = true;
            wnt.m_burnable = false;
            wnt.m_health = 1000000f;

            Piece piece = wnt.GetComponent<Piece>();
            if (piece != null)
            {
                piece.m_canBeRemoved = ArenaEditorController.LocalEditModeActive || ArenaEditorController.IsServerEditModeActive;
            }

            GameObject? prefab = null;
            if (ZNetScene.instance != null && wnt.m_nview != null && wnt.m_nview.IsValid())
            {
                prefab = ZNetScene.instance.GetPrefab(wnt.m_nview.GetZDO().GetPrefab());
            }

            StripSmokeAndEnableInfiniteFuel(wnt.gameObject, prefab);
        }

        internal static bool IsSkyEditPiece(WearNTear? wnt)
        {
            if (wnt == null) return false;
            if (!ArenaEditorController.IsServerEditModeActive && !ArenaEditorController.LocalEditModeActive)
            {
                return false;
            }

            return wnt.transform.position.y >= SkyArenaMinY;
        }

        internal static bool IsViewerInSkyArena()
        {
            if ((ZNet.instance != null && ZNet.instance.IsDedicated()) || GUIManager.IsHeadless())
            {
                return false;
            }

            if (Instance.IsArenaLoaded && Instance.GetArenaCenter().y < SkyArenaMinY)
            {
                return false;
            }

            if (Player.m_localPlayer != null && Player.m_localPlayer.transform.position.y >= SkyArenaMinY)
            {
                return true;
            }

            Camera mainCam = Utils.GetMainCamera();
            if (mainCam != null && mainCam.transform.position.y >= SkyArenaMinY)
            {
                return true;
            }

            return false;
        }

        internal static bool IsViewerInActiveArena()
        {
            if ((ZNet.instance != null && ZNet.instance.IsDedicated()) || GUIManager.IsHeadless())
            {
                return false;
            }

            if (IsViewerInSkyArena())
            {
                return true;
            }

            if (!Instance.IsArenaLoaded)
            {
                return false;
            }

            if (Player.m_localPlayer != null && Instance.IsInsideActiveArenaBounds(Player.m_localPlayer.transform.position))
            {
                return true;
            }

            Camera mainCam = Utils.GetMainCamera();
            if (mainCam != null && Instance.IsInsideActiveArenaBounds(mainCam.transform.position))
            {
                return true;
            }

            return false;
        }

        private static void ApplyNiflheimFog()
        {
            if (!_niflheimFogApplied)
            {
                _savedFogEnabled = RenderSettings.fog;
                _savedFogMode = RenderSettings.fogMode;
                _savedFogDensity = RenderSettings.fogDensity;
                _savedFogColor = RenderSettings.fogColor;
                _niflheimFogApplied = true;
            }

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.055f;
            RenderSettings.fogColor = new Color(0.58f, 0.68f, 0.78f);
        }

        private static void RestoreNiflheimFogIfNeeded()
        {
            if (!_niflheimFogApplied) return;
            _niflheimFogApplied = false;
            RenderSettings.fog = _savedFogEnabled;
            RenderSettings.fogMode = _savedFogMode;
            RenderSettings.fogDensity = _savedFogDensity;
            RenderSettings.fogColor = _savedFogColor;
        }

        [HarmonyPatch(typeof(ZNet), "SaveWorld", typeof(bool))]
        [HarmonyPrefix]
        private static bool ZNet_SaveWorld_Prefix()
        {
            if ((TttSessionGate.IsActiveSession || TttSessionGate.IsProfileSaveBlockedForSession) &&
                (TttConfig.Instance?.BlockWorldSavesInTtt.Value ?? true))
            {
                return false;
            }

            return true;
        }

        [HarmonyPatch(typeof(WearNTear), "Start")]
        [HarmonyPostfix]
        private static void WearNTear_Start_Postfix(WearNTear __instance)
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest) return;

            if (IsArenaPiece(__instance))
            {
                ConfigureIndestructibleWearNTear(__instance);
            }
            else if (IsSkyEditPiece(__instance))
            {
                __instance.m_noSupportWear = true;
                __instance.m_noRoofWear = true;
            }
        }

        [HarmonyPatch(typeof(WearNTear), nameof(WearNTear.Damage), typeof(HitData))]
        [HarmonyPrefix]
        private static bool WearNTear_Damage_Prefix(WearNTear __instance)
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest) return true;
            if (IsArenaPiece(__instance)) return false;
            if (TttSessionGate.IsActiveSession &&
                __instance != null &&
                Instance.IsArenaLoaded &&
                Instance.IsInsideActiveArenaBounds(__instance.transform.position))
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(WearNTear), nameof(WearNTear.ApplyDamage), typeof(float), typeof(HitData))]
        [HarmonyPrefix]
        private static bool WearNTear_ApplyDamage_Prefix(WearNTear __instance, ref bool __result)
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest) return true;

            if (IsArenaPiece(__instance) ||
                (TttSessionGate.IsActiveSession &&
                 __instance != null &&
                 Instance.IsArenaLoaded &&
                 Instance.IsInsideActiveArenaBounds(__instance.transform.position)))
            {
                __result = false;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(WearNTear), "RPC_Remove", typeof(long), typeof(bool))]
        [HarmonyPrefix]
        private static bool WearNTear_RPC_Remove_Prefix(WearNTear __instance, long sender)
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest) return true;

            if (__instance != null &&
                __instance.m_nview != null &&
                __instance.m_nview.GetZDO() != null &&
                __instance.m_nview.GetZDO().GetBool(TttZdoKeys.ArenaPieceTag, false))
            {
                return ArenaEditorController.IsPeerEditing(sender);
            }

            return true;
        }

        [HarmonyPatch(typeof(WearNTear), nameof(WearNTear.UpdateWear), typeof(float))]
        [HarmonyPrefix]
        private static bool WearNTear_UpdateWear_Prefix(WearNTear __instance)
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest) return true;

            if (IsArenaPiece(__instance) || IsSkyEditPiece(__instance))
            {
                __instance.m_noSupportWear = true;
                __instance.m_noRoofWear = true;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(Door), "RPC_UseDoor", typeof(long), typeof(bool))]
        [HarmonyPrefix]
        private static bool Door_RPC_UseDoor_Prefix(Door __instance)
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest) return true;

            if (FgdEntityRuntime.IsTesterGateDoorLocked(__instance))
            {
                return false;
            }

            return true;
        }

        [HarmonyPatch(typeof(EnvMan), "Update")]
        [HarmonyPostfix]
        private static void EnvMan_Update_Postfix(EnvMan __instance)
        {
            if (__instance == null) return;

            if (!TttSessionGate.IsActiveOrHeadlessTest)
            {
                TttValheimTwistsRuntime.RestoreClientRavenFogIfNeeded(__instance);
                Instance.DestroyRunicWardPerimeterRing();

                if (_forcedClearSkyEnv)
                {
                    __instance.SetForceEnvironment(string.Empty);
                    _forcedClearSkyEnv = false;
                }

                RestoreNiflheimFogIfNeeded();
                return;
            }

            bool inSky = IsViewerInSkyArena();
            bool inActiveArena = inSky || IsViewerInActiveArena();

            Instance.SweepInteriorFoliageIfDue();

            if (inActiveArena && TttValheimTwistsRuntime.IsLocalRavenFogActive)
            {
                TttValheimTwistsRuntime.TickClientRavenFog(__instance, Time.unscaledDeltaTime);
            }
            else
            {
                if (inActiveArena)
                {
                    TttValheimTwistsRuntime.TickClientRavenFog(__instance, Time.unscaledDeltaTime);
                }
                else
                {
                    TttValheimTwistsRuntime.RestoreClientRavenFogIfNeeded(__instance);
                }

                if (inSky)
                {
                    if (!_forcedClearSkyEnv || !string.Equals(__instance.m_forceEnv, "Clear", StringComparison.Ordinal))
                    {
                        __instance.SetForceEnvironment("Clear");
                        __instance.ForceInstantEnvironmentSwitch();
                        _forcedClearSkyEnv = true;
                    }
                }
                else if (_forcedClearSkyEnv)
                {
                    __instance.SetForceEnvironment(string.Empty);
                    _forcedClearSkyEnv = false;
                }
            }

            if (inActiveArena)
            {
                bool niflheimMistActive =
                    (_clientRoundPhase == RoundPhase.Prep || _clientRoundPhase == RoundPhase.Active) &&
                    (_clientActiveMutators & RoundMutator.NiflheimDenseMist) != 0;

                if (niflheimMistActive)
                {
                    ApplyNiflheimFog();
                }
                else
                {
                    RestoreNiflheimFogIfNeeded();
                }

                if (ShopTransactionService.IsLocalEclipseActive)
                {
                    ShopTransactionService.ApplyEclipseEnvManOverride(__instance);
                }
            }
            else
            {
                RestoreNiflheimFogIfNeeded();
            }
        }

        [HarmonyPatch(typeof(EnvMan), nameof(EnvMan.GetDayFraction))]
        [HarmonyPostfix]
        private static void EnvMan_GetDayFraction_Postfix(ref float __result)
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest) return;

            if (IsViewerInSkyArena())
            {
                __result = 0.45f;
            }
        }

        [HarmonyPatch(typeof(EnvMan), nameof(EnvMan.IsFreezing))]
        [HarmonyPostfix]
        private static void EnvMan_IsFreezing_Postfix(ref bool __result)
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest) return;

            if (IsViewerInActiveArena())
            {
                __result = false;
            }
        }

        [HarmonyPatch(typeof(EnvMan), nameof(EnvMan.IsCold))]
        [HarmonyPostfix]
        private static void EnvMan_IsCold_Postfix(ref bool __result)
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest) return;

            if (IsViewerInActiveArena())
            {
                __result = false;
            }
        }

        [HarmonyPatch(typeof(EnvMan), nameof(EnvMan.IsWet))]
        [HarmonyPostfix]
        private static void EnvMan_IsWet_Postfix(ref bool __result)
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest) return;

            if (IsViewerInActiveArena())
            {
                __result = false;
            }
        }
    }
}
