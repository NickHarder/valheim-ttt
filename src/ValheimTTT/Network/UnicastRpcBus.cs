using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using Jotunn.Entities;
using Jotunn.Managers;
using ValheimTTT.Core;

namespace ValheimTTT.Network
{
    public static class UnicastRpcBus
    {
        private const int MaxServerStringLength = 256;
        private const int MaxCollectionCount = 128;
        private const int MaxTimelineEntries = 256;

        private static ZRoutedRpc? _registeredRoutedRpc;
        private static CustomRPC? _roundSummaryRpc;

        // Client-side events (invoked only when sender == ZRoutedRpc.instance.GetServerPeerID())
        public static event Action<RoleAssignmentPacket>? OnRoleAssigned;
        public static event Action<RoundStatePacket>? OnRoundStateReceived;
        public static event Action<int, string>? OnCreditsUpdated;
        public static event Action<float, float, float, float, float, float, float>? OnEnterSpectatorReceived;
        public static event Action<IReadOnlyList<SpectatorTargetInfo>>? OnSpectatorTargetsReceived;
        public static event Action<CorpseMetadata, bool, bool, float>? OnOpenCorpseUiReceived;
        public static event Action<float, float, float, float, bool>? OnDnaPingReceived;
        public static event Action<IReadOnlyList<TraitorButtonClientView>>? OnTraitorButtonsReceived;
        public static event Action<ushort, ulong, uint>? OnVoiceAuthReceived;
        public static event Action<ushort, ulong, uint, string>? OnVoiceAuthWithHostReceived;
        public static event Action<ChatChannel, string, byte, string>? OnChatReceived;
        public static event Action<RoundSummaryData>? OnRoundSummaryReceived;
        public static event Action<string>? OnGrantShopItemReceived;
        public static event Action<string, bool>? OnTesterResultReceived;
        public static event Action<IReadOnlyList<(uint SpeakerId, ulong SteamId)>>? OnVoiceDirectoryReceived;
        public static event Action<ulong, bool>? OnDisguiserSyncReceived;
        public static event Action<int, string, float, float, float, int>? OnSyncDeployedObjectReceived;
        public static event Action<ArenaSyncPacket>? OnArenaSyncReceived;
        public static event Action<IReadOnlyList<ScoreboardPlayerView>>? OnRosterSyncReceived;
        public static event Action<IReadOnlyList<RadarBlipInfo>>? OnRadarPingReceived;
        public static event Action<MapVoteStatePacket>? OnMapVoteOptionsReceived;
        public static event Action<int>? OnCorpseBurnedReceived;
        public static event Action<int[], int[]>? OnTraitorHazardHintsReceived;
        public static event Action<float, float, float, float>? OnTeleportToSpawnReceived;
        public static event Action<ulong[]>? OnPhantomHauntSyncReceived;
        public static event Action<float, float, float, float>? OnPhantomReviveReceived;
        public static event Action<ArenaEditorStatePacket>? OnArenaEditorSyncReceived;
        public static event Action<TttConfigSnapshotPacket>? OnConfigSyncReceived;
        public static event Action<MidRoundRespawnPacket>? OnMidRoundRespawnReceived;
        public static event Action<ModeAuraSyncPacket>? OnModeAuraSyncReceived;
        public static event Action<ShardProgressPacket>? OnShardProgressReceived;
        public static event Action<IReadOnlyList<BotSyncEntry>>? OnBotSyncReceived;
        public static event Action<QuickCalloutPacket>? OnQuickCalloutReceived;
        public static event Action<string>? OnStripWeaponReceived;
        public static event Action<SabotageSyncPacket>? OnSabotageSyncReceived;
        public static event Action<IReadOnlyList<SpiritEchoEntry>>? OnSpiritEchoReceived;
        public static event Action<WardPingPacket>? OnWardPingReceived;
        public static event Action<bool, float, float, float, float>? OnRavenScoutSyncReceived;
        public static event Action<byte[]>? OnBalanceSyncReceived;

        // Server-side events (sender SteamID64 resolved server-side from sender peer ID)
        public static event Action<ulong, int, bool>? OnServerSearchCorpse;
        public static event Action<ulong, int>? OnServerSampleDna;
        public static event Action<ulong, string>? OnServerShopPurchase;
        public static event Action<ulong, int>? OnServerActivateTraitorButton;
        public static event Action<ulong, ChatChannel, string>? OnServerClientChat;
        public static event Action<ulong, string>? OnServerActivateTester;
        public static event Action<ulong>? OnServerToggleDisguiser;
        public static event Action<ulong, int>? OnServerDefuseC4;
        public static event Action<ulong, int, int>? OnServerDefuseC4Wire;
        public static event Action<ulong, int>? OnServerHealStationUse;
        public static event Action<ulong, string, float, float, float>? OnServerDeployShopObject;
        public static event Action<ulong, int>? OnServerCastMapVote;
        public static event Action<ulong, string>? OnServerClientReportDeath;
        public static event Action<ulong, CorpseTacticalAction, int, float, float, float>? OnServerCorpseTactical;
        public static event Action<ulong, SpecialGadgetEvent, ulong, float, float, float>? OnServerSpecialGadget;
        public static event Action<ulong, float, float, float>? OnServerFireBombDeploy;
        public static event Action<ulong, long, AdminCommandType, string, string, float, float, float, float>? OnServerAdminCommand;
        public static event Action<ulong, uint, uint>? OnServerMisfirePickupClaim;
        public static event Action<ulong, BotHitRequestPacket>? OnServerBotHit;
        public static event Action<ulong, int, string, bool>? OnServerQuickCallout;
        public static event Action<ulong, int>? OnServerModeVote;
        public static event Action<ulong, string>? OnServerWeaponPickup;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsListenHost()
        {
            return ZNet.instance != null && !ZNet.instance.IsDedicated() && !GUIManager.IsHeadless();
        }

        public static bool IsFromServer(long senderPeerId)
        {
            return ZRoutedRpc.instance != null && senderPeerId == ZRoutedRpc.instance.GetServerPeerID();
        }

        public static void RegisterAll()
        {
            if (_roundSummaryRpc == null && NetworkManager.Instance != null)
            {
                _roundSummaryRpc = NetworkManager.Instance.AddRPC(
                    TttRpcNames.RoundSummary,
                    OnRoundSummaryServerReceive,
                    OnRoundSummaryClientReceive);
            }

            ZRoutedRpc? rpc = ZRoutedRpc.instance;
            if (rpc == null || ReferenceEquals(_registeredRoutedRpc, rpc))
            {
                return;
            }

            _registeredRoutedRpc = rpc;

            // Server -> Client handlers
            rpc.Register<ZPackage>(TttRpcNames.AssignRole, HandleAssignRole);
            rpc.Register<ZPackage>(TttRpcNames.RoundState, HandleRoundState);
            rpc.Register<ZPackage>(TttRpcNames.CreditUpdate, HandleCreditUpdate);
            rpc.Register<ZPackage>(TttRpcNames.EnterSpectator, HandleEnterSpectator);
            rpc.Register<ZPackage>(TttRpcNames.SpectatorTargets, HandleSpectatorTargets);
            rpc.Register<ZPackage>(TttRpcNames.OpenCorpseUI, HandleOpenCorpseUi);
            rpc.Register<ZPackage>(TttRpcNames.DnaPing, HandleDnaPing);
            rpc.Register<ZPackage>(TttRpcNames.TraitorButtons, HandleTraitorButtons);
            rpc.Register<ZPackage>(TttRpcNames.VoiceAuth, HandleVoiceAuth);
            rpc.Register<ZPackage>(TttRpcNames.ReceiveChat, HandleReceiveChat);
            rpc.Register<ZPackage>(TttRpcNames.TesterResult, HandleTesterResult);
            rpc.Register<ZPackage>(TttRpcNames.GrantShopItem, HandleGrantShopItem);
            rpc.Register<ZPackage>(TttRpcNames.VoiceDirectory, HandleVoiceDirectory);
            rpc.Register<ZPackage>(TttRpcNames.DisguiserSync, HandleDisguiserSync);
            rpc.Register<ZPackage>(TttRpcNames.SyncDeployedObject, HandleSyncDeployedObject);
            rpc.Register<ZPackage>(TttRpcNames.ArenaSync, HandleArenaSync);
            rpc.Register<ZPackage>(TttRpcNames.RosterSync, HandleRosterSync);
            rpc.Register<ZPackage>(TttRpcNames.RadarPing, HandleRadarPing);
            rpc.Register<ZPackage>(TttRpcNames.MapVoteOptions, HandleMapVoteOptions);
            rpc.Register<ZPackage>(TttRpcNames.CorpseBurned, HandleCorpseBurned);
            rpc.Register<ZPackage>(TttRpcNames.TraitorHazardHints, HandleTraitorHazardHints);
            rpc.Register<ZPackage>(TttRpcNames.TeleportToSpawn, HandleTeleportToSpawn);
            rpc.Register<ZPackage>(TttRpcNames.PhantomHauntSync, HandlePhantomHauntSync);
            rpc.Register<ZPackage>(TttRpcNames.PhantomRevive, HandlePhantomRevive);
            rpc.Register<ZPackage>(TttRpcNames.ArenaEditorSync, HandleArenaEditorSync);
            rpc.Register<ZPackage>(TttRpcNames.ConfigSync, HandleConfigSync);
            rpc.Register<ZPackage>(TttRpcNames.MidRoundRespawn, HandleMidRoundRespawn);
            rpc.Register<ZPackage>(TttRpcNames.ModeAuraSync, HandleModeAuraSync);
            rpc.Register<ZPackage>(TttRpcNames.ShardProgress, HandleShardProgress);
            rpc.Register<ZPackage>(TttRpcNames.BotSync, HandleClientBotSync);
            rpc.Register<ZPackage>(TttRpcNames.ReceiveQuickCallout, HandleClientQuickCallout);
            rpc.Register<ZPackage>(TttRpcNames.StripWeapon, HandleClientStripWeapon);
            rpc.Register<ZPackage>(TttRpcNames.SabotageSync, HandleClientSabotageSync);
            rpc.Register<ZPackage>(TttRpcNames.SpiritEcho, HandleClientSpiritEcho);
            rpc.Register<ZPackage>(TttRpcNames.WardPing, HandleClientWardPing);
            rpc.Register<ZPackage>(TttRpcNames.RavenScoutSync, HandleClientRavenScoutSync);
            rpc.Register<ZPackage>(TttRpcNames.BalanceSync, HandleClientBalanceSync);

            if (_roundSummaryRpc == null)
            {
                rpc.Register<ZPackage>(TttRpcNames.RoundSummary, HandleRoundSummaryFallback);
            }

            // Client -> Server handlers
            rpc.Register<ZPackage>(TttRpcNames.SearchCorpse, HandleServerSearchCorpse);
            rpc.Register<ZPackage>(TttRpcNames.SampleDna, HandleServerSampleDna);
            rpc.Register<ZPackage>(TttRpcNames.ShopPurchase, HandleServerShopPurchase);
            rpc.Register<ZPackage>(TttRpcNames.ActivateTraitorButton, HandleServerActivateTraitorButton);
            rpc.Register<ZPackage>(TttRpcNames.ClientChat, HandleServerClientChat);
            rpc.Register<ZPackage>(TttRpcNames.ActivateTester, HandleServerActivateTester);
            rpc.Register<ZPackage>(TttRpcNames.ToggleDisguiser, HandleServerToggleDisguiser);
            rpc.Register<ZPackage>(TttRpcNames.DefuseC4, HandleServerDefuseC4);
            rpc.Register<ZPackage>(TttRpcNames.HealStationUse, HandleServerHealStationUse);
            rpc.Register<ZPackage>(TttRpcNames.DeployShopObject, HandleServerDeployShopObject);
            rpc.Register<ZPackage>(TttRpcNames.CastMapVote, HandleServerCastMapVote);
            rpc.Register<ZPackage>(TttRpcNames.ClientReportDeath, HandleServerClientReportDeath);
            rpc.Register<ZPackage>(TttRpcNames.CorpseTactical, HandleServerCorpseTactical);
            rpc.Register<ZPackage>(TttRpcNames.SpecialGadget, HandleServerSpecialGadget);
            rpc.Register<ZPackage>(TttRpcNames.FireBombDeploy, HandleServerFireBombDeploy);
            rpc.Register<ZPackage>(TttRpcNames.AdminCommand, HandleServerAdminCommand);
            rpc.Register<ZPackage>(TttRpcNames.MisfirePickupClaim, HandleServerMisfirePickupClaim);
            rpc.Register<ZPackage>(TttRpcNames.BotHit, HandleServerBotHit);
            rpc.Register<ZPackage>(TttRpcNames.QuickCallout, HandleServerQuickCallout);
            rpc.Register<ZPackage>(TttRpcNames.ModeVote, HandleServerModeVote);
            rpc.Register<ZPackage>(TttRpcNames.WeaponPickup, HandleServerWeaponPickup);
        }

