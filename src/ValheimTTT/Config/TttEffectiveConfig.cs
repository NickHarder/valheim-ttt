using System;
using System.Collections.Generic;
using ValheimTTT.Core;

namespace ValheimTTT.Config
{
    /// <summary>
    /// Authoritative client & runtime view of the active TTT configuration.
    /// Clients receive server-authoritative snapshots via TTT_ConfigSync;
    /// listen-hosts and headless tests fall back to local TttConfig.
    /// </summary>
    public static class TttEffectiveConfig
    {
        private static readonly object SyncLock = new object();
        private static TttConfigSnapshotPacket _current = CreateDefaultSnapshot();
        private static Dictionary<string, ShopItemOverrideEntry> _shopOverridesById =
            new Dictionary<string, ShopItemOverrideEntry>(StringComparer.OrdinalIgnoreCase);

        public static TttConfigSnapshotPacket Current
        {
            get
            {
                lock (SyncLock)
                {
                    return _current;
                }
            }
        }

        public static bool HasServerSnapshot { get; private set; }

        public static bool EnableRoleJester => Current.EnableRoleJester;
        public static bool EnableRoleGlitch => Current.EnableRoleGlitch;
        public static bool EnableRolePhantom => Current.EnableRolePhantom;
        public static bool EnableRoleSwapper => Current.EnableRoleSwapper;
        public static bool EnableRoleDeputy => Current.EnableRoleDeputy;
        public static bool EnableRoleMedium => Current.EnableRoleMedium;
        public static bool EnableRoleJackal => Current.EnableRoleJackal;
        public static bool EnableSabotageEvents => Current.EnableSabotageEvents;
        public static float EclipseDurationSeconds => Current.EclipseDurationSeconds;
        public static float EclipseCooldownSeconds => Current.EclipseCooldownSeconds;
        public static bool EnableMeadHallFeast => Current.EnableMeadHallFeast;
        public static bool RoundPaused => Current.RoundPaused;
        public static float TraitorRatio => Current.TraitorRatio;
        public static int TraitorStartingCredits => Current.TraitorStartingCredits;
        public static int DetectiveStartingCredits => Current.DetectiveStartingCredits;
        public static float HealingStationTickHp => Current.HealingStationTickHp;
        public static float NameplateMaxDistance => Current.NameplateMaxDistance;
        public static float NameplateMinAimDot => Current.NameplateMinAimDot;
        public static bool BotCombatInClassic => Current.BotCombatInClassic;
        public static bool SpectatorsSeeAllRoles => Current.SpectatorsSeeAllRoles;
        public static string ServerProfileNamesCsv => Current.ServerProfileNamesCsv;

        public static event Action<TttConfigSnapshotPacket>? OnEffectiveConfigChanged;

        public static void ApplyServerSnapshot(TttConfigSnapshotPacket snapshot)
        {
            if (snapshot == null)
            {
                return;
            }

            TttConfigSnapshotPacket normalized = CloneSnapshot(snapshot);
            Dictionary<string, ShopItemOverrideEntry> lookup = BuildOverrideLookup(normalized.ShopOverrides);

            lock (SyncLock)
            {
                _current = normalized;
                _shopOverridesById = lookup;
                HasServerSnapshot = true;
            }

            OnEffectiveConfigChanged?.Invoke(normalized);
        }

        public static TttConfigSnapshotPacket BuildSnapshotFromLocalConfig(uint revision = 0)
        {
            if (TttConfig.Instance == null)
            {
                return CreateDefaultSnapshot();
            }

            TttConfigSnapshotPacket snapshot = TttConfig.Instance.BuildSnapshot(revision);
            snapshot.BotCombatInClassic = TttConfig.Instance.BotCombatInClassic.Value;
            snapshot.SpectatorsSeeAllRoles = TttConfig.Instance.SpectatorsSeeAllRoles.Value;
            List<string> profiles = TttProfileManager.ListProfiles();
            snapshot.ServerProfileNamesCsv = profiles.Count > 0 ? string.Join(",", profiles) : string.Empty;
            return snapshot;
        }

        public static void RefreshFromLocalConfig()
        {
            TttConfigSnapshotPacket next;
            lock (SyncLock)
            {
                uint nextRev = _current.Revision + 1;
                next = BuildSnapshotFromLocalConfig(nextRev);
                _current = next;
                _shopOverridesById = BuildOverrideLookup(next.ShopOverrides);
                HasServerSnapshot = false;
            }

            OnEffectiveConfigChanged?.Invoke(next);
        }

        public static void Reset()
        {
            TttConfigSnapshotPacket def = CreateDefaultSnapshot();
            lock (SyncLock)
            {
                _current = def;
                _shopOverridesById = new Dictionary<string, ShopItemOverrideEntry>(StringComparer.OrdinalIgnoreCase);
                HasServerSnapshot = false;
            }
        }

        public static bool TryGetShopOverride(string? itemId, out ShopItemOverrideEntry entry)
        {
            if (string.IsNullOrWhiteSpace(itemId))
            {
                entry = null!;
                return false;
            }

            lock (SyncLock)
            {
                return _shopOverridesById.TryGetValue(itemId!.Trim(), out entry!);
            }
        }

