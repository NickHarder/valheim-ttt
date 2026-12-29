using HarmonyLib;
using ValheimTTT.Config;

namespace ValheimTTT.Combat
{
    /// <summary>
    /// Blocks vanilla Minimap.UpdateExplore while a ValheimTTT session is active so
    /// teleporting to the SW Sky Arena (-4096, -4096) or NE Holding Room (5504, 5504)
    /// never permanently paints fog-of-war reveals onto a player's survival world map.
    /// </summary>
    [HarmonyPatch(typeof(Minimap), nameof(Minimap.UpdateExplore), new[] { typeof(float), typeof(Player) })]
    public static class MinimapExploreGuardPatches
    {
        [HarmonyPrefix]
        private static bool Prefix()
        {
            return !TttSessionGate.IsActiveSession;
        }
    }
}
