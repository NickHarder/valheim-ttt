using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.Server;
using Xunit;

namespace ValheimTTT.Tests
{
    [Collection("SessionGateShared")]
    public sealed class HardeningAndExpansionV31Tests
    {
        private static RoundStateMachine CreateActiveRound(
            TttGameMode mode = TttGameMode.ClassicTtt,
            int playerCount = 6,
            ulong baseSteamId = 76561198071000000UL)
        {
            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 4;
            fsm.Settings.PrepSeconds = 5f;
            fsm.Settings.RoundSeconds = 240f;
            fsm.Settings.PostSeconds = 10f;
            fsm.Settings.PersistKarmaJson = false;
            fsm.RoleRngOverrideForTest = () => 0.0;
            fsm.ForcedNextGameMode = mode;
            fsm.Initialize();

            for (int i = 0; i < playerCount; i++)
            {
                fsm.AddOrUpdateSessionForTest(baseSteamId + (ulong)i, 200L + i, $"V31Viking{i}", karma: 1000);
            }

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();
            return fsm;
        }

        // ------------------------------------------------------------------
        // 1. TttSessionGate: TttWorldNamesOnly, DeactivateServerSession, IsActiveOrHeadlessTest
        // ------------------------------------------------------------------

        [Theory]
        // TttWorldNamesOnly strictly requires a TTT world name, even on dedicated servers!
        [InlineData(true, WorldActivationMode.TttWorldNamesOnly, true, "MidgardSurvival", false, false, false)]
        [InlineData(true, WorldActivationMode.TttWorldNamesOnly, false, "MidgardSurvival", false, false, false)]
        [InlineData(true, WorldActivationMode.TttWorldNamesOnly, false, "TTT_Arena", false, false, true)]
        [InlineData(true, WorldActivationMode.TttWorldNamesOnly, true, "TTT_Dedicated", false, false, true)]
        [InlineData(true, WorldActivationMode.TttWorldNamesOnly, false, "Fjord_TTT", false, false, true)]
        [InlineData(true, WorldActivationMode.TttWorldNamesOnly, true, "MidgardSurvival", true, false, true)]
        [InlineData(true, WorldActivationMode.TttWorldNamesOnly, false, "MidgardSurvival", false, true, true)]
        [InlineData(false, WorldActivationMode.TttWorldNamesOnly, true, "TTT_Arena", true, true, false)]
        public void TttSessionGate_WorldActivationModeTttWorldNamesOnly_EnforcesStrictNameMatch(
            bool configEnabled,
            WorldActivationMode mode,
            bool isDedicated,
            string? worldName,
            bool cliOrEnvForce,
            bool runtimeForceEnabled,
            bool expected)
        {
            bool actual = TttSessionGate.ShouldActivateForWorld(
                configEnabled,
                mode,
                isDedicated,
                worldName,
                cliOrEnvForce,
                runtimeForceEnabled);

            Assert.Equal(expected, actual);
        }

