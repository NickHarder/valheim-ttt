using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using BepInEx;
using ValheimTTT.Core;

namespace ValheimTTT.Config
{
    /// <summary>
    /// Optional per-weapon balance overrides loaded from WeaponAndGadgetBalance.json.
    /// Null fields preserve the built-in WeaponStatRegistry defaults.
    /// </summary>
    public sealed class WeaponBalanceOverride
    {
        public float? Blunt { get; set; }
        public float? Slash { get; set; }
        public float? Pierce { get; set; }
        public float? Fire { get; set; }
        public float? ReloadTimeOverride { get; set; }
        public float? ProjectileVel { get; set; }
        public float? ProjectileAccuracy { get; set; }
        public float? MovementModifier { get; set; }
        public float? ServerMaxRangeMeters { get; set; }
        public int? ProjectilesCount { get; set; }
        public int? MaxStack { get; set; }
        public int? FloorSpawnStackCount { get; set; }

        public bool HasAnyOverride =>
            Blunt.HasValue ||
            Slash.HasValue ||
            Pierce.HasValue ||
            Fire.HasValue ||
            ReloadTimeOverride.HasValue ||
            ProjectileVel.HasValue ||
            ProjectileAccuracy.HasValue ||
            MovementModifier.HasValue ||
            ServerMaxRangeMeters.HasValue ||
            ProjectilesCount.HasValue ||
            MaxStack.HasValue ||
            FloorSpawnStackCount.HasValue;

        public WeaponBalanceOverride Clone()
        {
            return new WeaponBalanceOverride
            {
                Blunt = Blunt,
                Slash = Slash,
                Pierce = Pierce,
                Fire = Fire,
                ReloadTimeOverride = ReloadTimeOverride,
                ProjectileVel = ProjectileVel,
                ProjectileAccuracy = ProjectileAccuracy,
                MovementModifier = MovementModifier,
                ServerMaxRangeMeters = ServerMaxRangeMeters,
                ProjectilesCount = ProjectilesCount,
                MaxStack = MaxStack,
                FloorSpawnStackCount = FloorSpawnStackCount
            };
        }
    }

    /// <summary>
    /// Live-editable weapon, gadget, role, and mutator balance parameters for ValheimTTT v3.5.0.
    /// Defaults preserve backward compatibility with existing v3.3/v3.4 gameplay tests (with MeadPoisonDps = 10.5f).
    /// </summary>
    public sealed class TttBalanceData
    {
        public int SchemaVersion { get; set; } = 1;

        public Dictionary<string, WeaponBalanceOverride> Weapons { get; set; } =
            new Dictionary<string, WeaponBalanceOverride>(StringComparer.OrdinalIgnoreCase);

        // Banquet Mead & Venom-Laced Mead
        public float MeadHealHp { get; set; } = 15f;
        public float MeadDelaySec { get; set; } = 8f;
        public float MeadPoisonDps { get; set; } = 10.5f;
        public float MeadPoisonDurationSec { get; set; } = 10f;

        // Odin's Raven Horn
        public float RavenFlightSec { get; set; } = 6f;
        public float RavenCooldownSec { get; set; } = 25f;
        public int RavenUses { get; set; } = 2;
        public float RavenTetherRadius { get; set; } = 32f;

        // Hugin's Ward Stone
        public float WardRadiusMeters { get; set; } = 14f;
        public float WardCooldownSec { get; set; } = 4f;

        // Runic C4
        public float C4BlastRadius { get; set; } = 12f;
        public float C4BaseDamage { get; set; } = 250f;

        // Medium Role
        public float MediumEchoRange { get; set; } = 22f;
        public float MediumEchoInterval { get; set; } = 10f;
        public float MediumWitnessRadius { get; set; } = 14f;

        // Ashlands Cinder Storm Mutator
        public float CinderStormInterval { get; set; } = 28f;
        public float CinderStormDuration { get; set; } = 10f;
        public float CinderStormDps { get; set; } = 3f;

        // Draugr Valkyrie Pact Mutator
        public float DraugrRiseDelaySec { get; set; } = 45f;
        public int DraugrMaxThralls { get; set; } = 4;

        // Jackal Role
        public int JackalKillsPerCredit { get; set; } = 2;
        public List<string> JackalAllowedShopItemIds { get; set; } = CreateDefaultJackalShopItems();

        // v3.5.0 Valheim Twists & Polish Toggles
        public float PocketPortalDurationSec { get; set; } = 25.0f;
        public int PocketPortalMaxTransits { get; set; } = 4;
        public float TarFlaskSlowMultiplier { get; set; } = 0.65f;
        public float TarFlaskDurationSec { get; set; } = 5.0f;
        public float TarFlaskRadiusMeters { get; set; } = 4.0f;
        public float TarFlaskIgnitionBonusDamage { get; set; } = 45.0f;
        public float FramingVialTagRangeMeters { get; set; } = 3.0f;
        public float FramingVialTagWindowSec { get; set; } = 45.0f;
        public float FramingVialFalseDnaDurationSec { get; set; } = 40.0f;
        public float HearthRestedRadiusMeters { get; set; } = 4.5f;
        public float HearthRestedGatherSec { get; set; } = 6.0f;
        public float HearthRestedMistPierceMeters { get; set; } = 4.0f;
        public bool HearthRestedEnabled { get; set; } = true;
        public bool MusicStingersEnabled { get; set; } = true;
        public bool TacticalRadarEnabled { get; set; } = true;

        public static List<string> CreateDefaultJackalShopItems()
        {
            return new List<string>
            {
                TttShopItemIds.BodyArmor,
                TttShopItemIds.Radar,
                TttShopItemIds.Teleporter,
                TttShopItemIds.AssassinDagger,
                TttShopItemIds.SilencedBow,
                TttShopItemIds.FlareGun,
                TttShopItemIds.Disguiser,
                TttShopItemIds.OdinRavenHorn
            };
        }

        public bool IsJackalShopItemAllowed(string? itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId) || JackalAllowedShopItemIds == null)
            {
                return false;
            }

            string needle = itemId!.Trim();
            for (int i = 0; i < JackalAllowedShopItemIds.Count; i++)
            {
                if (string.Equals(JackalAllowedShopItemIds[i], needle, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public TttBalanceData Clone()
        {
            var copy = new TttBalanceData
            {
                SchemaVersion = SchemaVersion,
                MeadHealHp = MeadHealHp,
                MeadDelaySec = MeadDelaySec,
                MeadPoisonDps = MeadPoisonDps,
                MeadPoisonDurationSec = MeadPoisonDurationSec,
                RavenFlightSec = RavenFlightSec,
                RavenCooldownSec = RavenCooldownSec,
                RavenUses = RavenUses,
                RavenTetherRadius = RavenTetherRadius,
                WardRadiusMeters = WardRadiusMeters,
                WardCooldownSec = WardCooldownSec,
                C4BlastRadius = C4BlastRadius,
                C4BaseDamage = C4BaseDamage,
                MediumEchoRange = MediumEchoRange,
                MediumEchoInterval = MediumEchoInterval,
                MediumWitnessRadius = MediumWitnessRadius,
                CinderStormInterval = CinderStormInterval,
                CinderStormDuration = CinderStormDuration,
                CinderStormDps = CinderStormDps,
                DraugrRiseDelaySec = DraugrRiseDelaySec,
                DraugrMaxThralls = DraugrMaxThralls,
                JackalKillsPerCredit = JackalKillsPerCredit,
                PocketPortalDurationSec = PocketPortalDurationSec,
                PocketPortalMaxTransits = PocketPortalMaxTransits,
                TarFlaskSlowMultiplier = TarFlaskSlowMultiplier,
                TarFlaskDurationSec = TarFlaskDurationSec,
                TarFlaskRadiusMeters = TarFlaskRadiusMeters,
                TarFlaskIgnitionBonusDamage = TarFlaskIgnitionBonusDamage,
                FramingVialTagRangeMeters = FramingVialTagRangeMeters,
                FramingVialTagWindowSec = FramingVialTagWindowSec,
                FramingVialFalseDnaDurationSec = FramingVialFalseDnaDurationSec,
                HearthRestedRadiusMeters = HearthRestedRadiusMeters,
                HearthRestedGatherSec = HearthRestedGatherSec,
                HearthRestedMistPierceMeters = HearthRestedMistPierceMeters,
                HearthRestedEnabled = HearthRestedEnabled,
                MusicStingersEnabled = MusicStingersEnabled,
                TacticalRadarEnabled = TacticalRadarEnabled,
                Weapons = new Dictionary<string, WeaponBalanceOverride>(StringComparer.OrdinalIgnoreCase),
                JackalAllowedShopItemIds = JackalAllowedShopItemIds != null
                    ? new List<string>(JackalAllowedShopItemIds)
                    : CreateDefaultJackalShopItems()
            };

            if (Weapons != null)
            {
                foreach (KeyValuePair<string, WeaponBalanceOverride> kv in Weapons)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value != null)
                    {
                        copy.Weapons[kv.Key.Trim()] = kv.Value.Clone();
                    }
                }
            }

            return copy;
        }
    }

