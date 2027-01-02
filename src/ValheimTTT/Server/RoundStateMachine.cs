using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using UnityEngine;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;

namespace ValheimTTT.Server
{
    public sealed class RoundStateMachine
    {
        private const float StateSyncIntervalSeconds = 1.0f;
        private const float SpectatorSyncIntervalSeconds = 0.25f;
        private const float LastWordsExpirySeconds = 10.0f;
        private const float DisconnectAttributionWindowSeconds = 8.0f;
        private const float VoidAttributionWindowSeconds = 6.0f;
        public const float BinocularsInspectRangeMeters = 26.0f;
        public const float CorpseDragMaxRangeMeters = 4.5f;
        public const float CorpseBagAndMineMaxRangeMeters = 4.5f;
        public const float FlareBurnMaxRangeMeters = 15.0f;
        private const float CorpseMineBlastRadiusMeters = 5.0f;
        private const float CorpseMineBlastDamage = 140f;
        private const float VoidRespawnCooldownSeconds = 1.5f;
        private const float DisguiserProximitySyncMeters = 16.0f;
        private const float PeerDirectorySyncIntervalSeconds = 0.10f;
        private const float SyntheticUpgradeCheckIntervalSeconds = 1.0f;
        private const float DisguiserToggleCooldownSeconds = 0.35f;
        private const float SearchCorpseCooldownSeconds = 0.20f;
        private const float CorpseTacticalCooldownSeconds = 0.10f;
        private const float MeadPoisonTickIntervalSeconds = 1.0f;
        private const float CinderStormTickIntervalSeconds = 1.0f;
        private const float CinderStormNonLethalFloorHp = 10.0f;
        private const float FireBombTickIntervalSeconds = 0.5f;
        private const float FireBombDurationSeconds = 7.0f;
        private const float FireBombDamagePerTick = 7.5f;
        private const float FireBombRadiusMeters = 4.0f;
        private const float FireBombMaxDeployRangeMeters = 60.0f;
        private const float FireBombDeployCooldownSeconds = 1.2f;
        private const int MaxActiveFireZones = 16;
        private const float DuelRoundSeconds = 90.0f;
        private const float InfectionSurvivorRespawnDelaySeconds = 3.0f;
        private const float InfectionInfectedRespawnDelaySeconds = 4.5f;
        private const float MurderPenaltyDurationSeconds = 10.0f;
        private const int MurderShardsRequired = 5;
        private const float MurderCrossbowDropOffsetMeters = 2.2f;
        public const float HunterDaggerRechargeSeconds = 6.0f;
        public const float HunterSmokeReplenishSeconds = 25.0f;
        public const int HunterMaxSmokeBombs = 2;
        private const float QuickCalloutCooldownSeconds = 2.0f;
        private const float QuickCalloutRangeMeters = 28.0f;
        private const ulong SyntheticIdBit = 0x8000_0000_0000_0000UL;

        private sealed class ServerFireZone
        {
            public ulong OwnerSteamId;
            public float X;
            public float Y;
            public float Z;
            public float NextTickWorldTime;
            public float ExpireWorldTime;
        }

        private sealed class PendingMidRoundRespawn
        {
            public ulong SteamId;
            public float RespawnAtWorldTime;
            public float Hp = TttConstants.NormalizedMaxHp;
            public TttRole NewRole = TttRole.None;
            public bool ResetLoadout;
            public string StarterWeaponPrefab = string.Empty;
            public bool RemoveVictimCorpse = true;
            public bool ChooseFarthestFromSurvivors = true;
        }

        public sealed class ServerSettings
        {
            public bool Enabled { get; set; } = true;
            public int MinPlayers { get; set; } = 4;
            public float PrepSeconds { get; set; } = 30f;
            public float RoundSeconds { get; set; } = 300f;
            public float PostSeconds { get; set; } = 15f;
            public bool HasteEnabled { get; set; } = true;
            public float HasteStartingSeconds { get; set; } = 150f;
            public float HasteSecondsPerKill { get; set; } = 30f;
            public float HasteMaxSeconds { get; set; } = 300f;
            public bool PostRoundPvpEnabled { get; set; } = false;
            public bool EnableWaitWarmupDuels { get; set; } = false;
            public TttGameMode DefaultGameMode { get; set; } = TttGameMode.ClassicTtt;
            public string AllowedGameModes { get; set; } = "ClassicTtt,Murder,Infection,Hunter,Duel,JackalHunt";
            public int ChaosRoundInterval { get; set; } = 0;
            public string AllowedMutators { get; set; } =
                "GoldenCrossbowsOnly,LowGravityValkyrieLeap,NiflheimDenseMist,DoubleTraitorsParanoia,SpeedHaste,AshlandsCinderStorm,ForsakenEikthyrRush,DraugrValkyriePact";
            public bool EnableModeVote { get; set; } = false;
            public float TraitorRatio { get; set; } = 0.25f;
            public float DetectiveRatio { get; set; } = 0.13f;
            public int MinPlayersForDetective { get; set; } = 8;
            public int MinDetectiveKarma { get; set; } = 600;
            public bool SpectatorsSeeAllRoles { get; set; } = false;
            public bool EnableExtraRoles { get; set; } = false;
            public int MinPlayersForExtraRole { get; set; } = 7;
            public float ExtraRoleChance { get; set; } = 1.0f;
            public bool EnableRoleJester { get; set; } = true;
            public bool EnableRoleGlitch { get; set; } = true;
            public bool EnableRolePhantom { get; set; } = true;
            public bool EnableRoleSwapper { get; set; } = true;
            public bool EnableRoleDeputy { get; set; } = true;
            public bool EnableRoleMedium { get; set; } = true;
            public bool EnableRoleJackal { get; set; } = false;
            public bool EnableSabotageEvents { get; set; } = true;
            public float EclipseDurationSeconds { get; set; } = 20f;
            public float EclipseCooldownSeconds { get; set; } = 60f;
            public CorpseConfirmMode CorpseConfirmMode { get; set; } = CorpseConfirmMode.Anyone;
            public bool DetectiveHaloEnabled { get; set; } = true;
            public bool DetectiveFreeArmor { get; set; } = false;
            public float DnaBaseSeconds { get; set; } = 120f;
            public float DnaDecayPerMeter { get; set; } = 2.5f;
            public float DnaMinFloorSeconds { get; set; } = 30f;
            public int TraitorStartingCredits { get; set; } = 2;
            public int DetectiveStartingCredits { get; set; } = 1;
            public int TraitorMilestoneCredits { get; set; } = 1;
            public int TraitorKillDetectiveCredits { get; set; } = 0;
            public int DetectiveConfirmTraitorCredits { get; set; } = 1;
            public int StartingKarma { get; set; } = 1000;
            public int MinKarma { get; set; } = 100;
            public bool PersistKarmaJson { get; set; } = true;
            public bool KarmaAutoKickEnabled { get; set; } = false;
            public int KarmaKickThreshold { get; set; } = 250;
            public bool KarmaDamageScalingEnabled { get; set; } = true;
            public float KarmaMinDamageMultiplier { get; set; } = 0.50f;
            public int KarmaTeamKillPenalty { get; set; } = 150;
            public int KarmaEnemyKillReward { get; set; } = 35;
            public int KarmaCleanRoundBonus { get; set; } = 10;
            public float WeaponDamageMultiplier { get; set; } = 1.0f;
            public float HeadshotMultiplier { get; set; } = TttConstants.HeadshotMultiplier;
            public float BodyArmorValue { get; set; } = TttConstants.BodyArmorValue;
            public float C4FuseMinSeconds { get; set; } = 30f;
            public float C4FuseMaxSeconds { get; set; } = 60f;
            public float RadarIntervalSeconds { get; set; } = TttConstants.RadarIntervalSeconds;
            public float HealingStationPoolHp { get; set; } = 200f;
            public float HealingStationTickHp { get; set; } = 10f;
            public float NameplateMaxDistance { get; set; } = TttConstants.NameplateMaxDistance;
            public float NameplateMinAimDot { get; set; } = TttConstants.NameplateMinAimDot;
            public string ShopOverridesCsv { get; set; } = string.Empty;
            public ushort VoiceUdpPort { get; set; } = 2458;
            public float ProximityMaxMeters { get; set; } = TttConstants.VoiceProximityMeters;
            public bool TraitorRadioEnabled { get; set; } = true;
            public bool PrepAllTalkEnabled { get; set; } = false;
            public string VoicePublicHost { get; set; } = string.Empty;
            public int VoicePublicPort { get; set; } = 0;
            public string ActiveArenaName { get; set; } = "FjordKeep";
            public string ArenaPlacementMode { get; set; } = "Grounded";
            public float OpenWorldBoundaryRadius { get; set; } = 65f;
            public float ActiveOpenWorldRadius { get; set; } = 0f;
            public float ArenaCenterX { get; set; } = TttConstants.DefaultArenaCenterX;
            public float ArenaCenterZ { get; set; } = TttConstants.DefaultArenaCenterZ;
            public float ArenaElevationY { get; set; } = TttConstants.ArenaElevationY;
            public string ArenaRotation { get; set; } = "FjordKeep,MeadhallVillage,DvergrExcavation,DrakkarSkyFleet,AshlandsCitadel,MistlandsSanctum";
            public int RoundsPerArena { get; set; } = 4;
            public bool EnableMapVote { get; set; } = true;
            public bool EnableMeadHallFeast { get; set; } = true;
            public bool BotCombatInClassic { get; set; } = false;
            public float BotMoveSpeed { get; set; } = 3.4f;
        }

        public static RoundStateMachine Instance { get; } = new RoundStateMachine(isSingleton: true);

        private readonly Dictionary<ulong, PlayerSessionState> _sessions = new Dictionary<ulong, PlayerSessionState>();
        private readonly Dictionary<long, ulong> _peerToSteam = new Dictionary<long, ulong>();
        private readonly Dictionary<int, CorpseMetadata> _corpses = new Dictionary<int, CorpseMetadata>();
        private readonly HashSet<int> _voidDisposedCorpses = new HashSet<int>();
        private readonly Dictionary<int, CorpseMetadata> _baggedCorpses = new Dictionary<int, CorpseMetadata>();
        private readonly Dictionary<int, ulong> _trappedCorpses = new Dictionary<int, ulong>();
        private readonly Dictionary<ulong, float> _lastQuickCalloutTime = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, float> _lastDisguiserToggleTime = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, float> _lastSearchCorpseTime = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, float> _lastCorpseTacticalTime = new Dictionary<ulong, float>();
        private readonly HashSet<ulong> _meadPoisonWarningSent = new HashSet<ulong>();
        private readonly List<ulong> _meadPoisonScratch = new List<ulong>(16);
        private readonly List<int> _corpseRiseScratch = new List<int>(8);
        private readonly List<(long PeerId, QuickCalloutPacket Packet)> _lastQuickCalloutsSentForTest =
            new List<(long, QuickCalloutPacket)>();
        private readonly Dictionary<ulong, (int Uid, float X, float Y, float Z)> _activeDecoys =
            new Dictionary<ulong, (int Uid, float X, float Y, float Z)>();
        private readonly HashSet<int> _riggedWeaponUids = new HashSet<int>();
        private readonly Dictionary<ulong, int> _roundKills = new Dictionary<ulong, int>();
        private readonly Dictionary<ulong, int> _karmaBeforeRound = new Dictionary<ulong, int>();
        private readonly HashSet<ulong> _friendlyFireOffenders = new HashSet<ulong>();
        private readonly HashSet<ulong> _casualtyInnocentSteamIds = new HashSet<ulong>();
        private readonly Dictionary<ulong, (string Text, float WorldTime)> _lastWords =
            new Dictionary<ulong, (string Text, float WorldTime)>();
        private readonly Dictionary<ulong, float> _voidRespawnNextAllowed = new Dictionary<ulong, float>();
        private readonly Dictionary<string, OpenTrapdoorZone> _openTrapdoors =
            new Dictionary<string, OpenTrapdoorZone>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<ulong, float> _lastBoundaryWarnTime = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, float> _lastBoundarySnapbackTime = new Dictionary<ulong, float>();
        private readonly List<string> _killTimeline = new List<string>();

        private sealed class OpenTrapdoorZone
        {
            public string Tag = string.Empty;
            public float MinX;
            public float MaxX;
            public float TrapY;
            public float MinZ;
            public float MaxZ;
            public float CloseAtWorldTime;
            public ulong ActivatorSteamId;
            public string Label = "Trapdoor Shaft";
        }

        public event Action<ulong, float, float, float>? OnServerBoundarySnapbackRequested;

        public void RegisterOpenTrapdoor(
            string trapTag,
            float minX,
            float maxX,
            float trapY,
            float minZ,
            float maxZ,
            float closeAtWorldTime,
            ulong activatorSteamId,
            string label = "Trapdoor Shaft")
        {
            if (string.IsNullOrWhiteSpace(trapTag))
            {
                return;
            }

            _openTrapdoors[trapTag.Trim()] = new OpenTrapdoorZone
            {
                Tag = trapTag.Trim(),
                MinX = Math.Min(minX, maxX),
                MaxX = Math.Max(minX, maxX),
                TrapY = trapY,
                MinZ = Math.Min(minZ, maxZ),
                MaxZ = Math.Max(minZ, maxZ),
                CloseAtWorldTime = closeAtWorldTime,
                ActivatorSteamId = activatorSteamId,
                Label = string.IsNullOrWhiteSpace(label) ? "Trapdoor Shaft" : label.Trim()
            };
        }

        public void CloseOpenTrapdoor(string? trapTag)
        {
            if (string.IsNullOrWhiteSpace(trapTag)) return;
            _openTrapdoors.Remove(trapTag!.Trim());
        }

        public void ClearOpenTrapdoors()
        {
            _openTrapdoors.Clear();
        }
        private readonly List<RoundSummaryEntry> _disconnectedRoundEntries = new List<RoundSummaryEntry>();
        private readonly List<ServerFireZone> _serverFireZones = new List<ServerFireZone>();
        private readonly List<PendingMidRoundRespawn> _pendingMidRoundRespawns = new List<PendingMidRoundRespawn>();
        private readonly HashSet<ulong> _armedMurderBystanders = new HashSet<ulong>();
        private readonly List<ulong> _hazardVictimScratch = new List<ulong>(16);
        private readonly Dictionary<long, string> _activePeersScratch = new Dictionary<long, string>(16);
        private readonly List<ulong> _toRemoveScratch = new List<ulong>(16);
        private readonly Dictionary<long, string> _peerNameCache = new Dictionary<long, string>(16);
        private readonly Dictionary<long, string> _peerSanitizedNameCache = new Dictionary<long, string>(16);
        private readonly List<(uint SpeakerId, ulong SteamId)> _voiceDirectoryScratch = new List<(uint, ulong)>(16);
        private readonly Dictionary<ulong, RoleAssignmentPacket> _lastRolePackets = new Dictionary<ulong, RoleAssignmentPacket>();
        private readonly Dictionary<ulong, MidRoundRespawnPacket> _lastMidRoundRespawnsForTest = new Dictionary<ulong, MidRoundRespawnPacket>();
        private readonly Dictionary<ulong, ShardProgressPacket> _lastShardProgressForTest = new Dictionary<ulong, ShardProgressPacket>();
        private readonly Dictionary<ulong, List<string>> _grantedItemsForTest = new Dictionary<ulong, List<string>>();
        private readonly Dictionary<ulong, List<SpiritEchoEntry>> _lastSpiritEchoesForTest = new Dictionary<ulong, List<SpiritEchoEntry>>();
        private SabotageSyncPacket _lastSabotageSyncForTest = new SabotageSyncPacket();
        private ulong[] _activeTraitorVisibleRoster = Array.Empty<ulong>();
        private ulong[] _activeDetectiveRoster = Array.Empty<ulong>();
        private bool _activeRoundHasGlitch;
        private ulong[] _lastBroadcastHauntedSteamIds = Array.Empty<ulong>();
        private ModeAuraSyncPacket _lastModeAuraPacket = new ModeAuraSyncPacket();

        private readonly KarmaManager _karmaManager = new KarmaManager();
        private readonly ShadowHpAuditor _shadowHpAuditor = new ShadowHpAuditor();
        private readonly DnaTracker _dnaTracker = new DnaTracker();
        private readonly RavenFogSabotageEngine _ravenFogEngine = new RavenFogSabotageEngine();
        private readonly TrapAndTesterController _trapController;
        private readonly RandomNumberGenerator _tokenRng = RandomNumberGenerator.Create();
        private readonly System.Random _arenaRng = new System.Random();
        private readonly Func<ulong, (bool alive, float x, float y, float z)> _lookupAlivePosDelegate;
        private readonly Func<ulong, (bool hasDecoy, float x, float y, float z)> _lookupDecoyPosDelegate;

        private float _baseClockRemainingSeconds;
        private float _hasteAddedTotalSeconds;
        private float _activeStartWorldTime;
        private float _stateSyncAccum;
        private float _spectatorSyncAccum;
        private float _peerDirectorySyncAccum;
        private float _syntheticUpgradeCheckAccum;
        private float _nextSpiritEchoWorldTime;
        private float _nextCinderStormWorldTime;
        private float _nextCinderStormTickWorldTime;
        private bool _configSyncedOnce;
        private int _nextCorpseUid;
        private uint _nextSpeakerId = 1;
        private int _initialInnocentCount;
        private int _initialHunterSurvivorCount;
        private bool _traitorMilestoneAwarded;
        private bool _winCheckPending;
        private bool _karmaLoaded;
        private bool _mapRotationConfigured;
        private string _lastMapRotationCsv = string.Empty;
        private int _lastRoundsPerArena;
        private bool _lastEnableMapVote;
        private bool _rpcSubscribed;
        private ushort? _runtimeBoundVoicePortOverride;

        public void SetRuntimeBoundVoicePort(int boundPort)
        {
            ushort clamped = boundPort > 0 && boundPort <= ushort.MaxValue ? (ushort)boundPort : (ushort)0;
            _runtimeBoundVoicePortOverride = clamped;
            Settings.VoiceUdpPort = clamped;
        }

        internal static ushort ResolveAdvertisedVoicePort(ushort boundVoiceUdpPort, int configuredPublicPort)
        {
            if (boundVoiceUdpPort == 0)
            {
                return 0;
            }

            return (configuredPublicPort > 0 && configuredPublicPort <= 65535)
                ? (ushort)configuredPublicPort
                : boundVoiceUdpPort;
        }

        public RoundStateMachine() : this(isSingleton: false)
        {
        }

        private RoundStateMachine(bool isSingleton)
        {
            _trapController = isSingleton ? TrapAndTesterController.Instance : new TrapAndTesterController();
            SuppressNetworkCalls = !isSingleton;
            _lookupAlivePosDelegate = LookupAlivePlayerPosition;
            _lookupDecoyPosDelegate = LookupDecoyPosition;
        }

        public ServerSettings Settings { get; } = new ServerSettings();
        public MapRotationAndVoteManager MapRotation { get; } = new MapRotationAndVoteManager();

        public RoundPhase CurrentPhase { get; private set; } = RoundPhase.Wait;
        public int CurrentRoundId { get; private set; }
        public float RemainingSeconds { get; private set; }
        public float BaseClockRemainingSeconds => _baseClockRemainingSeconds;
        public float HasteAddedTotalSeconds => _hasteAddedTotalSeconds;
        public WinningTeam LastWinningTeam { get; private set; } = WinningTeam.None;
        public RoundSummaryData? LastRoundSummary { get; private set; }
        public bool IsArenaEditModePaused { get; set; }
        public bool IsRoundPaused { get; set; }
        public bool IsPaused => IsRoundPaused || IsArenaEditModePaused;
        public TttGameMode ActiveGameMode { get; private set; } = TttGameMode.ClassicTtt;
        public RoundMutator ActiveMutators { get; private set; } = RoundMutator.None;
        public bool IsWarmupDuelActive { get; private set; }
        public bool IsPartyHubLegActive => _partyHubLegActive;
        public TttGameMode? ForcedNextGameMode { get; set; }

        private bool _partyHubLegActive;
        private int _partyHubLegTargetRounds;
        private int _partyHubLegCompletedRounds;
        private TttGameMode? _partyHubLegMode;
        private RoundMutator? _partyHubLegMutators;
        private bool _hasPrePartyHubSnapshot;
        private TttGameMode _prePartyHubDefaultGameMode = TttGameMode.ClassicTtt;
        private string _prePartyHubActiveArenaName = "FjordKeep";
        private readonly List<int> _expiredTwistIdsScratch = new List<int>(8);
        private float _nextIgnitedTarTickWorldTime;
        public RoundMutator? ForcedNextMutators { get; set; }
        public uint ConfigRevision { get; private set; }
        public float ActiveEclipseRemainingSeconds { get; private set; }
        public float ActiveCinderStormRemainingSeconds { get; private set; }
        public float ActiveRavenFogRemainingSeconds { get; private set; }
        public float NextEclipseAllowedAt { get; private set; }
        public ValheimTTT.Arena.ArenaDefinition? ActiveArenaDefinition { get; set; }
        public bool IsKarmaActiveForCurrentRound =>
            CurrentPhase == RoundPhase.Active &&
            IsClassicTttFamily(ActiveGameMode) &&
            !IsWarmupDuelActive;

        private static bool IsClassicTttFamily(TttGameMode mode) =>
            mode == TttGameMode.ClassicTtt || mode == TttGameMode.JackalHunt;
        public IReadOnlyDictionary<ulong, PlayerSessionState> Sessions => _sessions;
        public IReadOnlyDictionary<int, CorpseMetadata> Corpses => _corpses;
        public IReadOnlyDictionary<int, ulong> TrappedCorpses => _trappedCorpses;

        public KarmaManager KarmaManager => _karmaManager;
        public ShadowHpAuditor ShadowHpAuditor => _shadowHpAuditor;
        public DnaTracker DnaTracker => _dnaTracker;
        public TrapAndTesterController TrapController => _trapController;

        internal bool SuppressNetworkCalls { get; set; }
        internal TttBotManager? BotManagerOverrideForTest { get; set; }
        private TttBotManager ActiveBotManager => BotManagerOverrideForTest ?? TttBotManager.Instance;
        internal bool CanSendNetwork => !SuppressNetworkCalls && IsValheimAssemblyAvailable();
        internal float SimulatedWorldTime { get; set; }
        internal Func<double>? RoleRngOverrideForTest { get; set; }
        internal System.Random? ArenaRngOverrideForTest { get; set; }
        internal TttRole? ForcedExtraRoleOverrideForTest { get; set; }
        internal Func<ulong, bool>? AdminExemptOverrideForTest { get; set; }
        internal IReadOnlyList<(float x, float y, float z, float yaw)>? SpawnPadsOverrideForTest { get; set; }
        internal IReadOnlyDictionary<ulong, RoleAssignmentPacket> LastRolePacketsForTest => _lastRolePackets;
        internal ulong[] LastBroadcastHauntedSteamIdsForTest => _lastBroadcastHauntedSteamIds;
        internal ModeAuraSyncPacket LastModeAuraPacketForTest => _lastModeAuraPacket;
        internal IReadOnlyDictionary<ulong, MidRoundRespawnPacket> LastMidRoundRespawnsForTest => _lastMidRoundRespawnsForTest;
        internal IReadOnlyDictionary<ulong, ShardProgressPacket> LastShardProgressForTest => _lastShardProgressForTest;
        internal IReadOnlyDictionary<ulong, List<string>> GrantedItemsForTest => _grantedItemsForTest;
        internal IReadOnlyList<(long PeerId, QuickCalloutPacket Packet)> LastQuickCalloutsSentForTest => _lastQuickCalloutsSentForTest;
        internal IReadOnlyDictionary<ulong, List<SpiritEchoEntry>> LastSpiritEchoesForTest => _lastSpiritEchoesForTest;
        internal SabotageSyncPacket LastSabotageSyncForTest => _lastSabotageSyncForTest;
        public bool IsCorpseVoidDisposed(int corpseUid) => _voidDisposedCorpses.Contains(corpseUid);
        internal bool IsArmedMurderBystanderForTest(ulong steamId) => _armedMurderBystanders.Contains(steamId);

        public event Action<int>? OnPrepStarted;
        public event Action<int>? OnActiveStarted;
        public event Action<RoundSummaryData>? OnPostStarted;
        public event Action<CorpseMetadata, long>? OnServerCorpseSpawnRequested;
        public event Action<ulong>? OnPlayerSilentKilled;
        public event Action<CorpseMetadata>? OnCorpsePubliclyConfirmed;
        public event Action<PlayerSessionState>? OnPlayerJoinedDuringPrep;
        public event Action<int, float, float, float>? OnServerCorpseMoved;
        public event Action<int>? OnServerCorpseRemoved;
        public event Action<string>? OnArenaChanged;
        public event Action<ulong>? OnPlayerDisconnected;
        public event Action? OnWaitResetRequested;
        public event Action? OnServerWaitLobbyEnsureArena;
        public event Action<long>? OnLateJoinerSyncDeployedGadgetsRequested;
        public event Action<ulong, string>? OnAutoKickRequested;
        public event Action<ulong, float, float, float>? OnMurderCrossbowDropRequested;
        public event Action<ulong, MidRoundRespawnPacket>? OnServerMidRoundRespawn;
        public event Action<TttConfigSnapshotPacket>? OnConfigSynced;
        public event Action<ulong, string>? OnServerGrantWeaponRequested;
        public event Action<float, float, float, string>? OnServerViolentOrCorpseAction;

        public void Initialize()
        {
            if (CanSendNetwork)
            {
                SyncSettingsFromTttConfigSafe();
                _configSyncedOnce = true;
            }

            EnsureMapRotationSynced();

            if (!_karmaLoaded)
            {
                _karmaLoaded = true;
                if (CanSendNetwork && Settings.PersistKarmaJson)
                {
                    _karmaManager.Load(Settings.MinKarma, Settings.StartingKarma);
                }
            }

            if (!_rpcSubscribed && CanSendNetwork)
            {
                _rpcSubscribed = true;
                SubscribeRpcHandlersSafe();
            }
        }

        private void EnsureMapRotationSynced()
        {
            string rotationCsv = Settings.ArenaRotation ?? string.Empty;
            int roundsPerArena = Math.Max(1, Settings.RoundsPerArena);
            bool enableMapVote = Settings.EnableMapVote;

            if (!_mapRotationConfigured)
            {
                _mapRotationConfigured = true;
                _lastMapRotationCsv = rotationCsv;
                _lastRoundsPerArena = roundsPerArena;
                _lastEnableMapVote = enableMapVote;
                MapRotation.Configure(rotationCsv, roundsPerArena, enableMapVote);
                MapRotation.SetCurrentArena(Settings.ActiveArenaName);
                return;
            }

            if (!string.Equals(_lastMapRotationCsv, rotationCsv, StringComparison.Ordinal) ||
                _lastRoundsPerArena != roundsPerArena ||
                _lastEnableMapVote != enableMapVote)
            {
                _lastMapRotationCsv = rotationCsv;
                _lastRoundsPerArena = roundsPerArena;
                _lastEnableMapVote = enableMapVote;
                MapRotation.UpdateConfiguration(rotationCsv, roundsPerArena, enableMapVote);
            }
        }

        public void MarkConfigDirty()
        {
            ConfigRevision++;
            EnsureMapRotationSynced();
        }

        public TttConfigSnapshotPacket BuildCurrentConfigSnapshot()
        {
            float c4Min = Settings.C4FuseMinSeconds;
            float c4Max = Math.Max(c4Min, Settings.C4FuseMaxSeconds);
            string presetLabel = TttPresetCatalog.DetectPresetLabel(
                Settings.PrepSeconds,
                Settings.RoundSeconds,
                Settings.HasteEnabled,
                Settings.PostRoundPvpEnabled,
                Settings.EnableExtraRoles,
                Settings.CorpseConfirmMode,
                Settings.PrepAllTalkEnabled,
                Settings.WeaponDamageMultiplier,
                Settings.HeadshotMultiplier,
                Settings.DefaultGameMode,
                Settings.ChaosRoundInterval,
                Settings.EnableRoleJester,
                Settings.EnableRoleGlitch,
                Settings.EnableRolePhantom,
                Settings.EnableRoleSwapper,
                Settings.EnableRoleDeputy,
                Settings.EnableRoleMedium,
                Settings.EnableRoleJackal,
                Settings.EnableSabotageEvents,
                Settings.EnableMeadHallFeast);

            return new TttConfigSnapshotPacket
            {
                Revision = ConfigRevision,
                ServerEnabled = Settings.Enabled,
                PresetLabel = presetLabel,
                MinPlayers = Settings.MinPlayers,
                PrepSeconds = Settings.PrepSeconds,
                RoundSeconds = Settings.RoundSeconds,
                PostSeconds = Settings.PostSeconds,
                HasteEnabled = Settings.HasteEnabled,
                PostRoundPvpEnabled = Settings.PostRoundPvpEnabled,
                ProximityMaxMeters = Settings.ProximityMaxMeters,
                TraitorRadioEnabled = Settings.TraitorRadioEnabled,
                PrepAllTalkEnabled = Settings.PrepAllTalkEnabled,
                RadarIntervalSeconds = Settings.RadarIntervalSeconds,
                C4FuseMinSeconds = c4Min,
                C4FuseMaxSeconds = c4Max,
                HealingStationPoolHp = Settings.HealingStationPoolHp,
                HealingStationTickHp = Settings.HealingStationTickHp,
                NameplateMaxDistance = Settings.NameplateMaxDistance,
                NameplateMinAimDot = Settings.NameplateMinAimDot,
                DetectiveHaloEnabled = Settings.DetectiveHaloEnabled,
                CorpseConfirmMode = Settings.CorpseConfirmMode,
                ExtraRolesEnabled = Settings.EnableExtraRoles,
                EnableRoleJester = Settings.EnableRoleJester,
                EnableRoleGlitch = Settings.EnableRoleGlitch,
                EnableRolePhantom = Settings.EnableRolePhantom,
                EnableRoleSwapper = Settings.EnableRoleSwapper,
                EnableRoleDeputy = Settings.EnableRoleDeputy,
                EnableRoleMedium = Settings.EnableRoleMedium,
                EnableRoleJackal = Settings.EnableRoleJackal,
                EnableSabotageEvents = Settings.EnableSabotageEvents,
                EclipseDurationSeconds = Settings.EclipseDurationSeconds,
                EclipseCooldownSeconds = Settings.EclipseCooldownSeconds,
                EnableMeadHallFeast = Settings.EnableMeadHallFeast,
                StartingKarma = Settings.StartingKarma,
                WeaponDamageMultiplier = Settings.WeaponDamageMultiplier,
                HeadshotMultiplier = Settings.HeadshotMultiplier,
                BodyArmorValue = Settings.BodyArmorValue,
                DefaultGameMode = Settings.DefaultGameMode,
                ShopOverrides = TttConfig.ParseShopOverrides(Settings.ShopOverridesCsv),
                AllowedGameModesCsv = Settings.AllowedGameModes ?? string.Empty,
                EnableModeVote = Settings.EnableModeVote,
                ActiveGameMode = ActiveGameMode,
                ActiveMutator = ActiveMutators,
                ActiveArenaName = string.IsNullOrWhiteSpace(Settings.ActiveArenaName) ? "FjordKeep" : Settings.ActiveArenaName.Trim(),
                BotCount = ActiveBotManager.ActiveRegularBotCount,
                RoundPaused = IsPaused,
                TraitorRatio = Settings.TraitorRatio,
                TraitorStartingCredits = Settings.TraitorStartingCredits,
                DetectiveStartingCredits = Settings.DetectiveStartingCredits,
                BotCombatInClassic = Settings.BotCombatInClassic,
                SpectatorsSeeAllRoles = Settings.SpectatorsSeeAllRoles,
                ServerProfileNamesCsv = string.Join(",", TttProfileManager.ListProfiles())
            };
        }

        public void BroadcastConfigSnapshotToAll()
        {
            BroadcastConfigSync();
        }

        public void BroadcastConfigSync()
        {
            TttConfigSnapshotPacket snapshot = BuildCurrentConfigSnapshot();
            OnConfigSynced?.Invoke(snapshot);
            if (CanSendNetwork)
            {
                SendConfigSyncAllSafe(snapshot);
            }
        }

        public void SyncSettingsFromConfigNow()
        {
            if (CanSendNetwork)
            {
                SyncSettingsFromTttConfigSafe();
            }
            else
            {
                EnsureMapRotationSynced();
            }
        }

        public void ApplyPresetToSettings(TttPresetId presetId)
        {
            if (presetId == TttPresetId.Custom)
            {
                return;
            }

            TttPresetProfile profile = TttPresetCatalog.GetPreset(presetId);
            Settings.PrepSeconds = profile.PrepSeconds;
            Settings.RoundSeconds = profile.RoundSeconds;
            Settings.PostSeconds = profile.PostSeconds;
            Settings.HasteEnabled = profile.HasteEnabled;
            Settings.HasteStartingSeconds = profile.HasteStartingSeconds;
            Settings.HasteSecondsPerKill = profile.HasteSecondsPerKill;
            Settings.HasteMaxSeconds = profile.HasteMaxSeconds;
            Settings.PostRoundPvpEnabled = profile.PostRoundPvpEnabled;
            Settings.TraitorRatio = profile.TraitorRatio;
            Settings.DetectiveRatio = profile.DetectiveRatio;
            Settings.MinPlayersForDetective = profile.MinPlayersForDetective;
            Settings.EnableExtraRoles = profile.EnableExtraRoles;
            Settings.MinPlayersForExtraRole = profile.MinPlayersForExtraRole;
            Settings.ExtraRoleChance = profile.ExtraRoleChance;
            Settings.EnableRoleJester = profile.EnableRoleJester;
            Settings.EnableRoleGlitch = profile.EnableRoleGlitch;
            Settings.EnableRolePhantom = profile.EnableRolePhantom;
            Settings.EnableRoleSwapper = profile.EnableRoleSwapper;
            Settings.EnableRoleDeputy = profile.EnableRoleDeputy;
            Settings.EnableRoleMedium = profile.EnableRoleMedium;
            Settings.EnableRoleJackal = profile.EnableRoleJackal;
            Settings.EnableSabotageEvents = profile.EnableSabotageEvents;
            Settings.EnableMeadHallFeast = profile.EnableMeadHallFeast;
            Settings.CorpseConfirmMode = profile.CorpseConfirmMode;
            Settings.DetectiveHaloEnabled = profile.DetectiveHaloEnabled;
            Settings.DetectiveFreeArmor = profile.DetectiveFreeArmor;
            Settings.TraitorStartingCredits = profile.TraitorStartingCredits;
            Settings.DetectiveStartingCredits = profile.DetectiveStartingCredits;
            Settings.KarmaDamageScalingEnabled = profile.KarmaDamageScalingEnabled;
            Settings.KarmaAutoKickEnabled = profile.KarmaAutoKickEnabled;
            Settings.WeaponDamageMultiplier = profile.WeaponDamageMultiplier;
            Settings.HeadshotMultiplier = profile.HeadshotMultiplier;
            Settings.BodyArmorValue = profile.BodyArmorValue;
            Settings.PrepAllTalkEnabled = profile.PrepAllTalkEnabled;
            Settings.TraitorRadioEnabled = profile.TraitorRadioEnabled;
            Settings.DefaultGameMode = profile.DefaultGameMode;
            Settings.ChaosRoundInterval = profile.ChaosRoundInterval;
        }

        public void Tick(float dt)
        {
            if (!CanSendNetwork)
            {
                SimulatedWorldTime += Math.Max(0f, dt);
                TickCore(dt, SimulatedWorldTime);
                return;
            }

            if (!IsValheimServerActiveSafe())
            {
                return;
            }

            if (!TttSessionGate.IsActiveSession)
            {
                return;
            }

            float clampedDt = Math.Max(0f, dt);
            if (!_configSyncedOnce)
            {
                _configSyncedOnce = true;
                SyncSettingsFromTttConfigSafe();
            }

            if (!Settings.Enabled)
            {
                return;
            }

            Initialize();

            _peerDirectorySyncAccum += clampedDt;
            bool shouldSyncPeerDirectory = _peerDirectorySyncAccum >= PeerDirectorySyncIntervalSeconds || _sessions.Count == 0;
            if (shouldSyncPeerDirectory)
            {
                _peerDirectorySyncAccum = 0f;
            }

            _syntheticUpgradeCheckAccum += clampedDt;
            bool checkSyntheticUpgrades = false;
            if (_syntheticUpgradeCheckAccum >= SyntheticUpgradeCheckIntervalSeconds)
            {
                _syntheticUpgradeCheckAccum = 0f;
                checkSyntheticUpgrades = true;
            }

            SyncConnectedPeersAndPositionsSafe(
                syncPeerDirectory: shouldSyncPeerDirectory,
                checkSyntheticUpgrades: checkSyntheticUpgrades);
            ActiveBotManager.Tick(clampedDt, this);
            TickCore(clampedDt, GetWorldTime());
        }

        internal void TickForTest(float dt)
        {
            float clampedDt = Math.Max(0f, dt);
            SimulatedWorldTime += clampedDt;
            TickCore(clampedDt, SimulatedWorldTime);
        }

        private void TickCore(float dt, float now)
        {
            float clampedDt = Math.Max(0f, dt);

            if (_sessions.Count == 0)
            {
                if (CurrentPhase != RoundPhase.Wait)
                {
                    TransitionToWait();
                }

                return;
            }

            int effectiveMinPlayers = _partyHubLegActive ? 2 : Math.Max(1, Settings.MinPlayers);
            bool isPaused = IsArenaEditModePaused || IsRoundPaused;
            bool hasMinPlayers = _sessions.Count >= effectiveMinPlayers;
            bool canWarmupDuel = !hasMinPlayers && Settings.EnableWaitWarmupDuels && _sessions.Count >= 2;

            switch (CurrentPhase)
            {
                case RoundPhase.Wait:
                    if (!isPaused && (hasMinPlayers || canWarmupDuel))
                    {
                        IsWarmupDuelActive = canWarmupDuel;
                        StartPrep(now);
                    }
                    else
                    {
                        _stateSyncAccum += clampedDt;
                        if (_stateSyncAccum >= StateSyncIntervalSeconds)
                        {
                            _stateSyncAccum = 0f;
                            BroadcastTailoredRoundStates();
                        }
                    }
                    break;

                case RoundPhase.Prep:
                    if (!isPaused)
                    {
                        RemainingSeconds = Math.Max(0f, RemainingSeconds - clampedDt);
                    }

                    _stateSyncAccum += clampedDt;
                    if (_stateSyncAccum >= StateSyncIntervalSeconds)
                    {
                        _stateSyncAccum = 0f;
                        BroadcastTailoredRoundStates();
                    }

                    if (!isPaused && RemainingSeconds <= 0f)
                    {
                        if (hasMinPlayers)
                        {
                            if (IsWarmupDuelActive)
                            {
                                IsWarmupDuelActive = false;
                                ResolveModeAndMutatorsForRound();
                            }

                            StartActive(now);
                        }
                        else if (IsWarmupDuelActive && canWarmupDuel)
                        {
                            StartActive(now);
                        }
                        else
                        {
                            TransitionToWait();
                        }
                    }
                    break;

                case RoundPhase.Active:
                    if (!isPaused)
                    {
                        RemainingSeconds = Math.Max(0f, RemainingSeconds - clampedDt);
                        _baseClockRemainingSeconds = Math.Max(0f, _baseClockRemainingSeconds - clampedDt);

                        if (ActiveEclipseRemainingSeconds > 0f)
                        {
                            ActiveEclipseRemainingSeconds = Math.Max(0f, ActiveEclipseRemainingSeconds - clampedDt);
                            if (ActiveEclipseRemainingSeconds <= 0f)
                            {
                                ActiveEclipseRemainingSeconds = 0f;
                                BroadcastSabotageSyncInternal(BuildCurrentSabotageSyncPacket());
                            }
                        }

                        if (ActiveRavenFogRemainingSeconds > 0f)
                        {
                            ActiveRavenFogRemainingSeconds = Math.Max(0f, ActiveRavenFogRemainingSeconds - clampedDt);
                            if (ActiveRavenFogRemainingSeconds <= 0f)
                            {
                                ActiveRavenFogRemainingSeconds = 0f;
                                BroadcastSabotageSyncInternal(BuildCurrentSabotageSyncPacket());
                            }
                        }

                        TickAshlandsCinderStorm(clampedDt, now);
                        TickBanquetMeadPoison(now);
                        TickDraugrValkyriePact(now);
                        TickRavenScoutExpirations(now);
                    }

                    if (_dnaTracker.ActiveSamples.Count > 0)
                    {
                        _dnaTracker.Tick(now, _lookupAlivePosDelegate, _lookupDecoyPosDelegate, ownerFsm: this);
                    }

                    TickServerFireZones(now);
                    TickValheimTwists(now);
                    TickHunterModeAbilities(now);

                    if (!isPaused && _nextSpiritEchoWorldTime > 0f && now >= _nextSpiritEchoWorldTime)
                    {
                        _nextSpiritEchoWorldTime = now + Math.Max(1.0f, TttBalanceConfig.Current.MediumEchoInterval);
                        TickSpiritEchoes();
                    }

                    _spectatorSyncAccum += clampedDt;
                    if (_spectatorSyncAccum >= SpectatorSyncIntervalSeconds)
                    {
                        _spectatorSyncAccum = 0f;
                        BroadcastSpectatorTargets();
                    }

                    _stateSyncAccum += clampedDt;
                    if (_stateSyncAccum >= StateSyncIntervalSeconds)
                    {
                        _stateSyncAccum = 0f;
                        TickRadarScans(now);
                        BroadcastTailoredRoundStates();
                    }

                    bool ended = false;
                    if (_winCheckPending)
                    {
                        _winCheckPending = false;
                        ended = CheckActiveWinConditions(now);
                    }

                    if (!ended)
                    {
                        TickPendingMidRoundRespawns(now);
                        ended = CheckActiveWinConditions(now);
                    }

                    if (!ended && !isPaused && RemainingSeconds <= 0f)
                    {
                        ResolveActiveTimeoutWin(now);
                    }
                    break;

                case RoundPhase.Post:
                    if (!isPaused)
                    {
                        RemainingSeconds = Math.Max(0f, RemainingSeconds - clampedDt);
                    }

                    _stateSyncAccum += clampedDt;
                    if (_stateSyncAccum >= StateSyncIntervalSeconds)
                    {
                        _stateSyncAccum = 0f;
                        BroadcastTailoredRoundStates();
                    }

                    if (!isPaused && RemainingSeconds <= 0f)
                    {
                        if (hasMinPlayers || canWarmupDuel)
                        {
                            IsWarmupDuelActive = canWarmupDuel;
                            StartPrep(now);
                        }
                        else
                        {
                            TransitionToWait();
                        }
                    }
                    break;
            }
        }

        internal WinningTeam EvaluatePendingWinConditionsForTest()
        {
            _winCheckPending = false;
            if (CheckActiveWinConditions(GetWorldTime()))
            {
                return LastWinningTeam;
            }

            return WinningTeam.None;
        }

        internal PlayerSessionState AddOrUpdateSessionForTest(ulong steamId, long peerId, string name, int karma = 1000)
        {
            string cleanName = SanitizePlayerName(name, peerId);
            if (_sessions.TryGetValue(steamId, out PlayerSessionState? existing))
            {
                existing.PeerId = peerId;
                existing.PlayerName = cleanName;
                _peerToSteam[peerId] = steamId;
                return existing;
            }

            _karmaManager.SetKarma(steamId, karma, Settings.MinKarma, Settings.StartingKarma);
            return RegisterNewSession(steamId, peerId, cleanName, GetWorldTime());
        }

        internal void RemoveSessionForTest(ulong steamId)
        {
            HandlePlayerDisconnected(steamId, GetWorldTime());
        }

        internal void SetPlayerPositionForTest(ulong steamId, float x, float y, float z)
        {
            if (_sessions.TryGetValue(steamId, out PlayerSessionState? session))
            {
                UpdatePlayerPositionAndCheckVoid(session, x, y, z, GetWorldTime());
            }
        }

        internal void ForceStartPrepForTest()
        {
            StartPrep(GetWorldTime());
        }

        internal void ForceStartActiveForTest()
        {
            StartActive(GetWorldTime());
        }

        public bool TryGetSession(ulong steamId, out PlayerSessionState state)
        {
            return _sessions.TryGetValue(steamId, out state!);
        }

        public bool TryGetSessionByPeer(long peerId, out PlayerSessionState state)
        {
            if (_peerToSteam.TryGetValue(peerId, out ulong steamId) &&
                _sessions.TryGetValue(steamId, out state!))
            {
                return true;
            }

            state = null!;
            return false;
        }

        public void RegisterCorpse(CorpseMetadata meta)
        {
            if (meta == null)
            {
                return;
            }

            _corpses[meta.CorpseUid] = meta;
        }

        public bool TryGetCorpse(int corpseUid, out CorpseMetadata meta)
        {
            return _corpses.TryGetValue(corpseUid, out meta!);
        }

        public void RegisterDecoy(ulong ownerSteamId, int decoyUid, float x, float y, float z)
        {
            if (ownerSteamId == 0UL || decoyUid == 0 || !IsFinite(x) || !IsFinite(y) || !IsFinite(z))
            {
                return;
            }

            _activeDecoys[ownerSteamId] = (decoyUid, x, y, z);
            if (_sessions.TryGetValue(ownerSteamId, out PlayerSessionState? session))
            {
                session.ActiveDecoyUid = decoyUid;
            }
        }

        public void RemoveDecoy(ulong ownerSteamId, int decoyUid)
        {
            if (ownerSteamId != 0UL)
            {
                if (_activeDecoys.TryGetValue(ownerSteamId, out var cur) &&
                    (decoyUid == 0 || cur.Uid == decoyUid))
                {
                    _activeDecoys.Remove(ownerSteamId);
                    if (_sessions.TryGetValue(ownerSteamId, out PlayerSessionState? session) &&
                        (decoyUid == 0 || session.ActiveDecoyUid == decoyUid))
                    {
                        session.ActiveDecoyUid = 0;
                    }
                }

                return;
            }

            if (decoyUid == 0)
            {
                return;
            }

            ulong matchedOwner = 0UL;
            foreach (KeyValuePair<ulong, (int Uid, float X, float Y, float Z)> kv in _activeDecoys)
            {
                if (kv.Value.Uid == decoyUid)
                {
                    matchedOwner = kv.Key;
                    break;
                }
            }

            if (matchedOwner != 0UL)
            {
                _activeDecoys.Remove(matchedOwner);
                if (_sessions.TryGetValue(matchedOwner, out PlayerSessionState? session) &&
                    session.ActiveDecoyUid == decoyUid)
                {
                    session.ActiveDecoyUid = 0;
                }
            }
        }

        public bool TryGetDecoyPosition(ulong ownerSteamId, out float x, out float y, out float z)
        {
            if (ownerSteamId != 0UL && _activeDecoys.TryGetValue(ownerSteamId, out var cur))
            {
                x = cur.X;
                y = cur.Y;
                z = cur.Z;
                return true;
            }

            x = 0f;
            y = 0f;
            z = 0f;
            return false;
        }

        public void RegisterRiggedWeaponHint(int weaponUid)
        {
            if (weaponUid != 0 && _riggedWeaponUids.Add(weaponUid))
            {
                SendTraitorHazardHintsToTraitors();
            }
        }

        public void RemoveRiggedWeaponHint(int weaponUid)
        {
            if (weaponUid != 0 && _riggedWeaponUids.Remove(weaponUid))
            {
                SendTraitorHazardHintsToTraitors();
            }
        }

        public void SendTraitorHazardHintsToTraitors()
        {
            if (!CanSendNetwork)
            {
                return;
            }

            int[] trapped = _trappedCorpses.Count > 0 ? new int[_trappedCorpses.Count] : Array.Empty<int>();
            int idx = 0;
            foreach (int corpseUid in _trappedCorpses.Keys)
            {
                trapped[idx++] = corpseUid;
            }

            int[] rigged = _riggedWeaponUids.Count > 0 ? new int[_riggedWeaponUids.Count] : Array.Empty<int>();
            idx = 0;
            foreach (int weaponUid in _riggedWeaponUids)
            {
                rigged[idx++] = weaponUid;
            }

            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (s.Role == TttRole.Traitor && s.IsAlive && !s.IsBot && s.PeerId != 0L)
                {
                    SendTraitorHazardHintsSafe(s.PeerId, trapped, rigged);
                }
            }
        }

        public void RecordLastWords(ulong steamId, string text)
        {
            if (steamId == 0UL)
            {
                return;
            }

            string clean = TttTextSanitizer.SanitizeRichText(text, 120);
            if (clean.Length == 0)
            {
                return;
            }

            _lastWords[steamId] = (clean, GetWorldTime());
        }

        public void MarkFriendlyFireOffender(ulong steamId)
        {
            if (steamId != 0UL)
            {
                _friendlyFireOffenders.Add(steamId);
            }
        }

        public void RegisterServerFireBomb(ulong ownerSteamId, float x, float y, float z)
        {
            if (CurrentPhase != RoundPhase.Active || !IsFinite(x) || !IsFinite(y) || !IsFinite(z))
            {
                return;
            }

            if (ownerSteamId != 0UL && !_sessions.ContainsKey(ownerSteamId))
            {
                return;
            }

            float now = GetWorldTime();
            if (_serverFireZones.Count >= MaxActiveFireZones)
            {
                _serverFireZones.RemoveAt(0);
            }

            _serverFireZones.Add(new ServerFireZone
            {
                OwnerSteamId = ownerSteamId,
                X = x,
                Y = y,
                Z = z,
                NextTickWorldTime = now + FireBombTickIntervalSeconds,
                ExpireWorldTime = now + FireBombDurationSeconds
            });

            TryIgniteTarAtFireLocation(ownerSteamId, x, y, z, FireBombRadiusMeters, now);
        }

        public bool TryIgniteTarAtFireLocation(
            ulong igniterSteamId,
            float x,
            float y,
            float z,
            float fireRadiusMeters,
            float? nowOverride = null)
        {
            if (CurrentPhase != RoundPhase.Active || !IsFinite(x) || !IsFinite(y) || !IsFinite(z))
            {
                return false;
            }

            float now = nowOverride ?? GetWorldTime();
            if (!TttValheimTwistsRuntime.TarHazards.TryIgniteTarAt(
                    new Vector3(x, y, z),
                    Math.Max(0.5f, fireRadiusMeters),
                    now,
                    igniterSteamId,
                    out Vector3 ignitedCenter,
                    out float bonusDamage,
                    out int ignitedPuddleId))
            {
                return false;
            }

            if (CanSendNetwork)
            {
                SendSyncDeployedObjectAllSafe(
                    ignitedPuddleId,
                    TttShopItemIds.TarFlask,
                    ignitedCenter.x,
                    ignitedCenter.y,
                    ignitedCenter.z,
                    stateFlag: 2);
            }

            float radiusSq = TarFlaskHazardEngine.TarFlaskDefaultRadiusMeters * TarFlaskHazardEngine.TarFlaskDefaultRadiusMeters;
            _hazardVictimScratch.Clear();
            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (!s.IsAlive)
                {
                    continue;
                }

                if (DistanceSquared(s.LastX, s.LastY, s.LastZ, ignitedCenter.x, ignitedCenter.y, ignitedCenter.z) <= radiusSq)
                {
                    _hazardVictimScratch.Add(s.SteamId);
                }
            }

            for (int v = 0; v < _hazardVictimScratch.Count; v++)
            {
                if (CurrentPhase != RoundPhase.Active)
                {
                    break;
                }

                ApplyServerHazardDamage(
                    _hazardVictimScratch[v],
                    bonusDamage,
                    igniterSteamId,
                    "Ignited Gjall Tar",
                    ignoreArmor: false);
            }

            return true;
        }

        private void TickValheimTwists(float now)
        {
            _expiredTwistIdsScratch.Clear();
            TttValheimTwistsRuntime.PocketPortals.Tick(now, _expiredTwistIdsScratch);
            if (CanSendNetwork && _expiredTwistIdsScratch.Count > 0)
            {
                for (int i = 0; i < _expiredTwistIdsScratch.Count; i++)
                {
                    SendSyncDeployedObjectAllSafe(_expiredTwistIdsScratch[i], TttShopItemIds.PocketPortal, 0f, 0f, 0f, stateFlag: 0);
                }
            }

            _expiredTwistIdsScratch.Clear();
            TttValheimTwistsRuntime.TarHazards.Tick(now, _expiredTwistIdsScratch);
            if (CanSendNetwork && _expiredTwistIdsScratch.Count > 0)
            {
                for (int i = 0; i < _expiredTwistIdsScratch.Count; i++)
                {
                    SendSyncDeployedObjectAllSafe(_expiredTwistIdsScratch[i], TttShopItemIds.TarFlask, 0f, 0f, 0f, stateFlag: 0);
                }
            }

            if (CurrentPhase != RoundPhase.Active || TttValheimTwistsRuntime.TarHazards.ActivePuddleCount == 0)
            {
                return;
            }

            if (now < _nextIgnitedTarTickWorldTime)
            {
                return;
            }

            _nextIgnitedTarTickWorldTime = now + 1.0f;
            _hazardVictimScratch.Clear();
            var igniterByVictim = new List<(ulong VictimId, ulong IgniterId, float BurnDps)>(8);
            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (!s.IsAlive)
                {
                    continue;
                }

                if (TttValheimTwistsRuntime.TarHazards.IsPlayerInIgnitedTar(
                        new Vector3(s.LastX, s.LastY, s.LastZ),
                        now,
                        out float burnDps,
                        out ulong igniterId) &&
                    burnDps > 0f)
                {
                    igniterByVictim.Add((s.SteamId, igniterId, burnDps));
                }
            }

            for (int i = 0; i < igniterByVictim.Count; i++)
            {
                if (CurrentPhase != RoundPhase.Active)
                {
                    break;
                }

                ApplyServerHazardDamage(
                    igniterByVictim[i].VictimId,
                    igniterByVictim[i].BurnDps,
                    igniterByVictim[i].IgniterId,
                    "Ignited Gjall Tar",
                    ignoreArmor: true);
            }
        }

        private void ResetValheimTwistsForRound()
        {
            _nextIgnitedTarTickWorldTime = 0f;
            TttValheimTwistsRuntime.PocketPortals.Reset();
            TttValheimTwistsRuntime.TarHazards.Reset();
            TttValheimTwistsRuntime.FramingVials.Reset();
            TttValheimTwistsRuntime.HearthSocialHub.Reset();
            if (CanSendNetwork)
            {
                ClearValheimTwistsClientVisualsSafe();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ClearValheimTwistsClientVisualsSafe()
        {
            TttValheimTwistsRuntime.ClearClientVisuals();
        }

        public bool HandleSpecialGadget(
            ulong senderSteamId,
            SpecialGadgetEvent evt,
            ulong targetSteamId,
            float x,
            float y,
            float z)
        {
            if (CurrentPhase != RoundPhase.Active)
            {
                return false;
            }

            if (!_sessions.TryGetValue(senderSteamId, out PlayerSessionState? sender) || !sender.IsAlive)
            {
                return false;
            }

            float now = GetWorldTime();

            switch (evt)
            {
                case SpecialGadgetEvent.PlacePocketPortalAnchor:
                {
                    if (!sender.HasPocketPortal || !IsFinite(x) || !IsFinite(y) || !IsFinite(z))
                    {
                        return false;
                    }

                    const float maxPlaceRangeSq = 5.5f * 5.5f;
                    if (DistanceSquared(sender.LastX, sender.LastY, sender.LastZ, x, y, z) > maxPlaceRangeSq)
                    {
                        return false;
                    }

                    float minPortalY = Settings.ArenaElevationY >= 5000f
                        ? (Settings.ArenaElevationY - 12f)
                        : (Settings.ArenaElevationY - 45f);
                    if (y < minPortalY)
                    {
                        return false;
                    }

                    if (!TttValheimTwistsRuntime.PocketPortals.TryPlacePortalAnchor(
                            senderSteamId,
                            new Vector3(x, y, z),
                            now,
                            out bool pairActivated,
                            out PocketPortalPairEngine.PocketPortalPairState? pair))
                    {
                        return false;
                    }

                    if (!pairActivated)
                    {
                        sender.PocketPortalAnchorsPlaced = 1;
                        if (CanSendNetwork && sender.PeerId != 0L)
                        {
                            SendSyncDeployedObjectSafe(sender.PeerId, 0, TttShopItemIds.PocketPortal, x, y, z, stateFlag: 3);
                            SendReceiveChatSafe(
                                sender.PeerId,
                                ChatChannel.System,
                                "Pocket Portal",
                                0,
                                "Anchor A placed — use again to place Anchor B.");
                        }

                        return true;
                    }

                    if (pair == null)
                    {
                        return false;
                    }

                    sender.HasPocketPortal = false;
                    sender.PocketPortalAnchorsPlaced = 2;

                    if (CanSendNetwork)
                    {
                        SendSyncDeployedObjectAllSafe(pair.PairId, TttShopItemIds.PocketPortal, pair.AnchorA.x, pair.AnchorA.y, pair.AnchorA.z, stateFlag: 1);
                        SendSyncDeployedObjectAllSafe(pair.PairId, TttShopItemIds.PocketPortal, pair.AnchorB.x, pair.AnchorB.y, pair.AnchorB.z, stateFlag: 2);
                        if (sender.PeerId != 0L)
                        {
                            SendStripWeaponSafe(sender.PeerId, TttShopItemIds.PocketPortal);
                            SendReceiveChatSafe(
                                sender.PeerId,
                                ChatChannel.System,
                                "Pocket Portal",
                                0,
                                "2-Way Bifrost Pocket Portals linked (25s or 4 transits).");
                        }
                    }

                    return true;
                }

                case SpecialGadgetEvent.TransitPocketPortal:
                {
                    Vector3 senderPos = new Vector3(sender.LastX, sender.LastY, sender.LastZ);
                    bool transited = TttValheimTwistsRuntime.PocketPortals.TryTransitEntity(
                        sender.SteamId,
                        senderPos,
                        now,
                        out Vector3 exitPos,
                        out bool expired,
                        out int pairId);

                    if (!transited)
                    {
                        // Allow interactive [E] transit within Valheim hover interact range (<= 3.5m) of a portal ring.
                        int requestedPairId = unchecked((int)targetSteamId);
                        const float maxInteractDistSq = 3.5f * 3.5f;
                        IReadOnlyList<PocketPortalPairEngine.PocketPortalPairState> pairs = TttValheimTwistsRuntime.PocketPortals.ActivePairs;
                        for (int i = 0; i < pairs.Count; i++)
                        {
                            PocketPortalPairEngine.PocketPortalPairState p = pairs[i];
                            if (requestedPairId > 0 && p.PairId != requestedPairId)
                            {
                                continue;
                            }

                            if ((senderPos - p.AnchorA).sqrMagnitude <= maxInteractDistSq)
                            {
                                transited = TttValheimTwistsRuntime.PocketPortals.TryTransitEntity(
                                    sender.SteamId,
                                    p.AnchorA,
                                    now,
                                    out exitPos,
                                    out expired,
                                    out pairId);
                                break;
                            }

                            if ((senderPos - p.AnchorB).sqrMagnitude <= maxInteractDistSq)
                            {
                                transited = TttValheimTwistsRuntime.PocketPortals.TryTransitEntity(
                                    sender.SteamId,
                                    p.AnchorB,
                                    now,
                                    out exitPos,
                                    out expired,
                                    out pairId);
                                break;
                            }
                        }
                    }

                    if (!transited)
                    {
                        return false;
                    }

                    float destY = exitPos.y + 0.25f;
                    sender.LastX = exitPos.x;
                    sender.LastY = destY;
                    sender.LastZ = exitPos.z;

                    if (CanSendNetwork)
                    {
                        if (!sender.IsBot && sender.PeerId != 0L)
                        {
                            SendSyncDeployedObjectSafe(sender.PeerId, pairId, TttShopItemIds.PocketPortal, exitPos.x, destY, exitPos.z, stateFlag: 4);
                        }

                        if (expired && pairId > 0)
                        {
                            SendSyncDeployedObjectAllSafe(pairId, TttShopItemIds.PocketPortal, 0f, 0f, 0f, stateFlag: 0);
                        }
                    }

                    return true;
                }

                case SpecialGadgetEvent.ThrowTarFlask:
                {
                    if (!sender.HasTarFlask || !IsFinite(x) || !IsFinite(y) || !IsFinite(z))
                    {
                        return false;
                    }

                    const float maxThrowRangeSq = 22.0f * 22.0f;
                    if (DistanceSquared(sender.LastX, sender.LastY, sender.LastZ, x, y, z) > maxThrowRangeSq)
                    {
                        return false;
                    }

                    sender.HasTarFlask = false;

                    float radius = TttBalanceConfig.Current?.TarFlaskRadiusMeters ?? TarFlaskHazardEngine.TarFlaskDefaultRadiusMeters;
                    float duration = TttBalanceConfig.Current?.TarFlaskDurationSec ?? TarFlaskHazardEngine.TarFlaskDefaultDurationSec;
                    int puddleId = TttValheimTwistsRuntime.TarHazards.SpawnTarPuddle(
                        senderSteamId,
                        new Vector3(x, y, z),
                        now,
                        radius,
                        duration);

                    if (CanSendNetwork)
                    {
                        SendSyncDeployedObjectAllSafe(puddleId, TttShopItemIds.TarFlask, x, y, z, stateFlag: 1);
                    }

                    // If thrown directly into an active fire zone, ignite immediately.
                    for (int i = 0; i < _serverFireZones.Count; i++)
                    {
                        ServerFireZone fz = _serverFireZones[i];
                        if (now < fz.ExpireWorldTime &&
                            TryIgniteTarAtFireLocation(senderSteamId, fz.X, fz.Y, fz.Z, FireBombRadiusMeters, now))
                        {
                            break;
                        }
                    }

                    return true;
                }

                case SpecialGadgetEvent.ApplyFramingVial:
                {
                    if (sender.Role != TttRole.Traitor || !sender.HasFramingVial)
                    {
                        return false;
                    }

                    float falseDnaDuration = TttBalanceConfig.Current?.FramingVialFalseDnaDurationSec ?? FramingVialEngine.DefaultFalseDnaDurationSec;
                    float tagWindow = TttBalanceConfig.Current?.FramingVialTagWindowSec ?? FramingVialEngine.DefaultArmWindowSec;

                    // If already sampled and standing near an unconfirmed corpse (<= 4.5m), plant the framed DNA onto that corpse.
                    if (TttValheimTwistsRuntime.FramingVials.TryGetRecordedSample(senderSteamId, out ulong sampledInnocent))
                    {
                        const float maxCorpseDistSq = 4.5f * 4.5f;
                        CorpseMetadata? nearestCorpse = null;
                        float bestCorpseDistSq = maxCorpseDistSq;

                        foreach (CorpseMetadata meta in _corpses.Values)
                        {
                            if (meta.IsPubliclyConfirmed)
                            {
                                continue;
                            }

                            float dSq = DistanceSquared(sender.LastX, sender.LastY, sender.LastZ, meta.PosX, meta.PosY, meta.PosZ);
                            if (dSq <= bestCorpseDistSq)
                            {
                                bestCorpseDistSq = dSq;
                                nearestCorpse = meta;
                            }
                        }

                        if (nearestCorpse != null &&
                            TttValheimTwistsRuntime.FramingVials.TryPlantSampledDnaOnCorpse(
                                senderSteamId,
                                nearestCorpse.CorpseUid,
                                nearestCorpse.KillerSteamId,
                                now,
                                falseDnaDuration))
                        {
                            if (!_dnaTracker.HasActiveDna(nearestCorpse.CorpseUid, now, out _))
                            {
                                _dnaTracker.RecordKill(
                                    nearestCorpse.CorpseUid,
                                    sampledInnocent,
                                    killDistanceMeters: 0f,
                                    nowWorldTime: now,
                                    baseDurationSeconds: falseDnaDuration,
                                    decayPerMeter: 0f,
                                    minFloorSeconds: falseDnaDuration);
                            }

                            sender.HasFramingVial = false;
                            if (CanSendNetwork && sender.PeerId != 0L)
                            {
                                SendSyncDeployedObjectSafe(sender.PeerId, nearestCorpse.CorpseUid, TttShopItemIds.FramingVial, nearestCorpse.PosX, nearestCorpse.PosY, nearestCorpse.PosZ, stateFlag: 2);
                                SendStripWeaponSafe(sender.PeerId, TttShopItemIds.FramingVial);
                                SendReceiveChatSafe(
                                    sender.PeerId,
                                    ChatChannel.System,
                                    "Framing Vial",
                                    0,
                                    $"Framed DNA planted on {nearestCorpse.VictimName}'s corpse.");
                            }

                            return true;
                        }
                    }

                    // Otherwise sample a living non-Traitor target within 6.0m (explicit targetSteamId first, then nearest).
                    const float maxSampleDistSq = 6.0f * 6.0f;
                    PlayerSessionState? sampleTarget = null;

                    if (targetSteamId != 0UL &&
                        targetSteamId != senderSteamId &&
                        _sessions.TryGetValue(targetSteamId, out PlayerSessionState? explicitTarget) &&
                        explicitTarget.IsAlive &&
                        explicitTarget.Role != TttRole.Traitor &&
                        DistanceSquared(sender.LastX, sender.LastY, sender.LastZ, explicitTarget.LastX, explicitTarget.LastY, explicitTarget.LastZ) <= maxSampleDistSq)
                    {
                        sampleTarget = explicitTarget;
                    }
                    else
                    {
                        float bestDistSq = maxSampleDistSq;
                        foreach (PlayerSessionState candidate in _sessions.Values)
                        {
                            if (candidate.SteamId == senderSteamId || !candidate.IsAlive || candidate.Role == TttRole.Traitor)
                            {
                                continue;
                            }

                            float dSq = DistanceSquared(sender.LastX, sender.LastY, sender.LastZ, candidate.LastX, candidate.LastY, candidate.LastZ);
                            if (dSq <= bestDistSq)
                            {
                                bestDistSq = dSq;
                                sampleTarget = candidate;
                            }
                        }
                    }

                    if (sampleTarget == null)
                    {
                        if (CanSendNetwork && sender.PeerId != 0L)
                        {
                            SendSyncDeployedObjectSafe(sender.PeerId, 0, TttShopItemIds.FramingVial, sender.LastX, sender.LastY, sender.LastZ, stateFlag: 3);
                        }

                        return false;
                    }

                    if (!TttValheimTwistsRuntime.FramingVials.RecordSample(senderSteamId, sampleTarget.SteamId, now, tagWindow))
                    {
                        return false;
                    }

                    if (CanSendNetwork && sender.PeerId != 0L)
                    {
                        SendSyncDeployedObjectSafe(sender.PeerId, 0, TttShopItemIds.FramingVial, sampleTarget.LastX, sampleTarget.LastY, sampleTarget.LastZ, stateFlag: 1);
                        SendReceiveChatSafe(
                            sender.PeerId,
                            ChatChannel.System,
                            "Framing Vial",
                            0,
                            $"Sampled {sampleTarget.PlayerName}'s DNA. Use near an unconfirmed corpse (<=4.5m) or score a kill within {tagWindow:0}s.");
                    }

                    return true;
                }

                case SpecialGadgetEvent.TriggerRavenFog:
                {
                    bool triggered = TryTriggerRavenFog(senderSteamId, out string fogFeedback);
                    if (!triggered && CanSendNetwork && sender.PeerId != 0L && !string.IsNullOrEmpty(fogFeedback))
                    {
                        SendReceiveChatSafe(sender.PeerId, ChatChannel.System, "Sabotage", 0, fogFeedback);
                    }

                    return triggered;
                }

                default:
                    return false;
            }
        }

        private void TickServerFireZones(float now)
        {
            if (_serverFireZones.Count == 0 || CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            const float radiusSq = FireBombRadiusMeters * FireBombRadiusMeters;

            for (int i = _serverFireZones.Count - 1; i >= 0; i--)
            {
                ServerFireZone zone = _serverFireZones[i];
                float tickLimit = Math.Min(now, zone.ExpireWorldTime) + 0.0001f;

                int guard = 0;
                while (zone.NextTickWorldTime <= tickLimit && guard++ < 16)
                {
                    zone.NextTickWorldTime += FireBombTickIntervalSeconds;

                    _hazardVictimScratch.Clear();
                    foreach (PlayerSessionState s in _sessions.Values)
                    {
                        if (!s.IsAlive)
                        {
                            continue;
                        }

                        if (DistanceSquared(s.LastX, s.LastY, s.LastZ, zone.X, zone.Y, zone.Z) <= radiusSq)
                        {
                            _hazardVictimScratch.Add(s.SteamId);
                        }
                    }

                    for (int v = 0; v < _hazardVictimScratch.Count; v++)
                    {
                        if (CurrentPhase != RoundPhase.Active)
                        {
                            return;
                        }

                        ApplyServerHazardDamage(
                            _hazardVictimScratch[v],
                            FireBombDamagePerTick,
                            zone.OwnerSteamId,
                            "Fire Bomb",
                            ignoreArmor: true);
                    }
                }

                if (now >= zone.ExpireWorldTime)
                {
                    _serverFireZones.RemoveAt(i);
                }
            }
        }

        public void BroadcastDisguiserSyncFiltered(ulong disguisedSteamId, bool active, bool includeProximityNonTraitors)
        {
            if (!CanSendNetwork)
            {
                return;
            }

            SendDisguiserSyncFilteredSafe(disguisedSteamId, active, includeProximityNonTraitors);
        }

        internal bool ShouldPeerReceiveDisguiserSync(
            PlayerSessionState recipient,
            ulong disguisedSteamId,
            bool includeProximityNonTraitors)
        {
            if (recipient == null)
            {
                return false;
            }

            // Always sync to the disguised player, fellow Traitors, and dead spectators.
            if (recipient.SteamId == disguisedSteamId ||
                recipient.Role == TttRole.Traitor ||
                !recipient.IsAlive)
            {
                return true;
            }

            if (!includeProximityNonTraitors ||
                !_sessions.TryGetValue(disguisedSteamId, out PlayerSessionState? disguised))
            {
                return false;
            }

            const float maxDistSq = DisguiserProximitySyncMeters * DisguiserProximitySyncMeters;
            float distSq = DistanceSquared(
                recipient.LastX, recipient.LastY, recipient.LastZ,
                disguised.LastX, disguised.LastY, disguised.LastZ);
            return distSq <= maxDistSq;
        }

        public float GetIncomingDamageScaleForTarget(ulong targetSteamId)
        {
            if (ActiveGameMode != TttGameMode.Hunter || CurrentPhase != RoundPhase.Active)
            {
                return 1.0f;
            }

            if (!_sessions.TryGetValue(targetSteamId, out PlayerSessionState? target) ||
                !target.IsAlive ||
                target.Role != TttRole.Hunter)
            {
                return 1.0f;
            }

            int survivorCount = _initialHunterSurvivorCount;
            if (survivorCount <= 0)
            {
                foreach (PlayerSessionState s in _sessions.Values)
                {
                    if (s.IsAlive && s.Role != TttRole.Hunter && s.Role != TttRole.None)
                    {
                        survivorCount++;
                    }
                }
            }

            return 100f / (120f + 35f * Math.Max(1, survivorCount));
        }

        public bool TryCollectMurderShard(ulong collectorSteamId)
        {
            if (CurrentPhase != RoundPhase.Active || ActiveGameMode != TttGameMode.Murder)
            {
                return false;
            }

            if (!_sessions.TryGetValue(collectorSteamId, out PlayerSessionState? collector) ||
                !collector.IsAlive ||
                collector.Role == TttRole.Traitor ||
                collector.Role == TttRole.None)
            {
                return false;
            }

            collector.CollectedShards++;
            if (collector.CollectedShards >= MurderShardsRequired)
            {
                collector.CollectedShards = 0;
                _armedMurderBystanders.Add(collectorSteamId);
                collector.HasRangedWeapon = true;
                GrantRoundItem(collector, TttWeaponIds.MurderCrossbow);
                GrantRoundItem(collector, "BoltBone");
            }

            float blindRem = Math.Max(0f, collector.MurderPenaltyUntilWorldTime - GetWorldTime());
            var pkt = new ShardProgressPacket
            {
                Collected = collector.CollectedShards,
                Required = MurderShardsRequired,
                BlindRemainingSeconds = blindRem
            };
            _lastShardProgressForTest[collectorSteamId] = pkt;

            if (CanSendNetwork && !collector.IsBot && collector.PeerId != 0L)
            {
                SendShardProgressSafe(collector.PeerId, pkt);
            }

            return true;
        }

        public bool SetHunterCloaked(ulong hunterSteamId, bool cloaked)
        {
            if (CurrentPhase != RoundPhase.Active || ActiveGameMode != TttGameMode.Hunter)
            {
                return false;
            }

            if (!_sessions.TryGetValue(hunterSteamId, out PlayerSessionState? hunter) ||
                !hunter.IsAlive ||
                hunter.Role != TttRole.Hunter)
            {
                return false;
            }

            if (hunter.DisguiserActive == cloaked)
            {
                return true;
            }

            hunter.DisguiserActive = cloaked;
            BroadcastModeAuraSync();
            return true;
        }

        public void ApplyServerHazardDamage(
            ulong victimSteamId,
            float rawDamage,
            ulong killerSteamId,
            string weaponName,
            bool ignoreArmor = false)
        {
            if (CurrentPhase != RoundPhase.Active ||
                float.IsNaN(rawDamage) ||
                float.IsInfinity(rawDamage) ||
                rawDamage <= 0f)
            {
                return;
            }

            if (!_sessions.TryGetValue(victimSteamId, out PlayerSessionState? victim) || !victim.IsAlive)
            {
                return;
            }

            // Jester/Swapper deal 0 damage (including traps/fire/hazards).
            if (killerSteamId != 0UL &&
                killerSteamId != victimSteamId &&
                _sessions.TryGetValue(killerSteamId, out PlayerSessionState? hazardKiller) &&
                hazardKiller.Role.IsZeroDamageRole())
            {
                return;
            }

            string resolvedWeapon = TttTextSanitizer.SanitizeRichText(weaponName, 64);
            if (resolvedWeapon.Length == 0)
            {
                resolvedWeapon = "Hazard";
            }

            if (CanSendNetwork &&
                !victim.IsBot &&
                TryForwardHazardDamageViaFirewallSafe(victim, rawDamage, killerSteamId, resolvedWeapon, ignoreArmor))
            {
                return;
            }

            bool armorApplied = !ignoreArmor &&
                                Settings.BodyArmorValue > 0f &&
                                (victim.ShadowArmor >= Settings.BodyArmorValue || victim.HasBodyArmor);
            float armorMitigation = armorApplied
                ? Math.Min(0.75f, (Settings.BodyArmorValue / 20f) * 0.30f)
                : 0f;
            float modeScale = GetIncomingDamageScaleForTarget(victim.SteamId);
            float finalDamage = rawDamage * (1.0f - armorMitigation) * modeScale;

            float now = GetWorldTime();
            PlayerSessionState? killer = null;
            if (killerSteamId != 0UL && killerSteamId != victimSteamId)
            {
                _sessions.TryGetValue(killerSteamId, out killer);
            }

            if (IsKarmaActiveForCurrentRound && killer != null && KarmaManager.IsSameTeam(killer.Role, victim.Role))
            {
                float effectiveFriendly = Math.Min(victim.ShadowHp, finalDamage);
                if (effectiveFriendly > 0f)
                {
                    int penalty = KarmaManager.ComputeDamagePenalty(
                        effectiveFriendly,
                        victim.Karma,
                        Settings.StartingKarma);
                    killer.Karma = _karmaManager.ApplyDelta(
                        killer.SteamId,
                        -penalty,
                        Settings.MinKarma,
                        Settings.StartingKarma);
                    killer.FriendlyDamageDealt += effectiveFriendly;
                    MarkFriendlyFireOffender(killer.SteamId);
                }
            }

            if (killerSteamId != 0UL && killerSteamId != victimSteamId)
            {
                victim.LastDamagedBySteamId = killerSteamId;
                victim.LastDamagedWorldTime = now;
                victim.LastDamagedWeapon = resolvedWeapon;
            }

            if (finalDamage > 0f)
            {
                CancelRavenScoutIfActive(victim.SteamId);
                if (victim.IsBot)
                {
                    ActiveBotManager.OnBotDamaged(victim.SteamId);
                }

                if (killerSteamId != 0UL && killerSteamId != victimSteamId)
                {
                    OnServerViolentOrCorpseAction?.Invoke(victim.LastX, victim.LastY, victim.LastZ, resolvedWeapon);
                }
            }

            float killDistance = killer != null
                ? Distance3D(killer.LastX, killer.LastY, killer.LastZ, victim.LastX, victim.LastY, victim.LastZ)
                : 0f;

            bool isLethal = _shadowHpAuditor.ApplyAuthoritativeDamage(
                victim.SteamId,
                killerSteamId,
                finalDamage,
                resolvedWeapon,
                killDistance,
                victim.LastX,
                victim.LastY,
                victim.LastZ,
                out _);

            if (isLethal)
            {
                HandlePlayerDeath(
                    victim.SteamId,
                    killerSteamId,
                    resolvedWeapon,
                    killDistance,
                    victim.LastX,
                    victim.LastY,
                    victim.LastZ);
            }
        }

        public void NotifyViolentOrCorpseAction(float x, float y, float z, string reason)
        {
            if (CurrentPhase != RoundPhase.Active || !IsFinite(x) || !IsFinite(y) || !IsFinite(z))
            {
                return;
            }

            OnServerViolentOrCorpseAction?.Invoke(x, y, z, string.IsNullOrWhiteSpace(reason) ? "Combat" : reason);
        }

        public void RecordDamage(
            ulong victimSteamId,
            ulong attackerSteamId,
            float posX,
            float posY,
            float posZ,
            string weaponName)
        {
            if (CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            CancelRavenScoutIfActive(victimSteamId);
            if (attackerSteamId != 0UL && attackerSteamId != victimSteamId)
            {
                OnServerViolentOrCorpseAction?.Invoke(
                    posX,
                    posY,
                    posZ,
                    string.IsNullOrWhiteSpace(weaponName) ? "Combat" : weaponName);
            }
        }

        public void HandlePlayerDeath(
            ulong victimSteamId,
            ulong killerSteamId,
            string weaponName,
            float killDistanceMeters,
            float posX,
            float posY,
            float posZ,
            bool isDisconnect = false)
        {
            if (!_sessions.TryGetValue(victimSteamId, out PlayerSessionState? victim) || !victim.IsAlive)
            {
                return;
            }

            float now = GetWorldTime();
            CancelRavenScoutIfActive(victimSteamId);

            // Draugr Thralls die cleanly without spawning human corpses or re-triggering DraugrValkyriePact.
            if (TttBotManager.IsDraugrThrallSteamId(victimSteamId))
            {
                victim.IsAlive = false;
                victim.ShadowHp = 0f;
                ActiveBotManager.OnBotKilled(victimSteamId);
                return;
            }

            // Swapper Soul-Trade: when a living Swapper is killed by another living player during Active,
            // the killer dies instead ("Swapper Curse", 0 Karma penalty) and the Swapper inherits their role & credits.
            // Never trigger on disconnect (blocks 8s disconnect attribution exploit).
            if (!isDisconnect &&
                CurrentPhase == RoundPhase.Active &&
                IsClassicTttFamily(ActiveGameMode) &&
                victim.Role == TttRole.Swapper &&
                killerSteamId != 0UL &&
                killerSteamId != victimSteamId &&
                _sessions.TryGetValue(killerSteamId, out PlayerSessionState? swapKiller) &&
                swapKiller.IsAlive)
            {
                ExecuteSwapperSoulTrade(victim, swapKiller, now);
                return;
            }

            victim.IsAlive = false;
            victim.ShadowHp = 0f;
            if (victim.Role == TttRole.Medium)
            {
                ClearSpiritEchoesForPlayer(victim);
            }
            bool wasDisguised = victim.DisguiserActive;
            victim.DisguiserActive = false;
            if (wasDisguised && CanSendNetwork)
            {
                // Zero-Leak: on unconfirmed death, clear disguiser ONLY for Traitors and dead spectators.
                SendDisguiserSyncFilteredSafe(victimSteamId, active: false, includeProximityNonTraitors: false);
            }

            int corpseUid = ++_nextCorpseUid;
            string resolvedWeapon = TttTextSanitizer.SanitizeRichText(weaponName, 64);
            if (resolvedWeapon.Length == 0)
            {
                resolvedWeapon = "Unknown";
            }

            string lastWords = string.Empty;
            if (_lastWords.TryGetValue(victimSteamId, out var lw) && (now - lw.WorldTime) <= LastWordsExpirySeconds)
            {
                lastWords = lw.Text;
            }

            float dnaLifetime = (killerSteamId != 0UL && killerSteamId != victimSteamId)
                ? DnaTracker.ComputeDnaLifetimeSeconds(
                    killDistanceMeters,
                    Settings.DnaBaseSeconds,
                    Settings.DnaDecayPerMeter,
                    Settings.DnaMinFloorSeconds)
                : 0f;

            float witnessRadius = Math.Max(1.0f, TttBalanceConfig.Current.MediumWitnessRadius);
            float witnessRadiusSq = witnessRadius * witnessRadius;
            int nearbyLivingWitnesses = 0;
            foreach (PlayerSessionState other in _sessions.Values)
            {
                if (other.IsAlive &&
                    other.SteamId != victimSteamId &&
                    !TttBotManager.IsDraugrThrallSteamId(other.SteamId) &&
                    DistanceSquared(other.LastX, other.LastY, other.LastZ, posX, posY, posZ) <= witnessRadiusSq)
                {
                    nearbyLivingWitnesses++;
                }
            }

            var meta = new CorpseMetadata
            {
                CorpseUid = corpseUid,
                VictimSteamId = victimSteamId,
                VictimName = victim.PlayerName,
                VictimRole = victim.Role,
                KillerSteamId = killerSteamId,
                WeaponName = resolvedWeapon,
                DeathWorldTime = now,
                TimeSinceDeathSeconds = 0f,
                KillDistanceMeters = killDistanceMeters,
                DnaExpireWorldTime = dnaLifetime > 0f ? now + dnaLifetime : 0f,
                LastWords = lastWords,
                IsPubliclyConfirmed = false,
                PosX = posX,
                PosY = posY,
                PosZ = posZ,
                NearbyLivingWitnessCountAtDeath = nearbyLivingWitnesses
            };

            RegisterCorpse(meta);

            // CRITICAL: Spawn corpse from victim ZDO BEFORE SendEnterSpectator teleports victim +9600m away.
            OnServerCorpseSpawnRequested?.Invoke(meta, victim.PeerId);

            // If this Traitor was carrying a bagged corpse, spill/respawn it beside them on death.
            if (victim.BaggedCorpseUid != 0)
            {
                int baggedUid = victim.BaggedCorpseUid;
                victim.BaggedCorpseUid = 0;
                victim.HasCorpseBag = false;

                if (_baggedCorpses.TryGetValue(baggedUid, out CorpseMetadata? baggedMeta))
                {
                    _baggedCorpses.Remove(baggedUid);
                    baggedMeta.PosX = posX + 0.8f;
                    baggedMeta.PosY = posY;
                    baggedMeta.PosZ = posZ + 0.8f;
                    _corpses[baggedMeta.CorpseUid] = baggedMeta;

                    long baggedPeerId = _sessions.TryGetValue(baggedMeta.VictimSteamId, out PlayerSessionState? baggedSession)
                        ? baggedSession.PeerId
                        : 0L;
                    OnServerCorpseSpawnRequested?.Invoke(baggedMeta, baggedPeerId);
                }
            }

            float holdX = Settings.ArenaCenterX + TttConstants.HoldingRoomOffsetX;
            float holdY = TttConstants.HoldingRoomY;
            float holdZ = Settings.ArenaCenterZ + TttConstants.HoldingRoomOffsetZ;

            if (CanSendNetwork && !victim.IsBot && victim.PeerId != 0L)
            {
                SendEnterSpectatorSafe(victim.PeerId, posX, posY, posZ, 0f, holdX, holdY, holdZ);
            }

            if (victim.IsBot)
            {
                ActiveBotManager.OnBotKilled(victimSteamId);
            }
            else
            {
                ActiveBotManager.OnPlayerOrBotDied(victimSteamId);
            }

            OnPlayerSilentKilled?.Invoke(victimSteamId);

            if (killerSteamId != 0UL && killerSteamId != victimSteamId)
            {
                if (TttValheimTwistsRuntime.FramingVials.TryConsumeFrameForCorpseKill(corpseUid, killerSteamId, now) &&
                    _sessions.TryGetValue(killerSteamId, out PlayerSessionState? framingKiller))
                {
                    framingKiller.HasFramingVial = false;
                    if (CanSendNetwork && !framingKiller.IsBot && framingKiller.PeerId != 0L)
                    {
                        SendStripWeaponSafe(framingKiller.PeerId, TttShopItemIds.FramingVial);
                    }
                }

                ulong effectiveDnaKiller = ResolveEffectiveCorpseDnaForBot(corpseUid, now);
                _dnaTracker.RecordKill(
                    corpseUid,
                    effectiveDnaKiller,
                    killDistanceMeters,
                    now,
                    Settings.DnaBaseSeconds,
                    Settings.DnaDecayPerMeter,
                    Settings.DnaMinFloorSeconds);
            }

            string killerName = "Environment";
            PlayerSessionState? killer = null;
            if (killerSteamId != 0UL &&
                killerSteamId != victimSteamId &&
                _sessions.TryGetValue(killerSteamId, out killer))
            {
                killerName = killer.PlayerName;
                _roundKills[killerSteamId] = (_roundKills.TryGetValue(killerSteamId, out int k) ? k : 0) + 1;

                if (IsKarmaActiveForCurrentRound)
                {
                    int delta = KarmaManager.ComputeKillDelta(
                        killer.Role,
                        victim.Role,
                        victim.Karma,
                        Settings.KarmaTeamKillPenalty,
                        Settings.KarmaEnemyKillReward);
                    killer.Karma = _karmaManager.ApplyDelta(
                        killerSteamId,
                        delta,
                        Settings.MinKarma,
                        Settings.StartingKarma);

                    if (KarmaManager.IsSameTeam(killer.Role, victim.Role))
                    {
                        _friendlyFireOffenders.Add(killerSteamId);
                    }
                    else if (killer.Role != TttRole.None &&
                             victim.Role != TttRole.None &&
                             !killer.Role.IsZeroDamageRole() &&
                             !victim.Role.IsZeroDamageRole())
                    {
                        killer.EnemyKills++;
                        int jackalKillsPerCredit = Math.Max(1, TttBalanceConfig.Current.JackalKillsPerCredit);
                        if (killer.Role == TttRole.Jackal && killer.IsAlive && (killer.EnemyKills % jackalKillsPerCredit) == 0)
                        {
                            killer.Credits += 1;
                            if (CanSendNetwork && !killer.IsBot && killer.PeerId != 0L)
                            {
                                SendCreditUpdateSafe(killer.PeerId, killer.Credits, "jackal_kill_milestone");
                            }
                        }
                    }
                }
                else if (CurrentPhase == RoundPhase.Active &&
                         killer.Role != TttRole.None &&
                         victim.Role != TttRole.None &&
                         (ActiveGameMode == TttGameMode.Duel || !KarmaManager.IsSameTeam(killer.Role, victim.Role)))
                {
                    killer.EnemyKills++;
                }
            }
            else if (killerSteamId != 0UL &&
                     killerSteamId == victim.PoisonedByMeadBrewerSteamId &&
                     !string.IsNullOrWhiteSpace(victim.PoisonedByMeadBrewerName))
            {
                killerName = victim.PoisonedByMeadBrewerName;
            }

            string timestamp = FormatRoundElapsedTimestamp(now);
            _killTimeline.Add($"{timestamp} {victim.PlayerName} ({victim.Role}) slain by {killerName} [{resolvedWeapon}]");

            if (!isDisconnect &&
                CurrentPhase == RoundPhase.Active &&
                killerSteamId != 0UL &&
                killerSteamId != victimSteamId)
            {
                OnServerViolentOrCorpseAction?.Invoke(posX, posY, posZ, resolvedWeapon);
            }

            if (CurrentPhase == RoundPhase.Active)
            {
                if (ActiveGameMode == TttGameMode.Murder)
                {
                    // If an armed Lawbringer/Bystander falls, drop their Murder Crossbow 2.2m forward (outside Valheim's 2m auto-pickup sphere).
                    if (_armedMurderBystanders.Remove(victimSteamId))
                    {
                        victim.HasRangedWeapon = false;
                        (float vfx, float vfz) = CanSendNetwork && !victim.IsBot
                            ? TryGetPlayerHorizontalForwardSafe(victim.PeerId)
                            : (1f, 0f);
                        (float vdx, float vdy, float vdz) = ComputeMurderCrossbowDropPosition(posX, posY, posZ, vfx, vfz);
                        OnMurderCrossbowDropRequested?.Invoke(victimSteamId, vdx, vdy, vdz);
                        if (CanSendNetwork && !victim.IsBot && victim.PeerId != 0L)
                        {
                            SendStripWeaponSafe(victim.PeerId, TttWeaponIds.MurderCrossbow);
                        }
                    }

                    // Lawbringer / armed Bystander killing an Innocent drops crossbow 2.2m forward & suffers 10s blindness penalty.
                    if (killer != null &&
                        killer.IsAlive &&
                        killer.Role != TttRole.Traitor &&
                        victim.Role != TttRole.Traitor)
                    {
                        _armedMurderBystanders.Remove(killer.SteamId);
                        killer.HasRangedWeapon = false;
                        (float kfx, float kfz) = CanSendNetwork && !killer.IsBot
                            ? TryGetPlayerHorizontalForwardSafe(killer.PeerId)
                            : (1f, 0f);
                        (float kdx, float kdy, float kdz) = ComputeMurderCrossbowDropPosition(killer.LastX, killer.LastY, killer.LastZ, kfx, kfz);
                        OnMurderCrossbowDropRequested?.Invoke(killer.SteamId, kdx, kdy, kdz);
                        if (CanSendNetwork && !killer.IsBot && killer.PeerId != 0L)
                        {
                            SendStripWeaponSafe(killer.PeerId, TttWeaponIds.MurderCrossbow);
                        }

                        killer.MurderPenaltyUntilWorldTime = now + MurderPenaltyDurationSeconds;

                        var penaltyPkt = new ShardProgressPacket
                        {
                            Collected = killer.CollectedShards,
                            Required = MurderShardsRequired,
                            BlindRemainingSeconds = MurderPenaltyDurationSeconds
                        };
                        _lastShardProgressForTest[killer.SteamId] = penaltyPkt;
                        if (CanSendNetwork && !killer.IsBot && killer.PeerId != 0L)
                        {
                            SendShardProgressSafe(killer.PeerId, penaltyPkt);
                        }
                    }
                }
                else if (ActiveGameMode == TttGameMode.Infection)
                {
                    if (victim.Role == TttRole.Infected)
                    {
                        QueueMidRoundRespawn(
                            victimSteamId,
                            now + InfectionInfectedRespawnDelaySeconds,
                            TttConstants.NormalizedMaxHp,
                            TttRole.Infected,
                            resetLoadout: true,
                            starterWeaponPrefab: TttWeaponIds.DraugrClaws,
                            removeVictimCorpse: true,
                            chooseFarthestFromSurvivors: true);
                        BroadcastModeAuraSync();
                    }
                    else if (victim.Role.IsInnocentTeam())
                    {
                        QueueMidRoundRespawn(
                            victimSteamId,
                            now + InfectionSurvivorRespawnDelaySeconds,
                            TttConstants.NormalizedMaxHp,
                            TttRole.Infected,
                            resetLoadout: true,
                            starterWeaponPrefab: TttWeaponIds.DraugrClaws,
                            removeVictimCorpse: true,
                            chooseFarthestFromSurvivors: true);
                    }
                }
                else if (ActiveGameMode == TttGameMode.Hunter)
                {
                    if (victim.Role == TttRole.Hunter)
                    {
                        BroadcastModeAuraSync();
                    }
                }
                else if (IsClassicTttFamily(ActiveGameMode))
                {
                    // Jester Solo Victory: if killed during Active by an Innocent-team player, immediately trigger Jester win!
                    // If killed by a Traitor, Jackal, environment, or disconnect, Jester dies quietly without winning.
                    if (!isDisconnect && victim.Role == TttRole.Jester)
                    {
                        if (killer != null && killer.Role.IsInnocentTeam())
                        {
                            StartPost(
                                WinningTeam.Jester,
                                $"{victim.PlayerName} tricked {killer.PlayerName} for a Jester Solo Victory!",
                                now);
                            return;
                        }
                    }

                    // Deputy Promotion: when any Detective dies during Active, promote the lowest-SteamId living Deputy.
                    if (victim.Role == TttRole.Detective)
                    {
                        TryPromoteLivingDeputy(now);
                    }

                    // Phantom Haunting: when Phantom is killed by another living player, haunt that killer.
                    if (victim.Role == TttRole.Phantom &&
                        killer != null &&
                        killer.IsAlive &&
                        killerSteamId != 0UL &&
                        killerSteamId != victimSteamId)
                    {
                        killer.HauntedByPhantomSteamId = victimSteamId;
                        victim.HauntingKillerSteamId = killerSteamId;
                        BroadcastPhantomHaunts();
                    }

                    // Phantom Revive: when a haunted killer dies while Active is still running, revive their haunting Phantom at 50 HP.
                    if (victim.HauntedByPhantomSteamId != 0UL)
                    {
                        TryReviveHauntingPhantom(victim, now);
                    }

                    // Traitor kill Detective credit bonus
                    if (killer != null &&
                        killer.IsAlive &&
                        killer.Role == TttRole.Traitor &&
                        victim.Role == TttRole.Detective &&
                        Settings.TraitorKillDetectiveCredits > 0)
                    {
                        killer.Credits += Settings.TraitorKillDetectiveCredits;
                        if (CanSendNetwork && !killer.IsBot && killer.PeerId != 0L)
                        {
                            SendCreditUpdateSafe(killer.PeerId, killer.Credits, "killed_detective");
                        }
                    }

                    if (victim.Role.IsInnocentTeam())
                    {
                        _casualtyInnocentSteamIds.Add(victimSteamId);
                        AwardTraitorAttritionCreditIfEligible();

                        if (Settings.HasteEnabled)
                        {
                            float bonus = Settings.HasteSecondsPerKill;
                            float cap = Math.Max(Settings.HasteMaxSeconds, Settings.HasteStartingSeconds);
                            float before = RemainingSeconds;
                            RemainingSeconds = Math.Min(cap, RemainingSeconds + bonus);
                            _hasteAddedTotalSeconds += Math.Max(0f, RemainingSeconds - before);
                        }
                    }

                    // Refresh button visibility only when a Traitor dies (dead traitors lose active button UI).
                    if (victim.Role == TttRole.Traitor)
                    {
                        _trapController.SendButtonsToTraitors(_sessions.Values, now, !CanSendNetwork);
                    }
                }

                // Zero-Leak: send immediate updates ONLY to Traitors and dead spectators (including the victim);
                // living Innocents/Detectives only receive regular 1s ticks and public corpse confirmation updates.
                BroadcastTailoredRoundStates(privilegedOnly: true);
                BroadcastTailoredRostersInternal(privilegedOnly: true);

                // Defer win condition check to end of tick so simultaneous kills yield Draw.
                _winCheckPending = true;
            }
            else
            {
                BroadcastTailoredRoundStates();
                BroadcastTailoredRosters();
            }
        }

        public List<ScoreboardPlayerView> BuildTailoredRosterForViewer(TttRole viewerRole, bool viewerIsAlive)
        {
            bool canSeeMia = viewerRole == TttRole.Traitor || !viewerIsAlive || CurrentPhase != RoundPhase.Active;
            bool showAllRoles = CurrentPhase == RoundPhase.Post || (!viewerIsAlive && Settings.SpectatorsSeeAllRoles);
            bool revealDetectivePublicly =
                ActiveGameMode != TttGameMode.Murder &&
                (Settings.DetectiveHaloEnabled || CurrentPhase != RoundPhase.Active);

            var rows = new List<ScoreboardPlayerView>(_sessions.Count);
            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (TttBotManager.IsDraugrThrallSteamId(s.SteamId))
                {
                    continue;
                }

                PlayerLifeStatus status;
                if (s.IsAlive)
                {
                    status = PlayerLifeStatus.Alive;
                }
                else if (s.CorpseConfirmed)
                {
                    status = PlayerLifeStatus.ConfirmedDead;
                }
                else if (canSeeMia)
                {
                    status = PlayerLifeStatus.MissingInAction;
                }
                else
                {
                    // Living Innocents and Detectives see unconfirmed dead players as Alive.
                    status = PlayerLifeStatus.Alive;
                }

                TttRole revealedRole;
                if (showAllRoles)
                {
                    revealedRole = s.Role;
                }
                else if (s.Role == TttRole.Detective && revealDetectivePublicly)
                {
                    revealedRole = TttRole.Detective;
                }
                else if (s.Role == TttRole.Infected && ActiveGameMode == TttGameMode.Infection)
                {
                    revealedRole = TttRole.Infected;
                }
                else if (s.CorpseConfirmed)
                {
                    revealedRole = s.Role;
                }
                else if (viewerRole == TttRole.Traitor && (s.Role == TttRole.Traitor || s.Role == TttRole.Glitch))
                {
                    revealedRole = TttRole.Traitor;
                }
                else
                {
                    revealedRole = TttRole.None;
                }

                // Zero-Leak: freeze scoreboard Karma to round-start values during Active so live RDM deltas never leak kills.
                int displayKarma = CurrentPhase == RoundPhase.Active &&
                                   _karmaBeforeRound.TryGetValue(s.SteamId, out int startKarma)
                    ? startKarma
                    : s.Karma;

                rows.Add(new ScoreboardPlayerView
                {
                    SteamId = s.SteamId,
                    Name = s.PlayerName,
                    Status = status,
                    RevealedRole = revealedRole,
                    Karma = displayKarma,
                    IsDetective = s.Role == TttRole.Detective && (showAllRoles || revealDetectivePublicly)
                });
            }

            rows.Sort((a, b) =>
            {
                int nameCmp = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                return nameCmp != 0 ? nameCmp : a.SteamId.CompareTo(b.SteamId);
            });

            return rows;
        }

        public void BroadcastTailoredRosters()
        {
            BroadcastTailoredRostersInternal(privilegedOnly: false);
        }

        private void BroadcastTailoredRostersInternal(bool privilegedOnly)
        {
            if (!CanSendNetwork)
            {
                return;
            }

            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (s.IsBot || s.PeerId == 0L)
                {
                    continue;
                }

                if (privilegedOnly && s.IsAlive && s.Role != TttRole.Traitor)
                {
                    continue;
                }

                List<ScoreboardPlayerView> rows = BuildTailoredRosterForViewer(s.Role, s.IsAlive);
                SendRosterSyncSafe(s.PeerId, rows);
            }
        }

        public List<SpectatorTargetInfo> BuildSpectatorTargets()
        {
            bool revealAll = CurrentPhase != RoundPhase.Active || Settings.SpectatorsSeeAllRoles;
            bool revealDetectivePublicly = ActiveGameMode != TttGameMode.Murder && Settings.DetectiveHaloEnabled;
            var targets = new List<SpectatorTargetInfo>();

            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (!s.IsAlive || TttBotManager.IsDraugrThrallSteamId(s.SteamId))
                {
                    continue;
                }

                TttRole knownRole = (revealAll || (s.Role == TttRole.Detective && revealDetectivePublicly) || s.CorpseConfirmed)
                    ? s.Role
                    : TttRole.None;

                targets.Add(new SpectatorTargetInfo
                {
                    SteamId = s.SteamId,
                    Name = s.PlayerName,
                    PosX = s.LastX,
                    PosY = s.LastY,
                    PosZ = s.LastZ,
                    HealthBracket = ComputeHealthBracket(s.ShadowHp, TttConstants.NormalizedMaxHp),
                    KnownRole = knownRole
                });
            }

            return targets;
        }

        public List<RadarBlipInfo> BuildRadarBlipsForViewer(ulong viewerSteamId)
        {
            var blips = new List<RadarBlipInfo>();
            if (!_sessions.TryGetValue(viewerSteamId, out PlayerSessionState? viewer) || !viewer.IsAlive)
            {
                return blips;
            }

            bool revealDetectivePublicly = ActiveGameMode != TttGameMode.Murder && Settings.DetectiveHaloEnabled;

            foreach (PlayerSessionState other in _sessions.Values)
            {
                if (!other.IsAlive ||
                    other.SteamId == viewerSteamId ||
                    TttBotManager.IsDraugrThrallSteamId(other.SteamId))
                {
                    continue;
                }

                float bx = other.LastX;
                float by = other.LastY;
                float bz = other.LastZ;

                if (viewer.Role != TttRole.Traitor &&
                    TryGetDecoyPosition(other.SteamId, out float dx, out float dy, out float dz))
                {
                    bx = dx;
                    by = dy;
                    bz = dz;
                }

                byte roleHint;
                if (viewer.Role == TttRole.Traitor && (other.Role == TttRole.Traitor || other.Role == TttRole.Glitch))
                {
                    roleHint = (byte)TttRole.Traitor;
                }
                else if (other.Role == TttRole.Detective && revealDetectivePublicly)
                {
                    roleHint = (byte)TttRole.Detective;
                }
                else
                {
                    roleHint = (byte)TttRole.None;
                }

                blips.Add(new RadarBlipInfo
                {
                    X = bx,
                    Y = by,
                    Z = bz,
                    RoleHint = roleHint
                });
            }

            return blips;
        }

        public static List<AccoladeEntry> ComputeRoundAccolades(
            IReadOnlyList<PlayerSessionState> participants,
            IReadOnlyDictionary<ulong, int> roundKills,
            WinningTeam winner)
        {
            var accolades = new List<AccoladeEntry>(4);
            if (participants == null || participants.Count == 0)
            {
                return accolades;
            }

            // 1. MVP
            PlayerSessionState? mvp = null;
            int bestMvpScore = 0;
            for (int i = 0; i < participants.Count; i++)
            {
                PlayerSessionState p = participants[i];
                if (p.Role == TttRole.None) continue;

                bool onWinningTeam =
                    (winner == WinningTeam.Traitors && p.Role == TttRole.Traitor) ||
                    (winner == WinningTeam.Murderer && p.Role == TttRole.Traitor) ||
                    (winner == WinningTeam.Infected && p.Role == TttRole.Infected) ||
                    (winner == WinningTeam.Hunter && p.Role == TttRole.Hunter) ||
                    (winner == WinningTeam.Duelist && p.IsAlive) ||
                    (winner == WinningTeam.Innocents && p.Role.IsInnocentTeam()) ||
                    (winner == WinningTeam.Jester && p.Role == TttRole.Jester) ||
                    (winner == WinningTeam.Jackal && p.Role == TttRole.Jackal);

                int score = p.EnemyKills * 3 +
                            p.CorpsesIdentified * 2 +
                            (onWinningTeam && p.IsAlive ? 2 : (p.IsAlive ? 1 : 0)) -
                            (p.FriendlyDamageDealt > 0f ? 2 : 0);

                if (score > bestMvpScore ||
                    (score == bestMvpScore && score > 0 && mvp != null &&
                     (p.EnemyKills > mvp.EnemyKills ||
                      (p.EnemyKills == mvp.EnemyKills && p.Karma > mvp.Karma))))
                {
                    bestMvpScore = score;
                    mvp = p;
                }
            }

            if (mvp != null)
            {
                accolades.Add(new AccoladeEntry
                {
                    Title = "MVP",
                    WinnerName = mvp.PlayerName,
                    Detail = $"{mvp.EnemyKills} enemy kill(s), {mvp.CorpsesIdentified} ID(s)"
                });
            }

            // 2. Master Detective
            PlayerSessionState? masterDet = null;
            for (int i = 0; i < participants.Count; i++)
            {
                PlayerSessionState p = participants[i];
                if (p.Role == TttRole.None || p.CorpsesIdentified <= 0) continue;

                if (masterDet == null ||
                    p.CorpsesIdentified > masterDet.CorpsesIdentified ||
                    (p.CorpsesIdentified == masterDet.CorpsesIdentified &&
                     p.Role == TttRole.Detective && masterDet.Role != TttRole.Detective))
                {
                    masterDet = p;
                }
            }

            if (masterDet != null)
            {
                accolades.Add(new AccoladeEntry
                {
                    Title = "Master Detective",
                    WinnerName = masterDet.PlayerName,
                    Detail = $"{masterDet.CorpsesIdentified} corpse(s) identified"
                });
            }

            // 3. Silent Assassin
            PlayerSessionState? silentAssassin = null;
            for (int i = 0; i < participants.Count; i++)
            {
                PlayerSessionState p = participants[i];
                if (p.Role != TttRole.Traitor || p.EnemyKills <= 0) continue;

                if (silentAssassin == null ||
                    p.EnemyKills > silentAssassin.EnemyKills ||
                    (p.EnemyKills == silentAssassin.EnemyKills && p.IsAlive && !silentAssassin.IsAlive) ||
                    (p.EnemyKills == silentAssassin.EnemyKills && p.FriendlyDamageDealt < silentAssassin.FriendlyDamageDealt))
                {
                    silentAssassin = p;
                }
            }

            if (silentAssassin != null)
            {
                accolades.Add(new AccoladeEntry
                {
                    Title = "Silent Assassin",
                    WinnerName = silentAssassin.PlayerName,
                    Detail = $"{silentAssassin.EnemyKills} elimination(s)"
                });
            }

            // 4. Trigger-Happy
            PlayerSessionState? triggerHappy = null;
            for (int i = 0; i < participants.Count; i++)
            {
                PlayerSessionState p = participants[i];
                if (p.Role == TttRole.None || p.FriendlyDamageDealt <= 0f) continue;

                if (triggerHappy == null || p.FriendlyDamageDealt > triggerHappy.FriendlyDamageDealt)
                {
                    triggerHappy = p;
                }
            }

            if (triggerHappy != null)
            {
                accolades.Add(new AccoladeEntry
                {
                    Title = "Trigger-Happy",
                    WinnerName = triggerHappy.PlayerName,
                    Detail = $"{(int)Math.Round(triggerHappy.FriendlyDamageDealt)} friendly damage"
                });
            }

            _ = roundKills;
            return accolades;
        }

        private void ResolveModeAndMutatorsForRound()
        {
            if (IsWarmupDuelActive)
            {
                ActiveGameMode = TttGameMode.Duel;
                ActiveMutators = RoundMutator.None;
                return;
            }

            if (ForcedNextGameMode.HasValue)
            {
                ActiveGameMode = ForcedNextGameMode.Value;
                ForcedNextGameMode = null;
            }
            else if (_partyHubLegActive && _partyHubLegMode.HasValue)
            {
                ActiveGameMode = _partyHubLegMode.Value;
            }
            else
            {
                ActiveGameMode = Settings.DefaultGameMode;
            }

            if (ForcedNextMutators.HasValue)
            {
                ActiveMutators = MapRotationAndVoteManager.FilterMutatorsForMode(ForcedNextMutators.Value, ActiveGameMode);
                ForcedNextMutators = null;
            }
            else if (_partyHubLegActive && _partyHubLegMutators.HasValue)
            {
                ActiveMutators = MapRotationAndVoteManager.FilterMutatorsForMode(_partyHubLegMutators.Value, ActiveGameMode);
            }
            else
            {
                System.Random rng = ArenaRngOverrideForTest ?? _arenaRng;
                ActiveMutators = MapRotationAndVoteManager.RollChaosMutator(
                    CurrentRoundId,
                    Settings.ChaosRoundInterval,
                    Settings.AllowedMutators,
                    ActiveGameMode,
                    rng);
            }
        }

        private void GrantRoundItem(PlayerSessionState session, string prefabName)
        {
            if (session == null || string.IsNullOrWhiteSpace(prefabName))
            {
                return;
            }

            if (!_grantedItemsForTest.TryGetValue(session.SteamId, out List<string>? list))
            {
                list = new List<string>(4);
                _grantedItemsForTest[session.SteamId] = list;
            }

            list.Add(prefabName);
            OnServerGrantWeaponRequested?.Invoke(session.SteamId, prefabName);

            if (CanSendNetwork && !session.IsBot && session.PeerId != 0L)
            {
                SendGrantShopItemSafe(session.PeerId, prefabName);
            }
        }

        private void TransitionToWait(bool suppressArenaEnsure = false)
        {
            if (CanSendNetwork && !suppressArenaEnsure)
            {
                SyncSettingsFromTttConfigSafe();
                _configSyncedOnce = true;
            }

            CurrentPhase = RoundPhase.Wait;
            IsWarmupDuelActive = false;
            IsRoundPaused = false;
            ActiveGameMode = Settings.DefaultGameMode;
            ActiveMutators = RoundMutator.None;
            RemainingSeconds = 0f;
            _baseClockRemainingSeconds = 0f;
            _hasteAddedTotalSeconds = 0f;
            _stateSyncAccum = 0f;
            _spectatorSyncAccum = 0f;
            _nextSpiritEchoWorldTime = 0f;
            _winCheckPending = false;
            _initialHunterSurvivorCount = 0;

            ClearAllMediumSpiritEchoes();
            CancelAllActiveRavenScouts();
            ClearSabotageStates(broadcastIfActive: true);
            _lastSpiritEchoesForTest.Clear();

            _corpses.Clear();
            _voidDisposedCorpses.Clear();
            _baggedCorpses.Clear();
            _trappedCorpses.Clear();
            _activeDecoys.Clear();
            _riggedWeaponUids.Clear();
            _serverFireZones.Clear();
            _pendingMidRoundRespawns.Clear();
            _armedMurderBystanders.Clear();
            _dnaTracker.Reset();
            ResetValheimTwistsForRound();
            _roundKills.Clear();
            _karmaBeforeRound.Clear();
            _friendlyFireOffenders.Clear();
            _casualtyInnocentSteamIds.Clear();
            _lastWords.Clear();
            _voidRespawnNextAllowed.Clear();
            _lastQuickCalloutTime.Clear();
            _lastDisguiserToggleTime.Clear();
            _lastSearchCorpseTime.Clear();
            _lastCorpseTacticalTime.Clear();
            _meadPoisonWarningSent.Clear();
            _lastQuickCalloutsSentForTest.Clear();
            _killTimeline.Clear();
            _disconnectedRoundEntries.Clear();
            _lastRolePackets.Clear();
            _lastMidRoundRespawnsForTest.Clear();
            _lastShardProgressForTest.Clear();
            _grantedItemsForTest.Clear();
            _lastSabotageSyncForTest = new SabotageSyncPacket();
            _activeTraitorVisibleRoster = Array.Empty<ulong>();
            _activeDetectiveRoster = Array.Empty<ulong>();
            _activeRoundHasGlitch = false;
            _trapController.ResetRoundCooldowns();
            MapRotation.CloseVote();

            foreach (PlayerSessionState s in _sessions.Values)
            {
                ResetSessionForNewRound(s);
            }

            _shadowHpAuditor.ResetAll(_sessions.Values);
            _trapController.ClearButtonsForAllPeers(_sessions.Values, !CanSendNetwork);
            BroadcastPhantomHaunts();
            BroadcastModeAuraSync();
            ActiveBotManager.OnRoundResetToLiving(this);

            if (!suppressArenaEnsure && Settings.Enabled)
            {
                OnServerWaitLobbyEnsureArena?.Invoke();
                OnWaitResetRequested?.Invoke();
            }

            BroadcastTailoredRoundStates();
            BroadcastTailoredRosters();
        }

        private void StartPrep(float now)
        {
            if (CanSendNetwork)
            {
                SyncSettingsFromTttConfigSafe();
                _configSyncedOnce = true;
            }

            EnsureMapRotationSynced();

            if (!_partyHubLegActive &&
                !IsWarmupDuelActive &&
                CurrentRoundId > 0 &&
                (MapRotation.IsVoteOpen || MapRotation.RoundsPlayedOnCurrentArena >= MapRotation.RoundsPerArena))
            {
                string prevArena = MapRotation.CurrentArenaName;
                System.Random rng = ArenaRngOverrideForTest ?? _arenaRng;
                string nextArena = MapRotation.FinalizeNextArena(rng);
                Settings.ActiveArenaName = nextArena;

                if (CanSendNetwork)
                {
                    PersistActiveArenaToConfigSafe(nextArena);
                }

                if (!string.Equals(prevArena, nextArena, StringComparison.OrdinalIgnoreCase))
                {
                    OnArenaChanged?.Invoke(nextArena);
                }
            }

            if (!_partyHubLegActive && !IsWarmupDuelActive && CurrentRoundId > 0 && MapRotation.IsModeVoteOpen)
            {
                System.Random rng = ArenaRngOverrideForTest ?? _arenaRng;
                TttGameMode winningMode = MapRotation.ResolveWinningMode(Settings.DefaultGameMode, rng);
                if (!ForcedNextGameMode.HasValue)
                {
                    ForcedNextGameMode = winningMode;
                }
            }

            CurrentRoundId++;
            _openTrapdoors.Clear();
            _lastBoundaryWarnTime.Clear();
            _lastBoundarySnapbackTime.Clear();
            ResolveModeAndMutatorsForRound();

            CurrentPhase = RoundPhase.Prep;
            IsRoundPaused = false;
            RemainingSeconds = Settings.PrepSeconds;
            _baseClockRemainingSeconds = ComputeInitialActiveClockSeconds();
            _hasteAddedTotalSeconds = 0f;
            _stateSyncAccum = 0f;
            _spectatorSyncAccum = 0f;
            _nextSpiritEchoWorldTime = 0f;
            _traitorMilestoneAwarded = false;
            _initialInnocentCount = 0;
            _initialHunterSurvivorCount = 0;
            _winCheckPending = false;
            LastWinningTeam = WinningTeam.None;

            ClearAllMediumSpiritEchoes();
            CancelAllActiveRavenScouts();
            ClearSabotageStates(broadcastIfActive: true);
            _lastSpiritEchoesForTest.Clear();

            _corpses.Clear();
            _voidDisposedCorpses.Clear();
            _baggedCorpses.Clear();
            _trappedCorpses.Clear();
            _activeDecoys.Clear();
            _riggedWeaponUids.Clear();
            _serverFireZones.Clear();
            _pendingMidRoundRespawns.Clear();
            _armedMurderBystanders.Clear();
            _dnaTracker.Reset();
            ResetValheimTwistsForRound();
            _roundKills.Clear();
            _karmaBeforeRound.Clear();
            _friendlyFireOffenders.Clear();
            _casualtyInnocentSteamIds.Clear();
            _lastWords.Clear();
            _voidRespawnNextAllowed.Clear();
            _lastQuickCalloutTime.Clear();
            _lastDisguiserToggleTime.Clear();
            _lastSearchCorpseTime.Clear();
            _lastCorpseTacticalTime.Clear();
            _meadPoisonWarningSent.Clear();
            _lastQuickCalloutsSentForTest.Clear();
            _killTimeline.Clear();
            _disconnectedRoundEntries.Clear();
            _lastRolePackets.Clear();
            _lastMidRoundRespawnsForTest.Clear();
            _lastShardProgressForTest.Clear();
            _grantedItemsForTest.Clear();
            _lastSabotageSyncForTest = new SabotageSyncPacket();
            _activeTraitorVisibleRoster = Array.Empty<ulong>();
            _activeDetectiveRoster = Array.Empty<ulong>();
            _activeRoundHasGlitch = false;
            _trapController.ResetRoundCooldowns();

            foreach (PlayerSessionState s in _sessions.Values)
            {
                ResetSessionForNewRound(s);
                _karmaBeforeRound[s.SteamId] = s.Karma;
            }

            _shadowHpAuditor.ResetAll(_sessions.Values);
            _trapController.ClearButtonsForAllPeers(_sessions.Values, !CanSendNetwork);
            BroadcastPhantomHaunts();
            BroadcastModeAuraSync();

            if (CanSendNetwork)
            {
                SendArenaSyncAllSafe(BuildArenaSyncPacket());
            }

            OnPrepStarted?.Invoke(CurrentRoundId);
            ActiveBotManager.OnRoundResetToLiving(this);
            BroadcastTailoredRoundStates();
            BroadcastTailoredRosters();
            _ = now;
        }

        private float ComputeInitialActiveClockSeconds()
        {
            if (ActiveGameMode == TttGameMode.Duel)
            {
                return DuelRoundSeconds;
            }

            if (IsClassicTttFamily(ActiveGameMode) && Settings.HasteEnabled)
            {
                return Settings.HasteStartingSeconds;
            }

            return Settings.RoundSeconds;
        }

        private void StartActive(float now)
        {
            if (CanSendNetwork)
            {
                SyncSettingsFromTttConfigSafe();
                _configSyncedOnce = true;
            }

            CurrentPhase = RoundPhase.Active;
            _activeStartWorldTime = now;
            float startClock = ComputeInitialActiveClockSeconds();
            RemainingSeconds = startClock;
            _baseClockRemainingSeconds = startClock;
            _hasteAddedTotalSeconds = 0f;
            _stateSyncAccum = 0f;
            _nextSpiritEchoWorldTime = now + Math.Max(1.0f, TttBalanceConfig.Current.MediumEchoInterval);
            _winCheckPending = false;
            _initialInnocentCount = 0;
            _initialHunterSurvivorCount = 0;
            _casualtyInnocentSteamIds.Clear();
            _pendingMidRoundRespawns.Clear();
            _armedMurderBystanders.Clear();
            _grantedItemsForTest.Clear();
            _lastSpiritEchoesForTest.Clear();
            _meadPoisonWarningSent.Clear();
            _traitorMilestoneAwarded = false;
            _lastRolePackets.Clear();
            ClearSabotageStates(broadcastIfActive: true);
            _nextCinderStormWorldTime = (ActiveMutators & RoundMutator.AshlandsCinderStorm) != 0
                ? now + Math.Max(2.0f, TttBalanceConfig.Current.CinderStormInterval)
                : 0f;
            _nextCinderStormTickWorldTime = 0f;

            var playerList = new List<PlayerSessionState>(_sessions.Values);
            List<TttRole> enabledExtraRoles = RoleAssigner.BuildEnabledExtraRolePool(
                Settings.EnableRoleJester,
                Settings.EnableRoleGlitch,
                Settings.EnableRolePhantom,
                Settings.EnableRoleSwapper,
                Settings.EnableRoleDeputy,
                Settings.EnableRoleMedium,
                Settings.EnableRoleJackal);

            Dictionary<ulong, TttRole> assigned = RoleAssigner.AssignRoles(
                playerList,
                Settings.TraitorRatio,
                Settings.DetectiveRatio,
                Settings.MinPlayersForDetective,
                Settings.MinDetectiveKarma,
                RoleRngOverrideForTest,
                Settings.EnableExtraRoles,
                Settings.MinPlayersForExtraRole,
                Settings.ExtraRoleChance,
                ForcedExtraRoleOverrideForTest,
                ActiveGameMode,
                ActiveMutators,
                enabledExtraRoles);

            foreach (PlayerSessionState s in playerList)
            {
                TttRole role = assigned.TryGetValue(s.SteamId, out TttRole r) ? r : TttRole.Innocent;
                s.Role = role;
                s.IsAlive = true;
                s.CorpseConfirmed = false;
                s.DisguiserActive = false;
                s.HauntedByPhantomSteamId = 0UL;
                s.HauntingKillerSteamId = 0UL;
                s.CollectedShards = 0;
                s.MurderPenaltyUntilWorldTime = 0f;

                if (IsClassicTttFamily(ActiveGameMode))
                {
                    if (role == TttRole.Traitor)
                    {
                        s.RecentTraitorCount++;
                        s.RecentDetectiveCount = 0;
                        s.Credits = Math.Max(0, Settings.TraitorStartingCredits);
                    }
                    else if (role == TttRole.Detective)
                    {
                        s.RecentDetectiveCount++;
                        s.RecentTraitorCount = 0;
                        s.Credits = Math.Max(0, Settings.DetectiveStartingCredits);
                        s.HasDnaScanner = true;
                        if (Settings.DetectiveFreeArmor)
                        {
                            s.HasBodyArmor = true;
                            s.ShadowArmor = Settings.BodyArmorValue;
                        }
                        _initialInnocentCount++;
                    }
                    else if (role == TttRole.Jackal)
                    {
                        s.RecentTraitorCount++;
                        s.RecentDetectiveCount = 0;
                        s.Credits = 1;
                    }
                    else if (role.IsInnocentTeam())
                    {
                        s.RecentTraitorCount = 0;
                        s.RecentDetectiveCount = 0;
                        s.Credits = 0;
                        _initialInnocentCount++;
                    }
                    else
                    {
                        // Jester / Swapper (neutral/solo): does not count toward Innocent attrition.
                        s.RecentTraitorCount = 0;
                        s.RecentDetectiveCount = 0;
                        s.Credits = 0;
                    }
                }
                else
                {
                    s.Credits = 0;
                    if (role == TttRole.Traitor || role == TttRole.Infected || role == TttRole.Hunter)
                    {
                        s.RecentTraitorCount++;
                        s.RecentDetectiveCount = 0;
                    }
                    else if (role == TttRole.Detective)
                    {
                        s.RecentDetectiveCount++;
                        s.RecentTraitorCount = 0;
                    }
                    else
                    {
                        s.RecentTraitorCount = 0;
                        s.RecentDetectiveCount = 0;
                    }

                    if (ActiveGameMode == TttGameMode.Hunter)
                    {
                        if (role == TttRole.Hunter)
                        {
                            s.HasAssassinDagger = true;
                            s.HasDisguiser = true;
                            s.DisguiserActive = true;
                            s.HunterDaggerReadyAt = 0f;
                            s.HunterSmokeNextAt = now + HunterSmokeReplenishSeconds;
                        }
                        else if (role != TttRole.None)
                        {
                            _initialHunterSurvivorCount++;
                        }
                    }
                    else if (ActiveGameMode == TttGameMode.Murder && role == TttRole.Detective)
                    {
                        _armedMurderBystanders.Add(s.SteamId);
                        s.HasRangedWeapon = true;
                    }
                }
            }

            RebuildActiveRoleRosters();

            bool goldenCrossbowsOnly = (ActiveMutators & RoundMutator.GoldenCrossbowsOnly) != 0;

            foreach (PlayerSessionState s in playerList)
            {
                RoleAssignmentPacket pkt = BuildRoleAssignmentPacketForSession(s);
                _lastRolePackets[s.SteamId] = pkt;

                if (CanSendNetwork && !s.IsBot && s.PeerId != 0L)
                {
                    SendAssignRoleSafe(s.PeerId, pkt);
                    if (s.Credits > 0)
                    {
                        SendCreditUpdateSafe(s.PeerId, s.Credits, "round_start");
                    }
                }

                if (IsClassicTttFamily(ActiveGameMode) && s.Role == TttRole.Detective)
                {
                    GrantRoundItem(s, TttShopItemIds.DnaScanner);
                    if (Settings.DetectiveFreeArmor)
                    {
                        GrantRoundItem(s, TttShopItemIds.BodyArmor);
                    }
                }
                else if (ActiveGameMode == TttGameMode.Infection && s.Role == TttRole.Infected)
                {
                    GrantRoundItem(s, TttWeaponIds.DraugrClaws);
                }
                else if (ActiveGameMode == TttGameMode.Murder)
                {
                    if (s.Role == TttRole.Traitor)
                    {
                        GrantRoundItem(s, TttWeaponIds.MurderKnife);
                    }
                    else if (s.Role == TttRole.Detective)
                    {
                        GrantRoundItem(s, TttWeaponIds.MurderCrossbow);
                        GrantRoundItem(s, "BoltBone");
                    }
                }
                else if (ActiveGameMode == TttGameMode.Hunter && s.Role == TttRole.Hunter)
                {
                    GrantRoundItem(s, TttShopItemIds.Disguiser);
                    GrantRoundItem(s, TttShopItemIds.AssassinDagger);
                    GrantRoundItem(s, TttWeaponIds.SmokeBomb);
                }
                else if (ActiveGameMode == TttGameMode.Duel)
                {
                    GrantRoundItem(s, TttWeaponIds.Arbalest);
                    GrantRoundItem(s, TttWeaponIds.Crowbar);
                    GrantRoundItem(s, "BoltBone");
                }

                if (goldenCrossbowsOnly && s.IsAlive)
                {
                    GrantRoundItem(s, TttWeaponIds.InstagibCrossbow);
                    GrantRoundItem(s, "BoltBone");
                }
            }

            BroadcastPhantomHaunts();
            BroadcastModeAuraSync();
            if (IsClassicTttFamily(ActiveGameMode))
            {
                _trapController.SendButtonsToTraitors(playerList, now, !CanSendNetwork);
            }
            else
            {
                _trapController.ClearButtonsForAllPeers(playerList, !CanSendNetwork);
            }

            if (CanSendNetwork)
            {
                SendArenaSyncAllSafe(BuildArenaSyncPacket());
            }

            OnActiveStarted?.Invoke(CurrentRoundId);
            BroadcastTailoredRoundStates();
            BroadcastTailoredRosters();
        }

        private void StartPost(WinningTeam winner, string reason, float now)
        {
            if (CanSendNetwork)
            {
                SyncSettingsFromTttConfigSafe();
                _configSyncedOnce = true;
            }

            bool applyClassicKarma = IsClassicTttFamily(ActiveGameMode) && !IsWarmupDuelActive;

            CurrentPhase = RoundPhase.Post;
            LastWinningTeam = winner;
            RemainingSeconds = Settings.PostSeconds;
            _stateSyncAccum = 0f;
            _nextSpiritEchoWorldTime = 0f;
            _winCheckPending = false;
            _serverFireZones.Clear();
            ClearAllMediumSpiritEchoes();
            CancelAllActiveRavenScouts();
            ClearSabotageStates(broadcastIfActive: true);
            _meadPoisonWarningSent.Clear();
            _pendingMidRoundRespawns.Clear();
            _armedMurderBystanders.Clear();
            ResetValheimTwistsForRound();

            _trapController.ClearButtonsForAllPeers(_sessions.Values, !CanSendNetwork);

            var participants = new List<PlayerSessionState>(_sessions.Count);
            var entries = new List<RoundSummaryEntry>(_sessions.Count + _disconnectedRoundEntries.Count);
            var autoKickCandidates = new List<(ulong SteamId, string Name)>();

            foreach (PlayerSessionState s in _sessions.Values)
            {
                s.HauntedByPhantomSteamId = 0UL;
                s.HauntingKillerSteamId = 0UL;

                if (s.DisguiserActive || s.HasDisguiser)
                {
                    s.DisguiserActive = false;
                    if (CanSendNetwork)
                    {
                        SendDisguiserSyncFilteredSafe(s.SteamId, active: false, includeProximityNonTraitors: true, forceAllPublic: true);
                    }
                }

                if (s.Role == TttRole.None)
                {
                    continue;
                }

                participants.Add(s);

                if (applyClassicKarma && !_friendlyFireOffenders.Contains(s.SteamId))
                {
                    s.Karma = _karmaManager.ApplyCleanRoundBonus(
                        s.SteamId,
                        Settings.KarmaCleanRoundBonus,
                        Settings.MinKarma,
                        Settings.StartingKarma);
                }

                if (applyClassicKarma && Settings.KarmaAutoKickEnabled && !s.IsBot)
                {
                    bool isAdminExempt = AdminExemptOverrideForTest != null
                        ? AdminExemptOverrideForTest(s.SteamId)
                        : (CanSendNetwork && TttAdminCommands.IsAuthorizedAdmin(s.PeerId, s.SteamId));

                    if (KarmaManager.ShouldAutoKick(s.Karma, Settings.KarmaAutoKickEnabled, Settings.KarmaKickThreshold, isAdminExempt))
                    {
                        autoKickCandidates.Add((s.SteamId, s.PlayerName));
                    }
                }

                int before = _karmaBeforeRound.TryGetValue(s.SteamId, out int kb) ? kb : s.Karma;
                int kills = _roundKills.TryGetValue(s.SteamId, out int kc) ? kc : 0;

                entries.Add(new RoundSummaryEntry
                {
                    SteamId = s.SteamId,
                    Name = s.PlayerName,
                    Role = s.Role,
                    Survived = s.IsAlive,
                    Kills = kills,
                    KarmaBefore = before,
                    KarmaAfter = s.Karma
                });
            }

            for (int i = 0; i < _disconnectedRoundEntries.Count; i++)
            {
                entries.Add(_disconnectedRoundEntries[i]);
            }

            if (applyClassicKarma && CanSendNetwork && Settings.PersistKarmaJson)
            {
                _karmaManager.Save();
            }

            MapVoteStatePacket voteState = IsWarmupDuelActive
                ? MapRotation.GetCurrentState()
                : MapRotation.OnRoundEnded();
            if (!IsWarmupDuelActive && Settings.EnableModeVote)
            {
                MapRotation.StartModeVote(Settings.AllowedGameModes, ActiveGameMode);
            }
            else
            {
                MapRotation.CloseModeVote();
            }

            string nextArenaName;
            if (IsWarmupDuelActive)
            {
                nextArenaName = MapRotation.CurrentArenaName;
            }
            else if (MapRotation.IsVoteOpen)
            {
                nextArenaName = "Vote Open";
            }
            else if (MapRotation.RoundsPlayedOnCurrentArena >= MapRotation.RoundsPerArena && MapRotation.Pool.Count >= 2)
            {
                nextArenaName = MapRotation.PeekSequentialNextArena();
            }
            else
            {
                nextArenaName = MapRotation.CurrentArenaName;
            }

            string presetLabel = BuildCurrentConfigSnapshot().PresetLabel;
            var summary = new RoundSummaryData
            {
                RoundId = CurrentRoundId,
                Winner = winner,
                WinReason = reason,
                Players = entries,
                KillTimeline = new List<string>(_killTimeline),
                Accolades = ComputeRoundAccolades(participants, _roundKills, winner),
                NextArenaName = nextArenaName,
                ActiveMode = ActiveGameMode,
                ActiveMutators = ActiveMutators,
                PresetLabel = presetLabel,
                ModeVoteCandidates = MapRotation.GetModeVoteCandidates(),
                ModeVoteTallies = MapRotation.GetModeVoteTallies()
            };

            LastRoundSummary = summary;

            if (CanSendNetwork)
            {
                SendRoundSummaryAllSafe(summary);
                if (!IsWarmupDuelActive && MapRotation.IsVoteOpen)
                {
                    SendMapVoteOptionsAllSafe(voteState);
                }
            }

            BroadcastPhantomHaunts();
            BroadcastModeAuraSync();
            OnPostStarted?.Invoke(summary);
            PublishPartyHubRoundCompleted(winner, summary);
            BroadcastTailoredRoundStates();
            BroadcastTailoredRosters();

            for (int i = 0; i < autoKickCandidates.Count; i++)
            {
                (ulong kickSteamId, string kickName) = autoKickCandidates[i];
                OnAutoKickRequested?.Invoke(kickSteamId, kickName);
                if (CanSendNetwork)
                {
                    KickPlayerSafe(kickName);
                }
            }

            _ = now;
        }

        private void ResolveActiveTimeoutWin(float now)
        {
            switch (ActiveGameMode)
            {
                case TttGameMode.Infection:
                {
                    int aliveSurvivors = 0;
                    foreach (PlayerSessionState s in _sessions.Values)
                    {
                        if (s.IsAlive && s.Role.IsInnocentTeam())
                        {
                            aliveSurvivors++;
                        }
                    }

                    if (aliveSurvivors > 0)
                    {
                        StartPost(WinningTeam.Innocents, "Survivors outlasted the Draugr Infection!", now);
                    }
                    else
                    {
                        StartPost(WinningTeam.Infected, "All Survivors have been infected!", now);
                    }
                    break;
                }

                case TttGameMode.Murder:
                    StartPost(WinningTeam.Innocents, "Bystanders survived until time expired.", now);
                    break;

                case TttGameMode.Hunter:
                    StartPost(WinningTeam.Innocents, "Survivors outlasted the Shadow Hunter!", now);
                    break;

                case TttGameMode.Duel:
                    StartPost(WinningTeam.Draw, "Duel time expired.", now);
                    break;

                default:
                {
                    int aliveInnocents = 0;
                    foreach (PlayerSessionState s in _sessions.Values)
                    {
                        if (s.IsAlive && s.Role.IsInnocentTeam())
                        {
                            aliveInnocents++;
                        }
                    }

                    if (aliveInnocents > 0)
                    {
                        StartPost(WinningTeam.Innocents, "Time expired.", now);
                    }
                    else
                    {
                        StartPost(WinningTeam.Draw, "Time expired in a stalemate.", now);
                    }
                    break;
                }
            }
        }

        private bool CheckActiveWinConditions(float now)
        {
            if (CurrentPhase != RoundPhase.Active || _sessions.Count == 0)
            {
                return false;
            }

            switch (ActiveGameMode)
            {
                case TttGameMode.Infection:
                {
                    int aliveSurvivors = 0;
                    int aliveInfected = 0;
                    foreach (PlayerSessionState s in _sessions.Values)
                    {
                        if (!s.IsAlive || s.Role == TttRole.None)
                        {
                            continue;
                        }

                        if (s.Role == TttRole.Infected)
                        {
                            aliveInfected++;
                        }
                        else if (s.Role.IsInnocentTeam())
                        {
                            aliveSurvivors++;
                        }
                    }

                    int pendingInfected = 0;
                    for (int i = 0; i < _pendingMidRoundRespawns.Count; i++)
                    {
                        if (_pendingMidRoundRespawns[i].NewRole == TttRole.Infected)
                        {
                            pendingInfected++;
                        }
                    }

                    if (aliveSurvivors == 0)
                    {
                        StartPost(WinningTeam.Infected, "All Survivors have been infected!", now);
                        return true;
                    }

                    if (aliveInfected == 0 && pendingInfected == 0)
                    {
                        StartPost(WinningTeam.Innocents, "All Infected eliminated.", now);
                        return true;
                    }

                    return false;
                }

                case TttGameMode.Murder:
                {
                    int aliveMurderers = 0;
                    int aliveNonMurderers = 0;
                    foreach (PlayerSessionState s in _sessions.Values)
                    {
                        if (!s.IsAlive || s.Role == TttRole.None)
                        {
                            continue;
                        }

                        if (s.Role == TttRole.Traitor)
                        {
                            aliveMurderers++;
                        }
                        else
                        {
                            aliveNonMurderers++;
                        }
                    }

                    if (aliveMurderers == 0 && aliveNonMurderers > 0)
                    {
                        StartPost(WinningTeam.Innocents, "The Murderer was eliminated!", now);
                        return true;
                    }

                    if (aliveNonMurderers == 0 && aliveMurderers > 0)
                    {
                        StartPost(WinningTeam.Murderer, "The Murderer eliminated all Bystanders!", now);
                        return true;
                    }

                    if (aliveMurderers == 0 && aliveNonMurderers == 0)
                    {
                        StartPost(WinningTeam.Draw, "All combatants eliminated.", now);
                        return true;
                    }

                    return false;
                }

                case TttGameMode.Hunter:
                {
                    int aliveHunters = 0;
                    int aliveSurvivors = 0;
                    foreach (PlayerSessionState s in _sessions.Values)
                    {
                        if (!s.IsAlive || s.Role == TttRole.None)
                        {
                            continue;
                        }

                        if (s.Role == TttRole.Hunter)
                        {
                            aliveHunters++;
                        }
                        else
                        {
                            aliveSurvivors++;
                        }
                    }

                    if (aliveHunters == 0 && aliveSurvivors > 0)
                    {
                        StartPost(WinningTeam.Innocents, "The Shadow Hunter was slain!", now);
                        return true;
                    }

                    if (aliveSurvivors == 0 && aliveHunters > 0)
                    {
                        StartPost(WinningTeam.Hunter, "The Shadow Hunter eliminated all Survivors!", now);
                        return true;
                    }

                    if (aliveHunters == 0 && aliveSurvivors == 0)
                    {
                        StartPost(WinningTeam.Draw, "All combatants eliminated.", now);
                        return true;
                    }

                    return false;
                }

                case TttGameMode.Duel:
                {
                    int aliveCount = 0;
                    PlayerSessionState? lastAlive = null;
                    foreach (PlayerSessionState s in _sessions.Values)
                    {
                        if (!s.IsAlive || s.Role == TttRole.None)
                        {
                            continue;
                        }

                        aliveCount++;
                        lastAlive = s;
                    }

                    if (aliveCount == 1)
                    {
                        string winnerName = lastAlive?.PlayerName ?? "Champion";
                        StartPost(WinningTeam.Duelist, $"{winnerName} won the Duel!", now);
                        return true;
                    }

                    if (aliveCount == 0)
                    {
                        StartPost(WinningTeam.Draw, "All duelists fell!", now);
                        return true;
                    }

                    return false;
                }

                default:
                {
                    int aliveTraitors = 0;
                    int aliveInnocents = 0;
                    int aliveJackals = 0;

                    foreach (PlayerSessionState s in _sessions.Values)
                    {
                        // Living Jester and Swapper are neutral and MUST NOT prevent factions from winning.
                        if (!s.IsAlive ||
                            s.Role == TttRole.None ||
                            s.Role == TttRole.Jester ||
                            s.Role == TttRole.Swapper)
                        {
                            continue;
                        }

                        if (s.Role == TttRole.Traitor)
                        {
                            aliveTraitors++;
                        }
                        else if (s.Role == TttRole.Jackal)
                        {
                            aliveJackals++;
                        }
                        else if (s.Role.IsInnocentTeam())
                        {
                            aliveInnocents++;
                        }
                    }

                    if (aliveJackals > 0 && aliveTraitors == 0 && aliveInnocents == 0)
                    {
                        StartPost(WinningTeam.Jackal, "The Jackal eliminated every rival!", now);
                        return true;
                    }

                    if (aliveInnocents > 0 && aliveTraitors == 0 && aliveJackals == 0)
                    {
                        string reason = ActiveGameMode == TttGameMode.JackalHunt
                            ? "All Traitors and the Jackal eliminated."
                            : "All Traitors eliminated.";
                        StartPost(WinningTeam.Innocents, reason, now);
                        return true;
                    }

                    if (aliveTraitors > 0 && aliveInnocents == 0 && aliveJackals == 0)
                    {
                        StartPost(WinningTeam.Traitors, "All Innocents eliminated.", now);
                        return true;
                    }

                    if (aliveTraitors == 0 && aliveInnocents == 0 && aliveJackals == 0)
                    {
                        StartPost(WinningTeam.Draw, "All combatants eliminated.", now);
                        return true;
                    }

                    return false;
                }
            }
        }

        private void AwardTraitorAttritionCreditIfEligible()
        {
            if (_traitorMilestoneAwarded || _initialInnocentCount <= 0 || !IsClassicTttFamily(ActiveGameMode))
            {
                return;
            }

            if ((float)_casualtyInnocentSteamIds.Count / _initialInnocentCount >= 0.35f)
            {
                _traitorMilestoneAwarded = true;
                int bonus = Math.Max(0, Settings.TraitorMilestoneCredits);
                if (bonus <= 0)
                {
                    return;
                }

                foreach (PlayerSessionState s in _sessions.Values)
                {
                    if (s.IsAlive && s.Role == TttRole.Traitor)
                    {
                        s.Credits += bonus;
                        if (CanSendNetwork && !s.IsBot && s.PeerId != 0L)
                        {
                            SendCreditUpdateSafe(s.PeerId, s.Credits, "innocent_casualties_35pct");
                        }
                    }
                }
            }
        }

        private void TickRadarScans(float now)
        {
            float radarInterval = Math.Max(5.0f, Settings.RadarIntervalSeconds);
            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (!s.IsAlive || !s.HasRadar)
                {
                    continue;
                }

                if (s.NextRadarPingWorldTime <= 0f || now >= s.NextRadarPingWorldTime)
                {
                    s.NextRadarPingWorldTime = now + radarInterval;
                    if (CanSendNetwork && !s.IsBot && s.PeerId != 0L)
                    {
                        List<RadarBlipInfo> blips = BuildRadarBlipsForViewer(s.SteamId);
                        SendRadarPingSafe(s.PeerId, blips);
                    }
                }
            }
        }

        private void BroadcastTailoredRoundStates(bool privilegedOnly = false)
        {
            if (!CanSendNetwork)
            {
                return;
            }

            bool hasteEnabled = Settings.HasteEnabled && IsClassicTttFamily(ActiveGameMode);

            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (s.IsBot || s.PeerId == 0L)
                {
                    continue;
                }

                if (privilegedOnly && s.IsAlive && s.Role != TttRole.Traitor)
                {
                    continue;
                }

                bool canSeeRealClock =
                    s.Role == TttRole.Traitor ||
                    !s.IsAlive ||
                    CurrentPhase != RoundPhase.Active ||
                    !IsClassicTttFamily(ActiveGameMode);

                var pkt = new RoundStatePacket
                {
                    RoundId = CurrentRoundId,
                    Phase = CurrentPhase,
                    RemainingSeconds = canSeeRealClock
                        ? Math.Max(0f, RemainingSeconds)
                        : Math.Max(0f, _baseClockRemainingSeconds),
                    IsHaste = hasteEnabled && CurrentPhase == RoundPhase.Active,
                    HasteAddedSeconds = canSeeRealClock ? _hasteAddedTotalSeconds : 0f,
                    LocalIsDead = !s.IsAlive,
                    ActiveMode = ActiveGameMode,
                    ActiveMutators = ActiveMutators
                };

                SendRoundStateSafe(s.PeerId, pkt);
            }
        }

        private void BroadcastSpectatorTargets()
        {
            if (!CanSendNetwork)
            {
                return;
            }

            bool hasDeadHuman = false;
            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (!s.IsAlive && !s.IsBot && s.PeerId != 0L)
                {
                    hasDeadHuman = true;
                    break;
                }
            }

            if (!hasDeadHuman)
            {
                return;
            }

            List<SpectatorTargetInfo> targets = BuildSpectatorTargets();

            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (!s.IsAlive && !s.IsBot && s.PeerId != 0L)
                {
                    SendSpectatorTargetsSafe(s.PeerId, targets);
                }
            }
        }

        private static HealthBracket ComputeHealthBracket(float currentHp, float maxHp)
        {
            float pct = maxHp > 0f ? (currentHp / maxHp) * 100f : 0f;
            if (pct >= 90f) return HealthBracket.Healthy;
            if (pct >= 70f) return HealthBracket.Hurt;
            if (pct >= 45f) return HealthBracket.Wounded;
            if (pct >= 20f) return HealthBracket.BadlyWounded;
            return HealthBracket.NearDeath;
        }

        private static bool IsRpcRateLimited(
            Dictionary<ulong, float> map,
            ulong steamId,
            float now,
            float cooldownSeconds)
        {
            if (now > 0f)
            {
                if (map.TryGetValue(steamId, out float last) && (now - last) < cooldownSeconds)
                {
                    return true;
                }

                map[steamId] = now;
            }

            return false;
        }

        internal void HandleServerSearchCorpse(ulong searcherSteamId, int corpseUid, bool covert)
        {
            if (CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            if (IsRpcRateLimited(_lastSearchCorpseTime, searcherSteamId, GetWorldTime(), SearchCorpseCooldownSeconds))
            {
                return;
            }

            if (!_sessions.TryGetValue(searcherSteamId, out PlayerSessionState? searcher))
            {
                return;
            }

            if (!_corpses.TryGetValue(corpseUid, out CorpseMetadata? meta))
            {
                return;
            }

            // Restrict covert inspection strictly to Traitors or dead spectators BEFORE range or mine effects.
            if (covert && searcher.IsAlive && searcher.Role != TttRole.Traitor)
            {
                return;
            }

            if (searcher.IsAlive)
            {
                float maxRange = (!covert && searcher.HasBinoculars)
                    ? BinocularsInspectRangeMeters
                    : TttConstants.MaxInteractionDistanceMeters;
                float distSq = DistanceSquared(
                    searcher.LastX, searcher.LastY, searcher.LastZ,
                    meta.PosX, meta.PosY, meta.PosZ);
                if (distSq > maxRange * maxRange)
                {
                    return;
                }
            }

            // Draugr Corpse Mine detonation on living non-Traitor inspection.
            if (_trappedCorpses.TryGetValue(corpseUid, out ulong planterSteamId) &&
                searcher.IsAlive &&
                searcher.Role != TttRole.Traitor)
            {
                _trappedCorpses.Remove(corpseUid);
                _corpses.Remove(corpseUid);
                _dnaTracker.RemoveSamplesForCorpse(corpseUid, ownerFsm: this);
                ClearPhantomHauntForVictim(meta.VictimSteamId, "Corpse Mine Detonated");

                if (CanSendNetwork)
                {
                    SendCorpseBurnedAllSafe(corpseUid);
                }

                OnServerCorpseRemoved?.Invoke(corpseUid);
                SendTraitorHazardHintsToTraitors();

                float blastX = meta.PosX;
                float blastY = meta.PosY;
                float blastZ = meta.PosZ;
                float radiusSq = CorpseMineBlastRadiusMeters * CorpseMineBlastRadiusMeters;

                _hazardVictimScratch.Clear();
                foreach (PlayerSessionState s in _sessions.Values)
                {
                    if (!s.IsAlive)
                    {
                        continue;
                    }

                    if (DistanceSquared(s.LastX, s.LastY, s.LastZ, blastX, blastY, blastZ) <= radiusSq)
                    {
                        _hazardVictimScratch.Add(s.SteamId);
                    }
                }

                for (int i = 0; i < _hazardVictimScratch.Count; i++)
                {
                    ApplyServerHazardDamage(
                        _hazardVictimScratch[i],
                        CorpseMineBlastDamage,
                        planterSteamId,
                        "Draugr Corpse Mine",
                        ignoreArmor: true);
                }

                return;
            }

            float now = GetWorldTime();
            meta.TimeSinceDeathSeconds = Math.Max(0f, now - meta.DeathWorldTime);
            bool hasDna = _dnaTracker.HasActiveDna(corpseUid, now, out float dnaRemaining);

            bool blockedByDetectiveOnly =
                !covert &&
                searcher.IsAlive &&
                !meta.IsPubliclyConfirmed &&
                Settings.CorpseConfirmMode == CorpseConfirmMode.DetectiveOnly &&
                searcher.Role != TttRole.Detective &&
                HasAnyLivingDetective();

            if (blockedByDetectiveOnly)
            {
                if (CanSendNetwork && !searcher.IsBot && searcher.PeerId != 0L)
                {
                    SendReceiveChatSafe(
                        searcher.PeerId,
                        ChatChannel.System,
                        "Corpse",
                        0,
                        "Only a Detective can publicly confirm bodies!");
                    SendOpenCorpseUiSafe(
                        searcher.PeerId,
                        meta,
                        isPublicConfirm: false,
                        hasDna: false,
                        dnaRemainingSec: 0f);
                }

                return;
            }

            if (!covert && searcher.IsAlive)
            {
                if (!meta.IsPubliclyConfirmed)
                {
                    meta.IsPubliclyConfirmed = true;
                    searcher.CorpsesIdentified++;

                    if (_sessions.TryGetValue(meta.VictimSteamId, out PlayerSessionState? victimSession))
                    {
                        victimSession.CorpseConfirmed = true;
                        if (victimSession.HasDisguiser && CanSendNetwork)
                        {
                            SendDisguiserSyncFilteredSafe(
                                victimSession.SteamId,
                                active: false,
                                includeProximityNonTraitors: true,
                                forceAllPublic: true);
                        }
                    }

                    if (CanSendNetwork)
                    {
                        PublishConfirmedCorpseMetadataToZdoSafe(meta);
                    }

                    OnCorpsePubliclyConfirmed?.Invoke(meta);

                    int confirmBonus = Math.Max(0, Settings.DetectiveConfirmTraitorCredits);
                    if (meta.VictimRole == TttRole.Traitor && confirmBonus > 0)
                    {
                        foreach (PlayerSessionState s in _sessions.Values)
                        {
                            if (s.IsAlive && s.Role == TttRole.Detective)
                            {
                                s.Credits += confirmBonus;
                                if (CanSendNetwork && !s.IsBot && s.PeerId != 0L)
                                {
                                    SendCreditUpdateSafe(s.PeerId, s.Credits, "confirmed_traitor");
                                }
                            }
                        }
                    }

                    if (CanSendNetwork)
                    {
                        string toast = $"{searcher.PlayerName} confirmed the body of {meta.VictimName} ({meta.VictimRole}).";
                        foreach (PlayerSessionState s in _sessions.Values)
                        {
                            if (!s.IsBot && s.PeerId != 0L)
                            {
                                SendReceiveChatSafe(s.PeerId, ChatChannel.System, "Corpse", 0, toast);
                            }
                        }
                    }

                    BroadcastTailoredRosters();
                }

                // Send corpse inspection UI strictly to the inspecting player (no global modal spam).
                if (CanSendNetwork && !searcher.IsBot && searcher.PeerId != 0L)
                {
                    bool showDna = hasDna && searcher.Role == TttRole.Detective;
                    SendOpenCorpseUiSafe(
                        searcher.PeerId,
                        meta,
                        isPublicConfirm: true,
                        hasDna: showDna,
                        dnaRemainingSec: showDna ? dnaRemaining : 0f);
                }
            }
            else if (CanSendNetwork && !searcher.IsBot && searcher.PeerId != 0L)
            {
                bool showDna = hasDna && searcher.Role == TttRole.Detective && searcher.IsAlive;
                SendOpenCorpseUiSafe(
                    searcher.PeerId,
                    meta,
                    isPublicConfirm: false,
                    hasDna: showDna,
                    dnaRemainingSec: showDna ? dnaRemaining : 0f);
            }
        }

        private bool HasAnyLivingDetective()
        {
            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (s.IsAlive && s.Role == TttRole.Detective)
                {
                    return true;
                }
            }

            return false;
        }

        public ulong ResolveEffectiveCorpseDnaForBot(int corpseUid, float nowWorldTime)
        {
            if (!_corpses.TryGetValue(corpseUid, out CorpseMetadata? meta))
            {
                return 0UL;
            }

            ulong byUid = TttValheimTwistsRuntime.FramingVials.ResolveCorpseDnaByUid(
                corpseUid,
                meta.KillerSteamId,
                nowWorldTime,
                out bool framedByUid);
            if (framedByUid)
            {
                return byUid;
            }

            if (meta.KillerSteamId == 0UL)
            {
                return 0UL;
            }

            return TttValheimTwistsRuntime.FramingVials.ResolveEffectiveCorpseDnaKiller(
                meta.KillerSteamId,
                meta.DeathWorldTime,
                nowWorldTime,
                out _);
        }

        internal void HandleServerSampleDna(ulong detectiveSteamId, int corpseUid)
        {
            if (CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            if (!_sessions.TryGetValue(detectiveSteamId, out PlayerSessionState? detective) ||
                !detective.IsAlive ||
                detective.Role != TttRole.Detective ||
                !detective.HasDnaScanner)
            {
                return;
            }

            if (!_corpses.TryGetValue(corpseUid, out CorpseMetadata? meta))
            {
                return;
            }

            float distSq = DistanceSquared(
                detective.LastX, detective.LastY, detective.LastZ,
                meta.PosX, meta.PosY, meta.PosZ);
            if (distSq > TttConstants.MaxInteractionDistanceMeters * TttConstants.MaxInteractionDistanceMeters)
            {
                return;
            }

            float now = GetWorldTime();
            if (_dnaTracker.HasActiveDna(corpseUid, now, out float remainingDnaSec))
            {
                ulong effectiveKiller = ResolveEffectiveCorpseDnaForBot(corpseUid, now);
                if (effectiveKiller != 0UL)
                {
                    _dnaTracker.RecordKill(
                        corpseUid,
                        effectiveKiller,
                        killDistanceMeters: 0f,
                        nowWorldTime: now,
                        baseDurationSeconds: remainingDnaSec,
                        decayPerMeter: 0f,
                        minFloorSeconds: remainingDnaSec);
                }
            }

            if (_dnaTracker.TryStartSample(detectiveSteamId, corpseUid, now, out _))
            {
                _dnaTracker.Tick(now, _lookupAlivePosDelegate, _lookupDecoyPosDelegate, ownerFsm: this);
            }
        }

        private void HandleServerActivateTraitorButton(ulong steamId, int buttonId)
        {
            _trapController.TryActivateButton(steamId, buttonId, GetWorldTime(), this);
        }

        private void HandleServerActivateTester(ulong steamId, string testerId)
        {
            float now = GetWorldTime();
            bool wasSabotaged = _trapController.IsTesterSabotaged(testerId);
            PlayerSessionState? chamberSubject = FindSingleTesterSubjectForBotNotice(testerId, out float tx, out float ty, out float tz);

            if (_trapController.TryActivateTester(steamId, testerId, now, this, out string failReason))
            {
                if (chamberSubject != null)
                {
                    bool isTraitorRed = (chamberSubject.Role == TttRole.Traitor) ^ wasSabotaged;
                    ActiveBotManager.RecordTesterResult(chamberSubject.SteamId, isTraitorRed, tx, ty, tz, this);
                }
                return;
            }

            if (!string.IsNullOrEmpty(failReason) &&
                CanSendNetwork &&
                _sessions.TryGetValue(steamId, out PlayerSessionState? activator) &&
                activator.IsAlive &&
                activator.PeerId != 0L)
            {
                SendReceiveChatSafe(activator.PeerId, ChatChannel.System, "Tester", 0, failReason);
            }
        }

        private PlayerSessionState? FindSingleTesterSubjectForBotNotice(
            string testerId,
            out float tx,
            out float ty,
            out float tz)
        {
            tx = 0f;
            ty = 0f;
            tz = 0f;
            if (string.IsNullOrWhiteSpace(testerId))
            {
                return null;
            }

            IReadOnlyList<(string Id, float X, float Y, float Z)> testers = _trapController.GetTesters();
            bool foundTester = false;
            for (int i = 0; i < testers.Count; i++)
            {
                if (string.Equals(testers[i].Id, testerId.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    tx = testers[i].X;
                    ty = testers[i].Y;
                    tz = testers[i].Z;
                    foundTester = true;
                    break;
                }
            }

            if (!foundTester)
            {
                return null;
            }

            float scanRadius = _trapController.GetTesterScanRadius(testerId);
            float radiusSq = scanRadius * scanRadius;
            PlayerSessionState? subject = null;
            int count = 0;
            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (!s.IsAlive || TttBotManager.IsDraugrThrallSteamId(s.SteamId))
                {
                    continue;
                }

                if (DistanceSquared(s.LastX, s.LastY, s.LastZ, tx, ty, tz) <= radiusSq)
                {
                    subject = s;
                    count++;
                    if (count > 1)
                    {
                        return null;
                    }
                }
            }

            return count == 1 ? subject : null;
        }

        public bool GrantFireBombCharge(ulong steamId, int count = 1)
        {
            if (count <= 0 || !_sessions.TryGetValue(steamId, out PlayerSessionState? session))
            {
                return false;
            }

            session.FireBombCharges = Math.Min(10, Math.Max(0, session.FireBombCharges) + count);
            return true;
        }

        internal void HandleServerFireBombDeploy(ulong ownerSteamId, float x, float y, float z)
        {
            if (CurrentPhase != RoundPhase.Active || !IsFinite(x) || !IsFinite(y) || !IsFinite(z))
            {
                return;
            }

            if (!_sessions.TryGetValue(ownerSteamId, out PlayerSessionState? owner) || !owner.IsAlive)
            {
                return;
            }

            if (owner.FireBombCharges <= 0)
            {
                return;
            }

            float now = GetWorldTime();
            if ((now - owner.LastFireBombDeployTime) < FireBombDeployCooldownSeconds)
            {
                return;
            }

            const float maxThrowRangeSq = FireBombMaxDeployRangeMeters * FireBombMaxDeployRangeMeters;
            if (DistanceSquared(owner.LastX, owner.LastY, owner.LastZ, x, y, z) > maxThrowRangeSq)
            {
                return;
            }

            owner.FireBombCharges--;
            owner.LastFireBombDeployTime = now;
            RegisterServerFireBomb(ownerSteamId, x, y, z);
        }

        public void OnHunterDaggerConsumed(ulong hunterSteamId)
        {
            if (CurrentPhase != RoundPhase.Active || ActiveGameMode != TttGameMode.Hunter)
            {
                return;
            }

            if (_sessions.TryGetValue(hunterSteamId, out PlayerSessionState? hunter) &&
                hunter.IsAlive &&
                hunter.Role == TttRole.Hunter)
            {
                hunter.HasAssassinDagger = false;
                hunter.HunterDaggerReadyAt = GetWorldTime() + HunterDaggerRechargeSeconds;
            }
        }

        private void TickHunterModeAbilities(float now)
        {
            if (CurrentPhase != RoundPhase.Active || ActiveGameMode != TttGameMode.Hunter)
            {
                return;
            }

            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (!s.IsAlive || s.Role != TttRole.Hunter)
                {
                    continue;
                }

                if (!s.HasAssassinDagger && s.HunterDaggerReadyAt > 0f && now >= s.HunterDaggerReadyAt)
                {
                    s.HasAssassinDagger = true;
                    s.HunterDaggerReadyAt = 0f;
                    GrantRoundItem(s, TttShopItemIds.AssassinDagger);
                    if (CanSendNetwork && !s.IsBot && s.PeerId != 0L)
                    {
                        SendReceiveChatSafe(
                            s.PeerId,
                            ChatChannel.System,
                            "Hunter",
                            0,
                            "Your Runic Assassin Dagger has recharged!");
                    }
                }

                if (s.HunterSmokeNextAt > 0f && now >= s.HunterSmokeNextAt)
                {
                    s.HunterSmokeNextAt = now + HunterSmokeReplenishSeconds;
                    GrantRoundItem(s, TttWeaponIds.SmokeBomb);
                }
            }
        }

        internal static (float X, float Y, float Z) ComputeMurderCrossbowDropPosition(
            float originX,
            float originY,
            float originZ,
            float forwardX,
            float forwardZ,
            float offsetMeters = MurderCrossbowDropOffsetMeters)
        {
            float fx = IsFinite(forwardX) ? forwardX : 1f;
            float fz = IsFinite(forwardZ) ? forwardZ : 0f;
            float lenSq = fx * fx + fz * fz;
            if (lenSq < 1e-6f)
            {
                fx = 1f;
                fz = 0f;
            }
            else
            {
                float inv = 1f / (float)Math.Sqrt(lenSq);
                fx *= inv;
                fz *= inv;
            }

            return (originX + fx * offsetMeters, originY + 0.35f, originZ + fz * offsetMeters);
        }

        internal static bool IsRangedWeaponPrefab(string prefab)
        {
            return string.Equals(prefab, TttWeaponIds.Arbalest, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(prefab, TttWeaponIds.HuntsmanBow, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(prefab, TttWeaponIds.DvergrRepeater, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(prefab, TttWeaponIds.Blunderbuss, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(prefab, TttWeaponIds.FrostCrossbow, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(prefab, TttWeaponIds.MurderCrossbow, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(prefab, TttWeaponIds.InstagibCrossbow, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(prefab, TttWeaponIds.ThrowingKnives, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(prefab, TttShopItemIds.SilencedBow, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(prefab, TttShopItemIds.GoldenCrossbow, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(prefab, TttShopItemIds.MisfireCrossbow, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(prefab, TttShopItemIds.FlareGun, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsHeavyMeleeWeaponPrefab(string prefab)
        {
            return string.Equals(prefab, TttWeaponIds.Battleaxe, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(prefab, TttWeaponIds.SkirmishSpear, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(prefab, TttShopItemIds.Harpoon, StringComparison.OrdinalIgnoreCase);
        }

        internal void HandleServerWeaponPickup(ulong steamId, string prefabName)
        {
            if (steamId == 0UL || string.IsNullOrWhiteSpace(prefabName))
            {
                return;
            }

            if (!_sessions.TryGetValue(steamId, out PlayerSessionState? session) || !session.IsAlive)
            {
                return;
            }

            string prefab = prefabName.Trim();
            if (string.Equals(prefab, TttWeaponIds.MurderCrossbow, StringComparison.OrdinalIgnoreCase))
            {
                session.HasRangedWeapon = true;
                if (CurrentPhase == RoundPhase.Active &&
                    ActiveGameMode == TttGameMode.Murder &&
                    session.Role != TttRole.Traitor &&
                    session.Role != TttRole.None)
                {
                    _armedMurderBystanders.Add(steamId);
                    for (int i = 0; i < 8; i++)
                    {
                        GrantRoundItem(session, "BoltBone");
                    }
                }

                return;
            }

            if (string.Equals(prefab, TttWeaponIds.FireBomb, StringComparison.OrdinalIgnoreCase))
            {
                session.FireBombCharges = Math.Min(10, Math.Max(0, session.FireBombCharges) + 1);
                return;
            }

            if (string.Equals(prefab, TttWeaponIds.Discombobulator, StringComparison.OrdinalIgnoreCase))
            {
                session.DiscombobulatorCharges = Math.Min(10, Math.Max(0, session.DiscombobulatorCharges) + 1);
                return;
            }

            if (IsRangedWeaponPrefab(prefab))
            {
                session.HasRangedWeapon = true;
                return;
            }

            if (IsHeavyMeleeWeaponPrefab(prefab))
            {
                session.HasHeavyMeleeWeapon = true;
            }
        }

        internal static string BuildQuickCalloutText(int calloutId, string? targetName)
        {
            return TttCalloutCatalog.IsValidId(calloutId)
                ? TttCalloutCatalog.FormatCalloutBody(calloutId, targetName)
                : string.Empty;
        }

        internal void HandleServerQuickCallout(ulong senderSteamId, int calloutId, string targetName, bool isTeamRadio)
        {
            if (!TttCalloutCatalog.IsValidId(calloutId))
            {
                return;
            }

            if (!_sessions.TryGetValue(senderSteamId, out PlayerSessionState? sender) || !sender.IsAlive)
            {
                // Zero-Leak: dead players can NEVER emit quick-callouts to living players.
                return;
            }

            float now = GetWorldTime();
            if (_lastQuickCalloutTime.TryGetValue(senderSteamId, out float lastSent) &&
                (now - lastSent) < QuickCalloutCooldownSeconds)
            {
                return;
            }

            string cleanTarget = TttTextSanitizer.SanitizeRichText(targetName, 36);
            string formatted = TttCalloutCatalog.FormatBroadcastMessage(calloutId, sender.PlayerName, cleanTarget);
            if (formatted.Length == 0)
            {
                return;
            }

            _lastQuickCalloutTime[senderSteamId] = now;

            bool useTeamRadio = isTeamRadio &&
                                CurrentPhase == RoundPhase.Active &&
                                sender.Role.IsAdversaryRadioRole() &&
                                (sender.Role != TttRole.Traitor || Settings.TraitorRadioEnabled);

            if (!useTeamRadio && sender.Role == TttRole.Detective)
            {
                ActiveBotManager.RecordDetectiveCallout(senderSteamId, cleanTarget, calloutId, this);
            }

            var pkt = new QuickCalloutPacket
            {
                SenderSteamId = sender.SteamId,
                SenderName = sender.PlayerName,
                CalloutId = calloutId,
                TargetName = cleanTarget,
                FormattedMessage = formatted,
                PosX = sender.LastX,
                PosY = sender.LastY,
                PosZ = sender.LastZ,
                IsTeamRadio = useTeamRadio
            };

            const float rangeSq = QuickCalloutRangeMeters * QuickCalloutRangeMeters;
            foreach (PlayerSessionState recipient in _sessions.Values)
            {
                if (!recipient.IsAlive || recipient.IsBot || recipient.PeerId == 0L)
                {
                    continue;
                }

                bool eligible;
                if (useTeamRadio)
                {
                    eligible = recipient.Role == sender.Role;
                }
                else
                {
                    eligible = DistanceSquared(
                        sender.LastX, sender.LastY, sender.LastZ,
                        recipient.LastX, recipient.LastY, recipient.LastZ) <= rangeSq;
                }

                if (!eligible)
                {
                    continue;
                }

                _lastQuickCalloutsSentForTest.Add((recipient.PeerId, pkt));
                if (CanSendNetwork)
                {
                    SendQuickCalloutToPeerSafe(recipient.PeerId, pkt);
                }
            }
        }

        internal void HandleServerModeVote(ulong steamId, int optionIndex)
        {
            if (CurrentPhase != RoundPhase.Post ||
                !Settings.EnableModeVote ||
                !_sessions.ContainsKey(steamId))
            {
                return;
            }

            if (MapRotation.CastModeVote(steamId, optionIndex, GetWorldTime()) && LastRoundSummary != null)
            {
                LastRoundSummary.ModeVoteCandidates = MapRotation.GetModeVoteCandidates();
                LastRoundSummary.ModeVoteTallies = MapRotation.GetModeVoteTallies();
                if (CanSendNetwork)
                {
                    SendRoundSummaryAllSafe(LastRoundSummary);
                }
            }
        }

        public void DeactivateSessionAndReset()
        {
            _partyHubLegActive = false;
            _partyHubLegTargetRounds = 0;
            _partyHubLegCompletedRounds = 0;
            _partyHubLegMode = null;
            _partyHubLegMutators = null;
            ForcedNextGameMode = null;
            ForcedNextMutators = null;

            if (_hasPrePartyHubSnapshot)
            {
                Settings.DefaultGameMode = _prePartyHubDefaultGameMode;
                if (!string.IsNullOrWhiteSpace(_prePartyHubActiveArenaName))
                {
                    Settings.ActiveArenaName = _prePartyHubActiveArenaName;
                    MapRotation.SetCurrentArena(_prePartyHubActiveArenaName);
                }

                _hasPrePartyHubSnapshot = false;
            }

            ActiveBotManager.ClearBots(this);
            Settings.Enabled = false;
            TttSessionGate.DeactivateServerSession();
            TransitionToWait(suppressArenaEnsure: true);

            if (CanSendNetwork)
            {
                ResetServerReferencePositionSafe();
            }

            MarkConfigDirty();
            BroadcastConfigSync();
            if (CanSendNetwork)
            {
                SendBotSyncAllSafe(Array.Empty<BotSyncEntry>());
            }
        }

        /// <summary>
        /// Authoritative ValheimPartyHub playlist leg launcher. Activates TTT cleanly on any survival
        /// world via TttSessionGate.ActivateServerSession(..., runtimeForce: true) without world-swapping.
        /// </summary>
        public bool StartLegFromPartyHub(IDictionary<string, object>? spec)
        {
            if (TttSessionGate.IsOtherPartyModActive(out _))
            {
                return false;
            }

            if (CanSendNetwork && !IsValheimServerActiveSafe())
            {
                return false;
            }

            string worldName = CanSendNetwork ? GetWorldNameSafe() : "PartyWorld";
            bool isHeadless = CanSendNetwork && IsHeadlessSafe();
            if (!TttSessionGate.ActivateServerSession(worldName, isHeadless, runtimeForce: true))
            {
                return false;
            }

            // Initialize BEFORE applying PartyHub leg overrides so SyncSettingsFromTttConfigSafe()
            // cannot wipe Settings.Enabled or Settings.DefaultGameMode.
            Initialize();

            if (!_partyHubLegActive && !_hasPrePartyHubSnapshot)
            {
                _prePartyHubDefaultGameMode = Settings.DefaultGameMode;
                _prePartyHubActiveArenaName = Settings.ActiveArenaName;
                _hasPrePartyHubSnapshot = true;
            }

            TttGameMode selectedMode = Settings.DefaultGameMode;
            string selectedArena = string.Empty;
            int targetRounds = 2;
            int requestedBots = 0;
            RoundMutator? selectedMutator = null;

            if (spec != null)
            {
                if (TryReadSpecString(spec, "SubMode", out string subModeStr) &&
                    TryParsePartyHubGameMode(subModeStr, out TttGameMode parsedMode))
                {
                    selectedMode = parsedMode;
                }

                if (TryReadSpecString(spec, "Arena", out string arenaStr) &&
                    !string.IsNullOrWhiteSpace(arenaStr) &&
                    !string.Equals(arenaStr.Trim(), "Random", StringComparison.OrdinalIgnoreCase))
                {
                    selectedArena = TttTextSanitizer.SanitizeRichText(arenaStr.Trim(), 64);
                }

                if (TryReadSpecInt(spec, "Rounds", out int parsedRounds))
                {
                    targetRounds = Math.Max(1, Math.Min(10, parsedRounds));
                }

                if (TryReadSpecInt(spec, "Bots", out int parsedBots))
                {
                    requestedBots = Math.Max(0, Math.Min(TttBotManager.MaxBots, parsedBots));
                }

                if (TryReadSpecString(spec, "TwistPreset", out string twistStr) &&
                    !string.IsNullOrWhiteSpace(twistStr) &&
                    TryParsePartyHubMutator(twistStr, out RoundMutator parsedMutator))
                {
                    selectedMutator = parsedMutator;
                }
            }

            Settings.Enabled = true;
            Settings.DefaultGameMode = selectedMode;
            _partyHubLegActive = true;
            _partyHubLegTargetRounds = targetRounds;
            _partyHubLegCompletedRounds = 0;
            _partyHubLegMode = selectedMode;
            _partyHubLegMutators = selectedMutator ?? RoundMutator.None;
            ForcedNextGameMode = selectedMode;
            ForcedNextMutators = _partyHubLegMutators;
            IsRoundPaused = false;

            if (!string.IsNullOrEmpty(selectedArena))
            {
                Settings.ActiveArenaName = selectedArena;
                MapRotation.SetCurrentArena(selectedArena);
                MapRotation.CloseVote();
                OnArenaChanged?.Invoke(selectedArena);
            }

            // Register already-connected human players on dormant PartyWorld before evaluating bot auto-fill.
            if (CanSendNetwork)
            {
                SyncConnectedPeersAndPositionsSafe(syncPeerDirectory: true, checkSyntheticUpgrades: false);
            }

            if (requestedBots > 0)
            {
                ActiveBotManager.SpawnBots(requestedBots, this);
            }

            if (_sessions.Count < 2)
            {
                int autoBots = Math.Max(2 - _sessions.Count, 3);
                ActiveBotManager.SpawnBots(autoBots, this);
            }

            MarkConfigDirty();
            BroadcastConfigSync();

            if (_sessions.Count >= 2)
            {
                StartPrep(GetWorldTime());
            }
            else
            {
                TransitionToWait(suppressArenaEnsure: false);
            }

            return true;
        }

        /// <summary>
        /// Stops an active ValheimPartyHub leg cleanly, restores player state, notifies clients,
        /// and deactivates TttSessionGate so the cross-mod mutex returns to null.
        /// </summary>
        public void StopLegFromPartyHub(string? reason = null)
        {
            _ = reason;
            DeactivateSessionAndReset();
        }

        private void PublishPartyHubRoundCompleted(WinningTeam winner, RoundSummaryData summary)
        {
            if (summary == null || IsWarmupDuelActive)
            {
                return;
            }

            string mvpName = string.Empty;
            if (summary.Accolades != null)
            {
                for (int i = 0; i < summary.Accolades.Count; i++)
                {
                    if (string.Equals(summary.Accolades[i].Title, "MVP", StringComparison.OrdinalIgnoreCase))
                    {
                        mvpName = summary.Accolades[i].WinnerName ?? string.Empty;
                        break;
                    }
                }
            }

            var humanRows = new List<(ulong SteamId, string Name, bool Won, float Score, bool IsMvp)>(_sessions.Count);
            foreach (PlayerSessionState s in _sessions.Values)
            {
                // Strict human-only filter for ValheimPartyHub Viking Crown ledger.
                if (s.IsBot || TttBotManager.IsBotSteamId(s.SteamId) || s.SteamId == 0UL || s.Role == TttRole.None)
                {
                    continue;
                }

                bool won = IsPlayerOnWinningTeam(s, winner);
                int kills = _roundKills.TryGetValue(s.SteamId, out int k) ? k : 0;
                float rawScore = (kills * 100f) + (s.CorpsesIdentified * 50f) + (s.IsAlive ? 50f : 0f);
                bool isMvp = !string.IsNullOrEmpty(mvpName) &&
                             string.Equals(s.PlayerName, mvpName, StringComparison.OrdinalIgnoreCase);

                humanRows.Add((s.SteamId, s.PlayerName, won, rawScore, isMvp));
            }

            humanRows.Sort((a, b) =>
            {
                int wonCmp = b.Won.CompareTo(a.Won);
                if (wonCmp != 0) return wonCmp;
                int scoreCmp = b.Score.CompareTo(a.Score);
                if (scoreCmp != 0) return scoreCmp;
                return a.SteamId.CompareTo(b.SteamId);
            });

            var playerEntries = new List<IDictionary<string, object>>(humanRows.Count);
            for (int i = 0; i < humanRows.Count; i++)
            {
                var row = humanRows[i];
                int placement = row.Won ? 1 : Math.Min(3, i + 2);
                playerEntries.Add(PartyHubBridge.BuildPlayerEntry(
                    row.SteamId,
                    row.Name,
                    row.Won,
                    placement,
                    row.Score,
                    row.IsMvp,
                    row.IsMvp ? "Sherlock of Midgard" : string.Empty));
            }

            int roundIndex;
            int targetRounds;
            bool isLegComplete;
            if (_partyHubLegActive)
            {
                _partyHubLegCompletedRounds++;
                roundIndex = _partyHubLegCompletedRounds;
                targetRounds = Math.Max(1, _partyHubLegTargetRounds);
                isLegComplete = _partyHubLegCompletedRounds >= targetRounds;
            }
            else
            {
                roundIndex = Math.Max(1, CurrentRoundId);
                targetRounds = Math.Max(1, MapRotation.RoundsPerArena);
                isLegComplete = true;
            }

            IDictionary<string, object> payload = PartyHubBridge.BuildRoundCompletedPayload(
                ActiveGameMode.ToString(),
                string.IsNullOrWhiteSpace(Settings.ActiveArenaName) ? "FjordKeep" : Settings.ActiveArenaName.Trim(),
                roundIndex,
                targetRounds,
                isLegComplete,
                playerEntries);

            PartyHubBridge.PublishRoundCompleted(payload);
        }

        private static bool IsPlayerOnWinningTeam(PlayerSessionState p, WinningTeam winner)
        {
            return winner switch
            {
                WinningTeam.Traitors => p.Role == TttRole.Traitor,
                WinningTeam.Murderer => p.Role == TttRole.Traitor,
                WinningTeam.Infected => p.Role == TttRole.Infected,
                WinningTeam.Hunter => p.Role == TttRole.Hunter,
                WinningTeam.Duelist => p.IsAlive,
                WinningTeam.Innocents => p.Role.IsInnocentTeam(),
                WinningTeam.Jester => p.Role == TttRole.Jester,
                WinningTeam.Jackal => p.Role == TttRole.Jackal,
                _ => false
            };
        }

        private static bool TryReadSpecString(IDictionary<string, object> spec, string key, out string value)
        {
            value = string.Empty;
            if (spec.TryGetValue(key, out object? raw) && raw is string s)
            {
                value = s;
                return true;
            }

            foreach (KeyValuePair<string, object> kv in spec)
            {
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase) && kv.Value is string matched)
                {
                    value = matched;
                    return true;
                }
            }

            return false;
        }

        private static bool TryReadSpecInt(IDictionary<string, object> spec, string key, out int value)
        {
            value = 0;
            object? raw = null;
            if (!spec.TryGetValue(key, out raw))
            {
                foreach (KeyValuePair<string, object> kv in spec)
                {
                    if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                    {
                        raw = kv.Value;
                        break;
                    }
                }
            }

            if (raw == null)
            {
                return false;
            }

            if (raw is int i)
            {
                value = i;
                return true;
            }

            if (raw is long l && l >= int.MinValue && l <= int.MaxValue)
            {
                value = (int)l;
                return true;
            }

            return int.TryParse(raw.ToString(), out value);
        }

        private static bool TryParsePartyHubGameMode(string raw, out TttGameMode mode)
        {
            mode = TttGameMode.ClassicTtt;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            string trimmed = raw.Trim();
            if (string.Equals(trimmed, "Classic", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "TTT", StringComparison.OrdinalIgnoreCase))
            {
                mode = TttGameMode.ClassicTtt;
                return true;
            }

            return Enum.TryParse(trimmed, ignoreCase: true, out mode) &&
                   Enum.IsDefined(typeof(TttGameMode), mode);
        }

        private static readonly char[] PartyHubMutatorSeparators = { '|', '+', ',' };

        internal static bool TryParsePartyHubMutator(string raw, out RoundMutator mutator)
        {
            mutator = RoundMutator.None;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            string[] tokens = raw.Split(PartyHubMutatorSeparators, StringSplitOptions.RemoveEmptyEntries);
            RoundMutator combined = RoundMutator.None;
            bool parsedAny = false;

            for (int i = 0; i < tokens.Length; i++)
            {
                string trimmed = tokens[i].Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                if (!TryParseSinglePartyHubMutatorToken(trimmed, out RoundMutator single))
                {
                    mutator = RoundMutator.None;
                    return false;
                }

                combined |= single;
                parsedAny = true;
            }

            if (!parsedAny)
            {
                return false;
            }

            mutator = combined;
            return true;
        }

        private static bool TryParseSinglePartyHubMutatorToken(string trimmed, out RoundMutator mutator)
        {
            mutator = RoundMutator.None;
            if (string.Equals(trimmed, "Standard", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "None", StringComparison.OrdinalIgnoreCase))
            {
                mutator = RoundMutator.None;
                return true;
            }

            if (string.Equals(trimmed, "ChaosMode", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "PartyChaos", StringComparison.OrdinalIgnoreCase))
            {
                mutator = RoundMutator.LowGravityValkyrieLeap | RoundMutator.SpeedHaste;
                return true;
            }

            if (string.Equals(trimmed, "NightHunt", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "Mist", StringComparison.OrdinalIgnoreCase))
            {
                mutator = RoundMutator.NiflheimDenseMist;
                return true;
            }

            if (string.Equals(trimmed, "Hardcore", StringComparison.OrdinalIgnoreCase))
            {
                mutator = RoundMutator.DoubleTraitorsParanoia;
                return true;
            }

            if (string.Equals(trimmed, "CinderStorm", StringComparison.OrdinalIgnoreCase))
            {
                mutator = RoundMutator.AshlandsCinderStorm;
                return true;
            }

            if (string.Equals(trimmed, "EikthyrRush", StringComparison.OrdinalIgnoreCase))
            {
                mutator = RoundMutator.ForsakenEikthyrRush;
                return true;
            }

            if (string.Equals(trimmed, "LowGravity", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "LowGravityValkyrieLeap", StringComparison.OrdinalIgnoreCase))
            {
                mutator = RoundMutator.LowGravityValkyrieLeap;
                return true;
            }

            if (string.Equals(trimmed, "GoldenCrossbows", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "GoldenCrossbowsOnly", StringComparison.OrdinalIgnoreCase))
            {
                mutator = RoundMutator.GoldenCrossbowsOnly;
                return true;
            }

            return Enum.TryParse(trimmed, ignoreCase: true, out mutator) &&
                   Enum.IsDefined(typeof(RoundMutator), mutator);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string GetWorldNameSafe()
        {
            return ZNet.instance != null ? (ZNet.instance.GetWorldName() ?? string.Empty) : string.Empty;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsHeadlessSafe()
        {
            return Jotunn.Managers.GUIManager.IsHeadless();
        }

        internal void HandleServerToggleDisguiser(ulong steamId)
        {
            if (CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            if (IsRpcRateLimited(_lastDisguiserToggleTime, steamId, GetWorldTime(), DisguiserToggleCooldownSeconds))
            {
                return;
            }

            if (_sessions.TryGetValue(steamId, out PlayerSessionState? s) &&
                s.IsAlive &&
                s.HasDisguiser &&
                (s.Role == TttRole.Traitor || s.Role == TttRole.Hunter || s.Role == TttRole.Jackal))
            {
                s.DisguiserActive = !s.DisguiserActive;
                if (s.Role == TttRole.Hunter)
                {
                    BroadcastModeAuraSync();
                }

                if (CanSendNetwork)
                {
                    SendDisguiserSyncFilteredSafe(steamId, s.DisguiserActive, includeProximityNonTraitors: true);
                }
            }
        }

        internal void HandleServerCorpseTactical(
            ulong steamId,
            CorpseTacticalAction action,
            int corpseUid,
            float x,
            float y,
            float z)
        {
            if (CurrentPhase != RoundPhase.Active || !IsFinite(x) || !IsFinite(y) || !IsFinite(z))
            {
                return;
            }

            if (IsRpcRateLimited(_lastCorpseTacticalTime, steamId, GetWorldTime(), CorpseTacticalCooldownSeconds))
            {
                return;
            }

            if (!_sessions.TryGetValue(steamId, out PlayerSessionState? s) || !s.IsAlive)
            {
                return;
            }

            switch (action)
            {
                case CorpseTacticalAction.DragMove:
                {
                    if (!_corpses.TryGetValue(corpseUid, out CorpseMetadata? meta))
                    {
                        return;
                    }

                    float maxSq = CorpseDragMaxRangeMeters * CorpseDragMaxRangeMeters;
                    if (DistanceSquared(s.LastX, s.LastY, s.LastZ, meta.PosX, meta.PosY, meta.PosZ) > maxSq)
                    {
                        return;
                    }

                    float dx = x - s.LastX;
                    float dz = z - s.LastZ;
                    if ((dx * dx + dz * dz) > maxSq || y > s.LastY + 2.5f)
                    {
                        return;
                    }

                    float voidKillY = Settings.ArenaElevationY >= 5000f
                        ? (Settings.ArenaElevationY - TttConstants.VoidKillPlaneOffset)
                        : Math.Min(Settings.ArenaElevationY - 60f, -20f);
                    if (y < voidKillY)
                    {
                        float prevX = meta.PosX;
                        float prevY = meta.PosY;
                        float prevZ = meta.PosZ;
                        _corpses.Remove(corpseUid);
                        _voidDisposedCorpses.Add(corpseUid);
                        bool hadTrap = _trappedCorpses.Remove(corpseUid);
                        _dnaTracker.RemoveSamplesForCorpse(corpseUid, ownerFsm: this);
                        ClearPhantomHauntForVictim(meta.VictimSteamId, "Corpse Disposed into Void");
                        OnServerCorpseRemoved?.Invoke(corpseUid);
                        OnServerViolentOrCorpseAction?.Invoke(prevX, prevY, prevZ, "Corpse Disposed");
                        ActiveBotManager.RecordCorpseTampering(steamId, prevX, prevY, prevZ, this);
                        if (CanSendNetwork)
                        {
                            SendCorpseBurnedAllSafe(corpseUid);
                            if (!s.IsBot && s.PeerId != 0L)
                            {
                                SendReceiveChatSafe(
                                    s.PeerId,
                                    ChatChannel.System,
                                    "Corpse",
                                    0,
                                    $"Disposed of {meta.VictimName}'s corpse into the void.");
                            }
                        }
                        if (hadTrap)
                        {
                            SendTraitorHazardHintsToTraitors();
                        }
                    }
                    else
                    {
                        meta.PosX = x;
                        meta.PosY = y;
                        meta.PosZ = z;
                        OnServerCorpseMoved?.Invoke(corpseUid, x, y, z);
                        OnServerViolentOrCorpseAction?.Invoke(x, y, z, "Corpse Dragged");
                    }
                    break;
                }

                case CorpseTacticalAction.BagHide:
                {
                    if (s.Role != TttRole.Traitor || !s.HasCorpseBag || s.BaggedCorpseUid != 0)
                    {
                        return;
                    }

                    if (!_corpses.TryGetValue(corpseUid, out CorpseMetadata? meta) || meta.IsPubliclyConfirmed)
                    {
                        return;
                    }

                    float maxSq = CorpseBagAndMineMaxRangeMeters * CorpseBagAndMineMaxRangeMeters;
                    if (DistanceSquared(s.LastX, s.LastY, s.LastZ, meta.PosX, meta.PosY, meta.PosZ) > maxSq)
                    {
                        return;
                    }

                    _corpses.Remove(corpseUid);
                    bool hadTrap = _trappedCorpses.Remove(corpseUid);
                    _baggedCorpses[corpseUid] = meta;
                    s.BaggedCorpseUid = corpseUid;
                    OnServerCorpseRemoved?.Invoke(corpseUid);
                    OnServerViolentOrCorpseAction?.Invoke(meta.PosX, meta.PosY, meta.PosZ, "Corpse Bagged");
                    ActiveBotManager.RecordCorpseTampering(steamId, meta.PosX, meta.PosY, meta.PosZ, this);
                    if (hadTrap)
                    {
                        SendTraitorHazardHintsToTraitors();
                    }
                    break;
                }

                case CorpseTacticalAction.BagDump:
                {
                    if (s.Role != TttRole.Traitor || s.BaggedCorpseUid == 0)
                    {
                        return;
                    }

                    float voidKillY = Settings.ArenaElevationY >= 5000f
                        ? (Settings.ArenaElevationY - TttConstants.VoidKillPlaneOffset)
                        : Math.Min(Settings.ArenaElevationY - 60f, -20f);
                    if (!IsFinite(s.LastX) || !IsFinite(s.LastY) || !IsFinite(s.LastZ) || s.LastY < voidKillY)
                    {
                        return;
                    }

                    int baggedUid = s.BaggedCorpseUid;
                    if (!_baggedCorpses.TryGetValue(baggedUid, out CorpseMetadata? meta))
                    {
                        s.BaggedCorpseUid = 0;
                        s.HasCorpseBag = false;
                        return;
                    }

                    _baggedCorpses.Remove(baggedUid);
                    meta.PosX = s.LastX;
                    meta.PosY = s.LastY;
                    meta.PosZ = s.LastZ;
                    _corpses[meta.CorpseUid] = meta;
                    s.HasCorpseBag = false;
                    s.BaggedCorpseUid = 0;

                    long victimPeerId = _sessions.TryGetValue(meta.VictimSteamId, out PlayerSessionState? vs)
                        ? vs.PeerId
                        : 0L;
                    OnServerCorpseSpawnRequested?.Invoke(meta, victimPeerId);
                    OnServerViolentOrCorpseAction?.Invoke(meta.PosX, meta.PosY, meta.PosZ, "Corpse Dumped");
                    break;
                }

                case CorpseTacticalAction.PlantMine:
                {
                    if (s.Role != TttRole.Traitor || !s.HasCorpseMine)
                    {
                        return;
                    }

                    if (!_corpses.TryGetValue(corpseUid, out CorpseMetadata? meta) ||
                        meta.IsPubliclyConfirmed ||
                        _trappedCorpses.ContainsKey(corpseUid))
                    {
                        return;
                    }

                    float maxSq = CorpseBagAndMineMaxRangeMeters * CorpseBagAndMineMaxRangeMeters;
                    if (DistanceSquared(s.LastX, s.LastY, s.LastZ, meta.PosX, meta.PosY, meta.PosZ) > maxSq)
                    {
                        return;
                    }

                    s.HasCorpseMine = false;
                    _trappedCorpses[corpseUid] = steamId;
                    SendTraitorHazardHintsToTraitors();
                    OnServerViolentOrCorpseAction?.Invoke(meta.PosX, meta.PosY, meta.PosZ, "Corpse Mined");
                    ActiveBotManager.RecordCorpseTampering(steamId, meta.PosX, meta.PosY, meta.PosZ, this);
                    break;
                }

                case CorpseTacticalAction.FlareBurn:
                {
                    if ((s.Role != TttRole.Traitor && s.Role != TttRole.Jackal) || !s.HasFlareGun)
                    {
                        return;
                    }

                    if (!_corpses.TryGetValue(corpseUid, out CorpseMetadata? meta))
                    {
                        return;
                    }

                    float maxSq = FlareBurnMaxRangeMeters * FlareBurnMaxRangeMeters;
                    if (DistanceSquared(s.LastX, s.LastY, s.LastZ, meta.PosX, meta.PosY, meta.PosZ) > maxSq)
                    {
                        return;
                    }

                    s.HasFlareGun = false;
                    _corpses.Remove(corpseUid);
                    bool hadTrap = _trappedCorpses.Remove(corpseUid);
                    _dnaTracker.RemoveSamplesForCorpse(corpseUid, ownerFsm: this);
                    ClearPhantomHauntForVictim(meta.VictimSteamId, "Corpse Burned");

                    OnServerCorpseRemoved?.Invoke(corpseUid);
                    OnServerViolentOrCorpseAction?.Invoke(meta.PosX, meta.PosY, meta.PosZ, "Corpse Burned");
                    ActiveBotManager.RecordCorpseTampering(steamId, meta.PosX, meta.PosY, meta.PosZ, this);
                    TryIgniteTarAtFireLocation(steamId, meta.PosX, meta.PosY, meta.PosZ, FireBombRadiusMeters, GetWorldTime());
                    if (CanSendNetwork)
                    {
                        SendCorpseBurnedAllSafe(corpseUid);
                    }

                    if (hadTrap)
                    {
                        SendTraitorHazardHintsToTraitors();
                    }
                    break;
                }
            }
        }

        internal void HandleServerClientReportDeath(ulong steamId, string cause)
        {
            _ = cause; // Ignore untrusted client-supplied death cause strings.

            if (CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            if (!_sessions.TryGetValue(steamId, out PlayerSessionState? session) || !session.IsAlive)
            {
                return;
            }

            float minSafeVoidY = Settings.ArenaElevationY >= 5000f
                ? (Settings.ArenaElevationY - TttConstants.VoidKillPlaneOffset + 5f)
                : Math.Min(Settings.ArenaElevationY - 55f, -15f);
            if (session.ShadowHp > 15f && session.LastY >= minSafeVoidY)
            {
                return;
            }

            float now = GetWorldTime();
            ulong killerSteamId = 0UL;
            string weapon = "Environment";
            float dist = 0f;

            if (session.LastDamagedBySteamId != 0UL &&
                session.LastDamagedBySteamId != steamId &&
                (now - session.LastDamagedWorldTime) <= VoidAttributionWindowSeconds)
            {
                killerSteamId = session.LastDamagedBySteamId;
                if (!string.IsNullOrWhiteSpace(session.LastDamagedWeapon))
                {
                    weapon = session.LastDamagedWeapon;
                }

                if (_sessions.TryGetValue(killerSteamId, out PlayerSessionState? killer))
                {
                    dist = Distance3D(killer.LastX, killer.LastY, killer.LastZ, session.LastX, session.LastY, session.LastZ);
                }
            }

            HandlePlayerDeath(steamId, killerSteamId, weapon, dist, session.LastX, session.LastY, session.LastZ);
        }

        internal void HandleServerCastMapVote(ulong steamId, int optionIndex)
        {
            if (CurrentPhase != RoundPhase.Post || !_sessions.ContainsKey(steamId))
            {
                return;
            }

            if (MapRotation.TryCastVote(steamId, optionIndex, out MapVoteStatePacket updated, GetWorldTime()) && CanSendNetwork)
            {
                SendMapVoteOptionsAllSafe(updated);
            }
        }

        public void ResetAll()
        {
            _sessions.Clear();
            _peerToSteam.Clear();
            _corpses.Clear();
            _voidDisposedCorpses.Clear();
            _baggedCorpses.Clear();
            _trappedCorpses.Clear();
            _lastQuickCalloutTime.Clear();
            _lastDisguiserToggleTime.Clear();
            _lastSearchCorpseTime.Clear();
            _lastCorpseTacticalTime.Clear();
            _meadPoisonWarningSent.Clear();
            _meadPoisonScratch.Clear();
            _corpseRiseScratch.Clear();
            _lastQuickCalloutsSentForTest.Clear();
            _activeDecoys.Clear();
            _riggedWeaponUids.Clear();
            _serverFireZones.Clear();
            _pendingMidRoundRespawns.Clear();
            _armedMurderBystanders.Clear();
            _hazardVictimScratch.Clear();
            _activePeersScratch.Clear();
            _toRemoveScratch.Clear();
            _peerNameCache.Clear();
            _peerSanitizedNameCache.Clear();
            _voiceDirectoryScratch.Clear();
            _roundKills.Clear();
            _karmaBeforeRound.Clear();
            _friendlyFireOffenders.Clear();
            _casualtyInnocentSteamIds.Clear();
            _lastWords.Clear();
            _voidRespawnNextAllowed.Clear();
            _openTrapdoors.Clear();
            _lastBoundaryWarnTime.Clear();
            _lastBoundarySnapbackTime.Clear();
            _killTimeline.Clear();
            _disconnectedRoundEntries.Clear();
            _lastRolePackets.Clear();
            _lastMidRoundRespawnsForTest.Clear();
            _lastShardProgressForTest.Clear();
            _grantedItemsForTest.Clear();
            _lastSpiritEchoesForTest.Clear();
            ClearSabotageStates(broadcastIfActive: true);
            _lastSabotageSyncForTest = new SabotageSyncPacket();
            _activeTraitorVisibleRoster = Array.Empty<ulong>();
            _activeDetectiveRoster = Array.Empty<ulong>();
            _activeRoundHasGlitch = false;
            _lastBroadcastHauntedSteamIds = Array.Empty<ulong>();
            _lastModeAuraPacket = new ModeAuraSyncPacket();
            _dnaTracker.Reset();
            _shadowHpAuditor.ResetAll(Array.Empty<PlayerSessionState>());
            _trapController.ResetRoundCooldowns();
            MapRotation.Reset();

            CurrentPhase = RoundPhase.Wait;
            CurrentRoundId = 0;
            ActiveGameMode = Settings.DefaultGameMode;
            ActiveMutators = RoundMutator.None;
            IsWarmupDuelActive = false;
            ForcedNextGameMode = null;
            ForcedNextMutators = null;
            RemainingSeconds = 0f;
            _baseClockRemainingSeconds = 0f;
            _hasteAddedTotalSeconds = 0f;
            _activeStartWorldTime = 0f;
            _stateSyncAccum = 0f;
            _spectatorSyncAccum = 0f;
            _peerDirectorySyncAccum = 0f;
            _syntheticUpgradeCheckAccum = 0f;
            _nextSpiritEchoWorldTime = 0f;
            _nextCinderStormWorldTime = 0f;
            _nextCinderStormTickWorldTime = 0f;
            _configSyncedOnce = false;
            _runtimeBoundVoicePortOverride = null;
            _nextCorpseUid = 0;
            _initialInnocentCount = 0;
            _initialHunterSurvivorCount = 0;
            _traitorMilestoneAwarded = false;
            _winCheckPending = false;
            IsArenaEditModePaused = false;
            IsRoundPaused = false;
            _partyHubLegActive = false;
            _partyHubLegTargetRounds = 0;
            _partyHubLegCompletedRounds = 0;
            _partyHubLegMode = null;
            _partyHubLegMutators = null;
            _hasPrePartyHubSnapshot = false;
            LastWinningTeam = WinningTeam.None;
            LastRoundSummary = null;
        }

        private (bool alive, float x, float y, float z) LookupAlivePlayerPosition(ulong steamId)
        {
            if (_sessions.TryGetValue(steamId, out PlayerSessionState? s) && s.IsAlive)
            {
                return (true, s.LastX, s.LastY, s.LastZ);
            }

            return (false, 0f, 0f, 0f);
        }

        private (bool hasDecoy, float x, float y, float z) LookupDecoyPosition(ulong steamId)
        {
            if (TryGetDecoyPosition(steamId, out float x, out float y, out float z))
            {
                return (true, x, y, z);
            }

            return (false, 0f, 0f, 0f);
        }

        private PlayerSessionState RegisterNewSession(ulong steamId, long peerId, string cleanName, float now)
        {
            bool spawnAlive = CurrentPhase == RoundPhase.Wait || CurrentPhase == RoundPhase.Prep;
            var session = new PlayerSessionState
            {
                SteamId = steamId,
                PeerId = peerId,
                PlayerName = cleanName,
                Role = TttRole.None,
                IsAlive = spawnAlive,
                Karma = _karmaManager.GetKarma(steamId, Settings.StartingKarma),
                ShadowHp = TttConstants.NormalizedMaxHp,
                VoiceSpeakerId = _nextSpeakerId++,
                VoiceSessionToken = GenerateVoiceToken(),
                LastSafeArenaX = Settings.ArenaCenterX,
                LastSafeArenaY = Settings.ArenaElevationY + 1f,
                LastSafeArenaZ = Settings.ArenaCenterZ
            };

            _sessions[steamId] = session;
            _peerToSteam[peerId] = steamId;
            _shadowHpAuditor.RegisterSession(session);

            if (CanSendNetwork)
            {
                SendConfigSyncSafe(peerId, BuildCurrentConfigSnapshot());
                SendBalanceSyncSafe(peerId, TttBalanceConfig.ToCompressedBytes());
                ushort advertisedVoicePort = ResolveAdvertisedVoicePort(Settings.VoiceUdpPort, Settings.VoicePublicPort);
                SendVoiceAuthSafe(
                    peerId,
                    advertisedVoicePort,
                    session.VoiceSessionToken,
                    session.VoiceSpeakerId,
                    Settings.VoicePublicHost);
                SendArenaSyncSafe(peerId, BuildArenaSyncPacket());
                if (CurrentPhase == RoundPhase.Active)
                {
                    SendModeAuraSyncSafe(peerId, BuildModeAuraSyncPacket());
                    bool canSeeRealClock = !session.IsAlive || !IsClassicTttFamily(ActiveGameMode);
                    SendRoundStateSafe(peerId, new RoundStatePacket
                    {
                        RoundId = CurrentRoundId,
                        Phase = CurrentPhase,
                        RemainingSeconds = canSeeRealClock
                            ? Math.Max(0f, RemainingSeconds)
                            : Math.Max(0f, _baseClockRemainingSeconds),
                        IsHaste = Settings.HasteEnabled && IsClassicTttFamily(ActiveGameMode),
                        HasteAddedSeconds = canSeeRealClock ? _hasteAddedTotalSeconds : 0f,
                        LocalIsDead = !session.IsAlive,
                        ActiveMode = ActiveGameMode,
                        ActiveMutators = ActiveMutators
                    });

                    if (ActiveEclipseRemainingSeconds > 0f || ActiveCinderStormRemainingSeconds > 0f)
                    {
                        SendSabotageSyncToPeerSafe(peerId, BuildCurrentSabotageSyncPacket());
                    }

                    if (_lastBroadcastHauntedSteamIds.Length > 0)
                    {
                        SendPhantomHauntSyncSafe(peerId, _lastBroadcastHauntedSteamIds);
                    }
                }
            }

            if (CurrentPhase == RoundPhase.Wait)
            {
                if (Settings.Enabled)
                {
                    OnServerWaitLobbyEnsureArena?.Invoke();
                }

                ResolveMidRoundRespawnPad(
                    session,
                    chooseFarthestFromSurvivors: false,
                    out float wx,
                    out float wy,
                    out float wz,
                    out float wyaw);

                session.LastX = wx;
                session.LastY = wy;
                session.LastZ = wz;
                session.LastSafeArenaX = wx;
                session.LastSafeArenaY = wy;
                session.LastSafeArenaZ = wz;

                var warmupPkt = new MidRoundRespawnPacket
                {
                    X = wx,
                    Y = wy,
                    Z = wz,
                    Yaw = wyaw,
                    Hp = TttConstants.NormalizedMaxHp,
                    ResetLoadout = Settings.EnableWaitWarmupDuels,
                    StarterWeaponPrefab = Settings.EnableWaitWarmupDuels ? TttWeaponIds.Crowbar : string.Empty,
                    NewRole = TttRole.None
                };
                _lastMidRoundRespawnsForTest[steamId] = warmupPkt;
                OnServerMidRoundRespawn?.Invoke(steamId, warmupPkt);

                if (CanSendNetwork && !session.IsBot && peerId != 0L)
                {
                    SendMidRoundRespawnSafe(peerId, warmupPkt);
                }

                if (Settings.EnableWaitWarmupDuels)
                {
                    GrantRoundItem(session, TttWeaponIds.Arbalest);
                    GrantRoundItem(session, "BoltBone");
                }
            }
            else if (CurrentPhase == RoundPhase.Prep)
            {
                _karmaBeforeRound[steamId] = session.Karma;
                session.IsAlive = true;
                OnPlayerJoinedDuringPrep?.Invoke(session);
            }
            else if (!spawnAlive && CanSendNetwork)
            {
                float ax = Settings.ArenaCenterX;
                float az = Settings.ArenaCenterZ;
                SendEnterSpectatorSafe(
                    peerId,
                    ax,
                    Settings.ArenaElevationY,
                    az,
                    0f,
                    ax + TttConstants.HoldingRoomOffsetX,
                    TttConstants.HoldingRoomY,
                    az + TttConstants.HoldingRoomOffsetZ);
            }

            if (CurrentPhase == RoundPhase.Active && !session.IsBot && peerId != 0L)
            {
                OnLateJoinerSyncDeployedGadgetsRequested?.Invoke(peerId);
            }

            BroadcastTailoredRosters();
            _ = now;
            return session;
        }

        private void HandlePlayerDisconnected(ulong sid, float now)
        {
            if (!_sessions.TryGetValue(sid, out PlayerSessionState? leaving))
            {
                return;
            }

            if (CurrentPhase == RoundPhase.Active && leaving.Role != TttRole.None)
            {
                if (leaving.IsAlive)
                {
                    ulong killerSteamId = 0UL;
                    string weapon = "Disconnected";
                    float dist = 0f;

                    if (leaving.LastDamagedBySteamId != 0UL &&
                        leaving.LastDamagedBySteamId != sid &&
                        (now - leaving.LastDamagedWorldTime) <= DisconnectAttributionWindowSeconds)
                    {
                        killerSteamId = leaving.LastDamagedBySteamId;
                        if (!string.IsNullOrWhiteSpace(leaving.LastDamagedWeapon))
                        {
                            weapon = leaving.LastDamagedWeapon;
                        }

                        if (_sessions.TryGetValue(killerSteamId, out PlayerSessionState? killer))
                        {
                            dist = Distance3D(killer.LastX, killer.LastY, killer.LastZ, leaving.LastX, leaving.LastY, leaving.LastZ);
                        }
                    }

                    HandlePlayerDeath(sid, killerSteamId, weapon, dist, leaving.LastX, leaving.LastY, leaving.LastZ, isDisconnect: true);
                }

                int before = _karmaBeforeRound.TryGetValue(sid, out int kb) ? kb : leaving.Karma;
                int kills = _roundKills.TryGetValue(sid, out int kc) ? kc : 0;
                _disconnectedRoundEntries.Add(new RoundSummaryEntry
                {
                    SteamId = sid,
                    Name = leaving.PlayerName,
                    Role = leaving.Role,
                    Survived = false,
                    Kills = kills,
                    KarmaBefore = before,
                    KarmaAfter = leaving.Karma
                });
            }

            // Clear any Phantom haunting links referencing the leaving player.
            bool hauntChanged = false;
            if (leaving.HauntingKillerSteamId != 0UL)
            {
                if (_sessions.TryGetValue(leaving.HauntingKillerSteamId, out PlayerSessionState? hauntedKiller) &&
                    hauntedKiller.HauntedByPhantomSteamId == sid)
                {
                    hauntedKiller.HauntedByPhantomSteamId = 0UL;
                    hauntChanged = true;
                }
                leaving.HauntingKillerSteamId = 0UL;
            }

            if (leaving.HauntedByPhantomSteamId != 0UL)
            {
                if (_sessions.TryGetValue(leaving.HauntedByPhantomSteamId, out PlayerSessionState? phantom) &&
                    phantom.HauntingKillerSteamId == sid)
                {
                    phantom.HauntingKillerSteamId = 0UL;
                }
                leaving.HauntedByPhantomSteamId = 0UL;
                hauntChanged = true;
            }

            RemoveDecoy(sid, 0);
            _voidRespawnNextAllowed.Remove(sid);
            _lastQuickCalloutTime.Remove(sid);
            _lastDisguiserToggleTime.Remove(sid);
            _lastSearchCorpseTime.Remove(sid);
            _lastCorpseTacticalTime.Remove(sid);
            _meadPoisonWarningSent.Remove(sid);
            _armedMurderBystanders.Remove(sid);
            for (int i = _pendingMidRoundRespawns.Count - 1; i >= 0; i--)
            {
                if (_pendingMidRoundRespawns[i].SteamId == sid)
                {
                    _pendingMidRoundRespawns.RemoveAt(i);
                }
            }
            _peerToSteam.Remove(leaving.PeerId);
            _peerNameCache.Remove(leaving.PeerId);
            _peerSanitizedNameCache.Remove(leaving.PeerId);
            _sessions.Remove(sid);
            RebuildActiveRoleRosters();

            if (hauntChanged)
            {
                BroadcastPhantomHaunts();
            }

            OnPlayerDisconnected?.Invoke(sid);

            if (_sessions.Count == 0 && CurrentPhase != RoundPhase.Wait)
            {
                TransitionToWait();
                return;
            }

            if (CurrentPhase == RoundPhase.Active)
            {
                _winCheckPending = true;
            }

            BroadcastTailoredRosters();
        }

        internal void UpdatePlayerPositionAndCheckVoid(PlayerSessionState session, float x, float y, float z, float now)
        {
            session.LastX = x;
            session.LastY = y;
            session.LastZ = z;

            float elevationY = Settings.ArenaElevationY;

            // 1. Authoritative Trapdoor-Shaft Kill Check (>= 2.6m drop beneath an open TrapdoorDrop)
            //    Preserves traitor activator & shover attribution on grounded/coastal maps!
            if (session.IsAlive && CurrentPhase == RoundPhase.Active && _openTrapdoors.Count > 0)
            {
                OpenTrapdoorZone? triggeredZone = null;
                foreach (OpenTrapdoorZone zone in _openTrapdoors.Values)
                {
                    if (now > zone.CloseAtWorldTime)
                    {
                        continue;
                    }

                    if (x >= zone.MinX && x <= zone.MaxX &&
                        z >= zone.MinZ && z <= zone.MaxZ &&
                        (zone.TrapY - y) >= 2.6f)
                    {
                        triggeredZone = zone;
                        break;
                    }
                }

                if (triggeredZone != null)
                {
                    ulong killerSteamId = 0UL;
                    string weapon = triggeredZone.Label;
                    float dist = 0f;

                    if (session.LastDamagedBySteamId != 0UL &&
                        session.LastDamagedBySteamId != session.SteamId &&
                        (now - session.LastDamagedWorldTime) <= VoidAttributionWindowSeconds)
                    {
                        killerSteamId = session.LastDamagedBySteamId;
                        weapon = !string.IsNullOrWhiteSpace(session.LastDamagedWeapon)
                            ? session.LastDamagedWeapon
                            : "Pushed into Trapdoor";
                    }
                    else if (triggeredZone.ActivatorSteamId != 0UL &&
                             triggeredZone.ActivatorSteamId != session.SteamId)
                    {
                        killerSteamId = triggeredZone.ActivatorSteamId;
                    }

                    if (killerSteamId != 0UL && _sessions.TryGetValue(killerSteamId, out PlayerSessionState? killer))
                    {
                        dist = Distance3D(killer.LastX, killer.LastY, killer.LastZ, x, y, z);
                    }

                    HandlePlayerDeath(session.SteamId, killerSteamId, weapon, dist, x, y, z);
                    return;
                }
            }

            // 2. Open-World Horizontal Containment (soft warning at r > radius, snapback at r > radius + 5m)
            float owRadius = Settings.ActiveOpenWorldRadius;
            if (owRadius >= 10f)
            {
                float dx = x - Settings.ArenaCenterX;
                float dz = z - Settings.ArenaCenterZ;
                float horizDist = (float)Math.Sqrt(dx * dx + dz * dz);

                if (horizDist <= owRadius)
                {
                    if (y >= elevationY - 45f)
                    {
                        session.LastSafeArenaX = x;
                        session.LastSafeArenaY = y;
                        session.LastSafeArenaZ = z;
                    }
                    return;
                }

                if (horizDist <= owRadius + 5.0f)
                {
                    if (CanSendNetwork && !session.IsBot && session.PeerId != 0L &&
                        (!_lastBoundaryWarnTime.TryGetValue(session.SteamId, out float lastWarn) || (now - lastWarn) >= 3.0f))
                    {
                        _lastBoundaryWarnTime[session.SteamId] = now;
                        SendReceiveChatSafe(
                            session.PeerId,
                            ChatChannel.System,
                            "Runic Ward",
                            0,
                            $"You have reached the {owRadius:F0}m Open-World boundary — turn back!");
                    }
                    return;
                }

                if (!_lastBoundarySnapbackTime.TryGetValue(session.SteamId, out float lastSnap) || (now - lastSnap) >= 1.0f)
                {
                    _lastBoundarySnapbackTime[session.SteamId] = now;
                    float safeX = session.LastSafeArenaY > 1f ? session.LastSafeArenaX : Settings.ArenaCenterX;
                    float safeY = session.LastSafeArenaY > 1f ? session.LastSafeArenaY : elevationY + 1f;
                    float safeZ = session.LastSafeArenaY > 1f ? session.LastSafeArenaZ : Settings.ArenaCenterZ;

                    // Ensure snapback point itself lies safely inside the ward ring.
                    float sdx = safeX - Settings.ArenaCenterX;
                    float sdz = safeZ - Settings.ArenaCenterZ;
                    float sDist = (float)Math.Sqrt(sdx * sdx + sdz * sdz);
                    if (sDist > owRadius - 2f && sDist > 0.01f)
                    {
                        float pull = (owRadius - 3f) / sDist;
                        safeX = Settings.ArenaCenterX + sdx * pull;
                        safeZ = Settings.ArenaCenterZ + sdz * pull;
                    }

                    session.LastX = safeX;
                    session.LastY = safeY;
                    session.LastZ = safeZ;
                    OnServerBoundarySnapbackRequested?.Invoke(session.SteamId, safeX, safeY, safeZ);

                    if (CanSendNetwork && !session.IsBot && session.PeerId != 0L)
                    {
                        SendTeleportToSpawnSafe(session.PeerId, safeX, safeY, safeZ, 0f);
                        SendReceiveChatSafe(
                            session.PeerId,
                            ChatChannel.System,
                            "Runic Ward",
                            0,
                            "Returned inside the Runic Ward arena boundary.");
                    }
                }
                return;
            }

            // 3. Standard Sky / Grounded Floor Tracking & Void Kill Plane
            bool isSkyAltitude = elevationY >= 5000f;
            float safeMinY = isSkyAltitude ? (elevationY - 12f) : (elevationY - 45f);
            if (y >= safeMinY)
            {
                if (!isSkyAltitude || IsPositionSupportedByActiveArenaFloor(x, y, z))
                {
                    session.LastSafeArenaX = x;
                    session.LastSafeArenaY = y;
                    session.LastSafeArenaZ = z;
                }
                return;
            }

            float voidKillY = isSkyAltitude
                ? (elevationY - TttConstants.VoidKillPlaneOffset)
                : Math.Min(elevationY - 60f, -20f);
            if (!session.IsAlive || y >= voidKillY)
            {
                return;
            }

            if (CurrentPhase == RoundPhase.Prep || CurrentPhase == RoundPhase.Wait)
            {
                if (!_voidRespawnNextAllowed.TryGetValue(session.SteamId, out float nextAllowed) || now >= nextAllowed)
                {
                    _voidRespawnNextAllowed[session.SteamId] = now + VoidRespawnCooldownSeconds;
                    session.LastY = elevationY;
                    OnPlayerJoinedDuringPrep?.Invoke(session);
                }
            }
            else if (CurrentPhase == RoundPhase.Active)
            {
                ulong killerSteamId = 0UL;
                string weapon = isSkyAltitude ? "Fell from Sky Arena" : "Fell into Abyss";
                float dist = 0f;

                if (session.LastDamagedBySteamId != 0UL &&
                    session.LastDamagedBySteamId != session.SteamId &&
                    (now - session.LastDamagedWorldTime) <= VoidAttributionWindowSeconds)
                {
                    killerSteamId = session.LastDamagedBySteamId;
                    weapon = !string.IsNullOrWhiteSpace(session.LastDamagedWeapon)
                        ? session.LastDamagedWeapon
                        : "Pushed into Void";

                    if (_sessions.TryGetValue(killerSteamId, out PlayerSessionState? killer))
                    {
                        dist = Distance3D(
                            killer.LastX, killer.LastY, killer.LastZ,
                            session.LastSafeArenaX, session.LastSafeArenaY, session.LastSafeArenaZ);
                    }
                }

                float deathX = session.LastSafeArenaY > 1f ? session.LastSafeArenaX : Settings.ArenaCenterX;
                float deathY = session.LastSafeArenaY > 1f ? session.LastSafeArenaY : elevationY + 1f;
                float deathZ = session.LastSafeArenaY > 1f ? session.LastSafeArenaZ : Settings.ArenaCenterZ;

                HandlePlayerDeath(session.SteamId, killerSteamId, weapon, dist, deathX, deathY, deathZ);
            }
        }

        private void ResetSessionForNewRound(PlayerSessionState s)
        {
            s.Role = TttRole.None;
            s.IsAlive = true;
            s.CorpseConfirmed = false;
            s.Credits = 0;
            s.DisguiserActive = false;
            s.HasDisguiser = false;
            s.HasRadar = false;
            s.HasBodyArmor = false;
            s.HasAssassinDagger = false;
            s.HasDnaScanner = false;
            s.HasDefuser = false;
            s.HasFlareGun = false;
            s.TeleporterCharges = 0;
            s.HasTeleportMark = false;
            s.TeleportMarkX = 0f;
            s.TeleportMarkY = 0f;
            s.TeleportMarkZ = 0f;
            s.ActiveDecoyUid = 0;
            s.NextRadarPingWorldTime = 0f;
            s.LastDamagedBySteamId = 0UL;
            s.LastDamagedWorldTime = 0f;
            s.LastDamagedWeapon = string.Empty;
            s.LastSafeArenaX = Settings.ArenaCenterX;
            s.LastSafeArenaY = Settings.ArenaElevationY + 1f;
            s.LastSafeArenaZ = Settings.ArenaCenterZ;
            s.FriendlyDamageDealt = 0f;
            s.EnemyKills = 0;
            s.CorpsesIdentified = 0;
            s.HasMisfireCrossbow = false;
            s.HoldingRiggedArbalestFromTraitor = 0UL;
            s.HasCorpseBag = false;
            s.BaggedCorpseUid = 0;
            s.HasCorpseMine = false;
            s.HasHarpoon = false;
            s.HasGoldenCrossbow = false;
            s.HasBinoculars = false;
            s.HauntedByPhantomSteamId = 0UL;
            s.HauntingKillerSteamId = 0UL;
            s.CollectedShards = 0;
            s.MurderPenaltyUntilWorldTime = 0f;
            s.HasFrostCrossbow = false;
            s.FrostCrossbowShotsRemaining = 0;
            s.LastCrowbarShoveWorldTime = 0f;
            s.LastEquippedWeaponName = string.Empty;
            s.ResetRoundCapabilities();
        }

        private ArenaSyncPacket BuildArenaSyncPacket()
        {
            return new ArenaSyncPacket
            {
                ArenaName = MapRotation.CurrentArenaName,
                CenterX = Settings.ArenaCenterX,
                ElevationY = Settings.ArenaElevationY,
                CenterZ = Settings.ArenaCenterZ,
                RoundOnArena = Math.Min(MapRotation.RoundsPerArena, MapRotation.RoundsPlayedOnCurrentArena + 1),
                MaxRoundsPerArena = MapRotation.RoundsPerArena,
                ActiveMode = ActiveGameMode,
                ActiveMutators = ActiveMutators,
                PresetLabel = BuildCurrentConfigSnapshot().PresetLabel,
                BoundaryRadius = Settings.ActiveOpenWorldRadius
            };
        }

        private string FormatRoundElapsedTimestamp(float now)
        {
            float elapsed = CurrentPhase == RoundPhase.Active ? Math.Max(0f, now - _activeStartWorldTime) : 0f;
            int totalSecs = (int)elapsed;
            int mins = totalSecs / 60;
            int secs = totalSecs % 60;
            return $"[{mins:00}:{secs:00}]";
        }

        private static string SanitizePlayerName(string? rawName, long peerId)
        {
            string clean = TttTextSanitizer.SanitizeRichText(rawName, 48);
            return clean.Length > 0 ? clean : $"Viking_{peerId}";
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static float DistanceSquared(float x1, float y1, float z1, float x2, float y2, float z2)
        {
            float dx = x1 - x2;
            float dy = y1 - y2;
            float dz = z1 - z2;
            return dx * dx + dy * dy + dz * dz;
        }

        private static float Distance3D(float x1, float y1, float z1, float x2, float y2, float z2)
        {
            return (float)Math.Sqrt(DistanceSquared(x1, y1, z1, x2, y2, z2));
        }

        private ulong GenerateVoiceToken()
        {
            byte[] buf = new byte[8];
            _tokenRng.GetBytes(buf);
            ulong val = BitConverter.ToUInt64(buf, 0);
            return val == 0UL ? 1UL : val;
        }

        private static bool? _valheimAssemblyAvailable;

        internal static bool IsValheimAssemblyAvailable()
        {
            if (_valheimAssemblyAvailable.HasValue)
            {
                return _valheimAssemblyAvailable.Value;
            }

            try
            {
                _valheimAssemblyAvailable = ProbeValheimAssemblySafe();
            }
            catch
            {
                _valheimAssemblyAvailable = false;
            }

            return _valheimAssemblyAvailable.Value;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ProbeValheimAssemblySafe()
        {
            return typeof(ZNet) != null;
        }

        private float GetWorldTime()
        {
            if (!CanSendNetwork)
            {
                return SimulatedWorldTime;
            }

            return GetValheimWorldTimeSafe();
        }

        // ------------------------------------------------------------------
        // Isolated Valheim/BepInEx/RPC Bridge Helpers (NoInlining for net8.0 tests)
        // ------------------------------------------------------------------

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsValheimServerActiveSafe()
        {
            return ZNet.instance != null && ZNet.instance.IsServer();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float GetValheimWorldTimeSafe()
        {
            return ZNet.instance != null ? (float)ZNet.instance.GetTimeSeconds() : 0f;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SyncSettingsFromTttConfigSafe()
        {
            TttConfig? cfg = TttConfig.Instance;
            if (cfg == null)
            {
                return;
            }

            Settings.Enabled = _partyHubLegActive ? true : cfg.Enabled.Value;
            Settings.MinPlayers = cfg.MinPlayers.Value;
            Settings.PrepSeconds = cfg.PrepSeconds.Value;
            Settings.RoundSeconds = cfg.RoundSeconds.Value;
            Settings.PostSeconds = cfg.PostSeconds.Value;
            Settings.HasteEnabled = cfg.HasteEnabled.Value;
            Settings.HasteStartingSeconds = cfg.HasteStartingSeconds.Value;
            Settings.HasteSecondsPerKill = cfg.HasteSecondsPerKill.Value;
            Settings.HasteMaxSeconds = cfg.HasteMaxSeconds.Value;
            Settings.PostRoundPvpEnabled = cfg.PostRoundPvpEnabled.Value;
            Settings.EnableWaitWarmupDuels = cfg.EnableWaitWarmupDuels.Value;
            Settings.DefaultGameMode = _partyHubLegActive && _partyHubLegMode.HasValue
                ? _partyHubLegMode.Value
                : cfg.ParsedDefaultGameMode;
            Settings.AllowedGameModes = cfg.AllowedGameModes.Value;
            Settings.ChaosRoundInterval = cfg.ChaosRoundInterval.Value;
            Settings.AllowedMutators = cfg.AllowedMutators.Value;
            Settings.EnableModeVote = cfg.EnableModeVote.Value;
            Settings.TraitorRatio = cfg.TraitorRatio.Value;
            Settings.DetectiveRatio = cfg.DetectiveRatio.Value;
            Settings.MinPlayersForDetective = cfg.MinPlayersForDetective.Value;
            Settings.MinDetectiveKarma = cfg.MinDetectiveKarma.Value;
            Settings.SpectatorsSeeAllRoles = cfg.SpectatorsSeeAllRoles.Value;
            Settings.EnableExtraRoles = cfg.EnableExtraRoles.Value;
            Settings.MinPlayersForExtraRole = cfg.MinPlayersForExtraRole.Value;
            Settings.ExtraRoleChance = cfg.ExtraRoleChance.Value;
            Settings.EnableRoleJester = cfg.EnableRoleJester.Value;
            Settings.EnableRoleGlitch = cfg.EnableRoleGlitch.Value;
            Settings.EnableRolePhantom = cfg.EnableRolePhantom.Value;
            Settings.EnableRoleSwapper = cfg.EnableRoleSwapper.Value;
            Settings.EnableRoleDeputy = cfg.EnableRoleDeputy.Value;
            Settings.EnableRoleMedium = cfg.EnableRoleMedium.Value;
            Settings.EnableRoleJackal = cfg.EnableRoleJackal.Value;
            Settings.EnableSabotageEvents = cfg.EnableSabotageEvents.Value;
            Settings.EclipseDurationSeconds = cfg.EclipseDurationSeconds.Value;
            Settings.EclipseCooldownSeconds = cfg.EclipseCooldownSeconds.Value;
            Settings.CorpseConfirmMode = cfg.ParsedCorpseConfirmMode;
            Settings.DetectiveHaloEnabled = cfg.DetectiveHaloEnabled.Value;
            Settings.DetectiveFreeArmor = cfg.DetectiveFreeArmor.Value;
            Settings.DnaBaseSeconds = cfg.DnaBaseSeconds.Value;
            Settings.DnaDecayPerMeter = cfg.DnaDecayPerMeter.Value;
            Settings.DnaMinFloorSeconds = cfg.DnaMinFloorSeconds.Value;
            Settings.TraitorStartingCredits = cfg.TraitorStartingCredits.Value;
            Settings.DetectiveStartingCredits = cfg.DetectiveStartingCredits.Value;
            Settings.TraitorMilestoneCredits = cfg.TraitorMilestoneCredits.Value;
            Settings.TraitorKillDetectiveCredits = cfg.TraitorKillDetectiveCredits.Value;
            Settings.DetectiveConfirmTraitorCredits = cfg.DetectiveConfirmTraitorCredits.Value;
            Settings.StartingKarma = cfg.StartingKarma.Value;
            Settings.MinKarma = cfg.MinKarma.Value;
            Settings.PersistKarmaJson = cfg.PersistKarmaJson.Value;
            Settings.KarmaAutoKickEnabled = cfg.KarmaAutoKickEnabled.Value;
            Settings.KarmaKickThreshold = cfg.KarmaKickThreshold.Value;
            Settings.KarmaDamageScalingEnabled = cfg.KarmaDamageScalingEnabled.Value;
            Settings.KarmaMinDamageMultiplier = cfg.KarmaMinDamageMultiplier.Value;
            Settings.KarmaTeamKillPenalty = cfg.KarmaTeamKillPenalty.Value;
            Settings.KarmaEnemyKillReward = cfg.KarmaEnemyKillReward.Value;
            Settings.KarmaCleanRoundBonus = cfg.KarmaCleanRoundBonus.Value;
            Settings.WeaponDamageMultiplier = cfg.WeaponDamageMultiplier.Value;
            Settings.HeadshotMultiplier = cfg.HeadshotMultiplier.Value;
            Settings.BodyArmorValue = cfg.BodyArmorValue.Value;
            Settings.C4FuseMinSeconds = cfg.C4FuseMinSeconds.Value;
            Settings.C4FuseMaxSeconds = cfg.C4FuseMaxSeconds.Value;
            Settings.RadarIntervalSeconds = cfg.RadarIntervalSeconds.Value;
            Settings.HealingStationPoolHp = cfg.HealingStationPoolHp.Value;
            Settings.HealingStationTickHp = cfg.HealingStationTickHp.Value;
            Settings.NameplateMaxDistance = cfg.NameplateMaxDistance.Value;
            Settings.NameplateMinAimDot = cfg.NameplateMinAimDot.Value;
            Settings.ShopOverridesCsv = cfg.ShopOverridesCsv.Value;
            Settings.VoiceUdpPort = _runtimeBoundVoicePortOverride ?? (ushort)cfg.VoiceUdpPort.Value;
            Settings.ProximityMaxMeters = cfg.ProximityMaxMeters.Value;
            Settings.TraitorRadioEnabled = cfg.TraitorRadioEnabled.Value;
            Settings.PrepAllTalkEnabled = cfg.PrepAllTalkEnabled.Value;
            Settings.VoicePublicHost = cfg.VoicePublicHost.Value;
            Settings.VoicePublicPort = cfg.VoicePublicPort.Value;
            if (!_partyHubLegActive)
            {
                Settings.ActiveArenaName = cfg.ActiveArenaName.Value;
            }
            Settings.ArenaPlacementMode = cfg.ArenaPlacementMode.Value;
            Settings.OpenWorldBoundaryRadius = cfg.OpenWorldBoundaryRadius.Value;

            if (TryGetLoadedArenaRuntimeOriginSafe(out float activeCx, out float activeCy, out float activeCz, out float activeRadius) &&
                (!string.Equals(cfg.ArenaPlacementMode.Value, "SkyPlatform", StringComparison.OrdinalIgnoreCase) ||
                 activeRadius > 0.1f))
            {
                Settings.ArenaCenterX = activeCx;
                Settings.ArenaElevationY = activeCy;
                Settings.ArenaCenterZ = activeCz;
                Settings.ActiveOpenWorldRadius = activeRadius;
            }
            else
            {
                Settings.ArenaCenterX = cfg.ArenaCenterX.Value;
                Settings.ArenaCenterZ = cfg.ArenaCenterZ.Value;
                Settings.ArenaElevationY = cfg.ArenaElevationY.Value;
                Settings.ActiveOpenWorldRadius = 0f;
            }
            Settings.ArenaRotation = cfg.ArenaRotation.Value;
            Settings.RoundsPerArena = cfg.RoundsPerArena.Value;
            Settings.EnableMapVote = cfg.EnableMapVote.Value;
            Settings.EnableMeadHallFeast = cfg.EnableMeadHallFeast.Value;
            Settings.BotCombatInClassic = cfg.BotCombatInClassic.Value;
            Settings.BotMoveSpeed = cfg.BotMoveSpeed.Value;

            EnsureMapRotationSynced();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PersistDefaultGameModeToConfigSafe(TttGameMode mode)
        {
            if (TttConfig.Instance != null)
            {
                TttConfig.Instance.DefaultGameMode.Value = mode.ToString();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PersistActiveArenaToConfigSafe(string arenaName)
        {
            if (TttConfig.Instance != null)
            {
                TttConfig.Instance.ActiveArenaName.Value = arenaName;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsListenHostActiveSafe()
        {
            return ZNet.instance != null &&
                   !ZNet.instance.IsDedicated() &&
                   !Jotunn.Managers.GUIManager.IsHeadless() &&
                   Player.m_localPlayer != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static (float fx, float fz) TryGetPlayerHorizontalForwardSafe(long peerId)
        {
            ZNet? znet = ZNet.instance;
            ZRoutedRpc? routedRpc = ZRoutedRpc.instance;
            List<Player> players = Player.GetAllPlayers();
            if (znet == null || routedRpc == null || players == null)
            {
                return (1f, 0f);
            }

            bool isListenHost = IsListenHostActiveSafe();
            long serverPeerId = routedRpc.GetServerPeerID();

            for (int i = 0; i < players.Count; i++)
            {
                Player p = players[i];
                if (p == null)
                {
                    continue;
                }

                long ownerPeer = (isListenHost && p == Player.m_localPlayer) ? serverPeerId : p.GetOwner();
                if (ownerPeer == peerId)
                {
                    Vector3 fwd = p.transform.forward;
                    return (fwd.x, fwd.z);
                }
            }

            return (1f, 0f);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SubscribeRpcHandlersSafe()
        {
            UnicastRpcBus.OnServerSearchCorpse += HandleServerSearchCorpse;
            UnicastRpcBus.OnServerSampleDna += HandleServerSampleDna;
            UnicastRpcBus.OnServerActivateTraitorButton += HandleServerActivateTraitorButton;
            UnicastRpcBus.OnServerActivateTester += HandleServerActivateTester;
            UnicastRpcBus.OnServerToggleDisguiser += HandleServerToggleDisguiser;
            UnicastRpcBus.OnServerCorpseTactical += HandleServerCorpseTactical;
            UnicastRpcBus.OnServerClientReportDeath += HandleServerClientReportDeath;
            UnicastRpcBus.OnServerCastMapVote += HandleServerCastMapVote;
            UnicastRpcBus.OnServerFireBombDeploy += HandleServerFireBombDeploy;
            UnicastRpcBus.OnServerModeVote += HandleServerModeVote;
            UnicastRpcBus.OnServerWeaponPickup += HandleServerWeaponPickup;
            UnicastRpcBus.OnServerQuickCallout += HandleServerQuickCallout;
        }

        private string GetOrCacheSanitizedPeerName(long peerId, string? rawName)
        {
            string normalizedRaw = rawName ?? string.Empty;
            if (_peerNameCache.TryGetValue(peerId, out string? cachedRaw) &&
                string.Equals(cachedRaw, normalizedRaw, StringComparison.Ordinal) &&
                _peerSanitizedNameCache.TryGetValue(peerId, out string? cachedClean))
            {
                return cachedClean;
            }

            string clean = SanitizePlayerName(normalizedRaw, peerId);
            _peerNameCache[peerId] = normalizedRaw;
            _peerSanitizedNameCache[peerId] = clean;
            return clean;
        }

        private void MigrateSyntheticSessionId(ulong oldSyntheticId, ulong newSteamId, long peerId, string cleanName)
        {
            if (!_sessions.TryGetValue(oldSyntheticId, out PlayerSessionState? oldSession))
            {
                return;
            }

            if (_sessions.TryGetValue(newSteamId, out PlayerSessionState? existingReal))
            {
                _sessions.Remove(oldSyntheticId);
                existingReal.PeerId = peerId;
                existingReal.PlayerName = cleanName;
                _peerToSteam[peerId] = newSteamId;
                return;
            }

            _sessions.Remove(oldSyntheticId);
            oldSession.SteamId = newSteamId;
            oldSession.PeerId = peerId;
            oldSession.PlayerName = cleanName;
            oldSession.Karma = _karmaManager.GetKarma(newSteamId, Settings.StartingKarma);
            _sessions[newSteamId] = oldSession;
            _peerToSteam[peerId] = newSteamId;
            _shadowHpAuditor.RegisterSession(oldSession);

            if (_karmaBeforeRound.TryGetValue(oldSyntheticId, out int beforeKarma))
            {
                _karmaBeforeRound.Remove(oldSyntheticId);
                _karmaBeforeRound[newSteamId] = beforeKarma;
            }

            if (_roundKills.TryGetValue(oldSyntheticId, out int kills))
            {
                _roundKills.Remove(oldSyntheticId);
                _roundKills[newSteamId] = kills;
            }

            if (_activeDecoys.TryGetValue(oldSyntheticId, out var decoy))
            {
                _activeDecoys.Remove(oldSyntheticId);
                _activeDecoys[newSteamId] = decoy;
            }

            if (_friendlyFireOffenders.Remove(oldSyntheticId))
            {
                _friendlyFireOffenders.Add(newSteamId);
            }

            if (_casualtyInnocentSteamIds.Remove(oldSyntheticId))
            {
                _casualtyInnocentSteamIds.Add(newSteamId);
            }

            if (_lastWords.TryGetValue(oldSyntheticId, out var lw))
            {
                _lastWords.Remove(oldSyntheticId);
                _lastWords[newSteamId] = lw;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SyncConnectedPeersAndPositionsSafe(bool syncPeerDirectory, bool checkSyntheticUpgrades)
        {
            ZNet? znet = ZNet.instance;
            ZRoutedRpc? routedRpc = ZRoutedRpc.instance;
            if (znet == null || routedRpc == null)
            {
                return;
            }

            float now = (float)znet.GetTimeSeconds();
            bool isListenHost = IsListenHostActiveSafe();

            if (syncPeerDirectory)
            {
                _activePeersScratch.Clear();
                List<ZNetPeer> peers = znet.GetPeers();
                if (peers != null)
                {
                    for (int i = 0; i < peers.Count; i++)
                    {
                        ZNetPeer peer = peers[i];
                        if (peer != null && peer.IsReady())
                        {
                            _activePeersScratch[peer.m_uid] = GetOrCacheSanitizedPeerName(peer.m_uid, peer.m_playerName);
                        }
                    }
                }

                if (isListenHost)
                {
                    long hostPeerId = routedRpc.GetServerPeerID();
                    string rawHostName = Player.m_localPlayer.GetPlayerName();
                    _activePeersScratch[hostPeerId] = GetOrCacheSanitizedPeerName(hostPeerId, rawHostName);
                }

                // Remove disconnected peers (NEVER remove synthetic IsBot sessions for lacking a ZNetPeer!)
                bool peerDirectoryChanged = false;
                _toRemoveScratch.Clear();
                foreach (KeyValuePair<ulong, PlayerSessionState> kv in _sessions)
                {
                    if (kv.Value.IsBot)
                    {
                        continue;
                    }

                    if (!_activePeersScratch.ContainsKey(kv.Value.PeerId))
                    {
                        _toRemoveScratch.Add(kv.Key);
                    }
                }

                for (int i = 0; i < _toRemoveScratch.Count; i++)
                {
                    HandlePlayerDisconnected(_toRemoveScratch[i], now);
                    peerDirectoryChanged = true;
                }

                // Add newly connected peers or update already-mapped peers without per-frame SteamIdResolver allocations
                foreach (KeyValuePair<long, string> kv in _activePeersScratch)
                {
                    long peerId = kv.Key;
                    string cleanName = kv.Value;

                    if (_peerToSteam.TryGetValue(peerId, out ulong mappedSteamId) &&
                        _sessions.TryGetValue(mappedSteamId, out PlayerSessionState? mappedSession))
                    {
                        if (!string.Equals(mappedSession.PlayerName, cleanName, StringComparison.Ordinal))
                        {
                            mappedSession.PlayerName = cleanName;
                        }

                        // Periodically check whether an early synthetic ID can upgrade to a real SteamID64.
                        if (checkSyntheticUpgrades &&
                            (mappedSteamId & SyntheticIdBit) != 0UL &&
                            SteamIdResolver.TryResolveFromPeerId(peerId, out ulong upgradedSteamId) &&
                            upgradedSteamId != mappedSteamId &&
                            (upgradedSteamId & SyntheticIdBit) == 0UL)
                        {
                            MigrateSyntheticSessionId(mappedSteamId, upgradedSteamId, peerId, cleanName);
                            peerDirectoryChanged = true;
                        }

                        continue;
                    }

                    if (!SteamIdResolver.TryResolveFromPeerId(peerId, out ulong steamId))
                    {
                        continue;
                    }

                    if (!_sessions.TryGetValue(steamId, out PlayerSessionState? session))
                    {
                        RegisterNewSession(steamId, peerId, cleanName, now);
                        peerDirectoryChanged = true;
                    }
                    else
                    {
                        if (session.PeerId != peerId)
                        {
                            _peerToSteam.Remove(session.PeerId);
                            peerDirectoryChanged = true;
                        }

                        session.PeerId = peerId;
                        session.PlayerName = cleanName;
                        _peerToSteam[peerId] = steamId;
                    }
                }

                if (peerDirectoryChanged)
                {
                    _voiceDirectoryScratch.Clear();
                    foreach (PlayerSessionState s in _sessions.Values)
                    {
                        if (!s.IsBot)
                        {
                            _voiceDirectoryScratch.Add((s.VoiceSpeakerId, s.SteamId));
                        }
                    }

                    UnicastRpcBus.SendVoiceDirectoryAll(_voiceDirectoryScratch);
                }
            }

            // Update live positions from Player.GetAllPlayers() and check void kill plane
            List<Player> players = Player.GetAllPlayers();
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p == null)
                    {
                        continue;
                    }

                    long ownerPeer = p.GetOwner();
                    if (isListenHost && p == Player.m_localPlayer)
                    {
                        ownerPeer = routedRpc.GetServerPeerID();
                    }

                    if (TryGetSessionByPeer(ownerPeer, out PlayerSessionState session))
                    {
                        Vector3 pos = p.transform.position;
                        UpdatePlayerPositionAndCheckVoid(session, pos.x, pos.y, pos.z, now);
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool TryForwardHazardDamageViaFirewallSafe(
            PlayerSessionState victim,
            float rawDamage,
            ulong killerSteamId,
            string resolvedWeapon,
            bool ignoreArmor)
        {
            ZNet? znet = ZNet.instance;
            ZRoutedRpc? routedRpc = ZRoutedRpc.instance;
            if (znet == null || !znet.IsServer() || routedRpc == null)
            {
                return false;
            }

            ZDOID charId = ZDOID.None;
            if (IsListenHostActiveSafe() && victim.PeerId == routedRpc.GetServerPeerID())
            {
                charId = znet.m_characterID;
            }
            else
            {
                ZNetPeer? peer = znet.GetPeer(victim.PeerId);
                if (peer != null)
                {
                    charId = peer.m_characterID;
                }
            }

            if (charId == ZDOID.None)
            {
                return false;
            }

            bool armorApplied = Settings.BodyArmorValue > 0f &&
                                (victim.ShadowArmor >= Settings.BodyArmorValue || victim.HasBodyArmor);
            float armorMitigation = armorApplied
                ? Math.Min(0.75f, (Settings.BodyArmorValue / 20f) * 0.30f)
                : 0f;
            float armorFactor = Math.Max(0.25f, 1.0f - armorMitigation);
            float adjustedRaw = (ignoreArmor && armorApplied) ? (rawDamage / armorFactor) : rawDamage;

            var hit = new HitData();
            hit.m_damage.m_damage = adjustedRaw;
            hit.m_point = new Vector3(victim.LastX, victim.LastY, victim.LastZ);
            hit.m_dir = Vector3.up;

            float hpBefore = victim.ShadowHp;
            using (HandleRoutedRpcFirewall.BeginServerHazardAttribution(killerSteamId, resolvedWeapon))
            {
                routedRpc.InvokeRoutedRPC(victim.PeerId, charId, "RPC_Damage", hit);
            }

            return !victim.IsAlive || Math.Abs(victim.ShadowHp - hpBefore) > 0.0001f;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PublishConfirmedCorpseMetadataToZdoSafe(CorpseMetadata meta)
        {
            if (meta == null || meta.CorpseUid <= 0 || ZDOMan.instance == null)
            {
                return;
            }

            ZDO? targetZdo = null;

            // O(1) fast-path via active TttCorpseComponent registry (avoids scanning arena ZDOs).
            ValheimTTT.Death.TttCorpseComponent? corpseComp =
                ValheimTTT.Death.TttCorpseComponent.FindByCorpseUid(meta.CorpseUid);
            if (corpseComp != null)
            {
                ZNetView? nview = corpseComp.GetComponent<ZNetView>();
                if (nview != null && nview.IsValid())
                {
                    targetZdo = nview.GetZDO();
                }
            }

            if (targetZdo == null || !targetZdo.IsValid())
            {
                int corpsePrefabHash = ValheimTTT.Death.TttCorpsePrefab.PrefabName.GetStableHashCode();
                foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
                {
                    if (zdo == null || !zdo.IsValid() || zdo.GetPrefab() != corpsePrefabHash)
                    {
                        continue;
                    }

                    if (zdo.GetInt(TttZdoKeys.CorpseUid, 0) == meta.CorpseUid)
                    {
                        targetZdo = zdo;
                        break;
                    }
                }
            }

            if (targetZdo == null || !targetZdo.IsValid())
            {
                return;
            }

            targetZdo.Set(TttZdoKeys.CorpseConfirmed, true);
            targetZdo.Set(TttZdoKeys.ConfirmedName, meta.VictimName ?? string.Empty);
            targetZdo.Set(TttZdoKeys.ConfirmedRole, (int)meta.VictimRole);
            targetZdo.Set(TttZdoKeys.ConfirmedCause, meta.WeaponName ?? string.Empty);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendAssignRoleSafe(long peerId, RoleAssignmentPacket pkt) =>
            UnicastRpcBus.SendAssignRole(peerId, pkt);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendCreditUpdateSafe(long peerId, int credits, string reason) =>
            UnicastRpcBus.SendCreditUpdate(peerId, credits, reason);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendRoundStateSafe(long peerId, RoundStatePacket pkt) =>
            UnicastRpcBus.SendRoundState(peerId, pkt);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendEnterSpectatorSafe(long peerId, float dx, float dy, float dz, float rotY, float hx, float hy, float hz) =>
            UnicastRpcBus.SendEnterSpectator(peerId, dx, dy, dz, rotY, hx, hy, hz);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendSpectatorTargetsSafe(long peerId, IReadOnlyList<SpectatorTargetInfo> targets) =>
            UnicastRpcBus.SendSpectatorTargets(peerId, targets);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendOpenCorpseUiSafe(long peerId, CorpseMetadata meta, bool isPublicConfirm, bool hasDna, float dnaRemainingSec) =>
            UnicastRpcBus.SendOpenCorpseUi(peerId, meta, isPublicConfirm, hasDna, dnaRemainingSec);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendReceiveChatSafe(long peerId, ChatChannel channel, string senderName, byte senderTag, string message) =>
            UnicastRpcBus.SendReceiveChat(peerId, channel, senderName, senderTag, message);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendGrantShopItemSafe(long peerId, string prefabName) =>
            UnicastRpcBus.SendGrantShopItem(peerId, prefabName);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SendDisguiserSyncFilteredSafe(
            ulong disguisedSteamId,
            bool active,
            bool includeProximityNonTraitors,
            bool forceAllPublic = false)
        {
            UnicastRpcBus.SendDisguiserSyncFiltered(disguisedSteamId, active, peerId =>
            {
                if (forceAllPublic)
                {
                    return true;
                }

                return TryGetSessionByPeer(peerId, out PlayerSessionState recipient) &&
                       ShouldPeerReceiveDisguiserSync(recipient, disguisedSteamId, includeProximityNonTraitors);
            });
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendRoundSummaryAllSafe(RoundSummaryData summary) =>
            UnicastRpcBus.SendRoundSummaryAll(summary);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendVoiceAuthSafe(long peerId, ushort udpPort, ulong token, uint speakerId, string advertisedHost = "") =>
            UnicastRpcBus.SendVoiceAuth(peerId, udpPort, token, speakerId, advertisedHost ?? string.Empty);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendConfigSyncSafe(long peerId, TttConfigSnapshotPacket snapshot) =>
            UnicastRpcBus.SendConfigSync(peerId, snapshot);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendBalanceSyncSafe(long peerId, byte[] compressed) =>
            UnicastRpcBus.SendBalanceSync(peerId, compressed);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendConfigSyncAllSafe(TttConfigSnapshotPacket snapshot) =>
            UnicastRpcBus.SendConfigSyncAll(snapshot);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendMidRoundRespawnSafe(long peerId, MidRoundRespawnPacket pkt) =>
            UnicastRpcBus.SendMidRoundRespawn(peerId, pkt);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendModeAuraSyncSafe(long peerId, ModeAuraSyncPacket pkt) =>
            UnicastRpcBus.SendModeAuraSync(peerId, pkt);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendModeAuraSyncAllSafe(ModeAuraSyncPacket pkt) =>
            UnicastRpcBus.SendModeAuraSyncAll(pkt);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendShardProgressSafe(long peerId, ShardProgressPacket pkt) =>
            UnicastRpcBus.SendShardProgress(peerId, pkt);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void KickPlayerSafe(string playerName)
        {
            if (!string.IsNullOrWhiteSpace(playerName) && ZNet.instance != null && ZNet.instance.IsServer())
            {
                ZNet.instance.Kick(playerName);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendTeleportToSpawnSafe(long peerId, float x, float y, float z, float yaw) =>
            UnicastRpcBus.SendTeleportToSpawn(peerId, x, y, z, yaw);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryGetLoadedArenaRuntimeOriginSafe(out float cx, out float cy, out float cz, out float boundaryRadius)
        {
            return ValheimTTT.Arena.SkyArenaManager.Instance.TryGetActiveRuntimeOrigin(out cx, out cy, out cz, out boundaryRadius);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendArenaSyncSafe(long peerId, ArenaSyncPacket pkt) =>
            UnicastRpcBus.SendArenaSync(peerId, pkt);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendArenaSyncAllSafe(ArenaSyncPacket pkt) =>
            UnicastRpcBus.SendArenaSyncAll(pkt);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendRosterSyncSafe(long peerId, IReadOnlyList<ScoreboardPlayerView> rows) =>
            UnicastRpcBus.SendRosterSync(peerId, rows);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendRadarPingSafe(long peerId, IReadOnlyList<RadarBlipInfo> blips) =>
            UnicastRpcBus.SendRadarPing(peerId, blips);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendMapVoteOptionsAllSafe(MapVoteStatePacket pkt) =>
            UnicastRpcBus.SendMapVoteOptionsAll(pkt);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendCorpseBurnedAllSafe(int corpseUid) =>
            UnicastRpcBus.SendCorpseBurnedAll(corpseUid);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendTraitorHazardHintsSafe(long peerId, int[] trappedCorpses, int[] riggedWeapons) =>
            UnicastRpcBus.SendTraitorHazardHints(peerId, trappedCorpses, riggedWeapons);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendPhantomHauntSyncSafe(long peerId, ulong[] hauntedSteamIds) =>
            UnicastRpcBus.SendPhantomHauntSync(peerId, hauntedSteamIds);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendPhantomHauntSyncAllSafe(ulong[] hauntedSteamIds) =>
            UnicastRpcBus.SendPhantomHauntSyncAll(hauntedSteamIds);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendPhantomReviveSafe(long peerId, float x, float y, float z, float hp) =>
            UnicastRpcBus.SendPhantomRevive(peerId, x, y, z, hp);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendQuickCalloutToPeerSafe(long peerId, QuickCalloutPacket pkt) =>
            UnicastRpcBus.SendQuickCalloutToPeer(peerId, pkt);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendStripWeaponSafe(long peerId, string prefabName) =>
            UnicastRpcBus.SendStripWeaponToPeer(peerId, prefabName);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendSyncDeployedObjectSafe(long peerId, int uid, string itemId, float x, float y, float z, int stateFlag) =>
            UnicastRpcBus.SendSyncDeployedObject(peerId, uid, itemId, x, y, z, stateFlag);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendSyncDeployedObjectAllSafe(int uid, string itemId, float x, float y, float z, int stateFlag) =>
            UnicastRpcBus.SendSyncDeployedObjectAll(uid, itemId, x, y, z, stateFlag);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ResetServerReferencePositionSafe()
        {
            if (Jotunn.Managers.GUIManager.IsHeadless() || Player.m_localPlayer == null)
            {
                ZNet.instance?.SetReferencePosition(Vector3.zero);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendBotSyncAllSafe(IReadOnlyList<BotSyncEntry> bots) =>
            UnicastRpcBus.SendBotSyncAll(bots);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendSabotageSyncToPeerSafe(long peerId, SabotageSyncPacket pkt) =>
            UnicastRpcBus.SendSabotageSync(peerId, pkt);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BroadcastSabotageSyncSafe(SabotageSyncPacket pkt) =>
            UnicastRpcBus.BroadcastSabotageSync(pkt);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendSpiritEchoSafe(long peerId, IReadOnlyList<SpiritEchoEntry> entries) =>
            UnicastRpcBus.SendSpiritEcho(peerId, entries);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendRavenScoutSyncSafe(
            long peerId,
            bool active,
            float anchorX,
            float anchorY,
            float anchorZ,
            float durationSeconds) =>
            UnicastRpcBus.SendRavenScoutSync(peerId, active, anchorX, anchorY, anchorZ, durationSeconds);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static (ValheimTTT.Arena.ArenaDefinition? Def, float Cx, float Cy, float Cz) TryGetLoadedArenaDefinitionSafe()
        {
            ValheimTTT.Arena.ArenaDefinition? def = ValheimTTT.Arena.SkyArenaManager.Instance.ActiveArena;
            (float cx, float cy, float cz) = ValheimTTT.Arena.SkyArenaManager.Instance.GetArenaCenter();
            return (def, cx, cy, cz);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IReadOnlyList<(float x, float y, float z, float yaw)>? TryGetAllArenaSpawnsSafe()
        {
            return ValheimTTT.Arena.SkyArenaManager.Instance.GetPlayerSpawns();
        }

        // ------------------------------------------------------------------
        // Mode Auras, Generalized Holding-Room Respawns, Extra Roles & Admin
        // ------------------------------------------------------------------

        public ModeAuraSyncPacket BuildModeAuraSyncPacket()
        {
            if (CurrentPhase != RoundPhase.Active)
            {
                return new ModeAuraSyncPacket();
            }

            var infected = new List<ulong>(8);
            var cloakedHunters = new List<ulong>(2);

            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (!s.IsAlive)
                {
                    continue;
                }

                if (s.Role == TttRole.Infected)
                {
                    infected.Add(s.SteamId);
                }
                else if (s.Role == TttRole.Hunter && s.DisguiserActive)
                {
                    cloakedHunters.Add(s.SteamId);
                }
            }

            infected.Sort();
            cloakedHunters.Sort();

            return new ModeAuraSyncPacket
            {
                InfectedSteamIds = infected.Count > 0 ? infected.ToArray() : Array.Empty<ulong>(),
                CloakedHunterSteamIds = cloakedHunters.Count > 0 ? cloakedHunters.ToArray() : Array.Empty<ulong>()
            };
        }

        public void BroadcastModeAuraSync()
        {
            ModeAuraSyncPacket pkt = BuildModeAuraSyncPacket();
            _lastModeAuraPacket = pkt;
            if (CanSendNetwork)
            {
                SendModeAuraSyncAllSafe(pkt);
            }
        }

        private void QueueMidRoundRespawn(
            ulong steamId,
            float respawnAtWorldTime,
            float hp,
            TttRole newRole,
            bool resetLoadout,
            string starterWeaponPrefab,
            bool removeVictimCorpse,
            bool chooseFarthestFromSurvivors)
        {
            for (int i = _pendingMidRoundRespawns.Count - 1; i >= 0; i--)
            {
                if (_pendingMidRoundRespawns[i].SteamId == steamId)
                {
                    _pendingMidRoundRespawns.RemoveAt(i);
                }
            }

            _pendingMidRoundRespawns.Add(new PendingMidRoundRespawn
            {
                SteamId = steamId,
                RespawnAtWorldTime = respawnAtWorldTime,
                Hp = hp,
                NewRole = newRole,
                ResetLoadout = resetLoadout,
                StarterWeaponPrefab = starterWeaponPrefab ?? string.Empty,
                RemoveVictimCorpse = removeVictimCorpse,
                ChooseFarthestFromSurvivors = chooseFarthestFromSurvivors
            });
        }

        private void TickPendingMidRoundRespawns(float now)
        {
            if (_pendingMidRoundRespawns.Count == 0 || CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            for (int i = _pendingMidRoundRespawns.Count - 1; i >= 0; i--)
            {
                PendingMidRoundRespawn pending = _pendingMidRoundRespawns[i];
                if (now < pending.RespawnAtWorldTime)
                {
                    continue;
                }

                _pendingMidRoundRespawns.RemoveAt(i);
                RespawnPlayerFromHoldingRoom(
                    pending.SteamId,
                    pending.Hp,
                    pending.NewRole,
                    pending.ResetLoadout,
                    pending.StarterWeaponPrefab,
                    pending.RemoveVictimCorpse,
                    pending.ChooseFarthestFromSurvivors);
            }
        }

        public bool RespawnPlayerFromHoldingRoom(
            ulong steamId,
            float hp,
            TttRole newRole,
            bool resetLoadout,
            string starterWeaponPrefab,
            bool removeVictimCorpse,
            bool chooseFarthestFromSurvivors)
        {
            if (CurrentPhase != RoundPhase.Active ||
                !_sessions.TryGetValue(steamId, out PlayerSessionState? session) ||
                session.IsAlive)
            {
                return false;
            }

            if (newRole != TttRole.None)
            {
                session.Role = newRole;
            }

            session.IsAlive = true;
            session.CorpseConfirmed = false;
            session.ShadowHp = Math.Max(1f, Math.Min(TttConstants.NormalizedMaxHp, hp));
            session.HauntingKillerSteamId = 0UL;

            ResolveMidRoundRespawnPad(
                session,
                chooseFarthestFromSurvivors,
                out float spawnX,
                out float spawnY,
                out float spawnZ,
                out float spawnYaw);

            session.LastX = spawnX;
            session.LastY = spawnY;
            session.LastZ = spawnZ;
            session.LastSafeArenaX = spawnX;
            session.LastSafeArenaY = spawnY;
            session.LastSafeArenaZ = spawnZ;

            if (removeVictimCorpse)
            {
                RemoveCorpsesForVictim(steamId, broadcastBurned: true);
            }

            RebuildActiveRoleRosters();
            RoleAssignmentPacket rolePkt = BuildRoleAssignmentPacketForSession(session);
            _lastRolePackets[steamId] = rolePkt;

            var respawnPkt = new MidRoundRespawnPacket
            {
                X = spawnX,
                Y = spawnY,
                Z = spawnZ,
                Yaw = spawnYaw,
                Hp = session.ShadowHp,
                ResetLoadout = resetLoadout,
                StarterWeaponPrefab = starterWeaponPrefab ?? string.Empty,
                NewRole = session.Role
            };
            _lastMidRoundRespawnsForTest[steamId] = respawnPkt;

            OnServerMidRoundRespawn?.Invoke(steamId, respawnPkt);

            if (session.IsBot)
            {
                ActiveBotManager.OnBotRevived(steamId, spawnX, spawnY, spawnZ);
            }
            else if (CanSendNetwork && session.PeerId != 0L)
            {
                SendMidRoundRespawnSafe(session.PeerId, respawnPkt);
                SendAssignRoleSafe(session.PeerId, rolePkt);
                bool canSeeRealClock =
                    session.Role == TttRole.Traitor ||
                    !IsClassicTttFamily(ActiveGameMode);
                SendRoundStateSafe(session.PeerId, new RoundStatePacket
                {
                    RoundId = CurrentRoundId,
                    Phase = CurrentPhase,
                    RemainingSeconds = canSeeRealClock
                        ? Math.Max(0f, RemainingSeconds)
                        : Math.Max(0f, _baseClockRemainingSeconds),
                    IsHaste = Settings.HasteEnabled && IsClassicTttFamily(ActiveGameMode) && CurrentPhase == RoundPhase.Active,
                    HasteAddedSeconds = canSeeRealClock ? _hasteAddedTotalSeconds : 0f,
                    LocalIsDead = false,
                    ActiveMode = ActiveGameMode,
                    ActiveMutators = ActiveMutators
                });
            }

            if (!string.IsNullOrWhiteSpace(starterWeaponPrefab))
            {
                string grantedPrefab = starterWeaponPrefab!;
                if (!_grantedItemsForTest.TryGetValue(steamId, out List<string>? granted))
                {
                    granted = new List<string>(2);
                    _grantedItemsForTest[steamId] = granted;
                }
                granted.Add(grantedPrefab);
                OnServerGrantWeaponRequested?.Invoke(steamId, grantedPrefab);
            }

            BroadcastModeAuraSync();
            BroadcastTailoredRosters();
            return true;
        }

        public void ResolveMidRoundRespawnPad(
            PlayerSessionState session,
            bool chooseFarthestFromSurvivors,
            out float x,
            out float y,
            out float z,
            out float yaw)
        {
            yaw = 0f;
            IReadOnlyList<(float x, float y, float z, float yaw)>? spawns = SpawnPadsOverrideForTest;
            if (spawns == null && CanSendNetwork)
            {
                spawns = TryGetAllArenaSpawnsSafe();
            }

            if (spawns != null && spawns.Count > 0)
            {
                if (chooseFarthestFromSurvivors)
                {
                    int bestIdx = PickFarthestPadIndexFromLivingSurvivors(spawns, session.SteamId);
                    (x, y, z, yaw) = spawns[bestIdx];
                    return;
                }

                int idx = (int)(session.SteamId % (ulong)spawns.Count);
                (x, y, z, yaw) = spawns[idx];
                return;
            }

            if (chooseFarthestFromSurvivors)
            {
                float cx = Settings.ArenaCenterX;
                float cy = Settings.ArenaElevationY + 1.5f;
                float cz = Settings.ArenaCenterZ;
                var fallbackPads = new (float x, float y, float z, float yaw)[]
                {
                    (cx + 18f, cy, cz, 270f),
                    (cx - 18f, cy, cz, 90f),
                    (cx, cy, cz + 18f, 180f),
                    (cx, cy, cz - 18f, 0f)
                };
                int bestIdx = PickFarthestPadIndexFromLivingSurvivors(fallbackPads, session.SteamId);
                (x, y, z, yaw) = fallbackPads[bestIdx];
                return;
            }

            float minSafeY = Settings.ArenaElevationY - 12f;
            if (IsFinite(session.LastSafeArenaX) &&
                IsFinite(session.LastSafeArenaY) &&
                IsFinite(session.LastSafeArenaZ) &&
                session.LastSafeArenaY >= minSafeY)
            {
                x = session.LastSafeArenaX;
                y = session.LastSafeArenaY;
                z = session.LastSafeArenaZ;
                return;
            }

            x = Settings.ArenaCenterX;
            y = Settings.ArenaElevationY + 1.5f;
            z = Settings.ArenaCenterZ;
        }

        private int PickFarthestPadIndexFromLivingSurvivors(
            IReadOnlyList<(float x, float y, float z, float yaw)> pads,
            ulong excludeSteamId)
        {
            var survivors = new List<PlayerSessionState>(_sessions.Count);
            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (s.IsAlive &&
                    s.SteamId != excludeSteamId &&
                    s.Role != TttRole.Infected &&
                    s.Role != TttRole.None)
                {
                    survivors.Add(s);
                }
            }

            if (survivors.Count == 0)
            {
                return (int)(excludeSteamId % (ulong)pads.Count);
            }

            int bestIndex = 0;
            float bestMinDistSq = -1f;
            for (int i = 0; i < pads.Count; i++)
            {
                (float px, float py, float pz, _) = pads[i];
                float minDistSq = float.MaxValue;
                for (int s = 0; s < survivors.Count; s++)
                {
                    PlayerSessionState surv = survivors[s];
                    float dSq = DistanceSquared(px, py, pz, surv.LastX, surv.LastY, surv.LastZ);
                    if (dSq < minDistSq)
                    {
                        minDistSq = dSq;
                    }
                }

                if (minDistSq > bestMinDistSq)
                {
                    bestMinDistSq = minDistSq;
                    bestIndex = i;
                }
            }

            return bestIndex;
        }

        private void RemoveCorpsesForVictim(ulong victimSteamId, bool broadcastBurned)
        {
            var corpseUidsToRemove = new List<int>(2);
            foreach (KeyValuePair<int, CorpseMetadata> kv in _corpses)
            {
                if (kv.Value.VictimSteamId == victimSteamId)
                {
                    corpseUidsToRemove.Add(kv.Key);
                }
            }

            bool anyTrapRemoved = false;
            for (int i = 0; i < corpseUidsToRemove.Count; i++)
            {
                int uid = corpseUidsToRemove[i];
                _corpses.Remove(uid);
                if (_trappedCorpses.Remove(uid))
                {
                    anyTrapRemoved = true;
                }
                _dnaTracker.RemoveSamplesForCorpse(uid, ownerFsm: this);
                OnServerCorpseRemoved?.Invoke(uid);
                if (broadcastBurned && CanSendNetwork)
                {
                    SendCorpseBurnedAllSafe(uid);
                }
            }

            if (anyTrapRemoved)
            {
                SendTraitorHazardHintsToTraitors();
            }

            var baggedToRemove = new List<int>(1);
            foreach (KeyValuePair<int, CorpseMetadata> kv in _baggedCorpses)
            {
                if (kv.Value.VictimSteamId == victimSteamId)
                {
                    baggedToRemove.Add(kv.Key);
                }
            }

            for (int i = 0; i < baggedToRemove.Count; i++)
            {
                int uid = baggedToRemove[i];
                _baggedCorpses.Remove(uid);
                foreach (PlayerSessionState s in _sessions.Values)
                {
                    if (s.BaggedCorpseUid == uid)
                    {
                        s.BaggedCorpseUid = 0;
                    }
                }
            }
        }

        public ulong[] GetHauntedSteamIds()
        {
            var haunted = new List<ulong>(4);
            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (s.IsAlive && s.HauntedByPhantomSteamId != 0UL)
                {
                    haunted.Add(s.SteamId);
                }
            }

            if (haunted.Count == 0)
            {
                return Array.Empty<ulong>();
            }

            haunted.Sort();
            return haunted.ToArray();
        }

        public void BroadcastPhantomHaunts()
        {
            ulong[] ids = GetHauntedSteamIds();
            _lastBroadcastHauntedSteamIds = ids;

            if (CanSendNetwork)
            {
                SendPhantomHauntSyncAllSafe(ids);
            }
        }

        public void ClearPhantomHauntForVictim(ulong phantomSteamId, string reason)
        {
            if (phantomSteamId == 0UL)
            {
                return;
            }

            bool changed = false;

            if (_sessions.TryGetValue(phantomSteamId, out PlayerSessionState? phantom) &&
                phantom.HauntingKillerSteamId != 0UL)
            {
                ulong killerSid = phantom.HauntingKillerSteamId;
                phantom.HauntingKillerSteamId = 0UL;
                changed = true;

                if (_sessions.TryGetValue(killerSid, out PlayerSessionState? killer) &&
                    killer.HauntedByPhantomSteamId == phantomSteamId)
                {
                    killer.HauntedByPhantomSteamId = 0UL;
                }
            }

            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (s.HauntedByPhantomSteamId == phantomSteamId)
                {
                    s.HauntedByPhantomSteamId = 0UL;
                    changed = true;
                }
            }

            if (changed)
            {
                BroadcastPhantomHaunts();

                if (!string.IsNullOrWhiteSpace(reason))
                {
                    string victimLabel = _sessions.TryGetValue(phantomSteamId, out PlayerSessionState? p)
                        ? p.PlayerName
                        : "Phantom";
                    string ts = FormatRoundElapsedTimestamp(GetWorldTime());
                    _killTimeline.Add($"{ts} {victimLabel}'s Phantom haunt was broken ({reason}).");
                }
            }
        }

        private void TryReviveHauntingPhantom(PlayerSessionState deadKiller, float now)
        {
            ulong phantomSteamId = deadKiller.HauntedByPhantomSteamId;
            deadKiller.HauntedByPhantomSteamId = 0UL;

            if (phantomSteamId != 0UL &&
                CurrentPhase == RoundPhase.Active &&
                _sessions.TryGetValue(phantomSteamId, out PlayerSessionState? phantom) &&
                !phantom.IsAlive &&
                phantom.Role == TttRole.Phantom &&
                phantom.HauntingKillerSteamId == deadKiller.SteamId)
            {
                bool revived = RespawnPlayerFromHoldingRoom(
                    phantomSteamId,
                    hp: 50f,
                    newRole: TttRole.Phantom,
                    resetLoadout: false,
                    starterWeaponPrefab: string.Empty,
                    removeVictimCorpse: true,
                    chooseFarthestFromSurvivors: false);

                if (revived)
                {
                    if (CanSendNetwork && !phantom.IsBot && phantom.PeerId != 0L)
                    {
                        SendPhantomReviveSafe(phantom.PeerId, phantom.LastX, phantom.LastY, phantom.LastZ, phantom.ShadowHp);
                    }

                    string ts = FormatRoundElapsedTimestamp(now);
                    _killTimeline.Add($"{ts} {phantom.PlayerName} (Phantom) revived at 50 HP after killer {deadKiller.PlayerName} fell!");
                }
            }

            BroadcastPhantomHaunts();
        }

        private void RebuildActiveRoleRosters()
        {
            var traitorVisible = new List<ulong>();
            var detectives = new List<ulong>();
            bool hasGlitch = false;
            bool suppressDetectiveRoster = ActiveGameMode == TttGameMode.Murder || !Settings.DetectiveHaloEnabled;

            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (s.Role == TttRole.Traitor)
                {
                    traitorVisible.Add(s.SteamId);
                }
                else if (s.Role == TttRole.Glitch)
                {
                    traitorVisible.Add(s.SteamId);
                    hasGlitch = true;
                }
                else if (s.Role == TttRole.Detective && !suppressDetectiveRoster)
                {
                    detectives.Add(s.SteamId);
                }
            }

            // Shuffle Traitor + Glitch visible roster via Fisher-Yates so list position never leaks Glitch identity.
            if (traitorVisible.Count > 1)
            {
                System.Random rng = ArenaRngOverrideForTest ?? _arenaRng;
                for (int i = traitorVisible.Count - 1; i > 0; i--)
                {
                    int j;
                    if (RoleRngOverrideForTest != null)
                    {
                        double sample = RoleRngOverrideForTest();
                        if (double.IsNaN(sample) || sample < 0.0) sample = 0.0;
                        if (sample >= 1.0) sample = 0.999999999;
                        j = (int)(sample * (i + 1));
                    }
                    else
                    {
                        j = rng.Next(i + 1);
                    }

                    ulong tmp = traitorVisible[i];
                    traitorVisible[i] = traitorVisible[j];
                    traitorVisible[j] = tmp;
                }
            }

            detectives.Sort();
            _activeTraitorVisibleRoster = traitorVisible.Count > 0 ? traitorVisible.ToArray() : Array.Empty<ulong>();
            _activeDetectiveRoster = detectives.Count > 0 ? detectives.ToArray() : Array.Empty<ulong>();
            _activeRoundHasGlitch = hasGlitch;
        }

        public RoleAssignmentPacket BuildRoleAssignmentPacketForSession(PlayerSessionState session)
        {
            if (session == null)
            {
                return new RoleAssignmentPacket();
            }

            bool isTraitor = session.Role == TttRole.Traitor && IsClassicTttFamily(ActiveGameMode);
            bool hideDetectives = ActiveGameMode == TttGameMode.Murder || !Settings.DetectiveHaloEnabled;
            return new RoleAssignmentPacket
            {
                RoundId = CurrentRoundId,
                Role = session.Role,
                Credits = session.Credits,
                FellowTraitorSteamIds = isTraitor
                    ? (ulong[])_activeTraitorVisibleRoster.Clone()
                    : Array.Empty<ulong>(),
                DetectiveSteamIds = hideDetectives
                    ? Array.Empty<ulong>()
                    : (ulong[])_activeDetectiveRoster.Clone(),
                HasGlitchWarning = isTraitor && _activeRoundHasGlitch
            };
        }

        internal PlayerSessionState RegisterBotSession(
            ulong botSteamId,
            long botPeerId,
            string botName,
            float x,
            float y,
            float z)
        {
            string cleanName = SanitizePlayerName(botName, botPeerId);
            if (_sessions.TryGetValue(botSteamId, out PlayerSessionState? existing))
            {
                existing.IsBot = true;
                existing.PeerId = botPeerId;
                existing.PlayerName = cleanName;
                existing.LastX = x;
                existing.LastY = y;
                existing.LastZ = z;
                existing.LastSafeArenaX = x;
                existing.LastSafeArenaY = y;
                existing.LastSafeArenaZ = z;
                _peerToSteam[botPeerId] = botSteamId;
                return existing;
            }

            bool spawnAlive = CurrentPhase == RoundPhase.Wait || CurrentPhase == RoundPhase.Prep;
            var session = new PlayerSessionState
            {
                SteamId = botSteamId,
                PeerId = botPeerId,
                PlayerName = cleanName,
                IsBot = true,
                Role = TttRole.None,
                IsAlive = spawnAlive,
                Karma = _karmaManager.GetKarma(botSteamId, Settings.StartingKarma),
                ShadowHp = TttConstants.NormalizedMaxHp,
                VoiceSpeakerId = _nextSpeakerId++,
                VoiceSessionToken = GenerateVoiceToken(),
                LastX = x,
                LastY = y,
                LastZ = z,
                LastSafeArenaX = x,
                LastSafeArenaY = y,
                LastSafeArenaZ = z
            };

            _sessions[botSteamId] = session;
            _peerToSteam[botPeerId] = botSteamId;
            _shadowHpAuditor.RegisterSession(session);

            if (CurrentPhase == RoundPhase.Prep)
            {
                _karmaBeforeRound[botSteamId] = session.Karma;
                session.IsAlive = true;
            }

            BroadcastTailoredRosters();
            return session;
        }

        internal void RemoveBotSession(ulong botSteamId)
        {
            if (!_sessions.TryGetValue(botSteamId, out PlayerSessionState? session) || !session.IsBot)
            {
                return;
            }

            HandlePlayerDisconnected(botSteamId, GetWorldTime());
        }

        /// <summary>
        /// Authoritative PvP weapon/hazard damage against a bot session (applies Jester 0-dmg, Karma scaling,
        /// body armor mitigation, RDM friendly penalty, ShadowHpAuditor, and HandlePlayerDeath -> TTT_Corpse + DNA).
        /// </summary>
        public bool ApplyAuthoritativeBotDamage(
            ulong botSteamId,
            float rawDamage,
            ulong killerSteamId,
            string weaponName,
            bool ignoreArmor = false)
        {
            if (CurrentPhase != RoundPhase.Active ||
                float.IsNaN(rawDamage) ||
                float.IsInfinity(rawDamage) ||
                rawDamage <= 0f)
            {
                return false;
            }

            if (!_sessions.TryGetValue(botSteamId, out PlayerSessionState? victim) || !victim.IsAlive)
            {
                return false;
            }

            PlayerSessionState? killer = null;
            if (killerSteamId != 0UL && killerSteamId != botSteamId)
            {
                _sessions.TryGetValue(killerSteamId, out killer);
            }

            if (killer != null && killer.Role.IsZeroDamageRole())
            {
                return false;
            }

            bool useKarmaScale = IsKarmaActiveForCurrentRound && Settings.KarmaDamageScalingEnabled;
            float karmaScale = killer != null
                ? KarmaManager.ComputeDamageScale(
                    killer.Karma,
                    Settings.MinKarma,
                    Settings.StartingKarma,
                    useKarmaScale,
                    Settings.KarmaMinDamageMultiplier)
                : 1.0f;

            float scaledRaw = rawDamage * karmaScale;
            ApplyServerHazardDamage(botSteamId, scaledRaw, killerSteamId, weaponName, ignoreArmor);
            return true;
        }

        public bool ForceSwitchGameModeAndStartPrep(TttGameMode mode)
        {
            if (!Enum.IsDefined(typeof(TttGameMode), mode))
            {
                return false;
            }

            Settings.DefaultGameMode = mode;
            ForcedNextGameMode = mode;
            IsWarmupDuelActive = false;

            if (CanSendNetwork)
            {
                PersistDefaultGameModeToConfigSafe(mode);
            }

            MarkConfigDirty();
            BroadcastConfigSync();
            StartPrep(GetWorldTime());
            return true;
        }

        public void SetMutator(RoundMutator mutator, bool applyToCurrentRound = true)
        {
            ForcedNextMutators = mutator;

            if (applyToCurrentRound && (CurrentPhase == RoundPhase.Prep || CurrentPhase == RoundPhase.Active))
            {
                ActiveMutators = MapRotationAndVoteManager.FilterMutatorsForMode(mutator, ActiveGameMode);

                if (CurrentPhase == RoundPhase.Active)
                {
                    if ((ActiveMutators & RoundMutator.GoldenCrossbowsOnly) != 0)
                    {
                        foreach (PlayerSessionState s in _sessions.Values)
                        {
                            if (s.IsAlive)
                            {
                                GrantRoundItem(s, TttWeaponIds.InstagibCrossbow);
                                GrantRoundItem(s, "BoltBone");
                            }
                        }
                    }

                    if ((ActiveMutators & RoundMutator.AshlandsCinderStorm) != 0)
                    {
                        if (ActiveCinderStormRemainingSeconds <= 0f && _nextCinderStormWorldTime <= 0f)
                        {
                            _nextCinderStormWorldTime = GetWorldTime() + Math.Max(2.0f, TttBalanceConfig.Current.CinderStormInterval);
                        }
                    }
                    else if (ActiveCinderStormRemainingSeconds > 0f || _nextCinderStormWorldTime > 0f)
                    {
                        bool wasActive = ActiveCinderStormRemainingSeconds > 0f;
                        ActiveCinderStormRemainingSeconds = 0f;
                        _nextCinderStormWorldTime = 0f;
                        _nextCinderStormTickWorldTime = 0f;
                        if (wasActive)
                        {
                            BroadcastSabotageSyncInternal(BuildCurrentSabotageSyncPacket());
                        }
                    }

                    if ((ActiveMutators & RoundMutator.DraugrValkyriePact) == 0)
                    {
                        ActiveBotManager.DespawnAllDraugrThralls(this);
                    }
                }
                else if ((ActiveMutators & RoundMutator.DraugrValkyriePact) == 0)
                {
                    ActiveBotManager.DespawnAllDraugrThralls(this);
                }

                if (CanSendNetwork)
                {
                    SendArenaSyncAllSafe(BuildArenaSyncPacket());
                }

                BroadcastTailoredRoundStates();
            }
        }

        public void AdminRestartRound()
        {
            IsRoundPaused = false;
            if (_sessions.Count == 0)
            {
                TransitionToWait();
                return;
            }

            StartPrep(GetWorldTime());
        }

        public bool AdminEndRound(WinningTeam winner, string reason)
        {
            if (CurrentPhase != RoundPhase.Active && CurrentPhase != RoundPhase.Prep)
            {
                return false;
            }

            IsRoundPaused = false;
            WinningTeam resolvedWinner = winner == WinningTeam.None ? WinningTeam.Draw : winner;
            string resolvedReason = string.IsNullOrWhiteSpace(reason)
                ? $"Round ended by Admin ({resolvedWinner})."
                : reason;
            StartPost(resolvedWinner, resolvedReason, GetWorldTime());
            return true;
        }

        public void AdminPauseRound()
        {
            IsRoundPaused = true;
            MarkConfigDirty();
            BroadcastConfigSync();
            BroadcastTailoredRoundStates();
        }

        public void AdminResumeRound()
        {
            IsRoundPaused = false;
            MarkConfigDirty();
            BroadcastConfigSync();
            BroadcastTailoredRoundStates();
        }

        public bool ForceSwitchArenaAndStartPrep(string arenaName)
        {
            if (string.IsNullOrWhiteSpace(arenaName))
            {
                return false;
            }

            string cleanArena = TttTextSanitizer.SanitizeRichText(arenaName.Trim(), 64);
            if (cleanArena.Length == 0)
            {
                return false;
            }

            Settings.ActiveArenaName = cleanArena;
            MapRotation.SetCurrentArena(cleanArena);
            MapRotation.CloseVote();

            if (CanSendNetwork)
            {
                PersistActiveArenaToConfigSafe(cleanArena);
            }

            OnArenaChanged?.Invoke(cleanArena);
            StartPrep(GetWorldTime());
            return true;
        }

        public bool ForceSetRole(ulong targetSteamId, TttRole newRole, out string statusMessage)
        {
            statusMessage = string.Empty;
            if (newRole == TttRole.None || !Enum.IsDefined(typeof(TttRole), newRole))
            {
                statusMessage = "Invalid role. Use Innocent, Detective, Traitor, Jester, Glitch, Phantom, Swapper, Deputy, Jackal, Medium, Infected, or Hunter.";
                return false;
            }

            if (!_sessions.TryGetValue(targetSteamId, out PlayerSessionState? target))
            {
                statusMessage = "Target player not found.";
                return false;
            }

            target.Role = newRole;
            if (newRole == TttRole.Traitor)
            {
                int minCreds = Math.Max(0, Settings.TraitorStartingCredits);
                if (target.Credits < minCreds) target.Credits = minCreds;
            }
            else if (newRole == TttRole.Detective)
            {
                int minCreds = Math.Max(0, Settings.DetectiveStartingCredits);
                if (target.Credits < minCreds) target.Credits = minCreds;
                target.HasDnaScanner = true;
                if (Settings.DetectiveFreeArmor)
                {
                    target.HasBodyArmor = true;
                    target.ShadowArmor = Settings.BodyArmorValue;
                }
            }
            else if (newRole == TttRole.Jackal)
            {
                if (target.Credits < 1) target.Credits = 1;
            }
            else if (newRole == TttRole.Hunter)
            {
                target.Credits = 0;
                target.HasAssassinDagger = true;
                target.HasDisguiser = true;
                target.DisguiserActive = true;
                target.HunterDaggerReadyAt = 0f;
                target.HunterSmokeNextAt = GetWorldTime() + HunterSmokeReplenishSeconds;
                GrantRoundItem(target, TttShopItemIds.Disguiser);
                GrantRoundItem(target, TttShopItemIds.AssassinDagger);
                GrantRoundItem(target, TttWeaponIds.SmokeBomb);
            }
            else
            {
                target.Credits = 0;
            }

            RebuildActiveRoleRosters();

            // Refresh RoleAssignmentPacket for target AND all Traitors (in case Traitor/Glitch roster changed).
            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (s.SteamId == target.SteamId || s.Role == TttRole.Traitor)
                {
                    RoleAssignmentPacket pkt = BuildRoleAssignmentPacketForSession(s);
                    _lastRolePackets[s.SteamId] = pkt;

                    if (CanSendNetwork && !s.IsBot && s.PeerId != 0L)
                    {
                        SendAssignRoleSafe(s.PeerId, pkt);
                        if (s.SteamId == target.SteamId)
                        {
                            SendCreditUpdateSafe(s.PeerId, s.Credits, "admin_forcerole");
                            if (newRole == TttRole.Detective && IsClassicTttFamily(ActiveGameMode))
                            {
                                SendGrantShopItemSafe(s.PeerId, TttShopItemIds.DnaScanner);
                                if (Settings.DetectiveFreeArmor)
                                {
                                    SendGrantShopItemSafe(s.PeerId, TttShopItemIds.BodyArmor);
                                }
                            }
                        }
                    }
                }
            }

            if (IsClassicTttFamily(ActiveGameMode))
            {
                _trapController.SendButtonsToTraitors(_sessions.Values, GetWorldTime(), !CanSendNetwork);
            }

            BroadcastModeAuraSync();
            BroadcastTailoredRosters();

            statusMessage = $"Set {target.PlayerName} role to {newRole}.";
            return true;
        }

        public bool AddCredits(ulong targetSteamId, int delta, out string statusMessage)
        {
            statusMessage = string.Empty;
            if (!_sessions.TryGetValue(targetSteamId, out PlayerSessionState? target))
            {
                statusMessage = "Target player not found.";
                return false;
            }

            int updated = Math.Max(0, target.Credits + delta);
            target.Credits = updated;

            if (CanSendNetwork && !target.IsBot && target.PeerId != 0L)
            {
                SendCreditUpdateSafe(target.PeerId, updated, "admin_addcredits");
            }

            statusMessage = $"Updated {target.PlayerName} credits to {updated} ({(delta >= 0 ? "+" : string.Empty)}{delta}).";
            return true;
        }

        // ------------------------------------------------------------------
        // v3.2.0 Custom Roles Pack #2 (Swapper, Deputy, Medium) & Fenrir Eclipse
        // ------------------------------------------------------------------

        public bool TryTriggerEclipseBlackout(ulong activatorSteamId, out string error)
        {
            error = string.Empty;
            if (CurrentPhase != RoundPhase.Active)
            {
                error = "Fenrir Eclipse can only be triggered during an active round.";
                return false;
            }

            if (!Settings.EnableSabotageEvents)
            {
                error = "Sabotage events are disabled on this server.";
                return false;
            }

            if (!_sessions.TryGetValue(activatorSteamId, out PlayerSessionState? activator) ||
                !activator.IsAlive ||
                activator.Role != TttRole.Traitor)
            {
                error = "Only a living Traitor can trigger Fenrir Eclipse.";
                return false;
            }

            if (ActiveEclipseRemainingSeconds > 0f)
            {
                error = "Fenrir Eclipse is already active.";
                return false;
            }

            float now = GetWorldTime();
            if (now < NextEclipseAllowedAt)
            {
                int rem = (int)Math.Ceiling(NextEclipseAllowedAt - now);
                error = $"Fenrir Eclipse on cooldown ({rem}s remaining).";
                return false;
            }

            ActivateEclipseBlackoutInternal(now);
            return true;
        }

        internal bool ForceTriggerEclipseBlackoutForAdmin(out string error)
        {
            error = string.Empty;
            if (CurrentPhase != RoundPhase.Active)
            {
                error = "Fenrir Eclipse can only be triggered during an active round.";
                return false;
            }

            if (!Settings.EnableSabotageEvents)
            {
                error = "Sabotage events are disabled on this server.";
                return false;
            }

            if (ActiveEclipseRemainingSeconds > 0f)
            {
                error = "Fenrir Eclipse is already active.";
                return false;
            }

            ActivateEclipseBlackoutInternal(GetWorldTime());
            return true;
        }

        public bool TryTriggerRavenFog(ulong activatorSteamId, out string feedback)
        {
            if (!Settings.EnableSabotageEvents)
            {
                feedback = "Sabotage events are disabled on this server.";
                return false;
            }

            bool hasSession = _sessions.TryGetValue(activatorSteamId, out PlayerSessionState? activator);
            TttRole role = hasSession && activator != null ? activator.Role : TttRole.None;
            bool isAlive = hasSession && activator != null && activator.IsAlive;
            float now = GetWorldTime();

            if (!_ravenFogEngine.TryTriggerRavenFogCore(
                    CurrentPhase,
                    role,
                    isAlive,
                    now,
                    out feedback))
            {
                return false;
            }

            ActiveRavenFogRemainingSeconds = _ravenFogEngine.GetRemainingDurationSeconds(now);
            BroadcastSabotageSyncInternal(BuildCurrentSabotageSyncPacket("Odin's Raven Fog"));

            if (CanSendNetwork)
            {
                foreach (PlayerSessionState s in _sessions.Values)
                {
                    if (!s.IsBot && s.PeerId != 0L)
                    {
                        SendReceiveChatSafe(s.PeerId, ChatChannel.System, "Sabotage", 0, TttValheimTwistsRuntime.RavenFogAlertMessage);
                    }
                }
            }

            string ts = FormatRoundElapsedTimestamp(now);
            _killTimeline.Add($"{ts} {TttValheimTwistsRuntime.RavenFogAlertMessage}");
            return true;
        }

        private SabotageSyncPacket BuildCurrentSabotageSyncPacket(string? triggeredByLabel = null)
        {
            bool eclipseActive = ActiveEclipseRemainingSeconds > 0f;
            bool cinderActive = ActiveCinderStormRemainingSeconds > 0f;
            bool ravenFogActive = ActiveRavenFogRemainingSeconds > 0f;
            string label = triggeredByLabel ??
                (eclipseActive
                    ? "Fenrir Eclipse"
                    : (ravenFogActive
                        ? "Odin's Raven Fog"
                        : (cinderActive ? "Ashlands Cinder Storm" : string.Empty)));
            return new SabotageSyncPacket
            {
                EclipseActive = eclipseActive,
                RemainingSeconds = eclipseActive ? ActiveEclipseRemainingSeconds : 0f,
                TriggeredByLabel = label,
                CinderStormActive = cinderActive,
                CinderStormRemainingSeconds = cinderActive ? ActiveCinderStormRemainingSeconds : 0f,
                RavenFogActive = ravenFogActive,
                RavenFogRemainingSeconds = ravenFogActive ? ActiveRavenFogRemainingSeconds : 0f
            };
        }

        private void ActivateEclipseBlackoutInternal(float now)
        {
            ActiveEclipseRemainingSeconds = Math.Max(5f, Settings.EclipseDurationSeconds);
            NextEclipseAllowedAt = now + ActiveEclipseRemainingSeconds + Math.Max(5f, Settings.EclipseCooldownSeconds);

            BroadcastSabotageSyncInternal(BuildCurrentSabotageSyncPacket("Fenrir Eclipse"));

            const string eclipseChat = "FENRIR ECLIPSE! The Traitors have blotted out the sun!";
            if (CanSendNetwork)
            {
                foreach (PlayerSessionState s in _sessions.Values)
                {
                    if (!s.IsBot && s.PeerId != 0L)
                    {
                        SendReceiveChatSafe(s.PeerId, ChatChannel.System, "Sabotage", 0, eclipseChat);
                    }
                }
            }

            string ts = FormatRoundElapsedTimestamp(now);
            _killTimeline.Add($"{ts} {eclipseChat}");
        }

        private void ClearSabotageStates(bool broadcastIfActive)
        {
            bool wasActive = ActiveEclipseRemainingSeconds > 0f ||
                             ActiveCinderStormRemainingSeconds > 0f ||
                             ActiveRavenFogRemainingSeconds > 0f;
            ActiveEclipseRemainingSeconds = 0f;
            NextEclipseAllowedAt = 0f;
            ActiveCinderStormRemainingSeconds = 0f;
            ActiveRavenFogRemainingSeconds = 0f;
            _ravenFogEngine.Reset();
            _nextCinderStormWorldTime = 0f;
            _nextCinderStormTickWorldTime = 0f;
            if (broadcastIfActive && wasActive)
            {
                BroadcastSabotageSyncInternal(BuildCurrentSabotageSyncPacket(string.Empty));
            }
        }

        private void BroadcastSabotageSyncInternal(SabotageSyncPacket pkt)
        {
            _lastSabotageSyncForTest = pkt;
            if (CanSendNetwork)
            {
                BroadcastSabotageSyncSafe(pkt);
            }
        }

        private void ExecuteSwapperSoulTrade(PlayerSessionState swapper, PlayerSessionState killer, float now)
        {
            TttRole inheritedRole = killer.Role;
            int inheritedCredits = killer.Credits;

            if (inheritedRole == TttRole.Medium)
            {
                ClearSpiritEchoesForPlayer(killer);
            }

            // Swapper survives, keeps full normalized HP, and inherits killer's role & credits.
            swapper.IsAlive = true;
            swapper.ShadowHp = TttConstants.NormalizedMaxHp;
            swapper.Role = inheritedRole;
            swapper.Credits = Math.Max(swapper.Credits, inheritedCredits);
            swapper.PoisonedByMeadBrewerSteamId = 0UL;
            swapper.PoisonedByMeadBrewerName = string.Empty;
            swapper.MeadPoisonActivateWorldTime = 0f;
            swapper.MeadPoisonEndWorldTime = 0f;
            swapper.NextMeadPoisonTickWorldTime = 0f;
            _meadPoisonWarningSent.Remove(swapper.SteamId);
            if (inheritedRole == TttRole.Detective)
            {
                swapper.HasDnaScanner = true;
                if (Settings.DetectiveFreeArmor)
                {
                    swapper.HasBodyArmor = true;
                    swapper.ShadowArmor = Settings.BodyArmorValue;
                }
            }

            // Killer takes the Swapper curse and dies instead with 0 RDM Karma penalty.
            killer.Role = TttRole.Swapper;
            killer.Credits = 0;

            string ts = FormatRoundElapsedTimestamp(now);
            _killTimeline.Add($"{ts} {killer.PlayerName} slew the Swapper {swapper.PlayerName} and traded souls!");

            RebuildActiveRoleRosters();

            RoleAssignmentPacket swapperRolePkt = BuildRoleAssignmentPacketForSession(swapper);
            _lastRolePackets[swapper.SteamId] = swapperRolePkt;

            var refreshPkt = new MidRoundRespawnPacket
            {
                X = swapper.LastX,
                Y = swapper.LastY,
                Z = swapper.LastZ,
                Yaw = 0f,
                Hp = TttConstants.NormalizedMaxHp,
                ResetLoadout = false,
                StarterWeaponPrefab = string.Empty,
                NewRole = inheritedRole
            };
            _lastMidRoundRespawnsForTest[swapper.SteamId] = refreshPkt;
            OnServerMidRoundRespawn?.Invoke(swapper.SteamId, refreshPkt);

            if (CanSendNetwork && !swapper.IsBot && swapper.PeerId != 0L)
            {
                SendAssignRoleSafe(swapper.PeerId, swapperRolePkt);
                SendMidRoundRespawnSafe(swapper.PeerId, refreshPkt);
                SendCreditUpdateSafe(swapper.PeerId, swapper.Credits, "swapper_soul_trade");
                SendReceiveChatSafe(
                    swapper.PeerId,
                    ChatChannel.System,
                    "Swapper",
                    0,
                    $"{killer.PlayerName} slew you and traded souls! You are now {inheritedRole}.");
            }

            if (inheritedRole == TttRole.Detective)
            {
                GrantRoundItem(swapper, TttShopItemIds.DnaScanner);
                if (Settings.DetectiveFreeArmor)
                {
                    GrantRoundItem(swapper, TttShopItemIds.BodyArmor);
                }
            }

            if (CanSendNetwork && !killer.IsBot && killer.PeerId != 0L)
            {
                SendReceiveChatSafe(
                    killer.PeerId,
                    ChatChannel.System,
                    "Swapper",
                    0,
                    $"You slew the Swapper {swapper.PlayerName} and traded souls!");
            }

            if (inheritedRole == TttRole.Traitor)
            {
                foreach (PlayerSessionState other in _sessions.Values)
                {
                    if (other.IsAlive && other.Role == TttRole.Traitor && other.SteamId != swapper.SteamId)
                    {
                        RoleAssignmentPacket traitorPkt = BuildRoleAssignmentPacketForSession(other);
                        _lastRolePackets[other.SteamId] = traitorPkt;
                        if (CanSendNetwork && !other.IsBot && other.PeerId != 0L)
                        {
                            SendAssignRoleSafe(other.PeerId, traitorPkt);
                        }
                    }
                }

                _trapController.SendButtonsToTraitors(_sessions.Values, now, !CanSendNetwork);
            }

            // Kill the attacker with "Swapper Curse" and killerSteamId = 0 (0 RDM Karma penalty, killer enters spectator).
            HandlePlayerDeath(
                killer.SteamId,
                killerSteamId: 0UL,
                weaponName: "Swapper Curse",
                killDistanceMeters: 0f,
                posX: killer.LastX,
                posY: killer.LastY,
                posZ: killer.LastZ);

            if (inheritedRole == TttRole.Detective)
            {
                BroadcastTailoredRosters();
            }
        }

        private void TryPromoteLivingDeputy(float now)
        {
            PlayerSessionState? chosenDeputy = null;
            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (s.IsAlive && s.Role == TttRole.Deputy)
                {
                    if (chosenDeputy == null || s.SteamId < chosenDeputy.SteamId)
                    {
                        chosenDeputy = s;
                    }
                }
            }

            if (chosenDeputy == null)
            {
                return;
            }

            chosenDeputy.Role = TttRole.Detective;
            chosenDeputy.Credits += 1;
            chosenDeputy.HasDnaScanner = true;
            if (Settings.DetectiveFreeArmor)
            {
                chosenDeputy.HasBodyArmor = true;
                chosenDeputy.ShadowArmor = Settings.BodyArmorValue;
            }

            RebuildActiveRoleRosters();
            RoleAssignmentPacket depPkt = BuildRoleAssignmentPacketForSession(chosenDeputy);
            _lastRolePackets[chosenDeputy.SteamId] = depPkt;

            GrantRoundItem(chosenDeputy, TttShopItemIds.DnaScanner);
            if (Settings.DetectiveFreeArmor)
            {
                GrantRoundItem(chosenDeputy, TttShopItemIds.BodyArmor);
            }

            if (CanSendNetwork && !chosenDeputy.IsBot && chosenDeputy.PeerId != 0L)
            {
                SendAssignRoleSafe(chosenDeputy.PeerId, depPkt);
                SendCreditUpdateSafe(chosenDeputy.PeerId, chosenDeputy.Credits, "deputy_promoted");
            }

            const string announcement = "The Detective has fallen! A Deputy has stepped up to take the badge!";
            if (CanSendNetwork)
            {
                foreach (PlayerSessionState s in _sessions.Values)
                {
                    if (!s.IsBot && s.PeerId != 0L)
                    {
                        SendReceiveChatSafe(s.PeerId, ChatChannel.System, "Detective", 0, announcement);
                    }
                }
            }

            string ts = FormatRoundElapsedTimestamp(now);
            _killTimeline.Add($"{ts} {chosenDeputy.PlayerName} (Deputy) stepped up as the new Detective!");
            BroadcastTailoredRosters();
        }

        private void TickSpiritEchoes()
        {
            float echoRange = Math.Max(1.0f, TttBalanceConfig.Current.MediumEchoRange);
            float echoRangeSq = echoRange * echoRange;

            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (!s.IsAlive || s.Role != TttRole.Medium)
                {
                    continue;
                }

                var entries = new List<SpiritEchoEntry>();
                foreach (CorpseMetadata c in _corpses.Values)
                {
                    if (c.IsPubliclyConfirmed)
                    {
                        continue;
                    }

                    if (DistanceSquared(s.LastX, s.LastY, s.LastZ, c.PosX, c.PosY, c.PosZ) <= echoRangeSq)
                    {
                        entries.Add(new SpiritEchoEntry
                        {
                            CorpseUid = c.CorpseUid,
                            X = c.PosX,
                            Y = c.PosY,
                            Z = c.PosZ,
                            NearbyLivingWitnessCount = c.NearbyLivingWitnessCountAtDeath
                        });
                    }
                }

                entries.Sort((a, b) => a.CorpseUid.CompareTo(b.CorpseUid));
                _lastSpiritEchoesForTest[s.SteamId] = entries;

                if (CanSendNetwork && !s.IsBot && s.PeerId != 0L)
                {
                    SendSpiritEchoSafe(s.PeerId, entries);
                }
            }
        }

        private void ClearSpiritEchoesForPlayer(PlayerSessionState session)
        {
            if (session == null)
            {
                return;
            }

            _lastSpiritEchoesForTest[session.SteamId] = new List<SpiritEchoEntry>();
            if (CanSendNetwork && !session.IsBot && session.PeerId != 0L)
            {
                SendSpiritEchoSafe(session.PeerId, Array.Empty<SpiritEchoEntry>());
            }
        }

        private void ClearAllMediumSpiritEchoes()
        {
            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (s.Role == TttRole.Medium)
                {
                    ClearSpiritEchoesForPlayer(s);
                }
            }
        }

        // ------------------------------------------------------------------
        // v3.3.0 Arena Support/Roof Geometry, Banquet Mead, Raven Scout & Chaos Mutators
        // ------------------------------------------------------------------

        private static readonly Dictionary<string, (float HalfW, float HalfD)> ArenaFloorHalfExtents =
            new Dictionary<string, (float, float)>(StringComparer.OrdinalIgnoreCase)
            {
                { "stone_floor_2x2", (1.05f, 1.05f) },
                { "stone_floor", (1.05f, 1.05f) },
                { "wood_floor", (1.05f, 1.05f) },
                { "wood_floor_1x1", (0.55f, 0.55f) },
                { "blackmarble_floor", (1.05f, 1.05f) },
                { "iron_grate", (1.05f, 1.05f) },
                { "wood_stair", (1.05f, 1.05f) },
                { "stone_stair", (1.05f, 1.05f) },
                { "darkwood_floor", (1.05f, 1.05f) },
                { "ashwood_floor", (1.05f, 1.05f) },
                { "grausten_floor_2x2", (1.05f, 1.05f) },
                { "grausten_floor_4x4", (2.05f, 2.05f) }
            };

        private static bool TryGetArenaFloorHalfExtents(string? prefab, out float halfW, out float halfD)
        {
            if (string.IsNullOrWhiteSpace(prefab))
            {
                halfW = 0f;
                halfD = 0f;
                return false;
            }

            if (ArenaFloorHalfExtents.TryGetValue(prefab!, out var ext))
            {
                halfW = ext.HalfW;
                halfD = ext.HalfD;
                return true;
            }

            if (prefab!.IndexOf("floor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                prefab.IndexOf("stair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                prefab.IndexOf("grate", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                halfW = 1.05f;
                halfD = 1.05f;
                return true;
            }

            halfW = 0f;
            halfD = 0f;
            return false;
        }

        private bool TryResolveActiveArenaGeometry(
            out ValheimTTT.Arena.ArenaDefinition? def,
            out float centerX,
            out float elevationY,
            out float centerZ)
        {
            if (ActiveArenaDefinition != null)
            {
                def = ActiveArenaDefinition;
                centerX = Settings.ArenaCenterX;
                elevationY = Settings.ArenaElevationY;
                centerZ = Settings.ArenaCenterZ;
                return true;
            }

            if (CanSendNetwork)
            {
                (def, centerX, elevationY, centerZ) = TryGetLoadedArenaDefinitionSafe();
                return def != null;
            }

            def = null;
            centerX = Settings.ArenaCenterX;
            elevationY = Settings.ArenaElevationY;
            centerZ = Settings.ArenaCenterZ;
            return false;
        }

        public bool IsPositionSupportedByActiveArenaFloor(float x, float y, float z)
        {
            if (!IsFinite(x) || !IsFinite(y) || !IsFinite(z))
            {
                return false;
            }

            if (!TryResolveActiveArenaGeometry(
                    out ValheimTTT.Arena.ArenaDefinition? def,
                    out float cx,
                    out float cy,
                    out float cz) ||
                def == null ||
                def.Pieces.Count == 0)
            {
                return true;
            }

            if (ValheimTTT.Arena.TttGroundedSiteLocator.IsOpenWorldArenaName(def.Name) || cy < 5000f)
            {
                return true;
            }

            float rx = x - cx;
            float ry = y - cy;
            float rz = z - cz;

            for (int i = 0; i < def.Pieces.Count; i++)
            {
                ValheimTTT.Arena.BlueprintPieceDef p = def.Pieces[i];
                if (!TryGetArenaFloorHalfExtents(p.Prefab, out float halfW, out float halfD))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(p.AdditionalInfo) &&
                    p.AdditionalInfo.StartsWith("trapdoor", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                float hw = halfW * Math.Max(0.1f, Math.Abs(p.ScaleX));
                float hd = halfD * Math.Max(0.1f, Math.Abs(p.ScaleZ));
                if (Math.Abs(ry - p.PosY) <= 2.2f &&
                    Math.Abs(rx - p.PosX) <= hw &&
                    Math.Abs(rz - p.PosZ) <= hd)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsPositionUnderBlueprintRoofs(
            float x,
            float y,
            float z,
            ValheimTTT.Arena.ArenaDefinition? arena)
        {
            if (arena == null || arena.Pieces.Count == 0 || !IsFinite(x) || !IsFinite(y) || !IsFinite(z))
            {
                return false;
            }

            for (int i = 0; i < arena.Pieces.Count; i++)
            {
                ValheimTTT.Arena.BlueprintPieceDef p = arena.Pieces[i];
                if (p == null || string.IsNullOrWhiteSpace(p.Prefab))
                {
                    continue;
                }

                // Exclude porous iron grates and trapdoor pieces (which drop open).
                if (p.Prefab.IndexOf("iron_grate", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(p.AdditionalInfo) &&
                    p.AdditionalInfo.StartsWith("trapdoor", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                bool isRoof = p.Prefab.IndexOf("roof", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              p.Prefab.IndexOf("ceiling", StringComparison.OrdinalIgnoreCase) >= 0;
                float floorHalfW = 0f;
                float floorHalfD = 0f;
                bool isUpperFloor = !isRoof && TryGetArenaFloorHalfExtents(p.Prefab, out floorHalfW, out floorHalfD);
                if (!isRoof && !isUpperFloor)
                {
                    continue;
                }

                float dy = p.PosY - y;
                float baseHalfW;
                float baseHalfD;
                if (isRoof)
                {
                    if (dy < 0.5f || dy > 14.0f)
                    {
                        continue;
                    }

                    baseHalfW = 2.6f;
                    baseHalfD = 2.6f;
                }
                else
                {
                    if (dy < 1.5f || dy > 12.0f)
                    {
                        continue;
                    }

                    baseHalfW = Math.Max(1.25f, floorHalfW);
                    baseHalfD = Math.Max(1.25f, floorHalfD);
                }

                float hw = baseHalfW * Math.Max(0.1f, Math.Abs(p.ScaleX));
                float hd = baseHalfD * Math.Max(0.1f, Math.Abs(p.ScaleZ));
                if (Math.Abs(x - p.PosX) <= hw && Math.Abs(z - p.PosZ) <= hd)
                {
                    return true;
                }
            }

            return false;
        }

        public bool IsPositionUnderActiveArenaRoof(float x, float y, float z)
        {
            if (!IsFinite(x) || !IsFinite(y) || !IsFinite(z))
            {
                return false;
            }

            if (TryResolveActiveArenaGeometry(
                    out ValheimTTT.Arena.ArenaDefinition? def,
                    out float cx,
                    out float cy,
                    out float cz) &&
                def != null &&
                def.Pieces.Count > 0)
            {
                if (IsPositionUnderBlueprintRoofs(x - cx, y - cy, z - cz, def))
                {
                    return true;
                }
            }

            if (CanSendNetwork && IsLiveUnityRoofRaycastHitSafe(x, y, z))
            {
                return true;
            }

            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsLiveUnityRoofRaycastHitSafe(float x, float y, float z)
        {
            var origin = new Vector3(x, y + 1.1f, z);
            RaycastHit[] hits = Physics.RaycastAll(
                origin,
                Vector3.up,
                14.0f,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            if (hits == null || hits.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < hits.Length; i++)
            {
                Collider? col = hits[i].collider;
                if (col == null || col.isTrigger)
                {
                    continue;
                }

                if (col.GetComponentInParent<Character>() != null ||
                    col.GetComponentInParent<TttBotAvatar>() != null)
                {
                    continue;
                }

                string colName = col.name ?? string.Empty;
                string rootName = col.transform != null && col.transform.root != null
                    ? (col.transform.root.name ?? string.Empty)
                    : string.Empty;

                if (colName.IndexOf("iron_grate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rootName.IndexOf("iron_grate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    colName.IndexOf("trapdoor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rootName.IndexOf("trapdoor", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                ZNetView? nview = col.GetComponentInParent<ZNetView>();
                if (nview != null && nview.IsValid())
                {
                    ZDO? zdo = nview.GetZDO();
                    if (zdo != null)
                    {
                        string trapTag = zdo.GetString(TttZdoKeys.ArenaTrapTag, string.Empty);
                        if (!string.IsNullOrEmpty(trapTag) &&
                            trapTag.StartsWith("trapdoor", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                    }
                }

                return true;
            }

            return false;
        }

        public bool TryApplyBanquetMeadDrink(
            ulong drinkerSteamId,
            bool isPoisoned,
            ulong brewerSteamId,
            out string feedback)
        {
            feedback = string.Empty;
            if (CurrentPhase != RoundPhase.Active)
            {
                feedback = "Banquet mead can only be drunk during an active round.";
                return false;
            }

            if (!_sessions.TryGetValue(drinkerSteamId, out PlayerSessionState? drinker) || !drinker.IsAlive)
            {
                feedback = "Only living Vikings can drink from the banquet tankard.";
                return false;
            }

            if (drinker.HasDrunkBanquetMead)
            {
                feedback = "You have already drunk banquet mead this round.";
                return false;
            }

            if (isPoisoned && drinker.Role == TttRole.Traitor)
            {
                feedback = "That tankard reeks of Loki's venom!";
                return false;
            }

            float healHp = Math.Max(0f, TttBalanceConfig.Current.MeadHealHp);
            drinker.HasDrunkBanquetMead = true;
            drinker.ShadowHp = Math.Min(TttConstants.NormalizedMaxHp, drinker.ShadowHp + healHp);

            if (isPoisoned)
            {
                float now = GetWorldTime();
                float delaySec = Math.Max(0f, TttBalanceConfig.Current.MeadDelaySec);
                float durationSec = Math.Max(1.0f, TttBalanceConfig.Current.MeadPoisonDurationSec);
                ulong resolvedBrewerId = brewerSteamId != 0UL ? brewerSteamId : drinkerSteamId;
                drinker.PoisonedByMeadBrewerSteamId = resolvedBrewerId;
                drinker.PoisonedByMeadBrewerName = _sessions.TryGetValue(resolvedBrewerId, out PlayerSessionState? brewer)
                    ? brewer.PlayerName
                    : string.Empty;
                drinker.MeadPoisonActivateWorldTime = now + delaySec;
                drinker.MeadPoisonEndWorldTime = now + delaySec + durationSec;
                drinker.NextMeadPoisonTickWorldTime = now + delaySec;
            }

            feedback = $"+{(int)Math.Round(healHp)} HP! Refreshing Viking mead.";
            return true;
        }

        public bool CurePlayerMeadPoison(ulong steamId)
        {
            if (!_sessions.TryGetValue(steamId, out PlayerSessionState? session))
            {
                return false;
            }

            bool wasPoisoned = session.PoisonedByMeadBrewerSteamId != 0UL || session.MeadPoisonEndWorldTime > 0f;
            if (!wasPoisoned)
            {
                return false;
            }

            session.PoisonedByMeadBrewerSteamId = 0UL;
            session.PoisonedByMeadBrewerName = string.Empty;
            session.MeadPoisonActivateWorldTime = 0f;
            session.MeadPoisonEndWorldTime = 0f;
            session.NextMeadPoisonTickWorldTime = 0f;
            _meadPoisonWarningSent.Remove(steamId);

            if (CanSendNetwork && !session.IsBot && session.PeerId != 0L)
            {
                SendReceiveChatSafe(
                    session.PeerId,
                    ChatChannel.System,
                    "Healing Station",
                    0,
                    "Runic Healing Station purged Loki's venom!");
            }

            return true;
        }

        public bool TryStartRavenScout(ulong steamId, out string error)
        {
            error = string.Empty;
            if (CurrentPhase != RoundPhase.Active)
            {
                error = "Odin's Raven Horn can only be used during an active round.";
                return false;
            }

            if (!_sessions.TryGetValue(steamId, out PlayerSessionState? session) || !session.IsAlive)
            {
                error = "Only living players can summon Odin's Raven.";
                return false;
            }

            if (session.Role != TttRole.Detective && session.Role != TttRole.Jackal)
            {
                error = "Only a Detective or Jackal can summon Odin's Raven.";
                return false;
            }

            if (session.RavenHornUsesRemaining <= 0)
            {
                error = "No Odin's Raven Horn charges remaining.";
                return false;
            }

            float now = GetWorldTime();
            if (session.RavenScoutActiveUntilWorldTime > now)
            {
                error = "Odin's Raven is already scouting.";
                return false;
            }

            if (now < session.RavenHornCooldownUntilWorldTime)
            {
                int rem = (int)Math.Ceiling(session.RavenHornCooldownUntilWorldTime - now);
                error = $"Odin's Raven Horn on cooldown ({rem}s remaining).";
                return false;
            }

            float flightSec = Math.Max(1.0f, TttBalanceConfig.Current.RavenFlightSec);
            float cooldownSec = Math.Max(1.0f, TttBalanceConfig.Current.RavenCooldownSec);
            session.RavenHornUsesRemaining--;
            session.RavenScoutActiveUntilWorldTime = now + flightSec;
            session.RavenHornCooldownUntilWorldTime = now + cooldownSec;

            if (CanSendNetwork && !session.IsBot && session.PeerId != 0L)
            {
                SendRavenScoutSyncSafe(
                    session.PeerId,
                    active: true,
                    session.LastX,
                    session.LastY,
                    session.LastZ,
                    flightSec);
            }

            return true;
        }

        public void CancelRavenScoutIfActive(ulong steamId)
        {
            if (!_sessions.TryGetValue(steamId, out PlayerSessionState? session))
            {
                return;
            }

            float now = GetWorldTime();
            if (session.RavenScoutActiveUntilWorldTime > now)
            {
                session.RavenScoutActiveUntilWorldTime = 0f;
                if (CanSendNetwork && !session.IsBot && session.PeerId != 0L)
                {
                    SendRavenScoutSyncSafe(session.PeerId, active: false, 0f, 0f, 0f, 0f);
                }
            }
        }

        private void CancelAllActiveRavenScouts()
        {
            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (s.RavenScoutActiveUntilWorldTime > 0f)
                {
                    s.RavenScoutActiveUntilWorldTime = 0f;
                    if (CanSendNetwork && !s.IsBot && s.PeerId != 0L)
                    {
                        SendRavenScoutSyncSafe(s.PeerId, active: false, 0f, 0f, 0f, 0f);
                    }
                }
            }
        }

        private void TickRavenScoutExpirations(float now)
        {
            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (s.RavenScoutActiveUntilWorldTime > 0f && now >= s.RavenScoutActiveUntilWorldTime)
                {
                    s.RavenScoutActiveUntilWorldTime = 0f;
                }
            }
        }

        private void TickBanquetMeadPoison(float now)
        {
            if (CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            _meadPoisonScratch.Clear();
            foreach (PlayerSessionState s in _sessions.Values)
            {
                if (s.IsAlive &&
                    s.PoisonedByMeadBrewerSteamId != 0UL &&
                    s.MeadPoisonActivateWorldTime > 0f &&
                    now >= s.MeadPoisonActivateWorldTime)
                {
                    _meadPoisonScratch.Add(s.SteamId);
                }
            }

            for (int i = 0; i < _meadPoisonScratch.Count; i++)
            {
                if (CurrentPhase != RoundPhase.Active)
                {
                    return;
                }

                ulong victimSid = _meadPoisonScratch[i];
                if (!_sessions.TryGetValue(victimSid, out PlayerSessionState? victim) ||
                    !victim.IsAlive ||
                    victim.PoisonedByMeadBrewerSteamId == 0UL)
                {
                    continue;
                }

                if (victim.NextMeadPoisonTickWorldTime <= 0f)
                {
                    victim.NextMeadPoisonTickWorldTime = victim.MeadPoisonActivateWorldTime;
                }

                float tickLimit = Math.Min(now + 0.0001f, victim.MeadPoisonEndWorldTime - 0.001f);
                int guard = 0;
                while (victim.IsAlive &&
                       CurrentPhase == RoundPhase.Active &&
                       victim.PoisonedByMeadBrewerSteamId != 0UL &&
                       victim.NextMeadPoisonTickWorldTime <= tickLimit &&
                       guard++ < 16)
                {
                    victim.NextMeadPoisonTickWorldTime += MeadPoisonTickIntervalSeconds;

                    if (_meadPoisonWarningSent.Add(victimSid) && CanSendNetwork && !victim.IsBot && victim.PeerId != 0L)
                    {
                        SendReceiveChatSafe(
                            victim.PeerId,
                            ChatChannel.System,
                            "Poison",
                            0,
                            "<color=#B466FF>Loki's venom burns in your veins! Seek a Runic Healing Station!</color>");
                    }

                    ulong brewerSid = victim.PoisonedByMeadBrewerSteamId;
                    float poisonDps = Math.Max(0.5f, TttBalanceConfig.Current.MeadPoisonDps);
                    ApplyServerHazardDamage(
                        victimSid,
                        poisonDps,
                        brewerSid,
                        "Venom-Laced Mead",
                        ignoreArmor: true);
                }

                if (now >= victim.MeadPoisonEndWorldTime)
                {
                    victim.PoisonedByMeadBrewerSteamId = 0UL;
                    victim.PoisonedByMeadBrewerName = string.Empty;
                    victim.MeadPoisonActivateWorldTime = 0f;
                    victim.MeadPoisonEndWorldTime = 0f;
                    victim.NextMeadPoisonTickWorldTime = 0f;
                    _meadPoisonWarningSent.Remove(victimSid);
                }
            }
        }

        private void TickAshlandsCinderStorm(float clampedDt, float now)
        {
            if (CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            if ((ActiveMutators & RoundMutator.AshlandsCinderStorm) == 0)
            {
                if (ActiveCinderStormRemainingSeconds > 0f)
                {
                    ActiveCinderStormRemainingSeconds = 0f;
                    _nextCinderStormWorldTime = 0f;
                    _nextCinderStormTickWorldTime = 0f;
                    BroadcastSabotageSyncInternal(BuildCurrentSabotageSyncPacket());
                }
                return;
            }

            float stormInterval = Math.Max(2.0f, TttBalanceConfig.Current.CinderStormInterval);
            float stormDuration = Math.Max(1.0f, TttBalanceConfig.Current.CinderStormDuration);
            float stormDps = Math.Max(0.5f, TttBalanceConfig.Current.CinderStormDps);

            if (ActiveCinderStormRemainingSeconds > 0f)
            {
                ActiveCinderStormRemainingSeconds = Math.Max(0f, ActiveCinderStormRemainingSeconds - clampedDt);

                int guard = 0;
                while (_nextCinderStormTickWorldTime > 0f && now + 0.0001f >= _nextCinderStormTickWorldTime && guard++ < 16)
                {
                    _nextCinderStormTickWorldTime += CinderStormTickIntervalSeconds;
                    _hazardVictimScratch.Clear();

                    foreach (PlayerSessionState s in _sessions.Values)
                    {
                        if (!s.IsAlive || TttBotManager.IsDraugrThrallSteamId(s.SteamId))
                        {
                            continue;
                        }

                        if (s.ShadowHp > CinderStormNonLethalFloorHp &&
                            !IsPositionUnderActiveArenaRoof(s.LastX, s.LastY, s.LastZ))
                        {
                            _hazardVictimScratch.Add(s.SteamId);
                        }
                    }

                    for (int i = 0; i < _hazardVictimScratch.Count; i++)
                    {
                        if (CurrentPhase != RoundPhase.Active)
                        {
                            return;
                        }

                        if (_sessions.TryGetValue(_hazardVictimScratch[i], out PlayerSessionState? victim) &&
                            victim.IsAlive &&
                            victim.ShadowHp > CinderStormNonLethalFloorHp)
                        {
                            float singe = Math.Min(stormDps, victim.ShadowHp - CinderStormNonLethalFloorHp);
                            if (singe > 0.001f)
                            {
                                ApplyServerHazardDamage(
                                    victim.SteamId,
                                    singe,
                                    killerSteamId: 0UL,
                                    "Ashlands Cinder Storm",
                                    ignoreArmor: true);
                            }
                        }
                    }
                }

                if (ActiveCinderStormRemainingSeconds <= 0f)
                {
                    ActiveCinderStormRemainingSeconds = 0f;
                    _nextCinderStormWorldTime = now + stormInterval;
                    _nextCinderStormTickWorldTime = 0f;
                    BroadcastSabotageSyncInternal(BuildCurrentSabotageSyncPacket());
                }

                return;
            }

            if (_nextCinderStormWorldTime <= 0f)
            {
                _nextCinderStormWorldTime = now + stormInterval;
            }

            if (now >= _nextCinderStormWorldTime)
            {
                ActiveCinderStormRemainingSeconds = stormDuration;
                _nextCinderStormTickWorldTime = now + CinderStormTickIntervalSeconds;
                BroadcastSabotageSyncInternal(BuildCurrentSabotageSyncPacket("Ashlands Cinder Storm"));

                const string stormAlert = "ASHLANDS CINDER STORM! Seek shelter beneath a roof!";
                if (CanSendNetwork)
                {
                    foreach (PlayerSessionState s in _sessions.Values)
                    {
                        if (!s.IsBot && s.PeerId != 0L)
                        {
                            SendReceiveChatSafe(s.PeerId, ChatChannel.System, "Chaos", 0, stormAlert);
                        }
                    }
                }

                string ts = FormatRoundElapsedTimestamp(now);
                _killTimeline.Add($"{ts} {stormAlert}");
            }
        }

        private void TickDraugrValkyriePact(float now)
        {
            if (CurrentPhase != RoundPhase.Active ||
                (ActiveMutators & RoundMutator.DraugrValkyriePact) == 0 ||
                _corpses.Count == 0)
            {
                return;
            }

            int maxThralls = Math.Max(0, TttBalanceConfig.Current.DraugrMaxThralls);
            if (maxThralls <= 0 || ActiveBotManager.ActiveDraugrThrallCount >= maxThralls)
            {
                return;
            }

            float riseDelay = Math.Max(1.0f, TttBalanceConfig.Current.DraugrRiseDelaySec);
            _corpseRiseScratch.Clear();
            foreach (CorpseMetadata c in _corpses.Values)
            {
                if (!c.IsPubliclyConfirmed && (now - c.DeathWorldTime) >= riseDelay)
                {
                    _corpseRiseScratch.Add(c.CorpseUid);
                }
            }

            for (int i = 0; i < _corpseRiseScratch.Count; i++)
            {
                if (ActiveBotManager.ActiveDraugrThrallCount >= maxThralls)
                {
                    break;
                }

                int uid = _corpseRiseScratch[i];
                if (!_corpses.TryGetValue(uid, out CorpseMetadata? meta) || meta.IsPubliclyConfirmed)
                {
                    continue;
                }

                if (!ActiveBotManager.SpawnDraugrThrallFromCorpse(uid, meta.PosX, meta.PosY, meta.PosZ, this))
                {
                    break;
                }

                _corpses.Remove(uid);
                bool hadTrap = _trappedCorpses.Remove(uid);
                _dnaTracker.RemoveSamplesForCorpse(uid, ownerFsm: this);
                ClearPhantomHauntForVictim(meta.VictimSteamId, "Draugr Valkyrie Pact");
                OnServerCorpseRemoved?.Invoke(uid);
                if (CanSendNetwork)
                {
                    SendCorpseBurnedAllSafe(uid);
                }

                if (hadTrap)
                {
                    SendTraitorHazardHintsToTraitors();
                }

                const string riseAlert = "DRAUGR VALKYRIE PACT! An unconfirmed corpse has risen as a hostile Draugr Thrall!";
                if (CanSendNetwork)
                {
                    foreach (PlayerSessionState s in _sessions.Values)
                    {
                        if (!s.IsBot && s.PeerId != 0L)
                        {
                            SendReceiveChatSafe(s.PeerId, ChatChannel.System, "Chaos", 0, riseAlert);
                        }
                    }
                }

                string ts = FormatRoundElapsedTimestamp(now);
                _killTimeline.Add($"{ts} {riseAlert}");
            }
        }
    }
}
