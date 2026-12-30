using System;
using System.Linq;
using ValheimTTT.Combat;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.Server;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class WeaponStatRegistryParityTests
    {
        [Fact]
        public void WeaponStatRegistry_Exact1xDamageAndBallisticParityAcrossCoreAndNewWeapons()
        {
            Assert.True(WeaponStatRegistry.TryGet(TttWeaponIds.Arbalest, out WeaponStatProfile arbalest));
            Assert.Equal(55f, arbalest.Pierce, 3);
            Assert.Equal(55f, arbalest.BaseTotalDamage, 3);
            Assert.Equal(200f, arbalest.ProjectileVel, 3);
            Assert.Equal(0f, arbalest.ProjectileAccuracy, 3);
            Assert.True(arbalest.CanHeadshot);
            Assert.True(arbalest.BaseTotalDamage * 2.0f >= TttConstants.NormalizedMaxHp, "Arbalest headshot at 1.0x must be >= 100 HP (1-shot lethal).");

            Assert.True(WeaponStatRegistry.TryGet(TttWeaponIds.Blunderbuss, out WeaponStatProfile blunderbuss));
            Assert.Equal(8, blunderbuss.ProjectilesCount);
            Assert.Equal(9f, blunderbuss.Pierce, 3);
            Assert.Equal(72f, blunderbuss.ProjectilesCount * blunderbuss.Pierce, 3);
            Assert.True(blunderbuss.IsFloorWeapon);

            Assert.True(WeaponStatRegistry.TryGet(TttWeaponIds.DvergrRepeater, out WeaponStatProfile repeater));
            Assert.Equal(24f, repeater.Pierce, 3);
            Assert.Equal(6.5f, repeater.ProjectileAccuracy, 3);
            Assert.Equal(6.5f, repeater.ProjectileAccuracyMin, 3);

            Assert.True(WeaponStatRegistry.TryGet(TttWeaponIds.ThrowingKnives, out WeaponStatProfile knives));
            Assert.True(knives.DirectLmbProjectileThrow);
            Assert.Equal(3, knives.MaxStack);
            Assert.Equal(3, knives.FloorSpawnStackCount);
            Assert.Equal(0.05f, knives.MovementModifier, 3);
            Assert.Equal(36f, knives.Pierce, 3);

            Assert.True(WeaponStatRegistry.TryGet(TttWeaponIds.SkirmishSpear, out WeaponStatProfile spear));
            Assert.Equal(28f, spear.Pierce, 3);
            Assert.Equal(48f, spear.Pierce * spear.SecondaryDamageMultiplier, 2);

            Assert.True(WeaponStatRegistry.TryGet(TttWeaponIds.Battleaxe, out WeaponStatProfile battleaxe));
            Assert.Equal(62f, battleaxe.Slash, 3);
            Assert.Equal(-0.10f, battleaxe.MovementModifier, 3);
            Assert.True(battleaxe.IsFloorWeapon);

            Assert.True(WeaponStatRegistry.TryGet(TttWeaponIds.Discombobulator, out WeaponStatProfile discombob));
            Assert.True(discombob.ZeroAllDamage);
            Assert.Equal(0f, discombob.BaseTotalDamage, 3);
            Assert.Equal(260f, discombob.AttackForce, 3);
            Assert.True(discombob.IsFloorWeapon);

            Assert.True(WeaponStatRegistry.TryGet(TttShopItemIds.FrostCrossbow, out WeaponStatProfile frost));
            Assert.Equal(WeaponCategory.ShopWeapon, frost.Category);
            Assert.True(WeaponStatRegistry.TryGet(TttShopItemIds.DnaScanner, out WeaponStatProfile dnaScanner));
            Assert.Equal(WeaponCategory.ShopGadget, dnaScanner.Category);
            Assert.True(WeaponStatRegistry.TryGet(TttShopItemIds.EclipseBlackout, out WeaponStatProfile eclipseProfile));
            Assert.Equal(WeaponCategory.ShopGadget, eclipseProfile.Category);
            Assert.True(eclipseProfile.ZeroAllDamage);
            Assert.True(WeaponStatRegistry.TryGet(TttShopItemIds.WardStone, out WeaponStatProfile wardStoneProfile));
            Assert.Equal(WeaponCategory.ShopGadget, wardStoneProfile.Category);
            Assert.True(WeaponStatRegistry.TryGet(TttShopItemIds.PoisonedMead, out WeaponStatProfile poisonedMeadProfile));
            Assert.Equal(WeaponCategory.ShopGadget, poisonedMeadProfile.Category);
            Assert.True(WeaponStatRegistry.TryGet(TttShopItemIds.OdinRavenHorn, out WeaponStatProfile ravenHornProfile));
            Assert.Equal(WeaponCategory.ShopGadget, ravenHornProfile.Category);
            Assert.True(WeaponStatRegistry.TryGet(TttShopItemIds.PocketPortal, out WeaponStatProfile pocketPortalProfile));
            Assert.Equal(WeaponCategory.ShopGadget, pocketPortalProfile.Category);
            Assert.True(pocketPortalProfile.ZeroAllDamage);
            Assert.True(WeaponStatRegistry.TryGet(TttShopItemIds.TarFlask, out WeaponStatProfile tarFlaskProfile));
            Assert.Equal(WeaponCategory.ShopGadget, tarFlaskProfile.Category);
            Assert.True(tarFlaskProfile.ZeroAllDamage);
            Assert.True(WeaponStatRegistry.TryGet(TttShopItemIds.FramingVial, out WeaponStatProfile framingVialProfile));
            Assert.Equal(WeaponCategory.ShopGadget, framingVialProfile.Category);
            Assert.True(framingVialProfile.ZeroAllDamage);

            // Shop catalog replaced TTT_DnaScanner with TTT_FrostCrossbow for Detectives while keeping DNA Scanner free,
            // v3.2.0 added TTT_EclipseBlackout (19th), v3.3.0 added WardStone, PoisonedMead, and OdinRavenHorn (22),
            // and v3.5.2 wired PocketPortal, TarFlask, and FramingVial (25 total).
            var catalog = VikingArsenalFactory.GetShopCatalog();
            Assert.Equal(25, catalog.Count);
            ShopItemDef? frostShopDef = catalog.FirstOrDefault(i => i.ItemId == TttShopItemIds.FrostCrossbow);
            Assert.NotNull(frostShopDef);
            Assert.Equal(ShopRoleRestriction.DetectiveOnly, frostShopDef!.Restriction);
            Assert.DoesNotContain(catalog, i => i.ItemId == TttShopItemIds.DnaScanner);

            ShopItemDef? eclipseShopDef = catalog.FirstOrDefault(i => i.ItemId == TttShopItemIds.EclipseBlackout);
            Assert.NotNull(eclipseShopDef);
            Assert.Equal(ShopRoleRestriction.TraitorOnly, eclipseShopDef!.Restriction);

            ShopItemDef? wardStoneShopDef = catalog.FirstOrDefault(i => i.ItemId == TttShopItemIds.WardStone);
            Assert.NotNull(wardStoneShopDef);
            Assert.Equal(ShopRoleRestriction.DetectiveOnly, wardStoneShopDef!.Restriction);

            ShopItemDef? poisonedMeadShopDef = catalog.FirstOrDefault(i => i.ItemId == TttShopItemIds.PoisonedMead);
            Assert.NotNull(poisonedMeadShopDef);
            Assert.Equal(ShopRoleRestriction.TraitorOnly, poisonedMeadShopDef!.Restriction);

            ShopItemDef? ravenHornShopDef = catalog.FirstOrDefault(i => i.ItemId == TttShopItemIds.OdinRavenHorn);
            Assert.NotNull(ravenHornShopDef);
            Assert.Equal(ShopRoleRestriction.DetectiveOnly, ravenHornShopDef!.Restriction);
            Assert.True(ShopTransactionService.IsItemAvailableForRole(ravenHornShopDef, TttRole.Detective));
            Assert.True(ShopTransactionService.IsItemAvailableForRole(ravenHornShopDef, TttRole.Jackal));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(ravenHornShopDef, TttRole.Traitor));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(ravenHornShopDef, TttRole.Innocent));

            ShopItemDef? pocketPortalShopDef = catalog.FirstOrDefault(i => i.ItemId == TttShopItemIds.PocketPortal);
            Assert.NotNull(pocketPortalShopDef);
            Assert.Equal(ShopRoleRestriction.TraitorOrDetective, pocketPortalShopDef!.Restriction);
            Assert.True(ShopTransactionService.IsItemAvailableForRole(pocketPortalShopDef, TttRole.Traitor));
            Assert.True(ShopTransactionService.IsItemAvailableForRole(pocketPortalShopDef, TttRole.Detective));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(pocketPortalShopDef, TttRole.Jackal));

            ShopItemDef? tarFlaskShopDef = catalog.FirstOrDefault(i => i.ItemId == TttShopItemIds.TarFlask);
            Assert.NotNull(tarFlaskShopDef);
            Assert.Equal(ShopRoleRestriction.TraitorOnly, tarFlaskShopDef!.Restriction);
            Assert.True(ShopTransactionService.IsItemAvailableForRole(tarFlaskShopDef, TttRole.Traitor));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(tarFlaskShopDef, TttRole.Detective));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(tarFlaskShopDef, TttRole.Jackal));

            ShopItemDef? framingVialShopDef = catalog.FirstOrDefault(i => i.ItemId == TttShopItemIds.FramingVial);
            Assert.NotNull(framingVialShopDef);
            Assert.Equal(ShopRoleRestriction.TraitorOnly, framingVialShopDef!.Restriction);
            Assert.True(ShopTransactionService.IsItemAvailableForRole(framingVialShopDef, TttRole.Traitor));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(framingVialShopDef, TttRole.Detective));
            Assert.False(ShopTransactionService.IsItemAvailableForRole(framingVialShopDef, TttRole.Jackal));

            Assert.Equal(8, catalog.Count(item => ShopTransactionService.IsItemAvailableForRole(item, TttRole.Jackal)));

            // Mode weapons registered cleanly
            Assert.True(WeaponStatRegistry.TryGet(TttWeaponIds.DraugrClaws, out _));
            Assert.True(WeaponStatRegistry.TryGet(TttWeaponIds.MurderKnife, out _));
            Assert.True(WeaponStatRegistry.TryGet(TttWeaponIds.MurderCrossbow, out _));
            Assert.True(WeaponStatRegistry.TryGet(TttWeaponIds.InstagibCrossbow, out _));
            Assert.True(WeaponStatRegistry.TryGet(TttWeaponIds.RuneShard, out _));
        }

        [Fact]
        public void CombatMath_SkillDamageFactorMovementSpeedAndLowGravityHelpers_MatchV3Specs()
        {
            // Random skill damage factor eliminates the -25% deflation bug at 1.0x and clamps [0.25, 3.0]
            Assert.Equal(1.0f, CombatMath.ComputeRandomSkillDamageFactor(1.0f), 4);
            Assert.Equal(1.25f, CombatMath.ComputeRandomSkillDamageFactor(1.25f), 4);
            Assert.Equal(0.25f, CombatMath.ComputeRandomSkillDamageFactor(0.10f), 4);
            Assert.Equal(3.0f, CombatMath.ComputeRandomSkillDamageFactor(9.5f), 4);
            Assert.Equal(1.0f, CombatMath.ComputeRandomSkillDamageFactor(float.NaN), 4);
            Assert.Equal(1.0f, CombatMath.ComputeRandomSkillDamageFactor(0f), 4);

            // Movement speed multipliers stack cleanly
            Assert.Equal(1.0f, CombatMath.ComputeMovementSpeedMultiplier(RoundMutator.None, TttRole.Innocent, isCryoSlowed: false), 4);
            Assert.Equal(1.40f, CombatMath.ComputeMovementSpeedMultiplier(RoundMutator.SpeedHaste, TttRole.Innocent, isCryoSlowed: false), 4);
            Assert.Equal(1.20f, CombatMath.ComputeMovementSpeedMultiplier(RoundMutator.ForsakenEikthyrRush, TttRole.Innocent, isCryoSlowed: false), 4);
            Assert.Equal(1.25f, CombatMath.ComputeMovementSpeedMultiplier(RoundMutator.None, TttRole.Infected, isCryoSlowed: false), 4);
            Assert.Equal(1.20f, CombatMath.ComputeMovementSpeedMultiplier(RoundMutator.None, TttRole.Hunter, isCryoSlowed: false), 4);
            Assert.Equal(0.40f, CombatMath.ComputeMovementSpeedMultiplier(RoundMutator.None, TttRole.Traitor, isCryoSlowed: true), 4);
            Assert.Equal(1.40f * 1.25f * 0.40f, CombatMath.ComputeMovementSpeedMultiplier(RoundMutator.SpeedHaste, TttRole.Infected, isCryoSlowed: true), 4);

            // Crowbar shove force multiplier (Forsaken Eikthyr Rush 2.2x vs None 1.0x)
            Assert.Equal(1.0f, CombatMath.ComputeCrowbarShoveForceMultiplier(RoundMutator.None), 4);
            Assert.Equal(2.2f, CombatMath.ComputeCrowbarShoveForceMultiplier(RoundMutator.ForsakenEikthyrRush), 4);

            // Low-gravity leap applies on LowGravityValkyrieLeap mutator OR Hunter role
            Assert.False(CombatMath.ShouldApplyLowGravityLeap(RoundMutator.None, TttRole.Innocent));
            Assert.True(CombatMath.ShouldApplyLowGravityLeap(RoundMutator.LowGravityValkyrieLeap, TttRole.Innocent));
            Assert.True(CombatMath.ShouldApplyLowGravityLeap(RoundMutator.None, TttRole.Hunter));
        }

        [Fact]
        public void FirewallDynamicEnvelopes_ScaleAcrossModesMutatorsAndHunterBossScaling()
        {
            // Classic 1.0x / 2.0x HS envelopes
            float classicMelee = WeaponStatRegistry.ComputeMaxAllowedMeleeDamage(1.0f, TttGameMode.ClassicTtt, RoundMutator.None);
            float classicRanged = WeaponStatRegistry.ComputeMaxAllowedRangedDamage(1.0f, 2.0f, TttGameMode.ClassicTtt, RoundMutator.None);
            float classicMeleeDist = WeaponStatRegistry.ComputeMaxAllowedMeleeDistance(TttGameMode.ClassicTtt, RoundMutator.None);

            Assert.Equal(70f, classicMelee, 3);
            Assert.Equal(120f, classicRanged, 3);
            Assert.Equal(5.0f, classicMeleeDist, 3);

            // Chaos 1.25x damage / GoldenCrossbowsOnly / SpeedHaste / Murder expand envelopes safely
            Assert.Equal(1020f, WeaponStatRegistry.ComputeMaxAllowedMeleeDamage(1.0f, TttGameMode.Murder, RoundMutator.None), 3);
            Assert.True(WeaponStatRegistry.ComputeMaxAllowedRangedDamage(1.0f, 2.0f, TttGameMode.ClassicTtt, RoundMutator.GoldenCrossbowsOnly) >= 265f);
            Assert.Equal(5.75f, WeaponStatRegistry.ComputeMaxAllowedMeleeDistance(TttGameMode.Infection, RoundMutator.None), 3);
            Assert.Equal(5.75f, WeaponStatRegistry.ComputeMaxAllowedMeleeDistance(TttGameMode.ClassicTtt, RoundMutator.SpeedHaste), 3);

            // Dynamic EvaluateDamageSecurity allows 110f Arbalest HS at 1.0x and blocks 140f over-cap
            Assert.True(HandleRoutedRpcFirewall.EvaluateDamageSecurity(
                RoundPhase.Active,
                senderIsKnownPlayer: true,
                senderIsAlive: true,
                isSelfTarget: false,
                hasAssassinDagger: false,
                hasHarpoon: false,
                attackerToVictimDistMeters: 15f,
                rawTotalDamage: 110f,
                out float validatedHs,
                out _,
                out _,
                out _,
                isRanged: true,
                isRearConeValid: false,
                maxMeleeDamage: classicMelee,
                maxRangedDamage: classicRanged,
                maxMeleeDistanceMeters: classicMeleeDist));
            Assert.Equal(110f, validatedHs, 3);

            // Dynamic EvaluateDamageSecurity clamps over-cap ranged damage (140f -> 120f) and rejects out-of-range melee in Classic while allowing 5.5m in Infection/SpeedHaste
            Assert.True(HandleRoutedRpcFirewall.EvaluateDamageSecurity(
                RoundPhase.Active,
                senderIsKnownPlayer: true,
                senderIsAlive: true,
                isSelfTarget: false,
                hasAssassinDagger: false,
                hasHarpoon: false,
                attackerToVictimDistMeters: 15f,
                rawTotalDamage: 140f,
                out float clampedRanged,
                out _,
                out _,
                out _,
                isRanged: true,
                isRearConeValid: false,
                maxMeleeDamage: classicMelee,
                maxRangedDamage: classicRanged,
                maxMeleeDistanceMeters: classicMeleeDist));
            Assert.Equal(classicRanged, clampedRanged, 3);

            Assert.False(HandleRoutedRpcFirewall.EvaluateDamageSecurity(
                RoundPhase.Active,
                senderIsKnownPlayer: true,
                senderIsAlive: true,
                isSelfTarget: false,
                hasAssassinDagger: false,
                hasHarpoon: false,
                attackerToVictimDistMeters: 5.5f,
                rawTotalDamage: 40f,
                out _,
                out _,
                out _,
                out _,
                isRanged: false,
                isRearConeValid: false,
                maxMeleeDamage: classicMelee,
                maxRangedDamage: classicRanged,
                maxMeleeDistanceMeters: classicMeleeDist));

            float infectionMeleeDist = WeaponStatRegistry.ComputeMaxAllowedMeleeDistance(TttGameMode.Infection, RoundMutator.None);
            Assert.True(HandleRoutedRpcFirewall.EvaluateDamageSecurity(
                RoundPhase.Active,
                senderIsKnownPlayer: true,
                senderIsAlive: true,
                isSelfTarget: false,
                hasAssassinDagger: false,
                hasHarpoon: false,
                attackerToVictimDistMeters: 5.5f,
                rawTotalDamage: 40f,
                out float infectionMeleeValidated,
                out _,
                out _,
                out _,
                isRanged: false,
                isRearConeValid: false,
                maxMeleeDamage: classicMelee,
                maxRangedDamage: classicRanged,
                maxMeleeDistanceMeters: infectionMeleeDist));
            Assert.Equal(40f, infectionMeleeValidated, 3);

            // Infected friendly fire & ranged attacks blocked; Crowbar shove 8.0s cooldown enforced
            Assert.True(HandleRoutedRpcFirewall.IsBlockedInfectedFriendlyFire(TttRole.Infected, TttRole.Infected));
            Assert.False(HandleRoutedRpcFirewall.IsBlockedInfectedFriendlyFire(TttRole.Infected, TttRole.Innocent));
            Assert.True(HandleRoutedRpcFirewall.IsBlockedInfectedRangedAttack(TttRole.Infected, isRanged: true));
            Assert.False(HandleRoutedRpcFirewall.IsBlockedInfectedRangedAttack(TttRole.Infected, isRanged: false));
            Assert.False(HandleRoutedRpcFirewall.IsBlockedInfectedRangedAttack(TttRole.Innocent, isRanged: true));
            Assert.True(HandleRoutedRpcFirewall.IsCrowbarShoveOnCooldown(lastShoveWorldTime: 100f, nowWorldTime: 105f));
            Assert.False(HandleRoutedRpcFirewall.IsCrowbarShoveOnCooldown(lastShoveWorldTime: 100f, nowWorldTime: 108.1f));

            // Discombobulator anti-spam: blocks Jester, Infected, Murder, Duel, GoldenCrossbowsOnly, <2s cooldown, and >=4/round cap
            Assert.True(ShopTransactionService.CanUseDiscombobulatorBlast(TttRole.Innocent, TttGameMode.ClassicTtt, RoundMutator.None, nowWorldTime: 10f, lastUseWorldTime: -100f, roundUsesSoFar: 0));
            Assert.False(ShopTransactionService.CanUseDiscombobulatorBlast(TttRole.Jester, TttGameMode.ClassicTtt, RoundMutator.None, nowWorldTime: 10f, lastUseWorldTime: -100f, roundUsesSoFar: 0));
            Assert.False(ShopTransactionService.CanUseDiscombobulatorBlast(TttRole.Infected, TttGameMode.Infection, RoundMutator.None, nowWorldTime: 10f, lastUseWorldTime: -100f, roundUsesSoFar: 0));
            Assert.False(ShopTransactionService.CanUseDiscombobulatorBlast(TttRole.Innocent, TttGameMode.Murder, RoundMutator.None, nowWorldTime: 10f, lastUseWorldTime: -100f, roundUsesSoFar: 0));
            Assert.False(ShopTransactionService.CanUseDiscombobulatorBlast(TttRole.Innocent, TttGameMode.Duel, RoundMutator.None, nowWorldTime: 10f, lastUseWorldTime: -100f, roundUsesSoFar: 0));
            Assert.False(ShopTransactionService.CanUseDiscombobulatorBlast(TttRole.Innocent, TttGameMode.ClassicTtt, RoundMutator.GoldenCrossbowsOnly, nowWorldTime: 10f, lastUseWorldTime: -100f, roundUsesSoFar: 0));
            Assert.False(ShopTransactionService.CanUseDiscombobulatorBlast(TttRole.Innocent, TttGameMode.ClassicTtt, RoundMutator.None, nowWorldTime: 11.5f, lastUseWorldTime: 10f, roundUsesSoFar: 1));
            Assert.False(ShopTransactionService.CanUseDiscombobulatorBlast(TttRole.Innocent, TttGameMode.ClassicTtt, RoundMutator.None, nowWorldTime: 25f, lastUseWorldTime: 20f, roundUsesSoFar: 4));

            // Hunter boss incoming damage scale: 100 / (120 + 35 * survivorCount)
            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 4;
            fsm.Settings.PersistKarmaJson = false;
            fsm.ForcedNextGameMode = TttGameMode.Hunter;
            fsm.Initialize();
            for (int i = 0; i < 5; i++)
            {
                fsm.AddOrUpdateSessionForTest(76561198030000001UL + (ulong)i, 10L + i, $"HunterTest{i}", 1000);
            }

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState hunter = fsm.Sessions.Values.Single(s => s.Role == TttRole.Hunter);
            PlayerSessionState survivor = fsm.Sessions.Values.First(s => s.Role != TttRole.Hunter);

            float expectedScale = 100f / (120f + 35f * 4);
            Assert.Equal(expectedScale, fsm.GetIncomingDamageScaleForTarget(hunter.SteamId), 4);
            Assert.Equal(1.0f, fsm.GetIncomingDamageScaleForTarget(survivor.SteamId), 4);
        }
    }
}
