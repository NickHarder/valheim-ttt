using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;
using ValheimTTT.Core;

namespace ValheimTTT.Arena
{
    [Flags]
    public enum GroundedBiomeKind
    {
        None = 0,
        Meadows = 1 << 0,
        BlackForest = 1 << 1,
        Swamp = 1 << 2,
        Mountain = 1 << 3,
        Plains = 1 << 4,
        Mistlands = 1 << 5,
        DeepNorth = 1 << 6,
        AshLands = 1 << 7,
        Ocean = 1 << 8
    }

    public readonly struct ArenaBiomeTargetSpec
    {
        public readonly GroundedBiomeKind PrimaryBiomes;
        public readonly GroundedBiomeKind SecondaryBiomes;
        public readonly float MinCenterY;
        public readonly float MaxCenterY;
        public readonly bool RequireCoastalWaterNearby;
        public readonly bool IsOceanFjord;
        public readonly string FoundationPrefab;
        public readonly float FoundationStepY;

        public ArenaBiomeTargetSpec(
            GroundedBiomeKind primaryBiomes,
            GroundedBiomeKind secondaryBiomes,
            float minCenterY,
            float maxCenterY,
            bool requireCoastalWaterNearby,
            bool isOceanFjord,
            string foundationPrefab,
            float foundationStepY)
        {
            PrimaryBiomes = primaryBiomes;
            SecondaryBiomes = secondaryBiomes;
            MinCenterY = minCenterY;
            MaxCenterY = maxCenterY;
            RequireCoastalWaterNearby = requireCoastalWaterNearby;
            IsOceanFjord = isOceanFjord;
            FoundationPrefab = foundationPrefab;
            FoundationStepY = foundationStepY;
        }
    }

    public readonly struct GroundedSiteResult
    {
        public readonly float CenterX;
        public readonly float CenterZ;
        public readonly float SampledGroundY;
        public readonly GroundedBiomeKind Biome;
        public readonly bool IsOceanFjord;
        public readonly bool MatchedPrimaryBiome;

        public GroundedSiteResult(
            float centerX,
            float centerZ,
            float sampledGroundY,
            GroundedBiomeKind biome,
            bool isOceanFjord,
            bool matchedPrimaryBiome)
        {
            CenterX = centerX;
            CenterZ = centerZ;
            SampledGroundY = sampledGroundY;
            Biome = biome;
            IsOceanFjord = isOceanFjord;
            MatchedPrimaryBiome = matchedPrimaryBiome;
        }
    }

    public readonly struct RealVillageCandidate
    {
        public readonly string PrefabName;
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly bool IsPlaced;

        public RealVillageCandidate(string prefabName, float x, float y, float z, bool isPlaced)
        {
            PrefabName = prefabName ?? string.Empty;
            X = x;
            Y = y;
            Z = z;
            IsPlaced = isPlaced;
        }
    }

    /// <summary>
    /// Deterministic SW-quadrant Valheim 1.0 biome & coastal fjord site scout, plinth elevation calculator,
    /// procedural foundation skirt/piling & trapdoor kill-shaft generator, and Open-World procedural arena builder.
    /// Pure-C# math methods are directly testable under net8.0 without Unity/Valheim runtime loading.
    /// </summary>
    public static class TttGroundedSiteLocator
    {
        public const string PlacementModeGrounded = "Grounded";
        public const string PlacementModeOpenWorld = "OpenWorld";
        public const string PlacementModeSkyPlatform = "SkyPlatform";

        public const string OpenWorldHere = "OpenWorldHere";
        public const string OpenWorldRealVillage = "OpenWorldRealVillage";
        public const string OpenWorldMeadowsVillage = "OpenWorldMeadowsVillage";
        public const string OpenWorldForestOutpost = "OpenWorldForestOutpost";

        public static readonly string[] OpenWorldArenaNames =
        {
            OpenWorldHere,
            OpenWorldRealVillage,
            OpenWorldMeadowsVillage,
            OpenWorldForestOutpost
        };

        public const float RealVillagePrivateAreaExclusionRadiusMeters = 150f;

        private static readonly (string Prefix, float Priority)[] RealVillagePrefabPriorities =
        {
            ("WoodVillage1", 100f),
            ("DraugrVillage", 95f),
            ("WoodFarm1", 90f),
            ("DvergrTown", 85f),
            ("Mistlands_Harbor1", 80f),
            ("GoblinCamp2", 75f),
            ("StoneTowerRuins08", 65f),
            ("StoneTowerRuins07", 60f),
            ("StoneTowerRuins03", 55f)
        };

        public const float SwQuadrantMinX = -6400f;
        public const float SwQuadrantMaxX = -1500f;
        public const float SwQuadrantMinZ = -6400f;
        public const float SwQuadrantMaxZ = -1500f;
        public const float PrivateAreaExclusionRadiusMeters = 200f;
        public const float DefaultWaterLevelY = 30f;
        public const float OceanFjordMaxCenterHeight = 24f;
        public const float OceanFjordCliffMinHeight = 32f;
        public const float OceanFjordCliffMinRadius = 120f;
        public const float OceanFjordCliffMaxRadius = 280f;
        public const float DefaultOpenWorldBoundaryRadius = 65f;
        public const float MinOpenWorldBoundaryRadius = 35f;
        public const float MaxOpenWorldBoundaryRadius = 120f;
        public const float MinOutdoorShrineDryGroundY = 30.8f;

        /// <summary>
        /// 8 deterministic outdoor shrine candidate offsets around the village center:
        /// index 0 is 0m center, indices 1..7 form a 7-point ring at 8m–14m so the portable
        /// Runic Traitor Tester Shrine avoids clipping inside vanilla WoodVillage1 cabins.
        /// </summary>
        public static readonly (float RelX, float RelZ)[] OutdoorShrineCandidateOffsets =
        {
            (0.0f, 0.0f),
            (8.0f, 0.0f),
            (6.86f, 8.60f),
            (-3.00f, 13.50f),
            (-8.56f, 4.12f),
            (-11.26f, -5.42f),
            (-2.23f, -9.75f),
            (8.11f, -10.16f)
        };

        private const float CoarseScanStepMeters = 160f;
        private const int MaxSkirtSegmentsPerColumn = 10;

        private static class ValheimHashCache
        {
            public static readonly int PrivateAreaPrefabHash = "guard_stone".GetStableHashCode();
        }
        private static readonly Dictionary<(int Seed, string ArenaKey), GroundedSiteResult> SiteCache =
            new Dictionary<(int Seed, string ArenaKey), GroundedSiteResult>();

        private static readonly float[] Cos12 = BuildTrigTable(12, isSin: false);
        private static readonly float[] Sin12 = BuildTrigTable(12, isSin: true);

