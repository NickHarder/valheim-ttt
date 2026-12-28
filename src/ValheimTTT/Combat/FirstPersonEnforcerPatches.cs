using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimTTT.Config;

namespace ValheimTTT.Combat
{
    public static class FirstPersonEnforcerPatches
    {
        private const float AntiWallhackRadius = 0.12f;
        private const float FirstPersonNearClip = 0.05f;

        private static bool _cachedCameraDefaults;
        private static float _origMinDistance = 1f;
        private static float _origMaxDistance = 6f;
        private static float _origNearClip = 0.1f;

        private static bool _hasHeadCullingState;
        private static bool _lastHeadCullingApplied;
        private static VisEquipment? _lastVisEquipment;
        private static readonly List<Renderer> _rendererScratch = new List<Renderer>(16);

        public static bool IsSpectating { get; set; }

        private static bool IsEnabled => TttSessionGate.IsActiveOrHeadlessTest;

        public static void ApplyFirstPersonHeadCulling(VisEquipment? vis, bool shadowsOnly)
        {
            if (vis == null)
            {
                return;
            }

            ShadowCastingMode mode = shadowsOnly ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;

            // CRITICAL: Only cull helmet, beard, hair, and shoulder/cape instances — NEVER touch vis.m_bodyModel.
            SetShadowMode(vis.m_helmetItemInstance, mode);
            SetShadowMode(vis.m_beardItemInstance, mode);
            SetShadowMode(vis.m_hairItemInstance, mode);

            List<GameObject>? shoulders = vis.m_shoulderItemInstances;
            if (shoulders != null)
            {
                for (int i = 0; i < shoulders.Count; i++)
                {
                    SetShadowMode(shoulders[i], mode);
                }
            }
        }

        private static void SetShadowMode(GameObject? instance, ShadowCastingMode mode)
        {
            if (instance == null)
            {
                return;
            }

            _rendererScratch.Clear();
            instance.GetComponentsInChildren(includeInactive: true, _rendererScratch);
            for (int i = 0; i < _rendererScratch.Count; i++)
            {
                Renderer r = _rendererScratch[i];
                if (r != null && r.shadowCastingMode != mode)
                {
                    r.shadowCastingMode = mode;
                }
            }
            _rendererScratch.Clear();
        }

        private static void ApplyHeadCullingIfChanged(VisEquipment? vis, bool shadowsOnly)
        {
            if (_hasHeadCullingState && _lastHeadCullingApplied == shadowsOnly && ReferenceEquals(_lastVisEquipment, vis))
            {
                return;
            }

            _hasHeadCullingState = true;
            _lastHeadCullingApplied = shadowsOnly;
            _lastVisEquipment = vis;
            ApplyFirstPersonHeadCulling(vis, shadowsOnly);
        }

        internal static bool IsFirstPersonLocked => ShouldLockFirstPerson();

        private static bool ShouldLockFirstPerson()
        {
            if (!IsEnabled || IsSpectating)
            {
                return false;
            }

            Player? local = Player.m_localPlayer;
            return local != null && !local.IsDead();
        }

        [HarmonyPatch(typeof(GameCamera), nameof(GameCamera.UpdateCamera), new[] { typeof(float) })]
        public static class GameCameraUpdateCameraFirstPersonPatch
        {
            private static void Postfix(GameCamera __instance)
            {
                if (__instance == null)
                {
                    return;
                }

                Player? local = Player.m_localPlayer;
                if (ShouldLockFirstPerson())
                {
                    if (!_cachedCameraDefaults)
                    {
                        _cachedCameraDefaults = true;
                        _origMinDistance = __instance.m_minDistance > 0.01f ? __instance.m_minDistance : 1f;
                        _origMaxDistance = __instance.m_maxDistance > 0.01f ? __instance.m_maxDistance : 6f;
                        if (__instance.m_camera != null)
                        {
                            _origNearClip = __instance.m_camera.nearClipPlane;
                        }
                    }

                    // Block FreeFly exploit while alive in TTT.
                    __instance.m_freeFly = false;
                    __instance.m_distance = 0f;
                    __instance.m_minDistance = 0f;
                    __instance.m_maxDistance = 0f;

                    if (__instance.m_camera != null)
                    {
                        __instance.m_camera.nearClipPlane = FirstPersonNearClip;
                    }

                    ApplyHeadCullingIfChanged(local?.GetVisEquipment(), shadowsOnly: true);
                }
                else
                {
                    if (_cachedCameraDefaults)
                    {
                        __instance.m_minDistance = _origMinDistance;
                        __instance.m_maxDistance = _origMaxDistance;
                        if (__instance.m_camera != null)
                        {
                            __instance.m_camera.nearClipPlane = _origNearClip;
                        }
                    }

                    ApplyHeadCullingIfChanged(local?.GetVisEquipment(), shadowsOnly: false);
                }
            }
        }

        [HarmonyPatch(typeof(GameCamera), nameof(GameCamera.GetCameraPosition))]
        public static class GameCameraGetCameraPositionFirstPersonPatch
        {
            // Parameterless [HarmonyPatch] because GetCameraPosition uses 'ref Vector3' and 'ref Quaternion'.
            private static void Postfix(GameCamera __instance, ref Vector3 pos, ref Quaternion rot)
            {
                if (!ShouldLockFirstPerson())
                {
                    return;
                }

                Player? local = Player.m_localPlayer;
                if (local == null)
                {
                    return;
                }

                Vector3 forward = rot * Vector3.forward;
                Vector3 spineOrigin = local.transform.position + Vector3.up * 1.45f;
                Vector3 desiredPos = local.GetHeadPoint() + forward * 0.08f;

                int solidMask = __instance != null && __instance.m_blockCameraMask.value != 0
                    ? __instance.m_blockCameraMask.value
                    : Physics.DefaultRaycastLayers;

                Vector3 toDesired = desiredPos - spineOrigin;
                float dist = toDesired.magnitude;
                if (dist > 0.001f)
                {
                    Vector3 dir = toDesired / dist;
                    if (Physics.SphereCast(
                        spineOrigin,
                        AntiWallhackRadius,
                        dir,
                        out RaycastHit hit,
                        dist,
                        solidMask,
                        QueryTriggerInteraction.Ignore))
                    {
                        float clampedDist = Mathf.Max(0f, hit.distance - FirstPersonNearClip);
                        pos = spineOrigin + dir * clampedDist;
                    }
                    else
                    {
                        pos = desiredPos;
                    }
                }
                else
                {
                    pos = desiredPos;
                }

                if (__instance != null && __instance.m_camera != null)
                {
                    __instance.m_camera.nearClipPlane = FirstPersonNearClip;
                }
            }
        }

        [HarmonyPatch(typeof(VisEquipment), nameof(VisEquipment.UpdateEquipmentVisuals))]
        public static class VisEquipmentUpdateVisualsPatch
        {
            private static void Postfix(VisEquipment __instance)
            {
                if (__instance == null)
                {
                    return;
                }

                Player? local = Player.m_localPlayer;
                if (local == null || __instance != local.GetVisEquipment())
                {
                    return;
                }

                bool shadowsOnly = ShouldLockFirstPerson();
                _hasHeadCullingState = true;
                _lastHeadCullingApplied = shadowsOnly;
                _lastVisEquipment = __instance;
                ApplyFirstPersonHeadCulling(__instance, shadowsOnly);
            }
        }
    }
}