        [Fact]
        public void TttSessionGate_DeactivateServerSession_RuntimeForceDisabledAndHeadlessSafe()
        {
            TttSessionGate.ResetOnShutdownComplete();
            try
            {
                bool activated = TttSessionGate.ActivateServerSession(
                    configEnabled: true,
                    mode: WorldActivationMode.TttWorldNamesOnly,
                    isDedicated: false,
                    worldName: "TTT_FjordKeep",
                    cliOrEnvForce: false,
                    runtimeForce: false);
                Assert.True(activated);
                Assert.True(TttSessionGate.IsActiveSession);
                Assert.False(TttSessionGate.RuntimeForceDisabled);

                // Deactivating flips RuntimeForceDisabled = true and blocks automatic re-activation.
                bool wasActive = TttSessionGate.DeactivateServerSession();
                Assert.True(wasActive);
                Assert.False(TttSessionGate.IsActiveSession);
                Assert.True(TttSessionGate.RuntimeForceDisabled);
                Assert.False(TttSessionGate.RuntimeForceEnabled);

                // Second deactivation returns false cleanly.
                Assert.False(TttSessionGate.DeactivateServerSession());

                bool blockedReactivation = TttSessionGate.ActivateServerSession(
                    configEnabled: true,
                    mode: WorldActivationMode.TttWorldNamesOnly,
                    isDedicated: false,
                    worldName: "TTT_FjordKeep",
                    cliOrEnvForce: false,
                    runtimeForce: false);
                Assert.False(blockedReactivation);
                Assert.False(TttSessionGate.IsActiveSession);

                // Explicit runtimeForce: true overrides RuntimeForceDisabled.
                bool forcedReactivation = TttSessionGate.ActivateServerSession(
                    configEnabled: true,
                    mode: WorldActivationMode.TttWorldNamesOnly,
                    isDedicated: false,
                    worldName: "MidgardSurvival",
                    cliOrEnvForce: false,
                    runtimeForce: true);
                Assert.True(forcedReactivation);
                Assert.True(TttSessionGate.IsActiveSession);
                Assert.False(TttSessionGate.RuntimeForceDisabled);
                Assert.True(TttSessionGate.RuntimeForceEnabled);

                // IsActiveOrHeadlessTest must evaluate cleanly in net8.0 tests WITHOUT loading assembly_valheim.
                bool headlessActive = TttSessionGate.IsActiveOrHeadlessTest;
                Assert.True(headlessActive);

                bool loadedValheim = AppDomain.CurrentDomain
                    .GetAssemblies()
                    .Any(a => string.Equals(a.GetName().Name, "assembly_valheim", StringComparison.OrdinalIgnoreCase));
                Assert.False(loadedValheim, "Reading TttSessionGate.IsActiveOrHeadlessTest must not load assembly_valheim.");
            }
            finally
            {
                TttSessionGate.ResetOnShutdownComplete();
                Assert.False(TttSessionGate.RuntimeForceDisabled);
            }
        }

        // ------------------------------------------------------------------
        // 2. HandleRoutedRpcFirewall: Weapon capability enforcement
        // ------------------------------------------------------------------

        [Fact]
        public void HandleRoutedRpcFirewall_EnforceWeaponCapability_RejectsForgedRangedAndAllowsOwned()
        {
            // Forged ranged shot (isRanged: true) when attacker lacks ranged capability -> rejected.
            bool rejectedForged = HandleRoutedRpcFirewall.EvaluateDamageSecurity(
                RoundPhase.Active,
                senderIsKnownPlayer: true,
                senderIsAlive: true,
                isSelfTarget: false,
                hasAssassinDagger: false,
                hasHarpoon: false,
                attackerToVictimDistMeters: 25.0f,
                rawTotalDamage: 55f,
                out float rejectedDmg,
                out _,
                out _,
                out bool isDeadOrPhase,
                isRanged: true,
                isRearConeValid: false,
                maxMeleeDamage: 45f,
                maxRangedDamage: 115f,
                maxMeleeDistanceMeters: 5.0f,
                enforceWeaponCapability: true,
                attackerHasRangedWeapon: false,
                hasGlobalRangedAccess: false,
                out string rejectReason);

            Assert.False(rejectedForged);
            Assert.Equal(0f, rejectedDmg);
            Assert.False(isDeadOrPhase);
            Assert.Equal("no_ranged_weapon", rejectReason);

            // Legitimate ranged shot when attacker.HasRangedWeapon == true -> allowed.
            var armedAttacker = new PlayerSessionState { HasRangedWeapon = true };
            Assert.True(HandleRoutedRpcFirewall.HasRangedCapability(armedAttacker));
            Assert.False(HandleRoutedRpcFirewall.HasRangedCapability(new PlayerSessionState { HasRangedWeapon = false }));

            bool allowedOwned = HandleRoutedRpcFirewall.EvaluateDamageSecurity(
                RoundPhase.Active,
                senderIsKnownPlayer: true,
                senderIsAlive: true,
                isSelfTarget: false,
                hasAssassinDagger: false,
                hasHarpoon: false,
                attackerToVictimDistMeters: 25.0f,
                rawTotalDamage: 55f,
                out float allowedDmg,
                out _,
                out _,
                out _,
                isRanged: true,
                isRearConeValid: false,
                maxMeleeDamage: 45f,
                maxRangedDamage: 115f,
                maxMeleeDistanceMeters: 5.0f,
                enforceWeaponCapability: true,
                attackerHasRangedWeapon: HandleRoutedRpcFirewall.HasRangedCapability(armedAttacker),
                hasGlobalRangedAccess: false,
                out string allowedReason);

            Assert.True(allowedOwned);
            Assert.Equal(55f, allowedDmg, 3);
            Assert.Equal(string.Empty, allowedReason);

            // Global ranged access modes (Duel, GoldenCrossbowsOnly) allow ranged shots cleanly.
            Assert.True(HandleRoutedRpcFirewall.IsGlobalRangedAccess(TttGameMode.Duel, RoundMutator.None));
            Assert.True(HandleRoutedRpcFirewall.IsGlobalRangedAccess(TttGameMode.ClassicTtt, RoundMutator.GoldenCrossbowsOnly));
            Assert.False(HandleRoutedRpcFirewall.IsGlobalRangedAccess(TttGameMode.ClassicTtt, RoundMutator.None));
        }