        public static bool IsOpenWorldArenaName(string? arenaName)
        {
            if (string.IsNullOrWhiteSpace(arenaName))
            {
                return false;
            }

            string trimmed = arenaName!.Trim();
            for (int i = 0; i < OpenWorldArenaNames.Length; i++)
            {
                if (string.Equals(trimmed, OpenWorldArenaNames[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public static string NormalizePlacementMode(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return PlacementModeGrounded;
            }

            string trimmed = raw!.Trim();
            if (string.Equals(trimmed, PlacementModeOpenWorld, StringComparison.OrdinalIgnoreCase))
            {
                return PlacementModeOpenWorld;
            }

            if (string.Equals(trimmed, PlacementModeSkyPlatform, StringComparison.OrdinalIgnoreCase))
            {
                return PlacementModeSkyPlatform;
            }

            return PlacementModeGrounded;
        }

        /// <summary>
        /// Pure-C# 1-line live venue readiness summary for the [F6] Host Menu Section 6.
        /// </summary>
        public static string FormatLiveVenueReadinessLine(
            string? biomeName,
            float elevationY,
            bool wardClear,
            string? nearestVillageName,
            float nearestVillageDistMeters,
            string? placementMode)
        {
            string safeBiome = TttTextSanitizer.SanitizeRichText(biomeName, 24);
            if (string.IsNullOrWhiteSpace(safeBiome))
            {
                safeBiome = "Unknown";
            }

            string elevText = (!float.IsNaN(elevationY) && !float.IsInfinity(elevationY))
                ? Math.Round(elevationY).ToString("0", CultureInfo.InvariantCulture) + "m"
                : "?m";

            string wardText = wardClear
                ? "Ward Clear (150m)"
                : "Ward Nearby (<150m)";

            string safeVillage = TttTextSanitizer.SanitizeRichText(nearestVillageName, 28);
            string villageText;
            if (!string.IsNullOrWhiteSpace(safeVillage) &&
                !float.IsNaN(nearestVillageDistMeters) &&
                !float.IsInfinity(nearestVillageDistMeters) &&
                nearestVillageDistMeters >= 0f)
            {
                string distText = Math.Round(nearestVillageDistMeters).ToString("0", CultureInfo.InvariantCulture);
                villageText = $"Nearest Village: {safeVillage} ({distText}m)";
            }
            else
            {
                villageText = "Nearest Village: None";
            }

            string mode = NormalizePlacementMode(placementMode);
            return $"Live Site: {safeBiome} (Y={elevText}) | {wardText} | {villageText} | Mode: {mode}";
        }

        public static bool IsOceanFjordArena(string? arenaName)
        {
            return !string.IsNullOrWhiteSpace(arenaName) &&
                   string.Equals(arenaName!.Trim(), "DrakkarSkyFleet", StringComparison.OrdinalIgnoreCase);
        }

        public static ArenaBiomeTargetSpec GetBiomeSpecForArena(string? arenaName)
        {
            string key = string.IsNullOrWhiteSpace(arenaName) ? "FjordKeep" : arenaName!.Trim();

            if (string.Equals(key, "MeadhallVillage", StringComparison.OrdinalIgnoreCase))
            {
                return new ArenaBiomeTargetSpec(
                    GroundedBiomeKind.Meadows,
                    GroundedBiomeKind.BlackForest,
                    minCenterY: 31.5f,
                    maxCenterY: 68f,
                    requireCoastalWaterNearby: false,
                    isOceanFjord: false,
                    foundationPrefab: "stone_wall_4x2",
                    foundationStepY: 2.0f);
            }

            if (string.Equals(key, "FjordKeep", StringComparison.OrdinalIgnoreCase))
            {
                return new ArenaBiomeTargetSpec(
                    GroundedBiomeKind.Meadows | GroundedBiomeKind.BlackForest,
                    GroundedBiomeKind.Plains,
                    minCenterY: 31.5f,
                    maxCenterY: 44.0f,
                    requireCoastalWaterNearby: true,
                    isOceanFjord: false,
                    foundationPrefab: "stone_wall_4x2",
                    foundationStepY: 2.0f);
            }

            if (string.Equals(key, "DrakkarSkyFleet", StringComparison.OrdinalIgnoreCase))
            {
                return new ArenaBiomeTargetSpec(
                    GroundedBiomeKind.Ocean,
                    GroundedBiomeKind.Meadows | GroundedBiomeKind.BlackForest | GroundedBiomeKind.Plains,
                    minCenterY: -100f,
                    maxCenterY: OceanFjordMaxCenterHeight,
                    requireCoastalWaterNearby: false,
                    isOceanFjord: true,
                    foundationPrefab: "wood_pole_log_4",
                    foundationStepY: 4.0f);
            }

            if (string.Equals(key, "SunkenCatacombs", StringComparison.OrdinalIgnoreCase))
            {
                return new ArenaBiomeTargetSpec(
                    GroundedBiomeKind.Swamp,
                    GroundedBiomeKind.BlackForest,
                    minCenterY: 30.8f,
                    maxCenterY: 58f,
                    requireCoastalWaterNearby: false,
                    isOceanFjord: false,
                    foundationPrefab: "stone_wall_4x2",
                    foundationStepY: 2.0f);
            }

            if (string.Equals(key, "DvergrExcavation", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(key, "MistlandsSanctum", StringComparison.OrdinalIgnoreCase))
            {
                return new ArenaBiomeTargetSpec(
                    GroundedBiomeKind.Mistlands,
                    GroundedBiomeKind.BlackForest,
                    minCenterY: 31.5f,
                    maxCenterY: 110f,
                    requireCoastalWaterNearby: false,
                    isOceanFjord: false,
                    foundationPrefab: "blackmarble_2x2x2",
                    foundationStepY: 2.0f);
            }

            if (string.Equals(key, "DeepNorthBastion", StringComparison.OrdinalIgnoreCase))
            {
                return new ArenaBiomeTargetSpec(
                    GroundedBiomeKind.Mountain | GroundedBiomeKind.DeepNorth,
                    GroundedBiomeKind.BlackForest | GroundedBiomeKind.Meadows,
                    minCenterY: 34f,
                    maxCenterY: 260f,
                    requireCoastalWaterNearby: false,
                    isOceanFjord: false,
                    foundationPrefab: "stone_wall_4x2",
                    foundationStepY: 2.0f);
            }

            if (string.Equals(key, "AshlandsCitadel", StringComparison.OrdinalIgnoreCase))
            {
                return new ArenaBiomeTargetSpec(
                    GroundedBiomeKind.Plains | GroundedBiomeKind.AshLands,
                    GroundedBiomeKind.BlackForest | GroundedBiomeKind.Meadows,
                    minCenterY: 31.5f,
                    maxCenterY: 140f,
                    requireCoastalWaterNearby: false,
                    isOceanFjord: false,
                    foundationPrefab: "blackmarble_2x2x2",
                    foundationStepY: 2.0f);
            }

            if (string.Equals(key, OpenWorldRealVillage, StringComparison.OrdinalIgnoreCase))
            {
                return new ArenaBiomeTargetSpec(
                    GroundedBiomeKind.Meadows | GroundedBiomeKind.BlackForest | GroundedBiomeKind.Plains | GroundedBiomeKind.Mistlands,
                    GroundedBiomeKind.Swamp,
                    minCenterY: 31.5f,
                    maxCenterY: 120f,
                    requireCoastalWaterNearby: false,
                    isOceanFjord: false,
                    foundationPrefab: "stone_wall_2x1",
                    foundationStepY: 2.0f);
            }

            if (string.Equals(key, OpenWorldMeadowsVillage, StringComparison.OrdinalIgnoreCase))
            {
                return new ArenaBiomeTargetSpec(
                    GroundedBiomeKind.Meadows,
                    GroundedBiomeKind.BlackForest,
                    minCenterY: 32f,
                    maxCenterY: 62f,
                    requireCoastalWaterNearby: false,
                    isOceanFjord: false,
                    foundationPrefab: "stone_wall_2x1",
                    foundationStepY: 2.0f);
            }

            if (string.Equals(key, OpenWorldForestOutpost, StringComparison.OrdinalIgnoreCase))
            {
                return new ArenaBiomeTargetSpec(
                    GroundedBiomeKind.BlackForest,
                    GroundedBiomeKind.Meadows,
                    minCenterY: 32f,
                    maxCenterY: 70f,
                    requireCoastalWaterNearby: false,
                    isOceanFjord: false,
                    foundationPrefab: "stone_wall_2x1",
                    foundationStepY: 2.0f);
            }

            return new ArenaBiomeTargetSpec(
                GroundedBiomeKind.Meadows | GroundedBiomeKind.BlackForest,
                GroundedBiomeKind.Plains,
                minCenterY: 31.5f,
                maxCenterY: 85f,
                requireCoastalWaterNearby: false,
                isOceanFjord: false,
                foundationPrefab: "stone_wall_4x2",
                foundationStepY: 2.0f);
        }

        /// <summary>
        /// Computes the lowest playable relative Y coordinate in an arena blueprint (e.g. 0f, -4f, or -8f)
        /// so underground crypts, cellars, and ship bilges are never buried inside terrain.
        /// </summary>
        public static float ComputeMinPlayableRelY(ArenaDefinition? arena)
        {
            if (arena == null)
            {
                return 0f;
            }

            float minY = 0f;
            bool foundAny = false;

            for (int i = 0; i < arena.Pieces.Count; i++)
            {
                BlueprintPieceDef p = arena.Pieces[i];
                if (p == null) continue;
                if (!foundAny || p.PosY < minY)
                {
                    minY = p.PosY;
                    foundAny = true;
                }
            }

            for (int i = 0; i < arena.PlayerSpawns.Count; i++)
            {
                ArenaSpawnDef sp = arena.PlayerSpawns[i];
                if (sp != null && sp.Y < minY)
                {
                    minY = sp.Y;
                }
            }

            return Math.Min(0f, minY);
        }

        /// <summary>
        /// Computes the grounded world origin.y for an arena:
        /// - Ocean fjord (DrakkarSkyFleet): waterLevel - minPlayableRelY + 0.8f (~34.8f for -4f keel)
        /// - Land arenas: maxFootprintGroundY - minPlayableRelY + 1.2f
        /// </summary>
        public static float ComputePlinthElevationY(
            string? arenaName,
            float maxFootprintGroundY,
            float minPlayableRelY,
            float waterLevel = DefaultWaterLevelY)
        {
            float clampedMinRelY = Math.Min(0f, minPlayableRelY);
            if (IsOceanFjordArena(arenaName))
            {
                return waterLevel - clampedMinRelY + 0.8f;
            }

            float safeGround = Math.Max(maxFootprintGroundY, waterLevel + 0.5f);
            return safeGround - clampedMinRelY + 1.2f;
        }

        /// <summary>
        /// Pure-C# 3x3 Valheim zone-grid location check (64m zones centered at multiples of 64m).
        /// </summary>
        public static bool HasLocationIn3x3ZonesCore(
            float centerX,
            float centerZ,
            Func<int, int, bool>? zoneHasLocation)
        {
            if (zoneHasLocation == null)
            {
                return false;
            }

            int centerZoneX = (int)Math.Floor((centerX + 32.0) / 64.0);
            int centerZoneZ = (int)Math.Floor((centerZ + 32.0) / 64.0);
            for (int zx = -1; zx <= 1; zx++)
            {
                for (int zz = -1; zz <= 1; zz++)
                {
                    if (zoneHasLocation(centerZoneX + zx, centerZoneZ + zz))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Returns priority score (> 0) for eligible vanilla Valheim village/ruin location prefabs,
        /// or 0f if the location is not an eligible real-world TTT village candidate.
        /// </summary>
        public static float GetRealVillagePriorityScore(string? prefabName)
        {
            if (string.IsNullOrWhiteSpace(prefabName))
            {
                return 0f;
            }

            string trimmed = prefabName!.Trim();
            for (int i = 0; i < RealVillagePrefabPriorities.Length; i++)
            {
                string token = RealVillagePrefabPriorities[i].Prefix;
                if (string.Equals(trimmed, token, StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith(token, StringComparison.OrdinalIgnoreCase) ||
                    trimmed.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return RealVillagePrefabPriorities[i].Priority;
                }
            }

            return 0f;
        }

        /// <summary>
        /// Pure-C# selector for real vanilla Valheim villages &amp; ruins (zero Unity/Valheim runtime dependencies).
        /// Excludes any village within 150m of a player PrivateArea ward and prioritizes higher-tier villages,
        /// already-placed/generated locations, and reasonable proximity to referenceX/Z.
        /// </summary>
        public static bool TrySelectBestRealVillageCore(
            IReadOnlyList<RealVillageCandidate>? candidates,
            IReadOnlyList<(float x, float z)>? privateAreas,
            out RealVillageCandidate selected,
            float referenceX = 0f,
            float referenceZ = 0f)
        {
            selected = default;
            if (candidates == null || candidates.Count == 0)
            {
                return false;
            }

            float exclSq = RealVillagePrivateAreaExclusionRadiusMeters * RealVillagePrivateAreaExclusionRadiusMeters;
            bool hasBest = false;
            float bestScore = float.NegativeInfinity;
            float bestDistSq = float.PositiveInfinity;

            for (int i = 0; i < candidates.Count; i++)
            {
                RealVillageCandidate cand = candidates[i];
                float priority = GetRealVillagePriorityScore(cand.PrefabName);
                if (priority <= 0f)
                {
                    continue;
                }

                if (IsNearAnyPrivateArea(cand.X, cand.Z, privateAreas, exclSq))
                {
                    continue;
                }

                float dx = cand.X - referenceX;
                float dz = cand.Z - referenceZ;
                float distSq = dx * dx + dz * dz;
                float dist = (float)Math.Sqrt(distSq);

                float placedBonus = cand.IsPlaced ? 20f : 0f;
                float distPenalty = Math.Min(25f, dist / 400f);
                float score = priority + placedBonus - distPenalty;

                if (!hasBest ||
                    score > bestScore + 0.001f ||
                    (Math.Abs(score - bestScore) <= 0.001f && distSq < bestDistSq))
                {
                    hasBest = true;
                    bestScore = score;
                    bestDistSq = distSq;
                    selected = cand;
                }
            }

            return hasBest;
        }

        /// <summary>
        /// Pure-C# deterministic SW-quadrant site locator (zero Unity/Valheim runtime dependencies).
        /// Excludes all candidates within 200m of any player PrivateArea position and rejects land
        /// citadel candidates whose 3x3 zone grid contains an existing vanilla Valheim location.
        /// </summary>
        public static bool FindBestSiteCore(
            string arenaName,
            Func<float, float, GroundedBiomeKind> sampleBiome,
            Func<float, float, float> sampleHeight,
            IReadOnlyList<(float x, float z)>? privateAreas,
            out GroundedSiteResult result,
            float stepMeters = CoarseScanStepMeters,
            Func<float, float, bool>? hasLocationInFootprint = null)
        {
            if (sampleBiome == null) throw new ArgumentNullException(nameof(sampleBiome));
            if (sampleHeight == null) throw new ArgumentNullException(nameof(sampleHeight));

            ArenaBiomeTargetSpec spec = GetBiomeSpecForArena(arenaName);
            float effectiveStep = Math.Max(32f, stepMeters);
            float saltOffset = ComputeDeterministicSaltOffset(arenaName, effectiveStep);
            float exclSq = PrivateAreaExclusionRadiusMeters * PrivateAreaExclusionRadiusMeters;

            bool hasBest = false;
            float bestScore = float.NegativeInfinity;
            GroundedSiteResult best = default;

            bool hasFallback = false;
            float fallbackScore = float.NegativeInfinity;
            GroundedSiteResult fallback = default;

            for (float cx = SwQuadrantMinX + saltOffset; cx <= SwQuadrantMaxX; cx += effectiveStep)
            {
                for (float cz = SwQuadrantMinZ + saltOffset; cz <= SwQuadrantMaxZ; cz += effectiveStep)
                {
                    if (IsNearAnyPrivateArea(cx, cz, privateAreas, exclSq))
                    {
                        continue;
                    }

                    float hCenter = sampleHeight(cx, cz);
                    GroundedBiomeKind biome = sampleBiome(cx, cz);

                    if (spec.IsOceanFjord)
                    {
                        if (hCenter >= OceanFjordMaxCenterHeight)
                        {
                            continue;
                        }

                        // Verify 48m footprint stays submerged so warships float cleanly over ocean waves.
                        bool clearWaterFootprint = true;
                        for (int a = 0; a < 12; a += 2)
                        {
                            float sx = cx + Cos12[a] * 44f;
                            float sz = cz + Sin12[a] * 44f;
                            if (sampleHeight(sx, sz) >= 27.5f)
                            {
                                clearWaterFootprint = false;
                                break;
                            }
                        }

                        if (!clearWaterFootprint)
                        {
                            continue;
                        }

                        int cliffHits = CountCoastalCliffHits(sampleHeight, cx, cz);
                        float depthScore = (OceanFjordMaxCenterHeight - hCenter) * 0.5f;
                        float biomeBonus = biome == GroundedBiomeKind.Ocean ? 25f : 0f;

                        if (cliffHits > 0)
                        {
                            float score = 100f + biomeBonus + Math.Min(cliffHits, 12) * 8f + depthScore;
                            if (!hasBest || score > bestScore)
                            {
                                hasBest = true;
                                bestScore = score;
                                best = new GroundedSiteResult(cx, cz, hCenter, biome, isOceanFjord: true, matchedPrimaryBiome: true);
                            }
                        }
                        else
                        {
                            float score = biomeBonus + depthScore;
                            if (!hasFallback || score > fallbackScore)
                            {
                                hasFallback = true;
                                fallbackScore = score;
                                fallback = new GroundedSiteResult(cx, cz, hCenter, biome, isOceanFjord: true, matchedPrimaryBiome: false);
                            }
                        }

                        continue;
                    }

                    // Land site checks
                    if (hasLocationInFootprint != null && hasLocationInFootprint(cx, cz))
                    {
                        continue;
                    }

                    if (hCenter < 30.8f)
                    {
                        continue;
                    }

                    bool isPrimary = (biome & spec.PrimaryBiomes) != 0;
                    bool isSecondary = (biome & spec.SecondaryBiomes) != 0;
                    bool inPreferredHeight = hCenter >= spec.MinCenterY && hCenter <= spec.MaxCenterY;

                    // Measure footprint flatness across 36m radius.
                    float minSample = hCenter;
                    float maxSample = hCenter;
                    bool submergedCorner = false;
                    for (int a = 0; a < 12; a += 3)
                    {
                        float sh = sampleHeight(cx + Cos12[a] * 36f, cz + Sin12[a] * 36f);
                        if (sh < 30.4f)
                        {
                            submergedCorner = true;
                            break;
                        }

                        if (sh < minSample) minSample = sh;
                        if (sh > maxSample) maxSample = sh;
                    }

                    if (submergedCorner)
                    {
                        continue;
                    }

                    float slopeSpan = maxSample - minSample;
                    float flatnessScore = Math.Max(-40f, 30f - slopeSpan * 2.5f);

                    float coastalBonus = 0f;
                    if (spec.RequireCoastalWaterNearby)
                    {
                        bool hasNearbyWater = HasNearbyWater(sampleHeight, cx, cz, 85f, 185f);
                        coastalBonus = hasNearbyWater ? 45f : -20f;
                    }

                    if ((isPrimary || isSecondary) && inPreferredHeight)
                    {
                        float score = (isPrimary ? 100f : 45f) + flatnessScore + coastalBonus;
                        if (!hasBest || score > bestScore)
                        {
                            hasBest = true;
                            bestScore = score;
                            best = new GroundedSiteResult(cx, cz, maxSample, biome, isOceanFjord: false, matchedPrimaryBiome: isPrimary);
                        }
                    }
                    else if (hCenter >= 31.2f)
                    {
                        float score = (isPrimary ? 40f : (isSecondary ? 20f : 0f)) + flatnessScore;
                        if (!hasFallback || score > fallbackScore)
                        {
                            hasFallback = true;
                            fallbackScore = score;
                            fallback = new GroundedSiteResult(cx, cz, maxSample, biome, isOceanFjord: false, matchedPrimaryBiome: false);
                        }
                    }
                }
            }

            if (hasBest)
            {
                result = best;
                return true;
            }

            if (hasFallback)
            {
                result = fallback;
                return true;
            }

            result = default;
            return false;
        }

        public static void ClearCache()
        {
            SiteCache.Clear();
        }

        /// <summary>
        /// Live Valheim 1.0 SW-quadrant site locator backed by WorldGenerator + PrivateArea ZDO checks,
        /// cached deterministically per (worldSeed, arenaName).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool TryLocateGroundedSite(string arenaName, out GroundedSiteResult result)
        {
            string normalizedKey = string.IsNullOrWhiteSpace(arenaName) ? "FjordKeep" : arenaName.Trim().ToLowerInvariant();
            WorldGenerator? wg = WorldGenerator.instance;
            if (wg == null)
            {
                result = default;
                return false;
            }

            int seed = wg.GetSeed();
            var cacheKey = (seed, normalizedKey);
            if (SiteCache.TryGetValue(cacheKey, out result))
            {
                return true;
            }

            List<(float x, float z)> privateAreas = CollectPrivateAreaPositionsLive();
            Func<float, float, GroundedBiomeKind> sampleBiome = (x, z) => ConvertValheimBiome(wg.GetBiome(new Vector3(x, 0f, z)));
            Func<float, float, float> sampleHeight = (x, z) => wg.GetHeight(x, z);

            // 3-tier fallback: 3x3 location-free -> 1x1 center-zone location-free -> unfiltered
            // so dense world seeds never unexpectedly push Grounded placement mode back to sky.
            bool found = FindBestSiteCore(
                arenaName,
                sampleBiome,
                sampleHeight,
                privateAreas,
                out result,
                stepMeters: CoarseScanStepMeters,
                hasLocationInFootprint: HasLocationIn3x3ZoneGridLive);

            if (!found)
            {
                found = FindBestSiteCore(
                    arenaName,
                    sampleBiome,
                    sampleHeight,
                    privateAreas,
                    out result,
                    stepMeters: CoarseScanStepMeters,
                    hasLocationInFootprint: HasLocationInCenterZoneLive);
            }

            if (!found)
            {
                found = FindBestSiteCore(
                    arenaName,
                    sampleBiome,
                    sampleHeight,
                    privateAreas,
                    out result,
                    stepMeters: CoarseScanStepMeters,
                    hasLocationInFootprint: null);
            }

            if (found)
            {
                SiteCache[cacheKey] = result;
            }

            return found;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool HasLocationIn3x3ZoneGridLive(float centerX, float centerZ)
        {
            ZoneSystem? zs = ZoneSystem.instance;
            if (zs == null)
            {
                return false;
            }

            Vector2s centerZone = ZoneSystem.GetZone(new Vector3(centerX, 0f, centerZ));
            for (int zx = -1; zx <= 1; zx++)
            {
                for (int zz = -1; zz <= 1; zz++)
                {
                    var zone = new Vector2s((short)(centerZone.x + zx), (short)(centerZone.y + zz));
                    if (zs.ZoneHasLocation(zone))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool HasLocationInCenterZoneLive(float centerX, float centerZ)
        {
            ZoneSystem? zs = ZoneSystem.instance;
            if (zs == null)
            {
                return false;
            }

            Vector2s centerZone = ZoneSystem.GetZone(new Vector3(centerX, 0f, centerZ));
            return zs.ZoneHasLocation(centerZone);
        }

        /// <summary>
        /// Scans ZoneSystem.instance.GetLocationList() for real vanilla Valheim villages &amp; ruins
        /// with zero player PrivateArea wards within 150m.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool TryLocateRealWorldVillage(
            out GroundedSiteResult result,
            out string matchedPrefabName,
            float referenceX = 0f,
            float referenceZ = 0f)
        {
            result = default;
            matchedPrefabName = string.Empty;

            ZoneSystem? zs = ZoneSystem.instance;
            if (zs == null)
            {
                return false;
            }

            var candidates = new List<RealVillageCandidate>(32);
            foreach (ZoneSystem.LocationInstance loc in zs.GetLocationList())
            {
                if (loc.m_location == null)
                {
                    continue;
                }

                string prefabName = !string.IsNullOrEmpty(loc.m_location.m_prefabName)
                    ? loc.m_location.m_prefabName
                    : (loc.m_location.m_name ?? string.Empty);

                if (GetRealVillagePriorityScore(prefabName) <= 0f)
                {
                    continue;
                }

                candidates.Add(new RealVillageCandidate(
                    prefabName,
                    loc.m_position.x,
                    loc.m_position.y,
                    loc.m_position.z,
                    loc.m_placed));
            }

            if (candidates.Count == 0)
            {
                return false;
            }

            List<(float x, float z)> privateAreas = CollectPrivateAreaPositionsLive();
            if (!TrySelectBestRealVillageCore(candidates, privateAreas, out RealVillageCandidate chosen, referenceX, referenceZ))
            {
                return false;
            }

            float sampledY = SampleLiveGroundHeight(chosen.X, chosen.Z, chosen.Y > 1f ? chosen.Y : DefaultWaterLevelY + 4f);
            GroundedBiomeKind biome = WorldGenerator.instance != null
                ? ConvertValheimBiome(WorldGenerator.instance.GetBiome(new Vector3(chosen.X, 0f, chosen.Z)))
                : GroundedBiomeKind.Meadows;

            matchedPrefabName = chosen.PrefabName;
            result = new GroundedSiteResult(
                chosen.X,
                chosen.Z,
                sampledY,
                biome,
                isOceanFjord: false,
                matchedPrimaryBiome: true);
            return true;
        }

        /// <summary>
        /// Pokes a 3x3 grid of zones around (centerX, centerZ) and samples ground height across the
        /// arena footprint using ZoneSystem.GetGroundHeight (with WorldGenerator.GetHeight fallback).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void PokeZonesAndSampleFootprint(
            float centerX,
            float centerZ,
            ArenaDefinition? arena,
            out float maxFootprintGroundY,
            out float waterLevel)
        {
            waterLevel = ZoneSystem.instance != null ? ZoneSystem.instance.m_waterLevel : DefaultWaterLevelY;
            if (waterLevel <= 1f)
            {
                waterLevel = DefaultWaterLevelY;
            }

            if (ZoneSystem.instance != null)
            {
                Vector2s centerZone = ZoneSystem.GetZone(new Vector3(centerX, 0f, centerZ));
                for (int zx = -1; zx <= 1; zx++)
                {
                    for (int zz = -1; zz <= 1; zz++)
                    {
                        ZoneSystem.instance.PokeLocalZone(
                            new Vector2s((short)(centerZone.x + zx), (short)(centerZone.y + zz)));
                    }
                }
            }

            ComputeFootprintBounds(arena, out float minX, out float maxX, out float minZ, out float maxZ);

            float maxY = float.NegativeInfinity;
            const int gridSteps = 4;
            for (int ix = 0; ix <= gridSteps; ix++)
            {
                float fx = minX + (maxX - minX) * (ix / (float)gridSteps);
                for (int iz = 0; iz <= gridSteps; iz++)
                {
                    float fz = minZ + (maxZ - minZ) * (iz / (float)gridSteps);
                    float gh = SampleLiveGroundHeight(centerX + fx, centerZ + fz, waterLevel);
                    if (gh > maxY)
                    {
                        maxY = gh;
                    }
                }
            }

            maxFootprintGroundY = float.IsNegativeInfinity(maxY) ? waterLevel + 2f : maxY;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static float SampleLiveGroundHeight(float worldX, float worldZ, float fallbackY = DefaultWaterLevelY)
        {
            if (ZoneSystem.instance != null &&
                ZoneSystem.instance.GetGroundHeight(new Vector3(worldX, 0f, worldZ), out float zoneHeight) &&
                !float.IsNaN(zoneHeight) && !float.IsInfinity(zoneHeight) && zoneHeight > -500f)
            {
                return zoneHeight;
            }

            if (WorldGenerator.instance != null)
            {
                float wgHeight = WorldGenerator.instance.GetHeight(worldX, worldZ);
                if (!float.IsNaN(wgHeight) && !float.IsInfinity(wgHeight))
                {
                    return wgHeight;
                }
            }

            return fallbackY;
        }

        /// <summary>
        /// Pure-C# procedural foundation skirt & seabed piling generator.
        /// Stacks stone_wall_4x2 / blackmarble_2x2x2 / wood_pole_log_4 columns beneath outer perimeter
        /// arena columns downward to groundY - 2.0f so slopes never expose floating edges.
        /// </summary>
        public static List<BlueprintPieceDef> ComputeFoundationSkirtPieces(
            ArenaDefinition? arena,
            float originX,
            float originY,
            float originZ,
            Func<float, float, float> sampleGroundHeight,
            bool isOceanFjord)
        {
            var result = new List<BlueprintPieceDef>();
            if (arena == null || arena.Pieces.Count == 0 || sampleGroundHeight == null)
            {
                return result;
            }

            ArenaBiomeTargetSpec spec = GetBiomeSpecForArena(arena.Name);
            string skirtPrefab = isOceanFjord ? "wood_pole_log_4" : spec.FoundationPrefab;
            float stepY = isOceanFjord ? 4.0f : Math.Max(1.0f, spec.FoundationStepY);
            const float cellSize = 4.0f;

            var lowestByCell = new Dictionary<(int gx, int gz), (float x, float y, float z)>();
            for (int i = 0; i < arena.Pieces.Count; i++)
            {
                BlueprintPieceDef p = arena.Pieces[i];
                if (p == null) continue;
                if (!string.IsNullOrEmpty(p.AdditionalInfo) &&
                    p.AdditionalInfo.StartsWith("trapdoor", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                int gx = (int)Math.Round(p.PosX / cellSize);
                int gz = (int)Math.Round(p.PosZ / cellSize);
                var cell = (gx, gz);
                if (!lowestByCell.TryGetValue(cell, out var cur) || p.PosY < cur.y)
                {
                    lowestByCell[cell] = (gx * cellSize, p.PosY, gz * cellSize);
                }
            }

            foreach (KeyValuePair<(int gx, int gz), (float x, float y, float z)> kv in lowestByCell)
            {
                (int gx, int gz) = kv.Key;
                bool isPerimeter =
                    !lowestByCell.ContainsKey((gx + 1, gz)) ||
                    !lowestByCell.ContainsKey((gx - 1, gz)) ||
                    !lowestByCell.ContainsKey((gx, gz + 1)) ||
                    !lowestByCell.ContainsKey((gx, gz - 1));

                if (!isPerimeter)
                {
                    continue;
                }

                (float rx, float topRelY, float rz) = kv.Value;
                float worldX = originX + rx;
                float worldZ = originZ + rz;
                float groundY = sampleGroundHeight(worldX, worldZ);
                float targetBottomWorldY = isOceanFjord
                    ? Math.Min(groundY, DefaultWaterLevelY - 4f) - 2.0f
                    : groundY - 2.0f;

                float topWorldY = originY + topRelY;
                if (topWorldY <= targetBottomWorldY + 0.25f)
                {
                    continue;
                }

                // Orient horizontal walls tangent to perimeter where applicable.
                bool northSouthWall = !lowestByCell.ContainsKey((gx + 1, gz)) || !lowestByCell.ContainsKey((gx - 1, gz));
                float rotY = (!isOceanFjord && northSouthWall) ? 0.70710677f : 0f;
                float rotW = (!isOceanFjord && northSouthWall) ? 0.70710677f : 1f;

                float curWorldY = topWorldY - stepY;
                int segments = 0;
                while (curWorldY + stepY * 0.5f >= targetBottomWorldY && segments < MaxSkirtSegmentsPerColumn)
                {
                    result.Add(new BlueprintPieceDef
                    {
                        Prefab = skirtPrefab,
                        Category = "FoundationSkirt",
                        PosX = rx,
                        PosY = curWorldY - originY,
                        PosZ = rz,
                        RotX = 0f,
                        RotY = rotY,
                        RotZ = 0f,
                        RotW = rotW,
                        AdditionalInfo = string.Empty,
                        ScaleX = 1f,
                        ScaleY = 1f,
                        ScaleZ = 1f
                    });

                    curWorldY -= stepY;
                    segments++;
                }
            }

            return result;
        }

        /// <summary>
        /// Pure-C# generator for enclosed stone kill shafts + piece_sharpstakes floors directly beneath
        /// TrapdoorDrop openings on grounded maps so victims fall into a lethal enclosed spike pit.
        /// </summary>
        public static List<BlueprintPieceDef> ComputeTrapdoorShaftPieces(
            ArenaDefinition? arena,
            float originX,
            float originY,
            float originZ,
            Func<float, float, float> sampleGroundHeight)
        {
            var result = new List<BlueprintPieceDef>();
            if (arena == null || arena.Pieces.Count == 0 || sampleGroundHeight == null)
            {
                return result;
            }

            var groups = new Dictionary<string, List<BlueprintPieceDef>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < arena.Pieces.Count; i++)
            {
                BlueprintPieceDef p = arena.Pieces[i];
                if (p == null || string.IsNullOrWhiteSpace(p.AdditionalInfo))
                {
                    continue;
                }

                string tag = p.AdditionalInfo.Trim();
                if (!tag.StartsWith("trapdoor", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!groups.TryGetValue(tag, out List<BlueprintPieceDef>? list))
                {
                    list = new List<BlueprintPieceDef>();
                    groups[tag] = list;
                }

                list.Add(p);
            }

            foreach (List<BlueprintPieceDef> trapPieces in groups.Values)
            {
                if (trapPieces.Count == 0) continue;

                float minX = float.PositiveInfinity;
                float maxX = float.NegativeInfinity;
                float minZ = float.PositiveInfinity;
                float maxZ = float.NegativeInfinity;
                float trapRelY = trapPieces[0].PosY;

                for (int i = 0; i < trapPieces.Count; i++)
                {
                    BlueprintPieceDef p = trapPieces[i];
                    if (p.PosX < minX) minX = p.PosX;
                    if (p.PosX > maxX) maxX = p.PosX;
                    if (p.PosZ < minZ) minZ = p.PosZ;
                    if (p.PosZ > maxZ) maxZ = p.PosZ;
                    if (p.PosY < trapRelY) trapRelY = p.PosY;
                }

                float centerRelX = (minX + maxX) * 0.5f;
                float centerRelZ = (minZ + maxZ) * 0.5f;
                float groundY = sampleGroundHeight(originX + centerRelX, originZ + centerRelZ);
                float shaftFloorWorldY = Math.Min(originY + trapRelY - 3.8f, groundY + 0.15f);
                float shaftFloorRelY = Math.Max(trapRelY - 8.0f, shaftFloorWorldY - originY);

                float wallMinX = minX - 1.2f;
                float wallMaxX = maxX + 1.2f;
                float wallMinZ = minZ - 1.2f;
                float wallMaxZ = maxZ + 1.2f;

                // Stack enclosing stone shaft walls from trapRelY - 2f down to shaftFloorRelY
                for (float wy = trapRelY - 2.0f; wy >= shaftFloorRelY - 0.5f; wy -= 2.0f)
                {
                    for (float x = wallMinX; x <= wallMaxX + 0.1f; x += 2.0f)
                    {
                        result.Add(CreateStaticPiece("stone_wall_2x1", x, wy, wallMinZ, 0f));
                        result.Add(CreateStaticPiece("stone_wall_2x1", x, wy, wallMaxZ, 0f));
                    }

                    for (float z = wallMinZ + 2.0f; z <= wallMaxZ - 1.9f; z += 2.0f)
                    {
                        result.Add(CreateStaticPiece("stone_wall_2x1", wallMinX, wy, z, 90f));
                        result.Add(CreateStaticPiece("stone_wall_2x1", wallMaxX, wy, z, 90f));
                    }
                }

                // Line the shaft floor with sharp stakes
                for (float x = minX; x <= maxX + 0.1f; x += 2.0f)
                {
                    for (float z = minZ; z <= maxZ + 0.1f; z += 2.0f)
                    {
                        result.Add(CreateStaticPiece("piece_sharpstakes", x, shaftFloorRelY, z, 0f));
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// Pure-C# generator for non-persistent exterior stone_stair flights descending from
        /// grounded citadel perimeter entrances down to terrain GetGroundHeight.
        /// </summary>
        public static List<BlueprintPieceDef> ComputeExteriorEntranceStairPieces(
            ArenaDefinition? arena,
            float originX,
            float originY,
            float originZ,
            Func<float, float, float> sampleGroundHeight)
        {
            var result = new List<BlueprintPieceDef>();
            if (arena == null || arena.Pieces.Count == 0 || sampleGroundHeight == null)
            {
                return result;
            }

            ComputeFootprintBounds(arena, out float minX, out float maxX, out float minZ, out float maxZ);
            float midX = (minX + maxX) * 0.5f;
            float midZ = (minZ + maxZ) * 0.5f;

            // Collect up to 1 perimeter door per cardinal side (South/North/West/East),
            // falling back to the cardinal midpoint at relY = 0f so every citadel has walkable exterior steps.
            var entrances = new List<(float x, float y, float z, float dirX, float dirZ, float yaw)>(4);
            bool hasSouth = false, hasNorth = false, hasWest = false, hasEast = false;

            for (int i = 0; i < arena.Pieces.Count; i++)
            {
                BlueprintPieceDef p = arena.Pieces[i];
                if (p == null || string.IsNullOrWhiteSpace(p.Prefab)) continue;
                if (!string.IsNullOrEmpty(p.AdditionalInfo) &&
                    p.AdditionalInfo.IndexOf("tester", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                bool isDoor =
                    string.Equals(p.Prefab, "wood_door", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.Prefab, "iron_gate", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.Prefab, "darkwood_gate", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.Prefab, "wood_gate", StringComparison.OrdinalIgnoreCase);
                if (!isDoor || p.PosY < -0.5f || p.PosY > 2.5f)
                {
                    continue;
                }

                if (!hasSouth && Math.Abs(p.PosZ - minZ) <= 3.5f)
                {
                    hasSouth = true;
                    entrances.Add((p.PosX, p.PosY, minZ, 0f, -1f, 0f));
                }
                else if (!hasNorth && Math.Abs(p.PosZ - maxZ) <= 3.5f)
                {
                    hasNorth = true;
                    entrances.Add((p.PosX, p.PosY, maxZ, 0f, 1f, 180f));
                }
                else if (!hasWest && Math.Abs(p.PosX - minX) <= 3.5f)
                {
                    hasWest = true;
                    entrances.Add((minX, p.PosY, p.PosZ, -1f, 0f, 90f));
                }
                else if (!hasEast && Math.Abs(p.PosX - maxX) <= 3.5f)
                {
                    hasEast = true;
                    entrances.Add((maxX, p.PosY, p.PosZ, 1f, 0f, 270f));
                }
            }

            if (!hasSouth) entrances.Add((midX, 0f, minZ, 0f, -1f, 0f));
            if (!hasNorth) entrances.Add((midX, 0f, maxZ, 0f, 1f, 180f));
            if (!hasWest) entrances.Add((minX, 0f, midZ, -1f, 0f, 90f));
            if (!hasEast) entrances.Add((maxX, 0f, midZ, 1f, 0f, 270f));

            const float stepHoriz = 2.0f;
            const float stepVert = 1.0f;
            const int maxStepsPerFlight = 12;

            for (int e = 0; e < entrances.Count; e++)
            {
                var ent = entrances[e];
                for (int step = 1; step <= maxStepsPerFlight; step++)
                {
                    float rx = ent.x + ent.dirX * (stepHoriz * step);
                    float rz = ent.z + ent.dirZ * (stepHoriz * step);
                    float curWorldY = originY + ent.y - (stepVert * step);
                    float groundY = sampleGroundHeight(originX + rx, originZ + rz);

                    if (curWorldY <= groundY - 0.85f)
                    {
                        break;
                    }

                    result.Add(CreateStaticPiece("stone_stair", rx, curWorldY - originY, rz, ent.yaw));
                }
            }

            return result;
        }

        /// <summary>
        /// Pure-C# outdoor village square selector for the portable Runic Traitor Tester Shrine.
        /// Samples 8 candidate offsets around (originX, originZ) — 0m center + 7 ring offsets at 8m–14m —
        /// and picks the flattest unobstructed open-sky dry spot (no overhead Piece/roof obstruction,
        /// ground Y >= minDryGroundY [30.8m], minimal local slope).
        /// </summary>
        public static (float RelX, float RelZ, float GroundY) SelectBestOutdoorShrineOffset(
            float originX,
            float originZ,
            Func<float, float, float> sampleGroundHeight,
            Func<float, float, float, bool>? hasOverheadObstruction = null,
            float minDryGroundY = MinOutdoorShrineDryGroundY)
        {
            if (sampleGroundHeight == null)
            {
                throw new ArgumentNullException(nameof(sampleGroundHeight));
            }

            const float slopeProbeRadius = 2.5f;
            float bestScore = float.NegativeInfinity;
            float bestRelX = 0f;
            float bestRelZ = 0f;
            float bestGroundY = minDryGroundY;
            bool hasBest = false;

            for (int i = 0; i < OutdoorShrineCandidateOffsets.Length; i++)
            {
                (float rx, float rz) = OutdoorShrineCandidateOffsets[i];
                float wx = originX + rx;
                float wz = originZ + rz;

                float centerY = sampleGroundHeight(wx, wz);
                if (float.IsNaN(centerY) || float.IsInfinity(centerY))
                {
                    continue;
                }

                float hEast = sampleGroundHeight(wx + slopeProbeRadius, wz);
                float hWest = sampleGroundHeight(wx - slopeProbeRadius, wz);
                float hNorth = sampleGroundHeight(wx, wz + slopeProbeRadius);
                float hSouth = sampleGroundHeight(wx, wz - slopeProbeRadius);

                float minH = centerY;
                float maxH = centerY;
                if (!float.IsNaN(hEast) && !float.IsInfinity(hEast))
                {
                    if (hEast < minH) minH = hEast;
                    if (hEast > maxH) maxH = hEast;
                }
                if (!float.IsNaN(hWest) && !float.IsInfinity(hWest))
                {
                    if (hWest < minH) minH = hWest;
                    if (hWest > maxH) maxH = hWest;
                }
                if (!float.IsNaN(hNorth) && !float.IsInfinity(hNorth))
                {
                    if (hNorth < minH) minH = hNorth;
                    if (hNorth > maxH) maxH = hNorth;
                }
                if (!float.IsNaN(hSouth) && !float.IsInfinity(hSouth))
                {
                    if (hSouth < minH) minH = hSouth;
                    if (hSouth > maxH) maxH = hSouth;
                }

                float slopeSpan = Math.Max(0f, maxH - minH);
                bool isDry = centerY >= minDryGroundY && minH >= (minDryGroundY - 0.35f);
                bool obstructed = hasOverheadObstruction != null && hasOverheadObstruction(wx, centerY, wz);
                float dist = (float)Math.Sqrt(rx * rx + rz * rz);

                float tierScore;
                if (!obstructed && isDry)
                {
                    tierScore = 1000f;
                }
                else if (!obstructed)
                {
                    tierScore = 200f - Math.Max(0f, minDryGroundY - centerY) * 40f;
                }
                else if (isDry)
                {
                    tierScore = 0f;
                }
                else
                {
                    tierScore = -500f - Math.Max(0f, minDryGroundY - centerY) * 40f;
                }

                float score = tierScore - (slopeSpan * 25f) - (dist * 0.25f);
                if (!hasBest || score > bestScore)
                {
                    hasBest = true;
                    bestScore = score;
                    bestRelX = rx;
                    bestRelZ = rz;
                    bestGroundY = centerY;
                }
            }

            if (!hasBest)
            {
                return (0f, 0f, Math.Max(minDryGroundY, sampleGroundHeight(originX, originZ)));
            }

            return (bestRelX, bestRelZ, bestGroundY);
        }

        /// <summary>
        /// Pure-C# procedural Open-World arena builder for OpenWorldHere, OpenWorldRealVillage,
        /// OpenWorldMeadowsVillage, and OpenWorldForestOutpost:
        /// - Auto-seeds >= 20 grounded/indoor player spawns (>= 3m apart, >= waterLevel + 0.6f)
        /// - Auto-seeds >= 36 weapon + ammo loot markers on terrain + solid-floor raycasts
        /// - Spawns a compact non-persistent Runic Traitor Tester Shrine on the flattest open-sky outdoor square
        /// - Spawns lightweight terrain-snapped cover for OpenWorldMeadowsVillage and OpenWorldForestOutpost
        /// </summary>
        public static ArenaDefinition BuildProceduralOpenWorldArena(
            string arenaName,
            float originX,
            float originY,
            float originZ,
            float boundaryRadius,
            Func<float, float, float> sampleGroundHeight,
            Func<float, float, float, float?>? raycastSurfaceY = null,
            float waterLevel = DefaultWaterLevelY,
            Func<float, float, float, bool>? hasOverheadObstruction = null)
        {
            string resolvedName = string.IsNullOrWhiteSpace(arenaName) ? OpenWorldHere : arenaName.Trim();
            float radius = Math.Max(MinOpenWorldBoundaryRadius, Math.Min(MaxOpenWorldBoundaryRadius, boundaryRadius));
            float minSafeY = waterLevel + 0.6f;

            var def = new ArenaDefinition { Name = resolvedName };

            float SampleSurfaceWorldY(float wx, float wz)
            {
                float gh = sampleGroundHeight(wx, wz);
                if (raycastSurfaceY != null)
                {
                    float? rayY = raycastSurfaceY(wx, gh + 18f, wz);
                    if (rayY.HasValue && !float.IsNaN(rayY.Value) && !float.IsInfinity(rayY.Value) && rayY.Value >= minSafeY)
                    {
                        return rayY.Value;
                    }
                }

                return gh;
            }

            // 1. Compact non-persistent Runic Traitor Tester Shrine placed at the flattest unobstructed outdoor spot
            float minDryShrineY = Math.Max(MinOutdoorShrineDryGroundY, minSafeY);
            (float shrineRelX, float shrineRelZ, float shrineGroundY) = SelectBestOutdoorShrineOffset(
                originX,
                originZ,
                sampleGroundHeight,
                hasOverheadObstruction,
                minDryShrineY);
            float shrineRelY = Math.Max(minSafeY, shrineGroundY) - originY;

            def.Pieces.Add(CreateStaticPiece("stone_floor_2x2", shrineRelX, shrineRelY, shrineRelZ, 0f));
            def.Pieces.Add(CreateStaticPiece("stone_floor_2x2", shrineRelX + 2f, shrineRelY, shrineRelZ, 0f));
            def.Pieces.Add(CreateStaticPiece("stone_wall_2x1", shrineRelX - 1f, shrineRelY, shrineRelZ, 90f));
            def.Pieces.Add(CreateStaticPiece("stone_wall_2x1", shrineRelX + 3f, shrineRelY, shrineRelZ, 90f));
            def.Pieces.Add(CreateStaticPiece("stone_wall_2x1", shrineRelX + 1f, shrineRelY, shrineRelZ - 1.5f, 0f));
            def.Pieces.Add(CreateStaticPiece("stone_wall_2x1", shrineRelX - 1f, shrineRelY + 1.5f, shrineRelZ, 90f));
            def.Pieces.Add(CreateStaticPiece("stone_wall_2x1", shrineRelX + 3f, shrineRelY + 1.5f, shrineRelZ, 90f));
            def.Pieces.Add(CreateStaticPiece("stone_wall_2x1", shrineRelX + 1f, shrineRelY + 1.5f, shrineRelZ - 1.5f, 0f));
            def.Pieces.Add(CreateStaticPiece("iron_gate", shrineRelX + 1f, shrineRelY, shrineRelZ + 1.5f, 0f, "tester_gate"));
            def.Pieces.Add(CreateStaticPiece("piece_dvergr_wall_lantern", shrineRelX, shrineRelY + 2.4f, shrineRelZ + 1.4f, 0f, "tester_lantern"));
            def.Pieces.Add(CreateStaticPiece("piece_dvergr_wall_lantern", shrineRelX + 2f, shrineRelY + 2.4f, shrineRelZ + 1.4f, 0f, "tester_lantern"));

            def.Testers.Add(new TesterEntityDef
            {
                Id = "tester_1",
                X = shrineRelX + 1f,
                Y = shrineRelY + 0.5f,
                Z = shrineRelZ,
                Yaw = 180f,
                Radius = 2.2f,
                CooldownSeconds = 30f
            });

            def.TraitorButtons.Add(new TraitorButtonDef
            {
                ButtonId = 1,
                Label = "Sabotage Runic Shrine",
                Action = TraitorButtonAction.SabotageTester,
                PosX = shrineRelX + 3.4f,
                PosY = shrineRelY + 1.2f,
                PosZ = shrineRelZ - 1.2f,
                CooldownSeconds = 45f,
                ActivationRange = 4.0f,
                TargetTag = "tester_lantern"
            });

            // 2. Lightweight non-persistent terrain cover for Meadows Village & Forest Outpost
            bool isMeadowsVillage = string.Equals(resolvedName, OpenWorldMeadowsVillage, StringComparison.OrdinalIgnoreCase);
            bool isForestOutpost = string.Equals(resolvedName, OpenWorldForestOutpost, StringComparison.OrdinalIgnoreCase);
            if (isMeadowsVillage || isForestOutpost)
            {
                AddOpenWorldCoverPieces(def, isForestOutpost, originX, originY, originZ, sampleGroundHeight, minSafeY);
            }

            // 3. Auto-seed >= 20 grounded/indoor player spawns (>= 3.0m apart, >= waterLevel + 0.6f)
            const int targetSpawns = 24;
            const float minSpawnSeparationSq = 3.2f * 3.2f;
            float goldenAngle = 2.39996323f;

            for (int attempt = 0; attempt < 220 && def.PlayerSpawns.Count < targetSpawns; attempt++)
            {
                float frac = (attempt + 1f) / 110f;
                float r = radius * (0.14f + 0.72f * (float)Math.Sqrt(frac % 1.0f));
                float angle = attempt * goldenAngle;
                float rx = (float)Math.Cos(angle) * r;
                float rz = (float)Math.Sin(angle) * r;

                // Keep spawns outside the tester shrine booth itself
                if (Math.Abs(rx - (shrineRelX + 1f)) < 3.2f && Math.Abs(rz - shrineRelZ) < 3.2f)
                {
                    continue;
                }

                float surfY = SampleSurfaceWorldY(originX + rx, originZ + rz);
                if (surfY < minSafeY)
                {
                    continue;
                }

                float ry = (surfY - originY) + 0.45f;
                bool tooClose = false;
                for (int i = 0; i < def.PlayerSpawns.Count; i++)
                {
                    ArenaSpawnDef existing = def.PlayerSpawns[i];
                    float dx = existing.X - rx;
                    float dz = existing.Z - rz;
                    if (dx * dx + dz * dz < minSpawnSeparationSq)
                    {
                        tooClose = true;
                        break;
                    }
                }

                if (tooClose)
                {
                    continue;
                }

                float yawToCenter = (float)(Math.Atan2(-rx, -rz) * (180.0 / Math.PI));
                def.PlayerSpawns.Add(new ArenaSpawnDef
                {
                    X = rx,
                    Y = ry,
                    Z = rz,
                    Yaw = yawToCenter
                });
            }

            // Guarantee >= 20 spawns even on tight islands/peninsulas by filling near valid dry center ring
            for (int fallbackIdx = 0; def.PlayerSpawns.Count < 20 && fallbackIdx < 48; fallbackIdx++)
            {
                float ang = fallbackIdx * (float)(Math.PI * 2.0 / 24.0);
                float r = 8f + (fallbackIdx / 24) * 5f;
                float rx = (float)Math.Cos(ang) * r;
                float rz = (float)Math.Sin(ang) * r;
                float surfY = Math.Max(minSafeY, SampleSurfaceWorldY(originX + rx, originZ + rz));
                float ry = (surfY - originY) + 0.45f;
                def.PlayerSpawns.Add(new ArenaSpawnDef
                {
                    X = rx,
                    Y = ry,
                    Z = rz,
                    Yaw = (float)(Math.Atan2(-rx, -rz) * (180.0 / Math.PI))
                });
            }

            // 4. Auto-seed >= 36 weapon + ammo loot markers (>= 22 weapons, >= 16 ammo)
            const int targetWeapons = 22;
            const int targetAmmo = 16;
            for (int attempt = 0; attempt < 260 && (def.WeaponSpawns.Count < targetWeapons || def.AmmoSpawns.Count < targetAmmo); attempt++)
            {
                float frac = (attempt + 3.5f) / 130f;
                float r = radius * (0.10f + 0.78f * (float)Math.Sqrt(frac % 1.0f));
                float angle = attempt * goldenAngle + 0.65f;
                float rx = (float)Math.Cos(angle) * r;
                float rz = (float)Math.Sin(angle) * r;

                float surfY = SampleSurfaceWorldY(originX + rx, originZ + rz);
                if (surfY < minSafeY)
                {
                    continue;
                }

                float ry = (surfY - originY) + 0.55f;
                bool placeWeapon = def.WeaponSpawns.Count < targetWeapons &&
                                   (attempt % 2 == 0 || def.AmmoSpawns.Count >= targetAmmo);
                if (placeWeapon)
                {
                    float weight = (r < radius * 0.35f) ? 1.5f : 1.0f;
                    def.WeaponSpawns.Add(new LootMarkerDef { X = rx, Y = ry, Z = rz, Weight = weight });
                }
                else if (def.AmmoSpawns.Count < targetAmmo)
                {
                    def.AmmoSpawns.Add(new LootMarkerDef { X = rx, Y = ry, Z = rz, Weight = 1.0f });
                }
            }

            // Guarantee >= 36 total loot markers even on extreme terrain
            int fillIdx = 0;
            while (def.WeaponSpawns.Count < targetWeapons)
            {
                float ang = fillIdx * 0.5f;
                float rx = (float)Math.Cos(ang) * 10f;
                float rz = (float)Math.Sin(ang) * 10f;
                float surfY = Math.Max(minSafeY, SampleSurfaceWorldY(originX + rx, originZ + rz));
                def.WeaponSpawns.Add(new LootMarkerDef { X = rx, Y = (surfY - originY) + 0.55f, Z = rz, Weight = 1.0f });
                fillIdx++;
            }

            while (def.AmmoSpawns.Count < targetAmmo)
            {
                float ang = fillIdx * 0.5f + 0.25f;
                float rx = (float)Math.Cos(ang) * 14f;
                float rz = (float)Math.Sin(ang) * 14f;
                float surfY = Math.Max(minSafeY, SampleSurfaceWorldY(originX + rx, originZ + rz));
                def.AmmoSpawns.Add(new LootMarkerDef { X = rx, Y = (surfY - originY) + 0.55f, Z = rz, Weight = 1.0f });
                fillIdx++;
            }

            return def;
        }

        public static void ComputeFootprintBounds(
            ArenaDefinition? arena,
            out float minX,
            out float maxX,
            out float minZ,
            out float maxZ)
        {
            if (arena == null || arena.Pieces.Count == 0)
            {
                minX = -38f;
                maxX = 38f;
                minZ = -38f;
                maxZ = 38f;
                return;
            }

            minX = float.PositiveInfinity;
            maxX = float.NegativeInfinity;
            minZ = float.PositiveInfinity;
            maxZ = float.NegativeInfinity;

            for (int i = 0; i < arena.Pieces.Count; i++)
            {
                BlueprintPieceDef p = arena.Pieces[i];
                if (p == null) continue;
                if (p.PosX < minX) minX = p.PosX;
                if (p.PosX > maxX) maxX = p.PosX;
                if (p.PosZ < minZ) minZ = p.PosZ;
                if (p.PosZ > maxZ) maxZ = p.PosZ;
            }

            if (float.IsInfinity(minX))
            {
                minX = -38f;
                maxX = 38f;
                minZ = -38f;
                maxZ = 38f;
            }
        }

        private static void AddOpenWorldCoverPieces(
            ArenaDefinition def,
            bool isForestOutpost,
            float originX,
            float originY,
            float originZ,
            Func<float, float, float> sampleGroundHeight,
            float minSafeY)
        {
            float GroundRelY(float rx, float rz)
            {
                float g = sampleGroundHeight(originX + rx, originZ + rz);
                return Math.Max(minSafeY, g) - originY;
            }

            // Central gathering campfire
            def.Pieces.Add(CreateStaticPiece("fire_pit", -2f, GroundRelY(-2f, 0f), 0f, 0f));

            // 4 market stalls / tactical barricades in cardinal quadrants
            float[] stallAngles = { 35f, 125f, 215f, 305f };
            for (int i = 0; i < stallAngles.Length; i++)
            {
                float rad = stallAngles[i] * (float)(Math.PI / 180.0);
                float sx = (float)Math.Cos(rad) * 16f;
                float sz = (float)Math.Sin(rad) * 16f;
                float sy = GroundRelY(sx, sz);
                float yaw = stallAngles[i] + 90f;

                def.Pieces.Add(CreateStaticPiece(isForestOutpost ? "stone_wall_4x2" : "wood_wall_half", sx, sy, sz, yaw));
                def.Pieces.Add(CreateStaticPiece("piece_table", sx + 1.4f, GroundRelY(sx + 1.4f, sz), sz, yaw));
                def.Pieces.Add(CreateStaticPiece("piece_dvergr_pole", sx - 1.6f, GroundRelY(sx - 1.6f, sz), sz, 0f));
            }

            // Low perimeter stone/timber cover walls at ~28m radius
            for (int i = 0; i < 6; i++)
            {
                float rad = (i * 60f + 15f) * (float)(Math.PI / 180.0);
                float wx = (float)Math.Cos(rad) * 28f;
                float wz = (float)Math.Sin(rad) * 28f;
                float wy = GroundRelY(wx, wz);
                float yaw = i * 60f + 105f;
                def.Pieces.Add(CreateStaticPiece(isForestOutpost ? "stone_wall_4x2" : "stone_wall_2x1", wx, wy, wz, yaw));
            }

            // Compact lookout watchtower at (-18m, +12m)
            float tx = -18f;
            float tz = 12f;
            float ty = GroundRelY(tx, tz);
            def.Pieces.Add(CreateStaticPiece("wood_floor", tx, ty + 0.1f, tz, 0f));
            def.Pieces.Add(CreateStaticPiece("wood_pole2", tx - 1f, ty, tz - 1f, 0f));
            def.Pieces.Add(CreateStaticPiece("wood_pole2", tx + 1f, ty, tz - 1f, 0f));
            def.Pieces.Add(CreateStaticPiece("wood_pole2", tx - 1f, ty, tz + 1f, 0f));
            def.Pieces.Add(CreateStaticPiece("wood_pole2", tx + 1f, ty, tz + 1f, 0f));
            def.Pieces.Add(CreateStaticPiece("wood_floor", tx, ty + 2.2f, tz, 0f));
            def.Pieces.Add(CreateStaticPiece("wood_stair", tx + 2f, ty + 0.2f, tz, 90f));
        }

        private static BlueprintPieceDef CreateStaticPiece(
            string prefab,
            float relX,
            float relY,
            float relZ,
            float yawDegrees,
            string additionalInfo = "")
        {
            double halfRad = yawDegrees * (Math.PI / 360.0);
            return new BlueprintPieceDef
            {
                Prefab = prefab,
                Category = "GroundedProcedural",
                PosX = relX,
                PosY = relY,
                PosZ = relZ,
                RotX = 0f,
                RotY = (float)Math.Sin(halfRad),
                RotZ = 0f,
                RotW = (float)Math.Cos(halfRad),
                AdditionalInfo = additionalInfo,
                ScaleX = 1f,
                ScaleY = 1f,
                ScaleZ = 1f
            };
        }

        private static int CountCoastalCliffHits(Func<float, float, float> sampleHeight, float cx, float cz)
        {
            int hits = 0;
            float[] radii = { OceanFjordCliffMinRadius, 190f, OceanFjordCliffMaxRadius };
            for (int r = 0; r < radii.Length; r++)
            {
                float rad = radii[r];
                for (int a = 0; a < 12; a++)
                {
                    if (sampleHeight(cx + Cos12[a] * rad, cz + Sin12[a] * rad) >= OceanFjordCliffMinHeight)
                    {
                        hits++;
                    }
                }
            }

            return hits;
        }

        private static bool HasNearbyWater(
            Func<float, float, float> sampleHeight,
            float cx,
            float cz,
            float minR,
            float maxR)
        {
            float midR = (minR + maxR) * 0.5f;
            float[] radii = { minR, midR, maxR };
            for (int r = 0; r < radii.Length; r++)
            {
                float rad = radii[r];
                for (int a = 0; a < 12; a += 2)
                {
                    if (sampleHeight(cx + Cos12[a] * rad, cz + Sin12[a] * rad) < DefaultWaterLevelY - 0.5f)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsNearAnyPrivateArea(
            float x,
            float z,
            IReadOnlyList<(float x, float z)>? privateAreas,
            float exclRadiusSq)
        {
            if (privateAreas == null || privateAreas.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < privateAreas.Count; i++)
            {
                float dx = x - privateAreas[i].x;
                float dz = z - privateAreas[i].z;
                if (dx * dx + dz * dz < exclRadiusSq)
                {
                    return true;
                }
            }

            return false;
        }

        private static float ComputeDeterministicSaltOffset(string? arenaName, float step)
        {
            if (string.IsNullOrEmpty(arenaName))
            {
                return 0f;
            }

            unchecked
            {
                uint hash = 2166136261u;
                for (int i = 0; i < arenaName!.Length; i++)
                {
                    hash ^= char.ToLowerInvariant(arenaName[i]);
                    hash *= 16777619u;
                }

                return (hash % 4u) * (step * 0.25f);
            }
        }

        /// <summary>
        /// Live Valheim 1.0 check returning true when (worldX, worldZ) has zero player PrivateArea wards
        /// within exclusionRadiusMeters (default 150m). Call throttled, never per-frame in OnGUI.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool IsPositionWardClearLive(
            float worldX,
            float worldZ,
            float exclusionRadiusMeters = RealVillagePrivateAreaExclusionRadiusMeters)
        {
            float radius = Math.Max(0f, exclusionRadiusMeters);
            float exclSq = radius * radius;
            List<(float x, float z)> privateAreas = CollectPrivateAreaPositionsLive();
            return !IsNearAnyPrivateArea(worldX, worldZ, privateAreas, exclSq);
        }

        /// <summary>
        /// Live Valheim 1.0 biome display name sampler for a player position.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string SampleLivePlayerBiomeName(Player? player)
        {
            if (player == null)
            {
                return "Unknown";
            }

            Heightmap.Biome biome = player.GetCurrentBiome();
            if (biome == Heightmap.Biome.None && WorldGenerator.instance != null)
            {
                biome = WorldGenerator.instance.GetBiome(player.transform.position);
            }

            return biome switch
            {
                Heightmap.Biome.Meadows => "Meadows",
                Heightmap.Biome.BlackForest => "Black Forest",
                Heightmap.Biome.Swamp => "Swamp",
                Heightmap.Biome.Mountain => "Mountain",
                Heightmap.Biome.Plains => "Plains",
                Heightmap.Biome.Mistlands => "Mistlands",
                Heightmap.Biome.DeepNorth => "Deep North",
                Heightmap.Biome.AshLands => "Ashlands",
                Heightmap.Biome.Ocean => "Ocean",
                _ => "Unknown"
            };
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<(float x, float z)> CollectPrivateAreaPositionsLive()
        {
            var areas = new List<(float x, float z)>();

            if (PrivateArea.m_allAreas != null)
            {
                for (int i = 0; i < PrivateArea.m_allAreas.Count; i++)
                {
                    PrivateArea pa = PrivateArea.m_allAreas[i];
                    if (pa != null)
                    {
                        Vector3 p = pa.transform.position;
                        areas.Add((p.x, p.z));
                    }
                }
            }

            if (ZDOMan.instance != null)
            {
                foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
                {
                    if (zdo == null || !zdo.IsValid()) continue;
                    if (ZDOMan.instance.m_deadZDOs.ContainsKey(zdo.m_uid)) continue;
                    if (zdo.GetPrefab() != ValheimHashCache.PrivateAreaPrefabHash) continue;

                    Vector3 p = zdo.GetPosition();
                    areas.Add((p.x, p.z));
                }
            }

            return areas;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GroundedBiomeKind ConvertValheimBiome(Heightmap.Biome biome)
        {
            return biome switch
            {
                Heightmap.Biome.Meadows => GroundedBiomeKind.Meadows,
                Heightmap.Biome.BlackForest => GroundedBiomeKind.BlackForest,
                Heightmap.Biome.Swamp => GroundedBiomeKind.Swamp,
                Heightmap.Biome.Mountain => GroundedBiomeKind.Mountain,
                Heightmap.Biome.Plains => GroundedBiomeKind.Plains,
                Heightmap.Biome.Mistlands => GroundedBiomeKind.Mistlands,
                Heightmap.Biome.DeepNorth => GroundedBiomeKind.DeepNorth,
                Heightmap.Biome.AshLands => GroundedBiomeKind.AshLands,
                Heightmap.Biome.Ocean => GroundedBiomeKind.Ocean,
                _ => GroundedBiomeKind.None
            };
        }

        private static float[] BuildTrigTable(int count, bool isSin)
        {
            var table = new float[count];
            double step = (Math.PI * 2.0) / count;
            for (int i = 0; i < count; i++)
            {
                table[i] = (float)(isSin ? Math.Sin(i * step) : Math.Cos(i * step));
            }

            return table;
        }
    }
}
