using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using ValheimTTT.Arena;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;

namespace ValheimTTT.Server
{
    /// <summary>
    /// Pure-C# arena waypoint navigation graph connecting arena nodes (spawns, weapon pads,
    /// testers, teleporters) where horizontal distance &lt;= 22m and |dy| &lt;= 4.5m, with
    /// nearest-neighbor fallback edges for isolated nodes so bots navigate connected paths
    /// instead of crossing walls or DrakkarSkyFleet void gaps.
    /// </summary>
    public sealed class BotWaypointGraph
    {
        public const float MaxEdgeHorizontalDistanceMeters = 22.0f;
        public const float MaxEdgeVerticalDeltaMeters = 4.5f;
        private const float DuplicateNodeMergeRadiusMeters = 0.5f;

        private readonly List<(float X, float Y, float Z)> _nodes = new List<(float, float, float)>();
        private readonly List<List<int>> _adjacency = new List<List<int>>();
        private float[] _dist = Array.Empty<float>();
        private int[] _prev = Array.Empty<int>();
        private bool[] _visited = Array.Empty<bool>();
        private readonly List<int> _pathScratch = new List<int>(16);

        public int NodeCount => _nodes.Count;

        public void Build(IReadOnlyList<(float x, float y, float z)>? rawNodes)
        {
            _nodes.Clear();
            _adjacency.Clear();

            if (rawNodes == null || rawNodes.Count == 0)
            {
                return;
            }

            const float mergeSq = DuplicateNodeMergeRadiusMeters * DuplicateNodeMergeRadiusMeters;
            for (int i = 0; i < rawNodes.Count; i++)
            {
                (float x, float y, float z) = rawNodes[i];
                if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z) ||
                    float.IsInfinity(x) || float.IsInfinity(y) || float.IsInfinity(z))
                {
                    continue;
                }

                bool duplicate = false;
                for (int j = 0; j < _nodes.Count; j++)
                {
                    float dx = _nodes[j].X - x;
                    float dy = _nodes[j].Y - y;
                    float dz = _nodes[j].Z - z;
                    if (dx * dx + dy * dy + dz * dz <= mergeSq)
                    {
                        duplicate = true;
                        break;
                    }
                }

                if (!duplicate)
                {
                    _nodes.Add((x, y, z));
                    _adjacency.Add(new List<int>(6));
                }
            }

            const float maxHorizSq = MaxEdgeHorizontalDistanceMeters * MaxEdgeHorizontalDistanceMeters;
            int count = _nodes.Count;
            for (int i = 0; i < count; i++)
            {
                for (int j = i + 1; j < count; j++)
                {
                    float dx = _nodes[i].X - _nodes[j].X;
                    float dy = Math.Abs(_nodes[i].Y - _nodes[j].Y);
                    float dz = _nodes[i].Z - _nodes[j].Z;
                    if ((dx * dx + dz * dz) <= maxHorizSq && dy <= MaxEdgeVerticalDeltaMeters)
                    {
                        _adjacency[i].Add(j);
                        _adjacency[j].Add(i);
                    }
                }
            }

