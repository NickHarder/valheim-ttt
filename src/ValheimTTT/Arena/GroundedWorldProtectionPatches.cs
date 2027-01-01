using System;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Death;
using ValheimTTT.Server;

namespace ValheimTTT.Arena
{
    /// <summary>
    /// Ground-altitude &amp; Open-World safety patches for Valheim 1.0:
    /// 1. Suppresses vanilla RandEventSystem raids on the server during active TTT sessions.
    /// 2. Hides active TTT participants from wild MonsterAI/BaseAI aggro (CanSeeTarget / CanHearTarget).
    /// 3. Protects tamed survival pets (Character.IsTamed()) from all TTT weapon/gadget/explosion damage.
    /// 4. Protects untagged vanilla survival Vagon (carts), TombStone, and non-arena Ship objects
    ///    as well as world trees, rocks, destructibles, and player-built pieces inside the active
    ///    arena radius (and during grounded arena building) from weapon/support damage during TTT rounds.
    /// 5. Blocks &amp; quietly clears Freezing and Cold weather status effects during active TTT rounds.
    /// 6. Suppresses vanilla "New item" / material / recipe unlock popups during active TTT rounds.
    /// </summary>
    [HarmonyPatch]
    public static class GroundedWorldProtectionPatches
    {
        private static bool _weatherHashesInitialized;
        private static int _freezingStatusHash;
        private static int _coldStatusHash;

        public static bool IsBlockedWeatherStatusName(string? effectName)
        {
            if (string.IsNullOrWhiteSpace(effectName))
            {
                return false;
            }

            string trimmed = effectName!.Trim();
            return string.Equals(trimmed, "Freezing", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "Cold", StringComparison.OrdinalIgnoreCase);
        }

        public static bool ShouldBlockWeatherStatusEffectCore(
            bool isTttSessionActive,
            bool isRestoringSurvivalSnapshot,
            bool isPlayerCharacter,
            bool isBlockedWeatherStatus)
        {
            return isTttSessionActive &&
                   !isRestoringSurvivalSnapshot &&
                   isPlayerCharacter &&
                   isBlockedWeatherStatus;
        }

        private static void EnsureWeatherHashes()
        {
            if (_weatherHashesInitialized)
            {
                return;
            }

            _freezingStatusHash = "Freezing".GetStableHashCode();
            _coldStatusHash = "Cold".GetStableHashCode();
            _weatherHashesInitialized = true;
        }

        private static bool IsTttFreezeImmunityActive(SEMan? seman)
        {
            return seman != null &&
                   ShouldBlockWeatherStatusEffectCore(
                       isTttSessionActive: TttSessionGate.IsActiveSession,
                       isRestoringSurvivalSnapshot: TttSessionGate.AllowProfileSaveDuringCleanup,
                       isPlayerCharacter: seman.m_character is Player,
                       isBlockedWeatherStatus: true);
        }

        /// <summary>
        /// Quietly clears Freezing and Cold status effects from a player during active TTT rounds
        /// so snow/night rounds never spam "You are freezing!" or drain HP.
        /// </summary>
        public static void ClearFreezingAndColdQuietly(Player? player)
        {
            if (player == null ||
                !TttSessionGate.IsActiveSession ||
                TttSessionGate.AllowProfileSaveDuringCleanup)
            {
                return;
            }

            SEMan? seman = player.GetSEMan();
            if (seman == null)
            {
                return;
            }

            EnsureWeatherHashes();
            if (seman.HaveStatusEffect(_freezingStatusHash))
            {
                seman.RemoveStatusEffect(_freezingStatusHash, quiet: true);
            }

            if (seman.HaveStatusEffect(_coldStatusHash))
            {
                seman.RemoveStatusEffect(_coldStatusHash, quiet: true);
            }
        }
        public static bool ShouldSuppressUnlockPopupsCore(
            bool isTttSessionActive,
            bool isRestoringSurvivalSnapshot)
        {
            return isTttSessionActive && !isRestoringSurvivalSnapshot;
        }

        /// <summary>
        /// Clears any pending vanilla unlock popup queue when a TTT round begins.
        /// </summary>
        public static void ClearUnlockQueueQuietly()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (!ShouldSuppressUnlockPopupsCore(
                    TttSessionGate.IsActiveSession,
                    TttSessionGate.AllowProfileSaveDuringCleanup))
            {
                return;
            }

