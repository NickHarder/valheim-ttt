using System;
using System.Collections.Generic;
using System.Linq;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.Server;
using ValheimTTT.Voice;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class CustomRolesTests
    {
        private static RoundStateMachine CreateFsm(
            bool enableExtraRoles = true,
            int minPlayersForExtraRole = 7,
            float extraRoleChance = 1.0f,
            TttRole? forcedExtraRole = null)
        {
            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 4;
            fsm.Settings.PrepSeconds = 5f;
            fsm.Settings.RoundSeconds = 300f;
            fsm.Settings.PostSeconds = 10f;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Settings.EnableExtraRoles = enableExtraRoles;
            fsm.Settings.MinPlayersForExtraRole = minPlayersForExtraRole;
            fsm.Settings.ExtraRoleChance = extraRoleChance;
            fsm.ForcedExtraRoleOverrideForTest = forcedExtraRole;
            fsm.Initialize();
            return fsm;
        }

        private static void SeedPlayers(RoundStateMachine fsm, int count, ulong baseSteamId = 76561198010000000UL)
        {
            for (int i = 0; i < count; i++)
            {
                fsm.AddOrUpdateSessionForTest(baseSteamId + (ulong)i, 100L + i, $"Viking{i}", 1000);
            }
        }

        [Fact]
        public void DefaultEnableExtraRoles_IsFalseAndPreservesClassicThreeRoleAssignment()
        {
            var fsm = new RoundStateMachine();
            Assert.False(fsm.Settings.EnableExtraRoles);
            Assert.Equal(7, fsm.Settings.MinPlayersForExtraRole);

            var players = Enumerable.Range(0, 10)
                .Select(i => new PlayerSessionState { SteamId = 1000UL + (ulong)i, Karma = 1000 })
                .ToList();

            Dictionary<ulong, TttRole> roles = RoleAssigner.AssignRoles(players, rngNextDouble: () => 0.1);
            Assert.DoesNotContain(TttRole.Jester, roles.Values);
            Assert.DoesNotContain(TttRole.Glitch, roles.Values);
            Assert.DoesNotContain(TttRole.Phantom, roles.Values);
        }

        [Fact]
        public void RoleAssigner_EnableExtraRolesAtSevenPlus_ReplacesOneInnocentWithoutReducingTraitorsOrDetectives()
        {
            var players = Enumerable.Range(0, 8)
                .Select(i => new PlayerSessionState { SteamId = 2000UL + (ulong)i, Karma = 1000 })
                .ToList();

            Dictionary<ulong, TttRole> roles = RoleAssigner.AssignRoles(
                players,
                rngNextDouble: () => 0.2,
                enableExtraRoles: true,
                minPlayersForExtraRole: 7,
                extraRoleChance: 1.0f,
                forcedExtraRoleForTest: TttRole.Jester);

            Assert.Equal(2, roles.Values.Count(r => r == TttRole.Traitor));
            Assert.Equal(1, roles.Values.Count(r => r == TttRole.Detective));
            Assert.Equal(1, roles.Values.Count(r => r == TttRole.Jester));
            Assert.Equal(4, roles.Values.Count(r => r == TttRole.Innocent));
        }

        [Fact]
        public void Jester_DealsZeroDamageAndWinsSoloWhenKilledByInnocent()
        {
            Assert.True(HandleRoutedRpcFirewall.IsRoleBlockedFromDealingDamage(TttRole.Jester));
            Assert.False(HandleRoutedRpcFirewall.IsRoleBlockedFromDealingDamage(TttRole.Innocent));
            Assert.False(HandleRoutedRpcFirewall.IsRoleBlockedFromDealingDamage(TttRole.Traitor));
            Assert.False(HandleRoutedRpcFirewall.IsRoleBlockedFromDealingDamage(TttRole.Glitch));
            Assert.False(HandleRoutedRpcFirewall.IsRoleBlockedFromDealingDamage(TttRole.Phantom));

            RoundStateMachine fsm = CreateFsm(enableExtraRoles: true, minPlayersForExtraRole: 7, forcedExtraRole: TttRole.Jester);
            SeedPlayers(fsm, 8);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState jester = fsm.Sessions.Values.First(s => s.Role == TttRole.Jester);
            PlayerSessionState innocent = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent);

            fsm.HandlePlayerDeath(jester.SteamId, innocent.SteamId, "Marksman Arbalest", 8f, 0f, 5600f, 0f);

            Assert.Equal(RoundPhase.Post, fsm.CurrentPhase);
            Assert.Equal(WinningTeam.Jester, fsm.LastWinningTeam);
            Assert.NotNull(fsm.LastRoundSummary);
            Assert.Equal(WinningTeam.Jester, fsm.LastRoundSummary!.Winner);
            Assert.Contains("Jester Solo Victory", fsm.LastRoundSummary.WinReason, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Jester_KilledByTraitor_DiesSilentlyWithoutWinningAndZeroRdmPenalty()
        {
            RoundStateMachine fsm = CreateFsm(enableExtraRoles: true, minPlayersForExtraRole: 7, forcedExtraRole: TttRole.Jester);
            SeedPlayers(fsm, 8);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState jester = fsm.Sessions.Values.First(s => s.Role == TttRole.Jester);
            PlayerSessionState traitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);
            int karmaBefore = traitor.Karma;

            fsm.HandlePlayerDeath(jester.SteamId, traitor.SteamId, "Silenced Bow", 6f, 0f, 5600f, 0f);

            Assert.False(jester.IsAlive);
            Assert.Equal(RoundPhase.Active, fsm.CurrentPhase);
            Assert.NotEqual(WinningTeam.Jester, fsm.LastWinningTeam);
            Assert.Equal(karmaBefore, traitor.Karma);
            Assert.Equal(0, KarmaManager.ComputeKillDelta(TttRole.Traitor, TttRole.Jester, 1000));
        }

        [Fact]
        public void Glitch_AppearsInTraitorRosterWithMoleWarning_BlockedFromTraitorComms_AndCountsAsInnocentTeam()
        {
            RoundStateMachine fsm = CreateFsm(enableExtraRoles: true, minPlayersForExtraRole: 7, forcedExtraRole: TttRole.Glitch);
            SeedPlayers(fsm, 8);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState glitch = fsm.Sessions.Values.First(s => s.Role == TttRole.Glitch);
            List<PlayerSessionState> traitors = fsm.Sessions.Values.Where(s => s.Role == TttRole.Traitor).ToList();

            Assert.True(TttRole.Glitch.IsInnocentTeam());
            Assert.True(KarmaManager.IsSameTeam(TttRole.Innocent, TttRole.Glitch));
            Assert.True(KarmaManager.IsSameTeam(TttRole.Detective, TttRole.Glitch));
            Assert.False(KarmaManager.IsSameTeam(TttRole.Traitor, TttRole.Glitch));

            // Every Traitor's RoleAssignmentPacket includes Glitch SteamId + HasGlitchWarning = true
            foreach (PlayerSessionState traitor in traitors)
            {
                RoleAssignmentPacket pkt = fsm.LastRolePacketsForTest[traitor.SteamId];
                Assert.True(pkt.HasGlitchWarning);
                Assert.Contains(glitch.SteamId, pkt.FellowTraitorSteamIds);
            }

            // Glitch itself does NOT receive fellow Traitor IDs
            RoleAssignmentPacket glitchPkt = fsm.LastRolePacketsForTest[glitch.SteamId];
            Assert.Equal(TttRole.Glitch, glitchPkt.Role);
            Assert.Empty(glitchPkt.FellowTraitorSteamIds);

            // Glitch is strictly blocked from Traitor Radio and Traitor text chat
            Assert.False(VoiceRouter.CanUseTraitorChannel(TttRole.Glitch));
            Assert.False(VoiceRouter.CanUseTraitorChannel(TttRole.Jester));
            Assert.False(VoiceRouter.CanUseTraitorChannel(TttRole.Phantom));
            Assert.True(VoiceRouter.CanUseTraitorChannel(TttRole.Traitor));

            Plugin.ResolveAuthorizedChatChannel(
                RoundPhase.Active,
                senderIsAlive: true,
                senderRole: TttRole.Glitch,
                requestedChannel: ChatChannel.Traitor,
                out bool rejected);
            Assert.True(rejected);

            // Killing all Traitors while Glitch is alive results in Innocent team victory
            PlayerSessionState innocent = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent);
            foreach (PlayerSessionState traitor in traitors)
            {
                fsm.HandlePlayerDeath(traitor.SteamId, innocent.SteamId, "Huntsman Bow", 10f, 0f, 5600f, 0f);
            }

            fsm.TickForTest(0.1f);
            Assert.Equal(RoundPhase.Post, fsm.CurrentPhase);
            Assert.Equal(WinningTeam.Innocents, fsm.LastWinningTeam);
        }

        [Fact]
        public void Phantom_HauntsKillerOnDeathAndRevivesAt50HpWhenKillerDies()
        {
            RoundStateMachine fsm = CreateFsm(enableExtraRoles: true, minPlayersForExtraRole: 7, forcedExtraRole: TttRole.Phantom);
            SeedPlayers(fsm, 8);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState phantom = fsm.Sessions.Values.First(s => s.Role == TttRole.Phantom);
            List<PlayerSessionState> traitors = fsm.Sessions.Values.Where(s => s.Role == TttRole.Traitor).ToList();
            PlayerSessionState killer = traitors[0];
            PlayerSessionState detective = fsm.Sessions.Values.First(s => s.Role == TttRole.Detective);

            Assert.True(TttRole.Phantom.IsInnocentTeam());
            int removedCorpseUid = -1;
            fsm.OnServerCorpseRemoved += uid => removedCorpseUid = uid;

            // Traitor kills Phantom -> killer becomes haunted
            fsm.HandlePlayerDeath(phantom.SteamId, killer.SteamId, "Silenced Bow", 7f, 4f, 5600f, 4f);
            Assert.False(phantom.IsAlive);
            Assert.Equal(phantom.SteamId, killer.HauntedByPhantomSteamId);
            Assert.Equal(killer.SteamId, phantom.HauntingKillerSteamId);
            Assert.Contains(killer.SteamId, fsm.LastBroadcastHauntedSteamIdsForTest);

            // Detective kills the haunted killer (while 2nd Traitor still keeps round Active) -> Phantom revives at 50 HP!
            fsm.HandlePlayerDeath(killer.SteamId, detective.SteamId, "Marksman Arbalest", 12f, 2f, 5600f, 2f);

            Assert.Equal(RoundPhase.Active, fsm.CurrentPhase);
            Assert.True(phantom.IsAlive);
            Assert.False(phantom.CorpseConfirmed);
            Assert.Equal(50f, phantom.ShadowHp, precision: 2);
            Assert.Equal(0UL, killer.HauntedByPhantomSteamId);
            Assert.Equal(0UL, phantom.HauntingKillerSteamId);
            Assert.DoesNotContain(killer.SteamId, fsm.LastBroadcastHauntedSteamIdsForTest);
            Assert.True(removedCorpseUid > 0, "Expected Phantom's unconfirmed corpse to be removed upon revive.");
        }
    }
}
