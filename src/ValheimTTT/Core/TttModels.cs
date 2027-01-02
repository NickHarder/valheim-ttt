using System;
using System.Collections.Generic;

namespace ValheimTTT.Core
{
    public static class TttRpcNames
    {
        public const string AssignRole = "TTT_AssignRole";
        public const string RoundState = "TTT_RoundState";
        public const string CreditUpdate = "TTT_CreditUpdate";
        public const string EnterSpectator = "TTT_EnterSpectator";
        public const string SpectatorTargets = "TTT_SpectatorTargets";
        public const string SearchCorpse = "TTT_SearchCorpse";
        public const string OpenCorpseUI = "TTT_OpenCorpseUI";
        public const string DnaPing = "TTT_DnaPing";
        public const string TraitorButtons = "TTT_TraitorButtons";
        public const string ActivateTraitorButton = "TTT_ActivateTraitorButton";
        public const string ShopPurchase = "TTT_ShopPurchase";
        public const string VoiceAuth = "TTT_VoiceAuth";
        public const string ClientChat = "TTT_ClientChat";
        public const string ReceiveChat = "TTT_ReceiveChat";
        public const string RoundSummary = "TTT_RoundSummary";
        public const string SampleDna = "TTT_SampleDna";
        public const string ToggleDisguiser = "TTT_ToggleDisguiser";
        public const string ActivateTester = "TTT_ActivateTester";
        public const string TesterResult = "TTT_TesterResult";
        public const string DefuseC4 = "TTT_DefuseC4";
        public const string HealStationUse = "TTT_HealStationUse";
        public const string GrantShopItem = "TTT_GrantShopItem";
        public const string VoiceDirectory = "TTT_VoiceDirectory";
        public const string DisguiserSync = "TTT_DisguiserSync";
        public const string DeployShopObject = "TTT_DeployShopObject";
        public const string SyncDeployedObject = "TTT_SyncDeployedObject";
        public const string ArenaSync = "TTT_ArenaSync";
        public const string RosterSync = "TTT_RosterSync";
        public const string RadarPing = "TTT_RadarPing";
        public const string MapVoteOptions = "TTT_MapVoteOptions";
        public const string CastMapVote = "TTT_CastMapVote";
        public const string ClientReportDeath = "TTT_ClientReportDeath";
        public const string CorpseBurned = "TTT_CorpseBurned";
        public const string CorpseTactical = "TTT_CorpseTactical";
        public const string SpecialGadget = "TTT_SpecialGadget";
        public const string TraitorHazardHints = "TTT_TraitorHazardHints";
        public const string TeleportToSpawn = "TTT_TeleportToSpawn";
        public const string FireBombDeploy = "TTT_FireBombDeploy";
        public const string AdminCommand = "TTT_AdminCommand";
        public const string PhantomHauntSync = "TTT_PhantomHauntSync";
        public const string PhantomRevive = "TTT_PhantomRevive";
        public const string ArenaEditorSync = "TTT_ArenaEditorSync";
        public const string MisfirePickupClaim = "TTT_MisfirePickupClaim";
        public const string ConfigSync = "TTT_ConfigSync";
        public const string MidRoundRespawn = "TTT_MidRoundRespawn";
        public const string ModeAuraSync = "TTT_ModeAuraSync";
        public const string ShardProgress = "TTT_ShardProgress";
        public const string BotSync = "TTT_BotSync";
        public const string BotHit = "TTT_BotHit";
        public const string QuickCallout = "TTT_QuickCallout";
        public const string ReceiveQuickCallout = "TTT_ReceiveQuickCallout";
        public const string ModeVote = "TTT_ModeVote";
        public const string WeaponPickup = "TTT_WeaponPickup";
        public const string StripWeapon = "TTT_StripWeapon";
        public const string SabotageSync = "TTT_SabotageSync";
        public const string SpiritEcho = "TTT_SpiritEcho";
        public const string WardPing = "TTT_WardPing";
        public const string RavenScoutSync = "TTT_RavenScoutSync";
        public const string BalanceSync = "TTT_BalanceSync";
    }

