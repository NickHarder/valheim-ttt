using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using ValheimTTT.Arena;
using ValheimTTT.Audio;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Server;
using ValheimTTT.UI;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class GroundedAndOpenWorldTests
    {
        [Fact]
        public void PlinthElevationMath_HandlesZeroMinus4Minus8Crypts_AndOceanFjordDrakkar()
        {
            // 0m base arena (e.g. SunkenCatacombs / DeepNorthBastion / MistlandsSanctum)
            float elev0 = TttGroundedSiteLocator.ComputePlinthElevationY("SunkenCatacombs", maxFootprintGroundY: 36.0f, minPlayableRelY: 0f);
            Assert.Equal(37.2f, elev0, precision: 3);

            // -4m cellar/crypt arena (e.g. FjordKeep / MeadhallVillage / AshlandsCitadel)
            float elevMinus4 = TttGroundedSiteLocator.ComputePlinthElevationY("FjordKeep", maxFootprintGroundY: 38.0f, minPlayableRelY: -4.0f);
            Assert.Equal(43.2f, elevMinus4, precision: 3);
            Assert.True(elevMinus4 + (-4.0f) >= 38.0f + 1.0f);

            // -8m excavation crypt (DvergrExcavation) -> lowest crypt floor clears terrain by +1.2m
            float elevMinus8 = TttGroundedSiteLocator.ComputePlinthElevationY("DvergrExcavation", maxFootprintGroundY: 44.5f, minPlayableRelY: -8.0f);
            Assert.Equal(53.7f, elevMinus8, precision: 3);
            Assert.True(elevMinus8 + (-8.0f) >= 44.5f + 1.0f);

            // DrakkarSkyFleet sits over real Y=30m Valheim ocean waves: 30 - (-4) + 0.8 = 34.8m
            float elevDrakkar = TttGroundedSiteLocator.ComputePlinthElevationY("DrakkarSkyFleet", maxFootprintGroundY: 18.0f, minPlayableRelY: -4.0f, waterLevel: 30f);
            Assert.Equal(34.8f, elevDrakkar, precision: 3);

            // Verify actual embedded blueprint minPlayableRelY values
            ArenaDefinition excavation = BlueprintArenaLoader.LoadArena("DvergrExcavation");
            Assert.Equal(-8.0f, TttGroundedSiteLocator.ComputeMinPlayableRelY(excavation), precision: 2);

            ArenaDefinition drakkar = BlueprintArenaLoader.LoadArena("DrakkarSkyFleet");
            Assert.Equal(-4.0f, TttGroundedSiteLocator.ComputeMinPlayableRelY(drakkar), precision: 2);

            ArenaDefinition catacombs = BlueprintArenaLoader.LoadArena("SunkenCatacombs");
            Assert.Equal(0.0f, TttGroundedSiteLocator.ComputeMinPlayableRelY(catacombs), precision: 2);
        }

        [Fact]
        public void BiomeMappingAndSwQuadrantScout_RespectsBiomesOceanFjordAndPrivateAreaExclusion()
        {
            Assert.True(TttGroundedSiteLocator.IsOceanFjordArena("DrakkarSkyFleet"));
            Assert.Equal(GroundedBiomeKind.Meadows, TttGroundedSiteLocator.GetBiomeSpecForArena("MeadhallVillage").PrimaryBiomes);
            Assert.True(TttGroundedSiteLocator.GetBiomeSpecForArena("FjordKeep").RequireCoastalWaterNearby);
            Assert.True((TttGroundedSiteLocator.GetBiomeSpecForArena("SunkenCatacombs").PrimaryBiomes & GroundedBiomeKind.Swamp) != 0);
            Assert.True((TttGroundedSiteLocator.GetBiomeSpecForArena("DvergrExcavation").PrimaryBiomes & GroundedBiomeKind.Mistlands) != 0);
            Assert.True((TttGroundedSiteLocator.GetBiomeSpecForArena("MistlandsSanctum").PrimaryBiomes & GroundedBiomeKind.Mistlands) != 0);
            Assert.True((TttGroundedSiteLocator.GetBiomeSpecForArena("DeepNorthBastion").PrimaryBiomes & GroundedBiomeKind.Mountain) != 0);
            Assert.True((TttGroundedSiteLocator.GetBiomeSpecForArena("AshlandsCitadel").PrimaryBiomes & GroundedBiomeKind.Plains) != 0);

            // Synthetic world: Meadows around (-3200, -3200), blocked by a player PrivateArea ward at (-3200, -3200)
            var wardedAreas = new List<(float x, float z)> { (-3200f, -3200f) };
            bool foundLand = TttGroundedSiteLocator.FindBestSiteCore(
                "MeadhallVillage",
                (x, z) => GroundedBiomeKind.Meadows,
                (x, z) => 38f,
                wardedAreas,
                out GroundedSiteResult landSite,
                stepMeters: 200f);

            Assert.True(foundLand);
            Assert.InRange(landSite.CenterX, TttGroundedSiteLocator.SwQuadrantMinX, TttGroundedSiteLocator.SwQuadrantMaxX);
            Assert.InRange(landSite.CenterZ, TttGroundedSiteLocator.SwQuadrantMinZ, TttGroundedSiteLocator.SwQuadrantMaxZ);
            float distToWard = (float)Math.Sqrt(
                (landSite.CenterX - (-3200f)) * (landSite.CenterX - (-3200f)) +
                (landSite.CenterZ - (-3200f)) * (landSite.CenterZ - (-3200f)));
            Assert.True(distToWard >= TttGroundedSiteLocator.PrivateAreaExclusionRadiusMeters);

            // Synthetic coastal ocean fjord for DrakkarSkyFleet: deep ocean (<24m) surrounded by cliff (>=34m) 180m east
            bool foundFjord = TttGroundedSiteLocator.FindBestSiteCore(
                "DrakkarSkyFleet",
                (x, z) => x < -4000f ? GroundedBiomeKind.Ocean : GroundedBiomeKind.BlackForest,
                (x, z) => x < -4000f ? 14f : 38f,
                privateAreas: null,
                out GroundedSiteResult fjordSite,
                stepMeters: 200f);

            Assert.True(foundFjord);
            Assert.True(fjordSite.IsOceanFjord);
            Assert.True(fjordSite.MatchedPrimaryBiome);
            Assert.True(fjordSite.SampledGroundY < TttGroundedSiteLocator.OceanFjordMaxCenterHeight);
        }

        [Fact]
        public void FoundationSkirtColumns_AndTrapdoorShafts_GenerateGroundedSupportAndSpikePits()
        {
            ArenaDefinition fjordKeep = BlueprintArenaLoader.LoadArena("FjordKeep");
            float originY = 43.2f;

            List<BlueprintPieceDef> skirts = TttGroundedSiteLocator.ComputeFoundationSkirtPieces(
                fjordKeep,
                originX: -3500f,
                originY: originY,
                originZ: -3500f,
                sampleGroundHeight: (wx, wz) => 33.0f,
                isOceanFjord: false);

            Assert.NotEmpty(skirts);
            Assert.All(skirts, p => Assert.Equal("stone_wall_4x2", p.Prefab));
            Assert.Contains(skirts, p => (originY + p.PosY) <= 33.0f);

            // DrakkarSkyFleet generates wooden seabed pilings
            ArenaDefinition drakkar = BlueprintArenaLoader.LoadArena("DrakkarSkyFleet");
            List<BlueprintPieceDef> pilings = TttGroundedSiteLocator.ComputeFoundationSkirtPieces(
                drakkar,
                originX: -4200f,
                originY: 34.8f,
                originZ: -4200f,
                sampleGroundHeight: (wx, wz) => 16.0f,
                isOceanFjord: true);

            Assert.NotEmpty(pilings);
            Assert.All(pilings, p => Assert.Equal("wood_pole_log_4", p.Prefab));

            // Trapdoor kill shaft encloses trapdoor with stone walls + piece_sharpstakes floor
            List<BlueprintPieceDef> shafts = TttGroundedSiteLocator.ComputeTrapdoorShaftPieces(
                fjordKeep,
                originX: -3500f,
                originY: originY,
                originZ: -3500f,
                sampleGroundHeight: (wx, wz) => 38.0f);

            Assert.NotEmpty(shafts);
            Assert.Contains(shafts, p => p.Prefab == "stone_wall_2x1");
            Assert.Contains(shafts, p => p.Prefab == "piece_sharpstakes");
        }

        [Fact]
        public void GroundedTrapdoorShaftKill_AttributesTraitorActivatorAndRecentShover()
        {
            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 2;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Settings.PrepSeconds = 1f;
            fsm.Settings.RoundSeconds = 180f;
            fsm.Settings.ArenaCenterX = -3500f;
            fsm.Settings.ArenaElevationY = 43.2f;
            fsm.Settings.ArenaCenterZ = -3500f;
            fsm.Initialize();

            fsm.AddOrUpdateSessionForTest(1001UL, 1L, "TraitorValkyrie");
            fsm.AddOrUpdateSessionForTest(1002UL, 2L, "InnocentBjorn");
            fsm.AddOrUpdateSessionForTest(1003UL, 3L, "ShoverEirik");
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();
            Assert.Equal(RoundPhase.Active, fsm.CurrentPhase);

            Assert.True(fsm.TryGetSession(1001UL, out PlayerSessionState traitor));
            Assert.True(fsm.TryGetSession(1002UL, out PlayerSessionState victim));
            Assert.True(fsm.TryGetSession(1003UL, out PlayerSessionState shover));

            traitor.Role = TttRole.Traitor;
            victim.Role = TttRole.Innocent;
            shover.Role = TttRole.Traitor;

            // Open trapdoor at (-3500, 43.2, -3500) triggered by traitor 1001
            fsm.RegisterOpenTrapdoor(
                "trapdoor_1",
                minX: -3503f,
                maxX: -3497f,
                trapY: 43.2f,
                minZ: -3503f,
                maxZ: -3497f,
                closeAtWorldTime: 30f,
                activatorSteamId: 1001UL,
                label: "Spike Pit Trapdoor");

            // Drop < 2.6m does NOT kill yet
            fsm.UpdatePlayerPositionAndCheckVoid(victim, -3500f, 41.5f, -3500f, now: 15f);
            Assert.True(victim.IsAlive);

            // Drop >= 2.6m kills victim and attributes traitor activator 1001
            fsm.UpdatePlayerPositionAndCheckVoid(victim, -3500f, 40.2f, -3500f, now: 16f);
            Assert.False(victim.IsAlive);
            CorpseMetadata corpse = Assert.Single(fsm.Corpses.Values);
            Assert.Equal(1001UL, corpse.KillerSteamId);
            Assert.Equal("Spike Pit Trapdoor", corpse.WeaponName);

            // Also verify recent shover attribution takes priority when shoved into open trapdoor
            fsm.ResetAll();
            fsm.Settings.MinPlayers = 2;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Settings.PrepSeconds = 1f;
            fsm.Settings.ArenaElevationY = 43.2f;
            fsm.AddOrUpdateSessionForTest(2001UL, 1L, "ButtonTraitor");
            fsm.AddOrUpdateSessionForTest(2002UL, 2L, "ShovedInnocent");
            fsm.AddOrUpdateSessionForTest(2003UL, 3L, "CrowbarShover");
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();
            fsm.TryGetSession(2001UL, out PlayerSessionState btnTraitor);
            fsm.TryGetSession(2002UL, out PlayerSessionState shovedVictim);
            fsm.TryGetSession(2003UL, out PlayerSessionState crowbarShover);
            btnTraitor.Role = TttRole.Traitor;
            shovedVictim.Role = TttRole.Innocent;
            crowbarShover.Role = TttRole.Traitor;
            shovedVictim.LastDamagedBySteamId = 2003UL;
            shovedVictim.LastDamagedWorldTime = 14f;
            shovedVictim.LastDamagedWeapon = "Crowbar Shove";

            fsm.RegisterOpenTrapdoor("trapdoor_2", -3f, 3f, 43.2f, -3f, 3f, 30f, 2001UL, "Trapdoor");
            fsm.UpdatePlayerPositionAndCheckVoid(shovedVictim, 0f, 40.0f, 0f, now: 16f);
            Assert.False(shovedVictim.IsAlive);
            CorpseMetadata shovedCorpse = Assert.Single(fsm.Corpses.Values);
            Assert.Equal(2003UL, shovedCorpse.KillerSteamId);
            Assert.Equal("Crowbar Shove", shovedCorpse.WeaponName);
        }

        [Fact]
        public void OpenWorldArenas_SeedSpawnsLootTesterShrine_AndEnforceHorizontalWardContainment()
        {
            List<string> available = BlueprintArenaLoader.ListAvailableArenas();
            Assert.Contains(TttGroundedSiteLocator.OpenWorldHere, available);
            Assert.Contains(TttGroundedSiteLocator.OpenWorldMeadowsVillage, available);
            Assert.Contains(TttGroundedSiteLocator.OpenWorldForestOutpost, available);
            Assert.Equal(8, BlueprintArenaLoader.BuiltInArenaNames.Length);

            foreach (string owName in TttGroundedSiteLocator.OpenWorldArenaNames)
            {
                ArenaDefinition arena = TttGroundedSiteLocator.BuildProceduralOpenWorldArena(
                    owName,
                    originX: -2400f,
                    originY: 36f,
                    originZ: -2800f,
                    boundaryRadius: 65f,
                    sampleGroundHeight: (wx, wz) => 35f + (float)Math.Sin(wx * 0.05) * 2.5f,
                    raycastSurfaceY: (wx, startY, wz) => 38f,
                    waterLevel: 30f);

                Assert.True(arena.PlayerSpawns.Count >= 20, $"{owName} expected >= 20 spawns, got {arena.PlayerSpawns.Count}");
                Assert.True(arena.WeaponSpawns.Count + arena.AmmoSpawns.Count >= 36, $"{owName} expected >= 36 loot markers");
                Assert.Single(arena.Testers);
                Assert.Contains(arena.Pieces, p => string.Equals(p.AdditionalInfo, "tester_gate", StringComparison.OrdinalIgnoreCase));
                Assert.Contains(arena.Pieces, p => string.Equals(p.AdditionalInfo, "tester_lantern", StringComparison.OrdinalIgnoreCase));
                Assert.Contains(arena.TraitorButtons, b => b.Action == TraitorButtonAction.SabotageTester);

                // Every spawn must be above waterLevel + 0.6f
                foreach (ArenaSpawnDef sp in arena.PlayerSpawns)
                {
                    Assert.True(36f + sp.Y >= 30.6f);
                }

                // Pairwise spawn separation >= 3.0m
                for (int i = 0; i < Math.Min(20, arena.PlayerSpawns.Count); i++)
                {
                    for (int j = i + 1; j < Math.Min(20, arena.PlayerSpawns.Count); j++)
                    {
                        float dx = arena.PlayerSpawns[i].X - arena.PlayerSpawns[j].X;
                        float dz = arena.PlayerSpawns[i].Z - arena.PlayerSpawns[j].Z;
                        Assert.True(Math.Sqrt(dx * dx + dz * dz) >= 2.9f);
                    }
                }
            }

            // Horizontal ward containment: safe inside 65m, warn in 65..70m, snapback beyond 70m
            var fsm = new RoundStateMachine();
            fsm.Settings.PersistKarmaJson = false;
            fsm.Settings.ArenaCenterX = -2400f;
            fsm.Settings.ArenaElevationY = 36f;
            fsm.Settings.ArenaCenterZ = -2800f;
            fsm.Settings.ActiveOpenWorldRadius = 65f;
            fsm.AddOrUpdateSessionForTest(3001UL, 1L, "Roamer");
            fsm.TryGetSession(3001UL, out PlayerSessionState roamer);

            var snapbacks = new List<(ulong sid, float x, float y, float z)>();
            fsm.OnServerBoundarySnapbackRequested += (sid, sx, sy, sz) => snapbacks.Add((sid, sx, sy, sz));

            // Inside boundary updates LastSafeArena
            fsm.UpdatePlayerPositionAndCheckVoid(roamer, -2380f, 36.5f, -2800f, now: 10f);
            Assert.Empty(snapbacks);
            Assert.Equal(-2380f, roamer.LastSafeArenaX, precision: 2);

            // Soft warning zone (67m > 65m, <= 70m) does NOT snap back
            fsm.UpdatePlayerPositionAndCheckVoid(roamer, -2333f, 36.5f, -2800f, now: 11f);
            Assert.Empty(snapbacks);

            // Beyond 70m (75m) triggers authoritative snapback to LastSafeArena
            fsm.UpdatePlayerPositionAndCheckVoid(roamer, -2325f, 36.5f, -2800f, now: 12f);
            Assert.Single(snapbacks);
            Assert.Equal(3001UL, snapbacks[0].sid);
            Assert.Equal(-2380f, snapbacks[0].x, precision: 1);
        }

        [Fact]
        public void ZdoRoundCleaner_TagSafeAtGroundAltitude_NeverDestroysUntaggedWorldObjects()
        {
            // Grounded altitude (< 5000m): untagged trees, rocks, dungeons, survival bases MUST be preserved
            Assert.False(ZdoRoundCleaner.ShouldDestroyZdoInRoundCleanup(
                elevationY: 42f,
                isProtectedPlayer: false,
                isArenaPiece: false,
                hasRoundDynamicTag: false,
                hasCorpseTagOrPrefab: false,
                isDroppedItem: false,
                isTttRoundItemPrefab: false,
                inHorizontalBounds: true,
                inVerticalBounds: true,
                zdoY: 42f));

            // Grounded altitude: untagged survival ItemDrop (non-TTT prefab) MUST be preserved
            Assert.False(ZdoRoundCleaner.ShouldDestroyZdoInRoundCleanup(
                elevationY: 42f,
                isProtectedPlayer: false,
                isArenaPiece: false,
                hasRoundDynamicTag: false,
                hasCorpseTagOrPrefab: false,
                isDroppedItem: true,
                isTttRoundItemPrefab: false,
                inHorizontalBounds: true,
                inVerticalBounds: true,
                zdoY: 42f));

            // Grounded altitude: TTT round dynamic ZDOs, corpses, and dropped TTT weapons ARE cleaned
            Assert.True(ZdoRoundCleaner.ShouldDestroyZdoInRoundCleanup(
                elevationY: 42f,
                isProtectedPlayer: false,
                isArenaPiece: false,
                hasRoundDynamicTag: true,
                hasCorpseTagOrPrefab: false,
                isDroppedItem: false,
                isTttRoundItemPrefab: false,
                inHorizontalBounds: true,
                inVerticalBounds: true,
                zdoY: 42f));

            Assert.True(ZdoRoundCleaner.ShouldDestroyZdoInRoundCleanup(
                elevationY: 42f,
                isProtectedPlayer: false,
                isArenaPiece: false,
                hasRoundDynamicTag: false,
                hasCorpseTagOrPrefab: true,
                isDroppedItem: false,
                isTttRoundItemPrefab: false,
                inHorizontalBounds: true,
                inVerticalBounds: true,
                zdoY: 42f));

            Assert.True(ZdoRoundCleaner.ShouldDestroyZdoInRoundCleanup(
                elevationY: 42f,
                isProtectedPlayer: false,
                isArenaPiece: false,
                hasRoundDynamicTag: false,
                hasCorpseTagOrPrefab: false,
                isDroppedItem: true,
                isTttRoundItemPrefab: true,
                inHorizontalBounds: true,
                inVerticalBounds: true,
                zdoY: 42f));

            // Arena pieces & protected players are never destroyed during round cleanup
            Assert.False(ZdoRoundCleaner.ShouldDestroyZdoInRoundCleanup(
                elevationY: 42f,
                isProtectedPlayer: false,
                isArenaPiece: true,
                hasRoundDynamicTag: true,
                hasCorpseTagOrPrefab: false,
                isDroppedItem: false,
                isTttRoundItemPrefab: false,
                inHorizontalBounds: true,
                inVerticalBounds: true,
                zdoY: 42f));

            // SkyPlatform altitude (>= 5000m) still sweeps untagged dynamic objects in sky bounds
            Assert.True(ZdoRoundCleaner.ShouldDestroyZdoInRoundCleanup(
                elevationY: 5600f,
                isProtectedPlayer: false,
                isArenaPiece: false,
                hasRoundDynamicTag: false,
                hasCorpseTagOrPrefab: false,
                isDroppedItem: false,
                isTttRoundItemPrefab: false,
                inHorizontalBounds: true,
                inVerticalBounds: true,
                zdoY: 5600f));
        }

        [Fact]
        public void SkyOnlyGates_AndTttHereCommand_AndConfigDefaults_SatisfyGuardrails()
        {
            // Sky-only NavMesh & sky wind suppression gated strictly on >= 5400f
            Assert.False(SkyArenaPathfindingPatches.ShouldShiftTileCenterForElevation(42f));
            Assert.True(SkyArenaPathfindingPatches.ShouldShiftTileCenterForElevation(5600f));
            Assert.False(TttMusicController.ShouldSuppressSkyWind(42f));
            Assert.True(TttMusicController.ShouldSuppressSkyWind(5600f));

            // Bounds check works at both grounded and sky altitudes
            Assert.True(SkyArenaManager.IsPointInsideArenaBounds(-3500f, 44f, -3500f, -3500f, 43f, -3500f, 0f));
            Assert.False(SkyArenaManager.IsPointInsideArenaBounds(-3100f, 44f, -3500f, -3500f, 43f, -3500f, 0f));
            Assert.True(SkyArenaManager.IsPointInsideArenaBounds(-2360f, 38f, -2800f, -2400f, 36f, -2800f, 65f));

            // /ttt_here [radius] parses and executes cleanly
            Assert.True(TttAdminCommands.TryParseChatCommand(
                "/ttt_here 80",
                out bool isMenu,
                out bool isHelp,
                out AdminCommandType cmd,
                out string arg1,
                out string arg2));
            Assert.False(isMenu);
            Assert.False(isHelp);
            Assert.Equal(AdminCommandType.SetMap, cmd);
            Assert.Equal(TttGroundedSiteLocator.OpenWorldHere, arg1);
            Assert.Equal("80", arg2);

            var fsm = new RoundStateMachine();
            var (ok, msg) = TttAdminCommands.ExecuteServerAdminCommandCore(
                fsm,
                senderSteamId: 76561198000000001UL,
                cmd: cmd,
                arg1: arg1,
                arg2: arg2,
                anchorPos: (-1850f, 39.5f, -2250f));
            Assert.True(ok, msg);
            Assert.Equal(TttGroundedSiteLocator.OpenWorldHere, fsm.Settings.ActiveArenaName);
            Assert.Equal(80f, fsm.Settings.ActiveOpenWorldRadius);
            Assert.Equal(-1850f, fsm.Settings.ArenaCenterX);
            Assert.Equal(39.5f, fsm.Settings.ArenaElevationY);
            Assert.Equal(-2250f, fsm.Settings.ArenaCenterZ);

            // Config binding defaults & relaxed ArenaElevationY range [0..9000]
            string cfgPath = Path.Combine(Path.GetTempPath(), $"ValheimTTT_GroundedTest_{Guid.NewGuid():N}.cfg");
            try
            {
                var cfgFile = new ConfigFile(cfgPath, saveOnInit: false);
                TttConfig cfg = TttConfig.Bind(cfgFile);
                Assert.Equal("Grounded", cfg.ArenaPlacementMode.Value);
                Assert.Equal(65f, cfg.OpenWorldBoundaryRadius.Value);
                Assert.Equal(5600f, cfg.ArenaElevationY.Value);
                Assert.Equal(-4096f, cfg.ArenaCenterX.Value);
                Assert.Equal(-4096f, cfg.ArenaCenterZ.Value);

                Assert.True(cfg.TrySetConfigByKey("ArenaElevationY", "35.5", out _));
                Assert.Equal(35.5f, cfg.ArenaElevationY.Value);
                Assert.True(cfg.TrySetConfigByKey("ArenaPlacementMode", "OpenWorld", out _));
                Assert.Equal("OpenWorld", cfg.ArenaPlacementMode.Value);
                Assert.False(cfg.TrySetConfigByKey("ArenaPlacementMode", "InvalidMode", out _));
            }
            finally
            {
                try { File.Delete(cfgPath); } catch { }
            }
        }

        [Fact]
        public void OpenWorldRealVillage_CandidateScoringPrioritizationAndPrivateAreaExclusion()
        {
            // Catalog, existence, loader, and map rotation integration
            List<string> available = BlueprintArenaLoader.ListAvailableArenas();
            Assert.Contains(TttGroundedSiteLocator.OpenWorldRealVillage, available);
            Assert.True(BlueprintArenaLoader.ArenaExists(TttGroundedSiteLocator.OpenWorldRealVillage));
            Assert.True(MapRotationAndVoteManager.IsOpenWorldArena(TttGroundedSiteLocator.OpenWorldRealVillage));
            Assert.Equal(8, BlueprintArenaLoader.BuiltInArenaNames.Length);

            ArenaDefinition loaded = BlueprintArenaLoader.LoadArena(TttGroundedSiteLocator.OpenWorldRealVillage);
            Assert.Equal(TttGroundedSiteLocator.OpenWorldRealVillage, loaded.Name);
            Assert.True(loaded.PlayerSpawns.Count >= 20);
            Assert.True(loaded.WeaponSpawns.Count + loaded.AmmoSpawns.Count >= 36);
            Assert.Single(loaded.Testers);

            // Priority ordering across supported vanilla villages & ruins
            Assert.True(TttGroundedSiteLocator.GetRealVillagePriorityScore("WoodVillage1") >
                        TttGroundedSiteLocator.GetRealVillagePriorityScore("DraugrVillage"));
            Assert.True(TttGroundedSiteLocator.GetRealVillagePriorityScore("DraugrVillage") >
                        TttGroundedSiteLocator.GetRealVillagePriorityScore("WoodFarm1"));
            Assert.True(TttGroundedSiteLocator.GetRealVillagePriorityScore("WoodFarm1") >
                        TttGroundedSiteLocator.GetRealVillagePriorityScore("DvergrTown"));
            Assert.True(TttGroundedSiteLocator.GetRealVillagePriorityScore("DvergrTown") >
                        TttGroundedSiteLocator.GetRealVillagePriorityScore("Mistlands_Harbor1"));
            Assert.True(TttGroundedSiteLocator.GetRealVillagePriorityScore("Mistlands_Harbor1") >
                        TttGroundedSiteLocator.GetRealVillagePriorityScore("GoblinCamp2"));
            Assert.True(TttGroundedSiteLocator.GetRealVillagePriorityScore("GoblinCamp2") >
                        TttGroundedSiteLocator.GetRealVillagePriorityScore("StoneTowerRuins08"));
            Assert.True(TttGroundedSiteLocator.GetRealVillagePriorityScore("StoneTowerRuins08") >
                        TttGroundedSiteLocator.GetRealVillagePriorityScore("StoneTowerRuins07"));
            Assert.True(TttGroundedSiteLocator.GetRealVillagePriorityScore("StoneTowerRuins07") >
                        TttGroundedSiteLocator.GetRealVillagePriorityScore("StoneTowerRuins03"));
            Assert.Equal(0f, TttGroundedSiteLocator.GetRealVillagePriorityScore("Eikthyrnir"));
            Assert.Equal(0f, TttGroundedSiteLocator.GetRealVillagePriorityScore("Runestone_Meadows"));

            // Candidate selection excludes warded villages (< 150m) and ignores non-village POIs
            var candidates = new List<RealVillageCandidate>
            {
                new RealVillageCandidate("Eikthyrnir", 100f, 35f, 100f, isPlaced: true),
                new RealVillageCandidate("WoodVillage1", 1000f, 36f, 1000f, isPlaced: true), // warded at 1050, 1020 (~54m away)
                new RealVillageCandidate("StoneTowerRuins03", 500f, 40f, 500f, isPlaced: true),
                new RealVillageCandidate("DraugrVillage", 1600f, 34f, 1600f, isPlaced: true),
                new RealVillageCandidate("WoodFarm1", 1500f, 35f, 1500f, isPlaced: false)
            };
            var wards = new List<(float x, float z)> { (1050f, 1020f) };

            Assert.True(TttGroundedSiteLocator.TrySelectBestRealVillageCore(candidates, wards, out RealVillageCandidate selected));
            Assert.Equal("DraugrVillage", selected.PrefabName);
            Assert.Equal(1600f, selected.X);

            // Placed village beats unplaced village of the same type at similar distance
            var placedVsUnplaced = new List<RealVillageCandidate>
            {
                new RealVillageCandidate("WoodFarm1", 1200f, 36f, 1200f, isPlaced: false),
                new RealVillageCandidate("WoodFarm1", 1300f, 36f, 1300f, isPlaced: true)
            };
            Assert.True(TttGroundedSiteLocator.TrySelectBestRealVillageCore(placedVsUnplaced, null, out RealVillageCandidate placedPick));
            Assert.True(placedPick.IsPlaced);
            Assert.Equal(1300f, placedPick.X);

            // All candidates warded within 150m -> returns false (triggers fallback to OpenWorldMeadowsVillage)
            var allWarded = new List<RealVillageCandidate>
            {
                new RealVillageCandidate("WoodVillage1", 1000f, 36f, 1000f, isPlaced: true)
            };
            Assert.False(TttGroundedSiteLocator.TrySelectBestRealVillageCore(allWarded, wards, out _));
        }

        [Fact]
        public void GroundedSiteLocator_RejectsCandidatesWithLocationsIn3x3ZoneGrid_AndBuildsExteriorSteps()
        {
            // Pure 3x3 zone grid check around (0, 0) -> zone (0, 0) checks [-1..1] x [-1..1]
            Assert.True(TttGroundedSiteLocator.HasLocationIn3x3ZonesCore(0f, 0f, (zx, zz) => zx == 1 && zz == -1));
            Assert.False(TttGroundedSiteLocator.HasLocationIn3x3ZonesCore(0f, 0f, (zx, zz) => zx == 2 && zz == 0));

            // Block every candidate where cx < -3000 via !ZoneHasLocation footprint filter
            bool found = TttGroundedSiteLocator.FindBestSiteCore(
                "MeadhallVillage",
                (x, z) => GroundedBiomeKind.Meadows,
                (x, z) => 38f,
                privateAreas: null,
                out GroundedSiteResult site,
                stepMeters: 200f,
                hasLocationInFootprint: (cx, cz) => cx < -3000f);

            Assert.True(found);
            Assert.True(site.CenterX >= -3000f, $"Expected candidate with cx >= -3000f, got {site.CenterX}");

            // If every zone has a location, land citadel site locator rejects all candidates
            bool foundAllBlocked = TttGroundedSiteLocator.FindBestSiteCore(
                "MeadhallVillage",
                (x, z) => GroundedBiomeKind.Meadows,
                (x, z) => 38f,
                privateAreas: null,
                out _,
                stepMeters: 400f,
                hasLocationInFootprint: (_, _) => true);
            Assert.False(foundAllBlocked);

            // Grounded citadel exterior entrance steps descend to groundY using stone_stair
            ArenaDefinition fjordKeep = BlueprintArenaLoader.LoadArena("FjordKeep");
            List<BlueprintPieceDef> stairs = TttGroundedSiteLocator.ComputeExteriorEntranceStairPieces(
                fjordKeep,
                originX: -3500f,
                originY: 43.2f,
                originZ: -3500f,
                sampleGroundHeight: (_, _) => 36.0f);

            Assert.NotEmpty(stairs);
            Assert.All(stairs, s => Assert.Equal("stone_stair", s.Prefab));
            Assert.Contains(stairs, s => (43.2f + s.PosY) <= 37.5f);
        }

        [Fact]
        public void SelectBestOutdoorShrineOffset_PrefersOpenSkyFlatDrySquareOverRoofedSteepAndWater()
        {
            // Verify 8 candidate offsets: 0m center + 7 ring offsets at 8m–14m
            Assert.Equal(8, TttGroundedSiteLocator.OutdoorShrineCandidateOffsets.Length);
            Assert.Equal((0.0f, 0.0f), TttGroundedSiteLocator.OutdoorShrineCandidateOffsets[0]);
            for (int i = 1; i < TttGroundedSiteLocator.OutdoorShrineCandidateOffsets.Length; i++)
            {
                var (rx, rz) = TttGroundedSiteLocator.OutdoorShrineCandidateOffsets[i];
                float dist = (float)Math.Sqrt(rx * rx + rz * rz);
                Assert.InRange(dist, 8.0f, 14.0f);
            }

            // Center (0,0) is beneath a vanilla WoodVillage1 cabin roof; candidate #6 (-2.23, -9.75) is flat dry open sky;
            // candidates #1..#5 & #7 are either underwater (<30.8m), roofed, or steeply sloped.
            var target = TttGroundedSiteLocator.OutdoorShrineCandidateOffsets[6];
            float originX = -2400f;
            float originZ = -2600f;

            float SampleHeight(float wx, float wz)
            {
                float rx = wx - originX;
                float rz = wz - originZ;

                // Candidate #1 is underwater
                var c1 = TttGroundedSiteLocator.OutdoorShrineCandidateOffsets[1];
                if (Math.Abs(rx - c1.RelX) < 3.5f && Math.Abs(rz - c1.RelZ) < 3.5f)
                {
                    return 28.5f;
                }

                // Candidate #6 is perfectly flat dry village square at 35.0m
                if (Math.Abs(rx - target.RelX) < 3.5f && Math.Abs(rz - target.RelZ) < 3.5f)
                {
                    return 35.0f;
                }

                // Other spots have a steep cliff slope (4m vertical swing across ±2.5m probes)
                return 36.0f + (rx - (float)Math.Floor(rx / 5.0f) * 5.0f) * 1.8f;
            }

            bool HasOverheadRoof(float wx, float gy, float wz)
            {
                float rx = wx - originX;
                float rz = wz - originZ;
                // Center cabin + candidate #2 + candidate #3 are roofed
                var c2 = TttGroundedSiteLocator.OutdoorShrineCandidateOffsets[2];
                var c3 = TttGroundedSiteLocator.OutdoorShrineCandidateOffsets[3];
                return (Math.Abs(rx) < 3.0f && Math.Abs(rz) < 3.0f) ||
                       (Math.Abs(rx - c2.RelX) < 2.0f && Math.Abs(rz - c2.RelZ) < 2.0f) ||
                       (Math.Abs(rx - c3.RelX) < 2.0f && Math.Abs(rz - c3.RelZ) < 2.0f);
            }

            var chosen = TttGroundedSiteLocator.SelectBestOutdoorShrineOffset(
                originX,
                originZ,
                SampleHeight,
                HasOverheadRoof);

            Assert.Equal(target.RelX, chosen.RelX, precision: 2);
            Assert.Equal(target.RelZ, chosen.RelZ, precision: 2);
            Assert.True(chosen.GroundY >= TttGroundedSiteLocator.MinOutdoorShrineDryGroundY);

            // End-to-end OpenWorldRealVillage build places the Tester Shrine at the selected outdoor square
            ArenaDefinition village = TttGroundedSiteLocator.BuildProceduralOpenWorldArena(
                TttGroundedSiteLocator.OpenWorldRealVillage,
                originX,
                originY: 35.0f,
                originZ,
                boundaryRadius: 65f,
                sampleGroundHeight: SampleHeight,
                raycastSurfaceY: null,
                waterLevel: 30f,
                hasOverheadObstruction: HasOverheadRoof);

            TesterEntityDef tester = Assert.Single(village.Testers);
            Assert.Equal(target.RelX + 1.0f, tester.X, precision: 2);
            Assert.Equal(target.RelZ, tester.Z, precision: 2);
        }

        [Fact]
        public void TryTriggerRavenFogCore_EnforcesLivingTraitorRole_60sCooldown_And20sDurationExpiry()
        {
            var engine = new RavenFogSabotageEngine();

            // Non-active phase rejected
            Assert.False(engine.TryTriggerRavenFogCore(RoundPhase.Prep, TttRole.Traitor, isAlive: true, nowSec: 5f, out _));
            Assert.False(engine.TryTriggerRavenFogCore(RoundPhase.Wait, TttRole.Traitor, isAlive: true, nowSec: 5f, out _));
            Assert.False(engine.TryTriggerRavenFogCore(RoundPhase.Post, TttRole.Traitor, isAlive: true, nowSec: 5f, out _));

            // Innocent, Detective, and dead Traitor rejected
            Assert.False(engine.TryTriggerRavenFogCore(RoundPhase.Active, TttRole.Innocent, isAlive: true, nowSec: 10f, out _));
            Assert.False(engine.TryTriggerRavenFogCore(RoundPhase.Active, TttRole.Detective, isAlive: true, nowSec: 10f, out _));
            Assert.False(engine.TryTriggerRavenFogCore(RoundPhase.Active, TttRole.Traitor, isAlive: false, nowSec: 10f, out _));

            // Living Traitor during active round succeeds
            Assert.True(engine.TryTriggerRavenFogCore(RoundPhase.Active, TttRole.Traitor, isAlive: true, nowSec: 10f, out string alert));
            Assert.Equal(TttValheimTwistsRuntime.RavenFogAlertMessage, alert);
            Assert.True(engine.IsActiveAt(10f));
            Assert.True(engine.IsActiveAt(29.5f));
            Assert.Equal(20f, engine.GetRemainingDurationSeconds(10f), precision: 2);

            // Re-trigger while active rejected
            Assert.False(engine.TryTriggerRavenFogCore(RoundPhase.Active, TttRole.Traitor, isAlive: true, nowSec: 20f, out string activeErr));
            Assert.Contains("active", activeErr, StringComparison.OrdinalIgnoreCase);

            // After 20s duration expiry (t = 30s), fog is inactive, but 60s cooldown blocks re-trigger until t = 70s
            Assert.False(engine.IsActiveAt(30f));
            Assert.Equal(0f, engine.GetRemainingDurationSeconds(30f), precision: 3);
            Assert.False(engine.TryTriggerRavenFogCore(RoundPhase.Active, TttRole.Traitor, isAlive: true, nowSec: 30f, out string cdErr));
            Assert.Contains("cooldown", cdErr, StringComparison.OrdinalIgnoreCase);
            Assert.False(engine.TryTriggerRavenFogCore(RoundPhase.Active, TttRole.Traitor, isAlive: true, nowSec: 69.5f, out _));

            // After full 60s cooldown (t = 70s), living Traitor can trigger again
            Assert.True(engine.TryTriggerRavenFogCore(RoundPhase.Active, TttRole.Traitor, isAlive: true, nowSec: 70f, out _));
            Assert.True(engine.IsActiveAt(75f));
            Assert.False(engine.IsActiveAt(90f));

            // Environment selection: DeepNorth uses Twilight_Snow; village/citadel uses Misty
            Assert.Equal("Twilight_Snow", TttValheimTwistsRuntime.ResolveRavenFogEnvironmentName("DeepNorthBastion"));
            Assert.Equal("Misty", TttValheimTwistsRuntime.ResolveRavenFogEnvironmentName("OpenWorldRealVillage"));
            Assert.Equal("Misty", TttValheimTwistsRuntime.ResolveRavenFogEnvironmentName("FjordKeep"));

            // Chat command /ttt_fog & RoundStateMachine server wiring
            Assert.True(TttAdminCommands.TryParseChatCommand(
                "/ttt_fog",
                out bool isMenu,
                out bool isHelp,
                out AdminCommandType cmd,
                out string arg1,
                out _));
            Assert.False(isMenu);
            Assert.False(isHelp);
            Assert.Equal(AdminCommandType.ControlRound, cmd);
            Assert.Equal("fog", arg1);

            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 2;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Settings.PrepSeconds = 1f;
            fsm.Settings.RoundSeconds = 300f;
            fsm.Initialize();

            fsm.AddOrUpdateSessionForTest(4001UL, 1L, "LokiTraitor");
            fsm.AddOrUpdateSessionForTest(4002UL, 2L, "GuardInnocent");
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();
            fsm.TryGetSession(4001UL, out PlayerSessionState traitor);
            fsm.TryGetSession(4002UL, out PlayerSessionState innocent);
            traitor.Role = TttRole.Traitor;
            innocent.Role = TttRole.Innocent;

            // Innocent rejected via command & SpecialGadget
            var (innOk, _) = TttAdminCommands.ExecuteServerAdminCommandCore(fsm, innocent.SteamId, cmd, arg1, string.Empty);
            Assert.False(innOk);
            Assert.False(fsm.HandleSpecialGadget(innocent.SteamId, SpecialGadgetEvent.TriggerRavenFog, 0UL, 0f, 0f, 0f));

            // Traitor triggers via SpecialGadget -> broadcasts SabotageSync with RavenFogActive for 20s
            Assert.True(fsm.HandleSpecialGadget(traitor.SteamId, SpecialGadgetEvent.TriggerRavenFog, 0UL, 0f, 0f, 0f));
            Assert.Equal(20f, fsm.ActiveRavenFogRemainingSeconds, precision: 2);
            Assert.True(fsm.LastSabotageSyncForTest.RavenFogActive);
            Assert.Equal(20f, fsm.LastSabotageSyncForTest.RavenFogRemainingSeconds, precision: 2);

            // Tick 20.1s -> Raven Fog expires and clears automatically
            fsm.TickForTest(20.1f);
            Assert.Equal(0f, fsm.ActiveRavenFogRemainingSeconds, precision: 3);
            Assert.False(fsm.LastSabotageSyncForTest.RavenFogActive);

            // Still on 60s cooldown after 20.1s
            Assert.False(fsm.TryTriggerRavenFog(traitor.SteamId, out _));

            // Advance remaining 40s cooldown -> succeeds again via /ttt_fog command core
            fsm.TickForTest(40.1f);
            var (trOk, trMsg) = TttAdminCommands.ExecuteServerAdminCommandCore(fsm, traitor.SteamId, cmd, arg1, string.Empty);
            Assert.True(trOk, trMsg);
            Assert.True(fsm.LastSabotageSyncForTest.RavenFogActive);
        }

        [Fact]
        public void FormatLiveVenueReadinessLine_FormatsBiomeElevationWardVillageAndPlacementCleanly()
        {
            string readyLine = TttGroundedSiteLocator.FormatLiveVenueReadinessLine(
                biomeName: "Meadows",
                elevationY: 38.4f,
                wardClear: true,
                nearestVillageName: "WoodVillage1",
                nearestVillageDistMeters: 412.6f,
                placementMode: TttGroundedSiteLocator.PlacementModeGrounded);

            Assert.DoesNotContain("\n", readyLine);
            Assert.Contains("Meadows", readyLine);
            Assert.Contains("Y=38m", readyLine);
            Assert.Contains("Ward Clear", readyLine);
            Assert.Contains("WoodVillage1", readyLine);
            Assert.Contains("413m", readyLine);
            Assert.Contains("Mode: Grounded", readyLine);

            string wardBlockedLine = TttGroundedSiteLocator.FormatLiveVenueReadinessLine(
                biomeName: "Black Forest",
                elevationY: 44.2f,
                wardClear: false,
                nearestVillageName: "DraugrVillage",
                nearestVillageDistMeters: 85.0f,
                placementMode: "openworld");

            Assert.DoesNotContain("\n", wardBlockedLine);
            Assert.Contains("Black Forest", wardBlockedLine);
            Assert.Contains("Y=44m", wardBlockedLine);
            Assert.Contains("Ward Nearby (<150m)", wardBlockedLine);
            Assert.Contains("DraugrVillage (85m)", wardBlockedLine);
            Assert.Contains("Mode: OpenWorld", wardBlockedLine);

            string noVillageLine = TttGroundedSiteLocator.FormatLiveVenueReadinessLine(
                biomeName: "<color=#FF0000>Ocean\nInject</color>",
                elevationY: float.NaN,
                wardClear: true,
                nearestVillageName: "",
                nearestVillageDistMeters: -1f,
                placementMode: "SkyPlatform");

            Assert.DoesNotContain("\n", noVillageLine);
            Assert.DoesNotContain("<color", noVillageLine);
            Assert.Contains("OceanInject", noVillageLine);
            Assert.Contains("Y=?m", noVillageLine);
            Assert.Contains("Nearest Village: None", noVillageLine);
            Assert.Contains("Mode: SkyPlatform", noVillageLine);
        }

        [Fact]
        public void FormatNewcomerRoleCue_CoversEveryTttRoleWithSingleLineObjectiveAndKeybindCue()
        {
            foreach (TttRole role in Enum.GetValues(typeof(TttRole)))
            {
                string cue = TttHudOverlay.FormatNewcomerRoleCue(role);
                Assert.False(string.IsNullOrWhiteSpace(cue), $"Role {role} returned empty cue.");
                Assert.DoesNotContain("\n", cue);
                Assert.DoesNotContain("\r", cue);
                Assert.Contains("—", cue);
                Assert.Contains("[", cue);
            }

            string traitorCue = TttHudOverlay.FormatNewcomerRoleCue(TttRole.Traitor);
            Assert.Contains("TRAITOR", traitorCue);
            Assert.Contains("[M] Armory", traitorCue);
            Assert.Contains("[B]", traitorCue);
            Assert.Contains("sabotage", traitorCue, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("village", traitorCue, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("/ttt_fog", traitorCue);
            Assert.DoesNotContain("Eliminate all Innocents", traitorCue);

            string detectiveCue = TttHudOverlay.FormatNewcomerRoleCue(TttRole.Detective);
            Assert.Contains("DETECTIVE", detectiveCue);
            Assert.Contains("[E]", detectiveCue);
            Assert.Contains("[M] Armory", detectiveCue);
            Assert.Contains("[Z]", detectiveCue);

            string innocentCue = TttHudOverlay.FormatNewcomerRoleCue(TttRole.Innocent);
            Assert.Contains("INNOCENT", innocentCue);
            Assert.Contains("[E]", innocentCue);
            Assert.Contains("[Z]", innocentCue);

            string jesterCue = TttHudOverlay.FormatNewcomerRoleCue(TttRole.Jester);
            Assert.Contains("JESTER", jesterCue);
            Assert.Contains("0 damage", jesterCue);

            string jackalCue = TttHudOverlay.FormatNewcomerRoleCue(TttRole.Jackal);
            Assert.Contains("JACKAL", jackalCue);
            Assert.Contains("[M] Armory", jackalCue);

            string spectatorCue = TttHudOverlay.FormatNewcomerRoleCue(TttRole.None);
            Assert.Contains("SPECTATOR", spectatorCue);
            Assert.Contains("[F1]", spectatorCue);

            // Round 11 Heraldic Role Plaque & unified [M] Armory copy checks
            Assert.True(TttHudOverlay.ShouldShowNewcomerCue(TttRole.Traitor, TttGameMode.ClassicTtt));
            Assert.Equal(
                "You are the lone Traitor — strike from the shadows and leave no witnesses.",
                TttHudOverlay.BuildRoleBannerSubtitle(TttRole.Traitor, hasGlitchWarning: false, TttGameMode.ClassicTtt));
            Assert.Equal(
                "[M] Armory  |  [B] Disguiser  |  [Y] Team Radio  |  [Z] Callouts  |  [F1] Guide",
                TttTextSanitizer.StripRichTextTags(
                    TttHudOverlay.BuildRoleBannerHotkeys(TttRole.Traitor, TttGameMode.ClassicTtt)));
            Assert.Contains("#FF645C", TttHudOverlay.FormatRoleBadge(isDead: false, TttRole.Traitor, TttGameMode.ClassicTtt));
            Assert.InRange(
                TttHudOverlay.SrgbChannelToImGuiLinear(TttHudOverlay.RolePlaqueCharredOakFillColor.r),
                0.004f,
                0.015f);
            Assert.Equal(200f / 255f, TttHudOverlay.RolePlaqueBronzeFrameColor.r, precision: 3);
            Assert.Equal(155f / 255f, TttHudOverlay.RolePlaqueBronzeFrameColor.g, precision: 3);
            Assert.Equal(76f / 255f, TttHudOverlay.RolePlaqueBronzeFrameColor.b, precision: 3);
        }

        [Fact]
        public void GroundedArenaBuildSupport_AndFreezeImmunity_ProtectMidBuildAndActiveRounds()
        {
            // During grounded arena build (_isBuildingArena), WearNTear support MUST be protected even before session activates
            Assert.True(SkyArenaManager.ShouldProtectWearNTearSupportCore(
                isBuildingArena: true,
                isTttSessionActive: false,
                isArenaPiece: false,
                isSkyEditPiece: false,
                isInsideActiveArenaBounds: false));

            // During active match, tagged arena pieces, sky edit pieces, and pieces inside active arena bounds are protected
            Assert.True(SkyArenaManager.ShouldProtectWearNTearSupportCore(
                isBuildingArena: false,
                isTttSessionActive: true,
                isArenaPiece: true,
                isSkyEditPiece: false,
                isInsideActiveArenaBounds: false));
            Assert.True(SkyArenaManager.ShouldProtectWearNTearSupportCore(
                isBuildingArena: false,
                isTttSessionActive: true,
                isArenaPiece: false,
                isSkyEditPiece: false,
                isInsideActiveArenaBounds: true));

            // Dormant survival worlds outside arena build must NOT suppress WearNTear support
            Assert.False(SkyArenaManager.ShouldProtectWearNTearSupportCore(
                isBuildingArena: false,
                isTttSessionActive: false,
                isArenaPiece: true,
                isSkyEditPiece: false,
                isInsideActiveArenaBounds: true));

            // Freezing & Cold status immunity during active TTT rounds
            Assert.True(GroundedWorldProtectionPatches.IsBlockedWeatherStatusName("Freezing"));
            Assert.True(GroundedWorldProtectionPatches.IsBlockedWeatherStatusName("Cold"));
            Assert.True(GroundedWorldProtectionPatches.IsBlockedWeatherStatusName("freezing"));
            Assert.False(GroundedWorldProtectionPatches.IsBlockedWeatherStatusName("Rested"));
            Assert.False(GroundedWorldProtectionPatches.IsBlockedWeatherStatusName("Poison"));
            Assert.False(GroundedWorldProtectionPatches.IsBlockedWeatherStatusName(null));

            Assert.True(GroundedWorldProtectionPatches.ShouldBlockWeatherStatusEffectCore(
                isTttSessionActive: true,
                isRestoringSurvivalSnapshot: false,
                isPlayerCharacter: true,
                isBlockedWeatherStatus: true));

            // Survival restore, dormant mode, non-player creatures, or non-weather statuses are never blocked
            Assert.False(GroundedWorldProtectionPatches.ShouldBlockWeatherStatusEffectCore(
                isTttSessionActive: true,
                isRestoringSurvivalSnapshot: true,
                isPlayerCharacter: true,
                isBlockedWeatherStatus: true));
            Assert.False(GroundedWorldProtectionPatches.ShouldBlockWeatherStatusEffectCore(
                isTttSessionActive: false,
                isRestoringSurvivalSnapshot: false,
                isPlayerCharacter: true,
                isBlockedWeatherStatus: true));
            Assert.False(GroundedWorldProtectionPatches.ShouldBlockWeatherStatusEffectCore(
                isTttSessionActive: true,
                isRestoringSurvivalSnapshot: false,
                isPlayerCharacter: false,
                isBlockedWeatherStatus: true));
        }
    }
}
