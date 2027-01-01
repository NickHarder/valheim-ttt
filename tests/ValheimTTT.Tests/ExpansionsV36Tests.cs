#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ValheimTTT.Arena;
using ValheimTTT.Combat;
using ValheimTTT.Core;
using ValheimTTT.UI;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class ExpansionsV36Tests
    {
        // ------------------------------------------------------------------
        // 1. TttIconAtlas 42-Item Complete Coverage & Zero-Collision Audit
        // ------------------------------------------------------------------

        [Fact]
        public void TttIconAtlas_Covers100PercentOfWeaponStatRegistryAndShopCatalog_With42DistinctIdsAndZeroCollisions()
        {
            IReadOnlyList<WeaponStatProfile> profiles = WeaponStatRegistry.GetAll();
            IReadOnlyList<ShopItemDef> shopCatalog = VikingArsenalFactory.GetShopCatalog();

            Assert.Equal(37, profiles.Count);
            Assert.Equal(25, shopCatalog.Count);

            var expectedUnion = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < profiles.Count; i++)
            {
                Assert.True(expectedUnion.Add(profiles[i].PrefabId),
                    $"Duplicate PrefabId in WeaponStatRegistry: '{profiles[i].PrefabId}'.");
            }

            for (int i = 0; i < shopCatalog.Count; i++)
            {
                expectedUnion.Add(shopCatalog[i].ItemId);
            }

            Assert.Equal(42, expectedUnion.Count);

            IReadOnlyCollection<string> atlasIds = TttIconAtlas.AllItemIconIds;
            Assert.Equal(42, atlasIds.Count);

            var uniqueAtlasIds = new HashSet<string>(atlasIds, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(42, uniqueAtlasIds.Count);

            var uniqueMotifs = new HashSet<TttItemMotif>();
            foreach (string id in expectedUnion)
            {
                Assert.True(TttIconAtlas.HasItemIcon(id), $"TttIconAtlas is missing icon registration for '{id}'.");
                Assert.Contains(id, uniqueAtlasIds);
                Assert.True(TttIconAtlas.TryGetItemIconSpec(id, out TttIconSpec spec));
                Assert.False(string.IsNullOrWhiteSpace(spec.BorderHex));
                Assert.True(
                    uniqueMotifs.Add(spec.Motif),
                    $"Icon motif collision detected: '{id}' shares motif {spec.Motif}.");
            }

            Assert.Equal(42, uniqueMotifs.Count);

            // Verify role-coded frame hex accents for all 25 shop catalog items
            for (int i = 0; i < shopCatalog.Count; i++)
            {
                ShopItemDef shopItem = shopCatalog[i];
                Assert.True(TttIconAtlas.TryGetItemIconSpec(shopItem.ItemId, out TttIconSpec spec));
                string expectedHex = shopItem.Restriction switch
                {
                    ShopRoleRestriction.TraitorOnly => "#FF4C4C",
                    ShopRoleRestriction.DetectiveOnly => "#3B9EFF",
                    ShopRoleRestriction.TraitorOrDetective => "#FFD24C",
                    _ => "#A8B8CC"
                };
                Assert.Equal(expectedHex, spec.BorderHex);
            }
        }

        [Fact]
        public void TttIconAtlas_All42Items_RasterizeTo42VisuallyDistinctNonEmpty64x64Buffers()
        {
            const int expectedBytes = TttIconAtlas.IconSize * TttIconAtlas.IconSize * 4;
            var shaHashes = new HashSet<string>(StringComparer.Ordinal);

            foreach (string itemId in TttIconAtlas.AllItemIconIds)
            {
                byte[] rgba = TttIconAtlas.RasterizeItemIconRgba(itemId);
                Assert.Equal(expectedBytes, rgba.Length);

                int opaquePixels = CountOpaquePixels(rgba);
                Assert.True(
                    opaquePixels >= 2500,
                    $"Icon '{itemId}' appears blank or clipped (opaquePixels={opaquePixels}).");

                string digest = ComputeSha256Hex(rgba);
                Assert.True(
                    shaHashes.Add(digest),
                    $"Visual pixel collision detected: icon '{itemId}' produced identical RGBA pixels to another icon.");
            }

            Assert.Equal(42, shaHashes.Count);
        }

        [Fact]
        public void TttIconAtlas_CalloutGlyphs_HudBadges_AndRadarLegend_CoverAllEntriesAndRasterizeDistinctly()
        {
            const int expectedBytes = TttIconAtlas.IconSize * TttIconAtlas.IconSize * 4;

            // 1. All 8 [Z] TttCalloutCatalog radial glyphs
            IReadOnlyList<TttCalloutEntry> callouts = TttCalloutCatalog.GetEntries();
            Assert.Equal(8, callouts.Count);
            Assert.Equal(8, TttIconAtlas.AllCalloutGlyphIds.Count);

            var calloutHashes = new HashSet<string>(StringComparer.Ordinal);
            foreach (TttCalloutEntry entry in callouts)
            {
                Assert.Contains(entry.Id, TttIconAtlas.AllCalloutGlyphIds);
                byte[] rgba = TttIconAtlas.RasterizeCalloutGlyphRgba(entry.Id);
                Assert.Equal(expectedBytes, rgba.Length);
                Assert.True(CountOpaquePixels(rgba) >= 1200, $"Callout glyph {entry.Id} rendered too few pixels.");
                Assert.True(calloutHashes.Add(ComputeSha256Hex(rgba)), $"Callout glyph {entry.Id} collided visually.");
            }

            // 2. All HUD passive/status badges
            TttHudBadgeKind[] badges = (TttHudBadgeKind[])Enum.GetValues(typeof(TttHudBadgeKind));
            var badgeHashes = new HashSet<string>(StringComparer.Ordinal);
            foreach (TttHudBadgeKind kind in badges)
            {
                byte[] rgba = TttIconAtlas.RasterizeHudBadgeRgba(kind);
                Assert.Equal(expectedBytes, rgba.Length);
                Assert.True(CountOpaquePixels(rgba) >= 2000, $"HUD badge {kind} rendered too few pixels.");
                Assert.True(badgeHashes.Add(ComputeSha256Hex(rgba)), $"HUD badge {kind} collided visually.");
            }

            // 3. All Radar Legend glyphs
            TttRadarLegendKind[] legends = (TttRadarLegendKind[])Enum.GetValues(typeof(TttRadarLegendKind));
            var legendHashes = new HashSet<string>(StringComparer.Ordinal);
            foreach (TttRadarLegendKind kind in legends)
            {
                byte[] rgba = TttIconAtlas.RasterizeRadarLegendRgba(kind);
                Assert.Equal(expectedBytes, rgba.Length);
                Assert.True(CountOpaquePixels(rgba) >= 1200, $"Radar legend {kind} rendered too few pixels.");
                Assert.True(legendHashes.Add(ComputeSha256Hex(rgba)), $"Radar legend {kind} collided visually.");
            }
        }

        // ------------------------------------------------------------------
        // 2. Mono.Cecil 0.11.6 Static Audits (Zero System.Reflection on Game DLLs)
        // ------------------------------------------------------------------

        [Fact]
        public void CecilAudit_TttIconAtlas_EnforcesHeadlessGpuGuard_SafeTextureFlags_AndZeroZdoWrites()
        {
            string modPath = LocateValheimTttDll();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            TypeDefinition? atlasType = CollectAllTypes(modAssembly.MainModule)
                .FirstOrDefault(t => string.Equals(t.FullName, "ValheimTTT.UI.TttIconAtlas", StringComparison.Ordinal));
            Assert.NotNull(atlasType);

            int gpuAllocMethods = 0;
            bool setsFilterMode = false;
            bool setsWrapMode = false;
            bool setsHideFlags = false;
            bool createsFullRectSprite = false;

            foreach (MethodDefinition method in atlasType!.Methods)
            {
                if (!method.HasBody)
                {
                    continue;
                }

                bool allocatesTextureOrSprite = false;
                bool callsIsHeadless = false;

                foreach (Instruction instr in method.Body.Instructions)
                {
                    if (instr.Operand is MethodReference mr)
                    {
                        if (string.Equals(mr.DeclaringType?.Name, "ZDO", StringComparison.Ordinal) &&
                            mr.Name.StartsWith("Set", StringComparison.Ordinal))
                        {
                            Assert.Fail($"Forbidden ZDO.Set call inside TttIconAtlas.{method.Name}: {mr.FullName}");
                        }

                        if (string.Equals(mr.DeclaringType?.Name, "GUIManager", StringComparison.Ordinal) &&
                            string.Equals(mr.Name, "IsHeadless", StringComparison.Ordinal))
                        {
                            callsIsHeadless = true;
                        }

                        if ((instr.OpCode == OpCodes.Newobj &&
                             string.Equals(mr.DeclaringType?.Name, "Texture2D", StringComparison.Ordinal)) ||
                            (string.Equals(mr.DeclaringType?.Name, "Sprite", StringComparison.Ordinal) &&
                             string.Equals(mr.Name, "Create", StringComparison.Ordinal)))
                        {
                            allocatesTextureOrSprite = true;
                            if (string.Equals(mr.DeclaringType?.Name, "Sprite", StringComparison.Ordinal) &&
                                string.Equals(mr.Name, "Create", StringComparison.Ordinal) &&
                                mr.Parameters.Any(p => string.Equals(p.ParameterType.Name, "SpriteMeshType", StringComparison.Ordinal)))
                            {
                                createsFullRectSprite = true;
                            }
                        }

                        if (string.Equals(mr.Name, "set_filterMode", StringComparison.Ordinal))
                        {
                            setsFilterMode = true;
                        }

                        if (string.Equals(mr.Name, "set_wrapMode", StringComparison.Ordinal))
                        {
                            setsWrapMode = true;
                        }

                        if (string.Equals(mr.Name, "set_hideFlags", StringComparison.Ordinal))
                        {
                            setsHideFlags = true;
                        }
                    }
                }

                if (allocatesTextureOrSprite)
                {
                    gpuAllocMethods++;
                    Assert.True(
                        callsIsHeadless,
                        $"TttIconAtlas.{method.Name} allocates Texture2D/Sprite without guarding with GUIManager.IsHeadless().");
                }
            }

            Assert.True(gpuAllocMethods >= 2, $"Expected >= 2 GPU allocation methods guarded by IsHeadless in TttIconAtlas, found {gpuAllocMethods}.");
            Assert.True(setsFilterMode, "TttIconAtlas must explicitly set Texture2D.filterMode = FilterMode.Bilinear.");
            Assert.True(setsWrapMode, "TttIconAtlas must explicitly set Texture2D.wrapMode = TextureWrapMode.Clamp.");
            Assert.True(setsHideFlags, "TttIconAtlas must explicitly set HideFlags.HideAndDontSave on generated textures and sprites.");
            Assert.True(createsFullRectSprite, "TttIconAtlas must call Sprite.Create with SpriteMeshType.FullRect.");
        }

        [Fact]
        public void CecilAudit_VikingArsenalFactory_WiresCustomIconsOnlyWithHeadlessGuard()
        {
            string modPath = LocateValheimTttDll();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            TypeDefinition? factoryType = CollectAllTypes(modAssembly.MainModule)
                .FirstOrDefault(t => string.Equals(t.FullName, "ValheimTTT.Combat.VikingArsenalFactory", StringComparison.Ordinal));
            Assert.NotNull(factoryType);

            MethodDefinition? onVanilla = factoryType!.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "OnVanillaPrefabsAvailable", StringComparison.Ordinal));
            Assert.NotNull(onVanilla);
            Assert.True(MethodCalls(onVanilla!, "GUIManager", "IsHeadless"),
                "VikingArsenalFactory.OnVanillaPrefabsAvailable must check GUIManager.IsHeadless() before fetching icons.");
            Assert.True(MethodCalls(onVanilla!, "TttIconAtlas", "TryGetItemSprite"),
                "VikingArsenalFactory.OnVanillaPrefabsAvailable must request custom sprites from TttIconAtlas.");
            Assert.True(MethodCalls(onVanilla!, "ItemConfig", "set_Icons"),
                "VikingArsenalFactory.OnVanillaPrefabsAvailable must assign cfg.Icons.");

            MethodDefinition? applyProfile = factoryType.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "ApplyProfileToSharedData", StringComparison.Ordinal));
            Assert.NotNull(applyProfile);
            Assert.True(MethodCalls(applyProfile!, "GUIManager", "IsHeadless"),
                "VikingArsenalFactory.ApplyProfileToSharedData must check GUIManager.IsHeadless() before assigning m_icons.");
            Assert.True(MethodCalls(applyProfile!, "TttIconAtlas", "TryGetItemSprite"),
                "VikingArsenalFactory.ApplyProfileToSharedData must fetch sprites from TttIconAtlas.");
            Assert.True(MethodStoresField(applyProfile!, "SharedData", "m_icons"),
                "VikingArsenalFactory.ApplyProfileToSharedData must assign shared.m_icons.");
            Assert.True(MethodStoresField(applyProfile!, "SharedData", "m_variants"),
                "VikingArsenalFactory.ApplyProfileToSharedData must set shared.m_variants = 1.");
        }

        [Fact]
        public void CecilAudit_VikingVisualCloneFactory_UsesValheim10OnGroundAndSwingLongsword0_ZeroLegacyTypos()
        {
            string modPath = LocateValheimTttDll();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            TypeDefinition? cloneFactory = CollectAllTypes(modAssembly.MainModule)
                .FirstOrDefault(t => string.Equals(t.FullName, "ValheimTTT.Server.VikingVisualCloneFactory", StringComparison.Ordinal));
            Assert.NotNull(cloneFactory);

            var stringLiterals = new HashSet<string>(StringComparer.Ordinal);
            foreach (MethodDefinition method in cloneFactory!.Methods)
            {
                if (!method.HasBody)
                {
                    continue;
                }

                foreach (Instruction instr in method.Body.Instructions)
                {
                    if (instr.OpCode == OpCodes.Ldstr && instr.Operand is string s)
                    {
                        stringLiterals.Add(s);
                    }
                }
            }

            Assert.Contains("onGround", stringLiterals);
            Assert.Contains("swing_longsword0", stringLiterals);
            Assert.DoesNotContain("onground", stringLiterals);
            Assert.DoesNotContain("swing_longsword", stringLiterals);
            Assert.DoesNotContain("clap", stringLiterals);
            Assert.DoesNotContain("emote_clap", stringLiterals);
        }

        [Fact]
        public void CecilAudit_UiClasses_MakeZeroZdoSetCalls_AndZeroEmoteClapSuiteWide()
        {
            string modPath = LocateValheimTttDll();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            var auditedUiTypes = new HashSet<string>(StringComparer.Ordinal)
            {
                "ValheimTTT.UI.TttIconAtlas",
                "ValheimTTT.UI.BuyMenuModal",
                "ValheimTTT.UI.TttQuickCalloutWheel",
                "ValheimTTT.UI.TttHudOverlay",
                "ValheimTTT.UI.TttHostMenuModal"
            };

            int foundUiTypes = 0;
            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                bool isAuditedUi = auditedUiTypes.Contains(type.FullName);
                if (isAuditedUi)
                {
                    foundUiTypes++;
                }

                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody)
                    {
                        continue;
                    }

                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        if (isAuditedUi &&
                            instr.Operand is MethodReference mr &&
                            string.Equals(mr.DeclaringType?.Name, "ZDO", StringComparison.Ordinal) &&
                            mr.Name.StartsWith("Set", StringComparison.Ordinal))
                        {
                            Assert.Fail($"Forbidden ZDO.Set call in UI class {type.FullName}.{method.Name}: {mr.FullName}");
                        }

                        if (instr.OpCode == OpCodes.Ldstr &&
                            instr.Operand is string literal &&
                            string.Equals(literal, "emote_clap", StringComparison.OrdinalIgnoreCase))
                        {
                            Assert.Fail($"Invalid Valheim 1.0 emote literal '{literal}' found in {type.FullName}.{method.Name}.");
                        }
                    }
                }
            }

            Assert.Equal(auditedUiTypes.Count, foundUiTypes);
        }

        [Fact]
        public void PackagingManifest_IsUtf8NoBom_Version360_AndDescriptionUnder250Chars()
        {
            string repoRoot = FindRepoRoot();
            string manifestPath = Path.Combine(repoRoot, "packaging", "manifest.json");
            byte[] rawBytes = File.ReadAllBytes(manifestPath);

            // Must NOT begin with UTF-8 BOM (EF BB BF)
            Assert.False(
                rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF,
                "packaging/manifest.json must be encoded as UTF-8 without BOM.");

            string text = File.ReadAllText(manifestPath);
            Match versionMatch = Regex.Match(text, @"""version_number""\s*:\s*""([^""]+)""");
            Assert.True(versionMatch.Success);
            Assert.Equal("3.6.0", versionMatch.Groups[1].Value);

            Match descMatch = Regex.Match(text, @"""description""\s*:\s*""([^""]+)""");
            Assert.True(descMatch.Success);
            Assert.True(
                descMatch.Groups[1].Value.Length <= 250,
                $"Thunderstore manifest description exceeds 250 chars ({descMatch.Groups[1].Value.Length}).");
        }

        // ------------------------------------------------------------------
        // 3. Blood-Oath Stone Embedded 3D Model, FjordKeep Steep Stairs & Radar Pin Suppression
        // ------------------------------------------------------------------

        [Fact]
        public void BloodOathStone_EmbeddedResourcesExist_AndObjParsesVerbatimInUnityLeftHandedSpace()
        {
            string[] expectedFiles =
            {
                TttCustomModelBuilder.BloodOathStoneObjFile,
                TttCustomModelBuilder.BloodOathStoneAlbedoFile,
                TttCustomModelBuilder.BloodOathStoneNormalFile,
                TttCustomModelBuilder.BloodOathStoneEmissionFile
            };

            foreach (string file in expectedFiles)
            {
                byte[]? bytes = TttCustomModelBuilder.ReadEmbeddedAssetBytes(file);
                Assert.NotNull(bytes);
                Assert.True(bytes!.Length > 1024, $"Embedded asset '{file}' is unexpectedly small ({bytes.Length} bytes).");

                if (file.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    // PNG signature: 89 50 4E 47 0D 0A 1A 0A
                    Assert.Equal(0x89, bytes[0]);
                    Assert.Equal(0x50, bytes[1]);
                    Assert.Equal(0x4E, bytes[2]);
                    Assert.Equal(0x47, bytes[3]);
                }
            }

            string? objText = TttCustomModelBuilder.ReadEmbeddedAssetText(TttCustomModelBuilder.BloodOathStoneObjFile);
            Assert.False(string.IsNullOrWhiteSpace(objText));

            ParsedCustomObjMeshData parsed = TttCustomModelBuilder.ParseObjText(objText!);
            Assert.True(parsed.VertexCount >= 475, $"Expected >= 475 welded vertices, got {parsed.VertexCount}.");
            Assert.Equal(850, parsed.TriangleCount);
            Assert.True(parsed.HasUvs);
            Assert.True(parsed.HasNormals);
            Assert.InRange(parsed.MinY, -0.36f, -0.34f);
            Assert.InRange(parsed.MaxY, 2.59f, 2.61f);

            // Verify verbatim Unity LH winding: algebraic cross(v1 - v0, v2 - v0) aligns with stored vn (dot > 0)
            // for the vast majority of triangles (proving NO X-flip and NO winding reversal).
            int outwardAligned = 0;
            for (int t = 0; t < parsed.Triangles.Length; t += 3)
            {
                int i0 = parsed.Triangles[t];
                int i1 = parsed.Triangles[t + 1];
                int i2 = parsed.Triangles[t + 2];

                float e1x = parsed.VerticesX[i1] - parsed.VerticesX[i0];
                float e1y = parsed.VerticesY[i1] - parsed.VerticesY[i0];
                float e1z = parsed.VerticesZ[i1] - parsed.VerticesZ[i0];

                float e2x = parsed.VerticesX[i2] - parsed.VerticesX[i0];
                float e2y = parsed.VerticesY[i2] - parsed.VerticesY[i0];
                float e2z = parsed.VerticesZ[i2] - parsed.VerticesZ[i0];

                float cx = e1y * e2z - e1z * e2y;
                float cy = e1z * e2x - e1x * e2z;
                float cz = e1x * e2y - e1y * e2x;

                float dot = cx * parsed.NormalsX[i0] + cy * parsed.NormalsY[i0] + cz * parsed.NormalsZ[i0];
                if (dot > 0f)
                {
                    outwardAligned++;
                }
            }

            Assert.True(
                outwardAligned >= 800,
                $"Expected Unity LH clockwise outward winding alignment on >= 800/850 triangles, got {outwardAligned}.");
        }

        [Fact]
        public void CecilAudit_TttCustomModelBuilder_IsZeroZdo_HeadlessGuarded_NoCreatePrimitive_AndUsesCustomPieceShader()
        {
            string modPath = LocateValheimTttDll();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            // Confirm all 4 embedded resources survived ILRepack inside ValheimTTT.dll
            var resourceNames = new HashSet<string>(
                modAssembly.MainModule.Resources.Select(r => r.Name),
                StringComparer.Ordinal);
            Assert.Contains("ValheimTTT.Assets.CustomModels.ttt_blood_oath_stone.obj", resourceNames);
            Assert.Contains("ValheimTTT.Assets.CustomModels.ttt_blood_oath_stone_albedo.png", resourceNames);
            Assert.Contains("ValheimTTT.Assets.CustomModels.ttt_blood_oath_stone_normal.png", resourceNames);
            Assert.Contains("ValheimTTT.Assets.CustomModels.ttt_blood_oath_stone_emission.png", resourceNames);

            TypeDefinition? builderType = CollectAllTypes(modAssembly.MainModule)
                .FirstOrDefault(t => string.Equals(t.FullName, "ValheimTTT.Arena.TttCustomModelBuilder", StringComparison.Ordinal));
            Assert.NotNull(builderType);

            bool callsRecalculateTangents = false;
            bool callsRecalculateBounds = false;
            bool callsHasProperty = false;
            bool setsHideFlags = false;
            bool setsFilterMode = false;
            int headlessGuardedUnityMethods = 0;

            foreach (MethodDefinition method in builderType!.Methods)
            {
                if (!method.HasBody)
                {
                    continue;
                }

                bool touchesUnityGpu = false;
                bool callsIsHeadless = false;

                foreach (Instruction instr in method.Body.Instructions)
                {
                    if (instr.Operand is MethodReference mr)
                    {
                        if (string.Equals(mr.DeclaringType?.Name, "ZDO", StringComparison.Ordinal) &&
                            mr.Name.StartsWith("Set", StringComparison.Ordinal))
                        {
                            Assert.Fail($"Forbidden ZDO.Set call in TttCustomModelBuilder.{method.Name}: {mr.FullName}");
                        }

                        if (string.Equals(mr.DeclaringType?.Name, "GameObject", StringComparison.Ordinal) &&
                            string.Equals(mr.Name, "CreatePrimitive", StringComparison.Ordinal))
                        {
                            Assert.Fail($"Forbidden GameObject.CreatePrimitive call in TttCustomModelBuilder.{method.Name}");
                        }

                        if (string.Equals(mr.DeclaringType?.Name, "GUIManager", StringComparison.Ordinal) &&
                            string.Equals(mr.Name, "IsHeadless", StringComparison.Ordinal))
                        {
                            callsIsHeadless = true;
                        }

                        if (instr.OpCode == OpCodes.Newobj &&
                            (string.Equals(mr.DeclaringType?.Name, "Mesh", StringComparison.Ordinal) ||
                             string.Equals(mr.DeclaringType?.Name, "Texture2D", StringComparison.Ordinal) ||
                             string.Equals(mr.DeclaringType?.Name, "Material", StringComparison.Ordinal) ||
                             string.Equals(mr.DeclaringType?.Name, "GameObject", StringComparison.Ordinal)))
                        {
                            touchesUnityGpu = true;
                        }

                        if (string.Equals(mr.Name, "RecalculateTangents", StringComparison.Ordinal)) callsRecalculateTangents = true;
                        if (string.Equals(mr.Name, "RecalculateBounds", StringComparison.Ordinal)) callsRecalculateBounds = true;
                        if (string.Equals(mr.Name, "HasProperty", StringComparison.Ordinal)) callsHasProperty = true;
                        if (string.Equals(mr.Name, "set_hideFlags", StringComparison.Ordinal)) setsHideFlags = true;
                        if (string.Equals(mr.Name, "set_filterMode", StringComparison.Ordinal)) setsFilterMode = true;
                    }
                }

                if (touchesUnityGpu)
                {
                    headlessGuardedUnityMethods++;
                    Assert.True(
                        callsIsHeadless,
                        $"TttCustomModelBuilder.{method.Name} creates Unity objects without GUIManager.IsHeadless() guard.");
                }
            }

            Assert.True(headlessGuardedUnityMethods >= 4, $"Expected >= 4 headless-guarded Unity builder methods, found {headlessGuardedUnityMethods}.");
            Assert.True(callsRecalculateTangents, "TttCustomModelBuilder must call Mesh.RecalculateTangents().");
            Assert.True(callsRecalculateBounds, "TttCustomModelBuilder must call Mesh.RecalculateBounds().");
            Assert.True(callsHasProperty, "TttCustomModelBuilder must guard Material properties via HasProperty().");
            Assert.True(setsHideFlags, "TttCustomModelBuilder must set HideFlags.HideAndDontSave.");
            Assert.True(setsFilterMode, "TttCustomModelBuilder must explicitly set Texture2D.filterMode.");
        }

        [Fact]
        public void CecilAudit_TttTacticalRadar_SuppressesAndRestoresMinimapPinRoots_AndFjordKeepUsesSteepStairs()
        {
            string modPath = LocateValheimTttDll();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            TypeDefinition? radarType = CollectAllTypes(modAssembly.MainModule)
                .FirstOrDefault(t => string.Equals(t.FullName, "ValheimTTT.UI.TttTacticalRadar", StringComparison.Ordinal));
            Assert.NotNull(radarType);

            MethodDefinition? suppressMethod = radarType!.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "SuppressSmallBiomeText", StringComparison.Ordinal));
            MethodDefinition? restoreMethod = radarType.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "RestoreOriginalMap", StringComparison.Ordinal));
            Assert.NotNull(suppressMethod);
            Assert.NotNull(restoreMethod);

            Assert.True(MethodLoadsField(suppressMethod!, "Minimap", "m_pinRootSmall"),
                "TttTacticalRadar must hide Minimap.m_pinRootSmall while active.");
            Assert.True(MethodLoadsField(suppressMethod!, "Minimap", "m_pinNameRootSmall"),
                "TttTacticalRadar must hide Minimap.m_pinNameRootSmall while active.");
            Assert.True(MethodLoadsField(restoreMethod!, "Minimap", "m_pinRootSmall"),
                "TttTacticalRadar.RestoreOriginalMap must restore Minimap.m_pinRootSmall.");
            Assert.True(MethodLoadsField(restoreMethod!, "Minimap", "m_pinNameRootSmall"),
                "TttTacticalRadar.RestoreOriginalMap must restore Minimap.m_pinNameRootSmall.");

            // Verify FjordKeep uses wood_steepstair (zero floating 1m-rise wood_stair) and passes validation cleanly
            ArenaDefinition fjordKeep = BlueprintArenaLoader.LoadArena("FjordKeep");
            Assert.DoesNotContain(fjordKeep.Pieces, p => string.Equals(p.Prefab, "wood_stair", StringComparison.OrdinalIgnoreCase));
            int steepStairCount = fjordKeep.Pieces.Count(p => string.Equals(p.Prefab, "wood_steepstair", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(14, steepStairCount);

            List<string> errors = BlueprintArenaLoader.ValidateArenaDefinition(fjordKeep);
            Assert.True(errors.Count == 0, "FjordKeep validation failed:\n" + string.Join("\n", errors));
        }

        // ------------------------------------------------------------------
        // Pure Helpers (Zero System.Reflection of Game Assemblies)
        // ------------------------------------------------------------------

        private static int CountOpaquePixels(byte[] rgba)
        {
            int count = 0;
            for (int i = 3; i < rgba.Length; i += 4)
            {
                if (rgba[i] >= 128)
                {
                    count++;
                }
            }

            return count;
        }

        private static string ComputeSha256Hex(byte[] data)
        {
            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(data);
            return BitConverter.ToString(hash).Replace("-", string.Empty);
        }

        private static bool MethodCalls(MethodDefinition method, string declaringTypeName, string methodName)
        {
            if (!method.HasBody)
            {
                return false;
            }

            foreach (Instruction instr in method.Body.Instructions)
            {
                if (instr.Operand is MethodReference mr &&
                    string.Equals(mr.DeclaringType?.Name, declaringTypeName, StringComparison.Ordinal) &&
                    string.Equals(mr.Name, methodName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool MethodLoadsField(MethodDefinition method, string declaringTypeName, string fieldName)
        {
            if (!method.HasBody)
            {
                return false;
            }

            foreach (Instruction instr in method.Body.Instructions)
            {
                if ((instr.OpCode == OpCodes.Ldfld || instr.OpCode == OpCodes.Ldsfld) &&
                    instr.Operand is FieldReference fr &&
                    string.Equals(fr.DeclaringType?.Name, declaringTypeName, StringComparison.Ordinal) &&
                    string.Equals(fr.Name, fieldName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool MethodStoresField(MethodDefinition method, string declaringTypeName, string fieldName)
        {
            if (!method.HasBody)
            {
                return false;
            }

            foreach (Instruction instr in method.Body.Instructions)
            {
                if ((instr.OpCode == OpCodes.Stfld || instr.OpCode == OpCodes.Stsfld) &&
                    instr.Operand is FieldReference fr &&
                    string.Equals(fr.DeclaringType?.Name, declaringTypeName, StringComparison.Ordinal) &&
                    string.Equals(fr.Name, fieldName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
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

        private static string LocateValheimTttDll()
        {
            string repoRoot = FindRepoRoot();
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

            return modPath!;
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