    public static class TttZdoKeys
    {
        public const string CorpseUid = "ttt_corpse_uid";
        public const string CorpseConfirmed = "ttt_id";
        public const string ConfirmedName = "ttt_id_name";
        public const string ConfirmedRole = "ttt_id_role";
        public const string ConfirmedCause = "ttt_id_cause";
        public const string ArenaPieceTag = "ttt_arena_piece";
        public const string RoundDynamicTag = "ttt_round_dyn";
        public const string ArenaTrapTag = "ttt_trap_tag";
    }

    public static class TttShopItemIds
    {
        public const string BodyArmor = "TTT_BodyArmor";
        public const string AssassinDagger = "TTT_AssassinDagger";
        public const string SilencedBow = "TTT_SilencedBow";
        public const string RunicC4 = "TTT_RunicC4";
        public const string Disguiser = "TTT_Disguiser";
        public const string DnaScanner = "TTT_DnaScanner";
        public const string HealingStation = "TTT_HealingStation";
        public const string Binoculars = "TTT_Binoculars";
        public const string Radar = "TTT_Radar";
        public const string FlareGun = "TTT_FlareGun";
        public const string Defuser = "TTT_Defuser";
        public const string Decoy = "TTT_Decoy";
        public const string Teleporter = "TTT_Teleporter";
        public const string MisfireCrossbow = "TTT_MisfireCrossbow";
        public const string CorpseBag = "TTT_CorpseBag";
        public const string CorpseMine = "TTT_CorpseMine";
        public const string Harpoon = "TTT_Harpoon";
        public const string GoldenCrossbow = "TTT_GoldenCrossbow";
        public const string FrostCrossbow = "TTT_FrostCrossbow";
        public const string EclipseBlackout = "TTT_EclipseBlackout";
        public const string WardStone = "TTT_WardStone";
        public const string PoisonedMead = "TTT_PoisonedMead";
        public const string OdinRavenHorn = "TTT_OdinRavenHorn";
        public const string PocketPortal = "TTT_PocketPortal";
        public const string TarFlask = "TTT_TarFlask";
        public const string FramingVial = "TTT_FramingVial";
    }

    public static class TttWeaponIds
    {
        public const string Crowbar = "TTT_Crowbar";
        public const string Arbalest = "TTT_Arbalest";
        public const string HuntsmanBow = "TTT_HuntsmanBow";
        public const string DvergrRepeater = "TTT_DvergrRepeater";
        public const string SkirmishSpear = "TTT_SkirmishSpear";
        public const string ThrowingKnives = "TTT_ThrowingKnives";
        public const string SmokeBomb = "TTT_SmokeBomb";
        public const string FireBomb = "TTT_FireBomb";
        public const string Blunderbuss = "TTT_Blunderbuss";
        public const string Battleaxe = "TTT_Battleaxe";
        public const string Discombobulator = "TTT_Discombobulator";
        public const string FrostCrossbow = "TTT_FrostCrossbow";
        public const string DraugrClaws = "TTT_DraugrClaws";
        public const string MurderKnife = "TTT_MurderKnife";
        public const string MurderCrossbow = "TTT_MurderCrossbow";
        public const string InstagibCrossbow = "TTT_InstagibCrossbow";
        public const string RuneShard = "TTT_RuneShard";
    }

