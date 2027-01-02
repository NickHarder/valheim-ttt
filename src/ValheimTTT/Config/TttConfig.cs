using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using ValheimTTT.Core;

namespace ValheimTTT.Config
{
    public sealed class TttConfig
    {
        public static TttConfig Instance { get; private set; } = null!;

        private readonly ConfigFile _configFile;
        private readonly Dictionary<string, ConfigEntryBase> _entriesByKey =
            new Dictionary<string, ConfigEntryBase>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _orderedKeys = new List<string>();

        public ConfigFile ConfigFile => _configFile;

        // General
        public ConfigEntry<bool> Enabled { get; }
        public ConfigEntry<bool> DebugLogSecrets { get; }
        public ConfigEntry<string> Preset { get; }
        public ConfigEntry<string> WorldActivationMode { get; }
        public ConfigEntry<bool> BlockWorldSavesInTtt { get; }

        // Rounds
        public ConfigEntry<int> MinPlayers { get; }
        public ConfigEntry<float> PrepSeconds { get; }
        public ConfigEntry<float> RoundSeconds { get; }
        public ConfigEntry<float> PostSeconds { get; }
        public ConfigEntry<bool> HasteEnabled { get; }
        public ConfigEntry<float> HasteStartingSeconds { get; }
        public ConfigEntry<float> HasteSecondsPerKill { get; }
        public ConfigEntry<float> HasteMaxSeconds { get; }
        public ConfigEntry<bool> PostRoundPvpEnabled { get; }
        public ConfigEntry<bool> EnableWaitWarmupDuels { get; }
        public ConfigEntry<string> DefaultGameMode { get; }
        public ConfigEntry<string> AllowedGameModes { get; }
        public ConfigEntry<int> ChaosRoundInterval { get; }
        public ConfigEntry<string> AllowedMutators { get; }
        public ConfigEntry<bool> EnableModeVote { get; }

        // Roles
        public ConfigEntry<float> TraitorRatio { get; }
        public ConfigEntry<float> DetectiveRatio { get; }
        public ConfigEntry<int> MinPlayersForDetective { get; }
        public ConfigEntry<int> MinDetectiveKarma { get; }
        public ConfigEntry<bool> SpectatorsSeeAllRoles { get; }
        public ConfigEntry<bool> EnableExtraRoles { get; }
        public ConfigEntry<int> MinPlayersForExtraRole { get; }
        public ConfigEntry<float> ExtraRoleChance { get; }
        public ConfigEntry<bool> EnableRoleJester { get; }
        public ConfigEntry<bool> EnableRoleGlitch { get; }
        public ConfigEntry<bool> EnableRolePhantom { get; }
        public ConfigEntry<bool> EnableRoleSwapper { get; }
        public ConfigEntry<bool> EnableRoleDeputy { get; }
        public ConfigEntry<bool> EnableRoleMedium { get; }
        public ConfigEntry<bool> EnableRoleJackal { get; }

        // Combat
        public ConfigEntry<float> WeaponDamageMultiplier { get; }
        public ConfigEntry<float> HeadshotMultiplier { get; }
        public ConfigEntry<float> BodyArmorValue { get; }
        public ConfigEntry<float> C4FuseMinSeconds { get; }
        public ConfigEntry<float> C4FuseMaxSeconds { get; }
        public ConfigEntry<float> RadarIntervalSeconds { get; }
        public ConfigEntry<float> HealingStationPoolHp { get; }
        public ConfigEntry<float> HealingStationTickHp { get; }
        public ConfigEntry<string> ShopOverridesCsv { get; }
        public ConfigEntry<bool> EnableSabotageEvents { get; }
        public ConfigEntry<float> EclipseDurationSeconds { get; }
        public ConfigEntry<float> EclipseCooldownSeconds { get; }
        public ConfigEntry<bool> EnableMeadHallFeast { get; }

        // Detective
        public ConfigEntry<string> CorpseConfirmMode { get; }
        public ConfigEntry<bool> DetectiveHaloEnabled { get; }
        public ConfigEntry<bool> DetectiveFreeArmor { get; }
        public ConfigEntry<float> DnaBaseSeconds { get; }
        public ConfigEntry<float> DnaDecayPerMeter { get; }
        public ConfigEntry<float> DnaMinFloorSeconds { get; }

        // Credits
        public ConfigEntry<int> TraitorStartingCredits { get; }
        public ConfigEntry<int> DetectiveStartingCredits { get; }
        public ConfigEntry<int> TraitorMilestoneCredits { get; }
        public ConfigEntry<int> TraitorKillDetectiveCredits { get; }
        public ConfigEntry<int> DetectiveConfirmTraitorCredits { get; }

        // Karma
        public ConfigEntry<int> StartingKarma { get; }
        public ConfigEntry<int> MinKarma { get; }
        public ConfigEntry<bool> PersistKarmaJson { get; }
        public ConfigEntry<bool> KarmaAutoKickEnabled { get; }
        public ConfigEntry<int> KarmaKickThreshold { get; }
        public ConfigEntry<bool> KarmaDamageScalingEnabled { get; }
        public ConfigEntry<float> KarmaMinDamageMultiplier { get; }
        public ConfigEntry<int> KarmaTeamKillPenalty { get; }
        public ConfigEntry<int> KarmaEnemyKillReward { get; }
        public ConfigEntry<int> KarmaCleanRoundBonus { get; }

        // Voice
        public ConfigEntry<int> VoiceUdpPort { get; }
        public ConfigEntry<float> ProximityMaxMeters { get; }
        public ConfigEntry<string> ProximityPushToTalkKey { get; }
        public ConfigEntry<string> TraitorRadioPushToTalkKey { get; }
        public ConfigEntry<bool> UseVoiceActivityDetection { get; }
        public ConfigEntry<float> VadThreshold { get; }
        public ConfigEntry<string> VoicePublicHost { get; }
        public ConfigEntry<int> VoicePublicPort { get; }
        public ConfigEntry<bool> TraitorRadioEnabled { get; }
        public ConfigEntry<bool> PrepAllTalkEnabled { get; }

        // Arena
        public ConfigEntry<string> ActiveArenaName { get; }
        public ConfigEntry<string> ArenaPlacementMode { get; }
        public ConfigEntry<float> OpenWorldBoundaryRadius { get; }
        public ConfigEntry<float> ArenaCenterX { get; }
        public ConfigEntry<float> ArenaCenterZ { get; }
        public ConfigEntry<float> ArenaElevationY { get; }
        public ConfigEntry<string> ArenaRotation { get; }
        public ConfigEntry<int> RoundsPerArena { get; }
        public ConfigEntry<bool> EnableMapVote { get; }

        // Bots
        public ConfigEntry<bool> BotCombatInClassic { get; }
        public ConfigEntry<float> BotMoveSpeed { get; }

        // UI
        public ConfigEntry<float> NameplateMaxDistance { get; }
        public ConfigEntry<float> NameplateMinAimDot { get; }
        public ConfigEntry<float> UiScale { get; private set; } = null!;

        // Controls
        public ConfigEntry<string> BuyMenuKey { get; }
        public ConfigEntry<string> DisguiserKey { get; }
        public ConfigEntry<string> InventoryKey { get; }
        public ConfigEntry<string> CorpseDragKey { get; }
        public ConfigEntry<string> CorpseBagKey { get; }
        public ConfigEntry<string> HostMenuKey { get; }
        public ConfigEntry<string> HelpKey { get; }
        public ConfigEntry<string> CalloutWheelKey { get; }

        // Cached KeyCodes (parsed once and updated on SettingChanged)
        public UnityEngine.KeyCode BuyMenuKeyCode { get; private set; }
        public UnityEngine.KeyCode DisguiserKeyCode { get; private set; }
        public UnityEngine.KeyCode InventoryKeyCode { get; private set; }
        public UnityEngine.KeyCode ProximityPttKeyCode { get; private set; }
        public UnityEngine.KeyCode TraitorRadioPttKeyCode { get; private set; }
        public UnityEngine.KeyCode CorpseDragKeyCode { get; private set; }
        public UnityEngine.KeyCode CorpseBagKeyCode { get; private set; }
        public UnityEngine.KeyCode HostMenuKeyCode { get; private set; }
        public UnityEngine.KeyCode HelpKeyCode { get; private set; }
        public UnityEngine.KeyCode CalloutWheelKeyCode { get; private set; }