    /// <summary>
    /// Hot-reloadable, zero-dependency pure-C# Live Balance Config manager for ValheimTTT v3.4.0.
    /// </summary>
    public static class TttBalanceConfig
    {
        public const string BalanceFileName = "WeaponAndGadgetBalance.json";
        public const int MaxDecompressedBytes = 262144;
        private const int MaxJsonDepth = 32;
        private const long ReloadDebounceTicks = 350L * TimeSpan.TicksPerMillisecond;
        private const long SelfWriteSuppressTicks = 600L * TimeSpan.TicksPerMillisecond;

        private static readonly object SyncLock = new object();
        private static TttBalanceData _current = new TttBalanceData();
        private static FileSystemWatcher? _watcher;
        private static string? _watchedConfigRoot;
        private static bool _reloadPending;
        private static long _lastChangeUtcTicks;
        private static long _ignoreWatcherUntilUtcTicks;

        public static TttBalanceData Current
        {
            get
            {
                lock (SyncLock)
                {
                    return _current;
                }
            }
        }

        public static event Action<TttBalanceData>? OnBalanceChanged;

        public static bool IsJackalShopItemAllowed(string? itemId)
        {
            return Current.IsJackalShopItemAllowed(itemId);
        }

        internal static string ResolveConfigRoot(string? configRoot)
        {
            if (!string.IsNullOrWhiteSpace(configRoot))
            {
                return configRoot!.Trim();
            }

            try
            {
                string bepPath = ReadBepInExConfigPathSafe();
                if (!string.IsNullOrWhiteSpace(bepPath))
                {
                    return bepPath;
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

        public static string GetBalanceFilePath(string? configRoot = null)
        {
            return Path.Combine(ResolveConfigRoot(configRoot), "ValheimTTT", BalanceFileName);
        }

        public static void Initialize(string? configRoot = null)
        {
            DisposeWatcher();

            string filePath = GetBalanceFilePath(configRoot);
            string? directory = Path.GetDirectoryName(filePath);

            try
            {
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory!);
                }

                if (!File.Exists(filePath))
                {
                    TttBalanceData template = CreateDefaultForDisk();
                    WriteFileSafely(filePath, SerializeToJson(template));
                }
            }
            catch
            {
                // Ignore filesystem errors in read-only or headless contexts.
            }

            if (!ReloadFromDisk(out _, configRoot))
            {
                TttBalanceData fallback = Sanitize(new TttBalanceData());
                lock (SyncLock)
                {
                    _current = fallback;
                }

                ApplyToRegistry();
            }

            StartWatcher(configRoot, directory);
        }

        public static void PollPendingReload()
        {
            string? rootToReload = null;
            lock (SyncLock)
            {
                if (!_reloadPending)
                {
                    return;
                }

                long elapsed = DateTime.UtcNow.Ticks - _lastChangeUtcTicks;
                if (elapsed < ReloadDebounceTicks)
                {
                    return;
                }

                _reloadPending = false;
                rootToReload = _watchedConfigRoot;
            }

            ReloadFromDisk(out _, rootToReload);
        }

        public static void DisposeWatcher()
        {
            FileSystemWatcher? oldWatcher;
            lock (SyncLock)
            {
                oldWatcher = _watcher;
                _watcher = null;
                _watchedConfigRoot = null;
                _reloadPending = false;
                _lastChangeUtcTicks = 0L;
            }

            if (oldWatcher != null)
            {
                try
                {
                    oldWatcher.EnableRaisingEvents = false;
                    oldWatcher.Dispose();
                }
                catch
                {
                    // Ignore disposal errors.
                }
            }
        }

        public static bool ReloadFromDisk(out string status, string? configRoot = null)
        {
            string filePath = GetBalanceFilePath(configRoot);
            if (!File.Exists(filePath))
            {
                status = $"Balance file not found at '{filePath}'.";
                return false;
            }

            string json;
            try
            {
                using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                json = reader.ReadToEnd();
            }
            catch (Exception ex)
            {
                status = $"Failed to read balance file '{filePath}': {ex.Message}";
                return false;
            }

            if (!TryDeserializeFromJson(json, out TttBalanceData parsed, out string parseError))
            {
                status = $"Invalid balance JSON in '{filePath}': {parseError}";
                return false;
            }

            TttBalanceData sanitized = Sanitize(parsed);
            lock (SyncLock)
            {
                _current = sanitized;
            }

            ApplyToRegistry();
            OnBalanceChanged?.Invoke(sanitized);
            status = $"Reloaded balance config ({sanitized.Weapons.Count} weapon entries).";
            return true;
        }

        public static bool ApplyData(TttBalanceData data, bool saveToDisk, out string status, string? configRoot = null)
        {
            if (data == null)
            {
                status = "Balance data cannot be null.";
                return false;
            }

            TttBalanceData sanitized = Sanitize(data);
            if (saveToDisk)
            {
                string filePath = GetBalanceFilePath(configRoot);
                try
                {
                    WriteFileSafely(filePath, SerializeToJson(sanitized));
                }
                catch (Exception ex)
                {
                    status = $"Failed to save balance file '{filePath}': {ex.Message}";
                    return false;
                }
            }

            lock (SyncLock)
            {
                _current = sanitized;
            }

            ApplyToRegistry();
            OnBalanceChanged?.Invoke(sanitized);
            status = saveToDisk
                ? $"Applied and saved balance config ({sanitized.Weapons.Count} weapon entries)."
                : $"Applied balance config in memory ({sanitized.Weapons.Count} weapon entries).";
            return true;
        }

        public static bool ResetToDefaults(bool saveToDisk, out string status, string? configRoot = null)
        {
            TttBalanceData defaults = Sanitize(new TttBalanceData());
            if (saveToDisk)
            {
                string filePath = GetBalanceFilePath(configRoot);
                try
                {
                    TttBalanceData diskTemplate = CreateDefaultForDisk();
                    WriteFileSafely(filePath, SerializeToJson(diskTemplate));
                }
                catch (Exception ex)
                {
                    status = $"Failed to write default balance file '{filePath}': {ex.Message}";
                    return false;
                }
            }

            lock (SyncLock)
            {
                _current = defaults;
            }

            WeaponStatRegistry.ResetBalanceOverrides();
            ApplyToRegistry();
            OnBalanceChanged?.Invoke(defaults);
            status = saveToDisk
                ? "Reset balance config to defaults and saved to disk."
                : "Reset balance config to defaults.";
            return true;
        }

        public static void ApplyToRegistry()
        {
            TttBalanceData snapshot = Current;
            WeaponStatRegistry.ApplyBalanceOverrides(snapshot.Weapons);
        }

        public static byte[] ToCompressedBytes(TttBalanceData? data = null)
        {
            TttBalanceData source = Sanitize(data ?? Current);
            string json = SerializeToJson(source);
            byte[] utf8 = Encoding.UTF8.GetBytes(json);

            using var output = new MemoryStream();
            using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
            {
                deflate.Write(utf8, 0, utf8.Length);
            }

            return output.ToArray();
        }

        public static bool ApplyCompressedBytes(byte[] compressed)
        {
            if (compressed == null || compressed.Length == 0)
            {
                return false;
            }

            string json;
            try
            {
                using var input = new MemoryStream(compressed);
                using var deflate = new DeflateStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();

                byte[] buffer = new byte[4096];
                int totalRead = 0;
                int read;
                while ((read = deflate.Read(buffer, 0, buffer.Length)) > 0)
                {
                    totalRead += read;
                    if (totalRead > MaxDecompressedBytes)
                    {
                        return false;
                    }

                    output.Write(buffer, 0, read);
                }

                json = Encoding.UTF8.GetString(output.ToArray());
            }
            catch
            {
                return false;
            }

            if (!TryDeserializeFromJson(json, out TttBalanceData parsed, out _))
            {
                return false;
            }

            TttBalanceData sanitized = Sanitize(parsed);
            lock (SyncLock)
            {
                _current = sanitized;
            }

            ApplyToRegistry();
            OnBalanceChanged?.Invoke(sanitized);
            return true;
        }

        public static string SerializeToJson(TttBalanceData data)
        {
            TttBalanceData sanitized = Sanitize(data ?? new TttBalanceData());
            var sb = new StringBuilder(4096);
            WriteBalanceObject(sb, sanitized, indentLevel: 0, includeComments: true);
            sb.Append('\n');
            return sb.ToString();
        }

        public static bool TryDeserializeFromJson(string json, out TttBalanceData data, out string error)
        {
            data = new TttBalanceData();
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(json))
            {
                error = "JSON input is empty.";
                return false;
            }

            if (!MiniJson.TryParse(json, out object? rootObj, out string parseErr))
            {
                error = parseErr;
                return false;
            }

            if (rootObj is not Dictionary<string, object?> rootDict)
            {
                error = "Root JSON value must be an object.";
                return false;
            }

            data = Sanitize(PopulateBalanceDataFromJsonObject(rootDict));
            return true;
        }

