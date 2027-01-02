using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ValheimTTT.Arena;
using ValheimTTT.Core;
using ValheimTTT.Server;
using ValheimTTT.UI;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class Round11AnimationsInteractablesAndSwarmPathingTests
    {
        private static string FindRepoRoot()
        {
            string?[] candidates = { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            foreach (string? start in candidates)
            {
                if (string.IsNullOrEmpty(start)) continue;
                var dir = new DirectoryInfo(start!);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "ValheimTTT.sln")))
                    {
                        return dir.FullName;
                    }
                    dir = dir.Parent;
                }
            }

            throw new DirectoryNotFoundException("Could not locate repository root containing ValheimTTT.sln.");
        }

        private static string LocateValheimTttDll()
        {
            string repoRoot = FindRepoRoot();
            bool preferRelease = AppContext.BaseDirectory.Contains(
                Path.DirectorySeparatorChar + "Release" + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);

            string[] configs = preferRelease
                ? new[] { "Release", "Debug" }
                : new[] { "Debug", "Release" };

            foreach (string cfg in configs)
            {
                string path = Path.Combine(repoRoot, "src", "ValheimTTT", "bin", cfg, "net48", "ValheimTTT.dll");
                if (File.Exists(path))
                {
                    return path;
                }
            }

            throw new FileNotFoundException("Could not locate compiled net48 ValheimTTT.dll.");
        }

        private static IEnumerable<TypeDefinition> EnumerateAllTypes(IEnumerable<TypeDefinition> roots)
        {
            foreach (TypeDefinition t in roots)
            {
                yield return t;
                foreach (TypeDefinition nested in EnumerateAllTypes(t.NestedTypes))
                {
                    yield return nested;
                }
            }
        }

        private static bool ImplementsInterface(TypeDefinition type, string ifaceName)
        {
            return type.Interfaces.Any(i => string.Equals(i.InterfaceType.Name, ifaceName, StringComparison.Ordinal));
        }

        private static bool HasParameterlessMethod(TypeDefinition type, string methodName)
        {
            return type.Methods.Any(m =>
                string.Equals(m.Name, methodName, StringComparison.Ordinal) &&
                m.Parameters.Count == 0);
        }

        private static bool CallsMethod(MethodDefinition method, string declaringTypeName, string methodName)
        {
            if (!method.HasBody) return false;
            return method.Body.Instructions.Any(i =>
                i.Operand is MethodReference mr &&
                string.Equals(mr.DeclaringType?.Name, declaringTypeName, StringComparison.Ordinal) &&
                string.Equals(mr.Name, methodName, StringComparison.Ordinal));
        }

        [Fact]
        public void AstrolabeObjPartition_SplitsBaseAndRotorCleanlyAroundRingOrigin()
        {
            string? objText = TttCustomModelBuilder.ReadEmbeddedAssetText(TttCustomModelBuilder.DetectiveAstrolabeObjFile);
            Assert.False(string.IsNullOrWhiteSpace(objText));

            ParsedCustomObjMeshData parsed = TttCustomModelBuilder.ParseObjText(objText!);
            TttCustomModelBuilder.PartitionAstrolabeObjTriangles(
                parsed,
                out ParsedCustomObjMeshData baseData,
                out ParsedCustomObjMeshData rotorData);

            Assert.True(baseData.TriangleCount > 0, "Expected stationary base triangles in astrolabe OBJ.");
            Assert.True(rotorData.TriangleCount > 0, "Expected upper celestial rotor triangles in astrolabe OBJ.");
            Assert.Equal(parsed.TriangleCount, baseData.TriangleCount + rotorData.TriangleCount);

            // Rotor vertices are translated by -AstrolabeRotorOriginY (0.92f) so local origin is ring center.
            Assert.InRange(rotorData.MinY, -0.60f, 0.05f);
            Assert.InRange(rotorData.MaxY, 0.05f, 0.50f);

            // Synthetic low-Y mesh must cleanly yield 0 rotor triangles for single-mesh fallback.
            const string flatObj = "v 0 0.1 0\nv 1 0.1 0\nv 0 0.2 1\nf 1 2 3\n";
            ParsedCustomObjMeshData flatParsed = TttCustomModelBuilder.ParseObjText(flatObj);
            TttCustomModelBuilder.PartitionAstrolabeObjTriangles(flatParsed, out var flatBase, out var flatRotor);
            Assert.Equal(1, flatBase.TriangleCount);
            Assert.Equal(0, flatRotor.TriangleCount);
        }

        [Fact]
        public void CecilAudit_Round11AnimatorsAndInteractables_AreValidThreeMethodHoverablesWithZeroZdoWrites()
        {
            using var modAssembly = AssemblyDefinition.ReadAssembly(
                LocateValheimTttDll(),
                new ReaderParameters { ReadSymbols = false });

            var allTypes = EnumerateAllTypes(modAssembly.MainModule.Types)
                .ToDictionary(t => t.FullName, t => t, StringComparer.Ordinal);

            // 1. TttAstrolabeAnimator
            Assert.True(allTypes.TryGetValue("ValheimTTT.Arena.TttAstrolabeAnimator", out TypeDefinition? astrolabeAnim));
            Assert.Contains(astrolabeAnim!.Methods, m => m.Name == "TriggerPulse" && m.IsPublic);
            Assert.Contains(astrolabeAnim.Methods, m => m.Name == "Update");

            // 2. TttBloodOathAnimator
            Assert.True(allTypes.TryGetValue("ValheimTTT.Arena.TttBloodOathAnimator", out TypeDefinition? bloodOathAnim));
            Assert.Contains(bloodOathAnim!.Methods, m => m.Name == "NotifyScanStartedAll" && m.IsPublic);
            Assert.Contains(bloodOathAnim.Methods, m => m.Name == "NotifyTesterResultAll" && m.IsPublic);
            Assert.Contains(bloodOathAnim.Methods, m => m.Name == "BeginChargingSurge" && m.IsPublic);
            Assert.Contains(bloodOathAnim.Methods, m => m.Name == "ApplyVerdictShift" && m.IsPublic);

            // 3. TttBloodOathInteractable — 3-method Valheim 1.0 Hoverable + Interactable
            Assert.True(allTypes.TryGetValue("ValheimTTT.Arena.TttBloodOathInteractable", out TypeDefinition? bloodOathInteract));
            Assert.True(ImplementsInterface(bloodOathInteract!, "Hoverable"));
            Assert.True(ImplementsInterface(bloodOathInteract!, "Interactable"));
            Assert.True(HasParameterlessMethod(bloodOathInteract!, "GetHoverText"));
            Assert.True(HasParameterlessMethod(bloodOathInteract!, "GetHoverName"));
            Assert.True(HasParameterlessMethod(bloodOathInteract!, "GetHoverOffset"));

            MethodDefinition? bloodInteractMethod = bloodOathInteract!.Methods.FirstOrDefault(m => m.Name == "Interact");
            Assert.NotNull(bloodInteractMethod);
            Assert.True(CallsMethod(bloodInteractMethod!, "FgdEntityRuntime", "TryTriggerNearestTesterLocal"));

            // 4. TttRunicDivinerInteractable — 3-method Valheim 1.0 Hoverable + Interactable
            Assert.True(allTypes.TryGetValue("ValheimTTT.Arena.TttRunicDivinerInteractable", out TypeDefinition? divinerInteract));
            Assert.True(ImplementsInterface(divinerInteract!, "Hoverable"));
            Assert.True(ImplementsInterface(divinerInteract!, "Interactable"));
            Assert.True(HasParameterlessMethod(divinerInteract!, "GetHoverText"));
            Assert.True(HasParameterlessMethod(divinerInteract!, "GetHoverName"));
            Assert.True(HasParameterlessMethod(divinerInteract!, "GetHoverOffset"));

            MethodDefinition? divinerInteractMethod = divinerInteract!.Methods.FirstOrDefault(m => m.Name == "Interact");
            Assert.NotNull(divinerInteractMethod);
            Assert.True(CallsMethod(divinerInteractMethod!, "TttAstrolabeAnimator", "TriggerPulse"));

            // 5. Verify zero unauthorized ZDO.Set*, zero CreatePrimitive, zero Time.timeScale, zero ZNet.IsDedicated across Round 11 classes
            TypeDefinition[] auditedTypes = { astrolabeAnim, bloodOathAnim, bloodOathInteract, divinerInteract };
            foreach (TypeDefinition type in auditedTypes)
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        if (instr.Operand is MethodReference mr)
                        {
                            Assert.False(
                                string.Equals(mr.DeclaringType?.Name, "ZDO", StringComparison.Ordinal) &&
                                mr.Name.StartsWith("Set", StringComparison.Ordinal),
                                $"Forbidden ZDO.Set call in {type.FullName}.{method.Name}");
                            Assert.False(
                                string.Equals(mr.DeclaringType?.Name, "GameObject", StringComparison.Ordinal) &&
                                string.Equals(mr.Name, "CreatePrimitive", StringComparison.Ordinal),
                                $"Forbidden CreatePrimitive call in {type.FullName}.{method.Name}");
                            Assert.False(
                                string.Equals(mr.DeclaringType?.Name, "Time", StringComparison.Ordinal) &&
                                string.Equals(mr.Name, "set_timeScale", StringComparison.Ordinal),
                                $"Forbidden Time.timeScale write in {type.FullName}.{method.Name}");
                            Assert.False(
                                string.Equals(mr.DeclaringType?.Name, "ZNet", StringComparison.Ordinal) &&
                                string.Equals(mr.Name, "IsDedicated", StringComparison.Ordinal),
                                $"Forbidden ZNet.IsDedicated call in {type.FullName}.{method.Name}");
                        }
                    }
                }
            }

            // 6. Verify crime-scene circling raven explicitly sets fireEvents=false while keeping Animator enabled
            Assert.True(allTypes.TryGetValue("ValheimTTT.Combat.TttValheimTwistsRuntime", out TypeDefinition? twistsType));
            MethodDefinition? spawnCrimeScene = twistsType!.Methods.FirstOrDefault(m => m.Name == "SpawnCorpseCrimeSceneDressing");
            Assert.NotNull(spawnCrimeScene);
            Assert.True(CallsMethod(spawnCrimeScene!, "Animator", "set_fireEvents"));
        }

        [Fact]
        public void HudPhaseGuidanceAndNewcomerCues_ShowTraitorAllModesPrepAndGroundedWaitLabel()
        {
            Assert.True(TttHudOverlay.ShouldShowNewcomerCue(TttRole.Traitor, TttGameMode.ClassicTtt));
            Assert.True(TttHudOverlay.ShouldShowNewcomerCue(TttRole.Traitor, TttGameMode.JackalHunt));
            Assert.True(TttHudOverlay.ShouldShowNewcomerCue(TttRole.Traitor, TttGameMode.Murder));
            Assert.True(TttHudOverlay.ShouldShowNewcomerCue(TttRole.Innocent, TttGameMode.Murder));
            Assert.True(TttHudOverlay.ShouldShowNewcomerCue(TttRole.Innocent, TttGameMode.Duel));
            Assert.True(TttHudOverlay.ShouldShowNewcomerCue(TttRole.Innocent, TttGameMode.Infection));
            Assert.True(TttHudOverlay.ShouldShowNewcomerCue(TttRole.Innocent, TttGameMode.Hunter));
            Assert.False(TttHudOverlay.ShouldShowNewcomerCue(TttRole.None, TttGameMode.ClassicTtt));

            string prepBanner = TttHudOverlay.FormatPrepPhaseGuidanceBanner(12.2f);
            Assert.Contains("PREP PHASE", prepBanner);
            Assert.Contains("Scavenge weapons", prepBanner);
            Assert.Contains("13s", prepBanner);

            string groundedWait = TttHudOverlay.FormatWaitLobbyHeadline(isGroundedOpenWorld: true, players: 3, minPlayers: 4);
            Assert.Equal("WAITING FOR VIKINGS (3 / 4)", groundedWait);

            string skyWait = TttHudOverlay.FormatWaitLobbyHeadline(isGroundedOpenWorld: false, players: 2, minPlayers: 4);
            Assert.Equal("WAITING IN SKY LOBBY (2 / 4)", skyWait);

            string bloodOathHover = TttInteractableTextFormatter.FormatBloodOathHoverText("READY", occupantsInRing: 1);
            Assert.Contains("Blood-Oath Runestone", bloodOathHover);
            Assert.Contains("1/1 Viking in Ring", bloodOathHover);
            Assert.Contains("$KEY_Use", bloodOathHover);
            Assert.Contains("Blue = Innocent, Red = Traitor", bloodOathHover);

            string outdoorPrompt = TttInteractableTextFormatter.FormatTesterProximityPrompt(
                useBloodOathVenueName: true,
                isScanning: false,
                cooldownRemainingSeconds: 0f,
                occupantsInRing: 0);
            Assert.Contains("Blood-Oath Runestone", outdoorPrompt);
            Assert.Contains("READY", outdoorPrompt);
            Assert.Contains("0/1 Viking in Ring", outdoorPrompt);

            string scanningPrompt = TttInteractableTextFormatter.FormatTesterProximityPrompt(
                useBloodOathVenueName: true,
                isScanning: true,
                cooldownRemainingSeconds: 0f,
                occupantsInRing: 1);
            Assert.Contains("SCANNING...", scanningPrompt);
        }

        [Fact]
        public void AuthenticNorseBotNames_PreserveLegacyBotPrefixAdminLookup()
        {
            var fsm = new RoundStateMachine();
            fsm.Settings.MinPlayers = 4;
            fsm.Settings.PersistKarmaJson = false;
            fsm.Initialize();

            const ulong adminId = 76561198099990001UL;
            fsm.AddOrUpdateSessionForTest(adminId, 1L, "HostJarl", 1000);

            var bots = new TttBotManager();
            int spawned = bots.SpawnBotSessionsForTest(fsm, 6);
            Assert.Equal(6, spawned);

            ulong bot1Id = TttBotManager.ComputeBotSteamId(1);
            ulong bot2Id = TttBotManager.ComputeBotSteamId(2);
            ulong bot3Id = TttBotManager.ComputeBotSteamId(3);
            Assert.Equal("Erik", fsm.Sessions[bot1Id].PlayerName);
            Assert.Equal("Freya", fsm.Sessions[bot2Id].PlayerName);
            Assert.Equal("Ragnar", fsm.Sessions[bot3Id].PlayerName);
            Assert.All(bots.GetActiveBotSteamIds(), id =>
                Assert.False(fsm.Sessions[id].PlayerName.StartsWith("Bot ", StringComparison.OrdinalIgnoreCase)));

            fsm.ForceStartPrepForTest();
            fsm.ForceStartActiveForTest();

            // Legacy "Bot Erik" lookup must continue to resolve "Erik" for ForceRole and AddCredits
            (bool okLegacy, string msgLegacy) = TttAdminCommands.ExecuteServerAdminCommandCore(
                fsm, adminId, AdminCommandType.ForceRole, "Jester", "Bot Erik", bots);
            Assert.True(okLegacy, msgLegacy);
            Assert.Equal(TttRole.Jester, fsm.Sessions[bot1Id].Role);

            // Authentic bare name lookup must also resolve cleanly
            (bool okDirect, string msgDirect) = TttAdminCommands.ExecuteServerAdminCommandCore(
                fsm, adminId, AdminCommandType.ForceRole, "Detective", "Freya", bots);
            Assert.True(okDirect, msgDirect);
            Assert.Equal(TttRole.Detective, fsm.Sessions[bot2Id].Role);
        }

        [Fact]
        public void FjordKeepBarrelClearance_BotKneel_RandomizedPause_AndSwarmWallDeckGuards()
        {
            // 1. FjordKeep corner barrel clearance >= 1.6m
            (float safeX, float safeZ) = FjordKeepCourtyardGeometry.PushClearOfCornerBarrels("FjordKeep", -9.4f, -35.6f);
            Assert.False(FjordKeepCourtyardGeometry.IsTooCloseToCornerBarrels("FjordKeep", safeX, safeZ));

            // 2. EmoteKneel resolves to emote_kneel
            Assert.Equal("emote_kneel", TttBotManager.ResolveBotEmoteTrigger(TttBotManager.EmoteKneel));

            // 3. Randomized waypoint pause stays in [0.25, 0.85] and varies
            var seenPauses = new HashSet<float>();
            for (int cursor = 1; cursor <= 8; cursor++)
            {
                float pause = TttBotManager.ComputeRandomizedWaypointPauseSeconds(botIndex: 2, waypointCursor: cursor);
                Assert.InRange(pause, 0.25f, 0.85f);
                seenPauses.Add(pause);
            }
            Assert.True(seenPauses.Count >= 4, "Expected varied randomized waypoint pause durations.");

            // 4. Melee visual weapon sync never selects a bow or crossbow
            string meleeClassic = TttBotManager.ResolveBotMeleeVisualPrefab(TttGameMode.ClassicTtt, TttRole.Innocent, isDraugrThrall: false);
            Assert.False(TttBotManager.IsBotRangedWeapon(meleeClassic));
            string meleeThrall = TttBotManager.ResolveBotMeleeVisualPrefab(TttGameMode.ClassicTtt, TttRole.Traitor, isDraugrThrall: true);
            Assert.Equal(TttWeaponIds.DraugrClaws, meleeThrall);

            // 5. Blocked-LOS pursuit routes through BotWaypointGraph instead of walking straight through walls
            var graph = new BotWaypointGraph();
            graph.Build(new (float x, float y, float z)[]
            {
                (0f, 0f, 0f),    // 0: bot room
                (0f, 0f, 8f),    // 1: doorway corridor
                (8f, 0f, 8f),    // 2: target room
            }, edgeValidator: (x1, _, z1, x2, _, z2) =>
            {
                // Solid wall between (0,0) and (8,8) — only allow 0<->1 and 1<->2
                return !(Math.Abs(x1 - x2) > 4f && Math.Abs(z1 - z2) > 4f);
            });

            var pursuitQueue = new List<int>();
            (float gx, _, float gz, bool usedWp) = TttBotManager.ComputePursuitMoveTargetCore(
                graph,
                agentX: 0.2f, agentY: 0f, agentZ: 0.2f,
                targetX: 8.2f, targetY: 0f, targetZ: 8.1f,
                hasDirectLos: false,
                pursuitQueue,
                nodeIdx => nodeIdx == 2);

            Assert.True(usedWp, "Wall-blocked pursuit must route via BotWaypointGraph.");
            Assert.InRange(gx, -0.5f, 0.5f);
            Assert.InRange(gz, 7.5f, 8.5f);

            // 6. Deck-edge downward floor guard prevents walking off a ship deck into the void
            bool steppedOff = TttBotManager.ComputeDeckEdgeGuardStepCore(
                posX: 4.9f,
                posZ: 0f,
                dirX: 1f,
                dirZ: 0f,
                moveDist: 0.5f,
                turnBiasSign: 1,
                hasSolidFloorAt: (px, pz) => px <= 5.0f && Math.Abs(pz) <= 4.0f,
                out float nextX,
                out float nextZ,
                out _,
                out _);

            Assert.True(steppedOff, "Should steer along deck edge rather than freezing when lateral deck tiles exist.");
            Assert.True(nextX <= 5.0f, $"Bot must never step past deck edge X=5.0 (stepped to X={nextX:F2}).");
            Assert.True(Math.Abs(nextZ) > 0.1f, "Bot should deflect parallel to deck edge.");
        }
    }
}