        // Cached KeyCode labels (updated whenever keys are parsed/changed to avoid per-frame OnGUI allocations)
        public string BuyMenuKeyLabel { get; private set; } = "M";
        public string DisguiserKeyLabel { get; private set; } = "B";
        public string InventoryKeyLabel { get; private set; } = "I";
        public string ProximityPttKeyLabel { get; private set; } = "V";
        public string TraitorRadioPttKeyLabel { get; private set; } = "Y";
        public string CorpseDragKeyLabel { get; private set; } = "H";
        public string CorpseBagKeyLabel { get; private set; } = "J";
        public string HostMenuKeyLabel { get; private set; } = "F6";
        public string HelpKeyLabel { get; private set; } = "F1";
        public string CalloutWheelKeyLabel { get; private set; } = "Z";

        // Parsed enum accessors
        public Core.WorldActivationMode ParsedWorldActivationMode =>
            Enum.TryParse(WorldActivationMode.Value, ignoreCase: true, out Core.WorldActivationMode parsed)
                ? parsed
                : Core.WorldActivationMode.TttWorldsOnly;

        public TttGameMode ParsedDefaultGameMode =>
            Enum.TryParse(DefaultGameMode.Value, ignoreCase: true, out TttGameMode parsed)
                ? parsed
                : TttGameMode.ClassicTtt;

        public Core.CorpseConfirmMode ParsedCorpseConfirmMode =>
            Enum.TryParse(CorpseConfirmMode.Value, ignoreCase: true, out Core.CorpseConfirmMode parsed)
                ? parsed
                : Core.CorpseConfirmMode.Anyone;