        // ------------------------------------------------------------------
        // 3. RoundStateMachine: FireBomb, Corpse Drag Void, Hunter, Murder Pickup, QuickCallout
        // ------------------------------------------------------------------

        [Fact]
        public void RoundStateMachine_HandleServerFireBombDeploy_EnforcesChargesAnd1200MsCooldown()
        {
            RoundStateMachine fsm = CreateActiveRound(TttGameMode.ClassicTtt, playerCount: 6, baseSteamId: 76561198072000000UL);
            PlayerSessionState thrower = fsm.Sessions.Values.First(s => s.IsAlive);
            float elev = fsm.Settings.ArenaElevationY;
            thrower.LastX = 0f;
            thrower.LastY = elev;
            thrower.LastZ = 0f;
            fsm.SimulatedWorldTime = 10.0f;

            // 1. Rejects when FireBombCharges == 0.
            thrower.FireBombCharges = 0;
            thrower.LastFireBombDeployTime = -999f;
            fsm.HandleServerFireBombDeploy(thrower.SteamId, 5f, elev, 0f);
            Assert.Equal(0, thrower.FireBombCharges);
            Assert.Equal(-999f, thrower.LastFireBombDeployTime, 3);

            // 2. Succeeds & decrements when FireBombCharges > 0.
            thrower.FireBombCharges = 2;
            fsm.HandleServerFireBombDeploy(thrower.SteamId, 5f, elev, 0f);
            Assert.Equal(1, thrower.FireBombCharges);
            Assert.Equal(10.0f, thrower.LastFireBombDeployTime, 3);

            // 3. Rejects rapid fire inside 1.2s cooldown.
            fsm.TickForTest(0.6f); // SimulatedWorldTime = 10.6f (< 11.2f)
            fsm.HandleServerFireBombDeploy(thrower.SteamId, 6f, elev, 0f);
            Assert.Equal(1, thrower.FireBombCharges);
            Assert.Equal(10.0f, thrower.LastFireBombDeployTime, 3);

            // 4. Succeeds once past 1.2s cooldown.
            fsm.TickForTest(0.7f); // SimulatedWorldTime = 11.3f (>= 11.2f)
            fsm.HandleServerFireBombDeploy(thrower.SteamId, 7f, elev, 0f);
            Assert.Equal(0, thrower.FireBombCharges);
            Assert.Equal(11.3f, thrower.LastFireBombDeployTime, 2);
        }

        [Fact]
        public void RoundStateMachine_HandleServerCorpseTactical_DragMoveAllowsLedgeDropAndVoidDisposal()
        {
            RoundStateMachine fsm = CreateActiveRound(TttGameMode.ClassicTtt, playerCount: 6, baseSteamId: 76561198073000000UL);
            float elev = fsm.Settings.ArenaElevationY;
            float voidKillY = elev - TttConstants.VoidKillPlaneOffset;

            PlayerSessionState traitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);
            PlayerSessionState victim = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent);

