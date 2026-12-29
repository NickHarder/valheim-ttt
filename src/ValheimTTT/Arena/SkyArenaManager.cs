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

        private ArenaDefinition? _activeArena;
        private float _centerX;
        private float _elevationY = TttConstants.ArenaElevationY;
        private float _centerZ;
        private string _loadedArenaKey = string.Empty;
        private readonly List<(float x, float y, float z, float yaw)> _worldSpawns = new List<(float x, float y, float z, float yaw)>();
        private readonly Dictionary<string, List<ZDOID>> _taggedArenaZdos = new Dictionary<string, List<ZDOID>>(StringComparer.OrdinalIgnoreCase);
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

            if (_activeArena != null &&
                string.Equals(_activeArena.Name, pkt.ArenaName, StringComparison.OrdinalIgnoreCase) &&
                Math.Abs(_centerX - pkt.CenterX) < 0.01f &&
                Math.Abs(_elevationY - pkt.ElevationY) < 0.01f &&
                Math.Abs(_centerZ - pkt.CenterZ) < 0.01f)
            {
                return;
            }

            PopulateArenaMetadata(pkt.ArenaName, pkt.CenterX, pkt.ElevationY, pkt.CenterZ);
        }

        private static void HandleClientRoundState(RoundStatePacket pkt)
        {
            if (pkt == null) return;

            _clientRoundPhase = pkt.Phase;
            _clientActiveMode = pkt.ActiveMode;
            _clientActiveMutators = pkt.ActiveMutators;

            if (pkt.Phase != RoundPhase.Prep && pkt.Phase != RoundPhase.Active)
            {
                RestoreNiflheimFogIfNeeded();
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
            _activeArena = null;
            _loadedArenaKey = string.Empty;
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
            ArenaDefinition definition = PopulateArenaMetadata(arenaName, centerX, elevationY, centerZ);

            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZNetScene.instance == null)
            {
                return;
            }

            if (ZNet.instance.IsDedicated() || GUIManager.IsHeadless())
            {
                ZNet.instance.SetReferencePosition(new Vector3(centerX, elevationY, centerZ));
            }

            string targetKey = $"{definition.Name}:{centerX:F1}:{elevationY:F1}:{centerZ:F1}";
            if (_loadedArenaKey == targetKey && HasExistingArenaPiecesNear(centerX, elevationY, centerZ))
            {
                HydrateTaggedArenaZdoIndexIfNeeded();
                LockArenaPieces();
                return;
            }

            bool clearedPrevious = false;
            if (!string.IsNullOrEmpty(_loadedArenaKey) && _loadedArenaKey != targetKey)
            {
                ClearExistingArenaPieces();
                clearedPrevious = true;
            }

            if (clearedPrevious || !HasExistingArenaPiecesNear(centerX, elevationY, centerZ))
            {
                SpawnArenaPieces(definition, centerX, elevationY, centerZ);
                _taggedIndexHydrated = true;
            }
            else
            {
                HydrateTaggedArenaZdoIndexIfNeeded();
            }

            _loadedArenaKey = targetKey;
            LockArenaPieces();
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

            if (ZNet.instance.IsDedicated() || GUIManager.IsHeadless())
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

        private void SpawnArenaPieces(ArenaDefinition definition, float centerX, float elevationY, float centerZ)
        {
            if (ZNetScene.instance == null) return;

            Vector3 origin = new Vector3(centerX, elevationY, centerZ);
            for (int i = 0; i < definition.Pieces.Count; i++)
            {
                SpawnSinglePiece(definition.Pieces[i], origin);
            }
        }

        private bool SpawnSinglePiece(BlueprintPieceDef pieceDef, Vector3 origin)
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
                if (hasCustomScale)
                {
                    nview.m_syncInitialScale = true;
                    nview.SetLocalScale(scale);
                }

                ZDO zdo = nview.GetZDO();
                if (zdo != null)
                {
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

                if (ZNetScene.instance != null && ZNetScene.instance.m_instances.TryGetValue(zdo, out ZNetView view))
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
            return !IsArenaPiece(__instance);
        }

        [HarmonyPatch(typeof(WearNTear), nameof(WearNTear.ApplyDamage), typeof(float), typeof(HitData))]
        [HarmonyPrefix]
        private static bool WearNTear_ApplyDamage_Prefix(WearNTear __instance, ref bool __result)
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest) return true;

            if (IsArenaPiece(__instance))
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
                if (_forcedClearSkyEnv)
                {
                    __instance.SetForceEnvironment(string.Empty);
                    _forcedClearSkyEnv = false;
                }

                RestoreNiflheimFogIfNeeded();
                return;
            }

            bool inSky = IsViewerInSkyArena();
            if (inSky)
            {
                if (!_forcedClearSkyEnv || !string.Equals(__instance.m_forceEnv, "Clear", StringComparison.Ordinal))
                {
                    __instance.SetForceEnvironment("Clear");
                    __instance.ForceInstantEnvironmentSwitch();
                    _forcedClearSkyEnv = true;
                }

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
                if (_forcedClearSkyEnv)
                {
                    __instance.SetForceEnvironment(string.Empty);
                    _forcedClearSkyEnv = false;
                }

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

            if (IsViewerInSkyArena())
            {
                __result = false;
            }
        }

        [HarmonyPatch(typeof(EnvMan), nameof(EnvMan.IsCold))]
        [HarmonyPostfix]
        private static void EnvMan_IsCold_Postfix(ref bool __result)
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest) return;

            if (IsViewerInSkyArena())
            {
                __result = false;
            }
        }

        [HarmonyPatch(typeof(EnvMan), nameof(EnvMan.IsWet))]
        [HarmonyPostfix]
        private static void EnvMan_IsWet_Postfix(ref bool __result)
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest) return;

            if (IsViewerInSkyArena())
            {
                __result = false;
            }
        }
    }
}