        private TttConfig(ConfigFile config)
        {
            _configFile = config ?? throw new ArgumentNullException(nameof(config));

            // [General]
            Enabled = Register(config.Bind("General", "Enabled", true, "Master toggle for ValheimTTT mode."));
            DebugLogSecrets = Register(config.Bind("General", "DebugLogSecrets", false, "Must remain false on live play-blind hosts; enables verbose role/trap logs for automated tests."));
            Preset = Register(config.Bind("General", "Preset", "Classic", "Named ruleset preset (Classic, CasualParty, CompetitiveHardcore, Chaos, Custom)."));
            WorldActivationMode = Register(config.Bind("General", "WorldActivationMode", "TttWorldsOnly", "World activation guard: TttWorldsOnly (default), TttWorldNamesOnly, DedicatedOnly, or Always."));
            BlockWorldSavesInTtt = Register(config.Bind("General", "BlockWorldSavesInTtt", true, "Block overwriting world and character .fch saves while an active TTT session is running."));

            // [Rounds]
            MinPlayers = Register(config.Bind(
                "Rounds",
                "MinPlayers",
                4,
                new ConfigDescription(
                    "Minimum connected players to exit RoundPhase.Wait (set 2 for local dev).",
                    new AcceptableValueRange<int>(2, 32))));
            PrepSeconds = Register(config.Bind(
                "Rounds",
                "PrepSeconds",
                30f,
                new ConfigDescription(
                    "RoundPhase.Prep duration in seconds.",
                    new AcceptableValueRange<float>(3f, 120f))));
            RoundSeconds = Register(config.Bind(
                "Rounds",
                "RoundSeconds",
                300f,
                new ConfigDescription(
                    "Base RoundPhase.Active duration in seconds.",
                    new AcceptableValueRange<float>(30f, 1200f))));
            PostSeconds = Register(config.Bind(
                "Rounds",
                "PostSeconds",
                15f,
                new ConfigDescription(
                    "RoundPhase.Post duration in seconds.",
                    new AcceptableValueRange<float>(5f, 60f))));
            HasteEnabled = Register(config.Bind("Rounds", "HasteEnabled", true, "Enable TTT Haste mode."));
            HasteStartingSeconds = Register(config.Bind(
                "Rounds",
                "HasteStartingSeconds",
                150f,
                new ConfigDescription(
                    "Initial visible Haste mode timer in seconds.",
                    new AcceptableValueRange<float>(30f, 600f))));
            HasteSecondsPerKill = Register(config.Bind(
                "Rounds",
                "HasteSecondsPerKill",
                30f,
                new ConfigDescription(
                    "Bonus seconds added to real timer on Innocent/Detective death.",
                    new AcceptableValueRange<float>(0f, 120f))));
            HasteMaxSeconds = Register(config.Bind(
                "Rounds",
                "HasteMaxSeconds",
                300f,
                new ConfigDescription(
                    "Maximum remaining seconds cap under Haste.",
                    new AcceptableValueRange<float>(60f, 1200f))));
            PostRoundPvpEnabled = Register(config.Bind("Rounds", "PostRoundPvpEnabled", false, "Allow harmless post-round PvP skirmishes during RoundPhase.Post without Karma penalties."));
            EnableWaitWarmupDuels = Register(config.Bind("Rounds", "EnableWaitWarmupDuels", false, "Enable optional free-for-all warmup duels while waiting for MinPlayers."));
            DefaultGameMode = Register(config.Bind("Rounds", "DefaultGameMode", "ClassicTtt", "Default game mode (ClassicTtt, Murder, Infection, Hunter, Duel, JackalHunt)."));
            AllowedGameModes = Register(config.Bind("Rounds", "AllowedGameModes", "ClassicTtt,Murder,Infection,Hunter,Duel,JackalHunt", "Comma-separated list of game modes permitted for voting or rotation."));
            ChaosRoundInterval = Register(config.Bind(
                "Rounds",
                "ChaosRoundInterval",
                0,
                new ConfigDescription(
                    "Trigger a random Chaos mutator every N rounds (0 disables automatic mutators).",
                    new AcceptableValueRange<int>(0, 10))));
            AllowedMutators = Register(config.Bind(
                "Rounds",
                "AllowedMutators",
                "GoldenCrossbowsOnly,LowGravityValkyrieLeap,NiflheimDenseMist,DoubleTraitorsParanoia,SpeedHaste,AshlandsCinderStorm,ForsakenEikthyrRush,DraugrValkyriePact",
                "Comma-separated list of mutators eligible for Chaos rounds."));
            EnableModeVote = Register(config.Bind("Rounds", "EnableModeVote", false, "Enable end-of-rotation game mode voting."));

            // [Roles]
            TraitorRatio = Register(config.Bind(
                "Roles",
                "TraitorRatio",
                0.25f,
                new ConfigDescription(
                    "Fraction of players assigned Traitor (max(1, floor(n * ratio))).",
                    new AcceptableValueRange<float>(0.10f, 0.60f))));
            DetectiveRatio = Register(config.Bind(
                "Roles",
                "DetectiveRatio",
                0.13f,
                new ConfigDescription(
                    "Fraction assigned Detective when n >= MinPlayersForDetective.",
                    new AcceptableValueRange<float>(0.0f, 0.40f))));
            MinPlayersForDetective = Register(config.Bind(
                "Roles",
                "MinPlayersForDetective",
                6,
                new ConfigDescription(
                    "Minimum players before Detectives spawn.",
                    new AcceptableValueRange<int>(2, 32))));
            MinDetectiveKarma = Register(config.Bind(
                "Roles",
                "MinDetectiveKarma",
                600,
                new ConfigDescription(
                    "Minimum Karma required to roll Detective.",
                    new AcceptableValueRange<int>(100, 1000))));
            SpectatorsSeeAllRoles = Register(config.Bind("Roles", "SpectatorsSeeAllRoles", false, "Allow dead spectators to see all living players' roles."));
            EnableExtraRoles = Register(config.Bind(
                "Roles",
                "EnableExtraRoles",
                false,
                "Enable optional community wild-card roles (Jester, Glitch, Phantom, Swapper, Deputy, Medium, Jackal) at MinPlayersForExtraRole+ players."));
            MinPlayersForExtraRole = Register(config.Bind(
                "Roles",
                "MinPlayersForExtraRole",
                7,
                new ConfigDescription(
                    "Minimum connected players required before extra wild-card roles can spawn.",
                    new AcceptableValueRange<int>(4, 32))));
            ExtraRoleChance = Register(config.Bind(
                "Roles",
                "ExtraRoleChance",
                1.0f,
                new ConfigDescription(
                    "Chance (0.0 to 1.0) to include an extra wild-card role when player count meets MinPlayersForExtraRole.",
                    new AcceptableValueRange<float>(0f, 1f))));
            EnableRoleJester = Register(config.Bind(
                "Roles",
                "EnableRoleJester",
                true,
                "Allow the Jester wild-card role to spawn when EnableExtraRoles is true."));
            EnableRoleGlitch = Register(config.Bind(
                "Roles",
                "EnableRoleGlitch",
                true,
                "Allow the Glitch wild-card role to spawn when EnableExtraRoles is true."));
            EnableRolePhantom = Register(config.Bind(
                "Roles",
                "EnableRolePhantom",
                true,
                "Allow the Phantom wild-card role to spawn when EnableExtraRoles is true."));
            EnableRoleSwapper = Register(config.Bind(
                "Roles",
                "EnableRoleSwapper",
                true,
                "Allow the Swapper wild-card role to spawn when EnableExtraRoles is true."));
            EnableRoleDeputy = Register(config.Bind(
                "Roles",
                "EnableRoleDeputy",
                true,
                "Allow the Deputy wild-card role to spawn when EnableExtraRoles is true."));
            EnableRoleMedium = Register(config.Bind(
                "Roles",
                "EnableRoleMedium",
                true,
                "Allow the Medium wild-card role to spawn when EnableExtraRoles is true."));
            EnableRoleJackal = Register(config.Bind(
                "Roles",
                "EnableRoleJackal",
                false,
                "Allow the third-faction Jackal role to spawn when EnableExtraRoles is true."));

            // [Combat]
            WeaponDamageMultiplier = Register(config.Bind(
                "Combat",
                "WeaponDamageMultiplier",
                1.0f,
                new ConfigDescription(
                    "Global weapon damage scalar applied to TTT arsenal weapons.",
                    new AcceptableValueRange<float>(0.25f, 3.0f))));
            HeadshotMultiplier = Register(config.Bind(
                "Combat",
                "HeadshotMultiplier",
                2.0f,
                new ConfigDescription(
                    "Headshot damage multiplier for eligible ranged/thrown weapons.",
                    new AcceptableValueRange<float>(1.0f, 3.0f))));
            BodyArmorValue = Register(config.Bind(
                "Combat",
                "BodyArmorValue",
                20f,
                new ConfigDescription(
                    "Armor rating granted by Body Armor Vest (20 = 30% non-headshot mitigation).",
                    new AcceptableValueRange<float>(0f, 50f))));
            C4FuseMinSeconds = Register(config.Bind(
                "Combat",
                "C4FuseMinSeconds",
                30f,
                new ConfigDescription(
                    "Minimum Runic C4 fuse duration in seconds.",
                    new AcceptableValueRange<float>(15f, 90f))));
            C4FuseMaxSeconds = Register(config.Bind(
                "Combat",
                "C4FuseMaxSeconds",
                60f,
                new ConfigDescription(
                    "Maximum Runic C4 fuse duration in seconds.",
                    new AcceptableValueRange<float>(15f, 120f))));
            RadarIntervalSeconds = Register(config.Bind(
                "Combat",
                "RadarIntervalSeconds",
                30f,
                new ConfigDescription(
                    "Interval in seconds between Odin's Raven Radar pulses.",
                    new AcceptableValueRange<float>(5f, 120f))));
            HealingStationPoolHp = Register(config.Bind(
                "Combat",
                "HealingStationPoolHp",
                200f,
                new ConfigDescription(
                    "Total shared HP pool of a deployed Runic Healing Station.",
                    new AcceptableValueRange<float>(50f, 600f))));
            HealingStationTickHp = Register(config.Bind(
                "Combat",
                "HealingStationTickHp",
                10f,
                new ConfigDescription(
                    "HP restored per second by a deployed Runic Healing Station.",
                    new AcceptableValueRange<float>(1f, 50f))));
            ShopOverridesCsv = Register(config.Bind(
                "Combat",
                "ShopOverridesCsv",
                "",
                "Optional CSV shop overrides (e.g. 'TTT_RunicC4:cost=3:max=2,TTT_FlareGun:enabled=false')."));
            EnableSabotageEvents = Register(config.Bind(
                "Combat",
                "EnableSabotageEvents",
                true,
                "Enable Traitor sabotage events such as Fenrir Eclipse Blackout."));
            EclipseDurationSeconds = Register(config.Bind(
                "Combat",
                "EclipseDurationSeconds",
                20f,
                new ConfigDescription(
                    "Duration in seconds of a Fenrir Eclipse Blackout sabotage event.",
                    new AcceptableValueRange<float>(8f, 45f))));
            EclipseCooldownSeconds = Register(config.Bind(
                "Combat",
                "EclipseCooldownSeconds",
                60f,
                new ConfigDescription(
                    "Global cooldown in seconds between Fenrir Eclipse Blackout sabotage events.",
                    new AcceptableValueRange<float>(20f, 180f))));
            EnableMeadHallFeast = Register(config.Bind(
                "Combat",
                "EnableMeadHallFeast",
                true,
                "Enable interactive Mead Hall banquet feast kegs in arenas (with Traitor venom-lacing support)."));

            // [Detective]
            CorpseConfirmMode = Register(config.Bind("Detective", "CorpseConfirmMode", "Anyone", "Who can publicly confirm corpses: Anyone or DetectiveOnly."));
            DetectiveHaloEnabled = Register(config.Bind("Detective", "DetectiveHaloEnabled", true, "Show distinctive Detective badge/halo indicator to all living players."));
            DetectiveFreeArmor = Register(config.Bind("Detective", "DetectiveFreeArmor", false, "Grant Detectives passive Body Armor automatically at round start."));
            DnaBaseSeconds = Register(config.Bind(
                "Detective",
                "DnaBaseSeconds",
                120f,
                new ConfigDescription(
                    "Base DNA evidence lifetime in seconds at point-blank kill range.",
                    new AcceptableValueRange<float>(10f, 300f))));
            DnaDecayPerMeter = Register(config.Bind(
                "Detective",
                "DnaDecayPerMeter",
                2.5f,
                new ConfigDescription(
                    "Seconds subtracted from DNA evidence lifetime per meter of kill distance.",
                    new AcceptableValueRange<float>(0f, 10f))));
            DnaMinFloorSeconds = Register(config.Bind(
                "Detective",
                "DnaMinFloorSeconds",
                30f,
                new ConfigDescription(
                    "Minimum DNA evidence lifetime floor in seconds for long-range kills.",
                    new AcceptableValueRange<float>(0f, 120f))));

            // [Credits]
            TraitorStartingCredits = Register(config.Bind(
                "Credits",
                "TraitorStartingCredits",
                2,
                new ConfigDescription(
                    "Starting shop credits awarded to each Traitor at Active start.",
                    new AcceptableValueRange<int>(0, 10))));
            DetectiveStartingCredits = Register(config.Bind(
                "Credits",
                "DetectiveStartingCredits",
                1,
                new ConfigDescription(
                    "Starting shop credits awarded to each Detective at Active start.",
                    new AcceptableValueRange<int>(0, 10))));
            TraitorMilestoneCredits = Register(config.Bind(
                "Credits",
                "TraitorMilestoneCredits",
                1,
                new ConfigDescription(
                    "Bonus credits awarded to living Traitors at Innocent kill milestones.",
                    new AcceptableValueRange<int>(0, 5))));
            TraitorKillDetectiveCredits = Register(config.Bind(
                "Credits",
                "TraitorKillDetectiveCredits",
                0,
                new ConfigDescription(
                    "Bonus credits awarded to a Traitor for killing a Detective.",
                    new AcceptableValueRange<int>(0, 5))));
            DetectiveConfirmTraitorCredits = Register(config.Bind(
                "Credits",
                "DetectiveConfirmTraitorCredits",
                1,
                new ConfigDescription(
                    "Bonus credits awarded to Detectives when a Traitor corpse is confirmed.",
                    new AcceptableValueRange<int>(0, 5))));

            // [Karma]
            StartingKarma = Register(config.Bind(
                "Karma",
                "StartingKarma",
                1000,
                new ConfigDescription(
                    "Initial and maximum Karma.",
                    new AcceptableValueRange<int>(200, 2000))));
            MinKarma = Register(config.Bind(
                "Karma",
                "MinKarma",
                100,
                new ConfigDescription(
                    "Karma floor.",
                    new AcceptableValueRange<int>(0, 1000))));
            PersistKarmaJson = Register(config.Bind("Karma", "PersistKarmaJson", true, "Persist Karma ledger to BepInEx/config/ValheimTTT.karma.json."));
            KarmaAutoKickEnabled = Register(config.Bind("Karma", "KarmaAutoKickEnabled", false, "Automatically kick players whose Karma drops below KarmaKickThreshold."));
            KarmaKickThreshold = Register(config.Bind(
                "Karma",
                "KarmaKickThreshold",
                250,
                new ConfigDescription(
                    "Karma threshold below which a player is auto-kicked when KarmaAutoKickEnabled is true.",
                    new AcceptableValueRange<int>(100, 900))));
            KarmaDamageScalingEnabled = Register(config.Bind("Karma", "KarmaDamageScalingEnabled", true, "Scale outgoing damage down for players with low Karma."));
            KarmaMinDamageMultiplier = Register(config.Bind(
                "Karma",
                "KarmaMinDamageMultiplier",
                0.50f,
                new ConfigDescription(
                    "Minimum damage multiplier floor at minimum Karma when KarmaDamageScalingEnabled is true.",
                    new AcceptableValueRange<float>(0.25f, 1.0f))));
            KarmaTeamKillPenalty = Register(config.Bind(
                "Karma",
                "KarmaTeamKillPenalty",
                150,
                new ConfigDescription(
                    "Karma penalty applied for killing a teammate.",
                    new AcceptableValueRange<int>(0, 500))));
            KarmaEnemyKillReward = Register(config.Bind(
                "Karma",
                "KarmaEnemyKillReward",
                35,
                new ConfigDescription(
                    "Karma reward applied for killing a valid opposing-team player.",
                    new AcceptableValueRange<int>(0, 200))));
            KarmaCleanRoundBonus = Register(config.Bind(
                "Karma",
                "KarmaCleanRoundBonus",
                10,
                new ConfigDescription(
                    "End-of-round Karma bonus for completing a round with zero friendly damage.",
                    new AcceptableValueRange<int>(0, 100))));

            // [Voice]
            VoiceUdpPort = Register(config.Bind(
                "Voice",
                "VoiceUdpPort",
                2458,
                new ConfigDescription(
                    "Server UDP sidecar port.",
                    new AcceptableValueRange<int>(1024, 65535))));
            ProximityMaxMeters = Register(config.Bind(
                "Voice",
                "ProximityMaxMeters",
                30f,
                new ConfigDescription(
                    "Max 3D proximity distance in meters.",
                    new AcceptableValueRange<float>(5f, 100f))));
            ProximityPushToTalkKey = Register(config.Bind("Voice", "ProximityPushToTalkKey", "V", "Proximity PTT key (UnityEngine.KeyCode name)."));
            TraitorRadioPushToTalkKey = Register(config.Bind("Voice", "TraitorRadioPushToTalkKey", "Y", "Traitor radio PTT key (UnityEngine.KeyCode name)."));
            UseVoiceActivityDetection = Register(config.Bind("Voice", "UseVoiceActivityDetection", false, "Optional VAD fallback when PTT not held."));
            VadThreshold = Register(config.Bind(
                "Voice",
                "VadThreshold",
                0.02f,
                new ConfigDescription(
                    "RMS threshold for VAD.",
                    new AcceptableValueRange<float>(0.001f, 0.5f))));
            VoicePublicHost = Register(config.Bind("Voice", "VoicePublicHost", "", "Optional public IP/hostname advertised to clients for UDP voice behind NAT/Docker."));
            VoicePublicPort = Register(config.Bind(
                "Voice",
                "VoicePublicPort",
                0,
                new ConfigDescription(
                    "Optional public UDP voice port advertised to clients (0 uses VoiceUdpPort).",
                    new AcceptableValueRange<int>(0, 65535))));
            TraitorRadioEnabled = Register(config.Bind("Voice", "TraitorRadioEnabled", true, "Enable private Traitor/Infected team radio voice channel."));
            PrepAllTalkEnabled = Register(config.Bind("Voice", "PrepAllTalkEnabled", false, "Allow global all-talk voice during RoundPhase.Prep and Wait."));

            // [Arena]
            ActiveArenaName = Register(config.Bind("Arena", "ActiveArenaName", "FjordKeep", "Embedded or custom arena blueprint name."));
            ArenaPlacementMode = Register(config.Bind(
                "Arena",
                "ArenaPlacementMode",
                "Grounded",
                new ConfigDescription(
                    "Arena placement mode: Grounded (real Valheim terrain/ocean fjord), OpenWorld (live world/villages), or SkyPlatform (legacy Y=5600m sky arena).",
                    new AcceptableValueList<string>("Grounded", "OpenWorld", "SkyPlatform"))));
            OpenWorldBoundaryRadius = Register(config.Bind(
                "Arena",
                "OpenWorldBoundaryRadius",
                65f,
                new ConfigDescription(
                    "Playable horizontal radius in meters for OpenWorld arenas (runic ward perimeter).",
                    new AcceptableValueRange<float>(35f, 120f))));
            ArenaCenterX = Register(config.Bind(
                "Arena",
                "ArenaCenterX",
                -4096f,
                new ConfigDescription(
                    "Arena center X coordinate.",
                    new AcceptableValueRange<float>(-10000f, 10000f))));
            ArenaCenterZ = Register(config.Bind(
                "Arena",
                "ArenaCenterZ",
                -4096f,
                new ConfigDescription(
                    "Arena center Z coordinate.",
                    new AcceptableValueRange<float>(-10000f, 10000f))));
            ArenaElevationY = Register(config.Bind(
                "Arena",
                "ArenaElevationY",
                5600f,
                new ConfigDescription(
                    "Arena elevation Y coordinate (used directly in SkyPlatform mode; grounded modes auto-align to terrain/ocean).",
                    new AcceptableValueRange<float>(0f, 9000f))));
            ArenaRotation = Register(config.Bind("Arena", "ArenaRotation", "FjordKeep,MeadhallVillage,DvergrExcavation,DrakkarSkyFleet,AshlandsCitadel,MistlandsSanctum", "Comma-separated arena blueprint rotation list."));
            RoundsPerArena = Register(config.Bind(
                "Arena",
                "RoundsPerArena",
                4,
                new ConfigDescription(
                    "Number of rounds played on each arena before rotating.",
                    new AcceptableValueRange<int>(1, 20))));
            EnableMapVote = Register(config.Bind("Arena", "EnableMapVote", true, "Enable end-of-rotation arena map voting."));

            // [Bots]
            BotCombatInClassic = Register(config.Bind("Bots", "BotCombatInClassic", false, "Allow test/practice bots to engage in combat during ClassicTtt rounds."));
            BotMoveSpeed = Register(config.Bind(
                "Bots",
                "BotMoveSpeed",
                3.4f,
                new ConfigDescription(
                    "Locomotion speed in m/s for server-simulated practice bots.",
                    new AcceptableValueRange<float>(1.5f, 8.0f))));

            // [UI]
            NameplateMaxDistance = Register(config.Bind(
                "UI",
                "NameplateMaxDistance",
                TttConstants.NameplateMaxDistance,
                new ConfigDescription(
                    "Maximum distance in meters at which player nameplates and health brackets appear.",
                    new AcceptableValueRange<float>(3f, 40f))));
            NameplateMinAimDot = Register(config.Bind(
                "UI",
                "NameplateMinAimDot",
                TttConstants.NameplateMinAimDot,
                new ConfigDescription(
                    "Minimum look-direction dot product required to reveal a target's nameplate.",
                    new AcceptableValueRange<float>(0.85f, 0.999f))));
            UiScale = Register(config.Bind(
                "UI",
                "UiScale",
                1.0f,
                new ConfigDescription(
                    "User multiplier for ValheimTTT IMGUI scaling (auto-scaled from 1080p baseline; 0.75-2.0).",
                    new AcceptableValueRange<float>(0.75f, 2.0f))));

            // [Controls]
            BuyMenuKey = Register(config.Bind("Controls", "BuyMenuKey", "M", "Buy menu hotkey (UnityEngine.KeyCode name)."));
            DisguiserKey = Register(config.Bind("Controls", "DisguiserKey", "B", "Traitor disguiser toggle hotkey (UnityEngine.KeyCode name)."));
            InventoryKey = Register(config.Bind("Controls", "InventoryKey", "I", "TTT inventory / equipment hotkey (UnityEngine.KeyCode name)."));
            CorpseDragKey = Register(config.Bind("Controls", "CorpseDragKey", "H", "Hold to drag/reposition a nearby corpse (2.8m)."));
            CorpseBagKey = Register(config.Bind("Controls", "CorpseBagKey", "J", "Key to bag/hide or dump a corpse with Hel's Shroud Sack."));
            HostMenuKey = Register(config.Bind("Controls", "HostMenuKey", "F6", "Host control panel hotkey (UnityEngine.KeyCode name)."));
            HelpKey = Register(config.Bind("Controls", "HelpKey", "F1", "Help & keybind overlay hotkey (UnityEngine.KeyCode name)."));
            CalloutWheelKey = Register(config.Bind("Controls", "CalloutWheelKey", "Z", "Quick callout radial wheel hotkey (UnityEngine.KeyCode name)."));

            RefreshKeyCodes();
            BuyMenuKey.SettingChanged += (_, _) =>
            {
                BuyMenuKeyCode = ParseKeyCode(BuyMenuKey.Value, UnityEngine.KeyCode.M);
                BuyMenuKeyLabel = FormatKeyCode(BuyMenuKeyCode);
            };
            DisguiserKey.SettingChanged += (_, _) =>
            {
                DisguiserKeyCode = ParseKeyCode(DisguiserKey.Value, UnityEngine.KeyCode.B);
                DisguiserKeyLabel = FormatKeyCode(DisguiserKeyCode);
            };
            InventoryKey.SettingChanged += (_, _) =>
            {
                InventoryKeyCode = ParseKeyCode(InventoryKey.Value, UnityEngine.KeyCode.I);
                InventoryKeyLabel = FormatKeyCode(InventoryKeyCode);
            };
            ProximityPushToTalkKey.SettingChanged += (_, _) =>
            {
                ProximityPttKeyCode = ParseKeyCode(ProximityPushToTalkKey.Value, UnityEngine.KeyCode.V);
                ProximityPttKeyLabel = FormatKeyCode(ProximityPttKeyCode);
            };
            TraitorRadioPushToTalkKey.SettingChanged += (_, _) =>
            {
                TraitorRadioPttKeyCode = ParseKeyCode(TraitorRadioPushToTalkKey.Value, UnityEngine.KeyCode.Y);
                TraitorRadioPttKeyLabel = FormatKeyCode(TraitorRadioPttKeyCode);
            };
            CorpseDragKey.SettingChanged += (_, _) =>
            {
                CorpseDragKeyCode = ParseKeyCode(CorpseDragKey.Value, UnityEngine.KeyCode.H);
                CorpseDragKeyLabel = FormatKeyCode(CorpseDragKeyCode);
            };
            CorpseBagKey.SettingChanged += (_, _) =>
            {
                CorpseBagKeyCode = ParseKeyCode(CorpseBagKey.Value, UnityEngine.KeyCode.J);
                CorpseBagKeyLabel = FormatKeyCode(CorpseBagKeyCode);
            };
            HostMenuKey.SettingChanged += (_, _) =>
            {
                HostMenuKeyCode = ParseKeyCode(HostMenuKey.Value, UnityEngine.KeyCode.F6);
                HostMenuKeyLabel = FormatKeyCode(HostMenuKeyCode);
            };
            HelpKey.SettingChanged += (_, _) =>
            {
                HelpKeyCode = ParseKeyCode(HelpKey.Value, UnityEngine.KeyCode.F1);
                HelpKeyLabel = FormatKeyCode(HelpKeyCode);
            };
            CalloutWheelKey.SettingChanged += (_, _) =>
            {
                CalloutWheelKeyCode = ParseKeyCode(CalloutWheelKey.Value, UnityEngine.KeyCode.Z);
                CalloutWheelKeyLabel = FormatKeyCode(CalloutWheelKeyCode);
            };
        }

