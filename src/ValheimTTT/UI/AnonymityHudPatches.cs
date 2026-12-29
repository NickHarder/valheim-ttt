using System;
using HarmonyLib;
using UnityEngine;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Death;

namespace ValheimTTT.UI
{
    public static class AnonymityHudPatches
    {
        public static int LastEscapeConsumedFrame { get; private set; } = -100;

        private static bool IsEnabled => TttSessionGate.IsActiveOrHeadlessTest;

        public static void MarkEscapeConsumed()
        {
            LastEscapeConsumedFrame = Time.frameCount;
        }

        private static bool IsAnyTttModalOpenOrEscapeConsumed()
        {
            if (BuyMenuModal.IsOpen ||
                CorpseInspectModal.IsOpen ||
                ShopTransactionService.TttArsenalRuntime.IsDefuseModalOpen ||
                TttHostMenuModal.IsOpen ||
                TttQuickCalloutWheel.IsOpen)
            {
                return true;
            }

            int latestEscFrame = Math.Max(
                Math.Max(LastEscapeConsumedFrame, TttHostMenuModal.LastEscapeConsumedFrame),
                Math.Max(BuyMenuModal.LastEscapeConsumedFrame, CorpseInspectModal.LastEscapeConsumedFrame));
            return Time.frameCount - latestEscFrame <= 1;
        }

        [HarmonyPatch(
            typeof(DamageText),
            nameof(DamageText.ShowText),
            new[] { typeof(HitData.DamageModifier), typeof(Vector3), typeof(float), typeof(bool) })]
        public static class DamageTextShowModifierFloatPatch
        {
            private static bool Prefix() => !IsEnabled;
        }

        [HarmonyPatch(
            typeof(DamageText),
            nameof(DamageText.ShowText),
            new[] { typeof(DamageText.TextType), typeof(Vector3), typeof(float), typeof(bool) })]
        public static class DamageTextShowTypeFloatPatch
        {
            private static bool Prefix() => !IsEnabled;
        }

        [HarmonyPatch(
            typeof(DamageText),
            nameof(DamageText.ShowText),
            new[] { typeof(DamageText.TextType), typeof(Vector3), typeof(string), typeof(bool) })]
        public static class DamageTextShowTypeStringPatch
        {
            private static bool Prefix() => !IsEnabled;
        }

        [HarmonyPatch(typeof(Minimap), nameof(Minimap.UpdatePlayerPins), new[] { typeof(float) })]
        public static class MinimapUpdatePlayerPinsPatch
        {
            private static bool Prefix() => !IsEnabled;
        }

        [HarmonyPatch(typeof(Minimap), nameof(Minimap.OnMapLeftClick))]
        public static class MinimapOnMapLeftClickPatch
        {
            private static bool Prefix() => !IsEnabled;
        }

        [HarmonyPatch(typeof(Minimap), nameof(Minimap.OnMapMiddleClick), new[] { typeof(UIInputHandler) })]
        public static class MinimapOnMapMiddleClickPatch
        {
            private static bool Prefix() => !IsEnabled;
        }

