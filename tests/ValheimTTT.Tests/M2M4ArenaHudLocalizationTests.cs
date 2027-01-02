using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using UnityEngine;
using ValheimTTT.Arena;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.UI;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class M2M4ArenaHudLocalizationTests
    {
        private static readonly HashSet<string> LegacyBrokenPrefabs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "blackmarble_wall_4x2",
            "piece_dvergr_wall_lantern",
            "piece_brazier_ceiling01",
            "piece_dvergr_lantern",
            "piece_brazierfloor01"
        };

        private static readonly HashSet<string> DoorPrefabs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "wood_door",
            "iron_gate",
            "darkwood_gate"
        };

        private static readonly HashSet<string> OneMeterRiseStairPrefabs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "wood_stair",
            "blackmarble_stair"
        };

        private static readonly string[] EnrichedBiomeArenas =
        {
            "MistlandsSanctum",
            "AshlandsCitadel",
            "DeepNorthBastion",
            "SunkenCatacombs",
            "DvergrExcavation"
        };

        private static readonly HashSet<string> ForbiddenRendererMaterialMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "get_material",
            "set_material",
            "get_materials",
            "set_materials"
        };

        private static string FindRepoRoot()
        {
            string?[] candidates = { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            foreach (string? start in candidates)
            {
                if (string.IsNullOrEmpty(start))
                {
                    continue;
                }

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
            foreach (TypeDefinition type in roots)
            {
                yield return type;
                foreach (TypeDefinition nested in EnumerateAllTypes(type.NestedTypes))
                {
                    yield return nested;
                }
            }
        }

        private static bool ImplementsInterface(TypeDefinition type, string interfaceName)
        {
            return type.Interfaces.Any(i => string.Equals(i.InterfaceType.Name, interfaceName, StringComparison.Ordinal));
        }

        private static bool HasParameterlessMethod(TypeDefinition type, string methodName)
        {
            return type.Methods.Any(m =>
                string.Equals(m.Name, methodName, StringComparison.Ordinal) &&
                m.Parameters.Count == 0);
        }

        private static bool CallsMethod(MethodDefinition method, string declaringTypeName, string methodName)
        {
            if (!method.HasBody)
            {
                return false;
            }

            return method.Body.Instructions.Any(i =>
                i.Operand is MethodReference mr &&
                string.Equals(mr.DeclaringType?.Name, declaringTypeName, StringComparison.Ordinal) &&
                string.Equals(mr.Name, methodName, StringComparison.Ordinal));
        }

        private static bool ContainsStringLiteral(MethodDefinition method, string substring)
        {
            if (!method.HasBody)
            {
                return false;
            }

            return method.Body.Instructions.Any(i =>
                i.OpCode == OpCodes.Ldstr &&
                i.Operand is string s &&
                s.IndexOf(substring, StringComparison.Ordinal) >= 0);
        }

        private static bool ReferencesKeyUseToken(
            MethodDefinition method,
            IReadOnlyDictionary<string, MethodDefinition> modMethodsByFullName)
        {
            if (!method.HasBody)
            {
                return false;
            }

            if (ContainsStringLiteral(method, "$KEY_Use"))
            {
                return true;
            }

            foreach (Instruction instr in method.Body.Instructions)
            {
                if (instr.Operand is MethodReference mr &&
                    modMethodsByFullName.TryGetValue(mr.FullName, out MethodDefinition? targetDef) &&
                    ContainsStringLiteral(targetDef, "$KEY_Use"))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsSolidWallPrefab(string prefab)
        {
            if (string.IsNullOrWhiteSpace(prefab))
            {
                return false;
            }

            if (prefab.Equals("blackmarble_2x2x2", StringComparison.OrdinalIgnoreCase) ||
                prefab.Equals("blackmarble_2x2x1", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (prefab.IndexOf("wall", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }

            string[] nonSolidKeywords =
            {
                "torch",
                "lantern",
                "banner",
                "sign",
                "stand",
                "arch",
                "door",
                "gate",
                "window",
                "shelf"
            };

            for (int i = 0; i < nonSolidKeywords.Length; i++)
            {
                if (prefab.IndexOf(nonSolidKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return false;
                }
            }

            return true;
        }

        private static (float HalfW, float HalfD, float Height) GetWallDimensions(string prefab)
        {
            string p = prefab.ToLowerInvariant();
            if (p.Contains("4x2")) return (2.0f, 0.5f, 2.0f);
            if (p.Contains("2x2x2")) return (1.0f, 1.0f, 2.0f);
            if (p.Contains("2x2x1")) return (1.0f, 1.0f, 1.0f);
            if (p.Contains("2x2")) return (1.0f, 0.5f, 2.0f);
            if (p.Contains("2x1")) return (1.0f, 0.5f, 1.0f);
            if (p.Contains("1x1")) return (0.5f, 0.5f, 1.0f);
            if (p.Contains("4x0.5")) return (2.0f, 0.25f, 0.5f);
            if (p.Contains("wood_wall_half")) return (1.0f, 0.2f, 1.0f);
            if (p.Contains("wood_wall") || p.Contains("darkwood_wall") || p.Contains("ashwood_wall"))
            {
                return (1.0f, 0.2f, 2.0f);
            }

            return (1.0f, 0.5f, 2.0f);
        }

        private static ((double X, double Z) Right, (double X, double Z) Forward) GetHorizontalYawAxes(BlueprintPieceDef piece)
        {
            double yaw = 2.0 * Math.Atan2(piece.RotY, piece.RotW);
            double cos = Math.Cos(yaw);
            double sin = Math.Sin(yaw);
            return ((cos, -sin), (sin, cos));
        }

        private static bool IsAuthenticBiomeFurnitureOrProp(string prefab)
        {
            if (string.IsNullOrWhiteSpace(prefab))
            {
                return false;
            }

            if (prefab.Equals("piece_dvergr_pole", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string[] structuralKeywords =
            {
                "wall",
                "floor",
                "roof",
                "stair",
                "beam",
                "pole",
                "pillar",
                "column",
                "arch",
                "gate",
                "door",
                "grate",
                "fence",
                "2x2x2",
                "2x2x1",
                "icecube",
                "sharpstakes"
            };

            for (int i = 0; i < structuralKeywords.Length; i++)
            {
                if (prefab.IndexOf(structuralKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool HasResolvePrefabMapping(
            MethodDefinition resolvePrefab,
            string legacyPrefab,
            string targetPrefab)
        {
            if (!resolvePrefab.HasBody)
            {
                return false;
            }

            var instructions = resolvePrefab.Body.Instructions;
            for (int i = 0; i < instructions.Count; i++)
            {
                if (instructions[i].OpCode != OpCodes.Ldstr ||
                    !string.Equals(instructions[i].Operand as string, legacyPrefab, StringComparison.Ordinal))
                {
                    continue;
                }

                // Scan ahead within this branch for ldstr targetPrefab followed by ZNetScene::GetPrefab.
                int limit = Math.Min(instructions.Count, i + 25);
                for (int j = i + 1; j < limit; j++)
                {
                    if (instructions[j].OpCode == OpCodes.Ldstr &&
                        string.Equals(instructions[j].Operand as string, targetPrefab, StringComparison.Ordinal))
                    {
                        for (int k = j + 1; k < Math.Min(instructions.Count, j + 5); k++)
                        {
                            if (instructions[k].Operand is MethodReference mr &&
                                string.Equals(mr.DeclaringType?.Name, "ZNetScene", StringComparison.Ordinal) &&
                                string.Equals(mr.Name, "GetPrefab", StringComparison.Ordinal))
                            {
                                return true;
                            }
                        }
                    }
                }
            }

            return false;
        }

        [Fact]
        public void AllEightArenas_ContainZeroLegacyBrokenPrefabs_AndPreserveTagsAndFjordKeepInvariants()
        {
            Assert.Equal(8, BlueprintArenaLoader.BuiltInArenaNames.Length);

            foreach (string arenaName in BlueprintArenaLoader.BuiltInArenaNames)
            {
                ArenaDefinition arena = BlueprintArenaLoader.LoadArena(arenaName);
                Assert.Equal(arenaName, arena.Name);

                List<string> legacyMatches = arena.Pieces
                    .Where(p => LegacyBrokenPrefabs.Contains(p.Prefab))
                    .Select(p => p.Prefab)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                Assert.True(
                    legacyMatches.Count == 0,
                    $"{arenaName} still contains legacy/broken prefab(s): {string.Join(", ", legacyMatches)}");

                List<string> validationErrors = BlueprintArenaLoader.ValidateArenaDefinition(arena);
                Assert.True(
                    validationErrors.Count == 0,
                    $"{arenaName} failed ValidateArenaDefinition:\n{string.Join("\n", validationErrors)}");

                var tags = new HashSet<string>(
                    arena.Pieces
                        .Where(p => !string.IsNullOrWhiteSpace(p.AdditionalInfo))
                        .Select(p => p.AdditionalInfo.Trim()),
                    StringComparer.OrdinalIgnoreCase);

                Assert.Contains("tester_lantern", tags);
                Assert.Contains("tester_gate", tags);

                if (arenaName.Equals("FjordKeep", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.Contains("chandelier_1", tags);
                    int steepStairCount = arena.Pieces.Count(p =>
                        p.Prefab.Equals("wood_steepstair", StringComparison.OrdinalIgnoreCase));
                    int stoneWall1x1Count = arena.Pieces.Count(p =>
                        p.Prefab.Equals("stone_wall_1x1", StringComparison.OrdinalIgnoreCase));
                    Assert.Equal(14, steepStairCount);
                    Assert.Equal(12, stoneWall1x1Count);
                }
                else if (arenaName.Equals("MistlandsSanctum", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.Contains("chandelier_library", tags);
                }
                else if (arenaName.Equals("DeepNorthBastion", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.Contains("chandelier_north_keep", tags);
                }
            }
        }

        [Fact]
        public void AllEightArenas_HaveZeroBlockedDoorways_AndZeroTwoMeterOneMeterRiseStairs()
        {
            var violations = new List<string>();

            foreach (string arenaName in BlueprintArenaLoader.BuiltInArenaNames)
            {
                ArenaDefinition arena = BlueprintArenaLoader.LoadArena(arenaName);

                // 1. Exact yaw-rotated local along/perp doorway pass-through clearance audit
                List<BlueprintPieceDef> doors = arena.Pieces
                    .Where(p => DoorPrefabs.Contains(p.Prefab))
                    .ToList();
                List<BlueprintPieceDef> solidWalls = arena.Pieces
                    .Where(p => IsSolidWallPrefab(p.Prefab))
                    .ToList();

                Assert.NotEmpty(doors);

                foreach (BlueprintPieceDef door in doors)
                {
                    var (doorRight, doorForward) = GetHorizontalYawAxes(door);

                    foreach (BlueprintPieceDef wall in solidWalls)
                    {
                        var (wallHalfW, wallHalfD, wallHeight) = GetWallDimensions(wall.Prefab);
                        float scaleW = Math.Max(0.1f, Math.Abs(wall.ScaleX));
                        float scaleH = Math.Max(0.1f, Math.Abs(wall.ScaleY));
                        float scaleD = Math.Max(0.1f, Math.Abs(wall.ScaleZ));
                        float effHalfW = wallHalfW * scaleW;
                        float effHalfD = wallHalfD * scaleD;
                        float effHeight = wallHeight * scaleH;

                        // Check vertical overlap with the 2m doorway pass-through height [doorY, doorY + 2m)
                        if (!(wall.PosY < door.PosY + 1.95f && (wall.PosY + effHeight) > door.PosY + 0.15f))
                        {
                            continue;
                        }

                        var (wallRight, wallForward) = GetHorizontalYawAxes(wall);
                        double dx = wall.PosX - door.PosX;
                        double dz = wall.PosZ - door.PosZ;
                        double dAlong = Math.Abs(dx * doorRight.X + dz * doorRight.Z);
                        double dPerp = Math.Abs(dx * doorForward.X + dz * doorForward.Z);

                        double projAlong =
                            Math.Abs(wallRight.X * doorRight.X + wallRight.Z * doorRight.Z) * effHalfW +
                            Math.Abs(wallForward.X * doorRight.X + wallForward.Z * doorRight.Z) * effHalfD;
                        double projPerp =
                            Math.Abs(wallRight.X * doorForward.X + wallRight.Z * doorForward.Z) * effHalfW +
                            Math.Abs(wallForward.X * doorForward.X + wallForward.Z * doorForward.Z) * effHalfD;

                        // A wall blocks the 2m pass-through opening if it intrudes inside along (-0.75..+0.75) and perp (-0.60..+0.60)
                        if (dAlong < 0.75 + projAlong && dPerp < 0.60 + projPerp)
                        {
                            violations.Add(
                                $"{arenaName}: Blocked doorway {door.Prefab}@({door.PosX:0.##},{door.PosY:0.##},{door.PosZ:0.##}) " +
                                $"overlapped by {wall.Prefab}@({wall.PosX:0.##},{wall.PosY:0.##},{wall.PosZ:0.##})");
                        }
                    }
                }

                // 2. Zero +2m-stepping 1m-rise stairs (wood_stair / blackmarble_stair); 1m-rise flights like DvergrExcavation remain valid
                List<BlueprintPieceDef> stairs = arena.Pieces
                    .Where(p => OneMeterRiseStairPrefabs.Contains(p.Prefab))
                    .ToList();

                for (int i = 0; i < stairs.Count; i++)
                {
                    BlueprintPieceDef lower = stairs[i];
                    for (int j = 0; j < stairs.Count; j++)
                    {
                        if (i == j)
                        {
                            continue;
                        }

                        BlueprintPieceDef upper = stairs[j];
                        float dy = upper.PosY - lower.PosY;
                        if (dy < 1.75f || dy > 2.25f)
                        {
                            continue;
                        }

                        double horiz = Math.Sqrt(
                            (upper.PosX - lower.PosX) * (upper.PosX - lower.PosX) +
                            (upper.PosZ - lower.PosZ) * (upper.PosZ - lower.PosZ));
                        if (horiz >= 1.5 && horiz <= 2.5)
                        {
                            violations.Add(
                                $"{arenaName}: Unclimbable +2m-stepping {lower.Prefab} flight from " +
                                $"({lower.PosX:0.##},{lower.PosY:0.##},{lower.PosZ:0.##}) to " +
                                $"({upper.PosX:0.##},{upper.PosY:0.##},{upper.PosZ:0.##})");
                        }
                    }
                }
            }

            Assert.True(
                violations.Count == 0,
                $"Found {violations.Count} doorway/stair geometry violation(s):\n{string.Join("\n", violations)}");
        }

        [Fact]
        public void EnrichedBiomeArenas_IncludeHearthsAndBiomeFurniture()
        {
            foreach (string arenaName in EnrichedBiomeArenas)
            {
                ArenaDefinition arena = BlueprintArenaLoader.LoadArena(arenaName);

                int hearthCount = arena.Pieces.Count(p =>
                    p.Prefab.Equals("hearth", StringComparison.OrdinalIgnoreCase));
                Assert.True(
                    hearthCount >= 1,
                    $"{arenaName}: Expected at least 1 'hearth', found {hearthCount}.");

                List<BlueprintPieceDef> furnitureAndProps = arena.Pieces
                    .Where(p => IsAuthenticBiomeFurnitureOrProp(p.Prefab))
                    .ToList();
                int distinctPropKinds = furnitureAndProps
                    .Select(p => p.Prefab)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count();

                Assert.True(
                    furnitureAndProps.Count >= 12,
                    $"{arenaName}: Expected substantial authentic biome furniture/props (>= 12), found {furnitureAndProps.Count}.");
                Assert.True(
                    distinctPropKinds >= 4,
                    $"{arenaName}: Expected at least 4 distinct authentic biome furniture/prop prefabs, found {distinctPropKinds}.");
            }
        }

        [Fact]
        public void HoverableLocalization_ResolvesKeyUseFallback_AndCecilVerifiesAllHoverablesAndZeroMaterialInUpdate()
        {
            // 1. Pure-C# localization fallback tests (zero raw "$KEY_Use" after fallback)
            string bloodRaw = TttInteractableTextFormatter.FormatBloodOathHoverText("READY", occupantsInRing: 1);
            Assert.Contains("$KEY_Use", bloodRaw);
            string bloodLocalized = TttInteractableTextFormatter.LocalizeHoverKeyFallback(bloodRaw);
            Assert.DoesNotContain("$KEY_Use", bloodLocalized);
            Assert.Contains("Blood-Oath Runestone", bloodLocalized);
            Assert.Contains("<b>E</b>", bloodLocalized);

            string divinerRaw = TttInteractableTextFormatter.FormatRunicDivinerHoverText();
            Assert.Contains("$KEY_Use", divinerRaw);
            string divinerLocalized = TttInteractableTextFormatter.LocalizeHoverKeyFallback(divinerRaw);
            Assert.DoesNotContain("$KEY_Use", divinerLocalized);
            Assert.Contains("Runic Diviner", divinerLocalized);
            Assert.Contains("<b>E</b>", divinerLocalized);

            Assert.Equal(string.Empty, TttInteractableTextFormatter.LocalizeHoverKeyFallback(string.Empty));

            // 2. Pure-C# Runic Diviner inward offset checks across yaw 0 / 90 / 180 / 270
            float[] yaws = { 0f, 90f, 180f, 270f };
            (float ExpectedX, float ExpectedZ)[] expectedOffsets =
            {
                (1.45f, 0.55f),
                (0.55f, -1.45f),
                (-1.45f, -0.55f),
                (-0.55f, 1.45f)
            };

            for (int i = 0; i < yaws.Length; i++)
            {
                (float ox, float oz) = SkyArenaManager.ComputeTesterAstrolabeLocalOffset(yaws[i]);
                Assert.Equal(expectedOffsets[i].ExpectedX, ox, precision: 3);
                Assert.Equal(expectedOffsets[i].ExpectedZ, oz, precision: 3);
                float mag = (float)Math.Sqrt(ox * ox + oz * oz);
                Assert.InRange(mag, 1.50f, 1.60f);
                Assert.True(mag < 2.0f, $"Runic Diviner offset magnitude {mag:F2}m must stay < 2.0m.");
            }

            // 3. Mono.Cecil static audit on ValheimTTT.dll (NEVER load assembly_valheim via System.Reflection)
            using var modAssembly = AssemblyDefinition.ReadAssembly(
                LocateValheimTttDll(),
                new ReaderParameters { ReadSymbols = false });

            List<TypeDefinition> allTypes = EnumerateAllTypes(modAssembly.MainModule.Types).ToList();
            var typesByFullName = allTypes.ToDictionary(t => t.FullName, t => t, StringComparer.Ordinal);
            var modMethodsByFullName = allTypes
                .SelectMany(t => t.Methods)
                .ToDictionary(m => m.FullName, m => m, StringComparer.Ordinal);

            // (a) Every Hoverable type implements all 3 Valheim 1.0 Hoverable methods
            List<TypeDefinition> hoverableTypes = allTypes
                .Where(t => ImplementsInterface(t, "Hoverable"))
                .ToList();
            Assert.NotEmpty(hoverableTypes);

            foreach (TypeDefinition hoverType in hoverableTypes)
            {
                Assert.True(HasParameterlessMethod(hoverType, "GetHoverText"), $"{hoverType.FullName} missing GetHoverText()");
                Assert.True(HasParameterlessMethod(hoverType, "GetHoverName"), $"{hoverType.FullName} missing GetHoverName()");
                Assert.True(HasParameterlessMethod(hoverType, "GetHoverOffset"), $"{hoverType.FullName} missing GetHoverOffset()");

                // (b) Every Hoverable.GetHoverText() that references "$KEY_Use" invokes Localization::Localize
                MethodDefinition getHoverText = hoverType.Methods.First(m =>
                    string.Equals(m.Name, "GetHoverText", StringComparison.Ordinal) &&
                    m.Parameters.Count == 0);

                if (ReferencesKeyUseToken(getHoverText, modMethodsByFullName))
                {
                    Assert.True(
                        CallsMethod(getHoverText, "Localization", "Localize"),
                        $"{hoverType.FullName}.GetHoverText() emits $KEY_Use but does not invoke Localization::Localize.");
                }
            }

            // Explicitly assert both Blood-Oath & Runic Diviner GetHoverText() invoke Localization::Localize
            Assert.True(typesByFullName.TryGetValue("ValheimTTT.Arena.TttBloodOathInteractable", out TypeDefinition? bloodType));
            Assert.True(typesByFullName.TryGetValue("ValheimTTT.Arena.TttRunicDivinerInteractable", out TypeDefinition? divinerType));
            Assert.True(CallsMethod(
                bloodType!.Methods.First(m => m.Name == "GetHoverText" && m.Parameters.Count == 0),
                "Localization",
                "Localize"));
            Assert.True(CallsMethod(
                divinerType!.Methods.First(m => m.Name == "GetHoverText" && m.Parameters.Count == 0),
                "Localization",
                "Localize"));

            // (c) SkyArenaManager.StripSmokeAndEnableInfiniteFuel: ZERO ZDO.Set* calls & configures fireplace fields
            Assert.True(typesByFullName.TryGetValue("ValheimTTT.Arena.SkyArenaManager", out TypeDefinition? skyMgrType));
            MethodDefinition? stripSmoke = skyMgrType!.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "StripSmokeAndEnableInfiniteFuel", StringComparison.Ordinal));
            Assert.NotNull(stripSmoke);
            Assert.True(stripSmoke!.HasBody);

            var touchedFireplaceFields = new HashSet<string>(StringComparer.Ordinal);
            foreach (Instruction instr in stripSmoke.Body.Instructions)
            {
                if (instr.Operand is MethodReference mr)
                {
                    Assert.False(
                        string.Equals(mr.DeclaringType?.Name, "ZDO", StringComparison.Ordinal) &&
                        mr.Name.StartsWith("Set", StringComparison.Ordinal),
                        $"Forbidden ZDO.Set* call ({mr.FullName}) inside StripSmokeAndEnableInfiniteFuel.");
                }
                else if (instr.Operand is FieldReference fr &&
                         string.Equals(fr.DeclaringType?.Name, "Fireplace", StringComparison.Ordinal))
                {
                    touchedFireplaceFields.Add(fr.Name);
                }
            }

            Assert.Contains("m_infiniteFuel", touchedFireplaceFields);
            Assert.Contains("m_disableCoverCheck", touchedFireplaceFields);
            Assert.Contains("m_blocked", touchedFireplaceFields);
            Assert.Contains("m_wet", touchedFireplaceFields);
            Assert.Contains("m_enabledObject", touchedFireplaceFields);

            // (d) SkyArenaManager.ResolvePrefab maps legacy prefabs to valid Valheim 1.0 prefabs
            MethodDefinition? resolvePrefab = skyMgrType.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "ResolvePrefab", StringComparison.Ordinal));
            Assert.NotNull(resolvePrefab);
            Assert.True(
                HasResolvePrefabMapping(resolvePrefab!, "blackmarble_wall_4x2", "blackmarble_2x2x2"),
                "SkyArenaManager.ResolvePrefab must map 'blackmarble_wall_4x2' -> 'blackmarble_2x2x2'.");
            Assert.True(
                HasResolvePrefabMapping(resolvePrefab!, "piece_brazier_ceiling01", "piece_brazierceiling01"),
                "SkyArenaManager.ResolvePrefab must map 'piece_brazier_ceiling01' -> 'piece_brazierceiling01'.");

            // (e) ZERO Update() or LateUpdate() methods across ALL types in ValheimTTT.dll touch Renderer.material(s)
            var materialViolations = new List<string>();
            foreach (TypeDefinition type in allTypes)
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody)
                    {
                        continue;
                    }

                    if (!string.Equals(method.Name, "Update", StringComparison.Ordinal) &&
                        !string.Equals(method.Name, "LateUpdate", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        if (instr.Operand is MethodReference mr &&
                            mr.DeclaringType != null &&
                            (string.Equals(mr.DeclaringType.Name, "Renderer", StringComparison.Ordinal) ||
                             mr.DeclaringType.Name.EndsWith("Renderer", StringComparison.Ordinal)) &&
                            ForbiddenRendererMaterialMethods.Contains(mr.Name))
                        {
                            materialViolations.Add($"{type.FullName}.{method.Name} -> {mr.FullName}");
                        }
                    }
                }
            }

            Assert.True(
                materialViolations.Count == 0,
                $"Forbidden Renderer.material/materials calls in Update/LateUpdate:\n{string.Join("\n", materialViolations)}");
        }

        [Fact]
        public void DynamicKeycaps_PrepBannerPalette_AndGuideRituals_ReflectReboundKeys()
        {
            // 1. TttConfig.FormatKeyCode coverage across letters, F-keys, digits, numpad, mouse, modifiers, arrows, punctuation
            Assert.Equal("M", TttConfig.FormatKeyCode(KeyCode.M));
            Assert.Equal("K", TttConfig.FormatKeyCode(KeyCode.K));
            Assert.Equal("F1", TttConfig.FormatKeyCode(KeyCode.F1));
            Assert.Equal("F6", TttConfig.FormatKeyCode(KeyCode.F6));
            Assert.Equal("F12", TttConfig.FormatKeyCode(KeyCode.F12));
            Assert.Equal("0", TttConfig.FormatKeyCode(KeyCode.Alpha0));
            Assert.Equal("7", TttConfig.FormatKeyCode(KeyCode.Alpha7));
            Assert.Equal("Num 0", TttConfig.FormatKeyCode(KeyCode.Keypad0));
            Assert.Equal("Num 9", TttConfig.FormatKeyCode(KeyCode.Keypad9));
            Assert.Equal("Num Enter", TttConfig.FormatKeyCode(KeyCode.KeypadEnter));
            Assert.Equal("LMB", TttConfig.FormatKeyCode(KeyCode.Mouse0));
            Assert.Equal("RMB", TttConfig.FormatKeyCode(KeyCode.Mouse1));
            Assert.Equal("MMB", TttConfig.FormatKeyCode(KeyCode.Mouse2));
            Assert.Equal("Mouse4", TttConfig.FormatKeyCode(KeyCode.Mouse3));
            Assert.Equal("Mouse5", TttConfig.FormatKeyCode(KeyCode.Mouse4));
            Assert.Equal("LShift", TttConfig.FormatKeyCode(KeyCode.LeftShift));
            Assert.Equal("RCtrl", TttConfig.FormatKeyCode(KeyCode.RightControl));
            Assert.Equal("LAlt", TttConfig.FormatKeyCode(KeyCode.LeftAlt));
            Assert.Equal("LCmd", TttConfig.FormatKeyCode(KeyCode.LeftCommand));
            Assert.Equal("Up", TttConfig.FormatKeyCode(KeyCode.UpArrow));
            Assert.Equal("Down", TttConfig.FormatKeyCode(KeyCode.DownArrow));
            Assert.Equal("Left", TttConfig.FormatKeyCode(KeyCode.LeftArrow));
            Assert.Equal("Right", TttConfig.FormatKeyCode(KeyCode.RightArrow));
            Assert.Equal("`", TttConfig.FormatKeyCode(KeyCode.BackQuote));
            Assert.Equal("-", TttConfig.FormatKeyCode(KeyCode.Minus));
            Assert.Equal("=", TttConfig.FormatKeyCode(KeyCode.Equals));
            Assert.Equal("[", TttConfig.FormatKeyCode(KeyCode.LeftBracket));
            Assert.Equal("]", TttConfig.FormatKeyCode(KeyCode.RightBracket));
            Assert.Equal("\\", TttConfig.FormatKeyCode(KeyCode.Backslash));
            Assert.Equal(";", TttConfig.FormatKeyCode(KeyCode.Semicolon));
            Assert.Equal("'", TttConfig.FormatKeyCode(KeyCode.Quote));
            Assert.Equal(",", TttConfig.FormatKeyCode(KeyCode.Comma));
            Assert.Equal(".", TttConfig.FormatKeyCode(KeyCode.Period));
            Assert.Equal("/", TttConfig.FormatKeyCode(KeyCode.Slash));

            // 2. FormatNewcomerRoleCue with rebound keys has ZERO stale [M]/[B]/[Z]/[F1]/[Y] tokens
            foreach (TttRole role in Enum.GetValues(typeof(TttRole)))
            {
                string rebound = TttHudOverlay.FormatNewcomerRoleCue(
                    role,
                    buyKey: "K",
                    disgKey: "G",
                    calloutKey: "C",
                    helpKey: "F2",
                    radioKey: "T");

                Assert.DoesNotContain("[M]", rebound);
                Assert.DoesNotContain("[B]", rebound);
                Assert.DoesNotContain("[Z]", rebound);
                Assert.DoesNotContain("[F1]", rebound);
                Assert.DoesNotContain("[Y]", rebound);
            }

            string traitorRebound = TttHudOverlay.FormatNewcomerRoleCue(TttRole.Traitor, "K", "G", "C", "F2", "T");
            Assert.Contains("[K] Armory", traitorRebound);
            Assert.Contains("[G] Disguiser", traitorRebound);

            string detectiveRebound = TttHudOverlay.FormatNewcomerRoleCue(TttRole.Detective, "K", "G", "C", "F2", "T");
            Assert.Contains("[K] Armory", detectiveRebound);
            Assert.Contains("[C]", detectiveRebound);

            string innocentRebound = TttHudOverlay.FormatNewcomerRoleCue(TttRole.Innocent, "K", "G", "C", "F2", "T");
            Assert.Contains("[C]", innocentRebound);
            Assert.Contains("[F2] Guide", innocentRebound);

            string infectedRebound = TttHudOverlay.FormatNewcomerRoleCue(TttRole.Infected, "K", "G", "C", "F2", "T");
            Assert.Contains("[T] Hive Radio", infectedRebound);
            Assert.Contains("[C]", infectedRebound);

            string hunterRebound = TttHudOverlay.FormatNewcomerRoleCue(TttRole.Hunter, "K", "G", "C", "F2", "T");
            Assert.Contains("[G]", hunterRebound);
            Assert.Contains("[F2] Guide", hunterRebound);

            string spectatorRebound = TttHudOverlay.FormatNewcomerRoleCue(TttRole.None, "K", "G", "C", "F2", "T");
            Assert.Contains("[F2] Role Guide", spectatorRebound);

            // 3. PrepBannerDarkWoodFillColor & PrepBannerGoldBorderColor contrast and linear-corrected oak darkness
            Color wood = TttHudOverlay.PrepBannerDarkWoodFillColor;
            Color gold = TttHudOverlay.PrepBannerGoldBorderColor;
            Assert.Equal(0.095f, wood.r, precision: 3);
            Assert.Equal(0.068f, wood.g, precision: 3);
            Assert.Equal(0.046f, wood.b, precision: 3);
            Assert.True(wood.a >= 0.90f);

            Assert.Equal(0.831f, gold.r, precision: 3);
            Assert.Equal(0.686f, gold.g, precision: 3);
            Assert.Equal(0.216f, gold.b, precision: 3);
            Assert.True(gold.a >= 0.95f);

            float linearWoodR = TttHudOverlay.SrgbChannelToImGuiLinear(wood.r);
            Assert.InRange(linearWoodR, 0.005f, 0.015f);

            float woodLum = 0.2126f * wood.r + 0.7152f * wood.g + 0.0722f * wood.b;
            float goldLum = 0.2126f * gold.r + 0.7152f * gold.g + 0.0722f * gold.b;
            Assert.True(goldLum / woodLum >= 8.0f, $"Expected high contrast gold-on-oak ratio >= 8x, got {goldLum / woodLum:F2}x.");

            // 4. TttHostMenuModal.BuildVoiceTroubleshootingHint reflects custom callout keybind
            string noMicRebound = TttHostMenuModal.BuildVoiceTroubleshootingHint("NO MIC", 2458, "C");
            Assert.Contains("[C]", noMicRebound);
            Assert.DoesNotContain("[Z]", noMicRebound);

            string handshakeRebound = TttHostMenuModal.BuildVoiceTroubleshootingHint("HANDSHAKING", 2458, "C");
            Assert.Contains("[C]", handshakeRebound);
            Assert.DoesNotContain("[Z]", handshakeRebound);

            string defaultHint = TttHostMenuModal.BuildVoiceTroubleshootingHint("NO MIC", 2458);
            Assert.Contains("[Z]", defaultHint);

            // 5. TttHostMenuModal Role Guide Arena Rituals & Role Card dynamic keycap substitution
            string rituals = TttHostMenuModal.BuildRoleGuideArenaRitualsText(dragKey: "R", bagKey: "U");
            Assert.Contains("Blood-Oath Runestone", rituals);
            Assert.Contains("Sapphire Blue = Innocent", rituals);
            Assert.Contains("Crimson Red = Traitor", rituals);
            Assert.Contains("sabotage", rituals, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Runic Diviner", rituals);
            Assert.Contains("15s cooldown", rituals);
            Assert.Contains("Corpse Inspection", rituals);
            Assert.Contains("[E]", rituals);
            Assert.Contains("Kneel", rituals, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("[LeftAlt+E]", rituals);
            Assert.Contains("[Hold R]", rituals);
            Assert.Contains("[U]", rituals);
            Assert.DoesNotContain("[Hold H]", rituals);
            Assert.DoesNotContain("[J]", rituals);

            string traitorTwist = TttHostMenuModal.FormatRoleCardSpecialTwist(
                "Buy covert gear & Fenrir Eclipse Blackout sabotage [Shop], trigger red [T] traps.",
                buyKey: "K",
                disgKey: "G");
            Assert.Contains("[K] Armory", traitorTwist);
            Assert.DoesNotContain("[Shop]", traitorTwist);

            string hunterTwist = TttHostMenuModal.FormatRoleCardSpecialTwist(
                "Toggle Shadow Cloak [Disguiser key] to become nearly invisible.",
                buyKey: "K",
                disgKey: "G");
            Assert.Contains("[G]", hunterTwist);
            Assert.DoesNotContain("[Disguiser key]", hunterTwist);
        }
    }
}
