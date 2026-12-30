using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Death;
using ValheimTTT.UI;
using ValheimTTT.Voice;

namespace ValheimTTT.Spectator
{
    /// <summary>
    /// Isolates dead player avatars in a horizontally-offset holding room (>6 ZDO zones away)
    /// with distantTeleport: false and kinematic physics freeze so zero dead-player ZDOs
    /// replicate into living players' active arena zones and transitions have zero blackout.
    /// Also coordinates late-joiner pending spawn application, kinematic floor-wait on sky
    /// arena pads, and Prep-phase loadout reset.
    /// </summary>
    public static class HoldingRoomManager
    {
        private const float FloorWaitTimeoutSeconds = 1.2f;

        private static HoldingRoomFloorWaitDriver? _driver;
        private static bool _hasHoldingRoomCenter;
        private static float _lastArenaCenterX;
        private static float _lastArenaCenterZ;
        private static ZPackage? _savedCharacterSnapshot;
        private static bool _hasSavedPreTttPose;
        private static Vector3 _savedPreTttPosition;
        private static Quaternion _savedPreTttRotation;
        private static float _savedPreTttHealth;
        private static float _savedPreTttStamina;

        public static bool HasCharacterSnapshot => _savedCharacterSnapshot != null;

        /// <summary>
        /// Pure-C# holding-room coordinate helper (testable on net8.0 without UnityEngine).
        /// ZoneSystem.GetZone hashes 2D (X, Z) only, so +9600m X and +9600m Z puts dead
        /// players 150 zones away from the active arena.
        /// </summary>
        public static (float x, float y, float z) ComputeHoldingRoomPosition(float arenaCenterX, float arenaCenterZ)
        {
            return (
                arenaCenterX + TttConstants.HoldingRoomOffsetX,
                TttConstants.HoldingRoomY,
                arenaCenterZ + TttConstants.HoldingRoomOffsetZ
            );
        }

        public static void MoveLocalPlayerToHoldingRoom(float arenaCenterX, float arenaCenterZ)
        {
            _hasHoldingRoomCenter = true;
            _lastArenaCenterX = arenaCenterX;
            _lastArenaCenterZ = arenaCenterZ;

            _driver?.ClearPendingAndFloorWait();

            SilentDeathPatches.SuppressBlackScreenForSeconds(3.0f);
            SpectatorDronePatches.SetArenaCenterXZ(arenaCenterX, arenaCenterZ);

            // Force-close interactive UI overlays on death/holding-room transition.
            CorpseInspectModal.Hide();
            if (InventoryGui.instance != null)
            {
                InventoryGui.instance.Hide();
            }

            if (TextInput.instance != null)
            {
                TextInput.instance.Hide();
            }

            if (Minimap.instance != null)
            {
                Minimap.instance.SetMapMode(Minimap.MapMode.Small);
            }

            Player? local = Player.m_localPlayer;
            if (local == null)
            {
                return;
            }

            (float x, float y, float z) = ComputeHoldingRoomPosition(arenaCenterX, arenaCenterZ);
            Vector3 holdingPos = new Vector3(x, y, z);

            local.RPC_TeleportTo(0L, holdingPos, Quaternion.identity, distantTeleport: false);
            local.transform.position = holdingPos;
            local.transform.rotation = Quaternion.identity;
            local.m_teleporting = false;
            local.m_maxAirAltitude = holdingPos.y;
            local.GetSEMan()?.RemoveAllStatusEffects();

            if (local.m_body != null)
            {
                local.m_body.position = holdingPos;
                local.m_body.linearVelocity = Vector3.zero;
                local.m_body.angularVelocity = Vector3.zero;
                local.m_body.isKinematic = true;
                local.m_body.useGravity = false;
            }
        }

        public static void RestoreLocalPlayerFromHoldingRoom(Vector3 spawnPos, Quaternion spawnRot)
        {
            ApplyServerSpawnTeleport(spawnPos, spawnRot, resetLoadout: false);
        }

        /// <summary>
        /// Captures the local character's pre-TTT state in RAM before the first arena inventory wipe
        /// so the player's survival gear/appearance can be restored on exit.
        /// </summary>
        public static void CaptureCharacterSnapshotIfNeeded(Player? local)
        {
            if (_savedCharacterSnapshot != null || local == null)
            {
                return;
            }

            try
            {
                var snapshotPkg = new ZPackage();
                local.Save(snapshotPkg);
                _savedCharacterSnapshot = snapshotPkg;
                _savedPreTttPosition = local.transform.position;
                _savedPreTttRotation = local.transform.rotation;
                _savedPreTttHealth = local.GetHealth();
                _savedPreTttStamina = local.m_stamina;
                _hasSavedPreTttPose = true;
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimTTT] Failed to capture in-memory character snapshot: {ex.Message}");
            }
        }