        internal static void WriteBalanceObject(StringBuilder sb, TttBalanceData data, int indentLevel, bool includeComments)
        {
            TttBalanceData sanitized = Sanitize(data);
            string indent0 = Indent(indentLevel);
            string indent1 = Indent(indentLevel + 1);
            string indent2 = Indent(indentLevel + 2);

            sb.Append("{\n");
            if (includeComments)
            {
                sb.Append(indent1).Append("\"_comment\": \"ValheimTTT v3.5.0 Live Balance Studio. Edit any number and save to hot-reload live; invalid/negative values are clamped safely.\",\n");
            }

            sb.Append(indent1).Append("\"SchemaVersion\": ").Append(sanitized.SchemaVersion.ToString(CultureInfo.InvariantCulture)).Append(",\n");

            sb.Append(indent1).Append("\"GadgetsAndModes\": {\n");
            WriteFloatField(sb, indent2, "MeadHealHp", sanitized.MeadHealHp, trailingComma: true);
            WriteFloatField(sb, indent2, "MeadDelaySec", sanitized.MeadDelaySec, trailingComma: true);
            WriteFloatField(sb, indent2, "MeadPoisonDps", sanitized.MeadPoisonDps, trailingComma: true);
            WriteFloatField(sb, indent2, "MeadPoisonDurationSec", sanitized.MeadPoisonDurationSec, trailingComma: true);
            WriteFloatField(sb, indent2, "RavenFlightSec", sanitized.RavenFlightSec, trailingComma: true);
            WriteFloatField(sb, indent2, "RavenCooldownSec", sanitized.RavenCooldownSec, trailingComma: true);
            WriteIntField(sb, indent2, "RavenUses", sanitized.RavenUses, trailingComma: true);
            WriteFloatField(sb, indent2, "RavenTetherRadius", sanitized.RavenTetherRadius, trailingComma: true);
            WriteFloatField(sb, indent2, "WardRadiusMeters", sanitized.WardRadiusMeters, trailingComma: true);
            WriteFloatField(sb, indent2, "WardCooldownSec", sanitized.WardCooldownSec, trailingComma: true);
            WriteFloatField(sb, indent2, "C4BlastRadius", sanitized.C4BlastRadius, trailingComma: true);
            WriteFloatField(sb, indent2, "C4BaseDamage", sanitized.C4BaseDamage, trailingComma: true);
            WriteFloatField(sb, indent2, "MediumEchoRange", sanitized.MediumEchoRange, trailingComma: true);
            WriteFloatField(sb, indent2, "MediumEchoInterval", sanitized.MediumEchoInterval, trailingComma: true);
            WriteFloatField(sb, indent2, "MediumWitnessRadius", sanitized.MediumWitnessRadius, trailingComma: true);
            WriteFloatField(sb, indent2, "CinderStormInterval", sanitized.CinderStormInterval, trailingComma: true);
            WriteFloatField(sb, indent2, "CinderStormDuration", sanitized.CinderStormDuration, trailingComma: true);
            WriteFloatField(sb, indent2, "CinderStormDps", sanitized.CinderStormDps, trailingComma: true);
            WriteFloatField(sb, indent2, "DraugrRiseDelaySec", sanitized.DraugrRiseDelaySec, trailingComma: true);
            WriteIntField(sb, indent2, "DraugrMaxThralls", sanitized.DraugrMaxThralls, trailingComma: true);
            WriteIntField(sb, indent2, "JackalKillsPerCredit", sanitized.JackalKillsPerCredit, trailingComma: true);
            WriteFloatField(sb, indent2, "PocketPortalDurationSec", sanitized.PocketPortalDurationSec, trailingComma: true);
            WriteIntField(sb, indent2, "PocketPortalMaxTransits", sanitized.PocketPortalMaxTransits, trailingComma: true);
            WriteFloatField(sb, indent2, "TarFlaskSlowMultiplier", sanitized.TarFlaskSlowMultiplier, trailingComma: true);
            WriteFloatField(sb, indent2, "TarFlaskDurationSec", sanitized.TarFlaskDurationSec, trailingComma: true);
            WriteFloatField(sb, indent2, "TarFlaskRadiusMeters", sanitized.TarFlaskRadiusMeters, trailingComma: true);
            WriteFloatField(sb, indent2, "TarFlaskIgnitionBonusDamage", sanitized.TarFlaskIgnitionBonusDamage, trailingComma: true);
            WriteFloatField(sb, indent2, "FramingVialTagRangeMeters", sanitized.FramingVialTagRangeMeters, trailingComma: true);
            WriteFloatField(sb, indent2, "FramingVialTagWindowSec", sanitized.FramingVialTagWindowSec, trailingComma: true);
            WriteFloatField(sb, indent2, "FramingVialFalseDnaDurationSec", sanitized.FramingVialFalseDnaDurationSec, trailingComma: true);
            WriteFloatField(sb, indent2, "HearthRestedRadiusMeters", sanitized.HearthRestedRadiusMeters, trailingComma: true);
            WriteFloatField(sb, indent2, "HearthRestedGatherSec", sanitized.HearthRestedGatherSec, trailingComma: true);
            WriteFloatField(sb, indent2, "HearthRestedMistPierceMeters", sanitized.HearthRestedMistPierceMeters, trailingComma: true);
            WriteBoolField(sb, indent2, "HearthRestedEnabled", sanitized.HearthRestedEnabled, trailingComma: true);
            WriteBoolField(sb, indent2, "MusicStingersEnabled", sanitized.MusicStingersEnabled, trailingComma: true);
            WriteBoolField(sb, indent2, "TacticalRadarEnabled", sanitized.TacticalRadarEnabled, trailingComma: true);

            sb.Append(indent2).Append("\"JackalAllowedShopItemIds\": [");
            for (int i = 0; i < sanitized.JackalAllowedShopItemIds.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }

                MiniJson.WriteEscapedString(sb, sanitized.JackalAllowedShopItemIds[i]);
            }