    public static class TttConstants
    {
        public const string PluginGuid = "com.valheimttt.mod";
        public const string PluginName = "ValheimTTT";
        public const string PluginVersion = "3.6.0";
        public const float DefaultArenaCenterX = -4096f;
        public const float DefaultArenaCenterZ = -4096f;
        public const float ArenaElevationY = 5600f;
        public const float HoldingRoomOffsetX = 9600f;
        public const float HoldingRoomOffsetZ = 9600f;
        public const float HoldingRoomY = 5200f;
        public const float NormalizedMaxHp = 100f;
        public const float NormalizedMaxStamina = 100f;
        public const float BodyArmorValue = 20f;
        public const float HeadshotRadiusMeters = 0.28f;
        public const float HeadshotMultiplier = 2.0f;
        public const float BackstabDotThreshold = -0.35f;
        public const float BackstabDamage = 999f;
        public const float VoiceProximityMeters = 30.0f;
        public const int VoiceSampleRate = 48000;
        public const int VoiceFrameSamples = 960;
        public const int VoiceBitrateBps = 24000;
        public const float NameplateMaxDistance = 10.0f;
        public const float VoidKillPlaneOffset = 45.0f;
        public const float MaxInteractionDistanceMeters = 5.5f;
        public const float RadarIntervalSeconds = 30.0f;
        public const float NameplateMinAimDot = 0.985f;
    }

    public sealed class PlayerSessionState
    {
        public ulong SteamId { get; set; }
        public long PeerId { get; set; }
        public string PlayerName { get; set; } = string.Empty;
        public TttRole Role { get; set; }
        public bool IsAlive { get; set; }
        public bool CorpseConfirmed { get; set; }
        public int Credits { get; set; }
        public int Karma { get; set; } = 1000;
        public float ShadowHp { get; set; } = TttConstants.NormalizedMaxHp;
        public float ShadowArmor { get; set; }
        public bool DisguiserActive { get; set; }
        public int RecentTraitorCount { get; set; }
        public int RecentDetectiveCount { get; set; }
        public float LastX { get; set; }
        public float LastY { get; set; }
        public float LastZ { get; set; }
        public uint VoiceSpeakerId { get; set; }
        public ulong VoiceSessionToken { get; set; }
        public bool HasDisguiser { get; set; }
        public bool HasRadar { get; set; }
        public bool HasBodyArmor { get; set; }
        public bool HasAssassinDagger { get; set; }
        public bool HasDnaScanner { get; set; }
        public bool HasDefuser { get; set; }
        public bool HasFlareGun { get; set; }
        public int TeleporterCharges { get; set; }
        public bool HasTeleportMark { get; set; }
        public float TeleportMarkX { get; set; }
        public float TeleportMarkY { get; set; }
        public float TeleportMarkZ { get; set; }
        public int ActiveDecoyUid { get; set; }
        public float NextRadarPingWorldTime { get; set; }
        public ulong LastDamagedBySteamId { get; set; }
        public float LastDamagedWorldTime { get; set; }
        public string LastDamagedWeapon { get; set; } = string.Empty;
        public float LastSafeArenaX { get; set; }
        public float LastSafeArenaY { get; set; }
        public float LastSafeArenaZ { get; set; }
        public float FriendlyDamageDealt { get; set; }
        public int EnemyKills { get; set; }
        public int CorpsesIdentified { get; set; }
        public bool HasMisfireCrossbow { get; set; }
        public ulong HoldingRiggedArbalestFromTraitor { get; set; }
        public bool HasCorpseBag { get; set; }
        public int BaggedCorpseUid { get; set; }
        public bool HasCorpseMine { get; set; }
        public bool HasHarpoon { get; set; }
        public bool HasGoldenCrossbow { get; set; }
        public bool HasBinoculars { get; set; }
        public bool IsBot { get; set; }
        public ulong HauntedByPhantomSteamId { get; set; }
        public ulong HauntingKillerSteamId { get; set; }
        public bool IsInArenaEditMode { get; set; }
        public int CollectedShards { get; set; }
        public float MurderPenaltyUntilWorldTime { get; set; }
        public bool HasFrostCrossbow { get; set; }
        public int FrostCrossbowShotsRemaining { get; set; }
        public float LastCrowbarShoveWorldTime { get; set; }
        public string LastEquippedWeaponName { get; set; } = string.Empty;
        public bool HasRangedWeapon { get; set; }
        public bool HasHeavyMeleeWeapon { get; set; }
        public int FireBombCharges { get; set; }
        public int DiscombobulatorCharges { get; set; }
        public float LastFireBombDeployTime { get; set; } = -999f;
        public float HunterDaggerReadyAt { get; set; }
        public float HunterSmokeNextAt { get; set; }
        public float CryoSlowUntil { get; set; }
        public bool HasDrunkBanquetMead { get; set; }
        public ulong PoisonedByMeadBrewerSteamId { get; set; }
        public string PoisonedByMeadBrewerName { get; set; } = string.Empty;
        public float MeadPoisonActivateWorldTime { get; set; }
        public float MeadPoisonEndWorldTime { get; set; }
        public float NextMeadPoisonTickWorldTime { get; set; }
        public int RavenHornUsesRemaining { get; set; }
        public float RavenScoutActiveUntilWorldTime { get; set; }
        public float RavenHornCooldownUntilWorldTime { get; set; }
        public bool HasPocketPortal { get; set; }
        public int PocketPortalAnchorsPlaced { get; set; }
        public bool HasTarFlask { get; set; }
        public bool HasFramingVial { get; set; }

