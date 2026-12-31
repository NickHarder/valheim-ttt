using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
    }
}