            MessageHud.instance?.ClearUnlockQueue();
        }

        public static bool ShouldSuppressRandomEvents(bool isTttSessionActive, bool isServer)
        {
            return isTttSessionActive && isServer;
        }

        public static bool ShouldProtectTamedAnimalCore(bool isTttSessionActive, bool isPlayer, bool isTamed)
        {
            return isTttSessionActive && !isPlayer && isTamed;
        }

        public static bool ShouldProtectSurvivalVehicleOrTombStoneCore(
            bool isTttSessionActive,
            bool hasVagon,
            bool hasTombStone,
            bool hasShip,
            bool isTaggedArenaPiece,
            bool isTaggedRoundDynamic)
        {
            if (!isTttSessionActive)
            {
                return false;
            }

            if (hasTombStone)
            {
                return !isTaggedRoundDynamic;
            }

            if (hasVagon || hasShip)
            {
                return !isTaggedArenaPiece && !isTaggedRoundDynamic;
            }

            return false;
        }

        private static bool ShouldProtectTamedAnimal(Character? character)
        {
            if (character == null || !TttSessionGate.IsActiveSession)
            {
                return false;
            }

            return ShouldProtectTamedAnimalCore(
                isTttSessionActive: true,
                isPlayer: character is Player,
                isTamed: character.IsTamed());
        }

        private static bool ShouldProtectSurvivalVehicleOrTombStone(Component? target)
        {
            if (target == null || !TttSessionGate.IsActiveSession)
            {
                return false;
            }

            bool hasVagon = target.GetComponentInParent<Vagon>() != null;
            bool hasTombStone = target.GetComponentInParent<TombStone>() != null;
            bool hasShip = target.GetComponentInParent<Ship>() != null;
            if (!hasVagon && !hasTombStone && !hasShip)
            {
                return false;
            }

            ZNetView? nview = target.GetComponentInParent<ZNetView>();
            ZDO? zdo = nview != null && nview.IsValid() ? nview.GetZDO() : null;
            bool isArenaPiece = zdo != null && zdo.GetBool(TttZdoKeys.ArenaPieceTag, false);
            bool isRoundDynamic = zdo != null && zdo.GetInt(TttZdoKeys.RoundDynamicTag, 0) != 0;

            return ShouldProtectSurvivalVehicleOrTombStoneCore(
                isTttSessionActive: true,
                hasVagon: hasVagon,
                hasTombStone: hasTombStone,
                hasShip: hasShip,
                isTaggedArenaPiece: isArenaPiece,
                isTaggedRoundDynamic: isRoundDynamic);
        }
        private static bool IsActiveTttPlayerTarget(Character? target)
        {
            if (target == null || !TttSessionGate.IsActiveSession)
            {
                return false;
            }

            if (!(target is Player player))
            {
                return false;
            }

            if (SkyArenaManager.Instance.IsArenaLoaded &&
                SkyArenaManager.Instance.IsInsideActiveArenaBounds(player.transform.position))
            {
                return true;
            }

            // Server fallback: any tracked active session player is shielded from wild mobs during TTT.
            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
                RoundStateMachine fsm = RoundStateMachine.Instance;
                if (fsm.Sessions.Count > 0)
                {
                    return true;
                }
            }

            return Player.m_localPlayer != null && ReferenceEquals(player, Player.m_localPlayer);
        }

        private static bool ShouldProtectWorldObjectFromTttDamage(Component? target)
        {
            if (target == null)
            {
                return false;
            }

            if (SkyArenaManager.Instance.IsBuildingArena && target is WearNTear)
            {
                return true;
            }

            if (!TttSessionGate.IsActiveSession)
            {
                return false;
            }

            if (ShouldProtectSurvivalVehicleOrTombStone(target))
            {
                return true;
            }

            if (!SkyArenaManager.Instance.IsArenaLoaded)
            {
                return false;
            }

            return SkyArenaManager.Instance.IsInsideActiveArenaBounds(target.transform.position);
        }

        [HarmonyPatch(typeof(RandEventSystem), nameof(RandEventSystem.UpdateRandomEvent), new[] { typeof(float) })]
        [HarmonyPrefix]
        private static bool RandEventSystem_UpdateRandomEvent_Prefix()
        {
            bool isServer = ZNet.instance != null && ZNet.instance.IsServer();
            if (ShouldSuppressRandomEvents(SilentDeathPatches.IsTttSessionActive, isServer))
            {
                return false;
            }

            return true;
        }

        [HarmonyPatch(typeof(Character), nameof(Character.Damage), new[] { typeof(HitData) })]
        [HarmonyPriority(Priority.High)]
        [HarmonyPrefix]
        private static bool Character_Damage_TamedPetShield_Prefix(Character __instance)
        {
            return !ShouldProtectTamedAnimal(__instance);
        }

        [HarmonyPatch(typeof(Character), nameof(Character.RPC_Damage), new[] { typeof(long), typeof(HitData) })]
        [HarmonyPriority(Priority.High)]
        [HarmonyPrefix]
        private static bool Character_RPC_Damage_TamedPetShield_Prefix(Character __instance)
        {
            return !ShouldProtectTamedAnimal(__instance);
        }

        [HarmonyPatch(typeof(BaseAI), nameof(BaseAI.CanSeeTarget), new[] { typeof(Character) })]
        [HarmonyPrefix]
