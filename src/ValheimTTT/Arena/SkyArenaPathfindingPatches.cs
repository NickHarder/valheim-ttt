using HarmonyLib;
using UnityEngine;
using ValheimTTT.Config;
using ValheimTTT.Core;

namespace ValheimTTT.Arena
{
    /// <summary>
    /// Unlocks Valheim 1.0 Recast NavMesh baking for the Y = 5600m ValheimTTT Sky Arena.
    /// Vanilla Pathfinding.GetTilePos centers tiles at Y = 2500m (baking [-500m, +5500m]),
    /// missing Y = 5600m by 100m. Shifting tile center Y to 3000m exclusively within +/-128m
    /// of the active TTT sky arena center while a TTT session is active expands the bake window
    /// to [0m, +6000m] with zero impact on survival-world or sibling-mod quadrants.
    /// </summary>
    [HarmonyPatch(typeof(Pathfinding))]
    public static class SkyArenaPathfindingPatches
    {
        public const float SkyArenaTileCenterY = 3000f;
        public const float SkyArenaAltitudeFloorY = 5400f;
        public const float ActiveArenaHalfExtentXZ = 128f;

        public static Vector3 GetActiveArenaCenter()
        {
            if (SkyArenaManager.Instance.IsArenaLoaded)
            {
                (float cx, float cy, float cz) = SkyArenaManager.Instance.GetArenaCenter();
                return new Vector3(cx, cy, cz);
            }

            if (TttConfig.Instance != null)
            {
                return new Vector3(
                    TttConfig.Instance.ArenaCenterX.Value,
                    TttConfig.Instance.ArenaElevationY.Value,
                    TttConfig.Instance.ArenaCenterZ.Value);
            }

            return new Vector3(
                TttConstants.DefaultArenaCenterX,
                TttConstants.ArenaElevationY,
                TttConstants.DefaultArenaCenterZ);
        }

        public static void PokeArenaNavMesh(Vector3 arenaOrigin)
        {
            Pathfinding? pf = Pathfinding.instance;
            if (pf == null)
            {
                return;
            }

            pf.PokeArea(arenaOrigin, Pathfinding.AgentType.Humanoid);
            pf.PokeArea(arenaOrigin + new Vector3(24f, 0f, 24f), Pathfinding.AgentType.Humanoid);
            pf.PokeArea(arenaOrigin + new Vector3(-24f, 0f, 24f), Pathfinding.AgentType.Humanoid);
            pf.PokeArea(arenaOrigin + new Vector3(24f, 0f, -24f), Pathfinding.AgentType.Humanoid);
            pf.PokeArea(arenaOrigin + new Vector3(-24f, 0f, -24f), Pathfinding.AgentType.Humanoid);
        }

        public static bool ShouldShiftTileCenterForElevation(float activeElevationY)
        {
            return activeElevationY >= SkyArenaAltitudeFloorY;
        }

        [HarmonyPatch(nameof(Pathfinding.GetTilePos), new[] { typeof(Vector3Int) })]
        [HarmonyPostfix]
        private static void GetTilePos_Postfix(ref Vector3 __result)
        {
            if (!TttSessionGate.IsActiveSession)
            {
                return;
            }

            Vector3 origin = GetActiveArenaCenter();
            if (!ShouldShiftTileCenterForElevation(origin.y))
            {
                return;
            }

            if (Mathf.Abs(__result.x - origin.x) <= ActiveArenaHalfExtentXZ &&
                Mathf.Abs(__result.z - origin.z) <= ActiveArenaHalfExtentXZ)
            {
                __result.y = SkyArenaTileCenterY;
            }
        }

        [HarmonyPatch(nameof(Pathfinding.IsUnderTerrain), new[] { typeof(Vector3) })]
        [HarmonyPostfix]
#pragma warning disable Harmony003
        private static void IsUnderTerrain_Postfix([HarmonyArgument(0)] Vector3 p, ref bool __result)
        {
            if (!__result || !TttSessionGate.IsActiveSession || p.y < SkyArenaAltitudeFloorY)
            {
                return;
            }

            Vector3 origin = GetActiveArenaCenter();
            if (!ShouldShiftTileCenterForElevation(origin.y))
            {
                return;
            }

            if (Mathf.Abs(p.x - origin.x) <= ActiveArenaHalfExtentXZ &&
                Mathf.Abs(p.z - origin.z) <= ActiveArenaHalfExtentXZ)
            {
                __result = false;
            }
        }
#pragma warning restore Harmony003
    }
}