        private ConfigEntry<T> Register<T>(ConfigEntry<T> entry)
        {
            string key = entry.Definition.Key;
            string qualified = entry.Definition.Section + "." + key;
            _entriesByKey[key] = entry;
            _entriesByKey[qualified] = entry;
            _orderedKeys.Add(key);
            return entry;
        }

        public void ApplyPreset(TttPresetId presetId)
        {
            if (presetId == TttPresetId.Custom)
            {
                Preset.Value = TttPresetId.Custom.ToString();
                return;
            }

            TttPresetProfile profile = TttPresetCatalog.GetPreset(presetId);
            bool prevSave = _configFile.SaveOnConfigSet;
            _configFile.SaveOnConfigSet = false;
            try
            {
                Preset.Value = profile.Name;
                PrepSeconds.Value = profile.PrepSeconds;
                RoundSeconds.Value = profile.RoundSeconds;
                PostSeconds.Value = profile.PostSeconds;
                HasteEnabled.Value = profile.HasteEnabled;
                HasteStartingSeconds.Value = profile.HasteStartingSeconds;
                HasteSecondsPerKill.Value = profile.HasteSecondsPerKill;
                HasteMaxSeconds.Value = profile.HasteMaxSeconds;
                PostRoundPvpEnabled.Value = profile.PostRoundPvpEnabled;

                TraitorRatio.Value = profile.TraitorRatio;
                DetectiveRatio.Value = profile.DetectiveRatio;
                MinPlayersForDetective.Value = profile.MinPlayersForDetective;
                EnableExtraRoles.Value = profile.EnableExtraRoles;
                MinPlayersForExtraRole.Value = profile.MinPlayersForExtraRole;
                ExtraRoleChance.Value = profile.ExtraRoleChance;
                EnableRoleJester.Value = profile.EnableRoleJester;
                EnableRoleGlitch.Value = profile.EnableRoleGlitch;
                EnableRolePhantom.Value = profile.EnableRolePhantom;
                EnableRoleSwapper.Value = profile.EnableRoleSwapper;
                EnableRoleDeputy.Value = profile.EnableRoleDeputy;
                EnableRoleMedium.Value = profile.EnableRoleMedium;
                EnableRoleJackal.Value = profile.EnableRoleJackal;
                EnableSabotageEvents.Value = profile.EnableSabotageEvents;
                EnableMeadHallFeast.Value = profile.EnableMeadHallFeast;

                CorpseConfirmMode.Value = profile.CorpseConfirmMode.ToString();
                DetectiveHaloEnabled.Value = profile.DetectiveHaloEnabled;
                DetectiveFreeArmor.Value = profile.DetectiveFreeArmor;

                TraitorStartingCredits.Value = profile.TraitorStartingCredits;
                DetectiveStartingCredits.Value = profile.DetectiveStartingCredits;

                KarmaDamageScalingEnabled.Value = profile.KarmaDamageScalingEnabled;
                KarmaAutoKickEnabled.Value = profile.KarmaAutoKickEnabled;

                WeaponDamageMultiplier.Value = profile.WeaponDamageMultiplier;
                HeadshotMultiplier.Value = profile.HeadshotMultiplier;
                BodyArmorValue.Value = profile.BodyArmorValue;

                PrepAllTalkEnabled.Value = profile.PrepAllTalkEnabled;
                TraitorRadioEnabled.Value = profile.TraitorRadioEnabled;

                DefaultGameMode.Value = profile.DefaultGameMode.ToString();
                ChaosRoundInterval.Value = profile.ChaosRoundInterval;
            }
            finally
            {
                _configFile.SaveOnConfigSet = prevSave;
                if (prevSave)
                {
                    try
                    {
                        _configFile.Save();
                    }
                    catch (Exception)
                    {
                        // Ignore filesystem failures in read-only or headless test contexts.
                    }
                }
            }
        }

