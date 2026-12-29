using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ValheimTTT.Arena;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.Server;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class ExpansionsV34Tests
    {
        private static RoundStateMachine CreateFsm(
            TttGameMode mode = TttGameMode.ClassicTtt,
            bool enableExtraRoles = true,
            int minPlayersForExtraRole = 7,
            int minPlayersForDetective = 8,
            float extraRoleChance = 1.0f,
            TttRole? forcedExtraRole = null,
            RoundMutator? forcedMutators = null)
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
            fsm.ForcedNextMutators = forcedMutators;
            fsm.RoleRngOverrideForTest = () => 0.1;
            fsm.Initialize();
            return fsm;
        }

        private static void SeedPlayers(RoundStateMachine fsm, int count, ulong baseSteamId = 76561198094000000UL)
        {
            for (int i = 0; i < count; i++)
            {
                fsm.AddOrUpdateSessionForTest(baseSteamId + (ulong)i, 600L + i, $"V34Viking{i}", karma: 1000);
            }
        }

        // ------------------------------------------------------------------
        // 1. Harpoon Dynamic Firewall Ceilings (CompetitiveHardcore & Chaos)
        // ------------------------------------------------------------------

        [Fact]
        public void HarpoonDynamicFirewallCeilings_AcceptCompetitiveHardcoreAndChaosHeadshots()
        {
            try
            {
                WeaponStatRegistry.ResetBalanceOverrides();

                // CompetitiveHardcore: 1.15x weapon dmg * 2.25x headshot = 250 * 1.15 * 2.25 = 646.875f
                float hardcoreHarpoonCap = WeaponStatRegistry.ComputeMaxAllowedHarpoonDamage(1.15f, 2.25f);
                Assert.True(
                    hardcoreHarpoonCap >= 646.9f,
                    $"Expected CompetitiveHardcore Harpoon cap >= 646.9f, got {hardcoreHarpoonCap}.");

                // Chaos: 1.25x weapon dmg * 2.0x headshot = 250 * 1.25 * 2.0 = 625.0f
                float chaosHarpoonCap = WeaponStatRegistry.ComputeMaxAllowedHarpoonDamage(1.25f, 2.0f);
                Assert.True(
                    chaosHarpoonCap >= 625.0f,
                    $"Expected Chaos Harpoon cap >= 625.0f, got {chaosHarpoonCap}.");

                float hardcoreMaxMelee = WeaponStatRegistry.ComputeMaxAllowedMeleeDamage(1.15f, TttGameMode.ClassicTtt, RoundMutator.None);
                float hardcoreMaxRanged = WeaponStatRegistry.ComputeMaxAllowedRangedDamage(1.15f, 2.25f, TttGameMode.ClassicTtt, RoundMutator.None);
                float classicMeleeDist = WeaponStatRegistry.ComputeMaxAllowedMeleeDistance(TttGameMode.ClassicTtt, RoundMutator.None);

                // CompetitiveHardcore Harpoon headshot (646.875f) accepted & consumed (not rejected as backstab_unauthorized)
                bool hardcoreAllowed = HandleRoutedRpcFirewall.EvaluateDamageSecurity(
                    RoundPhase.Active,
                    senderIsKnownPlayer: true,
                    senderIsAlive: true,
                    isSelfTarget: false,
                    hasAssassinDagger: false,
                    hasHarpoon: true,
                    attackerToVictimDistMeters: 18f,
                    rawTotalDamage: 646.875f,
                    out float hardcoreValidated,
                    out bool hardcoreConsumeDagger,
                    out bool hardcoreConsumeHarpoon,
                    out bool hardcoreDeadOrPhase,
                    isRanged: true,
                    isRearConeValid: false,
                    maxMeleeDamage: hardcoreMaxMelee,
                    maxRangedDamage: hardcoreMaxRanged,
                    maxMeleeDistanceMeters: classicMeleeDist,
                    enforceWeaponCapability: true,
                    attackerHasRangedWeapon: false,
                    hasGlobalRangedAccess: false,
                    out string hardcoreRejectReason,
                    maxHarpoonDamage: hardcoreHarpoonCap);

                Assert.True(hardcoreAllowed, $"CompetitiveHardcore Harpoon headshot was rejected: '{hardcoreRejectReason}'.");
                Assert.Equal(string.Empty, hardcoreRejectReason);
                Assert.True(hardcoreConsumeHarpoon);
                Assert.False(hardcoreConsumeDagger);
                Assert.False(hardcoreDeadOrPhase);
                Assert.Equal(260f, hardcoreValidated, 3);

                // Chaos Harpoon headshot (625.0f) accepted & consumed (not rejected as backstab_unauthorized)
                float chaosMaxMelee = WeaponStatRegistry.ComputeMaxAllowedMeleeDamage(1.25f, TttGameMode.ClassicTtt, RoundMutator.None);
                float chaosMaxRanged = WeaponStatRegistry.ComputeMaxAllowedRangedDamage(1.25f, 2.0f, TttGameMode.ClassicTtt, RoundMutator.None);

                bool chaosAllowed = HandleRoutedRpcFirewall.EvaluateDamageSecurity(
                    RoundPhase.Active,
                    senderIsKnownPlayer: true,
                    senderIsAlive: true,
                    isSelfTarget: false,
                    hasAssassinDagger: false,
                    hasHarpoon: true,
                    attackerToVictimDistMeters: 22f,
                    rawTotalDamage: 625.0f,
                    out float chaosValidated,
                    out bool chaosConsumeDagger,
                    out bool chaosConsumeHarpoon,
                    out bool chaosDeadOrPhase,
                    isRanged: true,
                    isRearConeValid: false,
                    maxMeleeDamage: chaosMaxMelee,
                    maxRangedDamage: chaosMaxRanged,
                    maxMeleeDistanceMeters: classicMeleeDist,
                    enforceWeaponCapability: true,
                    attackerHasRangedWeapon: false,
                    hasGlobalRangedAccess: false,
                    out string chaosRejectReason,
                    maxHarpoonDamage: chaosHarpoonCap);

                Assert.True(chaosAllowed, $"Chaos Harpoon headshot was rejected: '{chaosRejectReason}'.");
                Assert.Equal(string.Empty, chaosRejectReason);
                Assert.True(chaosConsumeHarpoon);
                Assert.False(chaosConsumeDagger);
                Assert.False(chaosDeadOrPhase);
                Assert.Equal(260f, chaosValidated, 3);

                // Sanity check: without Harpoon ownership, a 646.9f ranged packet is still blocked as backstab_unauthorized
                bool spoofedAllowed = HandleRoutedRpcFirewall.EvaluateDamageSecurity(
                    RoundPhase.Active,
                    senderIsKnownPlayer: true,
                    senderIsAlive: true,
                    isSelfTarget: false,
                    hasAssassinDagger: false,
                    hasHarpoon: false,
                    attackerToVictimDistMeters: 18f,
                    rawTotalDamage: 646.9f,
                    out _,
                    out _,
                    out _,
                    out _,
                    isRanged: true,
                    isRearConeValid: false,
                    maxMeleeDamage: hardcoreMaxMelee,
                    maxRangedDamage: hardcoreMaxRanged,
                    maxMeleeDistanceMeters: classicMeleeDist,
                    enforceWeaponCapability: true,
                    attackerHasRangedWeapon: true,
                    hasGlobalRangedAccess: false,
                    out string spoofedRejectReason,
                    maxHarpoonDamage: hardcoreHarpoonCap);

                Assert.False(spoofedAllowed);
                Assert.Equal("backstab_unauthorized", spoofedRejectReason);

                // Range & capability helpers
                Assert.Equal(38f, WeaponStatRegistry.GetServerMaxRangeForWeapon(TttShopItemIds.Harpoon), 3);
                Assert.True(WeaponStatRegistry.IsRangedCapableWeapon(TttShopItemIds.Harpoon));
                Assert.False(WeaponStatRegistry.IsRangedCapableWeapon(TttWeaponIds.Crowbar));
            }
            finally
            {
                WeaponStatRegistry.ResetBalanceOverrides();
            }
        }

        // ------------------------------------------------------------------
        // 2. Live Balance Studio (TttBalanceConfig + WeaponStatRegistry)
        // ------------------------------------------------------------------

        [Fact]
        public void TttBalanceConfig_JsonRoundTripAndNaNNegativeClamping_WorkDeterministically()
        {
            var original = new TttBalanceData
            {
                SchemaVersion = 1,
                MeadHealHp = 22f,
                MeadDelaySec = 6.5f,
                MeadPoisonDps = 12.5f,
                MeadPoisonDurationSec = 11f,
                RavenFlightSec = 9f,
                RavenCooldownSec = 30f,
                RavenUses = 3,
                RavenTetherRadius = 48f,
                WardRadiusMeters = 18.5f,
                WardCooldownSec = 6f,
                C4BlastRadius = 15f,
                C4BaseDamage = 280f,
                MediumEchoRange = 26f,
                MediumEchoInterval = 8f,
                MediumWitnessRadius = 17f,
                CinderStormInterval = 35f,
                CinderStormDuration = 12f,
                CinderStormDps = 5.5f,
                DraugrRiseDelaySec = 40f,
                DraugrMaxThralls = 5,
                JackalKillsPerCredit = 1,
                JackalAllowedShopItemIds = new List<string>
                {
                    TttShopItemIds.BodyArmor,
                    TttShopItemIds.Radar,
                    TttShopItemIds.OdinRavenHorn
                }
            };
            original.Weapons[TttWeaponIds.Arbalest] = new WeaponBalanceOverride
            {
                Pierce = 75f,
                ProjectileVel = 240f,
                ReloadTimeOverride = 1.75f,
                ServerMaxRangeMeters = 135f
            };
            original.Weapons[TttWeaponIds.Blunderbuss] = new WeaponBalanceOverride
            {
                Pierce = 11f,
                ProjectilesCount = 10,
                MovementModifier = -0.12f
            };

            string json = TttBalanceConfig.SerializeToJson(original);
            Assert.False(string.IsNullOrWhiteSpace(json));

            Assert.True(TttBalanceConfig.TryDeserializeFromJson(json, out TttBalanceData decoded, out string err));
            Assert.Equal(string.Empty, err);
            Assert.Equal(original.MeadHealHp, decoded.MeadHealHp, 3);
            Assert.Equal(original.MeadDelaySec, decoded.MeadDelaySec, 3);
            Assert.Equal(original.MeadPoisonDps, decoded.MeadPoisonDps, 3);
            Assert.Equal(original.MeadPoisonDurationSec, decoded.MeadPoisonDurationSec, 3);
            Assert.Equal(original.RavenFlightSec, decoded.RavenFlightSec, 3);
            Assert.Equal(original.RavenCooldownSec, decoded.RavenCooldownSec, 3);
            Assert.Equal(original.RavenUses, decoded.RavenUses);
            Assert.Equal(original.RavenTetherRadius, decoded.RavenTetherRadius, 3);
            Assert.Equal(original.WardRadiusMeters, decoded.WardRadiusMeters, 3);
            Assert.Equal(original.C4BaseDamage, decoded.C4BaseDamage, 3);
            Assert.Equal(original.CinderStormDps, decoded.CinderStormDps, 3);
            Assert.Equal(original.DraugrMaxThralls, decoded.DraugrMaxThralls);
            Assert.Equal(original.JackalKillsPerCredit, decoded.JackalKillsPerCredit);
            Assert.Equal(3, decoded.JackalAllowedShopItemIds.Count);
            Assert.True(decoded.IsJackalShopItemAllowed(TttShopItemIds.OdinRavenHorn));
            Assert.False(decoded.IsJackalShopItemAllowed(TttShopItemIds.RunicC4));

            Assert.True(decoded.Weapons.TryGetValue(TttWeaponIds.Arbalest, out WeaponBalanceOverride? arbOv));
            Assert.NotNull(arbOv);
            Assert.Equal(75f, arbOv!.Pierce!.Value, 3);
            Assert.Equal(240f, arbOv.ProjectileVel!.Value, 3);
            Assert.Equal(1.75f, arbOv.ReloadTimeOverride!.Value, 3);
            Assert.Equal(135f, arbOv.ServerMaxRangeMeters!.Value, 3);

            Assert.True(decoded.Weapons.TryGetValue(TttWeaponIds.Blunderbuss, out WeaponBalanceOverride? blundOv));
            Assert.NotNull(blundOv);
            Assert.Equal(11f, blundOv!.Pierce!.Value, 3);
            Assert.Equal(10, blundOv.ProjectilesCount!.Value);
            Assert.Equal(-0.12f, blundOv.MovementModifier!.Value, 3);

            // NaN, Infinity, and negative / out-of-range values clamp cleanly
            var dirty = new TttBalanceData
            {
                SchemaVersion = -4,
                MeadHealHp = -25f,
                MeadDelaySec = float.NegativeInfinity,
                MeadPoisonDps = float.NaN,
                MeadPoisonDurationSec = float.PositiveInfinity,
                RavenFlightSec = -3f,
                RavenUses = -9,
                WardRadiusMeters = 5000f,
                C4BaseDamage = -100f,
                JackalKillsPerCredit = 0,
                DraugrMaxThralls = 999
            };
            dirty.Weapons[TttWeaponIds.Arbalest] = new WeaponBalanceOverride
            {
                Pierce = float.NaN,
                Slash = -42f,
                Blunt = 9999f,
                Fire = float.PositiveInfinity,
                ProjectilesCount = -5,
                MaxStack = 500,
                MovementModifier = -10f
            };

            TttBalanceData sanitized = TttBalanceConfig.Sanitize(dirty);
            Assert.Equal(1, sanitized.SchemaVersion);
            Assert.Equal(0f, sanitized.MeadHealHp, 3);
            Assert.Equal(8f, sanitized.MeadDelaySec, 3);
            Assert.Equal(10.5f, sanitized.MeadPoisonDps, 3);
            Assert.Equal(10f, sanitized.MeadPoisonDurationSec, 3);
            Assert.Equal(1f, sanitized.RavenFlightSec, 3);
            Assert.Equal(0, sanitized.RavenUses);
            Assert.Equal(80f, sanitized.WardRadiusMeters, 3);
            Assert.Equal(10f, sanitized.C4BaseDamage, 3);
            Assert.Equal(1, sanitized.JackalKillsPerCredit);
            Assert.Equal(20, sanitized.DraugrMaxThralls);

            WeaponBalanceOverride cleanArb = sanitized.Weapons[TttWeaponIds.Arbalest];
            Assert.Null(cleanArb.Pierce);
            Assert.Null(cleanArb.Fire);
            Assert.Equal(0f, cleanArb.Slash!.Value, 3);
            Assert.Equal(2000f, cleanArb.Blunt!.Value, 3);
            Assert.Equal(1, cleanArb.ProjectilesCount!.Value);
            Assert.Equal(99, cleanArb.MaxStack!.Value);
            Assert.Equal(-0.75f, cleanArb.MovementModifier!.Value, 3);

            // Invalid JSON rejected gracefully
            Assert.False(TttBalanceConfig.TryDeserializeFromJson("", out _, out _));
            Assert.False(TttBalanceConfig.TryDeserializeFromJson("[1,2,3]", out _, out _));
        }

        [Fact]
        public void TttBalanceConfig_DeflateRoundTripAndArbalestOverride_UpdatesRangedCeilingAndResetsCleanly()
        {
            try
            {
                TttBalanceConfig.ResetToDefaults(saveToDisk: false, out _);
                WeaponStatRegistry.ResetBalanceOverrides();

                float baselineMaxRanged = WeaponStatRegistry.ComputeMaxAllowedRangedDamage(
                    1.0f,
                    2.0f,
                    TttGameMode.ClassicTtt,
                    RoundMutator.None);
                Assert.Equal(120f, baselineMaxRanged, 3);

                var custom = new TttBalanceData
                {
                    WardRadiusMeters = 21f,
                    MeadPoisonDps = 11.5f
                };
                custom.Weapons[TttWeaponIds.Arbalest] = new WeaponBalanceOverride
                {
                    Pierce = 75f
                };

                byte[] compressed = TttBalanceConfig.ToCompressedBytes(custom);
                Assert.NotNull(compressed);
                Assert.True(compressed.Length > 0);

                Assert.True(TttBalanceConfig.ApplyCompressedBytes(compressed));
                Assert.Equal(21f, TttBalanceConfig.Current.WardRadiusMeters, 3);
                Assert.Equal(11.5f, TttBalanceConfig.Current.MeadPoisonDps, 3);

                Assert.True(WeaponStatRegistry.TryGet(TttWeaponIds.Arbalest, out WeaponStatProfile buffedArbalest));
                Assert.Equal(75f, buffedArbalest.Pierce, 3);

                // Custom Arbalest 75f pierce dynamically increases ranged ceiling: (75 * 1.0 * 2.0) + 10 = 160f
                float buffedMaxRanged = WeaponStatRegistry.ComputeMaxAllowedRangedDamage(
                    1.0f,
                    2.0f,
                    TttGameMode.ClassicTtt,
                    RoundMutator.None);
                Assert.Equal(160f, buffedMaxRanged, 3);
                Assert.True(buffedMaxRanged > baselineMaxRanged);

                // Invalid compressed payloads return false without throwing
                Assert.False(TttBalanceConfig.ApplyCompressedBytes(Array.Empty<byte>()));
                Assert.False(TttBalanceConfig.ApplyCompressedBytes(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }));

                // Resetting via WeaponStatRegistry.ResetBalanceOverrides restores 55f pierce & 120f ceiling
                WeaponStatRegistry.ResetBalanceOverrides();
                Assert.True(WeaponStatRegistry.TryGet(TttWeaponIds.Arbalest, out WeaponStatProfile restoredArbalest));
                Assert.Equal(55f, restoredArbalest.Pierce, 3);
                Assert.Equal(
                    baselineMaxRanged,
                    WeaponStatRegistry.ComputeMaxAllowedRangedDamage(1.0f, 2.0f, TttGameMode.ClassicTtt, RoundMutator.None),
                    3);
            }
            finally
            {
                TttBalanceConfig.ResetToDefaults(saveToDisk: false, out _);
                WeaponStatRegistry.ResetBalanceOverrides();
            }
        }

        // ------------------------------------------------------------------
        // 3. Profile Manager (TttProfileManager)
        // ------------------------------------------------------------------

        [Fact]
        public void TttProfileManager_SaveListLoadDeleteAndSanitize_RestoresRulesAndBalance()
        {
            string tempRoot = Path.Combine(
                Path.GetTempPath(),
                "ValheimTTT_ProfileTests_" + Guid.NewGuid().ToString("N"));

            try
            {
                // Sanitization tests
                Assert.Equal(string.Empty, TttProfileManager.SanitizeProfileName(null));
                Assert.Equal(string.Empty, TttProfileManager.SanitizeProfileName("   "));
                Assert.Equal(string.Empty, TttProfileManager.SanitizeProfileName("!@#$%^&*()"));
                Assert.Equal("etcpasswd", TttProfileManager.SanitizeProfileName("../../etc/passwd"));
                Assert.Equal("Friday_Night-2026", TttProfileManager.SanitizeProfileName("  Friday_Night-2026! "));
                string longName = new string('a', 64);
                Assert.Equal(TttProfileManager.MaxProfileNameLength, TttProfileManager.SanitizeProfileName(longName).Length);

                // Invalid names rejected by Save/Load/Delete
                Assert.False(TttProfileManager.SaveProfile("!!!", null, new TttBalanceData(), out _, tempRoot));
                Assert.False(TttProfileManager.TryLoadProfile("///", out _, out _, out _, tempRoot));
                Assert.False(TttProfileManager.DeleteProfile("...", out _, tempRoot));

                // Empty directory lists zero profiles
                Assert.Empty(TttProfileManager.ListProfiles(tempRoot));

                var rules = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["PrepSeconds"] = "20",
                    ["RoundSeconds"] = "240",
                    ["EnableModeVote"] = "true",
                    ["ActiveArenaName"] = "AshlandsCitadel",
                    ["WeaponDamageMultiplier"] = "1.15"
                };

                var balance = new TttBalanceData
                {
                    MeadPoisonDps = 13.5f,
                    WardRadiusMeters = 19f,
                    JackalKillsPerCredit = 1
                };
                balance.Weapons[TttWeaponIds.Arbalest] = new WeaponBalanceOverride
                {
                    Pierce = 70f,
                    ProjectileVel = 225f
                };

                Assert.True(TttProfileManager.SaveProfile("Comp_Night!", rules, balance, out string saveFb, tempRoot));
                Assert.Contains("Comp_Night", saveFb);
                Assert.True(TttProfileManager.SaveProfile("AlphaFun", null, new TttBalanceData(), out _, tempRoot));

                List<string> profiles = TttProfileManager.ListProfiles(tempRoot);
                Assert.Equal(new[] { "AlphaFun", "Comp_Night" }, profiles);

                Assert.True(TttProfileManager.TryLoadProfile(
                    "Comp_Night",
                    out Dictionary<string, string> loadedRules,
                    out TttBalanceData loadedBalance,
                    out string loadFb,
                    tempRoot));
                Assert.Contains("Comp_Night", loadFb);

                Assert.Equal("20", loadedRules["PrepSeconds"]);
                Assert.Equal("240", loadedRules["RoundSeconds"]);
                Assert.Equal("true", loadedRules["EnableModeVote"]);
                Assert.Equal("AshlandsCitadel", loadedRules["ActiveArenaName"]);
                Assert.Equal("1.15", loadedRules["WeaponDamageMultiplier"]);

                Assert.Equal(13.5f, loadedBalance.MeadPoisonDps, 3);
                Assert.Equal(19f, loadedBalance.WardRadiusMeters, 3);
                Assert.Equal(1, loadedBalance.JackalKillsPerCredit);
                Assert.True(loadedBalance.Weapons.TryGetValue(TttWeaponIds.Arbalest, out WeaponBalanceOverride? loadedArb));
                Assert.NotNull(loadedArb);
                Assert.Equal(70f, loadedArb!.Pierce!.Value, 3);
                Assert.Equal(225f, loadedArb.ProjectileVel!.Value, 3);

                // Delete profile and confirm removal
                Assert.True(TttProfileManager.DeleteProfile("Comp_Night", out string delFb, tempRoot));
                Assert.Contains("Comp_Night", delFb);
                Assert.Equal(new[] { "AlphaFun" }, TttProfileManager.ListProfiles(tempRoot));
                Assert.False(TttProfileManager.TryLoadProfile("Comp_Night", out _, out _, out _, tempRoot));
                Assert.False(TttProfileManager.DeleteProfile("Comp_Night", out _, tempRoot));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        // ------------------------------------------------------------------
        // 4. Complete BuildCurrentConfigSnapshot()
        // ------------------------------------------------------------------

        [Fact]
        public void RoundStateMachine_BuildCurrentConfigSnapshot_PreservesLiveModeMutatorArenaVotePauseAndUiBindings()
        {
            RoundMutator expectedMutators = RoundMutator.AshlandsCinderStorm | RoundMutator.DraugrValkyriePact;
            RoundStateMachine fsm = CreateFsm(
                mode: TttGameMode.Hunter,
                enableExtraRoles: false,
                forcedMutators: expectedMutators);
            fsm.Settings.ActiveArenaName = "AshlandsCitadel";
            fsm.Settings.EnableModeVote = true;
            fsm.Settings.AllowedGameModes = "ClassicTtt,Hunter,Infection";
            fsm.Settings.TraitorRatio = 0.30f;
            fsm.Settings.TraitorStartingCredits = 3;
            fsm.Settings.DetectiveStartingCredits = 2;

            SeedPlayers(fsm, 6, 76561198094100000UL);
            fsm.SimulatedWorldTime = 50f;
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            TttConfigSnapshotPacket activeSnap = fsm.BuildCurrentConfigSnapshot();
            Assert.Equal(TttGameMode.Hunter, activeSnap.ActiveGameMode);
            Assert.Equal(expectedMutators, activeSnap.ActiveMutator);
            Assert.Equal("AshlandsCitadel", activeSnap.ActiveArenaName);
            Assert.True(activeSnap.EnableModeVote);
            Assert.False(activeSnap.RoundPaused);
            Assert.Equal(10f, activeSnap.HealingStationTickHp, 3);
            Assert.Equal(TttConstants.NameplateMaxDistance, activeSnap.NameplateMaxDistance, 3);
            Assert.Equal(TttConstants.NameplateMinAimDot, activeSnap.NameplateMinAimDot, 4);
            Assert.Equal(0.30f, activeSnap.TraitorRatio, 3);
            Assert.Equal(3, activeSnap.TraitorStartingCredits);
            Assert.Equal(2, activeSnap.DetectiveStartingCredits);

            // AdminPauseRound / AdminResumeRound toggle RoundPaused in snapshot & binary sync
            fsm.AdminPauseRound();
            TttConfigSnapshotPacket pausedSnap = fsm.BuildCurrentConfigSnapshot();
            Assert.True(pausedSnap.RoundPaused);
            Assert.Equal(TttGameMode.Hunter, pausedSnap.ActiveGameMode);
            Assert.Equal(expectedMutators, pausedSnap.ActiveMutator);
            Assert.Equal("AshlandsCitadel", pausedSnap.ActiveArenaName);
            Assert.True(pausedSnap.EnableModeVote);

            // Verify binary serialization & TttEffectiveConfig preserve custom HealingStationTickHp / Nameplate* / RoundPaused
            pausedSnap.HealingStationTickHp = 14f;
            pausedSnap.NameplateMaxDistance = 8.5f;
            pausedSnap.NameplateMinAimDot = 0.975f;
            byte[] encoded = UnicastRpcBus.SerializeConfigSnapshot(pausedSnap);
            TttConfigSnapshotPacket decoded = UnicastRpcBus.DeserializeConfigSnapshot(encoded);

            Assert.Equal(TttGameMode.Hunter, decoded.ActiveGameMode);
            Assert.Equal(expectedMutators, decoded.ActiveMutator);
            Assert.Equal("AshlandsCitadel", decoded.ActiveArenaName);
            Assert.True(decoded.EnableModeVote);
            Assert.True(decoded.RoundPaused);
            Assert.Equal(14f, decoded.HealingStationTickHp, 3);
            Assert.Equal(8.5f, decoded.NameplateMaxDistance, 3);
            Assert.Equal(0.975f, decoded.NameplateMinAimDot, 4);

            try
            {
                TttEffectiveConfig.ApplyServerSnapshot(decoded);
                Assert.True(TttEffectiveConfig.RoundPaused);
                Assert.Equal(14f, TttEffectiveConfig.HealingStationTickHp, 3);
                Assert.Equal(8.5f, TttEffectiveConfig.NameplateMaxDistance, 3);
                Assert.Equal(0.975f, TttEffectiveConfig.NameplateMinAimDot, 4);
            }
            finally
            {
                TttEffectiveConfig.Reset();
            }

            fsm.AdminResumeRound();
            Assert.False(fsm.BuildCurrentConfigSnapshot().RoundPaused);
        }

        // ------------------------------------------------------------------
        // 5. Roof Shelter Detection (IsPositionUnderBlueprintRoofs)
        // ------------------------------------------------------------------

        [Fact]
        public void RoofShelterDetection_SheltersUnder4mTo5m45DegRoofs_ExcludesIronGratesAndTrapdoors()
        {
            var arena = new ArenaDefinition { Name = "V34ShelterTestArena" };

            // 1. 45-degree roof tile positioned at (0, 4.5, 0)
            arena.Pieces.Add(new BlueprintPieceDef
            {
                Prefab = "wood_roof_45",
                PosX = 0f,
                PosY = 4.5f,
                PosZ = 0f,
                ScaleX = 1f,
                ScaleY = 1f,
                ScaleZ = 1f
            });

            // 2. Porous iron_grate overhead at (20, 3.5, 0) -> MUST NOT shelter
            arena.Pieces.Add(new BlueprintPieceDef
            {
                Prefab = "iron_grate",
                PosX = 20f,
                PosY = 3.5f,
                PosZ = 0f,
                ScaleX = 1f,
                ScaleY = 1f,
                ScaleZ = 1f
            });

            // 3. Trapdoor piece tagged with AdditionalInfo = "trapdoor_pit" at (40, 3.5, 0) -> MUST NOT shelter
            arena.Pieces.Add(new BlueprintPieceDef
            {
                Prefab = "wood_floor",
                PosX = 40f,
                PosY = 3.5f,
                PosZ = 0f,
                AdditionalInfo = "trapdoor_pit",
                ScaleX = 1f,
                ScaleY = 1f,
                ScaleZ = 1f
            });

            // 4. Solid upper floor at (60, 3.5, 0) -> DOES shelter
            arena.Pieces.Add(new BlueprintPieceDef
            {
                Prefab = "stone_floor_2x2",
                PosX = 60f,
                PosY = 3.5f,
                PosZ = 0f,
                ScaleX = 1f,
                ScaleY = 1f,
                ScaleZ = 1f
            });

            // 4m-5m 45-deg roof covers center and 2.0m horizontal offset (within 2.6m half-extent)
            Assert.True(RoundStateMachine.IsPositionUnderBlueprintRoofs(0f, 0f, 0f, arena));
            Assert.True(RoundStateMachine.IsPositionUnderBlueprintRoofs(2.0f, 0f, 0f, arena));
            Assert.True(RoundStateMachine.IsPositionUnderBlueprintRoofs(2.0f, 0f, 2.0f, arena));
            Assert.True(RoundStateMachine.IsPositionUnderBlueprintRoofs(-2.0f, 0f, 2.0f, arena));
            // Outside the 2.6m roof footprint is exposed
            Assert.False(RoundStateMachine.IsPositionUnderBlueprintRoofs(3.0f, 0f, 0f, arena));

            // Porous iron_grate does NOT shelter even directly underneath
            Assert.False(RoundStateMachine.IsPositionUnderBlueprintRoofs(20f, 0f, 0f, arena));

            // trapdoor_* piece does NOT shelter even directly underneath
            Assert.False(RoundStateMachine.IsPositionUnderBlueprintRoofs(40f, 0f, 0f, arena));

            // Solid non-trapdoor upper floor DOES shelter
            Assert.True(RoundStateMachine.IsPositionUnderBlueprintRoofs(60f, 0f, 0f, arena));
        }

        // ------------------------------------------------------------------
        // 6. Draugr Thrall Filtering (Spectator Targets & Radar Blips)
        // ------------------------------------------------------------------

        [Fact]
        public void DraugrThrallFiltering_ExcludesThrallsFromSpectatorTargetsAndRadarBlips()
        {
            RoundStateMachine fsm = CreateFsm(mode: TttGameMode.ClassicTtt, enableExtraRoles: false);
            SeedPlayers(fsm, 6, 76561198094200000UL);
            fsm.SimulatedWorldTime = 100f;
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            ulong regularBotSteamId = TttBotManager.ComputeBotSteamId(1);
            ulong thrallSteamId = TttBotManager.BotSteamIdPrefix | 0x0000_D000_0000_0000UL | 1UL;

            Assert.True(TttBotManager.IsDraugrThrallSteamId(thrallSteamId));
            Assert.False(TttBotManager.IsDraugrThrallSteamId(regularBotSteamId));
            Assert.False(TttBotManager.IsDraugrThrallSteamId(76561198094200000UL));

            fsm.AddOrUpdateSessionForTest(regularBotSteamId, 0L, "RegularBot1", karma: 1000);
            fsm.Sessions[regularBotSteamId].IsBot = true;
            fsm.Sessions[regularBotSteamId].IsAlive = true;
            fsm.Sessions[regularBotSteamId].Role = TttRole.Innocent;
            fsm.Sessions[regularBotSteamId].LastX = 111f;
            fsm.Sessions[regularBotSteamId].LastY = 5600f;
            fsm.Sessions[regularBotSteamId].LastZ = 111f;

            fsm.AddOrUpdateSessionForTest(thrallSteamId, 0L, "Draugr Thrall", karma: 1000);
            fsm.Sessions[thrallSteamId].IsBot = true;
            fsm.Sessions[thrallSteamId].IsAlive = true;
            fsm.Sessions[thrallSteamId].Role = TttRole.Infected;
            fsm.Sessions[thrallSteamId].LastX = 222f;
            fsm.Sessions[thrallSteamId].LastY = 5600f;
            fsm.Sessions[thrallSteamId].LastZ = 222f;

            // Spectator target list must include living humans and regular bots, never Draugr Thralls
            List<SpectatorTargetInfo> specTargets = fsm.BuildSpectatorTargets();
            Assert.Contains(specTargets, t => t.SteamId == regularBotSteamId);
            Assert.DoesNotContain(specTargets, t => t.SteamId == thrallSteamId);
            Assert.DoesNotContain(specTargets, t => TttBotManager.IsDraugrThrallSteamId(t.SteamId));

            // Radar blips for a living viewer must exclude Draugr Thralls while including living regular bots
            PlayerSessionState viewer = fsm.Sessions.Values.First(s => !s.IsBot && s.IsAlive);
            List<RadarBlipInfo> blips = fsm.BuildRadarBlipsForViewer(viewer.SteamId);
            Assert.Contains(blips, b => Math.Abs(b.X - 111f) < 0.1f && Math.Abs(b.Z - 111f) < 0.1f);
            Assert.DoesNotContain(blips, b => Math.Abs(b.X - 222f) < 0.1f && Math.Abs(b.Z - 222f) < 0.1f);
        }

        // ------------------------------------------------------------------
        // 7. Phantom Haunt Clear & Venom-Laced Mead Lethality + Swapper Clear
        // ------------------------------------------------------------------

        [Fact]
        public void PhantomHaunt_ClearPhantomHauntForVictim_ClearsBothKillerAndPhantomAndPreventsRevive()
        {
            RoundStateMachine fsm = CreateFsm(
                mode: TttGameMode.ClassicTtt,
                enableExtraRoles: true,
                minPlayersForExtraRole: 7,
                minPlayersForDetective: 8,
                forcedExtraRole: TttRole.Phantom);
            SeedPlayers(fsm, 8, 76561198094300000UL);
            fsm.SimulatedWorldTime = 100f;
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState phantom = fsm.Sessions.Values.Single(s => s.Role == TttRole.Phantom);
            PlayerSessionState traitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);
            PlayerSessionState innocent = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent);

            // Traitor kills Phantom -> haunt link established
            fsm.HandlePlayerDeath(phantom.SteamId, traitor.SteamId, "Marksman Arbalest", 10f, 0f, 5600f, 0f);
            Assert.False(phantom.IsAlive);
            Assert.Equal(phantom.SteamId, traitor.HauntedByPhantomSteamId);
            Assert.Equal(traitor.SteamId, phantom.HauntingKillerSteamId);

            // Destroying/burning the Phantom corpse clears both sides of the haunt link
            fsm.ClearPhantomHauntForVictim(phantom.SteamId, "Corpse Burned");
            Assert.Equal(0UL, traitor.HauntedByPhantomSteamId);
            Assert.Equal(0UL, phantom.HauntingKillerSteamId);

            // Killing the former hauntee afterwards MUST NOT revive the Phantom
            fsm.HandlePlayerDeath(traitor.SteamId, innocent.SteamId, "Huntsman Bow", 12f, 2f, 5600f, 2f);
            Assert.False(traitor.IsAlive);
            Assert.False(phantom.IsAlive);
        }

        [Fact]
        public void VenomLacedMead_Default10Point5DpsFor10sKills100HpDrinkerPreservesBrewerNameAndSwapperClearsPoison()
        {
            try
            {
                TttBalanceConfig.ResetToDefaults(saveToDisk: false, out _);
                Assert.Equal(10.5f, TttBalanceConfig.Current.MeadPoisonDps, 3);
                Assert.Equal(10f, TttBalanceConfig.Current.MeadPoisonDurationSec, 3);

                // Part A: Full 100 HP drinker dies from 10.5 HP/s * 10s = 105 HP total even after initial +15 HP heal,
                // and PoisonedByMeadBrewerName is preserved even if the brewer disconnects before death.
                RoundStateMachine fsm = CreateFsm(
                    mode: TttGameMode.ClassicTtt,
                    enableExtraRoles: false,
                    minPlayersForDetective: 8);
                SeedPlayers(fsm, 8, 76561198094400000UL);
                fsm.SimulatedWorldTime = 100f;
                fsm.ForceStartPrepForTest();
                fsm.ForceStartActiveForTest();

                List<PlayerSessionState> traitors = fsm.Sessions.Values.Where(s => s.Role == TttRole.Traitor).ToList();
                Assert.True(traitors.Count >= 2, "8-player ClassicTtt must have at least 2 Traitors so removing brewer keeps round Active.");

                PlayerSessionState brewer = traitors[0];
                string brewerName = brewer.PlayerName;
                ulong brewerSteamId = brewer.SteamId;
                PlayerSessionState innocent = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent);

                innocent.ShadowHp = 100f;
                Assert.True(fsm.TryApplyBanquetMeadDrink(innocent.SteamId, isPoisoned: true, brewerSteamId: brewerSteamId, out _));
                Assert.Equal(100f, innocent.ShadowHp, 3);
                Assert.Equal(brewerSteamId, innocent.PoisonedByMeadBrewerSteamId);
                Assert.Equal(brewerName, innocent.PoisonedByMeadBrewerName);

                // Brewer disconnects before venom kicks in -> brewer display name remains cached on victim
                fsm.RemoveSessionForTest(brewerSteamId);
                Assert.Equal(RoundPhase.Active, fsm.CurrentPhase);
                Assert.Equal(brewerName, innocent.PoisonedByMeadBrewerName);

                // Zero damage during the 8s delay window
                fsm.TickForTest(7.5f);
                Assert.True(innocent.IsAlive);
                Assert.Equal(100f, innocent.ShadowHp, 3);

                // First tick at t + 8s deals 10.5 HP (100 -> 89.5 HP)
                fsm.TickForTest(0.5f);
                Assert.True(innocent.IsAlive);
                Assert.Equal(89.5f, innocent.ShadowHp, 3);

                // Remaining 9 ticks over 9s deal 9 * 10.5 = 94.5 HP (total 105 HP -> fatal to 100 HP drinker)
                for (int sec = 0; sec < 10 && innocent.IsAlive; sec++)
                {
                    fsm.TickForTest(1.0f);
                }

                Assert.False(innocent.IsAlive);
                Assert.Equal(0f, innocent.ShadowHp, 3);
                CorpseMetadata venomCorpse = fsm.Corpses.Values.Single(c => c.VictimSteamId == innocent.SteamId);
                Assert.Equal(brewerSteamId, venomCorpse.KillerSteamId);
                Assert.Equal("Venom-Laced Mead", venomCorpse.WeaponName);

                // Part B: ExecuteSwapperSoulTrade clears active venom poison so the surviving Swapper takes zero venom damage
                RoundStateMachine swapperFsm = CreateFsm(
                    mode: TttGameMode.ClassicTtt,
                    enableExtraRoles: true,
                    minPlayersForExtraRole: 7,
                    minPlayersForDetective: 8,
                    forcedExtraRole: TttRole.Swapper);
                SeedPlayers(swapperFsm, 8, 76561198094500000UL);
                swapperFsm.SimulatedWorldTime = 100f;
                swapperFsm.ForceStartPrepForTest();
                swapperFsm.ForceStartActiveForTest();

                PlayerSessionState swapper = swapperFsm.Sessions.Values.Single(s => s.Role == TttRole.Swapper);
                PlayerSessionState swapperBrewer = swapperFsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);
                PlayerSessionState swapperKiller = swapperFsm.Sessions.Values.First(s => s.Role == TttRole.Innocent);

                Assert.True(swapperFsm.TryApplyBanquetMeadDrink(swapper.SteamId, isPoisoned: true, brewerSteamId: swapperBrewer.SteamId, out _));
                Assert.Equal(swapperBrewer.SteamId, swapper.PoisonedByMeadBrewerSteamId);
                Assert.Equal(swapperBrewer.PlayerName, swapper.PoisonedByMeadBrewerName);
                Assert.True(swapper.MeadPoisonEndWorldTime > swapperFsm.SimulatedWorldTime);

                // Innocent kills Swapper -> ExecuteSwapperSoulTrade revives Swapper as Innocent and clears active venom
                swapperFsm.HandlePlayerDeath(swapper.SteamId, swapperKiller.SteamId, "Huntsman Bow", 10f, 0f, 5600f, 0f);

                Assert.True(swapper.IsAlive);
                Assert.Equal(TttRole.Innocent, swapper.Role);
                Assert.Equal(TttConstants.NormalizedMaxHp, swapper.ShadowHp, 3);
                Assert.False(swapperKiller.IsAlive);
                Assert.Equal(TttRole.Swapper, swapperKiller.Role);

                Assert.Equal(0UL, swapper.PoisonedByMeadBrewerSteamId);
                Assert.Equal(string.Empty, swapper.PoisonedByMeadBrewerName);
                Assert.Equal(0f, swapper.MeadPoisonActivateWorldTime, 3);
                Assert.Equal(0f, swapper.MeadPoisonEndWorldTime, 3);
                Assert.Equal(0f, swapper.NextMeadPoisonTickWorldTime, 3);

                // Advancing past the full poison delay + duration deals zero residual venom damage
                for (int sec = 0; sec < 20; sec++)
                {
                    swapperFsm.TickForTest(1.0f);
                }

                Assert.True(swapper.IsAlive);
                Assert.Equal(TttConstants.NormalizedMaxHp, swapper.ShadowHp, 3);
            }
            finally
            {
                TttBalanceConfig.ResetToDefaults(saveToDisk: false, out _);
            }
        }
    }
}
