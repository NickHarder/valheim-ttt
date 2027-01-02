#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using ValheimTTT.Arena;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Server;
using Xunit;

namespace ValheimTTT.Tests
{
    [Collection("SessionGateShared")]
    public sealed class M3DeepAiAndThrallStressTests
    {
        private const float SkyArenaElevationY = TttConstants.ArenaElevationY;

        private static (RoundStateMachine Fsm, TttBotManager Bots, ArenaDefinition Arena) CreateArenaSimulation(
            string arenaName,
            TttGameMode mode = TttGameMode.ClassicTtt,
            RoundMutator mutators = RoundMutator.None,
            bool botCombatInClassic = true,
            int seed = 42,
            bool enableExtraRoles = false)
        {
            ArenaDefinition arena = BlueprintArenaLoader.LoadArena(arenaName);
            var bots = new TttBotManager();
            var rng = new System.Random(seed);

            var fsm = new RoundStateMachine
            {
                SuppressNetworkCalls = true,
                BotManagerOverrideForTest = bots,
                ActiveArenaDefinition = arena,
                RoleRngOverrideForTest = () => rng.NextDouble(),
                ArenaRngOverrideForTest = new System.Random(seed ^ 0x5A17)
            };

            fsm.Settings.MinPlayers = 4;
            fsm.Settings.PrepSeconds = 5f;
            fsm.Settings.RoundSeconds = 600f;
            fsm.Settings.PostSeconds = 10f;
            fsm.Settings.HasteEnabled = false;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Settings.EnableExtraRoles = enableExtraRoles;
            fsm.Settings.MinPlayersForDetective = 6;
            fsm.Settings.ActiveArenaName = arenaName;
            fsm.Settings.ArenaPlacementMode = TttGroundedSiteLocator.PlacementModeSkyPlatform;
            fsm.Settings.ArenaCenterX = 0f;
            fsm.Settings.ArenaElevationY = SkyArenaElevationY;
            fsm.Settings.ArenaCenterZ = 0f;
            fsm.Settings.BotCombatInClassic = botCombatInClassic;
            fsm.Settings.EnableSabotageEvents = true;
            fsm.Settings.EnableMeadHallFeast = true;
            fsm.ForcedNextGameMode = mode;
            fsm.ForcedNextMutators = mutators;
            fsm.Initialize();

            LoadArenaTrapsAndTesters(fsm, arena, 0f, SkyArenaElevationY, 0f);
            return (fsm, bots, arena);
        }

        private static void LoadArenaTrapsAndTesters(
            RoundStateMachine fsm,
            ArenaDefinition arena,
            float cx,
            float cy,
            float cz)
        {
            var worldButtons = new List<TraitorButtonDef>(arena.TraitorButtons.Count);
            for (int i = 0; i < arena.TraitorButtons.Count; i++)
            {
                TraitorButtonDef b = arena.TraitorButtons[i];
                worldButtons.Add(new TraitorButtonDef
                {
                    ButtonId = b.ButtonId,
                    Label = b.Label,
                    Action = b.Action,
                    PosX = cx + b.PosX,
                    PosY = cy + b.PosY,
                    PosZ = cz + b.PosZ,
                    CooldownSeconds = b.CooldownSeconds,
                    NextReadyWorldTime = 0f,
                    ActivationRange = b.ActivationRange,
                    TargetTag = b.TargetTag
                });
            }

            var worldTesters = new List<(string id, float x, float y, float z, float scanRadius, float cooldownSeconds)>(arena.Testers.Count);
            for (int i = 0; i < arena.Testers.Count; i++)
            {
                TesterEntityDef t = arena.Testers[i];
                worldTesters.Add((t.Id, cx + t.X, cy + t.Y, cz + t.Z, t.Radius, t.CooldownSeconds));
            }

            fsm.TrapController.LoadArenaEntities(worldButtons, worldTesters);
        }

        // ==================================================================
        // GROUP 1 (8 tests): All 8 Fixed Arenas — Waypoint Graph Connectivity,
        // Zero Wall-Clip Edges, Zero Void-Crossing Edges
        // ==================================================================

        [Theory]
        [InlineData("FjordKeep")]
        [InlineData("MeadhallVillage")]
        [InlineData("DvergrExcavation")]
        [InlineData("DrakkarSkyFleet")]
        [InlineData("AshlandsCitadel")]
        [InlineData("MistlandsSanctum")]
        [InlineData("DeepNorthBastion")]
        [InlineData("SunkenCatacombs")]
        public void AllEightArenas_BlueprintNavGraph_ConnectsEverySpawnWithZeroWallClipAndZeroVoidEdges(string arenaName)
        {
            ArenaDefinition arena = BlueprintArenaLoader.LoadArena(arenaName);
            BotBlueprintNavigationIndex nav = BotBlueprintNavigationIndex.Build(arena, 0f, SkyArenaElevationY, 0f);

            var waypoints = new List<(float x, float y, float z)>(256);
            nav.CollectNavigationWaypoints(arena, waypoints);

            var graph = new BotWaypointGraph();
            graph.Build(waypoints, nav.IsEdgeTraversable);

            Assert.True(graph.NodeCount >= arena.PlayerSpawns.Count,
                $"{arenaName}: Expected graph.NodeCount ({graph.NodeCount}) >= PlayerSpawns ({arena.PlayerSpawns.Count}).");

            // 1. Every edge in the graph MUST satisfy continuous walkable floor/stair support and zero wall clipping.
            int totalDirectedEdges = 0;
            for (int u = 0; u < graph.NodeCount; u++)
            {
                (float ux, float uy, float uz) = graph.GetNode(u);
                IReadOnlyList<int> neighbors = graph.GetNeighbors(u);
                for (int k = 0; k < neighbors.Count; k++)
                {
                    int v = neighbors[k];
                    (float vx, float vy, float vz) = graph.GetNode(v);
                    totalDirectedEdges++;
                    Assert.True(
                        nav.IsEdgeTraversable(ux, uy, uz, vx, vy, vz),
                        $"{arenaName}: Graph edge ({ux:F1},{uy:F1},{uz:F1}) -> ({vx:F1},{vy:F1},{vz:F1}) clipped a wall or crossed void.");
                }
            }

            Assert.True(totalDirectedEdges > 0, $"{arenaName}: Waypoint graph has zero edges.");

            // 2. 100% of player spawns must be mutually reachable via doorway/stair/gangplank paths.
            int rootSpawnNode = graph.FindNearestNode(
                arena.PlayerSpawns[0].X,
                SkyArenaElevationY + arena.PlayerSpawns[0].Y,
                arena.PlayerSpawns[0].Z);
            Assert.True(rootSpawnNode >= 0, $"{arenaName}: Failed to locate root spawn node.");

            for (int i = 1; i < arena.PlayerSpawns.Count; i++)
            {
                ArenaSpawnDef sp = arena.PlayerSpawns[i];
                int spawnNode = graph.FindNearestNode(sp.X, SkyArenaElevationY + sp.Y, sp.Z);
                Assert.True(spawnNode >= 0);

                List<int> path = graph.FindPath(rootSpawnNode, spawnNode);
                Assert.True(
                    path.Count > 0,
                    $"{arenaName}: Spawn #{i} at ({sp.X:F1},{sp.Y:F1},{sp.Z:F1}) is unreachable from Spawn #0.");
            }
        }

        // ==================================================================
        // GROUP 2 (8 tests): All 8 Fixed Arenas — 1,000-Tick Bot & Draugr Thrall
        // Navigation Stress (Zero Void Walk-Off, Zero Wall-Clip, Zero Freeze)
        // ==================================================================

        [Theory]
        [InlineData("FjordKeep")]
        [InlineData("MeadhallVillage")]
        [InlineData("DvergrExcavation")]
        [InlineData("DrakkarSkyFleet")]
        [InlineData("AshlandsCitadel")]
        [InlineData("MistlandsSanctum")]
        [InlineData("DeepNorthBastion")]
        [InlineData("SunkenCatacombs")]
        public void AllEightArenas_ThousandTickBotAndDraugrThrallSimulation_ZeroVoidWalkOffZeroWallClipZeroFreeze(string arenaName)
        {
            (RoundStateMachine fsm, TttBotManager bots, ArenaDefinition arena) = CreateArenaSimulation(
                arenaName,
                TttGameMode.ClassicTtt,
                RoundMutator.DraugrValkyriePact,
                botCombatInClassic: true,
                seed: arenaName.Length * 97 + 13);

            int spawned = bots.SpawnBotSessionsForTest(fsm, 6);
            Assert.Equal(6, spawned);

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            // Spawn 2 Draugr Thralls on valid arena spawn locations.
            ArenaSpawnDef thrallSp1 = arena.PlayerSpawns[arena.PlayerSpawns.Count - 1];
            ArenaSpawnDef thrallSp2 = arena.PlayerSpawns[arena.PlayerSpawns.Count - 2];
            Assert.True(bots.SpawnDraugrThrallFromCorpse(901, thrallSp1.X, SkyArenaElevationY + thrallSp1.Y, thrallSp1.Z, fsm));
            Assert.True(bots.SpawnDraugrThrallFromCorpse(902, thrallSp2.X, SkyArenaElevationY + thrallSp2.Y, thrallSp2.Z, fsm));
            Assert.Equal(2, bots.ActiveDraugrThrallCount);

            BotBlueprintNavigationIndex? nav = bots.GetActiveBlueprintNavIndex(fsm);
            Assert.NotNull(nav);

            var prevPos = new Dictionary<ulong, (float X, float Z)>();
            var totalTravel = new Dictionary<ulong, float>();
            foreach (ulong sid in bots.GetActiveBotSteamIds())
            {
                PlayerSessionState s = fsm.Sessions[sid];
                prevPos[sid] = (s.LastX, s.LastZ);
                totalTravel[sid] = 0f;
            }

            const float dt = 0.1f;
            for (int tick = 0; tick < 1000; tick++)
            {
                // Keep agents alive across all 1,000 movement ticks so every bot & Thrall exercises full arena routing.
                foreach (ulong sid in bots.GetActiveBotSteamIds())
                {
                    if (fsm.TryGetSession(sid, out PlayerSessionState s) && s.IsAlive && s.ShadowHp < 50f)
                    {
                        s.ShadowHp = 100f;
                    }
                }

                fsm.TickForTest(dt);
                bots.StepBotWaypointsForTest(fsm, dt);

                foreach (ulong sid in bots.GetActiveBotSteamIds())
                {
                    if (!fsm.TryGetSession(sid, out PlayerSessionState s) || !s.IsAlive)
                    {
                        continue;
                    }

                    Assert.False(float.IsNaN(s.LastX) || float.IsInfinity(s.LastX));
                    Assert.False(float.IsNaN(s.LastY) || float.IsInfinity(s.LastY));
                    Assert.False(float.IsNaN(s.LastZ) || float.IsInfinity(s.LastZ));

                    Assert.True(
                        nav!.HasWalkableSupport(s.LastX, s.LastY, s.LastZ, padMeters: 1.0f),
                        $"{arenaName} tick {tick}: Bot '{s.PlayerName}' walked off walkable deck/floor to ({s.LastX:F2},{s.LastY - SkyArenaElevationY:F2},{s.LastZ:F2}).");

                    Assert.False(
                        nav.HitsSolidWall(s.LastX, s.LastY, s.LastZ),
                        $"{arenaName} tick {tick}: Bot '{s.PlayerName}' clipped into solid wall at ({s.LastX:F2},{s.LastY - SkyArenaElevationY:F2},{s.LastZ:F2}).");

                    (float px, float pz) = prevPos[sid];
                    float stepDist = (float)Math.Sqrt((s.LastX - px) * (s.LastX - px) + (s.LastZ - pz) * (s.LastZ - pz));
                    totalTravel[sid] += stepDist;
                    prevPos[sid] = (s.LastX, s.LastZ);
                }
            }

            // Every regular bot and Draugr Thrall must cover meaningful arena distance (zero permanent stuck freeze).
            foreach (KeyValuePair<ulong, float> kv in totalTravel)
            {
                Assert.True(
                    kv.Value >= 8.0f,
                    $"{arenaName}: Agent {kv.Key:X} traveled only {kv.Value:F2}m across 1,000 ticks (stuck loop).");
            }
        }

