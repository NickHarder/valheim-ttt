using System;
using System.Collections.Generic;

namespace ValheimTTT.Core
{
    public sealed class TttPresetProfile
    {
        public TttPresetId Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;

        public float PrepSeconds { get; set; } = 30f;
        public float RoundSeconds { get; set; } = 300f;
        public float PostSeconds { get; set; } = 15f;
        public bool HasteEnabled { get; set; } = true;
        public float HasteStartingSeconds { get; set; } = 150f;
        public float HasteSecondsPerKill { get; set; } = 30f;
        public float HasteMaxSeconds { get; set; } = 300f;
        public bool PostRoundPvpEnabled { get; set; }

        public float TraitorRatio { get; set; } = 0.25f;
        public float DetectiveRatio { get; set; } = 0.13f;
        public int MinPlayersForDetective { get; set; } = 6;
        public bool EnableExtraRoles { get; set; }
        public int MinPlayersForExtraRole { get; set; } = 7;
        public float ExtraRoleChance { get; set; } = 1.0f;
        public bool EnableRoleJester { get; set; } = true;
        public bool EnableRoleGlitch { get; set; } = true;
        public bool EnableRolePhantom { get; set; } = true;
        public bool EnableRoleSwapper { get; set; } = true;
        public bool EnableRoleDeputy { get; set; } = true;
        public bool EnableRoleMedium { get; set; } = true;
        public bool EnableRoleJackal { get; set; }
        public bool EnableSabotageEvents { get; set; } = true;
        public bool EnableMeadHallFeast { get; set; } = true;

        public CorpseConfirmMode CorpseConfirmMode { get; set; } = ValheimTTT.Core.CorpseConfirmMode.Anyone;
        public bool DetectiveHaloEnabled { get; set; } = true;
        public bool DetectiveFreeArmor { get; set; }

        public int TraitorStartingCredits { get; set; } = 2;
        public int DetectiveStartingCredits { get; set; } = 1;

        public bool KarmaDamageScalingEnabled { get; set; } = true;
        public bool KarmaAutoKickEnabled { get; set; }

        public float WeaponDamageMultiplier { get; set; } = 1.0f;
        public float HeadshotMultiplier { get; set; } = 2.0f;
        public float BodyArmorValue { get; set; } = 20f;

        public bool PrepAllTalkEnabled { get; set; }
        public bool TraitorRadioEnabled { get; set; } = true;

        public TttGameMode DefaultGameMode { get; set; } = TttGameMode.ClassicTtt;
        public int ChaosRoundInterval { get; set; }
    }

    public static class TttPresetCatalog
    {
        private static readonly TttPresetProfile ClassicProfile = new TttPresetProfile
        {
            Id = TttPresetId.Classic,
            Name = "Classic",
            Description = "Balanced Garry's Mod TTT defaults: Haste enabled, 1.0x damage, 2.0x headshots, Karma scaling active.",
            PrepSeconds = 30f,
            RoundSeconds = 300f,
            PostSeconds = 15f,
            HasteEnabled = true,
            HasteStartingSeconds = 150f,
            HasteSecondsPerKill = 30f,
            HasteMaxSeconds = 300f,
            PostRoundPvpEnabled = false,
            TraitorRatio = 0.25f,
            DetectiveRatio = 0.13f,
            MinPlayersForDetective = 6,
            EnableExtraRoles = false,
            MinPlayersForExtraRole = 7,
            ExtraRoleChance = 1.0f,
            EnableRoleJester = true,
            EnableRoleGlitch = true,
            EnableRolePhantom = true,
            EnableRoleSwapper = true,
            EnableRoleDeputy = true,
            EnableRoleMedium = true,
            EnableRoleJackal = false,
            EnableSabotageEvents = true,
            EnableMeadHallFeast = true,
            CorpseConfirmMode = CorpseConfirmMode.Anyone,
            DetectiveHaloEnabled = true,
            DetectiveFreeArmor = false,
            TraitorStartingCredits = 2,
            DetectiveStartingCredits = 1,
            KarmaDamageScalingEnabled = true,
            KarmaAutoKickEnabled = false,
            WeaponDamageMultiplier = 1.0f,
            HeadshotMultiplier = 2.0f,
            BodyArmorValue = 20f,
            PrepAllTalkEnabled = false,
            TraitorRadioEnabled = true,
            DefaultGameMode = TttGameMode.ClassicTtt,
            ChaosRoundInterval = 0
        };

