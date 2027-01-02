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
    /// <summary>
    /// Pure-C# open-world Blood-Oath Shrine clearing and sightline selection helpers
    /// (zero Unity/Valheim type references so net8.0 unit tests can invoke directly without loading assembly_valheim).
    /// </summary>
    public static class OpenWorldBloodOathClearingMath
    {
        public const float MinPreferredClearanceMeters = 4.2f;
        public const int ScanAnglesPerRing = 8;
        public static readonly float[] ScanRadii = { 0f, 2.5f, 4.5f, 6.5f, 8.5f };

        public readonly struct ClearingCandidate
        {
            public readonly float X;
            public readonly float Y;
            public readonly float Z;
            public readonly float HorizontalClearance;
            public readonly float SlopeDelta;
            public readonly float DistanceFromAnchor;
            public readonly bool IsAboveWater;

            public ClearingCandidate(
                float x,
                float y,
                float z,
                float horizontalClearance,
                float slopeDelta,
                float distanceFromAnchor,
                bool isAboveWater)
            {
                X = x;
                Y = y;
                Z = z;
                HorizontalClearance = horizontalClearance;
                SlopeDelta = slopeDelta;
                DistanceFromAnchor = distanceFromAnchor;
                IsAboveWater = isAboveWater;
            }
        }

        public static (float OffsetX, float OffsetZ)[] BuildScanOffsets()
        {
            var offsets = new List<(float OffsetX, float OffsetZ)>(1 + (ScanRadii.Length - 1) * ScanAnglesPerRing);
            for (int r = 0; r < ScanRadii.Length; r++)
            {
                float radius = ScanRadii[r];
                if (radius <= 0.001f)
                {
                    offsets.Add((0f, 0f));
                    continue;
                }

                for (int a = 0; a < ScanAnglesPerRing; a++)
                {
                    double rad = a * (2.0 * Math.PI / ScanAnglesPerRing);
                    float ox = (float)(Math.Sin(rad) * radius);
                    float oz = (float)(Math.Cos(rad) * radius);
                    offsets.Add((ox, oz));
                }
            }

            return offsets.ToArray();
        }

        public static int SelectBestCandidate(IReadOnlyList<ClearingCandidate> candidates)
        {
            if (candidates == null || candidates.Count == 0)
            {
                return -1;
            }

            bool anyDry = false;
            bool anyWideDry = false;
            for (int i = 0; i < candidates.Count; i++)
            {
                ClearingCandidate c = candidates[i];
                if (c.IsAboveWater)
                {
                    anyDry = true;
                    if (c.HorizontalClearance >= MinPreferredClearanceMeters)
                    {
                        anyWideDry = true;
                    }
                }
            }

            int bestIndex = -1;
            float bestScore = float.NegativeInfinity;

            for (int i = 0; i < candidates.Count; i++)
            {
                ClearingCandidate c = candidates[i];
                if (anyDry && !c.IsAboveWater)
                {
                    continue;
                }

                if (anyWideDry && c.HorizontalClearance < MinPreferredClearanceMeters)
                {
                    continue;
                }

                float clearance = Math.Max(0f, c.HorizontalClearance);
                float slope = Math.Max(0f, c.SlopeDelta);
                float dist = Math.Max(0f, c.DistanceFromAnchor);

                float score = anyWideDry
                    ? (Math.Min(clearance, 8.5f) * 1.15f - slope * 6.5f - dist * 0.14f)
                    : (clearance * 4.5f - slope * 3.5f - dist * 0.10f);

                if (bestIndex < 0 || score > bestScore + 1e-4f)
                {
                    bestIndex = i;
                    bestScore = score;
                }
            }

            return bestIndex >= 0 ? bestIndex : 0;
        }

        public static float SelectWidestOpenSightlineYawDeg(IReadOnlyList<float> rayClearancesByAngle, float fallbackYawDeg)
        {
            float normalizedFallback = NormalizeAngleDeg(fallbackYawDeg);
            if (rayClearancesByAngle == null || rayClearancesByAngle.Count == 0)
            {
                return normalizedFallback;
            }

            int n = rayClearancesByAngle.Count;
            float stepDeg = 360f / n;
            int bestIndex = 0;
            float bestScore = float.NegativeInfinity;
            float bestFallbackDelta = 360f;

            for (int i = 0; i < n; i++)
            {
                int prev = (i - 1 + n) % n;
                int next = (i + 1) % n;
                float fwd = Math.Max(0f, rayClearancesByAngle[i]);
                float fwdPrev = Math.Max(0f, rayClearancesByAngle[prev]);
                float fwdNext = Math.Max(0f, rayClearancesByAngle[next]);

                float coneScore = fwd * 0.50f + fwdPrev * 0.25f + fwdNext * 0.25f;

                int opp = (i + n / 2) % n;
                int oppPrev = (opp - 1 + n) % n;
                int oppNext = (opp + 1) % n;
                float rearMin = Math.Min(
                    Math.Max(0f, rayClearancesByAngle[opp]),
                    Math.Min(Math.Max(0f, rayClearancesByAngle[oppPrev]), Math.Max(0f, rayClearancesByAngle[oppNext])));
                float framingBonus = (rearMin >= MinPreferredClearanceMeters && rearMin <= 13.5f) ? 0.18f : 0f;

                float totalScore = coneScore + framingBonus;
                float yawDeg = NormalizeAngleDeg(i * stepDeg);
                float fallbackDelta = Math.Abs(ShortestAngleDeltaDeg(yawDeg, normalizedFallback));

                if (totalScore > bestScore + 0.05f ||
                    (Math.Abs(totalScore - bestScore) <= 0.05f && fallbackDelta < bestFallbackDelta - 0.1f))
                {
                    bestScore = totalScore;
                    bestIndex = i;
                    bestFallbackDelta = fallbackDelta;
                }
            }

            return NormalizeAngleDeg(bestIndex * stepDeg);
        }

        public static bool ShouldSpawnDetectiveAstrolabeAtTester(bool isOpenWorldActive)
        {
            return !isOpenWorldActive;
        }

        private static float NormalizeAngleDeg(float deg)
        {
            float m = deg % 360f;
            return m < 0f ? m + 360f : m;
        }

        private static float ShortestAngleDeltaDeg(float a, float b)
        {
            float delta = (a - b + 540f) % 360f - 180f;
            return delta < -180f ? delta + 360f : delta;
        }
    }

    /// <summary>
    /// Pure-C# FjordKeep Great Mead Hall courtyard geometry sanitization
    /// (zero Unity/Valheim type references so net8.0 unit tests can verify directly).
    /// Replaces gappy/hovering side walls, floating wood mezzanine planks, dangling parapet cubes,
    /// gappy darkwood rafters, orphan wall-lantern poles, and floor-sunk benches inside the
    /// FjordKeep stone courtyard with continuous floor-seated stone keep walls, corner pillars,
    /// and crenellated stone battlements.
    /// </summary>
    public static class FjordKeepCourtyardGeometry
    {
        public const float HallMinX = -11.5f;
        public const float HallMaxX = 11.5f;
        public const float HallMinZ = -37.5f;
        public const float HallMaxZ = -20.5f;

        private const float Rot90Y = 0.70710677f;
        private const float Rot90W = 0.70710677f;
        private const float RotNeg90Y = -0.70710677f;
        private const float Rot180Y = 1.0f;
        private const float Rot180W = 0.0f;
        private const float Rot45Y = 0.38268343f;
        private const float Rot45W = 0.92387953f;

        private static readonly float[] SideWallZCoords = { -35f, -31f, -27f, -23f };
        private static readonly float[] WallCourseYCoords = { 0f, 2f, 4f };
        private static readonly float[] SouthMerlonXCoords = { -10f, -8f, -6f, -4f, -2f, 0f, 2f, 4f, 6f, 8f, 10f };
        private static readonly float[] NorthMerlonXCoords = { -10f, -8f, -6f, -4f, -2f, 2f, 4f, 6f, 8f, 10f };
        private static readonly float[] SideMerlonZCoords = { -35f, -33f, -31f, -29f, -27f, -25f, -23f };
        private static readonly (float X, float Z)[] CornerPillarCoords =
        {
            (-10.75f, -36.75f),
            ( 10.75f, -36.75f),
            (-10.75f, -21.25f),
            ( 10.75f, -21.25f)
        };
        // Recessed stone pilaster buttresses along West/East walls (X=±10.55 every 8m) and South/North walls (Z=-36.55/-21.45)
        private static readonly (float X, float Z)[] PilasterButtressCoords =
        {
            (-10.55f, -33.0f),
            (-10.55f, -25.0f),
            ( 10.55f, -33.0f),
            ( 10.55f, -25.0f),
            ( -6.0f,  -36.55f),
            (  0.0f,  -36.55f),
            (  6.0f,  -36.55f),
            ( -6.0f,  -21.45f),
            ( -2.2f,  -21.45f),
            (  2.2f,  -21.45f),
            (  6.0f,  -21.45f)
        };
        // Authentic Norse war banners (piece_banner01 crimson, piece_banner02 blue) oriented inward against the stone walls
        private static readonly (string Prefab, float X, float Y, float Z, float RotY, float RotW)[] WarBannerPlacements =
        {
            // West inner stone wall (X=-10.38, facing East +X -> Rot90Y, Rot90W), flanking torches & astrolabe alcove (Z=-28)
            ("piece_banner01", -10.38f, 3.4f, -35.0f, Rot90Y, Rot90W),
            ("piece_banner02", -10.38f, 3.5f, -30.4f, Rot90Y, Rot90W),
            ("piece_banner02", -10.38f, 3.5f, -26.2f, Rot90Y, Rot90W),
            ("piece_banner01", -10.38f, 3.4f, -23.1f, Rot90Y, Rot90W),
            // East inner stone wall (X=+10.38, facing West -X -> RotNeg90Y, Rot90W)
            ("piece_banner01",  10.38f, 3.4f, -35.0f, RotNeg90Y, Rot90W),
            ("piece_banner02",  10.38f, 3.5f, -30.4f, RotNeg90Y, Rot90W),
            ("piece_banner01",  10.38f, 3.5f, -28.0f, RotNeg90Y, Rot90W),
            ("piece_banner02",  10.38f, 3.5f, -26.2f, RotNeg90Y, Rot90W),
            ("piece_banner01",  10.38f, 3.4f, -23.1f, RotNeg90Y, Rot90W),
            // South inner stone wall (Z=-36.38, facing North +Z -> 0, 1)
            ("piece_banner01",  -8.4f,  3.4f, -36.38f, 0f, 1f),
            ("piece_banner02",  -3.0f,  3.5f, -36.38f, 0f, 1f),
            ("piece_banner02",   3.0f,  3.5f, -36.38f, 0f, 1f),
            ("piece_banner01",   8.4f,  3.4f, -36.38f, 0f, 1f),
            // North inner stone wall (Z=-21.62, facing South -Z -> Rot180Y, Rot180W)
            ("piece_banner01",  -8.4f,  3.4f, -21.62f, Rot180Y, Rot180W),
            ("piece_banner02",  -4.1f,  3.5f, -21.62f, Rot180Y, Rot180W),
            ("piece_banner02",   4.1f,  3.5f, -21.62f, Rot180Y, Rot180W),
            ("piece_banner01",   8.4f,  3.4f, -21.62f, Rot180Y, Rot180W)
        };
        // Perimeter Viking keep barrel clusters tucked cleanly into courtyard corners (Y=0.5 seated atop stone_floor_2x2,
        // keeping all spawn points and center courtyard sightlines 100% open)
        private static readonly (float X, float Y, float Z, float RotY, float RotW)[] CornerBarrelClusters =
        {
            // SW corner cluster
            (-9.4f, 0.5f, -35.6f, 0f, 1f),
            (-8.3f, 0.5f, -35.8f, Rot45Y, Rot45W),
            (-9.6f, 0.5f, -34.5f, Rot90Y, Rot90W),
            // SE corner cluster
            ( 9.4f, 0.5f, -35.6f, 0f, 1f),
            ( 8.3f, 0.5f, -35.8f, Rot45Y, Rot45W),
            ( 9.6f, 0.5f, -34.5f, RotNeg90Y, Rot90W),
            // NW corner cluster
            (-9.4f, 0.5f, -22.4f, Rot90Y, Rot90W),
            (-8.3f, 0.5f, -22.2f, Rot45Y, Rot45W),
            // NE corner cluster
            ( 9.4f, 0.5f, -22.4f, RotNeg90Y, Rot90W),
            ( 8.3f, 0.5f, -22.2f, Rot45Y, Rot45W)
        };
        // Carved darkwood_arch framing over the West astrolabe alcove (X=-8.2, Z=-28.0) tucked flush into West wall X=-10.85
        private static readonly (float X, float Y, float Z, float RotY, float RotW)[] AstrolabeAlcoveArches =
        {
            (-10.85f, 3.10f, -29.0f, Rot90Y, Rot90W),
            (-10.85f, 3.10f, -27.0f, Rot90Y, Rot90W)
        };

        public const float MinCornerBarrelClearanceMeters = 1.6f;
        public const float MinTorchBrazierClearanceMeters = 1.65f;
        public const float MinAstrolabePedestalClearanceMeters = 1.75f;

        // Standing wrought-iron courtyard fire braziers (matches SkyArenaManager.FjordKeepCourtyardTorchOffsets),
        // West-gallery Astrolabe pedestal, and FjordKeep.blueprint wall-mounted torches so no bot/player spawns
        // overlapping a wall torch, fire brazier, or stone pedestal.
        // PushDirX/PushDirZ == (0, 0) pushes inward toward the open courtyard center (0, -29).
        private static readonly (float X, float Z, float Clearance, float PushDirX, float PushDirZ)[] CourtyardTorchAndBrazierHazards =
        {
            // 4 primary courtyard standing braziers
            (-4.8f, -33.8f, MinTorchBrazierClearanceMeters, 0f, 0f),
            ( 4.8f, -33.8f, MinTorchBrazierClearanceMeters, 0f, 0f),
            (-4.8f, -24.2f, MinTorchBrazierClearanceMeters, 0f, 0f),
            ( 4.8f, -24.2f, MinTorchBrazierClearanceMeters, 0f, 0f),
            // 4 west/east courtyard alcove standing braziers
            (-9.2f, -33.2f, MinTorchBrazierClearanceMeters, 0f, 0f),
            (-9.2f, -25.4f, MinTorchBrazierClearanceMeters, 0f, 0f),
            ( 9.2f, -33.2f, MinTorchBrazierClearanceMeters, 0f, 0f),
            ( 9.2f, -25.4f, MinTorchBrazierClearanceMeters, 0f, 0f),
            // West-gallery Detective Astrolabe pedestal
            (-8.2f, -28.0f, MinAstrolabePedestalClearanceMeters, 0f, 0f),
            // FjordKeep.blueprint hall inner wall torches (piece_walltorch)
            (-10.0f, -26.0f, MinTorchBrazierClearanceMeters, 0f, 0f),
            ( 10.0f, -26.0f, MinTorchBrazierClearanceMeters, 0f, 0f),
            // FjordKeep.blueprint outer wing & crypt wall torches
            (-36.0f,  -4.0f, MinTorchBrazierClearanceMeters,  1f,  0f),
            (-36.0f,   4.0f, MinTorchBrazierClearanceMeters,  1f,  0f),
            ( 36.0f,  -4.0f, MinTorchBrazierClearanceMeters, -1f,  0f),
            ( 36.0f,   4.0f, MinTorchBrazierClearanceMeters, -1f,  0f),
            ( -8.0f,  22.0f, MinTorchBrazierClearanceMeters,  1f,  0f),
            (  8.0f,  22.0f, MinTorchBrazierClearanceMeters, -1f,  0f),
            (  0.0f,  24.6f, MinTorchBrazierClearanceMeters,  0f, -1f)
        };

        public static bool IsFjordKeep(string? arenaName)
        {
            return !string.IsNullOrWhiteSpace(arenaName) &&
                   string.Equals(arenaName!.Trim(), "FjordKeep", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsTooCloseToCornerBarrels(
            string? arenaName,
            float relX,
            float relZ,
            float minClearanceMeters = MinCornerBarrelClearanceMeters)
        {
            if (!IsFjordKeep(arenaName))
            {
                return false;
            }

            float minSq = minClearanceMeters * minClearanceMeters;
            for (int i = 0; i < CornerBarrelClusters.Length; i++)
            {
                float dx = relX - CornerBarrelClusters[i].X;
                float dz = relZ - CornerBarrelClusters[i].Z;
                if (dx * dx + dz * dz < minSq)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsTooCloseToTorchOrBrazier(
            string? arenaName,
            float relX,
            float relZ,
            float? minClearanceOverride = null)
        {
            if (!IsFjordKeep(arenaName))
            {
                return false;
            }

            for (int i = 0; i < CourtyardTorchAndBrazierHazards.Length; i++)
            {
                var h = CourtyardTorchAndBrazierHazards[i];
                float minClear = minClearanceOverride ?? h.Clearance;
                float dx = relX - h.X;
                float dz = relZ - h.Z;
                if (dx * dx + dz * dz < minClear * minClear)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Pushes any FjordKeep courtyard spawn or patrol waypoint clear of decorative corner barrels,
        /// standing fire braziers, wall-mounted torches, and the west-gallery astrolabe pedestal so no
        /// bot or player spawns overlapping a torch, brazier, barrel, or pedestal.
        /// </summary>
        public static (float X, float Z) PushClearOfCourtyardFixtures(
            string? arenaName,
            float relX,
            float relZ,
            float minBarrelClearanceMeters = MinCornerBarrelClearanceMeters,
            float? minTorchClearanceOverride = null)
        {
            if (!IsFjordKeep(arenaName))
            {
                return (relX, relZ);
            }

            float x = relX;
            float z = relZ;
            float barrelClear = Math.Max(0.5f, minBarrelClearanceMeters);
            float barrelClearSq = barrelClear * barrelClear;
            const float interiorCenterX = 0f;
            const float interiorCenterZ = -29.0f;

            for (int pass = 0; pass < 8; pass++)
            {
                bool moved = false;

                for (int i = 0; i < CornerBarrelClusters.Length; i++)
                {
                    float bx = CornerBarrelClusters[i].X;
                    float bz = CornerBarrelClusters[i].Z;
                    float dx = x - bx;
                    float dz = z - bz;
                    float distSq = dx * dx + dz * dz;
                    if (distSq >= barrelClearSq)
                    {
                        continue;
                    }

                    float inX = interiorCenterX - bx;
                    float inZ = interiorCenterZ - bz;
                    float inLen = (float)Math.Sqrt(inX * inX + inZ * inZ);
                    if (inLen > 0.001f)
                    {
                        inX /= inLen;
                        inZ /= inLen;
                    }
                    else
                    {
                        inX = 0f;
                        inZ = 1f;
                    }

                    float dist = (float)Math.Sqrt(distSq);
                    float push = (barrelClear - dist) + 0.15f;
                    x += inX * push;
                    z += inZ * push;
                    moved = true;
                }

                for (int i = 0; i < CourtyardTorchAndBrazierHazards.Length; i++)
                {
                    var h = CourtyardTorchAndBrazierHazards[i];
                    float minClear = Math.Max(0.5f, minTorchClearanceOverride ?? h.Clearance);
                    float dx = x - h.X;
                    float dz = z - h.Z;
                    float distSq = dx * dx + dz * dz;
                    if (distSq >= minClear * minClear)
                    {
                        continue;
                    }

                    float pushX;
                    float pushZ;
                    if (Math.Abs(h.PushDirX) > 0.001f || Math.Abs(h.PushDirZ) > 0.001f)
                    {
                        pushX = h.PushDirX;
                        pushZ = h.PushDirZ;
                    }
                    else
                    {
                        pushX = interiorCenterX - h.X;
                        pushZ = interiorCenterZ - h.Z;
                    }

                    float pushLen = (float)Math.Sqrt(pushX * pushX + pushZ * pushZ);
                    if (pushLen > 0.001f)
                    {
                        pushX /= pushLen;
                        pushZ /= pushLen;
                    }
                    else
                    {
                        pushX = 0f;
                        pushZ = 1f;
                    }

                    float dist = (float)Math.Sqrt(distSq);
                    float dot = dx * pushX + dz * pushZ;
                    float push = (dot < 0f ? (-dot + minClear) : (minClear - dist)) + 0.15f;
                    x += pushX * push;
                    z += pushZ * push;
                    moved = true;
                }

                if (!moved)
                {
                    break;
                }
            }

            return (x, z);
        }

        /// <summary>
        /// Pushes any FjordKeep courtyard spawn or patrol waypoint at least
        /// <paramref name="minClearanceMeters"/> (default 1.6m) clear of decorative corner barrel clusters
        /// toward the courtyard interior so AI bots never spawn or perch atop corner barrels.
        /// </summary>
        public static (float X, float Z) PushClearOfCornerBarrels(
            string? arenaName,
            float relX,
            float relZ,
            float minClearanceMeters = MinCornerBarrelClearanceMeters)
        {
            if (!IsFjordKeep(arenaName))
            {
                return (relX, relZ);
            }

            float x = relX;
            float z = relZ;
            float minClear = Math.Max(0.5f, minClearanceMeters);
            float minSq = minClear * minClear;
            const float interiorCenterX = 0f;
            const float interiorCenterZ = -29.0f;

            for (int pass = 0; pass < 6; pass++)
            {
                bool moved = false;
                for (int i = 0; i < CornerBarrelClusters.Length; i++)
                {
                    float bx = CornerBarrelClusters[i].X;
                    float bz = CornerBarrelClusters[i].Z;
                    float dx = x - bx;
                    float dz = z - bz;
                    float distSq = dx * dx + dz * dz;
                    if (distSq >= minSq)
                    {
                        continue;
                    }

                    // Prefer nudging inward toward courtyard center so bots never get pushed into outer keep walls.
                    float inX = interiorCenterX - bx;
                    float inZ = interiorCenterZ - bz;
                    float inLen = (float)Math.Sqrt(inX * inX + inZ * inZ);
                    if (inLen > 0.001f)
                    {
                        inX /= inLen;
                        inZ /= inLen;
                    }
                    else
                    {
                        inX = 0f;
                        inZ = 1f;
                    }

                    float dist = (float)Math.Sqrt(distSq);
                    float push = (minClear - dist) + 0.15f;
                    x += inX * push;
                    z += inZ * push;
                    moved = true;
                }

                if (!moved)
                {
                    break;
                }
            }

            return (x, z);
        }

        public static float NormalizeSpawnY(string? arenaName, float x, float y, float z)
        {
            if (IsFjordKeep(arenaName) &&
                x >= -10.5f && x <= 10.5f &&
                z >= -36.5f && z <= -21.5f &&
                y > 3.5f)
            {
                return 1.0f;
            }

            return y;
        }

        public static List<BlueprintPieceDef> BuildSanitizedSpawnPieces(string? arenaName, IReadOnlyList<BlueprintPieceDef>? sourcePieces)
        {
            var output = new List<BlueprintPieceDef>(sourcePieces != null ? sourcePieces.Count + 64 : 0);
            if (sourcePieces == null || sourcePieces.Count == 0)
            {
                return output;
            }

            if (!IsFjordKeep(arenaName))
            {
                for (int i = 0; i < sourcePieces.Count; i++)
                {
                    if (sourcePieces[i] != null)
                    {
                        output.Add(sourcePieces[i]);
                    }
                }
                return output;
            }

            for (int i = 0; i < sourcePieces.Count; i++)
            {
                BlueprintPieceDef p = sourcePieces[i];
                if (p == null)
                {
                    continue;
                }

                if (ShouldStripCourtyardArtifact(p))
                {
                    continue;
                }

                output.Add(p);
            }

            // 1. Continuous floor-seated West (X=-11) & East (X=+11) stone keep walls:
            //    Y=0 spans [-1.0..+1.0] (seated 1.5m below the +0.5 stone floor top -> ZERO daylight leaks),
            //    and Z={-35,-31,-27,-23} (4m each) spans [-37..-21] seamlessly with ZERO vertical wall gaps.
            for (int side = 0; side < 2; side++)
            {
                float wx = side == 0 ? -11f : 11f;
                for (int zi = 0; zi < SideWallZCoords.Length; zi++)
                {
                    float wz = SideWallZCoords[zi];
                    for (int yi = 0; yi < WallCourseYCoords.Length; yi++)
                    {
                        output.Add(CreateCourtyardPiece("stone_wall_4x2", wx, WallCourseYCoords[yi], wz, Rot90Y, Rot90W));
                    }
                }
            }

            // 2. Solid stone corner pillars locking South/North walls to West/East walls (zero corner slits).
            for (int ci = 0; ci < CornerPillarCoords.Length; ci++)
            {
                (float cx, float cz) = CornerPillarCoords[ci];
                for (int yi = 0; yi < WallCourseYCoords.Length; yi++)
                {
                    output.Add(CreateCourtyardPiece("stone_pillar", cx, WallCourseYCoords[yi], cz, 0f, 1f));
                }
            }

            // 3. Authentic Viking stone keep crenellations crowning the Y=4 wall crest (Y=5.45 embeds 5cm into wall top).
            const float merlonY = 5.45f;
            for (int xi = 0; xi < SouthMerlonXCoords.Length; xi++)
            {
                output.Add(CreateCourtyardPiece("stone_wall_1x1", SouthMerlonXCoords[xi], merlonY, -37f, 0f, 1f));
            }

            for (int xi = 0; xi < NorthMerlonXCoords.Length; xi++)
            {
                output.Add(CreateCourtyardPiece("stone_wall_1x1", NorthMerlonXCoords[xi], merlonY, -21f, 0f, 1f));
            }

            for (int side = 0; side < 2; side++)
            {
                float wx = side == 0 ? -11f : 11f;
                for (int zi = 0; zi < SideMerlonZCoords.Length; zi++)
                {
                    output.Add(CreateCourtyardPiece("stone_wall_1x1", wx, merlonY, SideMerlonZCoords[zi], Rot90Y, Rot90W));
                }
            }

            // 4. Recessed stone pilaster buttresses breaking up bare stone wall expanses & framing the astrolabe and gate.
            for (int pi = 0; pi < PilasterButtressCoords.Length; pi++)
            {
                (float px, float pz) = PilasterButtressCoords[pi];
                for (int yi = 0; yi < WallCourseYCoords.Length; yi++)
                {
                    output.Add(CreateCourtyardPiece("stone_pillar", px, WallCourseYCoords[yi], pz, 0f, 1f));
                }
            }

            // 5. Authentic Norse war banners (crimson & blue) hung along inner stone walls flanking torches & astrolabe.
            for (int bi = 0; bi < WarBannerPlacements.Length; bi++)
            {
                var b = WarBannerPlacements[bi];
                output.Add(CreateCourtyardPiece(b.Prefab, b.X, b.Y, b.Z, b.RotY, b.RotW, category: "Furniture"));
            }

            // 6. Perimeter Viking keep props: corner barrel clusters + carved darkwood_arch framing over the astrolabe alcove.
            for (int ci = 0; ci < CornerBarrelClusters.Length; ci++)
            {
                var barrel = CornerBarrelClusters[ci];
                output.Add(CreateCourtyardPiece("piece_chest_barrel", barrel.X, barrel.Y, barrel.Z, barrel.RotY, barrel.RotW, category: "Furniture"));
            }

            for (int ai = 0; ai < AstrolabeAlcoveArches.Length; ai++)
            {
                var arch = AstrolabeAlcoveArches[ai];
                output.Add(CreateCourtyardPiece("darkwood_arch", arch.X, arch.Y, arch.Z, arch.RotY, arch.RotW, category: "Building"));
            }

            return output;
        }

        private static bool ShouldStripCourtyardArtifact(BlueprintPieceDef p)
        {
            // Never strip trap-tagged interactive pieces (e.g., chandelier_1).
            if (!string.IsNullOrWhiteSpace(p.AdditionalInfo))
            {
                return false;
            }

            if (p.PosX < HallMinX || p.PosX > HallMaxX || p.PosZ < HallMinZ || p.PosZ > HallMaxZ)
            {
                return false;
            }

            string prefab = p.Prefab ?? string.Empty;

            // Strip gappy/hovering West & East hall walls and non-functional exterior side doors (replaced cleanly above).
            if (Math.Abs(p.PosX) >= 10.5f &&
                (string.Equals(prefab, "stone_wall_4x2", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(prefab, "wood_door", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            // Strip floating unsupported Y=4 wood mezzanine planks & dangling Y=4 stone_wall_1x1 cubes.
            if (p.PosY >= 3.5f && p.PosY <= 4.5f &&
                (string.Equals(prefab, "wood_floor", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(prefab, "stone_wall_1x1", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            // Strip stairs that led up to the removed floating mezzanine.
            if (string.Equals(prefab, "wood_steepstair", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Strip gappy floating darkwood/wood roof rafters over the open-air stone courtyard.
            if (p.PosY >= 5.5f &&
                (string.Equals(prefab, "darkwood_roof_45", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(prefab, "wood_roof_top_45", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            // Strip untagged hall wall lanterns that fall back to standalone iron-banded piece_dvergr_pole posts.
            if (Math.Abs(p.PosX) >= 9.5f &&
                (string.Equals(prefab, "piece_dvergr_wall_lantern", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(prefab, "piece_dvergr_pole", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            // Strip courtyard benches/tables sunk halfway into the Y=0 stone flagstones (protruding like stray beams).
            if (p.PosY <= 0.5f &&
                (string.Equals(prefab, "piece_bench01", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(prefab, "piece_table", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            return false;
        }

        private static BlueprintPieceDef CreateCourtyardPiece(
            string prefab,
            float x,
            float y,
            float z,
            float rotY,
            float rotW,
            string category = "Building")
        {
            return new BlueprintPieceDef
            {
                Prefab = prefab,
                Category = category,
                PosX = x,
                PosY = y,
                PosZ = z,
                RotX = 0f,
                RotY = rotY,
                RotZ = 0f,
                RotW = rotW,
                AdditionalInfo = string.Empty,
                ScaleX = 1f,
                ScaleY = 1f,
                ScaleZ = 1f
            };
        }
    }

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
        private volatile bool _isBuildingArena;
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
        private Material? _wardRingMaterial;
        private GameObject? _wardTorchStagingHolder;
        private readonly List<GameObject> _wardTorchObjects = new List<GameObject>(12);
        private float _wardRingCenterX;
        private float _wardRingCenterZ;
        private float _wardRingRadius;
        private const int BoundaryWardTorchCount = 12;

        public const float OpenWorldShrineVegetationClearRadiusMeters = 6.5f;
        public const float BoundaryWardRingFadeStartDistanceMeters = 15.0f;
        private const float BoundaryWardRingMaxAlpha = 0.42f;

        private sealed class TttWardRingProximityFade : MonoBehaviour
        {
            public LineRenderer? RingRenderer;
            public Material? RingMaterial;
            public float CenterX;
            public float CenterZ;
            public float Radius;

            private float _lastAppliedAlpha = -1f;

            public void RefreshAlphaNow()
            {
                if (RingRenderer == null)
                {
                    return;
                }

                Vector3 viewerPos;
                if (Player.m_localPlayer != null)
                {
                    viewerPos = Player.m_localPlayer.transform.position;
                }
                else if (GameCamera.instance != null && GameCamera.instance.m_camera != null)
                {
                    viewerPos = GameCamera.instance.m_camera.transform.position;
                }
                else
                {
                    RingRenderer.enabled = false;
                    _lastAppliedAlpha = 0f;
                    return;
                }

                float alpha = ComputeBoundaryWardRingAlphaCore(
                    viewerPos.x,
                    viewerPos.z,
                    CenterX,
                    CenterZ,
                    Radius,
                    BoundaryWardRingFadeStartDistanceMeters);

                if (Mathf.Abs(alpha - _lastAppliedAlpha) < 0.004f)
                {
                    return;
                }

                _lastAppliedAlpha = alpha;
                bool visible = alpha > 0.005f;
                if (RingRenderer.enabled != visible)
                {
                    RingRenderer.enabled = visible;
                }

                if (visible)
                {
                    Color wardColor = new Color(0.28f, 0.85f, 1.0f, alpha);
                    RingRenderer.startColor = wardColor;
                    RingRenderer.endColor = wardColor;
                    if (RingMaterial != null)
                    {
                        RingMaterial.color = wardColor;
                    }
                }
            }

            private void Update()
            {
                RefreshAlphaNow();
            }
        }

        private sealed class TttShrineLightFlicker : MonoBehaviour
        {
            public Light? TargetLight;
            public float BaseIntensity = 2.0f;
            public float Amplitude = 0.22f;
            public float Speed = 5.5f;
            public float PhaseOffset;

            private void Update()
            {
                if (TargetLight == null)
                {
                    return;
                }

                float t = Time.unscaledTime * Speed + PhaseOffset;
                float wave = Mathf.Sin(t) * 0.65f + Mathf.Sin(t * 2.37f + 1.1f) * 0.35f;
                TargetLight.intensity = Mathf.Max(0.4f, BaseIntensity + wave * Amplitude);
            }
        }

        private readonly struct TesterMonolithLightEntry
        {
            public readonly string TesterId;
            public readonly Light Light;
            public readonly Color IdleColor;
            public readonly float IdleIntensity;
            public readonly TttShrineLightFlicker? Flicker;

            public TesterMonolithLightEntry(
                string testerId,
                Light light,
                Color idleColor,
                float idleIntensity,
                TttShrineLightFlicker? flicker)
            {
                TesterId = testerId;
                Light = light;
                IdleColor = idleColor;
                IdleIntensity = idleIntensity;
                Flicker = flicker;
            }
        }

        private GameObject? _arenaDecorationsRoot;
        private GameObject? _arenaDecorationsStagingHolder;
        private readonly List<GameObject> _arenaDecorationObjects = new List<GameObject>();
        private readonly List<TesterMonolithLightEntry> _testerMonolithLights = new List<TesterMonolithLightEntry>();
        private string _arenaDecorationsKey = string.Empty;
        private static Material? _sharedEmberMaterial;
        private static Texture2D? _sharedEmberTexture;

        public const float OpenWorldShrineMinPreferredClearanceMeters = 4.2f;
        public const int OpenWorldShrineScanAnglesPerRing = 8;
        public static readonly float[] OpenWorldShrineScanRadii = { 0f, 2.5f, 4.5f, 6.5f, 8.5f };

        public readonly struct OpenWorldShrineClearingCandidate
        {
            public readonly float X;
            public readonly float Y;
            public readonly float Z;
            public readonly float HorizontalClearance;
            public readonly float SlopeDelta;
            public readonly float DistanceFromAnchor;
            public readonly bool IsAboveWater;

            public OpenWorldShrineClearingCandidate(
                float x,
                float y,
                float z,
                float horizontalClearance,
                float slopeDelta,
                float distanceFromAnchor,
                bool isAboveWater)
            {
                X = x;
                Y = y;
                Z = z;
                HorizontalClearance = horizontalClearance;
                SlopeDelta = slopeDelta;
                DistanceFromAnchor = distanceFromAnchor;
                IsAboveWater = isAboveWater;
            }
        }

        private static readonly string[] FoliageSuppressionSubstrings =
        {
            "Bush",
            "Shrub",
            "small",
            "Beech",
            "FirTree",
            "PineTree",
            "Birch",
            "Oak",
            "Rock_"
        };

        private static readonly (float RelX, float RelZ)[] BrazierWinchCandidateOffsets =
        {
            (3.4f, 2.8f),
            (-3.6f, 2.6f),
            (4.6f, -2.6f),
            (0.0f, 3.8f)
        };

        private static readonly (float RelX, float RelZ)[] MeadCauldronCandidateOffsets =
        {
            (-3.4f, -2.6f),
            (3.6f, -3.2f),
            (-4.6f, 2.6f),
            (0.0f, -3.8f)
        };
        private static readonly Dictionary<GameObject, (bool hasSmoke, bool hasFireplace)> _prefabLightCache = new Dictionary<GameObject, (bool hasSmoke, bool hasFireplace)>();
        private static ZNetScene? _cachedPrefabNetScene;
        private static readonly Dictionary<string, GameObject?> _prefabLookupCache =
            new Dictionary<string, GameObject?>(StringComparer.OrdinalIgnoreCase);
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

        public static float ComputeBoundaryWardRingAlphaCore(
            float playerX,
            float playerZ,
            float centerX,
            float centerZ,
            float radius,
            float fadeDistanceMeters = BoundaryWardRingFadeStartDistanceMeters)
        {
            if (radius < 10f || fadeDistanceMeters <= 0.01f)
            {
                return 0f;
            }

            float dx = playerX - centerX;
            float dz = playerZ - centerZ;
            float distFromCenter = (float)Math.Sqrt(dx * dx + dz * dz);
            float distToPerimeter = radius - distFromCenter;
            if (distToPerimeter >= fadeDistanceMeters)
            {
                return 0f;
            }

            float t = 1f - (Math.Max(0f, distToPerimeter) / fadeDistanceMeters);
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return t * t * BoundaryWardRingMaxAlpha;
        }

        public static bool IsPointInsideShrineVegetationClearZoneCore(
            float px,
            float pz,
            float shrineX,
            float shrineZ,
            float radiusMeters = OpenWorldShrineVegetationClearRadiusMeters)
        {
            if (radiusMeters <= 0.01f)
            {
                return false;
            }

            float dx = px - shrineX;
            float dz = pz - shrineZ;
            return (dx * dx + dz * dz) <= (radiusMeters * radiusMeters);
        }

        internal bool IsPointInsideShrineVegetationClearZone(Vector3 worldPos)
        {
            if (!_isOpenWorldActive || !PrimaryBloodOathShrinePos.HasValue)
            {
                return false;
            }

            Vector3 shrine = PrimaryBloodOathShrinePos.Value;
            return IsPointInsideShrineVegetationClearZoneCore(
                worldPos.x,
                worldPos.z,
                shrine.x,
                shrine.z,
                OpenWorldShrineVegetationClearRadiusMeters);
        }
        public bool IsBuildingArena => _isBuildingArena;
        public Vector3? PrimaryBloodOathShrinePos { get; private set; }
        public Quaternion PrimaryBloodOathShrineRot { get; private set; } = Quaternion.identity;

        public static bool ShouldProtectWearNTearSupportCore(
            bool isBuildingArena,
            bool isTttSessionActive,
            bool isArenaPiece,
            bool isSkyEditPiece,
            bool isInsideActiveArenaBounds)
        {
            if (isBuildingArena)
            {
                return true;
            }

            if (!isTttSessionActive)
            {
                return false;
            }

            return isArenaPiece || isSkyEditPiece || isInsideActiveArenaBounds;
        }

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
            UnicastRpcBus.OnTesterResultReceived += HandleClientTesterResult;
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
            RefreshZeroZdoArenaDecorations();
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

            if (pkt.Phase == RoundPhase.Wait || pkt.Phase == RoundPhase.Prep)
            {
                Instance.CleanupArenaRoundArtifacts();
                Instance.RefreshZeroZdoArenaDecorations();
                Instance.ResetTesterMonolithLights();
                if (pkt.Phase == RoundPhase.Prep)
                {
                    GroundedWorldProtectionPatches.ClearUnlockQueueQuietly();
                    if (Player.m_localPlayer != null)
                    {
                        GroundedWorldProtectionPatches.ClearFreezingAndColdQuietly(Player.m_localPlayer);
                    }
                }
            }
            else if (pkt.Phase == RoundPhase.Active)
            {
                GroundedWorldProtectionPatches.ClearUnlockQueueQuietly();
                if (Player.m_localPlayer != null)
                {
                    GroundedWorldProtectionPatches.ClearFreezingAndColdQuietly(Player.m_localPlayer);
                }
            }
            else
            {
                Instance.DestroyZeroZdoArenaDecorations();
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
                (float safeX, float safeZ) = FjordKeepCourtyardGeometry.PushClearOfCourtyardFixtures(definition.Name, sp.X, sp.Z);
                float spY = FjordKeepCourtyardGeometry.NormalizeSpawnY(definition.Name, safeX, sp.Y, safeZ);
                _worldSpawns.Add((centerX + safeX, elevationY + spY, centerZ + safeZ, sp.Yaw));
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
            DestroyZeroZdoArenaDecorations();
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
            if (_sharedEmberMaterial != null)
            {
                UnityEngine.Object.Destroy(_sharedEmberMaterial);
                _sharedEmberMaterial = null;
            }
            if (_sharedEmberTexture != null)
            {
                UnityEngine.Object.Destroy(_sharedEmberTexture);
                _sharedEmberTexture = null;
            }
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
                if (!GUIManager.IsHeadless())
                {
                    RefreshZeroZdoArenaDecorations();
                }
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
                if (!GUIManager.IsHeadless())
                {
                    RefreshZeroZdoArenaDecorations();
                }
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
                _isBuildingArena = true;
                try
                {
                    bool nonPersistent = resolvedY < SkyArenaMinY || useOpenWorld;
                    bool snapOutdoorYardProps = !useOpenWorld && resolvedY < SkyArenaMinY && !isOceanFjord;
                    if (snapOutdoorYardProps)
                    {
                        SuppressOverlappingWorldVisuals(definition, resolvedX, resolvedZ);
                    }

                    SpawnArenaPieces(definition, resolvedX, resolvedY, resolvedZ, nonPersistent, snapOutdoorYardProps);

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
                    LockArenaPieces();
                }
                finally
                {
                    _isBuildingArena = false;
                }
            }
            else
            {
                HydrateTaggedArenaZdoIndexIfNeeded();
                LockArenaPieces();
            }

            _loadedArenaKey = targetKey;
            RefreshRunicWardPerimeterRing();
            if (!GUIManager.IsHeadless())
            {
                RefreshZeroZdoArenaDecorations();
            }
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
                (float safeX, float safeZ) = FjordKeepCourtyardGeometry.PushClearOfCourtyardFixtures(definition.Name, sp.X, sp.Z);
                float spY = FjordKeepCourtyardGeometry.NormalizeSpawnY(definition.Name, safeX, sp.Y, safeZ);
                _worldSpawns.Add((centerX + safeX, elevationY + spY, centerZ + safeZ, sp.Yaw));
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

            bool IsProtectedArenaOrPlayerObject(GameObject go)
            {
                if (go == null) return true;
                if ((go.hideFlags & HideFlags.HideAndDontSave) != 0) return true;
                Transform root = go.transform.root;
                if (root != null && root.gameObject != null && (root.gameObject.hideFlags & HideFlags.HideAndDontSave) != 0)
                {
                    return true;
                }

                if (go.name.StartsWith("ValheimTTT_", StringComparison.Ordinal) ||
                    go.name.StartsWith("TTT_", StringComparison.Ordinal))
                {
                    return true;
                }

                if (go.GetComponentInParent<Player>() != null) return true;
                if (go.GetComponentInParent<TttSabotageFixture>() != null) return true;
                if (go.GetComponentInChildren<TttSabotageFixture>(true) != null) return true;

                ZNetView nv = go.GetComponentInParent<ZNetView>();
                if (nv != null && nv.IsValid())
                {
                    ZDO? zdo = nv.GetZDO();
                    if (zdo != null &&
                        (zdo.GetBool(TttZdoKeys.ArenaPieceTag, false) ||
                         zdo.GetInt(TttZdoKeys.RoundDynamicTag, 0) != 0 ||
                         zdo.GetInt(TttZdoKeys.CorpseUid, 0) != 0))
                    {
                        return true;
                    }
                }

                return false;
            }

            void TrySuppressGameObject(GameObject? go)
            {
                if (go == null || !go.activeSelf) return;
                if (IsProtectedArenaOrPlayerObject(go)) return;

                Vector3 p = go.transform.position;
                if (p.x >= worldMinX && p.x <= worldMaxX && p.z >= worldMinZ && p.z <= worldMaxZ)
                {
                    go.SetActive(false);
                    if (_suppressedVisualInstanceIds.Add(go.GetInstanceID()))
                    {
                        _suppressedWorldVisuals.Add(go);
                    }
                }
            }

            float boxCenterX = 0.5f * (worldMinX + worldMaxX);
            float boxCenterZ = 0.5f * (worldMinZ + worldMaxZ);
            float boxHalfX = Math.Max(1.0f, 0.5f * (worldMaxX - worldMinX));
            float boxHalfZ = Math.Max(1.0f, 0.5f * (worldMaxZ - worldMinZ));
            Vector3 boxCenter = new Vector3(boxCenterX, _elevationY + 8.0f, boxCenterZ);
            Vector3 boxHalfExtents = new Vector3(boxHalfX, 28.0f, boxHalfZ);

            Collider[] overlaps = Physics.OverlapBox(
                boxCenter,
                boxHalfExtents,
                Quaternion.identity,
                ~0,
                QueryTriggerInteraction.Collide);

            if (overlaps == null || overlaps.Length == 0)
            {
                return;
            }

            float preCheckMinX = worldMinX - 2.0f;
            float preCheckMaxX = worldMaxX + 2.0f;
            float preCheckMinZ = worldMinZ - 2.0f;
            float preCheckMaxZ = worldMaxZ + 2.0f;
            var checkedRootIds = new HashSet<int>();
            var checkedColliderObjectIds = new HashSet<int>();

            for (int i = 0; i < overlaps.Length; i++)
            {
                Collider? col = overlaps[i];
                if (col == null) continue;

                GameObject colGo = col.gameObject;
                if (!colGo.activeInHierarchy) continue;

                if (!checkedColliderObjectIds.Add(colGo.GetInstanceID())) continue;

                // Fast raw XZ bounds check BEFORE any GetComponentInParent calls.
                Vector3 p = col.transform.position;
                if (p.x < preCheckMinX || p.x > preCheckMaxX || p.z < preCheckMinZ || p.z > preCheckMaxZ)
                {
                    continue;
                }

                Transform rootTransform = col.transform.root;
                GameObject rootGo = rootTransform != null ? rootTransform.gameObject : colGo;
                int rootId = rootGo.GetInstanceID();
                if (checkedRootIds.Contains(rootId))
                {
                    continue;
                }

                if ((rootGo.hideFlags & HideFlags.HideAndDontSave) != 0 ||
                    rootGo.name.StartsWith("ValheimTTT_", StringComparison.Ordinal) ||
                    rootGo.name.StartsWith("TTT_", StringComparison.Ordinal))
                {
                    checkedRootIds.Add(rootId);
                    continue;
                }

                if (col.GetComponentInParent<Heightmap>() != null ||
                    col.GetComponentInParent<Player>() != null)
                {
                    if (rootGo.GetComponent<Heightmap>() != null || rootGo.GetComponent<Player>() != null)
                    {
                        checkedRootIds.Add(rootId);
                    }
                    continue;
                }

                Component? suppressComp =
                    (Component?)col.GetComponentInParent<TreeBase>() ??
                    (Component?)col.GetComponentInParent<MineRock>() ??
                    (Component?)col.GetComponentInParent<MineRock5>() ??
                    (Component?)col.GetComponentInParent<Destructible>() ??
                    (Component?)col.GetComponentInParent<Pickable>() ??
                    (Component?)col.GetComponentInParent<TreeLog>();

                if (suppressComp != null)
                {
                    TrySuppressGameObject(suppressComp.gameObject);
                    continue;
                }

                if (col.GetComponentInParent<Piece>() != null ||
                    col.GetComponentInParent<WearNTear>() != null)
                {
                    if (rootGo.GetComponent<Piece>() != null || rootGo.GetComponent<WearNTear>() != null)
                    {
                        checkedRootIds.Add(rootId);
                    }
                    continue;
                }

                GameObject? matchedTarget = ResolveNamedFoliageTarget(col.transform);
                if (matchedTarget != null)
                {
                    TrySuppressGameObject(matchedTarget);
                }
            }
        }

        private static bool MatchesFoliageSuppressionName(string? name)
        {
            if (string.IsNullOrEmpty(name)) return false;

            for (int i = 0; i < FoliageSuppressionSubstrings.Length; i++)
            {
                if (name!.IndexOf(FoliageSuppressionSubstrings[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static GameObject? ResolveNamedFoliageTarget(Transform leaf)
        {
            GameObject? candidate = null;
            Transform? cur = leaf;
            int depth = 0;
            while (cur != null && depth < 6)
            {
                GameObject go = cur.gameObject;
                if (go.GetComponent<Heightmap>() != null ||
                    go.GetComponent<Player>() != null ||
                    go.GetComponent<Piece>() != null ||
                    go.GetComponent<WearNTear>() != null ||
                    go.GetComponent<TttSabotageFixture>() != null)
                {
                    break;
                }

                if (MatchesFoliageSuppressionName(go.name))
                {
                    candidate = go;
                }

                cur = cur.parent;
                depth++;
            }

            return candidate;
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
            if (GUIManager.IsHeadless())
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
            _wardRingObject = new GameObject("ValheimTTT_RunicWardPerimeterRing")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            UnityEngine.Object.DontDestroyOnLoad(_wardRingObject);
            LineRenderer lr = _wardRingObject.AddComponent<LineRenderer>();
            lr.loop = true;
            lr.useWorldSpace = true;
            lr.positionCount = segments;
            lr.startWidth = 0.22f;
            lr.endWidth = 0.22f;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;

            Material? mat = null;
            Shader? shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
            if (shader != null)
            {
                mat = new Material(shader)
                {
                    name = "ValheimTTT_RunicWardRingMat",
                    hideFlags = HideFlags.HideAndDontSave,
                    color = new Color(0.28f, 0.85f, 1.0f, 0f)
                };
                lr.sharedMaterial = mat;
                _wardRingMaterial = mat;
            }

            Color initialWardColor = new Color(0.28f, 0.85f, 1.0f, 0f);
            lr.startColor = initialWardColor;
            lr.endColor = initialWardColor;
            lr.enabled = false;

            float step = Mathf.PI * 2f / segments;
            for (int i = 0; i < segments; i++)
            {
                float ang = i * step;
                float wx = _centerX + Mathf.Cos(ang) * _activeBoundaryRadius;
                float wz = _centerZ + Mathf.Sin(ang) * _activeBoundaryRadius;
                float wy = TttGroundedSiteLocator.SampleLiveGroundHeight(wx, wz, _elevationY) + 0.65f;
                lr.SetPosition(i, new Vector3(wx, wy, wz));
            }

            TttWardRingProximityFade fade = _wardRingObject.AddComponent<TttWardRingProximityFade>();
            fade.RingRenderer = lr;
            fade.RingMaterial = mat;
            fade.CenterX = _centerX;
            fade.CenterZ = _centerZ;
            fade.Radius = _activeBoundaryRadius;
            fade.RefreshAlphaNow();

            _wardRingRenderer = lr;
            _wardRingCenterX = _centerX;
            _wardRingCenterZ = _centerZ;
            _wardRingRadius = _activeBoundaryRadius;

            SpawnZeroZdoBoundaryWardTorches();
        }

        private void SpawnZeroZdoBoundaryWardTorches()
        {
            if (GUIManager.IsHeadless())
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
                    ?? ZNetScene.instance.GetPrefab("piece_groundtorch")
                    ?? ZNetScene.instance.GetPrefab("piece_groundtorch_wood")
                    ?? ZNetScene.instance.GetPrefab("guard_stone");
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

                        // Strip all network, physics, wear, smoke, fireplace, AI, and material-variation scripts BEFORE activating.
                        StripZeroZdoDecorationComponents(torchGo, stripColliders: true, stripVanillaInteractions: true);

                        torchGo.transform.SetParent(_wardRingObject.transform, worldPositionStays: true);
                        torchGo.SetActive(true);
                    }
                }

                if (torchGo == null)
                {
                    torchGo = new GameObject($"ValheimTTT_BoundaryWardTorchFallback_{i}");
                    torchGo.hideFlags = HideFlags.HideAndDontSave;
                    torchGo.transform.SetParent(_wardRingObject.transform, worldPositionStays: false);
                    torchGo.transform.position = pos + new Vector3(0f, 1.1f, 0f);
                    AddEmberParticles(
                        torchGo,
                        new Color(0.28f, 0.85f, 1.0f, 0.92f),
                        new Color(0.14f, 0.55f, 0.95f, 0.65f));
                }

                Light wardLight = torchGo.AddComponent<Light>();
                wardLight.type = LightType.Point;
                wardLight.color = new Color(0.28f, 0.85f, 1.0f);
                wardLight.range = 7.5f;
                wardLight.intensity = 1.6f;

                _wardTorchObjects.Add(torchGo);
            }
        }

        private static void StripZeroZdoDecorationComponents(
            GameObject root,
            bool stripColliders,
            bool stripVanillaInteractions)
        {
            if (root == null) return;

            StripTorchComponentsImmediate<PrivateArea>(root);
            StripTorchComponentsImmediate<CraftingStation>(root);
            StripTorchComponentsImmediate<Container>(root);
            StripTorchComponentsImmediate<Fermenter>(root);
            StripTorchComponentsImmediate<RandomMaterialValues>(root);
            StripTorchComponentsImmediate<MaterialVariation>(root);
            StripTorchComponentsImmediate<StaticPhysics>(root);
            StripTorchComponentsImmediate<TimedDestruction>(root);
            StripTorchComponentsImmediate<EffectArea>(root);
            StripTorchComponentsImmediate<CinderSpawner>(root);
            StripTorchComponentsImmediate<Fireplace>(root);
            StripTorchComponentsImmediate<SmokeSpawner>(root);
            StripTorchComponentsImmediate<Piece>(root);
            StripTorchComponentsImmediate<WearNTear>(root);
            StripTorchComponentsImmediate<ItemDrop>(root);
            StripTorchComponentsImmediate<Character>(root);
            StripTorchComponentsImmediate<BaseAI>(root);
            StripTorchComponentsImmediate<ZSyncTransform>(root);
            StripTorchComponentsImmediate<ZSyncAnimation>(root);

            if (stripVanillaInteractions)
            {
                MonoBehaviour[] behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
                for (int i = 0; i < behaviours.Length; i++)
                {
                    MonoBehaviour mb = behaviours[i];
                    if (mb != null && !(mb is TttSabotageFixture) && (mb is Hoverable || mb is Interactable))
                    {
                        UnityEngine.Object.DestroyImmediate(mb);
                    }
                }
            }

            StripTorchComponentsImmediate<ZNetView>(root);
            if (stripColliders)
            {
                StripTorchComponentsImmediate<Collider>(root);
            }
            StripTorchComponentsImmediate<Rigidbody>(root);
        }

        private static Material? GetOrCreateSharedEmberMaterial()
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            if (_sharedEmberTexture == null)
            {
                const int size = 32;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
                {
                    name = "ValheimTTT_SoftEmberGlowTex",
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };

                var pixels = new Color32[size * size];
                float half = (size - 1) * 0.5f;
                for (int y = 0; y < size; y++)
                {
                    float dy = (y - half) / half;
                    for (int x = 0; x < size; x++)
                    {
                        float dx = (x - half) / half;
                        float r = Mathf.Sqrt(dx * dx + dy * dy);
                        float falloff = Mathf.Clamp01(1f - r);
                        // Smooth radial glow core without square edges
                        float alpha = falloff * falloff * (0.35f + 0.65f * falloff);
                        byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                        pixels[y * size + x] = new Color32(255, 255, 255, a);
                    }
                }

                tex.SetPixels32(pixels);
                tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                _sharedEmberTexture = tex;
            }

            if (_sharedEmberMaterial == null)
            {
                Shader? shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
                if (shader != null)
                {
                    var mat = new Material(shader)
                    {
                        name = "ValheimTTT_SoftEmberMat",
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    if (_sharedEmberTexture != null)
                    {
                        mat.mainTexture = _sharedEmberTexture;
                        if (mat.HasProperty("_MainTex"))
                        {
                            mat.SetTexture("_MainTex", _sharedEmberTexture);
                        }
                    }

                    _sharedEmberMaterial = mat;
                }
            }

            return _sharedEmberMaterial;
        }

        private static void ApplySoftEmberFadeAndRenderer(ParticleSystem ps, GameObject target, float endSizeScale)
        {
            var sizeOverLifetime = ps.sizeOverLifetime;
            sizeOverLifetime.enabled = true;
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, endSizeScale));

            var colorOverLifetime = ps.colorOverLifetime;
            colorOverLifetime.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(Color.white, 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(1f, 0.14f),
                    new GradientAlphaKey(0.85f, 0.65f),
                    new GradientAlphaKey(0f, 1f)
                });
            colorOverLifetime.color = new ParticleSystem.MinMaxGradient(grad);

            Material? mat = GetOrCreateSharedEmberMaterial();
            if (mat != null)
            {
                ParticleSystemRenderer? renderer = target.GetComponent<ParticleSystemRenderer>();
                if (renderer != null)
                {
                    renderer.sharedMaterial = mat;
                }
            }
        }

        private static void AddEmberParticles(GameObject target, Color colorA, Color colorB)
        {
            if (target == null || GUIManager.IsHeadless()) return;

            var embers = target.AddComponent<ParticleSystem>();
            var main = embers.main;
            main.duration = 2.0f;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.22f, 0.62f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.18f);
            main.startColor = new ParticleSystem.MinMaxGradient(colorA, colorB);
            main.gravityModifier = -0.18f;
            main.maxParticles = 24;

            var emission = embers.emission;
            emission.enabled = true;
            emission.rateOverTime = 12f;

            var shape = embers.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.20f;

            ApplySoftEmberFadeAndRenderer(embers, target, endSizeScale: 0.20f);
            embers.Play();
        }

        private static void AddMonolithEmberSparks(GameObject target, Color colorA, Color colorB)
        {
            if (target == null || GUIManager.IsHeadless()) return;

            var sparks = target.AddComponent<ParticleSystem>();
            var main = sparks.main;
            main.duration = 2.4f;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.95f, 1.85f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.10f, 0.28f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.065f);
            main.startColor = new ParticleSystem.MinMaxGradient(colorA, colorB);
            main.gravityModifier = -0.09f;
            main.maxParticles = 18;

            var emission = sparks.emission;
            emission.enabled = true;
            emission.rateOverTime = 7.5f;

            var shape = sparks.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.14f;

            ApplySoftEmberFadeAndRenderer(sparks, target, endSizeScale: 0.15f);
            sparks.Play();
        }

        private static void AddTorchFlameParticles(GameObject target, Color colorA, Color colorB)
        {
            if (target == null || GUIManager.IsHeadless()) return;

            var flames = target.AddComponent<ParticleSystem>();
            var main = flames.main;
            main.duration = 1.5f;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.32f, 0.62f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.34f, 0.68f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.22f);
            main.startColor = new ParticleSystem.MinMaxGradient(colorA, colorB);
            main.gravityModifier = -0.32f;
            main.maxParticles = 24;

            var emission = flames.emission;
            emission.enabled = true;
            emission.rateOverTime = 20f;

            var shape = flames.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 12f;
            shape.radius = 0.06f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            ApplySoftEmberFadeAndRenderer(flames, target, endSizeScale: 0.18f);
            flames.Play();
        }

        public static (float OffsetX, float OffsetZ)[] BuildOpenWorldShrineScanOffsets()
        {
            var offsets = new List<(float OffsetX, float OffsetZ)>(1 + (OpenWorldShrineScanRadii.Length - 1) * OpenWorldShrineScanAnglesPerRing);
            for (int r = 0; r < OpenWorldShrineScanRadii.Length; r++)
            {
                float radius = OpenWorldShrineScanRadii[r];
                if (radius <= 0.001f)
                {
                    offsets.Add((0f, 0f));
                    continue;
                }

                for (int a = 0; a < OpenWorldShrineScanAnglesPerRing; a++)
                {
                    double rad = a * (2.0 * Math.PI / OpenWorldShrineScanAnglesPerRing);
                    float ox = (float)(Math.Sin(rad) * radius);
                    float oz = (float)(Math.Cos(rad) * radius);
                    offsets.Add((ox, oz));
                }
            }

            return offsets.ToArray();
        }

        public static int SelectBestOpenWorldShrineCandidateCore(IReadOnlyList<OpenWorldShrineClearingCandidate> candidates)
        {
            if (candidates == null || candidates.Count == 0)
            {
                return -1;
            }

            bool anyDry = false;
            bool anyWideDry = false;
            for (int i = 0; i < candidates.Count; i++)
            {
                OpenWorldShrineClearingCandidate c = candidates[i];
                if (c.IsAboveWater)
                {
                    anyDry = true;
                    if (c.HorizontalClearance >= OpenWorldShrineMinPreferredClearanceMeters)
                    {
                        anyWideDry = true;
                    }
                }
            }

            int bestIndex = -1;
            float bestScore = float.NegativeInfinity;

            for (int i = 0; i < candidates.Count; i++)
            {
                OpenWorldShrineClearingCandidate c = candidates[i];
                if (anyDry && !c.IsAboveWater)
                {
                    continue;
                }

                if (anyWideDry && c.HorizontalClearance < OpenWorldShrineMinPreferredClearanceMeters)
                {
                    continue;
                }

                float clearance = Math.Max(0f, c.HorizontalClearance);
                float slope = Math.Max(0f, c.SlopeDelta);
                float dist = Math.Max(0f, c.DistanceFromAnchor);

                float score = anyWideDry
                    ? (Math.Min(clearance, 8.5f) * 1.15f - slope * 6.5f - dist * 0.14f)
                    : (clearance * 4.5f - slope * 3.5f - dist * 0.10f);

                if (bestIndex < 0 || score > bestScore + 1e-4f)
                {
                    bestIndex = i;
                    bestScore = score;
                }
            }

            return bestIndex >= 0 ? bestIndex : 0;
        }

        public static float SelectWidestOpenSightlineYawDegCore(IReadOnlyList<float> rayClearancesByAngle, float fallbackYawDeg)
        {
            float normalizedFallback = NormalizeAngleDeg(fallbackYawDeg);
            if (rayClearancesByAngle == null || rayClearancesByAngle.Count == 0)
            {
                return normalizedFallback;
            }

            int n = rayClearancesByAngle.Count;
            float stepDeg = 360f / n;
            int bestIndex = 0;
            float bestScore = float.NegativeInfinity;
            float bestFallbackDelta = 360f;

            for (int i = 0; i < n; i++)
            {
                int prev = (i - 1 + n) % n;
                int next = (i + 1) % n;
                float fwd = Math.Max(0f, rayClearancesByAngle[i]);
                float fwdPrev = Math.Max(0f, rayClearancesByAngle[prev]);
                float fwdNext = Math.Max(0f, rayClearancesByAngle[next]);

                float coneScore = fwd * 0.50f + fwdPrev * 0.25f + fwdNext * 0.25f;

                // Subtle tie-breaking preference for placing village huts framing the rear background
                // (4.2m..13.5m behind the monolith) while facing the open clearing foreground.
                int opp = (i + n / 2) % n;
                int oppPrev = (opp - 1 + n) % n;
                int oppNext = (opp + 1) % n;
                float rearMin = Math.Min(
                    Math.Max(0f, rayClearancesByAngle[opp]),
                    Math.Min(Math.Max(0f, rayClearancesByAngle[oppPrev]), Math.Max(0f, rayClearancesByAngle[oppNext])));
                float framingBonus = (rearMin >= OpenWorldShrineMinPreferredClearanceMeters && rearMin <= 13.5f) ? 0.18f : 0f;

                float totalScore = coneScore + framingBonus;
                float yawDeg = NormalizeAngleDeg(i * stepDeg);
                float fallbackDelta = Math.Abs(ShortestAngleDeltaDeg(yawDeg, normalizedFallback));

                if (totalScore > bestScore + 0.05f ||
                    (Math.Abs(totalScore - bestScore) <= 0.05f && fallbackDelta < bestFallbackDelta - 0.1f))
                {
                    bestScore = totalScore;
                    bestIndex = i;
                    bestFallbackDelta = fallbackDelta;
                }
            }

            return NormalizeAngleDeg(bestIndex * stepDeg);
        }

        public static bool ShouldSpawnDetectiveAstrolabeAtTesterCore(bool isOpenWorldActive)
        {
            return !isOpenWorldActive;
        }

        internal static (float OffsetX, float OffsetZ) ComputeTesterAstrolabeLocalOffset(float testerYawDeg)
        {
            double rad = testerYawDeg * (Math.PI / 180.0);
            double sin = Math.Sin(rad);
            double cos = Math.Cos(rad);
            // Matches Quaternion.Euler(0, testerYawDeg, 0) * (Vector3.right * 1.45f + Vector3.forward * 0.55f)
            float offsetX = (float)(cos * 1.45 + sin * 0.55);
            float offsetZ = (float)(-sin * 1.45 + cos * 0.55);
            return (offsetX, offsetZ);
        }

        private static float NormalizeAngleDeg(float deg)
        {
            float m = deg % 360f;
            return m < 0f ? m + 360f : m;
        }

        private static float ShortestAngleDeltaDeg(float a, float b)
        {
            float delta = (a - b + 540f) % 360f - 180f;
            return delta < -180f ? delta + 360f : delta;
        }

        private bool IsShrineClearingObstacleCollider(Collider? col, float groundY, int terrainLayer)
        {
            if (col == null || !col.enabled || col.isTrigger)
            {
                return false;
            }

            if (terrainLayer >= 0 && col.gameObject.layer == terrainLayer)
            {
                return false;
            }

            if (col.GetComponentInParent<Heightmap>() != null ||
                col.GetComponentInParent<Player>() != null ||
                col.GetComponentInParent<Character>() != null)
            {
                return false;
            }

            if (_arenaDecorationsRoot != null && col.transform.IsChildOf(_arenaDecorationsRoot.transform))
            {
                return false;
            }

            Bounds b = col.bounds;
            if (b.max.y <= groundY + 0.35f || b.min.y >= groundY + 6.0f)
            {
                return false;
            }

            return true;
        }

        private static Vector3 SafeClosestPointOnCollider(Collider col, Vector3 point)
        {
            if (col is BoxCollider || col is SphereCollider || col is CapsuleCollider ||
                (col is MeshCollider meshCol && meshCol.convex))
            {
                return col.ClosestPoint(point);
            }

            return col.ClosestPointOnBounds(point);
        }

        private void ResolveOpenWorldBloodOathClearing(
            Vector3 testerPos,
            float fallbackFloorY,
            float fallbackYawDeg,
            out Vector3 resolvedPos,
            out Quaternion resolvedRot)
        {
            int obstacleMask = LayerMask.GetMask("piece", "Default", "static_solid", "Default_small");
            if (obstacleMask == 0)
            {
                obstacleMask = Physics.DefaultRaycastLayers;
            }

            int terrainLayer = LayerMask.NameToLayer("terrain");
            if (terrainLayer >= 0)
            {
                obstacleMask &= ~(1 << terrainLayer);
            }

            const float maxMeasuredClearance = 8.5f;
            const float slopeSampleRadius = 1.85f;
            const float minDryY = TttGroundedSiteLocator.DefaultWaterLevelY + 0.45f;

            (float OffsetX, float OffsetZ)[] scanOffsets = BuildOpenWorldShrineScanOffsets();
            var candidates = new List<OpenWorldShrineClearingCandidate>(scanOffsets.Length);

            for (int i = 0; i < scanOffsets.Length; i++)
            {
                float ox = scanOffsets[i].OffsetX;
                float oz = scanOffsets[i].OffsetZ;
                float cx = testerPos.x + ox;
                float cz = testerPos.z + oz;
                float cy = TttGroundedSiteLocator.SampleLiveGroundHeight(cx, cz, fallbackFloorY);
                bool isAboveWater = cy >= minDryY;

                float hPosX = TttGroundedSiteLocator.SampleLiveGroundHeight(cx + slopeSampleRadius, cz, cy);
                float hNegX = TttGroundedSiteLocator.SampleLiveGroundHeight(cx - slopeSampleRadius, cz, cy);
                float hPosZ = TttGroundedSiteLocator.SampleLiveGroundHeight(cx, cz + slopeSampleRadius, cy);
                float hNegZ = TttGroundedSiteLocator.SampleLiveGroundHeight(cx, cz - slopeSampleRadius, cy);
                float slopeDelta = Mathf.Max(
                    Mathf.Max(Mathf.Abs(hPosX - cy), Mathf.Abs(hNegX - cy)),
                    Mathf.Max(Mathf.Abs(hPosZ - cy), Mathf.Abs(hNegZ - cy)));

                float horizontalClearance = maxMeasuredClearance;

                // Reject spots directly beneath a roof overhang, porch beam, or canopy.
                RaycastHit[] roofHits = Physics.RaycastAll(
                    new Vector3(cx, cy + 0.55f, cz),
                    Vector3.up,
                    7.5f,
                    obstacleMask,
                    QueryTriggerInteraction.Ignore);
                if (roofHits != null)
                {
                    for (int h = 0; h < roofHits.Length; h++)
                    {
                        if (IsShrineClearingObstacleCollider(roofHits[h].collider, cy, terrainLayer))
                        {
                            horizontalClearance = 0f;
                            break;
                        }
                    }
                }

                if (horizontalClearance > 0f)
                {
                    Collider[] hits = Physics.OverlapCapsule(
                        new Vector3(cx, cy + 1.15f, cz),
                        new Vector3(cx, cy + 3.65f, cz),
                        maxMeasuredClearance,
                        obstacleMask,
                        QueryTriggerInteraction.Ignore);

                    if (hits != null)
                    {
                        for (int h = 0; h < hits.Length; h++)
                        {
                            Collider? col = hits[h];
                            if (!IsShrineClearingObstacleCollider(col, cy, terrainLayer))
                            {
                                continue;
                            }

                            Bounds b = col!.bounds;
                            float lowY = Mathf.Clamp(cy + 1.45f, b.min.y, b.max.y);
                            float highY = Mathf.Clamp(cy + 2.85f, b.min.y, b.max.y);

                            Vector3 cpLow = SafeClosestPointOnCollider(col, new Vector3(cx, lowY, cz));
                            float dLow = Mathf.Sqrt((cpLow.x - cx) * (cpLow.x - cx) + (cpLow.z - cz) * (cpLow.z - cz));

                            Vector3 cpHigh = SafeClosestPointOnCollider(col, new Vector3(cx, highY, cz));
                            float dHigh = Mathf.Sqrt((cpHigh.x - cx) * (cpHigh.x - cx) + (cpHigh.z - cz) * (cpHigh.z - cz));

                            float d = Mathf.Min(dLow, dHigh);
                            if (d < horizontalClearance)
                            {
                                horizontalClearance = d;
                            }
                        }
                    }
                }

                float distFromAnchor = Mathf.Sqrt(ox * ox + oz * oz);
                candidates.Add(new OpenWorldShrineClearingCandidate(
                    cx,
                    cy,
                    cz,
                    horizontalClearance,
                    slopeDelta,
                    distFromAnchor,
                    isAboveWater));
            }

            int bestIndex = SelectBestOpenWorldShrineCandidateCore(candidates);
            OpenWorldShrineClearingCandidate chosen = bestIndex >= 0
                ? candidates[bestIndex]
                : new OpenWorldShrineClearingCandidate(
                    testerPos.x,
                    TttGroundedSiteLocator.SampleLiveGroundHeight(testerPos.x, testerPos.z, fallbackFloorY),
                    testerPos.z,
                    0f,
                    0f,
                    0f,
                    true);

            resolvedPos = new Vector3(chosen.X, chosen.Y, chosen.Z);

            // Orient the monolith's +Z crimson rune face toward the widest open sightline in the clearing.
            const int sightlineDirections = 16;
            const float sightlineMaxDist = 14.0f;
            var rayClearances = new float[sightlineDirections];
            Vector3 rayOrigin = new Vector3(resolvedPos.x, resolvedPos.y + 1.45f, resolvedPos.z);

            for (int d = 0; d < sightlineDirections; d++)
            {
                float yawDeg = d * (360f / sightlineDirections);
                Vector3 dir = Quaternion.Euler(0f, yawDeg, 0f) * Vector3.forward;
                float nearest = sightlineMaxDist;

                RaycastHit[] hits = Physics.SphereCastAll(
                    rayOrigin,
                    0.45f,
                    dir,
                    sightlineMaxDist,
                    obstacleMask,
                    QueryTriggerInteraction.Ignore);

                if (hits != null)
                {
                    for (int h = 0; h < hits.Length; h++)
                    {
                        if (!IsShrineClearingObstacleCollider(hits[h].collider, resolvedPos.y, terrainLayer))
                        {
                            continue;
                        }

                        if (hits[h].distance < nearest)
                        {
                            nearest = hits[h].distance;
                        }
                    }
                }

                rayClearances[d] = nearest;
            }

            float chosenYawDeg = SelectWidestOpenSightlineYawDegCore(rayClearances, fallbackYawDeg);
            resolvedRot = Quaternion.Euler(0f, chosenYawDeg, 0f);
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

        private GameObject? InstantiateZeroZdoArenaVisual(
            string[] prefabCandidates,
            Vector3 worldPos,
            Quaternion worldRot,
            Transform parent,
            string instanceName)
        {
            if (ZNetScene.instance == null || _arenaDecorationsStagingHolder == null || prefabCandidates == null)
            {
                return null;
            }

            GameObject? chosenPrefab = null;
            for (int i = 0; i < prefabCandidates.Length; i++)
            {
                string candidate = prefabCandidates[i];
                if (string.IsNullOrEmpty(candidate)) continue;
                chosenPrefab = ZNetScene.instance.GetPrefab(candidate);
                if (chosenPrefab != null) break;
            }

            if (chosenPrefab == null)
            {
                return null;
            }

            GameObject? clone;
            bool prevDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = UnityEngine.Object.Instantiate(chosenPrefab, worldPos, worldRot, _arenaDecorationsStagingHolder.transform);
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevDisable;
            }

            if (clone == null)
            {
                return null;
            }

            clone.name = instanceName;
            clone.hideFlags = HideFlags.HideAndDontSave;
            StripZeroZdoDecorationComponents(clone, stripColliders: true, stripVanillaInteractions: true);
            clone.transform.SetParent(parent, worldPositionStays: true);
            clone.SetActive(true);
            return clone;
        }

        public void RefreshZeroZdoArenaDecorations()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (_activeArena == null || ZNetScene.instance == null)
            {
                DestroyZeroZdoArenaDecorations();
                return;
            }

            string key = $"{_activeArena.Name}:{_centerX:F1}:{_elevationY:F1}:{_centerZ:F1}:{_isOpenWorldActive}:{_activeArena.Testers.Count}";
            if (_arenaDecorationsRoot != null && _arenaDecorationsKey == key)
            {
                return;
            }

            DestroyZeroZdoArenaDecorations();

            _arenaDecorationsRoot = new GameObject("ValheimTTT_ZeroZdoArenaDecorations");
            _arenaDecorationsRoot.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(_arenaDecorationsRoot);

            _arenaDecorationsStagingHolder = new GameObject("ValheimTTT_ArenaDecorationsStaging");
            _arenaDecorationsStagingHolder.SetActive(false);
            _arenaDecorationsStagingHolder.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(_arenaDecorationsStagingHolder);

            SpawnTesterBloodOathMonoliths(_activeArena);
            SpawnFjordKeepCourtyardDecorations(_activeArena);

            if (_elevationY < SkyArenaMinY && !TttGroundedSiteLocator.IsOceanFjordArena(_activeArena.Name))
            {
                SpawnGroundedSabotageFixtures(_activeArena);
            }

            _arenaDecorationsKey = key;
        }

        private float ResolveShrineVisualGroundY(Vector3 candidatePos, float fallbackFloorY)
        {
            if (_isOpenWorldActive)
            {
                return TttGroundedSiteLocator.SampleLiveGroundHeight(candidatePos.x, candidatePos.z, fallbackFloorY);
            }

            RaycastHit[] hits = Physics.RaycastAll(
                new Vector3(candidatePos.x, fallbackFloorY + 2.2f, candidatePos.z),
                Vector3.down,
                4.5f,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            if (hits != null && hits.Length > 0)
            {
                float bestY = float.MinValue;
                bool found = false;
                for (int i = 0; i < hits.Length; i++)
                {
                    Collider? col = hits[i].collider;
                    if (col == null || col.GetComponentInParent<Player>() != null)
                    {
                        continue;
                    }

                    float hy = hits[i].point.y;
                    if (hy >= fallbackFloorY - 0.65f && hy <= fallbackFloorY + 0.95f && hy > bestY)
                    {
                        bestY = hy;
                        found = true;
                    }
                }

                if (found)
                {
                    return bestY;
                }
            }

            if (_elevationY < SkyArenaMinY)
            {
                return TttGroundedSiteLocator.SampleLiveGroundHeight(candidatePos.x, candidatePos.z, fallbackFloorY);
            }

            return fallbackFloorY + 0.35f;
        }

        private void ClearOpenWorldShrineVegetation(Vector3 shrinePos, float radiusMeters)
        {
            if (GUIManager.IsHeadless() || radiusMeters <= 0.1f)
            {
                return;
            }

            try
            {
                if (ClutterSystem.instance != null)
                {
                    ClutterSystem.instance.ResetGrass(shrinePos, radiusMeters);
                }
            }
            catch
            {
                // Ignore ClutterSystem reset failures during scene transitions or headless tests.
            }

            // Suppress small overlapping meadow bushes, saplings, and pickable shrubs within the clearing radius
            // (reversibly via _suppressedWorldVisuals so everything restores on session end).
            float radiusSq = radiusMeters * radiusMeters;

            bool IsInsideClearing(Vector3 p)
            {
                float dx = p.x - shrinePos.x;
                float dz = p.z - shrinePos.z;
                return (dx * dx + dz * dz) <= radiusSq;
            }

            void TryHideVeg(GameObject? go)
            {
                if (go == null || !go.activeSelf) return;
                if ((go.hideFlags & HideFlags.HideAndDontSave) != 0) return;
                if (go.name.StartsWith("ValheimTTT_", StringComparison.Ordinal) ||
                    go.name.StartsWith("TTT_", StringComparison.Ordinal))
                {
                    return;
                }
                if (go.GetComponentInParent<Player>() != null ||
                    go.GetComponentInParent<Piece>() != null ||
                    go.GetComponentInParent<WearNTear>() != null ||
                    go.GetComponentInParent<Heightmap>() != null)
                {
                    return;
                }

                if (IsInsideClearing(go.transform.position))
                {
                    go.SetActive(false);
                    if (_suppressedVisualInstanceIds.Add(go.GetInstanceID()))
                    {
                        _suppressedWorldVisuals.Add(go);
                    }
                }
            }

            float queryRadius = radiusMeters + 1.5f;
            float preCheckRadiusSq = queryRadius * queryRadius;
            Collider[] overlaps = Physics.OverlapSphere(
                shrinePos,
                queryRadius,
                ~0,
                QueryTriggerInteraction.Collide);

            if (overlaps == null || overlaps.Length == 0)
            {
                return;
            }

            var checkedRootIds = new HashSet<int>();
            var checkedColliderObjectIds = new HashSet<int>();

            for (int i = 0; i < overlaps.Length; i++)
            {
                Collider? col = overlaps[i];
                if (col == null) continue;

                GameObject colGo = col.gameObject;
                if (!colGo.activeInHierarchy) continue;

                if (!checkedColliderObjectIds.Add(colGo.GetInstanceID())) continue;

                // Fast raw XZ clearing check BEFORE any GetComponentInParent calls.
                Vector3 p = col.transform.position;
                float dx = p.x - shrinePos.x;
                float dz = p.z - shrinePos.z;
                if ((dx * dx + dz * dz) > preCheckRadiusSq)
                {
                    continue;
                }

                Transform rootTransform = col.transform.root;
                GameObject rootGo = rootTransform != null ? rootTransform.gameObject : colGo;
                int rootId = rootGo.GetInstanceID();
                if (checkedRootIds.Contains(rootId))
                {
                    continue;
                }

                if ((rootGo.hideFlags & HideFlags.HideAndDontSave) != 0 ||
                    rootGo.name.StartsWith("ValheimTTT_", StringComparison.Ordinal) ||
                    rootGo.name.StartsWith("TTT_", StringComparison.Ordinal))
                {
                    checkedRootIds.Add(rootId);
                    continue;
                }

                if (col.GetComponentInParent<Heightmap>() != null ||
                    col.GetComponentInParent<Player>() != null)
                {
                    if (rootGo.GetComponent<Heightmap>() != null || rootGo.GetComponent<Player>() != null)
                    {
                        checkedRootIds.Add(rootId);
                    }
                    continue;
                }

                if (col.GetComponentInParent<Piece>() != null ||
                    col.GetComponentInParent<WearNTear>() != null)
                {
                    if (rootGo.GetComponent<Piece>() != null || rootGo.GetComponent<WearNTear>() != null)
                    {
                        checkedRootIds.Add(rootId);
                    }
                    continue;
                }

                Pickable? pickable = col.GetComponentInParent<Pickable>();
                if (pickable != null)
                {
                    TryHideVeg(pickable.gameObject);
                    continue;
                }

                GameObject? target = ResolveNamedFoliageTarget(col.transform);
                if (target != null)
                {
                    TryHideVeg(target);
                }
            }
        }

        private void SpawnTesterBloodOathMonoliths(ArenaDefinition arena)
        {
            if (_arenaDecorationsRoot == null || arena.Testers.Count == 0)
            {
                return;
            }

            string[] monolithPrefabs = { "guard_stone", "RuneStone" };
            string[] warmTorchPrefabs = { "piece_groundtorch_wood", "piece_groundtorch", "piece_groundtorch_red", "piece_groundtorch_blue" };

            Color crimsonAmberGlow = new Color(1.0f, 66f / 255f, 34f / 255f); // #FF4222
            Color warmFlameAmber = new Color(1.0f, 140f / 255f, 50f / 255f);  // #FF8C32
            Color monolithSparkA = new Color(1.0f, 0.28f, 0.12f, 0.90f);
            Color monolithSparkB = new Color(1.0f, 0.58f, 0.16f, 0.74f);
            Color torchFlameA = new Color(1.0f, 0.78f, 0.28f, 0.92f);
            Color torchFlameB = new Color(1.0f, 0.42f, 0.10f, 0.76f);
            Color azureDivinationGlow = new Color(0.26f, 0.84f, 1.0f);

            for (int i = 0; i < arena.Testers.Count; i++)
            {
                TesterEntityDef tester = arena.Testers[i];
                string testerId = string.IsNullOrWhiteSpace(tester.Id) ? $"tester_{i + 1}" : tester.Id.Trim();

                Vector3 testerPos = new Vector3(_centerX + tester.X, _elevationY + tester.Y, _centerZ + tester.Z);
                Quaternion testerRot = Quaternion.Euler(0f, tester.Yaw, 0f);
                Vector3 forward = testerRot * Vector3.forward;
                Vector3 right = testerRot * Vector3.right;

                float fallbackFloorY = _isOpenWorldActive
                    ? (_elevationY + tester.Y - 0.5f)
                    : (_elevationY + tester.Y - 1.0f);

                Vector3 monolithPos;
                Quaternion monolithRot;
                if (_isOpenWorldActive)
                {
                    float fallbackYawDeg = Quaternion.LookRotation(-forward, Vector3.up).eulerAngles.y;
                    ResolveOpenWorldBloodOathClearing(
                        testerPos,
                        fallbackFloorY,
                        fallbackYawDeg,
                        out monolithPos,
                        out monolithRot);
                }
                else
                {
                    // Blueprint arenas have yaw pointing toward tester_gate so the runestone anchors cleanly against the back altar wall.
                    monolithPos = testerPos - forward * 1.65f;
                    monolithPos.y = ResolveShrineVisualGroundY(monolithPos, fallbackFloorY);
                    monolithRot = Quaternion.LookRotation(forward, Vector3.up);
                }

                Vector3 monolithForward = monolithRot * Vector3.forward;
                Vector3 monolithRight = monolithRot * Vector3.right;

                if (!PrimaryBloodOathShrinePos.HasValue)
                {
                    PrimaryBloodOathShrinePos = monolithPos;
                    PrimaryBloodOathShrineRot = monolithRot;
                }

                if (_isOpenWorldActive)
                {
                    ClearOpenWorldShrineVegetation(monolithPos, OpenWorldShrineVegetationClearRadiusMeters);
                }

                bool monolithUsedCustomModel = false;
                GameObject? monolithGo = TttCustomModelBuilder.CreateBloodOathStoneInstance(
                    $"ValheimTTT_BloodOathMonolith_{testerId}",
                    monolithPos,
                    monolithRot,
                    _arenaDecorationsRoot.transform);
                if (monolithGo != null)
                {
                    monolithUsedCustomModel = true;
                }
                else
                {
                    monolithGo = InstantiateZeroZdoArenaVisual(
                        monolithPrefabs,
                        monolithPos,
                        monolithRot,
                        _arenaDecorationsRoot.transform,
                        $"ValheimTTT_BloodOathMonolith_{testerId}");
                }

                if (monolithGo == null)
                {
                    monolithGo = new GameObject($"ValheimTTT_BloodOathMonolith_{testerId}");
                    monolithGo.hideFlags = HideFlags.HideAndDontSave;
                    monolithGo.transform.SetParent(_arenaDecorationsRoot.transform, worldPositionStays: false);
                    monolithGo.transform.position = monolithPos;
                    monolithGo.transform.rotation = monolithRot;
                }

                if (monolithUsedCustomModel)
                {
                    Light? builtInLight = monolithGo.GetComponentInChildren<Light>();
                    if (builtInLight != null)
                    {
                        _testerMonolithLights.Add(new TesterMonolithLightEntry(
                            testerId,
                            builtInLight,
                            crimsonAmberGlow,
                            builtInLight.intensity,
                            null));
                    }
                }
                else
                {
                    // Fallback embers + point light when vanilla donor monolith is used.
                    GameObject bowlEmbersGo = new GameObject("MonolithBowlEmbers");
                    bowlEmbersGo.hideFlags = HideFlags.HideAndDontSave;
                    bowlEmbersGo.transform.SetParent(monolithGo.transform, worldPositionStays: false);
                    bowlEmbersGo.transform.localPosition = new Vector3(0f, 0.78f, 0.45f);
                    AddMonolithEmberSparks(bowlEmbersGo, monolithSparkA, monolithSparkB);

                    GameObject monolithLightGo = new GameObject("MonolithRuneGlow");
                    monolithLightGo.hideFlags = HideFlags.HideAndDontSave;
                    monolithLightGo.transform.SetParent(monolithGo.transform, worldPositionStays: false);
                    monolithLightGo.transform.localPosition = new Vector3(0f, 1.35f, 0.55f);
                    Light monolithLight = monolithLightGo.AddComponent<Light>();
                    monolithLight.type = LightType.Point;
                    monolithLight.color = crimsonAmberGlow;
                    monolithLight.range = 7.0f;
                    monolithLight.intensity = 2.1f;
                    TttShrineLightFlicker monolithFlicker = monolithLightGo.AddComponent<TttShrineLightFlicker>();
                    monolithFlicker.TargetLight = monolithLight;
                    monolithFlicker.BaseIntensity = 2.1f;
                    monolithFlicker.Amplitude = 0.16f;
                    monolithFlicker.Speed = 3.0f;
                    monolithFlicker.PhaseOffset = i * 1.37f;
                    _testerMonolithLights.Add(new TesterMonolithLightEntry(testerId, monolithLight, crimsonAmberGlow, 2.1f, monolithFlicker));
                }
                _arenaDecorationObjects.Add(monolithGo);

                Vector3 leftPos = monolithPos - monolithRight * 1.65f + monolithForward * 0.10f;
                leftPos.y = ResolveShrineVisualGroundY(leftPos, fallbackFloorY);
                bool leftUsedCustomBrazier = false;
                GameObject? leftTorch = TttCustomModelBuilder.CreateIronTorchBrazierInstance(
                    $"ValheimTTT_MonolithIronBrazierL_{testerId}",
                    leftPos,
                    monolithRot,
                    _arenaDecorationsRoot.transform);
                if (leftTorch != null)
                {
                    leftUsedCustomBrazier = true;
                }
                else
                {
                    leftTorch = InstantiateZeroZdoArenaVisual(
                        warmTorchPrefabs,
                        leftPos,
                        monolithRot,
                        _arenaDecorationsRoot.transform,
                        $"ValheimTTT_MonolithRuneTorchL_{testerId}");
                }
                if (leftTorch == null)
                {
                    leftTorch = new GameObject($"ValheimTTT_MonolithRuneTorchL_{testerId}");
                    leftTorch.hideFlags = HideFlags.HideAndDontSave;
                    leftTorch.transform.SetParent(_arenaDecorationsRoot.transform, worldPositionStays: false);
                    leftTorch.transform.position = leftPos;
                }

                if (leftUsedCustomBrazier)
                {
                    Light? builtInLeft = leftTorch.GetComponentInChildren<Light>();
                    if (builtInLeft != null)
                    {
                        _testerMonolithLights.Add(new TesterMonolithLightEntry(
                            testerId,
                            builtInLeft,
                            warmFlameAmber,
                            builtInLeft.intensity,
                            null));
                    }
                }
                else
                {
                    GameObject leftLightGo = new GameObject("RuneTorchLightL");
                    leftLightGo.hideFlags = HideFlags.HideAndDontSave;
                    leftLightGo.transform.SetParent(leftTorch.transform, worldPositionStays: false);
                    leftLightGo.transform.localPosition = new Vector3(0f, 1.35f, 0f);
                    AddTorchFlameParticles(leftLightGo, torchFlameA, torchFlameB);
                    Light leftLight = leftLightGo.AddComponent<Light>();
                    leftLight.type = LightType.Point;
                    leftLight.color = warmFlameAmber;
                    leftLight.range = 10.0f;
                    leftLight.intensity = 3.2f;
                    TttShrineLightFlicker leftFlicker = leftLightGo.AddComponent<TttShrineLightFlicker>();
                    leftFlicker.TargetLight = leftLight;
                    leftFlicker.BaseIntensity = 3.2f;
                    leftFlicker.Amplitude = 0.28f;
                    leftFlicker.Speed = 6.2f;
                    leftFlicker.PhaseOffset = i * 2.11f + 0.5f;
                    _testerMonolithLights.Add(new TesterMonolithLightEntry(testerId, leftLight, warmFlameAmber, 3.2f, leftFlicker));
                }
                _arenaDecorationObjects.Add(leftTorch);

                Vector3 rightPos = monolithPos + monolithRight * 1.65f + monolithForward * 0.10f;
                rightPos.y = ResolveShrineVisualGroundY(rightPos, fallbackFloorY);
                bool rightUsedCustomBrazier = false;
                GameObject? rightTorch = TttCustomModelBuilder.CreateIronTorchBrazierInstance(
                    $"ValheimTTT_MonolithIronBrazierR_{testerId}",
                    rightPos,
                    monolithRot,
                    _arenaDecorationsRoot.transform);
                if (rightTorch != null)
                {
                    rightUsedCustomBrazier = true;
                }
                else
                {
                    rightTorch = InstantiateZeroZdoArenaVisual(
                        warmTorchPrefabs,
                        rightPos,
                        monolithRot,
                        _arenaDecorationsRoot.transform,
                        $"ValheimTTT_MonolithRuneTorchR_{testerId}");
                }
                if (rightTorch == null)
                {
                    rightTorch = new GameObject($"ValheimTTT_MonolithRuneTorchR_{testerId}");
                    rightTorch.hideFlags = HideFlags.HideAndDontSave;
                    rightTorch.transform.SetParent(_arenaDecorationsRoot.transform, worldPositionStays: false);
                    rightTorch.transform.position = rightPos;
                }

                if (rightUsedCustomBrazier)
                {
                    Light? builtInRight = rightTorch.GetComponentInChildren<Light>();
                    if (builtInRight != null)
                    {
                        _testerMonolithLights.Add(new TesterMonolithLightEntry(
                            testerId,
                            builtInRight,
                            warmFlameAmber,
                            builtInRight.intensity,
                            null));
                    }
                }
                else
                {
                    GameObject rightLightGo = new GameObject("RuneTorchLightR");
                    rightLightGo.hideFlags = HideFlags.HideAndDontSave;
                    rightLightGo.transform.SetParent(rightTorch.transform, worldPositionStays: false);
                    rightLightGo.transform.localPosition = new Vector3(0f, 1.35f, 0f);
                    AddTorchFlameParticles(rightLightGo, torchFlameA, torchFlameB);
                    Light rightLight = rightLightGo.AddComponent<Light>();
                    rightLight.type = LightType.Point;
                    rightLight.color = warmFlameAmber;
                    rightLight.range = 10.0f;
                    rightLight.intensity = 3.2f;
                    TttShrineLightFlicker rightFlicker = rightLightGo.AddComponent<TttShrineLightFlicker>();
                    rightFlicker.TargetLight = rightLight;
                    rightFlicker.BaseIntensity = 3.2f;
                    rightFlicker.Amplitude = 0.28f;
                    rightFlicker.Speed = 5.8f;
                    rightFlicker.PhaseOffset = i * 2.11f + 2.7f;
                    _testerMonolithLights.Add(new TesterMonolithLightEntry(testerId, rightLight, warmFlameAmber, 3.2f, rightFlicker));
                }
                _arenaDecorationObjects.Add(rightTorch);

                // Mount custom 3D Detective Brass Astrolabe strictly for interior Detective Stations / blueprint arenas
                // (never cluttering the dirt grass foreground of the outdoor OpenWorld Blood-Oath Shrine).
                if (ShouldSpawnDetectiveAstrolabeAtTesterCore(_isOpenWorldActive))
                {
                    Vector3 astrolabePos = testerPos + right * 1.45f + forward * 0.55f;
                    astrolabePos.y = ResolveShrineVisualGroundY(astrolabePos, fallbackFloorY);
                    GameObject? astrolabeGo = TttCustomModelBuilder.CreateDetectiveAstrolabeInstance(
                        $"ValheimTTT_DetectiveAstrolabe_{testerId}",
                        astrolabePos,
                        monolithRot,
                        _arenaDecorationsRoot.transform);
                    if (astrolabeGo != null)
                    {
                        GameObject astrolabeLightGo = new GameObject("DetectiveAstrolabeGlow");
                        astrolabeLightGo.hideFlags = HideFlags.HideAndDontSave;
                        astrolabeLightGo.transform.SetParent(astrolabeGo.transform, worldPositionStays: false);
                        astrolabeLightGo.transform.localPosition = new Vector3(0f, 0.88f, 0f);
                        Light astrolabeLight = astrolabeLightGo.AddComponent<Light>();
                        astrolabeLight.type = LightType.Point;
                        astrolabeLight.color = azureDivinationGlow;
                        astrolabeLight.range = 4.5f;
                        astrolabeLight.intensity = 1.35f;
                        TttShrineLightFlicker astrolabeFlicker = astrolabeLightGo.AddComponent<TttShrineLightFlicker>();
                        astrolabeFlicker.TargetLight = astrolabeLight;
                        astrolabeFlicker.BaseIntensity = 1.35f;
                        astrolabeFlicker.Amplitude = 0.14f;
                        astrolabeFlicker.Speed = 2.6f;
                        astrolabeFlicker.PhaseOffset = i * 1.73f + 0.9f;
                        _arenaDecorationObjects.Add(astrolabeGo);
                    }
                }
            }
        }

        private static readonly (float RelX, float RelZ, string Tag)[] FjordKeepCourtyardTorchOffsets =
        {
            // 4 primary courtyard corners (±4.8m, ±4.8m from Great Mead Hall stone courtyard origin at (0, -29))
            (-4.8f, -33.8f, "CornerSW"),
            ( 4.8f, -33.8f, "CornerSE"),
            (-4.8f, -24.2f, "CornerNW"),
            ( 4.8f, -24.2f, "CornerNE"),
            // Symmetrical west & east fortress alcove flanks for warm wall-wash & hero depth framing
            (-9.2f, -33.2f, "AlcoveWSW"),
            (-9.2f, -25.4f, "AlcoveWNW"),
            ( 9.2f, -33.2f, "AlcoveESE"),
            ( 9.2f, -25.4f, "AlcoveENE")
        };

        private float ResolveFjordKeepCourtyardFloorY(float worldX, float worldZ)
        {
            RaycastHit[] hits = Physics.RaycastAll(
                new Vector3(worldX, _elevationY + 2.2f, worldZ),
                Vector3.down,
                3.0f,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            if (hits != null && hits.Length > 0)
            {
                float bestY = float.MinValue;
                bool found = false;
                for (int i = 0; i < hits.Length; i++)
                {
                    Collider? col = hits[i].collider;
                    if (col == null || col.GetComponentInParent<Player>() != null)
                    {
                        continue;
                    }

                    if (_arenaDecorationsRoot != null && col.transform.IsChildOf(_arenaDecorationsRoot.transform))
                    {
                        continue;
                    }

                    float hy = hits[i].point.y;
                    if (hy >= _elevationY - 0.15f && hy <= _elevationY + 0.95f && hy > bestY)
                    {
                        bestY = hy;
                        found = true;
                    }
                }

                if (found)
                {
                    return bestY;
                }
            }

            return _elevationY;
        }

        private void SpawnFjordKeepCourtyardDecorations(ArenaDefinition arena)
        {
            if (GUIManager.IsHeadless() ||
                _arenaDecorationsRoot == null ||
                arena == null ||
                _isOpenWorldActive ||
                !string.Equals(arena.Name, "FjordKeep", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            Physics.SyncTransforms();

            string[] warmTorchPrefabs = { "piece_groundtorch_wood", "piece_groundtorch", "piece_groundtorch_red" };
            Color warmFlameAmber = new Color(1.0f, 140f / 255f, 50f / 255f);
            Color torchFlameA = new Color(1.0f, 0.78f, 0.28f, 0.92f);
            Color torchFlameB = new Color(1.0f, 0.42f, 0.10f, 0.76f);
            Color azureDivinationGlow = new Color(0.26f, 0.84f, 1.0f);

            // Mount zero-ZDO custom wrought-iron roaring fire-braziers flanking the FjordKeep stone courtyard
            // (primary ±4.8m, ±4.8m corners + symmetrical west/east keep wall flanks).
            for (int i = 0; i < FjordKeepCourtyardTorchOffsets.Length; i++)
            {
                var slot = FjordKeepCourtyardTorchOffsets[i];
                float wx = _centerX + slot.RelX;
                float wz = _centerZ + slot.RelZ;
                float wy = ResolveFjordKeepCourtyardFloorY(wx, wz);
                Vector3 torchPos = new Vector3(wx, wy, wz);
                Vector3 toHallCenter = new Vector3((_centerX - wx), 0f, (_centerZ - 29.0f - wz));
                Quaternion torchRot = toHallCenter.sqrMagnitude > 0.01f
                    ? Quaternion.LookRotation(toHallCenter.normalized, Vector3.up)
                    : Quaternion.identity;

                GameObject? brazierGo = TttCustomModelBuilder.CreateIronTorchBrazierInstance(
                    $"ValheimTTT_FjordKeep_IronBrazier_{slot.Tag}",
                    torchPos,
                    torchRot,
                    _arenaDecorationsRoot.transform);

                if (brazierGo == null)
                {
                    brazierGo = InstantiateZeroZdoArenaVisual(
                        warmTorchPrefabs,
                        torchPos,
                        torchRot,
                        _arenaDecorationsRoot.transform,
                        $"ValheimTTT_FjordKeep_CourtyardTorch_{slot.Tag}");

                    if (brazierGo != null)
                    {
                        GameObject lightGo = new GameObject($"FjordKeepTorchLight_{slot.Tag}")
                        {
                            hideFlags = HideFlags.HideAndDontSave
                        };
                        lightGo.transform.SetParent(brazierGo.transform, worldPositionStays: false);
                        lightGo.transform.localPosition = new Vector3(0f, 1.55f, 0f);
                        AddTorchFlameParticles(lightGo, torchFlameA, torchFlameB);

                        Light light = lightGo.AddComponent<Light>();
                        light.type = LightType.Point;
                        light.color = warmFlameAmber;
                        light.range = 7.5f;
                        light.intensity = 2.1f;
                        light.shadows = LightShadows.None;

                        TttShrineLightFlicker flicker = lightGo.AddComponent<TttShrineLightFlicker>();
                        flicker.TargetLight = light;
                        flicker.BaseIntensity = 2.1f;
                        flicker.Amplitude = 0.22f;
                        flicker.Speed = 6.4f;
                        flicker.PhaseOffset = i * 1.13f;
                    }
                }

                if (brazierGo != null)
                {
                    _arenaDecorationObjects.Add(brazierGo);
                }
            }

            // Mount 1 custom 3D Detective Brass Astrolabe focal centerpiece atop a raised stone pedestal
            // along the keep hall's central Z=-28 axis (cleanly framed in the west gallery without obstructing doors/stairs/spawns).
            float pedX = _centerX - 8.2f;
            float pedZ = _centerZ - 28.0f;
            float pedFloorY = ResolveFjordKeepCourtyardFloorY(pedX, pedZ);
            Vector3 pedestalPos = new Vector3(pedX, pedFloorY, pedZ);
            float pedestalTopY = pedFloorY + 0.86f;

            GameObject? pedestalGo = InstantiateZeroZdoArenaVisual(
                new[] { "stone_wall_1x1", "stone_pillar", "stone_wall_2x1" },
                pedestalPos,
                Quaternion.identity,
                _arenaDecorationsRoot.transform,
                "ValheimTTT_FjordKeep_AstrolabePedestal");

            if (pedestalGo != null)
            {
                pedestalGo.transform.localScale = new Vector3(1.10f, 0.86f, 1.10f);
                Renderer[] pedRenderers = pedestalGo.GetComponentsInChildren<Renderer>(false);
                bool hasBounds = false;
                float measuredMaxY = float.MinValue;
                for (int r = 0; r < pedRenderers.Length; r++)
                {
                    if (pedRenderers[r] != null)
                    {
                        float bMaxY = pedRenderers[r].bounds.max.y;
                        if (bMaxY > measuredMaxY)
                        {
                            measuredMaxY = bMaxY;
                            hasBounds = true;
                        }
                    }
                }

                if (hasBounds && measuredMaxY >= pedFloorY + 0.45f && measuredMaxY <= pedFloorY + 1.40f)
                {
                    pedestalTopY = measuredMaxY;
                }

                _arenaDecorationObjects.Add(pedestalGo);
            }

            Vector3 astrolabePos = new Vector3(pedX, pedestalTopY + 0.13f, pedZ);
            Quaternion astrolabeRot = Quaternion.Euler(0f, 90f, 0f);
            GameObject? courtyardAstrolabe = TttCustomModelBuilder.CreateDetectiveAstrolabeInstance(
                "ValheimTTT_FjordKeep_DetectiveAstrolabe",
                astrolabePos,
                astrolabeRot,
                _arenaDecorationsRoot.transform);

            if (courtyardAstrolabe != null)
            {
                courtyardAstrolabe.transform.localScale = new Vector3(1.16f, 1.16f, 1.16f);

                GameObject astrolabeLightGo = new GameObject("FjordKeepAstrolabeGlow")
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                astrolabeLightGo.transform.SetParent(courtyardAstrolabe.transform, worldPositionStays: false);
                astrolabeLightGo.transform.localPosition = new Vector3(0f, 0.88f, 0f);

                Light astrolabeLight = astrolabeLightGo.AddComponent<Light>();
                astrolabeLight.type = LightType.Point;
                astrolabeLight.color = azureDivinationGlow;
                astrolabeLight.range = 5.5f;
                astrolabeLight.intensity = 1.65f;
                astrolabeLight.shadows = LightShadows.None;

                TttShrineLightFlicker astrolabeFlicker = astrolabeLightGo.AddComponent<TttShrineLightFlicker>();
                astrolabeFlicker.TargetLight = astrolabeLight;
                astrolabeFlicker.BaseIntensity = 1.65f;
                astrolabeFlicker.Amplitude = 0.14f;
                astrolabeFlicker.Speed = 2.6f;
                astrolabeFlicker.PhaseOffset = 0.9f;

                _arenaDecorationObjects.Add(courtyardAstrolabe);
            }
        }

        private void HandleClientTesterResult(string testerId, bool isTraitor)
        {
            if (_testerMonolithLights.Count == 0)
            {
                return;
            }

            // #FF2B22 crimson on Traitor verdict, #3399FF sapphire on Innocent verdict
            Color verdictColor = isTraitor
                ? new Color(1.0f, 0.169f, 0.133f)
                : new Color(0.20f, 0.60f, 1.0f);

            bool matchedSpecific = false;
            if (!string.IsNullOrWhiteSpace(testerId))
            {
                for (int i = _testerMonolithLights.Count - 1; i >= 0; i--)
                {
                    TesterMonolithLightEntry entry = _testerMonolithLights[i];
                    if (entry.Light == null)
                    {
                        _testerMonolithLights.RemoveAt(i);
                        continue;
                    }

                    if (string.Equals(entry.TesterId, testerId, StringComparison.OrdinalIgnoreCase))
                    {
                        entry.Light.color = verdictColor;
                        entry.Light.intensity = 3.4f;
                        entry.Light.range = 9.5f;
                        if (entry.Flicker != null)
                        {
                            entry.Flicker.BaseIntensity = 3.4f;
                        }
                        TttCustomModelBuilder.SetLightFlickerBaseIntensity(entry.Light, 3.4f);
                        matchedSpecific = true;
                    }
                }
            }

            if (!matchedSpecific)
            {
                for (int i = _testerMonolithLights.Count - 1; i >= 0; i--)
                {
                    TesterMonolithLightEntry entry = _testerMonolithLights[i];
                    if (entry.Light == null)
                    {
                        _testerMonolithLights.RemoveAt(i);
                        continue;
                    }

                    entry.Light.color = verdictColor;
                    entry.Light.intensity = 3.4f;
                    entry.Light.range = 9.5f;
                    if (entry.Flicker != null)
                    {
                        entry.Flicker.BaseIntensity = 3.4f;
                    }
                    TttCustomModelBuilder.SetLightFlickerBaseIntensity(entry.Light, 3.4f);
                }
            }
        }

        private void ResetTesterMonolithLights()
        {
            for (int i = _testerMonolithLights.Count - 1; i >= 0; i--)
            {
                TesterMonolithLightEntry entry = _testerMonolithLights[i];
                if (entry.Light == null)
                {
                    _testerMonolithLights.RemoveAt(i);
                    continue;
                }

                entry.Light.color = entry.IdleColor;
                entry.Light.intensity = entry.IdleIntensity;
                entry.Light.range = entry.IdleIntensity >= 3.0f ? 10.0f : 7.0f;
                if (entry.Flicker != null)
                {
                    entry.Flicker.BaseIntensity = entry.IdleIntensity;
                }
                TttCustomModelBuilder.SetLightFlickerBaseIntensity(entry.Light, entry.IdleIntensity);
            }
        }

        private void SpawnGroundedSabotageFixtures(ArenaDefinition arena)
        {
            if (_arenaDecorationsRoot == null)
            {
                return;
            }

            Vector3 winchPos = ChooseDryFixtureSpot(arena, BrazierWinchCandidateOffsets, avoidPos: null);
            Quaternion winchRot = Quaternion.Euler(
                0f,
                TttSabotageFixture.ComputeFixtureInwardYawDegrees(winchPos.x - _centerX, winchPos.z - _centerZ, 0f, 0f),
                0f);
            GameObject winchRoot = new GameObject("ValheimTTT_Sabotage_BrazierWinch");
            winchRoot.hideFlags = HideFlags.HideAndDontSave;
            winchRoot.transform.SetParent(_arenaDecorationsRoot.transform, worldPositionStays: false);
            winchRoot.transform.position = winchPos;
            winchRoot.transform.rotation = winchRot;

            InstantiateZeroZdoArenaVisual(
                new[] { "piece_walltorch", "piece_groundtorch_wood", "piece_dvergr_pole" },
                winchPos + (winchRot * new Vector3(0f, 0.90f, -0.35f)),
                winchRot,
                winchRoot.transform,
                "BrazierWinchSupport");

            GameObject? brazierVisual = InstantiateZeroZdoArenaVisual(
                new[] { "piece_brazierceiling01", "piece_groundtorch", "piece_groundtorch_wood" },
                winchPos + new Vector3(0f, 2.25f, 0f),
                winchRot,
                winchRoot.transform,
                "BrazierWinchHangingBrazier");

            if (brazierVisual == null)
            {
                GameObject emberAnchor = new GameObject("BrazierEmberFallback");
                emberAnchor.hideFlags = HideFlags.HideAndDontSave;
                emberAnchor.transform.SetParent(winchRoot.transform, worldPositionStays: false);
                emberAnchor.transform.localPosition = new Vector3(0f, 1.90f, 0f);
                AddEmberParticles(
                    emberAnchor,
                    new Color(1.0f, 0.56f, 0.16f, 0.92f),
                    new Color(1.0f, 0.28f, 0.06f, 0.72f));
            }

            GameObject winchLightGo = new GameObject("BrazierWinchLight");
            winchLightGo.hideFlags = HideFlags.HideAndDontSave;
            winchLightGo.transform.SetParent(winchRoot.transform, worldPositionStays: false);
            winchLightGo.transform.localPosition = new Vector3(0f, 1.90f, 0f);
            Light winchLight = winchLightGo.AddComponent<Light>();
            winchLight.type = LightType.Point;
            winchLight.color = new Color(1.0f, 0.56f, 0.20f);
            winchLight.range = 7.5f;
            winchLight.intensity = 1.85f;

            TttSabotageFixture winchFixture = winchRoot.AddComponent<TttSabotageFixture>();
            winchFixture.Initialize(SabotageFixtureKind.BrazierWinch);
            _arenaDecorationObjects.Add(winchRoot);

            Vector3 cauldronPos = ChooseDryFixtureSpot(arena, MeadCauldronCandidateOffsets, avoidPos: winchPos);
            Quaternion cauldronRot = Quaternion.Euler(
                0f,
                TttSabotageFixture.ComputeFixtureInwardYawDegrees(cauldronPos.x - _centerX, cauldronPos.z - _centerZ, 0f, 0f),
                0f);
            GameObject cauldronRoot = new GameObject("ValheimTTT_Sabotage_MeadCauldron");
            cauldronRoot.hideFlags = HideFlags.HideAndDontSave;
            cauldronRoot.transform.SetParent(_arenaDecorationsRoot.transform, worldPositionStays: false);
            cauldronRoot.transform.position = cauldronPos;
            cauldronRoot.transform.rotation = cauldronRot;

            GameObject? cauldronVisual = InstantiateZeroZdoArenaVisual(
                new[] { "piece_cauldron", "fermenter", "piece_table" },
                cauldronPos,
                cauldronRot,
                cauldronRoot.transform,
                "MeadCauldronVisual");

            if (cauldronVisual == null)
            {
                GameObject steamAnchor = new GameObject("CauldronSteamFallback");
                steamAnchor.hideFlags = HideFlags.HideAndDontSave;
                steamAnchor.transform.SetParent(cauldronRoot.transform, worldPositionStays: false);
                steamAnchor.transform.localPosition = new Vector3(0f, 0.65f, 0f);
                AddEmberParticles(
                    steamAnchor,
                    new Color(1.0f, 0.80f, 0.36f, 0.80f),
                    new Color(0.88f, 0.62f, 0.20f, 0.55f));
            }

            GameObject cauldronLightGo = new GameObject("MeadCauldronLight");
            cauldronLightGo.hideFlags = HideFlags.HideAndDontSave;
            cauldronLightGo.transform.SetParent(cauldronRoot.transform, worldPositionStays: false);
            cauldronLightGo.transform.localPosition = new Vector3(0f, 0.65f, 0f);
            Light cauldronLight = cauldronLightGo.AddComponent<Light>();
            cauldronLight.type = LightType.Point;
            cauldronLight.color = new Color(1.0f, 0.68f, 0.28f);
            cauldronLight.range = 4.5f;
            cauldronLight.intensity = 1.25f;

            TttSabotageFixture cauldronFixture = cauldronRoot.AddComponent<TttSabotageFixture>();
            cauldronFixture.Initialize(SabotageFixtureKind.MeadCauldron);
            _arenaDecorationObjects.Add(cauldronRoot);
        }

        private Vector3 ChooseDryFixtureSpot(
            ArenaDefinition arena,
            (float RelX, float RelZ)[] candidateOffsets,
            Vector3? avoidPos)
        {
            float minDryY = TttGroundedSiteLocator.DefaultWaterLevelY + 0.5f;
            Vector3 best = new Vector3(
                _centerX + candidateOffsets[0].RelX,
                ResolveDryFixtureSurfaceY(_centerX + candidateOffsets[0].RelX, _centerZ + candidateOffsets[0].RelZ, _elevationY),
                _centerZ + candidateOffsets[0].RelZ);

            for (int i = 0; i < candidateOffsets.Length; i++)
            {
                float wx = _centerX + candidateOffsets[i].RelX;
                float wz = _centerZ + candidateOffsets[i].RelZ;
                float wy = ResolveDryFixtureSurfaceY(wx, wz, _elevationY);
                if (wy < minDryY)
                {
                    continue;
                }

                if (avoidPos.HasValue)
                {
                    float adx = wx - avoidPos.Value.x;
                    float adz = wz - avoidPos.Value.z;
                    if (adx * adx + adz * adz < 3.5f * 3.5f)
                    {
                        continue;
                    }
                }

                bool tooCloseToTester = false;
                for (int t = 0; t < arena.Testers.Count; t++)
                {
                    float tdx = wx - (_centerX + arena.Testers[t].X);
                    float tdz = wz - (_centerZ + arena.Testers[t].Z);
                    if (tdx * tdx + tdz * tdz < 2.5f * 2.5f)
                    {
                        tooCloseToTester = true;
                        break;
                    }
                }

                if (tooCloseToTester)
                {
                    continue;
                }

                return new Vector3(wx, wy, wz);
            }

            if (best.y < minDryY)
            {
                best.y = Math.Max(_elevationY, minDryY);
            }

            return best;
        }

        private static float ResolveDryFixtureSurfaceY(float worldX, float worldZ, float refY)
        {
            RaycastHit[] hits = Physics.RaycastAll(
                new Vector3(worldX, refY + 4.5f, worldZ),
                Vector3.down,
                14f,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            if (hits != null && hits.Length > 0)
            {
                float bestY = float.MinValue;
                bool found = false;
                for (int i = 0; i < hits.Length; i++)
                {
                    Collider? col = hits[i].collider;
                    if (col == null || col.GetComponentInParent<Player>() != null)
                    {
                        continue;
                    }

                    float hy = hits[i].point.y;
                    if (hy >= refY - 5.5f && hy <= refY + 3.5f && hy > bestY)
                    {
                        bestY = hy;
                        found = true;
                    }
                }

                if (found)
                {
                    return bestY;
                }
            }

            return TttGroundedSiteLocator.SampleLiveGroundHeight(worldX, worldZ, refY);
        }

        /// <summary>
        /// Cleans stray ground arrows/projectiles and round-scoped client crime-scene dressing on round reset.
        /// </summary>
        public int CleanupArenaRoundArtifacts(float radiusMeters = 260f)
        {
            float effectiveRadius = Math.Max(radiusMeters, _activeBoundaryRadius + 40f);
            int cleaned = ZdoRoundCleaner.Instance.CleanupStrayArenaProjectiles(_centerX, _elevationY, _centerZ, effectiveRadius);
            if (!GUIManager.IsHeadless())
            {
                TttValheimTwistsRuntime.ClearCorpseCrimeSceneDressing();
            }

            return cleaned;
        }

        public void DestroyZeroZdoArenaDecorations()
        {
            TttSabotageFixture.ResetRoundState();
            _testerMonolithLights.Clear();
            Vector3? previousShrinePos = PrimaryBloodOathShrinePos;
            PrimaryBloodOathShrinePos = null;
            PrimaryBloodOathShrineRot = Quaternion.identity;

            if (previousShrinePos.HasValue && !GUIManager.IsHeadless())
            {
                try
                {
                    if (ClutterSystem.instance != null)
                    {
                        ClutterSystem.instance.ResetGrass(previousShrinePos.Value, OpenWorldShrineVegetationClearRadiusMeters);
                    }
                }
                catch
                {
                    // Ignore ClutterSystem restore failures during teardown.
                }
            }

            for (int i = 0; i < _arenaDecorationObjects.Count; i++)
            {
                if (_arenaDecorationObjects[i] != null)
                {
                    UnityEngine.Object.Destroy(_arenaDecorationObjects[i]);
                }
            }
            _arenaDecorationObjects.Clear();

            if (_arenaDecorationsStagingHolder != null)
            {
                UnityEngine.Object.Destroy(_arenaDecorationsStagingHolder);
                _arenaDecorationsStagingHolder = null;
            }

            if (_arenaDecorationsRoot != null)
            {
                UnityEngine.Object.Destroy(_arenaDecorationsRoot);
                _arenaDecorationsRoot = null;
            }

            _arenaDecorationsKey = string.Empty;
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

            if (_wardRingMaterial != null)
            {
                UnityEngine.Object.Destroy(_wardRingMaterial);
                _wardRingMaterial = null;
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
                (float safeX, float safeZ) = FjordKeepCourtyardGeometry.PushClearOfCourtyardFixtures(definition.Name, sp.X, sp.Z);
                float spY = FjordKeepCourtyardGeometry.NormalizeSpawnY(definition.Name, safeX, sp.Y, safeZ);
                _worldSpawns.Add((centerX + safeX, elevationY + spY, centerZ + safeZ, sp.Yaw));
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

            _isBuildingArena = true;
            try
            {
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
            }
            finally
            {
                _isBuildingArena = false;
            }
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

            _isBuildingArena = true;
            try
            {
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
            }
            finally
            {
                _isBuildingArena = false;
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

        private void SpawnArenaPieces(
            ArenaDefinition definition,
            float centerX,
            float elevationY,
            float centerZ,
            bool nonPersistent = false,
            bool snapOutdoorYardProps = false)
        {
            if (ZNetScene.instance == null) return;

            Vector3 origin = new Vector3(centerX, elevationY, centerZ);
            List<BlueprintPieceDef> spawnPieces = FjordKeepCourtyardGeometry.BuildSanitizedSpawnPieces(
                definition.Name,
                definition.Pieces);
            for (int i = 0; i < spawnPieces.Count; i++)
            {
                SpawnSinglePiece(spawnPieces[i], origin, nonPersistent, snapOutdoorYardProps, definition);
            }
        }

        private bool SpawnSinglePiece(
            BlueprintPieceDef pieceDef,
            Vector3 origin,
            bool nonPersistent = false,
            bool snapOutdoorYardProps = false,
            ArenaDefinition? arenaDefinition = null)
        {
            if (ZNetScene.instance == null || pieceDef == null) return false;

            GameObject prefab = ResolvePrefab(pieceDef.Prefab);
            if (prefab == null) return false;

            Vector3 worldPos = origin + new Vector3(pieceDef.PosX, pieceDef.PosY, pieceDef.PosZ);
            if (snapOutdoorYardProps &&
                arenaDefinition != null &&
                BlueprintArenaLoader.IsOutdoorNonStructuralGroundedProp(arenaDefinition, pieceDef))
            {
                float liveGroundY = TttGroundedSiteLocator.SampleLiveGroundHeight(worldPos.x, worldPos.z, worldPos.y);
                worldPos.y = liveGroundY + Math.Max(0f, pieceDef.PosY);
            }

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
                    Fireplace fp = fireplaces[f];
                    if (fp == null) continue;

                    fp.m_startFuel = Mathf.Max(fp.m_startFuel, 100f);
                    if (fp.m_maxFuel < fp.m_startFuel)
                    {
                        fp.m_maxFuel = fp.m_startFuel;
                    }
                    fp.m_infiniteFuel = true;
                    fp.m_disableCoverCheck = true;
                    fp.m_blocked = false;
                    fp.m_wet = false;
                    fp.m_smokeSpawner = null;

                    try
                    {
                        fp.UpdateFireplace();
                    }
                    catch
                    {
                        // ZNetView may not be awake yet; visual flame objects are enabled below.
                    }

                    if (fp.m_enabledObject != null)
                    {
                        fp.m_enabledObject.SetActive(true);
                    }
                    if (fp.m_enabledObjectHigh != null)
                    {
                        fp.m_enabledObjectHigh.SetActive(true);
                    }
                    if (fp.m_enabledObjectLow != null)
                    {
                        fp.m_enabledObjectLow.SetActive(false);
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
            ZNetScene? scene = ZNetScene.instance;
            if (scene == null || string.IsNullOrEmpty(prefabName)) return null!;

            if (!ReferenceEquals(_cachedPrefabNetScene, scene))
            {
                _prefabLookupCache.Clear();
                _cachedPrefabNetScene = scene;
            }

            if (_prefabLookupCache.TryGetValue(prefabName, out GameObject? cached))
            {
                if (ReferenceEquals(cached, null)) return null!;
                if (cached != null) return cached;
            }

            GameObject? resolved = scene.GetPrefab(prefabName);

            // Smokeless Valheim 1.0 lighting fallbacks for legacy/custom blueprints
            if (resolved == null)
            {
                if (prefabName.Equals("piece_dvergr_lantern", StringComparison.OrdinalIgnoreCase) ||
                    prefabName.Equals("piece_dvergr_wall_lantern", StringComparison.OrdinalIgnoreCase))
                {
                    resolved = scene.GetPrefab("piece_walltorch")
                        ?? scene.GetPrefab("piece_brazierceiling01")
                        ?? scene.GetPrefab("piece_dvergr_pole");
                }
                else if (prefabName.Equals("piece_brazier_ceiling01", StringComparison.OrdinalIgnoreCase))
                {
                    resolved = scene.GetPrefab("piece_brazierceiling01");
                }
                else if (prefabName.Equals("stone_floor_2x2", StringComparison.OrdinalIgnoreCase))
                {
                    resolved = scene.GetPrefab("stone_floor");
                }
                else if (prefabName.Equals("wood_pole_log_4", StringComparison.OrdinalIgnoreCase))
                {
                    resolved = scene.GetPrefab("wood_log_pole4")
                        ?? scene.GetPrefab("wood_pole2");
                }
                else if (prefabName.Equals("blackmarble_wall_4x2", StringComparison.OrdinalIgnoreCase))
                {
                    resolved = scene.GetPrefab("blackmarble_2x2x2")
                        ?? scene.GetPrefab("stone_wall_4x2");
                }
                else if (prefabName.Equals("blackmarble_2x2x2", StringComparison.OrdinalIgnoreCase))
                {
                    resolved = scene.GetPrefab("stone_wall_4x2");
                }
                else if (prefabName.Equals("stone_stair", StringComparison.OrdinalIgnoreCase))
                {
                    resolved = scene.GetPrefab("wood_stair");
                }
            }

            _prefabLookupCache[prefabName] = resolved;
            return resolved!;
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
            DestroyZeroZdoArenaDecorations();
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
            if (GUIManager.IsHeadless())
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
            if (GUIManager.IsHeadless())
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

        private static bool ShouldProtectWearNTearSupport(WearNTear? wnt)
        {
            if (wnt == null)
            {
                return false;
            }

            bool isBuilding = Instance._isBuildingArena;
            bool isSessionActive = TttSessionGate.IsActiveOrHeadlessTest;
            if (!isBuilding && !isSessionActive)
            {
                return false;
            }

            bool isArenaPiece = !isBuilding && IsArenaPiece(wnt);
            bool isSkyEdit = !isBuilding && !isArenaPiece && IsSkyEditPiece(wnt);
            bool isInsideBounds = !isBuilding && !isArenaPiece && !isSkyEdit &&
                                  TttSessionGate.IsActiveSession &&
                                  Instance.IsArenaLoaded &&
                                  Instance.IsInsideActiveArenaBounds(wnt.transform.position);

            return ShouldProtectWearNTearSupportCore(
                isBuildingArena: isBuilding,
                isTttSessionActive: isSessionActive,
                isArenaPiece: isArenaPiece,
                isSkyEditPiece: isSkyEdit,
                isInsideActiveArenaBounds: isInsideBounds);
        }

        [HarmonyPatch(typeof(WearNTear), "Start")]
        [HarmonyPostfix]
        private static void WearNTear_Start_Postfix(WearNTear __instance)
        {
            if (!Instance._isBuildingArena && !TttSessionGate.IsActiveOrHeadlessTest) return;

            if (IsArenaPiece(__instance))
            {
                ConfigureIndestructibleWearNTear(__instance);
            }
            else if (ShouldProtectWearNTearSupport(__instance))
            {
                __instance.m_noSupportWear = true;
                __instance.m_noRoofWear = true;
                __instance.m_support = __instance.GetMaxSupport();
            }
        }

        [HarmonyPatch(typeof(WearNTear), nameof(WearNTear.Damage), typeof(HitData))]
        [HarmonyPrefix]
        private static bool WearNTear_Damage_Prefix(WearNTear __instance)
        {
            if (Instance._isBuildingArena) return false;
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
            if (Instance._isBuildingArena)
            {
                __result = false;
                return false;
            }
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
            if (ShouldProtectWearNTearSupport(__instance))
            {
                __instance.m_noSupportWear = true;
                __instance.m_noRoofWear = true;
                __instance.m_support = __instance.GetMaxSupport();
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(WearNTear), nameof(WearNTear.UpdateSupport))]
        [HarmonyPrefix]
        private static bool WearNTear_UpdateSupport_Prefix(WearNTear __instance)
        {
            if (ShouldProtectWearNTearSupport(__instance))
            {
                __instance.m_noSupportWear = true;
                __instance.m_noRoofWear = true;
                __instance.m_support = __instance.GetMaxSupport();
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(WearNTear), nameof(WearNTear.HaveSupport))]
        [HarmonyPrefix]
        private static bool WearNTear_HaveSupport_Prefix(WearNTear __instance, ref bool __result)
        {
            if (ShouldProtectWearNTearSupport(__instance))
            {
                __result = true;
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
                Instance.DestroyZeroZdoArenaDecorations();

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
            if (!TttSessionGate.IsActiveOrHeadlessTest || TttSessionGate.AllowProfileSaveDuringCleanup) return;

            if (TttSessionGate.IsActiveSession || IsViewerInActiveArena())
            {
                __result = false;
            }
        }

        [HarmonyPatch(typeof(EnvMan), nameof(EnvMan.IsCold))]
        [HarmonyPostfix]
        private static void EnvMan_IsCold_Postfix(ref bool __result)
        {
            if (!TttSessionGate.IsActiveOrHeadlessTest || TttSessionGate.AllowProfileSaveDuringCleanup) return;

            if (TttSessionGate.IsActiveSession || IsViewerInActiveArena())
            {
                __result = false;
            }
        }

        [HarmonyPatch(typeof(ClutterSystem), nameof(ClutterSystem.GetGroundInfo))]
        [HarmonyPrefix]
        private static bool ClutterSystem_GetGroundInfo_Prefix(Vector3 p, ref bool __result)
        {
            if (GUIManager.IsHeadless() || !TttSessionGate.IsActiveSession)
            {
                return true;
            }

            if (Instance.IsPointInsideShrineVegetationClearZone(p))
            {
                __result = false;
                return false;
            }

            return true;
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