#pragma warning disable Harmony003
        private static bool BaseAI_CanSeeTarget_Prefix([HarmonyArgument(0)] Character target, ref bool __result)
        {
            if (IsActiveTttPlayerTarget(target))
            {
                __result = false;
                return false;
            }

            return true;
        }

        [HarmonyPatch(typeof(BaseAI), nameof(BaseAI.CanHearTarget), new[] { typeof(Character) })]
        [HarmonyPrefix]
        private static bool BaseAI_CanHearTarget_Prefix([HarmonyArgument(0)] Character target, ref bool __result)
        {
            if (IsActiveTttPlayerTarget(target))
            {
                __result = false;
                return false;
            }

            return true;
        }
#pragma warning restore Harmony003

        [HarmonyPatch(typeof(TreeBase), nameof(TreeBase.Damage), new[] { typeof(HitData) })]
        [HarmonyPrefix]
        private static bool TreeBase_Damage_Prefix(TreeBase __instance)
        {
            return !ShouldProtectWorldObjectFromTttDamage(__instance);
        }

        [HarmonyPatch(typeof(TreeBase), nameof(TreeBase.RPC_Damage), new[] { typeof(long), typeof(HitData) })]
        [HarmonyPrefix]
        private static bool TreeBase_RPC_Damage_Prefix(TreeBase __instance)
        {
            return !ShouldProtectWorldObjectFromTttDamage(__instance);
        }

        [HarmonyPatch(typeof(TreeLog), nameof(TreeLog.Damage), new[] { typeof(HitData) })]
        [HarmonyPrefix]
        private static bool TreeLog_Damage_Prefix(TreeLog __instance)
        {
            return !ShouldProtectWorldObjectFromTttDamage(__instance);
        }

        [HarmonyPatch(typeof(TreeLog), nameof(TreeLog.RPC_Damage), new[] { typeof(long), typeof(HitData) })]
        [HarmonyPrefix]
        private static bool TreeLog_RPC_Damage_Prefix(TreeLog __instance)
        {
            return !ShouldProtectWorldObjectFromTttDamage(__instance);
        }

        [HarmonyPatch(typeof(Destructible), nameof(Destructible.Damage), new[] { typeof(HitData) })]
        [HarmonyPrefix]
        private static bool Destructible_Damage_Prefix(Destructible __instance)
        {
            return !ShouldProtectWorldObjectFromTttDamage(__instance);
        }

        [HarmonyPatch(typeof(Destructible), nameof(Destructible.RPC_Damage), new[] { typeof(long), typeof(HitData) })]
        [HarmonyPrefix]
        private static bool Destructible_RPC_Damage_Prefix(Destructible __instance)
        {
            return !ShouldProtectWorldObjectFromTttDamage(__instance);
        }

        [HarmonyPatch(typeof(MineRock), nameof(MineRock.Damage), new[] { typeof(HitData) })]
        [HarmonyPrefix]
        private static bool MineRock_Damage_Prefix(MineRock __instance)
        {
            return !ShouldProtectWorldObjectFromTttDamage(__instance);
        }

        [HarmonyPatch(typeof(MineRock), nameof(MineRock.RPC_Hit), new[] { typeof(long), typeof(HitData), typeof(int) })]
        [HarmonyPrefix]
        private static bool MineRock_RPC_Hit_Prefix(MineRock __instance)
        {
            return !ShouldProtectWorldObjectFromTttDamage(__instance);
        }

        [HarmonyPatch(typeof(MineRock5), nameof(MineRock5.Damage), new[] { typeof(HitData) })]
        [HarmonyPrefix]
        private static bool MineRock5_Damage_Prefix(MineRock5 __instance)
        {
            return !ShouldProtectWorldObjectFromTttDamage(__instance);
        }

        [HarmonyPatch(typeof(MineRock5), nameof(MineRock5.RPC_Damage), new[] { typeof(long), typeof(HitData), typeof(int) })]
        [HarmonyPrefix]
        private static bool MineRock5_RPC_Damage_Prefix(MineRock5 __instance)
        {
            return !ShouldProtectWorldObjectFromTttDamage(__instance);
        }

        [HarmonyPatch(typeof(WearNTear), nameof(WearNTear.Damage), new[] { typeof(HitData) })]
        [HarmonyPrefix]
        private static bool WearNTear_Damage_Prefix(WearNTear __instance)
        {
            return !ShouldProtectWorldObjectFromTttDamage(__instance);
        }

        [HarmonyPatch(typeof(WearNTear), nameof(WearNTear.RPC_Damage), new[] { typeof(long), typeof(HitData) })]
        [HarmonyPrefix]
        private static bool WearNTear_RPC_Damage_Prefix(WearNTear __instance)
        {
            return !ShouldProtectWorldObjectFromTttDamage(__instance);
        }

        [HarmonyPatch(typeof(WearNTear), nameof(WearNTear.ApplyDamage), new[] { typeof(float), typeof(HitData) })]
        [HarmonyPrefix]
        private static bool WearNTear_ApplyDamage_Prefix(WearNTear __instance, ref bool __result)
        {
            if (ShouldProtectWorldObjectFromTttDamage(__instance))
            {
                __result = false;
                return false;
            }

            return true;
        }

        [HarmonyPatch(
            typeof(SEMan),
            nameof(SEMan.AddStatusEffect),
            new[] { typeof(int), typeof(bool), typeof(int), typeof(float), typeof(short) })]
        [HarmonyPrefix]
        private static bool SEMan_AddStatusEffect_Hash_Prefix(
            SEMan __instance,
            int nameHash,
            ref StatusEffect? __result)
        {
            if (!IsTttFreezeImmunityActive(__instance))
            {
                return true;
            }

            EnsureWeatherHashes();
            if (nameHash == _freezingStatusHash || nameHash == _coldStatusHash)
            {
                __result = null;
                return false;
            }

            return true;
        }

        [HarmonyPatch(
            typeof(SEMan),
            nameof(SEMan.AddStatusEffect),
            new[] { typeof(StatusEffect), typeof(bool), typeof(int), typeof(float), typeof(short) })]
        [HarmonyPrefix]
        private static bool SEMan_AddStatusEffect_Object_Prefix(
            SEMan __instance,
            StatusEffect? statusEffect,
            ref StatusEffect? __result)
        {
            if (statusEffect == null || !IsTttFreezeImmunityActive(__instance))
            {
                return true;
            }

            EnsureWeatherHashes();
            int hash = statusEffect.NameHash();
            if (hash == _freezingStatusHash ||
                hash == _coldStatusHash ||
                IsBlockedWeatherStatusName(statusEffect.name))
            {
                __result = null;
                return false;
            }

            return true;
        }

        [HarmonyPatch(
            typeof(MessageHud),
            nameof(MessageHud.QueueUnlockMsg),
            new[] { typeof(Sprite), typeof(string), typeof(string) })]
        [HarmonyPrefix]
        private static bool MessageHud_QueueUnlockMsg_Prefix()
        {
            return !ShouldSuppressUnlockPopupsCore(
                TttSessionGate.IsActiveSession,
                TttSessionGate.AllowProfileSaveDuringCleanup);
        }

        [HarmonyPatch(
            typeof(Player),
            nameof(Player.AddKnownItem),
            new[] { typeof(ItemDrop.ItemData) })]
        [HarmonyPrefix]
        private static bool Player_AddKnownItem_Prefix()
        {
            return !ShouldSuppressUnlockPopupsCore(
                TttSessionGate.IsActiveSession,
                TttSessionGate.AllowProfileSaveDuringCleanup);
        }
    }
}