            traitor.LastX = 0f;
            traitor.LastY = elev;
            traitor.LastZ = 0f;

            fsm.HandlePlayerDeath(victim.SteamId, traitor.SteamId, "Marksman Arbalest", 8f, 1.0f, elev, 0f);
            int corpseUid = Assert.Single(fsm.Corpses.Keys);

            float movedY = float.NaN;
            int removedUid = 0;
            fsm.OnServerCorpseMoved += (uid, _, y, _) =>
            {
                if (uid == corpseUid)
                {
                    movedY = y;
                }
            };
            fsm.OnServerCorpseRemoved += uid => removedUid = uid;

            // 1. Succeeds when corpse falls below s.LastY - 1.5f within 4.5m XZ (e.g. y = elev - 3.0f, dx = 2.5m).
            fsm.HandleServerCorpseTactical(traitor.SteamId, CorpseTacticalAction.DragMove, corpseUid, 2.5f, elev - 3.0f, 0f);
            Assert.True(fsm.Corpses.ContainsKey(corpseUid));
            Assert.Equal(elev - 3.0f, fsm.Corpses[corpseUid].PosY, 3);
            Assert.Equal(elev - 3.0f, movedY, 3);
            Assert.False(fsm.IsCorpseVoidDisposed(corpseUid));

            // 2. Rejects horizontal drag beyond 4.5m XZ.
            fsm.HandleServerCorpseTactical(traitor.SteamId, CorpseTacticalAction.DragMove, corpseUid, 5.0f, elev - 3.0f, 0f);
            Assert.Equal(2.5f, fsm.Corpses[corpseUid].PosX, 3);

