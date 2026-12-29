using System;
using System.Collections.Generic;
using System.Linq;
using ValheimTTT.Combat;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.Server;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class ExpansionsV32Tests
    {
        private static RoundStateMachine CreateFsm(
            TttGameMode mode = TttGameMode.ClassicTtt,
            bool enableExtraRoles = true,
            int minPlayersForExtraRole = 7,
            int minPlayersForDetective = 8,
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
            fsm.Settings.MinPlayersForDetective = minPlayersForDetective;
            fsm.Settings.ExtraRoleChance = extraRoleChance;
            fsm.Settings.EnableSabotageEvents = true;
            fsm.Settings.EclipseDurationSeconds = 20f;
            fsm.Settings.EclipseCooldownSeconds = 60f;
            fsm.ForcedNextGameMode = mode;
            fsm.ForcedExtraRoleOverrideForTest = forcedExtraRole;
            fsm.RoleRngOverrideForTest = () => 0.1;
            fsm.Initialize();
            return fsm;
        }

        private static void SeedPlayers(RoundStateMachine fsm, int count, ulong baseSteamId = 76561198082000000UL)
        {
            for (int i = 0; i < count; i++)
            {
                fsm.AddOrUpdateSessionForTest(baseSteamId + (ulong)i, 300L + i, $"V32Viking{i}", karma: 1000);
            }
        }

        private static List<PlayerSessionState> BuildSessions(int count, ulong baseSteamId = 76561198081000000UL)
        {
            return Enumerable.Range(0, count)
                .Select(i => new PlayerSessionState
                {
                    SteamId = baseSteamId + (ulong)i,
                    PeerId = 400L + i,
                    PlayerName = $"RoleTest{i}",
                    Karma = 1000
                })
                .ToList();
        }

        // ------------------------------------------------------------------
        // 1. Enums, Role Extensions & Firewall Zero-Damage Rules
        // ------------------------------------------------------------------

        [Fact]
        public void V32EnumsAndExtensions_ClassifyNewRolesTeamsModesAndZeroDamageFirewallRules()
        {
            Assert.True(Enum.IsDefined(typeof(TttRole), TttRole.Swapper));
            Assert.True(Enum.IsDefined(typeof(TttRole), TttRole.Deputy));
            Assert.True(Enum.IsDefined(typeof(TttRole), TttRole.Jackal));
            Assert.True(Enum.IsDefined(typeof(TttRole), TttRole.Medium));
            Assert.True(Enum.IsDefined(typeof(WinningTeam), WinningTeam.Jackal));
            Assert.True(Enum.IsDefined(typeof(TttGameMode), TttGameMode.JackalHunt));

            // IsInnocentTeam()
            Assert.True(TttRole.Innocent.IsInnocentTeam());
            Assert.True(TttRole.Detective.IsInnocentTeam());
            Assert.True(TttRole.Glitch.IsInnocentTeam());
            Assert.True(TttRole.Phantom.IsInnocentTeam());
            Assert.True(TttRole.Deputy.IsInnocentTeam());
            Assert.True(TttRole.Medium.IsInnocentTeam());
            Assert.False(TttRole.None.IsInnocentTeam());
            Assert.False(TttRole.Traitor.IsInnocentTeam());
            Assert.False(TttRole.Jester.IsInnocentTeam());
            Assert.False(TttRole.Swapper.IsInnocentTeam());
            Assert.False(TttRole.Jackal.IsInnocentTeam());
            Assert.False(TttRole.Infected.IsInnocentTeam());
            Assert.False(TttRole.Hunter.IsInnocentTeam());

            // IsZeroDamageRole()
            Assert.True(TttRole.Jester.IsZeroDamageRole());
            Assert.True(TttRole.Swapper.IsZeroDamageRole());
            Assert.False(TttRole.None.IsZeroDamageRole());
            Assert.False(TttRole.Innocent.IsZeroDamageRole());
            Assert.False(TttRole.Detective.IsZeroDamageRole());
            Assert.False(TttRole.Traitor.IsZeroDamageRole());
            Assert.False(TttRole.Glitch.IsZeroDamageRole());
            Assert.False(TttRole.Phantom.IsZeroDamageRole());
            Assert.False(TttRole.Deputy.IsZeroDamageRole());
            Assert.False(TttRole.Medium.IsZeroDamageRole());
            Assert.False(TttRole.Jackal.IsZeroDamageRole());
            Assert.False(TttRole.Infected.IsZeroDamageRole());
            Assert.False(TttRole.Hunter.IsZeroDamageRole());

            // IsNeutralOrThirdFaction()
            Assert.True(TttRole.Jester.IsNeutralOrThirdFaction());
            Assert.True(TttRole.Swapper.IsNeutralOrThirdFaction());
            Assert.True(TttRole.Jackal.IsNeutralOrThirdFaction());
            Assert.False(TttRole.None.IsNeutralOrThirdFaction());
            Assert.False(TttRole.Innocent.IsNeutralOrThirdFaction());
            Assert.False(TttRole.Detective.IsNeutralOrThirdFaction());
            Assert.False(TttRole.Traitor.IsNeutralOrThirdFaction());
            Assert.False(TttRole.Glitch.IsNeutralOrThirdFaction());
            Assert.False(TttRole.Phantom.IsNeutralOrThirdFaction());
            Assert.False(TttRole.Deputy.IsNeutralOrThirdFaction());
            Assert.False(TttRole.Medium.IsNeutralOrThirdFaction());
            Assert.False(TttRole.Infected.IsNeutralOrThirdFaction());
            Assert.False(TttRole.Hunter.IsNeutralOrThirdFaction());

            // Firewall zero-damage role enforcement
            Assert.True(HandleRoutedRpcFirewall.IsRoleBlockedFromDealingDamage(TttRole.Swapper));
            Assert.True(HandleRoutedRpcFirewall.IsRoleBlockedFromDealingDamage(TttRole.Jester));
            Assert.False(HandleRoutedRpcFirewall.IsRoleBlockedFromDealingDamage(TttRole.Deputy));
            Assert.False(HandleRoutedRpcFirewall.IsRoleBlockedFromDealingDamage(TttRole.Jackal));
            Assert.False(HandleRoutedRpcFirewall.IsRoleBlockedFromDealingDamage(TttRole.Medium));
            Assert.False(HandleRoutedRpcFirewall.IsRoleBlockedFromDealingDamage(TttRole.Traitor));
            Assert.False(HandleRoutedRpcFirewall.IsRoleBlockedFromDealingDamage(TttRole.Innocent));
            Assert.False(HandleRoutedRpcFirewall.IsRoleBlockedFromDealingDamage(TttRole.Detective));
        }

        // ------------------------------------------------------------------
        // 2. RoleAssigner: BuildEnabledExtraRolePool & Individual Role Toggles
        // ------------------------------------------------------------------

        [Fact]
        public void RoleAssigner_BuildEnabledExtraRolePoolAndToggles_HonorEveryToggleAndDeputyDetectiveRequirement()
        {
            // Default pool contains all 6 non-Jackal extra roles and excludes Jackal by default
            List<TttRole> defaultPool = RoleAssigner.BuildEnabledExtraRolePool();
            Assert.Equal(6, defaultPool.Count);
            Assert.Contains(TttRole.Jester, defaultPool);
            Assert.Contains(TttRole.Glitch, defaultPool);
            Assert.Contains(TttRole.Phantom, defaultPool);
            Assert.Contains(TttRole.Swapper, defaultPool);
            Assert.Contains(TttRole.Deputy, defaultPool);
            Assert.Contains(TttRole.Medium, defaultPool);
            Assert.DoesNotContain(TttRole.Jackal, defaultPool);

            List<PlayerSessionState> eightPlayers = BuildSessions(8, 76561198081100000UL);

            // Disabling all roles produces an empty pool and assigns zero extra roles
            List<TttRole> emptyPool = RoleAssigner.BuildEnabledExtraRolePool(
                enableJester: false,
                enableGlitch: false,
                enablePhantom: false,
                enableSwapper: false,
                enableDeputy: false,
                enableMedium: false,
                enableJackal: false);
            Assert.Empty(emptyPool);

            Dictionary<ulong, TttRole> noneAssigned = RoleAssigner.AssignRoles(
                eightPlayers,
                rngNextDouble: () => 0.1,
                enableExtraRoles: true,
                minPlayersForExtraRole: 7,
                extraRoleChance: 1.0f,
                enabledExtraRoles: emptyPool);
            Assert.DoesNotContain(noneAssigned.Values, RoleAssigner.IsExtraRole);

            // Enabling only Medium assigns Medium
            List<TttRole> mediumOnlyPool = RoleAssigner.BuildEnabledExtraRolePool(
                enableJester: false,
                enableGlitch: false,
                enablePhantom: false,
                enableSwapper: false,
                enableDeputy: false,
                enableMedium: true,
                enableJackal: false);
            Assert.Single(mediumOnlyPool, TttRole.Medium);

            Dictionary<ulong, TttRole> mediumAssigned = RoleAssigner.AssignRoles(
                eightPlayers,
                rngNextDouble: () => 0.1,
                enableExtraRoles: true,
                minPlayersForExtraRole: 7,
                extraRoleChance: 1.0f,
                enabledExtraRoles: mediumOnlyPool);
            Assert.Equal(1, mediumAssigned.Values.Count(r => r == TttRole.Medium));
            Assert.Equal(2, mediumAssigned.Values.Count(r => r == TttRole.Traitor));
            Assert.Equal(1, mediumAssigned.Values.Count(r => r == TttRole.Detective));

            // Enabling only Jackal assigns Jackal
            List<TttRole> jackalOnlyPool = RoleAssigner.BuildEnabledExtraRolePool(
                enableJester: false,
                enableGlitch: false,
                enablePhantom: false,
                enableSwapper: false,
                enableDeputy: false,
                enableMedium: false,
                enableJackal: true);
            Assert.Single(jackalOnlyPool, TttRole.Jackal);

            Dictionary<ulong, TttRole> jackalAssigned = RoleAssigner.AssignRoles(
                eightPlayers,
                rngNextDouble: () => 0.1,
                enableExtraRoles: true,
                minPlayersForExtraRole: 7,
                extraRoleChance: 1.0f,
                enabledExtraRoles: jackalOnlyPool);
            Assert.Equal(1, jackalAssigned.Values.Count(r => r == TttRole.Jackal));
            Assert.Equal(2, jackalAssigned.Values.Count(r => r == TttRole.Traitor));
            Assert.Equal(1, jackalAssigned.Values.Count(r => r == TttRole.Detective));

            // Enabling only Deputy: skipped when no Detective is present, assigned when a Detective is present
            List<TttRole> deputyOnlyPool = RoleAssigner.BuildEnabledExtraRolePool(
                enableJester: false,
                enableGlitch: false,
                enablePhantom: false,
                enableSwapper: false,
                enableDeputy: true,
                enableMedium: false,
                enableJackal: false);
            Assert.Single(deputyOnlyPool, TttRole.Deputy);

            List<PlayerSessionState> sevenPlayers = BuildSessions(7, 76561198081200000UL);
            Dictionary<ulong, TttRole> noDetectiveRound = RoleAssigner.AssignRoles(
                sevenPlayers,
                minPlayersForDetective: 8,
                rngNextDouble: () => 0.1,
                enableExtraRoles: true,
                minPlayersForExtraRole: 7,
                extraRoleChance: 1.0f,
                enabledExtraRoles: deputyOnlyPool);
            Assert.Equal(0, noDetectiveRound.Values.Count(r => r == TttRole.Detective));
            Assert.Equal(0, noDetectiveRound.Values.Count(r => r == TttRole.Deputy));

            Dictionary<ulong, TttRole> withDetectiveRound = RoleAssigner.AssignRoles(
                eightPlayers,
                minPlayersForDetective: 8,
                rngNextDouble: () => 0.1,
                enableExtraRoles: true,
                minPlayersForExtraRole: 7,
                extraRoleChance: 1.0f,
                enabledExtraRoles: deputyOnlyPool);
            Assert.Equal(1, withDetectiveRound.Values.Count(r => r == TttRole.Detective));
            Assert.Equal(1, withDetectiveRound.Values.Count(r => r == TttRole.Deputy));
        }

        // ------------------------------------------------------------------
        // 3. RoleAssigner: JackalHunt Mode (2, 3, 4, 6, 8 players)
        // ------------------------------------------------------------------

        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(6)]
        [InlineData(8)]
        public void RoleAssigner_JackalHuntMode_GuaranteesJackalTraitorsAndInnocentsOrDetective(int playerCount)
        {
            List<PlayerSessionState> players = BuildSessions(playerCount, 76561198081500000UL + (ulong)(playerCount * 100));
            Dictionary<ulong, TttRole> roles = RoleAssigner.AssignRoles(
                players,
                traitorRatio: 0.25f,
                detectiveRatio: 0.13f,
                minPlayersForDetective: 8,
                rngNextDouble: () => 0.1,
                gameMode: TttGameMode.JackalHunt);

            Assert.Equal(playerCount, roles.Count);

            int jackals = roles.Values.Count(r => r == TttRole.Jackal);
            int traitors = roles.Values.Count(r => r == TttRole.Traitor);
            int detectives = roles.Values.Count(r => r == TttRole.Detective);
            int innocents = roles.Values.Count(r => r == TttRole.Innocent);

            Assert.Equal(1, jackals);
            Assert.True(traitors >= 1, $"Expected >= 1 Traitor in {playerCount}-player JackalHunt, got {traitors}.");
            Assert.Equal(playerCount, jackals + traitors + detectives + innocents);

            if (playerCount == 2)
            {
                Assert.Equal(1, traitors);
                Assert.Equal(0, innocents + detectives);
            }
            else if (playerCount == 3)
            {
                Assert.Equal(1, traitors);
                Assert.Equal(1, innocents);
            }
            else
            {
                Assert.True(innocents + detectives >= 2,
                    $"Expected >= 2 Innocents/Detectives in {playerCount}-player JackalHunt, got {innocents + detectives}.");
                if (playerCount >= 8)
                {
                    Assert.True(detectives >= 1, "Expected >= 1 Detective in 8-player JackalHunt.");
                }
            }
        }

        // ------------------------------------------------------------------
        // 4. RoundStateMachine: Swapper Soul-Trade & Environmental Death
        // ------------------------------------------------------------------

        [Fact]
        public void RoundStateMachine_Swapper_KillerDiesAndSwapperInheritsRoleAndCredits_WhileEnvironmentalDeathKillsNormally()
        {
            RoundStateMachine fsm = CreateFsm(
                mode: TttGameMode.ClassicTtt,
                enableExtraRoles: true,
                minPlayersForExtraRole: 7,
                forcedExtraRole: TttRole.Swapper);
            SeedPlayers(fsm, 8, 76561198082100000UL);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState swapper = fsm.Sessions.Values.Single(s => s.Role == TttRole.Swapper);
            PlayerSessionState traitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);
            traitor.Credits = 3;

            fsm.HandlePlayerDeath(swapper.SteamId, traitor.SteamId, "Silenced Bow", 6f, 0f, 5600f, 0f);

            // Attacker dies instead; Swapper survives and inherits attacker's role & credits
            Assert.True(swapper.IsAlive);
            Assert.Equal(TttRole.Traitor, swapper.Role);
            Assert.Equal(3, swapper.Credits);
            Assert.False(traitor.IsAlive);
            Assert.Equal(RoundPhase.Active, fsm.CurrentPhase);

            // Environmental / self-death kills Swapper normally
            RoundStateMachine envFsm = CreateFsm(
                mode: TttGameMode.ClassicTtt,
                enableExtraRoles: true,
                minPlayersForExtraRole: 7,
                forcedExtraRole: TttRole.Swapper);
            SeedPlayers(envFsm, 8, 76561198082200000UL);
            envFsm.ForceStartPrepForTest();
            envFsm.ForceStartActiveForTest();

            PlayerSessionState envSwapper = envFsm.Sessions.Values.Single(s => s.Role == TttRole.Swapper);
            envFsm.HandlePlayerDeath(envSwapper.SteamId, 0UL, "Void Fall", 0f, 0f, 5500f, 0f);

            Assert.False(envSwapper.IsAlive);
            Assert.Equal(TttRole.Swapper, envSwapper.Role);
            Assert.Equal(RoundPhase.Active, envFsm.CurrentPhase);
        }

        // ------------------------------------------------------------------
        // 5. RoundStateMachine: Deputy Promotion on Detective Death
        // ------------------------------------------------------------------

        [Fact]
        public void RoundStateMachine_Deputy_PromotesToDetectiveWithPlusOneCreditAndDnaScannerOnDetectiveDeath()
        {
            RoundStateMachine fsm = CreateFsm(
                mode: TttGameMode.ClassicTtt,
                enableExtraRoles: true,
                minPlayersForExtraRole: 7,
                minPlayersForDetective: 8,
                forcedExtraRole: TttRole.Deputy);
            SeedPlayers(fsm, 8, 76561198082300000UL);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState detective = fsm.Sessions.Values.Single(s => s.Role == TttRole.Detective);
            PlayerSessionState deputy = fsm.Sessions.Values.Single(s => s.Role == TttRole.Deputy);
            PlayerSessionState traitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);

            int creditsBefore = deputy.Credits;
            Assert.False(deputy.HasDnaScanner);

            fsm.HandlePlayerDeath(detective.SteamId, traitor.SteamId, "Marksman Arbalest", 10f, 2f, 5600f, 2f);

            Assert.False(detective.IsAlive);
            Assert.True(deputy.IsAlive);
            Assert.Equal(TttRole.Detective, deputy.Role);
            Assert.Equal(creditsBefore + 1, deputy.Credits);
            Assert.True(deputy.HasDnaScanner);
        }

        // ------------------------------------------------------------------
        // 6. RoundStateMachine: Jackal Starting Credit & Third-Faction Victory Rules
        // ------------------------------------------------------------------

        [Fact]
        public void RoundStateMachine_Jackal_StartsWithOneCreditBlocksInnocentAndTraitorWinsAndWinsLastStanding()
        {
            // Scenario A: Innocents cannot win when all Traitors die while Jackal lives; Jackal wins after eliminating Innocents
            RoundStateMachine fsm = CreateFsm(mode: TttGameMode.JackalHunt, enableExtraRoles: false);
            SeedPlayers(fsm, 6, 76561198082400000UL);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState jackal = fsm.Sessions.Values.Single(s => s.Role == TttRole.Jackal);
            List<PlayerSessionState> traitors = fsm.Sessions.Values.Where(s => s.Role == TttRole.Traitor).ToList();
            List<PlayerSessionState> innocents = fsm.Sessions.Values.Where(s => s.Role.IsInnocentTeam()).ToList();

            Assert.Equal(1, jackal.Credits);
            Assert.NotEmpty(traitors);
            Assert.NotEmpty(innocents);

            foreach (PlayerSessionState traitor in traitors)
            {
                fsm.HandlePlayerDeath(traitor.SteamId, innocents[0].SteamId, "Huntsman Bow", 10f, 0f, 5600f, 0f);
            }

            fsm.TickForTest(0.1f);
            Assert.Equal(RoundPhase.Active, fsm.CurrentPhase);

            foreach (PlayerSessionState inn in innocents)
            {
                fsm.HandlePlayerDeath(inn.SteamId, jackal.SteamId, "Silenced Bow", 8f, 0f, 5600f, 0f);
            }

            fsm.TickForTest(0.1f);
            Assert.Equal(RoundPhase.Post, fsm.CurrentPhase);
            Assert.Equal(WinningTeam.Jackal, fsm.LastWinningTeam);

            // Scenario B: Traitors cannot win when all Innocents die while Jackal lives; Jackal wins after eliminating Traitors
            RoundStateMachine fsm2 = CreateFsm(mode: TttGameMode.JackalHunt, enableExtraRoles: false);
            SeedPlayers(fsm2, 4, 76561198082500000UL);
            fsm2.ForceStartPrepForTest();
            fsm2.ForceStartActiveForTest();

            PlayerSessionState jackal2 = fsm2.Sessions.Values.Single(s => s.Role == TttRole.Jackal);
            List<PlayerSessionState> traitors2 = fsm2.Sessions.Values.Where(s => s.Role == TttRole.Traitor).ToList();
            List<PlayerSessionState> innocents2 = fsm2.Sessions.Values.Where(s => s.Role.IsInnocentTeam()).ToList();

            Assert.Equal(1, jackal2.Credits);

            foreach (PlayerSessionState inn in innocents2)
            {
                fsm2.HandlePlayerDeath(inn.SteamId, traitors2[0].SteamId, "Silenced Bow", 6f, 0f, 5600f, 0f);
            }

            fsm2.TickForTest(0.1f);
            Assert.Equal(RoundPhase.Active, fsm2.CurrentPhase);

            foreach (PlayerSessionState traitor in traitors2)
            {
                fsm2.HandlePlayerDeath(traitor.SteamId, jackal2.SteamId, "Marksman Arbalest", 9f, 0f, 5600f, 0f);
            }

            fsm2.TickForTest(0.1f);
            Assert.Equal(RoundPhase.Post, fsm2.CurrentPhase);
            Assert.Equal(WinningTeam.Jackal, fsm2.LastWinningTeam);
        }

        // ------------------------------------------------------------------
        // 7. RoundStateMachine: Medium NearbyLivingWitnessCountAtDeath Accuracy
        // ------------------------------------------------------------------

        [Fact]
        public void RoundStateMachine_Medium_RecordsAccurateNearbyLivingWitnessCountAtDeath()
        {
            RoundStateMachine fsm = CreateFsm(
                mode: TttGameMode.ClassicTtt,
                enableExtraRoles: true,
                minPlayersForExtraRole: 7,
                forcedExtraRole: TttRole.Medium);
            SeedPlayers(fsm, 8, 76561198082600000UL);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState medium = fsm.Sessions.Values.Single(s => s.Role == TttRole.Medium);
            PlayerSessionState killer = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);
            List<PlayerSessionState> innocents = fsm.Sessions.Values
                .Where(s => s.Role == TttRole.Innocent)
                .ToList();
            Assert.True(innocents.Count >= 3);

            PlayerSessionState deadBystander = innocents[0];
            PlayerSessionState victim = innocents[1];
            PlayerSessionState nearWitnessA = innocents[2];

            // Move everyone far away first so only explicitly placed witnesses are within 14m
            foreach (PlayerSessionState s in fsm.Sessions.Values)
            {
                fsm.SetPlayerPositionForTest(s.SteamId, 100f, 5600f, 100f);
            }

            // Kill deadBystander at (2, 5600, 0) so they are dead inside the radius and must NOT be counted
            fsm.SetPlayerPositionForTest(deadBystander.SteamId, 2f, 5600f, 0f);
            fsm.HandlePlayerDeath(deadBystander.SteamId, killer.SteamId, "Marksman Arbalest", 30f, 2f, 5600f, 0f);
            Assert.False(deadBystander.IsAlive);

            // Place 2 living witnesses within 14m of (0, 5600, 0): nearWitnessA and medium.
            // Keep killer far away at (30, 5600, 0) so only those 2 living players are within 14m.
            fsm.SetPlayerPositionForTest(victim.SteamId, 0f, 5600f, 0f);
            fsm.SetPlayerPositionForTest(nearWitnessA.SteamId, 4f, 5600f, 3f);
            fsm.SetPlayerPositionForTest(medium.SteamId, -6f, 5600f, 2f);
            fsm.SetPlayerPositionForTest(killer.SteamId, 30f, 5600f, 0f);

            fsm.HandlePlayerDeath(victim.SteamId, killer.SteamId, "Marksman Arbalest", 30f, 0f, 5600f, 0f);

            CorpseMetadata victimCorpse = fsm.Corpses.Values.Single(c => c.VictimSteamId == victim.SteamId);
            Assert.Equal(2, victimCorpse.NearbyLivingWitnessCountAtDeath);
        }

        // ------------------------------------------------------------------
        // 8. RoundStateMachine: Fenrir Eclipse Blackout Sabotage Lifecycle
        // ------------------------------------------------------------------

        [Fact]
        public void RoundStateMachine_FenrirEclipseBlackout_EnforcesTraitorRoleConfigActiveAndCooldownAndTicksToZero()
        {
            RoundStateMachine fsm = CreateFsm(mode: TttGameMode.ClassicTtt, enableExtraRoles: false);
            fsm.Settings.EnableSabotageEvents = true;
            fsm.Settings.EclipseDurationSeconds = 15f;
            fsm.Settings.EclipseCooldownSeconds = 60f;
            SeedPlayers(fsm, 6, 76561198082700000UL);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState traitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);
            PlayerSessionState innocent = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent);

            Assert.Equal(0f, fsm.ActiveEclipseRemainingSeconds, 3);

            // Non-Traitor rejected
            Assert.False(fsm.TryTriggerEclipseBlackout(innocent.SteamId, out string nonTraitorReason));
            Assert.False(string.IsNullOrWhiteSpace(nonTraitorReason));
            Assert.Equal(0f, fsm.ActiveEclipseRemainingSeconds, 3);

            // Disabled sabotage config rejected
            fsm.Settings.EnableSabotageEvents = false;
            Assert.False(fsm.TryTriggerEclipseBlackout(traitor.SteamId, out string disabledReason));
            Assert.False(string.IsNullOrWhiteSpace(disabledReason));
            Assert.Equal(0f, fsm.ActiveEclipseRemainingSeconds, 3);
            fsm.Settings.EnableSabotageEvents = true;

            // Living Traitor succeeds when enabled
            Assert.True(fsm.TryTriggerEclipseBlackout(traitor.SteamId, out _));
            Assert.True(fsm.ActiveEclipseRemainingSeconds > 0f);
            Assert.Equal(15f, fsm.ActiveEclipseRemainingSeconds, 2);

            // Duplicate trigger while active rejected
            Assert.False(fsm.TryTriggerEclipseBlackout(traitor.SteamId, out string activeReason));
            Assert.False(string.IsNullOrWhiteSpace(activeReason));

            // Ticks down smoothly to 0
            fsm.TickForTest(5f);
            Assert.Equal(10f, fsm.ActiveEclipseRemainingSeconds, 2);

            fsm.TickForTest(10.5f);
            Assert.Equal(0f, fsm.ActiveEclipseRemainingSeconds, 3);

            // Rejected while global cooldown is still active
            Assert.False(fsm.TryTriggerEclipseBlackout(traitor.SteamId, out string cooldownReason));
            Assert.False(string.IsNullOrWhiteSpace(cooldownReason));
            Assert.Equal(0f, fsm.ActiveEclipseRemainingSeconds, 3);

            // Succeeds again once cooldown elapses
            fsm.TickForTest(65f);
            Assert.True(fsm.TryTriggerEclipseBlackout(traitor.SteamId, out _));
            Assert.Equal(15f, fsm.ActiveEclipseRemainingSeconds, 2);
        }

        // ------------------------------------------------------------------
        // 9. ShopTransactionService: Jackal Curated 7-Item Shop & Traitor EclipseBlackout
        // ------------------------------------------------------------------

        [Fact]
        public void ShopTransactionService_IsItemAvailableForRole_EnforcesJackalCuratedSevenItemsAndTraitorEclipseBlackout()
        {
            IReadOnlyList<ShopItemDef> catalog = VikingArsenalFactory.GetShopCatalog();
            Assert.Equal(22, catalog.Count);

            var expectedJackalItems = new HashSet<string>(StringComparer.Ordinal)
            {
                TttShopItemIds.BodyArmor,
                TttShopItemIds.Radar,
                TttShopItemIds.Teleporter,
                TttShopItemIds.AssassinDagger,
                TttShopItemIds.SilencedBow,
                TttShopItemIds.FlareGun,
                TttShopItemIds.Disguiser,
                TttShopItemIds.OdinRavenHorn
            };

            List<string> actualJackalItems = catalog
                .Where(item => ShopTransactionService.IsItemAvailableForRole(item, TttRole.Jackal))
                .Select(item => item.ItemId)
                .ToList();

            Assert.Equal(8, actualJackalItems.Count);
            foreach (string expectedId in expectedJackalItems)
            {
                Assert.Contains(expectedId, actualJackalItems);
            }

            // Verify forbidden items for Jackal
            ShopItemDef c4 = catalog.Single(i => i.ItemId == TttShopItemIds.RunicC4);
            ShopItemDef eclipse = catalog.Single(i => i.ItemId == TttShopItemIds.EclipseBlackout);
            ShopItemDef frost = catalog.Single(i => i.ItemId == TttShopItemIds.FrostCrossbow);
            ShopItemDef healStation = catalog.Single(i => i.ItemId == TttShopItemIds.HealingStation);
            var dnaScannerDef = new ShopItemDef
            {
                ItemId = TttShopItemIds.DnaScanner,
                Restriction = ShopRoleRestriction.DetectiveOnly
            };

            Assert.False(ShopTransactionService.IsItemAvailableForRole(c4, TttRole.Jackal));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(eclipse, TttRole.Jackal));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(frost, TttRole.Jackal));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(healStation, TttRole.Jackal));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(dnaScannerDef, TttRole.Jackal));

            // Traitor CAN buy EclipseBlackout; Detective and non-shop roles CANNOT
            Assert.True(ShopTransactionService.IsItemAvailableForRole(eclipse, TttRole.Traitor));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(eclipse, TttRole.Detective));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(eclipse, TttRole.Innocent));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(eclipse, TttRole.Swapper));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(eclipse, TttRole.Deputy));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(eclipse, TttRole.Medium));
        }
    }
}
