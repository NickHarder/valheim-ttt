using System;
using System.Collections.Generic;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Server;
using ValheimTTT.UI;

namespace ValheimTTT.Combat
{
    public static class VitalsNormalizationPatches
    {
        private const float NormalizedSkillFactor = 0.75f;

        private static readonly Dictionary<long, bool> BodyArmorByPlayerId = new Dictionary<long, bool>();

        private static bool _cachedJumpDefaults;
        private static float _origJumpForce = 10f;
        private static float _origAirControl = 0.3f;

        [ThreadStatic]
        public static bool CurrentHitIsHeadshot;

        public static bool LocalHasBodyArmor { get; set; }

        public static bool LocalArenaEditModeUnlocked { get; set; }

        public static float LocalCryoSlowUntilTime { get; private set; }

        public static bool IsLocalCryoSlowed => LocalCryoSlowUntilTime > Time.time;

        public static bool IsEnabled => TttSessionGate.IsActiveOrHeadlessTest;

        public static void ApplyLocalCryoSlow(float durationSeconds = 4.0f)
        {
            float clamped = Mathf.Clamp(durationSeconds, 0.5f, 10.0f);
            float targetEnd = Time.time + clamped;
            if (targetEnd > LocalCryoSlowUntilTime)
            {
                LocalCryoSlowUntilTime = targetEnd;
            }

            if (!GUIManager.IsHeadless())
            {
                TttHudOverlay.NotifyToast($"CRYO-SLOWED! -60% speed ({clamped:0.0}s)", 2.5f);
            }
        }

        public static void ResetLocalEffects()
        {
            LocalCryoSlowUntilTime = 0f;
        }

        public static void SetPlayerBodyArmor(long playerId, bool hasArmor)
        {
            if (playerId == 0)
            {
                return;
            }

            BodyArmorByPlayerId[playerId] = hasArmor;
            if (Player.m_localPlayer != null && Player.m_localPlayer.GetPlayerID() == playerId)
            {
                LocalHasBodyArmor = hasArmor;
            }
        }

        public static void ResetAllBodyArmor()
        {
            LocalHasBodyArmor = false;
            LocalCryoSlowUntilTime = 0f;
            BodyArmorByPlayerId.Clear();
        }

        internal static bool IsRoundCombatAllowed()
        {
            if (ZNet.instance == null)
            {
                return true;
            }

            RoundPhase phase = ZNet.instance.IsServer()
                ? RoundStateMachine.Instance.CurrentPhase
                : TttHudOverlay.CurrentRoundState.Phase;
            if (phase == RoundPhase.Active)
            {
                return true;
            }

            return phase == RoundPhase.Post && TttEffectiveConfig.Current.PostRoundPvpEnabled;
        }

        private static bool ShouldApplyLocalMutatorPhysics(Player? player)
        {
            return IsEnabled &&
                   ZNet.instance != null &&
                   player != null &&
                   player == Player.m_localPlayer &&
                   !player.IsDead() &&
                   !FirstPersonEnforcerPatches.IsSpectating;
        }

        private static void GetActiveMutatorsAndRole(out RoundMutator mutators, out TttRole role)
        {
            RoundStatePacket state = TttHudOverlay.CurrentRoundState;
            if (state != null && (state.Phase == RoundPhase.Active || state.Phase == RoundPhase.Prep))
            {
                mutators = state.ActiveMutators;
                role = TttHudOverlay.LocalRole;
                return;
            }

            mutators = RoundMutator.None;
            role = TttRole.None;
        }

        private static float GetEffectiveBodyArmorValue()
        {
            float val = TttEffectiveConfig.Current.BodyArmorValue;
            if (float.IsNaN(val) || float.IsInfinity(val) || val < 0f)
            {
                return CombatMath.BodyArmorValue;
            }

            return val;
        }