            // 3. Triggers void disposal when y < voidKillY within 4.5m XZ.
            fsm.HandleServerCorpseTactical(traitor.SteamId, CorpseTacticalAction.DragMove, corpseUid, 2.5f, voidKillY - 1.0f, 0f);
            Assert.False(fsm.Corpses.ContainsKey(corpseUid));
            Assert.True(fsm.IsCorpseVoidDisposed(corpseUid));
            Assert.Equal(corpseUid, removedUid);
        }

        [Fact]
        public void RoundStateMachine_HunterMode_GrantsAndSyncsDisguiserAndRechargesDagger()
        {
            RoundStateMachine fsm = CreateActiveRound(TttGameMode.Hunter, playerCount: 5, baseSteamId: 76561198074000000UL);
            PlayerSessionState hunter = fsm.Sessions.Values.Single(s => s.Role == TttRole.Hunter);

            // HasDisguiser granted & active cloak synced in ModeAuraSyncPacket.
            Assert.True(hunter.HasDisguiser);
            Assert.True(hunter.DisguiserActive);
            Assert.Contains(hunter.SteamId, fsm.LastModeAuraPacketForTest.CloakedHunterSteamIds);
            Assert.True(hunter.HasAssassinDagger);
            Assert.Equal(0f, hunter.HunterDaggerReadyAt, 3);

            // Toggling disguiser updates cloak aura sync.
            fsm.HandleServerToggleDisguiser(hunter.SteamId);
            Assert.False(hunter.DisguiserActive);
            Assert.DoesNotContain(hunter.SteamId, fsm.LastModeAuraPacketForTest.CloakedHunterSteamIds);
            fsm.HandleServerToggleDisguiser(hunter.SteamId);
            Assert.True(hunter.DisguiserActive);
            Assert.Contains(hunter.SteamId, fsm.LastModeAuraPacketForTest.CloakedHunterSteamIds);

            // Dagger consumption starts HunterDaggerReadyAt recharge timer and re-grants on expiry.
            int daggerGrantsBefore = fsm.GrantedItemsForTest[hunter.SteamId].Count(id => id == TttShopItemIds.AssassinDagger);
            fsm.OnHunterDaggerConsumed(hunter.SteamId);
            Assert.False(hunter.HasAssassinDagger);
            Assert.True(hunter.HunterDaggerReadyAt > fsm.SimulatedWorldTime);
            Assert.Equal(fsm.SimulatedWorldTime + RoundStateMachine.HunterDaggerRechargeSeconds, hunter.HunterDaggerReadyAt, 2);

            // Halfway through recharge: still cooling down.
            fsm.TickForTest(RoundStateMachine.HunterDaggerRechargeSeconds * 0.5f);
            Assert.False(hunter.HasAssassinDagger);
            Assert.True(hunter.HunterDaggerReadyAt > 0f);

            // Past recharge deadline: dagger restored & re-granted.
            fsm.TickForTest(RoundStateMachine.HunterDaggerRechargeSeconds * 0.6f);
            Assert.True(hunter.HasAssassinDagger);
            Assert.Equal(0f, hunter.HunterDaggerReadyAt, 3);
            int daggerGrantsAfter = fsm.GrantedItemsForTest[hunter.SteamId].Count(id => id == TttShopItemIds.AssassinDagger);
            Assert.Equal(daggerGrantsBefore + 1, daggerGrantsAfter);
        }

        [Fact]
        public void RoundStateMachine_MurderMode_WeaponPickupRegistersNewCrossbowCarrierAndRangedCapability()
        {
            RoundStateMachine fsm = CreateActiveRound(TttGameMode.Murder, playerCount: 5, baseSteamId: 76561198075000000UL);
            PlayerSessionState bystander = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent);

            Assert.False(bystander.HasRangedWeapon);
            Assert.False(fsm.IsArmedMurderBystanderForTest(bystander.SteamId));

            fsm.HandleServerWeaponPickup(bystander.SteamId, TttWeaponIds.MurderCrossbow);

            Assert.True(bystander.HasRangedWeapon);
            Assert.True(fsm.IsArmedMurderBystanderForTest(bystander.SteamId));
            Assert.Contains("BoltBone", fsm.GrantedItemsForTest[bystander.SteamId]);
        }

        [Fact]
        public void RoundStateMachine_HandleServerQuickCallout_Respects28mEarshotRadiusAndBlocksDeadSpeakers()
        {
            RoundStateMachine fsm = CreateActiveRound(TttGameMode.ClassicTtt, playerCount: 6, baseSteamId: 76561198076000000UL);
            float elev = fsm.Settings.ArenaElevationY;

            List<PlayerSessionState> innocents = fsm.Sessions.Values.Where(s => s.Role == TttRole.Innocent).ToList();
            PlayerSessionState speaker = innocents[0];
            PlayerSessionState nearListener = innocents[1];
            PlayerSessionState farListener = innocents[2];
            PlayerSessionState traitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);

            // Place speaker at origin, nearListener at 20m (<= 28m), farListener & everyone else at 40m (> 28m).
            foreach (PlayerSessionState s in fsm.Sessions.Values)
            {
                s.LastX = 60f;
                s.LastY = elev;
                s.LastZ = 0f;
            }

            speaker.LastX = 0f;
            nearListener.LastX = 20f;
            farListener.LastX = 35f;

            fsm.SimulatedWorldTime = 10f;
            fsm.HandleServerQuickCallout(speaker.SteamId, calloutId: 1, targetName: "BotSus", isTeamRadio: false);

            var sentPeerIds = fsm.LastQuickCalloutsSentForTest.Select(x => x.PeerId).ToList();
            Assert.Contains(speaker.PeerId, sentPeerIds);
            Assert.Contains(nearListener.PeerId, sentPeerIds);
            Assert.DoesNotContain(farListener.PeerId, sentPeerIds);

            int countAfterLivingCallout = fsm.LastQuickCalloutsSentForTest.Count;

            // Kill speaker -> dead speaker quick-callouts must be completely blocked even after cooldown.
            fsm.HandlePlayerDeath(speaker.SteamId, traitor.SteamId, "Marksman Arbalest", 10f, 0f, elev, 0f);
            Assert.False(speaker.IsAlive);

            fsm.TickForTest(5.0f);
            fsm.HandleServerQuickCallout(speaker.SteamId, calloutId: 2, targetName: traitor.PlayerName, isTeamRadio: false);
            Assert.Equal(countAfterLivingCallout, fsm.LastQuickCalloutsSentForTest.Count);
        }

        // ------------------------------------------------------------------
        // 4. MapRotationAndVoteManager: AllowedGameModes & Mode Vote
        // ------------------------------------------------------------------

        [Fact]
        public void MapRotationAndVoteManager_AllowedGameModesFilteringStartCastAndResolveModeVote()
        {
            List<TttGameMode> parsed = MapRotationAndVoteManager.ParseAllowedGameModes(
                "ClassicTtt, Murder, bogus_mode, classic, Hunter, MURDER");
            Assert.Equal(new[] { TttGameMode.ClassicTtt, TttGameMode.Murder, TttGameMode.Hunter }, parsed);

            // Empty or invalid CSV falls back to full built-in mode list (6 modes in v3.2.0).
            List<TttGameMode> fallbackAll = MapRotationAndVoteManager.ParseAllowedGameModes(" , invalid ");
            Assert.Equal(6, fallbackAll.Count);

            var mgr = new MapRotationAndVoteManager();
            mgr.StartModeVote("ClassicTtt,Hunter,Infection", TttGameMode.ClassicTtt);
            Assert.True(mgr.IsModeVoteOpen);
            Assert.Equal(new[] { "ClassicTtt", "Hunter", "Infection" }, mgr.GetModeVoteCandidates());

            // Reject invalid voter or out-of-range indices.
            Assert.False(mgr.CastModeVote(0UL, 0));
            Assert.False(mgr.CastModeVote(1001UL, -1));
            Assert.False(mgr.CastModeVote(1001UL, 3));

            // Player 1001 votes 0 then changes vote to 1 (Hunter); Player 1002 also votes 1.
            Assert.True(mgr.CastModeVote(1001UL, 0));
            Assert.Equal(new[] { 1, 0, 0 }, mgr.GetModeVoteTallies());

            Assert.True(mgr.CastModeVote(1001UL, 1));
            Assert.True(mgr.CastModeVote(1002UL, 1));
            Assert.True(mgr.CastModeVote(1003UL, 2));
            Assert.Equal(new[] { 0, 2, 1 }, mgr.GetModeVoteTallies());

            TttGameMode winner = mgr.ResolveWinningMode(TttGameMode.ClassicTtt);
            Assert.Equal(TttGameMode.Hunter, winner);
            Assert.Equal(TttGameMode.Hunter, mgr.LastWinningMode);
            Assert.False(mgr.IsModeVoteOpen);

            // Single allowed mode does not open a vote and locks to that mode.
            mgr.StartModeVote("Murder", TttGameMode.ClassicTtt);
            Assert.False(mgr.IsModeVoteOpen);
            Assert.Equal(TttGameMode.Murder, mgr.LastWinningMode);

            // Zero votes during an open vote falls back cleanly.
            mgr.StartModeVote("ClassicTtt,Duel", TttGameMode.ClassicTtt);
            Assert.True(mgr.IsModeVoteOpen);
            Assert.Equal(TttGameMode.Infection, mgr.ResolveWinningMode(TttGameMode.Infection));
            Assert.False(mgr.IsModeVoteOpen);
        }

        // ------------------------------------------------------------------
        // 5. TttBotManager (BotWaypointGraph) & CombatMath (0.36m capsule head at y = 1.62m)
        // ------------------------------------------------------------------

        [Fact]
        public void TttBotManager_BotWaypointGraph_AvoidsLongVoidAndSteepVerticalEdges()
        {
            Assert.Equal(22.0f, BotWaypointGraph.MaxEdgeHorizontalDistanceMeters, 3);
            Assert.Equal(4.5f, BotWaypointGraph.MaxEdgeVerticalDeltaMeters, 3);

            var graph = new BotWaypointGraph();
            var nodes = new List<(float x, float y, float z)>
            {
                (0f, 5600f, 0f),   // 0: Island A west
                (10f, 5600f, 0f),  // 1: Island A east (10m from 0)
                (20f, 5600f, 0f),  // 2: Bridge midpoint (10m from 1, 20m from 0)
                (35f, 5600f, 0f),  // 3: Island B (15m from 2, 25m > 22m from 1, 35m > 22m from 0)
                (0f, 5606f, 0f),   // 4: Upper platform west (|dy| = 6.0m > 4.5m above 0)
                (5f, 5606f, 0f)    // 5: Upper platform east (5m from 4, |dy| = 0m)
            };

            graph.Build(nodes);
            Assert.Equal(6, graph.NodeCount);

            // Long horizontal void gaps (> 22m) must NOT have direct edges.
            Assert.DoesNotContain(3, graph.GetNeighbors(0));
            Assert.DoesNotContain(3, graph.GetNeighbors(1));
            Assert.Contains(2, graph.GetNeighbors(3));

            // Steep vertical drops/climbs (|dy| > 4.5m) must NOT have direct edges.
            Assert.DoesNotContain(4, graph.GetNeighbors(0));
            Assert.DoesNotContain(5, graph.GetNeighbors(0));
            Assert.DoesNotContain(0, graph.GetNeighbors(4));
            Assert.Contains(5, graph.GetNeighbors(4));

            // Path from Island A (0) to Island B (3) must route across bridge node (2), never direct void jump.
            List<int> bridgePath = graph.FindPath(0, 3);
            Assert.Contains(2, bridgePath);
            Assert.Equal(3, bridgePath[bridgePath.Count - 1]);

            // No path exists across disconnected vertical tier (|dy| = 6.0m > 4.5m).
            Assert.Empty(graph.FindPath(0, 4));
        }

        [Fact]
        public void CombatMath_IsHeadshotAlongRay_Hits036mCapsuleHeadAtHorizontalEyeLevel162m()
        {
            const float headX = 0f;
            const float headY = 1.62f;
            const float headZ = 0f;
            const float capsuleRadius = 0.36f;

            // Front outer surface of 0.36m capsule at horizontal eye level (y=1.62m):
            // Raw point distance is 0.36m (> 0.28m HeadshotRadiusMeters), so raw IsHeadshot is false,
            // while ray continuation passes straight through head center -> IsHeadshotAlongRay is true!
            Assert.False(CombatMath.IsHeadshot(0f, headY, capsuleRadius, headX, headY, headZ));
            Assert.True(CombatMath.IsHeadshotAlongRay(
                hitX: 0f, hitY: headY, hitZ: capsuleRadius,
                dirX: 0f, dirY: 0f, dirZ: -1f,
                headX: headX, headY: headY, headZ: headZ));

            // Side hit on 0.36m capsule at eye level aimed horizontally inward -> true.
            Assert.False(CombatMath.IsHeadshot(capsuleRadius, headY, 0f, headX, headY, headZ));
            Assert.True(CombatMath.IsHeadshotAlongRay(
                hitX: capsuleRadius, hitY: headY, hitZ: 0f,
                dirX: -1f, dirY: 0f, dirZ: 0f,
                headX: headX, headY: headY, headZ: headZ));

            // Torso hit on 0.36m capsule (y=1.10m) aimed horizontally -> false.
            Assert.False(CombatMath.IsHeadshotAlongRay(
                hitX: 0f, hitY: 1.10f, hitZ: capsuleRadius,
                dirX: 0f, dirY: 0f, dirZ: -1f,
                headX: headX, headY: headY, headZ: headZ));
        }

        // ------------------------------------------------------------------
        // 6. TttConfig / TttEffectiveConfig: v3.1 Snapshot Round-Trip & Default Arena Center
        // ------------------------------------------------------------------

        [Fact]
        public void TttConfigAndEffectiveConfig_V31SnapshotBinaryRoundTripAndDefaultArenaCoordinates()
        {
            Assert.Equal(-4096f, TttConstants.DefaultArenaCenterX);
            Assert.Equal(-4096f, TttConstants.DefaultArenaCenterZ);

            string tempCfgPath = Path.Combine(Path.GetTempPath(), $"valheimttt_v31_test_{Guid.NewGuid():N}.cfg");
            try
            {
                var configFile = new ConfigFile(tempCfgPath, saveOnInit: false);
                TttConfig bound = TttConfig.Bind(configFile);
                Assert.Equal(-4096f, bound.ArenaCenterX.Value, 3);
                Assert.Equal(-4096f, bound.ArenaCenterZ.Value, 3);

                var original = new TttConfigSnapshotPacket
                {
                    Revision = 42U,
                    ServerEnabled = true,
                    PresetLabel = "Chaos",
                    MinPlayers = 5,
                    PrepSeconds = 18f,
                    RoundSeconds = 210f,
                    PostSeconds = 14f,
                    HasteEnabled = true,
                    PostRoundPvpEnabled = true,
                    ProximityMaxMeters = 32f,
                    TraitorRadioEnabled = true,
                    PrepAllTalkEnabled = true,
                    RadarIntervalSeconds = 25f,
                    C4FuseMinSeconds = 30f,
                    C4FuseMaxSeconds = 75f,
                    HealingStationPoolHp = 220f,
                    HealingStationTickHp = 11f,
                    NameplateMaxDistance = 9.5f,
                    NameplateMinAimDot = 0.98f,
                    DetectiveHaloEnabled = true,
                    CorpseConfirmMode = CorpseConfirmMode.DetectiveOnly,
                    ExtraRolesEnabled = true,
                    StartingKarma = 1000,
                    WeaponDamageMultiplier = 1.2f,
                    HeadshotMultiplier = 2.0f,
                    BodyArmorValue = 20f,
                    DefaultGameMode = TttGameMode.Hunter,
                    AllowedGameModesCsv = "ClassicTtt,Hunter,Murder",
                    EnableModeVote = true,
                    ActiveGameMode = TttGameMode.Infection,
                    ActiveMutator = RoundMutator.LowGravityValkyrieLeap | RoundMutator.SpeedHaste,
                    ActiveArenaName = "DrakkarSkyFleet",
                    BotCount = 6,
                    ShopOverrides = new List<ShopItemOverrideEntry>
                    {
                        new ShopItemOverrideEntry { ItemId = TttShopItemIds.RunicC4, Enabled = true, CreditCost = 2, MaxPerRound = 2 }
                    }
                };

                byte[] bytes = UnicastRpcBus.SerializeConfigSnapshot(original);
                Assert.NotEmpty(bytes);

                TttConfigSnapshotPacket decoded = UnicastRpcBus.DeserializeConfigSnapshot(bytes);
                Assert.Equal(original.Revision, decoded.Revision);
                Assert.Equal(original.AllowedGameModesCsv, decoded.AllowedGameModesCsv);
                Assert.Equal(original.EnableModeVote, decoded.EnableModeVote);
                Assert.Equal(original.ActiveGameMode, decoded.ActiveGameMode);
                Assert.Equal(original.ActiveMutator, decoded.ActiveMutator);
                Assert.Equal(original.ActiveArenaName, decoded.ActiveArenaName);
                Assert.Equal(original.BotCount, decoded.BotCount);

                TttEffectiveConfig.ApplyServerSnapshot(decoded);
                Assert.True(TttEffectiveConfig.HasServerSnapshot);
                Assert.Equal("ClassicTtt,Hunter,Murder", TttEffectiveConfig.Current.AllowedGameModesCsv);
                Assert.True(TttEffectiveConfig.Current.EnableModeVote);
                Assert.Equal(TttGameMode.Infection, TttEffectiveConfig.Current.ActiveGameMode);
                Assert.Equal(RoundMutator.LowGravityValkyrieLeap | RoundMutator.SpeedHaste, TttEffectiveConfig.Current.ActiveMutator);
                Assert.Equal("DrakkarSkyFleet", TttEffectiveConfig.Current.ActiveArenaName);
                Assert.Equal(6, TttEffectiveConfig.Current.BotCount);
            }
            finally
            {
                TttEffectiveConfig.Reset();
                try
                {
                    if (File.Exists(tempCfgPath))
                    {
                        File.Delete(tempCfgPath);
                    }
                }
                catch
                {
                    // Ignore temp file cleanup failures.
                }
            }
        }
    }
}