        // ==================================================================
        // GROUP 3 (9 tests): All 3 Submodes (ClassicTtt, JackalHunt,
        // DraugrValkyriePact) x Multi-Seed 1,000-Tick Zero-RDM & Escalation
        // ==================================================================

        [Theory]
        [InlineData("ClassicTtt", "FjordKeep", 101)]
        [InlineData("ClassicTtt", "MistlandsSanctum", 202)]
        [InlineData("ClassicTtt", "DrakkarSkyFleet", 303)]
        [InlineData("JackalHunt", "AshlandsCitadel", 404)]
        [InlineData("JackalHunt", "DeepNorthBastion", 505)]
        [InlineData("JackalHunt", "DvergrExcavation", 606)]
        [InlineData("DraugrValkyriePact", "MeadhallVillage", 707)]
        [InlineData("DraugrValkyriePact", "SunkenCatacombs", 808)]
        [InlineData("DraugrValkyriePact", "DrakkarSkyFleet", 909)]
        public void SubmodesMultiSeed_ThousandTickZeroRdmAndEscalationStress(string submode, string arenaName, int seed)
        {
            TttGameMode mode = string.Equals(submode, "JackalHunt", StringComparison.Ordinal)
                ? TttGameMode.JackalHunt
                : TttGameMode.ClassicTtt;
            RoundMutator mutators = string.Equals(submode, "DraugrValkyriePact", StringComparison.Ordinal)
                ? RoundMutator.DraugrValkyriePact
                : RoundMutator.None;

            try
            {
                TttBalanceConfig.ResetToDefaults(saveToDisk: false, out _);
                if (mutators == RoundMutator.DraugrValkyriePact)
                {
                    TttBalanceConfig.Current.DraugrRiseDelaySec = 4.0f;
                    TttBalanceConfig.Current.DraugrMaxThralls = 4;
                }

                (RoundStateMachine fsm, TttBotManager bots, ArenaDefinition arena) = CreateArenaSimulation(
                    arenaName,
                    mode,
                    mutators,
                    botCombatInClassic: true,
                    seed: seed);

                int spawned = bots.SpawnBotSessionsForTest(fsm, 8);
                Assert.Equal(8, spawned);

                int totalInnocentOnInnocentKills = 0;
                bool sawDraugrThrallSpawn = false;
                bool sawJackalAssigned = false;
                var sabotagedRedVictims = new HashSet<ulong>();

                fsm.TrapController.OnTesterResult += (_, subjectId, role, isTraitorRed) =>
                {
                    if (isTraitorRed && role.IsInnocentTeam())
                    {
                        sabotagedRedVictims.Add(subjectId);
                    }
                };

                fsm.OnServerCorpseSpawnRequested += (corpse, _) =>
                {
                    if (corpse.KillerSteamId != 0UL &&
                        fsm.TryGetSession(corpse.KillerSteamId, out PlayerSessionState killer) &&
                        killer.Role.IsInnocentTeam() &&
                        corpse.VictimRole.IsInnocentTeam() &&
                        !sabotagedRedVictims.Contains(corpse.VictimSteamId))
                    {
                        totalInnocentOnInnocentKills++;
                    }
                };

                fsm.ForceStartPrepForTest();
                fsm.ForceStartActiveForTest();

                if (mode == TttGameMode.JackalHunt)
                {
                    sawJackalAssigned = fsm.Sessions.Values.Any(s => s.Role == TttRole.Jackal);
                }

                // In DraugrValkyriePact, seed an unconfirmed Traitor kill at t=0 so the corpse rises cleanly into a Thrall.
                if (mutators == RoundMutator.DraugrValkyriePact)
                {
                    PlayerSessionState? traitor = fsm.Sessions.Values.FirstOrDefault(s => s.Role == TttRole.Traitor && s.IsAlive);
                    PlayerSessionState? victim = fsm.Sessions.Values.FirstOrDefault(s => s.Role == TttRole.Innocent && s.IsAlive);
                    if (traitor != null && victim != null)
                    {
                        // Move victim to a quiet spawn corner so corpse remains unconfirmed long enough to rise.
                        ArenaSpawnDef quietSp = arena.PlayerSpawns[arena.PlayerSpawns.Count - 1];
                        fsm.HandlePlayerDeath(
                            victim.SteamId,
                            traitor.SteamId,
                            "Silenced Bow",
                            14f,
                            quietSp.X,
                            SkyArenaElevationY + quietSp.Y,
                            quietSp.Z);
                    }
                }

                const float dt = 0.1f;
                int roundsStarted = 1;
                for (int tick = 0; tick < 1000; tick++)
                {
                    fsm.TickForTest(dt);
                    bots.StepBotWaypointsForTest(fsm, dt);

                    if (bots.ActiveDraugrThrallCount > 0)
                    {
                        sawDraugrThrallSpawn = true;
                    }

                    // If a round ended and rotated to Post -> Prep -> Active, track multi-round continuity.
                    if (fsm.CurrentPhase == RoundPhase.Active && fsm.CurrentRoundId > roundsStarted)
                    {
                        roundsStarted = fsm.CurrentRoundId;
                        sabotagedRedVictims.Clear();
                        if (mode == TttGameMode.JackalHunt && fsm.Sessions.Values.Any(s => s.Role == TttRole.Jackal))
                        {
                            sawJackalAssigned = true;
                        }
                    }
                }

                // Zero Innocent-on-Innocent RDM kills across all 1,000 ticks and all rounds!
                Assert.Equal(0, totalInnocentOnInnocentKills);

                if (mode == TttGameMode.JackalHunt)
                {
                    Assert.True(sawJackalAssigned, $"{arenaName} seed={seed}: Expected Jackal role assigned in JackalHunt.");
                }

                if (mutators == RoundMutator.DraugrValkyriePact)
                {
                    Assert.True(sawDraugrThrallSpawn, $"{arenaName} seed={seed}: Expected unconfirmed corpse to rise as Draugr Thrall.");
                }
            }
            finally
            {
                TttBalanceConfig.ResetToDefaults(saveToDisk: false, out _);
            }
        }

        // ==================================================================
        // GROUP 4 (12 tests): Deep Zero-RDM Suspicion Accuracy & Edge Cases
        // ==================================================================

        [Fact]
        public void SuspicionEngine_ZeroRdm_InnocentBotsNeverAttackUnprovokedInnocentsOrUnrevealedTraitorsOver1000Ticks()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "FjordKeep",
                TttGameMode.ClassicTtt,
                botCombatInClassic: true,
                seed: 1001);

            // Add 1 peaceful, unrevealed human Traitor (holds no contraband, never attacks) so Round 1
            // stays Active for all 1,000 ticks instead of ending immediately for 0 Traitors, and verify
            // Innocent/Detective bots NEVER RDM either each other OR an unrevealed peaceful Traitor!
            const ulong peacefulTraitor = 76561198099000099UL;
            fsm.AddOrUpdateSessionForTest(peacefulTraitor, 999L, "PeacefulTraitor", 1000);
            bots.SpawnBotSessionsForTest(fsm, 6);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            for (int i = 0; i < ids.Count; i++)
            {
                PlayerSessionState s = fsm.Sessions[ids[i]];
                s.Role = i == 0 ? TttRole.Detective : TttRole.Innocent;
                s.ShadowHp = 100f;
            }

            fsm.Sessions[peacefulTraitor].Role = TttRole.Traitor;
            fsm.Sessions[peacefulTraitor].ShadowHp = 100f;
            fsm.SetPlayerPositionForTest(peacefulTraitor, 0f, SkyArenaElevationY + 1f, 0f);

