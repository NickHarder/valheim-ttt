using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using BepInEx;
using ValheimTTT.Core;

namespace ValheimTTT.Arena
{
    public sealed class BlueprintPieceDef
    {
        public string Prefab { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public float PosX { get; set; }
        public float PosY { get; set; }
        public float PosZ { get; set; }
        public float RotX { get; set; }
        public float RotY { get; set; }
        public float RotZ { get; set; }
        public float RotW { get; set; } = 1f;
        public string AdditionalInfo { get; set; } = string.Empty;
        public float ScaleX { get; set; } = 1f;
        public float ScaleY { get; set; } = 1f;
        public float ScaleZ { get; set; } = 1f;
    }

    public sealed class ArenaSpawnDef
    {
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Yaw { get; set; }
    }

    public sealed class LootMarkerDef
    {
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Weight { get; set; } = 1.0f;
    }

    public sealed class TesterEntityDef
    {
        public string Id { get; set; } = string.Empty;
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Yaw { get; set; }
        public float Radius { get; set; } = 2.2f;
        public float CooldownSeconds { get; set; } = 30f;
    }

    public sealed class ArenaDefinition
    {
        public string Name { get; set; } = "FjordKeep";
        public List<BlueprintPieceDef> Pieces { get; } = new List<BlueprintPieceDef>();
        public List<(float X, float Y, float Z)> SnapPoints { get; } = new List<(float X, float Y, float Z)>();
        public List<ArenaSpawnDef> PlayerSpawns { get; } = new List<ArenaSpawnDef>();
        public List<LootMarkerDef> WeaponSpawns { get; } = new List<LootMarkerDef>();
        public List<LootMarkerDef> AmmoSpawns { get; } = new List<LootMarkerDef>();
        public List<TesterEntityDef> Testers { get; } = new List<TesterEntityDef>();
        public List<TraitorButtonDef> TraitorButtons { get; } = new List<TraitorButtonDef>();
    }

    public static class BlueprintArenaLoader
    {
        private const string DefaultArenaName = "FjordKeep";
        private const string EmbeddedPrefix = "ValheimTTT.Arena.DefaultArenas.";

        public static readonly string[] BuiltInArenaNames =
        {
            "FjordKeep",
            "MeadhallVillage",
            "DvergrExcavation",
            "DrakkarSkyFleet",
            "AshlandsCitadel",
            "MistlandsSanctum",
            "DeepNorthBastion",
            "SunkenCatacombs"
        };

        private static readonly HashSet<string> BuiltInArenaNameSet =
            new HashSet<string>(BuiltInArenaNames, StringComparer.OrdinalIgnoreCase);

        private static readonly object BuiltInArenaCacheLock = new object();
        private static readonly Dictionary<string, ArenaDefinition> BuiltInArenaTemplateCache =
            new Dictionary<string, ArenaDefinition>(StringComparer.OrdinalIgnoreCase);

        internal static int CachedBuiltInArenaCount
        {
            get
            {
                lock (BuiltInArenaCacheLock)
                {
                    return BuiltInArenaTemplateCache.Count;
                }
            }
        }

        private static readonly HashSet<string> DisallowedLegacyPrefabs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "piece_dvergr_lantern",
            "piece_dvergr_wall_lantern",
            "piece_brazierfloor01",
            "piece_brazier_ceiling01",
            "blackmarble_wall_4x2"
        };

        private static readonly Dictionary<string, (float HalfW, float HalfD)> FloorHalfExtents =
            new Dictionary<string, (float, float)>(StringComparer.OrdinalIgnoreCase)
            {
                { "stone_floor_2x2", (1.05f, 1.05f) },
                { "stone_floor", (1.05f, 1.05f) },
                { "wood_floor", (1.05f, 1.05f) },
                { "wood_floor_1x1", (0.55f, 0.55f) },
                { "blackmarble_floor", (1.05f, 1.05f) },
                { "blackmarble_floor_large", (2.05f, 2.05f) },
                { "grausten_floor_2x2", (1.05f, 1.05f) },
                { "Piece_grausten_floor_2x2", (1.05f, 1.05f) },
                { "grausten_floor_4x4", (2.05f, 2.05f) },
                { "Piece_grausten_floor_4x4", (2.05f, 2.05f) },
                { "ashwood_floor", (1.05f, 1.05f) },
                { "iron_grate", (1.05f, 1.05f) },
                { "piece_icecube", (1.05f, 1.05f) }
            };

        private static readonly HashSet<string> DoorPrefabs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "wood_door",
            "iron_gate",
            "darkwood_gate"
        };

