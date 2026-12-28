using System;
using System.Collections.Generic;
using System.Linq;
using ValheimTTT.Core;
using ValheimTTT.Server;
using ValheimTTT.Voice;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class ExtraGameModesAndMutatorsTests
    {
        private static RoundStateMachine CreateModeFsm(
            TttGameMode mode,
            RoundMutator? forcedMutators = null,
            int playerCount = 6,
            ulong baseSteamId = 76561198050000000UL)
        {
            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 4;
            fsm.Settings.PrepSeconds = 5f;
            fsm.Settings.RoundSeconds = 180f;
            fsm.Settings.PostSeconds = 10f;
            fsm.Settings.PersistKarmaJson = false;
            fsm.ForcedNextGameMode = mode;
            fsm.ForcedNextMutators = forcedMutators;
            fsm.Initialize();

            for (int i = 0; i < playerCount; i++)
            {
                fsm.AddOrUpdateSessionForTest(baseSteamId + (ulong)i, 100L + i, $"ModeViking{i}", 1000);
            }

            return fsm;
        }

        [Fact]
        public void InfectionMode_3sSurvivorConversionAtFarthestPadWinTimeoutAndHiveVoiceIsolation()
        {
            RoundStateMachine fsm = CreateModeFsm(TttGameMode.Infection, RoundMutator.None, playerCount: 5);
            fsm.SpawnPadsOverrideForTest = new List<(float x, float y, float z, float yaw)>
            {
                (0f, 5600f, 0f, 0f),
                (50f, 5600f, 0f, 90f),
                (120f, 5600f, 120f, 180f)
            };

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            Assert.Equal(TttGameMode.Infection, fsm.ActiveGameMode);
            Assert.False(fsm.IsKarmaActiveForCurrentRound);

            PlayerSessionState alpha = fsm.Sessions.Values.First(s => s.Role == TttRole.Infected);
            List<PlayerSessionState> survivors = fsm.Sessions.Values.Where(s => s.Role == TttRole.Innocent).ToList();
            Assert.Equal(4, survivors.Count);

            // Position remaining survivors near origin so farthest pad is (120, 5600, 120)
            foreach (PlayerSessionState s in survivors)
            {
                fsm.SetPlayerPositionForTest(s.SteamId, 2f, 5600f, 2f);
            }

            PlayerSessionState victim = survivors[0];
            fsm.HandlePlayerDeath(victim.SteamId, alpha.SteamId, "Draugr Claws", 2f, 2f, 5600f, 2f);
            Assert.False(victim.IsAlive);

            // After 3.1s, slain Survivor respawns as Infected with TTT_DraugrClaws at farthest pad (120, 5600, 120)
            fsm.TickForTest(3.1f);
            Assert.True(victim.IsAlive);
            Assert.Equal(TttRole.Infected, victim.Role);
            Assert.True(fsm.LastMidRoundRespawnsForTest.TryGetValue(victim.SteamId, out MidRoundRespawnPacket? respawn));
            Assert.NotNull(respawn);
            Assert.Equal(TttWeaponIds.DraugrClaws, respawn!.StarterWeaponPrefab);
            Assert.Equal(120f, respawn.X, 1);
            Assert.Equal(120f, respawn.Z, 1);
            Assert.Contains(victim.SteamId, fsm.LastModeAuraPacketForTest.InfectedSteamIds);

            // Hive-Mind VoiceRouter & chat isolation: Infected <-> Infected allowed; ZERO bytes/chat to living Survivors
            Assert.True(VoiceRouter.CanUseTraitorChannel(TttRole.Infected));
            var hiveToInfected = VoiceRouter.EvaluateRoute(new VoiceRouteQuery(
                RoundPhase.Active,
                SpeakerAlive: true,
                SpeakerRole: TttRole.Infected,
                RequestedChannel: VoiceChannel.TraitorRadio,
                ListenerAlive: true,
                ListenerRole: TttRole.Infected,
                DistanceMeters: 80f,
                MaxProximityMeters: 30f));
            Assert.True(hiveToInfected.Deliver);
            Assert.Equal(VoiceChannel.TraitorRadio, hiveToInfected.DeliveredChannel);

            var hiveToSurvivor = VoiceRouter.EvaluateRoute(new VoiceRouteQuery(
                RoundPhase.Active,
                SpeakerAlive: true,
                SpeakerRole: TttRole.Infected,
                RequestedChannel: VoiceChannel.TraitorRadio,
                ListenerAlive: true,
                ListenerRole: TttRole.Innocent,
                DistanceMeters: 1f,
                MaxProximityMeters: 30f));
            Assert.False(hiveToSurvivor.Deliver);

            ChatChannel authorizedHiveChat = Plugin.ResolveAuthorizedChatChannel(
                RoundPhase.Active,
                senderIsAlive: true,
                TttRole.Infected,
                ChatChannel.Traitor,
                traitorRadioEnabled: true,
                TttGameMode.Infection,
                out bool rejected);
            Assert.False(rejected);
            Assert.Equal(ChatChannel.Traitor, authorizedHiveChat);

            // Infect remaining survivors -> WinningTeam.Infected
            for (int i = 1; i < survivors.Count; i++)
            {
                fsm.HandlePlayerDeath(survivors[i].SteamId, alpha.SteamId, "Draugr Claws", 2f, 2f, 5600f, 2f);
            }

            fsm.TickForTest(3.1f);
            Assert.Equal(RoundPhase.Post, fsm.CurrentPhase);
            Assert.Equal(WinningTeam.Infected, fsm.LastWinningTeam);

            // Timeout with living survivors -> WinningTeam.Innocents
            RoundStateMachine timeoutFsm = CreateModeFsm(TttGameMode.Infection, RoundMutator.None, playerCount: 4, baseSteamId: 76561198051000000UL);
            timeoutFsm.Settings.RoundSeconds = 20f;
            timeoutFsm.ForceStartPrepForTest();
            timeoutFsm.ForceStartActiveForTest();
            timeoutFsm.TickForTest(25f);
            Assert.Equal(RoundPhase.Post, timeoutFsm.CurrentPhase);
            Assert.Equal(WinningTeam.Innocents, timeoutFsm.LastWinningTeam);
        }

        [Fact]
        public void MurderMode_SuppressedDetectiveRoster5ShardForgeAndFriendlyFireBlindPenalty()
        {
            RoundStateMachine fsm = CreateModeFsm(TttGameMode.Murder, RoundMutator.None, playerCount: 5, baseSteamId: 76561198052000000UL);
            var droppedCrossbows = new List<ulong>();
            fsm.OnMurderCrossbowDropRequested += (ownerId, _, _, _) => droppedCrossbows.Add(ownerId);

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            Assert.Equal(TttGameMode.Murder, fsm.ActiveGameMode);
            PlayerSessionState murderer = fsm.Sessions.Values.Single(s => s.Role == TttRole.Traitor);
            PlayerSessionState lawbringer = fsm.Sessions.Values.Single(s => s.Role == TttRole.Detective);
            List<PlayerSessionState> bystanders = fsm.Sessions.Values.Where(s => s.Role == TttRole.Innocent).ToList();

            // Murder suppresses public DetectiveSteamIds in RoleAssignmentPacket (Lawbringer identity stays secret!)
            foreach (RoleAssignmentPacket rolePkt in fsm.LastRolePacketsForTest.Values)
            {
                Assert.Empty(rolePkt.DetectiveSteamIds);
            }

            // Starter weapons granted
            Assert.Contains(TttWeaponIds.MurderKnife, fsm.GrantedItemsForTest[murderer.SteamId]);
            Assert.Contains(TttWeaponIds.MurderCrossbow, fsm.GrantedItemsForTest[lawbringer.SteamId]);

            // Bystander collects 5 Rune Shards -> shards reset to 0 and TTT_MurderCrossbow is forged & granted
            PlayerSessionState collector = bystanders[0];
            for (int i = 1; i <= 4; i++)
            {
                Assert.True(fsm.TryCollectMurderShard(collector.SteamId));
                Assert.Equal(i, collector.CollectedShards);
            }

            Assert.True(fsm.TryCollectMurderShard(collector.SteamId));
            Assert.Equal(0, collector.CollectedShards);
            Assert.Contains(TttWeaponIds.MurderCrossbow, fsm.GrantedItemsForTest[collector.SteamId]);

            // Murderer cannot collect shards
            Assert.False(fsm.TryCollectMurderShard(murderer.SteamId));

            // Friendly-fire Innocent kill by Lawbringer drops crossbow & applies 10s blind penalty
            PlayerSessionState innocentVictim = bystanders[1];
            fsm.HandlePlayerDeath(innocentVictim.SteamId, lawbringer.SteamId, "Lawbringer's Crossbow", 9f, 5f, 5600f, 5f);
            Assert.Contains(lawbringer.SteamId, droppedCrossbows);
            Assert.True(fsm.LastShardProgressForTest.TryGetValue(lawbringer.SteamId, out ShardProgressPacket? blindPkt));
            Assert.NotNull(blindPkt);
            Assert.Equal(10f, blindPkt!.BlindRemainingSeconds, 2);

            // Killing the Murderer wins for Innocents
            fsm.HandlePlayerDeath(murderer.SteamId, collector.SteamId, "Lawbringer's Crossbow", 12f, 6f, 5600f, 6f);
            fsm.TickForTest(0.1f);
            Assert.Equal(RoundPhase.Post, fsm.CurrentPhase);
            Assert.Equal(WinningTeam.Innocents, fsm.LastWinningTeam);
        }

        [Fact]
        public void HunterMode_CloakSyncBossScalingAndWinConditions()
        {
            RoundStateMachine fsm = CreateModeFsm(TttGameMode.Hunter, RoundMutator.None, playerCount: 5, baseSteamId: 76561198053000000UL);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState hunter = fsm.Sessions.Values.Single(s => s.Role == TttRole.Hunter);
            List<PlayerSessionState> survivors = fsm.Sessions.Values.Where(s => s.Role != TttRole.Hunter).ToList();
            Assert.Equal(4, survivors.Count);

            Assert.Contains(TttShopItemIds.AssassinDagger, fsm.GrantedItemsForTest[hunter.SteamId]);
            Assert.Contains(TttWeaponIds.SmokeBomb, fsm.GrantedItemsForTest[hunter.SteamId]);

            // Boss incoming damage scale
            Assert.Equal(100f / (120f + 35f * 4), fsm.GetIncomingDamageScaleForTarget(hunter.SteamId), 4);

            // Cloak tracking updates ModeAuraSyncPacket
            Assert.True(fsm.SetHunterCloaked(hunter.SteamId, true));
            Assert.Contains(hunter.SteamId, fsm.LastModeAuraPacketForTest.CloakedHunterSteamIds);
            Assert.True(fsm.SetHunterCloaked(hunter.SteamId, false));
            Assert.DoesNotContain(hunter.SteamId, fsm.LastModeAuraPacketForTest.CloakedHunterSteamIds);

            // Hunter eliminates all survivors -> WinningTeam.Hunter
            foreach (PlayerSessionState s in survivors)
            {
                fsm.HandlePlayerDeath(s.SteamId, hunter.SteamId, "Runic Assassin Dagger", 2f, 0f, 5600f, 0f);
            }

            fsm.TickForTest(0.1f);
            Assert.Equal(RoundPhase.Post, fsm.CurrentPhase);
            Assert.Equal(WinningTeam.Hunter, fsm.LastWinningTeam);
        }

        [Fact]
        public void DuelMode_WarmupDuelsAndAllFiveMutatorsIncludingClassicOnlyDoubleTraitors()
        {
            // 1. Optional Wait Warmup Duels when EnableWaitWarmupDuels && sessions in [2, MinPlayers)
            var warmupFsm = new RoundStateMachine();
            warmupFsm.Settings.MinPlayers = 4;
            warmupFsm.Settings.EnableWaitWarmupDuels = true;
            warmupFsm.Settings.PersistKarmaJson = false;
            warmupFsm.Initialize();
            warmupFsm.AddOrUpdateSessionForTest(76561198054000001UL, 1L, "WarmupA", 1000);
            warmupFsm.AddOrUpdateSessionForTest(76561198054000002UL, 2L, "WarmupB", 1000);
            warmupFsm.TickForTest(0.5f);
            Assert.Equal(RoundPhase.Prep, warmupFsm.CurrentPhase);
            Assert.Equal(TttGameMode.Duel, warmupFsm.ActiveGameMode);
            Assert.True(warmupFsm.IsWarmupDuelActive);
            Assert.False(warmupFsm.IsKarmaActiveForCurrentRound);

            // 2. Full Duel FFA mode -> WinningTeam.Duelist
            RoundStateMachine duelFsm = CreateModeFsm(TttGameMode.Duel, RoundMutator.None, playerCount: 4, baseSteamId: 76561198055000000UL);
            duelFsm.ForceStartPrepForTest();
            duelFsm.ForceStartActiveForTest();

            Assert.Equal(TttGameMode.Duel, duelFsm.ActiveGameMode);
            Assert.All(duelFsm.Sessions.Values, s => Assert.Equal(TttRole.Innocent, s.Role));
            List<PlayerSessionState> duelists = duelFsm.Sessions.Values.ToList();
            Assert.Contains(TttWeaponIds.Arbalest, duelFsm.GrantedItemsForTest[duelists[0].SteamId]);
            Assert.Contains(TttWeaponIds.Crowbar, duelFsm.GrantedItemsForTest[duelists[0].SteamId]);

            for (int i = 1; i < duelists.Count; i++)
            {
                duelFsm.HandlePlayerDeath(duelists[i].SteamId, duelists[0].SteamId, "Marksman Arbalest", 10f, 0f, 5600f, 0f);
            }

            duelFsm.TickForTest(0.1f);
            Assert.Equal(RoundPhase.Post, duelFsm.CurrentPhase);
            Assert.Equal(WinningTeam.Duelist, duelFsm.LastWinningTeam);

            // 3. DoubleTraitorsParanoia restricted strictly to ClassicTtt
            Assert.True(MapRotationAndVoteManager.IsMutatorCompatibleWithMode(RoundMutator.DoubleTraitorsParanoia, TttGameMode.ClassicTtt));
            Assert.False(MapRotationAndVoteManager.IsMutatorCompatibleWithMode(RoundMutator.DoubleTraitorsParanoia, TttGameMode.Infection));
            Assert.False(MapRotationAndVoteManager.IsMutatorCompatibleWithMode(RoundMutator.DoubleTraitorsParanoia, TttGameMode.Murder));
            Assert.False(MapRotationAndVoteManager.IsMutatorCompatibleWithMode(RoundMutator.DoubleTraitorsParanoia, TttGameMode.Hunter));
            Assert.False(MapRotationAndVoteManager.IsMutatorCompatibleWithMode(RoundMutator.DoubleTraitorsParanoia, TttGameMode.Duel));

            RoundMutator allFive =
                RoundMutator.GoldenCrossbowsOnly |
                RoundMutator.LowGravityValkyrieLeap |
                RoundMutator.NiflheimDenseMist |
                RoundMutator.DoubleTraitorsParanoia |
                RoundMutator.SpeedHaste;
            RoundMutator filteredForHunter = MapRotationAndVoteManager.FilterMutatorsForMode(allFive, TttGameMode.Hunter);
            Assert.Equal(RoundMutator.None, filteredForHunter & RoundMutator.DoubleTraitorsParanoia);
            Assert.NotEqual(RoundMutator.None, filteredForHunter & RoundMutator.GoldenCrossbowsOnly);
            Assert.NotEqual(RoundMutator.None, filteredForHunter & RoundMutator.LowGravityValkyrieLeap);
            Assert.NotEqual(RoundMutator.None, filteredForHunter & RoundMutator.NiflheimDenseMist);
            Assert.NotEqual(RoundMutator.None, filteredForHunter & RoundMutator.SpeedHaste);

            // DoubleTraitorsParanoia in ClassicTtt doubles Traitor ratio & forces Glitch at n >= 5
            var players = Enumerable.Range(0, 8)
                .Select(i => new PlayerSessionState { SteamId = 76561198056000001UL + (ulong)i, Karma = 1000 })
                .ToList();
            Dictionary<ulong, TttRole> paranoiaRoles = RoleAssigner.AssignRoles(
                players,
                rngNextDouble: () => 0.1,
                gameMode: TttGameMode.ClassicTtt,
                mutators: RoundMutator.DoubleTraitorsParanoia);
            Assert.Equal(4, paranoiaRoles.Values.Count(r => r == TttRole.Traitor));
            Assert.Equal(1, paranoiaRoles.Values.Count(r => r == TttRole.Glitch));

            // GoldenCrossbowsOnly grants TTT_InstagibCrossbow to all living players
            RoundStateMachine goldenFsm = CreateModeFsm(
                TttGameMode.ClassicTtt,
                RoundMutator.GoldenCrossbowsOnly,
                playerCount: 4,
                baseSteamId: 76561198057000000UL);
            goldenFsm.ForceStartPrepForTest();
            goldenFsm.ForceStartActiveForTest();
            Assert.Equal(RoundMutator.GoldenCrossbowsOnly, goldenFsm.ActiveMutators);
            foreach (ulong sid in goldenFsm.Sessions.Keys)
            {
                Assert.Contains(TttWeaponIds.InstagibCrossbow, goldenFsm.GrantedItemsForTest[sid]);
            }
        }

        [Fact]
        public void TttBotManager_ModeCombatAiAttacksInInfectionAndCollectsShardsInMurder()
        {
            // 1. Infection bot AI pursues and strikes living human Survivor
            var infectionFsm = new RoundStateMachine();
            infectionFsm.Settings.MinPlayers = 4;
            infectionFsm.Settings.PersistKarmaJson = false;
            infectionFsm.ForcedNextGameMode = TttGameMode.Infection;
            infectionFsm.Initialize();

            const ulong humanId = 76561198058000001UL;
            infectionFsm.AddOrUpdateSessionForTest(humanId, 1L, "HumanSurvivor", 1000);
            var bots = new TttBotManager();
            bots.SpawnBotSessionsForTest(infectionFsm, 4);

            infectionFsm.ForceStartPrepForTest();
            infectionFsm.ForceStartActiveForTest();

            // Ensure human is Innocent and at least one bot is Infected right next to the human
            infectionFsm.Sessions[humanId].Role = TttRole.Innocent;
            infectionFsm.SetPlayerPositionForTest(humanId, 10f, 5600f, 10f);
            ulong infectedBotId = bots.GetActiveBotSteamIds()[0];
            infectionFsm.Sessions[infectedBotId].Role = TttRole.Infected;
            infectionFsm.SetPlayerPositionForTest(infectedBotId, 11f, 5600f, 10f);

            float hpBefore = infectionFsm.Sessions[humanId].ShadowHp;
            for (int step = 0; step < 15; step++)
            {
                bots.StepBotWaypointsForTest(infectionFsm, 0.25f, new List<(float x, float y, float z)> { (10f, 5600f, 10f) });
            }

            Assert.True(
                infectionFsm.Sessions[humanId].ShadowHp < hpBefore || !infectionFsm.Sessions[humanId].IsAlive,
                "Expected Infected bot AI to pursue and strike nearby living Survivor.");

            // 2. Murder Bystander bot collects shards via MurderShardPositionsProvider
            var murderFsm = new RoundStateMachine();
            murderFsm.Settings.MinPlayers = 4;
            murderFsm.Settings.PersistKarmaJson = false;
            murderFsm.ForcedNextGameMode = TttGameMode.Murder;
            murderFsm.Initialize();

            const ulong murderHuman = 76561198059000001UL;
            murderFsm.AddOrUpdateSessionForTest(murderHuman, 1L, "HumanMurderer", 1000);
            var murderBots = new TttBotManager();
            murderBots.SpawnBotSessionsForTest(murderFsm, 3);

            murderFsm.ForceStartPrepForTest();
            murderFsm.ForceStartActiveForTest();

            murderFsm.Sessions[murderHuman].Role = TttRole.Traitor;
            ulong bystanderBotId = murderBots.GetActiveBotSteamIds()[0];
            PlayerSessionState bystanderBot = murderFsm.Sessions[bystanderBotId];
            bystanderBot.Role = TttRole.Innocent;

            var crossed = new List<ulong>();
            murderBots.OnBotCrossedShardPosition += (sid, _, _, _) => crossed.Add(sid);
            murderBots.MurderShardPositionsProvider = () => new List<(float x, float y, float z)>
            {
                (bystanderBot.LastX + 0.5f, bystanderBot.LastY, bystanderBot.LastZ)
            };

            murderBots.StepBotWaypointsForTest(murderFsm, 0.2f, new List<(float x, float y, float z)>
            {
                (bystanderBot.LastX + 0.5f, bystanderBot.LastY, bystanderBot.LastZ)
            });

            Assert.Contains(bystanderBotId, crossed);
            Assert.True(bystanderBot.CollectedShards >= 1);
        }
    }
}