        public void ResetRoundCapabilities()
        {
            HasRangedWeapon = false;
            HasHeavyMeleeWeapon = false;
            FireBombCharges = 0;
            DiscombobulatorCharges = 0;
            LastFireBombDeployTime = -999f;
            HunterDaggerReadyAt = 0f;
            HunterSmokeNextAt = 0f;
            CryoSlowUntil = 0f;
            HasDrunkBanquetMead = false;
            PoisonedByMeadBrewerSteamId = 0UL;
            PoisonedByMeadBrewerName = string.Empty;
            MeadPoisonActivateWorldTime = 0f;
            MeadPoisonEndWorldTime = 0f;
            NextMeadPoisonTickWorldTime = 0f;
            RavenHornUsesRemaining = 0;
            RavenScoutActiveUntilWorldTime = 0f;
            RavenHornCooldownUntilWorldTime = 0f;
            HasPocketPortal = false;
            PocketPortalAnchorsPlaced = 0;
            HasTarFlask = false;
            HasFramingVial = false;
        }
    }

    public sealed class RoleAssignmentPacket
    {
        public int RoundId { get; set; }
        public TttRole Role { get; set; }
        public int Credits { get; set; }
        public ulong[] FellowTraitorSteamIds { get; set; } = Array.Empty<ulong>();
        public ulong[] DetectiveSteamIds { get; set; } = Array.Empty<ulong>();
        public bool HasGlitchWarning { get; set; }
    }

    public sealed class ArenaEditorStatePacket
    {
        public bool Active { get; set; }
        public string ArenaName { get; set; } = string.Empty;
        public float CenterX { get; set; }
        public float ElevationY { get; set; }
        public float CenterZ { get; set; }
        public string StatusMessage { get; set; } = string.Empty;
    }

    public sealed class RoundStatePacket
    {
        public int RoundId { get; set; }
        public RoundPhase Phase { get; set; }
        public float RemainingSeconds { get; set; }
        public bool IsHaste { get; set; }
        public float HasteAddedSeconds { get; set; }
        public bool LocalIsDead { get; set; }
        public TttGameMode ActiveMode { get; set; } = TttGameMode.ClassicTtt;
        public RoundMutator ActiveMutators { get; set; } = RoundMutator.None;
    }

    public sealed class CorpseMetadata
    {
        public int CorpseUid { get; set; }
        public ulong VictimSteamId { get; set; }
        public string VictimName { get; set; } = string.Empty;
        public TttRole VictimRole { get; set; }
        public ulong KillerSteamId { get; set; }
        public string WeaponName { get; set; } = string.Empty;
        public float DeathWorldTime { get; set; }
        public float TimeSinceDeathSeconds { get; set; }
        public float KillDistanceMeters { get; set; }
        public float DnaExpireWorldTime { get; set; }
        public string LastWords { get; set; } = string.Empty;
        public bool IsPubliclyConfirmed { get; set; }
        public float PosX { get; set; }
        public float PosY { get; set; }
        public float PosZ { get; set; }
        public int NearbyLivingWitnessCountAtDeath { get; set; } = -1;
    }

