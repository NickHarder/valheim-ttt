using System;
using System.Collections.Generic;
using System.Linq;
using ValheimTTT.Combat;
using ValheimTTT.Core;
using ValheimTTT.Server;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class ExpansionsV33Tests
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
            fsm.Settings.EnableMeadHallFeast = true;
            fsm.ForcedNextGameMode = mode;
            fsm.ForcedExtraRoleOverrideForTest = forcedExtraRole;
            fsm.RoleRngOverrideForTest = () => 0.1;
            fsm.Initialize();
            return fsm;
        }

        private static void SeedPlayers(RoundStateMachine fsm, int count, ulong baseSteamId = 76561198093000000UL)
        {
            for (int i = 0; i < count; i++)
            {
                fsm.AddOrUpdateSessionForTest(baseSteamId + (ulong)i, 500L + i, $"V33Viking{i}", karma: 1000);
            }
        }

        // ------------------------------------------------------------------
        // 1. Swapper & Jester 8s Disconnect Exploit Regression
        // ------------------------------------------------------------------

        [Fact]
        public void RoundStateMachine_Swapper_DisconnectWithin8sAfterDamage_DoesNotTriggerSoulTrade()
        {
            RoundStateMachine fsm = CreateFsm(
                mode: TttGameMode.ClassicTtt,
                enableExtraRoles: true,
                minPlayersForExtraRole: 7,
                minPlayersForDetective: 8,
                forcedExtraRole: TttRole.Swapper);
            SeedPlayers(fsm, 8, 76561198093100000UL);
            fsm.SimulatedWorldTime = 100f;
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState swapper = fsm.Sessions.Values.Single(s => s.Role == TttRole.Swapper);
            PlayerSessionState innocent = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent);
            TttRole attackerOriginalRole = innocent.Role;

            // Innocent deals non-lethal damage to Swapper, setting LastDamagedBySteamId & LastDamagedWorldTime.
            fsm.ApplyServerHazardDamage(
                swapper.SteamId,
                rawDamage: 20f,
                killerSteamId: innocent.SteamId,
                weaponName: "Huntsman Bow",
                ignoreArmor: true);

            Assert.True(swapper.IsAlive);
            Assert.Equal(80f, swapper.ShadowHp, 3);
            Assert.Equal(innocent.SteamId, swapper.LastDamagedBySteamId);

            // Swapper disconnects within 8s attribution window -> MUST NOT trigger Swapper Soul-Trade.
            fsm.TickForTest(3.0f);
            fsm.RemoveSessionForTest(swapper.SteamId);
            fsm.TickForTest(0.1f);

            Assert.False(fsm.Sessions.ContainsKey(swapper.SteamId));
            Assert.True(innocent.IsAlive);
            Assert.Equal(attackerOriginalRole, innocent.Role);
            Assert.Equal(RoundPhase.Active, fsm.CurrentPhase);
            Assert.Equal(WinningTeam.None, fsm.LastWinningTeam);
        }

        [Fact]
        public void RoundStateMachine_Jester_DisconnectWithin8sAfterDamage_DoesNotTriggerJesterVictory()
        {
            RoundStateMachine fsm = CreateFsm(
                mode: TttGameMode.ClassicTtt,
                enableExtraRoles: true,
                minPlayersForExtraRole: 7,
                minPlayersForDetective: 8,
                forcedExtraRole: TttRole.Jester);
            SeedPlayers(fsm, 8, 76561198093200000UL);
            fsm.SimulatedWorldTime = 100f;
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState jester = fsm.Sessions.Values.Single(s => s.Role == TttRole.Jester);
            PlayerSessionState innocent = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent);

            // Innocent deals non-lethal damage to Jester.
            fsm.ApplyServerHazardDamage(
                jester.SteamId,
                rawDamage: 25f,
                killerSteamId: innocent.SteamId,
                weaponName: "Huntsman Bow",
                ignoreArmor: true);

            Assert.True(jester.IsAlive);
            Assert.Equal(75f, jester.ShadowHp, 3);
            Assert.Equal(innocent.SteamId, jester.LastDamagedBySteamId);

            // Jester disconnects within 8s attribution window -> MUST NOT trigger Jester victory.
            fsm.TickForTest(3.0f);
            fsm.RemoveSessionForTest(jester.SteamId);
            fsm.TickForTest(0.1f);

            Assert.False(fsm.Sessions.ContainsKey(jester.SteamId));
            Assert.Equal(RoundPhase.Active, fsm.CurrentPhase);
            Assert.NotEqual(WinningTeam.Jester, fsm.LastWinningTeam);
            Assert.Equal(WinningTeam.None, fsm.LastWinningTeam);
            Assert.True(innocent.IsAlive);
        }

        // ------------------------------------------------------------------
        // 2. Vote Deduplication & Cooldown (Map Vote & Mode Vote)
        // ------------------------------------------------------------------

        [Fact]
        public void MapRotationAndVoteManager_VoteDeduplicationAndCooldown_RejectsUnchangedAndRapidChanges()
        {
            var mgr = new MapRotationAndVoteManager();
            mgr.Configure("FjordKeep,MeadhallVillage,DvergrExcavation,DrakkarSkyFleet", roundsPerArena: 1, enableMapVote: true);
            mgr.SetCurrentArena("FjordKeep");
            mgr.OnRoundEnded();
            Assert.True(mgr.IsVoteOpen);

            const ulong voterSteamId = 76561198093300001UL;

            // Initial map vote succeeds
            Assert.True(mgr.TryCastVote(voterSteamId, optionIndex: 0, out MapVoteStatePacket state1, nowWorldTime: 10.0f));
            Assert.Equal(1, state1.VoteCounts[0]);
            Assert.Equal(0, state1.VoteCounts[1]);

            // Unchanged repeat vote rejected (both immediately and after cooldown)
            Assert.False(mgr.TryCastVote(voterSteamId, optionIndex: 0, out _, nowWorldTime: 10.0f));
            Assert.False(mgr.TryCastVote(voterSteamId, optionIndex: 0, out MapVoteStatePacket repeatState, nowWorldTime: 12.0f));
            Assert.Equal(1, repeatState.VoteCounts[0]);

            // Rapid vote change within 0.25s rejected
            Assert.False(mgr.TryCastVote(voterSteamId, optionIndex: 1, out MapVoteStatePacket rapidState1, nowWorldTime: 10.10f));
            Assert.False(mgr.TryCastVote(voterSteamId, optionIndex: 1, out MapVoteStatePacket rapidState2, nowWorldTime: 10.24f));
            Assert.Equal(1, rapidState1.VoteCounts[0]);
            Assert.Equal(0, rapidState1.VoteCounts[1]);
            Assert.Equal(1, rapidState2.VoteCounts[0]);
            Assert.Equal(0, rapidState2.VoteCounts[1]);

            // Valid vote change at/after 0.25s succeeds
            Assert.True(mgr.TryCastVote(voterSteamId, optionIndex: 1, out MapVoteStatePacket changedState, nowWorldTime: 10.26f));
            Assert.Equal(0, changedState.VoteCounts[0]);
            Assert.Equal(1, changedState.VoteCounts[1]);

            // Rapid change again within 0.25s of the 10.26f change rejected, then allowed after 0.25s
            Assert.False(mgr.TryCastVote(voterSteamId, optionIndex: 0, out _, nowWorldTime: 10.40f));
            Assert.True(mgr.TryCastVote(voterSteamId, optionIndex: 0, out MapVoteStatePacket changedBackState, nowWorldTime: 10.55f));
            Assert.Equal(1, changedBackState.VoteCounts[0]);
            Assert.Equal(0, changedBackState.VoteCounts[1]);

            // Mode vote deduplication & 0.25s cooldown
            mgr.StartModeVote("ClassicTtt,Murder,Infection", TttGameMode.ClassicTtt);
            Assert.True(mgr.IsModeVoteOpen);

            const ulong modeVoterSteamId = 76561198093300002UL;

            // Initial mode vote succeeds
            Assert.True(mgr.CastModeVote(modeVoterSteamId, optionIndex: 0, nowWorldTime: 20.0f));
            Assert.Equal(new[] { 1, 0, 0 }, mgr.GetModeVoteTallies());

            // Unchanged repeat mode vote rejected (both immediately and after cooldown)
            Assert.False(mgr.CastModeVote(modeVoterSteamId, optionIndex: 0, nowWorldTime: 20.0f));
            Assert.False(mgr.CastModeVote(modeVoterSteamId, optionIndex: 0, nowWorldTime: 25.0f));
            Assert.Equal(new[] { 1, 0, 0 }, mgr.GetModeVoteTallies());

            // Rapid mode vote change within 0.25s rejected
            Assert.False(mgr.CastModeVote(modeVoterSteamId, optionIndex: 1, nowWorldTime: 20.12f));
            Assert.False(mgr.CastModeVote(modeVoterSteamId, optionIndex: 1, nowWorldTime: 20.24f));
            Assert.Equal(new[] { 1, 0, 0 }, mgr.GetModeVoteTallies());

            // Valid mode vote change after 0.25s succeeds
            Assert.True(mgr.CastModeVote(modeVoterSteamId, optionIndex: 1, nowWorldTime: 20.30f));
            Assert.Equal(new[] { 0, 1, 0 }, mgr.GetModeVoteTallies());
        }

        // ------------------------------------------------------------------
        // 3. Venom-Laced Banquet Mead
        // ------------------------------------------------------------------

        [Fact]
        public void BanquetMead_WholesomeDrink_HealsPlus15CappedAt100AndPreventsSecondDrinkInSameRound()
        {
            RoundStateMachine fsm = CreateFsm(mode: TttGameMode.ClassicTtt, enableExtraRoles: false);
            SeedPlayers(fsm, 6, 76561198093400000UL);
            fsm.SimulatedWorldTime = 100f;
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            List<PlayerSessionState> innocents = fsm.Sessions.Values
                .Where(s => s.Role == TttRole.Innocent)
                .ToList();
            Assert.True(innocents.Count >= 2);

            PlayerSessionState drinkerA = innocents[0];
            PlayerSessionState drinkerB = innocents[1];

            drinkerA.ShadowHp = 70f;
            Assert.True(fsm.TryApplyBanquetMeadDrink(drinkerA.SteamId, isPoisoned: false, brewerSteamId: 0UL, out string fbA));
            Assert.False(string.IsNullOrWhiteSpace(fbA));
            Assert.Equal(85f, drinkerA.ShadowHp, 3);
            Assert.True(drinkerA.HasDrunkBanquetMead);
            Assert.Equal(0UL, drinkerA.PoisonedByMeadBrewerSteamId);

            // Second drink in the same round is rejected
            Assert.False(fsm.TryApplyBanquetMeadDrink(drinkerA.SteamId, isPoisoned: false, brewerSteamId: 0UL, out string repeatFb));
            Assert.False(string.IsNullOrWhiteSpace(repeatFb));
            Assert.Equal(85f, drinkerA.ShadowHp, 3);

            // Heal is capped at 100 HP
            drinkerB.ShadowHp = 92f;
            Assert.True(fsm.TryApplyBanquetMeadDrink(drinkerB.SteamId, isPoisoned: false, brewerSteamId: 0UL, out _));
            Assert.Equal(TttConstants.NormalizedMaxHp, drinkerB.ShadowHp, 3);
        }

        [Fact]
        public void BanquetMead_PoisonedDrink_RefusesTraitors_Delays8sAlibiThenTicks8HpPerSecAndAttributesKill()
        {
            RoundStateMachine fsm = CreateFsm(mode: TttGameMode.ClassicTtt, enableExtraRoles: false);
            SeedPlayers(fsm, 6, 76561198093500000UL);
            fsm.SimulatedWorldTime = 100f;
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState traitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);
            PlayerSessionState innocent = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent);

            // Traitor is refused poisoned mead with a warning and does not consume their drink allowance
            traitor.ShadowHp = 80f;
            Assert.False(fsm.TryApplyBanquetMeadDrink(traitor.SteamId, isPoisoned: true, brewerSteamId: traitor.SteamId, out string warning));
            Assert.False(string.IsNullOrWhiteSpace(warning));
            Assert.False(traitor.HasDrunkBanquetMead);
            Assert.Equal(80f, traitor.ShadowHp, 3);
            Assert.Equal(0UL, traitor.PoisonedByMeadBrewerSteamId);

            // Innocent receives +15 HP alibi immediately (50 -> 65 HP)
            innocent.ShadowHp = 50f;
            Assert.True(fsm.TryApplyBanquetMeadDrink(innocent.SteamId, isPoisoned: true, brewerSteamId: traitor.SteamId, out _));
            Assert.Equal(65f, innocent.ShadowHp, 3);
            Assert.True(innocent.HasDrunkBanquetMead);
            Assert.Equal(traitor.SteamId, innocent.PoisonedByMeadBrewerSteamId);

            // Zero damage during the 8s delay window
            fsm.TickForTest(7.5f);
            Assert.True(innocent.IsAlive);
            Assert.Equal(65f, innocent.ShadowHp, 3);

            // First tick fires at t + 8s for 10.5 HP damage (65 -> 54.5 HP)
            fsm.TickForTest(0.5f);
            Assert.True(innocent.IsAlive);
            Assert.Equal(54.5f, innocent.ShadowHp, 3);

            // Second tick at t + 9s deals another 10.5 HP (54.5 -> 44 HP)
            fsm.TickForTest(1.0f);
            Assert.True(innocent.IsAlive);
            Assert.Equal(44f, innocent.ShadowHp, 3);

            // Subsequent ticks kill the victim and attribute "Venom-Laced Mead" to the brewer
            for (int sec = 0; sec < 8 && innocent.IsAlive; sec++)
            {
                fsm.TickForTest(1.0f);
            }

            Assert.False(innocent.IsAlive);
            Assert.Equal(0f, innocent.ShadowHp, 3);

            CorpseMetadata corpse = fsm.Corpses.Values.Single(c => c.VictimSteamId == innocent.SteamId);
            Assert.Equal(traitor.SteamId, corpse.KillerSteamId);
            Assert.Equal("Venom-Laced Mead", corpse.WeaponName);
        }

        [Fact]
        public void BanquetMead_CurePlayerMeadPoison_ClearsActivePoisonSoSubsequentTicksDealZeroDamage()
        {
            RoundStateMachine fsm = CreateFsm(mode: TttGameMode.ClassicTtt, enableExtraRoles: false);
            SeedPlayers(fsm, 6, 76561198093600000UL);
            fsm.SimulatedWorldTime = 100f;
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState traitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);
            List<PlayerSessionState> innocents = fsm.Sessions.Values
                .Where(s => s.Role == TttRole.Innocent)
                .ToList();
            Assert.True(innocents.Count >= 2);

            // Case 1: Cure after poison ticks have already started
            PlayerSessionState activeVictim = innocents[0];
            activeVictim.ShadowHp = 70f;
            Assert.True(fsm.TryApplyBanquetMeadDrink(activeVictim.SteamId, isPoisoned: true, brewerSteamId: traitor.SteamId, out _));
            Assert.Equal(85f, activeVictim.ShadowHp, 3);

            fsm.TickForTest(8.0f);
            Assert.Equal(74.5f, activeVictim.ShadowHp, 3);

            Assert.True(fsm.CurePlayerMeadPoison(activeVictim.SteamId));
            Assert.False(fsm.CurePlayerMeadPoison(activeVictim.SteamId));
            Assert.Equal(0UL, activeVictim.PoisonedByMeadBrewerSteamId);
            Assert.Equal(0f, activeVictim.MeadPoisonEndWorldTime, 3);

            for (int sec = 0; sec < 10; sec++)
            {
                fsm.TickForTest(1.0f);
            }

            Assert.True(activeVictim.IsAlive);
            Assert.Equal(74.5f, activeVictim.ShadowHp, 3);

            // Case 2: Cure during the 8s delay window before first tick
            PlayerSessionState delayedVictim = innocents[1];
            delayedVictim.ShadowHp = 60f;
            Assert.True(fsm.TryApplyBanquetMeadDrink(delayedVictim.SteamId, isPoisoned: true, brewerSteamId: traitor.SteamId, out _));
            Assert.Equal(75f, delayedVictim.ShadowHp, 3);

            fsm.TickForTest(3.0f);
            Assert.True(fsm.CurePlayerMeadPoison(delayedVictim.SteamId));

            for (int sec = 0; sec < 12; sec++)
            {
                fsm.TickForTest(1.0f);
            }

            Assert.True(delayedVictim.IsAlive);
            Assert.Equal(75f, delayedVictim.ShadowHp, 3);
        }

        // ------------------------------------------------------------------
        // 4. Odin's Raven Horn
        // ------------------------------------------------------------------

        [Fact]
        public void OdinRavenHorn_ShopAvailabilityAllowsDetectiveAndEightItemJackalShop_DeniesTraitorAndInnocent()
        {
            IReadOnlyList<ShopItemDef> catalog = VikingArsenalFactory.GetShopCatalog();
            Assert.Equal(22, catalog.Count);

            ShopItemDef ravenHorn = catalog.Single(i => i.ItemId == TttShopItemIds.OdinRavenHorn);
            Assert.Equal(ShopRoleRestriction.DetectiveOnly, ravenHorn.Restriction);

            Assert.True(ShopTransactionService.IsItemAvailableForRole(ravenHorn, TttRole.Detective));
            Assert.True(ShopTransactionService.IsItemAvailableForRole(ravenHorn, TttRole.Jackal));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(ravenHorn, TttRole.Traitor));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(ravenHorn, TttRole.Innocent));

            var expectedJackalShop = new HashSet<string>(StringComparer.Ordinal)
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

            List<string> actualJackalShop = catalog
                .Where(item => ShopTransactionService.IsItemAvailableForRole(item, TttRole.Jackal))
                .Select(item => item.ItemId)
                .ToList();

            Assert.Equal(8, actualJackalShop.Count);
            foreach (string expectedId in expectedJackalShop)
            {
                Assert.Contains(expectedId, actualJackalShop);
            }
        }

        [Fact]
        public void RoundStateMachine_OdinRavenScout_DecrementsUsesEnforces25sCooldownAndCancelsImmediately()
        {
            RoundStateMachine fsm = CreateFsm(
                mode: TttGameMode.ClassicTtt,
                enableExtraRoles: false,
                minPlayersForDetective: 8);
            SeedPlayers(fsm, 8, 76561198093700000UL);
            fsm.SimulatedWorldTime = 50f;
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState detective = fsm.Sessions.Values.Single(s => s.Role == TttRole.Detective);
            PlayerSessionState traitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);
            PlayerSessionState innocent = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent);

            // Non-Detective/non-Jackal roles rejected even with charges
            traitor.RavenHornUsesRemaining = 2;
            innocent.RavenHornUsesRemaining = 2;
            Assert.False(fsm.TryStartRavenScout(traitor.SteamId, out _));
            Assert.False(fsm.TryStartRavenScout(innocent.SteamId, out _));

            // Detective with 0 charges rejected
            detective.RavenHornUsesRemaining = 0;
            Assert.False(fsm.TryStartRavenScout(detective.SteamId, out _));

            // Grant 2 uses and start scout
            detective.RavenHornUsesRemaining = 2;
            Assert.True(fsm.TryStartRavenScout(detective.SteamId, out string startError));
            Assert.Equal(string.Empty, startError);
            Assert.Equal(1, detective.RavenHornUsesRemaining);
            Assert.True(detective.RavenScoutActiveUntilWorldTime > fsm.SimulatedWorldTime);
            Assert.Equal(fsm.SimulatedWorldTime + 6f, detective.RavenScoutActiveUntilWorldTime, 3);
            Assert.Equal(fsm.SimulatedWorldTime + 25f, detective.RavenHornCooldownUntilWorldTime, 3);

            // Duplicate start while scouting rejected
            Assert.False(fsm.TryStartRavenScout(detective.SteamId, out _));
            Assert.Equal(1, detective.RavenHornUsesRemaining);

            // CancelRavenScoutIfActive clears active scout state immediately
            fsm.CancelRavenScoutIfActive(detective.SteamId);
            Assert.Equal(0f, detective.RavenScoutActiveUntilWorldTime, 3);

            // Cooldown (25s) prevents immediate reuse
            fsm.TickForTest(10f);
            Assert.False(fsm.TryStartRavenScout(detective.SteamId, out string cooldownError));
            Assert.False(string.IsNullOrWhiteSpace(cooldownError));
            Assert.Equal(1, detective.RavenHornUsesRemaining);

            // Reuse succeeds once 25s cooldown has elapsed
            fsm.TickForTest(15.5f);
            Assert.True(fsm.TryStartRavenScout(detective.SteamId, out _));
            Assert.Equal(0, detective.RavenHornUsesRemaining);
            Assert.True(detective.RavenScoutActiveUntilWorldTime > fsm.SimulatedWorldTime);

            // Taking damage also cancels active scout immediately
            fsm.ApplyServerHazardDamage(detective.SteamId, 10f, traitor.SteamId, "Huntsman Bow", ignoreArmor: true);
            Assert.Equal(0f, detective.RavenScoutActiveUntilWorldTime, 3);

            // Jackal can also activate and cancel Raven Scout
            RoundStateMachine jackalFsm = CreateFsm(mode: TttGameMode.JackalHunt, enableExtraRoles: false);
            SeedPlayers(jackalFsm, 4, 76561198093800000UL);
            jackalFsm.SimulatedWorldTime = 40f;
            jackalFsm.ForceStartPrepForTest();
            jackalFsm.ForceStartActiveForTest();

            PlayerSessionState jackal = jackalFsm.Sessions.Values.Single(s => s.Role == TttRole.Jackal);
            jackal.RavenHornUsesRemaining = 2;
            Assert.True(jackalFsm.TryStartRavenScout(jackal.SteamId, out _));
            Assert.Equal(1, jackal.RavenHornUsesRemaining);
            Assert.True(jackal.RavenScoutActiveUntilWorldTime > jackalFsm.SimulatedWorldTime);

            jackalFsm.CancelRavenScoutIfActive(jackal.SteamId);
            Assert.Equal(0f, jackal.RavenScoutActiveUntilWorldTime, 3);
        }

        // ------------------------------------------------------------------
        // 5. Ward Stone & New Chaos Mutators
        // ------------------------------------------------------------------

        [Fact]
        public void WardStoneAndNewChaosMutators_DistinctPowerOfTwoFlagsAndRoleRestrictions()
        {
            RoundMutator[] newMutators =
            {
                RoundMutator.AshlandsCinderStorm,
                RoundMutator.ForsakenEikthyrRush,
                RoundMutator.DraugrValkyriePact
            };

            RoundMutator[] legacyMutators =
            {
                RoundMutator.GoldenCrossbowsOnly,
                RoundMutator.LowGravityValkyrieLeap,
                RoundMutator.NiflheimDenseMist,
                RoundMutator.DoubleTraitorsParanoia,
                RoundMutator.SpeedHaste
            };

            RoundMutator allLegacyMask = RoundMutator.None;
            foreach (RoundMutator legacy in legacyMutators)
            {
                allLegacyMask |= legacy;
            }

            var seenBits = new HashSet<ushort>();
            foreach (RoundMutator mutator in newMutators)
            {
                Assert.True(Enum.IsDefined(typeof(RoundMutator), mutator));
                ushort bits = (ushort)mutator;
                Assert.NotEqual(0, bits);
                Assert.Equal(0, bits & (bits - 1)); // single power-of-two bit
                Assert.True(seenBits.Add(bits), $"Mutator {mutator} collides with another v3.3 mutator flag.");
                Assert.Equal(RoundMutator.None, mutator & allLegacyMask);
            }

            // All 3 new mutators parse cleanly through MapRotationAndVoteManager
            List<RoundMutator> parsed = MapRotationAndVoteManager.ParseAllowedMutators(
                "AshlandsCinderStorm,ForsakenEikthyrRush,DraugrValkyriePact");
            Assert.Equal(3, parsed.Count);
            Assert.Contains(RoundMutator.AshlandsCinderStorm, parsed);
            Assert.Contains(RoundMutator.ForsakenEikthyrRush, parsed);
            Assert.Contains(RoundMutator.DraugrValkyriePact, parsed);

            // WardStone is DetectiveOnly in catalog and ShopTransactionService.IsItemAvailableForRole
            IReadOnlyList<ShopItemDef> catalog = VikingArsenalFactory.GetShopCatalog();
            ShopItemDef wardStone = catalog.Single(i => i.ItemId == TttShopItemIds.WardStone);
            Assert.Equal(ShopRoleRestriction.DetectiveOnly, wardStone.Restriction);
            Assert.True(ShopTransactionService.IsItemAvailableForRole(wardStone, TttRole.Detective));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(wardStone, TttRole.Traitor));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(wardStone, TttRole.Jackal));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(wardStone, TttRole.Innocent));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(wardStone, TttRole.Swapper));

            // PoisonedMead is TraitorOnly in catalog and ShopTransactionService.IsItemAvailableForRole
            ShopItemDef poisonedMead = catalog.Single(i => i.ItemId == TttShopItemIds.PoisonedMead);
            Assert.Equal(ShopRoleRestriction.TraitorOnly, poisonedMead.Restriction);
            Assert.True(ShopTransactionService.IsItemAvailableForRole(poisonedMead, TttRole.Traitor));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(poisonedMead, TttRole.Detective));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(poisonedMead, TttRole.Jackal));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(poisonedMead, TttRole.Innocent));
        }
    }
}