        private static readonly TttPresetProfile CasualPartyProfile = new TttPresetProfile
        {
            Id = TttPresetId.CasualParty,
            Name = "CasualParty",
            Description = "Relaxed friend-group settings: extra roles at 5+, free Detective armor, post-round PvP, prep all-talk, no Karma penalty.",
            PrepSeconds = 25f,
            RoundSeconds = 300f,
            PostSeconds = 15f,
            HasteEnabled = true,
            HasteStartingSeconds = 180f,
            HasteSecondsPerKill = 30f,
            HasteMaxSeconds = 300f,
            PostRoundPvpEnabled = true,
            TraitorRatio = 0.25f,
            DetectiveRatio = 0.15f,
            MinPlayersForDetective = 5,
            EnableExtraRoles = true,
            MinPlayersForExtraRole = 5,
            ExtraRoleChance = 0.75f,
            EnableRoleJester = true,
            EnableRoleGlitch = true,
            EnableRolePhantom = true,
            EnableRoleSwapper = true,
            EnableRoleDeputy = true,
            EnableRoleMedium = true,
            EnableRoleJackal = false,
            EnableSabotageEvents = true,
            EnableMeadHallFeast = true,
            CorpseConfirmMode = CorpseConfirmMode.Anyone,
            DetectiveHaloEnabled = true,
            DetectiveFreeArmor = true,
            TraitorStartingCredits = 2,
            DetectiveStartingCredits = 2,
            KarmaDamageScalingEnabled = false,
            KarmaAutoKickEnabled = false,
            WeaponDamageMultiplier = 1.0f,
            HeadshotMultiplier = 2.0f,
            BodyArmorValue = 20f,
            PrepAllTalkEnabled = true,
            TraitorRadioEnabled = true,
            DefaultGameMode = TttGameMode.ClassicTtt,
            ChaosRoundInterval = 0
        };

        private static readonly TttPresetProfile CompetitiveHardcoreProfile = new TttPresetProfile
        {
            Id = TttPresetId.CompetitiveHardcore,
            Name = "CompetitiveHardcore",
            Description = "Strict high-lethality TTT: Detective-only corpse confirm, tighter Haste timer, 1.15x dmg / 2.25x HS, Karma auto-kick.",
            PrepSeconds = 20f,
            RoundSeconds = 240f,
            PostSeconds = 12f,
            HasteEnabled = true,
            HasteStartingSeconds = 120f,
            HasteSecondsPerKill = 25f,
            HasteMaxSeconds = 240f,
            PostRoundPvpEnabled = false,
            TraitorRatio = 0.25f,
            DetectiveRatio = 0.13f,
            MinPlayersForDetective = 6,
            EnableExtraRoles = false,
            MinPlayersForExtraRole = 7,
            ExtraRoleChance = 0.0f,
            EnableRoleJester = true,
            EnableRoleGlitch = true,
            EnableRolePhantom = true,
            EnableRoleSwapper = true,
            EnableRoleDeputy = true,
            EnableRoleMedium = true,
            EnableRoleJackal = false,
            EnableSabotageEvents = false,
            EnableMeadHallFeast = false,
            CorpseConfirmMode = CorpseConfirmMode.DetectiveOnly,
            DetectiveHaloEnabled = true,
            DetectiveFreeArmor = false,
            TraitorStartingCredits = 2,
            DetectiveStartingCredits = 1,
            KarmaDamageScalingEnabled = true,
            KarmaAutoKickEnabled = true,
            WeaponDamageMultiplier = 1.15f,
            HeadshotMultiplier = 2.25f,
            BodyArmorValue = 20f,
            PrepAllTalkEnabled = false,
            TraitorRadioEnabled = true,
            DefaultGameMode = TttGameMode.ClassicTtt,
            ChaosRoundInterval = 0
        };

