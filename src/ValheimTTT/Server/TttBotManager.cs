using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using ValheimTTT.Arena;
using ValheimTTT.Core;

namespace ValheimTTT.Server
{
    /// <summary>
    /// Server-authoritative bot spawner and waypoint runner for solo/dev testing via /ttt_bots.
    /// Creates synthetic PlayerSessionState entries (IsBot = true) in RoundStateMachine and, when running
    /// inside Unity/Valheim, spawns physical Viking stand-in avatars (TttBotAvatar) that patrol arena
    /// waypoints, step into Dvergr Tester chambers, receive weapon/C4/trap damage, and produce real
    /// TTT_Corpse entities with authentic killer DNA on death.
    /// </summary>
    public sealed class TttBotManager
    {
        public const ulong BotSteamIdPrefix = 0xB070_0000_0000_0000UL;
        public const int MaxBots = 15;
        private const long BotPeerIdBase = -0x00B0_7000L;
        private const float DefaultMoveSpeed = 3.2f;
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
        }

        public static TttBotManager Instance { get; } = new TttBotManager();

        private readonly Dictionary<ulong, BotAgentState> _bots = new Dictionary<ulong, BotAgentState>();
        private readonly List<ulong> _botOrder = new List<ulong>();
        private readonly Dictionary<ulong, object> _avatars = new Dictionary<ulong, object>();
        private readonly List<(float x, float y, float z)> _waypointScratch = new List<(float, float, float)>(24);

        public int ActiveBotCount => _bots.Count;
        public Func<IReadOnlyList<(float x, float y, float z)>>? MurderShardPositionsProvider { get; set; }
        public event Action<ulong, float, float, float>? OnBotCrossedShardPosition;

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
            int clamped = Math.Max(0, Math.Min(MaxBots, count));

            ClearBots(fsm);
            if (clamped == 0)
            {
                return 0;
            }

