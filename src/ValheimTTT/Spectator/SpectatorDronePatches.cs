using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ValheimTTT.Arena;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Death;
using ValheimTTT.Network;
using ValheimTTT.UI;

namespace ValheimTTT.Spectator
{
    /// <summary>
    /// Provides a smooth 6-DOF spectator drone (WASD, Space/LCtrl, LShift boost, mouse look)
    /// and Left/Right-click living-player orbit mode while the dead avatar stays frozen
    /// in the horizontally-offset holding room. Overrides ZNet reference position to the
    /// arena-clamped drone coordinate while protecting the local avatar ZDO from removal.
    /// </summary>
    public static class SpectatorDronePatches
    {
        private const float DefaultFreeSpeed = 14f;
        private const float BoostFreeSpeed = 32f;
        private const float MouseSensitivity = 2.5f;
        private const float DefaultOrbitDistance = 3.8f;
        private const float OrbitSmoothTime = 0.10f;
        private const float ReferenceClampRadiusXZ = 250f;
        private const float ReferenceClampDeltaY = 150f;
        private const float LiveTargetMaxDriftFromSnapshotSq = 40f * 40f;

        private static readonly List<SpectatorTargetInfo> Targets = new List<SpectatorTargetInfo>();
        private static Vector3 _dronePos;
        private static float _yaw;
        private static float _pitch;
        private static float _freeSpeed = DefaultFreeSpeed;
        private static bool _orbitMode;
        private static int _orbitIndex;
        private static float _orbitDistance = DefaultOrbitDistance;

        private static Vector3 _smoothedFocus;
        private static Vector3 _smoothedFocusVelocity;
        private static bool _smoothedFocusInitialized;

        private static bool _hasExplicitArenaCenter;
        private static float _arenaCenterX;
        private static float _arenaCenterY = TttConstants.ArenaElevationY;
        private static float _arenaCenterZ;
        private static bool _eventsWired;

        // Odin's Raven Scout Mode (6s tethered aerial flight leaving local body frozen in place)
        private const float RavenDefaultSpeed = 16f;
        private const float RavenBoostSpeed = 24f;
        private static Vector3 _ravenAnchorPos;
        private static float _ravenMaxRadius = 32f;
        private static Vector3 _ravenPos;
        private static float _ravenYaw;
        private static float _ravenPitch;
        private static float _ravenEndTime;

        public static bool IsRavenScouting { get; private set; }
        public static float RavenScoutRemainingSeconds { get; private set; }

        public static void WireEvents()
        {
            if (_eventsWired)
            {
                return;
            }

            _eventsWired = true;
            UnicastRpcBus.OnArenaSyncReceived += HandleArenaSyncReceived;
            UnicastRpcBus.OnRavenScoutSyncReceived += HandleRavenScoutSyncReceived;
        }

        private static void HandleRavenScoutSyncReceived(
            bool active,
            float anchorX,
            float anchorY,
            float anchorZ,
            float durationSeconds)
        {
            if (active)
            {
                EnterRavenScoutMode(
                    new Vector3(anchorX, anchorY, anchorZ),
                    durationSeconds > 0.1f ? durationSeconds : 6.0f);
            }
            else
            {
                ExitRavenScoutMode();
            }
        }

        public static void SetArenaCenter(float x, float y, float z)
        {
            _arenaCenterX = x;
            _arenaCenterY = y;
            _arenaCenterZ = z;
            _hasExplicitArenaCenter = true;
        }

        public static void SetArenaCenterXZ(float x, float z)
        {
            _arenaCenterX = x;
            _arenaCenterZ = z;
            if (!_hasExplicitArenaCenter)
            {
                _arenaCenterY = SkyArenaManager.Instance.IsArenaLoaded
                    ? SkyArenaManager.Instance.GetArenaCenter().y
                    : (TttConfig.Instance?.ArenaElevationY.Value ?? TttConstants.ArenaElevationY);
            }

            _hasExplicitArenaCenter = true;
        }

