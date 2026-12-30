using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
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
    /// Pure-C# snapshot record for a single consumed Valheim survival food entry.
    /// </summary>
    public sealed class SurvivalFoodSnapshot
    {
        public string PrefabName { get; set; } = string.Empty;
        public float RemainingTime { get; set; }
        public float Health { get; set; }
        public float Stamina { get; set; }
        public float Eitr { get; set; }
    }

    /// <summary>
    /// Pure-C# snapshot record for an active pre-TTT survival status effect.
    /// </summary>
    public sealed class SurvivalStatusEffectSnapshot
    {
        public string Name { get; set; } = string.Empty;
        public int NameHash { get; set; }
        public float ElapsedTime { get; set; }
        public float Ttl { get; set; }
    }

    /// <summary>
    /// Pure-C# crash-recovery backup DTO capturing a player's pre-TTT survival character state
    /// (serialized ZPackage, world pose, vitals, Eitr, Foods, and pre-match status effects).
    /// </summary>
    public sealed class SurvivalCharacterBackup
    {
        public int SchemaVersion { get; set; } = 1;
        public long PlayerId { get; set; }
        public string PlayerName { get; set; } = string.Empty;
        public string CharacterZPackageBase64 { get; set; } = string.Empty;
        public float PosX { get; set; }
        public float PosY { get; set; }
        public float PosZ { get; set; }
        public float RotX { get; set; }
        public float RotY { get; set; }
        public float RotZ { get; set; }
        public float RotW { get; set; } = 1f;
        public float Health { get; set; }
        public float Stamina { get; set; }
        public float Eitr { get; set; }
        public float MaxEitr { get; set; }
        public List<SurvivalFoodSnapshot> Foods { get; set; } = new List<SurvivalFoodSnapshot>();
        public List<SurvivalStatusEffectSnapshot> StatusEffects { get; set; } = new List<SurvivalStatusEffectSnapshot>();
    }

    /// <summary>
    /// Pure-C# crash-recovery backup serializer and disk store (zero Valheim assembly references
    /// so it executes cleanly under net8.0 unit tests).
    /// </summary>
    public static class SurvivalCharacterBackupStore
    {
        public static string GetBackupsDirectory(string? configRoot = null)
        {
            return Path.Combine(TttBalanceConfig.ResolveConfigRoot(configRoot), "ValheimTTT", "Backups");
        }

        public static string GetBackupFilePath(long playerId, string? playerName, string? configRoot = null)
        {
            string safeName = SanitizeKey(playerName);
            string key = playerId != 0L
                ? $"{playerId.ToString(CultureInfo.InvariantCulture)}_{(string.IsNullOrEmpty(safeName) ? "player" : safeName)}"
                : (string.IsNullOrEmpty(safeName) ? "local_player" : safeName);
            return Path.Combine(GetBackupsDirectory(configRoot), $"character_backup_{key}.json");
        }

        public static string Serialize(SurvivalCharacterBackup backup)
        {
            if (backup == null)
            {
                throw new ArgumentNullException(nameof(backup));
            }

            var sb = new StringBuilder(2048);
            sb.Append("{\n");
            sb.Append("  \"SchemaVersion\": ").Append(backup.SchemaVersion.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"PlayerId\": ").Append(backup.PlayerId.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"PlayerName\": ");
            TttBalanceConfig.MiniJson.WriteEscapedString(sb, backup.PlayerName ?? string.Empty);
            sb.Append(",\n");
            sb.Append("  \"CharacterZPackageBase64\": ");
            TttBalanceConfig.MiniJson.WriteEscapedString(sb, backup.CharacterZPackageBase64 ?? string.Empty);
            sb.Append(",\n");
            sb.Append("  \"PosX\": ").Append(FormatFloat(backup.PosX)).Append(",\n");
            sb.Append("  \"PosY\": ").Append(FormatFloat(backup.PosY)).Append(",\n");
            sb.Append("  \"PosZ\": ").Append(FormatFloat(backup.PosZ)).Append(",\n");
            sb.Append("  \"RotX\": ").Append(FormatFloat(backup.RotX)).Append(",\n");
            sb.Append("  \"RotY\": ").Append(FormatFloat(backup.RotY)).Append(",\n");
            sb.Append("  \"RotZ\": ").Append(FormatFloat(backup.RotZ)).Append(",\n");
            sb.Append("  \"RotW\": ").Append(FormatFloat(backup.RotW)).Append(",\n");
            sb.Append("  \"Health\": ").Append(FormatFloat(backup.Health)).Append(",\n");
            sb.Append("  \"Stamina\": ").Append(FormatFloat(backup.Stamina)).Append(",\n");
            sb.Append("  \"Eitr\": ").Append(FormatFloat(backup.Eitr)).Append(",\n");
            sb.Append("  \"MaxEitr\": ").Append(FormatFloat(backup.MaxEitr)).Append(",\n");

            sb.Append("  \"Foods\": [");
            List<SurvivalFoodSnapshot>? foods = backup.Foods;
            if (foods != null && foods.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < foods.Count; i++)
                {
                    SurvivalFoodSnapshot f = foods[i];
                    sb.Append("    { \"PrefabName\": ");
                    TttBalanceConfig.MiniJson.WriteEscapedString(sb, f.PrefabName ?? string.Empty);
                    sb.Append(", \"RemainingTime\": ").Append(FormatFloat(f.RemainingTime));
                    sb.Append(", \"Health\": ").Append(FormatFloat(f.Health));
                    sb.Append(", \"Stamina\": ").Append(FormatFloat(f.Stamina));
                    sb.Append(", \"Eitr\": ").Append(FormatFloat(f.Eitr));
                    sb.Append(" }");
                    if (i < foods.Count - 1)
                    {
                        sb.Append(',');
                    }
                    sb.Append('\n');
                }
                sb.Append("  ");
            }
            sb.Append("],\n");

            sb.Append("  \"StatusEffects\": [");
            List<SurvivalStatusEffectSnapshot>? effects = backup.StatusEffects;
            if (effects != null && effects.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < effects.Count; i++)
                {
                    SurvivalStatusEffectSnapshot se = effects[i];
                    sb.Append("    { \"Name\": ");
                    TttBalanceConfig.MiniJson.WriteEscapedString(sb, se.Name ?? string.Empty);
                    sb.Append(", \"NameHash\": ").Append(se.NameHash.ToString(CultureInfo.InvariantCulture));
                    sb.Append(", \"ElapsedTime\": ").Append(FormatFloat(se.ElapsedTime));
                    sb.Append(", \"Ttl\": ").Append(FormatFloat(se.Ttl));
                    sb.Append(" }");
                    if (i < effects.Count - 1)
                    {
                        sb.Append(',');
                    }
                    sb.Append('\n');
                }
                sb.Append("  ");
            }
            sb.Append("]\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        public static bool TryDeserialize(string? json, out SurvivalCharacterBackup? backup)
        {
            backup = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            if (!TttBalanceConfig.MiniJson.TryParse(json!, out object? rootObj, out _) ||
                !(rootObj is Dictionary<string, object?> dict))
            {
                return false;
            }

            var result = new SurvivalCharacterBackup
            {
                SchemaVersion = ReadInt(dict, "SchemaVersion", 1),
                PlayerId = ReadLong(dict, "PlayerId", 0L),
                PlayerName = ReadString(dict, "PlayerName", string.Empty),
                CharacterZPackageBase64 = ReadString(dict, "CharacterZPackageBase64", string.Empty),
                PosX = ReadFloat(dict, "PosX", 0f),
                PosY = ReadFloat(dict, "PosY", 0f),
                PosZ = ReadFloat(dict, "PosZ", 0f),
                RotX = ReadFloat(dict, "RotX", 0f),
                RotY = ReadFloat(dict, "RotY", 0f),
                RotZ = ReadFloat(dict, "RotZ", 0f),
                RotW = ReadFloat(dict, "RotW", 1f),
                Health = ReadFloat(dict, "Health", 0f),
                Stamina = ReadFloat(dict, "Stamina", 0f),
                Eitr = ReadFloat(dict, "Eitr", 0f),
                MaxEitr = ReadFloat(dict, "MaxEitr", 0f)
            };

            if (TryGetValueIgnoreCase(dict, "Foods", out object? foodsRaw) && foodsRaw is List<object?> foodList)
            {
                for (int i = 0; i < foodList.Count; i++)
                {
                    if (!(foodList[i] is Dictionary<string, object?> fDict))
                    {
                        continue;
                    }

                    string prefabName = ReadString(fDict, "PrefabName", string.Empty);
                    if (string.IsNullOrWhiteSpace(prefabName))
                    {
                        continue;
                    }

                    result.Foods.Add(new SurvivalFoodSnapshot
                    {
                        PrefabName = prefabName.Trim(),
                        RemainingTime = Math.Max(0f, ReadFloat(fDict, "RemainingTime", 0f)),
                        Health = Math.Max(0f, ReadFloat(fDict, "Health", 0f)),
                        Stamina = Math.Max(0f, ReadFloat(fDict, "Stamina", 0f)),
                        Eitr = Math.Max(0f, ReadFloat(fDict, "Eitr", 0f))
                    });
                }
            }

            if (TryGetValueIgnoreCase(dict, "StatusEffects", out object? effectsRaw) && effectsRaw is List<object?> effectList)
            {
                for (int i = 0; i < effectList.Count; i++)
                {
                    if (!(effectList[i] is Dictionary<string, object?> seDict))
                    {
                        continue;
                    }

                    string name = ReadString(seDict, "Name", string.Empty);
                    int nameHash = ReadInt(seDict, "NameHash", 0);
                    if (string.IsNullOrWhiteSpace(name) && nameHash == 0)
                    {
                        continue;
                    }

                    result.StatusEffects.Add(new SurvivalStatusEffectSnapshot
                    {
                        Name = name.Trim(),
                        NameHash = nameHash,
                        ElapsedTime = Math.Max(0f, ReadFloat(seDict, "ElapsedTime", 0f)),
                        Ttl = Math.Max(0f, ReadFloat(seDict, "Ttl", 0f))
                    });
                }
            }

            backup = result;
            return true;
        }

        public static bool SaveToDisk(SurvivalCharacterBackup backup, string? configRoot = null)
        {
            if (backup == null)
            {
                return false;
            }

            try
            {
                string filePath = GetBackupFilePath(backup.PlayerId, backup.PlayerName, configRoot);
                string? dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir!);
                }

                string json = Serialize(backup);
                string tmpPath = filePath + ".tmp";
                File.WriteAllText(tmpPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                if (File.Exists(filePath))
                {
                    File.Replace(tmpPath, filePath, destinationBackupFileName: null);
                }
                else
                {
                    File.Move(tmpPath, filePath);
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool TryLoadFromDisk(
            long playerId,
            string? playerName,
            out SurvivalCharacterBackup? backup,
            string? configRoot = null)
        {
            backup = null;
            try
            {
                string filePath = GetBackupFilePath(playerId, playerName, configRoot);
                if (!File.Exists(filePath))
                {
                    return false;
                }

                string json = File.ReadAllText(filePath, Encoding.UTF8);
                return TryDeserialize(json, out backup) && backup != null;
            }
            catch
            {
                backup = null;
                return false;
            }
        }

        public static bool DeleteFromDisk(long playerId, string? playerName, string? configRoot = null)
        {
            try
            {
                string filePath = GetBackupFilePath(playerId, playerName, configRoot);
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                    return true;
                }

                return false;
            }
            catch
            {
                return false;
            }
        }

        private static string SanitizeKey(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(32);
            string trimmed = raw!.Trim();
            for (int i = 0; i < trimmed.Length && sb.Length < 32; i++)
            {
                char c = trimmed[i];
                if ((c >= 'a' && c <= 'z') ||
                    (c >= 'A' && c <= 'Z') ||
                    (c >= '0' && c <= '9') ||
                    c == '_' ||
                    c == '-')
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        private static string FormatFloat(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v))
            {
                return "0";
            }

            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        private static bool TryGetValueIgnoreCase(Dictionary<string, object?> dict, string key, out object? value)
        {
            if (dict.TryGetValue(key, out value))
            {
                return true;
            }

            foreach (KeyValuePair<string, object?> kvp in dict)
            {
                if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    value = kvp.Value;
                    return true;
                }
            }

            value = null;
            return false;
        }

        private static string ReadString(Dictionary<string, object?> dict, string key, string fallback)
        {
            if (TryGetValueIgnoreCase(dict, key, out object? raw) && raw is string s)
            {
                return s;
            }

            return fallback;
        }

        private static int ReadInt(Dictionary<string, object?> dict, string key, int fallback)
        {
            if (!TryGetValueIgnoreCase(dict, key, out object? raw) || raw == null)
            {
                return fallback;
            }

            return raw switch
            {
                int i => i,
                long l => (int)l,
                double d => (int)d,
                string s when int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) => parsed,
                _ => fallback
            };
        }

        private static long ReadLong(Dictionary<string, object?> dict, string key, long fallback)
        {
            if (!TryGetValueIgnoreCase(dict, key, out object? raw) || raw == null)
            {
                return fallback;
            }

            return raw switch
            {
                long l => l,
                int i => i,
                double d => (long)d,
                string s when long.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) => parsed,
                _ => fallback
            };
        }

        private static float ReadFloat(Dictionary<string, object?> dict, string key, float fallback)
        {
            if (!TryGetValueIgnoreCase(dict, key, out object? raw) || raw == null)
            {
                return fallback;
            }

            float val = raw switch
            {
                float f => f,
                double d => (float)d,
                long l => l,
                int i => i,
                string s when float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) => parsed,
                _ => fallback
            };

            return float.IsNaN(val) || float.IsInfinity(val) ? fallback : val;
        }
    }

    /// <summary>
    /// Isolates dead player avatars in a horizontally-offset holding room (>6 ZDO zones away)
    /// with distantTeleport: false and kinematic physics freeze so zero dead-player ZDOs
    /// replicate into living players' active arena zones and transitions have zero blackout.
    /// Also coordinates late-joiner pending spawn application, kinematic floor-wait on sky
    /// arena pads, Prep-phase loadout reset, and full survival character snapshot/backup hygiene.
    /// </summary>
    public static class HoldingRoomManager
    {
        public static readonly string[] SurvivalWeatherDebuffNames = { "Wet", "Cold", "Freezing" };

        private const float FloorWaitTimeoutSeconds = 4.5f;
        private const float SkyArenaMinY = 5000f;
        private const float GroundedArrivalClearanceY = 0.35f;
        private const float GroundedColliderSettleGraceSeconds = 0.75f;

        private static HoldingRoomFloorWaitDriver? _driver;
        private static bool _hasHoldingRoomCenter;
        private static float _lastArenaCenterX;
        private static float _lastArenaCenterZ;
        private static ZPackage? _savedCharacterSnapshot;
        private static SurvivalCharacterBackup? _savedCharacterBackup;
        private static bool _hasSavedPreTttPose;
        private static Vector3 _savedPreTttPosition;
        private static Quaternion _savedPreTttRotation;
        private static float _savedPreTttHealth;
        private static float _savedPreTttStamina;
        private static float _savedPreTttEitr;
        private static float _savedPreTttMaxEitr;

        public static bool HasCharacterSnapshot => _savedCharacterSnapshot != null || _savedCharacterBackup != null;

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

            // Capture pristine pre-TTT survival state before teleporting or stripping status effects.
            CaptureCharacterSnapshotIfNeeded(local);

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
                if (!local.m_body.isKinematic)
                {
                    local.m_body.linearVelocity = Vector3.zero;
                    local.m_body.angularVelocity = Vector3.zero;
                }
                local.m_body.isKinematic = true;
                local.m_body.useGravity = false;
            }

            SyncLocalPlayerPositionAndZones(local, holdingPos, pokeZones: true);
        }

        public static void RestoreLocalPlayerFromHoldingRoom(Vector3 spawnPos, Quaternion spawnRot)
        {
            ApplyServerSpawnTeleport(spawnPos, spawnRot, resetLoadout: false);
        }

        /// <summary>
        /// Clears survival weather debuffs ("Wet", "Cold", "Freezing") quietly on round prep spawn
        /// so players start TTT rounds with clean stamina regen while pre-match status effects remain
        /// safely preserved in the survival snapshot for restoration on session exit.
        /// </summary>
        public static void ClearSurvivalWeatherDebuffs(Player? local)
        {
            SEMan? seman = local?.GetSEMan();
            if (seman == null)
            {
                return;
            }

            for (int i = 0; i < SurvivalWeatherDebuffNames.Length; i++)
            {
                int hash = SurvivalWeatherDebuffNames[i].GetStableHashCode();
                seman.RemoveStatusEffect(hash, quiet: true);
            }
        }

        /// <summary>
        /// Captures the local character's pre-TTT survival state (ZPackage, world pose, vitals,
        /// Eitr, consumed Foods, and active StatusEffects) in RAM and persists a crash-recovery backup
        /// to disk before the first arena teleport or inventory wipe.
        /// </summary>
        public static void CaptureCharacterSnapshotIfNeeded(Player? local)
        {
            if (HasCharacterSnapshot || local == null)
            {
                return;
            }

            try
            {
                long playerId = local.GetPlayerID();
                string playerName = local.GetPlayerName() ?? string.Empty;

                // If a crash-recovery backup already exists on disk from an abrupt prior TTT disconnect,
                // preserve that original survival state rather than overwriting it with a wiped TTT loadout.
                if (SurvivalCharacterBackupStore.TryLoadFromDisk(playerId, playerName, out SurvivalCharacterBackup? existingBackup) &&
                    existingBackup != null)
                {
                    HydrateInMemoryStateFromBackup(existingBackup);
                    return;
                }

                var snapshotPkg = new ZPackage();
                local.Save(snapshotPkg);
                byte[] pkgBytes = snapshotPkg.GetArray() ?? Array.Empty<byte>();

                Vector3 pos = local.transform.position;
                Quaternion rot = local.transform.rotation;
                float hp = local.GetHealth();
                float stamina = local.m_stamina;
                float eitr = local.GetEitr();
                float maxEitr = local.m_maxEitr;

                var backup = new SurvivalCharacterBackup
                {
                    SchemaVersion = 1,
                    PlayerId = playerId,
                    PlayerName = playerName,
                    CharacterZPackageBase64 = pkgBytes.Length > 0 ? Convert.ToBase64String(pkgBytes) : string.Empty,
                    PosX = pos.x,
                    PosY = pos.y,
                    PosZ = pos.z,
                    RotX = rot.x,
                    RotY = rot.y,
                    RotZ = rot.z,
                    RotW = rot.w,
                    Health = hp,
                    Stamina = stamina,
                    Eitr = eitr,
                    MaxEitr = maxEitr
                };

                CaptureFoods(local, backup.Foods);
                CaptureStatusEffects(local, backup.StatusEffects);

                _savedCharacterSnapshot = snapshotPkg;
                _savedCharacterBackup = backup;
                _savedPreTttPosition = pos;
                _savedPreTttRotation = rot;
                _savedPreTttHealth = hp;
                _savedPreTttStamina = stamina;
                _savedPreTttEitr = eitr;
                _savedPreTttMaxEitr = maxEitr;
                _hasSavedPreTttPose = true;

                SurvivalCharacterBackupStore.SaveToDisk(backup);
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimTTT] Failed to capture character snapshot: {ex.Message}");
            }
        }

        /// <summary>
        /// If a player crashed mid-TTT and later spawns into a non-TTT survival world, automatically
        /// restores their survival character from the crash-recovery disk backup and removes the backup file.
        /// </summary>
        public static void TryRecoverFromDiskBackupIfPresent(Player? local)
        {
            if (local == null || SilentDeathPatches.IsTttSessionActive || HasCharacterSnapshot)
            {
                return;
            }

            try
            {
                long playerId = local.GetPlayerID();
                string playerName = local.GetPlayerName() ?? string.Empty;
                if (!SurvivalCharacterBackupStore.TryLoadFromDisk(playerId, playerName, out SurvivalCharacterBackup? diskBackup) ||
                    diskBackup == null)
                {
                    return;
                }

                HydrateInMemoryStateFromBackup(diskBackup);
                RestoreAndSaveLocalPlayer(local);
                Jotunn.Logger.LogInfo("[ValheimTTT] Recovered survival character state from crash-recovery backup.");
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimTTT] Failed to recover crash-recovery character backup: {ex.Message}");
            }
        }

        /// <summary>
        /// Restores the local character from the pre-TTT snapshot (RAM or disk crash-recovery backup),
        /// including inventory, position, rotation, Health, Stamina, Eitr, Foods, and pre-match StatusEffects.
        /// </summary>
        public static bool TryRestoreCharacterSnapshot(Player? local)
        {
            if (local == null)
            {
                return false;
            }

            if (!HasCharacterSnapshot)
            {
                if (SurvivalCharacterBackupStore.TryLoadFromDisk(local.GetPlayerID(), local.GetPlayerName(), out SurvivalCharacterBackup? diskBackup) &&
                    diskBackup != null)
                {
                    HydrateInMemoryStateFromBackup(diskBackup);
                }
                else
                {
                    return false;
                }
            }

            try
            {
                _driver?.ClearPendingAndFloorWait();

                byte[]? data = _savedCharacterSnapshot?.GetArray();
                if ((data == null || data.Length == 0) &&
                    _savedCharacterBackup != null &&
                    !string.IsNullOrWhiteSpace(_savedCharacterBackup.CharacterZPackageBase64))
                {
                    data = Convert.FromBase64String(_savedCharacterBackup.CharacterZPackageBase64);
                }

                if (data == null || data.Length == 0)
                {
                    return false;
                }

                var restorePkg = new ZPackage(data);
                local.UnequipAllItems();
                // Valheim 1.0 Player.Load(ZPackage) calls Dictionary.Add() on m_knownStations & m_knownTexts
                // without clearing first, throwing ArgumentException ("Key: $piece_workbench") on a live Player.
                local.m_knownStations?.Clear();
                local.m_knownRecipes?.Clear();
                local.m_knownMaterial?.Clear();
                local.m_knownBiome?.Clear();
                local.m_knownTexts?.Clear();
                local.m_trophies?.Clear();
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

                SyncLocalPlayerPositionAndZones(local, restoredPos, pokeZones: true);

                if (_savedCharacterBackup != null)
                {
                    RestoreFoods(local, _savedCharacterBackup.Foods);
                    RestoreStatusEffects(local, _savedCharacterBackup.StatusEffects);
                }

                if (_hasSavedPreTttPose)
                {
                    if (_savedPreTttMaxEitr > 0f)
                    {
                        local.SetMaxEitr(_savedPreTttMaxEitr, flashBar: false);
                    }

                    if (_savedPreTttEitr >= 0f)
                    {
                        local.m_eitr = _savedPreTttEitr;
                    }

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
                Jotunn.Logger.LogWarning($"[ValheimTTT] Failed to restore character snapshot: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Restores the local player's pre-TTT inventory, position, foods, Eitr, status effects, and vitals,
        /// then temporarily lifts the profile-save gate to persist the restored survival character cleanly
        /// and deletes the crash-recovery backup file.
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

            long backupPlayerId = _savedCharacterBackup != null && _savedCharacterBackup.PlayerId != 0L
                ? _savedCharacterBackup.PlayerId
                : player.GetPlayerID();
            string backupPlayerName = _savedCharacterBackup != null && !string.IsNullOrWhiteSpace(_savedCharacterBackup.PlayerName)
                ? _savedCharacterBackup.PlayerName
                : (player.GetPlayerName() ?? string.Empty);

            SurvivalCharacterBackupStore.DeleteFromDisk(backupPlayerId, backupPlayerName);

            // Clear snapshot after a successful restore so a subsequent TTT leg in the same world
            // captures a fresh survival snapshot.
            ClearCharacterSnapshot();
        }

        public static void ClearCharacterSnapshot()
        {
            _savedCharacterSnapshot = null;
            _savedCharacterBackup = null;
            _hasSavedPreTttPose = false;
            _savedPreTttEitr = 0f;
            _savedPreTttMaxEitr = 0f;
        }

        private static void HydrateInMemoryStateFromBackup(SurvivalCharacterBackup backup)
        {
            _savedCharacterBackup = backup;
            _savedCharacterSnapshot = !string.IsNullOrWhiteSpace(backup.CharacterZPackageBase64)
                ? new ZPackage(Convert.FromBase64String(backup.CharacterZPackageBase64))
                : null;
            _savedPreTttPosition = new Vector3(backup.PosX, backup.PosY, backup.PosZ);
            _savedPreTttRotation = new Quaternion(backup.RotX, backup.RotY, backup.RotZ, backup.RotW);
            _savedPreTttHealth = backup.Health;
            _savedPreTttStamina = backup.Stamina;
            _savedPreTttEitr = backup.Eitr;
            _savedPreTttMaxEitr = backup.MaxEitr;
            _hasSavedPreTttPose = true;
        }

        private static void CaptureFoods(Player local, List<SurvivalFoodSnapshot> dest)
        {
            dest.Clear();
            List<Player.Food>? foods = local.m_foods;
            if (foods == null || foods.Count == 0)
            {
                return;
            }

            for (int i = 0; i < foods.Count; i++)
            {
                Player.Food? food = foods[i];
                if (food == null)
                {
                    continue;
                }

                string prefabName = food.m_item?.m_dropPrefab != null
                    ? food.m_item.m_dropPrefab.name
                    : (food.m_name ?? string.Empty);

                if (prefabName.EndsWith("(Clone)", StringComparison.Ordinal))
                {
                    prefabName = prefabName.Substring(0, prefabName.Length - 7).Trim();
                }
                else
                {
                    prefabName = prefabName.Trim();
                }

                if (string.IsNullOrEmpty(prefabName))
                {
                    continue;
                }

                dest.Add(new SurvivalFoodSnapshot
                {
                    PrefabName = prefabName,
                    RemainingTime = Math.Max(0f, food.m_time),
                    Health = Math.Max(0f, food.m_health),
                    Stamina = Math.Max(0f, food.m_stamina),
                    Eitr = Math.Max(0f, food.m_eitr)
                });
            }
        }

        private static void RestoreFoods(Player local, List<SurvivalFoodSnapshot>? savedFoods)
        {
            if (local.m_foods == null || savedFoods == null)
            {
                return;
            }

            local.m_foods.Clear();
            ObjectDB? odb = ObjectDB.instance;

            for (int i = 0; i < savedFoods.Count; i++)
            {
                SurvivalFoodSnapshot entry = savedFoods[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.PrefabName))
                {
                    continue;
                }

                GameObject? prefab = odb != null ? odb.GetItemPrefab(entry.PrefabName) : null;
                if (prefab == null && ZNetScene.instance != null)
                {
                    prefab = ZNetScene.instance.GetPrefab(entry.PrefabName);
                }

                ItemDrop? itemDrop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
                ItemDrop.ItemData? clonedItem = itemDrop?.m_itemData?.Clone();
                if (clonedItem == null)
                {
                    continue;
                }

                clonedItem.m_dropPrefab = prefab;

                var restoredFood = new Player.Food
                {
                    m_name = entry.PrefabName,
                    m_item = clonedItem,
                    m_time = Math.Max(0f, entry.RemainingTime),
                    m_health = Math.Max(0f, entry.Health),
                    m_stamina = Math.Max(0f, entry.Stamina),
                    m_eitr = Math.Max(0f, entry.Eitr)
                };

                local.m_foods.Add(restoredFood);
            }
        }

        private static void CaptureStatusEffects(Player local, List<SurvivalStatusEffectSnapshot> dest)
        {
            dest.Clear();
            SEMan? seman = local.GetSEMan();
            List<StatusEffect>? effects = seman?.GetStatusEffects();
            if (effects == null || effects.Count == 0)
            {
                return;
            }

            for (int i = 0; i < effects.Count; i++)
            {
                StatusEffect? se = effects[i];
                if (se == null)
                {
                    continue;
                }

                string effectName = se.name ?? string.Empty;
                int hash = se.NameHash();
                if (string.IsNullOrWhiteSpace(effectName) && hash == 0)
                {
                    continue;
                }

                dest.Add(new SurvivalStatusEffectSnapshot
                {
                    Name = effectName.Trim(),
                    NameHash = hash,
                    ElapsedTime = Math.Max(0f, se.m_time),
                    Ttl = Math.Max(0f, se.m_ttl)
                });
            }
        }

        private static void RestoreStatusEffects(Player local, List<SurvivalStatusEffectSnapshot>? savedEffects)
        {
            SEMan? seman = local.GetSEMan();
            if (seman == null)
            {
                return;
            }

            seman.RemoveAllStatusEffects(quiet: true);
            if (savedEffects == null || savedEffects.Count == 0)
            {
                return;
            }

            for (int i = 0; i < savedEffects.Count; i++)
            {
                SurvivalStatusEffectSnapshot entry = savedEffects[i];
                if (entry == null)
                {
                    continue;
                }

                int hash = entry.NameHash != 0
                    ? entry.NameHash
                    : (!string.IsNullOrWhiteSpace(entry.Name) ? entry.Name.GetStableHashCode() : 0);
                if (hash == 0)
                {
                    continue;
                }

                StatusEffect? added = seman.AddStatusEffect(hash, resetTime: true, itemLevel: 0, skillLevel: 0f, variant: 0);
                if (added != null)
                {
                    if (entry.Ttl > 0f)
                    {
                        added.m_ttl = entry.Ttl;
                    }

                    added.m_time = Math.Max(0f, entry.ElapsedTime);
                }
            }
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

            // Capture pristine pre-TTT survival character state BEFORE teleporting, stripping status effects,
            // or normalizing vitals/loadout.
            CaptureCharacterSnapshotIfNeeded(local);

            Poke3x3Zones(spawnPos);
            TryClampGroundedPosition(ref spawnPos, out _);

            local.transform.position = spawnPos;
            local.transform.rotation = spawnRot;
            local.m_teleporting = false;

            if (local.m_body != null)
            {
                local.m_body.isKinematic = false;
                local.m_body.useGravity = true;
                local.m_body.position = spawnPos;
                local.m_body.rotation = spawnRot;
                if (!local.m_body.isKinematic)
                {
                    local.m_body.linearVelocity = Vector3.zero;
                    local.m_body.angularVelocity = Vector3.zero;
                }
            }

            SyncLocalPlayerPositionAndZones(local, spawnPos, pokeZones: false);
            local.m_maxAirAltitude = spawnPos.y;
            local.GetSEMan()?.RemoveAllStatusEffects(quiet: true);
            ClearSurvivalWeatherDebuffs(local);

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
            // Snapshot original survival character in RAM + disk backup before the very first inv.RemoveAll() of the session.
            CaptureCharacterSnapshotIfNeeded(local);
            ClearSurvivalWeatherDebuffs(local);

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

        private static void Poke3x3Zones(Vector3 pos)
        {
            ZoneSystem? zs = ZoneSystem.instance;
            if (zs == null)
            {
                return;
            }

            Vector2s centerZone = ZoneSystem.GetZone(pos);
            for (int zx = -1; zx <= 1; zx++)
            {
                for (int zz = -1; zz <= 1; zz++)
                {
                    zs.PokeLocalZone(new Vector2s((short)(centerZone.x + zx), (short)(centerZone.y + zz)));
                }
            }
        }

        private static void SyncLocalPlayerPositionAndZones(Player local, Vector3 pos, bool pokeZones)
        {
            if (local.m_nview != null && local.m_nview.IsValid())
            {
                local.m_nview.GetZDO()?.SetPosition(pos);
            }

            ZNet.instance?.SetReferencePosition(pos);

            if (pokeZones)
            {
                Poke3x3Zones(pos);
            }
        }

        private static bool TryClampGroundedPosition(ref Vector3 pos, out float groundY)
        {
            groundY = 0f;
            if (pos.y >= SkyArenaMinY || ZoneSystem.instance == null)
            {
                return false;
            }

            if (ZoneSystem.instance.GetGroundHeight(pos, out float sampledY) &&
                !float.IsNaN(sampledY) &&
                !float.IsInfinity(sampledY) &&
                sampledY > -500f)
            {
                groundY = sampledY;
                float minGroundedY = sampledY + GroundedArrivalClearanceY;
                if (pos.y < minGroundedY)
                {
                    pos.y = minGroundedY;
                }

                return true;
            }

            return false;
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
            private float _floorWaitStartedAt;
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
                _floorWaitStartedAt = Time.unscaledTime;
                _floorWaitDeadline = _floorWaitStartedAt + FloorWaitTimeoutSeconds;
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
                    // Safety rescue if a grounded/open-world player ever slips beneath a newly streaming Heightmap.
                    if (SilentDeathPatches.IsTttSessionActive &&
                        !SilentDeathPatches.IsLocalPlayerSpectating &&
                        local.transform.position.y < SkyArenaMinY &&
                        ZoneSystem.instance != null &&
                        ZoneSystem.instance.GetGroundHeight(local.transform.position, out float rescueGroundY) &&
                        !float.IsNaN(rescueGroundY) &&
                        !float.IsInfinity(rescueGroundY) &&
                        rescueGroundY > 25f &&
                        local.transform.position.y < rescueGroundY - 2.5f)
                    {
                        Vector3 rescuedPos = new Vector3(
                            local.transform.position.x,
                            rescueGroundY + GroundedArrivalClearanceY,
                            local.transform.position.z);
                        ClampLocalPlayerToTargetSpawn(local, rescuedPos);
                        SyncLocalPlayerPositionAndZones(local, rescuedPos, pokeZones: true);
                    }

                    return;
                }

                if (SilentDeathPatches.IsLocalPlayerSpectating)
                {
                    _waitingForFloor = false;
                    return;
                }

                // Every frame during cross-sector floor-wait: poke the 3x3 zone grid, clamp grounded arrival
                // above terrain, and continuously sync ZDO + ZNet reference position so Player.m_localPlayer
                // is never destroyed by ZNetScene sector cleanup or dropped through unstreamed terrain.
                Poke3x3Zones(_targetSpawnPos);
                TryClampGroundedPosition(ref _targetSpawnPos, out _);
                SyncLocalPlayerPositionAndZones(local, _targetSpawnPos, pokeZones: false);

                bool zoneLoaded = ZoneSystem.instance == null ||
                                  ZoneSystem.instance.IsZoneLoaded(ZoneSystem.GetZone(_targetSpawnPos));
                bool hasCollider = HasSolidFloorBeneath(local, _targetSpawnPos);
                // Require an actual solid collider beneath the player before releasing early so a 6km
                // cross-sector warp never drops through a Heightmap whose MeshCollider is still baking.
                bool floorReady = zoneLoaded &&
                                  hasCollider &&
                                  (Time.unscaledTime - _floorWaitStartedAt) >= 0.25f;

                if (floorReady || Time.unscaledTime >= _floorWaitDeadline)
                {
                    _waitingForFloor = false;
                    TryClampGroundedPosition(ref _targetSpawnPos, out _);
                    local.transform.position = _targetSpawnPos;
                    local.m_maxAirAltitude = _targetSpawnPos.y;
                    SyncLocalPlayerPositionAndZones(local, _targetSpawnPos, pokeZones: false);

                    if (local.m_body != null)
                    {
                        local.m_body.isKinematic = false;
                        local.m_body.useGravity = true;
                        local.m_body.position = _targetSpawnPos;
                        if (!local.m_body.isKinematic)
                        {
                            local.m_body.linearVelocity = Vector3.zero;
                            local.m_body.angularVelocity = Vector3.zero;
                        }
                    }

                    return;
                }

                // Hold avatar pinned on pad until zone & solid floor colliders arrive without
                // toggling m_body.isKinematic = true on live Player.m_localPlayer.
                ClampLocalPlayerToTargetSpawn(local, _targetSpawnPos);
            }

            private void FixedUpdate()
            {
                if (!_waitingForFloor || SilentDeathPatches.IsLocalPlayerSpectating)
                {
                    return;
                }

                Player? local = Player.m_localPlayer;
                if (local == null)
                {
                    return;
                }

                ClampLocalPlayerToTargetSpawn(local, _targetSpawnPos);
            }

            private static void ClampLocalPlayerToTargetSpawn(Player local, Vector3 targetPos)
            {
                local.transform.position = targetPos;
                local.m_maxAirAltitude = targetPos.y;
                if (local.m_body != null)
                {
                    local.m_body.position = targetPos;
                    if (!local.m_body.isKinematic)
                    {
                        local.m_body.linearVelocity = Vector3.zero;
                        local.m_body.angularVelocity = Vector3.zero;
                    }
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
