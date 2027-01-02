using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Death;
using ValheimTTT.Network;
using ValheimTTT.Server;
using ValheimTTT.UI;

namespace ValheimTTT.Arena
{
    public sealed class FgdEntityRuntime : MonoBehaviour
    {
        public static FgdEntityRuntime Instance { get; private set; } = null!;

        private const float TesterContainmentSeconds = 3.5f;
        private const float TrapdoorAutoRestoreSeconds = 10.0f;
        private const int MaxMurderRuneShards = 24;
        private const float MurderShardPollIntervalSeconds = 0.1f;
        private const float MurderShardProximityRadiusMeters = 1.85f;
        private const float MurderShardProximityMaxVerticalMeters = 2.4f;
        private const float MurderShardDisappearAttributionRadiusMeters = 6.5f;

        private static readonly string[] PrimaryWeaponPrefabs =
        {
            TttWeaponIds.Arbalest,
            TttWeaponIds.HuntsmanBow,
            TttWeaponIds.DvergrRepeater,
            TttWeaponIds.Blunderbuss,
            TttWeaponIds.Battleaxe,
            TttWeaponIds.SkirmishSpear
        };

        private static readonly string[] TacticalWeaponPrefabs =
        {
            TttWeaponIds.ThrowingKnives,
            TttWeaponIds.SmokeBomb,
            TttWeaponIds.FireBomb,
            TttWeaponIds.Discombobulator,
            TttWeaponIds.SkirmishSpear
        };

        private static readonly string[] AllWeaponPrefabs =
        {
            TttWeaponIds.Arbalest,
            TttWeaponIds.HuntsmanBow,
            TttWeaponIds.DvergrRepeater,
            TttWeaponIds.Blunderbuss,
            TttWeaponIds.Battleaxe,
            TttWeaponIds.SkirmishSpear,
            TttWeaponIds.ThrowingKnives,
            TttWeaponIds.SmokeBomb,
            TttWeaponIds.FireBomb,
            TttWeaponIds.Discombobulator
        };

        private static readonly string[] UnifiedAmmoPrefabs =
        {
            "BoltBone",
            "ArrowWood"
        };

        private static readonly HashSet<(uint UserId, uint Id)> LockedTesterGateZdos = new HashSet<(uint UserId, uint Id)>();

        private readonly List<TraitorButtonClientView> _clientTraitorButtons = new List<TraitorButtonClientView>();
        private readonly Dictionary<string, float> _destroyedTrapTagsToRestore = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly List<ActiveHazardZone> _activeHazards = new List<ActiveHazardZone>();
        private readonly List<PendingTesterScan> _pendingTesterScans = new List<PendingTesterScan>();
        private readonly List<TrackedMurderShard> _activeMurderShards = new List<TrackedMurderShard>();
        private readonly Dictionary<string, CachedTesterLanternVisuals> _cachedTesterLightsByTag =
            new Dictionary<string, CachedTesterLanternVisuals>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<(int ButtonId, bool Usable, int RoundedMeters, int RoundedCooldownSec), string> _cachedTraitorButtonLabels =
            new Dictionary<(int ButtonId, bool Usable, int RoundedMeters, int RoundedCooldownSec), string>();

        private TttRole _localRole = TttRole.None;
        private RoundPhase _localPhase = RoundPhase.Wait;
        private TttGameMode _localActiveMode = TttGameMode.ClassicTtt;
        private bool _localIsDead;
        private float _testerVisualResetTime;
        private string _activeTesterVisualId = string.Empty;
        private float _lastTesterInteractTime;
        private float _lastButtonInteractTime;
        private float _nextMurderShardPollTime;
        private float _localTesterScanEndsAt;
        private float _localTesterCooldownEndsAt;
        private string _localTesterScanId = string.Empty;
        private int _lastPreppedRoundId = -1;
        private bool _eventsBound;

        private GUIStyle? _diamondStyle;
        private GUIStyle? _labelStyle;
        private GUIStyle? _testerPromptStyle;
        private AudioClip? _innocentChimeClip;
        private AudioClip? _traitorAlarmClip;

        private enum HazardKind
        {
            Poison,
            Fire
        }

        private sealed class ActiveHazardZone
        {
            public HazardKind Kind;
            public Vector3 Center;
            public float Radius;
            public float DamagePerTick;
            public float TickInterval;
            public float NextTickTime;
            public float EndTime;
            public ulong ActivatorSteamId;
            public string Label = string.Empty;
        }

        private sealed class PendingTesterScan
        {
            public string TesterId = string.Empty;
            public bool IsTraitor;
            public float CompleteTime;
            public Vector3 TesterPosition;
            public List<ZDO> LockedGates = new List<ZDO>();
        }

        private sealed class TrackedMurderShard
        {
            public ZDOID ZdoId;
            public Vector3 Position;
        }

        private sealed class CachedTesterLanternVisuals
        {
            public readonly List<Light> Lights = new List<Light>();
            public readonly List<ParticleSystem> Particles = new List<ParticleSystem>();
        }

        public static bool IsClassicTttFamily(TttGameMode mode)
        {
            return mode == TttGameMode.ClassicTtt || mode == TttGameMode.JackalHunt;
        }

        public static FgdEntityRuntime EnsureInitialized()
        {
            if (Instance != null) return Instance;

            var go = new GameObject("ValheimTTT_FgdEntityRuntime");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<FgdEntityRuntime>();
            Instance.BindEvents();
            return Instance;
        }

        public static ZDOID SpawnRoundDynamicPickup(string prefabName, Vector3 worldPos, int roundId, int stackCount = 1)
        {
            return SpawnDynamicPickup(prefabName, worldPos, roundId, stackCount);
        }

        public IReadOnlyList<(float x, float y, float z)> GetActiveMurderShardPositions()
        {
            if (_activeMurderShards.Count == 0)
            {
                return Array.Empty<(float x, float y, float z)>();
            }

            var positions = new List<(float x, float y, float z)>(_activeMurderShards.Count);
            for (int i = 0; i < _activeMurderShards.Count; i++)
            {
                Vector3 p = _activeMurderShards[i].Position;
                positions.Add((p.x, p.y, p.z));
            }

            return positions;
        }

        public void RemoveTrackedMurderShardNear(float x, float y, float z, float maxDistanceMeters = 2.5f)
        {
            if (_activeMurderShards.Count == 0)
            {
                return;
            }

            float maxDistSq = maxDistanceMeters * maxDistanceMeters;
            ZDOMan? zdoMan = ZDOMan.instance;
            for (int i = _activeMurderShards.Count - 1; i >= 0; i--)
            {
                TrackedMurderShard shard = _activeMurderShards[i];
                float dx = shard.Position.x - x;
                float dy = shard.Position.y - y;
                float dz = shard.Position.z - z;
                if (dx * dx + dy * dy + dz * dz <= maxDistSq)
                {
                    if (zdoMan != null && !zdoMan.m_deadZDOs.ContainsKey(shard.ZdoId))
                    {
                        ZDO? zdo = zdoMan.GetZDO(shard.ZdoId);
                        if (zdo != null && zdo.IsValid())
                        {
                            DestroyTrackedShardZdo(zdo);
                            zdoMan.SendDestroyed();
                        }
                    }

                    _activeMurderShards.RemoveAt(i);
                    return;
                }
            }
        }

        public static bool IsTesterGateZdoLocked(uint userId, uint id) =>
            LockedTesterGateZdos.Contains((userId, id));

        public static bool IsTesterGateZdoLocked(ZDOID uid) =>
            LockedTesterGateZdos.Contains((unchecked((uint)uid.UserID), uid.ID));

        internal static bool IsTesterGateDoorLocked(Door? door)
        {
            if (door == null || LockedTesterGateZdos.Count == 0) return false;
            ZNetView nview = door.m_nview;
            if (nview == null || !nview.IsValid()) return false;
            return IsTesterGateZdoLocked(nview.GetZDO().m_uid);
        }

        public void ResetAll()
        {
            _lastPreppedRoundId = -1;
            ClearPendingTesterScans();
            _destroyedTrapTagsToRestore.Clear();
            _activeHazards.Clear();
            _activeMurderShards.Clear();
            _clientTraitorButtons.Clear();
            _cachedTesterLightsByTag.Clear();
            _cachedTraitorButtonLabels.Clear();
            _localRole = TttRole.None;
            _localPhase = RoundPhase.Wait;
            _localActiveMode = TttGameMode.ClassicTtt;
            _localIsDead = false;
            _testerVisualResetTime = 0f;
            _activeTesterVisualId = string.Empty;
            _lastTesterInteractTime = 0f;
            _lastButtonInteractTime = 0f;
            _nextMurderShardPollTime = 0f;
            _localTesterScanEndsAt = 0f;
            _localTesterCooldownEndsAt = 0f;
            _localTesterScanId = string.Empty;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);
            BindEvents();
        }

        public void BindEvents()
        {
            if (_eventsBound) return;
            _eventsBound = true;

            SkyArenaManager.Instance.EnsureSubscribed();
            HandleRoutedRpcFirewall.IsDoorZdoLocked = (userId, id) => IsTesterGateZdoLocked(userId, id);

            RoundStateMachine.Instance.OnPrepStarted += OnServerPrepStarted;
            RoundStateMachine.Instance.OnPostStarted += OnServerPostStarted;

            TrapAndTesterController.Instance.OnTrapTriggeredByPlayer += HandleTrapTriggeredByPlayer;
            TrapAndTesterController.Instance.OnTesterResult += HandleServerTesterResult;

            UnicastRpcBus.OnTraitorButtonsReceived += HandleClientTraitorButtonsReceived;
            UnicastRpcBus.OnTesterResultReceived += HandleClientTesterResultReceived;
            UnicastRpcBus.OnRoundStateReceived += HandleClientRoundStateReceived;
            UnicastRpcBus.OnRoleAssigned += HandleClientRoleAssigned;
            UnicastRpcBus.OnArenaSyncReceived += HandleClientArenaSyncReceived;
        }