        private static readonly TttPresetProfile ChaosProfile = new TttPresetProfile
        {
            Id = TttPresetId.Chaos,
            Name = "Chaos",
            Description = "High-energy chaos: periodic mutators every 2 rounds, 30% Traitors, extra roles at 4+, extra credits, 1.25x damage.",
            PrepSeconds = 20f,
            RoundSeconds = 240f,
            PostSeconds = 12f,
            HasteEnabled = true,
            HasteStartingSeconds = 150f,
            HasteSecondsPerKill = 30f,
            HasteMaxSeconds = 270f,
            PostRoundPvpEnabled = true,
            TraitorRatio = 0.30f,
            DetectiveRatio = 0.15f,
            MinPlayersForDetective = 5,
            EnableExtraRoles = true,
            MinPlayersForExtraRole = 4,
            ExtraRoleChance = 1.0f,
            EnableRoleJester = true,
            EnableRoleGlitch = true,
            EnableRolePhantom = true,
            EnableRoleSwapper = true,
            EnableRoleDeputy = true,
            EnableRoleMedium = true,
            EnableRoleJackal = true,
            EnableSabotageEvents = true,
            EnableMeadHallFeast = true,
            CorpseConfirmMode = CorpseConfirmMode.Anyone,
            DetectiveHaloEnabled = true,
            DetectiveFreeArmor = true,
            TraitorStartingCredits = 3,
            DetectiveStartingCredits = 2,
            KarmaDamageScalingEnabled = false,
            KarmaAutoKickEnabled = false,
            WeaponDamageMultiplier = 1.25f,
            HeadshotMultiplier = 2.0f,
            BodyArmorValue = 20f,
            PrepAllTalkEnabled = true,
            TraitorRadioEnabled = true,
            DefaultGameMode = TttGameMode.ClassicTtt,
            ChaosRoundInterval = 2
        };

        private static readonly TttPresetProfile[] ConcretePresets =
        {
            ClassicProfile,
            CasualPartyProfile,
            CompetitiveHardcoreProfile,
            ChaosProfile
        };

        public static IReadOnlyList<TttPresetProfile> GetAll() => ConcretePresets;

        public static TttPresetProfile GetPreset(TttPresetId id)
        {
            return id switch
            {
                TttPresetId.Classic => ClassicProfile,
                TttPresetId.CasualParty => CasualPartyProfile,
                TttPresetId.CompetitiveHardcore => CompetitiveHardcoreProfile,
                TttPresetId.Chaos => ChaosProfile,
                _ => ClassicProfile
            };
        }

        public static bool TryParsePreset(string? raw, out TttPresetId presetId)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                presetId = TttPresetId.Classic;
                return false;
            }

            string normalized = raw!.Trim().Replace("_", string.Empty).Replace("-", string.Empty).Replace(" ", string.Empty);
            if (string.Equals(normalized, "classic", StringComparison.OrdinalIgnoreCase))
            {
                presetId = TttPresetId.Classic;
                return true;
            }

            if (string.Equals(normalized, "casualparty", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "casual", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "party", StringComparison.OrdinalIgnoreCase))
            {
                presetId = TttPresetId.CasualParty;
                return true;
            }

            if (string.Equals(normalized, "competitivehardcore", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "competitive", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "hardcore", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "comp", StringComparison.OrdinalIgnoreCase))
            {
                presetId = TttPresetId.CompetitiveHardcore;
                return true;
            }

            if (string.Equals(normalized, "chaos", StringComparison.OrdinalIgnoreCase))
            {
                presetId = TttPresetId.Chaos;
                return true;
            }

            if (string.Equals(normalized, "custom", StringComparison.OrdinalIgnoreCase))
            {
                presetId = TttPresetId.Custom;
                return true;
            }