        private static void HandleArenaSyncReceived(ArenaSyncPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            SetArenaCenter(pkt.CenterX, pkt.ElevationY, pkt.CenterZ);
        }

        public static void EnterRavenScoutMode(Vector3 anchorPos, float durationSeconds = 6.0f, float maxRadiusMeters = 32.0f)
        {
            if (SilentDeathPatches.IsLocalPlayerSpectating || SilentDeathPatches.IsLocalDeathPending)
            {
                return;
            }

            WireEvents();

            float safeDuration = Mathf.Clamp(durationSeconds, 1.0f, 30.0f);
            float safeRadius = Mathf.Clamp(maxRadiusMeters, 4.0f, 80.0f);

            _ravenAnchorPos = anchorPos;
            _ravenMaxRadius = safeRadius;
            _ravenPos = anchorPos + new Vector3(0f, 2.2f, 0f);
            RavenScoutRemainingSeconds = safeDuration;
            _ravenEndTime = Time.unscaledTime + safeDuration;
            IsRavenScouting = true;

            if (GameCamera.instance != null)
            {
                Vector3 euler = GameCamera.instance.transform.eulerAngles;
                _ravenYaw = euler.y;
                _ravenPitch = NormalizePitch(euler.x);
            }
            else if (Player.m_localPlayer != null)
            {
                _ravenYaw = Player.m_localPlayer.transform.eulerAngles.y;
                _ravenPitch = 12f;
            }
            else
            {
                _ravenYaw = 0f;
                _ravenPitch = 12f;
            }

            if (!IsUiBlockingCameraInput())
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }

            Player? local = Player.m_localPlayer;
            if (local != null)
            {
                FirstPersonEnforcerPatches.ApplyFirstPersonHeadCulling(local.GetVisEquipment(), shadowsOnly: false);
            }

            try
            {
                ShopTransactionService.TttArsenalRuntime.PlayGadgetCueAt(
                    anchorPos,
                    ShopTransactionService.TttArsenalRuntime.GadgetCueKind.Horn);
            }
            catch
            {
                // Ignore audio cue failures in headless/unit-test environments.
            }

            TttHudOverlay.NotifyToast($"Odin's Raven Flight ({safeDuration:0}s) — WASD/Space/Ctrl fly, RMB/Esc recall", 2.5f);
        }

        public static void ExitRavenScoutMode() => ExitRavenScoutMode(notifyServer: false);

        private static void ExitRavenScoutMode(bool notifyServer)
        {
            bool wasScouting = IsRavenScouting;
            IsRavenScouting = false;
            RavenScoutRemainingSeconds = 0f;
            _ravenEndTime = 0f;

            if (wasScouting)
            {
                Player? local = Player.m_localPlayer;
                if (local != null && !local.IsDead() && !SilentDeathPatches.IsLocalPlayerSpectating)
                {
                    FirstPersonEnforcerPatches.ApplyFirstPersonHeadCulling(local.GetVisEquipment(), shadowsOnly: true);
                }

                if (notifyServer && ZNet.instance != null && ZRoutedRpc.instance != null)
                {
                    UnicastRpcBus.SendSpecialGadget(SpecialGadgetEvent.CancelRavenScout, 0UL, 0f, 0f, 0f);
                }
            }
        }