    public sealed class SabotageSyncPacket
    {
        public bool EclipseActive { get; set; }
        public float RemainingSeconds { get; set; }
        public string TriggeredByLabel { get; set; } = string.Empty;
        public bool CinderStormActive { get; set; }
        public float CinderStormRemainingSeconds { get; set; }
        public bool RavenFogActive { get; set; }
        public float RavenFogRemainingSeconds { get; set; }
    }

    public sealed class WardPingPacket
    {
        public int WardUid { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public string Reason { get; set; } = string.Empty;
    }

    public sealed class SpiritEchoEntry
    {
        public int CorpseUid { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public int NearbyLivingWitnessCount { get; set; }
    }

    public sealed class DnaSampleRecord
    {
        public int CorpseUid { get; set; }
        public ulong DetectiveSteamId { get; set; }
        public ulong KillerSteamId { get; set; }
        public float ExpireWorldTime { get; set; }
        public float NextPingTime { get; set; }
    }

    public sealed class TraitorButtonDef
    {
        public int ButtonId { get; set; }
        public string Label { get; set; } = string.Empty;
        public TraitorButtonAction Action { get; set; }
        public float PosX { get; set; }
        public float PosY { get; set; }
        public float PosZ { get; set; }
        public float CooldownSeconds { get; set; }
        public float NextReadyWorldTime { get; set; }
        public float ActivationRange { get; set; } = 3.5f;
        public string TargetTag { get; set; } = string.Empty;
    }

    public sealed class TraitorButtonClientView
    {
        public int ButtonId { get; set; }
        public string Label { get; set; } = string.Empty;
        public float PosX { get; set; }
        public float PosY { get; set; }
        public float PosZ { get; set; }
        public float CooldownRemaining { get; set; }
        public bool Usable { get; set; }
    }

    public sealed class ShopItemDef
    {
        public string ItemId { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string PrefabName { get; set; } = string.Empty;
        public int CreditCost { get; set; }
        public ShopRoleRestriction Restriction { get; set; }
        public int MaxPerRound { get; set; } = 1;
        public bool IsPassiveFlag { get; set; }
    }

    public sealed class SpectatorTargetInfo
    {
        public ulong SteamId { get; set; }
        public string Name { get; set; } = string.Empty;
        public float PosX { get; set; }
        public float PosY { get; set; }
        public float PosZ { get; set; }
        public HealthBracket HealthBracket { get; set; }
        public TttRole KnownRole { get; set; }
    }

    public sealed class RoundSummaryEntry
    {
        public ulong SteamId { get; set; }
        public string Name { get; set; } = string.Empty;
        public TttRole Role { get; set; }
        public bool Survived { get; set; }
        public int Kills { get; set; }
        public int KarmaBefore { get; set; }
        public int KarmaAfter { get; set; }
    }

    public sealed class RoundSummaryData
    {
        public int RoundId { get; set; }
        public WinningTeam Winner { get; set; }
        public string WinReason { get; set; } = string.Empty;
        public List<RoundSummaryEntry> Players { get; set; } = new List<RoundSummaryEntry>();
        public List<string> KillTimeline { get; set; } = new List<string>();
        public List<AccoladeEntry> Accolades { get; set; } = new List<AccoladeEntry>();
        public string NextArenaName { get; set; } = string.Empty;
        public TttGameMode ActiveMode { get; set; } = TttGameMode.ClassicTtt;
        public RoundMutator ActiveMutators { get; set; } = RoundMutator.None;
        public string PresetLabel { get; set; } = "Classic";
        public List<string> ModeVoteCandidates { get; set; } = new List<string>();
        public int[] ModeVoteTallies { get; set; } = Array.Empty<int>();
    }