        [HarmonyPatch(typeof(Player), nameof(Player.GetTotalFoodValue))]
        public static class PlayerGetTotalFoodValuePatch
        {
            // Parameterless [HarmonyPatch] because Player.GetTotalFoodValue has 3 'out float' parameters.
            private static void Postfix(ref float hp, ref float stamina, ref float eitr)
            {
                if (!IsEnabled)
                {
                    return;
                }

                hp = CombatMath.NormalizedHp;
                stamina = CombatMath.NormalizedStamina;
                eitr = CombatMath.NormalizedEitr;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.GetMaxEitr))]
        public static class PlayerGetMaxEitrPatch
        {
            private static void Postfix(ref float __result)
            {
                if (!IsEnabled)
                {
                    return;
                }

                __result = CombatMath.NormalizedEitr;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.GetBodyArmor))]
        public static class PlayerGetBodyArmorPatch
        {
            private static void Postfix(Player __instance, ref float __result)
            {
                if (!IsEnabled)
                {
                    return;
                }

                float armorValue = GetEffectiveBodyArmorValue();
                if (__instance != null && __instance == Player.m_localPlayer)
                {
                    __result = LocalHasBodyArmor ? armorValue : CombatMath.BaseArmorValue;
                    return;
                }

                if (__instance != null && BodyArmorByPlayerId.TryGetValue(__instance.GetPlayerID(), out bool hasArmor))
                {
                    __result = hasArmor ? armorValue : CombatMath.BaseArmorValue;
                    return;
                }

                __result = CombatMath.BaseArmorValue;
            }
        }

        [HarmonyPatch(typeof(HitData), nameof(HitData.ApplyArmor), new[] { typeof(float) })]
        public static class HitDataApplyArmorHeadshotBypassPatch
        {
            private static bool Prefix(HitData __instance, out bool __state)
            {
                __state = CurrentHitIsHeadshot;
                if (!IsEnabled || __instance == null)
                {
                    return true;
                }

                // Ranged headshots bypass TTT_BodyArmor (1.0x multiplier instead of 0.70x).
                if (__instance.m_weakSpot > 0 && __instance.m_ranged)
                {
                    CurrentHitIsHeadshot = true;
                    return false;
                }

                CurrentHitIsHeadshot = false;
                return true;
            }

            private static void Postfix(bool __state)
            {
                CurrentHitIsHeadshot = __state;
            }
        }

        [HarmonyPatch(typeof(HitData.DamageTypes), nameof(HitData.DamageTypes.ApplyArmor), new[] { typeof(float) })]
        public static class DamageTypesApplyArmorPatch
        {
            private static bool Prefix(ref HitData.DamageTypes __instance, float ac)
            {
                if (!IsEnabled)
                {
                    return true;
                }

                float mult = CombatMath.ComputeArmorDamageMultiplier(ac, CurrentHitIsHeadshot);
                __instance.m_damage = ApplyMult(__instance.m_damage, mult);
                __instance.m_blunt = ApplyMult(__instance.m_blunt, mult);
                __instance.m_slash = ApplyMult(__instance.m_slash, mult);
                __instance.m_pierce = ApplyMult(__instance.m_pierce, mult);
                __instance.m_chop = ApplyMult(__instance.m_chop, mult);
                __instance.m_pickaxe = ApplyMult(__instance.m_pickaxe, mult);
                __instance.m_fire = ApplyMult(__instance.m_fire, mult);
                __instance.m_frost = ApplyMult(__instance.m_frost, mult);
                __instance.m_lightning = ApplyMult(__instance.m_lightning, mult);
                __instance.m_poison = ApplyMult(__instance.m_poison, mult);
                __instance.m_spirit = ApplyMult(__instance.m_spirit, mult);
                return false;
            }

            private static float ApplyMult(float raw, float mult)
            {
                if (raw <= 0f || float.IsNaN(raw))
                {
                    return 0f;
                }

                return raw * mult;
            }
        }

        [HarmonyPatch(typeof(Skills), nameof(Skills.GetSkillFactor), new[] { typeof(Skills.SkillType) })]
        public static class SkillsGetSkillFactorPatch
        {
            private static bool Prefix(ref float __result)
            {
                if (!IsEnabled || ZNet.instance == null)
                {
                    return true;
                }

                __result = NormalizedSkillFactor;
                return false;
            }
        }

        [HarmonyPatch(typeof(Skills), nameof(Skills.GetRandomSkillFactor), new[] { typeof(Skills.SkillType) })]
        public static class SkillsGetRandomSkillFactorPatch
        {
            private static bool Prefix(ref float __result)
            {
                if (!IsEnabled || ZNet.instance == null)
                {
                    return true;
                }

                // Eliminates Valheim's -25% damage deflation: 1.0f * WeaponDamageMultiplier (clamped 0.25..3.0).
                __result = CombatMath.ComputeRandomSkillDamageFactor(TttEffectiveConfig.Current.WeaponDamageMultiplier);
                return false;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.GetJogSpeedFactor))]
        public static class PlayerGetJogSpeedFactorMutatorPatch
        {
            private static void Postfix(Player __instance, ref float __result)
            {
                if (!ShouldApplyLocalMutatorPhysics(__instance))
                {
                    return;
                }

                GetActiveMutatorsAndRole(out RoundMutator mutators, out TttRole role);
                float mult = CombatMath.ComputeMovementSpeedMultiplier(mutators, role, IsLocalCryoSlowed);
                float tarMult = TttValheimTwistsRuntime.GetClientTarMovementSpeedMultiplier(__instance.transform.position);
                __result *= mult * tarMult;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.GetRunSpeedFactor))]
        public static class PlayerGetRunSpeedFactorMutatorPatch
        {
            private static void Postfix(Player __instance, ref float __result)
            {
                if (!ShouldApplyLocalMutatorPhysics(__instance))
                {
                    return;
                }

                GetActiveMutatorsAndRole(out RoundMutator mutators, out TttRole role);
                float mult = CombatMath.ComputeMovementSpeedMultiplier(mutators, role, IsLocalCryoSlowed);
                float tarMult = TttValheimTwistsRuntime.GetClientTarMovementSpeedMultiplier(__instance.transform.position);
                __result *= mult * tarMult;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.UseStamina), new[] { typeof(float) })]
        public static class PlayerUseStaminaMutatorPatch
        {
            private static bool Prefix(Player __instance, ref float v)
            {
                if (!ShouldApplyLocalMutatorPhysics(__instance) || v <= 0f)
                {
                    return true;
                }

                GetActiveMutatorsAndRole(out RoundMutator mutators, out _);
                if ((mutators & RoundMutator.ForsakenEikthyrRush) != 0)
                {
                    v = 0f;
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.FixedUpdate))]
        public static class PlayerFixedUpdateLowGravityPatch
        {
            private static void Prefix(Player __instance, out float __state)
            {
                __state = (__instance != null && __instance == Player.m_localPlayer)
                    ? __instance.GetStamina()
                    : -1f;
            }

            private static void Postfix(Player __instance, float __state)
            {
                if (__instance == null || __instance != Player.m_localPlayer)
                {
                    return;
                }

                if (!_cachedJumpDefaults)
                {
                    _cachedJumpDefaults = true;
                    _origJumpForce = __instance.m_jumpForce > 0.1f ? __instance.m_jumpForce : 10f;
                    _origAirControl = __instance.m_airControl > 0.01f ? __instance.m_airControl : 0.3f;
                }

                if (ShouldApplyLocalMutatorPhysics(__instance))
                {
                    RoundStatePacket roundState = TttHudOverlay.CurrentRoundState;
                    if (roundState != null && roundState.Phase == RoundPhase.Active)
                    {
                        TttValheimTwistsRuntime.UpdateLocalHearthState(__instance);
                        float hearthStamMult = TttValheimTwistsRuntime.GetLocalHearthStaminaRegenMultiplier();
                        if (hearthStamMult > 1.001f && __state >= 0f)
                        {
                            float gained = __instance.GetStamina() - __state;
                            if (gained > 0f)
                            {
                                __instance.AddStamina(gained * (hearthStamMult - 1.0f));
                            }
                        }
                    }

                    GetActiveMutatorsAndRole(out RoundMutator mutators, out TttRole role);
                    if (CombatMath.ShouldApplyLowGravityLeap(mutators, role))
                    {
                        bool isValkyrieMutator = (mutators & RoundMutator.LowGravityValkyrieLeap) != 0;
                        __instance.m_jumpForce = _origJumpForce * (isValkyrieMutator ? 1.65f : 1.35f);
                        __instance.m_airControl = isValkyrieMutator
                            ? Mathf.Max(_origAirControl * 2.2f, 0.75f)
                            : Mathf.Max(_origAirControl * 1.6f, 0.55f);

                        if (!__instance.IsOnGround() &&
                            __instance.m_body != null &&
                            !__instance.m_body.isKinematic)
                        {
                            float gravityMag = Mathf.Abs(Physics.gravity.y);
                            float counterFactor = isValkyrieMutator ? 0.55f : 0.22f;
                            __instance.m_body.AddForce(
                                Vector3.up * (gravityMag * counterFactor),
                                ForceMode.Acceleration);
                            __instance.m_maxAirAltitude = __instance.transform.position.y;
                        }

                        return;
                    }
                }

                // Restore vanilla jump/air defaults whenever inactive or dormant.
                if (Mathf.Abs(__instance.m_jumpForce - _origJumpForce) > 0.001f)
                {
                    __instance.m_jumpForce = _origJumpForce;
                }

                if (Mathf.Abs(__instance.m_airControl - _origAirControl) > 0.001f)
                {
                    __instance.m_airControl = _origAirControl;
                }
            }
        }

        [HarmonyPatch(typeof(Character), nameof(Character.AddStaggerDamage), new[] { typeof(float), typeof(Vector3), typeof(HitData) })]
        public static class CharacterAddStaggerDamagePatch
        {
            private static bool Prefix(Character __instance, ref bool __result)
            {
                if (!IsEnabled || !(__instance is Player))
                {
                    return true;
                }

                __result = false;
                return false;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.ActivateGuardianPower))]
        public static class PlayerActivateGuardianPowerPatch
        {
            private static bool Prefix(ref bool __result)
            {
                if (!IsEnabled || ZNet.instance == null)
                {
                    return true;
                }

                __result = false;
                return false;
            }
        }

        [HarmonyPatch(typeof(Character), nameof(Character.Damage), new[] { typeof(HitData) })]
        [HarmonyPriority(Priority.High)]
        public static class CharacterDamageRoundPhaseGuardPatch
        {
            private static bool Prefix(Character __instance)
            {
                if (!IsEnabled || ZNet.instance == null || !(__instance is Player))
                {
                    return true;
                }

                return IsRoundCombatAllowed();
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.PlacePiece), new[] { typeof(Piece), typeof(Vector3), typeof(Quaternion), typeof(bool), typeof(bool) })]
        public static class PlayerPlacePiecePatch
        {
            private static bool Prefix()
            {
                return !IsEnabled || ZNet.instance == null || LocalArenaEditModeUnlocked;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.RemovePiece))]
        public static class PlayerRemovePiecePatch
        {
            private static bool Prefix(ref bool __result)
            {
                if (!IsEnabled || ZNet.instance == null || LocalArenaEditModeUnlocked)
                {
                    return true;
                }

                __result = false;
                return false;
            }
        }

        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.DropItem), new[] { typeof(Inventory), typeof(ItemDrop.ItemData), typeof(int) })]
        public static class HumanoidDropItemShopGuardPatch
        {
            private static bool Prefix(Humanoid __instance, ItemDrop.ItemData item, ref bool __result)
            {
                if (!IsEnabled || ZNet.instance == null || !(__instance is Player) || item == null)
                {
                    return true;
                }

                if (VikingArsenalFactory.IsShopItem(item))
                {
                    __result = false;
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.IsPVPEnabled))]
        public static class PlayerIsPvpEnabledPatch
        {
            private static void Postfix(ref bool __result)
            {
                if (IsEnabled && ZNet.instance != null)
                {
                    __result = true;
                }
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.CanSwitchPVP))]
        public static class PlayerCanSwitchPvpPatch
        {
            private static void Postfix(ref bool __result)
            {
                if (IsEnabled && ZNet.instance != null)
                {
                    __result = false;
                }
            }
        }
    }
}
