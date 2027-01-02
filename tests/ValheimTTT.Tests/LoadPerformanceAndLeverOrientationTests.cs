#nullable enable
using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ValheimTTT.Arena;
using ValheimTTT.Combat;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class LoadPerformanceAndLeverOrientationTests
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

        private static (float ForwardX, float ForwardZ) ForwardFromYawDegrees(float yawDegrees)
        {
            double rad = yawDegrees * (Math.PI / 180.0);
            return ((float)Math.Sin(rad), (float)Math.Cos(rad));
        }

        [Fact]
        public void ComputeFixtureInwardYawDegrees_FacesRoomInteriorAcrossAllFourCardinalWallsAndDiagonals()
        {
            // Cardinal walls around origin (0, 0):
            // +X wall -> faces -X (270 deg)
            float yawPlusX = TttSabotageFixtureMath.ComputeFixtureInwardYawDegrees(6f, 0f, 0f, 0f);
            Assert.Equal(270f, yawPlusX, precision: 3);
            (float fxPlusX, float fzPlusX) = ForwardFromYawDegrees(yawPlusX);
            Assert.Equal(-1f, fxPlusX, precision: 4);
            Assert.Equal(0f, fzPlusX, precision: 4);

            // -X wall -> faces +X (90 deg)
            float yawMinusX = TttSabotageFixtureMath.ComputeFixtureInwardYawDegrees(-6f, 0f, 0f, 0f);
            Assert.Equal(90f, yawMinusX, precision: 3);
            (float fxMinusX, float fzMinusX) = ForwardFromYawDegrees(yawMinusX);
            Assert.Equal(1f, fxMinusX, precision: 4);
            Assert.Equal(0f, fzMinusX, precision: 4);

            // +Z wall -> faces -Z (180 deg)
            float yawPlusZ = TttSabotageFixtureMath.ComputeFixtureInwardYawDegrees(0f, 6f, 0f, 0f);
            Assert.Equal(180f, yawPlusZ, precision: 3);
            (float fxPlusZ, float fzPlusZ) = ForwardFromYawDegrees(yawPlusZ);
            Assert.Equal(0f, fxPlusZ, precision: 4);
            Assert.Equal(-1f, fzPlusZ, precision: 4);

            // -Z wall -> faces +Z (0 deg)
            float yawMinusZ = TttSabotageFixtureMath.ComputeFixtureInwardYawDegrees(0f, -6f, 0f, 0f);
            Assert.Equal(0f, yawMinusZ, precision: 3);
            (float fxMinusZ, float fzMinusZ) = ForwardFromYawDegrees(yawMinusZ);
            Assert.Equal(0f, fxMinusZ, precision: 4);
            Assert.Equal(1f, fzMinusZ, precision: 4);

            // Non-origin room center (12.5, -7.25) across all 4 cardinal walls
            const float cx = 12.5f;
            const float cz = -7.25f;
            Assert.Equal(270f, TttSabotageFixtureMath.ComputeFixtureInwardYawDegrees(cx + 4f, cz, cx, cz), precision: 3);
            Assert.Equal(90f, TttSabotageFixtureMath.ComputeFixtureInwardYawDegrees(cx - 4f, cz, cx, cz), precision: 3);
            Assert.Equal(180f, TttSabotageFixtureMath.ComputeFixtureInwardYawDegrees(cx, cz + 4f, cx, cz), precision: 3);
            Assert.Equal(0f, TttSabotageFixtureMath.ComputeFixtureInwardYawDegrees(cx, cz - 4f, cx, cz), precision: 3);

            // Diagonal fixture offset aligns local +Z directly toward room center
            const float diagX = 3.4f;
            const float diagZ = 2.8f;
            float diagYaw = TttSabotageFixtureMath.ComputeFixtureInwardYawDegrees(diagX, diagZ, 0f, 0f);
            (float dfx, float dfz) = ForwardFromYawDegrees(diagYaw);
            float invLen = 1f / (float)Math.Sqrt(diagX * diagX + diagZ * diagZ);
            float expectedX = -diagX * invLen;
            float expectedZ = -diagZ * invLen;
            float dot = dfx * expectedX + dfz * expectedZ;
            Assert.True(dot >= 0.9999f, $"Expected inward forward alignment dot >= 0.9999, got {dot:F6}.");

            // Coincident and non-finite inputs default cleanly to 0f
            Assert.Equal(0f, TttSabotageFixtureMath.ComputeFixtureInwardYawDegrees(5f, -3f, 5f, -3f), precision: 4);
            Assert.Equal(0f, TttSabotageFixtureMath.ComputeFixtureInwardYawDegrees(float.NaN, 0f, 0f, 0f), precision: 4);
            Assert.Equal(0f, TttSabotageFixtureMath.ComputeFixtureInwardYawDegrees(0f, float.PositiveInfinity, 0f, 0f), precision: 4);

            // Slim passable collider dimensions
            Assert.Equal(0.84f, TttSabotageFixtureMath.PassableColliderWidthMeters, precision: 3);
            Assert.Equal(2.10f, TttSabotageFixtureMath.BrazierWinchColliderHeightMeters, precision: 3);
            Assert.Equal(1.08f, TttSabotageFixtureMath.MeadCauldronColliderHeightMeters, precision: 3);
        }

        [Fact]
        public void BlueprintArenaLoader_RepeatLoadCacheParityAndMutationIsolationAcrossBuiltInArenas()
        {
            Assert.NotEmpty(BlueprintArenaLoader.BuiltInArenaNames);

            foreach (string arenaName in BlueprintArenaLoader.BuiltInArenaNames)
            {
                ArenaDefinition first = BlueprintArenaLoader.LoadArena(arenaName);
                ArenaDefinition second = BlueprintArenaLoader.LoadArena(arenaName);

                Assert.NotSame(first, second);
                Assert.Equal(first.Name, second.Name);
                Assert.Equal(first.Pieces.Count, second.Pieces.Count);
                Assert.Equal(first.SnapPoints.Count, second.SnapPoints.Count);
                Assert.Equal(first.PlayerSpawns.Count, second.PlayerSpawns.Count);
                Assert.Equal(first.WeaponSpawns.Count, second.WeaponSpawns.Count);
                Assert.Equal(first.AmmoSpawns.Count, second.AmmoSpawns.Count);
                Assert.Equal(first.Testers.Count, second.Testers.Count);
                Assert.Equal(first.TraitorButtons.Count, second.TraitorButtons.Count);
                Assert.True(first.Pieces.Count > 0, $"{arenaName} should have blueprint pieces.");

                for (int i = 0; i < first.Pieces.Count; i++)
                {
                    BlueprintPieceDef a = first.Pieces[i];
                    BlueprintPieceDef b = second.Pieces[i];
                    Assert.NotSame(a, b);
                    Assert.Equal(a.Prefab, b.Prefab);
                    Assert.Equal(a.Category, b.Category);
                    Assert.Equal(a.PosX, b.PosX);
                    Assert.Equal(a.PosY, b.PosY);
                    Assert.Equal(a.PosZ, b.PosZ);
                    Assert.Equal(a.RotX, b.RotX);
                    Assert.Equal(a.RotY, b.RotY);
                    Assert.Equal(a.RotZ, b.RotZ);
                    Assert.Equal(a.RotW, b.RotW);
                    Assert.Equal(a.AdditionalInfo, b.AdditionalInfo);
                    Assert.Equal(a.ScaleX, b.ScaleX);
                    Assert.Equal(a.ScaleY, b.ScaleY);
                    Assert.Equal(a.ScaleZ, b.ScaleZ);
                }

                for (int i = 0; i < first.PlayerSpawns.Count; i++)
                {
                    Assert.NotSame(first.PlayerSpawns[i], second.PlayerSpawns[i]);
                    Assert.Equal(first.PlayerSpawns[i].X, second.PlayerSpawns[i].X);
                    Assert.Equal(first.PlayerSpawns[i].Y, second.PlayerSpawns[i].Y);
                    Assert.Equal(first.PlayerSpawns[i].Z, second.PlayerSpawns[i].Z);
                    Assert.Equal(first.PlayerSpawns[i].Yaw, second.PlayerSpawns[i].Yaw);
                }

                for (int i = 0; i < first.TraitorButtons.Count; i++)
                {
                    Assert.NotSame(first.TraitorButtons[i], second.TraitorButtons[i]);
                    Assert.Equal(first.TraitorButtons[i].ButtonId, second.TraitorButtons[i].ButtonId);
                    Assert.Equal(first.TraitorButtons[i].Label, second.TraitorButtons[i].Label);
                    Assert.Equal(first.TraitorButtons[i].Action, second.TraitorButtons[i].Action);
                    Assert.Equal(first.TraitorButtons[i].TargetTag, second.TraitorButtons[i].TargetTag);
                }

                // Mutating a returned ArenaDefinition must NOT corrupt the cached template.
                first.Pieces[0].Prefab = "MUTATED_TEST_PREFAB";
                first.Pieces.Clear();
                first.PlayerSpawns.Clear();
                first.TraitorButtons.Clear();

                ArenaDefinition third = BlueprintArenaLoader.LoadArena(arenaName);
                Assert.Equal(second.Pieces.Count, third.Pieces.Count);
                Assert.Equal(second.Pieces[0].Prefab, third.Pieces[0].Prefab);
                Assert.Equal(second.PlayerSpawns.Count, third.PlayerSpawns.Count);
                Assert.Equal(second.TraitorButtons.Count, third.TraitorButtons.Count);
            }

            Assert.True(
                BlueprintArenaLoader.CachedBuiltInArenaCount >= BlueprintArenaLoader.BuiltInArenaNames.Length,
                $"Expected all {BlueprintArenaLoader.BuiltInArenaNames.Length} built-in arenas cached, found {BlueprintArenaLoader.CachedBuiltInArenaCount}.");
        }

        [Fact]
        public void SabotageFixtureAndArenaLoadPerformance_CecilAuditVerifiesSlimCollidersInwardYawAndBoundedQueries()
        {
            string dllPath = LocateValheimTttDll();
            using var modAssembly = AssemblyDefinition.ReadAssembly(dllPath, new ReaderParameters { ReadSymbols = false });

            TypeDefinition? fixtureType = modAssembly.MainModule.GetType("ValheimTTT.Combat.TttSabotageFixture");
            Assert.NotNull(fixtureType);

            MethodDefinition? fixtureYawMethod = fixtureType!.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "ComputeFixtureInwardYawDegrees", StringComparison.Ordinal));
            Assert.NotNull(fixtureYawMethod);
            Assert.True(fixtureYawMethod!.IsStatic && fixtureYawMethod.IsPublic && fixtureYawMethod.Parameters.Count == 4);
            Assert.True(
                fixtureYawMethod.Body.Instructions.Any(i =>
                    i.Operand is MethodReference mr &&
                    string.Equals(mr.DeclaringType?.Name, "TttSabotageFixtureMath", StringComparison.Ordinal) &&
                    string.Equals(mr.Name, "ComputeFixtureInwardYawDegrees", StringComparison.Ordinal)),
                "TttSabotageFixture.ComputeFixtureInwardYawDegrees must delegate to TttSabotageFixtureMath.ComputeFixtureInwardYawDegrees.");

            MethodDefinition? configCol = fixtureType.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "ConfigureInteractionCollider", StringComparison.Ordinal));
            Assert.NotNull(configCol);
            var floatLiterals = configCol!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(floatLiterals, f => Math.Abs(f - 0.84f) < 0.001f);
            Assert.Contains(floatLiterals, f => Math.Abs(f - 2.10f) < 0.001f);
            Assert.Contains(floatLiterals, f => Math.Abs(f - 1.08f) < 0.001f);
            Assert.DoesNotContain(floatLiterals, f => Math.Abs(f - 1.15f) < 0.001f);

            TypeDefinition? skyMgrType = modAssembly.MainModule.GetType("ValheimTTT.Arena.SkyArenaManager");
            Assert.NotNull(skyMgrType);

            MethodDefinition? spawnFixtures = skyMgrType!.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "SpawnGroundedSabotageFixtures", StringComparison.Ordinal));
            Assert.NotNull(spawnFixtures);
            Assert.True(
                spawnFixtures!.Body.Instructions.Any(i =>
                    i.Operand is MethodReference mr &&
                    string.Equals(mr.DeclaringType?.Name, "TttSabotageFixture", StringComparison.Ordinal) &&
                    string.Equals(mr.Name, "ComputeFixtureInwardYawDegrees", StringComparison.Ordinal)),
                "SkyArenaManager.SpawnGroundedSabotageFixtures must orient fixtures via TttSabotageFixture.ComputeFixtureInwardYawDegrees.");

            MethodDefinition? suppressVisuals = skyMgrType.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "SuppressOverlappingWorldVisualsIncremental", StringComparison.Ordinal));
            Assert.NotNull(suppressVisuals);
            Assert.True(
                suppressVisuals!.Body.Instructions.Any(i =>
                    i.Operand is MethodReference mr &&
                    string.Equals(mr.DeclaringType?.Name, "Physics", StringComparison.Ordinal) &&
                    string.Equals(mr.Name, "OverlapBox", StringComparison.Ordinal)),
                "SuppressOverlappingWorldVisualsIncremental must use bounded Physics.OverlapBox.");
            Assert.False(
                suppressVisuals.Body.Instructions.Any(i =>
                    i.Operand is MethodReference mr &&
                    string.Equals(mr.Name, "FindObjectsByType", StringComparison.Ordinal)),
                "SuppressOverlappingWorldVisualsIncremental must not perform full-world FindObjectsByType scans.");

            MethodDefinition? clearShrineVeg = skyMgrType.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "ClearOpenWorldShrineVegetation", StringComparison.Ordinal));
            Assert.NotNull(clearShrineVeg);
            Assert.True(
                clearShrineVeg!.Body.Instructions.Any(i =>
                    i.Operand is MethodReference mr &&
                    string.Equals(mr.DeclaringType?.Name, "Physics", StringComparison.Ordinal) &&
                    string.Equals(mr.Name, "OverlapSphere", StringComparison.Ordinal)),
                "ClearOpenWorldShrineVegetation must use bounded Physics.OverlapSphere.");
            Assert.False(
                clearShrineVeg.Body.Instructions.Any(i =>
                    i.Operand is MethodReference mr &&
                    string.Equals(mr.Name, "FindObjectsByType", StringComparison.Ordinal)),
                "ClearOpenWorldShrineVegetation must not perform full-world FindObjectsByType scans.");

            MethodDefinition? resolvePrefab = skyMgrType.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "ResolvePrefab", StringComparison.Ordinal));
            Assert.NotNull(resolvePrefab);
            Assert.True(
                resolvePrefab!.Body.Instructions.Any(i =>
                    i.Operand is FieldReference fr &&
                    string.Equals(fr.Name, "_prefabLookupCache", StringComparison.Ordinal)),
                "SkyArenaManager.ResolvePrefab must use _prefabLookupCache.");
            Assert.True(
                resolvePrefab.Body.Instructions.Any(i =>
                    i.Operand is FieldReference fr &&
                    string.Equals(fr.Name, "_cachedPrefabNetScene", StringComparison.Ordinal)),
                "SkyArenaManager.ResolvePrefab must scope _prefabLookupCache to _cachedPrefabNetScene.");
        }
    }
}