        [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.Show), new[] { typeof(Container), typeof(int) })]
        public static class InventoryGuiShowSuppressTabPatch
        {
            private static bool Prefix(Container container)
            {
                if (!IsEnabled || ZNet.instance == null)
                {
                    return true;
                }

                // Suppress Tab opening Inventory so Tab is dedicated to TTT Scoreboard.
                if (container == null && (Input.GetKey(KeyCode.Tab) || Input.GetKeyDown(KeyCode.Tab)))
                {
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.Update))]
        public static class InventoryGuiUpdateTttPatch
        {
            private static void Postfix(InventoryGui __instance)
            {
                if (!IsEnabled || ZNet.instance == null || __instance == null)
                {
                    return;
                }

                // Suppress vanilla crafting panel and tabs in TTT mode.
                if (__instance.m_crafting != null && __instance.m_crafting.gameObject.activeSelf)
                {
                    __instance.m_crafting.gameObject.SetActive(false);
                }

                if (__instance.m_tabCraft != null && __instance.m_tabCraft.gameObject.activeSelf)
                {
                    __instance.m_tabCraft.gameObject.SetActive(false);
                }

                if (__instance.m_tabUpgrade != null && __instance.m_tabUpgrade.gameObject.activeSelf)
                {
                    __instance.m_tabUpgrade.gameObject.SetActive(false);
                }

                // Allow toggling inventory via configured InventoryKey (default "I").
                if (Player.m_localPlayer == null || Player.m_localPlayer.IsDead())
                {
                    return;
                }

                if ((Chat.instance != null && Chat.instance.HasFocus()) ||
                    Console.IsVisible() ||
                    Menu.IsVisible() ||
                    TextInput.IsVisible() ||
                    BuyMenuModal.IsOpen ||
                    CorpseInspectModal.IsOpen ||
                    ShopTransactionService.TttArsenalRuntime.IsDefuseModalOpen ||
                    ScoreboardModal.IsPostSummaryInteractive ||
                    TttHostMenuModal.IsOpen ||
                    TttQuickCalloutWheel.IsOpen)
                {
                    return;
                }

                KeyCode invKey = TttConfig.Instance?.InventoryKeyCode ?? KeyCode.I;
                if (invKey != KeyCode.Tab && Input.GetKeyDown(invKey))
                {
                    if (InventoryGui.IsVisible())
                    {
                        __instance.Hide();
                    }
                    else
                    {
                        __instance.Show(null, 1);
                    }
                }
            }
        }

        [HarmonyPatch(typeof(Menu), nameof(Menu.Show))]
        public static class MenuShowEscapeGuardPatch
        {
            private static bool Prefix()
            {
                int hostEscFrame = Math.Max(LastEscapeConsumedFrame, TttHostMenuModal.LastEscapeConsumedFrame);
                if (TttHostMenuModal.IsOpen || Time.frameCount - hostEscFrame <= 1)
                {
                    return false;
                }

                if (!IsEnabled)
                {
                    return true;
                }

                return !IsAnyTttModalOpenOrEscapeConsumed();
            }
        }

        [HarmonyPatch(typeof(Menu), nameof(Menu.Update))]
        public static class MenuUpdateEscapeGuardPatch
        {
            private static bool Prefix()
            {
                if (TttHostMenuModal.IsOpen && Input.GetKeyDown(KeyCode.Escape))
                {
                    TttHostMenuModal.Close();
                    MarkEscapeConsumed();
                    return false;
                }

                int hostEscFrame = Math.Max(LastEscapeConsumedFrame, TttHostMenuModal.LastEscapeConsumedFrame);
                if (!Menu.IsVisible() && (TttHostMenuModal.IsOpen || Time.frameCount - hostEscFrame <= 1))
                {
                    return false;
                }

                if (!IsEnabled)
                {
                    return true;
                }

                if (CorpseInspectModal.IsOpen && Input.GetKeyDown(KeyCode.Escape))
                {
                    CorpseInspectModal.Hide();
                    MarkEscapeConsumed();
                    return false;
                }

                if (!Menu.IsVisible() && IsAnyTttModalOpenOrEscapeConsumed())
                {
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(Hud), nameof(Hud.UpdateHealth), new[] { typeof(Player) })]
        public static class HudUpdateHealthHideOverlapPatch
        {
            private static void Postfix(Hud __instance)
            {
                if (__instance == null)
                {
                    return;
                }

                bool hideVanilla = IsEnabled && ZNet.instance != null;
                if (__instance.m_healthPanel != null && __instance.m_healthPanel.gameObject.activeSelf == hideVanilla)
                {
                    __instance.m_healthPanel.gameObject.SetActive(!hideVanilla);
                }

                if (__instance.m_healthBarRoot != null && __instance.m_healthBarRoot.gameObject.activeSelf == hideVanilla)
                {
                    __instance.m_healthBarRoot.gameObject.SetActive(!hideVanilla);
                }
            }
        }

        [HarmonyPatch(typeof(Hud), nameof(Hud.UpdateFood), new[] { typeof(Player) })]
        public static class HudUpdateFoodHideOverlapPatch
        {
            private static void Postfix(Hud __instance)
            {
                if (__instance == null)
                {
                    return;
                }

                bool hideVanilla = IsEnabled && ZNet.instance != null;
                if (__instance.m_foodBarRoot != null && __instance.m_foodBarRoot.gameObject.activeSelf == hideVanilla)
                {
                    __instance.m_foodBarRoot.gameObject.SetActive(!hideVanilla);
                }
            }
        }
    }
}
