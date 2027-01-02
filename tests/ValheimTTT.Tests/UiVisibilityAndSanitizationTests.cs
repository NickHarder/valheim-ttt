using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ValheimTTT.Arena;
using ValheimTTT.Core;
using ValheimTTT.Server;
using ValheimTTT.UI;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class UiVisibilityAndSanitizationTests
    {
        [Fact]
        public void BuildTailoredRosterForViewer_MasksUnconfirmedDeadForLivingInnocentsAndRevealsToTraitorsSpectatorsAndOnConfirm()
        {
            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 8;
            fsm.Settings.PersistKarmaJson = false;
            fsm.RoleRngOverrideForTest = () => 0.0;
            fsm.Initialize();

            for (ulong i = 1; i <= 8; i++)
            {
                fsm.AddOrUpdateSessionForTest(i, (long)i, $"Viking{i}", karma: 1000);
            }

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState traitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);
            PlayerSessionState victim = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent);

            // Kill victim silently (unconfirmed corpse)
            fsm.HandlePlayerDeath(victim.SteamId, traitor.SteamId, "Dagger", 2f, 0f, 5600f, 0f);
            int corpseUid = fsm.Corpses.Keys.Single();

            // Living Innocent and Living Detective see unconfirmed dead player as Alive
            var innocentRoster = fsm.BuildTailoredRosterForViewer(TttRole.Innocent, viewerIsAlive: true);
            var detectiveRoster = fsm.BuildTailoredRosterForViewer(TttRole.Detective, viewerIsAlive: true);
            Assert.Equal(PlayerLifeStatus.Alive, innocentRoster.Single(r => r.SteamId == victim.SteamId).Status);
            Assert.Equal(PlayerLifeStatus.Alive, detectiveRoster.Single(r => r.SteamId == victim.SteamId).Status);

            // Living Traitor and Dead Spectator see unconfirmed dead player as MissingInAction
            var traitorRoster = fsm.BuildTailoredRosterForViewer(TttRole.Traitor, viewerIsAlive: true);
            var deadSpecRoster = fsm.BuildTailoredRosterForViewer(TttRole.Innocent, viewerIsAlive: false);
            Assert.Equal(PlayerLifeStatus.MissingInAction, traitorRoster.Single(r => r.SteamId == victim.SteamId).Status);
            Assert.Equal(PlayerLifeStatus.MissingInAction, deadSpecRoster.Single(r => r.SteamId == victim.SteamId).Status);

            // After public confirmation, everyone sees ConfirmedDead and the victim's role
            PlayerSessionState searcher = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent && s.IsAlive);
            searcher.LastX = 0.5f;
            searcher.LastY = 5600f;
            searcher.LastZ = 0f;
            fsm.HandleServerSearchCorpse(searcher.SteamId, corpseUid, covert: false);

            var confirmedInnocentView = fsm.BuildTailoredRosterForViewer(TttRole.Innocent, viewerIsAlive: true)
                .Single(r => r.SteamId == victim.SteamId);
            var confirmedTraitorView = fsm.BuildTailoredRosterForViewer(TttRole.Traitor, viewerIsAlive: true)
                .Single(r => r.SteamId == victim.SteamId);

            Assert.Equal(PlayerLifeStatus.ConfirmedDead, confirmedInnocentView.Status);
            Assert.Equal(TttRole.Innocent, confirmedInnocentView.RevealedRole);
            Assert.Equal(PlayerLifeStatus.ConfirmedDead, confirmedTraitorView.Status);
        }

        [Fact]
        public void ScoreboardModal_CanViewerSeeMissingInAction_AndMaskLifeStatus()
        {
            Assert.False(ScoreboardModal.CanViewerSeeMissingInAction(TttRole.Innocent, viewerIsDead: false));
            Assert.False(ScoreboardModal.CanViewerSeeMissingInAction(TttRole.Detective, viewerIsDead: false));
            Assert.True(ScoreboardModal.CanViewerSeeMissingInAction(TttRole.Traitor, viewerIsDead: false));
            Assert.True(ScoreboardModal.CanViewerSeeMissingInAction(TttRole.Innocent, viewerIsDead: true));
            Assert.True(ScoreboardModal.CanViewerSeeMissingInAction(TttRole.Detective, viewerIsDead: true));

            FieldInfo? roleField = typeof(ScoreboardModal).GetField("_localRole", BindingFlags.Static | BindingFlags.NonPublic);
            FieldInfo? deadField = typeof(ScoreboardModal).GetField("_localIsDead", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(roleField);
            Assert.NotNull(deadField);

            object? prevRole = roleField!.GetValue(null);
            object? prevDead = deadField!.GetValue(null);
            try
            {
                // Living Innocent -> MIA masked to Alive; ConfirmedDead preserved
                roleField.SetValue(null, TttRole.Innocent);
                deadField.SetValue(null, false);
                Assert.Equal(PlayerLifeStatus.Alive, ScoreboardModal.MaskLifeStatus(PlayerLifeStatus.MissingInAction));
                Assert.Equal(PlayerLifeStatus.ConfirmedDead, ScoreboardModal.MaskLifeStatus(PlayerLifeStatus.ConfirmedDead));

                // Living Traitor -> MIA visible
                roleField.SetValue(null, TttRole.Traitor);
                deadField.SetValue(null, false);
                Assert.Equal(PlayerLifeStatus.MissingInAction, ScoreboardModal.MaskLifeStatus(PlayerLifeStatus.MissingInAction));

                // Dead Innocent spectator -> MIA visible
                roleField.SetValue(null, TttRole.Innocent);
                deadField.SetValue(null, true);
                Assert.Equal(PlayerLifeStatus.MissingInAction, ScoreboardModal.MaskLifeStatus(PlayerLifeStatus.MissingInAction));
            }
            finally
            {
                roleField.SetValue(null, prevRole);
                deadField.SetValue(null, prevDead);
            }
        }

        [Fact]
        public void TttTextSanitizer_StripsRichTextInjectionControlCharsAndPreservesCleanText()
        {
            Assert.Equal("TRAITOR", TttTextSanitizer.StripRichTextTags("<color=#FF0000><b>TRAITOR</b></color>"));
            Assert.Equal("TRAITOR", TttTextSanitizer.SanitizeRichText("<color=#FF0000><b>TRAITOR</b></color>"));
            Assert.Equal("BIG TEXT", TttTextSanitizer.SanitizeRichText("<size=300>BIG TEXT</size>"));
            Assert.Equal("HelloWorld", TttTextSanitizer.SanitizeRichText("Hello\r\n\t\0World\x07"));
            Assert.Equal("Safe Viking 123!", TttTextSanitizer.SanitizeRichText("  Safe Viking 123!  "));
            Assert.Equal("abc", TttTextSanitizer.SanitizeRichText("abcdef", maxLength: 3));
            Assert.Equal(string.Empty, TttTextSanitizer.SanitizeRichText(null));
            Assert.Equal(string.Empty, TttTextSanitizer.StripRichTextTags(null));
        }

        [Fact]
        public void ComputeRoundAccolades_PopulatesMvpMasterDetectiveSilentAssassinAndTriggerHappy()
        {
            var participants = new List<PlayerSessionState>
            {
                new PlayerSessionState
                {
                    SteamId = 1UL,
                    PlayerName = "DetectiveOdin",
                    Role = TttRole.Detective,
                    IsAlive = true,
                    Karma = 1000,
                    EnemyKills = 2,
                    CorpsesIdentified = 3,
                    FriendlyDamageDealt = 0f
                },
                new PlayerSessionState
                {
                    SteamId = 2UL,
                    PlayerName = "LokiShadow",
                    Role = TttRole.Traitor,
                    IsAlive = false,
                    Karma = 950,
                    EnemyKills = 3,
                    CorpsesIdentified = 0,
                    FriendlyDamageDealt = 0f
                },
                new PlayerSessionState
                {
                    SteamId = 3UL,
                    PlayerName = "TriggerThor",
                    Role = TttRole.Innocent,
                    IsAlive = true,
                    Karma = 780,
                    EnemyKills = 0,
                    CorpsesIdentified = 1,
                    FriendlyDamageDealt = 65f
                }
            };

            var roundKills = new Dictionary<ulong, int>
            {
                { 1UL, 2 },
                { 2UL, 3 },
                { 3UL, 0 }
            };

            List<AccoladeEntry> accolades = RoundStateMachine.ComputeRoundAccolades(
                participants,
                roundKills,
                WinningTeam.Innocents);

            Assert.Equal(4, accolades.Count);

            AccoladeEntry mvp = accolades.Single(a => a.Title == "MVP");
            Assert.Equal("DetectiveOdin", mvp.WinnerName);

            AccoladeEntry masterDet = accolades.Single(a => a.Title == "Master Detective");
            Assert.Equal("DetectiveOdin", masterDet.WinnerName);
            Assert.Contains("3", masterDet.Detail);

            AccoladeEntry silentAssassin = accolades.Single(a => a.Title == "Silent Assassin");
            Assert.Equal("LokiShadow", silentAssassin.WinnerName);
            Assert.Contains("3", silentAssassin.Detail);

            AccoladeEntry triggerHappy = accolades.Single(a => a.Title == "Trigger-Happy");
            Assert.Equal("TriggerThor", triggerHappy.WinnerName);
            Assert.Contains("65", triggerHappy.Detail);
        }

        [Fact]
        public void DormantWorldHint_SuppressedWhenPartyHubLoadedOrEscapeMenuVisible()
        {
            Assert.True(TttHudOverlay.ShouldShowDormantWorldHintCore(
                isHostMenuOpen: false,
                isOtherPartyModActive: false,
                isPartyHubLoaded: false,
                isEscapeMenuVisible: false));

            Assert.False(TttHudOverlay.ShouldShowDormantWorldHintCore(
                isHostMenuOpen: false,
                isOtherPartyModActive: false,
                isPartyHubLoaded: true,
                isEscapeMenuVisible: false));

            Assert.False(TttHudOverlay.ShouldShowDormantWorldHintCore(
                isHostMenuOpen: false,
                isOtherPartyModActive: false,
                isPartyHubLoaded: false,
                isEscapeMenuVisible: true));

            Assert.False(TttHudOverlay.ShouldShowDormantWorldHintCore(
                isHostMenuOpen: true,
                isOtherPartyModActive: false,
                isPartyHubLoaded: false,
                isEscapeMenuVisible: false));

            Assert.False(TttHudOverlay.ShouldShowDormantWorldHintCore(
                isHostMenuOpen: false,
                isOtherPartyModActive: true,
                isPartyHubLoaded: false,
                isEscapeMenuVisible: false));
        }

        [Fact]
        public void TacticalRadar_FillsOuterCornersWithOpaqueObsidianOakMask_AndObsidianOakThemeMatchesSpec()
        {
            UnityEngine.Color32 expectedMask = new UnityEngine.Color32(14, 10, 7, 252);
            Assert.Equal(expectedMask, TttTacticalRadar.OuterCornerMaskColor);
            Assert.Equal(expectedMask, TttTacticalRadar.SampleBackgroundTemplatePixel(0, 0));
            Assert.Equal(expectedMask, TttTacticalRadar.SampleBackgroundTemplatePixel(127, 0));
            Assert.Equal(expectedMask, TttTacticalRadar.SampleBackgroundTemplatePixel(0, 127));
            Assert.Equal(expectedMask, TttTacticalRadar.SampleBackgroundTemplatePixel(127, 127));

            Assert.Equal(0.985f, TttObsidianOakTheme.PanelBackground.a, precision: 3);
            Assert.Equal("#0D0906", TttObsidianOakTheme.PanelHex);
            Assert.Equal("#16100B", TttObsidianOakTheme.CardWellHex);
            Assert.Equal("#A67C37", TttObsidianOakTheme.BronzeBorderHex);
            Assert.Equal("#FFE082", TttObsidianOakTheme.OuterGoldHex);
            Assert.Equal("#FFFDF7", TttObsidianOakTheme.PrimaryTextHex);
            Assert.Equal("#EADBC0", TttObsidianOakTheme.SubtextHex);
            Assert.Equal("#C9831A", TttObsidianOakTheme.AmberGoldHex);
            Assert.Equal("#1B733E", TttObsidianOakTheme.PineEmeraldHex);
            Assert.Equal("#962424", TttObsidianOakTheme.BloodCrimsonHex);
            Assert.Equal("#14110E", TttObsidianOakTheme.DisabledDarkHex);
        }

        [Fact]
        public void TacticalRadarLegendPalette_AndStaminaVitalBarMath_MatchDarkCharredOakPolishSpec()
        {
            // Dark charred-oak legend fill Color(0.11f, 0.085f, 0.06f, 0.90f), warm-bronze #C89B4C border, 10-11px text
            Assert.Equal(0.11f, TttTacticalRadar.RadarLegendBackgroundColor.r, precision: 3);
            Assert.Equal(0.085f, TttTacticalRadar.RadarLegendBackgroundColor.g, precision: 3);
            Assert.Equal(0.06f, TttTacticalRadar.RadarLegendBackgroundColor.b, precision: 3);
            Assert.Equal(0.90f, TttTacticalRadar.RadarLegendBackgroundColor.a, precision: 3);

            Assert.Equal(200f / 255f, TttTacticalRadar.RadarLegendBorderColor.r, precision: 3);
            Assert.Equal(155f / 255f, TttTacticalRadar.RadarLegendBorderColor.g, precision: 3);
            Assert.Equal(76f / 255f, TttTacticalRadar.RadarLegendBorderColor.b, precision: 3);

            Assert.InRange(TttTacticalRadar.RadarLegendPrimaryFontSize, 10, 11);
            Assert.InRange(TttTacticalRadar.RadarLegendCompactFontSize, 10, 11);
            Assert.True(TttTacticalRadar.RadarLegendTextColor.r >= 0.95f && TttTacticalRadar.RadarLegendTextColor.g >= 0.92f);

            // Linear IMGUI correction darkens sRGB 0.11 into deep charred-oak ~0.0116 instead of pale washed-out grey
            float linearDarkR = TttHudOverlay.SrgbChannelToImGuiLinear(TttTacticalRadar.RadarLegendBackgroundColor.r);
            Assert.InRange(linearDarkR, 0.008f, 0.016f);
            Assert.Equal(0f, TttHudOverlay.SrgbChannelToImGuiLinear(-0.5f), precision: 4);
            Assert.Equal(1f, TttHudOverlay.SrgbChannelToImGuiLinear(1.5f), precision: 4);

            // Vital bar fill fraction math for HP & golden-amber Stamina bars
            Assert.Equal(0f, TttHudOverlay.ComputeVitalBarFillFractionCore(-10f, 100f), precision: 4);
            Assert.Equal(0f, TttHudOverlay.ComputeVitalBarFillFractionCore(float.NaN, 100f), precision: 4);
            Assert.Equal(0f, TttHudOverlay.ComputeVitalBarFillFractionCore(50f, 0f), precision: 4);
            Assert.Equal(0.5f, TttHudOverlay.ComputeVitalBarFillFractionCore(50f, 100f), precision: 4);
            Assert.Equal(0.75f, TttHudOverlay.ComputeVitalBarFillFractionCore(75f, 100f), precision: 4);
            Assert.Equal(1f, TttHudOverlay.ComputeVitalBarFillFractionCore(140f, 100f), precision: 4);
        }

        [Fact]
        public void FjordKeepCourtyardGeometry_SealsFloatingWallsAndRemovesStrayBeamsRaftersAndOrphanPosts()
        {
            ArenaDefinition fjordKeep = BlueprintArenaLoader.LoadArena("FjordKeep");
            List<BlueprintPieceDef> sanitized = FjordKeepCourtyardGeometry.BuildSanitizedSpawnPieces(
                fjordKeep.Name,
                fjordKeep.Pieces);

            bool InHall(BlueprintPieceDef p) =>
                p.PosX >= FjordKeepCourtyardGeometry.HallMinX &&
                p.PosX <= FjordKeepCourtyardGeometry.HallMaxX &&
                p.PosZ >= FjordKeepCourtyardGeometry.HallMinZ &&
                p.PosZ <= FjordKeepCourtyardGeometry.HallMaxZ;

            // Zero floating mezzanine wood floors, dangling Y=4 parapet cubes, gappy dark rafters,
            // side wall wood_door gaps, orphan wall-lantern posts, or floor-sunk benches inside the courtyard
            Assert.DoesNotContain(sanitized, p => InHall(p) && string.Equals(p.Prefab, "wood_floor", StringComparison.OrdinalIgnoreCase) && p.PosY >= 3.5f);
            Assert.DoesNotContain(sanitized, p => InHall(p) && string.Equals(p.Prefab, "stone_wall_1x1", StringComparison.OrdinalIgnoreCase) && p.PosY >= 3.5f && p.PosY <= 4.5f);
            Assert.DoesNotContain(sanitized, p => InHall(p) && string.Equals(p.Prefab, "darkwood_roof_45", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(sanitized, p => InHall(p) && string.Equals(p.Prefab, "wood_roof_top_45", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(sanitized, p => InHall(p) && string.Equals(p.Prefab, "wood_door", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(sanitized, p => InHall(p) && string.Equals(p.Prefab, "piece_bench01", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(sanitized, p => InHall(p) && string.Equals(p.Prefab, "piece_table", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(sanitized, p => InHall(p) && string.IsNullOrWhiteSpace(p.AdditionalInfo) &&
                (string.Equals(p.Prefab, "piece_dvergr_wall_lantern", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(p.Prefab, "piece_dvergr_pole", StringComparison.OrdinalIgnoreCase)));

            // Continuous West (X=-11) & East (X=+11) stone_wall_4x2 coverage at Z={-35,-31,-27,-23} across Y={0,2,4}
            float[] expectedZ = { -35f, -31f, -27f, -23f };
            float[] expectedY = { 0f, 2f, 4f };
            foreach (float x in new[] { -11f, 11f })
            {
                foreach (float z in expectedZ)
                {
                    foreach (float y in expectedY)
                    {
                        Assert.Contains(sanitized, p =>
                            string.Equals(p.Prefab, "stone_wall_4x2", StringComparison.OrdinalIgnoreCase) &&
                            Math.Abs(p.PosX - x) < 0.01f &&
                            Math.Abs(p.PosY - y) < 0.01f &&
                            Math.Abs(p.PosZ - z) < 0.01f);
                    }
                }
            }

            // Corner pillars seal all 4 courtyard corners across Y={0,2,4}
            Assert.Equal(12, sanitized.Count(p =>
                InHall(p) && string.Equals(p.Prefab, "stone_pillar", StringComparison.OrdinalIgnoreCase)));

            // Crenellated battlements crown the Y=4 stone walls at Y=5.45
            Assert.True(sanitized.Count(p =>
                InHall(p) && string.Equals(p.Prefab, "stone_wall_1x1", StringComparison.OrdinalIgnoreCase) && Math.Abs(p.PosY - 5.45f) < 0.01f) >= 35);

            // Tagged chandelier_1 trap pieces remain preserved
            Assert.Contains(sanitized, p => string.Equals(p.AdditionalInfo, "chandelier_1", StringComparison.OrdinalIgnoreCase));

            // Spawn Y normalization seats old mezzanine hall spawns onto the stone courtyard floor
            Assert.Equal(1.0f, FjordKeepCourtyardGeometry.NormalizeSpawnY("FjordKeep", -8f, 5f, -28f), precision: 3);
            Assert.Equal(1.0f, FjordKeepCourtyardGeometry.NormalizeSpawnY("FjordKeep", -6f, 1f, -30f), precision: 3);
            Assert.Equal(5.0f, FjordKeepCourtyardGeometry.NormalizeSpawnY("FjordKeep", -6f, 5f, 26f), precision: 3);
            Assert.Equal(5.0f, FjordKeepCourtyardGeometry.NormalizeSpawnY("MeadhallVillage", -8f, 5f, -28f), precision: 3);
        }
    }
}