            List<(float x, float y, float z)> waypoints = CollectWaypoints(fsm, customWaypoints: null);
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
                    SpawnOrUpdateAvatarSafe(agent, active: true);
                }
            }

            return clamped;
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

            _bots.Clear();
            _botOrder.Clear();
        }

        public void Tick(float dt, RoundStateMachine? ownerFsm = null)
        {
            TickInternal(dt, ownerFsm ?? RoundStateMachine.Instance, customWaypoints: null);
        }

        public void OnBotKilled(ulong botSteamId)
        {
            if (_avatars.ContainsKey(botSteamId) && RoundStateMachine.IsValheimAssemblyAvailable())
            {
                SetAvatarActiveSafe(botSteamId, active: false);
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

            if (RoundStateMachine.IsValheimAssemblyAvailable() && CanSpawnUnityAvatarsSafe())
            {
                SpawnOrUpdateAvatarSafe(agent, active: true);
            }
        }

        public void OnRoundResetToLiving(RoundStateMachine? ownerFsm = null)
        {
            if (_bots.Count == 0)
            {
                return;
            }

            RoundStateMachine fsm = ownerFsm ?? RoundStateMachine.Instance;
            List<(float x, float y, float z)> waypoints = CollectWaypoints(fsm, customWaypoints: null);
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
                AssignNextTarget(agent, fsm, waypoints);

                if (fsm.TryGetSession(sid, out PlayerSessionState session))
                {
                    session.LastX = sx;
                    session.LastY = sy;
                    session.LastZ = sz;
                    session.LastSafeArenaX = sx;
                    session.LastSafeArenaY = sy;
                    session.LastSafeArenaZ = sz;
                }

                if (canUseUnity)
                {
                    SpawnOrUpdateAvatarSafe(agent, active: true);
                }
            }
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
            List<(float x, float y, float z)> waypoints = CollectWaypoints(fsm, customWaypoints);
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

                float baseSpeed = fsm.Settings.BotMoveSpeed > 0f ? fsm.Settings.BotMoveSpeed : agent.MoveSpeed;
                float speedMult = 1.0f;
                if (session.Role == TttRole.Infected)
                {
                    speedMult *= 1.25f;
                }
                if ((fsm.ActiveMutators & RoundMutator.SpeedHaste) != 0)
                {
                    speedMult *= 1.4f;
                }
                float effectiveSpeed = baseSpeed * speedMult;

                bool pursuedCombatTarget = false;
                if (isActivePhase && ShouldBotEngageCombat(fsm, session))
                {
                    PlayerSessionState? hostile = FindNearestHostileTarget(fsm, session, agent.PosX, agent.PosY, agent.PosZ, CombatAggroRangeMeters);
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
                            (string weaponName, float baseDmg) = ResolveBotMeleeWeapon(fsm.ActiveGameMode, session.Role);
                            float scaledDmg = baseDmg * Math.Max(0.25f, fsm.Settings.WeaponDamageMultiplier);
                            fsm.ApplyServerHazardDamage(hostile.SteamId, scaledDmg, session.SteamId, weaponName);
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
                            agent.WaitTimer = agent.HeadingToTester ? TesterPauseSeconds : RegularWaypointPauseSeconds;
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
                    SpawnOrUpdateAvatarSafe(agent, active: true);
                }
            }
        }

        internal static bool ShouldBotEngageCombat(RoundStateMachine fsm, PlayerSessionState botSession)
        {
            if (fsm == null || botSession == null || !botSession.IsAlive || botSession.Role == TttRole.None)
            {
                return false;
            }

            return fsm.ActiveGameMode switch
            {
                TttGameMode.ClassicTtt => fsm.Settings.BotCombatInClassic && botSession.Role != TttRole.Jester,
                TttGameMode.Infection => botSession.Role == TttRole.Infected,
                TttGameMode.Murder => botSession.Role == TttRole.Traitor,
                TttGameMode.Hunter => botSession.Role == TttRole.Hunter,
                TttGameMode.Duel => true,
                _ => false
            };
        }

        private static bool IsHostileTarget(RoundStateMachine fsm, PlayerSessionState bot, PlayerSessionState candidate)
        {
            if (!candidate.IsAlive || candidate.SteamId == bot.SteamId || candidate.Role == TttRole.None)
            {
                return false;
            }

            return fsm.ActiveGameMode switch
            {
                TttGameMode.Infection => bot.Role == TttRole.Infected && candidate.Role != TttRole.Infected,
                TttGameMode.Murder => bot.Role == TttRole.Traitor && candidate.Role != TttRole.Traitor,
                TttGameMode.Hunter => bot.Role == TttRole.Hunter && candidate.Role != TttRole.Hunter,
                TttGameMode.Duel => true,
                TttGameMode.ClassicTtt => bot.Role == TttRole.Traitor
                    ? (candidate.Role != TttRole.Traitor && candidate.Role != TttRole.Jester)
                    : (bot.Role.IsInnocentTeam() && candidate.Role == TttRole.Traitor),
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
                return ("Murder Knife", 100f);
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
                TryCollectArenaSpawnsSafe(_waypointScratch);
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

        private static void AssignNextTarget(
            BotAgentState agent,
            RoundStateMachine fsm,
            IReadOnlyList<(float x, float y, float z)> waypoints)
        {
            agent.WaypointCursor++;

            // Periodically walk directly into a Dvergr Traitor Tester chamber (ttt_traitor_check)
            // so solo/dev testers can exercise [E] Tester scans on bots.
            IReadOnlyList<(string Id, float X, float Y, float Z)> testers = fsm.TrapController.GetTesters();
            if (testers != null && testers.Count > 0 && (agent.WaypointCursor % 3) == 0)
            {
                int tIdx = (agent.Index + agent.WaypointCursor) % testers.Count;
                (_, float tx, float ty, float tz) = testers[tIdx];
                agent.TargetX = tx;
                agent.TargetY = ty;
                agent.TargetZ = tz;
                agent.HeadingToTester = true;
                return;
            }

            int wpIdx = (agent.WaypointCursor + agent.Index) % waypoints.Count;
            (float wx, float wy, float wz) = waypoints[wpIdx];
            agent.TargetX = wx;
            agent.TargetY = wy;
            agent.TargetZ = wz;
            agent.HeadingToTester = false;
        }

        // ------------------------------------------------------------------
        // Isolated Unity / Valheim Runtime Helpers (NoInlining for net8.0 tests)
        // ------------------------------------------------------------------

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CanSpawnUnityAvatarsSafe()
        {
            return RoundStateMachine.IsValheimAssemblyAvailable() &&
                   ZNet.instance != null &&
                   ZNet.instance.IsServer() &&
                   ZNetScene.instance != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TryCollectArenaSpawnsSafe(List<(float x, float y, float z)> dest)
        {
            IReadOnlyList<(float x, float y, float z, float yaw)> spawns = SkyArenaManager.Instance.GetPlayerSpawns();
            if (spawns == null)
            {
                return;
            }

            for (int i = 0; i < spawns.Count; i++)
            {
                dest.Add((spawns[i].x, spawns[i].y, spawns[i].z));
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SpawnOrUpdateAvatarSafe(BotAgentState agent, bool active)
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
                string weaponPrefab = BotWeaponPrefabs[(agent.Index - 1) % BotWeaponPrefabs.Length];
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
                avatar.SyncTransform(agent.PosX, agent.PosY, agent.PosZ, agent.Yaw, isMoving);
            }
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
        private static Material? _skinMat;
        private static Material? _ironMat;
        private static Material? _leatherMat;
        private static Material? _hitFlashMat;
        private static Material[]? _tunicPalette;

        private ulong _botSteamId;
        private string _botName = "Bot";
        private Transform? _leftLeg;
        private Transform? _rightLeg;
        private Transform? _leftArm;
        private Transform? _rightArm;
        private Renderer? _torsoRenderer;
        private Material? _baseTunicMat;
        private float _walkCycle;
        private float _hitFlashTimer;
        private bool _isMoving;

        public ulong BotSteamId => _botSteamId;
        public string BotName => _botName;

        public void Initialize(ulong botSteamId, string botName, int botIndex, string weaponPrefabName)
        {
            _botSteamId = botSteamId;
            _botName = string.IsNullOrWhiteSpace(botName) ? $"Bot {botIndex}" : botName;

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

        public void SyncTransform(float x, float y, float z, float yaw, bool isMoving)
        {
            _isMoving = isMoving;

            // Snap to arena floor below if solid geometry exists nearby so boots stay planted cleanly.
            Vector3 desired = new Vector3(x, y, z);
            if (Physics.Raycast(desired + Vector3.up * 1.4f, Vector3.down, out RaycastHit hit, 3.0f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                desired.y = hit.point.y;
            }

            transform.position = desired;
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        private void Update()
        {
            if (_isMoving)
            {
                _walkCycle += Time.deltaTime * 7.5f;
                float swing = Mathf.Sin(_walkCycle) * 26f;
                if (_leftLeg != null) _leftLeg.localRotation = Quaternion.Euler(swing, 0f, 0f);
                if (_rightLeg != null) _rightLeg.localRotation = Quaternion.Euler(-swing, 0f, 0f);
                if (_leftArm != null) _leftArm.localRotation = Quaternion.Euler(-swing * 0.65f, 0f, 0f);
                if (_rightArm != null) _rightArm.localRotation = Quaternion.Euler(swing * 0.35f - 20f, 0f, 0f);
            }
            else
            {
                if (_leftLeg != null) _leftLeg.localRotation = Quaternion.identity;
                if (_rightLeg != null) _rightLeg.localRotation = Quaternion.identity;
                if (_leftArm != null) _leftArm.localRotation = Quaternion.identity;
                if (_rightArm != null) _rightArm.localRotation = Quaternion.Euler(-20f, 0f, 0f);
            }

            if (_hitFlashTimer > 0f)
            {
                _hitFlashTimer -= Time.deltaTime;
                if (_hitFlashTimer <= 0f && _torsoRenderer != null && _baseTunicMat != null)
                {
                    _torsoRenderer.sharedMaterial = _baseTunicMat;
                }
            }
        }

        public DestructibleType GetDestructibleType() => DestructibleType.Character;

        public void Damage(HitData hit)
        {
            if (hit == null || ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            RoundStateMachine fsm = RoundStateMachine.Instance;
            if (fsm.CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            if (!fsm.TryGetSession(_botSteamId, out PlayerSessionState botSession) || !botSession.IsAlive)
            {
                return;
            }

            ulong killerSteamId = 0UL;
            PlayerSessionState? attackerSession = null;
            Player? attackerPlayer = null;
            string weaponName = hit.m_ranged ? "Ranged Shot" : "Melee";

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
                            long ownerPeer = (!ZNet.instance.IsDedicated() && p == Player.m_localPlayer && ZRoutedRpc.instance != null)
                                ? ZRoutedRpc.instance.GetServerPeerID()
                                : p.GetOwner();
                            if (fsm.TryGetSessionByPeer(ownerPeer, out PlayerSessionState found))
                            {
                                attackerSession = found;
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

            // Jester deals 0 damage to bots; Infected cannot damage fellow Infected or use ranged attacks.
            if (attackerSession != null &&
                (attackerSession.Role == TttRole.Jester ||
                 ValheimTTT.Network.HandleRoutedRpcFirewall.IsBlockedInfectedFriendlyFire(attackerSession.Role, botSession.Role) ||
                 ValheimTTT.Network.HandleRoutedRpcFirewall.IsBlockedInfectedRangedAttack(attackerSession.Role, hit.m_ranged)))
            {
                return;
            }

            float rawDamage = hit.GetTotalDamage();
            if (float.IsNaN(rawDamage) || float.IsInfinity(rawDamage) || rawDamage <= 0f)
            {
                return;
            }

            // Valheim 1.0 ranged headshot check against bot head point (Y + 1.62m <= 0.28m -> configurable HeadshotMultiplier).
            Vector3 headPoint = transform.position + Vector3.up * 1.62f;
            if (hit.m_ranged && Vector3.Distance(hit.m_point, headPoint) <= TttConstants.HeadshotRadiusMeters)
            {
                rawDamage *= fsm.Settings.HeadshotMultiplier;
            }
            else if (!hit.m_ranged &&
                     attackerSession != null &&
                     attackerSession.HasAssassinDagger &&
                     attackerPlayer != null)
            {
                Vector3 toAttacker = attackerPlayer.transform.position - transform.position;
                toAttacker.y = 0f;
                if (toAttacker.sqrMagnitude > 0.0001f &&
                    Vector3.Dot(transform.forward, toAttacker.normalized) < TttConstants.BackstabDotThreshold)
                {
                    rawDamage = TttConstants.BackstabDamage;
                    attackerSession.HasAssassinDagger = false;
                    weaponName = "Runic Assassin Dagger";
                }
            }

            if (_torsoRenderer != null && _hitFlashMat != null)
            {
                _torsoRenderer.sharedMaterial = _hitFlashMat;
                _hitFlashTimer = 0.16f;
            }

            fsm.ApplyAuthoritativeBotDamage(_botSteamId, rawDamage, killerSteamId, weaponName);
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

            GameObject prop = Instantiate(prefab, handParent);
            prop.name = $"HeldProp_{weaponPrefabName}";
            prop.transform.localPosition = new Vector3(0f, -0.35f, 0.28f);
            prop.transform.localRotation = Quaternion.Euler(75f, 0f, 0f);
            prop.transform.localScale = Vector3.one * 0.85f;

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