        private void OnDestroy()
        {
            if (!_eventsBound) return;
            _eventsBound = false;

            HandleRoutedRpcFirewall.IsDoorZdoLocked = null;

            RoundStateMachine.Instance.OnPrepStarted -= OnServerPrepStarted;
            RoundStateMachine.Instance.OnPostStarted -= OnServerPostStarted;

            TrapAndTesterController.Instance.OnTrapTriggeredByPlayer -= HandleTrapTriggeredByPlayer;
            TrapAndTesterController.Instance.OnTesterResult -= HandleServerTesterResult;

            UnicastRpcBus.OnTraitorButtonsReceived -= HandleClientTraitorButtonsReceived;
            UnicastRpcBus.OnTesterResultReceived -= HandleClientTesterResultReceived;
            UnicastRpcBus.OnRoundStateReceived -= HandleClientRoundStateReceived;
            UnicastRpcBus.OnRoleAssigned -= HandleClientRoleAssigned;
            UnicastRpcBus.OnArenaSyncReceived -= HandleClientArenaSyncReceived;
        }

        public void OnServerPrepStarted(int roundId)
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest) return;
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
            if (roundId > 0 && _lastPreppedRoundId == roundId) return;
            _lastPreppedRoundId = roundId;

            ClearPendingTesterScans();
            _activeHazards.Clear();
            _activeMurderShards.Clear();

            string rotationArena = RoundStateMachine.Instance.MapRotation.CurrentArenaName;
            string configArena = TttConfig.Instance != null ? TttConfig.Instance.ActiveArenaName.Value : "FjordKeep";
            string arenaName = !string.IsNullOrWhiteSpace(rotationArena) ? rotationArena : configArena;
            if (string.IsNullOrWhiteSpace(arenaName))
            {
                arenaName = "FjordKeep";
            }

            float configCenterX = TttConfig.Instance != null ? TttConfig.Instance.ArenaCenterX.Value : 0f;
            float configElevationY = TttConfig.Instance != null ? TttConfig.Instance.ArenaElevationY.Value : TttConstants.ArenaElevationY;
            float configCenterZ = TttConfig.Instance != null ? TttConfig.Instance.ArenaCenterZ.Value : 0f;

            SkyArenaManager.Instance.EnsureArenaLoaded(arenaName, configCenterX, configElevationY, configCenterZ);
            (float centerX, float elevationY, float centerZ) = SkyArenaManager.Instance.GetArenaCenter();
            float boundaryRadius = SkyArenaManager.Instance.ActiveBoundaryRadius;

            RestoreAllDestroyedTrapPieces();
            RoundStateMachine.Instance.ClearOpenTrapdoors();
            SkyArenaManager.Instance.RespawnAllMissingTaggedPieces();
            ZdoRoundCleaner.Instance.CleanupArenaRoundArtifacts(
                centerX,
                elevationY,
                centerZ,
                Math.Max(260f, boundaryRadius + 40f));
            _cachedTesterLightsByTag.Clear();
            RebuildTesterLanternCache();

            LoadControllerEntitiesFromActiveArena(centerX, elevationY, centerZ);

            var mapRotation = RoundStateMachine.Instance.MapRotation;
            UnicastRpcBus.SendArenaSyncAll(new ArenaSyncPacket
            {
                ArenaName = SkyArenaManager.Instance.ActiveArena?.Name ?? arenaName,
                CenterX = centerX,
                ElevationY = elevationY,
                CenterZ = centerZ,
                RoundOnArena = Math.Min(mapRotation.RoundsPerArena, mapRotation.RoundsPlayedOnCurrentArena + 1),
                MaxRoundsPerArena = mapRotation.RoundsPerArena,
                ActiveMode = RoundStateMachine.Instance.ActiveGameMode,
                ActiveMutators = RoundStateMachine.Instance.ActiveMutators,
                PresetLabel = TttEffectiveConfig.Current.PresetLabel,
                BoundaryRadius = boundaryRadius
            });

            SpawnRoundLoot(roundId);
            ShopTransactionService.SpawnRoundBanquetMeads(SkyArenaManager.Instance.ActiveArena, centerX, elevationY, centerZ);
            ResetTesterLanternVisual();
        }

        private void OnServerPostStarted(RoundSummaryData summary)
        {
            _lastPreppedRoundId = -1;
            ClearPendingTesterScans();
            RestoreAllDestroyedTrapPieces();
            _activeHazards.Clear();
            _activeMurderShards.Clear();
        }

        public void LoadControllerEntitiesFromActiveArena(float centerX, float elevationY, float centerZ)
        {
            ArenaDefinition? arena = SkyArenaManager.Instance.ActiveArena;
            if (arena == null) return;

            // Non-Classic-family modes (Murder, Infection, Hunter, Duel): skip loading Traitor Buttons, Testers,
            // and DrakkarSkyFleet gangplank TrapdoorDrop so melee modes can never be marooned.
            // ClassicTtt and JackalHunt share full social-deduction arena entities.
            try
            {
                if (!IsClassicTttFamily(RoundStateMachine.Instance.ActiveGameMode))
                {
                    TrapAndTesterController.Instance.LoadArenaEntities(
                        Array.Empty<TraitorButtonDef>(),
                        Array.Empty<(string id, float x, float y, float z)>());
                    return;
                }

                var worldButtons = new List<TraitorButtonDef>(arena.TraitorButtons.Count);
                for (int i = 0; i < arena.TraitorButtons.Count; i++)
                {
                    TraitorButtonDef b = arena.TraitorButtons[i];
                    worldButtons.Add(new TraitorButtonDef
                    {
                        ButtonId = b.ButtonId,
                        Label = b.Label,
                        Action = b.Action,
                        PosX = centerX + b.PosX,
                        PosY = elevationY + b.PosY,
                        PosZ = centerZ + b.PosZ,
                        CooldownSeconds = b.CooldownSeconds,
                        NextReadyWorldTime = 0f,
                        ActivationRange = b.ActivationRange,
                        TargetTag = b.TargetTag
                    });
                }

                TrapAndTesterController.Instance.LoadArenaEntities(
                    worldButtons,
                    Array.Empty<(string id, float x, float y, float z)>());

                for (int i = 0; i < arena.Testers.Count; i++)
                {
                    TesterEntityDef t = arena.Testers[i];
                    TrapAndTesterController.Instance.RegisterTester(
                        t.Id,
                        centerX + t.X,
                        elevationY + t.Y,
                        centerZ + t.Z,
                        t.Radius,
                        t.CooldownSeconds);
                }
            }
            finally
            {
                SkyArenaPathfindingPatches.PokeArenaNavMesh(new Vector3(centerX, elevationY, centerZ));
            }
        }

        public void SpawnRoundLoot(int roundId)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZNetScene.instance == null) return;

            _activeMurderShards.Clear();

            ArenaDefinition? arena = SkyArenaManager.Instance.ActiveArena;
            if (arena == null) return;

            RoundStateMachine fsm = RoundStateMachine.Instance;
            TttGameMode activeMode = fsm.ActiveGameMode;
            RoundMutator activeMutators = fsm.ActiveMutators;

            // GoldenCrossbowsOnly and Duel skip normal floor weapon/ammo spawns.
            if (activeMode == TttGameMode.Duel || (activeMutators & RoundMutator.GoldenCrossbowsOnly) != 0)
            {
                return;
            }

            (float cx, float cy, float cz) = SkyArenaManager.Instance.GetArenaCenter();
            Vector3 origin = new Vector3(cx, cy, cz);

            // Murder mode spawns glowing TTT_RuneShard clue pickups (up to 24 markers) instead of weapons/ammo.
            if (activeMode == TttGameMode.Murder)
            {
                SpawnMurderRuneShards(arena, origin, roundId);
                return;
            }

            for (int i = 0; i < arena.WeaponSpawns.Count; i++)
            {
                LootMarkerDef marker = arena.WeaponSpawns[i];
                float weight = Mathf.Clamp(marker.Weight, 0.25f, 3.0f);

                // Low-weight side corners spawn probabilistically; high-value spots (>= 1.0) always spawn.
                if (weight < 1.0f && UnityEngine.Random.value > Mathf.Clamp(weight + 0.15f, 0.45f, 1.0f))
                {
                    continue;
                }

                string prefabName;
                if (weight >= 1.5f)
                {
                    // High-value vantage spots reliably spawn primary ranged/skirmish weapons.
                    prefabName = PrimaryWeaponPrefabs[UnityEngine.Random.Range(0, PrimaryWeaponPrefabs.Length)];
                }
                else if (weight < 1.0f)
                {
                    // Side corners bias toward utility & tactical gear.
                    prefabName = TacticalWeaponPrefabs[UnityEngine.Random.Range(0, TacticalWeaponPrefabs.Length)];
                }
                else
                {
                    prefabName = AllWeaponPrefabs[UnityEngine.Random.Range(0, AllWeaponPrefabs.Length)];
                }

                int spawnStack = WeaponStatRegistry.TryGet(prefabName, out WeaponStatProfile profile)
                    ? Math.Max(1, profile.FloorSpawnStackCount)
                    : 1;

                Vector3 spawnPos = origin + new Vector3(marker.X, marker.Y, marker.Z);
                SpawnDynamicPickup(prefabName, spawnPos, roundId, stackCount: spawnStack);

                if (string.Equals(prefabName, TttWeaponIds.Arbalest, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(prefabName, TttWeaponIds.DvergrRepeater, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(prefabName, TttWeaponIds.Blunderbuss, StringComparison.OrdinalIgnoreCase))
                {
                    SpawnDynamicPickup("BoltBone", spawnPos + new Vector3(0.6f, 0f, 0f), roundId, stackCount: 8);
                }
                else if (string.Equals(prefabName, TttWeaponIds.HuntsmanBow, StringComparison.OrdinalIgnoreCase))
                {
                    SpawnDynamicPickup("ArrowWood", spawnPos + new Vector3(0.6f, 0f, 0f), roundId, stackCount: 12);
                }
            }

            // Unified stackable ammo pools (BoltBone & ArrowWood only).
            for (int i = 0; i < arena.AmmoSpawns.Count; i++)
            {
                LootMarkerDef marker = arena.AmmoSpawns[i];
                float weight = Mathf.Clamp(marker.Weight, 0.25f, 3.0f);

                string prefabName = UnifiedAmmoPrefabs[UnityEngine.Random.Range(0, UnifiedAmmoPrefabs.Length)];
                int stackCount = Mathf.Clamp(Mathf.RoundToInt(10f * weight), 6, 20);
                SpawnDynamicPickup(prefabName, origin + new Vector3(marker.X, marker.Y, marker.Z), roundId, stackCount);
            }
        }

        private void SpawnMurderRuneShards(ArenaDefinition arena, Vector3 origin, int roundId)
        {
            var candidates = new List<Vector3>(arena.WeaponSpawns.Count + arena.AmmoSpawns.Count);
            for (int i = 0; i < arena.WeaponSpawns.Count; i++)
            {
                LootMarkerDef m = arena.WeaponSpawns[i];
                candidates.Add(origin + new Vector3(m.X, m.Y, m.Z));
            }

            for (int i = 0; i < arena.AmmoSpawns.Count; i++)
            {
                LootMarkerDef m = arena.AmmoSpawns[i];
                candidates.Add(origin + new Vector3(m.X, m.Y, m.Z));
            }

            if (candidates.Count == 0)
            {
                return;
            }

            // Shuffle markers so shard locations vary each round, capped at 24.
            for (int i = candidates.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                Vector3 tmp = candidates[i];
                candidates[i] = candidates[j];
                candidates[j] = tmp;
            }

            int targetCount = Math.Min(MaxMurderRuneShards, candidates.Count);
            for (int i = 0; i < targetCount; i++)
            {
                Vector3 shardPos = candidates[i];
                // Tag Murder TTT_RuneShard pickups ONLY with TttZdoKeys.RoundDynamicTag (zero secret keys).
                ZDOID zdoId = SpawnDynamicPickup(TttWeaponIds.RuneShard, shardPos, roundId, stackCount: 1);
                if (!zdoId.IsNone())
                {
                    _activeMurderShards.Add(new TrackedMurderShard
                    {
                        ZdoId = zdoId,
                        Position = shardPos
                    });
                }
            }
        }

        private static ZDOID SpawnDynamicPickup(string prefabName, Vector3 worldPos, int roundId, int stackCount)
        {
            if (ZNetScene.instance == null) return ZDOID.None;

            GameObject prefab = ZNetScene.instance.GetPrefab(prefabName);
            if (prefab == null && prefabName.StartsWith("Bolt", StringComparison.OrdinalIgnoreCase))
            {
                prefab = ZNetScene.instance.GetPrefab("BoltBone") ?? ZNetScene.instance.GetPrefab("ArrowWood");
            }
            else if (prefab == null && prefabName.StartsWith("Arrow", StringComparison.OrdinalIgnoreCase))
            {
                prefab = ZNetScene.instance.GetPrefab("ArrowWood");
            }

            if (prefab == null) return ZDOID.None;

            Quaternion yawRot = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);
            GameObject instance = UnityEngine.Object.Instantiate(prefab, worldPos, yawRot);
            if (instance == null) return ZDOID.None;

            ItemDrop itemDrop = instance.GetComponent<ItemDrop>();
            if (itemDrop != null)
            {
                itemDrop.m_autoDestroy = false;
                if (stackCount > 1 && itemDrop.m_itemData != null && itemDrop.m_itemData.m_shared != null)
                {
                    int clamped = Mathf.Clamp(stackCount, 1, Math.Max(1, itemDrop.m_itemData.m_shared.m_maxStackSize));
                    itemDrop.SetStack(clamped);
                }
            }

            ZNetView nview = instance.GetComponent<ZNetView>();
            if (nview != null && nview.IsValid())
            {
                ZDO zdo = nview.GetZDO();
                zdo.Set(TttZdoKeys.RoundDynamicTag, roundId);
                return zdo.m_uid;
            }

            return ZDOID.None;
        }

        public void HandleTrapTriggeredByPlayer(ulong activatorSteamId, TraitorButtonDef button)
        {
            if (button == null) return;
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
            if (!IsClassicTttFamily(RoundStateMachine.Instance.ActiveGameMode)) return;

            switch (button.Action)
            {
                case TraitorButtonAction.TrapdoorDrop:
                    TriggerReplicatedTrapdoorDrop(activatorSteamId, button);
                    break;
                case TraitorButtonAction.PoisonVentBurst:
                    TriggerPoisonVentBurst(activatorSteamId, button);
                    break;
                case TraitorButtonAction.FireJetBurst:
                    TriggerFireJetBurst(activatorSteamId, button);
                    break;
                case TraitorButtonAction.ChandelierDrop:
                    TriggerChandelierDrop(activatorSteamId, button);
                    break;
                case TraitorButtonAction.SabotageTester:
                    // TrapAndTesterController already arms single-use verdict inversion for the next scan.
                    break;
            }
        }

        /// <summary>
        /// Destroys matching tagged trapdoor floor ZDOs via ZDOMan.DestroyZDO so every remote client
        /// immediately drops through the opened hole (wood_floor lacks ZSyncTransform).
        /// </summary>
        private void TriggerReplicatedTrapdoorDrop(ulong activatorSteamId, TraitorButtonDef button)
        {
            if (ZDOMan.instance == null || ZNet.instance == null) return;

            string targetTag = button.TargetTag ?? string.Empty;
            var toDestroy = CollectTaggedArenaZdos(targetTag);

            // Fallback radius search only for legacy untagged custom blueprints
            if (toDestroy.Count == 0 && string.IsNullOrWhiteSpace(targetTag))
            {
                (float cx, float cy, float cz) = SkyArenaManager.Instance.GetArenaCenter();
                Vector3 center = new Vector3(cx, cy, cz);
                int woodFloorHash = "wood_floor".GetStableHashCode();
                foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
                {
                    if (zdo == null || !zdo.IsValid()) continue;
                    if (zdo.GetPrefab() != woodFloorHash) continue;
                    if (!zdo.GetBool(TttZdoKeys.ArenaPieceTag, false)) continue;

                    Vector3 pos = zdo.GetPosition();
                    if (Math.Abs(pos.y - cy) <= 0.75f && Vector3.Distance(new Vector3(pos.x, cy, pos.z), center) <= 3.2f)
                    {
                        toDestroy.Add(zdo);
                    }
                }
            }

            Vector3 wakeCenter = ResolveTrapWorldPosition(targetTag, new Vector3(button.PosX, button.PosY, button.PosZ));
            List<Vector3>? wakePositions = null;
            float trapMinX = float.PositiveInfinity;
            float trapMaxX = float.NegativeInfinity;
            float trapMinZ = float.PositiveInfinity;
            float trapMaxZ = float.NegativeInfinity;
            float trapSurfaceY = wakeCenter.y;
            if (toDestroy.Count > 0)
            {
                wakePositions = new List<Vector3>(toDestroy.Count);
                Vector3 sum = Vector3.zero;
                for (int i = 0; i < toDestroy.Count; i++)
                {
                    if (toDestroy[i] != null && toDestroy[i].IsValid())
                    {
                        Vector3 zPos = toDestroy[i].GetPosition();
                        wakePositions.Add(zPos);
                        sum += zPos;
                        if (zPos.x < trapMinX) trapMinX = zPos.x;
                        if (zPos.x > trapMaxX) trapMaxX = zPos.x;
                        if (zPos.z < trapMinZ) trapMinZ = zPos.z;
                        if (zPos.z > trapMaxZ) trapMaxZ = zPos.z;
                        trapSurfaceY = zPos.y;
                    }
                }

                if (wakePositions.Count > 0)
                {
                    wakeCenter = sum / wakePositions.Count;
                    trapSurfaceY = wakeCenter.y;
                }
            }

            DestroyArenaZdosForTrap(toDestroy);
            if (!float.IsInfinity(trapMinX))
            {
                float worldNow = ZNet.instance != null ? (float)ZNet.instance.GetTimeSeconds() : Time.time;
                string trapKey = !string.IsNullOrWhiteSpace(targetTag) ? targetTag : ("trapdoor_btn_" + button.ButtonId);
                string trapLabel = string.IsNullOrWhiteSpace(button.Label) ? "Trapdoor Shaft" : button.Label;
                RoundStateMachine.Instance.RegisterOpenTrapdoor(
                    trapKey,
                    trapMinX - 1.1f,
                    trapMaxX + 1.1f,
                    trapSurfaceY,
                    trapMinZ - 1.1f,
                    trapMaxZ + 1.1f,
                    worldNow + TrapdoorAutoRestoreSeconds,
                    activatorSteamId,
                    trapLabel);
            }
            TttCorpseComponent.WakeCorpsesNear(wakeCenter, 4.0f);
            if (wakePositions != null)
            {
                for (int i = 0; i < wakePositions.Count; i++)
                {
                    if ((wakePositions[i] - wakeCenter).sqrMagnitude > 1.0f)
                    {
                        TttCorpseComponent.WakeCorpsesNear(wakePositions[i], 4.0f);
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(targetTag))
            {
                _destroyedTrapTagsToRestore[targetTag] = Time.time + TrapdoorAutoRestoreSeconds;
            }
        }

        private void TriggerPoisonVentBurst(ulong activatorSteamId, TraitorButtonDef button)
        {
            Vector3 ventCenter = ResolveTrapWorldPosition(button.TargetTag, new Vector3(button.PosX, button.PosY, button.PosZ));

            _activeHazards.Add(new ActiveHazardZone
            {
                Kind = HazardKind.Poison,
                Center = ventCenter,
                Radius = 6.5f,
                DamagePerTick = 14f,
                TickInterval = 1.0f,
                NextTickTime = Time.time,
                EndTime = Time.time + 6.0f,
                ActivatorSteamId = activatorSteamId,
                Label = string.IsNullOrWhiteSpace(button.Label) ? "Poison Vent" : button.Label
            });

            TrySpawnVfx(ventCenter, "oozebomb_explosion", "vfx_oozebomb_explode");
        }

        private void TriggerFireJetBurst(ulong activatorSteamId, TraitorButtonDef button)
        {
            Vector3 jetCenter = ResolveTrapWorldPosition(button.TargetTag, new Vector3(button.PosX, button.PosY, button.PosZ));

            _activeHazards.Add(new ActiveHazardZone
            {
                Kind = HazardKind.Fire,
                Center = jetCenter,
                Radius = 6.0f,
                DamagePerTick = 18f,
                TickInterval = 0.75f,
                NextTickTime = Time.time,
                EndTime = Time.time + 4.5f,
                ActivatorSteamId = activatorSteamId,
                Label = string.IsNullOrWhiteSpace(button.Label) ? "Fire Jet" : button.Label
            });

            TrySpawnVfx(jetCenter, "vfx_surtlingfire_hit", "vfx_FireAddFuel");
        }

        private void TriggerChandelierDrop(ulong activatorSteamId, TraitorButtonDef button)
        {
            string targetTag = button.TargetTag ?? string.Empty;
            Vector3 chandelierPos = ResolveTrapWorldPosition(targetTag, new Vector3(button.PosX, button.PosY, button.PosZ));

            var chandelierZdos = CollectTaggedArenaZdos(targetTag);
            DestroyArenaZdosForTrap(chandelierZdos);

            if (!string.IsNullOrWhiteSpace(targetTag))
            {
                // Restore destroyed chandelier on Prep/Post (negative restore time = keep fallen until round end).
                _destroyedTrapTagsToRestore[targetTag] = -1f;
            }

            Vector3 floorImpactPos = new Vector3(chandelierPos.x, chandelierPos.y - 5.5f, chandelierPos.z);
            TrySpawnVfx(floorImpactPos, "vfx_RockDestroyed", "sfx_wood_destroyed");

            RoundStateMachine fsm = RoundStateMachine.Instance;
            string weaponLabel = string.IsNullOrWhiteSpace(button.Label) ? "Falling Chandelier" : button.Label;

            var victims = new List<ulong>();
            foreach (PlayerSessionState s in fsm.Sessions.Values)
            {
                if (!s.IsAlive) continue;

                float dx = s.LastX - chandelierPos.x;
                float dz = s.LastZ - chandelierPos.z;
                float horizDistSq = dx * dx + dz * dz;
                bool underChandelier = horizDistSq <= 4.5f * 4.5f &&
                                       s.LastY <= chandelierPos.y + 1.0f &&
                                       s.LastY >= chandelierPos.y - 8.0f;
                if (underChandelier)
                {
                    victims.Add(s.SteamId);
                }
            }

            for (int i = 0; i < victims.Count; i++)
            {
                fsm.ApplyServerHazardDamage(victims[i], 85f, activatorSteamId, weaponLabel);
            }
        }

        private static List<ZDO> CollectTaggedArenaZdos(string trapTag)
        {
            var matches = new List<ZDO>();
            if (string.IsNullOrWhiteSpace(trapTag)) return matches;

            SkyArenaManager.Instance.CollectTaggedArenaZdos(trapTag, matches);
            return matches;
        }

        private static void DestroyArenaZdosForTrap(List<ZDO> zdos)
        {
            if (zdos == null || zdos.Count == 0 || ZDOMan.instance == null || ZNet.instance == null) return;

            long sessionId = ZDOMan.GetSessionID();

            for (int i = 0; i < zdos.Count; i++)
            {
                ZDO zdo = zdos[i];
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

        private void RestoreAllDestroyedTrapPieces()
        {
            RoundStateMachine.Instance.ClearOpenTrapdoors();
            if (_destroyedTrapTagsToRestore.Count == 0) return;

            var tags = new List<string>(_destroyedTrapTagsToRestore.Keys);
            _destroyedTrapTagsToRestore.Clear();
            for (int i = 0; i < tags.Count; i++)
            {
                SkyArenaManager.Instance.RespawnPiecesByTrapTag(tags[i]);
            }
        }

        private static Vector3 ResolveTrapWorldPosition(string? targetTag, Vector3 fallback)
        {
            ArenaDefinition? arena = SkyArenaManager.Instance.ActiveArena;
            if (arena != null && !string.IsNullOrWhiteSpace(targetTag))
            {
                (float cx, float cy, float cz) = SkyArenaManager.Instance.GetArenaCenter();
                Vector3 sum = Vector3.zero;
                int count = 0;
                for (int i = 0; i < arena.Pieces.Count; i++)
                {
                    BlueprintPieceDef p = arena.Pieces[i];
                    if (string.Equals(p.AdditionalInfo, targetTag, StringComparison.OrdinalIgnoreCase))
                    {
                        sum += new Vector3(cx + p.PosX, cy + p.PosY, cz + p.PosZ);
                        count++;
                    }
                }

                if (count > 0)
                {
                    return sum / count;
                }
            }

            return fallback;
        }

        private static void TrySpawnVfx(Vector3 pos, params string[] prefabCandidates)
        {
            if (ZNetScene.instance == null) return;
            for (int i = 0; i < prefabCandidates.Length; i++)
            {
                GameObject fx = ZNetScene.instance.GetPrefab(prefabCandidates[i]);
                if (fx != null)
                {
                    UnityEngine.Object.Instantiate(fx, pos, Quaternion.identity);
                    return;
                }
            }
        }

        /// <summary>
        /// Server-side 3.5s containment-door scan: slams and locks "tester_gate" doors closed,
        /// illuminates scanning amber lights, then reveals the localized 3D verdict & unlocks gates.
        /// Note: TrapAndTesterController already resolves sabotage inversion before invoking this event.
        /// </summary>
        private void HandleServerTesterResult(string testerId, ulong subjectSteamId, TttRole subjectRole, bool isTraitor)
        {
            Vector3 testerPos = ResolveTesterWorldPosition(testerId);
            var lockedGates = LockTesterGatesNear(testerPos);

            _pendingTesterScans.Add(new PendingTesterScan
            {
                TesterId = testerId,
                IsTraitor = isTraitor,
                CompleteTime = Time.time + TesterContainmentSeconds,
                TesterPosition = testerPos,
                LockedGates = lockedGates
            });

            // Show amber scanning glow locally on server/listen-host during the 3.5s containment cycle
            SetTesterLanternColor(new Color(1.0f, 0.72f, 0.15f), testerId);
            _localTesterScanId = testerId ?? string.Empty;
            _localTesterScanEndsAt = Time.time + TesterContainmentSeconds;
            TttBloodOathAnimator.NotifyScanStartedAll(testerId);
        }

        private static List<ZDO> LockTesterGatesNear(Vector3 testerPos)
        {
            var gates = new List<ZDO>();
            if (ZDOMan.instance == null) return gates;

            long sessionId = ZDOMan.GetSessionID();
            var taggedGates = CollectTaggedArenaZdos("tester_gate");
            for (int i = 0; i < taggedGates.Count; i++)
            {
                ZDO zdo = taggedGates[i];
                if (Vector3.Distance(zdo.GetPosition(), testerPos) > 10.0f) continue;

                zdo.SetOwner(sessionId);
                zdo.Set("state", 0);
                LockedTesterGateZdos.Add((unchecked((uint)zdo.m_uid.UserID), zdo.m_uid.ID));
                gates.Add(zdo);

                if (ZNetScene.instance != null &&
                    ZNetScene.instance.m_instances.TryGetValue(zdo, out ZNetView view) &&
                    view != null)
                {
                    Door door = view.GetComponent<Door>();
                    if (door != null)
                    {
                        door.UpdateState();
                    }
                }
            }

            return gates;
        }

        private static void UnlockTesterGates(List<ZDO> gates)
        {
            if (gates == null) return;

            long sessionId = ZDOMan.instance != null ? ZDOMan.GetSessionID() : 0L;
            for (int i = 0; i < gates.Count; i++)
            {
                ZDO zdo = gates[i];
                if (zdo != null)
                {
                    if (sessionId != 0L && zdo.IsValid())
                    {
                        zdo.SetOwner(sessionId);
                    }

                    LockedTesterGateZdos.Remove((unchecked((uint)zdo.m_uid.UserID), zdo.m_uid.ID));
                }
            }
        }

        private void ClearPendingTesterScans()
        {
            for (int i = 0; i < _pendingTesterScans.Count; i++)
            {
                UnlockTesterGates(_pendingTesterScans[i].LockedGates);
            }

            _pendingTesterScans.Clear();
            LockedTesterGateZdos.Clear();
        }

        private void HandleClientTesterResultReceived(string testerId, bool isTraitor)
        {
            // Strictly localized 3D chamber lighting + localized 3D audio cue — NO map-wide Center HUD spoiler!
            _localTesterScanEndsAt = 0f;
            float cooldownSec = ResolveTesterCooldownSeconds(testerId);
            _localTesterCooldownEndsAt = Time.time + cooldownSec;
            _localTesterScanId = testerId ?? string.Empty;
            ApplyTesterVisual(_localTesterScanId, isTraitor);
            TttBloodOathAnimator.NotifyTesterResultAll(_localTesterScanId, isTraitor);
            PlayLocalizedTesterAudio(ResolveTesterWorldPosition(_localTesterScanId), isTraitor);
        }

        private static float ResolveTesterCooldownSeconds(string? testerId)
        {
            ArenaDefinition? arena = SkyArenaManager.Instance.ActiveArena;
            if (arena != null && arena.Testers.Count > 0)
            {
                for (int i = 0; i < arena.Testers.Count; i++)
                {
                    TesterEntityDef t = arena.Testers[i];
                    if (string.IsNullOrEmpty(testerId) || string.Equals(t.Id, testerId, StringComparison.OrdinalIgnoreCase))
                    {
                        return Math.Max(1.0f, t.CooldownSeconds);
                    }
                }

                return Math.Max(1.0f, arena.Testers[0].CooldownSeconds);
            }

            return 30.0f;
        }

        public static bool TryTriggerNearestTesterLocal()
        {
            FgdEntityRuntime? runtime = Instance;
            if (runtime == null || !IsClassicTttFamily(runtime._localActiveMode))
            {
                return false;
            }

            if (SilentDeathPatches.IsLocalPlayerSpectating || SilentDeathPatches.IsLocalDeathPending)
            {
                return false;
            }

            Player? local = Player.m_localPlayer;
            if (local == null || local.IsDead() || runtime._localIsDead || runtime._localPhase != RoundPhase.Active)
            {
                return false;
            }

            float now = Time.time;
            if (now - runtime._lastTesterInteractTime < 0.5f)
            {
                return false;
            }

            ArenaDefinition? arena = SkyArenaManager.Instance.ActiveArena;
            if (arena == null || arena.Testers.Count == 0)
            {
                return false;
            }

            (float cx, float cy, float cz) = SkyArenaManager.Instance.GetArenaCenter();
            Vector3 playerPos = local.transform.position;

            TesterEntityDef? bestTester = null;
            Vector3 bestTesterPos = Vector3.zero;
            float bestDist = float.MaxValue;

            for (int i = 0; i < arena.Testers.Count; i++)
            {
                TesterEntityDef tester = arena.Testers[i];
                Vector3 testerPos = new Vector3(cx + tester.X, cy + tester.Y, cz + tester.Z);
                float dist = Vector3.Distance(playerPos, testerPos);
                if (dist <= tester.Radius + 2.5f && dist < bestDist)
                {
                    bestDist = dist;
                    bestTester = tester;
                    bestTesterPos = testerPos;
                }
            }

            if (bestTester == null)
            {
                return false;
            }

            runtime._lastTesterInteractTime = now;
            UnicastRpcBus.SendActivateTester(bestTester.Id);

            // Provide immediate local 3.5s amber charging surge when ready and at least 1 Viking is in the ring.
            if (now >= runtime._localTesterScanEndsAt && now >= runtime._localTesterCooldownEndsAt)
            {
                int occupants = CountLivingOccupantsInRing(bestTesterPos, Math.Max(0.5f, bestTester.Radius));
                if (occupants > 0)
                {
                    runtime._localTesterScanId = bestTester.Id;
                    runtime._localTesterScanEndsAt = now + TesterContainmentSeconds;
                    TttBloodOathAnimator.NotifyScanStartedAll(bestTester.Id);
                }
            }

            return true;
        }

        internal static void GetTesterLiveStatusSummary(
            Vector3 referencePos,
            string? testerId,
            out string statusText,
            out int occupantsInRing)
        {
            Vector3 testerPos = referencePos;
            float scanRadius = 3.5f;

            ArenaDefinition? arena = SkyArenaManager.Instance.ActiveArena;
            if (arena != null && arena.Testers.Count > 0)
            {
                (float cx, float cy, float cz) = SkyArenaManager.Instance.GetArenaCenter();
                TesterEntityDef? matched = null;
                float bestSq = float.MaxValue;
                for (int i = 0; i < arena.Testers.Count; i++)
                {
                    TesterEntityDef t = arena.Testers[i];
                    if (!string.IsNullOrWhiteSpace(testerId) &&
                        string.Equals(t.Id, testerId, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = t;
                        break;
                    }

                    Vector3 tp = new Vector3(cx + t.X, cy + t.Y, cz + t.Z);
                    float dSq = (tp - referencePos).sqrMagnitude;
                    if (dSq < bestSq)
                    {
                        bestSq = dSq;
                        matched = t;
                    }
                }

                if (matched != null)
                {
                    testerPos = new Vector3(cx + matched.X, cy + matched.Y, cz + matched.Z);
                    scanRadius = Math.Max(0.5f, matched.Radius);
                }
            }

            occupantsInRing = CountLivingOccupantsInRing(testerPos, scanRadius);

            FgdEntityRuntime? runtime = Instance;
            float now = Time.time;
            bool isScanning = runtime != null && now < runtime._localTesterScanEndsAt;
            float cooldownRem = runtime != null ? Mathf.Max(0f, runtime._localTesterCooldownEndsAt - now) : 0f;
            statusText = FormatTesterStatusLabel(isScanning, cooldownRem);
        }

        internal static string FormatTesterStatusLabel(bool isScanning, float cooldownRemainingSeconds) =>
            TttInteractableTextFormatter.FormatTesterStatusRichLabel(isScanning, cooldownRemainingSeconds);

        internal static string FormatTesterProximityPrompt(
            bool useBloodOathVenueName,
            bool isScanning,
            float cooldownRemainingSeconds,
            int occupantsInRing) =>
            TttInteractableTextFormatter.FormatTesterProximityPrompt(
                useBloodOathVenueName,
                isScanning,
                cooldownRemainingSeconds,
                occupantsInRing);

        private static int CountLivingOccupantsInRing(Vector3 center, float radius)
        {
            int count = 0;
            float radiusSq = radius * radius;

            List<Player>? players = Player.GetAllPlayers();
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    Player? p = players[i];
                    if (p == null || p.IsDead())
                    {
                        continue;
                    }

                    Vector3 delta = p.transform.position - center;
                    if (Mathf.Abs(delta.y) <= 3.0f && (delta.x * delta.x + delta.z * delta.z) <= radiusSq)
                    {
                        count++;
                    }
                }
            }

            List<TttBotAvatar> bots = TttBotAvatar.ActiveAvatars;
            for (int i = 0; i < bots.Count; i++)
            {
                TttBotAvatar? bot = bots[i];
                if (bot == null || !bot.gameObject.activeInHierarchy)
                {
                    continue;
                }

                Vector3 delta = bot.transform.position - center;
                if (Mathf.Abs(delta.y) <= 3.0f && (delta.x * delta.x + delta.z * delta.z) <= radiusSq)
                {
                    count++;
                }
            }

            return count;
        }

        private void ApplyTesterVisual(string testerId, bool isTraitor)
        {
            _activeTesterVisualId = testerId;
            _testerVisualResetTime = Time.time + 8.0f;
            Color lanternColor = isTraitor ? new Color(1.0f, 0.12f, 0.12f) : new Color(0.15f, 1.0f, 0.35f);
            SetTesterLanternColor(lanternColor, testerId);
        }

        private void ResetTesterLanternVisual()
        {
            _activeTesterVisualId = string.Empty;
            _testerVisualResetTime = 0f;
            SetTesterLanternColor(new Color(0.75f, 0.85f, 1.0f), string.Empty);
        }

        private void RebuildTesterLanternCache()
        {
            _cachedTesterLightsByTag.Clear();
            if (ZNetScene.instance == null) return;

            ArenaDefinition? arena = SkyArenaManager.Instance.ActiveArena;
            if (arena != null && arena.Testers.Count > 0)
            {
                for (int i = 0; i < arena.Testers.Count; i++)
                {
                    string id = arena.Testers[i].Id;
                    if (!string.IsNullOrEmpty(id))
                    {
                        PopulateTesterLanternCacheEntry(id);
                    }
                }
            }
            else
            {
                PopulateTesterLanternCacheEntry(string.Empty);
            }
        }

        private CachedTesterLanternVisuals PopulateTesterLanternCacheEntry(string testerId)
        {
            string cacheKey = string.IsNullOrEmpty(testerId) ? "__default__" : testerId;
            var entry = new CachedTesterLanternVisuals();
            _cachedTesterLightsByTag[cacheKey] = entry;

            if (ZNetScene.instance == null)
            {
                return entry;
            }

            Vector3 searchCenter = ResolveTesterWorldPosition(testerId);
            int wallLanternHash = "piece_dvergr_wall_lantern".GetStableHashCode();
            int poleLanternHash = "piece_dvergr_pole".GetStableHashCode();
            int wallTorchHash = "piece_walltorch".GetStableHashCode();
            int brazierCeilingHash = "piece_brazierceiling01".GetStableHashCode();

            foreach (var kvp in ZNetScene.instance.m_instances)
            {
                ZDO zdo = kvp.Key;
                ZNetView view = kvp.Value;
                if (zdo == null || view == null || !zdo.IsValid()) continue;

                string trapTag = zdo.GetString(TttZdoKeys.ArenaTrapTag, string.Empty);
                bool isTaggedTesterLantern = string.Equals(trapTag, "tester_lantern", StringComparison.OrdinalIgnoreCase);

                if (!isTaggedTesterLantern)
                {
                    int prefab = zdo.GetPrefab();
                    if (prefab != wallLanternHash &&
                        prefab != poleLanternHash &&
                        prefab != wallTorchHash &&
                        prefab != brazierCeilingHash)
                    {
                        continue;
                    }
                }

                if (Vector3.Distance(view.transform.position, searchCenter) > 8.5f) continue;

                Light[] lights = view.GetComponentsInChildren<Light>(true);
                for (int i = 0; i < lights.Length; i++)
                {
                    if (lights[i] != null)
                    {
                        entry.Lights.Add(lights[i]);
                    }
                }

                ParticleSystem[] particles = view.GetComponentsInChildren<ParticleSystem>(true);
                for (int i = 0; i < particles.Length; i++)
                {
                    if (particles[i] != null)
                    {
                        entry.Particles.Add(particles[i]);
                    }
                }
            }

            return entry;
        }

        private static bool HasLiveLanternVisuals(CachedTesterLanternVisuals? entry)
        {
            if (entry == null) return false;
            for (int i = 0; i < entry.Lights.Count; i++)
            {
                if (entry.Lights[i] != null) return true;
            }

            for (int i = 0; i < entry.Particles.Count; i++)
            {
                if (entry.Particles[i] != null) return true;
            }

            return false;
        }

        private static void ApplyColorToCachedLanternVisuals(CachedTesterLanternVisuals entry, Color color)
        {
            for (int i = entry.Lights.Count - 1; i >= 0; i--)
            {
                Light light = entry.Lights[i];
                if (light == null)
                {
                    entry.Lights.RemoveAt(i);
                    continue;
                }

                light.color = color;
                light.intensity = 3.2f;
                light.range = 10.0f;
            }

            for (int i = entry.Particles.Count - 1; i >= 0; i--)
            {
                ParticleSystem ps = entry.Particles[i];
                if (ps == null)
                {
                    entry.Particles.RemoveAt(i);
                    continue;
                }

                var main = ps.main;
                main.startColor = color;
            }
        }

        private void SetTesterLanternColor(Color color, string testerId)
        {
            if (ZNetScene.instance == null) return;

            if (string.IsNullOrEmpty(testerId) && _cachedTesterLightsByTag.Count > 0)
            {
                bool appliedAny = false;
                foreach (var kvp in _cachedTesterLightsByTag)
                {
                    if (HasLiveLanternVisuals(kvp.Value))
                    {
                        ApplyColorToCachedLanternVisuals(kvp.Value, color);
                        appliedAny = true;
                    }
                }

                if (appliedAny)
                {
                    return;
                }
            }

            string cacheKey = string.IsNullOrEmpty(testerId) ? "__default__" : testerId;
            if (!_cachedTesterLightsByTag.TryGetValue(cacheKey, out CachedTesterLanternVisuals? cached) ||
                !HasLiveLanternVisuals(cached))
            {
                cached = PopulateTesterLanternCacheEntry(testerId);
            }

            ApplyColorToCachedLanternVisuals(cached, color);
        }

        private void PlayLocalizedTesterAudio(Vector3 worldPos, bool isTraitor)
        {
            EnsureTesterAudioClips();
            AudioClip? clip = isTraitor ? _traitorAlarmClip : _innocentChimeClip;
            if (clip == null) return;

            var audioGo = new GameObject("TTT_TesterAudioCue");
            audioGo.transform.position = worldPos;
            var src = audioGo.AddComponent<AudioSource>();
            src.clip = clip;
            src.spatialBlend = 1.0f;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = 2.0f;
            src.maxDistance = 22.0f;
            src.volume = 0.85f;
            src.Play();
            Destroy(audioGo, clip.length + 0.25f);
        }

        private void EnsureTesterAudioClips()
        {
            if (_innocentChimeClip == null)
            {
                _innocentChimeClip = BuildProceduralToneClip("TTT_TesterInnocent", 523.25f, 659.25f, 0.55f);
            }

            if (_traitorAlarmClip == null)
            {
                _traitorAlarmClip = BuildProceduralToneClip("TTT_TesterTraitor", 220.0f, 155.56f, 0.75f);
            }
        }

        private static AudioClip BuildProceduralToneClip(string clipName, float freqA, float freqB, float durationSec)
        {
            const int sampleRate = 22050;
            int samples = Math.Max(1, (int)(sampleRate * durationSec));
            var data = new float[samples];
            float half = samples * 0.5f;

            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sampleRate;
                float freq = i < half ? freqA : freqB;
                float env = 1.0f - (i / (float)samples);
                data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * 0.35f * env;
            }

            AudioClip clip = AudioClip.Create(clipName, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static Vector3 ResolveTesterWorldPosition(string testerId)
        {
            (float cx, float cy, float cz) = SkyArenaManager.Instance.GetArenaCenter();
            ArenaDefinition? arena = SkyArenaManager.Instance.ActiveArena;
            if (arena != null && arena.Testers.Count > 0)
            {
                for (int i = 0; i < arena.Testers.Count; i++)
                {
                    TesterEntityDef t = arena.Testers[i];
                    if (string.IsNullOrEmpty(testerId) || string.Equals(t.Id, testerId, StringComparison.OrdinalIgnoreCase))
                    {
                        return new Vector3(cx + t.X, cy + t.Y, cz + t.Z);
                    }
                }

                TesterEntityDef first = arena.Testers[0];
                return new Vector3(cx + first.X, cy + first.Y, cz + first.Z);
            }

            return new Vector3(cx, cy - 3.5f, cz - 1.5f);
        }

        private void HandleClientArenaSyncReceived(ArenaSyncPacket pkt)
        {
            if (pkt == null) return;
            _localActiveMode = pkt.ActiveMode;
            if (!IsClassicTttFamily(_localActiveMode))
            {
                _clientTraitorButtons.Clear();
            }
            _cachedTesterLightsByTag.Clear();
            _cachedTraitorButtonLabels.Clear();
            SkyArenaManager.Instance.HandleClientArenaSync(pkt);
            RebuildTesterLanternCache();
            ResetTesterLanternVisual();
        }

        private void HandleClientTraitorButtonsReceived(IReadOnlyList<TraitorButtonClientView> buttons)
        {
            _clientTraitorButtons.Clear();
            _cachedTraitorButtonLabels.Clear();
            if (buttons == null || !IsClassicTttFamily(_localActiveMode)) return;
            for (int i = 0; i < buttons.Count; i++)
            {
                if (buttons[i] != null)
                {
                    _clientTraitorButtons.Add(buttons[i]);
                }
            }
        }

        private void HandleClientRoleAssigned(RoleAssignmentPacket packet)
        {
            if (packet == null) return;
            _localRole = packet.Role;
            if (_localRole != TttRole.Traitor)
            {
                _clientTraitorButtons.Clear();
            }
        }

        private void HandleClientRoundStateReceived(RoundStatePacket packet)
        {
            if (packet == null) return;
            _localPhase = packet.Phase;
            _localActiveMode = packet.ActiveMode;
            _localIsDead = packet.LocalIsDead;
            if (packet.Phase == RoundPhase.Wait || packet.Phase == RoundPhase.Prep)
            {
                _localTesterScanEndsAt = 0f;
                _localTesterCooldownEndsAt = 0f;
                _localTesterScanId = string.Empty;
            }

            if (_localPhase != RoundPhase.Active || _localIsDead || !IsClassicTttFamily(_localActiveMode))
            {
                _clientTraitorButtons.Clear();
            }
        }

        private void Update()
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest) return;

            float now = Time.time;

            if (_clientTraitorButtons.Count > 0)
            {
                float dt = Time.deltaTime;
                for (int i = 0; i < _clientTraitorButtons.Count; i++)
                {
                    TraitorButtonClientView b = _clientTraitorButtons[i];
                    if (b.CooldownRemaining > 0f)
                    {
                        b.CooldownRemaining = Mathf.Max(0f, b.CooldownRemaining - dt);
                        if (b.CooldownRemaining <= 0.05f)
                        {
                            b.CooldownRemaining = 0f;
                            b.Usable = true;
                        }
                    }
                }
            }

            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
                TickScheduledTrapRestores(now);
                TickActiveHazards(now);
                TickPendingTesterScans(now);
                TickMurderShards(now);
            }

            if (_testerVisualResetTime > 0f && now >= _testerVisualResetTime)
            {
                ResetTesterLanternVisual();
            }

            TickClientInteractions(now);
        }

        private void TickMurderShards(float now)
        {
            if (_activeMurderShards.Count == 0) return;

            RoundStateMachine fsm = RoundStateMachine.Instance;
            if (fsm.ActiveGameMode != TttGameMode.Murder)
            {
                _activeMurderShards.Clear();
                return;
            }

            if (fsm.CurrentPhase == RoundPhase.Wait || fsm.CurrentPhase == RoundPhase.Post)
            {
                _activeMurderShards.Clear();
                return;
            }

            if (fsm.CurrentPhase != RoundPhase.Active || now < _nextMurderShardPollTime)
            {
                return;
            }

            _nextMurderShardPollTime = now + MurderShardPollIntervalSeconds;

            ZDOMan? zdoMan = ZDOMan.instance;
            float proxHorizSq = MurderShardProximityRadiusMeters * MurderShardProximityRadiusMeters;
            float attribDistSq = MurderShardDisappearAttributionRadiusMeters * MurderShardDisappearAttributionRadiusMeters;
            bool destroyedAny = false;

            for (int i = _activeMurderShards.Count - 1; i >= 0; i--)
            {
                TrackedMurderShard shard = _activeMurderShards[i];
                ZDO? zdo = zdoMan != null && !zdoMan.m_deadZDOs.ContainsKey(shard.ZdoId)
                    ? zdoMan.GetZDO(shard.ZdoId)
                    : null;
                bool zdoAlive = zdo != null && zdo.IsValid();

                if (!zdoAlive)
                {
                    ulong collector = FindClosestMurderShardCollector(fsm, shard.Position, attribDistSq, maxVerticalDelta: 6.5f);
                    if (collector != 0UL)
                    {
                        fsm.TryCollectMurderShard(collector);
                    }

                    _activeMurderShards.RemoveAt(i);
                    continue;
                }

                ulong nearbyCollector = FindClosestMurderShardCollector(fsm, shard.Position, proxHorizSq, MurderShardProximityMaxVerticalMeters);
                if (nearbyCollector != 0UL && fsm.TryCollectMurderShard(nearbyCollector))
                {
                    DestroyTrackedShardZdo(zdo!);
                    destroyedAny = true;
                    _activeMurderShards.RemoveAt(i);
                }
            }

            if (destroyedAny && zdoMan != null)
            {
                zdoMan.SendDestroyed();
            }
        }

        private static ulong FindClosestMurderShardCollector(
            RoundStateMachine fsm,
            Vector3 shardPos,
            float maxHorizDistSq,
            float maxVerticalDelta)
        {
            ulong bestSteamId = 0UL;
            float bestDistSq = maxHorizDistSq;

            foreach (PlayerSessionState s in fsm.Sessions.Values)
            {
                if (!s.IsAlive || s.Role == TttRole.Traitor || s.Role == TttRole.None)
                {
                    continue;
                }

                float dy = Math.Abs(s.LastY - shardPos.y);
                if (dy > maxVerticalDelta)
                {
                    continue;
                }

                float dx = s.LastX - shardPos.x;
                float dz = s.LastZ - shardPos.z;
                float dSq = dx * dx + dz * dz;
                if (dSq <= bestDistSq)
                {
                    bestDistSq = dSq;
                    bestSteamId = s.SteamId;
                }
            }

            return bestSteamId;
        }

        private static void DestroyTrackedShardZdo(ZDO zdo)
        {
            if (zdo == null || !zdo.IsValid() || ZDOMan.instance == null) return;

            zdo.SetOwner(ZDOMan.GetSessionID());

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

        private void TickScheduledTrapRestores(float now)
        {
            if (_destroyedTrapTagsToRestore.Count == 0) return;

            List<string>? readyToRestore = null;
            foreach (var kvp in _destroyedTrapTagsToRestore)
            {
                if (kvp.Value > 0f && now >= kvp.Value)
                {
                    readyToRestore ??= new List<string>();
                    readyToRestore.Add(kvp.Key);
                }
            }

            if (readyToRestore == null) return;

            for (int i = 0; i < readyToRestore.Count; i++)
            {
                string tag = readyToRestore[i];
                _destroyedTrapTagsToRestore.Remove(tag);
                RoundStateMachine.Instance.CloseOpenTrapdoor(tag);
                SkyArenaManager.Instance.RespawnPiecesByTrapTag(tag);
            }
        }

        private void TickActiveHazards(float now)
        {
            if (_activeHazards.Count == 0) return;

            RoundStateMachine fsm = RoundStateMachine.Instance;
            if (fsm.CurrentPhase != RoundPhase.Active)
            {
                _activeHazards.Clear();
                return;
            }

            for (int i = _activeHazards.Count - 1; i >= 0; i--)
            {
                ActiveHazardZone zone = _activeHazards[i];
                if (now >= zone.EndTime)
                {
                    _activeHazards.RemoveAt(i);
                    continue;
                }

                if (now < zone.NextTickTime) continue;
                zone.NextTickTime = now + zone.TickInterval;

                float radiusSq = zone.Radius * zone.Radius;
                var victims = new List<ulong>();
                foreach (PlayerSessionState s in fsm.Sessions.Values)
                {
                    if (!s.IsAlive) continue;
                    float dx = s.LastX - zone.Center.x;
                    float dy = s.LastY - zone.Center.y;
                    float dz = s.LastZ - zone.Center.z;
                    if (dx * dx + dy * dy + dz * dz <= radiusSq)
                    {
                        victims.Add(s.SteamId);
                    }
                }

                for (int v = 0; v < victims.Count; v++)
                {
                    fsm.ApplyServerHazardDamage(victims[v], zone.DamagePerTick, zone.ActivatorSteamId, zone.Label);
                }
            }
        }

        private void TickPendingTesterScans(float now)
        {
            if (_pendingTesterScans.Count == 0) return;

            if (RoundStateMachine.Instance.CurrentPhase != RoundPhase.Active)
            {
                ClearPendingTesterScans();
                return;
            }

            long sessionId = ZDOMan.GetSessionID();
            for (int i = _pendingTesterScans.Count - 1; i >= 0; i--)
            {
                PendingTesterScan scan = _pendingTesterScans[i];
                if (now < scan.CompleteTime)
                {
                    // Keep containment gates firmly sealed during the 3.5s scan window.
                    for (int g = 0; g < scan.LockedGates.Count; g++)
                    {
                        ZDO gateZdo = scan.LockedGates[g];
                        if (gateZdo != null && gateZdo.IsValid() && gateZdo.GetInt("state", 0) != 0)
                        {
                            gateZdo.SetOwner(sessionId);
                            gateZdo.Set("state", 0);
                        }
                    }
                    continue;
                }

                UnlockTesterGates(scan.LockedGates);
                _pendingTesterScans.RemoveAt(i);

                UnicastRpcBus.SendTesterResultAll(scan.TesterId, scan.IsTraitor);
                ApplyTesterVisual(scan.TesterId, scan.IsTraitor);
            }
        }

        private static bool IsUiBlocking()
        {
            if (Chat.instance != null && Chat.instance.HasFocus()) return true;
            if (Console.IsVisible() || Menu.IsVisible() || TextInput.IsVisible() || InventoryGui.IsVisible()) return true;
            if (BuyMenuModal.IsOpen ||
                CorpseInspectModal.IsOpen ||
                ShopTransactionService.TttArsenalRuntime.IsDefuseModalOpen ||
                ScoreboardModal.IsPostSummaryInteractive)
            {
                return true;
            }

            return false;
        }

        private void TickClientInteractions(float now)
        {
            if (!IsClassicTttFamily(_localActiveMode)) return;
            if (SilentDeathPatches.IsLocalPlayerSpectating || SilentDeathPatches.IsLocalDeathPending)
            {
                return;
            }

            Player local = Player.m_localPlayer;
            if (local == null || local.IsDead() || _localIsDead || _localPhase != RoundPhase.Active) return;
            if (IsUiBlocking()) return;

            if (!Input.GetKeyDown(KeyCode.E)) return;

            // 1) Traitor Button activation (Traitor-only, zero-ZDO client list)
            if (_localRole == TttRole.Traitor && _clientTraitorButtons.Count > 0 && now - _lastButtonInteractTime >= 0.4f)
            {
                TraitorButtonClientView? bestBtn = null;
                float bestDist = float.MaxValue;
                Vector3 playerPos = local.transform.position;

                for (int i = 0; i < _clientTraitorButtons.Count; i++)
                {
                    TraitorButtonClientView btn = _clientTraitorButtons[i];
                    if (!btn.Usable || btn.CooldownRemaining > 0.05f) continue;

                    float dist = Vector3.Distance(playerPos, new Vector3(btn.PosX, btn.PosY, btn.PosZ));
                    if (dist <= 4.5f && dist < bestDist)
                    {
                        bestDist = dist;
                        bestBtn = btn;
                    }
                }

                if (bestBtn != null)
                {
                    _lastButtonInteractTime = now;
                    UnicastRpcBus.SendActivateTraitorButton(bestBtn.ButtonId);
                    TttHudOverlay.NotifyToast($"Activated: {bestBtn.Label}", 3.0f);
                    return;
                }
            }

            // 2) Traitor Tester activation (available to any living player standing at tester chamber)
            TryTriggerNearestTesterLocal();
        }

        private void OnGUI()
        {
            if (GUIManager.IsHeadless() || !TttSessionGate.IsActiveOrHeadlessTest) return;
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (!IsClassicTttFamily(_localActiveMode)) return;
            if (SilentDeathPatches.IsLocalPlayerSpectating || SilentDeathPatches.IsLocalDeathPending) return;
            if (_localPhase != RoundPhase.Active || _localIsDead) return;

            Player local = Player.m_localPlayer;
            if (local == null || local.IsDead()) return;
            if (IsUiBlocking()) return;

            Camera cam = Utils.GetMainCamera();
            if (cam == null) return;

            EnsureGuiStyles();

            Matrix4x4 prevMatrix = TttUiScale.BeginGuiScale(out float virtualWidth, out float virtualHeight, out float scale);
            try
            {
                Vector3 playerPos = local.transform.position;

                // 1) Traitor-only trap button indicators
                if (_localRole == TttRole.Traitor && _clientTraitorButtons.Count > 0)
                {
                    for (int i = 0; i < _clientTraitorButtons.Count; i++)
                    {
                        TraitorButtonClientView btn = _clientTraitorButtons[i];
                        Vector3 worldPos = new Vector3(btn.PosX, btn.PosY, btn.PosZ);
                        Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
                        if (screenPos.z <= 0.1f) continue;

                        float guiX = screenPos.x / scale;
                        float guiY = (Screen.height - screenPos.y) / scale;
                        float dist = Vector3.Distance(playerPos, worldPos);
                        bool inRange = dist <= 4.5f;

                        Color prevColor = GUI.color;
                        if (!btn.Usable || btn.CooldownRemaining > 0.05f)
                        {
                            GUI.color = new Color(0.7f, 0.45f, 0.25f, 0.85f);
                        }
                        else if (inRange)
                        {
                            GUI.color = new Color(1.0f, 0.25f, 0.25f, 1.0f);
                        }
                        else
                        {
                            GUI.color = new Color(1.0f, 0.55f, 0.2f, 0.9f);
                        }

                        GUI.Label(new Rect(guiX - 16f, guiY - 16f, 32f, 32f), "\u25C6", _diamondStyle);

                        string text = GetCachedTraitorButtonLabel(btn, inRange, dist);

                        GUI.Label(new Rect(guiX - 110f, guiY + 12f, 220f, 24f), text, _labelStyle);
                        GUI.color = prevColor;
                    }
                }

                // 1b) Traitor-only 3D diamond markers on grounded TttSabotageFixture props (BrazierWinch, MeadCauldron)
                if (_localRole == TttRole.Traitor)
                {
                    IReadOnlyList<TttSabotageFixture> fixtures = TttSabotageFixture.GetActiveFixtures();
                    for (int i = 0; i < fixtures.Count; i++)
                    {
                        TttSabotageFixture? fixture = fixtures[i];
                        if (fixture == null || !fixture.gameObject.activeInHierarchy) continue;

                        Vector3 worldPos = fixture.transform.position + Vector3.up * (fixture.Kind == SabotageFixtureKind.BrazierWinch ? 1.75f : 1.05f);
                        Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
                        if (screenPos.z <= 0.1f) continue;

                        float guiX = screenPos.x / scale;
                        float guiY = (Screen.height - screenPos.y) / scale;
                        float dist = Vector3.Distance(playerPos, fixture.transform.position);
                        bool inRange = dist <= TttSabotageFixture.TraitorProximityHighlightRadiusMeters;

                        Color prevColor = GUI.color;
                        bool onCooldown = fixture.Kind == SabotageFixtureKind.BrazierWinch &&
                                          (fixture.IsBlackoutActive || fixture.IsOnWinchCooldown);
                        bool alreadyPoisoned = fixture.Kind == SabotageFixtureKind.MeadCauldron && fixture.IsPoisoned;

                        if (onCooldown)
                        {
                            GUI.color = new Color(0.72f, 0.48f, 0.25f, 0.85f);
                        }
                        else if (alreadyPoisoned)
                        {
                            GUI.color = new Color(0.32f, 0.96f, 0.42f, 0.95f);
                        }
                        else if (inRange)
                        {
                            GUI.color = new Color(1.0f, 0.22f, 0.22f, 1.0f);
                        }
                        else
                        {
                            GUI.color = new Color(1.0f, 0.48f, 0.20f, 0.92f);
                        }

                        GUI.Label(new Rect(guiX - 16f, guiY - 16f, 32f, 32f), "\u25C6", _diamondStyle);

                        string label;
                        if (fixture.Kind == SabotageFixtureKind.BrazierWinch)
                        {
                            if (fixture.IsBlackoutActive)
                            {
                                label = $"Brazier Blackout ({Mathf.Max(1, Mathf.CeilToInt(fixture.BlackoutRemainingSeconds))}s)";
                            }
                            else if (fixture.IsOnWinchCooldown)
                            {
                                label = $"Brazier Winch ({Mathf.Max(1, Mathf.CeilToInt(fixture.WinchCooldownRemainingSeconds))}s)";
                            }
                            else
                            {
                                label = inRange
                                    ? "[E] Sabotage Brazier Winch"
                                    : $"Brazier Winch [{Mathf.RoundToInt(dist)}m]";
                            }
                        }
                        else
                        {
                            if (alreadyPoisoned)
                            {
                                label = "Mead Cauldron [POISONED]";
                            }
                            else
                            {
                                label = inRange
                                    ? "[Shift+E] Poison Mead Cauldron"
                                    : $"Mead Cauldron [{Mathf.RoundToInt(dist)}m]";
                            }
                        }

                        GUI.Label(new Rect(guiX - 125f, guiY + 12f, 250f, 24f), label, _labelStyle);
                        GUI.color = prevColor;
                    }
                }

                // 2) Living-player proximity prompt for active arena Blood-Oath Runestone / Dvergr Tester
                ArenaDefinition? arena = SkyArenaManager.Instance.ActiveArena;
                if (arena != null && arena.Testers.Count > 0)
                {
                    (float cx, float cy, float cz) = SkyArenaManager.Instance.GetArenaCenter();
                    bool useBloodOathName = SkyArenaManager.Instance.IsOpenWorldActive ||
                                            SkyArenaManager.Instance.PrimaryBloodOathShrinePos.HasValue ||
                                            cy < 5000f;
                    float now = Time.time;
                    bool isScanning = now < _localTesterScanEndsAt;
                    float cooldownRem = Mathf.Max(0f, _localTesterCooldownEndsAt - now);

                    for (int i = 0; i < arena.Testers.Count; i++)
                    {
                        TesterEntityDef tester = arena.Testers[i];
                        Vector3 testerPos = new Vector3(cx + tester.X, cy + tester.Y, cz + tester.Z);
                        if (Vector3.Distance(playerPos, testerPos) <= 4.5f)
                        {
                            int occupants = CountLivingOccupantsInRing(testerPos, Math.Max(0.5f, tester.Radius));
                            string promptText = FormatTesterProximityPrompt(
                                useBloodOathName,
                                isScanning,
                                cooldownRem,
                                occupants);

                            Rect promptRect = new Rect(virtualWidth * 0.5f - 310f, virtualHeight * 0.62f, 620f, 34f);
                            Color prev = GUI.color;
                            GUI.color = new Color(0f, 0f, 0f, 0.78f);
                            GUI.Label(new Rect(promptRect.x + 1f, promptRect.y + 1f, promptRect.width, promptRect.height),
                                promptText, _testerPromptStyle);
                            GUI.color = isScanning
                                ? new Color(1.0f, 0.85f, 0.35f, 1.0f)
                                : new Color(0.82f, 0.96f, 1.0f, 1.0f);
                            GUI.Label(promptRect, promptText, _testerPromptStyle);
                            GUI.color = prev;
                            break;
                        }
                    }
                }
            }
            finally
            {
                TttUiScale.EndGuiScale(prevMatrix);
            }
        }

        private string GetCachedTraitorButtonLabel(TraitorButtonClientView btn, bool inRange, float dist)
        {
            int roundedCooldownSec = btn.CooldownRemaining > 0.05f ? Mathf.CeilToInt(btn.CooldownRemaining) : 0;
            int roundedMeters = roundedCooldownSec > 0 ? -2 : (inRange ? -1 : Mathf.Max(5, Mathf.RoundToInt(dist)));
            var key = (btn.ButtonId, btn.Usable, roundedMeters, roundedCooldownSec);

            if (_cachedTraitorButtonLabels.TryGetValue(key, out string cached))
            {
                return cached;
            }

            if (_cachedTraitorButtonLabels.Count >= 256)
            {
                _cachedTraitorButtonLabels.Clear();
            }

            string built = roundedCooldownSec > 0
                ? $"{btn.Label} ({roundedCooldownSec}s)"
                : (inRange ? $"[E] {btn.Label}" : $"{btn.Label} [{roundedMeters}m]");
            _cachedTraitorButtonLabels[key] = built;
            return built;
        }

        private void EnsureGuiStyles()
        {
            if (_diamondStyle == null)
            {
                _diamondStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 20,
                    fontStyle = FontStyle.Bold
                };
            }

            if (_labelStyle == null)
            {
                _labelStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.UpperCenter,
                    fontSize = 12,
                    fontStyle = FontStyle.Bold
                };
            }

            if (_testerPromptStyle == null)
            {
                _testerPromptStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 15,
                    fontStyle = FontStyle.Bold
                };
            }
        }
    }
}