        private static readonly HashSet<string> RoofPrefabs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "wood_roof",
            "wood_roof_45",
            "wood_roof_top",
            "wood_roof_top_45",
            "darkwood_roof_45"
        };

        private static readonly HashSet<string> FurnitureObstaclePrefabs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "piece_table",
            "piece_bench01",
            "piece_dvergr_pole"
        };

        private static readonly string[] StructuralPropKeywords =
        {
            "wall",
            "floor",
            "roof",
            "beam",
            "pole",
            "pillar",
            "stair",
            "ladder",
            "arch",
            "gate",
            "door",
            "grate",
            "bridge",
            "foundation",
            "pier",
            "stake",
            "sharpstakes",
            "marble_2x2",
            "blackmarble_",
            "grausten_"
        };

        private const float OutdoorGroundedPropMaxLocalY = 0.60f;
        private const float OutdoorGroundedPropFloorClearanceMeters = 2.35f;

        /// <summary>
        /// Pure-C# classifier identifying outdoor non-structural grounded blueprint props
        /// (e.g. courtyard barrels, benches, crates, carts, decorative torches) that sit outside
        /// solid floor footprints and should slope-snap to live terrain height on grounded arenas.
        /// </summary>
        public static bool IsOutdoorNonStructuralGroundedProp(ArenaDefinition definition, BlueprintPieceDef piece)
        {
            if (definition == null || piece == null)
            {
                return false;
            }

            if (piece.PosY > OutdoorGroundedPropMaxLocalY)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(piece.AdditionalInfo))
            {
                return false;
            }

            string prefab = piece.Prefab;
            if (string.IsNullOrWhiteSpace(prefab))
            {
                return false;
            }

            if (FloorHalfExtents.ContainsKey(prefab) ||
                RoofPrefabs.Contains(prefab) ||
                DoorPrefabs.Contains(prefab))
            {
                return false;
            }

            for (int i = 0; i < StructuralPropKeywords.Length; i++)
            {
                if (prefab.IndexOf(StructuralPropKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return false;
                }
            }

            float maxDistSq = OutdoorGroundedPropFloorClearanceMeters * OutdoorGroundedPropFloorClearanceMeters;
            List<BlueprintPieceDef> pieces = definition.Pieces;
            for (int i = 0; i < pieces.Count; i++)
            {
                BlueprintPieceDef other = pieces[i];
                if (other == null || ReferenceEquals(other, piece) || string.IsNullOrWhiteSpace(other.Prefab))
                {
                    continue;
                }

                if (!FloorHalfExtents.ContainsKey(other.Prefab))
                {
                    continue;
                }

                float dx = other.PosX - piece.PosX;
                float dz = other.PosZ - piece.PosZ;
                if (dx * dx + dz * dz <= maxDistSq)
                {
                    return false;
                }
            }

            return true;
        }

        public static string GetExternalArenaDirectory()
        {
            string configRoot = TryGetBepInExConfigPath();
            return Path.Combine(configRoot, "ValheimTTT", "Arenas");
        }

        private static string TryGetBepInExConfigPath()
        {
            try
            {
                string path = ReadBepInExConfigPathSafe();
                if (!string.IsNullOrEmpty(path))
                {
                    return path;
                }
            }
            catch
            {
                // Unit test host (net8.0) does not load BepInEx.dll.
            }

            return Path.Combine("BepInEx", "config");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadBepInExConfigPathSafe()
        {
            return Paths.ConfigPath ?? string.Empty;
        }

        public static List<string> ListAvailableArenas(string? customDir = null)
        {
            var result = new List<string>(BuiltInArenaNames.Length + TttGroundedSiteLocator.OpenWorldArenaNames.Length + 8);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < BuiltInArenaNames.Length; i++)
            {
                string builtIn = BuiltInArenaNames[i];
                if (seen.Add(builtIn))
                {
                    result.Add(builtIn);
                }
            }

            for (int i = 0; i < TttGroundedSiteLocator.OpenWorldArenaNames.Length; i++)
            {
                string openWorld = TttGroundedSiteLocator.OpenWorldArenaNames[i];
                if (seen.Add(openWorld))
                {
                    result.Add(openWorld);
                }
            }

            try
            {
                string dir = !string.IsNullOrWhiteSpace(customDir)
                    ? customDir!
                    : GetExternalArenaDirectory();

                if (Directory.Exists(dir))
                {
                    string[] files = Directory.GetFiles(dir, "*.blueprint");
                    var customNames = new List<string>(files.Length);
                    for (int i = 0; i < files.Length; i++)
                    {
                        string rawBase = Path.GetFileNameWithoutExtension(files[i]);
                        string safeName = SanitizeArenaFileName(rawBase);
                        if (!string.IsNullOrEmpty(safeName) && seen.Add(safeName))
                        {
                            customNames.Add(safeName);
                        }
                    }

                    customNames.Sort(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < customNames.Count; i++)
                    {
                        result.Add(customNames[i]);
                    }
                }
            }
            catch
            {
                // Ignore filesystem probe failures; built-in arenas remain available.
            }

            return result;
        }

        public static bool ArenaExists(string? arenaName, string? customDir = null)
        {
            if (string.IsNullOrWhiteSpace(arenaName)) return false;
            if (TttGroundedSiteLocator.IsOpenWorldArenaName(arenaName)) return true;
            string safeName = SanitizeArenaFileName(arenaName);
            if (string.IsNullOrEmpty(safeName)) return false;

            try
            {
                string dir = !string.IsNullOrWhiteSpace(customDir)
                    ? customDir!
                    : GetExternalArenaDirectory();
                if (File.Exists(Path.Combine(dir, safeName + ".blueprint")))
                {
                    return true;
                }
            }
            catch
            {
                // Ignore filesystem probe failures and check embedded resources.
            }

            Assembly asm = typeof(BlueprintArenaLoader).Assembly;
            string resourceName = EmbeddedPrefix + safeName + ".blueprint";
            using Stream? stream = asm.GetManifestResourceStream(resourceName);
            return stream != null;
        }

        public static string SanitizeArenaFileName(string? arenaName)
        {
            if (string.IsNullOrWhiteSpace(arenaName)) return string.Empty;

            string trimmed = arenaName!.Trim();
            if (trimmed.Contains("..") || trimmed.IndexOf('/') >= 0 || trimmed.IndexOf('\\') >= 0)
            {
                return string.Empty;
            }

            char[] invalidChars = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(trimmed.Length);
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (char.IsControl(c) || Array.IndexOf(invalidChars, c) >= 0)
                {
                    continue;
                }

                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        public static string SerializeBlueprint(string arenaName, IReadOnlyList<BlueprintPieceDef> pieces)
        {
            string resolvedName = string.IsNullOrWhiteSpace(arenaName)
                ? DefaultArenaName
                : SanitizeBlueprintField(arenaName);
            if (string.IsNullOrEmpty(resolvedName))
            {
                resolvedName = DefaultArenaName;
            }

            var sb = new StringBuilder(4096);
            sb.Append("#Name:").Append(resolvedName).Append('\n');
            sb.Append("#Creator:ValheimTTT\n");
            sb.Append("#Description:ValheimTTT Sky Arena\n");
            sb.Append("#Pieces\n");

            if (pieces != null)
            {
                for (int i = 0; i < pieces.Count; i++)
                {
                    BlueprintPieceDef p = pieces[i];
                    if (p == null || string.IsNullOrWhiteSpace(p.Prefab))
                    {
                        continue;
                    }

                    string prefab = SanitizeBlueprintField(p.Prefab);
                    if (string.IsNullOrEmpty(prefab))
                    {
                        continue;
                    }

                    string category = string.IsNullOrWhiteSpace(p.Category)
                        ? "Build"
                        : SanitizeBlueprintField(p.Category);
                    if (string.IsNullOrEmpty(category))
                    {
                        category = "Build";
                    }

                    string additionalInfo = SanitizeBlueprintField(p.AdditionalInfo);

                    sb.Append(prefab).Append(';')
                      .Append(category).Append(';')
                      .Append(FormatInvariantFloat(p.PosX)).Append(';')
                      .Append(FormatInvariantFloat(p.PosY)).Append(';')
                      .Append(FormatInvariantFloat(p.PosZ)).Append(';')
                      .Append(FormatInvariantFloat(p.RotX)).Append(';')
                      .Append(FormatInvariantFloat(p.RotY)).Append(';')
                      .Append(FormatInvariantFloat(p.RotZ)).Append(';')
                      .Append(FormatInvariantFloat(p.RotW)).Append(';')
                      .Append(additionalInfo).Append(';')
                      .Append(FormatInvariantFloat(p.ScaleX, 1f)).Append(';')
                      .Append(FormatInvariantFloat(p.ScaleY, 1f)).Append(';')
                      .Append(FormatInvariantFloat(p.ScaleZ, 1f)).Append('\n');
                }
            }

            return sb.ToString();
        }

        public static string SerializeEntitiesJson(ArenaDefinition def)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));

            string arenaName = string.IsNullOrWhiteSpace(def.Name) ? DefaultArenaName : def.Name.Trim();
            var sb = new StringBuilder(4096);
            sb.Append("{\n");
            sb.Append("  \"arenaName\": ").Append(QuoteJsonString(arenaName)).Append(",\n");

            // info_player_deathmatch (playerSpawns)
            sb.Append("  \"info_player_deathmatch\": [");
            if (def.PlayerSpawns.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < def.PlayerSpawns.Count; i++)
                {
                    ArenaSpawnDef sp = def.PlayerSpawns[i];
                    sb.Append("    {\n");
                    sb.Append("      \"x\": ").Append(FormatInvariantFloat(sp.X)).Append(",\n");
                    sb.Append("      \"y\": ").Append(FormatInvariantFloat(sp.Y)).Append(",\n");
                    sb.Append("      \"z\": ").Append(FormatInvariantFloat(sp.Z)).Append(",\n");
                    sb.Append("      \"yaw\": ").Append(FormatInvariantFloat(sp.Yaw)).Append('\n');
                    sb.Append(i + 1 < def.PlayerSpawns.Count ? "    },\n" : "    }\n");
                }
                sb.Append("  ");
            }
            sb.Append("],\n");

            // ttt_random_weapon (weaponSpawns)
            sb.Append("  \"ttt_random_weapon\": [");
            if (def.WeaponSpawns.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < def.WeaponSpawns.Count; i++)
                {
                    LootMarkerDef w = def.WeaponSpawns[i];
                    sb.Append("    {\n");
                    sb.Append("      \"x\": ").Append(FormatInvariantFloat(w.X)).Append(",\n");
                    sb.Append("      \"y\": ").Append(FormatInvariantFloat(w.Y)).Append(",\n");
                    sb.Append("      \"z\": ").Append(FormatInvariantFloat(w.Z)).Append(",\n");
                    sb.Append("      \"weight\": ").Append(FormatInvariantFloat(w.Weight, 1.0f)).Append('\n');
                    sb.Append(i + 1 < def.WeaponSpawns.Count ? "    },\n" : "    }\n");
                }
                sb.Append("  ");
            }
            sb.Append("],\n");

            // ttt_random_ammo (ammoSpawns)
            sb.Append("  \"ttt_random_ammo\": [");
            if (def.AmmoSpawns.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < def.AmmoSpawns.Count; i++)
                {
                    LootMarkerDef a = def.AmmoSpawns[i];
                    sb.Append("    {\n");
                    sb.Append("      \"x\": ").Append(FormatInvariantFloat(a.X)).Append(",\n");
                    sb.Append("      \"y\": ").Append(FormatInvariantFloat(a.Y)).Append(",\n");
                    sb.Append("      \"z\": ").Append(FormatInvariantFloat(a.Z)).Append(",\n");
                    sb.Append("      \"weight\": ").Append(FormatInvariantFloat(a.Weight, 1.0f)).Append('\n');
                    sb.Append(i + 1 < def.AmmoSpawns.Count ? "    },\n" : "    }\n");
                }
                sb.Append("  ");
            }
            sb.Append("],\n");

            // ttt_traitor_check (testers)
            sb.Append("  \"ttt_traitor_check\": [");
            if (def.Testers.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < def.Testers.Count; i++)
                {
                    TesterEntityDef t = def.Testers[i];
                    string testerId = string.IsNullOrWhiteSpace(t.Id) ? "tester_" + (i + 1) : t.Id.Trim();
                    sb.Append("    {\n");
                    sb.Append("      \"id\": ").Append(QuoteJsonString(testerId)).Append(",\n");
                    sb.Append("      \"x\": ").Append(FormatInvariantFloat(t.X)).Append(",\n");
                    sb.Append("      \"y\": ").Append(FormatInvariantFloat(t.Y)).Append(",\n");
                    sb.Append("      \"z\": ").Append(FormatInvariantFloat(t.Z)).Append(",\n");
                    sb.Append("      \"yaw\": ").Append(FormatInvariantFloat(t.Yaw)).Append(",\n");
                    sb.Append("      \"radius\": ").Append(FormatInvariantFloat(t.Radius, 2.2f)).Append(",\n");
                    sb.Append("      \"cooldownSeconds\": ").Append(FormatInvariantFloat(t.CooldownSeconds, 30f)).Append('\n');
                    sb.Append(i + 1 < def.Testers.Count ? "    },\n" : "    }\n");
                }
                sb.Append("  ");
            }
            sb.Append("],\n");

            // ttt_traitor_button (traitorButtons)
            sb.Append("  \"ttt_traitor_button\": [");
            if (def.TraitorButtons.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < def.TraitorButtons.Count; i++)
                {
                    TraitorButtonDef b = def.TraitorButtons[i];
                    int buttonId = b.ButtonId > 0 ? b.ButtonId : (i + 1);
                    string label = string.IsNullOrWhiteSpace(b.Label) ? "Activate Trap" : b.Label.Trim();
                    string action = Enum.IsDefined(typeof(TraitorButtonAction), b.Action)
                        ? b.Action.ToString()
                        : nameof(TraitorButtonAction.TrapdoorDrop);
                    string targetTag = string.IsNullOrWhiteSpace(b.TargetTag) ? string.Empty : b.TargetTag.Trim();

                    sb.Append("    {\n");
                    sb.Append("      \"buttonId\": ").Append(buttonId.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                    sb.Append("      \"label\": ").Append(QuoteJsonString(label)).Append(",\n");
                    sb.Append("      \"action\": ").Append(QuoteJsonString(action)).Append(",\n");
                    sb.Append("      \"x\": ").Append(FormatInvariantFloat(b.PosX)).Append(",\n");
                    sb.Append("      \"y\": ").Append(FormatInvariantFloat(b.PosY)).Append(",\n");
                    sb.Append("      \"z\": ").Append(FormatInvariantFloat(b.PosZ)).Append(",\n");
                    sb.Append("      \"cooldownSeconds\": ").Append(FormatInvariantFloat(b.CooldownSeconds, 45f)).Append(",\n");
                    sb.Append("      \"activationRange\": ").Append(FormatInvariantFloat(b.ActivationRange, 3.5f)).Append(",\n");
                    sb.Append("      \"targetTag\": ").Append(QuoteJsonString(targetTag)).Append('\n');
                    sb.Append(i + 1 < def.TraitorButtons.Count ? "    },\n" : "    }\n");
                }
                sb.Append("  ");
            }
            sb.Append("]\n");

            sb.Append("}\n");
            return sb.ToString();
        }

        public static (string BlueprintPath, string EntitiesPath) SaveArenaToConfigDir(ArenaDefinition def, string? customDir = null)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));

            string safeName = SanitizeArenaFileName(def.Name);
            if (string.IsNullOrEmpty(safeName))
            {
                throw new ArgumentException("Arena name is empty or contains invalid characters.", nameof(def));
            }

            string targetDir = !string.IsNullOrWhiteSpace(customDir)
                ? customDir!
                : GetExternalArenaDirectory();

            Directory.CreateDirectory(targetDir);

            string blueprintPath = Path.Combine(targetDir, safeName + ".blueprint");
            string entitiesPath = Path.Combine(targetDir, safeName + ".entities.json");

            string blueprintContent = SerializeBlueprint(safeName, def.Pieces);
            string entitiesContent = SerializeEntitiesJson(def);

            WriteTextAtomically(blueprintPath, blueprintContent);
            WriteTextAtomically(entitiesPath, entitiesContent);

            return (blueprintPath, entitiesPath);
        }

        private static void WriteTextAtomically(string targetPath, string content)
        {
            string tmpPath = targetPath + ".tmp";
            var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            File.WriteAllText(tmpPath, content, utf8NoBom);

            if (File.Exists(targetPath))
            {
                try
                {
                    File.Replace(tmpPath, targetPath, destinationBackupFileName: null);
                    return;
                }
                catch (PlatformNotSupportedException)
                {
                    // Fall back to delete + move on platforms without File.Replace.
                }
                catch (IOException)
                {
                    // Fall back to delete + move if replace fails across mount boundaries.
                }

                File.Delete(targetPath);
            }

            File.Move(tmpPath, targetPath);
        }

        private static string SanitizeBlueprintField(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

            string trimmed = raw!.Trim();
            var sb = new StringBuilder(trimmed.Length);
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (c == ';' || c == '\r' || c == '\n')
                {
                    continue;
                }

                sb.Append(c);
            }

            return sb.ToString();
        }

        private static string FormatInvariantFloat(float value, float fallbackIfNonFinite = 0f)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                value = fallbackIfNonFinite;
            }

            if (Math.Abs(value) < 1e-6f)
            {
                value = 0f;
            }

            return value.ToString("G9", CultureInfo.InvariantCulture);
        }

        private static string QuoteJsonString(string? value)
        {
            if (string.IsNullOrEmpty(value)) return "\"\"";

            var sb = new StringBuilder(value!.Length + 2);
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        public static ArenaDefinition LoadArena(string? arenaName)
        {
            string resolvedName = string.IsNullOrWhiteSpace(arenaName) ? DefaultArenaName : arenaName!.Trim();

            if (TttGroundedSiteLocator.IsOpenWorldArenaName(resolvedName))
            {
                return TttGroundedSiteLocator.BuildProceduralOpenWorldArena(
                    resolvedName,
                    originX: 0f,
                    originY: TttGroundedSiteLocator.DefaultWaterLevelY + 4f,
                    originZ: 0f,
                    boundaryRadius: TttGroundedSiteLocator.DefaultOpenWorldBoundaryRadius,
                    sampleGroundHeight: (_, _) => TttGroundedSiteLocator.DefaultWaterLevelY + 4f);
            }

            bool isBuiltIn = BuiltInArenaNameSet.Contains(resolvedName);
            if (isBuiltIn && !HasExternalArenaOverride(resolvedName))
            {
                lock (BuiltInArenaCacheLock)
                {
                    if (BuiltInArenaTemplateCache.TryGetValue(resolvedName, out ArenaDefinition? cached))
                    {
                        return CloneArenaDefinition(cached);
                    }
                }

                string embeddedBlueprint = LoadEmbeddedArenaAssetText(resolvedName, ".blueprint")
                    ?? LoadEmbeddedArenaAssetText(DefaultArenaName, ".blueprint")
                    ?? string.Empty;
                string embeddedEntities = LoadEmbeddedArenaAssetText(resolvedName, ".entities.json")
                    ?? LoadEmbeddedArenaAssetText(DefaultArenaName, ".entities.json")
                    ?? "{}";

                var template = new ArenaDefinition { Name = resolvedName };
                ParseBlueprint(embeddedBlueprint, template);
                ParseEntitiesJson(embeddedEntities, template);

                lock (BuiltInArenaCacheLock)
                {
                    BuiltInArenaTemplateCache[resolvedName] = template;
                }

                return CloneArenaDefinition(template);
            }

            string blueprintText = LoadArenaAssetText(resolvedName, ".blueprint")
                ?? LoadArenaAssetText(DefaultArenaName, ".blueprint")
                ?? string.Empty;

            string entitiesJson = LoadArenaAssetText(resolvedName, ".entities.json")
                ?? LoadArenaAssetText(DefaultArenaName, ".entities.json")
                ?? "{}";

            var def = new ArenaDefinition { Name = resolvedName };
            ParseBlueprint(blueprintText, def);
            ParseEntitiesJson(entitiesJson, def);
            return def;
        }

        private static bool HasExternalArenaOverride(string arenaName)
        {
            try
            {
                string externalDir = GetExternalArenaDirectory();
                return File.Exists(Path.Combine(externalDir, arenaName + ".blueprint")) ||
                       File.Exists(Path.Combine(externalDir, arenaName + ".entities.json"));
            }
            catch
            {
                return false;
            }
        }

        private static ArenaDefinition CloneArenaDefinition(ArenaDefinition source)
        {
            var clone = new ArenaDefinition { Name = source.Name };

            clone.Pieces.Capacity = source.Pieces.Count;
            for (int i = 0; i < source.Pieces.Count; i++)
            {
                BlueprintPieceDef p = source.Pieces[i];
                clone.Pieces.Add(new BlueprintPieceDef
                {
                    Prefab = p.Prefab,
                    Category = p.Category,
                    PosX = p.PosX,
                    PosY = p.PosY,
                    PosZ = p.PosZ,
                    RotX = p.RotX,
                    RotY = p.RotY,
                    RotZ = p.RotZ,
                    RotW = p.RotW,
                    AdditionalInfo = p.AdditionalInfo,
                    ScaleX = p.ScaleX,
                    ScaleY = p.ScaleY,
                    ScaleZ = p.ScaleZ
                });
            }

            if (source.SnapPoints.Count > 0)
            {
                clone.SnapPoints.AddRange(source.SnapPoints);
            }

            clone.PlayerSpawns.Capacity = source.PlayerSpawns.Count;
            for (int i = 0; i < source.PlayerSpawns.Count; i++)
            {
                ArenaSpawnDef s = source.PlayerSpawns[i];
                clone.PlayerSpawns.Add(new ArenaSpawnDef
                {
                    X = s.X,
                    Y = s.Y,
                    Z = s.Z,
                    Yaw = s.Yaw
                });
            }

            clone.WeaponSpawns.Capacity = source.WeaponSpawns.Count;
            for (int i = 0; i < source.WeaponSpawns.Count; i++)
            {
                LootMarkerDef w = source.WeaponSpawns[i];
                clone.WeaponSpawns.Add(new LootMarkerDef
                {
                    X = w.X,
                    Y = w.Y,
                    Z = w.Z,
                    Weight = w.Weight
                });
            }

            clone.AmmoSpawns.Capacity = source.AmmoSpawns.Count;
            for (int i = 0; i < source.AmmoSpawns.Count; i++)
            {
                LootMarkerDef a = source.AmmoSpawns[i];
                clone.AmmoSpawns.Add(new LootMarkerDef
                {
                    X = a.X,
                    Y = a.Y,
                    Z = a.Z,
                    Weight = a.Weight
                });
            }

            clone.Testers.Capacity = source.Testers.Count;
            for (int i = 0; i < source.Testers.Count; i++)
            {
                TesterEntityDef t = source.Testers[i];
                clone.Testers.Add(new TesterEntityDef
                {
                    Id = t.Id,
                    X = t.X,
                    Y = t.Y,
                    Z = t.Z,
                    Yaw = t.Yaw,
                    Radius = t.Radius,
                    CooldownSeconds = t.CooldownSeconds
                });
            }

            clone.TraitorButtons.Capacity = source.TraitorButtons.Count;
            for (int i = 0; i < source.TraitorButtons.Count; i++)
            {
                TraitorButtonDef b = source.TraitorButtons[i];
                clone.TraitorButtons.Add(new TraitorButtonDef
                {
                    ButtonId = b.ButtonId,
                    Label = b.Label,
                    Action = b.Action,
                    PosX = b.PosX,
                    PosY = b.PosY,
                    PosZ = b.PosZ,
                    CooldownSeconds = b.CooldownSeconds,
                    NextReadyWorldTime = b.NextReadyWorldTime,
                    ActivationRange = b.ActivationRange,
                    TargetTag = b.TargetTag
                });
            }

            return clone;
        }

        public static void ParseBlueprint(string blueprintText, ArenaDefinition target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (string.IsNullOrWhiteSpace(blueprintText)) return;

            var section = BlueprintSection.Header;
            using var reader = new StringReader(blueprintText);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0) continue;

                if (trimmed.StartsWith("#", StringComparison.Ordinal))
                {
                    if (trimmed.StartsWith("#Name:", StringComparison.OrdinalIgnoreCase))
                    {
                        string parsedName = trimmed.Substring(6).Trim();
                        if (!string.IsNullOrEmpty(parsedName))
                        {
                            target.Name = parsedName;
                        }
                    }
                    else if (trimmed.Equals("#SNAP", StringComparison.OrdinalIgnoreCase) ||
                             trimmed.Equals("#SnapPoints", StringComparison.OrdinalIgnoreCase))
                    {
                        section = BlueprintSection.Snap;
                    }
                    else if (trimmed.Equals("#PIECES", StringComparison.OrdinalIgnoreCase) ||
                             trimmed.Equals("#OBJECTS", StringComparison.OrdinalIgnoreCase))
                    {
                        section = BlueprintSection.Pieces;
                    }
                    continue;
                }

                if (section == BlueprintSection.Snap)
                {
                    if (TryParseSnapPoint(trimmed, out (float X, float Y, float Z) snap))
                    {
                        target.SnapPoints.Add(snap);
                    }
                }
                else if (section == BlueprintSection.Pieces)
                {
                    if (TryParsePieceLine(trimmed, out BlueprintPieceDef? piece) && piece != null)
                    {
                        target.Pieces.Add(piece);
                    }
                }
            }
        }

        public static void ParseEntitiesJson(string jsonText, ArenaDefinition target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (string.IsNullOrWhiteSpace(jsonText)) return;

            object? parsed = MiniJson.Deserialize(jsonText);
            if (!(parsed is Dictionary<string, object?> root)) return;

            if (TryGetString(root, "arenaName", out string? arenaName) && !string.IsNullOrWhiteSpace(arenaName))
            {
                target.Name = arenaName!;
            }

            if (TryGetList(root, "info_player_deathmatch", out var spawns) ||
                TryGetList(root, "playerSpawns", out spawns))
            {
                foreach (var item in spawns)
                {
                    if (!(item is Dictionary<string, object?> obj)) continue;
                    target.PlayerSpawns.Add(new ArenaSpawnDef
                    {
                        X = GetFloat(obj, "x", 0f),
                        Y = GetFloat(obj, "y", 0f),
                        Z = GetFloat(obj, "z", 0f),
                        Yaw = GetFloat(obj, "yaw", 0f)
                    });
                }
            }

            if (TryGetList(root, "ttt_random_weapon", out var weapons) ||
                TryGetList(root, "weaponSpawns", out weapons))
            {
                foreach (var item in weapons)
                {
                    if (!(item is Dictionary<string, object?> obj)) continue;
                    target.WeaponSpawns.Add(new LootMarkerDef
                    {
                        X = GetFloat(obj, "x", 0f),
                        Y = GetFloat(obj, "y", 0f),
                        Z = GetFloat(obj, "z", 0f),
                        Weight = Math.Max(0.01f, GetFloat(obj, "weight", 1.0f))
                    });
                }
            }

            if (TryGetList(root, "ttt_random_ammo", out var ammos) ||
                TryGetList(root, "ammoSpawns", out ammos))
            {
                foreach (var item in ammos)
                {
                    if (!(item is Dictionary<string, object?> obj)) continue;
                    target.AmmoSpawns.Add(new LootMarkerDef
                    {
                        X = GetFloat(obj, "x", 0f),
                        Y = GetFloat(obj, "y", 0f),
                        Z = GetFloat(obj, "z", 0f),
                        Weight = Math.Max(0.01f, GetFloat(obj, "weight", 1.0f))
                    });
                }
            }

            if (TryGetList(root, "ttt_traitor_check", out var testers) ||
                TryGetList(root, "testers", out testers))
            {
                int idx = 1;
                foreach (var item in testers)
                {
                    if (!(item is Dictionary<string, object?> obj)) continue;
                    string id = TryGetString(obj, "id", out string? rawId) && !string.IsNullOrWhiteSpace(rawId)
                        ? rawId!.Trim()
                        : "tester_" + idx;
                    idx++;
                    target.Testers.Add(new TesterEntityDef
                    {
                        Id = id,
                        X = GetFloat(obj, "x", 0f),
                        Y = GetFloat(obj, "y", 0f),
                        Z = GetFloat(obj, "z", 0f),
                        Yaw = GetFloat(obj, "yaw", 0f),
                        Radius = Math.Max(0.5f, GetFloat(obj, "radius", 2.2f)),
                        CooldownSeconds = Math.Max(1f, GetFloat(obj, "cooldownSeconds", 30f))
                    });
                }
            }

            if (TryGetList(root, "ttt_traitor_button", out var buttons) ||
                TryGetList(root, "traitorButtons", out buttons))
            {
                int nextId = 1;
                foreach (var item in buttons)
                {
                    if (!(item is Dictionary<string, object?> obj)) continue;
                    int buttonId = GetInt(obj, "buttonId", nextId);
                    nextId = Math.Max(nextId + 1, buttonId + 1);
                    string label = TryGetString(obj, "label", out string? rawLabel) && !string.IsNullOrWhiteSpace(rawLabel)
                        ? rawLabel!.Trim()
                        : "Activate Trap";
                    string actionStr = TryGetString(obj, "action", out string? rawAction) && !string.IsNullOrWhiteSpace(rawAction)
                        ? rawAction!.Trim()
                        : nameof(TraitorButtonAction.TrapdoorDrop);

                    if (!Enum.TryParse(actionStr, ignoreCase: true, out TraitorButtonAction action) ||
                        !Enum.IsDefined(typeof(TraitorButtonAction), action))
                    {
                        action = TraitorButtonAction.TrapdoorDrop;
                    }

                    string targetTag = TryGetString(obj, "targetTag", out string? rawTag) && !string.IsNullOrWhiteSpace(rawTag)
                        ? rawTag!.Trim()
                        : string.Empty;

                    target.TraitorButtons.Add(new TraitorButtonDef
                    {
                        ButtonId = buttonId,
                        Label = label,
                        Action = action,
                        PosX = GetFloat(obj, "x", 0f),
                        PosY = GetFloat(obj, "y", 0f),
                        PosZ = GetFloat(obj, "z", 0f),
                        CooldownSeconds = Math.Max(1f, GetFloat(obj, "cooldownSeconds", 45f)),
                        ActivationRange = Math.Max(1f, GetFloat(obj, "activationRange", 3.5f)),
                        TargetTag = targetTag,
                        NextReadyWorldTime = 0f
                    });
                }
            }
        }

        /// <summary>
        /// Pure-C# static validator for ArenaDefinition integrity (zero Unity/BepInEx runtime dependencies).
        /// Returns an empty list when the arena satisfies all structural, prefab, spawn, loot, tester, and trap invariants.
        /// </summary>
        public static List<string> ValidateArenaDefinition(ArenaDefinition arena, HashSet<string>? allowedPrefabs = null)
        {
            var errors = new List<string>();
            if (arena == null)
            {
                errors.Add("ArenaDefinition is null.");
                return errors;
            }

            if (string.IsNullOrWhiteSpace(arena.Name))
            {
                errors.Add("Arena Name is empty.");
            }

            if (arena.Pieces.Count == 0)
            {
                errors.Add($"{arena.Name}: Blueprint contains zero pieces.");
                return errors;
            }

            float minX = float.MaxValue;
            float maxX = float.MinValue;
            float minZ = float.MaxValue;
            float maxZ = float.MinValue;
            int doorCount = 0;
            int roofCount = 0;
            var pieceTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < arena.Pieces.Count; i++)
            {
                BlueprintPieceDef p = arena.Pieces[i];
                if (string.IsNullOrWhiteSpace(p.Prefab))
                {
                    errors.Add($"{arena.Name}: Piece #{i} has empty prefab name.");
                    continue;
                }

                if (DisallowedLegacyPrefabs.Contains(p.Prefab))
                {
                    errors.Add($"{arena.Name}: Piece #{i} uses disallowed/smoky prefab '{p.Prefab}'.");
                }

                if (allowedPrefabs != null && !allowedPrefabs.Contains(p.Prefab))
                {
                    errors.Add($"{arena.Name}: Piece #{i} prefab '{p.Prefab}' is not in allowed prefab whitelist.");
                }

                if (p.PosX < minX) minX = p.PosX;
                if (p.PosX > maxX) maxX = p.PosX;
                if (p.PosZ < minZ) minZ = p.PosZ;
                if (p.PosZ > maxZ) maxZ = p.PosZ;

                if (DoorPrefabs.Contains(p.Prefab)) doorCount++;
                if (RoofPrefabs.Contains(p.Prefab)) roofCount++;

                if (!string.IsNullOrWhiteSpace(p.AdditionalInfo))
                {
                    pieceTags.Add(p.AdditionalInfo.Trim());
                }
            }

            float spanX = maxX - minX;
            float spanZ = maxZ - minZ;
            if (spanX < 64.0f || spanZ < 54.0f)
            {
                errors.Add($"{arena.Name}: Footprint {spanX:F1}m x {spanZ:F1}m is below minimum 64m x 54m.");
            }

            if (doorCount < 1)
            {
                errors.Add($"{arena.Name}: Arena must include enterable doors/gates.");
            }

            if (roofCount < 1)
            {
                errors.Add($"{arena.Name}: Arena must include roofed interior structures.");
            }

            // Spawn count, pairwise spacing, and solid floor support
            if (arena.PlayerSpawns.Count < 16)
            {
                errors.Add($"{arena.Name}: Expected at least 16 player spawns, found {arena.PlayerSpawns.Count}.");
            }

            for (int i = 0; i < arena.PlayerSpawns.Count; i++)
            {
                ArenaSpawnDef s = arena.PlayerSpawns[i];
                if (!HasSolidFloorBeneath(arena.Pieces, s.X, s.Y, s.Z, ignoreTrapdoors: true))
                {
                    errors.Add($"{arena.Name}: Spawn #{i} at ({s.X:F1}, {s.Y:F1}, {s.Z:F1}) lacks solid floor support within 1.5m.");
                }

                for (int pIdx = 0; pIdx < arena.Pieces.Count; pIdx++)
                {
                    BlueprintPieceDef obstacle = arena.Pieces[pIdx];
                    if (!FurnitureObstaclePrefabs.Contains(obstacle.Prefab)) continue;

                    float dyObs = s.Y - obstacle.PosY;
                    if (dyObs < -0.5f || dyObs > 1.5f) continue;

                    float dxObs = s.X - obstacle.PosX;
                    float dzObs = s.Z - obstacle.PosZ;
                    float hDist = (float)Math.Sqrt(dxObs * dxObs + dzObs * dzObs);
                    if (hDist < 1.2f)
                    {
                        errors.Add($"{arena.Name}: Spawn #{i} at ({s.X:F1}, {s.Y:F1}, {s.Z:F1}) sits within {hDist:F2}m of obstacle '{obstacle.Prefab}' at ({obstacle.PosX:F1}, {obstacle.PosY:F1}, {obstacle.PosZ:F1}).");
                    }
                }

                for (int j = i + 1; j < arena.PlayerSpawns.Count; j++)
                {
                    ArenaSpawnDef s2 = arena.PlayerSpawns[j];
                    float dx = s.X - s2.X;
                    float dy = s.Y - s2.Y;
                    float dz = s.Z - s2.Z;
                    float dist = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (dist < 3.0f)
                    {
                        errors.Add($"{arena.Name}: Spawns #{i} and #{j} are only {dist:F2}m apart (minimum 3.0m).");
                    }
                }
            }

            // Stairwell headroom / top-landing clearance check for wood_stair and wood_steepstair
            for (int i = 0; i < arena.Pieces.Count; i++)
            {
                BlueprintPieceDef stair = arena.Pieces[i];
                if (!string.Equals(stair.Prefab, "wood_stair", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(stair.Prefab, "wood_steepstair", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                float topY = stair.PosY + 2.0f;
                for (int j = 0; j < arena.Pieces.Count; j++)
                {
                    if (j == i) continue;
                    BlueprintPieceDef floor = arena.Pieces[j];
                    if (!FloorHalfExtents.ContainsKey(floor.Prefab)) continue;

                    if (Math.Abs(floor.PosY - topY) <= 0.25f &&
                        Math.Abs(floor.PosX - stair.PosX) < 0.9f &&
                        Math.Abs(floor.PosZ - stair.PosZ) < 0.9f)
                    {
                        errors.Add($"{arena.Name}: wood_stair at ({stair.PosX:F1}, {stair.PosY:F1}, {stair.PosZ:F1}) has its top landing sealed by '{floor.Prefab}' at ({floor.PosX:F1}, {floor.PosY:F1}, {floor.PosZ:F1}).");
                        break;
                    }
                }
            }

            // Weapon & ammo markers
            if (arena.WeaponSpawns.Count < 20)
            {
                errors.Add($"{arena.Name}: Expected at least 20 weapon spawns, found {arena.WeaponSpawns.Count}.");
            }

            if (arena.AmmoSpawns.Count < 16)
            {
                errors.Add($"{arena.Name}: Expected at least 16 ammo spawns, found {arena.AmmoSpawns.Count}.");
            }

            for (int i = 0; i < arena.WeaponSpawns.Count; i++)
            {
                LootMarkerDef w = arena.WeaponSpawns[i];
                if (!HasSolidFloorBeneath(arena.Pieces, w.X, w.Y, w.Z, ignoreTrapdoors: true))
                {
                    errors.Add($"{arena.Name}: Weapon marker #{i} at ({w.X:F1}, {w.Y:F1}, {w.Z:F1}) lacks solid floor support.");
                }
            }

            for (int i = 0; i < arena.AmmoSpawns.Count; i++)
            {
                LootMarkerDef a = arena.AmmoSpawns[i];
                if (!HasSolidFloorBeneath(arena.Pieces, a.X, a.Y, a.Z, ignoreTrapdoors: true))
                {
                    errors.Add($"{arena.Name}: Ammo marker #{i} at ({a.X:F1}, {a.Y:F1}, {a.Z:F1}) lacks solid floor support.");
                }
            }

            // Testers & containment room tags
            var testerIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (arena.Testers.Count < 1)
            {
                errors.Add($"{arena.Name}: Expected at least 1 Traitor Tester (ttt_traitor_check).");
            }
            else
            {
                for (int i = 0; i < arena.Testers.Count; i++)
                {
                    TesterEntityDef t = arena.Testers[i];
                    if (string.IsNullOrWhiteSpace(t.Id))
                    {
                        errors.Add($"{arena.Name}: Tester #{i} has empty Id.");
                    }
                    else
                    {
                        testerIds.Add(t.Id.Trim());
                    }

                    if (!HasSolidFloorBeneath(arena.Pieces, t.X, t.Y, t.Z, ignoreTrapdoors: true))
                    {
                        errors.Add($"{arena.Name}: Tester '{t.Id}' lacks solid floor support.");
                    }
                }

                if (!pieceTags.Contains("tester_gate"))
                {
                    errors.Add($"{arena.Name}: Missing blueprint piece tagged 'tester_gate' for containment tester.");
                }

                if (!pieceTags.Contains("tester_lantern"))
                {
                    errors.Add($"{arena.Name}: Missing blueprint piece tagged 'tester_lantern' for tester indicator lights.");
                }
            }

            // Traitor buttons & trap tag referential integrity
            if (arena.TraitorButtons.Count < 1)
            {
                errors.Add($"{arena.Name}: Expected at least 1 Traitor Button.");
            }

            var seenButtonIds = new HashSet<int>();
            for (int i = 0; i < arena.TraitorButtons.Count; i++)
            {
                TraitorButtonDef btn = arena.TraitorButtons[i];
                if (!seenButtonIds.Add(btn.ButtonId))
                {
                    errors.Add($"{arena.Name}: Duplicate Traitor Button ID {btn.ButtonId}.");
                }

                if (!Enum.IsDefined(typeof(TraitorButtonAction), btn.Action))
                {
                    errors.Add($"{arena.Name}: Button {btn.ButtonId} has invalid action '{btn.Action}'.");
                }

                if (btn.Action == TraitorButtonAction.SabotageTester)
                {
                    if (!string.IsNullOrWhiteSpace(btn.TargetTag) &&
                        !testerIds.Contains(btn.TargetTag) &&
                        !pieceTags.Contains(btn.TargetTag))
                    {
                        errors.Add($"{arena.Name}: SabotageTester button {btn.ButtonId} ('{btn.Label}') references unknown tester/tag '{btn.TargetTag}'.");
                    }
                }
                else if (!string.IsNullOrWhiteSpace(btn.TargetTag) && !pieceTags.Contains(btn.TargetTag))
                {
                    errors.Add($"{arena.Name}: Button {btn.ButtonId} ('{btn.Label}') references missing TargetTag '{btn.TargetTag}'.");
                }

                if (btn.Action == TraitorButtonAction.TrapdoorDrop)
                {
                    if (string.IsNullOrWhiteSpace(btn.TargetTag))
                    {
                        errors.Add($"{arena.Name}: TrapdoorDrop button {btn.ButtonId} must specify a TargetTag.");
                    }
                    else
                    {
                        int trapPieceCount = 0;
                        for (int pIdx = 0; pIdx < arena.Pieces.Count; pIdx++)
                        {
                            BlueprintPieceDef tp = arena.Pieces[pIdx];
                            if (!string.Equals(tp.AdditionalInfo, btn.TargetTag, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            trapPieceCount++;
                            for (int oIdx = 0; oIdx < arena.Pieces.Count; oIdx++)
                            {
                                if (oIdx == pIdx) continue;
                                BlueprintPieceDef other = arena.Pieces[oIdx];
                                if (!FloorHalfExtents.ContainsKey(other.Prefab)) continue;
                                if (other.PosY < tp.PosY - 0.1f &&
                                    Math.Abs(other.PosX - tp.PosX) <= 1.0f &&
                                    Math.Abs(other.PosZ - tp.PosZ) <= 1.0f)
                                {
                                    errors.Add($"{arena.Name}: Trapdoor piece '{btn.TargetTag}' at ({tp.PosX:F1},{tp.PosY:F1},{tp.PosZ:F1}) is not over void (blocked by floor at Y={other.PosY:F1}).");
                                    break;
                                }
                            }
                        }

                        if (trapPieceCount == 0)
                        {
                            errors.Add($"{arena.Name}: TrapdoorDrop button {btn.ButtonId} TargetTag '{btn.TargetTag}' matched 0 pieces.");
                        }
                    }
                }
            }

            return errors;
        }

        private static bool HasSolidFloorBeneath(
            IReadOnlyList<BlueprintPieceDef> pieces,
            float px,
            float py,
            float pz,
            bool ignoreTrapdoors)
        {
            for (int i = 0; i < pieces.Count; i++)
            {
                BlueprintPieceDef p = pieces[i];
                if (!FloorHalfExtents.TryGetValue(p.Prefab, out var ext))
                {
                    continue;
                }

                if (ignoreTrapdoors &&
                    !string.IsNullOrEmpty(p.AdditionalInfo) &&
                    p.AdditionalInfo.StartsWith("trapdoor", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                float hw = ext.HalfW * Math.Max(0.1f, Math.Abs(p.ScaleX));
                float hd = ext.HalfD * Math.Max(0.1f, Math.Abs(p.ScaleZ));
                float dy = py - p.PosY;
                if (dy >= 0f && dy <= 1.5f &&
                    Math.Abs(px - p.PosX) <= hw &&
                    Math.Abs(pz - p.PosZ) <= hd)
                {
                    return true;
                }
            }

            return false;
        }

        private static string? LoadArenaAssetText(string arenaName, string extension)
        {
            try
            {
                string externalDir = GetExternalArenaDirectory();
                string externalPath = Path.Combine(externalDir, arenaName + extension);
                if (File.Exists(externalPath))
                {
                    return File.ReadAllText(externalPath, Encoding.UTF8);
                }
            }
            catch
            {
                // Fall back to embedded resources.
            }

            return LoadEmbeddedArenaAssetText(arenaName, extension);
        }

        private static string? LoadEmbeddedArenaAssetText(string arenaName, string extension)
        {
            Assembly asm = typeof(BlueprintArenaLoader).Assembly;
            string resourceName = EmbeddedPrefix + arenaName + extension;
            using Stream? stream = asm.GetManifestResourceStream(resourceName);
            if (stream == null) return null;

            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        private static bool TryParseSnapPoint(string line, out (float X, float Y, float Z) point)
        {
            point = (0f, 0f, 0f);
            string[] parts = line.Split(';');
            if (parts.Length < 3) return false;
            if (!TryParseFloat(parts[0], out float x) ||
                !TryParseFloat(parts[1], out float y) ||
                !TryParseFloat(parts[2], out float z))
            {
                return false;
            }

            point = (x, y, z);
            return true;
        }

        private static bool TryParsePieceLine(string line, out BlueprintPieceDef? piece)
        {
            piece = null;
            string[] parts = line.Split(';');
            if (parts.Length < 9) return false;

            string prefab = parts[0].Trim();
            if (string.IsNullOrEmpty(prefab)) return false;

            string category = parts[1].Trim();
            if (!TryParseFloat(parts[2], out float px) ||
                !TryParseFloat(parts[3], out float py) ||
                !TryParseFloat(parts[4], out float pz) ||
                !TryParseFloat(parts[5], out float rx) ||
                !TryParseFloat(parts[6], out float ry) ||
                !TryParseFloat(parts[7], out float rz) ||
                !TryParseFloat(parts[8], out float rw))
            {
                return false;
            }

            float sqrMag = rx * rx + ry * ry + rz * rz + rw * rw;
            if (sqrMag < 1e-6f)
            {
                rx = 0f;
                ry = 0f;
                rz = 0f;
                rw = 1f;
            }
            else
            {
                float invMag = 1f / (float)Math.Sqrt(sqrMag);
                rx *= invMag;
                ry *= invMag;
                rz *= invMag;
                rw *= invMag;
            }

            string info = parts.Length > 9 ? parts[9].Trim() : string.Empty;
            float sx = parts.Length > 10 && TryParseFloat(parts[10], out float parsedSx) ? parsedSx : 1f;
            float sy = parts.Length > 11 && TryParseFloat(parts[11], out float parsedSy) ? parsedSy : 1f;
            float sz = parts.Length > 12 && TryParseFloat(parts[12], out float parsedSz) ? parsedSz : 1f;

            piece = new BlueprintPieceDef
            {
                Prefab = prefab,
                Category = category,
                PosX = px,
                PosY = py,
                PosZ = pz,
                RotX = rx,
                RotY = ry,
                RotZ = rz,
                RotW = rw,
                AdditionalInfo = info,
                ScaleX = sx,
                ScaleY = sy,
                ScaleZ = sz
            };
            return true;
        }

        private static bool TryParseFloat(string raw, out float value)
        {
            return float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryGetString(Dictionary<string, object?> dict, string key, out string? value)
        {
            value = null;
            if (dict.TryGetValue(key, out object? raw) && raw is string str)
            {
                value = str;
                return true;
            }
            return false;
        }

        private static bool TryGetList(Dictionary<string, object?> dict, string key, out List<object?> list)
        {
            if (dict.TryGetValue(key, out object? raw) && raw is List<object?> found)
            {
                list = found;
                return true;
            }
            list = new List<object?>();
            return false;
        }

        private static float GetFloat(Dictionary<string, object?> dict, string key, float fallback)
        {
            if (!dict.TryGetValue(key, out object? raw) || raw == null) return fallback;
            switch (raw)
            {
                case double d: return (float)d;
                case float f: return f;
                case long l: return l;
                case int i: return i;
                case string s when TryParseFloat(s, out float parsed): return parsed;
                default: return fallback;
            }
        }

        private static int GetInt(Dictionary<string, object?> dict, string key, int fallback)
        {
            if (!dict.TryGetValue(key, out object? raw) || raw == null) return fallback;
            switch (raw)
            {
                case long l: return (int)l;
                case int i: return i;
                case double d: return (int)Math.Round(d);
                case string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed): return parsed;
                default: return fallback;
            }
        }

        private enum BlueprintSection
        {
            Header,
            Snap,
            Pieces
        }

        private sealed class MiniJson
        {
            private readonly string _json;
            private int _index;

            private MiniJson(string json)
            {
                _json = json;
            }

            public static object? Deserialize(string json)
            {
                var parser = new MiniJson(json);
                return parser.ParseValue();
            }

            private object? ParseValue()
            {
                SkipWhitespace();
                if (_index >= _json.Length) return null;

                char c = _json[_index];
                switch (c)
                {
                    case '{': return ParseObject();
                    case '[': return ParseArray();
                    case '"': return ParseString();
                    case 't':
                    case 'f':
                    case 'n': return ParseLiteral();
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber();
                        _index++;
                        return null;
                }
            }

            private Dictionary<string, object?> ParseObject()
            {
                var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                _index++; // '{'

                while (true)
                {
                    SkipWhitespace();
                    if (_index >= _json.Length) break;
                    if (_json[_index] == '}')
                    {
                        _index++;
                        break;
                    }
                    if (_json[_index] == ',')
                    {
                        _index++;
                        continue;
                    }

                    string key = ParseString();
                    SkipWhitespace();
                    if (_index < _json.Length && _json[_index] == ':') _index++;
                    object? val = ParseValue();
                    dict[key] = val;
                }

                return dict;
            }

            private List<object?> ParseArray()
            {
                var list = new List<object?>();
                _index++; // '['

                while (true)
                {
                    SkipWhitespace();
                    if (_index >= _json.Length) break;
                    if (_json[_index] == ']')
                    {
                        _index++;
                        break;
                    }
                    if (_json[_index] == ',')
                    {
                        _index++;
                        continue;
                    }

                    list.Add(ParseValue());
                }

                return list;
            }

            private string ParseString()
            {
                var sb = new StringBuilder();
                if (_index < _json.Length && _json[_index] == '"') _index++;

                while (_index < _json.Length)
                {
                    char c = _json[_index++];
                    if (c == '"') break;
                    if (c == '\\' && _index < _json.Length)
                    {
                        char esc = _json[_index++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (_index + 4 <= _json.Length &&
                                    int.TryParse(_json.Substring(_index, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                                {
                                    sb.Append((char)code);
                                    _index += 4;
                                }
                                break;
                            default:
                                sb.Append(esc);
                                break;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }

                return sb.ToString();
            }

            private object? ParseNumber()
            {
                int start = _index;
                while (_index < _json.Length)
                {
                    char c = _json[_index];
                    if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E')
                    {
                        _index++;
                    }
                    else
                    {
                        break;
                    }
                }

                string raw = _json.Substring(start, _index - start);
                if (raw.IndexOf('.') < 0 && raw.IndexOf('e') < 0 && raw.IndexOf('E') < 0 &&
                    long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l))
                {
                    return l;
                }
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                {
                    return d;
                }
                return 0.0;
            }

            private object? ParseLiteral()
            {
                if (_json.IndexOf("true", _index, StringComparison.Ordinal) == _index)
                {
                    _index += 4;
                    return true;
                }
                if (_json.IndexOf("false", _index, StringComparison.Ordinal) == _index)
                {
                    _index += 5;
                    return false;
                }
                if (_json.IndexOf("null", _index, StringComparison.Ordinal) == _index)
                {
                    _index += 4;
                    return null;
                }
                _index++;
                return null;
            }

            private void SkipWhitespace()
            {
                while (_index < _json.Length && char.IsWhiteSpace(_json[_index]))
                {
                    _index++;
                }
            }
        }
    }
}
