using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Managers;
using Jotunn.Utils;
using Steamworks;
using UnityEngine;
using ValheimTTT.Arena;
using ValheimTTT.Audio;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Death;
using ValheimTTT.Network;
using ValheimTTT.Server;
using ValheimTTT.Spectator;
using ValheimTTT.UI;
using ValheimTTT.Voice;

namespace ValheimTTT
{
    [BepInPlugin(TttConstants.PluginGuid, TttConstants.PluginName, TttConstants.PluginVersion)]
    [BepInDependency(Jotunn.Main.ModGuid, "2.30.3")]
    [NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Patch)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public static Plugin Instance { get; private set; } = null!;

        private const float VoiceServerSyncIntervalSeconds = 0.08f;
        private const float RiggedDropTickIntervalSeconds = 0.20f;
        private const float VoiceReachabilityPollIntervalSeconds = 0.50f;
        private const float ClientChatRateLimitSeconds = 0.25f;

        private static readonly Dictionary<ulong, float> _lastClientChatTimeBySteamId = new Dictionary<ulong, float>();

        private readonly Dictionary<uint, ulong> _speakerToSteamId = new Dictionary<uint, ulong>();
        private readonly Dictionary<uint, Player> _speakerPlayerCache = new Dictionary<uint, Player>();

        private Harmony? _harmony;
        private UdpVoiceServer? _voiceServer;
        private UdpVoiceClient? _voiceClient;
        private MicCaptureService? _micCapture;
        private bool _prefabsRegistered;
        private bool _serverEventsWired;
        private bool _clientEventsWired;
        private int _lastSyncedPhase = -1;
        private float _voiceSyncAccum;
        private float _riggedDropTickAccum;
        private float _voiceStatusSyncAccum;
        private bool _isMicCurrentlyTransmitting;
        private int _lastClientLoadoutResetRoundId = -1;

        private void Awake()
        {
            Instance = this;
            TttConfig.Bind(Config);
            TttBalanceConfig.Initialize();
            TttBalanceConfig.OnBalanceChanged += HandleServerBalanceChanged;
            Config.SettingChanged += HandleConfigSettingChanged;
            TttSessionGate.OnSessionActivationChanged += HandleSessionActivationChanged;

            _harmony = Harmony.CreateAndPatchAll(Assembly.GetExecutingAssembly(), TttConstants.PluginGuid);

            PrefabManager.OnVanillaPrefabsAvailable += OnVanillaPrefabsAvailable;

            WireServerSubsystems();
            TttAdminCommands.Register();
            ArenaEditorController.EnsureInitialized();

            PartyHubBridge.Register(
                "Trouble in Valheim (TTT)",
                TttConstants.PluginVersion,
                TttConfig.Instance != null ? TttConfig.Instance.HostMenuKey.Value.ToString() : "F6",
                new[] { "ClassicTtt", "JackalHunt", "Murder", "Infection", "Hunter", "Duel" },
                () => BlueprintArenaLoader.ListAvailableArenas().ToArray(),
                spec => RoundStateMachine.Instance.StartLegFromPartyHub(spec),
                reason => RoundStateMachine.Instance.StopLegFromPartyHub(reason),
                () => TttSessionGate.IsActiveSession);

            if (!GUIManager.IsHeadless())
            {
                WireClientSubsystems();
            }

            Logger.LogInfo($"{TttConstants.PluginName} {TttConstants.PluginVersion} initialized (headless={GUIManager.IsHeadless()}).");
        }

        private void OnDestroy()
        {
            PartyHubBridge.Unregister();
            Config.SettingChanged -= HandleConfigSettingChanged;
            TttBalanceConfig.OnBalanceChanged -= HandleServerBalanceChanged;
            TttBalanceConfig.DisposeWatcher();
            TttSessionGate.OnSessionActivationChanged -= HandleSessionActivationChanged;
            PrefabManager.OnVanillaPrefabsAvailable -= OnVanillaPrefabsAvailable;
            UnwireServerSubsystems();
            UnwireClientSubsystems();
            ShutdownVoiceServices(destroyMic: true);
            if (!GUIManager.IsHeadless())
            {
                TttMusicController.Reset();
                TttTacticalRadar.Dispose();
                TttValheimTwistsRuntime.ClearClientVisuals();
                SkyArenaManager.Instance.ResetSessionState();
                TttCustomModelBuilder.Dispose();
                TttHudOverlay.Dispose();
                TttIconAtlas.Dispose();
            }
            TttEffectiveConfig.Reset();
            VitalsNormalizationPatches.ResetLocalEffects();
            TttSessionGate.ResetOnShutdownComplete();
            _harmony?.UnpatchSelf();
        }