        private static void StepRavenScout(float dt)
        {
            Player? local = Player.m_localPlayer;
            if (local == null ||
                local.IsDead() ||
                SilentDeathPatches.IsLocalPlayerSpectating ||
                SilentDeathPatches.IsLocalDeathPending ||
                TttHudOverlay.CurrentRoundState.Phase != RoundPhase.Active)
            {
                ExitRavenScoutMode();
                return;
            }

            RavenScoutRemainingSeconds = Mathf.Max(0f, _ravenEndTime - Time.unscaledTime);
            if (RavenScoutRemainingSeconds <= 0f)
            {
                ExitRavenScoutMode();
                return;
            }

            if (!IsUiBlockingCameraInput())
            {
                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    AnonymityHudPatches.MarkEscapeConsumed();
                    ExitRavenScoutMode(notifyServer: true);
                    return;
                }

                if (Input.GetMouseButtonDown(1))
                {
                    ExitRavenScoutMode(notifyServer: true);
                    return;
                }

                _ravenYaw += Input.GetAxis("Mouse X") * MouseSensitivity;
                _ravenPitch = Mathf.Clamp(_ravenPitch - Input.GetAxis("Mouse Y") * MouseSensitivity, -89f, 89f);

                Quaternion rot = Quaternion.Euler(_ravenPitch, _ravenYaw, 0f);
                Vector3 move = Vector3.zero;
                if (Input.GetKey(KeyCode.W)) move += rot * Vector3.forward;
                if (Input.GetKey(KeyCode.S)) move -= rot * Vector3.forward;
                if (Input.GetKey(KeyCode.D)) move += rot * Vector3.right;
                if (Input.GetKey(KeyCode.A)) move -= rot * Vector3.right;
                if (Input.GetKey(KeyCode.Space)) move += Vector3.up;
                if (Input.GetKey(KeyCode.LeftControl)) move += Vector3.down;

                if (move.sqrMagnitude > 1f)
                {
                    move.Normalize();
                }

                float speed = Input.GetKey(KeyCode.LeftShift) ? RavenBoostSpeed : RavenDefaultSpeed;
                _ravenPos += move * (speed * dt);
            }