        /// <summary>
        /// Restores the local character from the pre-TTT in-memory ZPackage snapshot if captured,
        /// including pre-TTT inventory, position, rotation, and vitals.
        /// </summary>
        public static bool TryRestoreCharacterSnapshot(Player? local)
        {
            if (_savedCharacterSnapshot == null || local == null)
            {
                return false;
            }

            try
            {
                _driver?.ClearPendingAndFloorWait();

                byte[] data = _savedCharacterSnapshot.GetArray();
                if (data == null || data.Length == 0)
                {
                    return false;
                }

                var restorePkg = new ZPackage(data);
                local.UnequipAllItems();
                local.Load(restorePkg);

                Vector3 restoredPos = _hasSavedPreTttPose ? _savedPreTttPosition : local.transform.position;
                Quaternion restoredRot = _hasSavedPreTttPose ? _savedPreTttRotation : local.transform.rotation;

                local.transform.position = restoredPos;
                local.transform.rotation = restoredRot;
                local.m_teleporting = false;
                local.m_maxAirAltitude = restoredPos.y;

                if (local.m_body != null)
                {
                    local.m_body.isKinematic = false;
                    local.m_body.useGravity = true;
                    local.m_body.position = restoredPos;
                    local.m_body.rotation = restoredRot;
                    local.m_body.linearVelocity = Vector3.zero;
                    local.m_body.angularVelocity = Vector3.zero;
                }

                if (local.m_nview != null && local.m_nview.IsValid())
                {
                    local.m_nview.GetZDO()?.SetPosition(restoredPos);
                }

                ZNet.instance?.SetReferencePosition(restoredPos);

                if (_hasSavedPreTttPose)
                {
                    if (_savedPreTttHealth > 0f)
                    {
                        local.SetHealth(_savedPreTttHealth);
                    }

                    if (_savedPreTttStamina >= 0f)
                    {
                        local.m_stamina = _savedPreTttStamina;
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimTTT] Failed to restore in-memory character snapshot: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Restores the local player's pre-TTT inventory, position, and vitals from RAM snapshot,
        /// then temporarily lifts the profile-save gate to persist the restored survival character cleanly.
        /// </summary>
        public static void RestoreAndSaveLocalPlayer(Player? player)
        {
            _driver?.ClearPendingAndFloorWait();

            if (player == null)
            {
                return;
            }

            if (!TryRestoreCharacterSnapshot(player))
            {
                return;
            }

            TttSessionGate.AllowProfileSaveDuringCleanup = true;
            try
            {
                Game.instance?.SavePlayerProfile(false, false);
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimTTT] Failed to save restored player profile during cleanup: {ex.Message}");
            }
            finally
            {
                TttSessionGate.AllowProfileSaveDuringCleanup = false;
            }

            // Clear snapshot after a successful restore so a subsequent TTT leg in the same world
            // captures a fresh survival snapshot.
            ClearCharacterSnapshot();
        }

        public static void ClearCharacterSnapshot()
        {
            _savedCharacterSnapshot = null;
            _hasSavedPreTttPose = false;
        }

        /// <summary>
        /// Applies a server-authoritative mid-round mode respawn (e.g. Phantom revive, Infection conversion,
        /// or Infected respawn) with clamped HP and optional starter weapon grant/equip.
        /// </summary>
        public static void ApplyMidRoundModeRespawn(MidRoundRespawnPacket? pkt)
        {
            if (pkt == null)
            {
                return;
            }

            if (pkt.NewRole != TttRole.None)
            {
                CorpseInspectModal.LocalPlayerRole = pkt.NewRole;
                ChatIsolationPatches.LocalRole = pkt.NewRole;
            }

            Vector3 spawnPos = new Vector3(pkt.X, pkt.Y, pkt.Z);
            Quaternion spawnRot = Quaternion.Euler(0f, pkt.Yaw, 0f);
            float clampedHp = Mathf.Clamp(pkt.Hp, 1f, TttConstants.NormalizedMaxHp);

            Player? local = Player.m_localPlayer;
            if (local == null)
            {
                HoldingRoomFloorWaitDriver? driver = EnsureDriver();
                driver?.QueuePendingModeRespawn(pkt);
                ApplyServerSpawnTeleport(spawnPos, spawnRot, pkt.ResetLoadout);
                return;
            }

            ApplyServerSpawnTeleport(spawnPos, spawnRot, pkt.ResetLoadout);

            local.SetHealth(clampedHp);

            if (!string.IsNullOrWhiteSpace(pkt.StarterWeaponPrefab))
            {
                GrantAndEquipStarterWeapon(local, pkt.StarterWeaponPrefab.Trim(), pkt.ResetLoadout);
            }
        }

        public static void ApplyServerSpawnTeleport(Vector3 spawnPos, Quaternion spawnRot, bool resetLoadout)
        {
            SilentDeathPatches.SuppressBlackScreenForSeconds(3.0f);
            SpectatorDronePatches.ExitSpectator();
            SilentDeathPatches.ResetLocalDeathLatch();

            Player? local = Player.m_localPlayer;
            if (local == null)
            {
                HoldingRoomFloorWaitDriver? driver = EnsureDriver();
                driver?.QueuePendingSpawn(spawnPos, spawnRot, resetLoadout);
                return;
            }

            local.transform.position = spawnPos;
            local.transform.rotation = spawnRot;
            local.m_teleporting = false;

            if (local.m_body != null)
            {
                local.m_body.position = spawnPos;
                local.m_body.rotation = spawnRot;
                local.m_body.linearVelocity = Vector3.zero;
                local.m_body.angularVelocity = Vector3.zero;
                local.m_body.isKinematic = true;
                local.m_body.useGravity = false;
            }

            if (local.m_nview != null && local.m_nview.IsValid())
            {
                local.m_nview.GetZDO()?.SetPosition(spawnPos);
            }

            ZNet.instance?.SetReferencePosition(spawnPos);
            local.m_maxAirAltitude = spawnPos.y;
            local.GetSEMan()?.RemoveAllStatusEffects();

            if (local.m_visual != null)
            {
                local.m_visual.SetActive(true);
            }

            local.SetHealth(TttConstants.NormalizedMaxHp);
            local.m_stamina = TttConstants.NormalizedMaxStamina;

            if (resetLoadout)
            {
                ResetLocalPlayerLoadoutForPrep(local);
            }

            HoldingRoomFloorWaitDriver? waitDriver = EnsureDriver();
            if (waitDriver != null)
            {
                waitDriver.BeginFloorWait(spawnPos);
            }
            else if (local.m_body != null)
            {
                local.m_body.isKinematic = false;
                local.m_body.useGravity = true;
            }
        }

        public static void OnLocalPlayerSpawned(Player local)
        {
            if (local == null || !SilentDeathPatches.IsTttSessionActive)
            {
                return;
            }

            if (SilentDeathPatches.IsLocalPlayerSpectating)
            {
                float centerX = _hasHoldingRoomCenter
                    ? _lastArenaCenterX
                    : (TttConfig.Instance?.ArenaCenterX.Value ?? 0f);
                float centerZ = _hasHoldingRoomCenter
                    ? _lastArenaCenterZ
                    : (TttConfig.Instance?.ArenaCenterZ.Value ?? 0f);
                MoveLocalPlayerToHoldingRoom(centerX, centerZ);
                return;
            }

            if (_driver != null && _driver.TryConsumePendingModeRespawn(out MidRoundRespawnPacket? pendingModePkt) && pendingModePkt != null)
            {
                ApplyMidRoundModeRespawn(pendingModePkt);
                return;
            }

            if (_driver != null && _driver.TryConsumePendingSpawn(out Vector3 pos, out Quaternion rot, out bool resetLoadout))
            {
                ApplyServerSpawnTeleport(pos, rot, resetLoadout);
            }
        }

        public static void ResetOnShutdown()
        {
            _driver?.ClearPendingAndFloorWait();
            _hasHoldingRoomCenter = false;
            ClearCharacterSnapshot();

            Player? local = Player.m_localPlayer;
            if (local != null && local.m_body != null)
            {
                local.m_body.isKinematic = false;
                local.m_body.useGravity = true;
            }
        }

        private static void GrantAndEquipStarterWeapon(Player local, string prefabName, bool ensureCrossbowAmmo)
        {
            Inventory? inv = local.GetInventory();
            if (inv == null || string.IsNullOrWhiteSpace(prefabName))
            {
                return;
            }

            GameObject? prefab = ObjectDB.instance != null
                ? ObjectDB.instance.GetItemPrefab(prefabName)
                : null;
            if (prefab == null && ZNetScene.instance != null)
            {
                prefab = ZNetScene.instance.GetPrefab(prefabName);
            }

            if (prefab == null)
            {
                return;
            }

            ItemDrop.ItemData? targetItem = FindInventoryItemByPrefab(inv, prefabName);
            if (targetItem == null && inv.AddItem(prefab, 1))
            {
                targetItem = FindInventoryItemByPrefab(inv, prefabName);
            }

            if (targetItem != null)
            {
                local.EquipItem(targetItem, triggerEquipEffects: false);
            }

            if (ensureCrossbowAmmo &&
                (prefabName.IndexOf("Crossbow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 prefabName.IndexOf("Arbalest", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 prefabName.IndexOf("Repeater", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 prefabName.IndexOf("Blunderbuss", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                GameObject? boltPrefab = ObjectDB.instance != null
                    ? ObjectDB.instance.GetItemPrefab("BoltBone")
                    : null;
                if (boltPrefab == null && ZNetScene.instance != null)
                {
                    boltPrefab = ZNetScene.instance.GetPrefab("BoltBone");
                }

                if (boltPrefab != null && FindInventoryItemByPrefab(inv, "BoltBone") == null)
                {
                    inv.AddItem(boltPrefab, 20);
                }
            }
        }

        private static ItemDrop.ItemData? FindInventoryItemByPrefab(Inventory inv, string prefabName)
        {
            List<ItemDrop.ItemData>? items = inv.GetAllItems();
            if (items == null)
            {
                return null;
            }

            for (int i = items.Count - 1; i >= 0; i--)
            {
                ItemDrop.ItemData? item = items[i];
                if (item == null || item.m_dropPrefab == null)
                {
                    continue;
                }

                string itemPrefabName = item.m_dropPrefab.name;
                if (itemPrefabName.EndsWith("(Clone)", StringComparison.Ordinal))
                {
                    itemPrefabName = itemPrefabName.Substring(0, itemPrefabName.Length - 7).Trim();
                }

                if (string.Equals(itemPrefabName, prefabName, StringComparison.OrdinalIgnoreCase))
                {
                    return item;
                }
            }

            return null;
        }

        private static void ResetLocalPlayerLoadoutForPrep(Player local)
        {
            // Snapshot original survival character in RAM before the very first inv.RemoveAll() of the session.
            CaptureCharacterSnapshotIfNeeded(local);

            local.UnequipAllItems();

            Inventory? inv = local.GetInventory();
            if (inv != null)
            {
                inv.RemoveAll();

                GameObject? crowbarPrefab = ObjectDB.instance != null
                    ? ObjectDB.instance.GetItemPrefab("TTT_Crowbar")
                    : null;
                if (crowbarPrefab == null && ZNetScene.instance != null)
                {
                    crowbarPrefab = ZNetScene.instance.GetPrefab("TTT_Crowbar");
                }

                if (crowbarPrefab != null && inv.AddItem(crowbarPrefab, 1))
                {
                    List<ItemDrop.ItemData>? items = inv.GetAllItems();
                    if (items != null && items.Count > 0 && items[0] != null)
                    {
                        local.EquipItem(items[0], triggerEquipEffects: false);
                    }
                }
            }

            TttHudOverlay.NotifyToast("Round Prep — Loadout reset & Viking Crowbar equipped", 3f);
        }

        private static HoldingRoomFloorWaitDriver? EnsureDriver()
        {
            if (_driver != null)
            {
                return _driver;
            }

            if (GUIManager.IsHeadless())
            {
                return null;
            }

            var go = new GameObject("ValheimTTT_HoldingRoomFloorWaitDriver");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _driver = go.AddComponent<HoldingRoomFloorWaitDriver>();
            return _driver;
        }

        /// <summary>
        /// Persistent client helper holding late-joiner pending spawn requests and a brief
        /// kinematic floor-wait until streamed sky-arena floor colliders exist beneath the player.
        /// </summary>
        private sealed class HoldingRoomFloorWaitDriver : MonoBehaviour
        {
            private static readonly RaycastHit[] FloorHits = new RaycastHit[8];

            private bool _hasPendingSpawn;
            private Vector3 _pendingSpawnPos;
            private Quaternion _pendingSpawnRot;
            private bool _pendingResetLoadout;
            private MidRoundRespawnPacket? _pendingModeRespawn;

            private bool _waitingForFloor;
            private float _floorWaitDeadline;
            private Vector3 _targetSpawnPos;

            public void QueuePendingSpawn(Vector3 spawnPos, Quaternion spawnRot, bool resetLoadout)
            {
                _hasPendingSpawn = true;
                _pendingSpawnPos = spawnPos;
                _pendingSpawnRot = spawnRot;
                _pendingResetLoadout = resetLoadout;
            }

            public void QueuePendingModeRespawn(MidRoundRespawnPacket pkt)
            {
                _pendingModeRespawn = pkt;
            }

            public bool TryConsumePendingModeRespawn(out MidRoundRespawnPacket? pkt)
            {
                if (_pendingModeRespawn == null)
                {
                    pkt = null;
                    return false;
                }

                pkt = _pendingModeRespawn;
                _pendingModeRespawn = null;
                _hasPendingSpawn = false;
                return true;
            }

            public bool TryConsumePendingSpawn(out Vector3 spawnPos, out Quaternion spawnRot, out bool resetLoadout)
            {
                if (!_hasPendingSpawn)
                {
                    spawnPos = Vector3.zero;
                    spawnRot = Quaternion.identity;
                    resetLoadout = false;
                    return false;
                }

                _hasPendingSpawn = false;
                spawnPos = _pendingSpawnPos;
                spawnRot = _pendingSpawnRot;
                resetLoadout = _pendingResetLoadout;
                return true;
            }

            public void BeginFloorWait(Vector3 targetSpawnPos)
            {
                _waitingForFloor = true;
                _targetSpawnPos = targetSpawnPos;
                _floorWaitDeadline = Time.unscaledTime + FloorWaitTimeoutSeconds;
            }

            public void ClearPendingAndFloorWait()
            {
                _hasPendingSpawn = false;
                _pendingModeRespawn = null;
                _waitingForFloor = false;
            }

            private void Update()
            {
                Player? local = Player.m_localPlayer;
                if (local == null)
                {
                    return;
                }

                if (_pendingModeRespawn != null && !SilentDeathPatches.IsLocalPlayerSpectating)
                {
                    if (TryConsumePendingModeRespawn(out MidRoundRespawnPacket? modePkt) && modePkt != null)
                    {
                        ApplyMidRoundModeRespawn(modePkt);
                        return;
                    }
                }

                if (_hasPendingSpawn && !SilentDeathPatches.IsLocalPlayerSpectating)
                {
                    if (TryConsumePendingSpawn(out Vector3 pos, out Quaternion rot, out bool resetLoadout))
                    {
                        ApplyServerSpawnTeleport(pos, rot, resetLoadout);
                        return;
                    }
                }

                if (!_waitingForFloor)
                {
                    return;
                }

                if (SilentDeathPatches.IsLocalPlayerSpectating)
                {
                    _waitingForFloor = false;
                    return;
                }

                bool floorReady = HasSolidFloorBeneath(local, _targetSpawnPos);
                if (floorReady || Time.unscaledTime >= _floorWaitDeadline)
                {
                    _waitingForFloor = false;
                    if (local.m_body != null)
                    {
                        local.m_body.isKinematic = false;
                        local.m_body.useGravity = true;
                        local.m_body.linearVelocity = Vector3.zero;
                        local.m_body.angularVelocity = Vector3.zero;
                    }

                    local.m_maxAirAltitude = _targetSpawnPos.y;
                    return;
                }

                // Hold avatar pinned on pad until solid floor colliders arrive.
                local.transform.position = _targetSpawnPos;
                local.m_maxAirAltitude = _targetSpawnPos.y;
                if (local.m_body != null)
                {
                    local.m_body.isKinematic = true;
                    local.m_body.useGravity = false;
                    local.m_body.position = _targetSpawnPos;
                    local.m_body.linearVelocity = Vector3.zero;
                    local.m_body.angularVelocity = Vector3.zero;
                }
            }

            private static bool HasSolidFloorBeneath(Player local, Vector3 spawnPos)
            {
                int count = Physics.RaycastNonAlloc(
                    spawnPos + Vector3.up * 1.5f,
                    Vector3.down,
                    FloorHits,
                    6f,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore);

                Transform localRoot = local.transform;
                for (int i = 0; i < count; i++)
                {
                    Collider? col = FloorHits[i].collider;
                    if (col == null)
                    {
                        continue;
                    }

                    Transform tf = col.transform;
                    if (tf == localRoot || tf.IsChildOf(localRoot))
                    {
                        continue;
                    }

                    return true;
                }

                return false;
            }
        }
    }
}
