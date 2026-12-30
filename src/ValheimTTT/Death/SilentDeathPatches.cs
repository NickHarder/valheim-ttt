using System;
using System.Collections.Generic;
using HarmonyLib;
using Splatform;
using UnityEngine;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.Spectator;

namespace ValheimTTT.Death
{
    /// <summary>
    /// Suppresses vanilla Valheim death artifacts (tombstones, skill loss, death screams,
    /// map death pins, "YOU ARE DEAD" screen, forced respawns, black loading screens,
    /// holding-room movement input, world-edge kill, high-altitude freezing, sign edits,
    /// secret shop-item drops, and profile pollution) during ValheimTTT sessions.
    /// </summary>
    public static class SilentDeathPatches
    {
        private static readonly HashSet<string> WhitelistedFloorWeaponDrops = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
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
            TttWeaponIds.Discombobulator,
            TttWeaponIds.MurderCrossbow
        };

        private static readonly HashSet<string> ServerTrackedWeaponPickups = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            TttWeaponIds.Arbalest,
            TttWeaponIds.HuntsmanBow,
            TttWeaponIds.DvergrRepeater,
            TttWeaponIds.Blunderbuss,
            TttWeaponIds.Battleaxe,
            TttWeaponIds.SkirmishSpear,
            TttWeaponIds.ThrowingKnives,
            TttWeaponIds.FireBomb,
            TttWeaponIds.Discombobulator,
            TttWeaponIds.MurderCrossbow,
            TttWeaponIds.InstagibCrossbow
        };

        private static RoundPhase _localRoundPhase = RoundPhase.Wait;
        private static int _localDeathReportedRoundId = -1;
        private static float _suppressBlackScreenUntil;
        private static float _localBlindUntilTime;
        private static bool _clientEventsWired;

        public static bool IsLocalPlayerSpectating { get; set; }
        public static bool IsLocalDeathPending { get; private set; }
        public static bool SuppressBlackScreen { get; set; }
        public static int LocalRoundId { get; set; }

        public static float LocalBlindRemaining =>
            _localBlindUntilTime > 0f ? Mathf.Max(0f, _localBlindUntilTime - Time.unscaledTime) : 0f;

        public static void WireClientEvents()
        {
            if (_clientEventsWired)
            {
                return;
            }

            _clientEventsWired = true;
            UnicastRpcBus.OnShardProgressReceived -= HandleLocalShardProgress;
            UnicastRpcBus.OnShardProgressReceived += HandleLocalShardProgress;
        }

        private static void HandleLocalShardProgress(ShardProgressPacket? pkt)
        {
            if (pkt == null)
            {
                return;
            }

            _localBlindUntilTime = pkt.BlindRemainingSeconds > 0f
                ? Time.unscaledTime + pkt.BlindRemainingSeconds
                : 0f;
        }

        public static RoundPhase LocalRoundPhase
        {
            get => _localRoundPhase;
            set
            {
                _localRoundPhase = value;
                if (value == RoundPhase.Wait || value == RoundPhase.Prep)
                {
                    ResetLocalDeathLatch();
                }
                else if (value == RoundPhase.Post)
                {
                    ClearLocalDeathPending();
                }
            }
        }

        public static bool IsTttEnabled =>
            TttSessionGate.IsActiveOrHeadlessTest;

        public static bool IsTttSessionActive =>
            TttSessionGate.IsActiveOrHeadlessTest && (ZNet.instance != null || Player.m_localPlayer != null);

        public static bool IsSurvivalDeathShieldActive =>
            IsTttSessionActive || HoldingRoomManager.HasCharacterSnapshot;

        internal static bool ShouldBlockDeathPin(bool shieldActive, bool isDeathPinType)
        {
            return shieldActive && isDeathPinType;
        }

        public static void ResetLocalDeathLatch()
        {
            IsLocalDeathPending = false;
            _localDeathReportedRoundId = -1;
            _localBlindUntilTime = 0f;
        }

        public static void ClearLocalDeathPending()
        {
            IsLocalDeathPending = false;
        }

        public static void SuppressBlackScreenForSeconds(float seconds)
        {
            SuppressBlackScreen = true;
            _suppressBlackScreenUntil = Time.realtimeSinceStartup + Mathf.Max(0f, seconds);
        }

        private static bool ShouldSuppressBlackScreen()
        {
            if (IsLocalPlayerSpectating || IsLocalDeathPending)
            {
                return true;
            }

            if (SuppressBlackScreen)
            {
                if (Time.realtimeSinceStartup <= _suppressBlackScreenUntil)
                {
                    return true;
                }

                SuppressBlackScreen = false;
            }

            return false;
        }

        private static string StripCloneSuffix(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName))
            {
                return string.Empty;
            }

            if (prefabName.EndsWith("(Clone)", StringComparison.Ordinal))
            {
                return prefabName.Substring(0, prefabName.Length - 7).Trim();
            }

            return prefabName.Trim();
        }

        private static bool IsWhitelistedFloorWeapon(ItemDrop.ItemData? item)
        {
            if (item == null || item.m_dropPrefab == null)
            {
                return false;
            }

            string prefabName = StripCloneSuffix(item.m_dropPrefab.name);
            if (string.IsNullOrEmpty(prefabName))
            {
                return false;
            }

            return WhitelistedFloorWeaponDrops.Contains(prefabName);
        }

        internal static bool IsInfectedBlockedWeaponPrefab(string? prefabName)
        {
            if (string.IsNullOrWhiteSpace(prefabName))
            {
                return false;
            }

            string clean = StripCloneSuffix(prefabName!);
            if (string.Equals(clean, TttWeaponIds.DraugrClaws, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (clean.StartsWith("Bolt", StringComparison.OrdinalIgnoreCase) ||
                clean.StartsWith("Arrow", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (WeaponStatRegistry.TryGet(clean, out WeaponStatProfile profile))
            {
                // Block non-claw ranged weapons, grenades, and guns/bows while Infected.
                return profile.Category != WeaponCategory.ModeWeapon ||
                       !string.Equals(profile.PrefabId, TttWeaponIds.DraugrClaws, StringComparison.OrdinalIgnoreCase);
            }

            return clean.IndexOf("Bow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   clean.IndexOf("Crossbow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   clean.IndexOf("Spear", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   clean.IndexOf("Bomb", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool ShouldBlockInfectedPickup(GameObject? go)
        {
            if (go == null)
            {
                return false;
            }

            ItemDrop? itemDrop = go.GetComponent<ItemDrop>();
            string? prefabName = itemDrop?.m_itemData?.m_dropPrefab != null
                ? itemDrop.m_itemData.m_dropPrefab.name
                : go.name;

            if (IsInfectedBlockedWeaponPrefab(prefabName))
            {
                return true;
            }

            ItemDrop.ItemData.SharedData? shared = itemDrop?.m_itemData?.m_shared;
            if (shared != null)
            {
                if (shared.m_itemType == ItemDrop.ItemData.ItemType.Bow ||
                    shared.m_itemType == ItemDrop.ItemData.ItemType.Ammo ||
                    shared.m_itemType == ItemDrop.ItemData.ItemType.AmmoNonEquipable)
                {
                    return true;
                }

                if (shared.m_attack != null &&
                    (shared.m_attack.m_attackType == Attack.AttackType.Projectile ||
                     shared.m_attack.m_attackType == Attack.AttackType.TriggerProjectile))
                {
                    return true;
                }
            }

            return false;
        }

        private static string ResolvePickupPrefabName(GameObject? go)
        {
            if (go == null)
            {
                return string.Empty;
            }

            ItemDrop? itemDrop = go.GetComponent<ItemDrop>();
            string? prefabName = itemDrop?.m_itemData?.m_dropPrefab != null
                ? itemDrop.m_itemData.m_dropPrefab.name
                : go.name;

            return StripCloneSuffix(prefabName ?? string.Empty);
        }

        private static bool IsRuneShardPickup(GameObject? go)
        {
            return string.Equals(ResolvePickupPrefabName(go), TttWeaponIds.RuneShard, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsMurderCrossbowPickup(GameObject? go)
        {
            return string.Equals(ResolvePickupPrefabName(go), TttWeaponIds.MurderCrossbow, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsServerTrackedWeaponPickup(string prefabName)
        {
            return !string.IsNullOrEmpty(prefabName) && ServerTrackedWeaponPickups.Contains(prefabName);
        }

        private static bool ShouldAllowProfileSave()
        {
            if (TttSessionGate.AllowProfileSaveDuringCleanup)
            {
                return true;
            }

            if (TttConfig.Instance != null && !TttConfig.Instance.BlockWorldSavesInTtt.Value)
            {
                return true;
            }

            return !TttSessionGate.IsProfileSaveBlockedForSession;
        }

        [HarmonyPatch(typeof(Player), nameof(Player.CreateTombStone))]
        public static class PlayerCreateTombStonePatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                return !IsSurvivalDeathShieldActive;
            }
        }

        [HarmonyPatch(typeof(Skills), nameof(Skills.OnDeath))]
        public static class SkillsOnDeathPatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                return !IsSurvivalDeathShieldActive;
            }
        }

        [HarmonyPatch(typeof(Skills), nameof(Skills.Clear))]
        public static class SkillsClearPatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                return !IsSurvivalDeathShieldActive;
            }
        }

        [HarmonyPatch(typeof(PlayerProfile), nameof(PlayerProfile.SetDeathPoint), new[] { typeof(Vector3) })]
        public static class PlayerProfileSetDeathPointPatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                return !IsSurvivalDeathShieldActive;
            }
        }

        [HarmonyPatch(
            typeof(Minimap),
            nameof(Minimap.AddPin),
            new[]
            {
                typeof(Vector3),
                typeof(Minimap.PinType),
                typeof(string),
                typeof(bool),
                typeof(bool),
                typeof(long),
                typeof(PlatformUserID)
            })]
        public static class MinimapAddPinDeathShieldPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Minimap.PinType type, ref Minimap.PinData? __result)
            {
                if (ShouldBlockDeathPin(IsSurvivalDeathShieldActive, type == Minimap.PinType.Death))
                {
                    __result = null;
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.OnDeath))]
        public static class PlayerOnDeathPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Player __instance)
            {
                if (!IsTttSessionActive)
                {
                    return true;
                }

                if (__instance == null)
                {
                    return false;
                }

                if (__instance == Player.m_localPlayer)
                {
                    if (!IsLocalPlayerSpectating && LocalRoundPhase == RoundPhase.Active)
                    {
                        if (IsLocalDeathPending || _localDeathReportedRoundId == LocalRoundId)
                        {
                            __instance.m_deathAnimation = false;
                            __instance.SetHealth(TttConstants.NormalizedMaxHp);
                            return false;
                        }

                        IsLocalDeathPending = true;
                        _localDeathReportedRoundId = LocalRoundId;

                        // Drop ONLY whitelisted floor weapons — never leak role-exclusive shop items.
                        ItemDrop.ItemData? rightItem = __instance.GetRightItem();
                        if (IsWhitelistedFloorWeapon(rightItem))
                        {
                            Inventory? inv = __instance.GetInventory();
                            if (inv != null)
                            {
                                __instance.DropItem(inv, rightItem, 1);
                            }
                        }

                        UnicastRpcBus.SendClientReportDeath("FatalDamage");
                    }

                    // Keep the local avatar technically alive in the holding room so Valheim
                    // never activates its death screen, death pin, or forced respawn state.
                    __instance.m_deathAnimation = false;
                    __instance.SetHealth(TttConstants.NormalizedMaxHp);
                }

                return false;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.EdgeOfWorldKill))]
        public static class PlayerEdgeOfWorldKillPatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                return !IsTttEnabled;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.UpdateEnvStatusEffects))]
        public static class PlayerUpdateEnvStatusEffectsPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Player __instance)
            {
                if (IsTttSessionActive
                    && __instance == Player.m_localPlayer
                    && (IsLocalPlayerSpectating || IsLocalDeathPending))
                {
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(Sign), nameof(Sign.SetText))]
        public static class SignSetTextPatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                if (IsTttSessionActive && (IsLocalPlayerSpectating || IsLocalDeathPending))
                {
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(Game), nameof(Game.RequestRespawn))]
        public static class GameRequestRespawnPatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                // Always allow initial / late-joiner spawn when no local Player avatar exists yet.
                if (Player.m_localPlayer == null)
                {
                    return true;
                }

                if (IsTttSessionActive
                    && (IsLocalPlayerSpectating || IsLocalDeathPending)
                    && LocalRoundPhase == RoundPhase.Active)
                {
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.SetLocalPlayer))]
        public static class PlayerSetLocalPlayerPatch
        {
            [HarmonyPostfix]
            private static void Postfix(Player __instance)
            {
                if (__instance == null)
                {
                    return;
                }

                if (!IsTttSessionActive)
                {
                    HoldingRoomManager.TryRecoverFromDiskBackupIfPresent(__instance);
                    return;
                }

                HoldingRoomManager.OnLocalPlayerSpawned(__instance);
            }
        }

        [HarmonyPatch(typeof(Hud), nameof(Hud.UpdateBlackScreen))]
        public static class HudUpdateBlackScreenPatch
        {
            [HarmonyPostfix]
            private static void Postfix(Hud __instance)
            {
                if (!IsTttSessionActive || !ShouldSuppressBlackScreen())
                {
                    return;
                }

                if (__instance != null && __instance.m_loadingScreen != null)
                {
                    __instance.m_loadingScreen.alpha = 0f;
                    __instance.m_loadingScreen.blocksRaycasts = false;
                }
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.TakeInput))]
        public static class PlayerTakeInputPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Player __instance, ref bool __result)
            {
                if (IsTttSessionActive
                    && (IsLocalPlayerSpectating || IsLocalDeathPending)
                    && __instance == Player.m_localPlayer)
                {
                    __result = false;
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.AutoPickup), new[] { typeof(float) })]
        public static class PlayerAutoPickupBlindPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Player __instance)
            {
                if (!IsTttSessionActive || __instance == null || __instance != Player.m_localPlayer)
                {
                    return true;
                }

                // Prevent dead/spectating or blinded Murder Lawbringer players from auto-magneting floor drops.
                if (IsLocalPlayerSpectating || IsLocalDeathPending || LocalBlindRemaining > 0f)
                {
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.Pickup), typeof(GameObject), typeof(bool), typeof(bool))]
        public static class HumanoidPickupModeFilterPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Humanoid __instance, GameObject go, ref bool __result, out string __state)
            {
                __state = string.Empty;
                if (!IsTttSessionActive || __instance == null || __instance != Player.m_localPlayer)
                {
                    return true;
                }

                WireClientEvents();

                // Prevent dead/spectating players from picking up items.
                if (IsLocalPlayerSpectating || IsLocalDeathPending)
                {
                    __result = false;
                    return false;
                }

                // Block blinded Murder Lawbringer from immediately picking up their dropped Murder Crossbow.
                if (LocalBlindRemaining > 0f && IsMurderCrossbowPickup(go))
                {
                    __result = false;
                    return false;
                }

                // Block Murderer or Prep-phase players from vacuuming up Murder Rune Shards.
                if (IsRuneShardPickup(go) &&
                    (LocalRoundPhase != RoundPhase.Active || CorpseInspectModal.LocalPlayerRole == TttRole.Traitor))
                {
                    __result = false;
                    return false;
                }

                // Block non-claw ranged weapons while local role is TttRole.Infected during RoundPhase.Active.
                if (LocalRoundPhase == RoundPhase.Active &&
                    CorpseInspectModal.LocalPlayerRole == TttRole.Infected &&
                    ShouldBlockInfectedPickup(go))
                {
                    __result = false;
                    return false;
                }

                string prefabName = ResolvePickupPrefabName(go);
                if (IsServerTrackedWeaponPickup(prefabName))
                {
                    __state = prefabName;
                }

                return true;
            }

            [HarmonyPostfix]
            private static void Postfix(Humanoid __instance, bool __result, string __state)
            {
                if (!__result ||
                    string.IsNullOrEmpty(__state) ||
                    !IsTttSessionActive ||
                    __instance == null ||
                    __instance != Player.m_localPlayer ||
                    ZNet.instance == null ||
                    ZRoutedRpc.instance == null)
                {
                    return;
                }

                UnicastRpcBus.SendWeaponPickupToServer(__state);
            }
        }

        [HarmonyPatch(typeof(Game), nameof(Game.SavePlayerProfile))]
        public static class GameSavePlayerProfilePatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                return ShouldAllowProfileSave();
            }
        }

        [HarmonyPatch(typeof(PlayerProfile), nameof(PlayerProfile.SavePlayerData), typeof(Player))]
        public static class PlayerProfileSavePlayerDataPatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                return ShouldAllowProfileSave();
            }
        }

        [HarmonyPatch(typeof(PlayerProfile), nameof(PlayerProfile.SaveLogoutPoint))]
        public static class PlayerProfileSaveLogoutPointPatch
        {
            [HarmonyPrefix]
            private static bool Prefix()
            {
                return ShouldAllowProfileSave();
            }
        }
    }
}