        private void HandleConfigSettingChanged(object sender, SettingChangedEventArgs e)
        {
            RoundStateMachine.Instance.MarkConfigDirty();
            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
                TttEffectiveConfig.RefreshFromLocalConfig();
            }
        }

        private static void HandleServerBalanceChanged(TttBalanceData _)
        {
            if (ZNet.instance != null && ZNet.instance.IsServer() && TttSessionGate.IsActiveSession)
            {
                UnicastRpcBus.BroadcastBalanceSync(TttBalanceConfig.ToCompressedBytes());
            }
        }

        private static void HandleClientBalanceSyncReceived(byte[] compressed)
        {
            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
                return;
            }

            TttBalanceConfig.ApplyCompressedBytes(compressed);
        }

        private void HandleSessionActivationChanged(bool active)
        {
            if (!active)
            {
                ShutdownVoiceServices(destroyMic: false);
                TttBotManager.Instance.ClearClientBotProxies();
                CorpseInspectModal.Hide();
                BuyMenuModal.Close();
                ScoreboardModal.Reset();
                TttQuickCalloutWheel.Reset();
                ShopTransactionService.CloseDefuseModalSafe();
                ShopTransactionService.ResetClientSabotageEffects();
                TttHudOverlay.ResetSabotageAndSpiritUi();
                SpectatorDronePatches.ExitRavenScoutMode();
                if (!GUIManager.IsHeadless())
                {
                    TttMusicController.Reset();
                    TttTacticalRadar.RestoreOriginalMap();
                    TttValheimTwistsRuntime.ClearClientVisuals();
                }
                if (!GUIManager.IsHeadless() && Player.m_localPlayer != null)
                {
                    HoldingRoomManager.RestoreAndSaveLocalPlayer(Player.m_localPlayer);
                }

                return;
            }

            if (!GUIManager.IsHeadless())
            {
                EnsureMicCaptureCreated();
            }

            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
                TttEffectiveConfig.RefreshFromLocalConfig();
                EnsureServerStarted();
                SkyArenaManager.Instance.EnsureArenaLoadedForWait(RoundStateMachine.Instance.Settings.ActiveArenaName);
                RoundStateMachine.Instance.BroadcastConfigSync();
            }
        }

        private void OnVanillaPrefabsAvailable()
        {
            if (_prefabsRegistered)
            {
                return;
            }

            _prefabsRegistered = true;
            VikingArsenalFactory.RegisterAllWeaponsAndItems();
            TttCorpsePrefab.Register();
        }

        private void WireServerSubsystems()
        {
            if (_serverEventsWired)
            {
                return;
            }

            _serverEventsWired = true;

            RoundStateMachine fsm = RoundStateMachine.Instance;
            fsm.OnPrepStarted += HandleServerPrepStarted;
            fsm.OnActiveStarted += HandleServerActiveStarted;
            fsm.OnPostStarted += HandleServerPostStarted;
            fsm.OnServerCorpseSpawnRequested += HandleServerCorpseSpawnRequested;
            fsm.OnPlayerJoinedDuringPrep += HandleServerPlayerJoinedDuringPrep;
            fsm.OnServerCorpseMoved += TttCorpsePrefab.MoveCorpseZdo;
            fsm.OnServerCorpseRemoved += TttCorpsePrefab.DestroyCorpseZdo;
            fsm.OnPlayerDisconnected += HandleServerPlayerDisconnected;
            fsm.OnPlayerSilentKilled += HandleServerPlayerSilentKilled;
            fsm.OnWaitResetRequested += HandleServerWaitResetRequested;
            fsm.OnMurderCrossbowDropRequested += HandleServerMurderCrossbowDropRequested;
            fsm.OnServerMidRoundRespawn += HandleServerMidRoundRespawn;
            fsm.OnServerGrantWeaponRequested += HandleServerGrantWeaponRequested;
            fsm.OnConfigSynced += HandleServerConfigSynced;
            fsm.OnServerWaitLobbyEnsureArena += HandleServerWaitLobbyEnsureArena;
            fsm.OnLateJoinerSyncDeployedGadgetsRequested += ShopTransactionService.SyncActiveDeployedObjectsToPeer;

            TttBotManager.Instance.Register();
            TttBotManager.Instance.MurderShardPositionsProvider = GetActiveMurderShardPositions;
            TttBotManager.Instance.OnBotCrossedShardPosition += HandleBotCrossedShardPosition;

            UnicastRpcBus.OnServerShopPurchase += HandleServerShopPurchase;
            UnicastRpcBus.OnServerClientChat += HandleServerClientChat;

            ShopTransactionService.WireEvents();
        }

        private void UnwireServerSubsystems()
        {
            if (!_serverEventsWired)
            {
                return;
            }

            _serverEventsWired = false;

            RoundStateMachine fsm = RoundStateMachine.Instance;
            fsm.OnPrepStarted -= HandleServerPrepStarted;
            fsm.OnActiveStarted -= HandleServerActiveStarted;
            fsm.OnPostStarted -= HandleServerPostStarted;
            fsm.OnServerCorpseSpawnRequested -= HandleServerCorpseSpawnRequested;
            fsm.OnPlayerJoinedDuringPrep -= HandleServerPlayerJoinedDuringPrep;
            fsm.OnServerCorpseMoved -= TttCorpsePrefab.MoveCorpseZdo;
            fsm.OnServerCorpseRemoved -= TttCorpsePrefab.DestroyCorpseZdo;
            fsm.OnPlayerDisconnected -= HandleServerPlayerDisconnected;
            fsm.OnPlayerSilentKilled -= HandleServerPlayerSilentKilled;
            fsm.OnWaitResetRequested -= HandleServerWaitResetRequested;
            fsm.OnMurderCrossbowDropRequested -= HandleServerMurderCrossbowDropRequested;
            fsm.OnServerMidRoundRespawn -= HandleServerMidRoundRespawn;
            fsm.OnServerGrantWeaponRequested -= HandleServerGrantWeaponRequested;
            fsm.OnConfigSynced -= HandleServerConfigSynced;
            fsm.OnServerWaitLobbyEnsureArena -= HandleServerWaitLobbyEnsureArena;
            fsm.OnLateJoinerSyncDeployedGadgetsRequested -= ShopTransactionService.SyncActiveDeployedObjectsToPeer;

            TttBotManager.Instance.MurderShardPositionsProvider = null;
            TttBotManager.Instance.OnBotCrossedShardPosition -= HandleBotCrossedShardPosition;

            UnicastRpcBus.OnServerShopPurchase -= HandleServerShopPurchase;
            UnicastRpcBus.OnServerClientChat -= HandleServerClientChat;
        }

        private void WireClientSubsystems()
        {
            if (_clientEventsWired)
            {
                return;
            }

            _clientEventsWired = true;

            TttHudOverlay.EnsureCreated();
            BuyMenuModal.EnsureCreated();
            ScoreboardModal.EnsureCreated();
            TttHostMenuModal.EnsureCreated();
            TttQuickCalloutWheel.EnsureCreated();
            FgdEntityRuntime.EnsureInitialized();
            SkyArenaManager.Instance.EnsureSubscribed();

            TttHudOverlay.WireEvents();
            BuyMenuModal.WireEvents();
            ScoreboardModal.WireEvents();
            TttQuickCalloutWheel.WireEvents();
            ShopTransactionService.WireEvents();
            TttCorpseComponent.WireClientEvents();
            TttCorpsePrefab.WireClientEvents();
            SpectatorDronePatches.WireEvents();
            TttBotManager.Instance.Register();

            _voiceClient = new UdpVoiceClient
            {
                SpeakerPositionResolver = ResolveSpeakerWorldPosition
            };

            // Do NOT start OS microphone capture in Awake/WireClientSubsystems;
            // EnsureMicCaptureCreated() is strictly gated on TttSessionGate.IsActiveSession.

            TttAdminCommands.OnLocalOpenMenuRequested += HandleLocalOpenMenuRequested;
            UnicastRpcBus.OnRoleAssigned += HandleClientRoleAssigned;
            UnicastRpcBus.OnStripWeaponReceived += HandleClientStripWeaponReceived;
            UnicastRpcBus.OnRoundStateReceived += HandleClientRoundStateReceived;
            UnicastRpcBus.OnEnterSpectatorReceived += HandleClientEnterSpectator;
            UnicastRpcBus.OnTeleportToSpawnReceived += HandleClientTeleportToSpawn;
            UnicastRpcBus.OnSpectatorTargetsReceived += SpectatorDronePatches.UpdateTargets;
            UnicastRpcBus.OnOpenCorpseUiReceived += CorpseInspectModal.Show;
            UnicastRpcBus.OnVoiceAuthWithHostReceived += HandleClientVoiceAuthReceived;
            UnicastRpcBus.OnVoiceDirectoryReceived += HandleClientVoiceDirectoryReceived;
            UnicastRpcBus.OnChatReceived += ChatIsolationPatches.DisplayIncomingChat;
            UnicastRpcBus.OnPhantomReviveReceived += HandleClientPhantomRevive;
            UnicastRpcBus.OnArenaEditorSyncReceived += HandleClientArenaEditorSync;
            UnicastRpcBus.OnConfigSyncReceived += HandleClientConfigSyncReceived;
            UnicastRpcBus.OnBalanceSyncReceived += HandleClientBalanceSyncReceived;
            UnicastRpcBus.OnMidRoundRespawnReceived += HandleClientMidRoundRespawnReceived;
            UnicastRpcBus.OnModeAuraSyncReceived -= ReticleHealthBracketPatches.UpdateModeAuras;
            UnicastRpcBus.OnModeAuraSyncReceived += ReticleHealthBracketPatches.UpdateModeAuras;
            UnicastRpcBus.OnShardProgressReceived -= TttHudOverlay.UpdateShardProgress;
            UnicastRpcBus.OnShardProgressReceived += TttHudOverlay.UpdateShardProgress;
            UnicastRpcBus.OnShardProgressReceived += HandleClientShardProgressPenalty;
        }

        private void UnwireClientSubsystems()
        {
            if (!_clientEventsWired)
            {
                return;
            }

            _clientEventsWired = false;

            TttAdminCommands.OnLocalOpenMenuRequested -= HandleLocalOpenMenuRequested;
            UnicastRpcBus.OnRoleAssigned -= HandleClientRoleAssigned;
            UnicastRpcBus.OnStripWeaponReceived -= HandleClientStripWeaponReceived;
            UnicastRpcBus.OnRoundStateReceived -= HandleClientRoundStateReceived;
            UnicastRpcBus.OnEnterSpectatorReceived -= HandleClientEnterSpectator;
            UnicastRpcBus.OnTeleportToSpawnReceived -= HandleClientTeleportToSpawn;
            UnicastRpcBus.OnSpectatorTargetsReceived -= SpectatorDronePatches.UpdateTargets;
            UnicastRpcBus.OnOpenCorpseUiReceived -= CorpseInspectModal.Show;
            UnicastRpcBus.OnVoiceAuthWithHostReceived -= HandleClientVoiceAuthReceived;
            UnicastRpcBus.OnVoiceDirectoryReceived -= HandleClientVoiceDirectoryReceived;
            UnicastRpcBus.OnChatReceived -= ChatIsolationPatches.DisplayIncomingChat;
            UnicastRpcBus.OnPhantomReviveReceived -= HandleClientPhantomRevive;
            UnicastRpcBus.OnArenaEditorSyncReceived -= HandleClientArenaEditorSync;
            UnicastRpcBus.OnConfigSyncReceived -= HandleClientConfigSyncReceived;
            UnicastRpcBus.OnBalanceSyncReceived -= HandleClientBalanceSyncReceived;
            UnicastRpcBus.OnMidRoundRespawnReceived -= HandleClientMidRoundRespawnReceived;
            UnicastRpcBus.OnModeAuraSyncReceived -= ReticleHealthBracketPatches.UpdateModeAuras;
            UnicastRpcBus.OnShardProgressReceived -= TttHudOverlay.UpdateShardProgress;
            UnicastRpcBus.OnShardProgressReceived -= HandleClientShardProgressPenalty;
        }

        private void EnsureMicCaptureCreated()
        {
            if (_micCapture == null)
            {
                var micGo = new GameObject("ValheimTTT_MicCapture");
                DontDestroyOnLoad(micGo);
                _micCapture = micGo.AddComponent<MicCaptureService>();
                _micCapture.OnEncodedFrame += HandleMicEncodedFrame;
            }

            _micCapture.enabled = true;
        }

        private void HandleMicEncodedFrame(VoiceChannel channel, byte[] opus, int len, bool eot)
        {
            _isMicCurrentlyTransmitting = !eot;
            _voiceClient?.SendVoicePacket(channel, opus, len, eot);
            UpdateVoiceHudLabel(channel, eot);
        }

        private void UpdateVoiceHudLabel(VoiceChannel channel, bool eot)
        {
            bool hasMic = _micCapture == null || _micCapture.HasMicrophoneDevice;
            if (!hasMic)
            {
                TttHudOverlay.UpdateVoiceStatus("NO MIC");
                return;
            }

            if (_voiceClient == null ||
                !_voiceClient.IsConfigured ||
                (_voiceClient.HasAttemptedHello && !_voiceClient.IsServerReachable))
            {
                TttHudOverlay.UpdateVoiceStatus(_voiceClient != null
                    ? _voiceClient.GetConnectionStatusLabel(hasMic)
                    : "UDP UNREACHABLE");
                return;
            }

            if (eot)
            {
                TttHudOverlay.UpdateVoiceStatus(_voiceClient.GetConnectionStatusLabel(hasMic));
                return;
            }

            string label = channel switch
            {
                VoiceChannel.TraitorRadio => TttHudOverlay.CurrentRoundState.ActiveMode == TttGameMode.Infection ? "HIVE" : "RADIO",
                VoiceChannel.Spectator => "SPEC",
                _ => "PROX"
            };
            TttHudOverlay.UpdateVoiceStatus(label);
        }

        private void TickClientVoiceReachabilityHud(float dt)
        {
            if (_isMicCurrentlyTransmitting || _voiceClient == null)
            {
                return;
            }

            _voiceStatusSyncAccum += dt;
            if (_voiceStatusSyncAccum < VoiceReachabilityPollIntervalSeconds)
            {
                return;
            }

            _voiceStatusSyncAccum = 0f;
            bool hasMic = _micCapture == null || _micCapture.HasMicrophoneDevice;
            TttHudOverlay.UpdateVoiceStatus(_voiceClient.GetConnectionStatusLabel(hasMic));
        }

        private static void HandleServerWaitLobbyEnsureArena()
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            SkyArenaManager.Instance.EnsureArenaLoadedForWait(RoundStateMachine.Instance.Settings.ActiveArenaName);
        }

        private static void HandleLocalOpenMenuRequested()
        {
            if (!GUIManager.IsHeadless())
            {
                TttHostMenuModal.Toggle();
            }
        }

        private static void HandleClientStripWeaponReceived(string prefabName)
        {
            if (Player.m_localPlayer != null && !string.IsNullOrWhiteSpace(prefabName))
            {
                StripLocalPlayerWeaponPrefab(Player.m_localPlayer, prefabName);
            }
        }

        private void HandleServerPrepStarted(int roundId)
        {
            VikingArsenalFactory.ClearAllSmokeClouds();
            TttCorpsePrefab.ClearCorpseCache();
            ShopTransactionService.ResetRoundState();
            FgdEntityRuntime.EnsureInitialized().OnServerPrepStarted(roundId);
            TeleportAllPlayersToArenaSpawns(resetLoadout: true);
            SyncVoiceServerPlayers(force: true);
        }

        private void HandleServerActiveStarted(int roundId)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            SyncVoiceServerPlayers(force: true);
        }

        private void HandleServerPostStarted(RoundSummaryData summary)
        {
            SyncVoiceServerPlayers(force: true);
        }

        private void HandleServerPlayerDisconnected(ulong steamId)
        {
            _voiceServer?.RemoveClient(steamId);
        }

        private void HandleServerPlayerSilentKilled(ulong victimSteamId)
        {
            SyncVoiceServerPlayers(force: true);
        }

        private void HandleServerWaitResetRequested()
        {
            VikingArsenalFactory.ClearAllSmokeClouds();
            TttCorpsePrefab.ClearCorpseCache();
            ShopTransactionService.ResetRoundState();
            if (!TttSessionGate.IsActiveSession || !RoundStateMachine.Instance.Settings.Enabled)
            {
                return;
            }

            TeleportAllPlayersToArenaSpawns(resetLoadout: false);
            SyncVoiceServerPlayers(force: true);
        }

        private static IReadOnlyList<(float x, float y, float z)> GetActiveMurderShardPositions()
        {
            return FgdEntityRuntime.Instance != null
                ? FgdEntityRuntime.Instance.GetActiveMurderShardPositions()
                : Array.Empty<(float x, float y, float z)>();
        }

        private static void HandleBotCrossedShardPosition(ulong botSteamId, float x, float y, float z)
        {
            FgdEntityRuntime.Instance?.RemoveTrackedMurderShardNear(x, y, z);
        }

        private static void HandleServerMurderCrossbowDropRequested(ulong ownerSteamId, float x, float y, float z)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            FgdEntityRuntime.SpawnRoundDynamicPickup(
                TttWeaponIds.MurderCrossbow,
                new Vector3(x, y + 0.5f, z),
                RoundStateMachine.Instance.CurrentRoundId,
                stackCount: 1);

            if (!ZNet.instance.IsDedicated() &&
                !GUIManager.IsHeadless() &&
                ZRoutedRpc.instance != null &&
                Player.m_localPlayer != null &&
                RoundStateMachine.Instance.TryGetSession(ownerSteamId, out PlayerSessionState owner) &&
                owner.PeerId == ZRoutedRpc.instance.GetServerPeerID())
            {
                StripLocalPlayerWeaponPrefab(Player.m_localPlayer, TttWeaponIds.MurderCrossbow);
            }
        }

        private static void StripLocalPlayerWeaponPrefab(Player local, string prefabName)
        {
            Inventory? inv = local.GetInventory();
            if (inv == null || string.IsNullOrWhiteSpace(prefabName))
            {
                return;
            }

            List<ItemDrop.ItemData> items = inv.GetAllItems();
            for (int i = items.Count - 1; i >= 0; i--)
            {
                ItemDrop.ItemData item = items[i];
                if (item == null)
                {
                    continue;
                }

                string? dropName = item.m_dropPrefab != null ? item.m_dropPrefab.name : null;
                if (string.Equals(dropName, prefabName, StringComparison.OrdinalIgnoreCase))
                {
                    local.UnequipItem(item, triggerEquipEffects: false);
                    inv.RemoveItem(item);
                }
            }
        }

        private static void HandleServerMidRoundRespawn(ulong steamId, MidRoundRespawnPacket pkt)
        {
            if (pkt == null || ZNet.instance == null || !ZNet.instance.IsServer() || ZNet.instance.IsDedicated() || GUIManager.IsHeadless())
            {
                return;
            }

            // When ZRoutedRpc is active, RoundStateMachine already sends TTT_MidRoundRespawn to hostPeerId.
            if (ZRoutedRpc.instance == null &&
                RoundStateMachine.Instance.TryGetSession(steamId, out PlayerSessionState session) &&
                !session.IsBot)
            {
                HandleClientMidRoundRespawnReceived(pkt);
            }
        }

        private static void HandleServerGrantWeaponRequested(ulong steamId, string prefabName)
        {
            if (string.IsNullOrWhiteSpace(prefabName))
            {
                return;
            }

            if (RoundStateMachine.Instance.TryGetSession(steamId, out PlayerSessionState session))
            {
                if (string.Equals(prefabName, TttShopItemIds.AssassinDagger, StringComparison.Ordinal))
                {
                    session.HasAssassinDagger = true;
                }
                else if (string.Equals(prefabName, TttShopItemIds.FrostCrossbow, StringComparison.Ordinal))
                {
                    session.HasFrostCrossbow = true;
                    session.FrostCrossbowShotsRemaining = 2;
                }

                // RoundStateMachine.GrantRoundItem already sends TTT_GrantShopItem over ZRoutedRpc when active.
                if (ZNet.instance != null &&
                    ZNet.instance.IsServer() &&
                    !ZNet.instance.IsDedicated() &&
                    !GUIManager.IsHeadless() &&
                    ZRoutedRpc.instance == null &&
                    !session.IsBot)
                {
                    ShopTransactionService.GrantItemToLocalPlayer(prefabName);
                }
            }
        }

        private static void HandleServerConfigSynced(TttConfigSnapshotPacket snapshot)
        {
            if (snapshot == null || ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            if (!ZNet.instance.IsDedicated() && !GUIManager.IsHeadless() && ZRoutedRpc.instance == null)
            {
                TttEffectiveConfig.ApplyServerSnapshot(snapshot);
                VikingArsenalFactory.RefreshArsenalStatsFromEffectiveConfig();
            }
        }

        private static void HandleServerCorpseSpawnRequested(CorpseMetadata meta, long victimPeerId)
        {
            TttCorpsePrefab.SpawnCorpseForMetadata(meta, victimPeerId, RoundStateMachine.Instance.CurrentRoundId);
        }

        private static void HandleServerShopPurchase(ulong steamId, string itemId)
        {
            if (!RoundStateMachine.Instance.TryGetSession(steamId, out PlayerSessionState session))
            {
                return;
            }

            if (RoundStateMachine.Instance.CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            if (!ShopTransactionService.TryProcessPurchase(session, itemId, out _, out string failReason) &&
                !string.IsNullOrEmpty(failReason) &&
                session.PeerId != 0)
            {
                UnicastRpcBus.SendReceiveChat(session.PeerId, ChatChannel.System, "Shop", 0, failReason);
            }
        }

        internal static ChatChannel ResolveAuthorizedChatChannel(
            RoundPhase phase,
            bool senderIsAlive,
            TttRole senderRole,
            ChatChannel requestedChannel,
            out bool rejectUnauthorizedTraitor)
        {
            return ResolveAuthorizedChatChannel(
                phase,
                senderIsAlive,
                senderRole,
                requestedChannel,
                traitorRadioEnabled: true,
                activeMode: TttGameMode.ClassicTtt,
                out rejectUnauthorizedTraitor);
        }

        internal static ChatChannel ResolveAuthorizedChatChannel(
            RoundPhase phase,
            bool senderIsAlive,
            TttRole senderRole,
            ChatChannel requestedChannel,
            bool traitorRadioEnabled,
            TttGameMode activeMode,
            out bool rejectUnauthorizedTraitor)
        {
            rejectUnauthorizedTraitor = false;
            bool inActiveOrPrep = phase == RoundPhase.Active || phase == RoundPhase.Prep;

            if (inActiveOrPrep && !senderIsAlive)
            {
                return ChatChannel.Spectator;
            }

            if (requestedChannel == ChatChannel.Traitor)
            {
                if (!senderIsAlive || !senderRole.IsAdversaryRadioRole())
                {
                    rejectUnauthorizedTraitor = true;
                    return ChatChannel.System;
                }

                if (activeMode == TttGameMode.ClassicTtt && !traitorRadioEnabled)
                {
                    rejectUnauthorizedTraitor = true;
                    return ChatChannel.System;
                }

                return ChatChannel.Traitor;
            }

            // Never allow clients to spoof ChatChannel.System, living-to-Spectator, or invalid channel bytes.
            return ChatChannel.All;
        }

        private static void HandleServerClientChat(ulong senderSteamId, ChatChannel requestedChannel, string message)
        {
            RoundStateMachine fsm = RoundStateMachine.Instance;
            if (!fsm.TryGetSession(senderSteamId, out PlayerSessionState sender))
            {
                return;
            }

            float now = Time.realtimeSinceStartup;
            if (_lastClientChatTimeBySteamId.TryGetValue(senderSteamId, out float lastChat) &&
                (now - lastChat) < ClientChatRateLimitSeconds)
            {
                return;
            }

            _lastClientChatTimeBySteamId[senderSteamId] = now;

            string clean = TttTextSanitizer.SanitizeRichText(message, 240);
            if (string.IsNullOrEmpty(clean))
            {
                return;
            }

            if (sender.IsAlive)
            {
                fsm.RecordLastWords(senderSteamId, clean);
            }

            bool inActiveOrPrep = fsm.CurrentPhase == RoundPhase.Active || fsm.CurrentPhase == RoundPhase.Prep;
            ChatChannel effectiveChannel = ResolveAuthorizedChatChannel(
                fsm.CurrentPhase,
                sender.IsAlive,
                sender.Role,
                requestedChannel,
                fsm.Settings.TraitorRadioEnabled,
                fsm.ActiveGameMode,
                out bool rejectUnauthorizedTraitor);

            if (rejectUnauthorizedTraitor)
            {
                string reason = (fsm.ActiveGameMode == TttGameMode.ClassicTtt &&
                                 !fsm.Settings.TraitorRadioEnabled &&
                                 sender.IsAlive &&
                                 sender.Role == TttRole.Traitor)
                    ? "Traitor chat is disabled on this server."
                    : "Team chat is restricted to living Traitors or Infected.";
                UnicastRpcBus.SendReceiveChat(sender.PeerId, ChatChannel.System, "TTT", 0, reason);
                return;
            }

            byte senderTag = (byte)(sender.Role == TttRole.Detective &&
                                    fsm.ActiveGameMode == TttGameMode.ClassicTtt &&
                                    fsm.Settings.DetectiveHaloEnabled
                ? TttRole.Detective
                : TttRole.None);

            foreach (PlayerSessionState recipient in fsm.Sessions.Values)
            {
                if (recipient.IsBot)
                {
                    continue;
                }

                bool deliver = effectiveChannel switch
                {
                    ChatChannel.Spectator => !inActiveOrPrep || !recipient.IsAlive,
                    ChatChannel.Traitor => sender.Role == TttRole.Infected
                        ? (recipient.Role == TttRole.Infected || !recipient.IsAlive)
                        : (recipient.Role == TttRole.Traitor || !recipient.IsAlive),
                    _ => true
                };

                if (deliver)
                {
                    UnicastRpcBus.SendReceiveChat(recipient.PeerId, effectiveChannel, sender.PlayerName, senderTag, clean);
                }
            }
        }

        private static void HandleServerPlayerJoinedDuringPrep(PlayerSessionState session)
        {
            if (session == null || ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null)
            {
                return;
            }

            IReadOnlyList<(float x, float y, float z, float yaw)> spawns = SkyArenaManager.Instance.GetPlayerSpawns();
            if (spawns.Count == 0)
            {
                return;
            }

            int idx = (int)(session.SteamId % (ulong)spawns.Count);
            TeleportSinglePlayerToSpawn(session, spawns[idx], resetLoadout: RoundStateMachine.Instance.CurrentPhase == RoundPhase.Prep);
        }

        private static void TeleportAllPlayersToArenaSpawns(bool resetLoadout)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null)
            {
                return;
            }

            IReadOnlyList<(float x, float y, float z, float yaw)> spawns = SkyArenaManager.Instance.GetPlayerSpawns();
            if (spawns.Count == 0)
            {
                return;
            }

            int idx = 0;
            foreach (PlayerSessionState session in RoundStateMachine.Instance.Sessions.Values)
            {
                TeleportSinglePlayerToSpawn(session, spawns[idx % spawns.Count], resetLoadout);
                idx++;
            }
        }

        private static void TeleportSinglePlayerToSpawn(
            PlayerSessionState session,
            (float x, float y, float z, float yaw) spawn,
            bool resetLoadout)
        {
            if (session == null || session.IsBot)
            {
                return;
            }

            Vector3 spawnPos = new Vector3(spawn.x, spawn.y, spawn.z);
            Quaternion spawnRot = Quaternion.Euler(0f, spawn.yaw, 0f);

            if (!ZNet.instance.IsDedicated() && !GUIManager.IsHeadless() && session.PeerId == ZRoutedRpc.instance.GetServerPeerID())
            {
                HoldingRoomManager.ApplyServerSpawnTeleport(spawnPos, spawnRot, resetLoadout);
            }
            else if (session.PeerId != 0)
            {
                UnicastRpcBus.SendTeleportToSpawn(session.PeerId, spawn.x, spawn.y, spawn.z, spawn.yaw);
            }
        }

        private void HandleClientTeleportToSpawn(float x, float y, float z, float yaw)
        {
            bool shouldResetLoadout = SilentDeathPatches.LocalRoundPhase == RoundPhase.Prep &&
                                      _lastClientLoadoutResetRoundId != SilentDeathPatches.LocalRoundId;
            if (shouldResetLoadout)
            {
                _lastClientLoadoutResetRoundId = SilentDeathPatches.LocalRoundId;
            }

            HoldingRoomManager.ApplyServerSpawnTeleport(
                new Vector3(x, y, z),
                Quaternion.Euler(0f, yaw, 0f),
                shouldResetLoadout);
        }

        private void HandleClientRoleAssigned(RoleAssignmentPacket pkt)
        {
            CorpseInspectModal.LocalPlayerRole = pkt.Role;
            ChatIsolationPatches.UpdateLocalRole(pkt);
        }

        private void HandleClientRoundStateReceived(RoundStatePacket pkt)
        {
            SilentDeathPatches.LocalRoundId = pkt.RoundId;
            SilentDeathPatches.LocalRoundPhase = pkt.Phase;
            ChatIsolationPatches.UpdateLocalState(pkt);

            if ((pkt.Phase == RoundPhase.Wait || pkt.Phase == RoundPhase.Prep) && !pkt.LocalIsDead)
            {
                SilentDeathPatches.ResetLocalDeathLatch();
                VikingArsenalFactory.ClearAllSmokeClouds();
                TttCorpseComponent.ResetLocalTacticalState();

                if (SilentDeathPatches.IsLocalPlayerSpectating)
                {
                    SpectatorDronePatches.ExitSpectator();
                }

                Player? local = Player.m_localPlayer;
                if (local != null)
                {
                    local.GetSEMan()?.RemoveAllStatusEffects();
                    if (local.m_visual != null && !local.m_visual.activeSelf)
                    {
                        local.m_visual.SetActive(true);
                    }

                    local.SetHealth(TttConstants.NormalizedMaxHp);
                    local.m_stamina = TttConstants.NormalizedMaxStamina;

                    // If Prep arrived after TeleportToSpawn (or listen-host Prep already ran),
                    // guarantee living survivors also get fresh loadout + Viking Crowbar once per round.
                    if (pkt.Phase == RoundPhase.Prep && _lastClientLoadoutResetRoundId != pkt.RoundId)
                    {
                        _lastClientLoadoutResetRoundId = pkt.RoundId;
                        HoldingRoomManager.ApplyServerSpawnTeleport(local.transform.position, local.transform.rotation, resetLoadout: true);
                    }
                }

                CorpseInspectModal.Hide();
                BuyMenuModal.Close();
                CorpseInspectModal.LocalPlayerRole = TttRole.None;
                ShopTransactionService.ResetLocalClientState();
                ReticleHealthBracketPatches.ClearDisguisedPlayers();
            }
            else if (pkt.Phase == RoundPhase.Post && !pkt.LocalIsDead)
            {
                SilentDeathPatches.ClearLocalDeathPending();
            }
        }

        private static void HandleClientEnterSpectator(
            float deathX,
            float deathY,
            float deathZ,
            float rotY,
            float holdX,
            float holdY,
            float holdZ)
        {
            CorpseInspectModal.Hide();
            BuyMenuModal.Close();
            ShopTransactionService.CloseDefuseModalSafe();
            SpectatorDronePatches.ExitRavenScoutMode();
            SpectatorDronePatches.EnterSpectator(new Vector3(deathX, deathY, deathZ));
            float arenaX = holdX - TttConstants.HoldingRoomOffsetX;
            float arenaZ = holdZ - TttConstants.HoldingRoomOffsetZ;
            HoldingRoomManager.MoveLocalPlayerToHoldingRoom(arenaX, arenaZ);
        }

        private static void HandleClientPhantomRevive(float x, float y, float z, float hp)
        {
            SilentDeathPatches.ResetLocalDeathLatch();
            if (SilentDeathPatches.IsLocalPlayerSpectating)
            {
                SpectatorDronePatches.ExitSpectator();
            }

            HoldingRoomManager.ApplyServerSpawnTeleport(new Vector3(x, y, z), Quaternion.identity, resetLoadout: false);

            Player? local = Player.m_localPlayer;
            if (local != null)
            {
                if (local.m_visual != null && !local.m_visual.activeSelf)
                {
                    local.m_visual.SetActive(true);
                }

                float clampedHp = Mathf.Clamp(hp > 0f ? hp : 50f, 1f, TttConstants.NormalizedMaxHp);
                local.SetHealth(clampedHp);
            }

            TttHudOverlay.NotifyToast("Phantom Revived at 50 HP!");
        }

        private static void HandleClientArenaEditorSync(ArenaEditorStatePacket pkt)
        {
            VitalsNormalizationPatches.LocalArenaEditModeUnlocked = pkt != null && pkt.Active;
        }

        private static void HandleClientConfigSyncReceived(TttConfigSnapshotPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            TttEffectiveConfig.ApplyServerSnapshot(pkt);
            TttSessionGate.ActivateClientSessionFromServerConfig(pkt.ServerEnabled);
            VikingArsenalFactory.RefreshArsenalStatsFromEffectiveConfig();
        }

        private static void HandleClientMidRoundRespawnReceived(MidRoundRespawnPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            SilentDeathPatches.ResetLocalDeathLatch();
            CorpseInspectModal.Hide();
            BuyMenuModal.Close();
            HoldingRoomManager.ApplyMidRoundModeRespawn(pkt);
        }

        private static void HandleClientShardProgressPenalty(ShardProgressPacket pkt)
        {
            if (pkt != null && pkt.BlindRemainingSeconds > 0f && Player.m_localPlayer != null)
            {
                StripLocalPlayerWeaponPrefab(Player.m_localPlayer, TttWeaponIds.MurderCrossbow);
            }
        }

        private void HandleClientVoiceDirectoryReceived(IReadOnlyList<(uint SpeakerId, ulong SteamId)> entries)
        {
            _speakerToSteamId.Clear();
            _speakerPlayerCache.Clear();
            if (entries == null)
            {
                return;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                (uint speakerId, ulong steamId) = entries[i];
                if (speakerId != 0U && steamId != 0UL)
                {
                    _speakerToSteamId[speakerId] = steamId;
                }
            }
        }

        internal static string ResolveClientVoiceHost(
            string? advertisedHost,
            bool isServer,
            string? znetServerHost,
            string? steamDirectIpv4,
            string? socketFallbackHost)
        {
            string advertised = NormalizeVoiceHostCandidate(advertisedHost);
            if (advertised.Length > 0)
            {
                return advertised;
            }

            if (isServer)
            {
                return "127.0.0.1";
            }

            string direct = NormalizeVoiceHostCandidate(znetServerHost);
            if (direct.Length > 0)
            {
                return direct;
            }

            string steamIp = NormalizeVoiceHostCandidate(steamDirectIpv4);
            if (steamIp.Length > 0)
            {
                return steamIp;
            }

            string fallback = NormalizeVoiceHostCandidate(socketFallbackHost);
            if (fallback.Length > 0)
            {
                return fallback;
            }

            return string.Empty;
        }

        private static string NormalizeVoiceHostCandidate(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            string candidate = raw!.Trim();

            if (candidate.StartsWith("[", StringComparison.Ordinal))
            {
                int closingBracket = candidate.IndexOf(']');
                if (closingBracket > 1)
                {
                    candidate = candidate.Substring(1, closingBracket - 1).Trim();
                }
            }
            else
            {
                int firstColon = candidate.IndexOf(':');
                int lastColon = candidate.LastIndexOf(':');
                if (firstColon > 0 && firstColon == lastColon)
                {
                    candidate = candidate.Substring(0, firstColon).Trim();
                }
            }

            if (candidate.Length == 0)
            {
                return string.Empty;
            }

            if (candidate.StartsWith("Steam_", StringComparison.OrdinalIgnoreCase) ||
                candidate.StartsWith("PlayFab_", StringComparison.OrdinalIgnoreCase) ||
                candidate.StartsWith("Xbox_", StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            // Never accept raw numeric SteamIDs, "0", or integer-encoded IPv4s.
            if (ulong.TryParse(candidate, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                return string.Empty;
            }

            if (string.Equals(candidate, "0.0.0.0", StringComparison.Ordinal) ||
                string.Equals(candidate, "255.255.255.255", StringComparison.Ordinal) ||
                string.Equals(candidate, "::", StringComparison.Ordinal))
            {
                return string.Empty;
            }

            return candidate;
        }

        private static string? TryExtractSteamDirectIpv4(ISocket? socket)
        {
            if (!(socket is ZSteamSocket steamSocket))
            {
                return null;
            }

            try
            {
                if (steamSocket.m_con == HSteamNetConnection.Invalid)
                {
                    return null;
                }

                if (SteamNetworkingSockets.GetConnectionInfo(steamSocket.m_con, out SteamNetConnectionInfo_t info))
                {
                    uint ipv4 = info.m_addrRemote.GetIPv4();
                    if (ipv4 != 0U)
                    {
                        byte b0 = (byte)((ipv4 >> 24) & 0xFF);
                        byte b1 = (byte)((ipv4 >> 16) & 0xFF);
                        byte b2 = (byte)((ipv4 >> 8) & 0xFF);
                        byte b3 = (byte)(ipv4 & 0xFF);
                        return $"{b0}.{b1}.{b2}.{b3}";
                    }
                }
            }
            catch
            {
                // Steamworks may be unavailable or relayed via SDR; fall back cleanly.
            }

            return null;
        }

        private void HandleClientVoiceAuthReceived(ushort udpPort, ulong sessionToken, uint speakerId, string advertisedHost)
        {
            if (_voiceClient == null)
            {
                return;
            }

            if (!GUIManager.IsHeadless())
            {
                EnsureMicCaptureCreated();
            }

            if (udpPort == 0 || sessionToken == 0UL || speakerId == 0U)
            {
                _voiceClient.Stop();
                TttHudOverlay.UpdateVoiceStatus("UDP UNREACHABLE");
                return;
            }

            bool isServer = ZNet.instance != null && ZNet.instance.IsServer();
            string? znetServerHost = ZNet.m_serverHost;
            string? steamDirectIpv4 = null;
            string? socketFallbackHost = null;

            if (!isServer && ZNet.instance != null)
            {
                ZNetPeer serverPeer = ZNet.instance.GetServerPeer();
                ISocket? socket = serverPeer?.m_socket;
                if (socket != null)
                {
                    steamDirectIpv4 = TryExtractSteamDirectIpv4(socket);
                    socketFallbackHost = socket is ZSocket2 zsock2
                        ? zsock2.GetEndPointString()
                        : socket.GetEndPointString();
                }
            }

            string host = ResolveClientVoiceHost(
                advertisedHost,
                isServer,
                znetServerHost,
                steamDirectIpv4,
                socketFallbackHost);

            if (string.IsNullOrEmpty(host))
            {
                _voiceClient.Stop();
                TttHudOverlay.UpdateVoiceStatus("UDP UNREACHABLE");
                return;
            }

            _voiceClient.ConfigureAuth(host, udpPort, sessionToken, speakerId);
            bool hasMic = _micCapture == null || _micCapture.HasMicrophoneDevice;
            TttHudOverlay.UpdateVoiceStatus(_voiceClient.GetConnectionStatusLabel(hasMic));
        }

        private (bool found, Vector3 position) ResolveSpeakerWorldPosition(uint speakerId)
        {
            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
                foreach (PlayerSessionState s in RoundStateMachine.Instance.Sessions.Values)
                {
                    if (s.VoiceSpeakerId == speakerId)
                    {
                        return (true, new Vector3(s.LastX, s.LastY, s.LastZ));
                    }
                }
            }

            if (_speakerPlayerCache.TryGetValue(speakerId, out Player cachedPlayer))
            {
                if (cachedPlayer != null && !cachedPlayer.IsDead())
                {
                    return (true, cachedPlayer.transform.position);
                }

                _speakerPlayerCache.Remove(speakerId);
            }

            if (_speakerToSteamId.TryGetValue(speakerId, out ulong steamId) &&
                steamId != 0UL &&
                ZNet.instance != null &&
                ZNet.instance.m_players != null)
            {
                ZDOID targetCharId = ZDOID.None;
                for (int i = 0; i < ZNet.instance.m_players.Count; i++)
                {
                    ZNet.PlayerInfo info = ZNet.instance.m_players[i];
                    ulong pSteamId = 0UL;
                    bool parsed = info.m_userInfo.m_id.IsValid &&
                                  (info.m_userInfo.m_id.TryParseAsUInt64(out pSteamId) ||
                                   SteamIdResolver.TryParseSteamId64(info.m_userInfo.m_id.ToString(), out pSteamId));
                    if (parsed && pSteamId == steamId)
                    {
                        targetCharId = info.m_characterID;
                        break;
                    }
                }

                if (targetCharId != ZDOID.None)
                {
                    List<Player> players = Player.GetAllPlayers();
                    if (players != null)
                    {
                        for (int i = 0; i < players.Count; i++)
                        {
                            Player p = players[i];
                            if (p != null && p.GetZDOID() == targetCharId)
                            {
                                _speakerPlayerCache[speakerId] = p;
                                return (true, p.transform.position);
                            }
                        }
                    }

                    if (ZDOMan.instance != null)
                    {
                        ZDO zdo = ZDOMan.instance.GetZDO(targetCharId);
                        if (zdo != null && zdo.IsValid())
                        {
                            return (true, zdo.GetPosition());
                        }
                    }
                }
            }

            // Never snap unresolved speakers onto Player.m_localPlayer; let UdpVoiceClient hold last known pos.
            return (false, Vector3.zero);
        }

        private void EnsureServerStarted()
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || !TttSessionGate.IsActiveSession)
            {
                return;
            }

            RoundStateMachine fsm = RoundStateMachine.Instance;
            fsm.Initialize();
            FgdEntityRuntime.EnsureInitialized();

            if (_voiceServer == null)
            {
                _voiceServer = new UdpVoiceServer
                {
                    ProximityMaxMeters = fsm.Settings.ProximityMaxMeters,
                    TraitorRadioEnabled = fsm.Settings.TraitorRadioEnabled,
                    PrepAllTalkEnabled = fsm.Settings.PrepAllTalkEnabled
                };
                int port = TttConfig.Instance?.VoiceUdpPort.Value ?? 2458;
                if (!_voiceServer.Start(port))
                {
                    Logger.LogWarning($"ValheimTTT UDP voice server failed to bind port {port}; continuing without voice sidecar.");
                    _voiceServer = null;
                }
            }

            fsm.SetRuntimeBoundVoicePort(_voiceServer != null ? _voiceServer.BoundPort : 0);
        }

        private void SyncVoiceServerPlayers(bool force)
        {
            if (_voiceServer == null || !_voiceServer.IsRunning)
            {
                return;
            }

            if (!force)
            {
                _voiceSyncAccum += Time.deltaTime;
                if (_voiceSyncAccum < VoiceServerSyncIntervalSeconds)
                {
                    return;
                }
                _voiceSyncAccum = 0f;
            }
            else
            {
                _voiceSyncAccum = 0f;
            }

            RoundStateMachine fsm = RoundStateMachine.Instance;
            _voiceServer.ProximityMaxMeters = fsm.Settings.ProximityMaxMeters;
            _voiceServer.TraitorRadioEnabled = fsm.Settings.TraitorRadioEnabled;
            _voiceServer.PrepAllTalkEnabled = fsm.Settings.PrepAllTalkEnabled;

            int phase = (int)fsm.CurrentPhase;
            if (_lastSyncedPhase != phase)
            {
                _lastSyncedPhase = phase;
                _voiceServer.SetRoundPhase(fsm.CurrentPhase);
            }

            foreach (PlayerSessionState s in fsm.Sessions.Values)
            {
                if (s.IsBot)
                {
                    continue;
                }

                _voiceServer.UpdateClientState(
                    s.SteamId,
                    s.VoiceSessionToken,
                    s.VoiceSpeakerId,
                    s.IsAlive,
                    s.Role,
                    s.LastX,
                    s.LastY,
                    s.LastZ);
            }
        }

        private void TickRiggedDropsThrottled()
        {
            _riggedDropTickAccum += Time.deltaTime;
            if (_riggedDropTickAccum < RiggedDropTickIntervalSeconds)
            {
                return;
            }

            _riggedDropTickAccum = 0f;
            ShopTransactionService.TickServerRiggedDrops();
        }

        private void ShutdownVoiceServices(bool destroyMic)
        {
            _lastSyncedPhase = -1;
            _voiceSyncAccum = 0f;
            _riggedDropTickAccum = 0f;
            _voiceStatusSyncAccum = 0f;
            _isMicCurrentlyTransmitting = false;
            _speakerToSteamId.Clear();
            _speakerPlayerCache.Clear();
            _voiceServer?.Stop();
            _voiceServer = null;
            _voiceClient?.Stop();
            TttHudOverlay.UpdateVoiceStatus("IDLE");

            if (_micCapture != null)
            {
                if (destroyMic)
                {
                    _micCapture.OnEncodedFrame -= HandleMicEncodedFrame;
                    Destroy(_micCapture.gameObject);
                    _micCapture = null;
                }
                else
                {
                    _micCapture.enabled = false;
                }
            }
        }

        private static void PerformFullNetworkShutdownReset()
        {
            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
                RoundStateMachine.Instance.ResetAll();
                ShopTransactionService.ResetRoundState();
            }

            // Restore and safely save local pre-TTT character snapshot before teardown.
            if (Player.m_localPlayer != null)
            {
                HoldingRoomManager.RestoreAndSaveLocalPlayer(Player.m_localPlayer);
            }

            FgdEntityRuntime.Instance?.ResetAll();
            TttBotManager.Instance.ClearClientBotProxies();
            TttBotManager.Instance.Reset();
            ArenaEditorController.ResetOnShutdown();
            SkyArenaManager.Instance.ResetSessionState();
            TttCorpsePrefab.ClearCorpseCache();
            TttCorpseComponent.ResetLocalTacticalState();
            SilentDeathPatches.ResetLocalDeathLatch();
            HoldingRoomManager.ResetOnShutdown();
            SpectatorDronePatches.ExitRavenScoutMode();
            SpectatorDronePatches.ExitSpectator();
            CorpseInspectModal.Hide();
            ShopTransactionService.CloseDefuseModalSafe();
            _lastClientChatTimeBySteamId.Clear();
            CorpseInspectModal.LocalPlayerRole = TttRole.None;
            BuyMenuModal.Reset();
            ScoreboardModal.Reset();
            TttHostMenuModal.Reset();
            TttQuickCalloutWheel.Reset();
            TttHudOverlay.Reset();
            ReticleHealthBracketPatches.Reset();
            ChatIsolationPatches.Reset();
            VitalsNormalizationPatches.LocalArenaEditModeUnlocked = false;
            VitalsNormalizationPatches.ResetAllBodyArmor();
            VitalsNormalizationPatches.ResetLocalEffects();
            VikingArsenalFactory.ClearAllSmokeClouds();
            ShopTransactionService.ResetLocalClientState();
            TttValheimTwistsRuntime.ResetAll();
            if (!GUIManager.IsHeadless())
            {
                TttMusicController.Reset();
                TttTacticalRadar.RestoreOriginalMap();
                TttValheimTwistsRuntime.ClearClientVisuals();
            }
            TttEffectiveConfig.Reset();

            if (Instance != null)
            {
                Instance._lastClientLoadoutResetRoundId = -1;
                Instance.ShutdownVoiceServices(destroyMic: false);
            }
        }

        [HarmonyPatch(typeof(ZNetScene), "Awake")]
        private static class ZNetSceneAwakePatch
        {
            private static void Postfix()
            {
                UnicastRpcBus.RegisterAll();

                if (ZNet.instance != null && ZNet.instance.IsServer())
                {
                    bool configEnabled = TttConfig.Instance == null || TttConfig.Instance.Enabled.Value;
                    WorldActivationMode mode = TttConfig.Instance != null
                        ? TttConfig.Instance.ParsedWorldActivationMode
                        : WorldActivationMode.TttWorldsOnly;
                    string worldName = ZNet.m_world?.m_name ?? ZNet.instance.GetWorldName();
                    bool active = TttSessionGate.ActivateServerSession(
                        configEnabled,
                        mode,
                        ZNet.instance.IsDedicated() || GUIManager.IsHeadless(),
                        worldName,
                        TttSessionGate.HasCliOrEnvForceFlag(),
                        TttSessionGate.RuntimeForceEnabled);

                    if (active)
                    {
                        TttEffectiveConfig.RefreshFromLocalConfig();
                        Instance?.EnsureServerStarted();
                        SkyArenaManager.Instance.EnsureArenaLoadedForWait(RoundStateMachine.Instance.Settings.ActiveArenaName);
                    }
                }

                if (Instance != null && !GUIManager.IsHeadless() && TttSessionGate.IsActiveSession)
                {
                    Instance.EnsureMicCaptureCreated();
                }
            }
        }

        [HarmonyPatch(typeof(ZNet), "Update")]
        private static class ZNetUpdatePatch
        {
            private static void Postfix()
            {
                if (ZNet.instance == null)
                {
                    return;
                }

                if (ZNet.instance.IsServer() && TttSessionGate.IsActiveSession)
                {
                    TttBalanceConfig.PollPendingReload();
                    RoundStateMachine.Instance.Tick(Time.deltaTime);
                    Instance?.TickRiggedDropsThrottled();
                    Instance?.SyncVoiceServerPlayers(force: false);
                }

                if (!GUIManager.IsHeadless() && TttSessionGate.IsActiveSession)
                {
                    Instance?.TickClientVoiceReachabilityHud(Time.deltaTime);
                    TttMusicController.UpdateMusic(Time.deltaTime);
                    TttTacticalRadar.UpdateRadar(Time.deltaTime);
                    GroundedWorldProtectionPatches.ClearFreezingAndColdQuietly(Player.m_localPlayer);
                }
            }
        }

        [HarmonyPatch(typeof(ZNet), "Shutdown")]
        private static class ZNetShutdownPatch
        {
            private static void Prefix()
            {
                PerformFullNetworkShutdownReset();
            }

            private static void Postfix()
            {
                TttSessionGate.ResetOnShutdownComplete();
            }
        }

        [HarmonyPatch(typeof(ZNet), "ShutdownWithoutSave")]
        private static class ZNetShutdownWithoutSavePatch
        {
            private static void Prefix()
            {
                PerformFullNetworkShutdownReset();
            }

            private static void Postfix()
            {
                TttSessionGate.ResetOnShutdownComplete();
            }
        }

        [HarmonyPatch(typeof(ZNet), "OnDestroy")]
        private static class ZNetOnDestroyPatch
        {
            private static void Prefix()
            {
                PerformFullNetworkShutdownReset();
            }

            private static void Postfix()
            {
                TttSessionGate.ResetOnShutdownComplete();
            }
        }
    }
}
