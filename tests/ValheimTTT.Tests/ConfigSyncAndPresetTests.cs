using System.Collections.Generic;
using System.Linq;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.Server;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class ConfigSyncAndPresetTests
    {
        [Fact]
        public void PresetCatalog_AllFourPresetsParseAndDetectExactOrCustomLabels()
        {
            Assert.Equal(4, TttPresetCatalog.GetAll().Count);

            Assert.True(TttPresetCatalog.TryParsePreset("Classic", out TttPresetId classicId));
            Assert.Equal(TttPresetId.Classic, classicId);
            Assert.True(TttPresetCatalog.TryParsePreset("casual", out TttPresetId casualId));
            Assert.Equal(TttPresetId.CasualParty, casualId);
            Assert.True(TttPresetCatalog.TryParsePreset("hardcore", out TttPresetId compId));
            Assert.Equal(TttPresetId.CompetitiveHardcore, compId);
            Assert.True(TttPresetCatalog.TryParsePreset("chaos", out TttPresetId chaosId));
            Assert.Equal(TttPresetId.Chaos, chaosId);
            Assert.False(TttPresetCatalog.TryParsePreset("nonexistent_preset", out _));

            foreach (TttPresetProfile profile in TttPresetCatalog.GetAll())
            {
                string detected = TttPresetCatalog.DetectPresetLabel(
                    profile.PrepSeconds,
                    profile.RoundSeconds,
                    profile.HasteEnabled,
                    profile.PostRoundPvpEnabled,
                    profile.EnableExtraRoles,
                    profile.CorpseConfirmMode,
                    profile.PrepAllTalkEnabled,
                    profile.WeaponDamageMultiplier,
                    profile.HeadshotMultiplier,
                    profile.DefaultGameMode,
                    profile.ChaosRoundInterval);
                Assert.Equal(profile.Name, detected);
            }

            // Tweaking a single field flips label to "Custom"
            TttPresetProfile classic = TttPresetCatalog.GetPreset(TttPresetId.Classic);
            string tweaked = TttPresetCatalog.DetectPresetLabel(
                classic.PrepSeconds + 5f,
                classic.RoundSeconds,
                classic.HasteEnabled,
                classic.PostRoundPvpEnabled,
                classic.EnableExtraRoles,
                classic.CorpseConfirmMode,
                classic.PrepAllTalkEnabled,
                classic.WeaponDamageMultiplier,
                classic.HeadshotMultiplier,
                classic.DefaultGameMode,
                classic.ChaosRoundInterval);
            Assert.Equal("Custom", tweaked);
        }

        [Fact]
        public void ParseShopOverrides_ParsesShorthandNamedAndPositionalFormats()
        {
            List<ShopItemOverrideEntry> parsed = TttConfig.ParseShopOverrides(
                "TTT_FlareGun=off, TTT_RunicC4=3, TTT_FrostCrossbow:enabled=true:cost=2:max=1; TTT_SilencedBow:false:4:2");

            Assert.Equal(4, parsed.Count);

            ShopItemOverrideEntry flare = parsed.Single(e => e.ItemId == TttShopItemIds.FlareGun);
            Assert.False(flare.Enabled);

            ShopItemOverrideEntry c4 = parsed.Single(e => e.ItemId == TttShopItemIds.RunicC4);
            Assert.True(c4.Enabled);
            Assert.Equal(3, c4.CreditCost);

            ShopItemOverrideEntry frost = parsed.Single(e => e.ItemId == TttShopItemIds.FrostCrossbow);
            Assert.True(frost.Enabled);
            Assert.Equal(2, frost.CreditCost);
            Assert.Equal(1, frost.MaxPerRound);

            ShopItemOverrideEntry bow = parsed.Single(e => e.ItemId == TttShopItemIds.SilencedBow);
            Assert.False(bow.Enabled);
            Assert.Equal(4, bow.CreditCost);
            Assert.Equal(2, bow.MaxPerRound);

            Assert.Empty(TttConfig.ParseShopOverrides("   "));
        }

        [Fact]
        public void ConfigSnapshotBinaryRoundTrip_AndEffectiveConfigApply_PreserveAllFields()
        {
            var original = new TttConfigSnapshotPacket
            {
                Revision = 17U,
                ServerEnabled = true,
                PresetLabel = "CompetitiveHardcore",
                MinPlayers = 6,
                PrepSeconds = 20f,
                RoundSeconds = 240f,
                PostSeconds = 12f,
                HasteEnabled = true,
                PostRoundPvpEnabled = false,
                ProximityMaxMeters = 28.5f,
                TraitorRadioEnabled = false,
                PrepAllTalkEnabled = true,
                RadarIntervalSeconds = 22f,
                C4FuseMinSeconds = 30f,
                C4FuseMaxSeconds = 180f,
                HealingStationPoolHp = 150f,
                HealingStationTickHp = 12f,
                NameplateMaxDistance = 7.5f,
                NameplateMinAimDot = 0.96f,
                DetectiveHaloEnabled = false,
                CorpseConfirmMode = CorpseConfirmMode.DetectiveOnly,
                ExtraRolesEnabled = true,
                StartingKarma = 950,
                WeaponDamageMultiplier = 1.15f,
                HeadshotMultiplier = 2.25f,
                BodyArmorValue = 25f,
                DefaultGameMode = TttGameMode.Hunter,
                ShopOverrides = new List<ShopItemOverrideEntry>
                {
                    new ShopItemOverrideEntry { ItemId = TttShopItemIds.FlareGun, Enabled = false, CreditCost = -1, MaxPerRound = -1 },
                    new ShopItemOverrideEntry { ItemId = TttShopItemIds.RunicC4, Enabled = true, CreditCost = 3, MaxPerRound = 1 }
                }
            };

            byte[] bytes = UnicastRpcBus.SerializeConfigSnapshot(original);
            Assert.NotEmpty(bytes);

            TttConfigSnapshotPacket decoded = UnicastRpcBus.DeserializeConfigSnapshot(bytes);
            Assert.Equal(original.Revision, decoded.Revision);
            Assert.Equal(original.ServerEnabled, decoded.ServerEnabled);
            Assert.Equal(original.PresetLabel, decoded.PresetLabel);
            Assert.Equal(original.MinPlayers, decoded.MinPlayers);
            Assert.Equal(original.PrepSeconds, decoded.PrepSeconds, 3);
            Assert.Equal(original.RoundSeconds, decoded.RoundSeconds, 3);
            Assert.Equal(original.PostSeconds, decoded.PostSeconds, 3);
            Assert.Equal(original.HasteEnabled, decoded.HasteEnabled);
            Assert.Equal(original.PostRoundPvpEnabled, decoded.PostRoundPvpEnabled);
            Assert.Equal(original.ProximityMaxMeters, decoded.ProximityMaxMeters, 3);
            Assert.Equal(original.TraitorRadioEnabled, decoded.TraitorRadioEnabled);
            Assert.Equal(original.PrepAllTalkEnabled, decoded.PrepAllTalkEnabled);
            Assert.Equal(original.RadarIntervalSeconds, decoded.RadarIntervalSeconds, 3);
            Assert.Equal(original.C4FuseMinSeconds, decoded.C4FuseMinSeconds, 3);
            Assert.Equal(original.C4FuseMaxSeconds, decoded.C4FuseMaxSeconds, 3);
            Assert.Equal(original.HealingStationPoolHp, decoded.HealingStationPoolHp, 3);
            Assert.Equal(original.HealingStationTickHp, decoded.HealingStationTickHp, 3);
            Assert.Equal(original.NameplateMaxDistance, decoded.NameplateMaxDistance, 3);
            Assert.Equal(original.NameplateMinAimDot, decoded.NameplateMinAimDot, 3);
            Assert.Equal(original.DetectiveHaloEnabled, decoded.DetectiveHaloEnabled);
            Assert.Equal(original.CorpseConfirmMode, decoded.CorpseConfirmMode);
            Assert.Equal(original.ExtraRolesEnabled, decoded.ExtraRolesEnabled);
            Assert.Equal(original.StartingKarma, decoded.StartingKarma);
            Assert.Equal(original.WeaponDamageMultiplier, decoded.WeaponDamageMultiplier, 3);
            Assert.Equal(original.HeadshotMultiplier, decoded.HeadshotMultiplier, 3);
            Assert.Equal(original.BodyArmorValue, decoded.BodyArmorValue, 3);
            Assert.Equal(original.DefaultGameMode, decoded.DefaultGameMode);
            Assert.Equal(2, decoded.ShopOverrides.Count);

            try
            {
                TttEffectiveConfig.ApplyServerSnapshot(decoded);
                Assert.True(TttEffectiveConfig.HasServerSnapshot);
                Assert.Equal(CorpseConfirmMode.DetectiveOnly, TttEffectiveConfig.Current.CorpseConfirmMode);
                Assert.True(TttEffectiveConfig.TryGetShopOverride(TttShopItemIds.RunicC4, out ShopItemOverrideEntry c4Ov));
                Assert.Equal(3, c4Ov.CreditCost);
                Assert.Equal(1, c4Ov.MaxPerRound);
            }
            finally
            {
                TttEffectiveConfig.Reset();
                Assert.False(TttEffectiveConfig.HasServerSnapshot);
            }
        }

        [Fact]
        public void CorpseConfirmMode_DetectiveOnly_BlocksInnocentConfirmAndAllowsDetective()
        {
            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 6;
            fsm.Settings.MinPlayersForDetective = 6;
            fsm.Settings.CorpseConfirmMode = CorpseConfirmMode.DetectiveOnly;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Initialize();

            for (int i = 0; i < 6; i++)
            {
                fsm.AddOrUpdateSessionForTest(76561198040000001UL + (ulong)i, 20L + i, $"ConfirmViking{i}", 1000);
            }

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState traitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);
            PlayerSessionState detective = fsm.Sessions.Values.First(s => s.Role == TttRole.Detective);
            List<PlayerSessionState> innocents = fsm.Sessions.Values.Where(s => s.Role == TttRole.Innocent).ToList();
            PlayerSessionState victim = innocents[0];
            PlayerSessionState innocentSearcher = innocents[1];

            fsm.SetPlayerPositionForTest(victim.SteamId, 10f, 5600f, 10f);
            fsm.SetPlayerPositionForTest(innocentSearcher.SteamId, 11f, 5600f, 10f);
            fsm.SetPlayerPositionForTest(detective.SteamId, 11f, 5600f, 10f);

            fsm.HandlePlayerDeath(victim.SteamId, traitor.SteamId, "Marksman Arbalest", 10f, 10f, 5600f, 10f);
            CorpseMetadata corpse = Assert.Single(fsm.Corpses.Values);
            Assert.False(corpse.IsPubliclyConfirmed);

            // Innocent attempting public search cannot publicly confirm in DetectiveOnly mode
            fsm.HandleServerSearchCorpse(innocentSearcher.SteamId, corpse.CorpseUid, covert: false);
            Assert.False(corpse.IsPubliclyConfirmed);

            // Detective searching confirms the corpse publicly
            fsm.HandleServerSearchCorpse(detective.SteamId, corpse.CorpseUid, covert: false);
            Assert.True(corpse.IsPubliclyConfirmed);
        }

        [Fact]
        public void DetectiveFreeArmor_GrantsBodyArmorItemToDetectiveClientAtStartActive()
        {
            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 6;
            fsm.Settings.MinPlayersForDetective = 6;
            fsm.Settings.DetectiveFreeArmor = true;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Initialize();

            for (int i = 0; i < 6; i++)
            {
                fsm.AddOrUpdateSessionForTest(76561198042000001UL + (ulong)i, 30L + i, $"FreeArmorViking{i}", 1000);
            }

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState detective = fsm.Sessions.Values.Single(s => s.Role == TttRole.Detective);
            Assert.True(detective.HasBodyArmor);
            Assert.Contains(TttShopItemIds.DnaScanner, fsm.GrantedItemsForTest[detective.SteamId]);
            Assert.Contains(TttShopItemIds.BodyArmor, fsm.GrantedItemsForTest[detective.SteamId]);
        }

        [Fact]
        public void DnaTracker_ConfigurableZeroSniperFloor_ExpiresImmediatelyAtLongRange()
        {
            var tracker = new DnaTracker();

            // Default 30s floor retains DNA even at 60m
            Assert.Equal(30f, DnaTracker.ComputeDnaLifetimeSeconds(60f), 3);

            // Configurable 0s sniper floor yields 0s at 50m (120 - 50 * 2.5 = -5 -> 0)
            Assert.Equal(0f, DnaTracker.ComputeDnaLifetimeSeconds(50f, baseDurationSeconds: 120f, decayPerMeter: 2.5f, minFloorSeconds: 0f), 3);

            float expireAtLongRange = tracker.RecordKill(
                corpseUid: 101,
                killerSteamId: 76561198040000099UL,
                killDistanceMeters: 50f,
                nowWorldTime: 100f,
                baseDurationSeconds: 120f,
                decayPerMeter: 2.5f,
                minFloorSeconds: 0f);
            Assert.Equal(0f, expireAtLongRange, 3);
            Assert.False(tracker.HasActiveDna(101, 100.1f, out _));

            // Close-range kill (10m) with 0s floor still yields 95s of DNA
            float expireAtShortRange = tracker.RecordKill(
                corpseUid: 102,
                killerSteamId: 76561198040000099UL,
                killDistanceMeters: 10f,
                nowWorldTime: 100f,
                baseDurationSeconds: 120f,
                decayPerMeter: 2.5f,
                minFloorSeconds: 0f);
            Assert.Equal(195f, expireAtShortRange, 3);
            Assert.True(tracker.HasActiveDna(102, 110f, out float rem));
            Assert.Equal(85f, rem, 3);
        }

        [Fact]
        public void KarmaManager_ConfigurableCurveAndAdminExemptAutoKick_EnforceExactRules()
        {
            // Damage scaling disabled -> always 1.0f even at minimum Karma
            Assert.Equal(1.0f, KarmaManager.ComputeDamageScale(100, 100, 1000, damageScalingEnabled: false, minDamageMultiplier: 0.5f), 4);

            // Custom floor (< 0.50f) clamps low karma cleanly without hardcoding 0.50f floor
            Assert.Equal(0.30f, KarmaManager.ComputeDamageScale(100, 100, 1000, damageScalingEnabled: true, minDamageMultiplier: 0.30f), 4);
            Assert.Equal(0.35f, KarmaManager.ComputeDamageScale(100, 100, 1000, damageScalingEnabled: true, minDamageMultiplier: 0.35f), 4);

            // Configurable kill delta
            Assert.Equal(-200, KarmaManager.ComputeKillDelta(TttRole.Innocent, TttRole.Innocent, 1000, teamKillPenalty: 200, enemyKillReward: 50));
            Assert.Equal(50, KarmaManager.ComputeKillDelta(TttRole.Innocent, TttRole.Traitor, 1000, teamKillPenalty: 200, enemyKillReward: 50));

            // Auto-kick respects threshold & admin exemption
            Assert.True(KarmaManager.ShouldAutoKick(karma: 420, autoKickEnabled: true, kickThreshold: 450, isAdminExempt: false));
            Assert.False(KarmaManager.ShouldAutoKick(karma: 420, autoKickEnabled: true, kickThreshold: 450, isAdminExempt: true));
            Assert.False(KarmaManager.ShouldAutoKick(karma: 450, autoKickEnabled: true, kickThreshold: 450, isAdminExempt: false));
            Assert.False(KarmaManager.ShouldAutoKick(karma: 200, autoKickEnabled: false, kickThreshold: 450, isAdminExempt: false));

            // End-to-end auto-kick event on RoundStateMachine skips exempt admin and kicks non-admin
            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 4;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Settings.KarmaAutoKickEnabled = true;
            fsm.Settings.KarmaKickThreshold = 500;
            fsm.Settings.KarmaCleanRoundBonus = 0;
            fsm.Initialize();

            const ulong adminId = 76561198041000001UL;
            const ulong grieferId = 76561198041000002UL;
            fsm.AdminExemptOverrideForTest = sid => sid == adminId;

            fsm.AddOrUpdateSessionForTest(adminId, 1L, "AdminLowKarma", 300);
            fsm.AddOrUpdateSessionForTest(grieferId, 2L, "GrieferLowKarma", 300);
            fsm.AddOrUpdateSessionForTest(76561198041000003UL, 3L, "GoodA", 1000);
            fsm.AddOrUpdateSessionForTest(76561198041000004UL, 4L, "GoodB", 1000);
            fsm.KarmaManager.SetKarma(adminId, 300);
            fsm.KarmaManager.SetKarma(grieferId, 300);

            var kickedIds = new List<ulong>();
            fsm.OnAutoKickRequested += (sid, _) => kickedIds.Add(sid);

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            // End round by killing all Traitors
            foreach (PlayerSessionState t in fsm.Sessions.Values.Where(s => s.Role == TttRole.Traitor).ToList())
            {
                fsm.HandlePlayerDeath(t.SteamId, 76561198041000003UL, "Marksman Arbalest", 8f, 0f, 5600f, 0f);
            }

            fsm.TickForTest(0.1f);
            Assert.Equal(RoundPhase.Post, fsm.CurrentPhase);
            Assert.Contains(grieferId, kickedIds);
            Assert.DoesNotContain(adminId, kickedIds);
        }
    }
}