            // Fallback nearest-neighbor edge for any isolated node so graphs remain traversable.
            if (count > 1)
            {
                for (int i = 0; i < count; i++)
                {
                    if (_adjacency[i].Count > 0)
                    {
                        continue;
                    }

                    int bestNeighbor = -1;
                    float bestDistSq = float.MaxValue;
                    for (int j = 0; j < count; j++)
                    {
                        if (j == i)
                        {
                            continue;
                        }

                        float dx = _nodes[i].X - _nodes[j].X;
                        float dy = _nodes[i].Y - _nodes[j].Y;
                        float dz = _nodes[i].Z - _nodes[j].Z;
                        float dSq = dx * dx + dy * dy + dz * dz;
                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            bestNeighbor = j;
                        }
                    }

                    if (bestNeighbor >= 0)
                    {
                        _adjacency[i].Add(bestNeighbor);
                        if (!_adjacency[bestNeighbor].Contains(i))
                        {
                            _adjacency[bestNeighbor].Add(i);
                        }
                    }
                }
            }
        }

        public (float X, float Y, float Z) GetNode(int index) => _nodes[index];

        public IReadOnlyList<int> GetNeighbors(int index)
        {
            if (index < 0 || index >= _adjacency.Count)
            {
                return Array.Empty<int>();
            }

            return _adjacency[index];
        }

        public int FindNearestNode(float x, float y, float z)
        {
            if (_nodes.Count == 0)
            {
                return -1;
            }

            int best = 0;
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < _nodes.Count; i++)
            {
                float dx = _nodes[i].X - x;
                float dy = _nodes[i].Y - y;
                float dz = _nodes[i].Z - z;
                float dSq = dx * dx + dy * dy + dz * dz;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = i;
                }
            }

            return best;
        }

        public List<int> FindPath(int startIndex, int goalIndex)
        {
            _pathScratch.Clear();
            int n = _nodes.Count;
            if (n == 0 || startIndex < 0 || startIndex >= n || goalIndex < 0 || goalIndex >= n)
            {
                return _pathScratch;
            }

            if (startIndex == goalIndex)
            {
                _pathScratch.Add(goalIndex);
                return _pathScratch;
            }

            if (_dist.Length < n)
            {
                _dist = new float[n];
                _prev = new int[n];
                _visited = new bool[n];
            }

            for (int i = 0; i < n; i++)
            {
                _dist[i] = float.MaxValue;
                _prev[i] = -1;
                _visited[i] = false;
            }

            _dist[startIndex] = 0f;

            for (int iter = 0; iter < n; iter++)
            {
                int u = -1;
                float bestD = float.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    if (!_visited[i] && _dist[i] < bestD)
                    {
                        bestD = _dist[i];
                        u = i;
                    }
                }

                if (u < 0 || u == goalIndex)
                {
                    break;
                }

                _visited[u] = true;
                List<int> neighbors = _adjacency[u];
                for (int k = 0; k < neighbors.Count; k++)
                {
                    int v = neighbors[k];
                    if (_visited[v])
                    {
                        continue;
                    }

                    float dx = _nodes[u].X - _nodes[v].X;
                    float dy = _nodes[u].Y - _nodes[v].Y;
                    float dz = _nodes[u].Z - _nodes[v].Z;
                    float alt = _dist[u] + (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (alt < _dist[v])
                    {
                        _dist[v] = alt;
                        _prev[v] = u;
                    }
                }
            }

            if (_prev[goalIndex] < 0)
            {
                return _pathScratch;
            }

            int cur = goalIndex;
            while (cur >= 0 && cur != startIndex)
            {
                _pathScratch.Add(cur);
                cur = _prev[cur];
            }

            _pathScratch.Reverse();
            return _pathScratch;
        }
    }

    /// <summary>
    /// Server-authoritative bot spawner and waypoint runner for solo/dev testing via /ttt_bots.
    /// Creates synthetic PlayerSessionState entries (IsBot = true) in RoundStateMachine and, when running
    /// inside Unity/Valheim, spawns physical Viking stand-in avatars (TttBotAvatar) that patrol arena
    /// waypoint graphs, inspect corpses, step into Dvergr Tester chambers, receive weapon/C4/trap damage,
    /// replicate to remote clients via TTT_BotSync / TTT_BotHit, and produce real TTT_Corpse + DNA.
    /// </summary>
    public sealed class TttBotManager
    {
        public const ulong BotSteamIdPrefix = 0xB070_0000_0000_0000UL;
        public const int MaxBots = 15;
        public const int MaxDraugrThralls = 4;
        public const float BotSyncIntervalSeconds = 1.0f / 15.0f;
        public const float CorpseInspectRangeMeters = 6.0f;
        public const float TraitorWitnessRangeMeters = 16.0f;
        public const float WitnessSightRangeMeters = 18.0f;
        public const float CryoSlowMoveSpeedMultiplier = 0.50f;
        private const ulong DraugrThrallMask = 0x0000_D000_0000_0000UL;
        private const long BotPeerIdBase = -0x00B0_7000L;
        private const long DraugrThrallPeerIdBase = -0x00D0_7000L;
        private const float DefaultMoveSpeed = 3.2f;
        private const float DraugrThrallMoveSpeed = 3.8f;
        private const float DraugrThrallMaxHp = 75f;
        private const float DraugrThrallAggroRangeMeters = 45.0f;
        private const float WaypointArrivalRadius = 0.45f;
        private const float TesterPauseSeconds = 4.0f;
        private const float RegularWaypointPauseSeconds = 1.0f;
        private const float CombatAggroRangeMeters = 25.0f;
        private const float CombatMeleeRangeMeters = 2.2f;
        private const float CombatMeleeCooldownSeconds = 1.2f;
        private const float MurderShardPickupRadiusMeters = 2.0f;

        private static readonly string[] VikingBotNames =
        {
            "Bot Erik",
            "Bot Freya",
            "Bot Bjorn",
            "Bot Astrid",
            "Bot Ragnar",
            "Bot Lagertha",
            "Bot Torsten",
            "Bot Sigrid",
            "Bot Leif",
            "Bot Ingrid",
            "Bot Halvar",
            "Bot Ylva",
            "Bot Ulf",
            "Bot Helga",
            "Bot Soren"
        };

        private static readonly string[] BotWeaponPrefabs =
        {
            "TTT_HuntsmanBow",
            "TTT_Arbalest",
            "TTT_Crowbar",
            "TTT_SkirmishSpear",
            "TTT_DvergrRepeater"
        };

        private sealed class BotAgentState
        {
            public int Index;
            public ulong SteamId;
            public long PeerId;
            public string Name = string.Empty;
            public float PosX;
            public float PosY;
            public float PosZ;
            public float Yaw;
            public float TargetX;
            public float TargetY;
            public float TargetZ;
            public float MoveSpeed = DefaultMoveSpeed;
            public float WaitTimer;
            public float AttackCooldown;
            public bool HeadingToTester;
            public int WaypointCursor;
            public readonly List<int> PathQueue = new List<int>();
            public ulong WitnessedHostileSteamId;
            public float WitnessedHostileExpireTime;
            public byte AttackPulse;
            public byte HurtPulse;
            public bool IsDraugrThrall;
        }

        public static TttBotManager Instance { get; } = new TttBotManager();

        private static readonly HashSet<ulong> _clientSyncSeenScratch = new HashSet<ulong>();
        private static readonly List<ulong> _clientSyncStaleScratch = new List<ulong>(16);

        private readonly Dictionary<ulong, BotAgentState> _bots = new Dictionary<ulong, BotAgentState>();
        private readonly List<ulong> _botOrder = new List<ulong>();
        private readonly Dictionary<ulong, object> _avatars = new Dictionary<ulong, object>();
        private readonly Dictionary<ulong, object> _clientProxyAvatars = new Dictionary<ulong, object>();
        private readonly List<(float x, float y, float z)> _waypointScratch = new List<(float, float, float)>(32);
        private readonly BotWaypointGraph _waypointGraph = new BotWaypointGraph();
        private float _botSyncAccum;
        private int _nextDraugrThrallSeq;
        private bool _rpcSubscribed;

        public int ActiveBotCount => _bots.Count;
        public int ActiveRegularBotCount
        {
            get
            {
                int count = 0;
                foreach (BotAgentState b in _bots.Values)
                {
                    if (!b.IsDraugrThrall)
                    {
                        count++;
                    }
                }
                return count;
            }
        }
        public int ActiveDraugrThrallCount
        {
            get
            {
                int count = 0;
                foreach (BotAgentState b in _bots.Values)
                {
                    if (b.IsDraugrThrall)
                    {
                        count++;
                    }
                }
                return count;
            }
        }
        public BotWaypointGraph WaypointGraph => _waypointGraph;
        public Func<IReadOnlyList<(float x, float y, float z)>>? MurderShardPositionsProvider { get; set; }
        public event Action<ulong, float, float, float>? OnBotCrossedShardPosition;

        public static bool IsDraugrThrallSteamId(ulong steamId) =>
            (steamId & 0xFFFF_F000_0000_0000UL) == (BotSteamIdPrefix | DraugrThrallMask);

        public void Register()
        {
            if (!_rpcSubscribed && RoundStateMachine.IsValheimAssemblyAvailable())
            {
                _rpcSubscribed = true;
                SubscribeRpcHandlersSafe();
            }
        }

        public static bool IsBotSteamId(ulong steamId) =>
            (steamId & 0xFFFF_0000_0000_0000UL) == BotSteamIdPrefix && steamId != BotSteamIdPrefix;

        public static ulong ComputeBotSteamId(int oneBasedIndex)
        {
            uint clamped = (uint)Math.Max(1, Math.Min(MaxBots, oneBasedIndex));
            return BotSteamIdPrefix | clamped;
        }

        public IReadOnlyList<ulong> GetActiveBotSteamIds() => _botOrder.ToArray();

        public int SpawnBots(int count, RoundStateMachine? ownerFsm = null)
        {
            RoundStateMachine fsm = ownerFsm ?? RoundStateMachine.Instance;
            if (!fsm.SuppressNetworkCalls)
            {
                Register();
            }

            int clamped = Math.Max(0, Math.Min(MaxBots, count));

            ClearBots(fsm);
            if (clamped == 0)
            {
                return 0;
            }

            List<(float x, float y, float z)> waypoints = CollectWaypoints(fsm, customWaypoints: null);
            _waypointGraph.Build(waypoints);
            bool canSpawnUnityAvatars = !fsm.SuppressNetworkCalls && CanSpawnUnityAvatarsSafe();

            for (int i = 1; i <= clamped; i++)
            {
                ulong steamId = ComputeBotSteamId(i);
                long peerId = BotPeerIdBase - i;
                string name = VikingBotNames[(i - 1) % VikingBotNames.Length];

                (float sx, float sy, float sz) = waypoints[(i - 1) % waypoints.Count];
                // Spread bots slightly if fewer waypoints than bots so avatars never overlap identically.
                if (i > waypoints.Count)
                {
                    float angle = (i * 1.15f);
                    sx += (float)Math.Cos(angle) * 1.4f;
                    sz += (float)Math.Sin(angle) * 1.4f;
                }

                var agent = new BotAgentState
                {
                    Index = i,
                    SteamId = steamId,
                    PeerId = peerId,
                    Name = name,
                    PosX = sx,
                    PosY = sy,
                    PosZ = sz,
                    Yaw = ((i * 47) % 360),
                    MoveSpeed = DefaultMoveSpeed + ((i % 3) * 0.25f),
                    WaitTimer = (i % 4) * 0.25f,
                    WaypointCursor = i
                };

                AssignNextTarget(agent, fsm, waypoints);

                _bots[steamId] = agent;
                _botOrder.Add(steamId);
                fsm.RegisterBotSession(steamId, peerId, name, sx, sy, sz);

                if (canSpawnUnityAvatars)
                {
                    SpawnOrUpdateAvatarSafe(agent, fsm, active: true);
                }
            }

            _botSyncAccum = 0f;
            if (fsm.CanSendNetwork && HasRemotePeersSafe())
            {
                SendBotSyncAllSafe(BuildBotSyncEntries(fsm));
            }

            return clamped;
        }

        public bool SpawnDraugrThrallFromCorpse(int corpseUid, float x, float y, float z, RoundStateMachine? ownerFsm = null)
        {
            _ = corpseUid;
            RoundStateMachine fsm = ownerFsm ?? RoundStateMachine.Instance;
            int maxThralls = Math.Max(0, TttBalanceConfig.Current.DraugrMaxThralls);
            if (maxThralls <= 0 || ActiveDraugrThrallCount >= maxThralls)
            {
                return false;
            }

            if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z) ||
                float.IsInfinity(x) || float.IsInfinity(y) || float.IsInfinity(z))
            {
                return false;
            }

            if (!fsm.SuppressNetworkCalls)
            {
                Register();
            }

            int seq = ++_nextDraugrThrallSeq;
            ulong steamId = BotSteamIdPrefix | DraugrThrallMask | (uint)seq;
            long peerId = DraugrThrallPeerIdBase - seq;
            string name = $"Draugr Thrall #{seq}";

            var agent = new BotAgentState
            {
                Index = MaxBots + seq,
                SteamId = steamId,
                PeerId = peerId,
                Name = name,
                PosX = x,
                PosY = y,
                PosZ = z,
                Yaw = (seq * 73) % 360,
                TargetX = x,
                TargetY = y,
                TargetZ = z,
                MoveSpeed = DraugrThrallMoveSpeed,
                WaitTimer = 0f,
                AttackCooldown = 0.5f,
                IsDraugrThrall = true
            };

            _bots[steamId] = agent;
            _botOrder.Add(steamId);
            PlayerSessionState session = fsm.RegisterBotSession(steamId, peerId, name, x, y, z);
            session.Role = TttRole.None;
            session.IsAlive = true;
            session.ShadowHp = DraugrThrallMaxHp;
            session.LastX = x;
            session.LastY = y;
            session.LastZ = z;
            session.LastSafeArenaX = x;
            session.LastSafeArenaY = y;
            session.LastSafeArenaZ = z;

            if (!fsm.SuppressNetworkCalls && CanSpawnUnityAvatarsSafe())
            {
                SpawnOrUpdateAvatarSafe(agent, fsm, active: true);
            }

            if (fsm.CanSendNetwork && HasRemotePeersSafe())
            {
                SendBotSyncAllSafe(BuildBotSyncEntries(fsm));
            }

            return true;
        }

        public void OnBotDamaged(ulong botSteamId)
        {
            if (_bots.TryGetValue(botSteamId, out BotAgentState? agent))
            {
                agent.HurtPulse = unchecked((byte)(agent.HurtPulse + 1));
            }
        }

        public int ClearBots(RoundStateMachine? ownerFsm = null)
        {
            RoundStateMachine fsm = ownerFsm ?? RoundStateMachine.Instance;
            int removed = _botOrder.Count;

            if (_avatars.Count > 0 && RoundStateMachine.IsValheimAssemblyAvailable())
            {
                DestroyAllAvatarsSafe();
            }
            else
            {
                _avatars.Clear();
            }

            for (int i = 0; i < _botOrder.Count; i++)
            {
                fsm.RemoveBotSession(_botOrder[i]);
            }

            _bots.Clear();
            _botOrder.Clear();
            _nextDraugrThrallSeq = 0;
            _botSyncAccum = 0f;

            if (removed > 0 && fsm.CanSendNetwork && HasRemotePeersSafe())
            {
                SendBotSyncAllSafe(Array.Empty<BotSyncEntry>());
            }

            return removed;
        }

        public void Reset()
        {
            if (_avatars.Count > 0 && RoundStateMachine.IsValheimAssemblyAvailable())
            {
                DestroyAllAvatarsSafe();
            }
            else
            {
                _avatars.Clear();
            }

            ClearClientBotProxies();
            _bots.Clear();
            _botOrder.Clear();
            _nextDraugrThrallSeq = 0;
            _botSyncAccum = 0f;
        }

        public void Tick(float dt, RoundStateMachine? ownerFsm = null)
        {
            RoundStateMachine fsm = ownerFsm ?? RoundStateMachine.Instance;
            if (!fsm.SuppressNetworkCalls)
            {
                Register();
            }

            TickInternal(dt, fsm, customWaypoints: null);
        }

        public void OnBotKilled(ulong botSteamId)
        {
            if (_avatars.ContainsKey(botSteamId) && RoundStateMachine.IsValheimAssemblyAvailable())
            {
                SetAvatarActiveSafe(botSteamId, active: false);
            }

            RoundStateMachine fsm = RoundStateMachine.Instance;
            if (fsm.CanSendNetwork && HasRemotePeersSafe())
            {
                SendBotSyncAllSafe(BuildBotSyncEntries(fsm));
            }
        }

        public void OnBotRevived(ulong botSteamId, float x, float y, float z)
        {
            if (!_bots.TryGetValue(botSteamId, out BotAgentState? agent))
            {
                return;
            }

            agent.PosX = x;
            agent.PosY = y;
            agent.PosZ = z;
            agent.WaitTimer = 0.5f;
            agent.PathQueue.Clear();

            RoundStateMachine fsm = RoundStateMachine.Instance;
            if (RoundStateMachine.IsValheimAssemblyAvailable() && CanSpawnUnityAvatarsSafe())
            {
                SpawnOrUpdateAvatarSafe(agent, fsm, active: true);
            }

            if (fsm.CanSendNetwork && HasRemotePeersSafe())
            {
                SendBotSyncAllSafe(BuildBotSyncEntries(fsm));
            }
        }

        public void OnRoundResetToLiving(RoundStateMachine? ownerFsm = null)
        {
            RoundStateMachine fsm = ownerFsm ?? RoundStateMachine.Instance;
            bool removedAnyThrall = RemoveAllDraugrThralls(fsm);

            if (_bots.Count == 0)
            {
                if (removedAnyThrall && fsm.CanSendNetwork && HasRemotePeersSafe())
                {
                    SendBotSyncAllSafe(Array.Empty<BotSyncEntry>());
                }
                return;
            }

            List<(float x, float y, float z)> waypoints = CollectWaypoints(fsm, customWaypoints: null);
            _waypointGraph.Build(waypoints);
            bool canUseUnity = !fsm.SuppressNetworkCalls && CanSpawnUnityAvatarsSafe();

            for (int i = 0; i < _botOrder.Count; i++)
            {
                ulong sid = _botOrder[i];
                if (!_bots.TryGetValue(sid, out BotAgentState? agent))
                {
                    continue;
                }

                (float sx, float sy, float sz) = waypoints[i % waypoints.Count];
                agent.PosX = sx;
                agent.PosY = sy;
                agent.PosZ = sz;
                agent.WaitTimer = 0.4f;
                agent.AttackCooldown = 0f;
                agent.HeadingToTester = false;
                agent.PathQueue.Clear();
                agent.WitnessedHostileSteamId = 0UL;
                agent.WitnessedHostileExpireTime = 0f;
                AssignNextTarget(agent, fsm, waypoints);

                if (fsm.TryGetSession(sid, out PlayerSessionState session))
                {
                    session.LastX = sx;
                    session.LastY = sy;
                    session.LastZ = sz;
                    session.LastSafeArenaX = sx;
                    session.LastSafeArenaY = sy;
                    session.LastSafeArenaZ = sz;
                    session.CryoSlowUntil = 0f;
                }

                if (canUseUnity)
                {
                    SpawnOrUpdateAvatarSafe(agent, fsm, active: true);
                }
            }

            _botSyncAccum = 0f;
            if (fsm.CanSendNetwork && HasRemotePeersSafe())
            {
                SendBotSyncAllSafe(BuildBotSyncEntries(fsm));
            }
        }

        public void DespawnAllDraugrThralls()
        {
            DespawnAllDraugrThralls(RoundStateMachine.Instance);
        }

        public void DespawnAllDraugrThralls(RoundStateMachine? ownerFsm)
        {
            RoundStateMachine fsm = ownerFsm ?? RoundStateMachine.Instance;
            bool removedServer = RemoveAllDraugrThralls(fsm);
            RemoveAllDraugrThrallClientProxies();

            if (removedServer && fsm.CanSendNetwork && HasRemotePeersSafe())
            {
                SendBotSyncAllSafe(BuildBotSyncEntries(fsm));
            }
        }

        private void RemoveAllDraugrThrallClientProxies()
        {
            if (_clientProxyAvatars.Count == 0)
            {
                return;
            }

            if (RoundStateMachine.IsValheimAssemblyAvailable())
            {
                DestroyDraugrThrallClientProxyAvatarsSafe();
                return;
            }

            _clientSyncStaleScratch.Clear();
            foreach (ulong sid in _clientProxyAvatars.Keys)
            {
                if (IsDraugrThrallSteamId(sid))
                {
                    _clientSyncStaleScratch.Add(sid);
                }
            }

            for (int i = 0; i < _clientSyncStaleScratch.Count; i++)
            {
                _clientProxyAvatars.Remove(_clientSyncStaleScratch[i]);
            }
        }

        private bool RemoveAllDraugrThralls(RoundStateMachine fsm)
        {
            bool removedAny = false;
            for (int i = _botOrder.Count - 1; i >= 0; i--)
            {
                ulong sid = _botOrder[i];
                if (_bots.TryGetValue(sid, out BotAgentState? agent) && agent.IsDraugrThrall)
                {
                    if (_avatars.ContainsKey(sid) && RoundStateMachine.IsValheimAssemblyAvailable())
                    {
                        DestroyAvatarSafe(sid);
                    }
                    else
                    {
                        _avatars.Remove(sid);
                    }

                    _bots.Remove(sid);
                    _botOrder.RemoveAt(i);
                    fsm.RemoveBotSession(sid);
                    removedAny = true;
                }
            }

            _nextDraugrThrallSeq = 0;
            return removedAny;
        }

        public bool ApplyCryoSlowToBot(ulong botSteamId, float durationSeconds)
        {
            return ApplyCryoSlowToBot(botSteamId, durationSeconds, RoundStateMachine.Instance);
        }

        public bool ApplyCryoSlowToBot(ulong botSteamId, float durationSeconds, RoundStateMachine fsm)
        {
            if (fsm == null || durationSeconds <= 0f || float.IsNaN(durationSeconds) || float.IsInfinity(durationSeconds))
            {
                return false;
            }

            if (!fsm.TryGetSession(botSteamId, out PlayerSessionState session) || !session.IsBot || !session.IsAlive)
            {
                return false;
            }

            float now = GetCurrentWorldTime(fsm);
            float until = now + durationSeconds;
            if (until > session.CryoSlowUntil)
            {
                session.CryoSlowUntil = until;
            }

            return true;
        }

        public void RecordWitnessedAttack(
            ulong attackerSteamId,
            ulong victimSteamId,
            float posX,
            float posY,
            float posZ,
            RoundStateMachine? ownerFsm = null)
        {
            if (attackerSteamId == 0UL || attackerSteamId == victimSteamId)
            {
                return;
            }

            RoundStateMachine fsm = ownerFsm ?? RoundStateMachine.Instance;
            if (fsm.CurrentPhase != RoundPhase.Active ||
                (fsm.ActiveGameMode != TttGameMode.ClassicTtt && fsm.ActiveGameMode != TttGameMode.JackalHunt))
            {
                return;
            }

            float now = GetCurrentWorldTime(fsm);
            const float sightRangeSq = WitnessSightRangeMeters * WitnessSightRangeMeters;

            for (int i = 0; i < _botOrder.Count; i++)
            {
                ulong botSid = _botOrder[i];
                if (botSid == attackerSteamId || !_bots.TryGetValue(botSid, out BotAgentState? agent))
                {
                    continue;
                }

                if (!fsm.TryGetSession(botSid, out PlayerSessionState botSession) ||
                    !botSession.IsAlive ||
                    !botSession.Role.IsInnocentTeam())
                {
                    continue;
                }

                float dx = agent.PosX - posX;
                float dy = agent.PosY - posY;
                float dz = agent.PosZ - posZ;
                if (botSid == victimSteamId || (dx * dx + dy * dy + dz * dz) <= sightRangeSq)
                {
                    agent.WitnessedHostileSteamId = attackerSteamId;
                    agent.WitnessedHostileExpireTime = now + 12.0f;
                }
            }
        }

        public List<BotSyncEntry> BuildBotSyncEntries(RoundStateMachine? ownerFsm = null)
        {
            RoundStateMachine fsm = ownerFsm ?? RoundStateMachine.Instance;
            float now = GetCurrentWorldTime(fsm);
            var entries = new List<BotSyncEntry>(_botOrder.Count);

            for (int i = 0; i < _botOrder.Count; i++)
            {
                ulong sid = _botOrder[i];
                if (!_bots.TryGetValue(sid, out BotAgentState? agent))
                {
                    continue;
                }

                bool isAlive = fsm.TryGetSession(sid, out PlayerSessionState session) && session.IsAlive;
                bool isCryoSlowed = isAlive && session != null && session.CryoSlowUntil > now;

                entries.Add(new BotSyncEntry
                {
                    SteamId = agent.SteamId,
                    BotIndex = agent.Index,
                    Name = agent.Name,
                    PosX = agent.PosX,
                    PosY = agent.PosY,
                    PosZ = agent.PosZ,
                    Yaw = agent.Yaw,
                    IsMoving = isAlive && agent.WaitTimer <= 0.001f,
                    IsAlive = isAlive,
                    WeaponPrefab = agent.IsDraugrThrall
                        ? TttWeaponIds.DraugrClaws
                        : BotWeaponPrefabs[Math.Max(0, agent.Index - 1) % BotWeaponPrefabs.Length],
                    IsCryoSlowed = isCryoSlowed,
                    AttackPulse = agent.AttackPulse,
                    HurtPulse = agent.HurtPulse,
                    IsDraugrThrall = agent.IsDraugrThrall
                });
            }

            return entries;
        }

        public void ApplyClientBotSync(IReadOnlyList<BotSyncEntry>? entries)
        {
            if (!RoundStateMachine.IsValheimAssemblyAvailable())
            {
                return;
            }

            ApplyClientBotSyncUnitySafe(entries);
        }

        public void ClearClientBotProxies()
        {
            if (_clientProxyAvatars.Count == 0)
            {
                return;
            }

            if (RoundStateMachine.IsValheimAssemblyAvailable())
            {
                DestroyAllClientProxyAvatarsSafe();
            }
            else
            {
                _clientProxyAvatars.Clear();
            }
        }

        public bool ProcessAuthoritativeBotHit(ulong attackerSteamId, BotHitRequestPacket? pkt)
        {
            return ProcessAuthoritativeBotHit(attackerSteamId, pkt, RoundStateMachine.Instance);
        }

        public bool ProcessAuthoritativeBotHit(ulong attackerSteamId, BotHitRequestPacket? pkt, RoundStateMachine fsm)
        {
            if (pkt == null || fsm == null || fsm.CurrentPhase != RoundPhase.Active)
            {
                return false;
            }

            if (pkt.BotSteamId == 0UL ||
                !fsm.TryGetSession(pkt.BotSteamId, out PlayerSessionState botSession) ||
                !botSession.IsBot ||
                !botSession.IsAlive)
            {
                return false;
            }

            if (float.IsNaN(pkt.RawDamage) || float.IsInfinity(pkt.RawDamage) || pkt.RawDamage <= 0f)
            {
                return false;
            }

            PlayerSessionState? attackerSession = null;
            if (attackerSteamId != 0UL && fsm.TryGetSession(attackerSteamId, out PlayerSessionState foundAttacker))
            {
                attackerSession = foundAttacker;
                if (!attackerSession.IsAlive)
                {
                    return false;
                }
            }

            // Jester/Swapper deal 0 damage to bots; Infected cannot damage fellow Infected or use ranged attacks.
            if (attackerSession != null &&
                (attackerSession.Role.IsZeroDamageRole() ||
                 (attackerSession.Role == TttRole.Infected && botSession.Role == TttRole.Infected) ||
                 (attackerSession.Role == TttRole.Infected && pkt.IsRanged)))
            {
                return false;
            }

            float bx = botSession.LastX;
            float by = botSession.LastY;
            float bz = botSession.LastZ;
            float yawDeg = 0f;
            if (_bots.TryGetValue(pkt.BotSteamId, out BotAgentState? botAgent))
            {
                bx = botAgent.PosX;
                by = botAgent.PosY;
                bz = botAgent.PosZ;
                yawDeg = botAgent.Yaw;
            }

            if (attackerSession != null)
            {
                float adx = attackerSession.LastX - bx;
                float ady = attackerSession.LastY - by;
                float adz = attackerSession.LastZ - bz;
                float dist = (float)Math.Sqrt(adx * adx + ady * ady + adz * adz);

                float weaponMaxRange = WeaponStatRegistry.GetServerMaxRangeForWeapon(pkt.WeaponName);
                bool isRangedCapable = WeaponStatRegistry.IsRangedCapableWeapon(pkt.WeaponName);
                if (dist > weaponMaxRange + 2.5f)
                {
                    return false;
                }

                if (dist > 6.0f && (!isRangedCapable || !pkt.IsRanged))
                {
                    return false;
                }
            }

            float maxMeleeDamage = WeaponStatRegistry.ComputeMaxAllowedMeleeDamage(
                fsm.Settings.WeaponDamageMultiplier,
                fsm.ActiveGameMode,
                fsm.ActiveMutators);
            if (fsm.ActiveGameMode == TttGameMode.Murder &&
                (attackerSession == null || attackerSession.Role != TttRole.Traitor))
            {
                maxMeleeDamage = WeaponStatRegistry.ComputeMaxAllowedMeleeDamage(
                    fsm.Settings.WeaponDamageMultiplier,
                    TttGameMode.ClassicTtt,
                    fsm.ActiveMutators);
            }

            float maxRangedDamage = WeaponStatRegistry.ComputeMaxAllowedRangedDamage(
                fsm.Settings.WeaponDamageMultiplier,
                fsm.Settings.HeadshotMultiplier,
                fsm.ActiveGameMode,
                fsm.ActiveMutators);
            float maxHarpoonDamage = WeaponStatRegistry.ComputeMaxAllowedHarpoonDamage(
                fsm.Settings.WeaponDamageMultiplier,
                fsm.Settings.HeadshotMultiplier);

            bool isHarpoonWeapon = !string.IsNullOrWhiteSpace(pkt.WeaponName) &&
                                   pkt.WeaponName.IndexOf("Harpoon", StringComparison.OrdinalIgnoreCase) >= 0;
            bool allowHarpoonCap = pkt.IsRanged &&
                                   ((attackerSession != null && attackerSession.HasHarpoon) ||
                                    (attackerSession == null && isHarpoonWeapon));
            bool consumeHarpoon = false;

            float maxAllowedDamage;
            if (pkt.IsRanged)
            {
                if (allowHarpoonCap && (isHarpoonWeapon || pkt.RawDamage > maxRangedDamage))
                {
                    maxAllowedDamage = Math.Max(maxRangedDamage, maxHarpoonDamage);
                    consumeHarpoon = attackerSession != null && attackerSession.HasHarpoon;
                }
                else
                {
                    maxAllowedDamage = maxRangedDamage;
                }
            }
            else
            {
                maxAllowedDamage = maxMeleeDamage;
            }

            float damage = Math.Min(pkt.RawDamage, maxAllowedDamage);
            string weaponName = !string.IsNullOrWhiteSpace(pkt.WeaponName)
                ? pkt.WeaponName
                : (pkt.IsRanged ? "Ranged Shot" : "Melee");
            bool ignoreArmor = false;

            // Murder mode instant-kill rules (Murderer knife / Lawbringer crossbow).
            if (fsm.ActiveGameMode == TttGameMode.Murder && attackerSession != null)
            {
                if (attackerSession.Role == TttRole.Traitor)
                {
                    damage = 999f;
                    ignoreArmor = true;
                    if (string.IsNullOrWhiteSpace(pkt.WeaponName))
                    {
                        weaponName = "Murder Knife";
                    }
                }
                else if (pkt.IsRanged)
                {
                    damage = 999f;
                    ignoreArmor = true;
                }
            }

            // Ranged headshot via CombatMath.IsHeadshotAlongRay (fixes 0.36m capsule radius vs 0.28m head radius).
            if (pkt.IsRanged && damage < 999f)
            {
                float dirX = pkt.DirX;
                float dirY = pkt.DirY;
                float dirZ = pkt.DirZ;
                if (dirX * dirX + dirY * dirY + dirZ * dirZ < 1e-6f)
                {
                    dirX = pkt.HitX - pkt.OriginX;
                    dirY = pkt.HitY - pkt.OriginY;
                    dirZ = pkt.HitZ - pkt.OriginZ;
                }

                float headX = bx;
                float headY = by + 1.62f;
                float headZ = bz;

                if (CombatMath.IsHeadshotAlongRay(
                        pkt.HitX, pkt.HitY, pkt.HitZ,
                        dirX, dirY, dirZ,
                        headX, headY, headZ,
                        halfSegmentLength: 0.85f,
                        radius: TttConstants.HeadshotRadiusMeters))
                {
                    damage = Math.Min(damage * fsm.Settings.HeadshotMultiplier, maxAllowedDamage);
                    ignoreArmor = true;
                }
            }
            else if (!pkt.IsRanged &&
                     attackerSession != null &&
                     attackerSession.HasAssassinDagger)
            {
                double yawRad = yawDeg * (Math.PI / 180.0);
                float fwdX = (float)Math.Sin(yawRad);
                float fwdZ = (float)Math.Cos(yawRad);

                if (CombatMath.IsBackstab(
                        fwdX, 0f, fwdZ,
                        bx, by, bz,
                        attackerSession.LastX, attackerSession.LastY, attackerSession.LastZ,
                        TttConstants.BackstabDotThreshold))
                {
                    damage = TttConstants.BackstabDamage;
                    ignoreArmor = true;
                    weaponName = "Runic Assassin Dagger";

                    if (fsm.ActiveGameMode == TttGameMode.Hunter && attackerSession.Role == TttRole.Hunter)
                    {
                        fsm.OnHunterDaggerConsumed(attackerSession.SteamId);
                    }
                    else
                    {
                        attackerSession.HasAssassinDagger = false;
                        if (fsm.CanSendNetwork && !attackerSession.IsBot && attackerSession.PeerId != 0L)
                        {
                            SendStripWeaponToPeerSafe(attackerSession.PeerId, TttShopItemIds.AssassinDagger);
                        }
                    }
                }
            }

            if (consumeHarpoon && attackerSession != null)
            {
                attackerSession.HasHarpoon = false;
                if (fsm.CanSendNetwork && !attackerSession.IsBot && attackerSession.PeerId != 0L)
                {
                    SendStripWeaponToPeerSafe(attackerSession.PeerId, TttShopItemIds.Harpoon);
                }
            }

            // Record witnessed attack for social-deduction bot AI.
            RecordWitnessedAttack(attackerSteamId, pkt.BotSteamId, bx, by, bz, fsm);

            // Apply Karma damage scaling, Karma RDM/kill ledger recording, armor mitigation, ShadowHP, and Corpse+DNA.
            bool applied = fsm.ApplyAuthoritativeBotDamage(pkt.BotSteamId, damage, attackerSteamId, weaponName, ignoreArmor);

            if (applied)
            {
                if (!ReferenceEquals(this, Instance) && _bots.TryGetValue(pkt.BotSteamId, out BotAgentState? damagedAgent))
                {
                    damagedAgent.HurtPulse = unchecked((byte)(damagedAgent.HurtPulse + 1));
                }

                if (!fsm.SuppressNetworkCalls && RoundStateMachine.IsValheimAssemblyAvailable())
                {
                    TriggerAvatarHitFlashSafe(pkt.BotSteamId);
                }
            }

            return applied;
        }

        // ------------------------------------------------------------------
        // Pure-C# xUnit Test Helpers (net8.0 safe, zero Unity runtime needed)
        // ------------------------------------------------------------------

        internal int SpawnBotSessionsForTest(RoundStateMachine fsm, int count)
        {
            return SpawnBots(count, fsm);
        }

        internal int ClearBotSessionsForTest(RoundStateMachine fsm)
        {
            return ClearBots(fsm);
        }

        internal void StepBotWaypointsForTest(
            RoundStateMachine fsm,
            float dt,
            IReadOnlyList<(float x, float y, float z)>? customWaypoints = null)
        {
            TickInternal(dt, fsm, customWaypoints);
        }

        internal bool KillBotForTest(
            RoundStateMachine fsm,
            ulong botSteamId,
            ulong killerSteamId,
            string weaponName = "Marksman Arbalest",
            float killDistanceMeters = 8f)
        {
            if (fsm == null || !fsm.TryGetSession(botSteamId, out PlayerSessionState bot) || !bot.IsBot || !bot.IsAlive)
            {
                return false;
            }

            fsm.HandlePlayerDeath(
                botSteamId,
                killerSteamId,
                weaponName,
                killDistanceMeters,
                bot.LastX,
                bot.LastY,
                bot.LastZ);
            return !bot.IsAlive;
        }

        // ------------------------------------------------------------------
        // Internal Waypoint Simulation
        // ------------------------------------------------------------------

        private void TickInternal(
            float dt,
            RoundStateMachine fsm,
            IReadOnlyList<(float x, float y, float z)>? customWaypoints)
        {
            if (_bots.Count == 0 || dt <= 0f)
            {
                return;
            }

            float clampedDt = Math.Min(dt, 1.0f);
            float now = GetCurrentWorldTime(fsm);
            List<(float x, float y, float z)> waypoints = CollectWaypoints(fsm, customWaypoints);
            if (_waypointGraph.NodeCount == 0 || customWaypoints != null)
            {
                _waypointGraph.Build(waypoints);
            }

            bool canSyncUnity = !fsm.SuppressNetworkCalls && CanSpawnUnityAvatarsSafe();
            bool isActivePhase = fsm.CurrentPhase == RoundPhase.Active;
            IReadOnlyList<(float x, float y, float z)>? murderShards =
                (isActivePhase && fsm.ActiveGameMode == TttGameMode.Murder)
                    ? MurderShardPositionsProvider?.Invoke()
                    : null;

            for (int i = 0; i < _botOrder.Count; i++)
            {
                ulong sid = _botOrder[i];
                if (!_bots.TryGetValue(sid, out BotAgentState? agent))
                {
                    continue;
                }

                if (!fsm.TryGetSession(sid, out PlayerSessionState session))
                {
                    continue;
                }

                if (!session.IsAlive)
                {
                    if (canSyncUnity && _avatars.ContainsKey(sid))
                    {
                        SetAvatarActiveSafe(sid, active: false);
                    }

                    continue;
                }

                agent.AttackCooldown = Math.Max(0f, agent.AttackCooldown - clampedDt);

                // Sync agent coordinates if the server externally teleported/repositioned the bot session (e.g. respawn or test warp).
                float extDx = session.LastX - agent.PosX;
                float extDy = session.LastY - agent.PosY;
                float extDz = session.LastZ - agent.PosZ;
                if ((extDx * extDx + extDy * extDy + extDz * extDz) > 0.25f)
                {
                    agent.PosX = session.LastX;
                    agent.PosY = session.LastY;
                    agent.PosZ = session.LastZ;
                    agent.PathQueue.Clear();
                }

                // Innocent-team bots (Innocent, Detective, Glitch, Phantom, Deputy, Medium) inspect corpses and detect nearby attacks.
                bool isClassicFamily = fsm.ActiveGameMode == TttGameMode.ClassicTtt ||
                                       fsm.ActiveGameMode == TttGameMode.JackalHunt;
                if (!agent.IsDraugrThrall && isActivePhase && isClassicFamily && session.Role.IsInnocentTeam())
                {
                    TryInspectNearbyCorpse(fsm, session, agent);
                    RefreshWitnessedHostile(fsm, session, agent, now);
                }

                float baseSpeed = agent.IsDraugrThrall
                    ? agent.MoveSpeed
                    : (fsm.Settings.BotMoveSpeed > 0f ? fsm.Settings.BotMoveSpeed : agent.MoveSpeed);
                float speedMult = 1.0f;
                if (session.Role == TttRole.Infected)
                {
                    speedMult *= 1.25f;
                }
                if ((fsm.ActiveMutators & RoundMutator.SpeedHaste) != 0)
                {
                    speedMult *= 1.4f;
                }
                if (session.CryoSlowUntil > now)
                {
                    speedMult *= CryoSlowMoveSpeedMultiplier;
                }
                float effectiveSpeed = baseSpeed * speedMult;

                bool pursuedCombatTarget = false;
                bool hasWitnessedHostile = !agent.IsDraugrThrall &&
                                           agent.WitnessedHostileSteamId != 0UL &&
                                           now <= agent.WitnessedHostileExpireTime;
                bool hasActiveDraugrThralls = !agent.IsDraugrThrall &&
                                              ActiveDraugrThrallCount > 0 &&
                                              !session.Role.IsZeroDamageRole();
                if (isActivePhase &&
                    (agent.IsDraugrThrall || ShouldBotEngageCombat(fsm, session) || hasWitnessedHostile || hasActiveDraugrThralls))
                {
                    PlayerSessionState? hostile = agent.IsDraugrThrall
                        ? FindNearestDraugrThrallTarget(fsm, session.SteamId, agent.PosX, agent.PosY, agent.PosZ, DraugrThrallAggroRangeMeters)
                        : FindSocialDeductionCombatTarget(
                            fsm,
                            session,
                            agent,
                            now,
                            CombatAggroRangeMeters);
                    if (hostile != null)
                    {
                        pursuedCombatTarget = true;
                        agent.WaitTimer = 0f;

                        float dx = hostile.LastX - agent.PosX;
                        float dy = hostile.LastY - agent.PosY;
                        float dz = hostile.LastZ - agent.PosZ;
                        float horizDistSq = dx * dx + dz * dz;
                        float step = effectiveSpeed * clampedDt;

                        if (horizDistSq > 0.0001f)
                        {
                            float horizDist = (float)Math.Sqrt(horizDistSq);
                            float nx = dx / horizDist;
                            float nz = dz / horizDist;
                            agent.Yaw = (float)(Math.Atan2(nx, nz) * (180.0 / Math.PI));

                            if (horizDist > 1.35f)
                            {
                                float moveDist = Math.Min(step, horizDist - 1.2f);
                                if (moveDist > 0f)
                                {
                                    agent.PosX += nx * moveDist;
                                    agent.PosZ += nz * moveDist;
                                    agent.PosY += dy * Math.Min(1f, moveDist / Math.Max(0.01f, horizDist));
                                }
                            }
                        }

                        // Re-evaluate post-step distance for melee strike
                        float postDx = hostile.LastX - agent.PosX;
                        float postDy = hostile.LastY - agent.PosY;
                        float postDz = hostile.LastZ - agent.PosZ;
                        float postDistSq = postDx * postDx + postDy * postDy + postDz * postDz;

                        if (postDistSq <= CombatMeleeRangeMeters * CombatMeleeRangeMeters && agent.AttackCooldown <= 0f)
                        {
                            agent.AttackCooldown = CombatMeleeCooldownSeconds;
                            agent.AttackPulse = unchecked((byte)(agent.AttackPulse + 1));
                            (string weaponName, float baseDmg) = agent.IsDraugrThrall
                                ? ("Draugr Claws", 26f)
                                : ResolveBotMeleeWeapon(fsm.ActiveGameMode, session.Role);
                            bool ignoreArmor = !agent.IsDraugrThrall &&
                                               fsm.ActiveGameMode == TttGameMode.Murder &&
                                               session.Role == TttRole.Traitor;
                            float scaledDmg = ignoreArmor
                                ? baseDmg
                                : baseDmg * Math.Max(0.25f, fsm.Settings.WeaponDamageMultiplier);
                            if (!agent.IsDraugrThrall && !IsDraugrThrallSteamId(hostile.SteamId))
                            {
                                RecordWitnessedAttack(session.SteamId, hostile.SteamId, hostile.LastX, hostile.LastY, hostile.LastZ, fsm);
                            }
                            fsm.ApplyServerHazardDamage(hostile.SteamId, scaledDmg, agent.IsDraugrThrall ? 0UL : session.SteamId, weaponName, ignoreArmor);
                        }
                    }
                }

                if (!pursuedCombatTarget)
                {
                    if (agent.WaitTimer > 0f)
                    {
                        agent.WaitTimer = Math.Max(0f, agent.WaitTimer - clampedDt);
                        if (agent.WaitTimer <= 0f)
                        {
                            AssignNextTarget(agent, fsm, waypoints);
                        }
                    }
                    else
                    {
                        float dx = agent.TargetX - agent.PosX;
                        float dy = agent.TargetY - agent.PosY;
                        float dz = agent.TargetZ - agent.PosZ;
                        float distSq = dx * dx + dz * dz;
                        float step = effectiveSpeed * clampedDt;

                        if (distSq <= WaypointArrivalRadius * WaypointArrivalRadius || distSq <= step * step)
                        {
                            agent.PosX = agent.TargetX;
                            agent.PosY = agent.TargetY;
                            agent.PosZ = agent.TargetZ;
                            if (agent.PathQueue.Count > 0 && _waypointGraph.NodeCount > 0)
                            {
                                int nextNode = agent.PathQueue[0];
                                agent.PathQueue.RemoveAt(0);
                                if (nextNode >= 0 && nextNode < _waypointGraph.NodeCount)
                                {
                                    (float nx, float ny, float nz) = _waypointGraph.GetNode(nextNode);
                                    agent.TargetX = nx;
                                    agent.TargetY = ny;
                                    agent.TargetZ = nz;
                                }
                                else
                                {
                                    agent.WaitTimer = agent.HeadingToTester ? TesterPauseSeconds : RegularWaypointPauseSeconds;
                                }
                            }
                            else
                            {
                                agent.WaitTimer = agent.HeadingToTester ? TesterPauseSeconds : RegularWaypointPauseSeconds;
                            }
                        }
                        else
                        {
                            float dist = (float)Math.Sqrt(distSq);
                            float nx = dx / dist;
                            float nz = dz / dist;
                            agent.PosX += nx * step;
                            agent.PosZ += nz * step;
                            agent.PosY += dy * Math.Min(1f, step / Math.Max(0.01f, dist));
                            agent.Yaw = (float)(Math.Atan2(nx, nz) * (180.0 / Math.PI));
                        }
                    }
                }

                // In Murder mode, Bystander bots crossing rune shard positions collect them via TryCollectMurderShard.
                if (murderShards != null &&
                    murderShards.Count > 0 &&
                    session.IsAlive &&
                    session.Role != TttRole.Traitor &&
                    session.Role != TttRole.None)
                {
                    const float shardRadiusSq = MurderShardPickupRadiusMeters * MurderShardPickupRadiusMeters;
                    for (int s = 0; s < murderShards.Count; s++)
                    {
                        (float sx, float sy, float sz) = murderShards[s];
                        float sdx = agent.PosX - sx;
                        float sdy = agent.PosY - sy;
                        float sdz = agent.PosZ - sz;
                        if (sdx * sdx + sdy * sdy + sdz * sdz <= shardRadiusSq)
                        {
                            if (fsm.TryCollectMurderShard(session.SteamId))
                            {
                                OnBotCrossedShardPosition?.Invoke(session.SteamId, sx, sy, sz);
                            }
                            break;
                        }
                    }
                }

                session.LastX = agent.PosX;
                session.LastY = agent.PosY;
                session.LastZ = agent.PosZ;
                session.LastSafeArenaX = agent.PosX;
                session.LastSafeArenaY = agent.PosY;
                session.LastSafeArenaZ = agent.PosZ;

                if (canSyncUnity)
                {
                    SpawnOrUpdateAvatarSafe(agent, fsm, active: true);
                }
            }

            if (fsm.CanSendNetwork && HasRemotePeersSafe())
            {
                _botSyncAccum += clampedDt;
                if (_botSyncAccum >= BotSyncIntervalSeconds)
                {
                    _botSyncAccum = 0f;
                    SendBotSyncAllSafe(BuildBotSyncEntries(fsm));
                }
            }
        }

        private static PlayerSessionState? FindNearestDraugrThrallTarget(
            RoundStateMachine fsm,
            ulong thrallSteamId,
            float bx,
            float by,
            float bz,
            float maxRangeMeters)
        {
            float bestDistSq = maxRangeMeters * maxRangeMeters;
            PlayerSessionState? best = null;

            foreach (PlayerSessionState candidate in fsm.Sessions.Values)
            {
                if (!candidate.IsAlive ||
                    candidate.SteamId == thrallSteamId ||
                    IsDraugrThrallSteamId(candidate.SteamId))
                {
                    continue;
                }

                float dx = candidate.LastX - bx;
                float dy = candidate.LastY - by;
                float dz = candidate.LastZ - bz;
                float distSq = dx * dx + dy * dy + dz * dz;
                if (distSq <= bestDistSq)
                {
                    bestDistSq = distSq;
                    best = candidate;
                }
            }

            return best;
        }

        private static void TryInspectNearbyCorpse(RoundStateMachine fsm, PlayerSessionState botSession, BotAgentState agent)
        {
            if (fsm.Corpses.Count == 0)
            {
                return;
            }

            const float inspectRangeSq = CorpseInspectRangeMeters * CorpseInspectRangeMeters;
            int foundUid = 0;
            foreach (CorpseMetadata corpse in fsm.Corpses.Values)
            {
                if (corpse.IsPubliclyConfirmed)
                {
                    continue;
                }

                float dx = corpse.PosX - agent.PosX;
                float dy = corpse.PosY - agent.PosY;
                float dz = corpse.PosZ - agent.PosZ;
                if (dx * dx + dy * dy + dz * dz <= inspectRangeSq)
                {
                    foundUid = corpse.CorpseUid;
                    break;
                }
            }

            if (foundUid != 0)
            {
                fsm.HandleServerSearchCorpse(botSession.SteamId, foundUid, covert: false);
            }
        }

        private static void RefreshWitnessedHostile(
            RoundStateMachine fsm,
            PlayerSessionState botSession,
            BotAgentState agent,
            float now)
        {
            if (botSession.LastDamagedBySteamId != 0UL &&
                botSession.LastDamagedBySteamId != botSession.SteamId &&
                (now - botSession.LastDamagedWorldTime) <= 8.0f)
            {
                agent.WitnessedHostileSteamId = botSession.LastDamagedBySteamId;
                agent.WitnessedHostileExpireTime = now + 12.0f;
                return;
            }

            const float sightRangeSq = WitnessSightRangeMeters * WitnessSightRangeMeters;
            foreach (PlayerSessionState other in fsm.Sessions.Values)
            {
                if (other.SteamId == botSession.SteamId ||
                    other.LastDamagedBySteamId == 0UL ||
                    other.LastDamagedBySteamId == botSession.SteamId ||
                    (now - other.LastDamagedWorldTime) > 4.0f)
                {
                    continue;
                }

                float dx = other.LastX - agent.PosX;
                float dy = other.LastY - agent.PosY;
                float dz = other.LastZ - agent.PosZ;
                if (dx * dx + dy * dy + dz * dz <= sightRangeSq)
                {
                    agent.WitnessedHostileSteamId = other.LastDamagedBySteamId;
                    agent.WitnessedHostileExpireTime = now + 10.0f;
                    return;
                }
            }
        }

        internal static int CountNearbyNonTraitorWitnesses(
            RoundStateMachine fsm,
            ulong traitorSteamId,
            float x,
            float y,
            float z,
            float radiusMeters = TraitorWitnessRangeMeters)
        {
            if (fsm == null)
            {
                return 0;
            }

            float radiusSq = radiusMeters * radiusMeters;
            int count = 0;
            foreach (PlayerSessionState candidate in fsm.Sessions.Values)
            {
                if (!candidate.IsAlive ||
                    candidate.SteamId == traitorSteamId ||
                    candidate.Role == TttRole.Traitor ||
                    candidate.Role == TttRole.None ||
                    IsDraugrThrallSteamId(candidate.SteamId))
                {
                    continue;
                }

                float dx = candidate.LastX - x;
                float dy = candidate.LastY - y;
                float dz = candidate.LastZ - z;
                if (dx * dx + dy * dy + dz * dz <= radiusSq)
                {
                    count++;
                }
            }

            return count;
        }

        private static PlayerSessionState? FindSocialDeductionCombatTarget(
            RoundStateMachine fsm,
            PlayerSessionState bot,
            BotAgentState agent,
            float now,
            float maxRangeMeters)
        {
            if (bot.Role.IsZeroDamageRole())
            {
                return null;
            }

            bool isClassicFamily = fsm.ActiveGameMode == TttGameMode.ClassicTtt ||
                                   fsm.ActiveGameMode == TttGameMode.JackalHunt;

            // Innocent-team bots retaliate specifically against witnessed attackers first.
            if (isClassicFamily &&
                bot.Role.IsInnocentTeam() &&
                agent.WitnessedHostileSteamId != 0UL &&
                now <= agent.WitnessedHostileExpireTime &&
                fsm.TryGetSession(agent.WitnessedHostileSteamId, out PlayerSessionState witnessed) &&
                witnessed.IsAlive &&
                witnessed.SteamId != bot.SteamId)
            {
                float dx = witnessed.LastX - agent.PosX;
                float dy = witnessed.LastY - agent.PosY;
                float dz = witnessed.LastZ - agent.PosZ;
                if (dx * dx + dy * dy + dz * dz <= maxRangeMeters * maxRangeMeters)
                {
                    return witnessed;
                }
            }

            if (!ShouldBotEngageCombat(fsm, bot))
            {
                return FindNearestDraugrThrallHostile(fsm, bot, agent.PosX, agent.PosY, agent.PosZ, maxRangeMeters);
            }

            // Traitor bots in ClassicTTT/JackalHunt wait until <= 1 non-Traitor witness is within 16m before ambushing
            // regular players, while still fighting back against hostile Draugr Thralls.
            if (isClassicFamily && bot.Role == TttRole.Traitor)
            {
                int nearbyNonTraitors = CountNearbyNonTraitorWitnesses(
                    fsm,
                    bot.SteamId,
                    agent.PosX,
                    agent.PosY,
                    agent.PosZ,
                    TraitorWitnessRangeMeters);
                if (nearbyNonTraitors > 1)
                {
                    return FindNearestDraugrThrallHostile(fsm, bot, agent.PosX, agent.PosY, agent.PosZ, maxRangeMeters);
                }
            }

            return FindNearestHostileTarget(fsm, bot, agent.PosX, agent.PosY, agent.PosZ, maxRangeMeters);
        }

        private static PlayerSessionState? FindNearestDraugrThrallHostile(
            RoundStateMachine fsm,
            PlayerSessionState bot,
            float bx,
            float by,
            float bz,
            float maxRangeMeters)
        {
            if (bot.Role.IsZeroDamageRole() || IsDraugrThrallSteamId(bot.SteamId))
            {
                return null;
            }

            float bestDistSq = maxRangeMeters * maxRangeMeters;
            PlayerSessionState? best = null;
            foreach (PlayerSessionState candidate in fsm.Sessions.Values)
            {
                if (!candidate.IsAlive ||
                    candidate.SteamId == bot.SteamId ||
                    !IsDraugrThrallSteamId(candidate.SteamId))
                {
                    continue;
                }

                float dx = candidate.LastX - bx;
                float dy = candidate.LastY - by;
                float dz = candidate.LastZ - bz;
                float distSq = dx * dx + dy * dy + dz * dz;
                if (distSq <= bestDistSq)
                {
                    bestDistSq = distSq;
                    best = candidate;
                }
            }

            return best;
        }

        internal static bool ShouldBotEngageCombat(RoundStateMachine fsm, PlayerSessionState botSession)
        {
            if (fsm == null || botSession == null || !botSession.IsAlive || botSession.Role == TttRole.None)
            {
                return false;
            }

            if (botSession.Role.IsZeroDamageRole())
            {
                return false;
            }

            return fsm.ActiveGameMode switch
            {
                TttGameMode.ClassicTtt => fsm.Settings.BotCombatInClassic,
                TttGameMode.JackalHunt => fsm.Settings.BotCombatInClassic || botSession.Role == TttRole.Jackal,
                TttGameMode.Infection => botSession.Role == TttRole.Infected,
                TttGameMode.Murder => botSession.Role == TttRole.Traitor,
                TttGameMode.Hunter => botSession.Role == TttRole.Hunter,
                TttGameMode.Duel => true,
                _ => false
            };
        }

        internal static bool IsHostileTarget(RoundStateMachine fsm, PlayerSessionState bot, PlayerSessionState candidate)
        {
            if (!candidate.IsAlive || candidate.SteamId == bot.SteamId)
            {
                return false;
            }

            if (bot.Role.IsZeroDamageRole())
            {
                return false;
            }

            if (IsDraugrThrallSteamId(candidate.SteamId))
            {
                return !IsDraugrThrallSteamId(bot.SteamId);
            }

            if (candidate.Role == TttRole.None)
            {
                return false;
            }

            return fsm.ActiveGameMode switch
            {
                TttGameMode.Infection => bot.Role == TttRole.Infected && candidate.Role != TttRole.Infected,
                TttGameMode.Murder => bot.Role == TttRole.Traitor && candidate.Role != TttRole.Traitor,
                TttGameMode.Hunter => bot.Role == TttRole.Hunter && candidate.Role != TttRole.Hunter,
                TttGameMode.Duel => true,
                TttGameMode.ClassicTtt or TttGameMode.JackalHunt =>
                    bot.Role == TttRole.Jackal
                        ? (candidate.Role != TttRole.Jackal && !candidate.Role.IsZeroDamageRole())
                        : bot.Role == TttRole.Traitor
                            ? (candidate.Role != TttRole.Traitor && !candidate.Role.IsZeroDamageRole())
                            : (bot.Role.IsInnocentTeam() &&
                               (candidate.Role == TttRole.Traitor || candidate.Role == TttRole.Jackal)),
                _ => false
            };
        }

        private static PlayerSessionState? FindNearestHostileTarget(
            RoundStateMachine fsm,
            PlayerSessionState bot,
            float bx,
            float by,
            float bz,
            float maxRangeMeters)
        {
            float bestDistSq = maxRangeMeters * maxRangeMeters;
            PlayerSessionState? best = null;

            foreach (PlayerSessionState candidate in fsm.Sessions.Values)
            {
                if (!IsHostileTarget(fsm, bot, candidate))
                {
                    continue;
                }

                float dx = candidate.LastX - bx;
                float dy = candidate.LastY - by;
                float dz = candidate.LastZ - bz;
                float distSq = dx * dx + dy * dy + dz * dz;
                if (distSq <= bestDistSq)
                {
                    bestDistSq = distSq;
                    best = candidate;
                }
            }

            return best;
        }

        private static (string WeaponName, float BaseDamage) ResolveBotMeleeWeapon(TttGameMode mode, TttRole role)
        {
            if (mode == TttGameMode.Infection || role == TttRole.Infected)
            {
                return ("Draugr Claws", 34f);
            }

            if (mode == TttGameMode.Murder && role == TttRole.Traitor)
            {
                return ("Murder Knife", 999f);
            }

            if (mode == TttGameMode.Hunter || role == TttRole.Hunter)
            {
                return ("Runic Assassin Dagger", 45f);
            }

            if (mode == TttGameMode.Duel)
            {
                return ("Viking Crowbar", 30f);
            }

            return ("Viking Crowbar", 25f);
        }

        private List<(float x, float y, float z)> CollectWaypoints(
            RoundStateMachine fsm,
            IReadOnlyList<(float x, float y, float z)>? customWaypoints)
        {
            _waypointScratch.Clear();

            if (customWaypoints != null && customWaypoints.Count > 0)
            {
                for (int i = 0; i < customWaypoints.Count; i++)
                {
                    _waypointScratch.Add(customWaypoints[i]);
                }

                return _waypointScratch;
            }

            if (!fsm.SuppressNetworkCalls && RoundStateMachine.IsValheimAssemblyAvailable())
            {
                TryCollectArenaSpawnsSafe(fsm, _waypointScratch);
            }

            if (_waypointScratch.Count == 0)
            {
                float cx = fsm.Settings.ArenaCenterX;
                float cy = fsm.Settings.ArenaElevationY + 0.5f;
                float cz = fsm.Settings.ArenaCenterZ;
                const float r = 10f;
                _waypointScratch.Add((cx + r, cy, cz));
                _waypointScratch.Add((cx, cy, cz + r));
                _waypointScratch.Add((cx - r, cy, cz));
                _waypointScratch.Add((cx, cy, cz - r));
                _waypointScratch.Add((cx + 6f, cy, cz + 6f));
                _waypointScratch.Add((cx - 6f, cy, cz - 6f));
            }

            return _waypointScratch;
        }

        private void AssignNextTarget(
            BotAgentState agent,
            RoundStateMachine fsm,
            IReadOnlyList<(float x, float y, float z)> waypoints)
        {
            agent.WaypointCursor++;
            agent.PathQueue.Clear();

            float goalX;
            float goalY;
            float goalZ;

            // Periodically walk directly into a Dvergr Traitor Tester chamber (ttt_traitor_check)
            // so solo/dev testers can exercise [E] Tester scans on bots.
            IReadOnlyList<(string Id, float X, float Y, float Z)> testers = fsm.TrapController.GetTesters();
            if (testers != null && testers.Count > 0 && (agent.WaypointCursor % 3) == 0)
            {
                int tIdx = (agent.Index + agent.WaypointCursor) % testers.Count;
                (_, goalX, goalY, goalZ) = testers[tIdx];
                agent.HeadingToTester = true;
            }
            else
            {
                int wpIdx = (agent.WaypointCursor + agent.Index) % waypoints.Count;
                (goalX, goalY, goalZ) = waypoints[wpIdx];
                agent.HeadingToTester = false;
            }

            if (_waypointGraph.NodeCount >= 2)
            {
                int startNode = _waypointGraph.FindNearestNode(agent.PosX, agent.PosY, agent.PosZ);
                int goalNode = _waypointGraph.FindNearestNode(goalX, goalY, goalZ);
                if (startNode >= 0 && goalNode >= 0 && startNode != goalNode)
                {
                    List<int> path = _waypointGraph.FindPath(startNode, goalNode);
                    if (path.Count > 0)
                    {
                        for (int i = 1; i < path.Count; i++)
                        {
                            agent.PathQueue.Add(path[i]);
                        }

                        (float firstX, float firstY, float firstZ) = _waypointGraph.GetNode(path[0]);
                        agent.TargetX = firstX;
                        agent.TargetY = firstY;
                        agent.TargetZ = firstZ;
                        return;
                    }
                }
            }

            agent.TargetX = goalX;
            agent.TargetY = goalY;
            agent.TargetZ = goalZ;
        }

        private static float GetCurrentWorldTime(RoundStateMachine fsm)
        {
            if (fsm == null || !fsm.CanSendNetwork)
            {
                return fsm != null ? fsm.SimulatedWorldTime : 0f;
            }

            return GetValheimWorldTimeSafe();
        }

        // ------------------------------------------------------------------
        // Isolated Unity / Valheim Runtime Helpers (NoInlining for net8.0 tests)
        // ------------------------------------------------------------------

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float GetValheimWorldTimeSafe()
        {
            return ZNet.instance != null ? (float)ZNet.instance.GetTimeSeconds() : 0f;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SubscribeRpcHandlersSafe()
        {
            UnicastRpcBus.OnBotSyncReceived -= ApplyClientBotSync;
            UnicastRpcBus.OnBotSyncReceived += ApplyClientBotSync;
            UnicastRpcBus.OnServerBotHit -= HandleServerBotHitRpc;
            UnicastRpcBus.OnServerBotHit += HandleServerBotHitRpc;
        }

        private void HandleServerBotHitRpc(ulong attackerSteamId, BotHitRequestPacket pkt)
        {
            if (!RoundStateMachine.IsValheimAssemblyAvailable() || !IsValheimServerSafe())
            {
                return;
            }

            ProcessAuthoritativeBotHit(attackerSteamId, pkt, RoundStateMachine.Instance);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsValheimServerSafe()
        {
            return ZNet.instance != null && ZNet.instance.IsServer();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool HasRemotePeersSafe()
        {
            ZNet? znet = ZNet.instance;
            if (znet == null)
            {
                return false;
            }

            List<ZNetPeer>? peers = znet.GetPeers();
            return peers != null && peers.Count > 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendBotSyncAllSafe(IReadOnlyList<BotSyncEntry> entries)
        {
            UnicastRpcBus.SendBotSyncAll(entries);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendStripWeaponToPeerSafe(long peerId, string prefabName)
        {
            UnicastRpcBus.SendStripWeaponToPeer(peerId, prefabName);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CanSpawnUnityAvatarsSafe()
        {
            return RoundStateMachine.IsValheimAssemblyAvailable() &&
                   ZNet.instance != null &&
                   ZNet.instance.IsServer() &&
                   ZNetScene.instance != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TryCollectArenaSpawnsSafe(RoundStateMachine fsm, List<(float x, float y, float z)> dest)
        {
            IReadOnlyList<(float x, float y, float z, float yaw)> spawns = SkyArenaManager.Instance.GetPlayerSpawns();
            if (spawns != null)
            {
                for (int i = 0; i < spawns.Count; i++)
                {
                    dest.Add((spawns[i].x, spawns[i].y, spawns[i].z));
                }
            }

            ArenaDefinition? def = SkyArenaManager.Instance.ActiveArena;
            if (def != null)
            {
                (float cx, float cy, float cz) = SkyArenaManager.Instance.GetArenaCenter();
                for (int i = 0; i < def.WeaponSpawns.Count; i++)
                {
                    LootMarkerDef w = def.WeaponSpawns[i];
                    dest.Add((cx + w.X, cy + w.Y, cz + w.Z));
                }

                for (int i = 0; i < def.Testers.Count; i++)
                {
                    TesterEntityDef t = def.Testers[i];
                    dest.Add((cx + t.X, cy + t.Y, cz + t.Z));
                }
            }

            IReadOnlyList<(string Id, float X, float Y, float Z)> testers = fsm.TrapController.GetTesters();
            if (testers != null)
            {
                for (int i = 0; i < testers.Count; i++)
                {
                    dest.Add((testers[i].X, testers[i].Y, testers[i].Z));
                }
            }

            foreach (PlayerSessionState s in fsm.Sessions.Values)
            {
                if (s.HasTeleportMark)
                {
                    dest.Add((s.TeleportMarkX, s.TeleportMarkY, s.TeleportMarkZ));
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void TriggerAvatarHitFlashSafe(ulong botSteamId)
        {
            if (_avatars.TryGetValue(botSteamId, out object? obj) && obj is TttBotAvatar avatar && avatar != null)
            {
                avatar.TriggerHitFlash();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ApplyClientBotSyncUnitySafe(IReadOnlyList<BotSyncEntry>? entries)
        {
            // Listen/dedicated servers already drive authoritative server avatars directly.
            if (ZNet.instance == null || ZNet.instance.IsServer())
            {
                return;
            }

            if (entries == null || entries.Count == 0)
            {
                DestroyAllClientProxyAvatarsSafe();
                return;
            }

            _clientSyncSeenScratch.Clear();
            for (int i = 0; i < entries.Count; i++)
            {
                BotSyncEntry e = entries[i];
                if (e == null || e.SteamId == 0UL)
                {
                    continue;
                }

                _clientSyncSeenScratch.Add(e.SteamId);
                TttBotAvatar? avatar = null;
                if (_clientProxyAvatars.TryGetValue(e.SteamId, out object? existingObj))
                {
                    avatar = existingObj as TttBotAvatar;
                }

                if (avatar == null)
                {
                    if (!e.IsAlive)
                    {
                        _clientProxyAvatars.Remove(e.SteamId);
                        continue;
                    }

                    var go = new GameObject($"TTT_BotProxy_{e.BotIndex}_{e.Name}");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    avatar = go.AddComponent<TttBotAvatar>();
                    string weaponPrefab = string.IsNullOrWhiteSpace(e.WeaponPrefab)
                        ? BotWeaponPrefabs[Math.Max(0, e.BotIndex - 1) % BotWeaponPrefabs.Length]
                        : e.WeaponPrefab;
                    avatar.Initialize(e.SteamId, e.Name, Math.Max(1, e.BotIndex), weaponPrefab, isClientProxy: true);
                    _clientProxyAvatars[e.SteamId] = avatar;
                }

                if (avatar.gameObject.activeSelf != e.IsAlive)
                {
                    avatar.gameObject.SetActive(e.IsAlive);
                }

                if (e.IsAlive)
                {
                    avatar.SyncTransform(
                        e.PosX,
                        e.PosY,
                        e.PosZ,
                        e.Yaw,
                        e.IsMoving,
                        e.IsCryoSlowed,
                        e.AttackPulse,
                        e.HurtPulse,
                        e.IsDraugrThrall);
                }
            }

            _clientSyncStaleScratch.Clear();
            foreach (ulong sid in _clientProxyAvatars.Keys)
            {
                if (!_clientSyncSeenScratch.Contains(sid))
                {
                    _clientSyncStaleScratch.Add(sid);
                }
            }

            for (int i = 0; i < _clientSyncStaleScratch.Count; i++)
            {
                ulong staleSid = _clientSyncStaleScratch[i];
                if (_clientProxyAvatars.TryGetValue(staleSid, out object? obj) &&
                    obj is TttBotAvatar avatar &&
                    avatar != null &&
                    avatar.gameObject != null)
                {
                    UnityEngine.Object.Destroy(avatar.gameObject);
                }

                _clientProxyAvatars.Remove(staleSid);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void DestroyAllClientProxyAvatarsSafe()
        {
            foreach (object obj in _clientProxyAvatars.Values)
            {
                if (obj is TttBotAvatar avatar && avatar != null && avatar.gameObject != null)
                {
                    UnityEngine.Object.Destroy(avatar.gameObject);
                }
            }

            _clientProxyAvatars.Clear();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void DestroyDraugrThrallClientProxyAvatarsSafe()
        {
            _clientSyncStaleScratch.Clear();
            foreach (ulong sid in _clientProxyAvatars.Keys)
            {
                if (IsDraugrThrallSteamId(sid))
                {
                    _clientSyncStaleScratch.Add(sid);
                }
            }

            for (int i = 0; i < _clientSyncStaleScratch.Count; i++)
            {
                ulong sid = _clientSyncStaleScratch[i];
                if (_clientProxyAvatars.TryGetValue(sid, out object? obj) &&
                    obj is TttBotAvatar avatar &&
                    avatar != null &&
                    avatar.gameObject != null)
                {
                    UnityEngine.Object.Destroy(avatar.gameObject);
                }

                _clientProxyAvatars.Remove(sid);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SpawnOrUpdateAvatarSafe(BotAgentState agent, RoundStateMachine fsm, bool active)
        {
            TttBotAvatar? avatar = null;
            if (_avatars.TryGetValue(agent.SteamId, out object? existingObj))
            {
                avatar = existingObj as TttBotAvatar;
            }

            if (avatar == null)
            {
                if (!active)
                {
                    _avatars.Remove(agent.SteamId);
                    return;
                }

                var go = new GameObject($"TTT_BotAvatar_{agent.Index}_{agent.Name}");
                UnityEngine.Object.DontDestroyOnLoad(go);
                avatar = go.AddComponent<TttBotAvatar>();
                string weaponPrefab = agent.IsDraugrThrall
                    ? TttWeaponIds.DraugrClaws
                    : BotWeaponPrefabs[Math.Max(0, agent.Index - 1) % BotWeaponPrefabs.Length];
                avatar.Initialize(agent.SteamId, agent.Name, agent.Index, weaponPrefab);
                _avatars[agent.SteamId] = avatar;
            }

            if (avatar.gameObject.activeSelf != active)
            {
                avatar.gameObject.SetActive(active);
            }

            if (active)
            {
                bool isMoving = agent.WaitTimer <= 0.001f;
                float now = GetCurrentWorldTime(fsm);
                bool isCryoSlowed = fsm.TryGetSession(agent.SteamId, out PlayerSessionState s) && s.CryoSlowUntil > now;
                avatar.SyncTransform(
                    agent.PosX,
                    agent.PosY,
                    agent.PosZ,
                    agent.Yaw,
                    isMoving,
                    isCryoSlowed,
                    agent.AttackPulse,
                    agent.HurtPulse,
                    agent.IsDraugrThrall);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void DestroyAvatarSafe(ulong botSteamId)
        {
            if (_avatars.TryGetValue(botSteamId, out object? obj) &&
                obj is TttBotAvatar avatar &&
                avatar != null &&
                avatar.gameObject != null)
            {
                UnityEngine.Object.Destroy(avatar.gameObject);
            }

            _avatars.Remove(botSteamId);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SetAvatarActiveSafe(ulong botSteamId, bool active)
        {
            if (_avatars.TryGetValue(botSteamId, out object? obj) && obj is TttBotAvatar avatar && avatar != null)
            {
                avatar.gameObject.SetActive(active);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void DestroyAllAvatarsSafe()
        {
            foreach (object obj in _avatars.Values)
            {
                if (obj is TttBotAvatar avatar && avatar != null && avatar.gameObject != null)
                {
                    UnityEngine.Object.Destroy(avatar.gameObject);
                }
            }

            _avatars.Clear();
        }
    }

    /// <summary>
    /// Physical Viking humanoid stand-in avatar for TTT bots. Implements Valheim 1.0 IDestructible and
    /// all 3 Hoverable interface methods so players can aim, inspect health brackets, shoot headshots,
    /// backstab, and trigger genuine RoundStateMachine.HandlePlayerDeath -> TTT_Corpse + DNA.
    /// </summary>
    public sealed class TttBotAvatar : MonoBehaviour, IDestructible, Hoverable
    {
        public static readonly List<TttBotAvatar> ActiveAvatars = new List<TttBotAvatar>();

        private const float AttackSwingDurationSeconds = 0.32f;
        private const float FlinchDurationSeconds = 0.18f;

        private static Material? _skinMat;
        private static Material? _ironMat;
        private static Material? _leatherMat;
        private static Material? _hitFlashMat;
        private static Material? _cryoMat;
        private static Material? _draugrMat;
        private static Material[]? _tunicPalette;

        private ulong _botSteamId;
        private string _botName = "Bot";
        private Transform? _torsoTransform;
        private Transform? _leftLeg;
        private Transform? _rightLeg;
        private Transform? _leftArm;
        private Transform? _rightArm;
        private Renderer? _torsoRenderer;
        private Renderer? _leftArmRenderer;
        private Renderer? _rightArmRenderer;
        private Material? _baseTunicMat;
        private Vector3 _targetPos;
        private float _targetYaw;
        private bool _hasTargetTransform;
        private bool _hasGroundedSample;
        private Vector3 _lastRawSyncPos;
        private float _lastGroundedY;
        private float _walkCycle;
        private float _hitFlashTimer;
        private float _attackSwingTimer;
        private float _flinchTimer;
        private byte _lastAttackPulse;
        private byte _lastHurtPulse;
        private bool _isMoving;
        private bool _isCryoSlowed;
        private bool _isDraugrThrall;
        private bool _isClientProxy;

        public ulong BotSteamId => _botSteamId;
        public string BotName => _botName;
        public bool IsClientProxy => _isClientProxy;

        private void OnEnable()
        {
            if (!ActiveAvatars.Contains(this))
            {
                ActiveAvatars.Add(this);
            }
        }

        private void OnDisable()
        {
            ActiveAvatars.Remove(this);
        }

        public void Initialize(ulong botSteamId, string botName, int botIndex, string weaponPrefabName, bool isClientProxy = false)
        {
            _botSteamId = botSteamId;
            _botName = string.IsNullOrWhiteSpace(botName) ? $"Bot {botIndex}" : botName;
            _isClientProxy = isClientProxy;

            int charLayer = LayerMask.NameToLayer("character");
            if (charLayer >= 0)
            {
                gameObject.layer = charLayer;
            }

            CapsuleCollider col = gameObject.GetComponent<CapsuleCollider>() ?? gameObject.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, 0.95f, 0f);
            col.radius = 0.36f;
            col.height = 1.9f;
            col.isTrigger = false;

            BuildVikingVisuals(botIndex, weaponPrefabName, charLayer);
        }

        public void SyncTransform(
            float x,
            float y,
            float z,
            float yaw,
            bool isMoving,
            bool isCryoSlowed = false,
            byte attackPulse = 0,
            byte hurtPulse = 0,
            bool isDraugrThrall = false)
        {
            _isMoving = isMoving;
            _isCryoSlowed = isCryoSlowed;
            _isDraugrThrall = isDraugrThrall;

            if (_hasTargetTransform)
            {
                if (attackPulse != _lastAttackPulse)
                {
                    _attackSwingTimer = AttackSwingDurationSeconds;
                }

                if (hurtPulse != _lastHurtPulse)
                {
                    TriggerHitFlash();
                    _flinchTimer = FlinchDurationSeconds;
                }
            }

            _lastAttackPulse = attackPulse;
            _lastHurtPulse = hurtPulse;

            // Skip downward Physics.Raycast when (x, y, z) moved < 0.01m.
            Vector3 raw = new Vector3(x, y, z);
            if (!_hasGroundedSample || (raw - _lastRawSyncPos).sqrMagnitude >= 0.0001f)
            {
                if (Physics.Raycast(raw + Vector3.up * 1.4f, Vector3.down, out RaycastHit hit, 3.0f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    _lastGroundedY = hit.point.y;
                }
                else
                {
                    _lastGroundedY = y;
                }

                _lastRawSyncPos = raw;
                _hasGroundedSample = true;
            }

            _targetPos = new Vector3(x, _lastGroundedY, z);
            _targetYaw = yaw;

            if (!_hasTargetTransform)
            {
                transform.position = _targetPos;
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                _hasTargetTransform = true;
            }

            if (_hitFlashTimer <= 0f)
            {
                ApplyCurrentTunicMaterial();
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            if (_hasTargetTransform)
            {
                Vector3 delta = _targetPos - transform.position;
                if (delta.sqrMagnitude > 36f)
                {
                    transform.position = _targetPos;
                }
                else
                {
                    float posLerp = 1f - Mathf.Exp(-14f * dt);
                    transform.position = Vector3.Lerp(transform.position, _targetPos, posLerp);
                }

                Quaternion targetRot = Quaternion.Euler(0f, _targetYaw, 0f);
                float rotLerp = 1f - Mathf.Exp(-16f * dt);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, rotLerp);
            }

            float walkCadence = _isCryoSlowed ? 3.75f : 7.5f;
            float swing = 0f;
            if (_isMoving)
            {
                _walkCycle += dt * walkCadence;
                swing = Mathf.Sin(_walkCycle) * 26f;
                if (_leftLeg != null) _leftLeg.localRotation = Quaternion.Euler(swing, 0f, 0f);
                if (_rightLeg != null) _rightLeg.localRotation = Quaternion.Euler(-swing, 0f, 0f);
                if (_leftArm != null) _leftArm.localRotation = Quaternion.Euler(-swing * 0.65f, 0f, 0f);
            }
            else
            {
                if (_leftLeg != null) _leftLeg.localRotation = Quaternion.identity;
                if (_rightLeg != null) _rightLeg.localRotation = Quaternion.identity;
                if (_leftArm != null) _leftArm.localRotation = Quaternion.identity;
            }

            if (_attackSwingTimer > 0f)
            {
                _attackSwingTimer = Mathf.Max(0f, _attackSwingTimer - dt);
                float progress = 1f - (_attackSwingTimer / AttackSwingDurationSeconds);
                float chopPitch = -20f - Mathf.Sin(progress * Mathf.PI) * 95f;
                if (_rightArm != null) _rightArm.localRotation = Quaternion.Euler(chopPitch, 0f, 0f);
            }
            else if (_rightArm != null)
            {
                _rightArm.localRotation = _isMoving
                    ? Quaternion.Euler(swing * 0.35f - 20f, 0f, 0f)
                    : Quaternion.Euler(-20f, 0f, 0f);
            }

            if (_flinchTimer > 0f)
            {
                _flinchTimer = Mathf.Max(0f, _flinchTimer - dt);
                float flinchFactor = _flinchTimer / FlinchDurationSeconds;
                if (_torsoTransform != null)
                {
                    _torsoTransform.localRotation = Quaternion.Euler(-18f * flinchFactor, 0f, 0f);
                }
            }
            else if (_torsoTransform != null)
            {
                _torsoTransform.localRotation = Quaternion.identity;
            }

            if (_hitFlashTimer > 0f)
            {
                _hitFlashTimer -= dt;
                if (_hitFlashTimer <= 0f)
                {
                    ApplyCurrentTunicMaterial();
                }
            }
        }

        private void ApplyCurrentTunicMaterial()
        {
            Material? target = _isCryoSlowed && _cryoMat != null
                ? _cryoMat
                : (_isDraugrThrall && _draugrMat != null ? _draugrMat : _baseTunicMat);
            if (target == null)
            {
                return;
            }

            if (_torsoRenderer != null) _torsoRenderer.sharedMaterial = target;
            if (_leftArmRenderer != null) _leftArmRenderer.sharedMaterial = target;
            if (_rightArmRenderer != null) _rightArmRenderer.sharedMaterial = target;
        }

        public void TriggerHitFlash()
        {
            if (_hitFlashMat != null)
            {
                if (_torsoRenderer != null) _torsoRenderer.sharedMaterial = _hitFlashMat;
                if (_leftArmRenderer != null) _leftArmRenderer.sharedMaterial = _hitFlashMat;
                if (_rightArmRenderer != null) _rightArmRenderer.sharedMaterial = _hitFlashMat;
                _hitFlashTimer = 0.16f;
                _flinchTimer = FlinchDurationSeconds;
            }
        }

        public DestructibleType GetDestructibleType() => DestructibleType.Character;

        public void Damage(HitData hit)
        {
            if (hit == null || ZNet.instance == null)
            {
                return;
            }

            float rawDamage = hit.GetTotalDamage();
            if (float.IsNaN(rawDamage) || float.IsInfinity(rawDamage) || rawDamage <= 0f)
            {
                return;
            }

            // Remote client proxy: forward hit ray to server via TTT_BotHit for authoritative validation.
            if (!ZNet.instance.IsServer())
            {
                Player? local = Player.m_localPlayer;
                if (local == null)
                {
                    return;
                }

                if (hit.m_attacker != ZDOID.None && hit.m_attacker != local.GetZDOID())
                {
                    return;
                }

                string clientWeapon = hit.m_ranged ? "Ranged Shot" : "Melee";
                ItemDrop.ItemData? curWpn = local.GetCurrentWeapon();
                if (curWpn?.m_shared != null && !string.IsNullOrWhiteSpace(curWpn.m_shared.m_name))
                {
                    clientWeapon = curWpn.m_shared.m_name;
                }

                Vector3 origin = local.GetEyePoint();
                Vector3 dir = hit.m_dir.sqrMagnitude > 1e-6f
                    ? hit.m_dir.normalized
                    : (hit.m_point - origin).normalized;

                TriggerHitFlash();
                UnicastRpcBus.SendBotHitToServer(new BotHitRequestPacket
                {
                    BotSteamId = _botSteamId,
                    RawDamage = rawDamage,
                    IsRanged = hit.m_ranged,
                    OriginX = origin.x,
                    OriginY = origin.y,
                    OriginZ = origin.z,
                    DirX = dir.x,
                    DirY = dir.y,
                    DirZ = dir.z,
                    HitX = hit.m_point.x,
                    HitY = hit.m_point.y,
                    HitZ = hit.m_point.z,
                    WeaponName = clientWeapon
                });
                return;
            }

            RoundStateMachine fsm = RoundStateMachine.Instance;
            if (fsm.CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            ulong killerSteamId = 0UL;
            Player? attackerPlayer = null;
            string weaponName = hit.m_ranged ? "Ranged Shot" : "Melee";
            bool isListenHost = RoundStateMachine.IsListenHostActiveSafe();

            if (hit.m_attacker != ZDOID.None)
            {
                List<Player> players = Player.GetAllPlayers();
                if (players != null)
                {
                    for (int i = 0; i < players.Count; i++)
                    {
                        Player p = players[i];
                        if (p != null && p.GetZDOID() == hit.m_attacker)
                        {
                            attackerPlayer = p;
                            long ownerPeer = (isListenHost && p == Player.m_localPlayer && ZRoutedRpc.instance != null)
                                ? ZRoutedRpc.instance.GetServerPeerID()
                                : p.GetOwner();
                            if (fsm.TryGetSessionByPeer(ownerPeer, out PlayerSessionState found))
                            {
                                killerSteamId = found.SteamId;
                            }

                            ItemDrop.ItemData? wpn = p.GetCurrentWeapon();
                            if (wpn?.m_shared != null && !string.IsNullOrWhiteSpace(wpn.m_shared.m_name))
                            {
                                weaponName = wpn.m_shared.m_name;
                            }
                            break;
                        }
                    }
                }
            }

            Vector3 serverOrigin = attackerPlayer != null
                ? attackerPlayer.GetEyePoint()
                : (hit.m_point - hit.m_dir);
            Vector3 serverDir = hit.m_dir.sqrMagnitude > 1e-6f
                ? hit.m_dir.normalized
                : (hit.m_point - serverOrigin).normalized;

            var serverPkt = new BotHitRequestPacket
            {
                BotSteamId = _botSteamId,
                RawDamage = rawDamage,
                IsRanged = hit.m_ranged,
                OriginX = serverOrigin.x,
                OriginY = serverOrigin.y,
                OriginZ = serverOrigin.z,
                DirX = serverDir.x,
                DirY = serverDir.y,
                DirZ = serverDir.z,
                HitX = hit.m_point.x,
                HitY = hit.m_point.y,
                HitZ = hit.m_point.z,
                WeaponName = weaponName
            };

            TttBotManager.Instance.ProcessAuthoritativeBotHit(killerSteamId, serverPkt, fsm);
        }

        public string GetHoverText()
        {
            if (RoundStateMachine.Instance.TryGetSession(_botSteamId, out PlayerSessionState s) && s.IsAlive)
            {
                float pct = (s.ShadowHp / TttConstants.NormalizedMaxHp) * 100f;
                string bracket = pct >= 90f ? "<color=#4CFF4C>Healthy</color>"
                    : pct >= 70f ? "<color=#B8FF4C>Hurt</color>"
                    : pct >= 45f ? "<color=#FFD24C>Wounded</color>"
                    : pct >= 20f ? "<color=#FF7A33>Badly Wounded</color>"
                    : "<color=#FF3333>Near Death</color>";
                return $"{_botName}\n{bracket}";
            }

            return _botName;
        }

        public string GetHoverName() => _botName;

        public float GetHoverOffset() => 1.8f;

        private void BuildVikingVisuals(int botIndex, string weaponPrefabName, int charLayer)
        {
            EnsureSharedMaterials();
            Material tunicMat = _tunicPalette![(botIndex - 1) % _tunicPalette.Length];
            _baseTunicMat = tunicMat;

            // Torso
            GameObject torso = CreateVisualPart("Torso", PrimitiveType.Capsule, new Vector3(0f, 1.05f, 0f), new Vector3(0.46f, 0.42f, 0.30f), tunicMat, charLayer);
            _torsoTransform = torso.transform;
            _torsoRenderer = torso.GetComponent<Renderer>();

            // Head + Viking iron helmet
            CreateVisualPart("Head", PrimitiveType.Sphere, new Vector3(0f, 1.62f, 0f), new Vector3(0.30f, 0.32f, 0.30f), _skinMat!, charLayer);
            CreateVisualPart("Helmet", PrimitiveType.Sphere, new Vector3(0f, 1.70f, 0f), new Vector3(0.34f, 0.22f, 0.34f), _ironMat!, charLayer);

            // Legs
            GameObject leftLeg = CreateVisualPart("LeftLeg", PrimitiveType.Cylinder, new Vector3(-0.14f, 0.36f, 0f), new Vector3(0.15f, 0.36f, 0.15f), _leatherMat!, charLayer);
            GameObject rightLeg = CreateVisualPart("RightLeg", PrimitiveType.Cylinder, new Vector3(0.14f, 0.36f, 0f), new Vector3(0.15f, 0.36f, 0.15f), _leatherMat!, charLayer);
            _leftLeg = leftLeg.transform;
            _rightLeg = rightLeg.transform;

            // Arms
            GameObject leftArm = CreateVisualPart("LeftArm", PrimitiveType.Cylinder, new Vector3(-0.31f, 1.08f, 0f), new Vector3(0.12f, 0.34f, 0.12f), tunicMat, charLayer);
            GameObject rightArm = CreateVisualPart("RightArm", PrimitiveType.Cylinder, new Vector3(0.31f, 1.08f, 0f), new Vector3(0.12f, 0.34f, 0.12f), tunicMat, charLayer);
            _leftArm = leftArm.transform;
            _rightArm = rightArm.transform;
            _leftArmRenderer = leftArm.GetComponent<Renderer>();
            _rightArmRenderer = rightArm.GetComponent<Renderer>();

            // Attach visible held TTT weapon prop to right hand (stripped of ZNetView/ItemDrop/physics)
            AttachHeldWeaponProp(rightArm.transform, weaponPrefabName);
        }

        private GameObject CreateVisualPart(
            string name,
            PrimitiveType primitive,
            Vector3 localPos,
            Vector3 localScale,
            Material mat,
            int layer)
        {
            GameObject part = GameObject.CreatePrimitive(primitive);
            part.name = name;
            part.transform.SetParent(transform, worldPositionStays: false);
            part.transform.localPosition = localPos;
            part.transform.localScale = localScale;
            if (layer >= 0)
            {
                part.layer = layer;
            }

            Collider? col = part.GetComponent<Collider>();
            if (col != null)
            {
                DestroyImmediate(col);
            }

            Renderer? r = part.GetComponent<Renderer>();
            if (r != null)
            {
                r.sharedMaterial = mat;
            }

            return part;
        }

        private static void AttachHeldWeaponProp(Transform handParent, string weaponPrefabName)
        {
            if (handParent == null || ObjectDB.instance == null || string.IsNullOrWhiteSpace(weaponPrefabName))
            {
                return;
            }

            GameObject? prefab = ObjectDB.instance.GetItemPrefab(weaponPrefabName)
                                 ?? ObjectDB.instance.GetItemPrefab("TTT_Crowbar");
            if (prefab == null)
            {
                return;
            }

            Transform? attachChild = prefab.transform.Find("attach");
            GameObject sourceObj = attachChild != null ? attachChild.gameObject : prefab;
            GameObject prop = Instantiate(sourceObj, handParent);
            prop.name = $"HeldProp_{weaponPrefabName}";
            if (attachChild != null)
            {
                prop.transform.localPosition = new Vector3(0f, -0.34f, 0.14f);
                prop.transform.localRotation = Quaternion.Euler(85f, 0f, 0f);
                prop.transform.localScale = Vector3.one * 0.90f;
            }
            else
            {
                prop.transform.localPosition = new Vector3(0f, -0.35f, 0.28f);
                prop.transform.localRotation = Quaternion.Euler(75f, 0f, 0f);
                prop.transform.localScale = Vector3.one * 0.85f;
            }

            // Strip all gameplay, network, and physics components immediately so prop is purely visual.
            StripComponentAll<ZNetView>(prop);
            StripComponentAll<ItemDrop>(prop);
            StripComponentAll<Rigidbody>(prop);
            StripComponentAll<Collider>(prop);
            StripComponentAll<ParticleSystem>(prop);
            StripComponentAll<Light>(prop);
        }

        private static void StripComponentAll<T>(GameObject root) where T : Component
        {
            T[] comps = root.GetComponentsInChildren<T>(includeInactive: true);
            for (int i = 0; i < comps.Length; i++)
            {
                if (comps[i] != null)
                {
                    DestroyImmediate(comps[i]);
                }
            }
        }

        private static void EnsureSharedMaterials()
        {
            if (_skinMat != null)
            {
                return;
            }

            Shader? shader = Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
            _skinMat = CreateMat(shader, new Color(0.84f, 0.68f, 0.56f, 1f));
            _ironMat = CreateMat(shader, new Color(0.55f, 0.58f, 0.62f, 1f));
            _leatherMat = CreateMat(shader, new Color(0.32f, 0.22f, 0.14f, 1f));
            _hitFlashMat = CreateMat(shader, new Color(0.95f, 0.2f, 0.2f, 1f));
            _cryoMat = CreateMat(shader, new Color(0.32f, 0.85f, 0.98f, 1f));
            _draugrMat = CreateMat(shader, new Color(0.18f, 0.56f, 0.28f, 1f));
            _tunicPalette = new[]
            {
                CreateMat(shader, new Color(0.26f, 0.38f, 0.52f, 1f)),
                CreateMat(shader, new Color(0.48f, 0.25f, 0.22f, 1f)),
                CreateMat(shader, new Color(0.24f, 0.44f, 0.28f, 1f)),
                CreateMat(shader, new Color(0.46f, 0.36f, 0.20f, 1f)),
                CreateMat(shader, new Color(0.36f, 0.26f, 0.46f, 1f))
            };
        }

        private static Material CreateMat(Shader? shader, Color color)
        {
            Material m = shader != null ? new Material(shader) : new Material(Shader.Find("Hidden/Internal-Colored"));
            m.color = color;
            return m;
        }
    }
}
