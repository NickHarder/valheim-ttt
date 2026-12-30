#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using UnityEngine;
using ValheimTTT.Arena;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.Server;
using Xunit;

namespace ValheimTTT.Tests
{
    [CollectionDefinition("SessionGateShared", DisableParallelization = true)]
    public sealed class SessionGateSharedCollection { }

    [Collection("SessionGateShared")]
    public sealed class ExpansionsV35Tests
    {
        // ------------------------------------------------------------------
        // 1. P0 Regression: TttCalloutCatalog 1:1 Parity (IDs 1..8)
        // ------------------------------------------------------------------

        [Fact]
        public void TttCalloutCatalog_AllIds1To8_MaintainExact1To1LabelAndBroadcastParity()
        {
            IReadOnlyList<TttCalloutEntry> entries = TttCalloutCatalog.GetEntries();
            Assert.Equal(8, entries.Count);
            Assert.False(TttCalloutCatalog.IsValidId(0));
            Assert.False(TttCalloutCatalog.IsValidId(9));

            for (int id = TttCalloutCatalog.MinId; id <= TttCalloutCatalog.MaxId; id++)
            {
                Assert.True(TttCalloutCatalog.IsValidId(id), $"Expected ID {id} to be valid.");
                Assert.True(TttCalloutCatalog.TryGetEntry(id, out TttCalloutEntry entry));
                Assert.Equal(id, entry.Id);
                Assert.False(string.IsNullOrWhiteSpace(entry.ShortLabel));
                Assert.Equal(entry.ShortLabel, TttCalloutCatalog.GetShortLabel(id));

                string wheelLabel = TttCalloutCatalog.FormatWheelLabel(id, "Bjorn");
                string broadcast = TttCalloutCatalog.FormatBroadcastMessage(id, "Eirik", "Bjorn");
                string body = TttCalloutCatalog.FormatCalloutBody(id, "Bjorn");

                Assert.False(string.IsNullOrWhiteSpace(wheelLabel));
                Assert.False(string.IsNullOrWhiteSpace(broadcast));
                Assert.False(string.IsNullOrWhiteSpace(body));
                Assert.StartsWith("Eirik: ", broadcast, StringComparison.Ordinal);
                Assert.Equal(body, broadcast.Substring("Eirik: ".Length));

                if (entry.RequiresTarget)
                {
                    Assert.Contains("Bjorn", wheelLabel, StringComparison.Ordinal);
                    Assert.Contains("Bjorn", broadcast, StringComparison.Ordinal);
                    Assert.Contains("someone", TttCalloutCatalog.FormatWheelLabel(id, null), StringComparison.Ordinal);
                }
            }

            // Explicit P0 regression guard on ID 2 (PROVEN INNOCENT) vs ID 3 (TRAITOR!)
            string id2Short = TttCalloutCatalog.GetShortLabel(2);
            string id2Wheel = TttCalloutCatalog.FormatWheelLabel(2, "Bjorn");
            string id2Broadcast = TttCalloutCatalog.FormatBroadcastMessage(2, "Eirik", "Bjorn");
            Assert.Contains("Innocent", id2Short, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Innocent", id2Wheel, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Innocent", id2Broadcast, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Traitor", id2Short, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Traitor", id2Wheel, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Traitor", id2Broadcast, StringComparison.OrdinalIgnoreCase);

            string id3Short = TttCalloutCatalog.GetShortLabel(3);
            string id3Wheel = TttCalloutCatalog.FormatWheelLabel(3, "Loki");
            string id3Broadcast = TttCalloutCatalog.FormatBroadcastMessage(3, "Eirik", "Loki");
            Assert.Contains("TRAITOR", id3Short, StringComparison.Ordinal);
            Assert.Contains("TRAITOR", id3Wheel, StringComparison.Ordinal);
            Assert.Contains("TRAITOR", id3Broadcast, StringComparison.Ordinal);
            Assert.DoesNotContain("Innocent", id3Short, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Innocent", id3Wheel, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Innocent", id3Broadcast, StringComparison.OrdinalIgnoreCase);

            // Semantic parity checks across the remaining 6 callout IDs (1, 4, 5, 6, 7, 8)
            Assert.Contains("attack", TttCalloutCatalog.GetShortLabel(1), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("attack", TttCalloutCatalog.FormatWheelLabel(1, "Bjorn"), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("attack", TttCalloutCatalog.FormatBroadcastMessage(1, "Eirik", "Bjorn"), StringComparison.OrdinalIgnoreCase);

            Assert.Contains("body", TttCalloutCatalog.GetShortLabel(4), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("body", TttCalloutCatalog.FormatWheelLabel(4, "Bjorn"), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("body", TttCalloutCatalog.FormatBroadcastMessage(4, "Eirik", "Bjorn"), StringComparison.OrdinalIgnoreCase);

            Assert.Contains("suspicious", TttCalloutCatalog.GetShortLabel(5), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("suspicious", TttCalloutCatalog.FormatWheelLabel(5, "Bjorn"), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("suspicious", TttCalloutCatalog.FormatBroadcastMessage(5, "Eirik", "Bjorn"), StringComparison.OrdinalIgnoreCase);

            Assert.Contains("with", TttCalloutCatalog.GetShortLabel(6), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("with Bjorn", TttCalloutCatalog.FormatWheelLabel(6, "Bjorn"), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("with Bjorn", TttCalloutCatalog.FormatBroadcastMessage(6, "Eirik", "Bjorn"), StringComparison.OrdinalIgnoreCase);

            Assert.Contains("tester", TttCalloutCatalog.GetShortLabel(7), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("tester", TttCalloutCatalog.FormatWheelLabel(7, "Bjorn"), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("tester", TttCalloutCatalog.FormatBroadcastMessage(7, "Eirik", "Bjorn"), StringComparison.OrdinalIgnoreCase);

            Assert.Contains("clear", TttCalloutCatalog.GetShortLabel(8), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("clear", TttCalloutCatalog.FormatWheelLabel(8, "Bjorn"), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("clear", TttCalloutCatalog.FormatBroadcastMessage(8, "Eirik", "Bjorn"), StringComparison.OrdinalIgnoreCase);

            // Rich-text tag sanitization in sender & target names
            string sanitized = TttCalloutCatalog.FormatBroadcastMessage(3, "<color=red>Eirik</color>", "<b>Loki</b>");
            Assert.DoesNotContain("<color", sanitized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<b>", sanitized, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Eirik", sanitized, StringComparison.Ordinal);
            Assert.Contains("Loki", sanitized, StringComparison.Ordinal);
        }

        // ------------------------------------------------------------------
        // 2. AI 2.0 Zero-RDM: TttBotSuspicionEngine
        // ------------------------------------------------------------------

        [Fact]
        public void TttBotSuspicionEngine_ZeroRdm_RequiresObservableEvidenceAndRespectsTesterClearance()
        {
            const ulong observerBot = 76561198095000001UL;
            const ulong unrevealedTraitor = 76561198095000002UL;
            const ulong contrabandTraitor = 76561198095000003UL;
            const ulong testerSubject = 76561198095000004UL;

            var engine = new TttBotSuspicionEngine();

            // Zero evidence -> unrevealed Traitor is NOT hostile (zero RDM)
            Assert.Equal(0f, engine.GetSuspicion(observerBot, unrevealedTraitor), 3);
            Assert.False(engine.IsConfirmedHostile(observerBot, unrevealedTraitor));
            Assert.Equal(0UL, engine.GetHighestHostileCandidate(observerBot));

            // Non-contraband standard floor weapons do NOT trigger contraband suspicion
            Assert.False(TttBotSuspicionEngine.IsContrabandWeapon("TTT_Arbalest"));
            Assert.False(TttBotSuspicionEngine.IsContrabandWeapon("TTT_Crowbar"));
            engine.RecordContrabandSighting(observerBot, unrevealedTraitor, "TTT_Arbalest");
            Assert.False(engine.IsConfirmedHostile(observerBot, unrevealedTraitor));

            // Witnessed unprovoked attack (+100) flips IsConfirmedHostile == true
            engine.RecordWitnessedAttack(observerBot, unrevealedTraitor);
            Assert.True(engine.GetSuspicion(observerBot, unrevealedTraitor) >= TttBotSuspicionEngine.HostileThreshold);
            Assert.True(engine.IsConfirmedHostile(observerBot, unrevealedTraitor));
            Assert.Equal(unrevealedTraitor, engine.GetHighestHostileCandidate(observerBot));

            // Contraband Traitor weapon (+85) flips IsConfirmedHostile == true
            Assert.True(TttBotSuspicionEngine.IsContrabandWeapon("TTT_AssassinDagger"));
            Assert.True(TttBotSuspicionEngine.IsContrabandWeapon("TTT_RunicC4"));
            Assert.True(TttBotSuspicionEngine.IsContrabandWeapon("TTT_FramingVial"));
            engine.RecordContrabandSighting(observerBot, contrabandTraitor, "TTT_AssassinDagger");
            Assert.Equal(85f, engine.GetSuspicion(observerBot, contrabandTraitor), 3);
            Assert.True(engine.IsConfirmedHostile(observerBot, contrabandTraitor));

            // Dvergr Tester RED (+100) flips IsConfirmedHostile == true
            engine.RecordTesterRed(observerBot, testerSubject);
            Assert.True(engine.IsConfirmedHostile(observerBot, testerSubject));
            Assert.False(engine.IsProvenInnocent(observerBot, testerSubject));

            // Dvergr Tester GREEN (-100) clears suspicion and marks Proven Innocent
            engine.RecordTesterGreen(observerBot, testerSubject);
            Assert.False(engine.IsConfirmedHostile(observerBot, testerSubject));
            Assert.True(engine.IsProvenInnocent(observerBot, testerSubject));
            Assert.Equal(-100f, engine.GetSuspicion(observerBot, testerSubject), 3);

            // Soft Detective callout (+70) alone does not override a -100 green clearance
            engine.RecordDetectiveCallout(observerBot, testerSubject);
            Assert.False(engine.IsConfirmedHostile(observerBot, testerSubject));

            // Catching even a previously Tester-green player attacking red-handed (+100) overrides clearance
            engine.RecordWitnessedAttack(observerBot, testerSubject);
            Assert.True(engine.IsConfirmedHostile(observerBot, testerSubject));

            // Positive suspicion decays cleanly over time without disturbing negative green floors
            engine.RecordTesterGreen(observerBot, contrabandTraitor);
            Assert.Equal(-100f, engine.GetSuspicion(observerBot, contrabandTraitor), 3);
            engine.Decay(dt: 15f, ratePerSecond: 2f);
            Assert.Equal(70f, engine.GetSuspicion(observerBot, unrevealedTraitor), 3);
            Assert.False(engine.IsConfirmedHostile(observerBot, unrevealedTraitor));
            Assert.Equal(-100f, engine.GetSuspicion(observerBot, contrabandTraitor), 3);
        }

        // ------------------------------------------------------------------
        // 3. Valheim 1.0 Twists (Portals, Tar Flask, Framing Vial, Hearth Hub)
        // ------------------------------------------------------------------

        [Fact]
        public void PocketPortalPairEngine_TwoAnchorActivation_AllowsFourTransitsAndExpiresOnFifthOrAfter25Sec()
        {
            const ulong ownerId = 76561198095010001UL;
            var anchorA = new Vector3(10f, 5600f, 10f);
            var anchorB = new Vector3(34f, 5600f, 22f);

            var engine = new PocketPortalPairEngine();

            // 1. Place Anchor A -> pending, not yet active
            Assert.True(engine.TryPlacePortalAnchor(ownerId, anchorA, nowSec: 100f, out bool activatedAfterA, out _));
            Assert.False(activatedAfterA);
            Assert.True(engine.HasPendingAnchor(ownerId));
            Assert.Equal(0, engine.ActivePairCount);

            // Placing Anchor B directly on top of Anchor A is rejected
            Assert.False(engine.TryPlacePortalAnchor(ownerId, anchorA, nowSec: 101f, out bool sameSpotActivated, out _));
            Assert.False(sameSpotActivated);

            // 2. Place Anchor B -> activates pair cleanly
            Assert.True(engine.TryPlacePortalAnchor(
                ownerId,
                anchorB,
                nowSec: 102f,
                out bool activatedAfterB,
                out PocketPortalPairEngine.PocketPortalPairState? pair));
            Assert.True(activatedAfterB);
            Assert.NotNull(pair);
            Assert.False(engine.HasPendingAnchor(ownerId));
            Assert.Equal(1, engine.ActivePairCount);
            Assert.Equal(4, pair!.RemainingTransits);

            // 3. Four transits alternate A <-> B cleanly
            Assert.True(engine.TryTransitEntity(anchorA, nowSec: 103f, out Vector3 exit1, out bool exp1));
            Assert.Equal(anchorB, exit1);
            Assert.False(exp1);

            Assert.True(engine.TryTransitEntity(anchorB, nowSec: 104f, out Vector3 exit2, out bool exp2));
            Assert.Equal(anchorA, exit2);
            Assert.False(exp2);

            Assert.True(engine.TryTransitEntity(anchorA, nowSec: 105f, out Vector3 exit3, out bool exp3));
            Assert.Equal(anchorB, exit3);
            Assert.False(exp3);

            Assert.True(engine.TryTransitEntity(anchorB, nowSec: 106f, out Vector3 exit4, out bool exp4));
            Assert.Equal(anchorA, exit4);
            Assert.True(exp4);
            Assert.Equal(0, engine.ActivePairCount);

            // 4. 5th transit attempt fails because pair expired after 4 transits
            Assert.False(engine.TryTransitEntity(anchorA, nowSec: 107f, out _, out _));

            // 5. Lifetime expiry: a new pair stays active before +25s and expires at > 25s
            Assert.True(engine.TryPlacePortalAnchor(ownerId, anchorA, nowSec: 200f, out _));
            Assert.True(engine.TryPlacePortalAnchor(ownerId, anchorB, nowSec: 200f, out bool secondPairActive));
            Assert.True(secondPairActive);
            Assert.Equal(1, engine.ActivePairCount);

            // Entity bounce cooldown (1.5s) blocks instant double-bounce for the same entityKey
            Assert.True(engine.TryTransitEntity(entityKey: 555UL, anchorA, nowSec: 224.0f, out Vector3 timedExit, out bool timedExp, out _));
            Assert.Equal(anchorB, timedExit);
            Assert.False(timedExp);
            Assert.False(engine.TryTransitEntity(entityKey: 555UL, anchorB, nowSec: 224.5f, out _, out _, out _));

            // Past 25s (t = 225.1f) the pair expires cleanly
            Assert.False(engine.TryTransitEntity(anchorA, nowSec: 225.1f, out _, out _));
            Assert.Equal(0, engine.ActivePairCount);
        }

        [Fact]
        public void TarFlaskHazardEngine_SlowsInRadiusAndIgnitesFor45BonusDamageOnce()
        {
            const ulong throwerId = 76561198095020001UL;
            const ulong igniterId = 76561198095020002UL;
            var center = new Vector3(12f, 5600f, -8f);

            var engine = new TarFlaskHazardEngine();
            int puddleId = engine.SpawnTarPuddle(throwerId, center, nowSec: 50f);
            Assert.True(puddleId > 0);
            Assert.Equal(1, engine.ActivePuddleCount);

            // Inside radius -> slowed to 0.65f
            var insidePos = new Vector3(14.5f, 5600f, -8f);
            Assert.True(engine.IsPlayerTarred(insidePos, nowSec: 51f));
            Assert.Equal(0.65f, engine.GetMovementSpeedMultiplier(insidePos, nowSec: 51f), 3);

            // Outside radius or vertically distant -> full 1.0f speed
            var outsidePos = new Vector3(20f, 5600f, -8f);
            var upperFloorPos = new Vector3(12f, 5605f, -8f);
            Assert.False(engine.IsPlayerTarred(outsidePos, nowSec: 51f));
            Assert.Equal(1.0f, engine.GetMovementSpeedMultiplier(outsidePos, nowSec: 51f), 3);
            Assert.False(engine.IsPlayerTarred(upperFloorPos, nowSec: 51f));

            // Fire overlapping the tar puddle triggers 45f bonus damage and consumes unignited puddle
            bool ignited = engine.TryIgniteTarAt(
                firePos: new Vector3(15f, 5600f, -8f),
                fireRadius: 2.0f,
                nowSec: 52f,
                igniterSteamId: igniterId,
                out Vector3 ignitedCenter,
                out float bonusDamage,
                out int ignitedPuddleId);

            Assert.True(ignited);
            Assert.Equal(center, ignitedCenter);
            Assert.Equal(45f, bonusDamage, 3);
            Assert.Equal(puddleId, ignitedPuddleId);

            // Consumed puddle cannot be ignited a second time
            Assert.False(engine.TryIgniteTarAt(center, fireRadius: 2.0f, nowSec: 52.5f, out _, out _));

            // Burning puddle applies 12 DPS burn attributed to the igniter, then expires cleanly
            Assert.True(engine.IsPlayerInIgnitedTar(insidePos, nowSec: 53f, out float burnDps, out ulong attributedIgniter));
            Assert.Equal(12f, burnDps, 3);
            Assert.Equal(igniterId, attributedIgniter);

            engine.Tick(nowSec: 60f);
            Assert.Equal(0, engine.ActivePuddleCount);
            Assert.False(engine.IsPlayerTarred(insidePos, nowSec: 60f));
        }

        [Fact]
        public void FramingVialEngine_SpoofsFramedInnocentDnaUnder40SecAndDecaysToTrueKillerAt40Sec()
        {
            const ulong traitorId = 76561198095030001UL;
            const ulong framedInnocentId = 76561198095030002UL;
            const int corpseUid = 404;

            var engine = new FramingVialEngine();

            // Self-tag or zero ID rejected
            Assert.False(engine.TryApplyFrameTag(traitorId, traitorId, nowSec: 100f));
            Assert.False(engine.TryApplyFrameTag(0UL, framedInnocentId, nowSec: 100f));

            // Arm framing tag on innocent at t = 100s (45s arm window)
            Assert.True(engine.TryApplyFrameTag(traitorId, framedInnocentId, nowSec: 100f));
            Assert.True(engine.HasActiveFrameTag(traitorId, nowSec: 110f, out ulong activeFramed));
            Assert.Equal(framedInnocentId, activeFramed);

            // Kill occurs at t = 110s -> check direct ResolveEffectiveCorpseDnaKiller across 0..39.9s vs >= 40.0s
            ulong atKill = engine.ResolveEffectiveCorpseDnaKiller(traitorId, killTimeSec: 110f, queryTimeSec: 110.0f, out bool framedAt0);
            Assert.True(framedAt0);
            Assert.Equal(framedInnocentId, atKill);

            ulong at39Point9 = engine.ResolveEffectiveCorpseDnaKiller(traitorId, killTimeSec: 110f, queryTimeSec: 149.9f, out bool framedAt39Point9);
            Assert.True(framedAt39Point9);
            Assert.Equal(framedInnocentId, at39Point9);

            ulong at40Point0 = engine.ResolveEffectiveCorpseDnaKiller(traitorId, killTimeSec: 110f, queryTimeSec: 150.0f, out bool framedAt40Point0);
            Assert.False(framedAt40Point0);
            Assert.Equal(traitorId, at40Point0);

            // Consume frame onto specific corpseUid and verify corpse-keyed decay boundary as well
            Assert.True(engine.TryConsumeFrameForCorpseKill(corpseUid, traitorId, killTimeSec: 110f));
            Assert.False(engine.HasActiveFrameTag(traitorId, nowSec: 111f, out _));

            Assert.Equal(
                framedInnocentId,
                engine.ResolveCorpseDnaByUid(corpseUid, traitorId, queryTimeSec: 149.9f, out bool corpseFramed));
            Assert.True(corpseFramed);

            Assert.Equal(
                traitorId,
                engine.ResolveCorpseDnaByUid(corpseUid, traitorId, queryTimeSec: 150.0f, out bool corpseDecayed));
            Assert.False(corpseDecayed);

            // Framing tag expires if kill happens > 45s after arming
            Assert.True(engine.TryApplyFrameTag(traitorId, framedInnocentId, nowSec: 300f));
            Assert.Equal(
                traitorId,
                engine.ResolveEffectiveCorpseDnaKiller(traitorId, killTimeSec: 346f, queryTimeSec: 347f, out bool expiredArmFramed));
            Assert.False(expiredArmFramed);
        }

        [Fact]
        public void HearthSocialHubEngine_Requires6SecNearLitHearthWithCompany_SoloNeverGetsRested()
        {
            const ulong soloViking = 76561198095040001UL;
            const ulong socialViking = 76561198095040002UL;

            var engine = new HearthSocialHubEngine();

            // Solo player next to lit hearth for 10s NEVER receives Hearth Rested
            for (int i = 0; i < 10; i++)
            {
                bool soloRested = engine.UpdatePlayerHearthProximity(soloViking, nearLitHearth: true, nearbyLivingVikings: 0, dt: 1.0f);
                Assert.False(soloRested);
            }

            Assert.False(engine.IsHearthRested(soloViking));
            Assert.Equal(1.0f, engine.GetStaminaRegenMultiplier(soloViking), 3);
            Assert.Equal(0f, engine.GetFogPierceBonusMeters(soloViking, RoundMutator.NiflheimDenseMist), 3);

            // Player with >= 1 living Viking near lit hearth builds progress over 5.5s (not yet rested), then hits rested at 6.0s
            Assert.False(engine.UpdatePlayerHearthProximity(socialViking, nearLitHearth: true, nearbyLivingVikings: 1, dt: 5.5f));
            Assert.False(engine.IsHearthRested(socialViking));
            Assert.Equal(5.5f, engine.GetGatherProgressSeconds(socialViking), 3);

            Assert.True(engine.UpdatePlayerHearthProximity(socialViking, nearLitHearth: true, nearbyLivingVikings: 1, dt: 0.5f));
            Assert.True(engine.IsHearthRested(socialViking));
            Assert.Equal(1.15f, engine.GetStaminaRegenMultiplier(socialViking), 3);
            Assert.Equal(4.0f, engine.GetFogPierceBonusMeters(socialViking, RoundMutator.NiflheimDenseMist), 3);
            Assert.Equal(0f, engine.GetFogPierceBonusMeters(socialViking, RoundMutator.None), 3);

            // Unlit hearth never grants rested even with company
            const ulong coldHearthViking = 76561198095040003UL;
            Assert.False(engine.UpdatePlayerHearthProximity(coldHearthViking, nearLitHearth: false, nearbyLivingVikings: 3, dt: 8.0f));
            Assert.False(engine.IsHearthRested(coldHearthViking));
        }

        // ------------------------------------------------------------------
        // 4. TttBalanceConfig v3.5 JSON Round-Trip, Sanitize & Config Snapshot
        // ------------------------------------------------------------------

        [Fact]
        public void TttBalanceConfig_V35Fields_RoundTripJsonCompressedAndSanitizeCleanly()
        {
            var custom = new TttBalanceData
            {
                SchemaVersion = 2,
                PocketPortalDurationSec = 32.5f,
                PocketPortalMaxTransits = 6,
                TarFlaskSlowMultiplier = 0.55f,
                TarFlaskDurationSec = 7.5f,
                TarFlaskRadiusMeters = 4.8f,
                TarFlaskIgnitionBonusDamage = 55f,
                FramingVialTagRangeMeters = 4.2f,
                FramingVialTagWindowSec = 60f,
                FramingVialFalseDnaDurationSec = 35f,
                HearthRestedRadiusMeters = 5.5f,
                HearthRestedGatherSec = 8.0f,
                HearthRestedMistPierceMeters = 6.5f,
                HearthRestedEnabled = false,
                MusicStingersEnabled = false,
                TacticalRadarEnabled = false
            };

            string json = TttBalanceConfig.SerializeToJson(custom);
            Assert.True(TttBalanceConfig.TryDeserializeFromJson(json, out TttBalanceData decoded, out string err));
            Assert.Equal(string.Empty, err);

            Assert.Equal(32.5f, decoded.PocketPortalDurationSec, 3);
            Assert.Equal(6, decoded.PocketPortalMaxTransits);
            Assert.Equal(0.55f, decoded.TarFlaskSlowMultiplier, 3);
            Assert.Equal(7.5f, decoded.TarFlaskDurationSec, 3);
            Assert.Equal(4.8f, decoded.TarFlaskRadiusMeters, 3);
            Assert.Equal(55f, decoded.TarFlaskIgnitionBonusDamage, 3);
            Assert.Equal(4.2f, decoded.FramingVialTagRangeMeters, 3);
            Assert.Equal(60f, decoded.FramingVialTagWindowSec, 3);
            Assert.Equal(35f, decoded.FramingVialFalseDnaDurationSec, 3);
            Assert.Equal(5.5f, decoded.HearthRestedRadiusMeters, 3);
            Assert.Equal(8.0f, decoded.HearthRestedGatherSec, 3);
            Assert.Equal(6.5f, decoded.HearthRestedMistPierceMeters, 3);
            Assert.False(decoded.HearthRestedEnabled);
            Assert.False(decoded.MusicStingersEnabled);
            Assert.False(decoded.TacticalRadarEnabled);

            // Compressed Deflate round-trip applies all v3.5 fields cleanly
            try
            {
                byte[] compressed = TttBalanceConfig.ToCompressedBytes(custom);
                Assert.True(TttBalanceConfig.ApplyCompressedBytes(compressed));
                Assert.Equal(32.5f, TttBalanceConfig.Current.PocketPortalDurationSec, 3);
                Assert.Equal(6, TttBalanceConfig.Current.PocketPortalMaxTransits);
                Assert.False(TttBalanceConfig.Current.HearthRestedEnabled);
                Assert.False(TttBalanceConfig.Current.MusicStingersEnabled);
                Assert.False(TttBalanceConfig.Current.TacticalRadarEnabled);
            }
            finally
            {
                TttBalanceConfig.ResetToDefaults(saveToDisk: false, out _);
            }

            // Sanitize clamps NaN, Infinity, negative, and out-of-range v3.5 values safely
            var dirty = new TttBalanceData
            {
                PocketPortalDurationSec = float.NaN,
                PocketPortalMaxTransits = 0,
                TarFlaskSlowMultiplier = -5f,
                TarFlaskDurationSec = 999f,
                TarFlaskRadiusMeters = float.NegativeInfinity,
                TarFlaskIgnitionBonusDamage = 9999f,
                FramingVialTagRangeMeters = -1f,
                FramingVialTagWindowSec = float.PositiveInfinity,
                FramingVialFalseDnaDurationSec = 0.5f,
                HearthRestedRadiusMeters = 500f,
                HearthRestedGatherSec = -3f,
                HearthRestedMistPierceMeters = 100f
            };

            TttBalanceData clean = TttBalanceConfig.Sanitize(dirty);
            Assert.Equal(25.0f, clean.PocketPortalDurationSec, 3);
            Assert.Equal(1, clean.PocketPortalMaxTransits);
            Assert.Equal(0.20f, clean.TarFlaskSlowMultiplier, 3);
            Assert.Equal(30f, clean.TarFlaskDurationSec, 3);
            Assert.Equal(4.0f, clean.TarFlaskRadiusMeters, 3);
            Assert.Equal(150f, clean.TarFlaskIgnitionBonusDamage, 3);
            Assert.Equal(1f, clean.FramingVialTagRangeMeters, 3);
            Assert.Equal(45f, clean.FramingVialTagWindowSec, 3);
            Assert.Equal(5f, clean.FramingVialFalseDnaDurationSec, 3);
            Assert.Equal(20f, clean.HearthRestedRadiusMeters, 3);
            Assert.Equal(1f, clean.HearthRestedGatherSec, 3);
            Assert.Equal(30f, clean.HearthRestedMistPierceMeters, 3);
        }

        [Fact]
        public void ConfigSnapshotPacket_V35Fields_RoundTripBotCombatSpectatorRolesAndServerProfiles()
        {
            var snap = new TttConfigSnapshotPacket
            {
                ActiveGameMode = TttGameMode.JackalHunt,
                ActiveArenaName = "MistlandsSanctum",
                BotCombatInClassic = true,
                SpectatorsSeeAllRoles = false,
                ServerProfileNamesCsv = "PartyNight,Competitive,ChaosFriday"
            };

            byte[] bytes = UnicastRpcBus.SerializeConfigSnapshot(snap);
            TttConfigSnapshotPacket decoded = UnicastRpcBus.DeserializeConfigSnapshot(bytes);

            Assert.Equal(TttGameMode.JackalHunt, decoded.ActiveGameMode);
            Assert.Equal("MistlandsSanctum", decoded.ActiveArenaName);
            Assert.True(decoded.BotCombatInClassic);
            Assert.False(decoded.SpectatorsSeeAllRoles);
            Assert.Equal("PartyNight,Competitive,ChaosFriday", decoded.ServerProfileNamesCsv);
        }

        // ------------------------------------------------------------------
        // 5. PartyHubBridge Pure-BCL AppDomain Bus
        // ------------------------------------------------------------------

        [Fact]
        public void PartyHubBridge_RegistersInvokesDelegatesPublishesRoundSummaryAndUnregistersCleanly()
        {
            object? priorProviders = AppDomain.CurrentDomain.GetData(PartyHubBridge.ProvidersKey);
            object? priorListeners = AppDomain.CurrentDomain.GetData(PartyHubBridge.RoundCompletedKey);

            try
            {
                AppDomain.CurrentDomain.SetData(PartyHubBridge.ProvidersKey, null);
                AppDomain.CurrentDomain.SetData(PartyHubBridge.RoundCompletedKey, null);

                bool legRunning = false;
                string? startedSubMode = null;
                string? stoppedReason = null;

                PartyHubBridge.Register(
                    displayName: "Trouble in Valheim (TTT)",
                    version: TttConstants.PluginVersion,
                    menuKey: "F6",
                    subModes: new[] { "ClassicTtt", "JackalHunt", "Murder", "Infection", "Hunter", "Duel" },
                    getArenas: () => new[] { "FjordKeep", "MeadhallVillage", "AshlandsCitadel" },
                    startLegServer: args =>
                    {
                        startedSubMode = args.TryGetValue("SubMode", out object? m) ? m?.ToString() : null;
                        legRunning = true;
                        return true;
                    },
                    stopLegServer: reason =>
                    {
                        stoppedReason = reason;
                        legRunning = false;
                    },
                    isActive: () => legRunning);

                var providers = AppDomain.CurrentDomain.GetData(PartyHubBridge.ProvidersKey)
                    as ConcurrentDictionary<string, IDictionary<string, object>>;
                Assert.NotNull(providers);
                Assert.True(providers!.TryGetValue("TTT", out IDictionary<string, object>? tttProvider));
                Assert.NotNull(tttProvider);
                Assert.Equal("TTT", tttProvider!["ModId"]);
                Assert.Equal("F6", tttProvider["MenuKey"]);
                Assert.Equal(TttConstants.PluginVersion, tttProvider["Version"]);

                // Invoke registered pure-BCL delegates via AppDomain dictionary
                var getArenas = Assert.IsType<Func<string[]>>(tttProvider["GetArenas"]);
                var startLeg = Assert.IsType<Func<IDictionary<string, object>, bool>>(tttProvider["StartLegServer"]);
                var stopLeg = Assert.IsType<Action<string>>(tttProvider["StopLegServer"]);
                var isActive = Assert.IsType<Func<bool>>(tttProvider["IsActive"]);

                Assert.Contains("FjordKeep", getArenas());
                Assert.False(isActive());
                Assert.True(startLeg(new Dictionary<string, object> { ["SubMode"] = "JackalHunt", ["Rounds"] = 3 }));
                Assert.True(isActive());
                Assert.Equal("JackalHunt", startedSubMode);

                // Publish round completed summary (must isolate throwing subscribers)
                IDictionary<string, object>? received = null;
                var listeners = new List<Action<IDictionary<string, object>>>
                {
                    _ => throw new InvalidOperationException("Simulated faulty subscriber"),
                    summary => received = summary
                };
                AppDomain.CurrentDomain.SetData(PartyHubBridge.RoundCompletedKey, listeners);

                IDictionary<string, object> playerRow = PartyHubBridge.BuildPlayerEntry(
                    76561198095050001UL,
                    "Skald",
                    wonRound: true,
                    placement: 1,
                    rawScore: 1000f,
                    isMvp: true,
                    mvpTitle: "Sherlock of Midgard");
                Assert.Equal("Steam_76561198095050001", playerRow["SteamId"]);

                IDictionary<string, object> payload = PartyHubBridge.BuildRoundCompletedPayload(
                    subMode: "JackalHunt",
                    arena: "FjordKeep",
                    roundIndex: 3,
                    targetRounds: 3,
                    isLegComplete: true,
                    players: new List<IDictionary<string, object>> { playerRow });

                PartyHubBridge.PublishRoundCompleted(payload);
                Assert.NotNull(received);
                Assert.Equal("TTT", received!["ModId"]);
                Assert.Equal("JackalHunt", received["SubMode"]);
                Assert.Equal("FjordKeep", received["Arena"]);
                Assert.Equal(3, received["RoundIndex"]);
                Assert.Equal(true, received["IsLegComplete"]);

                stopLeg("PlaylistRotate");
                Assert.False(isActive());
                Assert.Equal("PlaylistRotate", stoppedReason);

                // Unregister removes TTT while preserving sibling mod entries
                providers["PropHunt"] = new Dictionary<string, object> { ["ModId"] = "PropHunt" };
                PartyHubBridge.Unregister();
                Assert.False(providers.ContainsKey("TTT"));
                Assert.True(providers.ContainsKey("PropHunt"));
            }
            finally
            {
                AppDomain.CurrentDomain.SetData(PartyHubBridge.ProvidersKey, priorProviders);
                AppDomain.CurrentDomain.SetData(PartyHubBridge.RoundCompletedKey, priorListeners);
            }
        }

        [Fact]
        public void PartyHubMutatorParser_SupportsAliasesAndCompoundSeparators_AndVersionIs352()
        {
            Assert.Equal("3.5.2", TttConstants.PluginVersion);

            Assert.True(RoundStateMachine.TryParsePartyHubMutator("ChaosMode", out RoundMutator chaos));
            Assert.Equal(RoundMutator.LowGravityValkyrieLeap | RoundMutator.SpeedHaste, chaos);

            Assert.True(RoundStateMachine.TryParsePartyHubMutator("PartyChaos", out RoundMutator partyChaos));
            Assert.Equal(RoundMutator.LowGravityValkyrieLeap | RoundMutator.SpeedHaste, partyChaos);

            Assert.True(RoundStateMachine.TryParsePartyHubMutator("NightHunt", out RoundMutator nightHunt));
            Assert.Equal(RoundMutator.NiflheimDenseMist, nightHunt);

            Assert.True(RoundStateMachine.TryParsePartyHubMutator("Mist", out RoundMutator mist));
            Assert.Equal(RoundMutator.NiflheimDenseMist, mist);

            Assert.True(RoundStateMachine.TryParsePartyHubMutator("Hardcore", out RoundMutator hardcore));
            Assert.Equal(RoundMutator.DoubleTraitorsParanoia, hardcore);

            Assert.True(RoundStateMachine.TryParsePartyHubMutator("CinderStorm", out RoundMutator cinder));
            Assert.Equal(RoundMutator.AshlandsCinderStorm, cinder);

            Assert.True(RoundStateMachine.TryParsePartyHubMutator("EikthyrRush", out RoundMutator eikthyr));
            Assert.Equal(RoundMutator.ForsakenEikthyrRush, eikthyr);

            Assert.True(RoundStateMachine.TryParsePartyHubMutator("ChaosMode | NightHunt", out RoundMutator pipeCompound));
            Assert.Equal(
                RoundMutator.LowGravityValkyrieLeap | RoundMutator.SpeedHaste | RoundMutator.NiflheimDenseMist,
                pipeCompound);

            Assert.True(RoundStateMachine.TryParsePartyHubMutator("CinderStorm+EikthyrRush", out RoundMutator plusCompound));
            Assert.Equal(
                RoundMutator.AshlandsCinderStorm | RoundMutator.ForsakenEikthyrRush,
                plusCompound);

            Assert.True(RoundStateMachine.TryParsePartyHubMutator("Hardcore, Mist, GoldenCrossbows", out RoundMutator commaCompound));
            Assert.Equal(
                RoundMutator.DoubleTraitorsParanoia | RoundMutator.NiflheimDenseMist | RoundMutator.GoldenCrossbowsOnly,
                commaCompound);

            Assert.True(RoundStateMachine.TryParsePartyHubMutator("Standard", out RoundMutator standard));
            Assert.Equal(RoundMutator.None, standard);

            Assert.False(RoundStateMachine.TryParsePartyHubMutator("", out RoundMutator empty));
            Assert.Equal(RoundMutator.None, empty);

            Assert.False(RoundStateMachine.TryParsePartyHubMutator("ChaosMode|NotARealMutator", out RoundMutator invalid));
            Assert.Equal(RoundMutator.None, invalid);
        }

        // ------------------------------------------------------------------
        // 5b. v3.5.2 PartyHub Lifecycle & Twist SpecialGadget Regression Tests
        // ------------------------------------------------------------------

        [Fact]
        public void StartLegFromPartyHub_WithMinPlayers4And3Participants_TransitionsPrepToActiveWithoutDeadlock()
        {
            TttSessionGate.ResetOnShutdownComplete();
            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 4;
            fsm.Settings.PrepSeconds = 5f;
            fsm.Settings.RoundSeconds = 120f;
            fsm.Settings.PostSeconds = 5f;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Settings.EnableWaitWarmupDuels = false;
            fsm.RoleRngOverrideForTest = () => 0.1;

            try
            {
                // Pre-register 1 human participant; request 2 bots => 3 total (< Settings.MinPlayers == 4).
                fsm.AddOrUpdateSessionForTest(76561198095200001UL, 901L, "PartyHost", karma: 1000);

                bool started = fsm.StartLegFromPartyHub(new Dictionary<string, object>
                {
                    ["SubMode"] = "ClassicTtt",
                    ["Arena"] = "FjordKeep",
                    ["Rounds"] = 2,
                    ["Bots"] = 2
                });

                Assert.True(started);
                Assert.True(fsm.IsPartyHubLegActive);
                Assert.Equal(3, fsm.Sessions.Count);
                Assert.Equal(RoundPhase.Prep, fsm.CurrentPhase);

                // Tick past PrepSeconds -> MUST transition cleanly to Active (no Wait deadlock!).
                fsm.TickForTest(5.5f);
                Assert.Equal(RoundPhase.Active, fsm.CurrentPhase);
                Assert.Equal(1, fsm.CurrentRoundId);
                Assert.Equal(TttGameMode.ClassicTtt, fsm.ActiveGameMode);
            }
            finally
            {
                fsm.StopLegFromPartyHub("TestCleanup");
                TttSessionGate.ResetOnShutdownComplete();
            }
        }

        [Fact]
        public void StartLegFromPartyHub_MultiRoundLeg_PreservesSubModeAndTwistPresetOnRound2()
        {
            TttSessionGate.ResetOnShutdownComplete();
            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 4;
            fsm.Settings.PrepSeconds = 3f;
            fsm.Settings.RoundSeconds = 60f;
            fsm.Settings.HasteEnabled = false;
            fsm.Settings.PostSeconds = 3f;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Settings.DefaultGameMode = TttGameMode.ClassicTtt;
            fsm.Settings.ActiveArenaName = "FjordKeep";
            fsm.RoleRngOverrideForTest = () => 0.1;

            try
            {
                // 3 participants (1H + 2B) in a 2-round JackalHunt + LowGravityValkyrieLeap PartyHub leg.
                fsm.AddOrUpdateSessionForTest(76561198095210001UL, 911L, "HostViking", karma: 1000);

                bool started = fsm.StartLegFromPartyHub(new Dictionary<string, object>
                {
                    ["SubMode"] = "JackalHunt",
                    ["Arena"] = "AshlandsCitadel",
                    ["Rounds"] = 2,
                    ["Bots"] = 2,
                    ["TwistPreset"] = "LowGravityValkyrieLeap"
                });

                Assert.True(started);
                Assert.Equal(RoundPhase.Prep, fsm.CurrentPhase);
                Assert.Equal(TttGameMode.JackalHunt, fsm.ActiveGameMode);
                Assert.Equal(RoundMutator.LowGravityValkyrieLeap, fsm.ActiveMutators);
                Assert.Equal("AshlandsCitadel", fsm.Settings.ActiveArenaName);

                // Round 1: Prep -> Active -> end Round 1 via timeout -> Post
                fsm.TickForTest(3.5f);
                Assert.Equal(RoundPhase.Active, fsm.CurrentPhase);
                Assert.Equal(1, fsm.CurrentRoundId);
                Assert.Equal(TttGameMode.JackalHunt, fsm.ActiveGameMode);
                Assert.Equal(RoundMutator.LowGravityValkyrieLeap, fsm.ActiveMutators);

                fsm.TickForTest(61f);
                Assert.Equal(RoundPhase.Post, fsm.CurrentPhase);

                // Post -> Round 2 Prep -> Round 2 Active MUST preserve BOTH JackalHunt and LowGravityValkyrieLeap!
                fsm.TickForTest(3.5f);
                Assert.Equal(RoundPhase.Prep, fsm.CurrentPhase);
                Assert.Equal(2, fsm.CurrentRoundId);
                Assert.Equal(TttGameMode.JackalHunt, fsm.ActiveGameMode);
                Assert.Equal(RoundMutator.LowGravityValkyrieLeap, fsm.ActiveMutators);

                fsm.TickForTest(3.5f);
                Assert.Equal(RoundPhase.Active, fsm.CurrentPhase);
                Assert.Equal(TttGameMode.JackalHunt, fsm.ActiveGameMode);
                Assert.Equal(RoundMutator.LowGravityValkyrieLeap, fsm.ActiveMutators);
            }
            finally
            {
                fsm.StopLegFromPartyHub("TestCleanup");
                TttSessionGate.ResetOnShutdownComplete();
            }
        }

        [Fact]
        public void StopLegFromPartyHub_DoesNotFireOnWaitResetRequested_AndClearsPartyHubStateAndRestoresSettings()
        {
            TttSessionGate.ResetOnShutdownComplete();
            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 4;
            fsm.Settings.PrepSeconds = 5f;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Settings.DefaultGameMode = TttGameMode.ClassicTtt;
            fsm.Settings.ActiveArenaName = "FjordKeep";

            bool waitResetFired = false;
            fsm.OnWaitResetRequested += () => waitResetFired = true;

            try
            {
                fsm.AddOrUpdateSessionForTest(76561198095220001UL, 921L, "HostViking", karma: 1000);
                Assert.True(fsm.StartLegFromPartyHub(new Dictionary<string, object>
                {
                    ["SubMode"] = "Murder",
                    ["Arena"] = "MistlandsSanctum",
                    ["Rounds"] = 2,
                    ["Bots"] = 2,
                    ["TwistPreset"] = "SpeedHaste"
                }));

                Assert.True(fsm.IsPartyHubLegActive);
                Assert.True(TttSessionGate.IsActiveSession);
                Assert.Equal(TttGameMode.Murder, fsm.Settings.DefaultGameMode);
                Assert.Equal("MistlandsSanctum", fsm.Settings.ActiveArenaName);

                waitResetFired = false;
                fsm.StopLegFromPartyHub("PlaylistStop");

                Assert.False(waitResetFired, "StopLegFromPartyHub MUST NOT fire OnWaitResetRequested (prevents sky-spawn snapback).");
                Assert.False(fsm.IsPartyHubLegActive);
                Assert.False(fsm.Settings.Enabled);
                Assert.False(TttSessionGate.IsActiveSession);
                Assert.Null(fsm.ForcedNextGameMode);
                Assert.Null(fsm.ForcedNextMutators);
                Assert.Equal(TttGameMode.ClassicTtt, fsm.Settings.DefaultGameMode);
                Assert.Equal("FjordKeep", fsm.Settings.ActiveArenaName);
                Assert.Equal(RoundPhase.Wait, fsm.CurrentPhase);
            }
            finally
            {
                TttSessionGate.ResetOnShutdownComplete();
            }
        }

        [Fact]
        public void HandleSpecialGadget_PocketPortalTarFlaskAndFramingVial_ServerFlowWorksEndToEnd()
        {
            TttValheimTwistsRuntime.PocketPortals.Reset();
            TttValheimTwistsRuntime.TarHazards.Reset();
            TttValheimTwistsRuntime.FramingVials.Reset();
            TttValheimTwistsRuntime.HearthSocialHub.Reset();

            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 4;
            fsm.Settings.PrepSeconds = 5f;
            fsm.Settings.RoundSeconds = 300f;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Settings.EnableExtraRoles = false;
            fsm.ForcedNextGameMode = TttGameMode.ClassicTtt;
            fsm.RoleRngOverrideForTest = () => 0.1;
            fsm.Initialize();

            try
            {
                for (int i = 0; i < 6; i++)
                {
                    fsm.AddOrUpdateSessionForTest(76561198095230001UL + (ulong)i, 930L + i, $"TwistViking{i}", karma: 1000);
                }

                fsm.SimulatedWorldTime = 100f;
                fsm.ForceStartPrepForTest();
                fsm.ForceStartActiveForTest();

                PlayerSessionState traitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);
                List<PlayerSessionState> innocents = fsm.Sessions.Values.Where(s => s.Role == TttRole.Innocent).ToList();
                Assert.True(innocents.Count >= 2);
                PlayerSessionState innocentA = innocents[0];
                PlayerSessionState innocentB = innocents[1];

                // 1. PlacePocketPortalAnchor (Anchor A + Anchor B) & TransitPocketPortal
                traitor.HasPocketPortal = true;
                fsm.SetPlayerPositionForTest(traitor.SteamId, 10f, 5600f, 10f);
                Assert.True(fsm.HandleSpecialGadget(traitor.SteamId, SpecialGadgetEvent.PlacePocketPortalAnchor, 0UL, 10f, 5600f, 10f));
                Assert.True(traitor.HasPocketPortal);
                Assert.Equal(1, traitor.PocketPortalAnchorsPlaced);
                Assert.Equal(0, TttValheimTwistsRuntime.PocketPortals.ActivePairCount);

                fsm.SetPlayerPositionForTest(traitor.SteamId, 30f, 5600f, 10f);
                Assert.True(fsm.HandleSpecialGadget(traitor.SteamId, SpecialGadgetEvent.PlacePocketPortalAnchor, 0UL, 30f, 5600f, 10f));
                Assert.False(traitor.HasPocketPortal);
                Assert.Equal(1, TttValheimTwistsRuntime.PocketPortals.ActivePairCount);

                int pairId = TttValheimTwistsRuntime.PocketPortals.ActivePairs[0].PairId;
                fsm.SetPlayerPositionForTest(innocentA.SteamId, 10f, 5600f, 10f);
                Assert.True(fsm.HandleSpecialGadget(innocentA.SteamId, SpecialGadgetEvent.TransitPocketPortal, (ulong)pairId, 10f, 5600f, 10f));
                Assert.Equal(30f, innocentA.LastX, 2);
                Assert.Equal(10f, innocentA.LastZ, 2);

                // 2. ThrowTarFlask + fire ignition combo
                traitor.HasTarFlask = true;
                fsm.SetPlayerPositionForTest(traitor.SteamId, 20f, 5600f, 20f);
                Assert.True(fsm.HandleSpecialGadget(traitor.SteamId, SpecialGadgetEvent.ThrowTarFlask, 0UL, 24f, 5600f, 20f));
                Assert.False(traitor.HasTarFlask);
                Assert.Equal(1, TttValheimTwistsRuntime.TarHazards.ActivePuddleCount);
                Assert.True(TttValheimTwistsRuntime.TarHazards.IsPlayerTarred(new Vector3(24f, 5600f, 20f), fsm.SimulatedWorldTime));

                // 3. ApplyFramingVial: sample living innocentA, then plant framed DNA on innocentB's unconfirmed corpse
                traitor.HasFramingVial = true;
                fsm.SetPlayerPositionForTest(traitor.SteamId, 50f, 5600f, 50f);
                fsm.SetPlayerPositionForTest(innocentA.SteamId, 52f, 5600f, 50f);
                fsm.SetPlayerPositionForTest(innocentB.SteamId, 90f, 5600f, 90f);

                Assert.True(fsm.HandleSpecialGadget(traitor.SteamId, SpecialGadgetEvent.ApplyFramingVial, innocentA.SteamId, 50f, 5600f, 50f));
                Assert.True(traitor.HasFramingVial);
                Assert.True(TttValheimTwistsRuntime.FramingVials.TryGetRecordedSample(traitor.SteamId, out ulong sampledId));
                Assert.Equal(innocentA.SteamId, sampledId);

                // Kill innocentB via environment (so killerSteamId == 0 and no automatic kill consumption), then plant framed DNA on corpse
                fsm.HandlePlayerDeath(innocentB.SteamId, 0UL, "Environment", 0f, 60f, 5600f, 60f);
                CorpseMetadata corpseB = fsm.Corpses.Values.Single(c => c.VictimSteamId == innocentB.SteamId);
                Assert.False(corpseB.IsPubliclyConfirmed);

                fsm.SetPlayerPositionForTest(traitor.SteamId, 61f, 5600f, 60f);
                Assert.True(fsm.HandleSpecialGadget(traitor.SteamId, SpecialGadgetEvent.ApplyFramingVial, 0UL, 61f, 5600f, 60f));
                Assert.False(traitor.HasFramingVial);

                ulong resolvedDna = fsm.ResolveEffectiveCorpseDnaForBot(corpseB.CorpseUid, fsm.SimulatedWorldTime + 5f);
                Assert.Equal(innocentA.SteamId, resolvedDna);
            }
            finally
            {
                TttValheimTwistsRuntime.PocketPortals.Reset();
                TttValheimTwistsRuntime.TarHazards.Reset();
                TttValheimTwistsRuntime.FramingVials.Reset();
                TttValheimTwistsRuntime.HearthSocialHub.Reset();
            }
        }

        // ------------------------------------------------------------------
        // 6. P1 Fix: FgdEntityRuntime.IsClassicTttFamily
        // ------------------------------------------------------------------

        [Fact]
        public void FgdEntityRuntime_IsClassicTttFamily_IncludesClassicAndJackalHuntOnly()
        {
            Assert.True(FgdEntityRuntime.IsClassicTttFamily(TttGameMode.ClassicTtt));
            Assert.True(FgdEntityRuntime.IsClassicTttFamily(TttGameMode.JackalHunt));

            Assert.False(FgdEntityRuntime.IsClassicTttFamily(TttGameMode.Murder));
            Assert.False(FgdEntityRuntime.IsClassicTttFamily(TttGameMode.Infection));
            Assert.False(FgdEntityRuntime.IsClassicTttFamily(TttGameMode.Hunter));
            Assert.False(FgdEntityRuntime.IsClassicTttFamily(TttGameMode.Duel));
        }

        // ------------------------------------------------------------------
        // 7. Mono.Cecil 0.11.6 Static Valheim 1.0 Audits (Zero Reflection)
        // ------------------------------------------------------------------

        [Fact]
        public void CecilAudit_V35Patches_MinimapExploreAndSkyNavMesh_ResolveInAssemblyValheim()
        {
            var (modPath, managedDir) = LocateArtifacts();
            string valheimDll = Path.Combine(managedDir, "assembly_valheim.dll");
            Assert.True(File.Exists(valheimDll), $"assembly_valheim.dll not found at '{valheimDll}'.");

            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });
            using var valheimAssembly = AssemblyDefinition.ReadAssembly(valheimDll, new ReaderParameters { ReadSymbols = false });

            // 1. Minimap.UpdateExplore(float, Player) exists in assembly_valheim.dll & is patched by MinimapExploreGuardPatches
            TypeDefinition? minimapType = valheimAssembly.MainModule.GetType("Minimap");
            Assert.NotNull(minimapType);
            MethodDefinition? updateExplore = minimapType!.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "UpdateExplore", StringComparison.Ordinal) &&
                m.Parameters.Count == 2 &&
                string.Equals(m.Parameters[0].ParameterType.FullName, "System.Single", StringComparison.Ordinal) &&
                string.Equals(m.Parameters[1].ParameterType.Name, "Player", StringComparison.Ordinal));
            Assert.NotNull(updateExplore);

            TypeDefinition? guardPatch = CollectAllTypes(modAssembly.MainModule)
                .FirstOrDefault(t => string.Equals(t.Name, "MinimapExploreGuardPatches", StringComparison.Ordinal));
            Assert.NotNull(guardPatch);
            Assert.Contains("UpdateExplore", CollectHarmonyPatchStringArgs(guardPatch!));

            // 2. Pathfinding.GetTilePos(Vector3Int) & Pathfinding.IsUnderTerrain(Vector3) exist & are patched
            TypeDefinition? pathfindingType = valheimAssembly.MainModule.GetType("Pathfinding");
            Assert.NotNull(pathfindingType);
            Assert.NotNull(pathfindingType!.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "GetTilePos", StringComparison.Ordinal) &&
                m.Parameters.Count == 1 &&
                string.Equals(m.Parameters[0].ParameterType.Name, "Vector3Int", StringComparison.Ordinal)));
            Assert.NotNull(pathfindingType.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "IsUnderTerrain", StringComparison.Ordinal) &&
                m.Parameters.Count == 1 &&
                string.Equals(m.Parameters[0].ParameterType.Name, "Vector3", StringComparison.Ordinal)));

            TypeDefinition? skyPatch = CollectAllTypes(modAssembly.MainModule)
                .FirstOrDefault(t => string.Equals(t.Name, "SkyArenaPathfindingPatches", StringComparison.Ordinal));
            Assert.NotNull(skyPatch);
            HashSet<string> skyTargets = CollectHarmonyPatchStringArgs(skyPatch!);
            Assert.Contains("GetTilePos", skyTargets);
            Assert.Contains("IsUnderTerrain", skyTargets);
        }

        [Fact]
        public void CecilAudit_AllHoverablesImplementThreeMethods_AndTwistsRuntimeZeroZdoWrites()
        {
            var (modPath, _) = LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            // 1. BifrostPocketPortalVisual and EVERY Hoverable in ValheimTTT.dll implement all 3 Valheim 1.0 methods
            bool foundPortalHoverable = false;
            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                if (type.IsInterface)
                {
                    continue;
                }

                if (type.Interfaces.Any(i => string.Equals(i.InterfaceType.Name, "Hoverable", StringComparison.Ordinal)))
                {
                    if (string.Equals(type.Name, "BifrostPocketPortalVisual", StringComparison.Ordinal))
                    {
                        foundPortalHoverable = true;
                    }

                    AssertImplementsThreeHoverableMethods(type);
                }
            }

            Assert.True(foundPortalHoverable, "Expected BifrostPocketPortalVisual to implement Valheim 1.0 Hoverable.");

            // 2. TttValheimTwistsRuntime performs ZERO ZDO.Set calls and resets m_forceDisableInit inside Finally handlers
            TypeDefinition? twistsRuntime = CollectAllTypes(modAssembly.MainModule)
                .FirstOrDefault(t => string.Equals(t.Name, "TttValheimTwistsRuntime", StringComparison.Ordinal));
            Assert.NotNull(twistsRuntime);

            foreach (MethodDefinition method in twistsRuntime!.Methods)
            {
                if (!method.HasBody)
                {
                    continue;
                }

                bool setsForceDisableTrue = false;
                foreach (Instruction instr in method.Body.Instructions)
                {
                    if (instr.Operand is MethodReference mr &&
                        string.Equals(mr.DeclaringType?.Name, "ZDO", StringComparison.Ordinal) &&
                        string.Equals(mr.Name, "Set", StringComparison.Ordinal))
                    {
                        Assert.Fail($"Forbidden ZDO.Set call in {twistsRuntime.FullName}.{method.Name}: {mr.FullName}");
                    }

                    if ((instr.OpCode == OpCodes.Stsfld) &&
                        instr.Operand is FieldReference fr &&
                        string.Equals(fr.DeclaringType?.Name, "ZNetView", StringComparison.Ordinal) &&
                        string.Equals(fr.Name, "m_forceDisableInit", StringComparison.Ordinal) &&
                        instr.Previous != null &&
                        instr.Previous.OpCode == OpCodes.Ldc_I4_1)
                    {
                        setsForceDisableTrue = true;
                    }
                }

                if (setsForceDisableTrue)
                {
                    Assert.Contains(
                        method.Body.ExceptionHandlers,
                        eh => eh.HandlerType == ExceptionHandlerType.Finally);
                }
            }

            // 3. FgdEntityRuntime references IsClassicTttFamily and TttQuickCalloutWheel references TttCalloutCatalog
            TypeDefinition? fgdType = CollectAllTypes(modAssembly.MainModule)
                .FirstOrDefault(t => string.Equals(t.Name, "FgdEntityRuntime", StringComparison.Ordinal));
            Assert.NotNull(fgdType);
            int classicFamilyCallSites = CountMethodCalls(fgdType!, "FgdEntityRuntime", "IsClassicTttFamily");
            Assert.True(
                classicFamilyCallSites >= 6,
                $"Expected FgdEntityRuntime to call IsClassicTttFamily across all Classic/JackalHunt checks, found {classicFamilyCallSites}.");

            TypeDefinition? wheelType = CollectAllTypes(modAssembly.MainModule)
                .FirstOrDefault(t => string.Equals(t.Name, "TttQuickCalloutWheel", StringComparison.Ordinal));
            Assert.NotNull(wheelType);
            Assert.True(
                CountTypeReferences(wheelType!, "TttCalloutCatalog") > 0,
                "Expected TttQuickCalloutWheel to delegate callout labels/messages to TttCalloutCatalog.");
        }

        // ------------------------------------------------------------------
        // Static Mono.Cecil Helpers (Zero System.Reflection of Game Assemblies)
        // ------------------------------------------------------------------

        private static void AssertImplementsThreeHoverableMethods(TypeDefinition type)
        {
            MethodDefinition? getHoverText = FindZeroArgMethod(type, "GetHoverText");
            MethodDefinition? getHoverName = FindZeroArgMethod(type, "GetHoverName");
            MethodDefinition? getHoverOffset = FindZeroArgMethod(type, "GetHoverOffset");

            Assert.True(getHoverText != null, $"{type.FullName} is missing Hoverable.GetHoverText().");
            Assert.Equal("System.String", getHoverText!.ReturnType.FullName);

            Assert.True(getHoverName != null, $"{type.FullName} is missing Hoverable.GetHoverName().");
            Assert.Equal("System.String", getHoverName!.ReturnType.FullName);

            Assert.True(getHoverOffset != null, $"{type.FullName} is missing Valheim 1.0 Hoverable.GetHoverOffset() -> Single.");
            Assert.Equal("System.Single", getHoverOffset!.ReturnType.FullName);
        }

        private static MethodDefinition? FindZeroArgMethod(TypeDefinition type, string shortName)
        {
            return type.Methods.FirstOrDefault(m =>
                m.Parameters.Count == 0 &&
                (string.Equals(m.Name, shortName, StringComparison.Ordinal) ||
                 m.Name.EndsWith("." + shortName, StringComparison.Ordinal)));
        }

        private static HashSet<string> CollectHarmonyPatchStringArgs(TypeDefinition type)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            CollectHarmonyPatchAttrs(type.CustomAttributes, result);
            foreach (MethodDefinition method in type.Methods)
            {
                CollectHarmonyPatchAttrs(method.CustomAttributes, result);
            }

            return result;
        }

        private static void CollectHarmonyPatchAttrs(
            Mono.Collections.Generic.Collection<CustomAttribute> attrs,
            HashSet<string> destination)
        {
            foreach (CustomAttribute attr in attrs)
            {
                if (!string.Equals(attr.AttributeType.FullName, "HarmonyLib.HarmonyPatch", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (CustomAttributeArgument arg in attr.ConstructorArguments)
                {
                    if (arg.Value is string s && !string.IsNullOrEmpty(s))
                    {
                        destination.Add(s);
                    }
                }
            }
        }

        private static int CountMethodCalls(TypeDefinition type, string targetTypeName, string targetMethodName)
        {
            int count = 0;
            foreach (MethodDefinition method in type.Methods)
            {
                if (!method.HasBody)
                {
                    continue;
                }

                foreach (Instruction instr in method.Body.Instructions)
                {
                    if (instr.Operand is MethodReference mr &&
                        string.Equals(mr.DeclaringType?.Name, targetTypeName, StringComparison.Ordinal) &&
                        string.Equals(mr.Name, targetMethodName, StringComparison.Ordinal))
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        private static int CountTypeReferences(TypeDefinition type, string targetTypeName)
        {
            int count = 0;
            foreach (MethodDefinition method in type.Methods)
            {
                if (!method.HasBody)
                {
                    continue;
                }

                foreach (Instruction instr in method.Body.Instructions)
                {
                    if (instr.Operand is MethodReference mr &&
                        string.Equals(mr.DeclaringType?.Name, targetTypeName, StringComparison.Ordinal))
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        private static IEnumerable<TypeDefinition> CollectAllTypes(ModuleDefinition module)
        {
            foreach (TypeDefinition t in module.Types)
            {
                foreach (TypeDefinition nested in WalkType(t))
                {
                    yield return nested;
                }
            }
        }

        private static IEnumerable<TypeDefinition> WalkType(TypeDefinition type)
        {
            yield return type;
            foreach (TypeDefinition nested in type.NestedTypes)
            {
                foreach (TypeDefinition child in WalkType(nested))
                {
                    yield return child;
                }
            }
        }

        private static (string ModPath, string ManagedDir) LocateArtifacts()
        {
            string repoRoot = FindRepoRoot();

            string? managedDir = Environment.GetEnvironmentVariable("MANAGED_DIR");
            if (string.IsNullOrWhiteSpace(managedDir) || !File.Exists(Path.Combine(managedDir, "assembly_valheim.dll")))
            {
                string parentManaged = Path.GetFullPath(Path.Combine(repoRoot, "..", ".valheim-server", "valheim_server_Data", "Managed"));
                string localManaged = Path.GetFullPath(Path.Combine(repoRoot, ".valheim-server", "valheim_server_Data", "Managed"));

                if (File.Exists(Path.Combine(parentManaged, "assembly_valheim.dll")))
                {
                    managedDir = parentManaged;
                }
                else if (File.Exists(Path.Combine(localManaged, "assembly_valheim.dll")))
                {
                    managedDir = localManaged;
                }
            }

            Assert.True(
                !string.IsNullOrWhiteSpace(managedDir) && File.Exists(Path.Combine(managedDir, "assembly_valheim.dll")),
                $"Valheim 1.0 ManagedDir not found. Set MANAGED_DIR or populate .valheim-server/valheim_server_Data/Managed. RepoRoot={repoRoot}");

            string releaseDll = Path.Combine(repoRoot, "src", "ValheimTTT", "bin", "Release", "net48", "ValheimTTT.dll");
            string debugDll = Path.Combine(repoRoot, "src", "ValheimTTT", "bin", "Debug", "net48", "ValheimTTT.dll");

            bool runningDebug = AppContext.BaseDirectory.Contains(
                $"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}",
                StringComparison.OrdinalIgnoreCase);

            string? modPath = runningDebug
                ? (File.Exists(debugDll) ? debugDll : File.Exists(releaseDll) ? releaseDll : null)
                : (File.Exists(releaseDll) ? releaseDll : File.Exists(debugDll) ? debugDll : null);

            Assert.True(
                modPath != null && File.Exists(modPath),
                $"Built ValheimTTT.dll not found at '{releaseDll}' or '{debugDll}'. Run dotnet build first.");

            return (modPath!, managedDir!);
        }

        private static string FindRepoRoot()
        {
            string[] starts = { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            foreach (string start in starts)
            {
                var dir = new DirectoryInfo(start);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "ValheimTTT.sln")))
                    {
                        return dir.FullName;
                    }

                    dir = dir.Parent;
                }
            }

            throw new DirectoryNotFoundException("Could not locate ValheimTTT.sln walking up from test directory.");
        }
    }
}