            // Clamp strictly within maxRadiusMeters sphere around the player's anchor position.
            Vector3 offset = _ravenPos - _ravenAnchorPos;
            float maxSq = _ravenMaxRadius * _ravenMaxRadius;
            if (offset.sqrMagnitude > maxSq)
            {
                _ravenPos = _ravenAnchorPos + offset.normalized * _ravenMaxRadius;
            }
        }

        public static void EnterSpectator(Vector3 deathPos)
        {
            ExitRavenScoutMode();
            WireEvents();

            SilentDeathPatches.IsLocalPlayerSpectating = true;
            SilentDeathPatches.ClearLocalDeathPending();
            FirstPersonEnforcerPatches.IsSpectating = true;

            CorpseInspectModal.Hide();
            if (InventoryGui.instance != null)
            {
                InventoryGui.instance.Hide();
            }

            if (TextInput.instance != null)
            {
                TextInput.instance.Hide();
            }

            if (!IsUiBlockingCameraInput())
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }

            _dronePos = deathPos + new Vector3(0f, 1.8f, 0f);
            _orbitMode = false;
            _orbitIndex = 0;
            _smoothedFocusInitialized = false;
            _smoothedFocusVelocity = Vector3.zero;

            if (GameCamera.instance != null)
            {
                Vector3 euler = GameCamera.instance.transform.eulerAngles;
                _yaw = euler.y;
                _pitch = NormalizePitch(euler.x);
            }
            else
            {
                _yaw = 0f;
                _pitch = 15f;
            }
        }

        public static void ExitSpectator()
        {
            ExitRavenScoutMode();
            SilentDeathPatches.IsLocalPlayerSpectating = false;
            SilentDeathPatches.ResetLocalDeathLatch();
            FirstPersonEnforcerPatches.IsSpectating = false;
            _orbitMode = false;
            _orbitIndex = 0;
            _smoothedFocusInitialized = false;
            _smoothedFocusVelocity = Vector3.zero;
            Targets.Clear();
        }

        public static (bool IsOrbiting, string TargetName, HealthBracket TargetBracket, TttRole TargetRole) GetHudStatus()
        {
            if (_orbitMode && Targets.Count > 0)
            {
                int idx = Mathf.Clamp(_orbitIndex, 0, Targets.Count - 1);
                SpectatorTargetInfo target = Targets[idx];
                if (target != null)
                {
                    return (true, target.Name ?? string.Empty, target.HealthBracket, target.KnownRole);
                }
            }

            return (false, string.Empty, HealthBracket.Healthy, TttRole.None);
        }

        public static void UpdateTargets(IReadOnlyList<SpectatorTargetInfo> targets)
        {
            ulong previousSteamId = 0UL;
            if (_orbitMode && _orbitIndex >= 0 && _orbitIndex < Targets.Count)
            {
                previousSteamId = Targets[_orbitIndex].SteamId;
            }

            Targets.Clear();
            if (targets != null)
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    if (targets[i] != null)
                    {
                        Targets.Add(targets[i]);
                    }
                }
            }

            if (Targets.Count == 0)
            {
                _orbitMode = false;
                _orbitIndex = 0;
                _smoothedFocusInitialized = false;
                _smoothedFocusVelocity = Vector3.zero;
                return;
            }

            if (previousSteamId != 0UL)
            {
                int found = -1;
                for (int i = 0; i < Targets.Count; i++)
                {
                    if (Targets[i].SteamId == previousSteamId)
                    {
                        found = i;
                        break;
                    }
                }

                if (found >= 0)
                {
                    _orbitIndex = found;
                    return;
                }
            }

            if (_orbitIndex >= Targets.Count)
            {
                _orbitIndex = 0;
            }
        }

        private static Vector3 GetActiveArenaCenter()
        {
            if (_hasExplicitArenaCenter)
            {
                return new Vector3(_arenaCenterX, _arenaCenterY, _arenaCenterZ);
            }

            if (SkyArenaManager.Instance.IsArenaLoaded)
            {
                (float cx, float cy, float cz) = SkyArenaManager.Instance.GetArenaCenter();
                return new Vector3(cx, cy, cz);
            }

            float cfgX = TttConfig.Instance?.ArenaCenterX.Value ?? 0f;
            float cfgY = TttConfig.Instance?.ArenaElevationY.Value ?? TttConstants.ArenaElevationY;
            float cfgZ = TttConfig.Instance?.ArenaCenterZ.Value ?? 0f;
            return new Vector3(cfgX, cfgY, cfgZ);
        }

        private static Vector3 ClampReferencePositionToArena(Vector3 rawPos)
        {
            Vector3 center = GetActiveArenaCenter();
            Vector2 deltaXZ = new Vector2(rawPos.x - center.x, rawPos.z - center.z);
            float maxSq = ReferenceClampRadiusXZ * ReferenceClampRadiusXZ;
            if (deltaXZ.sqrMagnitude > maxSq)
            {
                deltaXZ = deltaXZ.normalized * ReferenceClampRadiusXZ;
            }

            float clampedY = Mathf.Clamp(rawPos.y, center.y - ReferenceClampDeltaY, center.y + ReferenceClampDeltaY);
            return new Vector3(center.x + deltaXZ.x, clampedY, center.z + deltaXZ.y);
        }

        private static Vector3 ResolveLiveTargetPosition(SpectatorTargetInfo target)
        {
            Vector3 snapshotPos = new Vector3(target.PosX, target.PosY, target.PosZ);

            List<Player> players = Player.GetAllPlayers();
            if (players == null || players.Count == 0)
            {
                return snapshotPos;
            }

            ZDOID targetCharId = ZDOID.None;
            if (target.SteamId != 0UL && ZNet.instance != null && ZNet.instance.m_players != null)
            {
                for (int i = 0; i < ZNet.instance.m_players.Count; i++)
                {
                    ZNet.PlayerInfo info = ZNet.instance.m_players[i];
                    if (info.m_userInfo.m_id.IsValid
                        && info.m_userInfo.m_id.TryParseAsUInt64(out ulong pSteamId)
                        && pSteamId == target.SteamId)
                    {
                        targetCharId = info.m_characterID;
                        break;
                    }
                }
            }

            Player? nameFallback = null;
            for (int i = 0; i < players.Count; i++)
            {
                Player p = players[i];
                if (p == null || p == Player.m_localPlayer)
                {
                    continue;
                }

                if (!targetCharId.IsNone() && p.GetZDOID() == targetCharId)
                {
                    Vector3 livePos = p.transform.position;
                    if ((livePos - snapshotPos).sqrMagnitude <= LiveTargetMaxDriftFromSnapshotSq)
                    {
                        return livePos;
                    }

                    return snapshotPos;
                }

                if (nameFallback == null
                    && !string.IsNullOrEmpty(target.Name)
                    && string.Equals(p.GetPlayerName(), target.Name, StringComparison.Ordinal))
                {
                    nameFallback = p;
                }
            }

            if (nameFallback != null)
            {
                Vector3 livePos = nameFallback.transform.position;
                if ((livePos - snapshotPos).sqrMagnitude <= LiveTargetMaxDriftFromSnapshotSq)
                {
                    return livePos;
                }
            }

            return snapshotPos;
        }

        private static bool IsUiBlockingCameraInput()
        {
            if (CorpseInspectModal.IsOpen
                || BuyMenuModal.IsOpen
                || ScoreboardModal.IsPostSummaryInteractive
                || TttHostMenuModal.IsOpen
                || TttQuickCalloutWheel.IsOpen
                || ShopTransactionService.IsDefuseModalOpen)
            {
                return true;
            }

            if (Menu.IsVisible()
                || Console.IsVisible()
                || TextInput.IsVisible()
                || (InventoryGui.instance != null && InventoryGui.IsVisible()))
            {
                return true;
            }

            if (Chat.instance != null && Chat.instance.HasFocus())
            {
                return true;
            }

            return false;
        }

        private static void TryCovertSpectatorCorpseSearch()
        {
            Quaternion droneRot = Quaternion.Euler(_pitch, _yaw, 0f);
            Vector3 forward = droneRot * Vector3.forward;
            TttCorpseComponent? corpse = null;

            if (Physics.Raycast(_dronePos, forward, out RaycastHit hit, 7.0f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide))
            {
                corpse = hit.collider != null ? hit.collider.GetComponentInParent<TttCorpseComponent>() : null;
            }

            if (corpse == null && Physics.SphereCast(_dronePos, 0.45f, forward, out RaycastHit sphereHit, 7.0f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide))
            {
                corpse = sphereHit.collider != null ? sphereHit.collider.GetComponentInParent<TttCorpseComponent>() : null;
            }

            if (corpse != null && corpse.CorpseUid > 0)
            {
                UnicastRpcBus.SendSearchCorpse(corpse.CorpseUid, covert: true);
            }
        }

        private static float NormalizePitch(float rawEulerX)
        {
            float p = rawEulerX;
            if (p > 180f)
            {
                p -= 360f;
            }

            return Mathf.Clamp(p, -89f, 89f);
        }

        private static void StepDrone(float dt)
        {
            if (!IsUiBlockingCameraInput())
            {
                _yaw += Input.GetAxis("Mouse X") * MouseSensitivity;
                _pitch = Mathf.Clamp(_pitch - Input.GetAxis("Mouse Y") * MouseSensitivity, -89f, 89f);

                if (Input.GetKeyDown(KeyCode.E))
                {
                    TryCovertSpectatorCorpseSearch();
                }

                if (Input.GetMouseButtonDown(0) && Targets.Count > 0)
                {
                    if (!_orbitMode)
                    {
                        _orbitMode = true;
                        _orbitIndex = 0;
                        _smoothedFocusInitialized = false;
                        _smoothedFocusVelocity = Vector3.zero;
                    }
                    else
                    {
                        _orbitIndex = (_orbitIndex + 1) % Targets.Count;
                    }
                }
                else if (Input.GetMouseButtonDown(1) && Targets.Count > 0)
                {
                    if (!_orbitMode)
                    {
                        _orbitMode = true;
                        _orbitIndex = Targets.Count - 1;
                        _smoothedFocusInitialized = false;
                        _smoothedFocusVelocity = Vector3.zero;
                    }
                    else
                    {
                        _orbitIndex = (_orbitIndex - 1 + Targets.Count) % Targets.Count;
                    }
                }

                float scroll = Input.GetAxis("Mouse ScrollWheel");
                if (Mathf.Abs(scroll) > 0.0001f)
                {
                    if (_orbitMode)
                    {
                        _orbitDistance = Mathf.Clamp(_orbitDistance - scroll * 4f, 1.5f, 10f);
                    }
                    else
                    {
                        _freeSpeed = Mathf.Clamp(_freeSpeed + scroll * 10f, 4f, 45f);
                    }
                }

                bool manualMove = Input.GetKey(KeyCode.W)
                    || Input.GetKey(KeyCode.A)
                    || Input.GetKey(KeyCode.S)
                    || Input.GetKey(KeyCode.D)
                    || Input.GetKey(KeyCode.Space)
                    || Input.GetKey(KeyCode.LeftControl);

                if (manualMove && _orbitMode)
                {
                    _orbitMode = false;
                    _smoothedFocusInitialized = false;
                    _smoothedFocusVelocity = Vector3.zero;
                }

                if (!_orbitMode)
                {
                    Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
                    Vector3 move = Vector3.zero;
                    if (Input.GetKey(KeyCode.W)) move += rot * Vector3.forward;
                    if (Input.GetKey(KeyCode.S)) move -= rot * Vector3.forward;
                    if (Input.GetKey(KeyCode.D)) move += rot * Vector3.right;
                    if (Input.GetKey(KeyCode.A)) move -= rot * Vector3.right;
                    if (Input.GetKey(KeyCode.Space)) move += Vector3.up;
                    if (Input.GetKey(KeyCode.LeftControl)) move += Vector3.down;

                    if (move.sqrMagnitude > 1f)
                    {
                        move.Normalize();
                    }

                    float speed = Input.GetKey(KeyCode.LeftShift) ? BoostFreeSpeed : _freeSpeed;
                    _dronePos += move * (speed * dt);
                }
            }

            if (_orbitMode)
            {
                if (Targets.Count == 0)
                {
                    _orbitMode = false;
                    _smoothedFocusInitialized = false;
                    _smoothedFocusVelocity = Vector3.zero;
                }
                else
                {
                    int idx = Mathf.Clamp(_orbitIndex, 0, Targets.Count - 1);
                    SpectatorTargetInfo target = Targets[idx];
                    Vector3 liveBasePos = ResolveLiveTargetPosition(target);
                    Vector3 desiredFocus = liveBasePos + new Vector3(0f, 1.5f, 0f);

                    if (!_smoothedFocusInitialized)
                    {
                        _smoothedFocus = desiredFocus;
                        _smoothedFocusVelocity = Vector3.zero;
                        _smoothedFocusInitialized = true;
                    }
                    else
                    {
                        float safeDt = Mathf.Max(0.0001f, dt);
                        _smoothedFocus = Vector3.SmoothDamp(
                            _smoothedFocus,
                            desiredFocus,
                            ref _smoothedFocusVelocity,
                            OrbitSmoothTime,
                            Mathf.Infinity,
                            safeDt);
                    }

                    Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
                    _dronePos = _smoothedFocus - (rot * Vector3.forward) * _orbitDistance;
                }
            }
        }

        [HarmonyPatch(typeof(ZNet), nameof(ZNet.SetReferencePosition))]
        public static class ZNetSetReferencePositionSpectatorPatch
        {
            [HarmonyPrefix]
            private static void Prefix(ref Vector3 pos)
            {
                if (!SilentDeathPatches.IsTttSessionActive || !SilentDeathPatches.IsLocalPlayerSpectating)
                {
                    return;
                }

                pos = ClampReferencePositionToArena(_dronePos);
            }
        }

        [HarmonyPatch(typeof(ZNetScene), nameof(ZNetScene.RemoveObjects))]
        public static class ZNetSceneRemoveObjectsSpectatorPatch
        {
            [HarmonyPrefix]
            private static void Prefix(List<ZDO> currentNearObjects)
            {
                if (!SilentDeathPatches.IsTttSessionActive || !SilentDeathPatches.IsLocalPlayerSpectating)
                {
                    return;
                }

                Player? local = Player.m_localPlayer;
                if (local == null || local.m_nview == null || !local.m_nview.IsValid())
                {
                    return;
                }

                ZDO? localZdo = local.m_nview.GetZDO();
                if (localZdo != null && currentNearObjects != null && !currentNearObjects.Contains(localZdo))
                {
                    currentNearObjects.Add(localZdo);
                }
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.TakeInput))]
        public static class PlayerTakeInputRavenScoutPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Player __instance, ref bool __result)
            {
                if (SilentDeathPatches.IsTttSessionActive
                    && IsRavenScouting
                    && !SilentDeathPatches.IsLocalPlayerSpectating
                    && __instance == Player.m_localPlayer)
                {
                    __result = false;
                    return false;
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(GameCamera), nameof(GameCamera.UpdateCamera))]
        [HarmonyPriority(Priority.High)]
        public static class GameCameraUpdateCameraSpectatorPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(GameCamera __instance, float dt)
            {
                if (!SilentDeathPatches.IsTttSessionActive)
                {
                    return true;
                }

                if (SilentDeathPatches.IsLocalPlayerSpectating)
                {
                    StepDrone(dt);

                    if (__instance != null)
                    {
                        Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
                        __instance.transform.position = _dronePos;
                        __instance.transform.rotation = rot;
                        __instance.UpdateListner();
                    }

                    return false;
                }

                if (IsRavenScouting)
                {
                    StepRavenScout(dt);

                    if (IsRavenScouting && __instance != null)
                    {
                        Quaternion rot = Quaternion.Euler(_ravenPitch, _ravenYaw, 0f);
                        __instance.transform.position = _ravenPos;
                        __instance.transform.rotation = rot;
                        __instance.UpdateListner();
                        return false;
                    }
                }

                return true;
            }
        }

        [HarmonyPatch(typeof(GameCamera), nameof(GameCamera.GetCameraPosition))]
        [HarmonyPriority(Priority.High)]
        public static class GameCameraGetCameraPositionSpectatorPatch
        {
            // Parameterless [HarmonyPatch] because GetCameraPosition uses ByRef (out) parameters.
            [HarmonyPrefix]
            private static bool Prefix(ref Vector3 pos, ref Quaternion rot)
            {
                if (!SilentDeathPatches.IsTttSessionActive)
                {
                    return true;
                }

                if (SilentDeathPatches.IsLocalPlayerSpectating)
                {
                    pos = _dronePos;
                    rot = Quaternion.Euler(_pitch, _yaw, 0f);
                    return false;
                }

                if (IsRavenScouting)
                {
                    pos = _ravenPos;
                    rot = Quaternion.Euler(_ravenPitch, _ravenYaw, 0f);
                    return false;
                }

                return true;
            }

            [HarmonyPostfix]
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(ref Vector3 pos, ref Quaternion rot)
            {
                if (SilentDeathPatches.IsTttSessionActive && IsRavenScouting && !SilentDeathPatches.IsLocalPlayerSpectating)
                {
                    pos = _ravenPos;
                    rot = Quaternion.Euler(_ravenPitch, _ravenYaw, 0f);
                }
            }
        }
    }
}