            presetId = TttPresetId.Classic;
            return false;
        }

        public static string DetectPresetLabel(
            float prepSeconds,
            float roundSeconds,
            bool hasteEnabled,
            bool postRoundPvpEnabled,
            bool extraRolesEnabled,
            CorpseConfirmMode corpseConfirmMode,
            bool prepAllTalkEnabled,
            float weaponDamageMultiplier,
            float headshotMultiplier,
            TttGameMode defaultGameMode,
            int chaosRoundInterval = 0,
            bool? enableRoleJester = null,
            bool? enableRoleGlitch = null,
            bool? enableRolePhantom = null,
            bool? enableRoleSwapper = null,
            bool? enableRoleDeputy = null,
            bool? enableRoleMedium = null,
            bool? enableRoleJackal = null,
            bool? enableSabotageEvents = null,
            bool? enableMeadHallFeast = null)
        {
            for (int i = 0; i < ConcretePresets.Length; i++)
            {
                TttPresetProfile p = ConcretePresets[i];
                if (NearlyEqual(prepSeconds, p.PrepSeconds) &&
                    NearlyEqual(roundSeconds, p.RoundSeconds) &&
                    hasteEnabled == p.HasteEnabled &&
                    postRoundPvpEnabled == p.PostRoundPvpEnabled &&
                    extraRolesEnabled == p.EnableExtraRoles &&
                    corpseConfirmMode == p.CorpseConfirmMode &&
                    prepAllTalkEnabled == p.PrepAllTalkEnabled &&
                    NearlyEqual(weaponDamageMultiplier, p.WeaponDamageMultiplier) &&
                    NearlyEqual(headshotMultiplier, p.HeadshotMultiplier) &&
                    defaultGameMode == p.DefaultGameMode &&
                    chaosRoundInterval == p.ChaosRoundInterval &&
                    (!enableRoleJester.HasValue || enableRoleJester.Value == p.EnableRoleJester) &&
                    (!enableRoleGlitch.HasValue || enableRoleGlitch.Value == p.EnableRoleGlitch) &&
                    (!enableRolePhantom.HasValue || enableRolePhantom.Value == p.EnableRolePhantom) &&
                    (!enableRoleSwapper.HasValue || enableRoleSwapper.Value == p.EnableRoleSwapper) &&
                    (!enableRoleDeputy.HasValue || enableRoleDeputy.Value == p.EnableRoleDeputy) &&
                    (!enableRoleMedium.HasValue || enableRoleMedium.Value == p.EnableRoleMedium) &&
                    (!enableRoleJackal.HasValue || enableRoleJackal.Value == p.EnableRoleJackal) &&
                    (!enableSabotageEvents.HasValue || enableSabotageEvents.Value == p.EnableSabotageEvents) &&
                    (!enableMeadHallFeast.HasValue || enableMeadHallFeast.Value == p.EnableMeadHallFeast))
                {
                    return p.Name;
                }
            }

            return "Custom";
        }

        public static string DetectPresetLabel(TttConfigSnapshotPacket? snapshot, int chaosRoundInterval = 0)
        {
            if (snapshot == null)
            {
                return "Classic";
            }

            return DetectPresetLabel(
                snapshot.PrepSeconds,
                snapshot.RoundSeconds,
                snapshot.HasteEnabled,
                snapshot.PostRoundPvpEnabled,
                snapshot.ExtraRolesEnabled,
                snapshot.CorpseConfirmMode,
                snapshot.PrepAllTalkEnabled,
                snapshot.WeaponDamageMultiplier,
                snapshot.HeadshotMultiplier,
                snapshot.DefaultGameMode,
                chaosRoundInterval,
                snapshot.EnableRoleJester,
                snapshot.EnableRoleGlitch,
                snapshot.EnableRolePhantom,
                snapshot.EnableRoleSwapper,
                snapshot.EnableRoleDeputy,
                snapshot.EnableRoleMedium,
                snapshot.EnableRoleJackal,
                snapshot.EnableSabotageEvents,
                snapshot.EnableMeadHallFeast);
        }

        private static bool NearlyEqual(float a, float b) => Math.Abs(a - b) <= 0.01f;
    }
}
