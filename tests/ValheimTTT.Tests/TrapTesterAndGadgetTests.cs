using System;
using System.Collections.Generic;
using System.Linq;
using ValheimTTT.Core;
using ValheimTTT.Server;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class TrapTesterAndGadgetTests
    {
        private static RoundStateMachine CreateActiveRound(out PlayerSessionState traitor, out PlayerSessionState detective, out List<PlayerSessionState> innocents)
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

            traitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);
            detective = fsm.Sessions.Values.First(s => s.Role == TttRole.Detective);
            innocents = fsm.Sessions.Values.Where(s => s.Role == TttRole.Innocent).ToList();

            // Place everyone away from origin initially
            foreach (PlayerSessionState s in fsm.Sessions.Values)
            {
                s.LastX = 50f;
                s.LastY = fsm.Settings.ArenaElevationY;
                s.LastZ = 50f;
            }

            return fsm;
        }

        [Fact]
        public void SabotageTester_ArmsWithoutCooldownLock_AndInvertsNextScanForInnocentAndTraitor()
        {
            RoundStateMachine fsm = CreateActiveRound(out PlayerSessionState traitor, out _, out List<PlayerSessionState> innocents);
            PlayerSessionState innocent = innocents[0];
            float elev = fsm.Settings.ArenaElevationY;

            var sabotageButton = new TraitorButtonDef
            {
                ButtonId = 4,
                Label = "Sabotage Tester",
                Action = TraitorButtonAction.SabotageTester,
                PosX = 5f,
                PosY = elev,
                PosZ = 0f,
                CooldownSeconds = 10f,
                ActivationRange = 4.5f,
                TargetTag = "crypt_tester"
            };

            fsm.TrapController.LoadArenaEntities(
                new[] { sabotageButton },
                new[] { ("crypt_tester", 0f, elev, 0f, 2.5f, 15f) });

            var results = new List<(string Id, ulong Subject, TttRole Role, bool ReportedTraitor)>();
            fsm.TrapController.OnTesterResult += (id, sid, role, reported) => results.Add((id, sid, role, reported));

            // 1. Traitor triggers SabotageTester at t=100 -> armed WITHOUT locking tester on cooldown
            traitor.LastX = 5f;
            traitor.LastY = elev;
            traitor.LastZ = 0f;
            Assert.True(fsm.TrapController.TryActivateButton(traitor.SteamId, 4, now: 100f, ownerFsm: fsm));
            Assert.True(fsm.TrapController.IsTesterSabotaged("crypt_tester"));

            // 2. Innocent steps into chamber immediately at t=100 (same tick!) -> activates cleanly and inverts Innocent -> true
            innocent.LastX = 0f;
            innocent.LastY = elev;
            innocent.LastZ = 0f;
            Assert.True(fsm.TrapController.TryActivateTester(innocent.SteamId, "crypt_tester", now: 100f, ownerFsm: fsm));
            Assert.Single(results);
            Assert.True(results[0].ReportedTraitor);
            Assert.False(fsm.TrapController.IsTesterSabotaged("crypt_tester"));

            // 3. Re-arm sabotage at t=120 and scan Traitor -> inverts Traitor -> false
            Assert.True(fsm.TrapController.TryActivateButton(traitor.SteamId, 4, now: 120f, ownerFsm: fsm));
            Assert.True(fsm.TrapController.IsTesterSabotaged("crypt_tester"));
            innocent.LastX = 40f; // move innocent out of chamber
            traitor.LastX = 0f;
            traitor.LastZ = 0f;
            Assert.True(fsm.TrapController.TryActivateTester(traitor.SteamId, "crypt_tester", now: 120f, ownerFsm: fsm));
            Assert.Equal(2, results.Count);
            Assert.False(results[1].ReportedTraitor);
            Assert.False(fsm.TrapController.IsTesterSabotaged("crypt_tester"));
        }

        [Fact]
        public void TryActivateTester_Hardening_RangeEmptyCrowdedCustomRadiusAndCooldown()
        {
            RoundStateMachine fsm = CreateActiveRound(out _, out PlayerSessionState detective, out List<PlayerSessionState> innocents);
            float elev = fsm.Settings.ArenaElevationY;

            fsm.TrapController.LoadArenaEntities(
                Array.Empty<TraitorButtonDef>(),
                new[] { ("chamber_a", 0f, elev, 0f, 1.5f, 12f) });

            int triggerCount = 0;
            fsm.TrapController.OnTesterResult += (_, _, _, _) => triggerCount++;

            // 1. Empty chamber (0 occupants) -> rejected even when activator is within 5.5m
            detective.LastX = 3.0f;
            detective.LastY = elev;
            detective.LastZ = 0f;
            Assert.False(fsm.TrapController.TryActivateTester(detective.SteamId, "chamber_a", now: 10f, ownerFsm: fsm));

            // 2. Subject outside custom scanRadius (2.0m > 1.5m) -> treated as empty -> rejected
            innocents[0].LastX = 2.0f;
            innocents[0].LastY = elev;
            innocents[0].LastZ = 0f;
            Assert.False(fsm.TrapController.TryActivateTester(detective.SteamId, "chamber_a", now: 10f, ownerFsm: fsm));

            // 3. Activator > 5.5m away even with 1 occupant inside chamber -> rejected
            innocents[0].LastX = 0.5f;
            detective.LastX = 6.0f;
            Assert.False(fsm.TrapController.TryActivateTester(detective.SteamId, "chamber_a", now: 10f, ownerFsm: fsm));

            // 4. Crowded chamber (>= 2 occupants) -> rejected
            detective.LastX = 3.0f;
            innocents[1].LastX = -0.5f;
            innocents[1].LastY = elev;
            innocents[1].LastZ = 0f;
            Assert.False(fsm.TrapController.TryActivateTester(detective.SteamId, "chamber_a", now: 10f, ownerFsm: fsm));

            // 5. Exactly 1 occupant inside 1.5m & activator <= 5.5m -> succeeds and respects 12s cooldown
            innocents[1].LastX = 30f;
            Assert.True(fsm.TrapController.TryActivateTester(detective.SteamId, "chamber_a", now: 10f, ownerFsm: fsm));
            Assert.Equal(1, triggerCount);

            // Still on cooldown at t=21.9s
            Assert.False(fsm.TrapController.TryActivateTester(detective.SteamId, "chamber_a", now: 21.9f, ownerFsm: fsm));
            // Ready again at t=22.0s
            Assert.True(fsm.TrapController.TryActivateTester(detective.SteamId, "chamber_a", now: 22.0f, ownerFsm: fsm));
            Assert.Equal(2, triggerCount);
        }

        [Fact]
        public void CorpseMine_PlantingCovertTraitorSafetyAndInnocentDetonation()
        {
            RoundStateMachine fsm = CreateActiveRound(out PlayerSessionState traitor, out _, out List<PlayerSessionState> innocents);
            float elev = fsm.Settings.ArenaElevationY;
            PlayerSessionState victim = innocents[0];
            PlayerSessionState inspector = innocents[1];

            fsm.HandlePlayerDeath(victim.SteamId, traitor.SteamId, "Dagger", 2f, 0f, elev, 0f);
            int corpseUid = fsm.Corpses.Keys.Single();

            // Traitor plants Corpse Mine in server RAM
            traitor.HasCorpseMine = true;
            traitor.LastX = 1.5f;
            traitor.LastY = elev;
            traitor.LastZ = 0f;
            fsm.HandleServerCorpseTactical(traitor.SteamId, CorpseTacticalAction.PlantMine, corpseUid, 0f, elev, 0f);

            Assert.False(traitor.HasCorpseMine);
            Assert.True(fsm.TrappedCorpses.ContainsKey(corpseUid));
            Assert.Equal(traitor.SteamId, fsm.TrappedCorpses[corpseUid]);

            // Living Traitor covert search does NOT detonate the mine!
            fsm.HandleServerSearchCorpse(traitor.SteamId, corpseUid, covert: true);
            Assert.True(traitor.IsAlive);
            Assert.True(fsm.TrappedCorpses.ContainsKey(corpseUid));
            Assert.True(fsm.Corpses.ContainsKey(corpseUid));

            // Move traitor out of blast radius; Innocent inspects corpse -> triggers detonation!
            traitor.LastX = 25f;
            inspector.LastX = 1.0f;
            inspector.LastY = elev;
            inspector.LastZ = 0f;

            int removedCorpseUid = 0;
            fsm.OnServerCorpseRemoved += uid => removedCorpseUid = uid;

            fsm.HandleServerSearchCorpse(inspector.SteamId, corpseUid, covert: false);

            Assert.False(fsm.TrappedCorpses.ContainsKey(corpseUid));
            Assert.False(fsm.Corpses.ContainsKey(corpseUid));
            Assert.Equal(corpseUid, removedCorpseUid);
            Assert.False(inspector.IsAlive);
        }

        [Fact]
        public void CorpseBag_HideDumpAutoSpillOnTraitorDeath_AndDragMoveRangeValidation()
        {
            RoundStateMachine fsm = CreateActiveRound(out PlayerSessionState traitor, out _, out List<PlayerSessionState> innocents);
            float elev = fsm.Settings.ArenaElevationY;
            PlayerSessionState victim1 = innocents[0];
            PlayerSessionState victim2 = innocents[1];

            fsm.HandlePlayerDeath(victim1.SteamId, traitor.SteamId, "Bow", 8f, 0f, elev, 0f);
            int uid1 = fsm.Corpses.Keys.Single();

            // 1. DragMove range validation (<= 3.8m passes, > 3.8m rejected)
            traitor.LastX = 1.0f;
            traitor.LastY = elev;
            traitor.LastZ = 0f;

            fsm.HandleServerCorpseTactical(traitor.SteamId, CorpseTacticalAction.DragMove, uid1, 2.5f, elev, 1.0f);
            Assert.Equal(2.5f, fsm.Corpses[uid1].PosX, precision: 3);
            Assert.Equal(1.0f, fsm.Corpses[uid1].PosZ, precision: 3);

            // Attempt drag destination > 3.8m from player (6.0m away) -> rejected
            fsm.HandleServerCorpseTactical(traitor.SteamId, CorpseTacticalAction.DragMove, uid1, 7.0f, elev, 0f);
            Assert.Equal(2.5f, fsm.Corpses[uid1].PosX, precision: 3);

            // 2. BagHide & BagDump
            traitor.HasCorpseBag = true;
            traitor.LastX = 2.0f;
            traitor.LastZ = 1.0f;

            int removedUid = 0;
            fsm.OnServerCorpseRemoved += uid => removedUid = uid;
            fsm.HandleServerCorpseTactical(traitor.SteamId, CorpseTacticalAction.BagHide, uid1, 0f, elev, 0f);
            Assert.Equal(uid1, removedUid);
            Assert.Equal(uid1, traitor.BaggedCorpseUid);
            Assert.False(fsm.Corpses.ContainsKey(uid1));

            traitor.LastX = 12f;
            traitor.LastZ = 12f;
            CorpseMetadata? dumpedMeta = null;
            fsm.OnServerCorpseSpawnRequested += (m, _) => dumpedMeta = m;
            // Client passes spoofed x = 13f, z = 99f; server must dump strictly at traitor's authoritative LastX/LastY/LastZ.
            fsm.HandleServerCorpseTactical(traitor.SteamId, CorpseTacticalAction.BagDump, uid1, 13f, elev, 99f);

            Assert.NotNull(dumpedMeta);
            Assert.Equal(uid1, dumpedMeta!.CorpseUid);
            Assert.Equal(12f, dumpedMeta.PosX, precision: 3);
            Assert.Equal(elev, dumpedMeta.PosY, precision: 3);
            Assert.Equal(12f, dumpedMeta.PosZ, precision: 3);
            Assert.Equal(0, traitor.BaggedCorpseUid);
            Assert.False(traitor.HasCorpseBag);
            Assert.True(fsm.Corpses.ContainsKey(uid1));

            // 3. Auto-spill on Traitor death
            fsm.HandlePlayerDeath(victim2.SteamId, traitor.SteamId, "Dagger", 2f, 20f, elev, 20f);
            int uid2 = fsm.Corpses.Keys.Single(k => k != uid1);
            traitor.HasCorpseBag = true;
            traitor.LastX = 20f;
            traitor.LastZ = 20f;
            fsm.HandleServerCorpseTactical(traitor.SteamId, CorpseTacticalAction.BagHide, uid2, 20f, elev, 20f);
            Assert.False(fsm.Corpses.ContainsKey(uid2));

            var spilled = new List<CorpseMetadata>();
            fsm.OnServerCorpseSpawnRequested += (m, _) => spilled.Add(m);
            fsm.HandlePlayerDeath(traitor.SteamId, innocents[2].SteamId, "Crossbow", 5f, 30f, elev, 30f);

            Assert.True(fsm.Corpses.ContainsKey(uid2));
            Assert.Contains(spilled, m => m.CorpseUid == uid2);
            Assert.Equal(30.8f, fsm.Corpses[uid2].PosX, precision: 2);
        }

        [Fact]
        public void FlareGunBurn_DestroysCorpseAndRemovesActiveDnaSamples()
        {
            RoundStateMachine fsm = CreateActiveRound(out PlayerSessionState traitor, out PlayerSessionState detective, out List<PlayerSessionState> innocents);
            float elev = fsm.Settings.ArenaElevationY;
            PlayerSessionState victim = innocents[0];

            fsm.HandlePlayerDeath(victim.SteamId, traitor.SteamId, "Bow", 10f, 0f, elev, 0f);
            int corpseUid = fsm.Corpses.Keys.Single();

            // Detective samples DNA from the corpse
            detective.HasDnaScanner = true;
            detective.LastX = 1f;
            detective.LastY = elev;
            detective.LastZ = 0f;
            fsm.HandleServerSampleDna(detective.SteamId, corpseUid);
            Assert.Single(fsm.DnaTracker.ActiveSamples);

            // Traitor burns the corpse with FlareGun within 15m
            traitor.HasFlareGun = true;
            traitor.LastX = 10f;
            traitor.LastY = elev;
            traitor.LastZ = 0f;
            int removedUid = 0;
            fsm.OnServerCorpseRemoved += uid => removedUid = uid;

            fsm.HandleServerCorpseTactical(traitor.SteamId, CorpseTacticalAction.FlareBurn, corpseUid, 0f, elev, 0f);

            Assert.False(traitor.HasFlareGun);
            Assert.Equal(corpseUid, removedUid);
            Assert.False(fsm.Corpses.ContainsKey(corpseUid));
            Assert.Empty(fsm.DnaTracker.ActiveSamples);
            Assert.False(fsm.DnaTracker.HasActiveDna(corpseUid, fsm.SimulatedWorldTime, out _));
        }

        [Fact]
        public void DecoyTotem_RedirectsDnaTrackerAndRadarPingsForNonTraitorsToDecoyPosition()
        {
            RoundStateMachine fsm = CreateActiveRound(out PlayerSessionState traitor, out PlayerSessionState detective, out List<PlayerSessionState> innocents);
            float elev = fsm.Settings.ArenaElevationY;
            PlayerSessionState victim = innocents[0];

            // Real traitor position is (10, elev, 10); Decoy is deployed at (-25, elev, 40)
            traitor.LastX = 10f;
            traitor.LastY = elev;
            traitor.LastZ = 10f;
            fsm.RegisterDecoy(traitor.SteamId, decoyUid: 77, x: -25f, y: elev, z: 40f);

            // 1. DnaTracker redirects Detective ping to Decoy coordinates
            fsm.HandlePlayerDeath(victim.SteamId, traitor.SteamId, "Dagger", 2f, 0f, elev, 0f);
            int corpseUid = fsm.Corpses.Keys.Single();

            Assert.True(fsm.DnaTracker.TryStartSample(detective.SteamId, corpseUid, fsm.SimulatedWorldTime, out _));
            (float px, float py, float pz) pingCoords = (0f, 0f, 0f);
            bool pingReceived = false;

            fsm.DnaTracker.Tick(
                fsm.SimulatedWorldTime,
                sid => fsm.TryGetSession(sid, out var s) && s.IsAlive ? (true, s.LastX, s.LastY, s.LastZ) : (false, 0f, 0f, 0f),
                decoyLookup: null,
                pingSink: (_, x, y, z, _, expired) =>
                {
                    if (!expired)
                    {
                        pingReceived = true;
                        pingCoords = (x, y, z);
                    }
                },
                ownerFsm: fsm);

            Assert.True(pingReceived);
            Assert.Equal(-25f, pingCoords.px, precision: 3);
            Assert.Equal(elev, pingCoords.py, precision: 3);
            Assert.Equal(40f, pingCoords.pz, precision: 3);

            // 2. Radar blips for Detective (non-Traitor) show Decoy coordinates, NOT real Traitor coordinates
            List<RadarBlipInfo> detBlips = fsm.BuildRadarBlipsForViewer(detective.SteamId);
            Assert.Contains(detBlips, b => Math.Abs(b.X - (-25f)) < 0.01f && Math.Abs(b.Z - 40f) < 0.01f);
            Assert.DoesNotContain(detBlips, b => Math.Abs(b.X - 10f) < 0.01f && Math.Abs(b.Z - 10f) < 0.01f);

            // 3. Fellow Traitor radar sees real Traitor coordinates
            PlayerSessionState fellowTraitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor && s.SteamId != traitor.SteamId);
            List<RadarBlipInfo> traitorBlips = fsm.BuildRadarBlipsForViewer(fellowTraitor.SteamId);
            Assert.Contains(traitorBlips, b => Math.Abs(b.X - 10f) < 0.01f && Math.Abs(b.Z - 10f) < 0.01f);
        }

        [Fact]
        public void VoidKillPlane_AttributesFallToRecentShover_AndSpawnsCorpseAtLastSafeLedge()
        {
            RoundStateMachine fsm = CreateActiveRound(out PlayerSessionState traitor, out _, out List<PlayerSessionState> innocents);
            float elev = fsm.Settings.ArenaElevationY;
            PlayerSessionState victim = innocents[0];

            // Establish victim's safe arena ledge position at (12, elev, -8)
            fsm.SimulatedWorldTime = 50f;
            fsm.UpdatePlayerPositionAndCheckVoid(victim, 12f, elev, -8f, now: 50f);

            // Traitor shoves victim at t=50
            victim.LastDamagedBySteamId = traitor.SteamId;
            victim.LastDamagedWorldTime = 50f;
            victim.LastDamagedWeapon = "Viking Crowbar";

            // Victim falls below void kill-plane at t=54 (<= 6s shove window)
            fsm.SimulatedWorldTime = 54f;
            fsm.UpdatePlayerPositionAndCheckVoid(victim, 14f, elev - TttConstants.VoidKillPlaneOffset - 5f, -9f, now: 54f);

            Assert.False(victim.IsAlive);
            CorpseMetadata corpse = fsm.Corpses.Values.Single();
            Assert.Equal(victim.SteamId, corpse.VictimSteamId);
            Assert.Equal(traitor.SteamId, corpse.KillerSteamId);
            Assert.Equal("Viking Crowbar", corpse.WeaponName);
            // Corpse spawns at LastSafeArena ledge, NOT down in the abyss!
            Assert.Equal(12f, corpse.PosX, precision: 3);
            Assert.Equal(elev, corpse.PosY, precision: 3);
            Assert.Equal(-8f, corpse.PosZ, precision: 3);
        }

        [Fact]
        public void DnaTracker_ResamplePreservesExistingNextPingTime_BlocksZeroCooldownSpam()
        {
            RoundStateMachine fsm = CreateActiveRound(out PlayerSessionState traitor, out PlayerSessionState detective, out List<PlayerSessionState> innocents);
            float elev = fsm.Settings.ArenaElevationY;
            PlayerSessionState victim = innocents[0];

            traitor.LastX = 10f;
            traitor.LastY = elev;
            traitor.LastZ = 10f;

            fsm.SimulatedWorldTime = 100f;
            fsm.HandlePlayerDeath(victim.SteamId, traitor.SteamId, "Dagger", 2f, 0f, elev, 0f);
            int corpseUid = fsm.Corpses.Keys.Single();

            Assert.True(fsm.DnaTracker.TryStartSample(detective.SteamId, corpseUid, nowWorldTime: 100f, out _));

            int pingCount = 0;
            Func<ulong, (bool alive, float x, float y, float z)> posLookup = sid =>
                fsm.TryGetSession(sid, out var s) && s.IsAlive
                    ? (true, s.LastX, s.LastY, s.LastZ)
                    : (false, 0f, 0f, 0f);
            Action<ulong, float, float, float, float, bool> pingSink = (_, _, _, _, _, expired) =>
            {
                if (!expired) pingCount++;
            };

            // Initial ping at t=100 schedules NextPingTime = 105f
            fsm.DnaTracker.Tick(100f, posLookup, decoyLookup: null, pingSink: pingSink, ownerFsm: fsm);
            Assert.Equal(1, pingCount);

            // Spamming TryStartSample at t=101 and t=103 must NOT reset NextPingTime to allow instant pings
            Assert.True(fsm.DnaTracker.TryStartSample(detective.SteamId, corpseUid, nowWorldTime: 101f, out _));
            fsm.DnaTracker.Tick(101f, posLookup, decoyLookup: null, pingSink: pingSink, ownerFsm: fsm);
            Assert.Equal(1, pingCount);

            Assert.True(fsm.DnaTracker.TryStartSample(detective.SteamId, corpseUid, nowWorldTime: 103f, out _));
            fsm.DnaTracker.Tick(104.9f, posLookup, decoyLookup: null, pingSink: pingSink, ownerFsm: fsm);
            Assert.Equal(1, pingCount);

            // Once the full 5.0s interval elapses at t=105.0, the next ping fires normally
            fsm.DnaTracker.Tick(105.0f, posLookup, decoyLookup: null, pingSink: pingSink, ownerFsm: fsm);
            Assert.Equal(2, pingCount);
        }

        [Fact]
        public void BagHide_OnTrappedCorpse_ClearsCorpseMineTrap()
        {
            RoundStateMachine fsm = CreateActiveRound(out PlayerSessionState traitor, out _, out List<PlayerSessionState> innocents);
            float elev = fsm.Settings.ArenaElevationY;
            PlayerSessionState victim = innocents[0];
            PlayerSessionState inspector = innocents[1];

            fsm.HandlePlayerDeath(victim.SteamId, traitor.SteamId, "Dagger", 2f, 0f, elev, 0f);
            int corpseUid = fsm.Corpses.Keys.Single();

            traitor.HasCorpseMine = true;
            traitor.HasCorpseBag = true;
            traitor.LastX = 1.0f;
            traitor.LastY = elev;
            traitor.LastZ = 0f;

            // Plant mine on corpse, then hide corpse inside Corpse Bag
            fsm.HandleServerCorpseTactical(traitor.SteamId, CorpseTacticalAction.PlantMine, corpseUid, 0f, elev, 0f);
            Assert.True(fsm.TrappedCorpses.ContainsKey(corpseUid));

            fsm.HandleServerCorpseTactical(traitor.SteamId, CorpseTacticalAction.BagHide, corpseUid, 0f, elev, 0f);
            Assert.False(fsm.TrappedCorpses.ContainsKey(corpseUid));
            Assert.False(fsm.Corpses.ContainsKey(corpseUid));
            Assert.Equal(corpseUid, traitor.BaggedCorpseUid);

            // Dump corpse elsewhere; innocent inspecting it must NOT trigger a stale Corpse Mine
            traitor.LastX = 18f;
            traitor.LastZ = 4f;
            fsm.HandleServerCorpseTactical(traitor.SteamId, CorpseTacticalAction.BagDump, corpseUid, 18f, elev, 4f);
            Assert.True(fsm.Corpses.ContainsKey(corpseUid));
            Assert.False(fsm.TrappedCorpses.ContainsKey(corpseUid));

            inspector.LastX = 18.5f;
            inspector.LastY = elev;
            inspector.LastZ = 4f;
            fsm.HandleServerSearchCorpse(inspector.SteamId, corpseUid, covert: false);
            Assert.True(inspector.IsAlive);
            Assert.True(fsm.Corpses[corpseUid].IsPubliclyConfirmed);
        }

        [Fact]
        public void TryActivateTester_ReturnsClearFailReasons_OnEmptyCrowdedRangeAndCooldown()
        {
            RoundStateMachine fsm = CreateActiveRound(out _, out PlayerSessionState detective, out List<PlayerSessionState> innocents);
            float elev = fsm.Settings.ArenaElevationY;

            fsm.TrapController.LoadArenaEntities(
                Array.Empty<TraitorButtonDef>(),
                new[] { ("chamber_feedback", 0f, elev, 0f, 1.5f, 12f) });

            // 1. Out of interaction range (> 5.5m)
            detective.LastX = 6.5f;
            detective.LastY = elev;
            detective.LastZ = 0f;
            Assert.False(fsm.TrapController.TryActivateTester(detective.SteamId, "chamber_feedback", now: 10f, ownerFsm: fsm, out string rangeReason));
            Assert.Contains("closer", rangeReason, StringComparison.OrdinalIgnoreCase);

            // 2. Empty chamber (0 occupants)
            detective.LastX = 3.0f;
            Assert.False(fsm.TrapController.TryActivateTester(detective.SteamId, "chamber_feedback", now: 10f, ownerFsm: fsm, out string emptyReason));
            Assert.Contains("1 player", emptyReason, StringComparison.OrdinalIgnoreCase);

            // 3. Crowded chamber (>= 2 occupants)
            innocents[0].LastX = 0.4f;
            innocents[0].LastY = elev;
            innocents[0].LastZ = 0f;
            innocents[1].LastX = -0.4f;
            innocents[1].LastY = elev;
            innocents[1].LastZ = 0f;
            Assert.False(fsm.TrapController.TryActivateTester(detective.SteamId, "chamber_feedback", now: 10f, ownerFsm: fsm, out string crowdedReason));
            Assert.Contains("Too many players", crowdedReason, StringComparison.OrdinalIgnoreCase);

            // 4. Valid single-occupant activation succeeds with empty failReason
            innocents[1].LastX = 30f;
            Assert.True(fsm.TrapController.TryActivateTester(detective.SteamId, "chamber_feedback", now: 10f, ownerFsm: fsm, out string okReason));
            Assert.Equal(string.Empty, okReason);

            // 5. Recharging cooldown returns clear remaining seconds message
            Assert.False(fsm.TrapController.TryActivateTester(detective.SteamId, "chamber_feedback", now: 15f, ownerFsm: fsm, out string cooldownReason));
            Assert.Contains("recharging", cooldownReason, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("7s", cooldownReason, StringComparison.OrdinalIgnoreCase);
        }
    }
}