        public static void SendToPeer(long peerId, string rpcName, ZPackage pkg)
        {
            if (ZRoutedRpc.instance == null || pkg == null)
            {
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(peerId, rpcName, pkg);
        }

        private static void SendToServer(string rpcName, ZPackage pkg)
        {
            if (ZRoutedRpc.instance == null || pkg == null)
            {
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.instance.GetServerPeerID(), rpcName, pkg);
        }

        private static string ClampString(string? value, int maxLength = MaxServerStringLength)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value!.Length > maxLength ? value.Substring(0, maxLength) : value;
        }

        private static int ClampCount(int count, int max = MaxCollectionCount)
        {
            if (count <= 0)
            {
                return 0;
            }

            return count > max ? max : count;
        }

        private static bool IsValidCoordinate(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        // ------------------------------------------------------------------
        // Server -> Client Typed Senders
        // ------------------------------------------------------------------

        public static void SendAssignRole(long peerId, RoleAssignmentPacket pkt)
        {
            var pkg = new ZPackage();
            pkg.Write(pkt.RoundId);
            pkg.Write((byte)pkt.Role);
            pkg.Write(pkt.Credits);

            ulong[] traitors = pkt.Role == TttRole.Traitor
                ? (pkt.FellowTraitorSteamIds ?? Array.Empty<ulong>())
                : Array.Empty<ulong>();
            pkg.Write(traitors.Length);
            for (int i = 0; i < traitors.Length; i++)
            {
                pkg.Write(traitors[i]);
            }

            ulong[] detectives = pkt.DetectiveSteamIds ?? Array.Empty<ulong>();
            pkg.Write(detectives.Length);
            for (int i = 0; i < detectives.Length; i++)
            {
                pkg.Write(detectives[i]);
            }

            pkg.Write(pkt.Role == TttRole.Traitor && pkt.HasGlitchWarning);

            SendToPeer(peerId, TttRpcNames.AssignRole, pkg);
        }

        public static void SendRoundState(long peerId, RoundStatePacket pkt)
        {
            var pkg = new ZPackage();
            pkg.Write(pkt.RoundId);
            pkg.Write((byte)pkt.Phase);
            pkg.Write(pkt.RemainingSeconds);
            pkg.Write(pkt.IsHaste);
            pkg.Write(pkt.HasteAddedSeconds);
            pkg.Write(pkt.LocalIsDead);
            pkg.Write((byte)pkt.ActiveMode);
            pkg.Write((ushort)pkt.ActiveMutators);
            SendToPeer(peerId, TttRpcNames.RoundState, pkg);
        }

        public static void SendCreditUpdate(long peerId, int credits, string reasonCode)
        {
            var pkg = new ZPackage();
            pkg.Write(credits);
            pkg.Write(reasonCode ?? string.Empty);
            SendToPeer(peerId, TttRpcNames.CreditUpdate, pkg);
        }

        public static void SendEnterSpectator(
            long peerId,
            float deathX,
            float deathY,
            float deathZ,
            float rotY,
            float holdX,
            float holdY,
            float holdZ)
        {
            var pkg = new ZPackage();
            pkg.Write(deathX);
            pkg.Write(deathY);
            pkg.Write(deathZ);
            pkg.Write(rotY);
            pkg.Write(holdX);
            pkg.Write(holdY);
            pkg.Write(holdZ);
            SendToPeer(peerId, TttRpcNames.EnterSpectator, pkg);
        }

        public static void SendSpectatorTargets(long peerId, IReadOnlyList<SpectatorTargetInfo> targets)
        {
            var pkg = new ZPackage();
            int count = ClampCount(targets?.Count ?? 0);
            pkg.Write(count);
            for (int i = 0; i < count; i++)
            {
                SpectatorTargetInfo t = targets![i];
                pkg.Write(t.SteamId);
                pkg.Write(t.Name ?? string.Empty);
                pkg.Write(t.PosX);
                pkg.Write(t.PosY);
                pkg.Write(t.PosZ);
                pkg.Write((byte)t.HealthBracket);
                pkg.Write((byte)t.KnownRole);
            }

            SendToPeer(peerId, TttRpcNames.SpectatorTargets, pkg);
        }

        /// <summary>
        /// Wire Zero-Leak Mandate: NEVER serializes KillerSteamId, KillDistanceMeters, or DnaExpireWorldTime.
        /// </summary>
        public static void SendOpenCorpseUi(
            long peerId,
            CorpseMetadata meta,
            bool isPublicConfirm,
            bool hasDna,
            float dnaRemainingSec)
        {
            var pkg = new ZPackage();
            pkg.Write(meta.CorpseUid);
            pkg.Write(isPublicConfirm);
            pkg.Write(meta.VictimName ?? string.Empty);
            pkg.Write((byte)meta.VictimRole);
            pkg.Write(meta.WeaponName ?? string.Empty);
            pkg.Write(meta.TimeSinceDeathSeconds);
            pkg.Write(hasDna);
            pkg.Write(hasDna ? Math.Max(0f, dnaRemainingSec) : 0f);
            pkg.Write(meta.LastWords ?? string.Empty);
            pkg.Write(meta.NearbyLivingWitnessCountAtDeath);
            SendToPeer(peerId, TttRpcNames.OpenCorpseUI, pkg);
        }

        public static void SendGrantShopItem(long peerId, string prefabName)
        {
            var pkg = new ZPackage();
            pkg.Write(prefabName ?? string.Empty);
            SendToPeer(peerId, TttRpcNames.GrantShopItem, pkg);
        }

        public static void SendDnaPing(long peerId, float x, float y, float z, float remainingSec, bool expired)
        {
            var pkg = new ZPackage();
            pkg.Write(x);
            pkg.Write(y);
            pkg.Write(z);
            pkg.Write(remainingSec);
            pkg.Write(expired);
            SendToPeer(peerId, TttRpcNames.DnaPing, pkg);
        }

        public static void SendTraitorButtons(long peerId, IReadOnlyList<TraitorButtonClientView> buttons)
        {
            var pkg = new ZPackage();
            int count = ClampCount(buttons?.Count ?? 0);
            pkg.Write(count);
            for (int i = 0; i < count; i++)
            {
                TraitorButtonClientView b = buttons![i];
                pkg.Write(b.ButtonId);
                pkg.Write(b.Label ?? string.Empty);
                pkg.Write(b.PosX);
                pkg.Write(b.PosY);
                pkg.Write(b.PosZ);
                pkg.Write(b.CooldownRemaining);
                pkg.Write(b.Usable);
            }

            SendToPeer(peerId, TttRpcNames.TraitorButtons, pkg);
        }

        public static void SendVoiceAuth(
            long peerId,
            ushort udpPort,
            ulong sessionToken,
            uint speakerNumericId,
            string advertisedHost = "")
        {
            var pkg = new ZPackage();
            pkg.Write(udpPort);
            pkg.Write(sessionToken);
            pkg.Write(speakerNumericId);
            pkg.Write(advertisedHost ?? string.Empty);
            SendToPeer(peerId, TttRpcNames.VoiceAuth, pkg);
        }

        public static void SendReceiveChat(long peerId, ChatChannel channel, string senderName, byte senderTag, string message)
        {
            var pkg = new ZPackage();
            pkg.Write((byte)channel);
            pkg.Write(senderName ?? string.Empty);
            pkg.Write(senderTag);
            pkg.Write(message ?? string.Empty);
            SendToPeer(peerId, TttRpcNames.ReceiveChat, pkg);
        }

        public static void SendTesterResult(long peerId, string testerId, bool isTraitor)
        {
            var pkg = new ZPackage();
            pkg.Write(testerId ?? string.Empty);
            pkg.Write(isTraitor);
            SendToPeer(peerId, TttRpcNames.TesterResult, pkg);
        }

        public static void SendTesterResultAll(string testerId, bool isTraitor)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null)
            {
                return;
            }