            sb.Append("]\n");
            sb.Append(indent1).Append("},\n");

            sb.Append(indent1).Append("\"Weapons\": {");
            var sortedWeaponKeys = new List<string>(sanitized.Weapons.Keys);
            sortedWeaponKeys.Sort(StringComparer.OrdinalIgnoreCase);

            if (sortedWeaponKeys.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < sortedWeaponKeys.Count; i++)
                {
                    string key = sortedWeaponKeys[i];
                    WeaponBalanceOverride ov = sanitized.Weapons[key];
                    sb.Append(indent2);
                    MiniJson.WriteEscapedString(sb, key);
                    sb.Append(": {");
                    WriteWeaponOverrideFields(sb, ov, indentLevel + 3);
                    sb.Append('}');
                    if (i < sortedWeaponKeys.Count - 1)
                    {
                        sb.Append(',');
                    }

                    sb.Append('\n');
                }

                sb.Append(indent1);
            }

            sb.Append("}\n");
            sb.Append(indent0).Append('}');
        }

        private static void WriteWeaponOverrideFields(StringBuilder sb, WeaponBalanceOverride ov, int indentLevel)
        {
            var entries = new List<(string Name, string Value)>();
            if (ov.Blunt.HasValue) entries.Add(("Blunt", FormatFloat(ov.Blunt.Value)));
            if (ov.Slash.HasValue) entries.Add(("Slash", FormatFloat(ov.Slash.Value)));
            if (ov.Pierce.HasValue) entries.Add(("Pierce", FormatFloat(ov.Pierce.Value)));
            if (ov.Fire.HasValue) entries.Add(("Fire", FormatFloat(ov.Fire.Value)));
            if (ov.ReloadTimeOverride.HasValue) entries.Add(("ReloadTimeOverride", FormatFloat(ov.ReloadTimeOverride.Value)));
            if (ov.ProjectileVel.HasValue) entries.Add(("ProjectileVel", FormatFloat(ov.ProjectileVel.Value)));
            if (ov.ProjectileAccuracy.HasValue) entries.Add(("ProjectileAccuracy", FormatFloat(ov.ProjectileAccuracy.Value)));
            if (ov.MovementModifier.HasValue) entries.Add(("MovementModifier", FormatFloat(ov.MovementModifier.Value)));
            if (ov.ServerMaxRangeMeters.HasValue) entries.Add(("ServerMaxRangeMeters", FormatFloat(ov.ServerMaxRangeMeters.Value)));
            if (ov.ProjectilesCount.HasValue) entries.Add(("ProjectilesCount", ov.ProjectilesCount.Value.ToString(CultureInfo.InvariantCulture)));
            if (ov.MaxStack.HasValue) entries.Add(("MaxStack", ov.MaxStack.Value.ToString(CultureInfo.InvariantCulture)));
            if (ov.FloorSpawnStackCount.HasValue) entries.Add(("FloorSpawnStackCount", ov.FloorSpawnStackCount.Value.ToString(CultureInfo.InvariantCulture)));

            if (entries.Count == 0)
            {
                return;
            }

            string indent = Indent(indentLevel);
            string closingIndent = Indent(indentLevel - 1);
            sb.Append('\n');
            for (int i = 0; i < entries.Count; i++)
            {
                sb.Append(indent);
                MiniJson.WriteEscapedString(sb, entries[i].Name);
                sb.Append(": ").Append(entries[i].Value);
                if (i < entries.Count - 1)
                {
                    sb.Append(',');
                }

                sb.Append('\n');
            }

            sb.Append(closingIndent);
        }

        internal static TttBalanceData PopulateBalanceDataFromJsonObject(Dictionary<string, object?> root)
        {
            var data = new TttBalanceData();
            if (root == null)
            {
                return data;
            }

            if (TryGetInt(root, "SchemaVersion", out int schemaVer))
            {
                data.SchemaVersion = schemaVer;
            }

            // Support both nested "GadgetsAndModes" and flat root keys for user convenience.
            Dictionary<string, object?> gadgetSource =
                TryGetObject(root, "GadgetsAndModes", out Dictionary<string, object?>? nestedGadgets) && nestedGadgets != null
                    ? nestedGadgets
                    : root;

            ReadGadgetFields(root, data);
            if (!ReferenceEquals(gadgetSource, root))
            {
                ReadGadgetFields(gadgetSource, data);
            }

            if (TryGetObject(root, "Weapons", out Dictionary<string, object?>? weaponsObj) && weaponsObj != null)
            {
                foreach (KeyValuePair<string, object?> kv in weaponsObj)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key) || kv.Key.StartsWith("_comment", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (kv.Value is not Dictionary<string, object?> weaponDict)
                    {
                        continue;
                    }

                    var ov = new WeaponBalanceOverride();
                    if (TryGetFloat(weaponDict, "Blunt", out float blunt)) ov.Blunt = blunt;
                    if (TryGetFloat(weaponDict, "Slash", out float slash)) ov.Slash = slash;
                    if (TryGetFloat(weaponDict, "Pierce", out float pierce)) ov.Pierce = pierce;
                    if (TryGetFloat(weaponDict, "Fire", out float fire)) ov.Fire = fire;
                    if (TryGetFloat(weaponDict, "ReloadTimeOverride", out float reload)) ov.ReloadTimeOverride = reload;
                    if (TryGetFloat(weaponDict, "ProjectileVel", out float vel)) ov.ProjectileVel = vel;
                    if (TryGetFloat(weaponDict, "ProjectileAccuracy", out float acc)) ov.ProjectileAccuracy = acc;
                    if (TryGetFloat(weaponDict, "MovementModifier", out float move)) ov.MovementModifier = move;
                    if (TryGetFloat(weaponDict, "ServerMaxRangeMeters", out float range)) ov.ServerMaxRangeMeters = range;
                    if (TryGetInt(weaponDict, "ProjectilesCount", out int projCount)) ov.ProjectilesCount = projCount;
                    if (TryGetInt(weaponDict, "MaxStack", out int maxStack)) ov.MaxStack = maxStack;
                    if (TryGetInt(weaponDict, "FloorSpawnStackCount", out int floorStack)) ov.FloorSpawnStackCount = floorStack;

                    data.Weapons[kv.Key.Trim()] = ov;
                }
            }

            return data;
        }

        private static void ReadGadgetFields(Dictionary<string, object?> source, TttBalanceData data)
        {
            if (TryGetFloat(source, "MeadHealHp", out float meadHeal)) data.MeadHealHp = meadHeal;
            if (TryGetFloat(source, "MeadDelaySec", out float meadDelay)) data.MeadDelaySec = meadDelay;
            if (TryGetFloat(source, "MeadPoisonDps", out float meadDps)) data.MeadPoisonDps = meadDps;
            if (TryGetFloat(source, "MeadPoisonDurationSec", out float meadDur)) data.MeadPoisonDurationSec = meadDur;
            if (TryGetFloat(source, "RavenFlightSec", out float ravenFlight)) data.RavenFlightSec = ravenFlight;
            if (TryGetFloat(source, "RavenCooldownSec", out float ravenCd)) data.RavenCooldownSec = ravenCd;
            if (TryGetInt(source, "RavenUses", out int ravenUses)) data.RavenUses = ravenUses;
            if (TryGetFloat(source, "RavenTetherRadius", out float ravenTether)) data.RavenTetherRadius = ravenTether;
            if (TryGetFloat(source, "WardRadiusMeters", out float wardRadius)) data.WardRadiusMeters = wardRadius;
            if (TryGetFloat(source, "WardCooldownSec", out float wardCd)) data.WardCooldownSec = wardCd;
            if (TryGetFloat(source, "C4BlastRadius", out float c4Radius)) data.C4BlastRadius = c4Radius;
            if (TryGetFloat(source, "C4BaseDamage", out float c4Dmg)) data.C4BaseDamage = c4Dmg;
            if (TryGetFloat(source, "MediumEchoRange", out float medRange)) data.MediumEchoRange = medRange;
            if (TryGetFloat(source, "MediumEchoInterval", out float medInterval)) data.MediumEchoInterval = medInterval;
            if (TryGetFloat(source, "MediumWitnessRadius", out float medWitness)) data.MediumWitnessRadius = medWitness;
            if (TryGetFloat(source, "CinderStormInterval", out float cinderInterval)) data.CinderStormInterval = cinderInterval;
            if (TryGetFloat(source, "CinderStormDuration", out float cinderDur)) data.CinderStormDuration = cinderDur;
            if (TryGetFloat(source, "CinderStormDps", out float cinderDps)) data.CinderStormDps = cinderDps;
            if (TryGetFloat(source, "DraugrRiseDelaySec", out float draugrDelay)) data.DraugrRiseDelaySec = draugrDelay;
            if (TryGetInt(source, "DraugrMaxThralls", out int draugrMax)) data.DraugrMaxThralls = draugrMax;
            if (TryGetInt(source, "JackalKillsPerCredit", out int jackalKills)) data.JackalKillsPerCredit = jackalKills;
            if (TryGetFloat(source, "PocketPortalDurationSec", out float portalDur)) data.PocketPortalDurationSec = portalDur;
            if (TryGetInt(source, "PocketPortalMaxTransits", out int portalTransits)) data.PocketPortalMaxTransits = portalTransits;
            if (TryGetFloat(source, "TarFlaskSlowMultiplier", out float tarSlow)) data.TarFlaskSlowMultiplier = tarSlow;
            if (TryGetFloat(source, "TarFlaskDurationSec", out float tarDur)) data.TarFlaskDurationSec = tarDur;
            if (TryGetFloat(source, "TarFlaskRadiusMeters", out float tarRadius)) data.TarFlaskRadiusMeters = tarRadius;
            if (TryGetFloat(source, "TarFlaskIgnitionBonusDamage", out float tarBonusDmg)) data.TarFlaskIgnitionBonusDamage = tarBonusDmg;
            if (TryGetFloat(source, "FramingVialTagRangeMeters", out float framingRange)) data.FramingVialTagRangeMeters = framingRange;
            if (TryGetFloat(source, "FramingVialTagWindowSec", out float framingWindow)) data.FramingVialTagWindowSec = framingWindow;
            if (TryGetFloat(source, "FramingVialFalseDnaDurationSec", out float framingFalseDna)) data.FramingVialFalseDnaDurationSec = framingFalseDna;
            if (TryGetFloat(source, "HearthRestedRadiusMeters", out float hearthRadius)) data.HearthRestedRadiusMeters = hearthRadius;
            if (TryGetFloat(source, "HearthRestedGatherSec", out float hearthGather)) data.HearthRestedGatherSec = hearthGather;
            if (TryGetFloat(source, "HearthRestedMistPierceMeters", out float hearthMistPierce)) data.HearthRestedMistPierceMeters = hearthMistPierce;
            if (TryGetBool(source, "HearthRestedEnabled", out bool hearthEnabled)) data.HearthRestedEnabled = hearthEnabled;
            if (TryGetBool(source, "MusicStingersEnabled", out bool musicStingers)) data.MusicStingersEnabled = musicStingers;
            if (TryGetBool(source, "TacticalRadarEnabled", out bool tacticalRadar)) data.TacticalRadarEnabled = tacticalRadar;

            if (source.TryGetValue("JackalAllowedShopItemIds", out object? rawList) && rawList is List<object?> array)
            {
                var items = new List<string>();
                for (int i = 0; i < array.Count; i++)
                {
                    if (array[i] is string s && !string.IsNullOrWhiteSpace(s))
                    {
                        items.Add(s.Trim());
                    }
                }

                data.JackalAllowedShopItemIds = items;
            }
        }

        public static TttBalanceData Sanitize(TttBalanceData? raw)
        {
            TttBalanceData src = raw ?? new TttBalanceData();
            var clean = new TttBalanceData
            {
                SchemaVersion = src.SchemaVersion < 1 ? 1 : src.SchemaVersion,
                MeadHealHp = ClampFloat(src.MeadHealHp, 0f, 100f, 15f),
                MeadDelaySec = ClampFloat(src.MeadDelaySec, 0f, 60f, 8f),
                MeadPoisonDps = ClampFloat(src.MeadPoisonDps, 0f, 100f, 10.5f),
                MeadPoisonDurationSec = ClampFloat(src.MeadPoisonDurationSec, 0f, 120f, 10f),
                RavenFlightSec = ClampFloat(src.RavenFlightSec, 1f, 60f, 6f),
                RavenCooldownSec = ClampFloat(src.RavenCooldownSec, 1f, 300f, 25f),
                RavenUses = ClampInt(src.RavenUses, 0, 20),
                RavenTetherRadius = ClampFloat(src.RavenTetherRadius, 5f, 200f, 32f),
                WardRadiusMeters = ClampFloat(src.WardRadiusMeters, 2f, 80f, 14f),
                WardCooldownSec = ClampFloat(src.WardCooldownSec, 0.5f, 60f, 4f),
                C4BlastRadius = ClampFloat(src.C4BlastRadius, 2f, 60f, 12f),
                C4BaseDamage = ClampFloat(src.C4BaseDamage, 10f, 1000f, 250f),
                MediumEchoRange = ClampFloat(src.MediumEchoRange, 2f, 150f, 22f),
                MediumEchoInterval = ClampFloat(src.MediumEchoInterval, 1f, 120f, 10f),
                MediumWitnessRadius = ClampFloat(src.MediumWitnessRadius, 2f, 100f, 14f),
                CinderStormInterval = ClampFloat(src.CinderStormInterval, 5f, 300f, 28f),
                CinderStormDuration = ClampFloat(src.CinderStormDuration, 1f, 120f, 10f),
                CinderStormDps = ClampFloat(src.CinderStormDps, 0f, 100f, 3f),
                DraugrRiseDelaySec = ClampFloat(src.DraugrRiseDelaySec, 3f, 300f, 45f),
                DraugrMaxThralls = ClampInt(src.DraugrMaxThralls, 0, 20),
                JackalKillsPerCredit = ClampInt(src.JackalKillsPerCredit, 1, 20),
                PocketPortalDurationSec = ClampFloat(src.PocketPortalDurationSec, 5f, 180f, 25.0f),
                PocketPortalMaxTransits = ClampInt(src.PocketPortalMaxTransits, 1, 32),
                TarFlaskSlowMultiplier = ClampFloat(src.TarFlaskSlowMultiplier, 0.20f, 1.0f, 0.65f),
                TarFlaskDurationSec = ClampFloat(src.TarFlaskDurationSec, 1f, 30f, 5.0f),
                TarFlaskRadiusMeters = ClampFloat(src.TarFlaskRadiusMeters, 1f, 15f, 4.0f),
                TarFlaskIgnitionBonusDamage = ClampFloat(src.TarFlaskIgnitionBonusDamage, 0f, 150f, 45.0f),
                FramingVialTagRangeMeters = ClampFloat(src.FramingVialTagRangeMeters, 1f, 12f, 3.0f),
                FramingVialTagWindowSec = ClampFloat(src.FramingVialTagWindowSec, 5f, 180f, 45.0f),
                FramingVialFalseDnaDurationSec = ClampFloat(src.FramingVialFalseDnaDurationSec, 5f, 180f, 40.0f),
                HearthRestedRadiusMeters = ClampFloat(src.HearthRestedRadiusMeters, 1.5f, 20f, 4.5f),
                HearthRestedGatherSec = ClampFloat(src.HearthRestedGatherSec, 1f, 60f, 6.0f),
                HearthRestedMistPierceMeters = ClampFloat(src.HearthRestedMistPierceMeters, 0f, 30f, 4.0f),
                HearthRestedEnabled = src.HearthRestedEnabled,
                MusicStingersEnabled = src.MusicStingersEnabled,
                TacticalRadarEnabled = src.TacticalRadarEnabled,
                Weapons = new Dictionary<string, WeaponBalanceOverride>(StringComparer.OrdinalIgnoreCase),
                JackalAllowedShopItemIds = new List<string>()
            };

            if (src.JackalAllowedShopItemIds == null)
            {
                clean.JackalAllowedShopItemIds = TttBalanceData.CreateDefaultJackalShopItems();
            }
            else
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < src.JackalAllowedShopItemIds.Count; i++)
                {
                    string item = src.JackalAllowedShopItemIds[i];
                    if (!string.IsNullOrWhiteSpace(item))
                    {
                        string trimmed = item.Trim();
                        if (seen.Add(trimmed))
                        {
                            clean.JackalAllowedShopItemIds.Add(trimmed);
                        }
                    }
                }
            }

            if (src.Weapons != null)
            {
                foreach (KeyValuePair<string, WeaponBalanceOverride> kv in src.Weapons)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null)
                    {
                        continue;
                    }

                    WeaponBalanceOverride sanitizedOv = SanitizeWeaponOverride(kv.Value);
                    if (sanitizedOv.HasAnyOverride)
                    {
                        clean.Weapons[kv.Key.Trim()] = sanitizedOv;
                    }
                }
            }

            return clean;
        }

        private static WeaponBalanceOverride SanitizeWeaponOverride(WeaponBalanceOverride raw)
        {
            return new WeaponBalanceOverride
            {
                Blunt = ClampNullableFloat(raw.Blunt, 0f, 2000f),
                Slash = ClampNullableFloat(raw.Slash, 0f, 2000f),
                Pierce = ClampNullableFloat(raw.Pierce, 0f, 2000f),
                Fire = ClampNullableFloat(raw.Fire, 0f, 2000f),
                ReloadTimeOverride = ClampNullableFloat(raw.ReloadTimeOverride, 0.05f, 30f),
                ProjectileVel = ClampNullableFloat(raw.ProjectileVel, 1f, 1000f),
                ProjectileAccuracy = ClampNullableFloat(raw.ProjectileAccuracy, 0f, 90f),
                MovementModifier = ClampNullableFloat(raw.MovementModifier, -0.75f, 1.0f),
                ServerMaxRangeMeters = ClampNullableFloat(raw.ServerMaxRangeMeters, 1f, 500f),
                ProjectilesCount = ClampNullableInt(raw.ProjectilesCount, 1, 32),
                MaxStack = ClampNullableInt(raw.MaxStack, 1, 99),
                FloorSpawnStackCount = ClampNullableInt(raw.FloorSpawnStackCount, 1, 99)
            };
        }

        private static TttBalanceData CreateDefaultForDisk()
        {
            var data = new TttBalanceData();
            IReadOnlyList<WeaponStatProfile> defaults = WeaponStatRegistry.GetDefaultProfilesSnapshot();
            for (int i = 0; i < defaults.Count; i++)
            {
                WeaponStatProfile p = defaults[i];
                var ov = new WeaponBalanceOverride();
                if (!p.ZeroAllDamage)
                {
                    if (p.Blunt > 0f) ov.Blunt = p.Blunt;
                    if (p.Slash > 0f) ov.Slash = p.Slash;
                    if (p.Pierce > 0f) ov.Pierce = p.Pierce;
                    if (p.Fire > 0f) ov.Fire = p.Fire;
                }

                if (p.ReloadTimeOverride > 0f) ov.ReloadTimeOverride = p.ReloadTimeOverride;
                if (p.ProjectileVel > 0f) ov.ProjectileVel = p.ProjectileVel;
                if (p.ProjectileAccuracy >= 0f) ov.ProjectileAccuracy = p.ProjectileAccuracy;
                if (Math.Abs(p.MovementModifier) > 0.0001f) ov.MovementModifier = p.MovementModifier;
                if (p.ServerMaxRangeMeters > 0f) ov.ServerMaxRangeMeters = p.ServerMaxRangeMeters;
                if (p.ProjectilesCount > 1) ov.ProjectilesCount = p.ProjectilesCount;
                if (p.MaxStack > 1) ov.MaxStack = p.MaxStack;
                if (p.FloorSpawnStackCount > 1) ov.FloorSpawnStackCount = p.FloorSpawnStackCount;

                if (!ov.HasAnyOverride)
                {
                    ov.MovementModifier = p.MovementModifier;
                }

                data.Weapons[p.PrefabId] = ov;
            }

            return Sanitize(data);
        }

        private static void WriteFileSafely(string filePath, string content)
        {
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir!);
            }

            lock (SyncLock)
            {
                _ignoreWatcherUntilUtcTicks = DateTime.UtcNow.Ticks + SelfWriteSuppressTicks;
            }

            File.WriteAllText(filePath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        private static void StartWatcher(string? configRoot, string? directory)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return;
            }

            try
            {
                var watcher = new FileSystemWatcher(directory!, "*.*")
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.Size,
                    IncludeSubdirectories = false
                };

                watcher.Changed += OnWatcherEvent;
                watcher.Created += OnWatcherEvent;
                watcher.Renamed += OnWatcherRenamed;
                watcher.EnableRaisingEvents = true;

                lock (SyncLock)
                {
                    _watcher = watcher;
                    _watchedConfigRoot = configRoot;
                }
            }
            catch
            {
                // Ignore watcher setup failures in restricted filesystems.
            }
        }

        private static void OnWatcherEvent(object sender, FileSystemEventArgs e)
        {
            if (e == null || !IsBalanceFileName(e.FullPath))
            {
                return;
            }

            MarkReloadPending();
        }

        private static void OnWatcherRenamed(object sender, RenamedEventArgs e)
        {
            if (e == null || (!IsBalanceFileName(e.FullPath) && !IsBalanceFileName(e.OldFullPath)))
            {
                return;
            }

            MarkReloadPending();
        }

        private static bool IsBalanceFileName(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            string fileName = Path.GetFileName(path);
            return string.Equals(fileName, BalanceFileName, StringComparison.OrdinalIgnoreCase);
        }

        private static void MarkReloadPending()
        {
            long now = DateTime.UtcNow.Ticks;
            lock (SyncLock)
            {
                if (now < _ignoreWatcherUntilUtcTicks)
                {
                    return;
                }

                _reloadPending = true;
                _lastChangeUtcTicks = now;
            }
        }

        private static float ClampFloat(float value, float min, float max, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return fallback;
            }

            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static float? ClampNullableFloat(float? value, float min, float max)
        {
            if (!value.HasValue)
            {
                return null;
            }

            float v = value.Value;
            if (float.IsNaN(v) || float.IsInfinity(v))
            {
                return null;
            }

            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static int? ClampNullableInt(int? value, int min, int max)
        {
            if (!value.HasValue)
            {
                return null;
            }

            return ClampInt(value.Value, min, max);
        }

        private static bool TryGetObject(Dictionary<string, object?> dict, string key, out Dictionary<string, object?>? value)
        {
            if (dict.TryGetValue(key, out object? raw) && raw is Dictionary<string, object?> obj)
            {
                value = obj;
                return true;
            }

            value = null;
            return false;
        }

        private static bool TryGetFloat(Dictionary<string, object?> dict, string key, out float value)
        {
            value = 0f;
            if (!dict.TryGetValue(key, out object? raw) || raw == null)
            {
                return false;
            }

            if (raw is double d)
            {
                value = (float)d;
                return true;
            }

            if (raw is long l)
            {
                value = l;
                return true;
            }

            if (raw is string s && float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
            {
                value = parsed;
                return true;
            }

            return false;
        }

        private static bool TryGetInt(Dictionary<string, object?> dict, string key, out int value)
        {
            value = 0;
            if (!dict.TryGetValue(key, out object? raw) || raw == null)
            {
                return false;
            }

            if (raw is long l)
            {
                if (l > int.MaxValue) { value = int.MaxValue; return true; }
                if (l < int.MinValue) { value = int.MinValue; return true; }
                value = (int)l;
                return true;
            }

            if (raw is double d)
            {
                if (double.IsNaN(d) || double.IsInfinity(d))
                {
                    return false;
                }

                double rounded = Math.Round(d);
                if (rounded > int.MaxValue) { value = int.MaxValue; return true; }
                if (rounded < int.MinValue) { value = int.MinValue; return true; }
                value = (int)rounded;
                return true;
            }

            if (raw is string s && int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                value = parsed;
                return true;
            }

            return false;
        }

        private static bool TryGetBool(Dictionary<string, object?> dict, string key, out bool value)
        {
            value = false;
            if (!dict.TryGetValue(key, out object? raw) || raw == null)
            {
                return false;
            }

            if (raw is bool b)
            {
                value = b;
                return true;
            }

            if (raw is long l)
            {
                value = l != 0L;
                return true;
            }

            if (raw is double d)
            {
                if (double.IsNaN(d) || double.IsInfinity(d))
                {
                    return false;
                }

                value = Math.Abs(d) > double.Epsilon;
                return true;
            }

            if (raw is string s && bool.TryParse(s.Trim(), out bool parsed))
            {
                value = parsed;
                return true;
            }

            return false;
        }

        private static void WriteBoolField(StringBuilder sb, string indent, string name, bool value, bool trailingComma)
        {
            sb.Append(indent);
            MiniJson.WriteEscapedString(sb, name);
            sb.Append(": ").Append(value ? "true" : "false");
            if (trailingComma)
            {
                sb.Append(',');
            }

            sb.Append('\n');
        }

        private static void WriteFloatField(StringBuilder sb, string indent, string name, float value, bool trailingComma)
        {
            sb.Append(indent);
            MiniJson.WriteEscapedString(sb, name);
            sb.Append(": ").Append(FormatFloat(value));
            if (trailingComma)
            {
                sb.Append(',');
            }

            sb.Append('\n');
        }

        private static void WriteIntField(StringBuilder sb, string indent, string name, int value, bool trailingComma)
        {
            sb.Append(indent);
            MiniJson.WriteEscapedString(sb, name);
            sb.Append(": ").Append(value.ToString(CultureInfo.InvariantCulture));
            if (trailingComma)
            {
                sb.Append(',');
            }

            sb.Append('\n');
        }

        private static string FormatFloat(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return "0";
            }

            return value.ToString("0.####", CultureInfo.InvariantCulture);
        }

        internal static string Indent(int level)
        {
            return level <= 0 ? string.Empty : new string(' ', level * 2);
        }

        /// <summary>
        /// Zero-dependency pure-C# JSON parser and string escaper supporting // and /* */ comments
        /// and trailing commas. Shared internally by TttBalanceConfig and TttProfileManager.
        /// </summary>
        internal static class MiniJson
        {
            public static bool TryParse(string text, out object? result, out string error)
            {
                result = null;
                error = string.Empty;
                if (string.IsNullOrWhiteSpace(text))
                {
                    error = "Empty JSON input.";
                    return false;
                }

                var parser = new Parser(text);
                if (!parser.TryParseRoot(out result, out error))
                {
                    result = null;
                    return false;
                }

                return true;
            }

            public static void WriteEscapedString(StringBuilder sb, string? value)
            {
                sb.Append('"');
                if (!string.IsNullOrEmpty(value))
                {
                    for (int i = 0; i < value!.Length; i++)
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
                }

                sb.Append('"');
            }

            private struct Parser
            {
                private readonly string _src;
                private int _pos;

                public Parser(string src)
                {
                    _src = src;
                    _pos = 0;
                    if (_src.Length > 0 && _src[0] == '\uFEFF')
                    {
                        _pos = 1;
                    }
                }

                public bool TryParseRoot(out object? value, out string error)
                {
                    if (!SkipWhitespaceAndComments(out error))
                    {
                        value = null;
                        return false;
                    }

                    if (!TryParseValue(0, out value, out error))
                    {
                        return false;
                    }

                    if (!SkipWhitespaceAndComments(out error))
                    {
                        return false;
                    }

                    if (_pos < _src.Length)
                    {
                        error = $"Unexpected trailing character '{_src[_pos]}' at index {_pos}.";
                        return false;
                    }

                    return true;
                }

                private bool TryParseValue(int depth, out object? value, out string error)
                {
                    value = null;
                    if (depth > MaxJsonDepth)
                    {
                        error = "JSON nesting depth limit exceeded.";
                        return false;
                    }

                    if (!SkipWhitespaceAndComments(out error))
                    {
                        return false;
                    }

                    if (_pos >= _src.Length)
                    {
                        error = "Unexpected end of JSON input.";
                        return false;
                    }

                    char c = _src[_pos];
                    if (c == '{') return TryParseObject(depth + 1, out value, out error);
                    if (c == '[') return TryParseArray(depth + 1, out value, out error);
                    if (c == '"')
                    {
                        if (!TryParseString(out string str, out error))
                        {
                            return false;
                        }

                        value = str;
                        return true;
                    }

                    if (c == '-' || (c >= '0' && c <= '9'))
                    {
                        return TryParseNumber(out value, out error);
                    }

                    if (MatchLiteral("true"))
                    {
                        value = true;
                        return true;
                    }

                    if (MatchLiteral("false"))
                    {
                        value = false;
                        return true;
                    }

                    if (MatchLiteral("null"))
                    {
                        value = null;
                        return true;
                    }

                    error = $"Unexpected token '{c}' at index {_pos}.";
                    return false;
                }

                private bool TryParseObject(int depth, out object? result, out string error)
                {
                    result = null;
                    _pos++; // consume '{'
                    var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

                    if (!SkipWhitespaceAndComments(out error))
                    {
                        return false;
                    }

                    if (_pos < _src.Length && _src[_pos] == '}')
                    {
                        _pos++;
                        result = dict;
                        return true;
                    }

                    while (true)
                    {
                        if (!SkipWhitespaceAndComments(out error))
                        {
                            return false;
                        }

                        if (_pos >= _src.Length)
                        {
                            error = "Unterminated JSON object.";
                            return false;
                        }

                        if (_src[_pos] == '}')
                        {
                            _pos++;
                            result = dict;
                            return true;
                        }

                        if (_src[_pos] != '"')
                        {
                            error = $"Expected string key in object at index {_pos}.";
                            return false;
                        }

                        if (!TryParseString(out string key, out error))
                        {
                            return false;
                        }

                        if (!SkipWhitespaceAndComments(out error))
                        {
                            return false;
                        }

                        if (_pos >= _src.Length || _src[_pos] != ':')
                        {
                            error = $"Expected ':' after key '{key}' at index {_pos}.";
                            return false;
                        }

                        _pos++; // consume ':'
                        if (!TryParseValue(depth, out object? val, out error))
                        {
                            return false;
                        }

                        dict[key] = val;

                        if (!SkipWhitespaceAndComments(out error))
                        {
                            return false;
                        }

                        if (_pos >= _src.Length)
                        {
                            error = "Unterminated JSON object.";
                            return false;
                        }

                        if (_src[_pos] == ',')
                        {
                            _pos++;
                            continue;
                        }

                        if (_src[_pos] == '}')
                        {
                            _pos++;
                            result = dict;
                            return true;
                        }

                        error = $"Expected ',' or '}}' in object at index {_pos}.";
                        return false;
                    }
                }

                private bool TryParseArray(int depth, out object? result, out string error)
                {
                    result = null;
                    _pos++; // consume '['
                    var list = new List<object?>();

                    if (!SkipWhitespaceAndComments(out error))
                    {
                        return false;
                    }

                    if (_pos < _src.Length && _src[_pos] == ']')
                    {
                        _pos++;
                        result = list;
                        return true;
                    }

                    while (true)
                    {
                        if (!SkipWhitespaceAndComments(out error))
                        {
                            return false;
                        }

                        if (_pos >= _src.Length)
                        {
                            error = "Unterminated JSON array.";
                            return false;
                        }

                        if (_src[_pos] == ']')
                        {
                            _pos++;
                            result = list;
                            return true;
                        }

                        if (!TryParseValue(depth, out object? elem, out error))
                        {
                            return false;
                        }

                        list.Add(elem);

                        if (!SkipWhitespaceAndComments(out error))
                        {
                            return false;
                        }

                        if (_pos >= _src.Length)
                        {
                            error = "Unterminated JSON array.";
                            return false;
                        }

                        if (_src[_pos] == ',')
                        {
                            _pos++;
                            continue;
                        }

                        if (_src[_pos] == ']')
                        {
                            _pos++;
                            result = list;
                            return true;
                        }

                        error = $"Expected ',' or ']' in array at index {_pos}.";
                        return false;
                    }
                }

                private bool TryParseString(out string result, out string error)
                {
                    result = string.Empty;
                    error = string.Empty;
                    _pos++; // consume opening '"'
                    var sb = new StringBuilder();

                    while (_pos < _src.Length)
                    {
                        char c = _src[_pos++];
                        if (c == '"')
                        {
                            result = sb.ToString();
                            return true;
                        }

                        if (c == '\\')
                        {
                            if (_pos >= _src.Length)
                            {
                                error = "Unterminated escape sequence in string.";
                                return false;
                            }

                            char esc = _src[_pos++];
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
                                    if (_pos + 4 > _src.Length)
                                    {
                                        error = "Incomplete \\uXXXX escape sequence.";
                                        return false;
                                    }

                                    string hex = _src.Substring(_pos, 4);
                                    if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int codeUnit))
                                    {
                                        error = $"Invalid \\u escape '\\u{hex}'.";
                                        return false;
                                    }

                                    sb.Append((char)codeUnit);
                                    _pos += 4;
                                    break;
                                default:
                                    error = $"Invalid escape character '\\{esc}'.";
                                    return false;
                            }
                        }
                        else if (c < 0x20)
                        {
                            error = $"Unescaped control character in string at index {_pos - 1}.";
                            return false;
                        }
                        else
                        {
                            sb.Append(c);
                        }
                    }

                    error = "Unterminated string literal.";
                    return false;
                }

                private bool TryParseNumber(out object? result, out string error)
                {
                    result = null;
                    error = string.Empty;
                    int start = _pos;

                    if (_src[_pos] == '-')
                    {
                        _pos++;
                    }

                    if (_pos >= _src.Length || _src[_pos] < '0' || _src[_pos] > '9')
                    {
                        error = $"Invalid number at index {start}.";
                        return false;
                    }

                    while (_pos < _src.Length && _src[_pos] >= '0' && _src[_pos] <= '9')
                    {
                        _pos++;
                    }

                    bool isFloat = false;
                    if (_pos < _src.Length && _src[_pos] == '.')
                    {
                        isFloat = true;
                        _pos++;
                        if (_pos >= _src.Length || _src[_pos] < '0' || _src[_pos] > '9')
                        {
                            error = $"Invalid fractional number at index {start}.";
                            return false;
                        }

                        while (_pos < _src.Length && _src[_pos] >= '0' && _src[_pos] <= '9')
                        {
                            _pos++;
                        }
                    }

                    if (_pos < _src.Length && (_src[_pos] == 'e' || _src[_pos] == 'E'))
                    {
                        isFloat = true;
                        _pos++;
                        if (_pos < _src.Length && (_src[_pos] == '+' || _src[_pos] == '-'))
                        {
                            _pos++;
                        }

                        if (_pos >= _src.Length || _src[_pos] < '0' || _src[_pos] > '9')
                        {
                            error = $"Invalid exponent in number at index {start}.";
                            return false;
                        }

                        while (_pos < _src.Length && _src[_pos] >= '0' && _src[_pos] <= '9')
                        {
                            _pos++;
                        }
                    }

                    string token = _src.Substring(start, _pos - start);
                    if (!isFloat && long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out long longVal))
                    {
                        result = longVal;
                        return true;
                    }

                    if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double doubleVal))
                    {
                        result = doubleVal;
                        return true;
                    }

                    error = $"Malformed number '{token}' at index {start}.";
                    return false;
                }

                private bool MatchLiteral(string literal)
                {
                    if (_pos + literal.Length > _src.Length)
                    {
                        return false;
                    }

                    for (int i = 0; i < literal.Length; i++)
                    {
                        if (_src[_pos + i] != literal[i])
                        {
                            return false;
                        }
                    }

                    int next = _pos + literal.Length;
                    if (next < _src.Length && (char.IsLetterOrDigit(_src[next]) || _src[next] == '_'))
                    {
                        return false;
                    }

                    _pos = next;
                    return true;
                }

                private bool SkipWhitespaceAndComments(out string error)
                {
                    error = string.Empty;
                    while (_pos < _src.Length)
                    {
                        char c = _src[_pos];
                        if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                        {
                            _pos++;
                            continue;
                        }

                        if (c == '/' && _pos + 1 < _src.Length)
                        {
                            char next = _src[_pos + 1];
                            if (next == '/')
                            {
                                _pos += 2;
                                while (_pos < _src.Length && _src[_pos] != '\n' && _src[_pos] != '\r')
                                {
                                    _pos++;
                                }

                                continue;
                            }

                            if (next == '*')
                            {
                                _pos += 2;
                                bool closed = false;
                                while (_pos + 1 < _src.Length)
                                {
                                    if (_src[_pos] == '*' && _src[_pos + 1] == '/')
                                    {
                                        _pos += 2;
                                        closed = true;
                                        break;
                                    }

                                    _pos++;
                                }

                                if (!closed)
                                {
                                    error = "Unterminated /* block comment.";
                                    return false;
                                }

                                continue;
                            }
                        }

                        break;
                    }

                    return true;
                }
            }
        }
    }
}
