using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ValheimTTT.Config
{
    /// <summary>
    /// Pure-C# named profile manager storing combined gameplay rule snapshots and Live Balance Studio
    /// overrides under BepInEx/config/ValheimTTT/Profiles/&lt;name&gt;.json.
    /// </summary>
    public static class TttProfileManager
    {
        public const int MaxProfileNameLength = 32;

        public static string SanitizeProfileName(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(MaxProfileNameLength);
            string trimmed = raw!.Trim();
            for (int i = 0; i < trimmed.Length && sb.Length < MaxProfileNameLength; i++)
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

        public static string GetProfilesDirectory(string? configRoot = null)
        {
            return Path.Combine(TttBalanceConfig.ResolveConfigRoot(configRoot), "ValheimTTT", "Profiles");
        }

        public static List<string> ListProfiles(string? configRoot = null)
        {
            var result = new List<string>();
            string dir = GetProfilesDirectory(configRoot);
            if (!Directory.Exists(dir))
            {
                return result;
            }

            try
            {
                string[] files = Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < files.Length; i++)
                {
                    string baseName = Path.GetFileNameWithoutExtension(files[i]);
                    if (!string.IsNullOrWhiteSpace(baseName))
                    {
                        result.Add(baseName);
                    }
                }

                result.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                // Ignore directory enumeration failures.
            }

            return result;
        }

        public static bool SaveProfile(
            string rawName,
            IDictionary<string, string>? ruleValues,
            TttBalanceData balance,
            out string feedback,
            string? configRoot = null)
        {
            string name = SanitizeProfileName(rawName);
            if (string.IsNullOrEmpty(name))
            {
                feedback = "Invalid profile name. Use 1-32 characters from [a-zA-Z0-9_-].";
                return false;
            }

            string dir = GetProfilesDirectory(configRoot);
            string filePath = Path.Combine(dir, name + ".json");

            try
            {
                Directory.CreateDirectory(dir);
                string json = SerializeProfile(name, ruleValues, balance ?? new TttBalanceData());
                File.WriteAllText(filePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                feedback = $"Saved profile '{name}'.";
                return true;
            }
            catch (Exception ex)
            {
                feedback = $"Failed to save profile '{name}': {ex.Message}";
                return false;
            }
        }

        public static bool TryLoadProfile(
            string rawName,
            out Dictionary<string, string> ruleValues,
            out TttBalanceData balance,
            out string feedback,
            string? configRoot = null)
        {
            ruleValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            balance = new TttBalanceData();

            string name = SanitizeProfileName(rawName);
            if (string.IsNullOrEmpty(name))
            {
                feedback = "Invalid profile name. Use 1-32 characters from [a-zA-Z0-9_-].";
                return false;
            }

            string filePath = Path.Combine(GetProfilesDirectory(configRoot), name + ".json");
            if (!File.Exists(filePath))
            {
                feedback = $"Profile '{name}' does not exist.";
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
                feedback = $"Failed to read profile '{name}': {ex.Message}";
                return false;
            }

            if (!TttBalanceConfig.MiniJson.TryParse(json, out object? parsed, out string parseError))
            {
                feedback = $"Invalid JSON in profile '{name}': {parseError}";
                return false;
            }

            if (parsed is not Dictionary<string, object?> root)
            {
                feedback = $"Profile '{name}' root must be a JSON object.";
                return false;
            }

            if (root.TryGetValue("Rules", out object? rulesObj) && rulesObj is Dictionary<string, object?> rulesDict)
            {
                foreach (KeyValuePair<string, object?> kv in rulesDict)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key) || kv.Key.StartsWith("_comment", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string strVal = ConvertJsonValueToString(kv.Value);
                    ruleValues[kv.Key.Trim()] = strVal;
                }
            }

            if (root.TryGetValue("Balance", out object? balanceObj) && balanceObj is Dictionary<string, object?> balanceDict)
            {
                balance = TttBalanceConfig.Sanitize(TttBalanceConfig.PopulateBalanceDataFromJsonObject(balanceDict));
            }
            else
            {
                balance = TttBalanceConfig.Sanitize(new TttBalanceData());
            }

            feedback = $"Loaded profile '{name}' ({ruleValues.Count} rules, {balance.Weapons.Count} weapon overrides).";
            return true;
        }

        public static bool DeleteProfile(string rawName, out string feedback, string? configRoot = null)
        {
            string name = SanitizeProfileName(rawName);
            if (string.IsNullOrEmpty(name))
            {
                feedback = "Invalid profile name. Use 1-32 characters from [a-zA-Z0-9_-].";
                return false;
            }

            string filePath = Path.Combine(GetProfilesDirectory(configRoot), name + ".json");
            if (!File.Exists(filePath))
            {
                feedback = $"Profile '{name}' does not exist.";
                return false;
            }

            try
            {
                File.Delete(filePath);
                feedback = $"Deleted profile '{name}'.";
                return true;
            }
            catch (Exception ex)
            {
                feedback = $"Failed to delete profile '{name}': {ex.Message}";
                return false;
            }
        }

        private static string SerializeProfile(
            string name,
            IDictionary<string, string>? ruleValues,
            TttBalanceData balance)
        {
            var sb = new StringBuilder(4096);
            sb.Append("{\n");
            sb.Append("  \"SchemaVersion\": 1,\n");
            sb.Append("  \"Name\": ");
            TttBalanceConfig.MiniJson.WriteEscapedString(sb, name);
            sb.Append(",\n");
            sb.Append("  \"SavedUtc\": ");
            TttBalanceConfig.MiniJson.WriteEscapedString(sb, DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            sb.Append(",\n");

            sb.Append("  \"Rules\": {");
            if (ruleValues != null && ruleValues.Count > 0)
            {
                var sortedKeys = new List<string>();
                foreach (string key in ruleValues.Keys)
                {
                    if (!string.IsNullOrWhiteSpace(key))
                    {
                        sortedKeys.Add(key);
                    }
                }

                sortedKeys.Sort(StringComparer.OrdinalIgnoreCase);
                if (sortedKeys.Count > 0)
                {
                    sb.Append('\n');
                    for (int i = 0; i < sortedKeys.Count; i++)
                    {
                        string k = sortedKeys[i];
                        string v = ruleValues[k] ?? string.Empty;
                        sb.Append("    ");
                        TttBalanceConfig.MiniJson.WriteEscapedString(sb, k);
                        sb.Append(": ");
                        TttBalanceConfig.MiniJson.WriteEscapedString(sb, v);
                        if (i < sortedKeys.Count - 1)
                        {
                            sb.Append(',');
                        }

                        sb.Append('\n');
                    }

                    sb.Append("  ");
                }
            }

            sb.Append("},\n");
            sb.Append("  \"Balance\": ");
            TttBalanceConfig.WriteBalanceObject(sb, balance, indentLevel: 1, includeComments: false);
            sb.Append("\n}\n");
            return sb.ToString();
        }

        private static string ConvertJsonValueToString(object? raw)
        {
            return raw switch
            {
                null => string.Empty,
                string s => s,
                bool b => b ? "true" : "false",
                long l => l.ToString(CultureInfo.InvariantCulture),
                double d => double.IsNaN(d) || double.IsInfinity(d) ? "0" : d.ToString("0.######", CultureInfo.InvariantCulture),
                _ => raw.ToString() ?? string.Empty
            };
        }
    }
}