    public sealed class ArenaSyncPacket
    {
        public string ArenaName { get; set; } = "FjordKeep";
        public float CenterX { get; set; }
        public float ElevationY { get; set; } = TttConstants.ArenaElevationY;
        public float CenterZ { get; set; }
        public int RoundOnArena { get; set; } = 1;
        public int MaxRoundsPerArena { get; set; } = 4;
        public TttGameMode ActiveMode { get; set; } = TttGameMode.ClassicTtt;
        public RoundMutator ActiveMutators { get; set; } = RoundMutator.None;
        public string PresetLabel { get; set; } = "Classic";
        public float BoundaryRadius { get; set; }
        public List<string> ModeVoteCandidates { get; set; } = new List<string>();
        public int[] ModeVoteTallies { get; set; } = Array.Empty<int>();
    }

    public sealed class RadarBlipInfo
    {
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public byte RoleHint { get; set; }
    }

    public sealed class AccoladeEntry
    {
        public string Title { get; set; } = string.Empty;
        public string WinnerName { get; set; } = string.Empty;
        public string Detail { get; set; } = string.Empty;
    }

    public sealed class MapVoteStatePacket
    {
        public string[] CandidateArenas { get; set; } = Array.Empty<string>();
        public int[] VoteCounts { get; set; } = Array.Empty<int>();
        public string WinningArena { get; set; } = string.Empty;
    }

    public sealed class ScoreboardPlayerView
    {
        public ulong SteamId { get; set; }
        public string Name { get; set; } = string.Empty;
        public PlayerLifeStatus Status { get; set; }
        public TttRole RevealedRole { get; set; }
        public int Karma { get; set; }
        public bool IsDetective { get; set; }
    }

    public sealed class ShopItemOverrideEntry
    {
        public string ItemId { get; set; } = string.Empty;
        public bool Enabled { get; set; } = true;
        public int CreditCost { get; set; } = -1;
        public int MaxPerRound { get; set; } = -1;
    }

    public sealed class TttConfigSnapshotPacket
    {
        public uint Revision { get; set; }
        public bool ServerEnabled { get; set; } = true;
        public string PresetLabel { get; set; } = "Classic";
        public int MinPlayers { get; set; } = 4;
        public float PrepSeconds { get; set; } = 30f;
        public float RoundSeconds { get; set; } = 300f;
        public float PostSeconds { get; set; } = 15f;
        public bool HasteEnabled { get; set; } = true;
        public bool PostRoundPvpEnabled { get; set; }
        public float ProximityMaxMeters { get; set; } = TttConstants.VoiceProximityMeters;
        public bool TraitorRadioEnabled { get; set; } = true;
        public bool PrepAllTalkEnabled { get; set; }
        public float RadarIntervalSeconds { get; set; } = TttConstants.RadarIntervalSeconds;
        public float C4FuseMinSeconds { get; set; } = 30f;
        public float C4FuseMaxSeconds { get; set; } = 60f;
        public float HealingStationPoolHp { get; set; } = 200f;
        public float HealingStationTickHp { get; set; } = 10f;
        public float NameplateMaxDistance { get; set; } = TttConstants.NameplateMaxDistance;
        public float NameplateMinAimDot { get; set; } = TttConstants.NameplateMinAimDot;
        public bool DetectiveHaloEnabled { get; set; } = true;
        public CorpseConfirmMode CorpseConfirmMode { get; set; } = ValheimTTT.Core.CorpseConfirmMode.Anyone;
        public bool ExtraRolesEnabled { get; set; }
        public int StartingKarma { get; set; } = 1000;
        public float WeaponDamageMultiplier { get; set; } = 1.0f;
        public float HeadshotMultiplier { get; set; } = TttConstants.HeadshotMultiplier;
        public float BodyArmorValue { get; set; } = TttConstants.BodyArmorValue;
        public TttGameMode DefaultGameMode { get; set; } = TttGameMode.ClassicTtt;
        public List<ShopItemOverrideEntry> ShopOverrides { get; set; } = new List<ShopItemOverrideEntry>();
        public string AllowedGameModesCsv { get; set; } = "ClassicTtt,Murder,Infection,Hunter,Duel,JackalHunt";
        public bool EnableModeVote { get; set; }
        public TttGameMode ActiveGameMode { get; set; } = TttGameMode.ClassicTtt;
        public RoundMutator ActiveMutator { get; set; } = RoundMutator.None;
        public string ActiveArenaName { get; set; } = "FjordKeep";
        public int BotCount { get; set; }
        public bool EnableRoleJester { get; set; } = true;
        public bool EnableRoleGlitch { get; set; } = true;
        public bool EnableRolePhantom { get; set; } = true;
        public bool EnableRoleSwapper { get; set; } = true;
        public bool EnableRoleDeputy { get; set; } = true;
        public bool EnableRoleMedium { get; set; } = true;
        public bool EnableRoleJackal { get; set; }
        public bool EnableSabotageEvents { get; set; } = true;
        public float EclipseDurationSeconds { get; set; } = 20f;
        public float EclipseCooldownSeconds { get; set; } = 60f;
        public bool EnableMeadHallFeast { get; set; } = true;
        public bool RoundPaused { get; set; }
        public float TraitorRatio { get; set; } = 0.25f;
        public int TraitorStartingCredits { get; set; } = 2;
        public int DetectiveStartingCredits { get; set; } = 1;
        public bool BotCombatInClassic { get; set; }
        public bool SpectatorsSeeAllRoles { get; set; }
        public string ServerProfileNamesCsv { get; set; } = string.Empty;
    }