        public void ResetToDefaults()
        {
            bool prevSave = _configFile.SaveOnConfigSet;
            _configFile.SaveOnConfigSet = false;
            try
            {
                for (int i = 0; i < _orderedKeys.Count; i++)
                {
                    if (_entriesByKey.TryGetValue(_orderedKeys[i], out ConfigEntryBase entry))
                    {
                        entry.BoxedValue = entry.DefaultValue;
                    }
                }

                RefreshKeyCodes();
            }
            finally
            {
                _configFile.SaveOnConfigSet = prevSave;
                if (prevSave)
                {
                    try
                    {
                        _configFile.Save();
                    }
                    catch (Exception)
                    {
                        // Ignore filesystem failures in read-only or headless test contexts.
                    }
                }
            }
        }

        public void ReloadFromDisk()
        {
            _configFile.Reload();
            RefreshKeyCodes();
        }

        public bool TrySetConfigByKey(string key, string rawValue, out string message)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                message = "Config key cannot be empty.";
                return false;
            }

            string trimmedKey = key.Trim();
            if (!_entriesByKey.TryGetValue(trimmedKey, out ConfigEntryBase entry))
            {
                message = $"Unknown config key '{trimmedKey}'.";
                return false;
            }

            string normalizedValue = rawValue?.Trim() ?? string.Empty;
            string canonicalKey = entry.Definition.Key;

            if (string.Equals(canonicalKey, "Preset", StringComparison.OrdinalIgnoreCase))
            {
                if (!TttPresetCatalog.TryParsePreset(normalizedValue, out TttPresetId presetId))
                {
                    message = $"Invalid preset '{normalizedValue}'. Valid: Classic, CasualParty, CompetitiveHardcore, Chaos, Custom.";
                    return false;
                }

                ApplyPreset(presetId);
                message = $"Applied preset '{presetId}'.";
                return true;
            }

            if (string.Equals(canonicalKey, "WorldActivationMode", StringComparison.OrdinalIgnoreCase))
            {
                if (!Enum.TryParse(normalizedValue, ignoreCase: true, out Core.WorldActivationMode parsedMode))
                {
                    message = $"Invalid WorldActivationMode '{normalizedValue}'. Valid: TttWorldsOnly, TttWorldNamesOnly, DedicatedOnly, Always.";
                    return false;
                }

                WorldActivationMode.Value = parsedMode.ToString();
                message = $"{entry.Definition.Section}.{canonicalKey} = {WorldActivationMode.Value}";
                return true;
            }

