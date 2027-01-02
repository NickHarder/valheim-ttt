using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Arena;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.UI;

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
            Build(rawNodes, edgeValidator: null);
        }

        public void Build(
            IReadOnlyList<(float x, float y, float z)>? rawNodes,
            Func<float, float, float, float, float, float, bool>? edgeValidator)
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
            const float maxStairHorizSq = 12.0f * 12.0f;
            const float maxStairVerticalDelta = 6.0f;
            int baseCount = _nodes.Count;
            for (int i = 0; i < baseCount; i++)
            {
                for (int j = i + 1; j < baseCount; j++)
                {
                    float dx = _nodes[i].X - _nodes[j].X;
                    float dy = Math.Abs(_nodes[i].Y - _nodes[j].Y);
                    float dz = _nodes[i].Z - _nodes[j].Z;
                    float horizSq = dx * dx + dz * dz;

                    if (horizSq <= maxHorizSq && dy <= MaxEdgeVerticalDeltaMeters)
                    {
                        if (edgeValidator == null ||
                            edgeValidator(_nodes[i].X, _nodes[i].Y, _nodes[i].Z, _nodes[j].X, _nodes[j].Y, _nodes[j].Z))
                        {
                            _adjacency[i].Add(j);
                            _adjacency[j].Add(i);
                        }
                    }
                    else if (edgeValidator != null &&
                             dy > MaxEdgeVerticalDeltaMeters &&
                             dy <= maxStairVerticalDelta &&
                             horizSq <= maxStairHorizSq)
                    {
                        // Multi-story stair/ramp bridge: insert midpoint transition node when both halves are clear.
                        float mx = (_nodes[i].X + _nodes[j].X) * 0.5f;
                        float my = (_nodes[i].Y + _nodes[j].Y) * 0.5f;
                        float mz = (_nodes[i].Z + _nodes[j].Z) * 0.5f;
                        if (edgeValidator(_nodes[i].X, _nodes[i].Y, _nodes[i].Z, mx, my, mz) &&
                            edgeValidator(mx, my, mz, _nodes[j].X, _nodes[j].Y, _nodes[j].Z))
                        {
                            int midIndex = _nodes.Count;
                            _nodes.Add((mx, my, mz));
                            _adjacency.Add(new List<int>(4) { i, j });
                            _adjacency[i].Add(midIndex);
                            _adjacency[j].Add(midIndex);
                        }
                    }
                }
            }

            // Fallback nearest-neighbor edge for any isolated node so graphs remain traversable.
            int count = _nodes.Count;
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

                        if (edgeValidator != null &&
                            !edgeValidator(_nodes[i].X, _nodes[i].Y, _nodes[i].Z, _nodes[j].X, _nodes[j].Y, _nodes[j].Z))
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
            return FindNearestNode(x, y, z, edgeValidator: null);
        }

        public int FindNearestNode(
            float x,
            float y,
            float z,
            Func<float, float, float, float, float, float, bool>? edgeValidator)
        {
            if (_nodes.Count == 0)
            {
                return -1;
            }

            int bestReachable = -1;
            float bestReachableDistSq = float.MaxValue;
            int bestAny = 0;
            float bestAnyDistSq = float.MaxValue;

            for (int i = 0; i < _nodes.Count; i++)
            {
                float nx = _nodes[i].X;
                float ny = _nodes[i].Y;
                float nz = _nodes[i].Z;
                float dx = nx - x;
                float dy = ny - y;
                float dz = nz - z;
                float verticalWeight = Math.Abs(dy) > 2.0f ? 4.0f : 1.0f;
                float dSq = dx * dx + dy * dy * verticalWeight + dz * dz;

                if (dSq < bestAnyDistSq)
                {
                    bestAnyDistSq = dSq;
                    bestAny = i;
                }

                if (edgeValidator != null &&
                    dSq < bestReachableDistSq &&
                    edgeValidator(x, y, z, nx, ny, nz))
                {
                    bestReachableDistSq = dSq;
                    bestReachable = i;
                }
            }

            return bestReachable >= 0 ? bestReachable : bestAny;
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

    public readonly struct SocialNeighborSample
    {
        public readonly ulong SteamId;
        public readonly float PosX;
        public readonly float PosY;
        public readonly float PosZ;
        public readonly float VelX;
        public readonly float VelZ;
        public readonly bool IsBot;
        public readonly bool IsMeleeTarget;
        public readonly bool IsSoftSuspicious;

        public SocialNeighborSample(
            ulong steamId,
            float posX,
            float posY,
            float posZ,
            float velX,
            float velZ,
            bool isBot,
            bool isMeleeTarget = false,
            bool isSoftSuspicious = false)
        {
            SteamId = steamId;
            PosX = posX;
            PosY = posY;
            PosZ = posZ;
            VelX = velX;
            VelZ = velZ;
            IsBot = isBot;
            IsMeleeTarget = isMeleeTarget;
            IsSoftSuspicious = isSoftSuspicious;
        }
    }

    public readonly struct SocialSteeringResult
    {
        public readonly float DirX;
        public readonly float DirZ;
        public readonly float SpeedMultiplier;
        public readonly float PushX;
        public readonly float PushZ;
        public readonly bool AppliedAvoidance;
        public readonly bool YieldedToPlayer;

        public SocialSteeringResult(
            float dirX,
            float dirZ,
            float speedMultiplier,
            float pushX,
            float pushZ,
            bool appliedAvoidance,
            bool yieldedToPlayer)
        {
            DirX = dirX;
            DirZ = dirZ;
            SpeedMultiplier = speedMultiplier;
            PushX = pushX;
            PushZ = pushZ;
            AppliedAvoidance = appliedAvoidance;
            YieldedToPlayer = yieldedToPlayer;
        }
    }

    /// <summary>
    /// Pure-C# Bot AI 3.0 navigation math for grounded and real-village open-world Valheim 1.0 venues:
    /// dual-layer structure/terrain vertical snapping, 3-ray whisker obstacle avoidance, stuck-unwedge
    /// rotation, shallow/deep water recovery back toward dry arena center, and predictive social
    /// steering with personal-space separation and human doorway yield.
    /// Zero Unity runtime dependencies so every helper is directly testable under net8.0 xUnit.
    /// </summary>
    public static class TttGroundedBotNavMath
    {
        public const float MaxStepUpMeters = 1.4f;
        public const float CeilingRejectHeightMeters = 1.8f;
        public const float DefaultVerticalSnapRate = 12.0f;

        public const float WhiskerForwardRangeMeters = 1.5f;
        public const float WhiskerSideRangeMeters = 1.5f;
        public const float WhiskerSideAngleDegrees = 35.0f;

        public const float StuckWindowSeconds = 1.1f;
        public const float StuckMinDisplacementMeters = 0.35f;
        public const float UnwedgeMinAngleDegrees = 80.0f;
        public const float UnwedgeMaxAngleDegrees = 115.0f;
        public const float UnwedgeHoldSeconds = 1.0f;

        public const float WaterEntryThresholdY = 29.8f;
        public const float SwimSurfaceClampY = 29.6f;

        public const float SocialVerticalBandMeters = 2.2f;
        public const float PersonalSpaceRadiusMeters = 1.55f;
        public const float HardSeparationFloorMeters = 1.40f;
        public const float PlayerDoorwayYieldRadiusMeters = 1.45f;
        public const float PlayerDoorwayYieldSpeedMultiplier = 0.55f;
        public const float PredictivePassMaxRangeMeters = 4.2f;
        public const float PredictivePassHorizonSeconds = 1.6f;
        public const float PredictivePassClearanceMeters = 1.50f;
        public const float SoftSuspicionExtraBufferMeters = 0.70f;

        public static (float DirX, float DirZ) RotateHorizontalDirection(float dirX, float dirZ, float angleDegrees)
        {
            if (float.IsNaN(dirX) || float.IsInfinity(dirX) ||
                float.IsNaN(dirZ) || float.IsInfinity(dirZ))
            {
                dirX = 0f;
                dirZ = 1f;
            }

            float lenSq = dirX * dirX + dirZ * dirZ;
            if (lenSq < 1e-8f)
            {
                dirX = 0f;
                dirZ = 1f;
            }
            else
            {
                float invLen = 1f / (float)Math.Sqrt(lenSq);
                dirX *= invLen;
                dirZ *= invLen;
            }

            if (float.IsNaN(angleDegrees) || float.IsInfinity(angleDegrees) || Math.Abs(angleDegrees) < 1e-5f)
            {
                return (dirX, dirZ);
            }

            double rad = angleDegrees * (Math.PI / 180.0);
            float cos = (float)Math.Cos(rad);
            float sin = (float)Math.Sin(rad);

            // Unity Y-up left-handed yaw rotation: +angle turns right (clockwise from above).
            float rx = dirX * cos + dirZ * sin;
            float rz = dirZ * cos - dirX * sin;
            float rLenSq = rx * rx + rz * rz;
            if (rLenSq < 1e-8f)
            {
                return (dirX, dirZ);
            }

            float rInv = 1f / (float)Math.Sqrt(rLenSq);
            return (rx * rInv, rz * rInv);
        }

        /// <summary>
        /// Dual-layer vertical ground and stair snapping combining downward solid structure
        /// <c>Piece</c> raycast + <c>ZoneSystem.GetGroundHeight</c>.
        /// Accepts step-ups up to <paramref name="maxStepUpMeters"/> (1.4m for village porch steps and
        /// stairs), rejects overhead ceilings above <paramref name="ceilingRejectHeightMeters"/> (1.8m),
        /// and applies smooth exponential vertical interpolation.
        /// </summary>
        public static float ComputeSmoothedVerticalSnap(
            float currentY,
            bool hasSolidStructureHit,
            float solidStructureY,
            bool hasTerrainGroundHeight,
            float terrainGroundY,
            float dt,
            float maxStepUpMeters = MaxStepUpMeters,
            float ceilingRejectHeightMeters = CeilingRejectHeightMeters,
            float smoothRate = DefaultVerticalSnapRate)
        {
            bool validCurrent = !float.IsNaN(currentY) && !float.IsInfinity(currentY);
            bool validTerrain = hasTerrainGroundHeight && !float.IsNaN(terrainGroundY) && !float.IsInfinity(terrainGroundY);
            bool validStructRaw = hasSolidStructureHit && !float.IsNaN(solidStructureY) && !float.IsInfinity(solidStructureY);

            if (!validCurrent)
            {
                if (validStructRaw) return solidStructureY;
                if (validTerrain) return terrainGroundY;
                return 0f;
            }

            float safeMaxStep = (float.IsNaN(maxStepUpMeters) || float.IsInfinity(maxStepUpMeters) || maxStepUpMeters < 0f)
                ? MaxStepUpMeters
                : maxStepUpMeters;
            float safeCeilingReject = (float.IsNaN(ceilingRejectHeightMeters) || float.IsInfinity(ceilingRejectHeightMeters) || ceilingRejectHeightMeters < 0f)
                ? CeilingRejectHeightMeters
                : ceilingRejectHeightMeters;
            float effectiveStepLimit = Math.Min(safeMaxStep, safeCeilingReject);

            bool validStructure = validStructRaw &&
                                  solidStructureY <= currentY + safeCeilingReject &&
                                  solidStructureY <= currentY + effectiveStepLimit;

            float targetY = currentY;
            bool hasTarget = false;

            if (validStructure && validTerrain)
            {
                // Avoid pulling a bot in an underground cellar/crypt upward to high surface terrain above ceiling height.
                if (terrainGroundY > currentY + safeCeilingReject)
                {
                    targetY = solidStructureY;
                }
                else if (terrainGroundY > currentY + effectiveStepLimit)
                {
                    targetY = solidStructureY;
                }
                else
                {
                    targetY = Math.Max(solidStructureY, terrainGroundY);
                }

                hasTarget = true;
            }
            else if (validStructure)
            {
                targetY = solidStructureY;
                hasTarget = true;
            }
            else if (validTerrain)
            {
                targetY = terrainGroundY > currentY + effectiveStepLimit
                    ? currentY + effectiveStepLimit
                    : terrainGroundY;
                hasTarget = true;
            }

            if (!hasTarget)
            {
                return currentY;
            }

            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f ||
                float.IsNaN(smoothRate) || float.IsInfinity(smoothRate) || smoothRate <= 0f)
            {
                return currentY;
            }

            float clampedDt = Math.Min(dt, 1.0f);
            float alpha = 1.0f - (float)Math.Exp(-smoothRate * clampedDt);
            return currentY + (targetY - currentY) * alpha;
        }

        /// <summary>
        /// 3-ray horizontal whisker obstacle avoidance evaluating forward (1.5m) and ±35° whisker hits.
        /// Steers toward the open whisker, threads narrow doorways when only side whiskers graze, and
        /// executes a clean escape turn when boxed in on all three rays.
        /// </summary>
        public static (float DirX, float DirZ, bool AvoidedObstacle) ComputeWhiskerSteerDirection(
            float desiredDirX,
            float desiredDirZ,
            bool centerBlocked,
            float centerHitDistance,
            bool leftBlocked,
            float leftHitDistance,
            bool rightBlocked,
            float rightHitDistance,
            int turnBiasSign = 1)
        {
            (float fx, float fz) = RotateHorizontalDirection(desiredDirX, desiredDirZ, 0f);
            int bias = turnBiasSign >= 0 ? 1 : -1;

            if (!centerBlocked)
            {
                if (leftBlocked && !rightBlocked)
                {
                    (float rx, float rz) = RotateHorizontalDirection(fx, fz, 20f);
                    return (rx, rz, true);
                }

                if (rightBlocked && !leftBlocked)
                {
                    (float lx, float lz) = RotateHorizontalDirection(fx, fz, -20f);
                    return (lx, lz, true);
                }

                // Either completely clear or narrow doorway/corridor with open center ray.
                return (fx, fz, false);
            }

            // Center ray is blocked within 1.5m: steer toward open whisker or escape cleanly if boxed in.
            if (!leftBlocked && rightBlocked)
            {
                (float lx, float lz) = RotateHorizontalDirection(fx, fz, -45f);
                return (lx, lz, true);
            }

            if (leftBlocked && !rightBlocked)
            {
                (float rx, float rz) = RotateHorizontalDirection(fx, fz, 45f);
                return (rx, rz, true);
            }

            if (!leftBlocked && !rightBlocked)
            {
                float openSteer = bias * 45f;
                (float sx, float sz) = RotateHorizontalDirection(fx, fz, openSteer);
                return (sx, sz, true);
            }

            // All 3 rays blocked (boxed in): turn away sharply toward whichever side has more clearance.
            float safeLeftDist = (float.IsNaN(leftHitDistance) || float.IsInfinity(leftHitDistance)) ? 0f : leftHitDistance;
            float safeRightDist = (float.IsNaN(rightHitDistance) || float.IsInfinity(rightHitDistance)) ? 0f : rightHitDistance;
            float escapeSign;
            if (safeLeftDist > safeRightDist + 0.10f)
            {
                escapeSign = -1f;
            }
            else if (safeRightDist > safeLeftDist + 0.10f)
            {
                escapeSign = 1f;
            }
            else
            {
                escapeSign = bias;
            }

            _ = centerHitDistance;
            (float ex, float ez) = RotateHorizontalDirection(fx, fz, escapeSign * 110f);
            return (ex, ez, true);
        }

        /// <summary>
        /// Stuck-unwedge rotation: when horizontal displacement over 1.1s is &lt; 0.35m while attempting
        /// to walk, deterministically rotates 80°–115° around village walls, fences, and trees.
        /// </summary>
        public static (float DirX, float DirZ, float TurnAngleDegrees, bool TriggeredUnwedge) ComputeUnwedgeHeading(
            float currentDirX,
            float currentDirZ,
            float horizontalDisplacementMeters,
            float elapsedWindowSeconds,
            bool isAttemptingWalk,
            int attemptCount,
            int botIndex = 0)
        {
            (float fx, float fz) = RotateHorizontalDirection(currentDirX, currentDirZ, 0f);

            if (!isAttemptingWalk ||
                float.IsNaN(elapsedWindowSeconds) || float.IsInfinity(elapsedWindowSeconds) ||
                float.IsNaN(horizontalDisplacementMeters) || float.IsInfinity(horizontalDisplacementMeters) ||
                elapsedWindowSeconds < StuckWindowSeconds ||
                horizontalDisplacementMeters >= StuckMinDisplacementMeters)
            {
                return (fx, fz, 0f, false);
            }

            int safeAttempts = Math.Max(0, attemptCount);
            int safeBotIdx = Math.Abs(botIndex);
            int bucket = Math.Abs(safeAttempts * 7 + safeBotIdx * 3) % 8;
            float magnitude = UnwedgeMinAngleDegrees +
                              (bucket / 7.0f) * (UnwedgeMaxAngleDegrees - UnwedgeMinAngleDegrees);
            float sign = (((safeAttempts + safeBotIdx) & 1) == 0) ? 1f : -1f;
            float signedAngle = sign * magnitude;

            (float nx, float nz) = RotateHorizontalDirection(fx, fz, signedAngle);
            return (nx, nz, signedAngle, true);
        }

        /// <summary>
        /// Grounded / real-village water recovery (explicitly disabled on SkyPlatform and DrakkarSkyFleet):
        /// when a bot steps into shallow or deep water (Y &lt; 29.8m), clamps Y to the 29.6m swim surface
        /// and steers horizontally back uphill toward the dry arena center.
        /// </summary>
        public static (bool IsInWater, float ClampedY, float SteerDirX, float SteerDirZ) ComputeWaterRecoverySteer(
            float posX,
            float posY,
            float posZ,
            float dryCenterX,
            float dryCenterZ,
            bool isGroundedVenue,
            bool isOceanFjordArena,
            float waterThresholdY = WaterEntryThresholdY,
            float swimSurfaceY = SwimSurfaceClampY)
        {
            if (!isGroundedVenue || isOceanFjordArena ||
                float.IsNaN(posY) || float.IsInfinity(posY) ||
                posY >= waterThresholdY)
            {
                return (false, posY, 0f, 0f);
            }

            float dx = dryCenterX - posX;
            float dz = dryCenterZ - posZ;
            (float steerX, float steerZ) = RotateHorizontalDirection(dx, dz, 0f);
            return (true, swimSurfaceY, steerX, steerZ);
        }

        /// <summary>
        /// Pure-C# predictive social steering, personal-space separation (&lt; 1.55m, hard floor &gt;= 1.40m),
        /// real-player doorway yield (0.55x speed within 1.45m), and right-hand predictive passing
        /// (1.55..4.2m, tCpa in [0, 1.6s], dCpa &lt; 1.50m) with deterministic SteamId tie-break.
        /// </summary>
        public static SocialSteeringResult ComputeSocialSteeringAndSeparation(
            ulong selfSteamId,
            float selfX,
            float selfY,
            float selfZ,
            float desiredDirX,
            float desiredDirZ,
            float selfSpeed,
            IReadOnlyList<SocialNeighborSample>? neighbors)
        {
            (float fx, float fz) = RotateHorizontalDirection(desiredDirX, desiredDirZ, 0f);
            if (neighbors == null || neighbors.Count == 0 ||
                float.IsNaN(selfX) || float.IsInfinity(selfX) ||
                float.IsNaN(selfY) || float.IsInfinity(selfY) ||
                float.IsNaN(selfZ) || float.IsInfinity(selfZ))
            {
                return new SocialSteeringResult(fx, fz, 1.0f, 0f, 0f, appliedAvoidance: false, yieldedToPlayer: false);
            }

            float safeSpeed = (float.IsNaN(selfSpeed) || float.IsInfinity(selfSpeed) || selfSpeed < 0f)
                ? 0f
                : selfSpeed;

            // Unity Y-up left-handed right vector (+90 deg clockwise from above): (fz, -fx).
            float rightX = fz;
            float rightZ = -fx;

            float steerX = fx;
            float steerZ = fz;
            float pushX = 0f;
            float pushZ = 0f;
            float speedMult = 1.0f;
            bool appliedAvoidance = false;
            bool yieldedToPlayer = false;

            float selfVelX = fx * safeSpeed;
            float selfVelZ = fz * safeSpeed;

            for (int i = 0; i < neighbors.Count; i++)
            {
                SocialNeighborSample other = neighbors[i];
                if (other.SteamId == selfSteamId || other.IsMeleeTarget)
                {
                    continue;
                }

                if (float.IsNaN(other.PosX) || float.IsInfinity(other.PosX) ||
                    float.IsNaN(other.PosY) || float.IsInfinity(other.PosY) ||
                    float.IsNaN(other.PosZ) || float.IsInfinity(other.PosZ))
                {
                    continue;
                }

                if (Math.Abs(other.PosY - selfY) > SocialVerticalBandMeters)
                {
                    continue;
                }

                float rx = selfX - other.PosX;
                float rz = selfZ - other.PosZ;
                float distSq = rx * rx + rz * rz;
                float extraBuf = other.IsSoftSuspicious ? SoftSuspicionExtraBufferMeters : 0f;
                float maxCheckRange = PredictivePassMaxRangeMeters + extraBuf;
                if (distSq > maxCheckRange * maxCheckRange)
                {
                    continue;
                }

                float dist = (float)Math.Sqrt(distSq);
                float personalRadius = PersonalSpaceRadiusMeters + extraBuf;
                float passClearance = PredictivePassClearanceMeters + extraBuf;

                if (dist < personalRadius)
                {
                    float awayX;
                    float awayZ;
                    if (dist > 1e-4f)
                    {
                        awayX = rx / dist;
                        awayZ = rz / dist;
                    }
                    else
                    {
                        float tieSign = selfSteamId < other.SteamId ? 1f : -1f;
                        awayX = rightX * tieSign;
                        awayZ = rightZ * tieSign;
                    }

                    float repulseWeight = ((personalRadius - dist) / personalRadius) * 1.65f;
                    steerX += awayX * repulseWeight;
                    steerZ += awayZ * repulseWeight;
                    appliedAvoidance = true;

                    if (dist < HardSeparationFloorMeters)
                    {
                        float deficit = HardSeparationFloorMeters - dist;
                        pushX += awayX * deficit;
                        pushZ += awayZ * deficit;
                    }

                    if (!other.IsBot && dist < PlayerDoorwayYieldRadiusMeters)
                    {
                        yieldedToPlayer = true;
                        speedMult = Math.Min(speedMult, PlayerDoorwayYieldSpeedMultiplier);
                        steerX += rightX * 0.85f;
                        steerZ += rightZ * 0.85f;
                    }

                    continue;
                }

                // Predictive right-hand passing steering in [PersonalSpaceRadiusMeters, PredictivePassMaxRangeMeters + extraBuf].
                float dpX = other.PosX - selfX;
                float dpZ = other.PosZ - selfZ;
                float aheadDot = dpX * fx + dpZ * fz;
                if (aheadDot <= -0.15f)
                {
                    continue;
                }

                float otherVx = (float.IsNaN(other.VelX) || float.IsInfinity(other.VelX)) ? 0f : other.VelX;
                float otherVz = (float.IsNaN(other.VelZ) || float.IsInfinity(other.VelZ)) ? 0f : other.VelZ;
                float dvX = otherVx - selfVelX;
                float dvZ = otherVz - selfVelZ;
                float dvSq = dvX * dvX + dvZ * dvZ;
                if (dvSq <= 1e-4f)
                {
                    continue;
                }

                float tCpa = -((dpX * dvX) + (dpZ * dvZ)) / dvSq;
                if (tCpa < 0f || tCpa > PredictivePassHorizonSeconds)
                {
                    continue;
                }

                float cpaX = dpX + dvX * tCpa;
                float cpaZ = dpZ + dvZ * tCpa;
                float dCpa = (float)Math.Sqrt(cpaX * cpaX + cpaZ * cpaZ);
                if (dCpa >= passClearance)
                {
                    continue;
                }

                float otherSpeed = (float)Math.Sqrt(otherVx * otherVx + otherVz * otherVz);
                bool isHeadOn = otherSpeed > 0.25f && ((otherVx * fx + otherVz * fz) < -0.35f * otherSpeed);
                float cpaLateral = cpaX * rightX + cpaZ * rightZ;

                float sideSign;
                float tieScale = 1.0f;
                if (isHeadOn)
                {
                    // Right-hand passing rule for head-on approaches with deterministic SteamId tie-break bias.
                    sideSign = 1.0f;
                    tieScale = selfSteamId < other.SteamId ? 1.15f : 0.92f;
                }
                else if (cpaLateral > 0.55f)
                {
                    sideSign = -1.0f;
                }
                else if (cpaLateral < -0.55f)
                {
                    sideSign = 1.0f;
                }
                else
                {
                    // Nearly centered stationary or co-moving obstacle: prefer right-hand pass (tie-broken for co-moving).
                    sideSign = (otherSpeed > 0.25f && selfSteamId > other.SteamId) ? -1.0f : 1.0f;
                }

                float timeUrgency = 1.0f - (tCpa / PredictivePassHorizonSeconds);
                float spaceUrgency = 1.0f - (dCpa / passClearance);
                float passWeight = Math.Max(0.28f, (0.45f + 0.95f * timeUrgency) * (0.40f + 0.85f * spaceUrgency)) * tieScale;
                steerX += rightX * sideSign * passWeight;
                steerZ += rightZ * sideSign * passWeight;
                appliedAvoidance = true;
            }

            float pushLenSq = pushX * pushX + pushZ * pushZ;
            const float maxPushPerTick = 0.85f;
            if (pushLenSq > maxPushPerTick * maxPushPerTick)
            {
                float invPush = maxPushPerTick / (float)Math.Sqrt(pushLenSq);
                pushX *= invPush;
                pushZ *= invPush;
            }

            (float outDirX, float outDirZ) = RotateHorizontalDirection(steerX, steerZ, 0f);
            return new SocialSteeringResult(
                outDirX,
                outDirZ,
                speedMult,
                pushX,
                pushZ,
                appliedAvoidance,
                yieldedToPlayer);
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
        public const float EclipseVisionRangeMeters = 8.5f;
        public const float CombatRangedRangeMeters = 18.0f;
        public const float CombatRangedMinDistanceMeters = 3.0f;
        public const float CombatRangedCooldownSeconds = 1.6f;
        public const float BotCalloutCooldownSeconds = 6.5f;
        public const float EclipseBuddyDistanceMeters = 5.0f;
        public const float TrapdoorGravityAcceleration = 18.0f;
        public const float CryoSlowMoveSpeedMultiplier = 0.50f;

        public const byte EmoteNone = 0;
        public const byte EmotePoint = 1;
        public const byte EmoteWave = 2;
        public const byte EmoteToast = 3;
        public const byte EmoteSit = 4;
        public const byte EmoteCower = 5;
        public const byte EmoteCheer = 6;
        public const byte EmoteDance = 7;
        public const byte EmoteFlex = 8;
        public const byte EmoteLaugh = 9;
        public const byte EmoteKneel = 10;

        public static string? ResolveBotEmoteTrigger(byte emoteCode)
        {
            return emoteCode switch
            {
                EmotePoint => "emote_point",
                EmoteWave => "emote_wave",
                EmoteToast => "emote_toast",
                EmoteSit => "emote_sit",
                EmoteCower => "emote_cower",
                EmoteCheer => "emote_cheer",
                EmoteDance => "emote_dance",
                EmoteFlex => "emote_flex",
                EmoteLaugh => "emote_laugh",
                EmoteKneel => "emote_kneel",
                _ => null
            };
        }
        private const ulong DraugrThrallMask = 0x0000_D000_0000_0000UL;
        private const long BotPeerIdBase = -0x00B0_7000L;
        private const long DraugrThrallPeerIdBase = -0x00D0_7000L;
        private const float DefaultMoveSpeed = 3.2f;
        private const float DraugrThrallMoveSpeed = 3.8f;
        private const float DraugrThrallMaxHp = 75f;
        private const float DraugrThrallAggroRangeMeters = 45.0f;
        private const float WaypointArrivalRadius = 0.45f;
        private const float TesterPauseSeconds = 4.0f;
        private const float RegularWaypointPauseMinSeconds = 0.25f;
        private const float RegularWaypointPauseMaxSeconds = 0.85f;
        private const float BlueprintWhiskerRangeMeters = 1.4f;
        private const float CombatAggroRangeMeters = 25.0f;
        private const float CombatMeleeRangeMeters = 2.2f;
        private const float CombatMeleeCooldownSeconds = 1.2f;
        private const float MurderShardPickupRadiusMeters = 2.0f;

        private static readonly string[] VikingBotNames =
        {
            "Erik",
            "Freya",
            "Ragnar",
            "Astrid",
            "Bjorn",
            "Sigrid",
            "Leif",
            "Ingrid",
            "Torvald",
            "Helga",
            "Soren",
            "Brynja",
            "Gunnar",
            "Yrsa",
            "Hakon",
            "Signe"
        };

        private static readonly string[] BotWeaponPrefabs =
        {
            "TTT_HuntsmanBow",
            "TTT_Arbalest",
            "TTT_Crowbar",
            "TTT_SkirmishSpear",
            "TTT_DvergrRepeater"
        };

        private static readonly string[] BotUpgradeWeaponPrefabs =
        {
            "TTT_Arbalest",
            "TTT_HuntsmanBow",
            "TTT_DvergrRepeater",
            "TTT_SkirmishSpear",
            "TTT_Battleaxe"
        };

        private static readonly byte[] PrepSocialEmoteCandidates = { EmoteWave, EmoteToast };
        private static readonly byte[] PrepHearthEmoteCandidates = { EmoteSit, EmoteToast, EmoteWave };
        private static readonly byte[] PostWinEvilEmoteCandidates = { EmoteLaugh, EmoteFlex, EmoteDance, EmoteCheer };
        private static readonly byte[] PostWinGoodEmoteCandidates = { EmoteCheer, EmoteDance, EmoteFlex, EmoteLaugh };

        public static IReadOnlyList<string> GetVikingBotNames() => VikingBotNames;

        public static string ResolveBotNameForSteamId(ulong steamId)
        {
            if (!IsBotSteamId(steamId) || IsDraugrThrallSteamId(steamId))
            {
                return string.Empty;
            }

            int oneBasedIndex = (int)(steamId & 0xFFFFUL);
            if (oneBasedIndex <= 0)
            {
                return string.Empty;
            }

            return VikingBotNames[(oneBasedIndex - 1) % VikingBotNames.Length];
        }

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
            public float DesiredLookYaw;
            public float MoveDirX;
            public float MoveDirZ;
            public float VelX;
            public float VelZ;
            public float TargetX;
            public float TargetY;
            public float TargetZ;
            public float MoveSpeed = DefaultMoveSpeed;
            public float StrideScalar = 1.0f;
            public float CurrentPaceMultiplier = 1.0f;
            public float SprintBurstRemaining;
            public float SprintBurstCooldown;
            public float NextCuriosityPauseCountdown = 11.0f;
            public bool IsCuriosityGlancing;
            public float WaitTimer;
            public float AttackCooldown;
            public bool HeadingToTester;
            public string ReservedTesterId = string.Empty;
            public bool IsQueuedAtTester;
            public float QueuedTesterLookAtX;
            public float QueuedTesterLookAtZ;
            public bool HeadingToDiviner;
            public float DivinerLookAtX;
            public float DivinerLookAtZ;
            public int CorpseWalkUpUid;
            public float CorpseWalkUpX;
            public float CorpseWalkUpY;
            public float CorpseWalkUpZ;
            public int WaypointCursor;
            public readonly List<int> PathQueue = new List<int>();
            public readonly List<int> PursuitPathQueue = new List<int>();
            public ulong PursuitTargetSteamId;
            public float NextPursuitRepathTime;
            public ulong WitnessedHostileSteamId;
            public float WitnessedHostileExpireTime;
            public ulong LastReactedHostileSteamId;
            public float ReactionRemainingSec;
            public ulong SocialGlanceTargetSteamId;
            public float SocialGlanceUntilTime;
            public float NextSocialGlanceAllowedTime;
            public byte AttackPulse;
            public byte HurtPulse;
            public bool IsDraugrThrall;
            public float VerticalVelocity;
            public bool IsFalling;
            public float NextCalloutAllowedTime;
            public float NextGadgetCheckTime;
            public ulong DnaPursuitTargetSteamId;
            public int DnaSampledCorpseUid;
            public float DnaPursuitExpireTime;
            public readonly Dictionary<ulong, float> WitnessedDamageTimeByVictim = new Dictionary<ulong, float>();
            public readonly HashSet<int> SampledCorpseUids = new HashSet<int>();
            public bool HasPoisonedMeadThisRound;
            public bool LastAttackWasRanged;
            public string AssignedWeaponPrefab = string.Empty;
            public bool HasUpgradedWeaponThisRound;
            public string ActiveVisualWeaponPrefab = string.Empty;
            public float MeleeWeaponHoldUntilTime;
            public byte EmoteCode;
            public float EmoteUntilTime;
            public float NextAmbientEmoteTime;
            public float PostWinEmoteReadyTime;
            public float LastCorpseCowerTime;
            public float StuckSampleAnchorX;
            public float StuckSampleAnchorZ;
            public float StuckSampleElapsed;
            public bool HasStuckSampleAnchor;
            public int UnwedgeAttemptCount;
            public float UnwedgeHoldRemaining;
            public float UnwedgeDirX;
            public float UnwedgeDirZ;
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
        private readonly TttBotSuspicionEngine _suspicionEngine = new TttBotSuspicionEngine();
        private readonly HashSet<ulong> _evidencedHostileTargetsThisRound = new HashSet<ulong>();
        private readonly Dictionary<ulong, int> _reservedNodeByBot = new Dictionary<ulong, int>();
        private readonly Dictionary<string, List<ulong>> _testerQueueByTesterId =
            new Dictionary<string, List<ulong>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<ulong, int> _reservedCorpseByBot = new Dictionary<ulong, int>();
        private readonly List<SocialNeighborSample> _socialNeighborsScratch = new List<SocialNeighborSample>(24);
        private BotBlueprintNavigationIndex? _blueprintNavIndex;
        private ArenaDefinition? _blueprintNavSourceArena;
        private float _blueprintNavOriginX;
        private float _blueprintNavOriginY;
        private float _blueprintNavOriginZ;
        private string _waypointGraphArenaKey = string.Empty;
        private float _botSyncAccum;
        private int _nextDraugrThrallSeq;
        private bool _rpcSubscribed;

        public TttBotSuspicionEngine SuspicionEngine => _suspicionEngine;
        public BotBlueprintNavigationIndex? ActiveBlueprintNavIndex => _blueprintNavIndex;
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

        /// <summary>
        /// Pure-C# spawn clamping helper ensuring no bot spawns overlapping FjordKeep corner barrels,
        /// courtyard standing fire braziers, wall torches, or the west-gallery astrolabe pedestal.
        /// </summary>
        public static (float X, float Z) ClampBotSpawnClearOfArenaHazards(
            string? arenaName,
            float centerX,
            float centerZ,
            float worldX,
            float worldZ)
        {
            float relX = worldX - centerX;
            float relZ = worldZ - centerZ;
            (float safeRelX, float safeRelZ) = FjordKeepCourtyardGeometry.PushClearOfCourtyardFixtures(arenaName, relX, relZ);
            return (centerX + safeRelX, centerZ + safeRelZ);
        }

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
            bool canSpawnUnityAvatars = !fsm.SuppressNetworkCalls && CanSpawnUnityAvatarsSafe();
            BuildWaypointGraphForArena(waypoints, validatePhysics: canSpawnUnityAvatars, fsm);
            string activeArenaName = fsm.ActiveArenaDefinition?.Name ?? fsm.Settings.ActiveArenaName;
            float arenaCenterX = fsm.Settings.ArenaCenterX;
            float arenaCenterZ = fsm.Settings.ArenaCenterZ;
            BotBlueprintNavigationIndex? blueprintNav = GetActiveBlueprintNavIndex(fsm);
            float now = GetCurrentWorldTime(fsm);
            var placedSpawns = new List<(float X, float Y, float Z)>(clamped);

            for (int i = 1; i <= clamped; i++)
            {
                ulong steamId = ComputeBotSteamId(i);
                long peerId = BotPeerIdBase - i;
                string name = VikingBotNames[(i - 1) % VikingBotNames.Length];

                (float rawX, float rawY, float rawZ) = waypoints[(i - 1) % waypoints.Count];
                (float sx, float sy, float sz) = ResolveSeparatedSpawnPosition(
                    i,
                    rawX,
                    rawY,
                    rawZ,
                    waypoints,
                    placedSpawns,
                    activeArenaName,
                    arenaCenterX,
                    arenaCenterZ,
                    blueprintNav);
                placedSpawns.Add((sx, sy, sz));

                float initialYaw = (i * 47) % 360;
                float strideScalar = VikingVisualCloneFactory.ComputeDeterministicStrideCadenceScale(steamId);
                string assignedWeapon = SelectRoundBotWeaponPrefab(fsm.CurrentRoundId, i);

                var agent = new BotAgentState
                {
                    Index = i,
                    SteamId = steamId,
                    PeerId = peerId,
                    Name = name,
                    PosX = sx,
                    PosY = sy,
                    PosZ = sz,
                    Yaw = initialYaw,
                    DesiredLookYaw = initialYaw,
                    MoveSpeed = DefaultMoveSpeed + ((i % 3) * 0.25f),
                    StrideScalar = strideScalar,
                    CurrentPaceMultiplier = 1.0f,
                    NextCuriosityPauseCountdown = 9.0f + ((i * 1.73f) % 7.0f),
                    WaitTimer = (i % 4) * 0.25f,
                    WaypointCursor = i,
                    AssignedWeaponPrefab = assignedWeapon,
                    NextAmbientEmoteTime = now + 1.2f + ((i * 1.37f) % 5.5f)
                };

                _bots[steamId] = agent;
                _botOrder.Add(steamId);
                fsm.RegisterBotSession(steamId, peerId, name, sx, sy, sz);

                AssignNextTarget(agent, fsm, waypoints);
                ResetGroundedNavState(agent);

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

            ResetGroundedNavState(agent);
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
            _suspicionEngine.Reset();
            _evidencedHostileTargetsThisRound.Clear();
            _reservedNodeByBot.Clear();
            _testerQueueByTesterId.Clear();
            _reservedCorpseByBot.Clear();
            _waypointGraphArenaKey = string.Empty;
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
            _suspicionEngine.Reset();
            _evidencedHostileTargetsThisRound.Clear();
            _reservedNodeByBot.Clear();
            _testerQueueByTesterId.Clear();
            _reservedCorpseByBot.Clear();
            _waypointGraphArenaKey = string.Empty;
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

        public void OnPlayerOrBotDied(ulong steamId)
        {
            if (steamId == 0UL)
            {
                return;
            }

            // Remember targets that were already confirmed hostile by observable evidence before clearing
            // their suspicion entries so bystander bots never misclassify the legitimate kill as RDM.
            if (_suspicionEngine.HasAnyConfirmedObserver(steamId))
            {
                _evidencedHostileTargetsThisRound.Add(steamId);
            }

            _suspicionEngine.ClearCandidate(steamId);
            _suspicionEngine.ClearObserver(steamId);
            _reservedNodeByBot.Remove(steamId);
            _reservedCorpseByBot.Remove(steamId);
            RemoveBotFromAllTesterQueues(steamId);

            foreach (BotAgentState agent in _bots.Values)
            {
                if (agent.PursuitTargetSteamId == steamId)
                {
                    agent.PursuitTargetSteamId = 0UL;
                    agent.PursuitPathQueue.Clear();
                }

                if (agent.DnaPursuitTargetSteamId == steamId)
                {
                    agent.DnaPursuitTargetSteamId = 0UL;
                    agent.DnaSampledCorpseUid = 0;
                    agent.DnaPursuitExpireTime = 0f;
                }

                if (agent.WitnessedHostileSteamId == steamId)
                {
                    agent.WitnessedHostileSteamId = 0UL;
                    agent.WitnessedHostileExpireTime = 0f;
                }

                if (agent.LastReactedHostileSteamId == steamId)
                {
                    agent.LastReactedHostileSteamId = 0UL;
                    agent.ReactionRemainingSec = 0f;
                }

                if (agent.SocialGlanceTargetSteamId == steamId)
                {
                    agent.SocialGlanceTargetSteamId = 0UL;
                    agent.SocialGlanceUntilTime = 0f;
                }
            }
        }

        public void OnBotKilled(ulong botSteamId)
        {
            OnPlayerOrBotDied(botSteamId);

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
            agent.PursuitPathQueue.Clear();
            agent.PursuitTargetSteamId = 0UL;
            agent.NextPursuitRepathTime = 0f;
            agent.WitnessedHostileSteamId = 0UL;
            agent.WitnessedHostileExpireTime = 0f;
            agent.DnaPursuitTargetSteamId = 0UL;
            agent.DnaSampledCorpseUid = 0;
            agent.DnaPursuitExpireTime = 0f;
            agent.WitnessedDamageTimeByVictim.Clear();
            agent.ActiveVisualWeaponPrefab = string.Empty;
            agent.MeleeWeaponHoldUntilTime = 0f;
            ResetGroundedNavState(agent);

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
            _suspicionEngine.Reset();
            _evidencedHostileTargetsThisRound.Clear();
            _reservedNodeByBot.Clear();
            _testerQueueByTesterId.Clear();
            _reservedCorpseByBot.Clear();

            if (_bots.Count == 0)
            {
                if (removedAnyThrall && fsm.CanSendNetwork && HasRemotePeersSafe())
                {
                    SendBotSyncAllSafe(Array.Empty<BotSyncEntry>());
                }
                return;
            }

            List<(float x, float y, float z)> waypoints = CollectWaypoints(fsm, customWaypoints: null);
            bool canUseUnity = !fsm.SuppressNetworkCalls && CanSpawnUnityAvatarsSafe();
            BuildWaypointGraphForArena(waypoints, validatePhysics: canUseUnity, fsm);
            string activeArenaName = fsm.ActiveArenaDefinition?.Name ?? fsm.Settings.ActiveArenaName;
            float arenaCenterX = fsm.Settings.ArenaCenterX;
            float arenaCenterZ = fsm.Settings.ArenaCenterZ;
            BotBlueprintNavigationIndex? blueprintNav = GetActiveBlueprintNavIndex(fsm);
            float now = GetCurrentWorldTime(fsm);
            var placedSpawns = new List<(float X, float Y, float Z)>(_botOrder.Count);

            for (int i = 0; i < _botOrder.Count; i++)
            {
                ulong sid = _botOrder[i];
                if (!_bots.TryGetValue(sid, out BotAgentState? agent))
                {
                    continue;
                }

                (float rawX, float rawY, float rawZ) = waypoints[i % waypoints.Count];
                (float sx, float sy, float sz) = ResolveSeparatedSpawnPosition(
                    agent.Index,
                    rawX,
                    rawY,
                    rawZ,
                    waypoints,
                    placedSpawns,
                    activeArenaName,
                    arenaCenterX,
                    arenaCenterZ,
                    blueprintNav);
                placedSpawns.Add((sx, sy, sz));

                agent.PosX = sx;
                agent.PosY = sy;
                agent.PosZ = sz;
                agent.DesiredLookYaw = agent.Yaw;
                agent.VelX = 0f;
                agent.VelZ = 0f;
                agent.CurrentPaceMultiplier = 1.0f;
                agent.SprintBurstRemaining = 0f;
                agent.SprintBurstCooldown = 0f;
                agent.NextCuriosityPauseCountdown = 9.0f + ((agent.Index * 1.73f) % 7.0f);
                agent.IsCuriosityGlancing = false;
                agent.WaitTimer = 0.4f;
                agent.AttackCooldown = 0f;
                agent.HeadingToTester = false;
                agent.ReservedTesterId = string.Empty;
                agent.IsQueuedAtTester = false;
                agent.HeadingToDiviner = false;
                agent.CorpseWalkUpUid = 0;
                agent.PathQueue.Clear();
                agent.PursuitPathQueue.Clear();
                agent.PursuitTargetSteamId = 0UL;
                agent.NextPursuitRepathTime = 0f;
                agent.WitnessedHostileSteamId = 0UL;
                agent.WitnessedHostileExpireTime = 0f;
                agent.LastReactedHostileSteamId = 0UL;
                agent.ReactionRemainingSec = 0f;
                agent.SocialGlanceTargetSteamId = 0UL;
                agent.SocialGlanceUntilTime = 0f;
                agent.NextSocialGlanceAllowedTime = 0f;
                agent.VerticalVelocity = 0f;
                agent.IsFalling = false;
                agent.NextCalloutAllowedTime = 0f;
                agent.NextGadgetCheckTime = 0f;
                agent.DnaPursuitTargetSteamId = 0UL;
                agent.DnaSampledCorpseUid = 0;
                agent.DnaPursuitExpireTime = 0f;
                agent.WitnessedDamageTimeByVictim.Clear();
                agent.SampledCorpseUids.Clear();
                agent.HasPoisonedMeadThisRound = false;
                agent.LastAttackWasRanged = false;
                agent.AssignedWeaponPrefab = SelectRoundBotWeaponPrefab(fsm.CurrentRoundId, agent.Index);
                agent.HasUpgradedWeaponThisRound = false;
                agent.ActiveVisualWeaponPrefab = string.Empty;
                agent.MeleeWeaponHoldUntilTime = 0f;
                agent.EmoteCode = EmoteNone;
                agent.EmoteUntilTime = 0f;
                agent.NextAmbientEmoteTime = now + 1.2f + ((agent.Index * 1.37f) % 5.5f);
                agent.PostWinEmoteReadyTime = 0f;
                agent.LastCorpseCowerTime = -10f;
                ResetGroundedNavState(agent);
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

        public static float GetEffectiveVisionRange(RoundStateMachine? fsm)
        {
            return fsm != null &&
                   (fsm.ActiveEclipseRemainingSeconds > 0f || fsm.ActiveRavenFogRemainingSeconds > 0f)
                ? EclipseVisionRangeMeters
                : WitnessSightRangeMeters;
        }

        public static bool IsBotRangedWeapon(string? weaponPrefab)
        {
            if (string.IsNullOrWhiteSpace(weaponPrefab))
            {
                return false;
            }

            string trimmed = weaponPrefab!.Trim();
            return string.Equals(trimmed, TttWeaponIds.HuntsmanBow, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, TttWeaponIds.Arbalest, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, TttWeaponIds.DvergrRepeater, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, TttShopItemIds.SilencedBow, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, TttWeaponIds.FrostCrossbow, StringComparison.OrdinalIgnoreCase);
        }

        public void RecordWitnessedAttack(
            ulong attackerSteamId,
            ulong victimSteamId,
            float posX,
            float posY,
            float posZ,
            RoundStateMachine? ownerFsm = null)
        {
            if (attackerSteamId == 0UL ||
                attackerSteamId == victimSteamId ||
                IsDraugrThrallSteamId(attackerSteamId) ||
                IsDraugrThrallSteamId(victimSteamId))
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
            bool attackerIsPublicDetective = false;
            bool attackerActingInSelfDefense = false;
            bool attackerEngagingEvidencedHostile =
                _suspicionEngine.IsConfirmedHostile(attackerSteamId, victimSteamId) ||
                _evidencedHostileTargetsThisRound.Contains(victimSteamId);
            if (attackerEngagingEvidencedHostile)
            {
                _evidencedHostileTargetsThisRound.Add(victimSteamId);
            }

            if (fsm.TryGetSession(attackerSteamId, out PlayerSessionState attackerSession))
            {
                if (!attackerSession.IsAlive)
                {
                    return;
                }

                attackerIsPublicDetective = attackerSession.Role == TttRole.Detective;
                bool victimHitByAttackerEarlier =
                    fsm.TryGetSession(victimSteamId, out PlayerSessionState victimSession) &&
                    victimSession.LastDamagedBySteamId == attackerSteamId &&
                    victimSession.LastDamagedWorldTime < attackerSession.LastDamagedWorldTime - 0.0001f &&
                    (attackerSession.LastDamagedWorldTime - victimSession.LastDamagedWorldTime) <= 18.0f;
                attackerActingInSelfDefense =
                    !victimHitByAttackerEarlier &&
                    attackerSession.LastDamagedBySteamId == victimSteamId &&
                    (now - attackerSession.LastDamagedWorldTime) <= 18.0f;
            }

            float visionRange = GetEffectiveVisionRange(fsm);
            float sightRangeSq = visionRange * visionRange;
            bool checkUnityLos = !fsm.SuppressNetworkCalls && CanSpawnUnityAvatarsSafe();

            for (int i = 0; i < _botOrder.Count; i++)
            {
                ulong botSid = _botOrder[i];
                if (botSid == attackerSteamId || !_bots.TryGetValue(botSid, out BotAgentState? agent) || agent.IsDraugrThrall)
                {
                    continue;
                }

                if (!fsm.TryGetSession(botSid, out PlayerSessionState botSession) ||
                    !botSession.IsAlive ||
                    !botSession.Role.IsInnocentTeam())
                {
                    continue;
                }

                if (botSid == victimSteamId)
                {
                    agent.WitnessedDamageTimeByVictim[victimSteamId] = now;
                    if (!attackerIsPublicDetective && !attackerEngagingEvidencedHostile)
                    {
                        _suspicionEngine.RecordSelfDefense(botSid, attackerSteamId);
                        agent.WitnessedHostileSteamId = attackerSteamId;
                        agent.WitnessedHostileExpireTime = now + 18.0f;
                    }
                    continue;
                }

                // Never mark a publicly confirmed Detective, a self-defending ally, or an ally engaging an
                // already-evidenced hostile as the aggressor (prevents Innocent cross-fire civil-war cascades).
                if (attackerIsPublicDetective ||
                    attackerActingInSelfDefense ||
                    attackerEngagingEvidencedHostile ||
                    _suspicionEngine.IsConfirmedHostile(botSid, victimSteamId))
                {
                    agent.WitnessedDamageTimeByVictim[victimSteamId] = now;
                    continue;
                }

                float bx = botSession.LastX;
                float by = botSession.LastY;
                float bz = botSession.LastZ;
                float dx = bx - posX;
                float dy = by - posY;
                float dz = bz - posZ;
                if ((dx * dx + dy * dy + dz * dz) <= sightRangeSq &&
                    (!checkUnityLos || HasLineOfSightSafe(bx, by + 1.5f, bz, posX, posY + 1.2f, posZ)))
                {
                    agent.WitnessedDamageTimeByVictim[victimSteamId] = now;
                    _suspicionEngine.RecordWitnessedAttack(botSid, attackerSteamId);
                    agent.WitnessedHostileSteamId = attackerSteamId;
                    agent.WitnessedHostileExpireTime = now + 18.0f;
                }
            }
        }

        public void RecordCorpseTampering(
            ulong suspectSteamId,
            float posX,
            float posY,
            float posZ,
            RoundStateMachine? ownerFsm = null)
        {
            if (suspectSteamId == 0UL)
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
            float visionRange = Math.Max(GetEffectiveVisionRange(fsm), fsm.ActiveEclipseRemainingSeconds > 0f ? EclipseVisionRangeMeters : 20.0f);
            float sightRangeSq = visionRange * visionRange;
            bool checkUnityLos = !fsm.SuppressNetworkCalls && CanSpawnUnityAvatarsSafe();

            for (int i = 0; i < _botOrder.Count; i++)
            {
                ulong botSid = _botOrder[i];
                if (botSid == suspectSteamId || !_bots.TryGetValue(botSid, out BotAgentState? agent) || agent.IsDraugrThrall)
                {
                    continue;
                }

                if (!fsm.TryGetSession(botSid, out PlayerSessionState botSession) ||
                    !botSession.IsAlive ||
                    !botSession.Role.IsInnocentTeam())
                {
                    continue;
                }

                float bx = botSession.LastX;
                float by = botSession.LastY;
                float bz = botSession.LastZ;
                float dx = bx - posX;
                float dy = by - posY;
                float dz = bz - posZ;
                if ((dx * dx + dy * dy + dz * dz) <= sightRangeSq &&
                    (!checkUnityLos || HasLineOfSightSafe(bx, by + 1.5f, bz, posX, posY + 0.8f, posZ)))
                {
                    _suspicionEngine.RecordCorpseTampering(botSid, suspectSteamId);
                    agent.WitnessedHostileSteamId = suspectSteamId;
                    agent.WitnessedHostileExpireTime = now + 20.0f;

                    if (fsm.TryGetSession(suspectSteamId, out PlayerSessionState suspectSession))
                    {
                        TryEmitBotCallout(fsm, agent, botSession, calloutId: 3, suspectSession.PlayerName, isTeamRadio: false, now);
                    }
                }
            }
        }

        public void RecordTesterResult(
            ulong subjectSteamId,
            bool isTraitorRed,
            float testerX,
            float testerY,
            float testerZ,
            RoundStateMachine? ownerFsm = null)
        {
            if (subjectSteamId == 0UL)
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
            const float testerWitnessRangeSq = 28.0f * 28.0f;

            for (int i = 0; i < _botOrder.Count; i++)
            {
                ulong botSid = _botOrder[i];
                if (botSid == subjectSteamId || !_bots.TryGetValue(botSid, out BotAgentState? agent) || agent.IsDraugrThrall)
                {
                    continue;
                }

                if (!fsm.TryGetSession(botSid, out PlayerSessionState botSession) ||
                    !botSession.IsAlive ||
                    !botSession.Role.IsInnocentTeam())
                {
                    continue;
                }

                float dx = botSession.LastX - testerX;
                float dy = botSession.LastY - testerY;
                float dz = botSession.LastZ - testerZ;
                if ((dx * dx + dy * dy + dz * dz) > testerWitnessRangeSq)
                {
                    continue;
                }

                if (isTraitorRed)
                {
                    _suspicionEngine.RecordTesterRed(botSid, subjectSteamId);
                    agent.WitnessedHostileSteamId = subjectSteamId;
                    agent.WitnessedHostileExpireTime = now + 25.0f;
                }
                else
                {
                    _suspicionEngine.RecordTesterGreen(botSid, subjectSteamId);
                    if (agent.WitnessedHostileSteamId == subjectSteamId)
                    {
                        agent.WitnessedHostileSteamId = 0UL;
                        agent.WitnessedHostileExpireTime = 0f;
                    }
                }
            }
        }

        public void RecordDetectiveCallout(
            ulong speakerSteamId,
            string? targetName,
            int calloutId,
            RoundStateMachine? ownerFsm = null)
        {
            if (speakerSteamId == 0UL || calloutId != 3 || string.IsNullOrWhiteSpace(targetName))
            {
                return;
            }

            RoundStateMachine fsm = ownerFsm ?? RoundStateMachine.Instance;
            if (fsm.CurrentPhase != RoundPhase.Active ||
                (fsm.ActiveGameMode != TttGameMode.ClassicTtt && fsm.ActiveGameMode != TttGameMode.JackalHunt))
            {
                return;
            }

            if (!fsm.TryGetSession(speakerSteamId, out PlayerSessionState speaker) ||
                !speaker.IsAlive ||
                speaker.Role != TttRole.Detective)
            {
                return;
            }

            ulong targetSteamId = 0UL;
            string cleanName = targetName!.Trim();
            foreach (PlayerSessionState candidate in fsm.Sessions.Values)
            {
                if (candidate.IsAlive &&
                    !string.IsNullOrWhiteSpace(candidate.PlayerName) &&
                    string.Equals(candidate.PlayerName.Trim(), cleanName, StringComparison.OrdinalIgnoreCase))
                {
                    targetSteamId = candidate.SteamId;
                    break;
                }
            }

            if (targetSteamId == 0UL || targetSteamId == speakerSteamId)
            {
                return;
            }

            for (int i = 0; i < _botOrder.Count; i++)
            {
                ulong botSid = _botOrder[i];
                if (botSid == speakerSteamId || botSid == targetSteamId ||
                    !_bots.TryGetValue(botSid, out BotAgentState? agent) || agent.IsDraugrThrall)
                {
                    continue;
                }

                if (!fsm.TryGetSession(botSid, out PlayerSessionState botSession) ||
                    !botSession.IsAlive ||
                    !botSession.Role.IsInnocentTeam())
                {
                    continue;
                }

                _suspicionEngine.RecordDetectiveCallout(botSid, targetSteamId);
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
                byte healthBracket = isAlive && session != null
                    ? (byte)CombatMath.GetHealthBracket(session.ShadowHp, TttConstants.NormalizedMaxHp)
                    : (byte)HealthBracket.NearDeath;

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
                    WeaponPrefab = ResolveEffectiveVisualWeaponPrefab(agent, now),
                    IsCryoSlowed = isCryoSlowed,
                    AttackPulse = agent.AttackPulse,
                    HurtPulse = agent.HurtPulse,
                    IsDraugrThrall = agent.IsDraugrThrall,
                    EmoteCode = isAlive ? agent.EmoteCode : EmoteNone,
                    HealthBracket = healthBracket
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
            bool canSyncUnity = !fsm.SuppressNetworkCalls && CanSpawnUnityAvatarsSafe();
            BotBlueprintNavigationIndex? blueprintNav = customWaypoints == null ? GetActiveBlueprintNavIndex(fsm) : null;
            string expectedArenaKey = customWaypoints != null
                ? "__custom__"
                : $"{fsm.Settings.ActiveArenaName}|{fsm.Settings.ArenaCenterX:F1}|{fsm.Settings.ArenaElevationY:F1}|{fsm.Settings.ArenaCenterZ:F1}|{fsm.ActiveArenaDefinition?.Pieces.Count ?? 0}";
            if (_waypointGraph.NodeCount == 0 ||
                customWaypoints != null ||
                !string.Equals(_waypointGraphArenaKey, expectedArenaKey, StringComparison.OrdinalIgnoreCase))
            {
                BuildWaypointGraphForArena(waypoints, validatePhysics: canSyncUnity && customWaypoints == null, fsm);
                _waypointGraphArenaKey = expectedArenaKey;
            }

            bool isActivePhase = fsm.CurrentPhase == RoundPhase.Active;
            if (isActivePhase)
            {
                _suspicionEngine.Decay(clampedDt);
            }

            float effectiveVisionRange = GetEffectiveVisionRange(fsm);
            bool cinderStormActive = isActivePhase && fsm.ActiveCinderStormRemainingSeconds > 0f;
            bool eclipseActive = isActivePhase && fsm.ActiveEclipseRemainingSeconds > 0f;
            bool isGroundedVenue = IsGroundedNavigationVenue(fsm);
            bool isOceanFjord = TttGroundedSiteLocator.IsOceanFjordArena(fsm.Settings.ActiveArenaName);
            IReadOnlyList<(float x, float y, float z)>? murderShards =
                (isActivePhase && fsm.ActiveGameMode == TttGameMode.Murder)
                    ? MurderShardPositionsProvider?.Invoke()
                    : null;

            bool isClassicFamily = fsm.ActiveGameMode == TttGameMode.ClassicTtt ||
                                   fsm.ActiveGameMode == TttGameMode.JackalHunt;

            // Pass 1: Sync external teleports/repositions for all living bots first so cross-bot
            // perception (testers, witnesses, contraband) always evaluates authoritative positions.
            for (int i = 0; i < _botOrder.Count; i++)
            {
                ulong sid = _botOrder[i];
                if (!_bots.TryGetValue(sid, out BotAgentState? syncAgent) ||
                    !fsm.TryGetSession(sid, out PlayerSessionState syncSession) ||
                    !syncSession.IsAlive)
                {
                    continue;
                }

                float extDx = syncSession.LastX - syncAgent.PosX;
                float extDy = syncSession.LastY - syncAgent.PosY;
                float extDz = syncSession.LastZ - syncAgent.PosZ;
                if ((extDx * extDx + extDy * extDy + extDz * extDz) > 0.25f)
                {
                    syncAgent.PosX = syncSession.LastX;
                    syncAgent.PosY = syncSession.LastY;
                    syncAgent.PosZ = syncSession.LastZ;
                    syncAgent.VerticalVelocity = 0f;
                    syncAgent.IsFalling = false;
                    syncAgent.PathQueue.Clear();
                    ResetGroundedNavState(syncAgent);
                }
            }

            // Pass 2: Run simultaneous witness & contraband perception before any bot executes
            // combat retaliation in this tick so bot order never masks start-of-tick damage events.
            if (isActivePhase && isClassicFamily)
            {
                for (int i = 0; i < _botOrder.Count; i++)
                {
                    ulong sid = _botOrder[i];
                    if (!_bots.TryGetValue(sid, out BotAgentState? percAgent) ||
                        percAgent.IsDraugrThrall ||
                        !fsm.TryGetSession(sid, out PlayerSessionState percSession) ||
                        !percSession.IsAlive ||
                        !percSession.Role.IsInnocentTeam())
                    {
                        continue;
                    }

                    RefreshWitnessedHostile(fsm, percSession, percAgent, now, effectiveVisionRange, canSyncUnity);
                    ScanVisibleContraband(fsm, percSession, percAgent, effectiveVisionRange, canSyncUnity);
                }
            }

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

                if (agent.EmoteCode != EmoteNone && now >= agent.EmoteUntilTime)
                {
                    agent.EmoteCode = EmoteNone;
                }

                if (agent.EmoteCode == EmoteSit && (isActivePhase || agent.WaitTimer <= 0.001f))
                {
                    agent.EmoteCode = EmoteNone;
                }

                if (!agent.IsDraugrThrall)
                {
                    if (fsm.CurrentPhase == RoundPhase.Post)
                    {
                        if (IsBotOnWinningTeam(session, fsm.LastWinningTeam))
                        {
                            agent.WaitTimer = Math.Max(agent.WaitTimer, 1.0f);
                            if (agent.PostWinEmoteReadyTime <= 0f)
                            {
                                agent.PostWinEmoteReadyTime = now + 0.25f + ((agent.Index * 0.43f) % 1.9f);
                            }

                            if (now >= agent.PostWinEmoteReadyTime &&
                                (agent.EmoteCode < EmoteCheer || now >= agent.EmoteUntilTime))
                            {
                                byte winEmote = SelectPostWinEmoteNonEchoing(agent, session.Role, now);
                                if (winEmote != EmoteNone)
                                {
                                    float winDur = 2.6f + ((agent.Index * 0.37f) % 1.7f);
                                    SetBotEmote(agent, winEmote, now, winDur);
                                }
                                else
                                {
                                    agent.PostWinEmoteReadyTime = now + 0.85f;
                                }
                            }
                        }
                        else if (agent.EmoteCode >= EmoteCheer)
                        {
                            agent.EmoteCode = EmoteNone;
                        }
                    }
                    else
                    {
                        agent.PostWinEmoteReadyTime = 0f;
                        if (fsm.CurrentPhase == RoundPhase.Prep && now >= agent.NextAmbientEmoteTime)
                        {
                            bool nearHearth = canSyncUnity && IsNearLitArenaHearthSafe(agent.PosX, agent.PosY, agent.PosZ);
                            if (nearHearth && agent.WaitTimer > 0.35f)
                            {
                                byte picked = SelectNonEchoingEmoteFrom(
                                    agent,
                                    PrepHearthEmoteCandidates,
                                    startIndex: agent.Index + (int)(now * 0.25f),
                                    radiusMeters: 8.5f,
                                    now);
                                if (picked == EmoteSit)
                                {
                                    agent.WaitTimer = Math.Max(agent.WaitTimer, 3.8f);
                                    SetBotEmote(agent, EmoteSit, now, 3.6f);
                                }
                                else if (picked == EmoteToast)
                                {
                                    SetBotEmote(agent, EmoteToast, now, 2.4f);
                                }
                                else if (picked == EmoteWave)
                                {
                                    SetBotEmote(agent, EmoteWave, now, 2.2f);
                                }

                                agent.NextAmbientEmoteTime = now + 5.2f + ((agent.Index * 1.13f) % 3.4f);
                            }
                            else if (HasNearbyLivingSession(fsm, session.SteamId, agent.PosX, agent.PosY, agent.PosZ, 7.0f))
                            {
                                byte socialEmote = SelectNonEchoingEmoteFrom(
                                    agent,
                                    PrepSocialEmoteCandidates,
                                    startIndex: agent.Index + (int)(now * 0.3f),
                                    radiusMeters: 8.5f,
                                    now);
                                if (socialEmote != EmoteNone)
                                {
                                    SetBotEmote(agent, socialEmote, now, 2.2f);
                                }

                                agent.NextAmbientEmoteTime = now + 6.0f + ((agent.Index * 1.27f) % 4.1f);
                            }
                        }
                    }
                }

                // Live floor support & open-trapdoor gravity check in Unity scenes.
                if (canSyncUnity && isActivePhase)
                {
                    if (UpdateBotFloorGravitySafe(agent, clampedDt, fsm))
                    {
                        // Bot died from falling into the void beneath an open trapdoor.
                        continue;
                    }
                }

                // Per-round weapon-spawn pickup upgrades during Prep and Active.
                if (!agent.IsDraugrThrall &&
                    (fsm.CurrentPhase == RoundPhase.Prep || isActivePhase) &&
                    !agent.HasUpgradedWeaponThisRound)
                {
                    TryUpgradeBotWeaponAtArenaSpawns(fsm, agent);
                }

                // Innocent-team bots inspect corpses, operate testers, and track Detective DNA;
                // Traitors run covert sabotage & trap playbook.
                if (!agent.IsDraugrThrall && isActivePhase && isClassicFamily)
                {
                    if (session.Role.IsInnocentTeam())
                    {
                        TryInspectNearbyCorpse(fsm, session, agent, now, effectiveVisionRange, canSyncUnity, blueprintNav);

                        if (session.Role == TttRole.Detective)
                        {
                            TickDetectiveBotToolkit(fsm, session, agent, now, effectiveVisionRange, canSyncUnity);
                        }
                    }
                    else if (session.Role == TttRole.Traitor)
                    {
                        TickTraitorBotPlaybook(fsm, session, agent, now);
                    }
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
                bool isCryoSlowedNow = session.CryoSlowUntil > now;
                if (isCryoSlowedNow)
                {
                    speedMult *= CryoSlowMoveSpeedMultiplier;
                }
                float tarSpeedMult = 1.0f;
                if (TttValheimTwistsRuntime.TarHazards.ActivePuddleCount > 0)
                {
                    tarSpeedMult = TttValheimTwistsRuntime.TarHazards.GetMovementSpeedMultiplier(
                        new Vector3(agent.PosX, agent.PosY, agent.PosZ),
                        now);
                    speedMult *= tarSpeedMult;
                }
                bool isMovementImpaired = isCryoSlowedNow || tarSpeedMult < 0.99f;

                float prevPosX = agent.PosX;
                float prevPosZ = agent.PosZ;
                float botStrideScalar = agent.IsDraugrThrall ? 1.0f : agent.StrideScalar;
                if (botStrideScalar < 0.85f || botStrideScalar > 1.15f)
                {
                    botStrideScalar = 1.0f;
                }

                if (agent.WitnessedHostileSteamId != 0UL &&
                    (now >= agent.WitnessedHostileExpireTime ||
                     !fsm.TryGetSession(agent.WitnessedHostileSteamId, out PlayerSessionState witnessedSess) ||
                     !witnessedSess.IsAlive))
                {
                    agent.WitnessedHostileSteamId = 0UL;
                    agent.WitnessedHostileExpireTime = 0f;
                }

                bool pursuedCombatTarget = false;
                bool hasConfirmedSuspicion = !agent.IsDraugrThrall &&
                                             isClassicFamily &&
                                             session.Role.IsInnocentTeam() &&
                                             _suspicionEngine.GetHighestHostileCandidate(
                                                 session.SteamId,
                                                 cid => fsm.TryGetSession(cid, out PlayerSessionState cs) && cs.IsAlive) != 0UL;
                bool hasActiveDraugrThralls = !agent.IsDraugrThrall &&
                                              ActiveDraugrThrallCount > 0 &&
                                              !session.Role.IsZeroDamageRole();
                PlayerSessionState? hostile = null;
                if (!agent.IsFalling &&
                    isActivePhase &&
                    (agent.IsDraugrThrall || ShouldBotEngageCombat(fsm, session) || hasConfirmedSuspicion || hasActiveDraugrThralls))
                {
                    float aggroRange = isClassicFamily
                        ? Math.Min(CombatAggroRangeMeters, effectiveVisionRange + 4.0f)
                        : CombatAggroRangeMeters;
                    hostile = agent.IsDraugrThrall
                        ? FindNearestDraugrThrallTarget(fsm, session.SteamId, agent.PosX, agent.PosY, agent.PosZ, DraugrThrallAggroRangeMeters)
                        : FindSocialDeductionCombatTarget(
                            fsm,
                            session,
                            agent,
                            now,
                            aggroRange);
                }

                // Staggered human reaction latency: suspicion matrix updates are immediate, while physical
                // combat turn/sprint/callout/fire waits 0.20..0.42s (+0.18s if target is behind FOV).
                bool reactionReadyForCombat = true;
                if (hostile != null && !agent.IsDraugrThrall)
                {
                    if (agent.LastReactedHostileSteamId != hostile.SteamId)
                    {
                        float yawRad = agent.Yaw * (float)(Math.PI / 180.0);
                        float fwdX = (float)Math.Sin(yawRad);
                        float fwdZ = (float)Math.Cos(yawRad);
                        float toHx = hostile.LastX - agent.PosX;
                        float toHz = hostile.LastZ - agent.PosZ;
                        float toHLen = (float)Math.Sqrt(toHx * toHx + toHz * toHz);
                        bool behindFov = toHLen > 0.01f && ((toHx * fwdX + toHz * fwdZ) / toHLen) < 0.25f;
                        float jitter = (((agent.Index * 53 + (int)(Math.Max(0f, now) * 11f)) & 0xFF) / 255.0f) * 0.22f;
                        agent.LastReactedHostileSteamId = hostile.SteamId;
                        agent.ReactionRemainingSec = 0.20f + jitter + (behindFov ? 0.18f : 0f);
                    }

                    if (agent.ReactionRemainingSec > 0f)
                    {
                        agent.ReactionRemainingSec = Math.Max(0f, agent.ReactionRemainingSec - clampedDt);
                    }

                    if (agent.ReactionRemainingSec > 0f)
                    {
                        reactionReadyForCombat = false;
                    }
                }
                else if (hostile == null)
                {
                    agent.LastReactedHostileSteamId = 0UL;
                }

                bool hasNearbySoftSuspect = !agent.IsDraugrThrall &&
                                            isActivePhase &&
                                            isClassicFamily &&
                                            session.Role.IsInnocentTeam() &&
                                            HasNearbySoftSuspicionTarget(fsm, session.SteamId, agent.PosX, agent.PosY, agent.PosZ, 6.5f);
                bool nearCorpseForPace = !agent.IsDraugrThrall &&
                                         isActivePhase &&
                                         HasNearbyCorpse(fsm, agent.PosX, agent.PosY, agent.PosZ, 6.5f);
                float distToGoalSq = (agent.TargetX - agent.PosX) * (agent.TargetX - agent.PosX) +
                                     (agent.TargetZ - agent.PosZ) * (agent.TargetZ - agent.PosZ);
                bool wantsUrgentSprint = !isMovementImpaired &&
                                         !agent.IsDraugrThrall &&
                                         ((hostile != null && reactionReadyForCombat) ||
                                          (cinderStormActive && !fsm.IsPositionUnderActiveArenaRoof(agent.PosX, agent.PosY, agent.PosZ)) ||
                                          (distToGoalSq > 100.0f && !hasNearbySoftSuspect && !nearCorpseForPace && !agent.HeadingToTester && !agent.HeadingToDiviner));
                bool wantsCautiousWalk = !agent.IsDraugrThrall &&
                                         (hasNearbySoftSuspect ||
                                          nearCorpseForPace ||
                                          agent.HeadingToDiviner ||
                                          agent.IsQueuedAtTester ||
                                          (fsm.ActiveMutators & RoundMutator.NiflheimDenseMist) != 0);
                float paceMult = UpdateHumanPaceMultiplier(
                    agent,
                    clampedDt,
                    wantsUrgentSprint,
                    wantsCautiousWalk,
                    isMovementImpaired);
                float effectiveSpeed = baseSpeed * speedMult * botStrideScalar * paceMult;

                if (hostile != null && reactionReadyForCombat)
                {
                    pursuedCombatTarget = true;
                    agent.WaitTimer = 0f;
                    agent.IsCuriosityGlancing = false;
                    ReleaseTesterReservation(agent);
                    agent.HeadingToDiviner = false;
                    agent.CorpseWalkUpUid = 0;
                    _reservedCorpseByBot.Remove(agent.SteamId);

                    if (!agent.IsDraugrThrall && isClassicFamily && session.Role.IsInnocentTeam() &&
                        !IsDraugrThrallSteamId(hostile.SteamId))
                    {
                        TryEmitBotCallout(fsm, agent, session, calloutId: 3, hostile.PlayerName, isTeamRadio: false, now);
                    }

                    string botWeaponPrefab = GetBotWeaponPrefab(agent);
                    bool hasRangedWeapon = !agent.IsDraugrThrall &&
                                           fsm.ActiveGameMode != TttGameMode.Infection &&
                                           fsm.ActiveGameMode != TttGameMode.Murder &&
                                           fsm.ActiveGameMode != TttGameMode.Hunter &&
                                           IsBotRangedWeapon(botWeaponPrefab);

                    float dx = hostile.LastX - agent.PosX;
                    float dy = hostile.LastY - agent.PosY;
                    float dz = hostile.LastZ - agent.PosZ;
                    float horizDistSq = dx * dx + dz * dz;
                    float step = effectiveSpeed * clampedDt;

                    // Check LOS & floor continuity to target: if blocked by a wall/door/void gap in
                    // grounded, blueprint, or DrakkarSkyFleet arenas, route through BotWaypointGraph
                    // instead of walking blind into walls or off ship decks!
                    bool hasDirectLosToTarget;
                    if (canSyncUnity)
                    {
                        hasDirectLosToTarget =
                            HasLineOfSightSafe(
                                agent.PosX,
                                agent.PosY + 1.2f,
                                agent.PosZ,
                                hostile.LastX,
                                hostile.LastY + 1.2f,
                                hostile.LastZ) &&
                            (isGroundedVenue ||
                             IsWaypointEdgeClearSafe(
                                 agent.PosX,
                                 agent.PosY,
                                 agent.PosZ,
                                 hostile.LastX,
                                 hostile.LastY,
                                 hostile.LastZ));
                    }
                    else if (blueprintNav != null)
                    {
                        hasDirectLosToTarget = blueprintNav.IsEdgeTraversable(
                            agent.PosX,
                            agent.PosY,
                            agent.PosZ,
                            hostile.LastX,
                            hostile.LastY,
                            hostile.LastZ);
                    }
                    else
                    {
                        hasDirectLosToTarget = true;
                    }

                    float moveGoalX = hostile.LastX;
                    float moveGoalY = hostile.LastY;
                    float moveGoalZ = hostile.LastZ;
                    bool routingAroundObstacle = false;

                    if (!hasDirectLosToTarget && _waypointGraph.NodeCount >= 2)
                    {
                        if (agent.PursuitTargetSteamId != hostile.SteamId ||
                            now >= agent.NextPursuitRepathTime ||
                            agent.PursuitPathQueue.Count == 0)
                        {
                            agent.PursuitTargetSteamId = hostile.SteamId;
                            agent.NextPursuitRepathTime = now + 0.75f;
                            Func<float, float, float, float, float, float, bool>? pursuitEdgeValidator = null;
                            if (blueprintNav != null && !canSyncUnity)
                            {
                                pursuitEdgeValidator = blueprintNav.IsEdgeTraversable;
                            }
                            (moveGoalX, moveGoalY, moveGoalZ, routingAroundObstacle) = ComputePursuitMoveTargetCore(
                                _waypointGraph,
                                agent.PosX,
                                agent.PosY,
                                agent.PosZ,
                                hostile.LastX,
                                hostile.LastY,
                                hostile.LastZ,
                                hasDirectLos: false,
                                agent.PursuitPathQueue,
                                nodeIdx =>
                                {
                                    (float wx, float wy, float wz) = _waypointGraph.GetNode(nodeIdx);
                                    if (canSyncUnity)
                                    {
                                        return HasLineOfSightSafe(wx, wy + 1.2f, wz, hostile.LastX, hostile.LastY + 1.2f, hostile.LastZ);
                                    }

                                    return blueprintNav == null ||
                                           blueprintNav.IsEdgeTraversable(wx, wy, wz, hostile.LastX, hostile.LastY, hostile.LastZ);
                                },
                                pursuitEdgeValidator);
                        }
                        else
                        {
                            (moveGoalX, moveGoalY, moveGoalZ, routingAroundObstacle) = AdvancePursuitPathQueueCore(
                                _waypointGraph,
                                agent.PosX,
                                agent.PosY,
                                agent.PosZ,
                                hostile.LastX,
                                hostile.LastY,
                                hostile.LastZ,
                                agent.PursuitPathQueue);
                        }
                    }
                    else
                    {
                        agent.PursuitPathQueue.Clear();
                        agent.PursuitTargetSteamId = 0UL;
                    }

                    float navDx = moveGoalX - agent.PosX;
                    float navDy = moveGoalY - agent.PosY;
                    float navDz = moveGoalZ - agent.PosZ;
                    float navHorizDistSq = navDx * navDx + navDz * navDz;

                    if (navHorizDistSq > 0.0001f)
                    {
                        float navHorizDist = (float)Math.Sqrt(navHorizDistSq);
                        float nx = navDx / navHorizDist;
                        float nz = navDz / navHorizDist;
                        float horizDist = (float)Math.Sqrt(Math.Max(0.0001f, horizDistSq));
                        float aimYaw = (float)(Math.Atan2(nx, nz) * (180.0 / Math.PI));
                        agent.DesiredLookYaw = aimYaw;

                        float desiredStandOff = (!routingAroundObstacle && hasRangedWeapon) ? 7.5f : 1.35f;
                        bool isMeleeEngage = !hasRangedWeapon && horizDist <= CombatMeleeRangeMeters + 0.8f;
                        ulong meleeExcludeId = isMeleeEngage ? hostile.SteamId : 0UL;

                        if (routingAroundObstacle || horizDist > desiredStandOff)
                        {
                            float moveDist = routingAroundObstacle
                                ? Math.Min(step, navHorizDist)
                                : Math.Min(step, horizDist - Math.Min(1.2f, desiredStandOff));
                            if (moveDist > 0f)
                            {
                                (float steerX, float steerZ, float socialSpeedMult) = ApplySocialSteeringAndSeparation(
                                    agent,
                                    session,
                                    fsm,
                                    nx,
                                    nz,
                                    effectiveSpeed,
                                    moveDist,
                                    meleeExcludeId,
                                    isGroundedVenue,
                                    canSyncUnity,
                                    blueprintNav);
                                moveDist *= socialSpeedMult;
                                agent.MoveDirX = steerX;
                                agent.MoveDirZ = steerZ;

                                float stepDy = navDy * Math.Min(1f, moveDist / Math.Max(0.01f, navHorizDist));
                                if (isGroundedVenue)
                                {
                                    AdvanceGroundedBotMovement(
                                        agent,
                                        fsm,
                                        steerX,
                                        steerZ,
                                        moveDist,
                                        stepDy,
                                        clampedDt,
                                        canSyncUnity,
                                        isOceanFjord);
                                }
                                else
                                {
                                    if (AdvanceBlueprintOrSkyBotMovement(
                                            agent,
                                            steerX,
                                            steerZ,
                                            moveDist,
                                            stepDy,
                                            clampedDt,
                                            canSyncUnity,
                                            blueprintNav))
                                    {
                                        agent.PursuitPathQueue.Clear();
                                        agent.NextPursuitRepathTime = 0f;
                                    }
                                }
                            }
                        }
                        else if (hasRangedWeapon && horizDist > CombatRangedMinDistanceMeters)
                        {
                            // Lateral combat strafe while holding ranged engagement distance.
                            float strafeSign = ((agent.Index + (int)now) % 2 == 0) ? 1f : -1f;
                            float strafeStep = step * 0.45f;
                            float strafeDirX = -nz * strafeSign;
                            float strafeDirZ = nx * strafeSign;
                            agent.MoveDirX = strafeDirX;
                            agent.MoveDirZ = strafeDirZ;
                            if (isGroundedVenue)
                            {
                                AdvanceGroundedBotMovement(
                                    agent,
                                    fsm,
                                    strafeDirX,
                                    strafeDirZ,
                                    strafeStep,
                                    0f,
                                    clampedDt,
                                    canSyncUnity,
                                    isOceanFjord);
                            }
                            else
                            {
                                AdvanceBlueprintOrSkyBotMovement(
                                    agent,
                                    strafeDirX,
                                    strafeDirZ,
                                    strafeStep,
                                    0f,
                                    clampedDt,
                                    canSyncUnity,
                                    blueprintNav);
                            }
                        }
                        else
                        {
                            // Close-quarters footwork: ranged bots kite diagonally back/sideways when
                            // rushed inside CombatRangedMinDistanceMeters; melee bots circle-strafe
                            // instead of freezing motionless at standoff distance.
                            float strafeSign = ((agent.Index + (int)(now * 0.5f)) % 2 == 0) ? 1f : -1f;
                            float cqcStep = hasRangedWeapon ? (step * 0.50f) : (step * 0.30f);
                            float cqcDirX = hasRangedWeapon ? (-nx * 0.70f - nz * strafeSign * 0.70f) : (-nz * strafeSign);
                            float cqcDirZ = hasRangedWeapon ? (-nz * 0.70f + nx * strafeSign * 0.70f) : (nx * strafeSign);
                            agent.MoveDirX = cqcDirX;
                            agent.MoveDirZ = cqcDirZ;
                            if (isGroundedVenue)
                            {
                                AdvanceGroundedBotMovement(
                                    agent,
                                    fsm,
                                    cqcDirX,
                                    cqcDirZ,
                                    cqcStep,
                                    0f,
                                    clampedDt,
                                    canSyncUnity,
                                    isOceanFjord);
                            }
                            else
                            {
                                AdvanceBlueprintOrSkyBotMovement(
                                    agent,
                                    cqcDirX,
                                    cqcDirZ,
                                    cqcStep,
                                    0f,
                                    clampedDt,
                                    canSyncUnity,
                                    blueprintNav);
                            }
                        }

                        SlewBotYawToward(agent, aimYaw, clampedDt);
                    }

                    // Re-evaluate post-step distance for ranged (18m) or melee (2.2m) attack.
                    float postDx = hostile.LastX - agent.PosX;
                    float postDy = hostile.LastY - agent.PosY;
                    float postDz = hostile.LastZ - agent.PosZ;
                    float postDistSq = postDx * postDx + postDy * postDy + postDz * postDz;
                    float maxRangedRange = Math.Min(CombatRangedRangeMeters, effectiveVisionRange);

                    if (hasRangedWeapon &&
                        postDistSq > CombatRangedMinDistanceMeters * CombatRangedMinDistanceMeters &&
                        postDistSq <= maxRangedRange * maxRangedRange &&
                        agent.AttackCooldown <= 0f &&
                        (!canSyncUnity || HasLineOfSightSafe(agent.PosX, agent.PosY + 1.5f, agent.PosZ, hostile.LastX, hostile.LastY + 1.2f, hostile.LastZ)))
                    {
                        agent.AttackPulse = unchecked((byte)(agent.AttackPulse + 1));
                        agent.AttackCooldown = CombatRangedCooldownSeconds * ComputeDeterministicCooldownJitter(agent.Index, agent.AttackPulse);
                        agent.LastAttackWasRanged = true;
                        agent.MeleeWeaponHoldUntilTime = 0f;
                        agent.ActiveVisualWeaponPrefab = botWeaponPrefab;
                        (string rangedWeaponName, float baseRangedDmg) = ResolveBotRangedWeapon(botWeaponPrefab);
                        float scaledRangedDmg = baseRangedDmg * Math.Max(0.25f, fsm.Settings.WeaponDamageMultiplier);
                        if (!IsDraugrThrallSteamId(hostile.SteamId))
                        {
                            RecordWitnessedAttack(session.SteamId, hostile.SteamId, hostile.LastX, hostile.LastY, hostile.LastZ, fsm);
                        }
                        fsm.ApplyServerHazardDamage(hostile.SteamId, scaledRangedDmg, session.SteamId, rangedWeaponName, ignoreArmor: false);
                    }
                    else if (postDistSq <= CombatMeleeRangeMeters * CombatMeleeRangeMeters && agent.AttackCooldown <= 0f)
                    {
                        agent.AttackPulse = unchecked((byte)(agent.AttackPulse + 1));
                        agent.AttackCooldown = CombatMeleeCooldownSeconds * ComputeDeterministicCooldownJitter(agent.Index, agent.AttackPulse);
                        agent.LastAttackWasRanged = false;
                        // Sync a melee weapon visual before swinging so bow/crossbow bots never swing a bow in melee.
                        agent.ActiveVisualWeaponPrefab = ResolveBotMeleeVisualPrefab(fsm.ActiveGameMode, session.Role, agent.IsDraugrThrall);
                        agent.MeleeWeaponHoldUntilTime = now + 2.5f;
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

                if (!pursuedCombatTarget && !agent.IsFalling)
                {
                    if (agent.PursuitTargetSteamId != 0UL || agent.PursuitPathQueue.Count > 0)
                    {
                        agent.PursuitTargetSteamId = 0UL;
                        agent.PursuitPathQueue.Clear();
                    }

                    bool redirectedByEnvironment = false;

                    // Environmental AI 2.0: During Ashlands Cinder Storm, immediately seek roofed shelter.
                    if (!agent.IsDraugrThrall && cinderStormActive &&
                        !fsm.IsPositionUnderActiveArenaRoof(agent.PosX, agent.PosY, agent.PosZ))
                    {
                        if (TryRedirectToNearestRoofedWaypoint(fsm, agent, waypoints))
                        {
                            agent.WaitTimer = 0f;
                            redirectedByEnvironment = true;
                        }
                    }
                    // Environmental AI 2.0: During Fenrir Eclipse, Innocent-team bots buddy up with Detective / proven ally.
                    else if (!agent.IsDraugrThrall && eclipseActive && isClassicFamily && session.Role.IsInnocentTeam())
                    {
                        if (TryRedirectToEclipseBuddy(fsm, session, agent, blueprintNav))
                        {
                            agent.WaitTimer = 0f;
                            redirectedByEnvironment = true;
                        }
                    }
                    // Detective DNA pursuit: walk toward sampled DNA target until entering sight range.
                    else if (!agent.IsDraugrThrall && isActivePhase && isClassicFamily &&
                             session.Role == TttRole.Detective &&
                             agent.DnaPursuitTargetSteamId != 0UL &&
                             fsm.TryGetSession(agent.DnaPursuitTargetSteamId, out PlayerSessionState dnaTarget) &&
                             dnaTarget.IsAlive)
                    {
                        agent.TargetX = dnaTarget.LastX;
                        agent.TargetY = dnaTarget.LastY;
                        agent.TargetZ = dnaTarget.LastZ;
                        agent.WaitTimer = 0f;
                        redirectedByEnvironment = true;
                    }
                    // LoS corpse walk-up: steer to radial inspection slot until within <= 2.35m.
                    else if (!agent.IsDraugrThrall && isActivePhase && isClassicFamily &&
                             agent.CorpseWalkUpUid > 0)
                    {
                        if (fsm.Corpses.TryGetValue(agent.CorpseWalkUpUid, out CorpseMetadata? targetCorpse))
                        {
                            bool stillNeedsInspect = !targetCorpse.IsPubliclyConfirmed ||
                                                     (session.Role == TttRole.Detective &&
                                                      session.HasDnaScanner &&
                                                      targetCorpse.VictimRole.IsInnocentTeam() &&
                                                      !agent.SampledCorpseUids.Contains(targetCorpse.CorpseUid) &&
                                                      fsm.DnaTracker.HasActiveDna(targetCorpse.CorpseUid, now, out _));
                            if (stillNeedsInspect)
                            {
                                agent.TargetX = agent.CorpseWalkUpX;
                                agent.TargetY = agent.CorpseWalkUpY;
                                agent.TargetZ = agent.CorpseWalkUpZ;
                                agent.PathQueue.Clear();
                                agent.WaitTimer = 0f;
                                redirectedByEnvironment = true;
                            }
                            else
                            {
                                agent.CorpseWalkUpUid = 0;
                                _reservedCorpseByBot.Remove(agent.SteamId);
                            }
                        }
                        else
                        {
                            agent.CorpseWalkUpUid = 0;
                            _reservedCorpseByBot.Remove(agent.SteamId);
                        }
                    }

                    bool botInGroundedWater = isGroundedVenue &&
                                              !isOceanFjord &&
                                              agent.PosY < TttGroundedBotNavMath.WaterEntryThresholdY;
                    if (botInGroundedWater)
                    {
                        agent.WaitTimer = 0f;
                        agent.IsCuriosityGlancing = false;
                        agent.UnwedgeHoldRemaining = 0f;
                        float waterStep = effectiveSpeed * clampedDt;
                        AdvanceGroundedBotMovement(
                            agent,
                            fsm,
                            0f,
                            1f,
                            waterStep,
                            0f,
                            clampedDt,
                            canSyncUnity,
                            isOceanFjord);
                    }
                    else if (!redirectedByEnvironment && agent.WaitTimer > 0f)
                    {
                        agent.WaitTimer = Math.Max(0f, agent.WaitTimer - clampedDt);
                        if (agent.HeadingToDiviner)
                        {
                            float ldx = agent.DivinerLookAtX - agent.PosX;
                            float ldz = agent.DivinerLookAtZ - agent.PosZ;
                            if (ldx * ldx + ldz * ldz > 0.001f)
                            {
                                agent.DesiredLookYaw = (float)(Math.Atan2(ldx, ldz) * (180.0 / Math.PI));
                            }
                        }
                        else if (agent.IsQueuedAtTester)
                        {
                            float qdx = agent.QueuedTesterLookAtX - agent.PosX;
                            float qdz = agent.QueuedTesterLookAtZ - agent.PosZ;
                            if (qdx * qdx + qdz * qdz > 0.001f)
                            {
                                agent.DesiredLookYaw = (float)(Math.Atan2(qdx, qdz) * (180.0 / Math.PI));
                            }
                        }

                        SlewBotYawToward(agent, agent.DesiredLookYaw, clampedDt);
                        if (agent.WaitTimer <= 0f)
                        {
                            if (agent.IsCuriosityGlancing)
                            {
                                agent.IsCuriosityGlancing = false;
                            }
                            else
                            {
                                AssignNextTarget(agent, fsm, waypoints);
                            }
                        }
                    }
                    else
                    {
                        // Brief mid-patrol curiosity glance pauses (0.45-1.10s every 9-16s of patrol walking).
                        if (!agent.IsDraugrThrall && !redirectedByEnvironment && !agent.HeadingToTester)
                        {
                            agent.NextCuriosityPauseCountdown -= clampedDt;
                            if (agent.NextCuriosityPauseCountdown <= 0f)
                            {
                                agent.NextCuriosityPauseCountdown = 9.0f + (((agent.Index * 37 + agent.WaypointCursor * 19) & 0xFF) / 255.0f) * 7.0f;
                                agent.WaitTimer = 0.45f + (((agent.Index * 29 + agent.WaypointCursor * 13) & 0xFF) / 255.0f) * 0.65f;
                                agent.IsCuriosityGlancing = true;
                                float glanceOffset = (((agent.Index + agent.WaypointCursor) & 1) == 0 ? 1f : -1f) *
                                                     (38f + ((agent.Index * 17) % 36));
                                agent.DesiredLookYaw = NormalizeAngleDeg(agent.Yaw + glanceOffset);
                                SlewBotYawToward(agent, agent.DesiredLookYaw, clampedDt);
                                goto PostMovementStep;
                            }
                        }

                        float dx = agent.TargetX - agent.PosX;
                        float dy = agent.TargetY - agent.PosY;
                        float dz = agent.TargetZ - agent.PosZ;
                        float distSq = dx * dx + dz * dz;
                        float step = effectiveSpeed * clampedDt;

                        if (distSq <= WaypointArrivalRadius * WaypointArrivalRadius || distSq <= step * step)
                        {
                            // Smooth arrival without jarring hard position snap; still maintain grounded height clamp.
                            if (isGroundedVenue)
                            {
                                ApplyGroundedVerticalAndWaterClamp(agent, fsm, clampedDt, canSyncUnity, isOceanFjord);
                            }

                            if (agent.PathQueue.Count > 0 && _waypointGraph.NodeCount > 0)
                            {
                                int nextNode = agent.PathQueue[0];
                                agent.PathQueue.RemoveAt(0);
                                if (nextNode >= 0 && nextNode < _waypointGraph.NodeCount)
                                {
                                    (float nx, float ny, float nz) = _waypointGraph.GetNode(nextNode);
                                    if (agent.PathQueue.Count == 0 &&
                                        !agent.HeadingToTester &&
                                        !agent.IsQueuedAtTester &&
                                        !agent.HeadingToDiviner)
                                    {
                                        (nx, nz) = ComputeDeterministicRadialArrivalOffset(
                                            agent.Index,
                                            agent.WaypointCursor,
                                            nx,
                                            ny,
                                            nz,
                                            fsm.ActiveArenaDefinition?.Name ?? fsm.Settings.ActiveArenaName,
                                            fsm.Settings.ArenaCenterX,
                                            fsm.Settings.ArenaCenterZ,
                                            blueprintNav);
                                    }

                                    agent.TargetX = nx;
                                    agent.TargetY = ny;
                                    agent.TargetZ = nz;
                                }
                                else
                                {
                                    agent.WaitTimer = ComputeArrivalPauseSeconds(agent);
                                }
                            }
                            else
                            {
                                agent.WaitTimer = ComputeArrivalPauseSeconds(agent);
                            }
                        }
                        else
                        {
                            float dist = (float)Math.Sqrt(distSq);
                            float nx = dx / dist;
                            float nz = dz / dist;

                            (float steerX, float steerZ, float socialSpeedMult) = ApplySocialSteeringAndSeparation(
                                agent,
                                session,
                                fsm,
                                nx,
                                nz,
                                effectiveSpeed,
                                step,
                                meleeTargetSteamId: 0UL,
                                isGroundedVenue,
                                canSyncUnity,
                                blueprintNav);
                            float socialStep = step * socialSpeedMult;
                            agent.MoveDirX = steerX;
                            agent.MoveDirZ = steerZ;

                            float preMoveYaw = agent.Yaw;
                            if (isGroundedVenue)
                            {
                                AdvanceGroundedBotMovement(
                                    agent,
                                    fsm,
                                    steerX,
                                    steerZ,
                                    socialStep,
                                    dy * Math.Min(1f, socialStep / Math.Max(0.01f, dist)),
                                    clampedDt,
                                    canSyncUnity,
                                    isOceanFjord);
                            }
                            else
                            {
                                if (AdvanceBlueprintOrSkyBotMovement(
                                        agent,
                                        steerX,
                                        steerZ,
                                        socialStep,
                                        dy * Math.Min(1f, socialStep / Math.Max(0.01f, dist)),
                                        clampedDt,
                                        canSyncUnity,
                                        blueprintNav))
                                {
                                    AssignNextTarget(agent, fsm, waypoints);
                                }
                            }

                            // Decouple DesiredLookYaw from MoveDir so bots glance naturally at nearby
                            // players, soft-suspicion suspects, corpses, or Testers while strafing!
                            float moveHeadingYaw = (float)(Math.Atan2(steerX, steerZ) * (180.0 / Math.PI));
                            agent.DesiredLookYaw = ResolveDecoupledSocialLookYaw(
                                agent,
                                session,
                                fsm,
                                moveHeadingYaw,
                                now);
                            agent.Yaw = preMoveYaw;
                            SlewBotYawToward(agent, agent.DesiredLookYaw, clampedDt);
                        }
                    }
                }

                PostMovementStep:
                if (clampedDt > 0.0001f)
                {
                    agent.VelX = (agent.PosX - prevPosX) / clampedDt;
                    agent.VelZ = (agent.PosZ - prevPosZ) / clampedDt;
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

        private void TryInspectNearbyCorpse(
            RoundStateMachine fsm,
            PlayerSessionState botSession,
            BotAgentState agent,
            float now,
            float effectiveVisionRange,
            bool checkUnityLos,
            BotBlueprintNavigationIndex? blueprintNav)
        {
            if (fsm.Corpses.Count == 0)
            {
                return;
            }

            const float immediateInspectRangeMeters = 2.35f;
            const float immediateInspectRangeSq = immediateInspectRangeMeters * immediateInspectRangeMeters;
            float visionRangeSq = effectiveVisionRange * effectiveVisionRange;
            bool isDetectiveWithScanner = botSession.Role == TttRole.Detective && botSession.HasDnaScanner;
            CorpseMetadata? unconfirmedCorpse = null;
            CorpseMetadata? dnaCandidateCorpse = null;
            CorpseMetadata? walkUpCandidate = null;
            float bestWalkUpScore = float.MaxValue;

            foreach (CorpseMetadata corpse in fsm.Corpses.Values)
            {
                float dx = corpse.PosX - agent.PosX;
                float dy = corpse.PosY - agent.PosY;
                float dz = corpse.PosZ - agent.PosZ;
                float distSq = dx * dx + dy * dy + dz * dz;

                bool needsConfirm = !corpse.IsPubliclyConfirmed;
                bool needsDna = isDetectiveWithScanner &&
                                corpse.IsPubliclyConfirmed &&
                                corpse.VictimRole.IsInnocentTeam() &&
                                !agent.SampledCorpseUids.Contains(corpse.CorpseUid) &&
                                fsm.DnaTracker.HasActiveDna(corpse.CorpseUid, now, out _);

                if (distSq <= immediateInspectRangeSq)
                {
                    if (needsConfirm && unconfirmedCorpse == null)
                    {
                        unconfirmedCorpse = corpse;
                    }

                    if (needsDna && dnaCandidateCorpse == null)
                    {
                        dnaCandidateCorpse = corpse;
                    }
                    continue;
                }

                if ((needsConfirm || needsDna) && distSq <= visionRangeSq && Math.Abs(dy) <= 3.0f)
                {
                    bool hasLos = checkUnityLos
                        ? HasLineOfSightSafe(agent.PosX, agent.PosY + 1.5f, agent.PosZ, corpse.PosX, corpse.PosY + 0.7f, corpse.PosZ)
                        : (blueprintNav == null ||
                           !blueprintNav.HitsSolidWall(
                               (agent.PosX + corpse.PosX) * 0.5f,
                               (agent.PosY + corpse.PosY) * 0.5f,
                               (agent.PosZ + corpse.PosZ) * 0.5f));
                    if (!hasLos)
                    {
                        continue;
                    }

                    int occupiedCount = CountBotsReservingCorpse(corpse.CorpseUid, agent.SteamId);
                    float score = distSq + occupiedCount * 64.0f;
                    if (score < bestWalkUpScore)
                    {
                        bestWalkUpScore = score;
                        walkUpCandidate = corpse;
                    }
                }
            }

            if (unconfirmedCorpse != null)
            {
                fsm.HandleServerSearchCorpse(botSession.SteamId, unconfirmedCorpse.CorpseUid, covert: false);
                if (agent.CorpseWalkUpUid == unconfirmedCorpse.CorpseUid)
                {
                    agent.CorpseWalkUpUid = 0;
                    _reservedCorpseByBot.Remove(agent.SteamId);
                }
                if (!agent.IsDraugrThrall && (now - agent.LastCorpseCowerTime) >= 1.2f)
                {
                    float faceDx = unconfirmedCorpse.PosX - agent.PosX;
                    float faceDz = unconfirmedCorpse.PosZ - agent.PosZ;
                    if (faceDx * faceDx + faceDz * faceDz > 0.0001f)
                    {
                        float faceYaw = (float)(Math.Atan2(faceDx, faceDz) * (180.0 / Math.PI));
                        agent.Yaw = faceYaw;
                        agent.DesiredLookYaw = faceYaw;
                    }

                    agent.LastCorpseCowerTime = now;
                    agent.WaitTimer = Math.Max(agent.WaitTimer, 0.9f);
                    SetBotEmote(agent, EmoteKneel, now, 0.9f);
                }
                TryEmitBotCallout(fsm, agent, botSession, calloutId: 4, unconfirmedCorpse.VictimName, isTeamRadio: false, now);
            }

            // Detective bots sample DNA only from publicly confirmed Innocent-team victims (never hunt
            // an Innocent ally who legitimately eliminated a confirmed Traitor or Jackal).
            CorpseMetadata? corpseToSample = null;
            if (isDetectiveWithScanner)
            {
                if (unconfirmedCorpse != null &&
                    unconfirmedCorpse.IsPubliclyConfirmed &&
                    unconfirmedCorpse.VictimRole.IsInnocentTeam() &&
                    !agent.SampledCorpseUids.Contains(unconfirmedCorpse.CorpseUid) &&
                    fsm.DnaTracker.HasActiveDna(unconfirmedCorpse.CorpseUid, now, out _))
                {
                    corpseToSample = unconfirmedCorpse;
                }
                else if (dnaCandidateCorpse != null)
                {
                    corpseToSample = dnaCandidateCorpse;
                }
            }
            if (corpseToSample != null && !agent.SampledCorpseUids.Contains(corpseToSample.CorpseUid))
            {
                agent.SampledCorpseUids.Add(corpseToSample.CorpseUid);
                if (agent.CorpseWalkUpUid == corpseToSample.CorpseUid)
                {
                    agent.CorpseWalkUpUid = 0;
                    _reservedCorpseByBot.Remove(agent.SteamId);
                }
                fsm.HandleServerSampleDna(botSession.SteamId, corpseToSample.CorpseUid);
                ulong dnaTarget = fsm.ResolveEffectiveCorpseDnaForBot(corpseToSample.CorpseUid, now);
                if (dnaTarget != 0UL && dnaTarget != botSession.SteamId)
                {
                    agent.DnaPursuitTargetSteamId = dnaTarget;
                    agent.DnaSampledCorpseUid = corpseToSample.CorpseUid;
                    agent.DnaPursuitExpireTime = corpseToSample.DnaExpireWorldTime > now
                        ? corpseToSample.DnaExpireWorldTime
                        : now + 60.0f;
                }
                return;
            }

            // If no immediate corpse was handled and a visible corpse is within vision range, steer to a 1.2-1.9m radial slot.
            if (unconfirmedCorpse == null && walkUpCandidate != null && agent.CorpseWalkUpUid != walkUpCandidate.CorpseUid)
            {
                (float slotX, float slotZ) = ComputeCorpseRadialInspectionSlot(
                    agent.Index,
                    walkUpCandidate.PosX,
                    walkUpCandidate.PosY,
                    walkUpCandidate.PosZ,
                    fsm.ActiveArenaDefinition?.Name ?? fsm.Settings.ActiveArenaName,
                    fsm.Settings.ArenaCenterX,
                    fsm.Settings.ArenaCenterZ,
                    blueprintNav);
                agent.CorpseWalkUpUid = walkUpCandidate.CorpseUid;
                agent.CorpseWalkUpX = slotX;
                agent.CorpseWalkUpY = walkUpCandidate.PosY;
                agent.CorpseWalkUpZ = slotZ;
                _reservedCorpseByBot[agent.SteamId] = walkUpCandidate.CorpseUid;
            }
        }

        private void RefreshWitnessedHostile(
            RoundStateMachine fsm,
            PlayerSessionState botSession,
            BotAgentState agent,
            float now,
            float visionRange,
            bool checkUnityLos)
        {
            if (botSession.LastDamagedBySteamId != 0UL &&
                botSession.LastDamagedBySteamId != botSession.SteamId &&
                !IsDraugrThrallSteamId(botSession.LastDamagedBySteamId) &&
                (now - botSession.LastDamagedWorldTime) <= 8.0f &&
                fsm.TryGetSession(botSession.LastDamagedBySteamId, out PlayerSessionState selfAttacker) &&
                selfAttacker.IsAlive &&
                selfAttacker.Role != TttRole.Detective &&
                !_suspicionEngine.IsConfirmedHostile(selfAttacker.SteamId, botSession.SteamId) &&
                !_evidencedHostileTargetsThisRound.Contains(botSession.SteamId))
            {
                if (!agent.WitnessedDamageTimeByVictim.TryGetValue(botSession.SteamId, out float lastSelfSeen) ||
                    botSession.LastDamagedWorldTime > lastSelfSeen + 0.0001f)
                {
                    agent.WitnessedDamageTimeByVictim[botSession.SteamId] = botSession.LastDamagedWorldTime;
                    _suspicionEngine.RecordSelfDefense(botSession.SteamId, botSession.LastDamagedBySteamId);
                    agent.WitnessedHostileSteamId = botSession.LastDamagedBySteamId;
                    agent.WitnessedHostileExpireTime = now + 18.0f;
                    return;
                }
            }

            float sightRangeSq = visionRange * visionRange;
            foreach (PlayerSessionState other in fsm.Sessions.Values)
            {
                if (other.SteamId == botSession.SteamId ||
                    IsDraugrThrallSteamId(other.SteamId) ||
                    other.LastDamagedBySteamId == 0UL ||
                    other.LastDamagedBySteamId == botSession.SteamId ||
                    other.LastDamagedBySteamId == other.SteamId ||
                    IsDraugrThrallSteamId(other.LastDamagedBySteamId) ||
                    (now - other.LastDamagedWorldTime) > 4.0f)
                {
                    continue;
                }

                if (agent.WitnessedDamageTimeByVictim.TryGetValue(other.SteamId, out float lastSeen) &&
                    other.LastDamagedWorldTime <= lastSeen + 0.0001f)
                {
                    continue;
                }

                if (_suspicionEngine.IsConfirmedHostile(botSession.SteamId, other.SteamId) ||
                    _evidencedHostileTargetsThisRound.Contains(other.SteamId))
                {
                    agent.WitnessedDamageTimeByVictim[other.SteamId] = other.LastDamagedWorldTime;
                    continue;
                }

                if (fsm.TryGetSession(other.LastDamagedBySteamId, out PlayerSessionState otherAttacker))
                {
                    if (!otherAttacker.IsAlive || otherAttacker.Role == TttRole.Detective)
                    {
                        continue;
                    }

                    bool isSelfDefense = otherAttacker.LastDamagedBySteamId == other.SteamId &&
                                         otherAttacker.LastDamagedWorldTime <= other.LastDamagedWorldTime + 0.0001f &&
                                         (other.LastDamagedWorldTime - otherAttacker.LastDamagedWorldTime) <= 18.0f;
                    bool engagingEvidencedHostile = _suspicionEngine.IsConfirmedHostile(other.LastDamagedBySteamId, other.SteamId);
                    if (isSelfDefense || engagingEvidencedHostile)
                    {
                        agent.WitnessedDamageTimeByVictim[other.SteamId] = other.LastDamagedWorldTime;
                        continue;
                    }
                }

                float dx = other.LastX - agent.PosX;
                float dy = other.LastY - agent.PosY;
                float dz = other.LastZ - agent.PosZ;
                if ((dx * dx + dy * dy + dz * dz) <= sightRangeSq &&
                    (!checkUnityLos || HasLineOfSightSafe(agent.PosX, agent.PosY + 1.5f, agent.PosZ, other.LastX, other.LastY + 1.2f, other.LastZ)))
                {
                    agent.WitnessedDamageTimeByVictim[other.SteamId] = other.LastDamagedWorldTime;
                    _suspicionEngine.RecordWitnessedAttack(botSession.SteamId, other.LastDamagedBySteamId);
                    agent.WitnessedHostileSteamId = other.LastDamagedBySteamId;
                    agent.WitnessedHostileExpireTime = now + 14.0f;
                    return;
                }
            }
        }

        private void ScanVisibleContraband(
            RoundStateMachine fsm,
            PlayerSessionState botSession,
            BotAgentState agent,
            float visionRange,
            bool checkUnityLos)
        {
            float rangeSq = visionRange * visionRange;
            foreach (PlayerSessionState other in fsm.Sessions.Values)
            {
                if (!other.IsAlive ||
                    other.SteamId == botSession.SteamId ||
                    IsDraugrThrallSteamId(other.SteamId))
                {
                    continue;
                }

                if (!TttBotSuspicionEngine.IsContrabandWeapon(other.LastEquippedWeaponName))
                {
                    continue;
                }

                float dx = other.LastX - agent.PosX;
                float dy = other.LastY - agent.PosY;
                float dz = other.LastZ - agent.PosZ;
                if ((dx * dx + dy * dy + dz * dz) <= rangeSq &&
                    (!checkUnityLos || HasLineOfSightSafe(agent.PosX, agent.PosY + 1.5f, agent.PosZ, other.LastX, other.LastY + 1.2f, other.LastZ)))
                {
                    _suspicionEngine.RecordContrabandSighting(botSession.SteamId, other.SteamId, other.LastEquippedWeaponName);
                }
            }
        }

        private void TickDetectiveBotToolkit(
            RoundStateMachine fsm,
            PlayerSessionState detSession,
            BotAgentState agent,
            float now,
            float visionRange,
            bool checkUnityLos)
        {
            // 1. Re-evaluate active DNA sample (handles expiry and Loki's Framing Vial 40s decay)
            //    and lock onto DNA pursuit target once sighted within vision range.
            if (agent.DnaPursuitTargetSteamId != 0UL)
            {
                if (agent.DnaPursuitExpireTime > 0f && now >= agent.DnaPursuitExpireTime)
                {
                    agent.DnaPursuitTargetSteamId = 0UL;
                    agent.DnaSampledCorpseUid = 0;
                    agent.DnaPursuitExpireTime = 0f;
                }
                else if (agent.DnaSampledCorpseUid > 0)
                {
                    ulong resolvedDna = fsm.ResolveEffectiveCorpseDnaForBot(agent.DnaSampledCorpseUid, now);
                    if (resolvedDna == 0UL || resolvedDna == detSession.SteamId)
                    {
                        agent.DnaPursuitTargetSteamId = 0UL;
                        agent.DnaSampledCorpseUid = 0;
                        agent.DnaPursuitExpireTime = 0f;
                    }
                    else if (resolvedDna != agent.DnaPursuitTargetSteamId)
                    {
                        agent.DnaPursuitTargetSteamId = resolvedDna;
                        agent.PursuitPathQueue.Clear();
                        agent.PursuitTargetSteamId = 0UL;
                    }
                }

                if (agent.DnaPursuitTargetSteamId != 0UL)
                {
                    if (!fsm.TryGetSession(agent.DnaPursuitTargetSteamId, out PlayerSessionState dnaTarget) || !dnaTarget.IsAlive)
                    {
                        agent.DnaPursuitTargetSteamId = 0UL;
                        agent.DnaSampledCorpseUid = 0;
                        agent.DnaPursuitExpireTime = 0f;
                    }
                    else
                    {
                        float dx = dnaTarget.LastX - agent.PosX;
                        float dy = dnaTarget.LastY - agent.PosY;
                        float dz = dnaTarget.LastZ - agent.PosZ;
                        if ((dx * dx + dy * dy + dz * dz) <= visionRange * visionRange &&
                            (!checkUnityLos || HasLineOfSightSafe(agent.PosX, agent.PosY + 1.5f, agent.PosZ, dnaTarget.LastX, dnaTarget.LastY + 1.2f, dnaTarget.LastZ)))
                        {
                            _suspicionEngine.RecordDnaMatch(detSession.SteamId, dnaTarget.SteamId);
                            TryEmitBotCallout(fsm, agent, detSession, calloutId: 3, dnaTarget.PlayerName, isTeamRadio: false, now);
                        }
                    }
                }
            }

            // 2. Activate nearby Dvergr Tester when a single unverified suspect enters the chamber.
            if (now < agent.NextGadgetCheckTime)
            {
                return;
            }

            agent.NextGadgetCheckTime = now + 2.0f;
            IReadOnlyList<(string Id, float X, float Y, float Z)> testers = fsm.TrapController.GetTesters();
            if (testers == null || testers.Count == 0)
            {
                return;
            }

            float interactSq = TttConstants.MaxInteractionDistanceMeters * TttConstants.MaxInteractionDistanceMeters;
            for (int t = 0; t < testers.Count; t++)
            {
                (string testerId, float tx, float ty, float tz) = testers[t];
                float adx = agent.PosX - tx;
                float ady = agent.PosY - ty;
                float adz = agent.PosZ - tz;
                if ((adx * adx + ady * ady + adz * adz) > interactSq)
                {
                    continue;
                }

                float chamberRadius = fsm.TrapController.GetTesterScanRadius(testerId);
                float chamberSq = chamberRadius * chamberRadius;
                PlayerSessionState? chamberSubject = null;
                int countInChamber = 0;
                foreach (PlayerSessionState s in fsm.Sessions.Values)
                {
                    if (!s.IsAlive || IsDraugrThrallSteamId(s.SteamId))
                    {
                        continue;
                    }

                    float sdx = s.LastX - tx;
                    float sdy = s.LastY - ty;
                    float sdz = s.LastZ - tz;
                    if ((sdx * sdx + sdy * sdy + sdz * sdz) <= chamberSq)
                    {
                        chamberSubject = s;
                        countInChamber++;
                    }
                }

                if (countInChamber == 1 &&
                    chamberSubject != null &&
                    chamberSubject.SteamId != detSession.SteamId &&
                    !_suspicionEngine.IsProvenInnocent(detSession.SteamId, chamberSubject.SteamId))
                {
                    bool wasSabotaged = fsm.TrapController.IsTesterSabotaged(testerId);
                    if (fsm.TrapController.TryActivateTester(detSession.SteamId, testerId, now, fsm, out _))
                    {
                        bool isTraitorRed = (chamberSubject.Role == TttRole.Traitor) ^ wasSabotaged;
                        RecordTesterResult(chamberSubject.SteamId, isTraitorRed, tx, ty, tz, fsm);
                        TryEmitBotCallout(
                            fsm,
                            agent,
                            detSession,
                            calloutId: isTraitorRed ? 3 : 2,
                            chamberSubject.PlayerName,
                            isTeamRadio: false,
                            now);
                        break;
                    }
                }
            }
        }

        private void TickTraitorBotPlaybook(
            RoundStateMachine fsm,
            PlayerSessionState traitorSession,
            BotAgentState agent,
            float now)
        {
            if (now < agent.NextGadgetCheckTime)
            {
                return;
            }

            agent.NextGadgetCheckTime = now + 2.5f;

            int witnesses = CountNearbyNonTraitorWitnesses(
                fsm,
                traitorSession.SteamId,
                agent.PosX,
                agent.PosY,
                agent.PosZ,
                TraitorWitnessRangeMeters);

            // 1. Covert gadgets (strictly 0 non-Traitor witnesses within 16m).
            if (witnesses == 0 && traitorSession.Credits >= 1)
            {
                if (fsm.Settings.EnableSabotageEvents &&
                    fsm.ActiveEclipseRemainingSeconds <= 0f &&
                    now >= fsm.NextEclipseAllowedAt &&
                    fsm.TryTriggerEclipseBlackout(traitorSession.SteamId, out _))
                {
                    traitorSession.Credits = Math.Max(0, traitorSession.Credits - 1);
                    TryEmitBotCallout(fsm, agent, traitorSession, calloutId: 1, "Fenrir Eclipse", isTeamRadio: true, now);
                    return;
                }

                if (fsm.Settings.EnableSabotageEvents &&
                    fsm.ActiveEclipseRemainingSeconds <= 0f &&
                    fsm.ActiveRavenFogRemainingSeconds <= 0f &&
                    fsm.TryTriggerRavenFog(traitorSession.SteamId, out _))
                {
                    TryEmitBotCallout(fsm, agent, traitorSession, calloutId: 1, "Odin's Raven Fog", isTeamRadio: true, now);
                    return;
                }

                if (fsm.Settings.EnableMeadHallFeast && !agent.HasPoisonedMeadThisRound)
                {
                    bool purchased = !fsm.SuppressNetworkCalls && CanSpawnUnityAvatarsSafe()
                        ? TryPoisonBanquetMeadForBotSafe(traitorSession, agent)
                        : true;
                    if (purchased)
                    {
                        if (fsm.SuppressNetworkCalls || !CanSpawnUnityAvatarsSafe())
                        {
                            traitorSession.Credits = Math.Max(0, traitorSession.Credits - 1);
                        }
                        agent.HasPoisonedMeadThisRound = true;
                        TryEmitBotCallout(fsm, agent, traitorSession, calloutId: 5, "Banquet Mead", isTeamRadio: true, now);
                        return;
                    }
                }
            }

            // 2. Press nearby TraitorButton arena traps when an Innocent/Detective is near the trap
            //    (or covertly arm SabotageTester when no witnesses are nearby).
            IReadOnlyList<TraitorButtonDef> buttons = fsm.TrapController.GetButtons();
            if (buttons == null || buttons.Count == 0)
            {
                return;
            }

            const float victimNearTrapSq = 12.0f * 12.0f;
            for (int i = 0; i < buttons.Count; i++)
            {
                TraitorButtonDef btn = buttons[i];
                if (now < btn.NextReadyWorldTime)
                {
                    continue;
                }

                float maxBtnRange = Math.Max(3.5f, btn.ActivationRange) + 1.5f;
                float bdx = agent.PosX - btn.PosX;
                float bdy = agent.PosY - btn.PosY;
                float bdz = agent.PosZ - btn.PosZ;
                if ((bdx * bdx + bdy * bdy + bdz * bdz) > maxBtnRange * maxBtnRange)
                {
                    continue;
                }

                bool shouldTrigger = btn.Action == TraitorButtonAction.SabotageTester &&
                                     witnesses == 0 &&
                                     !fsm.TrapController.IsTesterSabotaged(btn.TargetTag);
                if (!shouldTrigger)
                {
                    foreach (PlayerSessionState s in fsm.Sessions.Values)
                    {
                        if (!s.IsAlive || s.Role == TttRole.Traitor || s.Role == TttRole.None || IsDraugrThrallSteamId(s.SteamId))
                        {
                            continue;
                        }

                        float vdx = s.LastX - btn.PosX;
                        float vdy = s.LastY - btn.PosY;
                        float vdz = s.LastZ - btn.PosZ;
                        if ((vdx * vdx + vdy * vdy + vdz * vdz) <= victimNearTrapSq)
                        {
                            shouldTrigger = true;
                            break;
                        }
                    }
                }

                if (shouldTrigger && fsm.TrapController.TryActivateButton(traitorSession.SteamId, btn.ButtonId, now, fsm))
                {
                    TryEmitBotCallout(fsm, agent, traitorSession, calloutId: 7, btn.Label, isTeamRadio: true, now);
                    break;
                }
            }
        }

        private void TryEmitBotCallout(
            RoundStateMachine fsm,
            BotAgentState agent,
            PlayerSessionState botSession,
            int calloutId,
            string? targetName,
            bool isTeamRadio,
            float now)
        {
            if (now < agent.NextCalloutAllowedTime)
            {
                return;
            }

            agent.NextCalloutAllowedTime = now + BotCalloutCooldownSeconds;
            if (!agent.IsDraugrThrall && calloutId == 3)
            {
                SetBotEmote(agent, EmotePoint, now, 2.2f);
            }
            fsm.HandleServerQuickCallout(botSession.SteamId, calloutId, targetName ?? string.Empty, isTeamRadio);
        }

        private static void SetBotEmote(BotAgentState agent, byte emoteCode, float now, float durationSec)
        {
            agent.EmoteCode = emoteCode;
            agent.EmoteUntilTime = now + Math.Max(0.5f, durationSec);
        }

        private static bool IsBotOnWinningTeam(PlayerSessionState session, WinningTeam winner)
        {
            return winner switch
            {
                WinningTeam.Traitors => session.Role == TttRole.Traitor,
                WinningTeam.Murderer => session.Role == TttRole.Traitor,
                WinningTeam.Infected => session.Role == TttRole.Infected,
                WinningTeam.Hunter => session.Role == TttRole.Hunter,
                WinningTeam.Duelist => session.IsAlive,
                WinningTeam.Innocents => session.Role.IsInnocentTeam(),
                WinningTeam.Jester => session.Role == TttRole.Jester,
                WinningTeam.Jackal => session.Role == TttRole.Jackal,
                _ => false
            };
        }

        private byte SelectPostWinEmoteNonEchoing(BotAgentState agent, TttRole role, float now)
        {
            byte[] pool = (role == TttRole.Traitor || role == TttRole.Jackal || role == TttRole.Jester || role == TttRole.Hunter)
                ? PostWinEvilEmoteCandidates
                : PostWinGoodEmoteCandidates;
            int beat = Math.Max(0, (int)(now / 3.5f));
            return SelectNonEchoingEmoteFrom(agent, pool, agent.Index + beat, radiusMeters: 8.5f, now);
        }

        private byte SelectNonEchoingEmoteFrom(
            BotAgentState agent,
            byte[] candidates,
            int startIndex,
            float radiusMeters,
            float now)
        {
            if (candidates == null || candidates.Length == 0)
            {
                return EmoteNone;
            }

            int baseIdx = Math.Abs(startIndex) % candidates.Length;
            for (int offset = 0; offset < candidates.Length; offset++)
            {
                byte candidate = candidates[(baseIdx + offset) % candidates.Length];
                if (!HasNearbyBotPlayingEmote(agent, candidate, radiusMeters, now))
                {
                    return candidate;
                }
            }

            return EmoteNone;
        }

        internal bool HasNearbyBotPlayingEmote(ulong selfSteamId, byte emoteCode, float radiusMeters, float now)
        {
            if (!_bots.TryGetValue(selfSteamId, out BotAgentState? self))
            {
                return false;
            }

            return HasNearbyBotPlayingEmote(self, emoteCode, radiusMeters, now);
        }

        internal void SetBotEmoteForTest(ulong botSteamId, byte emoteCode, float now, float durationSec)
        {
            if (_bots.TryGetValue(botSteamId, out BotAgentState? agent))
            {
                SetBotEmote(agent, emoteCode, now, durationSec);
            }
        }

        internal byte TrySelectNonEchoingEmoteForTest(ulong botSteamId, byte[] candidates, float radiusMeters, float now)
        {
            if (!_bots.TryGetValue(botSteamId, out BotAgentState? agent))
            {
                return EmoteNone;
            }

            return SelectNonEchoingEmoteFrom(agent, candidates, agent.Index, radiusMeters, now);
        }

        private bool HasNearbyBotPlayingEmote(BotAgentState self, byte emoteCode, float radiusMeters, float now)
        {
            if (emoteCode == EmoteNone || radiusMeters <= 0f)
            {
                return false;
            }

            float radiusSq = radiusMeters * radiusMeters;
            foreach (BotAgentState other in _bots.Values)
            {
                if (other.SteamId == self.SteamId ||
                    other.IsDraugrThrall ||
                    other.EmoteCode != emoteCode ||
                    other.EmoteUntilTime <= now)
                {
                    continue;
                }

                float dx = other.PosX - self.PosX;
                float dy = other.PosY - self.PosY;
                float dz = other.PosZ - self.PosZ;
                if (dx * dx + dy * dy + dz * dz <= radiusSq)
                {
                    return true;
                }
            }

            return false;
        }

        private static string SelectRoundBotWeaponPrefab(int roundId, int botIndex)
        {
            int idx = Math.Abs(roundId ^ Math.Max(0, botIndex - 1)) % BotWeaponPrefabs.Length;
            return BotWeaponPrefabs[idx];
        }

        private static void TryUpgradeBotWeaponAtArenaSpawns(RoundStateMachine fsm, BotAgentState agent)
        {
            ArenaDefinition? arena = fsm.ActiveArenaDefinition;
            if (arena == null || arena.WeaponSpawns == null || arena.WeaponSpawns.Count == 0)
            {
                return;
            }

            float ox = fsm.Settings.ArenaCenterX;
            float oy = fsm.Settings.ArenaElevationY;
            float oz = fsm.Settings.ArenaCenterZ;
            const float pickupSq = 2.2f * 2.2f;

            for (int i = 0; i < arena.WeaponSpawns.Count; i++)
            {
                LootMarkerDef sp = arena.WeaponSpawns[i];
                float dx = (ox + sp.X) - agent.PosX;
                float dy = (oy + sp.Y) - agent.PosY;
                float dz = (oz + sp.Z) - agent.PosZ;
                if (dx * dx + dz * dz <= pickupSq && Math.Abs(dy) <= 2.2f)
                {
                    int pick = Math.Abs((fsm.CurrentRoundId ^ agent.Index) + i) % BotUpgradeWeaponPrefabs.Length;
                    agent.AssignedWeaponPrefab = BotUpgradeWeaponPrefabs[pick];
                    agent.HasUpgradedWeaponThisRound = true;
                    return;
                }
            }
        }

        private static float ComputeDeterministicCooldownJitter(int botIndex, byte attackPulse)
        {
            uint h = unchecked((uint)(botIndex * 2654435761u ^ attackPulse * 2246822519u));
            h ^= h >> 15;
            float frac = (h & 0xFFFFu) / 65535.0f;
            return 0.86f + frac * 0.28f; // +/- 14% jitter
        }

        private static float UpdateHumanPaceMultiplier(
            BotAgentState agent,
            float dt,
            bool wantsUrgentSprint,
            bool wantsCautiousWalk,
            bool isMovementImpaired)
        {
            if (agent.IsDraugrThrall)
            {
                agent.CurrentPaceMultiplier = 1.0f;
                return 1.0f;
            }

            if (agent.SprintBurstCooldown > 0f)
            {
                agent.SprintBurstCooldown = Math.Max(0f, agent.SprintBurstCooldown - dt);
            }

            if (isMovementImpaired)
            {
                agent.SprintBurstRemaining = 0f;
            }
            else if (agent.SprintBurstRemaining > 0f)
            {
                agent.SprintBurstRemaining = Math.Max(0f, agent.SprintBurstRemaining - dt);
                if (agent.SprintBurstRemaining <= 0f)
                {
                    agent.SprintBurstCooldown = 3.5f + (((agent.Index * 41 + agent.WaypointCursor * 17) & 0xFF) / 255.0f) * 3.5f;
                }
            }
            else if (wantsUrgentSprint && agent.SprintBurstCooldown <= 0f)
            {
                agent.SprintBurstRemaining = 1.3f + (((agent.Index * 29 + agent.WaypointCursor * 23) & 0xFF) / 255.0f) * 1.3f;
            }

            float targetPace;
            if (!isMovementImpaired && agent.SprintBurstRemaining > 0f)
            {
                targetPace = 1.48f;
            }
            else if (wantsCautiousWalk)
            {
                targetPace = 0.72f;
            }
            else
            {
                targetPace = 1.0f;
            }

            float blend = 1.0f - (float)Math.Exp(-6.0f * Math.Max(0.001f, dt));
            agent.CurrentPaceMultiplier += (targetPace - agent.CurrentPaceMultiplier) * blend;
            return agent.CurrentPaceMultiplier;
        }

        private bool HasNearbySoftSuspicionTarget(
            RoundStateMachine fsm,
            ulong observerSteamId,
            float x,
            float y,
            float z,
            float rangeMeters)
        {
            float rangeSq = rangeMeters * rangeMeters;
            foreach (PlayerSessionState other in fsm.Sessions.Values)
            {
                if (!other.IsAlive || other.SteamId == observerSteamId || IsDraugrThrallSteamId(other.SteamId))
                {
                    continue;
                }

                float susp = _suspicionEngine.GetSuspicion(observerSteamId, other.SteamId);
                if (susp < 25f || susp >= TttBotSuspicionEngine.HostileThreshold)
                {
                    continue;
                }

                float dx = other.LastX - x;
                float dy = other.LastY - y;
                float dz = other.LastZ - z;
                if (Math.Abs(dy) <= TttGroundedBotNavMath.SocialVerticalBandMeters &&
                    dx * dx + dz * dz <= rangeSq)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasNearbyCorpse(RoundStateMachine fsm, float x, float y, float z, float rangeMeters)
        {
            if (fsm.Corpses.Count == 0)
            {
                return false;
            }

            float rangeSq = rangeMeters * rangeMeters;
            foreach (CorpseMetadata corpse in fsm.Corpses.Values)
            {
                float dx = corpse.PosX - x;
                float dy = corpse.PosY - y;
                float dz = corpse.PosZ - z;
                if (Math.Abs(dy) <= 2.5f && dx * dx + dz * dz <= rangeSq)
                {
                    return true;
                }
            }

            return false;
        }

        private (float SteerX, float SteerZ, float SpeedMult) ApplySocialSteeringAndSeparation(
            BotAgentState agent,
            PlayerSessionState botSession,
            RoundStateMachine fsm,
            float desiredDirX,
            float desiredDirZ,
            float selfSpeed,
            float moveDist,
            ulong meleeTargetSteamId,
            bool isGroundedVenue,
            bool canSyncUnity,
            BotBlueprintNavigationIndex? blueprintNav)
        {
            _socialNeighborsScratch.Clear();
            bool checkSoftSuspicion = !agent.IsDraugrThrall && botSession.Role.IsInnocentTeam();

            foreach (PlayerSessionState other in fsm.Sessions.Values)
            {
                if (!other.IsAlive || other.SteamId == agent.SteamId)
                {
                    continue;
                }

                if (Math.Abs(other.LastY - agent.PosY) > TttGroundedBotNavMath.SocialVerticalBandMeters)
                {
                    continue;
                }

                float ovx = 0f;
                float ovz = 0f;
                if (other.IsBot && _bots.TryGetValue(other.SteamId, out BotAgentState? otherBot))
                {
                    ovx = otherBot.VelX;
                    ovz = otherBot.VelZ;
                }

                bool isSoftSuspicious = false;
                if (checkSoftSuspicion)
                {
                    float susp = _suspicionEngine.GetSuspicion(agent.SteamId, other.SteamId);
                    isSoftSuspicious = susp >= 25f && susp < TttBotSuspicionEngine.HostileThreshold;
                }

                _socialNeighborsScratch.Add(new SocialNeighborSample(
                    other.SteamId,
                    other.LastX,
                    other.LastY,
                    other.LastZ,
                    ovx,
                    ovz,
                    other.IsBot,
                    isMeleeTarget: other.SteamId == meleeTargetSteamId,
                    isSoftSuspicious: isSoftSuspicious));
            }

            SocialSteeringResult res = TttGroundedBotNavMath.ComputeSocialSteeringAndSeparation(
                agent.SteamId,
                agent.PosX,
                agent.PosY,
                agent.PosZ,
                desiredDirX,
                desiredDirZ,
                selfSpeed,
                _socialNeighborsScratch);

            // Apply personal-space separation push ONLY when validated walkable and wall-free.
            if ((res.PushX != 0f || res.PushZ != 0f) && !agent.IsFalling)
            {
                float candX = agent.PosX + res.PushX;
                float candZ = agent.PosZ + res.PushZ;
                float midX = (agent.PosX + candX) * 0.5f;
                float midZ = (agent.PosZ + candZ) * 0.5f;
                bool pushSafe = true;

                if (blueprintNav != null && !canSyncUnity)
                {
                    pushSafe = blueprintNav.HasWalkableSupport(candX, agent.PosY, candZ) &&
                               blueprintNav.HasWalkableSupport(midX, agent.PosY, midZ) &&
                               !blueprintNav.HitsSolidWall(candX, agent.PosY, candZ) &&
                               !blueprintNav.HitsSolidWall(midX, agent.PosY, midZ);
                }
                else if (canSyncUnity && !isGroundedVenue)
                {
                    float pushDist = (float)Math.Sqrt(res.PushX * res.PushX + res.PushZ * res.PushZ);
                    pushSafe = pushDist > 1e-4f &&
                               HasSolidDeckFloorAtSafe(candX, agent.PosY, candZ, out _) &&
                               !CastPieceWhiskerSafe(
                                   new Vector3(agent.PosX, agent.PosY + 0.9f, agent.PosZ),
                                   new Vector3(res.PushX / pushDist, 0f, res.PushZ / pushDist),
                                   pushDist + 0.25f,
                                   out _);
                }

                if (pushSafe)
                {
                    agent.PosX = candX;
                    agent.PosZ = candZ;
                }
            }

            if (!res.AppliedAvoidance)
            {
                return (desiredDirX, desiredDirZ, res.SpeedMultiplier);
            }

            // Validate avoided heading against blueprint walls & DrakkarSkyFleet gangplank edges.
            if (blueprintNav != null && !canSyncUnity)
            {
                float probe = Math.Max(moveDist, 0.55f);
                float px = agent.PosX + res.DirX * probe;
                float pz = agent.PosZ + res.DirZ * probe;
                float mx = agent.PosX + res.DirX * (probe * 0.5f);
                float mz = agent.PosZ + res.DirZ * (probe * 0.5f);
                if (!blueprintNav.HasWalkableSupport(px, agent.PosY, pz) ||
                    !blueprintNav.HasWalkableSupport(mx, agent.PosY, mz) ||
                    blueprintNav.HitsSolidWall(px, agent.PosY, pz) ||
                    blueprintNav.HitsSolidWall(mx, agent.PosY, mz))
                {
                    return (desiredDirX, desiredDirZ, res.SpeedMultiplier);
                }
            }

            return (res.DirX, res.DirZ, res.SpeedMultiplier);
        }

        private float ResolveDecoupledSocialLookYaw(
            BotAgentState agent,
            PlayerSessionState botSession,
            RoundStateMachine fsm,
            float moveHeadingYaw,
            float now)
        {
            if (agent.IsDraugrThrall)
            {
                return moveHeadingYaw;
            }

            // Continue active social glance until expiry while target stays within 6.5m.
            if (agent.SocialGlanceTargetSteamId != 0UL && now < agent.SocialGlanceUntilTime)
            {
                if (fsm.TryGetSession(agent.SocialGlanceTargetSteamId, out PlayerSessionState glanceTarget) &&
                    glanceTarget.IsAlive &&
                    Math.Abs(glanceTarget.LastY - agent.PosY) <= 2.2f)
                {
                    float gdx = glanceTarget.LastX - agent.PosX;
                    float gdz = glanceTarget.LastZ - agent.PosZ;
                    if (gdx * gdx + gdz * gdz <= 6.5f * 6.5f && gdx * gdx + gdz * gdz > 0.04f)
                    {
                        return (float)(Math.Atan2(gdx, gdz) * (180.0 / Math.PI));
                    }
                }

                agent.SocialGlanceTargetSteamId = 0UL;
                agent.SocialGlanceUntilTime = 0f;
            }

            if (now >= agent.NextSocialGlanceAllowedTime)
            {
                const float glanceRangeSq = 6.5f * 6.5f;
                PlayerSessionState? bestTarget = null;
                float bestPriority = float.MinValue;

                foreach (PlayerSessionState other in fsm.Sessions.Values)
                {
                    if (!other.IsAlive || other.SteamId == agent.SteamId || IsDraugrThrallSteamId(other.SteamId))
                    {
                        continue;
                    }

                    if (Math.Abs(other.LastY - agent.PosY) > 2.2f)
                    {
                        continue;
                    }

                    float dx = other.LastX - agent.PosX;
                    float dz = other.LastZ - agent.PosZ;
                    float dSq = dx * dx + dz * dz;
                    if (dSq > glanceRangeSq || dSq < 0.25f)
                    {
                        continue;
                    }

                    float susp = botSession.Role.IsInnocentTeam()
                        ? _suspicionEngine.GetSuspicion(agent.SteamId, other.SteamId)
                        : 0f;
                    float priority = (susp > 0f ? 100f + susp : 0f) + (!other.IsBot ? 15f : 0f) - dSq;
                    if (priority > bestPriority)
                    {
                        bestPriority = priority;
                        bestTarget = other;
                    }
                }

                if (bestTarget != null)
                {
                    float glanceDur = 0.9f + (((agent.Index * 31 + (int)(Math.Max(0f, now) * 5f)) & 0xFF) / 255.0f) * 1.3f;
                    agent.SocialGlanceTargetSteamId = bestTarget.SteamId;
                    agent.SocialGlanceUntilTime = now + glanceDur;
                    agent.NextSocialGlanceAllowedTime = agent.SocialGlanceUntilTime + 1.8f + ((agent.Index % 3) * 0.6f);
                    return (float)(Math.Atan2(bestTarget.LastX - agent.PosX, bestTarget.LastZ - agent.PosZ) * (180.0 / Math.PI));
                }

                // Glance toward a nearby corpse or Tester chamber while passing.
                foreach (CorpseMetadata corpse in fsm.Corpses.Values)
                {
                    float cdx = corpse.PosX - agent.PosX;
                    float cdz = corpse.PosZ - agent.PosZ;
                    if (Math.Abs(corpse.PosY - agent.PosY) <= 2.2f && cdx * cdx + cdz * cdz <= glanceRangeSq && cdx * cdx + cdz * cdz > 0.25f)
                    {
                        return (float)(Math.Atan2(cdx, cdz) * (180.0 / Math.PI));
                    }
                }
            }

            return moveHeadingYaw;
        }

        private static void SlewBotYawToward(BotAgentState agent, float targetYawDeg, float dt)
        {
            float maxRateDegPerSec = 240.0f + ((agent.Index * 19) % 141); // 240..380 deg/s
            float maxStep = maxRateDegPerSec * Math.Max(0.001f, dt);
            float delta = DeltaAngleDeg(agent.Yaw, targetYawDeg);
            if (Math.Abs(delta) <= maxStep)
            {
                agent.Yaw = NormalizeAngleDeg(targetYawDeg);
            }
            else
            {
                agent.Yaw = NormalizeAngleDeg(agent.Yaw + Math.Sign(delta) * maxStep);
            }
        }

        private static float DeltaAngleDeg(float current, float target)
        {
            float diff = (target - current) % 360f;
            if (diff > 180f) diff -= 360f;
            if (diff < -180f) diff += 360f;
            return diff;
        }

        private static float NormalizeAngleDeg(float deg)
        {
            float m = deg % 360f;
            return m < 0f ? m + 360f : m;
        }

        private static float ComputeArrivalPauseSeconds(BotAgentState agent)
        {
            if (agent.HeadingToTester)
            {
                return TesterPauseSeconds;
            }

            if (agent.IsQueuedAtTester)
            {
                return 2.4f + ((agent.Index % 3) * 0.45f);
            }

            if (agent.HeadingToDiviner)
            {
                return 1.1f + (((agent.Index * 23 + agent.WaypointCursor * 11) & 0xFF) / 255.0f) * 0.7f; // 1.1..1.8s
            }

            return ComputeRandomizedWaypointPauseSeconds(agent.Index, agent.WaypointCursor);
        }

        private static (float X, float Y, float Z) ResolveSeparatedSpawnPosition(
            int botIndex,
            float rawX,
            float rawY,
            float rawZ,
            IReadOnlyList<(float x, float y, float z)> waypoints,
            List<(float X, float Y, float Z)> placed,
            string arenaName,
            float arenaCenterX,
            float arenaCenterZ,
            BotBlueprintNavigationIndex? blueprintNav)
        {
            const float minSepSq = 1.5f * 1.5f;

            bool IsClearOfPlaced(float cx, float cy, float cz)
            {
                for (int p = 0; p < placed.Count; p++)
                {
                    if (Math.Abs(placed[p].Y - cy) > 2.2f)
                    {
                        continue;
                    }

                    float dx = placed[p].X - cx;
                    float dz = placed[p].Z - cz;
                    if (dx * dx + dz * dz < minSepSq)
                    {
                        return false;
                    }
                }

                return true;
            }

            bool IsValidNav(float cx, float cy, float cz)
            {
                return blueprintNav == null ||
                       (blueprintNav.HasWalkableSupport(cx, cy, cz) && !blueprintNav.HitsSolidWall(cx, cy, cz));
            }

            (float baseX, float baseZ) = ClampBotSpawnClearOfArenaHazards(arenaName, arenaCenterX, arenaCenterZ, rawX, rawZ);
            if (IsClearOfPlaced(baseX, rawY, baseZ) && IsValidNav(baseX, rawY, baseZ))
            {
                return (baseX, rawY, baseZ);
            }

            // Try alternate waypoints that satisfy >= 1.5m spawn separation first.
            for (int offset = 1; offset < waypoints.Count; offset++)
            {
                int idx = (botIndex - 1 + offset) % waypoints.Count;
                (float wx, float wy, float wz) = waypoints[idx];
                (float cx, float cz) = ClampBotSpawnClearOfArenaHazards(arenaName, arenaCenterX, arenaCenterZ, wx, wz);
                if (IsClearOfPlaced(cx, wy, cz) && IsValidNav(cx, wy, cz))
                {
                    return (cx, wy, cz);
                }
            }

            // Fallback: deterministic radial ring around base spawn validated via blueprintNav.
            float[] radii = { 1.65f, 2.20f, 2.85f };
            for (int rIdx = 0; rIdx < radii.Length; rIdx++)
            {
                float r = radii[rIdx];
                for (int k = 0; k < 8; k++)
                {
                    float ang = ((botIndex * 47f + k * 45f) % 360f) * (float)(Math.PI / 180.0);
                    float cx = baseX + (float)Math.Cos(ang) * r;
                    float cz = baseZ + (float)Math.Sin(ang) * r;
                    (cx, cz) = ClampBotSpawnClearOfArenaHazards(arenaName, arenaCenterX, arenaCenterZ, cx, cz);
                    if (IsClearOfPlaced(cx, rawY, cz) && IsValidNav(cx, rawY, cz))
                    {
                        return (cx, rawY, cz);
                    }
                }
            }

            return (baseX, rawY, baseZ);
        }

        private static (float X, float Z) ComputeDeterministicRadialArrivalOffset(
            int botIndex,
            int waypointCursor,
            float baseX,
            float baseY,
            float baseZ,
            string arenaName,
            float arenaCenterX,
            float arenaCenterZ,
            BotBlueprintNavigationIndex? blueprintNav)
        {
            float radius = 0.55f + (((botIndex * 31 + waypointCursor * 17) & 0xFF) / 255.0f) * 0.60f; // 0.55..1.15m
            float baseAngleDeg = (botIndex * 137.508f + waypointCursor * 43.0f) % 360f;
            float[] deltas = { 0f, 90f, -90f, 180f };

            for (int i = 0; i < deltas.Length; i++)
            {
                float rad = (baseAngleDeg + deltas[i]) * (float)(Math.PI / 180.0);
                float cx = baseX + (float)Math.Cos(rad) * radius;
                float cz = baseZ + (float)Math.Sin(rad) * radius;
                (cx, cz) = ClampBotSpawnClearOfArenaHazards(arenaName, arenaCenterX, arenaCenterZ, cx, cz);

                if (blueprintNav == null ||
                    (blueprintNav.HasWalkableSupport(cx, baseY, cz) &&
                     !blueprintNav.HitsSolidWall(cx, baseY, cz) &&
                     !blueprintNav.HitsSolidWall((baseX + cx) * 0.5f, baseY, (baseZ + cz) * 0.5f)))
                {
                    return (cx, cz);
                }
            }

            return (baseX, baseZ);
        }

        private static (float X, float Z) ComputeCorpseRadialInspectionSlot(
            int botIndex,
            float corpseX,
            float corpseY,
            float corpseZ,
            string arenaName,
            float arenaCenterX,
            float arenaCenterZ,
            BotBlueprintNavigationIndex? blueprintNav)
        {
            float radius = 1.20f + ((botIndex % 5) * 0.175f); // 1.20..1.90m
            float baseAngleDeg = (botIndex * 72.0f) % 360f;
            for (int k = 0; k < 8; k++)
            {
                float rad = (baseAngleDeg + k * 45.0f) * (float)(Math.PI / 180.0);
                float cx = corpseX + (float)Math.Cos(rad) * radius;
                float cz = corpseZ + (float)Math.Sin(rad) * radius;
                (cx, cz) = ClampBotSpawnClearOfArenaHazards(arenaName, arenaCenterX, arenaCenterZ, cx, cz);
                if (blueprintNav == null ||
                    (blueprintNav.HasWalkableSupport(cx, corpseY, cz) && !blueprintNav.HitsSolidWall(cx, corpseY, cz)))
                {
                    return (cx, cz);
                }
            }

            return (corpseX, corpseZ);
        }

        private int CountBotsReservingCorpse(int corpseUid, ulong excludeSteamId)
        {
            int count = 0;
            foreach (KeyValuePair<ulong, int> kv in _reservedCorpseByBot)
            {
                if (kv.Key != excludeSteamId && kv.Value == corpseUid)
                {
                    count++;
                }
            }

            return count;
        }

        private bool IsNodeReservedByOtherBot(int nodeIndex, ulong selfSteamId)
        {
            foreach (KeyValuePair<ulong, int> kv in _reservedNodeByBot)
            {
                if (kv.Key != selfSteamId && kv.Value == nodeIndex)
                {
                    return true;
                }
            }

            return false;
        }

        private void RemoveBotFromAllTesterQueues(ulong botSteamId)
        {
            foreach (List<ulong> queue in _testerQueueByTesterId.Values)
            {
                queue.Remove(botSteamId);
            }
        }

        private void ReleaseTesterReservation(BotAgentState agent)
        {
            if (!string.IsNullOrEmpty(agent.ReservedTesterId) &&
                _testerQueueByTesterId.TryGetValue(agent.ReservedTesterId, out List<ulong>? queue))
            {
                queue.Remove(agent.SteamId);
            }

            agent.ReservedTesterId = string.Empty;
            agent.HeadingToTester = false;
            agent.IsQueuedAtTester = false;
        }

        private bool TryAcquireOrQueueTester(
            BotAgentState agent,
            string testerId,
            float tx,
            float ty,
            float tz,
            RoundStateMachine fsm,
            BotBlueprintNavigationIndex? blueprintNav,
            out float goalX,
            out float goalY,
            out float goalZ,
            out bool isChamberOccupant)
        {
            string key = string.IsNullOrWhiteSpace(testerId) ? "__default_tester__" : testerId;
            if (!_testerQueueByTesterId.TryGetValue(key, out List<ulong>? queue))
            {
                queue = new List<ulong>(4);
                _testerQueueByTesterId[key] = queue;
            }

            // Prune dead or disconnected entries from this Tester's queue.
            for (int i = queue.Count - 1; i >= 0; i--)
            {
                ulong qid = queue[i];
                if (!fsm.TryGetSession(qid, out PlayerSessionState qs) || !qs.IsAlive || !_bots.ContainsKey(qid))
                {
                    queue.RemoveAt(i);
                }
            }

            int existingSlot = queue.IndexOf(agent.SteamId);
            if (existingSlot < 0)
            {
                queue.Add(agent.SteamId);
                existingSlot = queue.Count - 1;
            }

            agent.ReservedTesterId = key;
            goalY = ty;

            if (existingSlot == 0)
            {
                isChamberOccupant = true;
                goalX = tx;
                goalZ = tz;
                agent.HeadingToTester = true;
                agent.IsQueuedAtTester = false;
                return true;
            }

            // 2nd+ bot queues at a 2.8-3.6m exterior observation slot (> GetTesterScanRadius) so countInChamber == 1 never deadlocks!
            isChamberOccupant = false;
            agent.HeadingToTester = false;
            agent.IsQueuedAtTester = true;
            agent.QueuedTesterLookAtX = tx;
            agent.QueuedTesterLookAtZ = tz;

            float scanRadius = fsm.TrapController.GetTesterScanRadius(testerId);
            float queueRadius = Math.Max(scanRadius + 0.55f, 2.8f + (((existingSlot + agent.Index) % 3) * 0.40f)); // 2.8..3.6m
            string arenaName = fsm.ActiveArenaDefinition?.Name ?? fsm.Settings.ActiveArenaName;
            float baseAngle = ((existingSlot * 75f + agent.Index * 41f) % 360f);

            for (int k = 0; k < 8; k++)
            {
                float rad = (baseAngle + k * 45f) * (float)(Math.PI / 180.0);
                float cx = tx + (float)Math.Cos(rad) * queueRadius;
                float cz = tz + (float)Math.Sin(rad) * queueRadius;
                (cx, cz) = ClampBotSpawnClearOfArenaHazards(arenaName, fsm.Settings.ArenaCenterX, fsm.Settings.ArenaCenterZ, cx, cz);
                float distFromCenterSq = (cx - tx) * (cx - tx) + (cz - tz) * (cz - tz);
                if (distFromCenterSq > (scanRadius + 0.35f) * (scanRadius + 0.35f) &&
                    (blueprintNav == null || (blueprintNav.HasWalkableSupport(cx, ty, cz) && !blueprintNav.HitsSolidWall(cx, ty, cz))))
                {
                    goalX = cx;
                    goalZ = cz;
                    return true;
                }
            }

            // If no valid exterior queue slot exists nearby, release queue and let bot pick another patrol node.
            queue.Remove(agent.SteamId);
            agent.ReservedTesterId = string.Empty;
            agent.IsQueuedAtTester = false;
            goalX = tx;
            goalZ = tz;
            return false;
        }

        private static bool HasNearbyLivingSession(
            RoundStateMachine fsm,
            ulong selfSteamId,
            float x,
            float y,
            float z,
            float rangeMeters)
        {
            float rangeSq = rangeMeters * rangeMeters;
            foreach (PlayerSessionState other in fsm.Sessions.Values)
            {
                if (!other.IsAlive || other.SteamId == selfSteamId || IsDraugrThrallSteamId(other.SteamId))
                {
                    continue;
                }

                float dx = other.LastX - x;
                float dy = other.LastY - y;
                float dz = other.LastZ - z;
                if (dx * dx + dy * dy + dz * dz <= rangeSq)
                {
                    return true;
                }
            }

            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsNearLitArenaHearthSafe(float x, float y, float z)
        {
            return TttValheimTwistsRuntime.IsNearLitArenaHearth(
                new Vector3(x, y, z),
                HearthSocialHubEngine.HearthGatherRadiusMeters);
        }

        private bool TryRedirectToNearestRoofedWaypoint(
            RoundStateMachine fsm,
            BotAgentState agent,
            IReadOnlyList<(float x, float y, float z)> waypoints)
        {
            float bestScore = float.MaxValue;
            int bestIdx = -1;
            for (int i = 0; i < waypoints.Count; i++)
            {
                (float wx, float wy, float wz) = waypoints[i];
                if (!fsm.IsPositionUnderActiveArenaRoof(wx, wy, wz))
                {
                    continue;
                }

                float dx = wx - agent.PosX;
                float dy = wy - agent.PosY;
                float dz = wz - agent.PosZ;
                float score = dx * dx + dy * dy + dz * dz;

                // Penalize roofed waypoints already occupied or targeted by other bots so bots spread out under shelter.
                foreach (BotAgentState other in _bots.Values)
                {
                    if (other.SteamId == agent.SteamId || other.IsDraugrThrall)
                    {
                        continue;
                    }

                    float odx = other.TargetX - wx;
                    float odz = other.TargetZ - wz;
                    if (odx * odx + odz * odz <= 4.0f)
                    {
                        score += 64.0f;
                    }
                }

                if (score < bestScore)
                {
                    bestScore = score;
                    bestIdx = i;
                }
            }

            if (bestIdx < 0)
            {
                return false;
            }

            (float tx, float ty, float tz) = waypoints[bestIdx];
            BotBlueprintNavigationIndex? blueprintNav = GetActiveBlueprintNavIndex(fsm);
            (tx, tz) = ComputeDeterministicRadialArrivalOffset(
                agent.Index,
                agent.WaypointCursor,
                tx,
                ty,
                tz,
                fsm.ActiveArenaDefinition?.Name ?? fsm.Settings.ActiveArenaName,
                fsm.Settings.ArenaCenterX,
                fsm.Settings.ArenaCenterZ,
                blueprintNav);
            agent.TargetX = tx;
            agent.TargetY = ty;
            agent.TargetZ = tz;
            agent.PathQueue.Clear();
            return true;
        }

        private bool TryRedirectToEclipseBuddy(
            RoundStateMachine fsm,
            PlayerSessionState botSession,
            BotAgentState agent,
            BotBlueprintNavigationIndex? blueprintNav)
        {
            PlayerSessionState? bestBuddy = null;
            float bestScore = float.MaxValue;

            foreach (PlayerSessionState ally in fsm.Sessions.Values)
            {
                if (!ally.IsAlive ||
                    ally.SteamId == botSession.SteamId ||
                    IsDraugrThrallSteamId(ally.SteamId) ||
                    _suspicionEngine.IsConfirmedHostile(botSession.SteamId, ally.SteamId))
                {
                    continue;
                }

                bool isTrustedBuddy = ally.Role == TttRole.Detective ||
                                      _suspicionEngine.IsProvenInnocent(botSession.SteamId, ally.SteamId);
                if (!isTrustedBuddy)
                {
                    continue;
                }

                float dx = ally.LastX - agent.PosX;
                float dy = ally.LastY - agent.PosY;
                float dz = ally.LastZ - agent.PosZ;
                float dSq = dx * dx + dy * dy + dz * dz;
                if (dSq < bestScore)
                {
                    bestScore = dSq;
                    bestBuddy = ally;
                }
            }

            if (bestBuddy == null || bestScore <= EclipseBuddyDistanceMeters * EclipseBuddyDistanceMeters)
            {
                return false;
            }

            // Fan out followers onto distinct angular bearings (2.2-4.2m ring, botIndex * 72 deg) validated via blueprintNav.
            float ringRadius = 2.2f + ((agent.Index % 5) * 0.5f);
            float baseAngleDeg = (agent.Index * 72.0f) % 360.0f;
            float goalX = bestBuddy.LastX;
            float goalZ = bestBuddy.LastZ;
            string arenaName = fsm.ActiveArenaDefinition?.Name ?? fsm.Settings.ActiveArenaName;

            for (int k = 0; k < 5; k++)
            {
                float rad = (baseAngleDeg + k * 72.0f) * (float)(Math.PI / 180.0);
                float cx = bestBuddy.LastX + (float)Math.Cos(rad) * ringRadius;
                float cz = bestBuddy.LastZ + (float)Math.Sin(rad) * ringRadius;
                (cx, cz) = ClampBotSpawnClearOfArenaHazards(arenaName, fsm.Settings.ArenaCenterX, fsm.Settings.ArenaCenterZ, cx, cz);
                if (blueprintNav == null ||
                    (blueprintNav.HasWalkableSupport(cx, bestBuddy.LastY, cz) &&
                     !blueprintNav.HitsSolidWall(cx, bestBuddy.LastY, cz)))
                {
                    goalX = cx;
                    goalZ = cz;
                    break;
                }
            }

            agent.TargetX = goalX;
            agent.TargetY = bestBuddy.LastY;
            agent.TargetZ = goalZ;
            agent.PathQueue.Clear();
            return true;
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

        private PlayerSessionState? FindSocialDeductionCombatTarget(
            RoundStateMachine fsm,
            PlayerSessionState bot,
            BotAgentState agent,
            float now,
            float maxRangeMeters)
        {
            _ = now;
            if (bot.Role.IsZeroDamageRole())
            {
                return null;
            }

            bool isClassicFamily = fsm.ActiveGameMode == TttGameMode.ClassicTtt ||
                                   fsm.ActiveGameMode == TttGameMode.JackalHunt;

            // Innocent-team bots engage ONLY candidates confirmed hostile by TttBotSuspicionEngine (>= 80 evidence)
            // — 100% zero RDM even when BotCombatInClassic = true!
            if (isClassicFamily && bot.Role.IsInnocentTeam())
            {
                PlayerSessionState? confirmed = FindNearestHostileTarget(fsm, bot, agent.PosX, agent.PosY, agent.PosZ, maxRangeMeters, _suspicionEngine);
                return confirmed ?? FindNearestDraugrThrallHostile(fsm, bot, agent.PosX, agent.PosY, agent.PosZ, maxRangeMeters);
            }

            if (!ShouldBotEngageCombat(fsm, bot))
            {
                return FindNearestDraugrThrallHostile(fsm, bot, agent.PosX, agent.PosY, agent.PosZ, maxRangeMeters);
            }

            // Traitor bots in ClassicTTT/JackalHunt wait until <= 1 non-Traitor witness is within 16m (or Eclipse is active)
            // before ambushing regular players, while still fighting back against hostile Draugr Thralls.
            if (isClassicFamily && bot.Role == TttRole.Traitor && fsm.ActiveEclipseRemainingSeconds <= 0f)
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

            return FindNearestHostileTarget(fsm, bot, agent.PosX, agent.PosY, agent.PosZ, maxRangeMeters, _suspicionEngine);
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

        internal static bool IsHostileTarget(
            RoundStateMachine fsm,
            PlayerSessionState bot,
            PlayerSessionState candidate,
            TttBotSuspicionEngine? suspicion = null)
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
                               suspicion != null &&
                               suspicion.IsConfirmedHostile(bot.SteamId, candidate.SteamId)),
                _ => false
            };
        }

        private static PlayerSessionState? FindNearestHostileTarget(
            RoundStateMachine fsm,
            PlayerSessionState bot,
            float bx,
            float by,
            float bz,
            float maxRangeMeters,
            TttBotSuspicionEngine? suspicion = null)
        {
            float bestDistSq = maxRangeMeters * maxRangeMeters;
            PlayerSessionState? best = null;

            foreach (PlayerSessionState candidate in fsm.Sessions.Values)
            {
                if (!IsHostileTarget(fsm, bot, candidate, suspicion))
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

        private static string GetBotWeaponPrefab(BotAgentState agent)
        {
            if (agent.IsDraugrThrall)
            {
                return TttWeaponIds.DraugrClaws;
            }

            if (!string.IsNullOrWhiteSpace(agent.AssignedWeaponPrefab))
            {
                return agent.AssignedWeaponPrefab;
            }

            return BotWeaponPrefabs[Math.Max(0, agent.Index - 1) % BotWeaponPrefabs.Length];
        }

        private static (string WeaponName, float BaseDamage) ResolveBotRangedWeapon(string weaponPrefab)
        {
            if (string.Equals(weaponPrefab, TttWeaponIds.Arbalest, StringComparison.OrdinalIgnoreCase))
            {
                return ("Marksman Arbalest", 28f);
            }

            if (string.Equals(weaponPrefab, TttWeaponIds.DvergrRepeater, StringComparison.OrdinalIgnoreCase))
            {
                return ("Dvergr Repeater", 18f);
            }

            if (string.Equals(weaponPrefab, TttWeaponIds.HuntsmanBow, StringComparison.OrdinalIgnoreCase))
            {
                return ("Huntsman Bow", 22f);
            }

            return ("Huntsman Bow", 22f);
        }

        internal BotBlueprintNavigationIndex? GetActiveBlueprintNavIndex(RoundStateMachine? fsm)
        {
            ArenaDefinition? arena = fsm?.ActiveArenaDefinition;
            if (arena == null ||
                arena.Pieces.Count == 0 ||
                TttGroundedSiteLocator.IsOpenWorldArenaName(arena.Name) ||
                TttGroundedSiteLocator.IsOpenWorldArenaName(fsm!.Settings.ActiveArenaName))
            {
                return null;
            }

            float ox = fsm!.Settings.ArenaCenterX;
            float oy = fsm.Settings.ArenaElevationY;
            float oz = fsm.Settings.ArenaCenterZ;

            if (_blueprintNavIndex != null &&
                ReferenceEquals(_blueprintNavSourceArena, arena) &&
                Math.Abs(_blueprintNavOriginX - ox) < 0.01f &&
                Math.Abs(_blueprintNavOriginY - oy) < 0.01f &&
                Math.Abs(_blueprintNavOriginZ - oz) < 0.01f)
            {
                return _blueprintNavIndex;
            }

            _blueprintNavSourceArena = arena;
            _blueprintNavOriginX = ox;
            _blueprintNavOriginY = oy;
            _blueprintNavOriginZ = oz;
            _blueprintNavIndex = BotBlueprintNavigationIndex.Build(arena, ox, oy, oz);
            return _blueprintNavIndex;
        }

        private void BuildWaypointGraphForArena(
            IReadOnlyList<(float x, float y, float z)> waypoints,
            bool validatePhysics,
            RoundStateMachine? fsm = null)
        {
            BotBlueprintNavigationIndex? blueprintNav = fsm != null ? GetActiveBlueprintNavIndex(fsm) : null;

            if (validatePhysics && blueprintNav != null)
            {
                _waypointGraph.Build(waypoints, (x1, y1, z1, x2, y2, z2) =>
                    blueprintNav.IsEdgeTraversable(x1, y1, z1, x2, y2, z2) &&
                    IsWaypointEdgeClearSafe(x1, y1, z1, x2, y2, z2));
            }
            else if (validatePhysics)
            {
                _waypointGraph.Build(waypoints, IsWaypointEdgeClearSafe);
            }
            else if (blueprintNav != null)
            {
                _waypointGraph.Build(waypoints, blueprintNav.IsEdgeTraversable);
            }
            else
            {
                _waypointGraph.Build(waypoints);
            }
        }

        internal static float ComputeRandomizedWaypointPauseSeconds(int botIndex, int waypointCursor)
        {
            uint h = unchecked((uint)(botIndex * 73856093 ^ waypointCursor * 19349663 ^ 0x5A17B3C1));
            h ^= h >> 13;
            h = unchecked(h * 1274126177u);
            h ^= h >> 16;
            float frac = (h & 0xFFFFu) / 65535.0f;
            return RegularWaypointPauseMinSeconds + frac * (RegularWaypointPauseMaxSeconds - RegularWaypointPauseMinSeconds);
        }

        internal static string ResolveBotMeleeVisualPrefab(TttGameMode mode, TttRole role, bool isDraugrThrall)
        {
            if (isDraugrThrall || mode == TttGameMode.Infection || role == TttRole.Infected)
            {
                return TttWeaponIds.DraugrClaws;
            }

            if (mode == TttGameMode.Murder && role == TttRole.Traitor)
            {
                return "KnifeFlint";
            }

            if (mode == TttGameMode.Hunter || role == TttRole.Hunter)
            {
                return TttShopItemIds.AssassinDagger;
            }

            return TttWeaponIds.Crowbar;
        }

        private static string ResolveEffectiveVisualWeaponPrefab(BotAgentState agent, float now)
        {
            if (agent.IsDraugrThrall)
            {
                return TttWeaponIds.DraugrClaws;
            }

            if (now < agent.MeleeWeaponHoldUntilTime && !string.IsNullOrWhiteSpace(agent.ActiveVisualWeaponPrefab))
            {
                return agent.ActiveVisualWeaponPrefab;
            }

            return GetBotWeaponPrefab(agent);
        }

        internal static (float GoalX, float GoalY, float GoalZ, bool UsedWaypoint) ComputePursuitMoveTargetCore(
            BotWaypointGraph graph,
            float agentX,
            float agentY,
            float agentZ,
            float targetX,
            float targetY,
            float targetZ,
            bool hasDirectLos,
            List<int> pursuitPathQueue,
            Func<int, bool>? isNodeVisibleToTarget = null,
            Func<float, float, float, float, float, float, bool>? isDirectEdgeTraversable = null)
        {
            if (hasDirectLos || graph == null || graph.NodeCount < 2)
            {
                pursuitPathQueue?.Clear();
                return (targetX, targetY, targetZ, false);
            }

            int startNode = graph.FindNearestNode(agentX, agentY, agentZ, isDirectEdgeTraversable);
            int goalNode = -1;
            float bestGoalDistSq = float.MaxValue;

            if (isNodeVisibleToTarget != null)
            {
                for (int i = 0; i < graph.NodeCount; i++)
                {
                    (float nx, float ny, float nz) = graph.GetNode(i);
                    float dx = nx - targetX;
                    float dy = ny - targetY;
                    float dz = nz - targetZ;
                    float dSq = dx * dx + dy * dy + dz * dz;
                    if (dSq < bestGoalDistSq && isNodeVisibleToTarget(i))
                    {
                        bestGoalDistSq = dSq;
                        goalNode = i;
                    }
                }
            }

            if (goalNode < 0)
            {
                goalNode = graph.FindNearestNode(targetX, targetY, targetZ);
            }

            if (startNode < 0 || goalNode < 0 || startNode == goalNode)
            {
                pursuitPathQueue?.Clear();
                return (targetX, targetY, targetZ, false);
            }

            List<int> path = graph.FindPath(startNode, goalNode);
            if (path.Count == 0)
            {
                pursuitPathQueue?.Clear();
                return (targetX, targetY, targetZ, false);
            }

            pursuitPathQueue.Clear();
            // If walking directly from current agent position to path[0] crosses a wall or void gap
            // (e.g. DrakkarSkyFleet gunwale toward gangplank far end), visit startNode first.
            if (isDirectEdgeTraversable != null)
            {
                (float fx, float fy, float fz) = graph.GetNode(path[0]);
                if (!isDirectEdgeTraversable(agentX, agentY, agentZ, fx, fy, fz))
                {
                    pursuitPathQueue.Add(startNode);
                }
            }

            for (int i = 0; i < path.Count; i++)
            {
                pursuitPathQueue.Add(path[i]);
            }

            return AdvancePursuitPathQueueCore(graph, agentX, agentY, agentZ, targetX, targetY, targetZ, pursuitPathQueue);
        }

        internal static (float GoalX, float GoalY, float GoalZ, bool UsedWaypoint) AdvancePursuitPathQueueCore(
            BotWaypointGraph graph,
            float agentX,
            float agentZ,
            float fallbackTargetX,
            float fallbackTargetY,
            float fallbackTargetZ,
            List<int> pursuitPathQueue)
        {
            return AdvancePursuitPathQueueCore(
                graph,
                agentX,
                float.NaN,
                agentZ,
                fallbackTargetX,
                fallbackTargetY,
                fallbackTargetZ,
                pursuitPathQueue);
        }

        internal static (float GoalX, float GoalY, float GoalZ, bool UsedWaypoint) AdvancePursuitPathQueueCore(
            BotWaypointGraph graph,
            float agentX,
            float agentY,
            float agentZ,
            float fallbackTargetX,
            float fallbackTargetY,
            float fallbackTargetZ,
            List<int> pursuitPathQueue)
        {
            const float arriveSq = 0.85f * 0.85f;
            bool checkVertical = !float.IsNaN(agentY) && !float.IsInfinity(agentY);
            while (pursuitPathQueue.Count > 0)
            {
                int nextIdx = pursuitPathQueue[0];
                if (nextIdx < 0 || nextIdx >= graph.NodeCount)
                {
                    pursuitPathQueue.RemoveAt(0);
                    continue;
                }

                (float wx, float wy, float wz) = graph.GetNode(nextIdx);
                float dx = wx - agentX;
                float dz = wz - agentZ;
                bool verticalOk = !checkVertical || Math.Abs(wy - agentY) <= 1.75f;
                if (dx * dx + dz * dz <= arriveSq && verticalOk && pursuitPathQueue.Count > 1)
                {
                    pursuitPathQueue.RemoveAt(0);
                    continue;
                }

                return (wx, wy, wz, true);
            }

            return (fallbackTargetX, fallbackTargetY, fallbackTargetZ, false);
        }

        internal static bool ComputeDeckEdgeGuardStepCore(
            float posX,
            float posZ,
            float dirX,
            float dirZ,
            float moveDist,
            int turnBiasSign,
            Func<float, float, bool> hasSolidFloorAt,
            out float nextX,
            out float nextZ,
            out float outDirX,
            out float outDirZ)
        {
            (float normX, float normZ) = TttGroundedBotNavMath.RotateHorizontalDirection(dirX, dirZ, 0f);
            float probeDist = Math.Max(moveDist, 0.55f);

            float candX = posX + normX * probeDist;
            float candZ = posZ + normZ * probeDist;
            if (hasSolidFloorAt == null || hasSolidFloorAt(candX, candZ))
            {
                nextX = posX + normX * moveDist;
                nextZ = posZ + normZ * moveDist;
                outDirX = normX;
                outDirZ = normZ;
                return true;
            }

            float sign = turnBiasSign >= 0 ? 1f : -1f;
            float[] altAngles = { 45f * sign, -45f * sign, 90f * sign, -90f * sign, 135f * sign, -135f * sign };
            for (int i = 0; i < altAngles.Length; i++)
            {
                (float ax, float az) = TttGroundedBotNavMath.RotateHorizontalDirection(normX, normZ, altAngles[i]);
                if (hasSolidFloorAt(posX + ax * probeDist, posZ + az * probeDist))
                {
                    nextX = posX + ax * moveDist;
                    nextZ = posZ + az * moveDist;
                    outDirX = ax;
                    outDirZ = az;
                    return true;
                }
            }

            nextX = posX;
            nextZ = posZ;
            outDirX = normX;
            outDirZ = normZ;
            return false;
        }

        private static bool AdvanceBlueprintOrSkyBotMovement(
            BotAgentState agent,
            float desiredDirX,
            float desiredDirZ,
            float moveDist,
            float fallbackDeltaY,
            float dt,
            bool canSyncUnity,
            BotBlueprintNavigationIndex? blueprintNav = null)
        {
            (float dirX, float dirZ) = TttGroundedBotNavMath.RotateHorizontalDirection(desiredDirX, desiredDirZ, 0f);
            int turnBias = (agent.Index & 1) == 0 ? 1 : -1;

            if (!canSyncUnity)
            {
                if (blueprintNav != null)
                {
                    float probeDist = Math.Max(moveDist, 0.55f);
                    float landFrac = Math.Min(1.0f, moveDist / probeDist);
                    bool canBlueprintStep = ComputeDeckEdgeGuardStepCore(
                        agent.PosX,
                        agent.PosZ,
                        dirX,
                        dirZ,
                        moveDist,
                        turnBias,
                        (px, pz) =>
                        {
                            float sdx = px - agent.PosX;
                            float sdz = pz - agent.PosZ;
                            float lx = agent.PosX + sdx * landFrac;
                            float lz = agent.PosZ + sdz * landFrac;
                            float q1x = agent.PosX + sdx * 0.33f;
                            float q1z = agent.PosZ + sdz * 0.33f;
                            float q2x = agent.PosX + sdx * 0.66f;
                            float q2z = agent.PosZ + sdz * 0.66f;
                            return blueprintNav.HasWalkableSupport(px, agent.PosY, pz) &&
                                   blueprintNav.HasWalkableSupport(lx, agent.PosY, lz) &&
                                   blueprintNav.HasWalkableSupport(q1x, agent.PosY, q1z) &&
                                   blueprintNav.HasWalkableSupport(q2x, agent.PosY, q2z) &&
                                   !blueprintNav.HitsSolidWall(px, agent.PosY, pz) &&
                                   !blueprintNav.HitsSolidWall(lx, agent.PosY, lz) &&
                                   !blueprintNav.HitsSolidWall(q1x, agent.PosY, q1z) &&
                                   !blueprintNav.HitsSolidWall(q2x, agent.PosY, q2z);
                        },
                        out float bpNextX,
                        out float bpNextZ,
                        out float bpDirX,
                        out float bpDirZ);

                    bool escapedHatchLip = false;
                    if (!canBlueprintStep && !blueprintNav.HasWalkableSupport(agent.PosX, agent.PosY, agent.PosZ))
                    {
                        // Agent spawned over a stairwell hatch or deck lip (outside 0.35m floor pad):
                        // step directly toward the nearest adjacent solid floor within 1.0m without clipping walls.
                        float[] escapeAngles = { 0f, 45f * turnBias, -45f * turnBias, 90f * turnBias, -90f * turnBias, 135f * turnBias, -135f * turnBias, 180f };
                        for (int ea = 0; ea < escapeAngles.Length; ea++)
                        {
                            (float eax, float eaz) = TttGroundedBotNavMath.RotateHorizontalDirection(dirX, dirZ, escapeAngles[ea]);
                            float farX = agent.PosX + eax * 1.0f;
                            float farZ = agent.PosZ + eaz * 1.0f;
                            float candX = agent.PosX + eax * moveDist;
                            float candZ = agent.PosZ + eaz * moveDist;
                            float midX = (agent.PosX + candX) * 0.5f;
                            float midZ = (agent.PosZ + candZ) * 0.5f;
                            if (blueprintNav.HasWalkableSupport(farX, agent.PosY, farZ) &&
                                blueprintNav.HasWalkableSupport(candX, agent.PosY, candZ, padMeters: 0.95f) &&
                                !blueprintNav.HitsSolidWall(candX, agent.PosY, candZ) &&
                                !blueprintNav.HitsSolidWall(midX, agent.PosY, midZ))
                            {
                                bpNextX = candX;
                                bpNextZ = candZ;
                                bpDirX = eax;
                                bpDirZ = eaz;
                                canBlueprintStep = true;
                                escapedHatchLip = true;
                                break;
                            }
                        }
                    }

                    if (!canBlueprintStep)
                    {
                        agent.Yaw = (float)(Math.Atan2(bpDirX, bpDirZ) * (180.0 / Math.PI));
                        agent.StuckSampleElapsed += dt;
                        if (agent.StuckSampleElapsed >= TttGroundedBotNavMath.StuckWindowSeconds)
                        {
                            agent.StuckSampleElapsed = 0f;
                            agent.PathQueue.Clear();
                            return true;
                        }

                        return false;
                    }

                    // Only apply vertical delta when aligned with desired heading and keeping continuous floor/stair support.
                    float alignment = bpDirX * dirX + bpDirZ * dirZ;
                    float proposedY = (!escapedHatchLip && alignment >= 0.5f)
                        ? (agent.PosY + fallbackDeltaY)
                        : agent.PosY;
                    float bpNextY = proposedY;

                    if (!escapedHatchLip)
                    {
                        if (!blueprintNav.HasWalkableSupport(bpNextX, bpNextY, bpNextZ))
                        {
                            if (blueprintNav.HasWalkableSupport(bpNextX, agent.PosY, bpNextZ))
                            {
                                bpNextY = agent.PosY;
                            }
                            else if (blueprintNav.TryGetWalkableSupportY(bpNextX, proposedY, bpNextZ, out float supProposed))
                            {
                                bpNextY = supProposed;
                            }
                            else if (blueprintNav.TryGetWalkableSupportY(bpNextX, agent.PosY, bpNextZ, out float supCurrent))
                            {
                                bpNextY = supCurrent;
                            }
                        }
                        else if (Math.Abs(fallbackDeltaY) < 0.001f &&
                                 blueprintNav.TryGetWalkableSupportY(bpNextX, bpNextY, bpNextZ, out float flatSurfaceY) &&
                                 Math.Abs(flatSurfaceY - bpNextY) <= 1.5f)
                        {
                            float relaxedY = bpNextY + (flatSurfaceY - bpNextY) * 0.25f;
                            if (blueprintNav.HasWalkableSupport(bpNextX, relaxedY, bpNextZ) &&
                                !blueprintNav.HitsSolidWall(bpNextX, relaxedY, bpNextZ))
                            {
                                bpNextY = relaxedY;
                            }
                        }

                        // Final hard wall-clip & floor-support invariant before committing movement.
                        float commitMidX = (agent.PosX + bpNextX) * 0.5f;
                        float commitMidY = (agent.PosY + bpNextY) * 0.5f;
                        float commitMidZ = (agent.PosZ + bpNextZ) * 0.5f;
                        if (!blueprintNav.HasWalkableSupport(bpNextX, bpNextY, bpNextZ) ||
                            blueprintNav.HitsSolidWall(bpNextX, bpNextY, bpNextZ) ||
                            blueprintNav.HitsSolidWall(commitMidX, commitMidY, commitMidZ))
                        {
                            if (Math.Abs(bpNextY - agent.PosY) > 0.0001f &&
                                blueprintNav.HasWalkableSupport(bpNextX, agent.PosY, bpNextZ) &&
                                !blueprintNav.HitsSolidWall(bpNextX, agent.PosY, bpNextZ) &&
                                !blueprintNav.HitsSolidWall(commitMidX, agent.PosY, commitMidZ))
                            {
                                bpNextY = agent.PosY;
                            }
                            else
                            {
                                agent.Yaw = (float)(Math.Atan2(bpDirX, bpDirZ) * (180.0 / Math.PI));
                                agent.StuckSampleElapsed += dt;
                                if (agent.StuckSampleElapsed >= TttGroundedBotNavMath.StuckWindowSeconds)
                                {
                                    agent.StuckSampleElapsed = 0f;
                                    agent.PathQueue.Clear();
                                    return true;
                                }

                                return false;
                            }
                        }
                    }

                    agent.PosX = bpNextX;
                    agent.PosZ = bpNextZ;
                    agent.PosY = bpNextY;
                    agent.Yaw = (float)(Math.Atan2(bpDirX, bpDirZ) * (180.0 / Math.PI));
                    return UpdateBlueprintStuckRecovery(agent, dt, moveDist);
                }

                agent.PosX += dirX * moveDist;
                agent.PosZ += dirZ * moveDist;
                agent.PosY += fallbackDeltaY;
                agent.Yaw = (float)(Math.Atan2(dirX, dirZ) * (180.0 / Math.PI));
                return false;
            }

            // 1. Always run 3-ray piece-layer obstacle whiskers (1.4m, 0 deg / +/-35 deg) so bots &
            //    Draugr Thralls never clip through FjordKeep stone walls or ship bulkheads.
            EvaluateBlueprintPieceWhiskersSafe(
                agent.PosX,
                agent.PosY,
                agent.PosZ,
                dirX,
                dirZ,
                turnBias,
                out dirX,
                out dirZ,
                out bool forwardWallBlocked);

            // Hard dead-ahead wall stop: if even the steered heading hits a piece wall within step reach,
            // slide tangentially or hold instead of stepping inside stone geometry.
            if (forwardWallBlocked)
            {
                float slideCheckDist = Math.Max(0.45f, moveDist + 0.30f);
                if (CastPieceWhiskerSafe(new Vector3(agent.PosX, agent.PosY + 0.9f, agent.PosZ), new Vector3(dirX, 0f, dirZ), slideCheckDist, out _))
                {
                    agent.Yaw = (float)(Math.Atan2(dirX, dirZ) * (180.0 / Math.PI));
                    agent.StuckSampleElapsed += dt;
                    if (agent.StuckSampleElapsed >= TttGroundedBotNavMath.StuckWindowSeconds)
                    {
                        agent.StuckSampleElapsed = 0f;
                        agent.PathQueue.Clear();
                        return true;
                    }

                    return false;
                }
            }

            // 2. Deck-edge downward floor raycast guard: never walk off DrakkarSkyFleet ship decks or sky ledges!
            float resolvedDeckY = agent.PosY + fallbackDeltaY;
            bool foundDeckFloor = false;
            bool canStep = ComputeDeckEdgeGuardStepCore(
                agent.PosX,
                agent.PosZ,
                dirX,
                dirZ,
                moveDist,
                turnBias,
                (px, pz) =>
                {
                    if (HasSolidDeckFloorAtSafe(px, agent.PosY, pz, out float floorY))
                    {
                        resolvedDeckY = floorY;
                        foundDeckFloor = true;
                        return true;
                    }

                    return false;
                },
                out float nextX,
                out float nextZ,
                out float outDirX,
                out float outDirZ);

            if (!canStep)
            {
                agent.Yaw = (float)(Math.Atan2(outDirX, outDirZ) * (180.0 / Math.PI));
                agent.StuckSampleElapsed += dt;
                if (agent.StuckSampleElapsed >= TttGroundedBotNavMath.StuckWindowSeconds)
                {
                    agent.StuckSampleElapsed = 0f;
                    agent.PathQueue.Clear();
                    return true;
                }

                return false;
            }

            agent.PosX = nextX;
            agent.PosZ = nextZ;
            agent.Yaw = (float)(Math.Atan2(outDirX, outDirZ) * (180.0 / Math.PI));
            if (foundDeckFloor && resolvedDeckY <= agent.PosY + TttGroundedBotNavMath.MaxStepUpMeters)
            {
                float smoothT = 1f - (float)Math.Exp(-TttGroundedBotNavMath.DefaultVerticalSnapRate * Math.Max(0.001f, dt));
                agent.PosY = agent.PosY + (resolvedDeckY - agent.PosY) * smoothT;
            }
            else
            {
                agent.PosY += fallbackDeltaY;
            }

            return UpdateBlueprintStuckRecovery(agent, dt, moveDist);
        }

        private static bool UpdateBlueprintStuckRecovery(BotAgentState agent, float dt, float moveDist)
        {
            if (!agent.HasStuckSampleAnchor)
            {
                agent.StuckSampleAnchorX = agent.PosX;
                agent.StuckSampleAnchorZ = agent.PosZ;
                agent.StuckSampleElapsed = 0f;
                agent.HasStuckSampleAnchor = true;
                return false;
            }

            agent.StuckSampleElapsed += dt;
            if (agent.StuckSampleElapsed < TttGroundedBotNavMath.StuckWindowSeconds)
            {
                return false;
            }

            float dispX = agent.PosX - agent.StuckSampleAnchorX;
            float dispZ = agent.PosZ - agent.StuckSampleAnchorZ;
            float horizDisp = (float)Math.Sqrt(dispX * dispX + dispZ * dispZ);
            agent.StuckSampleAnchorX = agent.PosX;
            agent.StuckSampleAnchorZ = agent.PosZ;
            agent.StuckSampleElapsed = 0f;

            if (moveDist > 0.001f && horizDisp < TttGroundedBotNavMath.StuckMinDisplacementMeters)
            {
                agent.PathQueue.Clear();
                return true;
            }

            return false;
        }

        private static bool IsBarrelCollider(Collider? col)
        {
            if (col == null)
            {
                return false;
            }

            Transform? cur = col.transform;
            for (int depth = 0; depth < 4 && cur != null; depth++)
            {
                string n = cur.name;
                if (!string.IsNullOrEmpty(n) &&
                    n.IndexOf("barrel", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }

                cur = cur.parent;
            }

            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void EvaluateBlueprintPieceWhiskersSafe(
            float posX,
            float posY,
            float posZ,
            float desiredDirX,
            float desiredDirZ,
            int turnBiasSign,
            out float steerX,
            out float steerZ,
            out bool centerBlocked)
        {
            (float fx, float fz) = TttGroundedBotNavMath.RotateHorizontalDirection(desiredDirX, desiredDirZ, 0f);
            (float lx, float lz) = TttGroundedBotNavMath.RotateHorizontalDirection(fx, fz, -TttGroundedBotNavMath.WhiskerSideAngleDegrees);
            (float rx, float rz) = TttGroundedBotNavMath.RotateHorizontalDirection(fx, fz, TttGroundedBotNavMath.WhiskerSideAngleDegrees);

            Vector3 origin = new Vector3(posX, posY + 0.9f, posZ);
            centerBlocked = CastPieceWhiskerSafe(origin, new Vector3(fx, 0f, fz), BlueprintWhiskerRangeMeters, out float centerDist);
            bool leftBlocked = CastPieceWhiskerSafe(origin, new Vector3(lx, 0f, lz), BlueprintWhiskerRangeMeters, out float leftDist);
            bool rightBlocked = CastPieceWhiskerSafe(origin, new Vector3(rx, 0f, rz), BlueprintWhiskerRangeMeters, out float rightDist);

            (steerX, steerZ, _) = TttGroundedBotNavMath.ComputeWhiskerSteerDirection(
                fx,
                fz,
                centerBlocked,
                centerDist,
                leftBlocked,
                leftDist,
                rightBlocked,
                rightDist,
                turnBiasSign);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CastPieceWhiskerSafe(Vector3 origin, Vector3 direction, float maxDistance, out float hitDistance)
        {
            hitDistance = maxDistance;
            int pieceLayer = LayerMask.NameToLayer("piece");
            int mask = pieceLayer >= 0
                ? (1 << pieceLayer) | LayerMask.GetMask("Default", "static_solid", "Default_small")
                : Physics.DefaultRaycastLayers;

            RaycastHit[] hits = Physics.RaycastAll(
                origin,
                direction,
                maxDistance,
                mask,
                QueryTriggerInteraction.Ignore);
            if (hits == null || hits.Length == 0)
            {
                return false;
            }

            bool blocked = false;
            float closest = maxDistance;
            for (int i = 0; i < hits.Length; i++)
            {
                Collider? col = hits[i].collider;
                if (col == null || col.isTrigger)
                {
                    continue;
                }

                if (col.GetComponentInParent<Character>() != null ||
                    col.GetComponentInParent<TttBotAvatar>() != null)
                {
                    continue;
                }

                // Ignore walkable ramps/floors below steepness threshold.
                if (hits[i].normal.y >= 0.65f)
                {
                    continue;
                }

                if (hits[i].distance < closest)
                {
                    closest = hits[i].distance;
                    blocked = true;
                }
            }

            hitDistance = closest;
            return blocked;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool HasSolidDeckFloorAtSafe(float worldX, float currentY, float worldZ, out float floorY)
        {
            floorY = currentY;
            Vector3 origin = new Vector3(worldX, currentY + 1.15f, worldZ);
            RaycastHit[] hits = Physics.RaycastAll(
                origin,
                Vector3.down,
                2.75f,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
            if (hits == null || hits.Length == 0)
            {
                return false;
            }

            bool found = false;
            float bestY = float.NegativeInfinity;
            float maxStepCeiling = currentY + TttGroundedBotNavMath.MaxStepUpMeters;
            for (int i = 0; i < hits.Length; i++)
            {
                Collider? col = hits[i].collider;
                if (col == null || col.isTrigger)
                {
                    continue;
                }

                if (col.GetComponentInParent<Character>() != null ||
                    col.GetComponentInParent<TttBotAvatar>() != null ||
                    IsBarrelCollider(col))
                {
                    continue;
                }

                float hy = hits[i].point.y;
                if (hy <= maxStepCeiling && hy > bestY)
                {
                    bestY = hy;
                    found = true;
                }
            }

            if (found)
            {
                floorY = bestY;
            }

            return found;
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
            else if (fsm.ActiveArenaDefinition != null)
            {
                BotBlueprintNavigationIndex? blueprintNav = GetActiveBlueprintNavIndex(fsm);
                if (blueprintNav != null)
                {
                    blueprintNav.CollectNavigationWaypoints(fsm.ActiveArenaDefinition, _waypointScratch);
                }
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
            ReleaseTesterReservation(agent);
            agent.HeadingToDiviner = false;
            _reservedNodeByBot.Remove(agent.SteamId);

            BotBlueprintNavigationIndex? blueprintNav = GetActiveBlueprintNavIndex(fsm);
            string arenaName = fsm.ActiveArenaDefinition?.Name ?? fsm.Settings.ActiveArenaName;
            float goalX = 0f;
            float goalY = 0f;
            float goalZ = 0f;
            bool pickedSpecialGoal = false;

            // Periodically visit a Dvergr Traitor Tester chamber (max 1 occupant inside chamber;
            // any 2nd+ bot queues at an exterior 2.8-3.6m observation slot > GetTesterScanRadius).
            IReadOnlyList<(string Id, float X, float Y, float Z)> testers = fsm.TrapController.GetTesters();
            if (!agent.IsDraugrThrall && testers != null && testers.Count > 0 && (agent.WaypointCursor % 3) == 0)
            {
                int tIdx = (agent.Index + agent.WaypointCursor) % testers.Count;
                (string testerId, float tx, float ty, float tz) = testers[tIdx];
                if (TryAcquireOrQueueTester(agent, testerId, tx, ty, tz, fsm, blueprintNav, out goalX, out goalY, out goalZ, out _))
                {
                    pickedSpecialGoal = true;
                }
            }
            // Detective / Innocent bots occasionally pause (1.1-1.8s) at the 1.35m Runic Diviner stand-off point
            // beside a Tester astrolabe without entering the Tester chamber.
            else if (!agent.IsDraugrThrall &&
                     (agent.WaypointCursor % 5) == 2 &&
                     blueprintNav != null &&
                     blueprintNav.DivinerInspectionPoints.Count > 0 &&
                     fsm.TryGetSession(agent.SteamId, out PlayerSessionState botSess) &&
                     (botSess.Role == TttRole.Detective || botSess.Role.IsInnocentTeam()))
            {
                int dIdx = (agent.Index + agent.WaypointCursor) % blueprintNav.DivinerInspectionPoints.Count;
                BotBlueprintNavigationIndex.DivinerInspectionPoint pt = blueprintNav.DivinerInspectionPoints[dIdx];
                goalX = pt.StandX;
                goalY = pt.StandY;
                goalZ = pt.StandZ;
                agent.HeadingToDiviner = true;
                agent.DivinerLookAtX = pt.LookAtX;
                agent.DivinerLookAtZ = pt.LookAtZ;
                pickedSpecialGoal = true;
            }

            if (!pickedSpecialGoal)
            {
                // Score candidate patrol waypoints, penalizing nodes already reserved or occupied by other bots.
                int bestWpIdx = (agent.WaypointCursor + agent.Index) % waypoints.Count;
                float bestPenalty = float.MaxValue;
                int samples = Math.Min(waypoints.Count, 8);
                for (int s = 0; s < samples; s++)
                {
                    int candIdx = (agent.WaypointCursor + agent.Index + s * 3) % waypoints.Count;
                    (float wx, float wy, float wz) = waypoints[candIdx];
                    float penalty = s * 1.5f;

                    if (_waypointGraph.NodeCount > 0)
                    {
                        int candNode = _waypointGraph.FindNearestNode(wx, wy, wz);
                        if (candNode >= 0 && IsNodeReservedByOtherBot(candNode, agent.SteamId))
                        {
                            penalty += 50.0f;
                        }
                    }

                    foreach (BotAgentState other in _bots.Values)
                    {
                        if (other.SteamId == agent.SteamId || other.IsDraugrThrall)
                        {
                            continue;
                        }

                        float odx = other.PosX - wx;
                        float odz = other.PosZ - wz;
                        if (odx * odx + odz * odz < 4.84f)
                        {
                            penalty += 25.0f;
                        }
                    }

                    if (penalty < bestPenalty)
                    {
                        bestPenalty = penalty;
                        bestWpIdx = candIdx;
                    }
                }

                (goalX, goalY, goalZ) = waypoints[bestWpIdx];
                agent.HeadingToTester = false;
            }

            if (_waypointGraph.NodeCount >= 2)
            {
                Func<float, float, float, float, float, float, bool>? edgeCheck =
                    blueprintNav != null ? blueprintNav.IsEdgeTraversable : null;
                int startNode = _waypointGraph.FindNearestNode(agent.PosX, agent.PosY, agent.PosZ, edgeCheck);
                if (startNode >= 0)
                {
                    int goalNode = _waypointGraph.FindNearestNode(goalX, goalY, goalZ, edgeCheck);
                    List<int>? validPath = null;
                    if (goalNode >= 0 && startNode != goalNode)
                    {
                        List<int> candidatePath = _waypointGraph.FindPath(startNode, goalNode);
                        if (candidatePath.Count > 0)
                        {
                            validPath = candidatePath;
                        }
                    }

                    // If the chosen waypoint sits in a disconnected sub-region, retry reachable waypoints
                    // so bots never walk into walls or ledges chasing an unreachable goal.
                    if (validPath == null && waypoints.Count > 1)
                    {
                        ReleaseTesterReservation(agent);
                        agent.HeadingToDiviner = false;
                        int baseIdx = (agent.WaypointCursor + agent.Index) % waypoints.Count;
                        for (int retry = 1; retry <= 6; retry++)
                        {
                            int altIdx = (baseIdx + retry * 7) % waypoints.Count;
                            (float ax, float ay, float az) = waypoints[altIdx];
                            int altGoal = _waypointGraph.FindNearestNode(ax, ay, az, edgeCheck);
                            if (altGoal < 0 || altGoal == startNode)
                            {
                                continue;
                            }

                            List<int> altPath = _waypointGraph.FindPath(startNode, altGoal);
                            if (altPath.Count > 0)
                            {
                                goalX = ax;
                                goalY = ay;
                                goalZ = az;
                                goalNode = altGoal;
                                validPath = altPath;
                                break;
                            }
                        }
                    }

                    if (validPath != null && validPath.Count > 0)
                    {
                        if (goalNode >= 0)
                        {
                            _reservedNodeByBot[agent.SteamId] = goalNode;
                        }

                        (float firstX, float firstY, float firstZ) = _waypointGraph.GetNode(validPath[0]);
                        bool needsStartHop = edgeCheck != null &&
                                             !edgeCheck(agent.PosX, agent.PosY, agent.PosZ, firstX, firstY, firstZ);
                        if (needsStartHop)
                        {
                            (float sx, float sy, float sz) = _waypointGraph.GetNode(startNode);
                            agent.TargetX = sx;
                            agent.TargetY = sy;
                            agent.TargetZ = sz;
                            for (int i = 0; i < validPath.Count; i++)
                            {
                                agent.PathQueue.Add(validPath[i]);
                            }
                        }
                        else
                        {
                            for (int i = 1; i < validPath.Count; i++)
                            {
                                agent.PathQueue.Add(validPath[i]);
                            }

                            if (validPath.Count == 1 && !agent.HeadingToTester && !agent.IsQueuedAtTester && !agent.HeadingToDiviner)
                            {
                                (firstX, firstZ) = ComputeDeterministicRadialArrivalOffset(
                                    agent.Index,
                                    agent.WaypointCursor,
                                    firstX,
                                    firstY,
                                    firstZ,
                                    arenaName,
                                    fsm.Settings.ArenaCenterX,
                                    fsm.Settings.ArenaCenterZ,
                                    blueprintNav);
                            }

                            agent.TargetX = firstX;
                            agent.TargetY = firstY;
                            agent.TargetZ = firstZ;
                        }
                        return;
                    }
                }
            }

            if (!agent.HeadingToTester && !agent.IsQueuedAtTester && !agent.HeadingToDiviner)
            {
                (goalX, goalZ) = ComputeDeterministicRadialArrivalOffset(
                    agent.Index,
                    agent.WaypointCursor,
                    goalX,
                    goalY,
                    goalZ,
                    arenaName,
                    fsm.Settings.ArenaCenterX,
                    fsm.Settings.ArenaCenterZ,
                    blueprintNav);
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

        internal static bool IsGroundedNavigationVenue(RoundStateMachine? fsm)
        {
            if (fsm == null)
            {
                return false;
            }

            if (fsm.Settings.ArenaElevationY >= 5000f ||
                string.Equals(fsm.Settings.ArenaPlacementMode, TttGroundedSiteLocator.PlacementModeSkyPlatform, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (TttGroundedSiteLocator.IsOceanFjordArena(fsm.Settings.ActiveArenaName))
            {
                return false;
            }

            return true;
        }

        private static void ResetGroundedNavState(BotAgentState agent)
        {
            agent.StuckSampleAnchorX = agent.PosX;
            agent.StuckSampleAnchorZ = agent.PosZ;
            agent.StuckSampleElapsed = 0f;
            agent.HasStuckSampleAnchor = true;
            agent.UnwedgeAttemptCount = 0;
            agent.UnwedgeHoldRemaining = 0f;
            agent.UnwedgeDirX = 0f;
            agent.UnwedgeDirZ = 0f;
        }

        private static void AdvanceGroundedBotMovement(
            BotAgentState agent,
            RoundStateMachine fsm,
            float desiredDirX,
            float desiredDirZ,
            float moveDist,
            float fallbackDeltaY,
            float dt,
            bool canSyncUnity,
            bool isOceanFjord)
        {
            float dirX = desiredDirX;
            float dirZ = desiredDirZ;

            // 1. Water recovery takes priority on grounded / real-village venues (never on Drakkar ocean).
            (bool inWater, float clampedWaterY, float waterSteerX, float waterSteerZ) =
                TttGroundedBotNavMath.ComputeWaterRecoverySteer(
                    agent.PosX,
                    agent.PosY,
                    agent.PosZ,
                    fsm.Settings.ArenaCenterX,
                    fsm.Settings.ArenaCenterZ,
                    isGroundedVenue: true,
                    isOceanFjordArena: isOceanFjord);
            if (inWater)
            {
                dirX = waterSteerX;
                dirZ = waterSteerZ;
                agent.PosY = clampedWaterY;
                agent.VerticalVelocity = 0f;
                agent.IsFalling = false;
                agent.UnwedgeHoldRemaining = 0f;
            }
            else if (agent.UnwedgeHoldRemaining > 0f)
            {
                // 2. Follow active stuck-unwedge rotation around village walls/fences/trees.
                agent.UnwedgeHoldRemaining = Math.Max(0f, agent.UnwedgeHoldRemaining - dt);
                dirX = agent.UnwedgeDirX;
                dirZ = agent.UnwedgeDirZ;
            }

            // 3. 3-Ray whisker obstacle avoidance (forward 1.5m + ±35° horizontal whiskers).
            int turnBias = (agent.Index & 1) == 0 ? 1 : -1;
            if (canSyncUnity)
            {
                EvaluateGroundedWhiskersSafe(
                    agent.PosX,
                    agent.PosY,
                    agent.PosZ,
                    dirX,
                    dirZ,
                    turnBias,
                    out dirX,
                    out dirZ);
            }
            else
            {
                (dirX, dirZ) = TttGroundedBotNavMath.RotateHorizontalDirection(dirX, dirZ, 0f);
            }

            agent.PosX += dirX * moveDist;
            agent.PosZ += dirZ * moveDist;
            agent.Yaw = (float)(Math.Atan2(dirX, dirZ) * (180.0 / Math.PI));

            if (!canSyncUnity && !inWater)
            {
                agent.PosY += fallbackDeltaY;
            }

            // 4. Dual-layer solid structure Piece + ZoneSystem.GetGroundHeight snap & swim-surface clamp.
            ApplyGroundedVerticalAndWaterClamp(agent, fsm, dt, canSyncUnity, isOceanFjord);

            // 5. Stuck-unwedge tracker: if moved < 0.35m over 1.1s while trying to walk, rotate 80°-115°.
            if (!agent.HasStuckSampleAnchor)
            {
                agent.StuckSampleAnchorX = agent.PosX;
                agent.StuckSampleAnchorZ = agent.PosZ;
                agent.StuckSampleElapsed = 0f;
                agent.HasStuckSampleAnchor = true;
            }
            else
            {
                agent.StuckSampleElapsed += dt;
                if (agent.StuckSampleElapsed >= TttGroundedBotNavMath.StuckWindowSeconds)
                {
                    float dispX = agent.PosX - agent.StuckSampleAnchorX;
                    float dispZ = agent.PosZ - agent.StuckSampleAnchorZ;
                    float horizDisp = (float)Math.Sqrt(dispX * dispX + dispZ * dispZ);
                    (float unwedgeX, float unwedgeZ, _, bool triggered) = TttGroundedBotNavMath.ComputeUnwedgeHeading(
                        dirX,
                        dirZ,
                        horizDisp,
                        agent.StuckSampleElapsed,
                        isAttemptingWalk: moveDist > 0.001f,
                        agent.UnwedgeAttemptCount,
                        agent.Index);

                    agent.StuckSampleAnchorX = agent.PosX;
                    agent.StuckSampleAnchorZ = agent.PosZ;
                    agent.StuckSampleElapsed = 0f;

                    if (triggered)
                    {
                        agent.UnwedgeAttemptCount++;
                        agent.UnwedgeDirX = unwedgeX;
                        agent.UnwedgeDirZ = unwedgeZ;
                        agent.UnwedgeHoldRemaining = TttGroundedBotNavMath.UnwedgeHoldSeconds;
                        agent.Yaw = (float)(Math.Atan2(unwedgeX, unwedgeZ) * (180.0 / Math.PI));
                    }
                    else
                    {
                        agent.UnwedgeAttemptCount = 0;
                    }
                }
            }
        }

        private static void ApplyGroundedVerticalAndWaterClamp(
            BotAgentState agent,
            RoundStateMachine fsm,
            float dt,
            bool canSyncUnity,
            bool isOceanFjord)
        {
            if (canSyncUnity)
            {
                SampleGroundedVerticalSupportSafe(
                    agent.PosX,
                    agent.PosY,
                    agent.PosZ,
                    out bool hasStructHit,
                    out float structY,
                    out bool hasTerrainHeight,
                    out float terrainY);

                float snappedY = TttGroundedBotNavMath.ComputeSmoothedVerticalSnap(
                    agent.PosY,
                    hasStructHit,
                    structY,
                    hasTerrainHeight,
                    terrainY,
                    dt);

                // Determine whether the destination surface itself is dry land (>= 29.8m) so bots
                // climbing out of water at high frame rates smoothly rise above 29.8m without stalling.
                float rawDrySurfaceY = float.NegativeInfinity;
                if (hasStructHit && structY <= agent.PosY + TttGroundedBotNavMath.MaxStepUpMeters)
                {
                    rawDrySurfaceY = Math.Max(rawDrySurfaceY, structY);
                }
                if (hasTerrainHeight)
                {
                    rawDrySurfaceY = Math.Max(rawDrySurfaceY, terrainY);
                }

                (bool postInWater, float swimY, _, _) = TttGroundedBotNavMath.ComputeWaterRecoverySteer(
                    agent.PosX,
                    snappedY,
                    agent.PosZ,
                    fsm.Settings.ArenaCenterX,
                    fsm.Settings.ArenaCenterZ,
                    isGroundedVenue: true,
                    isOceanFjordArena: isOceanFjord);

                if (postInWater)
                {
                    agent.PosY = rawDrySurfaceY >= TttGroundedBotNavMath.WaterEntryThresholdY
                        ? Math.Max(snappedY, swimY)
                        : swimY;
                    agent.VerticalVelocity = 0f;
                    agent.IsFalling = false;
                }
                else
                {
                    agent.PosY = snappedY;
                }
            }
            else
            {
                (bool postInWater, float swimY, _, _) = TttGroundedBotNavMath.ComputeWaterRecoverySteer(
                    agent.PosX,
                    agent.PosY,
                    agent.PosZ,
                    fsm.Settings.ArenaCenterX,
                    fsm.Settings.ArenaCenterZ,
                    isGroundedVenue: true,
                    isOceanFjordArena: isOceanFjord);
                if (postInWater)
                {
                    agent.PosY = swimY;
                    agent.VerticalVelocity = 0f;
                    agent.IsFalling = false;
                }
            }
        }

        // ------------------------------------------------------------------
        // Isolated Unity / Valheim Runtime Helpers (NoInlining for net8.0 tests)
        // ------------------------------------------------------------------

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void EvaluateGroundedWhiskersSafe(
            float posX,
            float posY,
            float posZ,
            float desiredDirX,
            float desiredDirZ,
            int turnBiasSign,
            out float steerX,
            out float steerZ)
        {
            (float fx, float fz) = TttGroundedBotNavMath.RotateHorizontalDirection(desiredDirX, desiredDirZ, 0f);
            (float lx, float lz) = TttGroundedBotNavMath.RotateHorizontalDirection(fx, fz, -TttGroundedBotNavMath.WhiskerSideAngleDegrees);
            (float rx, float rz) = TttGroundedBotNavMath.RotateHorizontalDirection(fx, fz, TttGroundedBotNavMath.WhiskerSideAngleDegrees);

            Vector3 origin = new Vector3(posX, posY + 0.9f, posZ);
            bool centerBlocked = CastHorizontalWhiskerSafe(origin, new Vector3(fx, 0f, fz), TttGroundedBotNavMath.WhiskerForwardRangeMeters, out float centerDist);
            bool leftBlocked = CastHorizontalWhiskerSafe(origin, new Vector3(lx, 0f, lz), TttGroundedBotNavMath.WhiskerSideRangeMeters, out float leftDist);
            bool rightBlocked = CastHorizontalWhiskerSafe(origin, new Vector3(rx, 0f, rz), TttGroundedBotNavMath.WhiskerSideRangeMeters, out float rightDist);

            (steerX, steerZ, _) = TttGroundedBotNavMath.ComputeWhiskerSteerDirection(
                fx,
                fz,
                centerBlocked,
                centerDist,
                leftBlocked,
                leftDist,
                rightBlocked,
                rightDist,
                turnBiasSign);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CastHorizontalWhiskerSafe(Vector3 origin, Vector3 direction, float maxDistance, out float hitDistance)
        {
            hitDistance = maxDistance;
            RaycastHit[] hits = Physics.RaycastAll(
                origin,
                direction,
                maxDistance,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
            if (hits == null || hits.Length == 0)
            {
                return false;
            }

            bool blocked = false;
            float closest = maxDistance;
            for (int i = 0; i < hits.Length; i++)
            {
                Collider? col = hits[i].collider;
                if (col == null || col.isTrigger)
                {
                    continue;
                }

                if (col.GetComponentInParent<Character>() != null ||
                    col.GetComponentInParent<TttBotAvatar>() != null)
                {
                    continue;
                }

                // Ignore flat ground slopes below steepness threshold so walkable terrain hills aren't treated as walls.
                if (hits[i].normal.y >= 0.65f)
                {
                    continue;
                }

                if (hits[i].distance < closest)
                {
                    closest = hits[i].distance;
                    blocked = true;
                }
            }

            hitDistance = closest;
            return blocked;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SampleGroundedVerticalSupportSafe(
            float posX,
            float currentY,
            float posZ,
            out bool hasSolidStructureHit,
            out float solidStructureY,
            out bool hasTerrainGroundHeight,
            out float terrainGroundY)
        {
            hasSolidStructureHit = false;
            solidStructureY = currentY;
            hasTerrainGroundHeight = false;
            terrainGroundY = currentY;

            // Downward solid-structure Piece raycast capped at CeilingRejectHeightMeters (+1.8m) so ceilings are ignored.
            Vector3 origin = new Vector3(posX, currentY + TttGroundedBotNavMath.CeilingRejectHeightMeters, posZ);
            RaycastHit[] hits = Physics.RaycastAll(
                origin,
                Vector3.down,
                TttGroundedBotNavMath.CeilingRejectHeightMeters + 2.4f,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            if (hits != null && hits.Length > 0)
            {
                float bestY = float.NegativeInfinity;
                float stepCeiling = currentY + TttGroundedBotNavMath.MaxStepUpMeters;
                for (int i = 0; i < hits.Length; i++)
                {
                    Collider? col = hits[i].collider;
                    if (col == null || col.isTrigger)
                    {
                        continue;
                    }

                    if (col.GetComponentInParent<Character>() != null ||
                        col.GetComponentInParent<TttBotAvatar>() != null ||
                        IsBarrelCollider(col))
                    {
                        continue;
                    }

                    if (col.GetComponentInParent<Piece>() == null)
                    {
                        continue;
                    }

                    float hy = hits[i].point.y;
                    if (hy <= stepCeiling && hy > bestY)
                    {
                        bestY = hy;
                        hasSolidStructureHit = true;
                    }
                }

                if (hasSolidStructureHit)
                {
                    solidStructureY = bestY;
                }
            }

            if (ZoneSystem.instance != null &&
                ZoneSystem.instance.GetGroundHeight(new Vector3(posX, 0f, posZ), out float gh) &&
                !float.IsNaN(gh) &&
                !float.IsInfinity(gh))
            {
                hasTerrainGroundHeight = true;
                terrainGroundY = gh;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TrySampleZoneGroundHeightSafe(float posX, float posZ, out float groundY)
        {
            if (ZoneSystem.instance != null &&
                ZoneSystem.instance.GetGroundHeight(new Vector3(posX, 0f, posZ), out float gh) &&
                !float.IsNaN(gh) &&
                !float.IsInfinity(gh))
            {
                groundY = gh;
                return true;
            }

            groundY = 0f;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float GetValheimWorldTimeSafe()
        {
            return ZNet.instance != null ? (float)ZNet.instance.GetTimeSeconds() : 0f;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool HasLineOfSightSafe(
            float fromX,
            float fromY,
            float fromZ,
            float toX,
            float toY,
            float toZ)
        {
            Vector3 from = new Vector3(fromX, fromY, fromZ);
            Vector3 to = new Vector3(toX, toY, toZ);
            Vector3 delta = to - from;
            float dist = delta.magnitude;
            if (dist <= 0.25f)
            {
                return true;
            }

            if (Physics.Linecast(from, to, out RaycastHit hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider != null &&
                    (hit.collider.GetComponentInParent<Character>() != null ||
                     hit.collider.GetComponentInParent<TttBotAvatar>() != null))
                {
                    return true;
                }

                return false;
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsWaypointEdgeClearSafe(
            float x1,
            float y1,
            float z1,
            float x2,
            float y2,
            float z2)
        {
            // Validate both waist height (+1.0m) and head/ceiling clearance (+1.8m) against solid arena walls/ceilings,
            // plus solid deck/floor support along the span so DrakkarSkyFleet graphs never bridge open ocean void.
            if (!HasLineOfSightSafe(x1, y1 + 1.0f, z1, x2, y2 + 1.0f, z2) ||
                !HasLineOfSightSafe(x1, y1 + 1.8f, z1, x2, y2 + 1.8f, z2))
            {
                return false;
            }

            float dx = x2 - x1;
            float dy = y2 - y1;
            float dz = z2 - z1;
            float horizDistSq = dx * dx + dz * dz;
            if (horizDistSq > 9.0f)
            {
                for (int s = 1; s <= 3; s++)
                {
                    float t = s * 0.25f;
                    if (!HasSolidDeckFloorAtSafe(x1 + dx * t, y1 + dy * t, z1 + dz * t, out _))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool UpdateBotFloorGravitySafe(BotAgentState agent, float dt, RoundStateMachine fsm)
        {
            Vector3 origin = new Vector3(agent.PosX, agent.PosY + 0.65f, agent.PosZ);
            bool foundFloor = false;
            float bestFloorY = agent.PosY;

            RaycastHit[] hits = Physics.RaycastAll(
                origin,
                Vector3.down,
                1.55f,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            if (hits != null && hits.Length > 0)
            {
                float minDist = float.MaxValue;
                for (int i = 0; i < hits.Length; i++)
                {
                    Collider? col = hits[i].collider;
                    if (col == null || col.isTrigger)
                    {
                        continue;
                    }

                    if (col.GetComponentInParent<Character>() != null ||
                        col.GetComponentInParent<TttBotAvatar>() != null ||
                        IsBarrelCollider(col))
                    {
                        continue;
                    }

                    if (hits[i].distance < minDist)
                    {
                        minDist = hits[i].distance;
                        bestFloorY = hits[i].point.y;
                        foundFloor = true;
                    }
                }
            }

            if (foundFloor)
            {
                agent.PosY = bestFloorY;
                agent.VerticalVelocity = 0f;
                agent.IsFalling = false;
                return false;
            }

            // On grounded / real-village venues (never SkyPlatform or DrakkarSkyFleet), if the bot is
            // over water rather than an open elevated trapdoor, float on the 29.6m swim surface instead of falling.
            if (IsGroundedNavigationVenue(fsm) &&
                agent.PosY <= TttGroundedBotNavMath.WaterEntryThresholdY &&
                TrySampleZoneGroundHeightSafe(agent.PosX, agent.PosZ, out float underwaterTerrainY) &&
                underwaterTerrainY < TttGroundedBotNavMath.WaterEntryThresholdY)
            {
                agent.PosY = TttGroundedBotNavMath.SwimSurfaceClampY;
                agent.VerticalVelocity = 0f;
                agent.IsFalling = false;
                return false;
            }

            // No floor support beneath bot (e.g. an open TraitorButton trapdoor): apply real gravity fall!
            agent.IsFalling = true;
            agent.VerticalVelocity -= TrapdoorGravityAcceleration * dt;
            agent.PosY += agent.VerticalVelocity * dt;

            float voidKillY = fsm.Settings.ArenaElevationY - TttConstants.VoidKillPlaneOffset;
            if (agent.PosY < voidKillY)
            {
                fsm.HandlePlayerDeath(
                    agent.SteamId,
                    0UL,
                    "Void Fall",
                    0f,
                    agent.PosX,
                    agent.PosY,
                    agent.PosZ);
                return true;
            }

            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryPoisonBanquetMeadForBotSafe(PlayerSessionState traitorSession, BotAgentState agent)
        {
            _ = agent;
            return ShopTransactionService.TryProcessPurchase(
                traitorSession,
                TttShopItemIds.PoisonedMead,
                out _,
                out _);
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
            ArenaDefinition? def = SkyArenaManager.Instance.ActiveArena;
            (float cx, float cy, float cz) = SkyArenaManager.Instance.GetArenaCenter();
            string arenaName = def?.Name ?? fsm.Settings.ActiveArenaName;

            IReadOnlyList<(float x, float y, float z, float yaw)> spawns = SkyArenaManager.Instance.GetPlayerSpawns();
            if (spawns != null)
            {
                for (int i = 0; i < spawns.Count; i++)
                {
                    float relX = spawns[i].x - cx;
                    float relZ = spawns[i].z - cz;
                    (float safeRelX, float safeRelZ) = FjordKeepCourtyardGeometry.PushClearOfCourtyardFixtures(arenaName, relX, relZ);
                    dest.Add((cx + safeRelX, spawns[i].y, cz + safeRelZ));
                }
            }

            if (def != null)
            {
                BotBlueprintNavigationIndex navIdx = BotBlueprintNavigationIndex.Build(def, cx, cy, cz);
                navIdx.CollectNavigationWaypoints(
                    def,
                    dest,
                    includeFloorJunctions: !TttGroundedSiteLocator.IsOpenWorldArenaName(arenaName));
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
                        e.IsDraugrThrall,
                        e.EmoteCode,
                        e.WeaponPrefab,
                        e.HealthBracket);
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
                string weaponPrefab = GetBotWeaponPrefab(agent);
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
                bool hasSess = fsm.TryGetSession(agent.SteamId, out PlayerSessionState s);
                bool isCryoSlowed = hasSess && s.CryoSlowUntil > now;
                byte healthBracket = hasSess && s.IsAlive
                    ? (byte)CombatMath.GetHealthBracket(s.ShadowHp, TttConstants.NormalizedMaxHp)
                    : (byte)HealthBracket.NearDeath;
                string activeWeaponPrefab = ResolveEffectiveVisualWeaponPrefab(agent, now);
                avatar.SyncTransform(
                    agent.PosX,
                    agent.PosY,
                    agent.PosZ,
                    agent.Yaw,
                    isMoving,
                    isCryoSlowed,
                    agent.AttackPulse,
                    agent.HurtPulse,
                    agent.IsDraugrThrall,
                    agent.EmoteCode,
                    activeWeaponPrefab,
                    healthBracket);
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

        private static Material? _hitFlashMat;
        private static Material? _cryoMat;
        private static Material? _draugrMat;
        private static Material[]? _tunicPalette;
        private static GameObject? _fallbackStagingHolder;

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
        private float _strideCadenceScale = 1.0f;
        private float _phaseSeed01;
        private float _hitFlashTimer;
        private float _attackSwingTimer;
        private float _flinchTimer;
        private byte _lastAttackPulse;
        private byte _lastHurtPulse;
        private byte _syncedHealthBracket;
        private bool _isMoving;
        private bool _isCryoSlowed;
        private bool _isDraugrThrall;
        private bool _isClientProxy;
        private bool _isRangedWeapon;
        private string _currentWeaponPrefab = string.Empty;
        private bool _pendingAttackAnimTrigger;
        private bool _pendingFlinchAnimTrigger;
        private bool _activeSitEmote;
        private byte _lastOneShotEmoteCode;
        private float _lastOneShotEmoteTime;
        private string? _pendingEmoteTrigger;
        private float _lastRenderedYaw;
        private float _smoothedTurnSpeed;
        private float _smoothedHeadGlanceDeg;
        private Vector3 _prevWorldPos;
        private bool _hasPrevWorldPos;
        private float _smoothedForwardSpeed;
        private float _smoothedSidewaySpeed;
        private VikingVisualCloneFactory.ClonedVikingVisual? _vikingVisual;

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
            _isDraugrThrall = TttBotManager.IsDraugrThrallSteamId(botSteamId);
            _currentWeaponPrefab = weaponPrefabName ?? string.Empty;
            _isRangedWeapon = TttBotManager.IsBotRangedWeapon(weaponPrefabName);
            _strideCadenceScale = VikingVisualCloneFactory.ComputeDeterministicStrideCadenceScale(botSteamId);
            _phaseSeed01 = VikingVisualCloneFactory.ComputeDeterministicPhaseSeed01(botSteamId);
            _walkCycle = _phaseSeed01 * Mathf.PI * 2f;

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

            BuildVikingVisuals(botIndex, weaponPrefabName ?? string.Empty, charLayer);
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
            bool isDraugrThrall = false,
            byte emoteCode = 0,
            string? activeWeaponPrefab = null,
            byte healthBracket = 0)
        {
            _isMoving = isMoving;
            _isCryoSlowed = isCryoSlowed;
            _isDraugrThrall = isDraugrThrall;
            _syncedHealthBracket = healthBracket;

            if (!string.IsNullOrWhiteSpace(activeWeaponPrefab) &&
                !string.Equals(_currentWeaponPrefab, activeWeaponPrefab, StringComparison.Ordinal))
            {
                _currentWeaponPrefab = activeWeaponPrefab!;
                _isRangedWeapon = TttBotManager.IsBotRangedWeapon(activeWeaponPrefab);
                if (_vikingVisual != null)
                {
                    VikingVisualCloneFactory.SetRightWeapon(_vikingVisual, activeWeaponPrefab);
                }
            }

            if (emoteCode == TttBotManager.EmoteSit)
            {
                _activeSitEmote = !isMoving;
                _pendingEmoteTrigger = null;
                _lastOneShotEmoteCode = emoteCode;
            }
            else
            {
                _activeSitEmote = false;
                if (emoteCode == TttBotManager.EmoteNone)
                {
                    _lastOneShotEmoteCode = 0;
                }
                else if (emoteCode != _lastOneShotEmoteCode || (Time.time - _lastOneShotEmoteTime) >= 2.0f)
                {
                    string? resolved = TttBotManager.ResolveBotEmoteTrigger(emoteCode);
                    if (!string.IsNullOrEmpty(resolved))
                    {
                        _pendingEmoteTrigger = resolved;
                    }

                    _lastOneShotEmoteCode = emoteCode;
                    _lastOneShotEmoteTime = Time.time;
                }
            }

            if (_hasTargetTransform)
            {
                if (attackPulse != _lastAttackPulse)
                {
                    _attackSwingTimer = AttackSwingDurationSeconds;
                    _pendingAttackAnimTrigger = true;
                }

                if (hurtPulse != _lastHurtPulse)
                {
                    TriggerHitFlash();
                    _flinchTimer = FlinchDurationSeconds;
                    _pendingFlinchAnimTrigger = true;
                }
            }

            _lastAttackPulse = attackPulse;
            _lastHurtPulse = hurtPulse;

            // Skip downward Physics.Raycast when (x, y, z) moved < 0.01m.
            // Ignore decorative corner barrel tops so FjordKeep bots snap cleanly to courtyard floor Y.
            Vector3 raw = new Vector3(x, y, z);
            if (!_hasGroundedSample || (raw - _lastRawSyncPos).sqrMagnitude >= 0.0001f)
            {
                float resolvedY = y;
                RaycastHit[] floorHits = Physics.RaycastAll(
                    raw + Vector3.up * 1.4f,
                    Vector3.down,
                    3.0f,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore);
                if (floorHits != null && floorHits.Length > 0)
                {
                    float bestDist = float.MaxValue;
                    for (int hi = 0; hi < floorHits.Length; hi++)
                    {
                        Collider? hitCol = floorHits[hi].collider;
                        if (hitCol == null || hitCol.isTrigger)
                        {
                            continue;
                        }

                        if (hitCol.GetComponentInParent<Character>() != null ||
                            hitCol.GetComponentInParent<TttBotAvatar>() != null ||
                            IsBarrelTransform(hitCol.transform))
                        {
                            continue;
                        }

                        if (floorHits[hi].distance < bestDist)
                        {
                            // Preserve authoritative swim surface height so visuals never sink underwater.
                            if (y > TttGroundedBotNavMath.WaterEntryThresholdY || floorHits[hi].point.y >= TttGroundedBotNavMath.SwimSurfaceClampY)
                            {
                                bestDist = floorHits[hi].distance;
                                resolvedY = floorHits[hi].point.y;
                            }
                        }
                    }
                }

                _lastGroundedY = resolvedY;
                _lastRawSyncPos = raw;
                _hasGroundedSample = true;
            }

            _targetPos = new Vector3(x, _lastGroundedY, z);
            _targetYaw = yaw;

            if (!_hasTargetTransform)
            {
                transform.position = _targetPos;
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                _lastRenderedYaw = yaw;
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

            if (_vikingVisual != null && _vikingVisual.Root != null)
            {
                float safeDt = Mathf.Max(0.001f, dt);
                float rawForward = 0f;
                float rawSideway = 0f;
                if (_hasPrevWorldPos)
                {
                    Vector3 worldVel = (transform.position - _prevWorldPos) / safeDt;
                    worldVel.y = 0f;
                    rawForward = Vector3.Dot(worldVel, transform.forward);
                    rawSideway = Vector3.Dot(worldVel, transform.right);
                }

                _prevWorldPos = transform.position;
                _hasPrevWorldPos = true;

                // If moving flag is active right after spawn before delta builds, seed subtle forward speed.
                if (_isMoving && Mathf.Abs(rawForward) < 0.05f && Mathf.Abs(rawSideway) < 0.05f)
                {
                    rawForward = _isCryoSlowed ? 1.8f : 3.2f;
                }
                else if (!_isMoving)
                {
                    rawForward = 0f;
                    rawSideway = 0f;
                }

                float velBlend = 1f - Mathf.Exp(-12f * safeDt);
                _smoothedForwardSpeed = Mathf.Lerp(_smoothedForwardSpeed, rawForward, velBlend);
                _smoothedSidewaySpeed = Mathf.Lerp(_smoothedSidewaySpeed, rawSideway, velBlend);

                float currentRenderedYaw = transform.eulerAngles.y;
                float rawTurnSpeed = Mathf.DeltaAngle(_lastRenderedYaw, currentRenderedYaw) * Mathf.Deg2Rad / safeDt;
                _lastRenderedYaw = currentRenderedYaw;
                float turnBlend = 1f - Mathf.Exp(-10f * safeDt);
                _smoothedTurnSpeed = Mathf.Lerp(_smoothedTurnSpeed, rawTurnSpeed, turnBlend);

                bool attackTrigger = _pendingAttackAnimTrigger;
                bool flinchTrigger = _pendingFlinchAnimTrigger;
                string? emoteTrigger = _activeSitEmote ? "emote_sit" : _pendingEmoteTrigger;
                _pendingAttackAnimTrigger = false;
                _pendingFlinchAnimTrigger = false;
                _pendingEmoteTrigger = null;

                VikingVisualCloneFactory.UpdateLocomotion(
                    _vikingVisual,
                    _smoothedForwardSpeed,
                    _smoothedTurnSpeed,
                    isGrounded: true,
                    isAttacking: attackTrigger,
                    isRangedAttack: _isRangedWeapon,
                    isFlinching: flinchTrigger,
                    emoteTrigger: emoteTrigger,
                    sidewaySpeed: _smoothedSidewaySpeed);
                return;
            }

            float walkCadence = (_isCryoSlowed ? 3.75f : 7.5f) * _strideCadenceScale;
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

        private void LateUpdate()
        {
            if (_vikingVisual == null || _vikingVisual.HeadBone == null || _vikingVisual.HeadBone == _vikingVisual.Root?.transform)
            {
                return;
            }

            float targetGlanceDeg = Mathf.Clamp(Mathf.DeltaAngle(transform.eulerAngles.y, _targetYaw) * 0.75f, -25f, 25f);
            float blend = 1f - Mathf.Exp(-8f * Mathf.Max(0.001f, Time.deltaTime));
            _smoothedHeadGlanceDeg = Mathf.Lerp(_smoothedHeadGlanceDeg, targetGlanceDeg, blend);
            if (Mathf.Abs(_smoothedHeadGlanceDeg) > 0.25f)
            {
                _vikingVisual.HeadBone.localRotation *= Quaternion.Euler(0f, _smoothedHeadGlanceDeg, 0f);
            }
        }

        private static bool IsBarrelTransform(Transform? tf)
        {
            Transform? cur = tf;
            for (int depth = 0; depth < 4 && cur != null; depth++)
            {
                string n = cur.name;
                if (!string.IsNullOrEmpty(n) &&
                    (n.IndexOf("barrel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     n.IndexOf("torch", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     n.IndexOf("brazier", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     n.IndexOf("sconce", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     n.IndexOf("astrolabe", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return true;
                }

                cur = cur.parent;
            }

            return false;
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
            _flinchTimer = FlinchDurationSeconds;
            if (_hitFlashMat != null)
            {
                if (_torsoRenderer != null) _torsoRenderer.sharedMaterial = _hitFlashMat;
                if (_leftArmRenderer != null) _leftArmRenderer.sharedMaterial = _hitFlashMat;
                if (_rightArmRenderer != null) _rightArmRenderer.sharedMaterial = _hitFlashMat;
                _hitFlashTimer = 0.16f;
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
            HealthBracket bracket;
            if (RoundStateMachine.Instance.TryGetSession(_botSteamId, out PlayerSessionState s) && s.IsAlive)
            {
                bracket = CombatMath.GetHealthBracket(s.ShadowHp, TttConstants.NormalizedMaxHp);
            }
            else
            {
                bracket = _syncedHealthBracket <= (byte)HealthBracket.NearDeath
                    ? (HealthBracket)_syncedHealthBracket
                    : HealthBracket.NearDeath;
            }

            return ReticleHealthBracketPatches.FormatBotHoverText(_botSteamId, _botName, bracket);
        }

        public string GetHoverName() => _botName;

        public float GetHoverOffset() => 1.8f;

        private void BuildVikingVisuals(int botIndex, string weaponPrefabName, int charLayer)
        {
            // AI 2.0: Try real zero-ZDO Valheim 1.0 VisEquipment + Animator clone first.
            _vikingVisual = VikingVisualCloneFactory.CreateBotVisual(
                _botSteamId,
                weaponPrefabName,
                transform,
                _isDraugrThrall,
                _botName);
            if (_vikingVisual != null && _vikingVisual.Root != null)
            {
                if (charLayer >= 0)
                {
                    Transform[] allTransforms = _vikingVisual.Root.GetComponentsInChildren<Transform>(true);
                    for (int i = 0; i < allTransforms.Length; i++)
                    {
                        if (allTransforms[i] != null)
                        {
                            allTransforms[i].gameObject.layer = charLayer;
                        }
                    }
                }

                return;
            }

            // Graceful fallback when Player prefab is unavailable or running headless.
            if (!GUIManager.IsHeadless())
            {
                EnsureSharedMaterials();
            }

            Material? tunicMat = _tunicPalette != null && _tunicPalette.Length > 0
                ? _tunicPalette[Math.Max(0, botIndex - 1) % _tunicPalette.Length]
                : null;

            // Torso: prefer a stripped zero-ZDO Valheim marker silhouette when ZNetScene is live.
            GameObject torso = TrySpawnFallbackTorsoMarker(charLayer)
                ?? CreatePivotNode("Torso", new Vector3(0f, 1.05f, 0f), charLayer);
            _torsoTransform = torso.transform;
            _torsoRenderer = torso.GetComponentInChildren<Renderer>(true);
            _baseTunicMat = _torsoRenderer != null ? _torsoRenderer.sharedMaterial : tunicMat;

            // Clean empty limb pivot nodes (zero GameObject.CreatePrimitive calls).
            GameObject leftLeg = CreatePivotNode("LeftLeg", new Vector3(-0.14f, 0.36f, 0f), charLayer);
            GameObject rightLeg = CreatePivotNode("RightLeg", new Vector3(0.14f, 0.36f, 0f), charLayer);
            _leftLeg = leftLeg.transform;
            _rightLeg = rightLeg.transform;

            GameObject leftArm = CreatePivotNode("LeftArm", new Vector3(-0.31f, 1.08f, 0f), charLayer);
            GameObject rightArm = CreatePivotNode("RightArm", new Vector3(0.31f, 1.08f, 0f), charLayer);
            _leftArm = leftArm.transform;
            _rightArm = rightArm.transform;
            _leftArmRenderer = null;
            _rightArmRenderer = null;

            // Attach visible held TTT weapon prop to right hand (stripped of ZNetView/ItemDrop/physics).
            AttachHeldWeaponProp(rightArm.transform, weaponPrefabName);
        }

        private GameObject CreatePivotNode(string name, Vector3 localPos, int layer)
        {
            var node = new GameObject(name);
            node.transform.SetParent(transform, worldPositionStays: false);
            node.transform.localPosition = localPos;
            node.transform.localRotation = Quaternion.identity;
            node.transform.localScale = Vector3.one;
            if (layer >= 0)
            {
                node.layer = layer;
            }

            return node;
        }

        private GameObject? TrySpawnFallbackTorsoMarker(int charLayer)
        {
            if (GUIManager.IsHeadless() || ZNetScene.instance == null)
            {
                return null;
            }

            GameObject? prefab = ZNetScene.instance.GetPrefab("guard_stone")
                ?? ZNetScene.instance.GetPrefab("piece_groundtorch_wood");
            if (prefab == null)
            {
                return null;
            }

            GameObject staging = EnsureFallbackStagingHolder();
            GameObject? marker;
            bool prevDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                marker = Instantiate(prefab, staging.transform);
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevDisable;
            }

            if (marker == null)
            {
                return null;
            }

            marker.SetActive(false);
            marker.name = "Torso";
            marker.hideFlags = HideFlags.HideAndDontSave;
            StripZeroZdoPrefabComponents(marker);

            marker.transform.SetParent(transform, worldPositionStays: false);
            marker.transform.localPosition = Vector3.zero;
            marker.transform.localRotation = Quaternion.identity;
            marker.transform.localScale = new Vector3(0.55f, 0.85f, 0.55f);

            if (charLayer >= 0)
            {
                Transform[] allTransforms = marker.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < allTransforms.Length; i++)
                {
                    if (allTransforms[i] != null)
                    {
                        allTransforms[i].gameObject.layer = charLayer;
                    }
                }
            }

            marker.SetActive(true);
            return marker;
        }

        private static GameObject EnsureFallbackStagingHolder()
        {
            if (_fallbackStagingHolder == null)
            {
                _fallbackStagingHolder = new GameObject("TTT_BotAvatarZeroZdoStaging");
                _fallbackStagingHolder.SetActive(false);
                _fallbackStagingHolder.hideFlags = HideFlags.HideAndDontSave;
                DontDestroyOnLoad(_fallbackStagingHolder);
            }

            return _fallbackStagingHolder;
        }

        private static void AttachHeldWeaponProp(Transform handParent, string weaponPrefabName)
        {
            if (handParent == null || GUIManager.IsHeadless() || ObjectDB.instance == null || string.IsNullOrWhiteSpace(weaponPrefabName))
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
            GameObject staging = EnsureFallbackStagingHolder();
            GameObject? prop;
            bool prevDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                prop = Instantiate(sourceObj, staging.transform);
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevDisable;
            }

            if (prop == null)
            {
                return;
            }

            prop.SetActive(false);
            prop.name = $"HeldProp_{weaponPrefabName}";
            prop.hideFlags = HideFlags.HideAndDontSave;

            // Strip all gameplay, network, and physics components BEFORE activating.
            StripZeroZdoPrefabComponents(prop);
            StripComponentAll<ParticleSystem>(prop);
            StripComponentAll<Light>(prop);

            prop.transform.SetParent(handParent, worldPositionStays: false);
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

            prop.SetActive(true);
        }

        private static void StripZeroZdoPrefabComponents(GameObject root)
        {
            StripComponentAll<PrivateArea>(root);
            StripComponentAll<RandomMaterialValues>(root);
            StripComponentAll<MaterialVariation>(root);
            StripComponentAll<StaticPhysics>(root);
            StripComponentAll<TimedDestruction>(root);
            StripComponentAll<EffectArea>(root);
            StripComponentAll<CinderSpawner>(root);
            StripComponentAll<Fireplace>(root);
            StripComponentAll<SmokeSpawner>(root);
            StripComponentAll<Piece>(root);
            StripComponentAll<WearNTear>(root);
            StripComponentAll<ItemDrop>(root);
            StripComponentAll<BaseAI>(root);
            StripComponentAll<Character>(root);
            StripComponentAll<ZSyncTransform>(root);
            StripComponentAll<ZSyncAnimation>(root);
            StripComponentAll<ZNetView>(root);
            StripComponentAll<Rigidbody>(root);
            StripComponentAll<Collider>(root);
            StripComponentAll<ZSFX>(root);
            StripComponentAll<AudioSource>(root);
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
            if (_hitFlashMat != null)
            {
                return;
            }

            Shader? shader = Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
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