    public sealed class MidRoundRespawnPacket
    {
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Yaw { get; set; }
        public float Hp { get; set; } = TttConstants.NormalizedMaxHp;
        public bool ResetLoadout { get; set; }
        public string StarterWeaponPrefab { get; set; } = string.Empty;
        public TttRole NewRole { get; set; } = TttRole.None;
    }

    public sealed class ModeAuraSyncPacket
    {
        public ulong[] InfectedSteamIds { get; set; } = Array.Empty<ulong>();
        public ulong[] CloakedHunterSteamIds { get; set; } = Array.Empty<ulong>();
    }

    public sealed class ShardProgressPacket
    {
        public int Collected { get; set; }
        public int Required { get; set; } = 5;
        public float BlindRemainingSeconds { get; set; }
    }

    public sealed class BotSyncEntry
    {
        public ulong SteamId { get; set; }
        public int BotIndex { get; set; }
        public string Name { get; set; } = string.Empty;
        public float PosX { get; set; }
        public float PosY { get; set; }
        public float PosZ { get; set; }
        public float Yaw { get; set; }
        public bool IsMoving { get; set; }
        public bool IsAlive { get; set; }
        public string WeaponPrefab { get; set; } = string.Empty;
        public bool IsCryoSlowed { get; set; }
        public byte AttackPulse { get; set; }
        public byte HurtPulse { get; set; }
        public bool IsDraugrThrall { get; set; }
        public byte EmoteCode { get; set; }
        public byte HealthBracket { get; set; }
    }

    public sealed class BotHitRequestPacket
    {
        public ulong BotSteamId { get; set; }
        public float RawDamage { get; set; }
        public bool IsRanged { get; set; }
        public float OriginX { get; set; }
        public float OriginY { get; set; }
        public float OriginZ { get; set; }
        public float DirX { get; set; }
        public float DirY { get; set; }
        public float DirZ { get; set; }
        public float HitX { get; set; }
        public float HitY { get; set; }
        public float HitZ { get; set; }
        public string WeaponName { get; set; } = string.Empty;
    }

    public sealed class QuickCalloutPacket
    {
        public ulong SenderSteamId { get; set; }
        public string SenderName { get; set; } = string.Empty;
        public int CalloutId { get; set; }
        public string TargetName { get; set; } = string.Empty;
        public string FormattedMessage { get; set; } = string.Empty;
        public float PosX { get; set; }
        public float PosY { get; set; }
        public float PosZ { get; set; }
        public bool IsTeamRadio { get; set; }
    }
}