            if (string.Equals(canonicalKey, "DefaultGameMode", StringComparison.OrdinalIgnoreCase))
            {
                if (!Enum.TryParse(normalizedValue, ignoreCase: true, out TttGameMode parsedGameMode))
                {
                    message = $"Invalid DefaultGameMode '{normalizedValue}'. Valid: ClassicTtt, Murder, Infection, Hunter, Duel, JackalHunt.";
                    return false;
                }

                DefaultGameMode.Value = parsedGameMode.ToString();
                message = $"{entry.Definition.Section}.{canonicalKey} = {DefaultGameMode.Value}";
                return true;
            }

            if (string.Equals(canonicalKey, "CorpseConfirmMode", StringComparison.OrdinalIgnoreCase))
            {
                if (!Enum.TryParse(normalizedValue, ignoreCase: true, out Core.CorpseConfirmMode parsedConfirm))
                {
                    message = $"Invalid CorpseConfirmMode '{normalizedValue}'. Valid: Anyone, DetectiveOnly.";
                    return false;
                }

                CorpseConfirmMode.Value = parsedConfirm.ToString();
                message = $"{entry.Definition.Section}.{canonicalKey} = {CorpseConfirmMode.Value}";
                return true;
            }

            if (string.Equals(canonicalKey, "ArenaPlacementMode", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(normalizedValue, "Grounded", StringComparison.OrdinalIgnoreCase))
                {
                    ArenaPlacementMode.Value = "Grounded";
                }
                else if (string.Equals(normalizedValue, "OpenWorld", StringComparison.OrdinalIgnoreCase))
                {
                    ArenaPlacementMode.Value = "OpenWorld";
                }
                else if (string.Equals(normalizedValue, "SkyPlatform", StringComparison.OrdinalIgnoreCase))
                {
                    ArenaPlacementMode.Value = "SkyPlatform";
                }
                else
                {
                    message = $"Invalid ArenaPlacementMode '{normalizedValue}'. Valid: Grounded, OpenWorld, SkyPlatform.";
                    return false;
                }

                message = $"{entry.Definition.Section}.{canonicalKey} = {ArenaPlacementMode.Value}";
                return true;
            }

            Type settingType = entry.SettingType;
            if (settingType == typeof(bool))
            {
                if (!TryParseBool(normalizedValue, out bool parsedBool))
                {
                    message = $"Invalid boolean value '{normalizedValue}' for {canonicalKey}.";
                    return false;
                }

                entry.BoxedValue = parsedBool;
                message = $"{entry.Definition.Section}.{canonicalKey} = {parsedBool}";
                return true;
            }

            if (settingType == typeof(int))
            {
                if (!int.TryParse(normalizedValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedInt))
                {
                    message = $"Invalid integer value '{normalizedValue}' for {canonicalKey}.";
                    return false;
                }

                if (entry.Description?.AcceptableValues is AcceptableValueRange<int> intRange &&
                    (parsedInt < intRange.MinValue || parsedInt > intRange.MaxValue))
                {
                    message = $"{canonicalKey} must be between {intRange.MinValue} and {intRange.MaxValue}.";
                    return false;
                }

                entry.BoxedValue = parsedInt;
                message = $"{entry.Definition.Section}.{canonicalKey} = {parsedInt}";
                return true;
            }

            if (settingType == typeof(float))
            {
                if (!float.TryParse(normalizedValue, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedFloat) ||
                    float.IsNaN(parsedFloat) || float.IsInfinity(parsedFloat))
                {
                    message = $"Invalid float value '{normalizedValue}' for {canonicalKey}.";
                    return false;
                }

                if (entry.Description?.AcceptableValues is AcceptableValueRange<float> floatRange &&
                    (parsedFloat < floatRange.MinValue || parsedFloat > floatRange.MaxValue))
                {
                    message = $"{canonicalKey} must be between {floatRange.MinValue.ToString(CultureInfo.InvariantCulture)} and {floatRange.MaxValue.ToString(CultureInfo.InvariantCulture)}.";
                    return false;
                }

                if (string.Equals(canonicalKey, "C4FuseMinSeconds", StringComparison.OrdinalIgnoreCase) &&
                    parsedFloat > C4FuseMaxSeconds.Value)
                {
                    message = $"C4FuseMinSeconds ({parsedFloat.ToString(CultureInfo.InvariantCulture)}) cannot exceed C4FuseMaxSeconds ({C4FuseMaxSeconds.Value.ToString(CultureInfo.InvariantCulture)}).";
                    return false;
                }

                if (string.Equals(canonicalKey, "C4FuseMaxSeconds", StringComparison.OrdinalIgnoreCase) &&
                    parsedFloat < C4FuseMinSeconds.Value)
                {
                    message = $"C4FuseMaxSeconds ({parsedFloat.ToString(CultureInfo.InvariantCulture)}) cannot be less than C4FuseMinSeconds ({C4FuseMinSeconds.Value.ToString(CultureInfo.InvariantCulture)}).";
                    return false;
                }

                entry.BoxedValue = parsedFloat;
                message = $"{entry.Definition.Section}.{canonicalKey} = {parsedFloat.ToString(CultureInfo.InvariantCulture)}";
                return true;
            }

            if (settingType == typeof(string))
            {
                entry.BoxedValue = normalizedValue;
                message = $"{entry.Definition.Section}.{canonicalKey} = {normalizedValue}";
                return true;
            }