            List<ZNetPeer> peers = ZNet.instance.GetPeers();
            if (peers != null)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    SendTesterResult(peers[i].m_uid, testerId, isTraitor);
                }
            }

            if (IsListenHost())
            {
                SendTesterResult(ZRoutedRpc.instance.GetServerPeerID(), testerId, isTraitor);
            }
        }

        public static void SendVoiceDirectory(long peerId, IReadOnlyList<(uint SpeakerId, ulong SteamId)> entries)
        {
            var pkg = new ZPackage();
            int count = ClampCount(entries?.Count ?? 0);
            pkg.Write(count);
            for (int i = 0; i < count; i++)
            {
                pkg.Write(entries![i].SpeakerId);
                pkg.Write(entries[i].SteamId);
            }

            SendToPeer(peerId, TttRpcNames.VoiceDirectory, pkg);
        }

        public static void SendVoiceDirectoryAll(IReadOnlyList<(uint SpeakerId, ulong SteamId)> entries)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null)
            {
                return;
            }

            List<ZNetPeer> peers = ZNet.instance.GetPeers();
            if (peers != null)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    SendVoiceDirectory(peers[i].m_uid, entries);
                }
            }

            if (IsListenHost())
            {
                SendVoiceDirectory(ZRoutedRpc.instance.GetServerPeerID(), entries);
            }
        }

        public static void SendDisguiserSync(long peerId, ulong steamId, bool active)
        {
            var pkg = new ZPackage();
            pkg.Write(steamId);
            pkg.Write(active);
            SendToPeer(peerId, TttRpcNames.DisguiserSync, pkg);
        }

        public static void SendDisguiserSyncAll(ulong steamId, bool active)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null)
            {
                return;
            }

            List<ZNetPeer> peers = ZNet.instance.GetPeers();
            if (peers != null)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    SendDisguiserSync(peers[i].m_uid, steamId, active);
                }
            }

            if (IsListenHost())
            {
                SendDisguiserSync(ZRoutedRpc.instance.GetServerPeerID(), steamId, active);
            }
        }

        public static void SendDisguiserSyncFiltered(ulong steamId, bool active, Func<long, bool> shouldSendToPeer)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null || shouldSendToPeer == null)
            {
                return;
            }

            List<ZNetPeer> peers = ZNet.instance.GetPeers();
            if (peers != null)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    long peerId = peers[i].m_uid;
                    if (shouldSendToPeer(peerId))
                    {
                        SendDisguiserSync(peerId, steamId, active);
                    }
                }
            }

            if (IsListenHost())
            {
                long hostPeerId = ZRoutedRpc.instance.GetServerPeerID();
                if (shouldSendToPeer(hostPeerId))
                {
                    SendDisguiserSync(hostPeerId, steamId, active);
                }
            }
        }

        public static void SendSyncDeployedObject(long peerId, int uid, string itemId, float x, float y, float z, int stateFlag)
        {
            var pkg = new ZPackage();
            pkg.Write(uid);
            pkg.Write(itemId ?? string.Empty);
            pkg.Write(x);
            pkg.Write(y);
            pkg.Write(z);
            pkg.Write(stateFlag);
            SendToPeer(peerId, TttRpcNames.SyncDeployedObject, pkg);
        }

        public static void SendSyncDeployedObjectAll(int uid, string itemId, float x, float y, float z, int stateFlag)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            string normalizedItemId = itemId ?? string.Empty;
            List<ZNetPeer> peers = ZNet.instance.GetPeers();
            if (peers != null)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    SendSyncDeployedObject(peers[i].m_uid, uid, normalizedItemId, x, y, z, stateFlag);
                }
            }

            if (IsListenHost())
            {
                OnSyncDeployedObjectReceived?.Invoke(uid, normalizedItemId, x, y, z, stateFlag);
            }
        }

        public static void SendArenaSync(long peerId, ArenaSyncPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            var pkg = new ZPackage();
            pkg.Write(pkt.ArenaName ?? string.Empty);
            pkg.Write(pkt.CenterX);
            pkg.Write(pkt.ElevationY);
            pkg.Write(pkt.CenterZ);
            pkg.Write(pkt.RoundOnArena);
            pkg.Write(pkt.MaxRoundsPerArena);
            pkg.Write((byte)pkt.ActiveMode);
            pkg.Write((ushort)pkt.ActiveMutators);
            pkg.Write(pkt.PresetLabel ?? "Classic");
            pkg.Write(pkt.BoundaryRadius);
            SendToPeer(peerId, TttRpcNames.ArenaSync, pkg);
        }

        public static void SendArenaSyncAll(ArenaSyncPacket pkt)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null || pkt == null)
            {
                return;
            }

            List<ZNetPeer> peers = ZNet.instance.GetPeers();
            if (peers != null)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    SendArenaSync(peers[i].m_uid, pkt);
                }
            }

            if (IsListenHost())
            {
                SendArenaSync(ZRoutedRpc.instance.GetServerPeerID(), pkt);
            }
        }

        public static void SendRosterSync(long peerId, IReadOnlyList<ScoreboardPlayerView> rows)
        {
            var pkg = new ZPackage();
            int count = ClampCount(rows?.Count ?? 0);
            pkg.Write(count);
            for (int i = 0; i < count; i++)
            {
                ScoreboardPlayerView r = rows![i];
                pkg.Write(r.SteamId);
                pkg.Write(r.Name ?? string.Empty);
                pkg.Write((byte)r.Status);
                pkg.Write((byte)r.RevealedRole);
                pkg.Write(r.Karma);
                pkg.Write(r.IsDetective);
            }

            SendToPeer(peerId, TttRpcNames.RosterSync, pkg);
        }

        public static void SendRadarPing(long peerId, IReadOnlyList<RadarBlipInfo> blips)
        {
            var pkg = new ZPackage();
            int count = ClampCount(blips?.Count ?? 0);
            pkg.Write(count);
            for (int i = 0; i < count; i++)
            {
                RadarBlipInfo b = blips![i];
                pkg.Write(b.X);
                pkg.Write(b.Y);
                pkg.Write(b.Z);
                pkg.Write(b.RoleHint);
            }

            SendToPeer(peerId, TttRpcNames.RadarPing, pkg);
        }

        public static void SendMapVoteOptions(long peerId, MapVoteStatePacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            var pkg = new ZPackage();
            string[] candidates = pkt.CandidateArenas ?? Array.Empty<string>();
            int candidateCount = ClampCount(candidates.Length);
            pkg.Write(candidateCount);
            for (int i = 0; i < candidateCount; i++)
            {
                pkg.Write(candidates[i] ?? string.Empty);
            }

            int[] votes = pkt.VoteCounts ?? Array.Empty<int>();
            int voteCount = ClampCount(votes.Length);
            pkg.Write(voteCount);
            for (int i = 0; i < voteCount; i++)
            {
                pkg.Write(votes[i]);
            }

            pkg.Write(pkt.WinningArena ?? string.Empty);
            SendToPeer(peerId, TttRpcNames.MapVoteOptions, pkg);
        }

        public static void SendMapVoteOptionsAll(MapVoteStatePacket pkt)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null || pkt == null)
            {
                return;
            }

            List<ZNetPeer> peers = ZNet.instance.GetPeers();
            if (peers != null)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    SendMapVoteOptions(peers[i].m_uid, pkt);
                }
            }

            if (IsListenHost())
            {
                SendMapVoteOptions(ZRoutedRpc.instance.GetServerPeerID(), pkt);
            }
        }

        public static void SendCorpseBurned(long peerId, int corpseUid)
        {
            var pkg = new ZPackage();
            pkg.Write(corpseUid);
            SendToPeer(peerId, TttRpcNames.CorpseBurned, pkg);
        }

        public static void SendCorpseBurnedAll(int corpseUid)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null)
            {
                return;
            }

            List<ZNetPeer> peers = ZNet.instance.GetPeers();
            if (peers != null)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    SendCorpseBurned(peers[i].m_uid, corpseUid);
                }
            }

            if (IsListenHost())
            {
                SendCorpseBurned(ZRoutedRpc.instance.GetServerPeerID(), corpseUid);
            }
        }

        /// <summary>
        /// Strictly unicast to individual Traitor peers ONLY — never broadcast to Innocents/Detectives.
        /// </summary>
        public static void SendTraitorHazardHints(long peerId, int[] trappedCorpseUids, int[] riggedWeaponUids)
        {
            var pkg = new ZPackage();
            int[] corpses = trappedCorpseUids ?? Array.Empty<int>();
            int corpseCount = ClampCount(corpses.Length);
            pkg.Write(corpseCount);
            for (int i = 0; i < corpseCount; i++)
            {
                pkg.Write(corpses[i]);
            }

            int[] weapons = riggedWeaponUids ?? Array.Empty<int>();
            int weaponCount = ClampCount(weapons.Length);
            pkg.Write(weaponCount);
            for (int i = 0; i < weaponCount; i++)
            {
                pkg.Write(weapons[i]);
            }

            SendToPeer(peerId, TttRpcNames.TraitorHazardHints, pkg);
        }

        public static void SendTeleportToSpawn(long peerId, float x, float y, float z, float yaw)
        {
            var pkg = new ZPackage();
            pkg.Write(x);
            pkg.Write(y);
            pkg.Write(z);
            pkg.Write(yaw);
            SendToPeer(peerId, TttRpcNames.TeleportToSpawn, pkg);
        }

        public static void SendPhantomHauntSync(long peerId, ulong[] hauntedSteamIds)
        {
            var pkg = new ZPackage();
            ulong[] ids = hauntedSteamIds ?? Array.Empty<ulong>();
            int count = ClampCount(ids.Length);
            pkg.Write(count);
            for (int i = 0; i < count; i++)
            {
                pkg.Write(ids[i]);
            }

            SendToPeer(peerId, TttRpcNames.PhantomHauntSync, pkg);
        }

        public static void SendPhantomHauntSyncAll(ulong[] hauntedSteamIds)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null)
            {
                return;
            }

            List<ZNetPeer> peers = ZNet.instance.GetPeers();
            if (peers != null)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    SendPhantomHauntSync(peers[i].m_uid, hauntedSteamIds);
                }
            }

            if (IsListenHost())
            {
                SendPhantomHauntSync(ZRoutedRpc.instance.GetServerPeerID(), hauntedSteamIds);
            }
        }

        public static void SendPhantomRevive(long peerId, float x, float y, float z, float hp)
        {
            var pkg = new ZPackage();
            pkg.Write(x);
            pkg.Write(y);
            pkg.Write(z);
            pkg.Write(hp);
            SendToPeer(peerId, TttRpcNames.PhantomRevive, pkg);
        }

        public static void SendArenaEditorSync(long peerId, ArenaEditorStatePacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            var pkg = new ZPackage();
            pkg.Write(pkt.Active);
            pkg.Write(pkt.ArenaName ?? string.Empty);
            pkg.Write(pkt.CenterX);
            pkg.Write(pkt.ElevationY);
            pkg.Write(pkt.CenterZ);
            pkg.Write(pkt.StatusMessage ?? string.Empty);
            SendToPeer(peerId, TttRpcNames.ArenaEditorSync, pkg);
        }

        public static void SendConfigSync(long peerId, TttConfigSnapshotPacket snapshot)
        {
            if (snapshot == null)
            {
                return;
            }

            var pkg = new ZPackage();
            pkg.Write(SerializeConfigSnapshot(snapshot));
            SendToPeer(peerId, TttRpcNames.ConfigSync, pkg);
        }

        public static void SendConfigSyncAll(TttConfigSnapshotPacket snapshot)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null || snapshot == null)
            {
                return;
            }

            List<ZNetPeer> peers = ZNet.instance.GetPeers();
            if (peers != null)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    SendConfigSync(peers[i].m_uid, snapshot);
                }
            }

            if (IsListenHost())
            {
                SendConfigSync(ZRoutedRpc.instance.GetServerPeerID(), snapshot);
            }
        }

        public static void SendMidRoundRespawn(long peerId, MidRoundRespawnPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            var pkg = new ZPackage();
            pkg.Write(pkt.X);
            pkg.Write(pkt.Y);
            pkg.Write(pkt.Z);
            pkg.Write(pkt.Yaw);
            pkg.Write(pkt.Hp);
            pkg.Write(pkt.ResetLoadout);
            pkg.Write(pkt.StarterWeaponPrefab ?? string.Empty);
            pkg.Write((byte)pkt.NewRole);
            SendToPeer(peerId, TttRpcNames.MidRoundRespawn, pkg);
        }

        public static void SendModeAuraSync(long peerId, ModeAuraSyncPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            var pkg = new ZPackage();
            ulong[] infected = pkt.InfectedSteamIds ?? Array.Empty<ulong>();
            int infectedCount = ClampCount(infected.Length);
            pkg.Write(infectedCount);
            for (int i = 0; i < infectedCount; i++)
            {
                pkg.Write(infected[i]);
            }

            ulong[] hunters = pkt.CloakedHunterSteamIds ?? Array.Empty<ulong>();
            int hunterCount = ClampCount(hunters.Length);
            pkg.Write(hunterCount);
            for (int i = 0; i < hunterCount; i++)
            {
                pkg.Write(hunters[i]);
            }

            SendToPeer(peerId, TttRpcNames.ModeAuraSync, pkg);
        }

        public static void SendModeAuraSyncAll(ModeAuraSyncPacket pkt)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null || pkt == null)
            {
                return;
            }

            List<ZNetPeer> peers = ZNet.instance.GetPeers();
            if (peers != null)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    SendModeAuraSync(peers[i].m_uid, pkt);
                }
            }

            if (IsListenHost())
            {
                SendModeAuraSync(ZRoutedRpc.instance.GetServerPeerID(), pkt);
            }
        }

        public static void SendShardProgress(long peerId, ShardProgressPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            var pkg = new ZPackage();
            pkg.Write(pkt.Collected);
            pkg.Write(pkt.Required);
            pkg.Write(pkt.BlindRemainingSeconds);
            SendToPeer(peerId, TttRpcNames.ShardProgress, pkg);
        }

        public static void SendRoundSummaryAll(RoundSummaryData summary)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || summary == null)
            {
                return;
            }

            byte[] compressed = CompressRoundSummary(summary);
            var pkg = new ZPackage();
            pkg.Write(compressed);

            if (_roundSummaryRpc != null)
            {
                List<ZNetPeer> peers = ZNet.instance.GetPeers();
                if (peers != null && peers.Count > 0)
                {
                    _roundSummaryRpc.SendPackage(peers, pkg);
                }
            }
            else if (ZRoutedRpc.instance != null)
            {
                List<ZNetPeer> peers = ZNet.instance.GetPeers();
                if (peers != null)
                {
                    for (int i = 0; i < peers.Count; i++)
                    {
                        SendToPeer(peers[i].m_uid, TttRpcNames.RoundSummary, new ZPackage(pkg.GetArray()));
                    }
                }
            }

            if (IsListenHost())
            {
                OnRoundSummaryReceived?.Invoke(summary);
            }
        }

        public static void SendBotSync(long peerId, IReadOnlyList<BotSyncEntry>? bots)
        {
            var pkg = new ZPackage();
            int count = ClampCount(bots?.Count ?? 0);
            pkg.Write(count);
            for (int i = 0; i < count; i++)
            {
                BotSyncEntry b = bots![i];
                pkg.Write(b.SteamId);
                pkg.Write(b.BotIndex);
                pkg.Write(b.Name ?? string.Empty);
                pkg.Write(b.PosX);
                pkg.Write(b.PosY);
                pkg.Write(b.PosZ);
                pkg.Write(b.Yaw);
                pkg.Write(b.IsMoving);
                pkg.Write(b.IsAlive);
                pkg.Write(b.WeaponPrefab ?? string.Empty);
                pkg.Write(b.IsCryoSlowed);
                pkg.Write(b.AttackPulse);
                pkg.Write(b.HurtPulse);
                pkg.Write(b.IsDraugrThrall);
                pkg.Write(b.EmoteCode);
                pkg.Write(b.HealthBracket);
            }

            SendToPeer(peerId, TttRpcNames.BotSync, pkg);
        }

        internal static byte[] SerializeBotSyncStream(IReadOnlyList<BotSyncEntry>? bots, bool includeHealthBracket = true)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
            {
                int count = ClampCount(bots?.Count ?? 0);
                w.Write(count);
                for (int i = 0; i < count; i++)
                {
                    BotSyncEntry b = bots![i];
                    w.Write(b.SteamId);
                    w.Write(b.BotIndex);
                    w.Write(b.Name ?? string.Empty);
                    w.Write(b.PosX);
                    w.Write(b.PosY);
                    w.Write(b.PosZ);
                    w.Write(b.Yaw);
                    w.Write(b.IsMoving);
                    w.Write(b.IsAlive);
                    w.Write(b.WeaponPrefab ?? string.Empty);
                    w.Write(b.IsCryoSlowed);
                    w.Write(b.AttackPulse);
                    w.Write(b.HurtPulse);
                    w.Write(b.IsDraugrThrall);
                    w.Write(b.EmoteCode);
                    if (includeHealthBracket)
                    {
                        w.Write(b.HealthBracket);
                    }
                }
            }

            return ms.ToArray();
        }

        internal static List<BotSyncEntry> DeserializeBotSyncStream(byte[]? payload)
        {
            var bots = new List<BotSyncEntry>();
            if (payload == null || payload.Length < 4)
            {
                return bots;
            }

            try
            {
                using var ms = new MemoryStream(payload, writable: false);
                using var r = new BinaryReader(ms, Encoding.UTF8);
                int count = ClampCount(r.ReadInt32());
                bots.Capacity = count;
                for (int i = 0; i < count; i++)
                {
                    if (ms.Position >= ms.Length)
                    {
                        break;
                    }

                    ulong steamId = r.ReadUInt64();
                    int botIndex = r.ReadInt32();
                    string name = ClampString(r.ReadString());
                    float posX = r.ReadSingle();
                    float posY = r.ReadSingle();
                    float posZ = r.ReadSingle();
                    float yaw = r.ReadSingle();
                    bool isMoving = r.ReadBoolean();
                    bool isAlive = r.ReadBoolean();
                    string weaponPrefab = ClampString(r.ReadString());
                    bool isCryoSlowed = r.ReadBoolean();
                    byte attackPulse = ms.Position < ms.Length ? r.ReadByte() : (byte)0;
                    byte hurtPulse = ms.Position < ms.Length ? r.ReadByte() : (byte)0;
                    bool isDraugrThrall = ms.Position < ms.Length && r.ReadBoolean();
                    byte emoteCode = ms.Position < ms.Length ? r.ReadByte() : (byte)0;
                    byte healthBracket = ms.Position < ms.Length ? r.ReadByte() : (byte)0;

                    if (!IsValidCoordinate(posX) || !IsValidCoordinate(posY) ||
                        !IsValidCoordinate(posZ) || !IsValidCoordinate(yaw))
                    {
                        continue;
                    }

                    bots.Add(new BotSyncEntry
                    {
                        SteamId = steamId,
                        BotIndex = botIndex,
                        Name = name,
                        PosX = posX,
                        PosY = posY,
                        PosZ = posZ,
                        Yaw = yaw,
                        IsMoving = isMoving,
                        IsAlive = isAlive,
                        WeaponPrefab = weaponPrefab,
                        IsCryoSlowed = isCryoSlowed,
                        AttackPulse = attackPulse,
                        HurtPulse = hurtPulse,
                        IsDraugrThrall = isDraugrThrall,
                        EmoteCode = emoteCode,
                        HealthBracket = healthBracket
                    });
                }
            }
            catch (Exception)
            {
                // Malformed or truncated packet safely stops decoding without crashing.
            }

            return bots;
        }

        public static void SendBotSyncAll(IReadOnlyList<BotSyncEntry>? bots)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null)
            {
                return;
            }

            List<ZNetPeer> peers = ZNet.instance.GetPeers();
            if (peers != null)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    SendBotSync(peers[i].m_uid, bots);
                }
            }

            if (IsListenHost())
            {
                SendBotSync(ZRoutedRpc.instance.GetServerPeerID(), bots);
            }
        }

        public static void SendQuickCalloutToPeer(long peerId, QuickCalloutPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            var pkg = new ZPackage();
            pkg.Write(pkt.SenderSteamId);
            pkg.Write(pkt.SenderName ?? string.Empty);
            pkg.Write(pkt.CalloutId);
            pkg.Write(pkt.TargetName ?? string.Empty);
            pkg.Write(pkt.FormattedMessage ?? string.Empty);
            pkg.Write(pkt.PosX);
            pkg.Write(pkt.PosY);
            pkg.Write(pkt.PosZ);
            pkg.Write(pkt.IsTeamRadio);
            SendToPeer(peerId, TttRpcNames.ReceiveQuickCallout, pkg);
        }

        public static void SendStripWeaponToPeer(long peerId, string prefabName)
        {
            var pkg = new ZPackage();
            pkg.Write(prefabName ?? string.Empty);
            SendToPeer(peerId, TttRpcNames.StripWeapon, pkg);
        }

        public static void SendSabotageSync(long peerId, SabotageSyncPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            var pkg = new ZPackage();
            pkg.Write(pkt.EclipseActive);
            pkg.Write(pkt.RemainingSeconds);
            pkg.Write(pkt.TriggeredByLabel ?? string.Empty);
            pkg.Write(pkt.CinderStormActive);
            pkg.Write(pkt.CinderStormRemainingSeconds);
            pkg.Write(pkt.RavenFogActive);
            pkg.Write(pkt.RavenFogRemainingSeconds);
            SendToPeer(peerId, TttRpcNames.SabotageSync, pkg);
        }

        public static void BroadcastSabotageSync(SabotageSyncPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            SendSabotageSync(ZRoutedRpc.Everybody, pkt);
        }

        /// <summary>
        /// Strictly unicast to individual Medium peers ONLY — never broadcast to other roles.
        /// </summary>
        public static void SendSpiritEcho(long peerId, IReadOnlyList<SpiritEchoEntry> entries)
        {
            var pkg = new ZPackage();
            int count = ClampCount(entries?.Count ?? 0);
            pkg.Write(count);
            for (int i = 0; i < count; i++)
            {
                SpiritEchoEntry e = entries![i];
                pkg.Write(e.CorpseUid);
                pkg.Write(e.X);
                pkg.Write(e.Y);
                pkg.Write(e.Z);
                pkg.Write(e.NearbyLivingWitnessCount);
            }

            SendToPeer(peerId, TttRpcNames.SpiritEcho, pkg);
        }

        public static void SendWardPing(long peerId, WardPingPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            var pkg = new ZPackage();
            pkg.Write(pkt.WardUid);
            pkg.Write(pkt.X);
            pkg.Write(pkt.Y);
            pkg.Write(pkt.Z);
            pkg.Write(pkt.Reason ?? string.Empty);
            SendToPeer(peerId, TttRpcNames.WardPing, pkg);
        }

        public static void SendRavenScoutSync(
            long peerId,
            bool active,
            float anchorX,
            float anchorY,
            float anchorZ,
            float durationSeconds)
        {
            var pkg = new ZPackage();
            pkg.Write(active);
            pkg.Write(anchorX);
            pkg.Write(anchorY);
            pkg.Write(anchorZ);
            pkg.Write(durationSeconds);
            SendToPeer(peerId, TttRpcNames.RavenScoutSync, pkg);
        }

        public static void SendBalanceSync(long peerId, byte[] compressedBytes)
        {
            if (compressedBytes == null || compressedBytes.Length == 0)
            {
                return;
            }

            var pkg = new ZPackage();
            pkg.Write(compressedBytes);
            SendToPeer(peerId, TttRpcNames.BalanceSync, pkg);
        }

        public static void BroadcastBalanceSync(byte[] compressedBytes)
        {
            if (compressedBytes == null || compressedBytes.Length == 0)
            {
                return;
            }

            SendBalanceSync(ZRoutedRpc.Everybody, compressedBytes);
        }

        // ------------------------------------------------------------------
        // Client -> Server Typed Senders
        // ------------------------------------------------------------------

        public static void SendSearchCorpse(int corpseUid, bool covert)
        {
            var pkg = new ZPackage();
            pkg.Write(corpseUid);
            pkg.Write(covert);
            SendToServer(TttRpcNames.SearchCorpse, pkg);
        }

        public static void SendSampleDna(int corpseUid)
        {
            var pkg = new ZPackage();
            pkg.Write(corpseUid);
            SendToServer(TttRpcNames.SampleDna, pkg);
        }

        public static void SendShopPurchase(string itemId)
        {
            var pkg = new ZPackage();
            pkg.Write(itemId ?? string.Empty);
            SendToServer(TttRpcNames.ShopPurchase, pkg);
        }

        public static void SendActivateTraitorButton(int buttonId)
        {
            var pkg = new ZPackage();
            pkg.Write(buttonId);
            SendToServer(TttRpcNames.ActivateTraitorButton, pkg);
        }

        public static void SendClientChat(ChatChannel channel, string message)
        {
            var pkg = new ZPackage();
            pkg.Write((byte)channel);
            pkg.Write(message ?? string.Empty);
            SendToServer(TttRpcNames.ClientChat, pkg);
        }

        public static void SendActivateTester(string testerId)
        {
            var pkg = new ZPackage();
            pkg.Write(testerId ?? string.Empty);
            SendToServer(TttRpcNames.ActivateTester, pkg);
        }

        public static void SendToggleDisguiser()
        {
            SendToServer(TttRpcNames.ToggleDisguiser, new ZPackage());
        }

        public static void SendDefuseC4(int c4Uid)
        {
            SendDefuseC4(c4Uid, -1);
        }

        public static void SendDefuseC4(int c4Uid, int wireIndex)
        {
            var pkg = new ZPackage();
            pkg.Write(c4Uid);
            pkg.Write(wireIndex);
            SendToServer(TttRpcNames.DefuseC4, pkg);
        }

        public static void SendHealStationUse(int stationUid)
        {
            var pkg = new ZPackage();
            pkg.Write(stationUid);
            SendToServer(TttRpcNames.HealStationUse, pkg);
        }

        public static void SendDeployShopObject(string itemId, float x, float y, float z)
        {
            var pkg = new ZPackage();
            pkg.Write(itemId ?? string.Empty);
            pkg.Write(x);
            pkg.Write(y);
            pkg.Write(z);
            SendToServer(TttRpcNames.DeployShopObject, pkg);
        }

        public static void SendCastMapVote(int optionIndex)
        {
            var pkg = new ZPackage();
            pkg.Write(optionIndex);
            SendToServer(TttRpcNames.CastMapVote, pkg);
        }

        public static void SendClientReportDeath(string cause)
        {
            var pkg = new ZPackage();
            pkg.Write(cause ?? string.Empty);
            SendToServer(TttRpcNames.ClientReportDeath, pkg);
        }

        public static void SendCorpseTactical(CorpseTacticalAction action, int corpseUid, float x, float y, float z)
        {
            var pkg = new ZPackage();
            pkg.Write((byte)action);
            pkg.Write(corpseUid);
            pkg.Write(x);
            pkg.Write(y);
            pkg.Write(z);
            SendToServer(TttRpcNames.CorpseTactical, pkg);
        }

        public static void SendSpecialGadget(SpecialGadgetEvent evt, ulong targetSteamId, float x, float y, float z)
        {
            var pkg = new ZPackage();
            pkg.Write((byte)evt);
            pkg.Write(targetSteamId);
            pkg.Write(x);
            pkg.Write(y);
            pkg.Write(z);
            SendToServer(TttRpcNames.SpecialGadget, pkg);
        }

        public static void SendFireBombDeploy(float x, float y, float z)
        {
            var pkg = new ZPackage();
            pkg.Write(x);
            pkg.Write(y);
            pkg.Write(z);
            SendToServer(TttRpcNames.FireBombDeploy, pkg);
        }

        public static void SendAdminCommand(
            AdminCommandType cmd,
            string arg1,
            string arg2,
            float x,
            float y,
            float z,
            float yaw)
        {
            var pkg = new ZPackage();
            pkg.Write((byte)cmd);
            pkg.Write(arg1 ?? string.Empty);
            pkg.Write(arg2 ?? string.Empty);
            pkg.Write(x);
            pkg.Write(y);
            pkg.Write(z);
            pkg.Write(yaw);
            SendToServer(TttRpcNames.AdminCommand, pkg);
        }

        public static void SendMisfirePickupClaim(uint zdoUserId, uint zdoId)
        {
            var pkg = new ZPackage();
            pkg.Write(zdoUserId);
            pkg.Write(zdoId);
            SendToServer(TttRpcNames.MisfirePickupClaim, pkg);
        }

        public static void SendBotHitToServer(BotHitRequestPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            var pkg = new ZPackage();
            pkg.Write(pkt.BotSteamId);
            pkg.Write(pkt.RawDamage);
            pkg.Write(pkt.IsRanged);
            pkg.Write(pkt.OriginX);
            pkg.Write(pkt.OriginY);
            pkg.Write(pkt.OriginZ);
            pkg.Write(pkt.DirX);
            pkg.Write(pkt.DirY);
            pkg.Write(pkt.DirZ);
            pkg.Write(pkt.HitX);
            pkg.Write(pkt.HitY);
            pkg.Write(pkt.HitZ);
            pkg.Write(pkt.WeaponName ?? string.Empty);
            SendToServer(TttRpcNames.BotHit, pkg);
        }

        public static void SendQuickCalloutToServer(int calloutId, string targetName, bool isTeamRadio)
        {
            var pkg = new ZPackage();
            pkg.Write(calloutId);
            pkg.Write(targetName ?? string.Empty);
            pkg.Write(isTeamRadio);
            SendToServer(TttRpcNames.QuickCallout, pkg);
        }

        public static void SendModeVoteToServer(int optionIndex)
        {
            var pkg = new ZPackage();
            pkg.Write(optionIndex);
            SendToServer(TttRpcNames.ModeVote, pkg);
        }

        public static void SendWeaponPickupToServer(string prefabName)
        {
            var pkg = new ZPackage();
            pkg.Write(prefabName ?? string.Empty);
            SendToServer(TttRpcNames.WeaponPickup, pkg);
        }

        // ------------------------------------------------------------------
        // Client-Side Handlers (ALL enforce GetServerPeerID() check on line 1)
        // ------------------------------------------------------------------

        private static void HandleAssignRole(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int roundId = pkg.ReadInt();
                var role = (TttRole)pkg.ReadByte();
                int credits = pkg.ReadInt();

                int traitorCount = ClampCount(pkg.ReadInt());
                var traitors = new ulong[traitorCount];
                for (int i = 0; i < traitorCount; i++)
                {
                    traitors[i] = pkg.ReadULong();
                }

                int detCount = ClampCount(pkg.ReadInt());
                var detectives = new ulong[detCount];
                for (int i = 0; i < detCount; i++)
                {
                    detectives[i] = pkg.ReadULong();
                }

                bool hasGlitchWarning = pkg.GetPos() < pkg.Size() ? pkg.ReadBool() : false;

                OnRoleAssigned?.Invoke(new RoleAssignmentPacket
                {
                    RoundId = roundId,
                    Role = role,
                    Credits = credits,
                    FellowTraitorSteamIds = traitors,
                    DetectiveSteamIds = detectives,
                    HasGlitchWarning = hasGlitchWarning
                });
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleRoundState(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                var pkt = new RoundStatePacket
                {
                    RoundId = pkg.ReadInt(),
                    Phase = (RoundPhase)pkg.ReadByte(),
                    RemainingSeconds = pkg.ReadSingle(),
                    IsHaste = pkg.ReadBool(),
                    HasteAddedSeconds = pkg.ReadSingle(),
                    LocalIsDead = pkg.ReadBool(),
                    ActiveMode = pkg.GetPos() < pkg.Size() ? (TttGameMode)pkg.ReadByte() : TttGameMode.ClassicTtt,
                    ActiveMutators = pkg.GetPos() < pkg.Size() ? (RoundMutator)pkg.ReadUShort() : RoundMutator.None
                };

                OnRoundStateReceived?.Invoke(pkt);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleCreditUpdate(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int credits = pkg.ReadInt();
                string reason = ClampString(pkg.ReadString());
                OnCreditsUpdated?.Invoke(credits, reason);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleEnterSpectator(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                float deathX = pkg.ReadSingle();
                float deathY = pkg.ReadSingle();
                float deathZ = pkg.ReadSingle();
                float rotY = pkg.ReadSingle();
                float holdX = pkg.ReadSingle();
                float holdY = pkg.ReadSingle();
                float holdZ = pkg.ReadSingle();
                OnEnterSpectatorReceived?.Invoke(deathX, deathY, deathZ, rotY, holdX, holdY, holdZ);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleSpectatorTargets(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int count = ClampCount(pkg.ReadInt());
                var list = new List<SpectatorTargetInfo>(count);
                for (int i = 0; i < count; i++)
                {
                    list.Add(new SpectatorTargetInfo
                    {
                        SteamId = pkg.ReadULong(),
                        Name = ClampString(pkg.ReadString()),
                        PosX = pkg.ReadSingle(),
                        PosY = pkg.ReadSingle(),
                        PosZ = pkg.ReadSingle(),
                        HealthBracket = (HealthBracket)pkg.ReadByte(),
                        KnownRole = (TttRole)pkg.ReadByte()
                    });
                }

                OnSpectatorTargetsReceived?.Invoke(list);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleOpenCorpseUi(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int corpseUid = pkg.ReadInt();
                bool isPublicConfirm = pkg.ReadBool();
                string victimName = ClampString(pkg.ReadString());
                var victimRole = (TttRole)pkg.ReadByte();
                string weaponName = ClampString(pkg.ReadString());
                float timeSinceDeath = pkg.ReadSingle();
                bool hasDna = pkg.ReadBool();
                float dnaRemainingSec = pkg.ReadSingle();
                string lastWords = ClampString(pkg.ReadString());
                int nearbyWitnesses = pkg.GetPos() < pkg.Size() ? pkg.ReadInt() : -1;

                var meta = new CorpseMetadata
                {
                    CorpseUid = corpseUid,
                    VictimName = victimName,
                    VictimRole = victimRole,
                    WeaponName = weaponName,
                    TimeSinceDeathSeconds = timeSinceDeath,
                    LastWords = lastWords,
                    IsPubliclyConfirmed = isPublicConfirm,
                    NearbyLivingWitnessCountAtDeath = nearbyWitnesses
                };

                OnOpenCorpseUiReceived?.Invoke(meta, isPublicConfirm, hasDna, dnaRemainingSec);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleDnaPing(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                float x = pkg.ReadSingle();
                float y = pkg.ReadSingle();
                float z = pkg.ReadSingle();
                float remainingSec = pkg.ReadSingle();
                bool expired = pkg.ReadBool();
                OnDnaPingReceived?.Invoke(x, y, z, remainingSec, expired);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleTraitorButtons(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int count = ClampCount(pkg.ReadInt());
                var list = new List<TraitorButtonClientView>(count);
                for (int i = 0; i < count; i++)
                {
                    list.Add(new TraitorButtonClientView
                    {
                        ButtonId = pkg.ReadInt(),
                        Label = ClampString(pkg.ReadString()),
                        PosX = pkg.ReadSingle(),
                        PosY = pkg.ReadSingle(),
                        PosZ = pkg.ReadSingle(),
                        CooldownRemaining = pkg.ReadSingle(),
                        Usable = pkg.ReadBool()
                    });
                }

                OnTraitorButtonsReceived?.Invoke(list);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleVoiceAuth(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                ushort udpPort = pkg.ReadUShort();
                ulong token = pkg.ReadULong();
                uint speakerId = pkg.ReadUInt();
                string advertisedHost = pkg.GetPos() < pkg.Size() ? ClampString(pkg.ReadString()) : string.Empty;
                OnVoiceAuthReceived?.Invoke(udpPort, token, speakerId);
                OnVoiceAuthWithHostReceived?.Invoke(udpPort, token, speakerId, advertisedHost);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleReceiveChat(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                var channel = (ChatChannel)pkg.ReadByte();
                string senderName = ClampString(pkg.ReadString());
                byte senderTag = pkg.ReadByte();
                string message = ClampString(pkg.ReadString());
                OnChatReceived?.Invoke(channel, senderName, senderTag, message);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleTesterResult(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                string testerId = ClampString(pkg.ReadString());
                bool isTraitor = pkg.ReadBool();
                OnTesterResultReceived?.Invoke(testerId, isTraitor);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleGrantShopItem(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                string prefabName = ClampString(pkg.ReadString());
                OnGrantShopItemReceived?.Invoke(prefabName);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleVoiceDirectory(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int count = ClampCount(pkg.ReadInt());
                var entries = new List<(uint SpeakerId, ulong SteamId)>(count);
                for (int i = 0; i < count; i++)
                {
                    uint speakerId = pkg.ReadUInt();
                    ulong steamId = pkg.ReadULong();
                    entries.Add((speakerId, steamId));
                }

                OnVoiceDirectoryReceived?.Invoke(entries);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleDisguiserSync(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                ulong steamId = pkg.ReadULong();
                bool active = pkg.ReadBool();
                OnDisguiserSyncReceived?.Invoke(steamId, active);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleSyncDeployedObject(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int uid = pkg.ReadInt();
                string itemId = ClampString(pkg.ReadString());
                float x = pkg.ReadSingle();
                float y = pkg.ReadSingle();
                float z = pkg.ReadSingle();
                int stateFlag = pkg.ReadInt();
                OnSyncDeployedObjectReceived?.Invoke(uid, itemId, x, y, z, stateFlag);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleArenaSync(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                var pkt = new ArenaSyncPacket
                {
                    ArenaName = ClampString(pkg.ReadString()),
                    CenterX = pkg.ReadSingle(),
                    ElevationY = pkg.ReadSingle(),
                    CenterZ = pkg.ReadSingle(),
                    RoundOnArena = pkg.ReadInt(),
                    MaxRoundsPerArena = pkg.ReadInt(),
                    ActiveMode = pkg.GetPos() < pkg.Size() ? (TttGameMode)pkg.ReadByte() : TttGameMode.ClassicTtt,
                    ActiveMutators = pkg.GetPos() < pkg.Size() ? (RoundMutator)pkg.ReadUShort() : RoundMutator.None,
                    PresetLabel = pkg.GetPos() < pkg.Size() ? ClampString(pkg.ReadString()) : "Classic",
                    BoundaryRadius = pkg.GetPos() < pkg.Size() ? pkg.ReadSingle() : 0f
                };
                OnArenaSyncReceived?.Invoke(pkt);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleRosterSync(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int count = ClampCount(pkg.ReadInt());
                var rows = new List<ScoreboardPlayerView>(count);
                for (int i = 0; i < count; i++)
                {
                    rows.Add(new ScoreboardPlayerView
                    {
                        SteamId = pkg.ReadULong(),
                        Name = ClampString(pkg.ReadString()),
                        Status = (PlayerLifeStatus)pkg.ReadByte(),
                        RevealedRole = (TttRole)pkg.ReadByte(),
                        Karma = pkg.ReadInt(),
                        IsDetective = pkg.ReadBool()
                    });
                }

                OnRosterSyncReceived?.Invoke(rows);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleRadarPing(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int count = ClampCount(pkg.ReadInt());
                var blips = new List<RadarBlipInfo>(count);
                for (int i = 0; i < count; i++)
                {
                    blips.Add(new RadarBlipInfo
                    {
                        X = pkg.ReadSingle(),
                        Y = pkg.ReadSingle(),
                        Z = pkg.ReadSingle(),
                        RoleHint = pkg.ReadByte()
                    });
                }

                OnRadarPingReceived?.Invoke(blips);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleMapVoteOptions(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int candidateCount = ClampCount(pkg.ReadInt());
                var candidates = new string[candidateCount];
                for (int i = 0; i < candidateCount; i++)
                {
                    candidates[i] = ClampString(pkg.ReadString());
                }

                int voteCount = ClampCount(pkg.ReadInt());
                var votes = new int[voteCount];
                for (int i = 0; i < voteCount; i++)
                {
                    votes[i] = pkg.ReadInt();
                }

                string winningArena = ClampString(pkg.ReadString());
                OnMapVoteOptionsReceived?.Invoke(new MapVoteStatePacket
                {
                    CandidateArenas = candidates,
                    VoteCounts = votes,
                    WinningArena = winningArena
                });
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleCorpseBurned(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int corpseUid = pkg.ReadInt();
                OnCorpseBurnedReceived?.Invoke(corpseUid);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleTraitorHazardHints(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int corpseCount = ClampCount(pkg.ReadInt());
                var trappedCorpseUids = new int[corpseCount];
                for (int i = 0; i < corpseCount; i++)
                {
                    trappedCorpseUids[i] = pkg.ReadInt();
                }

                int weaponCount = ClampCount(pkg.ReadInt());
                var riggedWeaponUids = new int[weaponCount];
                for (int i = 0; i < weaponCount; i++)
                {
                    riggedWeaponUids[i] = pkg.ReadInt();
                }

                OnTraitorHazardHintsReceived?.Invoke(trappedCorpseUids, riggedWeaponUids);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleTeleportToSpawn(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                float x = pkg.ReadSingle();
                float y = pkg.ReadSingle();
                float z = pkg.ReadSingle();
                float yaw = pkg.ReadSingle();
                if (!IsValidCoordinate(x) || !IsValidCoordinate(y) || !IsValidCoordinate(z) || !IsValidCoordinate(yaw))
                {
                    return;
                }

                OnTeleportToSpawnReceived?.Invoke(x, y, z, yaw);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandlePhantomHauntSync(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int count = ClampCount(pkg.ReadInt());
                var ids = new ulong[count];
                for (int i = 0; i < count; i++)
                {
                    ids[i] = pkg.ReadULong();
                }

                OnPhantomHauntSyncReceived?.Invoke(ids);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandlePhantomRevive(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                float x = pkg.ReadSingle();
                float y = pkg.ReadSingle();
                float z = pkg.ReadSingle();
                float hp = pkg.ReadSingle();
                if (!IsValidCoordinate(x) || !IsValidCoordinate(y) || !IsValidCoordinate(z) || !IsValidCoordinate(hp))
                {
                    return;
                }

                OnPhantomReviveReceived?.Invoke(x, y, z, hp);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleArenaEditorSync(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                bool active = pkg.ReadBool();
                string arenaName = ClampString(pkg.ReadString());
                float centerX = pkg.ReadSingle();
                float elevationY = pkg.ReadSingle();
                float centerZ = pkg.ReadSingle();
                string statusMessage = ClampString(pkg.ReadString());
                if (!IsValidCoordinate(centerX) || !IsValidCoordinate(elevationY) || !IsValidCoordinate(centerZ))
                {
                    return;
                }

                OnArenaEditorSyncReceived?.Invoke(new ArenaEditorStatePacket
                {
                    Active = active,
                    ArenaName = arenaName,
                    CenterX = centerX,
                    ElevationY = elevationY,
                    CenterZ = centerZ,
                    StatusMessage = statusMessage
                });
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleConfigSync(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                byte[] payload = pkg.ReadByteArray();
                TttConfigSnapshotPacket snapshot = DeserializeConfigSnapshot(payload);
                OnConfigSyncReceived?.Invoke(snapshot);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleMidRoundRespawn(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                float x = pkg.ReadSingle();
                float y = pkg.ReadSingle();
                float z = pkg.ReadSingle();
                float yaw = pkg.ReadSingle();
                float hp = pkg.ReadSingle();
                bool resetLoadout = pkg.ReadBool();
                string starterWeaponPrefab = ClampString(pkg.ReadString());
                var newRole = (TttRole)pkg.ReadByte();
                if (!IsValidCoordinate(x) || !IsValidCoordinate(y) || !IsValidCoordinate(z) ||
                    !IsValidCoordinate(yaw) || !IsValidCoordinate(hp))
                {
                    return;
                }

                OnMidRoundRespawnReceived?.Invoke(new MidRoundRespawnPacket
                {
                    X = x,
                    Y = y,
                    Z = z,
                    Yaw = yaw,
                    Hp = hp,
                    ResetLoadout = resetLoadout,
                    StarterWeaponPrefab = starterWeaponPrefab,
                    NewRole = newRole
                });
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleModeAuraSync(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int infectedCount = ClampCount(pkg.ReadInt());
                var infected = new ulong[infectedCount];
                for (int i = 0; i < infectedCount; i++)
                {
                    infected[i] = pkg.ReadULong();
                }

                int hunterCount = ClampCount(pkg.ReadInt());
                var hunters = new ulong[hunterCount];
                for (int i = 0; i < hunterCount; i++)
                {
                    hunters[i] = pkg.ReadULong();
                }

                OnModeAuraSyncReceived?.Invoke(new ModeAuraSyncPacket
                {
                    InfectedSteamIds = infected,
                    CloakedHunterSteamIds = hunters
                });
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleShardProgress(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int collected = pkg.ReadInt();
                int required = pkg.ReadInt();
                float blindRemainingSeconds = pkg.ReadSingle();
                if (!IsValidCoordinate(blindRemainingSeconds))
                {
                    return;
                }

                OnShardProgressReceived?.Invoke(new ShardProgressPacket
                {
                    Collected = collected,
                    Required = required,
                    BlindRemainingSeconds = blindRemainingSeconds
                });
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleClientBotSync(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                int count = ClampCount(pkg.ReadInt());
                var bots = new List<BotSyncEntry>(count);
                for (int i = 0; i < count; i++)
                {
                    ulong steamId = pkg.ReadULong();
                    int botIndex = pkg.ReadInt();
                    string name = ClampString(pkg.ReadString());
                    float posX = pkg.ReadSingle();
                    float posY = pkg.ReadSingle();
                    float posZ = pkg.ReadSingle();
                    float yaw = pkg.ReadSingle();
                    bool isMoving = pkg.ReadBool();
                    bool isAlive = pkg.ReadBool();
                    string weaponPrefab = ClampString(pkg.ReadString());
                    bool isCryoSlowed = pkg.ReadBool();
                    byte attackPulse = pkg.GetPos() < pkg.Size() ? pkg.ReadByte() : (byte)0;
                    byte hurtPulse = pkg.GetPos() < pkg.Size() ? pkg.ReadByte() : (byte)0;
                    bool isDraugrThrall = pkg.GetPos() < pkg.Size() && pkg.ReadBool();
                    byte emoteCode = pkg.GetPos() < pkg.Size() ? pkg.ReadByte() : (byte)0;
                    byte healthBracket = pkg.GetPos() < pkg.Size() ? pkg.ReadByte() : (byte)0;
                    if (!IsValidCoordinate(posX) || !IsValidCoordinate(posY) ||
                        !IsValidCoordinate(posZ) || !IsValidCoordinate(yaw))
                    {
                        continue;
                    }

                    bots.Add(new BotSyncEntry
                    {
                        SteamId = steamId,
                        BotIndex = botIndex,
                        Name = name,
                        PosX = posX,
                        PosY = posY,
                        PosZ = posZ,
                        Yaw = yaw,
                        IsMoving = isMoving,
                        IsAlive = isAlive,
                        WeaponPrefab = weaponPrefab,
                        IsCryoSlowed = isCryoSlowed,
                        AttackPulse = attackPulse,
                        HurtPulse = hurtPulse,
                        IsDraugrThrall = isDraugrThrall,
                        EmoteCode = emoteCode,
                        HealthBracket = healthBracket
                    });
                }

                OnBotSyncReceived?.Invoke(bots);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleClientQuickCallout(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                ulong senderSteamId = pkg.ReadULong();
                string senderName = ClampString(pkg.ReadString());
                int calloutId = pkg.ReadInt();
                string targetName = ClampString(pkg.ReadString());
                string formattedMessage = ClampString(pkg.ReadString());
                float posX = pkg.ReadSingle();
                float posY = pkg.ReadSingle();
                float posZ = pkg.ReadSingle();
                bool isTeamRadio = pkg.ReadBool();
                if (!IsValidCoordinate(posX) || !IsValidCoordinate(posY) || !IsValidCoordinate(posZ))
                {
                    return;
                }

                OnQuickCalloutReceived?.Invoke(new QuickCalloutPacket
                {
                    SenderSteamId = senderSteamId,
                    SenderName = senderName,
                    CalloutId = calloutId,
                    TargetName = targetName,
                    FormattedMessage = formattedMessage,
                    PosX = posX,
                    PosY = posY,
                    PosZ = posZ,
                    IsTeamRadio = isTeamRadio
                });
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleClientStripWeapon(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                string prefabName = ClampString(pkg.ReadString());
                OnStripWeaponReceived?.Invoke(prefabName);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleClientSabotageSync(long sender, ZPackage pkg)
        {
            if (!IsFromServer(sender)) return;
            if (pkg == null) return;

            try
            {
                bool eclipseActive = pkg.ReadBool();
                float remainingSeconds = pkg.ReadSingle();
                string triggeredByLabel = ClampString(pkg.ReadString());
                bool cinderStormActive = pkg.GetPos() < pkg.Size() && pkg.ReadBool();
                float cinderStormRemainingSeconds = pkg.GetPos() < pkg.Size() ? pkg.ReadSingle() : 0f;
                bool ravenFogActive = pkg.GetPos() < pkg.Size() && pkg.ReadBool();
                float ravenFogRemainingSeconds = pkg.GetPos() < pkg.Size() ? pkg.ReadSingle() : 0f;
                if (!IsValidCoordinate(remainingSeconds) ||
                    !IsValidCoordinate(cinderStormRemainingSeconds) ||
                    !IsValidCoordinate(ravenFogRemainingSeconds))
                {
                    return;
                }

                OnSabotageSyncReceived?.Invoke(new SabotageSyncPacket
                {
                    EclipseActive = eclipseActive,
                    RemainingSeconds = remainingSeconds,
                    TriggeredByLabel = triggeredByLabel,
                    CinderStormActive = cinderStormActive,
                    CinderStormRemainingSeconds = cinderStormRemainingSeconds,
                    RavenFogActive = ravenFogActive,
                    RavenFogRemainingSeconds = ravenFogRemainingSeconds
                });
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleClientSpiritEcho(long sender, ZPackage pkg)
        {
            if (!IsFromServer(sender)) return;
            if (pkg == null) return;

            try
            {
                int count = ClampCount(pkg.ReadInt());
                var entries = new List<SpiritEchoEntry>(count);
                for (int i = 0; i < count; i++)
                {
                    int corpseUid = pkg.ReadInt();
                    float x = pkg.ReadSingle();
                    float y = pkg.ReadSingle();
                    float z = pkg.ReadSingle();
                    int witnessCount = pkg.ReadInt();
                    if (!IsValidCoordinate(x) || !IsValidCoordinate(y) || !IsValidCoordinate(z))
                    {
                        continue;
                    }

                    entries.Add(new SpiritEchoEntry
                    {
                        CorpseUid = corpseUid,
                        X = x,
                        Y = y,
                        Z = z,
                        NearbyLivingWitnessCount = witnessCount
                    });
                }

                OnSpiritEchoReceived?.Invoke(entries);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleClientWardPing(long sender, ZPackage pkg)
        {
            if (!IsFromServer(sender)) return;
            if (pkg == null) return;

            try
            {
                int wardUid = pkg.ReadInt();
                float x = pkg.ReadSingle();
                float y = pkg.ReadSingle();
                float z = pkg.ReadSingle();
                string reason = pkg.GetPos() < pkg.Size() ? ClampString(pkg.ReadString()) : string.Empty;
                if (!IsValidCoordinate(x) || !IsValidCoordinate(y) || !IsValidCoordinate(z))
                {
                    return;
                }

                OnWardPingReceived?.Invoke(new WardPingPacket
                {
                    WardUid = wardUid,
                    X = x,
                    Y = y,
                    Z = z,
                    Reason = reason
                });
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleClientRavenScoutSync(long sender, ZPackage pkg)
        {
            if (!IsFromServer(sender)) return;
            if (pkg == null) return;

            try
            {
                bool active = pkg.ReadBool();
                float anchorX = pkg.ReadSingle();
                float anchorY = pkg.ReadSingle();
                float anchorZ = pkg.ReadSingle();
                float durationSeconds = pkg.ReadSingle();
                if (!IsValidCoordinate(anchorX) || !IsValidCoordinate(anchorY) ||
                    !IsValidCoordinate(anchorZ) || !IsValidCoordinate(durationSeconds))
                {
                    return;
                }

                OnRavenScoutSyncReceived?.Invoke(active, anchorX, anchorY, anchorZ, durationSeconds);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleClientBalanceSync(long sender, ZPackage pkg)
        {
            if (!IsFromServer(sender)) return;
            if (pkg == null) return;

            try
            {
                byte[] compressedBytes = pkg.ReadByteArray();
                if (compressedBytes == null || compressedBytes.Length == 0 || compressedBytes.Length > 262144)
                {
                    return;
                }

                OnBalanceSyncReceived?.Invoke(compressedBytes);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleRoundSummaryFallback(long sender, ZPackage pkg)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
            if (pkg == null) return;

            try
            {
                byte[] compressed = pkg.ReadByteArray();
                RoundSummaryData summary = DecompressRoundSummary(compressed);
                OnRoundSummaryReceived?.Invoke(summary);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static IEnumerator OnRoundSummaryServerReceive(long sender, ZPackage package)
        {
            yield break;
        }

        private static IEnumerator OnRoundSummaryClientReceive(long sender, ZPackage package)
        {
            if (sender != ZRoutedRpc.instance.GetServerPeerID()) yield break;
            if (package == null) yield break;

            try
            {
                byte[] compressed = package.ReadByteArray();
                RoundSummaryData summary = DecompressRoundSummary(compressed);
                OnRoundSummaryReceived?.Invoke(summary);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }

            yield break;
        }

        // ------------------------------------------------------------------
        // Server-Side Handlers (Authenticate sender peer -> SteamID64)
        // ------------------------------------------------------------------

        private static bool TryAuthenticateServerSender(long sender, out ulong steamId64)
        {
            steamId64 = 0UL;
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return false;
            }

            return SteamIdResolver.TryResolveFromPeerId(sender, out steamId64);
        }

        private static void HandleServerSearchCorpse(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                int corpseUid = pkg.ReadInt();
                bool covert = pkg.ReadBool();
                OnServerSearchCorpse?.Invoke(steamId, corpseUid, covert);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerSampleDna(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                int corpseUid = pkg.ReadInt();
                OnServerSampleDna?.Invoke(steamId, corpseUid);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerShopPurchase(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                string itemId = ClampString(pkg.ReadString());
                OnServerShopPurchase?.Invoke(steamId, itemId);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerActivateTraitorButton(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                int buttonId = pkg.ReadInt();
                OnServerActivateTraitorButton?.Invoke(steamId, buttonId);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerClientChat(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                var channel = (ChatChannel)pkg.ReadByte();
                string message = ClampString(pkg.ReadString());
                OnServerClientChat?.Invoke(steamId, channel, message);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerActivateTester(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                string testerId = ClampString(pkg.ReadString());
                OnServerActivateTester?.Invoke(steamId, testerId);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerToggleDisguiser(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                OnServerToggleDisguiser?.Invoke(steamId);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerDefuseC4(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                int c4Uid = pkg.ReadInt();
                int wireIndex = pkg.GetPos() < pkg.Size() ? pkg.ReadInt() : -1;
                Action<ulong, int, int>? wireHandler = OnServerDefuseC4Wire;
                if (wireHandler != null)
                {
                    wireHandler.Invoke(steamId, c4Uid, wireIndex);
                }
                else
                {
                    OnServerDefuseC4?.Invoke(steamId, c4Uid);
                }
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerHealStationUse(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                int stationUid = pkg.ReadInt();
                OnServerHealStationUse?.Invoke(steamId, stationUid);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerDeployShopObject(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                string itemId = ClampString(pkg.ReadString());
                float x = pkg.ReadSingle();
                float y = pkg.ReadSingle();
                float z = pkg.ReadSingle();
                if (!IsValidCoordinate(x) || !IsValidCoordinate(y) || !IsValidCoordinate(z))
                {
                    return;
                }

                OnServerDeployShopObject?.Invoke(steamId, itemId, x, y, z);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerCastMapVote(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                int optionIndex = pkg.ReadInt();
                OnServerCastMapVote?.Invoke(steamId, optionIndex);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerClientReportDeath(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                string cause = ClampString(pkg.ReadString());
                OnServerClientReportDeath?.Invoke(steamId, cause);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerCorpseTactical(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                byte rawAction = pkg.ReadByte();
                if (rawAction > (byte)CorpseTacticalAction.FlareBurn)
                {
                    return;
                }

                var action = (CorpseTacticalAction)rawAction;
                int corpseUid = pkg.ReadInt();
                float x = pkg.ReadSingle();
                float y = pkg.ReadSingle();
                float z = pkg.ReadSingle();
                if (!IsValidCoordinate(x) || !IsValidCoordinate(y) || !IsValidCoordinate(z))
                {
                    return;
                }

                OnServerCorpseTactical?.Invoke(steamId, action, corpseUid, x, y, z);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerSpecialGadget(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                byte rawEvt = pkg.ReadByte();
                if (rawEvt > (byte)SpecialGadgetEvent.ApplyFramingVial)
                {
                    return;
                }

                var evt = (SpecialGadgetEvent)rawEvt;
                ulong targetSteamId = pkg.ReadULong();
                float x = pkg.ReadSingle();
                float y = pkg.ReadSingle();
                float z = pkg.ReadSingle();
                if (!IsValidCoordinate(x) || !IsValidCoordinate(y) || !IsValidCoordinate(z))
                {
                    return;
                }

                OnServerSpecialGadget?.Invoke(steamId, evt, targetSteamId, x, y, z);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerFireBombDeploy(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                float x = pkg.ReadSingle();
                float y = pkg.ReadSingle();
                float z = pkg.ReadSingle();
                if (!IsValidCoordinate(x) || !IsValidCoordinate(y) || !IsValidCoordinate(z))
                {
                    return;
                }

                OnServerFireBombDeploy?.Invoke(steamId, x, y, z);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerAdminCommand(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                byte rawCmd = pkg.ReadByte();
                if (rawCmd > (byte)AdminCommandType.ManageProfile)
                {
                    return;
                }

                var cmd = (AdminCommandType)rawCmd;
                string arg1 = ClampString(pkg.ReadString());
                string arg2 = ClampString(pkg.ReadString());
                float x = pkg.ReadSingle();
                float y = pkg.ReadSingle();
                float z = pkg.ReadSingle();
                float yaw = pkg.ReadSingle();
                if (!IsValidCoordinate(x) || !IsValidCoordinate(y) || !IsValidCoordinate(z) || !IsValidCoordinate(yaw))
                {
                    return;
                }

                OnServerAdminCommand?.Invoke(steamId, sender, cmd, arg1, arg2, x, y, z, yaw);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerMisfirePickupClaim(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                uint zdoUserId = pkg.ReadUInt();
                uint zdoId = pkg.ReadUInt();
                OnServerMisfirePickupClaim?.Invoke(steamId, zdoUserId, zdoId);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerBotHit(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                ulong botSteamId = pkg.ReadULong();
                float rawDamage = pkg.ReadSingle();
                bool isRanged = pkg.ReadBool();
                float originX = pkg.ReadSingle();
                float originY = pkg.ReadSingle();
                float originZ = pkg.ReadSingle();
                float dirX = pkg.ReadSingle();
                float dirY = pkg.ReadSingle();
                float dirZ = pkg.ReadSingle();
                float hitX = pkg.ReadSingle();
                float hitY = pkg.ReadSingle();
                float hitZ = pkg.ReadSingle();
                string weaponName = ClampString(pkg.ReadString());
                if (!IsValidCoordinate(rawDamage) || rawDamage < 0f ||
                    !IsValidCoordinate(originX) || !IsValidCoordinate(originY) || !IsValidCoordinate(originZ) ||
                    !IsValidCoordinate(dirX) || !IsValidCoordinate(dirY) || !IsValidCoordinate(dirZ) ||
                    !IsValidCoordinate(hitX) || !IsValidCoordinate(hitY) || !IsValidCoordinate(hitZ))
                {
                    return;
                }

                OnServerBotHit?.Invoke(steamId, new BotHitRequestPacket
                {
                    BotSteamId = botSteamId,
                    RawDamage = rawDamage,
                    IsRanged = isRanged,
                    OriginX = originX,
                    OriginY = originY,
                    OriginZ = originZ,
                    DirX = dirX,
                    DirY = dirY,
                    DirZ = dirZ,
                    HitX = hitX,
                    HitY = hitY,
                    HitZ = hitZ,
                    WeaponName = weaponName
                });
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerQuickCallout(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                int calloutId = pkg.ReadInt();
                string targetName = ClampString(pkg.ReadString());
                bool isTeamRadio = pkg.ReadBool();
                OnServerQuickCallout?.Invoke(steamId, calloutId, targetName, isTeamRadio);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerModeVote(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                int optionIndex = pkg.ReadInt();
                OnServerModeVote?.Invoke(steamId, optionIndex);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        private static void HandleServerWeaponPickup(long sender, ZPackage pkg)
        {
            if (pkg == null || pkg.Size() > 4096) return;
            if (!TryAuthenticateServerSender(sender, out ulong steamId)) return;

            try
            {
                string prefabName = ClampString(pkg.ReadString());
                OnServerWeaponPickup?.Invoke(steamId, prefabName);
            }
            catch (Exception)
            {
                // Malformed packet dropped safely.
            }
        }

        // ------------------------------------------------------------------
        // Gzip RoundSummary Serialization
        // ------------------------------------------------------------------

        internal static byte[] CompressRoundSummary(RoundSummaryData summary)
        {
            using var rawStream = new MemoryStream();
            using (var writer = new BinaryWriter(rawStream, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(summary.RoundId);
                writer.Write((byte)summary.Winner);
                writer.Write(summary.WinReason ?? string.Empty);

                int playerCount = ClampCount(summary.Players?.Count ?? 0);
                writer.Write(playerCount);
                for (int i = 0; i < playerCount; i++)
                {
                    RoundSummaryEntry p = summary.Players![i];
                    writer.Write(p.SteamId);
                    writer.Write(p.Name ?? string.Empty);
                    writer.Write((byte)p.Role);
                    writer.Write(p.Survived);
                    writer.Write(p.Kills);
                    writer.Write(p.KarmaBefore);
                    writer.Write(p.KarmaAfter);
                }

                int timelineCount = ClampCount(summary.KillTimeline?.Count ?? 0, MaxTimelineEntries);
                writer.Write(timelineCount);
                for (int i = 0; i < timelineCount; i++)
                {
                    writer.Write(summary.KillTimeline![i] ?? string.Empty);
                }

                // Trailing v2 fields: NextArenaName and Accolades
                writer.Write(summary.NextArenaName ?? string.Empty);

                int accoladeCount = ClampCount(summary.Accolades?.Count ?? 0);
                writer.Write(accoladeCount);
                for (int i = 0; i < accoladeCount; i++)
                {
                    AccoladeEntry a = summary.Accolades![i];
                    writer.Write(a.Title ?? string.Empty);
                    writer.Write(a.WinnerName ?? string.Empty);
                    writer.Write(a.Detail ?? string.Empty);
                }

                // Trailing v3 fields: ActiveMode, ActiveMutators, PresetLabel
                writer.Write((byte)summary.ActiveMode);
                writer.Write((ushort)summary.ActiveMutators);
                writer.Write(summary.PresetLabel ?? "Classic");

                // Trailing v4 fields: ModeVoteCandidates, ModeVoteTallies
                int modeCandidateCount = ClampCount(summary.ModeVoteCandidates?.Count ?? 0);
                writer.Write(modeCandidateCount);
                for (int i = 0; i < modeCandidateCount; i++)
                {
                    writer.Write(summary.ModeVoteCandidates![i] ?? string.Empty);
                }

                int modeTallyCount = ClampCount(summary.ModeVoteTallies?.Length ?? 0);
                writer.Write(modeTallyCount);
                for (int i = 0; i < modeTallyCount; i++)
                {
                    writer.Write(summary.ModeVoteTallies![i]);
                }
            }

            byte[] rawBytes = rawStream.ToArray();
            using var outStream = new MemoryStream();
            using (var gzip = new GZipStream(outStream, CompressionLevel.Fastest, leaveOpen: true))
            {
                gzip.Write(rawBytes, 0, rawBytes.Length);
            }

            return outStream.ToArray();
        }

        internal static RoundSummaryData DecompressRoundSummary(byte[] compressed)
        {
            var summary = new RoundSummaryData();
            if (compressed == null || compressed.Length == 0)
            {
                return summary;
            }

            using var inStream = new MemoryStream(compressed);
            using var gzip = new GZipStream(inStream, CompressionMode.Decompress);
            using var rawStream = new MemoryStream();
            const int maxDecompressedBytes = 262144;
            byte[] buffer = new byte[4096];
            int totalRead = 0;
            int bytesRead;
            while ((bytesRead = gzip.Read(buffer, 0, buffer.Length)) > 0)
            {
                totalRead += bytesRead;
                if (totalRead > maxDecompressedBytes)
                {
                    return summary;
                }

                rawStream.Write(buffer, 0, bytesRead);
            }

            if (rawStream.Length == 0)
            {
                return summary;
            }

            rawStream.Position = 0;

            using var reader = new BinaryReader(rawStream, Encoding.UTF8);
            summary.RoundId = reader.ReadInt32();
            summary.Winner = (WinningTeam)reader.ReadByte();
            summary.WinReason = ClampString(reader.ReadString());

            int playerCount = ClampCount(reader.ReadInt32());
            for (int i = 0; i < playerCount; i++)
            {
                summary.Players.Add(new RoundSummaryEntry
                {
                    SteamId = reader.ReadUInt64(),
                    Name = ClampString(reader.ReadString()),
                    Role = (TttRole)reader.ReadByte(),
                    Survived = reader.ReadBoolean(),
                    Kills = reader.ReadInt32(),
                    KarmaBefore = reader.ReadInt32(),
                    KarmaAfter = reader.ReadInt32()
                });
            }

            int timelineCount = ClampCount(reader.ReadInt32(), MaxTimelineEntries);
            for (int i = 0; i < timelineCount; i++)
            {
                summary.KillTimeline.Add(ClampString(reader.ReadString()));
            }

            if (rawStream.Position < rawStream.Length)
            {
                summary.NextArenaName = ClampString(reader.ReadString());
            }

            if (rawStream.Position < rawStream.Length)
            {
                int accoladeCount = ClampCount(reader.ReadInt32());
                for (int i = 0; i < accoladeCount; i++)
                {
                    summary.Accolades.Add(new AccoladeEntry
                    {
                        Title = ClampString(reader.ReadString()),
                        WinnerName = ClampString(reader.ReadString()),
                        Detail = ClampString(reader.ReadString())
                    });
                }
            }

            if (rawStream.Position < rawStream.Length)
            {
                summary.ActiveMode = (TttGameMode)reader.ReadByte();
            }

            if (rawStream.Position + 2 <= rawStream.Length)
            {
                summary.ActiveMutators = (RoundMutator)reader.ReadUInt16();
            }

            if (rawStream.Position < rawStream.Length)
            {
                string label = ClampString(reader.ReadString());
                if (!string.IsNullOrWhiteSpace(label))
                {
                    summary.PresetLabel = label;
                }
            }

            if (rawStream.Position < rawStream.Length)
            {
                int modeCandidateCount = ClampCount(reader.ReadInt32());
                for (int i = 0; i < modeCandidateCount; i++)
                {
                    summary.ModeVoteCandidates.Add(ClampString(reader.ReadString()));
                }
            }

            if (rawStream.Position < rawStream.Length)
            {
                int modeTallyCount = ClampCount(reader.ReadInt32());
                var tallies = new int[modeTallyCount];
                for (int i = 0; i < modeTallyCount; i++)
                {
                    tallies[i] = reader.ReadInt32();
                }

                summary.ModeVoteTallies = tallies;
            }

            return summary;
        }

        // ------------------------------------------------------------------
        // Pure-C# Config Snapshot Serialization
        // ------------------------------------------------------------------

        internal static byte[] SerializeConfigSnapshot(TttConfigSnapshotPacket snapshot)
        {
            if (snapshot == null)
            {
                return Array.Empty<byte>();
            }

            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(snapshot.Revision);
                writer.Write(snapshot.ServerEnabled);
                writer.Write(snapshot.PresetLabel ?? "Classic");
                writer.Write(snapshot.MinPlayers);
                writer.Write(snapshot.PrepSeconds);
                writer.Write(snapshot.RoundSeconds);
                writer.Write(snapshot.PostSeconds);
                writer.Write(snapshot.HasteEnabled);
                writer.Write(snapshot.PostRoundPvpEnabled);
                writer.Write(snapshot.ProximityMaxMeters);
                writer.Write(snapshot.TraitorRadioEnabled);
                writer.Write(snapshot.PrepAllTalkEnabled);
                writer.Write(snapshot.RadarIntervalSeconds);
                writer.Write(snapshot.C4FuseMinSeconds);
                writer.Write(snapshot.C4FuseMaxSeconds);
                writer.Write(snapshot.HealingStationPoolHp);
                writer.Write(snapshot.HealingStationTickHp);
                writer.Write(snapshot.NameplateMaxDistance);
                writer.Write(snapshot.NameplateMinAimDot);
                writer.Write(snapshot.DetectiveHaloEnabled);
                writer.Write((byte)snapshot.CorpseConfirmMode);
                writer.Write(snapshot.ExtraRolesEnabled);
                writer.Write(snapshot.StartingKarma);
                writer.Write(snapshot.WeaponDamageMultiplier);
                writer.Write(snapshot.HeadshotMultiplier);
                writer.Write(snapshot.BodyArmorValue);
                writer.Write((byte)snapshot.DefaultGameMode);

                int overrideCount = ClampCount(snapshot.ShopOverrides?.Count ?? 0);
                writer.Write(overrideCount);
                for (int i = 0; i < overrideCount; i++)
                {
                    ShopItemOverrideEntry ov = snapshot.ShopOverrides![i];
                    writer.Write(ov?.ItemId ?? string.Empty);
                    writer.Write(ov?.Enabled ?? true);
                    writer.Write(ov?.CreditCost ?? -1);
                    writer.Write(ov?.MaxPerRound ?? -1);
                }

                // Trailing v3.1 fields: mode/mutator/arena/bot sync
                writer.Write(snapshot.AllowedGameModesCsv ?? string.Empty);
                writer.Write(snapshot.EnableModeVote);
                writer.Write((byte)snapshot.ActiveGameMode);
                writer.Write((ushort)snapshot.ActiveMutator);
                writer.Write(snapshot.ActiveArenaName ?? "FjordKeep");
                writer.Write(snapshot.BotCount);

                // Trailing v3.2 fields: per-role toggles & sabotage config
                writer.Write(snapshot.EnableRoleJester);
                writer.Write(snapshot.EnableRoleGlitch);
                writer.Write(snapshot.EnableRolePhantom);
                writer.Write(snapshot.EnableRoleSwapper);
                writer.Write(snapshot.EnableRoleDeputy);
                writer.Write(snapshot.EnableRoleMedium);
                writer.Write(snapshot.EnableRoleJackal);
                writer.Write(snapshot.EnableSabotageEvents);
                writer.Write(snapshot.EclipseDurationSeconds);
                writer.Write(snapshot.EclipseCooldownSeconds);

                // Trailing v3.3 fields: Mead Hall Feast toggle
                writer.Write(snapshot.EnableMeadHallFeast);

                // Trailing v3.4 fields: pause state, traitor ratio, starting credits
                writer.Write(snapshot.RoundPaused);
                writer.Write(snapshot.TraitorRatio);
                writer.Write(snapshot.TraitorStartingCredits);
                writer.Write(snapshot.DetectiveStartingCredits);

                // Trailing v3.5 fields: bot combat toggle, spectator role visibility, server profile list CSV
                writer.Write(snapshot.BotCombatInClassic);
                writer.Write(snapshot.SpectatorsSeeAllRoles);
                writer.Write(ClampString(snapshot.ServerProfileNamesCsv, 2048));
            }

            return stream.ToArray();
        }

        internal static TttConfigSnapshotPacket DeserializeConfigSnapshot(byte[] data)
        {
            var snapshot = new TttConfigSnapshotPacket();
            if (data == null || data.Length == 0)
            {
                return snapshot;
            }

            using var stream = new MemoryStream(data);
            using var reader = new BinaryReader(stream, Encoding.UTF8);

            snapshot.Revision = reader.ReadUInt32();
            snapshot.ServerEnabled = reader.ReadBoolean();
            string label = ClampString(reader.ReadString());
            snapshot.PresetLabel = string.IsNullOrWhiteSpace(label) ? "Classic" : label;
            snapshot.MinPlayers = reader.ReadInt32();
            snapshot.PrepSeconds = reader.ReadSingle();
            snapshot.RoundSeconds = reader.ReadSingle();
            snapshot.PostSeconds = reader.ReadSingle();
            snapshot.HasteEnabled = reader.ReadBoolean();
            snapshot.PostRoundPvpEnabled = reader.ReadBoolean();
            snapshot.ProximityMaxMeters = reader.ReadSingle();
            snapshot.TraitorRadioEnabled = reader.ReadBoolean();
            snapshot.PrepAllTalkEnabled = reader.ReadBoolean();
            snapshot.RadarIntervalSeconds = reader.ReadSingle();
            snapshot.C4FuseMinSeconds = reader.ReadSingle();
            snapshot.C4FuseMaxSeconds = reader.ReadSingle();
            snapshot.HealingStationPoolHp = reader.ReadSingle();
            snapshot.HealingStationTickHp = reader.ReadSingle();
            snapshot.NameplateMaxDistance = reader.ReadSingle();
            snapshot.NameplateMinAimDot = reader.ReadSingle();
            snapshot.DetectiveHaloEnabled = reader.ReadBoolean();
            snapshot.CorpseConfirmMode = (CorpseConfirmMode)reader.ReadByte();
            snapshot.ExtraRolesEnabled = reader.ReadBoolean();
            snapshot.StartingKarma = reader.ReadInt32();
            snapshot.WeaponDamageMultiplier = reader.ReadSingle();
            snapshot.HeadshotMultiplier = reader.ReadSingle();
            snapshot.BodyArmorValue = reader.ReadSingle();
            snapshot.DefaultGameMode = (TttGameMode)reader.ReadByte();

            if (stream.Position < stream.Length)
            {
                int overrideCount = ClampCount(reader.ReadInt32());
                for (int i = 0; i < overrideCount; i++)
                {
                    snapshot.ShopOverrides.Add(new ShopItemOverrideEntry
                    {
                        ItemId = ClampString(reader.ReadString()),
                        Enabled = reader.ReadBoolean(),
                        CreditCost = reader.ReadInt32(),
                        MaxPerRound = reader.ReadInt32()
                    });
                }
            }

            if (stream.Position < stream.Length)
            {
                snapshot.AllowedGameModesCsv = ClampString(reader.ReadString());
            }

            if (stream.Position < stream.Length)
            {
                snapshot.EnableModeVote = reader.ReadBoolean();
            }

            if (stream.Position < stream.Length)
            {
                snapshot.ActiveGameMode = (TttGameMode)reader.ReadByte();
            }

            if (stream.Position + 2 <= stream.Length)
            {
                snapshot.ActiveMutator = (RoundMutator)reader.ReadUInt16();
            }

            if (stream.Position < stream.Length)
            {
                string arenaName = ClampString(reader.ReadString());
                if (!string.IsNullOrWhiteSpace(arenaName))
                {
                    snapshot.ActiveArenaName = arenaName;
                }
            }

            if (stream.Position + 4 <= stream.Length)
            {
                snapshot.BotCount = reader.ReadInt32();
            }

            if (stream.Position < stream.Length)
            {
                snapshot.EnableRoleJester = reader.ReadBoolean();
            }

            if (stream.Position < stream.Length)
            {
                snapshot.EnableRoleGlitch = reader.ReadBoolean();
            }

            if (stream.Position < stream.Length)
            {
                snapshot.EnableRolePhantom = reader.ReadBoolean();
            }

            if (stream.Position < stream.Length)
            {
                snapshot.EnableRoleSwapper = reader.ReadBoolean();
            }

            if (stream.Position < stream.Length)
            {
                snapshot.EnableRoleDeputy = reader.ReadBoolean();
            }

            if (stream.Position < stream.Length)
            {
                snapshot.EnableRoleMedium = reader.ReadBoolean();
            }

            if (stream.Position < stream.Length)
            {
                snapshot.EnableRoleJackal = reader.ReadBoolean();
            }

            if (stream.Position < stream.Length)
            {
                snapshot.EnableSabotageEvents = reader.ReadBoolean();
            }

            if (stream.Position + 4 <= stream.Length)
            {
                float eclipseDuration = reader.ReadSingle();
                if (IsValidCoordinate(eclipseDuration))
                {
                    snapshot.EclipseDurationSeconds = eclipseDuration;
                }
            }

            if (stream.Position + 4 <= stream.Length)
            {
                float eclipseCooldown = reader.ReadSingle();
                if (IsValidCoordinate(eclipseCooldown))
                {
                    snapshot.EclipseCooldownSeconds = eclipseCooldown;
                }
            }

            if (stream.Position < stream.Length)
            {
                snapshot.EnableMeadHallFeast = reader.ReadBoolean();
            }

            if (stream.Position < stream.Length)
            {
                snapshot.RoundPaused = reader.ReadBoolean();
            }

            if (stream.Position + 4 <= stream.Length)
            {
                float traitorRatio = reader.ReadSingle();
                if (IsValidCoordinate(traitorRatio))
                {
                    snapshot.TraitorRatio = traitorRatio;
                }
            }

            if (stream.Position + 4 <= stream.Length)
            {
                snapshot.TraitorStartingCredits = reader.ReadInt32();
            }

            if (stream.Position + 4 <= stream.Length)
            {
                snapshot.DetectiveStartingCredits = reader.ReadInt32();
            }

            if (stream.Position < stream.Length)
            {
                snapshot.BotCombatInClassic = reader.ReadBoolean();
            }

            if (stream.Position < stream.Length)
            {
                snapshot.SpectatorsSeeAllRoles = reader.ReadBoolean();
            }

            if (stream.Position < stream.Length)
            {
                snapshot.ServerProfileNamesCsv = ClampString(reader.ReadString(), 2048);
            }

            return snapshot;
        }
    }
}