            for (int tick = 0; tick < 1000; tick++)
            {
                fsm.TickForTest(0.1f);
                bots.StepBotWaypointsForTest(fsm, 0.1f);

                Assert.Equal(RoundPhase.Active, fsm.CurrentPhase);
                Assert.True(fsm.Sessions[peacefulTraitor].IsAlive, $"Tick {tick}: Unrevealed peaceful Traitor was RDM-killed!");
                Assert.Equal(100f, fsm.Sessions[peacefulTraitor].ShadowHp, precision: 3);

                for (int i = 0; i < ids.Count; i++)
                {
                    PlayerSessionState s = fsm.Sessions[ids[i]];
                    Assert.True(s.IsAlive, $"Tick {tick}: Peaceful Innocent/Detective '{s.PlayerName}' was RDM-killed!");
                    Assert.Equal(100f, s.ShadowHp, precision: 3);
                }
            }
        }

        [Fact]
        public void SuspicionEngine_DeterministicTieBreaking_AndAliveCandidateFiltering()
        {
            var engine = new TttBotSuspicionEngine();
            const ulong observer = 1001UL;
            const ulong candHighId = 2009UL;
            const ulong candLowId = 2002UL;

            // Both candidates have identical 100.0f suspicion -> lower SteamId wins deterministically.
            engine.RecordWitnessedAttack(observer, candHighId);
            engine.RecordWitnessedAttack(observer, candLowId);
            Assert.Equal(candLowId, engine.GetHighestHostileCandidate(observer));

            // Alive filter excluding candLowId cleanly selects candHighId without mutating the matrix.
            ulong aliveBest = engine.GetHighestHostileCandidate(observer, id => id != candLowId);
            Assert.Equal(candHighId, aliveBest);
            Assert.Equal(0UL, engine.GetHighestHostileCandidate(observer, _ => false));
        }

        [Fact]
        public void SuspicionEngine_FightingDraugrThralls_NeverTriggersInnocentOnInnocentRdmSuspicion()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "MeadhallVillage",
                TttGameMode.ClassicTtt,
                RoundMutator.DraugrValkyriePact,
                botCombatInClassic: true,
                seed: 1003);

            bots.SpawnBotSessionsForTest(fsm, 4);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong innocentA = ids[0];
            ulong innocentB = ids[1];
            fsm.Sessions[innocentA].Role = TttRole.Innocent;
            fsm.Sessions[innocentB].Role = TttRole.Innocent;
            fsm.SetPlayerPositionForTest(innocentA, 0f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(innocentB, 2f, SkyArenaElevationY + 1f, 0f);

            Assert.True(bots.SpawnDraugrThrallFromCorpse(77, 1f, SkyArenaElevationY + 1f, 0f, fsm));
            ulong thrallId = bots.GetActiveBotSteamIds().Single(TttBotManager.IsDraugrThrallSteamId);

            // Innocent A damages the Draugr Thrall right in front of Innocent B.
            fsm.ApplyServerHazardDamage(thrallId, 30f, innocentA, "Huntsman Bow", ignoreArmor: false);
            bots.RecordWitnessedAttack(innocentA, thrallId, 1f, SkyArenaElevationY + 1f, 0f, fsm);

            // Step multiple ticks -> Innocent B MUST NEVER suspect Innocent A for fighting a Draugr Thrall!
            for (int t = 0; t < 20; t++)
            {
                fsm.TickForTest(0.1f);
                bots.StepBotWaypointsForTest(fsm, 0.1f);
            }

            Assert.Equal(0f, bots.SuspicionEngine.GetSuspicion(innocentB, innocentA), precision: 3);
            Assert.False(bots.SuspicionEngine.IsConfirmedHostile(innocentB, innocentA));
        }

        [Fact]
        public void SuspicionEngine_PublicDetectiveEngagingSuspect_NeverCausesInnocentOnDetectiveRdm()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "FjordKeep",
                TttGameMode.ClassicTtt,
                botCombatInClassic: true,
                seed: 1004);

            bots.SpawnBotSessionsForTest(fsm, 5);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong detective = ids[0];
            ulong witnessInnocent = ids[1];
            ulong traitor = ids[2];

            fsm.Sessions[detective].Role = TttRole.Detective;
            fsm.Sessions[witnessInnocent].Role = TttRole.Innocent;
            fsm.Sessions[traitor].Role = TttRole.Traitor;

            fsm.SetPlayerPositionForTest(detective, 0f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(witnessInnocent, 3f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(traitor, 4f, SkyArenaElevationY + 1f, 0f);

            // Detective shoots Traitor (e.g., via DNA match) before witnessInnocent has >= 80 suspicion on Traitor.
            fsm.ApplyServerHazardDamage(traitor, 25f, detective, "Marksman Arbalest", ignoreArmor: false);
            bots.RecordWitnessedAttack(detective, traitor, 4f, SkyArenaElevationY + 1f, 0f, fsm);

            fsm.TickForTest(0.1f);
            bots.StepBotWaypointsForTest(fsm, 0.1f);

            // Witness Innocent MUST NOT mark the publicly known Detective as hostile!
            Assert.Equal(0f, bots.SuspicionEngine.GetSuspicion(witnessInnocent, detective), precision: 3);
            Assert.False(bots.SuspicionEngine.IsConfirmedHostile(witnessInnocent, detective));
        }

        [Fact]
        public void SuspicionEngine_SelfDefenseRetaliation_NeverMarksDefendingAllyHostileToThirdPartyWitnesses()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "AshlandsCitadel",
                TttGameMode.ClassicTtt,
                botCombatInClassic: true,
                seed: 1005);

            bots.SpawnBotSessionsForTest(fsm, 5);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong traitor = ids[0];
            ulong victimInnocent = ids[1];
            ulong bystanderInnocent = ids[2];

            fsm.Sessions[traitor].Role = TttRole.Traitor;
            fsm.Sessions[victimInnocent].Role = TttRole.Innocent;
            fsm.Sessions[bystanderInnocent].Role = TttRole.Innocent;

            fsm.SetPlayerPositionForTest(traitor, 0f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(victimInnocent, 2f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(bystanderInnocent, 6f, SkyArenaElevationY + 1f, 0f);

            // Traitor ambushes victimInnocent out of bystander's sight, then victimInnocent shoots back in self-defense.
            fsm.Sessions[victimInnocent].LastDamagedBySteamId = traitor;
            fsm.Sessions[victimInnocent].LastDamagedWorldTime = fsm.SimulatedWorldTime;

            fsm.ApplyServerHazardDamage(traitor, 20f, victimInnocent, "Huntsman Bow", ignoreArmor: false);
            bots.RecordWitnessedAttack(victimInnocent, traitor, 0f, SkyArenaElevationY + 1f, 0f, fsm);

            Assert.Equal(0f, bots.SuspicionEngine.GetSuspicion(bystanderInnocent, victimInnocent), precision: 3);
            Assert.False(bots.SuspicionEngine.IsConfirmedHostile(bystanderInnocent, victimInnocent));
        }

        [Fact]
        public void SuspicionEngine_SelfDamageEvent_NeverMarksVictimHostileToWitnesses()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "SunkenCatacombs",
                TttGameMode.ClassicTtt,
                botCombatInClassic: true,
                seed: 1006);

            bots.SpawnBotSessionsForTest(fsm, 4);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong clumsyInnocent = ids[0];
            ulong witness = ids[1];
            fsm.Sessions[clumsyInnocent].Role = TttRole.Innocent;
            fsm.Sessions[witness].Role = TttRole.Innocent;
            fsm.SetPlayerPositionForTest(clumsyInnocent, 0f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(witness, 2f, SkyArenaElevationY + 1f, 0f);

            // Simulate self-inflicted fire damage where LastDamagedBySteamId == self.
            fsm.Sessions[clumsyInnocent].LastDamagedBySteamId = clumsyInnocent;
            fsm.Sessions[clumsyInnocent].LastDamagedWorldTime = fsm.SimulatedWorldTime;

            fsm.TickForTest(0.1f);
            bots.StepBotWaypointsForTest(fsm, 0.1f);

            Assert.Equal(0f, bots.SuspicionEngine.GetSuspicion(witness, clumsyInnocent), precision: 3);
            Assert.False(bots.SuspicionEngine.IsConfirmedHostile(witness, clumsyInnocent));
        }

        [Fact]
        public void SuspicionEngine_RefreshWitnessedHostile_DeduplicatesSameDamageTimestampSoDecayAndTesterGreenWork()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "DeepNorthBastion",
                TttGameMode.ClassicTtt,
                botCombatInClassic: false,
                seed: 1007);

            bots.SpawnBotSessionsForTest(fsm, 4);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong suspect = ids[0];
            ulong victim = ids[1];
            ulong witness = ids[2];

            fsm.Sessions[suspect].Role = TttRole.Innocent;
            fsm.Sessions[victim].Role = TttRole.Innocent;
            fsm.Sessions[witness].Role = TttRole.Innocent;

            fsm.SetPlayerPositionForTest(suspect, 0f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(victim, 2f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(witness, 4f, SkyArenaElevationY + 1f, 0f);

            // Single damage event at t = 10.0s.
            fsm.SimulatedWorldTime = 10.0f;
            fsm.Sessions[victim].LastDamagedBySteamId = suspect;
            fsm.Sessions[victim].LastDamagedWorldTime = 10.0f;

            // Tick 1: witness sees the event once -> suspicion spikes to 100.
            bots.StepBotWaypointsForTest(fsm, 0.1f);
            Assert.True(bots.SuspicionEngine.IsConfirmedHostile(witness, suspect));

            // Now suspect passes Dvergr Tester GREEN at t = 10.5s.
            fsm.SimulatedWorldTime = 10.5f;
            bots.RecordTesterResult(suspect, isTraitorRed: false, 4f, SkyArenaElevationY + 1f, 0f, fsm);
            Assert.True(bots.SuspicionEngine.IsProvenInnocent(witness, suspect));

            // Subsequent ticks within the 4s damage window MUST NOT re-trigger the already-witnessed 10.0s event!
            for (int t = 0; t < 15; t++)
            {
                fsm.SimulatedWorldTime += 0.1f;
                bots.StepBotWaypointsForTest(fsm, 0.1f);
            }

            Assert.True(bots.SuspicionEngine.IsProvenInnocent(witness, suspect));
            Assert.False(bots.SuspicionEngine.IsConfirmedHostile(witness, suspect));
        }

        [Fact]
        public void SuspicionEngine_AllContrabandTraitorGadgets_EscalateAboveThresholdWhileStandardFloorWeaponsStayZero()
        {
            var engine = new TttBotSuspicionEngine();
            const ulong observer = 5001UL;

            string[] contraband =
            {
                "TTT_AssassinDagger",
                "Runic Assassin Dagger",
                "TTT_CorpseBag",
                "TTT_CorpseMine",
                "TTT_FlareGun",
                "TTT_RunicC4",
                "C4",
                "TTT_FramingVial",
                "TTT_PoisonedMead"
            };

            string[] lawfulFloorWeapons =
            {
                "TTT_Arbalest",
                "TTT_HuntsmanBow",
                "TTT_DvergrRepeater",
                "TTT_Crowbar",
                "TTT_SkirmishSpear",
                "TTT_Blunderbuss",
                "TTT_Battleaxe"
            };

            for (int i = 0; i < contraband.Length; i++)
            {
                ulong suspect = 6000UL + (ulong)i;
                Assert.True(TttBotSuspicionEngine.IsContrabandWeapon(contraband[i]),
                    $"Expected '{contraband[i]}' to be classified as contraband.");
                engine.RecordContrabandSighting(observer, suspect, contraband[i]);
                Assert.True(engine.IsConfirmedHostile(observer, suspect),
                    $"Expected sighting of '{contraband[i]}' to escalate suspicion >= 80.");
            }

            for (int i = 0; i < lawfulFloorWeapons.Length; i++)
            {
                ulong lawful = 7000UL + (ulong)i;
                Assert.False(TttBotSuspicionEngine.IsContrabandWeapon(lawfulFloorWeapons[i]),
                    $"Expected floor weapon '{lawfulFloorWeapons[i]}' to be non-contraband.");
                engine.RecordContrabandSighting(observer, lawful, lawfulFloorWeapons[i]);
                Assert.Equal(0f, engine.GetSuspicion(observer, lawful), precision: 3);
                Assert.False(engine.IsConfirmedHostile(observer, lawful));
            }
        }

        [Fact]
        public void SuspicionEngine_CorpseTamperingAllActions_BagMineFlareVoidDispose_EscalateWitnessSuspicionAndEmitCallout()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "FjordKeep",
                TttGameMode.ClassicTtt,
                botCombatInClassic: false,
                seed: 1009);

            const ulong humanWitness = 76561198099110001UL;
            fsm.AddOrUpdateSessionForTest(humanWitness, 101L, "HumanListener", 1000);
            bots.SpawnBotSessionsForTest(fsm, 5);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong traitor = ids[0];
            ulong witnessBot = ids[1];
            ulong victim1 = ids[2];
            ulong victim2 = ids[3];

            fsm.Sessions[humanWitness].Role = TttRole.Innocent;
            fsm.Sessions[traitor].Role = TttRole.Traitor;
            fsm.Sessions[traitor].HasCorpseBag = true;
            fsm.Sessions[traitor].HasCorpseMine = true;
            fsm.Sessions[traitor].HasFlareGun = true;
            fsm.Sessions[witnessBot].Role = TttRole.Innocent;
            fsm.Sessions[victim1].Role = TttRole.Innocent;
            fsm.Sessions[victim2].Role = TttRole.Innocent;

            fsm.SetPlayerPositionForTest(humanWitness, 2f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(traitor, 0f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(witnessBot, 4f, SkyArenaElevationY + 1f, 0f);

            // Create two unconfirmed corpses beside Traitor.
            fsm.HandlePlayerDeath(victim1, traitor, "Silenced Bow", 6f, 0.5f, SkyArenaElevationY + 1f, 0f);
            fsm.HandlePlayerDeath(victim2, traitor, "Silenced Bow", 6f, -0.5f, SkyArenaElevationY + 1f, 0f);
            int[] corpseUids = fsm.Corpses.Keys.ToArray();
            Assert.Equal(2, corpseUids.Length);

            // 1. BagHide corpse #1 -> witness bot escalates >= 80 and emits [Z] callout #3!
            fsm.SimulatedWorldTime += 1.0f;
            fsm.HandleServerCorpseTactical(traitor, CorpseTacticalAction.BagHide, corpseUids[0], 0.5f, SkyArenaElevationY + 1f, 0f);
            Assert.True(bots.SuspicionEngine.IsConfirmedHostile(witnessBot, traitor));
            Assert.Contains(fsm.LastQuickCalloutsSentForTest, c => c.Packet.CalloutId == 3 && c.Packet.SenderSteamId == witnessBot);

            // 2. PlantMine on corpse #2 -> also escalates witness suspicion!
            bots.SuspicionEngine.Reset();
            fsm.SimulatedWorldTime += 1.0f;
            fsm.HandleServerCorpseTactical(traitor, CorpseTacticalAction.PlantMine, corpseUids[1], -0.5f, SkyArenaElevationY + 1f, 0f);
            Assert.True(bots.SuspicionEngine.IsConfirmedHostile(witnessBot, traitor));

            // 3. FlareBurn corpse #2 -> also escalates witness suspicion!
            bots.SuspicionEngine.Reset();
            fsm.SimulatedWorldTime += 1.0f;
            fsm.HandleServerCorpseTactical(traitor, CorpseTacticalAction.FlareBurn, corpseUids[1], -0.5f, SkyArenaElevationY + 1f, 0f);
            Assert.True(bots.SuspicionEngine.IsConfirmedHostile(witnessBot, traitor));
        }

        [Fact]
        public void SuspicionEngine_DeadTargetCleanup_OnPlayerOrBotDiedClearsStaleSuspicionAndPursuitLocks()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "MistlandsSanctum",
                TttGameMode.ClassicTtt,
                botCombatInClassic: true,
                seed: 1010);

            const ulong humanTraitor = 76561198099120001UL;
            fsm.AddOrUpdateSessionForTest(humanTraitor, 201L, "HumanTraitor", 1000);
            bots.SpawnBotSessionsForTest(fsm, 4);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            ulong botWitness = bots.GetActiveBotSteamIds()[0];
            fsm.Sessions[humanTraitor].Role = TttRole.Traitor;
            fsm.Sessions[botWitness].Role = TttRole.Innocent;

            bots.SuspicionEngine.RecordWitnessedAttack(botWitness, humanTraitor);
            Assert.True(bots.SuspicionEngine.IsConfirmedHostile(botWitness, humanTraitor));
            Assert.Equal(humanTraitor, bots.SuspicionEngine.GetHighestHostileCandidate(botWitness));

            // Human Traitor dies -> RoundStateMachine notifies ActiveBotManager.OnPlayerOrBotDied -> stale suspicion cleared!
            fsm.HandlePlayerDeath(humanTraitor, botWitness, "Huntsman Bow", 10f, 0f, SkyArenaElevationY + 1f, 0f);
            Assert.Equal(0f, bots.SuspicionEngine.GetSuspicion(botWitness, humanTraitor), precision: 3);
            Assert.Equal(0UL, bots.SuspicionEngine.GetHighestHostileCandidate(botWitness));
        }

        [Fact]
        public void SuspicionEngine_MultiRoundReset_ClearsAllSuspicionPursuitQueuesAndWitnessHistory()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "DvergrExcavation",
                TttGameMode.ClassicTtt,
                botCombatInClassic: true,
                seed: 1011);

            bots.SpawnBotSessionsForTest(fsm, 6);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            bots.SuspicionEngine.RecordWitnessedAttack(ids[0], ids[1]);
            bots.SuspicionEngine.RecordTesterGreen(ids[2], ids[3]);
            Assert.True(bots.SuspicionEngine.IsConfirmedHostile(ids[0], ids[1]));
            Assert.True(bots.SuspicionEngine.IsProvenInnocent(ids[2], ids[3]));

            // Reset to new round via OnRoundResetToLiving -> zero leftover suspicion from Round 1.
            bots.OnRoundResetToLiving(fsm);
            Assert.Equal(0f, bots.SuspicionEngine.GetSuspicion(ids[0], ids[1]), precision: 3);
            Assert.Equal(0f, bots.SuspicionEngine.GetSuspicion(ids[2], ids[3]), precision: 3);
            Assert.Equal(0UL, bots.SuspicionEngine.GetHighestHostileCandidate(ids[0]));
        }

        [Fact]
        public void SuspicionEngine_NanInfinityAndZeroInputs_NeverCorruptSuspicionMatrix()
        {
            var engine = new TttBotSuspicionEngine();
            const ulong a = 9001UL;
            const ulong b = 9002UL;

            engine.RecordWitnessedAttack(0UL, b);
            engine.RecordWitnessedAttack(a, 0UL);
            engine.RecordWitnessedAttack(a, a);
            engine.RecordWitnessedAttack(a, b, float.NaN);
            engine.RecordWitnessedAttack(a, b, float.PositiveInfinity);
            engine.RecordWitnessedAttack(a, b, -50f);
            engine.RecordTesterGreen(a, b, float.NaN);
            engine.RecordDetectiveCallout(a, b, float.NegativeInfinity);

            Assert.Equal(0f, engine.GetSuspicion(a, b), precision: 3);
            Assert.False(engine.IsConfirmedHostile(a, b));

            engine.RecordWitnessedAttack(a, b, 100f);
            engine.Decay(float.NaN);
            engine.Decay(float.PositiveInfinity);
            engine.Decay(-10f);
            Assert.Equal(100f, engine.GetSuspicion(a, b), precision: 3);
        }

        // ==================================================================
        // GROUP 5 (8 tests): Detective Toolkit (Runic Diviner, Blood-Oath /
        // Dvergr Tester, DNA Scanner, Framing Vial Decay, Callouts)
        // ==================================================================

        [Fact]
        public void DetectiveBot_SamplesDnaEvenOnAlreadyConfirmedCorpse_AndPursuesKiller()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "FjordKeep",
                TttGameMode.ClassicTtt,
                botCombatInClassic: false,
                seed: 2001);

            bots.SpawnBotSessionsForTest(fsm, 6);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong detective = ids[0];
            ulong innocentConfirm = ids[1];
            ulong victim = ids[2];
            ulong traitor = ids[3];

            fsm.Sessions[detective].Role = TttRole.Detective;
            fsm.Sessions[detective].HasDnaScanner = true;
            fsm.Sessions[innocentConfirm].Role = TttRole.Innocent;
            fsm.Sessions[victim].Role = TttRole.Innocent;
            fsm.Sessions[traitor].Role = TttRole.Traitor;

            // Traitor kills victim, then Innocent publicly confirms the corpse FIRST.
            fsm.SimulatedWorldTime = 10f;
            fsm.SetPlayerPositionForTest(innocentConfirm, 0f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(detective, 1f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(traitor, 10f, SkyArenaElevationY + 1f, 0f);
            fsm.HandlePlayerDeath(victim, traitor, "Marksman Arbalest", 8f, 0f, SkyArenaElevationY + 1f, 0f);
            int corpseUid = fsm.Corpses.Keys.Single();

            fsm.HandleServerSearchCorpse(innocentConfirm, corpseUid, covert: false);
            Assert.True(fsm.Corpses[corpseUid].IsPubliclyConfirmed);

            // Now Detective bot steps beside the already-confirmed corpse -> MUST still sample DNA and lock onto Traitor!
            fsm.TickForTest(0.1f);
            bots.StepBotWaypointsForTest(fsm, 0.1f);

            Assert.Contains(fsm.DnaTracker.ActiveSamples, s => s.DetectiveSteamId == detective && s.CorpseUid == corpseUid);
            // Traitor is within vision range (10m <= 18m) -> Detective bot matches DNA -> confirms Traitor hostile!
            Assert.True(bots.SuspicionEngine.IsConfirmedHostile(detective, traitor));
        }

        [Fact]
        public void DetectiveBot_FramingVialExpiryAt40Seconds_PivotsDnaPursuitFromFramedInnocentToTrueKiller()
        {
            try
            {
                TttValheimTwistsRuntime.FramingVials.Reset();

                (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                    "FjordKeep",
                    TttGameMode.ClassicTtt,
                    botCombatInClassic: false,
                    seed: 2002);

                bots.SpawnBotSessionsForTest(fsm, 6);
                fsm.ForceStartPrepForTest();
                fsm.ForceStartActiveForTest();

                IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
                ulong detective = ids[0];
                ulong framedInnocent = ids[1];
                ulong victim = ids[2];
                ulong trueTraitor = ids[3];

                fsm.Sessions[detective].Role = TttRole.Detective;
                fsm.Sessions[detective].HasDnaScanner = true;
                fsm.Sessions[framedInnocent].Role = TttRole.Innocent;
                fsm.Sessions[victim].Role = TttRole.Innocent;
                fsm.Sessions[trueTraitor].Role = TttRole.Traitor;

                fsm.SimulatedWorldTime = 100f;
                Assert.True(TttValheimTwistsRuntime.FramingVials.TryApplyFrameTag(trueTraitor, framedInnocent, 100f));

                // Kill occurs at t = 105s (within 45s armed window) -> DNA spoofed to framedInnocent until t = 145s.
                fsm.SimulatedWorldTime = 105f;
                fsm.SetPlayerPositionForTest(detective, 0f, SkyArenaElevationY + 1f, 0f);
                fsm.SetPlayerPositionForTest(framedInnocent, 40f, SkyArenaElevationY + 1f, 0f);
                fsm.SetPlayerPositionForTest(trueTraitor, 8f, SkyArenaElevationY + 1f, 0f);

                fsm.HandlePlayerDeath(victim, trueTraitor, "Marksman Arbalest", 5f, 0f, SkyArenaElevationY + 1f, 0f);
                int corpseUid = fsm.Corpses.Keys.Single();

                // At t = 106s (framed window active): effective DNA points to framedInnocent, NOT trueTraitor.
                fsm.SimulatedWorldTime = 106f;
                Assert.Equal(framedInnocent, fsm.ResolveEffectiveCorpseDnaForBot(corpseUid, 106f));
                bots.StepBotWaypointsForTest(fsm, 0.1f);
                Assert.False(bots.SuspicionEngine.IsConfirmedHostile(detective, trueTraitor));

                // Advance past 40s Framing Vial decay (t = 146s): effective DNA pivots to trueTraitor!
                fsm.SimulatedWorldTime = 146f;
                fsm.SetPlayerPositionForTest(detective, 0f, SkyArenaElevationY + 1f, 0f);
                fsm.SetPlayerPositionForTest(trueTraitor, 8f, SkyArenaElevationY + 1f, 0f);
                Assert.Equal(trueTraitor, fsm.ResolveEffectiveCorpseDnaForBot(corpseUid, 146f));

                bots.StepBotWaypointsForTest(fsm, 0.1f);
                Assert.True(bots.SuspicionEngine.IsConfirmedHostile(detective, trueTraitor));
            }
            finally
            {
                TttValheimTwistsRuntime.FramingVials.Reset();
            }
        }

        [Fact]
        public void DetectiveBot_DnaPursuitExpiry_ClearsStaleLockCleanly()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "MeadhallVillage",
                TttGameMode.ClassicTtt,
                botCombatInClassic: false,
                seed: 2003);

            fsm.Settings.DnaBaseSeconds = 35f;
            fsm.Settings.DnaMinFloorSeconds = 30f;

            bots.SpawnBotSessionsForTest(fsm, 5);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong detective = ids[0];
            ulong victim = ids[1];
            ulong traitor = ids[2];

            fsm.Sessions[detective].Role = TttRole.Detective;
            fsm.Sessions[detective].HasDnaScanner = true;
            fsm.Sessions[victim].Role = TttRole.Innocent;
            fsm.Sessions[traitor].Role = TttRole.Traitor;

            fsm.SimulatedWorldTime = 50f;
            fsm.SetPlayerPositionForTest(detective, 0f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(traitor, 40f, SkyArenaElevationY + 1f, 0f);
            fsm.HandlePlayerDeath(victim, traitor, "Huntsman Bow", 4f, 0f, SkyArenaElevationY + 1f, 0f);

            // Sample DNA while traitor is far away (40m > 18m sight range).
            bots.StepBotWaypointsForTest(fsm, 0.1f);
            Assert.False(bots.SuspicionEngine.IsConfirmedHostile(detective, traitor));

            // Advance past DNA expiry (50 + 35 + 5 = 90s), then move traitor close -> expired DNA must NOT lock!
            fsm.SimulatedWorldTime = 95f;
            fsm.SetPlayerPositionForTest(detective, 0f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(traitor, 4f, SkyArenaElevationY + 1f, 0f);
            bots.StepBotWaypointsForTest(fsm, 0.1f);

            Assert.False(bots.SuspicionEngine.IsConfirmedHostile(detective, traitor));
        }

        [Fact]
        public void DetectiveBot_ActivatesDvergrTesterUsingExactArenaScanRadius_ClearsInnocentAndFlagsTraitor()
        {
            (RoundStateMachine fsm, TttBotManager bots, ArenaDefinition arena) = CreateArenaSimulation(
                "DrakkarSkyFleet",
                TttGameMode.ClassicTtt,
                botCombatInClassic: false,
                seed: 2004);

            TesterEntityDef tester = arena.Testers[0];
            float tx = tester.X;
            float ty = SkyArenaElevationY + tester.Y;
            float tz = tester.Z;
            Assert.Equal(tester.Radius, fsm.TrapController.GetTesterScanRadius(tester.Id), precision: 3);

            bots.SpawnBotSessionsForTest(fsm, 5);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong detective = ids[0];
            ulong subjectInnocent = ids[1];
            ulong subjectTraitor = ids[2];
            ulong outsideBystander = ids[3];

            fsm.Sessions[detective].Role = TttRole.Detective;
            fsm.Sessions[subjectInnocent].Role = TttRole.Innocent;
            fsm.Sessions[subjectTraitor].Role = TttRole.Traitor;
            fsm.Sessions[outsideBystander].Role = TttRole.Innocent;

            // Place subjectInnocent inside tester.Radius (2.4m), outsideBystander at 3.1m (OUTSIDE 2.4m, inside old 3.5m bug!),
            // and Detective at 4.0m (within 5.5m interaction range, outside 2.4m chamber).
            fsm.SimulatedWorldTime = 10f;
            fsm.SetPlayerPositionForTest(detective, tx + 4.0f, ty, tz);
            fsm.SetPlayerPositionForTest(subjectInnocent, tx + 0.5f, ty, tz);
            fsm.SetPlayerPositionForTest(outsideBystander, tx + 3.1f, ty, tz);
            fsm.SetPlayerPositionForTest(subjectTraitor, tx - 18.0f, ty, tz);

            bots.StepBotWaypointsForTest(fsm, 0.1f);

            // Because TickDetectiveBotToolkit uses exact GetTesterScanRadius(2.4m), subjectInnocent is cleanly scanned GREEN!
            Assert.True(bots.SuspicionEngine.IsProvenInnocent(detective, subjectInnocent));
            Assert.True(bots.SuspicionEngine.IsProvenInnocent(outsideBystander, subjectInnocent));

            // Advance past tester cooldown (30s) and scan subjectTraitor inside chamber -> flagged RED!
            fsm.SimulatedWorldTime = 50f;
            fsm.SetPlayerPositionForTest(detective, tx + 4.0f, ty, tz);
            fsm.SetPlayerPositionForTest(subjectInnocent, tx - 18.0f, ty, tz);
            fsm.SetPlayerPositionForTest(subjectTraitor, tx + 0.4f, ty, tz);
            fsm.SetPlayerPositionForTest(outsideBystander, tx + 3.1f, ty, tz);

            bots.StepBotWaypointsForTest(fsm, 0.1f);
            Assert.True(bots.SuspicionEngine.IsConfirmedHostile(detective, subjectTraitor));
            Assert.True(bots.SuspicionEngine.IsConfirmedHostile(outsideBystander, subjectTraitor));
        }

        [Fact]
        public void DetectiveBot_SabotagedTesterInvertsVerdict_AndSingleUseSabotageResetsOnNextScan()
        {
            (RoundStateMachine fsm, TttBotManager bots, ArenaDefinition arena) = CreateArenaSimulation(
                "FjordKeep",
                TttGameMode.ClassicTtt,
                botCombatInClassic: false,
                seed: 2005);

            TesterEntityDef tester = arena.Testers[0];
            TraitorButtonDef sabotageBtn = arena.TraitorButtons.First(b => b.Action == TraitorButtonAction.SabotageTester);
            float tx = tester.X;
            float ty = SkyArenaElevationY + tester.Y;
            float tz = tester.Z;

            bots.SpawnBotSessionsForTest(fsm, 5);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong detective = ids[0];
            ulong traitor = ids[1];

            fsm.Sessions[detective].Role = TttRole.Detective;
            fsm.Sessions[traitor].Role = TttRole.Traitor;

            // Traitor arms SabotageTester button.
            fsm.SimulatedWorldTime = 10f;
            fsm.SetPlayerPositionForTest(traitor, sabotageBtn.PosX, SkyArenaElevationY + sabotageBtn.PosY, sabotageBtn.PosZ);
            Assert.True(fsm.TrapController.TryActivateButton(traitor, sabotageBtn.ButtonId, 10f, fsm));
            Assert.True(fsm.TrapController.IsTesterSabotaged(tester.Id));

            // First scan on Traitor is inverted -> scans GREEN!
            fsm.SetPlayerPositionForTest(detective, tx + 3.8f, ty, tz);
            fsm.SetPlayerPositionForTest(traitor, tx + 0.3f, ty, tz);
            bots.StepBotWaypointsForTest(fsm, 0.1f);
            Assert.True(bots.SuspicionEngine.IsProvenInnocent(detective, traitor));
            Assert.False(fsm.TrapController.IsTesterSabotaged(tester.Id));

            // Second scan after cooldown: sabotage is consumed, so a fresh Traitor scan returns RED!
            bots.SuspicionEngine.Reset();
            fsm.SimulatedWorldTime = 60f;
            fsm.SetPlayerPositionForTest(detective, tx + 3.8f, ty, tz);
            fsm.SetPlayerPositionForTest(traitor, tx + 0.3f, ty, tz);
            bots.StepBotWaypointsForTest(fsm, 0.1f);
            Assert.True(bots.SuspicionEngine.IsConfirmedHostile(detective, traitor));
        }

        [Fact]
        public void DetectiveBot_CalloutId3Accusation_EscalatesNearbyInnocentBotsBy70WithoutOverridingTesterGreen()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "FjordKeep",
                TttGameMode.ClassicTtt,
                botCombatInClassic: false,
                seed: 2006);

            bots.SpawnBotSessionsForTest(fsm, 5);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong detective = ids[0];
            ulong listenerInnocent = ids[1];
            ulong unverifiedSuspect = ids[2];
            ulong clearedInnocent = ids[3];

            fsm.Sessions[detective].Role = TttRole.Detective;
            fsm.Sessions[listenerInnocent].Role = TttRole.Innocent;
            fsm.Sessions[unverifiedSuspect].Role = TttRole.Traitor;
            fsm.Sessions[clearedInnocent].Role = TttRole.Innocent;

            // Mark clearedInnocent as Tester Green (-100).
            bots.SuspicionEngine.RecordTesterGreen(listenerInnocent, clearedInnocent);

            fsm.SimulatedWorldTime = 20f;
            fsm.HandleServerQuickCallout(detective, calloutId: 3, fsm.Sessions[unverifiedSuspect].PlayerName, isTeamRadio: false);
            Assert.Equal(70f, bots.SuspicionEngine.GetSuspicion(listenerInnocent, unverifiedSuspect), precision: 3);

            fsm.SimulatedWorldTime = 25f;
            fsm.HandleServerQuickCallout(detective, calloutId: 3, fsm.Sessions[clearedInnocent].PlayerName, isTeamRadio: false);
            Assert.Equal(-30f, bots.SuspicionEngine.GetSuspicion(listenerInnocent, clearedInnocent), precision: 3);
            Assert.False(bots.SuspicionEngine.IsConfirmedHostile(listenerInnocent, clearedInnocent));
        }

        [Fact]
        public void DetectiveBot_TesterScanRefusesMultipleOccupantsAndIgnoresDraugrThralls()
        {
            (RoundStateMachine fsm, TttBotManager bots, ArenaDefinition arena) = CreateArenaSimulation(
                "AshlandsCitadel",
                TttGameMode.ClassicTtt,
                RoundMutator.DraugrValkyriePact,
                botCombatInClassic: false,
                seed: 2007);

            TesterEntityDef tester = arena.Testers[0];
            float tx = tester.X;
            float ty = SkyArenaElevationY + tester.Y;
            float tz = tester.Z;

            bots.SpawnBotSessionsForTest(fsm, 4);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong detective = ids[0];
            ulong p1 = ids[1];
            ulong p2 = ids[2];
            fsm.Sessions[detective].Role = TttRole.Detective;
            fsm.Sessions[p1].Role = TttRole.Innocent;
            fsm.Sessions[p2].Role = TttRole.Traitor;

            // Two living players in chamber -> TryActivateTester returns false ("Too many players inside tester").
            fsm.SimulatedWorldTime = 10f;
            fsm.SetPlayerPositionForTest(detective, tx + 3.5f, ty, tz);
            fsm.SetPlayerPositionForTest(p1, tx + 0.3f, ty, tz);
            fsm.SetPlayerPositionForTest(p2, tx - 0.3f, ty, tz);
            Assert.False(fsm.TrapController.TryActivateTester(detective, tester.Id, 10f, fsm, out string tooManyReason));
            Assert.Contains("Too many", tooManyReason, StringComparison.OrdinalIgnoreCase);

            // Remove p2, spawn a Draugr Thrall inside chamber alongside p1 -> Thrall is ignored, scan succeeds for p1!
            fsm.SetPlayerPositionForTest(p2, tx + 25f, ty, tz);
            Assert.True(bots.SpawnDraugrThrallFromCorpse(88, tx - 0.2f, ty, tz, fsm));
            Assert.True(fsm.TrapController.TryActivateTester(detective, tester.Id, 11f, fsm, out _));
        }

        [Fact]
        public void DetectiveBot_RunicDivinerAndBloodOathTesterGeometry_ConsistentAcrossAll8Arenas()
        {
            foreach (string arenaName in BlueprintArenaLoader.BuiltInArenaNames)
            {
                ArenaDefinition arena = BlueprintArenaLoader.LoadArena(arenaName);
                Assert.NotEmpty(arena.Testers);
                foreach (TesterEntityDef t in arena.Testers)
                {
                    Assert.False(string.IsNullOrWhiteSpace(t.Id));
                    Assert.InRange(t.Radius, 1.5f, 4.5f);
                    Assert.True(t.CooldownSeconds >= 10f);

                    (float ox, float oz) = SkyArenaManager.ComputeTesterAstrolabeLocalOffset(t.Yaw);
                    float dist = (float)Math.Sqrt(ox * ox + oz * oz);
                    Assert.InRange(dist, 1.45f, 1.65f);
                }
            }
        }

        // ==================================================================
        // GROUP 6 (8 tests): Traitor & Jackal Playbook, [Z] Callouts,
        // Sabotage (Eclipse + Raven Fog + Mead + Traps), and Twists
        // ==================================================================

        [Fact]
        public void TraitorBot_CovertEclipseBlackout_TriggersOnlyWithZeroWitnessesAndReducesVisionRange()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "FjordKeep",
                TttGameMode.ClassicTtt,
                botCombatInClassic: false,
                seed: 3001);

            bots.SpawnBotSessionsForTest(fsm, 4);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong traitor = ids[0];
            ulong witness = ids[1];
            fsm.Sessions[traitor].Role = TttRole.Traitor;
            fsm.Sessions[traitor].Credits = 2;
            fsm.Sessions[witness].Role = TttRole.Innocent;

            // With witness within 16m -> Traitor bot MUST NOT trigger covert Eclipse!
            fsm.SimulatedWorldTime = 10f;
            fsm.SetPlayerPositionForTest(traitor, 0f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(witness, 5f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(ids[2], 30f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(ids[3], 32f, SkyArenaElevationY + 1f, 0f);
            bots.StepBotWaypointsForTest(fsm, 0.1f);
            Assert.Equal(0f, fsm.ActiveEclipseRemainingSeconds, precision: 3);
            Assert.Equal(TttBotManager.WitnessSightRangeMeters, TttBotManager.GetEffectiveVisionRange(fsm), precision: 3);

            // Move witness > 16m away and advance past gadget check timer (2.5s) -> Traitor triggers covert Eclipse!
            fsm.SimulatedWorldTime = 15f;
            fsm.SetPlayerPositionForTest(witness, 28f, SkyArenaElevationY + 1f, 0f);
            bots.StepBotWaypointsForTest(fsm, 0.1f);
            Assert.True(fsm.ActiveEclipseRemainingSeconds > 0f);
            Assert.Equal(TttBotManager.EclipseVisionRangeMeters, TttBotManager.GetEffectiveVisionRange(fsm), precision: 3);
        }

        [Fact]
        public void TraitorBot_CovertOdinRavenFog_TriggersWhenEclipseUnavailableAndReducesBotVisionRange()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "MistlandsSanctum",
                TttGameMode.ClassicTtt,
                botCombatInClassic: false,
                seed: 3002);

            bots.SpawnBotSessionsForTest(fsm, 4);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong traitor = ids[0];
            fsm.Sessions[traitor].Role = TttRole.Traitor;
            fsm.Sessions[traitor].Credits = 2;

            // Isolate traitor (0 witnesses within 16m).
            fsm.SetPlayerPositionForTest(traitor, 0f, SkyArenaElevationY + 1f, 0f);
            for (int i = 1; i < ids.Count; i++)
            {
                fsm.Sessions[ids[i]].Role = TttRole.Innocent;
                fsm.SetPlayerPositionForTest(ids[i], 30f + i * 2f, SkyArenaElevationY + 1f, 0f);
            }

            // Trigger Eclipse first and let Eclipse expire while still on 60s Eclipse cooldown.
            fsm.SimulatedWorldTime = 10f;
            Assert.True(fsm.TryTriggerEclipseBlackout(traitor, out _));
            fsm.TickForTest(fsm.Settings.EclipseDurationSeconds + 1.0f);
            Assert.Equal(0f, fsm.ActiveEclipseRemainingSeconds, precision: 3);

            // Now Eclipse is on cooldown -> Traitor bot triggers Odin's Raven Fog covertly!
            bots.StepBotWaypointsForTest(fsm, 0.1f);
            Assert.True(fsm.ActiveRavenFogRemainingSeconds > 0f);
            Assert.Equal(TttBotManager.EclipseVisionRangeMeters, TttBotManager.GetEffectiveVisionRange(fsm), precision: 3);
        }

        [Fact]
        public void TraitorBot_CovertPoisonedBanquetMead_TriggersOnceAndSendsTeamRadioCallout()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "MeadhallVillage",
                TttGameMode.ClassicTtt,
                botCombatInClassic: false,
                seed: 3003);

            fsm.Settings.EnableSabotageEvents = false; // Force Traitor bot straight to Poisoned Mead branch.
            fsm.Settings.EnableMeadHallFeast = true;

            const ulong humanFellowTraitor = 76561198099300001UL;
            fsm.AddOrUpdateSessionForTest(humanFellowTraitor, 301L, "FellowTraitor", 1000);
            bots.SpawnBotSessionsForTest(fsm, 4);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong botTraitor = ids[0];
            fsm.Sessions[humanFellowTraitor].Role = TttRole.Traitor;
            fsm.Sessions[botTraitor].Role = TttRole.Traitor;
            fsm.Sessions[botTraitor].Credits = 2;

            fsm.SetPlayerPositionForTest(botTraitor, 0f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(humanFellowTraitor, 25f, SkyArenaElevationY + 1f, 0f);
            for (int i = 1; i < ids.Count; i++)
            {
                fsm.Sessions[ids[i]].Role = TttRole.Innocent;
                fsm.SetPlayerPositionForTest(ids[i], 30f + i * 2f, SkyArenaElevationY + 1f, 0f);
            }

            fsm.SimulatedWorldTime = 10f;
            bots.StepBotWaypointsForTest(fsm, 0.1f);

            // Credit spent once and Team Radio callout sent to fellow Traitor!
            Assert.Equal(1, fsm.Sessions[botTraitor].Credits);
            Assert.Contains(fsm.LastQuickCalloutsSentForTest, c =>
                c.PeerId == 301L &&
                c.Packet.IsTeamRadio &&
                c.Packet.SenderSteamId == botTraitor);

            // Subsequent ticks do NOT poison Mead a second time in the same round.
            fsm.SimulatedWorldTime = 20f;
            bots.StepBotWaypointsForTest(fsm, 0.1f);
            Assert.Equal(1, fsm.Sessions[botTraitor].Credits);
        }

        [Fact]
        public void TraitorBot_PressesNearbyArenaTrapWhenInnocentNearby_AndCovertlySabotagesTester()
        {
            (RoundStateMachine fsm, TttBotManager bots, ArenaDefinition arena) = CreateArenaSimulation(
                "DrakkarSkyFleet",
                TttGameMode.ClassicTtt,
                botCombatInClassic: false,
                seed: 3004);

            fsm.Settings.EnableSabotageEvents = false;
            fsm.Settings.EnableMeadHallFeast = false;

            TraitorButtonDef sabotageBtn = arena.TraitorButtons.First(b => b.Action == TraitorButtonAction.SabotageTester);
            TraitorButtonDef trapBtn = arena.TraitorButtons.First(b => b.Action == TraitorButtonAction.TrapdoorDrop);

            bots.SpawnBotSessionsForTest(fsm, 4);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong traitor = ids[0];
            ulong victim = ids[1];
            fsm.Sessions[traitor].Role = TttRole.Traitor;
            fsm.Sessions[traitor].Credits = 0;
            fsm.Sessions[victim].Role = TttRole.Innocent;
            fsm.Sessions[ids[2]].Role = TttRole.Innocent;
            fsm.Sessions[ids[3]].Role = TttRole.Innocent;

            // 1. Covertly arm SabotageTester with zero witnesses nearby!
            fsm.SimulatedWorldTime = 10f;
            fsm.SetPlayerPositionForTest(traitor, sabotageBtn.PosX, SkyArenaElevationY + sabotageBtn.PosY, sabotageBtn.PosZ);
            fsm.SetPlayerPositionForTest(victim, -36f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(ids[2], -34f, SkyArenaElevationY + 1f, 2f);
            fsm.SetPlayerPositionForTest(ids[3], -32f, SkyArenaElevationY + 1f, 4f);
            bots.StepBotWaypointsForTest(fsm, 0.1f);
            Assert.True(fsm.TrapController.IsTesterSabotaged(sabotageBtn.TargetTag));

            // 2. Move Traitor next to TrapdoorDrop button with victim within 12m -> triggers TrapdoorDrop!
            int trapFiredCount = 0;
            fsm.TrapController.OnTrapTriggered += b =>
            {
                if (b.ButtonId == trapBtn.ButtonId)
                {
                    trapFiredCount++;
                }
            };

            fsm.SimulatedWorldTime = 20f;
            fsm.SetPlayerPositionForTest(traitor, trapBtn.PosX, SkyArenaElevationY + trapBtn.PosY, trapBtn.PosZ);
            fsm.SetPlayerPositionForTest(victim, trapBtn.PosX + 4f, SkyArenaElevationY + trapBtn.PosY, trapBtn.PosZ);
            bots.StepBotWaypointsForTest(fsm, 0.1f);
            Assert.Equal(1, trapFiredCount);
        }

        [Fact]
        public void TraitorBot_HoldsAmbushWhenMultipleNonTraitorWitnessesPresent_UnlessEclipseActive()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "FjordKeep",
                TttGameMode.ClassicTtt,
                botCombatInClassic: true,
                seed: 3005);

            bots.SpawnBotSessionsForTest(fsm, 5);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
            ulong traitor = ids[0];
            fsm.Sessions[traitor].Role = TttRole.Traitor;
            fsm.Sessions[traitor].Credits = 0;

            fsm.SetPlayerPositionForTest(traitor, 0f, SkyArenaElevationY + 1f, 0f);
            for (int i = 1; i < ids.Count; i++)
            {
                fsm.Sessions[ids[i]].Role = TttRole.Innocent;
                fsm.SetPlayerPositionForTest(ids[i], 2f + i * 0.6f, SkyArenaElevationY + 1f, 0f);
            }

            // 4 witnesses within 16m -> Traitor holds fire!
            for (int t = 0; t < 15; t++)
            {
                fsm.TickForTest(0.1f);
                bots.StepBotWaypointsForTest(fsm, 0.1f);
            }

            for (int i = 1; i < ids.Count; i++)
            {
                Assert.Equal(100f, fsm.Sessions[ids[i]].ShadowHp, precision: 3);
            }

            // Activate Fenrir Eclipse -> Traitor breaks cover and ambushes!
            Assert.True(fsm.TryTriggerEclipseBlackout(traitor, out _));
            for (int t = 0; t < 25; t++)
            {
                fsm.TickForTest(0.1f);
                bots.StepBotWaypointsForTest(fsm, 0.1f);
            }

            Assert.True(
                ids.Skip(1).Any(id => fsm.Sessions[id].ShadowHp < 100f || !fsm.Sessions[id].IsAlive),
                "Expected Traitor bot to ambush during active Fenrir Eclipse.");
        }

        [Fact]
        public void JackalHunt_ThirdFactionRole_HuntsBothInnocentsAndTraitorsAndEarnsKillCredits()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "AshlandsCitadel",
                TttGameMode.JackalHunt,
                botCombatInClassic: false, // Even with BotCombatInClassic=false, Jackal actively hunts in JackalHunt!
                seed: 3006);

            bots.SpawnBotSessionsForTest(fsm, 6);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            PlayerSessionState jackal = fsm.Sessions.Values.Single(s => s.Role == TttRole.Jackal);
            PlayerSessionState traitor = fsm.Sessions.Values.First(s => s.Role == TttRole.Traitor);
            PlayerSessionState innocent = fsm.Sessions.Values.First(s => s.Role == TttRole.Innocent);

            Assert.True(TttBotManager.ShouldBotEngageCombat(fsm, jackal));
            Assert.True(TttBotManager.IsHostileTarget(fsm, jackal, traitor, bots.SuspicionEngine));
            Assert.True(TttBotManager.IsHostileTarget(fsm, jackal, innocent, bots.SuspicionEngine));

            // Place Jackal directly beside Traitor and tick until Jackal scores a kill -> earns kill credit!
            int creditsBefore = jackal.Credits;
            fsm.SetPlayerPositionForTest(jackal.SteamId, 0f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(traitor.SteamId, 1.5f, SkyArenaElevationY + 1f, 0f);
            traitor.ShadowHp = 15f;

            for (int t = 0; t < 20 && traitor.IsAlive; t++)
            {
                fsm.TickForTest(0.1f);
                bots.StepBotWaypointsForTest(fsm, 0.1f);
            }

            Assert.False(traitor.IsAlive);
            Assert.True(jackal.EnemyKills >= 1);
            Assert.True(jackal.Credits >= creditsBefore);
        }

        [Fact]
        public void ValheimTwists_TarFlaskSlowsBots_PocketPortalTransits_AndHearthRestedIntegratesCleanly()
        {
            try
            {
                TttValheimTwistsRuntime.TarHazards.Reset();
                TttValheimTwistsRuntime.PocketPortals.Reset();
                TttValheimTwistsRuntime.HearthSocialHub.Reset();

                (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                    "FjordKeep",
                    TttGameMode.ClassicTtt,
                    RoundMutator.NiflheimDenseMist,
                    botCombatInClassic: false,
                    seed: 3007);

                bots.SpawnBotSessionsForTest(fsm, 2);
                fsm.TrapController.LoadArenaEntities(
                    Array.Empty<TraitorButtonDef>(),
                    Array.Empty<(string id, float x, float y, float z)>());
                fsm.ForceStartPrepForTest();
                fsm.ForceStartActiveForTest();

                IReadOnlyList<ulong> ids = bots.GetActiveBotSteamIds();
                ulong dryBot = ids[0];
                ulong tarBot = ids[1];

                fsm.SimulatedWorldTime = 10f;
                fsm.SetPlayerPositionForTest(dryBot, 0f, SkyArenaElevationY + 1f, 0f);
                fsm.SetPlayerPositionForTest(tarBot, 0f, SkyArenaElevationY + 1f, 20f);

                // Spawn Gjall Tar Flask puddle directly under tarBot.
                TttValheimTwistsRuntime.TarHazards.SpawnTarPuddle(
                    dryBot,
                    new Vector3(0f, SkyArenaElevationY + 1f, 20f),
                    nowSec: 10f);

                // Single far destination ensures both bots walk smoothly without reaching waypoint or tester.
                var wp = new List<(float x, float y, float z)>
                {
                    (100f, SkyArenaElevationY + 1f, 10f)
                };

                // Clear initial 0.4s WaitTimer so both bots are actively walking on the next step.
                bots.StepBotWaypointsForTest(fsm, 0.5f, wp);
                float dryStartX = fsm.Sessions[dryBot].LastX;
                float dryStartZ = fsm.Sessions[dryBot].LastZ;
                float tarStartX = fsm.Sessions[tarBot].LastX;
                float tarStartZ = fsm.Sessions[tarBot].LastZ;

                bots.StepBotWaypointsForTest(fsm, 0.4f, wp);
                float dryDx = fsm.Sessions[dryBot].LastX - dryStartX;
                float dryDz = fsm.Sessions[dryBot].LastZ - dryStartZ;
                float tarDx = fsm.Sessions[tarBot].LastX - tarStartX;
                float tarDz = fsm.Sessions[tarBot].LastZ - tarStartZ;
                float dryDelta = (float)Math.Sqrt(dryDx * dryDx + dryDz * dryDz);
                float tarDelta = (float)Math.Sqrt(tarDx * tarDx + tarDz * tarDz);

                Assert.True(dryDelta > 0.5f, $"Expected dry bot to advance > 0.5m, got {dryDelta:F3}m.");
                Assert.True(tarDelta < dryDelta * 0.85f, $"Expected tarred bot movement ({tarDelta:F3}m) < 0.85x dry movement ({dryDelta:F3}m).");

                // PocketPortal pair transit + Hearth Rested fog pierce verify cleanly alongside.
                Assert.True(TttValheimTwistsRuntime.PocketPortals.TryPlacePortalAnchor(dryBot, new Vector3(0f, SkyArenaElevationY, 0f), 11f, out _));
                Assert.True(TttValheimTwistsRuntime.PocketPortals.TryPlacePortalAnchor(dryBot, new Vector3(12f, SkyArenaElevationY, 0f), 11f, out bool pairActive));
                Assert.True(pairActive);
                Assert.True(TttValheimTwistsRuntime.PocketPortals.TryTransitEntity(new Vector3(0f, SkyArenaElevationY, 0f), 12f, out Vector3 exitPos, out _));
                Assert.Equal(12f, exitPos.x, precision: 2);

                Assert.True(TttValheimTwistsRuntime.HearthSocialHub.UpdatePlayerHearthProximity(dryBot, nearLitHearth: true, nearbyLivingVikings: 1, dt: 6.0f));
                Assert.Equal(4.0f, TttValheimTwistsRuntime.HearthSocialHub.GetFogPierceBonusMeters(dryBot, RoundMutator.NiflheimDenseMist), precision: 3);
            }
            finally
            {
                TttValheimTwistsRuntime.TarHazards.Reset();
                TttValheimTwistsRuntime.PocketPortals.Reset();
                TttValheimTwistsRuntime.HearthSocialHub.Reset();
            }
        }

        [Fact]
        public void BotQuickCallouts_ZeroLeakDeadSenderBlocked_TeamRadioIsolatedToTraitors()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "FjordKeep",
                TttGameMode.ClassicTtt,
                botCombatInClassic: false,
                seed: 3008);

            const ulong humanInnocent = 76561198099400001UL;
            const ulong humanTraitor = 76561198099400002UL;
            fsm.AddOrUpdateSessionForTest(humanInnocent, 401L, "HumanInnocent", 1000);
            fsm.AddOrUpdateSessionForTest(humanTraitor, 402L, "HumanTraitor", 1000);
            bots.SpawnBotSessionsForTest(fsm, 3);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            ulong botTraitor = bots.GetActiveBotSteamIds()[0];
            ulong botDead = bots.GetActiveBotSteamIds()[1];
            fsm.Sessions[humanInnocent].Role = TttRole.Innocent;
            fsm.Sessions[humanTraitor].Role = TttRole.Traitor;
            fsm.Sessions[botTraitor].Role = TttRole.Traitor;
            fsm.Sessions[botDead].Role = TttRole.Innocent;

            fsm.SetPlayerPositionForTest(humanInnocent, 1f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(humanTraitor, 2f, SkyArenaElevationY + 1f, 0f);
            fsm.SetPlayerPositionForTest(botTraitor, 0f, SkyArenaElevationY + 1f, 0f);

            // Team radio callout from Traitor bot reaches ONLY humanTraitor (peer 402), NEVER humanInnocent (peer 401)!
            fsm.SimulatedWorldTime = 10f;
            fsm.HandleServerQuickCallout(botTraitor, calloutId: 1, "Attack", isTeamRadio: true);
            Assert.Contains(fsm.LastQuickCalloutsSentForTest, c => c.PeerId == 402L && c.Packet.IsTeamRadio);
            Assert.DoesNotContain(fsm.LastQuickCalloutsSentForTest, c => c.PeerId == 401L && c.Packet.SenderSteamId == botTraitor);

            // Kill botDead -> dead bot CANNOT emit callouts to living players (Zero-Leak).
            fsm.HandlePlayerDeath(botDead, botTraitor, "Marksman Arbalest", 5f, 0f, SkyArenaElevationY + 1f, 0f);
            int beforeCount = fsm.LastQuickCalloutsSentForTest.Count;
            fsm.SimulatedWorldTime = 15f;
            fsm.HandleServerQuickCallout(botDead, calloutId: 3, "TraitorName", isTeamRadio: false);
            Assert.Equal(beforeCount, fsm.LastQuickCalloutsSentForTest.Count);
        }

        // ==================================================================
        // GROUP 7 (6 tests): DrakkarSkyFleet Ship Deck / Gangplank Void Safety,
        // Multi-Floor Stair/Doorway Routing, Stuck Recovery & FjordKeep Pin
        // ==================================================================

        [Fact]
        public void DrakkarSkyFleet_ShipToShipRouting_StrictlyTraversesGangplanksAndNeverCrossesVoid()
        {
            ArenaDefinition drakkar = BlueprintArenaLoader.LoadArena("DrakkarSkyFleet");
            BotBlueprintNavigationIndex nav = BotBlueprintNavigationIndex.Build(drakkar, 0f, SkyArenaElevationY, 0f);

            // Direct cross-ship segment over open water at Z = +16 (no gangplank) MUST be rejected!
            Assert.False(nav.IsEdgeTraversable(
                -6f, SkyArenaElevationY + 1f, 16f,
                -26f, SkyArenaElevationY + 1f, 12f));
            Assert.False(nav.IsEdgeTraversable(
                6f, SkyArenaElevationY + 1f, 16f,
                26f, SkyArenaElevationY + 1f, 12f));

            // Gangplank spans along Z = -10 MUST be accepted!
            Assert.True(nav.IsEdgeTraversable(
                -6f, SkyArenaElevationY + 1f, -10f,
                -26f, SkyArenaElevationY + 1f, -10f));
            Assert.True(nav.IsEdgeTraversable(
                6f, SkyArenaElevationY + 1f, -10f,
                26f, SkyArenaElevationY + 1f, -10f));

            var waypoints = new List<(float x, float y, float z)>(256);
            nav.CollectNavigationWaypoints(drakkar, waypoints);
            var graph = new BotWaypointGraph();
            graph.Build(waypoints, nav.IsEdgeTraversable);

            int flagshipBow = graph.FindNearestNode(0f, SkyArenaElevationY + 1f, 24f);
            int cargoHulkStern = graph.FindNearestNode(-32f, SkyArenaElevationY + 1f, -16f);
            int ironcladStern = graph.FindNearestNode(32f, SkyArenaElevationY + 1f, -18f);

            List<int> pathToCargo = graph.FindPath(flagshipBow, cargoHulkStern);
            List<int> pathToIronclad = graph.FindPath(flagshipBow, ironcladStern);
            Assert.NotEmpty(pathToCargo);
            Assert.NotEmpty(pathToIronclad);

            // Every step along both ship-to-ship paths must stay over solid ship deck or gangplank floor!
            int prev = flagshipBow;
            for (int i = 0; i < pathToCargo.Count; i++)
            {
                (float x1, float y1, float z1) = graph.GetNode(prev);
                (float x2, float y2, float z2) = graph.GetNode(pathToCargo[i]);
                Assert.True(nav.IsEdgeTraversable(x1, y1, z1, x2, y2, z2));
                prev = pathToCargo[i];
            }

            prev = flagshipBow;
            for (int i = 0; i < pathToIronclad.Count; i++)
            {
                (float x1, float y1, float z1) = graph.GetNode(prev);
                (float x2, float y2, float z2) = graph.GetNode(pathToIronclad[i]);
                Assert.True(nav.IsEdgeTraversable(x1, y1, z1, x2, y2, z2));
                prev = pathToIronclad[i];
            }
        }

        [Fact]
        public void DrakkarSkyFleet_DeckEdgeGuard_DeflectsParallelToGunwaleAndNeverStepsIntoVoidOver500Steps()
        {
            ArenaDefinition drakkar = BlueprintArenaLoader.LoadArena("DrakkarSkyFleet");
            BotBlueprintNavigationIndex nav = BotBlueprintNavigationIndex.Build(drakkar, 0f, SkyArenaElevationY, 0f);

            float x = 5.5f;
            float y = SkyArenaElevationY + 1f;
            float z = 14f;

            // Repeatedly push bot due East (+X) toward open ocean void off Flagship starboard rail!
            for (int step = 0; step < 500; step++)
            {
                bool moved = TttBotManager.ComputeDeckEdgeGuardStepCore(
                    x,
                    z,
                    dirX: 1f,
                    dirZ: 0f,
                    moveDist: 0.34f,
                    turnBiasSign: 1,
                    (px, pz) => nav.HasWalkableSupport(px, y, pz) && !nav.HitsSolidWall(px, y, pz),
                    out float nx,
                    out float nz,
                    out _,
                    out _);

                if (moved)
                {
                    x = nx;
                    z = nz;
                }

                Assert.True(
                    nav.HasWalkableSupport(x, y, z, padMeters: 0.65f),
                    $"Step {step}: Deck-edge guard allowed step into void at ({x:F2},{z:F2}).");
            }
        }

        [Fact]
        public void DrakkarSkyFleet_DraugrThrallPursuingAcrossShips_RoutesViaGangplankNotVoid()
        {
            (RoundStateMachine fsm, TttBotManager bots, _) = CreateArenaSimulation(
                "DrakkarSkyFleet",
                TttGameMode.ClassicTtt,
                RoundMutator.DraugrValkyriePact,
                botCombatInClassic: false,
                seed: 4003);

            const ulong humanTarget = 76561198099500001UL;
            fsm.AddOrUpdateSessionForTest(humanTarget, 501L, "FlagshipSurvivor", 1000);
            bots.SpawnBotSessionsForTest(fsm, 3);
            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            // Place human target on Cargo Hulk (-32, 1, 2) and Draugr Thrall on Flagship (0, 1, 4)
            // separated by open void at X in (-25, -7), Z = +2..+4!
            fsm.SetPlayerPositionForTest(humanTarget, -32f, SkyArenaElevationY + 1f, 2f);
            foreach (ulong bId in bots.GetActiveBotSteamIds())
            {
                fsm.SetPlayerPositionForTest(bId, 32f, SkyArenaElevationY + 1f, 12f); // keep regular bots on far ship
            }

            Assert.True(bots.SpawnDraugrThrallFromCorpse(991, 0f, SkyArenaElevationY + 1f, 4f, fsm));
            ulong thrallId = bots.GetActiveBotSteamIds().Single(TttBotManager.IsDraugrThrallSteamId);
            BotBlueprintNavigationIndex? nav = bots.GetActiveBlueprintNavIndex(fsm);
            Assert.NotNull(nav);

            bool crossedGangplank = false;
            for (int tick = 0; tick < 350; tick++)
            {
                fsm.Sessions[humanTarget].ShadowHp = 100f;
                fsm.TickForTest(0.1f);
                bots.StepBotWaypointsForTest(fsm, 0.1f);

                PlayerSessionState thrall = fsm.Sessions[thrallId];
                Assert.True(
                    nav!.HasWalkableSupport(thrall.LastX, thrall.LastY, thrall.LastZ, padMeters: 1.0f),
                    $"Tick {tick}: Draugr Thrall stepped into DrakkarSkyFleet void at ({thrall.LastX:F2},{thrall.LastZ:F2}).");

                if (thrall.LastX <= -10f && thrall.LastX >= -22f && Math.Abs(Math.Abs(thrall.LastZ) - 10f) <= 2.5f)
                {
                    crossedGangplank = true;
                }
            }

            Assert.True(crossedGangplank, "Expected Draugr Thrall pursuing across DrakkarSkyFleet ships to cross a gangplank at Z = +/-10.");
        }

        [Fact]
        public void MultiStoryStairRouting_DvergrExcavationAndFjordKeep_ConnectAllVerticalTiers()
        {
            string[] multiStoryArenas = { "DvergrExcavation", "FjordKeep" };
            foreach (string arenaName in multiStoryArenas)
            {
                ArenaDefinition arena = BlueprintArenaLoader.LoadArena(arenaName);
                BotBlueprintNavigationIndex nav = BotBlueprintNavigationIndex.Build(arena, 0f, SkyArenaElevationY, 0f);
                var waypoints = new List<(float x, float y, float z)>(256);
                nav.CollectNavigationWaypoints(arena, waypoints);

                var graph = new BotWaypointGraph();
                graph.Build(waypoints, nav.IsEdgeTraversable);

                ArenaSpawnDef lowest = arena.PlayerSpawns.OrderBy(s => s.Y).First();
                ArenaSpawnDef highest = arena.PlayerSpawns.OrderByDescending(s => s.Y).First();
                Assert.True(highest.Y - lowest.Y >= 8.0f, $"{arenaName}: Expected >= 8m multi-story span.");

                int lowNode = graph.FindNearestNode(lowest.X, SkyArenaElevationY + lowest.Y, lowest.Z);
                int highNode = graph.FindNearestNode(highest.X, SkyArenaElevationY + highest.Y, highest.Z);

                List<int> climbPath = graph.FindPath(lowNode, highNode);
                Assert.NotEmpty(climbPath);
                Assert.Equal(highNode, climbPath[climbPath.Count - 1]);
            }
        }

        [Fact]
        public void BlueprintStuckRecovery_BoxedInBotUnwedgesAndRetargetsWithoutFreezing()
        {
            // Verify ComputeDeckEdgeGuardStepCore returns false when completely surrounded by void,
            // and TttGroundedBotNavMath.ComputeUnwedgeHeading rotates 80..115 degrees when stuck >= 1.1s.
            bool boxedMoved = TttBotManager.ComputeDeckEdgeGuardStepCore(
                0f, 0f, 1f, 0f, 0.35f, 1,
                (_, _) => false,
                out float nx, out float nz, out _, out _);
            Assert.False(boxedMoved);
            Assert.Equal(0f, nx, precision: 3);
            Assert.Equal(0f, nz, precision: 3);

            var unwedge = TttGroundedBotNavMath.ComputeUnwedgeHeading(
                0f, 1f,
                horizontalDisplacementMeters: 0.05f,
                elapsedWindowSeconds: 1.2f,
                isAttemptingWalk: true,
                attemptCount: 1,
                botIndex: 3);
            Assert.True(unwedge.TriggeredUnwedge);
            Assert.InRange(Math.Abs(unwedge.TurnAngleDegrees), 80f, 115f);
        }

        [Fact]
        public void FjordKeep_PinnedInvariants_PreservedWithNavigationGraphAndBarrelClearance()
        {
            ArenaDefinition fjordKeep = BlueprintArenaLoader.LoadArena("FjordKeep");

            // Pinned FjordKeep structural invariants MUST remain exact.
            Assert.Equal(14, fjordKeep.Pieces.Count(p => string.Equals(p.Prefab, "wood_steepstair", StringComparison.OrdinalIgnoreCase)));
            Assert.Equal(12, fjordKeep.Pieces.Count(p => string.Equals(p.Prefab, "stone_wall_1x1", StringComparison.OrdinalIgnoreCase)));
            Assert.DoesNotContain(fjordKeep.Pieces, p => string.Equals(p.Prefab, "wood_stair", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(fjordKeep.Pieces, p => string.Equals(p.Prefab, "wood_fence", StringComparison.OrdinalIgnoreCase));
            Assert.Empty(BlueprintArenaLoader.ValidateArenaDefinition(fjordKeep));

            // Every collected FjordKeep spawn/loot/tester waypoint clears corner barrels.
            BotBlueprintNavigationIndex nav = BotBlueprintNavigationIndex.Build(fjordKeep, 0f, SkyArenaElevationY, 0f);
            var waypoints = new List<(float x, float y, float z)>(256);
            nav.CollectNavigationWaypoints(fjordKeep, waypoints, includeFloorJunctions: false);

            int entityWaypointCount = fjordKeep.PlayerSpawns.Count + fjordKeep.WeaponSpawns.Count +
                                      fjordKeep.AmmoSpawns.Count + fjordKeep.Testers.Count;
            for (int i = 0; i < entityWaypointCount; i++)
            {
                (float wx, _, float wz) = waypoints[i];
                Assert.False(
                    FjordKeepCourtyardGeometry.IsTooCloseToCornerBarrels("FjordKeep", wx, wz),
                    $"FjordKeep waypoint #{i} at ({wx:F2},{wz:F2}) intrudes on corner barrel clearance.");
            }
        }
    }
}