        private static TttConfigSnapshotPacket CreateDefaultSnapshot()
        {
            return new TttConfigSnapshotPacket
            {
                RoundPaused = false,
                TraitorRatio = 0.25f,
                TraitorStartingCredits = 2,
                DetectiveStartingCredits = 1,
                HealingStationTickHp = 10f,
                NameplateMaxDistance = TttConstants.NameplateMaxDistance,
                NameplateMinAimDot = TttConstants.NameplateMinAimDot
            };
        }

        private static TttConfigSnapshotPacket CloneSnapshot(TttConfigSnapshotPacket src)
        {
            var overrides = new List<ShopItemOverrideEntry>();
            if (src.ShopOverrides != null)
            {
                for (int i = 0; i < src.ShopOverrides.Count; i++)
                {
                    ShopItemOverrideEntry e = src.ShopOverrides[i];
                    if (e == null || string.IsNullOrWhiteSpace(e.ItemId))
                    {
                        continue;
                    }

                    overrides.Add(new ShopItemOverrideEntry
                    {
                        ItemId = e.ItemId.Trim(),
                        Enabled = e.Enabled,
                        CreditCost = e.CreditCost,
                        MaxPerRound = e.MaxPerRound
                    });
                }
            }

            return new TttConfigSnapshotPacket
            {
                Revision = src.Revision,
                ServerEnabled = src.ServerEnabled,
                PresetLabel = string.IsNullOrWhiteSpace(src.PresetLabel) ? "Classic" : src.PresetLabel,
                MinPlayers = src.MinPlayers,
                PrepSeconds = src.PrepSeconds,
                RoundSeconds = src.RoundSeconds,
                PostSeconds = src.PostSeconds,
                HasteEnabled = src.HasteEnabled,
                PostRoundPvpEnabled = src.PostRoundPvpEnabled,
                ProximityMaxMeters = src.ProximityMaxMeters,
                TraitorRadioEnabled = src.TraitorRadioEnabled,
                PrepAllTalkEnabled = src.PrepAllTalkEnabled,
                RadarIntervalSeconds = src.RadarIntervalSeconds,
                C4FuseMinSeconds = src.C4FuseMinSeconds,
                C4FuseMaxSeconds = src.C4FuseMaxSeconds,
                HealingStationPoolHp = src.HealingStationPoolHp,
                HealingStationTickHp = src.HealingStationTickHp,
                NameplateMaxDistance = src.NameplateMaxDistance,
                NameplateMinAimDot = src.NameplateMinAimDot,
                DetectiveHaloEnabled = src.DetectiveHaloEnabled,
                CorpseConfirmMode = src.CorpseConfirmMode,
                ExtraRolesEnabled = src.ExtraRolesEnabled,
                StartingKarma = src.StartingKarma,
                WeaponDamageMultiplier = src.WeaponDamageMultiplier,
                HeadshotMultiplier = src.HeadshotMultiplier,
                BodyArmorValue = src.BodyArmorValue,
                DefaultGameMode = src.DefaultGameMode,
                ShopOverrides = overrides,
                AllowedGameModesCsv = src.AllowedGameModesCsv ?? string.Empty,
                EnableModeVote = src.EnableModeVote,
                ActiveGameMode = src.ActiveGameMode,
                ActiveMutator = src.ActiveMutator,
                ActiveArenaName = string.IsNullOrWhiteSpace(src.ActiveArenaName) ? "FjordKeep" : src.ActiveArenaName.Trim(),
                BotCount = src.BotCount < 0 ? 0 : src.BotCount,
                EnableRoleJester = src.EnableRoleJester,
                EnableRoleGlitch = src.EnableRoleGlitch,
                EnableRolePhantom = src.EnableRolePhantom,
                EnableRoleSwapper = src.EnableRoleSwapper,
                EnableRoleDeputy = src.EnableRoleDeputy,
                EnableRoleMedium = src.EnableRoleMedium,
                EnableRoleJackal = src.EnableRoleJackal,
                EnableSabotageEvents = src.EnableSabotageEvents,
                EclipseDurationSeconds = src.EclipseDurationSeconds,
                EclipseCooldownSeconds = src.EclipseCooldownSeconds,
                EnableMeadHallFeast = src.EnableMeadHallFeast,
                RoundPaused = src.RoundPaused,
                TraitorRatio = src.TraitorRatio,
                TraitorStartingCredits = src.TraitorStartingCredits,
                DetectiveStartingCredits = src.DetectiveStartingCredits,
                BotCombatInClassic = src.BotCombatInClassic,
                SpectatorsSeeAllRoles = src.SpectatorsSeeAllRoles,
                ServerProfileNamesCsv = src.ServerProfileNamesCsv ?? string.Empty
            };
        }

        private static Dictionary<string, ShopItemOverrideEntry> BuildOverrideLookup(List<ShopItemOverrideEntry>? list)
        {
            var map = new Dictionary<string, ShopItemOverrideEntry>(StringComparer.OrdinalIgnoreCase);
            if (list == null)
            {
                return map;
            }

            for (int i = 0; i < list.Count; i++)
            {
                ShopItemOverrideEntry entry = list[i];
                if (entry != null && !string.IsNullOrWhiteSpace(entry.ItemId))
                {
                    map[entry.ItemId.Trim()] = entry;
                }
            }

            return map;
        }
    }
}
