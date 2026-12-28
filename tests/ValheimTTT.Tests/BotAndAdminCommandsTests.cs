using System;
using System.Collections.Generic;
using System.Linq;
using ValheimTTT.Core;
using ValheimTTT.Server;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class BotAndAdminCommandsTests
    {
        private static RoundStateMachine CreateFsm()
        {
            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 4;
            fsm.Settings.PrepSeconds = 5f;
            fsm.Settings.RoundSeconds = 300f;
            fsm.Settings.PostSeconds = 10f;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Initialize();
            return fsm;
        }

        [Fact]
        public void TttBotManager_SpawnClampClearWaypointsAndDeathToCorpseWithDna()
        {
            RoundStateMachine fsm = CreateFsm();
            var bots = new TttBotManager();

            // Add 1 human player + 5 bots (clamping test too)
            const ulong hostSteamId = 76561198055550001UL;
            fsm.AddOrUpdateSessionForTest(hostSteamId, 1L, "HostViking", 1000);

            int spawned = bots.SpawnBotSessionsForTest(fsm, 5);
            Assert.Equal(5, spawned);
            Assert.Equal(5, bots.ActiveBotCount);
            Assert.Equal(6, fsm.Sessions.Count);

            IReadOnlyList<ulong> botIds = bots.GetActiveBotSteamIds();
            Assert.Equal(5, botIds.Count);
            foreach (ulong botId in botIds)
            {
                Assert.True(TttBotManager.IsBotSteamId(botId));
                Assert.True(fsm.TryGetSession(botId, out PlayerSessionState s));
                Assert.True(s.IsBot);
            }

            // Waypoint stepping moves bots smoothly toward targets (and tester coordinates)
            ulong firstBotId = botIds[0];
            PlayerSessionState firstBot = fsm.Sessions[firstBotId];
            float startX = firstBot.LastX;
            float startZ = firstBot.LastZ;

            var customWaypoints = new List<(float x, float y, float z)>
            {
                (startX + 12f, 5600f, startZ + 12f),
                (startX - 8f, 5600f, startZ + 5f)
            };

            for (int step = 0; step < 15; step++)
            {
                bots.StepBotWaypointsForTest(fsm, 0.5f, customWaypoints);
            }

            float movedDist = (float)Math.Sqrt(
                (firstBot.LastX - startX) * (firstBot.LastX - startX) +
                (firstBot.LastZ - startZ) * (firstBot.LastZ - startZ));
            Assert.True(movedDist > 0.5f, $"Expected bot to walk along waypoints, moved only {movedDist:F3}m.");

            // Start an Active round and kill a bot -> must spawn a real CorpseMetadata with killer DNA!
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            CorpseMetadata? spawnedCorpse = null;
            fsm.OnServerCorpseSpawnRequested += (meta, _) => spawnedCorpse = meta;

            bool killed = bots.KillBotForTest(fsm, firstBotId, hostSteamId, "Marksman Arbalest", 11.5f);
            Assert.True(killed);
            Assert.False(firstBot.IsAlive);
            Assert.NotNull(spawnedCorpse);
            Assert.Equal(firstBotId, spawnedCorpse!.VictimSteamId);
            Assert.Equal(hostSteamId, spawnedCorpse.KillerSteamId);
            Assert.Equal("Marksman Arbalest", spawnedCorpse.WeaponName);
            Assert.True(spawnedCorpse.DnaExpireWorldTime > spawnedCorpse.DeathWorldTime);

            // Clearing bots removes all bot sessions while keeping the human host session intact
            int cleared = bots.ClearBotSessionsForTest(fsm);
            Assert.Equal(5, cleared);
            Assert.Equal(0, bots.ActiveBotCount);
            Assert.Single(fsm.Sessions);
            Assert.True(fsm.Sessions.ContainsKey(hostSteamId));
        }

        [Fact]
        public void TttBotManager_ClampsBotCountToMax15()
        {
            RoundStateMachine fsm = CreateFsm();
            var bots = new TttBotManager();

            int spawned = bots.SpawnBotSessionsForTest(fsm, 99);
            Assert.Equal(TttBotManager.MaxBots, spawned);
            Assert.Equal(15, bots.ActiveBotCount);

            int cleared = bots.ClearBotSessionsForTest(fsm);
            Assert.Equal(15, cleared);
            Assert.Equal(0, bots.ActiveBotCount);
        }

        [Theory]
        [InlineData(false, 42L, 42L, false, true)]   // Listen-host local peer authorized
        [InlineData(false, 99L, 42L, false, false)]  // Non-host client not in adminList rejected
        [InlineData(false, 99L, 42L, true, true)]    // Non-host client in adminList authorized
        [InlineData(true, 42L, 42L, false, false)]   // Dedicated server requires adminList
        [InlineData(true, 99L, 42L, false, false)]   // Dedicated server rejects non-admin client
        [InlineData(true, 99L, 42L, true, true)]     // Dedicated server authorizes adminList peer
        public void TttAdminCommands_EvaluateAdminPermission_RejectsNonAdmins(
            bool isDedicated,
            long senderPeerId,
            long serverPeerId,
            bool inAdminList,
            bool expected)
        {
            Assert.Equal(expected, TttAdminCommands.EvaluateAdminPermission(isDedicated, senderPeerId, serverPeerId, inAdminList));
        }

        [Fact]
        public void TttAdminCommands_ExecuteCore_BotsForceRoleAddCreditsAndMapSwitch()
        {
            RoundStateMachine fsm = CreateFsm();
            var bots = new TttBotManager();

            const ulong adminSteamId = 76561198066660001UL;
            fsm.AddOrUpdateSessionForTest(adminSteamId, 1L, "JarlAdmin", 1000);

            // /ttt_bots 4
            (bool okBots, string msgBots) = TttAdminCommands.ExecuteServerAdminCommandCore(
                fsm, adminSteamId, AdminCommandType.SpawnBots, "4", "", bots);
            Assert.True(okBots, msgBots);
            Assert.Equal(4, bots.ActiveBotCount);
            Assert.Equal(5, fsm.Sessions.Count);

            // /ttt_map MeadhallVillage -> switches arena & starts Prep
            (bool okMap, string msgMap) = TttAdminCommands.ExecuteServerAdminCommandCore(
                fsm, adminSteamId, AdminCommandType.SetMap, "MeadhallVillage", "", bots);
            Assert.True(okMap, msgMap);
            Assert.Equal("MeadhallVillage", fsm.Settings.ActiveArenaName);
            Assert.Equal(RoundPhase.Prep, fsm.CurrentPhase);

            // Enter Active, then test /ttt_forcerole and /ttt_addcredits
            fsm.ForceStartActiveForTest();

            (bool okRole, string msgRole) = TttAdminCommands.ExecuteServerAdminCommandCore(
                fsm, adminSteamId, AdminCommandType.ForceRole, "Traitor", "", bots);
            Assert.True(okRole, msgRole);
            Assert.Equal(TttRole.Traitor, fsm.Sessions[adminSteamId].Role);

            int creditsBefore = fsm.Sessions[adminSteamId].Credits;
            (bool okCred, string msgCred) = TttAdminCommands.ExecuteServerAdminCommandCore(
                fsm, adminSteamId, AdminCommandType.AddCredits, "3", "JarlAdmin", bots);
            Assert.True(okCred, msgCred);
            Assert.Equal(creditsBefore + 3, fsm.Sessions[adminSteamId].Credits);

            // Force custom role on a bot by name
            (bool okBotRole, string msgBotRole) = TttAdminCommands.ExecuteServerAdminCommandCore(
                fsm, adminSteamId, AdminCommandType.ForceRole, "Jester", "Bot Erik", bots);
            Assert.True(okBotRole, msgBotRole);
            Assert.Equal(TttRole.Jester, fsm.Sessions[TttBotManager.ComputeBotSteamId(1)].Role);

            // /ttt_clearbots
            (bool okClear, string msgClear) = TttAdminCommands.ExecuteServerAdminCommandCore(
                fsm, adminSteamId, AdminCommandType.ClearBots, "", "", bots);
            Assert.True(okClear, msgClear);
            Assert.Equal(0, bots.ActiveBotCount);
        }
    }
}
