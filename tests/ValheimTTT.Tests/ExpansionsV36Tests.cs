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
        // 3. All 4 Custom Embedded 3D Models, FjordKeep Parapets & Unlock Suppression
        // ------------------------------------------------------------------

        [Fact]
        public void AllFourCustomModels_EmbeddedResourcesExist_AndObjsParseVerbatimInUnityLeftHandedSpace()
        {
            var expectedModels = new (string Name, string Obj, string Albedo, string Normal, string Emission, int ExpectedTris, float MinYLow, float MinYHigh, float MaxYLow, float MaxYHigh)[]
            {
                (
                    "ttt_blood_oath_stone",
                    TttCustomModelBuilder.BloodOathStoneObjFile,
                    TttCustomModelBuilder.BloodOathStoneAlbedoFile,
                    TttCustomModelBuilder.BloodOathStoneNormalFile,
                    TttCustomModelBuilder.BloodOathStoneEmissionFile,
                    2196,
                    -0.38f, -0.32f,
                    2.70f, 2.84f
                ),
                (
                    "ttt_iron_torch_brazier",
                    TttCustomModelBuilder.IronTorchBrazierObjFile,
                    TttCustomModelBuilder.IronTorchBrazierAlbedoFile,
                    TttCustomModelBuilder.IronTorchBrazierNormalFile,
                    TttCustomModelBuilder.IronTorchBrazierEmissionFile,
                    744,
                    -0.26f, -0.24f,
                    1.93f, 1.97f
                ),
                (
                    "ttt_traitor_rune_bomb",
                    TttCustomModelBuilder.TraitorRuneBombObjFile,
                    TttCustomModelBuilder.TraitorRuneBombAlbedoFile,
                    TttCustomModelBuilder.TraitorRuneBombNormalFile,
                    TttCustomModelBuilder.TraitorRuneBombEmissionFile,
                    596,
                    -0.01f, 0.01f,
                    0.41f, 0.44f
                ),
                (
                    "ttt_detective_astrolabe",
                    TttCustomModelBuilder.DetectiveAstrolabeObjFile,
                    TttCustomModelBuilder.DetectiveAstrolabeAlbedoFile,
                    TttCustomModelBuilder.DetectiveAstrolabeNormalFile,
                    TttCustomModelBuilder.DetectiveAstrolabeEmissionFile,
                    976,
                    -0.16f, -0.14f,
                    1.15f, 1.18f
                )
            };

            foreach (var model in expectedModels)
            {
                string[] files = { model.Obj, model.Albedo, model.Normal, model.Emission };
                foreach (string file in files)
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

                string? objText = TttCustomModelBuilder.ReadEmbeddedAssetText(model.Obj);
                Assert.False(string.IsNullOrWhiteSpace(objText));

                ParsedCustomObjMeshData parsed = TttCustomModelBuilder.ParseObjText(objText!);
                Assert.True(parsed.VertexCount >= 300, $"{model.Name}: Expected >= 300 welded vertices, got {parsed.VertexCount}.");
                Assert.Equal(model.ExpectedTris, parsed.TriangleCount);
                Assert.True(parsed.HasUvs, $"{model.Name}: Missing UVs.");
                Assert.True(parsed.HasNormals, $"{model.Name}: Missing normals.");
                Assert.InRange(parsed.MinY, model.MinYLow, model.MinYHigh);
                Assert.InRange(parsed.MaxY, model.MaxYLow, model.MaxYHigh);

                // Verify verbatim Unity LH winding: algebraic cross(v1 - v0, v2 - v0) aligns with stored vn (dot > 0)
                // proving NO X-flip and NO winding reversal.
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

                int minAligned = (int)(model.ExpectedTris * 0.95f);
                Assert.True(
                    outwardAligned >= minAligned,
                    $"{model.Name}: Expected Unity LH clockwise outward winding alignment on >= {minAligned}/{model.ExpectedTris} triangles, got {outwardAligned}.");
            }
        }

        [Fact]
        public void CecilAudit_TttCustomModelBuilder_IsZeroZdo_HeadlessGuarded_NoCreatePrimitive_AndPreservesAll16ResourcesAfterIlRepack()
        {
            string modPath = LocateValheimTttDll();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            // Confirm all 16 embedded custom model resources survived ILRepack inside ValheimTTT.dll
            var resourceNames = new HashSet<string>(
                modAssembly.MainModule.Resources.Select(r => r.Name),
                StringComparer.Ordinal);

            string[] expectedResources =
            {
                "ValheimTTT.Assets.CustomModels.ttt_blood_oath_stone.obj",
                "ValheimTTT.Assets.CustomModels.ttt_blood_oath_stone_albedo.png",
                "ValheimTTT.Assets.CustomModels.ttt_blood_oath_stone_normal.png",
                "ValheimTTT.Assets.CustomModels.ttt_blood_oath_stone_emission.png",
                "ValheimTTT.Assets.CustomModels.ttt_iron_torch_brazier.obj",
                "ValheimTTT.Assets.CustomModels.ttt_iron_torch_brazier_albedo.png",
                "ValheimTTT.Assets.CustomModels.ttt_iron_torch_brazier_normal.png",
                "ValheimTTT.Assets.CustomModels.ttt_iron_torch_brazier_emission.png",
                "ValheimTTT.Assets.CustomModels.ttt_traitor_rune_bomb.obj",
                "ValheimTTT.Assets.CustomModels.ttt_traitor_rune_bomb_albedo.png",
                "ValheimTTT.Assets.CustomModels.ttt_traitor_rune_bomb_normal.png",
                "ValheimTTT.Assets.CustomModels.ttt_traitor_rune_bomb_emission.png",
                "ValheimTTT.Assets.CustomModels.ttt_detective_astrolabe.obj",
                "ValheimTTT.Assets.CustomModels.ttt_detective_astrolabe_albedo.png",
                "ValheimTTT.Assets.CustomModels.ttt_detective_astrolabe_normal.png",
                "ValheimTTT.Assets.CustomModels.ttt_detective_astrolabe_emission.png"
            };

            foreach (string resName in expectedResources)
            {
                Assert.Contains(resName, resourceNames);
            }

            TypeDefinition? builderType = CollectAllTypes(modAssembly.MainModule)
                .FirstOrDefault(t => string.Equals(t.FullName, "ValheimTTT.Arena.TttCustomModelBuilder", StringComparison.Ordinal));
            Assert.NotNull(builderType);

            Assert.Contains(builderType!.Methods, m => m.Name == "CreateBloodOathStoneInstance" && m.IsPublic);
            Assert.Contains(builderType.Methods, m => m.Name == "CreateIronTorchBrazierInstance" && m.IsPublic);
            Assert.Contains(builderType.Methods, m => m.Name == "CreateTraitorRuneBombInstance" && m.IsPublic);
            Assert.Contains(builderType.Methods, m => m.Name == "CreateDetectiveAstrolabeInstance" && m.IsPublic);
            Assert.Contains(builderType.Methods, m => m.Name == "Dispose" && m.IsPublic);

            bool callsRecalculateTangents = false;
            bool callsRecalculateBounds = false;
            bool callsHasProperty = false;
            bool setsHideFlags = false;
            bool setsFilterMode = false;
            int headlessGuardedUnityMethods = 0;

            foreach (MethodDefinition method in builderType.Methods)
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

            // Verify SkyArenaManager exposes PrimaryBloodOathShrinePos/Rot and wires BloodOathStone + IronTorchBrazier + DetectiveAstrolabe
            TypeDefinition? skyArenaType = CollectAllTypes(modAssembly.MainModule)
                .FirstOrDefault(t => string.Equals(t.FullName, "ValheimTTT.Arena.SkyArenaManager", StringComparison.Ordinal));
            Assert.NotNull(skyArenaType);
            Assert.Contains(skyArenaType!.Properties, p => p.Name == "PrimaryBloodOathShrinePos");
            Assert.Contains(skyArenaType.Properties, p => p.Name == "PrimaryBloodOathShrineRot");

            MethodDefinition? spawnMonoliths = skyArenaType.Methods.FirstOrDefault(m => m.Name == "SpawnTesterBloodOathMonoliths");
            Assert.NotNull(spawnMonoliths);
            Assert.True(MethodCalls(spawnMonoliths!, "TttCustomModelBuilder", "CreateBloodOathStoneInstance"));
            Assert.True(MethodCalls(spawnMonoliths!, "TttCustomModelBuilder", "CreateIronTorchBrazierInstance"));
            Assert.True(MethodCalls(spawnMonoliths!, "TttCustomModelBuilder", "CreateDetectiveAstrolabeInstance"));
            Assert.True(MethodCalls(spawnMonoliths!, "SkyArenaManager", "ResolveOpenWorldBloodOathClearing"));
            Assert.True(MethodCalls(spawnMonoliths!, "SkyArenaManager", "ShouldSpawnDetectiveAstrolabeAtTesterCore"));
            Assert.True(MethodCalls(spawnMonoliths!, "SkyArenaManager", "AddMonolithEmberSparks"));
            Assert.True(MethodCalls(spawnMonoliths!, "SkyArenaManager", "AddTorchFlameParticles"));

            // Verify TttCustomModelBuilder material polish: _MetalTex/_MetallicGlossMap cleared, _MainTex_ST reset, active-only Piece donor lookup
            MethodDefinition? buildMat = builderType.Methods.FirstOrDefault(m => m.Name == "GetOrBuildMaterial");
            Assert.NotNull(buildMat);
            var buildMatStrings = CollectMethodStringLiterals(buildMat!);
            Assert.Contains("_MetalTex", buildMatStrings);
            Assert.Contains("_MetallicGlossMap", buildMatStrings);
            Assert.Contains("_MainTex_ST", buildMatStrings);

            MethodDefinition? findDonor = builderType.Methods.FirstOrDefault(m => m.Name == "TryFindPieceMaterialFromPrefab");
            Assert.NotNull(findDonor);
            var findDonorStrings = CollectMethodStringLiterals(findDonor!);
            Assert.Contains("Piece", findDonorStrings);

            // Verify SkyArenaManager ember material/texture creation is headless-guarded and zero-ZDO
            MethodDefinition? emberMat = skyArenaType.Methods.FirstOrDefault(m => m.Name == "GetOrCreateSharedEmberMaterial");
            Assert.NotNull(emberMat);
            Assert.True(MethodCalls(emberMat!, "GUIManager", "IsHeadless"),
                "SkyArenaManager.GetOrCreateSharedEmberMaterial must guard Texture2D/Material creation with GUIManager.IsHeadless().");

            string[] zeroZdoShrineMethods =
            {
                "GetOrCreateSharedEmberMaterial",
                "AddMonolithEmberSparks",
                "AddTorchFlameParticles",
                "ResolveOpenWorldBloodOathClearing",
                "SpawnTesterBloodOathMonoliths"
            };
            foreach (string mName in zeroZdoShrineMethods)
            {
                MethodDefinition? m = skyArenaType.Methods.FirstOrDefault(x => x.Name == mName);
                Assert.NotNull(m);
                foreach (Instruction instr in m!.Body.Instructions)
                {
                    if (instr.Operand is MethodReference mr &&
                        string.Equals(mr.DeclaringType?.Name, "ZDO", StringComparison.Ordinal) &&
                        mr.Name.StartsWith("Set", StringComparison.Ordinal))
                    {
                        Assert.Fail($"Forbidden ZDO.Set call in SkyArenaManager.{mName}: {mr.FullName}");
                    }
                }
            }

            // Verify ShopTransactionService wires TraitorRuneBomb onto planted Runic C4
            TypeDefinition? shopType = CollectAllTypes(modAssembly.MainModule)
                .FirstOrDefault(t => string.Equals(t.FullName, "ValheimTTT.Combat.ShopTransactionService", StringComparison.Ordinal));
            Assert.NotNull(shopType);
            MethodDefinition? spawnC4 = shopType!.Methods.FirstOrDefault(m => m.Name == "SpawnClientRunicC4");
            Assert.NotNull(spawnC4);
            Assert.True(MethodCalls(spawnC4!, "TttCustomModelBuilder", "CreateTraitorRuneBombInstance"));
        }

        [Fact]
        public void CecilAudit_TttTacticalRadar_FjordKeepParapets_AndUnlockPopupSuppression()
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

            // Verify FjordKeep uses wood_steepstair, has ZERO floating wood_fence rails, uses solid stone_wall_1x1 parapets, and passes validation
            ArenaDefinition fjordKeep = BlueprintArenaLoader.LoadArena("FjordKeep");
            Assert.DoesNotContain(fjordKeep.Pieces, p => string.Equals(p.Prefab, "wood_stair", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(fjordKeep.Pieces, p => string.Equals(p.Prefab, "wood_fence", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(14, fjordKeep.Pieces.Count(p => string.Equals(p.Prefab, "wood_steepstair", StringComparison.OrdinalIgnoreCase)));
            Assert.Equal(12, fjordKeep.Pieces.Count(p => string.Equals(p.Prefab, "stone_wall_1x1", StringComparison.OrdinalIgnoreCase)));

            List<string> errors = BlueprintArenaLoader.ValidateArenaDefinition(fjordKeep);
            Assert.True(errors.Count == 0, "FjordKeep validation failed:\n" + string.Join("\n", errors));

            // Verify vanilla "New item" unlock popup suppression logic
            Assert.True(GroundedWorldProtectionPatches.ShouldSuppressUnlockPopupsCore(isTttSessionActive: true, isRestoringSurvivalSnapshot: false));
            Assert.False(GroundedWorldProtectionPatches.ShouldSuppressUnlockPopupsCore(isTttSessionActive: false, isRestoringSurvivalSnapshot: false));
            Assert.False(GroundedWorldProtectionPatches.ShouldSuppressUnlockPopupsCore(isTttSessionActive: true, isRestoringSurvivalSnapshot: true));
        }

        [Fact]
        public void OpenWorldBloodOathShrine_ClearingScanner_PicksWidestFlatClearingAndSightline_AndSuppressesAstrolabeOutdoors()
        {
            // 1. Deterministic radial scan pattern: 0m center + 4 concentric rings (2.5m, 4.5m, 6.5m, 8.5m) x 8 angles = 33 points
            (float OffsetX, float OffsetZ)[] offsets = OpenWorldBloodOathClearingMath.BuildScanOffsets();
            Assert.Equal(33, offsets.Length);
            Assert.Equal(0f, offsets[0].OffsetX, 3);
            Assert.Equal(0f, offsets[0].OffsetZ, 3);

            float[] expectedRadii = { 2.5f, 4.5f, 6.5f, 8.5f };
            for (int r = 0; r < expectedRadii.Length; r++)
            {
                for (int a = 0; a < 8; a++)
                {
                    int idx = 1 + r * 8 + a;
                    float dist = MathF.Sqrt(offsets[idx].OffsetX * offsets[idx].OffsetX + offsets[idx].OffsetZ * offsets[idx].OffsetZ);
                    Assert.InRange(dist, expectedRadii[r] - 0.01f, expectedRadii[r] + 0.01f);
                }
            }

            // 2. Rejects cramped hut-wall candidates (< 4.2m clearance) and picks flattest wide clearing (>= 4.2m)
            var candidates = new[]
            {
                new OpenWorldBloodOathClearingMath.ClearingCandidate(0f, 34f, 0f, horizontalClearance: 1.4f, slopeDelta: 0.05f, distanceFromAnchor: 0f, isAboveWater: true),
                new OpenWorldBloodOathClearingMath.ClearingCandidate(2.5f, 34f, 0f, horizontalClearance: 3.8f, slopeDelta: 0.02f, distanceFromAnchor: 2.5f, isAboveWater: true),
                new OpenWorldBloodOathClearingMath.ClearingCandidate(4.5f, 35f, 0f, horizontalClearance: 6.2f, slopeDelta: 0.95f, distanceFromAnchor: 4.5f, isAboveWater: true),
                new OpenWorldBloodOathClearingMath.ClearingCandidate(-4.5f, 34f, 2.0f, horizontalClearance: 5.8f, slopeDelta: 0.08f, distanceFromAnchor: 4.9f, isAboveWater: true),
                new OpenWorldBloodOathClearingMath.ClearingCandidate(6.5f, 29f, 0f, horizontalClearance: 8.5f, slopeDelta: 0.01f, distanceFromAnchor: 6.5f, isAboveWater: false)
            };
            Assert.Equal(3, OpenWorldBloodOathClearingMath.SelectBestCandidate(candidates));

            // 3. Fallback when all spots are tight still maximizes clearance
            var tightCandidates = new[]
            {
                new OpenWorldBloodOathClearingMath.ClearingCandidate(0f, 34f, 0f, horizontalClearance: 1.2f, slopeDelta: 0.05f, distanceFromAnchor: 0f, isAboveWater: true),
                new OpenWorldBloodOathClearingMath.ClearingCandidate(2.5f, 34f, 0f, horizontalClearance: 3.4f, slopeDelta: 0.10f, distanceFromAnchor: 2.5f, isAboveWater: true),
                new OpenWorldBloodOathClearingMath.ClearingCandidate(4.5f, 34f, 0f, horizontalClearance: 2.1f, slopeDelta: 0.02f, distanceFromAnchor: 4.5f, isAboveWater: true)
            };
            Assert.Equal(1, OpenWorldBloodOathClearingMath.SelectBestCandidate(tightCandidates));

            // 4. Sightline selector picks widest open cone (90 deg) over a narrow 1-ray slit (270 deg)
            float[] sightlines =
            {
                4.0f, 5.0f, 12.0f, 14.0f, 14.0f, 13.5f, 6.0f, 4.5f,
                5.0f, 4.5f, 4.0f, 2.0f, 14.0f, 2.0f, 4.5f, 4.0f
            };
            float chosenYaw = OpenWorldBloodOathClearingMath.SelectWidestOpenSightlineYawDeg(sightlines, fallbackYawDeg: 0f);
            Assert.InRange(chosenYaw, 89f, 91f);

            // 5. Detective Astrolabe is suppressed outdoors in OpenWorld villages and enabled in interior/blueprint arenas
            Assert.False(OpenWorldBloodOathClearingMath.ShouldSpawnDetectiveAstrolabeAtTester(isOpenWorldActive: true));
            Assert.True(OpenWorldBloodOathClearingMath.ShouldSpawnDetectiveAstrolabeAtTester(isOpenWorldActive: false));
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

        private static HashSet<string> CollectMethodStringLiterals(MethodDefinition method)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if (!method.HasBody)
            {
                return result;
            }

            foreach (Instruction instr in method.Body.Instructions)
            {
                if (instr.OpCode == OpCodes.Ldstr && instr.Operand is string s)
                {
                    result.Add(s);
                }
            }

            return result;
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