            message = $"Unsupported config type '{settingType.Name}' for {canonicalKey}.";
            return false;
        }

        public bool TryGetConfigByKey(string key, out string value)
        {
            if (string.IsNullOrWhiteSpace(key) || !_entriesByKey.TryGetValue(key.Trim(), out ConfigEntryBase entry))
            {
                value = string.Empty;
                return false;
            }

            object? boxed = entry.BoxedValue;
            value = boxed switch
            {
                float f => f.ToString(CultureInfo.InvariantCulture),
                int n => n.ToString(CultureInfo.InvariantCulture),
                bool b => b ? "true" : "false",
                null => string.Empty,
                _ => boxed.ToString() ?? string.Empty
            };
            return true;
        }

        public IReadOnlyList<string> ListConfigKeys()
        {
            var sorted = new List<string>(_orderedKeys);
            sorted.Sort(StringComparer.OrdinalIgnoreCase);
            return sorted;
        }

        private static bool IsKeybindEntry(ConfigEntryBase entry)
        {
            if (string.Equals(entry.Definition.Section, "Controls", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string key = entry.Definition.Key;
            return string.Equals(key, "ProximityPushToTalkKey", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(key, "TraitorRadioPushToTalkKey", StringComparison.OrdinalIgnoreCase);
        }

        public Dictionary<string, string> ExportRuleKeyValues()
        {
            var exported = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _orderedKeys.Count; i++)
            {
                string key = _orderedKeys[i];
                if (!_entriesByKey.TryGetValue(key, out ConfigEntryBase entry) || IsKeybindEntry(entry))
                {
                    continue;
                }

                if (TryGetConfigByKey(key, out string val))
                {
                    exported[key] = val;
                }
            }

            return exported;
        }

        public int ApplyRuleKeyValues(IDictionary<string, string>? ruleValues)
        {
            if (ruleValues == null || ruleValues.Count == 0)
            {
                return 0;
            }

            int applied = 0;
            bool prevSave = _configFile.SaveOnConfigSet;
            _configFile.SaveOnConfigSet = false;
            try
            {
                // Apply C4 fuse pair in safe order so raising or lowering both bounds never trips min > max validation.
                string? c4MinRaw = null;
                string? c4MaxRaw = null;
                foreach (KeyValuePair<string, string> kv in ruleValues)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key))
                    {
                        continue;
                    }

                    string trimmedKey = kv.Key.Trim();
                    if (!_entriesByKey.TryGetValue(trimmedKey, out ConfigEntryBase entry) || IsKeybindEntry(entry))
                    {
                        continue;
                    }

                    string canonical = entry.Definition.Key;
                    if (string.Equals(canonical, "C4FuseMinSeconds", StringComparison.OrdinalIgnoreCase))
                    {
                        c4MinRaw = kv.Value;
                    }
                    else if (string.Equals(canonical, "C4FuseMaxSeconds", StringComparison.OrdinalIgnoreCase))
                    {
                        c4MaxRaw = kv.Value;
                    }
                }

                if (c4MinRaw != null && c4MaxRaw != null &&
                    float.TryParse(c4MinRaw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedC4Min) &&
                    float.TryParse(c4MaxRaw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedC4Max) &&
                    !float.IsNaN(parsedC4Min) && !float.IsInfinity(parsedC4Min) &&
                    !float.IsNaN(parsedC4Max) && !float.IsInfinity(parsedC4Max) &&
                    parsedC4Min <= parsedC4Max)
                {
                    if (parsedC4Max >= C4FuseMinSeconds.Value)
                    {
                        if (TrySetConfigByKey("C4FuseMaxSeconds", c4MaxRaw, out _)) applied++;
                        if (TrySetConfigByKey("C4FuseMinSeconds", c4MinRaw, out _)) applied++;
                    }
                    else
                    {
                        if (TrySetConfigByKey("C4FuseMinSeconds", c4MinRaw, out _)) applied++;
                        if (TrySetConfigByKey("C4FuseMaxSeconds", c4MaxRaw, out _)) applied++;
                    }
                }
                else
                {
                    if (c4MinRaw != null && TrySetConfigByKey("C4FuseMinSeconds", c4MinRaw, out _)) applied++;
                    if (c4MaxRaw != null && TrySetConfigByKey("C4FuseMaxSeconds", c4MaxRaw, out _)) applied++;
                }

                foreach (KeyValuePair<string, string> kv in ruleValues)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key))
                    {
                        continue;
                    }

                    string trimmedKey = kv.Key.Trim();
                    if (!_entriesByKey.TryGetValue(trimmedKey, out ConfigEntryBase entry) || IsKeybindEntry(entry))
                    {
                        continue;
                    }

                    string canonical = entry.Definition.Key;
                    if (string.Equals(canonical, "Preset", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(canonical, "C4FuseMinSeconds", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(canonical, "C4FuseMaxSeconds", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (TrySetConfigByKey(canonical, kv.Value ?? string.Empty, out _))
                    {
                        applied++;
                    }
                }

                // Recompute Preset label from the resulting live rule settings rather than blindly overwriting them.
                Preset.Value = BuildSnapshot(0).PresetLabel;
            }
            finally
            {
                _configFile.SaveOnConfigSet = prevSave;
                if (prevSave)
                {
                    try
                    {
                        _configFile.Save();
                    }
                    catch (Exception)
                    {
                        // Ignore filesystem failures in read-only or headless test contexts.
                    }
                }
            }

            TttEffectiveConfig.RefreshFromLocalConfig();
            return applied;
        }

        public TttConfigSnapshotPacket BuildSnapshot(uint revision)
        {
            float c4Min = C4FuseMinSeconds.Value;
            float c4Max = Math.Max(c4Min, C4FuseMaxSeconds.Value);
            Core.CorpseConfirmMode confirmMode = ParsedCorpseConfirmMode;
            TttGameMode defaultMode = ParsedDefaultGameMode;

            string presetLabel = TttPresetCatalog.DetectPresetLabel(
                PrepSeconds.Value,
                RoundSeconds.Value,
                HasteEnabled.Value,
                PostRoundPvpEnabled.Value,
                EnableExtraRoles.Value,
                confirmMode,
                PrepAllTalkEnabled.Value,
                WeaponDamageMultiplier.Value,
                HeadshotMultiplier.Value,
                defaultMode,
                ChaosRoundInterval.Value,
                EnableRoleJester.Value,
                EnableRoleGlitch.Value,
                EnableRolePhantom.Value,
                EnableRoleSwapper.Value,
                EnableRoleDeputy.Value,
                EnableRoleMedium.Value,
                EnableRoleJackal.Value,
                EnableSabotageEvents.Value,
                EnableMeadHallFeast.Value);

            return new TttConfigSnapshotPacket
            {
                Revision = revision,
                ServerEnabled = Enabled.Value,
                PresetLabel = presetLabel,
                MinPlayers = MinPlayers.Value,
                PrepSeconds = PrepSeconds.Value,
                RoundSeconds = RoundSeconds.Value,
                PostSeconds = PostSeconds.Value,
                HasteEnabled = HasteEnabled.Value,
                PostRoundPvpEnabled = PostRoundPvpEnabled.Value,
                ProximityMaxMeters = ProximityMaxMeters.Value,
                TraitorRadioEnabled = TraitorRadioEnabled.Value,
                PrepAllTalkEnabled = PrepAllTalkEnabled.Value,
                RadarIntervalSeconds = RadarIntervalSeconds.Value,
                C4FuseMinSeconds = c4Min,
                C4FuseMaxSeconds = c4Max,
                HealingStationPoolHp = HealingStationPoolHp.Value,
                HealingStationTickHp = HealingStationTickHp.Value,
                NameplateMaxDistance = NameplateMaxDistance.Value,
                NameplateMinAimDot = NameplateMinAimDot.Value,
                DetectiveHaloEnabled = DetectiveHaloEnabled.Value,
                CorpseConfirmMode = confirmMode,
                ExtraRolesEnabled = EnableExtraRoles.Value,
                StartingKarma = StartingKarma.Value,
                WeaponDamageMultiplier = WeaponDamageMultiplier.Value,
                HeadshotMultiplier = HeadshotMultiplier.Value,
                BodyArmorValue = BodyArmorValue.Value,
                DefaultGameMode = defaultMode,
                ShopOverrides = ParseShopOverrides(ShopOverridesCsv.Value),
                AllowedGameModesCsv = AllowedGameModes.Value ?? string.Empty,
                EnableModeVote = EnableModeVote.Value,
                ActiveGameMode = defaultMode,
                ActiveMutator = RoundMutator.None,
                ActiveArenaName = string.IsNullOrWhiteSpace(ActiveArenaName.Value) ? "FjordKeep" : ActiveArenaName.Value.Trim(),
                BotCount = 0,
                EnableRoleJester = EnableRoleJester.Value,
                EnableRoleGlitch = EnableRoleGlitch.Value,
                EnableRolePhantom = EnableRolePhantom.Value,
                EnableRoleSwapper = EnableRoleSwapper.Value,
                EnableRoleDeputy = EnableRoleDeputy.Value,
                EnableRoleMedium = EnableRoleMedium.Value,
                EnableRoleJackal = EnableRoleJackal.Value,
                EnableSabotageEvents = EnableSabotageEvents.Value,
                EclipseDurationSeconds = EclipseDurationSeconds.Value,
                EclipseCooldownSeconds = EclipseCooldownSeconds.Value,
                EnableMeadHallFeast = EnableMeadHallFeast.Value,
                RoundPaused = false,
                TraitorRatio = TraitorRatio.Value,
                TraitorStartingCredits = TraitorStartingCredits.Value,
                DetectiveStartingCredits = DetectiveStartingCredits.Value
            };
        }

        public static List<ShopItemOverrideEntry> ParseShopOverrides(string? csv)
        {
            var result = new List<ShopItemOverrideEntry>();
            if (string.IsNullOrWhiteSpace(csv))
            {
                return result;
            }

            var byItem = new Dictionary<string, ShopItemOverrideEntry>(StringComparer.OrdinalIgnoreCase);
            string[] records = csv!.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < records.Length; i++)
            {
                string record = records[i].Trim();
                if (string.IsNullOrEmpty(record))
                {
                    continue;
                }

                // Shorthand: "TTT_FlareGun=off" or "TTT_RunicC4=3"
                if (record.IndexOf(':') < 0 && record.IndexOf('=') > 0)
                {
                    int eq = record.IndexOf('=');
                    string itemId = record.Substring(0, eq).Trim();
                    string rhs = record.Substring(eq + 1).Trim();
                    if (string.IsNullOrEmpty(itemId))
                    {
                        continue;
                    }

                    if (!byItem.TryGetValue(itemId, out ShopItemOverrideEntry entry))
                    {
                        entry = new ShopItemOverrideEntry { ItemId = itemId };
                        byItem[itemId] = entry;
                    }

                    if (TryParseBool(rhs, out bool enabledVal))
                    {
                        entry.Enabled = enabledVal;
                    }
                    else if (int.TryParse(rhs, NumberStyles.Integer, CultureInfo.InvariantCulture, out int costVal))
                    {
                        entry.CreditCost = ClampInt(costVal, 0, 99);
                    }

                    continue;
                }

                string[] parts = record.Split(':');
                string id = parts[0].Trim();
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }

                if (!byItem.TryGetValue(id, out ShopItemOverrideEntry ov))
                {
                    ov = new ShopItemOverrideEntry { ItemId = id };
                    byItem[id] = ov;
                }

                bool anyNamed = false;
                for (int p = 1; p < parts.Length; p++)
                {
                    string token = parts[p].Trim();
                    if (token.IndexOf('=') >= 0)
                    {
                        anyNamed = true;
                        int eq = token.IndexOf('=');
                        string field = token.Substring(0, eq).Trim();
                        string val = token.Substring(eq + 1).Trim();
                        if (string.Equals(field, "enabled", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(field, "enable", StringComparison.OrdinalIgnoreCase))
                        {
                            if (TryParseBool(val, out bool b))
                            {
                                ov.Enabled = b;
                            }
                        }
                        else if (string.Equals(field, "cost", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(field, "credits", StringComparison.OrdinalIgnoreCase))
                        {
                            if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int c))
                            {
                                ov.CreditCost = ClampInt(c, 0, 99);
                            }
                        }
                        else if (string.Equals(field, "max", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(field, "maxperround", StringComparison.OrdinalIgnoreCase))
                        {
                            if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int m))
                            {
                                ov.MaxPerRound = ClampInt(m, 0, 99);
                            }
                        }
                    }
                }

                if (!anyNamed)
                {
                    // Positional form: ItemId:enabled[:cost[:max]]
                    if (parts.Length >= 2 && TryParseBool(parts[1].Trim(), out bool en))
                    {
                        ov.Enabled = en;
                    }

                    if (parts.Length >= 3 && int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int c))
                    {
                        ov.CreditCost = ClampInt(c, 0, 99);
                    }

                    if (parts.Length >= 4 && int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int m))
                    {
                        ov.MaxPerRound = ClampInt(m, 0, 99);
                    }
                }
            }

            foreach (ShopItemOverrideEntry entry in byItem.Values)
            {
                result.Add(entry);
            }

            return result;
        }

        private static bool TryParseBool(string raw, out bool value)
        {
            if (bool.TryParse(raw, out value))
            {
                return true;
            }

            if (string.Equals(raw, "1", StringComparison.Ordinal) ||
                string.Equals(raw, "on", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(raw, "yes", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(raw, "enabled", StringComparison.OrdinalIgnoreCase))
            {
                value = true;
                return true;
            }

            if (string.Equals(raw, "0", StringComparison.Ordinal) ||
                string.Equals(raw, "off", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(raw, "no", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(raw, "disabled", StringComparison.OrdinalIgnoreCase))
            {
                value = false;
                return true;
            }

            value = false;
            return false;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private void RefreshKeyCodes()
        {
            BuyMenuKeyCode = ParseKeyCode(BuyMenuKey.Value, UnityEngine.KeyCode.M);
            BuyMenuKeyLabel = FormatKeyCode(BuyMenuKeyCode);
            DisguiserKeyCode = ParseKeyCode(DisguiserKey.Value, UnityEngine.KeyCode.B);
            DisguiserKeyLabel = FormatKeyCode(DisguiserKeyCode);
            InventoryKeyCode = ParseKeyCode(InventoryKey.Value, UnityEngine.KeyCode.I);
            InventoryKeyLabel = FormatKeyCode(InventoryKeyCode);
            ProximityPttKeyCode = ParseKeyCode(ProximityPushToTalkKey.Value, UnityEngine.KeyCode.V);
            ProximityPttKeyLabel = FormatKeyCode(ProximityPttKeyCode);
            TraitorRadioPttKeyCode = ParseKeyCode(TraitorRadioPushToTalkKey.Value, UnityEngine.KeyCode.Y);
            TraitorRadioPttKeyLabel = FormatKeyCode(TraitorRadioPttKeyCode);
            CorpseDragKeyCode = ParseKeyCode(CorpseDragKey.Value, UnityEngine.KeyCode.H);
            CorpseDragKeyLabel = FormatKeyCode(CorpseDragKeyCode);
            CorpseBagKeyCode = ParseKeyCode(CorpseBagKey.Value, UnityEngine.KeyCode.J);
            CorpseBagKeyLabel = FormatKeyCode(CorpseBagKeyCode);
            HostMenuKeyCode = ParseKeyCode(HostMenuKey.Value, UnityEngine.KeyCode.F6);
            HostMenuKeyLabel = FormatKeyCode(HostMenuKeyCode);
            HelpKeyCode = ParseKeyCode(HelpKey.Value, UnityEngine.KeyCode.F1);
            HelpKeyLabel = FormatKeyCode(HelpKeyCode);
            CalloutWheelKeyCode = ParseKeyCode(CalloutWheelKey.Value, UnityEngine.KeyCode.Z);
            CalloutWheelKeyLabel = FormatKeyCode(CalloutWheelKeyCode);
        }

        public static string FormatKeyCode(UnityEngine.KeyCode key)
        {
            return key switch
            {
                UnityEngine.KeyCode.Alpha0 => "0",
                UnityEngine.KeyCode.Alpha1 => "1",
                UnityEngine.KeyCode.Alpha2 => "2",
                UnityEngine.KeyCode.Alpha3 => "3",
                UnityEngine.KeyCode.Alpha4 => "4",
                UnityEngine.KeyCode.Alpha5 => "5",
                UnityEngine.KeyCode.Alpha6 => "6",
                UnityEngine.KeyCode.Alpha7 => "7",
                UnityEngine.KeyCode.Alpha8 => "8",
                UnityEngine.KeyCode.Alpha9 => "9",
                UnityEngine.KeyCode.Keypad0 => "Num 0",
                UnityEngine.KeyCode.Keypad1 => "Num 1",
                UnityEngine.KeyCode.Keypad2 => "Num 2",
                UnityEngine.KeyCode.Keypad3 => "Num 3",
                UnityEngine.KeyCode.Keypad4 => "Num 4",
                UnityEngine.KeyCode.Keypad5 => "Num 5",
                UnityEngine.KeyCode.Keypad6 => "Num 6",
                UnityEngine.KeyCode.Keypad7 => "Num 7",
                UnityEngine.KeyCode.Keypad8 => "Num 8",
                UnityEngine.KeyCode.Keypad9 => "Num 9",
                UnityEngine.KeyCode.KeypadEnter => "Num Enter",
                UnityEngine.KeyCode.Mouse0 => "LMB",
                UnityEngine.KeyCode.Mouse1 => "RMB",
                UnityEngine.KeyCode.Mouse2 => "MMB",
                UnityEngine.KeyCode.Mouse3 => "Mouse4",
                UnityEngine.KeyCode.Mouse4 => "Mouse5",
                UnityEngine.KeyCode.Mouse5 => "Mouse6",
                UnityEngine.KeyCode.Mouse6 => "Mouse7",
                UnityEngine.KeyCode.LeftShift => "LShift",
                UnityEngine.KeyCode.RightShift => "RShift",
                UnityEngine.KeyCode.LeftControl => "LCtrl",
                UnityEngine.KeyCode.RightControl => "RCtrl",
                UnityEngine.KeyCode.LeftAlt => "LAlt",
                UnityEngine.KeyCode.RightAlt => "RAlt",
                UnityEngine.KeyCode.LeftCommand => "LCmd",
                UnityEngine.KeyCode.RightCommand => "RCmd",
                UnityEngine.KeyCode.Escape => "Esc",
                UnityEngine.KeyCode.Return => "Enter",
                UnityEngine.KeyCode.Backspace => "Bksp",
                UnityEngine.KeyCode.CapsLock => "Caps",
                UnityEngine.KeyCode.PageUp => "PgUp",
                UnityEngine.KeyCode.PageDown => "PgDn",
                UnityEngine.KeyCode.Insert => "Ins",
                UnityEngine.KeyCode.Delete => "Del",
                UnityEngine.KeyCode.UpArrow => "Up",
                UnityEngine.KeyCode.DownArrow => "Down",
                UnityEngine.KeyCode.LeftArrow => "Left",
                UnityEngine.KeyCode.RightArrow => "Right",
                UnityEngine.KeyCode.BackQuote => "`",
                UnityEngine.KeyCode.Minus => "-",
                UnityEngine.KeyCode.Equals => "=",
                UnityEngine.KeyCode.LeftBracket => "[",
                UnityEngine.KeyCode.RightBracket => "]",
                UnityEngine.KeyCode.Backslash => "\\",
                UnityEngine.KeyCode.Semicolon => ";",
                UnityEngine.KeyCode.Quote => "'",
                UnityEngine.KeyCode.Comma => ",",
                UnityEngine.KeyCode.Period => ".",
                UnityEngine.KeyCode.Slash => "/",
                _ => key.ToString()
            };
        }

        private static UnityEngine.KeyCode ParseKeyCode(string? raw, UnityEngine.KeyCode fallback)
        {
            return !string.IsNullOrWhiteSpace(raw) && Enum.TryParse(raw, ignoreCase: true, out UnityEngine.KeyCode parsed)
                ? parsed
                : fallback;
        }

        public static TttConfig Bind(ConfigFile config)
        {
            Instance = new TttConfig(config);
            TttEffectiveConfig.RefreshFromLocalConfig();
            return Instance;
        }
    }
}
